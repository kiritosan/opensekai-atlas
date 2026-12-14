using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// A Sonolus server's levels, each a wide card (<see cref="SonolusLevelCard"/>) in two
    /// columns. 首页 lists the server's own sections (staff picks, newest, random, popular...)
    /// under their titles; 全部谱面 and a search list every match and load the next page as it is
    /// scrolled. The search field runs the server's quick search; 筛选 opens the server's
    /// advanced search form, built from what the server says it accepts.
    /// </summary>
    internal sealed class SonolusBrowsePage : ServerPage
    {
        private const int COLUMNS = 2;

        /// <summary>Cards a home section builds at most; the rest are a search away (P1-2).</summary>
        internal const int HOME_CARDS_PER_SECTION = 20;
        private const float CARD_GAP_X = 24f;
        private const float CARD_GAP_Y = 20f;
        private const float SECTION_HEADER = 66f;
        private const float MODE_HEIGHT = 48f;
        private static string AllLevels => L.T("全部谱面");
        private const string HOME_LIST = "home";
        private const string LEVELS_LIST = "levels";

        /// <summary>Cards that play their entrance when a list first appears.</summary>
        private const int ENTER_LIMIT = 12;

        /// <summary>Scroll speed (canvas px/s) above which cover requests pause until scrolling stops.</summary>
        internal const float FAST_SCROLL_SPEED = 600f;

        /// <summary>Scroll speed (canvas px/s) at or below which scrolling counts as stopped.</summary>
        internal const float STOP_SCROLL_SPEED = 60f;

        /// <summary>How long the scroll must stay stopped after a fast scroll before covers start loading.</summary>
        internal const float SCROLL_SETTLE_SECONDS = 0.15f;

        /// <summary>After a later page fails, scrolling asks for it again only once this many seconds have passed.</summary>
        internal const double LIST_RETRY_SECONDS = 10;

        private readonly SonolusSession _session;
        private readonly Func<IEnumerable<KeyValuePair<string, string>>, int, string, CancellationToken, UniTask<SonolusPage<SonolusLevel>>> _listLevels;
        private readonly TextMeshProUGUI _subtitle;
        private readonly TMP_InputField _search;
        private readonly Button _filter;
        private readonly Image _filterDot;
        private readonly RectTransform _modes;
        private readonly ModeChip _homeChip;
        private readonly ModeChip _allChip;
        private readonly ModeChip _resultChip;
        private readonly TextMeshProUGUI _pageInfo;
        private readonly RectTransform _homeArea;
        private readonly ScrollRect _homeScroll;
        private readonly RectTransform _homeContent;
        private readonly RectTransform _gridArea;
        private readonly ScrollRect _gridScroll;
        private readonly VirtualListView _grid;
        private readonly ServerStatusView _status;
        private readonly SonolusSearchPanel _searchPanel;
        private readonly SonolusSearchPanel _settingsPanel;
        private readonly SonolusNoticeBar _notice;
        private readonly CoverScrollMonitor _scrollMonitor;
        private readonly List<SonolusLevelCard> _homeCards = new List<SonolusLevelCard>();
        private readonly Dictionary<RectTransform, SonolusLevelCard> _gridCards = new Dictionary<RectTransform, SonolusLevelCard>();
        private readonly List<SonolusLevel> _results = new List<SonolusLevel>();
        private readonly Vector3[] _viewportCorners = new Vector3[4];
        private readonly Vector3[] _cardCorners = new Vector3[4];

        private LocalRecords _local;
        private CancellationTokenSource _infoLoad;
        private CancellationTokenSource _serverInfoLoad;
        private bool _openSettingsOnInfo;
        private CancellationTokenSource _listLoad;
        private Mode _mode = Mode.Home;
        private List<KeyValuePair<string, string>> _query;
        private string _resultLabel;
        private int _nextPage;
        private string _cursor;
        private int _pageCount;
        private bool _hasMore;

        /// <summary>Names already listed: a server that repeats levels across pages shows each once (P2-11).</summary>
        private readonly HashSet<string> _listedNames = new HashSet<string>(StringComparer.Ordinal);
        private bool _loadingMore;
        private double _retryListAfter;

        /// <summary>Why the list's first page could not be read, until it is asked for again.</summary>
        private string _listError;
        private bool _homeBuilt;

        /// <summary>Why the home page could not be read, until it is asked for again: 重试 or a refresh, never by itself.</summary>
        private string _homeError;

        /// <summary>
        /// The server settings the home page and the list were last asked for with. When they are not the ones in use,
        /// whichever is off screen is read again when it is next shown; settings changed and changed back ask nothing.
        /// </summary>
        private IReadOnlyList<KeyValuePair<string, string>> _homeConfiguration;
        private IReadOnlyList<KeyValuePair<string, string>> _listConfiguration;
        private bool _advancedActive;
        private bool _shown = true;
        private ScrollRect _trackedScroll;
        private float _lastScrollY;
        private double _lastScrollSampleTime;
        private bool _hasScrollSample;
        private bool _fastScrolling;
        private float _settleElapsed;
        private bool _needsVisibilitySync;

        private enum Mode
        {
            Home,
            All,
            Results
        }

        internal SonolusBrowsePage(ServerScreen screen, SonolusSession session,
            Func<IEnumerable<KeyValuePair<string, string>>, int, string, CancellationToken, UniTask<SonolusPage<SonolusLevel>>> listLevels = null)
            : base(screen, "SonolusBrowse")
        {
            _session = session;
            _homeConfiguration = session.Client.Configuration;
            _listLevels = listLevels ?? session.Client.ListLevelsAsync;
            RectTransform bar = ServerWidgets.TopBar(Root, session.Title, screen.Back, screen.OpenSettings,
                out TextMeshProUGUI title, out _subtitle, out float rightInset);
            // The server's own title (P3-23).
            title.richText = false;
            _subtitle.text = session.Address.Host + session.Address.Prefix;
            float height = LibraryTheme.Layout.CONTROL_HEIGHT;
            Vector2 right = new Vector2(1f, 0.5f);

            Button refresh = ServerWidgets.IconButton(bar, "Refresh", LibraryIcon.Refresh, Reload);
            LibraryWidgets.Place((RectTransform)refresh.transform, right, right, new Vector2(-rightInset, 0f), new Vector2(height, height));

            // The server's own settings (/info's configuration); its announcements are the strip atop the home page.
            const float SETTINGS_WIDTH = 200f;
            Button settings = ServerWidgets.LabelledButton(bar, "ServerSettings", L.T("服务器设置"), LibraryIcon.Globe, OpenServerSettings, SETTINGS_WIDTH, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None);
            LibraryWidgets.Outline((Image)settings.targetGraphic, height * 0.5f);
            LibraryWidgets.Place((RectTransform)settings.transform, right, right, new Vector2(-(rightInset + height + 16f), 0f), new Vector2(SETTINGS_WIDTH, height));
            float buttons = height + 16f + SETTINGS_WIDTH + 16f;

            const float FILTER_WIDTH = 150f;
            _filter = ServerWidgets.LabelledButton(bar, "Filter", L.T("筛选"), LibraryIcon.Settings, OpenAdvanced, FILTER_WIDTH, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None);
            LibraryWidgets.Outline((Image)_filter.targetGraphic, height * 0.5f);
            LibraryWidgets.Place((RectTransform)_filter.transform, right, right, new Vector2(-(rightInset + buttons), 0f), new Vector2(FILTER_WIDTH, height));
            _filterDot = LibraryUi.CreateImage("Dot", _filter.transform, LibraryTheme.Colors.DefaultAccent);
            _filterDot.sprite = LibraryShapes.RoundedRect(6f);
            _filterDot.type = Image.Type.Sliced;
            _filterDot.raycastTarget = false;
            LibraryWidgets.Place(_filterDot.rectTransform, new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(-18f, -16f), new Vector2(12f, 12f));
            _filterDot.enabled = false;
            // Shown once the level home page names an advanced search; not after it failed to load.
            _filter.gameObject.SetActive(FindAdvancedSearch() != null);

            _search = LibraryWidgets.TextField("Search", bar, height, L.T("搜索谱面"), LibraryIcon.Search);
            _search.characterLimit = 100;
            var searchRect = (RectTransform)_search.transform;
            searchRect.anchorMin = new Vector2(0.5f, 0.5f);
            searchRect.anchorMax = right;
            searchRect.offsetMin = new Vector2(16f, -height * 0.5f);
            searchRect.offsetMax = new Vector2(-(rightInset + buttons + FILTER_WIDTH + 16f), height * 0.5f);
            // A phone keyboard's done key submits too (TMP_InputField calls OnSubmit on Status.Done);
            // only that searches, not tapping elsewhere after typing.
            _search.onSubmit.AddListener(RunQuickSearch);

            float margin = LibraryTheme.Spacing.PAGE_MARGIN;
            float top = LibraryTheme.Layout.TOP_BAR_HEIGHT;
            _modes = LibraryUi.CreateRect("Modes", Root);
            LibraryWidgets.TopStrip(_modes, margin, margin, top, MODE_HEIGHT);
            _homeChip = new ModeChip(_modes, L.T("首页"), () => SetMode(Mode.Home));
            _allChip = new ModeChip(_modes, L.T("全部谱面"), () => ShowAll());
            _resultChip = new ModeChip(_modes, L.T("搜索结果"), () => SetMode(Mode.Results));
            _pageInfo = LibraryWidgets.Label("PageInfo", _modes, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Right);
            LibraryUi.Stretch(_pageInfo.rectTransform);

            RectTransform body = LibraryUi.CreateRect("Body", Root);
            LibraryWidgets.Inset(body, margin - 20f, 0f, margin - 20f, top + MODE_HEIGHT + 14f);

            _homeArea = LibraryUi.CreateRect("Home", body);
            LibraryUi.Stretch(_homeArea);
            _homeContent = ServerWidgets.VerticalList(_homeArea, out _homeScroll, 18f, new RectOffset(20, 20, 16, 48));
            _homeScroll.onValueChanged.AddListener(_ => OnScrollChanged(_homeScroll));
            PullToRefresh.Attach(_homeScroll, Reload);
            _notice = new SonolusNoticeBar(_homeContent, OpenAnnouncements);

            _gridArea = LibraryUi.CreateRect("Grid", body);
            LibraryUi.Stretch(_gridArea);
            _gridScroll = CreateGridScroll(_gridArea);
            _grid = VirtualListView.Attach(
                _gridScroll,
                CardLayout,
                parent =>
                {
                    var card = new SonolusLevelCard(parent, OnCardClicked);
                    _gridCards[card.Root] = card;
                    return card.Root;
                },
                BindGridCard,
                root => _gridCards[root].Release());
            _gridScroll.onValueChanged.AddListener(_ =>
            {
                MaybeLoadMore();
                OnScrollChanged(_gridScroll);
            });
            PullToRefresh.Attach(_gridScroll, Reload);

            _scrollMonitor = Root.gameObject.AddComponent<CoverScrollMonitor>();
            _scrollMonitor.Initialize(LibraryUi.RootCanvasOf(Root), TickCoverVisibility);
            _scrollMonitor.enabled = false;

            _status = new ServerStatusView(body);
            _searchPanel = new SonolusSearchPanel(screen, session.Address, RunAdvancedSearch);
            _settingsPanel = new SonolusSearchPanel(screen, session.Address, ApplyConfiguration, settings: true);
            ApplyMode();
        }

        // ---------------------------------------------------------------- tools (screenshots)

        /// <summary>The server's sections have arrived and are on screen.</summary>
        internal bool IsHomeReady => _homeBuilt && _infoLoad == null;

        internal SonolusSession Session => _session;

        /// <summary>The first level of the first section, for tools that open a level page.</summary>
        internal SonolusLevel FirstLevel =>
            _session.LevelsInfo != null && _session.LevelsInfo.Sections.Count > 0 ? _session.LevelsInfo.Sections[0].Levels[0] : null;

        internal bool IsListReady => _mode != Mode.Home && !_loadingMore && _results.Count > 0;

        internal void OpenAdvancedSearch() => OpenAdvanced();

        /// <summary>The 公告 page, as the notice strip opens it.</summary>
        internal void OpenAnnouncements()
        {
            UiSound.Play(UiCue.Forward);
            Screen.Push(new SonolusAnnouncementsPage(Screen, _session));
        }

        internal SonolusNoticeBar Notice => _notice;

        internal bool IsServerSettingsOpen => _settingsPanel.IsOpen;

        /// <summary>服务器设置 was tapped and waits for the server's card.</summary>
        internal bool IsWaitingForServerInfo => _serverInfoLoad != null;

        /// <summary>Choice chips the settings card built (none until it is first opened).</summary>
        internal int ServerSettingsChipCount => _settingsPanel.ChipCount;

        internal void CloseServerSettings() => _settingsPanel.Close();

        /// <summary>What the settings card's 保存 does with the values it holds.</summary>
        internal void SaveServerSettings(List<KeyValuePair<string, string>> query, bool changed) => ApplyConfiguration(query, changed);

        internal void CloseAdvancedSearch() => _searchPanel.Close();

        internal void ShowAllLevels() => ShowAll();

        internal void Search(string keywords) => RunQuickSearch(keywords);

        internal override void OnShown()
        {
            _shown = true;
            if (_session.LevelsInfo == null && _infoLoad == null && _homeError == null)
            {
                LoadInfo();
            }
            else if (!_homeBuilt && _session.LevelsInfo != null)
            {
                BuildHome();
            }

            // The server's card comes from the server list. One saved before cards were kept is asked for once, on its
            // first visit; back from the 公告 page, a card read there shows.
            if (_session.NeedsCard)
            {
                _session.MarkCardRequested();
                StartServerInfoRead();
            }
            else if (_session.IsReadingInfo)
            {
                // Left before it arrived: wait for the same read again, so the strip fills when it comes.
                StartServerInfoRead();
            }

            ShowServerInfo();

            // Back from a level: it may have been downloaded or played since.
            _local = null;
            RefreshLocalState();
            ResetScrollGate();
            RequestVisibilitySync();
        }

        internal override void OnHidden()
        {
            _shown = false;
            // A card still on its way finishes into the session; it opens no settings over another page.
            _openSettingsOnInfo = false;
            Cancel(ref _serverInfoLoad);
            CancelAllCoverLoads();
            if (_scrollMonitor != null)
            {
                _scrollMonitor.enabled = false;
            }

            if (!_search.isFocused)
            {
                return;
            }

            _search.DeactivateInputField();
        }

        internal override void PlayEnter()
        {
            for (int i = 0; i < _homeCards.Count && i < ENTER_LIMIT; i++)
            {
                _homeCards[i].PlayEnter(i * LibraryTheme.Motion.STAGGER);
            }
        }

        internal override bool TryHandleBack()
        {
            if (_searchPanel.IsOpen)
            {
                _searchPanel.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }

            if (_settingsPanel.IsOpen)
            {
                _settingsPanel.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }

            if (_mode != Mode.Home)
            {
                UiSound.Play(UiCue.Back);
                SetMode(Mode.Home);
                return true;
            }

            return false;
        }

        protected override void OnDispose()
        {
            _shown = false;
            if (_scrollMonitor != null)
            {
                _scrollMonitor.enabled = false;
            }

            Cancel(ref _serverInfoLoad);
            Cancel(ref _infoLoad);
            Cancel(ref _listLoad);
            _session.Close();
            foreach (SonolusLevelCard card in _homeCards)
            {
                card.Release();
            }

            foreach (SonolusLevelCard card in _gridCards.Values)
            {
                card.Release();
            }

            _status.Dispose();
            _searchPanel.Dispose();
            _settingsPanel.Dispose();
        }

        // ---------------------------------------------------------------- loading

        /// <summary>
        /// The refresh button or a pull: reads what the page shows again, and only that, whether the home page's sections
        /// or the list from its first page. The server's card and announcements stay as read. Nothing happens while any
        /// page of it is still loading; otherwise it waits out <see cref="SonolusSession.CanRefresh"/>.
        /// </summary>
        private void Reload()
        {
            if (_mode == Mode.Home)
            {
                if (_infoLoad == null && MayRefresh(_session, HOME_LIST))
                {
                    LoadInfo();
                }
            }
            else if (!_loadingMore && MayRefresh(_session, LEVELS_LIST))
            {
                if (_nextPage == 0)
                {
                    StartList(_query, _resultLabel, _mode);
                }
                else
                {
                    RefreshList();
                }
            }
        }

        /// <summary>Asks for the home page. One already read stays as it is until the new one comes.</summary>
        private void LoadInfo()
        {
            _homeConfiguration = _session.Client.Configuration;
            _homeError = null;
            _session.MarkAsked(HOME_LIST);
            Cancel(ref _infoLoad);
            _infoLoad = new CancellationTokenSource();
            if (_mode == Mode.Home)
            {
                ShowHomeStatus();
                if (_session.LevelsInfo != null) ShowRefreshing();
            }

            LoadInfoAsync(_infoLoad.Token).Forget();
        }

        /// <summary>What covers the home page: nothing once its sections were read, even while they are read again.</summary>
        private void ShowHomeStatus()
        {
            if (_session.LevelsInfo != null)
            {
                _status.Hide();
            }
            else if (_infoLoad != null)
            {
                _status.ShowLoading(L.T("正在连接 {0}…", _session.Title));
            }
            else if (_homeError != null)
            {
                _status.ShowError(_homeError, LoadInfo);
            }
        }

        private async UniTaskVoid LoadInfoAsync(CancellationToken cancellationToken)
        {
            bool read = false;
            try
            {
                // No /sonolus/info here: adding the server already asked it, and its title is the entry's name.
                SonolusLevelsInfo info = await _session.Client.GetLevelsInfoAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                _infoLoad?.Dispose();
                _infoLoad = null;
                read = true;
                _session.LevelsInfo = info;
                _homeBuilt = false;
                SonolusSearch advanced = FindAdvancedSearch();
                _searchPanel.SetSearch(advanced, _session.Entry.AdvancedSearch);
                _filter.gameObject.SetActive(advanced != null);
                BuildHome();
                if (_mode == Mode.Home)
                {
                    _status.Hide();
                    if (_session.LevelsInfo.Sections.Count == 0)
                    {
                        // Nothing curated: go straight to every level.
                        ShowAll();
                    }
                    else
                    {
                        PlayEnter();
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                _infoLoad?.Dispose();
                _infoLoad = null;
                string message = SonolusException.MessageOf(exception);
                if (!read && _session.LevelsInfo != null)
                {
                    // A refresh that failed: the page read before stays.
                    if (_shown && _mode == Mode.Home) ShowRefreshFailed(message);
                    return;
                }

                // A half-built home (the levels read, the search form then threw) is not kept: 重试 or a refresh
                // asks again instead of building on it.
                _session.LevelsInfo = null;
                _homeBuilt = false;
                ClearHome();
                _filter.gameObject.SetActive(false);
                _homeError = message;
                if (_mode == Mode.Home)
                {
                    ShowHomeStatus();
                }
            }
        }

        // ---------------------------------------------------------------- server card (notice strip, server settings)

        /// <summary>
        /// The notice strip, from the server's card as the server list keeps it. Entering the server asks for its levels
        /// alone; the card was read when the server was added.
        /// </summary>
        private void ShowServerInfo()
        {
            _notice.Set(_session.Info, _session.Address);
            LayoutRebuilder.ForceRebuildLayoutImmediate(_homeContent);
            RequestVisibilitySync();
        }

        /// <summary>
        /// The server's settings card, from the server's card the server list keeps. Without one (its one read failed),
        /// a tap asks for it again; a tap while a read is on its way waits for that one.
        /// </summary>
        internal void OpenServerSettings()
        {
            if (_session.Info != null)
            {
                ShowServerSettings();
                return;
            }

            _openSettingsOnInfo = true;
            StartServerInfoRead();
        }

        private void StartServerInfoRead()
        {
            if (_serverInfoLoad != null)
            {
                return;
            }

            _serverInfoLoad = new CancellationTokenSource();
            WaitForServerInfoAsync(_serverInfoLoad.Token).Forget();
        }

        private async UniTaskVoid WaitForServerInfoAsync(CancellationToken cancellationToken)
        {
            try
            {
                await _session.ReadInfoAsync(cancellationToken);
                if (cancellationToken.IsCancellationRequested) return;
                _serverInfoLoad?.Dispose();
                _serverInfoLoad = null;
                ShowServerInfo();
                bool open = _openSettingsOnInfo && _shown;
                _openSettingsOnInfo = false;
                if (open)
                {
                    ShowServerSettings();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (cancellationToken.IsCancellationRequested) return;
                _serverInfoLoad?.Dispose();
                _serverInfoLoad = null;
                bool wanted = _openSettingsOnInfo && _shown;
                _openSettingsOnInfo = false;
                if (wanted)
                {
                    Screen.ShowToast(L.T("没能读取服务器设置：{0}", SonolusException.MessageOf(exception)));
                }
            }
        }

        private void ShowServerSettings()
        {
            if (_session.Info.ConfigurationOmitted)
            {
                Screen.ShowToast(L.T("这个服务器提供的设置太多，无法显示"));
                return;
            }

            if (!_session.Info.Configuration.HasSupportedOptions)
            {
                Screen.ShowToast(L.T("这个服务器没有提供设置"));
                return;
            }

            UiSound.Play(UiCue.Press);
            // Built on the first open of the visit; later opens only refill the same rows.
            _settingsPanel.Load(_session.Info.Configuration, _session.Entry.Configuration);
            _settingsPanel.Open();
        }

        /// <summary>
        /// Keeps the chosen settings for this server; they go with the requests the player makes next. Saving what was
        /// already in use asks nothing. Otherwise only what is on screen is asked again: the home page, or the list from
        /// its first page (the home page then waits until it is shown again). The announcements stay as read.
        /// </summary>
        /// <param name="query">The fields moved off their defaults, with <c>type</c>.</param>
        private void ApplyConfiguration(List<KeyValuePair<string, string>> query, bool changed)
        {
            var fields = new List<KeyValuePair<string, string>>();
            if (changed)
            {
                foreach (KeyValuePair<string, string> field in query)
                {
                    if (field.Key != "type") fields.Add(field);
                }
            }

            if (!SonolusClient.FitsConfiguration(fields))
            {
                Screen.ShowToast(SonolusClient.ConfigurationTooLong);
                return;
            }

            if (!Screen.Registry.TrySaveConfiguration(_session.Entry, fields.Count > 0 ? query : null, out string error))
            {
                Screen.ShowToast(error);
            }

            if (SonolusClient.SameFields(_session.Client.Configuration, fields))
            {
                return;
            }

            _session.Client.Configuration = fields;
            if (_mode == Mode.Home)
            {
                LoadInfo();
            }
            else
            {
                StartList(_query, _resultLabel, _mode);
            }
        }

        private SonolusSearch FindAdvancedSearch()
        {
            IReadOnlyList<SonolusSearch> searches = _session.LevelsInfo?.Searches;
            if (searches == null)
            {
                return null;
            }

            foreach (SonolusSearch search in searches)
            {
                if (search.Type != "quick")
                {
                    return search;
                }
            }

            return null;
        }

        private void ShowAll()
        {
            // Already shown, loading or failed: only 重试 or a refresh asks for it again.
            if (_mode == Mode.All)
            {
                return;
            }

            // Read before and not replaced by a search since: coming back from the home page shows it as it was.
            if (_query == null && _resultLabel == AllLevels)
            {
                SetMode(Mode.All);
                return;
            }

            StartList(null, AllLevels, Mode.All);
        }

        private void RunQuickSearch(string text)
        {
            text = (text ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                if (_mode == Mode.Results && !_advancedActive)
                {
                    SetMode(Mode.Home);
                }

                return;
            }

            if (_mode == Mode.Results && _resultLabel == Quoted(text) && !_advancedActive)
            {
                return;
            }

            UiSound.Play(UiCue.Press);
            _advancedActive = false;
            _filterDot.enabled = false;
            _searchPanel.ResetValues();
            var query = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("type", "quick"),
                new KeyValuePair<string, string>("keywords", text)
            };
            StartList(query, Quoted(text), Mode.Results);
        }

        private void RunAdvancedSearch(List<KeyValuePair<string, string>> query, bool changed)
        {
            if (!Screen.Registry.TrySaveAdvancedSearch(_session.Entry, FindAdvancedSearch()?.Type,
                changed ? query : null, out string error))
            {
                Screen.ShowToast(error);
            }

            _advancedActive = changed;
            _filterDot.enabled = changed;
            _search.SetTextWithoutNotify(string.Empty);
            StartList(query, changed ? L.T("筛选结果") : AllLevels, changed ? Mode.Results : Mode.All);
        }

        private void StartList(List<KeyValuePair<string, string>> query, string label, Mode mode)
        {
            Cancel(ref _listLoad);
            _query = query;
            _resultLabel = label;
            _results.Clear();
            _listedNames.Clear();
            _nextPage = 0;
            _cursor = null;
            _pageCount = 0;
            _hasMore = true;
            _loadingMore = false;
            _retryListAfter = 0;
            _listError = null;
            _listConfiguration = _session.Client.Configuration;
            _mode = mode;
            ApplyMode();
            _grid.SetItemCount(0);
            _session.MarkAsked(LEVELS_LIST);
            LoadPage();
        }

        private void LoadPage()
        {
            if (_loadingMore || !_hasMore)
            {
                return;
            }

            _loadingMore = true;
            _listLoad = new CancellationTokenSource();
            if (_nextPage == 0)
            {
                ShowListLoading();
            }

            LoadPageAsync(false, _listLoad.Token).Forget();
            UpdatePageInfo();
        }

        /// <summary>
        /// The list on screen again from its first page. What was read, and where paging got to, stays until the new page
        /// is there, and for good when it fails.
        /// </summary>
        private void RefreshList()
        {
            _loadingMore = true;
            _listLoad = new CancellationTokenSource();
            _session.MarkAsked(LEVELS_LIST);
            ShowRefreshing();
            LoadPageAsync(true, _listLoad.Token).Forget();
            UpdatePageInfo();
        }

        private async UniTaskVoid LoadPageAsync(bool refresh, CancellationToken cancellationToken)
        {
            int page = refresh ? 0 : _nextPage;
            string sentCursor = refresh ? null : _cursor;
            try
            {
                SonolusPage<SonolusLevel> result = await _listLevels(_query, page, sentCursor, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                _listLoad.Dispose();
                _listLoad = null;
                _loadingMore = false;
                if (refresh)
                {
                    _results.Clear();
                    _listedNames.Clear();
                    _retryListAfter = 0;
                }

                int before = _results.Count;
                foreach (SonolusLevel level in result.Items)
                {
                    if (_results.Count == SonolusLimits.LIST_ITEMS) break;
                    if (_listedNames.Add(level.Name)) _results.Add(level);
                }

                _pageCount = result.PageCount;
                _cursor = result.UsesCursor ? result.Cursor : null;
                // Paging ends with the server's last page, and also when a page adds nothing new, the cursor does not
                // move, or the list is as long as it may get: none of those can be paged past without end (P2-11).
                _hasMore = _results.Count > before && result.HasMoreAfter(page) && _results.Count < SonolusLimits.LIST_ITEMS
                    && !(result.UsesCursor && string.Equals(result.Cursor, sentCursor, StringComparison.Ordinal));
                _nextPage = page + 1;
                _grid.SetItemCount(_results.Count, keepScrollPosition: before > 0);
                if (_mode == Mode.Home)
                {
                    // Left for the home page meanwhile: the list shows this when the player comes back to it.
                    return;
                }

                if (before == 0)
                {
                    ResetScrollGate();
                    PlayGridEnter();
                }

                RequestVisibilitySync();

                if (_results.Count == 0)
                {
                    ShowListEmpty();
                }
                else
                {
                    _status.Hide();
                }

                UpdatePageInfo();
                MaybeLoadMore();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                _listLoad?.Dispose();
                _listLoad = null;
                _loadingMore = false;
                // Scrolling asks for the next page again only after a pause, not on every scroll event.
                _retryListAfter = Time.realtimeSinceStartupAsDouble + LIST_RETRY_SECONDS;
                string message = SonolusException.MessageOf(exception);
                if (!refresh && _nextPage == 0)
                {
                    _listError = message;
                }

                if (_mode == Mode.Home)
                {
                    return;
                }

                if (refresh)
                {
                    if (_shown) ShowRefreshFailed(message);
                    UpdatePageInfo();
                    return;
                }

                if (_nextPage == 0)
                {
                    ShowListError();
                }
                else
                {
                    Screen.ShowToast(message);
                }

                UpdatePageInfo(message);
            }
        }

        private static string Quoted(string text) => L.T("“{0}”", text);

        private void ShowListLoading() => _status.ShowLoading(L.T("正在加载谱面…"));

        private void ShowListEmpty() => _status.ShowMessage(_mode == Mode.Results ? L.T("没有找到符合条件的谱面") : L.T("服务器上还没有谱面"));

        private void ShowListError() => _status.ShowError(_listError, () => StartList(_query, _resultLabel, _mode));

        private void MaybeLoadMore()
        {
            if (_mode == Mode.Home || _loadingMore || !_hasMore || _results.Count == 0
                || Time.realtimeSinceStartupAsDouble < _retryListAfter)
            {
                return;
            }

            if (_grid.EndActiveIndex >= _results.Count - COLUMNS * 2)
            {
                LoadPage();
            }
        }

        private void UpdatePageInfo(string error = null)
        {
            if (_mode == Mode.Home)
            {
                _pageInfo.text = _session.LevelsInfo != null
                    ? L.N("{0} 个栏目", "{0} 个栏目", _session.LevelsInfo.Sections.Count)
                    : string.Empty;
                return;
            }

            string text = L.N("{0} 首", "{0} 首", _results.Count);
            // Paging that stopped before the server's last page (nothing new, a cursor that did not move, the list
            // limit) shows no page count: "page 2 of 100000, all loaded" would contradict itself.
            bool stoppedEarly = !_hasMore && _nextPage < _pageCount;
            if (_pageCount > 0 && !stoppedEarly)
            {
                text += "  ·  " + L.T("第 {0} / {1} 页", Mathf.Min(_nextPage, _pageCount), _pageCount);
            }

            if (_loadingMore)
            {
                text += L.T("  ·  加载中…");
            }
            else if (error != null)
            {
                text += L.T("  ·  加载失败，稍后滚动到底部重试");
            }
            else if (!_hasMore && _results.Count >= SonolusLimits.LIST_ITEMS)
            {
                text += "  ·  " + L.N("只列出前 {0} 首，请用搜索缩小范围", "只列出前 {0} 首，请用搜索缩小范围", SonolusLimits.LIST_ITEMS);
            }
            else if (!_hasMore && _results.Count > 0)
            {
                text += L.T("  ·  已全部加载");
            }

            _pageInfo.text = text;
        }

        // ---------------------------------------------------------------- modes

        private void SetMode(Mode mode)
        {
            if (mode == Mode.Results && _query == null)
            {
                return;
            }

            if (mode != Mode.Home && _listConfiguration != null
                && !SonolusClient.SameFields(_listConfiguration, _session.Client.Configuration))
            {
                StartList(_query, _resultLabel, mode);
                return;
            }

            // A page of the list on its way goes on behind the home page: giving it up would only ask for it again later.
            _mode = mode;
            ApplyMode();
            if (mode == Mode.Home)
            {
                if (!SonolusClient.SameFields(_homeConfiguration, _session.Client.Configuration))
                {
                    LoadInfo();
                }
                else
                {
                    // Still on its way, or failed: shown as such, and not asked for again.
                    ShowHomeStatus();
                }
            }
            else if (_listError != null)
            {
                ShowListError();
            }
            else if (_nextPage == 0)
            {
                // Its first page is still on its way.
                ShowListLoading();
            }
            else if (_results.Count == 0)
            {
                ShowListEmpty();
            }
            else
            {
                MaybeLoadMore();
            }
        }

        private void ApplyMode()
        {
            bool home = _mode == Mode.Home;
            _homeArea.gameObject.SetActive(home);
            _gridArea.gameObject.SetActive(!home);
            _homeChip.Set(home);
            _allChip.Set(_mode == Mode.All);
            bool hasResults = _mode == Mode.Results || (_query != null && _resultLabel != AllLevels);
            _resultChip.Root.gameObject.SetActive(hasResults);
            _resultChip.SetLabel(L.T("搜索：{0}", _resultLabel ?? string.Empty));
            _resultChip.Set(_mode == Mode.Results);
            float x = 0f;
            x = _homeChip.Place(x);
            x = _allChip.Place(x);
            if (hasResults)
            {
                _resultChip.Place(x);
            }

            if (home)
            {
                CancelCoverLoads(_gridCards.Values);
            }
            else
            {
                CancelCoverLoads(_homeCards);
            }

            // The home page and the list share it: whichever is shown now says its own.
            _status.Hide();
            ResetScrollGate();
            RequestVisibilitySync();
            UpdatePageInfo();
        }

        // ---------------------------------------------------------------- home sections

        private void BuildHome()
        {
            if (_homeBuilt)
            {
                return;
            }

            _homeBuilt = true;
            ClearHome();
            foreach (SonolusSection section in _session.LevelsInfo.Sections)
            {
                BuildSection(section);
            }

            RectTransform more = ServerWidgets.ListItem(_homeContent, "BrowseAll", 88f);
            Button all = ServerWidgets.LabelledButton(more, "All", L.T("浏览全部谱面"), LibraryIcon.Forward, ShowAll, 300f, 72f,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.Forward);
            LibraryWidgets.Outline((Image)all.targetGraphic, 36f);
            LibraryWidgets.Place((RectTransform)all.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(300f, 72f));
            LayoutRebuilder.ForceRebuildLayoutImmediate(_homeContent);
            ResetScrollGate();
            RequestVisibilitySync();
            UpdatePageInfo();
        }

        private void ClearHome()
        {
            foreach (SonolusLevelCard card in _homeCards)
            {
                card.Release();
            }

            _homeCards.Clear();
            for (int i = _homeContent.childCount - 1; i >= 0; i--)
            {
                Transform child = _homeContent.GetChild(i);
                if (child != _notice.Root) UnityEngine.Object.Destroy(child.gameObject);
            }
        }

        private void BuildSection(SonolusSection section)
        {
            int count = Mathf.Min(section.Levels.Count, HOME_CARDS_PER_SECTION);
            int rows = (count + COLUMNS - 1) / COLUMNS;
            float cardsHeight = rows * SonolusLevelCard.HEIGHT + Mathf.Max(0, rows - 1) * CARD_GAP_Y;
            RectTransform block = ServerWidgets.ListItem(_homeContent, "Section-" + section.Title, SECTION_HEADER + cardsHeight + 12f);

            LibraryIcon? icon = ServerWidgets.IconFor(section.Icon);
            float textLeft = 0f;
            if (icon.HasValue)
            {
                Image glyph = LibraryWidgets.Icon(block, icon.Value, HomeTheme.Colors.Periwinkle, 30f);
                LibraryWidgets.Place(glyph.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(0f, -24f), new Vector2(30f, 30f));
                textLeft = 44f;
            }

            TextMeshProUGUI title = ServerWidgets.ServerLabel("Title", block, SonolusText.Localize(section.Title, _session.Address),
                30f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            float titleWidth = Mathf.Ceil(title.GetPreferredValues(title.text).x) + 4f;
            LibraryWidgets.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(textLeft, -24f), new Vector2(titleWidth, 44f));
            if (!string.IsNullOrWhiteSpace(section.Description))
            {
                string text = SonolusText.Localize(section.Description, _session.Address).Replace('\n', ' ');
                TextMeshProUGUI description = ServerWidgets.ServerLabel("Description", block, text,
                    LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
                description.rectTransform.anchorMin = new Vector2(0f, 1f);
                description.rectTransform.anchorMax = new Vector2(1f, 1f);
                description.rectTransform.pivot = new Vector2(0f, 0.5f);
                description.rectTransform.offsetMin = new Vector2(textLeft + titleWidth + 20f, -40f);
                description.rectTransform.offsetMax = new Vector2(0f, -8f);
            }

            // The same columns as 全部谱面. Each card spans its share of the width by anchors, so the
            // section needs no width of its own before the list lays it out.
            for (int i = 0; i < count; i++)
            {
                int column = i % COLUMNS;
                int row = i / COLUMNS;
                var card = new SonolusLevelCard(block, OnCardClicked);
                RectTransform rect = card.Root;
                rect.anchorMin = new Vector2((float)column / COLUMNS, 1f);
                rect.anchorMax = new Vector2((float)(column + 1) / COLUMNS, 1f);
                rect.pivot = new Vector2(0.5f, 1f);
                float top = SECTION_HEADER + row * (SonolusLevelCard.HEIGHT + CARD_GAP_Y);
                rect.offsetMin = new Vector2(CARD_GAP_X * column / COLUMNS, -(top + SonolusLevelCard.HEIGHT));
                rect.offsetMax = new Vector2(-CARD_GAP_X * (COLUMNS - 1 - column) / COLUMNS, -top);
                BindCard(card, section.Levels[i]);
                _homeCards.Add(card);
            }
        }

        // ---------------------------------------------------------------- list

        private static VirtualListLayout CardLayout(float width)
        {
            const float SIDE = 20f;
            float cellWidth = (width - SIDE * 2f - CARD_GAP_X * (COLUMNS - 1)) / COLUMNS;
            return new VirtualListLayout(COLUMNS, cellWidth, SonolusLevelCard.HEIGHT, CARD_GAP_X, CARD_GAP_Y, 16f, 72f, SIDE);
        }

        private static ScrollRect CreateGridScroll(RectTransform parent)
        {
            var go = new GameObject("Levels", typeof(RectTransform), typeof(ScrollRect));
            go.transform.SetParent(parent, false);
            LibraryUi.Stretch((RectTransform)go.transform);
            Image drag = go.AddComponent<Image>();
            drag.color = new Color32(0, 0, 0, 0);
            RectTransform viewport = LibraryUi.CreateRect("Viewport", go.transform);
            viewport.gameObject.AddComponent<RectMask2D>();
            LibraryUi.Stretch(viewport);
            RectTransform content = LibraryUi.CreateRect("Content", viewport);
            ScrollRect scroll = go.GetComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Elastic;
            scroll.elasticity = 0.12f;
            scroll.decelerationRate = 0.135f;
            scroll.scrollSensitivity = 40f;
            return scroll;
        }

        private void BindGridCard(RectTransform root, int index) => BindCard(_gridCards[root], _results[index]);

        private void BindCard(SonolusLevelCard card, SonolusLevel level)
        {
            Local.Describe(level, out bool installed, out string badge);
            card.Bind(_session, level, Screen.Covers, installed || IsIndexed(level), badge);
        }

        private void PlayGridEnter()
        {
            int order = 0;
            for (int index = _grid.FirstActiveIndex; index < _grid.EndActiveIndex; index++)
            {
                RectTransform root = _grid.CellAt(index);
                if (root != null)
                {
                    _gridCards[root].PlayEnter(Mathf.Min(order++, ENTER_LIMIT) * LibraryTheme.Motion.STAGGER);
                }
            }
        }

        private void OnCardClicked(SonolusLevelCard card)
        {
            if (card.Level != null)
            {
                Screen.OpenLevel(_session, card.Level);
            }
        }

        // ---------------------------------------------------------------- what the library knows

        private LocalRecords Local => _local ??= new LocalRecords(_session.Address, Screen.Installer.Packages.LoadItems(),
            CustomMusicScorePlayHistoryStorage.LoadSummaries());

        /// <summary>The download index also knows a copy whose source record is missing or unreadable.</summary>
        private bool IsIndexed(SonolusLevel level) =>
            Screen.Installer.StateOf(_session.Address, level) != SonolusInstallState.Missing;

        private void RefreshLocalState()
        {
            foreach (SonolusLevelCard card in _homeCards)
            {
                RefreshLocalState(card);
            }

            foreach (SonolusLevelCard card in _gridCards.Values)
            {
                RefreshLocalState(card);
            }
        }

        private void RefreshLocalState(SonolusLevelCard card)
        {
            if (card.Level == null)
            {
                return;
            }

            Local.Describe(card.Level, out bool installed, out string badge);
            card.SetLocalState(installed || IsIndexed(card.Level), badge);
        }

        private void OpenAdvanced()
        {
            if (FindAdvancedSearch() == null)
            {
                Screen.ShowToast(L.T("该服务器没有提供高级搜索"));
                return;
            }

            _searchPanel.Open();
        }

        // ---------------------------------------------------------------- cover visibility and scroll gate

        private ScrollRect ActiveScroll => _mode == Mode.Home ? _homeScroll : _gridScroll;

        private void ResetScrollGate()
        {
            _fastScrolling = false;
            _settleElapsed = 0f;
            _trackedScroll = ActiveScroll;
            _hasScrollSample = _trackedScroll != null && _trackedScroll.content != null;
            if (_hasScrollSample)
            {
                _lastScrollY = _trackedScroll.content.anchoredPosition.y;
                _lastScrollSampleTime = Time.unscaledTimeAsDouble;
            }
        }

        private void RequestVisibilitySync()
        {
            if (!_shown)
            {
                return;
            }

            _needsVisibilitySync = true;
            if (_scrollMonitor != null)
            {
                _scrollMonitor.enabled = true;
            }
        }

        private void OnScrollChanged(ScrollRect scroll)
        {
            if (!_shown || scroll != ActiveScroll || scroll == null || scroll.content == null)
            {
                return;
            }

            float speed = SampleScrollSpeed(scroll);
            if (speed >= FAST_SCROLL_SPEED)
            {
                if (!_fastScrolling)
                {
                    _fastScrolling = true;
                    CancelActiveCoverLoads();
                }

                _settleElapsed = 0f;
            }
            else if (_fastScrolling && speed > STOP_SCROLL_SPEED)
            {
                _settleElapsed = 0f;
            }

            _needsVisibilitySync = true;
            if (_scrollMonitor != null)
            {
                _scrollMonitor.enabled = true;
            }
        }

        private void TickCoverVisibility()
        {
            if (!_shown)
            {
                _scrollMonitor.enabled = false;
                return;
            }

            ScrollRect scroll = ActiveScroll;
            if (scroll == null || scroll.content == null || scroll.viewport == null)
            {
                _scrollMonitor.enabled = false;
                return;
            }

            float speed = SampleScrollSpeed(scroll);
            if (speed >= FAST_SCROLL_SPEED)
            {
                if (!_fastScrolling)
                {
                    _fastScrolling = true;
                    CancelActiveCoverLoads();
                }

                _settleElapsed = 0f;
                return;
            }

            if (_fastScrolling)
            {
                if (speed > STOP_SCROLL_SPEED)
                {
                    _settleElapsed = 0f;
                    return;
                }

                _settleElapsed += Time.unscaledDeltaTime;
                if (_settleElapsed < SCROLL_SETTLE_SECONDS)
                {
                    return;
                }

                _fastScrolling = false;
                _settleElapsed = 0f;
                _needsVisibilitySync = true;
            }

            if (_needsVisibilitySync)
            {
                if (SyncVisibleCovers(scroll))
                {
                    _needsVisibilitySync = false;
                }
                else
                {
                    return;
                }
            }

            if (speed <= STOP_SCROLL_SPEED)
            {
                _scrollMonitor.enabled = false;
            }
        }

        private float SampleScrollSpeed(ScrollRect scroll)
        {
            float currentY = scroll.content.anchoredPosition.y;
            double now = Time.unscaledTimeAsDouble;
            float speed = Mathf.Abs(scroll.velocity.y);
            if (_hasScrollSample && _trackedScroll == scroll)
            {
                double dt = now - _lastScrollSampleTime;
                if (dt > 0.0001d)
                {
                    float deltaSpeed = Mathf.Abs(currentY - _lastScrollY) / (float)dt;
                    if (deltaSpeed > speed)
                    {
                        speed = deltaSpeed;
                    }
                }
            }

            _trackedScroll = scroll;
            _lastScrollY = currentY;
            _lastScrollSampleTime = now;
            _hasScrollSample = true;
            return speed;
        }

        private bool SyncVisibleCovers(ScrollRect scroll)
        {
            RectTransform viewport = scroll.viewport;
            if (viewport == null || !viewport.gameObject.activeInHierarchy)
            {
                return false;
            }

            viewport.GetWorldCorners(_viewportCorners);
            float viewMinX = _viewportCorners[0].x;
            float viewMinY = _viewportCorners[0].y;
            float viewMaxX = _viewportCorners[2].x;
            float viewMaxY = _viewportCorners[2].y;
            if (viewMaxY <= viewMinY || viewMaxX <= viewMinX)
            {
                return false;
            }

            if (_mode == Mode.Home)
            {
                for (int i = 0; i < _homeCards.Count; i++)
                {
                    SonolusLevelCard card = _homeCards[i];
                    card.SetCoverVisible(IsCardInViewport(card, viewMinX, viewMinY, viewMaxX, viewMaxY));
                }
            }
            else
            {
                foreach (SonolusLevelCard card in _gridCards.Values)
                {
                    card.SetCoverVisible(IsCardInViewport(card, viewMinX, viewMinY, viewMaxX, viewMaxY));
                }
            }

            return true;
        }

        private bool IsCardInViewport(SonolusLevelCard card, float viewMinX, float viewMinY, float viewMaxX, float viewMaxY)
        {
            if (card.Level == null || !card.Root.gameObject.activeInHierarchy)
            {
                return false;
            }

            card.Root.GetWorldCorners(_cardCorners);
            float minX = _cardCorners[0].x;
            float minY = _cardCorners[0].y;
            float maxX = _cardCorners[2].x;
            float maxY = _cardCorners[2].y;
            if (maxY <= minY || maxX <= minX)
            {
                return false;
            }

            return maxY > viewMinY && minY < viewMaxY && maxX > viewMinX && minX < viewMaxX;
        }

        private void CancelActiveCoverLoads()
        {
            if (_mode == Mode.Home)
            {
                CancelCoverLoads(_homeCards);
            }
            else
            {
                CancelCoverLoads(_gridCards.Values);
            }
        }

        private void CancelAllCoverLoads()
        {
            CancelCoverLoads(_homeCards);
            CancelCoverLoads(_gridCards.Values);
        }

        private static void CancelCoverLoads(IEnumerable<SonolusLevelCard> cards)
        {
            foreach (SonolusLevelCard card in cards)
            {
                card.SetCoverVisible(false);
            }
        }

        private sealed class CoverScrollMonitor : MonoBehaviour
        {
            private Canvas _rootCanvas;
            private Action _tick;

            internal void Initialize(Canvas rootCanvas, Action tick)
            {
                _rootCanvas = rootCanvas;
                _tick = tick;
            }

            private void LateUpdate()
            {
                if (_rootCanvas != null && !LibraryUi.IsShown(_rootCanvas))
                {
                    return;
                }

                _tick?.Invoke();
            }
        }

        private static void Cancel(ref CancellationTokenSource source)
        {
            if (source == null)
            {
                return;
            }

            source.Cancel();
            source.Dispose();
            source = null;
        }

        /// <summary>A chip in the 首页 / 全部谱面 / 搜索 row.</summary>
        private sealed class ModeChip
        {
            private readonly Image _background;
            private readonly TextMeshProUGUI _label;

            internal ModeChip(RectTransform parent, string label, Action onClick)
            {
                Button button = LibraryWidgets.PillButton("Mode-" + label, parent, label, () => onClick(), 120f, MODE_HEIGHT,
                    LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 19f, sound: UiCue.Select);
                _background = (Image)button.targetGraphic;
                _label = button.GetComponentInChildren<TextMeshProUGUI>();
                // The results chip names what was searched: keywords and a server's option titles (P3-23).
                _label.richText = false;
                Root = (RectTransform)button.transform;
                Root.anchorMin = new Vector2(0f, 0.5f);
                Root.anchorMax = new Vector2(0f, 0.5f);
                Root.pivot = new Vector2(0f, 0.5f);
                SetLabel(label);
            }

            internal RectTransform Root { get; }

            internal void SetLabel(string label)
            {
                _label.text = label;
                float width = Mathf.Min(420f, Mathf.Ceil(_label.GetPreferredValues(label).x) + 44f);
                Root.sizeDelta = new Vector2(width, MODE_HEIGHT);
            }

            internal void Set(bool current)
            {
                _background.color = current ? LibraryTheme.Colors.TextPrimary : LibraryTheme.Colors.Control;
                _label.color = current ? LibraryTheme.Colors.TextOnAccent : LibraryTheme.Colors.TextPrimary;
            }

            internal float Place(float x)
            {
                Root.anchoredPosition = new Vector2(x, 0f);
                return x + Root.sizeDelta.x + 10f;
            }
        }

        /// <summary>
        /// What the library knows of this server's levels, matched by the source each downloaded
        /// package recorded (server and level name): whether a copy is there, and the best AP / FC
        /// among its copies. Read from the library cache and the play-history summaries, both
        /// already in memory; the server is never asked.
        /// </summary>
        private sealed class LocalRecords
        {
            private readonly Dictionary<string, string> _badges = new Dictionary<string, string>(StringComparer.Ordinal);

            internal LocalRecords(SonolusServerAddress server, IReadOnlyList<SongPackageItem> items,
                IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history)
            {
                // Packages name their server by URL; one parse per distinct URL says whether it is this server.
                var sameServer = new Dictionary<string, bool>(StringComparer.Ordinal);
                for (int i = 0; items != null && i < items.Count; i++)
                {
                    SongPackageSource source = items[i]?.Source;
                    string name = source?.SonolusLevelName;
                    string url = source?.SonolusServerUrl;
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url))
                    {
                        continue;
                    }

                    if (!sameServer.TryGetValue(url, out bool same))
                    {
                        same = SonolusServerAddress.TryParse(url, out SonolusServerAddress parsed, out _, out _) && parsed.Key == server.Key;
                        sameServer[url] = same;
                    }

                    if (!same)
                    {
                        continue;
                    }

                    string badge = LibraryModel.ClearBadge(LibraryModel.SummaryOf(items[i], history));
                    if (!_badges.TryGetValue(name, out string known) || Rank(badge) > Rank(known))
                    {
                        _badges[name] = badge;
                    }
                }
            }

            /// <param name="installed">A package in the library came from this level.</param>
            /// <param name="badge">AP or FC on any of those packages, or empty.</param>
            internal void Describe(SonolusLevel level, out bool installed, out string badge)
            {
                badge = string.Empty;
                installed = level?.Name != null && _badges.TryGetValue(level.Name, out badge);
                badge ??= string.Empty;
            }

            private static int Rank(string badge) =>
                badge == LibraryModel.BADGE_ALL_PERFECT ? 2 : badge == LibraryModel.BADGE_FULL_COMBO ? 1 : 0;
        }
    }
}
