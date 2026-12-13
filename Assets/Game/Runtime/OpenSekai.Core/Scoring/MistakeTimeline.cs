using System;
using System.Collections.Generic;
using Sekai.Live;

namespace OpenSekai.Shared.Scoring
{
    public readonly struct MistakeSample
    {
        public MistakeSample(double seconds, NoteResult result, int lossWeight, float? offsetMs, int? missedHold, NoteCategory category = NoteCategory.Error, float lane = float.NaN)
        {
            Seconds = seconds;
            Result = result;
            LossWeight = lossWeight;
            OffsetMs = offsetMs;
            MissedHold = missedHold;
            Category = category;
            Lane = lane;
        }

        public double Seconds { get; }
        public NoteResult Result { get; }
        public int LossWeight { get; }
        public float? OffsetMs { get; }
        public int? MissedHold { get; }
        public NoteCategory Category { get; }
        public float Lane { get; }
    }

    public struct MistakeStats
    {
        public int Judgments { get; private set; }
        public int Misses { get; private set; }
        public int Greats { get; private set; }
        public int Early { get; private set; }
        public int Late { get; private set; }
        public int OtherErrors { get; private set; }
        private long _lossWeight;
        public double Accuracy => Judgments == 0 ? 0d : 1d - _lossWeight / (100d * Judgments);

        internal void Add(MistakeSample sample, float onTimeMs)
        {
            Judgments++;
            _lossWeight += sample.LossWeight;
            if (sample.Result == NoteResult.Miss) Misses++;
            if (sample.Result == NoteResult.Great) Greats++;
            if (sample.OffsetMs < -onTimeMs) Early++;
            if (sample.OffsetMs > onTimeMs) Late++;
            if (sample.Result is NoteResult.Good or NoteResult.Bad) OtherErrors++;
        }
    }

    public readonly struct MistakeSection
    {
        public MistakeSection(double start, double end, MistakeStats stats)
        {
            Start = start;
            End = end;
            Stats = stats;
        }

        public double Start { get; }
        public double End { get; }
        public MistakeStats Stats { get; }
    }

    public sealed class MistakeTimeline
    {
        public SkillCounts Advanced { get; private set; }
        public SkillCounts Skills { get; private set; }
        public const int MAX_SECTIONS = 3;
        public const int HEAT_CELLS = 24;
        private const double SECTION_SECONDS = 8d;

        private MistakeTimeline(double start, double end, int[] heat, MistakeSection[] sections)
        {
            Start = start;
            End = end;
            Heat = Array.AsReadOnly(heat);
            Sections = Array.AsReadOnly(sections);
        }

        public double Start { get; }
        public double End { get; }
        public IReadOnlyList<int> Heat { get; }
        public IReadOnlyList<MistakeSection> Sections { get; }

        public static MistakeTimeline Create(ReadOnlySpan<MistakeSample> samples, double start, double end, float onTimeMs)
        {
            if (samples.IsEmpty || !(end > start)) return null;

            var skills = new SkillCounts();
            var heat = new int[HEAT_CELLS];
            var stats = new MistakeStats[(int)Math.Ceiling((end - start) / SECTION_SECONDS)];
            var weights = new int[stats.Length];
            var held = new Dictionary<(int Section, int Hold), int>();
            foreach (MistakeSample sample in samples)
            {
                if (sample.Seconds < start || sample.Seconds >= end) continue;
                double elapsed = sample.Seconds - start;
                skills.Add(sample, elapsed >= (end - start) * .75);
                int section = (int)(elapsed / SECTION_SECONDS);
                stats[section].Add(sample, onTimeMs);
                if (sample.LossWeight == 0) continue;

                // A dropped hold can publish many Misses in a row. Preserve their actual
                // statistics, but rank a chain's interior points as one mistake per section.
                int weight = sample.LossWeight;
                if (sample.MissedHold is int hold)
                {
                    var key = (section, hold);
                    held.TryGetValue(key, out int previous);
                    weight = Math.Max(0, weight - previous);
                    if (weight > 0) held[key] = sample.LossWeight;
                }
                weights[section] += weight;
                int cell = Math.Min(HEAT_CELLS - 1, (int)(elapsed / (end - start) * HEAT_CELLS));
                heat[cell] += weight;
            }

            var sections = new List<MistakeSection>(MAX_SECTIONS);
            for (int i = 0; i < MAX_SECTIONS; i++)
            {
                int best = 0;
                for (int section = 1; section < weights.Length; section++)
                    if (weights[section] > weights[best]) best = section;
                if (weights[best] == 0) break;
                double from = start + best * SECTION_SECONDS;
                sections.Add(new MistakeSection(from, Math.Min(end, from + SECTION_SECONDS), stats[best]));
                weights[best] = 0;
            }
            return new MistakeTimeline(start, end, heat, sections.ToArray()) { Skills = skills, Advanced = SkillCounts.Analyze(samples, start, end) };
        }

        public static MistakeStats Summarize(ReadOnlySpan<MistakeSample> samples, MistakeSection section, float onTimeMs)
        {
            var stats = new MistakeStats();
            foreach (MistakeSample sample in samples)
                if (sample.Seconds >= section.Start && sample.Seconds < section.End) stats.Add(sample, onTimeMs);
            return stats;
        }
    }
}
