using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OpenSekai.App.UI
{
    internal sealed class DjSongSwipe : MonoBehaviour, IPointerClickHandler, IDragHandler, IEndDragHandler
    {
        private Action _tap;
        private Action<int> _step;

        internal void Bind(Action tap, Action<int> step)
        {
            _tap = tap;
            _step = step;
        }

        public void OnPointerClick(PointerEventData data)
        {
            if (!data.dragging) _tap();
        }

        public void OnDrag(PointerEventData data) => data.eligibleForClick = false;

        internal static int Direction(Vector2 delta, float width)
        {
            if (Mathf.Abs(delta.x) < width * .08f || Mathf.Abs(delta.x) <= Mathf.Abs(delta.y)) return 0;
            return delta.x < 0 ? 1 : -1;
        }

        public void OnEndDrag(PointerEventData data)
        {
            var rect = (RectTransform)transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, data.pressPosition, data.pressEventCamera, out var start)
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, data.position, data.pressEventCamera, out var end)) return;
            int direction = Direction(end - start, rect.rect.width);
            if (direction != 0) _step(direction);
        }
    }
}
