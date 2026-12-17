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

    /// <summary>Draws a pack companion in the space beside the lane and inside the safe area.</summary>
    public sealed class LiveCompanionView : IDisposable
    {
        private const float VOICE_INTERVAL = 5f;
        private readonly SpriteRenderer _renderer;
        private readonly LiveCompanionModel _model;
        private readonly LiveMaterialAudio _voiceAudio;
        private readonly LiveSettingData _settings;
        private readonly MaterialGlyph[] _poses;
        private readonly float _maxWidth;
        private readonly float _maxHeight;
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
                Report("stage", _showModel ? "model" : "sprite");
            }
            if (State.ResultsOnly && !State.Paused && !State.Finished) SpeakCrew(_speech.Start(time));
            if (_songDriven && !State.Paused && !State.Finished && float.IsFinite(time))
                _chartTime = Mathf.Max(0f, time);
        }
        private float _alpha = 1f;
        private readonly bool _packModel;
        private bool _showModel;
        private LiveCompanionPose? _shown;
        private CriAtomExPlayback _voicePlayback;
        private readonly float[] _levels = new float[256];
        private float _voiceReadyAt;
        private bool _preferAlternateVoice;

        internal LiveCompanionState State { get; }

        private LiveCompanionView(Transform root, MaterialGlyph[] poses, LiveHudSkin skin, bool useModel,
            LiveMaterialAudio audio, LiveSettingData settings)
        {
            _settings = settings ?? new LiveSettingData();
            _skin = skin;
            _speech.Active = _settings.CompanionInteraction == LiveSettingData.InteractionStyle.Active;
            _voiceAudio = audio;
            _poses = poses;
            _packModel = skin.CompanionAsset != null;
            if (poses != null)
            {
                foreach (var pose in poses)
                {
                    if (pose == null) continue;
                    _maxWidth = Mathf.Max(_maxWidth, pose.Size.x);
                    _maxHeight = Mathf.Max(_maxHeight, pose.Size.y);
                }
            }
            var host = new GameObject("Live companion") { layer = root.gameObject.layer };
            host.transform.SetParent(root, false);
            _renderer = host.AddComponent<SpriteRenderer>();
            SetAlpha(1f);
            _renderer.drawMode = SpriteDrawMode.Sliced;
            _renderer.enabled = false;
            _model = useModel ? LiveCompanionModel.Create(host.transform, skin) : null;
            if (_model != null)
            {
                _model.ConfigureStages(skin.PerformanceMode, skin.InitialStage);
                _songDriven = skin.PerformanceMode == CompanionPerformanceMode.Song && skin.PerformanceCues is { Length: > 0 };
                if (_songDriven) _model.ConfigureSong(skin.PerformanceCues);
                State = new LiveCompanionState(_model.ReactionDuration(LiveCompanionPose.Break),
                    _model.ReactionDuration(LiveCompanionPose.Celebrate));
                _model.gameObject.SetActive(false);
            }
            else
            {
                State = new LiveCompanionState();
                if (useModel) Debug.LogWarning("[Companion] Live2D 不可用。将尝试使用待机图。");
            }
            State.ResultsOnly = skin.ResultsOnly;
            State.ContinuousIdle = skin.ContinuousIdle;
            Draw(0f);
        }

        public static LiveCompanionView Create(Transform root, LiveHudSkin skin, LiveMaterialAudio audio = null,
            LiveSettingData settings = null)
        {
            if (root == null || skin == null) return null;
            settings ??= new LiveSettingData();
            bool useModel = settings.UseCompanionModel(skin.HasCompanionModel);
            var idle = skin.Resolve(MaterialHudSlots.COMPANION_IDLE, null);
            if (!useModel && idle == null) return null;
            return new LiveCompanionView(root, new[]
            {
                idle,
                skin.Resolve(MaterialHudSlots.COMPANION_CELEBRATE, null),
                skin.Resolve(MaterialHudSlots.COMPANION_BREAK, null),
                skin.Resolve(MaterialHudSlots.COMPANION_LOW_LIFE, null),
                skin.Resolve(MaterialHudSlots.COMPANION_CLEAR, null),
                skin.Resolve(MaterialHudSlots.COMPANION_FULL_COMBO, null),
                skin.Resolve(MaterialHudSlots.COMPANION_ALL_PERFECT, null),
                skin.Resolve(MaterialHudSlots.COMPANION_FAILURE, null),
                skin.Resolve(MaterialHudSlots.COMPANION_HELLO, null),
                skin.Resolve(MaterialHudSlots.COMPANION_COACH, null),
                skin.Resolve(MaterialHudSlots.COMPANION_MEMORY, null)
            }, skin, useModel, audio, settings);
        }

        internal void Combo(int value)
        {
            if (State.ResultsOnly) SpeakCrew(_speech.Combo(value));
            else Speak(State.Combo(value));
        }

        internal void Life(int value, int full)
        {
            State.Life(value, full);
            if (State.ResultsOnly) SpeakCrew(_speech.Life(value, full));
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
        public bool Visible => _showModel || _renderer.enabled;

        public void Preview(LiveCompanionPose pose, int voice)
        {
            if ((uint)pose > (uint)LiveCompanionPose.Memory) return;
            // Bundled prefabs predate home events and have eight animation entries.
            if (_showModel && !_packModel && pose > LiveCompanionPose.Failure)
                pose = pose == LiveCompanionPose.Hello ? LiveCompanionPose.Idle : LiveCompanionPose.Celebrate;
            if (!State.ContinuousIdle)
            {
                _shown = null;
                State.React(pose, Mathf.Max(2f, _model != null ? _model.ReactionDuration(pose) : 0f));
                Draw(0f);
            }
            if (voice == 0) return;
            _preferAlternateVoice = voice == 2;
            Speak(voice == 3 ? LiveCompanionPose.Break : LiveCompanionPose.Celebrate, voice);
        }

        private void Speak(LiveCompanionPose? reaction, int voice = 0)
        {
            if (reaction == null || _voiceAudio == null || !_settings.CompanionVoiceEnabled || _settings.CompanionVoiceVolume <= 0f
                || (!_showModel && !_renderer.enabled) || State.Time < _voiceReadyAt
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
            _speech.Reset(combo);
            State.Reset(combo);
        }

        public void PreviewVoice(LiveMaterialAudio audio, string cue)
        {
            if (!_settings.CompanionVoiceEnabled || _settings.CompanionVoiceVolume <= 0 || !Visible) return;
            StopVoice();
            _voicePlayback = SoundManager.Instance.PlayCompanionVoice(audio, cue, _settings.CompanionVoiceVolume);
            if (_voicePlayback.id != 0) LastVoice = cue;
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
            float z = camera.WorldToScreenPoint(_renderer.transform.parent.position).z;
            bool hadModel = _showModel;
            bool foreground = _settings.CompanionLayer == LiveSettingData.CompanionLayerType.InFrontOfLane;
            _showModel = _model != null && PlaceModel(camera, safeArea, z) && _model.AttachCamera(camera, foreground);
            _renderer.sortingOrder = foreground ? short.MaxValue : short.MinValue;
            if (hadModel && !_showModel) _renderer.sprite = null;
            if (_showModel && !hadModel) _renderer.transform.localRotation = Quaternion.identity;
            if (_model != null) _model.gameObject.SetActive(_showModel);
            _renderer.enabled = !_showModel && _poses[0] != null && PlaceSprite(camera, safeArea, z);
            Draw(0f);
        }

        private bool PlaceModel(Camera camera, Rect safeArea, float z)
        {
            Vector2 size = _model.FramingSize;
            if (size.x <= 0f || size.y <= 0f)
                size = new Vector2(_maxWidth, _maxHeight);

            return ApplyFrame(camera, safeArea, z, size);
        }

        private bool PlaceSprite(Camera camera, Rect safeArea, float z)
        {
            // Reserve the lean and pulse so a sprite can animate at the edge of the screen.
            float turn = Mathf.Sin(8f * Mathf.Deg2Rad);
            var size = new Vector2(_maxWidth + _maxHeight * turn, _maxHeight + _maxWidth * turn) * 1.15f;
            size.y += .47f;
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

        // Only used on preview clicks. Undo the sprite's animated translation, lean and scale.
        public Vector2 PreviewPoint(Camera camera, Vector2 uv)
        {
            float z = camera.WorldToViewportPoint(_anchor).z;
            var world = camera.ViewportToWorldPoint(new Vector3(uv.x, uv.y, z));
            if (_showModel)
            {
                var size = _model.FramingSize;
                if (size.x <= 0 || size.y <= 0) size = new Vector2(_maxWidth, _maxHeight);
                var delta = (world - _anchor) / _scale;
                return new Vector2(.5f + delta.x / size.x, .5f - delta.y / size.y);
            }
            var sprite = _renderer.sprite;
            if (!sprite) return new Vector2(-1, -1);
            var point = _renderer.transform.InverseTransformPoint(world);
            return new Vector2(point.x / _renderer.size.x + sprite.pivot.x / sprite.rect.width,
                1 - point.y / _renderer.size.y - sprite.pivot.y / sprite.rect.height);
        }

        private Vector3 Direction => _settings.CompanionMirror ? new Vector3(-1f, 1f, 1f) : Vector3.one;

        public void Draw(float seconds)
        {
            State.Advance(seconds);
            var pose = State.Pose;
            bool entered = _shown != pose || _poseAt > State.Time;
            if (entered)
            {
                _poseAt = State.Time;
                _shown = pose;
            }
            float elapsed = State.Time - _poseAt;
            if (_showModel)
            {
                _renderer.transform.position = _anchor;
                _renderer.transform.localScale = Direction * _scale;
                if (_model.gameObject.activeInHierarchy)
                {
                    if (_songDriven)
                    {
                        if (State.Finished && !State.Paused) _chartTime += seconds;
                        elapsed = _chartTime;
                    }
                    if (ContinuousIdle && State.Finished) _model.FinishPerformance();
                    _model.Sample(pose, elapsed, _alpha, entered);
                    _model.Mouth(CriAtomAudioRuntime.VoiceLevel(_voicePlayback.id, _levels));
                }
                return;
            }
            if (!_renderer.enabled) return;
            if (entered || _renderer.sprite == null)
            {
                var art = _poses[(int)pose];
                if (art == null && pose is LiveCompanionPose.FullCombo or LiveCompanionPose.AllPerfect)
                    art = _poses[(int)LiveCompanionPose.Clear];
                art ??= _poses[0];
                _renderer.sprite = art.Sprite;
                _renderer.size = art.Size;
            }
            bool upbeat = pose is LiveCompanionPose.Celebrate or LiveCompanionPose.Clear or LiveCompanionPose.FullCombo or LiveCompanionPose.AllPerfect;
            float pulse = Mathf.Sin(Mathf.Clamp01(elapsed / .42f) * Mathf.PI);
            float bob = upbeat ? .20f * pulse : 0f;
            float lean = pose is LiveCompanionPose.Break or LiveCompanionPose.Failure ? -8f * pulse : 0f;
            _renderer.transform.position = _anchor + Vector3.up * (bob * _scale);
            _renderer.transform.localRotation = Quaternion.Euler(0f, 0f, lean);
            _renderer.transform.localScale = Direction * (_scale * (1f + (upbeat ? .15f * pulse : 0f)));
        }

        internal void SetAlpha(float alpha)
        {
            alpha *= _settings.CompanionOpacity;
            _alpha = alpha;
            _renderer.color = new Color(1f, 1f, 1f, alpha);
        }

        public void Dispose()
        {
            StopVoice();
            _renderer.enabled = false;
            if (_model != null) _model.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(_renderer.gameObject);
        }
    }
}
