using System;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Chooses a clip's range on the chart itself. The live is held from the start and shows the
    /// frame under whichever anchor was touched last; the track between the two anchors is the
    /// clip. The steps at the bar's ends move that same anchor. 保存剪辑 hands the range back and
    /// leaves, 退出 leaves without it. Like the practice controls, everything stays off the lane.
    /// </summary>
    internal sealed class ClipRangePicker : MonoBehaviour, IPracticeInputArea, ICancelHandler
    {
        private const float EDGE = 24f;
        private const float COLUMN_TOP = 176f;
        private const float COLUMN_WIDTH = 220f;
        private const float PADDING = 12f;
        private const float GAP = 8f;
        private const float ROW = 54f;
        private const float LINE = 34f;
        private const float STEP_WIDTH = 108f;
        private const float BAR_BOTTOM = 30f;
        private const float BAR_HEIGHT = 72f;
        private const float BAR_PADDING = 9f;
        private const float THUMB_INSET = 16f;
        private const float FADE_SECONDS = 0.25f;
        /// <summary>The shortest clip the two anchors can be pushed down to.</summary>
        internal const double MINIMUM_SECONDS = 0.1d;
        // An end anchor this close to the chart's end means "to the end", not a time.
        private const double END_SLACK_SECONDS = 0.005d;

        private IPracticeControls _controls;
        private Action<double, double?> _save;
        private CanvasGroup _group;
        private Image _curtain;
        private ClipRangeBar _bar;
        private TextMeshProUGUI _fromLabel;
        private TextMeshProUGUI _toLabel;
        private TextMeshProUGUI _lengthLabel;
        private double _from;
        private double _to;
        private bool _endSelected;
        private double _shown = double.NaN;
        private bool _leaving;

        /// <param name="to">Null for a clip that runs to the end of the chart.</param>
        /// <param name="save">Receives the chosen range, its end null when it runs to the chart's end.</param>
        internal static void Create(Transform parent, IPracticeControls controls, double from, double? to, Action<double, double?> save)
        {
            var root = new GameObject("ClipRangePicker", typeof(RectTransform));
            root.transform.SetParent(parent, false);
            root.AddComponent<ClipRangePicker>().Build(controls, from, to, save);
        }

        internal double From => _from;
        internal double To => _to;
        internal bool EndSelected => _endSelected;

        // The same span as the practice bar: from where an ordinary live's info page goes away to
        // where its result effect plays. Its start can be below the chart's zero.
        private double Low => _controls.MinimumSeconds;
        private double High => Math.Max(Low, _controls.MaximumSeconds);

        private void Build(IPracticeControls controls, double from, double? to, Action<double, double?> save)
        {
            _controls = controls;
            _save = save;
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 190;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            gameObject.AddComponent<GraphicRaycaster>();
            var menu = LibraryUi.CreateRect("Picker", transform);
            LibraryUi.Stretch(menu);
            _group = menu.gameObject.AddComponent<CanvasGroup>();
            FitSafeArea(menu);

            double span = High - Low;
            double least = Math.Min(MINIMUM_SECONDS, span);
            _from = Math.Clamp(from, Low, High - least);
            _to = Math.Clamp(to ?? High, _from + least, High);

            float height = 2f * PADDING + 3f * LINE + 2f * GAP;
            RectTransform status = Column(menu, "Range", 0f, height);
            float top = PADDING;
            _fromLabel = Line(status, "From", ref top);
            _toLabel = Line(status, "To", ref top);
            _lengthLabel = Line(status, "Length", ref top);

            RectTransform actions = Column(menu, "Actions", 1f, 2f * PADDING + 2f * ROW + GAP);
            top = PADDING;
            Row(PracticeWidgets.IconButton(actions, "Save", LibraryIcon.Check, L.T("保存剪辑"), Save,
                LibraryTheme.Colors.DefaultAccent, LibraryTheme.Colors.TextOnAccent, bold: true).transform, ref top, ROW);
            Row(PracticeWidgets.IconButton(actions, "Quit", LibraryIcon.Close, L.T("退出"), Leave,
                LibraryTheme.Colors.DangerSurface, LibraryTheme.Colors.Danger).transform, ref top, ROW);

            RectTransform bar = PracticeWidgets.Raised("Scrub", menu, LibraryTheme.Radius.Pill(BAR_HEIGHT), LibraryTheme.Colors.Surface, 28f, 8f, 130);
            LibraryWidgets.Outline(bar.Find("Back").GetComponent<Image>(), LibraryTheme.Radius.Pill(BAR_HEIGHT));
            bar.anchorMin = Vector2.zero;
            bar.anchorMax = new Vector2(1f, 0f);
            bar.pivot = new Vector2(0.5f, 0f);
            bar.offsetMin = new Vector2(EDGE, BAR_BOTTOM);
            bar.offsetMax = new Vector2(-EDGE, BAR_BOTTOM + BAR_HEIGHT);
            float step = BAR_HEIGHT - 2f * BAR_PADDING;
            AddStep(bar, "Back100", "−100ms", 0f, BAR_PADDING, step, -0.1d);
            AddStep(bar, "Back10", "−10ms", 0f, BAR_PADDING + STEP_WIDTH + GAP, step, -0.01d);
            AddStep(bar, "Forward10", "+10ms", 1f, -(BAR_PADDING + STEP_WIDTH + GAP), step, 0.01d);
            AddStep(bar, "Forward100", "+100ms", 1f, -BAR_PADDING, step, 0.1d);

            Image hit = LibraryUi.CreateImage("Progress", bar, Color.clear);
            hit.raycastTarget = true;
            float steps = BAR_PADDING + 2f * (STEP_WIDTH + GAP) + GAP;
            LibraryWidgets.Inset(hit.rectTransform, steps, 0f, steps, 0f);
            var track = LibraryWidgets.Panel("Track", hit.transform, 6f, LibraryTheme.Colors.Control);
            track.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            track.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            track.rectTransform.offsetMin = new Vector2(0f, -6f);
            track.rectTransform.offsetMax = new Vector2(0f, 6f);
            var travel = LibraryUi.CreateRect("Travel", hit.transform);
            LibraryWidgets.Inset(travel, THUMB_INSET, 0f, THUMB_INSET, 0f);
            Image fill = LibraryWidgets.Panel("Fill", travel, 6f, LibraryTheme.Colors.DefaultAccent);
            _bar = hit.gameObject.AddComponent<ClipRangeBar>();
            _bar.Bind(travel, fill.rectTransform, Thumb(travel, "Start"), Thumb(travel, "End"));
            _bar.Dragged = OnDragged;

            _curtain = LibraryUi.CreateImage("Curtain", transform, Color.black);
            LibraryUi.Stretch(_curtain.rectTransform);
            _curtain.raycastTarget = false;
            if (!_controls.Paused && !_controls.Completed) _controls.TogglePause();
            Show();
        }

        private static RectTransform Thumb(RectTransform travel, string id)
        {
            RectTransform handle = PracticeWidgets.Raised(id, travel, 13f, LibraryTheme.Colors.DefaultAccent, 10f, 2f, 150);
            handle.anchorMin = new Vector2(0f, 0f);
            handle.anchorMax = new Vector2(0f, 1f);
            handle.sizeDelta = new Vector2(26f, -18f);
            Image grip = LibraryWidgets.Panel("Grip", handle, 3f, LibraryTheme.Colors.TextOnAccent);
            var center = new Vector2(0.5f, 0.5f);
            LibraryWidgets.Place(grip.rectTransform, center, center, Vector2.zero, new Vector2(6f, 22f));
            return handle;
        }

        private static RectTransform Column(RectTransform menu, string id, float side, float height)
        {
            RectTransform panel = PracticeWidgets.Raised(id, menu, LibraryTheme.Radius.PANEL, LibraryTheme.Colors.Surface, 28f, 8f, 130);
            LibraryWidgets.Outline(panel.Find("Back").GetComponent<Image>(), LibraryTheme.Radius.PANEL);
            var corner = new Vector2(side, 1f);
            LibraryWidgets.Place(panel, corner, corner, new Vector2(side > 0f ? -EDGE : EDGE, -COLUMN_TOP), new Vector2(COLUMN_WIDTH, height));
            return panel;
        }

        private static void Row(Transform control, ref float top, float height)
        {
            var rect = (RectTransform)control;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(PADDING, -top - height);
            rect.offsetMax = new Vector2(-PADDING, -top);
            top += height + GAP;
        }

        private static TextMeshProUGUI Line(RectTransform panel, string id, ref float top)
        {
            TextMeshProUGUI label = LibraryWidgets.Label(id, panel, string.Empty, 21f, LibraryTheme.Colors.TextPrimary,
                alignment: TextAlignmentOptions.Center);
            Row(label.transform, ref top, LINE);
            return label;
        }

        private void AddStep(RectTransform bar, string id, string text, float side, float offset, float height, double seconds)
        {
            var button = LibraryWidgets.PillButton(id, bar, text, () => Step(seconds), STEP_WIDTH, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 19f);
            var anchor = new Vector2(side, 0.5f);
            LibraryWidgets.Place((RectTransform)button.transform, anchor, anchor, new Vector2(offset, 0f), new Vector2(STEP_WIDTH, height));
        }

        private float Place(double seconds) => High > Low ? (float)((seconds - Low) / (High - Low)) : 0f;

        private void OnDragged(bool end, float value) => Move(end, Low + value * (High - Low));

        private void Step(double seconds) => Move(_endSelected, (_endSelected ? _to : _from) + seconds);

        /// <summary>Moves one anchor, keeping the other where it is and the clip at least its shortest length.</summary>
        internal void Move(bool end, double seconds)
        {
            if (_leaving) return;
            double least = Math.Min(MINIMUM_SECONDS, High - Low);
            _endSelected = end;
            if (end) _to = Math.Clamp(seconds, _from + least, High);
            else _from = Math.Clamp(seconds, Low, _to - least);
            Show();
        }

        private void Show()
        {
            _bar.Show(Place(_from), Place(_to), _endSelected);
            _fromLabel.text = L.T("开始  {0}", PracticeForm.Time(_from));
            _toLabel.text = L.T("结束  {0}", PracticeForm.Time(_to));
            _lengthLabel.text = L.T("时长  {0} 秒", (_to - _from).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            _fromLabel.color = _endSelected ? LibraryTheme.Colors.TextSecondary : LibraryTheme.Colors.DefaultAccent;
            _toLabel.color = _endSelected ? LibraryTheme.Colors.DefaultAccent : LibraryTheme.Colors.TextSecondary;
        }

        private void Save()
        {
            if (_leaving) return;
            _save?.Invoke(_from, _to >= High - END_SLACK_SECONDS ? (double?)null : _to);
            Leave();
        }

        private void Leave()
        {
            if (_leaving) return;
            _leaving = true;
            _group.blocksRaycasts = false;
            _group.interactable = false;
        }

        public void OnCancel(BaseEventData eventData) => Leave();

        public bool ContainsControl(Vector2 position) => true;

        private void Update() => Refresh(Time.unscaledDeltaTime);

        /// <summary>Shows the frame under the selected anchor: one seek a frame, and only when it moved.</summary>
        internal void Refresh(float seconds)
        {
            if (_controls == null) return;
            Color shade = _curtain.color;
            shade.a = Mathf.MoveTowards(shade.a, _leaving ? 1f : 0f, seconds / FADE_SECONDS);
            _curtain.color = shade;
            if (_leaving)
            {
                if (shade.a == 1f)
                {
                    var controls = _controls;
                    _controls = null;
                    controls.Quit();
                }
                return;
            }

            double shown = _endSelected ? _to : _from;
            if (shown == _shown || !_controls.Paused && !_controls.Completed) return;
            _shown = shown;
            _controls.Seek(shown);
        }

        private static void FitSafeArea(RectTransform menu)
        {
            if (Screen.width <= 0 || Screen.height <= 0) return;
            Rect safe = Screen.safeArea;
            menu.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
            menu.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
        }
    }

    /// <summary>
    /// A track with two thumbs. A press takes the nearer thumb and drags it; the owner decides
    /// where it may go and tells the bar what to draw.
    /// </summary>
    internal sealed class ClipRangeBar : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private RectTransform _travel;
        private RectTransform _fill;
        private RectTransform _start;
        private RectTransform _end;
        private float _from;
        private float _to;
        private int? _pointer;
        private bool _draggingEnd;

        /// <summary>Which thumb is held (true for the end) and where along the track, 0 to 1.</summary>
        internal Action<bool, float> Dragged;

        internal void Bind(RectTransform travel, RectTransform fill, RectTransform start, RectTransform end)
        {
            _travel = travel;
            _fill = fill;
            _start = start;
            _end = end;
            _fill.SetAsFirstSibling();
        }

        internal void Show(float from, float to, bool endSelected)
        {
            _from = from;
            _to = to;
            _fill.anchorMin = new Vector2(from, 0.5f);
            _fill.anchorMax = new Vector2(to, 0.5f);
            _fill.offsetMin = new Vector2(0f, -6f);
            _fill.offsetMax = new Vector2(0f, 6f);
            PlaceThumb(_start, from, !endSelected);
            PlaceThumb(_end, to, endSelected);
            // The selected thumb is drawn last, so it stays visible where the two meet.
            (endSelected ? _end : _start).SetAsLastSibling();
        }

        private static void PlaceThumb(RectTransform thumb, float value, bool selected)
        {
            thumb.anchorMin = new Vector2(value, 0f);
            thumb.anchorMax = new Vector2(value, 1f);
            thumb.anchoredPosition = Vector2.zero;
            // The anchor the steps move is the full-sized one.
            thumb.localScale = selected ? Vector3.one : new Vector3(0.72f, 0.72f, 1f);
        }

        /// <summary>The thumb a press at <paramref name="value"/> takes: the nearer one, the end on a tie past it.</summary>
        internal bool Nearest(float value)
        {
            float toStart = Mathf.Abs(value - _from);
            float toEnd = Mathf.Abs(value - _to);
            return toEnd < toStart || toEnd == toStart && value >= _to;
        }

        public void OnPointerDown(PointerEventData data)
        {
            if (_pointer.HasValue || data.button != PointerEventData.InputButton.Left || !TryValue(data, out float value)) return;
            _pointer = data.pointerId;
            _draggingEnd = Nearest(value);
            Dragged?.Invoke(_draggingEnd, value);
        }

        public void OnDrag(PointerEventData data)
        {
            if (_pointer == data.pointerId && TryValue(data, out float value)) Dragged?.Invoke(_draggingEnd, value);
        }

        public void OnPointerUp(PointerEventData data)
        {
            if (_pointer == data.pointerId) _pointer = null;
        }

        private void OnDisable() => _pointer = null;

        private bool TryValue(PointerEventData data, out float value)
        {
            value = 0f;
            Rect area = _travel.rect;
            if (area.width <= 0f || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _travel, data.position, data.pressEventCamera, out Vector2 point)) return false;
            value = Mathf.Clamp01((point.x - area.xMin) / area.width);
            return true;
        }
    }
}
