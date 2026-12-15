using System;
using System.Collections.Generic;
using System.Globalization;
using LitMotion;
using OpenSekai.App.Library;
using OpenSekai.Shared.Scoring;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 打歌足迹: the last half year of play as a calendar of tinted squares, four streak figures beside it.
    /// Tapping a square names its day; the square of today wears a ring until another is picked.
    /// </summary>
    internal sealed class AtlasFootprintView : IDisposable
    {
        private const float LEFT = 94f;
        private const float TOP = 312f;
        private const float CELL = 28f;
        private const float PITCH = 34f;
        private const float STATS_LEFT = 1020f;
        private const float TILE_WIDTH = 322f;
        private const float TILE_HEIGHT = 124f;
        private const float TILE_GAP = 20f;
        private const float REVEAL = 0.62f;
        private const float SPREAD = 0.55f;
        private static readonly float[] _levelMix = { 0f, 0.34f, 0.58f, 0.8f, 1f };
        private static readonly string[] _weekdays = { L.Mark("周一"), L.Mark("周二"), L.Mark("周三"), L.Mark("周四"), L.Mark("周五"), L.Mark("周六"), L.Mark("周日") };

        private readonly RectTransform _root;
        private readonly Image[] _cells = new Image[PlayCalendar.DAYS];
        private readonly TextMeshProUGUI[] _months = new TextMeshProUGUI[PlayCalendar.WEEKS];
        private readonly Image[] _legend = new Image[PlayCalendar.LEVELS];
        private readonly TextMeshProUGUI[] _figures = new TextMeshProUGUI[4];
        private readonly Image _dailyMark;
        private readonly RectTransform _ring;
        private readonly TextMeshProUGUI _day;
        private PlayCalendar _calendar;
        private MotionHandle _reveal;

        internal AtlasFootprintView(RectTransform parent)
        {
            _root = LibraryUi.CreateRect("Footprints", parent);
            LibraryUi.Stretch(_root);
            for (int row = 0; row < 7; row += 2)
            {
                var label = LibraryWidgets.Label("Weekday" + row, _root, _weekdays[row], 17f, LibraryTheme.Colors.TextMuted);
                PlaceTopLeft(label.rectTransform, 36f, TOP + row * PITCH - 2f, 54f, CELL + 4f);
            }
            for (int week = 0; week < _months.Length; week++)
            {
                _months[week] = LibraryWidgets.Label("Month" + week, _root, string.Empty, 17f, LibraryTheme.Colors.TextMuted);
                PlaceTopLeft(_months[week].rectTransform, LEFT + week * PITCH, TOP - 30f, 72f, 24f);
            }
            for (int i = 0; i < _cells.Length; i++)
            {
                int index = i;
                Image cell = LibraryWidgets.Panel("Day" + i, _root, LibraryTheme.Radius.Frame(7f), LibraryTheme.Colors.Control);
                cell.raycastTarget = true;
                PlaceTopLeft(cell.rectTransform, LEFT + i / 7 * PITCH, TOP + i % 7 * PITCH, CELL, CELL);
                var button = cell.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(() => Select(index));
                _cells[i] = cell;
            }
            _dailyMark = LibraryWidgets.Panel("DailyChartComplete", _root, LibraryTheme.Radius.Frame(3f),
                LibraryTheme.Colors.TextPrimary);
            _dailyMark.raycastTarget = false;
            _ring = LibraryWidgets.Shape("Ring", _root, LibraryShapes.Ring(LibraryTheme.Radius.Frame(10f), 2.5f),
                LibraryTheme.Colors.TextPrimary).rectTransform;

            float legendRight = LEFT + PlayCalendar.WEEKS * PITCH - (PITCH - CELL);
            _day = LibraryWidgets.Label("Day", _root, string.Empty, 20f, LibraryTheme.Colors.TextSecondary);
            PlaceTopLeft(_day.rectTransform, LEFT, TOP + 7 * PITCH + 8f, 520f, 30f);
            var more = LibraryWidgets.Label("More", _root, L.T("多"), 17f, LibraryTheme.Colors.TextMuted);
            PlaceTopLeft(more.rectTransform, legendRight - 20f, TOP + 7 * PITCH + 10f, 44f, 26f);
            for (int level = 0; level < _legend.Length; level++)
            {
                _legend[level] = LibraryWidgets.Panel("Legend" + level, _root, LibraryTheme.Radius.Frame(4f), LibraryTheme.Colors.Control);
                PlaceTopLeft(_legend[level].rectTransform, legendRight - 28f - (_legend.Length - level) * 22f,
                    TOP + 7 * PITCH + 13f, 18f, 18f);
            }
            var less = LibraryWidgets.Label("Less", _root, L.T("少"), 17f, LibraryTheme.Colors.TextMuted, FontStyles.Normal,
                TextAlignmentOptions.Right);
            PlaceTopLeft(less.rectTransform, legendRight - 28f - _legend.Length * 22f - 48f, TOP + 7 * PITCH + 10f, 42f, 26f);

            string[] captions = { L.T("当前连续"), L.T("最长连续"), L.T("活跃天数"), L.T("近 {0} 周局数", PlayCalendar.WEEKS) };
            for (int i = 0; i < _figures.Length; i++)
            {
                Image tile = LibraryWidgets.Panel("Figure" + i, _root, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Surface);
                PlaceTopLeft(tile.rectTransform, STATS_LEFT + i % 2 * (TILE_WIDTH + TILE_GAP),
                    TOP - 30f + i / 2 * (TILE_HEIGHT + TILE_GAP), TILE_WIDTH, TILE_HEIGHT);
                LibraryWidgets.Outline(tile, LibraryTheme.Radius.ROW);
                var caption = LibraryWidgets.Label("Caption", tile.transform, captions[i], 19f, LibraryTheme.Colors.TextSecondary);
                LibraryWidgets.TopStrip(caption.rectTransform, 22f, 22f, 16f, 28f);
                _figures[i] = LibraryWidgets.Label("Value", tile.transform, string.Empty, 46f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
                LibraryWidgets.TopStrip(_figures[i].rectTransform, 22f, 22f, 48f, 62f);
            }

            var revisit = LibraryWidgets.Label("Revisit", _root, L.T("久违重温"), 24f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            PlaceTopLeft(revisit.rectTransform, 36f, TOP + 7 * PITCH + 56f, 400f, 34f);
            _root.gameObject.SetActive(false);
        }

        /// <summary>Top of the first 久违重温 row, for the panel that owns the rows.</summary>
        internal static float RevisitTop => TOP + 7 * PITCH + 98f;

        internal PlayCalendar Calendar => _calendar;

        internal void Show(PlayCalendar calendar, bool dailyCompleted)
        {
            bool fresh = !ReferenceEquals(calendar, _calendar);
            _calendar = calendar;
            _root.gameObject.SetActive(true);
            Color accent = LibraryTheme.Colors.DefaultAccent;
            for (int level = 0; level < _legend.Length; level++) _legend[level].color = Tint(level, accent);

            int lastMonth = -1;
            for (int week = 0; week < _months.Length; week++)
            {
                DateTime day = calendar.DayAt(week * 7 + 6);
                bool label = day.Month != lastMonth && (week > 0 || day.Day <= 7);
                _months[week].text = label ? day.ToString(L.T("M月"), CultureInfo.InvariantCulture) : string.Empty;
                lastMonth = day.Month;
            }

            _figures[0].text = Figure(calendar.CurrentStreak, L.T("天"));
            _figures[1].text = Figure(calendar.LongestStreak, L.T("天"));
            _figures[2].text = Figure(calendar.ActiveDays, L.T("天"));
            _figures[3].text = Figure(calendar.Plays, L.T("局"));
            _figures[0].color = calendar.CurrentStreak > 0 ? accent : (Color)LibraryTheme.Colors.TextPrimary;
            _dailyMark.transform.SetParent(_cells[calendar.TodayIndex].transform, false);
            LibraryWidgets.Place(_dailyMark.rectTransform, Vector2.one, Vector2.one, new Vector2(-3f, -3f), new Vector2(8f, 8f));
            _dailyMark.gameObject.SetActive(dailyCompleted);
            Select(calendar.TodayIndex);

            _reveal.TryCancel();
            if (!fresh)
            {
                Paint(1f);
                return;
            }
            Paint(0f);
            _reveal = LMotion.Create(0f, 1f, REVEAL).WithScheduler(HomeMotion.Scheduler).Bind(Paint);
        }

        internal void Hide()
        {
            _reveal.TryCancel();
            _root.gameObject.SetActive(false);
        }

        public void Dispose() => _reveal.TryCancel();

        /// <summary>The columns come in from the left, each square easing from a faint dot to its tint.</summary>
        private void Paint(float progress)
        {
            if (_calendar == null) return;
            Color accent = LibraryTheme.Colors.DefaultAccent;
            for (int i = 0; i < _cells.Length; i++)
            {
                int level = _calendar.LevelAt(i);
                float shown = HomeMotion.Span(progress, SPREAD * (i / 7) / PlayCalendar.WEEKS, 1f - SPREAD, Ease.OutCubic);
                Color color = level < 0 ? (Color)LibraryTheme.Colors.Overlay(10) : Tint(level, accent);
                color.a *= shown;
                _cells[i].color = color;
                _cells[i].rectTransform.localScale = Vector3.one * (0.55f + 0.45f * shown);
            }
        }

        private void Select(int index)
        {
            if (_calendar == null) return;
            RectTransform cell = _cells[index].rectTransform;
            LibraryWidgets.Place(_ring, cell.anchorMin, new Vector2(0.5f, 0.5f),
                cell.anchoredPosition + new Vector2(CELL * 0.5f, -CELL * 0.5f), Vector2.one * (CELL + 8f));
            _ring.SetAsLastSibling();
            int count = _calendar.CountAt(index);
            DateTime day = _calendar.DayAt(index);
            string date = day.ToString(L.T("M月d日"), CultureInfo.InvariantCulture) + " " + L.T(_weekdays[PlayCalendar.Weekday(day)]);
            if (index == _calendar.TodayIndex) date = L.T("今天 · {0}", date);
            string plays = L.N("{0} 局", "{0} 局", count);
            _day.text = count < 0 ? L.T("{0} · 尚未到来", date) :
                count == 0 ? L.T("{0} · 没有打歌", date) : L.T("{0} · {1}", date, plays);
            if (index == _calendar.TodayIndex && _dailyMark.gameObject.activeSelf)
                _day.text = L.T("{0} · 每日一谱已完成", _day.text);
        }

        private static Color Tint(int level, Color accent) => level <= 0
            ? LibraryTheme.Colors.Control
            : Color.Lerp(LibraryTheme.Colors.Control, accent, _levelMix[level]);

        private static string Figure(int value, string unit) => $"{value:N0}<size=24> {unit}</size>";

        private static void PlaceTopLeft(RectTransform rect, float left, float top, float width, float height) =>
            LibraryWidgets.Place(rect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(left, -top), new Vector2(width, height));

        /// <summary>The game day of every saved play: its recorded day, or for an old record the day its time falls on.</summary>
        internal static IEnumerable<(string ScoreKey, DateTime Day, int Score)> ReadPlays(HistoryPage history)
        {
            foreach (CustomMusicScorePlayHistoryRecord record in history.Records)
            {
                if (DateTime.TryParseExact(record.GameDay, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out DateTime day)
                    || TryPlayedDay(record.PlayedAtUtc, out day))
                    yield return (record.ScoreKey, day, record.TotalScore);
            }
        }

        internal static DateTime GameToday => DateTime.Now.AddHours(-4).Date;

        private static bool TryPlayedDay(string utc, out DateTime day)
        {
            bool parsed = DateTimeOffset.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time);
            day = parsed ? time.ToLocalTime().DateTime.AddHours(-4).Date : default;
            return parsed;
        }
    }
}
