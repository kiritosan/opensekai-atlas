using System;
using OpenSekai.Shared.Live.Simulation;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal enum DjSection { Ready, Playing, Break, Peak, Outro }

    internal struct DjStageRhythm
    {
        private int _first;
        private int _next;
        private double _last;
        private double _tail;
        internal DjSection Section { get; private set; }
        internal double Gap { get; private set; }

        internal static DjSection Classify(bool started, bool finished, double sinceTail, double gap,
            float bpm, float energy, bool peak)
        {
            double beat = 60d / bpm;
            if (finished) return DjSection.Outro;
            if (!started) return gap > beat ? DjSection.Ready : DjSection.Playing;
            if (sinceTail >= beat && gap > beat && sinceTail + gap >= 4 * beat) return DjSection.Break;
            return energy >= (peak ? .42f : .72f) ? DjSection.Peak : DjSection.Playing;
        }

        private double _scratchEnd;
        internal float Energy { get; private set; }
        internal float Pulse { get; private set; }
        internal float Sweep { get; private set; }
        internal float Transition { get; private set; }
        internal float Scratch { get; private set; }

        internal void Advance(DjArrangement chart, double time, DjSoloClock clock, int direction)
        {
            if (time < _last) this = default;
            float dt = Mathf.Max(0, (float)(time - _last));
            _last = time;
            var notes = chart.Notes;
            double start = time - 120.0 / clock.Bpm;
            while (_next < notes.Count && notes[_next].Start <= time)
            {
                _tail = _next == 0 ? notes[_next].End : Math.Max(_tail, notes[_next].End);
                _next++;
            }
            while (_first < _next && notes[_first].Start <= start) _first++;
            float density = Mathf.Clamp01((_next - _first) / (chart.Keys * 2f));
            Energy = Mathf.Lerp(Energy, density, 1 - Mathf.Exp(-dt * (density > Energy ? 8 : 3)));
            Gap = _next < notes.Count ? notes[_next].Start - time : double.PositiveInfinity;
            Section = Classify(_next > 0, _next > 0 && _next == notes.Count && time >= _tail,
                time - _tail, Gap, clock.Bpm, Energy, Section == DjSection.Peak);
            if (direction != 0) _scratchEnd = time + .32;
            Scratch = time < 0 ? 0 : Mathf.Clamp01((float)(_scratchEnd - time) / .32f);
            Pulse = time < 0 ? 0 : Mathf.Pow(1 - (float)(clock.Position % 1), 4);
            Transition = DjPerformance.Handoff(clock.Position, clock.Bpm);
            Sweep = (float)(clock.Position % 4) * .25f;
        }
    }

    // One untextured mesh behind the Spine actors. Coordinates are local to each wing.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class DjStagePanels : MaskableGraphic
    {
        private DjLayout _layout;
        private RectTransform[] _sleeves;
        private DjStageRhythm _rhythm;
        private DjStageLight _light;
        private bool _left;

        internal void Bind(DjLayout layout, RectTransform[] sleeves)
        {
            raycastTarget = false;
            _layout = layout;
            _sleeves = sleeves;
        }

        internal void Draw(DjStageRhythm rhythm, DjStageLight light, bool left)
        {
            _rhythm = rhythm;
            _light = light;
            _left = left;
            float sway = Mathf.Sin(rhythm.Sweep * Mathf.PI * 2);
            for (int i = 0; i < _sleeves.Length; i++)
            {
                var sleeve = _sleeves[i];
                if (sleeve == null) continue;
                float sign = i == 0 ? 1 : -1;
                sleeve.localRotation = Quaternion.Euler(0, 0, sign * (6 + sway * 2));
                sleeve.localScale = Vector3.one * (1 + .035f * rhythm.Pulse + .055f * rhythm.Energy);
            }
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_sleeves == null) return;
            DrawWing(mesh, true);
            if (_layout.Mix) DrawWing(mesh, false);
        }

        private void DrawWing(VertexHelper mesh, bool left)
        {
            var r = rectTransform.rect;
            float w = r.width * _layout.WingWidth(left);
            float h = r.height;
            float sign = left ? 1 : -1;
            float edge = r.xMin + r.width * _layout.WingStart(left) + (left ? 0 : w);
            bool violet = _layout.Mix ? left : _left;
            Color accent = violet ? new Color32(125, 102, 255, 255) : new Color32(255, 78, 163, 255);
            float brightness = !_layout.Mix ? 1 : left ? _light.Left : _light.Right;
            float attack = .23f * _rhythm.Pulse + .32f * _rhythm.Energy + .45f * _rhythm.Scratch;
            Color ink = new Color32(7, 7, 14, 226);
            Color stripe = Color.Lerp(accent, Color.white, attack * .62f);
            stripe.a = brightness * (.56f + .42f * attack);
            Vector2 Point(float x, float y) => new(edge + sign * w * x, r.yMin + h * y);
            void Bar(float x, float y, float width, float height, float rise, Color tint)
            {
                int k = mesh.currentVertCount;
                mesh.AddVert(Point(x, y), tint, Vector2.zero);
                mesh.AddVert(Point(x, y + height), tint, Vector2.zero);
                mesh.AddVert(Point(x + width, y + height + rise), tint, Vector2.zero);
                mesh.AddVert(Point(x + width, y + rise), tint, Vector2.zero);
                mesh.AddTriangle(k, k + 1, k + 2);
                mesh.AddTriangle(k, k + 2, k + 3);
            }

            // The oversized record motif is cropped to the outside of the cabinet.
            float radius = Mathf.Min(w * .26f, h * .19f);
            var center = Point(.27f, .60f + .018f * Mathf.Sin(_rhythm.Sweep * Mathf.PI * 2));
            for (int i = 0; i < 4; i++)
            {
                float size = radius * (.57f + i * .13f + .035f * attack);
                DjBoard.Ring(mesh, r, center - r.min, size, h * .002f,
                    new Color(1, 1, 1, (.09f + attack * .15f) * brightness));
            }
            float lift = .012f * attack;
            Bar(.045f, .027f, .92f, .40f + lift, .095f, new Color32(108, 105, 132, 215));
            Bar(.055f, .035f, .90f, .38f + lift, .093f, ink);
            Bar(.055f, .405f + lift, .90f, .007f, .093f, stripe);
            for (int i = 0; i < 16; i++)
                Bar(.065f + i * .055f, .048f, .042f, .024f + .036f * attack *
                    (1 + Mathf.Sin(i * 1.4f + _rhythm.Sweep * Mathf.PI * 4)), 0, stripe);
            Bar(.957f, .065f, .029f, .89f, 0, ink);
            Bar(.964f, .077f, .012f, .855f, 0, new Color32(68, 62, 87, 195));
            Bar(.964f, .077f, .012f, .23f + .59f * attack, 0, stripe);
            Bar(.959f, .077f + .84f * _rhythm.Sweep, .022f, .006f, 0, Color.white);
            if (!_layout.Mix && _rhythm.Transition != 0)
            {
                float sweep = Mathf.Abs(_rhythm.Transition);
                float position = .48f + Mathf.Sign(_rhythm.Transition) * (1 - sweep) * .36f;
                for (int i = -5; i <= 5; i++)
                {
                    float intensity = sweep * (1 - Mathf.Abs(i) / 6f);
                    Color beam = Color.Lerp(accent, Color.white, intensity);
                    beam.a = intensity * .88f;
                    Bar(position + i * .019f, .39f, .018f, .41f, .018f, beam);
                }
            }
            for (int i = 0; i < 7; i++)
                Bar(.06f + i * .026f, .79f, .018f, .014f, .012f, i < 3 ? stripe : Color.white);
        }
    }
}
