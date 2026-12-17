using System;
using System.Collections.Generic;
using LitMotion;
using LitMotion.Extensions;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Layout and binding of the 剪辑 page. On the left, the saved clips under the song each belongs
    /// to, each with its range, length and sequence; on the right, the editor: the chart, the range
    /// (选取片段 to choose it on the chart, then 开始, 结束 and how long that is), the two options a
    /// practice runs with, the sequence with its steps drawn out as it is typed, the saved templates,
    /// and 删除, 保存剪辑 and 开始练习 along the bottom. Sizes are canvas units at the 1920×1080 reference.
    /// </summary>
    internal sealed class ClipsView : IDisposable
    {
        private const float LEFT_WIDTH = 600f;
        private const float COLUMN_GAP = 28f;
        private static float CARD_RADIUS => LibraryTheme.Radius.CARD;
        private const float PAD = 32f;
        private const float HEADER_HEIGHT = 46f;
        private const float ROW_HEIGHT = 92f;
        private const float ROW_GAP = 8f;
        private const float GROUP_GAP = 14f;
        private const float SONG_HEIGHT = 104f;
        private const float FIELD_HEIGHT = 64f;
        private const float CAPTION = 34f;
        private const float SECTION_GAP = 26f;
        private const float STEP_HEIGHT = 44f;
        private const float CHIP_HEIGHT = 52f;
        private const float TEMPLATE_DELETE = 40f;
        private const float FOOTER = 120f;
        private const float SWITCH_WIDTH = 64f;
        private const float SWITCH_HEIGHT = 36f;
        private const float KNOB = 28f;
        private const float SUMMARY_WIDTH = 300f;

        private static Color32 Tint => HomeTheme.Colors.Violet;

        private readonly ClipsScreen _screen;
        private RectTransform _root;
        private CanvasGroup _leftGroup;
        private RectTransform _leftCard;
        private CanvasGroup _rightGroup;
        private RectTransform _rightCard;
        private TextMeshProUGUI _listCount;
        private RectTransform _listContent;
        private ScrollRect _listScroll;
        private TextMeshProUGUI _listEmpty;
        private readonly List<GroupHeader> _headers = new List<GroupHeader>();
        private readonly List<ClipRow> _rows = new List<ClipRow>();

        private Image _songDisc;
        private Image _songGlyph;
        private TextMeshProUGUI _songTitle;
        private TextMeshProUGUI _songMeta;
        private RectTransform _stateTag;
        private TextMeshProUGUI _songAction;
        private TMP_InputField _from;
        private TMP_InputField _to;
        private TextMeshProUGUI _length;
        private TextMeshProUGUI _lengthUnit;
        private TMP_InputField _sequence;
        private RectTransform _steps;
        private readonly List<RectTransform> _stepChips = new List<RectTransform>();
        private TextMeshProUGUI _sequenceError;
        private TextMeshProUGUI _summary;
        private PracticeTemplate _shownSequence;
        private RectTransform _templateContent;
        private ScrollRect _templateScroll;
        private TextMeshProUGUI _templatesEmpty;
        private readonly List<Button> _templateChips = new List<Button>();
        private TMP_InputField _templateName;
        private Button _delete;
        private Button _save;
        private Button _start;
        private Button _pick;
        private readonly List<Switch> _switches = new List<Switch>();
        private MotionHandle _enter;

        /// <param name="stepwise">Leave the build to the owner, a piece per step, through <see cref="Steps"/>.</param>
        internal ClipsView(RectTransform parent, ClipsScreen screen, bool stepwise = false)
        {
            _screen = screen;
            Steps = Build(parent, screen);
            if (!stepwise) LibraryUi.RunSteps(Steps);
        }

        /// <summary>The build, a piece per step; the page is usable once it has run to the end.</summary>
        internal IEnumerator<object> Steps { get; }

        private IEnumerator<object> Build(RectTransform parent, ClipsScreen screen)
        {
            _root = LibraryUi.CreateRect("ClipsPage", parent);
            LibraryUi.Stretch(_root);

            RectTransform bar = ServerWidgets.TopBar(_root, L.T("剪辑"), screen.Back, screen.OpenSettings, out _, out TextMeshProUGUI subtitle,
                out float rightInset);
            subtitle.text = L.T("剪辑保存谱面片段和练习序列。开始练习后按序列逐遍演奏，成绩不写入游玩历史。");
            float height = LibraryTheme.Layout.CONTROL_HEIGHT;
            const float CREATE_WIDTH = 212f;
            Button create = ServerWidgets.LabelledButton(bar, "NewClip", L.T("新建剪辑"), LibraryIcon.Add, screen.NewClip, CREATE_WIDTH, height,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.Open);
            LibraryWidgets.Place((RectTransform)create.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-rightInset, 0f),
                new Vector2(CREATE_WIDTH, height));

            float margin = LibraryTheme.Spacing.PAGE_MARGIN;
            RectTransform body = LibraryUi.CreateRect("Body", _root);
            LibraryWidgets.Inset(body, margin, 48f, margin, LibraryTheme.Layout.TOP_BAR_HEIGHT + 8f);
            Vector2 topLeft = new Vector2(0f, 1f);

            yield return null;
            // ---------------------------------------------------------------- the clips
            RectTransform left = LibraryUi.CreateRect("Left", body);
            left.anchorMin = Vector2.zero;
            left.anchorMax = new Vector2(0f, 1f);
            left.pivot = new Vector2(0f, 0.5f);
            left.offsetMin = Vector2.zero;
            left.offsetMax = new Vector2(LEFT_WIDTH, 0f);
            _leftGroup = left.gameObject.AddComponent<CanvasGroup>();
            _leftCard = left;
            RectTransform listCard = Card(left, "ListCard");
            TextMeshProUGUI listTitle = LibraryWidgets.Label("Title", listCard, L.T("我的剪辑"), 26f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.TopStrip(listTitle.rectTransform, PAD, PAD, 26f, 40f);
            _listCount = LibraryWidgets.Label("Count", listCard, string.Empty, 18f, LibraryTheme.Colors.TextMuted, FontStyles.Normal,
                TextAlignmentOptions.Right);
            LibraryWidgets.TopStrip(_listCount.rectTransform, 200f, PAD, 32f, 30f);
            RectTransform listArea = LibraryUi.CreateRect("ListArea", listCard);
            LibraryWidgets.Inset(listArea, 16f, 16f, 16f, 84f);
            _listContent = PackWidgets.Scroll(listArea, out _listScroll);
            _listEmpty = PackWidgets.Paragraph(listArea, "Empty", string.Empty, 20f, LibraryTheme.Colors.TextMuted);
            _listEmpty.alignment = TextAlignmentOptions.Center;
            LibraryWidgets.Inset(_listEmpty.rectTransform, 24f, 0f, 24f, 120f);

            yield return null;
            // ---------------------------------------------------------------- the editor
            RectTransform right = LibraryUi.CreateRect("Right", body);
            LibraryWidgets.Inset(right, LEFT_WIDTH + COLUMN_GAP, 0f, 0f, 0f);
            _rightGroup = right.gameObject.AddComponent<CanvasGroup>();
            _rightCard = right;
            RectTransform editor = Card(right, "Editor");
            float top = 28f;

            // The chart: the whole line opens the picker.
            Image song = LibraryWidgets.Panel("Song", editor, 22f, LibraryTheme.Colors.Control);
            song.raycastTarget = true;
            LibraryWidgets.Outline(song, 22f);
            LibraryWidgets.TopStrip(song.rectTransform, PAD, PAD, top, SONG_HEIGHT);
            Button songButton = song.gameObject.AddComponent<Button>();
            songButton.targetGraphic = song;
            songButton.transition = Selectable.Transition.None;
            songButton.onClick.AddListener(screen.PickChart);
            UiSound.Bind(songButton, UiCue.Open);
            LibraryPressFeedback.Attach(song.gameObject, null, 0.99f);
            _songDisc = LibraryWidgets.Panel("Disc", song.transform, 34f, HomeTheme.Colors.WithAlpha(Tint, 46));
            LibraryWidgets.Place(_songDisc.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(18f, 0f), new Vector2(68f, 68f));
            _songGlyph = LibraryWidgets.Icon(_songDisc.transform, LibraryIcon.Wave, Color.Lerp(Tint, Color.white, 0.4f), 34f);
            _songTitle = PackWidgets.UserLabel("SongTitle", song.transform, string.Empty, 27f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.Inset(_songTitle.rectTransform, 106f, SONG_HEIGHT * 0.5f - 2f, 380f, 0f);
            _songTitle.alignment = TextAlignmentOptions.BottomLeft;
            _songMeta = PackWidgets.UserLabel("SongMeta", song.transform, string.Empty, 18f, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.Inset(_songMeta.rectTransform, 106f, 0f, 380f, SONG_HEIGHT * 0.5f + 6f);
            _songMeta.alignment = TextAlignmentOptions.TopLeft;
            Image action = LibraryWidgets.Panel("Change", song.transform, 26f, LibraryTheme.Colors.ControlActive);
            LibraryWidgets.Place(action.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-24f, 0f), new Vector2(168f, 52f));
            _songAction = LibraryWidgets.Label("Label", action.transform, L.T("更换谱面"), 19f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold,
                TextAlignmentOptions.Center);
            LibraryUi.Stretch(_songAction.rectTransform);
            _stateTag = PackWidgets.Tag(song.transform, L.T("新剪辑"), HomeTheme.Colors.Periwinkle, out float tagWidth, 32f);
            LibraryWidgets.Place(_stateTag, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-208f, 0f), new Vector2(tagWidth, 32f));
            top += SONG_HEIGHT + SECTION_GAP;

            yield return null;
            // The range on the left, the practice's two options on the right.
            // Choosing it on the chart leads the line, in the page's color; the typed seconds beside it adjust.
            RectTransform range = Section(editor, "Range", 0f, 0.62f, top, CAPTION + FIELD_HEIGHT + 34f);
            Caption(range, L.T("片段"), 0f, 0.33f);
            Caption(range, L.T("开始"), 0.36f, 0.57f);
            Caption(range, L.T("结束"), 0.62f, 0.83f);
            Caption(range, L.T("时长"), 0.86f, 1f);
            _pick = ServerWidgets.LabelledButton(range, "PickRange", L.T("选取片段"), LibraryIcon.Clock, screen.PickRange, 200f, FIELD_HEIGHT,
                Tint, LibraryTheme.Colors.TextPrimary, UiCue.None, 22f);
            Strip((RectTransform)_pick.transform, 0f, 0.33f, CAPTION, FIELD_HEIGHT);
            _from = Field(range, "From", L.T("开头"), 0.36f, 0.57f);
            TextMeshProUGUI arrow = LibraryWidgets.Label("Arrow", range, "→", 26f, LibraryTheme.Colors.TextMuted, FontStyles.Normal,
                TextAlignmentOptions.Center);
            Strip(arrow.rectTransform, 0.57f, 0.62f, CAPTION, FIELD_HEIGHT);
            _to = Field(range, "To", L.T("谱尾"), 0.62f, 0.83f);
            _length = LibraryWidgets.Label("Length", range, "—", 40f, LibraryTheme.Colors.TextPrimary);
            LibraryUi.UseCondensedFont(_length);
            _length.overflowMode = TextOverflowModes.Overflow;
            _length.alignment = TextAlignmentOptions.Left;
            Strip(_length.rectTransform, 0.86f, 1f, CAPTION, FIELD_HEIGHT);
            _lengthUnit = LibraryWidgets.Label("Unit", range, L.T("秒"), 18f, LibraryTheme.Colors.TextMuted);
            _lengthUnit.alignment = TextAlignmentOptions.Left;
            Strip(_lengthUnit.rectTransform, 0.86f, 1f, CAPTION, FIELD_HEIGHT);
            TextMeshProUGUI rangeHint = LibraryWidgets.Label("Hint", range, L.T("点「选取片段」在谱面上拖动起止点；也可以直接输入 62.5 或 1:02.5 微调"), 17f,
                LibraryTheme.Colors.TextMuted);
            Strip(rangeHint.rectTransform, 0f, 1f, CAPTION + FIELD_HEIGHT + 8f, 26f);
            _from.onValueChanged.AddListener(_ => OnRangeEdited());
            _to.onValueChanged.AddListener(_ => OnRangeEdited());

            RectTransform options = Section(editor, "Options", 0.65f, 1f, top, CAPTION + FIELD_HEIGHT + 34f);
            Caption(options, L.T("练习设置"), 0f, 1f);
            AddSwitch(options, "SpeedFollows", L.T("下落速度跟随倍速"), 0, () => LibraryModes.SpeedFollows, value => LibraryModes.SpeedFollows = value);
            AddSwitch(options, "JudgmentFollows", L.T("判定窗口跟随倍速"), 1, () => LibraryModes.JudgmentFollows,
                value => LibraryModes.JudgmentFollows = value);
            top += CAPTION + FIELD_HEIGHT + 34f + SECTION_GAP + 10f;

            yield return null;
            // The sequence, with its steps drawn out under it.
            RectTransform sequence = Section(editor, "SequenceSection", 0f, 1f, top, CAPTION + FIELD_HEIGHT + 12f + STEP_HEIGHT);
            Caption(sequence, L.T("练习序列"), 0f, 0.4f);
            TextMeshProUGUI sequenceHint = LibraryWidgets.Label("Hint", sequence, L.T("每一遍的倍速以 x 结尾，用逗号隔开"), 17f,
                LibraryTheme.Colors.TextMuted, FontStyles.Normal, TextAlignmentOptions.Right);
            Strip(sequenceHint.rectTransform, 0.4f, 1f, 0f, CAPTION - 8f);
            _sequence = Field(sequence, "Sequence", L.T("例如 0.5x, 0.7x, 1x"), 0f, 1f);
            _sequence.onValueChanged.AddListener(ShowSteps);
            _steps = LibraryUi.CreateRect("Steps", sequence);
            Strip(_steps, 0f, 1f, CAPTION + FIELD_HEIGHT + 12f, STEP_HEIGHT);
            _steps.offsetMax = new Vector2(-(SUMMARY_WIDTH + 16f), _steps.offsetMax.y);
            _steps.gameObject.AddComponent<RectMask2D>();
            _sequenceError = LibraryWidgets.Label("Error", sequence, string.Empty, 18f, LibraryTheme.Colors.Danger);
            Strip(_sequenceError.rectTransform, 0f, 1f, CAPTION + FIELD_HEIGHT + 12f, STEP_HEIGHT);
            _sequenceError.rectTransform.offsetMax = new Vector2(-(SUMMARY_WIDTH + 16f), _sequenceError.rectTransform.offsetMax.y);
            _summary = LibraryWidgets.Label("Summary", sequence, string.Empty, 19f, LibraryTheme.Colors.TextSecondary, FontStyles.Normal,
                TextAlignmentOptions.Right);
            _summary.richText = true;
            // The right end of the steps' line.
            Strip(_summary.rectTransform, 1f, 1f, CAPTION + FIELD_HEIGHT + 12f, STEP_HEIGHT);
            _summary.rectTransform.offsetMin = new Vector2(-SUMMARY_WIDTH, _summary.rectTransform.offsetMin.y);
            top += CAPTION + FIELD_HEIGHT + 12f + STEP_HEIGHT + SECTION_GAP;

            yield return null;
            // The saved templates, and saving the sequence as one.
            RectTransform templates = Section(editor, "Templates", 0f, 1f, top, CAPTION + CHIP_HEIGHT);
            Caption(templates, L.T("练习模板 · 点按套用，点 × 删除"), 0f, 0.5f);
            const float NAME_WIDTH = 280f;
            // 存为模板 grows with its label (プリセット保存) between these widths; the chips give up the room.
            const float SAVE_MIN_WIDTH = 160f;
            const float SAVE_MAX_WIDTH = 232f;
            Button saveTemplate = ServerWidgets.LabelledButton(templates, "SaveTemplate", L.T("存为模板"), LibraryIcon.Add, screen.SaveTemplate,
                SAVE_MAX_WIDTH, CHIP_HEIGHT, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None, 19f);
            float saveWidth = ServerWidgets.FitLabelledButton(saveTemplate, LibraryIcon.Add, SAVE_MIN_WIDTH, SAVE_MAX_WIDTH);
            LibraryWidgets.Outline((Image)saveTemplate.targetGraphic, CHIP_HEIGHT * 0.5f);
            LibraryWidgets.Place((RectTransform)saveTemplate.transform, Vector2.one, Vector2.one, new Vector2(0f, -CAPTION),
                new Vector2(saveWidth, CHIP_HEIGHT));
            RectTransform chips = LibraryUi.CreateRect("Chips", templates);
            chips.anchorMin = new Vector2(0f, 1f);
            chips.anchorMax = new Vector2(1f, 1f);
            chips.pivot = new Vector2(0f, 1f);
            chips.offsetMin = new Vector2(0f, -CAPTION - CHIP_HEIGHT);
            chips.offsetMax = new Vector2(-(NAME_WIDTH + saveWidth + 28f), -CAPTION);
            _templateContent = HorizontalScroll(chips, out _templateScroll);
            _templatesEmpty = LibraryWidgets.Label("Empty", chips, L.T("还没有练习模板。可将当前序列存为模板。"), 18f, LibraryTheme.Colors.TextMuted);
            LibraryUi.Stretch(_templatesEmpty.rectTransform);
            _templateName = LibraryWidgets.TextField("TemplateName", templates, CHIP_HEIGHT, L.T("模板名称"), LibraryIcon.Tag, 20f);
            _templateName.textComponent.richText = false;
            _templateName.characterLimit = 24;
            LibraryWidgets.Place((RectTransform)_templateName.transform, Vector2.one, Vector2.one,
                new Vector2(-(saveWidth + 12f), -CAPTION), new Vector2(NAME_WIDTH, CHIP_HEIGHT));
            _templateName.onValueChanged.AddListener(_ => DanWidgets.SetFieldError(_templateName, false));

            yield return null;
            // Along the bottom: the clip's own buttons on the left, the practice on the right.
            Image footerLine = LibraryUi.CreateImage("FooterLine", editor, LibraryTheme.Colors.Hairline);
            footerLine.raycastTarget = false;
            LibraryWidgets.BottomStrip(footerLine.rectTransform, PAD, PAD, FOOTER - 8f, 1f);
            float buttonHeight = LibraryTheme.Layout.PRIMARY_BUTTON_HEIGHT - 4f;
            _start = ServerWidgets.LabelledButton(editor, "Start", L.T("开始练习"), LibraryIcon.Play, screen.StartPractice, 300f, buttonHeight,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None, 24f);
            LibraryWidgets.Place((RectTransform)_start.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-PAD, 18f),
                new Vector2(300f, buttonHeight));
            _save = FooterButton(editor, "SaveClip", L.T("保存剪辑"), LibraryIcon.Check, screen.SaveClip, 0);
            _delete = FooterButton(editor, "Delete", L.T("删除"), LibraryIcon.Trash, screen.RequestDelete, 1);
            ServerWidgets.SetLabelledButton(_delete, L.T("删除"), LibraryIcon.Trash, LibraryTheme.Colors.DangerSurface, LibraryTheme.Colors.Danger);
            ShowSteps(string.Empty);
        }

        internal RectTransform Root => _root;

        internal string From => _from.text;
        internal string To => _to.text;
        internal string Sequence => _sequence.text;
        internal string TemplateName => _templateName.text;

        /// <summary>Redraws the list, the chart line, the templates and the buttons from the screen.</summary>
        internal void Bind()
        {
            BindList();
            BindSong();
            BindTemplates();
            foreach (Switch toggle in _switches) toggle.Apply(false);
            bool saved = _screen.Selected != null;
            PackWidgets.SetTag(_stateTag, saved ? L.T("已保存") : L.T("新剪辑"), saved ? LibraryTheme.Colors.TextSecondary : HomeTheme.Colors.Periwinkle);
            ServerWidgets.SetLabelledButton(_save, saved ? L.T("更新剪辑") : L.T("保存剪辑"), LibraryIcon.Check, LibraryTheme.Colors.Control,
                LibraryTheme.Colors.TextPrimary);
            _delete.gameObject.SetActive(saved);
        }

        /// <summary>Fills the editor's fields; the chart comes from the screen.</summary>
        internal void ShowDraft(ClipDraft draft)
        {
            _from.SetTextWithoutNotify(draft.From ?? string.Empty);
            _to.SetTextWithoutNotify(draft.To ?? string.Empty);
            ShowTemplate(draft.TemplateName, string.IsNullOrWhiteSpace(draft.Sequence) ? "1x" : draft.Sequence);
            OnRangeEdited();
        }

        internal void ShowTemplate(string name, string sequence)
        {
            _templateName.SetTextWithoutNotify(name ?? string.Empty);
            DanWidgets.SetFieldError(_templateName, false);
            _sequence.SetTextWithoutNotify(sequence);
            ShowSteps(sequence);
            BindTemplateSelection();
        }

        /// <summary>What the editor holds, as typed.</summary>
        internal ClipDraft ReadDraft() => new ClipDraft
        {
            ClipId = _screen.Selected?.Id,
            ChartKey = _screen.Song != null ? ClipsScreen.ChartKeyOf(_screen.Song) : _screen.Selected?.ChartKey,
            From = _from.text,
            To = _to.text,
            Sequence = _sequence.text,
            TemplateName = _templateName.text
        };

        internal void MarkRange()
        {
            bool fromBad = !Reads(_from.text);
            DanWidgets.SetFieldError(_from, fromBad);
            DanWidgets.SetFieldError(_to, !fromBad);
        }

        internal void MarkSequence() => DanWidgets.SetFieldError(_sequence, true);

        internal void MarkTemplateName() => DanWidgets.SetFieldError(_templateName, true);

        internal void SetStarting(bool starting)
        {
            PackWidgets.SetEnabled(_start, !starting);
            PackWidgets.SetEnabled(_pick, !starting);
            ServerWidgets.SetLabelledButton(_start, starting ? L.T("正在准备…") : L.T("开始练习"), LibraryIcon.Play, LibraryTheme.Colors.TextPrimary,
                LibraryTheme.Colors.TextOnAccent);
        }

        /// <summary>Scrolls the list so <paramref name="clip"/>'s row is in view.</summary>
        internal void ScrollTo(PracticeClip clip)
        {
            foreach (ClipRow row in _rows)
            {
                if (row.Clip == null || row.Clip.Id != clip.Id || !row.Root.gameObject.activeSelf) continue;
                float viewport = _listScroll.viewport.rect.height;
                float rowTop = -row.Root.anchoredPosition.y;
                float current = _listContent.anchoredPosition.y;
                float target = Mathf.Clamp(current, rowTop + ROW_HEIGHT - viewport, rowTop);
                float max = Mathf.Max(0f, _listContent.sizeDelta.y - viewport);
                _listContent.anchoredPosition = new Vector2(0f, Mathf.Clamp(target, 0f, max));
                return;
            }
        }

        internal void PlayEnter()
        {
            _enter.TryCancel();
            _enter = LMotion.Create(0f, 1f, 0.62f)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() => ApplyEnter(1f))
                .WithOnCancel(() => ApplyEnter(1f))
                .Bind(ApplyEnter);
        }

        public void Dispose()
        {
            _enter.TryCancel();
            foreach (Switch toggle in _switches) toggle.Dispose();
        }

        internal void BindTemplates()
        {
            IReadOnlyList<PracticeTemplate> templates = _screen.Templates;
            while (_templateChips.Count < templates.Count)
            {
                int index = _templateChips.Count;
                Button chip = LibraryWidgets.PillButton("Template" + index, _templateContent, string.Empty,
                    () => _screen.ApplyTemplate(_screen.Templates[index]), 100f, CHIP_HEIGHT, LibraryTheme.Colors.Control,
                    LibraryTheme.Colors.TextPrimary, 19f, FontStyles.Bold, UiCue.None);
                RectTransform rect = (RectTransform)chip.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
                rect.pivot = new Vector2(0f, 0.5f);
                chip.GetComponentInChildren<TextMeshProUGUI>().richText = false;
                // The name gives way to the × at the chip's right end.
                ((RectTransform)chip.transform.Find("Label")).offsetMax = new Vector2(-(TEMPLATE_DELETE - 10f), 0f);
                Image delete = LibraryUi.CreateImage("Delete", chip.transform, Color.clear);
                delete.raycastTarget = true;
                LibraryWidgets.Place(delete.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-4f, 0f),
                    new Vector2(TEMPLATE_DELETE, CHIP_HEIGHT));
                Image cross = LibraryWidgets.Icon(delete.transform, LibraryIcon.Close, LibraryTheme.Colors.TextMuted, 16f);
                cross.raycastTarget = false;
                var deleteButton = delete.gameObject.AddComponent<Button>();
                deleteButton.transition = Selectable.Transition.None;
                deleteButton.onClick.AddListener(() => _screen.DeleteTemplate(_screen.Templates[index]));
                _templateChips.Add(chip);
            }

            float x = 0f;
            for (int i = 0; i < _templateChips.Count; i++)
            {
                Button chip = _templateChips[i];
                bool used = i < templates.Count;
                chip.gameObject.SetActive(used);
                if (!used) continue;
                TextMeshProUGUI label = chip.GetComponentInChildren<TextMeshProUGUI>();
                label.text = templates[i].Name;
                float width = Mathf.Ceil(label.GetPreferredValues(templates[i].Name).x) + 38f + TEMPLATE_DELETE;
                RectTransform rect = (RectTransform)chip.transform;
                rect.sizeDelta = new Vector2(width, CHIP_HEIGHT);
                rect.anchoredPosition = new Vector2(x, 0f);
                x += width + 10f;
            }

            _templateContent.sizeDelta = new Vector2(Mathf.Max(0f, x - 10f), 0f);
            _templatesEmpty.gameObject.SetActive(templates.Count == 0);
            BindTemplateSelection();
        }

        // ---------------------------------------------------------------- binding

        // Prepare concrete rows on the practice home page. BindList still reads the fresh snapshot when opened.
        internal IEnumerable<object> PrepareEntryWidgets(IReadOnlyList<PracticeClip> clips)
        {
            int header = 0;
            for (int i = 0; i < clips.Count; i++)
            {
                if (i == 0 || clips[i - 1].ChartKey != clips[i].ChartKey)
                {
                    if (header >= _headers.Count) _headers.Add(new GroupHeader(_listContent, header));
                    header++;
                    yield return null;
                }
                if (i >= _rows.Count) _rows.Add(new ClipRow(_listContent, i, _screen));
                yield return null;
            }
            int steps = clips.Count == 0 ? 1 : clips[0].Template.Steps.Count;
            while (_stepChips.Count < steps)
            {
                _stepChips.Add(StepChip(_steps, _stepChips.Count));
                yield return null;
            }
        }

        private void BindList()
        {
            IReadOnlyList<PracticeClip> clips = _screen.Records;
            float top = 0f;
            int header = 0;
            int row = 0;
            for (int i = 0; i < clips.Count; i++)
            {
                PracticeClip clip = clips[i];
                if (i == 0 || clips[i - 1].ChartKey != clip.ChartKey)
                {
                    if (i > 0) top += GROUP_GAP;
                    int count = 1;
                    while (i + count < clips.Count && clips[i + count].ChartKey == clip.ChartKey) count++;
                    while (_headers.Count <= header) _headers.Add(new GroupHeader(_listContent, _headers.Count));
                    _headers[header].Bind(clip.Song, count, top);
                    header++;
                    top += HEADER_HEIGHT;
                }

                while (_rows.Count <= row) _rows.Add(new ClipRow(_listContent, _rows.Count, _screen));
                _rows[row].Bind(clip, top);
                row++;
                top += ROW_HEIGHT + ROW_GAP;
            }

            for (int i = 0; i < _headers.Count; i++) _headers[i].Root.gameObject.SetActive(i < header);
            for (int i = 0; i < _rows.Count; i++)
            {
                bool used = i < row;
                _rows[i].Root.gameObject.SetActive(used);
                if (used) _rows[i].SetSelected(_rows[i].Clip == _screen.Selected);
            }

            _listContent.sizeDelta = new Vector2(0f, Mathf.Max(0f, top - ROW_GAP));
            _listCount.text = clips.Count == 0 ? string.Empty
                : L.N("{0} 段", "{0} 段", clips.Count) + "  ·  " + L.N("{0} 张谱面", "{0} 张谱面", header);
            _listEmpty.gameObject.SetActive(clips.Count == 0 || _screen.LoadError != null);
            _listEmpty.text = _screen.LoadError ?? L.T("还没有剪辑。\n在右边选好谱面、设定起止时间，\n保存后就会出现在这里。");
        }

        private void BindSong()
        {
            SongPackageItem song = _screen.Song;
            PracticeClip clip = _screen.Selected;
            if (song != null)
            {
                _songTitle.text = LibraryModel.BuildTitle(song);
                _songTitle.color = LibraryTheme.Colors.TextPrimary;
                int level = LibraryModel.PlayLevelOf(song);
                string charter = song.Entry?.Manifest?.userName;
                _songMeta.text = LibraryModel.DifficultyLabel(song) + (level > 0 ? " Lv." + level : string.Empty)
                    + (string.IsNullOrWhiteSpace(charter) ? string.Empty : "  ·  " + L.T("谱面作者 {0}", charter));
                _songMeta.color = LibraryTheme.Colors.Difficulty(song.Entry?.Manifest?.musicDifficultyType);
                _songAction.text = L.T("更换谱面");
                _songDisc.color = HomeTheme.Colors.WithAlpha(Tint, 46);
                _songGlyph.color = Color.Lerp(Tint, Color.white, 0.4f);
            }
            else if (clip != null)
            {
                _songTitle.text = clip.Song;
                _songTitle.color = LibraryTheme.Colors.TextSecondary;
                _songMeta.text = L.T("曲库里找不到这张谱面，请重新选择");
                _songMeta.color = LibraryTheme.Colors.Danger;
                _songAction.text = L.T("重新选择");
                _songDisc.color = LibraryTheme.Colors.DangerSurface;
                _songGlyph.color = LibraryTheme.Colors.Danger;
            }
            else
            {
                _songTitle.text = L.T("为剪辑选择谱面");
                _songTitle.color = LibraryTheme.Colors.TextSecondary;
                _songMeta.text = L.T("只列出谱面和音乐齐全的曲包");
                _songMeta.color = LibraryTheme.Colors.TextMuted;
                _songAction.text = L.T("选择谱面");
                _songDisc.color = HomeTheme.Colors.Chip;
                _songGlyph.color = LibraryTheme.Colors.TextMuted;
            }
        }

        private void BindTemplateSelection()
        {
            string name = _templateName.text.Trim();
            IReadOnlyList<PracticeTemplate> templates = _screen.Templates;
            for (int i = 0; i < _templateChips.Count && i < templates.Count; i++)
            {
                bool current = templates[i].Name == name && PracticeForm.FormatSequence(templates[i]) == _sequence.text.Trim();
                ((Image)_templateChips[i].targetGraphic).color = current ? HomeTheme.Colors.WithAlpha(Tint, 60) : LibraryTheme.Colors.Control;
                _templateChips[i].GetComponentInChildren<TextMeshProUGUI>().color =
                    current ? Color.Lerp(Tint, Color.white, 0.55f) : (Color)LibraryTheme.Colors.TextPrimary;
            }
        }

        private void OnRangeEdited()
        {
            DanWidgets.SetFieldError(_from, false);
            DanWidgets.SetFieldError(_to, false);
            string length = null;
            try
            {
                (double from, double? to) = PracticeForm.ReadRange(_from.text, _to.text);
                length = to.HasValue ? (to.Value - from).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : null;
            }
            catch (FormatException)
            {
                length = null;
            }

            _length.text = length ?? (!string.IsNullOrWhiteSpace(_to.text) ? "—" : string.IsNullOrWhiteSpace(_from.text) ? L.T("全曲") : L.T("到谱尾"));
            _length.fontSize = length != null ? 40f : 24f;
            _lengthUnit.gameObject.SetActive(length != null);
            float width = length != null ? Mathf.Ceil(_length.GetPreferredValues(length).x) + 6f : 0f;
            _lengthUnit.rectTransform.offsetMin = new Vector2(width, _lengthUnit.rectTransform.offsetMin.y);
            ShowSummary();
        }

        /// <summary>How many times the sequence plays the clip and, when the clip's length is known, how long one round takes.</summary>
        private void ShowSummary()
        {
            if (_shownSequence == null)
            {
                _summary.text = string.Empty;
                return;
            }

            int plays = 0;
            double playing = 0d;
            double? length = null;
            try
            {
                (double from, double? to) = PracticeForm.ReadRange(_from.text, _to.text);
                if (to.HasValue) length = to.Value - from;
            }
            catch (FormatException)
            {
            }

            foreach (PracticeStep step in _shownSequence.Steps)
            {
                plays++;
                if (length.HasValue) playing += length.Value / step.Speed;
            }

            // The covered transition before every pass is left out: it is the same whatever the clip.
            // L10N: {0} is the length of one round of the sequence in seconds, drawn brighter.
            string round = length.HasValue ? L.T("一轮约 {0} 秒", "<color=#F2F4F7>" + Seconds(playing) + "</color>") : string.Empty;
            // L10N: {1} is how many passes the sequence plays, drawn brighter.
            _summary.text = L.N("播放 {1} 遍", "播放 {1} 遍", plays, "<color=#F2F4F7>" + plays + "</color>")
                + (round.Length > 0 ? "  ·  " + round : string.Empty);
        }

        private static string Seconds(double seconds) =>
            (seconds >= 100d ? Math.Round(seconds) : Math.Round(seconds, 1)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Draws the sequence's steps as chips, or why it does not read.</summary>
        private void ShowSteps(string text)
        {
            PracticeTemplate template = null;
            string error = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                try { template = PracticeForm.ReadSequence("预览", text); } // l10n-ignore: the preview's name is never shown
                catch (FormatException exception) { error = exception.Message; }
            }

            DanWidgets.SetFieldError(_sequence, error != null);
            _shownSequence = template;
            ShowSummary();

            int count = template?.Steps.Count ?? 0;
            float x = 0f;
            for (int i = 0; i < count; i++)
            {
                PracticeStep step = template.Steps[i];
                while (_stepChips.Count <= i) _stepChips.Add(StepChip(_steps, _stepChips.Count));
                RectTransform chip = _stepChips[i];
                chip.gameObject.SetActive(true);
                string label = step.Speed.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "x";
                float width = BindStepChip(chip, i + 1, label);
                chip.anchoredPosition = new Vector2(x, 0f);
                x += width + 30f;
                chip.Find("Link").gameObject.SetActive(i < count - 1);
            }

            for (int i = count; i < _stepChips.Count; i++) _stepChips[i].gameObject.SetActive(false);
            _sequenceError.gameObject.SetActive(error != null);
            _sequenceError.text = error ?? string.Empty;
            if (_screen.Templates != null) BindTemplateSelection();
        }

        private static RectTransform StepChip(RectTransform parent, int index)
        {
            Image chip = LibraryWidgets.Panel("Step" + index, parent, LibraryTheme.Radius.Pill(STEP_HEIGHT), Color.white);
            RectTransform rect = chip.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            Image number = LibraryWidgets.Panel("Number", rect, 15f, Color.white);
            LibraryWidgets.Place(number.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(7f, 0f), new Vector2(30f, 30f));
            TextMeshProUGUI digit = LibraryWidgets.Label("Digit", number.transform, string.Empty, 17f, LibraryTheme.Colors.TextOnAccent,
                FontStyles.Normal, TextAlignmentOptions.Center);
            LibraryUi.UseCondensedFont(digit);
            digit.overflowMode = TextOverflowModes.Overflow;
            LibraryUi.Stretch(digit.rectTransform);
            Image glyph = LibraryWidgets.Icon(rect, LibraryIcon.Play, Color.white, 16f);
            glyph.name = "Glyph";
            LibraryWidgets.Place(glyph.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(46f, 0f), new Vector2(16f, 16f));
            TextMeshProUGUI label = LibraryWidgets.Label("Label", rect, string.Empty, 20f, Color.white, FontStyles.Bold);
            label.overflowMode = TextOverflowModes.Overflow;
            LibraryWidgets.Inset(label.rectTransform, 68f, 0f, 16f, 0f);
            Image link = LibraryWidgets.Panel("Link", rect, 1.5f, HomeTheme.Colors.WithAlpha(Tint, 120));
            LibraryWidgets.Place(link.rectTransform, new Vector2(1f, 0.5f), new Vector2(0f, 0.5f), new Vector2(7f, 0f), new Vector2(16f, 3f));
            return rect;
        }

        /// <summary>One pass as a lit chip in the page's color; returns the chip's width.</summary>
        private static float BindStepChip(RectTransform chip, int number, string text)
        {
            Color light = Color.Lerp(Tint, Color.white, 0.55f);
            chip.GetComponent<Image>().color = HomeTheme.Colors.WithAlpha(Tint, 56);
            chip.Find("Number").GetComponent<Image>().color = light;
            chip.Find("Number/Digit").GetComponent<TextMeshProUGUI>().text = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            chip.Find("Glyph").GetComponent<Image>().color = light;
            TextMeshProUGUI label = chip.Find("Label").GetComponent<TextMeshProUGUI>();
            label.text = text;
            label.color = LibraryTheme.Colors.TextPrimary;
            float width = 68f + Mathf.Ceil(label.GetPreferredValues(text).x) + 18f;
            chip.sizeDelta = new Vector2(width, STEP_HEIGHT);
            return width;
        }

        private static bool Reads(string seconds)
        {
            if (string.IsNullOrWhiteSpace(seconds)) return true;
            try
            {
                PracticeForm.Seconds(seconds);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private void ApplyEnter(float time)
        {
            Rise(_leftCard, _leftGroup, HomeMotion.Span(time, 0.02f, 0.45f, Ease.OutCubic));
            Rise(_rightCard, _rightGroup, HomeMotion.Span(time, 0.1f, 0.45f, Ease.OutCubic));
        }

        private static void Rise(RectTransform rect, CanvasGroup group, float progress)
        {
            group.alpha = progress;
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, -36f * (1f - progress));
        }

        // ---------------------------------------------------------------- building

        /// <summary>A block of the editor between the card's padding, from <paramref name="left"/> to <paramref name="right"/> of its width.</summary>
        private static RectTransform Section(RectTransform editor, string name, float left, float right, float top, float height)
        {
            RectTransform area = LibraryUi.CreateRect(name + "Area", editor);
            LibraryWidgets.TopStrip(area, PAD, PAD, top, height);
            RectTransform section = LibraryUi.CreateRect(name, area);
            Strip(section, left, right, 0f, height);
            return section;
        }

        /// <summary>Places a rect across part of its parent's width at a fixed height, measured from the top.</summary>
        private static void Strip(RectTransform rect, float left, float right, float top, float height)
        {
            rect.anchorMin = new Vector2(left, 1f);
            rect.anchorMax = new Vector2(right, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(0f, -top - height);
            rect.offsetMax = new Vector2(0f, -top);
        }

        private static void Caption(RectTransform section, string text, float left, float right)
        {
            TextMeshProUGUI caption = LibraryWidgets.Label("Caption", section, text, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted,
                FontStyles.Bold);
            Strip(caption.rectTransform, left, right, 0f, CAPTION - 8f);
            caption.rectTransform.offsetMin += new Vector2(6f, 0f);
        }

        private static TMP_InputField Field(RectTransform section, string name, string placeholder, float left, float right)
        {
            TMP_InputField field = LibraryWidgets.TextField(name, section, FIELD_HEIGHT, placeholder, null, 24f);
            field.textComponent.richText = false;
            Strip((RectTransform)field.transform, left, right, CAPTION, FIELD_HEIGHT);
            return field;
        }

        private void AddSwitch(RectTransform section, string name, string label, int index, Func<bool> get, Action<bool> set)
        {
            const float LINE = 52f;
            Image line = LibraryWidgets.Panel(name, section, 16f, LibraryTheme.Colors.Control);
            line.raycastTarget = true;
            Strip(line.rectTransform, 0f, 1f, CAPTION + index * (LINE + 10f), LINE);
            TextMeshProUGUI text = LibraryWidgets.Label("Label", line.transform, label, 20f, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.Inset(text.rectTransform, 20f, 0f, SWITCH_WIDTH + 28f, 0f);
            Image track = LibraryWidgets.Panel("Switch", line.transform, SWITCH_HEIGHT * 0.5f, LibraryTheme.Colors.ControlActive);
            LibraryWidgets.Place(track.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-14f, 0f),
                new Vector2(SWITCH_WIDTH, SWITCH_HEIGHT));
            Image knob = LibraryWidgets.Panel("Knob", track.transform, KNOB * 0.5f, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.Place(knob.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(KNOB, KNOB));
            var toggle = new Switch(track, knob.rectTransform, get);
            _switches.Add(toggle);
            Button button = line.gameObject.AddComponent<Button>();
            button.targetGraphic = line;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() =>
            {
                set(!get());
                toggle.Apply(true);
                UiSound.Play(get() ? UiCue.ToggleOn : UiCue.ToggleOff);
            });
            toggle.Apply(false);
        }

        private Button FooterButton(RectTransform editor, string name, string label, LibraryIcon icon, UnityEngine.Events.UnityAction action, int index)
        {
            const float WIDTH = 180f;
            const float HEIGHT = 64f;
            Button button = ServerWidgets.LabelledButton(editor, name, label, icon, action, WIDTH, HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None, 19f);
            LibraryWidgets.Outline((Image)button.targetGraphic, HEIGHT * 0.5f);
            LibraryWidgets.Place((RectTransform)button.transform, Vector2.zero, Vector2.zero,
                new Vector2(PAD + index * (WIDTH + 14f), 18f + (LibraryTheme.Layout.PRIMARY_BUTTON_HEIGHT - 4f - HEIGHT) * 0.5f),
                new Vector2(WIDTH, HEIGHT));
            return button;
        }

        /// <summary>A scroll area that moves sideways; its content is laid out by the caller from the left.</summary>
        private static RectTransform HorizontalScroll(RectTransform parent, out ScrollRect scroll)
        {
            var go = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect));
            go.transform.SetParent(parent, false);
            LibraryUi.Stretch((RectTransform)go.transform);
            Image drag = go.AddComponent<Image>();
            drag.color = new Color32(0, 0, 0, 0);
            RectTransform viewport = LibraryUi.CreateRect("Viewport", go.transform);
            LibraryUi.Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            RectTransform content = LibraryUi.CreateRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 0f);
            content.anchorMax = new Vector2(0f, 1f);
            content.pivot = new Vector2(0f, 0.5f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            scroll = go.GetComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = true;
            scroll.vertical = false;
            scroll.movementType = ScrollRect.MovementType.Elastic;
            scroll.elasticity = 0.12f;
            scroll.decelerationRate = 0.135f;
            scroll.scrollSensitivity = 40f;
            return content;
        }

        /// <summary>The page's own card: a raised surface with the home cards' light from above.</summary>
        private static RectTransform Card(RectTransform parent, string name)
        {
            RectTransform root = LibraryUi.CreateRect(name, parent);
            LibraryUi.Stretch(root);
            LibraryWidgets.Shadow(root, CARD_RADIUS, LibraryTheme.CoverShadow.BLUR, LibraryTheme.CoverShadow.DROP, LibraryTheme.CoverShadow.OPACITY);
            Image surface = LibraryWidgets.Panel("Surface", root, CARD_RADIUS, HomeTheme.Colors.Card);
            LibraryUi.Stretch(surface.rectTransform);
            surface.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            Image highlight = LibraryWidgets.Shape("Highlight", surface.transform, HomeShapes.FadeUp(), HomeTheme.Colors.CardHighlight);
            highlight.type = Image.Type.Simple;
            LibraryWidgets.TopStrip(highlight.rectTransform, 0f, 0f, 0f, 140f);
            RectTransform content = LibraryUi.CreateRect("Body", surface.transform);
            LibraryUi.Stretch(content);
            // The skin's line width and corner, like every other card's (X-E8); over the surface, which masks.
            LibraryWidgets.Outline(surface, CARD_RADIUS, root);
            return content;
        }

        /// <summary>The name of a song in the list, over its clips.</summary>
        private sealed class GroupHeader
        {
            private readonly TextMeshProUGUI _title;
            private readonly TextMeshProUGUI _count;

            internal GroupHeader(RectTransform content, int index)
            {
                Root = LibraryUi.CreateRect("Song" + index, content);
                Root.anchorMin = new Vector2(0f, 1f);
                Root.anchorMax = new Vector2(1f, 1f);
                Root.pivot = new Vector2(0.5f, 1f);
                Root.sizeDelta = new Vector2(0f, HEADER_HEIGHT);
                Image glyph = LibraryWidgets.Icon(Root, LibraryIcon.Wave, Color.Lerp(Tint, Color.white, 0.3f), 22f);
                LibraryWidgets.Place(glyph.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, -2f), new Vector2(22f, 22f));
                _title = PackWidgets.UserLabel("Title", Root, string.Empty, 21f, LibraryTheme.Colors.TextSecondary, FontStyles.Bold);
                LibraryWidgets.Inset(_title.rectTransform, 46f, 0f, 90f, 0f);
                _count = LibraryWidgets.Label("Count", Root, string.Empty, 17f, LibraryTheme.Colors.TextMuted, FontStyles.Normal,
                    TextAlignmentOptions.Right);
                LibraryWidgets.Inset(_count.rectTransform, 0f, 0f, 14f, 0f);
            }

            internal RectTransform Root { get; }

            internal void Bind(string song, int clips, float top)
            {
                _title.text = song;
                _count.text = L.N("{0} 段", "{0} 段", clips);
                Root.anchoredPosition = new Vector2(0f, -top);
            }
        }

        /// <summary>One saved clip in the list: its range, its sequence and how long it is.</summary>
        private sealed class ClipRow
        {
            private readonly Image _background;
            private readonly Image _accent;
            private readonly TextMeshProUGUI _range;
            private TextMeshProUGUI _sequence;
            private RectTransform _length;

            internal ClipRow(RectTransform content, int index, ClipsScreen screen)
            {
                Root = LibraryUi.CreateRect("Clip" + index, content);
                Root.anchorMin = new Vector2(0f, 1f);
                Root.anchorMax = new Vector2(1f, 1f);
                Root.pivot = new Vector2(0.5f, 1f);
                Root.sizeDelta = new Vector2(0f, ROW_HEIGHT);
                _background = LibraryWidgets.Panel("Background", Root, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
                LibraryUi.Stretch(_background.rectTransform);
                PackWidgets.RowButton(Root, () => screen.Select(Clip), UiCue.None, Root);
                _accent = LibraryWidgets.Panel("Accent", Root, 3f, Color.clear);
                LibraryWidgets.Place(_accent.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(6f, ROW_HEIGHT - 36f));
                _range = LibraryWidgets.Label("Range", Root, string.Empty, 28f, LibraryTheme.Colors.TextPrimary);
                LibraryUi.UseCondensedFont(_range);
                _range.overflowMode = TextOverflowModes.Ellipsis;
                LibraryWidgets.Inset(_range.rectTransform, 30f, ROW_HEIGHT * 0.5f - 6f, 150f, 10f);
                _range.alignment = TextAlignmentOptions.BottomLeft;
                _sequence = PackWidgets.UserLabel("Sequence", Root, string.Empty, 17f, LibraryTheme.Colors.TextMuted);
                LibraryWidgets.Inset(_sequence.rectTransform, 30f, 12f, 24f, ROW_HEIGHT * 0.5f + 6f);
                _sequence.alignment = TextAlignmentOptions.TopLeft;
                _length = PackWidgets.Tag(Root, string.Empty, LibraryTheme.Colors.TextSecondary, out _, 30f);
            }

            internal RectTransform Root { get; }
            internal PracticeClip Clip { get; private set; }

            internal void Bind(PracticeClip clip, float top)
            {
                Clip = clip;
                Root.anchoredPosition = new Vector2(0f, -top);
                _range.text = PracticeForm.Range(clip.From, clip.To);
                _sequence.text = clip.Template.Name + "  ·  " + PracticeForm.Describe(clip.Template);
                PackWidgets.SetTag(_length, PracticeForm.Length(clip.From, clip.To) ?? L.T("到谱尾"), LibraryTheme.Colors.TextSecondary);
                LibraryWidgets.Place(_length, Vector2.one, Vector2.one, new Vector2(-18f, -16f), _length.sizeDelta);
            }

            internal void SetSelected(bool selected)
            {
                _background.color = selected ? HomeTheme.Colors.WithAlpha(Tint, 40) : LibraryTheme.Colors.Control;
                _accent.color = selected ? Color.Lerp(Tint, Color.white, 0.35f) : Color.clear;
            }
        }

        /// <summary>An on/off switch whose knob slides to the state its getter reads.</summary>
        private sealed class Switch : IDisposable
        {
            private readonly Image _track;
            private readonly RectTransform _knob;
            private readonly Func<bool> _get;
            private MotionHandle _motion;

            internal Switch(Image track, RectTransform knob, Func<bool> get)
            {
                _track = track;
                _knob = knob;
                _get = get;
            }

            internal void Apply(bool animate)
            {
                bool on = _get();
                _track.color = on ? (Color)Tint : (Color)LibraryTheme.Colors.ControlActive;
                float x = on ? SWITCH_WIDTH - KNOB - 4f : 4f;
                _motion.TryCancel();
                if (animate)
                {
                    _motion = LMotion.Create(_knob.anchoredPosition.x, x, LibraryTheme.Motion.STANDARD)
                        .WithEase(LibraryTheme.Motion.SELECT_EASE)
                        .WithScheduler(HomeMotion.Scheduler)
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

    /// <summary>
    /// Confirms deleting a saved clip the way the 段位 page confirms deleting a course: the first tap
    /// turns the row red and shakes it, the second deletes.
    /// </summary>
    internal sealed class ClipDeletePanel : IDisposable
    {
        private readonly LibraryModal _modal;
        private LibraryActionRow _delete;
        private Action _onDelete;

        internal ClipDeletePanel(RectTransform layer)
        {
            RectTransform root = LibraryUi.CreateRect("ClipDelete", layer);
            LibraryUi.Stretch(root);
            float header = LibraryTheme.Layout.MODAL_HEADER_HEIGHT;
            float height = header + 8f + LibraryActionRow.HEIGHT + LibraryTheme.Layout.MODAL_PADDING;
            _modal = new LibraryModal(root, new Vector2(780f, height), string.Empty, Close, withSubtitle: true);
            _modal.Title.fontSize = 30f;
            _modal.Title.richText = false;
            _modal.Subtitle.richText = false;
            RectTransform body = _modal.Body;
            body.offsetMax = new Vector2(body.offsetMax.x, -header - 8f);
            _delete = new LibraryActionRow(body, 0, "Delete", LibraryIcon.Trash, L.T("删除这段剪辑"), L.T("删除已保存的谱面片段和练习序列配置"),
                L.T("再点一次确认删除"), L.T("此操作无法撤销"), LibraryTheme.Colors.Danger, LibraryTheme.Colors.Danger, OnDeleteClicked);
            root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        internal void Show(PracticeClip clip, Action delete)
        {
            _onDelete = delete;
            _modal.Title.text = L.T("删除「{0}」的剪辑", clip.Song);
            _modal.Subtitle.text = PracticeForm.Range(clip.From, clip.To) + "  ·  " + clip.Template.Name;
            _delete.SetArmed(false, false);
            _modal.Open(UiCue.Open);
        }

        internal void Close()
        {
            _onDelete = null;
            _delete.SetArmed(false, false);
            _modal.Close();
        }

        public void Dispose()
        {
            _delete.Dispose();
            _modal.Dispose();
        }

        private void OnDeleteClicked()
        {
            if (!_delete.Armed)
            {
                UiSound.Play(UiCue.Warning);
                _delete.SetArmed(true, true);
                return;
            }

            Action action = _onDelete;
            Close();
            action?.Invoke();
        }
    }
}
