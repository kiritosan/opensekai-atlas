using System;
using System.Collections.Generic;
using System.Linq;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.Playback
{
    internal enum TrainingGoal { Notebook, Mastered, Radar, Advanced, Timing, Report, Daily, Fc, Ap, Ranking }

    internal sealed class TrainingRecommendations
    {
        internal static readonly string WARMUP_LABEL = L.Mark("热身");
        internal static readonly string SPECIAL_LABEL = L.Mark("专项");
        internal static readonly string REVIEW_LABEL = L.Mark("错题复习");
        internal static readonly string FULL_CHART_LABEL = L.Mark("全曲挑战");
        internal sealed class Candidate
        {
            internal SongPackageItem Item { get; }
            internal int Level => Item.Entry.Manifest.playLevel;
            internal int Best { get; private set; }
            internal int Breaks { get; private set; } = int.MaxValue;
            internal int Greats { get; private set; } = int.MaxValue;
            internal long Potential { get; }

            internal Candidate(SongPackageItem item, IEnumerable<CustomMusicScorePlayHistoryRecord> history,
                long threshold, bool ranked)
            {
                Item = item;
                foreach (var play in history)
                {
                    if (play.EndReason != PlayResultKind.Completed || play.AutoCount != 0 || play.TotalComboCount <= 0) continue;
                    Best = Math.Max(Best, play.TotalScore);
                    if (play.IsAllPerfect) { Breaks = Greats = 0; continue; }
                    if (play.IsFullCombo)
                    {
                        Breaks = 0;
                        if (play.GreatCount > 0) Greats = Math.Min(Greats, play.GreatCount);
                    }
                    else
                    {
                        int errors = play.GoodCount + play.BadCount + play.MissCount;
                        if (errors > 0) Breaks = Math.Min(Breaks, errors);
                    }
                }
                if (ranked && Level > 0)
                    Potential = Math.Max(0, RankingRules.BasePoints(Level, RankingRules.MAXIMUM_SCORE, RankingRules.MAXIMUM_SCORE)
                        + RankingRules.Bonus(ClearAward.AllPerfect) - threshold);
            }
        }

        private readonly Candidate[] _pool;

        internal TrainingRecommendations(IEnumerable<SongPackageItem> items,
            IEnumerable<CustomMusicScorePlayHistoryRecord> history, Best30Snapshot board)
        {
            string Key(string key) => CustomMusicScorePlayHistoryStorage.SummaryKeyOf(key);
            var records = history.Where(p => !string.IsNullOrEmpty(p.ScoreKey)).ToLookup(p => Key(p.ScoreKey));
            var entries = board.Entries.ToDictionary(e => Key(e.Play.ScoreKey), e => e.Points);
            long floor = board.Entries.Count < 30 ? 0 : board.Entries.Last().Points;
            _pool = items.Where(DanLibrarySong.IsCandidate).GroupBy(i => Key(i.ScoreKey))
                .Select(group =>
                {
                    var item = group.OrderByDescending(i => ChartRankLookup.CachedLabel(i) == ChartRankLookup.RANKED)
                        .ThenByDescending(i => i.Entry.Manifest.playLevel).First();
                    return new Candidate(item, records[group.Key], entries.TryGetValue(group.Key, out long points) ? points : floor,
                        ChartRankLookup.CachedLabel(item) == ChartRankLookup.RANKED);
                }).ToArray();
        }

        internal IEnumerable<Candidate> Targets(TrainingGoal goal) => goal switch
        {
            TrainingGoal.Fc => _pool.Where(c => c.Breaks is >= 1 and <= 3).OrderBy(c => c.Breaks).ThenByDescending(c => c.Best),
            TrainingGoal.Ap => _pool.Where(c => c.Greats is >= 1 and <= 10).OrderBy(c => c.Greats).ThenByDescending(c => c.Best),
            _ => _pool.Where(c => c.Potential > 0).OrderByDescending(c => c.Potential).ThenByDescending(c => c.Best)
        };

        internal sealed class TaskItem
        {
            public string Chart { get; set; }
            public string Label { get; set; }
            public int Pattern { get; set; }
            public double From { get; set; }
            public double To { get; set; }
            public bool Done { get; set; }
        }

        internal List<TaskItem> Daily(TrainingProgress log, AtlasChart[] charts, DateTime today)
        {
            var tasks = new List<TaskItem>();
            if (_pool.Length == 0) return tasks;
            int day = (int)(today.Date.Ticks / TimeSpan.TicksPerDay);
            var stable = _pool.Where(c => c.Best >= 950000 && c.Level > 0).OrderBy(c => c.Level).ToArray();
            int level = stable.Length == 0 ? _pool.Min(c => c.Level) : stable[stable.Length / 2].Level;
            var warm = (stable.Length == 0 ? _pool : stable).OrderBy(c => Math.Abs(c.Level - (level - 2)))
                .ThenBy(c => c.Item.ScoreKey, StringComparer.Ordinal).Take(3).ToArray();
            string first = warm[day % warm.Length].Item.ScoreKey;
            tasks.Add(new TaskItem { Label = WARMUP_LABEL, Chart = first });

            var weakest = Enumerable.Range(0, SkillCounts.AXES).Where(i => log.PerfectRate(i).HasValue)
                .OrderBy(i => log.PerfectRate(i)).DefaultIfEmpty(-1).First();
            var preferred = weakest switch
            {
                0 => ChartPattern.Jacks, 1 => ChartPattern.HoldFlicks, 2 => ChartPattern.Occupied, 4 => ChartPattern.Finale,
                _ => (ChartPattern)(day % 8)
            };
            var drills = charts.Where(c => c.Patterns.PracticeClip(preferred).HasValue).ToArray();
            if (drills.Length == 0) { preferred = ChartPattern.All; drills = charts; }
            var choices = drills.Where(c => c.Patterns.PracticeClip(preferred).HasValue)
                .OrderBy(c => Math.Abs(c.Item.Entry.Manifest.playLevel - level))
                .ThenBy(c => c.Item.ScoreKey, StringComparer.Ordinal).Take(3).ToArray();
            if (choices.Length > 0)
            {
                var chart = choices[day % choices.Length];
                var range = chart.Patterns.PracticeClip(preferred).Value;
                tasks.Add(new TaskItem { Label = SPECIAL_LABEL, Pattern = (int)preferred, Chart = chart.Item.ScoreKey, From = range.Start, To = range.End });
            }
            var installed = new HashSet<string>(charts.Select(c => c.Item.ScoreKey));
            var review = log.Problems().FirstOrDefault(p => !p.Latest.Mastered && installed.Contains(p.Chart));
            if (review.Latest != null)
                tasks.Add(new TaskItem { Label = REVIEW_LABEL, Chart = review.Chart, From = review.Latest.Start, To = review.Latest.End + .6 });
            var target = Targets(TrainingGoal.Fc).Concat(Targets(TrainingGoal.Ap))
                .Concat(_pool.OrderBy(c => Math.Abs(c.Level - level - 1))).FirstOrDefault(c => c.Item.ScoreKey != first);
            if (target != null) tasks.Add(new TaskItem { Label = FULL_CHART_LABEL, Chart = target.Item.ScoreKey });
            return tasks;
        }
    }
}
