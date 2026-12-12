using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using OpenSekai.Infrastructure.Charts;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using Sekai.Live;

namespace OpenSekai.App.Playback
{
    internal sealed class AtlasChart
    {
        internal SongPackageItem Item { get; }
        internal ChartPatterns Patterns { get; }
        internal double AudioOffset { get; }

        internal AtlasChart(SongPackageItem item, ChartPatterns patterns, double audioOffset) =>
            (Item, Patterns, AudioOffset) = (item, patterns, audioOffset);
    }

    internal static class AtlasChartIndex
    {
        internal static (AtlasChart Chart, double From, double To)? FindPracticeMatch(IEnumerable<AtlasChart> charts,
            PlayResult original, ChartPattern pattern)
        {
            var match = charts.Where(chart => !string.Equals(chart.Item.ScoreKey, original.MistakeChartHash, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(chart.Item.Entry.RootDirectory, original.PackageDirectory, StringComparison.OrdinalIgnoreCase))
                .Select(chart => (Chart: chart, Range: chart.Patterns.PracticeClip(pattern)))
                .Where(value => value.Range.HasValue)
                .OrderBy(value => Math.Abs((long)value.Chart.Item.Entry.Manifest.playLevel - original.PlayLevel))
                .ThenBy(value => value.Chart.Item.Entry.Manifest.playLevel)
                .ThenByDescending(value => value.Chart.Patterns.Rank(pattern))
                .ThenBy(value => value.Chart.Item.ScoreKey, StringComparer.Ordinal)
                .FirstOrDefault();
            if (match.Range is not { } range) return null;
            return (match.Chart, range.Start, range.End);
        }

        // Only retain small analysis results across scene loads. Never keep runtime notes or
        // package objects, and rebind to the current library item even on a cache hit.
        private static readonly Dictionary<(string Path, string Hash, DateTime Modified, string Format,
            double Offset, ChartConversionSettings Settings), (ChartPatterns Patterns, double Offset)> _cache = new();

        private static AtlasChart Analyze(SongPackageItem item, ChartConversionSettings settings)
        {
            var manifest = item.Entry.Manifest;
            var key = (item.Entry.ScorePath, item.ScoreKey, item.LastWriteTime, manifest.chartFormat,
                (double)manifest.fillerSec, settings);
            bool cacheable = !string.IsNullOrEmpty(item.ScoreKey);
            if (cacheable)
            {
                lock (_cache)
                    if (_cache.TryGetValue(key, out var hit))
                        return new AtlasChart(item, hit.Patterns, hit.Offset);
            }

            var chart = RuntimeChartLoader.Load(item.Entry, settings, true, false);
            if (!chart.HasPlayableNotes) return null;
            var patterns = ChartPatternAnalysis.Measure(chart.Score);
            double offset = chart.NextRush?.BgmOffset ?? manifest.fillerSec;
            if (cacheable)
            {
                lock (_cache)
                {
                    if (_cache.Count >= 16384) _cache.Clear();
                    _cache[key] = (patterns, offset);
                }
            }
            return new AtlasChart(item, patterns, offset);
        }

        internal static AtlasChart[] Scan(IEnumerable<SongPackageItem> items, ChartConversionSettings settings,
            CancellationToken token)
        {
            var charts = new List<AtlasChart>();
            foreach (var item in items.Where(DanLibrarySong.IsCandidate))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var chart = Analyze(item, settings);
                    if (chart != null) charts.Add(chart);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
                    or FormatException or ArgumentException or NotSupportedException or Newtonsoft.Json.JsonException)
                {
                    // An unavailable package should not prevent indexing the rest of the installed library.
                }
            }
            return charts.ToArray();
        }
    }
}
