using System;
using System.Collections.Generic;
using LitMotion;
using LitMotion.Extensions;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Pill button that shows a caption and the current choice, and opens a list of options under
    /// itself. The list lives on a page-wide overlay so it draws above the content, with a
    /// backdrop that closes it on a tap anywhere else.
    /// </summary>
    internal sealed class LibraryDropdown : MonoBehaviour
    {
        private const float POPUP_WIDTH = 260f;
        private const float POPUP_GAP = 10f;
        private const float POPUP_PADDING = 8f;
        private const float OPTION_HEIGHT = 52f;
        private const float OPTION_SPACING = 2f;
        private const float MARK_SIZE = 22f;

        // The direction switch above the options, and the hairline between them.
        private const float SWITCH_HEIGHT = 52f;
        private const float SWITCH_INSET = 4f;
        private const float SWITCH_GAP = 8f;
        private const float SEGMENT_WIDTH = (POPUP_WIDTH - POPUP_PADDING * 2f - SWITCH_INSET * 2f) * 0.5f;

        private const float BUTTON_PADDING = 22f;
        private const float CAPTION_GAP = 10f;

        /// <summary>Right of the choice: the chevron and the air around it, tighter once the caption is hidden.</summary>
        private const float VALUE_RIGHT = 46f;
        private const float VALUE_RIGHT_NARROW = 42f;

        private static readonly (LibrarySortDirection Direction, string Label)[] _directions =
        {
            (LibrarySortDirection.Ascending, L.Mark("升序")),
            (LibrarySortDirection.Descending, L.Mark("降序"))
        };

        private readonly List<Option> _options = new List<Option>();
        private RectTransform _overlay;
        private Image _background;
        private TextMeshProUGUI _caption;
        private float _captionWidth;
        private TextMeshProUGUI _value;
        private float _valueWidth;
        private RectTransform _chevron;
        private GameObject _popup;
        private RectTransform _panel;
        private CanvasGroup _panelGroup;
        private MotionHandle _openMotion;
        private IReadOnlyList<string> _labels = Array.Empty<string>();
        private int _selected;
        private Action<int> _onPick;
        private Color32 _accent = LibraryTheme.Colors.DefaultAccent;

        private Image _arrow;
        private LibrarySortDirection _direction;
        private Action<LibrarySortDirection> _onDirection;
        private RectTransform _switchHighlight;
        private TextMeshProUGUI[] _switchLabels;
        private MotionHandle _switchMotion;

        internal bool IsOpen => _popup != null && _popup.activeSelf;

        /// <summary>The button was given another size.</summary>
        internal Action Resized { get; set; }

        /// <summary>The button is wide enough for its caption and the whole current choice.</summary>
        internal bool FitsCaption =>
            ((RectTransform)transform).rect.width >= BUTTON_PADDING + _captionWidth + CAPTION_GAP + _valueWidth + VALUE_RIGHT;

        internal static void AttachActions(Button button, RectTransform overlay,
            IReadOnlyList<string> labels, Action<int> onPick)
        {
            LibraryDropdown dropdown = button.gameObject.AddComponent<LibraryDropdown>();
            dropdown._overlay = overlay;
            dropdown._background = (Image)button.targetGraphic;
            dropdown._labels = labels;
            dropdown._selected = -1;
            dropdown._onPick = onPick;
            button.onClick.AddListener(dropdown.Toggle);
        }

        /// <param name="parent">Where the button goes.</param>
        /// <param name="overlay">Page-wide rect, above the content, that hosts the option list.</param>
        /// <param name="caption">Muted word in front of the current choice, e.g. 排序.</param>
        /// <param name="width">Width of the button.</param>
        /// <param name="height">Height of the button.</param>
        internal static LibraryDropdown Create(Transform parent, RectTransform overlay, string caption, float width, float height)
        {
            Image background = LibraryWidgets.Panel("Dropdown-" + caption, parent, LibraryTheme.Radius.Pill(height), LibraryTheme.Colors.Control);
            background.raycastTarget = true;
            background.rectTransform.sizeDelta = new Vector2(width, height);
            LibraryWidgets.Outline(background, height * 0.5f);

            LibraryDropdown dropdown = background.gameObject.AddComponent<LibraryDropdown>();
            dropdown._overlay = overlay;
            dropdown._background = background;

            Button button = background.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(dropdown.Toggle);
            LibraryPressFeedback.Attach(background.gameObject);

            TextMeshProUGUI captionText = LibraryWidgets.Label(
                "Caption", background.transform, caption, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted);
            float captionWidth = captionText.GetPreferredValues(caption).x;
            dropdown._caption = captionText;
            dropdown._captionWidth = captionWidth;
            LibraryWidgets.Place(
                captionText.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(BUTTON_PADDING, 0f), new Vector2(captionWidth + 2f, height));

            dropdown._value = LibraryWidgets.Label(
                "Value", background.transform, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextPrimary,
                FontStyles.Bold);
            // Options can be a server's leaderboard titles, shown as written (P3-23); no local option uses tags.
            dropdown._value.richText = false;
            dropdown.ShowCaption(true);

            Image chevron = LibraryUi.CreateImage("Chevron", background.transform, LibraryTheme.Colors.TextSecondary);
            chevron.sprite = LibraryShapes.Chevron();
            chevron.raycastTarget = false;
            dropdown._chevron = chevron.rectTransform;
            LibraryWidgets.Place(
                dropdown._chevron, new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-28f, 0f), new Vector2(20f, 20f));
            return dropdown;
        }

        /// <summary>Sets the choices, the one shown on the button, and what a pick does.</summary>
        internal void SetOptions(IReadOnlyList<string> labels, int selected, Action<int> onPick)
        {
            _labels = labels ?? Array.Empty<string>();
            _selected = selected;
            _onPick = onPick;
            _value.text = selected >= 0 && selected < _labels.Count ? _labels[selected] : string.Empty;
            _valueWidth = Mathf.Ceil(_value.GetPreferredValues(_value.text).x);
            if (IsOpen)
            {
                RefreshOptions();
            }
        }

        /// <summary>
        /// Makes this a sort dropdown: an arrow for the direction takes the chevron's place on the button,
        /// and 升序 / 降序 sit above the options. Switching leaves the list open, so the result shows behind it.
        /// Called before the list first opens.
        /// </summary>
        internal void SetDirection(LibrarySortDirection direction, Action<LibrarySortDirection> onPick)
        {
            if (_arrow == null)
            {
                _arrow = LibraryWidgets.Icon(transform, LibraryIcon.Forward, LibraryTheme.Colors.TextSecondary, MARK_SIZE);
                _arrow.name = "Direction";
                LibraryWidgets.Place(
                    _arrow.rectTransform, new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-28f, 0f), new Vector2(MARK_SIZE, MARK_SIZE));
                _chevron.gameObject.SetActive(false);
            }

            _onDirection = onPick;
            _direction = direction;
            // The icon points right.
            _arrow.rectTransform.localEulerAngles = new Vector3(0f, 0f, direction == LibrarySortDirection.Ascending ? 90f : -90f);
            if (IsOpen)
            {
                RefreshSwitch(animate: true);
            }
        }

        /// <summary>
        /// Shows the caption, or gives its room to the choice. Only colors and insets change, since this can
        /// run while the layout is being rebuilt, when nothing may be switched off.
        /// </summary>
        internal void ShowCaption(bool shown)
        {
            _caption.color = shown ? LibraryTheme.Colors.TextMuted : new Color32(0, 0, 0, 0);
            float left = shown ? BUTTON_PADDING + _captionWidth + CAPTION_GAP : BUTTON_PADDING;
            LibraryWidgets.Inset(_value.rectTransform, left, 0f, shown ? VALUE_RIGHT : VALUE_RIGHT_NARROW, 0f);
        }

        /// <summary>Color of the current choice in the open list.</summary>
        internal void SetAccent(Color32 accent)
        {
            _accent = accent;
            if (IsOpen)
            {
                RefreshOptions();
            }
        }

        internal void Close()
        {
            if (!IsOpen)
            {
                return;
            }

            LibraryUi.PageHidden -= OnPageHidden;
            KillTween();
            _popup.SetActive(false);
            _background.color = LibraryTheme.Colors.Control;
            if (_chevron != null)
            {
                _chevron.localEulerAngles = Vector3.zero;
            }
        }

        private void OnDisable()
        {
            Close();
        }

        private void OnRectTransformDimensionsChange() => Resized?.Invoke();

        // The page went away with its canvas switched off rather than its objects.
        private void OnCanvasHierarchyChanged()
        {
            if (IsOpen && !LibraryUi.IsOnShownCanvas(this)) Close();
        }

        // The page went away with only its camera switched off, while the list was open.
        private void OnPageHidden(Canvas root)
        {
            if (root == LibraryUi.RootCanvasOf(this)) Close();
        }

        private void OnDestroy()
        {
            LibraryUi.PageHidden -= OnPageHidden;
            KillTween();
            if (_popup != null)
            {
                Destroy(_popup);
            }
        }

        private void Toggle()
        {
            if (IsOpen)
            {
                Close();
                UiSound.Play(UiCue.Collapse);
            }
            else
            {
                Open();
                UiSound.Play(UiCue.Expand);
            }
        }

        private void Open()
        {
            if (_popup == null)
            {
                BuildPopup();
            }

            RefreshOptions();
            RefreshSwitch(animate: false);

            // The list hangs from the button's bottom-left corner, in the overlay's space.
            var buttonRect = (RectTransform)transform;
            Vector3 corner = buttonRect.TransformPoint(new Vector3(buttonRect.rect.xMin, buttonRect.rect.yMin, 0f));
            Vector2 local = _overlay.InverseTransformPoint(corner);
            // Hangs upward from the top corner instead when the list would run off the bottom.
            Rect bounds = _overlay.rect;
            float listBottom = local.y - POPUP_GAP - _panel.sizeDelta.y;
            float below = bounds.center.y - bounds.height * 0.5f + POPUP_GAP;
            if (listBottom < below)
            {
                Vector3 top = buttonRect.TransformPoint(new Vector3(buttonRect.rect.xMin, buttonRect.rect.yMax, 0f));
                Vector2 localTop = _overlay.InverseTransformPoint(top);
                _panel.pivot = new Vector2(0f, 0f);
                _panel.anchoredPosition = new Vector2(localTop.x, localTop.y + POPUP_GAP);
            }
            else
            {
                _panel.pivot = new Vector2(0f, 1f);
                _panel.anchoredPosition = new Vector2(local.x, local.y - POPUP_GAP);
            }

            _popup.transform.SetAsLastSibling();
            _popup.SetActive(true);
            LibraryUi.PageHidden -= OnPageHidden;
            LibraryUi.PageHidden += OnPageHidden;
            _background.color = LibraryTheme.Colors.ControlActive;
            if (_chevron != null)
            {
                _chevron.localEulerAngles = new Vector3(0f, 0f, 180f);
            }

            KillTween();
            _panelGroup.alpha = 0f;
            _panel.localScale = new Vector3(1f, 0.92f, 1f);
            _openMotion = LSequence.Create()
                .Append(LMotion.Create(_panelGroup.alpha, 1f, LibraryTheme.Motion.FAST)
                    .WithEase(LibraryTheme.Motion.FADE_EASE)
                    .BindToAlpha(_panelGroup))
                .Join(LMotion.Create(_panel.localScale.y, 1f, LibraryTheme.Motion.FAST)
                    .WithEase(LibraryTheme.Motion.ENTER_EASE)
                    .BindToLocalScaleY(_panel))
                .Run();
        }

        private void BuildPopup()
        {
            RectTransform root = LibraryUi.CreateRect("DropdownPopup", _overlay);
            LibraryUi.Stretch(root);
            _popup = root.gameObject;

            Image backdrop = LibraryUi.CreateImage("Backdrop", root, HomeTheme.Colors.WithAlpha(LibraryTheme.Colors.Scrim, 90));
            LibraryUi.Stretch(backdrop.rectTransform);
            Button backdropButton = backdrop.gameObject.AddComponent<Button>();
            backdropButton.targetGraphic = backdrop;
            backdropButton.transition = Selectable.Transition.None;
            backdropButton.onClick.AddListener(Close);
            UiSound.Bind(backdropButton, UiCue.Collapse);

            Image panel = LibraryWidgets.Panel("Panel", root, 20f, LibraryTheme.Colors.SurfaceRaised);
            panel.raycastTarget = true;
            _panel = panel.rectTransform;
            _panel.anchorMin = new Vector2(0.5f, 0.5f);
            _panel.anchorMax = new Vector2(0.5f, 0.5f);
            _panel.pivot = new Vector2(0f, 1f);
            _panelGroup = panel.gameObject.AddComponent<CanvasGroup>();

            LibraryWidgets.Shadow(_panel, 20f, 40f, 16f, 150);
            Image outline = LibraryWidgets.Shape("Outline", _panel, LibraryShapes.Ring(20f, 1f), LibraryTheme.Colors.Hairline);
            LibraryUi.Stretch(outline.rectTransform);
            if (_onDirection != null)
            {
                BuildSwitch();
            }
        }

        private void BuildSwitch()
        {
            Image track = LibraryWidgets.Panel("Direction", _panel, LibraryTheme.Radius.Pill(SWITCH_HEIGHT), LibraryTheme.Colors.Control);
            LibraryWidgets.TopStrip(track.rectTransform, POPUP_PADDING, POPUP_PADDING, POPUP_PADDING, SWITCH_HEIGHT);
            LibraryWidgets.Outline(track, SWITCH_HEIGHT * 0.5f);

            const float INNER = SWITCH_HEIGHT - SWITCH_INSET * 2f;
            Vector2 left = new Vector2(0f, 0.5f);
            Image highlight = LibraryWidgets.Panel("Selected", track.transform, LibraryTheme.Radius.Pill(INNER), LibraryTheme.Colors.TextPrimary);
            _switchHighlight = highlight.rectTransform;
            LibraryWidgets.Place(_switchHighlight, left, left, new Vector2(SWITCH_INSET, 0f), new Vector2(SEGMENT_WIDTH, INNER));

            _switchLabels = new TextMeshProUGUI[_directions.Length];
            for (int i = 0; i < _directions.Length; i++)
            {
                LibrarySortDirection direction = _directions[i].Direction;
                Image hit = LibraryUi.CreateImage(direction.ToString(), track.transform, new Color32(0, 0, 0, 0));
                LibraryWidgets.Place(
                    hit.rectTransform, left, left, new Vector2(SWITCH_INSET + SEGMENT_WIDTH * i, 0f), new Vector2(SEGMENT_WIDTH, SWITCH_HEIGHT));
                Button button = hit.gameObject.AddComponent<Button>();
                button.targetGraphic = hit;
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(() => PickDirection(direction));
                _switchLabels[i] = LibraryWidgets.Label(
                    "Label", hit.transform, L.T(_directions[i].Label), LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextSecondary,
                    FontStyles.Normal, TextAlignmentOptions.Center);
                LibraryUi.Stretch(_switchLabels[i].rectTransform);
            }

            Image line = LibraryUi.CreateImage("DirectionLine", _panel, LibraryTheme.Colors.Hairline);
            line.raycastTarget = false;
            LibraryWidgets.TopStrip(line.rectTransform, POPUP_PADDING, POPUP_PADDING, POPUP_PADDING + SWITCH_HEIGHT + SWITCH_GAP, 1f);
        }

        private void PickDirection(LibrarySortDirection direction)
        {
            if (direction == _direction)
            {
                return;
            }

            UiSound.Play(UiCue.Select);
            // The host draws again and hands the new direction back through SetDirection.
            _onDirection?.Invoke(direction);
        }

        private void RefreshSwitch(bool animate)
        {
            if (_switchHighlight == null)
            {
                return;
            }

            int selected = 0;
            for (int i = 0; i < _directions.Length; i++)
            {
                bool current = _directions[i].Direction == _direction;
                if (current)
                {
                    selected = i;
                }

                _switchLabels[i].color = current ? LibraryTheme.Colors.TextOnAccent : LibraryTheme.Colors.TextSecondary;
                LibraryUi.ApplyCjkTextStyle(_switchLabels[i], current ? FontStyles.Bold : FontStyles.Normal);
            }

            float x = SWITCH_INSET + SEGMENT_WIDTH * selected;
            _switchMotion.TryCancel();
            _switchMotion = default;
            if (animate)
            {
                _switchMotion = LMotion.Create(_switchHighlight.anchoredPosition.x, x, LibraryTheme.Motion.STANDARD)
                    .WithEase(LibraryTheme.Motion.ENTER_EASE)
                    .BindToAnchoredPositionX(_switchHighlight);
            }
            else
            {
                _switchHighlight.anchoredPosition = new Vector2(x, 0f);
            }
        }

        /// <summary>Where the options start, below the direction switch when there is one.</summary>
        private float OptionsTop =>
            POPUP_PADDING + (_onDirection != null ? SWITCH_HEIGHT + SWITCH_GAP * 2f + 1f : 0f);

        private void RefreshOptions()
        {
            while (_options.Count < _labels.Count)
            {
                _options.Add(CreateOption(_options.Count));
            }

            for (int i = 0; i < _options.Count; i++)
            {
                Option option = _options[i];
                bool used = i < _labels.Count;
                option.Root.gameObject.SetActive(used);
                if (!used)
                {
                    continue;
                }

                bool current = i == _selected;
                option.Label.text = _labels[i];
                option.Label.color = current ? _accent : LibraryTheme.Colors.TextPrimary;
                LibraryUi.ApplyCjkTextStyle(option.Label, current ? FontStyles.Bold : FontStyles.Normal);
                option.Background.color = current ? LibraryTheme.Colors.Control : new Color32(255, 255, 255, 0);
                option.Mark.color = _accent;
                option.Mark.enabled = current;
            }

            float height = OptionsTop + POPUP_PADDING + _labels.Count * OPTION_HEIGHT + Mathf.Max(0, _labels.Count - 1) * OPTION_SPACING;
            _panel.sizeDelta = new Vector2(POPUP_WIDTH, height);
        }

        private Option CreateOption(int index)
        {
            Image background = LibraryWidgets.Panel("Option" + index, _panel, 12f, new Color32(255, 255, 255, 0));
            background.raycastTarget = true;
            LibraryWidgets.TopStrip(
                background.rectTransform, POPUP_PADDING, POPUP_PADDING,
                OptionsTop + index * (OPTION_HEIGHT + OPTION_SPACING), OPTION_HEIGHT);

            Button button = background.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => Pick(index));

            TextMeshProUGUI label = LibraryWidgets.Label(
                "Label", background.transform, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextPrimary);
            label.richText = false;
            LibraryWidgets.Inset(label.rectTransform, 16f, 0f, 40f, 0f);

            Image mark = LibraryWidgets.Icon(background.transform, LibraryIcon.Check, _accent, MARK_SIZE);
            LibraryWidgets.Place(
                mark.rectTransform, new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(-22f, 0f), new Vector2(MARK_SIZE, MARK_SIZE));

            return new Option { Root = background.rectTransform, Background = background, Label = label, Mark = mark };
        }

        private void Pick(int index)
        {
            Action<int> onPick = _onPick;
            Close();
            UiSound.Play(UiCue.Select);
            onPick?.Invoke(index);
        }

        private void KillTween()
        {
            _openMotion.TryCancel();
            _openMotion = default;
            _switchMotion.TryCancel();
            _switchMotion = default;
        }

        private sealed class Option
        {
            internal RectTransform Root;
            internal Image Background;
            internal TextMeshProUGUI Label;
            internal Image Mark;
        }
    }
}
