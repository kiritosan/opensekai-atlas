using System;
using System.Collections.Generic;
using NUnit.Framework;
using Sekai.Core.Live;
using Sekai.Live;
using TMPro;
using UnityEngine;
using InputTouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace OpenSekai.Tests.EditMode.Live
{
    /// <summary>
    /// The touch-point overlay must see what judging sees: the router reports each sample's world position
    /// and resolved lane, and the overlay draws that position.
    /// </summary>
    public sealed class LiveTouchOverlayTests
    {
        private const int LANE = 4;
        private const double INPUT_TIME = 10d;
        private LiveHarness _harness;
        private ILiveTouchObserver _previousObserver;
        private GameObject _parent;

        [SetUp]
        public void SetUp()
        {
            _previousObserver = LiveInputRouter.TouchObserver;
            _harness = new LiveHarness();
            var info = new MusicScoreInfo(0, 0f, 0f, 120f, 4f, 1f, 1f);
            var note = new NormalNote(info, 1, LANE, LANE, NoteCategory.Normal, 1f, NoteType.Default, 0f);
            _harness.Arrange(new MusicScore(new[] { info }, Array.Empty<EventBase>(), new NoteBase[] { note }));
        }

        [TearDown]
        public void TearDown()
        {
            if (_parent != null) UnityEngine.Object.DestroyImmediate(_parent);
            _harness.Dispose();
            LiveInputRouter.TouchObserver = _previousObserver;
        }

        [Test]
        public void TheRouterReportsTheLaneJudgingResolved()
        {
            var recorder = new Recorder();
            LiveInputRouter.TouchObserver = recorder;
            Vector2 onLane = LiveConfig.JudgmentPositions[LANE];

            _harness.Step(0f, INPUT_TIME, LiveHarness.Touch(1, onLane, INPUT_TIME));

            Assert.That(recorder.Samples, Has.Count.EqualTo(1));
            Sample sample = recorder.Samples[0];
            Assert.That(sample.TouchId, Is.EqualTo(1));
            Assert.That(sample.Phase, Is.EqualTo(InputTouchPhase.Began));
            Assert.That(sample.Lane, Is.EqualTo(LANE).Within(1e-4f));
            Assert.That(sample.AboveLine, Is.False);
            Assert.That((Vector2)sample.Position, Is.EqualTo(onLane));
        }

        [Test]
        public void ATouchThatStartsAboveTheLineIsReportedAsAboveForItsWholeLife()
        {
            var recorder = new Recorder();
            LiveInputRouter.TouchObserver = recorder;
            Vector2 onLane = LiveConfig.JudgmentPositions[LANE];
            Vector2 above = onLane + new Vector2(0f, 5f);

            _harness.Step(0f, INPUT_TIME, LiveHarness.Touch(1, above, INPUT_TIME));
            // Sliding down onto the line keeps it excluded, as legacy charts remember the start height.
            _harness.Step(0.02f, INPUT_TIME + 0.02,
                LiveHarness.Touch(1, onLane, INPUT_TIME + 0.02, InputTouchPhase.Moved, new Vector2(0f, -5f)));

            Assert.That(recorder.Samples, Has.Count.EqualTo(2));
            foreach (Sample sample in recorder.Samples)
            {
                Assert.That(float.IsNegativeInfinity(sample.Lane), sample.Phase.ToString());
                Assert.That(sample.AboveLine, Is.True, sample.Phase.ToString());
            }
        }

        [Test]
        public void TheOverlayDrawsTheJudgedPositionAndLane()
        {
            _parent = new GameObject("Live root");
            LiveTouchOverlay overlay = LiveTouchOverlay.Create(_parent.transform, null, null);
            Assert.That(LiveInputRouter.TouchObserver, Is.SameAs(overlay));

            var position = new Vector3(1.5f, -2.25f, 99f);
            overlay.Observe(7, position, InputTouchPhase.Began, 3.42f, false);

            SpriteRenderer dot = Array.Find(overlay.GetComponentsInChildren<SpriteRenderer>(), r => r.gameObject.activeSelf);
            Assert.That(dot, Is.Not.Null);
            Assert.That((Vector2)dot.transform.position, Is.EqualTo(new Vector2(1.5f, -2.25f)));
            Assert.That(dot.transform.position.z, Is.EqualTo(_parent.transform.position.z), "drawn at the lanes' depth");
            Assert.That(dot.GetComponentInChildren<TextMeshPro>().text, Is.EqualTo("3.4"));

            overlay.Observe(7, position, InputTouchPhase.Moved, float.NegativeInfinity, true);
            Assert.That(dot.GetComponentInChildren<TextMeshPro>().text, Is.EqualTo("UP"));
            overlay.Observe(7, position, InputTouchPhase.Moved, float.NegativeInfinity, false);
            Assert.That(dot.GetComponentInChildren<TextMeshPro>().text, Is.EqualTo("OUT"));

            overlay.Clear();
            Assert.That(dot.gameObject.activeSelf, Is.False);
            // Leaving the router happens in OnDestroy, which Unity calls only in play mode; TearDown
            // restores the slot here.
        }

        private readonly struct Sample
        {
            internal Sample(int touchId, Vector3 position, InputTouchPhase phase, float lane, bool aboveLine)
            {
                TouchId = touchId;
                Position = position;
                Phase = phase;
                Lane = lane;
                AboveLine = aboveLine;
            }

            internal int TouchId { get; }
            internal Vector3 Position { get; }
            internal InputTouchPhase Phase { get; }
            internal float Lane { get; }
            internal bool AboveLine { get; }
        }

        private sealed class Recorder : ILiveTouchObserver
        {
            internal List<Sample> Samples { get; } = new List<Sample>();

            public void Observe(int touchId, Vector3 worldPosition, InputTouchPhase phase, float lane, bool aboveLine) =>
                Samples.Add(new Sample(touchId, worldPosition, phase, lane, aboveLine));
        }
    }
}
