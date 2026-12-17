using System;
using LitMotion;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 延迟统计, the result page's second page: how early or late the run's hits came, and how many
    /// flicks went the wrong way. A strip of counts sits over a histogram of the offsets in 8 ms bins, each bar in the color of the grade
    /// most of its hits earned, with the run's mean marked on it. The bars grow in the first time the
    /// page is turned to; the page sits on a canvas of its own, so that does not rebatch the summary.
    /// </summary>
    internal sealed class ResultTimingView : IDisposable
    {
        internal const float BIN_MS = 8f;
        internal const int MOST_HALF_BINS = 18;
        private const int LEAST_HALF_BINS = 6;
        private const int MAX_BINS = MOST_HALF_BINS * 2 + 1;

        /// <summary>Past this many bars only every other one is numbered on the axis.</summary>
        private const int DENSE_BINS = 25;

        /// <summary>Fewer hits than this say too little about a lean to suggest a setting.</summary>
        internal const int ADVICE_MIN_HITS = 30;

        /// <summary>A mean closer to the note than this is on time.</summary>
        internal const float ADVICE_MIN_MS = 5f;

        private const float STRIP_HEIGHT = 120f;
        private const float GAP = 24f;
        private const float PADDING = 36f;
        private const float COLUMN = 220f;
        private const float HEADER = 72f;
        private const float AXIS = 52f;
        private const float COUNT_ROW = 30f;
        private const float MEAN_ROW = 34f;
        private const float BAR_SHARE = 0.62f;
        private const float STUB = 3f;
        private const float GROW = 0.45f;
        private const float STAGGER = 0.02f;
        private const float GROWN = GROW + MOST_HALF_BINS * STAGGER + 0.2f;

        private readonly TextMeshProUGUI _early;
        private readonly TextMeshProUGUI _late;
        private readonly TextMeshProUGUI _mean;
        private readonly TextMeshProUGUI _spread;
        private readonly TextMeshProUGUI _wrongFlicks;
        private readonly TextMeshProUGUI _hits;
        private readonly TextMeshProUGUI _advice;
        private readonly GameObject _chart;
        private readonly GameObject _empty;
        private readonly Image[] _bars = new Image[MAX_BINS];
        private readonly TextMeshProUGUI[] _counts = new TextMeshProUGUI[MAX_BINS];
        private readonly TextMeshProUGUI[] _ticks = new TextMeshProUGUI[MAX_BINS];
        private readonly RectTransform _meanLine;
        private readonly TextMeshProUGUI _meanLabel;
        private readonly CanvasGroup _meanGroup;

        private int[] _binCounts = Array.Empty<int>();
        private int _bins;
        private int _peak;
        private float _grown = -1f;
        private bool _revealed;
        private MotionHandle _reveal;

        /// <param name="page">The page's area; the view fills it.</param>
        internal ResultTimingView(RectTransform page)
        {
            Root = page;
            page.gameObject.AddComponent<Canvas>();

            Image strip = LibraryWidgets.Panel("Counts", page, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
            LibraryWidgets.TopStrip(strip.rectTransform, 0f, 0f, 0f, STRIP_HEIGHT);
            LibraryWidgets.Outline(strip, LibraryTheme.Radius.ROW);
            _early = Stat(strip.transform, 0, L.T("偏早"), LibraryTheme.Colors.TimingEarly);
            _late = Stat(strip.transform, 1, L.T("偏晚"), LibraryTheme.Colors.TimingLate);
            _mean = Stat(strip.transform, 2, L.T("平均偏移"), null);
            _spread = Stat(strip.transform, 3, L.T("标准差"), null);
            _wrongFlicks = Stat(strip.transform, 4, L.T("滑反"), null);
            _hits = Stat(strip.transform, -1, L.T("统计键数"), null);

            Image card = LibraryWidgets.Panel("Histogram", page, LibraryTheme.Radius.PANEL, LibraryTheme.Colors.Surface);
            LibraryWidgets.Inset(card.rectTransform, 0f, 0f, 0f, STRIP_HEIGHT + GAP);
            LibraryWidgets.Outline(card, LibraryTheme.Radius.PANEL);
            TextMeshProUGUI caption = LibraryWidgets.Label("Caption", card.transform, L.T("命中偏移（毫秒）"), 17f, LibraryTheme.Colors.TextMuted);
            LibraryUi.UseSpacedCondensedFont(caption, 3f);
            LibraryWidgets.TopStrip(caption.rectTransform, PADDING, PADDING, 28f, 26f);
            _advice = LibraryWidgets.Label("Advice", card.transform, string.Empty, LibraryTheme.FontSize.BODY,
                LibraryTheme.Colors.TextSecondary, FontStyles.Normal, TextAlignmentOptions.Right);
            LibraryWidgets.TopStrip(_advice.rectTransform, PADDING + 260f, PADDING, 24f, 32f);

            _empty = LibraryWidgets.Label("Empty", card.transform, L.T("这一局没有可统计的命中"), 24f, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Center).gameObject;
            LibraryUi.Stretch((RectTransform)_empty.transform);

            RectTransform chart = LibraryUi.CreateRect("Chart", card.transform);
            LibraryWidgets.Inset(chart, PADDING, AXIS, PADDING, HEADER + MEAN_ROW + COUNT_ROW);
            _chart = chart.gameObject;

            // The note's own moment, under the bars.
            Image zero = LibraryUi.CreateImage("Zero", chart, LibraryTheme.Colors.Overlay(40));
            zero.raycastTarget = false;
            Column(zero.rectTransform, 0.5f, 2f, 0f);

            for (int i = 0; i < MAX_BINS; i++)
            {
                Image bar = LibraryWidgets.Panel("Bar" + i, chart, 4f, LibraryTheme.Colors.TextMuted);
                bar.raycastTarget = false;
                _bars[i] = bar;
                TextMeshProUGUI count = LibraryWidgets.Label("Count" + i, chart, string.Empty, LibraryTheme.FontSize.CAPTION,
                    LibraryTheme.Colors.TextSecondary, FontStyles.Normal, TextAlignmentOptions.Bottom);
                LibraryUi.UseCondensedFont(count);
                count.overflowMode = TextOverflowModes.Overflow;
                count.rectTransform.pivot = new Vector2(0.5f, 0f);
                count.rectTransform.sizeDelta = new Vector2(60f, COUNT_ROW - 4f);
                _counts[i] = count;
                TextMeshProUGUI tick = LibraryWidgets.Label("Tick" + i, chart, string.Empty, LibraryTheme.FontSize.CAPTION,
                    LibraryTheme.Colors.TextMuted, FontStyles.Normal, TextAlignmentOptions.Top);
                LibraryUi.UseCondensedFont(tick);
                tick.overflowMode = TextOverflowModes.Overflow;
                _ticks[i] = tick;
            }

            // The run's mean, over the bars.
            Image mean = LibraryUi.CreateImage("Mean", chart, LibraryTheme.Colors.TextPrimary);
            mean.raycastTarget = false;
            _meanLine = mean.rectTransform;
            _meanGroup = mean.gameObject.AddComponent<CanvasGroup>();
            Column(_meanLine, 0.5f, 2f, COUNT_ROW + 6f);
            _meanLabel = LibraryWidgets.Label("Label", _meanLine, string.Empty, LibraryTheme.FontSize.CAPTION,
                LibraryTheme.Colors.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Bottom);
            _meanLabel.overflowMode = TextOverflowModes.Overflow;
            LibraryWidgets.Place(_meanLabel.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 0f), new Vector2(0f, 4f),
                new Vector2(200f, MEAN_ROW - 6f));
        }

        internal RectTransform Root { get; }

        /// <summary>Bars the histogram shows for the bound run; 0 when it has no hits.</summary>
        internal int Bins => _bins;

        /// <summary>The line under the counts: what the run's mean suggests doing with 判定延迟.</summary>
        internal string Advice => _advice.text;

        /// <summary>Puts a run on the page with its bars down, ready to grow when the page is turned to.</summary>
        internal void Bind(PlayResult result)
        {
            _reveal.TryCancel();
            _revealed = false;
            _grown = -1f;
            HitTimingSummary timing = result?.Timing ?? HitTimingSummary.Empty;
            bool any = !timing.IsEmpty;
            _early.text = ResultCopy.Number(timing.Early);
            _late.text = ResultCopy.Number(timing.Late);
            _mean.text = any ? Milliseconds(ResultCopy.Signed(Mathf.RoundToInt(timing.Mean))) : "—";
            _spread.text = timing.Count > 1 ? Milliseconds(ResultCopy.Number(Mathf.RoundToInt(timing.StandardDeviation))) : "—";
            _hits.text = ResultCopy.Number(timing.Count);
            // A chart without flicks has nothing to swipe the wrong way.
            _wrongFlicks.text = result != null && result.FlickNotes > 0 ? ResultCopy.Number(result.WrongFlicks) : "—";
            _advice.text = AdviceFor(result, timing);
            _chart.SetActive(any);
            _empty.SetActive(!any);
            _bins = 0;
            if (!any)
            {
                return;
            }

            int half = timing.HalfBins(BIN_MS, LEAST_HALF_BINS, MOST_HALF_BINS);
            _bins = half * 2 + 1;
            _binCounts = new int[_bins];
            var grades = new int[_bins];
            timing.Fill(BIN_MS, _binCounts, grades);
            _peak = 1;
            foreach (int count in _binCounts) _peak = Mathf.Max(_peak, count);

            bool dense = _bins > DENSE_BINS;
            for (int i = 0; i < MAX_BINS; i++)
            {
                bool shown = i < _bins;
                _bars[i].gameObject.SetActive(shown);
                _counts[i].gameObject.SetActive(shown && _binCounts[i] > 0);
                int offset = i - half;
                _ticks[i].gameObject.SetActive(shown && (!dense || offset % 2 == 0));
                if (!shown) continue;

                float center = (i + 0.5f) / _bins;
                float share = BAR_SHARE * 0.5f / _bins;
                RectTransform bar = _bars[i].rectTransform;
                bar.anchorMin = new Vector2(center - share, 0f);
                bar.anchorMax = new Vector2(center + share, 0f);
                bar.offsetMin = Vector2.zero;
                bar.offsetMax = new Vector2(0f, STUB);
                bool peak = _binCounts[i] == _peak;
                Color32 color = _binCounts[i] > 0 ? LibraryTheme.Colors.Judgements[grades[i]] : LibraryTheme.Colors.Overlay(28);
                if (_binCounts[i] > 0 && !peak) color.a = 200;
                _bars[i].color = color;

                _counts[i].text = ResultCopy.Number(_binCounts[i]);
                _counts[i].color = peak ? LibraryTheme.Colors.TextPrimary : LibraryTheme.Colors.TextSecondary;
                _counts[i].fontStyle = peak ? FontStyles.Bold : FontStyles.Normal;

                TextMeshProUGUI tick = _ticks[i];
                tick.text = Mathf.RoundToInt(offset * BIN_MS).ToString(System.Globalization.CultureInfo.InvariantCulture);
                tick.color = offset < 0 ? LibraryTheme.Colors.TimingEarly
                    : offset > 0 ? LibraryTheme.Colors.TimingLate : LibraryTheme.Colors.TextSecondary;
                LibraryWidgets.Place(tick.rectTransform, new Vector2(center, 0f), new Vector2(0.5f, 1f), new Vector2(0f, -12f),
                    new Vector2(60f, 28f));
            }

            float meanAt = Mathf.Clamp01((timing.Mean / BIN_MS + half + 0.5f) / _bins);
            _meanLine.anchorMin = new Vector2(meanAt, 0f);
            _meanLine.anchorMax = new Vector2(meanAt, 1f);
            _meanLabel.text = L.T("平均 {0}", ResultCopy.Signed(Mathf.RoundToInt(timing.Mean)));
            Grow(0f);
        }

        /// <summary>Grows the bars in, once per bound run; later turns to the page find them grown.</summary>
        internal void Reveal()
        {
            if (_revealed || _bins == 0) return;
            _revealed = true;
            _reveal = LMotion.Create(0f, GROWN, GROWN)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(this, static (time, view) => view.Grow(time));
        }

        /// <summary>Shows the bars fully grown at once.</summary>
        internal void Settle()
        {
            _reveal.TryCancel();
            _revealed = true;
            Grow(GROWN);
        }

        public void Dispose() => _reveal.TryCancel();

        internal static string AdviceFor(PlayResult result, HitTimingSummary timing)
        {
            if (timing.IsEmpty) return string.Empty;
            if (timing.Count < ADVICE_MIN_HITS) return L.T("命中较少，还看不出偏向");
            // At another rate an offset is in the chart's time, not the player's.
            if (result != null && result.HasRate) return string.Empty;
            int ms = Mathf.RoundToInt(Mathf.Abs(timing.Mean));
            if (Mathf.Abs(timing.Mean) < ADVICE_MIN_MS) return L.T("整体准时，判定延迟不用调整");
            return timing.Mean > 0f
                ? L.T("整体偏晚 {0} ms，可在设置 → 判定 →「通过预览进行详细设置」里调大判定延迟", ms)
                : L.T("整体偏早 {0} ms，可在设置 → 判定 →「通过预览进行详细设置」里调小判定延迟", ms);
        }

        /// <summary>The bars as they are <paramref name="time"/> seconds into growing, from the centre out.</summary>
        private void Grow(float time)
        {
            if (time == _grown) return;
            _grown = time;
            int half = _bins / 2;
            for (int i = 0; i < _bins; i++)
            {
                float progress = HomeMotion.Span(time, Mathf.Abs(i - half) * STAGGER, GROW, Ease.OutCubic);
                float height = _binCounts[i] / (float)_peak * progress;
                RectTransform bar = _bars[i].rectTransform;
                bar.anchorMax = new Vector2(bar.anchorMax.x, height);
                if (_binCounts[i] == 0) continue;
                RectTransform count = _counts[i].rectTransform;
                float center = (bar.anchorMin.x + bar.anchorMax.x) * 0.5f;
                count.anchorMin = count.anchorMax = new Vector2(center, height);
                count.anchoredPosition = new Vector2(0f, STUB + 4f);
                _counts[i].alpha = progress;
            }

            _meanGroup.alpha = HomeMotion.Span(time, GROWN - 0.3f, 0.3f);
        }

        private static string Milliseconds(string number) => number + "<size=55%> ms</size>";

        /// <summary>A thin vertical line at a share of the width, standing <paramref name="above"/> past the top.</summary>
        private static void Column(RectTransform line, float at, float width, float above)
        {
            line.anchorMin = new Vector2(at, 0f);
            line.anchorMax = new Vector2(at, 1f);
            line.pivot = new Vector2(0.5f, 0f);
            line.offsetMin = new Vector2(-width * 0.5f, 0f);
            line.offsetMax = new Vector2(width * 0.5f, above);
        }

        /// <param name="index">From the left; -1 for the column against the right edge.</param>
        /// <param name="mark">The side's color, drawn as a bar before the name; null for none.</param>
        private static TextMeshProUGUI Stat(Transform strip, int index, string name, Color32? mark)
        {
            bool right = index < 0;
            float x = PADDING + Mathf.Max(0, index) * COLUMN;
            Vector2 anchorTop = right ? Vector2.one : new Vector2(0f, 1f);
            Vector2 anchorBottom = right ? new Vector2(1f, 0f) : Vector2.zero;
            float inset = mark.HasValue ? LibraryWidgets.JUDGE_BAR_INSET : 0f;
            if (mark.HasValue)
            {
                Image bar = LibraryWidgets.Panel("Mark" + index, strip, 2f, mark.Value);
                bar.raycastTarget = false;
                RectTransform rect = bar.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(0f, 0.5f);
                rect.offsetMin = new Vector2(x, 26f);
                rect.offsetMax = new Vector2(x + 4f, -25f);
            }

            TextAlignmentOptions align = right ? TextAlignmentOptions.Right : TextAlignmentOptions.Left;
            TextMeshProUGUI label = LibraryWidgets.Label(name + "Caption", strip, name, LibraryTheme.FontSize.CAPTION,
                LibraryTheme.Colors.TextMuted, FontStyles.Normal, align);
            float signed = right ? -x : x + inset;
            LibraryWidgets.Place(label.rectTransform, anchorTop, anchorTop, new Vector2(signed, -22f), new Vector2(COLUMN - inset, 26f));
            TextMeshProUGUI value = LibraryWidgets.Label(name, strip, string.Empty, 40f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold, align);
            LibraryUi.UseCondensedFont(value);
            value.richText = true;
            value.overflowMode = TextOverflowModes.Overflow;
            LibraryWidgets.Place(value.rectTransform, anchorBottom, anchorBottom, new Vector2(signed, 18f), new Vector2(COLUMN - inset, 52f));
            return value;
        }
    }
}
