using System;
using System.Collections.Generic;

namespace OpenSekai.App.Library
{
    /// <summary>
    /// Which chart each score key was last played as, from the chart key Ranked runs record. It fills in what SameChart
    /// does not know: a history restored on another device, or the runs of a copy from before runs recorded the key.
    /// </summary>
    internal sealed class PlayedCharts
    {
        private readonly Dictionary<string, (string Chart, long At)> _latest = new(StringComparer.Ordinal);

        internal void Add(CustomMusicScorePlayHistoryRecord record)
        {
            if (record == null || !record.Ranked || string.IsNullOrEmpty(record.ChartGroup) || string.IsNullOrEmpty(record.ScoreKey)
                || _latest.TryGetValue(record.ScoreKey, out var known) && known.At > record.PlayedAtTicks) return;
            _latest[record.ScoreKey] = (record.ChartGroup, record.PlayedAtTicks);
        }

        internal Dictionary<string, string> ToDictionary()
        {
            var charts = new Dictionary<string, string>(_latest.Count, StringComparer.Ordinal);
            foreach (var pair in _latest) charts[pair.Key] = pair.Value.Chart;
            return charts;
        }
    }
}
