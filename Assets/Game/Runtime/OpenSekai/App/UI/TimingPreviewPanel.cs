using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Localization;
using Sekai;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 详细设置 of the settings card's 判定 page: note speed, where notes appear and the three timing
    /// offsets, tried out on a lane that plays beside them (<see cref="TimingPreviewLane"/>). Taps on the
    /// lane show their error, and their average can be moved into the audio latency. Each offset has an "i"
    /// button that explains it. Nothing is saved until 确定; 取消, the close button and the back key leave the
    /// settings as they were.
    /// </summary>
    internal sealed class TimingPreviewPanel : IDisposable
    {
        private const float CARD_WIDTH = 1360f;
        private const float CARD_HEIGHT = 840f;
        private const float PREVIEW_WIDTH = 400f;
        private const float COLUMN_GAP = 32f;
        private const float FOOTER_HEIGHT = 64f;
        private const float APPLY_WIDTH = 196f;

        // What each offset moves: see TimingCompensation. The settings page shows the first beside its own row.
        // L10N: 延迟设置的说明弹窗正文，约 760 像素宽，可换行
        internal static readonly string AUDIO_HELP = L.Mark(
            "调整打歌时背景音乐的播放时间。如果音符先到线、鼓点随后才响，可以增大这个值。\n\n+30 ms 会让音乐提前 30 毫秒，−30 ms 会让音乐推迟 30 毫秒。打击音仍在触发判定时播放。");
        // L10N: 延迟设置的说明弹窗正文，约 760 像素宽，可换行
        private static readonly string _visualHelp = L.Mark(
            "调整音符到达判定线的时间。如果听到鼓点时音符还在判定线上方，可以增大这个值。\n\n+30 ms 会让音符提前 30 毫秒到线，−30 ms 会让音符推迟 30 毫秒到线。");
        // L10N: 延迟设置的说明弹窗正文，约 760 像素宽，可换行
        private static readonly string _judgeHelp = L.Mark(
            "移动手动演奏的判定窗口。如果打在节拍上却经常显示 LATE，可以增大这个值；经常显示 FAST 则可以减小。\n\n+30 ms 会让判定中心推迟 30 毫秒，−30 ms 会让它提前 30 毫秒。此设置对自动演奏无效。");

        private const float MIN_SPEED = 0.5f;
        private const float MAX_SPEED = 12f;
        private const float MAX_HIDDEN = 80f;

        private static readonly float[] _speedSteps = { 0.01f, 0.1f, 1f };
        private static readonly float[] _coarseSteps = { 1f, 10f };

        private readonly RectTransform _root;
        private LibraryModal _modal;
        private LibraryModal _help;
        private TextMeshProUGUI _helpText;
        private readonly LibrarySettingRows _rows = new LibrarySettingRows();
        private TimingPreviewLane _lane;
        private readonly TapCalibration _taps = new TapCalibration();
        private readonly Action _saved;
        private TextMeshProUGUI _measure;
        private TextMeshProUGUI _audioLabel;
        private Button _apply;
        private Image _applyFill;
        private TextMeshProUGUI _applyLabel;

        private LiveSettingData _settings;
        private PreviewNoteLook _look;
        private PreviewLaneLook _laneLook;
        private CancellationTokenSource _lookLoad;
        private bool _listenerWasPaused;
        private bool _ownsListenerPause;
        private Color32 _accent = LibraryTheme.Colors.DefaultAccent;

        private float _speed;
        private float _hidden;
        private float _audio;
        private float _visual;
        private float _judge;

        /// <param name="root">Full-screen rect the panel owns; kept active, the card hides by its own canvas.</param>
        /// <param name="saved">Called after 确定 stored the settings.</param>
        /// <param name="stepwise">Leave the build to the owner, a piece a frame (<see cref="Steps"/>).</param>
        internal TimingPreviewPanel(RectTransform root, Action saved, bool stepwise = false)
        {
            _saved = saved;
            _root = root;
            Steps = Build(root);
            if (!stepwise) LibraryUi.RunSteps(Steps);
        }

        /// <summary>The build, a piece per step; the panel opens once it has run to the end.</summary>
        internal IEnumerator<object> Steps { get; }

        internal bool IsOpen => _modal != null && _modal.IsOpen;

        internal void SetAccent(Color32 accent)
        {
            _accent = accent;
            _rows.SetAccent(accent);
            _lane?.SetAccent(accent);
            if (_audioLabel != null) _audioLabel.color = accent;
            RefreshMeasure();
        }

        private IEnumerator<object> Build(RectTransform root)
        {
            // Awake: reopening switches the card's canvas on instead of rebuilding every graphic and the scroll view.
            // It is hidden from the start, so a half-built card is never seen.
            _modal = new LibraryModal(root, new Vector2(CARD_WIDTH, CARD_HEIGHT), L.T("预览调整"), Cancel, scrimCloses: false, stayAwake: true);
            RectTransform body = _modal.Body;
            yield return null;

            RectTransform preview = LibraryUi.CreateRect("Preview", body);
            preview.anchorMin = new Vector2(1f, 0f);
            preview.anchorMax = new Vector2(1f, 1f);
            preview.pivot = new Vector2(1f, 0.5f);
            preview.anchoredPosition = Vector2.zero;
            preview.sizeDelta = new Vector2(PREVIEW_WIDTH, 0f);
            _lane = TimingPreviewLane.Create(preview);
            _lane.SetAccent(_accent);
            _lane.Tapped += OnTapped;
            yield return null;

            _lane.Prepare();
            yield return null;

            RectTransform controls = LibraryUi.CreateRect("Controls", body);
            LibraryWidgets.Inset(controls, 0f, FOOTER_HEIGHT + 16f, PREVIEW_WIDTH + COLUMN_GAP, 0f);
            RectTransform content = LibrarySettingsPanel.ScrollBody(controls, out _);
            float top = BuildNoteRows(content);
            yield return null;

            BuildTimingRows(content, top);
            yield return null;

            BuildFooter(body);
            RefreshMeasure();
            _modal.Close();
        }

        /// <summary>
        /// Opens on <paramref name="settings"/>'s values, the click track at <paramref name="musicVolume"/> and the
        /// hit sounds at <paramref name="hitVolume"/>.
        /// </summary>
        internal void Open(LiveSettingData settings, float musicVolume, float hitVolume)
        {
            LibraryUi.RunSteps(Steps);
            _settings = settings;
            _speed = Mathf.Clamp(settings.NoteSpeed, MIN_SPEED, MAX_SPEED);
            _hidden = Mathf.Clamp(Mathf.Round((1f - settings.NoteShowRate) * 100f), 0f, MAX_HIDDEN);
            _audio = TimingCompensation.ClampAudioLatency(settings.AudioLatencyMs);
            _visual = TimingCompensation.ClampVisualLatency(settings.VisualLatencyMs);
            _judge = TimingCompensation.ClampJudgeOffset(settings.JudgeOffsetMs);
            _taps.Clear();
            Configure();
            _rows.Refresh();
            RefreshMeasure();

            // Menu music and song previews would play over the clicks; they carry on when the panel closes.
            if (!_ownsListenerPause) _listenerWasPaused = AudioListener.pause;
            _ownsListenerPause = true;
            AudioListener.pause = true;
            _modal.Open();
            _lane.Play(musicVolume, hitVolume);
            _lookLoad?.Cancel();
            _lookLoad = new CancellationTokenSource();
            LoadLookAsync(_lookLoad).Forget();
        }

        /// <summary>Leaves without saving.</summary>
        internal void Cancel()
        {
            if (!IsOpen) return;
            Close();
        }

        /// <summary>The Android back key: closes an explanation first, then leaves without saving.</summary>
        internal void Back()
        {
            if (_help != null && _help.IsOpen) CloseHelp();
            else Cancel();
        }

        public void Dispose()
        {
            RestoreListenerPause();
            if (IsOpen) Close();
            if (_lane != null) _lane.Tapped -= OnTapped;
            _rows.Dispose();
            _help?.Dispose();
            _modal?.Dispose();
        }

        private void Close()
        {
            CloseHelp();
            _lookLoad?.Cancel();
            _lookLoad?.Dispose();
            _lookLoad = null;
            _lane.SetLook(null);
            _look?.Dispose();
            _look = null;
            _lane.SetLaneLook(null);
            _laneLook?.Dispose();
            _laneLook = null;
            _lane.Stop();
            RestoreListenerPause();
            _modal.Close();
        }

        private void RestoreListenerPause()
        {
            if (!_ownsListenerPause) return;
            _ownsListenerPause = false;
            AudioListener.pause = _listenerWasPaused;
        }

        /// <summary>The packs may have changed since the last time: read their tap note each time the panel opens.</summary>
        private async UniTaskVoid LoadLookAsync(CancellationTokenSource load)
        {
            PreviewNoteLook look = null;
            PreviewLaneLook laneLook = null;
            try
            {
                // Not in the tap's frame: finding the note can load its asset bundle and read its texture back.
                await UniTask.Yield(PlayerLoopTiming.Update, load.Token);
                look = await PreviewNoteLook.LoadAsync(load.Token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e) when (IsPreviewAssetError(e))
            {
                Debug.LogWarning("[TimingPreview] " + e.Message);
                look = PreviewNoteLook.Builtin(1);
            }

            try
            {
                if (!load.IsCancellationRequested)
                {
                    laneLook = await PreviewLaneLook.LoadAsync(_settings.LaneTransparent, _settings.GetJudgeLineAlpha(), load.Token);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e) when (IsPreviewAssetError(e))
            {
                // The lane falls back to the preview's own drawing.
                Debug.LogWarning("[TimingPreview] " + e.Message);
            }

            if (load.IsCancellationRequested || _lookLoad != load)
            {
                look?.Dispose();
                laneLook?.Dispose();
                load.Dispose();
                return;
            }

            _look = look;
            _lane.SetLook(look);
            _laneLook = laneLook;
            _lane.SetLaneLook(laneLook);
        }

        private static bool IsPreviewAssetError(Exception exception) =>
            exception is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException
                or Newtonsoft.Json.JsonException or InvalidOperationException or UnityException;

        private void Confirm()
        {
            if (_settings != null)
            {
                _settings.NoteSpeed = _speed;
                _settings.NoteShowRate = 1f - _hidden / 100f;
                _settings.AudioLatencyMs = _audio;
                _settings.VisualLatencyMs = _visual;
                _settings.JudgeOffsetMs = _judge;
                _saved?.Invoke();
            }
            Close();
        }

        /// <returns>Where the next section starts.</returns>
        private float BuildNoteRows(RectTransform content)
        {
            LibrarySettingRows.Section notes = _rows.AddSection(content, L.T("音符"), 2, 0f, 0f, 0f);
            _rows.AddStepGrid(notes, L.T("音符流速"), () => _speed, value => { _speed = value; Configure(); },
                MIN_SPEED, MAX_SPEED, _speedSteps, value => value.ToString("0.00", CultureInfo.InvariantCulture));
            _rows.AddStepGrid(notes, L.T("音符出现位置"), () => _hidden, value => { _hidden = value; Configure(); },
                0f, MAX_HIDDEN, _coarseSteps, value => Mathf.RoundToInt(value).ToString(CultureInfo.InvariantCulture));

            return LibrarySettingRows.SectionHeight(2) + LibraryTheme.Layout.SECTION_GAP;
        }

        private void BuildTimingRows(RectTransform content, float top)
        {
            LibrarySettingRows.Section timing = _rows.AddSection(content, L.T("时机"), 4, 0f, 0f, top);
            // The offset the taps correct, picked out in the accent like 修正音频延迟.
            _audioLabel = _rows.AddStepGrid(timing, L.T("音频延迟"), () => _audio, value => { _audio = value; TimingChanged(); },
                TimingCompensation.MIN_AUDIO_LATENCY_MS, TimingCompensation.MAX_AUDIO_LATENCY_MS, _coarseSteps, Milliseconds,
                () => ShowHelp(L.T("音频延迟"), AUDIO_HELP));
            _audioLabel.color = _accent;
            LibraryUi.ApplyCjkTextStyle(_audioLabel, FontStyles.Bold);
            _rows.AddStepGrid(timing, L.T("画面延迟"), () => _visual, value => { _visual = value; TimingChanged(); },
                TimingCompensation.MIN_VISUAL_LATENCY_MS, TimingCompensation.MAX_VISUAL_LATENCY_MS, _coarseSteps, Milliseconds,
                () => ShowHelp(L.T("画面延迟"), _visualHelp));
            _rows.AddStepGrid(timing, L.T("判定延迟"), () => _judge, value => { _judge = value; TimingChanged(); },
                TimingCompensation.MIN_JUDGE_OFFSET_MS, TimingCompensation.MAX_JUDGE_OFFSET_MS, _coarseSteps, Milliseconds,
                () => ShowHelp(L.T("判定延迟"), _judgeHelp));
            BuildMeasureRow(timing);

            top += LibrarySettingRows.SectionHeight(4) + 10f;
            TextMeshProUGUI hint = LibraryWidgets.Label("Hint", content,
                L.T("跟着节拍点击右侧轨道。负数为点早，正数为点晚；出现位置越大，音符越晚出现。"),
                LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            hint.textWrappingMode = TextWrappingModes.Normal;
            hint.overflowMode = TextOverflowModes.Overflow;
            LibraryWidgets.TopStrip(hint.rectTransform, 8f, 8f, top, 32f);
            content.sizeDelta = new Vector2(0f, top + 40f);
        }

        private void BuildMeasureRow(LibrarySettingRows.Section section)
        {
            RectTransform row = section.AddRow(L.T("点击误差"), out TextMeshProUGUI label);
            label.rectTransform.offsetMax = new Vector2(-560f, 0f);
            _apply = LibraryWidgets.PillButton("Apply", row, L.T("修正音频延迟"), ApplySuggestion, APPLY_WIDTH, 52f,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary);
            _applyFill = (Image)_apply.targetGraphic;
            _applyLabel = _apply.GetComponentInChildren<TextMeshProUGUI>();
            Vector2 right = new Vector2(1f, 0.5f);
            LibraryWidgets.Place((RectTransform)_apply.transform, right, right, new Vector2(-14f, 0f), new Vector2(APPLY_WIDTH, 52f));

            _measure = LibraryWidgets.Label("Measure", row, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextSecondary,
                alignment: TextAlignmentOptions.Right);
            LibraryWidgets.Place(_measure.rectTransform, right, right, new Vector2(-14f - APPLY_WIDTH - 16f, 0f),
                new Vector2(360f, LibraryTheme.Layout.SETTING_ROW_HEIGHT));
        }

        private void BuildFooter(RectTransform body)
        {
            RectTransform footer = LibraryUi.CreateRect("Footer", body);
            LibraryWidgets.BottomStrip(footer, 0f, PREVIEW_WIDTH + COLUMN_GAP, 0f, FOOTER_HEIGHT);
            Button cancel = LibraryWidgets.PillButton("Cancel", footer, L.T("取消"), Cancel, 220f, FOOTER_HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Cancel);
            LibraryWidgets.Outline((Image)cancel.targetGraphic, FOOTER_HEIGHT * 0.5f);
            Button confirm = LibraryWidgets.PillButton("Confirm", footer, L.T("确定"), Confirm, 220f, FOOTER_HEIGHT,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.Surface, style: FontStyles.Bold, sound: UiCue.Success);
            Vector2 center = new Vector2(0.5f, 0.5f);
            LibraryWidgets.Place((RectTransform)cancel.transform, center, center, new Vector2(-122f, 0f), new Vector2(220f, FOOTER_HEIGHT));
            LibraryWidgets.Place((RectTransform)confirm.transform, center, center, new Vector2(122f, 0f), new Vector2(220f, FOOTER_HEIGHT));
        }

        /// <summary>
        /// An offset's explanation, over the card. Built on first use, last under the card's root so it draws on
        /// top; the lane ignores taps while it covers it.
        /// </summary>
        private void ShowHelp(string title, string description)
        {
            if (_help == null)
            {
                RectTransform helpRoot = LibraryUi.CreateRect("Help", _root);
                LibraryUi.Stretch(helpRoot);
                _help = new LibraryModal(helpRoot, new Vector2(760f, 420f), string.Empty, CloseHelp);
                _helpText = LibraryWidgets.Label("Description", _help.Body, string.Empty, 24f,
                    LibraryTheme.Colors.TextPrimary, alignment: TextAlignmentOptions.TopLeft);
                _helpText.textWrappingMode = TextWrappingModes.Normal;
                LibraryUi.Stretch(_helpText.rectTransform);
            }

            _help.Title.text = title;
            // L10N: 预览调整里延迟项的说明弹窗；{0} 是这一项的说明
            _helpText.text = L.T("{0}\n\n设为 0 可取消此项调整。点「确定」后保存，从下次开局生效。", L.T(description));
            _lane.Covered = true;
            _help.Open();
        }

        private void CloseHelp()
        {
            if (_lane != null) _lane.Covered = false;
            if (_help != null && _help.IsOpen) _help.Close();
        }

        private void Configure() =>
            _lane.Configure(_speed, 1f - _hidden / 100f, new TimingCompensation(_audio, _visual, _judge));

        /// <summary>Taps made with other offsets say nothing about these.</summary>
        private void TimingChanged()
        {
            Configure();
            _taps.Clear();
            RefreshMeasure();
        }

        private void OnTapped(double errorMs)
        {
            _taps.Add(errorMs);
            RefreshMeasure();
        }

        private void ApplySuggestion()
        {
            if (!_taps.CanSuggest) return;
            _audio = _taps.SuggestAudioLatency(_audio);
            TimingChanged();
            _rows.Refresh(true);
        }

        private void RefreshMeasure()
        {
            if (_measure == null) return;
            int count = _taps.Count;
            if (count == 0)
            {
                _measure.text = L.T("尚未点击");
            }
            else
            {
                string mean = _taps.MeanMs.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
                // L10N: 跟拍校准的结果，{1} 是平均误差（如 +12.5），约 16 个汉字宽
                _measure.text = count < TapCalibration.MIN_SAMPLES
                    ? L.N("平均 {1} ms · 再点 {0} 次", "平均 {1} ms · 再点 {0} 次", TapCalibration.MIN_SAMPLES - count, mean)
                    : L.N("平均 {1} ms · ±{2} · {0} 次", "平均 {1} ms · ±{2} · {0} 次", count, mean,
                        _taps.SpreadMs.ToString("0.0", CultureInfo.InvariantCulture));
            }

            bool ready = _taps.CanSuggest;
            _apply.interactable = ready;
            _applyFill.color = ready ? _accent : (Color32)LibraryTheme.Colors.Control;
            _applyLabel.color = ready ? LibraryTheme.Colors.TextOnAccent : LibraryTheme.Colors.TextMuted;
        }

        private static string Milliseconds(float value) =>
            Mathf.RoundToInt(value).ToString("+0;-0;0", CultureInfo.InvariantCulture) + " ms";
    }
}
