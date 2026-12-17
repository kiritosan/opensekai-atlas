using OpenSekai.Shared.Settings;
using System;
using System.Collections.Generic;
using UnityEngine;
using Sekai;

namespace Sekai.Live
{
	public static class LiveConfig
	{
		public struct NoteTypeJudgeData
		{
			public int MissMesh;

			public Dictionary<JudgeFrameType, JudgeTimeData> JudgeTimes;

			public float JudgeTimeBefore;

			public float JudgeTimeAfter;
		}

		public static readonly float[][] VariationValues;

		public static readonly float ContinueNoDamageTime;

		public static readonly int MaxSkillCount;

		public static readonly int Life;

		public static readonly float OnTimeWindowHalfSeconds;

		public static readonly float JudgeTime;

		/// <summary>
		/// When true, inputs are judged at the frame they were read from instead of the moment they were
		/// sampled. Loaded from <see cref="LiveSettingData.UseLegacyJudgeTiming"/> at the start of a live.
		/// </summary>
		public static bool UseLegacyJudgeTiming;

		/// <summary>
		/// When true, presses closer than one 60 fps frame compete for their notes as a chord; otherwise each
		/// press is judged alone in timestamp order. Loaded from <see cref="LiveSettingData.UseFramePressMatching"/>.
		/// </summary>
		public static bool UseFramePressMatching;
		public static bool PreferNoteFaceOnSameBeat;

		public static readonly int LotteryPraiseCount;

		public static readonly float PraiseComboRate;

		public static readonly float PraiseScoreFactor;

		public static readonly float LotteryIntervalFactor;


		public static readonly string ConfigBundleNamePath;

		public static string NoteBundleName;

		public const string BUILTIN_HIT_SOUND_BUNDLE = "live/tap_se/live_se_key";
		public const string LIVE_COMMON_SOUND_BUNDLE = "live/sound/live_se/common";

		public static string EffectBundleName;


		public static readonly string ResultBundleName;

		public static readonly string CutinBundleName;

		public static string FeverBundleName;


		public static float LongNoteAlpha;

		public static float GuideAlpha;

		public static float JudgeLineAlpha;

		public static int ScoreMakerPreviewModeIndex;

		public static readonly string[] TimelineBundleNames;

		public static readonly Vector2 SpawnPosition;

		public static readonly Vector2 SpawnPositionNegative;

		public static readonly Vector2[] JudgmentPositions;

		public static readonly float widthX;

		public static NoteTypeJudgeData noteTypeJudgeData;

		public static float MinNoteSpeedTime { get; set; }

		public static float MaxNoteSpeedTime { get; set; }

		public static float CacheSpeedTime { get; set; }

		/// <summary>
		/// Seconds the picture is drawn ahead of the logic clock (visual latency plus judge offset, see
		/// <see cref="OpenSekai.Shared.Live.Simulation.TimingCompensation"/>). Set by the live controller.
		/// </summary>
		public static float ViewLeadSeconds { get; set; }
		internal static bool HasVisualLatency { get; set; }
		internal const double NATIVE_KEY_PROGRESS_END = 1.35;

		internal static Vector2 NativeLanePosition(float lane) =>
			JudgmentPositions[0] + Vector2.right * (lane * widthX);

		/// <summary>The progress a key is drawn at: its logic progress moved by <see cref="ViewLeadSeconds"/>.</summary>
		public static float ViewProgressOf(INote note)
		{
			if (note == null)
			{
				return 0f;
			}

			float offsetTime = note is NoteBase noteBase ? noteBase.offsetTime : 0f;
			return OpenSekai.Shared.Live.Simulation.TimingCompensation.ViewProgress(note.Progress, offsetTime, ViewLeadSeconds);
		}

		// Callers in the view receive chart time with visual latency already applied.
		internal static float ViewProgressOf(INote note, float viewTime)
		{
			if (note is NoteBase native && native.NativeScroll != null)
			{
				double now = viewTime;
				if (native.IsNextRushConnectorHeadVisual) return 1f;
				if ((native.IsNextRushHeadKey || native is NextRushDamageNote) && now >= native.NativeTarget.Time) return 0f;
				if (native.IsDecoration && native is not LongNote && now >= native.NativeTarget.Time)
					return 0f;
				if (native is LongNote bar && bar.KeepsHeadOnTheLine && now >= native.NativeTarget.Time)
				{
					// Once the head reaches the line, its key belongs to the remaining body.
					// Use the current edge's visibility, like the body mesh, rather than the old head's travel.
					var start = native;
					for (int i = 1; i < bar.LineNoteList.Count; i++)
					{
						if (bar.LineNoteList[i] is not NoteBase end || end.NativeScroll == null) break;
						if (now < end.NativeTarget.Time)
						{
							bool edgeHidden = start.NativeScroll.SampleFrame(now).Hidden;
							return (start.NativeConnector?.IsHidden(now, edgeHidden) ?? edgeHidden) ? 0f : 1f;
						}
						start = end;
					}
					return 0f;
				}
				double progress = native.NativeViewProgress(now, out bool hidden);
				return hidden || progress > NATIVE_KEY_PROGRESS_END ? 0f : (float)progress;
			}
			// A scrolling legacy key can cross the line on either clock first. Sample its
			// trajectory at display time even after the logic position has crossed it.
			if (note is not NoteBase scrolling) return ViewProgressOf(note);
			// A reversal can push an already spawned child back out of the bar's update
			// window. Its last cached progress then stays visible until it re-enters.
			bool sampleScroll = ViewLeadSeconds != 0f || (scrolling.ParentNote != null
				&& scrolling.State == NoteState.Scrolling && scrolling.CalcViewOffset != null
				&& viewTime < scrolling.MusicScoreInfo.time);
			if ((sampleScroll && scrolling.State is NoteState.Wait or NoteState.Scrolling)
				|| scrolling.IsAwaitingJudgmentView(viewTime) || scrolling.HasTimedTraceFeedback
				|| scrolling is LongNote barWithTail && barWithTail.KeepsBarVisual(viewTime))
			{
				float delta = viewTime - scrolling.MusicScoreInfo.time;
				if (sampleScroll && delta < 0f && scrolling.CalcViewOffset != null)
				{
					if (viewTime < scrolling.ScrollApproachStart) return 0f;
					float lead = scrolling.CalcViewOffset(scrolling, viewTime);
					return lead == 0f ? 1f : 1f + delta / lead;
				}
				if (scrolling.offsetTime > 0f) return 1f + delta / scrolling.offsetTime;
			}
			return ViewProgressOf(note);
		}

		internal static bool IsKeyVisible(INote note, float time) =>
			note is NoteBase native && native.NativeScroll != null
				? note.LaneEndF - note.LaneStartF + 1f > 0f && ViewProgressOf(note, time) > 0f
				: ViewProgressOf(note, time) > 0f;

		public static float CacheTimingTime { get; set; }

		public static float NoteSpeedOffset { get; set; }

		public static float NoteSpeedCoefficient { get; set; }

		public static string GetNoteBundleName(int index)
		{
			return string.Format("live/note/custom{0:00}", index + 1);
		}

		public static string GetEffectBundleName(int index)
		{
			return string.Format("effect_asset/live/tap_effect/{0}", index);
		}

		public static string GetFeverBundleName(int index)
		{
			return string.Format("effect_asset/live/fever/{0}", index);
		}

		public static void SetNoteSkinAssetBundleName(int index)
		{
			NoteBundleName = GetNoteBundleName(index);
		}

		public static void SetNoteEffectName(int index)
		{
			EffectBundleName = GetEffectBundleName(index);
		}

		public static void SetFeverEffectName(int index)
		{
			FeverBundleName = GetFeverBundleName(index);
		}

		public static void LoadMasterConfig()
		{
			noteTypeJudgeData.JudgeTimes = new Dictionary<JudgeFrameType, JudgeTimeData>();
			AddJudgeFrame(JudgeFrameType.Normal, 2.5f, 2.5f, 5f, 5f, 6.5f, 6.5f, 7.5f, 7.5f);
			AddJudgeFrame(JudgeFrameType.Flick, 2.5f, 2.5f, 6.5f, 7.5f, 7f, 8f, 7.5f, 8.5f);
			AddJudgeFrame(JudgeFrameType.Long, 2.5f, 2.5f, 5f, 5f, 6.5f, 6.5f, 7.5f, 7.5f);
			AddJudgeFrame(JudgeFrameType.Long_End, 3.5f, 4f, 6.5f, 8f, 7.5f, 8.5f, 7.5f, 8.5f);
			AddJudgeFrame(JudgeFrameType.Long_End_Flick, 3.5f, 4f, 6.5f, 8f, 7.5f, 8.5f, 7.5f, 8.5f);
			AddJudgeFrame(JudgeFrameType.Normal_Critical, 3.3f, 3.3f, 4.5f, 4.5f, 6.5f, 6.5f, 7.5f, 7.5f);
			AddJudgeFrame(JudgeFrameType.Flick_Critical, 3.5f, 3.5f, 6.5f, 7.5f, 7f, 8f, 7.5f, 8.5f);
			AddJudgeFrame(JudgeFrameType.Long_Critical, 3.3f, 3.3f, 4.5f, 4.5f, 6.5f, 6.5f, 7.5f, 7.5f);
			AddJudgeFrame(JudgeFrameType.Long_End_Critical, 3.5f, 4f, 6.5f, 8f, 7.5f, 8.5f, 7.5f, 8.5f);
			AddJudgeFrame(JudgeFrameType.Long_End_Flick_Critical, 3.5f, 4f, 6.5f, 8f, 7.5f, 8.5f, 7.5f, 8.5f);

			const float CONTACT = ConnectionNote.CONTACT_WINDOW_FRAMES;
			AddJudgeFrame(JudgeFrameType.Friction, CONTACT, CONTACT, CONTACT, CONTACT, CONTACT, CONTACT, CONTACT, CONTACT);
			CopyJudgeFrame(JudgeFrameType.Friction_Critical, JudgeFrameType.Friction);
			AddJudgeFrame(JudgeFrameType.Friction_Flick, 6.5f, 7.5f, 6.5f, 7.5f, 6.5f, 7.5f, 6.5f, 7.5f);
			CopyJudgeFrame(JudgeFrameType.Friction_Flick_Critical, JudgeFrameType.Friction_Flick);
			CopyJudgeFrame(JudgeFrameType.Friction_Long, JudgeFrameType.Friction);
			CopyJudgeFrame(JudgeFrameType.Friction_Long_Critical, JudgeFrameType.Friction);
			CopyJudgeFrame(JudgeFrameType.Friction_Long_End, JudgeFrameType.Long_End);
			CopyJudgeFrame(JudgeFrameType.Friction_Long_End_Critical, JudgeFrameType.Long_End_Critical);
		}

		private static void AddJudgeFrame(JudgeFrameType noteType, float perfectBefore, float perfectAfter, float greatBefore, float greatAfter, float goodBefore, float goodAfter, float badBefore, float badAfter)
		{
			var judgeTimeData = new JudgeTimeData(
				noteType,
				CalcFrameToTime(perfectBefore),
				CalcFrameToTime(perfectAfter),
				CalcFrameToTime(greatBefore),
				CalcFrameToTime(greatAfter),
				CalcFrameToTime(goodBefore),
				CalcFrameToTime(goodAfter),
				CalcFrameToTime(badBefore),
				CalcFrameToTime(badAfter));

			noteTypeJudgeData.JudgeTimes[noteType] = judgeTimeData;
			UpdateJudgeTimeBeforeAndAfter(judgeTimeData);
		}

		private static void CopyJudgeFrame(JudgeFrameType noteType, JudgeFrameType source)
		{
			var sourceData = noteTypeJudgeData.JudgeTimes[source];
			var judgeTimeData = new JudgeTimeData(
				noteType,
				sourceData.PerfectBeforeJudgeTime,
				sourceData.PerfectAfterJudgeTime,
				sourceData.GreatBeforeJudgeTime,
				sourceData.GreatAfterJudgeTime,
				sourceData.GoodBeforeJudgeTime,
				sourceData.GoodAfterJudgeTime,
				sourceData.BadBeforeJudgeTime,
				sourceData.BadAfterJudgeTime);

			noteTypeJudgeData.JudgeTimes[noteType] = judgeTimeData;
			UpdateJudgeTimeBeforeAndAfter(judgeTimeData);
		}

		private static void UpdateJudgeTimeBeforeAndAfter(JudgeTimeData judgeTimeData)
		{
			if (judgeTimeData.BadBeforeJudgeTime > noteTypeJudgeData.JudgeTimeBefore)
			{
				noteTypeJudgeData.JudgeTimeBefore = judgeTimeData.BadBeforeJudgeTime;
			}

			if (judgeTimeData.BadAfterJudgeTime > noteTypeJudgeData.JudgeTimeAfter)
			{
				noteTypeJudgeData.JudgeTimeAfter = judgeTimeData.BadAfterJudgeTime;
			}
		}

		public static void LoadOptionData()
		{
			LiveSettingData liveSettingData = LiveSettingsStore.Shared.Load();
			LongNoteAlpha = liveSettingData.LongNoteBodyOpacity;
			GuideAlpha = liveSettingData.GuideOpacity;
			JudgeLineAlpha = liveSettingData.GetJudgeLineAlpha();
			SetNoteSkinAssetBundleName(Mathf.Clamp(liveSettingData.NoteSkinIndex, 0, 1));
			SetNoteEffectName(liveSettingData.NoteEffect);
			SetFeverEffectName(liveSettingData.FeverEffectTypeIndex);
			ScoreMakerPreviewModeIndex = liveSettingData.ScoreMakerPreviewModeIndex;
			UseLegacyJudgeTiming = liveSettingData.UseLegacyJudgeTiming;
			UseFramePressMatching = liveSettingData.UseFramePressMatching;
			PreferNoteFaceOnSameBeat = liveSettingData.PreferNoteFaceOnSameBeat;
			CacheSpeedTime = 0f;
			CacheTimingTime = 0f;
			NoteSpeedOffset = 0.04f;
			NoteSpeedCoefficient = 0.22f;
		}

		public static float GetNoteDisplayOffsetTime(float noteSpeed)
		{
			if (CacheSpeedTime <= 0f)
			{
				CacheSpeedTime = NoteDisplayOffsetTimeFor(noteSpeed);
			}

			return CacheSpeedTime;
		}

		/// <summary>Seconds a note is in view at <paramref name="noteSpeed"/>, without the live's cache.</summary>
		public static float NoteDisplayOffsetTimeFor(float noteSpeed)
		{
			var rate = Math.Max(noteSpeed - 1f, 0f) / 11f;
			var reverseRate = 1f - Math.Min(rate, 1f);
			var eased = 1f - Mathf.Pow(Math.Max(reverseRate, 0f), 1.31f);
			return Math.Max(eased, 0f) * -3.65f + 4f;
		}

		public static float CalcFrameToTime(float frame)
		{
			return frame * (1f / 60f);
		}

		public static ScreenConfig.ScreenSize GetRenderTextureSize(MVQualityType qualityType, LivePlayMode playMode = LivePlayMode.MusicVideo)
		{
			var low = playMode == LivePlayMode.MusicVideo ? ScreenConfig.LowDPISize : ScreenConfig.LowDPISizeForIngame3DMV;
			var high = playMode == LivePlayMode.MusicVideo ? ScreenConfig.HighDPISize : ScreenConfig.HighDPISizeForIngame3DMV;
			return qualityType == MVQualityType.Low ? low : high;
		}

		public static bool IsLongEndJudgeTime(float offsetTime)
		{
			return -noteTypeJudgeData.JudgeTimeAfter * PracticeWindowScale <= offsetTime && noteTypeJudgeData.JudgeTimeBefore * PracticeWindowScale >= offsetTime;
		}

		public static float GetNoteViewProgress(float progress)
		{
			var value = Mathf.Pow(1.06f, (Mathf.Min(progress, 2f) - 1f) * 45f);
			if (value <= 0.04f || float.IsNaN(value))
			{
				return 0f;
			}

			return float.IsInfinity(value) ? 2f : value;
		}

		public static float GetNoteLineParentProgress(float time, INote startNote, INote endNote)
		{
			var duration = endNote.MusicScoreInfo.time - startNote.MusicScoreInfo.time;
			if (Mathf.Approximately(duration, 0f))
			{
				return 1f;
			}

			var progress = Mathf.Clamp01((time - startNote.MusicScoreInfo.time) / duration);
			return GetNoteLineCenterProgress(progress, startNote);
		}

		public static float GetNoteLineCenterProgress(float t, INote startNote)
		{
			t = Mathf.Clamp01(t);
			return startNote?.LineType switch
			{
				NoteLineType.EaseOut => 1f - (1f - t) * (1f - t),
				NoteLineType.EaseIn => t * t,
				_ => t
			};
		}

		public static (NoteResult, NoteResultDescription) CalculateDefaultNoteResult(INote note, float time)
		{
			return GetJudgeResultInternal(note.MusicScoreInfo.time - time, note.Type == NoteType.Critical ? JudgeFrameType.Normal_Critical : JudgeFrameType.Normal, true);
		}

		public static (NoteResult, NoteResultDescription) CalculateLongStartNoteResult(INote note, float time)
		{
			return GetJudgeResultInternal(note.MusicScoreInfo.time - time, note.Type == NoteType.Critical ? JudgeFrameType.Long_Critical : JudgeFrameType.Long, true);
		}

		public static (NoteResult, NoteResultDescription) CalculateLongEndNoteResult(INote note, float time)
		{
			return GetJudgeResultInternal(note.MusicScoreInfo.time - time, note.Type == NoteType.Critical ? JudgeFrameType.Long_End_Critical : JudgeFrameType.Long_End, true);
		}

		public static (NoteResult, NoteResultDescription) CalculateFlickNoteResult(INote note, float time, bool isDirection)
		{
			return GetJudgeResultInternal(note.MusicScoreInfo.time - time, note.Type == NoteType.Critical ? JudgeFrameType.Flick_Critical : JudgeFrameType.Flick, isDirection);
		}

		public static (NoteResult, NoteResultDescription) CalculateLongEndFlickNoteResult(INote note, float time, bool isDirection)
		{
			return GetJudgeResultInternal(note.MusicScoreInfo.time - time, note.Type == NoteType.Critical ? JudgeFrameType.Long_End_Flick_Critical : JudgeFrameType.Long_End_Flick, isDirection);
		}

		public static (NoteResult, NoteResultDescription) CalculateFrictionFlickNoteResult(INote note, float time, bool isDirection)
		{
			return GetJudgeResultInternal(note.MusicScoreInfo.time - time, LiveUtility.GetINoteToJudgeFrameType(note), isDirection);
		}

		internal static float PracticeScrollScale { get; set; } = 1f;

		internal static float PracticeWindowScale { get; set; } = 1f;

		/// <summary><see cref="JudgeTime"/> on the music clock: it stretches with the song rate like every window.</summary>
		internal static float ScaledJudgeTime => JudgeTime * PracticeWindowScale;

		internal static JudgeTimeData GetJudgeWindow(JudgeFrameType type)
		{
			var window = noteTypeJudgeData.JudgeTimes.TryGetValue(type, out var judgeTimeData)
				? judgeTimeData
				: noteTypeJudgeData.JudgeTimes[JudgeFrameType.Normal];
			float scale = PracticeWindowScale;
			if (scale == 1f) return window;
			return new JudgeTimeData(window.NoteType, window.PerfectBeforeJudgeTime * scale, window.PerfectAfterJudgeTime * scale,
				window.GreatBeforeJudgeTime * scale, window.GreatAfterJudgeTime * scale, window.GoodBeforeJudgeTime * scale,
				window.GoodAfterJudgeTime * scale, window.BadBeforeJudgeTime * scale, window.BadAfterJudgeTime * scale);
		}

		internal static bool IsPastJudgeWindow(JudgeFrameType type, float noteMinusNow) =>
			OpenSekai.Shared.Scoring.JudgeWindow.IsPast(GetJudgeWindow(type), noteMinusNow);

		private static (NoteResult, NoteResultDescription) GetJudgeResultInternal(float offset, JudgeFrameType judgeFrameType, bool isDirection) =>
			OpenSekai.Shared.Scoring.JudgeWindow.ResultFor(GetJudgeWindow(judgeFrameType), offset, isDirection, OnTimeWindowHalfSeconds * PracticeWindowScale);

		static LiveConfig()
		{
			VariationValues = new[]
			{
				new[] { 0.3f, 0f, 0f },
				new[] { 1f, 0.1f },
				new[] { 10f, 1f },
				new[] { 0.1f, 0.01f }
			};
			ContinueNoDamageTime = 1f;
			MaxSkillCount = 6;
			Life = 1000;
			OnTimeWindowHalfSeconds = 1f / 120f;
			JudgeTime = 0.125f;
			LotteryPraiseCount = 5;
			PraiseComboRate = 0.3f;
			PraiseScoreFactor = 0.7f;
			LotteryIntervalFactor = 1f;
			MinNoteSpeedTime = 0f;
			MaxNoteSpeedTime = 0.3f;
			CacheSpeedTime = 0f;
			CacheTimingTime = 0f;
			NoteSpeedOffset = 0.04f;
			NoteSpeedCoefficient = 0.22f;
			ConfigBundleNamePath = "Live/Config/LiveBundleBuildData";
			NoteBundleName = "live/note/custom01";
			EffectBundleName = "effect_asset/live/tap_effect/0";
			ResultBundleName = "effect_asset/live/result/default";
			CutinBundleName = "effect_asset/live/cutin/default";
			FeverBundleName = "effect_asset/live/fever/0";
			LongNoteAlpha = 1f;
			GuideAlpha = LiveSettingData.DEFAULT_GUIDE_OPACITY;
			JudgeLineAlpha = 1f;
			TimelineBundleNames = new[] { "camera", "character", "effect", "light", "stage", "penlight" };
			SpawnPosition = new Vector2(0f, 5.46f);
			SpawnPositionNegative = new Vector2(0f, -10f); // 屏幕下方外侧，用于负流速音符
			JudgmentPositions = new[]
			{
				new Vector2(-6.544999f, -2.96f),
				new Vector2(-5.355f, -2.96f),
				new Vector2(-4.165f, -2.96f),
				new Vector2(-2.975f, -2.96f),
				new Vector2(-1.785f, -2.96f),
				new Vector2(-0.595f, -2.96f),
				new Vector2(0.595f, -2.96f),
				new Vector2(1.785f, -2.96f),
				new Vector2(2.975f, -2.96f),
				new Vector2(4.165f, -2.96f),
				new Vector2(5.355f, -2.96f),
				new Vector2(6.544999f, -2.96f)
			};
			widthX = 1.19f;
			noteTypeJudgeData = new NoteTypeJudgeData
			{
				MissMesh = 0,
				JudgeTimes = new Dictionary<JudgeFrameType, JudgeTimeData>(),
				JudgeTimeBefore = 0f,
				JudgeTimeAfter = 0f
			};
			LoadMasterConfig();
		}
	}
}

