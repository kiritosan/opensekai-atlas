using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The pill-shaped note that rises from the bottom of a page for a moment and fades away
    /// (download progress, "再按一次返回键退出", errors). Showing a new message replaces the old one.
    /// </summary>
    internal sealed class UiToast
    {
        private const float HEIGHT = 64f;
        private const float TEXT_LEFT = 70f;
        private const float TEXT_RIGHT = 30f;
        private const float PADDING = 18f;
        internal const float WRAP_WIDTH = 1000f;
        private const float TOP_MARGIN = 40f;
        private const float HOLD_BASE = 1f;
        private const float HOLD_PER_LINE = 2f;
        private const float HOLD_MAX = 10f;

        private readonly RectTransform _toast;
        private readonly CanvasGroup _group;
        private readonly TextMeshProUGUI _text;
        private readonly Image _icon;
        private readonly float _bottom;
        private MotionHandle _motion;

        /// <param name="root">Full-screen rect the toast sits in.</param>
        /// <param name="bottom">Distance from the bottom edge to the toast at rest.</param>
        internal UiToast(RectTransform root, float bottom, Color32 iconColor)
        {
            _bottom = bottom;
            _toast = LibraryUi.CreateRect("Toast", root);
            LibraryWidgets.Place(_toast, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, bottom), new Vector2(480f, HEIGHT));
            _group = _toast.gameObject.AddComponent<CanvasGroup>();
            _group.blocksRaycasts = false;
            LibraryWidgets.Shadow(_toast, HEIGHT * 0.5f, 30f, 10f, 140);
            Image surface = LibraryWidgets.Panel("Surface", _toast, LibraryTheme.Radius.Pill(HEIGHT), LibraryTheme.Colors.SurfaceRaised);
            LibraryUi.Stretch(surface.rectTransform);
            LibraryWidgets.Outline(surface, HEIGHT * 0.5f);
            _icon = LibraryWidgets.Icon(_toast, LibraryIcon.Info, iconColor, 26f);
            LibraryWidgets.Place(_icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(30f, 0f), new Vector2(26f, 26f));
            _text = LibraryWidgets.Label(
                "Text", _toast, string.Empty, 22f, LibraryTheme.Colors.TextPrimary, FontStyles.Normal, TextAlignmentOptions.Left);
            // Messages quote server and package names; no toast uses markup of its own (P3-23).
            _text.richText = false;
            LibraryWidgets.Inset(_text.rectTransform, TEXT_LEFT, 0f, TEXT_RIGHT, 0f);
            _toast.gameObject.SetActive(false);
        }

        /// <summary>
        /// A short message is one pill as wide as its text. A longer one, or one with lines of its own, wraps in a
        /// taller card at most <see cref="WRAP_WIDTH"/> wide, so a long error is read in full instead of cut off,
        /// and it stays up a little longer for each extra line.
        /// </summary>
        internal void Show(string message, float hold = HomeTheme.Motion.TOAST)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            _text.text = message;
            RectTransform parent = (RectTransform)_toast.parent;
            float maxWidth = parent.rect.width > 0f ? parent.rect.width - 96f : 1600f;
            float wrapWidth = Mathf.Min(WRAP_WIDTH, maxWidth);
            float oneLine = Mathf.Ceil(_text.GetPreferredValues(message).x) + 112f;
            float width = Mathf.Min(wrapWidth, oneLine);
            float height = HEIGHT;
            bool wrap = oneLine > wrapWidth || message.IndexOf('\n') >= 0;
            _text.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            if (wrap)
            {
                float line = LineHeight(width - TEXT_LEFT - TEXT_RIGHT, out float glyph);
                float text = Mathf.Ceil(_text.GetPreferredValues(message, width - TEXT_LEFT - TEXT_RIGHT, 0f).y + Mathf.Max(0f, line - glyph));
                height = Mathf.Max(HEIGHT, text + PADDING * 2f);
                // A message too long for the space above the toast ends in "…" rather than running off the top.
                float room = parent.rect.height > 0f ? parent.rect.height - _bottom - TOP_MARGIN : float.MaxValue;
                height = Mathf.Min(height, Mathf.Max(HEIGHT, room));
                int lines = line > 0f ? Mathf.RoundToInt(text / line) : 1;
                if (lines > 1)
                {
                    hold = Mathf.Max(hold, Mathf.Min(HOLD_MAX, HOLD_BASE + lines * HOLD_PER_LINE));
                }
            }

            _toast.sizeDelta = new Vector2(width, height);
            _motion.TryCancel();
            _motion = LMotion.Create(0f, hold + 0.6f, hold + 0.6f)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() => _toast.gameObject.SetActive(false))
                .Bind(time =>
                {
                    float shown = HomeMotion.Span(time, 0f, 0.28f, Ease.OutCubic) * (1f - HomeMotion.Span(time, hold + 0.3f, 0.3f, Ease.InQuad));
                    _group.alpha = shown;
                    _toast.anchoredPosition = new Vector2(0f, _bottom + 4f + 14f * shown);
                });
            _toast.gameObject.SetActive(true);
            _toast.SetAsLastSibling();
        }

        // A preferred height stops at the last line's glyphs; the caller adds back the rest of that line's box.
        private float LineHeight(float width, out float glyph)
        {
            glyph = _text.GetPreferredValues("X", width, 0f).y;
            return _text.GetPreferredValues("X\nX", width, 0f).y - glyph;
        }

        internal void Hide()
        {
            _motion.TryCancel();
            _motion = default;
            _toast.gameObject.SetActive(false);
        }

        internal void Dispose() => _motion.TryCancel();
    }
}
