using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenSekai.Shared.Scoring;
using Sekai.Live;

namespace OpenSekai.Tests.Core
{
    public sealed class TrainingProgressTests
    {
        private static MistakeTimeline Sample() => MistakeTimeline.Create(new[]
        {
            new MistakeSample(1, NoteResult.Perfect, 0, null, null, NoteCategory.Normal),
            new MistakeSample(2, NoteResult.Miss, 100, null, null, NoteCategory.Normal),
            new MistakeSample(17, NoteResult.Perfect, 0, null, null, NoteCategory.Flick)
        }, 0, 20, 8);

        [Test]
        public void JournalGroupsRepeatedSectionsAndReopensAfterAnotherMistake()
        {
            var log = new TrainingProgress();
            log.Record("a", Sample());
            log.Record("b", Sample());
            log.Record("a", Sample());
            var top = log.Problems().First();
            Assert.That(top.Times, Is.EqualTo(2));
            top.Latest.Mastered = true;
            var copy = JsonConvert.DeserializeObject<TrainingProgress>(JsonConvert.SerializeObject(log));
            Assert.That(copy.Problems().Last().Latest.Mastered, Is.True);
            copy.Record("a", Sample());
            Assert.That(copy.Problems().First().Latest.Mastered, Is.False);
            Assert.That(copy.Problems().First().Times, Is.EqualTo(3));
        }

        [Test]
        public void RadarOmitsMissingDataAndCountsOnlyRecentSamples()
        {
            var log = new TrainingProgress();
            log.Record("a", Sample());
            Assert.That(log.PerfectRate(0), Is.Null);
            for (int i = 0; i < 30; i++) log.Record("b", Sample());
            Assert.That(log.Recent.Count, Is.EqualTo(30));
            Assert.That(log.Problems().Single().Chart, Is.EqualTo("b"));
            Assert.That(log.PerfectRate(0), Is.EqualTo(.5));
            Assert.That(log.PerfectRate(1), Is.EqualTo(1));
            Assert.That(log.PerfectRate(2), Is.Null);
            Assert.That(log.PerfectRate(4), Is.EqualTo(1));
        }

        [Test]
        public void MissingOrIncompletePassesNeverMasterAndRetriesReset()
        {
            var progress = new AdaptivePractice();
            var stats = MistakeTimeline.Summarize(new[] { new MistakeSample(1, NoteResult.Perfect, 0, null, null) },
                new MistakeSection(0, 8, default), 8);
            progress.FinishPass(stats, 2);
            progress.FinishPass(null, 2);
            Assert.That(progress.Rate, Is.EqualTo(.75));
            for (int i = 0; i < 10; i++) progress.FinishPass(stats, 2);
            Assert.That(progress.Finished, Is.True);
            Assert.That(progress.Mastered, Is.False);
            Assert.That(progress.Rate, Is.EqualTo(.6));
            progress.Reset();
            Assert.That(progress.Rate, Is.EqualTo(.8));
            Assert.That(progress.Passes, Is.Zero);
        }
    }
}
