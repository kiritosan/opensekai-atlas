using System.Collections.Generic;
using OpenSekai.App.Server;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The first page of the server part: one card per saved server (a Sonolus server opens in
    /// the game's own pages, a website in the WebView), a button to add one, a way to edit or
    /// remove one, and 粘贴谱面链接 (<see cref="LevelLinkPastePanel"/>) to open a shared level straight away.
    /// Cards use the home page's card frame, so the part looks like where it was opened from. They stand in
    /// the order the player puts them in (<see cref="ServerCardGrid"/>), which is the order they are saved in.
    /// </summary>
    internal sealed class ServerListPage : ServerPage
    {
        private static string KindsHint => L.T("Sonolus 服务器支持试听、临时游玩和下载。网页服务器提供曲包下载。");

        private ServerCardGrid _grid;
        private TextMeshProUGUI _count;
        private TextMeshProUGUI _hint;
        private RectTransform _empty;
        private ServerAddPanel _addPanel;
        private ServerActionsPanel _actions;
        private LevelLinkPastePanel _pasteLink;
        private Coroutine _rebuild;
        private int _generation;

        internal ServerListPage(ServerScreen screen) : base(screen, "ServerList") { }

        internal IEnumerable<object> Build()
        {
            var screen = Screen;
            RectTransform bar = ServerWidgets.TopBar(Root, L.T("服务器"), screen.Back, screen.OpenSettings, out _, out _count, out float rightInset);
            float height = LibraryTheme.Layout.CONTROL_HEIGHT;

            const float ADD_WIDTH = 220f;
            Button add = ServerWidgets.LabelledButton(bar, "Add", L.T("添加服务器"), LibraryIcon.Add, OpenAdd, ADD_WIDTH, height,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None);
            LibraryWidgets.Place((RectTransform)add.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-rightInset, 0f), new Vector2(ADD_WIDTH, height));
            // 粘贴谱面链接 grows with its label (Coller un lien de partition) between these widths.
            const float PASTE_MIN_WIDTH = 240f;
            const float PASTE_MAX_WIDTH = 380f;
            Button paste = ServerWidgets.LabelledButton(bar, "PasteLink", L.T("粘贴谱面链接"), LibraryIcon.Download, OpenPasteLink, PASTE_MAX_WIDTH, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.Open);
            float pasteWidth = ServerWidgets.FitLabelledButton(paste, LibraryIcon.Download, PASTE_MIN_WIDTH, PASTE_MAX_WIDTH);
            LibraryWidgets.Outline((Image)paste.targetGraphic, height * 0.5f);
            LibraryWidgets.Place((RectTransform)paste.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-(rightInset + ADD_WIDTH + LibraryTheme.Spacing.M), 0f), new Vector2(pasteWidth, height));

            float margin = LibraryTheme.Spacing.PAGE_MARGIN;
            RectTransform body = LibraryUi.CreateRect("Body", Root);
            LibraryWidgets.Inset(body, margin - 24f, 0f, margin - 24f, LibraryTheme.Layout.TOP_BAR_HEIGHT + 8f);
            ServerWidgets.VerticalList(body, out ScrollRect scroll, 0f, stack: false);
            _grid = ServerCardGrid.Attach(scroll);
            _grid.Dropped += OnDropped;

            _hint = LibraryWidgets.Label("Hint", Root, KindsHint,
                LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted, FontStyles.Normal, TextAlignmentOptions.Center);
            LibraryWidgets.BottomStrip(_hint.rectTransform, margin, margin, 18f, 28f);

            yield return null;
            _empty = BuildEmptyState(body);
            yield return null;
            _addPanel = new ServerAddPanel(screen, OnAdded);
            yield return null;
            _actions = new ServerActionsPanel(screen, _addPanel.OpenEdit);
            _pasteLink = new LevelLinkPastePanel(screen);
            yield return null;
            screen.Registry.Changed += OnRegistryChanged;
            // A card a step: the whole list in one step took ~9 ms plus ~10 ms of first layout on a Dimensity 8100.
            foreach (object step in RebuildSteps()) yield return step;
        }

        internal override void PlayEnter() => _grid.PlayEnter();

        // Covered or leaving with a card still under the finger: nothing would hear the finger lift.
        internal override void OnHidden() => _grid.Cancel();

        internal override bool TryHandleBack()
        {
            if (_grid.IsLifting)
            {
                _grid.Cancel();
                UiSound.Play(UiCue.Cancel);
                return true;
            }

            if (_addPanel.IsOpen)
            {
                _addPanel.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }

            if (_actions.IsOpen)
            {
                _actions.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }

            if (_pasteLink.IsOpen)
            {
                _pasteLink.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }

            return false;
        }

        protected override void OnDispose()
        {
            StopRebuild();
            if (_grid != null) _grid.StopMotions();
            Screen.Registry.Changed -= OnRegistryChanged;
            _addPanel?.Dispose();
            _actions?.Dispose();
            _pasteLink?.Dispose();
        }

        private void OpenAdd() => _addPanel.Open();

        /// <summary>Opens the 粘贴谱面链接 card, on the clipboard's level link if it holds one.</summary>
        internal void OpenPasteLink() => _pasteLink.Open();

        /// <summary>The 粘贴谱面链接 card, for tests and screenshots.</summary>
        internal LevelLinkPastePanel PasteLink => _pasteLink;

        /// <summary>Opens the 添加服务器 card, for screenshots.</summary>
        internal void OpenAddPanel() => OpenAdd();

        internal void CloseAddPanel() => _addPanel.Close();

        private void OnAdded(ServerEntry entry)
        {
            Screen.ShowToast(L.T("已添加 {0}", entry.Name));
        }

        /// <summary>
        /// What the page shows before the first server is added: the globe, a line on what a
        /// server is for, and the add button again where the eye already is.
        /// </summary>
        private RectTransform BuildEmptyState(RectTransform body)
        {
            RectTransform empty = LibraryUi.CreateRect("Empty", body);
            LibraryUi.Stretch(empty);
            Vector2 center = new Vector2(0.5f, 0.5f);
            Image globe = LibraryWidgets.Icon(empty, LibraryIcon.Globe, HomeTheme.Colors.WithAlpha(HomeTheme.Colors.Periwinkle, 150), 120f);
            LibraryWidgets.Place(globe.rectTransform, center, center, new Vector2(0f, 150f), new Vector2(120f, 120f));
            TextMeshProUGUI title = LibraryWidgets.Label("Title", empty, L.T("还没有服务器"), 38f, LibraryTheme.Colors.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Center);
            LibraryWidgets.Place(title.rectTransform, center, center, new Vector2(0f, 46f), new Vector2(1200f, 56f));
            TextMeshProUGUI hint = LibraryWidgets.Label("Hint", empty,
                L.T("添加 Sonolus 服务器可在游戏内浏览谱面，也可添加提供曲包下载的网页服务器。"),
                LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted, FontStyles.Normal, TextAlignmentOptions.Center);
            LibraryWidgets.Place(hint.rectTransform, center, center, new Vector2(0f, -8f), new Vector2(1300f, 34f));
            const float WIDTH = 260f;
            float height = LibraryTheme.Layout.PRIMARY_BUTTON_HEIGHT;
            Button add = ServerWidgets.LabelledButton(empty, "Add", L.T("添加服务器"), LibraryIcon.Add, OpenAdd, WIDTH, height,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None, 24f);
            LibraryWidgets.Place((RectTransform)add.transform, center, center, new Vector2(0f, -100f), new Vector2(WIDTH, height));
            empty.gameObject.SetActive(false);
            return empty;
        }

        /// <summary>The player let a card go in another place: keeps the order, or shows the old one again if it cannot be saved.</summary>
        private void OnDropped(IReadOnlyList<ServerEntry> order)
        {
            if (Screen.Registry.TryReorder(order, out string error)) return;
            UiSound.Play(UiCue.Error);
            Screen.ShowToast(error);
            OnRegistryChanged();
        }

        private void OnRegistryChanged()
        {
            _grid.Cancel();
            // Only the order changed: the cards move, with nothing to build again.
            if (!_grid.TryArrange(Screen.Registry.Servers)) Rebuild();
        }

        /// <summary>
        /// Lays the cards out again after the list changed, a card a frame when the screen can run it (P3-18).
        /// A change while a build is under way starts it over instead of building a second set beside it.
        /// </summary>
        private void Rebuild()
        {
            StopRebuild();
            if (Screen != null && Screen.isActiveAndEnabled)
            {
                _rebuild = Screen.StartCoroutine(RebuildSteps().GetEnumerator());
                return;
            }

            foreach (object _ in RebuildSteps()) { }
        }

        private void StopRebuild()
        {
            if (_rebuild != null && Screen != null)
            {
                Screen.StopCoroutine(_rebuild);
            }

            _rebuild = null;
        }

        /// <summary>Lays the cards out again, one card a step; stops when a newer build has started.</summary>
        private IEnumerable<object> RebuildSteps()
        {
            int generation = ++_generation;
            var servers = new List<ServerEntry>(Screen.Registry.Servers);
            _count.text = servers.Count > 0 ? L.N("{0} 个服务器", "{0} 个服务器", servers.Count) : string.Empty;
            _hint.text = servers.Count > 1 ? L.T("Sonolus 服务器支持试听、临时游玩和下载。网页服务器提供曲包下载。长按卡片可拖动排序。") : KindsHint;
            _empty.gameObject.SetActive(servers.Count == 0);
            _grid.Clear();
            for (int i = 0; i < servers.Count; i++)
            {
                _grid.Add(servers[i], Screen.OpenServer, _actions.Open);
                if (i < servers.Count - 1)
                {
                    yield return null;
                    if (generation != _generation || IsDisposed) yield break;
                }
            }

            _grid.Finish();
        }
    }

    /// <summary>The card a server's ⋯ button opens: open it, move it to the front of the list, edit it in the 添加服务器 card, or remove it.</summary>
    internal sealed class ServerActionsPanel : System.IDisposable
    {
        private const float WIDTH = 760f;
        private const float ROW_GAP = 16f;

        private readonly ServerScreen _screen;
        private readonly LibraryModal _modal;
        private readonly Button _remove;
        private readonly Button _edit;
        private readonly Button _toFront;
        private readonly TextMeshProUGUI _removeLabel;
        private ServerEntry _entry;
        private bool _confirming;

        internal ServerActionsPanel(ServerScreen screen, System.Action<ServerEntry> edit)
        {
            _screen = screen;
            RectTransform root = LibraryUi.CreateRect("ServerActions", screen.ModalLayer);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(WIDTH, HeightFor(3)), string.Empty, Close, withSubtitle: true);
            // The name can be a server's own title (P3-23).
            _modal.Title.richText = false;
            _modal.Subtitle.richText = false;
            float button = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;

            Button open = ServerWidgets.LabelledButton(_modal.Body, "Open", L.T("打开"), LibraryIcon.Forward, () =>
            {
                ServerEntry entry = _entry;
                Close();
                _screen.OpenServer(entry);
            }, 300f, button, LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None);
            LibraryWidgets.TopStrip((RectTransform)open.transform, 0f, 0f, 30f, button);

            _toFront = ServerWidgets.LabelledButton(_modal.Body, "ToFront", L.T("移到最前"), LibraryIcon.ToFront, OnToFront, 300f, button,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None);

            _edit = ServerWidgets.LabelledButton(_modal.Body, "Edit", L.T("编辑"), LibraryIcon.Edit, () =>
            {
                ServerEntry entry = _entry;
                Close();
                edit(entry);
            }, 300f, button, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.Open);

            _remove = ServerWidgets.LabelledButton(_modal.Body, "Remove", L.T("从列表中移除"), LibraryIcon.Trash, OnRemove, 300f, button,
                LibraryTheme.Colors.DangerSurface, LibraryTheme.Colors.Danger, UiCue.None);
            _removeLabel = _remove.GetComponentInChildren<TextMeshProUGUI>();
            root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        // Rows start 30 below the header and stop one padding above the card's bottom edge.
        private static float HeightFor(int rows)
        {
            float button = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            return LibraryTheme.Layout.MODAL_HEADER_HEIGHT + 30f + rows * button + (rows - 1) * ROW_GAP + LibraryTheme.Layout.MODAL_PADDING;
        }

        internal void Open(ServerEntry entry)
        {
            _entry = entry;
            _confirming = false;
            _modal.Title.text = entry.Name;
            _modal.Subtitle.text = (entry.Kind == ServerKind.Sonolus ? L.T("Sonolus 服务器") : L.T("网页服务器")) + "  ·  " + entry.DisplayAddress;
            float button = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            // 打开, 移到最前 (but for the first server), 编辑 and 从列表中移除, one row each.
            bool movable = _screen.Registry.Servers.Count > 0 && _screen.Registry.Servers[0] != entry;
            int rows = 1;
            _toFront.gameObject.SetActive(movable);
            if (movable) PlaceRow(_toFront);
            PlaceRow(_edit);
            PlaceRow(_remove);
            _modal.Resize(new Vector2(WIDTH, HeightFor(rows)));

            void PlaceRow(Button row) =>
                LibraryWidgets.TopStrip((RectTransform)row.transform, 0f, 0f, 30f + (button + ROW_GAP) * rows++, button);

            ServerWidgets.SetLabelledButton(_remove, L.T("从列表中移除"), LibraryIcon.Trash,
                LibraryTheme.Colors.DangerSurface, LibraryTheme.Colors.Danger);
            _modal.Open();
        }

        internal void Close() => _modal.Close();

        public void Dispose() => _modal.Dispose();

        private void OnToFront()
        {
            ServerEntry entry = _entry;
            if (!_screen.Registry.TryMoveToFront(entry, out string error))
            {
                UiSound.Play(UiCue.Error);
                _screen.ShowToast(error);
                return;
            }

            Close();
            UiSound.Play(UiCue.Select);
            _screen.ShowToast(L.T("已将 {0} 移到最前", entry.Name));
        }

        private void OnRemove()
        {
            if (!_confirming)
            {
                _confirming = true;
                UiSound.Play(UiCue.Warning);
                ServerWidgets.SetLabelledButton(_remove, L.T("再点一次确认"), LibraryIcon.Trash, LibraryTheme.Colors.Danger, LibraryTheme.Colors.TextOnAccent);
                return;
            }

            ServerEntry entry = _entry;
            if (!_screen.Registry.TryRemove(entry, out string error))
            {
                UiSound.Play(UiCue.Error);
                _screen.ShowToast(error);
                return;
            }

            Close();
            UiSound.Play(UiCue.Delete);
            _screen.ShowToast(L.T("已移除 {0}", entry.Name));
        }
    }
}
