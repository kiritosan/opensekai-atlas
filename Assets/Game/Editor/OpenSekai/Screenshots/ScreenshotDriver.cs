using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using Cysharp.Threading.Tasks;
using LitMotion;
using Newtonsoft.Json;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Playback;
using Sekai;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.EditorTools.Screenshots
{
    /// <summary>
    /// Runs a <see cref="ShotRequest"/> inside Play Mode, from the Library scene. Lives on a hidden
    /// DontDestroyOnLoad object so it survives the Library -> Core -> Library round trip of a live.
    ///
    /// Live frames are reproducible: the music is stopped as soon as it would start, so the live
    /// clock runs on its own and moves by the frame time, and the frame time is fixed with
    /// Time.captureDeltaTime. The live is fast-forwarded in 100 ms steps (the clock's own cap) up to
    /// <c>lead</c> seconds before each time, played at <c>fps</c> from there, and the last step is
    /// trimmed so the captured frame lands on the requested millisecond.
    /// </summary>
    internal sealed partial class ScreenshotDriver : IPlayerLoopItem
    {
        private const BindingFlags ANY = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const float FAST_FORWARD_STEP = 0.1f;
        private const float REAL_TIMEOUT = 120f;

        private static readonly CaptureMotionClock _motionClock = new CaptureMotionClock();

        private ShotRequest _request;
        private string _previewStoreRoot;
        private string _previewDigest;
        private readonly List<ShotReport> _reports = new List<ShotReport>();
        private Action<RunReport> _onDone;
        private GameObject _host;
        private bool _sampleLibraryReady;
        private float _previousVolume;
        private bool _settingsChanged;
        private int? _previousFakePerfect;
        private (float scale, float x, float y) _previousStage;
        // The clocks a sequence replaced, until it puts them back.
        private (IMotionScheduler scheduler, float? held, Func<float> introClock)? _heldStatics;

        internal static void Begin(ShotRequest request, Action<RunReport> onDone)
        {
            // Editor-assembly MonoBehaviours cannot be added at runtime, so the coroutine runs on an
            // inert built-in component (no graphic, nothing raycasts into it).
            var host = new GameObject("[OpenSekai Screenshots]") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(host);
            var runner = host.AddComponent<UnityEngine.EventSystems.EventTrigger>();
            var driver = new ScreenshotDriver { _request = request, _onDone = onDone, _host = host };
            _active = driver;
            driver._previousDelta = Time.captureDeltaTime;
            PlayerLoopHelper.AddAction(PlayerLoopTiming.LastPreLateUpdate, driver);
            runner.StartCoroutine(driver.Run());
        }

        private IEnumerator Run()
        {
            _previousVolume = AudioListener.volume;
            AudioListener.volume = 0f;
            Log("output " + _request.outDir + " at " + _request.width + "x" + _request.height);

            // A setup that fails (an unknown theme, a library that never comes up, an output folder that cannot
            // be made) fails every shot and still ends the run, so the session is not left busy and the status
            // not left running (R-H-g4).
            Exception setupError = null;
            try
            {
                Directory.CreateDirectory(_request.outDir);
            }
            catch (Exception error)
            {
                setupError = error;
            }

            if (setupError == null) yield return Protected(Setup(), error => setupError = error);
            if (setupError != null)
            {
                Debug.LogException(setupError);
                foreach (Shot shot in _request.shots) Fail(shot ?? new Shot(), "setup failed: " + setupError.Message);
            }

            foreach (Shot shot in setupError == null ? _request.shots : new List<Shot>())
            {
                if (shot == null)
                {
                    Fail(new Shot(), "Empty shot in request.");
                    continue;
                }
                try
                {
                    if (shot.to.HasValue || string.Equals(shot.kind, "clip", StringComparison.OrdinalIgnoreCase))
                        shot.kind = shot.kind?.ToLowerInvariant();
                    shot.PrepareSequence();
                }
                catch (Exception error)
                {
                    Fail(shot, error.Message);
                    continue;
                }
                IEnumerator body;
                switch ((shot.kind ?? string.Empty).ToLowerInvariant())
                {
                    case "clip": body = ClipShot(shot); break;
                    case "live": body = LiveShot(shot, false); break;
                    case "info": body = LiveShot(shot, true); break;
                    case "finish": body = FinishShot(shot); break;
                    case "library": body = LibraryShot(shot, null); break;
                    case "settings": body = LibraryShot(shot, "settings"); break;
                    case "settings-trace": body = LibraryShot(shot, "settings-trace"); break;
                    case "result": body = LibraryShot(shot, "result"); break;
                    case "actions": body = LibraryShot(shot, "actions"); break;
                    case "actions-armed": body = LibraryShot(shot, "actions-armed"); break;
                    case "loading": body = LibraryShot(shot, "loading"); break;
                    case "return": body = ReturnShot(shot); break;
                    case "home": body = HomeShot(shot, false); break;
                    case "intro": body = HomeShot(shot, true); break;
                    case "handoff": body = HandoffShot(shot); break;
                    case "about": body = AboutShot(shot); break;
                    case "server": body = ServerShot(shot); break;
                    case "packs": body = PacksShot(shot); break;
                    case "profile": body = ProfileShot(shot); break;
                    case "dan": body = DanShot(shot); break;
                    case "achievements": body = AchievementsShot(shot); break;
                    case "shop": body = ShopShot(shot); break;
                    case "more": body = MoreShot(shot); break;
                    case "medals": body = MedalsShot(shot); break;
                    case "ranking": body = RankingShot(shot); break;
                    case "sample": body = SampleShot(shot); break;
                    case "library-states": body = LibraryStatesShot(shot); break;
                    default:
                        Fail(shot, "unknown kind '" + shot.kind + "'");
                        continue;
                }
                yield return Guard(WithSequence(shot, body), shot);
            }

            _active = null;
            Time.captureDeltaTime = _previousDelta;
            AudioListener.volume = _previousVolume;
            try
            {
                RunReport report = TrySaveReport();
                Log("done: " + _reports.Count(r => r.ok) + " ok, " + _reports.Count(r => !r.ok) + " failed");
                _onDone?.Invoke(report);
            }
            finally
            {
                UnityEngine.Object.Destroy(_host);
            }
        }

        private IEnumerator Setup()
        {
            if (!string.IsNullOrEmpty(_request.theme) && Sekai.UiThemes.Find(_request.theme) == null)
            {
                throw new InvalidOperationException("No theme is called " + _request.theme + ".");
            }

            if (!string.IsNullOrEmpty(_request.language) && OpenSekai.Shared.Localization.Languages.Find(_request.language) == null)
            {
                throw new InvalidOperationException("No language has the code " + _request.language + ".");
            }

            yield return WaitForLibrary();
            bool themed = !string.IsNullOrEmpty(_request.theme);
            bool translated = !string.IsNullOrEmpty(_request.language);
            if (!themed && !translated) yield break;
            // Held for the whole run, lives included; the pages built so far are built again in them.
            if (themed) UiThemeCatalog.Pin(_request.theme);
            if (translated) OpenSekai.Shared.Localization.LocalizationStartup.Pin(_request.language);
            HomeScreen.Current.Rebuild();
            yield return null;
            yield return null;
            yield return WaitForLibrary();
            if (themed) Log("theme " + _request.theme);
            if (translated) Log("language " + _request.language);
        }

        /// <summary>Runs <paramref name="body"/> with its nested steps; an exception ends it and goes to <paramref name="failed"/>.</summary>
        private static IEnumerator Protected(IEnumerator body, Action<Exception> failed)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(body);
            while (stack.Count > 0)
            {
                IEnumerator top = stack.Peek();
                bool moved;
                try
                {
                    moved = top.MoveNext();
                }
                catch (Exception exception)
                {
                    failed(exception);
                    yield break;
                }
                if (!moved)
                {
                    stack.Pop();
                    continue;
                }
                if (top.Current is IEnumerator nested) stack.Push(nested);
                else yield return top.Current;
            }
        }

        /// <summary>
        /// Deletes a shot's scratch folder from a finally: a folder that will not go is logged, and never
        /// replaces the error the shot itself failed with (X-H7).
        /// </summary>
        private static void DeleteTemporary(string root)
        {
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Log("could not delete " + root + ": " + exception.Message);
            }
        }

        private void DeletePreviewStore()
        {
            if (_previewStoreRoot == null) return;
            try { if (Directory.Exists(_previewStoreRoot)) Directory.Delete(_previewStoreRoot, true); }
            catch (IOException e) { Debug.LogWarning("Temporary preview pack: " + e.Message); }
            catch (UnauthorizedAccessException e) { Debug.LogWarning("Temporary preview pack: " + e.Message); }
            _previewStoreRoot = null;
        }

        /// <summary>The report as written; still the report, with the failure logged, when it cannot be written.</summary>
        private RunReport TrySaveReport()
        {
            try
            {
                return SaveReport();
            }
            catch (Exception error)
            {
                // Any failure, a bad path or a report that will not serialize included: the run still ends and
                // the waiting session still gets the report in memory (R-H-g4).
                Debug.LogError("[Screenshots] Could not write report.json: " + error);
                return Report();
            }
        }

        private RunReport SaveReport()
        {
            RunReport report = Report();
            Directory.CreateDirectory(_request.outDir);
            File.WriteAllText(Path.Combine(_request.outDir, "report.json"), JsonConvert.SerializeObject(report, Formatting.Indented));
            return report;
        }

        private RunReport Report()
        {
            var report = new RunReport
            {
                outDir = _request.outDir,
                width = _request.width,
                height = _request.height,
                sampleLibrary = _sampleLibraryReady,
                screenWidth = Screen.width,
                screenHeight = Screen.height,
                editorPreviewId = _request.editorPreview?.id,
                materialPackDigest = _previewDigest,
                shots = _reports
            };
            return report;
        }

        /// <summary>Runs one shot; an exception fails that shot and puts the game back on the library.</summary>
        private IEnumerator Guard(IEnumerator body, Shot shot)
        {
            var stack = _stack;
            stack.Push(body);
            while (stack.Count > 0)
            {
                IEnumerator top = stack.Peek();
                bool moved;
                try
                {
                    moved = top.MoveNext();
                }
                catch (Exception exception)
                {
                    if (_sequence != null) EndSequence(exception.Message);
                    else Fail(shot, exception.Message);
                    DisposeStack();
                    Debug.LogException(exception);
                    break;
                }
                if (!moved)
                {
                    stack.Pop();
                    continue;
                }
                if (top.Current is IEnumerator nested)
                {
                    stack.Push(nested);
                }
                else
                {
                    yield return top.Current;
                }
            }

            // Leaving a live that will not end fails no shot already taken, and the run still ends (R-H-g4).
            yield return Protected(LeaveLive(), Debug.LogException);
            DeletePreviewStore();
            StopMotionClock();
            Time.captureDeltaTime = _previousDelta;
        }

        // ---------------------------------------------------------------- library pages

        private IEnumerator LibraryShot(Shot shot, string panel)
        {
            yield return WaitForLibrary();
            LibraryScreen screen = UnityEngine.Object.FindFirstObjectByType<LibraryScreen>();
            LibrarySettingsPanel settings = screen.GetComponentInChildren<LibrarySettingsPanel>(true);
            ResultPage resultPage = UnityEngine.Object.FindFirstObjectByType<ResultPage>(FindObjectsInactive.Include);
            LibraryActionsPanel actionsPanel = UnityEngine.Object.FindFirstObjectByType<LibraryActionsPanel>(FindObjectsInactive.Include);
            LibraryLoadingOverlay loading = UnityEngine.Object.FindFirstObjectByType<LibraryLoadingOverlay>(FindObjectsInactive.Include);
            settings?.Hide();
            resultPage?.Hide();
            actionsPanel?.Hide();
            loading?.Hide();
            object view = screen.GetType().GetField("_view", ANY)?.GetValue(screen);
            object presenter = screen.GetType().GetField("_presenter", ANY)?.GetValue(screen);
            SongPackageItem selected = view?.GetType().GetField("_selected", ANY)?.GetValue(view) as SongPackageItem;

            string detail = null;
            if (panel == "settings" || panel == "settings-trace")
            {
                ((LibraryView)view).ShowSettings();
                settings = screen.GetComponentInChildren<LibrarySettingsPanel>(true);
                // The panel reopens on the tab last used; the shot always starts from the first.
                settings.SelectTab(default);
                if (panel == "settings-trace")
                {
                    GameObject trace = settings.transform.GetComponentsInChildren<Transform>(true)
                        .Select(t => t.gameObject).FirstOrDefault(g => g.name == "TracePanel");
                    if (trace == null) throw new InvalidOperationException("TracePanel not found under the settings panel.");
                    trace.SetActive(true);
                    trace.transform.SetAsLastSibling();
                }
            }
            else if (panel == "result")
            {
                ResultSample sample = shot.result ?? ResultSample.Preset("default");
                // Played from the selected package, so the page shows its jacket like a real run.
                screen.ShowResult(ToResult(sample, selected?.Entry?.RootDirectory, selected?.Entry?.Manifest?.title));
                resultPage = screen.GetComponentInChildren<ResultPage>(true);
                detail = string.IsNullOrEmpty(sample.settlement)
                    ? sample.kind + " " + sample.score + " " + sample.rank
                    : sample.settlement;
            }

            else if (panel == "actions" || panel == "actions-armed")
            {
                if (presenter == null || selected == null) throw new InvalidOperationException("No package is selected.");
                presenter.GetType().GetMethod("OpenActionsForSelected", ANY).Invoke(presenter, null);
                actionsPanel = screen.GetComponentInChildren<LibraryActionsPanel>(true);
                if (panel == "actions-armed")
                {
                    // The first tap on 删除曲包 only arms it.
                    actionsPanel.GetType().GetMethod("OnDeleteClicked", ANY).Invoke(actionsPanel, null);
                }
                detail = selected.Entry?.RootDirectory;
            }
            else if (panel == "loading")
            {
                if (view == null || selected == null) throw new InvalidOperationException("No package is selected.");
                view.GetType().GetMethod("ShowLoading", ANY)
                    .Invoke(view, new object[] { selected.Entry.Manifest?.title ?? "Loading", selected.Entry.RootDirectory });
                view.GetType().GetMethod("SetLoadingMessage", ANY).Invoke(view, new object[] { "正在读取谱面…" });
                detail = selected.Entry?.RootDirectory;
            }

            // Two frames for layout and TextMeshPro to settle, then long enough for the panel's
            // opening motion to finish and the jacket to decode.
            yield return null;
            yield return null;
            bool timedResult = panel == "result" && (shot.to.HasValue || shot.times?.Count > 0);
            if (timedResult)
            {
                yield return WaitUntil(() => resultPage.CaptureCrestsReady && !((LibraryView)view).IsPanelArtworkPending,
                    "result artwork and crests");
                resultPage.PrepareCapture();
            }
            else yield return new WaitForSecondsRealtime(1.1f);
            bool noTimingPage = false;
            if (panel == "result" && shot.result != null && shot.result.timing)
            {
                if (resultPage.HasTimingPage)
                {
                    // 延迟统计, as a swipe leaves it once its bars have grown.
                    resultPage.ShowPage(ResultPage.TIMING_PAGE, false);
                    yield return null;
                    yield return null;
                }
                else
                {
                    // Auto, load-error and sample-free results have no 延迟统计 page. Report the shot
                    // instead of skipping silently, and still fall through to the cleanup below.
                    noTimingPage = true;
                    Fail(shot, "this result has no 延迟统计 page (auto, load error or no timing samples)");
                }
            }
            if (noTimingPage)
            {
                // Nothing to draw; the cleanup below still runs.
            }
            else if (panel == "result" && shot.to.HasValue)
            {
                try { yield return DrawSequence(shot, resultPage.SeekCapture); }
                finally { resultPage.ResumeCaptureBadge(); }
            }
            else if (panel == "result" && shot.times != null && shot.times.Count > 0)
            {
                // Frames of the result page's opening, each drawn at its time on the page's timeline.
                foreach (float time in shot.times)
                {
                    float? previousHeld = MedalClock.Held;
                    try
                    {
                        MedalClock.Held = time;
                        resultPage.SeekCapture(time);
                        yield return null;
                        yield return Capture(shot, FileStem(shot, time), detail, null);
                    }
                    finally
                    {
                        resultPage.ResumeCaptureBadge();
                        MedalClock.Held = previousHeld;
                    }
                }
            }
            else
            {
                // The result page's opening runs longer than the wait; show where it settles.
                if (panel == "result") resultPage.Skip();
                yield return null;
                yield return Capture(shot, FileStem(shot, null), detail, null);
                if (panel == "settings")
                {
                    // The other tabs, one file each: settings-timing, settings-display and so on.
                    foreach (LibrarySettingsPanel.SettingsTab tab in Enum.GetValues(typeof(LibrarySettingsPanel.SettingsTab)))
                    {
                        if (tab == default(LibrarySettingsPanel.SettingsTab)) continue;
                        settings.SelectTab(tab);
                        yield return new WaitForSecondsRealtime(0.3f);
                        yield return Capture(shot, FileStem(shot, null) + "-" + tab.ToString().ToLowerInvariant(), "settings, " + tab, null);
                    }
                    settings.SelectTab(default);
                }
            }

            settings?.Hide();
            resultPage?.Hide();
            actionsPanel?.Hide();
            if (panel == "loading")
            {
                view?.GetType().GetMethod("HideLoading", ANY)?.Invoke(view, null);
            }
        }

        /// <param name="title">The selected package's title; the sample's own when there is none.</param>
        internal static PlayResult ToResult(ResultSample sample, string packageDirectory = null, string title = null)
        {
            packageDirectory = packageDirectory ?? string.Empty;
            title = string.IsNullOrWhiteSpace(title) ? sample.title : title;
            Enum.TryParse(sample.kind, true, out PlayResultKind kind);
            if (kind == PlayResultKind.LoadError)
            {
                return PlayResult.FromLoadError(title, sample.auto, packageDirectory, sample.message);
            }

            if (Enum.TryParse(sample.settlement, true, out SettlementExample example))
            {
                // The backend's sample run, moved onto the selected package so the page shows its jacket.
                // Each opening is a new sample run. Reusing a play id suppresses the tier upgrade and unlock card.
                PlayResult played = SettlementSamples.Create(example, Guid.NewGuid().ToString("N"));
                var counts = new LiveScore
                {
                    totalScore = played.Score, rank = played.Rank, maxCombo = played.MaxCombo,
                    totalComboCount = played.TotalCombo, perfectCount = played.Perfect, greatCount = played.Great,
                    goodCount = played.Good, badCount = played.Bad, missCount = played.Miss,
                    autoCount = played.AutoCount, life = played.Life,
                    flickCount = played.WrongFlicks, flickJudgments = played.FlickNotes
                };
                return new PlayResult(played.Kind, played.IsAuto, packageDirectory, title, played.PlayLevel, counts,
                    settlement: played.Settlement, difficulty: played.Difficulty).WithTiming(played.Timing);
            }
            Enum.TryParse(sample.rank, true, out ScoreRank rank);
            var score = new LiveScore
            {
                totalScore = sample.score,
                rank = rank,
                maxCombo = sample.maxCombo,
                totalComboCount = sample.totalCombo,
                perfectCount = sample.perfect,
                greatCount = sample.great,
                goodCount = sample.good,
                badCount = sample.bad,
                missCount = sample.miss,
                autoCount = sample.auto ? sample.totalCombo : 0,
                life = sample.life
            };
            return new PlayResult(kind, sample.auto, packageDirectory, title, sample.playLevel, score);
        }

        /// <summary>
        /// The real way back from a run: start a live, retire from it once it plays, and capture
        /// the library as it comes back with the result card up. Unlike the "result" shot the page
        /// is rebuilt from scratch here, so the card opens before the jacket has been decoded.
        /// </summary>
        private IEnumerator ReturnShot(Shot shot)
        {
            yield return StartLive(shot, false, null);
            SoloLiveController controller = null;
            yield return WaitUntil(() => (controller = UnityEngine.Object.FindFirstObjectByType<SoloLiveController>()) != null
                && controller.JustPlayingState, "the live to start");
            controller.OnRetireByMySelf();
            yield return WaitForLibrary();
            yield return new WaitForSecondsRealtime(1.5f);
            yield return Capture(shot, FileStem(shot, null), "returned from a retired live", null);
        }

        // ---------------------------------------------------------------- home page and splash

        /// <summary>Intro times taken when a request names none: lanes, fall, hit, morph, orbit, wordmark, flight, home.</summary>
        private static readonly float[] _defaultIntroTimes = { 0.45f, 0.95f, 1.12f, 1.45f, 1.9f, 2.6f, 3.5f, 4.4f };

        /// <summary>
        /// The splash and the home page are one seekable timeline with the backdrop's drift frozen
        /// at the same time, so these frames are reproducible like live frames. The home page is
        /// that timeline's last frame.
        /// </summary>
        private IEnumerator HomeShot(Shot shot, bool intro)
        {
            yield return WaitForLibrary();
            HomeScreen home = HomeScreen.Current;
            if (home == null)
            {
                throw new InvalidOperationException("The Library scene has no home page.");
            }

            float[] times = intro
                ? (shot.times != null && shot.times.Count > 0 ? shot.times.ToArray() : _defaultIntroTimes)
                : new[] { HomeScreen.IntroLength };
            home.SeekIntro(shot.to.HasValue ? (float)shot.from.Value : times[0]);
            // The emblem is drawn on worker threads and the jackets load from disk; let both land.
            yield return WaitUntil(() => home.IsBrandReady, "the brand emblem");
            if (shot.to.HasValue)
            {
                yield return DrawSequence(shot, home.SeekIntro);
                home.ShowLibraryImmediately();
                yield break;
            }
            yield return new WaitForSecondsRealtime(1.2f);

            foreach (float time in times)
            {
                home.SeekIntro(time);
                yield return null;
                yield return null;
                string stem = intro ? FileStem(shot, time) : FileStem(shot, null);
                yield return Capture(shot, stem, intro ? "intro +" + time.ToString("0.000") + "s" : "home page", null, intro ? time : (float?)null);
            }

            home.ShowLibraryImmediately();
        }

        /// <summary>
        /// The library card growing over the page (two held frames), then the real round trip
        /// through the calls a tap and the back button make: the library once it is up, and the
        /// home page once it has taken back over.
        /// </summary>
        private IEnumerator HandoffShot(Shot shot)
        {
            yield return WaitForLibrary();
            HomeScreen home = HomeScreen.Current;
            LibraryScreen library = UnityEngine.Object.FindFirstObjectByType<LibraryScreen>();
            if (home == null || library == null)
            {
                throw new InvalidOperationException("The Library scene has no home page.");
            }

            home.SeekIntro(HomeScreen.IntroLength);
            yield return WaitUntil(() => home.IsBrandReady, "the brand emblem");
            yield return new WaitForSecondsRealtime(1.2f);
            foreach (float amount in new[] { 0.35f, 0.7f })
            {
                home.SeekHandoff(amount);
                yield return null;
                yield return null;
                yield return Capture(shot, FileStem(shot, amount), "library card grown " + amount.ToString("0.00"), null, amount);
            }

            home.ShowHomeImmediately();
            yield return null;
            home.EnterLibrary();
            yield return WaitUntil(() => library.IsPresented && !home.IsHomeShown, "the library after the hand-over");
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Capture(shot, FileStem(shot, null) + "-library", "after tapping the library card", null);

            home.ReturnHome();
            yield return WaitUntil(() => home.IsHomeShown && !library.IsPresented, "the home page after back");
            yield return new WaitForSecondsRealtime(1f);
            yield return Capture(shot, FileStem(shot, null) + "-home", "after the library's back button", null);
            home.ShowLibraryImmediately();
        }

        /// <summary>The home page's 关于 card, then the hint a tap on an unbuilt part (服务器) shows.</summary>
        private IEnumerator AboutShot(Shot shot)
        {
            yield return WaitForLibrary();
            HomeScreen home = HomeScreen.Current;
            if (home == null)
            {
                throw new InvalidOperationException("The Library scene has no home page.");
            }

            home.SeekIntro(HomeScreen.IntroLength);
            yield return WaitUntil(() => home.IsBrandReady, "the brand emblem");
            yield return new WaitForSecondsRealtime(1.2f);
            typeof(HomeScreen).GetMethod("OpenAbout", ANY).Invoke(home, null);
            yield return new WaitForSecondsRealtime(0.6f);
            yield return Capture(shot, FileStem(shot, null), "about card", null);

            home.ShowHomeImmediately();
            typeof(HomeScreen).GetMethod("ShowComingSoon", ANY).Invoke(home, new object[] { "资源包" });
            yield return new WaitForSecondsRealtime(0.5f);
            yield return Capture(shot, FileStem(shot, null) + "-soon", "coming-soon hint", null);
            home.ShowLibraryImmediately();
        }

        /// <summary>
        /// The server part: the server card growing over the home page (two held frames), the
        /// real tap into the server list, the 添加服务器 card, then UntitledCharts (from the live
        /// server, so these frames need the network; the sample server in a sample workspace): its level home page, the advanced search,
        /// every level, and the first level's page with each of its three tabs. Last, back out
        /// to the home page the way the back button goes.
        /// </summary>
        private IEnumerator ServerShot(Shot shot)
        {
            yield return WaitForLibrary();
            HomeScreen home = HomeScreen.Current;
            if (home == null)
            {
                throw new InvalidOperationException("The Library scene has no home page.");
            }

            string stem = FileStem(shot, null);
            home.SeekIntro(HomeScreen.IntroLength);
            yield return WaitUntil(() => home.IsBrandReady, "the brand emblem");
            yield return new WaitForSecondsRealtime(1.2f);
            foreach (float amount in new[] { 0.35f, 0.7f })
            {
                home.SeekServerHandoff(amount);
                yield return null;
                yield return null;
                yield return Capture(shot, FileStem(shot, amount), "server card grown " + amount.ToString("0.00"), null, amount);
            }

            home.ShowHomeImmediately();
            yield return null;
            home.EnterServer();
            yield return WaitUntil(() => home.IsServerShown, "the server list after the hand-over");
            yield return new WaitForSecondsRealtime(1f);
            // Whatever the player has copied is not offered over the shots.
            if (home.Clipboard != null && home.Clipboard.Prompt != null) home.Clipboard.Prompt.Close();
            yield return null;
            yield return Capture(shot, stem + "-list", "server list", null);

            ServerScreen screen = UnityEngine.Object.FindFirstObjectByType<ServerScreen>();
            if (screen == null || !(screen.Top is ServerListPage list))
            {
                throw new InvalidOperationException("The server part did not open on its list.");
            }

            list.OpenAddPanel();
            yield return new WaitForSecondsRealtime(0.6f);
            yield return Capture(shot, stem + "-add", "add server card", null);
            list.CloseAddPanel();

            // A stand-in link: the shot never shows what the player has copied.
            Func<string> read = ClipboardImport.Read;
            ClipboardImport.Read = () => "https://charts.example/levels/screenshot-level";
            try
            {
                list.OpenPasteLink();
            }
            finally
            {
                ClipboardImport.Read = read;
            }

            yield return new WaitForSecondsRealtime(0.6f);
            yield return Capture(shot, stem + "-paste-link", "paste chart link card", null);
            list.PasteLink.Close();

            // Opened directly, not added: a screenshot run never changes the player's server list.
            // A sample workspace shows its own stand-in server instead of a live one.
            string serverName = SampleLibrary.IsWorkspace ? SampleServer.NAME : "UntitledCharts";
            string serverUrl = SampleLibrary.IsWorkspace ? SampleServer.BASE_URL : "https://untitledcharts.com";
            // Nor counts a day toward the player's support hint: the visits go to a scratch file that already holds four
            // earlier days, so this opening is the fifth and shows the hint as a player would see it.
            string visits = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenSekai-Visits-" + Guid.NewGuid().ToString("N"));
            var hints = new OpenSekai.App.Server.ServerSupportHints(visits);
            for (int day = 4; day >= 1; day--)
            {
                hints.RecordVisit(serverUrl, DateTime.Today.AddDays(-day), false);
            }

            screen.SupportHints = hints;
            screen.OpenServer(new OpenSekai.App.Server.ServerEntry(
                "screenshots-server", OpenSekai.App.Server.ServerKind.Sonolus, serverName, serverUrl));
            screen.SupportHints = null;
            float opened = Time.realtimeSinceStartup;
            yield return new WaitForSecondsRealtime(1.2f);
            yield return Capture(shot, stem + "-sonolus-support-hint", "support hint on the fifth day (shown only if the setting is on)", null);
            if (System.IO.Directory.Exists(visits)) System.IO.Directory.Delete(visits, true);

            SonolusBrowsePage browse = null;
            // Not in the server list, so it has no kept card: like a server saved by an older version, its first visit
            // reads the card once, beside the sections.
            yield return WaitUntil(() => (browse = screen.Top as SonolusBrowsePage) != null && browse.IsHomeReady && !browse.IsWaitingForServerInfo,
                "the " + serverName + " sections and its card");
            // The hint stays 9 seconds; the home page is taken without it.
            while (Time.realtimeSinceStartup < opened + 10f) yield return null;
            yield return new WaitForSecondsRealtime(3f);
            yield return Capture(shot, stem + "-sonolus-home", serverName + " level home page", null);

            browse.OpenAdvancedSearch();
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Capture(shot, stem + "-sonolus-search", "advanced search", null);
            browse.CloseAdvancedSearch();

            // A server without settings answers with a toast; one whose card could not be read asks for it again.
            browse.OpenServerSettings();
            yield return WaitUntil(() => !browse.IsWaitingForServerInfo, "the " + serverName + " card");
            if (browse.IsServerSettingsOpen)
            {
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Capture(shot, stem + "-sonolus-settings", "server settings", null);
                browse.CloseServerSettings();
            }

            browse.OpenAnnouncements();
            SonolusAnnouncementsPage announcements = null;
            yield return WaitUntil(() => (announcements = screen.Top as SonolusAnnouncementsPage) != null && announcements.IsLoaded,
                "the announcements");
            yield return new WaitForSecondsRealtime(1f);
            yield return Capture(shot, stem + "-sonolus-announcements", "announcements, the server's card", null);
            if (announcements.EntryCount > 1)
            {
                announcements.Select(1);
                yield return WaitUntil(() => announcements.IsLoaded, "the first announcement");
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Capture(shot, stem + "-sonolus-announcement", "the first announcement", null);
            }

            screen.Back();
            yield return new WaitForSecondsRealtime(0.8f);

            browse.ShowAllLevels();
            yield return WaitUntil(() => browse.IsListReady, "every level");
            yield return new WaitForSecondsRealtime(3f);
            yield return Capture(shot, stem + "-sonolus-all", "every level", null);

            SonolusLevel first = browse.FirstLevel;
            screen.OpenLevel(browse.Session, first);
            SonolusLevelPage level = null;
            yield return WaitUntil(() => (level = screen.Top as SonolusLevelPage) != null && level.HasDetails, "the level details");
            yield return new WaitForSecondsRealtime(2.5f);
            yield return Capture(shot, stem + "-level", "level page, description", null);
            string[] tabs = { null, "community", "leaderboard" };
            for (int tab = 1; tab < 3; tab++)
            {
                level.ShowTab(tab);
                int current = tab;
                yield return WaitUntil(() => level.IsTabLoaded, "the level page's " + tabs[current] + " tab");
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Capture(shot, stem + "-level-" + tabs[tab], "level page, " + tabs[tab], null);
            }

            while (screen.TryHandleBack())
            {
                yield return new WaitForSecondsRealtime(0.5f);
            }

            screen.Back();
            yield return WaitUntil(() => home.IsHomeShown && !home.IsServerShown, "the home page after back");
            yield return new WaitForSecondsRealtime(1f);
            yield return Capture(shot, stem + "-home", "after the server list's back button", null);
            home.ShowLibraryImmediately();
        }

        /// <summary>
        /// The resource pack part, read-only: the 资源包 card growing over the home page, the
        /// overview, the first installed pack and a preview of its first group, three category
        /// pages, the main group choices and the built-in note skin, then back to the home page. It
        /// never saves: whatever packs the editor's data folder holds are what the frames show.
        /// </summary>
        private IEnumerator PacksShot(Shot shot)
        {
            yield return WaitForLibrary();
            HomeScreen home = HomeScreen.Current;
            if (home == null)
            {
                throw new InvalidOperationException("The Library scene has no home page.");
            }

            string stem = FileStem(shot, null);
            home.SeekIntro(HomeScreen.IntroLength);
            yield return WaitUntil(() => home.IsBrandReady, "the brand emblem");
            yield return new WaitForSecondsRealtime(1.2f);
            foreach (float amount in new[] { 0.35f, 0.7f })
            {
                home.SeekPacksHandoff(amount);
                yield return null;
                yield return null;
                yield return Capture(shot, FileStem(shot, amount), "packs card grown " + amount.ToString("0.00"), null, amount);
            }

            home.ShowHomeImmediately();
            yield return null;
            home.EnterPacks();
            yield return WaitUntil(() => home.IsPacksShown, "the resource pack overview after the hand-over");
            yield return new WaitForSecondsRealtime(1.4f);
            yield return Capture(shot, stem + "-overview", "resource pack overview", null);

            PackScreen screen = UnityEngine.Object.FindFirstObjectByType<PackScreen>();
            if (screen == null || !(screen.Top is PackOverviewPage))
            {
                throw new InvalidOperationException("The resource pack part did not open on its overview.");
            }

            var installed = screen.State?.Installed ?? new List<OpenSekai.MaterialPacks.InstalledMaterialPack>();
            OpenSekai.MaterialPacks.InstalledMaterialPack pack = installed
                .OrderByDescending(p => p.Groups.Count).ThenBy(p => p.PackId).FirstOrDefault(p => p.Groups.Any(g => g.Category != "audio"))
                ?? installed.FirstOrDefault();
            if (pack != null)
            {
                screen.OpenPack(pack);
                yield return new WaitForSecondsRealtime(1f);
                yield return Capture(shot, stem + "-detail", "pack " + pack.PackId, null);
                screen.Preview.OpenGroup(pack, pack.Groups[0]);
                yield return new WaitForSecondsRealtime(2f);
                yield return Capture(shot, stem + "-preview", "preview of " + pack.Groups[0].Id, null);
                screen.Preview.Close();
                screen.Back();
                yield return new WaitForSecondsRealtime(0.8f);
            }

            foreach (string category in new[] { "audio", "notes", "hud", "resultFx" })
            {
                screen.OpenCategory(category);
                yield return new WaitForSecondsRealtime(1f);
                yield return Capture(shot, stem + "-category-" + category, category + " category", null);
                if (category == "notes" && screen.Top is PackCategoryPage)
                {
                    screen.Preview.OpenBuiltin("notes", 2);
                    yield return new WaitForSecondsRealtime(1f);
                    yield return Capture(shot, stem + "-builtin", "built-in note skin 2", null);
                    screen.Preview.Close();
                }

                screen.Back();
                yield return new WaitForSecondsRealtime(0.8f);
            }

            screen.Back();
            yield return WaitUntil(() => home.IsHomeShown && !home.IsPacksShown, "the home page after back");
            yield return new WaitForSecondsRealtime(1f);
            yield return Capture(shot, stem + "-home", "after the overview's back button", null);
            home.ShowLibraryImmediately();
        }

        // ---------------------------------------------------------------- live and info page

        private IEnumerator LiveShot(Shot shot, bool infoPage)
        {
            float frame = CaptureStep(shot);

            StartMotionClock(frame);
            yield return StartLive(shot, infoPage, null);
            SoloLiveController controller = null;
            OpenSekai.NextSekai.Live.NextSekaiLiveController stage = null;
            yield return WaitUntil(() => (controller = UnityEngine.Object.FindFirstObjectByType<SoloLiveController>()) != null
                || (stage = UnityEngine.Object.FindFirstObjectByType<OpenSekai.NextSekai.Live.NextSekaiLiveController>()) != null,
                "the live controller");
            if (stage != null)
            {
                if (infoPage) throw new InvalidOperationException("Info-page shots of a Next SEKAI live are not supported.");
                yield return StageShot(shot, stage, frame);
                yield break;
            }

            if (infoPage)
            {
                // The page starts in the same step that starts the live clock.
                yield return WaitUntil(() => { KeepMusicOff(controller); return controller.CapturePhase != BaseLiveController.MusicPhase.NotStarted; }, "the info page");
                yield return new WaitForEndOfFrame();
                if (shot.to.HasValue)
                {
                    yield return CaptureLiveOffsets(shot, controller, true);
                    yield break;
                }
                int startFrame = Time.frameCount;
                foreach (float offset in CaptureTimes(shot, 1.5f))
                {
                    int target = startFrame + Mathf.RoundToInt(offset / frame);
                    while (Time.frameCount < target)
                    {
                        yield return new WaitForEndOfFrame();
                        KeepMusicOff(controller);
                    }
                    float actual = (Time.frameCount - startFrame) * frame;
                    string note = controller.JustPlayingState
                        ? "the live had already started (the editor ran below ~37 fps real time); the HUD may be fading in"
                        : null;
                    CaptureFrame(shot, FileStem(shot, offset), "info +" + actual.ToString("0.000") + "s", note, actual);
                }
                yield break;
            }

            yield return StartLiveClock(controller);
            long startMs = controller.CaptureTimeMs;
            double frameMs = 1000d * frame;
            foreach (double seconds in CaptureTimes(shot, 30f))
            {
                long targetMs = (long)Math.Round(seconds * 1000d);
                if (shot.to.HasValue && targetMs < startMs)
                    throw new InvalidOperationException("Range begins before the playable clock at " + startMs + " ms.");
                long leadMs = (long)Math.Round(Mathf.Max(0f, shot.lead) * 1000d);
                long playFromMs = Math.Max(targetMs - leadMs, controller.CaptureTimeMs);
                string note = targetMs < startMs
                    ? "the live starts at " + (startMs / 1000d).ToString("0.000") + " s (first note minus the lead-in); this is its first frame"
                    : null;
                int frameIndex = 0;
                while (true)
                {
                    if (controller == null || controller.CaptureFinished)
                    {
                        throw new InvalidOperationException("The chart was over before " + seconds + " s (every note was done at "
                            + (controller.CaptureTimeMs / 1000d).ToString("0.000") + " s). Use kind \"finish\" for the end of a live.");
                    }
                    long now = controller.CaptureTimeMs;
                    if (now >= targetMs)
                    {
                        break;
                    }
                    // Fast-forward to exactly lead seconds before the target, then step at fps, so the
                    // frames that matter are the same whatever the live's start point was.
                    long next = targetMs;
                    if (_sequence == null || _sequence.frames == 0)
                    {
                        next = now < playFromMs
                            ? Math.Min(now + (long)(FAST_FORWARD_STEP * 1000f), playFromMs)
                            : Math.Min(targetMs, Math.Max(now + 1, playFromMs + (long)Math.Round(++frameIndex * frameMs)));
                    }
                    yield return Step(controller, next - now);
                }
                long captured = controller.CaptureTimeMs;
                CaptureFrame(shot, FileStem(shot, (float)seconds), "music " + (captured / 1000d).ToString("0.000") + "s", note, captured / 1000f);
            }
        }

        private static IEnumerator StartLiveClock(SoloLiveController controller)
        {
            yield return WaitUntil(() => controller.CapturePhase != BaseLiveController.MusicPhase.NotStarted, "the live clock to start");
            // The controller waits a short, real-time interval before enabling gameplay. Park its
            // clock before that interval can move the first simulation frame by a variable amount.
            TakeClock(controller);
            controller.CaptureTimeMs = controller.TimelineStartMs;
            LiveMotion.CaptureSongSeconds = controller.CaptureTimeMs / 1000f;
            yield return WaitUntil(() => controller.JustPlayingState, "the live to start");
            yield return new WaitForEndOfFrame();
        }

        /// <summary>
        /// Advances the live by one frame of <paramref name="stepMs"/>: the next frame's Update sees the
        /// clock moved by that much and every scaled-time animation moved by the same amount.
        /// </summary>
        private static IEnumerator Step(SoloLiveController controller, long stepMs)
        {
            stepMs = Math.Max(1L, stepMs);
            Time.captureDeltaTime = stepMs / 1000f;
            controller.CaptureTimeMs += stepMs;
            LiveMotion.CaptureSongSeconds = controller.CaptureTimeMs / 1000f;
            yield return new WaitForEndOfFrame();
            TakeClock(controller);
        }

        /// <summary>
        /// Stops the music and parks the controller's clock: with the phase at NotStarted its
        /// UpdateMusicTime leaves the time alone, so the time set by <see cref="Step"/> is the time the
        /// frame is drawn and judged at.
        /// </summary>
        private static void TakeClock(SoloLiveController controller)
        {
            if (controller == null)
            {
                return;
            }
            KeepMusicOff(controller);
            controller.CapturePhase = BaseLiveController.MusicPhase.NotStarted;
        }

        private static readonly HashSet<ParticleSystem> _seededParticles = new HashSet<ParticleSystem>();

        /// <summary>
        /// Give ambient or play-on-awake systems a reproducible initial seed. Hit effect
        /// controllers assign their next burst seed when played, including on pool reuse.
        /// </summary>
        private static void SeedParticles()
        {
            foreach (ParticleSystem system in UnityEngine.Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (system == null || !_seededParticles.Add(system)) continue;
                uint hash = StableHash(system.transform);
                // Coplanar transparent emitters otherwise tie on depth and are ordered
                // by transient renderer IDs, even when every simulated particle matches.
                if (system.TryGetComponent<ParticleSystemRenderer>(out var renderer)
                    && system.GetComponentInParent<ParticleSystemController>(true) != null)
                    renderer.sortingFudge += (hash / (float)uint.MaxValue - 0.5f) * 0.001f;
                if (!system.useAutoRandomSeed) continue;
                bool playing = system.isPlaying;
                if (playing)
                {
                    system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                system.useAutoRandomSeed = false;
                system.randomSeed = hash;
                if (playing)
                {
                    system.Play(false);
                }
            }
        }

        private static uint StableHash(Transform transform)
        {
            unchecked
            {
                uint hash = 2166136261;
                for (Transform t = transform; t != null; t = t.parent)
                {
                    foreach (char c in t.name)
                    {
                        hash = (hash ^ c) * 16777619;
                    }
                    hash = (hash ^ (uint)t.GetSiblingIndex()) * 16777619;
                }
                return hash;
            }
        }

        private static void StartMotionClock(float step)
        {
            Time.captureDeltaTime = step;
            LiveMotion.CaptureScheduler = _motionClock.Scheduler;
            // Replay the same sequence of bursts for each new live. Successive hits
            // still get different particles, including when a pooled emitter is reused.
            LiveMotion.CaptureParticleRandom = new System.Random(0x53454B41);
        }

        internal static void StopMotionClock()
        {
            if (LiveMotion.CaptureScheduler == _motionClock.Scheduler)
            {
                LiveMotion.CaptureScheduler = null;
                LiveMotion.CaptureParticleRandom = null;
                LiveMotion.CaptureSongSeconds = null;
                _motionClock.Reset();
                _seededParticles.Clear();
                Time.captureDeltaTime = 0f;
            }
            DisarmStageCapture();
        }

        bool IPlayerLoopItem.MoveNext()
        {
            if (_host == null)
            {
                return false;
            }
            if (LiveMotion.CaptureScheduler == _motionClock.Scheduler)
            {
                // Tick once after gameplay updates and before rendering the current frame.
                _motionClock.Update(Time.captureDeltaTime);
                SeedParticles();
            }
            return true;
        }

        /// <summary>The end of a live: fast-forward until every note is done, then count frames from there.</summary>
        private IEnumerator FinishShot(Shot shot)
        {
            float frame = CaptureStep(shot);

            StartMotionClock(FAST_FORWARD_STEP);
            yield return StartLive(shot, false, string.IsNullOrWhiteSpace(shot.finishAnimation) ? "allperfect" : shot.finishAnimation);
            SoloLiveController controller = null;
            yield return WaitUntil(() => (controller = UnityEngine.Object.FindFirstObjectByType<SoloLiveController>()) != null, "the live controller");
            yield return StartLiveClock(controller);
            float deadline = Time.realtimeSinceStartup + 600f;
            while (!controller.CaptureFinished)
            {
                if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("The live did not finish within 10 minutes.");
                yield return Step(controller, (long)(FAST_FORWARD_STEP * 1000f));
            }
            // From here on only scaled time matters: the result coroutine waits with WaitForSeconds.
            Time.captureDeltaTime = frame;
            if (shot.to.HasValue)
            {
                yield return CaptureLiveOffsets(shot, controller, false);
                yield break;
            }
            long endedAt = controller.CaptureTimeMs;
            int startFrame = Time.frameCount;
            foreach (float offset in CaptureTimes(shot, 2f))
            {
                int target = startFrame + Mathf.RoundToInt(offset / frame);
                while (Time.frameCount < target)
                {
                    yield return new WaitForEndOfFrame();
                }
                float actual = (Time.frameCount - startFrame) * frame;
                CaptureFrame(shot, FileStem(shot, offset), "finish +" + actual.ToString("0.000") + "s (last note done at "
                    + (endedAt / 1000d).ToString("0.000") + " s; the result animation starts at +1 s)", null, actual);
            }
        }

        private async UniTask<MaterialPackStore> PrepareEditorPreview(ShotRequest.EditorPackPreview preview)
        {
            _previewStoreRoot = NewPreviewStoreRoot();
            var store = new MaterialPackStore(_previewStoreRoot);
            var pack = await store.ImportAsync(Path.Combine(preview.Directory, "pack.zip"));
            if (pack.PackId != preview.packId) throw new InvalidDataException("Resource pack ID differs from the request.");
            var config = new OpenSekai.MaterialPacks.MaterialPackConfiguration();
            foreach (var item in preview.categories)
            {
                var selection = config.Get(item.Key);
                selection.Groups.AddRange(item.Value.Groups.Select(pack.GroupReference));
                foreach (var slot in item.Value.Overrides)
                    selection.Overrides.Add(slot.Key, slot.Value == null ? null : pack.GroupReference(slot.Value));
            }
            store.SaveConfiguration(config, store.List().Revision);
            _previewDigest = pack.Digest;
            return store;
        }

        private OpenSekai.Shared.Settings.PlaybackSettingsSnapshot PreviewSettings(float noteSpeed, float brightness)
        {
            var settings = new OpenSekai.Shared.Settings.LiveSettingsStore(Path.Combine(_previewStoreRoot, "settings.json"));
            var live = settings.Load();
            live.NoteSpeed = noteSpeed;
            live.Brightness = live.MovieBrightness = brightness;
            return settings.CaptureSnapshot();
        }

        private IEnumerator StartLive(Shot shot, bool infoPage, string finishAnimation)
        {
            yield return WaitForLibrary();
            string directory = ResolvePackage(shot.package);
            PlayStartResult result = null;
            Exception error = null;
            MaterialPackStore store = null;
            OpenSekai.Shared.Settings.PlaybackSettingsSnapshot settings = null;
            if (_request.editorPreview != null)
            {
                yield return PrepareEditorPreview(_request.editorPreview).ToCoroutine(s => store = s, e => error = e);
                if (error != null) throw new InvalidOperationException("Preview pack could not be prepared.", error);
                settings = PreviewSettings(_request.editorPreview.noteSpeed, _request.editorPreview.brightness);
            }
            else if (_request.playerPack != null)
            {
                yield return PreparePlayerPack(_request.playerPack).ToCoroutine(s => store = s, e => error = e);
                if (error != null) throw new InvalidOperationException("Player pack could not be prepared.", error);
                settings = PreviewSettings(_request.playerPack.noteSpeed, _request.playerPack.brightness);
            }
            // A chart the Next SEKAI engine plays goes to its own scene; its live takes these on its boot.
            ArmStageCapture(shot, infoPage);
            yield return PlayService.Instance
                .StartAsync(new PlayRequest(directory, true, SceneManager.Scene.Library), CancellationToken.None, null, store, settings)
                .ToCoroutine(r => result = r, e => error = e);
            if (error != null || result == null || !result.Started)
            {
                throw new InvalidOperationException("The live did not start: " + (error?.Message ?? result?.Message));
            }

            if ((_request.editorPreview != null || _request.playerPack != null) && result.MaterialPackDiagnostics.Count > 0)
                throw new InvalidDataException(string.Join(" / ", result.MaterialPackDiagnostics));
            if (_stageTaken || OpenSekai.NextSekai.Live.NextSekaiBoot.Peek() != null)
            {
                if (!string.IsNullOrWhiteSpace(shot.difficulty))
                    throw new InvalidOperationException("A Next SEKAI level has one difficulty; leave difficulty empty.");
                if (finishAnimation != null)
                    throw new InvalidOperationException("Finish shots of a Next SEKAI live are not supported.");
                Log("live (Next SEKAI): " + Path.GetFileName(directory));
                yield break;
            }
            FreeLiveBootData boot = UserDataManager.Instance.FreeLiveBootData;
            if (!string.IsNullOrWhiteSpace(shot.difficulty))
            {
                SetDifficulty(boot, shot.difficulty.Trim().ToLowerInvariant());
            }
            // The live shot has no use for the info page; the info shot needs it whatever the settings say.
            boot.LiveSettingData.CustomMusicScoreMusicInfoDisplayMode = infoPage
                ? LiveSettingData.MUSIC_INFO_DISPLAY_MODE_CUSTOM_SCORE
                : LiveSettingData.MUSIC_INFO_DISPLAY_MODE_SKIP;
            boot.MusicData.PlayStartEffectEnabled = infoPage;

            ApplySharedLiveOptions(shot, boot.LiveSettingData);
            if (finishAnimation != null)
            {
                boot.ResultAnimationPreviewOverride = ResultAnimation(finishAnimation);
            }
            Log((infoPage ? "info" : "live") + ": " + Path.GetFileName(directory) + " " + boot.MusicData.DifficultyString);
        }

        /// <summary>
        /// The views read these options from the shared settings, not from the boot's copy. Only the in-memory
        /// settings change; they are put back when the shot leaves the live.
        /// </summary>
        private void ApplySharedLiveOptions(Shot shot, LiveSettingData bootSettings)
        {
            int fakePerfect = shot.fakePerfect ? LiveSettingData.AUTO_FAKE_PERFECT_MODE_FAKE_PERFECT : LiveSettingData.AUTO_FAKE_PERFECT_MODE_AUTO;
            LiveSettingData shared = OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Load();
            if (!_settingsChanged)
            {
                _previousFakePerfect = shared.CustomMusicScoreAutoFakePerfectMode;
                _previousStage = (shared.StageScale, shared.StageOffsetX, shared.StageOffsetY);
                _settingsChanged = true;
            }
            shared.CustomMusicScoreAutoFakePerfectMode = fakePerfect;
            bootSettings.CustomMusicScoreAutoFakePerfectMode = fakePerfect;
            if (shot.stage != null)
            {
                if (shot.stage.Length != 3) throw new ArgumentException("stage takes [scale, offsetX, offsetY].");
                foreach (LiveSettingData target in new[] { shared, bootSettings })
                {
                    target.StageScale = shot.stage[0];
                    target.StageOffsetX = shot.stage[1];
                    target.StageOffsetY = shot.stage[2];
                }
            }
        }

        private static int ResultAnimation(string name)
        {
            switch (name.Trim().ToLowerInvariant())
            {
                case "none": return LiveSettingData.AUTO_RESULT_ANIMATION_NONE;
                case "allperfect": case "ap": return LiveSettingData.AUTO_RESULT_ANIMATION_ALL_PERFECT;
                case "fullcombo": case "fc": return LiveSettingData.AUTO_RESULT_ANIMATION_FULL_COMBO;
                case "clear": return LiveSettingData.AUTO_RESULT_ANIMATION_CLEAR;
                case "finish": case "lifezero": return LiveSettingData.AUTO_RESULT_ANIMATION_FINISH;
                default: throw new InvalidOperationException("Unknown finishAnimation '" + name + "' (allperfect, fullcombo, clear, finish, none).");
            }
        }

        private static void SetDifficulty(FreeLiveBootData boot, string difficulty)
        {
            if (!Enum.TryParse(difficulty, true, out MusicDifficulty value) || value == MusicDifficulty.none)
            {
                throw new InvalidOperationException("Unknown difficulty '" + difficulty + "' (easy, normal, hard, expert, master, append).");
            }
            LiveMusicData music = boot.MusicData;
            typeof(LiveMusicData).GetProperty(nameof(LiveMusicData.DifficultyEnum)).SetValue(music, value);
            typeof(LiveMusicData).GetProperty(nameof(LiveMusicData.DifficultyString)).SetValue(music, value.ToString());
            if (music.Difficulty != null)
            {
                music.Difficulty.musicDifficulty = value.ToString();
            }
        }

        /// <summary>Leaves the live, if one is up, and waits for the library page again.</summary>
        private IEnumerator LeaveLive()
        {
            var stageLive = UnityEngine.Object.FindFirstObjectByType<OpenSekai.NextSekai.Live.NextSekaiLiveController>();
            if (stageLive != null)
            {
                Time.captureDeltaTime = FAST_FORWARD_STEP;
                stageLive.CaptureQuit();
                PlayResultHandoff.Clear();
            }
            SoloLiveController controller = UnityEngine.Object.FindFirstObjectByType<SoloLiveController>();
            if (controller != null)
            {
                Time.captureDeltaTime = FAST_FORWARD_STEP;
                // A finished live waits for the rest of the music; skip it like the player can.
                if (controller.CaptureFinished) controller.SkipOutro();
                else controller.OnRetireByMySelf();
                // The retire publishes a result for the library; the screenshot run is not a session.
                PlayResultHandoff.Clear();
            }
            yield return WaitForLibrary();
            Time.captureDeltaTime = 0f;
            UnityEngine.Object.FindFirstObjectByType<ResultPage>(FindObjectsInactive.Include)?.Hide();
            RestoreLiveSettings();
        }

        private void RestoreLiveSettings()
        {
            if (_settingsChanged)
            {
                LiveSettingData shared = OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Load();
                shared.CustomMusicScoreAutoFakePerfectMode = _previousFakePerfect;
                (shared.StageScale, shared.StageOffsetX, shared.StageOffsetY) = _previousStage;
                _settingsChanged = false;
            }
        }

        /// <summary>The audio would move the clock in real time: stop it, the clock then runs on the frame time.</summary>
        private static void KeepMusicOff(SoloLiveController controller)
        {
            if (controller != null && controller.CapturePhase == BaseLiveController.MusicPhase.Playing)
            {
                SoundManager.Instance.StopIngame();
                controller.CapturePhase = BaseLiveController.MusicPhase.Ended;
            }
        }


        internal static string ResolvePackage(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                throw new InvalidOperationException("A live/info shot needs a package.");
            }
            if (Directory.Exists(query))
            {
                return Path.GetFullPath(query);
            }

            var candidates = new List<(string dir, string id, string title)>();
            foreach (SongPackageItem item in SongPackageManager.Shared.LoadItems())
            {
                if (item?.Entry?.RootDirectory != null)
                {
                    candidates.Add((item.Entry.RootDirectory, item.Entry.Manifest?.id, item.Entry.Manifest?.title));
                }
            }
            string fixtures = Path.GetFullPath(Path.Combine(Application.dataPath, "../Tools/fixtures"));
            if (Directory.Exists(fixtures))
            {
                foreach (string dir in Directory.GetDirectories(fixtures))
                {
                    if (File.Exists(Path.Combine(dir, "manifest.json")))
                    {
                        candidates.Add((dir, null, null));
                    }
                }
            }

            bool Is(string a) => string.Equals(a, query, StringComparison.OrdinalIgnoreCase);
            bool Has(string a) => a != null && a.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            var match = candidates.FirstOrDefault(c => Is(c.id) || Is(Path.GetFileName(c.dir)) || Is(c.title));
            if (match.dir == null) match = candidates.FirstOrDefault(c => Has(Path.GetFileName(c.dir)) || Has(c.title));
            if (match.dir == null)
            {
                throw new InvalidOperationException("No package matches '" + query + "'. Known: "
                    + string.Join(", ", candidates.Select(c => Path.GetFileName(c.dir))));
            }
            return match.dir;
        }

        // ---------------------------------------------------------------- shared

        private static IEnumerator WaitForLibrary()
        {
            return WaitUntil(() =>
            {
                LibraryScreen screen = UnityEngine.Object.FindFirstObjectByType<LibraryScreen>();
                if ((screen == null || !screen.IsPresented) && HomeScreen.Current != null && !PlayService.Instance.IsStarting)
                {
                    HomeScreen.Current.ShowLibraryImmediately();
                }

                return screen != null && screen.IsReady && screen.IsPresented && !PlayService.Instance.IsStarting
                    && SceneManager.Instance.CurrentScene == SceneManager.Scene.Library
                    && UnityEngine.Object.FindFirstObjectByType<SoloLiveController>() == null;
            }, "the library page");
        }

        private static IEnumerator WaitUntil(Func<bool> condition, string what)
        {
            float deadline = Time.realtimeSinceStartup + REAL_TIMEOUT;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    throw new TimeoutException("Timed out waiting for " + what + ".");
                }
                yield return null;
            }
        }

        private IEnumerator Capture(Shot shot, string stem, string detail, string note, float? time = null)
        {
            yield return new WaitForEndOfFrame();
            CaptureFrame(shot, stem, detail, note, time);
        }

        private void CaptureFrame(Shot shot, string stem, string detail, string note, float? time = null)
        {
            if (_sequence != null)
            {
                if (note != null) throw new InvalidOperationException(note);
                WriteSequenceFrame();
                return;
            }
            Texture2D texture = ScreenCapture.CaptureScreenshotAsTexture();
            string path = Path.Combine(_request.outDir, stem + ".png");
            byte[] png;
            int width = texture.width;
            int height = texture.height;
            // A write that fails still frees the frame: a 4K capture is about 33 MB (X-H3).
            try
            {
                png = texture.EncodeToPNG();
                WritePng(path, png);
            }
            finally
            {
                UnityEngine.Object.Destroy(texture);
            }

            var report = new ShotReport
            {
                ok = true,
                kind = shot.kind,
                file = Path.GetFileName(path),
                width = width,
                height = height,
                time = time,
                detail = detail,
                note = note
            };
            if (_sampleLibraryReady || string.Equals(shot.kind, "sample", StringComparison.OrdinalIgnoreCase) && SampleLibrary.IsWorkspace)
            {
                using var digest = SHA256.Create();
                report.sha256 = BitConverter.ToString(digest.ComputeHash(png)).Replace("-", string.Empty);
            }
            if (width != _request.width || height != _request.height)
            {
                report.note = (note == null ? string.Empty : note + "; ") + "captured at " + width + "x" + height
                    + " instead of " + _request.width + "x" + _request.height;
            }
            _reports.Add(report);
            Log("wrote " + report.file + " (" + report.width + "x" + report.height + ")" + (detail != null ? " " + detail : string.Empty)
                + (report.note != null ? " NOTE " + report.note : string.Empty));
        }

        private void Fail(Shot shot, string message)
        {
            _reports.Add(new ShotReport { ok = false, kind = shot.kind, file = FileStem(shot, null), note = message });
            Debug.LogError("[Screenshots] " + (shot.kind ?? "?") + " failed: " + message);
        }

        private static string FileStem(Shot shot, float? time)
        {
            string stem = string.IsNullOrWhiteSpace(shot.name) ? (shot.kind ?? "shot") : shot.name;
            if (time.HasValue)
            {
                stem += "_" + time.Value.ToString("000.000", System.Globalization.CultureInfo.InvariantCulture) + "s";
            }
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                stem = stem.Replace(c, '_');
            }
            return stem;
        }

        private static void Log(string message) => Debug.Log("[Screenshots] " + message);
    }

    [Serializable]
    internal sealed class RunReport
    {
        public string outDir;
        public int width;
        public int height;
        public bool sampleLibrary;
        public int screenWidth;
        public int screenHeight;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string editorPreviewId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string materialPackDigest;
        public List<ShotReport> shots;
    }

    [Serializable]
    internal class ShotReport
    {
        public bool ok;
        public string kind;
        public string file;
        public int width;
        public int height;
        public float? time;
        public string detail;
        public string note;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string sha256;
    }
}
