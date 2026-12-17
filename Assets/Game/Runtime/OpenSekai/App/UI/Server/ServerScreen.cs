using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using LitMotion;
using LitMotion.Extensions;
using Newtonsoft.Json.Linq;
using OpenSekai.App.Server;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;
using Sekai;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The 服务器 part of the app: the list of saved servers, and for a Sonolus server its level
    /// home page, searches and level pages, all drawn by the game. Website servers open in the mobile
    /// browser overlay or in the system browser on desktop. Like the home page
    /// and the library it builds its own camera and canvas and shares the Library scene with them;
    /// only one of the three is drawn at a time.
    /// The home page decides when it comes and goes (<see cref="SetPresented"/>,
    /// <see cref="PlayExit"/>); inside, pages stack and slide.
    /// </summary>
    public sealed class ServerScreen : HomePageScreen
    {
        private const float PUSH_OFFSET = 64f;

        /// <summary>Said once per server, after <see cref="ServerSupportHints.HINT_DAY"/> days of use; no link, the server's own announcements say how.</summary>
        internal static string SupportHint => L.N(
            "这已经是你第 {0} 天访问这个服务器了，它由第三方运营，维持服务需要成本。\n如果你喜欢这里，可以点开首页顶部的公告，了解怎样支持他们。",
            "这已经是你第 {0} 天访问这个服务器了，它由第三方运营，维持服务需要成本。\n如果你喜欢这里，可以点开首页顶部的公告，了解怎样支持他们。",
            ServerSupportHints.HINT_DAY);
        private const float SUPPORT_HINT_SECONDS = 9f;

        private readonly List<ServerPage> _pages = new List<ServerPage>();
        private Camera _camera;
        private GameObject _canvasRoot;
        private GraphicRaycaster _raycaster;
        private CanvasGroup _pagesGroup;
        private LibrarySettingsPanel _settings;
        private ResultPage _result;
        private TemporarySongPackage _temporaryPlay;
        private Image _glowMain;
        private Image _glowSecondary;
        private Image _curtain;
        private MotionHandle _curtainMotion;
        private MotionHandle _glowMotion;
        private MotionHandle _pushMotion;
        private Color _glow;
        private Color _accent;
        private UiToast _toast;
        private bool _presented;
        private ServerPage _exitPage;
        private HomeDestination? _exitTo;

        /// <summary>The list page's back button (and back from it): leave the server part.</summary>
        internal event Action BackRequested;

        /// <summary>Starts an installed package by directory, title and play mode.</summary>
        internal readonly struct PlayRequest
        {
            internal readonly string PackageDirectory;
            internal readonly string Title;
            internal readonly bool IsAuto;
            internal readonly TemporarySongPackage Temporary;
            internal readonly RankingSettlement RetryFrom;
            internal readonly PracticePlan Practice;

            internal PlayRequest(string directory, string title, bool isAuto, TemporarySongPackage temporary,
                RankingSettlement retryFrom = null, PracticePlan practice = null)
            {
                PackageDirectory = directory;
                Title = title;
                IsAuto = isAuto;
                Temporary = temporary;
                RetryFrom = retryFrom;
                Practice = practice;
            }
        }

        internal event Action<PlayRequest> PlayRequested;

        private void RaisePlayRequested(PlayRequest request) => PlayRequested?.Invoke(request);

        /// <summary>A download added or replaced a package in the library.</summary>
        internal event Action LibraryChanged;

        internal bool IsPresented => _presented;

        internal RectTransform PageHost { get; private set; }

        /// <summary>Above the pages: modal cards.</summary>
        internal RectTransform ModalLayer { get; private set; }

        /// <summary>Above the modals: dropdown lists.</summary>
        internal RectTransform Overlay { get; private set; }

        /// <summary>The saved servers; tests swap in one kept in a temporary folder.</summary>
        internal ServerRegistry Registry { get; set; }

        /// <summary>Days each server was opened, for the support hint; null (screenshot runs) counts nothing.</summary>
        internal ServerSupportHints SupportHints { get; set; }
        internal SonolusLevelInstaller Installer { get; private set; }
        internal RemoteCovers Covers { get; set; }
        internal SonolusPreviewPlayer Preview { get; private set; }

        /// <summary>Accent of the current cover, for buttons and selection.</summary>
        internal Color32 Accent => (Color32)_accent;

        internal Sprite CurrentCover => (Top as SonolusLevelPage)?.Cover;

        internal static ServerScreen Create(bool deferBuild = false)
        {
            var host = new GameObject("ServerScreen");
            ServerScreen screen = host.AddComponent<ServerScreen>();
            screen.BeginLayout(screen.Build(), deferBuild);
            return screen;
        }

        // ---------------------------------------------------------------- presentation

        /// <summary>Brings the server part on screen (on the list page) or takes it off.</summary>
        /// <param name="animate">Coming on: rise out of the ground-colored curtain.</param>
        internal override void SetPresented(bool presented, bool animate)
        {
            FinishBuild();
            _presented = presented;
            _curtainMotion.TryCancel();
            _curtainMotion = default;
            _curtain.gameObject.SetActive(false);
            _camera.enabled = presented;
            _raycaster.enabled = presented;
            if (!presented)
            {
                _settings?.Hide();
                _result?.Hide();
            }
            // The camera, not the canvas: once shown or drawn ahead the canvas stays on (12.1).
            ShowCanvas(presented);
            if (!presented)
            {
                Preview.Stop(false);
                _toast.Hide();
                Top?.OnHidden();
                return;
            }

            Top.OnShown();

            if (!animate)
            {
                return;
            }

            _curtain.gameObject.SetActive(true);
            _curtain.transform.SetAsLastSibling();
            _curtainMotion = LMotion.Create(1f, 0f, LibraryTheme.Motion.SLOW)
                .WithEase(LibraryTheme.Motion.FADE_EASE)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() => _curtain.gameObject.SetActive(false))
                .Bind(alpha => _curtain.color = WithAlpha(LibraryTheme.Colors.Ground, alpha));
            Top?.PlayEnter();
        }

        /// <summary>Lowers the curtain over the page, then runs <paramref name="onCovered"/>.</summary>
        internal void PlayExit(Action onCovered)
        {
            if (!_presented)
            {
                onCovered?.Invoke();
                return;
            }

            Preview.Stop();
            _curtainMotion.TryCancel();
            _curtain.gameObject.SetActive(true);
            _curtain.transform.SetAsLastSibling();
            _curtain.raycastTarget = true;
            _curtainMotion = LMotion.Create(0f, 1f, LibraryTheme.Motion.STANDARD)
                .WithEase(LibraryTheme.Motion.EXIT_EASE)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() =>
                {
                    _curtainMotion = default;
                    onCovered?.Invoke();
                })
                .Bind(alpha => _curtain.color = WithAlpha(LibraryTheme.Colors.Ground, alpha));
        }

        /// <summary>
        /// The Android back key: closes what is open on the top page, else goes back a page.
        /// False on the list page with nothing open, where back leaves the server part.
        /// </summary>
        internal bool TryHandleBack()
        {
            if (_curtainMotion.IsActive() || _pushMotion.IsActive())
            {
                return true;
            }

            if (_result != null && _result.IsOpen)
            {
                _result.Dismiss();
                return true;
            }

            if (_settings != null && _settings.IsOpen)
            {
                _settings.Back();
                return true;
            }

            ServerPage top = Top;
            if (top != null && top.TryHandleBack())
            {
                return true;
            }

            if (top != null && top == _exitPage)
            {
                return false;
            }

            if (_pages.Count > 1)
            {
                UiSound.Play(UiCue.Back);
                Pop();
                return true;
            }

            return false;
        }

        // ---------------------------------------------------------------- navigation for pages

        internal ServerPage Top => _pages.Count > 0 ? _pages[_pages.Count - 1] : null;

        internal void Push(ServerPage page, bool animate = true)
        {
            ServerPage previous = Top;
            _pages.Add(page);
            previous?.OnHidden();
            page.Root.gameObject.SetActive(true);
            page.OnShown();
            if (previous == null || !animate)
            {
                if (previous != null)
                {
                    previous.Root.gameObject.SetActive(false);
                }

                page.Group.alpha = 1f;
                page.Root.anchoredPosition = Vector2.zero;
                return;
            }

            Slide(previous, page, true);
        }

        internal void OpenSettings()
        {
            if (_settings == null) _settings = LibrarySettingsPanel.Create(ModalLayer, null);
            _settings.transform.SetAsLastSibling();
            _settings.Show();
        }

        /// <summary>Goes back one page; from the list page, leaves the server part.</summary>
        internal void Back()
        {
            if (_pages.Count <= 1 || Top == _exitPage)
            {
                BackRequested?.Invoke();
                return;
            }

            Pop();
        }

        internal void Pop()
        {
            if (_pages.Count <= 1)
            {
                return;
            }

            ServerPage leaving = Top;
            _pages.RemoveAt(_pages.Count - 1);
            if (leaving == _exitPage)
            {
                _exitPage = null;
                _exitTo = null;
            }

            leaving.OnHidden();
            ServerPage showing = Top;
            showing.Root.gameObject.SetActive(true);
            showing.OnShown();
            Slide(leaving, showing, false, () => leaving.Dispose());
        }

        /// <summary>Opens a saved server: a Sonolus server in its own pages, a website in the WebView.</summary>
        internal void OpenServer(ServerEntry entry)
        {
            if (entry == null)
            {
                return;
            }

            if (entry.Kind == ServerKind.WebView)
            {
                UiSound.Play(UiCue.Forward);
                ServerChartDownloads.Open(entry.Address, entry.Name);
                return;
            }

            if (!SonolusServerAddress.TryParse(entry.Address, out SonolusServerAddress address, out _, out string error))
            {
                ShowToast(error);
                UiSound.Play(UiCue.Error);
                return;
            }

            UiSound.Play(UiCue.Forward);
            Push(new SonolusBrowsePage(this, new SonolusSession(entry, address, Registry)));
            SuggestSupport(entry);
        }

        /// <summary>Counts the day the player opened <paramref name="entry"/>; on the day it is due, says once that someone runs the server.</summary>
        private void SuggestSupport(ServerEntry entry)
        {
            if (SupportHints == null) return;
            bool allowed = ApplicationLocalSettings.LoadFromStorage().ShowServerSupportHints;
            if (SupportHints.RecordVisit(entry.Address, DateTime.Now, allowed))
            {
                _toast.Show(SupportHint, SUPPORT_HINT_SECONDS);
            }
        }

        internal void OpenLevel(SonolusSession session, SonolusLevel level)
        {
            if (level == null)
            {
                return;
            }

            UiSound.Play(UiCue.Forward);
            Push(new SonolusLevelPage(this, session, level));
        }

        /// <summary>
        /// Opens a level by its link, on a saved server's session when one matches. With
        /// <paramref name="leaveOnBack"/>, back from the level leaves the server part (to
        /// <see cref="ExitDestination"/>) instead of going to the page under it, as when it was
        /// opened from outside the server part; off screen, it is put on top without sliding in.
        /// </summary>
        internal void OpenLevelLink(SonolusServerAddress address, string levelName, bool leaveOnBack, HomeDestination? leaveTo = null,
            Func<string, System.Threading.CancellationToken, Cysharp.Threading.Tasks.UniTask<SonolusLevelDetails>> getDetails = null)
        {
            FinishBuild();
            ServerEntry entry = null;
            foreach (ServerEntry saved in Registry.Servers)
            {
                if (saved.Kind == ServerKind.Sonolus && SonolusServerAddress.TryParse(saved.Address, out SonolusServerAddress savedAddress, out _, out _)
                    && savedAddress.Equals(address))
                {
                    entry = saved;
                    break;
                }
            }

            entry ??= new ServerEntry("link:" + address.Key, ServerKind.Sonolus, address.Host, address.BaseUrl);
            var level = SonolusLevel.From(new Newtonsoft.Json.Linq.JObject { ["name"] = levelName });
            var page = new SonolusLevelPage(this, new SonolusSession(entry, address), level, getDetails);
            _exitPage = leaveOnBack ? page : null;
            _exitTo = leaveOnBack ? leaveTo : null;
            if (_presented)
            {
                UiSound.Play(UiCue.Forward);
                Push(page);
                return;
            }

            ServerPage previous = Top;
            _pages.Add(page);
            if (previous != null) previous.Root.gameObject.SetActive(false);
            page.Root.gameObject.SetActive(true);
            page.Group.alpha = 1f;
            page.Root.anchoredPosition = Vector2.zero;
        }

        /// <summary>Where back from a level opened from outside leaves to; null for the home page or when none is open.</summary>
        internal HomeDestination? ExitDestination => _exitPage != null ? _exitTo : null;

        /// <summary>True while a level opened from outside is in the pages.</summary>
        internal bool HasExitPage => _exitPage != null;

        /// <summary>Off screen, takes away the level opened from outside, leaving the pages as they were before it.</summary>
        internal void DropExitPage()
        {
            if (_exitPage == null) return;
            int at = _pages.IndexOf(_exitPage);
            _exitPage = null;
            _exitTo = null;
            if (at <= 0) return;
            for (int i = _pages.Count - 1; i >= at; i--)
            {
                ServerPage page = _pages[i];
                _pages.RemoveAt(i);
                page.Dispose();
            }

            Top.Root.gameObject.SetActive(true);
            Top.Group.alpha = 1f;
            Top.Root.anchoredPosition = Vector2.zero;
        }

        /// <summary>True while a card is open over the pages (settings, a result, a form).</summary>
        internal bool HasOpenCard
        {
            get
            {
                if (ModalLayer == null) return false;
                foreach (Transform child in ModalLayer)
                {
                    if (child.gameObject.activeSelf) return true;
                }

                return false;
            }
        }

        internal void RequestPlay(string packageDirectory, string title, TemporarySongPackage temporary = null)
        {
            _temporaryPlay = temporary;
            RaisePlayRequested(new PlayRequest(packageDirectory, title, false, temporary));
        }

        internal void ShowResult(PlayResult result)
        {
            if (result == null) return;
            if (_result == null)
            {
                _result = ResultPage.Create(ModalLayer,
                retry => RaisePlayRequested(new PlayRequest(retry.PackageDirectory, retry.Title, retry.IsAuto, _temporaryPlay, retry.Settlement)),
                L.T("返回服务器"),
                (original, plan) => RaisePlayRequested(new PlayRequest(original.PackageDirectory, original.Title, false, _temporaryPlay,
                    practice: plan)));
                _result.OnClose = () => _temporaryPlay = null;
            }

            _result.transform.SetAsLastSibling();
            _result.Show(result, CurrentCover, Accent);
        }

        internal void RaiseLibraryChanged() => LibraryChanged?.Invoke();

        internal void ShowToast(string message) => _toast.Show(message);

        /// <summary>Moves the background glow to a cover's colors.</summary>
        internal void SetPalette(JacketPalette palette)
        {
            Color fromGlow = _glow;
            Color fromAccent = _accent;
            _glowMotion.TryCancel();
            _glowMotion = LMotion.Create(0f, 1f, LibraryTheme.Motion.SLOW)
                .WithEase(LibraryTheme.Motion.FADE_EASE)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(value =>
                {
                    _glow = Color.Lerp(fromGlow, palette.Glow, value);
                    _accent = Color.Lerp(fromAccent, palette.Accent, value);
                    ApplyGlow();
                });
        }

        // ---------------------------------------------------------------- building

        private IEnumerator<object> Build()
        {
            Registry = ServerRegistry.Shared;
            SupportHints = ServerSupportHints.Shared;
            Installer = SonolusLevelInstaller.Shared;
            Covers = new RemoteCovers();
            Preview = gameObject.AddComponent<SonolusPreviewPlayer>();

            _camera = CreateCamera();
            _camera.enabled = false;
            _camera.transform.SetParent(transform, false);
            _canvasRoot = new GameObject("ServerCanvas", typeof(RectTransform));
            _canvasRoot.SetActive(false);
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
            _raycaster.enabled = false;
            // Set up while inactive, so the scaler's OnEnable sees its settings and sizes the canvas now;
            // then active with the canvas off, so each piece pays for its first layout in the build step
            // that makes it and showing the page only switches the canvas on.
            _canvasRoot.SetActive(true);
            canvas.enabled = false;
            PageCanvas = canvas;

            yield return null;
            var root = (RectTransform)_canvasRoot.transform;
            Image background = LibraryUi.CreateImage("Background", root, LibraryTheme.Colors.Ground);
            LibraryUi.Stretch(background.rectTransform);
            _glowMain = LibraryUi.CreateImage("GlowMain", root, Color.clear);
            _glowMain.sprite = LibraryShapes.Glow();
            _glowMain.raycastTarget = false;
            LibraryWidgets.Place(_glowMain.rectTransform, new Vector2(1f, 1f), new Vector2(0.5f, 0.5f),
                new Vector2(-380f, -340f), new Vector2(1900f, 1900f));
            _glowSecondary = LibraryUi.CreateImage("GlowSecondary", root, Color.clear);
            _glowSecondary.sprite = LibraryShapes.Glow();
            _glowSecondary.raycastTarget = false;
            LibraryWidgets.Place(_glowSecondary.rectTransform, new Vector2(0.2f, 0f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -120f), new Vector2(1200f, 1200f));
            JacketPalette palette = JacketPalette.Default;
            _glow = (Color)HomeTheme.Colors.Periwinkle * 0.45f;
            _glow.a = 1f;
            _accent = (Color)palette.Accent;
            ApplyGlow();

            yield return null;
            PageHost = LibraryUi.CreateRect("Pages", root);
            LibraryUi.Stretch(PageHost);
            _pagesGroup = PageHost.gameObject.AddComponent<CanvasGroup>();
            ModalLayer = LibraryUi.CreateRect("Modals", root);
            LibraryUi.Stretch(ModalLayer);
            Overlay = LibraryUi.CreateRect("Overlay", root);
            LibraryUi.Stretch(Overlay);
            _toast = new UiToast(root, 48f, HomeTheme.Colors.Periwinkle);

            _curtain = LibraryUi.CreateImage("Curtain", root, LibraryTheme.Colors.Ground);
            LibraryUi.Stretch(_curtain.rectTransform);
            _curtain.raycastTarget = true;
            _curtain.gameObject.SetActive(false);

            if (ServerChartDownloads.Current != null)
            {
                ServerChartDownloads.Current.StatusChanged += OnWebDownloadStatus;
            }
            yield return null;
            var list = new ServerListPage(this);
            _pages.Add(list);
            foreach (var step in list.Build()) yield return step;
        }

        private void OnWebDownloadStatus(string message)
        {
            if (_presented)
            {
                ShowToast(message);
            }
        }

        private void Slide(ServerPage from, ServerPage to, bool forward, Action onDone = null)
        {
            _pushMotion.TryCancel();
            _pagesGroup.blocksRaycasts = false;
            float direction = forward ? 1f : -1f;
            _pushMotion = LMotion.Create(0f, 1f, LibraryTheme.Motion.STANDARD + 0.06f)
                .WithEase(Ease.OutCubic)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(Finish)
                .WithOnCancel(Finish)
                .Bind(t =>
                {
                    float fade = Mathf.Clamp01(t * 1.6f);
                    from.Group.alpha = 1f - fade;
                    from.Root.anchoredPosition = new Vector2(-direction * PUSH_OFFSET * 0.5f * t, 0f);
                    to.Group.alpha = t;
                    to.Root.anchoredPosition = new Vector2(direction * PUSH_OFFSET * (1f - t), 0f);
                });

            void Finish()
            {
                _pagesGroup.blocksRaycasts = true;
                from.Root.anchoredPosition = Vector2.zero;
                from.Group.alpha = 1f;
                if (from.Root != null)
                {
                    from.Root.gameObject.SetActive(false);
                }

                to.Group.alpha = 1f;
                to.Root.anchoredPosition = Vector2.zero;
                onDone?.Invoke();
            }
        }

        private void ApplyGlow()
        {
            _glowMain.color = new Color(_glow.r, _glow.g, _glow.b, 0.62f);
            _glowSecondary.color = new Color(_accent.r, _accent.g, _accent.b, 0.08f);
        }

        private static Color WithAlpha(Color32 color, float alpha)
        {
            Color value = color;
            value.a = alpha;
            return value;
        }

        private static Camera CreateCamera()
        {
            var cameraObject = new GameObject("ServerScreenCamera", typeof(Camera));
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = LibraryTheme.Colors.Ground;
            camera.cullingMask = ~0;
            camera.depth = 102f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            return camera;
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (ServerChartDownloads.Current != null)
            {
                ServerChartDownloads.Current.StatusChanged -= OnWebDownloadStatus;
            }

            _curtainMotion.TryCancel();
            _glowMotion.TryCancel();
            _pushMotion.TryCancel();
            _toast?.Dispose();
            for (int i = _pages.Count - 1; i >= 0; i--)
            {
                _pages[i].Dispose();
            }

            _pages.Clear();
            Covers?.Dispose();
            if (_camera != null)
            {
                Destroy(_camera.gameObject);
            }
        }
    }

    /// <summary>One page of the server part: a full-screen rect the screen slides in and out.</summary>
    internal abstract class ServerPage : IDisposable
    {
        private bool _disposed;

        protected ServerPage(ServerScreen screen, string name)
        {
            Screen = screen;
            Root = LibraryUi.CreateRect(name, screen.PageHost);
            LibraryUi.Stretch(Root);
            Group = Root.gameObject.AddComponent<CanvasGroup>();
        }

        protected ServerScreen Screen { get; }
        internal RectTransform Root { get; }
        internal CanvasGroup Group { get; }
        internal bool IsDisposed => _disposed;

        /// <summary>The page became the top page.</summary>
        internal virtual void OnShown()
        {
        }

        /// <summary>Another page covered it, or it is leaving.</summary>
        internal virtual void OnHidden()
        {
        }

        /// <summary>The page's content cascades in, as the screen rises.</summary>
        internal virtual void PlayEnter()
        {
        }

        /// <summary>Closes something open on the page for the back key; false when nothing was.</summary>
        internal virtual bool TryHandleBack() => false;

        /// <summary>
        /// Whether a refresh of <paramref name="list"/> (its button or a pull) may go now
        /// (<see cref="SonolusSession.CanRefresh"/>); if not, a toast says how long to wait.
        /// </summary>
        protected bool MayRefresh(SonolusSession session, string list)
        {
            if (session.CanRefresh(list, out int secondsLeft)) return true;
            Screen.ShowToast(L.N("刚刚刷新过，{0} 秒后才能再刷新。", "刚刚刷新过，{0} 秒后才能再刷新。", secondsLeft));
            return false;
        }

        /// <summary>A refresh went out. What it replaces stays on screen until the answer comes, so this is all that shows.</summary>
        protected void ShowRefreshing() => Screen.ShowToast(L.T("正在刷新…"));

        /// <summary>A refresh failed, and what was on screen stayed. Nothing asks again by itself.</summary>
        protected void ShowRefreshFailed(string message) => Screen.ShowToast(L.T("没能刷新：{0}", message));

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            OnDispose();
            if (Root != null)
            {
                UnityEngine.Object.Destroy(Root.gameObject);
            }
        }

        protected virtual void OnDispose()
        {
        }
    }

    /// <summary>A Sonolus server opened from the list: its client and what was read from it.</summary>
    internal sealed class SonolusSession
    {
        /// <param name="registry">Where a card read on this visit is kept; null keeps it on the entry alone.</param>
        internal SonolusSession(ServerEntry entry, SonolusServerAddress address, ServerRegistry registry = null)
        {
            Entry = entry;
            Address = address;
            _registry = registry;
            Info = entry.Card != null ? SonolusServerInfo.From(entry.Card) : null;
            List<KeyValuePair<string, string>> configuration = entry.ConfigurationQuery;
            // Settings saved before the limit, or edited by hand, that would make every request too long go unsent.
            Client = new SonolusClient(address)
            {
                Configuration = SonolusClient.FitsConfiguration(configuration) ? configuration : null
            };
        }

        internal ServerEntry Entry { get; }
        internal SonolusServerAddress Address { get; }
        internal SonolusClient Client { get; }
        internal SonolusLevelsInfo LevelsInfo { get; set; }

        /// <summary>The server's own card (<c>/info</c>), as the server list keeps it (<see cref="ServerEntry.Card"/>): its
        /// description fills the notice at the top of the home page, its configuration the 服务器设置 card. Null while the
        /// list has none (<see cref="NeedsCard"/>, or a read that failed).</summary>
        internal SonolusServerInfo Info { get; set; }

        /// <summary>Read when the 公告 page was first opened on this visit; null until then.</summary>
        internal SonolusAnnouncements Announcements { get; set; }

        internal string Title => Entry.Name;

        /// <summary>Post texts kept for the visit at most; the oldest goes first.</summary>
        internal const int MAX_KEPT_POSTS = 32;

        private readonly ServerRegistry _registry;
        private readonly CancellationTokenSource _closed = new CancellationTokenSource();
        private readonly Dictionary<string, SonolusPostDetails> _posts = new Dictionary<string, SonolusPostDetails>(StringComparer.Ordinal);
        private readonly Queue<string> _postOrder = new Queue<string>();
        private readonly Dictionary<string, float> _lastAsked = new Dictionary<string, float>(StringComparer.Ordinal);

        /// <summary>How long after a list was last asked for (opened or refreshed) its refresh waits.</summary>
        internal const float REFRESH_COOLDOWN_SECONDS = 10f;

        /// <summary>Seconds, for <see cref="CanRefresh"/>; tests set their own.</summary>
        internal Func<float> Clock { get; set; } = () => Time.realtimeSinceStartup;

        /// <summary>Notes that <paramref name="list"/> (a page's own name for one of its lists) was asked for just now.</summary>
        internal void MarkAsked(string list) => _lastAsked[list] = Clock();

        /// <summary>
        /// Whether <paramref name="list"/> may be refreshed now: at most once every <see cref="REFRESH_COOLDOWN_SECONDS"/>,
        /// counted from when it was last asked for, so neither a button nor a pull can send the same request in a burst.
        /// Retrying after a failure is not a refresh and does not wait. Kept for the visit, past the page.
        /// </summary>
        internal bool CanRefresh(string list, out int secondsLeft)
        {
            secondsLeft = 0;
            if (!_lastAsked.TryGetValue(list, out float asked)) return true;
            float left = REFRESH_COOLDOWN_SECONDS - (Clock() - asked);
            if (left <= 0f) return true;
            secondsLeft = Mathf.CeilToInt(left);
            return false;
        }

        // Reads on their way. A completion source, not a preserved task: a preserved task remembers its result once it
        // has one, but while it runs it still takes a single waiter, and here several wait on one read. It always ends
        // with a value: the failure is carried in it, since nobody may be waiting when it fails, and an exception no one
        // observed would be reported later, wherever the garbage collector happens to find it.
        private readonly Dictionary<string, UniTaskCompletionSource<(SonolusPostDetails value, Exception error)>> _postReads =
            new Dictionary<string, UniTaskCompletionSource<(SonolusPostDetails value, Exception error)>>(StringComparer.Ordinal);
        private UniTaskCompletionSource<(SonolusServerInfo value, Exception error)> _infoRead;

        /// <summary>
        /// A server saved before cards were kept, never asked for one: the first visit asks once
        /// (<see cref="MarkCardRequested"/> first, so a read that fails is not repeated on later visits either).
        /// </summary>
        internal bool NeedsCard => Info == null && !Entry.CardRequested;

        /// <summary>Notes in the server list that the card is being asked for, before it is.</summary>
        internal void MarkCardRequested() => SaveCard(null);

        /// <summary>
        /// The server's card: the one the server list keeps, or else read now and kept there. While a read is on its way
        /// every caller waits on that one. A caller that stops waiting does not stop the request (it was sent already); it
        /// still fills <see cref="Info"/>. Apart from the one read <see cref="NeedsCard"/> asks for, only the player's
        /// taps call this, and only while the card is missing.
        /// </summary>
        internal async UniTask<SonolusServerInfo> ReadInfoAsync(CancellationToken cancellationToken)
        {
            if (Info != null) return Info;
            UniTaskCompletionSource<(SonolusServerInfo value, Exception error)> read = _infoRead;
            if (read == null)
            {
                read = new UniTaskCompletionSource<(SonolusServerInfo value, Exception error)>();
                _infoRead = read;
                ReadInfoOnceAsync(read).Forget();
            }

            return Unwrap(await read.Task.AttachExternalCancellation(cancellationToken));
        }

        /// <summary>Whether the server's card is on its way.</summary>
        internal bool IsReadingInfo => _infoRead != null;

        private async UniTaskVoid ReadInfoOnceAsync(UniTaskCompletionSource<(SonolusServerInfo value, Exception error)> read)
        {
            (SonolusServerInfo value, Exception error) outcome;
            try
            {
                JObject card = await Client.GetServerCardAsync(_closed.Token);
                SonolusServerInfo info = SonolusServerInfo.From(card);
                Info = info;
                SaveCard(card);
                outcome = (info, null);
            }
            catch (Exception exception)
            {
                outcome = (null, exception);
            }

            if (_infoRead == read) _infoRead = null;
            read.TrySetResult(outcome);
        }

        /// <summary>Keeps what an announcements read found, for this visit (<see cref="KeepPostsSource"/> included).</summary>
        internal void KeepAnnouncements(SonolusAnnouncements announcements)
        {
            Announcements = announcements;
            KeepPostsSource(announcements);
        }

        /// <summary>
        /// When an announcements read found the post home page missing, marks the kept card so later reads ask
        /// <c>/posts/list</c> alone, whether or not the posts themselves could be read.
        /// </summary>
        internal void KeepPostsSource(SonolusAnnouncements announcements)
        {
            Info = announcements.Info;
            if (!announcements.FoundPostsList || Info.PostsFromList || Entry.Card == null) return;
            JObject marked = SonolusServerInfo.WithPostsFromList(Entry.Card);
            Info = SonolusServerInfo.From(marked);
            SaveCard(marked);
        }

        private void SaveCard(JObject card)
        {
            if (_registry != null)
            {
                _registry.TrySaveCard(Entry, card, out _);
                return;
            }

            if (card != null) Entry.Card = card;
            Entry.CardRequested = true;
        }

        /// <summary>A post's text read on this visit, or null.</summary>
        internal SonolusPostDetails KeptPost(string name) => _posts.TryGetValue(name, out SonolusPostDetails details) ? details : null;

        /// <summary>Whether showing this post asks the server nothing: its text was read, or is on its way.</summary>
        internal bool HasPost(string name) => _posts.ContainsKey(name) || _postReads.ContainsKey(name);

        /// <summary>
        /// A post's text through <paramref name="read"/>, asked once per name on a visit: kept once read (at most
        /// <see cref="MAX_KEPT_POSTS"/>), and a read still on its way is shared. A caller that stops waiting, as
        /// switching to another post does, does not stop it; it finishes into the cache.
        /// </summary>
        internal async UniTask<SonolusPostDetails> ReadPostAsync(string name, Func<string, CancellationToken, UniTask<SonolusPostDetails>> read,
            CancellationToken cancellationToken)
        {
            if (_posts.TryGetValue(name, out SonolusPostDetails kept)) return kept;
            if (!_postReads.TryGetValue(name, out UniTaskCompletionSource<(SonolusPostDetails value, Exception error)> pending))
            {
                pending = new UniTaskCompletionSource<(SonolusPostDetails value, Exception error)>();
                _postReads[name] = pending;
                ReadPostOnceAsync(name, read, pending).Forget();
            }

            return Unwrap(await pending.Task.AttachExternalCancellation(cancellationToken));
        }

        private async UniTaskVoid ReadPostOnceAsync(string name, Func<string, CancellationToken, UniTask<SonolusPostDetails>> read,
            UniTaskCompletionSource<(SonolusPostDetails value, Exception error)> pending)
        {
            (SonolusPostDetails value, Exception error) outcome;
            try
            {
                SonolusPostDetails details = await read(name, _closed.Token);
                if (!_posts.ContainsKey(name))
                {
                    if (_posts.Count >= MAX_KEPT_POSTS && _postOrder.Count > 0)
                    {
                        _posts.Remove(_postOrder.Dequeue());
                    }

                    _postOrder.Enqueue(name);
                }

                _posts[name] = details;
                outcome = (details, null);
            }
            catch (Exception exception)
            {
                outcome = (null, exception);
            }

            if (_postReads.TryGetValue(name, out UniTaskCompletionSource<(SonolusPostDetails value, Exception error)> current) && current == pending)
            {
                _postReads.Remove(name);
            }

            pending.TrySetResult(outcome);
        }

        /// <summary>The player left the server: what is still on its way is not waited for.</summary>
        internal void Close()
        {
            if (_closed.IsCancellationRequested) return;
            _closed.Cancel();
        }

        private static T Unwrap<T>((T value, Exception error) outcome)
        {
            if (outcome.error != null) ExceptionDispatchInfo.Capture(outcome.error).Throw();
            return outcome.value;
        }
    }
}
