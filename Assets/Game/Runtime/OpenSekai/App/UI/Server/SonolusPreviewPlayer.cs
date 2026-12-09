using System;
using System.Collections.Generic;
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
    /// the whole song is not downloaded to listen to. The clip is downloaded once into
    /// <see cref="SonolusPreviewCache"/> (opening the level again plays it from there), decoded by Unity and looped
    /// at the 音乐音量 setting with a short fade at each end. A whole song can loop back to a point
    /// past the silence ahead of it rather than to its start.
    /// </summary>
    internal sealed class SonolusPreviewPlayer : MonoBehaviour
    {
        // Previews are usually under 1 MiB; 4 MiB leaves room yet holds no whole song, so a server that serves its
        // music as the preview cannot make every visit to the page download it (P2-12).
        internal const long MAX_BYTES = 4L * 1024 * 1024;
        private const float FADE = 0.4f;

        private AudioSource _source;
        private AudioClip _clip;

        private SonolusPreviewCache _cache;
        private CancellationTokenSource _load;
        private readonly Dictionary<string, UniTask<string>> _fetches = new Dictionary<string, UniTask<string>>();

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

        internal bool IsPlaying => _source != null && _source.isPlaying && !_stopping;

        internal bool IsLoading => _load != null;

        /// <summary>Why the last <see cref="Play(SonolusServerAddress, SonolusSrl, float, float)"/> did not start; null when it did or is under way.</summary>
        internal string LastFailure { get; private set; }

        /// <summary>Where clips are kept; the app's temporary cache folder unless a test gives another.</summary>
        internal SonolusPreviewCache Cache
        {
            get => _cache ??= new SonolusPreviewCache(Path.Combine(Application.temporaryCachePath, "SonolusPreview"));
            set => _cache = value;
        }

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
            CancelLoad();
            if (_source == null || !_source.isPlaying)
            {
                ReleaseClip();
                if (wasLoading)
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
                string path = cache.Find(server, resource);
                if (path == null && cache.HasLegacy(server, resource))
                {
                    path = await UniTask.RunOnThreadPool(() => cache.AdoptLegacy(server, resource), cancellationToken: cancellationToken);
                }

                if (path == null)
                {
                    // Stopping playback stops the wait, not the download: it still lands in the cache (P3-3).
                    path = await FetchAsync(cache, server, resource).AttachExternalCancellation(cancellationToken);
                    if (path == null)
                    {
                        _refused.TryGetValue(KeyOf(server, resource), out string reason);
                        throw new SonolusException(reason ?? "无法下载试听音乐。");
                    }
                }

                string fileExtension = Path.GetExtension(path);
                AudioType type = fileExtension == ".ogg" ? AudioType.OGGVORBIS : fileExtension == ".wav" ? AudioType.WAV : AudioType.MPEG;

                using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type))
                {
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
                    if (cancellationToken.IsCancellationRequested)
                    {
                        Destroy(clip);
                        return;
                    }

                    StartClip(clip, startSeconds, loopStartSeconds);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Sonolus] Preview failed: " + exception.Message);
                LastFailure = exception is SonolusException ? exception.Message : "无法播放试听音乐。";
                _load = null;
                StateChanged?.Invoke(false);
                return;
            }

            _load = null;
        }

        /// <summary>
        /// The cached file for <paramref name="resource"/>, downloading it when no download of it is under way;
        /// null when it could not be had. The download runs until the player is destroyed whoever stops waiting
        /// for it, so a page hidden mid-download keeps what was paid for, and a second play joins the first.
        /// </summary>
        private UniTask<string> FetchAsync(SonolusPreviewCache cache, SonolusServerAddress server, SonolusSrl resource)
        {
            string key = KeyOf(server, resource);
            if (_fetches.TryGetValue(key, out UniTask<string> fetch))
            {
                return fetch;
            }

            if (_refused.ContainsKey(key))
            {
                return UniTask.FromResult<string>(null);
            }

            fetch = DownloadAndStoreAsync(key, cache, server, resource, this.GetCancellationTokenOnDestroy()).Preserve();
            if (fetch.Status == UniTaskStatus.Pending)
            {
                _fetches[key] = fetch;
            }

            return fetch;
        }

        private static string KeyOf(SonolusServerAddress server, SonolusSrl resource) =>
            SonolusPreviewCache.NameOf(server, resource) ?? server.Key + "\n" + resource.Url;

        private async UniTask<string> DownloadAndStoreAsync(string key, SonolusPreviewCache cache, SonolusServerAddress server,
            SonolusSrl resource, CancellationToken cancellationToken)
        {
            try
            {
                byte[] bytes = await new SonolusClient(server).DownloadAsync(resource, MAX_BYTES, null, cancellationToken);
                string extension = SonolusLevelInstaller.AudioExtension(bytes) ?? throw SonolusException.NotAudio();
                // A long preview can be several megabytes: written on a worker thread.
                return await UniTask.RunOnThreadPool(() => cache.Store(server, resource, bytes, extension),
                    cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception exception)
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

                return null;
            }
            finally
            {
                _fetches.Remove(key);
            }
        }

        private void StartClip(AudioClip clip, float startSeconds, float loopStartSeconds)
        {
            if (_source == null)
            {
                _source = gameObject.AddComponent<AudioSource>();
                _source.playOnAwake = false;
                _source.priority = SoundManager.MUSIC_PRIORITY;
                _source.spatialBlend = 0f;
                _source.loop = true;
            }

            ReleaseClip();
            _clip = clip;
            _source.clip = clip;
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

        private void Update()
        {
            // Only while audible: the menu music keeps playing through the download, then crossfades.
            MenuMusic.Hold(this, IsPlaying);
            if (_source == null || !_source.isPlaying)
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
            _fade = Mathf.Clamp01(_fade + (_stopping ? -step : step));
            AudioSourceGain.Apply(_source, MusicVolume(), _fade * _fade);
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
            ReleaseClip();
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

        private void ReleaseClip()
        {
            if (_source != null && _source.clip == _clip)
            {
                _source.clip = null;
            }

            if (_clip != null)
            {
                Destroy(_clip);
                _clip = null;
            }
        }

        private static float MusicVolume()
        {
            ApplicationLocalSettings settings = ApplicationLocalSettings.LoadFromStorage();
            ApplicationLocalSettings.VolumeSettings music = settings.LiveVolume ?? settings.SystemVolume;
            return Mathf.Clamp(music?.Bgm ?? 1f, 0f, AudioSourceGain.MAX_VOLUME);
        }
    }
}
