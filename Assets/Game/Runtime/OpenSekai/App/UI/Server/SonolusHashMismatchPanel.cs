using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Asks whether to keep a downloaded file whose SHA-1 differs from the server's: which file,
    /// that it may be damaged or modified, the two hashes, then 取消 and 仍然继续. X, back and
    /// leaving the page decline. Built the first time a download needs it.
    /// </summary>
    internal sealed class SonolusHashMismatchPanel : IDisposable
    {
        private const float CARD_WIDTH = 860f;
        private const float MESSAGE_HEIGHT = 56f;
        private const float HASH_HEIGHT = 56f;
        private const float CONTINUE_WIDTH = 240f;
        private const float CANCEL_WIDTH = 200f;

        private readonly RectTransform _root;
        private readonly LibraryModal _modal;
        private readonly TextMeshProUGUI _message;
        private readonly TextMeshProUGUI _hashes;
        private readonly TextMeshProUGUI _cancelLabel;
        private UniTaskCompletionSource<bool> _answer;

        internal SonolusHashMismatchPanel(RectTransform modalLayer)
        {
            _root = LibraryUi.CreateRect("HashMismatch", modalLayer);
            LibraryUi.Stretch(_root);
            float button = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            float height = LibraryTheme.Layout.MODAL_HEADER_HEIGHT + MESSAGE_HEIGHT + LibraryTheme.Spacing.S + HASH_HEIGHT
                + LibraryTheme.Spacing.L + button + LibraryTheme.Layout.MODAL_PADDING;
            _modal = new LibraryModal(_root, new Vector2(CARD_WIDTH, height), string.Empty, Decline, withSubtitle: true, scrimCloses: false);
            _modal.Subtitle.text = L.T("服务器给出的 SHA-1 与下载的文件不符");
            RectTransform body = _modal.Body;

            _message = LibraryWidgets.Label("Message", body, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextSecondary,
                FontStyles.Normal, TextAlignmentOptions.TopLeft);
            _message.textWrappingMode = TextWrappingModes.Normal;
            _message.overflowMode = TextOverflowModes.Ellipsis;
            LibraryWidgets.TopStrip(_message.rectTransform, 0f, 0f, 0f, MESSAGE_HEIGHT);

            // The hashes come from the server: plain text, shown whole; a longer one is cut at the card edge.
            _hashes = LibraryWidgets.Label("Hashes", body, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            _hashes.richText = false;
            _hashes.textWrappingMode = TextWrappingModes.NoWrap;
            _hashes.overflowMode = TextOverflowModes.Ellipsis;
            LibraryWidgets.TopStrip(_hashes.rectTransform, 0f, 0f, MESSAGE_HEIGHT + LibraryTheme.Spacing.S, HASH_HEIGHT);

            Button keep = ServerWidgets.LabelledButton(body, "Continue", L.T("仍然继续"), LibraryIcon.Forward, Accept, CONTINUE_WIDTH, button,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.Press);
            LibraryWidgets.Place((RectTransform)keep.transform, Vector2.right, Vector2.right, Vector2.zero, new Vector2(CONTINUE_WIDTH, button));
            Button cancel = LibraryWidgets.PillButton("Cancel", body, L.T("取消"), Decline, CANCEL_WIDTH, button,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Cancel);
            LibraryWidgets.Outline((Image)cancel.targetGraphic, button * 0.5f);
            LibraryWidgets.Place((RectTransform)cancel.transform, Vector2.right, Vector2.right,
                new Vector2(-(CONTINUE_WIDTH + LibraryTheme.Spacing.M), 0f), new Vector2(CANCEL_WIDTH, button));
            _cancelLabel = cancel.GetComponentInChildren<TextMeshProUGUI>();
            _root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <summary>Shows the question and waits for the answer; true keeps the file. Cancelling the token closes the card and throws.</summary>
        internal async UniTask<bool> AskAsync(SonolusHashMismatch mismatch, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Answer(false);
            // mismatch.Item is already in the player's language: 谱面, 音乐 or 封面 as the installer translated it.
            _modal.Title.text = L.T("{0}校验不一致", mismatch.Item);
            _message.text = Punctuation.Sentences(L.T("文件可能已损坏或被修改。"), mismatch.Optional ? L.T("取消则不使用{0}，下载照常进行。", mismatch.Item)
                : mismatch.Item == L.T("谱面") ? L.T("点击「仍然继续」会下载谱面，但是不计入 Ranked。") : L.T("点击「仍然继续」会下载{0}。", mismatch.Item));
            _hashes.text = L.T("应为 {0}\n实际 {1}", Show(mismatch.Expected), Show(mismatch.Actual));
            _cancelLabel.text = mismatch.Optional ? L.T("不用{0}", mismatch.Item) : L.T("取消");

            var answer = new UniTaskCompletionSource<bool>();
            _answer = answer;
            _modal.Open(UiCue.Warning);
            bool accepted;
            using (cancellationToken.Register(() => Answer(false)))
            {
                accepted = await answer.Task;
            }

            cancellationToken.ThrowIfCancellationRequested();
            return accepted;
        }

        /// <summary>Answers no, as 取消 does; nothing happens when no question is open.</summary>
        internal void Decline() => Answer(false);

        public void Dispose()
        {
            Answer(false);
            _modal.Dispose();
            if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
        }

        private void Accept() => Answer(true);

        private void Answer(bool accepted)
        {
            UniTaskCompletionSource<bool> answer = _answer;
            if (answer == null) return;
            _answer = null;
            // The screen may already be torn down when the page that asked is disposed.
            if (_root != null) _modal.Close();
            answer.TrySetResult(accepted);
        }

        private static string Show(string hash) => string.IsNullOrEmpty(hash) ? "—" : hash;
    }
}
