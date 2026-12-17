using System;
using OpenSekai.Charts;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using Sekai;
using Sekai.Core.Live;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.Shared.Live;

namespace Sekai.Live
{
	public class NoteBase : INote
	{
		internal NextRushScrollTimeline NativeScroll { get; private set; }
		internal NextRushScrollTimeline.Position NativeTarget { get; private set; }
		internal double NativePreempt { get; set; }
		internal float NativeLeft { get; private set; }
		internal float NativeRight { get; private set; }
		public NextRushConnectorSegment NativeConnector { get; set; }
		public int NativeStyle { get; set; }
		public NextRushEffectKind NativeEffectKind { get; set; }
		public bool IsNextRushHeadKey { get; set; }
		internal bool IsNextRushConnectorHeadVisual { get; set; }
		internal double VisualTargetTime => NativeScroll == null ? MusicScoreInfo.time : NativeTarget.Time;
		internal bool UsesTraceFeedback => this is FrictionNote { HasJudgment: true }
			or FrictionFlickNote { Category: NoteCategory.FrictionFlick }
			or ConnectionNote { UsesNextRushContactWindow: true } || Category == NoteCategory.FrictionLong;
		// Chart-clock time of the input that qualified, independent of the presentation frame.
		internal float? TimingSample { get; set; }
		// Chart time when the view receives the settled verdict.
		internal double JudgmentViewTime { get; set; } = double.NegativeInfinity;
		internal bool IsAwaitingJudgmentView(double viewTime) => viewTime < JudgmentViewTime;

		internal bool HasTimedTraceFeedback => LiveConfig.HasVisualLatency && UsesTraceFeedback
			&& (Result is NoteResult.Perfect or NoteResult.Auto or NoteResult.Great or NoteResult.Good or NoteResult.Bad
				|| Result == NoteResult.Miss && HasNextRushHit);

		internal bool IsNextRush => NativeEffectKind != NextRushEffectKind.Default;
		internal bool HasNextRushHit { get; set; }
		internal List<NoteBase> NativeSimLineTargets { get; private set; }
		internal List<NoteBase> NativeSimLineSources { get; private set; }
		private NoteBase _nativeAttachHead;
		private NoteBase _nativeAttachTail;
		internal bool HasNativeAttachment => _nativeAttachHead != null;

		public void SetNextRushScroll(NextRushScrollTimeline timeline, double targetTime)
		{
			NativeScroll = timeline;
			NativeTarget = timeline.Sample(targetTime);
			NativeLeft = LaneStartF;
			NativeRight = LaneEndF;
		}

		public void SetNextRushAttachment(NoteBase head, NoteBase tail)
		{
			_nativeAttachHead = head;
			_nativeAttachTail = tail;
		}

		public void AddNextRushSimLine(NoteBase end)
		{
			(NativeSimLineTargets ??= new List<NoteBase>()).Add(end);
			if (UsesIndependentSimLineTrajectories(end))
				(end.NativeSimLineSources ??= new List<NoteBase>()).Add(this);
		}

		internal bool UsesIndependentSimLineTrajectories(NoteBase end) =>
			NativeScroll != null && end.NativeScroll != null
			&& (NativeScroll != end.NativeScroll || NativeTarget.Time != end.NativeTarget.Time
				|| HasNativeAttachment || end.HasNativeAttachment || !IsVisible || !end.IsVisible);

		internal void PlaceVisualHead(float left, float right)
		{
			LaneStartF = left;
			LaneEndF = right;
			Progress = 1f;
		}

		internal double PrepareNativeVisual(double displayLead)
		{
			double activation = PrepareBasicVisual(displayLead);
			if (NativeConnector?.LegacyHiddenPop == true)
				activation = Math.Min(activation, NativeConnector.PrepareLegacySpawn(displayLead));
			if (!HasNativeAttachment) return activation;

			// A blend can first enter view as soon as either source does.
			double first = _nativeAttachHead.PrepareBasicVisual(displayLead);
			double last = _nativeAttachTail.PrepareBasicVisual(displayLead);
			return Math.Min(activation, Math.Min(first, last));
		}

		private double PrepareBasicVisual(double displayLead)
		{
			NativePreempt = NativeScroll.Preempt(displayLead, LiveConfig.PracticeScrollScale);
			return NativeScroll.ActivationTime(NativeTarget, NativePreempt);
		}

		private double BasicViewProgress(double now) =>
			1 - NativeScroll.Distance(NativeScroll.SampleFrame(now), NativeTarget) / NativePreempt;

		internal double NativeViewProgress(double now, out bool hidden)
		{
			var sample = NativeScroll.SampleFrame(now);
			hidden = sample.Hidden;
			if (HasNativeAttachment)
			{
				double start = _nativeAttachHead.NativeTarget.Time;
				double end = _nativeAttachTail.NativeTarget.Time;
				double tail = _nativeAttachTail.BasicViewProgress(now);
				if (start == end)
				{
					if (now >= start) return 1;
					return (_nativeAttachHead.BasicViewProgress(now) + tail) / 2;
				}

				double head = now < start ? _nativeAttachHead.BasicViewProgress(now) : 1;
				double remainingStart = Math.Max(start, now);
				double fraction = remainingStart >= end ? 0.5
					: Math.Clamp((NativeTarget.Time - remainingStart) / (end - remainingStart), 0, 1);
				return head + (tail - head) * fraction;
			}
			return 1 - NativeScroll.Distance(sample, NativeTarget) / NativePreempt;
		}
		protected Action<NoteBase> onUpdateScore;

		protected Action<NoteBase> onUpdateCombo;

		protected Action<NoteBase> onDamage;

		protected Action<NoteBase> onSpawn;

		protected Action<NoteBase> onJudgment;

		protected Action<NoteBase> onUnspawn;
		private bool _viewReleased;

		protected Func<(NoteResult result, NoteResultDescription description), (NoteResult result, NoteResultDescription description)> onUpdateResult;

				private Func<NoteBase, float> _calcTimeOffset;
		internal Func<NoteBase, float, float> CalcViewOffset { get; set; }

		public Func<NoteBase, float> CalcTimeOffset
		{
		    get => _calcTimeOffset;
		    set => _calcTimeOffset = value;
		}

		protected NoteState state;

		protected LongNote parentNote;

		protected NoteBase childNote;

		public virtual Action<NoteBase> OnUpdateScore
		{
			set
			{
				onUpdateScore = value;
			}
		}

		public virtual Action<NoteBase> OnUpdateCombo
		{
			set
			{
				onUpdateCombo = value;
			}
		}

		public virtual Action<NoteBase> OnDamage
		{
			set
			{
				onDamage = value;
			}
		}

		public virtual Action<NoteBase> OnJudgment
		{
			set
			{
				onJudgment = value;
			}
		}

		public virtual Func<(NoteResult result, NoteResultDescription description), (NoteResult result, NoteResultDescription description)> OnUpdateResult
		{
			set
			{
				onUpdateResult = value;
			}
		}

		public virtual Action<NoteBase> OnSpawn
		{
			set
			{
				onSpawn = value;
			}
		}

		public virtual Action<NoteBase> OnUnspawn
		{
			set
			{
				onUnspawn = value;
			}
		}

		public int DefaultLeftLane
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		public int DefaultRightLane
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		[JsonIgnore]
		public virtual int LaneStart
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		[JsonIgnore]
		public virtual int LaneEnd
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		[JsonIgnore]
		public virtual float LaneStartF
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		[JsonIgnore]
		public virtual float LaneEndF
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		[JsonIgnore]
		public virtual float JudgeLaneStart
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		[JsonIgnore]
		public virtual float JudgeLaneEnd
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		public MusicScoreInfo MusicScoreInfo
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		/// <summary>
		/// How far past its own time a note is, at <paramref name="currentTime"/>. This is the only
		/// honest way to ask the question: <see cref="OffsetJudgeTime"/> is a cache refreshed by
		/// <see cref="Excute"/>, so a note that has not been executed yet (a bar's tail, for one)
		/// still reports zero and would look exactly on time.
		/// </summary>
		public float JudgeOffsetAt(float currentTime)
		{
			return currentTime - MusicScoreInfo.time;
		}

		[JsonIgnore]
		public float OffsetJudgeTime
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		[JsonIgnore]
		public float Progress
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			protected set;
		}

		[JsonIgnore]
		public virtual NoteState State
		{
			get
			{
				return state;
			}
			protected set
			{
				if (value == NoteState.Done && state == NoteState.Done) return;
				state = value;
				if (value == NoteState.Scrolling)
				{
					OnSpawnNote();
				}
				else if (value == NoteState.Done)
				{
					OnUnSpawnNote();
				}
			}
		}

		[JsonIgnore]
		public bool UsesNextRushJudgment { get; set; }

		private float _slideEndInputUntil = float.NegativeInfinity;

		internal void RecordSlideEndInput(float lateWindow) => _slideEndInputUntil = MusicScoreInfo.time + lateWindow;

		internal bool HasSlideEndInputAt(float now) =>
			(Result >= NoteResult.Bad && Result != NoteResult.Auto) || now <= _slideEndInputUntil;

		[JsonIgnore]
		public (NoteResult result, NoteResultDescription description) JudgeInfo { get; protected set; }

		[JsonIgnore]
		public NoteResult Result
		{
			get
			{
				return JudgeInfo.result;
			}
		}

		[JsonIgnore]
		public NoteResultDescription Description
		{
			get
			{
				return JudgeInfo.description;
			}
		}

		public virtual NoteCategory Category
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		public NoteType Type
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		public NoteDirection Direction
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		public NoteLineType LineType
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		[JsonIgnore]
		public INote ParentNote
		{
			get
			{
				return parentNote;
			}
		}

		[JsonIgnore]
		public INote ChildNote
		{
			get
			{
				return childNote;
			}
		}

		[JsonIgnore]
		public INote PairNote
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			private set;
		}

		/// <summary>
		/// Whether the player is judged on this note. A note without judgement takes no press, never
		/// misses and publishes nothing: no effect, no sound, no text, no score, no combo. A type can turn
		/// it off (hidden points, guide bars, the rub carrier), and so can the chart's decoration flag:
		/// a decorative note is exactly as silent as a guide bar.
		/// </summary>
		[JsonIgnore]
		public virtual bool HasJudgment => !IsDecoration;

		/// <summary>
		/// Whether the note is drawn. Independent of <see cref="HasJudgment"/>: a guide bar and a
		/// decorative note are drawn and not judged; the hidden points are neither.
		/// </summary>
		[JsonIgnore]
		public virtual bool IsVisible => true;

		/// <summary>
		/// True when the note is drawn as let go. Only the appearance depends on this: a bar whose
		/// hold has lapsed is drawn grey while it still counts as held for another few frames, so
		/// the state machine and the picture do not have to agree.
		/// </summary>
		[JsonIgnore]
		public virtual bool ShowsAsReleased => State == NoteState.Release;

		public virtual bool IsSkip
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		/// <summary>
		/// A skipped point that draws nothing and never speaks: the generated half-beat points of a bar.
		/// A skipped chart connection is an attach point instead, drawn and judged (<see cref="ConnectionNote"/>).
		/// </summary>
		[JsonIgnore]
		internal virtual bool IsSilentMarker => IsSkip;

		public virtual bool IsDecoration
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		/// <summary>
		/// The chart marks this interior point as played even on a decorative bar (a guide or a bar flagged
		/// as decoration). It then keeps its own judgement instead of inheriting the bar's decoration, and is
		/// judged by contact with the moving bar (<see cref="HoldPointNote"/>).
		/// </summary>
		[JsonIgnore]
		public bool JudgedOnDecoration { get; private set; }

		public void SetJudgedOnDecoration(bool judged) => JudgedOnDecoration = judged;

		[JsonIgnore]
		public virtual int Id
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		public float speedRatio
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		/// <summary>
		/// Whether this note is walked by the high speed pass, decided when the chart was bound. Only
		/// <see cref="Sekai.Core.Live.LiveNoteSession.Bind"/> sets it; a reset keeps it.
		/// </summary>
		internal bool IsHighSpeedNote { get; set; }

		/// <summary>
		/// The note's place in the bound chart, set by <see cref="Sekai.Core.Live.LiveNoteSession.Bind"/>.
		/// It breaks ties between press candidates at the same time, so the winner does not depend on
		/// the order the frame happened to register them in.
		/// </summary>
		internal virtual int ChartOrder { get; set; }

		internal float ScrollApproachStart { get; set; } = float.NegativeInfinity;

		/// <summary>
		/// 标记音符是否使用负流速渲染（从屏幕下方飞入）
		/// </summary>
		[JsonIgnore]
		public bool IsNegativeSpeed { get; set; }

		public float offsetTime
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		public List<NoteBase> NoteList
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		[JsonIgnore]
		public List<INote> ViewNoteList
		{
			[CompilerGenerated]
			get;
			[CompilerGenerated]
			set;
		}

		public NoteBase()
		{
		}

		public NoteBase(MusicScoreInfo info, int id, int laneStart, int laneEnd, NoteCategory category, float speedRatio, float laneOffset, NoteType type = NoteType.Default)
		{
			MusicScoreInfo = info;
			Id = id;
			DefaultLeftLane = laneStart;
			DefaultRightLane = laneEnd;
			LaneStart = laneStart;
			LaneEnd = laneEnd;
			LaneStartF = laneStart;
			LaneEndF = laneEnd;
			OpenSekai.Shared.Scoring.JudgeTuning.WidenLaneRange(laneStart, laneEnd, laneOffset, out float judgeStart, out float judgeEnd);
			JudgeLaneStart = judgeStart;
			JudgeLaneEnd = judgeEnd;
			State = NoteState.Wait;
			Category = category;
			Type = type;
			this.speedRatio = speedRatio;
			NoteList = new List<NoteBase> { this };
			ViewNoteList = new List<INote> { this };
		}

		public void SetStateUnnotice(NoteState state)
		{
			this.state = state;
		}

		/// <summary>
		/// Set JudgeInfo for decoration notes to enable effect playback
		/// </summary>
		/// <summary>
		/// Finishes this note with an explicit result. Used by a long note that has to score its tail
		/// itself: the tail is a separate note and carries its own judgment.
		/// </summary>
		internal void FinishWith(NoteResult result) => FinishWith((result, NoteResultDescription.None));

		internal void FinishWith((NoteResult result, NoteResultDescription description) judgeInfo)
		{
			if (State == NoteState.Done) return;
			JudgeInfo = judgeInfo;
			State = NoteState.Done;
		}

		public void SetJudgeInfoForDecoration(NoteResult result)
		{
			JudgeInfo = (result, NoteResultDescription.None);
		}

/// <summary>
		/// Why this note hangs under its parent. Only the bar's child note may end it, so the role is
		/// read back from the binding instead of being remembered: the pool resets a note after the
		/// chart was bound, and a remembered role was wiped to None by that reset (the bar then never
		/// learned that its tail finished).
		/// </summary>
		public NoteParentRole ParentRole
		{
			get
			{
				if (parentNote == null)
				{
					return NoteParentRole.None;
				}

				return ReferenceEquals(parentNote.ChildNote, this)
					? NoteParentRole.Tail
					: NoteParentRole.Connection;
			}
		}

		internal void BindGeometryParent(LongNote note) => parentNote = note;

		/// <summary>
		/// True when this note is graded as part of a judged bar, with the bar-end tables. A note under a
		/// decorative bar (a guide bar or one the chart flags as decoration) is graded like a standalone
		/// note: the bar before it was never judged, so its end is a fallback key, not a hold's end.
		/// </summary>
		internal bool GradesAsBarPart => parentNote != null && !parentNote.IsDecorativeBar;

		public virtual void SetParentNote(LongNote note)
		{
			parentNote = note;
			if (note.Type == NoteType.Critical)
			{
				Type = note.Type;
			}
		}

		/// <summary>
		/// Tells the parent this note just finished. A bar is only finished by its tail: a connection
		/// note or a combo marker finishing is its own business, and letting it reach the parent is how
		/// a bar used to end before it was ever held.
		/// </summary>
		protected void NotifyParentFinished()
		{
			if (parentNote == null || (ParentRole == NoteParentRole.Tail && LongNote.IsIndependentTail(this)))
			{
				return;
			}

			if (ParentRole != NoteParentRole.Tail)
			{
				if (LiveTrace.IsOn(LiveTraceCategory.Hold))
				{
					LiveTrace.Write(LiveTraceCategory.Hold, $"childDoneIgnored role={ParentRole} type={GetType().Name} state={State} result={Result}");
				}

				return;
			}

			parentNote.ForceTerminate(this);
		}

		public void SetChildNote(NoteBase note)
		{
			childNote = note;
		}

		public void SetPairNote(NoteBase note)
		{
			PairNote = note;
		}

		public virtual void SetSkip(bool skip)
		{
			IsSkip = skip;
		}

		public virtual void SetDecoration(bool decoration)
		{
			IsDecoration = decoration;
		}

		public virtual void Excute(MusicScoreInfo currentFrameInfo, float offsetTime) =>
			AdvanceNote(currentFrameInfo, offsetTime, settleTimeout: true);

		internal void AdvanceNote(MusicScoreInfo currentFrameInfo, float offsetTime, bool settleTimeout)
		{
			this.offsetTime = offsetTime;
			if (State == NoteState.Done)
			{
				return;
			}

			if (settleTimeout && State >= NoteState.Last)
			{
				JudgeInfo = (NoteResult.Miss, NoteResultDescription.None);
				State = NoteState.Done;
				return;
			}

			// The cached offset is a display convenience, refreshed here and read by the views. The
			// judgement below uses the value computed in this call, so a note that has never been
			// executed (a tail note, say) cannot be graded on a stale zero.
			float judgeOffset = JudgeOffsetAt(currentFrameInfo.time);
			OffsetJudgeTime = judgeOffset;
			float progress = CalcProgress(currentFrameInfo, offsetTime);
			if (progress < 0f && state != NoteState.Scrolling)
			{
				return;
			}

			if (State == NoteState.Wait)
			{
				State = NoteState.Scrolling;
			}

			Progress = progress;
			// A note without judgement never misses: it is retired silently when its time comes.
			if (settleTimeout && HasJudgment
				&& LiveConfig.IsPastJudgeWindow(LiveUtility.GetINoteToJudgeFrameType(this), -judgeOffset))
			{
				State = NoteState.Last;
			}
		}

		internal void PreviewPosition(MusicScoreInfo frame, float lead)
		{
			offsetTime = lead;
			Progress = CalcProgress(frame, lead);
		}

		protected float CalcProgress(MusicScoreInfo currentFrameInfo, float offsetTime)
		{
			if (offsetTime.Equals(0f))
			{
				return 1f;
			}

			return (currentFrameInfo.time + offsetTime - MusicScoreInfo.time) / offsetTime;
		}

		public virtual void Terminate()
		{
		}

		/// <summary>
		public virtual bool Judgment(ref LiveTouch touch, float lane)
		{
			return true;
		}

		protected virtual void OnSpawnNote()
		{
			if (parentNote != null && !parentNote.ViewNoteList.Contains(this)) return;

			// A note handed out by the pool must be clean. The bug this catches is expensive to find
			// otherwise: a deferred swipe left on a bar from the previous run finished the first bar
			// of the next run a quarter of a second before its own time.
			if (LiveTrace.IsOn(LiveTraceCategory.Judge))
				LiveTrace.Write(LiveTraceCategory.Judge, string.Concat("spawn id=", Id, " type=", GetType().Name, " t=", MusicScoreInfo.time.ToString("F3"), " state=", State, " deco=", IsDecoration));

			if (IsDirtyOnSpawn(State, Result) && LiveTrace.Enabled)
				LiveTrace.Invariant(false,
					$"pool handed out a dirty note type={GetType().Name} state={State} result={Result} offset={OffsetJudgeTime:F3}");

			onSpawn?.Invoke(this);
		}

		/// <summary>
		/// True when a note being spawned carries state from an earlier run. Every State setter assigns
		/// the new state before it calls <see cref="OnSpawnNote"/>, and every caller enters Scrolling
		/// only from Wait, so a clean note is seen here as Scrolling with no result. (The check used
		/// to demand Wait, which can never hold here, so it fired on every spawn.)
		/// </summary>
		internal static bool IsDirtyOnSpawn(NoteState state, NoteResult result) =>
			state != NoteState.Scrolling || result != NoteResult.None;

		/// <summary>Removes only the view. Result publication belongs to the Done transition.</summary>
		internal void RemoveView()
		{
			if (_viewReleased) return;
			_viewReleased = true;
			onUnspawn?.Invoke(this);
		}

		/// <summary>Advances the view of a retiring key with the music clock, without judging it.</summary>
		internal void TickRetire(float currentTime)
		{
			if (offsetTime.Equals(0f))
			{
				return;
			}

			Progress = (currentTime + offsetTime - MusicScoreInfo.time) / offsetTime;
		}

		// Done is accepted only once, before notifying the parent. Reentrant completion and
		// repeated cleanup therefore cannot publish a second result. No view flag is involved.
		protected virtual void OnUnSpawnNote()
		{
			PublishResult();

			// A bar's ending key is the note's own view, so the note releases it when the note is done -
			// that is the "it has a result" half of the rule (the other half, "its own time has arrived",
			// is the presentation pass). Tail keys used to be excluded here because the bar owned that
			// key; keeping the exclusion left every drawn end key with no owner once its bar was gone,
			// which is why only a hidden end (no key at all) seemed to disappear promptly.
			// An end that is not drawn has no key to release.
			if (ParentRole != NoteParentRole.Tail || IsVisible) RemoveView();
		}

		/// <summary>Publishes this note's verdict as a key: judgement, combo, score, damage.</summary>
		protected virtual void PublishResult() =>
			ResultPublication.Publish(this, Callbacks, this, PublishShape.Key);

		/// <summary>This note's four result callbacks, for <see cref="ResultPublication"/>.</summary>
		internal ResultCallbacks Callbacks => new ResultCallbacks(onJudgment, onUpdateCombo, onUpdateScore, onDamage, CanPublishResult);

		internal Func<bool> CanPublishResult { private get; set; }

		private bool _resultPublished;

		/// <summary>Whether this judge point already published its verdict in this take.</summary>
		internal bool HasPublishedResult => _resultPublished;

		/// <summary>
		/// Marks this point published. Only <see cref="ResultPublication"/> and a point that has nothing to
		/// say (a carrier's head) call it; <see cref="ResetNote"/> clears it.
		/// </summary>
		internal bool ClaimPublication()
		{
			if (_resultPublished)
			{
				return false;
			}

			_resultPublished = true;
			return true;
		}

		public virtual float LaneDistance(ref MusicScoreInfo currentFrameInfo, float inputLane)
		{
			float centerLane = (LaneStartF + LaneEndF) * 0.5f;
			float distance = centerLane - inputLane;
			return distance * distance;
		}

		public virtual NoteResult CalcNoteResult(float musicTime)
		{
			return NoteResult.None;
		}

		public virtual bool IsJudgment(ref LiveTouch touch, float lane)
		{
			return true;
		}

		public virtual bool AutoJudgment(MusicScoreInfo currentFrameInfo)
		{
			if (State == NoteState.Done || MusicScoreInfo.time > currentFrameInfo.time)
			{
				return false;
			}

			JudgeInfo = (NoteResult.Auto, NoteResultDescription.None);
			State = NoteState.Done;
			return true;
		}

		public virtual void ResetNote()
		{
			TimingSample = null;
			JudgmentViewTime = double.NegativeInfinity;
			HasNextRushHit = false;
			State = NoteState.Wait;
			OffsetJudgeTime = 0f;
			Progress = 0f;
			_viewReleased = false;
			_resultPublished = false;
			_slideEndInputUntil = float.NegativeInfinity;
			JudgeInfo = (NoteResult.None, NoteResultDescription.None);
			offsetTime = 0f;
			// IsHighSpeedNote is not play state: it says which walk the bound chart filed this note in, and
			// only LiveNoteSession.Bind decides it. Clearing it here - every live start resets the notes
			// right after binding them - left each high speed note in the high speed list while the normal
			// walk stopped skipping it, so it was advanced twice a frame: an interior point went due and
			// Miss in one update, before input could judge it (DEINOS PHAINEIN's rub chain, 2026-11-14).
		}
	}
}
