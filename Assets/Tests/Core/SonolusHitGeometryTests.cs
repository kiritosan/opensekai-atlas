using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using OpenSekai.NextSekai;

namespace OpenSekai.Tests.Core
{
    /// <summary>
    /// <see cref="SonolusHitGeometry"/> knows where the upstream engine puts its hit effects on its default stage: for
    /// a level without a stage, at 16:9 and narrower or wider screens, every hit's quad is the reference shape at the
    /// lane read back from it, so the map from one to the other is the identity; so is a tap's light on an empty lane,
    /// in its own shape. The map takes any quad's corners to another's.
    /// </summary>
    public class SonolusHitGeometryTests
    {
        private const string ENGINE_DIRECTORY = "Assets/Game/Resources/NextSekai";
        private const double DELTA_TIME = 1.0 / 60.0;
        private const double TOLERANCE = 1e-4;

        private static SonolusEngine _engine;

        [OneTimeSetUp]
        public void LoadEngine()
        {
            if (_engine != null) return;
            using (var play = File.OpenRead(Path.Combine(ENGINE_DIRECTORY, "EnginePlay.bytes")))
            using (var configuration = File.OpenRead(Path.Combine(ENGINE_DIRECTORY, "EngineConfiguration.bytes")))
            {
                _engine = SonolusEngine.Load(play, configuration,
                    File.ReadAllBytes(Path.Combine(ENGINE_DIRECTORY, "EngineRom.bytes")));
            }
        }

        [TestCase(16.0 / 9.0, -1.2249)]
        [TestCase(16.0 / 9.0, -2.4812)]
        [TestCase(4.0 / 3.0, -2.4812)]
        public void ALaneLightIsReadBackWhereverItsQuadStartsAndEnds(double aspectRatio, double bottom)
        {
            double scale = SonolusHitGeometry.StageScale(aspectRatio);
            var quad = new double[8];
            SonolusHitGeometry.LaneLineQuad(-2.5, -1.5, bottom * scale, scale, scale, quad);

            Assert.That(SonolusHitGeometry.ReadLaneLight(quad, scale, out double lane, out double width), Is.True);
            Assert.That(lane, Is.EqualTo(-2.0).Within(TOLERANCE));
            Assert.That(width, Is.EqualTo(1.0).Within(TOLERANCE));
        }

        [Test]
        public void ADegenerateLaneLightIsNotRead()
        {
            var quad = new double[8];
            double vanish = 1.092607;
            quad[1] = vanish;
            Assert.That(SonolusHitGeometry.ReadLaneLight(quad, 1.0, out _, out _), Is.False);
        }

        [TestCase(16.0 / 9.0)]
        [TestCase(4.0 / 3.0)]
        [TestCase(21.0 / 9.0)]
        public void TheDefaultStagesHitsAreTheReferenceShapes(double aspectRatio)
        {
            var host = new Host(_engine, SonolusHitGeometry.StageScale(aspectRatio));
            var runtime = new SonolusPlayRuntime(_engine, DefaultStageLevel().PlayableBy(_engine), host, aspectRatio,
                new Dictionary<string, double>());
            runtime.Prepare();
            var autoplay = new SonolusAutoplay(runtime);
            for (int n = 0; n * DELTA_TIME < 14.0; n++)
            {
                double time = n * DELTA_TIME;
                runtime.Step(time, DELTA_TIME, autoplay.Touches(time, DELTA_TIME));
            }

            foreach (SonolusParticleKind kind in new[]
                     {
                         SonolusParticleKind.Circular, SonolusParticleKind.Linear, SonolusParticleKind.Tick,
                         SonolusParticleKind.HoldLinear, SonolusParticleKind.Lane,
                     })
            {
                Assert.That(host.Checked.TryGetValue(kind, out int count) ? count : 0, Is.GreaterThan(0), kind.ToString());
            }

            Assert.That(host.Lanes, Is.SupersetOf(new[] { -3, 2, 0, -4, 4, 1, -2, 3 }), "the notes' lanes, read back");
        }

        [TestCase(16.0 / 9.0)]
        [TestCase(4.0 / 3.0)]
        [TestCase(21.0 / 9.0)]
        public void ATapOnAnEmptyLaneLightsTheEmptyLaneReferenceShape(double aspectRatio)
        {
            double scale = SonolusHitGeometry.StageScale(aspectRatio);
            var host = new Host(_engine, scale);
            var runtime = new SonolusPlayRuntime(_engine, DefaultStageLevel().PlayableBy(_engine), host, aspectRatio,
                new Dictionary<string, double>());
            runtime.Prepare();
            double unit = SonolusHitGeometry.LANE_WIDTH * scale, line = SonolusHitGeometry.JUDGE_Y * scale;
            var touches = new SonolusTouch[1];
            // Before the first note, a tap on the middle of each lane in turn, every fourth frame.
            for (int n = 0; n < 60; n++)
            {
                double time = -2.0 + n * DELTA_TIME;
                int lane = (n - 6) / 4;
                bool tap = n >= 6 && (n - 6) % 4 == 0 && lane < 12;
                if (tap)
                {
                    double x = (lane - 5.5) * unit;
                    touches[0] = new SonolusTouch
                    {
                        Id = lane + 1, Started = true, Ended = true, Time = time, StartTime = time, X = x, Y = line,
                        StartX = x, StartY = line,
                    };
                }

                runtime.Step(time, DELTA_TIME, tap ? touches : ReadOnlySpan<SonolusTouch>.Empty);
            }

            Assert.That(host.EmptyLanes, Is.EquivalentTo(new[] { -5.5, -4.5, -3.5, -2.5, -1.5, -0.5, 0.5, 1.5, 2.5, 3.5, 4.5, 5.5 }));
        }

        [Test]
        public void AMapTakesOneQuadsCornersToAnothers()
        {
            var random = new Random(7);
            Span<double> from = stackalloc double[8];
            Span<double> to = stackalloc double[8];
            Span<double> map = stackalloc double[9];
            for (int round = 0; round < 50; round++)
            {
                Quad(random, from);
                Quad(random, to);
                SonolusHitGeometry.Map(from, to, map);
                for (int corner = 0; corner < 4; corner++)
                {
                    var (x, y) = SonolusHitGeometry.Apply(map, from[corner * 2], from[corner * 2 + 1]);
                    Assert.That(x, Is.EqualTo(to[corner * 2]).Within(1e-9));
                    Assert.That(y, Is.EqualTo(to[corner * 2 + 1]).Within(1e-9));
                }

                SonolusHitGeometry.Map(from, from, map);
                AssertIdentity(map, 1e-9);
            }
        }

        [Test]
        public void AQuadWithoutAreaMapsNothing()
        {
            Span<double> flat = stackalloc double[] { 0, 0, 0, 0, 1, 1, 1, 1 };
            Span<double> square = stackalloc double[] { 0, 0, 0, 1, 1, 1, 1, 0 };
            Span<double> map = stackalloc double[9];
            SonolusHitGeometry.Map(flat, square, map);
            AssertIdentity(map, 0);
        }

        [TestCase(-4.5, 0.0, 1.0)]
        [TestCase(-4.0, 90.0, 0.8145)]
        [TestCase(4.0, 180.0, 1.0)]
        [TestCase(2.5, 270.0, 1.2)]
        [TestCase(-3.0, 45.0, 0.7)]
        public void LinearShearLaneMatchesTrueLaneUnderRotationAndScale(double trueLane, double degrees, double zoom)
        {
            double scale = 1.0;
            Span<double> reference = stackalloc double[8];
            Span<double> rotated = stackalloc double[8];
            Span<double> map = stackalloc double[9];
            SonolusHitGeometry.Reference(SonolusParticleKind.Linear, trueLane, 0.0, scale, reference);
            TransformQuad(reference, degrees, zoom, 0.3, -0.2, rotated);

            double recovered = SonolusHitGeometry.LinearShearLane(rotated);
            Assert.That(recovered, Is.EqualTo(trueLane).Within(1e-6));

            // With the true lane, the standing map is a pure similarity transform (zero shear), so a vertical line on
            // the default stage rotates by exactly the stage's angle.
            SonolusHitGeometry.Map(reference, rotated, map);
            double x = trueLane * SonolusHitGeometry.LANE_WIDTH;
            double y0 = SonolusHitGeometry.JUDGE_Y, y1 = y0 + 2.0 * SonolusHitGeometry.LANE_WIDTH;
            var p0 = SonolusHitGeometry.Apply(map, x, y0);
            var p1 = SonolusHitGeometry.Apply(map, x, y1);
            double radians = degrees * Math.PI / 180.0;
            double expectedDx = -Math.Sin(radians), expectedDy = Math.Cos(radians);
            double dx = p1.X - p0.X, dy = p1.Y - p0.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            Assert.That(dx / len, Is.EqualTo(expectedDx).Within(1e-6));
            Assert.That(dy / len, Is.EqualTo(expectedDy).Within(1e-6));
        }

        [TestCase(0.0)]
        [TestCase(90.0)]
        [TestCase(180.0)]
        public void NoteLaneMapMatchesTiltedAndRotatedStageEdges(double degrees)
        {
            // ENDYMION opening (stageTilt = 0.6, lane = -4, size = 1): top y = 1.412 exceeds default VANISH_Y (1.0926).
            Span<double> baseLane = stackalloc double[] { -1.783, -2.5776, -0.1168, 1.412, -0.0701, 1.412, -1.0698, -2.5776 };
            Span<double> baseLinear = stackalloc double[] { -0.9497, -0.582443, -1.0447, -0.2026, -0.6648, -0.2026, -0.5698, -0.582443 };
            Span<double> laneQuad = stackalloc double[8];
            Span<double> linearQuad = stackalloc double[8];
            TransformQuad(baseLane, degrees, 1.0, 0.0, 0.0, laneQuad);
            TransformQuad(baseLinear, degrees, 1.0, 0.0, 0.0, linearQuad);

            Span<double> clipped = stackalloc double[8];
            Span<double> reference = stackalloc double[8];
            Span<double> map = stackalloc double[9];
            Assert.That(SonolusHitGeometry.ClipLaneQuadToJudgeLine(laneQuad, linearQuad[0], linearQuad[1], linearQuad[6], linearQuad[7], clipped), Is.True);
            SonolusHitGeometry.LaneLightReferenceFromJudgeLine(-5.0, -3.0, 1.0, reference);
            SonolusHitGeometry.Map(reference, clipped, map);

            // Both judge-line corners and far-end corners land on the tilted/rotated stage's edges.
            for (int corner = 0; corner < 4; corner++)
            {
                var (x, y) = SonolusHitGeometry.Apply(map, reference[corner * 2], reference[corner * 2 + 1]);
                Assert.That(x, Is.EqualTo(clipped[corner * 2]).Within(1e-6));
                Assert.That(y, Is.EqualTo(clipped[corner * 2 + 1]).Within(1e-6));
            }
        }

        [TestCase(0.0)]
        [TestCase(90.0)]
        [TestCase(180.0)]
        public void EmptyLaneMapStaysInFrontOfVanishingLineWhenStageTiltsOrRotates(double degrees)
        {
            // ENDYMION opening empty tap (stageTilt = 0.6): top y = 1.5989 exceeds default VANISH_Y (1.0926).
            Span<double> baseEmpty = stackalloc double[] { 0.0, -2.5776, 0.0, 1.5989, 0.0077, 1.5989, 0.3566, -2.5776 };
            Span<double> emptyQuad = stackalloc double[8];
            TransformQuad(baseEmpty, degrees, 1.0, 0.0, 0.0, emptyQuad);

            Span<double> reference = stackalloc double[8];
            Span<double> map = stackalloc double[9];
            SonolusHitGeometry.EmptyLaneReference(0.5, 1.0, 1.0, reference);
            SonolusHitGeometry.Map(reference, emptyQuad, map);

            for (int corner = 0; corner < 4; corner++)
            {
                var (x, y) = SonolusHitGeometry.Apply(map, reference[corner * 2], reference[corner * 2 + 1]);
                Assert.That(x, Is.EqualTo(emptyQuad[corner * 2]).Within(1e-6));
                Assert.That(y, Is.EqualTo(emptyQuad[corner * 2 + 1]).Within(1e-6));
            }

            // Midpoint of the default lane stays strictly inside the screen-space strip with positive projective w.
            double midX = (reference[0] + reference[2] + reference[4] + reference[6]) * 0.25;
            double midY = (reference[1] + reference[3] + reference[5] + reference[7]) * 0.25;
            double w = map[6] * midX + map[7] * midY + map[8];
            Assert.That(w, Is.GreaterThan(0.1));
        }

        [TestCase(0.0)]
        [TestCase(90.0)]
        [TestCase(180.0)]
        [TestCase(270.0)]
        public void MapKeepsPositiveHomogeneousWAcrossMappedCorners(double degrees)
        {
            Span<double> reference = stackalloc double[8];
            Span<double> target = stackalloc double[8];
            Span<double> map = stackalloc double[9];
            Span<double> composed = stackalloc double[9];
            Span<double> fit = stackalloc double[9];
            SonolusHitGeometry.Identity(fit);
            SonolusHitGeometry.LaneLightReferenceFromJudgeLine(-4.0, -1.0, 1.0, reference);
            // Stronger perspective convergence than the default stage (as in ENDYMION's stageTilt and tilted lanes).
            Span<double> tilted = stackalloc double[8]
            {
                -0.9328, -0.5824,
                -0.1954, 0.8587,
                -0.0651, 0.8587,
                -0.2332, -0.5824,
            };
            TransformQuad(tilted, degrees, 1.0, 0.35, -0.25, target);

            SonolusHitGeometry.Map(reference, target, map);
            SonolusHitGeometry.Multiply(map, fit, composed);

            for (int corner = 0; corner < 4; corner++)
            {
                double x = reference[corner * 2], y = reference[corner * 2 + 1];
                Assert.That(map[6] * x + map[7] * y + map[8], Is.GreaterThan(0.0), $"map corner {corner}");
                Assert.That(composed[6] * x + composed[7] * y + composed[8], Is.GreaterThan(0.0), $"composed corner {corner}");
            }
        }

        private static void TransformQuad(ReadOnlySpan<double> src, double degrees, double zoom, double tx, double ty, Span<double> dst)
        {
            double radians = degrees * Math.PI / 180.0;
            double c = Math.Cos(radians), s = Math.Sin(radians);
            for (int i = 0; i < 8; i += 2)
            {
                double x = src[i] * zoom, y = src[i + 1] * zoom;
                dst[i] = c * x - s * y + tx;
                dst[i + 1] = s * x + c * y + ty;
            }
        }

        // A convex quad, corners in order around it, as the engine gives them.
        private static void Quad(Random random, Span<double> quad)
        {
            double cx = random.NextDouble() * 2 - 1, cy = random.NextDouble() * 2 - 1;
            for (int corner = 0; corner < 4; corner++)
            {
                double angle = Math.PI * (1.25 - corner * 0.5) + (random.NextDouble() - 0.5) * 0.6;
                double radius = 0.2 + random.NextDouble();
                quad[corner * 2] = cx + Math.Cos(angle) * radius;
                quad[corner * 2 + 1] = cy + Math.Sin(angle) * radius;
            }
        }

        private static void AssertIdentity(ReadOnlySpan<double> map, double tolerance)
        {
            for (int i = 0; i < 9; i++)
            {
                Assert.That(map[i], Is.EqualTo(i % 4 == 0 ? 1.0 : 0.0).Within(tolerance), $"h[{i}]");
            }
        }

        // Taps, a critical tap, a flick, two narrow taps at the edges, a hold, a tick, a trace and a turned critical flick.
        private static SonolusLevel DefaultStageLevel()
        {
            var entities = new JArray
            {
                Entity("init", "Initialization", Value("revision", 2), Value("initialLife", 1000), Value("firstCamera", 0)),
                Entity("tg", "#TIMESCALE_GROUP", Ref("first", "tc"), Value("forceNoteSpeed", 0)),
                Entity("tc", "#TIMESCALE_CHANGE", Value("#BEAT", 0), Value("#TIMESCALE", 1), Value("#TIMESCALE_SKIP", 0),
                    Ref("#TIMESCALE_GROUP", "tg"), Value("#TIMESCALE_EASE", 0), Value("transitionStyle", 0),
                    Value("hideNotes", 0), Value("next", 0)),
                Entity("bpm", "#BPM_CHANGE", Value("#BEAT", 0), Value("#BPM", 120)),
                Note("t1", "NormalTapNote", 8, -3, 1.5),
                Note("t2", "CriticalTapNote", 10, 2, 1.5),
                Note("f1", "NormalFlickNote", 12, 0, 2),
                Note("t3", "NormalTapNote", 14, -4.5, 1),
                Note("t4", "NormalTapNote", 14, 4.5, 1),
                Note("h", "NormalHeadTapNote", 16, 1, 3, separator: 1, segmentKind: 1, activeHead: "h", next: "ht"),
                Note("ht", "NormalTailReleaseNote", 20, 1, 3, separator: 1, activeHead: "h"),
                Entity("c", "Connector", Ref("head", "h"), Ref("tail", "ht"), Ref("segmentHead", "h"),
                    Ref("segmentTail", "ht"), Ref("activeHead", "h"), Ref("activeTail", "ht")),
                Note("k", "NormalTickNote", 22, 2, 1),
                Note("tr", "NormalTraceNote", 23, -2, 1),
                Note("cf", "CriticalFlickNote", 24, 3, 1.5, direction: 1),
            };
            return SonolusLevel.Parse(new JObject { ["bgmOffset"] = 0.0, ["entities"] = entities });
        }

        private static JObject Note(string name, string archetype, double beat, double lane, double size,
            int direction = 0, int separator = 0, int segmentKind = 0, string activeHead = null, string next = null)
        {
            return Entity(name, archetype, Ref("#TIMESCALE_GROUP", "tg"), Value("#BEAT", beat), Value("lane", lane),
                Value("size", size), Value("elevation", 0), Value("direction", direction), Value("style", 0),
                activeHead != null ? Ref("activeHead", activeHead) : Value("activeHead", 0), Value("isAttached", 0),
                Value("connectorEase", 1), Value("isSeparator", separator), Value("segmentKind", segmentKind),
                Value("segmentAlpha", 1), Value("segmentLayer", 0), Value("segmentThroughJudgeLine", 0),
                Value("segmentPresentation", 0), Value("attachHead", 0), Value("attachTail", 0),
                next != null ? Ref("next", next) : Value("next", 0), Value("prev", 0), Value("effectKind", 0));
        }

        private static JObject Entity(string name, string archetype, params JObject[] data) =>
            new JObject { ["name"] = name, ["archetype"] = archetype, ["data"] = new JArray(data) };

        private static JObject Value(string name, double value) => new JObject { ["name"] = name, ["value"] = value };

        private static JObject Ref(string name, string entity) => new JObject { ["name"] = name, ["ref"] = entity };

        private sealed class Host : NullSonolusPlayHost
        {
            private readonly SonolusParticleKind[] _kinds;
            private readonly bool[] _plain;
            private readonly double _scale;
            private readonly double[] _quad = new double[8];
            private readonly double[] _reference = new double[8];
            private readonly double[] _map = new double[9];
            private int _handle = 1;

            internal Host(SonolusEngine engine, double scale)
            {
                _scale = scale;
                _kinds = new SonolusParticleKind[engine.ParticleEffectNames.Count];
                _plain = new bool[_kinds.Length];
                for (int i = 0; i < _kinds.Length; i++)
                {
                    SonolusParticleStyle style = SonolusParticleStyle.For(engine.ParticleEffectNames[i]);
                    _kinds[i] = style.Kind;
                    _plain[i] = style.Plain;
                }
            }

            internal readonly Dictionary<SonolusParticleKind, int> Checked = new Dictionary<SonolusParticleKind, int>();
            internal readonly HashSet<int> Lanes = new HashSet<int>();

            /// <summary>The lanes empty taps lit, read back from their lights.</summary>
            internal readonly List<double> EmptyLanes = new List<double>();

            // The engine asks after effects the skin may not have, ids past its list included.
            public override bool HasParticleEffect(int effectId) =>
                effectId >= 0 && effectId < _kinds.Length && _kinds[effectId] != SonolusParticleKind.None;

            public override int SpawnParticleEffect(int effectId, double x1, double y1, double x2, double y2, double x3,
                double y3, double x4, double y4, double duration, bool loop)
            {
                bool empty = _kinds[effectId] == SonolusParticleKind.Lane && _plain[effectId];
                Check(_kinds[effectId], false, x1, y1, x2, y2, x3, y3, x4, y4, empty);
                return _handle++;
            }

            public override void MoveParticleEffect(int handle, double x1, double y1, double x2, double y2, double x3,
                double y3, double x4, double y4) =>
                Check(SonolusParticleKind.HoldLinear, true, x1, y1, x2, y2, x3, y3, x4, y4);

            private void Check(SonolusParticleKind kind, bool moved, double x1, double y1, double x2, double y2, double x3, double y3,
                double x4, double y4, bool empty = false)
            {
                _quad[0] = x1;
                _quad[1] = y1;
                _quad[2] = x2;
                _quad[3] = y2;
                _quad[4] = x3;
                _quad[5] = y3;
                _quad[6] = x4;
                _quad[7] = y4;
                double lane = SonolusHitGeometry.LaneOf(kind, _quad, _scale);
                double width = kind == SonolusParticleKind.Lane ? SonolusHitGeometry.LaneWidthOf(_quad, _scale) : 0.0;
                if (empty) SonolusHitGeometry.EmptyLaneReference(lane, width, _scale, _reference);
                else if (!SonolusHitGeometry.Reference(kind, lane, width, _scale, _reference)) return;
                // A hold moves its lying glow (HoldCircular) too, which has no reference shape: only the standing one.
                if (moved && Math.Abs(_reference[1] - y1) > TOLERANCE) return;
                for (int i = 0; i < 8; i++)
                {
                    Assert.That(_reference[i], Is.EqualTo(_quad[i]).Within(TOLERANCE), $"{kind} at lane {lane:0.###}, [{i}]");
                }

                SonolusHitGeometry.Map(_reference, _quad, _map);
                AssertIdentity(_map, TOLERANCE * 10);
                if (empty)
                {
                    EmptyLanes.Add(Math.Round(lane * 2) / 2);
                    return;
                }

                Checked[kind] = Checked.TryGetValue(kind, out int count) ? count + 1 : 1;
                if (kind is SonolusParticleKind.Circular or SonolusParticleKind.Tick) Lanes.Add((int)Math.Round(lane * 2) / 2);
            }
        }
    }
}
