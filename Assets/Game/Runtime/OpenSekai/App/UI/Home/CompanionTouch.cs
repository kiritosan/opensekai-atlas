using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OpenSekai.App.UI
{
    internal sealed class CompanionTouch : MonoBehaviour, IPointerDownHandler, IPointerClickHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        internal Action<Vector2> Tap { get; set; }
        internal Action<Vector2, Camera> Move { get; set; }
        internal Action Save { get; set; }

        public void OnPointerDown(PointerEventData data) { }

        public void OnPointerClick(PointerEventData data)
        {
            var rect = (RectTransform)transform;
            if (!data.dragging && RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,
                data.position, data.pressEventCamera, out var local))
                Tap?.Invoke(Rect.PointToNormalized(rect.rect, local));
        }

        public void OnBeginDrag(PointerEventData data) => data.eligibleForClick = false;
        public void OnDrag(PointerEventData data) => Move?.Invoke(data.position, data.pressEventCamera);
        public void OnEndDrag(PointerEventData data) => Save?.Invoke();
    }
}
