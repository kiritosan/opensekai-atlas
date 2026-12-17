using System;
using LitMotion;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// A thumb on the right edge of a long <see cref="VirtualListView"/> that drags the list: the list's offset follows
    /// the thumb's place on its track, so a library of thousands of songs is crossed in one stroke. It appears while the
    /// player moves the list (a drag, the fling after it, the mouse wheel) and fades a moment after it stops; the list
    /// moving on its own (a spin, a new render) does not bring it up. Only the thumb takes touches, so the rows beside
    /// it stay tappable. A list shorter than <see cref="MIN_SCREENS"/> screens never shows it.
    /// </summary>
    /// <remarks>
    /// It sits on the scroll rect's own object, so the scroll rect's drag and wheel events reach it too, and puts its
    /// track beside the viewport, out of reach of the viewport's mask.
    /// </remarks>
    internal sealed class ListFastScroller : MonoBehaviour, IBeginDragHandler, IEndDragHandler, IScrollHandler
    {
        /// <summary>How many screens the content must span before the thumb is worth having.</summary>
        internal const float MIN_SCREENS = 4f;

        private const float HIT_WIDTH = 56f;
        private const float THUMB_HEIGHT = 96f;
        private const float HIT_PADDING = 12f;
        private const float PILL_WIDTH = 8f;
        private const float PILL_HELD_WIDTH = 12f;
        private const float HIDE_DELAY = 1.2f;
        private const float FLING_SPEED_SQR = 100f;

        private ScrollRect _scroll;
        private VirtualListView _list;
        private RectTransform _track;
        private RectTransform _thumb;
        private RectTransform _pill;
        private Image _pillImage;
        private CanvasGroup _group;
        private MotionHandle _fade;
        private MotionHandle _widen;
        private bool _shown;
        private bool _listHeld;
        private bool _thumbHeld;
        private float _grab;
        private float _hideAt;

        /// <summary>The thumb was taken (true) or let go (false).</summary>
        internal event Action<bool> ThumbHeldChanged;

        /// <summary>True while a finger or the mouse holds the thumb.</summary>
        internal bool IsThumbHeld => _thumbHeld;

        /// <summary>True while the thumb is on screen, fading out included.</summary>
        internal bool IsShown => _shown;

        /// <summary>Builds the thumb beside the viewport of <paramref name="list"/>'s scroll rect.</summary>
        /// <param name="inset">Room kept clear above and below the track, as the list pads its content.</param>
        /// <param name="right">How far in from the scroll rect's right edge the middle of the thumb runs.</param>
        internal static ListFastScroller Attach(ScrollRect scroll, VirtualListView list, float inset, float right)
        {
            ListFastScroller scroller = scroll.gameObject.AddComponent<ListFastScroller>();
            scroller.Build(scroll, list, inset, right);
            return scroller;
        }

        private void Build(ScrollRect scroll, VirtualListView list, float inset, float right)
        {
            _scroll = scroll;
            _list = list;

            _track = LibraryUi.CreateRect("FastScroll", scroll.transform);
            _track.anchorMin = new Vector2(1f, 0f);
            _track.anchorMax = new Vector2(1f, 1f);
            _track.pivot = new Vector2(0.5f, 0.5f);
            _track.sizeDelta = new Vector2(HIT_WIDTH, -inset * 2f);
            _track.anchoredPosition = new Vector2(-right, 0f);
            _group = _track.gameObject.AddComponent<CanvasGroup>();

            // The touch target is wider and taller than the pill drawn in it.
            Image hit = LibraryUi.CreateImage("Thumb", _track, new Color32(0, 0, 0, 0));
            hit.raycastTarget = true;
            _thumb = hit.rectTransform;
            _thumb.anchorMin = new Vector2(0.5f, 1f);
            _thumb.anchorMax = new Vector2(0.5f, 1f);
            _thumb.pivot = new Vector2(0.5f, 0.5f);
            _thumb.sizeDelta = new Vector2(HIT_WIDTH, THUMB_HEIGHT + HIT_PADDING * 2f);
            hit.gameObject.AddComponent<Handle>().Owner = this;

            _pillImage = LibraryWidgets.Panel("Pill", _thumb, PILL_HELD_WIDTH * 0.5f, LibraryTheme.Colors.TextMuted);
            _pillImage.raycastTarget = false;
            _pill = _pillImage.rectTransform;
            LibraryWidgets.Place(_pill, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(PILL_WIDTH, THUMB_HEIGHT));

            scroll.onValueChanged.AddListener(ScrollRect_OnValueChanged);
            HideNow();
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            _listHeld = true;
            Show();
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            _listHeld = false;
            _hideAt = Time.unscaledTime + HIDE_DELAY;
        }

        public void OnScroll(PointerEventData eventData) => Show();

        private void ScrollRect_OnValueChanged(Vector2 _)
        {
            if (_listHeld || _thumbHeld || _scroll.velocity.sqrMagnitude > FLING_SPEED_SQR)
            {
                Show();
            }
            else if (_shown)
            {
                PlaceThumb();
            }
        }

        private void Update()
        {
            if (!_shown)
            {
                return;
            }

            // A move the scroll rect never reports (one made as the list is switched on is folded into its layout
            // pass) would leave the thumb behind otherwise.
            PlaceThumb();
            if (!_thumbHeld && !_listHeld && Time.unscaledTime >= _hideAt)
            {
                FadeOut();
            }
        }

        private void OnDisable()
        {
            _listHeld = false;
            SetThumbHeld(false);
            HideNow();
        }

        private void OnDestroy()
        {
            _fade.TryCancel();
            _widen.TryCancel();
            if (_scroll != null) _scroll.onValueChanged.RemoveListener(ScrollRect_OnValueChanged);
        }

        private bool IsLong => _list.ViewportHeight > 0f && _list.MaxOffset >= _list.ViewportHeight * (MIN_SCREENS - 1f);

        private float TravelHeight => Mathf.Max(1f, _track.rect.height - THUMB_HEIGHT);

        private void Show()
        {
            if (!IsLong)
            {
                if (_shown) HideNow();
                return;
            }

            _hideAt = Time.unscaledTime + HIDE_DELAY;
            PlaceThumb();
            if (_shown && !_fade.IsActive())
            {
                return;
            }

            _shown = true;
            _group.blocksRaycasts = true;
            _fade.TryCancel();
            _fade = LMotion.Create(_group.alpha, 1f, LibraryTheme.Motion.FAST)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(alpha => _group.alpha = alpha);
        }

        private void FadeOut()
        {
            _shown = false;
            _group.blocksRaycasts = false;
            _fade.TryCancel();
            _fade = LMotion.Create(_group.alpha, 0f, LibraryTheme.Motion.STANDARD)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(alpha => _group.alpha = alpha);
        }

        /// <summary>Takes the thumb off at once, for a list about to move on its own.</summary>
        internal void Hide()
        {
            SetThumbHeld(false);
            HideNow();
        }

        private void HideNow()
        {
            _fade.TryCancel();
            _fade = default;
            _shown = false;
            _group.alpha = 0f;
            _group.blocksRaycasts = false;
        }

        /// <summary>Puts the thumb where the list's offset says, top of the track for the top of the list.</summary>
        private void PlaceThumb()
        {
            float share = _list.MaxOffset > 0f ? Mathf.Clamp01(_list.Offset / _list.MaxOffset) : 0f;
            float y = -(THUMB_HEIGHT * 0.5f + share * TravelHeight);
            // Writing the position dirties the canvas even when it is the same.
            if (!Mathf.Approximately(_thumb.anchoredPosition.y, y))
            {
                _thumb.anchoredPosition = new Vector2(0f, y);
            }
        }

        /// <summary>Where a pointer is on the track, measured down from its top.</summary>
        private float DepthOf(PointerEventData eventData)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_track, eventData.position, eventData.pressEventCamera, out Vector2 local);
            return _track.rect.yMax - local.y;
        }

        private void TakeThumb(PointerEventData eventData)
        {
            if (!_shown)
            {
                return;
            }

            _grab = DepthOf(eventData) - -_thumb.anchoredPosition.y;
            _scroll.StopMovement();
            SetThumbHeld(true);
        }

        private void DragThumb(PointerEventData eventData)
        {
            if (!_thumbHeld)
            {
                return;
            }

            float share = Mathf.Clamp01((DepthOf(eventData) - _grab - THUMB_HEIGHT * 0.5f) / TravelHeight);
            _list.SetOffset(share * _list.MaxOffset);
            _hideAt = Time.unscaledTime + HIDE_DELAY;
            PlaceThumb();
        }

        private void ReleaseThumb()
        {
            if (!_thumbHeld)
            {
                return;
            }

            _hideAt = Time.unscaledTime + HIDE_DELAY;
            SetThumbHeld(false);
        }

        private void SetThumbHeld(bool held)
        {
            if (_thumbHeld == held)
            {
                return;
            }

            _thumbHeld = held;
            if (_pillImage == null)
            {
                return;
            }

            _pillImage.color = held ? LibraryTheme.Colors.TextPrimary : LibraryTheme.Colors.TextMuted;
            _widen.TryCancel();
            _widen = LMotion.Create(_pill.sizeDelta.x, held ? PILL_HELD_WIDTH : PILL_WIDTH, LibraryTheme.Motion.FAST)
                .WithEase(Ease.OutCubic)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(width => _pill.sizeDelta = new Vector2(width, THUMB_HEIGHT));
            RaiseThumbHeldChanged(held);
        }

        private void RaiseThumbHeldChanged(bool held) => ThumbHeldChanged?.Invoke(held);

        /// <summary>The thumb's touch target: hands its pointer to the scroller, and keeps the drag from the scroll rect.</summary>
        private sealed class Handle : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IInitializePotentialDragHandler,
            IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            internal ListFastScroller Owner { get; set; }

            public void OnPointerDown(PointerEventData eventData) => Owner.TakeThumb(eventData);

            public void OnPointerUp(PointerEventData eventData) => Owner.ReleaseThumb();

            // The list follows from the first pixel, not after the drag threshold.
            public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

            public void OnBeginDrag(PointerEventData eventData) => Owner.DragThumb(eventData);

            public void OnDrag(PointerEventData eventData) => Owner.DragThumb(eventData);

            public void OnEndDrag(PointerEventData eventData) => Owner.ReleaseThumb();
        }
    }
}
