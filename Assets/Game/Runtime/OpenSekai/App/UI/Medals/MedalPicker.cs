using Cysharp.Threading.Tasks;
using OpenSekai.Shared.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using OpenSekai.App.Library;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 选择奖牌: which of the two slots to fill, then every medal the player owns, two to a row, with
    /// the one worn there ringed and 不佩戴 first. A tap wears the medal (or empties the slot) and
    /// the card stays open to show it; a medal worn in the other slot trades places. A long press shows
    /// the medal's reward card (成就奖励 or 段位奖励) over it. Only the rows in view, and one
    /// more past each edge, have tiles: row r always takes the pool's (r mod pool rows)th pair, so a
    /// tile that stays on screen keeps its plate as drawn and only a row that scrolls in is drawn.
    /// </summary>
    internal sealed class MedalPicker : IDisposable
    {
        private const float CARD_WIDTH = 1220f;
        private const float CARD_HEIGHT = 820f;
        private const float TABS_HEIGHT = 56f;
        private const float TILE_HEIGHT = 128f;
        private const float GAP = 16f;
        private const float ROW_PITCH = TILE_HEIGHT + GAP;
        private const int COLUMNS = 2;
        private const float SIDE_WIDTH = 112f;
        private const float STATE_HEIGHT = 30f;

        /// <summary>Rows kept drawn past each edge of the viewport, so a fling never shows a gap.</summary>
        private const int BUFFER_ROWS = 1;

        /// <summary>The rows' geometry; a tile takes its width from its anchors, so no cell width is needed.</summary>
        private static readonly VirtualListLayout _grid = new VirtualListLayout(COLUMNS, 0f, TILE_HEIGHT, GAP, GAP, 0f, GAP);

        private readonly RectTransform _root;
        private readonly LibraryModal _modal;
        private readonly HomePageTabs _tabs;
        private readonly ScrollRect _scroll;
        private readonly RectTransform _content;

        /// <summary>The pool, a pair of tiles per row: row r of the list stands on pair r mod <see cref="_poolRows"/>.</summary>
        private readonly List<Tile> _tiles = new List<Tile>();
        private readonly Func<int, string, IReadOnlyList<Medal>> _onChoose;
        private readonly Action<Medal> _onInspect;
        private IReadOnlyList<Medal> _medals = Array.Empty<Medal>();
        private IReadOnlyList<Medal> _worn = Array.Empty<Medal>();
        private int _slot;
        private int _poolRows;
        private int _firstRow;
        private int _rowCount;

        /// <param name="onChoose">
        /// Wears the medal with this key in this slot (null empties it) and returns the medal in each slot
        /// after it, or null when the choice was refused.
        /// </param>
        /// <param name="onInspect">Shows what a long-pressed medal is: its achievement's or its 段位's reward.</param>
        internal MedalPicker(RectTransform layer, Func<int, string, IReadOnlyList<Medal>> onChoose, Action<int> refresh,
            Action<Medal> onInspect = null)
        {
            _onChoose = onChoose;
            _onInspect = onInspect;
            _root = LibraryUi.CreateRect("MedalPicker", layer);
            LibraryUi.Stretch(_root);
            _modal = new LibraryModal(_root, new Vector2(CARD_WIDTH, CARD_HEIGHT), L.T("选择奖牌"), Close, withSubtitle: true, stayAwake: true);
            _modal.AddRefreshButton(() => refresh(_slot));
            _modal.Subtitle.text = L.T("部分成就授予成就奖牌，首次通过段位取得段位牌。可佩戴两块奖牌，在个人信息和首页展示。");
            _tabs = new HomePageTabs(_modal.Body, Enumerable.Range(0, Medal.SLOTS).Select(MedalCopy.Slot).ToArray(), index => ShowSlot(index, true), 170f, TABS_HEIGHT, 21f);
            LibraryWidgets.Place(_tabs.Root, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, _tabs.Root.sizeDelta);
            RectTransform area = LibraryUi.CreateRect("Area", _modal.Body);
            LibraryWidgets.Inset(area, 0f, 0f, 0f, TABS_HEIGHT + 20f);
            _content = PackWidgets.Scroll(area, out _scroll);
            // Only a scroll of the open card: the scroll view also reports the content a warm-up or a stepped
            // opening resized, which would draw every plate at once.
            _scroll.onValueChanged.AddListener(_ =>
            {
                if (IsOpen && !_stepping) BindRows(false);
            });
        }

        // Prepare the first visible row before a tap. Larger inventories grow the pool on demand.
        internal void PrepareTile() => _tiles.Add(new Tile(_content, _tiles.Count, this));

        /// <summary>
        /// One more tile, up to the pool a screenful needs, for the steps that build the page ahead.
        /// False once the pool is that large. Opening made the rest at once (~37 ms on a Dimensity 8100).
        /// </summary>
        internal bool PrepareNextTile()
        {
            int poolRows = Mathf.CeilToInt((Mathf.Max(0f, _scroll.viewport.rect.height) + TILE_HEIGHT) / ROW_PITCH) + 2 * BUFFER_ROWS;
            if (_tiles.Count >= poolRows * COLUMNS) return false;
            PrepareTile();
            return true;
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <param name="worn">The medal in each slot, null where none is worn.</param>
        internal void Open(IReadOnlyList<Medal> medals, IReadOnlyList<Medal> worn, int slot)
        {
            _medals = medals;
            _worn = worn;
            // The whole list's height, so the scrollbar and a fling behave as if every row were built.
            _content.sizeDelta = new Vector2(0f, _grid.ContentHeight(medals.Count + 1));
            _scroll.StopMovement();
            _content.anchoredPosition = Vector2.zero;
            // Open first: the card fits a short screen as it shows, and the rows follow the viewport it leaves.
            _modal.Open();
            // In play the plates are drawn from the next frame on, a few a frame, while the card fades in:
            // switching its canvas on and drawing a screenful in one frame took ~30 ms on a Dimensity 8100.
            if (Application.isPlaying) ShowSlotInSteps(slot, ++_opening).Forget();
            else ShowSlot(slot, false);
        }

        /// <summary>
        /// Shows a list read again (刷新) in the open card, where it is scrolled to, without opening it
        /// anew; opens it when it is closed.
        /// </summary>
        internal void Refresh(IReadOnlyList<Medal> medals, IReadOnlyList<Medal> worn, int slot)
        {
            if (!IsOpen)
            {
                Open(medals, worn, slot);
                return;
            }

            _medals = medals;
            _worn = worn;
            _content.sizeDelta = new Vector2(0f, _grid.ContentHeight(medals.Count + 1));
            float room = Mathf.Max(0f, _content.sizeDelta.y - _scroll.viewport.rect.height);
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, Mathf.Min(_content.anchoredPosition.y, room));
            // A stepped opening still under way carries on with the new list.
            if (_stepping) return;
            _slot = slot;
            _tabs.Apply(slot);
            if (!Application.isPlaying)
            {
                BindRows(true);
                return;
            }

            // A list read again can move every medal to another tile: its plates are drawn a few a frame, as
            // when the card opens, rather than a screenful in the frame of the tap (R-F-g5).
            bool done;
            using (FrameSpans.Measure("medal.refresh")) done = BindRows(true, PLATES_PER_FRAME);
            if (!done) ShowSlotInSteps(slot, ++_opening).Forget();
        }

        private const int PLATES_PER_FRAME = 4;

        private int _opening;

        private async UniTaskVoid ShowSlotInSteps(int slot, int opening)
        {
            _slot = slot;
            _tabs.Apply(slot);
            _stepping = true;
            try
            {
                bool done;
                do
                {
                    await UniTask.NextFrame();
                    // Disposed (its page went away) or opened again since: this opening is over.
                    if (_disposed || opening != _opening || !IsOpen) return;
                    using (FrameSpans.Measure("medal.slot")) done = BindRows(true, PLATES_PER_FRAME);
                }
                while (!done);
            }
            finally
            {
                if (opening == _opening) _stepping = false;
            }
        }

        private bool _stepping;

        internal void Close() => _modal.Close();

        /// <summary>
        /// While the card is closed, draws the plates its first screenful shows, one a frame, so opening it only
        /// switches its canvas on. A plate can take several milliseconds to draw (emblem, special art, frame).
        /// </summary>
        internal System.Collections.IEnumerator Warm(IReadOnlyList<Medal> medals, IReadOnlyList<Medal> worn)
        {
            if (IsOpen || medals == null || worn == null) yield break;
            _medals = medals;
            _worn = worn;
            _content.sizeDelta = new Vector2(0f, _grid.ContentHeight(medals.Count + 1));
            _content.anchoredPosition = Vector2.zero;
            while (true)
            {
                yield return null;
                if (_disposed || IsOpen) yield break;
                bool done;
                using (FrameSpans.Measure("medal.warm")) done = BindRows(true, 1);
                if (done) yield break;
            }
        }

        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _opening++;
            foreach (Tile tile in _tiles) tile.Dispose();
            _modal.Dispose();
        }

        private void ShowSlot(int slot, bool sound)
        {
            if (sound && slot != _slot) UiSound.Play(UiCue.Select);
            _slot = slot;
            _tabs.Apply(slot);
            BindRows(true);
        }

        /// <summary>
        /// Gives the rows in view, and <see cref="BUFFER_ROWS"/> past each edge, their tiles and hides
        /// the rest of the pool. A scroll that keeps the same rows in view changes nothing.
        /// </summary>
        /// <param name="rebind">The list or the slot changed, so every tile on show is bound again.</param>
        /// <param name="plates">How many tiles may draw a plate they do not show yet; the rest stay hidden for now.</param>
        /// <returns>False while tiles wait for their plates.</returns>
        private bool BindRows(bool rebind, int plates = int.MaxValue)
        {
            int count = _medals.Count + 1;
            float view = _scroll.viewport.rect.height;
            _grid.VisibleRange(_content.anchoredPosition.y, view, count, BUFFER_ROWS, out int start, out int end);
            // As many rows as can meet the viewport at once, and the buffer past each edge.
            int poolRows = Mathf.CeilToInt((Mathf.Max(0f, view) + TILE_HEIGHT) / ROW_PITCH) + 2 * BUFFER_ROWS;
            int first = start / COLUMNS;
            int rows = end > start ? Mathf.Min((end - 1) / COLUMNS - first + 1, poolRows) : 0;
            if (!rebind && first == _firstRow && rows == _rowCount && poolRows == _poolRows) return true;
            _firstRow = first;
            _rowCount = rows;
            _poolRows = poolRows;

            bool empty = _worn[_slot] == null;
            bool complete = true;
            int pool = poolRows * COLUMNS;
            for (int place = 0; place < Mathf.Max(pool, _tiles.Count); place++)
            {
                // The row in [first, first + poolRows) whose number mod poolRows is this place's.
                int row = place < pool ? first + ((place / COLUMNS - first) % poolRows + poolRows) % poolRows : -1;
                int index = row * COLUMNS + place % COLUMNS;
                if (row < 0 || row >= first + rows || index >= count)
                {
                    if (place < _tiles.Count) _tiles[place].Hide();
                    continue;
                }

                using (FrameSpans.Measure("medal.newTile")) while (_tiles.Count <= place) PrepareTile();
                Medal medal = index == 0 ? null : _medals[index - 1];
                if (_tiles[place].Draws(medal))
                {
                    if (plates <= 0)
                    {
                        _tiles[place].Hide();
                        complete = false;
                        continue;
                    }

                    plates--;
                }

                using (FrameSpans.Measure("medal.showTile")) _tiles[place].Show(row, medal, SlotOf(medal), _slot, empty);
            }

            return complete;
        }

        private int SlotOf(Medal medal)
        {
            for (int i = 0; medal != null && i < _worn.Count; i++)
            {
                if (_worn[i] != null && string.Equals(_worn[i].Key, medal.Key, StringComparison.Ordinal)) return i;
            }

            return -1;
        }

        /// <summary>Wears the tapped medal and redraws the rings and marks in place, the scroll where it was.</summary>
        private void Choose(string key)
        {
            IReadOnlyList<Medal> worn = _onChoose(_slot, key);
            if (worn == null || !IsOpen) return;
            _worn = worn;
            BindRows(true);
        }

        private void Inspect(Medal medal)
        {
            if (medal != null && IsOpen) _onInspect?.Invoke(medal);
        }

        private sealed class Tile : IDisposable
        {
            private readonly Image _background;
            private readonly Image _ring;
            private readonly MedalPlate _plate;
            private readonly TextMeshProUGUI _kind;
            private readonly TextMeshProUGUI _state;
            private readonly LibraryLongPress _hold;
            private readonly int _column;
            private bool _drawn;
            private string _key;
            private Medal _medal;
            private Color32 _tint;
            private int _row = -1;
            private string _drawnKind;

            /// <param name="place">Its place in the pool, which fixes its column.</param>
            internal Tile(RectTransform content, int place, MedalPicker owner)
            {
                _column = place % COLUMNS;
                Root = LibraryUi.CreateRect("Medal" + place, content);
                Root.pivot = new Vector2(0.5f, 1f);
                Root.anchorMin = new Vector2(_column / (float)COLUMNS, 1f);
                Root.anchorMax = new Vector2((_column + 1) / (float)COLUMNS, 1f);
                _background = LibraryWidgets.Panel("Background", Root, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
                LibraryUi.Stretch(_background.rectTransform);
                _ring = LibraryWidgets.Shape("Ring", Root, LibraryShapes.Ring(LibraryTheme.Radius.ROW, 2.5f), Color.clear);
                LibraryUi.Stretch(_ring.rectTransform);
                Button button = PackWidgets.RowButton(Root, () => owner.Choose(_key), UiCue.Select, Root);
                // On the button's own object, which takes the pointer; 不佩戴 has nothing to show.
                _hold = LibraryLongPress.Attach(button.gameObject);
                _hold.LongPressed += () => owner.Inspect(_medal);
                Vector2 left = new Vector2(0f, 0.5f);
                Vector2 right = new Vector2(1f, 0.5f);
                _plate = new MedalPlate(Root, "Plate", new Vector2(400f, 80f), shadow: false);
                LibraryWidgets.Place(_plate.Root, left, left, new Vector2(24f, 0f), _plate.Root.sizeDelta);
                // Two lines at most: Achievement Medal and Médaille de succès do not fit on one beside the plate.
                _kind = LibraryWidgets.Label("Kind", Root, string.Empty, 17f, LibraryTheme.Colors.TextMuted,
                    alignment: TextAlignmentOptions.BottomRight);
                _kind.textWrappingMode = TextWrappingModes.Normal;
                _kind.maxVisibleLines = 2;
                // The CJK font's line gap leaves two short lines looking like two labels; pull them together.
                _kind.lineSpacing = -40f;
                _state = LibraryWidgets.Label("State", Root, string.Empty, 18f, LibraryTheme.Colors.TextMuted, FontStyles.Bold,
                    TextAlignmentOptions.Right);
                LayOutSide(string.Empty);
                // Shown once a row is given to it.
                Root.gameObject.SetActive(false);
            }

            internal RectTransform Root { get; }

            /// <param name="row">The row of the list it stands in.</param>
            /// <param name="medal">Null for 不佩戴.</param>
            /// <param name="wornIn">The slot it is worn in, -1 for none.</param>
            /// <param name="empty">The slot being filled holds nothing.</param>
            internal void Show(int row, Medal medal, int wornIn, int slot, bool empty)
            {
                Root.gameObject.SetActive(true);
                if (row != _row)
                {
                    _row = row;
                    float top = row * ROW_PITCH;
                    Root.offsetMin = new Vector2(_column == 0 ? 0f : GAP * 0.5f, -(top + TILE_HEIGHT));
                    Root.offsetMax = new Vector2(_column == COLUMNS - 1 ? 0f : -GAP * 0.5f, -top);
                }

                Bind(medal);
                _medal = medal;
                _hold.enabled = medal != null;
                bool here = medal == null ? empty : wornIn == slot;
                _ring.color = here ? (Color)DanStyles.Light(_tint) : Color.clear;
                _background.color = here ? HomeTheme.Colors.WithAlpha(_tint, 30) : LibraryTheme.Colors.Control;
                _state.text = medal == null || wornIn < 0 ? string.Empty : here ? L.T("佩戴中") : MedalCopy.Slot(wornIn);
                _state.color = here ? DanStyles.Light(_tint) : LibraryTheme.Colors.TextMuted;
            }

            internal void Hide() => Root.gameObject.SetActive(false);

            /// <summary>True when showing <paramref name="medal"/> would draw its plate first.</summary>
            internal bool Draws(Medal medal) => !_drawn || !string.Equals(medal?.Key, _key, StringComparison.Ordinal);

            public void Dispose() => _plate.Dispose();

            /// <summary>Draws the plate for <paramref name="medal"/> unless it already shows it: a medal's key names its look.</summary>
            private void Bind(Medal medal)
            {
                string key = medal?.Key;
                if (_drawn && string.Equals(key, _key, StringComparison.Ordinal)) return;
                _drawn = true;
                _key = key;
                if (medal == null)
                {
                    _tint = LibraryTheme.Colors.TextMuted;
                    _plate.SetEmpty(L.T("不佩戴"));
                    LayOutSide(string.Empty);
                    return;
                }

                MedalLook look = MedalLook.Of(medal);
                _tint = look.Color;
                // Unlocked before the look, so a plate that showed 不佩戴 is drawn once, as this medal.
                _plate.SetLocked(false);
                _plate.SetLook(look);
                LayOutSide(MedalCopy.Describe(medal));
            }

            /// <summary>
            /// Sets the kind and centers it with the state line under it: a kind that wraps to two lines pushes the pair
            /// down rather than running into the state.
            /// </summary>
            private void LayOutSide(string kind)
            {
                if (_drawnKind == kind) return;
                _drawnKind = kind;
                _kind.text = kind;
                // Measured, not a multiple of one line: the font's line gap makes a second line taller than the first.
                float line = _kind.GetPreferredValues("M", SIDE_WIDTH, 0f).y;
                float most = _kind.GetPreferredValues("M\nM", SIDE_WIDTH, 0f).y;
                float height = kind.Length == 0 ? line : Mathf.Clamp(_kind.GetPreferredValues(kind, SIDE_WIDTH, 0f).y, line, most);
                float bottom = -(STATE_HEIGHT + height) * 0.5f;
                Vector2 right = new Vector2(1f, 0.5f);
                LibraryWidgets.Place(_state.rectTransform, right, right, new Vector2(-20f, bottom + STATE_HEIGHT * 0.5f),
                    new Vector2(SIDE_WIDTH, STATE_HEIGHT));
                LibraryWidgets.Place(_kind.rectTransform, right, right, new Vector2(-20f, bottom + STATE_HEIGHT + height * 0.5f),
                    new Vector2(SIDE_WIDTH, height));
            }
        }
    }
}
