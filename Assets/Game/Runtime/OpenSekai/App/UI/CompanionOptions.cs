using System;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Settings;
using Sekai;
using Sekai.Live;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using OpenSekai.Shared.Localization;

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
            _modal = new LibraryModal(_root, new Vector2(1360, 760), L.T("伙伴设置"), Close);
            var content = LibrarySettingsPanel.ScrollBody(_modal.Body, out _);
            BuildCompanionPage(content);
            _modal.Close();
        }

        internal void Open()
        {
            _rows.Refresh();
            RefreshCompanionPreview();
            _modal.Open();
            LoadPortrait(++_generation).Forget();
        }

        internal void Close()
        {
            if (!IsOpen) return;
            _modal.Close();
            ReleasePortrait();
            _changed?.Invoke();
        }

        private static string Percent(float value) => Mathf.RoundToInt(value * 100f) + "%";
        private void SaveSettings() => LiveSettingsStore.Shared.Save(_settings);

        public void Dispose()
        {
            ReleasePortrait();
            _rows.Dispose();
            _modal.Dispose();
            if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
        }

        private Rect _companionPreviewFrame;
        private Vector2 _artSize = new(.9f, 1f);
        private RawImage _art;
        private Image _placeholder;
        private TextMeshProUGUI _hint;
        private int _generation;

        private void ReleasePortrait()
        {
            ++_generation;
            if (_art == null) return;
            if (_art.texture != null) UnityEngine.Object.Destroy(_art.texture);
            _art.texture = null;
            _art.enabled = false;
            _placeholder.enabled = true;
            _placeholder.transform.GetChild(0).gameObject.SetActive(true);
            _artSize = new Vector2(.9f, 1f);
        }

        private async UniTaskVoid LoadPortrait(int generation)
        {
            try
            {
                var store = await MaterialPackStore.OpenSharedAsync();
                if (generation != _generation) return;
                var idle = store.Bind(store.List().ActiveConfiguration()).Hud
                    .FirstOrDefault(x => x.Slot == MaterialHudSlots.COMPANION_IDLE && x.Source != null);
                if (idle == null) return;
                var bytes = await Task.Run(() => MaterialPackArchive.ReadVerified(idle.Path, idle.Media.Hash));
                if (generation != _generation) return;
                var texture = MaterialPackTexture.Decode(bytes, idle.Media.File);
                _art.texture = texture;
                var r = idle.Media.Rect;
                _artSize = new Vector2(r[2], r[3]);
                _art.uvRect = new Rect((float)r[0] / texture.width, (float)r[1] / texture.height,
                    _artSize.x / texture.width, _artSize.y / texture.height);
                _placeholder.enabled = false;
                _placeholder.transform.GetChild(0).gameObject.SetActive(false);
                _art.enabled = true;
                RefreshCompanionPreview();
            }
            catch (Exception error) { Debug.LogWarning("[Companion preview] " + error.Message); }
        }

        private void QuickPosition(int index)
        {
            if (index == 3)
            {
                _settings.CompanionScale = _settings.CompanionOpacity = 1f;
                _settings.CompanionMirror = false;
                _settings.CompanionLayer = LiveSettingData.CompanionLayerType.BehindLane;
                _settings.CompanionPositionX = LiveSettingData.DEFAULT_COMPANION_X;
                _settings.CompanionPositionY = LiveSettingData.DEFAULT_COMPANION_Y;
            }
            else
            {
                _settings.CompanionPositionX = index * .5f;
                _settings.CompanionPositionY = .5f;
            }
            SaveSettings();
            RefreshCompanionPreview();
            _rows.Refresh();
        }

        private void BuildCompanionPage(RectTransform content)
        {
            var voice = _rows.AddSection(content, L.T("伙伴语音"), 4, 0f, RightColumn, 0f);
            _rows.AddSwitch(voice, L.T("播放语音"), () => _settings.CompanionVoiceEnabled,
                value => { _settings.CompanionVoiceEnabled = value; SaveSettings(); });
            _rows.AddStepper(voice, L.T("语音音量"), () => _settings.CompanionVoiceVolume,
                value => { _settings.CompanionVoiceVolume = value; SaveSettings(); },
                0f, 1f, .1f, "0.0", Percent);

            _rows.AddSegmented(voice, L.T("局内互动"), new[] { L.T("安静"), L.T("自然"), L.T("活跃") },
                () => _settings.CompanionInteraction switch
                {
                    LiveSettingData.InteractionStyle.Quiet => 0, LiveSettingData.InteractionStyle.Active => 2, _ => 1
                },
                index =>
                {
                    _settings.CompanionInteraction = index switch
                    {
                        0 => LiveSettingData.InteractionStyle.Quiet, 2 => LiveSettingData.InteractionStyle.Active,
                        _ => LiveSettingData.InteractionStyle.Natural
                    };
                    SaveSettings();
                }, segmentWidth: 91f);

            _rows.AddSegmented(voice, L.T("语音字幕"), new[] { L.T("自动"), "ZH", "JA", "EN", L.T("关") },
                () => (int)_settings.CompanionSubtitles,
                index => { _settings.CompanionSubtitles = (LiveSettingData.SubtitleMode)index; SaveSettings(); },
                segmentWidth: 64f);

            float layoutTop = LibrarySettingRows.SectionHeight(4) + LibraryTheme.Layout.SECTION_GAP;
            var layout = _rows.AddSection(content, L.T("角色布局"), 6, 0f, RightColumn, layoutTop);
            _rows.AddStepper(layout, L.T("大小"), () => _settings.CompanionScale,
                value => { _settings.CompanionScale = value; SaveSettings(); RefreshCompanionPreview(); },
                LiveSettingData.MIN_COMPANION_SCALE, LiveSettingData.MAX_COMPANION_SCALE, .1f, "0.0", Percent);
            _rows.AddStepper(layout, L.T("左右位置"), () => _settings.CompanionPositionX,
                value => { _settings.CompanionPositionX = value; SaveSettings(); RefreshCompanionPreview(); },
                0f, 1f, .05f, "0.00", Percent);
            _rows.AddStepper(layout, L.T("上下位置"), () => _settings.CompanionPositionY,
                value => { _settings.CompanionPositionY = value; SaveSettings(); RefreshCompanionPreview(); },
                0f, 1f, .05f, "0.00", Percent);
            _rows.AddSegmented(layout, L.T("显示层级"), new[] { L.T("谱面后"), L.T("谱面前") }, () => (int)_settings.CompanionLayer,
                index => { _settings.CompanionLayer = (LiveSettingData.CompanionLayerType)index; SaveSettings(); RefreshCompanionPreview(); },
                segmentWidth: 112f);

            _rows.AddSwitch(layout, L.T("左右镜像"), () => _settings.CompanionMirror,
                value => { _settings.CompanionMirror = value; SaveSettings(); RefreshCompanionPreview(); });
            _rows.AddStepper(layout, L.T("不透明度"), () => _settings.CompanionOpacity,
                value => { _settings.CompanionOpacity = value; SaveSettings(); RefreshCompanionPreview(); },
                .1f, 1f, .1f, "0.0", Percent);
            var safe = Screen.safeArea;
            float ratio = safe.height > 0 && safe.width > 0 ? safe.width / safe.height : 16f / 9f;
            float width = Mathf.Min(548f, 300f * ratio);
            _companionPreviewFrame = new Rect(0, 0, width, width / ratio);
            Vector2 judge = new(width * .76f, width / ratio * .27f);
            Vector2 laneTop = new(width * .5f, width / ratio * .87f);
            var preview = _rows.AddSection(content, L.T("布局示意 · 设备安全区"), 0, RightColumn, 0f, 0f);
            RectTransform block = preview.AddBlock("CompanionPreview", 350f);
            Image screen = LibraryWidgets.Panel("Screen", block, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Ground);
            LibraryWidgets.Place(screen.rectTransform, new Vector2(.5f, .5f), new Vector2(.5f, .5f),
                Vector2.zero, _companionPreviewFrame.size);
            LibraryWidgets.Outline(screen, LibraryTheme.Radius.ROW);

            _companionPreviewLane = LibraryUi.CreateRect("PreviewLane", screen.transform);
            LibraryUi.Stretch(_companionPreviewLane);
            Vector2 judgeLeft = new Vector2(_companionPreviewFrame.width - judge.x, judge.y);
            DrawCompanionPreviewLine(_companionPreviewLane, judgeLeft, laneTop);
            DrawCompanionPreviewLine(_companionPreviewLane, judge, laneTop);
            DrawCompanionPreviewLine(_companionPreviewLane, judgeLeft, judge);
            var note = LibraryWidgets.Panel("PreviewNote", _companionPreviewLane, 5f, LibraryTheme.Colors.TextMuted);
            note.raycastTarget = false;
            LibraryWidgets.Place(note.rectTransform, Vector2.zero, new Vector2(.5f, .5f),
                new Vector2(_companionPreviewFrame.center.x, _companionPreviewFrame.center.y), new Vector2(64f, 12f));
            Image marker = LibraryWidgets.Panel("CompanionMarker", screen.transform, LibraryTheme.Radius.ROW, LibraryTheme.Colors.ControlActive);
            _companionPreviewMarker = marker.rectTransform;
            var label = LibraryWidgets.Label("Label", marker.transform, L.T("角色"), 19f, LibraryTheme.Colors.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Center);
            LibraryUi.Stretch(label.rectTransform);
            label.raycastTarget = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = 9f;
            label.fontSizeMax = 19f;
            _placeholder = marker;
            _art = LibraryUi.CreateRect("ActiveOutfit", marker.transform).gameObject.AddComponent<RawImage>();
            LibraryUi.Stretch(_art.rectTransform);
            _art.raycastTarget = _art.enabled = false;
            screen.raycastTarget = true;
            screen.gameObject.AddComponent<CompanionPreviewDrag>()
                .Bind(screen.rectTransform, MoveCompanionPreview, SaveSettings, factor =>
                {
                    _settings.CompanionScale *= factor;
                    RefreshCompanionPreview();
                    _rows.Refresh();
                });
            _hint = LibraryWidgets.Label("DragHint", content, "", 19f,
                LibraryTheme.Colors.TextMuted, alignment: TextAlignmentOptions.Center);
            LibraryWidgets.TopStrip(_hint.rectTransform, RightColumn, 0f, 397f, 32f);
            string[] positions = { L.T("靠左"), L.T("居中"), L.T("靠右"), L.T("重置布局") };
            for (int i = 0; i < positions.Length; ++i)
            {
                int index = i;
                var button = LibraryWidgets.PillButton("Position" + i, content, positions[i], () => QuickPosition(index),
                    122, 44, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 19);
                LibraryWidgets.Place((RectTransform)button.transform, Vector2.up, Vector2.up,
                    new Vector2(RightColumn + 24 + 136 * i, -440), new Vector2(122, 44));
            }
            var display = _rows.AddSection(content, L.T("角色显示 · 下次开局生效"), 1, RightColumn, 0f, 500f);
            _rows.AddSegmented(display, L.T("画质"), new[] { L.T("自动"), L.T("高质量"), L.T("轻量") },
                () => (int)_settings.CompanionDisplay,
                index => { _settings.CompanionDisplay = (LiveSettingData.CompanionDisplayType)index; SaveSettings(); },
                segmentWidth: 91f);
            var displayHint = LibraryWidgets.Label("DisplayHint", content, L.T("轻量降低预览分辨率，仍使用 Live2D"), 18f,
                LibraryTheme.Colors.TextMuted, alignment: TextAlignmentOptions.Center);
            float hintTop = 500f + LibrarySettingRows.SectionHeight(1);
            LibraryWidgets.TopStrip(displayHint.rectTransform, RightColumn, 0f, hintTop, 30f);
            float top = Mathf.Max(hintTop + 40f, layoutTop + LibrarySettingRows.SectionHeight(6));
            var scenes = _rows.AddSection(content, L.T("场景显示 · 首页由伙伴中心设置常驻"), 3, 0f, RightColumn, top);
            var sound = _rows.AddSection(content, L.T("场景语音 · 受总开关控制"), 4, RightColumn, 0f, top);
            _rows.AddSwitch(scenes, L.T("局内"), () => _settings.CompanionLiveVisible, value => { _settings.CompanionLiveVisible = value; SaveSettings(); });
            _rows.AddSwitch(scenes, L.T("练习"), () => _settings.CompanionPracticeVisible, value => { _settings.CompanionPracticeVisible = value; SaveSettings(); });
            _rows.AddSwitch(scenes, L.T("结算"), () => _settings.CompanionResultVisible, value => { _settings.CompanionResultVisible = value; SaveSettings(); });
            _rows.AddSwitch(sound, L.T("首页"), () => _settings.CompanionHomeVoice, value => { _settings.CompanionHomeVoice = value; SaveSettings(); });
            _rows.AddSwitch(sound, L.T("局内"), () => _settings.CompanionLiveVoice, value => { _settings.CompanionLiveVoice = value; SaveSettings(); });
            _rows.AddSwitch(sound, L.T("练习"), () => _settings.CompanionPracticeVoice, value => { _settings.CompanionPracticeVoice = value; SaveSettings(); });
            _rows.AddSwitch(sound, L.T("结算"), () => _settings.CompanionResultVoice, value => { _settings.CompanionResultVoice = value; SaveSettings(); });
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
            Rect frame = LiveCompanionLayout.Frame(_companionPreviewFrame, _artSize, _settings);
            _art.color = new Color(1, 1, 1, _settings.CompanionOpacity);
            _art.rectTransform.localScale = new Vector3(_settings.CompanionMirror ? -1 : 1, 1, 1);
            var judgeZone = new Rect(_companionPreviewFrame.width * .24f, _companionPreviewFrame.height * .22f,
                _companionPreviewFrame.width * .52f, _companionPreviewFrame.height * .1f);
            _hint.text = frame.Overlaps(judgeZone) && _settings.CompanionLayer == LiveSettingData.CompanionLayerType.InFrontOfLane
                ? L.T("可能遮挡判定线，可移向两侧或切到谱面后") : L.T("单指拖动位置 · 双指调整大小");
            LibraryWidgets.Place(_companionPreviewMarker, Vector2.zero, Vector2.zero, frame.position, frame.size);
            if (_settings.CompanionLayer == LiveSettingData.CompanionLayerType.InFrontOfLane)
                _companionPreviewMarker.SetAsLastSibling();
            else
                _companionPreviewLane.SetAsLastSibling();
        }

    }
}
