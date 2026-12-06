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

        private ChartPatterns(int chords, int holdFlicks, double lateShare, double start, double end, int notes) =>
            (ThreeFingerChords, HoldFlicks, LateShare, HighlightStart, HighlightEnd, HighlightNotes)
                = (chords, holdFlicks, lateShare, start, end, notes);

        public double Rank(ChartPattern pattern) => pattern switch
        {
            ChartPattern.Chords => ThreeFingerChords,
            ChartPattern.HoldFlicks => HoldFlicks,
            ChartPattern.LateBurst => LateShare > 0.5 ? LateShare : 0,
            _ => HighlightNotes
        };

        public static ChartPatterns Analyze(IEnumerable<double> presses, IEnumerable<double> judgedTimes, int holdFlicks,
            IEnumerable<(double Start, double End)> holds = null)
        {
            double[] actions = presses.Where(double.IsFinite).OrderBy(time => time).ToArray();
            double[] times = judgedTimes.Where(double.IsFinite).OrderBy(time => time).ToArray();
            int chords = 0;
            for (int first = 0; first < actions.Length;)
            {
                int end = first + 1;
                while (end < actions.Length && actions[end] - actions[first] <= CHORD_TOLERANCE) end++;
                if (end - first >= 3) chords++;
                first = end;
            }
            if (times.Length == 0) return new ChartPatterns(chords, holdFlicks, 0, 0, 0, 0);

            double midpoint = (times[0] + times[times.Length - 1]) * 0.5;
            int late = Array.FindIndex(times, time => time > midpoint);
            double lateShare = late < 0 ? 0 : (double)(times.Length - late) / times.Length;
            int best = 0;
            int bestCount = 0;
            for (int left = 0, right = 0; left < times.Length; left++)
            {
                while (right < times.Length && times[right] - times[left] < HIGHLIGHT_SECONDS) right++;
                if (right - left <= bestCount) continue;
                best = left;
                bestCount = right - left;
            }

            double highlightFirst = times[best];
            // The clips editor stores millisecond boundaries. Round toward the head so it stays in the clip.
            double from = Math.Floor(highlightFirst * 1000d) / 1000d;
            if (holds != null)
            {
                // Walking heads backwards also catches earlier bars that cross a newly included head.
                foreach (var hold in holds.OrderByDescending(hold => hold.Start))
                    if (hold.Start < from && hold.End >= from)
                        from = Math.Floor(hold.Start * 1000d) / 1000d;
            }
            return new ChartPatterns(chords, holdFlicks, lateShare, from, highlightFirst + HIGHLIGHT_SECONDS, bestCount);
        }
    }
}
