using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Charts;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Tests.EditMode.Live;
using Sekai;
using Sekai.Live;

namespace OpenSekai.Tests.EditMode
{
    public sealed class DjModeTests
    {
        private LiveHarness _harness;

        [SetUp]
        public void SetUp() => _harness = new LiveHarness();

        [TearDown]
        public void TearDown() => _harness.Dispose();

        private DjArrangement Load(string fixture, int keys)
        {
            var entry = SongPackageStorage.LoadEntry(Path.GetFullPath("Tools/fixtures/" + fixture));
            var score = RuntimeChartLoader.Load(entry, ResourceCatalog.LiveBundleConfig.Load()).Score;
            var chart = DjConverter.Convert(score, keys);
            _harness.Arrange(score, auto: true);
            _harness.Step(0, 10);
            return chart;
        }

        [TestCase(2, 68)]
        [TestCase(4, 93)]
        public void BaselineEveryCueScoresExactlyOnce(int keys, int expected)
        {
            var chart = Load("baseline_tap", keys);
            Assert.That(chart.Notes.Count, Is.EqualTo(expected));
            var run = new DjRun(chart);
            var through = new double[keys + 1];
            foreach (var n in chart.Notes)
            {
                Assert.That(run.Strike(n.Lane, n.Start), Is.True);
                Assert.That(run.Strike(n.Lane, n.Start), Is.False);
                through[n.Lane] = n.End;
                run.Advance(n.Start, through, false);
            }
            run.Advance(double.MaxValue, through, false);
            Assert.That(run.Score, Is.EqualTo(1000000));
            Assert.That(run.MaxCombo, Is.EqualTo(expected));
        }

        [TestCase(2)]
        [TestCase(4)]
        public void DenseChartKeepsHoldsClearAndAutoSurvivesSkippedFrames(int keys)
        {
            var chart = Load("test16", keys);
            Assert.That(chart.Notes.Any(n => n.Lane == keys), Is.True);
            Assert.That(chart.Notes.Any(n => n.End > n.Start), Is.True);
            foreach (var lane in chart.Notes.GroupBy(n => n.Lane))
            {
                Assert.That(lane.Key, Is.InRange(0, keys));
                double end = double.NegativeInfinity;
                foreach (var note in lane)
                {
                    Assert.That(note.Start, Is.GreaterThan(end));
                    end = note.End;
                }
            }
            var run = new DjRun(chart);
            run.Advance(chart.Notes.Max(n => n.End) + 1, null, true);
            run.Advance(double.MaxValue, null, true);
            Assert.That(run.Judged, Is.EqualTo(chart.Notes.Count));
            Assert.That(run.Score, Is.EqualTo(1000000));
        }

        [Test]
        public void DroppedHoldCannotScoreAgain()
        {
            var chart = Load("test16", 4);
            int index = chart.Notes.ToList().FindIndex(n => n.End > n.Start);
            var hold = chart.Notes[index];
            var run = new DjRun(chart);
            var through = Enumerable.Repeat(hold.Start, 5).ToArray();
            Assert.That(run.Strike(hold.Lane, hold.Start), Is.True);
            run.Advance(hold.Start + .1, through, false);
            Assert.That(run.State(index), Is.EqualTo(DjGrade.Miss));
            run.Advance(double.MaxValue, through, false);
            Assert.That(run.Count(DjGrade.Miss), Is.EqualTo(chart.Notes.Count));
        }

        [Test]
        public void RadioIsStableAndIgnoresMissingAudioAndDuplicateCharts()
        {
            var entry = SongPackageStorage.LoadEntry(Path.GetFullPath("Tools/fixtures/baseline_tap"));
            var items = new[] { "a", "b", "a", "c", "d", "missing" }.Select(id =>
                new SongPackageItem(entry, default, true, true, id != "missing", false, default, id)).ToArray();
            var day = new DateTime(2026, 12, 22);
            var ids = DjSession.Programme(items, day).Select(item => item.ScoreKey).ToArray();
            Assert.That(ids.Distinct().Count(), Is.EqualTo(3));
            Assert.That(ids, Does.Not.Contain("missing"));
            Assert.That(DjSession.Programme(items.Reverse(), day).Select(item => item.ScoreKey), Is.EqualTo(ids));
        }
    }
}
