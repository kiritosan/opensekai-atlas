using System.Linq;
using OpenSekai.Shared.Live.Simulation;
using Sekai.Live;

namespace OpenSekai.Shared.Playback
{
    public static class DjConverter
    {
        public static DjArrangement Convert(MusicScore score, int keys)
        {
            var chart = new DjArrangement(keys);
            foreach (var note in score.NoteArray.Where(n => n != null && n.HasJudgment && !n.IsSkip)
                         .OrderBy(n => n.MusicScoreInfo.time))
            {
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
                chart.Add(start, end, center, scratch);
            }
            return chart;
        }
    }
}
