using System;
using System.Collections.Generic;
using System.Globalization;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 新建段位 / 编辑段位: the songs in order (a share link each, moved with the arrows), the
    /// starting life and what each judgment costs, and the plate (its text, emblem, color, tier and
    /// grade) with a live preview. Nothing is saved until 保存; the definition itself checks every field, and the
    /// field it refuses is outlined with the reason under the form. 粘贴链接 adds every level link
    /// on the clipboard, or loads a whole shared 段位.
    /// </summary>
    internal sealed class DanEditorPanel : IDisposable
    {
        private const float CARD_WIDTH = 1640f;
        private const float CARD_HEIGHT = 880f;
        private const float LEFT_WIDTH = 790f;
        private const float RIGHT_LEFT = 850f;
        private const float ROW_HEIGHT = 100f;
        private const float ROW_GAP = 10f;
        private const float FIELD_HEIGHT = 60f;
        private const float TILE = 60f;
        private const float TIER_HEIGHT = 50f;
        private const float SWATCH = 44f;
        private const float BUTTON_WIDTH = 200f;

        private RectTransform _root;
        private bool _hashing;
        private bool _disposed;
        private LibraryModal _modal;
        private DanLibraryPicker _libraryPicker;
        private RectTransform _songContent;
        private ScrollRect _songScroll;
        private TextMeshProUGUI _songCount;
        private readonly List<SongRow> _rows = new List<SongRow>();
        private readonly List<string> _links = new List<string>();
        private readonly List<string> _rates = new List<string>();
        private TMP_InputField _restSeconds;
        private Button _pauseToggle;
        private Button _failToggle;
        private Button _restToggle;
        private bool _allowPause;
        private bool _failOnZero;
        private bool _restEnabled;
        private MedalPlate _preview;
        private TMP_InputField _label;
        private TMP_InputField _color;
        private TMP_InputField _life;
        private readonly TMP_InputField[] _damage = new TMP_InputField[5];
        private readonly List<(string Id, Image Ring, RectTransform Art)> _emblems = new List<(string, Image, RectTransform)>();
        private readonly List<(string Hex, Image Ring)> _swatches = new List<(string, Image)>();
        private readonly List<(Image Chip, Image Ring, TextMeshProUGUI Label)> _tiers = new List<(Image, Image, TextMeshProUGUI)>();
        private TextMeshProUGUI _gradeLabel;
        private MedalGradePicker _gradePicker;
        private TextMeshProUGUI _message;
        private Button _save;
        private readonly Func<DanDefinition, DanDefinition, bool> _onSave;
        private readonly Action<string> _toast;
        private DanDefinition _source;
        private string _emblem = DanStyles.DEFAULT_EMBLEM;
        private string _colorHex = DanStyles.DEFAULT_COLOR;
        private int _tier = MedalTiers.LOWEST;
        private string _grade;

        /// <param name="onSave">Gets the definition being edited (null for a new one) and the new one; true closes the card.</param>
        /// <param name="stepwise">Leave the build to the owner, a piece per step, through <see cref="Steps"/>.</param>
        internal DanEditorPanel(RectTransform layer, Func<DanDefinition, DanDefinition, bool> onSave, Action<string> toast,
            bool stepwise = false)
        {
            _onSave = onSave;
            _toast = toast;
            Steps = Build(layer);
            if (!stepwise) LibraryUi.RunSteps(Steps);
        }

        /// <summary>The build, a piece per step; the card is usable once it has run to the end.</summary>
        internal IEnumerator<object> Steps { get; }

        private IEnumerator<object> Build(RectTransform layer)
        {
            _root = LibraryUi.CreateRect("DanEditor", layer);
            LibraryUi.Stretch(_root);
            _modal = new LibraryModal(_root, new Vector2(CARD_WIDTH, CARD_HEIGHT), L.T("新建段位"), Close, withSubtitle: true, scrimCloses: false);
            RectTransform body = _modal.Body;
            Vector2 topLeft = new Vector2(0f, 1f);

            yield return null;

            // ---------------------------------------------------------------- songs
            RectTransform left = LibraryUi.CreateRect("Songs", body);
            left.anchorMin = Vector2.zero;
            left.anchorMax = new Vector2(0f, 1f);
            left.pivot = new Vector2(0f, 0.5f);
            left.offsetMin = new Vector2(0f, LibraryTheme.Layout.MODAL_BUTTON_HEIGHT + 20f);
            left.offsetMax = new Vector2(LEFT_WIDTH, 0f);
            TextMeshProUGUI songsCaption = LibraryWidgets.Label("Caption", left, L.T("曲目"), 24f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            // The count goes under the caption: beside it there is no room once the three buttons are translated.
            LibraryWidgets.Place(songsCaption.rectTransform, topLeft, topLeft, new Vector2(4f, 0f), new Vector2(180f, 30f));
            LibraryUi.FitWidth(songsCaption);
            _songCount = LibraryWidgets.Label("Count", left, string.Empty, 16f, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.Place(_songCount.rectTransform, topLeft, topLeft, new Vector2(4f, -28f), new Vector2(180f, 22f));
            LibraryUi.FitWidth(_songCount);
            const float SMALL_HEIGHT = 52f;
            Button add = ServerWidgets.LabelledButton(left, "Add", L.T("添加一首"), LibraryIcon.Add, AddEmpty, 168f, SMALL_HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.Press, 18f);
            LibraryWidgets.Outline((Image)add.targetGraphic, SMALL_HEIGHT * 0.5f);
            LibraryWidgets.Place((RectTransform)add.transform, Vector2.one, Vector2.one, new Vector2(0f, 0f), new Vector2(168f, SMALL_HEIGHT));
            Button paste = ServerWidgets.LabelledButton(left, "Paste", L.T("粘贴链接"), LibraryIcon.Download, PasteLinks, 168f, SMALL_HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None, 18f);
            LibraryWidgets.Outline((Image)paste.targetGraphic, SMALL_HEIGHT * 0.5f);
            LibraryWidgets.Place((RectTransform)paste.transform, Vector2.one, Vector2.one, new Vector2(-180f, 0f), new Vector2(168f, SMALL_HEIGHT));
            UnityEngine.UI.Button library = ServerWidgets.LabelledButton(left, "FromLibrary", L.T("从曲库添加"), LibraryIcon.List,
                OpenLibraryPicker, 176f, SMALL_HEIGHT, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None, 18f);
            LibraryWidgets.Outline((Image)library.targetGraphic, SMALL_HEIGHT * 0.5f);
            LibraryWidgets.Place((RectTransform)library.transform, Vector2.one, Vector2.one, new Vector2(-360f, 0f),
                new Vector2(176f, SMALL_HEIGHT));
            yield return null;
            _libraryPicker = new DanLibraryPicker(layer, PickLibrarySong, stepwise: true);
            while (_libraryPicker.Steps.MoveNext()) yield return null;
            yield return null;

            RectTransform rules = LibraryUi.CreateRect("Rules", left);
            LibraryWidgets.TopStrip(rules, 0f, 0f, SMALL_HEIGHT + 12f, SMALL_HEIGHT);
            Button Rule(string id, float x, float width, Action toggle)
            {
                var button = LibraryWidgets.PillButton(id, rules, string.Empty, () => { toggle(); RefreshRules(); }, width, SMALL_HEIGHT,
                    LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 18f);
                LibraryWidgets.Place((RectTransform)button.transform, topLeft, topLeft, new Vector2(x, 0f), new Vector2(width, SMALL_HEIGHT));
                return button;
            }
            _pauseToggle = Rule("AllowPause", 0f, 175f, () => _allowPause = !_allowPause);
            _failToggle = Rule("FailOnZero", 183f, 220f, () => _failOnZero = !_failOnZero);
            _restToggle = Rule("RestEnabled", 411f, 190f, () => _restEnabled = !_restEnabled);
            _restSeconds = LibraryWidgets.TextField("RestSeconds", rules, SMALL_HEIGHT, L.T("休息秒数"), null, 20f);
            _restSeconds.contentType = TMP_InputField.ContentType.DecimalNumber;
            LibraryWidgets.Place((RectTransform)_restSeconds.transform, topLeft, topLeft, new Vector2(609f, 0f), new Vector2(165f, SMALL_HEIGHT));

            Image well = PackWidgets.Group(left, "Well");
            LibraryWidgets.Inset(well.rectTransform, 0f, 0f, 0f, 2f * SMALL_HEIGHT + 24f);
            RectTransform listArea = LibraryUi.CreateRect("ListArea", well.transform);
            LibraryWidgets.Inset(listArea, 12f, 12f, 12f, 12f);
            _songContent = PackWidgets.Scroll(listArea, out _songScroll);

            yield return null;

            // ---------------------------------------------------------------- plate
            RectTransform right = LibraryUi.CreateRect("Style", body);
            LibraryWidgets.Inset(right, RIGHT_LEFT, LibraryTheme.Layout.MODAL_BUTTON_HEIGHT + 20f, 0f, 0f);
            float width = CARD_WIDTH - LibraryTheme.Layout.MODAL_PADDING * 2f - RIGHT_LEFT;
            _preview = new MedalPlate(right, "Preview", new Vector2(width - 40f, 96f), glow: true);
            LibraryWidgets.Place(_preview.Root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -6f), _preview.Root.sizeDelta);

            float top = 116f;
            DanWidgets.Caption(right, L.T("段位名（即牌面文字）"), 4f, top);
            _label = LibraryWidgets.TextField("Label", right, FIELD_HEIGHT, L.T("例如：三曲耐久"), LibraryIcon.Tag, 22f);
            LibraryWidgets.TopStrip((RectTransform)_label.transform, 0f, 0f, top + 28f, FIELD_HEIGHT);
            _label.characterLimit = DanStyles.LABEL_LIMIT;
            _label.textComponent.richText = false;
            _label.onValidateInput = (text, index, character) => char.IsControl(character) ? '\0' : character;
            _label.onValueChanged.AddListener(_ => OnStyleChanged());

            yield return null;
            top += 28f + FIELD_HEIGHT + 12f;
            DanWidgets.Caption(right, L.T("图案"), 4f, top);
            RectTransform tiles = LibraryUi.CreateRect("Emblems", right);
            LibraryWidgets.TopStrip(tiles, 0f, 0f, top + 28f, TILE);
            IReadOnlyList<DanStyles.Emblem> emblems = DanStyles.Emblems;
            float tileGap = (width - TILE * emblems.Count) / (emblems.Count - 1);
            for (int i = 0; i < emblems.Count; i++)
            {
                string id = emblems[i].Id;
                Image tile = LibraryWidgets.Panel("Emblem" + id, tiles, 16f, HomeTheme.Colors.Chip);
                tile.raycastTarget = true;
                LibraryWidgets.Place(tile.rectTransform, topLeft, topLeft, new Vector2(i * (TILE + tileGap), 0f), new Vector2(TILE, TILE));
                RectTransform art = LibraryUi.CreateRect("Art", tile.transform);
                LibraryWidgets.Place(art, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(TILE * 0.6f, TILE * 0.6f));
                Image ring = LibraryWidgets.Shape("Ring", tile.transform, LibraryShapes.Ring(16f, 2.5f), Color.clear);
                LibraryUi.Stretch(ring.rectTransform);
                Button button = tile.gameObject.AddComponent<Button>();
                button.targetGraphic = tile;
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(() => ChooseEmblem(id, true));
                LibraryPressFeedback.Attach(tile.gameObject);
                _emblems.Add((id, ring, art));
            }

            yield return null;
            top += 28f + TILE + 12f;
            DanWidgets.Caption(right, L.T("颜色"), 4f, top);
            RectTransform swatches = LibraryUi.CreateRect("Swatches", right);
            LibraryWidgets.TopStrip(swatches, 0f, 0f, top + 28f, FIELD_HEIGHT);
            const float HEX_WIDTH = 168f;
            float swatchGap = (width - HEX_WIDTH - 20f - SWATCH * DanStyles.Swatches.Length) / (DanStyles.Swatches.Length - 1);
            for (int i = 0; i < DanStyles.Swatches.Length; i++)
            {
                string hex = DanStyles.Swatches[i];
                Image ring = LibraryWidgets.Shape("Ring" + i, swatches, LibraryShapes.Ring((SWATCH + 10f) * 0.5f, 2.5f), Color.clear);
                LibraryWidgets.Place(ring.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(SWATCH * 0.5f + i * (SWATCH + swatchGap), 0f), new Vector2(SWATCH + 10f, SWATCH + 10f));
                Image swatch = LibraryWidgets.Panel("Swatch" + i, swatches, SWATCH * 0.5f, DanStyles.ParseColor(hex));
                swatch.raycastTarget = true;
                LibraryWidgets.Place(swatch.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(SWATCH * 0.5f + i * (SWATCH + swatchGap), 0f), new Vector2(SWATCH, SWATCH));
                Button button = swatch.gameObject.AddComponent<Button>();
                button.targetGraphic = swatch;
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(() => ChooseColor(hex, true));
                LibraryPressFeedback.Attach(swatch.gameObject);
                _swatches.Add((hex, ring));
            }

            _color = LibraryWidgets.TextField("Hex", swatches, FIELD_HEIGHT, "#RRGGBB", null, 22f);
            LibraryWidgets.Place((RectTransform)_color.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero,
                new Vector2(HEX_WIDTH, FIELD_HEIGHT));
            _color.characterLimit = 7;
            _color.textComponent.richText = false;
            _color.onValidateInput = (text, index, character) => character == '#' || Uri.IsHexDigit(character) ? char.ToUpperInvariant(character) : '\0';
            _color.onValueChanged.AddListener(OnHexChanged);

            top += 28f + FIELD_HEIGHT + 10f;
            const float GRADE_WIDTH = 190f;
            DanWidgets.Caption(right, L.T("段位牌阶位（决定边框）"), 4f, top, 260f);
            DanWidgets.Caption(right, L.T("段位牌级别"), width - GRADE_WIDTH + 4f, top, GRADE_WIDTH);
            RectTransform medalRow = LibraryUi.CreateRect("Medal", right);
            LibraryWidgets.TopStrip(medalRow, 0f, 0f, top + 28f, TIER_HEIGHT);
            float tierWidth = (width - GRADE_WIDTH - 20f - 8f * MedalTiers.TOP) / (MedalTiers.TOP + 1);
            for (int i = MedalTiers.LOWEST; i <= MedalTiers.TOP; i++)
            {
                int tier = i;
                Image chip = LibraryWidgets.Panel("Tier" + i, medalRow, 14f, HomeTheme.Colors.Chip);
                chip.raycastTarget = true;
                LibraryWidgets.Place(chip.rectTransform, topLeft, topLeft, new Vector2(i * (tierWidth + 8f), 0f), new Vector2(tierWidth, TIER_HEIGHT));
                Image ring = LibraryWidgets.Shape("Ring", chip.transform, LibraryShapes.Ring(14f, 2.5f), Color.clear);
                LibraryUi.Stretch(ring.rectTransform);
                TextMeshProUGUI name = LibraryWidgets.Label("Name", chip.transform, MedalCopy.Tier(i), 19f, LibraryTheme.Colors.TextSecondary,
                    FontStyles.Bold, TextAlignmentOptions.Center);
                LibraryUi.Stretch(name.rectTransform);
                Button button = chip.gameObject.AddComponent<Button>();
                button.targetGraphic = chip;
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(() => ChooseTier(tier, true));
                LibraryPressFeedback.Attach(chip.gameObject);
                _tiers.Add((chip, ring, name));
            }

            Button grade = LibraryWidgets.PillButton("Grade", medalRow, string.Empty, OpenGradePicker, GRADE_WIDTH, TIER_HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.None);
            LibraryWidgets.Outline((Image)grade.targetGraphic, TIER_HEIGHT * 0.5f);
            LibraryWidgets.Place((RectTransform)grade.transform, Vector2.one, Vector2.one, Vector2.zero, new Vector2(GRADE_WIDTH, TIER_HEIGHT));
            _gradeLabel = LibraryWidgets.Label("Value", grade.transform, string.Empty, 21f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold,
                TextAlignmentOptions.Center);
            LibraryWidgets.Inset(_gradeLabel.rectTransform, 20f, 0f, 44f, 0f);
            Image gradeArrow = LibraryWidgets.Icon(grade.transform, LibraryIcon.ChevronRight, LibraryTheme.Colors.TextMuted, 20f);
            LibraryWidgets.Place(gradeArrow.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-20f, 0f), new Vector2(20f, 20f));
            yield return null;
            _gradePicker = new MedalGradePicker(layer, picked => ChooseGrade(picked), stepwise: true);
            while (_gradePicker.Steps.MoveNext()) yield return null;
            yield return null;

            top += 28f + TIER_HEIGHT + 12f;
            DanWidgets.Caption(right, L.T("初始生命值与各判定的扣减值"), 4f, top);
            RectTransform lifeRow = LibraryUi.CreateRect("Life", right);
            LibraryWidgets.TopStrip(lifeRow, 0f, 0f, top + 28f, FIELD_HEIGHT + 24f);
            const float LIFE_WIDTH = 150f;
            TextMeshProUGUI lifeName = LibraryWidgets.Label("LifeName", lifeRow, L.T("初始生命值"), 14f, DanCopy.Life, FontStyles.Bold,
                TextAlignmentOptions.Center);
            LibraryWidgets.Place(lifeName.rectTransform, topLeft, topLeft, Vector2.zero, new Vector2(LIFE_WIDTH, 20f));
            _life = DanWidgets.NumberField(lifeRow, "InitialLife", FIELD_HEIGHT);
            LibraryWidgets.Place((RectTransform)_life.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero,
                new Vector2(LIFE_WIDTH, FIELD_HEIGHT));
            _life.onValueChanged.AddListener(_ => ClearMessage());
            float damageLeft = LIFE_WIDTH + 30f;
            float damageWidth = (width - damageLeft - 4f * 10f) / 5f;
            for (int i = 0; i < 5; i++)
            {
                float x = damageLeft + i * (damageWidth + 10f);
                TextMeshProUGUI name = LibraryWidgets.Label("Name" + i, lifeRow, DanCopy.JudgeNames[i], 14f, DanCopy.JudgeColors[i],
                    FontStyles.Bold, TextAlignmentOptions.Center);
                LibraryUi.UseSpacedCondensedFont(name, 4f);
                LibraryWidgets.Place(name.rectTransform, topLeft, topLeft, new Vector2(x, 0f), new Vector2(damageWidth, 20f));
                _damage[i] = DanWidgets.NumberField(lifeRow, "Damage" + DanCopy.JudgeNames[i], FIELD_HEIGHT);
                LibraryWidgets.Place((RectTransform)_damage[i].transform, Vector2.zero, Vector2.zero, new Vector2(x, 0f),
                    new Vector2(damageWidth, FIELD_HEIGHT));
                _damage[i].onValueChanged.AddListener(_ => ClearMessage());
            }

            yield return null;

            // ---------------------------------------------------------------- footer
            float height = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            _message = LibraryWidgets.Label("Message", body, string.Empty, 19f, LibraryTheme.Colors.TextMuted);
            _message.richText = false;
            LibraryWidgets.BottomStrip(_message.rectTransform, 4f, BUTTON_WIDTH * 2f + 40f, 0f, height);
            _save = ServerWidgets.LabelledButton(body, "Save", L.T("保存"), LibraryIcon.Check, Save, BUTTON_WIDTH, height,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None);
            LibraryWidgets.Place((RectTransform)_save.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero,
                new Vector2(BUTTON_WIDTH, height));
            Button cancel = LibraryWidgets.PillButton("Cancel", body, L.T("取消"), Close, BUTTON_WIDTH, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Close);
            LibraryWidgets.Outline((Image)cancel.targetGraphic, height * 0.5f);
            LibraryWidgets.Place((RectTransform)cancel.transform, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-(BUTTON_WIDTH + 16f), 0f), new Vector2(BUTTON_WIDTH, height));
            _root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <summary>The live plate preview beside the style fields.</summary>
        internal MedalPlate Preview => _preview;

        /// <summary>Opens the card on <paramref name="source"/>'s fields, or on a fresh two-song 段位 when null.</summary>
        internal void Open(DanDefinition source)
        {
            _source = source;
            _modal.Title.text = source == null ? L.T("新建段位") : L.T("编辑段位");
            _modal.Subtitle.text = source == null
                ? L.T("从曲库选择谱面或粘贴 Sonolus 谱面链接，再设定挑战规则与段位牌")
                : L.T("另存为一套新段位，原段位及其挑战记录和段位牌仍可查看");
            if (source != null) Load(source);
            else LoadFresh();
            _modal.Open();
        }

        internal void Close()
        {
            _libraryPicker.Close();
            _gradePicker.Close();
            DeactivateFields();
            _modal.Close();
        }

        /// <summary>
        /// The Android back key: the chart picker (its dropdown list first), the grade picker, then the editor.
        /// The owner plays the sound it returns: Collapse for a dropdown list, Close for a card.
        /// </summary>
        internal UiCue Back()
        {
            if (_libraryPicker.IsOpen) return _libraryPicker.Back();
            if (_gradePicker.IsOpen) _gradePicker.Close();
            else Close();
            return UiCue.Close;
        }

        public void Dispose()
        {
            _disposed = true;
            _preview.Dispose();
            _libraryPicker.Dispose();
            _gradePicker.Dispose();
            _modal.Dispose();
        }

        // ---------------------------------------------------------------- the form

        private void RefreshRules()
        {
            _pauseToggle.GetComponentInChildren<TextMeshProUGUI>().text = _allowPause ? L.T("暂停：允许") : L.T("暂停：禁止");
            _failToggle.GetComponentInChildren<TextMeshProUGUI>().text = _failOnZero ? L.T("耗尽时立即失败") : L.T("耗尽后打完整套");
            _restToggle.GetComponentInChildren<TextMeshProUGUI>().text = _restEnabled ? L.T("曲间休息（秒）") : L.T("曲间休息：关");
            _restSeconds.interactable = _restEnabled;
        }

        private void AddRow(string link)
        {
            _links.Add(link);
            _rates.Add("1");
        }

        private void LoadFresh()
        {
            _links.Clear();
            _rates.Clear();
            AddRow(string.Empty);
            AddRow(string.Empty);
            _allowPause = true;
            _failOnZero = false;
            _restEnabled = true;
            _restSeconds.SetTextWithoutNotify(DanDefinition.DEFAULT_REST_SECONDS.ToString(CultureInfo.InvariantCulture));
            RefreshRules();
            _label.SetTextWithoutNotify(string.Empty);
            _life.SetTextWithoutNotify("100");
            int[] costs = { 0, 1, 3, 6, 10 };
            for (int i = 0; i < 5; i++) _damage[i].SetTextWithoutNotify(costs[i].ToString(CultureInfo.InvariantCulture));
            ChooseTier(MedalTiers.LOWEST, false);
            ChooseGrade(null);
            ChooseEmblem(DanStyles.DEFAULT_EMBLEM, false);
            ChooseColor(DanStyles.DEFAULT_COLOR, false);
            RebuildRows();
            ClearMessage();
        }

        private void Load(DanDefinition definition)
        {
            _links.Clear();
            _links.AddRange(definition.Songs);
            _rates.Clear();
            foreach (float rate in definition.SongRates) _rates.Add(rate.ToString("R", CultureInfo.InvariantCulture));
            _allowPause = definition.AllowPause;
            _failOnZero = definition.FailOnZero;
            _restEnabled = definition.RestEnabled;
            _restSeconds.SetTextWithoutNotify(definition.RestSeconds.ToString("R", CultureInfo.InvariantCulture));
            RefreshRules();
            _label.SetTextWithoutNotify(definition.Label);
            _life.SetTextWithoutNotify(definition.InitialLife.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < 5; i++)
            {
                _damage[i].SetTextWithoutNotify(DanCopy.Damage(definition.Damage, i).ToString(CultureInfo.InvariantCulture));
            }

            ChooseTier(definition.Tier, false);
            ChooseGrade(definition.Grade);
            ChooseEmblem(definition.Emblem, false);
            ChooseColor(definition.Color, false);
            RebuildRows();
            ClearMessage();
        }

        private void ChooseEmblem(string id, bool sound)
        {
            _emblem = id;
            Color32 tint = DanStyles.ParseColor(_colorHex);
            foreach ((string tileId, Image ring, RectTransform art) in _emblems)
            {
                bool chosen = string.Equals(tileId, id, StringComparison.Ordinal);
                ring.color = chosen ? (Color)tint : Color.clear;
            }

            if (sound) UiSound.Play(UiCue.Select);
            OnStyleChanged();
        }

        private void ChooseTier(int tier, bool sound)
        {
            _tier = tier;
            if (sound) UiSound.Play(UiCue.Select);
            RecolorTiers();
            OnStyleChanged();
        }

        internal void OpenGradePicker()
        {
            DeactivateFields();
            _gradePicker.Open(_grade);
        }

        private void ChooseGrade(string grade)
        {
            _grade = grade;
            _gradeLabel.text = grade ?? L.T("不显示");
            OnStyleChanged();
        }

        private void RecolorTiers()
        {
            Color32 tint = DanStyles.ParseColor(_colorHex);
            for (int i = 0; i < _tiers.Count; i++)
            {
                bool chosen = i == _tier;
                _tiers[i].Ring.color = chosen ? (Color)tint : Color.clear;
                _tiers[i].Chip.color = chosen ? HomeTheme.Colors.WithAlpha(tint, 60) : HomeTheme.Colors.Chip;
                _tiers[i].Label.color = chosen ? LibraryTheme.Colors.TextPrimary : LibraryTheme.Colors.TextSecondary;
            }
        }

        private void ChooseColor(string hex, bool sound)
        {
            _colorHex = hex.ToUpperInvariant();
            _color.SetTextWithoutNotify(_colorHex);
            DanWidgets.SetFieldError(_color, false);
            if (sound) UiSound.Play(UiCue.Select);
            RecolorChoices();
            OnStyleChanged();
        }

        private void OnHexChanged(string text)
        {
            string hex = (text ?? string.Empty).Trim();
            if (hex.Length > 0 && hex[0] != '#') hex = "#" + hex;
            bool valid = hex.Length == 7 && hex.IndexOf('#', 1) < 0;
            DanWidgets.SetFieldError(_color, !valid && hex.Length > 0);
            if (!valid) return;
            _colorHex = hex.ToUpperInvariant();
            RecolorChoices();
            OnStyleChanged();
        }

        private void RecolorChoices()
        {
            RecolorTiers();
            Color32 tint = DanStyles.ParseColor(_colorHex);
            foreach ((string hex, Image ring) in _swatches)
            {
                ring.color = string.Equals(hex, _colorHex, StringComparison.OrdinalIgnoreCase) ? (Color)Color.white : Color.clear;
            }

            foreach ((string id, Image ring, RectTransform art) in _emblems)
            {
                DanEmblemArt.Draw(art, id, DanStyles.Light(tint), TILE * 0.6f);
                ring.color = string.Equals(id, _emblem, StringComparison.Ordinal) ? (Color)tint : Color.clear;
            }
        }

        private void OnStyleChanged()
        {
            string label = (_label.text ?? string.Empty).Trim();
            _preview.SetLook(new MedalLook(label.Length > 0 ? label : L.T("段位名"), _emblem, null, DanStyles.ParseColor(_colorHex), _tier, _grade, true));
            // Lit while it is being made: a plate turns grey only once it is saved and not yet passed.
            _preview.SetLocked(false);
            DanWidgets.SetFieldError(_label, false);
        }

        // ---------------------------------------------------------------- songs

        private void AddEmpty()
        {
            AddRow(string.Empty);
            RebuildRows();
            ScrollToEnd();
            ClearMessage();
        }

        private void OpenLibraryPicker()
        {
            DeactivateFields();
            _libraryPicker.Show();
        }

        private void PickLibrarySong(SongPackageItem item)
        {
            if (_hashing) return;
            PickLibrarySongAsync(item).Forget();
        }

        private async UniTaskVoid PickLibrarySongAsync(SongPackageItem item)
        {
            string reference;
            _hashing = true;
            try
            {
                // A song never hashed before costs a full read of its audio: off the main thread (R-D-g4).
                string audio = item.Entry.AudioPath;
                await UniTask.RunOnThreadPool(() => DanLibrarySong.AudioHashOf(audio));
                reference = DanLibrarySong.ReferenceFor(item);
            }
            catch (Exception exception) when (exception is System.IO.IOException or System.IO.InvalidDataException
                or UnauthorizedAccessException or FormatException)
            {
                reference = null;
            }
            finally
            {
                _hashing = false;
            }
            if (_disposed || !_libraryPicker.IsOpen) return;
            if (reference == null)
            {
                _libraryPicker.SetMessage(L.T("无法读取这个曲包，请刷新曲库后重试"));
                return;
            }

            int empty = _links.FindIndex(string.IsNullOrWhiteSpace);
            if (empty < 0) AddRow(reference);
            else _links[empty] = reference;
            _libraryPicker.Close();
            RebuildRows();
            if (empty < 0) ScrollToEnd();
            ClearMessage();
            UiSound.Play(UiCue.Success);
        }

        private void PasteLinks()
        {
            string clipboard = GUIUtility.systemCopyBuffer;
            if (DanCopy.IsShareText(clipboard))
            {
                try
                {
                    Load(DanDefinition.Parse(clipboard.TrimStart()));
                    UiSound.Play(UiCue.Success);
                    _toast?.Invoke(L.T("已载入剪贴板里的段位，可以在保存前修改"));
                    return;
                }
                catch (DanFieldException exception)
                {
                    UiSound.Play(UiCue.Error);
                    ShowError(DanCopy.Field(exception));
                    return;
                }
            }

            List<string> links = DanCopy.LevelLinks(clipboard);
            if (links.Count == 0)
            {
                UiSound.Play(UiCue.Blocked);
                _toast?.Invoke(L.T("剪贴板里没有谱面链接。请先在服务器页或浏览器复制谱面的分享链接"));
                return;
            }

            int next = 0;
            foreach (string link in links)
            {
                while (next < _links.Count && !string.IsNullOrWhiteSpace(_links[next])) next++;
                if (next < _links.Count) _links[next] = link;
                else AddRow(link);
            }

            RebuildRows();
            ScrollToEnd();
            ClearMessage();
            UiSound.Play(UiCue.Success);
            _toast?.Invoke(L.N("已添加 {0} 首曲目", "已添加 {0} 首曲目", links.Count));
        }

        private void Move(int index, int direction)
        {
            int target = index + direction;
            if (target < 0 || target >= _links.Count) return;
            (_rates[index], _rates[target]) = (_rates[target], _rates[index]);
            (_links[index], _links[target]) = (_links[target], _links[index]);
            UiSound.Play(UiCue.Select);
            RebuildRows();
            ClearMessage();
        }

        private void Remove(int index)
        {
            if (index < 0 || index >= _links.Count) return;
            _rates.RemoveAt(index);
            _links.RemoveAt(index);
            if (_links.Count == 0) AddRow(string.Empty);
            UiSound.Play(UiCue.Delete);
            RebuildRows();
            ClearMessage();
        }

        private void RebuildRows()
        {
            while (_rows.Count < _links.Count) _rows.Add(new SongRow(this, _songContent, _rows.Count));
            for (int i = 0; i < _rows.Count; i++)
            {
                SongRow row = _rows[i];
                bool used = i < _links.Count;
                row.Root.gameObject.SetActive(used);
                if (!used) continue;
                row.Root.anchoredPosition = new Vector2(0f, -i * (ROW_HEIGHT + ROW_GAP));
                row.Bind(i, _links[i], _links.Count);
            }

            _songContent.sizeDelta = new Vector2(0f, Mathf.Max(0f, _links.Count * (ROW_HEIGHT + ROW_GAP) - ROW_GAP));
            UpdateCount();
        }

        private void UpdateCount()
        {
            int filled = 0;
            foreach (string link in _links)
            {
                if (!string.IsNullOrWhiteSpace(link)) filled++;
            }

            _songCount.text = L.N("{0} 首", "{0} 首", filled) + (filled < 2 ? "  ·  " + L.T("至少两首") : string.Empty);
        }

        private void ScrollToEnd()
        {
            Canvas.ForceUpdateCanvases();
            _songScroll.verticalNormalizedPosition = 0f;
        }

        // ---------------------------------------------------------------- saving

        private void Save()
        {
            DanDefinition definition = Build();
            if (definition == null)
            {
                UiSound.Play(UiCue.Error);
                return;
            }

            if (_source != null && string.Equals(_source.ShareText, definition.ShareText, StringComparison.Ordinal))
            {
                Close();
                _toast?.Invoke(L.T("内容没有变化"));
                return;
            }

            if (_onSave(_source, definition)) Close();
        }

        /// <summary>The definition the form describes; null after marking what is wrong.</summary>
        private DanDefinition Build()
        {
            ClearMessage();
            var links = new List<string>();
            var rows = new List<int>();
            var rates = new List<float>();
            for (int i = 0; i < _links.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(_links[i])) continue;
                if (!float.TryParse(_rates[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float rate) ||
                    !(rate >= PracticeStep.MIN_SPEED && rate <= PracticeStep.MAX_SPEED))
                {
                    DanWidgets.SetFieldError(_rows[i].Rate, true);
                    ShowError(L.T("第 {0} 首的播放倍速须在 {1} 至 {2} 之间。", i + 1, PracticeStep.MIN_SPEED, PracticeStep.MAX_SPEED));
                    return null;
                }
                rates.Add(rate);
                links.Add(_links[i].Trim());
                rows.Add(i);
            }

            if (!float.TryParse(_restSeconds.text, NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds) ||
                !float.IsFinite(seconds) || seconds < 0)
            {
                if (_restEnabled)
                {
                    DanWidgets.SetFieldError(_restSeconds, true);
                    ShowError(L.T("请填写非负的休息秒数。"));
                    return null;
                }
                seconds = DanDefinition.DEFAULT_REST_SECONDS;
            }
            int? life = DanWidgets.ReadNumber(_life);
            if (life == null || life.Value <= 0)
            {
                DanWidgets.SetFieldError(_life, true);
                ShowError(L.T("初始生命值需要是大于 0 的整数"));
                return null;
            }

            var costs = new int[5];
            for (int i = 0; i < 5; i++)
            {
                int? cost = DanWidgets.ReadNumber(_damage[i]);
                if (cost == null)
                {
                    DanWidgets.SetFieldError(_damage[i], true);
                    ShowError(L.T("请填写 {0} 扣除的生命值，不扣除就填 0", DanCopy.JudgeNames[i]));
                    return null;
                }

                costs[i] = cost.Value;
            }

            try
            {
                return new DanDefinition(life.Value, new DanDamage(costs[0], costs[1], costs[2], costs[3], costs[4]), links,
                    _label.text, _emblem, _colorHex, _tier, _grade, _allowPause, _failOnZero, _restEnabled, seconds, rates);
            }
            catch (DanFieldException exception)
            {
                MarkField(exception.Field, rows);
                ShowError(DanCopy.Field(exception, links.Count));
                return null;
            }
        }

        private void MarkField(string field, List<int> rows)
        {
            if (field == "initialLife") DanWidgets.SetFieldError(_life, true);
            else if (field == "style.label") DanWidgets.SetFieldError(_label, true);
            else if (field == "style.color") DanWidgets.SetFieldError(_color, true);
            else if (field.StartsWith("damage.", StringComparison.Ordinal))
            {
                int judge = Array.IndexOf(DanCopy.JudgeNames, field.Substring(7).ToUpperInvariant());
                if (judge >= 0) DanWidgets.SetFieldError(_damage[judge], true);
            }
            else if (field.StartsWith("songs[", StringComparison.Ordinal))
            {
                int close = field.IndexOf(']');
                if (close > 6 && int.TryParse(field.Substring(6, close - 6), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                    && index < rows.Count)
                {
                    _rows[rows[index]].SetError(true);
                }
            }
        }

        private void ShowError(string message)
        {
            _message.text = message;
            _message.color = LibraryTheme.Colors.Danger;
        }

        private void ClearMessage()
        {
            _message.text = string.Empty;
            _message.color = LibraryTheme.Colors.TextMuted;
            DanWidgets.SetFieldError(_life, false);
            foreach (TMP_InputField field in _damage) DanWidgets.SetFieldError(field, false);
            DanWidgets.SetFieldError(_label, false);
            DanWidgets.SetFieldError(_restSeconds, false);
            foreach (SongRow row in _rows)
            {
                row.SetError(false);
                DanWidgets.SetFieldError(row.Rate, false);
            }
        }

        private void DeactivateFields()
        {
            _label.DeactivateInputField();
            _color.DeactivateInputField();
            _life.DeactivateInputField();
            foreach (TMP_InputField field in _damage) field.DeactivateInputField();
            _restSeconds.DeactivateInputField();
            foreach (SongRow row in _rows)
            {
                row.Link.DeactivateInputField();
                row.Rate.DeactivateInputField();
            }
        }

        /// <summary>One song of the form: its number, the link, what the link names, and the move and remove buttons.</summary>
        private sealed class SongRow
        {
            private const float BUTTON = 48f;

            private readonly DanEditorPanel _owner;
            private readonly Image _background;
            private readonly TextMeshProUGUI _number;
            private readonly TextMeshProUGUI _status;
            private readonly Button _up;
            private readonly Button _down;
            private int _index;

            internal SongRow(DanEditorPanel owner, RectTransform content, int index)
            {
                _owner = owner;
                Root = LibraryUi.CreateRect("Song" + index, content);
                Root.anchorMin = new Vector2(0f, 1f);
                Root.anchorMax = new Vector2(1f, 1f);
                Root.pivot = new Vector2(0.5f, 1f);
                Root.sizeDelta = new Vector2(0f, ROW_HEIGHT);
                _background = LibraryWidgets.Panel("Background", Root, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
                LibraryUi.Stretch(_background.rectTransform);

                Image disc = LibraryWidgets.Panel("Disc", Root, 22f, HomeTheme.Colors.Chip);
                LibraryWidgets.Place(disc.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(14f, -16f), new Vector2(44f, 44f));
                _number = LibraryWidgets.Label("Number", disc.transform, "1", 24f, LibraryTheme.Colors.TextPrimary, FontStyles.Normal,
                    TextAlignmentOptions.Center);
                LibraryUi.UseCondensedFont(_number);
                _number.overflowMode = TextOverflowModes.Overflow;
                LibraryUi.Stretch(_number.rectTransform);

                float right = 14f + BUTTON * 3f + 16f;
                Rate = LibraryWidgets.TextField("PlaybackRate", Root, 52f, L.T("倍速"), null, 19f);
                Rate.contentType = TMP_InputField.ContentType.DecimalNumber;
                LibraryWidgets.Place((RectTransform)Rate.transform, Vector2.one, Vector2.one,
                    new Vector2(-right, -12f), new Vector2(112f, 52f));
                Rate.onValueChanged.AddListener(value =>
                {
                    if (_index < _owner._rates.Count) _owner._rates[_index] = value;
                    DanWidgets.SetFieldError(Rate, false);
                });
                var rateLabel = LibraryWidgets.Label("RateLabel", Root, L.T("播放倍速"), 16f, LibraryTheme.Colors.TextMuted);
                LibraryWidgets.Place(rateLabel.rectTransform, Vector2.one, Vector2.one, new Vector2(-right, -68f), new Vector2(112f, 24f));
                right += 120f;
                Link = LibraryWidgets.TextField("Link", Root, 52f, L.T("粘贴谱面分享链接"), null, 19f);
                Link.textComponent.richText = false;
                Link.characterLimit = 2048;
                Link.contentType = TMP_InputField.ContentType.Standard;
                Link.keyboardType = TouchScreenKeyboardType.URL;
                LibraryWidgets.TopStrip((RectTransform)Link.transform, 72f, right, 12f, 52f);
                Link.onValueChanged.AddListener(OnChanged);
                Link.onEndEdit.AddListener(_ => Describe(true));
                _status = PackWidgets.UserLabel("Status", Root, string.Empty, 16f, LibraryTheme.Colors.TextMuted);
                LibraryWidgets.TopStrip(_status.rectTransform, 92f, right, 68f, 24f);

                _up = PackWidgets.SmallIconButton(Root, "Up", LibraryIcon.ChevronRight, () => _owner.Move(_index, -1), BUTTON, UiCue.None);
                ((RectTransform)_up.transform.Find("Glyph")).localEulerAngles = new Vector3(0f, 0f, 90f);
                _down = PackWidgets.SmallIconButton(Root, "Down", LibraryIcon.ChevronRight, () => _owner.Move(_index, 1), BUTTON, UiCue.None);
                ((RectTransform)_down.transform.Find("Glyph")).localEulerAngles = new Vector3(0f, 0f, -90f);
                Button remove = PackWidgets.SmallIconButton(Root, "Remove", LibraryIcon.Trash, () => _owner.Remove(_index), BUTTON, UiCue.None);
                Vector2 center = new Vector2(1f, 0.5f);
                LibraryWidgets.Place((RectTransform)remove.transform, center, center, new Vector2(-14f, 0f), new Vector2(BUTTON, BUTTON));
                LibraryWidgets.Place((RectTransform)_down.transform, center, center, new Vector2(-14f - (BUTTON + 6f), 0f), new Vector2(BUTTON, BUTTON));
                LibraryWidgets.Place((RectTransform)_up.transform, center, center, new Vector2(-14f - (BUTTON + 6f) * 2f, 0f), new Vector2(BUTTON, BUTTON));
            }

            internal RectTransform Root { get; }
            internal TMP_InputField Link { get; }
            internal TMP_InputField Rate { get; }

            internal void Bind(int index, string link, int count)
            {
                _index = index;
                Rate.SetTextWithoutNotify(_owner._rates[index]);
                _number.text = (index + 1).ToString(CultureInfo.InvariantCulture);
                Link.readOnly = DanLibrarySong.TryParse(link, out var librarySong);
                Link.SetTextWithoutNotify(librarySong?.Title ?? link ?? string.Empty);
                PackWidgets.SetEnabled(_up, index > 0);
                PackWidgets.SetEnabled(_down, index < count - 1);
                SetError(false);
                Describe(true);
            }

            internal void SetError(bool error)
            {
                DanWidgets.SetFieldError(Link, error);
                _background.color = error ? LibraryTheme.Colors.DangerSurface : LibraryTheme.Colors.Control;
            }

            private void OnChanged(string text)
            {
                if (_index < _owner._links.Count) _owner._links[_index] = text ?? string.Empty;
                SetError(false);
                _owner.UpdateCount();
                Describe(false);
            }

            /// <param name="lookUp">Also check whether the chart is already on this device (reads the install index).</param>
            private void Describe(bool lookUp)
            {
                if (_index >= _owner._links.Count) return;
                string link = _owner._links[_index];
                if (string.IsNullOrWhiteSpace(link))
                {
                    _status.text = L.T("支持 HTTPS、sonolus:// 与 open.sonolus.com 链接");
                    _status.color = LibraryTheme.Colors.TextMuted;
                    return;
                }

                DanSongInfo info = lookUp ? DanSongInfo.Resolve(link) : null;
                if (!lookUp)
                {
                    bool parsed = OpenSekai.Infrastructure.Sonolus.SonolusServerAddress.TryParse(link, out var server, out string level, out _)
                        && !string.IsNullOrEmpty(level);
                    _status.text = parsed ? server.Host + "  ·  " + level : L.T("无法识别这个链接");
                    _status.color = parsed ? LibraryTheme.Colors.TextMuted : LibraryTheme.Colors.Warning;
                    return;
                }

                if (!info.Valid)
                {
                    _status.text = L.T("无法识别这个链接");
                    _status.color = LibraryTheme.Colors.Warning;
                    return;
                }

                string source = info.LevelName != null ? info.Host + "  ·  " + info.LevelName : info.Host;
                _status.text = info.Installed
                    ? L.T("本机已有") + "  ·  " + info.Title + (info.Difficulty != null ? "  ·  " + info.Difficulty : string.Empty)
                    : source + "  ·  " + info.Availability;
                _status.color = info.Installed ? DanCopy.Life : LibraryTheme.Colors.TextMuted;
            }
        }
    }
}
