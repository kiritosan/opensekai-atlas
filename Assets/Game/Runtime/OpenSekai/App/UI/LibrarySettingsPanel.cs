using System;
using System.Collections.Generic;
using OpenSekai.App.Library;
using CP;
using LitMotion;
using LitMotion.Extensions;
using Sekai;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.Diagnostics;
using OpenSekai.Shared.Settings;
using OpenSekai.Shared.Live.Simulation;
using Sekai.Live;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Settings card of the player library, in the page's look. The tabs in its header split the
    /// options by module (游玩, 判定, 画面, 声音, 开发). The 开发 page includes local logs and a
    /// 追踪选项 sub-page for the trace categories. It edits the existing settings objects (<see cref="LiveSettingData"/> /
    /// <see cref="ApplicationLocalSettings"/>) so nothing about the stored format changes, and
    /// never touches editor-only preferences.
    /// </summary>
    public sealed class LibrarySettingsPanel : MonoBehaviour
    {
        /// <summary>The tabs of the settings card, in the order they are shown.</summary>
        internal enum SettingsTab
        {
            Gameplay,
            Timing,
            Display,
            Sound,
            Companion,
            Developer
        }

        private const float CARD_WIDTH = 1360f;
        private const float CARD_HEIGHT = 700f;
        private const float TAB_WIDTH = 140f;
        private const float TAB_HEIGHT = 56f;
        private const float COLUMN_GAP = 40f;
        private const float FOOTER_HEIGHT = 44f;

        private static readonly string[] _tabLabels = { "游玩", "判定", "画面", "声音", "陪玩", "开发" };
        // The card reopens on the tab the player last used, whichever page it is opened from.
        private static SettingsTab _lastTab;

        private static readonly string[] _judgeTimingLabels = { "触摸时刻", "下一帧(旧式)" };
        private static readonly string[] _pressMatchingLabels = { "按时间顺序", "同帧候选(旧式)" };

        private static readonly LiveTraceCategory[] _inputCategories =
        {
            LiveTraceCategory.RawTouch, LiveTraceCategory.Press, LiveTraceCategory.Resident,
            LiveTraceCategory.Release
        };
        private static readonly string[] _inputCategoryLabels = { "原始触摸（高频）", "按下事件", "常驻通道（高频）", "抬起事件" };
        private static readonly LiveTraceCategory[] _viewCategories =
        {
            LiveTraceCategory.Hold, LiveTraceCategory.Tail, LiveTraceCategory.Swipe, LiveTraceCategory.Pool,
            LiveTraceCategory.View, LiveTraceCategory.Frame
        };
        private static readonly string[] _viewCategoryLabels = { "长条持握", "长条尾键", "划动", "对象回收", "画面表现", "画面逐帧（高频）" };

        private LiveSettingData _settings;
        private ApplicationLocalSettings _localSettings;
        private Action _onChanged;
        private PlayerProfileStore _profile;
        private Action _onRedeemed;
        private TMP_InputField _debugCode;
        private UiToast _debugToast;

        private LibraryModal _modal;
        private LibraryModal _timingHelp;
        private TimingPreviewPanel _timingPreview;
        private RectTransform _timingPreviewRoot;
        private IEnumerator<object> _timingPreviewBuild;
        private int _timingPreviewFrame = -1;
        private bool _timingPreviewWanted;
        private LocalLogPanel _logs;
        private TextMeshProUGUI _timingDescription;
        private readonly LibrarySettingRows[] _tabRows = new LibrarySettingRows[_tabLabels.Length];
        private LibrarySettingRows _rows => _tabRows[(int)_tab];
        private Color32 _accent = LibraryTheme.Colors.DefaultAccent;
        private LibrarySettingRows.Section _developerSection;
        private RectTransform _developerContent;
        private RectTransform _developerControls;
        private GameObject _traceLink;
        private GameObject _tracePanel;
        private readonly GameObject[] _pages = new GameObject[_tabLabels.Length];
        private RectTransform _overlay;
        private readonly ScrollRect[] _scrolls = new ScrollRect[_tabLabels.Length];
        private readonly List<TextMeshProUGUI> _tabTexts = new List<TextMeshProUGUI>();
        private RectTransform _tabHighlight;
        private MotionHandle _tabMotion;
        private SettingsTab _tab;

        public static LibrarySettingsPanel Create(Transform parent, Action onChanged, PlayerProfileStore profile = null, Action onRedeemed = null)
        {
            RectTransform root = LibraryUi.CreateRect("SettingsPanel", parent);
            LibraryUi.Stretch(root);
            LibrarySettingsPanel panel = root.gameObject.AddComponent<LibrarySettingsPanel>();
            panel._onChanged = onChanged;
            panel._profile = profile;
            panel._onRedeemed = onRedeemed;
            panel.Build();
            panel.Hide();
            return panel;
        }

        public void Show()
        {
            _debugCode?.SetTextWithoutNotify(string.Empty);
            _debugToast?.Hide();
            using (FrameSpans.Measure("settings.load"))
            {
                _settings = LiveSettingsStore.Shared.Load();
                _localSettings = ApplicationLocalSettings.LoadFromStorage();
            }
            if (_localSettings.LiveVolume == null)
            {
                _localSettings.LiveVolume = _localSettings.SetupLiveVolume();
            }

            if (_tracePanel != null) _tracePanel.SetActive(false);
            SelectTab(_lastTab);
            _modal.Open();
        }

        public void Hide()
        {
            if (_tracePanel != null) _tracePanel.SetActive(false);
            _timingHelp?.Close();
            _timingPreviewWanted = false;
            _timingPreview?.Cancel();
            _modal.Close();
        }

        internal bool IsOpen => _modal != null && _modal.IsOpen;

        internal SettingsTab CurrentTab => _tab;

        private RectTransform _companionPreviewMarker;
        private RectTransform _companionPreviewLane;
        private int _refreshLogsFrame = -1;

        private void Update()
        {
            AdvanceTimingPreview();
            if (_refreshLogsFrame < 0 || Time.frameCount == _refreshLogsFrame) return;
            _refreshLogsFrame = -1;
            if (_tab == SettingsTab.Developer && IsOpen)
            {
                using (FrameSpans.Measure("settings.logs")) _logs.Refresh();
            }
        }

        /// <summary>Shows one tab's page, scrolled to its top.</summary>
        internal void SelectTab(SettingsTab tab, bool animate = false)
        {
            _tab = tab;
            _lastTab = tab;
            int index = (int)tab;
            if (_pages[index] == null)
            {
                _tabRows[index] = new LibrarySettingRows();
                _rows.SetAccent(_accent);
                using (FrameSpans.Measure("settings.build", tab.ToString())) BuildPage(tab);
            }
            for (int i = 0; i < _pages.Length; i++)
            {
                bool current = i == index;
                _pages[i]?.SetActive(current);
                _tabTexts[i].color = current ? LibraryTheme.Colors.TextOnAccent : LibraryTheme.Colors.TextSecondary;
                LibraryUi.ApplyCjkTextStyle(_tabTexts[i], current ? FontStyles.Bold : FontStyles.Normal);
            }

            _scrolls[index].verticalNormalizedPosition = 1f;
            // Sizes on disk change behind the card's back, so the page reads them each time it is shown.
            if (tab == SettingsTab.Developer)
            {
                using (FrameSpans.Measure("settings.devRefresh")) RefreshTraceLink();
                // The log sizes are read from disk (~11 ms on a Dimensity 8100): in play, the frame after the
                // page shows, so building the page and reading them do not share one frame.
                if (Application.isPlaying) _refreshLogsFrame = Time.frameCount;
                else _logs.Refresh();
            }
            using (FrameSpans.Measure("settings.rows")) if (_settings != null) _rows.Refresh();
            if (tab == SettingsTab.Companion) RefreshCompanionPreview();
            float x = 4f + TAB_WIDTH * index;
            _tabMotion.TryCancel();
            if (animate)
            {
                _tabMotion = LMotion.Create(_tabHighlight.anchoredPosition.x, x, LibraryTheme.Motion.STANDARD)
                    .WithEase(LibraryTheme.Motion.ENTER_EASE)
                    .BindToAnchoredPositionX(_tabHighlight);
            }
            else
            {
                _tabHighlight.anchoredPosition = new Vector2(x, 0f);
            }
        }

        /// <summary>The Android back key: leaves the trace page first, then closes the panel.</summary>
        internal void Back()
        {
            if (_timingPreview?.IsOpen == true)
            {
                _timingPreview.Back();
                UiSound.Play(UiCue.Back);
                return;
            }

            if (_timingHelp?.IsOpen == true)
            {
                _timingHelp.Close();
                UiSound.Play(UiCue.Back);
                return;
            }

            if (_tracePanel != null && _tracePanel.activeSelf)
            {
                CloseTrace();
                UiSound.Play(UiCue.Back);
                return;
            }

            Hide();
            UiSound.Play(UiCue.Close);
        }

        /// <summary>Color of switches and the current choice; follows the selected jacket.</summary>
        internal void SetAccent(Color32 accent)
        {
            _accent = accent;
            foreach (var rows in _tabRows) rows?.SetAccent(accent);
            _timingPreview?.SetAccent(accent);
        }

        private void OnDestroy()
        {
            _tabMotion.TryCancel();
            _debugToast?.Dispose();
            _timingPreview?.Dispose();
            if (_timingPreviewRoot != null) Destroy(_timingPreviewRoot.gameObject);
            _timingHelp?.Dispose();
            _modal?.Dispose();
            foreach (var rows in _tabRows) rows?.Dispose();
        }

        private void Build()
        {
            var root = (RectTransform)transform;
            _modal = new LibraryModal(root, new Vector2(CARD_WIDTH, CARD_HEIGHT), "设置", Hide);
            BuildTabs(_modal.Card);

            // Dropdown lists draw above the card, so they get their own layer on top of it.
            _overlay = LibraryUi.CreateRect("Overlay", root);
            LibraryUi.Stretch(_overlay);
        }

        private void BuildPage(SettingsTab tab)
        {
            RectTransform content = AddPage(tab);
            switch (tab)
            {
                case SettingsTab.Gameplay: BuildGameplayPage(content); break;
                case SettingsTab.Timing: BuildTimingPage(content); break;
                case SettingsTab.Display: BuildDisplayPage(content, _overlay); break;
                case SettingsTab.Sound: BuildSoundPage(content); break;
                case SettingsTab.Companion: BuildCompanionPage(content); break;
                case SettingsTab.Developer: BuildDeveloperPage(content, (RectTransform)transform); break;
            }
        }

        private void BuildTimingHelp()
        {
            var root = (RectTransform)transform;
            RectTransform helpRoot = LibraryUi.CreateRect("TimingHelp", root);
            LibraryUi.Stretch(helpRoot);
            _timingHelp = new LibraryModal(helpRoot, new Vector2(760f, 420f), string.Empty, () => _timingHelp.Close());
            _timingDescription = LibraryWidgets.Label("Description", _timingHelp.Body, string.Empty, 24f,
                LibraryTheme.Colors.TextPrimary, alignment: TextAlignmentOptions.TopLeft);
            _timingDescription.textWrappingMode = TextWrappingModes.Normal;
            LibraryUi.Stretch(_timingDescription.rectTransform);
            _timingHelp.Close();
        }

        /// <summary>The tab strip, centered in the card's header between the title and the close button.</summary>
        private void BuildTabs(RectTransform card)
        {
            RectTransform bar = LibraryUi.CreateRect("Tabs", card);
            LibraryWidgets.Place(bar, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -LibraryTheme.Layout.MODAL_HEADER_HEIGHT * 0.5f),
                new Vector2(TAB_WIDTH * _tabLabels.Length + 8f, TAB_HEIGHT));
            Image track = LibraryWidgets.Panel("Track", bar, LibraryTheme.Radius.Pill(TAB_HEIGHT), LibraryTheme.Colors.Control);
            LibraryUi.Stretch(track.rectTransform);
            LibraryWidgets.Outline(track, TAB_HEIGHT * 0.5f);

            float inner = TAB_HEIGHT - 8f;
            Vector2 left = new Vector2(0f, 0.5f);
            Image highlight = LibraryWidgets.Panel("Selected", bar, LibraryTheme.Radius.Pill(inner), LibraryTheme.Colors.TextPrimary);
            _tabHighlight = highlight.rectTransform;
            LibraryWidgets.Place(_tabHighlight, left, left, new Vector2(4f, 0f), new Vector2(TAB_WIDTH, inner));

            for (int i = 0; i < _tabLabels.Length; i++)
            {
                var tab = (SettingsTab)i;
                Image hit = LibraryUi.CreateImage("Tab-" + _tabLabels[i], bar, new Color32(0, 0, 0, 0));
                LibraryWidgets.Place(hit.rectTransform, left, left, new Vector2(4f + TAB_WIDTH * i, 0f), new Vector2(TAB_WIDTH, inner));
                Button button = hit.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.targetGraphic = hit;
                button.onClick.AddListener(() =>
                {
                    if (_tab == tab)
                    {
                        return;
                    }

                    SelectTab(tab, true);
                    UiSound.Play(UiCue.Select);
                });
                TextMeshProUGUI text = LibraryWidgets.Label(
                    "Label", hit.transform, _tabLabels[i], 22f, LibraryTheme.Colors.TextSecondary,
                    FontStyles.Normal, TextAlignmentOptions.Center);
                LibraryUi.Stretch(text.rectTransform);
                _tabTexts.Add(text);
            }
        }

        /// <summary>A tab's page: a scroll view filling the card's body; returns its content.</summary>
        private RectTransform AddPage(SettingsTab tab)
        {
            RectTransform page = LibraryUi.CreateRect("Page-" + tab, _modal.Body);
            LibraryUi.Stretch(page);
            RectTransform content = ScrollBody(page, out ScrollRect scroll);
            _pages[(int)tab] = page.gameObject;
            _scrolls[(int)tab] = scroll;
            return content;
        }

        /// <summary>Left edge of the right column, which is also the left column's right inset.</summary>
        private static float RightColumn => (CARD_WIDTH - LibraryTheme.Layout.MODAL_PADDING * 2f + COLUMN_GAP) * 0.5f;

        private static void SetContentRows(RectTransform content, int leftRows, int rightRows)
        {
            content.sizeDelta = new Vector2(0f, LibrarySettingRows.SectionHeight(Mathf.Max(leftRows, rightRows)) + 8f);
        }

        private void BuildGameplayPage(RectTransform content)
        {
            LibrarySettingRows.Section notes = _rows.AddSection(content, "音符", 3, 0f, RightColumn, 0f);
            _rows.AddStepper(notes, "长条条身不透明度",
                () => _settings.LongNoteBodyOpacity,
                value => { _settings.LongNoteBodyOpacity = value; SaveSettings(); },
                0f, 1f, 0.1f, "0.0", Percent);
            _rows.AddStepper(notes, "引导线不透明度",
                () => _settings.GuideOpacity,
                value => { _settings.GuideOpacity = value; SaveSettings(); },
                0f, 1f, 0.1f, "0.0", Percent);
            _rows.AddSwitch(notes, "同时线",
                () => _settings.UseSimultaneousPushingLine,
                value => { _settings.UseSimultaneousPushingLine = value; SaveSettings(); });

            LibrarySettingRows.Section feedback = _rows.AddSection(content, "判定与分数显示", 5, RightColumn, 0f, 0f);
            _rows.AddSwitch(feedback, "显示准度条",
                () => _settings.ShowAccuracyBar,
                value => { _settings.ShowAccuracyBar = value; SaveSettings(); });
            _rows.AddStepper(feedback, "准度条高度",
                () => Mathf.Clamp01(_settings.AccuracyBarHeight),
                value => { _settings.AccuracyBarHeight = value; SaveSettings(); },
                0f, 1f, 0.05f, "0.00", Percent);
            _rows.AddSwitch(feedback, "显示 FAST / LATE",
                () => _settings.ShowFastLate,
                value => { _settings.ShowFastLate = value; SaveSettings(); });
            _rows.AddSwitch(feedback, "显示划键方向提示",
                () => _settings.ShowFlickMiss,
                value => { _settings.ShowFlickMiss = value; SaveSettings(); });
            _rows.AddSwitch(feedback, "减法分数",
                () => _settings.UseSubtractiveScore,
                value => { _settings.UseSubtractiveScore = value; SaveSettings(); });

            // The stage is scaled about the middle of the judgement line and moved in screen heights (LiveStageFrame).
            float stageTop = LibrarySettingRows.SectionHeight(3) + LibraryTheme.Layout.SECTION_GAP;
            LibrarySettingRows.Section stage = _rows.AddSection(content, "舞台", 3, 0f, RightColumn, stageTop);
            _rows.AddStepper(stage, "舞台大小",
                () => _settings.StageScale,
                value => { _settings.StageScale = value; SaveSettings(); },
                LiveSettingData.MIN_STAGE_SCALE, LiveSettingData.MAX_STAGE_SCALE, 0.05f, "0.00", Percent);
            _rows.AddStepper(stage, "左右位置",
                () => _settings.StageOffsetX,
                value => { _settings.StageOffsetX = value; SaveSettings(); },
                -LiveSettingData.MAX_STAGE_OFFSET, LiveSettingData.MAX_STAGE_OFFSET, 0.01f, "0.00", SignedPercent);
            _rows.AddStepper(stage, "上下位置",
                () => _settings.StageOffsetY,
                value => { _settings.StageOffsetY = value; SaveSettings(); },
                -LiveSettingData.MAX_STAGE_OFFSET, LiveSettingData.MAX_STAGE_OFFSET, 0.01f, "0.00", SignedPercent);
            float left = stageTop + LibrarySettingRows.SectionHeight(3);
            content.sizeDelta = new Vector2(0f, Mathf.Max(left, LibrarySettingRows.SectionHeight(5)) + 8f);
        }

        private void BuildTimingPage(RectTransform content)
        {
            // The visual latency and judge offset are set in the preview card, beside the lane they move.
            LibrarySettingRows.Section latency = _rows.AddSection(content, "延迟校准", 2, 0f, RightColumn, 0f);
            AddTimingRow(latency, "音频延迟", TimingPreviewPanel.AUDIO_HELP,
                () => _settings.AudioLatencyMs,
                value => { _settings.AudioLatencyMs = TimingCompensation.ClampAudioLatency(value); SaveSettings(); });
            _rows.AddStepper(latency, "音符流速",
                () => _settings.NoteSpeed,
                value => { _settings.NoteSpeed = value; SaveSettings(); },
                0.5f, 12f, 0.1f, "0.0#");
            TimingPreviewEntry.Build(latency.AddBlock("TimingPreview", TimingPreviewEntry.HEIGHT), "通过预览进行详细设置", OpenTimingPreview);
            PrepareTimingPreview();

            LibrarySettingRows.Section rules = _rows.AddSection(content, "判定方式", 3, RightColumn, 0f, 0f);
            _rows.AddSegmented(rules, "判定时机", _judgeTimingLabels,
                () => _settings.UseLegacyJudgeTiming ? 1 : 0,
                index => { _settings.UseLegacyJudgeTiming = index == 1; SaveSettings(); }, 150f);
            // Legacy judge timing flattens timestamps, so it locks the old per-frame matching; the player's own
            // choice is kept and comes back when legacy timing is turned off.
            _rows.AddSegmented(rules, "多押分配", _pressMatchingLabels,
                () => _settings.UseLegacyJudgeTiming || _settings.UseFramePressMatching ? 1 : 0,
                index => { _settings.UseFramePressMatching = index == 1; SaveSettings(); }, 150f,
                locked: () => _settings.UseLegacyJudgeTiming);
            _rows.AddSwitch(rules, "同拍键面优先",
                () => _settings.PreferNoteFaceOnSameBeat,
                value => { _settings.PreferNoteFaceOnSameBeat = value; SaveSettings(); });
            float left = LibrarySettingRows.SectionHeight(2) + TimingPreviewEntry.HEIGHT;
            float top = LibrarySettingRows.SectionHeight(3) + LibraryTheme.Layout.SECTION_GAP;
            var devices = _rows.AddSection(content, "设备方案", 1, RightColumn, 0f, top);
            int slot = 0;
            float confirmUntil = -1;
            TextMeshProUGUI message = null;
            void UpdateLabel()
            {
                if (message == null) return;
                var profile = DeviceProfiles.Read(slot);
                message.text = profile == null ? "空槽 · 请保存当前设置" :
                    $"音频 {profile.Audio:0}  画面 {profile.Visual:0}  判定 {profile.Judge:0} ms";
            }
            _rows.AddSegmented(devices, "方案", DeviceProfiles.Names, () => slot,
                index => { slot = index; confirmUntil = -1; UpdateLabel(); }, 83f);
            var block = devices.AddBlock("DeviceActions", 116);
            message = LibraryWidgets.Label("Status", block, "", 19, LibraryTheme.Colors.TextSecondary,
                alignment: TextAlignmentOptions.Center);
            LibraryWidgets.TopStrip(message.rectTransform, 10, 10, 2, 40);
            UpdateLabel();
            void Add(string title, float x, UnityEngine.Events.UnityAction action)
            {
                var button = LibraryWidgets.PillButton(title, block, title, action, 195, 54,
                    LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 21);
                var anchor = new Vector2(.5f, 1);
                LibraryWidgets.Place((RectTransform)button.transform, anchor, anchor, new Vector2(x, -48), new Vector2(195, 54));
            }
            Add("保存当前", -105, () =>
            {
                if (DeviceProfiles.Read(slot) != null && Time.unscaledTime > confirmUntil)
                {
                    confirmUntil = Time.unscaledTime + 4;
                    message.text = $"4 秒内再次点击覆盖「{DeviceProfiles.Names[slot]}」";
                    return;
                }
                confirmUntil = -1;
                DeviceProfiles.Save(slot, _settings);
                UpdateLabel();
            });
            Add("应用方案", 105, () =>
            {
                confirmUntil = -1;
                var profile = DeviceProfiles.Read(slot);
                if (profile == null) { UpdateLabel(); return; }
                profile.Apply(_settings);
                _settings.FrameRateLimit = FramerateUtility.SanitizeLimit(_settings.FrameRateLimit);
                FramerateUtility.ApplyFrameRateLimit(_settings.FrameRateLimit);
                bool saved = LiveSettingsStore.Shared.Save(_settings);
                foreach (var rows in _tabRows) rows?.Refresh();
                _onChanged?.Invoke();
                message.text = saved ? $"已应用「{DeviceProfiles.Names[slot]}」" : "已应用，写入磁盘失败";
            });
            content.sizeDelta = new Vector2(0f, Mathf.Max(left, top + LibrarySettingRows.SectionHeight(1) + 116) + 8f);
        }

        private void BuildDisplayPage(RectTransform content, RectTransform overlay)
        {
            LibrarySettingRows.Section background = _rows.AddSection(content, "打歌背景", 4, 0f, RightColumn, 0f);
            _rows.AddSwitch(background, "播放 2D MV",
                () => _settings.UsesCustomMusicScore2DMVBackground,
                value => { _settings.UsesCustomMusicScore2DMVBackground = value; SaveSettings(); });
            _rows.AddStepper(background, "2D MV 亮度",
                () => Mathf.Clamp01(_settings.MovieBrightness),
                value => { _settings.MovieBrightness = value; SaveSettings(); },
                0f, 1f, 0.1f, "0.0", Percent);
            _rows.AddStepper(background, "背景亮度",
                () => Mathf.Clamp01(_settings.Brightness),
                value => { _settings.Brightness = value; SaveSettings(); },
                0f, 1f, 0.1f, "0.0", Percent);
            _rows.AddSwitch(background, "背景动态",
                () => _settings.LiveBackgroundMotion,
                value => { _settings.LiveBackgroundMotion = value; SaveSettings(); });

            LibrarySettingRows.Section system = _rows.AddSection(content, "系统", 6, RightColumn, 0f, 0f);
            int[] limits = FramerateUtility.SupportedLimits;
            var limitLabels = new List<string>(limits.Length);
            foreach (int limit in limits)
            {
                limitLabels.Add(FramerateUtility.GetLimitLabel(limit));
            }
            _rows.AddDropdown(system, "帧率上限", overlay, limitLabels,
                () => Array.IndexOf(limits, FramerateUtility.SanitizeLimit(_settings.FrameRateLimit)),
                index =>
                {
                    _settings.FrameRateLimit = limits[index];
                    FramerateUtility.ApplyFrameRateLimit(limits[index]);
                    SaveSettings();
                });
            // Read when a live starts; the menus always render at the native size.
            int[] resolutions = ScreenConfig.SupportedResolutions;
            var resolutionLabels = new List<string>(resolutions.Length);
            foreach (int resolution in resolutions)
            {
                resolutionLabels.Add(ScreenConfig.GetResolutionLabel(resolution));
            }
            _rows.AddDropdown(system, "打歌分辨率", overlay, resolutionLabels,
                () => Array.IndexOf(resolutions, ScreenConfig.SanitizeResolution(_settings.RenderResolution)),
                index => { _settings.RenderResolution = resolutions[index]; SaveSettings(); });
            _rows.AddSwitch(system, "播放开场动画",
                () => _localSettings.PlayStartupAnimation,
                value => { _localSettings.PlayStartupAnimation = value; SaveLocal(); });
            _rows.AddSwitch(system, "识别剪贴板",
                () => _localSettings.DetectClipboard,
                value => { _localSettings.DetectClipboard = value; SaveLocal(); });
            _rows.AddSwitch(system, "游玩期间关闭自动旋转",
                () => _localSettings.LockOrientationDuringLive,
                value => { _localSettings.LockOrientationDuringLive = value; SaveLocal(); });
            _rows.AddSwitch(system, "服务器支持提示",
                () => _localSettings.ShowServerSupportHints,
                value => { _localSettings.ShowServerSupportHints = value; SaveLocal(); });
            SetContentRows(content, 4, 6);
        }

        private void BuildSoundPage(RectTransform content)
        {
            LibrarySettingRows.Section volume = _rows.AddSection(content, "音量", 4, 0f, RightColumn, 0f);
            _rows.AddStepper(volume, "音乐音量",
                () => _localSettings.LiveVolume.Bgm,
                value => { _localSettings.LiveVolume.Bgm = value; SaveLocal(); },
                0f, AudioSourceGain.MAX_VOLUME, 0.1f, "0.0", Percent);
            _rows.AddStepper(volume, "音效音量",
                () => _localSettings.LiveVolume.Se,
                value => { _localSettings.LiveVolume.Se = value; SaveLocal(); },
                0f, AudioSourceGain.MAX_VOLUME, 0.1f, "0.0", Percent);
            // Menu pages only; each step plays at the new level, so the row is its own preview.
            _rows.AddStepper(volume, "界面音量",
                () => _localSettings.UiVolume,
                value => { _localSettings.UiVolume = value; UiSound.Volume = value; SaveLocal(); },
                0f, AudioSourceGain.MAX_VOLUME, 0.1f, "0.0", Percent);
            // The menu music plays behind this panel and reads the setting every frame, so a step is heard at once.
            _rows.AddStepper(volume, "主界面音乐",
                () => _localSettings.MenuMusicVolume,
                value => { _localSettings.MenuMusicVolume = value; SaveLocal(); },
                0f, AudioSourceGain.MAX_VOLUME, 0.1f, "0.0", Percent);

            LibrarySettingRows.Section music = _rows.AddSection(content, "音乐", 1, RightColumn, 0f, 0f);
            // Preview and live music alike; a playing preview follows the switch at once.
            _rows.AddSwitch(music, "响度平均",
                () => _localSettings.LoudnessNormalization,
                value => { _localSettings.LoudnessNormalization = value; SaveLocal(); });
            SetContentRows(content, 4, 1);
        }

        private static readonly Rect _companionPreviewFrame = new Rect(0f, 0f, 450f, 300f);
        private static readonly Vector2 _companionPreviewJudge = new Vector2(343f, 81f);
        private static readonly Vector2 _companionPreviewLaneTop = new Vector2(225f, 260f);

        private void BuildCompanionPage(RectTransform content)
        {
            var voice = _rows.AddSection(content, "角色语音", 2, 0f, RightColumn, 0f);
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
            _rows.AddSegmented(display, "显示方式", new[] { "随包", "Live2D", "姿态图" },
                () => (int)_settings.CompanionDisplay,
                index => { _settings.CompanionDisplay = (LiveSettingData.CompanionDisplayType)index; SaveSettings(); },
                segmentWidth: 91f);
            var displayHint = LibraryWidgets.Label("DisplayHint", content, "缺少所选素材时隐藏角色", 18f,
                LibraryTheme.Colors.TextMuted, alignment: TextAlignmentOptions.Center);
            float hintTop = 431f + LibrarySettingRows.SectionHeight(1);
            LibraryWidgets.TopStrip(displayHint.rectTransform, RightColumn, 0f, hintTop, 30f);
            content.sizeDelta = new Vector2(0f, Mathf.Max(hintTop + 30f, layoutTop + LibrarySettingRows.SectionHeight(4)) + 8f);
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

        private void BuildDeveloperPage(RectTransform content, RectTransform root)
        {
            _developerContent = content;
            _developerSection = _rows.AddSection(content, "诊断", 6, 0f, RightColumn, 0f);
            _rows.AddSwitch(_developerSection, "性能面板",
                () => PerformanceHud.PanelEnabled, value => PerformanceHud.PanelEnabled = value);
            _rows.AddSwitch(_developerSection, "帧耗时日志",
                () => LongFrameLog.Enabled,
                value => LongFrameLog.Enabled = value);
            _rows.AddSwitch(_developerSection, "判定结果日志",
                () => LiveTrace.JudgeLogEnabled,
                value => LiveTrace.JudgeLogEnabled = value);
            _rows.AddSwitch(_developerSection, "音频同步日志",
                () => LiveTrace.AudioLogEnabled,
                value => LiveTrace.AudioLogEnabled = value);
            _rows.AddSwitch(_developerSection, "测试模式",
                () => LiveTrace.Enabled,
                value =>
                {
                    LiveTrace.Enabled = value;
                    RefreshTraceLink();
                    SaveSettings();
                });
            // Last, so hiding it only shortens the group.
            _traceLink = _rows.AddLink(_developerSection, "进阶追踪选项", DescribeTrace, OpenTrace);

            _developerControls = LibraryUi.CreateRect("DeveloperControls", content);
            _logs = new LocalLogPanel(content, _developerControls, _rows, RightColumn);
            float debugTop = _logs.ControlsHeight + LibraryTheme.Layout.SECTION_GAP;
            float controlsHeight = debugTop + LibrarySettingRows.SectionHeight(1);
            LibraryWidgets.TopStrip(_developerControls, 0f, RightColumn, 0f, controlsHeight);

            LibrarySettingRows.Section debug = _rows.AddSection(_developerControls, "调试", 1, 0f, 0f, debugTop);
            RectTransform codeRow = debug.AddRow("调试码", out _);
            _debugCode = LibraryWidgets.TextField("DebugCode", codeRow, 52f, "输入调试码");
            _debugCode.characterLimit = 40;
            Vector2 right = new Vector2(1f, 0.5f);
            LibraryWidgets.Place((RectTransform)_debugCode.transform, right, right, new Vector2(-124f, 0f), new Vector2(236f, 52f));
            Button redeem = LibraryWidgets.PillButton("Redeem", codeRow, "使用", RedeemDebugCode, 96f, 52f,
                LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.Place((RectTransform)redeem.transform, right, right, new Vector2(-14f, 0f), new Vector2(96f, 52f));
            _debugToast = new UiToast(root, 48f, LibraryTheme.Colors.DefaultAccent);
            RefreshTraceLink();
        }

        private void AddTimingRow(LibrarySettingRows.Section section, string title, string description,
            Func<float> get, Action<float> set)
        {
            _rows.AddMilliseconds(section, title, get, set, () =>
            {
                if (_timingHelp == null) BuildTimingHelp();
                _timingHelp.Title.text = title;
                _timingDescription.text = description + "\n\n设为 0 可取消此项调整。修改从下次开局生效。";
                _timingHelp.Open();
            });
        }

        /// <summary>Note speed, note position and the offsets, tried out on a playing lane; saved on 确定.</summary>
        private void OpenTimingPreview()
        {
            PrepareTimingPreview();
            if (_timingPreviewBuild != null)
            {
                // A quick tap finds the card still being built: it opens the frame after its last piece, rather
                // than having the rest built in the tap's frame (12.2).
                _timingPreviewWanted = true;
                return;
            }

            ShowTimingPreview();
        }

        private void ShowTimingPreview()
        {
            _timingPreviewWanted = false;
            ApplicationLocalSettings.VolumeSettings volume = _localSettings?.LiveVolume;
            _timingPreview.Open(_settings, volume?.Bgm ?? 1f, (volume?.Se ?? 1f) * SoundManager.NOTE_GAIN);
        }

        /// <summary>
        /// Starts building the preview card a piece a frame while the settings are shown (UI frame budget 12.2):
        /// built in the tap's frame it took 190 ms on a Dimensity 8100.
        /// </summary>
        private void PrepareTimingPreview()
        {
            if (_timingPreview != null) return;
            // Beside the settings, not in them: they hide by deactivating, which would wake the whole card each time
            // they open again; it stays awake and hides by its own canvas.
            _timingPreviewRoot = LibraryUi.CreateRect("TimingPreview", (RectTransform)transform.parent);
            LibraryUi.Stretch(_timingPreviewRoot);
            _timingPreview = new TimingPreviewPanel(_timingPreviewRoot, () =>
            {
                SaveSettings();
                foreach (var rows in _tabRows) rows?.Refresh();
            }, stepwise: true);
            _timingPreview.SetAccent(_accent);
            _timingPreviewBuild = _timingPreview.Steps;
            // Not in the frame that built the page as well.
            _timingPreviewFrame = Time.frameCount;
        }

        private void AdvanceTimingPreview()
        {
            if ((_timingPreviewBuild == null && !_timingPreviewWanted) || Time.frameCount == _timingPreviewFrame || !IsOpen) return;
            if (_timingPreviewBuild == null)
            {
                // Built in an earlier frame; the tap that asked for it is answered now.
                ShowTimingPreview();
                return;
            }

            bool more;
            using (FrameSpans.Measure("settings.preview")) more = _timingPreviewBuild.MoveNext();
            if (more) return;
            _timingPreviewBuild = null;
            // Opening is a frame's work of its own (the lane starts, the rows refresh): not with the last piece.
            _timingPreviewFrame = Time.frameCount;
        }

        private void BuildTracePanel(RectTransform card)
        {
            // Covers the whole card, header included, so the sub-page reads as its own screen.
            Image page = LibraryWidgets.Panel("TracePanel", card, LibraryTheme.Radius.PANEL, LibraryTheme.Colors.Surface);
            page.raycastTarget = true;
            LibraryUi.Stretch(page.rectTransform);
            LibraryWidgets.Outline(page, LibraryTheme.Radius.PANEL);
            _tracePanel = page.gameObject;
            RectTransform pageRect = page.rectTransform;

            float padding = LibraryTheme.Layout.MODAL_PADDING;
            float header = LibraryTheme.Layout.MODAL_HEADER_HEIGHT;
            const float BACK_SIZE = 64f;
            Button back = LibraryWidgets.PillButton(
                "Back", pageRect, string.Empty, CloseTrace, BACK_SIZE, BACK_SIZE,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextSecondary, sound: UiCue.Back);
            LibraryWidgets.Icon(back.transform, LibraryIcon.Back, LibraryTheme.Colors.TextSecondary, 26f);
            LibraryWidgets.Place((RectTransform)back.transform, new Vector2(0f, 1f), new Vector2(0f, 0.5f),
                new Vector2(28f, -header * 0.5f), new Vector2(BACK_SIZE, BACK_SIZE));

            TextMeshProUGUI title = LibraryWidgets.Label(
                "Title", pageRect, "进阶追踪选项", 34f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.TopStrip(title.rectTransform, 28f + BACK_SIZE + 20f, padding, 26f, 46f);
            TextMeshProUGUI hint = LibraryWidgets.Label(
                "Hint", pageRect, "延迟采样在退出打歌时保存。",
                LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(hint.rectTransform, 28f + BACK_SIZE + 20f, padding, 72f, 28f);

            RectTransform body = LibraryUi.CreateRect("Body", pageRect);
            LibraryWidgets.Inset(body, padding, padding, padding, header);
            RectTransform content = ScrollBody(body, out _);
            float rightStart = RightColumn;
            float gap = LibraryTheme.Layout.SECTION_GAP;

            const int TOOL_ROWS = 5;
            LibrarySettingRows.Section shown = _rows.AddSection(content, "诊断工具", TOOL_ROWS, 0f, rightStart, 0f);
            _rows.AddSwitch(shown, "性能 HUD", () => PerformanceHud.Enabled, value => PerformanceHud.Enabled = value);
            _rows.AddSwitch(shown, "显示触摸点", () => LiveTrace.ShowTouches, value => LiveTrace.ShowTouches = value);
            _rows.AddSwitch(shown, "Last 长条标红", () => LiveTrace.HighlightLast, value => LiveTrace.HighlightLast = value);
            _rows.AddSwitch(shown, "延迟采样", () => LatencyCapture.Enabled, value => LatencyCapture.Enabled = value);
            _rows.AddSwitch(shown, "打击音混音采样", () => LatencyCapture.MixProbeEnabled,
                value => LatencyCapture.MixProbeEnabled = value);

            float top = LibrarySettingRows.SectionHeight(TOOL_ROWS) + gap;
            LibrarySettingRows.Section input = _rows.AddSection(content, "输入与判定", _inputCategories.Length, 0f, rightStart, top);
            AddCategories(input, _inputCategories, _inputCategoryLabels);
            float leftHeight = top + LibrarySettingRows.SectionHeight(_inputCategories.Length);

            LibrarySettingRows.Section view = _rows.AddSection(content, "长条与画面", _viewCategories.Length, rightStart, 0f, 0f);
            AddCategories(view, _viewCategories, _viewCategoryLabels);
            float rightHeight = LibrarySettingRows.SectionHeight(_viewCategories.Length);

            content.sizeDelta = new Vector2(0f, Mathf.Max(leftHeight, rightHeight) + 8f);
            _tracePanel.SetActive(false);
        }

        private void AddCategories(LibrarySettingRows.Section section, LiveTraceCategory[] categories, string[] labels)
        {
            for (int i = 0; i < categories.Length; i++)
            {
                LiveTraceCategory category = categories[i];
                _rows.AddSwitch(section, labels[i],
                    () => (LiveTrace.Categories & category) != 0,
                    enabled => LiveTrace.Categories = enabled
                        ? LiveTrace.Categories | category
                        : LiveTrace.Categories & ~category);
            }
        }

        /// <summary>A vertical scroll view filling <paramref name="parent"/>; returns its top-anchored content.</summary>
        internal static RectTransform ScrollBody(RectTransform parent, out ScrollRect scroll)
        {
            RectTransform viewport = LibraryUi.CreateRect("Viewport", parent);
            LibraryUi.Stretch(viewport);
            // Room under the content for the card's bottom padding to scroll into view.
            viewport.offsetMin = new Vector2(0f, -FOOTER_HEIGHT * 0.5f);
            viewport.gameObject.AddComponent<RectMask2D>();
            Image hit = viewport.gameObject.AddComponent<Image>();
            hit.color = new Color32(0, 0, 0, 0);

            RectTransform content = LibraryUi.CreateRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;

            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Elastic;
            scroll.scrollSensitivity = 40f;
            return content;
        }

        private void RefreshTraceLink()
        {
            bool enabled = LiveTrace.Enabled;
            _traceLink.SetActive(enabled);
            int rows = enabled ? 6 : 5;
            _developerSection.SetVisibleRowCount(rows);

            float top = LibrarySettingRows.SectionHeight(rows) + LibraryTheme.Layout.SECTION_GAP;
            Vector2 position = _developerControls.anchoredPosition;
            position.y = -top;
            _developerControls.anchoredPosition = position;
            _developerContent.sizeDelta = new Vector2(0f, top + _developerControls.sizeDelta.y + 8f);
        }

        private void RedeemDebugCode()
        {
            try
            {
                string feedback = (_profile ?? PlayerProfileStore.Local).RedeemDebugCode(_debugCode.text);
                if (feedback == null)
                {
                    _debugToast.Show("调试码无效");
                    return;
                }
                _debugToast.Show(feedback);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Settings] Could not apply debug code: " + exception.Message);
                _debugToast.Show("调试码使用失败，请重试");
                return;
            }

            _debugCode.SetTextWithoutNotify(string.Empty);
            _onRedeemed?.Invoke();
        }

        private void OpenTrace()
        {
            if (!LiveTrace.Enabled) return;

            if (_tracePanel == null) BuildTracePanel(_modal.Card);
            _rows.Refresh();
            _tracePanel.SetActive(true);
            _tracePanel.transform.SetAsLastSibling();
        }

        private void CloseTrace()
        {
            _tracePanel.SetActive(false);
            _rows.Refresh();
        }

        private static string DescribeTrace()
        {
            int count = 0;
            foreach (LiveTraceCategory category in _inputCategories) if ((LiveTrace.Categories & category) != 0) count++;
            foreach (LiveTraceCategory category in _viewCategories) if ((LiveTrace.Categories & category) != 0) count++;
            return count + " 项已开启";
        }

        private static string Percent(float value)
        {
            return Mathf.RoundToInt(value * 100f) + "%";
        }

        /// <summary>A share with its sign: right and up are positive.</summary>
        private static string SignedPercent(float value)
        {
            int percent = Mathf.RoundToInt(value * 100f);
            return percent > 0 ? "+" + percent + "%" : percent + "%";
        }

        private void SaveSettings()
        {
            LiveSettingsStore.Shared.Save(_settings);
            _onChanged?.Invoke();
        }

        private void SaveLocal()
        {
            ApplicationLocalSettings.SaveToStorage(_localSettings);
            if (SoundManager.Instance != null && _localSettings?.LiveVolume != null)
            {
                SoundManager.Instance.SetupVolume(1f, _localSettings.LiveVolume.Bgm, _localSettings.LiveVolume.Se, _localSettings.LiveVolume.Voice);
            }
            _onChanged?.Invoke();
        }
    }
}
