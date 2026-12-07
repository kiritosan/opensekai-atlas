using System;
using System.Collections.Generic;
using Sekai.Core;
using Sekai.Live;
using UnityEngine;

namespace Sekai
{
	public static class LiveUtility
	{
		public const float NOTE_END_IGNORE_FRAME_TIME = 1f / 6f;

		/// <summary>
		/// Engine frame time for the swipe tests, which measure a touch delta per frame. An EditMode replay
		/// sets it to the frame interval it is replaying; the game leaves it unset and reads the engine.
		/// </summary>
		internal static float FrameDeltaTimeOverride = float.NaN;

		internal static float FrameDeltaTime => float.IsNaN(FrameDeltaTimeOverride) ? Time.deltaTime : FrameDeltaTimeOverride;

		public const int LANE_COUNT = 11;
		internal const float EFFECT_LANE_WIDTH = 0.84f;

		public static readonly Vector2 Vector2Zero;

		public static readonly Vector3 Vector3One;

		public static readonly Vector3 Vector3OneMinusX;

		public static readonly Vector3 FlickLeftEulerAngles;

		public static readonly Vector3 FlickRightEulerAngles;

		private static readonly float _noteViewProgressStartValue;

		private static int _baseOrderInLayer;

		private static int _progressOrderInLayer;

		public static float ScreenDpiToInch(float distance)
		{
			return OpenSekai.Shared.Scoring.JudgeTuning.InchesToPixels(distance, Screen.dpi);
		}

		public static JudgeFrameType GetINoteToJudgeFrameType(INote note)
		{
			if (note == null)
			{
				throw new ArgumentNullException(nameof(note));
			}

			// The end of a decorative bar is graded like a standalone note; every other bar part uses the
			// bar-end tables.
			var hasParent = note is NoteBase graded ? graded.GradesAsBarPart : note.ParentNote != null;
			var isCritical = note.Type == NoteType.Critical;

			switch (note.Category)
			{
				case NoteCategory.Normal:
					if (hasParent)
					{
						return isCritical ? JudgeFrameType.Long_End_Critical : JudgeFrameType.Long_End;
					}

					return isCritical ? JudgeFrameType.Normal_Critical : JudgeFrameType.Normal;
				case NoteCategory.Long:
					if (hasParent)
					{
						return isCritical ? JudgeFrameType.Long_End_Critical : JudgeFrameType.Long_End;
					}

					// A tap bound as a bar's end carries the Long category; under a decorative bar it is
					// graded as the tap it is, not as a bar's head.
					if (note is NormalNote)
					{
						return isCritical ? JudgeFrameType.Normal_Critical : JudgeFrameType.Normal;
					}

					return isCritical ? JudgeFrameType.Long_Critical : JudgeFrameType.Long;
				case NoteCategory.Flick:
					// Every flick end uses the bar-end table, a decorative bar's and a lone NextRUSH+ tail flick's too.
					if (hasParent || note is FlickNote { JudgesAsFlickTail: true })
					{
						return isCritical ? JudgeFrameType.Long_End_Flick_Critical : JudgeFrameType.Long_End_Flick;
					}

					return isCritical ? JudgeFrameType.Flick_Critical : JudgeFrameType.Flick;
				case NoteCategory.Friction:
					return isCritical ? JudgeFrameType.Friction_Critical : JudgeFrameType.Friction;
				case NoteCategory.FrictionHide:
					if (hasParent)
					{
						return isCritical ? JudgeFrameType.Friction_Long_End_Critical : JudgeFrameType.Friction_Long_End;
					}

				return isCritical ? JudgeFrameType.Flick_Critical : JudgeFrameType.Flick;
				case NoteCategory.FrictionLong:
				case NoteCategory.FrictionHideLong:
					if (hasParent)
					{
						return isCritical ? JudgeFrameType.Friction_Long_End_Critical : JudgeFrameType.Friction_Long_End;
					}

					return isCritical ? JudgeFrameType.Friction_Long_Critical : JudgeFrameType.Friction_Long;
				case NoteCategory.FrictionFlick:
					return isCritical ? JudgeFrameType.Friction_Flick_Critical : JudgeFrameType.Friction_Flick;
				default:
					return JudgeFrameType.Normal;
			}
		}

		public static bool IsJudgmentTiming(JudgeFrameType frameType, float noteMinusInput) =>
			OpenSekai.Shared.Scoring.JudgeWindow.Accepts(LiveConfig.GetJudgeWindow(frameType), noteMinusInput);

		public static int CalculateTotalComboCount(MusicScore musicScore)
		{
			if (musicScore?.NoteArray == null)
			{
				return 0;
			}

			int count = 0;
			foreach (NoteBase rootNote in musicScore.NoteArray)
			{
				if (rootNote?.NoteList == null)
				{
					continue;
				}

				foreach (NoteBase note in rootNote.NoteList)
				{
					// Decoration notes do not count toward combo.
					if (note == null || !note.HasJudgment)
					{
						continue;
					}

					// A hidden interior point is never judged, so it may not be counted either: the
					// score has to stay reachable when every judged note is a hit. Points sharing a
					// position are judged each for itself (LongNote.JudgedPoints), so each counts once.
					bool isInteriorPoint = note is LongHoldCombo || note is ConnectionNote || note is HiddenConnectionNote;
					if (isInteriorPoint && !LongNote.IsJudgedInteriorPoint(note))
					{
						continue;
					}

					count++;
				}
			}

			return count;
		}

		public static bool GreaterEqual(ref MusicScoreInfo a, ref MusicScoreInfo b)
		{
			return a.bar < b.bar || a.bar == b.bar && a.barProgress <= b.barProgress;
		}

		public static bool GreaterEqual(int bar, float barProgress, ref MusicScoreInfo b)
		{
			return b.bar > bar || b.bar == bar && b.barProgress >= barProgress;
		}

		public static Vector2 EarlyVec2Lerp(Vector2 a, Vector2 b, float t)
		{
			return a + (b - a) * Mathf.Max(t, 0f);
		}

		public static float CalcNoteShowRate(float settingsNoteShowRate)
		{
			return CalcNoteShowRate(CalcNoteShowRatePosition(settingsNoteShowRate));
		}

		public static float CalcNoteShowRate(Vector2 position)
		{
			Camera frontCamera = CameraUtility.GetFrontCamera();
			if (frontCamera == null || Screen.height <= 0)
			{
				return 1f;
			}

			// The position is in the live's own space and the answer a share of what the camera draws:
			// the same as the screen in a live, and right too for the resource pack page's demo, which
			// sits away from the origin and draws into a texture.
			Transform root = frontCamera.transform.parent;
			Vector3 point = new Vector3(position.x, position.y, 0f);
			// The position is on the stage's base place; the notes are clipped where the stage is drawn.
			Vector3 viewport = frontCamera.WorldToViewportPoint(root != null ? root.TransformPoint(point) : point);
			return Sekai.Live.LiveStageFrame.Current.ToFramedViewport(viewport).y;
		}

		public static Vector2 CalcNoteShowRatePosition(float settingsNoteShowRate)
		{
			var judgmentPosition = LiveConfig.JudgmentPositions.Length > 0 ? LiveConfig.JudgmentPositions[0] : Vector2.zero;
			return CalcNoteShowRatePosition(settingsNoteShowRate, LiveConfig.SpawnPosition, judgmentPosition);
		}

		public static Vector2 CalcNoteShowRatePosition(float settingsNoteShowRate, Vector2 spawnPosition, Vector2 judgmentPosition)
		{
			var noteViewStartPosition = EarlyVec2Lerp(spawnPosition, judgmentPosition, _noteViewProgressStartValue);
			return EarlyVec2Lerp(noteViewStartPosition, judgmentPosition, 1f - settingsNoteShowRate);
		}

		public static float GetLaneOffset(NoteCategory category, LiveBundleBuildData bundleBuildData)
		{
			return LiveBundleBuildData.GetJudgeTuning(bundleBuildData).LaneOffsetFor(category);
		}

		public static Dictionary<(NoteCategory, NoteType), int> CalculateMaxSimultaneousNotes(MusicScore musicScore, float baseDisplayTime)
		{
			var displayTimes = new Dictionary<(NoteCategory, NoteType), List<(float, float)>>();
			if (musicScore?.NoteArray != null)
			{
				CalculateAllNoteDisplayTime(musicScore.NoteArray, musicScore.musicScoreInfoArray, baseDisplayTime, ref displayTimes);
			}

			var result = new Dictionary<(NoteCategory, NoteType), int>();
			foreach (var pair in displayTimes)
			{
				result[pair.Key] = CalculateMaxSimultaneousNotes(pair.Value);
			}

			return result;
		}

		private static void CalculateAllNoteDisplayTime(NoteBase[] noteArray, MusicScoreInfo[] musicScoreInfoArray, float baseDisplayTime, ref Dictionary<(NoteCategory, NoteType), List<(float, float)>> allNoteDisplayTime)
		{
			if (noteArray == null)
			{
				return;
			}

			foreach (var note in noteArray)
			{
				CalculateChilledNoteDisplayTime(note, musicScoreInfoArray, baseDisplayTime, ref allNoteDisplayTime);
			}
		}

		private static void CalculateChilledNoteDisplayTime(NoteBase note, MusicScoreInfo[] musicScoreInfoArray, float baseDisplayTime, ref Dictionary<(NoteCategory, NoteType), List<(float, float)>> allNoteDisplayTime)
		{
			if (note == null)
			{
				return;
			}

			var key = (note.Category, note.Type);
			if (!allNoteDisplayTime.TryGetValue(key, out var ranges))
			{
				ranges = new List<(float, float)>();
				allNoteDisplayTime[key] = ranges;
			}

			var displayTime = CalculateNoteDisplayTime(note, musicScoreInfoArray, baseDisplayTime);
			ranges.Add((note.MusicScoreInfo.time - displayTime, note.MusicScoreInfo.time + NOTE_END_IGNORE_FRAME_TIME));
		}

		private static float CalculateNoteDisplayTime(NoteBase note, MusicScoreInfo[] musicScoreInfoArray, float baseDisplayTime)
		{
			var noteSpeedRatio = Mathf.Max(note?.speedRatio ?? 1f, 0.01f);
			return SafeCalcDisplayTime(baseDisplayTime, 1f, noteSpeedRatio);
		}

		private static float SafeCalcDisplayTime(float useTime, float eventSpeedRatio, float noteSpeedRatio)
		{
			var speed = eventSpeedRatio * noteSpeedRatio;
			return Mathf.Approximately(speed, 0f) ? useTime : useTime / speed;
		}

		private static int CalculateMaxSimultaneousNotes(List<(float, float)> noteTypeDisplayTimes)
		{
			var max = 0;
			if (noteTypeDisplayTimes == null)
			{
				return max;
			}

			for (var i = 0; i < noteTypeDisplayTimes.Count; i++)
			{
				var count = 0;
				for (var j = 0; j < noteTypeDisplayTimes.Count; j++)
				{
					if (IsOverlapping(noteTypeDisplayTimes[i], noteTypeDisplayTimes[j]))
					{
						count++;
					}
				}

				max = Math.Max(max, count);
			}

			return max;
		}

		private static bool IsOverlapping((float, float) note1, (float, float) note2)
		{
			return note1.Item1 <= note2.Item2 && note2.Item1 <= note1.Item2;
		}

		public static float CalcLaneTransformX(int lane)
		{
			return CalcLaneTransformX((float)lane);
		}

		/// <summary>
		/// Whether a note is being held right now in the sense the hold effect and its sound mean: a finger on
		/// it AND the hold has begun. A finger merely resting in the lane before an ordinary bar's head is not
		/// a hold - the head has not been pressed and is not even due yet - and starting the long-note effect
		/// there put the veil and the hold SE on empty track, which is the "the effect still appears at that
		/// point" report.
		/// </summary>
		public static bool IsBeingHeldForEffect(INote note, float time)
		{
			if (note is LongNote bar)
			{
				return bar.HasFinger && (bar.Head.IsSettled || time >= bar.MusicScoreInfo.time);
			}

			return note != null && (note.State == NoteState.InputBegan || note.State == NoteState.Input);
		}

		public static float CalcLaneTransformX(float lane)
		{
			return lane * EFFECT_LANE_WIDTH - 4.62f;
		}

		public static void CalcExcuteNoteLane(NoteBase noteBase, ref INote currentNote, ref INote nextNote, ref MusicScoreInfo currentFrameInfo, MusicScoreInfo MusicScoreInfo, INote childNote)
		{
			if (noteBase == null || currentNote == null || nextNote == null)
			{
				return;
			}

			var progress = Mathf.Clamp01(LiveConfig.GetNoteLineParentProgress(currentFrameInfo.time, currentNote, nextNote));
			if (currentNote is NoteBase from && from.NativeScroll != null && nextNote is NoteBase to && to.NativeScroll != null)
			{
				if (from.NativeConnector != null) progress = from.NativeConnector.Interpolate(progress);
				noteBase.LaneStartF = Mathf.LerpUnclamped(from.NativeLeft, to.NativeLeft, progress);
				noteBase.LaneEndF = Mathf.LerpUnclamped(from.NativeRight, to.NativeRight, progress);
			}
			else
			{
				noteBase.LaneStartF = Mathf.Lerp(currentNote.DefaultLeftLane, nextNote.DefaultLeftLane, progress);
				noteBase.LaneEndF = Mathf.Lerp(currentNote.DefaultRightLane, nextNote.DefaultRightLane, progress);
			}

			if (childNote == null)
			{
				return;
			}

			var elapsedAfterEnd = Mathf.Max(currentFrameInfo.time - childNote.MusicScoreInfo.time, 0f);
			var elapsedFromStart = currentFrameInfo.time - MusicScoreInfo.time;
			noteBase.OffsetJudgeTime = Mathf.Min(elapsedAfterEnd, elapsedFromStart);
		}

		// The note body in the notes atlas (notes_0..6, 108 px per unit) ends 55 px in from both sprite edges
		// (ArtSource/Tools/Notes.cs), so a note spanning lanes start..end draws its body exactly
		// over (end - start + 1) lanes of LiveConfig.widthX. The old 1.2178 * span + 2.06 drew 1-6 lane notes
		// up to 9 px narrower than their lanes and full-width notes wider.
		private const float NOTE_BODY_INSET_UNITS = 55f / 108f;

		private const float NOTE_SPRITE_HEIGHT = 186f / 108f;

		public static Vector2 CalcSpriteRendererSize(float size)
		{
			return new Vector2((size + 1f) * LiveConfig.widthX + 2f * NOTE_BODY_INSET_UNITS, NOTE_SPRITE_HEIGHT);
		}

		static LiveUtility()
		{
			Vector2Zero = Vector2.zero;
			Vector3One = Vector3.one;
			Vector3OneMinusX = new Vector3(-1f, 1f, 1f);
			FlickLeftEulerAngles = new Vector3(0f, 0f, 30f);
			FlickRightEulerAngles = new Vector3(0f, 0f, -30f);
			_noteViewProgressStartValue = 0.07265f;
			_baseOrderInLayer = 30;
			_progressOrderInLayer = 100;
		}
	}
}
