using System;
using CriWare;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.MaterialPacks;
using Sekai.Core.Live;
using UnityEngine;

namespace Sekai.Live
{
    public enum LiveCompanionPose
    {
        Idle, Celebrate, Break, LowLife, Clear, FullCombo, AllPerfect, Failure, Hello, Coach, Memory
    }

    /// <summary>Consumes the live's displayed score. A practice jump establishes a new baseline.</summary>
    internal sealed class LiveCompanionState
    {
        private const int COMBO_STEP = 50;
        private const int MIN_SPOKEN_BREAK_COMBO = 10;
        private readonly float _breakDuration;
        private readonly float _celebrateDuration;
        internal bool ResultsOnly { get; set; }
        internal bool Finished => _result.HasValue;
        internal bool ContinuousIdle { get; set; }
        private int _combo;
        private bool _lowLife;
        private float _until;
        private LiveCompanionPose? _reaction;
        private LiveCompanionPose? _result;

        internal bool Paused { get; set; }
        internal float Time { get; private set; }
        internal LiveCompanionPose Pose => ContinuousIdle ? LiveCompanionPose.Idle : _result ?? _reaction ?? (_lowLife ? LiveCompanionPose.LowLife : LiveCompanionPose.Idle);

        internal LiveCompanionState(float breakDuration = .75f, float celebrateDuration = .85f)
        {
            _breakDuration = breakDuration;
            _celebrateDuration = celebrateDuration;
        }

        internal void Reset(int combo = 0)
        {
            _combo = combo;
            _lowLife = false;
            _until = 0f;
            _reaction = _result = null;
            Time = 0f;
            Paused = false;
        }

        internal void Advance(float seconds)
        {
            if (Paused) return;
            Time += seconds;
            if (Time >= _until) _reaction = null;
        }

        internal LiveCompanionPose? Combo(int value)
        {
            if (ResultsOnly || _result.HasValue || Paused) return null;
            int previous = _combo;
            _combo = value;
            if (value < previous)
            {
                if (_reaction == LiveCompanionPose.Break) return null;
                React(LiveCompanionPose.Break, _breakDuration);
                return previous >= MIN_SPOKEN_BREAK_COMBO ? LiveCompanionPose.Break : null;
            }
            else if (value / COMBO_STEP > previous / COMBO_STEP && !_reaction.HasValue)
            {
                React(LiveCompanionPose.Celebrate, _celebrateDuration);
                return LiveCompanionPose.Celebrate;
            }
            return null;
        }

        // Establish a reproducible score without rewinding the model clock.
        internal LiveCompanionPose? Rehearse(LiveCompanionPose trigger)
        {
            _reaction = null;
            _combo = 49;
            Life(trigger == LiveCompanionPose.LowLife ? 20 : 100, 100);
            return trigger switch
            {
                LiveCompanionPose.Break => Combo(0),
                LiveCompanionPose.Celebrate => Combo(50),
                _ => null
            };
        }

        internal void Life(int value, int full)
        {
            // Hysteresis keeps the portrait steady when life hovers near the threshold.
            _lowLife = !ResultsOnly && full > 0 && (long)value * 100 <= (long)full * (_lowLife ? 32 : 25);
        }

        internal void Result(LiveResultAnimationType type)
        {
            _result = type switch
            {
                LiveResultAnimationType.Clear => LiveCompanionPose.Clear,
                LiveResultAnimationType.FullCombo => LiveCompanionPose.FullCombo,
                LiveResultAnimationType.AllPerfect => LiveCompanionPose.AllPerfect,
                LiveResultAnimationType.Failure or LiveResultAnimationType.LifeZero => LiveCompanionPose.Failure,
                _ => null
            };
            if (_result.HasValue) _reaction = null;
        }

        internal void React(LiveCompanionPose pose, float seconds)
        {
            _reaction = pose;
            _until = Time + seconds;
        }
    }

    // Independent of the pose state. A voice never interrupts a continuous idle.
    public sealed class CrewSpeech
    {
        public const string START = "crew.start";
        public const string COMBO = "crew.combo";
        public const string ENCORE = "crew.encore";
        internal bool Active { get; set; }
        private int _praisedAt;
        private bool _encore;
        public const string BREAK = "crew.break";
        public const string LOW = "crew.low";
        private bool _started, _low, _praised, _encouraged, _warned;
        private int _combo;

        internal void Reset(int combo)
        {
            _combo = combo;
            _started = combo != 0;
            _low = _praised = _encouraged = _warned = _encore = false;
        }

        internal string Start(float time)
        {
            if (_started || !float.IsFinite(time) || time < 0) return null;
            _started = true;
            return time < .5f ? START : null;
        }

        internal string Combo(int value)
        {
            int old = _combo;
            _combo = value;
            if (value < old && old >= 50 && !_low && !_encouraged) return BREAK;
            if (value / 50 > old / 50 && !_low)
            {
                if (!_praised) return COMBO;
                if (Active && !_encore && value - _praisedAt >= 200) return ENCORE;
            }
            return null;
        }

        internal string Life(int value, int full)
        {
            bool wasLow = _low;
            _low = full > 0 && (long)value * 100 <= (long)full * (_low ? 32 : 25);
            return value > 0 && _low && !wasLow && !_warned ? LOW : null;
        }

        internal void Played(string cue)
        {
            if (cue == COMBO) { _praised = true; _praisedAt = _combo; }
            if (cue == ENCORE) _encore = true;
            if (cue == BREAK) _encouraged = true;
            if (cue == LOW) _warned = true;
        }
    }

    /// <summary>Accumulate fractional frame time without issuing catch-up bursts after stalls.</summary>
    public struct CompanionCadence
    {
        private double _credit;

        public bool Due(float delta, int fps)
        {
            if (fps <= 0) return true;
            double period = 1d / fps;
            _credit += delta;
            if (_credit + 1e-7 < period) return false;
            _credit = Math.Max(0, _credit - period);
            if (_credit >= period) _credit %= period;
            return true;
        }
    }

    public sealed class LiveCompanionView : IDisposable
    {
        private const float VOICE_INTERVAL = 5f;
        private readonly Transform _host;
        private readonly LiveCompanionModel _model;
        private readonly LiveMaterialAudio _voiceAudio;
        private readonly LiveSettingData _settings;
        private Vector3 _anchor;
        private float _scale;
        private float _poseAt;
        private bool _songDriven;
        private readonly LiveHudSkin _skin;
        private readonly CrewSpeech _speech = new();
        private float _chartTime;
        private int _reportedStage = -1;

        internal void SyncSong(float time)
        {
            if (_reportedStage != CurrentStage && LiveTrace.Enabled && LiveTrace.RoundId != null)
            {
                _reportedStage = CurrentStage;
                Report("stage", _showModel ? "model" : "hidden");
            }
            if (_skin.CompanionAsset.Speech.Length > 0 && !State.Paused && !State.Finished) SpeakCrew(_speech.Start(time));
            if (!State.Paused && !State.Finished && float.IsFinite(time))
                _model.Director?.Sync(Mathf.Max(0f, time), _skin.SongEnd);
            if (_songDriven && !State.Paused && !State.Finished && float.IsFinite(time))
                _chartTime = Mathf.Max(0f, time);
        }
        private float _alpha = 1f;
        private CompanionCadence _liveCadence;
        private readonly int _liveLimit;
        private bool _showModel;
        private LiveCompanionPose? _shown;
        private CriAtomExPlayback _voicePlayback;
        private readonly float[] _levels = new float[256];
        private float _voiceReadyAt;
        private bool _preferAlternateVoice;

        internal LiveCompanionState State { get; }

        private LiveCompanionView(Transform host, LiveCompanionModel model, LiveHudSkin skin,
            LiveMaterialAudio audio, LiveSettingData settings)
        {
            _settings = settings ?? new LiveSettingData();
            _skin = skin;
            _speech.Active = _settings.CompanionInteraction == LiveSettingData.InteractionStyle.Active;
            _voiceAudio = audio;
            _host = host;
            _model = model;
            _liveLimit = _settings.LightCompanion(SystemInfo.systemMemorySize, SystemInfo.processorCount) ? 30 : 60;
            SetAlpha(1f);
            _model.ConfigureStages(skin.PerformanceMode, skin.InitialStage);
            _songDriven = skin.PerformanceMode == CompanionPerformanceMode.Song && skin.PerformanceCues is { Length: > 0 };
            if (_songDriven) _model.ConfigureSong(skin.PerformanceCues);
            State = new LiveCompanionState(_model.ReactionDuration(LiveCompanionPose.Break),
                _model.ReactionDuration(LiveCompanionPose.Celebrate));
            _model.gameObject.SetActive(false);
            State.ResultsOnly = skin.ResultsOnly;
            State.ContinuousIdle = skin.ContinuousIdle;
            Draw(0f);
        }

        public static LiveCompanionView Create(Transform root, LiveHudSkin skin, LiveMaterialAudio audio = null,
            LiveSettingData settings = null)
        {
            if (root == null || skin?.CompanionAsset == null || skin.CompanionFiles == null) return null;
            var host = new GameObject("Live companion") { layer = root.gameObject.layer };
            host.transform.SetParent(root, false);
            var model = LiveCompanionModel.Create(host.transform, skin);
            if (model != null && model.Supported) return new LiveCompanionView(host.transform, model, skin, audio, settings);
            UnityEngine.Object.Destroy(host);
            return null;
        }

        internal void Combo(int value)
        {
            if (!State.Paused && !State.Finished) _model.Director?.Combo(value);
            var reaction = State.Combo(value);
            if (_skin.CompanionAsset.Speech.Length > 0) SpeakCrew(_speech.Combo(value));
            else Speak(reaction);
        }

        internal void Life(int value, int full)
        {
            State.Life(value, full);
            if (!State.Paused && !State.Finished)
                _model.Director?.Life(value > 0 && full > 0 && (long)value * 4 <= full);
            if (_skin.CompanionAsset.Speech.Length > 0) SpeakCrew(_speech.Life(value, full));
        }

        internal void Complete(LiveResultAnimationType type)
        {
            State.Result(type);
            if (!State.Finished) return;
            LiveHudSkin.CompletedStage = (_skin.CompanionSource, CurrentStage);
            Report("finish", type.ToString());
        }

        private void SpeakCrew(string cue)
        {
            if (cue == null) return;
            if (!_settings.CompanionVoiceEnabled || _settings.CompanionVoiceVolume <= 0)
            {
                Report(cue, "disabled");
                return;
            }
            string playbackCue = cue;
            if (_skin.StageCues != null)
            {
                int stage = CurrentStage;
                if ((uint)stage >= _skin.StageCues.Length || _skin.StageCues[stage] == null ||
                    !_skin.StageCues[stage].TryGetValue(cue, out playbackCue))
                {
                    Report(cue, "no-match");
                    return;
                }
            }
            string reason = State.Paused || State.Finished ? "inactive" :
                State.Time < _voiceReadyAt ? "cooldown" :
                _voiceAudio == null || !_voiceAudio.Contains(playbackCue) ? "unavailable" :
                !Visible ? "hidden" :
                _voicePlayback.GetStatus() is CriAtomExPlayback.Status.Prep or CriAtomExPlayback.Status.Playing ? "busy" : null;
            if (reason != null)
            {
                Report(cue, reason, playbackCue);
                return;
            }
            _voicePlayback = SoundManager.Instance.PlayCompanionVoice(_voiceAudio, playbackCue, _settings.CompanionVoiceVolume);
            Report(cue, _voicePlayback.id == 0 ? "failed" : "started", playbackCue);
            if (_voicePlayback.id == 0) return;
            _speech.Played(cue);
            LastVoice = cue;
            _voiceReadyAt = State.Time + (_speech.Active ? 8f : 12f);
        }

        private void Report(string cue, string status, string alias = null)
        {
            if (!LiveTrace.Enabled || LiveTrace.RoundId == null) return;
            string clip = alias != null && _skin.CrewClipIds.TryGetValue(alias, out var id) ? id : "-";
            LiveTrace.WritePerformance($"[CompanionReport] ms={Mathf.RoundToInt(State.Time * 1000)} stage={CurrentStage + 1} cue={cue} status={status} clip={clip} mode={_skin.PerformanceMode}");
        }

        public string LastVoice { get; private set; }
        public string MotionInfo => $"{State.Pose} {State.Time - _poseAt:F1}s · {_model?.MotionInfo}";
        public void Rehearse(LiveCompanionPose trigger)
        {
            StopPreviewVoice();
            Speak(State.Rehearse(trigger));
            Draw(0f);
        }

        public void PreviewFinish() => _model?.FinishPerformance();

        public int CurrentStage => _model?.CurrentStage ?? 0;
        public void ConfigureStages(CompanionPerformanceMode mode, int start)
        {
            _model?.ConfigureStages(mode, start);
            _shown = null;
            Draw(0f);
        }
        public bool ContinuousIdle => State.ContinuousIdle;
        public bool PreviewNextStage() => _showModel && State.ContinuousIdle &&
            _model.PreviewNextStage(State.Time - _poseAt);
        public bool ShowingModel => _showModel;
        public bool Visible => _showModel;

        public void Preview(LiveCompanionPose pose, int voice)
        {
            if ((uint)pose > (uint)LiveCompanionPose.Memory) return;
            if (!State.ContinuousIdle)
            {
                _shown = null;
                bool holdResult = _skin.HoldResult && pose is (LiveCompanionPose.Clear or LiveCompanionPose.FullCombo
                    or LiveCompanionPose.AllPerfect or LiveCompanionPose.Failure);
                State.React(pose, holdResult ? float.PositiveInfinity : Mathf.Max(2f, _model.ReactionDuration(pose)));
                Draw(0f);
            }
            if (voice == 0) return;
            _preferAlternateVoice = voice == 2;
            Speak(voice == 3 ? LiveCompanionPose.Break : LiveCompanionPose.Celebrate, voice);
        }

        private void Speak(LiveCompanionPose? reaction, int voice = 0)
        {
            if (reaction == null || _voiceAudio == null || !_settings.CompanionVoiceEnabled || _settings.CompanionVoiceVolume <= 0f
                || !_showModel || State.Time < _voiceReadyAt
                || _voicePlayback.GetStatus() is CriAtomExPlayback.Status.Prep or CriAtomExPlayback.Status.Playing) return;

            string slot = reaction == LiveCompanionPose.Break ? MaterialPackAudio.COMPANION_BREAK
                : _preferAlternateVoice ? MaterialPackAudio.COMPANION_COMBO_ALT : MaterialPackAudio.COMPANION_COMBO;
            string special = voice switch
            {
                4 => MaterialPackAudio.COMPANION_HELLO,
                5 => MaterialPackAudio.COMPANION_COACH,
                6 => MaterialPackAudio.COMPANION_MEMORY,
                _ => null
            };
            if (special != null && _voiceAudio.Contains(MaterialPackAudio.Cue(special))) slot = special;
            string cue = MaterialPackAudio.Cue(slot);
            if (reaction == LiveCompanionPose.Celebrate && !_voiceAudio.Contains(cue))
            {
                cue = MaterialPackAudio.Cue(_preferAlternateVoice ? MaterialPackAudio.COMPANION_COMBO : MaterialPackAudio.COMPANION_COMBO_ALT);
            }
            if (!_voiceAudio.Contains(cue)) return;

            _voicePlayback = SoundManager.Instance.PlayCompanionVoice(_voiceAudio, cue, _settings.CompanionVoiceVolume);
            if (_voicePlayback.id == 0) return;
            LastVoice = cue;
            _voiceReadyAt = State.Time + VOICE_INTERVAL;
            if (reaction == LiveCompanionPose.Celebrate) _preferAlternateVoice = !_preferAlternateVoice;
        }

        internal void Reset(int combo = 0)
        {
            StopVoice();
            _voiceReadyAt = 0f;
            _preferAlternateVoice = false;
            _shown = null;
            _chartTime = 0f;
            _liveCadence = default;
            _reportedStage = -1;
            _speech.Reset(combo);
            _model.Director?.Reset(combo);
            State.Reset(combo);
        }

        public bool PreviewVoice(LiveMaterialAudio audio, string cue)
        {
            if (!_settings.CompanionVoiceEnabled || _settings.CompanionVoiceVolume <= 0 || !Visible) return false;
            StopVoice();
            _voicePlayback = SoundManager.Instance.PlayCompanionVoice(audio, cue, _settings.CompanionVoiceVolume);
            if (_voicePlayback.id == 0) return false;
            LastVoice = cue;
            return true;
        }

        public void StopPreviewVoice()
        {
            LastVoice = null;
            StopVoice();
            _voiceReadyAt = 0;
        }

        internal void StopVoice()
        {
            if (_voicePlayback.id == 0) return;
            _voicePlayback.Stop();
            _voicePlayback = CriAtomExPlayback.Invalid;
        }

        public void Place(Camera camera, Rect safeArea)
        {
            if (camera == null || camera.pixelWidth <= 0 || camera.pixelHeight <= 0) return;
            Rect viewport = camera.pixelRect;
            safeArea = Rect.MinMaxRect(Mathf.Max(safeArea.xMin, viewport.xMin), Mathf.Max(safeArea.yMin, viewport.yMin),
                Mathf.Min(safeArea.xMax, viewport.xMax), Mathf.Min(safeArea.yMax, viewport.yMax));
            if (safeArea.width <= 0 || safeArea.height <= 0) return;

            // Draw on the same plane as the other HUD sprites.
            float z = camera.WorldToScreenPoint(_host.parent.position).z;
            bool foreground = _settings.CompanionLayer == LiveSettingData.CompanionLayerType.InFrontOfLane;
            _showModel = _model != null && PlaceModel(camera, safeArea, z) && _model.AttachCamera(camera, foreground);
            _model.gameObject.SetActive(_showModel);
            Draw(0f);
        }

        private bool PlaceModel(Camera camera, Rect safeArea, float z)
        {
            Vector2 size = _model.FramingSize;
            if (size.x <= 0f || size.y <= 0f)
                return false;

            return ApplyFrame(camera, safeArea, z, size);
        }

        private bool ApplyFrame(Camera camera, Rect safeArea, float z, Vector2 size)
        {
            Rect frame = LiveCompanionLayout.Frame(safeArea, size, _settings);
            if (frame.height <= 0f) return false;

            _anchor = camera.ScreenToWorldPoint(new Vector3(frame.center.x, frame.center.y, z));
            Vector3 feet = camera.ScreenToWorldPoint(new Vector3(frame.center.x, frame.yMin, z));
            _scale = (_anchor - feet).magnitude * 2f / size.y;
            return true;
        }

        public Vector2 PreviewPoint(Camera camera, Vector2 uv)
        {
            if (!_showModel || _scale <= 0) return uv;
            float z = camera.WorldToViewportPoint(_anchor).z;
            var world = camera.ViewportToWorldPoint(new Vector3(uv.x, uv.y, z));
            var size = _model.FramingSize;
            if (size.x <= 0 || size.y <= 0) return uv;
            var delta = (world - _anchor) / _scale;
            return new Vector2(.5f + delta.x / size.x, .5f - delta.y / size.y);
        }

        private Vector3 Direction => _settings.CompanionMirror ? new Vector3(-1f, 1f, 1f) : Vector3.one;

        public void Draw(float seconds) => Draw(seconds, true);

        // Advance simulation every frame. Throttle only Cubism sampling, never judgments or song time.
        internal void DrawLive(float seconds) => Draw(seconds, _liveCadence.Due(seconds, _liveLimit));

        private void Draw(float seconds, bool sample)
        {
            State.Advance(seconds);
            if (_songDriven && State.Finished && !State.Paused) _chartTime += seconds;
            var pose = State.Pose;
            bool entered = _shown != pose || _poseAt > State.Time;
            if (!sample && !entered) return;
            if (entered)
            {
                _poseAt = State.Time;
                _shown = pose;
            }
            float elapsed = State.Time - _poseAt;
            if (_showModel)
            {
                _host.position = _anchor;
                _host.localScale = Direction * _scale;
                if (_model.gameObject.activeInHierarchy)
                {
                    if (_songDriven)
                    {
                        elapsed = _chartTime;
                    }
                    if (ContinuousIdle && State.Finished) _model.FinishPerformance();
                    _model.Sample(pose, elapsed, _alpha, entered);
                    if (_model.TakeVoice() is string cue) SpeakCrew(cue);
                    _model.Mouth(CriAtomAudioRuntime.VoiceLevel(_voicePlayback.id, _levels));
                }
                return;
            }
        }

        internal void SetAlpha(float alpha)
        {
            alpha *= _settings.CompanionOpacity;
            _alpha = alpha;
        }

        public void Dispose()
        {
            StopVoice();
            if (_model != null) _model.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(_host.gameObject);
        }
    }
}
