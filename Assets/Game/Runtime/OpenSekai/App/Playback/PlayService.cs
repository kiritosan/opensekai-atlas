using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OpenSekai.Charts;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using OpenSekai.Shared.Localization;
using Sekai;
using Sekai.Live;
using OpenSekai.Infrastructure.Charts;
using OpenSekai.Infrastructure.Packages;
using UnityEngine;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Settings;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Audio;
using OpenSekai.Live.Conversion;
using Sekai.Core;
using Sekai.Core.Live;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.NextSekai.Live;
using StageEngine = OpenSekai.NextSekai.SonolusEngine;
using StageLevel = OpenSekai.NextSekai.SonolusLevel;

namespace OpenSekai.App.Playback
{
    /// <summary>Shared main-thread entry for manual and automatic package playback.</summary>
    public sealed class PlayService
    {
        private readonly SongPackageManager _packages;
        private readonly LiveSettingsStore _settings;
        private readonly IPlayBootPublisher _boot;
        private readonly IPlaySurface _surface;
        private readonly IPackageAudioRegistrar _audio;
        private readonly ILiveDeckSelection _deckSelection;
        private readonly IPlayHistoryRecorder _playHistory;
        private Func<Task<MaterialPackStore>> _materialStore;
        private bool _releaseOnSceneExit;

        /// <summary>The process-wide service, wired to the retained singletons.</summary>
        public static PlayService Instance { get; } = CreateDefault(SongPackageManager.Shared, LiveSettingsStore.Shared);

        internal static PlayService CreateDefault(SongPackageManager packages, LiveSettingsStore settings)
        {
            var service = new PlayService(
                packages, settings, new LegacyPlayBootPublisher(),
                new LegacyPlaySurface(),
                new LegacyPackageAudioRegistrar(packages),
                new LegacyLiveDeckSelection(),
                new Library.CustomScorePlayHistoryRecorder());
            // The first start of a run reads and checks the resource pack index (~110 ms on a Dimensity
            // 8100); off Unity's thread it no longer holds the loading overlay's fade-in.
            service._materialStore = MaterialPackStore.OpenSharedAsync;
            return service;
        }

        public bool IsStarting { get; private set; }

        /// <summary>Used by tests and by the composition root to supply substitutes.</summary>
        internal PlayService(
            SongPackageManager packages, LiveSettingsStore settings, IPlayBootPublisher boot,
            IPlaySurface surface,
            IPackageAudioRegistrar audio,
            ILiveDeckSelection deckSelection,
            IPlayHistoryRecorder playHistory, Func<MaterialPackStore> materialStore = null)
        {
            _packages = packages ?? throw new ArgumentNullException(nameof(packages));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _boot = boot ?? throw new ArgumentNullException(nameof(boot));
            _surface = surface ?? throw new ArgumentNullException(nameof(surface));
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _deckSelection = deckSelection ?? throw new ArgumentNullException(nameof(deckSelection));
            _playHistory = playHistory ?? throw new ArgumentNullException(nameof(playHistory));
            if (materialStore != null) _materialStore = () => Task.FromResult(materialStore());
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForNewRun()
        {
            Instance.ReleaseStartLock();
        }

        public UniTask<PlayStartResult> StartAsync(
            PlayRequest request, CancellationToken cancellationToken, Action<string> progress = null) =>
            StartAsync(request, cancellationToken, progress, null, null);

        internal async UniTask<PlayStartResult> StartAsync(PlayRequest request, CancellationToken cancellationToken,
            Action<string> progress, MaterialPackStore previewStore, PlaybackSettingsSnapshot previewSettings)
        {
            if (IsStarting)
            {
                return Result(PlayStartStatus.Busy, L.T("正在准备另一场游玩。"));
            }

            IsStarting = true;
            bool transitionAccepted = false;
            bool audioRegistrationStarted = false;
            bool bootPublished = false;
            bool recorderPublished = false;
            LiveBootState previousBoot = default;
            NextSekaiBootData stageBoot = null;
            NextSekaiBootData previousStageBoot = null;
            IPlayHistoryRecorder previousRecorder = PlayHistoryRecorder.Current;
            MaterialAudioPreparation material = null;
            var materialDiagnostics = new List<string>();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var temporary = request?.TemporaryPackage;
                if (temporary == null && string.IsNullOrWhiteSpace(request?.PackageDirectory))
                {
                    return Result(PlayStartStatus.Failed, L.T("请选择一个谱面。"));
                }
                if (request.ReturnScene != SceneManager.Scene.Library)
                {
                    return Result(PlayStartStatus.Failed, L.T("无法从当前场景开始游玩。"));
                }
                if (!IsRequestSceneReady(request))
                {
                    return Result(PlayStartStatus.Failed, L.T("曲库界面尚未就绪。"));
                }
                progress?.Invoke(L.T("正在读取谱面…"));
                await UniTask.DelayFrame(1, cancellationToken: cancellationToken);
                if (request.DanSong == null && !await _surface.PrepareLiveLoadingAsync(cancellationToken))
                {
                    return Result(PlayStartStatus.Failed, L.T("打歌加载界面尚未就绪。"));
                }

                SongPackage cached = temporary?.Metadata ?? _packages.FindCachedItem(request.PackageDirectory)?.Entry;
                var sceneSettings = (previewSettings ?? _settings.CaptureSnapshot()).ToLegacyData();
                sceneSettings.ApplyCompanionScene(request.Practice != null, SystemInfo.systemMemorySize, SystemInfo.processorCount);
                var settings = new PlaybackSettingsSnapshot(sceneSettings);
                if (previewStore != null || _materialStore != null)
                {
                    try
                    {
                        MaterialPackStore store = previewStore ?? await _materialStore();
                        cancellationToken.ThrowIfCancellationRequested();
                        using (FrameSpans.Measure("play.material")) material = new MaterialAudioPreparation(store);
                    }
                    catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
                    {
                        materialDiagnostics.Add("资源包索引：" + e.Message); // l10n-ignore: diagnostics for tests and logs, not shown
                    }
                }
                // The resource pack page owns the three built-in sets; the live reads them from this
                // snapshot. Without a readable index the old settings' values stay.
                if (material != null)
                    settings = settings.WithBuiltinSets(material.Builtin.Notes - 1, material.Builtin.HitFx - 1, material.Builtin.Audio - 1);
                LiveBundleBuildData config = ResourceCatalog.LiveBundleConfig.Load();
                if (config == null) throw new InvalidOperationException("Live bundle configuration is missing.");
                var conversion = new ChartConversionSettings(config, request.ConstantScroll);
                var (entry, chart, chartHash, stageLevel) = await Task.Run(
                    () => PrepareChart(request, cached, conversion, settings, cancellationToken), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsRequestSceneReady(request))
                    return Result(PlayStartStatus.Failed, L.T("当前界面已切换，请返回后重试。"));
                if (request.Practice?.Adaptive is { } adaptive &&
                    (stageLevel != null || request.IsAuto || !string.Equals(adaptive.Chart, chartHash, StringComparison.Ordinal)))
                    return Result(PlayStartStatus.Failed, L.T("自适应练习需要原生引擎和记录时的谱面版本。"));
                if (request.Practice?.Review is { } review &&
                    !string.Equals(review.PracticeChartHash, chartHash, StringComparison.Ordinal))
                    return Result(PlayStartStatus.Failed, L.T("谱面已更新，请重新打歌后再练习难段。"));
                if (request.Ghost != null && (stageLevel != null || request.IsAuto || request.Practice != null
                    || request.DanSong != null || request.ConstantScroll || request.Death || request.Perfect
                    || !request.Ghost.Matches(chartHash, PlaySessionContext.RULES_VERSION)))
                    return Result(PlayStartStatus.Failed, L.T("幽灵仅适用于同一版本谱面的普通手动演奏。"));
                SongPackageSource source = temporary == null ? SongPackageSource.Read(entry) : null;
                bool ranked = !request.ConstantScroll && !request.IsAuto && request.Practice == null && (request.DanRanked ?? temporary?.Ranked ??
                    ((await ChartRankLookup.ReadInstalledAsync(source, entry, chartHash))?.Matches(chartHash, entry.Manifest.playLevel) == true));
                // A Ranked copy is the server's chart, so its score key is that chart's on this server (SameChart). Only one
                // played from the server carries an answer newer than what is known; an installed one says what it was then.
                string chartGroup = ranked ? temporary?.ChartGroup ?? SameChart.KeyOf(source) : null;
                if (chartGroup != null) SameChart.Learn(chartHash, chartGroup, replace: temporary != null);
                if (stageLevel != null)
                {
                    // Dynamic-stage charts, and those the original engine refuses, run on their own engine and scene
                    // (docs/plans/next-sekai-stage-engine.md).
                    _surface.BeginSession(chartHash);
                    progress?.Invoke(L.T("正在加载音乐…"));
                    audioRegistrationStarted = true;
                    if (temporary != null)
                        await RegisterTemporaryAudio(temporary, cancellationToken);
                    else if (!await _audio.RegisterAsync(entry, cancellationToken))
                        return Result(PlayStartStatus.Failed, L.T("无法加载音乐文件。"));
                    cancellationToken.ThrowIfCancellationRequested();
                    double stageAudioDuration = request.Practice != null || request.DanSong is { Rate: not 1f }
                        ? await _audio.PreparePracticeAsync(cancellationToken)
                        : 0;
                    progress?.Invoke(L.T("正在加载 Next SEKAI 引擎…"));
                    StageEngine stageEngine = await NextSekaiEngineCache.LoadAsync();
                    cancellationToken.ThrowIfCancellationRequested();
                    double practiceMin = 0;
                    double practiceMax = 0;
                    if (request.Practice != null && !ResolveStagePracticeRange(
                        stageLevel, stageEngine, stageAudioDuration, request.Practice, out practiceMin, out practiceMax))
                    {
                        return Result(PlayStartStatus.Failed, L.T("练习片段超出谱面与歌曲的范围，请调整起止时间。"));
                    }
                    // The stage is drawn among the original live's views, with the resource pack's skins.
                    if (material != null) await material.PrepareAsync(materialDiagnostics, cancellationToken, settings.ToLegacyData(), previewStore == null ? chartHash : null);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!IsRequestSceneReady(request))
                        return Result(PlayStartStatus.Failed, L.T("当前界面已切换，请返回后重试。"));
                    _surface.SubscribeSceneExit(ReleaseStartLock);
                    _releaseOnSceneExit = true;
                    stageBoot = CreateStageBoot(request, entry, stageLevel, chartHash, settings,
                        practiceMin, practiceMax);
                    LiveSettingData viewSettings = settings.ToLegacyData();
                    // The stage draws its own lane, and the views see no notes to show the accuracy of.
                    viewSettings.ShowAccuracyBar = false;
                    stageBoot.Views = LegacyLiveBootAdapter.CreateStageViews(request, entry, viewSettings, material,
                        _deckSelection.SelectedDeckId);
                    stageBoot.Views.MusicData.NativeBgmOffsetSeconds = stageBoot.BgmOffset;
                    // The run is written to the history like any other: the stage hands the views' boot to the recorder.
                    stageBoot.Views.CustomMusicScoreKey = chartHash;
                    stageBoot.Views.CustomMusicScoreRanked = ranked;
                    stageBoot.Views.CustomMusicScoreGroup = chartGroup;
                    stageBoot.Views.Death = request.Death;
                    stageBoot.Views.ConstantScroll = request.ConstantScroll;
                    stageBoot.Views.Perfect = request.Perfect;
                    stageBoot.Views.RecordRetryStart = OpenSekai.App.Library.PlayerProfileStore.Local.RecordRetryStart;
                    ApplyRetrySource(stageBoot.Views, request, chartHash);
                    PlayHistoryRecorder.Current = _playHistory;
                    recorderPublished = true;
                    previousStageBoot = NextSekaiBoot.Peek();
                    NextSekaiBoot.Publish(stageBoot);
                    NextSekaiBootData handedOver = stageBoot;
                    NextSekaiBootData handedOverPrevious = previousStageBoot;
                    using (FrameSpans.Measure("play.enter"))
                    {
                        _surface.ForceFinishTransition();
                        // Inside the library the scene changes once the loading curtain is in, a frame or more after
                        // this returns; a change given up then withdraws the hand-over here (P3-11).
                        _surface.EnterNextSekaiEngine(
                            () => AbandonStageHandoff(handedOver, handedOverPrevious, previousRecorder));
                    }
                    transitionAccepted = true;
                    // The live owns the skins now and releases them when it goes.
                    material = null;
                    string started = request.IsAuto ? L.T("正在开始自动演奏…") : L.T("正在开始游玩…");
                    return new PlayStartResult(PlayStartStatus.Started, started, materialDiagnostics.ToArray());
                }
                // A NextRUSH+ chart of decoration only plays as upstream does, through to its end. With nothing to
                // judge it scores 0 (ScoreLogic) and earns no award or Ranking points.
                if ((chart == null || !chart.HasPlayableNotes) && (chart?.NextRush == null || chart.Score?.HasVisualNotes != true))
                    return Result(PlayStartStatus.Failed, L.T("没有可游玩的音符。"));
                _surface.BeginSession(chartHash);
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke(L.T("正在加载音乐…"));
                audioRegistrationStarted = true;
                if (temporary != null)
                {
                    await RegisterTemporaryAudio(temporary, cancellationToken);
                }
                else if (!await _audio.RegisterAsync(entry, cancellationToken))
                {
                    return Result(PlayStartStatus.Failed, L.T("无法加载音乐文件。"));
                }
                cancellationToken.ThrowIfCancellationRequested();
                double audioDuration = request.Practice != null || request.DanSong is { Rate: not 1f } ? await _audio.PreparePracticeAsync(cancellationToken) : 0;
                if (material != null) await material.PrepareAsync(materialDiagnostics, cancellationToken, settings.ToLegacyData(), previewStore == null ? chartHash : null);
                if (material?.Hud != null && (material.Hud.PerformanceMode == CompanionPerformanceMode.Song || material.Hud.UsesSongClock))
                {
                    var patterns = ChartPatternAnalysis.Measure(chart.Score, out var judgments);
                    if (patterns != null) material.Hud.SongEnd = (float)(patterns.FirstSecond + patterns.DurationSeconds);
                    material.Hud.PerformanceCues = CompanionTimeline.Build(patterns, material.StageCount - material.Hud.InitialStage, judgments);
                }
                PlaySession session;
                FreeLiveBootData boot;
                using (FrameSpans.Measure("play.session"))
                {
                    session = PlaySession.FromChart(request, entry, chart, config, settings, material?.Audio, material?.Combo, material?.Judgment, material?.HitFx, material?.Notes, material?.Lane, material?.Background, material?.Hud, material?.ResultFx);
                    boot = LegacyLiveBootAdapter.Create(session, _deckSelection.SelectedDeckId);
                }
                if (boot.Practice != null && !boot.ResolvePracticeRange(audioDuration))
                    return Result(PlayStartStatus.Failed, L.T("练习片段超出谱面与歌曲的范围，请调整起止时间。"));
                boot.CustomMusicScoreKey = chartHash;
                boot.Ghost = request.Ghost;
                if (request.Ghost != null) boot.CreateGhostHud = OpenSekai.App.UI.GhostHud.Create;
                boot.Death = request.Death;
                boot.ConstantScroll = request.ConstantScroll;
                boot.Perfect = request.Perfect;
                boot.CustomMusicScoreRanked = ranked;
                boot.CustomMusicScoreGroup = chartGroup;
                boot.DanSong = request.DanSong;
                boot.RecordRetryStart = OpenSekai.App.Library.PlayerProfileStore.Local.RecordRetryStart;
                ApplyRetrySource(boot, request, chartHash);
                cancellationToken.ThrowIfCancellationRequested();
                string message = request.IsAuto ? L.T("正在开始自动演奏…") : L.T("正在开始游玩…");
                progress?.Invoke(message);
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsRequestSceneReady(request))
                {
                    return Result(PlayStartStatus.Failed, L.T("当前界面已切换，请返回后重试。"));
                }

                _surface.SubscribeSceneExit(ReleaseStartLock);
                _releaseOnSceneExit = true;
                previousBoot = _boot.Capture();
                // The same boundary that hands the boot over hands the recorder over: the live scene
                // builds its own context, so the App-side implementation travels through the Game's
                // registration slot, never through a Game -> App reference.
                PlayHistoryRecorder.Current = _playHistory;
                recorderPublished = true;
                TrainingJournal.Companion = material?.CompanionKey;
                using (FrameSpans.Measure("play.publish")) _boot.Publish(boot);
                bootPublished = true;
                using (FrameSpans.Measure("play.enter"))
                {
                    _surface.ForceFinishTransition();
                    if (request.DanSong != null) _surface.EnterCore();
                    else _surface.PushLiveLoading();
                }
                transitionAccepted = true;
                if (materialDiagnostics.Count > 0)
                    Debug.LogWarning("[MaterialPack] 资源载入提示：" + string.Join(" / ", materialDiagnostics));
                return new PlayStartResult(PlayStartStatus.Started, message, materialDiagnostics.ToArray());
            }
            catch (OperationCanceledException)
            {
                return Result(PlayStartStatus.Cancelled, L.T("已取消开局。"));
            }
            catch (JsonException)
            {
                return Result(PlayStartStatus.Failed, L.T("谱面文件格式无效，无法开始游玩。"));
            }
            catch (InvalidDataException exception)
            {
                return Result(PlayStartStatus.Failed, exception.Message);
            }
            catch (IOException)
            {
                return Result(PlayStartStatus.Failed, L.T("无法读取曲包文件，请检查文件是否可用。"));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PlayService] Could not start playback: " + exception.Message);
                return Result(PlayStartStatus.Failed, L.T("无法开始游玩，请检查曲包及运行日志。"));
            }
            finally
            {
                // Once loading owns the request, page destruction must not cancel the live.
                // Keep the lock until the scene transition actually starts.
                if (!transitionAccepted)
                {
                    if (stageBoot != null) NextSekaiBoot.RestoreIfPending(stageBoot, previousStageBoot);
                    if (recorderPublished && ReferenceEquals(PlayHistoryRecorder.Current, _playHistory))
                        PlayHistoryRecorder.Current = previousRecorder;
                    DisposeMaterial(material);
                    if (bootPublished && _surface.CurrentScene == request.SourceScene)
                    {
                        _boot.Restore(previousBoot);
                    }
                    if (audioRegistrationStarted) _audio.Release();
                    ReleaseStartLock();
                }
            }
        }

        private bool IsRequestSceneReady(PlayRequest request)
        {
            if (request.DanSong != null) return _surface.CurrentScene == request.SourceScene;
            return _surface.Exists && _surface.CurrentScene == request.ReturnScene && _surface.IsLibraryReady;
        }

        /// <summary>
        /// Reads and compiles the chart. A NextRUSH+ chart with a dynamic stage, or one the original engine refuses
        /// but the Next SEKAI engine can load, comes back as the Sonolus level that engine runs, with a null chart.
        /// </summary>
        private static (SongPackage entry, RuntimeChartDefinition chart, string hash, StageLevel stageLevel) PrepareChart(
            PlayRequest request, SongPackage cached, ChartConversionSettings config, PlaybackSettingsSnapshot settings,
            CancellationToken token)
        {
            var temporary = request.TemporaryPackage;
            SongPackage entry = cached ?? SongPackageStorage.LoadEntry(request.PackageDirectory);
            if (entry == null) throw new InvalidDataException(L.T("无法加载曲包信息。"));
            if (temporary == null && !File.Exists(entry.ScorePath)) throw new InvalidDataException(L.T("找不到谱面文件。"));
            if (temporary == null && !File.Exists(entry.AudioPath)) throw new InvalidDataException(L.T("找不到音乐文件。"));
            token.ThrowIfCancellationRequested();
            string hash = temporary?.ChartHash ?? SongPackageHash.Compute(entry.ScorePath);
            NextRushChart nextRush = temporary?.Chart
                ?? (RuntimeChartLoader.IsNextRushChart(entry) ? NextRushChartLoader.ReadFile(entry.ScorePath) : null);
            if (nextRush == null)
            {
                var document = RuntimeChartLoader.Load(entry, config, settings.ShowSimultaneousLine, settings.IsMirror);
                token.ThrowIfCancellationRequested();
                return (entry, document, hash, null);
            }

            var report = NextRushCompatibility.Analyze(nextRush);
            if (NextSekaiEngineSwitch.Plays(report)) return (entry, null, hash, LoadStageLevel(entry, temporary));
            RuntimeChartDefinition chart;
            try
            {
                chart = NextRushChartLoader.Load(nextRush, config, settings.ShowSimultaneousLine, settings.IsMirror);
            }
            catch (Exception exception) when (exception is not OperationCanceledException && NextSekaiEngineSwitch.TakesRefused(report))
            {
                // The upstream play mode has none of the original engine's structural limits.
                Debug.Log("[PlayService] The original engine refused the chart, so the Next SEKAI engine plays it: "
                    + exception.GetType().Name + ": " + exception.Message);
                return (entry, null, hash, LoadStageLevel(entry, temporary));
            }

            token.ThrowIfCancellationRequested();
            return (entry, chart, hash, null);
        }

        private static StageLevel LoadStageLevel(SongPackage entry, TemporarySongPackage temporary)
        {
            using Stream level = temporary != null
                ? new MemoryStream(temporary.ChartData, writable: false)
                : File.OpenRead(entry.ScorePath);
            return StageLevel.Load(level);
        }

        /// <summary>A run started from the result page's retry button names the run it retries.</summary>
        private static void ApplyRetrySource(FreeLiveBootData boot, PlayRequest request, string chartHash)
        {
            if (!string.IsNullOrEmpty(chartHash) && request.RetryFrom?.ScoreKey == chartHash &&
                request.RetryFrom.Eligibility is not (RankingEligibility.TestPlay or RankingEligibility.Auto or RankingEligibility.Practice))
            {
                boot.RetrySourceId = request.RetryFrom.PlayId;
                boot.RetrySource = "result";
            }
        }

        private static bool ResolveStagePracticeRange(StageLevel level, StageEngine engine, double audioDuration,
            PracticePlan practice, out double minimum, out double maximum)
        {
            var (hasNotes, firstNote, lastNote) = level.ComputeNoteBounds(engine);
            minimum = Math.Min(0.0, -level.BgmOffset);
            maximum = audioDuration - level.BgmOffset;
            if (hasNotes)
            {
                minimum = Math.Min(minimum, firstNote);
                maximum = Math.Max(maximum, lastNote + OpenSekai.Shared.Live.Simulation.LiveTimelineSpan.RUN_OUT_SECONDS);
            }

            return Math.Max(practice.StartSeconds, minimum) < Math.Min(practice.EndSeconds ?? maximum, maximum);
        }

        private static NextSekaiBootData CreateStageBoot(PlayRequest request, SongPackage entry, StageLevel level,
            string chartHash, PlaybackSettingsSnapshot settings, double practiceMinimum, double practiceMaximum)
        {
            LiveSettingData data = settings.ToLegacyData();
            var manifest = entry.Manifest;
            return new NextSekaiBootData
            {
                Level = level,
                MusicCueName = entry.AudioCueName,
                BgmOffset = level.BgmOffset,
                IsAuto = request.IsAuto,
                IsMirror = settings.IsMirror,
                NoteSkinIndex = Math.Clamp(data.NoteSkinIndex, 0, 1),
                LongNoteOpacity = data.LongNoteBodyOpacity,
                NoteShowRate = data.NoteShowRate,
                NoteSpeed = data.NoteSpeed,
                AudioLatencyMs = data.AudioLatencyMs,
                VisualLatencyMs = data.VisualLatencyMs,
                JudgeOffsetMs = data.JudgeOffsetMs,
                FrameRateLimit = settings.FrameRateLimit,
                RenderResolution = settings.RenderResolution,
                PackageDirectory = request.PackageDirectory ?? entry.RootDirectory,
                Title = manifest.title,
                Difficulty = manifest.musicDifficultyType,
                PlayLevel = manifest.playLevel,
                ChartHash = chartHash,
                Practice = request.Practice,
                DanSong = request.DanSong,
                ConstantScroll = request.ConstantScroll,
                Death = request.Death,
                Perfect = request.Perfect,
                PracticeMinimum = practiceMinimum,
                PracticeMaximum = practiceMaximum,
            };
        }

        private static void DisposeMaterial(MaterialAudioPreparation material)
        {
            material?.Background?.Dispose();
            material?.ResultFx?.Dispose();
            material?.Hud?.Dispose();
            material?.Lane?.Dispose();
            material?.Notes?.Dispose();
            material?.HitFx?.Dispose();
            material?.Judgment?.Dispose();
            material?.Combo?.Dispose();
            material?.Audio.Dispose();
        }

        private static async UniTask RegisterTemporaryAudio(TemporarySongPackage package, CancellationToken token)
        {
            if (package.Audio == null) throw new InvalidDataException(L.T("临时游玩的音乐已释放，请返回服务器再点「临时游玩」。"));
            var sound = SoundManager.Instance;
            sound.IngameBgmGain = 1f;
            PackageAudio.RegisterClip(package.Metadata, package.Audio, ownsClip: false);
            if (!package.LoudnessMeasured)
            {
                package.Loudness = await LoudnessMeter.MeasureAsync(package.Audio, token);
                package.LoudnessMeasured = true;
            }

            sound.IngameBgmGain = LoudnessNormalization.GainFor(package.Loudness);
        }

        /// <summary>
        /// Rolls back a Next SEKAI start whose scene change was given up after <see cref="StartAsync(PlayRequest,
        /// CancellationToken, Action{string})"/> had returned Started: the boot leaves the slot with its skins, the
        /// recorder and the package audio go back, and the start lock opens. Nothing happens once the scene has
        /// taken the boot; the live owns it then.
        /// </summary>
        private void AbandonStageHandoff(NextSekaiBootData boot, NextSekaiBootData previous, IPlayHistoryRecorder previousRecorder)
        {
            if (!NextSekaiBoot.Abandon(boot, previous)) return;
            Debug.LogWarning("[PlayService] The Next SEKAI scene change was abandoned before the scene took its boot; the start is rolled back.");
            if (ReferenceEquals(PlayHistoryRecorder.Current, _playHistory)) PlayHistoryRecorder.Current = previousRecorder;
            _audio.Release();
            ReleaseStartLock();
        }

        private void ReleaseStartLock()
        {
            // Only touch the surface when this service actually subscribed. ResetForNewRun runs at
            // subsystem registration, before any scene exists, and asking the surface for the scene
            // manager there makes SceneManager's lazy Instance create one: that phantom survives as
            // the DontDestroyOnLoad singleton with the wrong CurrentScene, and every later start is
            // refused as "library not ready".
            if (_releaseOnSceneExit)
            {
                _surface.UnsubscribeSceneExit(ReleaseStartLock);
                _releaseOnSceneExit = false;
            }
            IsStarting = false;
        }

        private static PlayStartResult Result(PlayStartStatus status, string message)
        {
            return new PlayStartResult(status, message);
        }
    }
}
