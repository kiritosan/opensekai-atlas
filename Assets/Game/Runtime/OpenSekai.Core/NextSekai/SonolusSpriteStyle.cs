using System;

namespace OpenSekai.NextSekai
{
    /// <summary>How the renderer places a sprite's texture on the quad the engine gives.</summary>
    public enum SonolusSpriteKind
    {
        /// <summary>The skin does not have this sprite; the engine falls back to another or draws nothing.</summary>
        None,

        /// <summary>The texture rectangle goes where <see cref="SonolusSpriteStyle.U0"/>..V1 say, in the quad's own frame.</summary>
        Plain,

        /// <summary>
        /// One of the three slices of a note body. The engine draws left, middle and right in a row; the renderer
        /// cuts the whole body again at this skin's end width (<see cref="SonolusSkinGeometry.Reslice"/>).
        /// </summary>
        BodyLeft,
        BodyMiddle,
        BodyRight,

        /// <summary>
        /// A piece of the stage that runs down it (the lane background, a divider, a border): the texture's rows are
        /// depths (<see cref="NextSekaiSkinLayout.STAGE_DEPTH"/>) and the renderer cuts the quad in strips so each row
        /// lands where the engine's perspective puts that depth. U0..U1 place the texture across the quad.
        /// </summary>
        Floor,

        /// <summary>
        /// The judgement line: the texture's ends keep their shape at the quad's height and the middle stretches
        /// (<see cref="SonolusQuadBatch"/>, <see cref="NextSekaiSkinLayout.BAR_CAP"/>).
        /// </summary>
        Bar,

        /// <summary>The skin has the sprite and draws nothing for it, because another sprite's art already shows it.</summary>
        Hidden,
    }

    /// <summary>
    /// How one upstream skin sprite is drawn: a rectangle of the skin atlas (<see cref="NextSekaiSkinLayout"/>), where that
    /// rectangle sits in the quad's frame, and a tint (straight alpha). The quad's frame runs u from its left edge (bl-br
    /// at 0 and 1) and v from its bottom edge (bl-tl at 0 and 1); values outside 0..1 reach past the quad, as a Sonolus
    /// skin's sprite transform does, so glows and arrow tails can be larger than what the engine lays out.
    /// </summary>
    public readonly struct SonolusSpriteStyle
    {
        public SonolusSpriteKind Kind { get; }

        /// <summary>The atlas region (<see cref="NextSekaiSkinLayout.RegionAt"/>).</summary>
        public int Region { get; }

        /// <summary>The rectangle of the region drawn, in pixels from its top-left corner.</summary>
        public float X0 { get; }
        public float Y0 { get; }
        public float X1 { get; }
        public float Y1 { get; }

        /// <summary>Where the rectangle's left (X0) and right (X1) edges go along u; U0 above U1 mirrors it.</summary>
        public float U0 { get; }
        public float U1 { get; }

        /// <summary>Where the rectangle's bottom (Y1) and top (Y0) edges go along v; V0 above V1 flips it.</summary>
        public float V0 { get; }
        public float V1 { get; }

        /// <summary>For note bodies: the slim kind, whose slices upstream are half as wide.</summary>
        public bool Slim { get; }

        public float R { get; }
        public float G { get; }
        public float B { get; }
        public float A { get; }

        /// <summary>
        /// Whether the shader replaces the texture's hue from its luminance using <see cref="R"/>..<see cref="B"/>
        /// (matching <c>NextRushPalette.cginc</c>) instead of multiplying the texture by the colour.
        /// </summary>
        public bool Recolor { get; }

        public SonolusSpriteStyle(SonolusSpriteKind kind, int region, float x0, float y0, float x1, float y1, float u0, float u1,
            float v0, float v1, bool slim, float r, float g, float b, float a, bool recolor = false)
        {
            Kind = kind;
            Region = region;
            X0 = x0;
            Y0 = y0;
            X1 = x1;
            Y1 = y1;
            U0 = u0;
            U1 = u1;
            V0 = v0;
            V1 = v1;
            Slim = slim;
            R = r;
            G = g;
            B = b;
            A = a;
            Recolor = recolor;
        }

        public bool IsDrawn => Kind != SonolusSpriteKind.None;

        public bool IsBody => Kind == SonolusSpriteKind.BodyLeft || Kind == SonolusSpriteKind.BodyMiddle || Kind == SonolusSpriteKind.BodyRight;

        public static readonly SonolusSpriteStyle Missing = default;

        public static readonly SonolusSpriteStyle Hidden =
            new SonolusSpriteStyle(SonolusSpriteKind.Hidden, 0, 0, 0, 0, 0, 0, 0, 0, 0, false, 0, 0, 0, 0);

        public SonolusSpriteStyle WithTint(float[] color, float alpha) =>
            new SonolusSpriteStyle(Kind, Region, X0, Y0, X1, Y1, U0, U1, V0, V1, Slim, color[0], color[1], color[2], alpha, false);

        public SonolusSpriteStyle WithRecolor(float[] color, float alpha) =>
            new SonolusSpriteStyle(Kind, Region, X0, Y0, X1, Y1, U0, U1, V0, V1, Slim, color[0], color[1], color[2], alpha, true);

        /// <summary>
        /// Maps an upstream sprite name (the Next SEKAI extended skin, "Sekai Critical Flick Note Left") to this
        /// skin. Notes, arrows, nodes and hold ribbons use the note skin's own art, the stage and the judgement line
        /// the live view's lane art laid flat; guides and lane effects are white shapes tinted with the interface's colours. Preview-mode sprites,
        /// the standard Sonolus fallbacks and anything unrecognised are reported missing, so the engine picks the
        /// extended sprite or draws nothing.
        /// </summary>
        public static SonolusSpriteStyle For(string name) => SonolusSkinMap.For(name);
    }

    /// <summary>Where the renderer puts a sprite's corners: the quad's frame, extended past the quad where the style says.</summary>
    public static class SonolusSkinGeometry
    {
        /// <summary>
        /// Lanes one end of a note body covers in this skin: notes.png's ends run 45 px from the body's edge
        /// (x 55 to 100) at the live view's 108 px per unit and 1.19 units per lane.
        /// </summary>
        public const double BODY_END_LANES = 45.0 / 108.0 / 1.19;

        /// <summary>How wide upstream cuts each end of a body (NOTE_EDGE_W and NOTE_SLIM_EDGE_W in sekai/lib/layout.py).</summary>
        public const double UPSTREAM_END_LANES = 0.25;
        public const double UPSTREAM_SLIM_END_LANES = 0.125;

        /// <summary>
        /// A point of the quad (bl, tl, tr, br) at (u, v), bilinear and linear past the edges, which is what a Sonolus
        /// skin transform computes too.
        /// </summary>
        public static void At(ReadOnlySpan<double> quad, double u, double v, out double x, out double y)
        {
            double bl = (1 - u) * (1 - v), br = u * (1 - v), tl = (1 - u) * v, tr = u * v;
            x = bl * quad[0] + tl * quad[2] + tr * quad[4] + br * quad[6];
            y = bl * quad[1] + tl * quad[3] + tr * quad[5] + br * quad[7];
        }

        /// <summary>The corners (bl, tl, tr, br) of the style's rectangle on the quad.</summary>
        public static void Place(ReadOnlySpan<double> quad, in SonolusSpriteStyle style, Span<double> corners)
        {
            At(quad, style.U0, style.V0, out corners[0], out corners[1]);
            At(quad, style.U0, style.V1, out corners[2], out corners[3]);
            At(quad, style.U1, style.V1, out corners[4], out corners[5]);
            At(quad, style.U1, style.V0, out corners[6], out corners[7]);
        }

        /// <summary>
        /// Cuts a note body the engine drew as three slices again at this skin's end width. The engine cuts its
        /// ends at a quarter lane (an eighth for slim notes), narrower than the ends of notes.png, which carry the
        /// marks; squeezing them would distort the marks. The body's outline is the left slice's left edge and the
        /// right slice's right edge; the left slice's share of the bottom edge tells how many lanes wide the body is.
        /// Writes the three new slices (bl, tl, tr, br each) and how much of an end's texture each end keeps (1 for
        /// a body at least two ends wide, less for a narrower one).
        /// </summary>
        public static void Reslice(ReadOnlySpan<double> left, ReadOnlySpan<double> right, bool slim, Span<double> slices,
            out double endShare)
        {
            double width = Distance(left[0], left[1], right[6], right[7]);
            double leftWidth = Distance(left[0], left[1], left[6], left[7]);
            double upstreamEnd = slim ? UPSTREAM_SLIM_END_LANES : UPSTREAM_END_LANES;

            // The upstream end is min(end, half the body); a narrower body tells us nothing more than "at most two ends".
            double share = width > 1e-9 ? leftWidth / width : 0.5;
            double lanes = share < 0.5 - 1e-6 ? upstreamEnd / share : 2 * upstreamEnd;
            double end = BODY_END_LANES / lanes;
            double cut = Math.Min(0.5, end);
            endShare = Math.Min(1.0, cut / end);

            Span<double> quad = stackalloc double[8];
            quad[0] = left[0];
            quad[1] = left[1];
            quad[2] = left[2];
            quad[3] = left[3];
            quad[4] = right[4];
            quad[5] = right[5];
            quad[6] = right[6];
            quad[7] = right[7];
            Slice(quad, 0, cut, slices.Slice(0, 8));
            Slice(quad, cut, 1 - cut, slices.Slice(8, 8));
            Slice(quad, 1 - cut, 1, slices.Slice(16, 8));
        }

        /// <summary>
        /// The part of a note cell that one resliced slice shows (0 left, 1 middle, 2 right) and where its edges go
        /// along u. The ends show the body's edge (x 55 or 299) and as much of the end as <paramref name="endShare"/>
        /// keeps, with the glow outside the edge reaching past the slice; the middle shows x 100 to 254, which
        /// notes.png keeps the same at every x.
        /// </summary>
        public static void BodySlice(int part, double endShare, out float x0, out float x1, out float u0, out float u1)
        {
            float end = (float)(SonolusSkinMap.BODY_END * endShare);
            float glow = SonolusSkinMap.BODY_GLOW / end;
            switch (part)
            {
                case 0:
                    x0 = SonolusSkinMap.BODY_LEFT - SonolusSkinMap.BODY_GLOW;
                    x1 = SonolusSkinMap.BODY_LEFT + end;
                    u0 = -glow;
                    u1 = 1;
                    return;
                case 1:
                    x0 = SonolusSkinMap.BODY_LEFT + SonolusSkinMap.BODY_END;
                    x1 = SonolusSkinMap.BODY_RIGHT - SonolusSkinMap.BODY_END;
                    u0 = 0;
                    u1 = 1;
                    return;
                default:
                    x0 = SonolusSkinMap.BODY_RIGHT - end;
                    x1 = SonolusSkinMap.BODY_RIGHT + SonolusSkinMap.BODY_GLOW;
                    u0 = 0;
                    u1 = 1 + glow;
                    return;
            }
        }

        private static void Slice(ReadOnlySpan<double> quad, double from, double to, Span<double> slice)
        {
            At(quad, from, 0, out slice[0], out slice[1]);
            At(quad, from, 1, out slice[2], out slice[3]);
            At(quad, to, 1, out slice[4], out slice[5]);
            At(quad, to, 0, out slice[6], out slice[7]);
        }

        private static double Distance(double x1, double y1, double x2, double y2)
        {
            double dx = x2 - x1, dy = y2 - y1;
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
