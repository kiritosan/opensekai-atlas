using System;
using System.Collections.Generic;
using System.Globalization;
using CP;
using CriWare;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.UI;
using Sekai;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;
using UnityEngine.Scripting;
using SonolusLevel = OpenSekai.NextSekai.SonolusLevel;

namespace OpenSekai.NextSekai.Live
{
    /// <summary>
    /// The dynamic-stage live: runs one level through the upstream play mode on the music clock, feeds it the
    /// player's touches (or autoplay's), draws what it draws and hands the score back to the library.
    /// </summary>
    /// <remarks>
    /// The clock is the chart's own time (level second zero is the audio file's bgmOffset). With the original live's
    /// views it waits at the start while the song's info page is up; then it runs free for a run-in before the music
    /// and after it, and follows the audio clock while the music plays. A pause (the views' pause button, the back
    /// key, or the system taking the screen) stops the clock, the music and the hold loops and opens the original
    /// live's pause card: resuming counts down three seconds first, a retry starts the level over in the same
    /// scene, and quitting counts as retired. The engine draws on the visual clock and receives the lead over
    /// the judge clock in its input offset. When the library sends the original live's views along (<see cref="NextSekaiBootData.Views"/>),
    /// the stage is drawn among them, over the live's background and under its score, and a completed run plays
    /// the live's result effect before it returns; every run leaves as the live does, fading to black. The engine's
    /// sound effects are the live's hit sounds (<see cref="NextSekaiSoundOutput"/>); autoplay has the engine schedule
    /// them at the notes' times. Per frame the controller allocates nothing.
    /// </remarks>
    public sealed partial class NextSekaiLiveController : SceneEntryPoint
    {
        private const double LAST_NOTE_TIMEOUT_SECONDS = 10.0;
        private const double MAX_FREE_STEP_SECONDS = 0.1;
        private const double RESUME_COUNTDOWN_SECONDS = 3.0;

        // Matches the original live's HideArea opacity (FrontUIView.prefab) and NoteShowRateView (stage cover + line).
        private const double STAGE_COVER_ALPHA = 0.6;
        private const double STAGE_COVER_MODE_STAGE_AND_LINE = 1.0;
        private const double STAGE_COVER_SPEED_COMPENSATION_OFF = 0.0;

        // The original live's way out: the views fade to black over this long before the scene goes (and with it
        // the resource pack's skins, which the library releases as it is asked for).
        private const double FINISH_FADE_SECONDS = 2.0;

        // The fade runs on the frame clock; the scene goes a little after it is surely black.
        private const double FINISH_FADE_SLACK_SECONDS = 0.1;

        // How long the info page may hold the start at most, as in the original live (LiveStart's wait).
        private const double INTRO_WAIT_SECONDS = 6.0;
        private const double INTRO_WAIT_SLACK_SECONDS = 1.0;

        private enum Phase
        {
            Loading,

            /// <summary>The song's info page is up; the clock waits at the start.</summary>
            Intro,
            Active,
            Paused,

            /// <summary>The resume countdown; the clock still waits.</summary>
            CountDown,

            /// <summary>All notes are judged; waiting for the result effect (outro skip may bring it forward).</summary>
            Outro,
            Finished,
        }

        private enum ClockPhase
        {
            RunIn,
            Playing,
            Ended,
        }

        private NextSekaiBootData _boot;
        private SonolusEngine _engine;
        private SonolusLevel _baseLevel;
        private SonolusLevel _activeLevel;
        private Dictionary<string, double> _options;
        private double _aspect;
        private Camera _camera;
        private NextSekaiViewHost _views;
        private NextSekaiQuadRenderer _renderer;
        private NextSekaiSoundOutput _soundOutput;
        private SonolusSoundEffects _sounds;
        private SonolusPlayRuntime _runtime;
        private SonolusJudgmentTally _tally;
        private SonolusAutoplay _autoplay;
        private NextSekaiTouchInput _input;
        private TimingCompensation _compensation;
        private Phase _phase = Phase.Loading;
        private ClockPhase _clockPhase = ClockPhase.RunIn;
        private bool _hasMusic;
        private ILivePauseMenu _pauseMenu;

        // Playback rate, judgment timeScale, and scroll multiplier.
        private double _playbackRate = 1.0;
        private double _timeScale = 1.0;
        private double _scrollMultiplier = 1.0;
        private PracticeRateHistory _rateHistory;

        // Dan & special-mode state.
        private DanLiveSong _danSong;
        private bool _retiredByPlayer;
        private bool _restartDan;
        private string _retrySource = "pause";
        private bool _exitDanImmediate;
        private bool _exitAfterFade;

        // When the pause countdown or the intro info page ends (real time).
        private double _countdownEnd;
        private double _introEnd;
        private double _lastWallTime;

        // Seconds on the audio file's timeline (chart time + bgmOffset), as the original live keeps it.
        private double _timeline;
        private double _stageDrawEngine;
        private bool _viewPlaybackPending;
        private LiveTimelineSpan _timelineSpan;

        /// <summary>The views' boot, kept after the views take it over: the history record reads the run's facts from it.</summary>
        private FreeLiveBootData _historyBoot;
        private string _playId = string.Empty;
        private long _musicStartMs;
        private long _preparedMusicStartMs;
        private double _logicTime = double.NegativeInfinity;
        private double _lastNoteTime;
        private bool _justSeeked;

        // Intro/outro skip button state and pending result effect timing (audio timeline seconds).
        private bool _skipShown;
        private bool _introSkipShown;
        private bool _practiceOutroSkip;
        private double _resultEffectAtSeconds;
        private double? _outroSkipAtSeconds;

        // A run's result, held while the views play the result effect and then fade out (real time).
        private PlayResult _heldResult;
        private double _fadeAt;
        private double _returnAt;
        private bool _fading;
        private bool _gcDisabled;
        private bool _lockedOrientation;

        private bool UsesSourceClock => _boot?.Practice != null || _danSong is { Rate: not 1f };

        private double CurrentLogicDelaySeconds =>
            UsesSourceClock ? (_compensation.AudioLatencyMs + _compensation.JudgeOffsetMs) * _playbackRate / 1000.0
                : _compensation.LogicDelaySeconds;

        private double ViewOffsetFromTimelineSeconds => UsesSourceClock
            ? (_compensation.VisualLatencyMs - _compensation.AudioLatencyMs) * _playbackRate / 1000.0
            : _compensation.VisualLatencyMs / 1000.0;

        private double ViewLeadSeconds => CurrentLogicDelaySeconds + ViewOffsetFromTimelineSeconds;

        /// <summary>
        /// The views' clock on the audio file: the timeline moved by the visual latency, the same move the stage gets
        /// (its draw time is this less bgmOffset), as the original live's views run on its view clock.
        /// </summary>
        internal double ViewTimelineSeconds => _timeline + ViewOffsetFromTimelineSeconds;

        protected override void Start()
        {
            // Take the hand-over first: a base start that throws must not leave it waiting in the slot.
            _boot = NextSekaiBoot.Take();
            if (_boot != null) CaptureBoot?.Invoke(_boot);
            base.Start();
            if (_boot?.Level == null)
            {
                ReleaseViews();
                ReturnToLibrary(null);
                return;
            }

            FramerateUtility.ApplyFrameRateLimit(_boot.FrameRateLimit);
            var localSettings = ApplicationLocalSettings.LoadFromStorage();
            _lockedOrientation = localSettings.LockOrientationDuringLive;
            LiveOrientationLock.Lock(_lockedOrientation);
            var liveVolume = localSettings.LiveVolume ?? localSettings.SetupLiveVolume();
            SoundManager.Instance.SetupVolume(1f, liveVolume.Bgm, liveVolume.Se, liveVolume.Voice);
            var quality = _boot.Views?.MVQualityType == Sekai.MVQualityType.High
                ? ScreenConfig.ResolutionQuality.High : ScreenConfig.ResolutionQuality.Low;
            ScreenConfig.ApplyLiveResolution(_boot.RenderResolution, quality);
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            _camera = CreateCamera();
            _compensation = new TimingCompensation(_boot.AudioLatencyMs, _boot.VisualLatencyMs,
                _boot.IsAuto ? 0f : _boot.JudgeOffsetMs);
            _danSong = _boot.DanSong;
            _danSong?.BindRetire(OnDanRetire);
            BeginAsync();
        }

        private async void BeginAsync()
        {
            SonolusEngine engine;
            try
            {
                engine = await NextSekaiEngineCache.LoadAsync();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                ReleaseViews();
                AbortWithLoadError(L.T("Next SEKAI 引擎加载失败。"));
                return;
            }

            if (this == null)
            {
                ReleaseViews();
                return;
            }

            try
            {
                Begin(engine);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                string message = exception is System.IO.InvalidDataException or InvalidOperationException
                    ? exception.Message
                    : L.T("Next SEKAI 引擎无法加载这张谱面。");
                AbortWithLoadError(message);
            }
        }

        private void AbortWithLoadError(string message)
        {
            if (_danSong != null)
            {
                _danSong.BindRetire(null);
                _danSong.Finish(PlayResultKind.LoadError, default, 0L);
                _phase = Phase.Finished;
                _danSong.Exit(false);
                return;
            }

            ReturnToLibrary(PlayResult.FromLoadError(_boot.Title, _boot.IsAuto, _boot.PackageDirectory, message));
        }

        private void Begin(SonolusEngine engine)
        {
            _engine = engine;
            double stageCover = Math.Clamp(1.0 - _boot.NoteShowRate, 0.0, 1.0);
            _options = new Dictionary<string, double>
            {
                ["#NOTE_SPEED"] = Math.Clamp(_boot.NoteSpeed, 1.0, 12.0),
                ["#MIRROR"] = _boot.IsMirror ? 1 : 0,
                // Autoplay hits every note on time, so the engine schedules its sounds at the notes' times instead
                // of playing them on the frame that judges them.
                ["#EFFECT_AUTO"] = _boot.IsAuto ? 1 : 0,
                // Matches the original live's NoteShowRateView: covers the top of the lane with an appearance line
                // without changing note speed or shrinking dynamic-stage hitboxes.
                ["#STAGE_COVER_VERTICAL"] = stageCover,
                ["Stage Cover Mode"] = STAGE_COVER_MODE_STAGE_AND_LINE,
                ["#STAGE_COVER_ALPHA"] = STAGE_COVER_ALPHA,
                ["Stage Cover Note Speed Compensation"] = STAGE_COVER_SPEED_COMPENSATION_OFF,
            };
            _aspect = (double)Screen.width / Math.Max(1, Screen.height);
            _baseLevel = _boot.Level.PlayableBy(engine);
            _activeLevel = _baseLevel;
            // The views come first: they make the resource pack's sounds the live's, which the sounds look for. They take
            // the pack's note art and hit effects too, which the stage draws with while they last (a failed start
            // released them), and the settings' hit effect set. The pack's lane gives the stage's own slots, if any.
            LiveNoteSkin packNotes = _boot.Views?.NoteSkin;
            LiveSpriteSkin packLane = _boot.Views?.LaneSkin;
            LiveHitEffectSkin packEffects = _boot.Views?.HitFxSkin;
            int effectSet = _boot.Views?.LiveSettingData?.NoteEffect ?? 0;
            CreateViews();
            if (_views == null)
            {
                packNotes = null;
                packLane = null;
                packEffects = null;
            }
            SoundManager.Instance.LoadSoundBundle(LiveConfig.LIVE_COMMON_SOUND_BUNDLE, true);
            SoundManager.Instance.LoadSoundBundle(LiveConfig.BUILTIN_HIT_SOUND_BUNDLE, true);
            _soundOutput = new NextSekaiSoundOutput(engine.EffectClipNames, _boot.IsAuto);
            _sounds = new SonolusSoundEffects(_soundOutput.Available, _soundOutput);
            NextSekaiHitEffects hitEffects = _views?.CreateHitEffects(engine, _aspect, _boot.IsMirror);
            _renderer = new NextSekaiQuadRenderer(engine, transform, _boot.NoteSkinIndex, _boot.LongNoteOpacity, _sounds,
                packNotes: packNotes, packEffects: packEffects, effectSet: effectSet, hitEffects: hitEffects,
                defaultStage: !_baseLevel.HasStages, packLane: packLane);
            if (_views != null)
            {
                _views.Attach(_renderer.Object);
                // The views' FrontCamera clears and draws the whole live; disable the scene camera to avoid an empty URP pass.
                _camera.enabled = false;
                _views.PauseRequested += Pause;
            }

            CreateRateBadge();
            _input = _boot.IsAuto ? null : new NextSekaiTouchInput(_aspect);
            StartRun();
        }

        private void CreateRateBadge()
        {
            if (_boot.Practice is { Kind: not PracticePlanKind.Pick })
                LiveRateBadges.Create(transform, () => _playbackRate, _boot.Practice.JudgmentFollows);
            else if (_danSong is { Rate: not 1f })
                LiveRateBadges.Create(transform, () => _playbackRate, false);
        }

        /// <summary>Runs the level from the start: at the beginning, and again for each retry.</summary>
        private void StartRun()
        {
            EnableGc();
            UnhookTally();
            _playId = Guid.NewGuid().ToString("N");
            _lastWallTime = Time.realtimeSinceStartupAsDouble;
            _retiredByPlayer = false;
            _restartDan = false;
            _exitDanImmediate = false;
            _exitAfterFade = false;

            double initialRate = _danSong is { Rate: not 1f } ? _danSong.Rate : 1.0;
            double initialTimeScale = _danSong is { Rate: not 1f } ? _danSong.Rate : 1.0;
            _playbackRate = initialRate;
            _rateHistory = UsesSourceClock ? new PracticeRateHistory(initialRate) : null;
            BuildRuntime(initialTimeScale, 1.0, captureSnapshot: _boot.Practice != null);

            var bounds = SonolusTimelineBounds.Compute(_runtime);
            _lastNoteTime = bounds.HasNotes ? bounds.LastNote * _timeScale : 0.0;
            BuildTimelineSpan(bounds);
            AlignPracticeRange();
            BindTally(CreateTally(double.PositiveInfinity));

            _logicTime = double.NegativeInfinity;
            _justSeeked = false;
            _skipShown = false;
            _introSkipShown = false;
            _practiceOutroSkip = false;
            _outroSkipAtSeconds = null;
            _resultEffectAtSeconds = 0.0;

            _timeline = _timelineSpan.StartSeconds;
            _clockPhase = ClockPhase.RunIn;
            double musicStart = Math.Max(0.0, _timeline);
            _preparedMusicStartMs = (long)Math.Round(musicStart * 1000.0);
            _hasMusic = !string.IsNullOrEmpty(_boot.MusicCueName);
            if (_hasMusic)
            {
                SoundManager.Instance.PrepareIngameBGM(_boot.MusicCueName, (float)musicStart);
                if (UsesSourceClock && _playbackRate != 1.0)
                    SoundManager.Instance.SetIngameBgmPitch((float)_playbackRate);
                _musicStartMs = UsesSourceClock ? _preparedMusicStartMs : _compensation.TimelineAtPlayback(_preparedMusicStartMs);
                _hasMusic = SoundManager.Instance.GetIngameStatus() != CriAtomExPlayback.Status.Error;
            }

            RecordRetryStart();

            if (_views == null)
            {
                // No info page to fade the library's loading screen into: it goes now, over the stage.
                LiveEntryCurtain.Release();
                _phase = Phase.Active;
                if (_boot.Practice != null) StartPractice();
                DisableGcForPlay(collectFirst: true);
                return;
            }

            _viewPlaybackPending = false;
            _views.BeginIntro(ViewTimelineSeconds, _tally.Score);
            _introEnd = Time.realtimeSinceStartupAsDouble + Math.Max(INTRO_WAIT_SECONDS, _views.IntroDurationSeconds) +
                INTRO_WAIT_SLACK_SECONDS;
            _phase = Phase.Intro;
            DisableGcForPlay(collectFirst: true);
        }

        private void BuildRuntime(double timeScale, double scrollMultiplier, bool captureSnapshot)
        {
            _timeScale = timeScale;
            _scrollMultiplier = scrollMultiplier;
            _activeLevel = _baseLevel.TransformScroll(_engine, _boot.ConstantScroll, scrollMultiplier);
            _sounds.Reset();
            double engineRate = _playbackRate / _timeScale;
            _soundOutput.EngineRate = engineRate;
            _sounds.EngineRate = engineRate;
            _runtime = new SonolusPlayRuntime(_engine, _activeLevel, _renderer, _aspect, _options, timeScale,
                inputOffsetSeconds: ViewLeadSeconds / timeScale);
            _runtime.Prepare();
            if (captureSnapshot) _runtime.CapturePreparedSnapshot();
            _autoplay = _boot.IsAuto ? new SonolusAutoplay(_runtime) : null;
        }

        private SonolusJudgmentTally CreateTally(double endExclusiveEngineTime)
        {
            var options = new SonolusTallyOptions
            {
                InitialLife = _danSong?.StartingLife ?? _baseLevel.InitialLife,
                UseCustomDamage = _danSong != null,
                DamagePerfect = _danSong?.Damage.Perfect ?? 0,
                DamageGreat = _danSong?.Damage.Great ?? 0,
                DamageGood = _danSong?.Damage.Good ?? 0,
                DamageMiss = _danSong?.Damage.Miss ?? 0,
                StopOnLifeZero = _danSong?.FailOnZero ?? false,
                DeathMode = _boot.Death && _boot.Practice == null,
                PerfectMode = _boot.Perfect && !_boot.IsAuto && _boot.Practice == null,
                IsPractice = _boot.Practice != null,
                // As ScoreLogic.Setup: an autoplay Perfect keeps the combo only in the fake-Perfect autoplay mode, and
                // the rank follows the chart's own gauge. The views' boot carries both; without it, the stored settings.
                AutoKeepsCombo = (_historyBoot?.LiveSettingData ?? OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Load())
                    ?.UsesAutoFakePerfectMode ?? false,
                Gauge = OpenSekai.Shared.Scoring.ScoreGauge.Create(_historyBoot?.MusicData?.Score),
            };
            return new SonolusJudgmentTally(_runtime, _boot.IsAuto, options, endExclusiveEngineTime);
        }

        private void BindTally(SonolusJudgmentTally tally)
        {
            UnhookTally();
            _tally = tally;
            if (_tally == null) return;
            if (_views != null) _tally.Judged += OnJudged;
            _tally.LifeChanged += OnLifeChanged;
        }

        private void UnhookTally()
        {
            if (_tally == null) return;
            if (_views != null) _tally.Judged -= OnJudged;
            _tally.LifeChanged -= OnLifeChanged;
        }

        private void OnLifeChanged(int life)
        {
            _danSong?.LifeChanged?.Invoke(life);
            if (_views != null && _tally != null) _views.UpdateLife(_tally.Score);
        }

        private void RecordRetryStart()
        {
            if (_historyBoot != null && _boot.Practice == null && !_boot.IsAuto && _danSong == null &&
                _historyBoot.IsCustomMusicScore && _historyBoot.MusicData?.IsTestPlay != true &&
                !string.IsNullOrEmpty(_historyBoot.RetrySourceId))
            {
                _historyBoot.RecordRetryStart?.Invoke(_playId, _historyBoot.CustomMusicScoreKey,
                    _historyBoot.RetrySourceId, _historyBoot.RetrySource);
            }
        }

        private void BuildTimelineSpan(SonolusTimelineBounds bounds)
        {
            float firstAudio = bounds.HasNotes ? (float)(bounds.FirstActivity * _timeScale + _boot.BgmOffset) : float.NaN;
            float lastAudio = bounds.HasNotes ? (float)(bounds.LastNote * _timeScale + _boot.BgmOffset) : float.NaN;
            float lastJudgement = bounds.HasNotes ? lastAudio + Math.Max(0f, (float)CurrentLogicDelaySeconds) : float.NaN;

            float playbackStart = 0f;
            float playbackEnd = MusicLengthMs() / 1000f;
            float musicStart = playbackStart;
            float musicEnd = playbackEnd;
            if (!string.IsNullOrEmpty(_boot.MusicCueName)
                && SoundManager.Instance.TryGetIngameAudibleRange(_boot.MusicCueName, out float audibleStart, out float audibleEnd))
            {
                musicStart = Math.Max(musicStart, audibleStart);
                musicEnd = audibleEnd;
            }

            float leadIn = LiveConfig.NoteDisplayOffsetTimeFor((float)Math.Clamp(_boot.NoteSpeed, 1.0, 12.0));
            _timelineSpan = new LiveTimelineSpan(musicStart, musicEnd, firstAudio, lastJudgement, leadIn, playbackStart, playbackEnd);
        }

        /// <summary>
        /// Sets the original live's views up around the stage. Without them, or when they cannot be set up, the
        /// stage is drawn alone by the scene's camera, as before.
        /// </summary>
        private void CreateViews()
        {
            FreeLiveBootData views = _boot.Views;
            _boot.Views = null;
            _historyBoot = views;
            if (views == null) return;
            try
            {
                _views = NextSekaiViewHost.Create(transform, views);
            }
            catch (Exception exception)
            {
                // The host released the views' skins as it went.
                Debug.LogException(exception);
            }
        }

        /// <summary>Releases the views' skins when the views were never made.</summary>
        private void ReleaseViews()
        {
            _boot?.Views?.ReleaseMaterialAudio();
            if (_boot != null) _boot.Views = null;
        }

        private void OnJudged(int judgment, int points) => _views.Judge(judgment, points, _tally.Score);

        /// <summary>The time the engine ran its last frame at (chart seconds minus the judge offset).</summary>
        public double EngineTime => _logicTime;

        /// <summary>The live's current score, combo and life counters.</summary>
        internal LiveScore CurrentScore => _tally?.Score ?? default;

        /// <summary>The audio-file timeline position (seconds).</summary>
        internal double TimelineSeconds => _timeline;

        /// <summary>The chart time the stage drew its last frame at (the engine's draw time back in chart seconds).</summary>
        internal double StageDrawChartSeconds => _stageDrawEngine * _timeScale;

        /// <summary>The audio-file time the views were last drawn at; NaN without views.</summary>
        internal double ViewsDrawnAtSeconds => _views?.DrawnTimelineSeconds ?? double.NaN;

        /// <summary>The level's bgmOffset: the audio-file time of chart second zero.</summary>
        internal double BgmOffsetSeconds => _boot?.BgmOffset ?? 0.0;

        /// <summary>The live's timeline bounds and skip windows, computed like the native engine.</summary>
        internal LiveTimelineSpan TimelineSpan => _timelineSpan;

        /// <summary>Whether an intro or outro skip button is currently shown.</summary>
        internal bool IsSkipShown => _skipShown;

        /// <summary>Whether all notes are judged and the live is waiting for the result effect.</summary>
        internal bool IsInOutro => _phase == Phase.Outro;

        /// <summary>Whether the result effect or finish fade has started.</summary>
        internal bool IsFinished => _phase == Phase.Finished;

        /// <summary>Particle effects on the stage now.</summary>
        internal int ParticleCount => _renderer?.ParticleCount ?? 0;

        /// <summary>Hits the live's own effects played for the engine.</summary>
        internal int HitCount => _renderer?.HitCount ?? 0;

        /// <summary>Holds whose effect is on now.</summary>
        internal int HeldCount => _renderer?.HeldCount ?? 0;

        /// <summary>The resource pack's note and stage slots drawn over the stage's atlas.</summary>
        internal int PackSlotCount => _renderer?.PackSlotCount ?? 0;

        /// <summary>The resource pack's hit effect atlases the particles draw with besides the built-in one.</summary>
        internal int PackEffectAtlasCount => _renderer?.PackEffectAtlasCount ?? 0;

        /// <summary>The camera the stage is drawn with, in Sonolus screen units.</summary>
        public Camera StageCamera => _views != null ? _views.BaseCamera : _camera;

        private void Update()
        {
            if (_phase == Phase.Finished && (_heldResult != null || _exitAfterFade || _exitDanImmediate))
            {
                if (_exitDanImmediate)
                {
                    _exitDanImmediate = false;
                    SoundManager.Instance.StopIngame();
                    LeaveAfterFinish(null);
                    return;
                }

                double now = Time.realtimeSinceStartupAsDouble;
                if (!_fading && now >= _fadeAt)
                {
                    FadeOut();
                    _returnAt = now + FINISH_FADE_SECONDS + FINISH_FADE_SLACK_SECONDS;
                }

                if (now < _returnAt) return;
                PlayResult result = _heldResult;
                _heldResult = null;
                _exitAfterFade = false;
                SoundManager.Instance.StopIngame();
                LeaveAfterFinish(result);
                return;
            }

            if (_phase == Phase.Loading || _phase == Phase.Finished) return;
            if (NativeInput.BackPressedThisFrame && !DialogBase.OwnsHardwareBack) OnBackKey();
            switch (_phase)
            {
                case Phase.Paused:
                    return;

                case Phase.CountDown:
                    if (Time.realtimeSinceStartupAsDouble < _countdownEnd) return;
                    ResumeRun();
                    break;

                case Phase.Intro:
                    // The stage's first frame goes up under the page, which fades out over it.
                    if (double.IsNegativeInfinity(_logicTime)) Step();
                    if (_phase == Phase.Intro && (_views.IsIntroFinished || Time.realtimeSinceStartupAsDouble >= _introEnd))
                    {
                        _phase = Phase.Active;
                        _views.StartRhythmGame();
                        if (_boot.Practice != null)
                        {
                            StartPractice();
                            if (_boot.Practice.RecordResult && _timelineSpan.HasIntroSkip)
                                ShowSkip(SkipPracticeIntro, _timelineSpan.IntroSkipTargetSeconds, isIntro: true);
                        }
                        else if (_timelineSpan.HasIntroSkip)
                        {
                            ShowSkip(SkipIntro, _timelineSpan.IntroSkipTargetSeconds, isIntro: true);
                        }
                    }

                    return;
            }

            if (_practice != null)
            {
                if (_practice.Completed && _boot.Practice.RecordResult && _phase == Phase.Active)
                {
                    QuitPractice();
                    return;
                }

                if (_practice.Completed && _boot.Practice.Kind == PracticePlanKind.Clip && _phase == Phase.Active)
                {
                    Retry();
                    return;
                }

                if (!_practice.IsPlaying && _phase != Phase.Outro)
                {
                    HideSkip();
                    _practice.Tick(Time.unscaledDeltaTime);
                    return;
                }
            }

            AdvanceClock();
            if (_practice != null && _practice.AtSegmentEnd && _phase == Phase.Active)
            {
                FinishPracticeFrame();
                _practice.Tick(Time.unscaledDeltaTime);
                return;
            }

            StartViewPlaybackWhenDue();
            using (FrameSpans.Measure("ns:viewsDraw")) _views?.Draw(ViewTimelineSeconds);
            Step();
            if (_phase == Phase.Active)
            {
                if (_practice != null) UpdatePracticeSkip();
                if (_introSkipShown && !_practiceOutroSkip && _timeline >= _timelineSpan.IntroSkipTargetSeconds) HideSkip();
            }
            else if (_phase == Phase.Outro)
            {
                if (_outroSkipAtSeconds is double skipAt && _timeline >= skipAt)
                {
                    _outroSkipAtSeconds = null;
                    ShowSkip(SkipOutro, _resultEffectAtSeconds, isIntro: false);
                }

                if (_timeline >= _resultEffectAtSeconds) Finish(PlayResultKind.Completed);
            }
        }

        /// <summary>Runs the engine for the frame at the clock's time, and enters outro once all notes finish.</summary>
        private void Step()
        {
            double logicChart = _timeline - _boot.BgmOffset - CurrentLogicDelaySeconds;
            StepFrame(logicChart, Time.realtimeSinceStartupAsDouble, preview: false, force: false, cutoffWall: false);
        }

        private void StepFrame(double logicChart, double wallClock, bool preview, bool force, bool cutoffWall,
            double? drawChart = null)
        {
            double logicEngine = logicChart / _timeScale;
            double viewEngine = (drawChart ?? logicChart + ViewLeadSeconds) / _timeScale;
            if (!force && !preview && logicEngine <= _logicTime) return;
            _stageDrawEngine = viewEngine;
            double deltaEngine = preview || double.IsNegativeInfinity(_logicTime) || _justSeeked
                ? 0.0
                : Math.Max(0.0, logicEngine - _logicTime);
            double deltaWall = preview || _lastWallTime <= 0.0 || _justSeeked
                ? 0.0
                : Math.Clamp(wallClock - _lastWallTime, 0.0, MAX_FREE_STEP_SECONDS);
            _justSeeked = false;
            _logicTime = logicEngine;
            _lastWallTime = wallClock;

            try
            {
                ReadOnlySpan<SonolusTouch> touches;
                if (preview)
                {
                    touches = ReadOnlySpan<SonolusTouch>.Empty;
                    _sounds.Pause();
                }
                else
                {
                    touches = _autoplay != null
                        ? _autoplay.Touches(logicEngine, deltaEngine)
                        : _input.Read(logicEngine, wallClock, deltaWall, UsesSourceClock ? _rateHistory : null, _timeScale, cutoffWall);
                }

                _renderer.BeginFrame(_runtime, viewEngine);
                _soundOutput.BeginFrame(logicEngine);
                _sounds.BeginFrame(logicEngine);
                using (FrameSpans.Measure("ns:runtimeStep")) _runtime.Step(viewEngine, deltaEngine, touches);
                if (!preview) _sounds.Update(logicEngine);
                using (FrameSpans.Measure("ns:renderEnd")) _renderer.EndFrame(viewEngine);
                if (!preview) _tally.Update();
            }
            catch (Exception exception)
            {
                // A frame the interpreter cannot run would otherwise throw every frame and freeze the stage.
                Debug.LogException(exception);
                HideSkip();
                _sounds.StopAll();
                _renderer.ClearParticles();
                _pauseMenu?.Hide();
                SoundManager.Instance.StopIngame();
                if (_danSong != null)
                {
                    _danSong.BindRetire(null);
                    _danSong.Finish(PlayResultKind.Retired, _tally?.Score ?? default, (long)Math.Round(Math.Max(0.0, _timeline) * 1000.0));
                    _phase = Phase.Finished;
                    _danSong.Exit(false);
                }
                else
                {
                    ReturnToLibrary(PlayResult.FromLoadError(_boot.Title, _boot.IsAuto, _boot.PackageDirectory,
                        L.T("Next SEKAI 引擎在 {0} 秒处出错，已停止游玩。", logicChart.ToString("0.0", CultureInfo.InvariantCulture))));
                }

                return;
            }

            if (preview || _practice != null || _phase != Phase.Active) return;

            // The engine never despawned some notes and the wait ran out: they count as Misses, so the counts add up
            // to the note count and the score is not short without a Miss to show for it (P3-2). Before the mode
            // checks, so a Miss here fails a death run or restarts a Perfect one like any other.
            bool stuck = _timelineSpan.HasNotes && logicChart >= _lastNoteTime + LAST_NOTE_TIMEOUT_SECONDS;
            if (stuck && _tally.Remaining > 0)
            {
                // Close raises Judged for every note it settles; a listener that throws must not take Update down
                // with it. The run is ending either way (stuck sends it to the outro below).
                try
                {
                    _tally.Close();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }

            if (_tally.PerfectBroken)
            {
                // 完美 mode: must check before `done`, otherwise a non-Perfect last note would complete the song.
                _retrySource = "perfect";
                Retry();
                _retrySource = "pause";
                return;
            }

            if (_tally.ComboBroken || (_danSong is { FailOnZero: true } && _tally.LifeZero))
            {
                SoundManager.Instance.StopIngame();
                Finish(PlayResultKind.Failed, earlyFailure: true);
                return;
            }

            bool done = _timelineSpan.HasNotes ? _tally.Remaining == 0 : _timeline >= _timelineSpan.EndSeconds;
            if (done && _danSong is { IsLastSong: true } && _tally.LifeZero)
            {
                SoundManager.Instance.StopIngame();
                Finish(PlayResultKind.Failed, earlyFailure: true);
                return;
            }


            if (stuck && _danSong != null)
            {
                Finish(PlayResultKind.Retired);
                return;
            }

            if (done || stuck) EnterOutro();
        }

        private void EnterOutro()
        {
            if (_phase != Phase.Active) return;
            _phase = Phase.Outro;
            HideSkip();
            _pauseMenu?.Hide();
            _resultEffectAtSeconds = _timelineSpan.ResultEffectSeconds;
            _outroSkipAtSeconds = _timelineSpan.HasOutroSkip ? _timelineSpan.OutroSkipAvailableSeconds : (double?)null;
        }

        private void ShowSkip(Action onPress, double untilSeconds, bool isIntro)
        {
            if (_views == null || untilSeconds - _timeline < LiveTimelineSpan.MIN_SKIP_VISIBLE_SECONDS) return;
            _skipShown = true;
            _introSkipShown = isIntro;
            _views.ShowSkip(onPress);
        }

        private void HideSkip()
        {
            if (!_skipShown) return;
            _skipShown = false;
            _introSkipShown = false;
            _practiceOutroSkip = false;
            _views?.HideSkip();
        }

        /// <summary>Jumps the clock and music to the run-in before the first note, matching the native engine.</summary>
        internal void SkipIntro()
        {
            HideSkip();
            double target = _timelineSpan.IntroSkipTargetSeconds;
            if (_phase != Phase.Active || _timeline >= target) return;
            SeekTimeline(target);
        }

        /// <summary>Cuts the rest of the music and starts the result effect immediately, matching the native engine.</summary>
        internal void SkipOutro()
        {
            HideSkip();
            if (_phase != Phase.Outro) return;
            SoundManager.Instance.StopIngame();
            Finish(PlayResultKind.Completed);
        }

        private void SeekTimeline(double targetSeconds)
        {
            _timeline = targetSeconds;
            _justSeeked = true;
            _input?.Reset();
            _renderer?.ClearParticles();
            double targetLogic = _timeline - _boot.BgmOffset - CurrentLogicDelaySeconds;
            _sounds?.SkipScheduledBefore(targetLogic / _timeScale);

            if (_clockPhase == ClockPhase.RunIn)
            {
                if (_hasMusic && _timeline * 1000.0 >= _musicStartMs)
                {
                    StartMusicPlayback();
                }
                else if (!_hasMusic && _timeline >= 0.0)
                {
                    _clockPhase = ClockPhase.Ended;
                }
            }
            else if (_clockPhase == ClockPhase.Playing && _hasMusic)
            {
                long playbackMs = UsesSourceClock
                    ? (long)Math.Round(_timeline * 1000.0)
                    : Math.Max(0L, _compensation.PlaybackAt((long)Math.Round(_timeline * 1000.0)));
                SoundManager.Instance.SeekIngame(playbackMs);
            }

            _views?.MusicSeek(ViewTimelineSeconds);
        }

        private void StartMusicPlayback()
        {
            _clockPhase = ClockPhase.Playing;
            long playbackMs = UsesSourceClock
                ? (long)Math.Round(_timeline * 1000.0)
                : Math.Max(0L, _compensation.PlaybackAt((long)Math.Round(_timeline * 1000.0)));
            if (playbackMs != _preparedMusicStartMs)
            {
                SoundManager.Instance.SeekIngame(playbackMs);
            }

            SoundManager.Instance.ResumePreparedPlaybackIngame();
            _viewPlaybackPending = true;
            StartViewPlaybackWhenDue();
        }

        /// <summary>
        /// The views' movie starts when their clock reaches the music's start, as in the original live
        /// (BaseLiveController.OnViewPlaybackStarted): at once with the music when the picture leads it, later when
        /// it trails.
        /// </summary>
        private void StartViewPlaybackWhenDue()
        {
            // Against the position the music was prepared at in the file, as the original compares its view clock with
            // _preparedMusicStartMs: _musicStartMs is the timeline time the audio latency moved it to.
            if (!_viewPlaybackPending || ViewTimelineSeconds * 1000.0 < _preparedMusicStartMs) return;
            _viewPlaybackPending = false;
            _views?.MusicPlaybackStarted(ViewTimelineSeconds);
        }

        private void AdvanceClock()
        {
            if (_practice != null)
            {
                UpdatePracticeClock();
                return;
            }

            AdvanceClockCore();
        }

        private void AdvanceClockCore()
        {
            if (CaptureClock)
            {
                AdvanceCapturedClock();
                return;
            }

            switch (_clockPhase)
            {
                case ClockPhase.RunIn:
                    AdvanceFree();
                    if (_hasMusic && _timeline * 1000.0 >= _musicStartMs)
                    {
                        StartMusicPlayback();
                    }
                    else if (!_hasMusic && _timeline >= 0.0)
                    {
                        _clockPhase = ClockPhase.Ended;
                    }

                    return;

                case ClockPhase.Playing:
                    if (SoundManager.Instance.GetIngameStatus() == CriAtomExPlayback.Status.Playing)
                    {
                        long playback = SoundManager.Instance.GetAudioSyncedUnityTimer();
                        double timeline = (UsesSourceClock ? playback : _compensation.TimelineAtPlayback(playback)) / 1000.0;
                        if (playback > 0 && timeline > _timeline) _timeline = timeline;
                        return;
                    }

                    _clockPhase = ClockPhase.Ended;
                    AdvanceFree();
                    return;

                default:
                    AdvanceFree();
                    return;
            }
        }

        private void AdvanceFree() => _timeline += Math.Min(Time.unscaledDeltaTime, MAX_FREE_STEP_SECONDS) * _playbackRate;

        // ---------------------------------------------------------------- screenshot capture
        // The editor's screenshot driver (OpenSekai.Editor) owns the clock, as it owns the original live's through
        // BaseLiveController.CaptureTimeMs: it moves CaptureTimelineSeconds before each frame and the music never
        // plays, so a frame depends on the times asked for and not on the audio device or the wall clock.

        /// <summary>Set by the screenshot driver for its runs; the live then keeps the clock where the driver puts it.</summary>
        internal static bool CaptureClock { get; set; }

        /// <summary>Lets the screenshot driver set the views' options on the boot this live takes, before it starts.</summary>
        internal static Action<NextSekaiBootData> CaptureBoot { get; set; }

        /// <summary>The audio-file timeline the next frame runs at, for the screenshot driver.</summary>
        internal double CaptureTimelineSeconds { get => _timeline; set => _timeline = value; }

        /// <summary>Whether the run has left the info page and its clock moves.</summary>
        internal bool CaptureStarted => _phase is Phase.Active or Phase.Outro or Phase.Finished;

        /// <summary>Whether every note is done.</summary>
        internal bool CaptureFinished => _phase is Phase.Outro or Phase.Finished;

        /// <summary>Leaves the live as the pause card's quit does, for the screenshot driver between shots.</summary>
        internal void CaptureQuit() => Quit();

        /// <summary>
        /// The clock's phases without the music: the views' movie still starts where the music would, so the
        /// frames match the ones a played run draws at the same timeline.
        /// </summary>
        private void AdvanceCapturedClock()
        {
            if (_clockPhase != ClockPhase.RunIn) return;
            if (_hasMusic && _timeline * 1000.0 >= _musicStartMs)
            {
                _clockPhase = ClockPhase.Playing;
                _viewPlaybackPending = true;
                StartViewPlaybackWhenDue();
            }
            else if (!_hasMusic && _timeline >= 0.0)
            {
                _clockPhase = ClockPhase.Ended;
            }
        }

        /// <summary>Whether the run is paused or counting down back to play.</summary>
        internal bool IsPaused => _phase == Phase.Paused || _phase == Phase.CountDown;

        /// <summary>Whether the song's info page holds the start.</summary>
        internal bool IsInIntro => _phase == Phase.Intro;

        // The back key, as in the original live: it pauses, and resumes from the pause card. The info page waits.
        private void OnBackKey()
        {
            if (_danSong?.AllowPause == false) return;
            if (_practice != null)
            {
                OnPracticeBackKey();
                return;
            }

            if (_phase == Phase.Paused) ResumeFromPause();
            else Pause();
        }

        /// <summary>
        /// Pauses the run and opens the pause card. Only while it plays (from the run-in to the end) or counts down
        /// back to it; otherwise nothing happens.
        /// </summary>
        internal void Pause()
        {
            if (_danSong?.AllowPause == false) return;
            if (_practice != null)
            {
                PausePractice();
                return;
            }

            if (_phase != Phase.Active && _phase != Phase.CountDown) return;
            _phase = Phase.Paused;
            EnableGc();
            // Before the music the prepared playback waits on its own; resuming it would start it early.
            if (_clockPhase == ClockPhase.Playing) SoundManager.Instance.Pause();
            _sounds.Pause();
            _views?.PauseViews();
            _pauseMenu ??= LivePauseMenus.Create(transform);
            LivePauseInfo info = _views != null ? _views.PauseInfo() : new LivePauseInfo { Title = _boot.Title, IsAuto = _boot.IsAuto };
            _pauseMenu.Show(info, ResumeFromPause, Retry, Quit);
        }

        /// <summary>Closes the pause card and counts down back to play.</summary>
        internal void ResumeFromPause()
        {
            if (_practice != null)
            {
                ResumePractice();
                return;
            }

            if (_phase != Phase.Paused) return;
            _pauseMenu?.Hide();
            _phase = Phase.CountDown;
            _countdownEnd = Time.realtimeSinceStartupAsDouble + RESUME_COUNTDOWN_SECONDS;
            _views?.CountDown();
        }

        private void ResumeRun()
        {
            DisableGcForPlay(collectFirst: false);
            _phase = Phase.Active;
            _lastWallTime = Time.realtimeSinceStartupAsDouble;
            if (_clockPhase == ClockPhase.Playing) SoundManager.Instance.Resume();
            _sounds.Resume();
            _views?.ResumeViews(ViewTimelineSeconds);
        }

        /// <summary>Starts the level over, from the pause card.</summary>
        internal void Retry()
        {
            if (_phase == Phase.Loading || _phase == Phase.Outro || _phase == Phase.Finished) return;
            if (_danSong != null)
            {
                _restartDan = true;
                Quit();
                return;
            }

            EndPracticeTake();
            HideSkip();
            _outroSkipAtSeconds = null;
            _pauseMenu?.Hide();
            _sounds.Reset();
            _renderer.ClearParticles();
            SoundManager.Instance.StopIngame();
            if (_boot.Practice == null)
            {
                RecordHistory(PlayResultKind.Retired, _tally?.Score ?? default);
                if (_historyBoot != null)
                {
                    _historyBoot.RetrySourceId = _playId;
                    _historyBoot.RetrySource = _retrySource;
                }
            }

            _views?.RetryViews();
            StartRun();
        }

        private void Quit()
        {
            _pauseMenu?.Hide();
            _retiredByPlayer = true;
            Finish(PlayResultKind.Retired);
        }

        private void OnDanRetire()
        {
            _retiredByPlayer = true;
            Finish(PlayResultKind.Retired);
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) PauseForSystem();
        }

        // The notification shade or a call overlay takes the focus without pausing the app; the live stops for them
        // too, as the original does. Not in the editor, where clicking another window would pause every test play.
        private void OnApplicationFocus(bool focused)
        {
            if (!focused && !Application.isEditor) PauseForSystem();
        }

        private void PauseForSystem()
        {
            if (_danSong?.AllowPause == false) FailForSystem();
            else Pause();
        }

        private void FailForSystem()
        {
            if (_practice != null || _phase != Phase.Active && _phase != Phase.CountDown) return;
            _tally?.DrainLife();
            if (_views != null && _tally != null) _views.UpdateLife(_tally.Score);
            SoundManager.Instance.StopIngame();
            Finish(PlayResultKind.Failed, earlyFailure: true);
        }

        private void Finish(PlayResultKind kind, bool earlyFailure = false)
        {
            if (_phase == Phase.Finished) return;
            _phase = Phase.Finished;
            EnableGc();
            HideSkip();
            _outroSkipAtSeconds = null;
            _pauseMenu?.Hide();
            _sounds?.StopAll();
            // The stage stays as it was under the result effect; the hits' light goes out with the run.
            _renderer?.ClearParticles();
            LiveScore score = _tally?.Score ?? default;

            if (!earlyFailure && kind == PlayResultKind.Completed && _boot.Practice == null && score.life <= 0)
            {
                if (_danSong == null || _danSong.FailOnZero) kind = PlayResultKind.Failed;
            }

            if (_danSong != null)
            {
                _danSong.BindRetire(null);
                _danSong.Finish(kind, score, (long)Math.Round(Math.Max(0.0, _timeline) * 1000.0));
                if (_retiredByPlayer)
                {
                    _exitDanImmediate = true;
                    return;
                }

                if (_views == null)
                {
                    SoundManager.Instance.StopIngame();
                    _danSong.Exit(_restartDan);
                    return;
                }

                float danHold = _views.PlayResultEffect(score, kind, earlyFailure, isDan: true, retired: false);
                _heldResult = null;
                _exitAfterFade = true;
                _fading = false;
                _fadeAt = Time.realtimeSinceStartupAsDouble + danHold;
                _returnAt = _fadeAt + FINISH_FADE_SECONDS + FINISH_FADE_SLACK_SECONDS;
                if (danHold <= 0f) FadeOut();
                return;
            }

            if (_boot.Practice is { RecordResult: false })
            {
                if (_views != null && _boot.Practice.Kind == PracticePlanKind.Clip)
                {
                    _heldResult = null;
                    _exitAfterFade = true;
                    _fading = false;
                    _fadeAt = Time.realtimeSinceStartupAsDouble;
                    _returnAt = _fadeAt + FINISH_FADE_SECONDS + FINISH_FADE_SLACK_SECONDS;
                    FadeOut();
                    return;
                }

                SoundManager.Instance.StopIngame();
                ReturnToLibrary(null);
                return;
            }

            RankingSettlement settlement = RecordHistory(kind, score);
            var result = new PlayResult(kind, _boot.IsAuto, _boot.PackageDirectory, _boot.Title, _boot.PlayLevel, score,
                settlement: settlement, difficulty: _boot.Difficulty)
                .WithModes(_boot.Practice != null, _boot.ConstantScroll, _boot.Death, _boot.Perfect)
                .WithRate(double.IsInfinity(_rateLow) ? 1d : _rateLow, double.IsInfinity(_rateHigh) ? 1d : _rateHigh,
                    _boot.Practice?.JudgmentFollows ?? false)
                .AsNextSekaiEngine();
            if (_views == null)
            {
                SoundManager.Instance.StopIngame();
                ReturnToLibrary(result);
                return;
            }

            // As in the original live: a completed run plays the result effect with the music on under it, then the
            // views fade to black (a retired run fades at once) and the scene goes behind the black.
            float hold = _views.PlayResultEffect(score, kind, earlyFailure, isDan: false, retired: kind == PlayResultKind.Retired);
            _heldResult = result;
            _fading = false;
            _fadeAt = Time.realtimeSinceStartupAsDouble + hold;
            _returnAt = _fadeAt + FINISH_FADE_SECONDS + FINISH_FADE_SLACK_SECONDS;
            if (hold <= 0f) FadeOut();
        }

        private void LeaveAfterFinish(PlayResult result)
        {
            if (_danSong != null)
            {
                _danSong.BindRetire(null);
                _danSong.Exit(_restartDan);
                return;
            }

            ReturnToLibrary(result);
        }

        /// <summary>
        /// Writes the run down through the library's recorder, like the original live. A failure leaves the result
        /// without a settlement, which the result page shows as not recorded, instead of losing the way back.
        /// </summary>
        private RankingSettlement RecordHistory(PlayResultKind kind, LiveScore score)
        {
            IPlayHistoryRecorder recorder = PlayHistoryRecorder.Current;
            if (recorder == null || _historyBoot == null) return null;
            try
            {
                return recorder.Finish(_historyBoot, score, kind, (long)Math.Round(Math.Max(0.0, _timeline) * 1000.0),
                    MusicLengthMs(), _playId, _boot.ChartHash, PlaySessionContext.RULES_VERSION);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                return null;
            }
        }

        /// <summary>The length of the registered BGM, 0 when the level plays without music.</summary>
        private long MusicLengthMs()
        {
            if (string.IsNullOrEmpty(_boot.MusicCueName)) return 0L;
            foreach (CriAtomEx.CueInfo cue in SoundManager.Instance.GetCueInfos(_boot.MusicCueName))
            {
                if ((string.IsNullOrEmpty(cue.name) || cue.name == _boot.MusicCueName) && cue.length > 0) return cue.length;
            }

            return 0L;
        }

        private void FadeOut()
        {
            _fading = true;
            _views.FadeOut((float)FINISH_FADE_SECONDS);
        }

        private void ReturnToLibrary(PlayResult result)
        {
            _phase = Phase.Finished;
            if (result != null) PlayResultHandoff.Publish(result);
            var scene = _boot?.ReturnScene ?? SceneManager.Scene.Library;
            if (scene != SceneManager.Scene.None) SceneManager.Instance.RequestScene(scene);
        }

        protected override void ExitScene()
        {
            base.ExitScene();
            EnableGc();
            ReleaseOrientation();
            _danSong?.BindRetire(null);
            if (_phase != Phase.Finished || _heldResult != null || _exitAfterFade) SoundManager.Instance.StopIngame();
            Screen.sleepTimeout = SleepTimeout.SystemSetting;
            ScreenConfig.ResetResolution();
            _heldResult = null;
        }

        private void OnDestroy()
        {
            EnableGc();
            ReleaseOrientation();
            _danSong?.BindRetire(null);
            _sounds?.StopAll();
            ReleaseViews();
            UnhookTally();
            if (_views != null) _views.PauseRequested -= Pause;
            _renderer?.Dispose();
            _input?.Dispose();
        }

        private void ReleaseOrientation()
        {
            if (!_lockedOrientation) return;
            _lockedOrientation = false;
            LiveOrientationLock.Release();
        }

        private void DisableGcForPlay(bool collectFirst)
        {
            if (_gcDisabled) return;
            if (collectFirst)
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
                GC.WaitForPendingFinalizers();
            }

#if !UNITY_EDITOR
            GarbageCollector.GCMode = GarbageCollector.Mode.Disabled;
#endif
            _gcDisabled = true;
        }

        private void EnableGc()
        {
            if (!_gcDisabled) return;
#if !UNITY_EDITOR
            GarbageCollector.GCMode = GarbageCollector.Mode.Enabled;
#endif
            _gcDisabled = false;
        }

        private Camera CreateCamera()
        {
            var camera = gameObject.GetComponent<Camera>();
            if (camera == null) camera = new GameObject("NextSekaiCamera").AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 1f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.nearClipPlane = -10f;
            camera.farClipPlane = 10f;
            camera.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            transform.position = Vector3.zero;
            return camera;
        }
    }
}
