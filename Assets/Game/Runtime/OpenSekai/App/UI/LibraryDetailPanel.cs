using System;
using System.Collections.Generic;
using System.Globalization;
using LitMotion;
using LitMotion.Extensions;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Packages;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>What the button at the end of the metadata row does for the chart on screen.</summary>
    internal enum ChartInfoAccess
    {
        /// <summary>Reads 详情 and opens the chart's 详情 card.</summary>
        Open,
        /// <summary>Reads 检查: the Ranked status is not on record yet, and one tap looks it up.</summary>
        Check,
        /// <summary>Reads 检查中 while that lookup runs.</summary>
        Checking,
        /// <summary>Reads 详情 but greyed out; a tap only says why.</summary>
        Blocked
    }

    /// <summary>
    /// Right side of the library page: the selected package's jacket, credits and best record, and
    /// the controls that start it. The accent color follows the jacket.
    /// </summary>
    internal sealed class LibraryDetailPanel : IDisposable
    {
        private const float GAP = 32f;
        private const float INFO_LEFT = 40f;
        private const float ACTION_HEIGHT = LibraryTheme.Layout.PRIMARY_BUTTON_HEIGHT;
        private const float MODE_WIDTH = 212f;
        // The play icon sits this far left of the start label's centre, plus half the label's width:
        // the label is inset 40 on the left, and the icon (26 wide) keeps a 14 gap before the text.
        private const float START_ICON_LEAD = 7f;
        private const float CARD_PADDING_X = 36f;
        private const float CARD_PADDING_Y = 28f;
        private const float JUDGE_WIDTH = 108f;
        private const float TITLE_LINE_HEIGHT = 58f;
        private const float DIFFICULTY_HEIGHT = 36f;
        private const float DIFFICULTY_PADDING = 14f;
        private const float DIFFICULTY_MAX_WIDTH = 120f;
        private const float METADATA_GAP = 12f;
        /// <summary>Optical lift of the 详情 button above the difficulty chip's centre line.</summary>
        internal const float DETAILS_LIFT = 2f;
        private const float DETAILS_WIDTH = 106f;
        private const float HINT_HEIGHT = 44f;
        private const float HINT_HOLD = 2.4f;
        private const float CLEAR_WIDTH = 170f;
        private const float CLEAR_HEIGHT = 36f;
        private const float CLEAR_GLOW = 10f;
        private const byte CLEAR_GLOW_OPACITY = 170;

        private static readonly string[] _judgeNames = { "PERFECT", "GREAT", "GOOD", "BAD", "MISS" };
        private static Color32 CardColor => LibraryTheme.Colors.CardGlass;
        private static Color32 BlockedControl => LibraryTheme.Colors.Overlay(7);
        private static Color32 BlockedLabel => HomeTheme.Colors.WithAlpha(LibraryTheme.Colors.TextMuted, 140);

        private readonly Action<bool> _play;
        private RectTransform _content;
        private CanvasGroup _contentGroup;
        private RectTransform _coverFrame;
        private Image _cover;
        private GameObject _coverPlaceholder;
        private TextMeshProUGUI _mystery;
        private Image _details;
        private TextMeshProUGUI _detailsLabel;
        private RectTransform _hint;
        private CanvasGroup _hintGroup;
        private TextMeshProUGUI _hintText;
        private RectTransform _difficultyChip;
        private TextMeshProUGUI _difficulty;
        private TextMeshProUGUI _level;
        private TextMeshProUGUI _length;
        private TextMeshProUGUI _title;
        private RectTransform _info;
        private readonly RectTransform[] _creditNames = new RectTransform[3];
        private readonly TextMeshProUGUI[] _credits = new TextMeshProUGUI[3];
        private RectTransform _previewRow;
        private Image _previewIcon;
        private Image _previewFill;

        private GameObject _record;
        private TextMeshProUGUI _rank;
        private TextMeshProUGUI _score;
        private TextMeshProUGUI _clear;
        private Image _clearRing;
        private Image _clearFill;
        private Image _clearGlow;
        private TextMeshProUGUI _played;
        private readonly TextMeshProUGUI[] _judges = new TextMeshProUGUI[_judgeNames.Length];
        private TextMeshProUGUI _combo;
        private GameObject _noRecord;
        private TextMeshProUGUI _noRecordTitle;
        private TextMeshProUGUI _noRecordBody;

        private const float MODE_TILE_SIZE = 36f;
        private const float MODE_TILE_GAP = 6f;
        private const float MODE_ICON_SIZE = 28f;
        private const float MODE_LABEL_GAP = 12f;
        private const float MODE_PADDING = 18f;
        private const float PREVIEW_LABEL_MAX_WIDTH = 160f;
        private Image _modesIcon;
        private TextMeshProUGUI _modesLabel;
        private readonly Image[] _modeTiles = new Image[LibraryModes.All.Length];
        private readonly Image[] _modeTileIcons = new Image[LibraryModes.All.Length];

        internal Action OpenStatistics { get; set; }
        private Button _moreButton;
        private Image _moreIcon;
        private Button _startButton;
        private Image _startBackground;
        private TextMeshProUGUI _startLabel;
        private Image _startIcon;

        private MotionHandle _showMotion;
        private MotionHandle _accentMotion;
        private MotionHandle _hintMotion;
        private Color _accent = LibraryTheme.Colors.DefaultAccent;
        private bool _playable;
        private bool _random;

        /// <param name="root">Rect the panel fills.</param>
        /// <param name="coverTop">Top inset of the first song when grouping is off.</param>
        /// <param name="play">Starts the selected package; the argument is the 自动演奏 switch.</param>
        /// <param name="more">Opens export and delete for the selected package.</param>
        /// <param name="details">The 详情 / 检查 button; the owner decides from <see cref="Access"/> what a tap does.</param>
        /// <param name="stepwise">Leave the build to the owner, a piece per step, through <see cref="Steps"/>.</param>
        internal LibraryDetailPanel(RectTransform root, float coverTop, Action<bool> play, Action more, Action details, Action openModes = null,
            bool stepwise = false)
        {
            _play = play;
            Steps = Build(root, coverTop, more, details, openModes);
            if (!stepwise) LibraryUi.RunSteps(Steps);
        }

        /// <summary>The build, a piece per step; the panel is usable once it has run to the end.</summary>
        internal IEnumerator<object> Steps { get; }

        private IEnumerator<object> Build(RectTransform root, float coverTop, Action more, Action details, Action openModes)
        {
            _content = LibraryUi.CreateRect("Detail", root);
            LibraryUi.Stretch(_content);
            _contentGroup = _content.gameObject.AddComponent<CanvasGroup>();
            float coverBottom = LibraryTheme.Layout.DETAIL_COVER_SIZE;
            float coverSize = coverBottom - coverTop;

            // Jacket.
            _coverFrame = LibraryUi.CreateRect("Cover", _content);
            LibraryWidgets.Place(
                _coverFrame, new Vector2(0f, 1f), new Vector2(0.5f, 0.5f),
                new Vector2(coverSize * 0.5f, -coverTop - coverSize * 0.5f), new Vector2(coverSize, coverSize));
            LibraryWidgets.Shadow(
                _coverFrame, LibraryTheme.Radius.PANEL, LibraryTheme.CoverShadow.BLUR,
                LibraryTheme.CoverShadow.DROP, LibraryTheme.CoverShadow.OPACITY);
            Image frame = LibraryWidgets.Panel("Frame", _coverFrame, LibraryTheme.Radius.PANEL, LibraryTheme.Colors.CoverPlaceholder);
            LibraryUi.Stretch(frame.rectTransform);
            frame.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            Image placeholderShape = LibraryWidgets.Panel("Shape", frame.transform, 80f, LibraryTheme.Colors.SurfaceSelected);
            LibraryWidgets.Place(placeholderShape.rectTransform, Vector2.zero, Vector2.zero,
                new Vector2(coverSize * 0.52f, -coverSize * 0.10f), Vector2.one * (coverSize * 0.58f));
            Image placeholderLabel = LibraryWidgets.Panel("Placeholder", frame.transform, 6f, LibraryTheme.Colors.Shade(140));
            LibraryWidgets.Place(placeholderLabel.rectTransform, Vector2.zero, Vector2.zero,
                new Vector2(20f, 18f), new Vector2(82f, 26f));
            TextMeshProUGUI placeholder = LibraryWidgets.Label(
                "Label", placeholderLabel.transform, L.T("封面占位"), 14f, LibraryTheme.Colors.TextPrimary,
                alignment: TextAlignmentOptions.Center);
            LibraryUi.Stretch(placeholder.rectTransform);
            _coverPlaceholder = placeholderLabel.gameObject;
            _mystery = LibraryWidgets.QuestionMark(frame.transform, 240f);
            _cover = LibraryUi.CreateImage("Jacket", frame.transform, Color.white);
            _cover.raycastTarget = false;
            _cover.enabled = false;
            LibraryUi.Stretch(_cover.rectTransform);
            yield return null;
            // Title and credits, to the right of the jacket.
            RectTransform info = LibraryUi.CreateRect("Info", _content);
            _info = info;
            LibraryWidgets.TopStrip(info, coverSize + INFO_LEFT, 0f, coverTop + 8f, coverSize - 8f);

            // Stays tappable when blocked, so the tap can explain itself.
            Button detailsButton = LibraryWidgets.PillButton("Details", info, L.T("详情"), () => details?.Invoke(), DETAILS_WIDTH, 48f,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 21f, sound: UiCue.None);
            _details = (Image)detailsButton.targetGraphic;
            _detailsLabel = detailsButton.GetComponentInChildren<TextMeshProUGUI>();
            LibraryWidgets.Place(_details.rectTransform, Vector2.one, new Vector2(1f, 0.5f),
                new Vector2(0f, -DIFFICULTY_HEIGHT * 0.5f + DETAILS_LIFT), _details.rectTransform.sizeDelta);

            Image chip = LibraryWidgets.Panel("Difficulty", info, LibraryTheme.Radius.CHIP, LibraryTheme.Colors.Hairline);
            _difficultyChip = chip.rectTransform;
            _difficulty = LibraryWidgets.Label(
                "Label", chip.transform, string.Empty, 22f, LibraryTheme.Colors.TextSecondary,
                FontStyles.Bold, TextAlignmentOptions.Center);
            LibraryUi.UseSpacedCondensedFont(_difficulty, 2f * 100f / _difficulty.fontSize);
            LibraryWidgets.Inset(_difficulty.rectTransform, DIFFICULTY_PADDING, 0f, DIFFICULTY_PADDING, 0f);
            _level = LibraryWidgets.Label("Level", info, string.Empty, 22f, LibraryTheme.Colors.TextSecondary, FontStyles.Bold);
            LibraryUi.UseCondensedFont(_level);
            _length = LibraryWidgets.Label("Length", info, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);

            _title = LibraryUi.CreateText(
                "Title", info, string.Empty, LibraryTheme.FontSize.DETAIL_TITLE, FontStyles.Bold, TextAlignmentOptions.TopLeft);
            _title.color = LibraryTheme.Colors.TextPrimary;
            _title.textWrappingMode = TextWrappingModes.Normal;
            _title.overflowMode = TextOverflowModes.Overflow;
            _title.maxVisibleLines = 2;
            var face = _title.font != null ? _title.font.faceInfo : default;
            if (face.pointSize > 0f)
            {
                float defaultLineHeight = face.lineHeight * face.scale * _title.fontSize / face.pointSize;
                _title.lineSpacing = (TITLE_LINE_HEIGHT - defaultLineHeight) * 100f / _title.fontSize;
            }

            string[] creditNames = { L.T("演唱"), L.T("作曲"), L.T("谱面作者") };
            for (int i = 0; i < _credits.Length; i++)
            {
                TextMeshProUGUI name = LibraryWidgets.Label(
                    "CreditName" + i, info, creditNames[i], LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted);
                _creditNames[i] = name.rectTransform;
                _credits[i] = LibraryWidgets.Label(
                    "Credit" + i, info, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextSecondary);
            }

            Image hint = LibraryWidgets.Panel("Hint", info, LibraryTheme.Radius.Pill(HINT_HEIGHT), LibraryTheme.Colors.SurfaceRaised);
            LibraryWidgets.Outline(hint, HINT_HEIGHT * 0.5f);
            _hint = hint.rectTransform;
            _hintGroup = hint.gameObject.AddComponent<CanvasGroup>();
            _hintGroup.blocksRaycasts = false;
            _hintText = LibraryWidgets.Label(
                "Text", _hint, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextPrimary,
                alignment: TextAlignmentOptions.Center);
            LibraryWidgets.Inset(_hintText.rectTransform, 20f, 0f, 20f, 0f);
            _hint.gameObject.SetActive(false);

            _previewRow = LibraryUi.CreateRect("Preview", info);
            LibraryWidgets.BottomStrip(_previewRow, 0f, 0f, 0f, 26f);
            _previewIcon = LibraryWidgets.Icon(_previewRow, LibraryIcon.Wave, LibraryTheme.Colors.DefaultAccent, 26f);
            LibraryWidgets.Place(_previewIcon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                Vector2.zero, new Vector2(26f, 26f));
            TextMeshProUGUI previewLabel = LibraryWidgets.Label(
                "Label", _previewRow, L.T("试听中"), 18f, LibraryTheme.Colors.TextSecondary);
            // As wide as the label in the current language: the track takes the rest of the row.
            float previewLabelWidth = Mathf.Min(
                Mathf.Ceil(previewLabel.GetPreferredValues(previewLabel.text).x), PREVIEW_LABEL_MAX_WIDTH);
            LibraryWidgets.Place(previewLabel.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(40f, 0f), new Vector2(previewLabelWidth, 26f));
            Image track = LibraryWidgets.Panel("Track", _previewRow, 2f, LibraryTheme.Colors.Overlay(31));
            LibraryWidgets.BottomStrip(track.rectTransform, 40f + previewLabelWidth + 14f, 0f, 11f, 4f);
            _previewFill = LibraryWidgets.Panel("Progress", track.transform, 2f, LibraryTheme.Colors.DefaultAccent);
            _previewFill.rectTransform.anchorMin = Vector2.zero;
            _previewFill.rectTransform.anchorMax = Vector2.one;
            _previewFill.rectTransform.offsetMin = Vector2.zero;
            _previewFill.rectTransform.offsetMax = Vector2.zero;
            SetPreviewProgress(null);

            yield return null;
            // Best record, filling the space between the jacket and the action row.
            Image card = LibraryWidgets.Panel("Record", _content, LibraryTheme.Radius.PANEL, CardColor);
            LibraryWidgets.Inset(card.rectTransform, 0f, ACTION_HEIGHT + GAP, 0f, coverBottom + GAP);
            Image outline = LibraryWidgets.Shape(
                "Outline", card.transform, LibraryShapes.Ring(LibraryTheme.Radius.PANEL, 1f), LibraryTheme.Colors.Hairline);
            LibraryUi.Stretch(outline.rectTransform);

            card.raycastTarget = true;
            var statistics = card.gameObject.AddComponent<Button>();
            statistics.targetGraphic = card;
            statistics.transition = Selectable.Transition.None;
            statistics.onClick.AddListener(() => { if (!_random) OpenStatistics?.Invoke(); });

            RectTransform record = LibraryUi.CreateRect("Best", card.transform);
            LibraryWidgets.Inset(record, CARD_PADDING_X, CARD_PADDING_Y, CARD_PADDING_X, CARD_PADDING_Y);
            _record = record.gameObject;

            _rank = LibraryWidgets.Label(
                "Rank", record, string.Empty, 112f, LibraryTheme.Colors.DefaultAccent, FontStyles.Bold, TextAlignmentOptions.Center);
            LibraryUi.UseCondensedFont(_rank);
            _rank.overflowMode = TextOverflowModes.Overflow;
            LibraryWidgets.Place(_rank.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, new Vector2(96f, 96f));
            TextMeshProUGUI bestCaption = LibraryWidgets.Label(
                "BestCaption", record, L.T("最佳成绩  ·  统计与歌单"), LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(bestCaption.rectTransform, 128f, 240f, 4f, 26f);
            _score = LibraryWidgets.Label(
                "Score", record, string.Empty, LibraryTheme.FontSize.SCORE, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryUi.UseCondensedFont(_score);
            _score.overflowMode = TextOverflowModes.Overflow;
            LibraryWidgets.TopStrip(_score.rectTransform, 128f, 240f, 30f, 66f);

            // A plain ring for the other clear states; AP and FC fill it the way the song list's badges are.
            RectTransform clear = LibraryUi.CreateRect("Clear", record);
            LibraryWidgets.Place(
                clear, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, -8f), new Vector2(CLEAR_WIDTH, CLEAR_HEIGHT));
            _clearGlow = LibraryWidgets.Shape(
                "Glow", clear, LibraryShapes.Shadow(CLEAR_HEIGHT * 0.5f, CLEAR_GLOW), Color.clear);
            LibraryWidgets.Inset(_clearGlow.rectTransform, -CLEAR_GLOW, -CLEAR_GLOW, -CLEAR_GLOW, -CLEAR_GLOW);
            _clearFill = LibraryUi.CreateImage("Fill", clear, Color.white);
            _clearFill.raycastTarget = false;
            LibraryUi.Stretch(_clearFill.rectTransform);
            _clearRing = LibraryWidgets.Shape(
                "Ring", clear, LibraryShapes.Ring(CLEAR_HEIGHT * 0.5f, 2f), LibraryTheme.Colors.Overlay(72));
            LibraryUi.Stretch(_clearRing.rectTransform);
            _clear = LibraryWidgets.Label(
                "Label", clear, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Center);
            LibraryUi.UseCondensedFont(_clear);
            LibraryUi.Stretch(_clear.rectTransform);
            _played = LibraryWidgets.Label(
                "Played", record, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Right);
            LibraryWidgets.Place(
                _played.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, -54f), new Vector2(240f, 28f));

            Image divider = LibraryUi.CreateImage("Divider", record, LibraryTheme.Colors.Hairline);
            divider.raycastTarget = false;
            LibraryWidgets.TopStrip(divider.rectTransform, 0f, 0f, 116f, 1f);

            for (int i = 0; i < _judgeNames.Length; i++)
            {
                // Each grade is named in its own color behind a bar of it, so the five are told apart at a glance.
                float x = i * JUDGE_WIDTH + LibraryWidgets.JUDGE_BAR_INSET;
                float width = JUDGE_WIDTH - LibraryWidgets.JUDGE_BAR_INSET;
                Image bar = LibraryWidgets.JudgeBar(record, i, i * JUDGE_WIDTH, 0f, 0f);
                LibraryWidgets.Place(
                    bar.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(i * JUDGE_WIDTH, 5f), new Vector2(4f, 55f));
                TextMeshProUGUI caption = LibraryWidgets.Label(
                    "JudgeName" + i, record, _judgeNames[i], 19f, LibraryTheme.Colors.Judgements[i]);
                LibraryUi.UseSpacedCondensedFont(caption, 1f);
                caption.overflowMode = TextOverflowModes.Overflow;
                LibraryWidgets.Place(
                    caption.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(x, 40f), new Vector2(width, 24f));
                _judges[i] = LibraryWidgets.Label("Judge" + i, record, string.Empty, 32f, LibraryTheme.Colors.TextPrimary);
                LibraryUi.UseCondensedFont(_judges[i]);
                LibraryWidgets.Place(
                    _judges[i].rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(x, 0f), new Vector2(width, 40f));
            }

            TextMeshProUGUI comboCaption = LibraryWidgets.Label(
                "ComboCaption", record, L.T("最大连击"), 16f, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Right);
            LibraryWidgets.Place(
                comboCaption.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(0f, 40f), new Vector2(220f, 22f));
            _combo = LibraryWidgets.Label(
                "Combo", record, string.Empty, 32f, LibraryTheme.Colors.TextPrimary, FontStyles.Normal, TextAlignmentOptions.Right);
            _combo.richText = true;
            LibraryUi.UseCondensedFont(_combo);
            LibraryWidgets.Place(
                _combo.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(240f, 40f));

            RectTransform noRecord = LibraryUi.CreateRect("NoRecord", card.transform);
            LibraryWidgets.Inset(noRecord, CARD_PADDING_X, CARD_PADDING_Y, CARD_PADDING_X, CARD_PADDING_Y);
            _noRecord = noRecord.gameObject;
            _noRecordTitle = LibraryWidgets.Label(
                "Title", noRecord, string.Empty, LibraryTheme.FontSize.ROW_TITLE, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.Place(
                _noRecordTitle.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(0f, 6f), new Vector2(700f, 36f));
            _noRecordBody = LibraryUi.CreateText(
                "Body", noRecord, string.Empty, LibraryTheme.FontSize.BODY, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            _noRecordBody.color = LibraryTheme.Colors.TextMuted;
            _noRecordBody.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            _noRecordBody.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            _noRecordBody.rectTransform.pivot = new Vector2(0.5f, 1f);
            _noRecordBody.rectTransform.offsetMin = new Vector2(0f, -64f);
            _noRecordBody.rectTransform.offsetMax = new Vector2(0f, -4f);

            yield return null;
            // Action row.
            RectTransform actions = LibraryUi.CreateRect("Actions", _content);
            LibraryWidgets.BottomStrip(actions, 0f, 0f, 0f, ACTION_HEIGHT);

            // 模式 names itself with an icon and its label; every mode that is on adds its square.
            Button modes = LibraryWidgets.PillButton(
                "Modes", actions, string.Empty, () => openModes?.Invoke(), MODE_WIDTH, ACTION_HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.Outline((Image)modes.targetGraphic, ACTION_HEIGHT * 0.5f);
            _modesIcon = LibraryWidgets.Icon(modes.transform, LibraryIcon.Grid, LibraryTheme.Colors.TextSecondary, MODE_ICON_SIZE);
            _modesLabel = LibraryWidgets.Label(
                "ModesLabel", modes.transform, L.T("模式"), 22f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.Place((RectTransform)modes.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                Vector2.zero, new Vector2(MODE_WIDTH, ACTION_HEIGHT));
            for (int i = 0; i < _modeTiles.Length; i++)
            {
                LibraryMode mode = LibraryModes.All[i];
                _modeTiles[i] = LibraryWidgets.Panel(
                    mode + "Tile", modes.transform, MODE_TILE_SIZE * LibraryModeRow.TILE_RADIUS, LibraryModes.Tint(mode));
                _modeTileIcons[i] = LibraryWidgets.Icon(
                    _modeTiles[i].transform, LibraryModes.Icon(mode), LibraryTheme.Colors.TextOnAccent, 22f);
            }
            RefreshModes();

            _moreButton = LibraryWidgets.PillButton(
                "More", actions, string.Empty, () => more?.Invoke(), ACTION_HEIGHT, ACTION_HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.None);
            _moreIcon = LibraryWidgets.Icon(_moreButton.transform, LibraryIcon.More, LibraryTheme.Colors.TextPrimary, 28f);
            LibraryWidgets.Place(
                (RectTransform)_moreButton.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero,
                new Vector2(ACTION_HEIGHT, ACTION_HEIGHT));

            _startButton = LibraryWidgets.PillButton(
                "Start", actions, L.T("开始演奏"), Start, 0f, ACTION_HEIGHT,
                LibraryTheme.Colors.DefaultAccent, LibraryTheme.Colors.TextOnAccent, 28f, FontStyles.Bold, UiCue.None);
            LibraryWidgets.Inset((RectTransform)_startButton.transform, MODE_WIDTH + 20f, 0f, ACTION_HEIGHT + 20f, 0f);
            _startBackground = (Image)_startButton.targetGraphic;
            _startLabel = _startButton.GetComponentInChildren<TextMeshProUGUI>();
            _startIcon = LibraryWidgets.Icon(_startButton.transform, LibraryIcon.Play, LibraryTheme.Colors.TextOnAccent, 26f);
            _startIcon.rectTransform.anchoredPosition = new Vector2(-63f, 0f);

            Show(null, null, false);
        }

        /// <summary>
        /// Puts the play icon just before the start label's text, which is centred and as wide as the
        /// language makes it; a fixed offset only fits the source text.
        /// </summary>
        private void PlaceStartIcon()
        {
            float width = _startLabel.GetPreferredValues(_startLabel.text).x;
            float room = _startLabel.rectTransform.rect.width;
            if (room > 0f) width = Mathf.Min(width, room);
            _startIcon.rectTransform.anchoredPosition = new Vector2(-START_ICON_LEAD - width * 0.5f, 0f);
        }

        /// <summary>
        /// Lays the 模式 button out: its label, led by the plain mode icon while nothing is on and by
        /// the square of each mode that is on otherwise, so the page says how the next play will run
        /// without opening the card. The whole group stays centered. The label takes its own width in the
        /// current language and is left out when the squares leave no room for all of it: they say enough.
        /// </summary>
        internal void RefreshModes()
        {
            int count = 0;
            foreach (LibraryMode slot in LibraryModes.All)
            {
                if (LibraryModes.Enabled(LibraryModes.Shown(slot))) count++;
            }

            float lead = count == 0 ? MODE_ICON_SIZE : count * MODE_TILE_SIZE + (count - 1) * MODE_TILE_GAP;
            float labelWidth = Mathf.Ceil(_modesLabel.GetPreferredValues(_modesLabel.text).x);
            bool labelFits = labelWidth <= MODE_WIDTH - MODE_PADDING * 2f - lead - MODE_LABEL_GAP;
            _modesLabel.enabled = labelFits;
            float left = -(lead + (labelFits ? MODE_LABEL_GAP + labelWidth : 0f)) * 0.5f;
            Vector2 center = new Vector2(0.5f, 0.5f);
            Vector2 leftCenter = new Vector2(0f, 0.5f);

            _modesIcon.enabled = count == 0;
            LibraryWidgets.Place(_modesIcon.rectTransform, center, leftCenter, new Vector2(left, 0f), new Vector2(MODE_ICON_SIZE, MODE_ICON_SIZE));
            LibraryWidgets.Place(_modesLabel.rectTransform, center, leftCenter,
                new Vector2(left + lead + MODE_LABEL_GAP, 0f), new Vector2(labelWidth, 32f));

            float x = left;
            for (int i = 0; i < _modeTiles.Length; i++)
            {
                LibraryMode shown = LibraryModes.Shown(LibraryModes.All[i]);
                bool on = LibraryModes.Enabled(shown);
                _modeTiles[i].gameObject.SetActive(on);
                if (!on) continue;
                _modeTiles[i].color = LibraryModes.Tint(shown);
                _modeTileIcons[i].sprite = LibraryShapes.Icon(LibraryModes.Icon(shown));
                LibraryWidgets.Place(_modeTiles[i].rectTransform, center, leftCenter, new Vector2(x, 0f), new Vector2(MODE_TILE_SIZE, MODE_TILE_SIZE));
                x += MODE_TILE_SIZE + MODE_TILE_GAP;
            }
        }

        internal ChartInfoAccess Access { get; private set; }

        internal void SetAccess(ChartInfoAccess access)
        {
            Access = access;
            bool blocked = access == ChartInfoAccess.Blocked;
            _details.color = blocked ? BlockedControl : LibraryTheme.Colors.Control;
            _detailsLabel.color = blocked ? BlockedLabel
                : access == ChartInfoAccess.Checking ? LibraryTheme.Colors.TextMuted : LibraryTheme.Colors.TextPrimary;
            _detailsLabel.text = access == ChartInfoAccess.Check ? L.T("检查")
                : access == ChartInfoAccess.Checking ? L.T("检查中…") : L.T("详情");
        }

        /// <summary>A short note under the 详情 button, gone again after a moment.</summary>
        internal void ShowHint(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            _hintText.text = text;
            float width = Mathf.Ceil(_hintText.GetPreferredValues(text).x) + 40f;
            if (_info.rect.width > 0f) width = Mathf.Min(width, _info.rect.width);
            LibraryWidgets.Place(_hint, Vector2.one, Vector2.one,
                new Vector2(0f, -DIFFICULTY_HEIGHT - 14f + DETAILS_LIFT), new Vector2(width, HINT_HEIGHT));
            _hint.SetAsLastSibling();
            _hint.gameObject.SetActive(true);
            _hintMotion.TryCancel();
            const float FADE_IN = 0.15f;
            const float FADE_OUT = 0.3f;
            const float TOTAL = FADE_IN + HINT_HOLD + FADE_OUT;
            _hintMotion = LMotion.Create(0f, TOTAL, TOTAL)
                .WithOnComplete(() => _hint.gameObject.SetActive(false))
                .Bind(this, static (time, panel) =>
                {
                    float shown = Mathf.Min(Mathf.Clamp01(time / FADE_IN), Mathf.Clamp01((TOTAL - time) / FADE_OUT));
                    panel._hintGroup.alpha = shown;
                    panel._hint.anchoredPosition = new Vector2(0f, -DIFFICULTY_HEIGHT - 14f + DETAILS_LIFT + 6f * (1f - shown));
                });
        }

        internal void HideHint()
        {
            _hintMotion.TryCancel();
            _hintMotion = default;
            _hint.gameObject.SetActive(false);
        }

        /// <summary>Fills the panel for a package; null clears it for an empty list.</summary>
        internal void Show(SongPackageItem item, CustomMusicScorePlayHistorySummary summary, bool animate)
        {
            HideHint();
            _contentGroup.gameObject.SetActive(item != null);
            _cover.sprite = null;
            _cover.enabled = false;
            _random = LibraryModel.IsRandom(item);
            _coverPlaceholder.SetActive(!_random);
            _mystery.gameObject.SetActive(_random);
            // There is no chart to look up, export or delete before one is drawn.
            _details.gameObject.SetActive(!_random);
            _moreButton.interactable = !_random;
            _moreIcon.color = _random ? BlockedLabel : LibraryTheme.Colors.TextPrimary;
            if (item == null)
            {
                return;
            }

            SongPackageManifest manifest = item.Entry?.Manifest;
            _playable = LibraryModel.IsPlayable(item);
            _difficulty.text = LibraryModel.DifficultyLabel(item);
            _difficulty.color = LibraryTheme.Colors.Difficulty(manifest?.musicDifficultyType);
            int level = LibraryModel.PlayLevelOf(item);
            _level.text = level > 0 || _random ? "LV " + LibraryModel.LevelLabel(item) : string.Empty;
            LayoutDifficulty();
            _title.text = LibraryModel.BuildTitle(item);
            LayoutTitleAndCredits();
            _credits[0].text = _random ? LibraryModel.UNKNOWN : OrDash(manifest?.singer);
            _credits[1].text = _random ? LibraryModel.UNKNOWN : OrDash(manifest?.composer);
            _credits[2].text = _random ? LibraryModel.UNKNOWN : OrDash(manifest?.userName);

            ShowScore(item, summary);

            _startButton.interactable = _playable;
            string unavailableReason = item.StatusText;
            _startLabel.text = _playable ? L.T("开始演奏") : L.T("无法演奏 · {0}", unavailableReason);
            LibraryUi.SetFontSize(_startLabel, _playable ? 28f : 24f);
            LibraryWidgets.Inset(_startLabel.rectTransform, _playable ? 40f : 0f, 0f, 0f, 0f);
            _startIcon.enabled = _playable;
            if (_playable) PlaceStartIcon();
            ApplyAccent();

            _showMotion.TryCancel();
            _showMotion = default;
            _contentGroup.alpha = 1f;
            _coverFrame.localScale = Vector3.one;
            if (animate)
            {
                _contentGroup.alpha = 0.3f;
                _coverFrame.localScale = new Vector3(0.96f, 0.96f, 1f);
                _showMotion = LSequence.Create()
                    .Append(LMotion.Create(_contentGroup.alpha, 1f, LibraryTheme.Motion.STANDARD)
                        .WithEase(LibraryTheme.Motion.FADE_EASE)
                        .BindToAlpha(_contentGroup))
                    .Join(LMotion.Create(_coverFrame.localScale, Vector3.one, LibraryTheme.Motion.STANDARD)
                        .WithEase(LibraryTheme.Motion.SELECT_EASE)
                        .BindToLocalScale(_coverFrame))
                    .Run();
            }
        }

        /// <summary>
        /// Redraws only the play-history part (length, best run, clear state, last played) of the
        /// package already shown: the cover, labels and motion stay as they are.
        /// </summary>
        internal void ShowScore(SongPackageItem item, CustomMusicScorePlayHistorySummary summary)
        {
            if (item == null)
            {
                return;
            }

            SongPackageManifest manifest = item.Entry?.Manifest;
            CustomMusicScorePlayHistoryRecord best = summary?.Best;
            long knownLength = best?.MusicLengthMs ?? 0L;
            if (knownLength <= 0 && item.HasAudio && manifest != null)
            {
                knownLength = manifest.secForMusicScoreMaker * 1000L;
            }
            _length.text = _random ? "?:??" : knownLength > 0 ? FormatLength(knownLength) : string.Empty;
            _record.SetActive(best != null);
            _noRecord.SetActive(best == null);
            if (best != null)
            {
                _rank.text = best.Rank ?? string.Empty;
                _score.text = best.TotalScore.ToString("N0", CultureInfo.InvariantCulture);
                _clear.text = LibraryModel.ClearLabel(summary);
                StyleClear(best.IsAllPerfect, !best.IsAllPerfect && best.IsFullCombo);
                _played.text = L.T("上次游玩 {0}", FormatDate(summary.LastPlayedAtUtc));
                _judges[0].text = best.PerfectCount.ToString("N0", CultureInfo.InvariantCulture);
                _judges[1].text = best.GreatCount.ToString("N0", CultureInfo.InvariantCulture);
                _judges[2].text = best.GoodCount.ToString("N0", CultureInfo.InvariantCulture);
                _judges[3].text = best.BadCount.ToString("N0", CultureInfo.InvariantCulture);
                _judges[4].text = best.MissCount.ToString("N0", CultureInfo.InvariantCulture);
                _combo.text = best.MaxCombo.ToString("N0", CultureInfo.InvariantCulture)
                    + "<size=70%><color=#9AA6B5> / " + best.TotalComboCount.ToString("N0", CultureInfo.InvariantCulture)
                    + "</color></size>";
            }
            else if (_random)
            {
                _noRecordTitle.text = LibraryModel.UNKNOWN;
                _noRecordBody.text = L.T("从当前列表随机抽取，全部抽完后再开始下一轮。");
            }
            else
            {
                bool playable = LibraryModel.IsPlayable(item);
                // Failed runs are plays too (the home card counts them) but leave no best (X-D1).
                int plays = summary?.PlayCount ?? 0;
                _noRecordTitle.text = !playable ? L.T("曲包不完整") : plays > 0 ? NoClearTitle(plays) : L.T("还没有游玩记录");
                _noRecordBody.text = !playable
                    ? L.T("{0}。重新导入完整的曲包后即可演奏。", item.StatusText)
                    : plays > 0
                        ? L.T("打完整首（不失败、不中途退出）后，这里会显示最佳成绩、判定分布和最大连击。")
                        : L.T("点此查看谱面统计与歌单。完成演奏后，这里会显示最佳成绩。");
            }
        }

        /// <summary>
        /// ALL PERFECT and FULL COMBO take the song list badge's chip, glow and dark letters; every
        /// other clear state keeps the plain ring with light letters.
        /// </summary>
        private void StyleClear(bool allPerfect, bool fullCombo)
        {
            bool award = allPerfect || fullCombo;
            _clearRing.enabled = !award;
            _clearFill.enabled = award;
            _clearGlow.enabled = award;
            if (!award)
            {
                _clear.color = LibraryTheme.Colors.TextPrimary;
                return;
            }

            _clearFill.sprite = LibraryShapes.AwardChip(allPerfect, new Vector2(CLEAR_WIDTH, CLEAR_HEIGHT), CLEAR_HEIGHT * 0.5f);
            Color32 glow = allPerfect ? LibraryTheme.Colors.AllPerfectGlow : LibraryTheme.Colors.FullComboGlow;
            glow.a = CLEAR_GLOW_OPACITY;
            _clearGlow.color = glow;
            _clear.color = allPerfect ? LibraryTheme.Colors.AllPerfectInk : LibraryTheme.Colors.FullComboInk;
        }

        internal static string NoClearTitle(int plays) =>
            L.N("已游玩 {1} 次，还没有完成记录", "已游玩 {1} 次，还没有完成记录", plays,
                plays.ToString("N0", CultureInfo.InvariantCulture));

        private void LayoutDifficulty()
        {
            float chipWidth = Mathf.Min(DIFFICULTY_MAX_WIDTH,
                Mathf.Ceil(_difficulty.GetPreferredValues(_difficulty.text).x) + DIFFICULTY_PADDING * 2f);
            Vector2 topLeft = new Vector2(0f, 1f);
            LibraryWidgets.Place(_difficultyChip, topLeft, topLeft, Vector2.zero,
                new Vector2(chipWidth, DIFFICULTY_HEIGHT));
            float cursor = chipWidth + METADATA_GAP;
            if (_level.text.Length > 0)
            {
                float levelWidth = Mathf.Ceil(_level.GetPreferredValues(_level.text).x);
                LibraryWidgets.Place(_level.rectTransform, topLeft, topLeft,
                    new Vector2(cursor, 0f), new Vector2(levelWidth, DIFFICULTY_HEIGHT));
                cursor += levelWidth + METADATA_GAP;
            }

            LibraryWidgets.TopStrip(_length.rectTransform, cursor, DETAILS_WIDTH + METADATA_GAP, 0f, DIFFICULTY_HEIGHT);
        }

        private void LayoutTitleAndCredits()
        {
            const float TITLE_TOP = 54f;
            const float CREDIT_GAP = 18f;
            const float CREDIT_NAME_WIDTH = 96f;
            float titleHeight = Mathf.Clamp(Mathf.Ceil(_title.GetPreferredValues(_title.text, _info.rect.width, 0f).y),
                TITLE_LINE_HEIGHT, TITLE_LINE_HEIGHT * 2f);
            LibraryWidgets.TopStrip(_title.rectTransform, 0f, 0f, TITLE_TOP, titleHeight);
            for (int i = 0; i < _credits.Length; i++)
            {
                float top = TITLE_TOP + titleHeight + CREDIT_GAP + i * 36f;
                Vector2 anchor = new Vector2(0f, 1f);
                LibraryWidgets.Place(_creditNames[i], anchor, anchor, new Vector2(0f, -top), new Vector2(CREDIT_NAME_WIDTH, 30f));
                LibraryWidgets.TopStrip(_credits[i].rectTransform, CREDIT_NAME_WIDTH + 8f, 0f, top, 30f);
            }
        }

        /// <summary>The jacket on screen, or null while it is still the placeholder.</summary>
        internal Sprite Cover => _cover.enabled ? _cover.sprite : null;

        internal void SetAudioLength(long milliseconds)
        {
            if (milliseconds > 0 && _length != null)
            {
                _length.text = FormatLength(milliseconds);
            }
        }

        internal void SetPreviewProgress(float? progress)
        {
            if (_previewRow == null)
            {
                return;
            }

            _previewRow.gameObject.SetActive(progress.HasValue);
            _previewFill.rectTransform.anchorMax = new Vector2(progress.GetValueOrDefault(), 1f);
        }

        /// <summary>Shows the jacket once it is decoded and moves the accent to its palette.</summary>
        internal void SetThumbnail(JacketThumbnail thumbnail)
        {
            _cover.sprite = thumbnail.Sprite;
            _cover.enabled = thumbnail.Sprite != null;
            _coverPlaceholder.SetActive(thumbnail.Sprite == null && !_random);
            SetAccent(thumbnail.Palette.Accent, true);
        }

        internal void SetAccent(Color32 accent, bool animate)
        {
            _accentMotion.TryCancel();
            _accentMotion = default;
            if (!animate)
            {
                _accent = accent;
                ApplyAccent();
                return;
            }

            _accentMotion = LMotion.Create(_accent, (Color)accent, LibraryTheme.Motion.SLOW)
                .WithEase(LibraryTheme.Motion.FADE_EASE)
                .WithImmediateBind(false)
                .Bind(this, static (value, panel) =>
                {
                    panel._accent = value;
                    panel.ApplyAccent();
                });
        }

        public void Dispose()
        {
            _showMotion.TryCancel();
            _accentMotion.TryCancel();
            _hintMotion.TryCancel();
        }

        private void ApplyAccent()
        {
            _rank.color = _accent;
            _startBackground.color = _playable ? _accent : (Color)LibraryTheme.Colors.Control;
            _startLabel.color = _playable ? LibraryTheme.Colors.TextOnAccent : LibraryTheme.Colors.TextSecondary;
            _previewIcon.color = _accent;
            _previewFill.color = _accent;
        }

        private void Start()
        {
            if (_playable)
            {
                UiSound.Play(UiCue.Start);
                _play?.Invoke(LibraryModes.Enabled(LibraryMode.Auto));
            }
            else
            {
                UiSound.Play(UiCue.Blocked);
            }
        }

        private static string OrDash(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "—" : value.Trim();
        }

        private static string FormatLength(long milliseconds)
        {
            long seconds = milliseconds / 1000L;
            return seconds / 60L + ":" + (seconds % 60L).ToString("00", CultureInfo.InvariantCulture);
        }

        private static string FormatDate(string isoUtc)
        {
            return DateTime.TryParse(isoUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime time)
                ? time.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : "—";
        }
    }
}
