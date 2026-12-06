using System;
using System.Collections.Generic;
using OpenSekai.Shared.Scoring;
using Sekai.Live;

namespace OpenSekai.Shared.Playback
{
    public static class ChartPatternAnalysis
    {
        public static ChartPatterns Measure(MusicScore score)
        {
            var presses = new List<double>();
            var judged = new List<double>();
            var holds = new List<(double Start, double End)>();
            var seen = new HashSet<NoteBase>();
            int holdFlicks = 0;
            foreach (NoteBase root in score?.NoteArray ?? Array.Empty<NoteBase>())
            {
                if (root == null) continue;
                if (root.HasJudgment && !root.IsSkip && (root is NormalNote or FlickNote or FrictionFlickNote
                    || root is LongNote { HeadIsANote: true }))
                    presses.Add(root.MusicScoreInfo.time);
                if (root is LongNote hold && hold.TailNote is { } tail)
                {
                    if (!hold.IsDecorativeBar) holds.Add((hold.MusicScoreInfo.time, tail.MusicScoreInfo.time));
                    if (hold.HasJudgment && tail is (FlickNote or FrictionFlickNote) && tail.HasJudgment) holdFlicks++;
                }
                foreach (NoteBase note in root.NoteList)
                    if (note != null && note.HasJudgment && !note.IsSkip && note is not HoldPointNote
                        && seen.Add(note))
                        judged.Add(note.MusicScoreInfo.time);
            }
            return ChartPatterns.Analyze(presses, judged, holdFlicks, holds);
        }
    }
}
