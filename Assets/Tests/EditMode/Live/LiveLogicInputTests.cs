using System;
using System.Reflection;
using System.Linq;
using NUnit.Framework;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;
using UnityEngine.InputSystem;
using InputTouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace OpenSekai.Tests.EditMode.Live
{
    public sealed class LiveLogicInputTests
    {
        private const double INPUT_TIME = 10d;
        private const int LANE = 4;
        private FakeTouchSource _source;
        private LiveLogic _logic;
        private Mouse _isolatedMouse;
        private Mouse _previousMouse;
        private bool _previousLegacyTiming;
        private MusicScoreInfo _previousFrame;
        private LiveConfig.NoteTypeJudgeData _previousJudgeData;

        private sealed class CountingNormalNote : NormalNote
        {
            internal int JudgmentCalls;

            internal CountingNormalNote(int id, float time, int lane)
                : base(Info(time), id, lane, lane, NoteCategory.Normal, 1f, NoteType.Default, 0f) { }

            public override bool Judgment(ref LiveTouch touch, float lane)
            {
                JudgmentCalls++;
                return base.Judgment(ref touch, lane);
            }
        }

        [SetUp]
        public void SetUp()
        {
            _previousLegacyTiming = LiveConfig.UseLegacyJudgeTiming;
            _previousFrame = MusicScore.CurrentFrameInfo;
            _previousJudgeData = LiveConfig.noteTypeJudgeData;
            LiveConfig.LoadMasterConfig();
            LiveConfig.UseLegacyJudgeTiming = false;
            // A fresh, idle current mouse keeps the editor fallback independent of physical input.
            _previousMouse = Mouse.current;
            _isolatedMouse = InputSystem.AddDevice<Mouse>();
            _source = new FakeTouchSource();
            _logic = new LiveLogic(null);
            _logic.SetTouchSource(_source);
        }

        [TearDown]
        public void TearDown()
        {
            InputSystem.RemoveDevice(_isolatedMouse);
            if (_previousMouse != null && _previousMouse.added) _previousMouse.MakeCurrent();
            LiveConfig.UseLegacyJudgeTiming = _previousLegacyTiming;
            LiveConfig.noteTypeJudgeData = _previousJudgeData;
            MusicScore.CurrentFrameInfo = _previousFrame;
        }

        private static MusicScoreInfo Info(float time) => new MusicScoreInfo(0, time / 2f, time, 120f, 4f, 1f, 1f);

        private static Vector3 Position(int lane = LANE) => LiveConfig.JudgmentPositions[lane];

        [TestCase(60, false, 5760, 9600)]
        [TestCase(165, false, 5760, 9600)]
        [TestCase(60, true, 5760, 9600)]
        [TestCase(165, true, 5760, 9600)]
        [TestCase(60, false, 9600, 13440)]
        [TestCase(165, false, 9600, 13440)]
        [TestCase(60, true, 9600, 13440)]
        [TestCase(165, true, 9600, 13440)]
        [TestCase(165, true, 9600, 21120)]
        [TestCase(165, true, 9600, 24960)]
        [TestCase(165, true, 26400, 28800)]
        // Practice takes cut into the 26400/28800 pair mid-slide (device trace 2026-12-04, take at 21.94 s).
        [TestCase(165, true, 26400, 28800, 29000)]
        [TestCase(165, true, 26400, 28800, 30300)]
        [TestCase(60, true, 26400, 28800, 30300)]
        public void AuthoredCrossingAllowsFollowingOrExchangingFingers(int fps, bool keepSides, int startTicks, int otherTicks,
            int practiceTicks = 0)
        {
            string path = "Tools/fixtures/hold-overlap-regression/score.json";
            var config = UnityEngine.Resources.Load<LiveBundleBuildData>("live/config/LiveBundleBuildData");
            var document = OpenSekai.Charts.Serialization.ChartJson.Read(System.IO.File.ReadAllText(path));
            var score = OpenSekai.Live.Conversion.RuntimeChartConverter.Convert(document, config);
            float firstTime = OpenSekai.Charts.ChartTimeline.GetTimeFromTicks(startTicks, score.musicScoreInfoArray);
            float secondTime = OpenSekai.Charts.ChartTimeline.GetTimeFromTicks(otherTicks, score.musicScoreInfoArray);
            var notes = score.NoteArray.OfType<LongNote>().Where(n => Mathf.Approximately(n.MusicScoreInfo.time, firstTime)
                || Mathf.Approximately(n.MusicScoreInfo.time, secondTime)).OrderBy(n => n.MusicScoreInfo.time).ToArray();
            Assert.That(notes.Length, Is.EqualTo(2));
            notes[0].Id = startTicks;
            notes[1].Id = otherTicks;
            _logic.Session.MusicScore = score;
            _logic.Notes.Bind(notes);
            _logic.Session.NoteDisplayTimeOffset = 1f;
            _logic.Session.Views = Array.Empty<LiveViewBase>();
            bool[] begun = new bool[2];
            float start = notes[0].MusicScoreInfo.time;
            NoteBase[] preCut = Array.Empty<NoteBase>();
            if (practiceTicks > 0)
            {
                // Both heads lie before the cut and nobody pressed them. A paused scrub has to draw each
                // bar where its body is at the cut, and the take has to judge the bodies there too.
                start = OpenSekai.Charts.ChartTimeline.GetTimeFromTicks(practiceTicks, score.musicScoreInfoArray);
                _logic.SeekPractice(start);
                _logic.PreviewPractice(start, INPUT_TIME + start);
                foreach (var n in notes)
                {
                    Vector2 body = BodyLanes(n, start);
                    Assert.That(n.LaneStartF, Is.EqualTo(body.x).Within(1e-4f), $"paused preview must place bar {n.Id} at its body");
                    Assert.That(n.LaneEndF, Is.EqualTo(body.y).Within(1e-4f), $"paused preview must place bar {n.Id} at its body");
                    Assert.That(n.Result, Is.Not.EqualTo(NoteResult.None), $"bar {n.Id} crossing the cut carries its skipped head");
                }

                // Points before the cut are closed silently: Done without a verdict, so they neither wait in
                // the judgment list for input nor publish a Miss (LiveSessionState.SelectPracticeRange).
                preCut = notes.SelectMany(n => n.NoteList).Where(child => child is LongHoldCombo && child.MusicScoreInfo.time < start).ToArray();
                Assert.That(preCut, Is.Not.Empty, "the cut falls after some of the bars' points");
                foreach (var child in preCut)
                {
                    Assert.That(child.State, Is.EqualTo(NoteState.Done), $"pre-cut tick={child.MusicScoreInfo.time} is closed");
                    Assert.That(child.Result, Is.EqualTo(NoteResult.None), $"pre-cut tick={child.MusicScoreInfo.time} has no verdict");
                }
            }

            float end = notes.Min(n => n.ChildNote.MusicScoreInfo.time);
            for (int frame = 0; start + frame / (float)fps < end; frame++)
            {
                float time = start + frame / (float)fps;
                foreach (var n in notes)
                    typeof(LongNote).GetField("lastInputTime", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(n, time - 1f);
                _logic.OnUpdate(time, INPUT_TIME + time);
                _source.Clear();
                for (int i = 0; i < notes.Length; i++)
                {
                    var n = notes[i];
                    if (time < n.MusicScoreInfo.time) continue;
                    Vector2 body = BodyLanes(n, time);
                    float lane = (body.x + body.y) * 0.5f;
                    int laneIndex = Mathf.Min(10, Mathf.FloorToInt(lane));
                    Vector3 world = Vector3.Lerp(Position(laneIndex), Position(laneIndex + 1), lane - laneIndex);
                    int finger = i + 1;
                    if (keepSides && time < notes[1].MusicScoreInfo.time) finger = lane < 5.5f ? 1 : 2;
                    if (keepSides && time >= notes[1].MusicScoreInfo.time)
                    {
                        Vector2 otherBody = BodyLanes(notes[1 - i], time);
                        float otherLane = (otherBody.x + otherBody.y) * 0.5f;
                        finger = lane < otherLane || (lane == otherLane && i == 0) ? 1 : 2;
                    }
                    _source.Add(Touch(finger, world, INPUT_TIME + time, begun[i] ? InputTouchPhase.Moved : InputTouchPhase.Began));
                    begun[i] = true;
                }
                _logic.OnInput();
                foreach (var child in preCut)
                {
                    Assert.That(_logic.Input.JudgmentNotes, Has.No.Member(child), $"frame={frame} pre-cut tick={child.MusicScoreInfo.time} takes no input");
                    Assert.That((child.State, child.Result), Is.EqualTo((NoteState.Done, NoteResult.None)),
                        $"frame={frame} pre-cut tick={child.MusicScoreInfo.time} stays closed without a verdict");
                }

                for (int i = 0; i < notes.Length; i++)
                    if (begun[i])
                    {
                        if (notes[i] is FrictionLongNote) { Assert.That(notes[i].State, Is.EqualTo(NoteState.InputBegan).Or.EqualTo(NoteState.Input),
                            $"frame={frame} time={time} note={notes[i].Id} lane={notes[i].LaneStartF}..{notes[i].LaneEndF} finger={notes[i].HasFinger}"); } else { LongNoteGraceTests.AssertHeldBody(notes[i],
                            $"frame={frame} time={time} note={notes[i].Id} lane={notes[i].LaneStartF}..{notes[i].LaneEndF} finger={notes[i].HasFinger}"); }
                        foreach (var child in notes[i].NoteList)
                            // Points before a practice cut are closed silently, without a verdict.
                            if (child is LongHoldCombo && child.MusicScoreInfo.time >= start && child.MusicScoreInfo.time < time)
                                Assert.That(child.Result, Is.EqualTo(NoteResult.Perfect), $"frame={frame} time={time} tick={child.MusicScoreInfo.time}");
                    }
            }
        }

        /// <summary>Where the authored body is at <paramref name="time"/>: the drawn segment, curve controls skipped.</summary>
        private static Vector2 BodyLanes(LongNote bar, float time)
        {
            INote from = bar;
            INote to = bar.ChildNote;
            foreach (var v in bar.ViewNoteList.Skip(1))
            {
                if (v.IsSkip) continue;
                if (v.MusicScoreInfo.time >= time) { to = v; break; }
                from = v;
            }
            float rate = Mathf.Clamp01(LiveConfig.GetNoteLineParentProgress(time, from, to));
            return new Vector2(Mathf.Lerp(from.DefaultLeftLane, to.DefaultLeftLane, rate),
                Mathf.Lerp(from.DefaultRightLane, to.DefaultRightLane, rate));
        }

        private static LiveTouchSample Touch(int id, Vector3 position, double time = INPUT_TIME,
            InputTouchPhase phase = InputTouchPhase.Began)
        {
            // Deliberately different: judging must use supplied world coordinates, not screen coordinates.
            return new LiveTouchSample(id, new Vector2(800f, 600f), position, time, phase, new Vector2(3f, 4f));
        }


        private CountingNormalNote Arrange(float frameTime = 0f, params CountingNormalNote[] additionalNotes)
        {
            var note = new CountingNormalNote(1, 0f, LANE);
            var notes = new NoteBase[additionalNotes.Length + 1];
            notes[0] = note;
            Array.Copy(additionalNotes, 0, notes, 1, additionalNotes.Length);
            // Supply only the chart and empty views, avoiding Setup's storage, camera and asset loading.
            // Candidate construction and all judgment stages still run through real OnUpdate / OnInput.
            _logic.Session.MusicScore = new MusicScore(new[] { Info(0f) }, Array.Empty<EventBase>(), notes);
            _logic.Notes.Bind(notes);
            _logic.Session.NoteDisplayTimeOffset = 1f;
            _logic.Session.Views = Array.Empty<LiveViewBase>();
            _logic.OnUpdate(frameTime, INPUT_TIME);
            return note;
        }

        private void AssertRejectedThenAcceptFreshTouch(CountingNormalNote note)
        {
            NoteState before = note.State;
            _logic.OnInput();
            Assert.That(note.State, Is.EqualTo(before));
            Assert.That(note.Result, Is.EqualTo(NoteResult.None));
            Assert.That(note.JudgmentCalls, Is.Zero);
            _source.Clear();
            _source.Add(Touch(2, Position()));
            _logic.OnInput();
            Assert.That(note.Result, Is.EqualTo(NoteResult.Perfect), "In-lane control must traverse the judge table.");
            Assert.That(note.JudgmentCalls, Is.EqualTo(1));
        }

        [Test]
        public void OnTimeTouchJudgesPerfect()
        {
            var note = Arrange();
            _source.Add(Touch(1, Position()));
            _logic.OnInput();
            Assert.That(note.Result, Is.EqualTo(NoteResult.Perfect));
            Assert.That(note.State, Is.EqualTo(NoteState.Done));
            Assert.That(note.JudgmentCalls, Is.EqualTo(1));
        }

        [TestCase(NoteCategory.Long, false)]
        [TestCase(NoteCategory.FrictionLong, false)]
        [TestCase(NoteCategory.FrictionHideLong, false)]
        [TestCase(NoteCategory.Long, true)]
        [TestCase(NoteCategory.FrictionLong, true)]
        [TestCase(NoteCategory.FrictionHideLong, true)]
        public void ContinuousInputKeepsBothMovingHoldsThroughOverlap(NoteCategory category, bool nested)
        {
            var notes = new LongNote[2];
            for (int i = 0; i < 2; i++)
            {
                int left = i == 0 ? 2 : 6;
                int right = left + (nested ? 1 : 2);
                int endLeft = nested ? (i == 0 ? 2 : 4) : (i == 0 ? 6 : 2);
                int endRight = nested ? (i == 0 ? 8 : 5) : endLeft + 2;
                notes[i] = category == NoteCategory.Long
                    ? new LongNote(Info(0), i, left, right, category, NoteType.Default, 1, 0)
                    : category == NoteCategory.FrictionLong
                        ? new FrictionLongNote(Info(0), i, left, right, category, NoteType.Default, null, 1)
                        : new FrictionHideLongNote(Info(0), i, left, right, category, NoteType.Default, null, 1);
                for (int tick = 1; tick < 24; tick++)
                    notes[i].AddHoldCombo(new LongHoldCombo(Info(tick * 0.125f), NoteType.Default, 1, 0));
                notes[i].AddNoteListAndSetupChildNote(new NormalNote(Info(3), 100 + i, endLeft, endRight, NoteCategory.Normal, 1, NoteType.Default, 0));
                notes[i].LineType = i == 0 ? NoteLineType.EaseIn : NoteLineType.EaseOut;
            }
            _logic.Session.MusicScore = new MusicScore(new[] { Info(0) }, Array.Empty<EventBase>(), notes);
            _logic.Notes.Bind(notes);
            _logic.Session.NoteDisplayTimeOffset = 1f;
            _logic.Session.Views = Array.Empty<LiveViewBase>();
            for (int frame = 0; frame < 180; frame++)
            {
                // EditMode executes these simulated frames in one engine frame. Age the last input
                // explicitly so the real Excute path sees the previous-frame MissMesh boundary.
                if (frame > 0)
                    foreach (var note in notes)
                        typeof(LongNote).GetField("lastInputTime", BindingFlags.Instance | BindingFlags.NonPublic)
                            .SetValue(note, frame / 60f - 1f);
                float time = frame / 60f;
                _logic.OnUpdate(time, INPUT_TIME + time);
                _source.Clear();
                for (int i = 0; i < 2; i++)
                {
                    // Follow the rendered center, calculated independently from the mutable judge lanes.
                    float rate = LiveConfig.GetNoteLineCenterProgress(time / 3f, notes[i]);
                    float startCenter = (notes[i].DefaultLeftLane + notes[i].DefaultRightLane) * 0.5f;
                    float endCenter = (notes[i].ChildNote.DefaultLeftLane + notes[i].ChildNote.DefaultRightLane) * 0.5f;
                    float lane = Mathf.Lerp(startCenter, endCenter, rate);
                    int laneIndex = Mathf.FloorToInt(lane);
                    Vector3 world = Vector3.Lerp(Position(laneIndex), Position(laneIndex + 1), lane - laneIndex);
                    _source.Add(Touch(i + 1, world, INPUT_TIME + time,
                        frame == 0 ? InputTouchPhase.Began : InputTouchPhase.Moved));
                }
                _logic.OnInput();
                foreach (var note in notes)
                {
                    // Trace heads finalize their first touch in the following Excute call.
                    Assert.That(note.HasFinger, Is.True, $"frame={frame} note={note.Id}");
                    if (frame > 0)
                        if (note is FrictionLongNote) { Assert.That(note.State, Is.EqualTo(NoteState.InputBegan).Or.EqualTo(NoteState.Input), $"frame={frame} note={note.Id}"); } else { LongNoteGraceTests.AssertHeldBody(note, $"frame={frame} note={note.Id}"); }
                    foreach (var child in note.NoteList)
                        if (child is LongHoldCombo && child.MusicScoreInfo.time < time)
                            Assert.That(child.Result, Is.EqualTo(NoteResult.Perfect), $"frame={frame} note={note.Id} tick={child.MusicScoreInfo.time}");
                }
            }
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void OnTimeWindowBoundaryIsInclusive(int side)
        {
            var note = Arrange(side * LiveConfig.OnTimeWindowHalfSeconds);
            _source.Add(Touch(1, Position()));
            _logic.OnInput();
            Assert.That(note.Result, Is.EqualTo(NoteResult.Perfect));
            Assert.That(note.Description, Is.EqualTo(NoteResultDescription.Just));
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void PerfectOutsideOnTimeWindowReportsFastOrLate(int side)
        {
            var note = Arrange(side * (LiveConfig.OnTimeWindowHalfSeconds + 0.0001f));
            _source.Add(Touch(1, Position()));
            _logic.OnInput();
            Assert.That(note.Result, Is.EqualTo(NoteResult.Perfect));
            Assert.That(note.Description, Is.EqualTo(side < 0 ? NoteResultDescription.Fast : NoteResultDescription.Late));
        }

        [Test]
        public void TouchThreeTenthsLateFallsOutsideWindowAndMisses()
        {
            var note = Arrange(0.3f);
            Assert.That(note.Result, Is.EqualTo(NoteResult.None), "Expiry waits for the input pass.");
            _source.Add(Touch(1, Position()));
            _logic.OnInput();
            Assert.That(note.CalcNoteResult(0.3f), Is.EqualTo(NoteResult.Miss));
            Assert.That(note.JudgmentCalls, Is.Zero);
            Assert.That(note.Result, Is.EqualTo(NoteResult.Miss));
            Assert.That(note.State, Is.EqualTo(NoteState.Done));
        }

        [TestCase(1f, 0.1f, 0.1f, NoteResult.Perfect)]
        [TestCase(1f, 0.25f, 0.1f, NoteResult.Perfect)]
        [TestCase(2f, 0.25f, 0.1f, NoteResult.Perfect)]
        [TestCase(1f, 0.26f, 0.24f, NoteResult.Miss)]
        public void BufferedPressUsesItsSampleTimeWhenTheFrameCrossesTheWindow(
            float speed, float frameTime, float sampleTime, NoteResult expected)
        {
            using var harness = new LiveHarness();
            var tap = new NormalNote(Info(0.1f), 1, 2, 2, NoteCategory.Normal, speed, NoteType.Default, 0f);
            var bar = new LongNote(Info(0.1f), 2, 8, 8, NoteCategory.Long, NoteType.Default, speed, 0f);
            bar.AddNoteListAndSetupChildNote(new FrictionHideNote(Info(0.102f), 3, 8, 8,
                NoteCategory.Hidden, null, NoteType.Default, speed, 0f));
            harness.Arrange(new MusicScore(new[] { Info(0f) }, Array.Empty<EventBase>(), new NoteBase[] { tap, bar }));
            harness.Step(0f, INPUT_TIME);

            harness.Step(frameTime, INPUT_TIME + frameTime,
                LiveHarness.Touch(1, Position(2), INPUT_TIME + sampleTime),
                LiveHarness.Touch(2, Position(8), INPUT_TIME + sampleTime));

            Assert.That(tap.Result, Is.EqualTo(expected));
            Assert.That(bar.Head.Result, Is.EqualTo(expected));
        }

        [Test]
        public void TouchAboveJudgmentToleranceLeavesNoteUnchanged()
        {
            var note = Arrange();
            _source.Add(Touch(1, Position() + Vector3.up));
            AssertRejectedThenAcceptFreshTouch(note);
        }

        [TestCase(0, -1)]
        [TestCase(11, 1)]
        public void TouchOutsideOuterLaneLeavesNoteUnchanged(int edgeLane, int direction)
        {
            var note = Arrange();
            // Make the target the edge lane as well: rejection cannot be explained by a different lane.
            note.LaneStart = note.LaneEnd = edgeLane;
            note.LaneStartF = note.LaneEndF = edgeLane;
            note.JudgeLaneStart = note.JudgeLaneEnd = edgeLane;
            _source.Add(Touch(1, Position(edgeLane) + Vector3.right * direction));
            var before = note.State;
            _logic.OnInput();
            Assert.That(note.State, Is.EqualTo(before));
            Assert.That(note.Result, Is.EqualTo(NoteResult.None));
            Assert.That(note.JudgmentCalls, Is.Zero);
            _source.Clear();
            _source.Add(Touch(2, Position(edgeLane)));
            _logic.OnInput();
            Assert.That(note.Result, Is.EqualTo(NoteResult.Perfect));
        }

        [Test]
        public void HeldTouchDoesNotPressASecondNote()
        {
            var next = new CountingNormalNote(2, 0.02f, LANE);
            var first = Arrange(0f, next);
            _source.Add(Touch(1, Position()));
            _logic.OnInput();
            Assert.That(first.Result, Is.EqualTo(NoteResult.Perfect));
            Assert.That(next.Result, Is.EqualTo(NoteResult.None));

            _logic.OnUpdate(0.02f, INPUT_TIME);
            _logic.OnInput(); // same Began sample/time must become Moved
            _source.Clear();
            _source.Add(Touch(1, Position(), INPUT_TIME + 0.02d, InputTouchPhase.Stationary));
            _logic.OnInput();
            Assert.That(_logic.TapCount, Is.EqualTo(1));
            Assert.That(next.Result, Is.EqualTo(NoteResult.None));
            Assert.That(next.JudgmentCalls, Is.Zero);

            _source.Clear();
            _source.Add(Touch(2, Position(), INPUT_TIME + 0.02d));
            _logic.OnInput();
            Assert.That(next.Result, Is.EqualTo(NoteResult.Perfect));
            Assert.That(_logic.TapCount, Is.EqualTo(2));
        }

        [Test]
        public void OlderSampleForSameTouchIdIsIgnored()
        {
            var note = Arrange();
            _source.Add(Touch(1, Position(), INPUT_TIME + 1d, InputTouchPhase.Moved));
            _logic.OnInput();
            _source.Clear();
            _source.Add(Touch(1, Position()));
            AssertRejectedThenAcceptFreshTouch(note);
            Assert.That(_logic.TapCount, Is.EqualTo(1));
        }

        [Test]
        public void EndedTouchIdCannotPressAgainUntilInputIsRefreshed()
        {
            var note = Arrange();
            _source.Add(Touch(1, Position(), INPUT_TIME, InputTouchPhase.Ended));
            _logic.OnInput();
            _source.Clear();
            _source.Add(Touch(1, Position(), INPUT_TIME + 0.01d));
            AssertRejectedThenAcceptFreshTouch(note);
            Assert.That(_logic.TapCount, Is.EqualTo(1));
        }

        [Test]
        public void TwoTouchesOnOneNoteInvokeJudgmentOnlyOnce()
        {
            var note = Arrange();
            _source.Add(Touch(1, Position()));
            _source.Add(Touch(2, Position()));
            _logic.OnInput();
            Assert.That(note.Result, Is.EqualTo(NoteResult.Perfect));
            Assert.That(note.State, Is.EqualTo(NoteState.Done));
            Assert.That(note.JudgmentCalls, Is.EqualTo(1));
            Assert.That(_logic.TapCount, Is.EqualTo(2));
        }

        [Test]
        public void SimultaneousPressesOnOneKeyPublishOnce()
        {
            var note = Arrange();
            _source.Add(Touch(2, Position()));
            _source.Add(Touch(1, Position()));
            _logic.OnInput();
            Assert.That(note.JudgmentCalls, Is.EqualTo(1));
            Assert.That(note.Result, Is.EqualTo(NoteResult.Perfect));
        }

        [Test]
        public void AMovedFingerCannotPressAnOrdinaryKey()
        {
            var note = Arrange();
            _source.Add(Touch(1, Position(), INPUT_TIME, InputTouchPhase.Moved));
            _logic.OnInput();
            Assert.That(note.JudgmentCalls, Is.Zero);
            Assert.That(note.Result, Is.EqualTo(NoteResult.None));
            Assert.That(note.State, Is.Not.EqualTo(NoteState.Done));
        }

        [Test]
        public void SimultaneousPressesOnSeparateKeysBothPublish()
        {
            var right = new CountingNormalNote(2, 0f, 8);
            var left = Arrange(0f, right);
            _source.Add(Touch(1, Position()));
            _source.Add(Touch(2, Position(8)));
            _logic.OnInput();
            Assert.That(left.JudgmentCalls, Is.EqualTo(1));
            Assert.That(right.JudgmentCalls, Is.EqualTo(1));
        }

        [Test]
        public void MovingForeignFingerDoesNotNominateAHeldBar()
        {
            var bar = new LongNote(Info(0), 1, 4, 5, NoteCategory.Long, NoteType.Default, 1, 0);
            bar.AddNoteListAndSetupChildNote(new NormalNote(Info(3), 2, 4, 5, NoteCategory.Normal, 1, NoteType.Default, 0));
            bar.SetStateUnnotice(NoteState.Scrolling);
            var touch = new LiveTouch { fingerId = 1, touchId = 1, phase = InputTouchPhase.Began };
            bar.Judgment(ref touch, 4.5f);
            Assert.That(bar.HasFinger, Is.True);
            Assert.That(LiveCandidatePipeline.IsPressStep(bar), Is.False);
            var notes = new System.Collections.Generic.List<NoteBase> { bar };
            var input = new LiveLogic.InputTmp { Lane = 4.5f, Touch = new LiveTouch { fingerId = 2, touchId = 2, phase = InputTouchPhase.Moved } };
            new LiveCandidatePipeline().Collect(notes, new System.Collections.Generic.List<LiveLogic.InputTmp> { input },
                null, null);
            Assert.That(input.CandidateNotes, Is.Empty);
            Assert.That(bar.HasFinger, Is.True);
        }
    }
}
