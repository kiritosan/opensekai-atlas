using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// A long press on a button: held still for <see cref="HOLD_SECONDS"/>, or the time given, it raises
    /// <see cref="LongPressed"/> and the release that follows is no longer a click. Goes on the object
    /// that takes the pointer, the button's own; a drag (a scroll) or leaving it cancels.
    /// </summary>
    internal sealed class LibraryLongPress : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        /// <summary>As long as a history row's hold.</summary>
        internal const float HOLD_SECONDS = 0.7f;

        private float _seconds = HOLD_SECONDS;
        private Coroutine _hold;
        private int _pointer;

        internal event Action LongPressed;

        internal static LibraryLongPress Attach(GameObject host, float seconds = HOLD_SECONDS)
        {
            LibraryLongPress press = host.AddComponent<LibraryLongPress>();
            press._seconds = seconds;
            return press;
        }

        internal void RaiseLongPressed() => LongPressed?.Invoke();

        public void OnPointerDown(PointerEventData data)
        {
            if (_hold != null || data.button != PointerEventData.InputButton.Left) return;
            _pointer = data.pointerId;
            _hold = StartCoroutine(Hold(data));
            LibraryUi.PageHidden += OnPageHidden;
        }

        public void OnPointerUp(PointerEventData data) { if (data.pointerId == _pointer) Cancel(); }

        public void OnPointerExit(PointerEventData data) { if (data.pointerId == _pointer) Cancel(); }

        private IEnumerator Hold(PointerEventData data)
        {
            yield return new WaitForSecondsRealtime(_seconds);
            _hold = null;
            LibraryUi.PageHidden -= OnPageHidden;
            if (data.dragging || !data.eligibleForClick) yield break;
            // The finger is still down: its release must not also tap the button.
            data.eligibleForClick = false;
            RaiseLongPressed();
        }

        private void OnDisable() => Cancel();

        private void OnCanvasHierarchyChanged() { if (_hold != null && !LibraryUi.IsOnShownCanvas(this)) Cancel(); }

        private void OnPageHidden(Canvas root) { if (root == LibraryUi.RootCanvasOf(this)) Cancel(); }

        private void Cancel()
        {
            if (_hold != null) StopCoroutine(_hold);
            _hold = null;
            LibraryUi.PageHidden -= OnPageHidden;
        }
    }
}
