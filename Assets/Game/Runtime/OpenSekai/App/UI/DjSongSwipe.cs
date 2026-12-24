using System;
using LitMotion;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OpenSekai.App.UI
{
    internal sealed class DjSongSwipe : MonoBehaviour, IPointerClickHandler, IDragHandler, IEndDragHandler
    {
        private Action _tap;
        private Action<int> _step;
        private RectTransform _strip;
        private MotionHandle _motion;
        private float _position;
        private int? _pointer;
        private bool _moving;

        internal void Bind(RectTransform strip, Action tap, Action<int> step)
        {
            _strip = strip;
            _tap = tap;
            _step = step;
        }

        public void OnPointerClick(PointerEventData data)
        {
            if (!_moving && !_pointer.HasValue && !data.dragging) _tap();
        }

        public void OnDrag(PointerEventData data)
        {
            data.eligibleForClick = false;
            if (_moving || (_pointer.HasValue && _pointer != data.pointerId)) return;
            _pointer = data.pointerId;
            var delta = Delta(data);
            SetPosition(Offset(delta, _strip.rect.width, _step != null));
        }

        internal static float Offset(Vector2 delta, float width, bool multiple)
        {
            if (width <= 0 || Mathf.Abs(delta.x) <= Mathf.Abs(delta.y)) return 0;
            float limit = multiple ? 1 : .065f;
            return Mathf.Clamp(delta.x / width, -limit, limit);
        }

        internal static int Direction(Vector2 delta, float width)
        {
            float offset = Offset(delta, width, true);
            if (Mathf.Abs(offset) < .08f) return 0;
            return offset < 0 ? 1 : -1;
        }

        private Vector2 Delta(PointerEventData data)
        {
            var rect = (RectTransform)transform;
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, data.pressPosition, data.pressEventCamera, out var start)
                && RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, data.position, data.pressEventCamera, out var end)
                ? end - start : Vector2.zero;
        }

        public void OnEndDrag(PointerEventData data)
        {
            if (_pointer != data.pointerId) return;
            _pointer = null;
            Slide(_step == null ? 0 : Direction(Delta(data), _strip.rect.width));
        }

        private void SetPosition(float value)
        {
            _position = value;
            _strip.anchoredPosition = new Vector2(value * _strip.rect.width, 0);
        }

        internal void Slide(int direction)
        {
            if (_moving || _pointer.HasValue || !isActiveAndEnabled) return;
            _moving = true;
            float seconds = Mathf.Lerp(.09f, .24f, Mathf.Abs(direction + _position));
            _motion = LMotion.Create(_position, -(float)direction, seconds)
                .WithEase(Ease.OutCubic)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() =>
                {
                    _moving = false;
                    _motion = default;
                    if (direction != 0) _step(direction);
                }).Bind(SetPosition);
        }

        private void OnDisable()
        {
            _motion.TryCancel();
            _moving = false;
            _pointer = null;
        }
    }
}
