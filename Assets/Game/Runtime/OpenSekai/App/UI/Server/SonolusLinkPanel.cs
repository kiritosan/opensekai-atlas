using System;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// A link in a server's announcement, shown before anything happens to it: 复制链接, or 在浏览器打开 in the system
    /// browser. The link is the server's text, so the site it leads to has a line of its own (its host, as the browser
    /// will read it), above the address, which a long one may cut short; a plain http link says so. What is shown is
    /// what is opened: the address as parsed. The game never opens one on a tap alone. Built the first time a link is
    /// tapped.
    /// </summary>
    internal sealed class SonolusLinkPanel : IDisposable
    {
        private const float CARD_WIDTH = 860f;
        private const float HOST_HEIGHT = 44f;
        private const float URL_HEIGHT = 112f;
        private const float OPEN_WIDTH = 260f;
        private const float COPY_WIDTH = 220f;

        private readonly ServerScreen _screen;
        private readonly RectTransform _root;
        private readonly LibraryModal _modal;
        private readonly TextMeshProUGUI _host;
        private readonly TextMeshProUGUI _url;
        private string _link;

        internal SonolusLinkPanel(ServerScreen screen)
        {
            _screen = screen;
            _root = LibraryUi.CreateRect("Link", screen.ModalLayer);
            LibraryUi.Stretch(_root);
            float button = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            float height = LibraryTheme.Layout.MODAL_HEADER_HEIGHT + HOST_HEIGHT + URL_HEIGHT + LibraryTheme.Spacing.L + button + LibraryTheme.Layout.MODAL_PADDING;
            _modal = new LibraryModal(_root, new Vector2(CARD_WIDTH, height), L.T("外部链接"), Close, withSubtitle: true);
            _modal.Subtitle.text = L.T("来自服务器公告，打开后将离开游戏");
            RectTransform body = _modal.Body;

            _host = LibraryWidgets.Label("Host", body, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.TopLeft);
            _host.richText = false;
            _host.textWrappingMode = TextWrappingModes.NoWrap;
            _host.overflowMode = TextOverflowModes.Ellipsis;
            LibraryWidgets.TopStrip(_host.rectTransform, 0f, 0f, 0f, HOST_HEIGHT);
            _url = LibraryWidgets.Label("Url", body, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextSecondary,
                FontStyles.Normal, TextAlignmentOptions.TopLeft);
            _url.richText = false;
            _url.textWrappingMode = TextWrappingModes.Normal;
            _url.overflowMode = TextOverflowModes.Ellipsis;
            LibraryWidgets.TopStrip(_url.rectTransform, 0f, 0f, HOST_HEIGHT, URL_HEIGHT);

            Button open = ServerWidgets.LabelledButton(body, "Open", L.T("在浏览器打开"), LibraryIcon.Browser, Open, OPEN_WIDTH, button,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.Forward);
            LibraryWidgets.Place((RectTransform)open.transform, Vector2.right, Vector2.right, Vector2.zero, new Vector2(OPEN_WIDTH, button));
            Button copy = ServerWidgets.LabelledButton(body, "Copy", L.T("复制链接"), LibraryIcon.Export, Copy, COPY_WIDTH, button,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.Success);
            LibraryWidgets.Outline((Image)copy.targetGraphic, button * 0.5f);
            LibraryWidgets.Place((RectTransform)copy.transform, Vector2.right, Vector2.right,
                new Vector2(-(OPEN_WIDTH + LibraryTheme.Spacing.M), 0f), new Vector2(COPY_WIDTH, button));
            _root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        internal string Link => _link;

        /// <summary>The site line, for tests.</summary>
        internal string Host => _host.text;

        /// <summary>Shows <paramref name="link"/> as parsed; one that is not an http or https address is not shown.</summary>
        internal void Show(string link)
        {
            if (!Uri.TryCreate(link, UriKind.Absolute, out Uri uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
                || string.IsNullOrEmpty(uri.Host))
            {
                return;
            }

            _link = uri.AbsoluteUri;
            // The ASCII form of the host: letters from other scripts that look like Latin ones cannot pass for them.
            // L10N: {0} is the site's address.
            _host.text = uri.Scheme == Uri.UriSchemeHttp ? L.T("将打开：{0}（http，未加密）", uri.IdnHost) : L.T("将打开：{0}", uri.IdnHost);
            _url.text = _link;
            _modal.Open();
        }

        internal void Close()
        {
            _link = null;
            if (_root != null) _modal.Close();
        }

        public void Dispose()
        {
            _modal.Dispose();
            if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
        }

        private void Copy()
        {
            if (string.IsNullOrEmpty(_link)) return;
            ClipboardImport.Copy(_link);
            _screen.ShowToast(L.T("已复制链接"));
            Close();
        }

        private void Open()
        {
            if (string.IsNullOrEmpty(_link)) return;
            Application.OpenURL(_link);
            Close();
        }
    }
}
