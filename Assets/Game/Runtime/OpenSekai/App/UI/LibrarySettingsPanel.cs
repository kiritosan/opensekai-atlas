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
using OpenSekai.App.Bootstrap;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.Shared.Localization;
using OpenSekai.Diagnostics;
using OpenSekai.Shared.Settings;
using OpenSekai.Shared.Live.Simulation;
using Sekai.Live;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Settings card of the player library, in the page's look. The tabs in its header split the
    /// options by module (游玩, 判定, 画面, 声音, 语言, 开发). The 开发 page includes local logs and a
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
            Language,
            Developer
        }

        private const float CARD_WIDTH = 1360f;
        private const float CARD_HEIGHT = 700f;
        private const float TAB_WIDTH = 124f;
        private const float TAB_HEIGHT = 56f;
        private const float COLUMN_GAP = 40f;
        private const float FOOTER_HEIGHT = 44f;
        private const int LANGUAGE_COLUMNS = 3;
        private const string TRANSLATION_ISSUE_URL = "https://github.com/Whirlw/opensekai-atlas/issues/new?template=5-translation.yml";

        // Source text: the tabs' object names stay "Tab-游玩" and so on in every language.
        // L10N: 设置面板顶部的页签，约 3 个汉字宽
        private static readonly string[] _tabLabels = { L.Mark("游玩"), L.Mark("判定"), L.Mark("画面"), L.Mark("声音"), L.Mark("语言"), L.Mark("开发") };
        // The card reopens on the tab the player last used, whichever page it is opened from.
        private static SettingsTab _lastTab;

        // L10N: 设置项右侧的两段式选择，每段约 6 个汉字宽
        private static readonly string[] _judgeTimingLabels = { L.Mark("触摸时刻"), L.Mark("下一帧(旧式)") };
        // L10N: 设置项右侧的两段式选择，每段约 6 个汉字宽
        private static readonly string[] _pressMatchingLabels = { L.Mark("按时间顺序"), L.Mark("同帧候选(旧式)") };
        // In the order of ApplicationLocalSettings.RandomEntryPosition.
        // L10N: 设置项右侧的三段式选择（曲库里「随机」条目放在列表哪里），每段约 3 个汉字宽
        private static readonly string[] _randomPositionLabels = { L.Mark("顶部"), L.Mark("底部"), L.Mark("不显示") };

        private static readonly LiveTraceCategory[] _inputCategories =
        {
            LiveTraceCategory.RawTouch, LiveTraceCategory.Press, LiveTraceCategory.Resident,
            LiveTraceCategory.Release
        };
        // L10N: 开发者追踪选项的开关标签
        private static readonly string[] _inputCategoryLabels = { L.Mark("原始触摸（高频）"), L.Mark("按下事件"), L.Mark("常驻通道（高频）"), L.Mark("抬起事件") };
        private static readonly LiveTraceCategory[] _viewCategories =
        {
            LiveTraceCategory.Hold, LiveTraceCategory.Tail, LiveTraceCategory.Swipe, LiveTraceCategory.Pool,
            LiveTraceCategory.View, LiveTraceCategory.Frame
        };
        // L10N: 开发者追踪选项的开关标签
        private static readonly string[] _viewCategoryLabels = { L.Mark("长条持握"), L.Mark("长条尾键"), L.Mark("划动"), L.Mark("对象回收"), L.Mark("画面表现"), L.Mark("画面逐帧（高频）") };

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
        private LanguageSwitchPanel _languageSwitch;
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
            _residentAtOpen = ResidentSettings;
            SelectTab(_lastTab);
            _modal.Open();
        }

        public void Hide()
        {
            _companionOptions?.Close();
            if (_tracePanel != null) _tracePanel.SetActive(false);
            _timingHelp?.Close();
            _languageSwitch?.Close();
            _timingPreviewWanted = false;
            _timingPreview?.Cancel();
            bool refreshResident = IsOpen && _settings != null && _residentAtOpen != ResidentSettings;
            _modal.Close();
            if (refreshResident) RaiseResidentSettingsChanged();
        }

        private void RaiseResidentSettingsChanged()
        {
            ResidentSettingsChanged?.Invoke();
        }

        internal bool IsOpen => _modal != null && _modal.IsOpen;

        internal SettingsTab CurrentTab => _tab;

        private CompanionOptions _companionOptions;
        internal event Action ResidentSettingsChanged;
        private (LiveSettingData.CompanionDisplayType, bool, float) _residentAtOpen;
        private (LiveSettingData.CompanionDisplayType, bool, float) ResidentSettings =>
            (_settings.CompanionDisplay, _settings.CompanionVoiceEnabled, _settings.CompanionVoiceVolume);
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
            if (_companionOptions?.IsOpen == true) { _companionOptions.Close(); return; }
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
            _companionOptions?.Dispose();
            _timingHelp?.Dispose();
            _languageSwitch?.Dispose();
            _modal?.Dispose();
            foreach (var rows in _tabRows) rows?.Dispose();
        }

        private void Build()
        {
            var root = (RectTransform)transform;
            _modal = new LibraryModal(root, new Vector2(CARD_WIDTH, CARD_HEIGHT), L.T("设置"), Hide);
            BuildTabs(_modal.Card);
            // The title keeps to the left of the tabs; a long one (Einstellungen) shrinks instead of running under them.
            RectTransform title = _modal.Title.rectTransform;
            title.offsetMax = new Vector2(-(CARD_WIDTH - TabsLeft + 16f), title.offsetMax.y);
            LibraryUi.FitWidth(_modal.Title);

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
                case SettingsTab.Language: BuildLanguagePage(content); break;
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

        /// <summary>Left edge of the tab strip, which is centered in the card.</summary>
        private static float TabsLeft => (CARD_WIDTH - (TAB_WIDTH * _tabLabels.Length + 8f)) * 0.5f;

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
                    "Label", hit.transform, L.T(_tabLabels[i]), 22f, LibraryTheme.Colors.TextSecondary,
                    FontStyles.Normal, TextAlignmentOptions.Center);
                LibraryUi.FitWidth(text);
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
            LibrarySettingRows.Section notes = _rows.AddSection(content, L.T("音符"), 3, 0f, RightColumn, 0f);
            _rows.AddStepper(notes, L.T("长条条身不透明度"),
                () => _settings.LongNoteBodyOpacity,
                value => { _settings.LongNoteBodyOpacity = value; SaveSettings(); },
                0f, 1f, 0.1f, "0.0", Percent);
            _rows.AddStepper(notes, L.T("引导线不透明度"),
                () => _settings.GuideOpacity,
                value => { _settings.GuideOpacity = value; SaveSettings(); },
                0f, 1f, 0.1f, "0.0", Percent);
            _rows.AddSwitch(notes, L.T("同时线"),
                () => _settings.UseSimultaneousPushingLine,
                value => { _settings.UseSimultaneousPushingLine = value; SaveSettings(); });

            LibrarySettingRows.Section feedback = _rows.AddSection(content, L.T("判定与分数显示"), 5, RightColumn, 0f, 0f);
            _rows.AddSwitch(feedback, L.T("显示准度条"),
                () => _settings.ShowAccuracyBar,
                value => { _settings.ShowAccuracyBar = value; SaveSettings(); });
            _rows.AddStepper(feedback, L.T("准度条高度"),
                () => Mathf.Clamp01(_settings.AccuracyBarHeight),
                value => { _settings.AccuracyBarHeight = value; SaveSettings(); },
                0f, 1f, 0.05f, "0.00", Percent);
            _rows.AddSwitch(feedback, L.T("显示 FAST / LATE"),
                () => _settings.ShowFastLate,
                value => { _settings.ShowFastLate = value; SaveSettings(); });
            _rows.AddSwitch(feedback, L.T("显示划键方向提示"),
                () => _settings.ShowFlickMiss,
                value => { _settings.ShowFlickMiss = value; SaveSettings(); });
            _rows.AddSwitch(feedback, L.T("减法分数"),
                () => _settings.UseSubtractiveScore,
                value => { _settings.UseSubtractiveScore = value; SaveSettings(); });

            // Under the feedback section: a finger resting near the corner should not pause the song.
            float controlsTop = LibrarySettingRows.SectionHeight(5) + LibraryTheme.Layout.SECTION_GAP;
            LibrarySettingRows.Section controls = _rows.AddSection(content, L.T("操作"), 1, RightColumn, 0f, controlsTop);
            _rows.AddSwitch(controls, L.T("双击暂停"),
                () => _settings.DoubleTapToPause,
                value => { _settings.DoubleTapToPause = value; SaveSettings(); });

            // The stage is scaled about the middle of the judgement line and moved in screen heights (LiveStageFrame).
            float stageTop = LibrarySettingRows.SectionHeight(3) + LibraryTheme.Layout.SECTION_GAP;
            LibrarySettingRows.Section stage = _rows.AddSection(content, L.T("舞台"), 3, 0f, RightColumn, stageTop);
            _rows.AddStepper(stage, L.T("舞台大小"),
                () => _settings.StageScale,
                value => { _settings.StageScale = value; SaveSettings(); },
                LiveSettingData.MIN_STAGE_SCALE, LiveSettingData.MAX_STAGE_SCALE, 0.05f, "0.00", Percent);
            _rows.AddStepper(stage, L.T("左右位置"),
                () => _settings.StageOffsetX,
                value => { _settings.StageOffsetX = value; SaveSettings(); },
                -LiveSettingData.MAX_STAGE_OFFSET, LiveSettingData.MAX_STAGE_OFFSET, 0.01f, "0.00", SignedPercent);
            _rows.AddStepper(stage, L.T("上下位置"),
                () => _settings.StageOffsetY,
                value => { _settings.StageOffsetY = value; SaveSettings(); },
                -LiveSettingData.MAX_STAGE_OFFSET, LiveSettingData.MAX_STAGE_OFFSET, 0.01f, "0.00", SignedPercent);
            float left = stageTop + LibrarySettingRows.SectionHeight(3);
            float right = controlsTop + LibrarySettingRows.SectionHeight(1);
            content.sizeDelta = new Vector2(0f, Mathf.Max(left, right) + 8f);
        }

        private void BuildTimingPage(RectTransform content)
        {
            // The visual latency and judge offset are set in the preview card, beside the lane they move.
            LibrarySettingRows.Section latency = _rows.AddSection(content, L.T("延迟校准"), 2, 0f, RightColumn, 0f);
            AddTimingRow(latency, L.T("音频延迟"), TimingPreviewPanel.AUDIO_HELP,
                () => _settings.AudioLatencyMs,
                value => { _settings.AudioLatencyMs = TimingCompensation.ClampAudioLatency(value); SaveSettings(); });
            _rows.AddStepper(latency, L.T("音符流速"),
                () => _settings.NoteSpeed,
                value => { _settings.NoteSpeed = value; SaveSettings(); },
                0.5f, 12f, 0.1f, "0.0#");
            TimingPreviewEntry.Build(latency.AddBlock("TimingPreview", TimingPreviewEntry.HEIGHT), L.T("通过预览进行详细设置"), OpenTimingPreview);
            PrepareTimingPreview();

            LibrarySettingRows.Section rules = _rows.AddSection(content, L.T("判定方式"), 3, RightColumn, 0f, 0f);
            _rows.AddSegmented(rules, L.T("判定时机"), Translated(_judgeTimingLabels),
                () => _settings.UseLegacyJudgeTiming ? 1 : 0,
                index => { _settings.UseLegacyJudgeTiming = index == 1; SaveSettings(); }, 150f);
            // Legacy judge timing flattens timestamps, so it locks the old per-frame matching; the player's own
            // choice is kept and comes back when legacy timing is turned off.
            _rows.AddSegmented(rules, L.T("多押分配"), Translated(_pressMatchingLabels),
                () => _settings.UseLegacyJudgeTiming || _settings.UseFramePressMatching ? 1 : 0,
                index => { _settings.UseFramePressMatching = index == 1; SaveSettings(); }, 150f,
                locked: () => _settings.UseLegacyJudgeTiming);
            _rows.AddSwitch(rules, L.T("同拍键面优先"),
                () => _settings.PreferNoteFaceOnSameBeat,
                value => { _settings.PreferNoteFaceOnSameBeat = value; SaveSettings(); });
            float left = LibrarySettingRows.SectionHeight(2) + TimingPreviewEntry.HEIGHT;
            float top = LibrarySettingRows.SectionHeight(3) + LibraryTheme.Layout.SECTION_GAP;
            var devices = _rows.AddSection(content, L.T("设备方案"), 1, RightColumn, 0f, top);
            int slot = 0;
            float confirmUntil = -1;
            TextMeshProUGUI message = null;
            void UpdateLabel()
            {
                if (message == null) return;
                var profile = DeviceProfiles.Read(slot);
                message.text = profile == null ? L.T("空槽 · 请保存当前设置") :
                    L.T("音频 {0}  画面 {1}  判定 {2} ms", profile.Audio.ToString("0"), profile.Visual.ToString("0"), profile.Judge.ToString("0"));
            }
            _rows.AddSegmented(devices, L.T("方案"), Translated(DeviceProfiles.Names), () => slot,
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
            Add(L.T("保存当前"), -105, () =>
            {
                if (DeviceProfiles.Read(slot) != null && Time.unscaledTime > confirmUntil)
                {
                    confirmUntil = Time.unscaledTime + 4;
                    message.text = L.T("4 秒内再次点击覆盖「{0}」", L.T(DeviceProfiles.Names[slot]));
                    return;
                }
                confirmUntil = -1;
                DeviceProfiles.Save(slot, _settings);
                UpdateLabel();
            });
            Add(L.T("应用方案"), 105, () =>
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
                message.text = saved ? L.T("已应用「{0}」", L.T(DeviceProfiles.Names[slot])) : L.T("已应用，写入磁盘失败");
            });
            content.sizeDelta = new Vector2(0f, Mathf.Max(left, top + LibrarySettingRows.SectionHeight(1) + 116) + 8f);
        }

        private void BuildDisplayPage(RectTransform content, RectTransform overlay)
        {
            LibrarySettingRows.Section background = _rows.AddSection(content, L.T("打歌背景"), 4, 0f, RightColumn, 0f);
            _rows.AddSwitch(background, L.T("播放 2D MV"),
                () => _settings.UsesCustomMusicScore2DMVBackground,
                value => { _settings.UsesCustomMusicScore2DMVBackground = value; SaveSettings(); });
            _rows.AddStepper(background, L.T("2D MV 亮度"),
                () => Mathf.Clamp01(_settings.MovieBrightness),
                value => { _settings.MovieBrightness = value; SaveSettings(); },
                0f, 1f, 0.1f, "0.0", Percent);
            _rows.AddStepper(background, L.T("背景亮度"),
                () => Mathf.Clamp01(_settings.Brightness),
                value => { _settings.Brightness = value; SaveSettings(); },
                0f, 1f, 0.1f, "0.0", Percent);
            _rows.AddSwitch(background, L.T("背景动态"),
                () => _settings.LiveBackgroundMotion,
                value => { _settings.LiveBackgroundMotion = value; SaveSettings(); });

            // Under the live background: where the library's list shows its 随机 entry.
            float libraryTop = LibrarySettingRows.SectionHeight(4) + LibraryTheme.Layout.SECTION_GAP;
            LibrarySettingRows.Section library = _rows.AddSection(content, L.T("曲库"), 1, 0f, RightColumn, libraryTop);
            _rows.AddSegmented(library, L.T("随机选曲的位置"), Translated(_randomPositionLabels),
                () => (int)_localSettings.LibraryRandomPosition,
                index => { _localSettings.LibraryRandomPosition = (ApplicationLocalSettings.RandomEntryPosition)index; SaveLocal(); },
                96f);

            LibrarySettingRows.Section system = _rows.AddSection(content, L.T("系统"), 6, RightColumn, 0f, 0f);
            int[] limits = FramerateUtility.SupportedLimits;
            var limitLabels = new List<string>(limits.Length);
            foreach (int limit in limits)
            {
                limitLabels.Add(FramerateUtility.GetLimitLabel(limit));
            }
            _rows.AddDropdown(system, L.T("帧率上限"), overlay, limitLabels,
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
            _rows.AddDropdown(system, L.T("打歌分辨率"), overlay, resolutionLabels,
                () => Array.IndexOf(resolutions, ScreenConfig.SanitizeResolution(_settings.RenderResolution)),
                index => { _settings.RenderResolution = resolutions[index]; SaveSettings(); });
            _rows.AddSwitch(system, L.T("播放开场动画"),
                () => _localSettings.PlayStartupAnimation,
                value => { _localSettings.PlayStartupAnimation = value; SaveLocal(); });
            _rows.AddSwitch(system, L.T("识别剪贴板"),
                () => _localSettings.DetectClipboard,
                value => { _localSettings.DetectClipboard = value; SaveLocal(); });
            _rows.AddSwitch(system, L.T("游玩期间关闭自动旋转"),
                () => _localSettings.LockOrientationDuringLive,
                value => { _localSettings.LockOrientationDuringLive = value; SaveLocal(); });
            _rows.AddSwitch(system, L.T("服务器支持提示"),
                () => _localSettings.ShowServerSupportHints,
                value => { _localSettings.ShowServerSupportHints = value; SaveLocal(); });
            float companionTop = libraryTop + LibrarySettingRows.SectionHeight(1) + LibraryTheme.Layout.SECTION_GAP;
            var companion = _rows.AddSection(content, L.T("伙伴"), 1, 0f, RightColumn, companionTop);
            _rows.AddSwitch(companion, L.T("打歌时显示伙伴"), () => _settings.CompanionLiveVisible,
                value => { _settings.CompanionLiveVisible = value; SaveSettings(); });
            var button = LibraryWidgets.PillButton("CompanionSettings", content, L.T("伙伴详细设置"), () =>
            {
                _companionOptions ??= new CompanionOptions(transform, () => { _rows.Refresh(); _onChanged?.Invoke(); });
                _companionOptions.Open();
            }, 260f, 52f, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 21f);
            float companionBottom = companionTop + LibrarySettingRows.SectionHeight(1) + 12f + 52f;
            LibraryWidgets.TopStrip((RectTransform)button.transform, 0, RightColumn,
                companionTop + LibrarySettingRows.SectionHeight(1) + 12f, 52f);
            content.sizeDelta = new Vector2(0f, Mathf.Max(companionBottom, LibrarySettingRows.SectionHeight(6)) + 8f);
        }

        /// <summary>
        /// Every language as a line of its own, in three columns, 跟随系统 first; under them, for a machine translation,
        /// where to report a mistake. A dropdown of thirteen languages ran off the top of a phone screen.
        /// </summary>
        private void BuildLanguagePage(RectTransform content)
        {
            // A development build also offers the pseudo-language.
            List<LanguageInfo> languages = Languages.Offered(LocalizationStartup.Development);
            int choices = languages.Count + 1;
            int perColumn = (choices + LANGUAGE_COLUMNS - 1) / LANGUAGE_COLUMNS;
            float width = CARD_WIDTH - LibraryTheme.Layout.MODAL_PADDING * 2f;
            float column = (width - COLUMN_GAP * (LANGUAGE_COLUMNS - 1)) / LANGUAGE_COLUMNS;
            var sections = new LibrarySettingRows.Section[LANGUAGE_COLUMNS];
            for (int i = 0; i < LANGUAGE_COLUMNS; i++)
            {
                int rows = Mathf.Clamp(choices - i * perColumn, 0, perColumn);
                if (rows == 0) break;
                float left = i * (column + COLUMN_GAP);
                sections[i] = _rows.AddSection(content, i == 0 ? L.T("语言") : string.Empty, rows, left, width - left - column, 0f);
            }

            // An unknown or empty choice follows the system, as LocalizationStartup.Resolve does.
            bool FollowsSystem() => languages.FindIndex(language => language.Code == _settings.LanguageId) < 0;
            _rows.AddChoice(sections[0], L.T("跟随系统"), () => LocalizationStartup.Resolve(null).NativeName, FollowsSystem, () => ChooseLanguage(null));
            for (int i = 0; i < languages.Count; i++)
            {
                LanguageInfo language = languages[i];
                _rows.AddChoice(sections[(i + 1) / perColumn], language.NativeName, null,
                    () => !FollowsSystem() && _settings.LanguageId == language.Code, () => ChooseLanguage(language.Code));
            }

            float height = LibrarySettingRows.SectionHeight(perColumn);
            // Only a machine translation has anything to report; the source text and the pseudo-language do not.
            if (L.Language.Tier == LanguageTier.Full || L.Language.Tier == LanguageTier.Partial)
            {
                float top = height + LibraryTheme.Layout.SECTION_GAP;
                LibrarySettingRows.Section translation = _rows.AddSection(content, L.T("翻译"), 1, 0f, RightColumn, top);
                // Every translation is a machine translation, and the row says so where the player can report it.
                _rows.AddLink(translation, L.T("改进翻译"), () => L.T("机器翻译"), OpenTranslationIssue);
                // Tier-2 languages were only spot-checked on screen.
                if (L.Language.Tier == LanguageTier.Partial) _rows.AddNote(translation, L.T("这种语言的排版没有逐页检查过，个别文字可能显示不全"));
                // The note grows the section by as many lines as the language needs, so measure what was built.
                height = top + LibraryTheme.Layout.SECTION_CAPTION_HEIGHT + translation.Height;
            }
            content.sizeDelta = new Vector2(0f, height + 8f);
        }

        // The 翻译问题 issue form, with the language and the version filled in.
        private static void OpenTranslationIssue() =>
            Application.OpenURL(TRANSLATION_ISSUE_URL + "&language=" + Uri.EscapeDataString(L.Language.Code)
                + "&version=" + Uri.EscapeDataString(Application.version));

        /// <summary>
        /// A choice that leaves the interface as it is (跟随系统 when the system's language is the one shown) is saved
        /// at once. One that changes it waits for the player to confirm the restart, and closing the card keeps the old one.
        /// </summary>
        private void ChooseLanguage(string chosen)
        {
            if (chosen == _settings.LanguageId) return;
            LanguageInfo shown = LocalizationStartup.Resolve(chosen);
            if (shown == L.Language)
            {
                SaveLanguage(chosen);
                return;
            }

            if (_languageSwitch == null) _languageSwitch = new LanguageSwitchPanel((RectTransform)transform);
            _languageSwitch.Show(shown, () =>
            {
                SaveLanguage(chosen);
                // Every page took its text as it was built, so the app starts again; on iOS it waits for the next launch.
                if (LibraryRestart.CanRestart) LibraryRestart.Request();
                else _tabRows[(int)SettingsTab.Language]?.Refresh(true);
            });
        }

        private void SaveLanguage(string chosen)
        {
            _settings.LanguageId = chosen;
            SaveSettings();
        }

        private void BuildSoundPage(RectTransform content)
        {
            LibrarySettingRows.Section volume = _rows.AddSection(content, L.T("音量"), 4, 0f, RightColumn, 0f);
            _rows.AddStepper(volume, L.T("音乐音量"),
                () => _localSettings.LiveVolume.Bgm,
                value => { _localSettings.LiveVolume.Bgm = value; SaveLocal(); },
                0f, AudioSourceGain.MAX_VOLUME, 0.1f, "0.0", Percent);
            _rows.AddStepper(volume, L.T("音效音量"),
                () => _localSettings.LiveVolume.Se,
                value => { _localSettings.LiveVolume.Se = value; SaveLocal(); },
                0f, AudioSourceGain.MAX_VOLUME, 0.1f, "0.0", Percent);
            // Menu pages only; each step plays at the new level, so the row is its own preview.
            _rows.AddStepper(volume, L.T("界面音量"),
                () => _localSettings.UiVolume,
                value => { _localSettings.UiVolume = value; UiSound.Volume = value; SaveLocal(); },
                0f, AudioSourceGain.MAX_VOLUME, 0.1f, "0.0", Percent);
            // The menu music plays behind this panel and reads the setting every frame, so a step is heard at once.
            _rows.AddStepper(volume, L.T("主界面音乐"),
                () => _localSettings.MenuMusicVolume,
                value => { _localSettings.MenuMusicVolume = value; SaveLocal(); },
                0f, AudioSourceGain.MAX_VOLUME, 0.1f, "0.0", Percent);

            LibrarySettingRows.Section music = _rows.AddSection(content, L.T("音乐"), 1, RightColumn, 0f, 0f);
            // Preview and live music alike; a playing preview follows the switch at once.
            _rows.AddSwitch(music, L.T("响度平均"),
                () => _localSettings.LoudnessNormalization,
                value => { _localSettings.LoudnessNormalization = value; SaveLocal(); });
            var voice = _rows.AddSection(content, L.T("伙伴语音"), 2, RightColumn, 0f, LibrarySettingRows.SectionHeight(1) + LibraryTheme.Layout.SECTION_GAP);
            _rows.AddSwitch(voice, L.T("播放伙伴语音"), () => _settings.CompanionVoiceEnabled,
                value => { _settings.CompanionVoiceEnabled = value; SaveSettings(); });
            _rows.AddStepper(voice, L.T("语音音量"), () => _settings.CompanionVoiceVolume,
                value => { _settings.CompanionVoiceVolume = value; SaveSettings(); },
                0f, 1f, .1f, "0.0", Percent);

            SetContentRows(content, 4, 4);
        }

        private void BuildDeveloperPage(RectTransform content, RectTransform root)
        {
            _developerContent = content;
            _developerSection = _rows.AddSection(content, L.T("诊断"), 6, 0f, RightColumn, 0f);
            _rows.AddSwitch(_developerSection, L.T("性能面板"),
                () => PerformanceHud.PanelEnabled, value => PerformanceHud.PanelEnabled = value);
            _rows.AddSwitch(_developerSection, L.T("帧耗时日志"),
                () => LongFrameLog.Enabled,
                value => LongFrameLog.Enabled = value);
            _rows.AddSwitch(_developerSection, L.T("判定结果日志"),
                () => LiveTrace.JudgeLogEnabled,
                value => LiveTrace.JudgeLogEnabled = value);
            _rows.AddSwitch(_developerSection, L.T("音频同步日志"),
                () => LiveTrace.AudioLogEnabled,
                value => LiveTrace.AudioLogEnabled = value);
            _rows.AddSwitch(_developerSection, L.T("测试模式"),
                () => LiveTrace.Enabled,
                value =>
                {
                    LiveTrace.Enabled = value;
                    RefreshTraceLink();
                    SaveSettings();
                });
            // Last, so hiding it only shortens the group.
            _traceLink = _rows.AddLink(_developerSection, L.T("进阶追踪选项"), DescribeTrace, OpenTrace);

            _developerControls = LibraryUi.CreateRect("DeveloperControls", content);
            _logs = new LocalLogPanel(content, _developerControls, _rows, RightColumn);
            float debugTop = _logs.ControlsHeight + LibraryTheme.Layout.SECTION_GAP;
            float controlsHeight = debugTop + LibrarySettingRows.SectionHeight(1);
            LibraryWidgets.TopStrip(_developerControls, 0f, RightColumn, 0f, controlsHeight);

            LibrarySettingRows.Section debug = _rows.AddSection(_developerControls, L.T("调试"), 1, 0f, 0f, debugTop);
            RectTransform codeRow = debug.AddRow(L.T("调试码"), out _);
            _debugCode = LibraryWidgets.TextField("DebugCode", codeRow, 52f, L.T("输入调试码"));
            _debugCode.characterLimit = 40;
            Vector2 right = new Vector2(1f, 0.5f);
            LibraryWidgets.Place((RectTransform)_debugCode.transform, right, right, new Vector2(-124f, 0f), new Vector2(236f, 52f));
            Button redeem = LibraryWidgets.PillButton("Redeem", codeRow, L.T("使用"), RedeemDebugCode, 96f, 52f,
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
                // L10N: 延迟设置的说明弹窗；{0} 是这一项的说明
                _timingDescription.text = L.T("{0}\n\n设为 0 可取消此项调整。修改从下次开局生效。", L.T(description));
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
                "Title", pageRect, L.T("进阶追踪选项"), 34f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.TopStrip(title.rectTransform, 28f + BACK_SIZE + 20f, padding, 26f, 46f);
            TextMeshProUGUI hint = LibraryWidgets.Label(
                "Hint", pageRect, L.T("延迟采样在退出打歌时保存。"),
                LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(hint.rectTransform, 28f + BACK_SIZE + 20f, padding, 72f, 28f);

            RectTransform body = LibraryUi.CreateRect("Body", pageRect);
            LibraryWidgets.Inset(body, padding, padding, padding, header);
            RectTransform content = ScrollBody(body, out _);
            float rightStart = RightColumn;
            float gap = LibraryTheme.Layout.SECTION_GAP;

            const int TOOL_ROWS = 5;
            LibrarySettingRows.Section shown = _rows.AddSection(content, L.T("诊断工具"), TOOL_ROWS, 0f, rightStart, 0f);
            _rows.AddSwitch(shown, L.T("性能 HUD"), () => PerformanceHud.Enabled, value => PerformanceHud.Enabled = value);
            _rows.AddSwitch(shown, L.T("显示触摸点"), () => LiveTrace.ShowTouches, value => LiveTrace.ShowTouches = value);
            _rows.AddSwitch(shown, L.T("Last 长条标红"), () => LiveTrace.HighlightLast, value => LiveTrace.HighlightLast = value);
            _rows.AddSwitch(shown, L.T("延迟采样"), () => LatencyCapture.Enabled, value => LatencyCapture.Enabled = value);
            _rows.AddSwitch(shown, L.T("打击音混音采样"), () => LatencyCapture.MixProbeEnabled,
                value => LatencyCapture.MixProbeEnabled = value);

            float top = LibrarySettingRows.SectionHeight(TOOL_ROWS) + gap;
            LibrarySettingRows.Section input = _rows.AddSection(content, L.T("输入与判定"), _inputCategories.Length, 0f, rightStart, top);
            AddCategories(input, _inputCategories, _inputCategoryLabels);
            float leftHeight = top + LibrarySettingRows.SectionHeight(_inputCategories.Length);

            LibrarySettingRows.Section view = _rows.AddSection(content, L.T("长条与画面"), _viewCategories.Length, rightStart, 0f, 0f);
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
                _rows.AddSwitch(section, L.T(labels[i]),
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
                    _debugToast.Show(L.T("调试码无效"));
                    return;
                }
                _debugToast.Show(feedback);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Settings] Could not apply debug code: " + exception.Message);
                _debugToast.Show(L.T("调试码使用失败，请重试"));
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
            return L.N("{0} 项已开启", "{0} 项已开启", count);
        }

        private static string[] Translated(string[] labels)
        {
            var translated = new string[labels.Length];
            for (int i = 0; i < labels.Length; i++) translated[i] = L.T(labels[i]);
            return translated;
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
