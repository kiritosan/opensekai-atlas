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
            var seen = new HashSet<NoteBase>();
            int holdFlicks = 0;
            foreach (NoteBase root in score?.NoteArray ?? Array.Empty<NoteBase>())
            {
                if (root == null) continue;
                if (root.HasJudgment && !root.IsSkip && (root is NormalNote or FlickNote or FrictionFlickNote
                    || root is LongNote { HeadIsANote: true }))
                    presses.Add(root.MusicScoreInfo.time);
                if (root is LongNote { HasJudgment: true } hold
                    && hold.TailNote is (FlickNote or FrictionFlickNote) && hold.TailNote.HasJudgment)
                    holdFlicks++;
                foreach (NoteBase note in root.NoteList)
                    if (note != null && note.HasJudgment && !note.IsSkip && note is not HoldPointNote
                        && seen.Add(note))
                        judged.Add(note.MusicScoreInfo.time);
            }
            return ChartPatterns.Analyze(presses, judged, holdFlicks);
        }
    }
}
