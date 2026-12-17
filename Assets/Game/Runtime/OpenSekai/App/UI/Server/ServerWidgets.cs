using System;
using LitMotion;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Pieces the server pages share, all in the library's look: the top bar with its back
    /// button, round icon buttons, chips, scroll areas and the status line that says a page is
    /// loading, empty or failed.
    /// </summary>
    internal static class ServerWidgets
    {
        internal const float CHIP_HEIGHT = 40f;

        /// <summary>
        /// The page's top bar: back button, title and a muted subtitle on the left. Returns the
        /// bar and the offset at which the caller can place its other right-aligned controls.
        /// </summary>
        internal static RectTransform TopBar(
            RectTransform root, string title, Action back, UnityAction openSettings,
            out TextMeshProUGUI titleText, out TextMeshProUGUI subtitleText, out float rightInset)
        {
            float margin = LibraryTheme.Spacing.PAGE_MARGIN;
            float height = LibraryTheme.Layout.CONTROL_HEIGHT;
            RectTransform bar = LibraryUi.CreateRect("TopBar", root);
            LibraryWidgets.TopStrip(bar, margin, margin, 0f, LibraryTheme.Layout.TOP_BAR_HEIGHT);
            Vector2 leftCenter = new Vector2(0f, 0.5f);

            Button backButton = IconButton(bar, "Back", LibraryIcon.Back, () => back?.Invoke(), UiCue.Back);
            LibraryWidgets.Place((RectTransform)backButton.transform, leftCenter, leftCenter, Vector2.zero, new Vector2(height, height));

            titleText = LibraryWidgets.Label("Title", bar, title, LibraryTheme.FontSize.PAGE_TITLE, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            titleText.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            titleText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            titleText.rectTransform.pivot = new Vector2(0f, 0.5f);
            titleText.rectTransform.offsetMin = new Vector2(height + 20f, -6f);
            titleText.rectTransform.offsetMax = new Vector2(0f, 46f);
            subtitleText = LibraryWidgets.Label("Subtitle", bar, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            subtitleText.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            subtitleText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            subtitleText.rectTransform.pivot = new Vector2(0f, 0.5f);
            subtitleText.rectTransform.offsetMin = new Vector2(height + 22f, -36f);
            subtitleText.rectTransform.offsetMax = new Vector2(0f, -8f);
            rightInset = LibraryView.AddSettingsButton(bar, openSettings);
            return bar;
        }

        /// <summary>
        /// A <see cref="LibraryWidgets.Label"/> for text a server sent (titles, names, tags, comments, records): shown as
        /// written, its angle brackets not read as TMP rich text (P3-23). Local labels keep rich text; many rely on it.
        /// </summary>
        internal static TextMeshProUGUI ServerLabel(
            string name, Transform parent, string text, float fontSize, Color32 color,
            FontStyles style = FontStyles.Normal, TextAlignmentOptions alignment = TextAlignmentOptions.Left)
        {
            TextMeshProUGUI label = LibraryWidgets.Label(name, parent, string.Empty, fontSize, color, style, alignment);
            label.richText = false;
            label.text = text;
            return label;
        }

        /// <summary>Round button with one icon, the top bar's size.</summary>
        internal static Button IconButton(
            Transform parent, string name, LibraryIcon icon, UnityAction onClick, UiCue sound = UiCue.Press, float size = LibraryTheme.Layout.CONTROL_HEIGHT)
        {
            Button button = LibraryWidgets.PillButton(
                name, parent, string.Empty, onClick, size, size, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextSecondary, sound: sound);
            LibraryWidgets.Outline((Image)button.targetGraphic, size * 0.5f);
            LibraryWidgets.Icon(button.transform, icon, LibraryTheme.Colors.TextSecondary, size * 0.39f);
            return button;
        }

        /// <summary>Pill button with an icon in front of its label.</summary>
        internal static Button LabelledButton(
            Transform parent, string name, string label, LibraryIcon icon, UnityAction onClick, float width, float height,
            Color32 background, Color32 foreground, UiCue sound = UiCue.Press, float fontSize = LibraryTheme.FontSize.BODY)
        {
            Button button = LibraryWidgets.PillButton(name, parent, label, onClick, width, height, background, foreground,
                fontSize, FontStyles.Bold, sound);
            TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>();
            float iconSize = height * 0.36f;
            float textWidth = LabelWidth(text, label, width - iconSize - 10f, height);
            float total = iconSize + 10f + textWidth;
            Image glyph = LibraryWidgets.Icon(button.transform, icon, foreground, iconSize);
            glyph.name = "Glyph";
            glyph.rectTransform.anchoredPosition = new Vector2(-total * 0.5f + iconSize * 0.5f, 0f);
            text.alignment = TextAlignmentOptions.Center;
            LibraryWidgets.Inset(text.rectTransform, iconSize + 10f, 0f, 0f, 0f);
            text.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            text.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            text.rectTransform.sizeDelta = new Vector2(textWidth + 4f, 0f);
            text.rectTransform.anchoredPosition = new Vector2(total * 0.5f - textWidth * 0.5f, 0f);
            return button;
        }

        internal const float COPY_LINK_WIDTH = 200f;

        /// <summary>
        /// A detail page's 复制链接 button, placed in its top bar with its right edge <paramref name="rightInset"/>
        /// in from the bar's: copies the link <paramref name="link"/> gives at the time of the tap.
        /// </summary>
        internal static Button CopyLinkButton(RectTransform bar, ServerScreen screen, Func<string> link, float rightInset)
        {
            float height = LibraryTheme.Layout.CONTROL_HEIGHT;
            Button button = LabelledButton(bar, "CopyLink", L.T("复制链接"), LibraryIcon.Export, () =>
                {
                    string url = link();
                    if (string.IsNullOrEmpty(url)) return;
                    ClipboardImport.Copy(url);
                    screen.ShowToast(L.T("已复制链接"));
                }, COPY_LINK_WIDTH, height, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.Success);
            LibraryWidgets.Outline((Image)button.targetGraphic, height * 0.5f);
            Vector2 right = new Vector2(1f, 0.5f);
            LibraryWidgets.Place((RectTransform)button.transform, right, right, new Vector2(-rightInset, 0f), new Vector2(COPY_LINK_WIDTH, height));
            return button;
        }

        /// <summary>
        /// The label's natural width, capped to what the pill leaves it: a longer one (a translation) shrinks into
        /// that room (<see cref="LibraryUi.FitWidth"/>) instead of running past the pill's ends.
        /// </summary>
        private static float LabelWidth(TextMeshProUGUI text, string label, float room, float height) =>
            Mathf.Min(Mathf.Ceil(text.GetPreferredValues(label).x), room - height * 0.6f);

        /// <summary>
        /// Resizes a <see cref="LabelledButton"/> to its icon and label at full size, between
        /// <paramref name="min"/> and <paramref name="max"/>, and returns the width.
        /// </summary>
        internal static float FitLabelledButton(Button button, LibraryIcon icon, float min, float max)
        {
            var rect = (RectTransform)button.transform;
            TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>();
            float height = rect.sizeDelta.y;
            float needed = Mathf.Ceil(text.GetPreferredValues(text.text).x) + height * 0.36f + 10f + height * 0.6f + 4f;
            float width = Mathf.Clamp(needed, min, max);
            rect.sizeDelta = new Vector2(width, height);
            SetLabelledButton(button, text.text, icon, ((Image)button.targetGraphic).color, text.color);
            return width;
        }

        /// <summary>Recolors and relabels a <see cref="LabelledButton"/>.</summary>
        internal static void SetLabelledButton(Button button, string label, LibraryIcon? icon, Color32 background, Color32 foreground)
        {
            ((Image)button.targetGraphic).color = background;
            TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>();
            text.text = label;
            text.color = foreground;
            Transform glyphTransform = button.transform.Find("Glyph");
            Image glyph = glyphTransform != null ? glyphTransform.GetComponent<Image>() : null;
            float height = ((RectTransform)button.transform).rect.height;
            if (height <= 0f)
            {
                height = ((RectTransform)button.transform).sizeDelta.y;
            }

            float iconSize = height * 0.36f;
            bool hasIcon = glyph != null && icon.HasValue;
            float width = ((RectTransform)button.transform).rect.width;
            if (width <= 0f) width = ((RectTransform)button.transform).sizeDelta.x;
            float textWidth = LabelWidth(text, label, hasIcon ? width - iconSize - 10f : width, height);
            if (glyph != null)
            {
                glyph.enabled = hasIcon;
                if (hasIcon)
                {
                    glyph.sprite = LibraryShapes.Icon(icon.Value);
                    glyph.color = foreground;
                }
            }

            float total = hasIcon ? iconSize + 10f + textWidth : textWidth;
            if (glyph != null)
            {
                glyph.rectTransform.anchoredPosition = new Vector2(-total * 0.5f + iconSize * 0.5f, 0f);
            }

            text.rectTransform.sizeDelta = new Vector2(textWidth + 4f, 0f);
            text.rectTransform.anchoredPosition = new Vector2(total * 0.5f - textWidth * 0.5f, 0f);
        }

        /// <summary>
        /// A small rounded chip with an optional icon; sized to its text. Returns its rect so the
        /// caller can place it, and its width in <paramref name="width"/>.
        /// </summary>
        internal static RectTransform Chip(
            Transform parent, string text, LibraryIcon? icon, Color32 background, Color32 foreground, out float width,
            float height = CHIP_HEIGHT, float fontSize = LibraryTheme.FontSize.CAPTION, bool condensed = false, bool richText = true)
        {
            Image chip = LibraryWidgets.Panel("Chip", parent, LibraryTheme.Radius.Pill(height), background);
            TextMeshProUGUI label = LibraryWidgets.Label("Label", chip.transform, string.Empty, fontSize, foreground, FontStyles.Bold);
            // Off for text a server sent (P3-23), before the text is set and measured.
            label.richText = richText;
            label.text = text;
            if (condensed)
            {
                LibraryUi.UseSpacedCondensedFont(label, 4f);
            }

            label.overflowMode = TextOverflowModes.Overflow;
            float textWidth = Mathf.Ceil(label.GetPreferredValues(text).x);
            float padding = height * 0.42f;
            float left = padding;
            if (icon.HasValue)
            {
                float iconSize = height * 0.5f;
                Image glyph = LibraryWidgets.Icon(chip.transform, icon.Value, foreground, iconSize);
                LibraryWidgets.Place(glyph.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(padding - 2f, 0f), new Vector2(iconSize, iconSize));
                left = padding + iconSize + 6f;
            }

            width = left + textWidth + padding;
            LibraryWidgets.Inset(label.rectTransform, left, 0f, padding - 2f, 0f);
            chip.rectTransform.sizeDelta = new Vector2(width, height);
            return chip.rectTransform;
        }

        /// <summary>The library icon for a Sonolus icon name, or null when there is none close enough.</summary>
        internal static LibraryIcon? IconFor(string sonolusIcon)
        {
            switch (sonolusIcon)
            {
                case "heart":
                case "heartHollow":
                case "like":
                    return LibraryIcon.Heart;
                case "comment":
                case "comments":
                case "message":
                    return LibraryIcon.Comment;
                case "clock":
                case "time":
                case "calendar":
                    return LibraryIcon.Clock;
                case "trophy":
                case "award":
                case "star":
                case "starHollow":
                case "crown":
                case "medal":
                    return LibraryIcon.Trophy;
                case "warning":
                case "alert":
                case "exclamation":
                case "info":
                    return LibraryIcon.Info;
                case "tag":
                case "tags":
                    return LibraryIcon.Tag;
                case "globe":
                case "public":
                    return LibraryIcon.Globe;
                case "user":
                case "users":
                case "person":
                    return LibraryIcon.User;
                case "level":
                case "music":
                    return LibraryIcon.Wave;
                case "search":
                    return LibraryIcon.Search;
                case "download":
                    return LibraryIcon.Download;
                case "play":
                    return LibraryIcon.Play;
                default:
                    return null;
            }
        }

        /// <summary>
        /// A vertical scroll area over <paramref name="parent"/> whose content stacks its children
        /// top to bottom and grows to fit them.
        /// </summary>
        internal static RectTransform VerticalList(RectTransform parent, out ScrollRect scroll, float spacing, RectOffset padding = null, bool stack = true)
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
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            // A new rect is 100 units wide by default; stretched across the viewport that would make
            // the content 100 wider than it and, centered, push everything 50 to the left.
            content.sizeDelta = Vector2.zero;
            if (stack)
            {
                AddStack(content, spacing, padding);
            }

            scroll = go.GetComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Elastic;
            scroll.elasticity = 0.12f;
            scroll.decelerationRate = 0.135f;
            scroll.scrollSensitivity = 40f;
            return content;
        }

        private static void AddStack(RectTransform content, float spacing, RectOffset padding)
        {
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            layout.padding = padding ?? new RectOffset(0, 0, 0, 0);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        /// <summary>A fixed-height child of a <see cref="VerticalList"/>.</summary>
        internal static RectTransform ListItem(Transform content, string name, float height)
        {
            RectTransform item = LibraryUi.CreateRect(name, content);
            LayoutElement element = item.gameObject.AddComponent<LayoutElement>();
            element.minHeight = height;
            element.preferredHeight = height;
            return item;
        }

        /// <summary>Wrapping text that sizes its list item to fit.</summary>
        internal static TextMeshProUGUI Paragraph(Transform content, string name, string text, float fontSize, Color32 color)
        {
            TextMeshProUGUI paragraph = LibraryUi.CreateText(name, content, text, fontSize, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            paragraph.color = color;
            paragraph.textWrappingMode = TextWrappingModes.Normal;
            paragraph.overflowMode = TextOverflowModes.Overflow;
            paragraph.richText = false;
            paragraph.lineSpacing = 12f;
            return paragraph;
        }

        /// <summary>"3 分钟前" for a recent time, the date for anything older than a week.</summary>
        internal static string DescribeTime(DateTimeOffset? time) => time.HasValue ? HomeScreen.DescribeWhen(time.Value) : string.Empty;
    }

    /// <summary>
    /// A line in the middle of an area that says what is going on there: loading (breathing),
    /// empty, or failed with a retry button.
    /// </summary>
    internal sealed class ServerStatusView : IDisposable
    {
        private readonly RectTransform _root;
        private readonly TextMeshProUGUI _text;
        private readonly Button _retry;
        private readonly TextMeshProUGUI _retryLabel;
        private readonly CanvasGroup _group;
        private MotionHandle _breathe;
        private Action _onRetry;
        private bool _loading;
        private bool _presented = true;

        internal void SetPresented(bool presented)
        {
            _presented = presented;
            UpdateAnimation();
        }

        internal ServerStatusView(RectTransform parent)
        {
            _root = LibraryUi.CreateRect("Status", parent);
            LibraryUi.Stretch(_root);
            _group = _root.gameObject.AddComponent<CanvasGroup>();
            _text = LibraryWidgets.Label("Text", _root, string.Empty, LibraryTheme.FontSize.ROW_TITLE, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Center);
            _text.textWrappingMode = TextWrappingModes.Normal;
            // Messages can carry a server's name or words (P3-23); none of the local ones use tags.
            _text.richText = false;
            LibraryWidgets.Place(_text.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 30f), new Vector2(1100f, 120f));
            _retry = LibraryWidgets.PillButton("Retry", _root, L.T("重试"), () => _onRetry?.Invoke(), 180f, 64f,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Retry);
            _retryLabel = _retry.GetComponentInChildren<TextMeshProUGUI>(true);
            LibraryWidgets.Outline((Image)_retry.targetGraphic, 32f);
            LibraryWidgets.Place((RectTransform)_retry.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1f), new Vector2(0f, -40f), new Vector2(180f, 64f));
            _root.gameObject.SetActive(false);
        }

        internal bool IsVisible => _root.gameObject.activeSelf;

        internal void ShowLoading(string message = null)
        {
            message ??= L.T("正在加载…");
            Show(message, null);
            _loading = true;
            UpdateAnimation();
        }

        private void UpdateAnimation()
        {
            _breathe.TryCancel();
            _breathe = default;
            _group.alpha = 1f;
            if (!_loading || !_presented)
            {
                return;
            }

            _breathe = LMotion.Create(0f, Mathf.PI * 2f, 1.6f)
                .WithLoops(-1)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(phase => _group.alpha = 0.55f + 0.45f * (0.5f + 0.5f * Mathf.Cos(phase)));
        }

        internal void ShowMessage(string message) => Show(message, null);

        /// <param name="action">The button's label when it does something other than retry.</param>
        internal void ShowError(string message, Action retry, string action = null)
        {
            Show(message, retry);
            if (_retryLabel != null) _retryLabel.text = action ?? L.T("重试");
        }

        internal void Hide()
        {
            _loading = false;
            UpdateAnimation();
            _root.gameObject.SetActive(false);
        }

        public void Dispose() => _breathe.TryCancel();

        private void Show(string message, Action retry)
        {
            _loading = false;
            UpdateAnimation();
            _onRetry = retry;
            _text.text = message ?? string.Empty;
            _retry.gameObject.SetActive(retry != null);
            _root.gameObject.SetActive(true);
            _root.SetAsLastSibling();
        }
    }
}
