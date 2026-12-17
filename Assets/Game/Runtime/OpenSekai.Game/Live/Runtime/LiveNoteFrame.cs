using Sekai.Live;
using UnityEngine;

namespace Sekai.Core.Live
{
	internal sealed class LiveNoteFrame
	{
		private readonly LiveLogic _logic;
		private readonly LiveSessionState _session;
		private readonly LiveInputRouter _input;
		private readonly LivePresentationBridge _presentation;
		private readonly System.Action<NoteBase> _visitNativeVisual;
		private double _viewChartTime;

		internal LiveNoteFrame(LiveLogic logic, LiveSessionState session, LiveInputRouter input, LivePresentationBridge presentation)
		{
			_logic = logic;
			_session = session;
			_input = input;
			_presentation = presentation;
			_visitNativeVisual = PreloadNativeVisual;
			ViewOffset = CalcViewOffset;
		}

		private MusicScoreInfo Frame => _logic.currentFrameInfo;

		internal void PreviewPractice(double viewTime)
		{
			_viewChartTime = viewTime;
			// This runs on the discontinuity, never in steady-state playback. Reconstruct the
			// visible slice without advancing a judgment, event, input or effect.
			foreach (NoteBase root in _session.Notes.Notes)
			{
				if (root.State == NoteState.Done) continue;
				foreach (NoteBase note in root.NoteList)
				{
					if (note.NativeScroll != null || note.State == NoteState.Done) continue;
					// A paused frame shows only what is still on its way. The picture can lead the
					// judgment clock, and a key in that gap would be drawn beyond the line.
					if (note is not LongNote && note.MusicScoreInfo.time < _viewChartTime) continue;
					float lead = DisplayOffsetForFrame(note, note.IsHighSpeedNote);
					if (lead <= 0f || note.MusicScoreInfo.time - PreloadTime > lead + PRELOAD_MARGIN_SECONDS) continue;
					note.PreviewPosition(Frame, lead);
					if (note is LongNote bar) bar.PreviewLanes(Frame);
					PreloadView(note, lead);
				}
			}
			_session.Notes.WalkNativeVisuals(_viewChartTime, _visitNativeVisual);
		}

		internal void TickViews()
		{
			_presentation.PresentDue(_session.Views);
			_presentation.TickTailKeys(LiveConfig.HasVisualLatency ? (float)_presentation.ViewTime : Frame.time);
			_presentation.TickRetiring(Frame);
		}

		/// <summary>
		/// The state block of the frame: sample the clock, advance the timeline and the skill, let
		/// autoplay answer what is already due, then walk the notes. It does not touch the view - that is
		/// the third block, and it runs after the touch block has settled this frame of judgement.
		/// </summary>
		internal void UpdateState(float scoreInfoTime, double currentGameTime, float? viewChartTime)
		{
			bool isActive = _logic.Result <= 2;
			_logic.currentFrameInfo = _logic.Clock.Sample(_session.MusicScore, scoreInfoTime, currentGameTime, isActive);
			_viewChartTime = viewChartTime ?? (Frame.time + LiveConfig.ViewLeadSeconds);
			_presentation.BeginFrame(Frame.time, _viewChartTime, _session.Views);
			if (!isActive)
			{
				// Nothing is judged and no input arrives any more, so the view is the only thing left
				// in the frame; there is no later step for it to wait for.
				TickViews();
				return;
			}

			_input.BeginFrame();
			_session.UpdateEvents(_logic.Clock.Frame);
			_session.SkillLogic?.Update(_logic.currentGameTime);

			// Autoplay answers every note at its own time, and that answer has to exist before the walk:
			// the walk turns anything already past its window into a Miss, so a frame that skipped time
			// (a hitch, the first frame after the chart loaded) missed notes autoplay never got to see.
			// Judging here is the same pass AutoUpdate runs; a note already settled is skipped, so the
			// controller's call after this frame is a no-op.
			if (_session.IsAuto)
			{
				_session.AdvanceAutoJudgment(_logic.currentFrameInfo, skipDecoration: true);
			}

			UpdateNotes();
			_session.Notes.WalkNativeVisuals(_viewChartTime, _visitNativeVisual);
			if (_session.IsAuto)
			{
				_logic.ApplyFrameOutcome();
			}
		}

		/// <summary>Autoplay has no touch block: the automatic answer stands in for it.</summary>
		internal void AutoUpdate()
		{
			_session.AdvanceAutoJudgment(_logic.Clock.Frame);
			_session.Notes.TickHeads(Frame.time);
			_logic.ApplyFrameOutcome();
		}

		internal void UpdateNotes()
		{
			// A head is a press candidate for as long as the head is open, not for as long as its bar is on
			// screen. The walk below only visits bars that are still playing, and a short bar is done a few
			// milliseconds after its head - which took the rest of the head's 125 ms window with it, so a
			// press that landed after that had nothing to answer. Registering from the head list keeps the
			// promise the head makes: it answers inside its own window, whatever the body is doing.
			System.Collections.Generic.List<LongNoteHead> openHeads = _session.Notes.PendingHeads;
			for (int i = 0; i < openHeads.Count; i++)
			{
				LongNoteHead head = openHeads[i];
				if (head != null && head.Candidate.IsAnswerable)
				{
					_input.Register(head.Candidate);
				}
			}

			// Register open ends during the walk, then keep advancing them after their bodies finish.
			_session.Notes.WalkNotes(ScanNote);
			_session.Notes.WalkHighSpeedNotes(ScanHighSpeedNote);
			_session.Notes.TickTails(AdvancePendingTail);
			if (!_session.IsAuto)
			{
				foreach (NoteBase tail in _session.Notes.PendingTails)
				{
					if (tail.ParentNote is LongNote bar && bar.HasManagedTail)
					{
						if (!_input.JudgmentNotes.Contains(bar))
						{
							_input.Register(bar);
						}
					}
					else if (!_input.JudgmentNotes.Contains(tail))
					{
						_input.Register(tail);
					}
				}
			}
		}

		internal void SettleExpiredPresses()
		{
			for (int i = 0; i < _input.JudgmentNotes.Count; i++)
			{
				NoteBase note = _input.JudgmentNotes[i];
				if (note is NormalNote normal && LiveCandidatePipeline.IsPressStep(normal))
				{
					normal.SettleExpiredPress(Frame.time);
				}
			}

			_session.Notes.TickHeads(Frame.time);
		}

		private void AdvanceNote(NoteBase note, float offsetTime)
		{
			if (note.IsDecoration && note.NativeScroll != null && note is not LongNote)
			{
				note.AdvanceNote(Frame, offsetTime, settleTimeout: false);
			}
			else if (!_session.IsAuto && note is LongNote bar && bar.PublishesHeadMiss)
			{
				bar.AdvanceBeforeInput(Frame, offsetTime);
			}
			else if (!_session.IsAuto && note is NormalNote normal
				&& (normal.IsIndependentRelease || LiveCandidatePipeline.IsPressStep(normal)))
			{
				note.AdvanceNote(Frame, offsetTime, settleTimeout: false);
			}
			else if (!_session.IsAuto && IsFlickTail(note))
			{
				// A lone tail flick is settled by its swipe rule after the input pass, like a bar's end.
				note.AdvanceNote(Frame, offsetTime, settleTimeout: false);
			}
			else
			{
				note.Excute(Frame, offsetTime);
			}
		}

		/// <summary>An end graded by <see cref="FlickTailJudge"/>: a flick end or a friction flick end.</summary>
		private static bool IsFlickTail(NoteBase note) =>
			note is FlickNote { JudgesAsFlickTail: true } or FrictionFlickNote { JudgesAsFlickTail: true };

		/// <summary>
		/// One normal note on its display frame. Returns <see cref="LiveNoteSession.Scan.Stop"/> once the
		/// array has reached notes that are still too far ahead, which ends the walk for this frame.
		/// </summary>
		private LiveNoteSession.Scan ScanNote(NoteBase note)
		{
			if (note.IsHighSpeedNote)
			{
				return LiveNoteSession.Scan.Skip;
			}

			float offsetTime = DisplayOffsetForFrame(note, highSpeed: false);
			if (IsTooFarAheadForDisplayHighSpeed(offsetTime, note))
			{
				return PreloadAheadOfLogic(note, offsetTime);
			}
			PreloadView(note, offsetTime);
			AdvanceNote(note, offsetTime);
			RegisterOpenHead(note);

			// Decoration notes need to be processed after Excute to check OffsetJudgeTime
			if (note.IsDecoration && note.State != NoteState.Done && ShouldTriggerDecorationJudgment(note))
			{
				DecorationJudgment(note);
			}

			if (note.State != NoteState.Done && (!note.IsDecoration || PlayableTailOf(note)))
			{
				_input.Register(note);
				if (note is GuideNote { TracksDamageContact: true } damage)
					_input.DamageConnectors.Add(damage);
			}

			return LiveNoteSession.Scan.Handle;
		}

		/// <summary>
		/// Hands the bar's head to the head sweep. The head has its own window and may outlive the bar's
		/// being walked (a tail can end the bar before the head window closes), so it cannot rely on
		/// this scan to reach it every frame.
		/// </summary>
		private void RegisterOpenHead(NoteBase note)
		{
			if (!_session.IsAuto && note is LongNote comboBar)
				_session.Notes.RegisterTailLinkedComboBar(comboBar);

			if (note is LongNote bar && bar.PublishesHeadMiss)
			{
				_session.Notes.RegisterHead(bar.Head);
				// The head is a candidate of its own: the press loop asks this object, so the verdict
				// never travels through the bar's Judgement. The bar stays in the list for the hold
				// coordinator, which finds bars by type. Only a head that is still a key is registered -
				// a settled head is not a note the player can answer any more.
				if (bar.Head.Candidate.IsAnswerable)
				{
					_input.Register(bar.Head.Candidate);
				}
			}

			// A judged end note that judges itself is ticked by the session, not by the bar's note loop, for
			// the same reason: the bar ends on its own time and the note's clock has to outlive that.
			if (note is LongNote judgedBar && (judgedBar.HasIndependentTail || judgedBar.HasManagedTail))
			{
				_session.Notes.RegisterTail(judgedBar.TailNote);
				// Guide and decorative bodies may never reach the hold pass.
				if (!_session.IsAuto && judgedBar.HasIndependentTail && (judgedBar is GuideNote || judgedBar.IsDecoration))
				{
					judgedBar.DetachStandaloneTail(Frame.time);
				}
			}
		}

		private void AdvancePendingTail(NoteBase tail)
		{
			if (tail.ParentNote is LongNote bar && bar.HasManagedTail)
			{
				// A live bar already advances the key. Once the body has ended, keep the key moving
				// while its release or swipe rule owns the remaining judgement window.
				if (bar.State == NoteState.Done)
				{
					float lead = DisplayOffsetForFrame(tail, !Mathf.Approximately(tail.speedRatio, 1f));
					tail.AdvanceNote(Frame, lead, settleTimeout: false);
				}
				return;
			}

			bool highSpeed = !Mathf.Approximately(tail.speedRatio, 1f);
			float offset = DisplayOffsetForFrame(tail, highSpeed);
			bool tooFarAhead = highSpeed
				? IsTooFarAheadForDisplay(offset, tail)
				: IsTooFarAheadForDisplayHighSpeed(offset, tail);
			if (!tooFarAhead)
			{
				PreloadView(tail, offset);
				if (!_session.IsAuto && IsFlickTail(tail))
				{
					// The input pass sees terminal edges before settling swipes or expiring the tail.
					tail.AdvanceNote(Frame, offset, settleTimeout: false);
				}
				else
				{
					tail.Excute(Frame, offset);
				}
			}
		}

		private float DisplayOffsetForFrame(NoteBase note, bool highSpeed)
		{
			bool due = Frame.time >= note.MusicScoreInfo.time;
			if (highSpeed && due)
			{
				return _session.NoteDisplayTimeOffset;
			}

			float offset = CalcTimeOffset(note);
			return due ? Mathf.Abs(offset) : offset;
		}

		/// <summary>
		/// How much earlier than its own display window a note's view is built, so that building it can never
		/// decide where the note first appears.
		/// </summary>
		internal const float PRELOAD_MARGIN_SECONDS = 0.1f;

		/// <summary>
		/// The smallest lead a reversal chart's approach cap may give a key (<see cref="CalcTimeOffset"/>).
		/// Above the float spacing of a song-length time, so the note's progress stays a real number.
		/// </summary>
		internal const float MIN_APPROACH_LEAD_SECONDS = 1e-4f;

		private float PreloadTime => Mathf.Max(Frame.time, (float)_viewChartTime);

		// A leading picture can enter the display window before the logic scan. Prepare
		// its sprite without advancing the note state or registering an input candidate.
		private LiveNoteSession.Scan PreloadAheadOfLogic(NoteBase note, float offsetTime)
		{
			if (_viewChartTime <= Frame.time || IsTooFarAheadForDisplay(offsetTime, note, (float)_viewChartTime))
				return LiveNoteSession.Scan.Stop;
			PreloadView(note, offsetTime);
			return LiveNoteSession.Scan.Handle;
		}

		/// <summary>
		/// Builds the note's view a little before it can be seen. Creating a view is what used to happen at
		/// whatever progress the frame loop reached it at; doing it a fixed 100 ms early means the note is
		/// already there when its window opens, and the drawn position is what decides where it appears.
		/// </summary>
		private void PreloadView(NoteBase note, float offsetTime)
		{
			if (note.NativeScroll != null || note is NextRushHiddenTickNote)
			{
				return;
			}

			if (note.State == NoteState.Done || offsetTime <= 0f)
			{
				return;
			}

			float timeLeft = note.MusicScoreInfo.time - PreloadTime;
			if (timeLeft > offsetTime + PRELOAD_MARGIN_SECONDS)
			{
				return;
			}

			// Idempotent on the view side (the note pool keys off the note), so it can simply be asked every
			// frame of the margin instead of remembering that it was asked.
			if (note.State == NoteState.Wait) note.offsetTime = offsetTime;
			_presentation.Spawn(_session.Views, note, Frame.time);
		}

		private void PreloadNativeVisual(NoteBase note)
		{
			double progress = note.NativeViewProgress(_viewChartTime, out bool hidden);
			bool visible = (note.State != NoteState.Done || note.IsAwaitingJudgmentView(_viewChartTime)) && !hidden && progress > 0 && progress <= LiveConfig.NATIVE_KEY_PROGRESS_END
				&& (note is LongNote || note.IsVisible && (!note.IsDecoration || _viewChartTime < note.NativeTarget.Time));
			if (note is LongNote bar)
			{
				if (bar.ConnectorHeadViewNote is NoteBase marker)
				{
					var previousType = marker.Type;
					if (bar.UpdateConnectorHeadView(_viewChartTime))
					{
						if (previousType != marker.Type) _presentation.Unspawn(_session.Views, marker);
						_presentation.Spawn(_session.Views, marker, Frame.time);
					}
					else
						_presentation.Unspawn(_session.Views, marker);
				}
				double previous = progress;
				bool hideSegment = hidden;
				double previousTime = note.NativeTarget.Time;
				var previousNode = note;
				foreach (var child in bar.LineNoteList)
				{
					if (child is not NoteBase node || node == note || node.NativeScroll == null)
						continue;
					double next = node.NativeViewProgress(_viewChartTime, out bool childHidden);
					var segment = previousNode.NativeConnector;
					bool edgeHidden = segment?.IsHidden(_viewChartTime, hideSegment) ?? hideSegment;
					if (!edgeHidden)
					{
						if (segment?.FullScreen == true)
							visible |= segment.TryFullScreenAlpha(_viewChartTime, previousTime, node.NativeTarget.Time, out _);
						else
						{
							double a = previous, b = next;
							visible |= NextRushConnectorSegment.TryClip(segment, _viewChartTime, previousTime,
								node.NativeTarget.Time, ref a, ref b, out _, out _);
						}
					}
					if (!node.HasNativeAttachment && node.IsVisible && (node.State != NoteState.Done || node.IsAwaitingJudgmentView(_viewChartTime)) && !childHidden
						&& next > 0 && next <= LiveConfig.NATIVE_KEY_PROGRESS_END
						&& _viewChartTime < node.NativeTarget.Time && bar.ViewNoteList.Contains(node))
						_presentation.Spawn(_session.Views, node, Frame.time);
					previous = next;
					previousTime = node.NativeTarget.Time;
					previousNode = node;
					hideSegment = childHidden;
				}
				foreach (var child in bar.ViewNoteList)
				{
					if (child is not NoteBase { HasNativeAttachment: true, IsVisible: true } attached
						|| attached.State == NoteState.Done && !attached.IsAwaitingJudgmentView(_viewChartTime) || _viewChartTime >= attached.NativeTarget.Time)
						continue;
					double next = attached.NativeViewProgress(_viewChartTime, out bool childHidden);
					if (!childHidden && next > 0 && next <= LiveConfig.NATIVE_KEY_PROGRESS_END)
						_presentation.Spawn(_session.Views, attached, Frame.time);
				}
			}
			if (visible)
				_presentation.Spawn(_session.Views, note, Frame.time);
		}

		/// <summary>One high speed note: same shape, its own display lead.</summary>
		private LiveNoteSession.Scan ScanHighSpeedNote(NoteBase note)
		{
			float offsetTime = DisplayOffsetForFrame(note, highSpeed: true);
			if (IsTooFarAheadForDisplay(offsetTime, note))
			{
				return PreloadAheadOfLogic(note, offsetTime);
			}

			PreloadView(note, offsetTime);
			AdvanceNote(note, offsetTime);
			RegisterOpenHead(note);

			if (note.IsDecoration && note.State != NoteState.Done && ShouldTriggerDecorationJudgment(note))
			{
				DecorationJudgment(note);
			}

			if (note.State != NoteState.Done && (!note.IsDecoration || PlayableTailOf(note)))
			{
				_input.Register(note);
			}

			return LiveNoteSession.Scan.Handle;
		}

		private bool ShouldTriggerDecorationJudgment(NoteBase note)
		{
			if (note == null)
			{
				return false;
			}

			// For long notes, trigger at both start and end times
			if (note is LongNote longNote)
			{
				// Trigger at start time (head)
				if (Frame.time >= longNote.MusicScoreInfo.time && longNote.State == NoteState.Scrolling)
				{
					return true;
				}

				// Trigger at end time (tail)
				if (longNote.NoteList != null && longNote.NoteList.Count > 0)
				{
					NoteBase lastChild = longNote.NoteList[longNote.NoteList.Count - 1];
					if (lastChild != null && Frame.time >= lastChild.MusicScoreInfo.time)
					{
						return true;
					}
				}

				return false;
			}

			// For normal notes, trigger at the judgment time
			return Frame.time >= note.MusicScoreInfo.time;
		}

		private void DecorationJudgment(NoteBase note)
		{
			if (note == null || note.State == NoteState.Done)
			{
				return;
			}

			// A decorative note is not judged, exactly like a guide bar: when its time comes it is retired
			// with an internal Pass, and it plays no effect, no sound and no text. It used to be graded
			// Perfect here and handed to the views, so a note nobody played still flashed and clicked.
			if (note is LongNote longNote)
			{
				DecorationLongNoteJudgment(longNote);
				return;
			}

			note.SetJudgeInfoForDecoration(NoteResult.Pass);
			note.SetStateUnnotice(NoteState.Done);
			_presentation.Unspawn(_session.Views, note);
		}

		private void DecorationLongNoteJudgment(LongNote longNote)
		{
			if (longNote == null)
			{
				return;
			}

			// Check if we are at the start or end of the long note
			NoteBase lastChild = longNote.NoteList != null && longNote.NoteList.Count > 0
				? longNote.NoteList[longNote.NoteList.Count - 1]
				: null;

			bool isAtEnd = lastChild != null && Frame.time >= lastChild.MusicScoreInfo.time;
			bool isAtStart = Frame.time >= longNote.MusicScoreInfo.time && longNote.State == NoteState.Scrolling;

			// At start: the head is passed silently and the body keeps showing (the bar is not Done).
			if (isAtStart && !isAtEnd && longNote.Result == NoteResult.None)
			{
				longNote.SetJudgeInfoForDecoration(NoteResult.Pass);
			}

			// 头部触发之后，处理中间的LongHoldCombo自动判定
			if (longNote.NoteList != null && longNote.Result != NoteResult.None)
			{
				foreach (NoteBase childNote in longNote.NoteList)
				{
					// 跳过LongNote自身和尾部，已经处理过
					if (childNote == longNote || childNote == lastChild)
					{
						continue;
					}

					// 只处理LongHoldCombo；谱面标明要判的点自己判，不在这里静默结束
					if (childNote is LongHoldCombo { JudgesByBarContact: false } holdCombo && childNote.State != NoteState.Done)
					{
						// 检查该combo点是否到达判定时间
						if (childNote.MusicScoreInfo.time <= Frame.time)
						{
							// 该combo点没有判定：静默结束，不发声也不出特效
							holdCombo.SetJudgeInfoForDecoration(NoteResult.Pass);
							holdCombo.SetStateUnnotice(NoteState.Done);
						}
					}
				}
			}

			// At end: play end effect using the last child note's type and remove the long note
			// The end note is a real note now and judges itself; settling it here would take the
			// hit away from the player and end the bar before it could be made.
			if (isAtEnd && lastChild != null && lastChild.IsDecoration)
			{
				// The bar ends here; the key at its end is only a decoration and nobody played it, so
				// no tap effect and no hit sound: the bar must never speak for the player.
				longNote.SetStateUnnotice(NoteState.Done);
				_presentation.Unspawn(_session.Views, longNote);
			}
		}

		private bool IsTooFarAheadForDisplayHighSpeed(float timeOffset, NoteBase note)
		{
			return note != null && note.State != NoteState.Scrolling && IsTooFarAheadForDisplay(timeOffset, note);
		}

		/// <summary>
		/// True while the scan may stop here: everything from this note on is still outside the display
		/// window this frame.
		/// </summary>
		/// <remarks>
		/// The gate uses the DISPLAY lead, which shrinks as the scroll speed rises, but a lead can shrink
		/// far below anything a frame can draw: the notes at bar 80.5078 of the shipped chart get a lead of
		/// 0.0007 s because the span behind them holds a 9 ms 799 event. The scan walks notes in chart
		/// order and stops at the first note still outside its lead, so such a note parked the cursor and
		/// the whole stretch behind it was first looked at once the playhead got past - a dozen notes
		/// created in one frame, each at whatever progress it happened to have (p 0.62, 0.04, 0.037 ...).
		/// That is the "notes are generated in the middle of the screen, at a position that keeps moving"
		/// report. The lead is therefore floored at one whole display window: no note can be drawn before
		/// the frame loop has looked at it at least that far ahead.
		///
		/// Nothing about how a note's lead is computed changes here; this only decides how far the walk
		/// goes. Registration into the judgement list is a different question with a fixed lead; see
		/// <see cref="OpenSekai.Shared.Live.JudgeListLead"/> in LiveInputRouter.Register. This gate must
		/// never be reused for registration: doing that is what put a note behind a flick into the list
		/// already past its bad window.
		/// </remarks>
		internal bool IsTooFarAheadForDisplay(float timeOffset, NoteBase note) =>
			IsTooFarAheadForDisplay(timeOffset, note, Frame.time);

		private bool IsTooFarAheadForDisplay(float timeOffset, NoteBase note, float now)
		{
			if (note == null || Mathf.Approximately(timeOffset, 0f))
			{
				return false;
			}

			float lead = Mathf.Max(timeOffset, _session.NoteDisplayTimeOffset);
			if (LiveConfig.PracticeWindowScale > 1f)
				lead = Mathf.Max(lead, OpenSekai.Shared.Live.JudgeListLead.SECONDS * LiveConfig.PracticeWindowScale);
			return now + lead + LiveClock.REFERENCE_FRAME_SECONDS <= note.MusicScoreInfo.time;
		}

		/// <summary>
		/// A decorative bar takes no input itself, but the note at its end is a real note of its
		/// own kind (flick, slide, rub) and has to stay playable, and so do the points the chart plays
		/// on it. Such a bar therefore keeps being fed to the judgement list even though it is decoration.
		/// </summary>
		private static bool PlayableTailOf(NoteBase note)
		{
			return note is LongNote bar && (bar.TailNote is NoteBase { HasJudgment: true } || bar.HasBarContactPoints);
		}

		internal void Spawn(NoteBase note)
		{
			_presentation.Spawn(_session.Views, note, Frame.time);
		}

		internal void Unspawn(NoteBase note)
		{
			_presentation.Unspawn(_session.Views, note);
		}

		internal float CalcTimeOffset(NoteBase note)
		{
			if (note == null)
			{
				return 0f;
			}
			if (note.NativeScroll != null)
				return OpenSekai.Shared.Live.JudgeListLead.SECONDS * LiveConfig.PracticeWindowScale;

			return CalcLegacyOffset(note, Frame);
		}

		// A delayed picture may still be drawing the tail before a speed jump.
		// Share the display clock sample across keys and both mesh passes.
		internal System.Func<NoteBase, float, float> ViewOffset { get; }
		private MusicScoreInfo _viewFrame;
		private MusicScore _viewScore;

		private float CalcViewOffset(NoteBase note, float time)
		{
			var score = _session.MusicScore;
			if (score == null || time == Frame.time) return CalcTimeOffset(note);
			if (_viewScore != score || _viewFrame.time != time)
			{
				_viewScore = score;
				score.GetMusicScoreInfoFromTime(time, out _viewFrame);
			}
			return CalcLegacyOffset(note, _viewFrame);
		}

		private float CalcLegacyOffset(NoteBase note, MusicScoreInfo frame)
		{
			float currentProgress = frame.bar + frame.barProgress;
			float noteProgress = note.MusicScoreInfo.bar + note.MusicScoreInfo.barProgress;
			float speedRatio = OpenSekai.Shared.Live.NoteSpeedRatio.Resolve(
				_session.MusicScore?.musicScoreInfoArray, currentProgress, noteProgress, frame.speedRatio);

			bool isNegativeSpeed = note.IsNegativeSpeed;
			float timeOffset = OpenSekai.Shared.Live.NoteDisplayOffset.Resolve(
				_session.NoteDisplayTimeOffset, speedRatio, note.speedRatio, ref isNegativeSpeed);
			note.IsNegativeSpeed = isNegativeSpeed;
			if (frame.time < note.ScrollApproachStart)
			{
				// A reversal can bring a future key near the line on an earlier pass.
				// Cap its lead before it can enter Scrolling and leave a stale child position.
				// A key that jumps on screen at its own hit (scroll 200 x note speed 10000) has an approach
				// start that rounds to the hit time. Its lead must stay above zero: a zero lead reads as "no
				// lead" to the display gate and as progress 1 to the note, which parked the key on the line
				// from the first frame of the chart.
				float approachLead = Mathf.Max(note.MusicScoreInfo.time - note.ScrollApproachStart, MIN_APPROACH_LEAD_SECONDS);
				return timeOffset > 0f ? Mathf.Min(timeOffset, approachLead) : approachLead;
			}
			return timeOffset;
		}
	}
}
