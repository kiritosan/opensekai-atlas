using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using LitMotion;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.Shared.Playback;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using Sekai;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The app's front door: the splash on a cold start, then the home page with its way into the
    /// library and its cards for the server and resource pack parts. It shares the Library scene with
    /// <see cref="LibraryScreen"/> and moves between the two: the home page hands over by growing
    /// its library card over the screen into the library's ground, and takes back over when the
    /// library's back button (or the Android back key) is pressed. Only one of the two pages is
    /// drawn at a time; each has its own camera.
    /// </summary>
    public sealed class HomeScreen : MonoBehaviour
    {
        private const string THUMBNAIL_DIRECTORY = "JacketThumbnails";
        private const int MARQUEE_JACKETS = 8;
        private const double SELECTED_PAGE_BUILD_SECONDS = 0.002;

        // The hidden server page stack is carried only for a server-started live.
        private static ServerScreen _serverReturningFromLive;

        private AppContext _context;
        private LibraryScreen _library;
        private HomeDestination? _openingDestination;
        private bool _cardCovered;
        private int _openingFrame;
        private int _nextPrepareSlot;
        private int _preparingPage = -1;
        private int _homeShownFrame;
        private bool _introSummaryPending;
        private bool _showHomeWhenReady;
        private bool _rebuilding;
        private bool _homeJacketsReady;
        private ServerScreen _server;
        private PackScreen _packs;
        private ProfileScreen _profile;
        private DanScreen _dan;
        private AchievementScreen _achievements;
        private ShopScreen _shop;
        private PlayerProfileStore _profileStore;
        private CancellationTokenSource _serverPlayCancellation;
        private LibraryLoadingOverlay _serverLoading;
        private Camera _camera;
        private GameObject _canvasRoot;
        private Canvas _canvas;
        private GraphicRaycaster _raycaster;
        private HomeBackdrop _backdrop;
        private HomeView _view;
        private HomeCompanionPanel _companion;
        private HomeSplash _splash;
        private BrandEmblem _emblem;
        private HomeAboutPanel _about;
        private ClipsScreen _clips;
        private PracticeClipStore _clipStore;
        private PracticeTemplateStore _templateStore;
        private LibrarySettingsPanel _settings;
        private JacketThumbnails _thumbnails;
        private CancellationTokenSource _jacketLoad;
        private MotionHandle _idle;
        private double _idleTime;
        private float _idleLast;
        private float _quitArmedUntil = -1f;
        private bool _homeShown;
        private bool _navigating;
        private ClipboardImport _clipboard;
        private Action _afterPresent;
        private bool _danReturnsToServer;

        /// <summary>The home page of the running Library scene, if it has one.</summary>
        public static HomeScreen Current { get; private set; }

        /// <summary>Seconds from the first frame of the splash until the home page has settled.</summary>
        public static float IntroLength => HomeSplash.Length;

        public bool IsHomeShown => _homeShown;
        /// <summary>True while the 剪辑 part is on screen.</summary>
        public bool IsClipsShown => _clips != null && _clips.IsPresented;

        /// <summary>True while the server part is on screen.</summary>
        public bool IsServerShown => _server != null && _server.IsPresented;

        /// <summary>True while the resource pack part is on screen.</summary>
        public bool IsPacksShown => _packs != null && _packs.IsPresented;

        /// <summary>True while the 个人信息 part is on screen.</summary>
        public bool IsProfileShown => _profile != null && _profile.IsPresented;

        /// <summary>True while the 段位 part is on screen.</summary>
        public bool IsDanShown => _dan != null && _dan.IsPresented;

        /// <summary>True while the 成就 part is on screen.</summary>
        public bool IsAchievementsShown => _achievements != null && _achievements.IsPresented;

        /// <summary>True while the 商店 part is on screen.</summary>
        public bool IsShopShown => _shop != null && _shop.IsPresented;

        /// <summary>Capture coordinates retain 0 for the library and 1 for the profile. 更多 is -1.</summary>
        public int HomePage => _view.Page - HomeView.PageOf(HomeDestination.Library);

        /// <summary>
        /// The profile the 个人信息 card and part read; the local one unless a tool swapped in another
        /// (screenshots use a sample so they never show or change the player's own).
        /// </summary>
        internal PlayerProfileStore ProfileStore
        {
            get => _profileStore ?? PlayerProfileStore.Local;
            set
            {
                _profileStore = value;
                if (_profile != null) _profile.Store = value;
                if (_dan != null) _dan.Store = value;
                if (_achievements != null) _achievements.Store = value;
                if (_shop != null) _shop.Store = value;
            }
        }

        /// <summary>
        /// Where the 剪辑 part keeps its clips and templates; the player's own files unless a tool
        /// swapped in others (screenshots use samples so they never show or change the player's own).
        /// </summary>
        internal void UsePracticeStores(PracticeClipStore clips, PracticeTemplateStore templates)
        {
            _clipStore = clips;
            _templateStore = templates;
            if (_clips == null) return;
            _clips.ClipStore = clips;
            _clips.TemplateStore = templates;
        }

        /// <summary>True once the emblem has its bundled layers.</summary>
        public bool IsBrandReady => _emblem != null;

        /// <param name="coldStart">Open the home page on launch, or restore the previous page after a live.</param>
        public static HomeScreen Create(AppContext context, bool coldStart, bool playIntro)
        {
            var host = new GameObject("HomeScreen");
            HomeScreen screen = host.AddComponent<HomeScreen>();
            screen.Build(context);
            if (coldStart)
            {
                if (playIntro) screen.StartIntro();
                else screen.StartWithoutIntro();
            }
            else
            {
                screen.HideHome();
                if (!screen.RestoreDanAfterCourse() && !screen.RestoreClipsAfterPractice() && !screen.RestoreServerAfterLive())
                {
                    screen.ShowReadyLibrary(false);
                }
            }

            return screen;
        }

        // ---------------------------------------------------------------- tools (editor checks, screenshots)

        /// <summary>Shows the library page at once, as if the player had gone in.</summary>
        public void ShowLibraryImmediately()
        {
            _view.StopTransition();
            _splash.Stop();
            _splash.Evaluate(HomeSplash.Length);
            _navigating = false;
            HideServer();
            HidePacks();
            HideProfile();
            HideDan();
            HideAchievements();
            HideShop();
            HideClips();
            HideHome();
            _view.TurnTo(HomeView.PageOf(HomeDestination.Library), false);
            ShowReadyLibrary(false);
        }

        /// <summary>Shows the settled home page at once.</summary>
        public void ShowHomeImmediately() => ShowSettledHome(refreshSummary: true);

        private void ShowSettledHome(bool refreshSummary)
        {
            _view.StopTransition();
            _splash.Stop();
            _navigating = false;
            _library?.SetPresented(false, false);
            HideServer();
            HidePacks();
            HideProfile();
            HideDan();
            HideAchievements();
            HideShop();
            HideClips();
            ShowHome(refreshSummary);
            _about.Hide();
            _splash.Evaluate(HomeSplash.Length);
            _view.ApplyExpansion(0f);
            _view.Interactable = true;
        }

        /// <summary>
        /// Holds the splash at <paramref name="seconds"/> (see <see cref="IntroLength"/>) with the
        /// backdrop's drift frozen at the same time, so the same time always gives the same frame.
        /// </summary>
        public void SeekIntro(float seconds)
        {
            _view.TurnTo(HomeView.PageOf(HomeDestination.Library), false);
            if (!_homeShown)
            {
                _library?.SetPresented(false, false);
                ShowHome();
            }

            _idle.TryCancel();
            _idle = default;
            TickIdle(seconds);
            _splash.Seek(seconds);
        }

        /// <summary>
        /// Holds the hand-over to the library at <paramref name="amount"/> (0 the page at rest, 1 the
        /// library card covering the screen), for screenshots of the transition.
        /// </summary>
        public void SeekHandoff(float amount)
        {
            ShowHomeImmediately();
            _idle.TryCancel();
            _idle = default;
            TickIdle(IntroLength);
            _view.TurnTo(HomeView.PageOf(HomeDestination.Library), false);
            _view.ApplyExpansion(Mathf.Clamp01(amount));
        }

        /// <summary>Shows the server list at once, as if the player had gone in.</summary>
        public void ShowServerImmediately()
        {
            _view.StopTransition();
            _splash.Stop();
            _splash.Evaluate(HomeSplash.Length);
            _navigating = false;
            _library?.SetPresented(false, false);
            HidePacks();
            HideProfile();
            HideDan();
            HideAchievements();
            HideShop();
            HideClips();
            HideHome();
            EnsureServer().SetPresented(true, false);
        }

        /// <summary>
        /// Holds the hand-over to the server part at <paramref name="amount"/> (0 the page at rest,
        /// 1 the server card covering the screen), for screenshots of the transition.
        /// </summary>
        public void SeekServerHandoff(float amount)
        {
            ShowHomeImmediately();
            _idle.TryCancel();
            _idle = default;
            TickIdle(IntroLength);
            _view.TurnTo(HomeView.PageOf(HomeDestination.Library), false);
            _view.ApplyExpansion(HomeDestination.Server, Mathf.Clamp01(amount));
        }

        /// <summary>
        /// Holds the hand-over to the resource pack part at <paramref name="amount"/> (0 the page at
        /// rest, 1 the 资源包 card covering the screen), for screenshots of the transition.
        /// </summary>
        public void SeekPacksHandoff(float amount)
        {
            ShowHomeImmediately();
            _idle.TryCancel();
            _idle = default;
            TickIdle(IntroLength);
            _view.TurnTo(HomeView.PageOf(HomeDestination.Library), false);
            _view.ApplyExpansion(HomeDestination.Packs, Mathf.Clamp01(amount));
        }

        /// <summary>Shows the 个人信息 part at once, as if the player had gone in.</summary>
        public void ShowProfileImmediately()
        {
            _view.StopTransition();
            _splash.Stop();
            _splash.Evaluate(HomeSplash.Length);
            _navigating = false;
            _library?.SetPresented(false, false);
            HideServer();
            HidePacks();
            HideDan();
            HideAchievements();
            HideShop();
            HideClips();
            HideHome();
            _view.TurnTo(HomeView.PageOf(HomeDestination.Profile), false);
            EnsureProfile().SetPresented(true, false);
        }

        /// <summary>Shows the 段位 part at once, as if the player had gone in.</summary>
        public void ShowDanImmediately()
        {
            _view.StopTransition();
            _splash.Stop();
            _splash.Evaluate(HomeSplash.Length);
            _navigating = false;
            _library?.SetPresented(false, false);
            HideServer();
            HidePacks();
            HideProfile();
            HideAchievements();
            HideShop();
            HideClips();
            HideHome();
            _view.TurnTo(HomeView.PageOf(HomeDestination.Dan), false);
            EnsureDan().SetPresented(true, false);
        }

        /// <summary>Shows the 成就 part at once, as if the player had gone in.</summary>
        public void ShowAchievementsImmediately()
        {
            _view.StopTransition();
            _splash.Stop();
            _splash.Evaluate(HomeSplash.Length);
            _navigating = false;
            _library?.SetPresented(false, false);
            HideServer();
            HidePacks();
            HideProfile();
            HideDan();
            HideShop();
            HideClips();
            HideHome();
            _view.TurnTo(HomeView.PageOf(HomeDestination.Profile), false);
            EnsureAchievements().SetPresented(true, false);
        }

        /// <summary>Shows the 商店 part at once, as if the player had gone in.</summary>
        public void ShowShopImmediately()
        {
            _view.StopTransition();
            _splash.Stop();
            _splash.Evaluate(HomeSplash.Length);
            _navigating = false;
            _library?.SetPresented(false, false);
            HideServer();
            HidePacks();
            HideProfile();
            HideDan();
            HideAchievements();
            HideHome();
            _view.TurnTo(HomeView.PageOf(HomeDestination.Shop), false);
            EnsureShop().SetPresented(true, false);
        }

        /// <summary>
        /// Holds the hand-over to the 商店 part at <paramref name="amount"/> (0 the second page at
        /// rest, 1 the 商店 card covering the screen), for screenshots of the transition.
        /// </summary>
        public void SeekShopHandoff(float amount)
        {
            ShowHomeImmediately();
            _idle.TryCancel();
            _idle = default;
            TickIdle(IntroLength);
            _view.TurnTo(HomeView.PageOf(HomeDestination.Shop), false);
            _view.ApplyExpansion(HomeDestination.Shop, Mathf.Clamp01(amount));
        }

        /// <summary>
        /// Holds the hand-over to the 成就 part at <paramref name="amount"/> (0 the second page at
        /// rest, 1 the 成就 card covering the screen), for screenshots of the transition.
        /// </summary>
        public void SeekAchievementsHandoff(float amount)
        {
            ShowHomeImmediately();
            _idle.TryCancel();
            _idle = default;
            TickIdle(IntroLength);
            _view.TurnTo(HomeView.PageOf(HomeDestination.Profile), false);
            _view.ApplyExpansion(HomeDestination.Achievements, Mathf.Clamp01(amount));
        }

        /// <summary>
        /// Holds the hand-over to the 段位 part at <paramref name="amount"/> (0 the 更多 page at
        /// rest, 1 the 段位 card covering the screen), for screenshots of the transition.
        /// </summary>
        public void SeekDanHandoff(float amount)
        {
            ShowHomeImmediately();
            _idle.TryCancel();
            _idle = default;
            TickIdle(IntroLength);
            _view.TurnTo(HomeView.PageOf(HomeDestination.Dan), false);
            _view.ApplyExpansion(HomeDestination.Dan, Mathf.Clamp01(amount));
        }

        /// <summary>
        /// Holds the hand-over to the 剪辑 part at <paramref name="amount"/> (0 the 更多 page at
        /// rest, 1 the 剪辑 card covering the screen), for screenshots of the transition.
        /// </summary>
        public void SeekClipsHandoff(float amount)
        {
            ShowHomeImmediately();
            _idle.TryCancel();
            _idle = default;
            TickIdle(IntroLength);
            _view.TurnTo(HomeView.PageOf(HomeDestination.Clips), false);
            _view.ApplyExpansion(HomeDestination.Clips, Mathf.Clamp01(amount));
        }

        /// <summary>
        /// Holds the hand-over to the 个人信息 part at <paramref name="amount"/> (0 the second page at
        /// rest, 1 the 个人信息 card covering the screen), for screenshots of the transition.
        /// </summary>
        public void SeekProfileHandoff(float amount)
        {
            ShowHomeImmediately();
            _idle.TryCancel();
            _idle = default;
            TickIdle(IntroLength);
            _view.TurnTo(HomeView.PageOf(HomeDestination.Profile), false);
            _view.ApplyExpansion(HomeDestination.Profile, Mathf.Clamp01(amount));
        }

        /// <summary>
        /// Puts <paramref name="summary"/> on the 个人信息 card and holds the page's idle motion at
        /// <paramref name="time"/> seconds, for screenshots of each Ranking Score tier. The next
        /// <see cref="ShowHomeImmediately"/> reads the real profile again.
        /// </summary>
        internal void PreviewProfileCard(HomeProfileSummary summary, double time)
        {
            _view.SetProfile(summary);
            HoldIdle(time);
        }

        /// <summary>
        /// Holds the page's idle motion at <paramref name="time"/> seconds, for screenshots; the next
        /// <see cref="ShowHomeImmediately"/> sets it going again.
        /// </summary>
        internal void HoldIdle(double time)
        {
            _idle.TryCancel();
            _idle = default;
            TickIdle(time);
        }

        /// <summary>
        /// Selects a capture position: 0 for the library, 1 for the profile, -1 for 更多.
        /// Fractional positions hold a swipe between pages.
        /// </summary>
        public void SeekHomePage(float progress)
        {
            if (Mathf.Approximately(progress, Mathf.Round(progress)))
            {
                _view.TurnTo(HomeView.PageOf(HomeDestination.Library) + Mathf.RoundToInt(progress), false);
                return;
            }

            _view.SeekPage(HomeView.PageOf(HomeDestination.Library) + progress);
        }

        /// <summary>What a swipe or the footer's tabs do: turn the home page to <paramref name="page"/>.</summary>
        public void TurnHomePage(int page) => _view.TurnTo(HomeView.PageOf(HomeDestination.Library) + page, true);

        /// <summary>What tapping the 个人信息 card does.</summary>
        public void EnterProfile() => OpenProfile();

        /// <summary>What tapping the 段位 card does.</summary>
        public void EnterDan() => OpenDan();

        /// <summary>What tapping the 成就 card does.</summary>
        public void EnterAchievements() => OpenAchievements();

        /// <summary>What tapping the 商店 card does.</summary>
        public void EnterShop() => OpenShop();

        /// <summary>What tapping the 剪辑 card does.</summary>
        public void EnterClips() => OpenClips();

        /// <summary>What tapping the 资源包 card does.</summary>
        public void EnterPacks() => OpenPacks();

        /// <summary>What tapping the server card does.</summary>
        public void EnterServer() => OpenServer();

        /// <summary>What tapping the library card does.</summary>
        public void EnterLibrary() => OpenLibrary();

        /// <summary>What the library's back button does.</summary>
        public void ReturnHome() => GoHome();

        // ---------------------------------------------------------------- building

        private void Build(AppContext context)
        {
            Current = this;
            _context = context;

            _camera = CreateCamera();
            _canvasRoot = new GameObject("HomeCanvas", typeof(RectTransform));
            _canvasRoot.transform.SetParent(transform, false);
            Canvas canvas = _canvasRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = _camera;
            canvas.planeDistance = 1f;
            canvas.sortingOrder = 10;
            CanvasScaler scaler = _canvasRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            _raycaster = _canvasRoot.AddComponent<GraphicRaycaster>();
            _canvas = canvas;

            var root = (RectTransform)_canvasRoot.transform;
            _backdrop = new HomeBackdrop(root);
            _view = new HomeView(root, OpenLibrary, OpenAbout, OpenSettings, ShowComingSoon, OpenServer, OpenPacks, OpenProfile, OpenDan,
                OpenAchievements, OpenClips, OpenShop, () =>
                {
                    if (_navigating || !_homeShown || !_view.IsPageSettled) return;
                    (_companion ??= new HomeCompanionPanel(root, _view.CompanionDock)).Open();
                }, OpenDj);
            if (ServerChartDownloads.Current != null)
            {
                ServerChartDownloads.Current.StatusChanged += ShowServerStatus;
                ServerChartDownloads.Current.Imported += OnServerImported;
            }
            _emblem = new BrandEmblem(_view.BrandSlot, "Emblem");
            LibraryUi.Stretch(_emblem.Root);
            _splash = new HomeSplash(root, _backdrop, _emblem, _view);
            _about = new HomeAboutPanel(root);
            _clipboard = gameObject.AddComponent<ClipboardImport>();
            _clipboard.Where = ClipboardPlace;
            _clipboard.IsSaved = definition => IsDanSaved(definition);
            _clipboard.OfferDan = OfferClipboardDan;
            _clipboard.OfferLevel = OfferClipboardLevel;

            _thumbnails = new JacketThumbnails(Path.Combine(Application.temporaryCachePath, THUMBNAIL_DIRECTORY));
        }

        private void StartIntro()
        {
            // Before the home is first drawn, as on the start without the intro: the summary that warmed
            // them comes a frame later, when the intro already moves (R-G-g4).
            WarmLibraryGlyphs(null);
            _library?.SetPresented(false, false);
            _view.TurnTo(HomeView.PageOf(HomeDestination.Library), false);
            ShowHome(refreshSummary: false);
            _introSummaryPending = true;
            _view.Interactable = false;
            _splash.Play(OnIntroDone);
        }

        private void StartWithoutIntro()
        {
            // Not shown yet: the canvas waits off until the first ShowHome.
            _canvas.enabled = false;
            _raycaster.enabled = false;
            _showHomeWhenReady = true;
            RefreshLibrarySummary();
        }

        private void OnIntroDone()
        {
            _view.Interactable = true;
        }

        // ---------------------------------------------------------------- navigation

        private void ShowReadyLibrary(bool animate)
        {
            var library = EnsureLibrary();
            library.FinishBuild();
            library.SetPresented(true, animate);
        }

        private LibraryScreen EnsureLibrary()
        {
            if (_library == null)
            {
                _library = LibraryScreen.BeginBuild(_context);
                _library.BackRequested += GoHome;
            }

            return _library;
        }

        /// <summary>The 剪辑 card grows over the 更多 page, then the part rises out of it.</summary>
        private void OpenClips() => OpenDestination(HomeDestination.Clips);

        /// <summary>The 剪辑 card returns to its slot on the 更多 page.</summary>
        private void ReturnFromClips()
        {
            if (_navigating || _clips == null || !_clips.IsPresented)
            {
                return;
            }

            _navigating = true;
            _clips.PlayExit(() =>
            {
                using (FrameSpans.Measure("hidePage")) _clips.SetPresented(false, false);
                ShowHome();
                _splash.Evaluate(HomeSplash.Length);
                _view.PlayCollapse(HomeDestination.Clips, () => _navigating = false);
            });
        }

        private ClipsScreen EnsureClips()
        {
            if (_clips != null)
            {
                return _clips;
            }

            _clips = ClipsScreen.Create(_context.Playback, _context.Packages.LoadItems, deferBuild: true);
            _clips.transform.SetParent(transform, false);
            _clips.ClipStore = _clipStore;
            _clips.TemplateStore = _templateStore;
            _clips.BackRequested += ReturnFromClips;
            return _clips;
        }

        private void HideClips()
        {
            if (_clips != null && _clips.IsPresented)
            {
                _clips.SetPresented(false, false);
            }
        }

        /// <summary>After a practice the 剪辑 page started, opens the page again where the player left it.</summary>
        private bool RestoreClipsAfterPractice()
        {
            ClipDraft draft = ClipsReturnHandoff.Take();
            if (draft == null) return false;
            _library?.SetPresented(false, false);
            _view.TurnTo(HomeView.PageOf(HomeDestination.Clips), false);
            EnsureClips().Restore(draft);
            return true;
        }

        private bool _openingDj;

        private void OpenDj()
        {
            if (_navigating || !_homeShown || !_view.IsPageSettled) return;
            _openingDj = true;
            OpenLibrary();
        }

        private void ReturnFromDj()
        {
            _navigating = true;
            _library.SetPresented(false, false);
            ShowHome();
            _splash.Evaluate(HomeSplash.Length);
            _view.PlayCollapse(() => _navigating = false);
        }

        private void OpenLibrary() => OpenDestination(HomeDestination.Library);

        private void OpenDestination(HomeDestination destination)
        {
            if (_navigating || !_homeShown) return;

            _navigating = true;
            _openingDestination = destination;
            _openingFrame = Time.frameCount;
            if (_splash.IsPlaying)
            {
                _splash.Stop();
                _splash.Evaluate(HomeSplash.Length);
            }
            UiSound.Play(UiCue.Forward);
            _view.PlayExpand(destination, () => _cardCovered = true);
        }

        private HomePageScreen EnsureDestination(HomeDestination destination)
        {
            switch (destination)
            {
                case HomeDestination.Library: return EnsureLibrary();
                case HomeDestination.Server: return EnsureServer();
                case HomeDestination.Packs: return EnsurePacks();
                case HomeDestination.Profile: return EnsureProfile();
                case HomeDestination.Shop: return EnsureShop();
                case HomeDestination.Achievements: return EnsureAchievements();
                case HomeDestination.Clips: return EnsureClips();
                case HomeDestination.Dan: return EnsureDan();
                default: return null;
            }
        }

        private void PrepareHomePage()
        {
            Vector2 size = ((RectTransform)_canvasRoot.transform).rect.size;
            if (_openingDestination is HomeDestination selected)
            {
                if (Time.frameCount == _openingFrame) return;
                HomePageScreen screen;
                using (FrameSpans.Measure("createPage")) screen = EnsureDestination(selected);
                bool ready;
                using (FrameSpans.Measure("prepare", screen.SpanName))
                {
                    ready = screen.PrepareSelectedEntry(size, Time.realtimeSinceStartupAsDouble + SELECTED_PAGE_BUILD_SECONDS);
                }

                if (_cardCovered && ready)
                {
                    HideHome();
                    // Open before presentation so the library never starts a song preview or flashes its list.
                    bool dj = _openingDj && selected == HomeDestination.Library;
                    _openingDj = false;
                    if (dj) _library.OpenDj(ReturnFromDj);
                    using (FrameSpans.Measure("present", screen.SpanName)) screen.SetPresented(true, !dj);
                    _navigating = false;
                    Action after = _afterPresent;
                    _afterPresent = null;
                    after?.Invoke();
                }
                return;
            }

            if (_navigating || !_view.IsPageSettled || _companion?.IsOpen == true || _about.IsOpen || _settings?.IsOpen == true) return;
            if (_preparingPage != _view.Page)
            {
                _preparingPage = _view.Page;
                _nextPrepareSlot = 0;
            }
            int first = _view.Page * HomeView.CARDS_PER_PAGE;
            for (int slot = 0; slot < HomeView.CARDS_PER_PAGE; slot++)
            {
                int index = _nextPrepareSlot;
                _nextPrepareSlot = (index + 1) % HomeView.CARDS_PER_PAGE;
                HomePageScreen screen;
                using (FrameSpans.Measure("createPage")) screen = EnsureDestination((HomeDestination)(first + index));
                if (screen == null) continue;
                bool prepared;
                using (FrameSpans.Measure("prepare", screen.SpanName)) prepared = screen.PrepareIdle(size, 0d);
                if (!prepared) return;
            }

            // With this page's parts ready, the settings card, which the first tap on 设置 built (~8 ms on a
            // Dimensity 8100) on top of its first tab.
            if (_settings == null)
            {
                using (FrameSpans.Measure("home.settings")) _settings = CreateSettings();
            }
        }

        private LibrarySettingsPanel CreateSettings()
        {
            var panel = LibrarySettingsPanel.Create(_canvasRoot.transform, null, ProfileStore, RefreshProfileSummary);
            panel.ResidentSettingsChanged += () =>
            {
                if (!_homeShown || _companion == null || _companion.IsOpen) return;
                _companion.Hide();
                RestoreResident().Forget();
            };
            return panel;
        }

        private void GoHome()
        {
            if (_navigating || _homeShown || _library == null)
            {
                return;
            }

            _navigating = true;
            _library.PlayExit(() =>
            {
                using (FrameSpans.Measure("hidePage")) _library.SetPresented(false, false);
                ShowHome();
                _splash.Evaluate(HomeSplash.Length);
                _view.PlayCollapse(() => _navigating = false);
            });
        }

        /// <summary>The server card grows over the page, then the server list rises out of it.</summary>
        private void OpenServer() => OpenDestination(HomeDestination.Server);

        /// <summary>The server part falls into the ground, then its card shrinks back into the page.</summary>
        private void ReturnFromServer()
        {
            if (_navigating || _server == null || !_server.IsPresented)
            {
                return;
            }

            if (_server.ExitDestination == HomeDestination.Dan)
            {
                // A level opened from a link in 段位 goes back there.
                SwitchPage(_server.PlayExit, _server, EnsureDan(), _server.DropExitPage);
                return;
            }

            _navigating = true;
            _server.PlayExit(() =>
            {
                using (FrameSpans.Measure("hidePage")) _server.SetPresented(false, false);
                _server.DropExitPage();
                ShowHome();
                _splash.Evaluate(HomeSplash.Length);
                _view.PlayCollapse(HomeDestination.Server, () => _navigating = false);
            });
        }

        /// <summary>The 资源包 card grows over the page, then the resource pack part rises out of it.</summary>
        private void OpenPacks() => OpenDestination(HomeDestination.Packs);

        /// <summary>The resource pack part falls into the ground, then the home page returns.</summary>
        private void ReturnFromPacks()
        {
            if (_navigating || _packs == null || !_packs.IsPresented)
            {
                return;
            }

            _navigating = true;
            _packs.PlayExit(() =>
            {
                using (FrameSpans.Measure("hidePage")) _packs.SetPresented(false, false);
                ShowHome();
                _splash.Evaluate(HomeSplash.Length);
                _view.PlayCollapse(HomeDestination.Packs, () => _navigating = false);
            });
        }

        private PackScreen EnsurePacks()
        {
            if (_packs != null)
            {
                return _packs;
            }

            _packs = PackScreen.Create(deferBuild: true);
            _packs.transform.SetParent(transform, false);
            _packs.BackRequested += ReturnFromPacks;
            return _packs;
        }

        private void HidePacks()
        {
            if (_packs != null && _packs.IsPresented)
            {
                _packs.SetPresented(false, false);
            }
        }

        /// <summary>The 个人信息 card grows over the second page, then the part rises out of it.</summary>
        private void OpenProfile() => OpenDestination(HomeDestination.Profile);

        /// <summary>The 个人信息 part falls into the ground, then its card shrinks back into the second page.</summary>
        private void ReturnFromProfile()
        {
            if (_navigating || _profile == null || !_profile.IsPresented)
            {
                return;
            }

            _navigating = true;
            _profile.PlayExit(() =>
            {
                using (FrameSpans.Measure("hidePage")) _profile.SetPresented(false, false);
                if (RebuildIfThemeTakenBack()) return;
                ShowHome();
                _splash.Evaluate(HomeSplash.Length);
                _view.PlayCollapse(HomeDestination.Profile, () => _navigating = false);
            });
        }

        /// <summary>
        /// Deleting plays (个人信息) or a 段位's attempts can take back the coins a theme was bought with;
        /// reading the coins then saved the default look, but the pages still wore the old one until the
        /// shop was next opened (R-E-g5). Leaving those parts puts the saved look on and rebuilds the home.
        /// </summary>
        private bool RebuildIfThemeTakenBack()
        {
            if (UiThemeCatalog.IsPinned) return false;
            string saved = OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Load().UiThemeId;
            if (UiThemes.Find(saved) == null) saved = null;
            if (string.Equals(saved, UiThemeCatalog.CurrentId, StringComparison.Ordinal)) return false;
            UiThemeCatalog.Apply(saved);
            _navigating = false;
            // The new page comes up on the home once its jackets are in, as a start without the splash does.
            Rebuild();
            return true;
        }

        private ProfileScreen EnsureProfile()
        {
            if (_profile != null)
            {
                return _profile;
            }

            _profile = ProfileScreen.Create(() => _context.Packages.LoadItems(), deferBuild: true);
            _profile.transform.SetParent(transform, false);
            _profile.Store = _profileStore;
            _profile.BackRequested += ReturnFromProfile;
            _profile.DataChanged += OnProfileChanged;
            return _profile;
        }

        private void HideProfile()
        {
            if (_profile != null && _profile.IsPresented)
            {
                _profile.SetPresented(false, false);
            }
        }

        /// <summary>The 段位 card grows over the practice page, then the part rises out of it.</summary>
        private void OpenDan() => OpenDestination(HomeDestination.Dan);

        /// <summary>The 段位 card returns to its slot below 剪辑.</summary>
        private void ReturnFromDan()
        {
            if (_navigating || _dan == null || !_dan.IsPresented)
            {
                return;
            }

            if (_danReturnsToServer)
            {
                // A 段位 pasted in from 服务器 goes back there.
                _danReturnsToServer = false;
                SwitchPage(_dan.PlayExit, _dan, EnsureServer(), null);
                return;
            }

            _navigating = true;
            _dan.PlayExit(() =>
            {
                using (FrameSpans.Measure("hidePage")) _dan.SetPresented(false, false);
                if (RebuildIfThemeTakenBack()) return;
                ShowHome();
                _splash.Evaluate(HomeSplash.Length);
                _view.PlayCollapse(HomeDestination.Dan, () => _navigating = false);
            });
        }

        // ---------------------------------------------------------------- clipboard

        /// <summary>The clipboard watcher, for tests.</summary>
        internal ClipboardImport Clipboard => _clipboard;

        private ClipboardImport.Place ClipboardPlace()
        {
            if (_navigating || _showHomeWhenReady || _serverPlayCancellation != null) return ClipboardImport.Place.Waiting;
            if (_homeShown)
            {
                if (_splash.IsPlaying || _openingDestination != null) return ClipboardImport.Place.Waiting;
                return _companion?.IsOpen == true || _about.IsOpen || (_settings != null && _settings.IsOpen) ? ClipboardImport.Place.Elsewhere : ClipboardImport.Place.Home;
            }

            if (IsDanShown) return _dan.HasOpenCard ? ClipboardImport.Place.Elsewhere : ClipboardImport.Place.Dan;
            if (IsServerShown) return _server.HasOpenCard ? ClipboardImport.Place.Elsewhere : ClipboardImport.Place.Server;
            bool anywhere = (_library != null && _library.IsPresented) || IsClipsShown || IsPacksShown || IsProfileShown
                || IsAchievementsShown || IsShopShown;
            // Nothing on screen yet: the game is still opening.
            return anywhere ? ClipboardImport.Place.Elsewhere : ClipboardImport.Place.Waiting;
        }

        private bool IsDanSaved(DanDefinition definition)
        {
            foreach (DanDefinition saved in ProfileStore.ReadDanDefinitions())
            {
                if (string.Equals(saved.Id, definition.Id, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        /// <summary>Opens 段位's 粘贴段位 card on a shared 段位; closing it unsaved goes back to where the player was.</summary>
        private void OfferClipboardDan(ClipboardImport.Place place, string text)
        {
            switch (place)
            {
                case ClipboardImport.Place.Dan:
                    _dan.OpenPaste(text);
                    break;
                case ClipboardImport.Place.Home:
                    _afterPresent = () => _dan.OpenPaste(text, ReturnFromDan);
                    OpenDestination(HomeDestination.Dan);
                    break;
                case ClipboardImport.Place.Server:
                    _danReturnsToServer = true;
                    SwitchPage(_server.PlayExit, _server, EnsureDan(), () => _dan.OpenPaste(text, ReturnFromDan));
                    break;
            }
        }

        /// <summary>Opens the server's page for a level; back from it goes back to where the player was.</summary>
        private void OfferClipboardLevel(ClipboardImport.Place place, SonolusServerAddress address, string levelName)
        {
            switch (place)
            {
                case ClipboardImport.Place.Server:
                    _server.OpenLevelLink(address, levelName, false);
                    break;
                case ClipboardImport.Place.Home:
                    EnsureServer().OpenLevelLink(address, levelName, true);
                    OpenDestination(HomeDestination.Server);
                    break;
                case ClipboardImport.Place.Dan:
                    EnsureServer().OpenLevelLink(address, levelName, true, HomeDestination.Dan);
                    SwitchPage(_dan.PlayExit, _dan, _server, null);
                    break;
            }
        }

        /// <summary>From one part straight to another: the first falls into the ground, the second rises out of it.</summary>
        private void SwitchPage(Action<Action> playExit, HomePageScreen from, HomePageScreen to, Action then)
        {
            if (_navigating) return;
            _navigating = true;
            playExit(() =>
            {
                using (FrameSpans.Measure("hidePage")) from.SetPresented(false, false);
                using (FrameSpans.Measure("present", to.SpanName)) to.SetPresented(true, true);
                _navigating = false;
                then?.Invoke();
            });
        }

        private DanScreen EnsureDan()
        {
            if (_dan != null)
            {
                return _dan;
            }

            _dan = DanScreen.Create(deferBuild: true);
            _dan.transform.SetParent(transform, false);
            _dan.Store = _profileStore;
            _dan.BackRequested += ReturnFromDan;
            return _dan;
        }

        private void HideDan()
        {
            if (_dan != null && _dan.IsPresented)
            {
                _dan.SetPresented(false, false);
            }
        }

        /// <summary>The 成就 card grows over the second page, then the part rises out of it.</summary>
        private void OpenAchievements() => OpenDestination(HomeDestination.Achievements);

        /// <summary>The 成就 part falls into the ground, then its card shrinks back into the second page.</summary>
        private void ReturnFromAchievements()
        {
            if (_navigating || _achievements == null || !_achievements.IsPresented)
            {
                return;
            }

            _navigating = true;
            _achievements.PlayExit(() =>
            {
                using (FrameSpans.Measure("hidePage")) _achievements.SetPresented(false, false);
                ShowHome();
                _splash.Evaluate(HomeSplash.Length);
                _view.PlayCollapse(HomeDestination.Achievements, () => _navigating = false);
            });
        }

        private AchievementScreen EnsureAchievements()
        {
            if (_achievements != null)
            {
                return _achievements;
            }

            _achievements = AchievementScreen.Create(deferBuild: true);
            _achievements.transform.SetParent(transform, false);
            _achievements.Store = _profileStore;
            _achievements.BackRequested += ReturnFromAchievements;
            return _achievements;
        }

        private void HideAchievements()
        {
            if (_achievements != null && _achievements.IsPresented)
            {
                _achievements.SetPresented(false, false);
            }
        }

        /// <summary>
        /// After a 段位 course the library scene opens on the 段位 part and its result, once; the
        /// practice page waits underneath for the part's back button.
        /// </summary>
        private bool RestoreDanAfterCourse()
        {
            if (!DanResultHandoff.TakeFinished(DanChallengeService.Local)) return false;
            _library?.SetPresented(false, false);
            _view.TurnTo(HomeView.PageOf(HomeDestination.Dan), false);
            DanScreen dan = EnsureDan();
            dan.SetPresented(true, false);
            dan.ShowCourseResult();
            return true;
        }

        /// <summary>Redraws the library after a history change. The home cards refresh on return.</summary>
        private void OnProfileChanged(bool history)
        {
            if (history)
            {
                _library?.Refresh();
            }
        }

        private void OnServerPlayRequested(ServerScreen.PlayRequest request)
        {
            if (_navigating || _server == null || (request.Temporary == null && string.IsNullOrEmpty(request.PackageDirectory))) return;
            StartServerLive(request.PackageDirectory, request.Title, request.IsAuto, request.Temporary, request.RetryFrom, request.Practice).Forget();
        }

        private async UniTaskVoid StartServerLive(string packageDirectory, string title, bool isAuto, TemporarySongPackage temporary,
            RankingSettlement retryFrom, PracticePlan practice)
        {
            _navigating = true;
            var cancellation = new CancellationTokenSource();
            _serverPlayCancellation = cancellation;
            ServerScreen server = _server;
            bool started = false;
            try
            {
                server.Preview.Stop(false);
                if (_serverLoading == null)
                    _serverLoading = LibraryLoadingOverlay.Create(transform, () => _serverPlayCancellation?.Cancel());
                _serverLoading.Show(title, L.T("正在准备…"), server.CurrentCover, server.Accent);

                // Keep the page objects, including the search query, virtual list and cover cache.
                // Detach before starting because playback can begin unloading the menu scene.
                server.transform.SetParent(null, false);
                DontDestroyOnLoad(server.gameObject);
                _serverReturningFromLive = server;

                PlayStartResult result = await _context.Playback.StartAsync(
                    new PlayRequest(packageDirectory, isAuto, Sekai.SceneManager.Scene.Library, temporary)
                    {
                        RetryFrom = retryFrom,
                        Practice = practice
                    },
                    cancellation.Token, _serverLoading.SetMessage);
                started = result.Started;
                if (started)
                {
                    server.SetPresented(false, false);
                    _serverLoading.SetMessage(L.T("正在进入…"));
                }
                else if (result.Status == PlayStartStatus.Failed)
                {
                    server.ShowResult(PlayResult.FromLoadError(title, isAuto, packageDirectory, result.Message));
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                if (this != null)
                    server.ShowResult(PlayResult.FromLoadError(title, isAuto, packageDirectory, L.T("开局失败，请检查运行日志。")));
            }
            finally
            {
                _serverPlayCancellation = null;
                cancellation.Dispose();
                if (!started)
                {
                    if (_serverReturningFromLive == server)
                    {
                        _serverReturningFromLive = null;
                        if (this != null) AttachServerToScene();
                        else if (server != null) Destroy(server.gameObject);
                    }

                    if (this != null)
                    {
                        _serverLoading?.Hide();
                        _navigating = false;
                    }
                }
            }
        }

        private bool RestoreServerAfterLive()
        {
            if (_serverReturningFromLive == null) return false;

            _server = _serverReturningFromLive;
            _serverReturningFromLive = null;
            AttachServerToScene();
            BindServer();
            _library?.SetPresented(false, false);
            _server.SetPresented(true, false);
            _server.ShowResult(PlayResultHandoff.Take());
            return true;
        }

        private void AttachServerToScene()
        {
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(_server.gameObject, gameObject.scene);
            _server.transform.SetParent(transform, false);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetServerReturn() => _serverReturningFromLive = null;

        private ServerScreen EnsureServer()
        {
            if (_server != null)
            {
                return _server;
            }

            _server = ServerScreen.Create(deferBuild: true);
            _server.transform.SetParent(transform, false);
            BindServer();
            return _server;
        }

        private void BindServer()
        {
            _server.BackRequested += ReturnFromServer;
            _server.PlayRequested += OnServerPlayRequested;
            _server.LibraryChanged += OnServerImported;
        }

        private void HideServer()
        {
            if (_server != null && _server.IsPresented)
            {
                _server.SetPresented(false, false);
            }
        }

        /// <summary>The 商店 card grows over the second page, then the part rises out of it.</summary>
        private void OpenShop() => OpenDestination(HomeDestination.Shop);

        /// <summary>The 商店 part falls into the ground, then its card shrinks back into the second page.</summary>
        private void ReturnFromShop()
        {
            if (_navigating || _shop == null || !_shop.IsPresented)
            {
                return;
            }

            _navigating = true;
            _shop.PlayExit(() =>
            {
                using (FrameSpans.Measure("hidePage")) _shop.SetPresented(false, false);
                ShowHome();
                _splash.Evaluate(HomeSplash.Length);
                _view.PlayCollapse(HomeDestination.Shop, () => _navigating = false);
            });
        }

        private ShopScreen EnsureShop()
        {
            if (_shop != null)
            {
                return _shop;
            }

            _shop = ShopScreen.Create(deferBuild: true);
            _shop.transform.SetParent(transform, false);
            _shop.Store = _profileStore;
            _shop.BackRequested += ReturnFromShop;
            _shop.ThemeChanged += OnThemeChanged;
            return _shop;
        }

        /// <summary>
        /// The theme in use changed while the shop was open. Every page read its colors and shapes when it
        /// was built, so all of them are built again: this object and the library are replaced by new ones,
        /// which come up on the shop where the player was. A frame later, so nothing of the old pages is
        /// still running when they go.
        /// </summary>
        private void OnThemeChanged(string message)
        {
            if (_rebuilding) return;
            _rebuilding = true;
            StartCoroutine(RebuildInNewTheme(message));
        }

        private System.Collections.IEnumerator RebuildInNewTheme(string message)
        {
            yield return null;
            ShopCategory filter = _shop != null ? _shop.Filter : ShopCategory.All;
            HomeScreen next = Rebuild();
            next._showHomeWhenReady = false;
            next._shopAfterRebuild = (filter, message);
        }

        // The shop to come back on after a theme rebuild: built a step a frame over the camera's plain
        // ground, as an opened page is, instead of FinishBuild in one long frame (X-E1).
        private (ShopCategory Filter, string Message)? _shopAfterRebuild;

        private void PrepareShopAfterRebuild()
        {
            Vector2 size = ((RectTransform)_canvasRoot.transform).rect.size;
            ShopScreen shop = EnsureShop();
            bool ready;
            using (FrameSpans.Measure("prepare", nameof(ShopScreen)))
            {
                ready = shop.PrepareSelectedEntry(size, Time.realtimeSinceStartupAsDouble + SELECTED_PAGE_BUILD_SECONDS);
            }
            if (!ready) return;
            var (filter, message) = _shopAfterRebuild.Value;
            _shopAfterRebuild = null;
            ShowShopImmediately();
            _shop.SetFilter(filter);
            _shop.Say(message);
        }

        /// <summary>
        /// Replaces this home page, its parts and the library with newly built ones, in the theme in use now.
        /// The new page waits where a start without the splash leaves it; this object is gone after the call.
        /// </summary>
        internal HomeScreen Rebuild()
        {
            AppContext context = _context;
            PlayerProfileStore profile = _profileStore;
            PracticeClipStore clips = _clipStore;
            PracticeTemplateStore templates = _templateStore;
            HideShop();
            if (_library != null)
            {
                _library.BackRequested -= GoHome;
                Destroy(_library.gameObject);
                _library = null;
            }

            _camera.enabled = false;
            Destroy(gameObject);

            HomeScreen next = Create(context, coldStart: true, playIntro: false);
            if (profile != null) next.ProfileStore = profile;
            if (clips != null || templates != null) next.UsePracticeStores(clips, templates);
            return next;
        }

        private void HideShop()
        {
            if (_shop != null && _shop.IsPresented)
            {
                _shop.SetPresented(false, false);
            }
        }

        private void OpenSettings()
        {
            if (_navigating || _splash.IsPlaying) return;
            if (_settings == null) _settings = CreateSettings();
            _settings.Show();
        }

        private void OpenAbout()
        {
            if (!_navigating)
            {
                _about.Show();
            }
        }

        private void ShowComingSoon(string part)
        {
            UiSound.Play(UiCue.Blocked);
            // L10N: 点到还没做的功能时的提示，{0} 是功能名（如「多人模式」）
            _view.ShowToast(L.T("{0}还在路上，敬请期待", part));
        }

        private void ShowServerStatus(string message) => _view.ShowToast(message);

        private void OnServerImported()
        {
            _library?.Refresh();
            RefreshLibrarySummary();
            Debug.Log("[HomeScreen] Library refreshed after server import.");
        }

        private void ShowHome(bool refreshSummary = true)
        {
            _showHomeWhenReady = false;
            _homeShown = true;
            _homeShownFrame = Time.frameCount;
            _introSummaryPending = false;
            _openingDestination = null;
            _cardCovered = false;
            using (FrameSpans.Measure("home.show")) SetCanvasShown(true);
            _camera.enabled = true;
            _quitArmedUntil = -1f;
            // The next frame: the return's first frame already wakes the home (~9 ms read on a Dimensity 8100).
            _introSummaryPending = refreshSummary;

            StartIdle();
            _backdrop.ShowWallpaper().Forget();
            RestoreResident().Forget();
        }

        /// <summary>
        /// The canvas half of showing and hiding the home, with the camera switched by the caller. The
        /// canvas stays on once shown: deactivating the tree rebuilt every graphic on each return, and
        /// switching the canvas off and on still rebatched the whole home in the frame it came back
        /// (12.1). Hidden, the home is still (the idle motion stops), so a canvas left on behind its
        /// switched-off camera costs nothing; its gestures in progress are told it went away.
        /// </summary>
        private void SetCanvasShown(bool shown)
        {
            _raycaster.enabled = shown;
            if (shown) _canvas.enabled = true;
            else LibraryUi.RaisePageHidden(_canvas);
        }

        private async Cysharp.Threading.Tasks.UniTaskVoid RestoreResident()
        {
            int frame = _homeShownFrame;
            try
            {
                await Cysharp.Threading.Tasks.UniTask.NextFrame();
                if (this == null || !_homeShown || frame != _homeShownFrame || _companion?.IsOpen == true) return;
                var store = PlayerProfileStore.Local;
                if (!store.HasCompanions) return;
                var book = await System.Threading.Tasks.Task.Run(store.ReadCompanions);
                var packs = await MaterialPackStore.OpenSharedAsync();
                if (this == null || !_homeShown || frame != _homeShownFrame || _companion?.IsOpen == true) return;
                if (book.Rotation.Due(System.DateTime.Now))
                {
                    book = store.ReadCompanions();
                    HomeCompanionPanel.RotateIfDue(packs, book, System.DateTime.Now);
                }
                string key = CompanionBook.Identity(packs.Bind(packs.List().ActiveConfiguration()));
                if (this == null || !_homeShown || frame != _homeShownFrame || _companion?.IsOpen == true ||
                    !book.SettingsFor(key).Pinned) return;
                (_companion ??= new HomeCompanionPanel((RectTransform)_canvasRoot.transform, _view.CompanionDock)).ShowResident(book, key);
            }
            catch (Exception error) { Debug.LogWarning("[Companion] " + error.Message); }
        }

        private void HideHome()
        {
            _showHomeWhenReady = false;
            _homeShown = false;
            _openingDestination = null;
            _cardCovered = false;
            _splash.Stop();
            _idle.TryCancel();
            _idle = default;
            _about.Hide();
            _backdrop.ClearWallpaper();
            _companion?.Hide();
            _settings?.Hide();
            _camera.enabled = false;
            using (FrameSpans.Measure("home.hide")) SetCanvasShown(false);
        }

        private bool _libraryGlyphsWarmed;

        private void Update()
        {
            _companion?.Tick();
            if (_shopAfterRebuild != null)
            {
                // Back while the shop is still being built again goes where back from the shop goes: home.
                // Before, the key did nothing for the frames the rebuild took (X-E1 recheck).
                if (NativeInput.BackPressedThisFrame && !DialogBase.OwnsHardwareBack)
                {
                    _shopAfterRebuild = null;
                    _showHomeWhenReady = true;
                    return;
                }
                PrepareShopAfterRebuild();
                return;
            }
            if (_showHomeWhenReady)
            {
                if (_homeJacketsReady) ShowSettledHome(refreshSummary: false);
                return;
            }
            if (_homeShown)
            {
                if (_introSummaryPending && Time.frameCount > _homeShownFrame)
                {
                    _introSummaryPending = false;
                    using (FrameSpans.Measure("home.summary")) RefreshLibrarySummary();
                }
                if (_splash.IsPlaying)
                {
                    if (Application.isFocused)
                    {
                        _splash.Tick(Time.unscaledDeltaTime, _homeJacketsReady);
                    }
                }
                else if (_homeShownFrame < Time.frameCount)
                {
                    PrepareHomePage();
                }
            }

            if (!NativeInput.BackPressedThisFrame || DialogBase.OwnsHardwareBack) return;
            if (_clipboard != null && _clipboard.TryHandleBack()) return;
            if (_serverPlayCancellation != null)
            {
                _serverPlayCancellation.Cancel();
                return;
            }

            if (_navigating) return;

            if (_homeShown)
            {
                HandleHomeBack();
                return;
            }

            if (_packs != null && _packs.IsPresented)
            {
                if (!_packs.TryHandleBack())
                {
                    UiSound.Play(UiCue.Back);
                    ReturnFromPacks();
                }

                return;
            }

            if (_profile != null && _profile.IsPresented)
            {
                if (!_profile.TryHandleBack())
                {
                    UiSound.Play(UiCue.Back);
                    ReturnFromProfile();
                }

                return;
            }

            if (_dan != null && _dan.IsPresented)
            {
                if (!_dan.TryHandleBack())
                {
                    UiSound.Play(UiCue.Back);
                    ReturnFromDan();
                }

                return;
            }

            if (_clips != null && _clips.IsPresented)
            {
                if (!_clips.TryHandleBack())
                {
                    UiSound.Play(UiCue.Back);
                    ReturnFromClips();
                }

                return;
            }

            if (_achievements != null && _achievements.IsPresented)
            {
                if (!_achievements.TryHandleBack())
                {
                    UiSound.Play(UiCue.Back);
                    ReturnFromAchievements();
                }

                return;
            }

            if (_shop != null && _shop.IsPresented)
            {
                if (!_shop.TryHandleBack())
                {
                    UiSound.Play(UiCue.Back);
                    ReturnFromShop();
                }

                return;
            }

            if (_server != null && _server.IsPresented)
            {
                if (!_server.TryHandleBack())
                {
                    UiSound.Play(UiCue.Back);
                    ReturnFromServer();
                }

                return;
            }

            if (_library != null && _library.isActiveAndEnabled && !_library.TryHandleBack())
            {
                UiSound.Play(UiCue.Back);
                GoHome();
            }
        }

        private void HandleHomeBack()
        {
            if (_splash.IsPlaying)
            {
                _splash.Skip();
                return;
            }

            if (_settings != null && _settings.IsOpen)
            {
                _settings.Back();
                return;
            }

            if (_companion?.IsOpen == true)
            {
                _companion.Close();
                return;
            }

            if (_about.IsOpen)
            {
                _about.Hide();
                UiSound.Play(UiCue.Close);
                return;
            }

            if (Time.unscaledTime < _quitArmedUntil)
            {
                Application.Quit();
                return;
            }

            _quitArmedUntil = Time.unscaledTime + HomeTheme.Motion.QUIT_WINDOW;
            _view.ShowToast(L.T("再按一次返回键退出"));
        }

        // ---------------------------------------------------------------- idle clock

        /// <summary>
        /// One looping motion drives every idle animation on the page. Its value wraps each period;
        /// the page gets a continuous clock built from the loops, so nothing jumps at the wrap.
        /// </summary>
        private void StartIdle()
        {
            if (_idle.IsActive())
            {
                return;
            }

            _idleTime = 0d;
            _idleLast = 0f;
            float period = HomeTheme.Motion.IDLE_PERIOD;
            _idle = LMotion.Create(0f, period, period)
                .WithLoops(-1)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(OnIdle);
        }

        private void OnIdle(float time)
        {
            float elapsed = time - _idleLast;
            if (elapsed < 0f) elapsed += HomeTheme.Motion.IDLE_PERIOD;
            // A long frame or resuming the app should not fling the covers up the card.
            _idleTime += Mathf.Min(elapsed, 0.05f);
            _idleLast = time;
            TickIdle(_idleTime);
        }

        private void TickIdle(double time)
        {
            _backdrop.Tick(time);
            _view.Tick(time);
        }

        // ---------------------------------------------------------------- library summary

        /// <summary>
        /// Counts packages and plays, finds the last song played, and loads the jackets for the
        /// library card independently of the library page.
        /// </summary>
        /// <summary>
        /// How many different characters of the library's words the fonts take in one go. Past it a
        /// large library would rasterize thousands of glyphs in one frame and open more atlases; the
        /// rest are added by the labels that first show them.
        /// </summary>
        internal const int LIBRARY_WARM_GLYPHS = 1024;

        /// <summary>
        /// The different characters of the words the library shows about its songs, first songs first,
        /// up to <see cref="LIBRARY_WARM_GLYPHS"/>; descriptions, which it does not show, are left out.
        /// </summary>
        internal static string LibraryText(IReadOnlyList<SongPackageItem> items)
        {
            var seen = new HashSet<int>();
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < items.Count && seen.Count < LIBRARY_WARM_GLYPHS; i++)
            {
                var manifest = items[i]?.Entry?.Manifest;
                if (manifest == null) continue;
                foreach (string field in new[]
                         {
                             manifest.title, manifest.scoreTitle, manifest.composer, manifest.lyricist,
                             manifest.arranger, manifest.singer, manifest.userName
                         })
                {
                    if (string.IsNullOrEmpty(field)) continue;
                    for (int c = 0; c < field.Length && seen.Count < LIBRARY_WARM_GLYPHS; c++)
                    {
                        bool pair = char.IsHighSurrogate(field[c]) && c + 1 < field.Length && char.IsLowSurrogate(field[c + 1]);
                        int code = pair ? char.ConvertToUtf32(field[c], field[c + 1]) : field[c];
                        if (char.IsWhiteSpace(field[c]) || !seen.Add(code))
                        {
                            if (pair) c++;
                            continue;
                        }

                        text.Append(field[c]);
                        if (pair) text.Append(field[++c]);
                    }
                }
            }

            return text.ToString();
        }

        /// <summary>
        /// Puts the library's words into the fonts, once; called before the home is first drawn, where one
        /// long frame goes unseen. Reads the packages when <paramref name="items"/> is null.
        /// </summary>
        private void WarmLibraryGlyphs(IReadOnlyList<SongPackageItem> items)
        {
            if (_libraryGlyphsWarmed) return;
            _libraryGlyphsWarmed = true;
            using var span = FrameSpans.Measure("home.glyphs");
            try { LibraryUi.WarmGlyphs(LibraryText(items ?? _context.Packages.LoadItems())); }
            catch (Exception exception) { Debug.LogWarning("[Home] Could not warm the glyphs: " + exception.Message); }
        }

        private void RefreshLibrarySummary()
        {
            using (FrameSpans.Measure("home.profile")) RefreshProfileSummary();
            _homeJacketsReady = false;
            CancelJacketLoad();
            IReadOnlyList<SongPackageItem> items;
            IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history;
            try
            {
                using (FrameSpans.Measure("home.readPackages")) items = _context.Packages.LoadItems();
                using (FrameSpans.Measure("home.readHistory")) history = CustomMusicScorePlayHistoryStorage.LoadSummaries();
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Home] Could not read the library: " + exception.Message);
                _view.SetSummary(HomeLibrarySummary.Empty);
                _homeJacketsReady = true;
                return;
            }

            try
            {
                ShowLibrarySummary(items, history);
            }
            catch (Exception exception)
            {
                // The splash and the intro-less start both wait for _homeJacketsReady: a failure here
                // must not leave it false, or the home never opens (R-I10).
                Debug.LogException(exception);
                _view.SetSummary(HomeLibrarySummary.Empty);
                _homeJacketsReady = true;
            }
        }

        private void ShowLibrarySummary(IReadOnlyList<SongPackageItem> items, IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history)
        {
            WarmLibraryGlyphs(items);

            var played = new List<(SongPackageItem Item, DateTimeOffset When)>();
            int plays = 0;
            // Copies of one chart (the same file, or one chart on two servers) share a summary: its plays count once.
            var counted = new HashSet<CustomMusicScorePlayHistorySummary>();
            for (int i = 0; i < items.Count; i++)
            {
                SongPackageItem item = items[i];
                CustomMusicScorePlayHistorySummary summary = LibraryModel.SummaryOf(item, history);
                if (summary == null)
                {
                    continue;
                }

                if (counted.Add(summary)) plays += summary.PlayCount;
                if (DateTimeOffset.TryParse(summary.LastPlayedAtUtc, out DateTimeOffset when))
                {
                    played.Add((item, when));
                }
            }

            played.Sort((a, b) => b.When.CompareTo(a.When));
            SongPackageItem recent = played.Count > 0 ? played[0].Item : null;
            string recentWhen = played.Count > 0 ? DescribeWhen(played[0].When) : null;
            _view.SetSummary(new HomeLibrarySummary(
                items.Count, plays, recent != null ? LibraryModel.BuildTitle(recent) : null, recentWhen));

            // Jackets: the songs played most recently first, then the newest imports.
            var jackets = new List<SongPackageItem>();
            foreach ((SongPackageItem item, DateTimeOffset _) in played)
            {
                AddJacket(jackets, item);
            }

            var rest = new List<SongPackageItem>(items);
            rest.Sort((a, b) => b.ImportedAt.CompareTo(a.ImportedAt));
            foreach (SongPackageItem item in rest)
            {
                AddJacket(jackets, item);
            }

            _jacketLoad = new CancellationTokenSource();
            LoadJacketsAsync(jackets, recent, _jacketLoad.Token).Forget();
        }

        /// <summary>Reads the profile for the 个人信息 card; a profile that cannot be read says so on the card.</summary>
        private void RefreshProfileSummary()
        {
            try
            {
                PlayerProfileStore store = ProfileStore;
                PlayerProfileSnapshot snapshot;
                using (FrameSpans.Measure("profile.read")) snapshot = store.Read();
                int plays;
                using (FrameSpans.Measure("profile.history")) plays = store.ReadHistory(0, 1).TotalCount;
                _view.SetProfile(new HomeProfileSummary(snapshot.Appearance.Nickname, snapshot.Appearance.AvatarId,
                    snapshot.RankingScore, snapshot.RankingTier, snapshot.Best30.Entries.Count, plays, MedalLook.Of(snapshot.WornMedals), false));
                _view.SetShopStatus(L.T("金币 {0}", ProfileCopy.Number(snapshot.Coins)));
                int courses;
                using (FrameSpans.Measure("profile.dan")) courses = store.ReadDanDefinitions().Count;
                // L10N: 首页段位卡片底部的状态胶囊，约 10 个汉字宽
                _view.SetDanStatus(courses == 0
                    ? L.T("开始挑战")
                    : L.N("{0} 套段位  ·  已通过 {1} 套", "{0} 套段位  ·  已通过 {1} 套", courses, snapshot.EarnedDanIds.Count));
                int goals = 0;
                int unlocked = 0;
                int claimable = 0;
                IReadOnlyList<AchievementProgress> progress;
                using (FrameSpans.Measure("profile.achievements")) progress = store.ReadAchievements();
                _achievements?.InvalidatePreparedProgress(progress);
                foreach (AchievementSeries series in AchievementSeries.Group(progress))
                {
                    goals += series.Steps.Count;
                    unlocked += series.UnlockedCount;
                    if (series.State == AchievementState.Claimable) claimable++;
                }

                _view.SetAchievementStatus(unlocked, goals, claimable);
            }
            catch (Exception exception)
            {
                _view.SetShopStatus(L.T("余额读取失败"));
                Debug.LogWarning("[Home] Could not read the player profile: " + exception.Message);
                _view.SetProfile(new HomeProfileSummary(HomeProfileSummary.Empty.Nickname, ProfileAvatars.DEFAULT_ID, 0L, 0, 0, 0, null, true));
            }
        }

        private static void AddJacket(List<SongPackageItem> jackets, SongPackageItem item)
        {
            if (jackets.Count < MARQUEE_JACKETS && item?.Entry != null && item.HasJacket && !jackets.Contains(item))
            {
                jackets.Add(item);
            }
        }

        private async UniTaskVoid LoadJacketsAsync(List<SongPackageItem> items, SongPackageItem recent, CancellationToken cancellationToken)
        {
            var sprites = new List<Sprite>(items.Count);
            try
            {
                foreach (SongPackageItem item in items)
                {
                    JacketThumbnail thumbnail = await _thumbnails.LoadAsync(item.Entry.JacketPath, item.LastWriteTime.Ticks, cancellationToken);
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    if (thumbnail.Sprite == null)
                    {
                        continue;
                    }

                    sprites.Add(thumbnail.Sprite);
                    if (item == recent || (recent == null && sprites.Count == 1))
                    {
                        _view.SetRecentJacket(item == recent ? thumbnail.Sprite : null);
                        _view.SetAccent(thumbnail.Palette.Accent, thumbnail.Palette.Glow);
                        _backdrop.SetAccent((Color)thumbnail.Palette.Glow, 0.35f);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _view.SetMarquee(sprites.ToArray());
            _homeJacketsReady = true;
        }

        private void CancelJacketLoad()
        {
            if (_jacketLoad == null)
            {
                return;
            }

            _jacketLoad.Cancel();
            _jacketLoad.Dispose();
            _jacketLoad = null;
        }

        /// <summary>"刚刚", "12 分钟前", "3 小时前", "2 天前", or the date for anything older than a week.</summary>
        internal static string DescribeWhen(DateTimeOffset when)
        {
            TimeSpan ago = DateTimeOffset.UtcNow - when;
            if (ago.TotalMinutes < 1d)
            {
                return L.T("刚刚");
            }

            if (ago.TotalHours < 1d)
            {
                return L.N("{0} 分钟前", "{0} 分钟前", (int)ago.TotalMinutes);
            }

            if (ago.TotalDays < 1d)
            {
                return L.N("{0} 小时前", "{0} 小时前", (int)ago.TotalHours);
            }

            if (ago.TotalDays < 7d)
            {
                return L.N("{0} 天前", "{0} 天前", (int)ago.TotalDays);
            }

            return when.ToLocalTime().ToString("yyyy-MM-dd");
        }

        // ---------------------------------------------------------------- lifetime

        private static Camera CreateCamera()
        {
            var cameraObject = new GameObject("HomeScreenCamera", typeof(Camera));
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = LibraryTheme.Colors.Ground;
            camera.cullingMask = ~0;
            camera.depth = 101f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            return camera;
        }

        private void OnApplicationPause(bool paused)
        {
            // Android may never run OnDestroy, so the pause is where a session's glyphs are kept.
            if (paused) LibraryUi.SaveGlyphCache();
        }

        private void OnDestroy()
        {
            _backdrop?.ClearWallpaper();
            _companion?.Dispose();
            LibraryUi.SaveGlyphCache();
            if (ServerChartDownloads.Current != null)
            {
                ServerChartDownloads.Current.StatusChanged -= ShowServerStatus;
                ServerChartDownloads.Current.Imported -= OnServerImported;
            }
            if (Current == this)
            {
                Current = null;
            }

            if (_library != null)
            {
                _library.BackRequested -= GoHome;
            }

            if (_packs != null)
            {
                _packs.BackRequested -= ReturnFromPacks;
            }

            if (_profile != null)
            {
                _profile.BackRequested -= ReturnFromProfile;
                _profile.DataChanged -= OnProfileChanged;
            }

            if (_dan != null)
            {
                _dan.BackRequested -= ReturnFromDan;
            }

            if (_achievements != null)
            {
                _achievements.BackRequested -= ReturnFromAchievements;
            }

            if (_shop != null)
            {
                _shop.BackRequested -= ReturnFromShop;
                _shop.ThemeChanged -= OnThemeChanged;
            }

            if (_clips != null)
            {
                _clips.BackRequested -= ReturnFromClips;
            }

            if (_server != null)
            {
                _server.BackRequested -= ReturnFromServer;
                _server.PlayRequested -= OnServerPlayRequested;
                _server.LibraryChanged -= OnServerImported;
            }

            _serverPlayCancellation?.Cancel();
            _idle.TryCancel();
            CancelJacketLoad();
            _splash?.Dispose();
            _view?.Dispose();
            _about?.Dispose();
            _thumbnails?.Dispose();
            if (_camera != null)
            {
                Destroy(_camera.gameObject);
            }
        }
    }
}
