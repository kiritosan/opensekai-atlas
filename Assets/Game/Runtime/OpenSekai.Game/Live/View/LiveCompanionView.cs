using System;
using CriWare;
using OpenSekai.MaterialPacks;
using Sekai.Core.Live;
using UnityEngine;

namespace Sekai.Live
{
    public enum LiveCompanionPose
    {
        Idle, Celebrate, Break, LowLife, Clear, FullCombo, AllPerfect, Failure
    }

    /// <summary>Consumes the live's displayed score. A practice jump establishes a new baseline.</summary>
    internal sealed class LiveCompanionState
    {
        private const int COMBO_STEP = 50;
        private const int MIN_SPOKEN_BREAK_COMBO = 10;
        private readonly float _breakDuration;
        private readonly float _celebrateDuration;
        private int _combo;
        private bool _lowLife;
        private float _until;
        private LiveCompanionPose? _reaction;
        private LiveCompanionPose? _result;

        internal bool Paused { get; set; }
        internal float Time { get; private set; }
        internal LiveCompanionPose Pose => _result ?? _reaction ?? (_lowLife ? LiveCompanionPose.LowLife : LiveCompanionPose.Idle);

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
            if (_result.HasValue || Paused) return null;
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

        internal void Life(int value, int full)
        {
            // Hysteresis keeps the portrait steady when life hovers near the threshold.
            _lowLife = full > 0 && (long)value * 100 <= (long)full * (_lowLife ? 32 : 25);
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

        private void React(LiveCompanionPose pose, float seconds)
        {
            _reaction = pose;
            _until = Time + seconds;
        }
    }

    /// <summary>Draws a pack companion in the space beside the lane and inside the safe area.</summary>
    internal sealed class LiveCompanionView : IDisposable
    {
        private const float VOICE_INTERVAL = 5f;
        private readonly SpriteRenderer _renderer;
        private readonly LiveCompanionModel _model;
        private readonly LiveMaterialAudio _voiceAudio;
        private readonly MaterialGlyph[] _poses;
        private readonly float _maxWidth;
        private readonly float _maxHeight;
        private Vector3 _anchor;
        private float _scale;
        private float _poseAt;
        private float _alpha = 1f;
        private bool _showModel;
        private LiveCompanionPose? _shown;
        private CriAtomExPlayback _voicePlayback;
        private float _voiceReadyAt;
        private bool _preferAlternateVoice;

        internal LiveCompanionState State { get; }

        private LiveCompanionView(Transform root, MaterialGlyph[] poses, string modelId, LiveMaterialAudio audio)
        {
            _voiceAudio = audio;
            _poses = poses;
            foreach (var pose in poses)
            {
                if (pose == null) continue;
                _maxWidth = Mathf.Max(_maxWidth, pose.Size.x);
                _maxHeight = Mathf.Max(_maxHeight, pose.Size.y);
            }
            var host = new GameObject("Live companion") { layer = root.gameObject.layer };
            host.transform.SetParent(root, false);
            _renderer = host.AddComponent<SpriteRenderer>();
            _renderer.drawMode = SpriteDrawMode.Sliced;
            _renderer.enabled = false;
            _model = LiveCompanionModel.Create(host.transform, modelId);
            if (_model != null)
            {
                State = new LiveCompanionState(_model.ReactionDuration(LiveCompanionPose.Break),
                    _model.ReactionDuration(LiveCompanionPose.Celebrate));
                _model.gameObject.SetActive(false);
            }
            else State = new LiveCompanionState();
            Draw(0f);
        }

        internal static LiveCompanionView Create(Transform root, LiveHudSkin skin, LiveMaterialAudio audio = null)
        {
            if (root == null || skin?.Resolve(MaterialHudSlots.COMPANION_IDLE, null) is not MaterialGlyph idle) return null;
            return new LiveCompanionView(root, new[]
            {
                idle,
                skin.Resolve(MaterialHudSlots.COMPANION_CELEBRATE, null),
                skin.Resolve(MaterialHudSlots.COMPANION_BREAK, null),
                skin.Resolve(MaterialHudSlots.COMPANION_LOW_LIFE, null),
                skin.Resolve(MaterialHudSlots.COMPANION_CLEAR, null),
                skin.Resolve(MaterialHudSlots.COMPANION_FULL_COMBO, null),
                skin.Resolve(MaterialHudSlots.COMPANION_ALL_PERFECT, null),
                skin.Resolve(MaterialHudSlots.COMPANION_FAILURE, null)
            }, skin.CompanionModel, audio);
        }

        internal void Combo(int value)
        {
            var reaction = State.Combo(value);
            if (reaction == null || _voiceAudio == null || (!_showModel && !_renderer.enabled) || State.Time < _voiceReadyAt
                || _voicePlayback.GetStatus() is CriAtomExPlayback.Status.Prep or CriAtomExPlayback.Status.Playing) return;

            string slot = reaction == LiveCompanionPose.Break ? MaterialPackAudio.COMPANION_BREAK
                : _preferAlternateVoice ? MaterialPackAudio.COMPANION_COMBO_ALT : MaterialPackAudio.COMPANION_COMBO;
            string cue = MaterialPackAudio.Cue(slot);
            if (reaction == LiveCompanionPose.Celebrate && !_voiceAudio.Contains(cue))
            {
                cue = MaterialPackAudio.Cue(_preferAlternateVoice ? MaterialPackAudio.COMPANION_COMBO : MaterialPackAudio.COMPANION_COMBO_ALT);
            }
            if (!_voiceAudio.Contains(cue)) return;

            _voicePlayback = SoundManager.Instance.PlayCompanionVoice(_voiceAudio, cue);
            if (_voicePlayback.id == 0) return;
            _voiceReadyAt = State.Time + VOICE_INTERVAL;
            if (reaction == LiveCompanionPose.Celebrate) _preferAlternateVoice = !_preferAlternateVoice;
        }

        internal void Reset(int combo = 0)
        {
            StopVoice();
            _voiceReadyAt = 0f;
            _preferAlternateVoice = false;
            State.Reset(combo);
        }

        internal void StopVoice()
        {
            if (_voicePlayback.id == 0) return;
            _voicePlayback.Stop();
            _voicePlayback = CriAtomExPlayback.Invalid;
        }

        internal void Place(Camera camera, Rect safeArea, Bounds? judgeLine, Bounds? lane = null)
        {
            if (camera == null || camera.pixelWidth <= 0 || camera.pixelHeight <= 0
                || safeArea.width <= 0 || safeArea.height <= 0) return;
            // Draw on the same plane as the other HUD sprites.
            float z = camera.WorldToScreenPoint(_renderer.transform.parent.position).z;
            bool hadModel = _showModel;
            _showModel = _model != null && PlaceModel(camera, safeArea, judgeLine, lane, z) && _model.AttachCamera(camera);
            if (hadModel && !_showModel) _renderer.sprite = null;
            if (_showModel && !hadModel) _renderer.transform.localRotation = Quaternion.identity;
            if (_model != null) _model.gameObject.SetActive(_showModel);
            _renderer.enabled = !_showModel && PlaceSprite(camera, safeArea, judgeLine, z);
            Draw(0f);
        }

        private bool PlaceModel(Camera camera, Rect safeArea, Bounds? judgeLine, Bounds? lane, float z)
        {
            Vector2 size = _model.FramingSize;
            if (size.x <= 0f || size.y <= 0f)
                size = new Vector2(_maxWidth, _maxHeight);

            float inset = Mathf.Max(6f, safeArea.height * .025f);
            float bottom = safeArea.yMin + safeArea.height * .38f;
            float left = safeArea.xMin + safeArea.width * .73f;
            if (judgeLine is Bounds line)
            {
                Vector3 lineCenter = camera.WorldToScreenPoint(line.center);
                float lineRight = camera.WorldToScreenPoint(line.max).x;
                bottom = Mathf.Max(bottom, lineCenter.y + inset);
                if (lane is Bounds field)
                {
                    Vector3 top = camera.WorldToScreenPoint(new Vector3(field.center.x, field.max.y, field.center.z));
                    // The approach narrows above the line. Leave a margin for effects outside its edge.
                    float taper = Mathf.InverseLerp(lineCenter.y, top.y, bottom) * .8f;
                    lineRight = Mathf.Lerp(lineRight, top.x, taper);
                }
                left = Mathf.Max(left, lineRight + inset);
            }

            float right = safeArea.xMax - inset;
            float height = Mathf.Min(safeArea.height * .33f, safeArea.yMin + safeArea.height * .82f - bottom);
            height = Mathf.Min(height, (right - left) * size.y / size.x);
            if (height < safeArea.height * .12f) return false;

            float halfWidth = height * size.x / size.y * .5f;
            float x = Mathf.Clamp(safeArea.xMin + safeArea.width * .865f, left + halfWidth, right - halfWidth);
            Vector3 center = camera.ScreenToWorldPoint(new Vector3(x, bottom + height * .5f, z));
            Vector3 feet = camera.ScreenToWorldPoint(new Vector3(x, bottom, z));
            _scale = (center - feet).magnitude * 2f / size.y;
            _anchor = center;
            return true;
        }

        private bool PlaceSprite(Camera camera, Rect safeArea, Bounds? judgeLine, float z)
        {
            const float PAD = 12f;
            float left = safeArea.xMin + safeArea.width * .78f;
            if (judgeLine.HasValue)
            {
                Vector3 rightOfLine = camera.WorldToScreenPoint(judgeLine.Value.max);
                left = Mathf.Max(left, rightOfLine.x);
            }
            float right = safeArea.xMax - PAD;
            left += PAD;
            float width = Mathf.Max(0f, right - left);
            float screenY = safeArea.yMin + safeArea.height * .43f;
            Vector3 a = camera.ScreenToWorldPoint(new Vector3(left, screenY, z));
            Vector3 b = camera.ScreenToWorldPoint(new Vector3(right, screenY, z));
            Vector3 top = camera.ScreenToWorldPoint(new Vector3(right, screenY + safeArea.height * .29f, z));
            float widest = _maxWidth + _maxHeight * Mathf.Sin(8f * Mathf.Deg2Rad);
            _scale = Mathf.Min(1f, (b - a).magnitude / widest * .86f, (top - b).magnitude / _maxHeight * .86f);
            _anchor = b - (b - a).normalized * (_scale * widest * .58f);
            return width >= safeArea.height * .072f && _scale >= .33f;
        }

        internal void Draw(float seconds)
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
                _renderer.transform.localScale = Vector3.one * _scale;
                if (_model.gameObject.activeInHierarchy) _model.Sample(pose, elapsed, _alpha, entered);
                return;
            }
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
            float bob = Mathf.Sin(State.Time * 3f) * .035f + (upbeat ? .20f * pulse : 0f);
            float lean = pose is LiveCompanionPose.Break or LiveCompanionPose.Failure ? -8f * pulse : 2f * Mathf.Sin(State.Time * 2f);
            _renderer.transform.position = _anchor + Vector3.up * (bob * _scale);
            _renderer.transform.localRotation = Quaternion.Euler(0f, 0f, lean);
            _renderer.transform.localScale = Vector3.one * (_scale * (1f + (upbeat ? .15f * pulse : 0f)));
        }

        internal void SetAlpha(float alpha) => _alpha = alpha;

        public void Dispose()
        {
            StopVoice();
            _renderer.enabled = false;
            if (_model != null) _model.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(_renderer.gameObject);
        }
    }
}
