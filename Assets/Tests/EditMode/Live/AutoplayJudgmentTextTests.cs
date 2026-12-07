using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenSekai.Shared.Live;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.Tests.EditMode.Live
{
	/// <summary>
	/// In an autoplay session the friction stretch of DEINOS grades nothing but silent markers: the
	/// hidden carriers publish no result, and the generated interior points are skipped by the
	/// judgement presentation. That left the AUTO popup frozen for seconds, because no text was
	/// refreshed at all. The text refreshes now; the effect stays off, as before.
	/// </summary>
	public sealed class AutoplayJudgmentTextTests
	{
		// The friction stretch the report names: bars 78-79, where only markers are graded.
		private const float WINDOW_START = 98.5f;
		private const float WINDOW_END = 101.5f;

		[Test]
		public void TheFrictionStretchRefreshesTheAutoPopup()
		{
			var recorder = Run(out _);
			int refreshes = recorder.TextEvents.Count(entry => entry >= WINDOW_START && entry <= WINDOW_END);

			Assert.That(refreshes, Is.GreaterThanOrEqualTo(3),
				$"only {refreshes} judgement texts were refreshed between {WINDOW_START} s and {WINDOW_END} s");
		}

		[Test]
		public void OnlyACarriersMarkerRefreshesTheText()
		{
			var recorder = Run(out _);

			NoteBase judged = recorder.TextNotes.FirstOrDefault(note => note.ParentNote is NoteBase parent && parent.HasJudgment);
			Assert.That(judged, Is.Null, judged == null
				? ""
				: $"a marker of a bar that speaks for itself refreshed the text twice: id={judged.Id}");
		}

		[Test]
		public void ASilentMarkerStillNeverPlaysItsEffect()
		{
			Run(out List<NoteBase> effectNotes);

			NoteBase skipInEffect = effectNotes.FirstOrDefault(note => note.IsSilentMarker);
			Assert.That(skipInEffect, Is.Null,
				skipInEffect == null ? "" : $"a silent marker reached the effect path: id={skipInEffect.Id}");
		}

		private static RecordingView Run(out List<NoteBase> effectNotes)
		{
			MusicScore score = AutoplayCompletionTests.LoadFixture("deinos-phainein");
			using var harness = new LiveHarness();
			harness.Arrange(score, auto: true);
			var recorder = new GameObject("judgement-text-recorder").AddComponent<RecordingView>();
			try
			{
				harness.BindViews(recorder);
				float end = score.NoteArray.Max(note => note.MusicScoreInfo.time) + 2f;
				for (float now = 0f; now < end; now += 1f / 60f)
				{
					harness.OnUpdate(now, 10d + now);
					harness.Logic.OnAutoInput();
				}
			}
			finally
			{
				Object.DestroyImmediate(recorder.gameObject);
			}

			effectNotes = recorder.EffectNotes;
			return recorder;
		}

		private sealed class RecordingView : LiveViewBase
		{
			internal readonly List<float> TextEvents = new();
			internal readonly List<NoteBase> TextNotes = new();
			internal readonly List<NoteBase> EffectNotes = new();

			public override void JudgmentNote(NoteBase note)
			{
				if (note != null)
				{
					EffectNotes.Add(note);
				}
			}

			public override void JudgmentText(NoteBase note)
			{
				if (note != null)
				{
					TextEvents.Add(note.MusicScoreInfo.time);
					TextNotes.Add(note);
				}
			}
		}
	}
}
