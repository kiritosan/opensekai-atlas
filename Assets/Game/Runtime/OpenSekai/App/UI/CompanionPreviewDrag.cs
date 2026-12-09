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
        private int? _pointer;

        internal void Bind(RectTransform screen, Action<Vector2> move, Action save)
        {
            _screen = screen;
            _move = move;
            _save = save;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_pointer.HasValue || eventData.button != PointerEventData.InputButton.Left) return;
            _pointer = eventData.pointerId;
            OnDrag(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_pointer != eventData.pointerId) return;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_screen, eventData.position,
                eventData.pressEventCamera, out Vector2 point))
                _move(point - _screen.rect.min);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (_pointer == eventData.pointerId) Finish();
        }

        private void OnDisable() => Finish();

        private void Finish()
        {
            if (!_pointer.HasValue) return;
            _pointer = null;
            _save();
        }
    }
}
