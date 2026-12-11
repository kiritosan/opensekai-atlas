using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Diagnostics;
using Sekai;
using UnityEngine;
using UnityEngine.Networking;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Plays a level's preview clip from the server. A level with only its full music has no preview:
    /// the whole song is not downloaded to listen to. The clip is downloaded in chunks of
    /// <see cref="SonolusPreviewSlice.CHUNK_BYTES"/> (<see cref="SonolusPreviewSlice"/>): the first starts playing,
    /// and each next one is asked for only when what has come in is about to run out, so a preview listened to for a
    /// second or two costs one small request. Each time a chunk comes in, the longer clip takes over at the very
    /// sample the shorter one has reached; once the last one is in, the whole clip loops. A server that ignores the
    /// range sends the whole clip at once. What came in is kept in <see cref="SonolusPreviewCache"/> (opening the level
    /// again plays from there and goes on from where the download stopped), decoded by Unity and played at the 音乐音量
    /// setting with a short fade at each end. A whole song can loop back to a point past the silence ahead of it
    /// rather than to its start.
    /// </summary>
    internal sealed class SonolusPreviewPlayer : MonoBehaviour
    {
        // Previews are usually under 1 MiB; 4 MiB leaves room yet holds no whole song, so a server that serves its
        // music as the preview cannot make every visit to the page download it (P2-12).
        internal const long MAX_BYTES = 4L * 1024 * 1024;
        private const float FADE = 0.4f;

        /// <summary>How far ahead a change of clip is scheduled, for the audio thread to see it in time.</summary>
        private const double SWAP_LEAD = 0.15;

        private AudioSource _source;
        private AudioClip _clip;

        /// <summary>The playback copy <see cref="_clip"/> streams from, deleted with it; null for a clip in the cache.</summary>
        private string _clipFile;

        /// <summary>The longer clip, scheduled to take over from the playing part on <see cref="_next"/>.</summary>
        private AudioSource _next;

        private PartPlay _part;

        private SonolusPreviewCache _cache;
        private bool _playFilesCleared;
        private CancellationTokenSource _load;
        private readonly Dictionary<string, UniTask<Fetched>> _fetches = new Dictionary<string, UniTask<Fetched>>();
        private readonly Dictionary<string, UniTask<string>> _rests = new Dictionary<string, UniTask<string>>();

        /// <summary>
        /// Clips that will not do whatever is asked again, by cache name, with why: one past <see cref="MAX_BYTES"/>
        /// (cut off, so never cached) or not audio. Without this every visit to the page would download 4 MiB again.
        /// </summary>
        private readonly Dictionary<string, string> _refused = new Dictionary<string, string>();
        private float _fade;
        private bool _stopping;

        /// <summary>Where the clip restarts after reaching its end; 0 to loop the whole clip.</summary>
        private float _loopStart;

        /// <summary>
        /// Whether playback has reached <see cref="_loopStart"/> since the last seek, so that a time
        /// before it means the clip looped, not that a seek has yet to show in <see cref="AudioSource.time"/>.
        /// </summary>
        private bool _pastLoopStart;

        /// <summary>Raised when playback starts, stops or fails; the argument is whether it is playing.</summary>
        internal event Action<bool> StateChanged;

        /// <summary>Playing, including a wait for the next chunk when what came in ran out first.</summary>
        internal bool IsPlaying => !_stopping && (_part != null || _source != null && _source.isPlaying);

        internal bool IsLoading => _load != null;

        /// <summary>Whether what plays is only the part of a clip that has come in so far.</summary>
        internal bool IsPlayingPart => _part != null;

        /// <summary>Whether what came in ran out and the preview waits, faded out, for the next chunk.</summary>
        internal bool IsWaitingForChunk => _part != null && _part.Waiting;

        /// <summary>Why the last <see cref="Play(SonolusServerAddress, SonolusSrl, float, float)"/> did not start; null when it did or is under way.</summary>
        internal string LastFailure { get; private set; }

        /// <summary>Where clips are kept; the app's temporary cache folder unless a test gives another.</summary>
        internal SonolusPreviewCache Cache
        {
            get => _cache ??= new SonolusPreviewCache(Path.Combine(Application.temporaryCachePath, "SonolusPreview"));
            set => _cache = value;
        }

        /// <summary>Copies of the parts being played, apart from the cache (a playing file cannot be replaced on every system).</summary>
        private string PlayDirectory => Path.Combine(Cache.Directory, "playing");

        internal void Play(SonolusServerAddress server, SonolusLevel level) => Play(server, level?.Preview, 0f, 0f);

        /// <param name="startSeconds">Where in the clip to start, as for a whole song with a preview point; <paramref name="loopStartSeconds"/> when past its end.</param>
        /// <param name="loopStartSeconds">Where the clip restarts after its end, as past a song's leading silence; 0 when past its end.</param>
        internal void Play(SonolusServerAddress server, SonolusSrl resource, float startSeconds, float loopStartSeconds)
        {
            Stop(false);
            LastFailure = null;
            if (server == null || resource == null)
            {
                StateChanged?.Invoke(false);
                return;
            }

            _load = new CancellationTokenSource();
            LoadAsync(server, resource, Mathf.Max(0f, startSeconds), Mathf.Max(0f, loopStartSeconds), _load.Token).Forget();
        }

        /// <param name="fade">Fade out rather than cut.</param>
        internal void Stop(bool fade = true)
        {
            bool wasLoading = _load != null;
            bool wasPart = _part != null;
            if (wasPart)
            {
                Log("stopped at " + Seconds(AudioSettings.dspTime - _part.Origin) + " with " + _part.Length + " B of "
                    + (_part.Total >= 0 ? _part.Total + " B" : "an unknown length") + " in, after " + _part.Chunks + " chunk(s)");
            }

            CancelLoad();
            // No change of clip mid fade: a scheduled one would cut the fade short.
            if (_part != null && _part.SwapAt > 0)
            {
                fade = false;
            }

            ReleasePart(fade);
            if (_source == null || !_source.isPlaying)
            {
                ReleaseClip();
                if (wasLoading || wasPart)
                {
                    StateChanged?.Invoke(false);
                }

                return;
            }

            if (fade)
            {
                _stopping = true;
            }
            else
            {
                _source.Stop();
                ReleaseClip();
            }

            StateChanged?.Invoke(false);
        }

        private async UniTaskVoid LoadAsync(SonolusServerAddress server, SonolusSrl resource, float startSeconds, float loopStartSeconds, CancellationToken cancellationToken)
        {
            try
            {
                SonolusPreviewCache cache = Cache;
                // Starting past the first chunk needs the whole clip.
                bool whole = startSeconds > 0f || loopStartSeconds > 0f;
                string path = cache.Find(server, resource);
                if (path == null && cache.HasLegacy(server, resource))
                {
                    path = await UniTask.RunOnThreadPool(() => cache.AdoptLegacy(server, resource), cancellationToken: cancellationToken);
                }

                string part = path == null && !whole ? cache.FindPart(server, resource) : null;
                if (path != null || part != null)
                {
                    Log("from the cache: " + (path != null ? "whole clip" : "part"));
                }

                byte[] head = null;
                long total = -1;
                if (path == null && part == null)
                {
                    // Stopping playback stops the wait, not the download: it still lands in the cache (P3-3).
                    Fetched fetched = await FetchAsync(cache, server, resource, whole).AttachExternalCancellation(cancellationToken);
                    if (fetched == null)
                    {
                        throw new SonolusException(RefusalOf(KeyOf(server, resource)) ?? "无法下载试听音乐。");
                    }

                    path = fetched.Whole;
                    part = fetched.Part;
                    head = fetched.Head;
                    total = fetched.Total;
                }

                if (part != null)
                {
                    string extension = Path.GetExtension(part);
                    string playFile;
                    AudioClip first;
                    try
                    {
                        head ??= await UniTask.RunOnThreadPool(() => File.ReadAllBytes(part), cancellationToken: cancellationToken);
                        playFile = await WritePlayFileAsync(head, head.Length, extension, cancellationToken);
                        first = await LoadClipAsync(playFile, cancellationToken);
                    }
                    catch (Exception exception) when (exception is SonolusException or IOException)
                    {
                        // A part that cannot be read or played is not tried again: the next play downloads it afresh.
                        cache.DeletePart(server, resource);
                        throw;
                    }

                    float available = AvailableSeconds(first, head, head.Length, extension);
                    Log("part of " + head.Length + " B: " + Seconds(available) + " to play (decoder says " + Seconds(first.length) + ")");
                    if (available >= SonolusPreviewSlice.MIN_PLAYED_SECONDS)
                    {
                        StartPart(new PartPlay(server, resource, extension, head, total, first, playFile, available));
                        return;
                    }

                    // Too little to play on its own (a WAV's first chunk is a third of a second): the whole clip first.
                    Destroy(first);
                    DeletePlayFile(playFile);
                    path = await RestAsync(cache, server, resource, head).AttachExternalCancellation(cancellationToken)
                        ?? throw new SonolusException(RefusalOf(KeyOf(server, resource)) ?? "无法下载试听音乐。");
                }

                AudioClip clip = await LoadClipAsync(path, cancellationToken);
                StartClip(clip, startSeconds, loopStartSeconds);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Sonolus] Preview failed: " + exception.Message);
                LastFailure = exception is SonolusException ? exception.Message : "无法播放试听音乐。";
                _load?.Dispose();
                _load = null;
                StateChanged?.Invoke(false);
            }
        }

        /// <summary>Decodes a clip on disk as it plays; throws when Unity cannot, and when cancelled.</summary>
        private async UniTask<AudioClip> LoadClipAsync(string path, CancellationToken cancellationToken)
        {
            string fileExtension = Path.GetExtension(path);
            AudioType type = fileExtension == ".ogg" ? AudioType.OGGVORBIS : fileExtension == ".wav" ? AudioType.WAV : AudioType.MPEG;
            using UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type);
            // Streamed from the file as it plays: decoding a whole song in one go took 115–250 ms
            // of the frame that took the clip, even kept compressed.
            ((DownloadHandlerAudioClip)request.downloadHandler).streamAudio = true;
            UnityWebRequestAsyncOperation operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }

            if (request.result != UnityWebRequest.Result.Success)
            {
                throw new SonolusException("无法播放试听音乐。");
            }

            AudioClip clip;
            using (FrameSpans.Measure("preview.clip")) clip = DownloadHandlerAudioClip.GetContent(request);
            if (clip == null)
            {
                throw new SonolusException("无法播放试听音乐。");
            }

            if (cancellationToken.IsCancellationRequested)
            {
                Destroy(clip);
                throw new OperationCanceledException(cancellationToken);
            }

            return clip;
        }

        /// <summary>
        /// Seconds of audio in the first <paramref name="length"/> bytes: for an MP3 counted from its whole frames, as a
        /// VBR file's decoder gives the whole file's length from its Xing header (see <see cref="SonolusPreviewSlice.Mp3Seconds(byte[], int)"/>).
        /// </summary>
        private static float AvailableSeconds(AudioClip clip, byte[] bytes, int length, string extension) =>
            extension == ".mp3" ? Mathf.Min(clip.length, SonolusPreviewSlice.Mp3Seconds(bytes, length)) : clip.length;

        /// <summary>Writes a copy of the first <paramref name="length"/> bytes to play from; returns its path.</summary>
        private async UniTask<string> WritePlayFileAsync(byte[] bytes, int length, string extension, CancellationToken cancellationToken)
        {
            string directory = PlayDirectory;
            bool clear = !_playFilesCleared;
            _playFilesCleared = true;
            string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + extension);
            await UniTask.RunOnThreadPool(() =>
            {
                if (clear)
                {
                    // Copies a previous run left behind.
                    ClearPlayFiles(directory);
                }

                Directory.CreateDirectory(directory);
                using FileStream file = File.Create(path);
                file.Write(bytes, 0, length);
            }, cancellationToken: cancellationToken);
            return path;
        }

        private static void DeletePlayFile(string path)
        {
            if (path == null)
            {
                return;
            }

            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Still open on a desktop: cleared with the folder later.
            }
        }

        private static void ClearPlayFiles(string directory)
        {
            if (!Directory.Exists(directory))
            {
                return;
            }

            foreach (string file in Directory.GetFiles(directory))
            {
                DeletePlayFile(file);
            }
        }

        /// <summary>What the first download of a clip left in the cache: the whole clip, or its first chunk.</summary>
        private sealed class Fetched
        {
            internal string Whole;
            internal string Part;
            internal byte[] Head;

            /// <summary>The whole clip's length the server gave; -1 when it did not.</summary>
            internal long Total = -1;
        }

        /// <summary>
        /// Downloads <paramref name="resource"/>'s first chunk (or, with <paramref name="whole"/>, all of it) into the
        /// cache when no download of it is under way; null when it could not be had. The download runs until the player
        /// is destroyed whoever stops waiting for it, so a page hidden mid-download keeps what was paid for, and a
        /// second play joins the first.
        /// </summary>
        private UniTask<Fetched> FetchAsync(SonolusPreviewCache cache, SonolusServerAddress server, SonolusSrl resource, bool whole)
        {
            string key = KeyOf(server, resource);
            string fetchKey = (whole ? "whole\n" : "head\n") + key;
            if (_fetches.TryGetValue(fetchKey, out UniTask<Fetched> fetch))
            {
                return fetch;
            }

            if (_refused.ContainsKey(key))
            {
                return UniTask.FromResult<Fetched>(null);
            }

            fetch = DownloadFirstAsync(fetchKey, key, cache, server, resource, whole, this.GetCancellationTokenOnDestroy()).Preserve();
            if (fetch.Status == UniTaskStatus.Pending)
            {
                _fetches[fetchKey] = fetch;
            }

            return fetch;
        }

        private async UniTask<Fetched> DownloadFirstAsync(string fetchKey, string key, SonolusPreviewCache cache, SonolusServerAddress server,
            SonolusSrl resource, bool whole, CancellationToken cancellationToken)
        {
            try
            {
                var client = new SonolusClient(server);
                byte[] bytes;
                if (whole)
                {
                    bytes = await client.DownloadAsync(resource, MAX_BYTES, null, cancellationToken);
                }
                else
                {
                    SonolusRange head = await client.DownloadRangeAsync(resource, 0, SonolusPreviewSlice.CHUNK_BYTES - 1, MAX_BYTES, cancellationToken);
                    if (head.Total > MAX_BYTES)
                    {
                        throw SonolusException.TooLarge(MAX_BYTES);
                    }

                    bytes = head.Bytes;
                    Log(head.Start == 0 && head.Total == head.Bytes.Length && head.Bytes.Length > SonolusPreviewSlice.CHUNK_BYTES
                        ? "range not honoured: whole clip " + head.Bytes.Length + " B in one answer"
                        : "first chunk: " + head.Bytes.Length + " B of " + (head.Total >= 0 ? head.Total + " B" : "an unknown length"));
                    if (!head.ReachesEnd)
                    {
                        string partExtension = SonolusLevelInstaller.AudioExtension(bytes) ?? throw SonolusException.NotAudio();
                        string part = await UniTask.RunOnThreadPool(() => cache.StorePart(server, resource, bytes, bytes.Length, partExtension),
                            cancellationToken: cancellationToken);
                        if (part != null)
                        {
                            return new Fetched { Part = part, Head = bytes, Total = head.Total };
                        }

                        // No name to keep a part under: the rest at once, as one clip.
                        bytes = await DownloadRestAsync(client, resource, bytes, cancellationToken);
                    }
                }

                string extension = SonolusLevelInstaller.AudioExtension(bytes) ?? throw SonolusException.NotAudio();
                // A long preview can be several megabytes: written on a worker thread.
                string path = await UniTask.RunOnThreadPool(() => cache.Store(server, resource, bytes, extension),
                    cancellationToken: cancellationToken);
                return new Fetched { Whole = path };
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception exception)
            {
                Remember(key, exception);
                return null;
            }
            finally
            {
                _fetches.Remove(fetchKey);
            }
        }

        /// <summary>
        /// The cached whole clip once everything after <paramref name="head"/> is downloaded in one request and joined
        /// to it, for a first chunk too short to play on its own; null when it could not be had. Runs on like
        /// <see cref="FetchAsync"/>, so what was paid for lands in the cache.
        /// </summary>
        private UniTask<string> RestAsync(SonolusPreviewCache cache, SonolusServerAddress server, SonolusSrl resource, byte[] head)
        {
            string key = KeyOf(server, resource);
            if (_rests.TryGetValue(key, out UniTask<string> rest))
            {
                return rest;
            }

            if (_refused.ContainsKey(key))
            {
                return UniTask.FromResult<string>(null);
            }

            rest = DownloadAndJoinAsync(key, cache, server, resource, head, this.GetCancellationTokenOnDestroy()).Preserve();
            if (rest.Status == UniTaskStatus.Pending)
            {
                _rests[key] = rest;
            }

            return rest;
        }

        private async UniTask<string> DownloadAndJoinAsync(string key, SonolusPreviewCache cache, SonolusServerAddress server,
            SonolusSrl resource, byte[] head, CancellationToken cancellationToken)
        {
            try
            {
                byte[] bytes = await DownloadRestAsync(new SonolusClient(server), resource, head, cancellationToken);
                return await StoreWholeAsync(cache, server, resource, bytes, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception exception)
            {
                Remember(key, exception);
                return null;
            }
            finally
            {
                _rests.Remove(key);
            }
        }

        /// <summary>The whole clip: <paramref name="head"/> and what follows it, or all of it from a server that ignores the range.</summary>
        private static async UniTask<byte[]> DownloadRestAsync(SonolusClient client, SonolusSrl resource, byte[] head, CancellationToken cancellationToken)
        {
            SonolusRange rest = await client.DownloadRangeAsync(resource, head.Length, -1, MAX_BYTES, cancellationToken);
            if (rest.Start == 0)
            {
                Log("rest answered with the whole clip (" + rest.Bytes.Length + " B)");
                return rest.Bytes;
            }

            if (rest.Total >= 0 && rest.Total != head.Length + rest.Bytes.Length)
            {
                throw SonolusException.InvalidResponse("服务器返回的分段与请求不符。");
            }

            if (head.Length + (long)rest.Bytes.Length > MAX_BYTES)
            {
                throw SonolusException.TooLarge(MAX_BYTES);
            }

            var whole = new byte[head.Length + rest.Bytes.Length];
            Buffer.BlockCopy(head, 0, whole, 0, head.Length);
            Buffer.BlockCopy(rest.Bytes, 0, whole, head.Length, rest.Bytes.Length);
            return whole;
        }

        /// <summary>Stores a complete clip in the cache, on a worker thread, and returns its path.</summary>
        private static UniTask<string> StoreWholeAsync(SonolusPreviewCache cache, SonolusServerAddress server, SonolusSrl resource, byte[] bytes,
            CancellationToken cancellationToken)
        {
            string extension = SonolusLevelInstaller.AudioExtension(bytes) ?? throw SonolusException.NotAudio();
            return UniTask.RunOnThreadPool(() =>
            {
                string check = resource.Sha1 == null ? "no SHA-1 declared" : resource.IsVerifiedBy(bytes) ? "SHA-1 matches" : "SHA-1 DOES NOT MATCH";
                Log("whole clip in: " + bytes.Length + " B, " + check);
                return cache.Store(server, resource, bytes, extension);
            }, cancellationToken: cancellationToken);
        }

        private void Remember(string key, Exception exception)
        {
            // Logged here: nobody may be waiting any more to see it.
            Debug.LogWarning("[Sonolus] Preview download failed: " + exception.Message);
            // Too large or not audio is what this address serves, not a passing failure: not asked for again while
            // the server part is open. Anything else (the network, a busy server) is tried again when asked.
            if (exception is SonolusException { IsTooLarge: true })
            {
                _refused[key] = "试听文件超过 " + SonolusClient.FormatBytes(MAX_BYTES) + "，不下载。";
            }
            else if (exception is SonolusException { IsNotAudio: true })
            {
                _refused[key] = exception.Message;
            }
        }

        private string RefusalOf(string key) => _refused.TryGetValue(key, out string reason) ? reason : null;

        private static string KeyOf(SonolusServerAddress server, SonolusSrl resource) =>
            SonolusPreviewCache.NameOf(server, resource) ?? server.Key + "\n" + resource.Url;

        /// <summary>The part of a clip that has come in, playing while the next chunk is asked for and loaded.</summary>
        private sealed class PartPlay
        {
            internal PartPlay(SonolusServerAddress server, SonolusSrl resource, string extension, byte[] bytes, long total, AudioClip clip,
                string clipFile, float available)
            {
                Server = server;
                Resource = resource;
                Extension = extension;
                Bytes = bytes;
                Length = bytes.Length;
                Total = total;
                Clip = clip;
                ClipFile = clipFile;
                Available = available;
            }

            internal SonolusServerAddress Server { get; }
            internal SonolusSrl Resource { get; }
            internal string Extension { get; }

            /// <summary>What has come in: the first <see cref="Length"/> bytes of the clip, with room after them.</summary>
            internal byte[] Bytes { get; set; }

            internal int Length { get; set; }

            /// <summary>The whole clip's length; -1 while the server has not said.</summary>
            internal long Total { get; set; }

            /// <summary>Chunks asked for after the first.</summary>
            internal int Chunks { get; set; }

            internal AudioClip Clip { get; set; }
            internal string ClipFile { get; set; }

            /// <summary>Seconds of audio <see cref="Clip"/> holds.</summary>
            internal float Available { get; set; }

            internal CancellationTokenSource Cancel { get; } = new CancellationTokenSource();

            /// <summary>The DSP time the clip's start played at (or would have): the position is <c>dspTime - Origin</c>.</summary>
            internal double Origin { get; set; }

            internal bool Fetching { get; set; }

            /// <summary>The longer clip, loaded and not yet playing.</summary>
            internal AudioClip NextClip { get; set; }

            internal string NextFile { get; set; }
            internal float NextAvailable { get; set; }

            /// <summary>Whether <see cref="NextClip"/> is the whole clip, played from the cache and looped.</summary>
            internal bool NextIsWhole { get; set; }

            /// <summary>When the longer clip takes over, in DSP time; 0 before that is scheduled.</summary>
            internal double SwapAt { get; set; }

            /// <summary>Whether what came in ran out and the preview is faded out to wait for the next chunk.</summary>
            internal bool Waiting { get; set; }

            /// <summary>Why the next chunk could not be had; null while it may still come.</summary>
            internal string Failure { get; set; }
        }

        private AudioSource EnsureSource(ref AudioSource source)
        {
            if (source == null)
            {
                source = gameObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.priority = SoundManager.MUSIC_PRIORITY;
                source.spatialBlend = 0f;
            }

            return source;
        }

        private void StartPart(PartPlay part)
        {
            EnsureSource(ref _source);
            ReleaseClip();
            _part = part;
            _source.clip = part.Clip;
            _source.loop = false;
            _source.volume = 0f;
            _fade = 0f;
            _stopping = false;
            _loopStart = 0f;
            _pastLoopStart = false;
            _source.timeSamples = 0;
            // Started at a known DSP time, so a longer clip can take over at the very sample the part has reached.
            part.Origin = AudioSettings.dspTime + 0.05;
            _source.PlayScheduled(part.Origin);
            _load?.Dispose();
            _load = null;
            StateChanged?.Invoke(true);
        }

        private void StartClip(AudioClip clip, float startSeconds, float loopStartSeconds)
        {
            EnsureSource(ref _source);
            ReleaseClip();
            _clip = clip;
            _clipFile = null;
            _source.clip = clip;
            _source.loop = true;
            _source.volume = 0f;
            _fade = 0f;
            _stopping = false;
            _loopStart = loopStartSeconds < clip.length - 1f ? loopStartSeconds : 0f;
            _pastLoopStart = false;
            _source.time = startSeconds < clip.length - 1f ? startSeconds : _loopStart;
            _source.Play();
            _load?.Dispose();
            _load = null;
            StateChanged?.Invoke(true);
        }

        /// <summary>
        /// Downloads the chunk after what has come in, keeps the longer part in the cache, and loads it (or, after the
        /// last chunk, the whole clip) for <see cref="UpdatePart"/> to switch to. The download runs on when the preview
        /// is stopped, so what was paid for lands in the cache.
        /// </summary>
        private async UniTaskVoid FetchNextAsync(PartPlay part)
        {
            string key = KeyOf(part.Server, part.Resource);
            SonolusPreviewCache cache = Cache;
            CancellationToken lifetime = this.GetCancellationTokenOnDestroy();
            string file = null;
            bool whole = false;
            try
            {
                long from = part.Length;
                SonolusRange chunk;
                try
                {
                    chunk = await new SonolusClient(part.Server).DownloadRangeAsync(part.Resource, from,
                        from + SonolusPreviewSlice.CHUNK_BYTES - 1, MAX_BYTES, lifetime);
                }
                catch (SonolusException exception) when (exception.Status == 416)
                {
                    // Asked past the end of a clip whose length was not given: what came in is all of it.
                    chunk = new SonolusRange(Array.Empty<byte>(), from, from);
                }

                if (chunk.Start == 0 && from > 0)
                {
                    Log("chunk answered with the whole clip (" + chunk.Bytes.Length + " B)");
                    part.Bytes = chunk.Bytes;
                    part.Length = chunk.Bytes.Length;
                    whole = true;
                }
                else
                {
                    Append(part, chunk.Bytes);
                    if (chunk.Total >= 0)
                    {
                        part.Total = chunk.Total;
                    }

                    whole = chunk.ReachesEnd || (part.Total < 0 && chunk.Bytes.Length < SonolusPreviewSlice.CHUNK_BYTES);
                }

                byte[] bytes = part.Bytes;
                int length = part.Length;
                if (whole)
                {
                    byte[] exact = length == bytes.Length ? bytes : bytes.AsSpan(0, length).ToArray();
                    file = await StoreWholeAsync(cache, part.Server, part.Resource, exact, lifetime);
                }
                else
                {
                    await UniTask.RunOnThreadPool(() => cache.StorePart(part.Server, part.Resource, bytes, length, part.Extension),
                        cancellationToken: lifetime);
                    file = await WritePlayFileAsync(bytes, length, part.Extension, lifetime);
                }

                if (_part != part)
                {
                    // Stopped while it came in: kept in the cache, not played.
                    if (!whole) DeletePlayFile(file);
                    return;
                }

                AudioClip clip = await LoadClipAsync(file, part.Cancel.Token);
                part.NextClip = clip;
                part.NextFile = file;
                part.NextIsWhole = whole;
                part.NextAvailable = whole ? clip.length : AvailableSeconds(clip, bytes, length, part.Extension);
                Log("chunk " + part.Chunks + " in: " + length + " B, " + Seconds(part.NextAvailable) + " to play" + (whole ? ", the whole clip" : ""));
            }
            catch (OperationCanceledException)
            {
                if (!whole) DeletePlayFile(file);
            }
            catch (Exception exception)
            {
                if (!whole) DeletePlayFile(file);
                Remember(key, exception);
                if (_part == part)
                {
                    part.Failure = RefusalOf(key) ?? (exception is SonolusException ? exception.Message : "无法下载试听音乐。");
                }
            }
            finally
            {
                part.Fetching = false;
            }
        }

        /// <summary>Adds a chunk after what has come in, refusing a clip past <see cref="MAX_BYTES"/>.</summary>
        private static void Append(PartPlay part, byte[] chunk)
        {
            long needed = part.Length + (long)chunk.Length;
            if (needed > MAX_BYTES)
            {
                throw SonolusException.TooLarge(MAX_BYTES);
            }

            if (needed > part.Bytes.Length)
            {
                long capacity = part.Total >= needed ? part.Total : Math.Max(needed, part.Bytes.Length * 2L);
                var grown = new byte[Math.Min(capacity, MAX_BYTES)];
                Buffer.BlockCopy(part.Bytes, 0, grown, 0, part.Length);
                part.Bytes = grown;
            }

            Buffer.BlockCopy(chunk, 0, part.Bytes, part.Length, chunk.Length);
            part.Length = (int)needed;
        }

        /// <summary>
        /// While a part plays: asks for the next chunk <see cref="SonolusPreviewSlice.NEXT_LEAD_SECONDS"/> before what
        /// came in runs out, schedules the longer clip to take over at the sample the part has reached, and fades out
        /// to wait when the part runs out first. True while the part is to be held silent.
        /// </summary>
        private bool UpdatePart()
        {
            PartPlay part = _part;
            double now = AudioSettings.dspTime;
            float position = (float)(now - part.Origin);
            if (!part.Fetching && part.NextClip == null && part.SwapAt <= 0 && part.Failure == null
                && SonolusPreviewSlice.NeedsNext(position, part.Available))
            {
                part.Fetching = true;
                part.Chunks++;
                Log("chunk " + part.Chunks + " asked at " + Seconds(position) + " of " + Seconds(part.Available));
                FetchNextAsync(part).Forget();
            }

            if (part.SwapAt > 0)
            {
                if (now >= part.SwapAt + 0.05)
                {
                    CompleteSwap(part);
                }

                return false;
            }

            if (part.NextClip != null)
            {
                double at = now + SWAP_LEAD;
                float from = (float)(at - part.Origin);
                if (from >= part.Available - 0.05f)
                {
                    // What came in ran out: the longer clip picks up where it stopped, fading in.
                    Log("resumes at " + Seconds(part.Available) + " after waiting " + Seconds(from - part.Available));
                    from = part.Available;
                    part.Origin = at - from;
                }

                EnsureSource(ref _next);
                _next.clip = part.NextClip;
                _next.loop = part.NextIsWhole;
                _next.volume = _source.volume;
                _next.timeSamples = Mathf.Clamp((int)(from * part.NextClip.frequency), 0, part.NextClip.samples - 1);
                _next.PlayScheduled(at);
                _source.SetScheduledEndTime(at);
                part.SwapAt = at;
                part.Waiting = false;
                return false;
            }

            // Too late to schedule a change before the part runs out.
            if (position < part.Available - SWAP_LEAD)
            {
                return false;
            }

            if (!part.Waiting)
            {
                part.Waiting = true;
                Log("part about to run out at " + Seconds(part.Available) + "; fading out to wait for chunk " + part.Chunks);
            }

            if (part.Failure != null && position >= part.Available)
            {
                LastFailure = part.Failure;
                Debug.LogWarning("[Sonolus] Preview stopped without the next chunk: " + part.Failure);
                Stop(false);
            }

            return true;
        }

        private void CompleteSwap(PartPlay part)
        {
            AudioSource done = _source;
            _source = _next;
            _next = done;
            done.Stop();
            done.clip = null;
            Destroy(part.Clip);
            DeletePlayFile(part.ClipFile);
            AudioClip clip = part.NextClip;
            // As reported by timeSamples, which moves a mixer buffer at a time: tens of milliseconds either way is noise.
            double expected = (AudioSettings.dspTime - part.Origin) * clip.frequency;
            Log("took over at " + Seconds(part.SwapAt - part.Origin) + "; position off by " + Seconds((_source.timeSamples - expected) / clip.frequency));
            if (part.NextIsWhole)
            {
                _clip = clip;
                _clipFile = null;
                part.Clip = null;
                part.NextClip = null;
                ReleasePart();
                return;
            }

            part.Clip = clip;
            part.ClipFile = part.NextFile;
            part.Available = part.NextAvailable;
            part.NextClip = null;
            part.NextFile = null;
            part.SwapAt = 0;
        }

        private void Update()
        {
            bool hold = _part != null && !_stopping && UpdatePart();
            // Only while audible: the menu music keeps playing through the download, then crossfades.
            MenuMusic.Hold(this, IsPlaying);
            if (_source == null || !_source.isPlaying && _part == null)
            {
                return;
            }

            if (_loopStart > 0f)
            {
                if (_source.time >= _loopStart)
                {
                    _pastLoopStart = true;
                }
                else if (_pastLoopStart)
                {
                    // Looped back to the clip's start: past the silence again.
                    _source.time = _loopStart;
                    _pastLoopStart = false;
                }
            }

            float step = Time.unscaledDeltaTime / FADE;
            _fade = Mathf.Clamp01(_fade + (_stopping || hold ? -step : step));
            float gain = _fade * _fade;
            AudioSourceGain.Apply(_source, MusicVolume(), gain);
            if (_next != null && _next.clip != null)
            {
                AudioSourceGain.Apply(_next, MusicVolume(), gain);
            }

            if (_stopping && _fade <= 0f)
            {
                _source.Stop();
                _stopping = false;
                ReleaseClip();
            }
        }

        private void OnDisable()
        {
            Stop(false);
            MenuMusic.Hold(this, false);
        }

        private void OnDestroy()
        {
            CancelLoad();
            ReleasePart();
            ReleaseClip();
            if (_cache != null)
            {
                ClearPlayFiles(PlayDirectory);
            }
        }

        private void CancelLoad()
        {
            if (_load == null)
            {
                return;
            }

            _load.Cancel();
            _load.Dispose();
            _load = null;
        }

        /// <summary>
        /// Stops waiting for the next chunk of the playing part (a chunk under way still lands in the cache) and frees
        /// it; with <paramref name="keepPlaying"/> the part plays on as the clip to fade out.
        /// </summary>
        private void ReleasePart(bool keepPlaying = false)
        {
            PartPlay part = _part;
            if (part == null)
            {
                return;
            }

            _part = null;
            part.Cancel.Cancel();
            part.Cancel.Dispose();
            if (part.NextClip != null)
            {
                if (_next != null && _next.clip == part.NextClip)
                {
                    _next.Stop();
                    _next.clip = null;
                }

                Destroy(part.NextClip);
                if (!part.NextIsWhole) DeletePlayFile(part.NextFile);
                part.NextClip = null;
            }

            if (part.Clip == null)
            {
                return;
            }

            if (keepPlaying && _source != null && _source.clip == part.Clip && _source.isPlaying)
            {
                _clip = part.Clip;
                _clipFile = part.ClipFile;
                return;
            }

            if (_source != null && _source.clip == part.Clip)
            {
                _source.Stop();
                _source.clip = null;
            }

            Destroy(part.Clip);
            DeletePlayFile(part.ClipFile);
        }

        private void ReleaseClip()
        {
            if (_source != null && _source.clip == _clip)
            {
                _source.clip = null;
            }

            if (_next != null && _next.clip == _clip)
            {
                _next.Stop();
                _next.clip = null;
            }

            if (_clip != null)
            {
                Destroy(_clip);
                _clip = null;
            }

            DeletePlayFile(_clipFile);
            _clipFile = null;
        }

        private static void Log(string text) => Debug.Log("[Sonolus] Preview " + text);

        private static string Seconds(double seconds) => seconds.ToString("0.000", CultureInfo.InvariantCulture) + " s";

        private static float MusicVolume()
        {
            ApplicationLocalSettings settings = ApplicationLocalSettings.LoadFromStorage();
            ApplicationLocalSettings.VolumeSettings music = settings.LiveVolume ?? settings.SystemVolume;
            return Mathf.Clamp(music?.Bgm ?? 1f, 0f, AudioSourceGain.MAX_VOLUME);
        }
    }
}
