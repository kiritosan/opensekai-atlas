using System.Collections.Generic;
using System.Globalization;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace OpenSekai.App.UI
{
    internal sealed class PracticeLiveControls : MonoBehaviour, IPracticeInputArea
    {
        private const float EDGE = 24f;
        private const float COLUMN_TOP = 176f;
        private const float COLUMN_WIDTH = 220f;
        private const float PADDING = 12f;
        private const float GAP = 8f;
        private const float ROW = 54f;
        private const float TIME_HEIGHT = 40f;
        private const float TITLE_HEIGHT = 26f;
        private const float STEP_WIDTH = 108f;
        // High enough for the bar to cover the HUD's AUTO LIVE badge in the bottom corner.
        private const float BAR_BOTTOM = 30f;
        private const float BAR_HEIGHT = 72f;
        private const float BAR_PADDING = 9f;
        private const float THUMB_INSET = 16f;
        private const float RATE_STEP = 0.05f;
        private const float LEAVE_SECONDS = 0.25f;
        // Two places closer than this are the same place: half of the finest step.
        private const double SAME_PLACE_SECONDS = 0.005d;
        private const int MAX_MARKS = PracticeMarkerStore.MAX_MARKS;

        private IPracticeControls _controls;
        private PracticeMarkerStore _store;
        private string _chart;
        private TMP_InputField _speed;
        private TextMeshProUGUI _pauseLabel;
        private TextMeshProUGUI _position;
        private TextMeshProUGUI _toggleLabel;
        private RectTransform _fill;
        private RectTransform _markViews;
        private RectTransform _markHits;
        // The thumb is the anchor the player returns to, not the playhead: the first pause
        // drops it at the cursor and after that only the player moves it. NaN until then.
        private double _anchor = double.NaN;
        private List<double> _marks = new List<double>();
        private bool _hideCompleted;
        private RectTransform _menu;
        private CanvasGroup _group;
        private bool _leaving;
        private PracticeSeekSlider _slider;
        private float _errorUntil;
        private double _displayedRate = double.NaN;
        private long _displayedSecond = long.MinValue;
        private bool? _displayedOnMark;
        private float _scrubbed = float.NaN;
        private float _nextScrubSeek;
        private const float SCRUB_SEEK_INTERVAL = 0.1f;

        internal static void Create(Transform parent, IPracticeControls controls) =>
            Create(parent, controls, false, PracticeMarkerStore.Shared, PlaySessionContext.ChartHash);

        internal static void CreateForSong(Transform parent, IPracticeControls controls) =>
            Create(parent, controls, true, PracticeMarkerStore.Shared, PlaySessionContext.ChartHash);

        /// <param name="chart">The chart's hash; markers are kept under it. Empty keeps them for this take only.</param>
        internal static void Create(Transform parent, IPracticeControls controls, bool hideCompleted,
            PracticeMarkerStore store, string chart)
        {
            var root = new GameObject("PracticeControls", typeof(RectTransform));
            root.transform.SetParent(parent, false);
            var view = root.AddComponent<PracticeLiveControls>();
            view._hideCompleted = hideCompleted;
            view._store = store;
            view._chart = chart ?? string.Empty;
            view.Build(controls);
        }

        // The lane is a trapezoid: a point at the top centre widening to the judgment line.
        // Everything here sits outside it: columns under the top HUD corners, and one bar
        // along the bottom edge below the judgment line. Nothing dims the screen.
        private void Build(IPracticeControls controls)
        {
            _controls = controls;
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 190;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            gameObject.AddComponent<GraphicRaycaster>();

            _menu = LibraryUi.CreateRect("PauseMenu", transform);
            LibraryUi.Stretch(_menu);
            _group = _menu.gameObject.AddComponent<CanvasGroup>();
            _menu.gameObject.SetActive(false);

            // Both columns are one height: the left one sets it and the three actions share it.
            float height = 2f * PADDING + TIME_HEIGHT + TITLE_HEIGHT + 5f * ROW + 6f * GAP;
            BuildStatus(height);
            BuildActions(height);
            BuildBar();
            if (_store != null && _chart.Length > 0) _marks = _store.Load(_chart);
            ShowMarks();
            Refresh();
        }

        private void BuildStatus(float height)
        {
            float top = PADDING;
            RectTransform panel = Column("Status", 0f, COLUMN_TOP, height);
            _position = LibraryWidgets.Label("Time", panel, "", 24f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold,
                TextAlignmentOptions.Center);
            Row(_position.transform, ref top, TIME_HEIGHT);

            float row = top;
            var name = LibraryWidgets.Label("RateName", panel, L.T("倍速"), 20f, LibraryTheme.Colors.TextSecondary,
                alignment: TextAlignmentOptions.Center);
            Row(name.transform, ref row, ROW, 0f, 0.3f);
            row = top;
            _speed = LibraryWidgets.TextField("Rate", panel, ROW, "1");
            Row(_speed.transform, ref row, ROW, 0.3f, 0.84f);
            _speed.onEndEdit.AddListener(SubmitSpeed);
            var unit = LibraryWidgets.Label("RateUnit", panel, "x", 22f, LibraryTheme.Colors.TextSecondary,
                alignment: TextAlignmentOptions.Center);
            Row(unit.transform, ref top, ROW, 0.84f, 1f);

            row = top;
            Row(PracticeWidgets.IconButton(panel, "Slower", LibraryIcon.Minus, null, () => Nudge(-RATE_STEP),
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary).transform, ref row, ROW, 0f, 0.5f);
            Row(PracticeWidgets.IconButton(panel, "Faster", LibraryIcon.Add, null, () => Nudge(RATE_STEP),
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary).transform, ref top, ROW, 0.5f, 1f);

            var title = LibraryWidgets.Label("MarksTitle", panel, L.T("标记"), 18f, LibraryTheme.Colors.TextSecondary,
                alignment: TextAlignmentOptions.Center);
            Row(title.transform, ref top, TITLE_HEIGHT);
            row = top;
            Row(PracticeWidgets.IconButton(panel, "Prev", LibraryIcon.Back, null, () => JumpToMark(-1),
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary).transform, ref row, ROW, 0f, 0.5f);
            Row(PracticeWidgets.IconButton(panel, "Next", LibraryIcon.Forward, null, () => JumpToMark(1),
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary).transform, ref top, ROW, 0.5f, 1f);
            var toggle = PracticeWidgets.IconButton(panel, "Toggle", LibraryIcon.Tag, L.T("添加标记"), ToggleMark,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary);
            _toggleLabel = toggle.GetComponentInChildren<TextMeshProUGUI>();
            Row(toggle.transform, ref top, ROW);
            Row(PracticeWidgets.IconButton(panel, "Reset", LibraryIcon.Trash, L.T("重置标记"), ResetMarks,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary).transform, ref top, ROW);
        }

        private void BuildActions(float height)
        {
            float top = PADDING;
            float button = (height - 2f * PADDING - 2f * GAP) / 3f;
            RectTransform panel = Column("Actions", 1f, COLUMN_TOP, height);
            var pause = PracticeWidgets.IconButton(panel, "Pause", LibraryIcon.Play, L.T("暂停"), () =>
            {
                if (_controls.Completed) _controls.Restart();
                else _controls.TogglePause();
            }, LibraryTheme.Colors.DefaultAccent, LibraryTheme.Colors.TextOnAccent, bold: true);
            _pauseLabel = pause.GetComponentInChildren<TextMeshProUGUI>();
            Row(pause.transform, ref top, button);
            Row(PracticeWidgets.IconButton(panel, "Restart", LibraryIcon.Refresh, L.T("回到锚点"), ReplayFromAnchor,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary).transform, ref top, button);
            Row(PracticeWidgets.IconButton(panel, "Quit", LibraryIcon.Close, L.T("退出练习"), Leave,
                LibraryTheme.Colors.DangerSurface, LibraryTheme.Colors.Danger).transform, ref top, button);
        }

        // One bar in the panels' own surface carries the steps and the track; the accent is
        // kept for what moves on it.
        private void BuildBar()
        {
            RectTransform bar = PracticeWidgets.Raised("Scrub", _menu, LibraryTheme.Radius.Pill(BAR_HEIGHT), LibraryTheme.Colors.Surface, 28f, 8f, 130);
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
            // The played part. It shares the thumb's travel, so the two meet at the same time,
            // and reaches back over the inset so the track is lit from its very start.
            var played = LibraryUi.CreateRect("Played", track.transform);
            LibraryWidgets.Inset(played, THUMB_INSET, 0f, THUMB_INSET, 0f);
            _fill = LibraryWidgets.Panel("Fill", played, 6f, LibraryTheme.Colors.DefaultAccent).rectTransform;
            _fill.anchorMin = Vector2.zero;
            _fill.anchorMax = new Vector2(0f, 1f);
            _fill.offsetMin = new Vector2(-THUMB_INSET, 0f);
            _fill.offsetMax = Vector2.zero;
            // Markers lie under the thumb: a tap near one moves the anchor there, while a thumb
            // resting on a marker is still the thing a finger picks up.
            _markViews = LibraryUi.CreateRect("Marks", hit.transform);
            LibraryWidgets.Inset(_markViews, THUMB_INSET, 0f, THUMB_INSET, 0f);
            _markHits = LibraryUi.CreateRect("MarkHits", hit.transform);
            LibraryWidgets.Inset(_markHits, THUMB_INSET, 0f, THUMB_INSET, 0f);
            var travel = LibraryUi.CreateRect("Travel", hit.transform);
            LibraryWidgets.Inset(travel, THUMB_INSET, 0f, THUMB_INSET, 0f);
            RectTransform handle = PracticeWidgets.Raised("Handle", travel, 13f, LibraryTheme.Colors.DefaultAccent, 10f, 2f, 150);
            handle.sizeDelta = new Vector2(26f, -18f);
            Image grip = LibraryWidgets.Panel("Grip", handle, 3f, LibraryTheme.Colors.TextOnAccent);
            var center = new Vector2(0.5f, 0.5f);
            LibraryWidgets.Place(grip.rectTransform, center, center, Vector2.zero, new Vector2(6f, 22f));
            _slider = hit.gameObject.AddComponent<PracticeSeekSlider>();
            _slider.targetGraphic = handle.Find("Back").GetComponent<Image>();
            _slider.handleRect = handle;
            _slider.transition = Selectable.Transition.None;
            // Slider uses normalized coordinates so long charts retain the complete range.
            // A drag is followed once a frame in Refresh; this covers its release and key presses.
            _slider.onValueChanged.AddListener(value =>
            {
                if (!_slider.Scrubbing) SeekTo(value);
            });
        }

        private RectTransform Column(string id, float side, float columnTop, float height)
        {
            RectTransform panel = PracticeWidgets.Raised(id, _menu, LibraryTheme.Radius.PANEL, LibraryTheme.Colors.Surface, 28f, 8f, 130);
            LibraryWidgets.Outline(panel.Find("Back").GetComponent<Image>(), LibraryTheme.Radius.PANEL);
            var corner = new Vector2(side, 1f);
            LibraryWidgets.Place(panel, corner, corner,
                new Vector2(side > 0f ? -EDGE : EDGE, -columnTop), new Vector2(COLUMN_WIDTH, height));
            return panel;
        }

        // Stacks a control down a column and advances the cursor past it.
        private static void Row(Transform control, ref float top, float height, float left = 0f, float right = 1f)
        {
            var rect = (RectTransform)control;
            rect.anchorMin = new Vector2(left, 1f);
            rect.anchorMax = new Vector2(right, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(left > 0f ? GAP * 0.5f : PADDING, -top - height);
            rect.offsetMax = new Vector2(right < 1f ? -GAP * 0.5f : -PADDING, -top);
            top += height + GAP;
        }

        private void AddStep(RectTransform bar, string id, string text, float side, float offset, float height, double seconds)
        {
            var button = LibraryWidgets.PillButton(id, bar, text, () => Step(seconds), STEP_WIDTH, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 19f);
            var anchor = new Vector2(side, 0.5f);
            LibraryWidgets.Place((RectTransform)button.transform, anchor, anchor, new Vector2(offset, 0f),
                new Vector2(STEP_WIDTH, height));
        }

        // The bar runs from where an ordinary live's info page goes away to where its result
        // effect plays. Its readout counts from that start, so 00:00 is the same moment in both.
        private double From => _controls.MinimumSeconds;

        private double To => System.Math.Max(From, _controls.MaximumSeconds);

        private float Place(double seconds) => To > From ? (float)((seconds - From) / (To - From)) : 0f;

        private void SeekTo(float value) => MoveAnchor(From + value * (To - From));

        // Moving the anchor always shows it: the picture jumps there with it.
        private void MoveAnchor(double seconds)
        {
            if (!_controls.Paused && !_controls.Completed) return;
            _anchor = System.Math.Clamp(seconds, From, To);
            if (!_slider.Scrubbing) _slider.SetValueWithoutNotify(Place(_anchor));
            _controls.Seek(_anchor);
        }

        // The live fades out behind a quit; the controls go with it instead of staying lit
        // over the fade until the scene is gone.
        private void Leave()
        {
            if (_leaving) return;
            _leaving = true;
            _group.blocksRaycasts = false;
            _controls.Quit();
        }

        internal void Fade(float seconds)
        {
            _group.alpha = Mathf.Max(0f, _group.alpha - seconds / LEAVE_SECONDS);
            if (_group.alpha <= 0f) _menu.gameObject.SetActive(false);
        }

        private void ReplayFromAnchor()
        {
            if (double.IsNaN(_anchor) || !_controls.Paused && !_controls.Completed) return;
            _controls.Seek(_anchor);
            if (_controls.Paused) _controls.TogglePause();
        }

        private void Step(double seconds)
        {
            if (!double.IsNaN(_anchor)) MoveAnchor(_anchor + seconds);
        }

        private int MarkAtAnchor() => double.IsNaN(_anchor) ? -1
            : _marks.FindIndex(mark => System.Math.Abs(mark - _anchor) < SAME_PLACE_SECONDS);

        private void ToggleMark()
        {
            if (double.IsNaN(_anchor)) return;
            int index = MarkAtAnchor();
            if (index >= 0) _marks.RemoveAt(index);
            else if (_marks.Count >= MAX_MARKS)
            {
                // Every mark is a view and a hit area on the bar; past this many they only overlap (X-A11).
                _position.text = L.N("最多 {0} 个标记", "最多 {0} 个标记", MAX_MARKS);
                _errorUntil = Time.unscaledTime + 2f;
                _displayedSecond = long.MinValue;
                return;
            }
            else
            {
                _marks.Add(_anchor);
                _marks.Sort();
            }
            SaveMarks();
        }

        private void ResetMarks()
        {
            if (_marks.Count == 0) return;
            _marks.Clear();
            SaveMarks();
        }

        private void JumpToMark(int direction)
        {
            if (double.IsNaN(_anchor)) return;
            int index = direction < 0
                ? _marks.FindLastIndex(mark => mark < _anchor - SAME_PLACE_SECONDS)
                : _marks.FindIndex(mark => mark > _anchor + SAME_PLACE_SECONDS);
            if (index >= 0) MoveAnchor(_marks[index]);
        }

        private void SaveMarks()
        {
            if (_chart.Length > 0) _store?.Save(_chart, _marks);
            ShowMarks();
        }

        private void ShowMarks()
        {
            Clear(_markViews);
            Clear(_markHits);
            Color32 grey = LibraryTheme.Colors.TextSecondary;
            grey.a = 120;
            foreach (double mark in _marks)
            {
                if (mark < From || mark > To) continue;
                float x = Place(mark);
                Image image = LibraryWidgets.Panel("Mark", _markViews, 9f, grey);
                PlaceMark(image.rectTransform, x, new Vector2(18f, -22f));
                // The pill is small; what a finger aims at is as large as a step button.
                Image reach = LibraryUi.CreateImage("Hit", _markHits, Color.clear);
                reach.raycastTarget = true;
                PlaceMark(reach.rectTransform, x, new Vector2(STEP_WIDTH, -2f * BAR_PADDING));
                reach.gameObject.AddComponent<PracticeMarkHit>().Tapped = OnMarkTapped;
            }
            _displayedOnMark = null;
        }

        private static void PlaceMark(RectTransform rect, float x, Vector2 size)
        {
            rect.anchorMin = new Vector2(x, 0f);
            rect.anchorMax = new Vector2(x, 1f);
            rect.sizeDelta = size;
            rect.anchoredPosition = Vector2.zero;
        }

        private static void Clear(RectTransform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                GameObject old = parent.GetChild(i).gameObject;
                old.transform.SetParent(null, false);
                if (Application.isPlaying) Destroy(old);
                else DestroyImmediate(old);
            }
        }

        private void OnMarkTapped(PointerEventData data)
        {
            Rect area = _markHits.rect;
            if (area.width <= 0f || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _markHits, data.position, data.pressEventCamera, out Vector2 point)) return;
            if (TapMark((point.x - area.xMin) / area.width, STEP_WIDTH * 0.5f / area.width)) UiSound.Play(UiCue.Press);
        }

        /// <summary>
        /// Puts the anchor on the marker a tap at <paramref name="value"/> reaches. Reaches overlap
        /// where markers are close; only then does the distance decide, and the nearest one wins.
        /// </summary>
        internal bool TapMark(float value, float reach)
        {
            int nearest = -1;
            float distance = reach;
            for (int i = 0; i < _marks.Count; i++)
            {
                float away = Mathf.Abs(Place(_marks[i]) - value);
                if (away > distance) continue;
                distance = away;
                nearest = i;
            }
            if (nearest < 0) return false;
            MoveAnchor(_marks[nearest]);
            return true;
        }

        private void Nudge(float change)
        {
            _controls.SetRate(Mathf.Clamp((float)System.Math.Round(_controls.Rate + change, 5),
                PracticeStep.MIN_SPEED, PracticeStep.MAX_SPEED));
        }

        private void SubmitSpeed(string value)
        {
            try { _controls.SetRate(PracticeForm.Speed(value)); }
            catch (System.FormatException e)
            {
                _position.text = e.Message;
                _errorUntil = Time.unscaledTime + 2f;
                _displayedSecond = long.MinValue;
            }
            _displayedRate = double.NaN;
        }

        // Only the panels and the bar capture a touch; the gaps between them, the judgement line
        // included, stay with the lanes so a finger resting there plays on after resuming. The menu
        // is on an overlay canvas, so a hit test needs no camera (X-A11).
        public bool ContainsControl(Vector2 position)
        {
            if (!_menu.gameObject.activeSelf) return false;
            foreach (Transform child in _menu)
            {
                if (child.gameObject.activeSelf && child is RectTransform rect
                    && RectTransformUtility.RectangleContainsScreenPoint(rect, position, null))
                    return true;
            }
            return false;
        }

        private void Update() => Refresh();

        internal void Refresh()
        {
            if (_controls == null) return;
            if (_leaving)
            {
                if (_menu.gameObject.activeSelf) Fade(Time.unscaledDeltaTime);
                return;
            }
            // The lane follows the thumb. A seek rebuilds the whole take's judgement state and previews
            // the chart, so while it moves it seeks at most every SCRUB_SEEK_INTERVAL; the last place
            // the thumb was left at is always sought (X-A3).
            if (_slider.Scrubbing)
            {
                if (_scrubbed != _slider.value && Time.unscaledTime >= _nextScrubSeek)
                {
                    SeekTo(_scrubbed = _slider.value);
                    _nextScrubSeek = Time.unscaledTime + SCRUB_SEEK_INTERVAL;
                }
            }
            else
            {
                if (!float.IsNaN(_scrubbed) && _scrubbed != _slider.value) SeekTo(_slider.value);
                _scrubbed = float.NaN;
                _nextScrubSeek = 0f;
            }
            bool visible = _controls.Paused || (_controls.Completed && !_hideCompleted);
            if (visible != _menu.gameObject.activeSelf)
            {
                if (visible)
                {
                    FitSafeArea();
                    UiSound.Play(UiCue.Open);
                }
                _menu.gameObject.SetActive(visible);
            }
            if (!visible) return;
            if (!_speed.isFocused && _displayedRate != _controls.Rate)
            {
                _displayedRate = _controls.Rate;
                _speed.SetTextWithoutNotify(((float)_displayedRate).ToString("G", CultureInfo.InvariantCulture));
            }

            double position = System.Math.Clamp(_controls.PositionSeconds, From, To);
            if (double.IsNaN(_anchor)) _anchor = position;
            long second = (long)System.Math.Floor(position - From);
            if (Time.unscaledTime >= _errorUntil && _displayedSecond != second)
            {
                _displayedSecond = second;
                _position.text = Clock(second) + " / " + Clock((long)System.Math.Floor(To - From));
            }
            _pauseLabel.text = _controls.Completed ? L.T("重播") : L.T("继续");
            bool onMark = MarkAtAnchor() >= 0;
            if (_displayedOnMark != onMark)
            {
                _displayedOnMark = onMark;
                _toggleLabel.text = onMark ? L.T("删除标记") : L.T("添加标记");
            }

            _slider.interactable = To > From;
            if (!_slider.Scrubbing) _slider.SetValueWithoutNotify(Place(_anchor));
            _fill.anchorMax = new Vector2(Place(position), 1f);
        }

        private static string Clock(long seconds)
        {
            seconds = System.Math.Max(0L, seconds);
            return (seconds / 60).ToString("00", CultureInfo.InvariantCulture) + ":"
                + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        // Keeps the edge-hugging controls clear of notches and rounded corners.
        private void FitSafeArea()
        {
            if (Screen.width <= 0 || Screen.height <= 0) return;
            Rect safe = Screen.safeArea;
            _menu.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
            _menu.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
        }
    }

    // A marker's reach on the bar. It takes the press as well as the click, so the slider
    // underneath does not also jump its thumb to the finger.
    internal sealed class PracticeMarkHit : MonoBehaviour, IPointerDownHandler, IPointerClickHandler
    {
        internal System.Action<PointerEventData> Tapped;

        public void OnPointerDown(PointerEventData data) { }

        public void OnPointerClick(PointerEventData data) => Tapped?.Invoke(data);
    }

    // Seeking rebuilds judgment state and voices, so a finger's moves are not applied as they
    // arrive: the owner seeks once a frame while Scrubbing, and once more on release.
    // Keyboard/gamepad slider changes apply directly.
    internal sealed class PracticeSeekSlider : Slider
    {
        private int? _pointer;
        internal bool Scrubbing => _pointer.HasValue;

        public override void OnPointerDown(PointerEventData data)
        {
            if (_pointer.HasValue || data.button != PointerEventData.InputButton.Left || !IsInteractable()) return;
            _pointer = data.pointerId;
            base.OnPointerDown(data);
        }

        public override void OnDrag(PointerEventData data)
        {
            if (_pointer == data.pointerId) base.OnDrag(data);
        }

        public override void OnPointerUp(PointerEventData data)
        {
            if (_pointer != data.pointerId || data.button != PointerEventData.InputButton.Left) return;
            base.OnPointerUp(data);
            _pointer = null;
            onValueChanged.Invoke(value);
        }

        protected override void OnDisable()
        {
            _pointer = null;
            base.OnDisable();
        }
    }
}
