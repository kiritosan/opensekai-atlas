using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sekai;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace OpenSekai.Tests.EditMode.Live
{
	/// <summary>
	/// A skipped chart connection is an attach point: the chart leaves its lane to the bar's curve, and the
	/// editor and the original game both draw and judge it. It was taken for a hidden point, which drew
	/// nothing in play while the practice seek still drew its diamond. A hidden connection still draws
	/// nothing.
	/// </summary>
	public sealed class InteriorPointViewTests
	{
		// A hold from lanes 1-3 to 7-9 and a hidden-trace hold on 9-11, each with two attach points
		// written at lanes 0-11 as the editor saves them.
		private const string ATTACH_FIXTURE = "attach-points";
		private const string GRID_FIXTURE = "grid-connections";

		private static List<ConnectionNote> AttachPoints(MusicScore score) =>
			score.NoteArray.SelectMany(root => root.NoteList).OfType<ConnectionNote>().Where(point => point.IsSkip).ToList();

		[Test]
		public void AnAttachPointIsDrawnInPlay()
		{
			MusicScore score = AutoplayCompletionTests.LoadFixture(ATTACH_FIXTURE);
			List<ConnectionNote> points = AttachPoints(score);
			Assert.That(points, Has.Count.EqualTo(4));

			Running recorder = Run(score, null);

			foreach (ConnectionNote point in points)
				Assert.That(recorder.Spawned, Has.Member(point), $"the attach point at {point.MusicScoreInfo.time:F3}s gets its diamond");
		}

		[Test]
		public void AnAttachPointSitsOnItsBarNotOnTheLanesTheChartWrote()
		{
			MusicScore score = AutoplayCompletionTests.LoadFixture(ATTACH_FIXTURE);
			ConnectionNote first = AttachPoints(score).OrderBy(point => point.MusicScoreInfo.time).First();

			// A quarter of the way from 1-3 to 7-9.
			Assert.That(first.LaneStartF, Is.EqualTo(2.5f).Within(1e-3f));
			Assert.That(first.LaneEndF, Is.EqualTo(4.5f).Within(1e-3f));
		}

		[Test]
		public void AnAttachPointIsJudgedCountedAndScoresAMillionOnAuto()
		{
			MusicScore score = AutoplayCompletionTests.LoadFixture(ATTACH_FIXTURE);
			List<ConnectionNote> points = AttachPoints(score);
			foreach (ConnectionNote point in points)
				Assert.That(((LongNote)point.ParentNote).JudgedPoints, Has.Member(point));

			var bundle = Resources.Load<LiveBundleBuildData>("live/config/LiveBundleBuildData");
			var scoreLogic = new ScoreLogic(bundle);
			Run(score, scoreLogic);

			foreach (ConnectionNote point in points)
				Assert.That(point.Result, Is.EqualTo(NoteResult.Auto), $"autoplay answers the attach point at {point.MusicScoreInfo.time:F3}s");
			Assert.That(scoreLogic.Score.totalComboCount, Is.EqualTo(LiveUtility.CalculateTotalComboCount(score)));
			Assert.That(scoreLogic.Score.autoCount, Is.EqualTo(scoreLogic.Score.totalComboCount));
			Assert.That(scoreLogic.Score.totalScore, Is.EqualTo(1000000));
		}

		// The normal bar of attach-points: 0.5 s to 1 s, attach points at 0.625 s and 0.875 s.
		private static LongNote AttachBar(MusicScore score) =>
			score.NoteArray.OfType<LongNote>().Single(bar => bar.MusicScoreInfo.time < 0.75f);

		[Test]
		public void AnAttachPointIsHitByHoldingTheBar()
		{
			MusicScore score = AutoplayCompletionTests.LoadFixture(ATTACH_FIXTURE);
			LongNote bar = AttachBar(score);
			ConnectionNote[] points = AttachPoints(score).Where(point => point.ParentNote == bar).OrderBy(point => point.MusicScoreInfo.time).ToArray();
			Assert.That(points, Has.Length.EqualTo(2));
			Assert.That(points.All(point => point.UsesHoldPointJudgment), Is.True, "an attach point is judged like any visible point on the bar");

			ScoreLogic scoreLogic = HoldBar(score, bar, releaseAt: float.PositiveInfinity);

			foreach (ConnectionNote point in points)
				Assert.That(point.Result, Is.EqualTo(NoteResult.Perfect), $"holding the bar answers the attach point at {point.MusicScoreInfo.time:F3}s");
			Assert.That(scoreLogic.Score.missCount, Is.Zero);
		}

		[Test]
		public void AnAttachPointLeftByAnEarlyReleaseIsAMiss()
		{
			MusicScore score = AutoplayCompletionTests.LoadFixture(ATTACH_FIXTURE);
			LongNote bar = AttachBar(score);
			ConnectionNote[] points = AttachPoints(score).Where(point => point.ParentNote == bar).OrderBy(point => point.MusicScoreInfo.time).ToArray();

			// Let go between the two points. The bar's hold grace (LongNote.HoldGraceSeconds, 50 ms) runs out at
			// 0.75 s, before the second point's contact window opens (0.875 s - 5 frames), so the bar was never
			// held inside that window and the point closes it as a Miss.
			HoldBar(score, bar, releaseAt: 0.70f);

			Assert.That(points[0].Result, Is.EqualTo(NoteResult.Perfect), "the point passed while held is hit");
			Assert.That(points[1].Result, Is.EqualTo(NoteResult.Miss), "the point after the release is missed");
		}

		[Test]
		public void AReleaseWhoseGraceReachesTheContactWindowStillHitsTheAttachPoint()
		{
			MusicScore score = AutoplayCompletionTests.LoadFixture(ATTACH_FIXTURE);
			LongNote bar = AttachBar(score);
			ConnectionNote second = AttachPoints(score).Where(point => point.ParentNote == bar).OrderBy(point => point.MusicScoreInfo.time).Last();

			// Lifted on the 0.783 s frame: the 50 ms grace keeps the bar held until ~0.833 s, which overlaps the
			// point's early contact (from 0.792 s). An early contact is kept (HoldPointNote.ObserveBarContact), so
			// the point is hit even though the finger is gone by the time it arrives; the tail is still missed.
			HoldBar(score, bar, releaseAt: 0.78f);

			Assert.That(second.Result, Is.EqualTo(NoteResult.Perfect));
			Assert.That(bar.NoteList[bar.NoteList.Count - 1].Result, Is.EqualTo(NoteResult.Miss), "the released tail is not answered");
		}

		[Test]
		public void AnAttachPointOfABarNeverHeldIsAMiss()
		{
			MusicScore score = AutoplayCompletionTests.LoadFixture(ATTACH_FIXTURE);
			LongNote bar = AttachBar(score);
			ConnectionNote[] points = AttachPoints(score).Where(point => point.ParentNote == bar).OrderBy(point => point.MusicScoreInfo.time).ToArray();

			// A visible point is hit by the bar being held (HoldPointNote.ObserveBarContact), not by where the finger
			// is; a bar nobody presses holds nothing, so each attach point closes its window as a Miss.
			ScoreLogic scoreLogic = HoldBar(score, bar, releaseAt: float.PositiveInfinity, press: false);

			foreach (ConnectionNote point in points)
				Assert.That(point.Result, Is.EqualTo(NoteResult.Miss), $"the attach point at {point.MusicScoreInfo.time:F3}s is missed");
			Assert.That(scoreLogic.Score.missCount, Is.GreaterThanOrEqualTo(points.Length));
		}

		/// <summary>
		/// Presses <paramref name="bar"/>'s head on time and keeps one finger on the middle of its body as the
		/// body moves, lifting it at <paramref name="releaseAt"/> or at the end; the clock only moves forward.
		/// </summary>
		private static ScoreLogic HoldBar(MusicScore score, LongNote bar, float releaseAt, bool press = true)
		{
			var bundle = Resources.Load<LiveBundleBuildData>("live/config/LiveBundleBuildData");
			using var harness = new LiveHarness();
			var scoreLogic = new ScoreLogic(bundle);
			harness.Arrange(score, new NoteBase[] { bar });
			harness.Logic.scoreLogic = scoreLogic;
			scoreLogic.Setup(null, score);
			harness.BindViews();

			float head = bar.MusicScoreInfo.time;
			float tail = bar.NoteList[bar.NoteList.Count - 1].MusicScoreInfo.time;
			float lift = Mathf.Min(releaseAt, tail);
			bool lifted = false;
			int first = Mathf.FloorToInt((head - 0.1f) * 60f);
			int last = Mathf.CeilToInt((tail + 0.5f) * 60f);
			for (int frame = first; frame <= last; frame++)
			{
				float now = frame / 60f;
				double input = 10d + now;
				Vector3 position = LiveConfig.NativeLanePosition((bar.BodyLaneStart + bar.BodyLaneEnd) * 0.5f);
				if (!press || now < head - 0.5f / 60f || lifted) harness.Step(now, input);
				else if (now < head + 0.5f / 60f) harness.Step(now, input, LiveHarness.Touch(1, position, input, TouchPhase.Began));
				else if (now < lift - 0.5f / 60f) harness.Step(now, input, LiveHarness.Touch(1, position, input, TouchPhase.Moved));
				else
				{
					harness.Step(now, input, LiveHarness.Touch(1, position, input, TouchPhase.Ended));
					lifted = true;
				}
			}

			return scoreLogic;
		}

		[Test]
		public void AHiddenConnectionNeverSpawnsAView()
		{
			MusicScore score = AutoplayCompletionTests.LoadFixture(GRID_FIXTURE);
			HiddenConnectionNote hidden = score.NoteArray.SelectMany(root => root.NoteList).OfType<HiddenConnectionNote>().Single();

			Running recorder = Run(score, null);

			Assert.That(recorder.Spawned, Has.No.Member(hidden), "a hidden point draws nothing");
		}

		private static Running Run(MusicScore score, ScoreLogic scoreLogic)
		{
			using var harness = new LiveHarness();
			var recorder = new GameObject("interior-point-recorder").AddComponent<Running>();
			try
			{
				harness.Arrange(score, auto: true);
				if (scoreLogic != null)
				{
					harness.Logic.scoreLogic = scoreLogic;
					scoreLogic.Setup(null, score);
				}
				harness.BindViews(recorder);
				for (float now = 0f; now < 3f; now += 1f / 60f)
				{
					harness.OnUpdate(now, 10d + now);
					harness.Logic.OnAutoInput();
				}
			}
			finally
			{
				Object.DestroyImmediate(recorder.gameObject);
			}

			return recorder;
		}

		private sealed class Running : LiveViewBase
		{
			internal readonly List<NoteBase> Spawned = new();

			public override void SpawnNote(NoteBase note)
			{
				if (note != null)
				{
					Spawned.Add(note);
				}
			}
		}
	}
}
