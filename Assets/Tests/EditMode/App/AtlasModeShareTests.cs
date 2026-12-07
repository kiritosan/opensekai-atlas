using System;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;

namespace OpenSekai.Tests.EditMode
{
    public sealed class AtlasModeShareTests
    {
        [Test]
        public void SharedExpeditionKeepsThreeStagesAndOnlyTheRecoveryChoiceRestoresLife()
        {
            string[] songs = Enumerable.Range(0, 5).Select(i => "opensekai-chart:"
                + new string((char)('a' + i), 64) + "/" + new string('f', 64) + "/Song%20" + i + "/").ToArray();
            string code = "AtlasExpedition/1:" + JsonConvert.SerializeObject(new { week = "2026-12-07", songs });
            var route = ExpeditionRoute.Parse(code);
            var run = new ExpeditionRun(route);
            Assert.That(ExpeditionRoute.Parse("远征战报\r\nSong 0 → Song 2\r\n" + route.Share()).GetSong(2, 1).Title,
                Is.EqualTo("Song 4"));
            run.CompleteStage(0, 0, "Song 0", PlayResultKind.Completed, 600, 900000);
            run.CompleteStage(1, 1, "Song 2", PlayResultKind.Completed, 400, 800000);
            Assert.That(run.Life, Is.EqualTo(580));
            run.CompleteStage(1, 1, "duplicate", PlayResultKind.Completed, 990, 800000);
            Assert.That(run.TotalScore, Is.EqualTo(1700000));
            run.CompleteStage(2, 0, "Song 3", PlayResultKind.Failed, 0, 100000);
            Assert.That(run.Finished, Is.True);
            Assert.That(run.Cleared, Is.False);
            Assert.That(run.RouteTaken, Is.EqualTo("Song 0 → Song 2 → Song 3"));
        }

        [Test]
        public void RelatedPracticeMatchesTheTechniqueAndExcludesOriginalAndDuplicateCharts()
        {
            string chartHash = new string('a', 64);
            var original = PlayResult.FromLoadError("Original", false, "original", "fixture").WithMistakes(null, chartHash);
            var chord = ChartPatterns.Analyze(new[] { 2d, 2.001d, 2.002d }, new[] { 2d }, 0);
            var plain = ChartPatterns.Analyze(new[] { 2d }, new[] { 2d }, 0);
            AtlasChart Candidate(string path, char key, int level, ChartPatterns patterns) => new(
                new SongPackageItem(new SongPackage(path, new SongPackageManifest { playLevel = level }), DateTime.MinValue,
                    true, true, true, false, DateTimeOffset.MinValue, new string(key, 64)), patterns, 0d);

            var nearer = Candidate("near", 'b', 1, chord);
            var alternatives = new[]
            {
                Candidate("different-copy", 'a', 0, chord), Candidate("original", 'c', 0, chord),
                Candidate("same-level-tap", 'd', 0, plain), Candidate("far", 'e', 4, chord), nearer
            };
            var match = AtlasChartIndex.FindPracticeMatch(alternatives, original, ChartPattern.Chords);
            Assert.That(match?.Chart, Is.SameAs(nearer));
            Assert.That(match?.From, Is.EqualTo(2d));
            Assert.That(AtlasChartIndex.FindPracticeMatch(alternatives, original, ChartPattern.HoldFlicks), Is.Null);
        }

        [Test]
        public void GhostImportRoundTripsAndRejectsDifferentSampleLengths()
        {
            var original = new GhostReplay(new string('a', 64), 6, new[] { 0, 20 }, new[] { 0, 1 });
            string code = GhostReplayStore.Export(original);
            var copy = GhostReplayStore.Import(code);
            Assert.That(copy.Scores, Is.EqualTo(original.Scores));
            Assert.That(copy.Combos, Is.EqualTo(original.Combos));
            Assert.Throws<ArgumentException>(() => GhostReplayStore.Import(code.Replace("[0,1]", "[0]")));
        }
    }
}
