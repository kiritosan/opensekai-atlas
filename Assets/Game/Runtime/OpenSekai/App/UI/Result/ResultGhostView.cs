using System;
using System.Globalization;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal sealed class ResultGhostView
    {
        private const int ROWS = 4;
        private const float PADDING = 28f;
        private const float ROW_HEIGHT = 88f;
        private const float ROW_GAP = 12f;
        private readonly RectTransform[] _rows = new RectTransform[ROWS];
        private readonly TextMeshProUGUI[] _ranges = new TextMeshProUGUI[ROWS];
        private readonly TextMeshProUGUI[] _gains = new TextMeshProUGUI[ROWS];
        private readonly TextMeshProUGUI[] _deltas = new TextMeshProUGUI[ROWS];
        private readonly Button[] _practiceButtons = new Button[ROWS];
        private readonly TextMeshProUGUI _summary;
        private readonly TextMeshProUGUI _pageLabel;
        private readonly Button _previous;
        private readonly Button _next;

        private PlayResult _result;
        private GhostSection[] _sections;
        private int _page;

        internal ResultGhostView(RectTransform root, Action<PracticePlan> practice)
        {
            Image card = LibraryWidgets.Panel("ReportCard", root, LibraryTheme.Radius.PANEL, LibraryTheme.Colors.Surface);
            LibraryUi.Stretch(card.rectTransform);
            LibraryWidgets.Outline(card, LibraryTheme.Radius.PANEL);
            var heading = LibraryWidgets.Label("Heading", card.transform, L.T("每 8 秒得分对比"), 26f,
                LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.TopStrip(heading.rectTransform, PADDING, PADDING, 22f, 36f);
            _summary = LibraryWidgets.Label("GhostReportSummary", card.transform, string.Empty, 20f, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.TopStrip(_summary.rectTransform, PADDING, PADDING, 60f, 30f);

            for (int row = 0; row < ROWS; row++)
            {
                int slot = row;
                Image panel = LibraryWidgets.Panel("GhostSection" + row, card.transform, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
                _rows[row] = panel.rectTransform;
                LibraryWidgets.TopStrip(panel.rectTransform, PADDING, PADDING, 106f + row * (ROW_HEIGHT + ROW_GAP), ROW_HEIGHT);
                _ranges[row] = LibraryWidgets.Label("Range", panel.transform, string.Empty, 23f,
                    LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
                LibraryWidgets.TopStrip(_ranges[row].rectTransform, 20f, 330f, 10f, 32f);
                _gains[row] = LibraryWidgets.Label("Gains", panel.transform, string.Empty, 19f, LibraryTheme.Colors.TextSecondary);
                LibraryWidgets.TopStrip(_gains[row].rectTransform, 20f, 330f, 47f, 26f);
                _deltas[row] = LibraryWidgets.Label("Delta", panel.transform, string.Empty, 27f, LibraryTheme.Colors.TextPrimary,
                    FontStyles.Bold, TextAlignmentOptions.Right);
                LibraryWidgets.Place(_deltas[row].rectTransform, new Vector2(1f, .5f), new Vector2(1f, .5f),
                    new Vector2(-165f, 0f), new Vector2(150f, 50f));
                Button button = LibraryWidgets.PillButton("PracticeGhostSection", panel.transform, L.T("练这段"),
                    () =>
                    {
                        int index = _page * ROWS + slot;
                        practice(LibraryModes.GhostPractice(_result, _sections[index], index));
                    }, 138f, 54f, LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary, 22f,
                    FontStyles.Bold, UiCue.Forward);
                LibraryWidgets.Place((RectTransform)button.transform, new Vector2(1f, .5f), new Vector2(1f, .5f),
                    new Vector2(-12f, 0f), new Vector2(138f, 54f));
                _practiceButtons[row] = button;
            }

            const float NAV_Y = 510f;
            _previous = LibraryWidgets.PillButton("GhostPrevious", card.transform, L.T("上一页"), () => ShowPage(_page - 1),
                126f, 46f, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 20f, FontStyles.Bold, UiCue.Select);
            _next = LibraryWidgets.PillButton("GhostNext", card.transform, L.T("下一页"), () => ShowPage(_page + 1),
                126f, 46f, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 20f, FontStyles.Bold, UiCue.Select);
            LibraryWidgets.Place((RectTransform)_previous.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(PADDING, -NAV_Y), new Vector2(126f, 46f));
            LibraryWidgets.Place((RectTransform)_next.transform, Vector2.one, Vector2.one,
                new Vector2(-PADDING, -NAV_Y), new Vector2(126f, 46f));
            _pageLabel = LibraryWidgets.Label("GhostReportPage", card.transform, string.Empty, 20f, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Center);
            LibraryWidgets.TopStrip(_pageLabel.rectTransform, 165f, 165f, NAV_Y, 46f);
        }

        internal void Bind(PlayResult result)
        {
            _result = result;
            _sections = result.GhostReplay.CompareSections(result.GhostOpponent);
            int mostLost = 0;
            for (int i = 1; i < _sections.Length; i++)
                if (_sections[i].Delta < _sections[mostLost].Delta) mostLost = i;
            GhostSection hardest = _sections[mostLost];

            var review = result.LastMistakePractice;
            int initial = review?.GhostSectionIndex ?? mostLost;
            if (review?.GhostSectionIndex is int index && review.Practice is MistakeStats stats)
            {
                _summary.text = stats.Judgments == 0
                    ? L.T("{0}  ·  1.0× 练习  ·  此段无判定", Range(_sections[index]))
                    : L.T("{0}  ·  1.0× 练习  ·  MISS {1}  ·  准确率 {2}", Range(_sections[index]), stats.Misses,
                        stats.Accuracy.ToString("P1", CultureInfo.InvariantCulture));
            }
            else
            {
                _summary.text = hardest.Delta < 0
                    ? L.T("失分最多  {0}  ·  {1}", Range(hardest), Signed(hardest.Delta))
                    : L.T("分差按区间内的新增得分计算");
            }
            ShowPage(initial / ROWS);
        }

        internal void ShowPracticeError(string message) => _summary.text = message;

        private void ShowPage(int page)
        {
            int pages = (_sections.Length + ROWS - 1) / ROWS;
            _page = Math.Clamp(page, 0, pages - 1);
            _pageLabel.text = $"{_page + 1} / {pages}";
            _previous.gameObject.SetActive(pages > 1);
            _next.gameObject.SetActive(pages > 1);
            _pageLabel.gameObject.SetActive(pages > 1);
            _previous.interactable = _page > 0;
            _next.interactable = _page + 1 < pages;

            for (int i = 0; i < ROWS; i++)
            {
                int index = _page * ROWS + i;
                bool shown = index < _sections.Length;
                _rows[i].gameObject.SetActive(shown);
                if (!shown) continue;

                GhostSection section = _sections[index];
                string swing = (section.TookLead, section.LostLead) switch
                {
                    (true, true) => L.T("  ·  领先易手"),
                    (true, false) => L.T("  ·  反超"),
                    (false, true) => L.T("  ·  被反超"),
                    _ => string.Empty
                };
                _ranges[i].text = Range(section) + swing;
                _gains[i].text = L.T("你 +{0}    幽灵 +{1}", section.Gained.ToString("N0", CultureInfo.InvariantCulture), section.OpponentGained.ToString("N0", CultureInfo.InvariantCulture));
                _deltas[i].text = Signed(section.Delta);
                _deltas[i].color = section.Delta switch
                {
                    > 0 => LibraryTheme.Colors.TimingEarly,
                    < 0 => LibraryTheme.Colors.TimingLate,
                    _ => LibraryTheme.Colors.TextMuted
                };
                _practiceButtons[i].gameObject.SetActive(!string.IsNullOrEmpty(_result.PackageDirectory));
            }
        }

        private static string Signed(int delta) => delta.ToString("+#,0;-#,0;0");

        private static string Range(GhostSection section) => Time(section.StartMs) + " – " + Time(section.EndMs);

        private static string Time(long ms)
        {
            var time = TimeSpan.FromMilliseconds(ms);
            return $"{(int)time.TotalMinutes:00}:{time.Seconds:00}" + (time.Milliseconds == 0 ? string.Empty : ".5");
        }
    }
}
