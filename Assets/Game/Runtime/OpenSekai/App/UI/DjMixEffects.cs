using System;
using OpenSekai.Shared.Live.Simulation;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    // One shared foreground mesh. The session creates its judgement HUD above this layer.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class DjMixEffects : MaskableGraphic
    {
        private readonly int[] _held = new int[5];
        private readonly double[] _ends = new double[5];
        private double[] _hits;
        private DjParticleCanvas _particles;
        internal void Release() => _particles?.Release();
        private double _now;
        private DjLayout _layout;
        private int _keys;

        internal static DjMixEffects Create(RectTransform root, DjLayout layout, int keys, double[] hits, DjTheme theme = null)
        {
            var area = LibraryUi.CreateRect("MixEffects", root);
            LibraryUi.Stretch(area);
            var effects = area.gameObject.AddComponent<DjMixEffects>();
            effects.raycastTarget = false;
            effects._layout = layout;
            effects._keys = keys;
            effects._hits = hits;
            if (theme?.Effects != null)
                effects._particles = DjParticleCanvas.Create(root, theme, layout, keys);
            effects.ResetMotion();
            return effects;
        }

        internal void ResetMotion()
        {
            _particles?.ResetMotion();
            Array.Fill(_held, -1);
            Array.Fill(_ends, double.NegativeInfinity);
        }

        internal void Hold(int lane, int index, DjRun run, double now)
        {
            if (_held[lane] == index) return;
            if (_held[lane] >= 0)
            {
                var grade = run.State(_held[lane]);
                if (grade is DjGrade.Perfect or DjGrade.Great or DjGrade.Good)
                    _ends[lane] = now;
            }
            _held[lane] = index;
        }

        internal void Draw(DjRun run, double now, float turn = 0)
        {
            _now = now;
            for (int lane = 0; lane <= _keys; lane++)
                if (_held[lane] >= 0 && run.State(_held[lane]) != DjGrade.Holding)
                    Hold(lane, -1, run, now);
            _particles?.Draw(_hits, _ends, now, turn);
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_hits == null) return;
            var r = rectTransform.rect;
            float step = r.width * _layout.KeyWidth / _keys;
            for (int lane = 0; lane <= _keys; lane++)
            {
                bool scratch = lane == _keys;
                float x = scratch ? r.width * _layout.Center(0) : r.width * _layout.KeyLeft + step * (lane + .5f);
                var center = new Vector2(x, r.height * _layout.Line);
                float size = Mathf.Min(step, r.height * .14f);
                Color32 tint = scratch ? new Color32(102, 248, 255, 255) : DjBoard.Pink;
                if (_held[lane] >= 0 && (_particles == null || _now - _hits[lane] > .09))
                {
                    float phase = (float)(_now % 1) * Mathf.PI * 2 + lane;
                    float pulse = .5f + .5f * Mathf.Sin(phase * 3);
                    DjBoard.Ring(mesh, r, center, size * (.19f + .05f * pulse), size * .035f, tint);
                    DjBoard.Box(mesh, r, x - size * .42f, center.y - 2, size * .84f, 4, Color.white);
                    for (int i = 0; i < 4; i++)
                    {
                        float t = Mathf.Repeat((float)(_now % 1) * 2 + i * .25f, 1);
                        float dx = (i % 2 == 0 ? -1 : 1) * (.34f + .17f * t);
                        float w = size * .055f * (1 - t);
                        DjBoard.Box(mesh, r, x + dx * size, center.y + size * .63f * t, w, w, Color.white);
                    }
                }
                float tail = (float)(_now - _ends[lane]) / .16f;
                if (tail >= 0 && tail < 1)
                {
                    float radius = size * (.46f - .4f * tail);
                    DjBoard.Ring(mesh, r, center, radius, size * .055f * (1 - tail), Color.white);
                    DjBoard.Ring(mesh, r, center, radius * .81f, size * .03f * (1 - tail), tint);
                }
                if (_particles != null) continue;
                DjBoard.MixHit(mesh, r, center, scratch ? r.height * 1.2f : Mathf.Min(r.height, step * 4.9f),
                    _now - _hits[lane]);
            }
        }
    }
}
