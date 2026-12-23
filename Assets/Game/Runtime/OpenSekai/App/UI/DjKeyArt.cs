using UnityEngine;

namespace OpenSekai.App.UI
{
    internal sealed class DjKeyArt
    {
        private readonly DjOverlay _beam;
        private readonly DjOverlay _accent;
        private readonly DjOverlay _body;
        private readonly DjOverlay _tail;
        private readonly DjOverlay _altBody;
        private readonly DjOverlay _altTail;

        internal DjKeyArt(RectTransform root, DjTheme theme)
        {
            DjOverlay Part(string slot) => DjOverlay.Create(root, slot, theme[slot]);
            _beam = Part("dj.lane.beam");
            _accent = Part("dj.lane.accent");
            _body = Part("dj.tap.body");
            _tail = Part("dj.tap.tail");
            _altBody = Part("dj.tap.altBody");
            _altTail = Part("dj.tap.altTail");
        }

        internal void Begin(Rect r, DjLayout layout, int keys, double[] flash, int heldKeys)
        {
            _beam?.Clear();
            _accent?.Clear();
            _body?.Clear();
            _tail?.Clear();
            _altBody?.Clear();
            _altTail?.Clear();
            float width = r.width * layout.KeyWidth / keys;
            float y = r.height * layout.Line;
            for (int i = 0; i < keys; i++)
            {
                float strength = Mathf.Clamp01((float)(flash[i] - Time.unscaledTimeAsDouble) / .095f);
                if ((heldKeys & (1 << i)) != 0) strength = Mathf.Max(strength, .55f);
                if (strength <= 0) continue;
                var layer = i % 2 == 0 ? _beam : _accent ?? _beam;
                layer?.Add(new Rect(r.width * layout.KeyLeft + i * width, y, width, r.height - y),
                    new Color(1, 1, 1, strength * .72f));
            }
        }

        internal bool HasBody(int lane) => lane % 2 == 0 ? _body != null : _altBody != null;

        internal void Hold(int lane, float center, float width, float y, float top, float height)
        {
            if (top <= y || !HasBody(lane)) return;
            var body = lane % 2 == 0 ? _body : _altBody;
            var tail = lane % 2 == 0 ? _tail : _altTail;
            body.Add(new Rect(center - width / 2, y, width, Mathf.Min(top, height) - y), Color.white);
            if (top <= height) tail?.Add(new Rect(center - width / 2, top - 15, width, 30), Color.white);
        }
    }
}
