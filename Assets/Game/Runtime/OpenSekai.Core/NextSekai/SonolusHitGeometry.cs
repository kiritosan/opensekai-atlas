using System;

namespace OpenSekai.NextSekai
{
    /// <summary>
    /// Where the upstream engine puts its hit effects on its default stage, and the projective map from there to
    /// where a level's stage actually puts them. The live's own hit effects are laid out for the default stage; the
    /// map carries them along when a level moves, turns, scales or tilts its stage (StageTransformChange,
    /// StagePivotChange, CameraChange), and is the identity on the default stage.
    /// </summary>
    /// <remarks>
    /// Quads are four corners in Sonolus screen units (y from -1 to 1, x scaled by the aspect ratio), in the engine's
    /// order: bottom left, top left, top right, bottom right, as x1, y1 … x4, y4. The shapes are the engine's at 16:9
    /// (sekai/lib/note.py, connector.py, measured from its spawns); a narrower screen shrinks the whole stage by
    /// <see cref="StageScale"/>. A map is a 3×3 matrix by rows, h[0..8], taking (x, y, 1) to (x', y', w').
    /// </remarks>
    public static class SonolusHitGeometry
    {
        /// <summary>A lane's width at the judgement line, in screen units at 16:9.</summary>
        public const double LANE_WIDTH = 0.2331952;

        /// <summary>The judgement line's height, in screen units at 16:9.</summary>
        public const double JUDGE_Y = -0.582443;

        // The lying hit (Circular): 3.5 lanes wide, 2.1 lanes deep around the line; its centre follows the stage's
        // perspective, nearer the middle at the far edge.
        private const double CIRCULAR_HALF_WIDTH = 1.75;
        private const double CIRCULAR_HALF_DEPTH = 1.05;
        private const double CIRCULAR_NEAR = 1.14618;
        private const double CIRCULAR_FAR = 0.853823;

        // The standing hit (Linear, and a hold's HoldLinear): two lanes wide, two lanes high, leaning out at the top.
        private const double LINEAR_HEIGHT = 2.0;
        private const double LINEAR_TOP = 1.125;

        // A hold tick's or a trace's square (Tick): eight lanes across, centred on the note at the line.
        private const double TICK_HALF = 4.0;

        // A lane's light (Lane): the note's lanes, from below the line up to the stage's far end.
        private const double LANE_BOTTOM_Y = -1.224879;
        private const double LANE_TOP_Y = 0.940852;
        private const double LANE_NEAR = 1.383532;
        private const double LANE_FAR = 0.090606;

        // A tap on an empty lane lights it the stage's way (#LANE_LINEAR): the same lane, on the same lines, but up to
        // the screen's top edge, so narrower at its far end than a note's light.
        private const double EMPTY_LANE_TOP_Y = 1.0;
        private const double EMPTY_LANE_FAR = 0.0552937;

        /// <summary>The engine lays its stage out for 16:9 and shrinks it on narrower screens.</summary>
        public static double StageScale(double aspectRatio) => Math.Min(1.0, aspectRatio / (16.0 / 9.0));

        /// <summary>
        /// The quad the engine gives an effect of <paramref name="kind"/> on its default stage, for a note centred on
        /// <paramref name="lane"/> (lanes from the stage's middle, -6 to 6 at its edges) and, for a lane's light,
        /// <paramref name="width"/> lanes wide. False for a kind without a fixed shape.
        /// </summary>
        public static bool Reference(SonolusParticleKind kind, double lane, double width, double scale, Span<double> quad)
        {
            double unit = LANE_WIDTH * scale, line = JUDGE_Y * scale;
            switch (kind)
            {
                case SonolusParticleKind.Circular:
                {
                    double near = lane * CIRCULAR_NEAR * unit, far = lane * CIRCULAR_FAR * unit;
                    double half = CIRCULAR_HALF_WIDTH * unit, depth = CIRCULAR_HALF_DEPTH * unit;
                    Set(quad, near - half, line - depth, far - half, line + depth, far + half, line + depth, near + half, line - depth);
                    return true;
                }
                case SonolusParticleKind.Linear:
                case SonolusParticleKind.HoldLinear:
                {
                    double bottom = lane * unit, top = lane * LINEAR_TOP * unit, high = line + LINEAR_HEIGHT * unit;
                    Set(quad, bottom - unit, line, top - unit, high, top + unit, high, bottom + unit, line);
                    return true;
                }
                case SonolusParticleKind.Tick:
                {
                    double x = lane * unit, half = TICK_HALF * unit;
                    Set(quad, x - half, line - half, x - half, line + half, x + half, line + half, x + half, line - half);
                    return true;
                }
                case SonolusParticleKind.Lane:
                    LaneLight(lane, width, scale, LANE_TOP_Y, LANE_FAR, quad);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The quad the engine gives a tap on an empty lane on its default stage (a plain Lane effect, the stage's
        /// own), for a light centred on <paramref name="lane"/> and <paramref name="width"/> lanes wide. It lies on the
        /// same lines as a note's light (<see cref="Reference"/>) but reaches the screen's top.
        /// </summary>
        public static void EmptyLaneReference(double lane, double width, double scale, Span<double> quad) =>
            LaneLight(lane, width, scale, EMPTY_LANE_TOP_Y, EMPTY_LANE_FAR, quad);

        private static void LaneLight(double lane, double width, double scale, double topY, double farFactor, Span<double> quad)
        {
            double unit = LANE_WIDTH * scale, near = LANE_NEAR * unit, far = farFactor * unit, half = width * 0.5;
            double bottom = LANE_BOTTOM_Y * scale, top = topY * scale;
            Set(quad, (lane - half) * near, bottom, (lane - half) * far, top, (lane + half) * far, top,
                (lane + half) * near, bottom);
        }

        /// <summary>
        /// The lane an effect's quad is centred on, read as if it were on the default stage: exact there, and a
        /// starting point for the map elsewhere. NaN for a kind without a fixed shape.
        /// </summary>
        public static double LaneOf(SonolusParticleKind kind, ReadOnlySpan<double> quad, double scale)
        {
            double unit = LANE_WIDTH * scale;
            switch (kind)
            {
                case SonolusParticleKind.Circular:
                case SonolusParticleKind.Tick:
                    // Both centres average to the lane: the near and far factors sum to two.
                    return (quad[0] + quad[2] + quad[4] + quad[6]) * 0.25 / unit;
                case SonolusParticleKind.Linear:
                case SonolusParticleKind.HoldLinear:
                    return (quad[0] + quad[6]) * 0.5 / unit;
                case SonolusParticleKind.Lane:
                    return (quad[0] + quad[6]) * 0.5 / (LANE_NEAR * unit);
                default:
                    return double.NaN;
            }
        }

        /// <summary>How many lanes a lane's light covers, read as if it were on the default stage.</summary>
        public static double LaneWidthOf(ReadOnlySpan<double> quad, double scale) =>
            Math.Abs(quad[6] - quad[0]) / (LANE_NEAR * LANE_WIDTH * scale);

        /// <summary>
        /// The projective map taking quad <paramref name="from"/> to quad <paramref name="to"/>, corner to corner,
        /// normalised so h[8] is 1. The identity when <paramref name="from"/> has no area; a quad <paramref name="to"/>
        /// without area gives a map that collapses onto it.
        /// </summary>
        public static void Map(ReadOnlySpan<double> from, ReadOnlySpan<double> to, Span<double> h)
        {
            Span<double> a = stackalloc double[9];
            Span<double> b = stackalloc double[9];
            if (!SquareToQuad(from, a))
            {
                Identity(h);
                return;
            }

            Adjugate(a);
            SquareToQuad(to, b);
            for (int r = 0; r < 3; r++)
            {
                for (int c = 0; c < 3; c++)
                {
                    h[r * 3 + c] = b[r * 3] * a[c] + b[r * 3 + 1] * a[3 + c] + b[r * 3 + 2] * a[6 + c];
                }
            }

            double w = Math.Abs(h[8]);
            if (w >= 1e-12)
            {
                for (int i = 0; i < 9; i++) h[i] /= w;
            }

            // Ensure the mapped quad lies in the positive-w half-space so homogeneous GPU clipping keeps it visible.
            double cx = (from[0] + from[2] + from[4] + from[6]) * 0.25;
            double cy = (from[1] + from[3] + from[5] + from[7]) * 0.25;
            if (h[6] * cx + h[7] * cy + h[8] < 0.0)
            {
                for (int i = 0; i < 9; i++) h[i] = -h[i];
            }
        }

        // Where the stage's lane lines meet, from the lane light's two ends: a lane line's x at height y is the line's x
        // at the judgement line times (VANISH_Y - y) / (VANISH_Y - JUDGE_Y).
        private const double VANISH_Y = 1.092607;

        /// <summary>
        /// The quad whose sides are the stage's lane lines <paramref name="leftLane"/> and <paramref name="rightLane"/>
        /// (lanes from the stage's middle), between the heights <paramref name="y0"/> and <paramref name="y1"/>, on the
        /// default stage.
        /// </summary>
        public static void LaneLineQuad(double leftLane, double rightLane, double y0, double y1, double scale, Span<double> quad)
        {
            double unit = LANE_WIDTH * scale, line = JUDGE_Y * scale, vanish = VANISH_Y * scale;
            double near = (vanish - y0) / (vanish - line), far = (vanish - y1) / (vanish - line);
            Set(quad, leftLane * unit * near, y0, leftLane * unit * far, y1, rightLane * unit * far, y1, rightLane * unit * near, y0);
        }

        /// <summary>
        /// Reads the lane a tap on an empty lane lights and how many lanes wide the light is from the corners the engine
        /// gives it, on the stage's lane lines: each corner's x is a lane line's x at the corner's own height, so the
        /// light may start and end wherever the stage puts it (a stage with its own layout starts it far below the
        /// screen, the default stage just below it).
        /// </summary>
        public static bool ReadLaneLight(ReadOnlySpan<double> quad, double scale, out double lane, out double width)
        {
            double line = JUDGE_Y * scale, vanish = VANISH_Y * scale;
            double unit = LANE_WIDTH * scale * (vanish - quad[1]) / (vanish - line);
            lane = width = double.NaN;
            if (!(Math.Abs(unit) > 1e-9)) return false;
            lane = (quad[0] + quad[6]) * 0.5 / unit;
            width = (quad[6] - quad[0]) / unit;
            return !double.IsNaN(lane) && !double.IsInfinity(lane) && !double.IsNaN(width) && !double.IsInfinity(width);
        }

        /// <summary>
        /// The lane a standing hit quad (<see cref="SonolusParticleKind.Linear"/> or
        /// <see cref="SonolusParticleKind.HoldLinear"/>) leans out for, from the shear between its bottom edge and its
        /// side: invariant under stage rotation, translation, scale and tilt, and equal to the note's lane on the default
        /// stage. NaN when the quad is degenerate.
        /// </summary>
        public static double LinearShearLane(ReadOnlySpan<double> quad)
        {
            double bx = quad[6] - quad[0], by = quad[7] - quad[1];
            double ux = quad[2] - quad[0], uy = quad[3] - quad[1];
            double cross = bx * uy - by * ux;
            if (!(Math.Abs(cross) > 1e-12)) return double.NaN;
            double dot = bx * ux + by * uy;
            // On the default stage, bottom = (2*unit, 0) and side = (lane*(LINEAR_TOP-1)*unit, LINEAR_HEIGHT*unit),
            // so dot / cross = lane * (LINEAR_TOP - 1) / LINEAR_HEIGHT.
            double lane = dot / cross * (LINEAR_HEIGHT / (LINEAR_TOP - 1.0));
            return double.IsNaN(lane) || double.IsInfinity(lane) ? double.NaN : lane;
        }

        /// <summary>
        /// The quad whose sides are the stage's lane lines <paramref name="leftLane"/> and <paramref name="rightLane"/>
        /// (lanes from the stage's middle), from the judgement line up to the note lane light's far end on the default
        /// stage.
        /// </summary>
        public static void LaneLightReferenceFromJudgeLine(double leftLane, double rightLane, double scale, Span<double> quad) =>
            LaneLineQuad(leftLane, rightLane, JUDGE_Y * scale, LANE_TOP_Y * scale, scale, quad);

        /// <summary>
        /// Replaces the bottom corners of a note's lane-light quad with the intersections of its side edges and the
        /// judgement line through (<paramref name="p0x"/>, <paramref name="p0y"/>) and
        /// (<paramref name="p1x"/>, <paramref name="p1y"/>), so a map from
        /// <see cref="LaneLightReferenceFromJudgeLine"/> locks both the judgement line and the lane edges under any stage
        /// tilt or rotation. False when the edges are nearly parallel to the line or the intersections fall outside the
        /// strip.
        /// </summary>
        public static bool ClipLaneQuadToJudgeLine(ReadOnlySpan<double> laneQuad, double p0x, double p0y, double p1x,
            double p1y, Span<double> clipped)
        {
            double dx = p1x - p0x, dy = p1y - p0y;
            if (!(dx * dx + dy * dy > 1e-18)) return false;
            if (!IntersectLine(laneQuad[0], laneQuad[1], laneQuad[2], laneQuad[3], p0x, p0y, dx, dy, out double lx, out double ly, out double lt))
            {
                return false;
            }

            if (!IntersectLine(laneQuad[6], laneQuad[7], laneQuad[4], laneQuad[5], p0x, p0y, dx, dy, out double rx, out double ry, out double rt))
            {
                return false;
            }

            if (lt < -0.5 || lt > 0.95 || rt < -0.5 || rt > 0.95) return false;
            Set(clipped, lx, ly, laneQuad[2], laneQuad[3], laneQuad[4], laneQuad[5], rx, ry);
            return true;
        }

        private static bool IntersectLine(double ax, double ay, double bx, double by, double px, double py, double dx,
            double dy, out double x, out double y, out double t)
        {
            double ex = bx - ax, ey = by - ay;
            double cross = ex * dy - ey * dx;
            x = y = t = double.NaN;
            if (!(Math.Abs(cross) > 1e-12)) return false;
            t = ((px - ax) * dy - (py - ay) * dx) / cross;
            x = ax + t * ex;
            y = ay + t * ey;
            return !double.IsNaN(x) && !double.IsInfinity(x) && !double.IsNaN(y) && !double.IsInfinity(y);
        }

        /// <summary>The map <paramref name="a"/> after <paramref name="b"/>: <paramref name="b"/> applies first.</summary>
        public static void Multiply(ReadOnlySpan<double> a, ReadOnlySpan<double> b, Span<double> result)
        {
            Span<double> product = stackalloc double[9];
            for (int r = 0; r < 3; r++)
            {
                for (int c = 0; c < 3; c++)
                {
                    product[r * 3 + c] = a[r * 3] * b[c] + a[r * 3 + 1] * b[3 + c] + a[r * 3 + 2] * b[6 + c];
                }
            }

            double w = Math.Abs(product[8]);
            for (int i = 0; i < 9; i++) result[i] = w < 1e-12 ? product[i] : product[i] / w;
        }

        /// <summary>The identity map.</summary>
        public static void Identity(Span<double> h)
        {
            h.Clear();
            h[0] = h[4] = h[8] = 1.0;
        }

        /// <summary>Where <paramref name="h"/> takes the point (x, y).</summary>
        public static (double X, double Y) Apply(ReadOnlySpan<double> h, double x, double y)
        {
            double w = h[6] * x + h[7] * y + h[8];
            return ((h[0] * x + h[1] * y + h[2]) / w, (h[3] * x + h[4] * y + h[5]) / w);
        }

        private static void Set(Span<double> quad, double x1, double y1, double x2, double y2, double x3, double y3,
            double x4, double y4)
        {
            quad[0] = x1;
            quad[1] = y1;
            quad[2] = x2;
            quad[3] = y2;
            quad[4] = x3;
            quad[5] = y3;
            quad[6] = x4;
            quad[7] = y4;
        }

        // The map from the unit square, (0,0) (1,0) (1,1) (0,1), to the quad's corners in order (Heckbert, 1989).
        // False when the quad has no area.
        private static bool SquareToQuad(ReadOnlySpan<double> q, Span<double> m)
        {
            double x0 = q[0], y0 = q[1], x1 = q[2], y1 = q[3], x2 = q[4], y2 = q[5], x3 = q[6], y3 = q[7];
            double sx = x0 - x1 + x2 - x3, sy = y0 - y1 + y2 - y3;
            double dx1 = x1 - x2, dx2 = x3 - x2, dy1 = y1 - y2, dy2 = y3 - y2;
            double den = dx1 * dy2 - dx2 * dy1;
            double g = 0.0, k = 0.0;
            if (Math.Abs(den) > 1e-12 && (Math.Abs(sx) > 1e-12 || Math.Abs(sy) > 1e-12))
            {
                g = (sx * dy2 - dx2 * sy) / den;
                k = (dx1 * sy - sx * dy1) / den;
            }

            m[0] = x1 - x0 + g * x1;
            m[1] = x3 - x0 + k * x3;
            m[2] = x0;
            m[3] = y1 - y0 + g * y1;
            m[4] = y3 - y0 + k * y3;
            m[5] = y0;
            m[6] = g;
            m[7] = k;
            m[8] = 1.0;
            double det = m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);
            return Math.Abs(det) > 1e-12;
        }

        // The adjugate, in place: the inverse up to scale, which a projective map does not care about.
        private static void Adjugate(Span<double> m)
        {
            double a = m[0], b = m[1], c = m[2], d = m[3], e = m[4], f = m[5], g = m[6], h = m[7], i = m[8];
            m[0] = e * i - f * h;
            m[1] = c * h - b * i;
            m[2] = b * f - c * e;
            m[3] = f * g - d * i;
            m[4] = a * i - c * g;
            m[5] = c * d - a * f;
            m[6] = d * h - e * g;
            m[7] = b * g - a * h;
            m[8] = a * e - b * d;
        }
    }
}
