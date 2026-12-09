using System;
using System.Collections.Generic;
using Sekai;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.NextSekai.Live
{
    /// <summary>
    /// Plays the Next SEKAI engine's sound effects with the original live's hit sounds: each upstream clip is the
    /// original's cue for the same thing, the resource pack's sound where it has one, through the note bus at the
    /// note volume. A clip whose cue is missing falls back as on the native NextRUSH+ path; one with no sound at all
    /// is reported missing, so the engine falls back on its own. Scheduled clips (autoplay) keep their spacing on
    /// the audio clock, as the original live's autoplay sounds do.
    /// </summary>
    internal sealed class NextSekaiSoundOutput : ISonolusSoundOutput
    {
        /// <summary>The upstream effect clips (sekai/lib/effect.py) and the original live's cues for them.</summary>
        private static readonly Dictionary<string, string> _cues = new Dictionary<string, string>
        {
            ["#STAGE"] = LiveSoundDefine.SE_LIVE_TAP,
            ["#PERFECT"] = LiveSoundDefine.SE_LIVE_PERFECT,
            ["#GREAT"] = LiveSoundDefine.SE_LIVE_GREAT,
            ["#GOOD"] = LiveSoundDefine.SE_LIVE_GOOD,
            ["#PERFECT_ALTERNATIVE"] = LiveSoundDefine.SE_LIVE_FLICK,
            ["#GREAT_ALTERNATIVE"] = LiveSoundDefine.SE_LIVE_FLICK,
            ["#GOOD_ALTERNATIVE"] = LiveSoundDefine.SE_LIVE_FLICK,
            ["#HOLD"] = LiveSoundDefine.SE_LIVE_LONG,
            ["Sekai Tick"] = LiveSoundDefine.SE_LIVE_CONNECT,
            ["Sekai Critical Tap"] = LiveSoundDefine.SE_LIVE_CRITICAL,
            ["Sekai Critical Flick"] = LiveSoundDefine.SE_LIVE_FLICK_CRITICAL,
            ["Sekai Critical Hold"] = LiveSoundDefine.SE_LIVE_LONG_CRITICAL,
            ["Sekai Critical Tick"] = LiveSoundDefine.SE_LIVE_CONNECT_CRITICAL,
            ["Sekai Trace"] = LiveSoundDefine.SE_LIVE_TRACE,
            ["Sekai Critical Trace"] = LiveSoundDefine.SE_LIVE_FRICTION_CRITICAL,
        };

        /// <summary>How far the scheduled clips' audio clock may drift from the frame clock before it is set again.</summary>
        private const double MAX_DRIFT_SECONDS = 0.04;

        private readonly string[] _clipCues;
        private int _anchorFrame = -1;
        private double _origin = double.NaN;
        private double _lead;
        private double _engineRate = 1.0;

        /// <param name="auto">
        /// Autoplay: the empty-lane sound is left out, as autoplay's fingers come down beside the notes they play.
        /// </param>
        public NextSekaiSoundOutput(IReadOnlyList<string> clipNames, bool auto)
        {
            _clipCues = new string[clipNames.Count];
            Available = new bool[clipNames.Count];
            SoundManager sound = SoundManager.Instance;
            for (int i = 0; i < clipNames.Count; i++)
            {
                string cue = CueOf(clipNames[i]);
                if (cue == null || (auto && cue == LiveSoundDefine.SE_LIVE_TAP)) continue;
                if (!sound.ExistsLiveCue(cue)) cue = LiveSoundDefine.NextRushFallbackCue(cue);
                if (!sound.ExistsLiveCue(cue)) continue;
                _clipCues[i] = cue;
                Available[i] = true;
            }
        }

        /// <summary>For each clip, whether it has a sound.</summary>
        public bool[] Available { get; }

        /// <summary>Engine seconds per wall-clock second (playbackRate / timeScale) for DSP-time conversion.</summary>
        public double EngineRate
        {
            get => _engineRate;
            set
            {
                if (value > 0.0 && !double.IsInfinity(value) && !double.IsNaN(value) && _engineRate != value)
                {
                    _engineRate = value;
                    _origin = double.NaN;
                }
            }
        }

        /// <summary>The original live's cue for an upstream clip; null for one it has none for.</summary>
        internal static string CueOf(string clipName) => clipName != null && _cues.TryGetValue(clipName, out string cue) ? cue : null;

        /// <summary>
        /// The engine time of the frame the clips are played on. A clip due at engine time t sounds a fixed lead
        /// after the audio clock's reading for t, so a frame's worth of scheduled clips keep their spacing.
        /// </summary>
        public void BeginFrame(double now)
        {
            if (_anchorFrame == UnityEngine.Time.frameCount) return;
            _anchorFrame = UnityEngine.Time.frameCount;
            double origin = AudioSettings.dspTime - now / _engineRate;
            if (!double.IsNaN(_origin) && Math.Abs(origin - _origin) <= MAX_DRIFT_SECONDS) return;
            AudioSettings.GetDSPBufferSize(out int frames, out _);
            _origin = origin;
            _lead = Math.Clamp(UnityEngine.Time.unscaledDeltaTime, 1f / 60, .1f) + 2d * frames / AudioSettings.outputSampleRate;
        }

        public uint Play(int clipId, bool loop, double at)
        {
            string cue = _clipCues[clipId];
            if (cue == null) return 0;
            SoundManager sound = SoundManager.Instance;
            if (loop) return sound.PlayHoldLoop(cue);
            double dspTime = double.IsNaN(at) || double.IsNaN(_origin) ? 0 : _origin + _lead + at / _engineRate;
            sound.PlayIngameSEOneShot(cue, 0, dspTime);
            return 0;
        }

        public void Stop(uint playback) => SoundManager.Instance.StopSE(playback);
    }
}
