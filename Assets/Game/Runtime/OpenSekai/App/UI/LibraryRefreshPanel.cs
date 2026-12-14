using System;
using LitMotion;
using LitMotion.Extensions;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Asks before 刷新 reads every package folder again. A switch, off each time the card opens, also throws the
    /// measured loudness away so every song is measured again: the way out of a cache gone wrong, and slow on a
    /// large library. Left off, only songs that are new or whose audio changed are measured. One tap on 刷新
    /// confirms; closing the card refreshes nothing.
    /// </summary>
    internal sealed class LibraryRefreshPanel : IDisposable
    {
        private const float WIDTH = 780f;
        private const float SWITCH_ROW_HEIGHT = 92f;
        private const float SWITCH_WIDTH = 64f;
        private const float SWITCH_HEIGHT = 36f;
        private const float KNOB = 28f;
        private const float INSET = 24f;

        private readonly LibraryModal _modal;
        private readonly Image _track;
        private readonly RectTransform _knob;
        private readonly LibraryActionRow _confirm;
        private MotionHandle _knobMotion;
        private Action<bool> _onConfirm;
        private bool _remeasure;

        internal LibraryRefreshPanel(RectTransform layer)
        {
            RectTransform root = LibraryUi.CreateRect("LibraryRefresh", layer);
            LibraryUi.Stretch(root);
            float header = LibraryTheme.Layout.MODAL_HEADER_HEIGHT;
            float height = header + 8f + SWITCH_ROW_HEIGHT + LibraryActionRow.GAP + LibraryActionRow.HEIGHT
                + LibraryTheme.Layout.MODAL_PADDING;
            _modal = new LibraryModal(root, new Vector2(WIDTH, height), L.T("刷新曲库"), Close, withSubtitle: true);
            _modal.Subtitle.text = L.T("重新读取曲包文件夹和游玩记录");
            RectTransform body = _modal.Body;
            body.offsetMax = new Vector2(body.offsetMax.x, -header - 8f);

            Image line = LibraryWidgets.Panel("Remeasure", body, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
            line.raycastTarget = true;
            LibraryWidgets.TopStrip(line.rectTransform, 0f, 0f, 0f, SWITCH_ROW_HEIGHT);
            LibraryWidgets.Outline(line, LibraryTheme.Radius.ROW);
            float textRight = SWITCH_WIDTH + INSET * 2f;
            TextMeshProUGUI label = LibraryWidgets.Label(
                "Label", line.transform, L.T("重新分析全部响度"), 24f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.Place(label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(INSET, 2f),
                new Vector2(WIDTH - LibraryTheme.Layout.MODAL_PADDING * 2f - INSET - textRight, 34f));
            TextMeshProUGUI note = LibraryWidgets.Label(
                "Note", line.transform, L.T("每首歌都重新测一遍，曲目多时要很久。只在音量不对时打开"),
                LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.Place(note.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 1f), new Vector2(INSET, -2f),
                new Vector2(WIDTH - LibraryTheme.Layout.MODAL_PADDING * 2f - INSET - textRight, 28f));

            _track = LibraryWidgets.Panel("Switch", line.transform, SWITCH_HEIGHT * 0.5f, LibraryTheme.Colors.ControlActive);
            LibraryWidgets.Place(_track.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-INSET, 0f),
                new Vector2(SWITCH_WIDTH, SWITCH_HEIGHT));
            _knob = LibraryWidgets.Panel("Knob", _track.transform, KNOB * 0.5f, LibraryTheme.Colors.TextPrimary).rectTransform;
            LibraryWidgets.Place(_knob, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(KNOB, KNOB));

            Button toggle = line.gameObject.AddComponent<Button>();
            toggle.targetGraphic = line;
            toggle.transition = Selectable.Transition.None;
            LibraryPressFeedback.Attach(line.gameObject);
            toggle.onClick.AddListener(OnSwitchClicked);

            _confirm = new LibraryActionRow(body, 0, "Confirm", LibraryIcon.Refresh, string.Empty, string.Empty, string.Empty, string.Empty,
                LibraryTheme.Colors.DefaultAccent, LibraryTheme.Colors.TextPrimary, OnConfirmClicked);
            _confirm.StretchText();
            LibraryWidgets.TopStrip(_confirm.Rect, 0f, 0f, SWITCH_ROW_HEIGHT + LibraryActionRow.GAP, LibraryActionRow.HEIGHT);
            root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <param name="confirm">Refreshes; true when every song's loudness is to be measured again.</param>
        internal void Show(Action<bool> confirm)
        {
            _onConfirm = confirm;
            SetRemeasure(false, animate: false);
            _confirm.SetArmed(false, false);
            _modal.Open(UiCue.Open);
        }

        internal void Close()
        {
            _onConfirm = null;
            _knobMotion.TryCancel();
            _modal.Close();
        }

        public void Dispose()
        {
            _knobMotion.TryCancel();
            _confirm.Dispose();
            _modal.Dispose();
        }

        private void OnSwitchClicked()
        {
            SetRemeasure(!_remeasure, animate: true);
            UiSound.Play(_remeasure ? UiCue.ToggleOn : UiCue.ToggleOff);
        }

        private void SetRemeasure(bool remeasure, bool animate)
        {
            _remeasure = remeasure;
            _track.color = remeasure ? LibraryTheme.Colors.DefaultAccent : LibraryTheme.Colors.ControlActive;
            float x = remeasure ? SWITCH_WIDTH - KNOB - 4f : 4f;
            _knobMotion.TryCancel();
            if (animate)
            {
                _knobMotion = LMotion.Create(_knob.anchoredPosition.x, x, LibraryTheme.Motion.STANDARD)
                    .WithEase(LibraryTheme.Motion.SELECT_EASE)
                    .WithScheduler(HomeMotion.Scheduler)
                    .BindToAnchoredPositionX(_knob);
            }
            else
            {
                _knob.anchoredPosition = new Vector2(x, 0f);
            }

            string title = L.T("刷新");
            string body = remeasure
                ? L.T("读取文件夹的变化，并重新分析全部响度")
                : L.T("读取文件夹的变化，只分析新加或换过音频的歌");
            _confirm.SetText(title, body, title, body);
        }

        private void OnConfirmClicked()
        {
            Action<bool> action = _onConfirm;
            bool remeasure = _remeasure;
            Close();
            UiSound.Play(UiCue.Press);
            action?.Invoke(remeasure);
        }
    }
}
