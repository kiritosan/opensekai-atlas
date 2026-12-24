using System;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class DjParticleCanvas : MaskableGraphic
    {
        private static readonly string[] _maps =
            { "_Star", "_Flare", "_Shock", "_Spark", "_Slash", "_Aura", "_Noise", "_Glint" };
        private static readonly Color _pink = new(1, .11f, .74f);
        private static readonly Color _blue = new(.16f, .73f, 1);
        private readonly double[] _last = new double[5];
        private readonly double[] _tails = new double[5];
        private readonly Burst[] _bursts = new Burst[48];
        private readonly Burst[] _slashes = new Burst[6];
        private int _head;
        private int _stroke;
        private double _now;
        private int[] _held;
        private double _stop;
        private int _stopped;
        private int _keys;
        private DjLayout _layout;
        private Material _material;
        private DjParticleRecipe[] _layers;

        private readonly struct Burst
        {
            internal double Start { get; }
            internal int Lane { get; }
            internal int Seed { get; }
            internal bool Tail { get; }
            internal float Speed { get; }
            internal Burst(double start, int lane, int seed, bool tail, float speed = 0)
            {
                Start = start;
                Lane = lane;
                Seed = seed;
                Tail = tail;
                Speed = speed;
            }
        }

        internal static DjParticleCanvas Create(RectTransform root, DjTheme theme, DjLayout layout, int keys)
        {
            var shader = Sekai.ResourceCatalog.DjHitFx.Load();
            if (shader == null || !shader.isSupported) return null;
            var area = LibraryUi.CreateRect("HitFX", root);
            LibraryUi.Stretch(area);
            var layer = area.gameObject.AddComponent<DjParticleCanvas>();
            layer.raycastTarget = false;
            layer._layout = layout;
            layer._keys = keys;
            layer._layers = theme.Effects;
            layer._material = new Material(shader);
            for (int i = 0; i < _maps.Length; i++)
                layer._material.SetTexture(_maps[i], theme[$"dj-rig/fx/{i}.png"]);
            layer.material = layer._material;
            return layer;
        }

        protected override void OnDestroy()
        {
            if (_material != null) Destroy(_material);
            base.OnDestroy();
        }

        internal void ResetMotion()
        {
            Array.Fill(_last, double.NegativeInfinity);
            Array.Fill(_tails, double.NegativeInfinity);
            _head = _stroke = _stopped = 0;
            _stop = double.NegativeInfinity;
            _held = null;
        }

        private void Emit(double time, int lane, bool tail)
        {
            _bursts[_head % _bursts.Length] = new Burst(time, lane, _head + 1, tail);
            _head++;
        }

        internal void Draw(double[] hits, double[] ends, int[] held, double now, DjStroke stroke)
        {
            _held = held;
            _now = now;
            for (int lane = 0; lane <= _keys; lane++)
            {
                if (hits[lane] != _last[lane])
                {
                    _last[lane] = hits[lane];
                    if (now - hits[lane] < _layers[3].Life)
                        Emit(hits[lane], lane, false);
                }
                if (ends[lane] != _tails[lane])
                {
                    _tails[lane] = ends[lane];
                    if (now - ends[lane] < _layers[3].Life)
                        Emit(ends[lane], lane, true);
                }
            }
            if (stroke.Start || stroke.Loop)
            {
                int layer = (stroke.Direction < 0 ? 4 : 6) + (stroke.Start ? 0 : 1);
                _slashes[_stroke % _slashes.Length] = new Burst(now, layer, _stroke + 1, false, stroke.Speed);
                _stroke++;
            }
            if (stroke.Stop != 0)
            {
                _stop = now;
                _stopped = stroke.Stop;
            }
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_layers == null) return;
            var r = rectTransform.rect;
            float step = r.width * _layout.KeyWidth / _keys;
            float unit = Mathf.Min(step * 1.35f, r.height * .205f);
            float y = r.yMin + r.height * _layout.Line;
            var deck = new Vector2(r.xMin + r.width * _layout.Center(0), y);
            int simultaneous = 0;
            for (int lane = 0; lane <= _keys; lane++)
            {
                float age = (float)(_now - _last[lane]);
                if (age >= 0 && age < .07f) simultaneous++;
                if (_held == null || _held[lane] < 0 || age < .08f) continue;
                float x = lane == _keys ? deck.x : r.xMin + r.width * _layout.KeyLeft + step * (lane + .5f);
                Sustain(mesh, new Vector2(x, y), unit, (float)(_now % 1), lane);
            }
            for (int i = 0; i < Mathf.Min(_stroke, _slashes.Length); i++)
                Slash(mesh, deck, unit, _slashes[i]);
            if (_stopped != 0) Stop(mesh, deck, unit);
            for (int i = 0; i < Mathf.Min(_head, _bursts.Length); i++)
            {
                var burst = _bursts[i];
                float age = (float)(_now - burst.Start);
                if (age < 0 || age >= _layers[3].Life) continue;
                bool scratch = burst.Lane == _keys;
                float x = scratch ? deck.x : r.xMin + r.width * _layout.KeyLeft + step * (burst.Lane + .5f);
                var center = new Vector2(x, y);
                if (scratch && !burst.Tail) Scratch(mesh, center, unit, age);
                if (burst.Tail && age < .18f)
                {
                    float t = age / .18f;
                    float diameter = unit * Mathf.Lerp(.24f, .94f, 1 - (1 - t) * (1 - t));
                    Quad(mesh, 6, center, diameter, diameter, 0, new Color(.45f, 1, .96f, 1 - t));
                    Quad(mesh, 1, center, unit * (1.8f - t), unit * .28f, 0, new Color(.74f, 1, 1, (1 - t) * (1 - t)));
                }
                Bomb(mesh, center, unit * (burst.Tail ? .36f : 1), age, burst, scratch ? _blue : _pink, simultaneous);
            }
        }

        private static float Range(Vector2 range, float seed) => Mathf.Lerp(range.x, range.y, Mathf.Repeat(seed, 1));
        private static Vector2 Axis(float angle) => new(Mathf.Cos(angle), Mathf.Sin(angle));

        private static void Sustain(VertexHelper mesh, Vector2 center, float unit, float time, int lane)
        {
            float pulse = .5f + .5f * Mathf.Sin(time * 6 * Mathf.PI);
            Quad(mesh, 1, center, unit * 1.8f, unit * .31f, 0, new Color(.18f, .54f, 1, .62f));
            Quad(mesh, 0, center, unit * (.32f + .12f * pulse), unit * (.32f + .12f * pulse),
                Mathf.PI * .25f, new Color(.36f, .8f, 1, .8f));
            for (int i = 0; i < 6; i++)
            {
                float t = Mathf.Repeat(time * 3 + i / 6f + lane * .23f, 1);
                float x = (i % 2 == 0 ? -1 : 1) * (.08f + .23f * t);
                var pos = center + new Vector2(x, .46f * t) * unit;
                Quad(mesh, 3, pos, unit * .048f, unit * .13f, -x, new Color(.53f, .82f, 1, 1 - t));
            }
        }

        // Capture at 9.12 s: broad pink peak, rapid contraction, then a low blue glint.
        internal static float FlashScale(float age) => 1 - Mathf.SmoothStep(0, 1, (age - .022f) / .065f);

        private void Bomb(VertexHelper mesh, Vector2 center, float unit, float age, Burst burst, Color tint, int simultaneous)
        {
            for (int id = 3; id >= 0; id--)
            {
                var p = _layers[id];
                float t = (age - p.Delay) / p.Life;
                if (t < 0 || t >= 1) continue;
                float sx = unit * p.X.Evaluate(t);
                float sy = unit * p.Y.Evaluate(t);
                var color = p.Tint.Evaluate(t);
                if (id < 2)
                {
                    float peak = FlashScale(age);
                    bool chord = simultaneous > 1 && !burst.Tail;
                    float extent = chord ? 1.45f : 2.19f;
                    if (id == 0)
                    {
                        float size = sx * p.Width.x * extent * peak;
                        // Local bloom is confined to the note plane. Nearby bursts share the light budget.
                        var halo = tint;
                        halo.a = peak * (chord ? .18f : .32f);
                        Quad(mesh, 7, center, size, size, 0, halo);
                        color *= tint;
                        color.a *= chord ? .79f : .96f;
                        Quad(mesh, id, center, size, size, p.Angle.x, color);
                    }
                    else
                    {
                        if (!burst.Tail && age >= .055f)
                        {
                            float glow = (1 - peak) * (1 - Mathf.SmoothStep(0, 1, (age - .09f) / .09f));
                            Quad(mesh, 3, center, unit * .7f, unit * .7f, 0, new Color(.15f, .54f, 1, glow * .64f));
                            Quad(mesh, 1, center, unit * 2.6f, unit * .41f, 0, new Color(.16f, .46f, 1, glow));
                        }
                        color *= Color.Lerp(_blue, tint, peak);
                        color.a *= (chord ? .49f : .74f) * (1 - t * t);
                        Quad(mesh, id, center, sx * p.Width.x * 1.5f, sy * p.Width.x, p.Angle.x, color);
                    }
                    continue;
                }
                if (burst.Tail && id == 2) continue;
                if (id == 3) color *= Color.Lerp(tint, Color.white, .55f);
                for (int i = 0; i < p.Count; i++)
                {
                    float seed = i + burst.Seed * .373f;
                    float angle = seed * 2.399963f;
                    float speed = Range(p.Speed, seed * .73f);
                    float distance = speed * age;
                    if (p.Damping > 0)
                    {
                        float drag = -60 * Mathf.Log(1 - p.Damping);
                        distance = age + (speed - 1) * (1 - Mathf.Exp(-age * drag)) / drag;
                    }
                    var offset = Axis(angle) * unit * (p.Radius * Mathf.Repeat(seed * .31f, 1) + distance);
                    if (id == 3)
                    {
                        offset.x *= 1.6f;
                        offset.y = Mathf.Abs(offset.y) * 2.9f;
                    }
                    var pos = center + offset;
                    float width = Range(p.Width, seed * .63f);
                    if (id == 3)
                        Quad(mesh, id, pos, width * sx * 1.8f, width * sy * 7f,
                            Mathf.Atan2(-offset.x, offset.y), color);
                    else
                        Quad(mesh, id, pos, width * sx, width * sy, angle, color);
                }
            }
        }

        private void Slash(VertexHelper mesh, Vector2 center, float unit, Burst burst)
        {
            var p = _layers[burst.Lane];
            float t = (float)(_now - burst.Start) / p.Life;
            if (t < 0 || t >= 1) return;
            int sign = burst.Lane < 6 ? -1 : 1;
            var tint = sign < 0 ? _pink : _blue;
            tint.a = p.Tint.Evaluate(t).a * (burst.Lane % 2 == 0 ? .88f : .58f);
            float w = Range(p.Width, burst.Seed * .73f) * p.X.Evaluate(t);
            float h = Range(p.Height, burst.Seed * .61f) * p.Y.Evaluate(t);
            float reach = Mathf.Lerp(.82f, 1.24f, burst.Speed);
            center.x += sign * unit * (.42f + t * .85f * reach);
            center.y += unit * (.11f + t * .23f);
            float angle = -sign * 1.24f;
            float length = unit * (1 + h * 2) * reach;
            float width = unit * (.35f + w * 4);
            Quad(mesh, 4, center, length, width, angle, tint, t);
            if (burst.Speed > .52f && t < .78f)
            {
                var trail = center - new Vector2(sign, .24f) * (unit * .28f * burst.Speed);
                tint.a *= .35f * burst.Speed * (1 - t / .78f);
                Quad(mesh, 4, trail, length * .86f, width * .76f, angle, tint, t + .14f);
            }
            var glint = _layers[14];
            float phase = t * p.Life / glint.Life;
            if (phase < 1)
            {
                float size = unit * glint.Width.x * glint.X.Evaluate(phase);
                Quad(mesh, 5, center, size, size, glint.Angle.x, Color.white);
            }
        }

        private void Stop(VertexHelper mesh, Vector2 center, float unit)
        {
            var p = _layers[_stopped < 0 ? 8 : 9];
            float age = (float)(_now - _stop);
            if (age >= p.Duration + p.Life) return;
            int count = Mathf.RoundToInt(p.Duration * p.Rate);
            for (int i = 0; i < count; i++)
            {
                float t = (age - i / p.Rate) / p.Life;
                if (t < 0 || t >= 1) continue;
                float x = .91f + t * Range(p.Speed, i * .73f) * p.Life / 85;
                float y = (Mathf.Repeat(i * .38197f, 1) - .5f) * .48f;
                var pos = center + new Vector2(_stopped * x, y) * unit;
                Quad(mesh, 3, pos, p.Width.x * p.X.Evaluate(t) * unit / 85,
                    Range(p.Height, i * .61f) * p.Y.Evaluate(t) * unit / 85, p.Angle.x,
                    new Color(1, .8f, 1, 1 - t));
            }
        }

        private void Scratch(VertexHelper mesh, Vector2 center, float unit, float age)
        {
            for (int i = 10; i <= 13; i++)
            {
                var p = _layers[i];
                float t = (age - p.Delay) / p.Life;
                if (t < 0 || t >= 1) continue;
                var color = p.Tint.Evaluate(t);
                color.a *= i == 10 ? .26f : i == 11 ? .31f : .53f;
                float width = unit * p.X.Evaluate(t);
                if (i == 13)
                {
                    for (int j = 0; j < p.Count; j++)
                        Quad(mesh, 1, center, width * p.Width.x, unit * p.Height.x,
                            Range(p.Angle, j * .39f), color);
                    continue;
                }
                float size = width * p.Width.x * (i == 10 ? .105f : i == 12 ? .32f : 1);
                Quad(mesh, i == 12 ? 6 : 3, center, size, size, 0, color);
            }
        }

        // Integer UV offsets carry texture selection and dissolve phase without extra Canvas channels.
        private static void Quad(VertexHelper mesh, int id, Vector2 center, float width, float height,
            float angle, Color color, float age = 0)
        {
            if (width <= 0 || height <= 0 || color.a <= 0) return;
            var x = Axis(angle) * (width * .5f);
            var y = new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle)) * (height * .5f);
            var uv = new Vector2(id * 2, Mathf.Round(age * 100) * 2);
            int k = mesh.currentVertCount;
            mesh.AddVert(center - x - y, color, uv);
            mesh.AddVert(center - x + y, color, uv + Vector2.up);
            mesh.AddVert(center + x + y, color, uv + Vector2.one);
            mesh.AddVert(center + x - y, color, uv + Vector2.right);
            mesh.AddTriangle(k, k + 1, k + 2);
            mesh.AddTriangle(k, k + 2, k + 3);
        }
    }
}
