using System;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Asks whether to open what was found on the clipboard: what it is (title and subtitle), a line
    /// on where it leads, 忽略 and the way there. Its own overlay canvas keeps it above whichever
    /// page is showing.
    /// </summary>
    internal sealed class ClipboardPrompt : IDisposable
    {
        private const float CARD_WIDTH = 880f;
        private const float MESSAGE_HEIGHT = 96f;
        private const float GO_WIDTH = 260f;
        private const float IGNORE_WIDTH = 200f;

        private readonly LibraryModal _modal;
        private readonly TextMeshProUGUI _message;
        private readonly Button _go;
        private Action _onGo;

        internal ClipboardPrompt(Transform host)
        {
            var canvasObject = new GameObject("ClipboardPrompt", typeof(RectTransform));
            canvasObject.transform.SetParent(host, false);
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 150;
            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            canvasObject.AddComponent<GraphicRaycaster>();

            RectTransform root = LibraryUi.CreateRect("Card", canvasObject.transform);
            LibraryUi.Stretch(root);
            float height = LibraryTheme.Layout.MODAL_HEADER_HEIGHT + MESSAGE_HEIGHT + 20f + LibraryTheme.Layout.MODAL_BUTTON_HEIGHT
                + LibraryTheme.Layout.MODAL_PADDING;
            _modal = new LibraryModal(root, new Vector2(CARD_WIDTH, height), string.Empty, Close, withSubtitle: true);
            _modal.Title.richText = false;
            _modal.Subtitle.richText = false;
            RectTransform body = _modal.Body;

            _message = LibraryWidgets.Label("Message", body, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextSecondary,
                FontStyles.Normal, TextAlignmentOptions.TopLeft);
            _message.textWrappingMode = TextWrappingModes.Normal;
            _message.richText = false;
            LibraryWidgets.TopStrip(_message.rectTransform, 0f, 0f, 0f, MESSAGE_HEIGHT);

            float button = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            _go = ServerWidgets.LabelledButton(body, "Go", string.Empty, LibraryIcon.Download, Go, GO_WIDTH, button,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None);
            LibraryWidgets.Place((RectTransform)_go.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(GO_WIDTH, button));
            Button ignore = LibraryWidgets.PillButton("Ignore", body, L.T("忽略"), Close, IGNORE_WIDTH, button,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Close);
            LibraryWidgets.Outline((Image)ignore.targetGraphic, button * 0.5f);
            LibraryWidgets.Place((RectTransform)ignore.transform, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-(GO_WIDTH + 16f), 0f), new Vector2(IGNORE_WIDTH, button));
            root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        internal string Title => _modal.Title.text;

        internal string Subtitle => _modal.Subtitle.text;

        internal string GoLabel => _go.GetComponentInChildren<TextMeshProUGUI>().text;

        /// <param name="go">Run when the player takes the way there; 忽略, X and back leave it.</param>
        internal void Show(string title, string subtitle, string message, string goLabel, LibraryIcon goIcon, Action go)
        {
            _onGo = go;
            _modal.Title.text = title;
            _modal.Subtitle.text = subtitle;
            _message.text = message;
            ServerWidgets.SetLabelledButton(_go, goLabel, goIcon, LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent);
            _modal.Open();
        }

        internal void Close()
        {
            _onGo = null;
            _modal.Close();
        }

        /// <summary>Takes the way there, as tapping it does.</summary>
        internal void Go()
        {
            Action go = _onGo;
            UiSound.Play(UiCue.Forward);
            Close();
            go?.Invoke();
        }

        public void Dispose() => _modal.Dispose();
    }
}
