using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed class DjKeyArt
    {
        private readonly DjOverlay _cap;
        private readonly DjOverlay _rim;
        private readonly DjOverlay _fill;
        private readonly DjOverlay _beam;
        private readonly DjOverlay _accent;
        private readonly DjOverlay _body;
        private readonly DjOverlay _tail;
        private readonly DjOverlay _altBody;
        private readonly DjOverlay _altTail;

        internal DjKeyArt(RectTransform root, DjTheme theme, bool mix)
        {
            DjOverlay Part(string slot) => DjOverlay.Create(root, slot, theme[slot]);
            if (mix && theme["dj-rig/buttons/0.png"] != null && theme["dj-rig/buttons/1.png"] != null &&
                theme["dj-rig/buttons/2.png"] != null)
            {
                _cap = Part("dj-rig/buttons/0.png");
                _fill = Part("dj-rig/buttons/2.png");
                _rim = Part("dj-rig/buttons/1.png");
                _cap.HorizontalInset = _fill.HorizontalInset = _rim.HorizontalInset = .15f;
            }
            _beam = Part("dj.lane.beam");
            _accent = Part("dj.lane.accent");
            _body = Part("dj.tap.body");
            _tail = Part("dj.tap.tail");
            _altBody = Part("dj.tap.altBody");
            _altTail = Part("dj.tap.altTail");
        }

        internal static float Press(float previous, float age, bool held, float delta)
        {
            float strike = 1 - Mathf.SmoothStep(0, 1, (age - .035f) / .145f);
            float target = held ? Mathf.Max(.63f, strike) : strike;
            return Mathf.Max(target, previous - Mathf.Max(0, delta) * 7.5f);
        }

        private static void Gradient(VertexHelper mesh, Rect r, float x, float y, float w, float h,
            Color32 bottom, Color32 top)
        {
            int k = mesh.currentVertCount;
            var p = r.min + new Vector2(x, y);
            mesh.AddVert(p, bottom, Vector2.zero);
            mesh.AddVert(p + new Vector2(0, h), top, Vector2.zero);
            mesh.AddVert(p + new Vector2(w, h), top, Vector2.zero);
            mesh.AddVert(p + new Vector2(w, 0), bottom, Vector2.zero);
            mesh.AddTriangle(k, k + 1, k + 2);
            mesh.AddTriangle(k, k + 2, k + 3);
        }

        internal static void DrawLane(VertexHelper mesh, Rect r, float x, float width, float line, float press)
        {
            float h = r.height;
            float edge = h * .002f;
            DjBoard.Box(mesh, r, x, 0, width, line, new Color32(16, 15, 19, 245));
            Gradient(mesh, r, x, line, width, h - line, new Color32(36, 39, 58, 248), new Color32(16, 16, 18, 254));
            DjBoard.Box(mesh, r, x, line, edge, h - line, new Color32(180, 185, 231, 12));
            // The cap moves inside its socket. Never move the judgement line with it.
            float y = line - .059f * h;
            float cap = (.032f - press * .008f) * h;
            DjBoard.Box(mesh, r, x, y - edge, width, h * .038f, new Color32(101, 66, 139, 212));
            Gradient(mesh, r, x + edge, y, width - 2 * edge, cap,
                Color.Lerp(new Color32(58, 40, 78, 255), new Color32(144, 87, 219, 255), press),
                Color.Lerp(new Color32(39, 32, 68, 255), new Color32(232, 197, 255, 255), press));
            DjBoard.Box(mesh, r, x + edge, y + cap, width - 2 * edge, edge,
                new Color32(232, 207, 255, (byte)(68 + 175 * press)));
            Gradient(mesh, r, x, line - .026f * h, width, .026f * h, Color.clear, new Color32(95, 181, 255, 195));
            Gradient(mesh, r, x, line, width, .04f * h, new Color32(92, 190, 255, 105), Color.clear);
            DjBoard.Box(mesh, r, x, line - .011f * h, width, .021f * h, new Color32(175, 165, 217, 255));
            DjBoard.Box(mesh, r, x, line - .009f * h, width, .016f * h, Color.white);
            DjBoard.Box(mesh, r, x, line - .011f * h, width, edge, new Color32(103, 222, 255, 255));
        }

        internal void Begin(Rect r, DjLayout layout, int keys, double[] flash, int heldKeys, double now, float[] press)
        {
            _cap?.Clear();
            _fill?.Clear();
            _rim?.Clear();
            _beam?.Clear();
            _accent?.Clear();
            _body?.Clear();
            _tail?.Clear();
            _altBody?.Clear();
            _altTail?.Clear();
            float width = r.width * layout.KeyWidth / keys;
            float y = r.height * layout.Line;
            if (layout.Mix && _accent != null)
            {
                float scratch = Press(0, (float)(now - flash[keys] + .095), false, 0);
                if (scratch > 0)
                    _accent.Add(new Rect(r.width * layout.KeyLeft, y, width * keys, r.height - y),
                        new Color(1, 1, 1, scratch * .45f));
            }
            for (int i = 0; i < keys; i++)
            {
                float strength = Mathf.Clamp01((float)(flash[i] - now) / .095f);
                if (layout.Mix) strength = press[i];
                else if ((heldKeys & (1 << i)) != 0) strength = Mathf.Max(strength, .55f);
                if (_cap != null)
                {
                    float edge = r.height * .002f;
                    var key = new Rect(r.width * layout.KeyLeft + i * width + edge, y - .059f * r.height,
                        width - 2 * edge, (.035f - strength * .008f) * r.height);
                    _cap.Add(key, new Color(1, 1, 1, .43f));
                    _fill.Add(key, new Color(.7f, 1, 1, .08f + .25f * strength));
                    _rim.Add(key, new Color(1, 1, 1, .26f + .55f * strength));
                }
                if (strength <= 0) continue;
                var layer = layout.Mix || i % 2 == 0 ? _beam : _accent ?? _beam;
                float inset = layout.Mix ? .01f * r.height : 0;
                float height = (r.height - y - inset) * (layout.Mix ? .8f + .2f * strength : 1);
                layer?.Add(new Rect(r.width * layout.KeyLeft + i * width, y + inset, width, height),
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
