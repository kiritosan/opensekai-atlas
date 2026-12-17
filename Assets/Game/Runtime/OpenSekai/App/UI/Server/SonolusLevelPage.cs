using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Packages;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// One level of a Sonolus server, laid out like the library's detail side: the cover and the
    /// buttons that act on it on the left (临时游玩 / 游玩, 下载 / 更新, 试听), the title, credits and tags on
    /// the right, and three tabs under them: 简介 (the description), 社区 (comments, paged) and
    /// 排行榜 (each leaderboard the server lists, paged). 游玩 downloads first when the level is
    /// not in the library yet, then hands the package to the library to start.
    /// </summary>
    internal sealed class SonolusLevelPage : ServerPage
    {
        private const float COVER = 440f;
        private const float COLUMN_GAP = 56f;
        private const float CREDIT_COLUMN = 92f;
        private const float PLAY_HEIGHT = LibraryTheme.Layout.PRIMARY_BUTTON_HEIGHT;
        private const float SMALL_HEIGHT = 72f;
        private const float TAB_WIDTH = 168f;
        private const float TAB_HEIGHT = 60f;
        private const float TAGS_TOP = 272f;
        private const float TAG_ROW_GAP = 10f;
        private const float TAG_GAP = 10f;
        private const int MAX_TAG_ROWS = 3;
        private static Color32 CardColor => LibraryTheme.Colors.CardGlass;
        private static readonly Color32 _gold = new Color32(245, 206, 110, 255);

        private readonly SonolusSession _session;
        private readonly Func<string, CancellationToken, UniTask<SonolusLevelDetails>> _getDetails;
        private readonly Func<string, CancellationToken, UniTask<SonolusLevelDetails>> _refreshDetails;
        private SonolusLevel _level;
        private SonolusLevelDetails _details;

        private readonly Image _cover;
        private readonly RectTransform _chips;
        private readonly TextMeshProUGUI _title;
        private readonly TextMeshProUGUI _artists;
        private readonly TextMeshProUGUI _author;
        private readonly RectTransform _tags;
        private readonly RectTransform _tabBar;
        private readonly RectTransform _panel;
        private readonly List<(RectTransform Chip, float Width)> _tagChips = new List<(RectTransform, float)>();
        private float _flowedWidth = -1f;
        private readonly Button _play;
        private readonly Button _download;
        private readonly Button _preview;
        private readonly Image _progressTrack;
        private readonly Image _progressFill;
        private readonly TextMeshProUGUI _state;
        private readonly Tab[] _tabs = new Tab[3];
        private readonly RectTransform[] _panels = new RectTransform[3];

        private readonly RectTransform _descriptionContent;
        private readonly RectTransform _commentsContent;
        private readonly ScrollRect _commentsScroll;
        private readonly ServerStatusView _commentsStatus;
        private readonly RectTransform _recordsContent;
        private readonly ScrollRect _recordsScroll;
        private readonly ServerStatusView _recordsStatus;
        private readonly RectTransform _boardBar;
        private readonly LibraryDropdown _boardDropdown;
        private readonly TextMeshProUGUI _boardInfo;
        private readonly ServerStatusView _detailStatus;

        private bool _presented;
        private bool _autoPreview;
        private string _detailError;
        private CancellationTokenSource _detailLoad;
        private CancellationTokenSource _coverLoad;
        private CancellationTokenSource _install;
        private CancellationTokenSource _commentLoad;
        private CancellationTokenSource _recordLoad;
        private SonolusHashMismatchPanel _mismatch;
        private bool _preparingPlay;
        private Color32 _accent = LibraryTheme.Colors.DefaultAccent;
        private int _tab;
        private bool _commentsStarted;
        private int _commentPage;
        private string _commentCursor;
        private bool _commentsMore;
        private int _commentCount;
        private Button _commentsMoreButton;
        private int _board = -1;
        private bool _recordsStarted;
        private int _recordPage;
        private string _recordCursor;
        private bool _recordsMore;
        private Button _recordsMoreButton;
        private int _recordCount;
        private bool _previewByHand;

        /// <summary>Each leaderboard's first page as shown, for this level page's life.</summary>
        private readonly Dictionary<string, KeptRecords> _firstRecords = new Dictionary<string, KeptRecords>(StringComparer.Ordinal);

        /// <summary>Why a leaderboard's first page could not be read, until 重试 or a refresh asks for it again.</summary>
        private readonly Dictionary<string, string> _recordErrors = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The first pages on their way, by leaderboard. They are read to their end whichever leaderboard is shown.</summary>
        private readonly Dictionary<string, UniTaskCompletionSource<KeptRecords>> _firstReads =
            new Dictionary<string, UniTaskCompletionSource<KeptRecords>>(StringComparer.Ordinal);

        /// <summary>Ends <see cref="_firstReads"/> with the page.</summary>
        private readonly CancellationTokenSource _closed = new CancellationTokenSource();

        internal SonolusLevelPage(ServerScreen screen, SonolusSession session, SonolusLevel level,
            Func<string, CancellationToken, UniTask<SonolusLevelDetails>> getDetails = null) : base(screen, "SonolusLevel")
        {
            _session = session;
            _getDetails = getDetails ?? session.Client.GetLevelAsync;
            _refreshDetails = getDetails ?? session.Client.RefreshLevelAsync;
            _level = level;
            RectTransform bar = ServerWidgets.TopBar(Root, L.T("谱面详情"), screen.Back, screen.OpenSettings, out _, out TextMeshProUGUI subtitle, out float rightInset);
            subtitle.richText = false;
            subtitle.text = session.Title;
            float height = LibraryTheme.Layout.CONTROL_HEIGHT;
            Button refresh = ServerWidgets.IconButton(bar, "Refresh", LibraryIcon.Refresh, RefreshDetails);
            LibraryWidgets.Place((RectTransform)refresh.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-rightInset, 0f), new Vector2(height, height));
            ServerWidgets.CopyLinkButton(bar, screen, () => _session.Address.LevelPage(_level.Name), rightInset + height + 16f);

            float margin = LibraryTheme.Spacing.PAGE_MARGIN;
            RectTransform main = LibraryUi.CreateRect("Main", Root);
            LibraryWidgets.Inset(main, margin, margin - 16f, margin, LibraryTheme.Layout.TOP_BAR_HEIGHT + 8f);

            // ------------------------------------------------ left: cover and actions
            RectTransform left = LibraryUi.CreateRect("Left", main);
            left.anchorMin = new Vector2(0f, 0f);
            left.anchorMax = new Vector2(0f, 1f);
            left.pivot = new Vector2(0f, 1f);
            left.offsetMin = Vector2.zero;
            left.offsetMax = new Vector2(COVER, 0f);

            RectTransform coverFrame = LibraryUi.CreateRect("Cover", left);
            LibraryWidgets.Place(coverFrame, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(COVER, COVER));
            LibraryWidgets.Shadow(coverFrame, LibraryTheme.Radius.PANEL, LibraryTheme.CoverShadow.BLUR, LibraryTheme.CoverShadow.DROP, LibraryTheme.CoverShadow.OPACITY);
            Image frame = LibraryWidgets.Panel("Frame", coverFrame, LibraryTheme.Radius.PANEL, LibraryTheme.Colors.CoverPlaceholder);
            LibraryUi.Stretch(frame.rectTransform);
            frame.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            LibraryWidgets.Icon(frame.transform, LibraryIcon.Wave, LibraryTheme.Colors.SurfaceSelected, 120f);
            _cover = LibraryUi.CreateImage("Jacket", frame.transform, Color.white);
            _cover.raycastTarget = false;
            _cover.enabled = false;
            LibraryUi.Stretch(_cover.rectTransform);

            float y = COVER + 32f;
            _play = ServerWidgets.LabelledButton(left, "Play", L.T("临时游玩"), LibraryIcon.Play, Play, COVER, PLAY_HEIGHT,
                LibraryTheme.Colors.DefaultAccent, LibraryTheme.Colors.TextOnAccent, UiCue.None, 26f);
            LibraryWidgets.Place((RectTransform)_play.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -y), new Vector2(COVER, PLAY_HEIGHT));
            y += PLAY_HEIGHT + 16f;
            float half = (COVER - 16f) * 0.5f;
            _download = ServerWidgets.LabelledButton(left, "Download", L.T("下载"), LibraryIcon.Download, Download, half, SMALL_HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None);
            LibraryWidgets.Outline((Image)_download.targetGraphic, SMALL_HEIGHT * 0.5f);
            LibraryWidgets.Place((RectTransform)_download.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -y), new Vector2(half, SMALL_HEIGHT));
            _preview = ServerWidgets.LabelledButton(left, "Preview", L.T("试听"), LibraryIcon.Wave, TogglePreview, half, SMALL_HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None);
            LibraryWidgets.Outline((Image)_preview.targetGraphic, SMALL_HEIGHT * 0.5f);
            LibraryWidgets.Place((RectTransform)_preview.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(half + 16f, -y), new Vector2(half, SMALL_HEIGHT));
            y += SMALL_HEIGHT + 22f;

            _progressTrack = LibraryWidgets.Panel("Progress", left, 3f, LibraryTheme.Colors.Overlay(31));
            LibraryWidgets.Place(_progressTrack.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -y), new Vector2(COVER, 6f));
            _progressFill = LibraryWidgets.Panel("Fill", _progressTrack.transform, 3f, LibraryTheme.Colors.DefaultAccent);
            _progressFill.rectTransform.anchorMin = Vector2.zero;
            _progressFill.rectTransform.anchorMax = new Vector2(0f, 1f);
            _progressFill.rectTransform.offsetMin = Vector2.zero;
            _progressFill.rectTransform.offsetMax = Vector2.zero;
            _progressTrack.gameObject.SetActive(false);
            _state = LibraryWidgets.Label("State", left, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            // Its reasons quote the server's engine title (P3-23).
            _state.richText = false;
            _state.textWrappingMode = TextWrappingModes.Normal;
            _state.overflowMode = TextOverflowModes.Ellipsis;
            _state.maxVisibleLines = 2;
            LibraryWidgets.Place(_state.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -(y + 16f)), new Vector2(COVER, 56f));

            // ------------------------------------------------ right: info, tags, tabs
            RectTransform right = LibraryUi.CreateRect("Right", main);
            LibraryWidgets.Inset(right, COVER + COLUMN_GAP, 0f, 0f, 0f);

            _chips = LibraryUi.CreateRect("Chips", right);
            LibraryWidgets.TopStrip(_chips, 0f, 0f, 0f, 40f);

            _title = LibraryUi.CreateText("Title", right, string.Empty, LibraryTheme.FontSize.DETAIL_TITLE, FontStyles.Bold, TextAlignmentOptions.TopLeft);
            _title.color = LibraryTheme.Colors.TextPrimary;
            _title.richText = false;
            _title.textWrappingMode = TextWrappingModes.Normal;
            _title.overflowMode = TextOverflowModes.Ellipsis;
            _title.maxVisibleLines = 2;
            LibraryWidgets.TopStrip(_title.rectTransform, 0f, 0f, 54f, 120f);

            _artists = CreditLine(right, L.T("艺术家"), 184f, out TextMeshProUGUI artistsCaption);
            _author = CreditLine(right, L.T("谱面作者"), 222f, out TextMeshProUGUI authorCaption);
            // One value column, past the wider caption (アーティスト is wider than the two characters it was sized for).
            float column = Mathf.Max(CREDIT_COLUMN, Mathf.Ceil(Mathf.Max(artistsCaption.preferredWidth, authorCaption.preferredWidth)) + 16f);
            LibraryWidgets.TopStrip(_artists.rectTransform, column, 0f, 184f, 34f);
            LibraryWidgets.TopStrip(_author.rectTransform, column, 0f, 222f, 34f);

            // Tags wrap onto up to MAX_TAG_ROWS rows; the tabs and the panel move down with them.
            _tags = LibraryUi.CreateRect("Tags", right);
            _tags.gameObject.AddComponent<RectMask2D>();
            right.gameObject.AddComponent<ResizeWatch>().Changed = () =>
            {
                if (!Mathf.Approximately(_tags.rect.width, _flowedWidth))
                {
                    FlowTags();
                }
            };

            RectTransform tabBar = LibraryUi.CreateRect("Tabs", right);
            _tabBar = tabBar;
            Image track = LibraryWidgets.Panel("Track", tabBar, LibraryTheme.Radius.Pill(TAB_HEIGHT), LibraryTheme.Colors.Control);
            LibraryWidgets.Outline(track, TAB_HEIGHT * 0.5f);
            LibraryWidgets.Place(track.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(TAB_WIDTH * 3f + 8f, TAB_HEIGHT));
            string[] tabNames = { L.T("简介"), L.T("社区"), L.T("排行榜") };
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                _tabs[i] = new Tab(track.transform, tabNames[i], i, () => SelectTab(index, true));
            }

            Image panel = LibraryWidgets.Panel("Panel", right, LibraryTheme.Radius.PANEL, CardColor);
            _panel = panel.rectTransform;
            LayoutBelowTags(1);
            LibraryWidgets.Outline(panel, LibraryTheme.Radius.PANEL);
            RectTransform inner = LibraryUi.CreateRect("Inner", panel.transform);
            LibraryWidgets.Inset(inner, 32f, 12f, 20f, 12f);
            for (int i = 0; i < 3; i++)
            {
                _panels[i] = LibraryUi.CreateRect(tabNames[i], inner);
                LibraryUi.Stretch(_panels[i]);
            }

            // Pulling a tab's list down refreshes what that tab shows.
            _descriptionContent = ServerWidgets.VerticalList(_panels[0], out ScrollRect descriptionScroll, 14f, new RectOffset(0, 12, 16, 24));
            PullToRefresh.Attach(descriptionScroll, RefreshDetails);
            _detailStatus = new ServerStatusView(_panels[0]);

            _commentsContent = ServerWidgets.VerticalList(_panels[1], out _commentsScroll, 14f, new RectOffset(0, 12, 16, 24));
            PullToRefresh.Attach(_commentsScroll, RefreshComments);
            _commentsStatus = new ServerStatusView(_panels[1]);

            _boardBar = LibraryUi.CreateRect("Boards", _panels[2]);
            LibraryWidgets.TopStrip(_boardBar, 0f, 12f, 16f, 60f);
            _boardDropdown = LibraryDropdown.Create(_boardBar, screen.Overlay, L.T("榜单"), 460f, 60f);
            LibraryWidgets.Place((RectTransform)_boardDropdown.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(460f, 60f));
            _boardInfo = LibraryWidgets.Label("Info", _boardBar, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Right);
            LibraryUi.Stretch(_boardInfo.rectTransform);
            RectTransform records = LibraryUi.CreateRect("Records", _panels[2]);
            LibraryWidgets.Inset(records, 0f, 0f, 0f, 88f);
            _recordsContent = ServerWidgets.VerticalList(records, out _recordsScroll, 6f, new RectOffset(0, 12, 4, 24));
            PullToRefresh.Attach(_recordsScroll, RefreshRecords);
            _recordsStatus = new ServerStatusView(records);

            screen.Preview.StateChanged += OnPreviewState;
            ShowLevel(level);
            SelectTab(0, false);
            LoadDetails();
            LoadCover();
        }

        // ---------------------------------------------------------------- tools (screenshots)

        internal Sprite Cover => _cover.sprite;

        internal bool HasDetails => _details != null;

        /// <summary>Leaderboards whose first page is kept.</summary>
        internal int KeptBoards => _firstRecords.Count;

        internal bool IsTabLoaded => _tab == 0 || (_tab == 1 ? _commentLoad == null : _recordLoad == null);

        internal void ShowTab(int index) => SelectTab(index, false);

        internal override void OnShown()
        {
            _presented = true;
            UpdateStatusVisibility();
            UpdateActions();
            _autoPreview = true;
            TryAutoPreview();
        }

        internal override void OnHidden()
        {
            _presented = false;
            _autoPreview = false;
            UpdateStatusVisibility();
            Screen.Preview.Stop();
        }

        internal override bool TryHandleBack()
        {
            if (_mismatch != null && _mismatch.IsOpen)
            {
                UiSound.Play(UiCue.Close);
                _mismatch.Decline();
                return true;
            }

            if (_boardDropdown.IsOpen)
            {
                _boardDropdown.Close();
                UiSound.Play(UiCue.Collapse);
                return true;
            }

            return false;
        }

        protected override void OnDispose()
        {
            Screen.Preview.StateChanged -= OnPreviewState;
            Cancel(ref _detailLoad);
            Cancel(ref _coverLoad);
            Cancel(ref _install);
            Cancel(ref _commentLoad);
            Cancel(ref _recordLoad);
            _closed.Cancel();
            _closed.Dispose();
            _mismatch?.Dispose();
            _detailStatus.Dispose();
            _commentsStatus.Dispose();
            _recordsStatus.Dispose();
        }

        // ---------------------------------------------------------------- level

        private void ShowLevel(SonolusLevel level)
        {
            _level = level;
            _title.text = level.Title;
            _artists.text = string.IsNullOrWhiteSpace(level.Artists) ? "—" : level.Artists;
            _author.text = string.IsNullOrWhiteSpace(level.Author) ? "—" : level.Author;
            BuildChips();
            BuildTags();
            UpdateActions();
        }

        private void BuildChips()
        {
            Clear(_chips);
            float x = 0f;
            x = PlaceChip(_chips, ServerWidgets.Chip(_chips, "LV " + _level.RatingText, null, LibraryTheme.Colors.Hairline, _accent, out float w0,
                40f, 22f, true), x, w0);
            string difficulty = SonolusLevelInstaller.DifficultyOf(_level);
            bool tagged = false;
            foreach (SonolusTag tag in _level.Tags)
            {
                tagged |= SonolusLevelInstaller.DifficultyNamed(tag.Title) == difficulty;
            }

            if (tagged)
            {
                x = PlaceChip(_chips, ServerWidgets.Chip(_chips, difficulty.ToUpperInvariant(), null, LibraryTheme.Colors.Hairline,
                    LibraryTheme.Colors.Difficulty(difficulty), out float w1, 40f, 22f, true), x, w1);
            }

            string engine = _level.EngineTitle ?? _level.EngineName;
            if (!string.IsNullOrEmpty(engine))
            {
                bool supported = SonolusLevelInstaller.IsSupported(_level, out _);
                PlaceChip(_chips, ServerWidgets.Chip(_chips, engine, null, LibraryTheme.Colors.Hairline,
                    supported ? LibraryTheme.Colors.TextSecondary : LibraryTheme.Colors.Warning, out float w2, richText: false), x, w2);
            }
        }

        private void BuildTags()
        {
            Clear(_tags);
            _tagChips.Clear();
            if (ChartRankCache.RanksEveryLevel(_session.Address))
            {
                var chip = ServerWidgets.Chip(_tags, "Ranked", LibraryIcon.Trophy, LibraryTheme.Colors.Control,
                    LibraryTheme.Colors.TextSecondary, out float width);
                _tagChips.Add((chip, width));
            }
            foreach (SonolusTag tag in _level.Tags)
            {
                string text = SonolusText.Localize(tag.Title, _session.Address);
                LibraryIcon? icon = ServerWidgets.IconFor(tag.Icon) ?? (string.IsNullOrEmpty(text) ? (LibraryIcon?)LibraryIcon.Tag : null);
                // UntitledCharts' staff ratings (Staff Pick, Spotlight) make a level Ranked on its main server.
                string rating = ChartRankCache.StaffRating(tag);
                if (rating != null)
                {
                    text = ChartRankCache.UntitledKey(_session.Address, _level.Name) != null ? "Ranked · " + rating : rating;
                }

                RectTransform chip = ServerWidgets.Chip(_tags, text ?? string.Empty, icon, LibraryTheme.Colors.Control,
                    LibraryTheme.Colors.TextSecondary, out float width, richText: false);
                _tagChips.Add((chip, width));
            }

            FlowTags();
        }

        // Lays the tags out in rows across the strip's width, a tag starting the next row when it
        // does not fit. Runs again when the width changes: it is unknown before the canvas sizes.
        private void FlowTags()
        {
            float limit = _tags.rect.width;
            _flowedWidth = limit;
            float x = 0f;
            int row = 0;
            foreach ((RectTransform chip, float natural) in _tagChips)
            {
                bool clamped = limit > 0f && natural > limit;
                float width = clamped ? limit : natural;
                chip.sizeDelta = new Vector2(width, chip.sizeDelta.y);
                chip.GetComponentInChildren<TextMeshProUGUI>().overflowMode = clamped ? TextOverflowModes.Ellipsis : TextOverflowModes.Overflow;
                if (x > 0f && limit > 0f && x + width > limit)
                {
                    row++;
                    x = 0f;
                }

                chip.anchorMin = new Vector2(0f, 1f);
                chip.anchorMax = new Vector2(0f, 1f);
                chip.pivot = new Vector2(0f, 1f);
                chip.anchoredPosition = new Vector2(x, -row * (ServerWidgets.CHIP_HEIGHT + TAG_ROW_GAP));
                x += width + TAG_GAP;
            }

            LayoutBelowTags(Mathf.Min(row + 1, MAX_TAG_ROWS));
        }

        private void LayoutBelowTags(int rows)
        {
            float height = rows * ServerWidgets.CHIP_HEIGHT + (rows - 1) * TAG_ROW_GAP;
            LibraryWidgets.TopStrip(_tags, 0f, 0f, TAGS_TOP, height);
            float tabTop = TAGS_TOP + height + 24f;
            LibraryWidgets.TopStrip(_tabBar, 0f, 0f, tabTop, TAB_HEIGHT);
            LibraryWidgets.Inset(_panel, 0f, 0f, 0f, tabTop + TAB_HEIGHT + 20f);
        }

        private static float PlaceChip(RectTransform row, RectTransform chip, float x, float width)
        {
            chip.anchorMin = new Vector2(0f, 0.5f);
            chip.anchorMax = new Vector2(0f, 0.5f);
            chip.pivot = new Vector2(0f, 0.5f);
            chip.anchoredPosition = new Vector2(x, 0f);
            return x + width + 10f;
        }

        private static TextMeshProUGUI CreditLine(RectTransform parent, string caption, float top, out TextMeshProUGUI name)
        {
            name = LibraryWidgets.Label("Caption-" + caption, parent, caption, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(name.rectTransform, 0f, 0f, top, 34f);
            TextMeshProUGUI value = ServerWidgets.ServerLabel("Credit-" + caption, parent, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.TopStrip(value.rectTransform, CREDIT_COLUMN, 0f, top, 34f);
            return value;
        }

        private void LoadDetails() => LoadDetails(_getDetails);

        /// <summary>The refresh button, or pulling the 简介 tab down: a refresh while the details are still on their way
        /// would only ask for them again, and one soon after the last waits (<see cref="SonolusSession.CanRefresh"/>).</summary>
        private void RefreshDetails()
        {
            if (_detailLoad != null || !MayRefresh(_session, DetailsList)) return;
            if (_details != null) ShowRefreshing();
            LoadDetails(_refreshDetails);
        }

        /// <summary>After a failure: asks again at once, with no wait.</summary>
        private void RetryDetails()
        {
            if (_detailLoad == null) LoadDetails(_refreshDetails);
        }

        private string DetailsList => "details/" + _level.Name;

        private string CommentsList => "comments/" + _level.Name;

        private string RecordsList => "records/" + _level.Name;

        private void LoadDetails(Func<string, CancellationToken, UniTask<SonolusLevelDetails>> getDetails)
        {
            _session.MarkAsked(DetailsList);
            Cancel(ref _detailLoad);
            _detailLoad = new CancellationTokenSource();
            LoadDetailsAsync(getDetails, _detailLoad.Token).Forget();
        }

        private async UniTaskVoid LoadDetailsAsync(Func<string, CancellationToken, UniTask<SonolusLevelDetails>> getDetails,
            CancellationToken cancellationToken)
        {
            if (_details == null)
            {
                _detailError = null;
                ShowDetailStatus();
            }

            try
            {
                SonolusLevelDetails details = await getDetails(_level.Name, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                await Screen.Installer.ObserveRankAsync(_session.Address, details.Level, cancellationToken);
                await Screen.Installer.CheckLegacyInstallationAsync(_session.Address, details.Level, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                Release(ref _detailLoad);
                bool first = _details == null;
                string board = ShownBoard;
                _details = details;
                _detailStatus.Hide();
                // Only a new address restarts the cover: a changed declaration alone would abort the
                // download in flight and ask again for the same URL.
                bool coverChanged = details.Level.Cover?.Url != _level.Cover?.Url;
                ShowLevel(details.Level);
                TryAutoPreview();
                ShowDescription();
                KeepBoard(board);
                SetupBoards();
                if (coverChanged || !_cover.enabled)
                {
                    LoadCover();
                }

                // A tab picked before there were details starts now. Refreshed details start nothing more.
                if (first && _tab == 1)
                {
                    StartComments();
                }
                else if (first && _tab == 2)
                {
                    StartRecords();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (cancellationToken.IsCancellationRequested) return;
                Release(ref _detailLoad);
                string message = SonolusException.MessageOf(exception);
                if (_details == null)
                {
                    _detailError = message;
                    ShowDetailStatus();
                    UpdateActions();
                }
                else if (_presented)
                {
                    ShowRefreshFailed(message);
                }
            }
        }

        private void ShowDescription()
        {
            Clear(_descriptionContent);
            string description = _details?.Description;
            TextMeshProUGUI body = ServerWidgets.Paragraph(_descriptionContent, "Description",
                string.IsNullOrWhiteSpace(description) ? L.T("作者没有写简介。") : SonolusText.Localize(description.Trim(), _session.Address),
                22f, string.IsNullOrWhiteSpace(description) ? LibraryTheme.Colors.TextMuted : LibraryTheme.Colors.TextSecondary);
            body.lineSpacing = 18f;

            RectTransform divider = ServerWidgets.ListItem(_descriptionContent, "Divider", 1f);
            Image line = LibraryUi.CreateImage("Line", divider, LibraryTheme.Colors.Hairline);
            line.raycastTarget = false;
            LibraryUi.Stretch(line.rectTransform);

            AddMeta(L.T("引擎"), (_level.EngineTitle ?? _level.EngineName ?? L.T("未知")) + (_level.EngineVersion > 0 ? "（v" + _level.EngineVersion + "）" : string.Empty));
            AddMeta(L.T("谱面 ID"), _level.Name);
            AddMeta(L.T("来源"), _session.Address.LevelPage(_level.Name));
        }

        private void AddMeta(string caption, string value)
        {
            RectTransform row = ServerWidgets.ListItem(_descriptionContent, "Meta-" + caption, 32f);
            TextMeshProUGUI name = LibraryWidgets.Label("Caption", row, caption, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.Inset(name.rectTransform, 0f, 0f, 0f, 0f);
            TextMeshProUGUI text = ServerWidgets.ServerLabel("Value", row, value, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.Inset(text.rectTransform, 120f, 0f, 0f, 0f);
        }

        private void LoadCover()
        {
            Cancel(ref _coverLoad);
            if (_level.Cover == null)
            {
                return;
            }

            _coverLoad = new CancellationTokenSource();
            LoadCoverAsync(_coverLoad.Token).Forget();
        }

        private async UniTaskVoid LoadCoverAsync(CancellationToken cancellationToken)
        {
            // The list's small cover fills in at once; the sharper one replaces it.
            if (Screen.Covers.TryGetLoaded(_session.Address, _level.Cover, out JacketThumbnail small))
            {
                ApplyCover(small);
            }

            try
            {
                JacketThumbnail sharp = await Screen.Covers.LoadAsync(_session.Address, _level.Cover, true, cancellationToken);
                if (!cancellationToken.IsCancellationRequested)
                {
                    ApplyCover(sharp);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                // RemoteCovers turns a bad cover into a placeholder; anything else is a gap to log.
                Debug.LogException(exception);
            }
        }

        private void ApplyCover(JacketThumbnail thumbnail)
        {
            if (thumbnail.Sprite == null)
            {
                return;
            }

            _cover.sprite = thumbnail.Sprite;
            _cover.enabled = true;
            _accent = thumbnail.Palette.Accent;
            Screen.SetPalette(thumbnail.Palette);
            BuildChips();
            UpdateActions();
        }

        // ---------------------------------------------------------------- download and play

        private SonolusInstallState InstallState => Screen.Installer.PlayableStateOf(_session.Address, _level);

        private void UpdateActions()
        {
            bool supported = SonolusLevelInstaller.IsSupported(_level, out string reason);
            bool installing = _install != null;
            SonolusInstallState state = InstallState;

            Color32 accent = _accent;
            string playLabel = state == SonolusInstallState.Missing ? L.T("临时游玩") : L.T("游玩");
            if (installing && _preparingPlay) playLabel = L.T("准备临时游玩…");
            ServerWidgets.SetLabelledButton(_play, playLabel, LibraryIcon.Play,
                supported ? accent : LibraryTheme.Colors.ControlActive, supported ? LibraryTheme.Colors.TextOnAccent : LibraryTheme.Colors.TextMuted);
            _play.interactable = !installing && (supported && _details != null || state != SonolusInstallState.Missing);

            if (installing)
            {
                ServerWidgets.SetLabelledButton(_download, L.T("取消"), LibraryIcon.Close, LibraryTheme.Colors.DangerSurface, LibraryTheme.Colors.Danger);
            }
            else if (state == SonolusInstallState.Installed)
            {
                ServerWidgets.SetLabelledButton(_download, L.T("已下载"), LibraryIcon.Check, LibraryTheme.Colors.Control, LibraryTheme.Colors.Success);
            }
            else if (state == SonolusInstallState.Outdated)
            {
                ServerWidgets.SetLabelledButton(_download, L.T("更新"), LibraryIcon.Refresh, LibraryTheme.Colors.Control, LibraryTheme.Colors.Warning);
            }
            else if (state == SonolusInstallState.NeedsRepair)
            {
                ServerWidgets.SetLabelledButton(_download, L.T("重新下载"), LibraryIcon.Refresh, LibraryTheme.Colors.Control, LibraryTheme.Colors.Warning);
            }
            else
            {
                ServerWidgets.SetLabelledButton(_download, L.T("下载"), LibraryIcon.Download, LibraryTheme.Colors.Control,
                    supported ? LibraryTheme.Colors.TextPrimary : LibraryTheme.Colors.TextMuted);
            }

            _download.interactable = installing || (supported && _details != null) || state != SonolusInstallState.Missing;
            _progressFill.color = accent;
            OnPreviewState(Screen.Preview.IsPlaying);

            if (installing)
            {
                return;
            }

            _progressTrack.gameObject.SetActive(false);
            if (_details == null && _level.EngineName == null)
            {
                // Opened from a link, so nothing is known about the level until its details arrive.
                // The reason and 重试 are on the status panel beside it.
                SetState(_detailError != null ? L.T("没能读取谱面信息。") : L.T("正在读取谱面信息…"), _detailError != null ? LibraryTheme.Colors.Danger : LibraryTheme.Colors.TextMuted);
            }
            else if (!supported)
            {
                SetState(reason, LibraryTheme.Colors.Warning);
            }
            else if (state == SonolusInstallState.Installed)
            {
                SetState(L.T("曲包已加入曲库，可离线游玩。"), LibraryTheme.Colors.TextMuted);
            }
            else if (state == SonolusInstallState.Outdated)
            {
                SetState(L.T("服务器上的谱面已更新。点「更新」替换曲库中的旧曲包。"), LibraryTheme.Colors.Warning);
            }
            else if (state == SonolusInstallState.NeedsRepair)
            {
                SetState(L.T("上次保留的文件未通过校验。点「重新下载」检查服务器上的文件。"), LibraryTheme.Colors.Warning);
            }
            else
            {
                SetState(_details == null ? L.T("正在读取谱面信息…") : L.T("「临时游玩」只暂存数据。「下载」将曲包加入曲库。"), LibraryTheme.Colors.TextMuted);
            }
        }

        private void SetState(string text, Color32 color)
        {
            _state.text = text ?? string.Empty;
            _state.color = color;
        }

        private void Play()
        {
            if (_install != null)
            {
                return;
            }

            // A copy whose files were deleted since is not played: it is downloaded again (X-G2).
            string installed = Screen.Installer.FindPlayableInstalled(_session.Address, _level.Name)?.RootDirectory;
            if (installed != null)
            {
                UiSound.Play(UiCue.Start);
                Screen.RequestPlay(installed, _level.Title);
                return;
            }

            if (!SonolusLevelInstaller.IsSupported(_level, out string reason))
            {
                UiSound.Play(UiCue.Blocked);
                Screen.ShowToast(reason);
                return;
            }

            if (_details == null)
            {
                UiSound.Play(UiCue.Blocked);
                return;
            }

            UiSound.Play(UiCue.Press);
            StartInstall(true);
        }

        private void Download()
        {
            if (_install != null)
            {
                UiSound.Play(UiCue.Cancel);
                Cancel(ref _install);
                _preparingPlay = false;
                UpdateActions();
                SetState(L.T("已取消。"), LibraryTheme.Colors.TextMuted);
                return;
            }

            SonolusInstallState state = InstallState;
            if (state == SonolusInstallState.Installed)
            {
                UiSound.Play(UiCue.Blocked);
                Screen.ShowToast(L.T("曲包已在曲库中"));
                return;
            }

            if (!SonolusLevelInstaller.IsSupported(_level, out string reason))
            {
                UiSound.Play(UiCue.Blocked);
                Screen.ShowToast(reason);
                return;
            }

            if (_details == null)
            {
                UiSound.Play(UiCue.Blocked);
                return;
            }

            UiSound.Play(UiCue.Press);
            StartInstall(false);
        }

        private void StartInstall(bool temporary)
        {
            string action = temporary ? L.T("临时游玩") : InstallState switch
            {
                SonolusInstallState.Outdated => L.T("更新"),
                SonolusInstallState.NeedsRepair => L.T("重新下载"),
                _ => L.T("下载"),
            };
            _preparingPlay = temporary;
            _install = new CancellationTokenSource();
            UpdateActions();
            _progressTrack.gameObject.SetActive(true);
            SetProgress(0f, L.T("准备{0}…", action));
            InstallAsync(temporary, action, _install.Token).Forget();
        }

        private async UniTaskVoid InstallAsync(bool temporary, string action, CancellationToken cancellationToken)
        {
            try
            {
                if (temporary)
                {
                    var package = await Screen.Installer.LoadTemporaryAsync(_session.Client, _details, SetProgress, cancellationToken,
                        ConfirmMismatchAsync);
                    cancellationToken.ThrowIfCancellationRequested();
                    FinishInstall();
                    if (Screen.IsPresented && Screen.Top == this)
                        Screen.RequestPlay(null, _level.Title, package);
                }
                else
                {
                    await Screen.Installer.InstallAsync(_session.Client, _details, SetProgress, cancellationToken, ConfirmMismatchAsync);
                    cancellationToken.ThrowIfCancellationRequested();
                    FinishInstall();
                    Screen.RaiseLibraryChanged();
                    UiSound.Play(UiCue.Success);
                    Screen.ShowToast(L.T("「{0}」的曲包已加入曲库", _level.Title));
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (SonolusException exception)
            {
                Fail(exception.Message);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Fail(L.T("{0}失败：{1}", action, exception.Message));
            }
        }

        // Some servers declare a stale hash for a file that is otherwise fine; the player decides.
        private UniTask<bool> ConfirmMismatchAsync(SonolusHashMismatch mismatch, CancellationToken cancellationToken)
        {
            _mismatch ??= new SonolusHashMismatchPanel(Screen.ModalLayer);
            return _mismatch.AskAsync(mismatch, cancellationToken);
        }

        private void FinishInstall()
        {
            _install?.Dispose();
            _install = null;
            _preparingPlay = false;
            UpdateActions();
        }

        private void Fail(string message)
        {
            FinishInstall();
            UiSound.Play(UiCue.Error);
            SetState(message, LibraryTheme.Colors.Danger);
        }

        private void SetProgress(float progress, string message)
        {
            if (_install == null)
            {
                return;
            }

            progress = Mathf.Clamp01(progress);
            _progressFill.rectTransform.anchorMax = new Vector2(progress, 1f);
            SetState(message + "  " + Mathf.RoundToInt(progress * 100f) + "%", LibraryTheme.Colors.TextSecondary);
        }

        /// <summary>
        /// Starts the preview once each time the page is shown. When the list entry carries no
        /// preview it waits for the details; once the player presses 试听 it leaves the preview alone.
        /// A level with only its full music has no preview (无试听).
        /// </summary>
        private void TryAutoPreview()
        {
            if (!_autoPreview || !_presented)
            {
                return;
            }

            SonolusPreviewPlayer preview = Screen.Preview;
            if (preview.IsPlaying || preview.IsLoading)
            {
                _autoPreview = false;
                return;
            }

            if (_level.Preview == null)
            {
                return;
            }

            _autoPreview = false;
            preview.Play(_session.Address, _level);
            ServerWidgets.SetLabelledButton(_preview, L.T("加载试听…"), LibraryIcon.Wave, LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary);
        }

        private void TogglePreview()
        {
            _autoPreview = false;
            SonolusPreviewPlayer preview = Screen.Preview;
            if (preview.IsPlaying || preview.IsLoading)
            {
                UiSound.Play(UiCue.Press);
                _previewByHand = false;
                preview.Stop();
                OnPreviewState(false);
                return;
            }

            if (_level.Preview == null)
            {
                UiSound.Play(UiCue.Blocked);
                Screen.ShowToast(L.T("该谱面没有试听"));
                return;
            }

            UiSound.Play(UiCue.Press);
            _previewByHand = true;
            preview.Play(_session.Address, _level);
            ServerWidgets.SetLabelledButton(_preview, L.T("加载试听…"), LibraryIcon.Wave, LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary);
        }

        private void OnPreviewState(bool playing)
        {
            // A preview asked for by hand that could not start says why; the one that starts by itself stays quiet.
            if (!playing && _previewByHand && _presented && Screen.Preview.LastFailure != null && !Screen.Preview.IsLoading)
            {
                Screen.ShowToast(L.T("无法试听：{0}", Screen.Preview.LastFailure));
            }

            if (!playing)
            {
                _previewByHand = false;
            }

            if (playing)
            {
                ServerWidgets.SetLabelledButton(_preview, L.T("停止试听"), LibraryIcon.Close, LibraryTheme.Colors.ControlActive, _accent);
            }
            else if (!Screen.Preview.IsLoading)
            {
                bool available = _level.Preview != null;
                ServerWidgets.SetLabelledButton(_preview, available ? L.T("试听") : L.T("无试听"), LibraryIcon.Wave, LibraryTheme.Colors.Control,
                    available ? LibraryTheme.Colors.TextPrimary : LibraryTheme.Colors.TextMuted);
            }
        }

        // ---------------------------------------------------------------- tabs

        private void UpdateStatusVisibility()
        {
            _detailStatus.SetPresented(_presented && _tab == 0);
            _commentsStatus.SetPresented(_presented && _tab == 1);
            _recordsStatus.SetPresented(_presented && _tab == 2);
        }

        private void ShowDetailStatus()
        {
            var status = _tab == 0 ? _detailStatus : _tab == 1 ? _commentsStatus : _recordsStatus;
            if (_detailError == null)
            {
                status.ShowLoading();
            }
            else
            {
                status.ShowError(_detailError, RetryDetails);
            }
        }

        private void SelectTab(int index, bool sound)
        {
            if (sound && index != _tab)
            {
                UiSound.Play(UiCue.Select);
            }

            _tab = index;
            UpdateStatusVisibility();
            for (int i = 0; i < 3; i++)
            {
                _tabs[i].Set(i == index);
                _panels[i].gameObject.SetActive(i == index);
            }

            if (_details == null)
            {
                ShowDetailStatus();
                return;
            }

            if (index == 1)
            {
                StartComments();
            }
            else if (index == 2)
            {
                StartRecords();
            }
        }

        /// <summary>
        /// Pulling the 社区 tab down: the comments again from the first page, unless a page is on its way. Those on screen
        /// stay until the new ones come, and for good when that fails.
        /// </summary>
        private void RefreshComments()
        {
            if (_details == null || !_commentsStarted || _commentLoad != null || !MayRefresh(_session, CommentsList)) return;
            if (_commentPage == 0 || !_details.HasCommunity)
            {
                RestartComments();
                return;
            }

            ShowRefreshing();
            _session.MarkAsked(CommentsList);
            LoadComments(true);
        }

        private void RestartComments()
        {
            _commentsStarted = false;
            StartComments();
        }

        private void StartComments()
        {
            if (_commentsStarted)
            {
                return;
            }

            _commentsStarted = true;
            _commentPage = 0;
            _commentCursor = null;
            _commentCount = 0;
            _commentsMoreButton = null;
            Clear(_commentsContent);
            if (!_details.HasCommunity)
            {
                _commentsStatus.ShowMessage(L.T("该谱面没有开放社区"));
                return;
            }

            _commentsStatus.ShowLoading(L.T("正在加载评论…"));
            _session.MarkAsked(CommentsList);
            LoadComments(false);
        }

        /// <param name="refresh">The first page again, in place of what is shown; otherwise the next page, after it.</param>
        private void LoadComments(bool refresh)
        {
            Cancel(ref _commentLoad);
            _commentLoad = new CancellationTokenSource();
            LoadCommentsAsync(refresh, _commentLoad.Token).Forget();
        }

        private async UniTaskVoid LoadCommentsAsync(bool refresh, CancellationToken cancellationToken)
        {
            int index = refresh ? 0 : _commentPage;
            string cursor = refresh ? null : _commentCursor;
            SetMoreButton(_commentsMoreButton, L.T("加载中…"), false);
            try
            {
                SonolusPage<SonolusComment> page = await _session.Client.ListCommentsAsync(_level.Name, index, cursor, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                Release(ref _commentLoad);
                if (refresh)
                {
                    Clear(_commentsContent);
                    _commentsMoreButton = null;
                    _commentCount = 0;
                    _commentsScroll.StopMovement();
                    _commentsScroll.verticalNormalizedPosition = 1f;
                }

                if (_commentsMoreButton != null)
                {
                    UnityEngine.Object.Destroy(_commentsMoreButton.transform.parent.gameObject);
                    _commentsMoreButton = null;
                }

                foreach (SonolusComment comment in page.Items)
                {
                    AddComment(comment);
                }

                // Each page is a tap, yet rows still end: at a cursor that does not move or past the row limit (P2-11).
                _commentsMore = page.Items.Count > 0 && page.HasMoreAfter(index)
                    && !(page.UsesCursor && string.Equals(page.Cursor, cursor, StringComparison.Ordinal))
                    && _commentCount < SonolusLimits.DETAIL_ROWS;
                _commentCursor = page.UsesCursor ? page.Cursor : null;
                _commentPage = index + 1;
                if (_commentCount == 0)
                {
                    _commentsStatus.ShowMessage(L.T("还没有评论"));
                }
                else
                {
                    _commentsStatus.Hide();
                }

                if (_commentsMore)
                {
                    _commentsMoreButton = AddMoreButton(_commentsContent, () => LoadComments(false));
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (cancellationToken.IsCancellationRequested) return;
                Release(ref _commentLoad);
                string message = SonolusException.MessageOf(exception);
                if (refresh)
                {
                    SetMoreButton(_commentsMoreButton, L.T("加载更多"), true);
                    // On another tab it would read as that tab's failure.
                    if (_presented && _tab == 1) ShowRefreshFailed(message);
                }
                else if (_commentPage == 0)
                {
                    _commentsStatus.ShowError(message, RestartComments);
                }
                else
                {
                    SetMoreButton(_commentsMoreButton, L.T("重试"), true);
                    Screen.ShowToast(message);
                }
            }
        }

        private void AddComment(SonolusComment comment)
        {
            _commentCount++;
            RectTransform item = LibraryUi.CreateRect("Comment", _commentsContent);
            var layout = item.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(24, 24, 18, 20);
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            Image background = LibraryWidgets.Panel("Background", item, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
            background.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            LibraryUi.Stretch(background.rectTransform);

            RectTransform header = ServerWidgets.ListItem(item, "Header", 30f);
            Image avatar = LibraryWidgets.Icon(header, LibraryIcon.User, LibraryTheme.Colors.TextMuted, 24f);
            LibraryWidgets.Place(avatar.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(24f, 24f));
            TextMeshProUGUI author = ServerWidgets.ServerLabel("Author", header, comment.Author, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.Inset(author.rectTransform, 34f, 0f, 200f, 0f);
            TextMeshProUGUI time = LibraryWidgets.Label("Time", header, ServerWidgets.DescribeTime(comment.Time), LibraryTheme.FontSize.CAPTION,
                LibraryTheme.Colors.TextMuted, FontStyles.Normal, TextAlignmentOptions.Right);
            LibraryUi.Stretch(time.rectTransform);

            ServerWidgets.Paragraph(item, "Content", comment.Content, 21f, LibraryTheme.Colors.TextSecondary);
        }

        /// <summary>The leaderboard picked, by name; null when the level has none.</summary>
        private string ShownBoard =>
            _details != null && _board >= 0 && _board < _details.Leaderboards.Count ? _details.Leaderboards[_board].Name : null;

        /// <summary>
        /// After the details were read again: the leaderboard on screen stays, with its rows and paging, wherever it stands
        /// in the new list. One that is gone takes its rows along, and the first one left is read when the player asks for it.
        /// </summary>
        private void KeepBoard(string shown)
        {
            // Boards that come and go stay kept, but not without end when the server renames them at every refresh.
            if (_firstRecords.Count > SonolusLimits.LEADERBOARDS) ForgetMissingBoards(_firstRecords);
            if (_recordErrors.Count > SonolusLimits.LEADERBOARDS) ForgetMissingBoards(_recordErrors);
            _board = 0;
            for (int i = 0; shown != null && i < _details.Leaderboards.Count; i++)
            {
                if (string.Equals(_details.Leaderboards[i].Name, shown, StringComparison.Ordinal))
                {
                    _board = i;
                    return;
                }
            }

            if (!_recordsStarted) return;
            ResetRecords();
            if (_tab != 2) return;
            string first = ShownBoard;
            if (first == null || _firstRecords.ContainsKey(first) || _recordErrors.ContainsKey(first))
            {
                // Nothing to ask for.
                StartRecords();
            }
            else
            {
                _recordsStatus.ShowError(L.T("榜单有变化。"), StartRecords, L.T("查看"));
            }
        }

        private void ForgetMissingBoards<T>(Dictionary<string, T> kept)
        {
            foreach (string name in new List<string>(kept.Keys))
            {
                bool listed = false;
                foreach (SonolusLeaderboard board in _details.Leaderboards)
                {
                    listed |= string.Equals(board.Name, name, StringComparison.Ordinal);
                }

                if (!listed) kept.Remove(name);
            }
        }

        private void SetupBoards()
        {
            IReadOnlyList<SonolusLeaderboard> boards = _details?.Leaderboards;
            if (boards == null || boards.Count == 0)
            {
                _boardBar.gameObject.SetActive(false);
                return;
            }

            _boardBar.gameObject.SetActive(true);
            var titles = new List<string>();
            foreach (SonolusLeaderboard board in boards)
            {
                titles.Add(SonolusText.Localize(board.Title, _session.Address));
            }

            _boardDropdown.SetOptions(titles, _board, SelectBoard);
            _boardDropdown.SetAccent(_accent);
        }

        /// <summary>Shows another leaderboard, as picked from the 榜单 menu.</summary>
        internal void SelectBoard(int index)
        {
            if (index != _board && _details != null && index >= 0 && index < _details.Leaderboards.Count)
            {
                _board = index;
                SetupBoards();
                ResetRecords();
                StartRecords();
            }
        }

        /// <summary>
        /// Pulling the 排行榜 tab down: the shown leaderboard again from the first page, unless a page is on its way. Its
        /// rows stay until the new ones come, and for good when that fails; the other leaderboards' first pages stay kept.
        /// </summary>
        private void RefreshRecords()
        {
            if (ShownBoard == null || _recordLoad != null || !MayRefresh(_session, RecordsList)) return;
            if (_recordPage == 0)
            {
                RestartRecords();
                return;
            }

            ShowRefreshing();
            LoadRecords(true);
        }

        /// <summary>
        /// Opening the tab, or picking a leaderboard: shows what is known of it, and asks only when nothing is. A first page
        /// that failed shows its error again; 重试 and a refresh ask again (<see cref="RestartRecords"/>).
        /// </summary>
        private void StartRecords()
        {
            if (_recordsStarted)
            {
                return;
            }

            _recordsStarted = true;
            string board = ShownBoard;
            if (board == null)
            {
                _recordsStatus.ShowMessage(L.T("该谱面没有排行榜"));
                return;
            }

            if (_recordErrors.TryGetValue(board, out string error))
            {
                _recordsStatus.ShowError(error, RestartRecords);
                return;
            }

            _recordsStatus.ShowLoading(L.T("正在加载排行榜…"));
            LoadRecords(false);
        }

        private void RestartRecords()
        {
            string board = ShownBoard;
            if (board != null) _recordErrors.Remove(board);
            ResetRecords();
            StartRecords();
        }

        /// <summary>Takes the rows off the tab and stops what was loading into them; a first page is still read and kept.</summary>
        private void ResetRecords()
        {
            _recordsStarted = false;
            Cancel(ref _recordLoad);
            Clear(_recordsContent);
            _recordsMoreButton = null;
            _recordPage = 0;
            _recordCursor = null;
            _recordCount = 0;
            _boardInfo.text = string.Empty;
        }

        /// <param name="refresh">The first page again, in place of what is shown; otherwise the next page, after it.</param>
        private void LoadRecords(bool refresh)
        {
            Cancel(ref _recordLoad);
            _recordLoad = new CancellationTokenSource();
            LoadRecordsAsync(ShownBoard, refresh, _recordLoad.Token).Forget();
        }

        private async UniTaskVoid LoadRecordsAsync(string board, bool refresh, CancellationToken cancellationToken)
        {
            int index = refresh ? 0 : _recordPage;
            string cursor = refresh ? null : _recordCursor;
            SetMoreButton(_recordsMoreButton, L.T("加载中…"), false);
            try
            {
                SonolusPage<SonolusRecord> page;
                IReadOnlyList<SonolusRecord> records;
                if (index == 0)
                {
                    // Switching back to a leaderboard shows what it showed, empty or not, without asking again (P3-22).
                    if (refresh || !_firstRecords.TryGetValue(board, out KeptRecords first))
                    {
                        first = await ReadFirstRecordsAsync(board).AttachExternalCancellation(cancellationToken);
                    }

                    page = first.Page;
                    records = first.Records;
                }
                else
                {
                    page = await _session.Client.ListRecordsAsync(_level.Name, board, index, cursor, cancellationToken);
                    records = page.Items;
                }

                cancellationToken.ThrowIfCancellationRequested();

                Release(ref _recordLoad);
                if (refresh)
                {
                    Clear(_recordsContent);
                    _recordsMoreButton = null;
                    _recordCount = 0;
                    _recordsScroll.StopMovement();
                    _recordsScroll.verticalNormalizedPosition = 1f;
                }

                if (_recordsMoreButton != null)
                {
                    UnityEngine.Object.Destroy(_recordsMoreButton.transform.parent.gameObject);
                    _recordsMoreButton = null;
                }

                foreach (SonolusRecord record in records)
                {
                    AddRecord(record);
                }

                _recordsMore = page.Items.Count > 0 && page.HasMoreAfter(index)
                    && !(page.UsesCursor && string.Equals(page.Cursor, cursor, StringComparison.Ordinal))
                    && _recordCount < SonolusLimits.DETAIL_ROWS;
                _recordCursor = page.UsesCursor ? page.Cursor : null;
                _recordPage = index + 1;
                _boardInfo.text = _recordCount > 0
                    ? L.N("{0} 条记录", "{0} 条记录", _recordCount)
                        + (page.PageCount > 0 ? "  ·  " + L.N("共 {0} 页", "共 {0} 页", page.PageCount) : string.Empty)
                    : string.Empty;
                if (_recordCount == 0)
                {
                    _recordsStatus.ShowMessage(L.T("还没有人上榜"));
                }
                else
                {
                    _recordsStatus.Hide();
                }

                if (_recordsMore)
                {
                    _recordsMoreButton = AddMoreButton(_recordsContent, () => LoadRecords(false));
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (cancellationToken.IsCancellationRequested) return;
                Release(ref _recordLoad);
                string message = SonolusException.MessageOf(exception);
                if (refresh)
                {
                    SetMoreButton(_recordsMoreButton, L.T("加载更多"), true);
                    if (_presented && _tab == 2) ShowRefreshFailed(message);
                }
                else if (_recordPage == 0)
                {
                    _recordErrors[board] = message;
                    _recordsStatus.ShowError(message, RestartRecords);
                }
                else
                {
                    SetMoreButton(_recordsMoreButton, L.T("重试"), true);
                    Screen.ShowToast(message);
                }
            }
        }

        /// <summary>
        /// A leaderboard's first page from the server, or the read of it already on its way. It is kept, or why it failed,
        /// even when the player has gone to another leaderboard by then: coming back asks for nothing.
        /// </summary>
        private UniTask<KeptRecords> ReadFirstRecordsAsync(string board)
        {
            if (_firstReads.TryGetValue(board, out UniTaskCompletionSource<KeptRecords> started))
            {
                return started.Task;
            }

            var source = new UniTaskCompletionSource<KeptRecords>();
            _firstReads[board] = source;
            _session.MarkAsked(RecordsList);
            ReadAsync(_closed.Token).Forget();
            return source.Task;

            async UniTaskVoid ReadAsync(CancellationToken closed)
            {
                try
                {
                    SonolusPage<SonolusRecord> page = await _session.Client.ListRecordsAsync(_level.Name, board, 0, null, closed);
                    IReadOnlyList<SonolusRecord> records = page.Items;
                    if (records.Count == 0)
                    {
                        // Some servers only fill the leaderboard's top records: for them this is the only source.
                        records = await _session.Client.GetTopRecordsAsync(_level.Name, board, closed);
                    }

                    closed.ThrowIfCancellationRequested();
                    var first = new KeptRecords(page, records);
                    _firstRecords[board] = first;
                    _firstReads.Remove(board);
                    source.TrySetResult(first);
                }
                catch (Exception exception)
                {
                    _firstReads.Remove(board);
                    if (!closed.IsCancellationRequested && !_firstRecords.ContainsKey(board))
                    {
                        _recordErrors[board] = SonolusException.MessageOf(exception);
                    }

                    source.TrySetException(exception);
                }
            }
        }

        private void AddRecord(SonolusRecord record)
        {
            _recordCount++;
            RectTransform row = ServerWidgets.ListItem(_recordsContent, "Record", 64f);
            Image background = LibraryWidgets.Panel("Background", row, 14f,
                _recordCount % 2 == 1 ? LibraryTheme.Colors.Control : LibraryTheme.Colors.Overlay(6));
            LibraryUi.Stretch(background.rectTransform);

            int position = _recordCount;
            Color32 rankColor = position == 1 ? _gold : position <= 3 ? _accent : LibraryTheme.Colors.TextSecondary;
            TextMeshProUGUI rank = ServerWidgets.ServerLabel("Rank", row, string.IsNullOrEmpty(record.Rank) ? "#" + position : record.Rank,
                30f, rankColor, FontStyles.Bold, TextAlignmentOptions.Center);
            LibraryUi.UseCondensedFont(rank);
            LibraryWidgets.Place(rank.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(96f, 64f));
            TextMeshProUGUI player = ServerWidgets.ServerLabel("Player", row, record.Player, 22f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.Inset(player.rectTransform, 120f, 0f, 380f, 0f);
            TextMeshProUGUI value = ServerWidgets.ServerLabel("Value", row, record.Value, 24f, LibraryTheme.Colors.TextSecondary,
                FontStyles.Normal, TextAlignmentOptions.Right);
            LibraryUi.UseSpacedCondensedFont(value, 2f);
            LibraryWidgets.Place(value.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-24f, 0f), new Vector2(360f, 64f));
        }

        private static Button AddMoreButton(RectTransform content, Action load)
        {
            RectTransform item = ServerWidgets.ListItem(content, "More", 76f);
            Button button = LibraryWidgets.PillButton("More", item, L.T("加载更多"), () => load(), 240f, 60f,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.Outline((Image)button.targetGraphic, 30f);
            LibraryWidgets.Place((RectTransform)button.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(240f, 60f));
            return button;
        }

        private static void SetMoreButton(Button button, string label, bool interactable)
        {
            if (button == null)
            {
                return;
            }

            button.interactable = interactable;
            button.GetComponentInChildren<TextMeshProUGUI>().text = label;
        }

        private static void Clear(RectTransform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                GameObject child = parent.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
        }

        /// <summary>A finished load's source, disposed without cancelling.</summary>
        private static void Release(ref CancellationTokenSource source)
        {
            source?.Dispose();
            source = null;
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

        /// <summary>Tells the page when the right column changes size, so the tags can wrap again.</summary>
        private sealed class ResizeWatch : MonoBehaviour
        {
            internal Action Changed;

            private void OnRectTransformDimensionsChange() => Changed?.Invoke();
        }

        /// <summary>One of the 简介 / 社区 / 排行榜 segments.</summary>
        private sealed class Tab
        {
            private readonly Image _background;
            private readonly TextMeshProUGUI _label;

            internal Tab(Transform track, string label, int index, Action onClick)
            {
                float inner = TAB_HEIGHT - 8f;
                Button button = LibraryWidgets.PillButton("Tab-" + label, track, label, () => onClick(), TAB_WIDTH, inner,
                    LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, LibraryTheme.FontSize.BODY, sound: UiCue.None);
                LibraryWidgets.Place((RectTransform)button.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(4f + index * TAB_WIDTH, 0f), new Vector2(TAB_WIDTH, inner));
                _background = (Image)button.targetGraphic;
                _label = button.GetComponentInChildren<TextMeshProUGUI>();
            }

            internal void Set(bool current)
            {
                _background.color = current ? LibraryTheme.Colors.TextPrimary : new Color32(255, 255, 255, 0);
                _label.color = current ? LibraryTheme.Colors.TextOnAccent : LibraryTheme.Colors.TextSecondary;
                LibraryUi.ApplyCjkTextStyle(_label, current ? FontStyles.Bold : FontStyles.Normal);
            }
        }

        private sealed class KeptRecords
        {
            internal KeptRecords(SonolusPage<SonolusRecord> page, IReadOnlyList<SonolusRecord> records)
            {
                Page = page;
                Records = records;
            }

            internal SonolusPage<SonolusRecord> Page { get; }
            internal IReadOnlyList<SonolusRecord> Records { get; }
        }
    }
}
