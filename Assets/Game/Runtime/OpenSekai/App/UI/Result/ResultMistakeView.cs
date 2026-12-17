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
    internal sealed class ResultMistakeView
    {
        private const float PADDING = 28f;
        private const float ROW_HEIGHT = 74f;
        private const float ROW_GAP = 12f;

        private readonly Image[] _heat = new Image[MistakeTimeline.HEAT_CELLS];
        private readonly Button[] _buttons = new Button[MistakeTimeline.MAX_SECTIONS];
        private readonly TextMeshProUGUI[] _ranges = new TextMeshProUGUI[MistakeTimeline.MAX_SECTIONS];
        private readonly TextMeshProUGUI[] _stats = new TextMeshProUGUI[MistakeTimeline.MAX_SECTIONS];
        private readonly TextMeshProUGUI _end;
        private readonly TextMeshProUGUI _empty;
        private readonly TextMeshProUGUI _comparison;
        private readonly Button _queue;
        private readonly TextMeshProUGUI _queueLabel;
        private PlayResult _result;
        private MistakeTimeline _timeline;

        internal ResultMistakeView(RectTransform root, Action<PracticePlan> practice, Action<MistakeSection> relatedPractice)
        {
            Image card = LibraryWidgets.Panel("HeatmapCard", root, LibraryTheme.Radius.PANEL, LibraryTheme.Colors.Surface);
            LibraryUi.Stretch(card.rectTransform);
            LibraryWidgets.Outline(card, LibraryTheme.Radius.PANEL);
            var caption = LibraryWidgets.Label("Caption", card.transform, L.T("掉分时间轴"), 26f,
                LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.TopStrip(caption.rectTransform, PADDING, 300f, 22f, 36f);
            _queue = LibraryWidgets.PillButton("PracticeQueue", card.transform, L.T("开始复练"),
                () =>
                {
                    int next = _result.NextMistakeQueueIndex;
                    if (next >= 0) practice(LibraryModes.MistakePractice(_result, _timeline.Sections[next], next));
                }, 220f, 46f, LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary, 22f,
                FontStyles.Bold, UiCue.Forward);
            LibraryWidgets.Place((RectTransform)_queue.transform, Vector2.one, Vector2.one,
                new Vector2(-PADDING, -17f), new Vector2(220f, 46f));
            _queueLabel = _queue.GetComponentInChildren<TextMeshProUGUI>();
            RectTransform cells = LibraryUi.CreateRect("Heat", card.transform);
            LibraryWidgets.TopStrip(cells, PADDING, PADDING, 72f, 32f);
            for (int i = 0; i < _heat.Length; i++)
            {
                Image cell = LibraryUi.CreateImage("Cell" + i, cells, LibraryTheme.Colors.Control);
                cell.raycastTarget = false;
                RectTransform rect = cell.rectTransform;
                rect.anchorMin = new Vector2((float)i / _heat.Length, 0f);
                rect.anchorMax = new Vector2((float)(i + 1) / _heat.Length, 1f);
                rect.offsetMin = new Vector2(1f, 0f);
                rect.offsetMax = new Vector2(-1f, 0f);
                _heat[i] = cell;
            }

            var start = LibraryWidgets.Label("Start", card.transform, "00:00", 18f, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(start.rectTransform, PADDING, PADDING, 111f, 28f);
            _end = LibraryWidgets.Label("End", card.transform, string.Empty, 18f, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Right);
            LibraryWidgets.TopStrip(_end.rectTransform, PADDING, PADDING, 111f, 28f);

            _empty = LibraryWidgets.Label("Empty", card.transform, L.T("这一局没有掉分区间"), 24f, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(_empty.rectTransform, PADDING, PADDING, 156f, 42f);
            float actionSpace = relatedPractice == null ? 176f : 322f;
            for (int i = 0; i < _buttons.Length; i++)
            {
                int index = i;
                Image row = LibraryWidgets.Panel("Section" + i, card.transform, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
                LibraryWidgets.TopStrip(row.rectTransform, PADDING, PADDING, 152f + i * (ROW_HEIGHT + ROW_GAP), ROW_HEIGHT);
                _ranges[i] = LibraryWidgets.Label("Range", row.transform, string.Empty, 24f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
                LibraryWidgets.TopStrip(_ranges[i].rectTransform, 20f, actionSpace, 8f, 31f);
                _stats[i] = LibraryWidgets.Label("Judgments", row.transform, string.Empty, 18f, LibraryTheme.Colors.TextSecondary);
                LibraryWidgets.TopStrip(_stats[i].rectTransform, 20f, actionSpace, 40f, 24f);
                Button button = LibraryWidgets.PillButton("Practice", row.transform, L.T("练难段"),
                    () => practice(LibraryModes.MistakePractice(_result, _timeline.Sections[index])),
                    145f, 54f, LibraryTheme.Colors.ControlActive,
                    LibraryTheme.Colors.TextPrimary, 22f, FontStyles.Bold, UiCue.Forward);
                LibraryWidgets.Place((RectTransform)button.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                    new Vector2(-12f, 0f), new Vector2(145f, 54f));
                _buttons[i] = button;
                if (relatedPractice == null) continue;
                Button related = LibraryWidgets.PillButton("RelatedPractice", row.transform, L.T("找同手法"),
                    () => relatedPractice(_timeline.Sections[index]), 145f, 54f, LibraryTheme.Colors.Surface,
                    LibraryTheme.Colors.TextPrimary, 22f, FontStyles.Bold, UiCue.Forward);
                LibraryWidgets.Place((RectTransform)related.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                    new Vector2(-165f, 0f), new Vector2(145f, 54f));
            }

            _comparison = LibraryWidgets.Label("Comparison", card.transform, string.Empty, 20f, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.TopStrip(_comparison.rectTransform, PADDING, PADDING, 422f, 75f);
        }

        internal void Bind(PlayResult result)
        {
            _result = result;
            _timeline = result.Mistakes;
            int next = result.NextMistakeQueueIndex;
            int count = _timeline.Sections.Count;
            bool queueStarted = result.LastMistakePractice?.QueueIndex != null || next != 0;
            _queue.gameObject.SetActive(count > 1);
            _queue.interactable = next >= 0;
            _queueLabel.text = next < 0 ? L.T("复练完成") : queueStarted
                ? L.T("练第 {0}/{1} 段", next + 1, count) : L.N("复练 {0} 个难段", "复练 {0} 个难段", count);
            int peak = 0;
            foreach (int weight in _timeline.Heat) peak = Math.Max(weight, peak);
            for (int i = 0; i < _heat.Length; i++)
            {
                int weight = _timeline.Heat[i];
                _heat[i].color = weight == 0 ? (Color)LibraryTheme.Colors.Control :
                    Color.Lerp(LibraryTheme.Colors.Control, LibraryTheme.Colors.TimingLate, 0.25f + 0.75f * weight / peak);
            }

            _end.text = TimeLabel(_timeline.End);
            _empty.gameObject.SetActive(_timeline.Sections.Count == 0);
            for (int i = 0; i < _buttons.Length; i++)
            {
                bool available = i < _timeline.Sections.Count;
                _buttons[i].transform.parent.gameObject.SetActive(available);
                if (!available) continue;
                MistakeSection section = _timeline.Sections[i];
                _ranges[i].text = RangeLabel(section);
                _stats[i].text = result.MistakeQueueResult(i) is MistakeStats after &&
                    section.Stats.Judgments == after.Judgments
                    ? L.T("MISS {0} → {1}    准确率 {2} → {3}", section.Stats.Misses, after.Misses,
                        section.Stats.Accuracy.ToString("P1", CultureInfo.InvariantCulture),
                        after.Accuracy.ToString("P1", CultureInfo.InvariantCulture))
                    : L.T("MISS {0}    GREAT {1}    GOOD/BAD {2}",
                        section.Stats.Misses, section.Stats.Greats, section.Stats.OtherErrors);
            }

            _comparison.text = Comparison(result.LastMistakePractice);
        }

        internal void ShowPracticeError(string message) => _comparison.text = message;

        private string TimeLabel(double seconds)
        {
            var time = TimeSpan.FromSeconds(Math.Max(0d, seconds - _timeline.Start));
            return $"{(int)time.TotalMinutes:00}:{time.Seconds:00}";
        }

        private string RangeLabel(MistakeSection section) => TimeLabel(section.Start) + " – " + TimeLabel(section.End);

        private string Comparison(MistakePracticeReview review)
        {
            if (review?.GhostSectionIndex != null || review?.Practice is not MistakeStats after)
                return _timeline.Sections.Count == 0 ? string.Empty : L.T("每个难段依次练习 0.8×、0.9×、1.0×。");

            if (review.PracticeTitle != null)
                return L.T("跨曲练习 · {0} · 1.0×\nMISS {1}    GREAT {2}    判定数 {3}",
                    review.PracticeTitle, after.Misses, after.Greats, after.Judgments);

            MistakeStats before = review.Section.Stats;
            if (before.Judgments != after.Judgments)
                return L.T("{0} · 1.0× 练习完成\n判定数 {1} → {2}，本次无法直接比较。",
                    RangeLabel(review.Section), before.Judgments, after.Judgments);
            return L.T("{0} · 原局 → 1.0×\nMISS {1} → {2}    GREAT {3} → {4}    早 {5} → {6}    晚 {7} → {8}",
                RangeLabel(review.Section), before.Misses, after.Misses, before.Greats, after.Greats,
                before.Early, after.Early, before.Late, after.Late);
        }
    }
}
