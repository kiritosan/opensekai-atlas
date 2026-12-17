using System;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 粘贴谱面链接, from the server list's top bar: a Sonolus level link (a share link, a <c>sonolus://</c> link, or
    /// one among other words) in a field, what it points at below it (the server and the level's name), and
    /// 打开谱面, which opens that level's page as a link found on the clipboard does. Opening reads the clipboard
    /// into the field when it holds a link, which then is not offered again on coming back to the game.
    /// </summary>
    internal sealed class LevelLinkPastePanel : IDisposable
    {
        private const float WIDTH = 980f;
        private const float FIELD_HEIGHT = 72f;
        // 从剪贴板粘贴 grows with its label (Coller depuis le presse-papiers) between these widths; the field gives up the room.
        private const float PASTE_MIN_WIDTH = 220f;
        private const float PASTE_MAX_WIDTH = 400f;
        private const float FIELD_TOP = 46f;
        private const float FOUND_TOP = FIELD_TOP + FIELD_HEIGHT + 22f;
        private const float FOUND_HEIGHT = 40f;
        private const float NOTE_HEIGHT = 64f;
        private const float OPEN_WIDTH = 240f;
        private const float CANCEL_WIDTH = 200f;

        private readonly ServerScreen _screen;
        private readonly RectTransform _root;
        private readonly LibraryModal _modal;
        private readonly TMP_InputField _link;
        private readonly TextMeshProUGUI _found;
        private readonly TextMeshProUGUI _note;
        private readonly Button _open;
        private SonolusServerAddress _address;
        private string _levelName;

        internal LevelLinkPastePanel(ServerScreen screen)
        {
            _screen = screen;
            _root = LibraryUi.CreateRect("PasteLevelLink", screen.ModalLayer);
            LibraryUi.Stretch(_root);
            float button = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            float height = LibraryTheme.Layout.MODAL_HEADER_HEIGHT + FOUND_TOP + FOUND_HEIGHT + NOTE_HEIGHT + LibraryTheme.Spacing.L + button
                + LibraryTheme.Layout.MODAL_PADDING;
            _modal = new LibraryModal(_root, new Vector2(WIDTH, height), L.T("粘贴谱面链接"), Close, withSubtitle: true);
            _modal.Subtitle.text = L.T("打开好友分享的 Sonolus 谱面");
            RectTransform body = _modal.Body;

            TextMeshProUGUI caption = LibraryWidgets.Label("Caption", body, L.T("谱面链接"), LibraryTheme.FontSize.CAPTION,
                LibraryTheme.Colors.TextMuted, FontStyles.Bold);
            LibraryWidgets.TopStrip(caption.rectTransform, 8f, 0f, 8f, 30f);
            _link = LibraryWidgets.TextField("Link", body, FIELD_HEIGHT, L.T("把谱面链接粘贴到这里"), LibraryIcon.Globe);
            _link.characterLimit = 2048;
            _link.contentType = TMP_InputField.ContentType.Standard;
            _link.onValueChanged.AddListener(_ => Evaluate());
            Button paste = ServerWidgets.LabelledButton(body, "Paste", L.T("从剪贴板粘贴"), LibraryIcon.Download, PasteClipboard, PASTE_MAX_WIDTH,
                FIELD_HEIGHT, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None);
            float pasteWidth = ServerWidgets.FitLabelledButton(paste, LibraryIcon.Download, PASTE_MIN_WIDTH, PASTE_MAX_WIDTH);
            LibraryWidgets.Outline((Image)paste.targetGraphic, FIELD_HEIGHT * 0.5f);
            LibraryWidgets.Place((RectTransform)paste.transform, Vector2.one, Vector2.one, new Vector2(0f, -FIELD_TOP), new Vector2(pasteWidth, FIELD_HEIGHT));
            LibraryWidgets.TopStrip((RectTransform)_link.transform, 0f, pasteWidth + LibraryTheme.Spacing.M, FIELD_TOP, FIELD_HEIGHT);

            // The host and the level's name come from the link: shown as written.
            _found = ServerWidgets.ServerLabel("Found", body, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            _found.textWrappingMode = TextWrappingModes.NoWrap;
            _found.overflowMode = TextOverflowModes.Ellipsis;
            LibraryWidgets.TopStrip(_found.rectTransform, 8f, 0f, FOUND_TOP, FOUND_HEIGHT);
            _note = LibraryWidgets.Label("Note", body, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextSecondary,
                FontStyles.Normal, TextAlignmentOptions.TopLeft);
            _note.richText = false;
            _note.textWrappingMode = TextWrappingModes.Normal;
            LibraryWidgets.TopStrip(_note.rectTransform, 8f, 0f, FOUND_TOP + FOUND_HEIGHT, NOTE_HEIGHT);

            _open = ServerWidgets.LabelledButton(body, "Open", L.T("打开谱面"), LibraryIcon.Play, OpenLevel, OPEN_WIDTH, button,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None);
            LibraryWidgets.Place((RectTransform)_open.transform, Vector2.right, Vector2.right, Vector2.zero, new Vector2(OPEN_WIDTH, button));
            Button cancel = LibraryWidgets.PillButton("Cancel", body, L.T("取消"), Close, CANCEL_WIDTH, button,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Close);
            LibraryWidgets.Outline((Image)cancel.targetGraphic, button * 0.5f);
            LibraryWidgets.Place((RectTransform)cancel.transform, Vector2.right, Vector2.right,
                new Vector2(-(OPEN_WIDTH + LibraryTheme.Spacing.M), 0f), new Vector2(CANCEL_WIDTH, button));
            _root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <summary>What the link points at (host and level name), empty while there is none; for tests.</summary>
        internal string Found => _found.text;

        /// <summary>The line under it: where 打开谱面 leads, or why the text is not a level link; for tests.</summary>
        internal string Note => _note.text;

        /// <summary>True when 打开谱面 can be taken.</summary>
        internal bool CanOpen => _levelName != null;

        /// <summary>Opens the card, on the level link the clipboard holds if it holds one, else empty.</summary>
        internal void Open()
        {
            string clipboard = ReadClipboard();
            if (ClipboardImport.TryFindLevel(clipboard, out string link, out _, out _))
            {
                ClipboardImport.MarkSeen(clipboard);
                _link.SetTextWithoutNotify(link);
            }
            else
            {
                _link.SetTextWithoutNotify(string.Empty);
            }

            Evaluate();
            _modal.Open();
        }

        internal void Close()
        {
            _link.DeactivateInputField();
            _modal.Close();
        }

        /// <summary>Puts the clipboard in the field, as 从剪贴板粘贴 does.</summary>
        internal void PasteClipboard()
        {
            string clipboard = ReadClipboard();
            if (string.IsNullOrWhiteSpace(clipboard))
            {
                UiSound.Play(UiCue.Blocked);
                _link.SetTextWithoutNotify(string.Empty);
                Evaluate();
                ShowProblem(L.T("剪贴板是空的。请先复制谱面链接"));
                return;
            }

            UiSound.Play(UiCue.Select);
            if (ClipboardImport.TryFindLevel(clipboard, out string link, out _, out _))
            {
                ClipboardImport.MarkSeen(clipboard);
                _link.text = link;
                return;
            }

            string text = clipboard.Trim();
            _link.text = text.Length > _link.characterLimit ? text.Substring(0, _link.characterLimit) : text;
        }

        /// <summary>Opens the level's page, as the clipboard's 打开谱面 does in the server part; for tests too.</summary>
        internal void OpenLevel()
        {
            if (_levelName == null)
            {
                UiSound.Play(UiCue.Blocked);
                return;
            }

            SonolusServerAddress address = _address;
            string levelName = _levelName;
            Close();
            _screen.OpenLevelLink(address, levelName, false);
        }

        public void Dispose()
        {
            _modal.Dispose();
            if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
        }

        private static string ReadClipboard()
        {
            try
            {
                return ClipboardImport.Read();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Clipboard] Could not read the clipboard: " + e.Message);
                return string.Empty;
            }
        }

        private void Evaluate()
        {
            string text = (_link.text ?? string.Empty).Trim();
            _address = null;
            _levelName = null;
            if (text.Length == 0)
            {
                _found.text = string.Empty;
                _note.color = LibraryTheme.Colors.TextMuted;
                _note.text = L.T("支持 Sonolus 谱面分享链接和 sonolus:// 链接，链接前后有其他文字也可以");
                PackWidgets.SetEnabled(_open, false);
                return;
            }

            if (!ClipboardImport.TryFindLevel(text, out _, out SonolusServerAddress address, out string levelName))
            {
                // A server's own address is read, but has no level in it.
                bool server = SonolusServerAddress.TryParse(text, out _, out _, out string error);
                ShowProblem(server ? L.T("这是服务器地址，不是谱面链接。可以在「添加服务器」里添加它") : L.T("没有识别出谱面链接：{0}", error));
                return;
            }

            _address = address;
            _levelName = levelName;
            _found.text = address.Host + "  ·  " + levelName;
            _note.color = LibraryTheme.Colors.TextSecondary;
            _note.text = SonolusLevelInstaller.Shared.FindPlayableInstalled(address, levelName) != null
                ? L.T("这个谱面已在曲库中。打开谱面页面后可以直接游玩")
                : L.T("将打开它的谱面页面，可以在那里试听、临时游玩或下载到曲库");
            PackWidgets.SetEnabled(_open, true);
        }

        private void ShowProblem(string message)
        {
            _address = null;
            _levelName = null;
            _found.text = string.Empty;
            _note.color = LibraryTheme.Colors.Danger;
            _note.text = message;
            PackWidgets.SetEnabled(_open, false);
        }
    }
}
