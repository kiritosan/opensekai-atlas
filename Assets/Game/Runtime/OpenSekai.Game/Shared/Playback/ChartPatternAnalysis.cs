using System;
using System.Collections.Generic;
using OpenSekai.Shared.Scoring;
using Sekai.Live;

namespace OpenSekai.Shared.Playback
{
    public static class ChartPatternAnalysis
    {
        public static ChartPatterns Measure(MusicScore score) => Measure(score, out _);

        public static ChartPatterns Measure(MusicScore score, out List<double> judged)
        {
            var presses = new List<(double Time, double Lane)>();
            judged = new List<double>();
            var seen = new HashSet<NoteBase>();
            var holdFlicks = new List<(double Start, double End)>();
            foreach (NoteBase root in score?.NoteArray ?? Array.Empty<NoteBase>())
            {
                if (root == null) continue;
                if (root.HasJudgment && !root.IsSkip && (root is NormalNote or FlickNote or FrictionFlickNote
                    || root is LongNote { HeadIsANote: true }))
                    presses.Add((root.MusicScoreInfo.time, (root.LaneStartF + root.LaneEndF) * .5));
                if (root is LongNote { HasJudgment: true, TailNote: { HasJudgment: true } tail } hold
                    && tail is (FlickNote or FrictionFlickNote))
                    holdFlicks.Add((hold.MusicScoreInfo.time, tail.MusicScoreInfo.time));
                foreach (NoteBase note in root.NoteList)
                    if (note != null && note.HasJudgment && !note.IsSkip && note is not HoldPointNote
                        && seen.Add(note))
                        judged.Add(note.MusicScoreInfo.time);
            }
            return ChartPatterns.Analyze(presses.ConvertAll(note => note.Time), judged, holdFlicks.Count, HoldRanges(score), holdFlicks, presses);
        }

        internal static double StartBeforeHolds(MusicScore score, double start) =>
            ChartPatterns.StartBeforeHolds(start, HoldRanges(score));

        private static IEnumerable<(double Start, double End)> HoldRanges(MusicScore score)
        {
            foreach (NoteBase note in score?.NoteArray ?? Array.Empty<NoteBase>())
                if (note is LongNote { IsDecorativeBar: false, TailNote: { } tail } hold)
                    yield return (hold.MusicScoreInfo.time, tail.MusicScoreInfo.time);
        }
    }
}
