using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using LitMotion;
using OpenSekai.App.Library;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// A file on its way in or out, over the page: what is happening, the step it is at, a bar that keeps
    /// moving and 取消. The resource pack, song package and player backup imports share it, so a tap on any
    /// of them answers the same way. The library's 刷新 uses it too, with a bar that fills as songs are
    /// measured (<see cref="SetProgress"/>).
    ///
    /// It appears complete at once, without the fade other cards have: Android stops drawing the game as soon
    /// as the file picker starts, so whatever is on screen then stays until the picker has come up, and a card
    /// caught halfway through a fade would look like nothing happened. Callers wait for
    /// <see cref="DrawnAsync"/> before they open the picker or block the main thread.
    /// </summary>
    internal sealed class FileTaskPanel : IDisposable
    {
        private const float BAR_HEIGHT = 6f;
        private const float SWEEP_WIDTH = 0.28f;
        private const float SWEEP_SECONDS = 1.3f;
        private const float CANCEL_WIDTH = 220f;

        /// <summary>The frame that draws the card, and those the render thread may still hold back.</summary>
        private const int DRAWN_FRAMES = 3;

        private readonly LibraryModal _modal;
        private readonly TextMeshProUGUI _status;
        private readonly RectTransform _fill;
        private readonly Button _cancel;
        private MotionHandle _sweep;
        private Action _onCancel;

        internal FileTaskPanel(RectTransform layer)
        {
            RectTransform root = LibraryUi.CreateRect("FileTask", layer);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(780f, 380f), string.Empty, null, withSubtitle: true);

            _status = LibraryWidgets.Label("Status", _modal.Body, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.TopStrip(_status.rectTransform, 0f, 0f, 24f, 30f);

            Image track = LibraryWidgets.Panel("Track", _modal.Body, BAR_HEIGHT * 0.5f, LibraryTheme.Colors.ControlActive);
            LibraryWidgets.TopStrip(track.rectTransform, 0f, 0f, 72f, BAR_HEIGHT);
            track.gameObject.AddComponent<RectMask2D>();
            _fill = LibraryWidgets.Panel("Fill", track.transform, BAR_HEIGHT * 0.5f, LibraryTheme.Colors.DefaultAccent).rectTransform;
            SetSweep(0.5f);

            float height = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            _cancel = ServerWidgets.LabelledButton(_modal.Body, "Cancel", L.T("取消"), LibraryIcon.Close, () => _onCancel?.Invoke(),
                CANCEL_WIDTH, height, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.Cancel);
            LibraryWidgets.Place((RectTransform)_cancel.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero,
                new Vector2(CANCEL_WIDTH, height));
            root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        internal string Status => _status.text;

        /// <summary>Opens the card, or moves the open one on to its next step.</summary>
        /// <param name="cancel">Null hides 取消, for a step that cannot be stopped.</param>
        internal void Show(string title, string subtitle, string status, Action cancel)
        {
            _modal.Title.text = title;
            _modal.Subtitle.text = subtitle;
            _status.text = status;
            _onCancel = cancel;
            _cancel.gameObject.SetActive(cancel != null);
            if (_modal.IsOpen) return;

            _modal.Open(UiCue.None, animate: false);
            StartSweep();
        }

        internal void SetStatus(string status) => _status.text = status;

        /// <summary>Fills the bar to this share of the work; null sets it moving again, for work of unknown length.</summary>
        internal void SetProgress(float? done)
        {
            if (done == null)
            {
                if (!_sweep.IsActive()) StartSweep();
                return;
            }

            _sweep.TryCancel();
            _sweep = default;
            _fill.anchorMin = Vector2.zero;
            _fill.anchorMax = new Vector2(Mathf.Clamp01(done.Value), 1f);
            _fill.offsetMin = Vector2.zero;
            _fill.offsetMax = Vector2.zero;
        }

        internal void Hide()
        {
            _sweep.TryCancel();
            _sweep = default;
            _onCancel = null;
            _modal.Close();
        }

        /// <summary>The back key: the same as 取消. False when the card is closed.</summary>
        internal bool TryCancel()
        {
            if (!IsOpen) return false;
            _onCancel?.Invoke();
            return true;
        }

        public void Dispose()
        {
            _sweep.TryCancel();
            _modal.Dispose();
        }

        /// <summary>Waits until the card just shown, or its new text, is on the display.</summary>
        internal static UniTask DrawnAsync(CancellationToken cancel = default) =>
            UniTask.DelayFrame(DRAWN_FRAMES, PlayerLoopTiming.Update, cancel);

        /// <summary>What a pick tells the player at <paramref name="stage"/>.</summary>
        /// <param name="what">What is being chosen: 资源包, 曲包, 备份.</param>
        internal static string Describe(DocumentPickStage stage, string what) => stage switch
        {
            DocumentPickStage.Choosing => L.T("请在系统文件选择器中选择{0}文件", what),
            DocumentPickStage.Reading => L.T("正在读取所选文件…"),
            _ => L.T("正在打开系统文件选择器…")
        };

        private void StartSweep()
        {
            _sweep.TryCancel();
            // Starts in the middle of the track: the frame the picker freezes shows the bar, not an empty track.
            _sweep = LMotion.Create(0.5f, 1.5f, SWEEP_SECONDS)
                .WithLoops(-1)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(phase => SetSweep(phase % 1f));
        }

        private void SetSweep(float phase)
        {
            float left = Mathf.Lerp(-SWEEP_WIDTH, 1f, phase);
            _fill.anchorMin = new Vector2(left, 0f);
            _fill.anchorMax = new Vector2(left + SWEEP_WIDTH, 1f);
            _fill.offsetMin = Vector2.zero;
            _fill.offsetMax = Vector2.zero;
        }
    }
}
