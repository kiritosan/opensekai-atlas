using System;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.UI;
using Sekai;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.NextSekai.Live
{
    /// <summary>
    /// The original live's own views around the dynamic stage: the song's info page, the background (the chart's
    /// movie, the shop stage or the cover), the score, combo, life and judgement text, the pause button and the
    /// resume countdown, and the result effect, each with the resource pack's skins. The engine draws the stage
    /// itself, so the views' lane and their note-show-rate line are left out. The views run on the controller's
    /// clock and show the tally's score; they judge nothing, and the pause button only asks the controller.
    /// </summary>
    /// <remarks>
    /// The host takes over its boot, makes it the retained live boot (UserDataManager.FreeLiveBootData) and releases
    /// its skins when it goes. Per frame it allocates nothing.
    /// </remarks>
    internal sealed class NextSekaiViewHost : BaseLiveController
    {
        /// <summary>
        /// Where the stage sits among the front view's sprites: above its lane, under its score and life (from -92),
        /// with the particles one above it.
        /// </summary>
        private const int STAGE_SORTING_ORDER = -95;

        private LiveViewBase[] _views;
        private LiveFrontView _front;
        private JudgmentView _judgment;
        private JudgmentDescriptionView _description;
        private Transform _stageRoot;
        private MusicInfoView _musicInfo;
        private bool _auto;

        /// <summary>The views' pause button was pressed.</summary>
        public event Action PauseRequested;

        /// <summary>
        /// Builds the views under <paramref name="parent"/> and sets them up. On failure the host is gone and its
        /// boot released; the caller draws the stage alone.
        /// </summary>
        public static NextSekaiViewHost Create(Transform parent, FreeLiveBootData boot)
        {
            var root = new GameObject("LiveViews");
            root.transform.SetParent(parent, false);
            var host = root.AddComponent<NextSekaiViewHost>();
            try
            {
                host.Begin(boot);
            }
            catch
            {
                // Destroying it runs OnExit, which releases the boot's skins.
                Destroy(root);
                throw;
            }

            return host;
        }

        protected override void OnAwake()
        {
            // Begin does the work: the boot arrives right after AddComponent.
        }

        private void Begin(FreeLiveBootData boot)
        {
            BootData = boot ?? throw new ArgumentNullException(nameof(boot));
            // The retained boot, as for the original live: the sound manager plays the resource pack's sounds from
            // it, and going back to the library releases its skins (again; releasing twice is harmless).
            UserDataManager.Instance.FreeLiveBootData = boot;
            Settings = boot.LiveSettingData;
            _auto = boot.IsAuto;
            liveBundleBuildData = ResourceCatalog.LiveBundleConfig.Load();
            LiveConfig.LoadMasterConfig();
            LiveConfig.LoadOptionData();
            LiveConfig.CacheSpeedTime = 0f;
            ApplyBuiltinSets();
            // The controller keeps the clock and its compensation; the views draw on the time it gives them.
            timingCompensation = new TimingCompensation(0f, 0f, 0f);
            LiveConfig.HasVisualLatency = false;
            LiveConfig.ViewLeadSeconds = 0f;
            EnsureBackgroundTextureSizeForCurrentScreen();

            _views = LiveViewFactory.Create(boot, transform);
            LiveViewExt.Setup(_views, this);
            LiveViewExt.OnLoad(_views);
            _front = Array.Find(_views, view => view is LiveFrontView) as LiveFrontView;
            if (_front == null || BaseCamera == null) throw new InvalidOperationException("The live's front view could not be set up.");

            // FrontCamera draws the full live frame; clear to black directly so the fallback scene camera can be disabled.
            BaseCamera.clearFlags = CameraClearFlags.SolidColor;
            BaseCamera.backgroundColor = Color.black;

            _judgment = _front.GetComponentInChildren<JudgmentView>(true);
            _description = _front.GetComponentInChildren<JudgmentDescriptionView>(true);
            _musicInfo = _front.GetComponentInChildren<MusicInfoView>(true);
            Hide<LaneView>();
            Hide<NoteShowRateView>();

            _stageRoot = new GameObject("NextSekaiStage").transform;
            _stageRoot.SetParent(BaseCamera.transform, false);
            UpdateStageScale();
        }

        private void Hide<T>() where T : Component
        {
            T view = _front.GetComponentInChildren<T>(true);
            if (view != null) view.gameObject.SetActive(false);
        }

        /// <summary>
        /// Puts the stage renderer's object in front of the views' camera, scaled from Sonolus screen units (y from
        /// -1 to 1) to the camera's, between the views' lane and their score; its children (the particles) draw over
        /// it, as they do without the views (<see cref="NextSekaiQuadRenderer.PARTICLE_SORTING_ORDER"/>).
        /// </summary>
        public void Attach(GameObject stage)
        {
            stage.transform.SetParent(_stageRoot, false);
            foreach (Renderer part in stage.GetComponentsInChildren<Renderer>(true))
            {
                part.gameObject.layer = gameObject.layer;
                part.sortingOrder = part.gameObject == stage ? STAGE_SORTING_ORDER : STAGE_SORTING_ORDER + 1;
            }
        }

        /// <summary>
        /// The views' own hit effects, to play the engine's particle effects (<see cref="NextSekaiHitEffects"/>); null
        /// when the views have none.
        /// </summary>
        public NextSekaiHitEffects CreateHitEffects(SonolusEngine engine, double aspectRatio, bool mirror)
        {
            TapEffectView tap = _front.TapEffect;
            LongTapEffectView hold = _front.LongTapEffect;
            return tap != null && hold != null
                ? new NextSekaiHitEffects(engine, tap, hold, _front.EffectCamera, aspectRatio, mirror)
                : null;
        }

        /// <summary>
        /// The views' intro at <paramref name="timeline"/> (seconds on the audio file): the song's info page when the
        /// settings show it, with an empty score under it.
        /// </summary>
        public void BeginIntro(double timeline, LiveScore score)
        {
            state = LiveControllerState.None;
            LiveViewExt.MusicStart(_views, (float)timeline);
            LiveViewExt.SetupScore(_views, score);
            LiveViewExt.UpdateCombo(_views, score);
        }

        /// <summary>Whether the info page is done: it has faded out, or it was never shown.</summary>
        public bool IsIntroFinished => LiveViewExt.IsIntroFinished(_views);

        /// <summary>How long the info page stays up; 0 when it is not shown.</summary>
        public float IntroDurationSeconds => LiveViewExt.IntroDurationSeconds(_views);

        /// <summary>The info page is gone: the HUD fades in and the pause button takes touches.</summary>
        public void StartRhythmGame()
        {
            LiveViewExt.RhythmGameStart(_views);
            state = LiveControllerState.Playing;
        }

        /// <summary>The run is paused: the views' effects stop where they are.</summary>
        public void PauseViews()
        {
            state = LiveControllerState.Pause;
            LiveViewExt.Pause(_views);
        }

        /// <summary>The resume countdown, over the paused stage.</summary>
        public void CountDown()
        {
            state = LiveControllerState.ResumeCountDown;
            LiveViewExt.Countdown(_views);
        }

        /// <summary>The run goes on at <paramref name="timeline"/>.</summary>
        public void ResumeViews(double timeline)
        {
            state = LiveControllerState.Playing;
            LiveViewExt.Resume(_views, (float)timeline);
        }

        /// <summary>The run starts over: the views clear what the last one left, before <see cref="BeginIntro"/>.</summary>
        public void RetryViews()
        {
            state = LiveControllerState.None;
            LiveViewExt.Retry(_views);
        }

        /// <summary>What the pause card names: the song, its difficulty, and the jacket the info page loaded.</summary>
        public LivePauseInfo PauseInfo()
        {
            var boot = (FreeLiveBootData)BootData;
            LiveMusicData music = boot.MusicData;
            string title = music?.Music?.title;
            if (string.IsNullOrWhiteSpace(title)) title = boot.CustomMusicScoreTitle;
            var info = new LivePauseInfo
            {
                Title = title ?? string.Empty,
                Charter = boot.CustomMusicScoreAuthorName ?? string.Empty,
                Difficulty = music?.DifficultyString ?? string.Empty,
                Level = music?.PlayLevel ?? 0,
                IsAuto = boot.IsAuto,
            };
            if (_musicInfo != null)
            {
                info.Jacket = _musicInfo.JacketTexture;
                info.Accent = _musicInfo.Accent;
            }

            return info;
        }

        /// <summary>The music started: the chart's movie, if any, starts with it.</summary>
        public void MusicPlaybackStarted(double timeline) => LiveViewExt.MusicPlaybackStart(_views, (float)timeline);

        /// <summary>The clock jumped (an intro skip, a practice seek): the background movie follows it, on the view clock.</summary>
        public void MusicSeek(double timeline) => LiveViewExt.MusicSeek(_views, (float)timeline);

        /// <summary>Shows the skip button in place of the pause button until pressed or <see cref="HideSkip"/>.</summary>
        public void ShowSkip(Action onSkip) => LiveViewExt.ShowSkip(_views, onSkip);

        /// <summary>Hides the skip button and restores the pause button.</summary>
        public void HideSkip() => LiveViewExt.HideSkip(_views);

        /// <summary>A note was counted (<see cref="SonolusJudgmentTally.Judged"/>): the judgement text, score, combo and life.</summary>
        public void Judge(int judgment, int points, LiveScore score)
        {
            var info = (ToResult(judgment), NoteResultDescription.None);
            if (_judgment == null || _judgment.Excute(info)) _description?.Excute(info);
            _front.UpdateScore(ref score, points);
            LiveViewExt.UpdateCombo(_views, score);
            LiveViewExt.UpdateLife(_views, score);
        }

        public void UpdateLife(LiveScore score) => LiveViewExt.UpdateLife(_views, score);

        public void ResetHud(LiveScore score)
        {
            LiveViewExt.SetupScore(_views, score);
            LiveViewExt.UpdateCombo(_views, score);
        }

        public void ClearPracticeFrame() => _front?.ClearPracticeFrame();

        private NoteResult ToResult(int judgment)
        {
            switch (judgment)
            {
                case SonolusJudgmentTally.JUDGMENT_PERFECT: return _auto ? NoteResult.Auto : NoteResult.Perfect;
                case SonolusJudgmentTally.JUDGMENT_GREAT: return NoteResult.Great;
                case SonolusJudgmentTally.JUDGMENT_GOOD: return NoteResult.Good;
                default: return NoteResult.Miss;
            }
        }

        /// <summary>
        /// Draws the views at <paramref name="timeline"/>: seconds on the audio file, on the view clock (the visual
        /// latency already applied by the controller).
        /// </summary>
        public void Draw(double timeline)
        {
            DrawnTimelineSeconds = timeline;
            UpdateStageScale();
            LiveViewExt.OnUpdate(_views, (float)timeline);
        }

        /// <summary>The time the views were last drawn at (<see cref="Draw"/>).</summary>
        internal double DrawnTimelineSeconds { get; private set; } = double.NaN;

        /// <summary>The result effect for a completed run, as the original live chooses it; how long it plays.</summary>
        public float PlayResultEffect(LiveScore score) =>
            PlayResultEffect(score, PlayResultKind.Completed, false, false, false);

        /// <summary>The result effect for any ended run, matching <see cref="SoloLiveController"/>.</summary>
        public float PlayResultEffect(LiveScore score, PlayResultKind kind, bool earlyFailure, bool isDan, bool retired)
        {
            state = LiveControllerState.Finish;
            LiveResultAnimationType type;
            if (isDan) type = earlyFailure && !retired ? LiveResultAnimationType.Failure : LiveResultAnimationType.None;
            else if (retired) type = LiveResultAnimationType.None;
            else if (earlyFailure || kind == PlayResultKind.Failed) type = earlyFailure ? LiveResultAnimationType.Failure : LiveResultAnimationType.LifeZero;
            else type = ResultOf(score);

            if (type == LiveResultAnimationType.None) return 0f;
            LiveViewExt.Result(_views, (int)type);
            return RESULT_EFFECT_HOLD_SECONDS;
        }

        /// <summary>The views fade to black over <paramref name="seconds"/>, the way out of the live.</summary>
        public void FadeOut(float seconds)
        {
            state = LiveControllerState.Finish;
            LiveViewExt.Finish(_views, seconds);
        }

        internal static LiveResultAnimationType ResultOf(LiveScore score)
        {
            if (score.totalComboCount == 0) return LiveResultAnimationType.None;
            if (score.autoCount == score.totalComboCount) return LiveResultAnimationType.Clear;
            if (score.perfectCount == score.totalComboCount) return LiveResultAnimationType.AllPerfect;
            if (score.maxCombo == score.totalComboCount) return LiveResultAnimationType.FullCombo;
            return score.life > 0 ? LiveResultAnimationType.Clear : LiveResultAnimationType.LifeZero;
        }

        /// <summary>
        /// Scales the stage from Sonolus screen units to the camera's, then moves and scales it on screen as the
        /// settings ask (<see cref="LiveStageFrame"/>, published by the front view; the touches are mapped back by
        /// <see cref="NextSekaiTouchInput"/>). Sonolus units are device coordinates with x times the aspect ratio, so
        /// the frame's shift is in the camera's half extents.
        /// </summary>
        private void UpdateStageScale()
        {
            float size = BaseCamera != null ? BaseCamera.orthographicSize : 1f;
            float aspect = BaseCamera != null ? BaseCamera.aspect : 1f;
            LiveStageFrame frame = LiveStageFrame.Current;
            Vector2 shift = frame.NdcShift;
            var position = new Vector3(shift.x * size * aspect, shift.y * size, 0f);
            float stageScale = size * frame.Scale;
            if (_stageRoot.localPosition != position) _stageRoot.localPosition = position;
            Vector3 scale = _stageRoot.localScale;
            if (scale.x != stageScale || scale.y != stageScale) _stageRoot.localScale = new Vector3(stageScale, stageScale, 1f);
        }

        // The pause button: the controller pauses the run, or leaves it be when it cannot pause now.
        protected override void OnPause() => RaisePauseRequested();

        private void RaisePauseRequested() => PauseRequested?.Invoke();

        // The controller has its own back key.
        protected override void OnBackKey()
        {
        }

        // Not base.OnExit: the rest of it belongs to the controller here (NextSekaiLiveController.ExitScene and
        // OnDestroy), which locked the orientation, turned GC off and decides when the music stops; its own
        // sound effects it stops itself, and the pack's sounds stop with ReleaseMaterialAudio below. The host
        // also goes at once when Begin fails while the controller sets up, where the base's orientation, GC and
        // resolution resets would undo the controller's. What the host shares with the original live, the live
        // configuration's view clock flags, it puts back.
        protected override void OnExit()
        {
            state = LiveControllerState.None;
            if (_views != null) LiveViewExt.OnUnload(_views);
            LiveConfig.HasVisualLatency = false;
            LiveConfig.ViewLeadSeconds = 0f;
            (BootData as FreeLiveBootData)?.ReleaseMaterialAudio();
            if (BackgroundTexture != null)
            {
                BackgroundTexture.Release();
                Destroy(BackgroundTexture);
                BackgroundTexture = null;
            }
        }
    }
}
