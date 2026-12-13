using System;
using System.Collections.Generic;
using System.Linq;
using Sekai.Live;

namespace OpenSekai.Shared.Scoring
{
    public sealed class SkillCounts
    {
        public const int AXES = 5;
        public int[] Samples { get; } = new int[AXES];
        public int[] Perfects { get; } = new int[AXES];

        internal void Add(MistakeSample sample, bool ending)
        {
            int axis = sample.Category switch
            {
                NoteCategory.Normal => 0,
                NoteCategory.Flick or NoteCategory.FrictionFlick => 1,
                NoteCategory.Long or NoteCategory.Connection or NoteCategory.Combo => 2,
                NoteCategory.Friction or NoteCategory.FrictionHide or NoteCategory.FrictionLong or NoteCategory.FrictionHideLong => 3,
                _ => -1
            };
            if (axis >= 0) Count(axis, sample.Result);
            if (ending) Count(4, sample.Result);
        }

        // Judge publication order can differ from chart time. Group simultaneous presses
        // before measuring successive movements or sustained runs.
        internal static SkillCounts Analyze(ReadOnlySpan<MistakeSample> samples, double start, double end)
        {
            var result = new SkillCounts();
            var notes = new List<MistakeSample>();
            foreach (var sample in samples)
                if (sample.Seconds >= start && sample.Seconds < end &&
                    sample.Category is NoteCategory.Normal or NoteCategory.Flick) notes.Add(sample);
            notes.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
            int run = 0, chain = 0, previous = -1;
            for (int i = 0; i < notes.Count;)
            {
                int next = i + 1;
                while (next < notes.Count && notes[next].Seconds - notes[i].Seconds <= .005) next++;
                double gap = i == 0 ? double.PositiveInfinity : notes[i].Seconds - notes[i - 1].Seconds;
                if (gap > .25) run = i;
                bool single = next == i + 1;
                if (!single || previous < 0 || gap > .18) chain = i;
                for (int j = i; j < next; j++)
                {
                    var note = notes[j];
                    if (i - chain >= 3) result.Count(0, note.Result);
                    if (next - i >= 3) result.Count(1, note.Result);
                    if (note.Seconds - notes[run].Seconds >= 8) result.Count(2, note.Result);
                    if (!single || previous < 0) continue;
                    double distance = Math.Abs(note.Lane - notes[previous].Lane);
                    if (gap <= .30 && distance >= 5) result.Count(3, note.Result);
                    if (gap <= .20 && distance <= .5) result.Count(4, note.Result);
                }
                previous = single ? i : -1;
                i = next;
            }
            return result;
        }

        private void Count(int index, NoteResult result)
        {
            Samples[index]++;
            if (result == NoteResult.Perfect) Perfects[index]++;
        }
    }

    public sealed class TrainingProgress
    {
        public const int HISTORY_LIMIT = 30;
        public int Sessions { get; set; }
        public int Masteries { get; set; }
        public DateTime FirstSession { get; set; }
        public DateTime FirstMastery { get; set; }
        public DateTime FirstPerfect { get; set; }

        public void CelebrateSession(DateTime day, bool perfect)
        {
            Sessions++;
            if (FirstSession == default) FirstSession = day.Date;
            if (perfect && FirstPerfect == default) FirstPerfect = day.Date;
        }

        public DateTime MasteryDay { get; set; }
        public int MasteredToday { get; set; }

        public void CountMastery(DateTime day)
        {
            if (MasteryDay != day.Date) MasteredToday = 0;
            MasteryDay = day.Date;
            MasteredToday++;
            Masteries++;
            if (FirstMastery == default) FirstMastery = day.Date;
        }

        public List<Run> Recent { get; set; } = new();

        public sealed class Run
        {
            public string Chart { get; set; }
            public int Level { get; set; }
            public int[] AdvancedSamples { get; set; }
            public int[] AdvancedPerfects { get; set; }
            public int TimingCount { get; set; }
            public int Fast { get; set; }
            public int Late { get; set; }
            public double Mean { get; set; }
            public double Spread { get; set; }
            public int[] Samples { get; set; }
            public int[] Perfects { get; set; }
            public List<Problem> Sections { get; set; }
        }

        public sealed class Problem
        {
            public double Start { get; set; }
            public double End { get; set; }
            public int Judgments { get; set; }
            public int Misses { get; set; }
            public double Accuracy { get; set; }
            public bool Mastered { get; set; }
        }

        public void Record(string chart, MistakeTimeline timeline, int level = 0, HitTimingSummary timing = null)
        {
            Recent.Insert(0, new Run
            {
                Chart = chart,
                Level = level,
                AdvancedSamples = timeline.Advanced.Samples,
                AdvancedPerfects = timeline.Advanced.Perfects,
                TimingCount = timing?.Count ?? 0,
                Mean = timing?.Mean ?? 0,
                Spread = timing?.StandardDeviation ?? 0,
                Fast = timing?.Early ?? 0,
                Late = timing?.Late ?? 0,
                Samples = timeline.Skills.Samples,
                Perfects = timeline.Skills.Perfects,
                Sections = timeline.Sections.Select(section => new Problem
                {
                    Start = section.Start, End = section.End, Judgments = section.Stats.Judgments,
                    Misses = section.Stats.Misses, Accuracy = section.Stats.Accuracy
                }).ToList()
            });
            if (Recent.Count > HISTORY_LIMIT) Recent.RemoveRange(HISTORY_LIMIT, Recent.Count - HISTORY_LIMIT);
        }

        // Equal weight per represented level so a long chart or repeated easy runs
        // cannot dominate the comparison. Ignore levels with very few observations.
        public IEnumerable<(int Games, int Hits, int Fast, int Late, double Mean, double Spread)> TimingTrend()
        {
            var runs = Recent.Where(r => r.TimingCount > 0).ToArray();
            for (int i = 0; i < runs.Length; i += 10)
            {
                var batch = runs.Skip(i).Take(10).ToArray();
                int hits = batch.Sum(r => r.TimingCount);
                double mean = batch.Sum(r => r.Mean * r.TimingCount) / hits;
                double variance = batch.Sum(r => (r.Spread * r.Spread + (r.Mean - mean) * (r.Mean - mean)) * r.TimingCount) / hits;
                yield return (batch.Length, hits, batch.Sum(r => r.Fast), batch.Sum(r => r.Late), mean, Math.Sqrt(variance));
            }
        }

        public double? AdvancedRate(int axis)
        {
            var levels = Recent.Where(r => r.Level > 0 && r.AdvancedSamples?.Length == SkillCounts.AXES
                && r.AdvancedPerfects?.Length == SkillCounts.AXES).GroupBy(r => r.Level)
                .Select(group => (N: group.Sum(r => r.AdvancedSamples[axis]), P: group.Sum(r => r.AdvancedPerfects[axis])))
                .Where(pair => pair.N >= 5).ToArray();
            return levels.Sum(pair => pair.N) < 20 ? null : levels.Average(pair => (double)pair.P / pair.N);
        }

        public double? PerfectRate(int axis)
        {
            int count = Recent.Sum(run => run.Samples[axis]);
            return count < 20 ? null : (double)Recent.Sum(run => run.Perfects[axis]) / count;
        }

        public IEnumerable<(string Chart, Problem Latest, int Times)> Problems() =>
            Recent.SelectMany(run => run.Sections.Select(problem => (run.Chart, Problem: problem)))
                .GroupBy(entry => (entry.Chart, Start: Math.Round(entry.Problem.Start, 3)))
                .Select(group => (group.Key.Chart, Latest: group.First().Problem, Times: group.Count()))
                .OrderBy(entry => entry.Latest.Mastered).ThenByDescending(entry => entry.Times)
                .ThenBy(entry => entry.Latest.Accuracy);
    }

    public sealed class AdaptivePractice
    {
        public const int MAX_PASSES = 12;
        private int _streak;
        private int _percent = 80;
        public double Rate => _percent / 100d;
        public int Streak => _streak;
        public double LastRate { get; private set; }
        public bool Passed { get; private set; }
        public double? LastAccuracy { get; private set; }
        public int Passes { get; private set; }
        public bool Mastered { get; private set; }
        public bool Finished => Mastered || Passes >= MAX_PASSES;

        public void Reset()
        {
            _percent = 80;
            _streak = Passes = 0;
            Mastered = false;
            Passed = false;
            LastRate = 0;
            LastAccuracy = null;
        }

        public void FinishPass(MistakeStats? stats, int expected)
        {
            if (Finished) return;
            Passes++;
            LastRate = Rate;
            LastAccuracy = stats?.Accuracy;
            Passed = stats is { } value && value.Judgments >= Math.Max(1, expected)
                && value.Misses == 0 && value.OtherErrors == 0 && value.Accuracy >= .95;
            _streak = Passed ? Math.Max(0, _streak) + 1 : Math.Min(0, _streak) - 1;
            if (_streak == -2)
            {
                _percent = Math.Max(60, _percent - 5);
                _streak = 0;
            }
            else if (_percent == 100) Mastered = _streak >= 3;
            else if (_streak >= 2)
            {
                _percent = Math.Min(100, _percent + 10);
                _streak = 0;
            }
        }
    }
}
