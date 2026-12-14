using System;
using System.Collections.Generic;
using Ink = OpenSekai.App.UI.VectorMesh.Ink;
using Path = OpenSekai.App.UI.VectorMesh.Path;
using Point = OpenSekai.App.UI.VectorMesh.Point;

namespace OpenSekai.App.UI
{
    internal abstract partial class SpecialPlateArt
    {
        /// <summary>皆传 FCLVL 14: a tear in the screen with pure black inside (<see cref="CorruptArt"/>).</summary>
        private static SpecialPlateArt CorruptFullCombo(in MedalStep step) => new CorruptArt(false);

        /// <summary>真·皆传 APLVL 14: a tear in the screen with white light inside (<see cref="CorruptArt"/>).</summary>
        private static SpecialPlateArt CorruptAllPerfect(in MedalStep step) => new CorruptArt(true);

        /// <summary>
        /// 皆传 and 真·皆传 at Lv.39, the last medal of each and more an easter egg than a reward: the
        /// data has broken down, and the screen with it. There is no plate. Where the medal would be
        /// the screen is torn open from end to end, and the tear is the medal: its jagged edge is the
        /// outline, and the name and the grade stand on what is behind the screen. One design for
        /// both, told apart by that: behind 皆传 is pure black, the broken glass of its edge lit gold,
        /// with a faint gold glow and gold debris; behind 真·皆传 is white light that floods over an
        /// edge in the ALL PERFECT prism and shines out in beams, its letters dark, its debris violet.
        ///
        /// Standing still: the tear, pointed at both ends and spiked along its sides, a red and a
        /// cyan ghost of its edge beside it, and fracture lines with facets of glass running out from
        /// it onto the page. The emblem, the disc, the chip and the thumbnail are tears too (the
        /// emblem's and the disc's lie aslant).
        ///
        /// Moving: debris never stops falling in: shards that tumble, pixels that jump from cell to
        /// cell and splinters come from all round, swing about the tear, speed up, stretch and shrink
        /// away into it (into the dark they go black, in the light they turn to silhouettes). The
        /// tear's edges never hold still; every few seconds it tears wider with a jolt, its ghosts
        /// jump apart, bars of noise cross it and light runs out along the fractures. Sparks sit on
        /// the edge. The grade is garbled text that never settles.
        /// </summary>
        private sealed class CorruptArt : SpecialPlateArt
        {
            private const float JOLT = 2.3f;
            private const float AFTERSHOCK = 3.7f;
            private const float BREATH = 3.1f;
            private const float PULSE = 2.3f;
            private const float GARBLE_RATE = 11f;
            private const float JITTER_RATE = 14f;
            private const float ASLANT = 0.72f;
            private const int TEAR_SEED = 40;

            private static readonly Ink _white = Ink.White(1f);
            private static readonly Ink _black = Ink.Of(0, 0, 0);
            private static readonly Ink _red = Ink.Of(255, 56, 110);
            private static readonly Ink _cyan = Ink.Of(60, 232, 255);
            private static readonly Ink _silhouette = Ink.Of(58, 36, 122);

            // Mojibake, block elements and what an engine prints when a value is gone; δ, the grade it
            // should have been, and the level show through now and then.
            // l10n-ignore-begin: garbled glyphs drawn as art
            private static readonly string[] _garble =
            {
                "▚δ", "縺繧", "譁蟄", "怜喧", "▓▒", "δ?", "░█", "NaN", "蟄▚", "╬δ", "0x", "▞▚", "繝?", "δ", "鬮倬",
                "ERR", "¿δ", "▒░", "?!", "縺▓", "╳╳", "NUL", "譁▞", "δ▒", "%s", "繧╬", "--", "▓δ", "螟▞", "39?",
                "█▄", "蜿δ", "::", "▀▚", "#39", "髯▒", "δ", "∅", "▒▓░", "?"
            };
            // l10n-ignore-end

            private readonly bool _light;
            private readonly Ink _line;
            private readonly Ink _lineLow;
            private readonly Ink _lineHigh;
            private readonly Ink _inside;
            private readonly Tear _tear = new Tear();
            private readonly Tear _emblemTear = new Tear();
            private readonly Tear _discTear = new Tear();
            private readonly Path _a = new Path();
            private readonly Path _b = new Path();
            private readonly Path _c = new Path();
            private readonly Path _d = new Path();

            internal CorruptArt(bool light)
            {
                _light = light;
                if (light)
                {
                    _line = Ink.Of(176, 150, 250);
                    _lineLow = Ink.Of(120, 96, 220);
                    _lineHigh = Ink.Of(226, 214, 255);
                    _inside = _white;
                }
                else
                {
                    _line = Ink.Of(255, 208, 124);
                    _lineLow = Ink.Of(255, 160, 70);
                    _lineHigh = Ink.Of(255, 244, 200);
                    _inside = _black;
                }

                _emblemTear.Build(0.6f, 0.17f, 0.45f, TEAR_SEED + 3);
                _emblemTear.Crack(2, 0.08f, 0.16f, 0.1f, 0.7f, 0.4f, 7);
                _discTear.Build(0.76f, 0.27f, 0.5f, TEAR_SEED + 5);
                _discTear.Crack(3, 0.1f, 0.2f, 0.06f, 0.82f, 0.6f, 11);
            }

            // Light on the black, dark on the white.
            internal override Ink TextTop => _light ? Ink.Of(40, 24, 96) : Ink.Of(255, 253, 242);

            internal override Ink TextBottom => _light ? Ink.Of(96, 62, 178) : Ink.Of(255, 208, 124);

            internal override bool HasDisc => true;

            internal override bool Animated => true;

            private float Weight => Space.Compact ? 1.7f : 1f;

            /// <summary>Garbled text that changes about eleven times a second, with a stutter; a locked medal holds one.</summary>
            internal override string GradeAt(float time)
            {
                if (time <= 0f) return _garble[4];
                int step = (int)Math.Floor(time * GARBLE_RATE);
                // Now and then it sticks for a frame or two.
                if (Hash(step * 3 + 5) < 0.3f) step--;
                return _garble[(int)(Hash(step * 7 + 11) * _garble.Length) % _garble.Length];
            }

            // ---------------------------------------------------------------- layout

            /// <summary>The tear for this size; the outline needs it before <see cref="Arrange"/> runs.</summary>
            private void Measure()
            {
                bool compact = Space.Compact;
                float w = Space.HalfWidth;
                // It runs out past both ends of where a plate would be; a small one keeps inside its rectangle's height.
                _tear.Build(w + (compact ? 0.22f : 0.36f), compact ? 0.4f : 0.4f, compact ? 0.5f : 0.8f, TEAR_SEED);
            }

            protected override void Outline(Path path, float grow)
            {
                Measure();
                Tear tear = _tear;
                int last = tear.Count - 1;
                path.Add(tear.Top[0].X - grow, tear.Top[0].Y);
                for (int i = 1; i < last; i++) path.Add(tear.Top[i].X, tear.Top[i].Y + grow);
                path.Add(tear.Top[last].X + grow, tear.Top[last].Y);
                for (int i = last - 1; i > 0; i--) path.Add(tear.Bottom[i].X, tear.Bottom[i].Y - grow);
            }

            protected override void Arrange()
            {
                bool compact = Space.Compact;
                Measure();
                int perSide = compact ? Math.Max(2, (int)(Space.HalfWidth * 1.6f)) : Math.Max(4, (int)(Space.HalfWidth * 2.2f));
                _tear.Crack(perSide, 0.1f, compact ? 0.22f : 0.3f, compact ? 0.12f : 0.1f, Space.HalfWidth + 0.44f, compact ? 0.8f : 0.84f, 7);
            }

            // ---------------------------------------------------------------- layers

            internal override void Ground(VectorMesh m) => Still(m, _tear, Weight, Space.HalfWidth + 0.46f, 0.86f);

            internal override void Frame(VectorMesh m) => DrawCracks(m, _tear, 0.013f * Weight, 1f);

            internal override void GroundMotion(VectorMesh m, float time)
            {
                bool compact = Space.Compact;
                float boundX = Space.HalfWidth + 0.46f;
                Torn(m, _tear, time, Weight, 0.9f);
                Bars(m, _tear, time, compact ? 2 : 5);

                // Most of the debris goes in under the letters, deep into the tear.
                int count = compact ? Math.Max(8, (int)(Space.HalfWidth * 7f)) : Math.Min(64, (int)(Space.HalfWidth * 14f));
                Debris(m, _tear, time, 0, count, compact ? 0.7f : 0.9f, compact ? 0.085f : 0.08f, boundX, 0.9f, 1f, 1f);
            }

            internal override void FrameMotion(VectorMesh m, float time)
            {
                bool compact = Space.Compact;
                float w = Space.HalfWidth;
                float jolt = Jolt(time);
                Over(m, _tear, time, Weight);

                // A few pieces pass in front of the letters and are gone before they reach the middle.
                int count = compact ? Math.Max(4, (int)(w * 3f)) : Math.Min(26, (int)(w * 6f));
                Debris(m, _tear, time, 100, count, compact ? 0.7f : 0.9f, compact ? 0.075f : 0.065f, w + 0.46f, 0.9f, 1f, 0.72f);

                // Noise over the grade, which is garbled text already.
                if (w - Space.Grade < 0.2f) return;
                for (int i = 0; i < 3; i++)
                {
                    int tick = (int)Math.Floor(time * 9f + i * 0.4f);
                    if (Hash(tick * 11 + i * 5) < 0.55f - 0.3f * jolt) continue;
                    float x = VectorMesh.Mix(Space.Grade + 0.12f, w - 0.14f, Hash(tick * 11 + i * 5 + 1));
                    float y = (Hash(tick * 11 + i * 5 + 2) - 0.5f) * 0.4f;
                    Block(m, x, y, 0.05f + 0.12f * Hash(tick + i), compact ? 0.03f : 0.018f, (i == 0 ? _cyan : i == 1 ? _red : _line).With(0.6f));
                }
            }

            internal override void Emblem(VectorMesh m)
            {
                m.Place(0f, 0f, ASLANT);
                Still(m, _emblemTear, 2f, 0.6f, 0.36f);
                DrawCracks(m, _emblemTear, 0.026f, 1f);
                m.Place(0f, 0f);
            }

            internal override void Disc(VectorMesh m)
            {
                m.Place(0f, 0f, ASLANT);
                Still(m, _discTear, 1.3f, 0.8f, 0.58f);
                DrawCracks(m, _discTear, 0.016f, 1f);
                m.Place(0f, 0f);
            }

            internal override void DiscMotion(VectorMesh m, float time)
            {
                // The emblem lies over this: a tear within the tear, and the debris goes in behind it.
                m.Place(0f, 0f, ASLANT);
                Torn(m, _discTear, time, 1.3f, 0.58f);
                Debris(m, _discTear, time, 200, 34, 0.42f, 0.055f, 0.8f, 0.58f, 1f, 1f);
                Over(m, _discTear, time, 1.3f);
                m.Place(0f, 0f);
            }

            // ---------------------------------------------------------------- the tear

            /// <summary>The tear as it stands: its glow on the page, the ghosts of its edge, and what is behind the screen.</summary>
            private void Still(VectorMesh m, Tear tear, float weight, float boundX, float boundY)
            {
                Halo(m, tear, 1f, boundX, boundY);
                if (_light) Beams(m, tear, 0f, Math.Min(7, Math.Max(4, tear.Count / 2)), 0.4f, boundY);
                tear.Edges(_a, _b, 0f, 0f, 0);
                Ghosts(m, _a, _b, 0.02f * weight, 0.024f * weight, 0.8f);
                Edge(m, tear, _a, _b, weight, true);
                m.Strip(_a, _b, _inside, _inside);
                Edge(m, tear, _a, _b, weight, false);
            }

            /// <summary>
            /// The tear's moving edge, over the still one: it breathes, every point of it shakes, and at
            /// a jolt it opens wider.
            /// </summary>
            private void Torn(VectorMesh m, Tear tear, float time, float weight, float boundY)
            {
                float jolt = Jolt(time);
                int step = (int)Math.Floor(time * JITTER_RATE);
                float breath = 0.5f + 0.5f * (float)Math.Sin(time * TAU / BREATH);
                float unit = tear.Height;
                if (_light) Beams(m, tear, time, Math.Min(7, Math.Max(4, tear.Count / 2)), 0.4f + 0.5f * jolt, boundY);

                float lift = unit * (0.05f + 0.05f * breath + 0.22f * jolt);
                float shake = unit * (0.08f + 0.2f * jolt);
                tear.Edges(_a, _b, lift, shake, step);
                tear.Edges(_c, _d, -0.075f * weight, 0f, 0);
                float apart = (0.012f + 0.014f * Hash(step * 5 + 1) + 0.07f * jolt) * weight;
                Ghosts(m, _a, _b, apart, 0.022f * weight, 0.6f + 0.4f * jolt);

                // The glow on the page swells with it; what falls inside the edge is covered again below.
                // (The light's own flood over the edge does this for 真·皆传.)
                if (!_light)
                {
                    Ink glow = _lineLow.With(0.12f + 0.14f * breath + 0.3f * jolt);
                    m.Stroke(_a, false, 0.13f * weight, glow);
                    m.Stroke(_b, false, 0.13f * weight, glow);
                }

                Edge(m, tear, _a, _b, weight, true);
                m.Strip(_a, _c, _inside, _inside);
                m.Strip(_d, _b, _inside, _inside);
                Edge(m, tear, _a, _b, weight, false);
            }

            /// <summary>What plays over the letters: light along the fractures after each jolt, and sparks on the edge.</summary>
            private void Over(VectorMesh m, Tear tear, float time, float weight)
            {
                float run = VectorMesh.Cycle(time, PULSE);
                for (int i = 0; i < tear.Cracks.Count; i++)
                {
                    Crack crack = tear.Cracks[i];
                    float at = run * 2.6f - 0.1f - 0.5f * Hash(i * 3 + 70);
                    if (at <= 0f || at > 1.6f) continue;
                    Path path = m.NewPath();
                    for (int j = 0; j < crack.Points.Length; j++) path.Add(crack.Points[j]);
                    m.Stroke(path, false, 0.024f * weight, new VectorMesh.Comet(_white, _light ? _cyan : _lineHigh, at, 0.6f, false));
                }

                int sparks = Math.Max(3, tear.Count / 4);
                for (int i = 0; i < sparks; i++)
                {
                    float period = 0.7f + 0.6f * Hash(i + 500);
                    float clock = time / period + Hash(i + 510);
                    int life = (int)Math.Floor(clock);
                    float shown = (float)Math.Sin((clock - life) * PI);
                    shown *= shown;
                    int column = 1 + (int)(Hash(life * 7 + i * 13 + 520) * (tear.Count - 2));
                    Point edge = (life + i) % 2 == 0 ? tear.Top[column] : tear.Bottom[column];
                    float reach = tear.Height * 0.28f * shown * (0.5f + 0.5f * Hash(life + i * 3));
                    if (reach < 0.012f) continue;
                    m.Sparkle(edge.X, edge.Y, reach, reach, (_light ? _white : _lineHigh).With(shown));
                }
            }

            /// <summary>What falls on the page round the tear: gold out of the dark, the prism out of the light.</summary>
            private void Halo(VectorMesh m, Tear tear, float strength, float boundX, float boundY)
            {
                float reachX = Math.Min(boundX, tear.Length * 1.02f);
                float reachY = Math.Min(boundY, tear.Height * 2.1f);
                if (_light)
                {
                    m.Glow(-tear.Length * 0.4f, 0f, Math.Min(reachX - tear.Length * 0.4f, tear.Length * 0.6f), reachY, Ink.Prism(0f, 0.3f * strength));
                    m.Glow(tear.Length * 0.4f, 0f, Math.Min(reachX - tear.Length * 0.4f, tear.Length * 0.6f), reachY, Ink.Prism(0.5f, 0.3f * strength));
                    m.Glow(0f, 0f, reachX, reachY, _white.With(0.42f * strength));
                }
                else
                {
                    m.Glow(0f, 0f, reachX, reachY, _lineLow.With(0.2f * strength));
                }
            }

            /// <summary>
            /// The broken edge. Before the inside is filled: the prism the light floods over. After it:
            /// the glass's lit rim round the dark.
            /// </summary>
            private void Edge(VectorMesh m, Tear tear, Path top, Path bottom, float weight, bool before)
            {
                if (_light != before) return;
                if (_light)
                {
                    var prism = new VectorMesh.Spectrum(0.25f / tear.Length, 0.5f, 0.15f, 1f);
                    m.Stroke(top, false, 0.07f * weight, _white.With(0.4f));
                    m.Stroke(bottom, false, 0.07f * weight, _white.With(0.4f));
                    m.Stroke(top, false, 0.036f * weight, prism);
                    m.Stroke(bottom, false, 0.036f * weight, prism);
                }
                else
                {
                    var gold = new VectorMesh.Across(_lineLow, _lineHigh, -tear.Length, tear.Length);
                    m.Stroke(top, false, 0.016f * weight, gold);
                    m.Stroke(bottom, false, 0.016f * weight, gold);
                }
            }

            /// <summary>The edge in red to one side and in cyan to the other.</summary>
            private static void Ghosts(VectorMesh m, Path top, Path bottom, float apart, float width, float alpha)
            {
                // Place turns what follows; the tear may be aslant already, so the ghosts are moved point by point.
                for (int side = -1; side <= 1; side += 2)
                {
                    Ink ink = (side < 0 ? _red : _cyan).With(alpha);
                    for (int edge = 0; edge < 2; edge++)
                    {
                        Path from = edge == 0 ? top : bottom;
                        Path path = m.NewPath();
                        for (int i = 0; i < from.Count; i++) path.Add(from[i].X + side * apart, from[i].Y - side * apart * 0.4f);
                        m.Stroke(path, false, width, ink);
                    }
                }
            }

            /// <summary>The fractures out of the tear, with the facets of glass between neighbours.</summary>
            private void DrawCracks(VectorMesh m, Tear tear, float width, float strength)
            {
                List<Crack> cracks = tear.Cracks;
                Ink glass = _light ? Ink.Of(232, 244, 255) : Ink.Of(255, 246, 226);
                for (int i = 0; i + 1 < cracks.Count; i++)
                {
                    Crack here = cracks[i];
                    Crack next = cracks[i + 1];
                    if (here.Side != next.Side || here.Side > 1) continue;
                    int rows = Math.Min(3, Math.Min(here.Points.Length, next.Points.Length));
                    for (int row = 1; row < rows; row++)
                    {
                        float shine = Hash(i * 9 + row * 3 + 400);
                        if (shine > 0.3f)
                        {
                            m.Quad(here.Points[row - 1], here.Points[row], next.Points[row], next.Points[row - 1],
                                _white.With((0.05f + 0.12f * shine) / row * strength));
                        }

                        m.Line(here.Points[row].X, here.Points[row].Y, next.Points[row].X, next.Points[row].Y, width * 0.7f,
                            glass.With(0.45f / row * strength));
                    }
                }

                foreach (Crack crack in cracks)
                {
                    // A dark line beside a light one: the glass has thickness.
                    Path path = m.NewPath();
                    for (int j = 0; j < crack.Points.Length; j++) path.Add(crack.Points[j].X + width * 0.6f, crack.Points[j].Y - width * 0.7f);
                    m.Stroke(path, false, width, new VectorMesh.Ramp(_black.With(0.5f * strength), _black.With(0f)));
                    path = m.NewPath();
                    for (int j = 0; j < crack.Points.Length; j++) path.Add(crack.Points[j]);
                    m.Stroke(path, false, width, new VectorMesh.Ramp(glass.With(0.95f * strength), glass.With(0.12f)));
                }
            }

            /// <summary>Light out of the tear, up and down from its edges; each beam flickers on its own.</summary>
            private void Beams(VectorMesh m, Tear tear, float time, int count, float alpha, float boundY)
            {
                for (int i = 0; i < count; i++)
                {
                    bool up = i % 2 == 0;
                    int column = 1 + (int)((i + 0.5f) / count * (tear.Count - 2));
                    Point from = up ? tear.Top[column] : tear.Bottom[column];
                    float flicker = time > 0f ? 0.55f + 0.45f * (float)Math.Sin(time * (1.3f + 2.2f * Hash(i + 80)) + i * 1.7f) : 0.8f;
                    float lean = from.X / tear.Length * 0.8f + (time > 0f ? 0.1f * (float)Math.Sin(time * 0.7f + i) : 0f);
                    float reach = tear.Height * (0.7f + 0.7f * Hash(i + 90)) * (0.7f + 0.3f * flicker);
                    float y = from.Y + (up ? 1f : -1f) * (float)Math.Cos(lean) * reach;
                    y = Math.Max(-boundY, Math.Min(boundY, y));
                    var to = new Point(from.X + (float)Math.Sin(lean) * reach, y);
                    var root = new Point(from.X, from.Y * 0.4f);
                    m.Beam(root, to, tear.Height * 0.5f, tear.Height * 0.5f + reach * 0.5f, _white.With(alpha * flicker), _white.With(0f));
                }
            }

            /// <summary>Bars of noise that cross the tear for a moment; more of them at a jolt.</summary>
            private void Bars(VectorMesh m, Tear tear, float time, int count)
            {
                float jolt = Jolt(time);
                float w = Space.HalfWidth;
                for (int i = 0; i < count; i++)
                {
                    int tick = (int)Math.Floor(time * (6f + i) + i * 0.37f);
                    if (Hash(tick * 13 + i * 7) < 0.74f - 0.6f * jolt) continue;
                    float half = (0.15f + 0.7f * Hash(tick * 13 + i * 7 + 1)) * Math.Min(1f, w * 0.4f);
                    float x = (Hash(tick * 13 + i * 7 + 2) * 2f - 1f) * (w - half);
                    float y = (Hash(tick * 13 + i * 7 + 3) * 2f - 1f) * (tear.Height + 0.12f);
                    float thick = 0.01f + 0.03f * Hash(tick * 13 + i * 7 + 4);
                    Ink ink = i % 3 == 0 ? _line.With(0.3f) : i % 3 == 1 ? _cyan.With(0.4f) : _red.With(0.4f);
                    Block(m, x, y, half, thick, ink);
                }
            }

            // ---------------------------------------------------------------- debris

            /// <summary>
            /// What the tear pulls in. Each piece starts outside its edge, swings about the place inside
            /// that it is drawn to and falls faster the nearer it is, shrinking away into the depth; once
            /// it is gone another starts from a new place. <paramref name="until"/> under 1 takes it
            /// away early.
            /// </summary>
            private void Debris(VectorMesh m, Tear tear, float time, int first, int count, float range, float size, float boundX,
                float boundY, float alpha, float until)
            {
                int tick = (int)Math.Floor(time * JITTER_RATE);
                for (int n = 0; n < count; n++)
                {
                    int i = first + n;
                    float period = 1.5f + 1.7f * Hash(i * 13 + 1);
                    float clock = time / period + Hash(i * 13 + 2);
                    int life = (int)Math.Floor(clock);
                    float u = clock - life;
                    int seed = i * 57 + life * 131;
                    var target = new Point((Hash(seed + 1) * 2f - 1f) * tear.Length * 0.72f, (Hash(seed + 9) - 0.5f) * tear.Height * 0.5f);
                    float angle = Hash(seed + 2) * TAU;
                    float far = range * (0.35f + 0.65f * Hash(seed + 3));
                    float sin = (float)Math.Sin(angle);
                    float startX = Math.Max(-boundX, Math.Min(boundX, target.X + (float)Math.Cos(angle) * far * 1.4f));
                    float startY = (sin < 0f ? -1f : 1f) * tear.Height * 0.95f + sin * far * 0.62f;
                    startY = Math.Max(-boundY, Math.Min(boundY, startY));

                    float fall = u * u * (0.4f + 0.6f * u);
                    float swing = (Hash(seed + 4) - 0.5f) * 1.6f * fall;
                    float cos = (float)Math.Cos(swing);
                    sin = (float)Math.Sin(swing);
                    float dx = (startX - target.X) * (1f - fall);
                    float dy = (startY - target.Y) * (1f - fall);
                    var at = new Point(
                        Math.Max(-boundX, Math.Min(boundX, target.X + dx * cos - dy * sin)),
                        Math.Max(-boundY, Math.Min(boundY, target.Y + dx * sin + dy * cos)));
                    float shown = Math.Min(1f, u * 7f) * (1f - VectorMesh.Smooth(until - 0.16f, until, u)) * alpha;
                    if (shown <= 0f) continue;
                    float scale = size * (0.5f + 0.9f * Hash(seed + 5)) * (1f - 0.72f * fall);
                    var pull = new Point(target.X - at.X, target.Y - at.Y);

                    switch (i % 5)
                    {
                        case 3:
                        {
                            // A pixel: it keeps to its cells, and drops out now and then.
                            if (Hash(tick * 3 + i) < 0.18f) break;
                            float cell = size * 0.7f;
                            float x = (float)Math.Round(at.X / cell) * cell;
                            float y = (float)Math.Round(at.Y / cell) * cell;
                            Block(m, x, y, scale * 0.42f, scale * 0.42f, Sunk(i % 2 == 0 ? _cyan : _red, fall).With(shown));
                            break;
                        }

                        case 4:
                        {
                            // A splinter.
                            float turn = Hash(seed + 6) * TAU + time * (1f + 2f * Hash(seed + 7));
                            Point half = Point.Polar(turn, scale * 1.3f);
                            m.Line(at.X - half.X, at.Y - half.Y, at.X + half.X, at.Y + half.Y, scale * 0.36f, Sunk(_lineHigh, fall).With(shown),
                                Sunk(_line, fall).With(shown));
                            break;
                        }

                        default:
                        {
                            float turn = Hash(seed + 6) * TAU + time * (1.5f + 3f * Hash(seed + 7)) * (i % 2 == 0 ? 1f : -1f);
                            float flip = (float)Math.Cos(time * (2.5f + 3f * Hash(seed + 8)) + i);
                            Shard(m, at, scale, turn, flip, pull, fall, Tint(seed), shown);
                            break;
                        }
                    }
                }
            }

            /// <summary>
            /// A shard of glass tumbling in space: <paramref name="flip"/> (-1 to 1) turns it edge on and
            /// over, and it is drawn out toward what pulls it as it falls.
            /// </summary>
            private void Shard(VectorMesh m, Point at, float size, float turn, float flip, Point pull, float fall, Ink ink, float shown)
            {
                float length = pull.Length;
                Point toward = length > 1e-4f ? pull * (1f / length) : new Point(1f, 0f);
                float cos = (float)Math.Cos(turn);
                float sin = (float)Math.Sin(turn);
                // It catches the light as it faces us.
                float lit = 0.5f + 0.5f * flip;
                Ink shade = Sunk(Ink.Lerp(Ink.Lerp(ink, _black, 0.35f), Ink.Lerp(ink, _white, 0.45f), lit), fall).With(shown);
                Point a = Drawn(size, 0f, cos, sin, toward, fall);
                Point b = Drawn(-0.55f * size, 0.75f * size * flip, cos, sin, toward, fall);
                Point c = Drawn(-0.45f * size, -0.6f * size * flip, cos, sin, toward, fall);
                m.Triangle(at + a, at + b, at + c, shade);
            }

            private static Point Drawn(float x, float y, float cos, float sin, Point toward, float fall)
            {
                var turned = new Point(x * cos - y * sin, x * sin + y * cos);
                float along = turned.X * toward.X + turned.Y * toward.Y;
                return turned + toward * (along * 1.8f * fall);
            }

            /// <summary>What a piece of debris is made of: the series' colour, mostly, and glass.</summary>
            private Ink Tint(int seed)
            {
                switch ((seed & 0x7fffffff) % 5)
                {
                    case 0: return _lineHigh;
                    case 1: return _line;
                    case 2: return _lineLow;
                    case 3: return _line;
                    default: return _light ? _lineHigh : _white;
                }
            }

            /// <summary>A colour on its way in: lost to the dark, or a silhouette against the light.</summary>
            private Ink Sunk(Ink ink, float fall) => _light
                ? Ink.Lerp(ink, _silhouette, VectorMesh.Smooth(0.15f, 0.6f, fall))
                : Ink.Lerp(ink, _black, VectorMesh.Smooth(0.5f, 1f, fall));

            /// <summary>How hard the tear is tearing right now: 1 at a jolt, 0 soon after.</summary>
            private static float Jolt(float time)
            {
                float first = VectorMesh.Cycle(time, JOLT);
                float second = VectorMesh.Cycle(time + 0.9f, AFTERSHOCK);
                float jolt = first < 0.07f ? 1f - first / 0.07f : 0f;
                if (second < 0.04f) jolt = Math.Max(jolt, 1f - second / 0.04f);
                return jolt;
            }

            private static void Block(VectorMesh m, float x, float y, float halfWidth, float halfHeight, Ink ink) =>
                m.Quad(new Point(x - halfWidth, y + halfHeight), new Point(x + halfWidth, y + halfHeight),
                    new Point(x + halfWidth, y - halfHeight), new Point(x - halfWidth, y - halfHeight), ink);

            private static float Hash(int seed)
            {
                double value = Math.Sin(seed * 12.9898d + 4.137d) * 43758.5453d;
                return (float)(value - Math.Floor(value));
            }

            /// <summary>One fracture line, from the tear's edge outward.</summary>
            private readonly struct Crack
            {
                internal readonly Point[] Points;

                /// <summary>0 off the top edge, 1 off the bottom, 2 and 3 off the ends.</summary>
                internal readonly int Side;

                internal Crack(Point[] points, int side)
                {
                    Points = points;
                    Side = side;
                }
            }

            /// <summary>
            /// A tear lying level, pointed at both ends: its top and bottom edges from left to right,
            /// column by column, jagged and spiked, and the fractures that run out of it.
            /// </summary>
            private sealed class Tear
            {
                internal readonly List<Crack> Cracks = new List<Crack>();

                private float[] _open = Array.Empty<float>();
                private float _taper;
                private int _seed;

                internal Point[] Top { get; private set; } = Array.Empty<Point>();

                internal Point[] Bottom { get; private set; } = Array.Empty<Point>();

                internal int Count { get; private set; }

                /// <summary>From the middle to either point.</summary>
                internal float Length { get; private set; }

                /// <summary>From the middle line to an edge, spikes aside.</summary>
                internal float Height { get; private set; }

                /// <param name="taper">How far in from a point it reaches its full height.</param>
                internal void Build(float length, float height, float taper, int seed)
                {
                    if (length == Length && height == Height && taper == _taper && seed == _seed && Count > 0) return;
                    Length = length;
                    Height = height;
                    _taper = taper;
                    _seed = seed;
                    int count = Math.Max(9, Math.Min(41, (int)(2f * length / (height * 0.72f)))) | 1;
                    if (count != Count)
                    {
                        Count = count;
                        Top = new Point[count];
                        Bottom = new Point[count];
                        _open = new float[count];
                    }

                    float pitch = 2f * length / (count - 1);
                    for (int i = 0; i < count; i++)
                    {
                        bool end = i == 0 || i == count - 1;
                        float x = -length + pitch * i + (end ? 0f : (Hash(seed + i * 7) - 0.5f) * pitch * 0.5f);
                        float open = (float)Math.Pow(Math.Min(1f, (length - Math.Abs(x)) / taper), 0.75d);
                        if (end) open = 0f;
                        _open[i] = open;
                        // Toward the points the tear wanders off the middle line.
                        float middle = (Hash(seed + i * 7 + 1) - 0.5f) * height * 0.5f * (1f - open);
                        float zigzag = (i % 2 == 0 ? 1f : -1f) * height * 0.13f;
                        float top = height + zigzag + (Hash(seed + i * 7 + 2) - 0.5f) * height * 0.24f;
                        float bottom = height - zigzag + (Hash(seed + i * 7 + 3) - 0.5f) * height * 0.24f;
                        // Here and there the glass has split further.
                        if (Hash(seed + i * 7 + 4) > 0.78f) top += height * (0.25f + 0.3f * Hash(seed + i * 7 + 5));
                        if (Hash(seed + i * 7 + 6) > 0.78f) bottom += height * (0.25f + 0.3f * Hash(seed + i * 7 + 8));
                        float skew = end ? 0f : (Hash(seed + i * 7 + 9) - 0.5f) * pitch * 0.4f;
                        Top[i] = new Point(x + skew, middle + top * open);
                        Bottom[i] = new Point(x - skew, middle - bottom * open);
                    }
                }

                /// <summary>
                /// The two edges, moved outward by <paramref name="lift"/> and by up to <paramref name="shake"/>
                /// more, each point by its own amount for this <paramref name="step"/>; the points stay.
                /// </summary>
                internal void Edges(Path top, Path bottom, float lift, float shake, int step)
                {
                    top.Clear();
                    bottom.Clear();
                    for (int i = 0; i < Count; i++)
                    {
                        float open = _open[i];
                        float up = shake > 0f ? Hash(step * 31 + i * 7) * shake : 0f;
                        float down = shake > 0f ? Hash(step * 31 + i * 7 + 3) * shake : 0f;
                        top.Add(Top[i].X, Top[i].Y + (lift + up) * open);
                        bottom.Add(Bottom[i].X, Bottom[i].Y - (lift + down) * open);
                    }
                }

                /// <summary>
                /// Fractures out of both edges, in order along each so that neighbours can share facets,
                /// fanning toward the ends, and one out of each point. They stop at the bounds.
                /// </summary>
                internal void Crack(int perSide, float shortest, float longest, float pointed, float boundX, float boundY, int seed)
                {
                    Cracks.Clear();
                    var points = new List<Point>();
                    for (int side = 0; side < 4; side++)
                    {
                        int count = side < 2 ? perSide : 1;
                        for (int k = 0; k < count; k++)
                        {
                            int s = seed + side * 1000 + k * 37;
                            Point at;
                            float heading;
                            float length;
                            if (side < 2)
                            {
                                float along = (k + 0.5f + (Hash(s) - 0.5f) * 0.6f) / perSide;
                                int column = 1 + (int)(along * (Count - 2));
                                at = side == 0 ? Top[column] : Bottom[column];
                                float lean = at.X / Length * 1.1f + (Hash(s + 1) - 0.5f) * 0.5f;
                                heading = side == 0 ? PI * 0.5f - lean : -PI * 0.5f + lean;
                                length = shortest + (longest - shortest) * Hash(s + 2);
                            }
                            else
                            {
                                at = side == 2 ? Top[0] : Top[Count - 1];
                                heading = side == 2 ? PI : 0f;
                                length = pointed;
                            }

                            int steps = side < 2 ? 3 : 2;
                            points.Clear();
                            points.Add(at);
                            for (int j = 0; j < steps; j++)
                            {
                                float bend = heading + (Hash(s + j * 5 + 3) - 0.5f) * 1.2f;
                                Point next = at + Point.Polar(bend, length / steps * (0.7f + 0.6f * Hash(s + j * 5 + 4)));
                                if (Math.Abs(next.X) > boundX || Math.Abs(next.Y) > boundY) break;
                                at = next;
                                points.Add(at);
                            }

                            if (points.Count >= 2) Cracks.Add(new Crack(points.ToArray(), side));
                        }
                    }
                }
            }
        }
    }
}
