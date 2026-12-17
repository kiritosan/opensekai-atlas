using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OpenSekai.App.Server;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 添加服务器: type or paste the address (a Sonolus share link or <c>sonolus://</c> link works
    /// too), optionally name it. The type is not chosen: <see cref="ServerAddressClassifier"/> sorts
    /// the address, and an address that could be either is asked for its Sonolus card; one that
    /// answers is a Sonolus server named after its title, any other answer makes it a website.
    /// The same card edits a saved server (<see cref="OpenEdit"/>): a changed address is sorted
    /// again the same way, an unchanged one only takes the new name. A Sonolus server with saved server settings also
    /// gets 清除服务器设置, which puts the server's defaults back without asking it anything: the way out when the
    /// settings card itself cannot be read.
    /// </summary>
    internal sealed class ServerAddPanel : IDisposable
    {
        private const float WIDTH = 980f;
        private const float HEIGHT = 564f;
        private const float FIELD_HEIGHT = 72f;

        private static string Hint => L.T("网站或 Sonolus 服务器地址均可，也可粘贴谱面分享链接、sonolus:// 链接");

        private readonly ServerScreen _screen;
        private readonly Action<ServerEntry> _added;
        private readonly LibraryModal _modal;
        private readonly TMP_InputField _address;
        private readonly TMP_InputField _name;
        private readonly TextMeshProUGUI _hint;
        private readonly TextMeshProUGUI _error;
        private readonly Button _confirm;
        private readonly Button _clearSettings;
        private CancellationTokenSource _probe;
        private ServerEntry _editing;

        internal ServerAddPanel(ServerScreen screen, Action<ServerEntry> added)
        {
            _screen = screen;
            _added = added;
            RectTransform root = LibraryUi.CreateRect("AddServer", screen.ModalLayer);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(WIDTH, HEIGHT), L.T("添加服务器"), Close, withSubtitle: true);
            RectTransform body = _modal.Body;

            float top = 8f;
            Caption(body, L.T("地址"), top);
            top += 38f;
            _address = LibraryWidgets.TextField("Address", body, FIELD_HEIGHT, L.T("请输入服务器地址"), LibraryIcon.Globe);
            _address.characterLimit = 2048;
            _address.contentType = TMP_InputField.ContentType.Standard;
            LibraryWidgets.TopStrip((RectTransform)_address.transform, 0f, 0f, top, FIELD_HEIGHT);
            _address.onValueChanged.AddListener(_ => _error.text = string.Empty);
            top += FIELD_HEIGHT + 8f;
            _hint = LibraryWidgets.Label("Hint", body, Hint, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(_hint.rectTransform, 8f, 0f, top, 28f);
            top += 28f + 22f;

            Caption(body, L.T("名称（可选）"), top);
            top += 38f;
            _name = LibraryWidgets.TextField("Name", body, FIELD_HEIGHT, L.T("留空则使用服务器名称"));
            _name.characterLimit = 40;
            LibraryWidgets.TopStrip((RectTransform)_name.transform, 0f, 0f, top, FIELD_HEIGHT);

            _error = LibraryWidgets.Label("Error", body, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.Danger);
            LibraryWidgets.BottomStrip(_error.rectTransform, 0f, 0f, LibraryTheme.Layout.MODAL_BUTTON_HEIGHT + 14f, 30f);

            float button = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            Button cancel = LibraryWidgets.PillButton("Cancel", body, L.T("取消"), Close, 200f, button,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Close);
            LibraryWidgets.Outline((Image)cancel.targetGraphic, button * 0.5f);
            LibraryWidgets.Place((RectTransform)cancel.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-236f, 0f), new Vector2(200f, button));
            _confirm = LibraryWidgets.PillButton("Confirm", body, L.T("添加"), Confirm, 220f, button,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, LibraryTheme.FontSize.BODY, FontStyles.Bold, UiCue.None);
            LibraryWidgets.Place((RectTransform)_confirm.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(220f, button));
            _clearSettings = LibraryWidgets.PillButton("ClearSettings", body, L.T("清除服务器设置"), ClearSettings, 280f, button,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Press);
            LibraryWidgets.Outline((Image)_clearSettings.targetGraphic, button * 0.5f);
            LibraryWidgets.Place((RectTransform)_clearSettings.transform, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(280f, button));
            _clearSettings.gameObject.SetActive(false);

            root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <summary>The saved server the card is editing; null while it adds one.</summary>
        internal ServerEntry Editing => _editing;

        internal bool CanClearSettings => _clearSettings.gameObject.activeSelf;

        /// <summary>Puts the edited server's settings back to the server's defaults; only the saved list is written.</summary>
        internal void ClearSettings()
        {
            if (_editing == null || _editing.Configuration == null)
            {
                return;
            }

            if (!_screen.Registry.TrySaveConfiguration(_editing, null, out string error))
            {
                _error.text = error;
                return;
            }

            _clearSettings.gameObject.SetActive(false);
            _screen.ShowToast(L.T("已恢复这个服务器的默认设置"));
        }

        private string ConfirmLabel => _editing == null ? L.T("添加") : L.T("保存");

        internal void Open() => Show(null);

        /// <summary>Opens the card on a saved server, its name and address filled in.</summary>
        internal void OpenEdit(ServerEntry entry) => Show(entry);

        private void Show(ServerEntry entry)
        {
            CancelProbe();
            _editing = entry;
            _modal.Title.text = entry == null ? L.T("添加服务器") : L.T("编辑服务器");
            _modal.Subtitle.text = entry == null ? L.T("自动识别 Sonolus 服务器或网站") : L.T("修改名称或地址，改动的地址会重新识别类型");
            _address.SetTextWithoutNotify(entry?.Address ?? string.Empty);
            _name.SetTextWithoutNotify(entry?.Name ?? string.Empty);
            _error.text = string.Empty;
            _clearSettings.gameObject.SetActive(entry != null && entry.Kind == ServerKind.Sonolus && entry.Configuration != null);
            SetBusy(false);
            _modal.Open();
        }

        internal void Close()
        {
            CancelProbe();
            SetBusy(false);
            _modal.Close();
        }

        public void Dispose()
        {
            CancelProbe();
            _modal.Dispose();
        }

        private void Confirm()
        {
            if (_probe != null)
            {
                return;
            }

            string name = _name.text;
            // The address was left as it was: keep the type, no need to ask the server again
            // (unless a Sonolus server is to be named after its title again).
            if (_editing != null && SameAddress(_address.text, _editing.Address)
                && (!string.IsNullOrWhiteSpace(name) || _editing.Kind == ServerKind.WebView))
            {
                Save(_editing.Kind, name, _editing.Address);
                return;
            }

            ServerAddressClassifier.Classification address = ServerAddressClassifier.Classify(_address.text);
            switch (address.Guess)
            {
                case ServerAddressGuess.Invalid:
                    Fail(address.Error);
                    return;
                case ServerAddressGuess.Web:
                    Save(ServerKind.WebView, name, address.Web);
                    return;
                default:
                    _probe = new CancellationTokenSource();
                    ProbeAsync(address, name, _probe.Token).Forget();
                    return;
            }
        }

        private async UniTaskVoid ProbeAsync(ServerAddressClassifier.Classification address, string name, CancellationToken cancellationToken)
        {
            SetBusy(true);
            UiSound.Play(UiCue.Press);
            try
            {
                // The card read here is kept with the server: opening it later does not ask for /info again.
                JObject card = await new SonolusClient(address.Sonolus).GetServerCardAsync(cancellationToken);
                SonolusServerInfo info = SonolusServerInfo.From(card);
                CancelProbe();
                SetBusy(false);
                if (!info.HasLevels)
                {
                    Fail(L.T("这是 Sonolus 服务器，但没有提供谱面。"));
                    return;
                }

                Save(ServerKind.Sonolus, string.IsNullOrWhiteSpace(name) ? info.Title : name, address.Sonolus.BaseUrl, card);
            }
            catch (OperationCanceledException)
            {
                // Closed while connecting.
            }
            catch (Exception exception)
            {
                CancelProbe();
                SetBusy(false);
                // It answered, but not as a Sonolus server: a website. Anything that is not a request's
                // failure (an answer the card could not use, a registry that would not save) is only shown.
                if (exception is SonolusException sonolus && address.Guess == ServerAddressGuess.SonolusOrWeb
                    && ServerAddressClassifier.MeansWebsite(sonolus))
                {
                    Save(ServerKind.WebView, name, address.Web);
                    return;
                }

                Fail(SonolusException.MessageOf(exception));
            }
        }

        private void Save(ServerKind kind, string name, string address, JObject card = null)
        {
            ServerEntry editing = _editing;
            string error = null;
            ServerEntry entry = editing == null
                ? _screen.Registry.TryAdd(kind, name, address, out error, card)
                : _screen.Registry.TryUpdate(editing, kind, name, address, out error, card) ? editing : null;
            if (entry == null)
            {
                Fail(error);
                return;
            }

            UiSound.Play(UiCue.Success);
            _modal.Close();
            if (editing == null)
            {
                _added?.Invoke(entry);
            }
            else
            {
                _screen.ShowToast(L.T("已保存 {0}", entry.Name));
            }
        }

        private static bool SameAddress(string typed, string saved) =>
            string.Equals((typed ?? string.Empty).Trim().TrimEnd('/'), saved?.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

        private void Fail(string message)
        {
            _error.text = message ?? (_editing == null ? L.T("无法添加该服务器。") : L.T("无法保存该服务器。"));
            UiSound.Play(UiCue.Error);
        }

        private void SetBusy(bool busy)
        {
            _confirm.interactable = !busy;
            _confirm.GetComponentInChildren<TextMeshProUGUI>().text = busy ? L.T("正在连接…") : ConfirmLabel;
            ((Image)_confirm.targetGraphic).color = busy ? LibraryTheme.Colors.ControlActive : LibraryTheme.Colors.TextPrimary;
        }

        private void CancelProbe()
        {
            if (_probe == null)
            {
                return;
            }

            _probe.Cancel();
            _probe.Dispose();
            _probe = null;
        }

        private static void Caption(RectTransform body, string text, float top)
        {
            TextMeshProUGUI caption = LibraryWidgets.Label("Caption-" + text, body, text, LibraryTheme.FontSize.CAPTION,
                LibraryTheme.Colors.TextMuted, FontStyles.Bold);
            LibraryWidgets.TopStrip(caption.rectTransform, 8f, 0f, top, 30f);
        }
    }
}
