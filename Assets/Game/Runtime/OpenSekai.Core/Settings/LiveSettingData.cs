using Beebyte.Obfuscator;
using Newtonsoft.Json;

namespace Sekai
{
	[Skip]
	public class LiveSettingData
	{
		public enum LiveModeType
		{
			High3D = 0,
			Default3D = 1,
			Mode2D = 2,
			Low = 3,
			OriginalMV = 4
		}

		public const int MUSIC_INFO_DISPLAY_MODE_NORMAL = 0;

		public const int MUSIC_INFO_DISPLAY_MODE_CUSTOM_SCORE = 1;

		public const int MUSIC_INFO_DISPLAY_MODE_SKIP = 2;

		public const int AUTO_FAKE_PERFECT_MODE_AUTO = 0;

		public const int AUTO_FAKE_PERFECT_MODE_FAKE_PERFECT = 1;

		public const int AUTO_RESULT_ANIMATION_NONE = 0;

		public const int AUTO_RESULT_ANIMATION_ALL_PERFECT = 1;

		public const int AUTO_RESULT_ANIMATION_FULL_COMBO = 2;

		public const int AUTO_RESULT_ANIMATION_CLEAR = 3;

		public const int AUTO_RESULT_ANIMATION_FINISH = 4;

		public const int CUSTOM_MUSIC_SCORE_BACKGROUND_MODE_JACKET = 0;

		public const int CUSTOM_MUSIC_SCORE_BACKGROUND_MODE2_DMV = 1;

		public float NoteSpeed { get; set; }

		/// <summary>
		/// The old whole-clock shift in 1/60 s frames. Read once and migrated into
		/// <see cref="AudioLatencyMs"/>; kept so old files and play history still parse.
		/// </summary>
		public float TimingAdjustData { get; set; }

		/// <summary>How late the music reaches the ear, in ms. Positive advances BGM playback.</summary>
		public float AudioLatencyMs { get; set; }

		/// <summary>How late a drawn frame reaches the eye, in ms. Moves only the picture.</summary>
		public float VisualLatencyMs { get; set; }

		/// <summary>The player's own timing habit, in ms; positive means "I hit late". Moves only judgement.</summary>
		public float JudgeOffsetMs { get; set; }

		public float Brightness { get; set; }
		public float MovieBrightness { get; set; }

		/// <summary>The stage from <see cref="LiveStages"/> that plays behind the lane; null is the default stage.</summary>
		public string LiveBackgroundId { get; set; }

		/// <summary>
		/// The interface theme from <see cref="UiThemes"/> in use; null is the default look. Kept here, beside
		/// the stage, because both are things the shop sells and the same store takes them back.
		/// </summary>
		public string UiThemeId { get; set; }

		/// <summary>
		/// The interface language picked in settings, a code from <c>OpenSekai.Shared.Localization.Languages</c>;
		/// null follows the system's language.
		/// </summary>
		public string LanguageId { get; set; }

		/// <summary>False holds a moving stage on one frame.</summary>
		public bool LiveBackgroundMotion { get; set; } = true;

		public const float MIN_COMPANION_SCALE = 0.2f;
		public const float MAX_COMPANION_SCALE = 2.8f;
		public const float DEFAULT_COMPANION_X = .93f;
		public const float DEFAULT_COMPANION_Y = .57f;

		public enum CompanionLayerType { BehindLane, InFrontOfLane }
		public enum CompanionDisplayType { Pack, Model, Light }

		private float _companionScale = 1f;
		private float? _companionPositionX;
		private float? _companionPositionY;
		private float _legacyCompanionOffsetX;
		private float _legacyCompanionOffsetY;
		private float _companionVoiceVolume = 1f;

		private CompanionLayerType _companionLayer;

		public CompanionLayerType CompanionLayer
		{
			get => _companionLayer;
			set => _companionLayer = value == CompanionLayerType.InFrontOfLane ? value : CompanionLayerType.BehindLane;
		}

		public bool CompanionLiveVisible { get; set; } = true;

		public bool CompanionHomeVoice { get; set; }
		public bool CompanionLiveVoice { get; set; } = true;

		public enum InteractionStyle { Natural, Quiet, Active }
		public InteractionStyle CompanionInteraction { get; set; }
		public bool CompanionPracticeVoice { get; set; } = true;
		public bool CompanionPracticeVisible { get; set; } = true;
		public bool CompanionResultVoice { get; set; } = true;
		public bool CompanionResultVisible { get; set; } = true;

		public bool LightCompanion(int memory, int processors) =>
			CompanionDisplay == CompanionDisplayType.Light ||
			(CompanionDisplay == CompanionDisplayType.Pack &&
				(memory is > 0 and <= 4096 || processors is > 0 and <= 4));

		public void ApplyCompanionScene(bool practice, int memory, int processors)
		{
			if (practice) CompanionLiveVisible = CompanionPracticeVisible;
			CompanionVoiceEnabled &= CompanionInteraction != InteractionStyle.Quiet && CompanionLiveVisible && (practice ? CompanionPracticeVoice : CompanionLiveVoice);
		}

		public enum SubtitleMode { Automatic, Chinese, Japanese, English, Off }
		private SubtitleMode _companionSubtitles;
		public SubtitleMode CompanionSubtitles
		{
			get => _companionSubtitles;
			set => _companionSubtitles = (uint)value <= (uint)SubtitleMode.Off ? value : SubtitleMode.Automatic;
		}

		public bool CompanionVoiceEnabled { get; set; } = true;

		private CompanionDisplayType _companionDisplay;

		public CompanionDisplayType CompanionDisplay
		{
			get => _companionDisplay;
			set => _companionDisplay = value is CompanionDisplayType.Model or CompanionDisplayType.Light
				? value : CompanionDisplayType.Pack;
		}



		public float CompanionVoiceVolume
		{
			get => _companionVoiceVolume;
			set => _companionVoiceVolume = float.IsFinite(value) ? System.Math.Clamp(value, 0f, 1f) : 1f;
		}

		public bool CompanionMirror { get; set; }

		private float _companionOpacity = 1f;
		public float CompanionOpacity
		{
			get => _companionOpacity;
			set => _companionOpacity = float.IsFinite(value) ? System.Math.Clamp(value, .1f, 1f) : 1f;
		}

		public float CompanionScale
		{
			get => _companionScale;
			set => _companionScale = float.IsFinite(value)
				? System.Math.Clamp(value, MIN_COMPANION_SCALE, MAX_COMPANION_SCALE) : 1f;
		}

		/// <summary>Horizontal travel within the screen's safe area. 0 is left, 1 is right.</summary>
		public float CompanionPositionX
		{
			get => _companionPositionX ?? System.Math.Clamp(DEFAULT_COMPANION_X + _legacyCompanionOffsetX, 0f, 1f);
			set => _companionPositionX = ClampCompanionPosition(value, DEFAULT_COMPANION_X);
		}

		/// <summary>Vertical travel within the screen's safe area. 0 is bottom, 1 is top.</summary>
		public float CompanionPositionY
		{
			get => _companionPositionY ?? System.Math.Clamp(DEFAULT_COMPANION_Y + _legacyCompanionOffsetY, 0f, 1f);
			set => _companionPositionY = ClampCompanionPosition(value, DEFAULT_COMPANION_Y);
		}

		[JsonProperty("CompanionOffsetX")]
		private float LegacyCompanionOffsetX
		{
			set => _legacyCompanionOffsetX = ClampLegacyCompanionOffset(value);
		}

		[JsonProperty("CompanionOffsetY")]
		private float LegacyCompanionOffsetY
		{
			set => _legacyCompanionOffsetY = ClampLegacyCompanionOffset(value);
		}

		private static float ClampCompanionPosition(float value, float fallback) =>
			float.IsFinite(value) ? System.Math.Clamp(value, 0f, 1f) : fallback;

		private static float ClampLegacyCompanionOffset(float value) =>
			float.IsFinite(value) ? System.Math.Clamp(value, -.15f, .15f) : 0f;

		public float LaneTransparent { get; set; }

		public bool UseCutIn { get; set; }

		public bool HiddenSkillAndPraise { get; set; }

		public bool UseSimultaneousPushingLine { get; set; }

		public bool UseSubtractiveScore { get; set; }

		public bool UseVibration { get; set; }

		/// <summary>
		/// The on-screen pause button pauses only on a second tap soon after the first, so a finger that brushes
		/// it does not stop the song. The back key and the system taking the screen still pause at once.
		/// </summary>
		public bool DoubleTapToPause { get; set; }

		public bool UseAllPerfectEffect { get; set; }

		public LiveModeType LiveMode { get; set; }

		private float _longNoteBodyOpacity = 1f;

		public float LongNoteBodyOpacity
		{
			get => _longNoteBodyOpacity;
			set => _longNoteBodyOpacity = System.Math.Clamp(value, 0f, 1f);
		}

		// Older files used zero to select the default. The new setting allows a fully hidden body.
		[JsonProperty("NoteAlpha")]
		private float LegacyNoteAlpha
		{
			set => LongNoteBodyOpacity = value == 0f ? 1f : value;
		}

		public const float DEFAULT_GUIDE_OPACITY = 0.6f;

		private float _guideOpacity = DEFAULT_GUIDE_OPACITY;

		public float GuideOpacity
		{
			get => _guideOpacity;
			set => _guideOpacity = System.Math.Clamp(value, 0f, 1f);
		}

		// Older files used zero to select the default. The new setting allows fully hidden guides.
		[JsonProperty("GuideAlpha")]
		private float LegacyGuideAlpha
		{
			set => GuideOpacity = value == 0f ? DEFAULT_GUIDE_OPACITY : value;
		}

		public float JudgeLineAlpha { get; set; }

		public int NoteSkinIndex { get; set; }

		public int AutoSaveIntervalIndex { get; set; }

		public int ScoreMakerPreviewModeIndex { get; set; }

		public int NoteSeIndex { get; set; }

		public bool IsMirror { get; set; }

		public MVQualityType QualityType { get; set; }

		public bool ShowAccuracyBar { get; set; }

		public float AccuracyBarHeight { get; set; } = 1f;

		public const float MIN_STAGE_SCALE = 0.5f;

		public const float MAX_STAGE_SCALE = 1.5f;

		public const float MAX_STAGE_OFFSET = 0.5f;

		private float _stageScale = 1f;

		private float _stageOffsetX;

		private float _stageOffsetY;

		/// <summary>
		/// How large the stage (lane, notes, judgement text, combo and hit effects) is drawn, about the middle of
		/// the judgement line. 1 is the stage as designed. Touches are mapped back, so the hit areas follow.
		/// </summary>
		public float StageScale
		{
			get => _stageScale;
			set => _stageScale = float.IsFinite(value) ? System.Math.Clamp(value, MIN_STAGE_SCALE, MAX_STAGE_SCALE) : 1f;
		}

		/// <summary>How far the stage is moved right, in screen heights (so the same on every aspect ratio).</summary>
		public float StageOffsetX
		{
			get => _stageOffsetX;
			set => _stageOffsetX = ClampStageOffset(value);
		}

		/// <summary>How far the stage is moved up, in screen heights.</summary>
		public float StageOffsetY
		{
			get => _stageOffsetY;
			set => _stageOffsetY = ClampStageOffset(value);
		}

		private static float ClampStageOffset(float value) =>
			float.IsFinite(value) ? System.Math.Clamp(value, -MAX_STAGE_OFFSET, MAX_STAGE_OFFSET) : 0f;

		public bool ShowFastLate { get; set; }

		public bool ShowFlickMiss { get; set; }

		// Older settings used one switch for both captions. Only read that key during migration.
		[JsonProperty("IsFastLateFlick")]
		private bool LegacyFastLateFlick
		{
			set { ShowFastLate = ShowFlickMiss = value; }
		}

		/// <summary>
		/// Frame rate cap for live play, in Hz. 0 follows the display refresh rate.
		/// The runtime limits this to supported refresh rates.
		/// </summary>
		public int FrameRateLimit { get; set; }

		/// <summary>
		/// Render resolution for live play, as a cap on the screen's short edge in pixels. 0 picks a size from
		/// the screen density, -1 keeps the native size. The runtime limits this to the supported choices.
		/// </summary>
		public int RenderResolution { get; set; }

		/// <summary>
		/// Judge an input at the frame it was read (legacy) instead of at the moment the touch was sampled.
		/// The legacy path multiplies the touch latency by one frame time and therefore shrinks it 60x;
		/// it is kept for players who prefer that feel.
		/// </summary>
		public bool UseLegacyJudgeTiming { get; set; }

		/// <summary>
		/// Hand out a frame's presses the old way: presses read in one frame (closer than 1/60 s) compete for
		/// their notes as one chord. Off, every press is judged on its own in timestamp order, which does not
		/// depend on the frame rate. Legacy judge timing always uses the old way, since it flattens timestamps.
		/// </summary>
		public bool UseFramePressMatching { get; set; }

		public bool PreferNoteFaceOnSameBeat { get; set; }

		public bool? UseVSync { get; set; }

		public int NoteEffect { get; set; }

		[JsonProperty("_noteShowRate")]
		private float _noteShowRate;

		[JsonIgnore]
		public float NoteShowRate
		{
			get
			{
				return 1f - _noteShowRate;
			}
			set
			{
				_noteShowRate = 1f - value;
			}
		}

		public int FeverEffectTypeIndex { get; set; }

		public int? TotalPowerUpperLimit { get; set; }

		public int? TotalPowerLowerLimit { get; set; }

		public int? CustomRoomTotalPowerUpperLimit { get; set; }

		public int? CustomRoomTotalPowerLowerLimit { get; set; }

		public bool ShowsRoomId { get; set; }

		public int CustomRoomScoreSettingIndex { get; set; }

		public bool CustomRoomIsDisplayPlayerInfo { get; set; }

		public int[] CustomRoomSelectedDifficulties { get; set; }

		public int CustomRoomSelectedMusicType { get; set; }

		public int ScoreSelectType { get; set; }

		public int? CustomMusicScoreMusicInfoDisplayMode { get; set; }

		public int? CustomMusicScoreLiveBackgroundMode { get; set; }

		public int? CustomMusicScoreAutoFakePerfectMode { get; set; }

		public int? CustomMusicScoreAutoResultAnimation { get; set; }

		public bool UseMaimaiMusicInfoSe { get; set; }

		[JsonIgnore]
		public bool UsesCustomMusicScoreMusicInfoDisplay
		{
			get
			{
				return (CustomMusicScoreMusicInfoDisplayMode ?? MUSIC_INFO_DISPLAY_MODE_CUSTOM_SCORE) == MUSIC_INFO_DISPLAY_MODE_CUSTOM_SCORE;
			}
		}

		[JsonIgnore]
		public bool SkipsCustomMusicScoreMusicInfo
		{
			get
			{
				return (CustomMusicScoreMusicInfoDisplayMode ?? MUSIC_INFO_DISPLAY_MODE_CUSTOM_SCORE) == MUSIC_INFO_DISPLAY_MODE_SKIP;
			}
		}

		/// <summary>
		/// The 「播放 2D MV」 switch: false plays a chart that ships a 2D MV over its usual background instead.
		/// Stored as <see cref="CustomMusicScoreLiveBackgroundMode"/>, which older saves already hold.
		/// </summary>
		[JsonIgnore]
		public bool UsesCustomMusicScore2DMVBackground
		{
			get
			{
				return (CustomMusicScoreLiveBackgroundMode ?? CUSTOM_MUSIC_SCORE_BACKGROUND_MODE2_DMV) == CUSTOM_MUSIC_SCORE_BACKGROUND_MODE2_DMV;
			}
			set
			{
				CustomMusicScoreLiveBackgroundMode = value ? CUSTOM_MUSIC_SCORE_BACKGROUND_MODE2_DMV : CUSTOM_MUSIC_SCORE_BACKGROUND_MODE_JACKET;
			}
		}

		[JsonIgnore]
		public bool UsesAutoFakePerfectMode
		{
			get
			{
				return (CustomMusicScoreAutoFakePerfectMode ?? AUTO_FAKE_PERFECT_MODE_AUTO) == AUTO_FAKE_PERFECT_MODE_FAKE_PERFECT;
			}
		}

		[JsonIgnore]
		public int AutoResultAnimationMode
		{
			get
			{
				return CustomMusicScoreAutoResultAnimation ?? AUTO_RESULT_ANIMATION_NONE;
			}
		}

		public LiveSettingData()
		{
			ShowsRoomId = true;
			JudgeLineAlpha = 1f;
			AutoSaveIntervalIndex = 0;
			ScoreMakerPreviewModeIndex = 0;
			CustomRoomIsDisplayPlayerInfo = true;
			UseCutIn = true;
			LiveMode = LiveModeType.Default3D;
			UseAllPerfectEffect = true;
			QualityType = MVQualityType.Default;
			FrameRateLimit = 0;
			RenderResolution = 0;
			UseLegacyJudgeTiming = false;
			UseFramePressMatching = false;
			PreferNoteFaceOnSameBeat = true;
			NoteEffect = 1;
			_noteShowRate = 0f;
			FeverEffectTypeIndex = 0;
			UseSimultaneousPushingLine = true;
			UseVibration = true;
			NoteSpeed = 6f;
			TimingAdjustData = 0f;
			AudioLatencyMs = 0f;
			VisualLatencyMs = 0f;
			JudgeOffsetMs = 0f;
			Brightness = 1f;
			MovieBrightness = 1f;
			LaneTransparent = 1f;
			CustomMusicScoreMusicInfoDisplayMode = MUSIC_INFO_DISPLAY_MODE_CUSTOM_SCORE;
			CustomMusicScoreLiveBackgroundMode = CUSTOM_MUSIC_SCORE_BACKGROUND_MODE2_DMV;
			UseMaimaiMusicInfoSe = false;
		}

        internal LiveSettingData CopyForPlayback()
        {
            var copy = (LiveSettingData)MemberwiseClone();
            copy.CustomRoomSelectedDifficulties = CustomRoomSelectedDifficulties == null ? null : (int[])CustomRoomSelectedDifficulties.Clone();
            return copy;
        }

		public static string GetLiveModeTextKey(LiveModeType mode)
		{
			switch (mode)
			{
				case LiveModeType.High3D:
				case LiveModeType.Default3D:
					return "WORD_3DMV";
				case LiveModeType.Mode2D:
					return "WORD_2DMV";
				case LiveModeType.Low:
					return "WORD_2D";
				case LiveModeType.OriginalMV:
					return "WORD_ORIGINAL_MV";
				default:
					return "WORD_3DMV";
			}
		}

		public float GetJudgeLineAlpha()
		{
			return JudgeLineAlpha == 0f ? 1f : JudgeLineAlpha;
		}

		public void SetNoteShowRate(float optionValue)
		{
			_noteShowRate = optionValue / 100f;
		}

		public static float CalculateNoteShowRate(float optionValue)
		{
			return 1f - optionValue / 100f;
		}
	}
}
