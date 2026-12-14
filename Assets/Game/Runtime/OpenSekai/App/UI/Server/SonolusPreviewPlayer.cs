using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.Shared.Localization;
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
        private SonolusPreviewDownloads _downloads;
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

        /// <summary>They run until the player is destroyed, whatever stops playing meanwhile (P3-3).</summary>
        private SonolusPreviewDownloads Downloads => _downloads ??= new SonolusPreviewDownloads(this.GetCancellationTokenOnDestroy());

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
                Log("stopped at " + Seconds(AudioSettings.dspTime - _part.Origin) + " with " + _part.Piece.Length + " B of "
                    + (_part.Piece.Total >= 0 ? _part.Piece.Total + " B" : "an unknown length") + " in, after " + _part.Chunks + " chunk(s)");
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

                SonolusPreviewPiece piece = null;
                if (path == null && part == null)
                {
                    // Stopping playback stops the wait, not the download: it still lands in the cache (P3-3).
                    piece = await (whole ? Downloads.WholeAsync(cache, server, resource) : Downloads.NextAsync(cache, server, resource, null))
                        .AttachExternalCancellation(cancellationToken);
                }
                else if (path == null)
                {
                    // Failing to read it says nothing against it: it stays for the next play.
                    byte[] bytes = await UniTask.RunOnThreadPool(() => File.ReadAllBytes(part), cancellationToken: cancellationToken);
                    piece = SonolusPreviewPiece.Part(bytes, bytes.Length, Path.GetExtension(part));
                }

                // More than once only when the first chunk holds too little to play and the rest comes in part.
                while (path == null && piece.Whole == null)
                {
                    if (piece.Failure != null)
                    {
                        throw new SonolusException(piece.Failure);
                    }

                    PartPlay play = await LoadPartAsync(server, resource, piece, cancellationToken);
                    if (play != null)
                    {
                        StartPart(play);
                        return;
                    }

                    piece = await Downloads.NextAsync(cache, server, resource, piece, rest: true).AttachExternalCancellation(cancellationToken);
                }

                path ??= piece.Whole;
                AudioClip clip = await DecodeAsync(server, resource, path, cancellationToken);
                StartClip(clip, startSeconds, loopStartSeconds);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Sonolus] Preview failed: " + exception.Message);
                LastFailure = exception is SonolusException ? exception.Message : L.T("无法播放试听音乐。");
                _load?.Dispose();
                _load = null;
                StateChanged?.Invoke(false);
            }
        }

        /// <summary>
        /// Decodes a part to play; null when it is too little to play on its own (a WAV's first chunk can be a third of
        /// a second, and a large cover can fill an MP3's).
        /// </summary>
        private async UniTask<PartPlay> LoadPartAsync(SonolusServerAddress server, SonolusSrl resource, SonolusPreviewPiece piece,
            CancellationToken cancellationToken)
        {
            if (SonolusPreviewSlice.IsOnlyTags(piece.Bytes, piece.Length, piece.Extension))
            {
                return null;
            }

            string playFile = await WritePlayFileAsync(piece.Bytes, piece.Length, piece.Extension, cancellationToken);
            AudioClip clip;
            try
            {
                clip = await DecodeAsync(server, resource, playFile, cancellationToken);
            }
            catch
            {
                DeletePlayFile(playFile);
                throw;
            }

            float available = AvailableSeconds(clip, piece);
            Log("part of " + piece.Length + " B: " + Seconds(available) + " to play (decoder says " + Seconds(clip.length) + ")");
            if (available >= SonolusPreviewSlice.MIN_PLAYED_SECONDS)
            {
                return new PartPlay(server, resource, piece, clip, playFile, available);
            }

            Destroy(clip);
            DeletePlayFile(playFile);
            return null;
        }

        /// <summary>
        /// As <see cref="LoadClipAsync"/>. A clip, or part of one, that cannot be decoded stays in the cache, where every
        /// later play finds it, and nothing more of it is asked for: it would be the same again.
        /// </summary>
        private async UniTask<AudioClip> DecodeAsync(SonolusServerAddress server, SonolusSrl resource, string path, CancellationToken cancellationToken)
        {
            try
            {
                return await LoadClipAsync(path, cancellationToken);
            }
            catch (SonolusException exception)
            {
                Downloads.Refuse(server, resource, exception.Message);
                throw;
            }
        }

        /// <summary>
        /// Decodes a clip on disk as it plays; throws <see cref="SonolusException"/> when Unity cannot,
        /// <see cref="IOException"/> when the file cannot be read, and when cancelled.
        /// </summary>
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

            if (request.result != UnityWebRequest.Result.Success && request.result != UnityWebRequest.Result.DataProcessingError)
            {
                throw new IOException(request.error);
            }

            if (request.result != UnityWebRequest.Result.Success)
            {
                throw new SonolusException(L.T("无法播放试听音乐。"));
            }

            AudioClip clip;
            using (FrameSpans.Measure("preview.clip")) clip = DownloadHandlerAudioClip.GetContent(request);
            if (clip == null)
            {
                throw new SonolusException(L.T("无法播放试听音乐。"));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                Destroy(clip);
                throw new OperationCanceledException(cancellationToken);
            }

            return clip;
        }

        /// <summary>
        /// Seconds of audio in a part: for an MP3 counted from its whole frames, as a VBR file's decoder gives the whole
        /// file's length from its Xing header (see <see cref="SonolusPreviewSlice.Mp3Seconds(byte[], int)"/>).
        /// </summary>
        private static float AvailableSeconds(AudioClip clip, SonolusPreviewPiece piece) => piece.Extension == ".mp3"
            ? Mathf.Min(clip.length, SonolusPreviewSlice.Mp3Seconds(piece.Bytes, piece.Length)) : clip.length;

        /// <summary>
        /// Writes a copy of the first <paramref name="length"/> bytes to play from; returns its path. Cancelled or failed,
        /// it leaves none behind.
        /// </summary>
        private async UniTask<string> WritePlayFileAsync(byte[] bytes, int length, string extension, CancellationToken cancellationToken)
        {
            string directory = PlayDirectory;
            bool clear = !_playFilesCleared;
            _playFilesCleared = true;
            string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + extension);
            try
            {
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
            }
            catch
            {
                // Cancelled while it was written, it is there all the same.
                DeletePlayFile(path);
                throw;
            }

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

        /// <summary>The part of a clip that has come in, playing while the next chunk is asked for and loaded.</summary>
        private sealed class PartPlay
        {
            internal PartPlay(SonolusServerAddress server, SonolusSrl resource, SonolusPreviewPiece piece, AudioClip clip, string clipFile, float available)
            {
                Server = server;
                Resource = resource;
                Piece = piece;
                Clip = clip;
                ClipFile = clipFile;
                Available = available;
            }

            internal SonolusServerAddress Server { get; }
            internal SonolusSrl Resource { get; }

            /// <summary>What has come in.</summary>
            internal SonolusPreviewPiece Piece { get; set; }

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
        /// Gets the chunk after what has come in and loads the longer part (or, after the last chunk, the whole clip)
        /// for <see cref="UpdatePart"/> to switch to. The download runs on when the preview is stopped.
        /// </summary>
        private async UniTaskVoid FetchNextAsync(PartPlay part)
        {
            CancellationToken cancellationToken = part.Cancel.Token;
            string copy = null;
            try
            {
                SonolusPreviewPiece piece = await Downloads.NextAsync(Cache, part.Server, part.Resource, part.Piece)
                    .AttachExternalCancellation(cancellationToken);
                if (piece.Failure != null)
                {
                    part.Failure = piece.Failure;
                    return;
                }

                bool whole = piece.Whole != null;
                if (!whole)
                {
                    // Not given up halfway, which would leave the file: stopped meanwhile, the next step deletes it.
                    copy = await WritePlayFileAsync(piece.Bytes, piece.Length, piece.Extension, this.GetCancellationTokenOnDestroy());
                }

                AudioClip clip = await DecodeAsync(part.Server, part.Resource, copy ?? piece.Whole, cancellationToken);
                float available = whole ? clip.length : AvailableSeconds(clip, piece);
                Log("chunk " + part.Chunks + " in: " + (whole ? "the whole clip" : piece.Length + " B") + ", " + Seconds(available) + " to play");
                if (!whole && available < part.Available + SonolusPreviewSlice.MIN_ADDED_SECONDS)
                {
                    // Broken from here on, or made to look so: each further chunk would be asked for at once, for nothing.
                    Destroy(clip);
                    DeletePlayFile(copy);
                    part.Failure = L.T("试听音乐不完整。");
                    Downloads.Refuse(part.Server, part.Resource, part.Failure);
                    return;
                }

                if (!whole && available < part.Available + SonolusPreviewSlice.MIN_CHUNK_SECONDS)
                {
                    Downloads.TakeRestNext(part.Server, part.Resource);
                }

                part.Piece = piece;
                part.NextClip = clip;
                part.NextFile = copy;
                part.NextIsWhole = whole;
                part.NextAvailable = available;
            }
            catch (OperationCanceledException)
            {
                DeletePlayFile(copy);
            }
            catch (Exception exception)
            {
                DeletePlayFile(copy);
                Debug.LogWarning("[Sonolus] Preview chunk failed: " + exception.Message);
                part.Failure = exception is SonolusException ? exception.Message : L.T("无法播放试听音乐。");
            }
            finally
            {
                part.Fetching = false;
            }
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
