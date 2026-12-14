using OpenSekai.Shared.Diagnostics;
using OpenSekai.Shared.UI;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Settings;
using System;
using System.Collections.Generic;
using System.Linq;
using Sekai.Core;
using Sekai.Core.Live;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using LitMotion;
using CriWare;
using Sekai;

namespace Sekai.Live
{
	public class LiveFrontView : LiveViewBase
	{
		[UnityEngine.Serialization.FormerlySerializedAs("_liveRoot")]
		[SerializeField]
		private Transform liveRoot;

		[UnityEngine.Serialization.FormerlySerializedAs("_fade")]
		[SerializeField]
		private SpriteRenderer fade;

		[UnityEngine.Serialization.FormerlySerializedAs("_deadMask")]
		[SerializeField]
		private SpriteRenderer deadMask;

		[UnityEngine.Serialization.FormerlySerializedAs("_laneView")]
		[SerializeField]
		private LaneView laneView;

		[UnityEngine.Serialization.FormerlySerializedAs("_musicInfo")]
		[SerializeField]
		private MusicInfoView musicInfo;

		[UnityEngine.Serialization.FormerlySerializedAs("_backgroundRenderer")]
		[SerializeField]
		private Renderer backgroundRenderer;

		[UnityEngine.Serialization.FormerlySerializedAs("_judgmentView")]
		[SerializeField]
		private JudgmentView judgmentView;

		[UnityEngine.Serialization.FormerlySerializedAs("_judgmentDescriptionView")]
		[SerializeField]
		private JudgmentDescriptionView judgmentDescriptionView;

		[UnityEngine.Serialization.FormerlySerializedAs("_comboView")]
		[SerializeField]
		private ComboView comboView;

		[UnityEngine.Serialization.FormerlySerializedAs("_scoreView")]
		[SerializeField]
		private ScoreView scoreView;

		[UnityEngine.Serialization.FormerlySerializedAs("_lifeView")]
		[SerializeField]
		private LifeView lifeView;

		[UnityEngine.Serialization.FormerlySerializedAs("_liveResultView")]
		[SerializeField]
		private LiveResultView liveResultView;

		[UnityEngine.Serialization.FormerlySerializedAs("_cutinManager")]
		[SerializeField]
		private CutinManager cutinManager;

		[UnityEngine.Serialization.FormerlySerializedAs("_countdownView")]
		[SerializeField]
		private CountdownView countdownView;

		[UnityEngine.Serialization.FormerlySerializedAs("_screenEffectView")]
		[SerializeField]
		private ScreenEffectView screenEffectView;

		[UnityEngine.Serialization.FormerlySerializedAs("_effectRoot")]
		[SerializeField]
		private Transform effectRoot;

		[UnityEngine.Serialization.FormerlySerializedAs("_effectCamera")]
		[SerializeField]
		private Camera effectCamera;

		[UnityEngine.Serialization.FormerlySerializedAs("_cameraSizeUpdater")]
		[SerializeField]
		private CameraSizeUpdater cameraSizeUpdater;

		[UnityEngine.Serialization.FormerlySerializedAs("_frontViewCamera")]
		[SerializeField]
		private Camera frontViewCamera;

		[UnityEngine.Serialization.FormerlySerializedAs("_autoLabel")]
		[SerializeField]
		private GameObject autoLabel;

		[UnityEngine.Serialization.FormerlySerializedAs("_consecutiveAutoLiveView")]
		[SerializeField]
		private ConsecutiveAutoLiveView consecutiveAutoLiveView;

		[UnityEngine.Serialization.FormerlySerializedAs("_noteShowRateView")]
		[SerializeField]
		private NoteShowRateView noteShowRateView;

		private Material _backgroundMaterial;
		private Background2DView _backgroundView;
		private float _backgroundFade;

		private BaseLiveController _baseController;
		private NotesViewManager _notesViewManager;
		private LiveHitEffectSkin _hitFxSkin;
		private TapEffectView _tapEffect;
		private LongTapEffectView _longTapEffectView;
		private bool _demoEffectsPrepared;
		private bool _musicInfoOff;
		private MusicInfoView _resolvedMusicInfo;
		private MotionHandle _musicStartMotion;
		private MotionHandle _backgroundMotion;
		private MotionHandle _spriteAlphaMotion;
		// The opacity the HUD sprites were last drawn at, so a view that repaints its own sprites can be put back under it.
		private float _spriteAlpha = 1f;
		private MotionHandle _fadeMotion;
		private readonly Dictionary<SpriteRenderer, float> _spriteRendererAlphaDict = new Dictionary<SpriteRenderer, float>();
		private bool _isAuto;
		private AccuracyBarView _accuracyBar;
		private LiveCompanionView _companion;
		private LiveTouchOverlay _touchOverlay;
		private LiveStageRoot _stage;
		private bool _isPlayedHaptic;
		private int _life;
		private int _lastScreenWidth;
		private int _lastScreenHeight;
		private float _effectCameraBaseFieldOfView = -1f;

		private static readonly int _tapEffectViewMatrixId = Shader.PropertyToID("_TapEffectViewMatrix");
		private static readonly int _tapEffectProjectionMatrixId = Shader.PropertyToID("_TapEffectProjectionMatrix");

		public ConsecutiveAutoLiveView ConsecutiveAutoLiveView => consecutiveAutoLiveView;

		public ScoreView ScoreView => scoreView;

		private readonly HudViewBindings _hudBindings = new HudViewBindings();

		internal void SetupHud(LiveHudSkin skin, LiveMusicData musicData, LiveMaterialAudio audio = null)
		{
			_hudBindings.Setup(transform, skin);
			RemoveCompanion();
			_companion = LiveCompanionView.Create(liveRoot, skin, audio, _baseController?.Settings);
			var dan = (_baseController?.BootData as FreeLiveBootData)?.DanSong;
			lifeView?.Setup(dan?.AllowPause == false ? null : OnPause, dan?.InitialLife,
				_baseController?.Settings?.DoubleTapToPause == true);
			scoreView?.Setup(musicData, skin);
		}

		public override void Setup(BaseLiveController controller)
		{
			foreach (object _ in SetupSteps(controller)) { }
		}

		/// <summary>
		/// The view's setup a piece per step: the cameras and child views, the HUD, the judgment views,
		/// the lane, the note views, then the effects and the layout. The view is awake between steps;
		/// <see cref="Update"/> leaves the layout alone until the last step lays it out.
		/// </summary>
		public override IEnumerable<object> SetupSteps(BaseLiveController controller)
		{
			using (FrameSpans.Measure("front.begin")) BeginSetup(controller);
			yield return null;
			var boot = controller?.BootData as FreeLiveBootData;
			using (FrameSpans.Measure("front.hud")) SetupHud(boot?.HudSkin, controller?.BootData?.MusicData, boot?.MaterialAudio);
			yield return null;
			using (FrameSpans.Measure("front.judgment"))
			{
				comboView?.Setup(controller?.Settings?.UseAllPerfectEffect ?? false, boot?.ComboSkin);
				judgmentView?.Setup(boot?.JudgmentSkin, controller?.Settings?.UsesAutoFakePerfectMode ?? false);
				judgmentDescriptionView?.Setup(boot?.JudgmentSkin, controller?.Settings);
				countdownView?.Setup();
				_hitFxSkin = boot?.HitFxSkin;
				screenEffectView?.Setup(_hitFxSkin);
			}

			yield return null;
			using (FrameSpans.Measure("front.info"))
			{
				using (FrameSpans.Measure("info.cutin")) cutinManager?.Setup(controller?.BootData);
				using (FrameSpans.Measure("info.music")) if (!_musicInfoOff) musicInfo?.Setup(controller?.BootData);
				using (FrameSpans.Measure("info.showRate")) noteShowRateView?.Setup(controller?.Settings);
				using (FrameSpans.Measure("info.autoLive"))
					consecutiveAutoLiveView?.Setup(OnConsecutiveAutoLivePause, OnConsecutiveAutoLiveResume, OnConsecutiveAutoLiveFinish, frontViewCamera);
			}

			yield return null;
			using (FrameSpans.Measure("front.lane")) laneView?.Setup(controller?.Settings, boot?.LaneSkin);
			yield return null;
			using (FrameSpans.Measure("front.notes")) SetupNotesView();
			yield return null;
			using (FrameSpans.Measure("front.finish")) FinishSetup(boot);
		}

		private void BeginSetup(BaseLiveController controller)
		{
			base.Setup(controller);
			_baseController = controller;
			_life = LiveConfig.Life;
			_isAuto = controller?.BootData?.IsAuto == true;
			SetupCameras();
			SoundManager.NotifySceneAudioListenersChanged();
			SetupBackgroundMaterial(controller);
			SetupDeadMask();
			ResolveChildViews();
			SetupStage(controller);
			if (controller?.Settings?.ShowAccuracyBar == true && !_isAuto)
				_accuracyBar = AccuracyBarView.Create(transform);
			// The resource pack page's demo has no judging to diagnose.
			if (LiveTouchOverlay.IsRequested && controller is not LiveDemoController)
				_touchOverlay = LiveTouchOverlay.Create(transform, liveRoot, _stage?.Root);
			// Update lays the view out when the screen size changes; the last step does it once, so until
			// then it should see nothing new.
			_lastScreenWidth = Screen.width;
			_lastScreenHeight = Screen.height;
		}

		/// <summary>
		/// Moves the stage's views under their own node when the settings move or scale the stage
		/// (<see cref="LiveStageRoot"/>), and lays it out. The resource pack page's demo keeps the designed stage.
		/// </summary>
		private void SetupStage(BaseLiveController controller)
		{
			if (_stage == null && controller is not LiveDemoController)
			{
				_stage = LiveStageRoot.Create(liveRoot, controller?.Settings, new[]
				{
					TransformOf(laneView), TransformOf(noteShowRateView), TransformOf(judgmentView),
					TransformOf(judgmentDescriptionView), TransformOf(comboView)
				});
			}

			_stage?.Apply(frontViewCamera);
		}

		private static Transform TransformOf(Component component) => component != null ? component.transform : null;

		private void FinishSetup(FreeLiveBootData boot)
		{
			using (FrameSpans.Measure("finish.tapEffect")) SetupTapEffect();
			using (FrameSpans.Measure("finish.layout")) RefreshScreenDependentLayout(force: true);
			using (FrameSpans.Measure("finish.alpha"))
			{
				CacheSpriteRendererAlpha();
				UpdateSpriteAlpha(0f);
			}

			if (autoLabel != null)
			{
				autoLabel.SetActive(false);
			}
			using (FrameSpans.Measure("finish.result")) liveResultView?.Setup(boot?.ResultFxSkin);
		}

		public override void OnLoad()
		{
			SetupCameras();
			UpdateSpriteAlpha(0f);
			cutinManager?.Load();
		}

		public override void OnUnload()
		{
			RemoveCompanion();
			if (_accuracyBar != null) _accuracyBar.Remove();
			if (_touchOverlay != null) Destroy(_touchOverlay.gameObject);
			if (_stage != null) LiveStageRoot.Clear();
			_hitFxSkin?.ResetPlayback();
			_longTapEffectView?.Clear();
			CancelMotions();
			liveResultView?.Unload();
			cutinManager?.Dispose();
			_tapEffect?.Dispose();
		}

		private void RemoveCompanion()
		{
			_companion?.Dispose();
			_companion = null;
		}

		public override void MusicStart(float musicTime)
		{
			// Keep the page's ground behind its exit animation until the clip cover takes over.
			if (IsClip && fade != null)
			{
				fade.color = UiTheme.Current.Ground;
				fade.enabled = true;
			}
			bool skipMusicInfo = _baseController?.BootData?.IsCustomMusicScore == true &&
				_baseController?.BootData?.LiveSettingData?.SkipsCustomMusicScoreMusicInfo == true;

			_musicStartMotion.TryCancel();
			_introFinished = false;
			if (skipMusicInfo)
			{
				_introFinished = true;
				// Skip mode: immediately disable MusicInfoView and set brightness
				LiveEntryCurtain.Release();
				MusicInfoView musicInfoView = ResolveMusicInfo();
				if (musicInfoView != null)
				{
					musicInfoView.gameObject.SetActive(false);
				}
				SetBackgroundFade(1f);
				return;
			}

			if (_baseController?.BootData?.MusicData?.PlayStartEffectEnabled == true)
			{
				UpdateSpriteAlpha(0f);
				_musicStartMotion = LiveMotion.Delay(MUSIC_INFO_START_DELAY_SECONDS, () =>
				{
					MusicInfoView info = ResolveMusicInfo();
					// The library's loading screen fades out as the page fades in over it.
					LiveEntryCurtain.Release();
					if (info == null)
					{
						_introFinished = true;
					}
					else
					{
						// The callback fires once the page has faded out completely.
						info.Play(1f, false, 0f, () => _introFinished = true, null);
					}
					FadeInBackground();
				});
				return;
			}

			// Without the start effect the page is switched off straight away and never calls back.
			LiveEntryCurtain.Release();
			ResolveMusicInfo()?.Play(1f, false, 0f, null, null);
			_introFinished = true;
			SetBackgroundFade(1f);
		}

		private bool _introFinished = true;

		public override bool IsIntroFinished => _introFinished;

		/// <summary>The 0.1 s before the page is asked to play, then the page itself.</summary>
		private const float MUSIC_INFO_START_DELAY_SECONDS = 0.1f;

		public override float IntroDurationSeconds
		{
			get
			{
				bool skipMusicInfo = _baseController?.BootData?.IsCustomMusicScore == true &&
					_baseController?.BootData?.LiveSettingData?.SkipsCustomMusicScoreMusicInfo == true;
				if (skipMusicInfo || _baseController?.BootData?.MusicData?.PlayStartEffectEnabled != true)
				{
					return 0f;
				}

				MusicInfoView info = ResolveMusicInfo();
				return info != null ? MUSIC_INFO_START_DELAY_SECONDS + info.PlayDurationSeconds : 0f;
			}
		}

		/// <summary>The skip button takes the pause button's place until it is pressed or hidden.</summary>
		public override void ShowSkip(Action onSkip)
		{
			lifeView?.ShowSkip(onSkip);
		}

		public override void HideSkip()
		{
			lifeView?.HideSkip();
		}

		public override void RhythmGameStart()
		{
			if (_accuracyBar != null) _accuracyBar.gameObject.SetActive(true);
			lifeView?.CalculateButtonBounds(frontViewCamera);
			consecutiveAutoLiveView?.CalculateButtonBounds(frontViewCamera);
			FadeIn();
		}

		public override void OnUpdate(float musicTime) =>
			OnUpdateFrame(musicTime, (float)(_baseController?.BootData?.MusicData?.AudioToChartTime(musicTime) ?? musicTime));

		internal override void OnUpdateFrame(float musicTime, float viewTime)
		{
			_isPlayedHaptic = false;
			_companion?.SyncSong(viewTime);
			_notesViewManager?.OnUpdate(viewTime);
			_longTapEffectView?.Excute(viewTime);
			UpdateLaneMask();
		}

		private void Update()
		{
			RefreshScreenDependentLayout(force: false);
			_companion?.Draw(Mathf.Min(Time.unscaledDeltaTime, .1f));
		}

		public override void CreateNotePool(Dictionary<(NoteCategory, NoteType), int> notePoolCount)
		{
			_notesViewManager?.CreateNotePool(_baseController, notePoolCount);
		}

		public override IEnumerable<object> CreateNotePoolSteps(Dictionary<(NoteCategory, NoteType), int> notePoolCount) =>
			_notesViewManager != null ? _notesViewManager.CreateNotePoolSteps(_baseController, notePoolCount) : System.Array.Empty<object>();

		public override void SpawnNote(NoteBase note)
		{
			if (note == null)
			{
				return;
			}

			_notesViewManager?.SpawnNote(note);
			if (note is LongNote && note.State != NoteState.Done)
			{
				_longTapEffectView?.Add(note);
			}
		}

		public override void UnspawnNote(NoteBase note)
		{
			if (note == null)
			{
				return;
			}

			_notesViewManager?.UnspawnNote(note);
			if (note is LongNote)
			{
				_longTapEffectView?.Remove(note);
			}
		}

		/// <summary>The hit effects, for a dynamic stage that plays them from its own engine (OpenSekai.NextSekai).</summary>
		internal TapEffectView TapEffect => _tapEffect;

		/// <summary>The hold effects, for a dynamic stage that plays them from its own engine.</summary>
		internal LongTapEffectView LongTapEffect => _longTapEffectView;

		/// <summary>The camera the hit effects are drawn by, which a dynamic stage lines up with its own lanes.</summary>
		internal Camera EffectCamera => effectCamera;

		public override void NativeHitSound(NoteBase note, string cue) => _tapEffect?.PlayNativeCue(note, cue);

		internal override void JudgmentInputFeedback(NoteBase note) => _tapEffect?.JudgmentInputFeedback(note, HapticCheck);
		internal override void JudgmentVisualFeedback(NoteBase note) => PresentJudgment(note, playInputFeedback: false);
		public override void JudgmentNote(NoteBase note)
		{
			PresentJudgment(note, playInputFeedback: true);
		}

		private void PresentJudgment(NoteBase note, bool playInputFeedback)
		{
			if (note == null)
			{
				return;
			}

			// A note without judgement shows nothing at all. Publication already stops it; this guards
			// direct callers.
			if (!note.HasJudgment)
			{
				return;
			}

			// Normal notes: play effect and show judgment text. Several notes can land on the same frame;
			// only the worst of them owns the popup, and the fast/late caption follows that same note.
			_accuracyBar?.Record(note);
			_tapEffect?.Excute(note, HapticCheck, playInputFeedback);
			screenEffectView?.Excute(note);
			ShowJudgmentText(note);
		}

		/// <summary>
		/// The same popup without the effect. An autoplay session grades the interior markers of a bar
		/// through stretches where nothing else is graded (the friction section of DEINOS); those
		/// markers are not drawn, so the popup was the one thing that stopped refreshing.
		/// </summary>
		public override void JudgmentText(NoteBase note)
		{
			if (note == null || !note.HasJudgment)
			{
				return;
			}

			ShowJudgmentText(note);
		}

		private void ShowJudgmentText(NoteBase note)
		{
			if (judgmentView == null || judgmentView.Excute(note.JudgeInfo))
			{
				judgmentDescriptionView?.Excute(note.JudgeInfo);
			}
		}

		public override void Unpicked(int lane, ref LiveTouch touch)
		{
			_tapEffect?.Unpicked(lane, ref touch);
		}

		public override void UpdateCombo(LiveScore score)
		{
			cutinManager?.UpdateCombo(score);
			comboView?.Excute(score);
			_companion?.Combo(score.combo);
			ReapplySpriteFade();
		}

		public override void SetupScore(LiveScore score)
		{
			scoreView?.SetupScore(score);
			_companion?.Reset(score.combo);
			UpdateLife(score);
			ReapplySpriteFade();
		}

		public override void UpdateScore(LiveScore score)
		{
			UpdateScore(ref score, 0);
		}

		public override void UpdateScore(ref LiveScore score, int addScore)
		{
			scoreView?.UpdateScore(ref score, addScore);
			ReapplySpriteFade();
		}

		public override void UpdateLife(LiveScore score)
		{
			lifeView?.Excute(score.life);
			_companion?.State.Life(score.life, LiveConfig.Life);
			_life = score.life;
		}

		public override void Result(int result)
		{
			var type = (LiveResultAnimationType)result;
			_companion?.StopVoice();
			_companion?.State.Result(type);
			liveResultView?.Execute(type);
		}

		// Every hit effect playing when the live pauses, the default skin's too: the skin only knows the
		// controllers a material pack bound (X-B4).
		private readonly List<ParticleSystemController> _pausedEffects = new List<ParticleSystemController>();

		public override void Pause()
		{
			CriWare.CriAtomAudioRuntime.StopNotes();
			_companion?.StopVoice();
			_hitFxSkin?.SetPaused(true);
			if (_companion != null) _companion.State.Paused = true;
			GetComponentsInChildren(false, _pausedEffects);
			foreach (var effect in _pausedEffects) effect.SetPackPaused(true);
			_longTapEffectView?.Silence();
			countdownView?.StopCountdown();
		}

		public override void Resume()
		{
			foreach (var effect in _pausedEffects)
				if (effect != null) effect.SetPackPaused(false);
			_pausedEffects.Clear();
			_hitFxSkin?.SetPaused(false);
			if (_companion != null) _companion.State.Paused = false;
		}

		// A retry or a practice cut while paused starts clean: nothing stays frozen for the next take.
		private void ReleasePausedEffects()
		{
			foreach (var effect in _pausedEffects)
				if (effect != null) effect.ResetPackPlayback();
			_pausedEffects.Clear();
		}

		internal void SchedulePracticeLines(MusicScore score, float lead) => _notesViewManager?.SchedulePracticeLines(score, lead);

		internal void ClearPracticeFrame()
		{
			CriWare.CriAtomAudioRuntime.StopNotes();
			_accuracyBar?.ClearSamples();
			_companion?.Reset();
			ReleasePausedEffects();
			_hitFxSkin?.ResetPlayback();
			comboView?.Clear();
			scoreView?.Clear();
			lifeView?.Clear();
			cutinManager?.Clear();
			_notesViewManager?.Clear();
			_tapEffect?.Clear();
			_longTapEffectView?.Clear();
			_life = LiveConfig.Life;
			ReapplySpriteFade();
		}

		public override void Retry()
		{
			CancelMotions();
			if (_accuracyBar != null) _accuracyBar.gameObject.SetActive(false);
			if (_touchOverlay != null) _touchOverlay.Clear();
			ClearPracticeFrame();
			if (autoLabel != null)
			{
				autoLabel.SetActive(false);
			}
			UpdateSpriteAlpha(0f);
		}

		public override void Finish()
		{
			FadeOut(1f);
		}

		public override void Finish(float duration)
		{
			FadeOut(duration);
		}

		public override void Countdown()
		{
			countdownView?.StartCountdown();
		}

		public void UpdateSkill(SkillData skillData, float time, LiveScore score, bool isEncore)
		{
			cutinManager?.UpdateSkill(skillData, time, score, isEncore);
		}

		private void SetupBackgroundMaterial(BaseLiveController controller)
		{
			_backgroundMotion.TryCancel();
			if (_backgroundView != null) _backgroundView.MovieModeChanged -= ApplyBackgroundBrightness;
			_backgroundView = controller?.GetComponentInChildren<Background2DView>(true);
			if (_backgroundView != null) _backgroundView.MovieModeChanged += ApplyBackgroundBrightness;
			ResolveBackgroundRenderer();
			if (backgroundRenderer == null)
			{
				return;
			}

			UpdateBackgroundScale();

			if (_backgroundMaterial != null)
			{
				Destroy(_backgroundMaterial);
			}

			Material sourceMaterial = backgroundRenderer.sharedMaterial ?? backgroundRenderer.material;
			if (sourceMaterial != null)
			{
				_backgroundMaterial = new Material(sourceMaterial);
				backgroundRenderer.material = _backgroundMaterial;
				_backgroundMaterial.mainTexture = controller?.BackgroundTexture;
				SetBackgroundFade(0f);
			}

			backgroundRenderer.enabled = true;
		}

		private void UpdateBackgroundScale()
		{
			if (backgroundRenderer == null || cameraSizeUpdater == null)
			{
				return;
			}

			float height = cameraSizeUpdater.OrthographicSize * 2f;
			float aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : ScreenConfig.Aspect;
			backgroundRenderer.transform.localScale = new Vector3(height * aspect, height, 1f);
		}

		private void SetupDeadMask()
		{
			if (deadMask == null || cameraSizeUpdater == null)
			{
				return;
			}

			float orthographicSize = cameraSizeUpdater.OrthographicSize;
			float height = orthographicSize * 2f;
			float aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : 16f / 9f;
			deadMask.size = new Vector2(height * aspect, height);
		}

		private void RefreshScreenDependentLayout(bool force)
		{
			int currentWidth = Screen.width;
			int currentHeight = Screen.height;
			if (currentWidth <= 0 || currentHeight <= 0)
			{
				return;
			}
			if (!force && currentWidth == _lastScreenWidth && currentHeight == _lastScreenHeight)
			{
				return;
			}

			_lastScreenWidth = currentWidth;
			_lastScreenHeight = currentHeight;
			// OpenSekai: desktop windows can be resized during live; keep camera/world-space effects aligned.
			ResolveCameraReferences();
			cameraSizeUpdater?.ForceUpdate();
			_stage?.Apply(frontViewCamera);
			UpdateBackgroundScale();
			SetupDeadMask();
			RefreshTapEffectProjection();
			if (_accuracyBar != null && frontViewCamera != null)
			{
				var line = new Vector3(0f, LiveConfig.JudgmentPositions[0].y, 0f);
				var point = (_stage != null ? _stage.Root : liveRoot != null ? liveRoot : transform).TransformPoint(line);
				if (laneView?.JudgeLineBounds is Bounds bounds)
					point.y = Mathf.Min(point.y, bounds.min.y);
				var screen = frontViewCamera.WorldToScreenPoint(point);
				_accuracyBar.PlaceBelowLine(screen, Screen.safeArea, _baseController.Settings.AccuracyBarHeight);
			}
			screenEffectView?.RefreshScreenSize();
			_companion?.Place(frontViewCamera, Screen.safeArea);
			lifeView?.CalculateButtonBounds(frontViewCamera);
			consecutiveAutoLiveView?.CalculateButtonBounds(frontViewCamera);
		}

		private void UpdateLaneMask()
		{
			if (deadMask == null)
			{
				return;
			}

			Color color = deadMask.color;
			float targetAlpha = _life == 0 ? 1f : 0f;
			color.a += (targetAlpha - color.a) * 0.1f;
			deadMask.color = color;
		}

		private void ResolveBackgroundRenderer()
		{
			if (backgroundRenderer != null)
			{
				return;
			}

			Transform backgroundTransform = transform.Find("Background");
			backgroundRenderer = backgroundTransform != null ? backgroundTransform.GetComponent<Renderer>() : null;
		}

		private void FadeInBackground()
		{
			if (_backgroundMaterial == null)
			{
				return;
			}

			_backgroundMotion.TryCancel();
			_backgroundMotion = LMotion.Create(_backgroundFade, 1f, 2f)
				.WithEase(Ease.OutQuad)
				.WithScheduler(LiveMotion.Scheduler())
				.Bind(SetBackgroundFade);
		}

		private void SetBackgroundFade(float fadeAmount)
		{
			_backgroundFade = fadeAmount;
			ApplyBackgroundBrightness();
		}

		private void ApplyBackgroundBrightness()
		{
			if (_backgroundMaterial == null)
			{
				return;
			}

			// The movie material already applies MovieBrightness before the intro fade.
			float brightness = _backgroundView != null && _backgroundView.IsMovieModeActive
				? _backgroundFade
				: _backgroundFade * Mathf.Clamp01(_baseController?.Settings?.Brightness ?? 1f);
			_backgroundMaterial.color = new Color(brightness, brightness, brightness, 1f);
		}

		private void SetFadeAlpha(float alpha)
		{
			if (fade == null)
			{
				return;
			}

			Color color = fade.color;
			float clamped = Mathf.Clamp01(alpha);
			color.r = 0f;
			color.g = 0f;
			color.b = 0f;
			color.a = clamped;
			fade.color = color;
		}

		private void FadeIn()
		{
			_fadeMotion.TryCancel();
			if (fade != null)
			{
				fade.enabled = false;
				SetFadeAlpha(0f);
			}

			if (!IsClip && _baseController?.BootData?.MusicData?.PlayStartEffectEnabled == true)
			{
				_spriteAlphaMotion.TryCancel();
				_spriteAlphaMotion = LMotion.Create(0f, 1f, 2f)
					.WithEase(Ease.OutQuad)
					.WithScheduler(LiveMotion.Scheduler())
					.WithOnComplete(UpdateAutoLabel)
					.Bind(UpdateSpriteAlpha);
				return;
			}

			UpdateSpriteAlpha(1f);
			UpdateAutoLabel();
		}

		private bool IsClip => (_baseController?.BootData as FreeLiveBootData)?.Practice?.Kind == PracticePlanKind.Clip;

		private void FadeOut(float duration)
		{
			if (_accuracyBar != null) _accuracyBar.gameObject.SetActive(false);
			ReleasePausedEffects();
			_hitFxSkin?.ResetPlayback();
			if (autoLabel != null)
			{
				autoLabel.SetActive(false);
			}
			if (fade == null)
			{
				return;
			}

			fade.enabled = true;
			_fadeMotion.TryCancel();
			_fadeMotion = LMotion.Create(0f, 1f, Mathf.Max(0f, duration))
				.WithEase(Ease.OutQuad)
				.WithScheduler(LiveMotion.Scheduler())
				.Bind(SetFadeAlpha);
		}

		// The score, combo and life views repaint their digits at full opacity when they are set up, cleared or
		// change value. While the HUD is still fading in, put them back under the fade so they do not flash.
		private void ReapplySpriteFade()
		{
			if (_spriteAlpha < 1f)
			{
				UpdateSpriteAlpha(_spriteAlpha);
			}
		}

		private void UpdateSpriteAlpha(float alpha)
		{
			_spriteAlpha = alpha;
			_companion?.SetAlpha(alpha);
			if (_spriteRendererAlphaDict.Count == 0)
			{
				return;
			}

			foreach (KeyValuePair<SpriteRenderer, float> pair in _spriteRendererAlphaDict)
			{
				SpriteRenderer renderer = pair.Key;
				if (renderer == null)
				{
					continue;
				}

				Color color = renderer.color;
				color.a = pair.Value * alpha;
				renderer.color = color;
			}
		}

		private void CacheSpriteRendererAlpha()
		{
			_spriteRendererAlphaDict.Clear();
			if (liveRoot == null)
			{
				return;
			}

			SpriteRenderer[] renderers = liveRoot.GetComponentsInChildren<SpriteRenderer>(true);
			for (int i = 0; i < renderers.Length; i++)
			{
				SpriteRenderer renderer = renderers[i];
				if (renderer != null && !_spriteRendererAlphaDict.ContainsKey(renderer))
				{
					_spriteRendererAlphaDict.Add(renderer, renderer.color.a);
				}
			}
		}

		private void UpdateAutoLabel()
		{
			if (autoLabel != null)
			{
				bool useFakePerfect = _baseController?.Settings?.UsesAutoFakePerfectMode ?? false;
				autoLabel.SetActive(_isAuto && !useFakePerfect);
			}
		}

		private void SetupCameras()
		{
			ResolveCameraReferences();
			if (frontViewCamera == null || effectCamera == null)
			{
				return;
			}

			var frontCameraData = GetOrAddCameraData(frontViewCamera);
			var effectCameraData = GetOrAddCameraData(effectCamera);
			if (frontCameraData == null || effectCameraData == null)
			{
				return;
			}

			frontCameraData.renderType = CameraRenderType.Base;
			frontCameraData.renderShadows = false;
			effectCameraData.renderType = CameraRenderType.Overlay;
			effectCameraData.renderShadows = false;

			// The prefab is built for the legacy multi-camera path. In URP,
			// leaving this camera as a standalone Base camera makes its transparent
			// blue clear color overwrite the screen, so it has to render as an overlay
			// stacked after FrontCamera.
			effectCamera.clearFlags = CameraClearFlags.Depth;
			if (!frontCameraData.cameraStack.Contains(effectCamera))
			{
				frontCameraData.cameraStack.Add(effectCamera);
			}

			frontViewCamera.GetSekaiAdditionalCameraData()?.Setup(0, 2);
			effectCamera.GetSekaiAdditionalCameraData()?.Setup(1, 2);
			if (_baseController != null)
			{
				_baseController.BaseCamera = frontViewCamera;
			}
		}

		private void SetupNotesView()
		{
			Transform parent = _stage != null ? _stage.Root : liveRoot != null ? liveRoot : transform;
			_notesViewManager = new NotesViewManager();
			_notesViewManager.Setup(parent);
		}

		// Prepare the same pools a live uses, away from the page cameras. The staged view stays inactive.
		internal async Awaitable PrepareDemoEffectsAsync(LiveDemoController demo, FreeLiveBootData boot, System.Threading.CancellationToken token)
		{
			var tapRoot = new GameObject("DemoTapEffects");
			tapRoot.transform.SetParent(demo.transform, false);
			_tapEffect = tapRoot.AddComponent<TapEffectView>();
			var holdRoot = new GameObject("LongTapEffectView");
			holdRoot.transform.SetParent(tapRoot.transform, false);
			_longTapEffectView = holdRoot.AddComponent<LongTapEffectView>();
			string bundle = LiveConfig.GetEffectBundleName(Mathf.Clamp(boot.LiveSettingData.NoteEffect, 0, 1));
			// Otherwise the first pool step reads the first prefabs and their textures in its frame.
			await LiveHitEffectSkin.PreloadPrefabsAsync(bundle, TapEffectView.PrefabNames.Concat(LongTapEffectView.PrefabNames),
				boot.HitFxSkin, token);
			token.ThrowIfCancellationRequested();
			await Prepare(_tapEffect.BuildEffects(demo, boot.HitFxSkin, bundle));
			await Prepare(_longTapEffectView.BuildEffects(boot.HitFxSkin, boot.IsAuto, bundle));
			_demoEffectsPrepared = true;
			// The demo never shows the music-info page. Switched off before the staged view first becomes
			// active, its texts are never laid out and Setup leaves it alone: both would hold a frame.
			MusicInfoView info = ResolveMusicInfo();
			if (info != null)
			{
				info.gameObject.SetActive(false);
				_musicInfoOff = true;
			}

			async Awaitable Prepare(IEnumerable<object> steps)
			{
				double deadline = Time.realtimeSinceStartupAsDouble + 0.002;
				using IEnumerator<object> walk = steps.GetEnumerator();
				while (true)
				{
					bool more;
					using (FrameSpans.Measure("demo.effects")) more = walk.MoveNext();
					if (!more) break;
					if (Time.realtimeSinceStartupAsDouble < deadline) continue;
					await Awaitable.NextFrameAsync(token);
					deadline = Time.realtimeSinceStartupAsDouble + 0.002;
				}
				token.ThrowIfCancellationRequested();
			}
		}


		private void SetupTapEffect()
		{
			Transform parent = effectRoot != null ? effectRoot : transform;
			if (_tapEffect == null)
			{
				_tapEffect = parent.GetComponent<TapEffectView>();
				if (_tapEffect == null)
				{
					_tapEffect = parent.gameObject.AddComponent<TapEffectView>();
				}
			}
			if (_demoEffectsPrepared) _tapEffect.transform.SetParent(parent, false);
			else using (FrameSpans.Measure("tap.setup")) _tapEffect.Setup(_baseController, _hitFxSkin);

			if (_longTapEffectView == null)
			{
				GameObject longTapObject = new GameObject("LongTapEffectView", typeof(LongTapEffectView));
				longTapObject.transform.SetParent(parent, false);
				_longTapEffectView = longTapObject.GetComponent<LongTapEffectView>();
			}
			if (!_demoEffectsPrepared) using (FrameSpans.Measure("longTap.setup")) _longTapEffectView.Setup(_hitFxSkin, _isAuto);
			_demoEffectsPrepared = false;

			parent.position = transform.position;
			if (effectCamera != null)
			{
				using (FrameSpans.Measure("tap.projection")) RefreshTapEffectProjection();
				effectCamera.enabled = false;
			}
		}

		private MusicInfoView ResolveMusicInfo()
		{
			if (_resolvedMusicInfo != null)
			{
				return _resolvedMusicInfo;
			}

			_resolvedMusicInfo = musicInfo as MusicInfoView;
			if (_resolvedMusicInfo == null)
			{
				_resolvedMusicInfo = GetComponentInChildren<MusicInfoView>(true);
			}
			return _resolvedMusicInfo;
		}

		private void ResolveChildViews()
		{
			laneView ??= GetComponentInChildren<LaneView>(true);
			_resolvedMusicInfo = musicInfo != null ? musicInfo : GetComponentInChildren<MusicInfoView>(true);
			musicInfo = _resolvedMusicInfo;
			judgmentView ??= GetComponentInChildren<JudgmentView>(true);
			judgmentDescriptionView ??= GetComponentInChildren<JudgmentDescriptionView>(true);
			comboView ??= GetComponentInChildren<ComboView>(true);
			scoreView ??= GetComponentInChildren<ScoreView>(true);
			lifeView ??= GetComponentInChildren<LifeView>(true);
			liveResultView ??= GetComponentInChildren<LiveResultView>(true);
			cutinManager ??= GetComponentInChildren<CutinManager>(true);
			countdownView ??= GetComponentInChildren<CountdownView>(true);
			screenEffectView ??= GetComponentInChildren<ScreenEffectView>(true);
			consecutiveAutoLiveView ??= GetComponentInChildren<ConsecutiveAutoLiveView>(true);
			noteShowRateView ??= GetComponentInChildren<NoteShowRateView>(true);
		}

		private void ResolveCameraReferences()
		{
			if (frontViewCamera == null)
			{
				var frontCameraTransform = transform.Find("FrontCamera");
				frontViewCamera = frontCameraTransform != null ? frontCameraTransform.GetComponent<Camera>() : null;
			}

			if (effectCamera == null)
			{
				var effectCameraTransform = transform.Find("EffectCameraRoot/Camera");
				effectCamera = effectCameraTransform != null ? effectCameraTransform.GetComponent<Camera>() : null;
			}

			if (effectRoot == null)
			{
				effectRoot = transform.Find("EffectCameraRoot");
			}

			if (cameraSizeUpdater == null)
			{
				cameraSizeUpdater = GetComponent<CameraSizeUpdater>();
			}

			if (effectCamera != null && _effectCameraBaseFieldOfView < 0f)
			{
				_effectCameraBaseFieldOfView = effectCamera.fieldOfView;
			}
		}

		private void RefreshTapEffectProjection()
		{
			if (effectCamera == null)
			{
				return;
			}

			// OpenSekai: the effect camera is disabled after setup, so keep its
			// projection in sync when desktop/mobile resolution changes at runtime.
			if (Screen.height > 0)
			{
				effectCamera.aspect = (float)Screen.width / Screen.height;
			}
			if (_effectCameraBaseFieldOfView > 0f)
			{
				effectCamera.fieldOfView = SekaiCameraAspect.CalculateVerticalFov(_effectCameraBaseFieldOfView);
			}
			effectCamera.ResetProjectionMatrix();
			if (_longTapEffectView != null && frontViewCamera != null)
			{
				Vector3 judgmentPoint = (liveRoot != null ? liveRoot : transform).TransformPoint(LiveConfig.JudgmentPositions[0]);
				_longTapEffectView.AlignBeamToLine(frontViewCamera, effectCamera, judgmentPoint);
			}
			Shader.SetGlobalMatrix(_tapEffectViewMatrixId, effectCamera.worldToCameraMatrix);
			// The effects are laid out on the stage's base place (the beam above, the Next SEKAI effects' fit); the
			// effect shader moves them where the stage is after everything else (LiveStageRoot.Apply).
			Shader.SetGlobalMatrix(_tapEffectProjectionMatrixId, GL.GetGPUProjectionMatrix(effectCamera.projectionMatrix, false));
		}

		private static UniversalAdditionalCameraData GetOrAddCameraData(Camera camera)
		{
			if (camera == null)
			{
				return null;
			}

			var cameraData = camera.GetComponent<UniversalAdditionalCameraData>();
			if (cameraData == null)
			{
				cameraData = camera.gameObject.AddComponent<UniversalAdditionalCameraData>();
			}

			return cameraData;
		}

		private void OnPause()
		{
			countdownView?.StopCountdown();
			_baseController?.Pause();
		}

		private void OnConsecutiveAutoLivePause()
		{
			if (_baseController is SoloLiveController soloLiveController && soloLiveController.IsPlayableState)
			{
				soloLiveController.PauseLive();
			}
		}

		private void OnConsecutiveAutoLiveResume()
		{
			if (_baseController is SoloLiveController soloLiveController)
			{
				soloLiveController.ResumeNoCountDown();
			}
			else
			{
				_baseController?.Resume();
			}
		}

		private void OnConsecutiveAutoLiveFinish()
		{
			consecutiveAutoLiveView?.Hide();
			if (_baseController is SoloLiveController soloLiveController)
			{
				soloLiveController.ShowConsecutiveAutoLiveRetireDialog();
			}
			else
			{
				_baseController?.CallPreExit();
			}
		}

		// One delegate for the whole live: a method group passed per judgment allocates each time (R-B-g1).
		private Func<bool> _hapticCheck;
		private Func<bool> HapticCheck => _hapticCheck ??= CheckPlayedHaptic;

		private bool CheckPlayedHaptic()
		{
			if (_isPlayedHaptic)
			{
				return true;
			}

			_isPlayedHaptic = true;
			return false;
		}

		private void CancelMotions()
		{
			_musicStartMotion.TryCancel();
			_backgroundMotion.TryCancel();
			_spriteAlphaMotion.TryCancel();
			_fadeMotion.TryCancel();
			_resolvedMusicInfo?.CancelAnimation();
		}

		private void OnDisable() => CancelMotions();

		private void OnDestroy()
		{
			if (_backgroundView != null) _backgroundView.MovieModeChanged -= ApplyBackgroundBrightness;
			if (_stage != null) LiveStageRoot.Clear();
			if (_backgroundMaterial != null)
			{
				Destroy(_backgroundMaterial);
				_backgroundMaterial = null;
			}
		}
	}
}

