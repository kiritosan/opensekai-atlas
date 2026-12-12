using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenSekai.Shared.Scoring
{
    public enum ChartPattern { All, Chords, HoldFlicks, LateBurst }

    public sealed class ChartPatterns
    {
        private const double CHORD_TOLERANCE = 0.005;
        private const double HIGHLIGHT_SECONDS = 8;

        public int ThreeFingerChords { get; }
        public int HoldFlicks { get; }
        public double LateShare { get; }
        public double HighlightStart { get; }
        public double HighlightEnd { get; }
        public int HighlightNotes { get; }
        public double DurationSeconds { get; private set; }
        public double NotesPerSecond { get; private set; }
        private double ChordPeak { get; set; }
        private double FlickPeak { get; set; }
        private double LatePeak { get; set; }
        private (double Start, double End)? LateClip { get; set; }
        private (double Start, double End)? ChordClip { get; }
        private (double Start, double End)? HoldFlickClip { get; }

        private ChartPatterns(int chords, int holdFlicks, double lateShare, double start, double end, int notes,
            (double Start, double End)? chordClip = null, (double Start, double End)? holdFlickClip = null)
        {
            (ThreeFingerChords, HoldFlicks, LateShare, HighlightStart, HighlightEnd, HighlightNotes)
                = (chords, holdFlicks, lateShare, start, end, notes);
            ChordClip = chordClip;
            HoldFlickClip = holdFlickClip;
        }

        public (double Start, double End)? PracticeClip(ChartPattern pattern) => pattern switch
        {
            ChartPattern.All when HighlightNotes > 0 => (HighlightStart, HighlightEnd),
            ChartPattern.Chords => ChordClip,
            ChartPattern.HoldFlicks => HoldFlickClip,
            ChartPattern.LateBurst => LateClip,
            _ => null
        };

        public double Rank(ChartPattern pattern) => pattern switch
        {
            ChartPattern.Chords => ChordPeak,
            ChartPattern.HoldFlicks => FlickPeak,
            ChartPattern.LateBurst => LatePeak,
            _ => HighlightNotes
        };

        public static ChartPatterns Analyze(IEnumerable<double> presses, IEnumerable<double> judgedTimes, int holdFlicks,
            IEnumerable<(double Start, double End)> holds = null,
            IEnumerable<(double Start, double End)> holdFlickRanges = null)
        {
            double[] actions = presses.Where(double.IsFinite).OrderBy(time => time).ToArray();
            double[] times = judgedTimes.Where(double.IsFinite).OrderBy(time => time).ToArray();
            var chords = new List<(double Start, double End)>();
            for (int first = 0; first < actions.Length;)
            {
                int end = first + 1;
                while (end < actions.Length && actions[end] - actions[first] <= CHORD_TOLERANCE) end++;
                if (end - first >= 3) chords.Add((actions[first], actions[end - 1]));
                first = end;
            }
            if (times.Length == 0) return new ChartPatterns(chords.Count, holdFlicks, 0, 0, 0, 0);

            double midpoint = (times[0] + times[times.Length - 1]) * 0.5;
            int late = Array.FindIndex(times, time => time > midpoint);
            double lateShare = late < 0 ? 0 : (double)(times.Length - late) / times.Length;
            var (best, bestCount) = DensestWindow(times);
            var holdRanges = holds?.ToArray() ?? Array.Empty<(double Start, double End)>();
            double highlightFirst = times[best];
            double from = ClipStart(highlightFirst, holdRanges);
            var result = new ChartPatterns(chords.Count, holdFlicks, lateShare, from, highlightFirst + HIGHLIGHT_SECONDS, bestCount,
                TechniqueClip(chords, holdRanges, out int chordPeak), TechniqueClip(holdFlickRanges, holdRanges, out int flickPeak));
            result.ChordPeak = chordPeak;
            result.FlickPeak = flickPeak;
            result.DurationSeconds = times[times.Length - 1] - times[0];
            if (result.DurationSeconds <= 0) return result;
            result.NotesPerSecond = times.Length / result.DurationSeconds;

            // A slightly fuller second half alone is not a burst. Require a local peak
            // at least 25% above the chart average, with at least four judgments.
            if (late >= 0 && result.DurationSeconds >= HIGHLIGHT_SECONDS * 2)
            {
                var (index, count) = DensestWindow(times, late);
                if (count >= 4 && count >= result.NotesPerSecond * HIGHLIGHT_SECONDS * 1.25)
                {
                    result.LatePeak = count;
                    result.LateClip = (ClipStart(times[index], holdRanges), times[index] + HIGHLIGHT_SECONDS);
                }
            }
            return result;
        }

        private static (int First, int Count) DensestWindow(double[] times, int start = 0)
        {
            int first = 0;
            int count = 0;
            for (int left = start, right = start; left < times.Length; left++)
            {
                while (right < times.Length && times[right] - times[left] < HIGHLIGHT_SECONDS) right++;
                if (right - left <= count) continue;
                first = left;
                count = right - left;
            }
            return (first, count);
        }

        private static (double Start, double End)? TechniqueClip(IEnumerable<(double Start, double End)> attempts,
            (double Start, double End)[] holds, out int peak)
        {
            peak = 0;
            var sorted = attempts?.Where(range => double.IsFinite(range.Start) && double.IsFinite(range.End)
                && range.Start <= range.End).OrderBy(range => range.End).ToArray();
            if (sorted == null || sorted.Length == 0) return null;
            var (first, count) = DensestWindow(sorted.Select(range => range.End).ToArray());
            peak = count;
            double end = sorted[first + count - 1].End;
            double start = sorted.Skip(first).Take(count).Min(range => range.Start);
            // Leave room for the timing window of the last chord or flick.
            return (ClipStart(start, holds), Math.Max(sorted[first].End + HIGHLIGHT_SECONDS, end + 0.25d));
        }

        // Saved clips use millisecond boundaries. Round down to keep the first note in the clip.
        private static double ClipStart(double start, (double Start, double End)[] holds) =>
            StartBeforeHolds(Math.Floor(start * 1000d) / 1000d, holds);

        public static double StartBeforeHolds(double start, IEnumerable<(double Start, double End)> holds)
        {
            // Walking heads backwards also catches earlier bars that cross a newly included head.
            foreach (var hold in holds.OrderByDescending(hold => hold.Start))
                if (double.IsFinite(hold.Start) && hold.Start < start && hold.End >= start)
                    start = Math.Floor(hold.Start * 1000d) / 1000d;
            return start;
        }
    }
}
