using System;
using OpenSekai.Shared.Settings;
using Sekai;
using Sekai.Live;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed class CompanionOptions : IDisposable
    {
        private readonly LibraryModal _modal;
        private readonly RectTransform _root;
        private readonly LibrarySettingRows _rows = new();
        private readonly LiveSettingData _settings;
        private readonly Action _changed;
        private RectTransform _companionPreviewMarker;
        private RectTransform _companionPreviewLane;
        private static float RightColumn => (1360f - LibraryTheme.Layout.MODAL_PADDING * 2f + 40f) / 2;
        internal bool IsOpen => _modal.IsOpen;

        internal CompanionOptions(Transform parent, Action changed)
        {
            _changed = changed;
            _settings = LiveSettingsStore.Shared.Load();
            _root = LibraryUi.CreateRect("CompanionSettings", parent);
            LibraryUi.Stretch(_root);
            _modal = new LibraryModal(_root, new Vector2(1360, 760), "伙伴设置", Close);
            var content = LibrarySettingsPanel.ScrollBody(_modal.Body, out _);
            BuildCompanionPage(content);
            _modal.Close();
        }

        internal void Open()
        {
            _rows.Refresh();
            RefreshCompanionPreview();
            _modal.Open();
        }

        internal void Close()
        {
            if (!IsOpen) return;
            _modal.Close();
            _changed?.Invoke();
        }

        private static string Percent(float value) => Mathf.RoundToInt(value * 100f) + "%";
        private void SaveSettings() => LiveSettingsStore.Shared.Save(_settings);

        public void Dispose()
        {
            _rows.Dispose();
            _modal.Dispose();
            if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
        }

        private static readonly Rect _companionPreviewFrame = new Rect(0f, 0f, 450f, 300f);
        private static readonly Vector2 _companionPreviewJudge = new Vector2(343f, 81f);
        private static readonly Vector2 _companionPreviewLaneTop = new Vector2(225f, 260f);

        private void BuildCompanionPage(RectTransform content)
        {
            var voice = _rows.AddSection(content, "伙伴语音", 2, 0f, RightColumn, 0f);
            _rows.AddSwitch(voice, "播放语音", () => _settings.CompanionVoiceEnabled,
                value => { _settings.CompanionVoiceEnabled = value; SaveSettings(); });
            _rows.AddStepper(voice, "语音音量", () => _settings.CompanionVoiceVolume,
                value => { _settings.CompanionVoiceVolume = value; SaveSettings(); },
                0f, 1f, .1f, "0.0", Percent);

            float layoutTop = LibrarySettingRows.SectionHeight(2) + LibraryTheme.Layout.SECTION_GAP;
            var layout = _rows.AddSection(content, "角色布局", 4, 0f, RightColumn, layoutTop);
            _rows.AddStepper(layout, "大小", () => _settings.CompanionScale,
                value => { _settings.CompanionScale = value; SaveSettings(); RefreshCompanionPreview(); },
                LiveSettingData.MIN_COMPANION_SCALE, LiveSettingData.MAX_COMPANION_SCALE, .1f, "0.0", Percent);
            _rows.AddStepper(layout, "左右位置", () => _settings.CompanionPositionX,
                value => { _settings.CompanionPositionX = value; SaveSettings(); RefreshCompanionPreview(); },
                0f, 1f, .05f, "0.00", Percent);
            _rows.AddStepper(layout, "上下位置", () => _settings.CompanionPositionY,
                value => { _settings.CompanionPositionY = value; SaveSettings(); RefreshCompanionPreview(); },
                0f, 1f, .05f, "0.00", Percent);
            _rows.AddSegmented(layout, "显示层级", new[] { "谱面后", "谱面前" }, () => (int)_settings.CompanionLayer,
                index => { _settings.CompanionLayer = (LiveSettingData.CompanionLayerType)index; SaveSettings(); RefreshCompanionPreview(); },
                segmentWidth: 112f);

            var preview = _rows.AddSection(content, "布局示意 · 3:2 横屏", 0, RightColumn, 0f, 0f);
            RectTransform block = preview.AddBlock("CompanionPreview", 350f);
            Image screen = LibraryWidgets.Panel("Screen", block, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Ground);
            LibraryWidgets.Place(screen.rectTransform, new Vector2(.5f, .5f), new Vector2(.5f, .5f),
                Vector2.zero, _companionPreviewFrame.size);
            LibraryWidgets.Outline(screen, LibraryTheme.Radius.ROW);

            _companionPreviewLane = LibraryUi.CreateRect("PreviewLane", screen.transform);
            LibraryUi.Stretch(_companionPreviewLane);
            Vector2 judgeLeft = new Vector2(_companionPreviewFrame.width - _companionPreviewJudge.x, _companionPreviewJudge.y);
            DrawCompanionPreviewLine(_companionPreviewLane, judgeLeft, _companionPreviewLaneTop);
            DrawCompanionPreviewLine(_companionPreviewLane, _companionPreviewJudge, _companionPreviewLaneTop);
            DrawCompanionPreviewLine(_companionPreviewLane, judgeLeft, _companionPreviewJudge);
            var note = LibraryWidgets.Panel("PreviewNote", _companionPreviewLane, 5f, LibraryTheme.Colors.TextMuted);
            note.raycastTarget = false;
            LibraryWidgets.Place(note.rectTransform, Vector2.zero, new Vector2(.5f, .5f),
                new Vector2(_companionPreviewFrame.center.x, 150f), new Vector2(64f, 12f));
            Image marker = LibraryWidgets.Panel("CompanionMarker", screen.transform, LibraryTheme.Radius.ROW, LibraryTheme.Colors.ControlActive);
            _companionPreviewMarker = marker.rectTransform;
            var label = LibraryWidgets.Label("Label", marker.transform, "角色", 19f, LibraryTheme.Colors.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Center);
            LibraryUi.Stretch(label.rectTransform);
            label.raycastTarget = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = 9f;
            label.fontSizeMax = 19f;
            screen.raycastTarget = true;
            screen.gameObject.AddComponent<CompanionPreviewDrag>()
                .Bind(screen.rectTransform, MoveCompanionPreview, SaveSettings);
            var hint = LibraryWidgets.Label("DragHint", content, "拖动预览框内的角色调整位置", 19f,
                LibraryTheme.Colors.TextMuted, alignment: TextAlignmentOptions.Center);
            LibraryWidgets.TopStrip(hint.rectTransform, RightColumn, 0f, 397f, 32f);
            var display = _rows.AddSection(content, "角色显示 · 下次开局生效", 1, RightColumn, 0f, 431f);
            _rows.AddSegmented(display, "画质", new[] { "自动", "高质量", "轻量" },
                () => (int)_settings.CompanionDisplay,
                index => { _settings.CompanionDisplay = (LiveSettingData.CompanionDisplayType)index; SaveSettings(); },
                segmentWidth: 91f);
            var displayHint = LibraryWidgets.Label("DisplayHint", content, "高质量优先使用模型，轻量使用静态图", 18f,
                LibraryTheme.Colors.TextMuted, alignment: TextAlignmentOptions.Center);
            float hintTop = 431f + LibrarySettingRows.SectionHeight(1);
            LibraryWidgets.TopStrip(displayHint.rectTransform, RightColumn, 0f, hintTop, 30f);
            float top = Mathf.Max(hintTop + 40f, layoutTop + LibrarySettingRows.SectionHeight(4));
            var scenes = _rows.AddSection(content, "场景显示 · 首页由伙伴中心设置常驻", 3, 0f, RightColumn, top);
            var sound = _rows.AddSection(content, "场景语音 · 受总开关控制", 4, RightColumn, 0f, top);
            _rows.AddSwitch(scenes, "局内", () => _settings.CompanionLiveVisible, value => { _settings.CompanionLiveVisible = value; SaveSettings(); });
            _rows.AddSwitch(scenes, "练习", () => _settings.CompanionPracticeVisible, value => { _settings.CompanionPracticeVisible = value; SaveSettings(); });
            _rows.AddSwitch(scenes, "结算", () => _settings.CompanionResultVisible, value => { _settings.CompanionResultVisible = value; SaveSettings(); });
            _rows.AddSwitch(sound, "首页", () => _settings.CompanionHomeVoice, value => { _settings.CompanionHomeVoice = value; SaveSettings(); });
            _rows.AddSwitch(sound, "局内", () => _settings.CompanionLiveVoice, value => { _settings.CompanionLiveVoice = value; SaveSettings(); });
            _rows.AddSwitch(sound, "练习", () => _settings.CompanionPracticeVoice, value => { _settings.CompanionPracticeVoice = value; SaveSettings(); });
            _rows.AddSwitch(sound, "结算", () => _settings.CompanionResultVoice, value => { _settings.CompanionResultVoice = value; SaveSettings(); });
            content.sizeDelta = new Vector2(0f, top + LibrarySettingRows.SectionHeight(4) + 8f);
        }

        private void MoveCompanionPreview(Vector2 center)
        {
            Vector2 position = LiveCompanionLayout.PositionAt(_companionPreviewFrame, _companionPreviewMarker.sizeDelta, center);
            _settings.CompanionPositionX = position.x;
            _settings.CompanionPositionY = position.y;
            RefreshCompanionPreview();
            _rows.Refresh();
        }

        private static void DrawCompanionPreviewLine(RectTransform screen, Vector2 from, Vector2 to)
        {
            Image line = LibraryUi.CreateImage("Lane", screen, LibraryTheme.Colors.ControlActive);
            line.raycastTarget = false;
            Vector2 delta = to - from;
            LibraryWidgets.Place(line.rectTransform, Vector2.zero, new Vector2(0f, .5f), from, new Vector2(delta.magnitude, 2f));
            line.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
        }

        private void RefreshCompanionPreview()
        {
            Rect frame = LiveCompanionLayout.Frame(_companionPreviewFrame, new Vector2(.9f, 1f), _settings);
            LibraryWidgets.Place(_companionPreviewMarker, Vector2.zero, Vector2.zero, frame.position, frame.size);
            if (_settings.CompanionLayer == LiveSettingData.CompanionLayerType.InFrontOfLane)
                _companionPreviewMarker.SetAsLastSibling();
            else
                _companionPreviewLane.SetAsLastSibling();
        }

    }
}
