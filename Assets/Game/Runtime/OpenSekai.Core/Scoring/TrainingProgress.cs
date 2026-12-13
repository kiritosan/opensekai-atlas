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

        private void Count(int index, NoteResult result)
        {
            Samples[index]++;
            if (result == NoteResult.Perfect) Perfects[index]++;
        }
    }

    public sealed class TrainingProgress
    {
        public const int HISTORY_LIMIT = 30;
        public List<Run> Recent { get; set; } = new();

        public sealed class Run
        {
            public string Chart { get; set; }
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

        public void Record(string chart, MistakeTimeline timeline)
        {
            Recent.Insert(0, new Run
            {
                Chart = chart,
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
