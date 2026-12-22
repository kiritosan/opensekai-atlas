using UnityEngine;

namespace OpenSekai.App.UI
{
    // Decorations use the same normalized track bounds as touch input. No per-note GameObjects.
    internal sealed class DjGear
    {
        private readonly DjOverlay _left;
        private readonly DjOverlay _right;
        private readonly DjOverlay _panel;
        private readonly DjOverlay _base;
        private readonly DjOverlay _up;
        private readonly DjOverlay _down;
        private readonly DjOverlay _line;

        internal static DjGear Create(RectTransform root, DjTheme theme) =>
            theme["dj.lane.panel"] != null && theme["dj.lane.line"] != null ? new DjGear(root, theme) : null;

        private DjGear(RectTransform root, DjTheme theme)
        {
            DjOverlay Part(string name) => DjOverlay.Create(root, name, theme["dj.lane." + name]);
            _left = Part("left");
            _right = Part("right");
            _base = Part("base");
            _panel = Part("panel");
            _panel.Sequence(theme, "dj.lane.shine.", 6, 5);
            _up = Part("up");
            _down = Part("down");
            _line = Part("line");
        }

        internal void Draw(Rect r, DjLayout layout, int keys, double[] flash)
        {
            float x = r.width * layout.Left;
            float width = r.width * layout.Track;
            float y = r.height * layout.Line;
            float step = width / keys;
            float edge = Mathf.Min(width * .054f, r.height * .075f);
            Place(_left, new Rect(x - edge * .15f, 0, edge * 1.1f, r.height));
            Place(_right, new Rect(x + width - edge * .95f, 0, edge, r.height));
            Place(_base, new Rect(x, 0, width, y));
            float center = Mathf.Min(width, y * 2.4f);
            _panel.Animate(Time.unscaledTimeAsDouble);
            Place(_panel, new Rect(x + (width - center) * .5f, 0, center, y * .94f));
            Place(_line, new Rect(x, y - 6, width, 12));
            _up?.Clear();
            _down?.Clear();
            float size = Mathf.Min(step * .6f, y * .29f);
            double now = Time.unscaledTimeAsDouble;
            for (int i = 0; i < keys; i++)
            {
                var layer = flash[i] > now && _down != null ? _down : _up;
                layer?.Add(new Rect(x + (i + .5f) * step - size / 2, y * .76f - size / 2, size, size), Color.white);
            }
        }

        private static void Place(DjOverlay layer, Rect rect)
        {
            if (layer == null) return;
            layer.Clear();
            layer.Add(rect, Color.white);
        }
    }
}
