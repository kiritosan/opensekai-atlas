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
        private double _motion;
        private double _emitted;
        private double _stop;
        private int _direction;
        private int _stopped;
        private bool _release;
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
            internal Burst(double start, int lane, int seed, bool tail)
            {
                Start = start;
                Lane = lane;
                Seed = seed;
                Tail = tail;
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
            _head = _stroke = _direction = _stopped = 0;
            _motion = _emitted = _stop = double.NegativeInfinity;
            _release = false;
        }

        private void Emit(double time, int lane, bool tail)
        {
            _bursts[_head % _bursts.Length] = new Burst(time, lane, _head + 1, tail);
            _head++;
        }

        internal void Release() => _release = true;

        internal void Draw(double[] hits, double[] ends, double now, float turn)
        {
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
            int dir = Math.Sign(turn);
            if (dir != 0)
            {
                bool first = dir != _direction || now - _motion > .16;
                _direction = dir;
                _motion = now;
                if (first || now - _emitted >= .105)
                {
                    _emitted = now;
                    int layer = (dir < 0 ? 4 : 6) + (first ? 0 : 1);
                    _slashes[_stroke % _slashes.Length] = new Burst(now, layer, _stroke + 1, false);
                    _stroke++;
                }
            }
            if (_direction != 0 && (_release || now - _motion > .16))
            {
                _stop = now;
                _stopped = _direction;
                _direction = 0;
            }
            _release = false;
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
            var deck = new Vector2(r.center.x, y);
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
                Bomb(mesh, center, unit * (burst.Tail ? .56f : 1), age, burst, scratch ? _blue : _pink);
            }
        }

        private static float Range(Vector2 range, float seed) => Mathf.Lerp(range.x, range.y, Mathf.Repeat(seed, 1));
        private static Vector2 Axis(float angle) => new(Mathf.Cos(angle), Mathf.Sin(angle));

        private void Bomb(VertexHelper mesh, Vector2 center, float unit, float age, Burst burst, Color tint)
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
                    color *= tint;
                    if (id == 1) color.a *= 1 - t * t;
                    Quad(mesh, id, center, sx * p.Width.x, sy * p.Width.x, p.Angle.x, color);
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
                    var pos = center + Axis(angle) * unit * (p.Radius * Mathf.Repeat(seed * .31f, 1) + distance);
                    float width = Range(p.Width, seed * .63f);
                    float factor = id == 3 ? 4.5f : 1;
                    Quad(mesh, id, pos, width * sx * factor, width * sy * factor, angle, color);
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
            center.x += sign * unit * (.42f + t * .85f);
            center.y += unit * (.11f + t * .23f);
            Quad(mesh, 4, center, unit * (1 + h * 2), unit * (.35f + w * 4), -sign * 1.24f, tint, t);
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
