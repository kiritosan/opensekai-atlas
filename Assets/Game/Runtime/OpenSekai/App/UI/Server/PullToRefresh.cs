using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Pull a list down past its top and let go to refresh it. Sits on the list's <see cref="ScrollRect"/>, which still
    /// does the dragging: this only reads how far the content was pulled when the finger lifts, and shows a refresh mark
    /// in the gap above the content that turns with the pull and lights up once letting go would refresh.
    /// </summary>
    internal sealed class PullToRefresh : MonoBehaviour, IBeginDragHandler, IEndDragHandler
    {
        /// <summary>How far past the top the content has to be pulled (the scroll's rubber band already shortens it).</summary>
        internal const float THRESHOLD = 96f;

        private const float MARK_SIZE = 30f;

        private ScrollRect _scroll;
        private Image _mark;
        private Action _refresh;
        private bool _dragging;

        internal static PullToRefresh Attach(ScrollRect scroll, Action refresh)
        {
            PullToRefresh pull = scroll.gameObject.AddComponent<PullToRefresh>();
            pull._scroll = scroll;
            pull._refresh = refresh;
            // Behind the viewport: the list's rows cover it, so only the gap a pull opens shows it.
            pull._mark = LibraryWidgets.Icon(scroll.transform, LibraryIcon.Refresh, LibraryTheme.Colors.TextMuted, MARK_SIZE);
            pull._mark.name = "PullMark";
            pull._mark.raycastTarget = false;
            pull._mark.transform.SetSiblingIndex(0);
            LibraryWidgets.Place(pull._mark.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(MARK_SIZE, MARK_SIZE));
            pull._mark.enabled = false;
            scroll.onValueChanged.AddListener(pull.OnScrolled);
            return pull;
        }

        /// <summary>How far the content is pulled down past its top; 0 when it is not.</summary>
        private float Pulled => Mathf.Max(0f, -_scroll.content.anchoredPosition.y);

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left) return;
            _dragging = true;
            LibraryUi.PageHidden -= OnPageHidden;
            LibraryUi.PageHidden += OnPageHidden;
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_dragging || eventData.button != PointerEventData.InputButton.Left) return;
            Stop();
            if (Pulled < THRESHOLD || !LibraryUi.IsOnShownCanvas(this)) return;
            UiSound.Play(UiCue.Press);
            _refresh();
        }

        private void OnScrolled(Vector2 position)
        {
            float pulled = Pulled;
            if (pulled < 1f)
            {
                _mark.enabled = false;
                return;
            }

            _mark.enabled = true;
            float progress = Mathf.Clamp01(pulled / THRESHOLD);
            Color color = _dragging && pulled >= THRESHOLD ? LibraryTheme.Colors.DefaultAccent : LibraryTheme.Colors.TextMuted;
            color.a = progress;
            _mark.color = color;
            _mark.rectTransform.anchoredPosition = new Vector2(0f, -pulled * 0.5f);
            _mark.rectTransform.localEulerAngles = new Vector3(0f, 0f, -progress * 270f);
        }

        private void Stop()
        {
            _dragging = false;
            LibraryUi.PageHidden -= OnPageHidden;
        }

        private void OnDisable() => Stop();

        private void OnDestroy()
        {
            Stop();
            if (_scroll != null) _scroll.onValueChanged.RemoveListener(OnScrolled);
        }

        // The page went away with its canvas switched off rather than its objects.
        private void OnCanvasHierarchyChanged()
        {
            if (_dragging && !LibraryUi.IsOnShownCanvas(this)) Stop();
        }

        // The page went away with only its camera switched off, mid-pull.
        private void OnPageHidden(Canvas root)
        {
            if (root == LibraryUi.RootCanvasOf(this)) Stop();
        }
    }
}
