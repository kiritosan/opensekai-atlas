using System;
using System.Linq;
using NUnit.Framework;
using OpenSekai.Shared.Scoring;

namespace OpenSekai.Tests.Core
{
    public sealed class AtlasModesTests
    {
        [Test]
        public void SinglePressChainsStopAtChordsAndKeepTheirOwnRanges()
        {
            var notes = new[] { (1d, 1d), (1.1, 1d), (1.2, 1d), (1.3, 1d), (1.4, 1d), (1.4, 9d),
                (30d, 1d), (30.1, 9d), (30.2, 1d), (30.3, 9d), (30.4, 1d), (30.5, 9d) };
            var times = notes.Select(n => n.Item1);
            var result = ChartPatterns.Analyze(times, times, 0, positions: notes);
            Assert.That(result.Rank(ChartPattern.Jacks), Is.EqualTo(4));
            Assert.That(result.Rank(ChartPattern.Alternating), Is.EqualTo(6));
            Assert.That(result.PracticeClip(ChartPattern.Wide)?.Start, Is.EqualTo(30));
            Assert.That(result.PracticeClip(ChartPattern.Endurance), Is.Null);
        }

        [Test]
        public void SideDensityEnduranceAndOccupiedHandsProtectHoldHeads()
        {
            var notes = Enumerable.Range(0, 60).Select(i => (10 + i * .15, 2d)).ToArray();
            var times = notes.Select(n => n.Item1);
            var result = ChartPatterns.Analyze(times, times, 0, new[] { (5d, 11d), (8d, 12d) }, positions: notes);
            Assert.That(result.Rank(ChartPattern.Endurance), Is.EqualTo(60));
            Assert.That(result.PracticeClip(ChartPattern.Left)?.Start, Is.EqualTo(5));
            Assert.That(result.PracticeClip(ChartPattern.Right), Is.Null);
            Assert.That(result.PracticeClip(ChartPattern.Occupied)?.Start, Is.EqualTo(5));
            Assert.That(result.Rank(ChartPattern.Occupied), Is.EqualTo(7));
            Assert.That(result.PracticeClip(ChartPattern.Finale), Is.Null);
            var tail = ChartPatterns.Analyze(Array.Empty<double>(), new[] { 0d, 40, 41, 42, 43, 44, 45, 46, 47 }, 0);
            Assert.That(tail.PracticeClip(ChartPattern.Finale)?.Start, Is.EqualTo(40));
        }

        [Test]
        public void GhostSamplesShareTheSongClockAndRevealTheOvertake()
        {
            string key = new string('a', 64);
            var recorder = new GhostRecorder(2000);
            recorder.Record(0, 0, 0);
            recorder.Record(500, 100, 1);
            recorder.Record(1500, 500, 4);
            GhostReplay player = recorder.Finish(1990, 650, 5, key, 6);
            var rival = new GhostReplay(key, 6, new[] { 0, 200, 400, 600 }, new[] { 0, 2, 3, 4 });

            Assert.That(player.At(1000), Is.EqualTo((100, 1)));
            Assert.That(player.At(2500), Is.EqualTo((650, 5)));
            Assert.That(player.Compare(rival), Is.EqualTo((50, (long?)1500, 50, -300)));
            Assert.That(player.Matches(key, 7), Is.False);
        }

        [Test]
        public void GhostSectionsCountScoreGainsAndLeadChangesOnceAcrossBoundaries()
        {
            string key = new string('e', 64);
            var ownScores = new int[20];
            var rivalScores = new int[19];
            Array.Fill(ownScores, 100);
            Array.Fill(rivalScores, 50);
            ownScores[19] = 300;
            rivalScores[16] = 100;
            rivalScores[17] = 210;
            rivalScores[18] = 260;
            var player = new GhostReplay(key, 7, ownScores, new int[ownScores.Length]);
            var rival = new GhostReplay(key, 7, rivalScores, new int[rivalScores.Length]);

            GhostSection[] sections = player.CompareSections(rival);
            Assert.That(sections.Length, Is.EqualTo(2));
            Assert.That((sections[0].StartMs, sections[0].EndMs, sections[0].Gained, sections[0].OpponentGained),
                Is.EqualTo((0L, 8000L, 100, 100)));
            Assert.That(sections[0].TookLead || sections[0].LostLead, Is.False);
            Assert.That((sections[1].StartMs, sections[1].EndMs, sections[1].Delta), Is.EqualTo((8000L, 9500L, 40)));
            Assert.That(sections[1].TookLead && sections[1].LostLead, Is.True);
            Assert.That(sections[0].Delta + sections[1].Delta, Is.EqualTo(player.Compare(rival).FinalDelta));
            var incompatible = new GhostReplay(key, 6, rivalScores, new int[rivalScores.Length]);
            Assert.Throws<ArgumentException>(() => player.CompareSections(incompatible));
        }

        [Test]
        public void ReplaysRejectImpossibleScoreCurves()
        {
            string key = new string('b', 64);
            Assert.Throws<ArgumentException>(() => new GhostReplay(key, 6, new[] { 100, 90 }, new[] { 0, 1 }));
            Assert.Throws<ArgumentException>(() => new GhostReplay(key, 6, new[] { 0, 1000001 }, new[] { 0, 1 }));
        }

        [Test]
        public void PatternAnalysisFindsSimultaneousPressesAndADenseLateSegment()
        {
            var result = ChartPatterns.Analyze(new[] { 2.0, 2.002, 2.004, 5.0, 5.010 },
                new[] { 2.0, 15.0, 15.2, 17.0, 19.0, 20.0 }, 3);
            Assert.That(result.ThreeFingerChords, Is.EqualTo(1));
            Assert.That(result.HoldFlicks, Is.EqualTo(3));
            Assert.That(result.LateShare, Is.EqualTo(5d / 6));
            Assert.That(result.HighlightStart, Is.EqualTo(15d));
            Assert.That(result.HighlightEnd, Is.EqualTo(23d));
            Assert.That(result.HighlightNotes, Is.EqualTo(5));
        }

        [Test]
        public void SpecialtyClipsContainTheChosenChordAndBothEndsOfHoldFlicks()
        {
            double[] presses = { 40d, 40.002, 40.004, 41d, 41.002, 41.004 };
            var result = ChartPatterns.Analyze(presses,
                new[] { 1d, 1.1, 1.2, 1.3, 1.4, 1.5, 1.6, 1.7, 1.8, 40d, 41d, 50d, 61d }, 1,
                new[] { (48d, 51d), (50d, 61d) }, new[] { (50d, 61d) });
            Assert.That(result.PracticeClip(ChartPattern.All)?.Start, Is.EqualTo(1d));
            Assert.That(result.PracticeClip(ChartPattern.Chords)?.Start, Is.EqualTo(40d));
            Assert.That(result.PracticeClip(ChartPattern.Chords)?.End, Is.GreaterThan(41.004d));
            Assert.That(result.PracticeClip(ChartPattern.HoldFlicks)?.Start, Is.EqualTo(48d));
            Assert.That(result.PracticeClip(ChartPattern.HoldFlicks)?.End, Is.GreaterThan(61d));
            Assert.That(result.PracticeClip(ChartPattern.LateBurst), Is.Null);
        }

        [Test]
        public void LateBurstRequiresLocalDensityAndIncludesCrossingHold()
        {
            var uniform = ChartPatterns.Analyze(Array.Empty<double>(),
                new[] { 0d, 4, 8, 12, 16, 20, 24, 28, 32, 35 }, 0);
            Assert.That(uniform.PracticeClip(ChartPattern.LateBurst), Is.Null);
            var burst = ChartPatterns.Analyze(Array.Empty<double>(),
                new[] { 0d, 1, 2, 3, 4, 5, 6, 7, 30, 31, 32, 33, 34, 60 }, 0, new[] { (28d, 32d) });
            Assert.That(burst.DurationSeconds, Is.EqualTo(60));
            Assert.That(burst.NotesPerSecond, Is.EqualTo(14d / 60));
            Assert.That(burst.HighlightStart, Is.Zero);
            Assert.That(burst.PracticeClip(ChartPattern.LateBurst)?.Start, Is.EqualTo(28));
            Assert.That(burst.Rank(ChartPattern.LateBurst), Is.EqualTo(4));
        }

        [Test]
        public void ClusteredChordsOutrankMoreScatteredChords()
        {
            var sparse = ChartPatterns.Analyze(new[] { 1d, 1, 1, 11, 11, 11, 21, 21, 21 }, new[] { 1d, 11, 21 }, 0);
            var dense = ChartPatterns.Analyze(new[] { 1d, 1, 1, 2, 2, 2 }, new[] { 1d, 2 }, 0);
            Assert.That(dense.Rank(ChartPattern.Chords), Is.GreaterThan(sparse.Rank(ChartPattern.Chords)));
            Assert.That(sparse.ThreeFingerChords, Is.EqualTo(3));
        }

        [Test]
        public void DenseSegmentIncludesEarlierHeadsWhenOverlappingHoldsCrossItsStart()
        {
            var result = ChartPatterns.Analyze(Array.Empty<double>(),
                new[] { 3.2018, 10.1004, 16d, 17d, 18d, 20d, 22d, 23d }, 0,
                new[] { (3.2018, 10.101), (1d, 2d), (10.1004, 16d) });

            Assert.That(result.HighlightStart, Is.EqualTo(3.201));
            Assert.That(result.HighlightEnd, Is.EqualTo(24d));
            Assert.That(result.HighlightNotes, Is.EqualTo(6));
        }
    }
}
