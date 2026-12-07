using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sekai;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;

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
