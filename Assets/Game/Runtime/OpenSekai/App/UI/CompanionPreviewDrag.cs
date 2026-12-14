using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OpenSekai.App.UI
{
    /// <summary>Moves the companion in preview coordinates and saves once per gesture.</summary>
    internal sealed class CompanionPreviewDrag : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private RectTransform _screen;
        private Action<Vector2> _move;
        private Action _save;
        private int? _pointer, _second;
        private Vector2 _firstPoint, _secondPoint;
        private Action<float> _zoom;

        internal void Bind(RectTransform screen, Action<Vector2> move, Action save, Action<float> zoom)
        {
            _screen = screen;
            _move = move;
            _save = save;
            _zoom = zoom;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || _second.HasValue) return;
            if (_pointer.HasValue)
            {
                _second = eventData.pointerId;
                _secondPoint = eventData.position;
                return;
            }
            _pointer = eventData.pointerId;
            OnDrag(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_second.HasValue)
            {
                float before = Vector2.Distance(_firstPoint, _secondPoint);
                if (_pointer == eventData.pointerId) _firstPoint = eventData.position;
                else if (_second == eventData.pointerId) _secondPoint = eventData.position;
                else return;
                float after = Vector2.Distance(_firstPoint, _secondPoint);
                if (before > 5 && after > 5) _zoom(after / before);
                return;
            }
            if (_pointer != eventData.pointerId) return;
            _firstPoint = eventData.position;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_screen, eventData.position,
                eventData.pressEventCamera, out Vector2 point))
                _move(point - _screen.rect.min);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (_pointer == eventData.pointerId || _second == eventData.pointerId) Finish();
        }

        private void OnDisable() => Finish();

        private void Finish()
        {
            if (!_pointer.HasValue) return;
            _pointer = _second = null;
            _save();
        }
    }
}
