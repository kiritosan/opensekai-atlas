using System;
using OpenSekai.App.Bootstrap;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Asks before a new interface language takes effect, and says how: the app closes and opens again on the home
    /// page (<see cref="LibraryRestart"/>), or, on iOS, the language waits until the player reopens the app. It speaks
    /// the language being switched to, so a player who picked it by its name can read what will happen. One tap
    /// confirms; closing the card keeps the language as it was.
    /// </summary>
    internal sealed class LanguageSwitchPanel : IDisposable
    {
        // Wide enough for the longest line, Russian's, at the caption size.
        private const float WIDTH = 1000f;

        private readonly LibraryModal _modal;
        private readonly LibraryActionRow _confirm;
        private Action _onConfirm;

        internal LanguageSwitchPanel(RectTransform layer)
        {
            RectTransform root = LibraryUi.CreateRect("LanguageSwitch", layer);
            LibraryUi.Stretch(root);
            float header = LibraryTheme.Layout.MODAL_HEADER_HEIGHT;
            float height = header + 8f + LibraryActionRow.HEIGHT + LibraryTheme.Layout.MODAL_PADDING;
            _modal = new LibraryModal(root, new Vector2(WIDTH, height), string.Empty, Close, withSubtitle: true);
            _modal.Title.fontSize = 30f;
            _modal.Title.richText = false;
            _modal.Subtitle.richText = false;
            RectTransform body = _modal.Body;
            body.offsetMax = new Vector2(body.offsetMax.x, -header - 8f);
            _confirm = new LibraryActionRow(body, 0, "Confirm", LibraryIcon.Refresh, string.Empty, string.Empty, string.Empty, string.Empty,
                LibraryTheme.Colors.DefaultAccent, LibraryTheme.Colors.TextPrimary, OnConfirmClicked);
            _confirm.StretchText();
            root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <param name="language">The language the interface would show: for 跟随系统, the one the system resolves to.</param>
        /// <param name="confirm">Saves the choice and restarts.</param>
        internal void Show(LanguageInfo language, Action confirm)
        {
            _onConfirm = confirm;
            // Every font draws every script these languages use (LanguageFonts), so no relink is needed.
            L.Translation text = LocalizationStartup.Translation(language);
            _modal.Title.text = text.T(L.Mark("切换到{0}"), language.NativeName);
            _modal.Subtitle.text = text.T(L.Mark("当前：{0}"), L.Language.NativeName);
            string title, body;
            if (LibraryRestart.CanRestart)
            {
                title = text.T(L.Mark("重启并切换"));
                body = text.T(L.Mark("应用会关闭并自动重新打开，回到首页"));
            }
            else
            {
                title = text.T(L.Mark("保存，下次打开时切换"));
                body = text.T(L.Mark("完全关闭应用后再打开即可生效"));
            }

            _confirm.SetText(title, body, title, body);
            _confirm.SetArmed(false, false);
            _modal.Open(UiCue.Open);
        }

        internal void Close()
        {
            _onConfirm = null;
            _modal.Close();
        }

        public void Dispose()
        {
            _confirm.Dispose();
            _modal.Dispose();
        }

        private void OnConfirmClicked()
        {
            Action action = _onConfirm;
            Close();
            action?.Invoke();
        }
    }
}
