using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenSekai.Shared.Scoring
{
    public enum ChartPattern { All, Chords, HoldFlicks, LateBurst, Jacks, Alternating, Wide, Endurance, Left, Right, Occupied, Finale }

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
        public double FirstSecond { get; private set; }
        public double DurationSeconds { get; private set; }
        public double NotesPerSecond { get; private set; }
        private readonly Dictionary<ChartPattern, (double Start, double End, int Peak)> _advanced = new();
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
            _ when _advanced.TryGetValue(pattern, out var hit) => (hit.Start, hit.End),
            _ => null
        };

        public double Rank(ChartPattern pattern) => pattern switch
        {
            ChartPattern.Chords => ChordPeak,
            ChartPattern.HoldFlicks => FlickPeak,
            ChartPattern.LateBurst => LatePeak,
            ChartPattern.All => HighlightNotes,
            _ => _advanced.TryGetValue(pattern, out var hit) ? hit.Peak : 0
        };

        public static ChartPatterns Analyze(IEnumerable<double> presses, IEnumerable<double> judgedTimes, int holdFlicks,
            IEnumerable<(double Start, double End)> holds = null,
            IEnumerable<(double Start, double End)> holdFlickRanges = null, IEnumerable<(double Time, double Lane)> positions = null)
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
            if (positions != null) result.MeasureRuns(positions, holdRanges);
            result.MeasureOccupied(actions, holdRanges);
            result.ChordPeak = chordPeak;
            result.FlickPeak = flickPeak;
            result.FirstSecond = times[0];
            result.DurationSeconds = times[times.Length - 1] - times[0];
            if (result.DurationSeconds <= 0) return result;
            result.NotesPerSecond = times.Length / result.DurationSeconds;

            // A slightly fuller second half alone is not a burst. Require a local peak
            // at least 25% above the chart average, with at least four judgments.
            if (late >= 0 && result.DurationSeconds >= HIGHLIGHT_SECONDS * 2)
            {
                int tail = Array.FindIndex(times, t => t >= times[0] + result.DurationSeconds * .75);
                var (last, tailCount) = DensestWindow(times, tail);
                if (tailCount >= 8 && tailCount >= result.NotesPerSecond * HIGHLIGHT_SECONDS * 1.5)
                    result._advanced[ChartPattern.Finale] = (ClipStart(times[last], holdRanges), times[last] + HIGHLIGHT_SECONDS, tailCount);
                var (index, count) = DensestWindow(times, late);
                if (count >= 4 && count >= result.NotesPerSecond * HIGHLIGHT_SECONDS * 1.25)
                {
                    result.LatePeak = count;
                    result.LateClip = (ClipStart(times[index], holdRanges), times[index] + HIGHLIGHT_SECONDS);
                }
            }
            return result;
        }

        // Count new presses made while at least two earlier holds still occupy fingers.
        private void MeasureOccupied(double[] actions, (double Start, double End)[] holds)
        {
            if (holds.Length < 2) return;
            var starts = holds.Select(h => h.Start).OrderBy(t => t).ToArray();
            var ends = holds.Select(h => h.End).OrderBy(t => t).ToArray();
            var occupied = new List<double>();
            int opened = 0, ended = 0;
            foreach (double time in actions)
            {
                while (opened < starts.Length && starts[opened] < time - CHORD_TOLERANCE) opened++;
                while (ended < ends.Length && ends[ended] <= time) ended++;
                if (opened - ended >= 2) occupied.Add(time);
            }
            if (occupied.Count == 0) return;
            var (index, count) = DensestWindow(occupied.ToArray());
            _advanced[ChartPattern.Occupied] = (ClipStart(occupied[index], holds), occupied[index] + HIGHLIGHT_SECONDS, count);
        }

        // Simultaneous notes have no ordering. Break single-note chains at chords.
        private void MeasureRuns(IEnumerable<(double Time, double Lane)> source, (double Start, double End)[] holds)
        {
            var notes = source.Where(n => double.IsFinite(n.Time) && double.IsFinite(n.Lane)).OrderBy(n => n.Time).ToArray();
            // Lane centres run from 0 to 11. Side density describes positions, not the player's fingering.
            foreach (var side in new[] { ChartPattern.Left, ChartPattern.Right })
            {
                var times = notes.Where(n => side == ChartPattern.Left ? n.Lane < 5.5 : n.Lane > 5.5)
                    .Select(n => n.Time).ToArray();
                var (index, count) = DensestWindow(times);
                if (count >= 16) _advanced[side] = (times[index], times[index] + HIGHLIGHT_SECONDS, count);
            }
            int jacks = 1, alternating = 1, wide = 1, stamina = 1;
            int singles = 0;
            for (int i = 0; i < notes.Length; i++)
            {
                var current = notes[i];
                if (i + 1 < notes.Length && notes[i + 1].Time - current.Time <= CHORD_TOLERANCE)
                {
                    while (i + 1 < notes.Length && notes[i + 1].Time - current.Time <= CHORD_TOLERANCE) i++;
                    singles = 0;
                    continue;
                }
                if (++singles == 1)
                {
                    jacks = alternating = wide = stamina = 1;
                    continue;
                }
                var previous = notes[i - 1];
                double gap = current.Time - previous.Time;
                double distance = Math.Abs(current.Lane - previous.Lane);
                jacks = gap <= .20 && distance <= .5 ? jacks + 1 : 1;
                wide = gap <= .30 && distance >= 5 ? wide + 1 : 1;
                stamina = gap <= .25 ? stamina + 1 : 1;
                alternating = gap > .18 || distance < 1.5 ? 1 :
                    singles >= 3 && Math.Abs(notes[i - 2].Lane - current.Lane) <= .75 ? alternating + 1 : 2;
                if (jacks >= 4) Keep(ChartPattern.Jacks, i, jacks);
                if (alternating >= 6) Keep(ChartPattern.Alternating, i, alternating);
                if (wide >= 3) Keep(ChartPattern.Wide, i, wide);
                if (stamina >= 48 && current.Time - notes[i - stamina + 1].Time >= 8) Keep(ChartPattern.Endurance, i, stamina);
            }
            foreach (var pattern in _advanced.Keys.ToArray())
            {
                var hit = _advanced[pattern];
                _advanced[pattern] = (ClipStart(hit.Start, holds), hit.End, hit.Peak);
            }

            void Keep(ChartPattern pattern, int last, int length)
            {
                if (_advanced.TryGetValue(pattern, out var best) && best.Peak >= length) return;
                double start = notes[last - length + 1].Time;
                _advanced[pattern] = (start, Math.Max(start + HIGHLIGHT_SECONDS, notes[last].Time + .6), length);
            }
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
