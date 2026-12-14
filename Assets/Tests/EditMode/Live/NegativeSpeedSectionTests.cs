using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using Sekai.Core.Live;
using Sekai.Live;

namespace OpenSekai.Tests.EditMode.Live
{
	/// <summary>
	/// The stretch of DEINOS where the chart plays with a negative scroll speed and then zero: bar 37
	/// holds -325, falls to -0.02 by bar 37.242, hits exactly 0 at bar 37.25 and climbs back to 1.0 by
	/// bar 37.797. The display lead is the window divided by the span average, and that average crosses
	/// zero there - measured for the note at t=48.000: the lead swings 3.49 s, 5.35 s, 6.97 s, 14.1 s,
	/// 2.34 s, 0.88 s, 0.44 s and then 6.45 s in the space of four seconds, and the drawn progress
	/// swings with it from +0.72 to -1.98 and back to +0.81.
	///
	/// What kept that from being visible was the walk's own fence: it stopped at the first note still
	/// outside its own lead, so the notes of bar 38 could not become due before bar 37's. The appearance
	/// table dropped the fence, and those notes came due at 42.733 - 5.27 s early - then jumped from
	/// progress -2.016 to +0.807 in the frame the playhead crossed the negative event (46.749). That is
	/// the burst of keys that are not in the chart, and the bars travelling up from under the line.
	/// </summary>
	public sealed class NegativeSpeedSectionTests
	{
		[Test]
		public void DelayedPictureKeepsTheTailAndKeyTogetherBeforeASpeedJump()
		{
			var score = AutoplayCompletionTests.LoadFixture("tail-speed-jump");
			using var harness = new LiveHarness();
			float previousLead = LiveConfig.ViewLeadSeconds;
			var host = new UnityEngine.GameObject("tail at speed jump");
			try
			{
				LiveConfig.ViewLeadSeconds = -0.05f;
				harness.Arrange(score, displayTimeOffset: 0.5f);
				harness.BindViews();
				var bar = score.NoteArray.OfType<LongNote>().Single();
				var tail = (NoteBase)bar.TailNote;
				var key = score.NoteArray.Single(n => n is NormalNote);
				float now = tail.MusicScoreInfo.time + 0.01f;
				harness.OnUpdate(now, now + 10d);
				float time = now + LiveConfig.ViewLeadSeconds;
				Assert.That(tail.CalcTimeOffset(tail), Is.LessThan(0.001f));
				var line = host.AddComponent<Sekai.NoteLineView>();
				line.Setup(null, "longNoteLine.png", 1f);
				line.Add(bar);
				line.Excute(time);
				var vertices = host.GetComponent<UnityEngine.MeshFilter>().sharedMesh.vertices;
				Assert.That(vertices.Length, Is.GreaterThanOrEqualTo(8));
				float expectedY = UnityEngine.Mathf.Lerp(LiveConfig.SpawnPosition.y, LiveConfig.JudgmentPositions[0].y,
					LiveConfig.GetNoteViewProgress(0.92f));
				Assert.That(vertices[vertices.Length - 1].y, Is.EqualTo(expectedY).Within(0.001f));
				Assert.That(LiveConfig.ViewProgressOf(key, time), Is.EqualTo(0.92f).Within(0.001f));
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(host);
				LiveConfig.ViewLeadSeconds = previousLead;
			}
		}

		[TestCase(0f)]
		[TestCase(-0.03f)]
		public void ReversalTakesTheTailOffScreenAndBringsItBackWithTheBody(float lead)
		{
			var score = AutoplayCompletionTests.LoadFixture("reverse-tail");
			using var harness = new LiveHarness();
			float previousLead = LiveConfig.ViewLeadSeconds;
			var host = new UnityEngine.GameObject("reversing tail");
			try
			{
				LiveConfig.ViewLeadSeconds = lead;
				harness.Arrange(score, displayTimeOffset: 0.65f, auto: true);
				harness.BindViews();
				var bar = score.NoteArray.OfType<LongNote>().Single();
				var tail = bar.TailNote;
				var key = host.AddComponent<Sekai.DefaultNoteView>();
				key.Setup(LiveConfig.SpawnPosition, LiveConfig.JudgmentPositions, 1f);
				key.Spawn(tail, 0f);
				for (int frame = 0; frame <= 180; frame++)
				{
					float now = 118f + frame / 120f;
					harness.OnUpdate(now, now + 10d);
					harness.Logic.OnAutoInput();
					float time = now + lead;
					key.Move(time);
					if (time < 118.35f) continue;
					// At the stop the tail is 0.6 s above the line. It retreats for
					// 0.3 s, then approaches again. Only the first 0.65 s fit.
					float travel = time < 118.8f ? 0.6f : time < 119.1f ? time - 118.2f : 120f - time;
					if (UnityEngine.Mathf.Abs(travel - 0.65f) < 0.001f) continue;
					Assert.That(key.transform.localScale.x > 0f, Is.EqualTo(travel < 0.65f),
						$"tail at {time:F4}, travel {travel:F4}, cached progress {tail.Progress:F4}");
				}
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(host);
				LiveConfig.ViewLeadSeconds = previousLead;
			}
		}

		[TestCase(0.65f, 0f)]
		[TestCase(1.65f, 0f)]
		[TestCase(1.65f, -0.03f)]
		[TestCase(1.65f, 0.03f)]
		public void OpeningReversalClearsKeysThatRetreatBeforeTheStop(float window, float lead)
		{
			var score = AutoplayCompletionTests.LoadFixture("opening-reversal");
			using var harness = new LiveHarness();
			float previousLead = LiveConfig.ViewLeadSeconds;
			try
			{
				LiveConfig.ViewLeadSeconds = lead;
				harness.Arrange(score, displayTimeOffset: window, auto: true);
				harness.BindViews();
				var bar = score.NoteArray.OfType<LongNote>().First();
				var keys = score.NoteArray.Where(n => n.MusicScoreInfo.time <= 5.41f).Append(bar.TailNote).ToArray();
				for (int frame = 0; frame <= 480; frame++)
				{
					float now = frame / 120f;
					harness.OnUpdate(now, now + 10d);
					harness.Logic.OnAutoInput();
					float time = now + lead;
					foreach (var key in keys)
					{
						if (time < 1.45f)
						{
							Assert.That(LiveConfig.IsKeyVisible(key, time), Is.False);
							continue;
						}
						if (time < 1.8f || time > 3.5f) continue;
						// At the stop the nine 75 ms steps from 0.1 to 0.9 leave
						// 0.3375 s of travel before the first pair at 4.2 s.
						float travel = key.MusicScoreInfo.time - 4.2f + 0.3375f - UnityEngine.Mathf.Max(0f, 2.1f - time);
						if (UnityEngine.Mathf.Abs(travel - window) < 0.001f) continue;
						Assert.That(LiveConfig.IsKeyVisible(key, time), Is.EqualTo(travel < window),
							$"key {key.MusicScoreInfo.time:F3} at {time:F4}, travel {travel:F4}, cached {key.Progress:F4}");
					}
				}
			}
			finally
			{
				LiveConfig.ViewLeadSeconds = previousLead;
			}
		}

		private const float FIRST_BAR = 37f;
		private const float LAST_BAR = 39f;

		[Test]
		public void NotesInTheNegativeSpeedSectionDoNotTeleport()
		{
			MusicScore score = AutoplayCompletionTests.LoadFixture("deinos-phainein");
			NoteBase[] notes = score.NoteArray.Where(note => note != null).ToArray();
			var worstJump = new Dictionary<NoteBase, float>();
			var detail = new Dictionary<NoteBase, string>();
			var lastProgress = new Dictionary<NoteBase, float>();

			using (var harness = new LiveHarness())
			{
				harness.Arrange(score);
				float end = notes.Max(note => note.MusicScoreInfo.time) + 3f;
				const float FRAME = 1f / 60f;
				for (float now = 0f; now < end; now += FRAME)
				{
					harness.OnUpdate(now, 10d + now);
					harness.Logic.OnAutoInput();
					foreach (NoteBase note in notes)
					{
						if (note.State == NoteState.Wait)
						{
							continue;
						}

						if (lastProgress.TryGetValue(note, out float previous))
						{
							float jump = System.Math.Abs(note.Progress - previous);
							if (jump > worstJump.GetValueOrDefault(note))
							{
								worstJump[note] = jump;
								detail[note] = $"jumped {previous:F3} -> {note.Progress:F3} at {now:F3}s (lead {note.offsetTime:F4}s)";
							}
						}

						lastProgress[note] = note.Progress;
					}
				}
			}

			// A frame of drawing moves a note by a few hundredths of its travel. Anything past a fifth of
			// the screen is a teleport, not motion.
			var offenders = notes
				.Where(note => InSection(note) && worstJump.GetValueOrDefault(note) > 0.2f)
				.Select(note => $"{note.GetType().Name} id={note.Id} t={note.MusicScoreInfo.time:F3}: "
					+ $"{worstJump[note]:F3} ({detail[note]})")
				.ToArray();

			Assert.That(offenders.Take(8), Is.Empty,
				$"{offenders.Length} notes teleported inside bars {FIRST_BAR}..{LAST_BAR}:\n  "
				+ string.Join("\n  ", offenders.Take(8)));
		}

		[Test]
		public void NotesInTheNegativeSpeedSectionAreNotLookedAtSecondsEarly()
		{
			// The same region, seen as "when did the frame loop first touch this note". With the fence the
			// notes of bar 38 were first looked at between 1.25 s and 1.88 s before their own time; without
			// it they came due 5.27 s early, while the notes in front of them were still untouched.
			MusicScore score = AutoplayCompletionTests.LoadFixture("deinos-phainein");
			NoteBase[] notes = score.NoteArray.Where(note => note != null).ToArray();
			var firstSeen = new Dictionary<NoteBase, float>();

			using (var harness = new LiveHarness())
			{
				harness.Arrange(score);
				float end = notes.Max(note => note.MusicScoreInfo.time) + 3f;
				const float FRAME = 1f / 60f;
				for (float now = 0f; now < end; now += FRAME)
				{
					harness.OnUpdate(now, 10d + now);
					harness.Logic.OnAutoInput();
					foreach (NoteBase note in notes)
					{
						if (note.State != NoteState.Wait && !firstSeen.ContainsKey(note))
						{
							firstSeen[note] = now;
						}
					}
				}
			}

			var early = notes
				.Where(note => InSection(note) && firstSeen.ContainsKey(note))
				.Where(note => note.MusicScoreInfo.time - firstSeen[note] > 2.5f)
				.Select(note => $"{note.GetType().Name} id={note.Id} t={note.MusicScoreInfo.time:F3}"
					+ $" first looked at {firstSeen[note]:F3}s ({note.MusicScoreInfo.time - firstSeen[note]:F2}s early)")
				.ToArray();

			Assert.That(early.Take(8), Is.Empty,
				$"{early.Length} notes were looked at seconds before the chart reached them:\n  "
				+ string.Join("\n  ", early.Take(8)));
		}

		[TestCase(6f)]
		[TestCase(10.6f)]
		public void ForwardKeysAfterTheReversalDoNotAppearBeforeIt(float speed)
		{
			var score = AutoplayCompletionTests.LoadFixture("deinos-phainein-device");
			using var harness = new LiveHarness();
			float previousWindow = LiveConfig.CacheSpeedTime;
			try
			{
				LiveConfig.CacheSpeedTime = 0f;
				harness.Arrange(score, displayTimeOffset: LiveConfig.GetNoteDisplayOffsetTime(speed), auto: true);
				harness.BindViews();
				float reversal = score.GetTimeFromBar(37, 0f);
				float firstForwardKey = score.GetTimeFromBar(38, 0f);
				var keys = score.NoteArray.SelectMany(root => root.NoteList)
					.Where(n => (n is NormalNote || n is LongNote) && n.IsVisible && n.MusicScoreInfo.time >= firstForwardKey
						&& n.MusicScoreInfo.time < firstForwardKey + 4f)
					.Distinct().ToArray();

				int visibleSamples = 0, mostAfterTheSpike = 0;
				for (int frame = 0; frame <= 8142; frame++)
				{
					float now = frame / 165f;
					harness.OnUpdate(now, now + 10d);
					harness.Logic.OnAutoInput();
					harness.Logic.OnView();
					if (frame < 7056) continue;
					int visibleNow = 0;
					foreach (var key in keys)
					{
						float due = key.MusicScoreInfo.time;
						if (due <= now || key.State == NoteState.Done || !LiveConfig.IsKeyVisible(key, now))
							continue;

						visibleSamples++;
						visibleNow++;
						Assert.That(now, Is.GreaterThanOrEqualTo(reversal), $"early {key.Id} on frame {frame}");
						Assert.That(key.IsNegativeSpeed, Is.False, $"reversed {key.Id} on frame {frame}");
						float lead = key.CalcTimeOffset(key);
						Assert.That(key.Progress, Is.EqualTo(1f - (due - now) / lead).Within(0.005f),
							$"stale {key.GetType().Name} {key.Id} on frame {frame}");
					}
					if (now > reversal && now < reversal + 0.1f)
						mostAfterTheSpike = System.Math.Max(mostAfterTheSpike, visibleNow);
				}
				Assert.That(visibleSamples, Is.GreaterThan(0));
				// The spike lands the keys of bar 38 just above the line before the reversal pushes them back
				// up; at 10.6 only three of them stay on screen and the rest leave at the top within 0.25 s.
				Assert.That(mostAfterTheSpike, Is.GreaterThanOrEqualTo(7), "keys on screen right after the spike");
			}
			finally
			{
				LiveConfig.CacheSpeedTime = previousWindow;
			}
		}
		private sealed class BarMeshView : Sekai.Core.Live.LiveViewBase
		{
			internal Sekai.NoteLineView Lines;

			public override void SpawnNote(NoteBase note)
			{
				if (note is LongNote bar) Lines.Add(bar);
			}

			public override void UnspawnNote(NoteBase note)
			{
				if (note is LongNote bar) Lines.Remove(bar);
			}
		}

		[TestCase(1f)]
		[TestCase(6f)]
		[TestCase(10.6f)]
		public void DeinosReversalDoesNotDrawFutureHoldBodiesBelowTheLine(float speed)
		{
			var score = AutoplayCompletionTests.LoadFixture("deinos-phainein-device");
			using var harness = new LiveHarness();
			var host = new UnityEngine.GameObject("DEINOS hold mesh");
			var view = host.AddComponent<BarMeshView>();
			float cached = LiveConfig.CacheSpeedTime;
			try
			{
				view.Lines = host.AddComponent<Sekai.NoteLineView>();
				view.Lines.Setup(null, "longNoteLine.png", 1f);
				LiveConfig.CacheSpeedTime = 0f;
				harness.Arrange(score, displayTimeOffset: LiveConfig.GetNoteDisplayOffsetTime(speed), auto: true);
				harness.BindViews(view);
				var vertices = new List<UnityEngine.Vector3>();
				bool drewBeforeReversal = false, drewAfterReversal = false;
				float reversal = score.GetTimeFromBar(37, 0f);
				// At 165 Hz these samples span ticks 65000..75000 of the 190 BPM chart.
				for (int frame = 0; frame <= 8142; frame++)
				{
					float now = frame / 165f;
					harness.OnUpdate(now, now + 10d);
					harness.Logic.OnAutoInput();
					harness.Logic.OnView();
					if (frame < 7056) continue;
					view.Lines.Excute(now);
					foreach (var filter in host.GetComponentsInChildren<UnityEngine.MeshFilter>())
					{
						if (!filter.GetComponent<UnityEngine.MeshRenderer>().enabled) continue;
						filter.sharedMesh.GetVertices(vertices);
						float bottom = vertices.Min(v => v.y);
						Assert.That(bottom, Is.GreaterThanOrEqualTo(LiveConfig.JudgmentPositions[0].y - 0.001f),
							$"frame {frame}, chart {now:F5}s, speed {speed}");
						drewBeforeReversal |= now < reversal;
						drewAfterReversal |= now > reversal;
					}
				}
				Assert.That(drewBeforeReversal && drewAfterReversal, Is.True);
			}
			finally
			{
				LiveConfig.CacheSpeedTime = cached;
				UnityEngine.Object.DestroyImmediate(host);
			}
		}
		/// <summary>
		/// IF = Infinity (issue #22) stops the chart at 8 s, runs it backwards from 9 s and forwards again
		/// from 10 s. The keys right after it wait out the stop where it left them - the one at 11 s on the
		/// line, the one at 11.5 s half a second above it - get pushed back up and come down again. The
		/// Community build draws all of that; this build used to hide such a key until it came back in.
		/// </summary>
		[TestCase(6f)]
		[TestCase(10.6f)]
		public void KeysWaitOutAStopWhereItLeftThem(float speed)
		{
			var score = AutoplayCompletionTests.LoadFixture("stop-and-push-back");
			using var harness = new LiveHarness();
			float previousWindow = LiveConfig.CacheSpeedTime;
			try
			{
				LiveConfig.CacheSpeedTime = 0f;
				float window = LiveConfig.GetNoteDisplayOffsetTime(speed);
				harness.Arrange(score, displayTimeOffset: window, auto: true);
				harness.BindViews();
				// Travel above the line during the stop, in seconds at speed 1.
				var waiting = new (float time, float travel)[] { (11f, 0f), (11.5f, 0.5f), (12.5f, 1.5f), (14f, 3f) };
				var keys = waiting.Select(w => score.NoteArray.First(n => UnityEngine.Mathf.Abs(n.MusicScoreInfo.time - w.time) < 1e-3f)).ToArray();
				int drawn = 0;
				for (int frame = 0; frame <= 9 * 60; frame++)
				{
					float now = frame / 60f;
					harness.OnUpdate(now, now + 10d);
					harness.Logic.OnAutoInput();
					harness.Logic.OnView();
					if (now < 8.05f || now > 8.95f) continue;
					for (int i = 0; i < keys.Length; i++)
					{
						bool onScreen = waiting[i].travel < window;
						Assert.That(LiveConfig.IsKeyVisible(keys[i], now), Is.EqualTo(onScreen),
							$"key at {waiting[i].time}s, {waiting[i].travel}s above the line, frame {frame} ({now:F3}s)");
						if (!onScreen) continue;
						drawn++;
						Assert.That(keys[i].IsNegativeSpeed, Is.False, $"key at {waiting[i].time}s drawn under the line");
						Assert.That(keys[i].Progress, Is.EqualTo(1f - waiting[i].travel / window).Within(0.01f),
							$"key at {waiting[i].time}s, frame {frame} ({now:F3}s)");
					}
				}
				Assert.That(drawn, Is.GreaterThan(0));
			}
			finally
			{
				LiveConfig.CacheSpeedTime = previousWindow;
			}
		}

		/// <summary>
		/// The pair at 11.5 s waits out the stop half a second above the line and is pushed back up from
		/// 9 s. With the short window of speed 10.6 that takes it off the top until 10.9 s; its simultaneous
		/// line used to stay behind at the far end of the lanes, drawn where the keys were last seen.
		/// </summary>
		[TestCase(6f)]
		[TestCase(10.6f)]
		public void ASimultaneousLineLeavesTheScreenWithItsKeys(float speed)
		{
			var score = AutoplayCompletionTests.LoadFixture("stop-and-push-back");
			using var harness = new LiveHarness();
			var host = new UnityEngine.GameObject("pushed-back pair");
			float previousWindow = LiveConfig.CacheSpeedTime;
			try
			{
				LiveConfig.CacheSpeedTime = 0f;
				float window = LiveConfig.GetNoteDisplayOffsetTime(speed);
				harness.Arrange(score, displayTimeOffset: window, auto: true);
				harness.BindViews();
				var pair = score.NoteArray.Where(n => UnityEngine.Mathf.Abs(n.MusicScoreInfo.time - 11.5f) < 1e-3f).ToArray();
				Assert.That(pair.Length, Is.EqualTo(2));
				Assert.That(pair[0].PairNote, Is.SameAs(pair[1]));
				var view = host.AddComponent<Sekai.PairNoteLineView>();
				view.Setup();
				foreach (var key in pair) view.Add(key);
				var mesh = host.GetComponent<UnityEngine.MeshFilter>().sharedMesh;
				int drawn = 0, hidden = 0;
				for (int frame = 0; frame <= 11 * 60; frame++)
				{
					float now = frame / 60f;
					harness.OnUpdate(now, now + 10d);
					harness.Logic.OnAutoInput();
					harness.Logic.OnView();
					view.Execute(now);
					float travel = TravelToStopAndPushBackKey(now, 11.5f);
					if (now < 8.05f || now > 11.3f || UnityEngine.Mathf.Abs(travel - window) < 0.02f) continue;
					bool onScreen = travel < window;
					bool lineDrawn = mesh.vertices.Any(v => v != UnityEngine.Vector3.zero);
					Assert.That(lineDrawn, Is.EqualTo(onScreen),
						$"{travel:F3}s above the line with a {window:F3}s window, frame {frame} ({now:F3}s)");
					if (onScreen) drawn++;
					else hidden++;
				}
				Assert.That(drawn, Is.GreaterThan(0));
				Assert.That(hidden > 0, Is.EqualTo(speed > 10f), "only the short window loses the pair off the top");
			}
			finally
			{
				LiveConfig.CacheSpeedTime = previousWindow;
				UnityEngine.Object.DestroyImmediate(host);
			}
		}

		/// <summary>
		/// A reversal chart with a key that scrolls at 200 x its own speed 10000 (Designant.): the key comes
		/// on screen at its own hit, so its approach start rounds to the hit time and the capped lead was 0.
		/// A zero lead skipped the display gate and drew the key at progress 1, so the full-width rub sat on
		/// the judgement line from the first frame of the chart, a hundred seconds before its time.
		/// </summary>
		[TestCase(6f)]
		[TestCase(10.6f)]
		public void AKeyThatJumpsOnAtItsHitIsNotDrawnBeforeIt(float speed)
		{
			var score = AutoplayCompletionTests.LoadFixture("instant-key");
			using var harness = new LiveHarness();
			float previousWindow = LiveConfig.CacheSpeedTime;
			try
			{
				LiveConfig.CacheSpeedTime = 0f;
				harness.Arrange(score, displayTimeOffset: LiveConfig.GetNoteDisplayOffsetTime(speed), auto: true);
				harness.BindViews();
				NoteBase key = score.NoteArray.Single(n => n is FrictionNote);
				float hit = key.MusicScoreInfo.time;
				Assert.That(hit - key.ScrollApproachStart, Is.LessThan(1e-5f),
					"the fixture must reproduce an approach start that rounds onto the hit");
				for (int frame = 0; ; frame++)
				{
					float now = frame / 60f;
					if (now >= hit - 0.05f) break;
					harness.OnUpdate(now, now + 10d);
					harness.Logic.OnAutoInput();
					harness.Logic.OnView();
					// The frame loop looks a display window ahead, so the key may go live inside that window,
					// but only at a progress that keeps it off the top of the screen.
					if (key.State != NoteState.Wait)
						Assert.That(key.Progress, Is.LessThan(0f), $"key at {now:F3}s, {hit - now:F3}s before its hit");
					Assert.That(LiveConfig.IsKeyVisible(key, now), Is.False, $"key drawn at {now:F3}s");
				}
				for (int frame = 0; frame < 60; frame++)
				{
					float now = hit - 0.05f + frame / 60f;
					harness.OnUpdate(now, now + 10d);
					harness.Logic.OnAutoInput();
					harness.Logic.OnView();
				}
				Assert.That(key.State, Is.EqualTo(NoteState.Done), "autoplay still hits the key");
			}
			finally
			{
				LiveConfig.CacheSpeedTime = previousWindow;
			}
		}

		/// <summary>
		/// A slide's connection point in a reversed section that nobody takes, left to run past its time until
		/// its late window closes. Its position is held on the judgement line there, but the key view used to
		/// set its scale before that hold, so the scale kept growing (up to about 14 x at progress 2): the 1.1.0
		/// report of giant slide diamonds sitting side by side at the line.
		/// </summary>
		[Test]
		public void AReversedConnectionPointPastItsTimeKeepsItsSize()
		{
			var score = AutoplayCompletionTests.LoadFixture("reversed-slide-point");
			ConnectionNote point = score.NoteArray.SelectMany(root => root.NoteList).OfType<ConnectionNote>().Single();
			using var harness = new LiveHarness();
			var host = new UnityEngine.GameObject("reversed connection point");
			try
			{
				harness.Arrange(score);
				harness.BindViews();
				var view = host.AddComponent<Sekai.LongNoteView>();
				view.Setup(LiveConfig.SpawnPosition, LiveConfig.JudgmentPositions, 1f);
				view.Spawn(point, 0f);
				int pastItsTime = 0;
				for (int frame = 0; frame < 240 && point.State != NoteState.Done; frame++)
				{
					float now = point.MusicScoreInfo.time - 2f + frame / 60f;
					harness.OnUpdate(now, now + 10d);
					harness.Logic.OnInput();
					harness.Logic.OnView();
					if (point.State == NoteState.Done || !LiveConfig.IsKeyVisible(point, now)) continue;
					view.Move(now);
					if (now <= point.MusicScoreInfo.time) continue;

					pastItsTime++;
					Assert.That(point.IsNegativeSpeed, Is.True, "the fixture must scroll the point backwards");
					Assert.That(view.transform.localScale.x, Is.LessThanOrEqualTo(1f + 1e-4f),
						$"point {now - point.MusicScoreInfo.time:F3}s past its time");
				}

				Assert.That(pastItsTime, Is.GreaterThan(0), "the point must still be drawn after its time for the check to mean anything");
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(host);
			}
		}

		// Seconds of scroll at speed 1 between the playhead and a key of stop-and-push-back: speed 1, then 0
		// from 8 s, -1 from 9 s and 1 again from 10 s.
		private static float TravelToStopAndPushBackKey(float now, float due)
		{
			float[] starts = { float.NegativeInfinity, 8f, 9f, 10f };
			float[] speeds = { 1f, 0f, -1f, 1f };
			float travel = 0f;
			for (int i = 0; i < starts.Length; i++)
			{
				float from = UnityEngine.Mathf.Max(starts[i], now);
				float to = UnityEngine.Mathf.Min(i + 1 < starts.Length ? starts[i + 1] : float.PositiveInfinity, due);
				if (to > from) travel += (to - from) * speeds[i];
			}
			return travel;
		}

		private static bool InSection(NoteBase note) =>
			note.MusicScoreInfo.bar >= FIRST_BAR && note.MusicScoreInfo.bar < LAST_BAR;
	}
}
