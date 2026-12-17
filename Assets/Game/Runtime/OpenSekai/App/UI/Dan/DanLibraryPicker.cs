using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Chooses a chart from the library for 剪辑 and 段位. The card holds the library's browsing half
    /// (<see cref="LibraryBrowser"/>: 曲库 and its count, grouping, sorting, list or grid), narrower than
    /// on the library page and with its grid three jackets wide; the search box heads the card with the
    /// close button beside it. A tap on a chart picks it. Grouping, sorting and the layout are kept on
    /// this device, apart from the library page's own.
    /// </summary>
    internal sealed class DanLibraryPicker : ILibraryBrowseHost, IDisposable
    {
        internal const int GRID_COLUMNS = 3;

        // The body is 720 wide, against the library page's list column of about 860; any narrower and
        // 分组 shrinks until its choice no longer reads.
        private const float CARD_WIDTH = 800f;
        private const float CARD_HEIGHT = 960f;
        private const float SEARCH_HEIGHT = 64f;

        // LibraryModal's close button: 64 wide, 28 in from the card's right edge.
        private const float CLOSE_INSET = 28f + 64f + 16f;
        private const int THUMBNAIL_CAPACITY = 48;
        private const string SORT_PREFERENCE = "picker.sort";
        private const string GROUP_PREFERENCE = "picker.group";
        private const string VIEW_PREFERENCE = "picker.view";

        /// <summary>The empty list of 段位's picker when the library has packages but no chart it can take.</summary>
        internal static string NoDanCandidates => L.T("曲库中没有可用于段位的谱面");

        private readonly Action<SongPackageItem> _pick;
        private readonly Func<SongPackageItem, bool> _isCandidate;
        private readonly string _noCandidates;
        private readonly Func<IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary>> _loadHistory;
        private readonly LibraryModel _model = new LibraryModel();
        private readonly LibraryBrowser _browser;
        private LibraryModal _modal;
        private TMP_InputField _search;
        private TextMeshProUGUI _message;
        private JacketThumbnails _thumbnails;
        private SongPackageItem[] _items = Array.Empty<SongPackageItem>();
        private IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> _history;
        private SongPackageItem _selected;
        private LibraryViewMode _viewMode;
        private int _bindings;
        private bool _disposed;

        /// <param name="parent">Full-screen layer the card opens over.</param>
        /// <param name="pick">A chart was tapped; the owner closes the card when it takes it.</param>
        /// <param name="isCandidate">Which packages are offered; playable ones with a score key by default.</param>
        /// <param name="loadHistory">Play history per score key for the badges; the cached history by default.</param>
        /// <param name="stepwise">Build in pieces, through <see cref="Steps"/>; otherwise at once.</param>
        /// <param name="noCandidates">The empty list when the library has packages but none of them is a candidate.</param>
        internal DanLibraryPicker(RectTransform parent, Action<SongPackageItem> pick,
            Func<SongPackageItem, bool> isCandidate = null,
            Func<IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary>> loadHistory = null, bool stepwise = false,
            string noCandidates = null)
        {
            _isCandidate = isCandidate ?? DanLibrarySong.IsCandidate;
            _noCandidates = noCandidates ?? NoDanCandidates;
            _pick = pick;
            _loadHistory = loadHistory ?? CustomMusicScorePlayHistoryStorage.LoadSummaries;
            LibraryPresenter.ReadSortPreferences(SORT_PREFERENCE, _model);
            _model.SetGroupKey(LibraryPresenter.ReadPreference(GROUP_PREFERENCE, _model.GroupKey));
            _viewMode = LibraryPresenter.ReadPreference(VIEW_PREFERENCE, LibraryViewMode.List);
            _browser = new LibraryBrowser(this, GRID_COLUMNS, onCard: true);
            Steps = Build(parent);
            if (!stepwise) LibraryUi.RunSteps(Steps);
        }

        /// <summary>The build, a piece per step; the card is usable once it has run to the end.</summary>
        internal IEnumerator<object> Steps { get; }

        internal bool IsOpen => _modal != null && _modal.IsOpen;

        internal LibraryBrowser Browser => _browser;

        internal TMP_InputField Search => _search;

        private IEnumerator<object> Build(RectTransform parent)
        {
            RectTransform root = LibraryUi.CreateRect("DanLibraryPicker", parent);
            LibraryUi.Stretch(root);
            // Kept awake: opening only switches its canvas on, and the cells it made stay ready.
            _modal = new LibraryModal(root, new Vector2(CARD_WIDTH, CARD_HEIGHT), string.Empty, Close, stayAwake: true);
            _modal.Title.gameObject.SetActive(false);

            // The search box takes the title's place, beside the close button.
            _search = LibraryBrowser.CreateSearchField(_modal.Card, SEARCH_HEIGHT);
            _search.textComponent.richText = false;
            float padding = LibraryTheme.Layout.MODAL_PADDING;
            LibraryWidgets.TopStrip((RectTransform)_search.transform, padding, CLOSE_INSET,
                (LibraryTheme.Layout.MODAL_HEADER_HEIGHT - SEARCH_HEIGHT) * 0.5f, SEARCH_HEIGHT);
            _search.onValueChanged.AddListener(Filter);

            _message = PackWidgets.UserLabel("Status", _modal.Card, string.Empty, LibraryTheme.FontSize.CAPTION,
                LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.BottomStrip(_message.rectTransform, padding, padding, 6f, 28f);

            // Above the card, for the dropdown lists.
            RectTransform overlay = LibraryUi.CreateRect("Overlay", root);
            LibraryUi.Stretch(overlay);
            yield return null;

            const float CONTROL_HEIGHT = LibraryTheme.Layout.CONTROL_HEIGHT;
            RectTransform bar = LibraryUi.CreateRect("TopBar", _modal.Body);
            LibraryWidgets.TopStrip(bar, 0f, 0f, 0f, CONTROL_HEIGHT);
            _browser.BuildControls(bar, overlay, 0f, 1f);
            yield return null;

            RectTransform column = LibraryUi.CreateRect("ListColumn", _modal.Body);
            LibraryWidgets.Inset(column, 0f, 0f, 0f, CONTROL_HEIGHT + LibraryBrowser.CONTROLS_GAP);
            _browser.BuildList(column);
        }

        internal void Show() => Show(SongPackageManager.Shared.LoadItems);

        /// <param name="loadItems">The library's packages; only the candidates among them are offered.</param>
        /// <param name="selected">The chart chosen now, marked and scrolled to; none when null.</param>
        internal void Show(Func<IReadOnlyList<SongPackageItem>> loadItems, SongPackageItem selected = null)
        {
            LibraryUi.RunSteps(Steps);
            string error = null;
            bool libraryEmpty = false;
            try
            {
                IReadOnlyList<SongPackageItem> library = loadItems();
                libraryEmpty = library.Count == 0;
                _items = library.Where(_isCandidate).ToArray();
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                _items = Array.Empty<SongPackageItem>();
                error = L.T("无法读取曲库");
            }

            // A library with packages but none this card can take is not an empty library.
            _browser.EmptyText = error ?? (libraryEmpty ? LibraryBrowser.NoPackages : _noCandidates);

            _history = _loadHistory();
            _selected = selected;
            _thumbnails ??= new JacketThumbnails(LibraryBrowser.ThumbnailDirectory, capacity: THUMBNAIL_CAPACITY);
            _browser.Thumbnails = _thumbnails;
            _search.SetTextWithoutNotify(string.Empty);
            _model.SearchText = string.Empty;
            _modal.Open();
            Render(acrossFrames: true);
            SetMessage(error ?? string.Empty);
        }

        internal void Close()
        {
            if (_modal == null) return;
            _bindings++;
            DeferBinding(false);
            _search.DeactivateInputField();
            _browser.CloseDropdowns();
            _modal.Close();
            // The cells give their jackets back, and the jackets their memory, until the card opens again.
            _browser.Clear();
            _thumbnails?.Dispose();
            _thumbnails = null;
            _browser.Thumbnails = null;
            _items = Array.Empty<SongPackageItem>();
        }

        /// <summary>
        /// The Android back key: an open dropdown list first, then the card. The owner plays the sound it
        /// returns: <see cref="UiCue.Collapse"/> for a dropdown list, as on the library page, and
        /// <see cref="UiCue.Close"/> for the card.
        /// </summary>
        internal UiCue Back()
        {
            if (_browser.IsDropdownOpen)
            {
                _browser.CloseDropdowns();
                return UiCue.Collapse;
            }

            Close();
            return UiCue.Close;
        }

        internal void SetMessage(string message) => _message.text = message;

        public void Dispose()
        {
            _disposed = true;
            _bindings++;
            _browser.Release();
            _thumbnails?.Dispose();
            _thumbnails = null;
            _modal?.Dispose();
        }

        private void Filter(string text)
        {
            _model.SearchText = text ?? string.Empty;
            Render();
        }

        /// <param name="acrossFrames">
        /// Bind the cells one a frame, then make two rows more ahead (12.4): on opening and on a switch
        /// of layout, where the list's cells may still have to be made, each 14–22 ms on a Dimensity 8100.
        /// </param>
        private void Render(bool acrossFrames = false)
        {
            if (acrossFrames) DeferBinding(true);
            LibraryListing listing = _model.Build(_items, _history);
            _browser.Render(new LibraryViewState(listing, _model.GroupKey, _model.SortKey, _model.SortDirection, _viewMode, _selected, _history));
            if (acrossFrames) BindAcrossFramesAsync(++_bindings).Forget();
        }

        private async UniTaskVoid BindAcrossFramesAsync(int pass)
        {
            bool Current() => pass == _bindings && !_disposed && IsOpen;
            while (Current() && !_browser.ActiveList.BindNextVisibleCell())
            {
                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            if (!Current()) return;
            DeferBinding(false);
            VirtualListView list = _browser.ActiveList;
            int extra = 2 * (_viewMode == LibraryViewMode.Grid ? GRID_COLUMNS : 1);
            while (Current() && list == _browser.ActiveList && list.PrewarmCell(_items.Length, extra))
            {
                await UniTask.Yield(PlayerLoopTiming.Update);
            }
        }

        private void DeferBinding(bool deferred)
        {
            if (!_browser.HasList) return;
            _browser.RowList.DeferBinding = _browser.TileList.DeferBinding = deferred;
        }

        void ILibraryBrowseHost.SetGroupMode(LibraryGroupKey key)
        {
            _model.SetGroupKey(key);
            LibraryPresenter.WritePreference(GROUP_PREFERENCE, key);
            Render();
        }

        void ILibraryBrowseHost.SetSort(LibrarySortKey key)
        {
            _model.SortKey = key;
            LibraryPresenter.WritePreference(SORT_PREFERENCE, key);
            Render();
        }

        void ILibraryBrowseHost.SetSortDirection(LibrarySortDirection direction)
        {
            _model.SortDirection = direction;
            LibraryPresenter.WriteSortDirection(SORT_PREFERENCE, _model);
            Render();
        }

        void ILibraryBrowseHost.SetViewMode(LibraryViewMode mode)
        {
            if (_viewMode == mode) return;
            _viewMode = mode;
            LibraryPresenter.WritePreference(VIEW_PREFERENCE, mode);
            Render(acrossFrames: true);
            UiSound.Play(UiCue.Select);
        }

        void ILibraryBrowseHost.SelectGroup(string group)
        {
            _model.SelectedGroup = group;
            Render();
        }

        void ILibraryBrowseHost.Select(SongPackageItem item)
        {
            if (item != null) _pick(item);
        }
    }
}
