using System;
using System.Collections.Generic;
using System.Globalization;
using LitMotion;
using OpenSekai.App.Library;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Layout and binding of the 成就 page. On the left, a ring with how many levels are unlocked (the
    /// ones waiting to be are not counted), the total hits and plays, and the latest unlocks; on the
    /// right, the filter tabs and every achievement as a row (<see cref="AchievementRow"/>): what can
    /// be unlocked first, then what is under way, then what is unlocked through and through. After an
    /// unlock the rows move to their new places. Sizes are canvas units at the 1920×1080 reference.
    /// </summary>
    internal sealed class AchievementView : IDisposable
    {
        private const float LEFT_WIDTH = 560f;
        private const float COLUMN_GAP = 28f;
        private static float CARD_RADIUS => LibraryTheme.Radius.CARD;
        private const float PAD = 32f;
        private const float RING = 228f;
        private const float RING_TOP = 84f;
        private const float RING_STROKE = 14f;
        private const float STAT_TOP = RING_TOP + RING + 30f;
        private const float STAT_HEIGHT = 96f;
        private const float RECENT_TOP = STAT_TOP + STAT_HEIGHT + 30f;
        private const float RECENT_HEIGHT = 84f;
        private const float RECENT_GAP = 8f;
        private const float ROW_GAP = 12f;
        private const float ROW_STEP = AchievementRow.HEIGHT + ROW_GAP;
        private const float LIST_TOP = 108f;
        private const float TAB_WIDTH = 146f;
        private const float TAB_HEIGHT = 60f;
        private const float ENTER = 0.9f;
        private const float LIST_STAGGER = 0.05f;
        private const float LIST_FADE = 0.26f;
        private const float COUNT_UP = 0.7f;
        private const float SORT = 0.5f;
        private const float PULSE_PERIOD = 1.5f;

        private readonly AchievementScreen _screen;
        private readonly RectTransform _root;
        private CanvasGroup _leftGroup;
        private RectTransform _leftCard;
        private CanvasGroup _rightGroup;
        private RectTransform _rightCard;

        private Image _ringGlow;
        private Image _ringArc;
        private TextMeshProUGUI _count;
        private TextMeshProUGUI _countTotal;
        private TextMeshProUGUI _countCaption;
        private readonly Stat[] _stats = new Stat[2];
        private VirtualListView _recentList;
        private readonly Dictionary<RectTransform, RecentRow> _recentRows = new();
        private IReadOnlyList<AchievementProgress> _recent = Array.Empty<AchievementProgress>();
        private TextMeshProUGUI _recentEmpty;

        private HomePageTabs _tabs;
        private TextMeshProUGUI _filterCount;
        private RectTransform _listContent;
        private ScrollRect _listScroll;
        private readonly List<AchievementRow> _rows = new List<AchievementRow>();
        private static readonly VirtualListLayout _layout = VirtualListLayout.Rows(0f, AchievementRow.HEIGHT, ROW_GAP);
        private IReadOnlyList<AchievementSeries> _items = Array.Empty<AchievementSeries>();
        private readonly Dictionary<string, int> _indices = new();
        private readonly Dictionary<string, int> _steps = new();
        private int _first;
        private int _end;
        private bool _bindingRows;
        private bool _rowsPending;
        private AchievementRow _buildingRow;
        private float _listTime;
        private int _listFrame;

        /// <summary>Rows bound a frame while a switched filter's list fades in, one after another.</summary>
        private const int ROWS_PER_FRAME = 1;
        private TextMeshProUGUI _listEmpty;

        private readonly List<AchievementProgress> _unreleased = new List<AchievementProgress>();
        private int _unlocked;
        private int _total;
        private float _shownUnlocked;
        private int _shownCount = -1;
        private MotionHandle _enter;
        private MotionHandle _listMotion;
        private MotionHandle _countMotion;
        private MotionHandle _sortMotion;
        private MotionHandle _pulse;

        internal AchievementView(RectTransform parent, AchievementScreen screen)
        {
            _screen = screen;
            _root = LibraryUi.CreateRect("AchievementPage", parent);
            LibraryUi.Stretch(_root);
        }

        internal IEnumerable<object> Build()
        {
            var screen = _screen;
            ServerWidgets.TopBar(_root, L.T("成就"), screen.Back, screen.OpenSettings, out _, out TextMeshProUGUI subtitle, out _);
            subtitle.text = L.T("达成目标后在这里点击解锁，奖牌和头像随之领取");

            float margin = LibraryTheme.Spacing.PAGE_MARGIN;
            RectTransform body = LibraryUi.CreateRect("Body", _root);
            LibraryWidgets.Inset(body, margin, 48f, margin, LibraryTheme.Layout.TOP_BAR_HEIGHT + 8f);
            Vector2 topLeft = new Vector2(0f, 1f);
            Vector2 top = new Vector2(0.5f, 1f);

            yield return null;
            // ---------------------------------------------------------------- the summary
            RectTransform left = LibraryUi.CreateRect("Left", body);
            left.anchorMin = Vector2.zero;
            left.anchorMax = new Vector2(0f, 1f);
            left.pivot = new Vector2(0f, 0.5f);
            left.offsetMin = Vector2.zero;
            left.offsetMax = new Vector2(LEFT_WIDTH, 0f);
            _leftGroup = left.gameObject.AddComponent<CanvasGroup>();
            _leftCard = left;
            RectTransform summary = Card(left, "SummaryCard");
            TextMeshProUGUI summaryTitle = LibraryWidgets.Label("Title", summary, L.T("解锁进度"), 26f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.TopStrip(summaryTitle.rectTransform, PAD, PAD, 26f, 40f);

            yield return null;
            RectTransform ring = LibraryUi.CreateRect("Ring", summary);
            LibraryWidgets.Place(ring, top, top, new Vector2(0f, -RING_TOP), new Vector2(RING, RING));
            _ringGlow = LibraryUi.CreateImage("Glow", ring, HomeTheme.Colors.WithAlpha(HomeTheme.Colors.Gold, 50));
            _ringGlow.sprite = LibraryShapes.Glow();
            _ringGlow.raycastTarget = false;
            LibraryWidgets.Place(_ringGlow.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(RING * 1.9f, RING * 1.9f));
            Image track = LibraryUi.CreateImage("Track", ring, HomeTheme.Colors.Chip);
            track.sprite = LibraryShapes.Ring(RING * 0.5f, RING_STROKE);
            track.raycastTarget = false;
            LibraryUi.Stretch(track.rectTransform);
            _ringArc = LibraryUi.CreateImage("Arc", ring, HomeTheme.Colors.Gold);
            _ringArc.sprite = LibraryShapes.Ring(RING * 0.5f, RING_STROKE);
            _ringArc.raycastTarget = false;
            _ringArc.type = Image.Type.Filled;
            _ringArc.fillMethod = Image.FillMethod.Radial360;
            _ringArc.fillOrigin = (int)Image.Origin360.Top;
            _ringArc.fillClockwise = true;
            LibraryUi.Stretch(_ringArc.rectTransform);
            _count = LibraryWidgets.Label("Count", ring, "0", 96f, LibraryTheme.Colors.TextPrimary, FontStyles.Normal, TextAlignmentOptions.BottomRight);
            LibraryUi.UseCondensedFont(_count);
            _count.overflowMode = TextOverflowModes.Overflow;
            _countTotal = LibraryWidgets.Label("Total", ring, "/ 0", 38f, LibraryTheme.Colors.TextMuted, FontStyles.Normal, TextAlignmentOptions.BottomLeft);
            LibraryUi.UseCondensedFont(_countTotal);
            _countTotal.overflowMode = TextOverflowModes.Overflow;
            _countCaption = LibraryWidgets.Label("Caption", ring, L.T("已解锁"), 18f, LibraryTheme.Colors.TextMuted, FontStyles.Normal,
                TextAlignmentOptions.Center);
            LibraryWidgets.Place(_countCaption.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1f), new Vector2(0f, -34f), new Vector2(RING, 26f));

            yield return null;
            float statWidth = (LEFT_WIDTH - PAD * 2f - 16f) * 0.5f;
            for (int i = 0; i < _stats.Length; i++)
            {
                _stats[i] = new Stat(summary, i);
                LibraryWidgets.Place(_stats[i].Root, topLeft, topLeft, new Vector2(PAD + i * (statWidth + 16f), -STAT_TOP), new Vector2(statWidth, STAT_HEIGHT));
            }

            DanWidgets.Caption(summary, L.T("最近解锁"), PAD + 2f, RECENT_TOP);
            RectTransform recentArea = LibraryUi.CreateRect("RecentArea", summary);
            LibraryWidgets.Inset(recentArea, 16f, 16f, 16f, RECENT_TOP + 38f);
            PackWidgets.Scroll(recentArea, out ScrollRect recentScroll);
            _recentList = VirtualListView.Attach(recentScroll,
                width => VirtualListLayout.Rows(width, RECENT_HEIGHT, RECENT_GAP),
                content =>
                {
                    var row = new RecentRow(content, _recentRows.Count);
                    _recentRows.Add(row.Root, row);
                    return row.Root;
                }, (cell, index) => _recentRows[cell].Bind(_recent[index]));
            _recentEmpty = PackWidgets.Paragraph(recentArea, "Empty", string.Empty, 19f, LibraryTheme.Colors.TextMuted);
            _recentEmpty.alignment = TextAlignmentOptions.Top;
            LibraryWidgets.Inset(_recentEmpty.rectTransform, 24f, 0f, 24f, 18f);

            // ---------------------------------------------------------------- every goal
            RectTransform right = LibraryUi.CreateRect("Right", body);
            LibraryWidgets.Inset(right, LEFT_WIDTH + COLUMN_GAP, 0f, 0f, 0f);
            _rightGroup = right.gameObject.AddComponent<CanvasGroup>();
            _rightCard = right;
            RectTransform list = Card(right, "ListCard");
            yield return null;
            var names = new string[AchievementCopy.CategoryNames.Length];
            Array.Copy(AchievementCopy.CategoryNames, names, names.Length);
            _tabs = new HomePageTabs(list, names, index => screen.SetFilter((AchievementCategory)index), TAB_WIDTH, TAB_HEIGHT, 20f);
            LibraryWidgets.Place(_tabs.Root, topLeft, topLeft, new Vector2(28f, -26f), _tabs.Root.sizeDelta);
            _filterCount = LibraryWidgets.Label("FilterCount", list, string.Empty, 18f, LibraryTheme.Colors.TextMuted, FontStyles.Normal,
                TextAlignmentOptions.Right);
            LibraryWidgets.TopStrip(_filterCount.rectTransform, 28f + _tabs.Root.sizeDelta.x + 20f, PAD, 40f, 30f);
            yield return null;
            RectTransform listArea = LibraryUi.CreateRect("ListArea", list);
            LibraryWidgets.Inset(listArea, 16f, 16f, 16f, LIST_TOP);
            _listContent = PackWidgets.Scroll(listArea, out _listScroll);
            _listScroll.onValueChanged.AddListener(OnScroll);
            // As far as the card goes: an unlock's burst reaches past its row.
            _listScroll.viewport.GetComponent<RectMask2D>().padding = new Vector4(-16f, -16f, -16f, -14f);
            _listEmpty = PackWidgets.Paragraph(listArea, "Empty", string.Empty, 20f, LibraryTheme.Colors.TextMuted);
            _listEmpty.alignment = TextAlignmentOptions.Center;
            LibraryWidgets.Inset(_listEmpty.rectTransform, 24f, 0f, 24f, 120f);
        }

        internal RectTransform Root => _root;

        internal static void PrepareShapes(LibraryShapes.RoundPreload shapes)
        {
            shapes.Add(RING * 0.5f, RING_STROKE);
            AchievementMedal.PrepareShapes(shapes, AchievementPane.MEDAL, true);
            AchievementMedal.PrepareShapes(shapes, 60f, false);
            shapes.Add(AchievementPane.MEDAL * 0.5f, 4f);
            shapes.Add(AchievementPane.MEDAL * 0.5f, 2f);
        }

        internal IEnumerator<object> BindSteps()
        {
            _recentList.DeferBinding = true;
            _bindingRows = true;
            try
            {
                BindTabs();
                BindSummary();
                _countMotion.TryCancel();
                ApplySummary(_unlocked);
                BeginList();
                yield return null;
                while (!_recentList.BindNextVisibleCell()) yield return null;
                yield return null;
                while (!RefreshRows(true, bindingBudget: 1)) yield return null;
                AnimateList(false);
            }
            finally
            {
                _recentList.DeferBinding = false;
                _bindingRows = false;
            }
        }

        /// <summary>Redraws the summary and the list from the screen's goals.</summary>
        internal void Bind()
        {
            BindTabs();
            BindSummary();
            _countMotion.TryCancel();
            ApplySummary(_unlocked);
            BindList(false);
        }

        /// <summary>Redraws the list for the screen's filter; <paramref name="animate"/> fades the rows in one after another.</summary>
        internal void BindList(bool animate)
        {
            BeginList();
            // The rows fade in one after another, so in play the later ones are bound over the next frames:
            // binding them all in the tap's frame took ~15 ms on a Dimensity 8100.
            if (animate && Application.isPlaying)
            {
                _rowsPending = !RefreshRows(true, bindingBudget: ROWS_PER_FRAME);
                _listFrame = Time.frameCount;
            }
            else
            {
                _rowsPending = false;
                RefreshRows(true);
            }
            AnimateList(animate);
        }

        /// <summary>Binds the next rows of a list <see cref="BindList"/> began; call once a frame.</summary>
        internal void ContinueBinding()
        {
            // Not in the frame that began the list: the page's Update can run after the tap that did.
            if (!_rowsPending || Time.frameCount == _listFrame) return;
            using (FrameSpans.Measure("achievement.moreRows")) _rowsPending = !RefreshRows(true, bindingBudget: ROWS_PER_FRAME);
            // A row bound now joins the fade where the list is.
            ApplyList(_listTime);
        }

        private void BeginList()
        {
            ReleasePending();
            _tabs.Apply((int)_screen.Filter);
            SetItems(_screen.Filtered());
            BindFilterCount(_items);
            _sortMotion.TryCancel();
            _steps.Clear();
            foreach (AchievementRow row in _rows)
            {
                if (!row.Root.gameObject.activeSelf) continue;
                row.Stop();
                row.Root.gameObject.SetActive(false);
            }
            _listContent.anchoredPosition = Vector2.zero;
            _listScroll.StopMovement();
            bool empty = _screen.LoadError != null || _items.Count == 0;
            _listEmpty.gameObject.SetActive(empty);
            _listEmpty.text = _screen.LoadError ?? (_screen.Items.Count == 0 ? L.T("暂时没有可以挑战的成就") : L.T("这个分类里还没有成就"));
        }

        private void SetItems(IReadOnlyList<AchievementSeries> items)
        {
            _items = items;
            _indices.Clear();
            for (int i = 0; i < items.Count; i++) _indices.Add(items[i].Steps[0].Id, i);
            _listContent.sizeDelta = new Vector2(0f, _layout.ContentHeight(items.Count));
        }

        private void OnScroll(Vector2 position)
        {
            if (!_bindingRows) RefreshRows(false);
        }

        private bool RefreshRows(bool force, bool keepDeparting = false, int bindingBudget = int.MaxValue)
        {
            _layout.VisibleRange(_listContent.anchoredPosition.y, _listScroll.viewport.rect.height,
                _items.Count, 1, out int first, out int end);
            if (!force && first == _first && end == _end) return true;
            bool stepped = bindingBudget != int.MaxValue;
            _first = first;
            _end = end;
            _sortMotion.TryCancel();
            foreach (AchievementRow row in _rows)
            {
                if (!row.Root.gameObject.activeSelf) continue;
                string key = row.Series.Steps[0].Id;
                int index = _indices[key];
                row.SetTop(index * ROW_STEP);
                if (row.IsUnlocking || keepDeparting || (index >= first && index < end)) continue;
                _steps[key] = row.Step;
                row.Stop();
                row.Root.gameObject.SetActive(false);
            }
            for (int i = first; i < end; i++)
            {
                AchievementSeries series = _items[i];
                if (VisibleRow(series.Steps[0].Id) != null) continue;
                if (bindingBudget-- == 0) return false;
                AchievementRow row = _rows.Find(candidate => !candidate.Root.gameObject.activeSelf);
                if (row == null && stepped)
                {
                    // Built a step at a time: each piece of a new row is a step, and filling it in the next.
                    _buildingRow ??= new AchievementRow(_listContent, _rows.Count, _listScroll, Unlock, _screen.ShowReward, stepwise: true);
                    bool building;
                    using (FrameSpans.Measure("achievement.newRow")) building = _buildingRow.Steps.MoveNext();
                    if (building) return false;
                    _rows.Add(_buildingRow);
                    _buildingRow.Root.gameObject.SetActive(false);
                    _buildingRow = null;
                    return false;
                }

                if (row == null)
                {
                    using (FrameSpans.Measure("achievement.newRow"))
                    {
                        row = new AchievementRow(_listContent, _rows.Count, _listScroll, Unlock, _screen.ShowReward);
                    }

                    _rows.Add(row);
                }
                using (FrameSpans.Measure("achievement.bindRow"))
                {
                    row.SetTop(i * ROW_STEP);
                    row.Bind(series, _steps.TryGetValue(series.Steps[0].Id, out int step) ? step : series.CurrentStep);
                    row.Apply(1f);
                    row.Root.gameObject.SetActive(true);
                }
            }
            return true;
        }

        private void AnimateList(bool animate)
        {
            _listMotion.TryCancel();
            float length = LIST_FADE + (_end - _first) * LIST_STAGGER;
            if (!animate)
            {
                ApplyList(length);
                return;
            }

            ApplyList(0f);
            _listMotion = LMotion.Create(0f, length, length)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(this, static (time, view) => view.ApplyList(time));
        }

        /// <summary>What can be unlocked breathes while the page is up.</summary>
        private void StartPulse()
        {
            _pulse.TryCancel();
            _pulse = LMotion.Create(0f, Mathf.PI * 2f, PULSE_PERIOD)
                .WithLoops(-1)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(this, static (phase, view) => view.ApplyPulse(0.5f - 0.5f * Mathf.Cos(phase)));
        }

        /// <summary>The row that shows the achievement with the level <paramref name="id"/>; null when the filter hides it.</summary>
        internal AchievementRow FindRow(string id)
        {
            foreach (AchievementSeries item in _items)
            {
                if (item.IndexOf(id) < 0) continue;
                string key = item.Steps[0].Id;
                AchievementRow row = VisibleRow(key);
                if (row != null) return row;
                float offset = _layout.OffsetToReveal(_indices[key], _listContent.anchoredPosition.y,
                    _listScroll.viewport.rect.height, _items.Count);
                _listScroll.StopMovement();
                _listContent.anchoredPosition = new Vector2(0f, offset);
                RefreshRows(true);
                return VisibleRow(key);
            }

            return null;
        }

        private AchievementRow VisibleRow(string key)
        {
            foreach (AchievementRow row in _rows)
                if (row.Root.gameObject.activeSelf && row.Series.Steps[0].Id == key) return row;
            return null;
        }

        internal void PlayEnter()
        {
            _enter.TryCancel();
            ApplyEnter(0f);
            _enter = LMotion.Create(0f, ENTER, ENTER)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnCancel(() => ApplyEnter(ENTER))
                .Bind(this, static (time, view) => view.ApplyEnter(time));
            AnimateList(true);
            StartPulse();
        }

        /// <summary>Shows the page where its opening ends.</summary>
        internal void SkipEnter()
        {
            _enter.TryCancel();
            _enter = default;
            ApplyEnter(ENTER);
            StartPulse();
        }

        /// <summary>Drops every motion as the page goes away; it is bound again when it comes back.</summary>
        internal void Stop()
        {
            _enter.TryCancel();
            _listMotion.TryCancel();
            _countMotion.TryCancel();
            _sortMotion.TryCancel();
            _pulse.TryCancel();
            // The page is going: it reads the goals afresh when it comes back.
            _unreleased.Clear();
            foreach (AchievementRow row in _rows) row.Stop();
        }

        public void Dispose()
        {
            if (_listScroll != null) _listScroll.onValueChanged.RemoveListener(OnScroll);
            Stop();
        }

        // ---------------------------------------------------------------- unlocking

        private void Unlock(AchievementRow row)
        {
            AchievementProgress goal = row.Series.Steps[row.Series.UnlockedCount];
            AchievementSeries after = _screen.Unlock(goal.Id);
            if (after == null) return;
            UiSound.Play(UiCue.Press);
            _unreleased.Add(goal);
            row.Unlock(after, () => Released(goal), Settled);
        }

        /// <summary>
        /// Unlocks whose burst a rebind of the list cut short (a tab switch inside the burst's delay):
        /// the summary, the latest and the reward toast still follow them (R-E-g3).
        /// </summary>
        private void ReleasePending()
        {
            while (_unreleased.Count > 0) Released(_unreleased[0]);
        }

        /// <summary>The medal bursts: the sound, the count going up, and the goal among the latest.</summary>
        private void Released(AchievementProgress goal)
        {
            if (!_unreleased.Remove(goal)) return;
            UiSound.Play(UiCue.Achievement);
            BindSummary();
            BindFilterCount(_screen.Filtered());
            _countMotion.TryCancel();
            _countMotion = LMotion.Create(_shownUnlocked, _unlocked, COUNT_UP)
                .WithEase(Ease.OutCubic)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(this, static (count, view) => view.ApplySummary(count));
            _screen.Announce(goal);
        }

        /// <summary>A row rests after its unlock; once all do, they move to where the new order has them.</summary>
        private void Settled()
        {
            foreach (AchievementRow row in _rows)
            {
                if (row.IsUnlocking) return;
            }

            SetItems(_screen.Filtered());
            var moves = new List<(AchievementRow Row, float From, float To)>();
            foreach (AchievementRow row in _rows)
            {
                if (!row.Root.gameObject.activeSelf) continue;
                float target = _indices[row.Series.Steps[0].Id] * ROW_STEP;
                if (Mathf.Abs(row.Top - target) > 0.5f) moves.Add((row, row.Top, target));
            }
            RefreshRows(true, keepDeparting: moves.Count > 0);
            if (moves.Count == 0) return;
            foreach (var move in moves) move.Row.SetTop(move.From);
            _sortMotion = LMotion.Create(0f, 1f, SORT)
                .WithEase(Ease.InOutCubic)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() =>
                {
                    _sortMotion = default;
                    RefreshRows(true);
                })
                .Bind(progress =>
                {
                    foreach (var move in moves) move.Row.SetTop(Mathf.LerpUnclamped(move.From, move.To, progress));
                });
        }

        private void ApplyPulse(float wave)
        {
            foreach (AchievementRow row in _rows)
                if (row.Root.gameObject.activeSelf) row.Pulse(wave);
        }

        private void ApplyEnter(float time)
        {
            Rise(_leftCard, _leftGroup, HomeMotion.Span(time, 0.02f, 0.45f, Ease.OutCubic));
            Rise(_rightCard, _rightGroup, HomeMotion.Span(time, 0.1f, 0.45f, Ease.OutCubic));
            ApplySummary(_unlocked * HomeMotion.Span(time, 0.18f, 0.7f, Ease.OutCubic));
        }

        /// <summary>The ring and its count with <paramref name="unlocked"/> levels, a fraction while it counts up.</summary>
        private void ApplySummary(float unlocked)
        {
            _shownUnlocked = unlocked;
            float fraction = _total > 0 ? unlocked / _total : 0f;
            _ringArc.fillAmount = fraction;
            _ringArc.enabled = fraction > 0f;
            Color glow = _ringGlow.color;
            glow.a = Mathf.Clamp01(unlocked) * (0.2f + 0.25f * fraction);
            _ringGlow.color = glow;
            int shown = Mathf.RoundToInt(unlocked);
            if (shown == _shownCount) return;
            _shownCount = shown;
            _count.text = _screen.LoadError != null ? "—" : shown.ToString(CultureInfo.InvariantCulture);
            // "2" and "/ 5" sit side by side, centered together a little above the middle.
            float countWidth = Mathf.Ceil(_count.GetPreferredValues(_count.text).x);
            float totalWidth = Mathf.Ceil(_countTotal.GetPreferredValues(_countTotal.text).x);
            float leftEdge = -(countWidth + 10f + totalWidth) * 0.5f;
            Vector2 center = new Vector2(0.5f, 0.5f);
            LibraryWidgets.Place(_count.rectTransform, center, new Vector2(0f, 0f), new Vector2(leftEdge, -22f), new Vector2(countWidth + 4f, 110f));
            LibraryWidgets.Place(_countTotal.rectTransform, center, new Vector2(0f, 0f), new Vector2(leftEdge + countWidth + 10f, -12f),
                new Vector2(totalWidth + 4f, 60f));
        }

        private void ApplyList(float time)
        {
            _listTime = time;
            foreach (AchievementRow row in _rows)
            {
                if (!row.Root.gameObject.activeSelf) continue;
                int index = _indices[row.Series.Steps[0].Id];
                row.Apply(HomeMotion.Span(time, (index - _first) * LIST_STAGGER, LIST_FADE, Ease.OutCubic));
            }
        }

        private static void Rise(RectTransform rect, CanvasGroup group, float progress)
        {
            group.alpha = progress;
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, -36f * (1f - progress));
        }

        private void BindTabs()
        {
            var counts = new int[AchievementCopy.CategoryNames.Length];
            foreach (AchievementSeries series in _screen.Series)
            {
                counts[0]++;
                int category = (int)AchievementCopy.For(series.Steps[0]).Category;
                if (category > 0 && category < counts.Length) counts[category]++;
            }

            for (int i = 0; i < counts.Length; i++)
            {
                _tabs.SetLabel(i, AchievementCopy.CategoryNames[i] + "  " + counts[i]);
            }
        }

        /// <summary>Counts the unlocked levels and lists the latest; the ring itself follows in <see cref="ApplySummary"/>.</summary>
        private void BindSummary()
        {
            IReadOnlyList<AchievementProgress> items = _screen.Items;
            _total = items.Count;
            _unlocked = 0;
            foreach (AchievementProgress item in items)
            {
                if (AchievementCopy.IsUnlocked(item)) _unlocked++;
            }

            _countTotal.text = "/ " + _total.ToString(CultureInfo.InvariantCulture);
            _shownCount = -1;
            BindStats(items);
            BindRecent();
        }

        private void BindFilterCount(IReadOnlyList<AchievementSeries> items)
        {
            int total = 0;
            int unlocked = 0;
            foreach (AchievementSeries item in items)
            {
                foreach (AchievementProgress step in item.Steps)
                {
                    total++;
                    if (AchievementCopy.IsUnlocked(step)) unlocked++;
                }
            }

            _filterCount.text = _screen.LoadError != null || items.Count == 0 ? string.Empty : L.T("已解锁 {0} / {1}", unlocked, total);
        }

        /// <summary>The running totals: hits, and every play on record.</summary>
        private void BindStats(IReadOnlyList<AchievementProgress> items)
        {
            AchievementProgress hits = null;
            foreach (AchievementProgress item in items)
            {
                if (item.Metric == AchievementMetric.ManualHits && hits == null) hits = item;
            }

            _stats[0].Bind(hits != null ? AchievementCopy.Number(hits.Current) : "—", L.T("累计击打"), AchievementCopy.HitsTint);
            _stats[1].Bind(_screen.PlayCount.HasValue ? AchievementCopy.Number(_screen.PlayCount.Value) : "—", L.T("游戏次数"),
                AchievementCopy.FullComboTint);
        }

        /// <summary>The unlocked goals, latest first.</summary>
        private void BindRecent()
        {
            _recent = _screen.Recent;
            _recentList.SetItemCount(_recent.Count, keepScrollPosition: true);
            _recentEmpty.gameObject.SetActive(_recent.Count == 0);
            _recentEmpty.text = _screen.LoadError ?? L.T("还没有解锁的成就。\n打一局或挑战一个段位，进度就会累计起来");
        }

        /// <summary>The page's own card: a raised surface with the home cards' light from above.</summary>
        private static RectTransform Card(RectTransform parent, string name)
        {
            RectTransform root = LibraryUi.CreateRect(name, parent);
            LibraryUi.Stretch(root);
            LibraryWidgets.Shadow(root, CARD_RADIUS, LibraryTheme.CoverShadow.BLUR, LibraryTheme.CoverShadow.DROP, LibraryTheme.CoverShadow.OPACITY);
            Image surface = LibraryWidgets.Panel("Surface", root, CARD_RADIUS, HomeTheme.Colors.Card);
            LibraryUi.Stretch(surface.rectTransform);
            surface.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            Image highlight = LibraryWidgets.Shape("Highlight", surface.transform, HomeShapes.FadeUp(), HomeTheme.Colors.CardHighlight);
            highlight.type = Image.Type.Simple;
            LibraryWidgets.TopStrip(highlight.rectTransform, 0f, 0f, 0f, 140f);
            RectTransform content = LibraryUi.CreateRect("Content", surface.transform);
            LibraryUi.Stretch(content);
            // The skin's line width and corner, like every other card's (X-E8); over the surface, which masks.
            LibraryWidgets.Outline(surface, CARD_RADIUS, root);
            return content;
        }

        /// <summary>A running total under the ring: a big number with what it counts.</summary>
        private sealed class Stat
        {
            private readonly TextMeshProUGUI _value;
            private readonly TextMeshProUGUI _caption;
            private readonly Image _accent;

            internal Stat(RectTransform parent, int index)
            {
                Image tile = LibraryWidgets.Panel("Stat" + index, parent, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
                Root = tile.rectTransform;
                _accent = LibraryWidgets.Panel("Accent", Root, 3f, Color.white);
                LibraryWidgets.Place(_accent.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(5f, STAT_HEIGHT - 40f));
                _value = LibraryWidgets.Label("StatValue" + index, Root, "0", 44f, LibraryTheme.Colors.TextPrimary);
                LibraryUi.UseCondensedFont(_value);
                _value.overflowMode = TextOverflowModes.Overflow;
                _value.alignment = TextAlignmentOptions.BottomLeft;
                LibraryWidgets.TopStrip(_value.rectTransform, 34f, 12f, 4f, 54f);
                _caption = LibraryWidgets.Label("StatCaption" + index, Root, string.Empty, 16f, LibraryTheme.Colors.TextMuted);
                LibraryWidgets.BottomStrip(_caption.rectTransform, 36f, 12f, 12f, 24f);
            }

            internal RectTransform Root { get; }

            internal void Bind(string value, string caption, Color32 tint)
            {
                _value.text = value;
                _caption.text = caption;
                _accent.color = tint;
            }
        }

        /// <summary>One unlocked goal in the summary: a small medal, its name and when.</summary>
        private sealed class RecentRow
        {
            private readonly AchievementMedal _medal;
            private readonly TextMeshProUGUI _title;
            private readonly TextMeshProUGUI _goal;
            private readonly TextMeshProUGUI _when;

            internal RecentRow(RectTransform content, int index)
            {
                Root = LibraryUi.CreateRect("Recent" + index, content);
                Root.anchorMin = new Vector2(0f, 1f);
                Root.anchorMax = new Vector2(1f, 1f);
                Root.pivot = new Vector2(0.5f, 1f);
                Root.sizeDelta = new Vector2(0f, RECENT_HEIGHT);
                Image background = LibraryWidgets.Panel("Background", Root, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
                LibraryUi.Stretch(background.rectTransform);
                _medal = new AchievementMedal(Root, "Medal", 60f, withRing: false);
                LibraryWidgets.Place(_medal.Root, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(18f + 30f, 0f), new Vector2(60f, 60f));
                _title = LibraryWidgets.Label("Title", Root, string.Empty, 21f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
                LibraryWidgets.TopStrip(_title.rectTransform, 96f, 150f, 14f, 30f);
                _goal = LibraryWidgets.Label("Goal", Root, string.Empty, 16f, LibraryTheme.Colors.TextMuted);
                LibraryWidgets.TopStrip(_goal.rectTransform, 96f, 18f, 46f, 24f);
                _when = LibraryWidgets.Label("When", Root, string.Empty, 16f, LibraryTheme.Colors.TextSecondary, FontStyles.Normal,
                    TextAlignmentOptions.Right);
                LibraryWidgets.Place(_when.rectTransform, Vector2.one, Vector2.one, new Vector2(-18f, -16f), new Vector2(150f, 26f));
            }

            internal RectTransform Root { get; }

            internal void Bind(AchievementProgress progress)
            {
                AchievementLook look = AchievementCopy.For(progress);
                _medal.Bind(look, AchievementState.Unlocked, 1f);
                _title.text = look.Title;
                _goal.text = look.Goal;
                _when.text = HomeScreen.DescribeWhen(progress.UnlockedAtUtc.Value);
            }
        }
    }
}
