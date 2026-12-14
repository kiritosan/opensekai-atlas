using LitMotion;
using LitMotion.Extensions;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>Small building blocks shared by the library page's parts.</summary>
    internal static class LibraryWidgets
    {
        /// <summary>9-sliced image tinted with <paramref name="color"/>.</summary>
        internal static Image Shape(string name, Transform parent, Sprite sprite, Color32 color)
        {
            Image image = LibraryUi.CreateImage(name, parent, color);
            image.sprite = sprite;
            image.type = Image.Type.Sliced;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>Filled rounded rectangle.</summary>
        internal static Image Panel(string name, Transform parent, float radius, Color32 color)
        {
            return Shape(name, parent, LibraryShapes.RoundedRect(radius), color);
        }

        internal static RectTransform CoinIcon(Transform parent, float size)
        {
            var face = Panel("Coin", parent, size * 0.5f, HomeTheme.Colors.Gold);
            Vector2 center = new Vector2(0.5f, 0.5f);
            Place(face.rectTransform, center, center, Vector2.zero, Vector2.one * size);
            var rim = Shape("Rim", face.transform, LibraryShapes.Ring(size * 0.41f, size * 0.025f),
                new Color32(160, 103, 39, 255));
            Place(rim.rectTransform, center, center, Vector2.zero, Vector2.one * (size * 0.82f));
            Icon(face.transform, LibraryIcon.Star, new Color32(135, 83, 30, 255), size * 0.45f);
            return face.rectTransform;
        }

        /// <summary>The question mark that stands in for the jacket of the 随机 entry.</summary>
        internal static TextMeshProUGUI QuestionMark(Transform parent, float size)
        {
            TextMeshProUGUI mark = Label(
                "Mystery", parent, "?", size, LibraryTheme.Colors.TextPrimary, FontStyles.Bold, TextAlignmentOptions.Center);
            LibraryUi.UseCondensedFont(mark);
            LibraryUi.Stretch(mark.rectTransform);
            return mark;
        }

        internal static Image Icon(Transform parent, LibraryIcon icon, Color32 color, float size)
        {
            Image image = LibraryUi.CreateImage(icon + "Icon", parent, color);
            image.sprite = LibraryShapes.Icon(icon);
            image.raycastTarget = false;
            Vector2 center = new Vector2(0.5f, 0.5f);
            Place(image.rectTransform, center, center, Vector2.zero, new Vector2(size, size));
            return image;
        }

        /// <summary>
        /// A hairline around <paramref name="panel"/>. Under a skin of its own the line follows the corner the
        /// panel was really given, which for a pill or a named radius is not the number the caller knows.
        /// </summary>
        /// <param name="parent">Where the line goes; the panel itself unless the panel masks its children.</param>
        internal static Image Outline(Image panel, float radius, Transform parent = null)
        {
            UiSkin skin = UiSkin.Current;
            if (skin != UiSkin.Default && LibraryShapes.TryGetFrameRadius(panel.sprite, out float framed))
            {
                radius = framed;
            }

            Image outline = Shape("Outline", parent ?? panel.transform, LibraryShapes.Ring(radius, skin.OutlineWidth), LibraryTheme.Colors.Hairline);
            LibraryUi.Stretch(outline.rectTransform);
            return outline;
        }

        internal static Image Shadow(RectTransform parent, float radius, float blur, float drop, byte opacity)
        {
            Image shadow = Shape("Shadow", parent, LibraryShapes.Shadow(radius, blur), LibraryTheme.Colors.Shade(opacity));
            Inset(shadow.rectTransform, -blur, -blur - drop, -blur, -blur + drop);
            shadow.transform.SetAsFirstSibling();
            return shadow;
        }

        /// <summary>Single-line label that ends in an ellipsis when it does not fit.</summary>
        /// <summary>How far a judgement grade's name and count sit to the right of its <see cref="JudgeBar"/>.</summary>
        internal const float JUDGE_BAR_INSET = 14f;

        /// <summary>
        /// The bar of a judgement grade's color that stands to the left of its name and count,
        /// <paramref name="x"/> from the parent's left edge and inset from its top and bottom.
        /// </summary>
        internal static Image JudgeBar(Transform parent, int grade, float x, float bottom, float top)
        {
            Image bar = Panel("JudgeBar" + grade, parent, 2f, LibraryTheme.Colors.Judgements[grade]);
            bar.raycastTarget = false;
            RectTransform rect = bar.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.offsetMin = new Vector2(x, bottom);
            rect.offsetMax = new Vector2(x + 4f, -top);
            return bar;
        }

        internal static TextMeshProUGUI Label(
            string name, Transform parent, string text, float fontSize, Color32 color,
            FontStyles style = FontStyles.Normal, TextAlignmentOptions alignment = TextAlignmentOptions.Left)
        {
            TextMeshProUGUI label = LibraryUi.CreateText(name, parent, text, fontSize, style, alignment);
            label.color = color;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }

        /// <summary>Pill-shaped button with a centered label and press feedback.</summary>
        /// <param name="sound">Played on click after <paramref name="onClick"/>; None when the handler picks its own.</param>
        internal static Button PillButton(
            string name, Transform parent, string label, UnityAction onClick, float width, float height,
            Color32 background, Color32 foreground, float fontSize = LibraryTheme.FontSize.BODY,
            FontStyles style = FontStyles.Normal, UiCue sound = UiCue.Press)
        {
            Image image = Panel(name, parent, LibraryTheme.Radius.Pill(height), background);
            image.raycastTarget = true;
            image.rectTransform.sizeDelta = new Vector2(width, height);

            Button button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            if (onClick != null)
            {
                button.onClick.AddListener(onClick);
            }
            UiSound.Bind(button, sound);

            TextMeshProUGUI text = Label("Label", image.transform, label, fontSize, foreground, style, TextAlignmentOptions.Center);
            LibraryUi.Stretch(text.rectTransform);
            // Kept off the rounded ends, so a long label shrinks before it touches them.
            float padding = PillPadding(width, height);
            text.rectTransform.offsetMin = new Vector2(padding, 0f);
            text.rectTransform.offsetMax = new Vector2(-padding, 0f);
            LibraryUi.FitWidth(text);
            LibraryPressFeedback.Attach(image.gameObject);
            return button;
        }

        /// <summary>
        /// Resizes a <see cref="PillButton"/> to its label at full size, between <paramref name="min"/> and
        /// <paramref name="max"/>, and returns the width; a label longer than that still shrinks. For a button
        /// whose label is longer in some languages than others (エクスポート against 导出).
        /// </summary>
        internal static float FitPill(Button button, float min, float max)
        {
            var rect = (RectTransform)button.transform;
            TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>();
            float height = rect.sizeDelta.y;
            float padding = PillPadding(max, height);
            float width = Mathf.Clamp(Mathf.Ceil(text.GetPreferredValues(text.text).x) + padding * 2f + 4f, min, max);
            padding = PillPadding(width, height);
            rect.sizeDelta = new Vector2(width, height);
            text.rectTransform.offsetMin = new Vector2(padding, 0f);
            text.rectTransform.offsetMax = new Vector2(-padding, 0f);
            return width;
        }

        // The ends' curve, but less on a near-round button, whose short label needs the room.
        private static float PillPadding(float width, float height) => Mathf.Round(Mathf.Min(height * 0.3f, width * 0.12f));

        /// <summary>
        /// Rounded single-line text field with a hairline, an optional icon on the left and a
        /// muted placeholder; the caller places it.
        /// </summary>
        internal static TMP_InputField TextField(
            string name, Transform parent, float height, string placeholderText, LibraryIcon? icon = null,
            float fontSize = LibraryTheme.FontSize.BODY)
        {
            Image background = Panel(name, parent, LibraryTheme.Radius.Pill(height), LibraryTheme.Colors.Control);
            background.raycastTarget = true;
            Outline(background, height * 0.5f);
            float left = 22f;
            if (icon.HasValue)
            {
                Image glyph = Icon(background.transform, icon.Value, LibraryTheme.Colors.TextMuted, 26f);
                Place(glyph.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(22f, 0f), new Vector2(26f, 26f));
                left = 60f;
            }

            // Configured while inactive: TMP_InputField builds its caret on enable and needs the
            // text component by then.
            background.gameObject.SetActive(false);
            RectTransform area = LibraryUi.CreateRect("TextArea", background.transform);
            Inset(area, left, 6f, 22f, 6f);
            area.gameObject.AddComponent<RectMask2D>();

            TextMeshProUGUI placeholder = Label("Placeholder", area, placeholderText, fontSize, LibraryTheme.Colors.TextMuted);
            LibraryUi.Stretch(placeholder.rectTransform);
            TextMeshProUGUI text = Label("Text", area, string.Empty, fontSize, LibraryTheme.Colors.TextPrimary);
            text.overflowMode = TextOverflowModes.Overflow;
            LibraryUi.Stretch(text.rectTransform);

            TMP_InputField input = background.gameObject.AddComponent<TMP_InputField>();
            input.targetGraphic = background;
            input.transition = Selectable.Transition.None;
            input.textViewport = area;
            input.textComponent = text;
            input.placeholder = placeholder;
            input.fontAsset = text.font;
            input.pointSize = fontSize;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.caretColor = LibraryTheme.Colors.TextPrimary;
            input.customCaretColor = true;
            input.selectionColor = LibraryTheme.Colors.Selection;
            input.onSelect.AddListener(_ => background.color = LibraryTheme.Colors.ControlActive);
            input.onDeselect.AddListener(_ => background.color = LibraryTheme.Colors.Control);
            background.gameObject.SetActive(true);
            return input;
        }

        /// <summary>Anchors a rect to one point of its parent.</summary>
        internal static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        /// <summary>Stretches a rect over its parent, inset by the given distances from each edge.</summary>
        internal static void Inset(RectTransform rect, float left, float bottom, float right, float top)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>Stretches a rect across its parent's width at a fixed height, measured from the top.</summary>
        internal static void TopStrip(RectTransform rect, float left, float right, float top, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(left, -top - height);
            rect.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>Stretches a rect across its parent's width at a fixed height, measured from the bottom.</summary>
        internal static void BottomStrip(RectTransform rect, float left, float right, float bottom, float height)
        {
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, bottom + height);
        }
    }

    /// <summary>
    /// Shrinks a control slightly while it is pressed and springs it back on release.
    /// </summary>
    internal sealed class LibraryPressFeedback : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        private Transform _target;
        private Selectable _selectable;
        private MotionHandle _pressMotion;
        private float _pressScale = LibraryTheme.Motion.PRESS_SCALE;

        /// <param name="host">Object that receives the pointer events.</param>
        /// <param name="target">Transform to scale; defaults to the host itself.</param>
        /// <param name="pressScale">Scale while pressed; large cards want a smaller dip than buttons.</param>
        internal static LibraryPressFeedback Attach(GameObject host, Transform target = null, float pressScale = LibraryTheme.Motion.PRESS_SCALE)
        {
            LibraryPressFeedback feedback = host.AddComponent<LibraryPressFeedback>();
            feedback._target = target != null ? target : host.transform;
            feedback._selectable = host.GetComponent<Selectable>();
            feedback._pressScale = pressScale;
            return feedback;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_selectable != null && !_selectable.IsInteractable())
            {
                return;
            }

            Play(_pressScale, LibraryTheme.Motion.FAST, LibraryTheme.Motion.ENTER_EASE);
            LibraryUi.PageHidden -= OnPageHidden;
            LibraryUi.PageHidden += OnPageHidden;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            LibraryUi.PageHidden -= OnPageHidden;
            Play(1f, LibraryTheme.Motion.STANDARD, LibraryTheme.Motion.SELECT_EASE);
        }

        private void OnDisable() => Release();

        // A page hidden with its canvas switched off: let go of a press as if the control were disabled.
        private void OnCanvasHierarchyChanged()
        {
            if (_pressMotion.IsActive() || (_target != null && _target.localScale != Vector3.one))
            {
                if (!LibraryUi.IsOnShownCanvas(this)) Release();
            }
        }

        // A page hidden with only its camera switched off, while this was held.
        private void OnPageHidden(Canvas root)
        {
            if (root == LibraryUi.RootCanvasOf(this)) Release();
        }

        private void Release()
        {
            LibraryUi.PageHidden -= OnPageHidden;
            _pressMotion.TryCancel();
            _pressMotion = default;
            if (_target != null)
            {
                _target.localScale = Vector3.one;
            }
        }

        private void Play(float scale, float duration, Ease ease)
        {
            _pressMotion.TryCancel();
            _pressMotion = LMotion.Create(_target.localScale, Vector3.one * scale, duration)
                .WithEase(ease)
                .BindToLocalScale(_target);
        }
    }
}
