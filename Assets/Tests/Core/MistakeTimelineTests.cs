using System.Linq;
using NUnit.Framework;
using OpenSekai.Shared.Scoring;
using Sekai.Live;

namespace OpenSekai.Tests.Core
{
    public sealed class MistakeTimelineTests
    {
        [Test]
        public void DroppedHoldTicksKeepTheirMissCountWithoutOutrankingIndependentMisses()
        {
            var marks = new[]
            {
                new MistakeSample(7.9, NoteResult.Miss, 100, null, 17),
                new MistakeSample(1, NoteResult.Miss, 100, null, 17),
                new MistakeSample(2, NoteResult.Miss, 100, null, 17),
                new MistakeSample(8, NoteResult.Miss, 100, null, null),
                new MistakeSample(9, NoteResult.Miss, 100, null, null),
                new MistakeSample(16, NoteResult.Good, 50, 30f, null),
                new MistakeSample(24, NoteResult.Great, 15, 20f, null)
            };

            MistakeTimeline result = MistakeTimeline.Create(marks, 0, 30, 8f);

            Assert.That(result.Sections.Select(section => section.Start), Is.EqualTo(new[] { 8d, 0d, 16d }));
            Assert.That(result.Sections[1].Stats.Misses, Is.EqualTo(3));
            Assert.That(result.Heat.Sum(), Is.EqualTo(365));
        }

        [Test]
        public void PracticeComparisonIncludesOnlyJudgmentsInsideTheOriginalSection()
        {
            var marks = new[]
            {
                new MistakeSample(-2.5, NoteResult.Miss, 100, null, null),
                new MistakeSample(-2, NoteResult.Great, 15, -12, null),
                new MistakeSample(1, NoteResult.Perfect, 0, 8, null),
                new MistakeSample(2.5, NoteResult.Perfect, 0, 20, null),
                new MistakeSample(5.9, NoteResult.Miss, 100, null, null),
                new MistakeSample(6, NoteResult.Great, 15, 12, null)
            };

            MistakeTimeline result = MistakeTimeline.Create(marks, -2, 10, 8f);
            MistakeStats practice = MistakeTimeline.Summarize(marks, result.Sections[0], 8f);

            Assert.That(result.Sections[0].Start, Is.EqualTo(-2));
            Assert.That(result.Sections[0].End, Is.EqualTo(6));
            Assert.That(practice.Judgments, Is.EqualTo(4));
            Assert.That(practice.Misses, Is.EqualTo(1));
            Assert.That(practice.Greats, Is.EqualTo(1));
            Assert.That(practice.Early, Is.EqualTo(1));
            Assert.That(practice.Late, Is.EqualTo(1));
        }

        [Test]
        public void AnAllPerfectRunHasAnEmptyHeatmap()
        {
            var marks = new[] { new MistakeSample(1, NoteResult.Perfect, 0, 0, null) };

            MistakeTimeline result = MistakeTimeline.Create(marks, 0, 2, 8f);

            Assert.That(result.Sections, Is.Empty);
            Assert.That(result.Heat, Is.All.Zero);
        }
    }
}
