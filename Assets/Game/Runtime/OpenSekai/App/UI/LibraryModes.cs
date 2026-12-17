using System;
using System.Collections.Generic;
using LitMotion;
using LitMotion.Extensions;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    [Flags]
    internal enum LibraryMode { None = 0, Auto = 1, Practice = 2, ConstantScroll = 4, Death = 8, Perfect = 16 }

    internal static class LibraryModes
    {
        internal static string AutoTitle => L.T("自动演奏");
        internal static string ManualTitle => L.T("手动演奏");
        internal static string UnrankedHint => L.T("当前模式的成绩按 Unranked 记录");

        /// <summary>
        /// The mode slots, in the order the mode card and the 模式 button show them. 完美 has no slot
        /// of its own: it is the second step of 死亡's, see <see cref="Shown"/>.
        /// </summary>
        internal static readonly LibraryMode[] All =
        {
            LibraryMode.Auto, LibraryMode.Practice, LibraryMode.ConstantScroll, LibraryMode.Death
        };

        internal static LibraryMode Selected { get; private set; }
        internal static bool Enabled(LibraryMode mode) => (Selected & mode) != 0;
        internal static bool Unranked => (Selected & ~STRICT) != 0;
        internal static bool Locked(LibraryMode mode) => (mode & STRICT) != 0
            ? Enabled(LibraryMode.Auto | LibraryMode.Practice)
            : (mode == LibraryMode.Auto || mode == LibraryMode.Practice) && Enabled(STRICT);

        /// <summary>死亡 and 完美: one slot, at most one of them on.</summary>
        private const LibraryMode STRICT = LibraryMode.Death | LibraryMode.Perfect;

        /// <summary>What a slot holds right now: 死亡's slot holds 完美 once that is on.</summary>
        internal static LibraryMode Shown(LibraryMode slot) =>
            slot == LibraryMode.Death && Enabled(LibraryMode.Perfect) ? LibraryMode.Perfect : slot;

        /// <summary>A tap on a slot. 死亡's steps through off, 死亡, 完美 and back to off; the others switch on and off.</summary>
        internal static void Toggle(LibraryMode slot)
        {
            if (Locked(slot)) return;
            if (slot != LibraryMode.Death) Selected ^= slot;
            else if (Enabled(LibraryMode.Death)) Selected = (Selected & ~STRICT) | LibraryMode.Perfect;
            else if (Enabled(LibraryMode.Perfect)) Selected &= ~STRICT;
            else Selected |= LibraryMode.Death;
        }

        internal static string Title(LibraryMode mode) => mode switch
        {
            LibraryMode.Auto => AutoTitle,
            LibraryMode.Practice => L.T("练习"),
            LibraryMode.ConstantScroll => L.T("无变速"),
            LibraryMode.Perfect => L.T("完美"),
            _ => L.T("死亡")
        };

        internal static string Description(LibraryMode mode) => mode switch
        {
            LibraryMode.Auto => L.T("由系统完成整首演奏，用来观看谱面"),
            LibraryMode.Practice => L.T("全曲练习，可调整倍速和进度"),
            LibraryMode.ConstantScroll => L.T("忽略谱面里的变速，音符匀速下落"),
            LibraryMode.Perfect => L.T("出现非 PERFECT 判定就立即重试 · 再点一次关闭"),
            _ => Enabled(LibraryMode.Death)
                ? L.T("断连时立即失败 · 再点一次切到「{0}」", Title(LibraryMode.Perfect))
                : L.T("断连时立即失败")
        };

        /// <summary>Why a <see cref="Locked"/> mode cannot be switched on.</summary>
        internal static string LockReason(LibraryMode mode) => (mode & STRICT) != 0
            ? L.T("不能与「{0}」或「{1}」同时开启", AutoTitle, Title(LibraryMode.Practice))
            : L.T("不能与「{0}」或「{1}」同时开启", Title(LibraryMode.Death), Title(LibraryMode.Perfect));

        internal static Color32 Tint(LibraryMode mode) => mode switch
        {
            LibraryMode.Auto => LibraryTheme.Colors.ModeAuto,
            LibraryMode.Practice => LibraryTheme.Colors.ModePractice,
            LibraryMode.ConstantScroll => LibraryTheme.Colors.ModeConstantScroll,
            LibraryMode.Perfect => LibraryTheme.Colors.ModePerfect,
            _ => LibraryTheme.Colors.ModeDeath
        };

        internal static LibraryIcon Icon(LibraryMode mode) => mode switch
        {
            LibraryMode.Auto => LibraryIcon.ModeAuto,
            LibraryMode.Practice => LibraryIcon.ModePractice,
            LibraryMode.ConstantScroll => LibraryIcon.ModeConstantScroll,
            LibraryMode.Perfect => LibraryIcon.Star,
            _ => LibraryIcon.ModeDeath
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => Selected = LibraryMode.None;

        internal static bool SpeedFollows
        {
            get => PlayerPrefs.GetInt("practice.speedFollows", 1) == 1;
            set => PlayerPrefs.SetInt("practice.speedFollows", value ? 1 : 0);
        }
        internal static bool JudgmentFollows
        {
            get => PlayerPrefs.GetInt("practice.judgmentFollows", 1) == 1;
            set => PlayerPrefs.SetInt("practice.judgmentFollows", value ? 1 : 0);
        }
        // The decoded chart supplies its actual lower bound at boot, including any pre-BGM notes.
        internal static PracticePlan FullSong() => Plan(double.MinValue, null, PracticeForm.ReadSequence(L.T("全曲练习"), "1x"), true);

        /// <summary>A saved clip played as written: the ordinary pause menu, a covered transition before every pass, then over again.</summary>
        internal static PracticePlan Clip(double from, double? to, PracticeTemplate sequence, bool useLeadIn = false) =>
            new PracticePlan(from, to, PracticeForm.WithoutRests(sequence), ClipPassOverlay.Create, SpeedFollows, JudgmentFollows, false,
                PracticePlanKind.Clip) { UseClipLeadIn = useLeadIn };

        internal static PracticePlan MistakePractice(PlayResult result, OpenSekai.Shared.Scoring.MistakeSection section,
            int? queueIndex = null)
        {
            const double TAIL_SECONDS = 0.6d;
            double from = Math.Max(result.Mistakes.Start, section.Start);
            double to = Math.Min(result.Mistakes.End, section.End + TAIL_SECONDS);
            return ReviewedClip(from, to, new MistakePracticeReview(result, section) { QueueIndex = queueIndex });
        }

        internal static PracticePlan RelatedPractice(PlayResult result, OpenSekai.Shared.Scoring.MistakeSection section,
            string chartHash, string title, double from, double to) =>
            ReviewedClip(from, to, new MistakePracticeReview(result, section, chartHash, title,
                new OpenSekai.Shared.Scoring.MistakeSection(from, to, default)));

        internal static PracticePlan GhostPractice(PlayResult result, OpenSekai.Shared.Scoring.GhostSection section, int index)
        {
            double from = section.StartMs / 1000d - result.GhostAudioTimeAtChartZero;
            double end = section.EndMs / 1000d - result.GhostAudioTimeAtChartZero;
            var selected = new OpenSekai.Shared.Scoring.MistakeSection(from, end, default);
            var review = new MistakePracticeReview(result, selected, result.GhostReplay.ChartKey, null, selected)
                { GhostSectionIndex = index };
            return ReviewedClip(from, end + .6d, review);
        }

        private static PracticePlan ReviewedClip(double from, double to, MistakePracticeReview review)
        {
            var template = PracticeForm.ReadSequence(L.T("练难段"), "0.8x, 0.9x, 1x");
            return new PracticePlan(from, to, template, ClipPassOverlay.Create, SpeedFollows, JudgmentFollows, false,
                PracticePlanKind.Clip) { Review = review, UseClipLeadIn = true };
        }

        /// <summary>
        /// The whole chart held still, for choosing a clip's range on it. <paramref name="save"/>
        /// receives the range the player keeps; its end is null when it runs to the chart's end.
        /// </summary>
        internal static PracticePlan Pick(double from, double? to, System.Action<double, double?> save) =>
            new PracticePlan(double.MinValue, null, PracticeForm.ReadSequence(L.T("选取片段"), "1x"),
                (parent, controls) => ClipRangePicker.Create(parent, controls, from, to, save), true, true, false, PracticePlanKind.Pick);

        internal static PracticePlan Plan(double from, double? to, PracticeTemplate sequence, bool recordResult = false) =>
            new PracticePlan(from, to, sequence, recordResult ? PracticeLiveControls.CreateForSong : PracticeLiveControls.Create, SpeedFollows, JudgmentFollows, recordResult);
    }

    /// <summary>
    /// The 游玩模式 card: one row per mode, each led by a square icon in the mode's own color. A
    /// mode that is on tints its whole row with that color, the way 删除曲包 turns red once armed.
    /// 练习 opens two switches under its row while it is on.
    /// </summary>
    internal sealed class LibraryModePanel : IDisposable
    {
        private const float CARD_WIDTH = 850f;
        private const float OPTION_INDENT = 32f;

        private readonly LibraryModal _modal;
        private readonly List<LibraryModeRow> _rows = new List<LibraryModeRow>();
        private readonly List<LibraryModeOption> _options = new List<LibraryModeOption>();

        private LibraryMode? _shownModes;

        /// <param name="changed">Runs after a tap changes the selected modes.</param>
        internal LibraryModePanel(RectTransform parent, Action changed)
        {
            RectTransform root = LibraryUi.CreateRect("ModeSelection", parent);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(CARD_WIDTH, 680f), L.T("游玩模式"), Close, withSubtitle: true);
            foreach (LibraryMode mode in LibraryModes.All)
            {
                _rows.Add(new LibraryModeRow(_modal.Body, mode, changed));
            }

            Color32 tint = LibraryModes.Tint(LibraryMode.Practice);
            _options.Add(new LibraryModeOption(_modal.Body, "SpeedFollows", L.T("下落速度跟随倍速"), tint,
                () => LibraryModes.SpeedFollows, value => LibraryModes.SpeedFollows = value));
            _options.Add(new LibraryModeOption(_modal.Body, "JudgmentFollows", L.T("判定窗口跟随倍速"), tint,
                () => LibraryModes.JudgmentFollows, value => LibraryModes.JudgmentFollows = value));
            _modal.Close();
        }

        internal bool IsOpen => _modal.IsOpen;

        internal void Open()
        {
            if (_shownModes != LibraryModes.Selected) Refresh();
            else foreach (var option in _options) option.RefreshValue();
            _modal.Open();
        }

        internal void Close() => _modal.Close();

        /// <summary>Lays the rows out again and recolors them from <see cref="LibraryModes.Selected"/>.</summary>
        internal void Refresh()
        {
            _shownModes = LibraryModes.Selected;
            bool practice = LibraryModes.Enabled(LibraryMode.Practice);
            float top = 0f;
            foreach (LibraryModeRow row in _rows)
            {
                row.Refresh(top);
                top += LibraryModeRow.HEIGHT + LibraryModeRow.GAP;
                if (row.Mode != LibraryMode.Practice)
                {
                    continue;
                }

                foreach (LibraryModeOption option in _options)
                {
                    option.Refresh(practice, OPTION_INDENT, top);
                    if (practice)
                    {
                        top += LibraryModeOption.HEIGHT + LibraryModeRow.GAP;
                    }
                }
            }

            float height = top - LibraryModeRow.GAP;
            _modal.FitToBody(_ => height);
            bool unranked = LibraryModes.Unranked;
            _modal.Subtitle.text = unranked ? LibraryModes.UnrankedHint : L.T("可以同时开启多个模式");
            _modal.Subtitle.color = unranked ? LibraryTheme.Colors.Warning : LibraryTheme.Colors.TextMuted;
        }

        public void Dispose()
        {
            foreach (LibraryModeRow row in _rows) row.Dispose();
            foreach (LibraryModeOption option in _options) option.Dispose();
            _modal.Dispose();
        }
    }

    /// <summary>
    /// One mode on the mode card: a square icon tile, the mode's name, one line saying what it does
    /// and its state. Off, only the tile carries the mode's color; on, the tile fills with it and
    /// the row, its outline and its text take it too.
    /// </summary>
    internal sealed class LibraryModeRow : IDisposable
    {
        internal const float HEIGHT = 104f;
        internal const float GAP = 12f;
        internal const float TILE_RADIUS = 0.22f;
        private const float TILE_SIZE = 64f;
        private const float STATE_WIDTH = 96f;

        private readonly RectTransform _row;
        private readonly Button _button;
        private readonly CanvasGroup _group;
        private readonly Image _background;
        private readonly Image _outline;
        private readonly Image _tile;
        private readonly Image _icon;
        private readonly TextMeshProUGUI _title;
        private readonly TextMeshProUGUI _body;
        private readonly TextMeshProUGUI _state;
        private MotionHandle _popMotion;

        /// <summary>The row's slot. What it shows is <see cref="LibraryModes.Shown"/> of it.</summary>
        internal LibraryMode Mode { get; }

        internal LibraryModeRow(RectTransform parent, LibraryMode mode, Action changed)
        {
            Mode = mode;
            Color32 tint = LibraryModes.Tint(mode);

            // The tap picks its own sound: on and off do not sound alike.
            _button = LibraryWidgets.PillButton(
                mode.ToString(), parent, string.Empty, null, 0f, HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.None);
            _button.onClick.AddListener(() =>
            {
                LibraryModes.Toggle(mode);
                bool on = LibraryModes.Enabled(LibraryModes.Shown(mode));
                UiSound.Play(on ? UiCue.ToggleOn : UiCue.ToggleOff);
                changed?.Invoke();
                Pop(on);
            });
            _background = (Image)_button.targetGraphic;
            _background.sprite = LibraryShapes.RoundedRect(LibraryTheme.Radius.ROW);
            _row = _background.rectTransform;
            _group = _row.gameObject.AddComponent<CanvasGroup>();

            _outline = LibraryWidgets.Shape("Outline", _row,
                LibraryShapes.Ring(LibraryTheme.Radius.ROW, 1f), LibraryTheme.Colors.Hairline);
            LibraryUi.Stretch(_outline.rectTransform);

            _tile = LibraryWidgets.Panel("Tile", _row, TILE_SIZE * TILE_RADIUS, tint);
            LibraryWidgets.Place(_tile.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(20f + TILE_SIZE * 0.5f, 0f), new Vector2(TILE_SIZE, TILE_SIZE));
            _icon = LibraryWidgets.Icon(_tile.transform, LibraryModes.Icon(mode), tint, 38f);

            float textLeft = 20f + TILE_SIZE + 22f;
            float textRight = 24f + STATE_WIDTH + 12f;
            _title = LibraryWidgets.Label("Title", _row, LibraryModes.Title(mode), 24f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            _title.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            _title.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            _title.rectTransform.offsetMin = new Vector2(textLeft, 2f);
            _title.rectTransform.offsetMax = new Vector2(-textRight, 36f);
            _body = LibraryWidgets.Label("Body", _row, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            _body.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            _body.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            _body.rectTransform.offsetMin = new Vector2(textLeft, -32f);
            _body.rectTransform.offsetMax = new Vector2(-textRight, -4f);

            _state = LibraryWidgets.Label("State", _row, string.Empty, LibraryTheme.FontSize.CAPTION, tint,
                FontStyles.Bold, TextAlignmentOptions.Right);
            LibraryWidgets.Place(_state.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-24f, 0f), new Vector2(STATE_WIDTH, 28f));
        }

        /// <param name="top">Distance from the top of the card's body.</param>
        internal void Refresh(float top)
        {
            LibraryWidgets.TopStrip(_row, 0f, 0f, top, HEIGHT);
            LibraryMode shown = LibraryModes.Shown(Mode);
            Color32 tint = LibraryModes.Tint(shown);
            bool on = LibraryModes.Enabled(shown);
            bool locked = LibraryModes.Locked(Mode);
            _button.interactable = !locked;
            _group.alpha = locked ? 0.38f : 1f;

            _background.color = on ? WithAlpha(tint, 36) : LibraryTheme.Colors.Control;
            _outline.color = on ? WithAlpha(tint, 110) : LibraryTheme.Colors.Hairline;
            _tile.color = on ? tint : WithAlpha(tint, 40);
            _icon.sprite = LibraryShapes.Icon(LibraryModes.Icon(shown));
            _icon.color = on ? LibraryTheme.Colors.TextOnAccent : tint;
            _title.text = LibraryModes.Title(shown);
            _title.color = on ? tint : LibraryTheme.Colors.TextPrimary;
            _body.text = locked ? LibraryModes.LockReason(Mode) : LibraryModes.Description(shown);
            _body.color = on ? tint : LibraryTheme.Colors.TextMuted;
            _state.text = on ? L.T("已开启") : locked ? L.T("互斥") : string.Empty;
            _state.color = on ? tint : LibraryTheme.Colors.TextMuted;
        }

        /// <summary>The tile springs as its mode goes on or steps to the next one, and settles quietly as it goes off.</summary>
        private void Pop(bool on)
        {
            _popMotion.TryCancel();
            Transform tile = _tile.transform;
            tile.localScale = Vector3.one * (on ? 0.8f : 0.94f);
            _popMotion = LMotion.Create(tile.localScale, Vector3.one, LibraryTheme.Motion.STANDARD)
                .WithEase(on ? LibraryTheme.Motion.SELECT_EASE : LibraryTheme.Motion.ENTER_EASE)
                .BindToLocalScale(tile);
        }

        public void Dispose() => _popMotion.TryCancel();

        internal static Color32 WithAlpha(Color32 color, byte alpha)
        {
            color.a = alpha;
            return color;
        }
    }

    /// <summary>A switch under a mode's row, shown only while that mode is on; its track takes the mode's color.</summary>
    internal sealed class LibraryModeOption : IDisposable
    {
        internal const float HEIGHT = 60f;
        private const float SWITCH_WIDTH = 56f;
        private const float SWITCH_HEIGHT = 32f;
        private const float KNOB = 24f;

        private readonly RectTransform _line;
        private readonly Image _track;
        private readonly RectTransform _knob;
        private readonly Color32 _tint;
        private readonly Func<bool> _get;
        private MotionHandle _motion;

        internal LibraryModeOption(RectTransform parent, string name, string label, Color32 tint, Func<bool> get, Action<bool> set)
        {
            _tint = tint;
            _get = get;
            Image line = LibraryWidgets.Panel(name, parent, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
            line.raycastTarget = true;
            _line = line.rectTransform;
            TextMeshProUGUI text = LibraryWidgets.Label("Label", _line, label, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.Inset(text.rectTransform, 24f, 0f, SWITCH_WIDTH + 36f, 0f);
            _track = LibraryWidgets.Panel("Switch", _line, SWITCH_HEIGHT * 0.5f, LibraryTheme.Colors.ControlActive);
            LibraryWidgets.Place(_track.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-20f, 0f), new Vector2(SWITCH_WIDTH, SWITCH_HEIGHT));
            Image knob = LibraryWidgets.Panel("Knob", _track.transform, KNOB * 0.5f, LibraryTheme.Colors.TextPrimary);
            _knob = knob.rectTransform;
            LibraryWidgets.Place(_knob, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(KNOB, KNOB));

            Button button = line.gameObject.AddComponent<Button>();
            button.targetGraphic = line;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() =>
            {
                set(!get());
                UiSound.Play(get() ? UiCue.ToggleOn : UiCue.ToggleOff);
                Apply(true);
            });
        }

        internal void Refresh(bool shown, float indent, float top)
        {
            _line.gameObject.SetActive(shown);
            LibraryWidgets.TopStrip(_line, indent, 0f, top, HEIGHT);
            Apply(false);
        }

        internal void RefreshValue() => Apply(false);

        private void Apply(bool animate)
        {
            bool on = _get();
            _track.color = on ? _tint : LibraryTheme.Colors.ControlActive;
            float x = on ? SWITCH_WIDTH - KNOB - 4f : 4f;
            _motion.TryCancel();
            if (animate)
            {
                _motion = LMotion.Create(_knob.anchoredPosition.x, x, LibraryTheme.Motion.STANDARD)
                    .WithEase(LibraryTheme.Motion.SELECT_EASE)
                    .BindToAnchoredPositionX(_knob);
            }
            else
            {
                _knob.anchoredPosition = new Vector2(x, 0f);
            }
        }

        public void Dispose() => _motion.TryCancel();
    }
}
