using System.Collections;
using OpenSekai.Shared.Live.Simulation;
using Sekai.Live;
using UnityEngine;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.UI;
using CriWare;
using Sekai;
using OpenSekai.Shared.Diagnostics;

namespace Sekai.Core.Live
{
	public partial class SoloLiveController : BaseLiveController
	{
		private Coroutine _finishCoroutine;
		private Coroutine _resumeCoroutine;
		// A no-pause 段位 the system took the screen from: held without a dialog, resumed on return.
		private string _playId;
		private RankingSettlement _settlement;
		private bool _retiredByPlayer;
		private bool _restartDan;
		/// <summary>What the next retry is recorded as: the pause menu's, or 完美 mode's own restart.</summary>
		private string _retrySource = "pause";
		private DanLiveSong DanSong => (BootData as FreeLiveBootData)?.DanSong;
		private ILivePauseMenu _pauseOverlay;
		private MusicInfoView _musicInfoView;
		private LiveViewBase[] _liveViews;
		private LiveLogic _liveLogic;

		private LiveContext _context;

		protected override void OnAwake()
		{
			base.OnAwake();
			// The context arrives from the scene entry point right after AddComponent, so the boot body
			// runs from Initialize. Awake only prepares the base state.
			if (_context != null)
			{
				BeginLive();
			}
		}

		/// <summary>
		/// Takes the context the entry point assembled and starts the live. Called once, immediately
		/// after AddComponent, so the timing matches the old OnAwake body exactly.
		/// </summary>
		public void Initialize(LiveContext context)
		{
			if (context == null)
			{
				throw new System.ArgumentNullException(nameof(context));
			}
			if (_context != null)
			{
				throw new System.InvalidOperationException("The live has already been initialized.");
			}

			_context = context;
			_playId = string.IsNullOrEmpty(context.SessionId) ? System.Guid.NewGuid().ToString("N") : context.SessionId;
			BootData = context.BootData;
			if (BootData != null)
			{
				BeginLive();
			}
			else
			{
				Debug.LogWarning("FreeLiveBootData is null. Test play cannot start.");
			}
		}

		/// <summary>The song's title as the round's trace file records it.</summary>
		private string TraceSongTitle()
		{
			string title = BootData?.MusicData?.Music?.title;
			return string.IsNullOrWhiteSpace(title) ? (BootData as FreeLiveBootData)?.CustomMusicScoreTitle : title;
		}

		private void BeginLive()
		{
			LiveTrace.BeginRound(TraceSongTitle());
			currentMusicTimeMs = System.Math.Max(0L, BootData.MusicData?.StartMusicTimeMs ?? 0L);
			using (FrameSpans.Measure("live.setup")) Setup();
			using (FrameSpans.Measure("live.sound")) LoadSound();
			using (FrameSpans.Measure("live.views")) _liveViews = LiveViewFactory.Create(BootData, transform);
			using (FrameSpans.Measure("live.viewSetup")) LiveViewExt.Setup(_liveViews, this);
			CreateRateBadge();
			using (FrameSpans.Measure("live.logic")) RetryProcess();
			using (FrameSpans.Measure("live.timeline")) BuildTimelineSpan(BootData.MusicData?.MusicScore);
			AlignPracticeRange();
			using (FrameSpans.Measure("live.outUi")) liveOutUIController?.Initialize(BootData.LivePlayMode, BaseCamera);
			using (FrameSpans.Measure("live.load")) LiveViewExt.OnLoad(_liveViews);
			StartCoroutine(LiveStart(6f));
			DanSong?.BindRetire(OnRetireByMySelf);
			RecordRetryStart();
		}

		/// <summary>
		/// The system holds the screen: the notification shade, a call overlay, the other side of a split screen. Never
		/// in the Editor, where clicking another window would hold every test play.
		/// </summary>
		private static bool LacksFocus => !Application.isEditor && !Application.isFocused;

		/// <summary>
		/// A live loaded while the system held the screen waits with its music prepared, behind the library's loading
		/// screen, until the player is back: the info page and the song start in front of them.
		/// </summary>
		protected override IEnumerator MusicReady()
		{
			// Stepped through by hand, not as a nested coroutine, so a live that has the focus starts on the same
			// frame as before.
			IEnumerator ready = base.MusicReady();
			while (ready.MoveNext()) yield return ready.Current;
			while (LacksFocus) yield return null;
		}

		protected override void OnMusicStart()
		{
			LiveTransitioner.SafeFinish(null, null);
			base.OnMusicStart();
			LiveViewExt.MusicStart(_liveViews, CurrentViewTimeSeconds);
		}

		protected override bool IsIntroFinished() => LiveViewExt.IsIntroFinished(_liveViews);

		protected override float IntroDurationSeconds() => LiveViewExt.IntroDurationSeconds(_liveViews);

		protected override void OnMusicPlaybackStarted(float musicTime)
		{
			if (LatencyCapture.Active)
				LatencyCapture.Record("bgm_start", song: musicTime, value: SoundManager.Instance.GetCurrentIngamePlaybackId());
		}

		protected override void OnViewPlaybackStarted(float viewTime)
		{
			LiveViewExt.MusicPlaybackStart(_liveViews, viewTime);
		}

		protected override void OnRhythmGameStart()
		{
			LiveViewExt.RhythmGameStart(_liveViews);
			base.OnRhythmGameStart();
			_liveLogic?.RefreshInput();
			BeginLatencyCapture();
			_forcedFinish = false;
			BeginGhost();
			if (PracticePlan != null)
			{
				StartPractice();
				// Played through without its panel, a full-song practice runs as an ordinary live: the
				// same intro skip here and the same outro skip near the end (UpdatePracticeSkip).
				if (PracticePlan.RecordResult && timelineSpan.HasIntroSkip)
					ShowSkip(SkipPracticeIntro, IntroSkipTargetMs);
			}
			else if (timelineSpan.HasIntroSkip)
			{
				ShowSkip(SkipIntro, IntroSkipTargetMs);
			}

			// The focus went during the info page, where there is nothing to pause yet (OnApplicationFocus): the song
			// stops on its first frame, as it would have a moment later.
			if (LacksFocus) PauseForSystem();
		}

		/// <summary>How long past the end of the timeline a live may stay open before it is ended by force.</summary>
		private const long STALLED_FINISH_GRACE_MS = 3000L;
		private const float FINISH_FADE_SECONDS = 2f;

		private long IntroSkipTargetMs => (long)System.Math.Floor(timelineSpan.IntroSkipTargetSeconds * 1000d);

		private bool _skipShown;
		private bool _forcedFinish;
		private long? _outroSkipAtMs;

		// The finish sequence waiting to run, kept so the outro skip can start it early.
		private bool _resultEffectPending;
		private long? _resultEffectAtMs;
		private float _pendingResultWait;
		private float _pendingFinishWait;

		/// <summary>The skip button takes the pause button's place until it is pressed or hidden.</summary>
		private void ShowSkip(System.Action onPress, long untilMs)
		{
			if (untilMs - currentMusicTimeMs < LiveTimelineSpan.MIN_SKIP_VISIBLE_SECONDS * 1000L)
			{
				return;
			}
			_skipShown = true;
			LiveViewExt.ShowSkip(_liveViews, onPress);
		}

		private void HideSkip()
		{
			if (!_skipShown)
			{
				return;
			}

			_skipShown = false;
			_practiceOutroSkip = false;
			LiveViewExt.HideSkip(_liveViews);
		}

		// True while the shown skip is a full-song practice's outro skip rather than an intro skip.
		private bool _practiceOutroSkip;

		/// <summary>The intro skip of a full-song practice: the practice's own jump, so its bar and audio follow.</summary>
		private void SkipPracticeIntro()
		{
			HideSkip();
			long targetMs = IntroSkipTargetMs;
			if (state != LiveControllerState.Playing || _practice == null || !_practice.IsPlaying || currentMusicTimeMs >= targetMs)
				return;
			TraceTimeline("practice intro skip from=" + currentMusicTimeMs + " to=" + targetMs);
			PracticeJump(BootData.MusicData.AudioToChartTime(targetMs / 1000d), true);
		}

		/// <summary>
		/// Shows a full-song practice's outro skip over the same span as an ordinary live's (from just after
		/// the last note to the result effect), and takes it away while the practice is held or moved out of it.
		/// </summary>
		private void UpdatePracticeSkip()
		{
			if (!PracticePlan.RecordResult) return;
			long from = (long)System.Math.Ceiling(timelineSpan.OutroSkipAvailableSeconds * 1000d);
			bool due = timelineSpan.HasOutroSkip && _practice.IsPlaying && currentMusicTimeMs >= from && currentMusicTimeMs < ResultEffectMs;
			if (due && !_skipShown)
			{
				ShowSkip(SkipPracticeOutro, ResultEffectMs);
				_practiceOutroSkip = _skipShown;
			}
			else if (!due && _practiceOutroSkip) HideSkip();
		}

		/// <summary>Ends a full-song practice at once with its result effect, as the outro skip ends an ordinary live.</summary>
		private void SkipPracticeOutro()
		{
			HideSkip();
			if (state != LiveControllerState.Playing || _practice == null || !_practice.IsPlaying) return;
			TraceTimeline("practice outro skip at=" + currentMusicTimeMs);
			SoundManager.Instance.StopIngame();
			_retiredByPlayer = false;
			result = 3;
			PreExit(0f, RESULT_EFFECT_HOLD_SECONDS);
		}

		/// <summary>Jumps the music and the clock to the margin before the first note.</summary>
		private void SkipIntro()
		{
			HideSkip();
			long targetMs = IntroSkipTargetMs;
			// The run-in counts too: the clock now starts a few seconds before the music.
			bool clockRunning = musicPhase == MusicPhase.Playing || musicPhase == MusicPhase.RunIn;
			if (state != LiveControllerState.Playing || !clockRunning || currentMusicTimeMs >= targetMs)
			{
				return;
			}

			TraceTimeline("intro skip from=" + currentMusicTimeMs + " to=" + targetMs);
			SeekTimeline(targetMs);
			LatencyCapture.Record("seek", song: targetMs / 1000d);
			LiveViewExt.MusicSeek(_liveViews, CurrentViewTimeSeconds);
		}

		/// <summary>Cuts the rest of the music and starts the song's ending immediately.</summary>
		internal void SkipOutro()
		{
			HideSkip();
			if (state != LiveControllerState.Finish || !_resultEffectPending)
			{
				return;
			}

			TraceTimeline("outro skip at=" + currentMusicTimeMs);
			// The music stops here; nothing after this point plays it again.
			SoundManager.Instance.StopIngame();
			_resultEffectAtMs = null;
			_outroSkipAtMs = null;
			if (_finishCoroutine != null)
			{
				StopCoroutine(_finishCoroutine);
			}
			_finishCoroutine = StartCoroutine(ResultAnim(_pendingResultWait, _pendingFinishWait));
		}

		protected override void OnUpdate()
		{
			base.OnUpdate();
			if (_practice?.Completed == true && PracticePlan.RecordResult && state == LiveControllerState.Playing)
			{
				QuitPractice();
				return;
			}
			if (_practice?.Completed == true && PracticePlan.Kind == PracticePlanKind.Clip && state == LiveControllerState.Playing)
			{
				if (PracticePlan.Review != null || PracticePlan.Adaptive != null)
				{
					_practice.Quit();
					return;
				}
				// A clip that has played its last pass retries by itself and starts over from its first pass.
				Retry();
				return;
			}
			// A practice that has left (state Finish) goes on to the result-effect and outro-skip handling
			// below like an ordinary live, and no longer ticks: a count-in left running would resume the audio.
			if (_practice != null && !_practice.IsPlaying && state != LiveControllerState.Finish)
			{
				// A held practice has its panel up; a skip would sit where its pause button is.
				HideSkip();
				_practice.Tick(Time.unscaledDeltaTime);
				return;
			}
			if (state == LiveControllerState.Finish && _resultEffectAtMs is long dueMs)
			{
				// The result effect and outro skip both use the same clock as the music and chart.
				UpdateMusicTime();
				if (_outroSkipAtMs is long skipAtMs && currentMusicTimeMs >= skipAtMs)
				{
					_outroSkipAtMs = null;
					if (_resultEffectPending)
					{
						ShowSkip(SkipOutro, dueMs);
					}
				}
			}

			if (state != LiveControllerState.Playing)
			{
				// A lethal verdict stops the audio immediately. Its pending HUD and hit effects
				// can still reach their visual frame during the failure animation.
				if (state == LiveControllerState.Finish && result == 2)
					_liveLogic?.PresentAfterFailure(Time.unscaledDeltaTime * TimelinePlaybackRate);
				if (LatencyCapture.Active)
					LatencyCapture.Record("play_stopped_frame", value: Time.unscaledDeltaTime * 1000d, detail: state.ToString());
				LatencyCapture.End("play_stopped");
				return;
			}

			UpdateMusicTime();
			if (_practice != null && _practice.AtSegmentEnd)
			{
				FinishPracticeFrame();
				if (PracticePlan.Adaptive is { } adaptive)
					adaptive.Progress.FinishPass(_liveLogic.scoreLogic.SummarizeSection(adaptive.Target), adaptive.Expected);
				if (PracticePlan.Review is { } review && _practice.Rate == 1d)
					review.Complete(_liveLogic.scoreLogic.SummarizeSection(review.PracticeSection));
				_practice.Tick(Time.unscaledDeltaTime);
				return;
			}
			if (_skipShown && !_practiceOutroSkip && currentMusicTimeMs >= IntroSkipTargetMs)
			{
				HideSkip();
			}
			if (_practice != null) UpdatePracticeSkip();
			LatencyCapture.RecordFrame(currentGameTime, currentMusicTimeMs / 1000d, musicPhase == MusicPhase.Playing);
			float viewTime = CurrentViewTimeSeconds;
			float viewChartTime = CurrentViewChartTime;
			_liveLogic?.OnUpdate(CurrentLogicChartTime, currentGameTime, viewChartTime);
			if (BootData?.IsAuto == true)
			{
				_liveLogic?.OnAutoInput();
			}
			else
			{
				_liveLogic?.OnInput();
			}
			RecordGhost();
			if (state == LiveControllerState.Playing && _practice == null && _liveLogic?.Session.PerfectBroken == true)
			{
				// 完美 mode: the first judgement below PERFECT starts the song over. It is a retry, not
				// a failure, so nothing of the failed-live sequence plays.
				_retrySource = "perfect";
				Retry();
				_retrySource = "pause";
				return;
			}
			if (state == LiveControllerState.Playing && _practice == null && _liveLogic?.Result == 2 && _liveLogic.IsNotesAllFinished)
			{
				OnFinished();
			}
			else if (_practice == null && !_forcedFinish && state == LiveControllerState.Playing && _liveLogic != null
				&& !_liveLogic.IsNotesAllFinished && currentMusicTimeMs > TimelineEndMs + STALLED_FINISH_GRACE_MS)
			{
				// The clock is well past the last note and the music, and something is still open: a
				// note whose state never reached Done. End the live rather than leave it hanging, and
				// say what was left so the note can be fixed.
				_forcedFinish = true;
				string pending = _liveLogic.DescribeUnfinishedNotes();
				Debug.LogWarning("[Live] forced finish: notes still open past the end. " + pending);
				TraceTimeline("forced finish at=" + currentMusicTimeMs + " " + pending);
				OnFinished();
			}

			// The view block, last: it draws what the two blocks above decided.
			_liveLogic?.OnView();
			LiveViewExt.OnUpdate(_liveViews, viewTime, viewChartTime);
		}

		private new void OnApplicationPause(bool pauseStatus)
		{
			SoundManager.Instance.TraceIngameSync(pauseStatus ? "app-pause" : "app-resume");
			if (pauseStatus)
			{
				PauseForSystem();
				LatencyCapture.End("background");
			}
		}

		protected override void OnApplicationFocus(bool hasFocus)
		{
			base.OnApplicationFocus(hasFocus);
			SoundManager.Instance.TraceIngameSync(hasFocus ? "focus-gain" : "focus-lost");
			// The notification shade, an incoming-call overlay and the like take focus on Android
			// without pausing the app. The live has to stop for them too. Not in the Editor, where
			// clicking another window would pause every test play.
			if (!hasFocus && !Application.isEditor)
			{
				PauseForSystem();
			}
		}

		/// <summary>
		/// The system took the screen (the app went to the background, or the notification shade or a call
		/// overlay took the focus). A live that may pause opens its pause dialog; a 段位 that forbids
		/// pausing fails the song instead (<see cref="FailForSystem"/>).
		/// </summary>
		private void PauseForSystem()
		{
			if (DanSong?.AllowPause == false) FailForSystem();
			else OnPause();
		}

		/// <summary>
		/// Fails a no-pause 段位's song as if the life had run out: LIVE FAILED shows once the screen is
		/// back, and the course ends.
		/// </summary>
		private void FailForSystem()
		{
			if (_practice != null || _liveLogic == null || result != 0) return;
			if (state != LiveControllerState.Playing && state != LiveControllerState.ResumeCountDown) return;
			if (_resumeCoroutine != null)
			{
				StopCoroutine(_resumeCoroutine);
				_resumeCoroutine = null;
			}
			SoundManager.Instance.TraceIngameSync("system-fail");
			// Raises Failed, which ends the song the way a life run out does (OnFailed).
			_liveLogic.FailDanSong();
		}

		protected override void OnPause()
		{
			if (DanSong?.AllowPause == false) return;
			if (_practice != null)
			{
				PausePractice();
				return;
			}
			if (HoldPlayback())
			{
				ShowPauseDialog();
			}
		}

		private bool HoldPlayback()
		{
			if ((state == LiveControllerState.Playing || state == LiveControllerState.ResumeCountDown) && result == 0)
			{
				// A pause during the resume countdown has to cancel it, or the countdown runs out
				// behind the pause dialog and starts the music again.
				if (_resumeCoroutine != null)
				{
					StopCoroutine(_resumeCoroutine);
					_resumeCoroutine = null;
				}
				state = LiveControllerState.Pause;
				_liveLogic?.ConnectorAudio.Silence();
				SoundManager.Instance.Pause();
				LiveViewExt.Pause(_liveViews);
				return true;
			}

			return false;
		}

		public void ShowPauseDialog()
		{
			if (DanSong?.AllowPause == false) return;
			if (IsLibraryPlaybackFlow())
			{
				ShowLibraryPauseOverlay();
				return;
			}

			liveOutUIController?.ShowPauseDialog(OnResume, OnRetireConfirm, OnRetryConfirm);
		}

		private bool IsLibraryPlaybackFlow()
		{
			return BootData is FreeLiveBootData free && free.ReturnScene == SceneManager.Scene.Library;
		}

		private void ShowLibraryPauseOverlay()
		{
			if (_pauseOverlay == null)
			{
				_pauseOverlay = LivePauseMenus.Create(transform);
			}

			_pauseOverlay.Show(BuildPauseInfo(), OnResume, Retry, OnRetireByMySelf);
		}

		/// <summary>The song the pause card names, with the jacket and accent the song info page already resolved.</summary>
		private LivePauseInfo BuildPauseInfo()
		{
			FreeLiveBootData free = BootData as FreeLiveBootData;
			LiveMusicData music = BootData?.MusicData;
			if (_musicInfoView == null)
			{
				_musicInfoView = FindAnyObjectByType<MusicInfoView>(FindObjectsInactive.Include);
			}

			string title = music?.Music?.title;
			if (string.IsNullOrWhiteSpace(title))
			{
				title = free?.CustomMusicScoreTitle;
			}

			var info = new LivePauseInfo
			{
				Title = title ?? string.Empty,
				Charter = free?.CustomMusicScoreAuthorName ?? string.Empty,
				Difficulty = music?.DifficultyString ?? string.Empty,
				Level = music?.PlayLevel ?? 0,
				IsAuto = BootData?.IsAuto ?? false,
			};
			if (_musicInfoView != null)
			{
				info.Jacket = _musicInfoView.JacketTexture;
				info.Accent = _musicInfoView.Accent;
			}

			return info;
		}

		public void PauseLive()
		{
			if ((state != LiveControllerState.Playing && state != LiveControllerState.ResumeCountDown) || result != 0)
			{
				return;
			}

			state = LiveControllerState.Pause;
			_liveLogic?.ConnectorAudio.Silence();
			SoundManager.Instance.Pause();
			LiveViewExt.Pause(_liveViews);
		}

		protected override void OnResume()
		{
			if (_practice != null)
			{
				ResumePractice();
				return;
			}
			if (state != LiveControllerState.Pause)
			{
				return;
			}

			state = LiveControllerState.ResumeCountDown;
			_pauseOverlay?.Hide();
			liveOutUIController?.Destroy();
			LiveViewExt.Countdown(_liveViews);
			if (_resumeCoroutine != null)
			{
				StopCoroutine(_resumeCoroutine);
			}
			_resumeCoroutine = StartCoroutine(ResumeCoroutine());
		}

		public void ResumeNoCountDown()
		{
			if (state != LiveControllerState.Pause)
			{
				return;
			}

			state = LiveControllerState.ResumeCountDown;
			liveOutUIController?.Destroy();
			ResumeMusicPlayback();
			state = LiveControllerState.Playing;
			LiveViewExt.Resume(_liveViews, CurrentViewTimeSeconds);
			_liveLogic?.RefreshInput();
			BeginLatencyCapture();
		}

		public void ShowConsecutiveAutoLiveRetireDialog()
		{
			CallPreExit();
		}

		protected override void OnRetry()
		{
			if (DanSong != null)
			{
				_restartDan = true;
				OnRetireByMySelf();
				return;
			}
			EndPracticeTake();
			(BootData as FreeLiveBootData)?.MaterialAudio?.Stop();
			LatencyCapture.End("retry");
			LiveTrace.BeginRound(TraceSongTitle());
			_pauseOverlay?.Hide();
			HideSkip();
			_outroSkipAtMs = null;
			_resultEffectPending = false;
			_resultEffectAtMs = null;
			liveOutUIController?.Destroy();
			SoundManager.Instance.StopIngame();
			// A clip starting over is not an attempt at the chart that was given up.
			if (PracticePlan == null) FinishAttempt(PlayResultKind.Retired);
			if (BootData is FreeLiveBootData boot)
			{
				boot.RetrySourceId = _playId;
				boot.RetrySource = _retrySource;
			}
			_playId = System.Guid.NewGuid().ToString("N");
			_settlement = null;
			_retiredByPlayer = false;
			result = 0;
			state = LiveControllerState.None;
			currentMusicTimeMs = System.Math.Max(0L, BootData?.MusicData?.StartMusicTimeMs ?? 0L);
			LiveViewExt.Retry(_liveViews);
			RetryProcess();
			StartCoroutine(LiveStart(6f));
			RecordRetryStart();
		}

		private void RecordRetryStart()
		{
			if (BootData is FreeLiveBootData boot && boot.Practice == null && !boot.IsAuto && boot.DanSong == null &&
				boot.IsCustomMusicScore && boot.MusicData?.IsTestPlay != true && !string.IsNullOrEmpty(boot.RetrySourceId))
				boot.RecordRetryStart?.Invoke(_playId, boot.CustomMusicScoreKey, boot.RetrySourceId, boot.RetrySource);
		}

		/// <summary>
		/// The 「2x」 mark in the corner, for a live that can play at another rate. Its color says whether the
		/// judgement windows follow the rate; a 段位's never do.
		/// </summary>
		private void CreateRateBadge()
		{
			if (PracticePlan is { Kind: not PracticePlanKind.Pick })
				LiveRateBadges.Create(transform, () => TimelinePlaybackRate, PracticePlan.JudgmentFollows);
			else if (DanSong is { Rate: not 1f })
				LiveRateBadges.Create(transform, () => TimelinePlaybackRate, false);
		}

		private void RetryProcess()
		{
			_liveLogic?.ConnectorAudio.Reset();
			if (_liveLogic != null)
			{
				_liveLogic.Finished -= OnFinished;
				_liveLogic.Failed -= OnFailed;
			}

			// A 段位 plays its rate as written for everyone: neither the scroll nor the judgement windows follow
			// it, so a 1.2× song is the same chart, heard faster. Set before the setup, which binds the notes.
			float danRate = DanSong is { Rate: not 1f } ? DanSong.Rate : 1f;
			// A practice take starts at 1× too: its own rate is applied after the setup (PracticeRate), and a
			// scale left over from an earlier live must not bind this one's notes (X-A9).
			LiveConfig.PracticeWindowScale = LiveConfig.PracticeScrollScale = PracticePlan == null ? danRate : 1f;
			using (FrameSpans.Measure("logic.new")) _liveLogic = new LiveLogic(liveBundleBuildData);
			_liveLogic.Setup(BootData, _liveViews);
			if (DanSong is { Rate: not 1f } dan)
			{
				ChangePracticeRate(dan.Rate, Time.realtimeSinceStartupAsDouble);
				ResetPracticeHistory();
				_liveLogic.Clock.Rates = PracticeRates;
				_liveLogic.Clock.PlaybackRate = dan.Rate;
				_liveLogic.Clock.InputWallOffset = PracticeInputWallOffset;
				RefreshPracticeViewLead();
			}
			_liveLogic.SetSkillLogic(new SkillLogic());
			_liveLogic.SetScoreLogic(new ScoreLogic(liveBundleBuildData));
			_liveLogic.Finished += OnFinished;
			_liveLogic.Failed += OnFailed;
		}

		protected override void OnRetire()
		{
			_retiredByPlayer = true;
			liveOutUIController?.Destroy();
			result = 2;
			PreExit(0f, 4f);
		}

		internal void OnRetireByMySelf()
		{
			_retiredByPlayer = true;
			liveOutUIController?.Destroy();
			result = 1;
			PreExit(0f, 0f);
		}

		private void OnConfirmCancel()
		{
			liveOutUIController?.ShowPauseDialog(OnResume, OnRetireConfirm, OnRetryConfirm);
		}

		private void OnRetireConfirm()
		{
			liveOutUIController?.ShowConfirmRetireDialog(OnRetireByMySelf, OnConfirmCancel);
		}

		private void OnRetryConfirm()
		{
			liveOutUIController?.ShowConfirmRetryDialog(Retry, OnConfirmCancel);
		}

		private System.Collections.IEnumerator ResumeCoroutine()
		{
			_liveLogic?.RefreshInput();
			yield return new WaitForSeconds(3f);
			ResumeMusicPlayback();
			state = LiveControllerState.Playing;
			LiveViewExt.Resume(_liveViews, CurrentViewTimeSeconds);
			SoundManager.Instance.SetAudioSyncedUnityTimer(cueId);
			BeginLatencyCapture();
			_resumeCoroutine = null;
		}

		private void BeginLatencyCapture()
		{
			LatencyCapture.Begin(_context?.ChartHash, BootData?.MusicData?.DifficultyString,
				BootData?.IsAuto == true, timingCompensation.AudioLatencyMs,
				timingCompensation.VisualLatencyMs, timingCompensation.JudgeOffsetMs, LiveConfig.UseLegacyJudgeTiming);
			if (LatencyCapture.Active)
				LatencyCapture.Record("segment_start", song: currentMusicTimeMs / 1000d,
					value: SoundManager.Instance.GetCurrentIngamePlaybackId());
		}

		protected override void OnDestroy()
		{
			if (_practice != null) ResetPracticeRate();
			LiveConfig.PracticeWindowScale = LiveConfig.PracticeScrollScale = 1f;
			_liveLogic?.ConnectorAudio.Reset();
			(BootData as FreeLiveBootData)?.ReleaseMaterialAudio();
			LatencyCapture.End("destroy");
			if (_context?.BootData != null) LiveTrace.Shutdown();
			base.OnDestroy();
		}

		private void OnFailed()
		{
			if (PracticePlan != null) return;
			if (DanSong != null || BootData is FreeLiveBootData { Death: true })
			{
				result = 2;
				SoundManager.Instance.StopIngame();
				PreExit(0f, RESULT_EFFECT_HOLD_SECONDS);
				return;
			}
			// Only while the audio drives the clock: before and after it the timer reads 0, which used
			// to throw the clock back to the start of the song.
			long audioTime = musicPhase == MusicPhase.Playing ? SoundManager.Instance.GetAudioSyncedUnityTimer() : -1L;
			if (audioTime > 0L)
			{
				currentMusicTimeMs = timingCompensation.TimelineAtPlayback(audioTime);
			}
		}

		protected override void OnFinished()
		{
			if (!_forcedFinish && DanSong is { IsLastSong: true } && _liveLogic.Score.life == 0)
			{
				OnFailed();
				return;
			}
			if (PracticePlan == null) base.OnFinished();
		}

		protected override void PreExit(float delay, float waitTime, long? resultEffectAtMs = null)
		{
			_liveLogic?.ConnectorAudio.Silence();
			if (state == LiveControllerState.Finish)
			{
				return;
			}

			if (result == 0)
			{
				result = 3;
			}

			if (PracticePlan is { RecordResult: false })
			{
				QuitPractice();
				return;
			}

			double historyStart = LatencyCapture.Active ? Time.realtimeSinceStartupAsDouble : 0d;
			LiveScore score = _liveLogic?.Score ?? default;
			var kind = _retiredByPlayer || DanSong != null && _forcedFinish ? PlayResultKind.Retired
				: result == 3 && (score.life > 0 || DanSong?.FailOnZero == false) ? PlayResultKind.Completed : PlayResultKind.Failed;
			state = LiveControllerState.Finish;
			HideSkip();
			if (DanSong != null)
			{
				DanSong.BindRetire(null);
				DanSong.Finish(kind, score, currentMusicTimeMs);
				if (_retiredByPlayer)
				{
					StartCoroutine(ExitDanSong());
					return;
				}
			}
			else
			{
				FinishAttempt(kind);
				if (LatencyCapture.Active)
					LatencyCapture.Record("finish_history", value: (Time.realtimeSinceStartupAsDouble - historyStart) * 1000d);
				if (BootData is FreeLiveBootData free && free.ReturnScene == SceneManager.Scene.Library)
				{
					var mistakes = kind == PlayResultKind.Completed && PracticePlan == null && !_forcedFinish
						? _liveLogic?.scoreLogic?.SummarizeMistakes(
							free.MusicData.AudioToChartTime(TimelineStartMs / 1000d),
							free.MusicData.AudioToChartTime(ResultEffectMs / 1000d))
						: null;
					PlayResultHandoff.Publish(PlayResult.FromBootData(free, kind, score, _settlement)
						.WithRate(double.IsInfinity(_rateLow) ? 1d : _rateLow, double.IsInfinity(_rateHigh) ? 1d : _rateHigh,
							PracticePlan?.JudgmentFollows ?? false)
						.WithTiming(_liveLogic?.scoreLogic?.SummarizeTimings())
						.WithMistakes(mistakes, _context.ChartHash)
						.WithGhost(FinishGhost(free, kind, score), free.Ghost, free.MusicData.ChartToAudioTime(0d)));
				}
			}

			// The chart is done but the music runs on: the result effect waits for it unless the player
			// skips. The button only comes up the margin after the last note, so the end of the chart is
			// seen, and not at all when the effect is due within that margin.
			_outroSkipAtMs = result == 3 && resultEffectAtMs.HasValue && timelineSpan.HasOutroSkip
				? (long)System.Math.Ceiling(timelineSpan.OutroSkipAvailableSeconds * 1000d)
				: null;
			SetFinish(delay, waitTime, FINISH_FADE_SECONDS, resultEffectAtMs);
		}

		private IEnumerator ExitDanSong()
		{
			// Let the judgement frame finish before unloading the current chart.
			yield return null;
			Exit();
		}

		private void FinishAttempt(PlayResultKind kind)
		{
			if (_settlement != null || BootData is not FreeLiveBootData free || _context?.PlayHistory == null) return;
			try
			{
				_settlement = _context.PlayHistory.Finish(free, _liveLogic?.Score ?? default, kind,
					currentMusicTimeMs, musicLength, _playId, _context.ChartHash, _context.RulesVersion);
			}
			catch (System.Exception error)
			{
				// The state is already Finish: an exception here used to leave the live with no result page and no
				// way back (code review 2026-12-02 I3). The result still shows, without a settlement.
				Debug.LogException(error);
			}
		}

		protected override void OnExit()
		{
			LiveViewExt.Finish3D(_liveViews);
			LiveViewExt.OnUnload(_liveViews);
			SceneManager.Scene returnScene = (BootData as FreeLiveBootData)?.ReturnScene ?? SceneManager.Scene.Library;
			var adaptive = PracticePlan?.Adaptive;
			MistakePracticeReview review = PracticePlan?.Review;
			base.OnExit();
			if (DanSong != null)
			{
				DanSong.BindRetire(null);
				DanSong.Exit(_restartDan);
			}
			else
			{
				if (adaptive != null)
				{
					try { adaptive.OnExit?.Invoke(adaptive.Progress); }
					catch (System.Exception error) { Debug.LogException(error); }
				}
				if (review != null)
					PlayResultHandoff.Publish(review.Original.WithMistakePractice(review));
				SceneManager.Instance.RequestScene(returnScene);
			}
		}

		private void SetFinish(float delay, float waitTime, float finishWaitSeconds, long? resultEffectAtMs)
		{
			if (_finishCoroutine != null)
			{
				StopCoroutine(_finishCoroutine);
			}
			if (_liveLogic != null)
			{
				_liveLogic.Finished -= OnFinished;
				_liveLogic.Failed -= OnFailed;
			}
			_resultEffectPending = true;
			_resultEffectAtMs = resultEffectAtMs;
			_pendingResultWait = waitTime;
			_pendingFinishWait = finishWaitSeconds;
			_finishCoroutine = StartCoroutine(SetFinishCoroutine(delay, waitTime, finishWaitSeconds));
		}

		private System.Collections.IEnumerator SetFinishCoroutine(float delay, float waitTime, float finishWaitSeconds)
		{
			while (_resultEffectAtMs is long dueMs && currentMusicTimeMs < dueMs)
			{
				yield return null;
			}
			if (delay > 0f)
			{
				yield return new WaitForSeconds(delay);
			}
			yield return ResultAnim(waitTime, finishWaitSeconds);
		}

		private System.Collections.IEnumerator ResultAnim(float waitTime, float finishWaitSeconds)
		{
			// The effect is starting, so there is nothing left to skip to.
			_resultEffectPending = false;
			_resultEffectAtMs = null;
			_outroSkipAtMs = null;
			HideSkip();
			LiveResultAnimationType animation = GetLiveResultAnimationType();
			LiveViewExt.Result(_liveViews, (int)animation);
			if (animation != LiveResultAnimationType.None && waitTime > 0f)
			{
				yield return new WaitForSeconds(waitTime);
			}
			LiveViewExt.Finish(_liveViews, finishWaitSeconds);
			if (finishWaitSeconds > 0f)
			{
				yield return new WaitForSeconds(finishWaitSeconds);
			}
			yield return null;
			Exit();
		}

		private LiveResultAnimationType GetLiveResultAnimationType()
		{
			if (DanSong != null) return result == 2 && !_retiredByPlayer ? LiveResultAnimationType.Failure : LiveResultAnimationType.None;
			if (result < 2)
			{
				return LiveResultAnimationType.None;
			}

			if (result == 2)
			{
				return LiveResultAnimationType.Failure;
			}

			if (result != 3)
			{
				Debug.LogErrorFormat("Unsupported live result: {0}", result);
				return LiveResultAnimationType.None;
			}

			LiveScore score = _liveLogic?.Score ?? default;
			if (score.totalComboCount == 0) return LiveResultAnimationType.None;
			if (score.autoCount == score.totalComboCount)
			{
#if UNITY_EDITOR
				// The screenshot tool can explicitly preview alternate result animations.
				if (BootData is FreeLiveBootData { IsAuto: true, ResultAnimationPreviewOverride: int animation })
				{
					switch (animation)
					{
						case LiveSettingData.AUTO_RESULT_ANIMATION_NONE:
							return LiveResultAnimationType.None;
						case LiveSettingData.AUTO_RESULT_ANIMATION_ALL_PERFECT:
							return LiveResultAnimationType.AllPerfect;
						case LiveSettingData.AUTO_RESULT_ANIMATION_FULL_COMBO:
							return LiveResultAnimationType.FullCombo;
						case LiveSettingData.AUTO_RESULT_ANIMATION_CLEAR:
							return LiveResultAnimationType.Clear;
						case LiveSettingData.AUTO_RESULT_ANIMATION_FINISH:
							return LiveResultAnimationType.LifeZero;
					}
				}
#endif
				return LiveResultAnimationType.Clear;
			}

			if (score.totalComboCount == score.perfectCount)
			{
				return LiveResultAnimationType.AllPerfect;
			}
			if (score.totalComboCount == score.maxCombo)
			{
				return LiveResultAnimationType.FullCombo;
			}
			return score.life > 0 ? LiveResultAnimationType.Clear : LiveResultAnimationType.LifeZero;
		}

	}
}
