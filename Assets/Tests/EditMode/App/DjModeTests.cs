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
using UnityEngine;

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

        [Test]
        public void SplitKeysReachBottomAndReserveThumbGapAndPause()
        {
            var map = new DjTouchLayout(4, true);
            Assert.That(map.Mode, Is.EqualTo(DjTouchMode.Split));
            for (int i = 0; i < 4; i++)
            {
                Assert.That(map.Zone(i).width, Is.EqualTo(.14f).Within(.001));
                Assert.That(map.Lane(new Vector2(map.Center(i).x, .01f)), Is.EqualTo(i));
            }
            Assert.That(map.Lane(new Vector2(.5f, .1f)), Is.EqualTo(4));
            Assert.That(map.Lane(new Vector2(.86f, .89f)), Is.EqualTo(-1));
            Assert.That(map.Lane(new Vector2(.965f, .94f)), Is.EqualTo(-1));
        }

        [TestCase(2)]
        [TestCase(4)]
        public void TouchModesKeepAllTargetsDistinct(int keys)
        {
            var map = new DjTouchLayout(keys, false);
            if (keys == 2) Assert.That(map.Mode, Is.EqualTo(DjTouchMode.Original));
            foreach (var mode in new[] { DjTouchMode.Wide, DjTouchMode.Split, DjTouchMode.Full, DjTouchMode.Original })
            {
                map.Mode = mode;
                for (int i = 0; i < keys; i++) Assert.That(map.Lane(map.Center(i)), Is.EqualTo(i));
                if (mode == DjTouchMode.Original) Assert.That(map.Lane(new Vector2(.5f, .1f)), Is.EqualTo(keys));
                if (mode == DjTouchMode.Full)
                    for (int i = 0; i < 100; i++)
                        Assert.That(map.Lane(new Vector2((i + .5f) / 100, .03f)), Is.EqualTo(i * keys / 100));
            }
        }

        [Test]
        public void CalibrationKeepsFingerHeightsAndRejectsOverlappingHands()
        {
            var map = new DjTouchLayout(4, true);
            var points = new[] { new Vector2(.12f, .22f), new Vector2(.24f, .15f),
                new Vector2(.69f, .13f), new Vector2(.82f, .21f) };
            Assert.That(map.Calibrate(points));
            Assert.That(map.Mode, Is.EqualTo(DjTouchMode.Custom));
            for (int i = 0; i < 4; i++)
            {
                Assert.That(map.Center(i), Is.EqualTo(points[i]));
                Assert.That(map.Lane(points[i]), Is.EqualTo(i));
            }
            Assert.That(map.Lane(new Vector2(.48f, .12f)), Is.EqualTo(4));
            points[1] = points[0];
            Assert.That(!map.Calibrate(points));
            Assert.That(map.Center(1).x, Is.EqualTo(.24f));
        }

        [TestCase(0.0, DjGrade.Perfect)]
        [TestCase(0.065, DjGrade.Great)]
        [TestCase(0.105, DjGrade.Good)]
        public void ImpactUsesCurrentHeadGrade(double offset, DjGrade expected)
        {
            var chart = Load("baseline_tap", 4);
            var note = chart.Notes[0];
            var run = new DjRun(chart);
            Assert.That(run.Strike(note.Lane, note.Start + offset), Is.True);
            Assert.That(run.LastStrike, Is.EqualTo(expected));
            Assert.That(run.Strike(note.Lane, note.Start + offset + .001), Is.False);
            Assert.That(run.LastStrike, Is.EqualTo(expected));
        }

        [Test]
        public void FrameMarginsExtendOutsideKeysButNeverMoveDeckBoundary()
        {
            foreach (var deck in new[] { DjDeck.Left, DjDeck.Right })
            {
                var layout = new DjLayout(deck, 35, true);
                Assert.That(layout.Lane(layout.Left + .001f, 4), Is.Zero);
                Assert.That(layout.Lane(layout.Right - .001f, 4), Is.EqualTo(3));
                Assert.That(layout.Lane(layout.Center(0), 4), Is.EqualTo(4));
                for (int i = 0; i < 4; i++)
                    Assert.That(layout.Lane(layout.KeyLeft + layout.KeyWidth * (i + .5f) / 4, 4), Is.EqualTo(i));
            }
        }

        [Test]
        public void MixHudKeepsScoreWidthAndIndependentTimingFade()
        {
            var digits = new char[7];
            DjSession.ScoreDigits(89694, digits);
            Assert.That(new string(digits), Is.EqualTo("0089694"));
            DjSession.ScoreDigits(1000000, digits);
            Assert.That(new string(digits), Is.EqualTo("1000000"));
            Assert.That(DjSession.HintAlpha(-1), Is.Zero);
            Assert.That(DjSession.HintAlpha(5d / 6), Is.EqualTo(1));
            Assert.That(DjSession.HintAlpha(11d / 12), Is.EqualTo(.5f).Within(.001f));
            Assert.That(DjSession.HintAlpha(1), Is.Zero);
        }

        [Test]
        public void OnlyRecentScratchExitCanCarryAKeyPose()
        {
            Assert.That(DjActor.CanQueue(4, .07f));
            Assert.That(!DjActor.CanQueue(4, .08f));
            Assert.That(!DjActor.CanQueue(3, .02f));
            Assert.That(!DjActor.CanQueue(1, float.PositiveInfinity));
        }

        [Test]
        public void IncompleteButtonExtensionIsRejected()
        {
            var files = new System.Collections.Generic.Dictionary<string, string>();
            for (int i = 0; i < 34; i++) files.Add(i.ToString(), "invalid");
            Assert.That(Assert.Throws<InvalidDataException>(() => DjRigFiles.Validate(files)).Message,
                Is.EqualTo("dj-rig/buttons/0.png"));
        }

        [Test]
        public void MixKeySinksOnStrikeAndReturnsGraduallyAfterHold()
        {
            Assert.That(DjKeyArt.Press(0, float.PositiveInfinity, false, .016f), Is.Zero);
            Assert.That(DjKeyArt.Press(0, 0, false, .016f), Is.EqualTo(1));
            float held = DjKeyArt.Press(0, 2, true, .016f);
            Assert.That(held, Is.InRange(.5f, .8f));
            float release = DjKeyArt.Press(held, 2, false, .016f);
            Assert.That(release, Is.GreaterThan(0).And.LessThan(held));
            Assert.That(DjKeyArt.Press(release, 2, false, .2f), Is.Zero);
        }

        [Test]
        public void ChoreographyAllowsOneBeatOfLeadInAndNeverRestsAcrossAHold()
        {
            DjSection Section(bool started, double tail, double gap, float energy = 0, bool peak = false) =>
                DjStageRhythm.Classify(started, false, tail, gap, 120, energy, peak);
            Assert.That(Section(false, 0, 1), Is.EqualTo(DjSection.Ready));
            Assert.That(Section(false, 0, .5), Is.EqualTo(DjSection.Playing));
            Assert.That(Section(true, -1, 4), Is.EqualTo(DjSection.Playing));
            Assert.That(Section(true, .5, 1.5), Is.EqualTo(DjSection.Break));
            Assert.That(Section(true, 2, .5), Is.EqualTo(DjSection.Playing));
            Assert.That(Section(true, .2, .1, .8f), Is.EqualTo(DjSection.Peak));
            Assert.That(Section(true, .2, .1, .5f, true), Is.EqualTo(DjSection.Peak));
            Assert.That(Section(true, .2, .1, .5f), Is.EqualTo(DjSection.Playing));
        }

        [Test]
        public void ChoreographyEndsAfterTheLastTailAndResetsOnRewind()
        {
            var chart = Load("baseline_tap", 4);
            var clock = new DjSoloClock();
            var rhythm = new DjStageRhythm();
            double end = chart.Notes.Max(n => n.End);
            clock.ShowLeft(end, null);
            rhythm.Advance(chart, end, clock, 0);
            Assert.That(rhythm.Section, Is.EqualTo(DjSection.Outro));
            clock.ShowLeft(-2, null);
            rhythm.Advance(chart, -2, clock, 0);
            Assert.That(rhythm.Section, Is.EqualTo(DjSection.Ready));
            Assert.That(DjPerformance.Finale(true, 95), Is.EqualTo("Fever"));
            Assert.That(DjPerformance.Finale(false, 90), Is.EqualTo("_fever"));
            Assert.That(DjPerformance.Finale(false, 89), Is.EqualTo("_neutral"));
        }

        [Test]
        public void SoloHandoffOnlyRunsAtPhraseBoundaries()
        {
            Assert.That(DjPerformance.Handoff(0, 120), Is.Zero);
            Assert.That(DjPerformance.Handoff(7.5, 120), Is.Zero);
            Assert.That(DjPerformance.Handoff(7.865, 120), Is.EqualTo(-.5f).Within(.001));
            Assert.That(DjPerformance.Handoff(8, 120), Is.EqualTo(1));
            Assert.That(DjPerformance.Handoff(16.2025, 180), Is.EqualTo(.5f).Within(.001));
            Assert.That(DjPerformance.Handoff(16.5, 180), Is.Zero);
        }

        [Test]
        public void RepeatedKeysAlternatePoseSetsAndBothScratchDirectionsHaveBeatClips()
        {
            int pose = -1;
            for (int i = 0; i < 32; i++)
            {
                int next = DjActor.NextPose(pose, i / 8, true);
                Assert.That(next, Is.InRange(0, 5));
                if (pose >= 0) Assert.That(next / 3, Is.Not.EqualTo(pose / 3));
                pose = next;
            }
            Assert.That(DjPerformance.ScratchClip(-1, true, true), Is.EqualTo("Scratch_Big_L_Beat"));
            Assert.That(DjPerformance.ScratchClip(1, false, true), Is.EqualTo("Scratch_Small_R_Beat"));
        }

        [Test]
        public void ActorKeyDurationFollowsTempoWithinReadableBounds()
        {
            Assert.That(DjActor.KeyDuration(60), Is.EqualTo(.45f));
            Assert.That(DjActor.KeyDuration(120), Is.EqualTo(.4f).Within(.001f));
            Assert.That(DjActor.KeyDuration(240), Is.EqualTo(.24f));
        }

        [Test]
        public void FasterScratchSamplesIncreaseReachAndResetAfterAGap()
        {
            DjStroke stroke = default;
            stroke.Advance(1, 1);
            stroke.Advance(1.12, .28f);
            float slow = stroke.Speed;
            stroke.Advance(1.14, .28f);
            Assert.That(stroke.Speed, Is.GreaterThan(slow));
            stroke.Advance(1.16, -1);
            Assert.That(stroke.Start && stroke.Speed > .52f);
            stroke.Advance(2, 1);
            Assert.That(stroke.Speed, Is.EqualTo(.4f));
        }

        [TestCase(0f)]
        [TestCase(1f)]
        [TestCase(435f)]
        public void HoldStreamClipsToTheRemainingBody(float length)
        {
            using var mesh = new UnityEngine.UI.VertexHelper();
            var r = new Rect(-800, -400, 1600, 800);
            DjMixEffects.Stream(mesh, r, new Vector2(800, 220), 100, length, .72f, 1);
            Assert.That(mesh.currentVertCount > 0, Is.EqualTo(length > 0));
            var vertex = new UIVertex();
            for (int i = 0; i < mesh.currentVertCount; i++)
            {
                mesh.PopulateUIVertex(ref vertex, i);
                Assert.That(vertex.position.x, Is.InRange(-47.001f, 47.001f));
                Assert.That(vertex.position.y, Is.InRange(-180.001f, -179.999f + length));
            }
        }

        [Test]
        public void ScratchMotionSharesStartsReversalsAndStops()
        {
            DjStroke stroke = default;
            stroke.Advance(0, -1);
            Assert.That(stroke.Start && stroke.Pose && !stroke.Loop);
            stroke.Advance(.12, -.2f);
            Assert.That(!stroke.Start && !stroke.Pose && stroke.Loop);
            stroke.Advance(.13, 1);
            Assert.That(stroke.Start && stroke.Pose && stroke.Direction == 1);
            stroke.Release();
            stroke.Advance(.14, 0);
            Assert.That(stroke.Stop, Is.EqualTo(1));
            stroke.Advance(.15, .3f);
            Assert.That(stroke.Start && stroke.Pose);
            stroke.Advance(.31, 0);
            Assert.That(stroke.Stop, Is.EqualTo(1));
            stroke.Advance(.32, 0);
            Assert.That(stroke.Stop, Is.Zero);
        }

        [Test]
        public void PinkFlashContractsBeforeTheBlueAfterglow()
        {
            Assert.That(DjParticleCanvas.FlashScale(1f / 60), Is.EqualTo(1));
            Assert.That(DjParticleCanvas.FlashScale(3f / 60), Is.InRange(.5f, .7f));
            Assert.That(DjParticleCanvas.FlashScale(5f / 60), Is.LessThan(.03f));
            Assert.That(DjParticleCanvas.FlashScale(.2f), Is.Zero);
        }

        [Test]
        public void ParticleCurvePreservesSlopesAndScale()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write((byte)2);
            writer.Write(2f);
            foreach (float t in new[] { 0f, 1f })
            {
                writer.Write(t);
                writer.Write(t);
                writer.Write(0f);
                writer.Write(0f);
                writer.Write(0f);
                writer.Write(0f);
                writer.Write((byte)0);
            }
            stream.Position = 0;
            using var reader = new BinaryReader(stream);
            var curve = DjParticleRecipe.Curve(reader);
            Assert.That(curve.Evaluate(.25f), Is.EqualTo(.3125f).Within(.001f));
            Assert.That(curve.Evaluate(1), Is.EqualTo(2));
        }

        [Test]
        public void RejectUnknownEffectRecipeBeforeDecoding()
        {
            var files = new System.Collections.Generic.Dictionary<string, string>();
            files.Add("dj-rig/fx/layers.bin", "unknown");
            for (int i = 0; i < 30; i++) files.Add(i.ToString(), "unknown");
            Assert.That(Assert.Throws<InvalidDataException>(() => DjRigFiles.Validate(files)).Message,
                Is.EqualTo("dj-rig/fx/layers.bin"));
        }

        [Test]
        public void ClearBannerClampsToVisibleFrames()
        {
            Assert.That(DjSession.BannerFrame(-1).y, Is.EqualTo(15 / 16f));
            Assert.That(DjSession.BannerFrame(3).x, Is.EqualTo(.75f));
            Assert.That(DjSession.BannerFrame(61), Is.EqualTo(new Rect(0, 0, .25f, 1 / 16f)));
        }

        [TestCase(2, true)]
        [TestCase(4, true)]
        [TestCase(4, false)]
        public void MixForegroundCoversBothSidesOfLineAndFinishesHold(int keys, bool completed)
        {
            var chart = Load("baseline_tap", keys);
            var run = new DjRun(chart);
            int index = Enumerable.Range(0, chart.Notes.Count).First(i =>
                chart.Notes[i].Lane < keys && chart.Notes[i].End > chart.Notes[i].Start);
            var note = chart.Notes[index];
            var root = new GameObject("Highway", typeof(RectTransform));
            try
            {
                var rect = (RectTransform)root.transform;
                rect.sizeDelta = new Vector2(1600, 800);
                var layout = new DjLayout(DjDeck.Mix, 25);
                double[] hits = Enumerable.Repeat(double.NegativeInfinity, 5).ToArray();
                var body = DjOverlay.Create(rect, "Body", Texture2D.whiteTexture);
                var effects = DjMixEffects.Create(rect, layout, keys, hits);
                Assert.That(effects.transform.GetSiblingIndex(), Is.GreaterThan(body.transform.GetSiblingIndex()));
                Assert.That(effects.raycastTarget, Is.False);
                using var mesh = new UnityEngine.UI.VertexHelper();
                var draw = typeof(DjMixEffects).GetMethod("OnPopulateMesh",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                    null, new[] { typeof(UnityEngine.UI.VertexHelper) }, null);
                void Render(double now)
                {
                    effects.Draw(run, now);
                    draw.Invoke(effects, new object[] { mesh });
                }
                hits[note.Lane] = 1;
                Render(1);
                var v = new UIVertex();
                bool above = false, below = false;
                for (int i = 0; i < mesh.currentVertCount; i++)
                {
                    mesh.PopulateUIVertex(ref v, i);
                    float dy = v.position.y - rect.rect.yMin - layout.Line * rect.rect.height;
                    above |= dy > 20;
                    below |= dy < -20;
                }
                Assert.That(above && below, Is.True);
                run.Advance(note.Start, null, true);
                effects.Hold(note.Lane, index, run, 1);
                Render(1.5);
                Assert.That(mesh.currentVertCount, Is.Positive);
                var through = Enumerable.Repeat(double.NegativeInfinity, keys + 1).ToArray();
                run.Advance(note.End, through, completed);
                Render(2);
                if (completed) Assert.That(mesh.currentVertCount, Is.GreaterThan(8));
                else Assert.That(mesh.currentVertCount, Is.EqualTo(8));
                mesh.PopulateUIVertex(ref v, 0);
                if (!completed) Assert.That(v.color.r, Is.GreaterThan(v.color.g));
                Render(2.2);
                Assert.That(mesh.currentVertCount, Is.Zero);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase(1024, 768)]
        [TestCase(1815, 1109)]
        [TestCase(2400, 1080)]
        public void ResultCropKeepsLegSeamsBelowWindow(float width, float height)
        {
            float window = height * .834f;
            float bottom = DjPortrait.RESULT_TOP - window / DjPortrait.ResultScale(width, window);
            Assert.That(bottom, Is.GreaterThan(950));
            Assert.That(DjPortrait.RESULT_TOP, Is.GreaterThanOrEqualTo(3900));
        }

        [TestCase(-.065, 1, 0, 80)]
        [TestCase(.1, 0, 1, 50)]
        [TestCase(0, 0, 0, 100)]
        public void ReportTimingWithoutChangingGrades(double delta, int fast, int slow, int rate)
        {
            var chart = Load("baseline_tap", 4);
            var run = new DjRun(chart);
            var note = chart.Notes[0];
            Assert.That(run.Strike(note.Lane, note.Start + delta), Is.True);
            Assert.That(run.Fast, Is.EqualTo(fast));
            Assert.That(run.Slow, Is.EqualTo(slow));
            Assert.That(run.Rate, Is.EqualTo(rate));
        }

        [TestCase(970000, 0, "body_full_loop", "face_full")]
        [TestCase(950000, 1, "body_S_loop", "face_S")]
        [TestCase(900000, 2, "body_ABC_loop", "face_A")]
        [TestCase(800000, 3, "body_ABC_loop", "face_BC")]
        [TestCase(700000, 5, "body_ABC_loop", "face_BC")]
        [TestCase(0, 0, "body_DE_loop", "face_DE")]
        public void SelectResultMotion(int score, int misses, string loop, string face)
        {
            var result = DjPortrait.Grade(score, misses);
            Assert.That(result.Loop, Is.EqualTo(loop));
            Assert.That(result.Face, Is.EqualTo(face));
        }

        [Test]
        public void LiveScratchReversesBothActorsAndSwapsTheLead()
        {
            Assert.That(DjPerformance.ScratchPair(-1), Is.EqualTo(("Scratch_Big_L", "Scratch_Small_L")));
            Assert.That(DjPerformance.ScratchPair(1), Is.EqualTo(("Scratch_Small_R", "Scratch_Big_R")));
        }

        [Test]
        public void RejectIncompleteOrUnknownRigBeforeSkeletonParsing()
        {
            var files = new System.Collections.Generic.Dictionary<string, string>();
            Assert.Throws<InvalidDataException>(() => DjRigFiles.Validate(files));
            for (int i = 0; i < 11; i++) files.Add("dj-rig/" + i, "unknown");
            Assert.Throws<InvalidDataException>(() => DjRigFiles.Validate(files));
        }

        [Test]
        public void AllLayoutsAcceptScratchGesturesFromEveryKey()
        {
            foreach (var deck in new[] { DjDeck.Mix, DjDeck.Left, DjDeck.Right })
            foreach (int keys in new[] { 2, 4 })
            {
                var layout = new DjLayout(deck, 35);
                Assert.That(layout.AcceptsScratch(keys, keys), Is.True);
                for (int lane = 0; lane < keys; lane++)
                    Assert.That(layout.AcceptsScratch(lane, keys), Is.True);
            }
        }

        [Test]
        public void MixKeepsScratchBelowTheKeysAndCenteredOnAllWidths()
        {
            foreach (int keys in new[] { 2, 4 })
            foreach (int width in new[] { 25, 45 })
            {
                var layout = new DjLayout(DjDeck.Mix, width, true);
                Assert.That(layout.Center(0), Is.EqualTo(.5f));
                Assert.That(layout.DiscY, Is.LessThan(0));
                Assert.That(layout.Lane(.5f, keys, .15f), Is.EqualTo(keys));
                Assert.That(layout.Lane(.15f, keys, .7f), Is.EqualTo(keys));
                Assert.That(layout.Lane(.85f, keys, .7f), Is.EqualTo(keys));
                for (int i = 0; i < keys; i++)
                    Assert.That(layout.Lane(layout.KeyLeft + (i + .5f) * layout.KeyWidth / keys, keys, layout.Line), Is.EqualTo(i));
            }
        }

        [Test]
        public void ScratchWaveUsesOneShotEndpointsAndEaseOut()
        {
            var start = DjDeckMotion.Ripple(0);
            Assert.That(start.Scale, Is.EqualTo(.17f).Within(.0001));
            Assert.That(start.Alpha, Is.EqualTo(1));
            var quarter = DjDeckMotion.Ripple(.33333f / 4);
            Assert.That(quarter.Scale, Is.EqualTo(.3275f).Within(.0001));
            Assert.That(quarter.Alpha, Is.EqualTo(.84375f).Within(.0001));
            Assert.That(DjDeckMotion.Ripple(.33333f).Alpha, Is.Zero);
            Assert.That(DjDeckMotion.Ripple(1).Scale, Is.EqualTo(.8f).Within(.0001));
        }

        [Test]
        public void ScratchWaveClearsThePlatterBeforeQuarterTime()
        {
            var quarter = DjDeckMotion.Ripple(.33333f / 4);
            var middle = DjDeckMotion.Ripple(.33333f / 2);
            Assert.That(DjDeckMotion.WaveDiameter(100, quarter.Scale), Is.GreaterThan(200));
            Assert.That(DjDeckMotion.WaveDiameter(100, middle.Scale), Is.InRange(390f, 430f));
        }

        [TestCase(2, 65)]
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
                Assert.That(run.Strike(n.Lane, n.Start + .015), Is.False);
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

        [TestCase(2)]
        [TestCase(4)]
        public void LayoutMapsDeckAndKeyCentersToTheSameInputLanes(int keys)
        {
            foreach (var deck in new[] { DjDeck.Left, DjDeck.Right })
            foreach (int width in new[] { 25, 35, 45, 50 })
            {
                var layout = new DjLayout(deck, width);
                var map = new DjTouchLayout(keys, true, layout);
                Assert.That(map.Mode, Is.EqualTo(DjTouchMode.Original));
                for (int lane = 0; lane < keys; lane++)
                    Assert.That(map.Lane(new Vector2(layout.KeyLeft + layout.KeyWidth * (lane + .5f) / keys, layout.Line)), Is.EqualTo(lane));
                Assert.That(layout.Count, Is.EqualTo(1));
                Assert.That(layout.Lane(.01f, keys), Is.EqualTo(deck == DjDeck.Right ? 0 : keys));
                Assert.That(layout.Lane(.99f, keys), Is.EqualTo(deck == DjDeck.Left ? keys - 1 : keys));
                for (int i = 0; i < layout.Count; i++)
                    Assert.That(layout.Lane(layout.Center(i), keys), Is.EqualTo(keys));
                for (int i = 0; i < keys; i++)
                    Assert.That(layout.Lane(layout.Left + (i + .5f) * layout.Track / keys, keys), Is.EqualTo(i));
                foreach (int w in new[] { 1200, 1440, 2000 })
                {
                    var rect = new Rect(0, 0, w, 900);
                    Assert.That(layout.Radius(rect), Is.LessThan(rect.height * layout.Line));
                    Assert.That(layout.Radius(rect), Is.LessThan(w * layout.Width / 2));
                }
            }
        }

        [Test]
        public void SingleDeckSharesOnePerformerAreaAndKeepsPauseAwayFromKeys()
        {
            foreach (var deck in new[] { DjDeck.Left, DjDeck.Right })
            {
                var layout = new DjLayout(deck, 50);
                Assert.That(layout.Track, Is.EqualTo(.5f));
                Assert.That(layout.WingStart(true), Is.EqualTo(layout.WingStart(false)));
                Assert.That(layout.WingStart(true) + .25f, Is.EqualTo(layout.Center(0)));
                var map = new DjTouchLayout(4, true, layout);
                Assert.That(map.Lane(new Vector2(.91f + layout.PauseOffset, .92f)), Is.EqualTo(-1));
                Assert.That(map.Lane(new Vector2(layout.Left + .41f, .92f)), Is.EqualTo(3));
            }
            var mix = new DjLayout(DjDeck.Mix, 50);
            Assert.That(mix.WingStart(false), Is.EqualTo(.66f));
            Assert.That(mix.WingStart(true), Is.Zero);
        }

        [Test]
        public void SleeveRhythmFollowsTheChartAndResetsOnRetry()
        {
            var chart = Load("baseline_tap", 4);
            var clock = new DjSoloClock();
            var rhythm = new DjStageRhythm();
            double time = chart.Notes[0].Start + .25;
            clock.ShowLeft(time, null);
            rhythm.Advance(chart, time, clock, -1);
            Assert.That(rhythm.Energy, Is.GreaterThan(0));
            Assert.That(rhythm.Scratch, Is.EqualTo(1).Within(.001));
            var energy = rhythm.Energy;
            rhythm.Advance(chart, time, clock, 0);
            Assert.That(rhythm.Energy, Is.EqualTo(energy));
            clock.ShowLeft(-1, null);
            rhythm.Advance(chart, -1, clock, 0);
            Assert.That(rhythm.Energy, Is.Zero);
            Assert.That(rhythm.Scratch, Is.Zero);
            Assert.That(rhythm.Pulse, Is.Zero);
            Assert.That(DjActor.PoseDuration(120, 1), Is.LessThan(DjActor.PoseDuration(120, 0)));
            Assert.That(DjActor.PoseDuration(240, 1), Is.GreaterThanOrEqualTo(.2f));
        }

        [Test]
        public void StageLightingFollowsChordsAndScratchWithAReleaseTail()
        {
            var light = new DjStageLight();
            light.Advance(1, 1, true, 0, 0, 0);
            Assert.That(light.Left, Is.GreaterThan(light.Right));
            light.Advance(2, 1, true, 0, 1, 1);
            Assert.That(light.Left, Is.EqualTo(light.Right).Within(.001));
            light.Advance(3, .3f, true, 1, 1, 0);
            Assert.That(light.Right, Is.GreaterThan(light.Left));
            float held = light.Balance;
            light.Advance(3, 0, false, 0, 0, 0);
            Assert.That(light.Balance, Is.EqualTo(held));
            light.Advance(3.2, .2f, true, 0, 1, 0);
            Assert.That(light.Right, Is.GreaterThan(light.Left));
            light.Advance(3.5, .3f, true, 0, 1, 0);
            Assert.That(light.Left, Is.GreaterThan(light.Right));
        }

        [TestCase(0f)]
        [TestCase(.503f)]
        [TestCase(1f)]
        public void DialProgressMarkerStaysAboveTheRecord(float progress)
        {
            using var mesh = new UnityEngine.UI.VertexHelper();
            var center = new Vector2(300, 120);
            DjBoard.DrawDial(mesh, center, 100, progress, 0);
            var vertex = new UIVertex();
            mesh.PopulateUIVertex(ref vertex, mesh.currentVertCount - 1);
            var tip = (Vector2)vertex.position - center;
            Assert.That(tip.magnitude, Is.EqualTo(102.3f).Within(.01f));
            Assert.That(Mathf.Atan2(tip.x, tip.y) * Mathf.Rad2Deg, Is.EqualTo(progress * 120 - 60).Within(.01f));
        }

        [Test]
        public void SoloPerformerFollowsMusicThroughTempoChangesPausesAndRewinds()
        {
            var clock = new DjSoloClock();
            var tempo = new[] { new Sekai.Live.MusicScoreInfo(0, 0, 0, 120, 4, 1, 1),
                new Sekai.Live.MusicScoreInfo(1, 0, 2, 60, 4, 1, 1) };
            Assert.That(clock.ShowLeft(-1, tempo), Is.True);
            Assert.That(clock.ShowLeft(5.99, tempo), Is.True);
            Assert.That(clock.ShowLeft(6, tempo), Is.False);
            Assert.That(clock.ShowLeft(6, tempo), Is.False);
            Assert.That(clock.ShowLeft(14, tempo), Is.True);
            Assert.That(clock.ShowLeft(1, tempo), Is.True);
            Assert.That(clock.ShowLeft(6, tempo), Is.False);
            Assert.That(clock.ShowLeft(4, null), Is.False);
        }

        [Test]
        public void AutomaticDeckUsesShortEdgeWithAspectFallbackAndHonorsOverride()
        {
            Assert.That((int)DjDeck.Mix, Is.EqualTo(4));
            Assert.That(DjLayout.Resolve((DjDeck)3, 2048, 1536, 264), Is.EqualTo(DjDeck.Mix));
            Assert.That(DjLayout.Resolve(DjDeck.Auto, 2560, 1600, 280), Is.EqualTo(DjDeck.Left));
            Assert.That(DjLayout.Resolve(DjDeck.Auto, 2400, 1080, 420), Is.EqualTo(DjDeck.Mix));
            Assert.That(DjLayout.Resolve(DjDeck.Auto, 2048, 1536, 0), Is.EqualTo(DjDeck.Left));
            Assert.That(DjLayout.Resolve(DjDeck.Auto, 2400, 1080, 0), Is.EqualTo(DjDeck.Mix));
            Assert.That(DjLayout.Resolve(DjDeck.Right, 2048, 1536, 264), Is.EqualTo(DjDeck.Right));
        }

        [Test]
        public void ScrollMultiplierScalesVisibleTimeAndClampsAtLimits()
        {
            Assert.That(DjLayout.Travel(10), Is.EqualTo(.81f / .63f).Within(.0001));
            Assert.That(DjLayout.Travel(20), Is.EqualTo(DjLayout.Travel(10) / 2));
            Assert.That(DjLayout.Travel(0), Is.EqualTo(DjLayout.Travel(10) * 2));
            Assert.That(DjLayout.Travel(99), Is.EqualTo(DjLayout.Travel(30)));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        public void RecordTicksAndSparksUseTheActualDeckCenters(int choice)
        {
            var chart = Load("baseline_tap", 4);
            var go = new GameObject("Board", typeof(RectTransform));
            try
            {
                var board = go.AddComponent<DjBoard>();
                var layout = new DjLayout((DjDeck)choice, 35);
                typeof(DjBoard).GetProperty("Layout", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic).SetValue(board, layout);
                float center = 1600 * (layout.Center(0) - .5f);
                board.rectTransform.sizeDelta = new Vector2(1600, 800);
                board.Bind(chart, new DjRun(chart), null);
                board.Impact(chart.Keys);
                board.Draw(-10, 0, 0);
                using var vertices = new UnityEngine.UI.VertexHelper();
                var draw = typeof(DjBoard).GetMethod("OnPopulateMesh",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                    null, new[] { typeof(UnityEngine.UI.VertexHelper) }, null);
                draw.Invoke(board, new object[] { vertices });
                var vertex = new UIVertex();
                int pink = 0;
                for (int i = 0; i < vertices.currentVertCount; i++)
                {
                    vertices.PopulateUIVertex(ref vertex, i);
                    if (vertex.color.r != DjBoard.Pink.r || vertex.color.g != DjBoard.Pink.g) continue;
                    pink++;
                    Assert.That(Mathf.Abs(vertex.position.x - center), Is.LessThan(layout.Radius(board.rectTransform.rect) * 1.5f));
                }
                Assert.That(pink, Is.GreaterThan(100));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void ScratchDistanceAdaptsToScreenAndClampsIncorrectDpi()
        {
            Assert.That(DjScratch.Distance(0, 1000), Is.EqualTo(35).Within(.01));
            Assert.That(DjScratch.Distance(100, 1000), Is.EqualTo(20).Within(.01));
            Assert.That(DjScratch.Distance(450, 1000), Is.EqualTo(45).Within(.01));
            Assert.That(DjScratch.Distance(1400, 1000), Is.EqualTo(60).Within(.01));
        }

        [Test]
        public void RestingFingerCanStartStrokeAndReverseFromItsPeak()
        {
            var motion = new DjScratch(Vector2.zero, 0);
            Assert.That(motion.Move(new Vector2(0, 12), 2, 10, out var hit), Is.Positive);
            Assert.That(hit, Is.True);
            motion.Move(new Vector2(0, 26), 2.04, 10, out hit);
            Assert.That(hit, Is.False);
            motion.Move(new Vector2(0, 34), 2.06, 10, out hit);
            Assert.That(hit, Is.False);
            Assert.That(motion.Move(new Vector2(0, 23), 2.1, 10, out hit), Is.Negative);
            Assert.That(hit, Is.True);
        }

        [TestCase(60)]
        [TestCase(120)]
        [TestCase(144)]
        public void JitterAndSustainedTravelCannotRepeatScratch(int rate)
        {
            var motion = new DjScratch(Vector2.zero, 0);
            float threshold = DjScratch.Distance(420, 1080);
            int presses = 0;
            int travel = 0;
            for (int i = 1; i <= rate; i++)
            {
                double t = (double)i / rate;
                float x = t < .5 ? i % 2 * 4 : (float)(t - .5) * 800;
                float spin = motion.Move(new Vector2(x, 0), t, threshold, out bool hit);
                if (hit) presses++;
                if (spin != 0) travel++;
            }
            Assert.That(presses, Is.EqualTo(1));
            Assert.That(travel, Is.GreaterThan(5));
        }

        [TestCase(2)]
        [TestCase(4)]
        public void MirroringPreservesTheSamePlayableChords(int keys)
        {
            var chart = Load("test16", keys);
            var entry = SongPackageStorage.LoadEntry(Path.GetFullPath("Tools/fixtures/test16"));
            var mirrored = DjConverter.Convert(RuntimeChartLoader.Load(entry, ResourceCatalog.LiveBundleConfig.Load()).Score, keys, true);
            Assert.That(mirrored.Notes.Count, Is.EqualTo(chart.Notes.Count));
            var occupied = new System.Collections.Generic.List<double>();
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                var note = chart.Notes[i];
                var other = mirrored.Notes[i];
                Assert.That(other.Start, Is.EqualTo(note.Start));
                Assert.That(other.End, Is.EqualTo(note.End));
                Assert.That(other.Lane, Is.EqualTo(note.Lane == keys ? keys : keys - 1 - note.Lane));
                occupied.RemoveAll(until => until <= note.Start);
                occupied.Add(note.End + .09);
                Assert.That(occupied.Count, Is.LessThanOrEqualTo(keys));
            }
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
        public void PreviewPulseFollowsTempoChangesLeadInAndLoop()
        {
            var clock = new DjSoloClock();
            var tempo = new[] { new Sekai.Live.MusicScoreInfo(0, 0, 0, 120, 4, 1, 1),
                new Sekai.Live.MusicScoreInfo(1, 0, 2, 60, 4, 1, 1) };
            Assert.That(DjSession.PreviewBeat(ref clock, tempo, -.25), Is.EqualTo(-.5));
            Assert.That(DjSession.PreviewBeat(ref clock, tempo, 3), Is.EqualTo(5));
            Assert.That(DjSession.PreviewBeat(ref clock, tempo, .5), Is.EqualTo(1));
            Assert.That(DjSession.Pulse(-.5), Is.EqualTo(.125f));
            Assert.That(DjSession.Pulse(1), Is.EqualTo(1));
            Assert.That(DjSession.Pulse(double.NaN), Is.Zero);
        }

        [TestCase(1, .25f, .28f)]
        [TestCase(2, .75f, .28f)]
        [TestCase(4, .50f, -.15f)]
        public void EntranceLandsOnGameplayRecord(int deck, float x, float y)
        {
            var layout = new DjLayout((DjDeck)deck, 50);
            foreach (var view in new[] { new Rect(-800, -360, 1600, 720), new Rect(-640, -480, 1280, 960) })
            {
                Vector3 end = DjSession.Landing(layout, view);
                Assert.That(end.x, Is.EqualTo(view.width * x).Within(.001f));
                Assert.That(end.y, Is.EqualTo(view.height * y).Within(.001f));
                Assert.That(end.z, Is.EqualTo(layout.Radius(view) * 1.98f).Within(.001f));
            }
        }

        [TestCase(.6, true, false)]
        [TestCase(.72, true, true)]
        [TestCase(2.9, false, false)]
        [TestCase(3.2, false, true)]
        public void OutroWaitsForThePoseButBoundsTheWait(double elapsed, bool complete, bool fade)
        {
            Assert.That(DjSession.CanFade(elapsed, complete), Is.EqualTo(fade));
        }

        [Test]
        public void RecordBrakesContinuouslyAndStaysStill()
        {
            Assert.That(DjBoard.DiscClock(8, double.PositiveInfinity), Is.EqualTo(8));
            Assert.That(DjBoard.DiscClock(10, 10), Is.EqualTo(10));
            Assert.That(DjBoard.DiscClock(10.35, 10), Is.EqualTo(10.2625).Within(.0001));
            Assert.That(DjBoard.DiscClock(10.7, 10), Is.EqualTo(10.35).Within(.0001));
            Assert.That(DjBoard.DiscClock(42, 10), Is.EqualTo(10.35).Within(.0001));
        }

        [TestCase(-240, 20, true, -.24f)]
        [TestCase(1700, 20, true, 1f)]
        [TestCase(-700, 40, false, -.065f)]
        [TestCase(10, 90, true, 0f)]
        public void RecordDragTracksFingerAndLimitsTravel(int x, int y, bool multiple, float expected)
        {
            Assert.That(DjSongSwipe.Offset(new Vector2(x, y), 1000, multiple), Is.EqualTo(expected).Within(.001f));
        }

        [TestCase(-90, 3, 1)]
        [TestCase(120, 7, -1)]
        [TestCase(24, 0, 0)]
        [TestCase(-100, 140, 0)]
        public void LobbySwipeRequiresDeliberateHorizontalMotion(int x, int y, int expected)
        {
            Assert.That(DjSongSwipe.Direction(new Vector2(x, y), 1000), Is.EqualTo(expected));
        }

        [Test]
        public void RecentPlaysPromoteReplaysAndLimitHistory()
        {
            var previous = Enumerable.Range(0, 30).Select(i => i.ToString());
            var result = DjSession.RecentPlays(previous, "5");
            Assert.That(result, Has.Length.EqualTo(24));
            Assert.That(result.Take(3), Is.EqualTo(new[] { "5", "0", "1" }));
            Assert.That(result.Distinct().Count(), Is.EqualTo(result.Length));
        }

        [Test]
        public void RecentShelfSkipsRemovedChartsAndPreservesPlayOrder()
        {
            var entry = SongPackageStorage.LoadEntry(Path.GetFullPath("Tools/fixtures/baseline_tap"));
            var songs = new[] { "a", "b", "a" }.Select(id =>
                new SongPackageItem(entry, default, true, true, true, false, default, id)).ToArray();
            Assert.That(DjSession.RecentIndices(songs, new[] { "gone", "b", "a", "b" }),
                Is.EqualTo(new[] { 1, 0 }));
        }

        [Test]
        public void DifficultyCycleOrdersChartsAndExcludesDifferentArtists()
        {
            var songs = new[] { 14, 6, 9, 4 }.Select(level =>
            {
                var entry = SongPackageStorage.LoadEntry(Path.GetFullPath("Tools/fixtures/baseline_tap"));
                entry.Manifest.playLevel = level;
                return new SongPackageItem(entry, default, true, true, true, false, default, level.ToString());
            }).ToArray();
            songs[2].Entry.Manifest.composer = "Another composer";
            songs[3].Entry.Manifest.singer = "Another singer";
            Assert.That(DjSession.Variants(songs, 0), Is.EqualTo(new[] { 1, 0 }));
            songs[0].Entry.Manifest.title = "";
            Assert.That(DjSession.Variants(songs, 0), Is.EqualTo(new[] { 0 }));
        }

        [Test]
        public void LobbyRestoresOnlyExistingSongsAndRespectsLibrarySelection()
        {
            var entry = SongPackageStorage.LoadEntry(Path.GetFullPath("Tools/fixtures/baseline_tap"));
            var songs = new[] { "a", "b" }.Select(id =>
                new SongPackageItem(entry, default, true, true, true, false, default, id)).ToArray();
            Assert.That(DjSession.InitialSong(songs, songs[0], "b"), Is.SameAs(songs[1]));
            Assert.That(DjSession.InitialSong(songs, songs[0], null), Is.SameAs(songs[0]));
            Assert.That(DjSession.InitialSong(songs, songs[0], "removed"), Is.SameAs(songs[0]));
            Assert.That(DjSession.InitialSong(Array.Empty<SongPackageItem>(), songs[0], "b"), Is.Null);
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
