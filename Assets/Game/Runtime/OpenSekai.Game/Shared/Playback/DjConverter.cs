using System.Linq;
using OpenSekai.Shared.Live.Simulation;
using Sekai.Live;

namespace OpenSekai.Shared.Playback
{
    public static class DjConverter
    {
        public static DjArrangement Convert(MusicScore score, int keys, bool mirror = false)
        {
            var chart = new DjArrangement(keys, mirror);
            var candidates = new System.Collections.Generic.List<(double Start, double End, double Center, bool Scratch)>();
            foreach (var note in score.NoteArray)
            {
                if (note == null || !note.HasJudgment || note.IsSkip) continue;
                double start = note.MusicScoreInfo.time;
                double end = start;
                double center = (note.LaneStartF + note.LaneEndF) * .5;
                bool scratch = note is FlickNote or FrictionFlickNote;
                if (note is LongNote bar)
                {
                    if (bar.IsDecorativeBar || bar.TailNote == null) continue;
                    var tail = bar.TailNote;
                    end = tail.MusicScoreInfo.time;
                    scratch = tail is FlickNote or FrictionFlickNote ||
                        System.Math.Abs((tail.LaneStartF + tail.LaneEndF) * .5 - center) >= 3;
                }
                else if (note is not (NormalNote or FrictionNote) && !scratch) continue;
                candidates.Add((start, end, center, scratch));
            }
            // Keep the defining gesture and sustained rhythm when a chord exceeds the finger budget.
            foreach (var cue in candidates.OrderBy(n => n.Start).ThenByDescending(n => n.Scratch)
                         .ThenByDescending(n => n.End))
                chart.Add(cue.Start, cue.End, cue.Center, cue.Scratch);
            return chart;
        }
    }
}
