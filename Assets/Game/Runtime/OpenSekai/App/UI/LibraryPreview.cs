using OpenSekai.Shared.Diagnostics;
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Audio;
using OpenSekai.Shared.Packages;
using Sekai;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Loops a short preview of the selected package. A new selection fades the old preview out
    /// while the new one loads and fades in. Quick switches leave several old previews fading at
    /// once, each from wherever its own fade had reached; past <see cref="MaxFading"/> the quietest
    /// is dropped. Volume follows the 音乐音量 setting and, with 响度平均 on, the song's loudness.
    /// </summary>
    internal sealed class LibraryPreview : MonoBehaviour
    {
        private const float PREVIEW_LENGTH = 15f;

        /// <summary>Old previews allowed to fade at once; with the current one that is four layers.</summary>
        private const int MAX_FADING = 3;

        private readonly List<Voice> _fading = new List<Voice>();
        private readonly Stack<AudioSource> _freeSources = new Stack<AudioSource>();
        private Voice _current;
        private CancellationTokenSource _load;
        private LibraryDetailPanel _detail;
        private SongPackageItemKey _selection;
        private long _lengthMs;
        private Func<bool> _isStill;
        private float _selectedAt;
        private bool _loading;

        /// <param name="isStill">Whether the page has stopped moving; a loaded preview waits for it to start.</param>
        internal float PlaybackSeconds => _current?.Time ?? 0;
        internal bool IsAudible => _current != null && _current.Source.isPlaying && _current.Gain > 0;

        internal void Initialize(LibraryDetailPanel detail, Func<bool> isStill = null)
        {
            _detail = detail;
            _isStill = isStill;
        }

        /// <summary>The detail card's change of song has played out and the page is still.</summary>
        private bool CanStart() =>
            Time.unscaledTime - _selectedAt >= LibraryTheme.Motion.SLOW && (_isStill == null || _isStill());

        internal void Select(SongPackageItem item) => SelectSegment(item, null, null);

        internal void SelectSegment(SongPackageItem item, double? from, double? to)
        {
            var selection = LibraryModel.IsPlayable(item) && item?.Entry != null
                ? new SongPackageItemKey(item.Entry.AudioPath, item.LastWriteTime, from, to)
                : default;
            if (_selection.Equals(selection))
            {
                _detail?.SetAudioLength(_lengthMs);
                return;
            }

            FadeOutCurrent();
            if (selection.Path == null || !isActiveAndEnabled)
            {
                return;
            }

            _selection = selection;
            _selectedAt = Time.unscaledTime;
            _loading = true;
            HoldMenuMusic();
            _load = new CancellationTokenSource();
            PlayAsync(item.Entry, item.LoudnessLufs, from, to, _load.Token).Forget();
        }

        /// <summary>Silences every voice at once; used when the page leaves the library.</summary>
        internal void StopPreview()
        {
            CancelLoad();
            ReleaseVoice(_current);
            _current = null;
            foreach (Voice voice in _fading)
            {
                ReleaseVoice(voice);
            }

            _fading.Clear();
            _detail?.SetPreviewProgress(null);
            HoldMenuMusic();
        }

        /// <summary>
        /// The menu music stays down from a selection until its preview has stopped, loading included,
        /// so it only comes back when no playable song is selected or the page has left the library.
        /// </summary>
        private void HoldMenuMusic() => MenuMusic.Hold(this, _loading || _current != null);

        /// <summary>Hands the playing preview to the fade-out list and forgets the selection.</summary>
        private void FadeOutCurrent()
        {
            CancelLoad();
            _detail?.SetPreviewProgress(null);
            if (_current != null)
            {
                _current.Target = 0f;
                _fading.Add(_current);
                _current = null;
            }

            while (_fading.Count > MAX_FADING)
            {
                int quietest = 0;
                for (int i = 1; i < _fading.Count; i++)
                {
                    if (_fading[i].Gain < _fading[quietest].Gain)
                    {
                        quietest = i;
                    }
                }

                ReleaseVoice(_fading[quietest]);
                _fading.RemoveAt(quietest);
            }

            // A new selection holds it again in the same call, so switching songs never lets the music in.
            HoldMenuMusic();
        }

        private void CancelLoad()
        {
            _loading = false;
            _selection = default;
            _lengthMs = 0;
            _load?.Cancel();
            _load?.Dispose();
            _load = null;
        }

        private async UniTaskVoid PlayAsync(SongPackage package, float? lufs, double? from, double? to, CancellationToken token)
        {
            AudioClip clip = null;
            try
            {
                clip = await PackageAudio.LoadClipAsync(package, token, stream: true);
                if (token.IsCancellationRequested || clip == null || clip.samples == 0)
                {
                    Destroy(clip);
                    return;
                }

                _lengthMs = (long)(clip.length * 1000);
                using (FrameSpans.Measure("preview.length")) _detail?.SetAudioLength(_lengthMs);

                float start = from.HasValue
                    ? Mathf.Clamp((float)from.Value, 0f, Mathf.Max(0f, clip.length - 0.2f))
                    : PreviewStart(package.Manifest.previewStartTimeSec, clip.length);
                float end = to.HasValue ? Mathf.Clamp((float)to.Value, Mathf.Min(start + 0.2f, clip.length), clip.length)
                    : Mathf.Min(start + PREVIEW_LENGTH, clip.length);
                // Starting the stream holds the frame, so it waits for a frame where nothing on screen moves.
                if (Application.isPlaying) await UniTask.WaitUntil(CanStart, cancellationToken: token);
                AudioSource source = TakeSource();
                source.clip = clip;
                source.volume = 0f;
                using (FrameSpans.Measure("preview.seek")) source.timeSamples = Mathf.Min(clip.samples - 1, Mathf.FloorToInt(start * clip.frequency));
                using (FrameSpans.Measure("preview.play")) source.Play();
                _current = new Voice(source, clip, start, end, lufs);
                clip = null;
                _detail?.SetPreviewProgress(0f);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Selection changed or the page stopped previewing.
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Library] Could not play the preview: " + exception.Message);
            }
            finally
            {
                Destroy(clip);
                if (!token.IsCancellationRequested)
                {
                    // Playing now, or failed: either way the menu music follows _current from here.
                    _loading = false;
                    HoldMenuMusic();
                }
            }
        }

        /// <summary>
        /// Where the preview starts: the package's own preview point when it set one, otherwise the
        /// middle <see cref="PreviewLength"/> seconds, since songs usually open on a quiet intro.
        /// </summary>
        internal static float PreviewStart(float manifestStart, float clipLength)
        {
            if (!float.IsNaN(manifestStart) && manifestStart > 0f && manifestStart < clipLength)
            {
                return manifestStart;
            }

            return clipLength > PREVIEW_LENGTH ? (clipLength - PREVIEW_LENGTH) * 0.5f : 0f;
        }

        private void Update()
        {
            float step = Time.unscaledDeltaTime / LibraryTheme.Motion.PREVIEW_FADE;
            float volume = MusicVolume();

            for (int i = _fading.Count - 1; i >= 0; i--)
            {
                Voice voice = _fading[i];
                if (!voice.Step(step, volume))
                {
                    ReleaseVoice(voice);
                    _fading.RemoveAt(i);
                }
            }

            if (_current == null)
            {
                return;
            }

            float time = _current.Time;
            float fade = LibraryTheme.Motion.PREVIEW_FADE;
            if (_current.End - _current.Start > 2f * fade && time >= _current.End - fade)
            {
                // Ease out at the end of the segment instead of cutting off.
                _current.Target = 0f;
            }

            _current.Step(step, volume);
            bool ended = time >= _current.End || !_current.Source.isPlaying || (_current.Target <= 0f && _current.Gain <= 0f);
            if (ended)
            {
                // Seeking the streamed clip back holds the frame like starting it, so the loop
                // waits silently for the page to be still. A new selection fades this voice out as usual.
                _current.Target = 0f;
                if (_isStill == null || _isStill())
                {
                    using (FrameSpans.Measure("preview.loop")) _current.Restart();
                    time = _current.Start;
                }
            }

            _detail?.SetPreviewProgress(Mathf.InverseLerp(_current.Start, _current.End, time));
        }

        private void OnDisable() => StopPreview();

        /// <summary>
        /// The 音乐音量 row in settings writes the live volume, so the preview reads the same value;
        /// it is read every frame and a change is heard at once.
        /// </summary>
        private static float MusicVolume()
        {
            ApplicationLocalSettings settings = ApplicationLocalSettings.LoadFromStorage();
            ApplicationLocalSettings.VolumeSettings music = settings.LiveVolume ?? settings.SystemVolume;
            return Mathf.Clamp(music?.Bgm ?? 1f, 0f, AudioSourceGain.MAX_VOLUME);
        }

        private AudioSource TakeSource()
        {
            if (_freeSources.Count > 0)
            {
                return _freeSources.Pop();
            }

            AudioSource source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.priority = SoundManager.MUSIC_PRIORITY;
            source.spatialBlend = 0f;
            return source;
        }

        private void ReleaseVoice(Voice voice)
        {
            if (voice == null)
            {
                return;
            }

            if (voice.Source != null)
            {
                voice.Source.Stop();
                voice.Source.clip = null;
                _freeSources.Push(voice.Source);
            }

            Destroy(voice.Clip);
        }

        private sealed class Voice
        {
            internal readonly AudioSource Source;
            internal readonly AudioClip Clip;
            internal readonly float Start;
            internal readonly float End;
            private readonly float? _lufs;
            internal float Target = 1f;
            private float _gain;

            internal float Gain => _gain;

            internal Voice(AudioSource source, AudioClip clip, float start, float end, float? lufs)
            {
                _lufs = lufs;
                Source = source;
                Clip = clip;
                Start = start;
                End = end;
            }

            internal float Time => (float)Source.timeSamples / Clip.frequency;

            /// <summary>Goes back to the start of the segment and fades in from silence.</summary>
            internal void Restart()
            {
                Source.timeSamples = Mathf.Min(Clip.samples - 1, Mathf.FloorToInt(Start * Clip.frequency));
                if (!Source.isPlaying)
                {
                    Source.Play();
                }

                _gain = 0f;
                Source.volume = 0f;
                Target = 1f;
            }

            /// <summary>Moves the gain toward its target; false once the voice is silent or stopped.</summary>
            internal bool Step(float step, float volume)
            {
                _gain = Mathf.MoveTowards(_gain, Target, step);
                // Squared gain sounds closer to an even fade than a linear ramp of the amplitude.
                // The setting is read each frame, so turning 响度平均 on or off is heard at once.
                AudioSourceGain.Apply(Source, volume, LoudnessNormalization.GainFor(_lufs) * _gain * _gain);
                return Source.isPlaying && !(Target <= 0f && _gain <= 0f);
            }
        }

        private readonly struct SongPackageItemKey
        {
            internal readonly string Path;
            private readonly DateTime _version;
            private readonly double? _from;
            private readonly double? _to;

            internal SongPackageItemKey(string path, DateTime version, double? from, double? to)
            {
                Path = path;
                _version = version;
                _from = from;
                _to = to;
            }

            internal bool Equals(SongPackageItemKey other) =>
                string.Equals(Path, other.Path, StringComparison.Ordinal) && _version == other._version
                && _from == other._from && _to == other._to;
        }
    }
}
