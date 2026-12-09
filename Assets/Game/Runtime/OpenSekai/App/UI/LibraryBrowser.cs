using System;
using System.Collections.Generic;
using System.IO;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Diagnostics;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>What the library's browsing half reports back: a choice in its controls, a tap on a package.</summary>
    internal interface ILibraryBrowseHost
    {
        void SetGroupMode(LibraryGroupKey key);
        void SetSort(LibrarySortKey key);
        void SetViewMode(LibraryViewMode mode);

        /// <summary>A group chip; null for 全部.</summary>
        void SelectGroup(string group);

        /// <summary>A tapped cell's package.</summary>
        void Select(SongPackageItem item);
    }

    /// <summary>
    /// The library's browsing half: 曲库 with its count, the group and sort dropdowns and the list / grid
    /// switch in a row, the group chips and the package list (rows or a jacket grid) under them. The
    /// library page shows it beside the selected package's details; the chart pickers of 剪辑 and 段位
    /// show it alone on a card, narrower and with fewer grid columns. It draws the state its host hands
    /// it and reports input back to the host.
    /// </summary>
    internal sealed class LibraryBrowser
    {
        internal const float LIST_PADDING_TOP = 8f;

        /// <summary>Gap between the controls row and the list when both sit in one column.</summary>
        internal const float CONTROLS_GAP = 14f;

        /// <summary>The empty list of a library with no package in it.</summary>
        internal const string NO_PACKAGES = "还没有曲包";

        private const string THUMBNAIL_FOLDER = "JacketThumbnails";
        private const float CONTROL_HEIGHT = LibraryTheme.Layout.CONTROL_HEIGHT;
        private const float TITLE_WIDTH = 84f;
        private const float COUNT_OFFSET = 96f;
        private const float GROUP_DROPDOWN_WIDTH = 216f;
        private const float SORT_DROPDOWN_WIDTH = 236f;

        // The list's viewport reaches past its column so a selected row can slide and a selected
        // tile can grow without being clipped; the layout pads the cells back into the column.
        private const float VIEWPORT_BLEED_LEFT = 8f;
        private const float VIEWPORT_BLEED_RIGHT = 24f;
        private const float LIST_PADDING_BOTTOM = 0f;
        private const int MAX_STAGGERED_CELLS = 16;

        private readonly ILibraryBrowseHost _host;
        private readonly int _gridColumns;
        private readonly bool _onCard;
        private readonly Dictionary<RectTransform, LibraryCell> _cells = new Dictionary<RectTransform, LibraryCell>();
        private readonly Dictionary<SongPackageItem, int> _indexByItem = new Dictionary<SongPackageItem, int>();
        private IReadOnlyList<SongPackageItem> _items = Array.Empty<SongPackageItem>();
        private IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> _history;
        private SongPackageItem _selected;
        private LibraryViewMode? _viewMode;
        private float _movingUntil;

        private TextMeshProUGUI _countText;
        private RectTransform _browseControls;
        private LibraryDropdown _groupDropdown;
        private LibraryDropdown _sortDropdown;
        private Button _listModeButton;
        private Button _gridModeButton;
        private Image _listModeIcon;
        private Image _gridModeIcon;
        private LibraryGroupBar _groupBar;
        private RectTransform _listArea;
        private VirtualListView _rowList;
        private VirtualListView _tileList;
        private TextMeshProUGUI _emptyText;

        /// <param name="host">Receives the choices made in the controls and the tapped packages.</param>
        /// <param name="gridColumns">How many jackets a row of the grid holds.</param>
        /// <param name="onCard">
        /// The list sits on a card of the page's surface color rather than on the ground: its rows are
        /// lifted the way the card's fields are, so they stand out from it.
        /// </param>
        internal LibraryBrowser(ILibraryBrowseHost host, int gridColumns = LibraryTheme.Layout.GRID_COLUMNS, bool onCard = false)
        {
            _host = host;
            _gridColumns = Mathf.Max(1, gridColumns);
            _onCard = onCard;
        }

        /// <summary>Folder the stored list thumbnails share with every other jacket cache.</summary>
        internal static string ThumbnailDirectory => Path.Combine(Application.temporaryCachePath, THUMBNAIL_FOLDER);

        /// <summary>Where the cells take their jackets from; set before the first render.</summary>
        internal JacketThumbnails Thumbnails { get; set; }

        /// <summary>
        /// What the list says when it has nothing to offer at all, before any search or group: the library page's
        /// empty library, or a picker's library without a chart it can take.
        /// </summary>
        internal string EmptyText { get; set; } = NO_PACKAGES;

        internal bool HasList => _rowList != null;

        internal VirtualListView RowList => _rowList;
        internal VirtualListView TileList => _tileList;

        internal VirtualListView ActiveList => _viewMode == LibraryViewMode.Grid ? _tileList : _rowList;

        internal LibraryDropdown SortDropdown => _sortDropdown;

        /// <summary>Nothing in the list moves: it has cascaded in and is not flinging.</summary>
        internal bool IsStill => HasList && Time.unscaledTime >= _movingUntil && !ActiveList.IsFlinging;

        /// <summary>The library's search box, as the library page and the pickers place it.</summary>
        internal static TMP_InputField CreateSearchField(Transform parent, float height) =>
            LibraryWidgets.TextField("Search", parent, height, "搜索曲名、作者", LibraryIcon.Search);

        /// <summary>Builds 曲库, its count and the browse controls into a row.</summary>
        /// <param name="bar">The row; everything is centered on it vertically.</param>
        /// <param name="overlay">Rect above everything else that hosts the dropdown lists.</param>
        /// <param name="left">Where 曲库 starts, from the row's left edge.</param>
        /// <param name="right">Where the controls end, as a fraction of the row's width.</param>
        internal void BuildControls(RectTransform bar, RectTransform overlay, float left, float right)
        {
            Vector2 leftCenter = new Vector2(0f, 0.5f);
            TextMeshProUGUI title = LibraryWidgets.Label(
                "Title", bar, "曲库", LibraryTheme.FontSize.PAGE_TITLE, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.Place(
                title.rectTransform, leftCenter, leftCenter, new Vector2(left, 0f), new Vector2(TITLE_WIDTH, CONTROL_HEIGHT));
            _countText = LibraryWidgets.Label(
                "Count", bar, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.Place(
                _countText.rectTransform, leftCenter, leftCenter, new Vector2(left + COUNT_OFFSET, -5f), new Vector2(124f, CONTROL_HEIGHT));
            BuildBrowseControls(bar, overlay, right);
        }

        private void BuildBrowseControls(RectTransform bar, RectTransform overlay, float right)
        {
            const float HEIGHT = CONTROL_HEIGHT;
            const float MODE_WIDTH = 72f;
            const float TOGGLE_WIDTH = MODE_WIDTH * 2f + 12f;
            _browseControls = LibraryUi.CreateRect("Controls", bar);
            _browseControls.anchorMin = new Vector2(0f, 0.5f);
            _browseControls.anchorMax = new Vector2(right, 0.5f);
            _browseControls.offsetMax = new Vector2(0f, HEIGHT * 0.5f);

            var layout = _browseControls.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            _groupDropdown = LibraryDropdown.Create(_browseControls, overlay, "分组", GROUP_DROPDOWN_WIDTH, HEIGHT);
            SetBrowseControlWidth(_groupDropdown.gameObject, 140f, GROUP_DROPDOWN_WIDTH);
            SetBrowseControlWidth(LibraryUi.CreateRect("DropdownGap", _browseControls).gameObject, 10f, 10f);
            _sortDropdown = LibraryDropdown.Create(_browseControls, overlay, "排序", SORT_DROPDOWN_WIDTH, HEIGHT);
            SetBrowseControlWidth(_sortDropdown.gameObject, 152f, SORT_DROPDOWN_WIDTH);
            LayoutElement space = LibraryUi.CreateRect("Space", _browseControls).gameObject.AddComponent<LayoutElement>();
            space.minWidth = 6f;
            space.flexibleWidth = 1f;

            Image toggle = LibraryWidgets.Panel("ViewMode", _browseControls, LibraryTheme.Radius.Pill(HEIGHT), LibraryTheme.Colors.Control);
            toggle.rectTransform.sizeDelta = new Vector2(TOGGLE_WIDTH, HEIGHT);
            SetBrowseControlWidth(toggle.gameObject, TOGGLE_WIDTH, TOGGLE_WIDTH);
            LibraryWidgets.Outline(toggle, HEIGHT * 0.5f);
            _listModeButton = LibraryWidgets.PillButton(
                "List", toggle.transform, string.Empty, () => _host.SetViewMode(LibraryViewMode.List), MODE_WIDTH, HEIGHT - 8f,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, LibraryTheme.FontSize.CAPTION, FontStyles.Bold,
                UiCue.None);
            _listModeIcon = LibraryWidgets.Icon(_listModeButton.transform, LibraryIcon.List, LibraryTheme.Colors.TextOnAccent, 28f);
            LibraryWidgets.Place(
                (RectTransform)_listModeButton.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(4f, 0f), new Vector2(MODE_WIDTH, HEIGHT - 8f));
            _gridModeButton = LibraryWidgets.PillButton(
                "Grid", toggle.transform, string.Empty, () => _host.SetViewMode(LibraryViewMode.Grid), MODE_WIDTH, HEIGHT - 8f,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, LibraryTheme.FontSize.CAPTION, FontStyles.Bold,
                UiCue.None);
            _gridModeIcon = LibraryWidgets.Icon(_gridModeButton.transform, LibraryIcon.Grid, LibraryTheme.Colors.TextSecondary, 28f);
            LibraryWidgets.Place(
                (RectTransform)_gridModeButton.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-4f, 0f), new Vector2(MODE_WIDTH, HEIGHT - 8f));
        }

        private static void SetBrowseControlWidth(GameObject control, float minimum, float preferred)
        {
            LayoutElement size = control.AddComponent<LayoutElement>();
            size.minWidth = minimum;
            size.preferredWidth = preferred;
            size.flexibleWidth = 0f;
        }

        /// <summary>Builds the group chips and the two lists (rows and tiles) into a column.</summary>
        internal void BuildList(RectTransform column)
        {
            _groupBar = LibraryGroupBar.Create(column);
            LibraryWidgets.TopStrip((RectTransform)_groupBar.transform, 0f, 0f, 0f, LibraryGroupBar.HEIGHT);

            _listArea = LibraryUi.CreateRect("ListArea", column);
            LibraryUi.Stretch(_listArea);

            _rowList = CreateList(
                "Rows",
                width => VirtualListLayout.Rows(
                    width, LibraryTheme.Layout.ROW_HEIGHT, LibraryTheme.Layout.ROW_SPACING,
                    LIST_PADDING_TOP, LIST_PADDING_BOTTOM, VIEWPORT_BLEED_LEFT, VIEWPORT_BLEED_RIGHT),
                parent => Register(new LibraryRowCell(parent, OnCellClicked, raised: _onCard)));
            _tileList = CreateList(
                "Tiles",
                width => VirtualListLayout.Grid(
                    width, _gridColumns, LibraryTheme.Layout.GRID_SPACING_X,
                    LibraryTheme.Layout.GRID_SPACING_Y, LibraryTheme.Layout.GRID_TITLE_HEIGHT,
                    LIST_PADDING_TOP, LIST_PADDING_BOTTOM, VIEWPORT_BLEED_LEFT, VIEWPORT_BLEED_RIGHT),
                parent => Register(new LibraryTileCell(parent, OnCellClicked)));
            _tileList.gameObject.SetActive(false);

            _emptyText = LibraryWidgets.Label(
                "Empty", _listArea, string.Empty, LibraryTheme.FontSize.ROW_TITLE, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Center);
            LibraryUi.Stretch(_emptyText.rectTransform);
            _emptyText.gameObject.SetActive(false);
        }

        private VirtualListView CreateList(
            string name, Func<float, VirtualListLayout> layoutForWidth, Func<RectTransform, RectTransform> createCell)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(ScrollRect));
            go.transform.SetParent(_listArea, false);
            LibraryWidgets.Inset((RectTransform)go.transform, -VIEWPORT_BLEED_LEFT, 0f, -VIEWPORT_BLEED_RIGHT, 0f);

            // An invisible graphic lets a drag that starts between cells still scroll the list.
            Image dragSurface = go.AddComponent<Image>();
            dragSurface.color = new Color32(0, 0, 0, 0);

            RectTransform viewport = LibraryUi.CreateRect("Viewport", go.transform);
            viewport.gameObject.AddComponent<RectMask2D>();
            LibraryUi.Stretch(viewport);
            RectTransform content = LibraryUi.CreateRect("Content", viewport);

            ScrollRect scroll = go.GetComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.decelerationRate = 0.135f;
            scroll.scrollSensitivity = 40f;
            return VirtualListView.Attach(scroll, layoutForWidth, createCell, BindCell, ReleaseCell);
        }

        /// <summary>Redraws the count, the controls, the group chips and the list; the list scrolls to the selection.</summary>
        internal void Render(LibraryViewState state)
        {
            bool modeChanged = _viewMode != state.ViewMode;
            _viewMode = state.ViewMode;
            _items = state.Listing.Items;
            _selected = state.Selected;
            _history = state.History;
            _indexByItem.Clear();
            for (int i = 0; i < _items.Count; i++)
            {
                _indexByItem[_items[i]] = i;
            }

            LibraryListing listing = state.Listing;
            _countText.text = listing.TotalCount + " 首";
            RectTransform count = _countText.rectTransform;
            float countWidth = Mathf.Min(count.rect.width, Mathf.Ceil(_countText.GetPreferredValues(_countText.text).x));
            _browseControls.offsetMin = new Vector2(count.anchoredPosition.x + countWidth + 16f, -CONTROL_HEIGHT * 0.5f);

            using (FrameSpans.Measure("library.options")) RenderOptions(state);
            using (FrameSpans.Measure("library.groups")) RenderGroups(listing);

            _rowList.gameObject.SetActive(state.ViewMode == LibraryViewMode.List);
            _tileList.gameObject.SetActive(state.ViewMode == LibraryViewMode.Grid);
            if (modeChanged)
            {
                // The list that just went off screen gives its cells and jackets back.
                (state.ViewMode == LibraryViewMode.Grid ? _rowList : _tileList).SetItemCount(0);
            }

            VirtualListView list = ActiveList;
            list.SetItemCount(_items.Count);
            if (_selected != null && _indexByItem.TryGetValue(_selected, out int selectedIndex))
            {
                list.ScrollTo(selectedIndex);
            }

            _emptyText.gameObject.SetActive(_items.Count == 0);
            _emptyText.text = listing.TotalCount == 0 ? EmptyText : "没有符合条件的谱面";
        }

        /// <summary>Moves the selection inside the list on screen; <paramref name="reveal"/> also scrolls to it.</summary>
        internal void SetSelection(SongPackageItem selected, bool reveal)
        {
            SongPackageItem previous = _selected;
            _selected = selected;
            if (reveal && selected != null && _indexByItem.TryGetValue(selected, out int index))
            {
                ActiveList.ScrollTo(index);
            }

            CellOf(previous)?.SetSelected(false, true);
            CellOf(selected)?.SetSelected(true, true);
        }

        /// <summary>Redraws the labels of the cells on screen whose package <paramref name="matches"/>; covers and motion stay.</summary>
        internal void RefreshLabels(Func<SongPackageItem, bool> matches)
        {
            if (_viewMode == null)
            {
                return;
            }

            VirtualListView list = ActiveList;
            for (int i = 0; i < _items.Count; i++)
            {
                SongPackageItem item = _items[i];
                if (!matches(item))
                {
                    continue;
                }

                RectTransform root = list.CellAt(i);
                if (root != null && _cells.TryGetValue(root, out LibraryCell cell))
                {
                    cell.UpdateLabels(LibraryModel.SummaryOf(item, _history));
                }
            }
        }

        /// <summary>Color of the current choice in the open dropdown lists.</summary>
        internal void SetAccent(Color32 accent)
        {
            _groupDropdown.SetAccent(accent);
            _sortDropdown.SetAccent(accent);
        }

        internal bool IsDropdownOpen =>
            (_groupDropdown != null && _groupDropdown.IsOpen) || (_sortDropdown != null && _sortDropdown.IsOpen);

        /// <summary>Closes an open dropdown list for the back key; true when one was open.</summary>
        internal bool TryCloseDropdown()
        {
            if (!IsDropdownOpen)
            {
                return false;
            }

            CloseDropdowns();
            UiSound.Play(UiCue.Collapse);
            return true;
        }

        internal void CloseDropdowns()
        {
            if (_groupDropdown != null) _groupDropdown.Close();
            if (_sortDropdown != null) _sortDropdown.Close();
        }

        /// <summary>Fades the visible cells in one after another, top to bottom.</summary>
        internal void PlayEnter()
        {
            VirtualListView list = ActiveList;
            _movingUntil = Mathf.Max(_movingUntil,
                Time.unscaledTime + MAX_STAGGERED_CELLS * LibraryTheme.Motion.STAGGER + LibraryTheme.Motion.STANDARD);
            int order = 0;
            for (int index = list.FirstActiveIndex; index < list.EndActiveIndex; index++)
            {
                RectTransform root = list.CellAt(index);
                if (root == null)
                {
                    continue;
                }

                _cells[root].PlayEnter(Mathf.Min(order, MAX_STAGGERED_CELLS) * LibraryTheme.Motion.STAGGER);
                order++;
            }
        }

        /// <summary>Takes every cell off both lists, so they give their jackets back; the next render binds them again.</summary>
        internal void Clear()
        {
            if (!HasList)
            {
                return;
            }

            _rowList.SetItemCount(0);
            _tileList.SetItemCount(0);
        }

        /// <summary>Stops whatever the cells still load or animate, before the page goes.</summary>
        internal void Release()
        {
            foreach (LibraryCell cell in _cells.Values)
            {
                cell.Release();
            }
        }

        private RectTransform Register(LibraryCell cell)
        {
            _cells[cell.Root] = cell;
            return cell.Root;
        }

        private void BindCell(RectTransform root, int index)
        {
            SongPackageItem item = _items[index];
            _cells[root].Bind(item, LibraryModel.SummaryOf(item, _history), ReferenceEquals(item, _selected), Thumbnails);
        }

        private void ReleaseCell(RectTransform root)
        {
            _cells[root].Release();
        }

        private void OnCellClicked(LibraryCell cell)
        {
            if (cell.Item != null)
            {
                _host.Select(cell.Item);
            }
        }

        private LibraryCell CellOf(SongPackageItem item)
        {
            if (item == null || !_indexByItem.TryGetValue(item, out int index))
            {
                return null;
            }

            RectTransform root = ActiveList.CellAt(index);
            return root != null ? _cells[root] : null;
        }

        private void RenderOptions(LibraryViewState state)
        {
            var groupLabels = new string[LibraryModel.GroupKeys.Count];
            int selected = 0;
            for (int i = 0; i < groupLabels.Length; i++)
            {
                groupLabels[i] = LibraryModel.Label(LibraryModel.GroupKeys[i]);
                if (LibraryModel.GroupKeys[i] == state.GroupKey)
                {
                    selected = i;
                }
            }

            _groupDropdown.SetOptions(groupLabels, selected, index => _host.SetGroupMode(LibraryModel.GroupKeys[index]));

            var sortLabels = new string[LibraryModel.SortKeys.Count];
            selected = 0;
            for (int i = 0; i < sortLabels.Length; i++)
            {
                sortLabels[i] = LibraryModel.Label(LibraryModel.SortKeys[i]);
                if (LibraryModel.SortKeys[i] == state.SortKey)
                {
                    selected = i;
                }
            }

            _sortDropdown.SetOptions(sortLabels, selected, index => _host.SetSort(LibraryModel.SortKeys[index]));

            ShowModeButton(_listModeButton, _listModeIcon, state.ViewMode == LibraryViewMode.List);
            ShowModeButton(_gridModeButton, _gridModeIcon, state.ViewMode == LibraryViewMode.Grid);
        }

        private static void ShowModeButton(Button button, Image icon, bool active)
        {
            button.targetGraphic.color = active ? LibraryTheme.Colors.TextPrimary : new Color32(255, 255, 255, 0);
            icon.color = active ? LibraryTheme.Colors.TextOnAccent : LibraryTheme.Colors.TextSecondary;
        }

        private void RenderGroups(LibraryListing listing)
        {
            bool grouped = listing.Groups.Count > 0;
            _groupBar.gameObject.SetActive(grouped);
            float top = 0f;
            if (grouped)
            {
                _groupBar.Set(listing.MatchCount, listing.Groups, listing.SelectedGroup, _host.SelectGroup);
                top += LibraryGroupBar.HEIGHT + CONTROLS_GAP;
            }

            // Without a group bar the list takes the row it would have used.
            _listArea.offsetMax = new Vector2(0f, -top);
        }
    }
}
