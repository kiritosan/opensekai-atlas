using System.Collections.Generic;
using OpenSekai.Shared.Live;

namespace Sekai.Live
{
	public partial class LongNote
	{
		private NoteBase _comboTail;
		internal NoteBase LinkedPointTail => _comboTail ?? (TailNote is { HasJudgment: true, IsSkip: false }
			and (NormalNote or FlickNote or FrictionNote or FrictionFlickNote) ? TailNote : null);

		internal bool HasTailLinkedComboPoints => !IsDecoration && LinkedPointTail != null
			&& NoteList?.Exists(IsTailLinkedPoint) == true;

		// A point played on a decorative bar is judged by contact alone and never waits for the tail.
		private static bool IsTailLinkedPoint(NoteBase point) => point is HoldPointNote { JudgesByBarContact: false }
			and (HoldPointNote { UsesHoldPointJudgment: true, HasJudgment: true } or ConnectionNote { IsConnectedVisibleTick: true });

		public void SetComboTail(NoteBase tail) => _comboTail = tail;

		protected void SettleComboPointsAtEnd()
		{
			if (NoteList == null)
			{
				return;
			}

			NoteBase tail = LinkedPointTail;
			float now = MusicScore.CurrentFrameInfo.time;
			for (int i = 0; i < NoteList.Count; i++)
			{
				if (NoteList[i] is HoldPointNote { UsesHoldPointJudgment: true } point && point.ParentNote == this)
				{
					if (tail == null || IsAutoPlaying)
						point.Terminate();
					else
					{
						point.ObserveBarContact(now);
						point.SettleFromTail(tail, now);
					}
				}
			}
		}

		internal bool AdvanceTailLinkedComboPoints(MusicScoreInfo frame)
		{
			var tail = LinkedPointTail;
			if (tail == null) return false;
			bool barEnded = State == NoteState.Done;
			if (!barEnded && tail.State != NoteState.Done && !tail.HasSlideEndInputAt(frame.time)) return true;

			bool pending = false;
			foreach (var note in NoteList)
			{
				if (note == null || note.ParentNote != this || note.State == NoteState.Done || !IsTailLinkedPoint(note)) continue;
				if (note is ConnectionNote { IsConnectedVisibleTick: true } tick)
				{
					if (tail.State == NoteState.Done) tick.Terminate();
					else if (barEnded) tick.Excute(frame, 0);
					pending |= tick.State != NoteState.Done;
					continue;
				}
				if (note is not HoldPointNote { UsesHoldPointJudgment: true, HasJudgment: true } point)
					continue;
				if (barEnded) point.Excute(frame, 0);
				point.SettleFromTail(tail, frame.time);
				pending |= point.State != NoteState.Done;
			}
			return !barEnded || pending;
		}

		protected void ConnectionNoteTerminate()
		{
			if (NoteList == null)
			{
				return;
			}

			bool keepsLinkedPoints = !IsAutoPlaying && !IsDecoration && LinkedPointTail != null;
			for (var i = 1; i < NoteList.Count - 1; i++)
			{
				var note = NoteList[i];
				if (note != null && note.State != NoteState.Done
					&& !(keepsLinkedPoints && IsTailLinkedPoint(note) && note.ParentNote == this)
					&& !((HasIndependentTail || HasManagedTail) && ReferenceEquals(note, TailNote)))
				{
					note.Terminate();
				}
			}
		}

		private protected void ConnectionNoteAutoJudgment(MusicScoreInfo currentFrameInfo)
		{
			// A carrier never settles its head, so "the head was answered" cannot be the gate there:
			// the points it carries are exactly what it exists for.
			if (HasJudgment && Head.Result != NoteResult.Auto)
			{
				return;
			}

			foreach (NoteBase point in JudgedPoints)
			{
				point?.AutoJudgment(currentFrameInfo);
			}
		}

		private List<NoteBase> _judgedPoints;

		/// <summary>
		/// The interior points this bar really judges: the generated ones, the chart's preset ones, and
		/// the ones added without changing the shape. A hidden point only changes the shape. Points on
		/// one position are judged each for itself, as upstream does: a preset point and the generated
		/// point on the same 8th are two judgements, and so is every point a native chart lists.
		/// </summary>
		internal List<NoteBase> JudgedPoints => _judgedPoints ??= BuildJudgedPoints();

		private bool _hasBarContactPoints;

		/// <summary>Drops the cached point list and what was learned while building it; both are rebuilt on use.</summary>
		private void ForgetJudgedPoints()
		{
			_judgedPoints = null;
			_hasBarContactPoints = false;
		}

		/// <summary>
		/// A decorative bar carries points the player plays by touching it
		/// (<see cref="HoldPointNote.JudgesByBarContact"/>), so it needs a slot in the judgement list even
		/// though the bar itself takes no input.
		/// </summary>
		internal bool HasBarContactPoints
		{
			get
			{
				_ = JudgedPoints;
				return _hasBarContactPoints;
			}
		}

		private List<NoteBase> BuildJudgedPoints()
		{
			_hasBarContactPoints = false;
			var points = new List<NoteBase>();
			if (NoteList == null)
			{
				return points;
			}

			// A converted chart's last note is its end; native LevelData may list points after the
			// tail reference, so it is walked to the end and only the tail itself is left out.
			bool native = NativeConnector != null;
			int end = native ? NoteList.Count : NoteList.Count - 1;
			for (int i = 1; i < end; i++)
			{
				NoteBase part = NoteList[i];
				if (part == null || !IsJudgedInteriorPoint(part)
					|| ((native || HasIndependentTail || HasManagedTail) && ReferenceEquals(part, TailNote)))
				{
					continue;
				}

				points.Add(part);
				_hasBarContactPoints |= part is HoldPointNote { JudgesByBarContact: true };
			}

			return points;
		}

		/// <summary>
		/// Auto play generates a point without changing the bar's shape, so an undrawn one is always an
		/// auto point; a chart connection is judged, an attach point (a skipped one) included; a point
		/// added in the editor is a drawn <see cref="LongHoldCombo"/>. A hidden point is neither judged
		/// nor automatic.
		/// </summary>
		internal static bool IsJudgedInteriorPoint(NoteBase part)
		{
			return part != null && (part is LongHoldCombo || (part.HasJudgment && !part.IsSilentMarker));
		}
	}
}
