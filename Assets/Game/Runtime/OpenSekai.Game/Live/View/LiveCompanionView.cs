using System;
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

        internal void Combo(int value)
        {
            if (_result.HasValue || Paused) return;
            int previous = _combo;
            _combo = value;
            if (value < previous)
            {
                if (_reaction != LiveCompanionPose.Break) React(LiveCompanionPose.Break, _breakDuration);
            }
            else if (value / COMBO_STEP > previous / COMBO_STEP && !_reaction.HasValue)
            {
                React(LiveCompanionPose.Celebrate, _celebrateDuration);
            }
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
        private readonly SpriteRenderer _renderer;
        private readonly LiveCompanionModel _model;
        private readonly MaterialGlyph[] _poses;
        private readonly float _maxWidth;
        private readonly float _maxHeight;
        private Vector3 _anchor;
        private float _scale;
        private float _poseAt;
        private float _alpha = 1f;
        private bool _showModel;
        private LiveCompanionPose? _shown;

        internal LiveCompanionState State { get; }

        private LiveCompanionView(Transform root, MaterialGlyph[] poses, string modelId)
        {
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

        internal static LiveCompanionView Create(Transform root, LiveHudSkin skin)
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
            }, skin.CompanionModel);
        }

        internal void Place(Camera camera, Rect safeArea, Bounds? judgeLine)
        {
            if (camera == null || camera.pixelWidth <= 0 || camera.pixelHeight <= 0) return;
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
            // Draw on the same plane as the other HUD sprites.
            float z = camera.WorldToScreenPoint(_renderer.transform.parent.position).z;
            float screenY = safeArea.yMin + safeArea.height * .43f;
            Vector3 a = camera.ScreenToWorldPoint(new Vector3(left, screenY, z));
            Vector3 b = camera.ScreenToWorldPoint(new Vector3(right, screenY, z));
            Vector3 top = camera.ScreenToWorldPoint(new Vector3(right, screenY + safeArea.height * .29f, z));
            float widest = _maxWidth + _maxHeight * Mathf.Sin(8f * Mathf.Deg2Rad);
            _scale = Mathf.Min(1f, (b - a).magnitude / widest * .86f, (top - b).magnitude / _maxHeight * .86f);
            bool visible = width >= safeArea.height * .072f && _scale >= .33f;
            bool hadModel = _showModel;
            _showModel = visible && _model != null && _model.AttachCamera(camera);
            if (hadModel && !_showModel) _renderer.sprite = null;
            if (_model != null) _model.gameObject.SetActive(_showModel);
            _renderer.enabled = visible && !_showModel;
            _anchor = b - (b - a).normalized * (_scale * widest * .58f);
            Draw(0f);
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
            _renderer.enabled = false;
            if (_model != null) _model.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(_renderer.gameObject);
        }
    }
}
