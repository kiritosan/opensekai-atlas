using System;
using NUnit.Framework;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using Sekai.Core.Live;

namespace OpenSekai.Tests.EditMode.Live
{
    public sealed class PracticePlaybackTests
    {
        private double _position, _boundary, _rate;
        private bool _audioPlaying;
        private int _jumps, _exits;
        private PracticePlayback _player;

        [SetUp]
        public void Setup()
        {
            _position = _boundary = _rate = 0;
            _jumps = _exits = 0;
            _audioPlaying = false;
            Start(PracticeStep.Play(0.5f), PracticeStep.Rest(2), PracticeStep.Play(0.7f), PracticeStep.Rest(2));
        }

        private void Start(params PracticeStep[] steps)
        {
            var template = new PracticeTemplate("exercise", steps);
            _player = new PracticePlayback(new PracticePlan(10, 15, template, (_, __) => { }), -2, 40,
                () => _position, (position, playing) => { _position = position; _audioPlaying = playing; _jumps++; },
                rate => _rate = rate, end => _boundary = end, () => _audioPlaying = false,
                () => _audioPlaying = true, () => _exits++);
            _player.Restart();
        }

        [Test]
        public void AdaptiveClipChangesRateOnlyBetweenPassesAndStopsOnMastery()
        {
            var adaptive = new AdaptiveClip();
            var plan = new PracticePlan(10, 15, new PracticeTemplate("adaptive", new[] { PracticeStep.Play(.8f) }),
                (_, __) => { }, kind: PracticePlanKind.Clip) { Adaptive = adaptive };
            var player = new PracticePlayback(plan, 0, 30, () => _position,
                (position, _) => _position = position, rate => _rate = rate, _ => { }, () => { }, () => { }, () => { });
            var stats = MistakeTimeline.Summarize(new[] { new MistakeSample(11, Sekai.Live.NoteResult.Perfect, 0, null, null) },
                new MistakeSection(10, 15, default), 8);
            player.Restart();
            foreach (double expected in new[] { .8, .8, .9, .9, 1, 1, 1 })
            {
                Assert.That(player.Completed, Is.False);
                Assert.That(_rate, Is.EqualTo(expected).Within(.001));
                _position = 15;
                adaptive.Progress.FinishPass(stats, 1);
                Assert.That(player.Tick(.01), Is.True);
            }
            Assert.That(player.Completed, Is.True);
            Assert.That(adaptive.Progress.Mastered, Is.True);
            player.Restart();
            Assert.That(adaptive.Progress.Passes, Is.Zero);
            Assert.That(player.Completed, Is.False);
        }

        [Test]
        public void BothPassesPlayExactlyTheSameSliceWithRealTimeRests()
        {
            Assert.That((_position, _boundary, _rate), Is.EqualTo((10d, 15d, 0.5d)));
            Assert.That(_player.Tick(30), Is.False, "chart time, not elapsed frames, closes the slice");
            _position = 15;
            Assert.That(_player.Tick(0.05), Is.True);
            Assert.That(_audioPlaying, Is.False);
            _player.Tick(1);
            _player.TogglePause();
            _player.Tick(50);
            Assert.That(_player.Resting, Is.True);
            _player.TogglePause();
            Assert.That(_audioPlaying, Is.False);
            _player.Tick(1);
            Assert.That(_audioPlaying, Is.True);
            Assert.That(_position, Is.EqualTo(10));
            Assert.That(_rate, Is.EqualTo(0.7).Within(0.00001));
            _position = 15;
            _player.Tick(0);
            _player.Tick(2);
            Assert.That(_player.Completed, Is.True);
            Assert.That(_audioPlaying, Is.False);
            Assert.That(_exits, Is.Zero, "the player can repeat the exercise");
        }

        [Test]
        public void DspStopAtFractionalChartAndBgmOffsetsAdvancesTheSegment()
        {
            var template = new PracticeTemplate("fraction", new[] { PracticeStep.Play(1) });
            var plan = new PracticePlan(1, 2.00031, template, (_, __) => { });
            var player = new PracticePlayback(plan, 0, 10, () => _position,
                (target, playing) => _position = target, _ => { }, _ => { }, () => { }, () => { }, () => { });
            player.Restart();
            var music = new Sekai.LiveMusicData(0, "master", 0, "solo", Sekai.LiveMusicData.CollaborationModeState.Off) { NativeBgmOffsetSeconds = 0.12013 };
            long stop = SoloLiveController.PracticeEndTimelineMs(music, plan.EndSeconds.Value);
            _position = music.AudioToChartTime(stop / 1000d);
            player.Tick(0.016);
            Assert.That(player.Completed, Is.True);
        }

        [Test]
        public void LeavingAPauseCountsInBeforeTheTakeRunsAndPausingAgainCancelsIt()
        {
            bool audio = true;
            int counts = 0;
            var template = new PracticeTemplate("count", new[] { PracticeStep.Play(1) });
            var player = new PracticePlayback(new PracticePlan(10, 15, template, (_, __) => { }), 0, 40,
                () => 12d, (_, playing) => audio = playing, _ => { }, _ => { }, () => audio = false,
                () => audio = true, () => { }, 3d, () => counts++);
            player.Restart();
            Assert.That((player.IsPlaying, counts), Is.EqualTo((true, 0)), "a new take starts at once");
            player.TogglePause();
            player.TogglePause();
            Assert.That((player.Paused, player.CountingIn, player.IsPlaying, audio, counts),
                Is.EqualTo((false, true, false, false, 1)));
            player.Seek(20);
            Assert.That(player.CountingIn, Is.True, "the cursor is fixed once the count starts");
            player.Tick(2.9);
            Assert.That((player.IsPlaying, audio), Is.EqualTo((false, false)));
            player.TogglePause();
            Assert.That((player.Paused, player.CountingIn, audio), Is.EqualTo((true, false, false)));
            player.Tick(5);
            Assert.That(audio, Is.False, "a cancelled count never starts the music");
            player.TogglePause();
            player.Tick(3);
            Assert.That((player.IsPlaying, audio, counts), Is.EqualTo((true, true, 2)));
        }

        [Test]
        public void PausingAndChangingSpeedDoesNotRejudgeTheCurrentNote()
        {
            _position = 12.3;
            _player.SetRate(2.5);
            Assert.That(_audioPlaying, Is.True);
            _player.TogglePause();
            _player.SetRate(0.01);
            Assert.That(_audioPlaying, Is.False);
            _player.Tick(100);
            _player.TogglePause();
            Assert.That(_rate, Is.EqualTo(0.01).Within(0.00001));
            Assert.That(_jumps, Is.EqualTo(1));
            Assert.That(_position, Is.EqualTo(12.3));
        }

        [Test]
        public void ScrubbingBeyondSelectedSliceEntersFreePracticeAndRestartRecoversTheTemplate()
        {
            _player.TogglePause();
            _player.Seek(23);
            _player.Seek(-99);
            Assert.That(_position, Is.EqualTo(-2));
            Assert.That(_boundary, Is.EqualTo(40));
            Assert.That(_audioPlaying, Is.False);
            _player.TogglePause();
            _position = 40;
            _player.Tick(1);
            Assert.That(_player.Completed, Is.True);
            _player.Seek(7);
            Assert.That(_player.Paused, Is.True);
            _player.Restart();
            Assert.That((_position, _boundary, _rate), Is.EqualTo((10d,15d,0.5d)));
        }

        [Test]
        public void ScrubbingInsidePausedRestKeepsTheRemainingTemplateAndResumesAtCursor()
        {
            _position = 15;
            _player.Tick(0);
            _player.TogglePause();
            _player.Seek(12);
            Assert.That(_player.Resting, Is.True);
            _player.TogglePause();
            Assert.That(_audioPlaying, Is.False);
            _player.Tick(2);
            Assert.That(_position, Is.EqualTo(12));
            Assert.That(_rate, Is.EqualTo(0.7).Within(0.00001));
            _position = 15;
            _player.Tick(0);
            Assert.That(_player.Resting, Is.True);
        }

        [Test]
        public void RestScrubOnlyChangesTheNextPassAndDoesNotResetRemainingRest()
        {
            Start(PracticeStep.Rest(2), PracticeStep.Play(1), PracticeStep.Play(2));
            _player.Tick(0.75);
            _player.TogglePause();
            _player.Seek(11);
            _player.Seek(14);
            _player.Tick(10);
            _player.TogglePause();
            _player.Tick(1);
            Assert.That(_player.Resting, Is.True);
            _player.Tick(0.25);
            Assert.That((_position, _rate, _audioPlaying), Is.EqualTo((14d, 1d, true)));
            _position = 15;
            _player.Tick(0);
            Assert.That((_position, _rate, _audioPlaying), Is.EqualTo((10d, 2d, true)));
        }

        [TestCase(9d)]
        [TestCase(15d)]
        public void RestScrubOutsideTheSliceStillStartsFreePractice(double outside)
        {
            _position = 15;
            _player.Tick(0);
            _player.TogglePause();
            _player.Seek(12);
            _player.Seek(outside);
            Assert.That((_position, _boundary, _player.Resting), Is.EqualTo((outside, 40d, false)));
            _player.TogglePause();
            Assert.That(_audioPlaying, Is.True);
            _player.Restart();
            Assert.That(_position, Is.EqualTo(10d));
        }

        [Test]
        public void SeekingInsideTheStepKeepsItsNextRest()
        {
            _player.TogglePause();
            _player.Seek(13);
            _player.TogglePause();
            _position = 15;
            _player.Tick(0);
            Assert.That(_player.Resting, Is.True);
        }

        [Test]
        public void InvalidRateOrUnpausedSeekCannotMoveTheAudio()
        {
            _player.SetRate(double.NaN);
            _player.SetRate(0);
            _player.SetRate(double.PositiveInfinity);
            _player.Seek(12);
            Assert.That((_position, _rate, _jumps), Is.EqualTo((10d, 0.5d, 1)));
        }

        [Test]
        public void QuitIsIdempotentAndDisablesRetainedControls()
        {
            _player.Quit();
            _player.Restart();
            _player.SetRate(2);
            _player.TogglePause();
            _player.Seek(20);
            _player.Quit();
            Assert.That(_exits, Is.EqualTo(1));
            Assert.That(_audioPlaying, Is.False);
            Assert.That(_jumps, Is.EqualTo(1));
        }

        [Test]
        public void AClipCountsInBeforeEveryPassAndHoldsTheOldOneWhileItSwitches()
        {
            int countIns = 0;
            var template = new PracticeTemplate("clip", new[] { PracticeStep.Play(0.5f), PracticeStep.Play(1f) });
            var plan = new PracticePlan(10, 15, template, (_, __) => { }, kind: PracticePlanKind.Clip);
            var player = new PracticePlayback(plan, -2, 40, () => _position,
                (position, playing) => { _position = position; _audioPlaying = playing; },
                rate => _rate = rate, _ => { }, () => _audioPlaying = false, () => _audioPlaying = true, () => _exits++,
                3d, () => countIns++);
            player.Restart();
            Assert.That((player.SwitchOpacity, player.Switching, countIns), Is.EqualTo((1f, false, 0)),
                "the first pass opens on the covered info page");
            player.Tick(0.02);
            Assert.That((player.SwitchOpacity, _position, _rate, _audioPlaying), Is.EqualTo((1f, 10d, 0.5d, false)));
            Run(player, PracticePlayback.HOLD_SECONDS + PracticePlayback.REVEAL_SECONDS / 2d);
            Assert.That(player.SwitchOpacity, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(countIns, Is.Zero);
            Run(player, PracticePlayback.REVEAL_SECONDS / 2d + 0.01d);
            Assert.That((player.SwitchOpacity, player.CountingIn, _audioPlaying, countIns), Is.EqualTo((0f, true, false, 1)));
            player.Tick(2.9);
            Assert.That(_audioPlaying, Is.False);
            player.Tick(0.2);
            Assert.That((_audioPlaying, player.IsPlaying), Is.EqualTo((true, true)));

            _position = 15;
            Assert.That(player.Tick(0.02), Is.True);
            Assert.That((player.Switching, _audioPlaying, _position, _rate, player.Rate, player.SwitchOpacity),
                Is.EqualTo((true, false, 15d, 0.5d, 0.5d, 0f)),
                "the finished pass keeps its picture and rate while the cover comes in");
            Run(player, PracticePlayback.COVER_SECONDS / 2d);
            Assert.That(player.SwitchOpacity, Is.EqualTo(0.5f).Within(1e-4f));
            while (player.SwitchOpacity < 1f) player.Tick(0.05);
            Assert.That((_position, _rate), Is.EqualTo((15d, 0.5d)), "one fully covered frame is drawn before the cut");
            player.Tick(0.05);
            Assert.That((_position, _rate, player.Rate, player.SwitchOpacity), Is.EqualTo((10d, 1d, 1d, 1f)));
            player.Tick(0.5); // The frame after the cut pays for it; the cover stays and only a short step counts.
            Assert.That(player.SwitchOpacity, Is.EqualTo(1f));
            Run(player, PracticePlayback.HOLD_SECONDS - PracticePlayback.MAX_SWITCH_STEP_SECONDS + PracticePlayback.REVEAL_SECONDS / 2d);
            Assert.That(player.SwitchOpacity, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(countIns, Is.EqualTo(1));
            Run(player, PracticePlayback.REVEAL_SECONDS / 2d + 0.01d);
            Assert.That((player.SwitchOpacity, player.Switching, player.CountingIn, _position, countIns),
                Is.EqualTo((0f, false, true, 10d, 2)));
            player.Tick(3);
            Assert.That(_audioPlaying, Is.True);
            _position = 15;
            player.Tick(0.02);
            Assert.That((player.Completed, player.Switching, _audioPlaying), Is.EqualTo((true, false, false)));
        }

        [Test]
        public void PausingAClipBetweenTwoPassesWaitsOnTheNextOnesStart()
        {
            var template = new PracticeTemplate("clip", new[] { PracticeStep.Play(1f), PracticeStep.Play(0.75f) });
            var plan = new PracticePlan(10, 15, template, (_, __) => { }, kind: PracticePlanKind.Clip);
            var player = new PracticePlayback(plan, -2, 40, () => _position,
                (position, playing) => { _position = position; _audioPlaying = playing; },
                rate => _rate = rate, _ => { }, () => _audioPlaying = false, () => _audioPlaying = true, () => { }, 3d);
            player.Restart();
            while (!player.CountingIn) player.Tick(0.05);
            player.Tick(3);
            _position = 15;
            player.Tick(0.02);
            player.Tick(0.05);
            player.TogglePause();
            Assert.That((player.Switching, player.Paused, _position, _rate, player.SwitchOpacity),
                Is.EqualTo((false, true, 10d, 0.75d, 0f)), "a pause mid-cover still cuts to the next pass and its rate");
            player.TogglePause();
            Assert.That((player.CountingIn, _audioPlaying), Is.EqualTo((true, false)));
            player.Tick(3);
            Assert.That(_audioPlaying, Is.True);
        }

        [Test]
        public void GeneratedClipUsesTheProtectedStartAndARealSecondOfLeadInAtEachRate()
        {
            const double FIRST_NOTE = 10d;
            double judgedStart = 0;
            var template = new PracticeTemplate("dense", new[] { PracticeStep.Play(0.8f), PracticeStep.Play(0.9f), PracticeStep.Play(1f) });
            var plan = new PracticePlan(12d, 18d, template, (_, _) => { }, kind: PracticePlanKind.Clip)
                { UseClipLeadIn = true };
            var player = new PracticePlayback(plan, -2d, 40d, () => _position,
                (_, _) => Assert.Fail("Expected separate clock and judgment starts"),
                rate => _rate = rate, _ => { }, () => _audioPlaying = false, () => _audioPlaying = true, () => { }, 3d,
                jumpWithLeadIn: (clock, start, playing) => { _position = clock; judgedStart = start; _audioPlaying = playing; },
                rangeStart: FIRST_NOTE);
            player.Restart();

            for (int pass = 0; pass < template.Steps.Count; pass++)
            {
                Run(player, PracticePlayback.SWITCH_SECONDS + 0.2d);
                Assert.That(player.CountingIn, Is.True);
                Assert.That(_audioPlaying, Is.False);
                Assert.That(judgedStart, Is.EqualTo(FIRST_NOTE));
                Assert.That((FIRST_NOTE - _position) / _rate, Is.EqualTo(1d).Within(1e-9));
                player.Tick(3d);
                Assert.That(_audioPlaying, Is.True);
                Assert.That(_position, Is.LessThan(judgedStart));
                _position = 18d;
                Assert.That(player.Tick(0.01d), Is.True);
            }
            Assert.That(player.Completed, Is.True);
        }

        private static void Run(PracticePlayback player, double seconds)
        {
            for (double left = seconds; left > 1e-9; left -= 0.05d) player.Tick(Math.Min(0.05d, left));
        }
    }
}
