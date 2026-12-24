using OpenSekai.Shared.Diagnostics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using LitMotion;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The library page: a top bar, the package list on the left (<see cref="LibraryBrowser"/>: rows
    /// or a jacket grid, with grouping and sorting above it) and the selected package's details on
    /// the right. It draws what <see cref="LibraryPresenter"/> hands it and reports input back; it
    /// holds no library state of its own beyond what is on screen.
    /// </summary>
    internal sealed class LibraryView : ILibraryView, IDisposable
    {
        private const int DETAIL_THUMBNAIL_CAPACITY = 4;
        /// <summary>How long the drawn song stays on show before its loading screen comes up.</summary>
        private const float DRAWN_SECONDS = 0.8f;
        private const float LIST_COLUMN = 0.48f;
        private const float DETAIL_COLUMN = 0.52f;

        private readonly GameObject _page;

        private LibraryPresenter _presenter;
        private LibraryBrowser _browser;
        private LibraryViewState _state;
        private IReadOnlyList<SongPackageItem> _items = Array.Empty<SongPackageItem>();
        private SongPackageItem _selected;
        private Camera _uiCamera;

        private JacketThumbnails _thumbnails;
        private JacketThumbnails _detailThumbnails;
        private CancellationTokenSource _detailLoad;
        private CancellationTokenSource _panelArtworkLoad;

        private Image _glowMain;
        private Image _glowSecondary;
        private MotionHandle _glowMotion;
        private Color _glowColor;
        private Color _accentColor;

        private TextMeshProUGUI _statusText;
        private LibraryDetailPanel _detail;
        private LibraryPreview _preview;
        private bool _startingPlayback;
        private bool _drawing;
        private GameObject _drawBlocker;
        private bool _applicationPaused;
        private bool _visible = true;
        private bool _presented;
        private GraphicRaycaster _raycaster;
        private Image _curtain;
        private MotionHandle _curtainMotion;

        private LibrarySettingsPanel _settingsPanel;
        private ResultPage _resultPage;
        private LibraryLoadingOverlay _loadingOverlay;
        private LibraryCollectionPanel _collections;
        private LibraryActionsPanel _actionsPanel;
        private FileTaskPanel _taskPanel;
        private LibraryRefreshPanel _refreshPanel;
        private LibraryChartInfoPanel _chartInfo;
        private AtlasModesPanel _atlasModes;
        private readonly HashSet<SongPackageItem> _checking = new HashSet<SongPackageItem>();

        /// <param name="presented">Whether the page starts on screen; see <see cref="SetPresented"/>.</param>
        internal LibraryView(GameObject page, bool presented = true)
        {
            _page = page;
            _presented = presented;
        }

        public bool HasList => _browser != null && _browser.HasList;

        internal bool IsPresented => _presented;

        /// <summary>The package list with its controls: the page's left half.</summary>
        internal LibraryBrowser Browser => _browser;

        /// <summary>The top bar's back button.</summary>
        internal Action BackRequested { get; set; }

        private VirtualListView ActiveList => _browser.ActiveList;

        internal IEnumerable<object> BuildLayout(LibraryPresenter presenter)
        {
            _presenter = presenter;
            _browser = new LibraryBrowser(presenter);

            // A dedicated camera keeps the page self-contained (no ScreenManager camera stack),
            // and makes the UI capturable through camera-based screenshots.
            _uiCamera = CreateUiCamera();
            // Off from the start for a page built out of sight: otherwise it draws a frame of itself
            // before the first build step ends and ApplyVisibility runs.
            _uiCamera.enabled = _visible && _presented;
            _page.AddComponent<AudioListener>();
            Sekai.SoundManager.NotifySceneAudioListenersChanged();
            Canvas canvas = _page.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = _uiCamera;
            canvas.planeDistance = 1f;
            canvas.sortingOrder = 10;
            _raycaster = _page.AddComponent<GraphicRaycaster>();

            CanvasScaler scaler = _page.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            RectTransform root = (RectTransform)_page.transform;
            LibraryUi.Stretch(root);

            string cacheDirectory = LibraryBrowser.ThumbnailDirectory;
            _thumbnails = new JacketThumbnails(cacheDirectory);
            _browser.Thumbnails = _thumbnails;
            _detailThumbnails = new JacketThumbnails(cacheDirectory, JacketThumbnails.DETAIL_SIZE, DETAIL_THUMBNAIL_CAPACITY);

            BuildBackground(root);
            yield return null;

            float margin = LibraryTheme.Spacing.PAGE_MARGIN;
            RectTransform main = LibraryUi.CreateRect("Main", root);
            const float COLUMN_BOTTOM = 40f;
            LibraryWidgets.Inset(main, margin, COLUMN_BOTTOM, margin, LibraryTheme.Layout.TOP_BAR_HEIGHT);

            // The overlay hosts dropdown lists; it is moved above everything else once the page is built.
            RectTransform overlay = LibraryUi.CreateRect("Overlay", root);
            LibraryUi.Stretch(overlay);

            ApplyVisibility();
            BuildTopBar(root, overlay, margin);
            yield return null;
            BuildListColumn(main);
            yield return null;

            RectTransform detailRoot = LibraryUi.CreateRect("DetailColumn", main);
            detailRoot.anchorMin = new Vector2(DETAIL_COLUMN, 0f);
            detailRoot.anchorMax = new Vector2(1f, 1f);
            detailRoot.offsetMin = Vector2.zero;
            detailRoot.offsetMax = Vector2.zero;
            _detail = new LibraryDetailPanel(detailRoot, LibraryBrowser.LIST_PADDING_TOP, PlaySelected, presenter.OpenActionsForSelected, OnDetailsButton, OpenModes,
                stepwise: true);
            _detail.OpenStatistics = () =>
            {
                if (!_drawing && _selected?.Entry != null) OpenCollections(_selected);
            };
            while (_detail.Steps.MoveNext()) yield return null;
            yield return null;
            BuildModes(overlay);
            yield return null;
            _chartInfo = new LibraryChartInfoPanel(_page.transform, CheckChartRankAsync, stepwise: true);
            while (_chartInfo.Steps.MoveNext()) yield return null;
            yield return null;
            _preview = _page.AddComponent<LibraryPreview>();
            _preview.Initialize(_detail, IsStill);

            _statusText = LibraryWidgets.Label(
                "Status", root, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.BottomStrip(_statusText.rectTransform, margin, margin, 14f, 28f);

            overlay.SetAsLastSibling();

            // The curtain the page rises from and falls back into when it hands over to the home
            // page. It is the ground color, so the two pages meet on the same plain screen.
            _curtain = LibraryUi.CreateImage("Curtain", root, LibraryTheme.Colors.Ground);
            LibraryUi.Stretch(_curtain.rectTransform);
            _curtain.raycastTarget = true;
            _curtain.gameObject.SetActive(false);
            ApplyVisibility();
        }

        /// <param name="atOnce">
        /// True while the build is finished in one frame (back from a play): the steps that only spread
        /// work over frames are left out rather than run back to back in it (R-G-g2).
        /// </param>
        internal IEnumerable<object> BuildInitialListing(Func<bool> atOnce = null)
        {
            bool AtOnce() => atOnce?.Invoke() == true;
            // A hidden library can bind its first screen of jackets across frames while home scrolls.
            bool deferred = !_presented && !AtOnce();
            VirtualListView rows = _browser.RowList;
            VirtualListView tiles = _browser.TileList;
            rows.DeferBinding = tiles.DeferBinding = deferred;
            _presenter.Refresh();
            if (deferred)
            {
                yield return null;
                while (!AtOnce() && !ActiveList.BindNextVisibleCell()) yield return null;
            }
            rows.DeferBinding = tiles.DeferBinding = false;
            // Finished at once halfway through: the rest of the screen is bound now.
            if (deferred && AtOnce()) ActiveList.Refresh();
            // The other layout's cells, one a frame while the page is hidden: the first switch between list
            // and grid made a screenful of them at once (~42 ms for the grid on a Dimensity 8100). Not when
            // the page is finished at once, where they would all land in that frame.
            if (AtOnce()) yield break;
            VirtualListView other = ActiveList == rows ? tiles : rows;
            other.gameObject.SetActive(true);
            while (!_presented && other.PrewarmCell(_items.Count)) yield return null;
            // A switch while this ran made it the list on show.
            other.gameObject.SetActive(other == ActiveList);
        }

        internal bool HasListing => _state != null;

        public void Render(LibraryViewState state)
        {
            // A new list ends the spin, so the cancelled draw has nothing left to put back.
            if (_drawing) StopDrawing();
            _state = state;
            _items = state.Listing.Items;
            _selected = state.Selected;
            _browser.Render(state);
            using (FrameSpans.Measure("library.enter")) if (_presented) _browser.PlayEnter();
            ShowDetail();
        }

        public void RefreshScore(string scoreKey)
        {
            if (_state == null || string.IsNullOrEmpty(scoreKey))
            {
                return;
            }

            _browser.RefreshLabels(item => LibraryModel.HasSummaryKey(item, scoreKey));
            if (LibraryModel.HasSummaryKey(_selected, scoreKey))
            {
                _detail.ShowScore(_selected, LibraryModel.SummaryOf(_selected, _state.History));
            }
        }

        public void RefreshScores()
        {
            if (_state == null)
            {
                return;
            }

            _browser.RefreshLabels(_ => true);
            if (_selected != null)
            {
                _detail.ShowScore(_selected, LibraryModel.SummaryOf(_selected, _state.History));
            }
        }

        public void RefreshRank(string rankKey)
        {
            if (_state == null || rankKey == null)
            {
                return;
            }

            _browser.RefreshLabels(item => item.RankKey == rankKey);
            if (_selected?.RankKey == rankKey)
            {
                RefreshAccess(_selected);
            }

            if (_chartInfo != null && _chartInfo.IsOpen && _chartInfo.Item?.RankKey == rankKey)
            {
                _chartInfo.ShowRank(null);
            }
        }

        public void SetSelection(SongPackageItem selected, bool reveal = false)
        {
            _selected = selected;
            _browser.SetSelection(selected, reveal);
            ShowDetail();
        }

        public async UniTask SpinToAsync(SongPackageItem pick, CancellationToken cancellationToken)
        {
            _drawing = _startingPlayback = true;
            _preview?.StopPreview();
            _browser.CloseDropdowns();
            if (_drawBlocker == null)
            {
                Image blocker = LibraryUi.CreateImage("DrawBlocker", _page.transform, Color.clear);
                LibraryUi.Stretch(blocker.rectTransform);
                _drawBlocker = blocker.gameObject;
            }

            _drawBlocker.transform.SetAsLastSibling();
            _drawBlocker.SetActive(true);
            bool shown = false;
            try
            {
                _browser.SpinTo(pick);
                await UniTask.WaitWhile(() => _browser.IsSpinning, cancellationToken: cancellationToken);
                _selected = pick;
                ShowDetail();
                UiSound.Play(UiCue.Success);
                await UniTask.WaitForSeconds(DRAWN_SECONDS, ignoreTimeScale: true, cancellationToken: cancellationToken);
                shown = true;
            }
            finally
            {
                if (_drawing)
                {
                    StopDrawing();
                    if (!shown)
                    {
                        _selected = LibraryModel.Random;
                        _browser.EndSpin(_selected);
                        ShowDetail();
                    }
                }
            }
        }

        private void StopDrawing()
        {
            _drawing = _startingPlayback = false;
            _drawBlocker.SetActive(false);
        }

        public void ShowSettings()
        {
            if (_settingsPanel == null)
                _settingsPanel = LibrarySettingsPanel.Create(_page.transform, _presenter.OnSettingsChanged);

            _settingsPanel.SetAccent(Accent);
            _settingsPanel.Show();
        }

        public void ShowResult(PlayResult result)
        {
            _preview?.StopPreview();
            if (result == null)
            {
                return;
            }

            if (_resultPage == null)
            {
                _resultPage = ResultPage.Create(_page.transform, _presenter.OnResultRetry, L.T("返回曲库"),
                    _presenter.OnResultPractice, ShowRelatedPractice);
                _resultPage.OnClose = ResumePreview;
            }
            _resultPage.CollectionAction = null;
            foreach (var item in _presenter.AtlasItems)
            {
                if (item.Entry?.RootDirectory != result.PackageDirectory || item.Entry == null) continue;
                _resultPage.CollectionAction = () => OpenCollections(item);
                break;
            }
            _resultPage.Show(result, null, Accent);
            LoadPanelArtwork(result.PackageDirectory, _resultPage.SetArtwork);
        }

        public void ShowLoading(string title, string packageDirectory)
        {
            _startingPlayback = true;
            _preview?.StopPreview();
            if (_loadingOverlay == null)
                _loadingOverlay = LibraryLoadingOverlay.Create(_page.transform, _presenter.OnCancelPlayback);

            _loadingOverlay.Show(title, L.T("正在准备…"), null, Accent);
            LoadPanelArtwork(packageDirectory, _loadingOverlay.SetArtwork);
        }

        /// <summary>The page's accent, which follows the selected jacket.</summary>
        private Color32 Accent => (Color32)_accentColor;

        /// <summary>
        /// Gives a modal panel the jacket of the package it reports on, and the accent taken from
        /// it. The package is looked up by folder, not taken from the selection: the result card
        /// opens as the page is rebuilt on the way back from a live, when the selection may not be
        /// restored yet and the detail side's jacket has not been decoded. A jacket already in a
        /// cache arrives at once; otherwise the list's small one stands in until the sharp one loads.
        /// </summary>
        private void LoadPanelArtwork(string packageDirectory, Action<Sprite, Color32> apply)
        {
            CancelPanelArtworkLoad();
            SongPackageItem item = FindItem(packageDirectory);
            if (item?.Entry == null || !item.HasJacket || _detailThumbnails == null)
            {
                return;
            }

            string jacketPath = item.Entry.JacketPath;
            long version = item.LastWriteTime.Ticks;
            if (_detailThumbnails.TryGetLoaded(jacketPath, version, out JacketThumbnail sharp))
            {
                apply(sharp.Sprite, sharp.Palette.Accent);
                return;
            }

            if (_thumbnails.TryGetLoaded(jacketPath, version, out JacketThumbnail small))
            {
                apply(small.Sprite, small.Palette.Accent);
            }

            _panelArtworkLoad = new CancellationTokenSource();
            LoadPanelArtworkAsync(jacketPath, version, apply, _panelArtworkLoad.Token).Forget();
        }

        internal bool IsPanelArtworkPending => _panelArtworkLoad != null;

        private async UniTaskVoid LoadPanelArtworkAsync(
            string jacketPath, long version, Action<Sprite, Color32> apply, CancellationToken cancellationToken)
        {
            try
            {
                JacketThumbnail thumbnail = await _detailThumbnails.LoadAsync(jacketPath, version, cancellationToken);
                if (!cancellationToken.IsCancellationRequested && thumbnail.Sprite != null)
                {
                    apply(thumbnail.Sprite, thumbnail.Palette.Accent);
                }
            }
            catch (OperationCanceledException)
            {
                // The panel closed, or another one opened, before the jacket arrived.
            }
            finally
            {
                if (_panelArtworkLoad != null && _panelArtworkLoad.Token == cancellationToken)
                {
                    _panelArtworkLoad.Dispose();
                    _panelArtworkLoad = null;
                }
            }
        }

        private void CancelPanelArtworkLoad()
        {
            if (_panelArtworkLoad == null)
            {
                return;
            }

            var pending = _panelArtworkLoad;
            _panelArtworkLoad = null;
            pending.Cancel();
            pending.Dispose();
        }

        /// <summary>The package in this folder: from the list on screen, else from the whole library.</summary>
        private SongPackageItem FindItem(string packageDirectory)
        {
            if (string.IsNullOrEmpty(packageDirectory))
            {
                return null;
            }

            string wanted = NormalizeDirectory(packageDirectory);
            if (_selected?.Entry != null && NormalizeDirectory(_selected.Entry.RootDirectory) == wanted)
            {
                return _selected;
            }

            for (int i = 0; i < _items.Count; i++)
            {
                SongPackageItem item = _items[i];
                if (item?.Entry != null && NormalizeDirectory(item.Entry.RootDirectory) == wanted)
                {
                    return item;
                }
            }

            return SongPackageManager.Shared.FindCachedItem(packageDirectory);
        }

        private static string NormalizeDirectory(string directory)
        {
            try
            {
                directory = Path.GetFullPath(directory);
            }
            catch (Exception)
            {
                // Not a usable path; compare it as written.
            }

            return directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        }

        private void ApplyDetailThumbnail(JacketThumbnail thumbnail)
        {
            _detail.SetThumbnail(thumbnail);
            SetPalette(thumbnail.Palette);
        }

        public void HideLoading()
        {
            _startingPlayback = false;
            _loadingOverlay?.Hide();
            // A drawn song that did not start: the list goes back to its own length, around that song.
            _browser.EndSpin(_selected);
            ResumePreview();
        }

        internal void ResumePreview()
        {
            if (_visible && _presented && !_startingPlayback && !_applicationPaused && _preview != null && _atlasModes?.IsOpen != true
                && (_resultPage == null || !_resultPage.isActiveAndEnabled))
            {
                _preview.Select(_selected);
            }
        }

        internal void SetApplicationPaused(bool paused)
        {
            _applicationPaused = paused;
            if (paused) _atlasModes?.PauseDj();
            if (paused)
            {
                _preview?.StopPreview();
            }
            else
            {
                ResumePreview();
            }
        }

        internal void SetVisible(bool visible)
        {
            _visible = visible;
            ApplyVisibility();
        }

        /// <summary>
        /// Takes the page off screen while another page shows in its place: its camera stops
        /// drawing, taps stop reaching it and the song preview stops. Coming back with <paramref name="animate"/>,
        /// the page rises out of the ground-colored curtain while its list cascades in.
        /// </summary>
        internal void SetPresented(bool presented, bool animate)
        {
            _presented = presented;
            if (!presented && _drawing) _presenter.OnCancelPlayback();
            if (!presented) _atlasModes?.PauseDj();
            if (presented && _modes != null) RefreshModes();
            else if (!presented) _modes?.Close();
            _curtainMotion.TryCancel();
            _curtainMotion = default;
            if (_curtain != null)
            {
                _curtain.gameObject.SetActive(false);
            }

            using (FrameSpans.Measure("library.visibility")) ApplyVisibility();
            if (!presented || !animate || _curtain == null)
            {
                return;
            }

            _curtain.gameObject.SetActive(true);
            _curtain.transform.SetAsLastSibling();
            _curtainMotion = LMotion.Create(1f, 0f, LibraryTheme.Motion.SLOW)
                .WithEase(LibraryTheme.Motion.FADE_EASE)
                .WithOnComplete(() => _curtain.gameObject.SetActive(false))
                .Bind(alpha => _curtain.color = WithAlpha(LibraryTheme.Colors.Ground, alpha));
            if (HasList)
            {
                _browser.PlayEnter();
            }
        }

        /// <summary>Lowers the curtain over the page, then runs <paramref name="onCovered"/>.</summary>
        internal void PlayExit(Action onCovered)
        {
            if (_curtain == null || !_presented)
            {
                onCovered?.Invoke();
                return;
            }

            _preview?.StopPreview();
            _curtainMotion.TryCancel();
            _curtain.gameObject.SetActive(true);
            _curtain.transform.SetAsLastSibling();
            _curtainMotion = LMotion.Create(0f, 1f, LibraryTheme.Motion.STANDARD)
                .WithEase(LibraryTheme.Motion.EXIT_EASE)
                .WithOnComplete(() =>
                {
                    _curtainMotion = default;
                    onCovered?.Invoke();
                })
                .Bind(alpha => _curtain.color = WithAlpha(LibraryTheme.Colors.Ground, alpha));
        }

        /// <summary>
        /// Closes whatever sits on top of the page for the Android back key. True when something
        /// took the key; while playback is starting the key is swallowed.
        /// </summary>
        private LibraryModePanel _modes;

        private void OpenModes() => _modes.Open();

        private void BuildModes(RectTransform parent)
        {
            _modes = new LibraryModePanel(parent, RefreshModes);
            RefreshModes();
        }

        private void RefreshModes()
        {
            _modes.Refresh();
            _detail.RefreshModes();
            foreach (var tag in _page.GetComponentsInChildren<LibraryRankedTint>(true)) tag.Refresh();
        }

        internal bool TryHandleBack()
        {
            if (_collections?.IsOpen == true) { _collections.Close(); return true; }
            if (_taskPanel?.TryCancel() == true) return true;
            if (_refreshPanel?.IsOpen == true)
            {
                _refreshPanel.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }
            if (_drawing)
            {
                _presenter.OnCancelPlayback();
                UiSound.Play(UiCue.Cancel);
                return true;
            }

            if (_modes?.IsOpen == true) { _modes.Close(); return true; }
            if (_startingPlayback || (_loadingOverlay != null && _loadingOverlay.isActiveAndEnabled))
            {
                return true;
            }

            if (_atlasModes?.IsOpen == true) { _atlasModes.Back(); return true; }
            if (_browser != null && _browser.TryCloseDropdown())
            {
                return true;
            }

            if (_actionsPanel != null && _actionsPanel.IsOpen)
            {
                _actionsPanel.Hide();
                UiSound.Play(UiCue.Close);
                return true;
            }

            if (_chartInfo != null && _chartInfo.IsOpen)
            {
                _chartInfo.Back();
                UiSound.Play(UiCue.Close);
                return true;
            }

            if (_settingsPanel != null && _settingsPanel.IsOpen)
            {
                _settingsPanel.Back();
                return true;
            }

            if (_resultPage != null && _resultPage.IsOpen)
            {
                _resultPage.Dismiss();
                return true;
            }

            return false;
        }

        private void ApplyVisibility()
        {
            bool shown = _visible && _presented;
            if (_uiCamera != null)
            {
                _uiCamera.enabled = shown;
            }

            // The canvas itself stays enabled so its layout keeps the screen's size while hidden;
            // without its camera nothing draws it, and without its raycaster no tap reaches it.
            if (_raycaster != null)
            {
                _raycaster.enabled = shown;
            }

            if (shown)
            {
                ResumePreview();
            }
            else
            {
                _preview?.StopPreview();
            }
        }

        private static Color WithAlpha(Color32 color, float alpha)
        {
            Color value = color;
            value.a = alpha;
            return value;
        }
        public void SetLoadingMessage(string message) => _loadingOverlay?.SetMessage(message);

        public void ShowImport(string status, Action cancel)
        {
            _taskPanel ??= new FileTaskPanel((RectTransform)_page.transform);
            _taskPanel.Show(L.T("导入曲包"), L.T("支持 .zip 与 .oskp 文件"), status, cancel);
        }

        public void HideImport() => _taskPanel?.Hide();

        public void ShowRefresh(string status, float? progress, Action cancel)
        {
            _taskPanel ??= new FileTaskPanel((RectTransform)_page.transform);
            _taskPanel.Show(L.T("刷新曲库"), L.T("读取曲包文件夹，再分析还没测过的响度"), status, cancel);
            _taskPanel.SetProgress(progress);
        }

        public void HideRefresh() => _taskPanel?.Hide();

        /// <summary>The 刷新 button: asks first, and whether to measure every song's loudness again.</summary>
        private void ConfirmRefresh()
        {
            _refreshPanel ??= new LibraryRefreshPanel((RectTransform)_page.transform);
            _refreshPanel.Show(remeasure => _presenter.Resync(remeasure));
        }

        public void ShowActions(SongPackageItem item, Action export, Action delete)
        {
            if (item == null)
            {
                return;
            }

            Sprite cover = item == _selected ? _detail?.Cover : null;
            if (_actionsPanel == null) _actionsPanel = LibraryActionsPanel.Create(_page.transform);
            _actionsPanel.Show(LibraryModel.BuildTitle(item), DescribePackage(item), cover, Accent, export, delete, () => OpenCollections(item));
        }

        private void OpenCollections(SongPackageItem item)
        {
            _collections ??= new LibraryCollectionPanel(_page.transform, _presenter);
            _collections.Open(item);
        }

        /// <summary>
        /// What the 详情 button does for a chart: open the card once its Ranked status is on
        /// record, look the status up once while it is not, and otherwise only say why not.
        /// </summary>
        private ChartInfoAccess AccessOf(SongPackageItem item) => ChartInfoAccessFor(item, _checking.Contains(item));

        internal static ChartInfoAccess ChartInfoAccessFor(SongPackageItem item, bool checking)
        {
            if (item?.Source == null) return ChartInfoAccess.Blocked;
            if (ChartRankLookup.CachedLabel(item) != ChartRankLookup.PENDING) return ChartInfoAccess.Open;
            return checking ? ChartInfoAccess.Checking : ChartInfoAccess.Check;
        }

        private void RefreshAccess(SongPackageItem item)
        {
            if (_detail != null && item != null && item == _selected)
            {
                _detail.SetAccess(AccessOf(item));
            }
        }

        private void OnDetailsButton()
        {
            SongPackageItem item = _selected;
            if (item == null) return;
            switch (AccessOf(item))
            {
                case ChartInfoAccess.Open:
                    UiSound.Play(UiCue.Press);
                    _chartInfo.Show(item);
                    break;
                case ChartInfoAccess.Check:
                    UiSound.Play(UiCue.Press);
                    CheckRank(item).Forget();
                    break;
                case ChartInfoAccess.Checking:
                    UiSound.Play(UiCue.Blocked);
                    _detail.ShowHint(L.T("正在核验 Ranked 状态…"));
                    break;
                default:
                    UiSound.Play(UiCue.Blocked);
                    _detail.ShowHint(L.T("未记录来源链接，没有可查看的详情"));
                    break;
            }
        }

        /// <summary>The one lookup behind 检查; the button turns into 详情 once a verdict is on record.</summary>
        private async UniTaskVoid CheckRank(SongPackageItem item)
        {
            _checking.Add(item);
            RefreshAccess(item);
            RankCheck result;
            try
            {
                result = await CheckChartRankAsync(item);
            }
            finally
            {
                _checking.Remove(item);
                RefreshAccess(item);
            }

            if (_detail != null && item == _selected)
            {
                _detail.ShowHint(result.Outcome == RankCheckOutcome.Known
                    ? L.T("已确认：{0}", LibraryModel.GroupName(ChartRankLookup.CachedLabel(item)))
                    : result.Reason);
            }
        }

        private static UniTask<RankCheck> CheckChartRankAsync(SongPackageItem item) =>
            ChartRankLookup.CheckAsync(item.Source, item.Entry, item.ScoreKey);

        /// <summary>Difficulty, level and charter, the line under a package's title in its action card.</summary>
        private static string DescribePackage(SongPackageItem item)
        {
            string text = LibraryModel.DifficultyLabel(item);
            int level = LibraryModel.PlayLevelOf(item);
            if (level > 0)
            {
                text += "  ·  LV " + level;
            }

            string charter = item.Entry?.Manifest?.userName;
            if (!string.IsNullOrWhiteSpace(charter))
            {
                text += "  ·  " + L.T("谱面作者 {0}", charter.Trim());
            }
            return text;
        }

        public void ShowPracticeError(PlayResult result, string message) =>
            _resultPage?.ShowPracticeError(result, message);

        public void SetStatus(string message)
        {
            if (_statusText != null)
            {
                _statusText.text = message ?? string.Empty;
            }
        }

        public void Dispose()
        {
            _collections?.Dispose();
            _atlasModes?.Dispose();
            _drawing = false;
            _preview?.StopPreview();
            CancelDetailLoad();
            CancelPanelArtworkLoad();
            _curtainMotion.TryCancel();
            _glowMotion.TryCancel();
            _glowMotion = default;
            _browser?.Release();
            _modes?.Dispose();
            _taskPanel?.Dispose();
            _refreshPanel?.Dispose();
            _detail?.Dispose();
            _detail = null;
            _chartInfo?.Dispose();
            _chartInfo = null;
            _thumbnails?.Dispose();
            _thumbnails = null;
            _detailThumbnails?.Dispose();
            _detailThumbnails = null;
            if (_uiCamera != null)
            {
                UnityEngine.Object.Destroy(_uiCamera.gameObject);
            }
        }

        private void BuildBackground(RectTransform root)
        {
            Image background = LibraryUi.CreateImage("Background", root, LibraryTheme.Colors.Ground);
            LibraryUi.Stretch(background.rectTransform);

            _glowMain = LibraryUi.CreateImage("GlowMain", root, Color.clear);
            _glowMain.sprite = LibraryShapes.Glow();
            _glowMain.raycastTarget = false;
            LibraryWidgets.Place(
                _glowMain.rectTransform, new Vector2(1f, 1f), new Vector2(0.5f, 0.5f),
                new Vector2(-380f, -340f), new Vector2(1900f, 1900f));

            _glowSecondary = LibraryUi.CreateImage("GlowSecondary", root, Color.clear);
            _glowSecondary.sprite = LibraryShapes.Glow();
            _glowSecondary.raycastTarget = false;
            LibraryWidgets.Place(
                _glowSecondary.rectTransform, new Vector2(0.62f, 0f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -80f), new Vector2(1100f, 1100f));

            JacketPalette palette = JacketPalette.Default;
            _glowColor = (Color)palette.Glow;
            _accentColor = (Color)palette.Accent;
            ApplyGlow();
        }

        private void BuildTopBar(RectTransform root, RectTransform overlay, float margin)
        {
            RectTransform bar = LibraryUi.CreateRect("TopBar", root);
            LibraryWidgets.TopStrip(bar, margin, margin, 0f, LibraryTheme.Layout.TOP_BAR_HEIGHT);
            float height = LibraryTheme.Layout.CONTROL_HEIGHT;
            Vector2 leftCenter = new Vector2(0f, 0.5f);

            Button back = CreateBarIconButton(bar, "Back", LibraryIcon.Back, () => BackRequested?.Invoke(),
                LibraryTheme.Colors.TextSecondary, UiCue.Back);
            LibraryWidgets.Place((RectTransform)back.transform, leftCenter, leftCenter, Vector2.zero, new Vector2(height, height));

            _browser.BuildControls(bar, overlay, height + 16f, LIST_COLUMN);

            // Right-aligned actions, laid out from the edge inward.
            float right = AddSettingsButton(bar, _presenter.OpenSettings);
            right = AddBarButton(bar, "Refresh", LibraryIcon.Refresh, ConfirmRefresh, right, UiCue.None);

            // The + and the label are centered together, and the button grows with the label, so a longer
            // word than 导入 neither runs under the + nor gets cut.
            const float IMPORT_MIN_WIDTH = 140f;
            const float IMPORT_MAX_WIDTH = 220f;
            const float IMPORT_ICON = 26f;
            const float IMPORT_ICON_GAP = 6f;
            const float IMPORT_PADDING = 24f;
            bool canPickFolder = LibraryImport.SupportsFolderPick;
            Button import = LibraryWidgets.PillButton("Import", bar, L.T("导入"),
                canPickFolder ? null : _presenter.ImportZip, IMPORT_MIN_WIDTH, height,
                LibraryTheme.Colors.Overlay(26), LibraryTheme.Colors.TextPrimary,
                sound: canPickFolder ? UiCue.None : UiCue.Press);
            TextMeshProUGUI importLabel = import.GetComponentInChildren<TextMeshProUGUI>();
            float importLabelWidth = Mathf.Ceil(importLabel.GetPreferredValues(importLabel.text).x);
            float importWidth = Mathf.Clamp(
                IMPORT_PADDING * 2f + IMPORT_ICON + IMPORT_ICON_GAP + importLabelWidth, IMPORT_MIN_WIDTH, IMPORT_MAX_WIDTH);
            importLabelWidth = Mathf.Min(importLabelWidth, importWidth - IMPORT_PADDING * 2f - IMPORT_ICON - IMPORT_ICON_GAP);
            LibraryWidgets.Place((RectTransform)import.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-right, 0f), new Vector2(importWidth, height));
            float importLeft = (importWidth - IMPORT_ICON - IMPORT_ICON_GAP - importLabelWidth) * 0.5f;
            Vector2 importAnchor = new Vector2(0f, 0.5f);
            LibraryWidgets.Place(importLabel.rectTransform, importAnchor, importAnchor,
                new Vector2(importLeft + IMPORT_ICON + IMPORT_ICON_GAP, 0f), new Vector2(importLabelWidth, height));
            Image add = LibraryWidgets.Icon(import.transform, LibraryIcon.Add, LibraryTheme.Colors.TextPrimary, IMPORT_ICON);
            LibraryWidgets.Place(add.rectTransform, importAnchor, importAnchor,
                new Vector2(importLeft, 0f), new Vector2(IMPORT_ICON, IMPORT_ICON));
            if (canPickFolder)
            {
                LibraryDropdown.AttachActions(import, overlay, new[] { L.T("导入 ZIP / OSKP"), L.T("导入文件夹") }, index =>
                {
                    if (index == 0)
                    {
                        _presenter.ImportZip();
                    }
                    else
                    {
                        _presenter.ImportFolder();
                    }
                });
            }

            right += importWidth + 16f;
            const float DJ_WIDTH = 76f;
            Button dj = LibraryWidgets.PillButton("LibraryDJ", bar, L.Keep("DJ"),
                () => OpenDj(),
                DJ_WIDTH, height, DjBoard.Pink, Color.black);
            LibraryWidgets.Place((RectTransform)dj.transform, new Vector2(1f, .5f), new Vector2(1f, .5f),
                new Vector2(-right, 0f), new Vector2(DJ_WIDTH, height));
            right += DJ_WIDTH + 12f;
            const float ATLAS_WIDTH = 168f;
            Button atlas = LibraryWidgets.PillButton("OpenAtlasModes", bar, L.T("玩法与找谱"), () => ShowAtlasModes(false),
                ATLAS_WIDTH, height, LibraryTheme.Colors.Overlay(26), LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.Place((RectTransform)atlas.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-right, 0f), new Vector2(ATLAS_WIDTH, height));
            right += ATLAS_WIDTH + 16f;
            TMP_InputField search = LibraryBrowser.CreateSearchField(bar, height);
            RectTransform searchRect = (RectTransform)search.transform;
            searchRect.anchorMin = new Vector2(DETAIL_COLUMN, 0.5f);
            searchRect.anchorMax = new Vector2(1f, 0.5f);
            searchRect.offsetMin = new Vector2(0f, -height * 0.5f);
            searchRect.offsetMax = new Vector2(-right, height * 0.5f);
            search.onValueChanged.AddListener(_presenter.SetSearch);
        }

        internal void OpenDj(Action onExit = null) => GetAtlasModes().OpenDjFromLibrary(_presenter.AtlasItems, onExit);

        internal void ShowTraining(string message) => GetAtlasModes().OpenTraining(_presenter.AtlasItems, message);

        internal void ShowAtlasModes(bool returning) => GetAtlasModes().Open(_presenter.AtlasItems, returning);

        private void ShowRelatedPractice(PlayResult result, MistakeSection section) =>
            GetAtlasModes().Open(_presenter.AtlasItems, false, (result, section));

        private AtlasModesPanel GetAtlasModes()
        {
            _preview.StopPreview();
            _atlasModes ??= new AtlasModesPanel(_page.transform, (item, from, to) => _preview.SelectSegment(item, from, to),
                _preview.StopPreview, ResumePreview);
            _atlasModes.DjSelection = _selected;
            return _atlasModes;
        }

        internal static float AddSettingsButton(RectTransform bar, UnityEngine.Events.UnityAction openSettings) =>
            AddBarButton(bar, "Settings", LibraryIcon.Settings, openSettings, 0f, UiCue.None);

        internal static float AddBarButton(
            RectTransform bar, string name, LibraryIcon icon, UnityEngine.Events.UnityAction onClick, float right,
            UiCue sound = UiCue.Press)
        {
            float height = LibraryTheme.Layout.CONTROL_HEIGHT;
            Button button = CreateBarIconButton(bar, name, icon, onClick, LibraryTheme.Colors.TextSecondary, sound);
            LibraryWidgets.Place(
                (RectTransform)button.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-right, 0f), new Vector2(height, height));
            return right + height + 16f;
        }

        private static Button CreateBarIconButton(
            Transform parent, string name, LibraryIcon icon, UnityEngine.Events.UnityAction onClick, Color32 color,
            UiCue sound = UiCue.Press)
        {
            float size = LibraryTheme.Layout.CONTROL_HEIGHT;
            Button button = LibraryWidgets.PillButton(
                name, parent, string.Empty, onClick, size, size, LibraryTheme.Colors.Control, color, sound: sound);
            LibraryWidgets.Icon(button.transform, icon, color, 28f);
            return button;
        }

        private void BuildListColumn(RectTransform main)
        {
            RectTransform column = LibraryUi.CreateRect("ListColumn", main);
            column.anchorMin = new Vector2(0f, 0f);
            column.anchorMax = new Vector2(LIST_COLUMN, 1f);
            column.offsetMin = Vector2.zero;
            column.offsetMax = Vector2.zero;
            _browser.BuildList(column);
        }

        private void PlaySelected(bool isAuto)
        {
            if (_selected != null)
            {
                _presenter.StartPlayback(_selected, isAuto);
            }
        }

        /// <summary>
        /// Nothing on the page moves: the curtain is up, the list has cascaded in and is not flinging. The song
        /// preview starts only then; starting a streamed clip holds the frame ~32 ms on a Dimensity 8100.
        /// </summary>
        private bool IsStill() => !_curtainMotion.IsActive() && _browser.IsStill;

        private void ShowDetail()
        {
            CancelDetailLoad();
            SongPackageItem item = _selected;
            _detail.Show(item, LibraryModel.SummaryOf(item, _state?.History), animate: true);
            RefreshAccess(item);
            if (item?.RankKey != null)
            {
                // An Sbuga download keeps the server's answer beside the chart; restoring it raises
                // ChartRankCache.Changed, which redraws this button and the cell.
                ChartRankLookup.ReadInstalledAsync(item.Source, item.Entry).Forget();
            }
            ResumePreview();
            if (item == null || !item.HasJacket || item.Entry == null)
            {
                ApplyDetailThumbnail(JacketThumbnail.None);
                return;
            }

            string jacketPath = item.Entry.JacketPath;
            long version = item.LastWriteTime.Ticks;
            if (_detailThumbnails.TryGetLoaded(jacketPath, version, out JacketThumbnail sharp))
            {
                ApplyDetailThumbnail(sharp);
                return;
            }

            // The list's small thumbnail fills in at once; the sharper one replaces it when ready.
            if (_thumbnails.TryGetLoaded(jacketPath, version, out JacketThumbnail small))
            {
                ApplyDetailThumbnail(small);
            }

            _detailLoad = new CancellationTokenSource();
            LoadDetailAsync(jacketPath, version, _detailLoad.Token).Forget();
        }

        private async UniTaskVoid LoadDetailAsync(string jacketPath, long version, CancellationToken cancellationToken)
        {
            try
            {
                JacketThumbnail thumbnail = await _detailThumbnails.LoadAsync(jacketPath, version, cancellationToken);
                if (!cancellationToken.IsCancellationRequested)
                {
                    ApplyDetailThumbnail(thumbnail);
                }
            }
            catch (OperationCanceledException)
            {
                // Another package was selected, or the page closed, before the jacket arrived.
            }
        }

        private void CancelDetailLoad()
        {
            if (_detailLoad == null)
            {
                return;
            }

            _detailLoad.Cancel();
            _detailLoad.Dispose();
            _detailLoad = null;
        }

        /// <summary>Moves the background glow and the dropdown accents to a jacket's colors.</summary>
        private void SetPalette(JacketPalette palette)
        {
            _browser.SetAccent(palette.Accent);

            Color fromGlow = _glowColor;
            Color fromAccent = _accentColor;
            _glowMotion.TryCancel();
            _glowMotion = LMotion.Create(0f, 1f, LibraryTheme.Motion.SLOW)
                .WithEase(LibraryTheme.Motion.FADE_EASE)
                .WithImmediateBind(false)
                .Bind(value =>
                {
                    _glowColor = Color.Lerp(fromGlow, palette.Glow, value);
                    _accentColor = Color.Lerp(fromAccent, palette.Accent, value);
                    ApplyGlow();
                });
        }

        private void ApplyGlow()
        {
            _glowMain.color = new Color(_glowColor.r, _glowColor.g, _glowColor.b, 0.62f);
            _glowSecondary.color = new Color(_accentColor.r, _accentColor.g, _accentColor.b, 0.1f);
        }

        private static Camera CreateUiCamera()
        {
            GameObject cameraObject = new GameObject("LibraryScreenCamera", typeof(Camera));
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = LibraryTheme.Colors.Ground;
            camera.cullingMask = ~0;
            camera.depth = 100f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            return camera;
        }
    }
}
