using System;
using System.Collections.Generic;

namespace OpenSekai.NextSekai
{
    /// <summary>What a quad is, for ordering quads of the same depth (<see cref="SonolusSkinMap.LayerOf"/>).</summary>
    public enum SonolusDrawLayer : byte
    {
        /// <summary>Effects and the rest: kept where the engine's calls put them.</summary>
        Other,

        /// <summary>
        /// A piece of the stage (the lane floor, a divider, a border) or the judgement line, which everything else of
        /// its depth is drawn over.
        /// </summary>
        Stage,

        /// <summary>
        /// The top-of-stage cover (<c>#STAGE_COVER</c>), drawn over the stage and under the appearance line, ribbons
        /// and notes (matching upstream's <c>layers.cover</c> between <c>layers.stage</c> and connectors/notes).
        /// </summary>
        Cover,

        /// <summary>The body of a hold, a guide or a simultaneous line, which the notes on it are drawn over.</summary>
        Ribbon,

        /// <summary>A note body, a flick arrow or a node.</summary>
        Note,
    }

    /// <summary>
    /// A frame's draw calls turned into textured quads of the skin atlas (<see cref="SonolusSpriteStyle"/>), in call
    /// order. A note body arrives as three slices; they are held until the last one and cut again at the skin's end
    /// width (<see cref="SonolusSkinGeometry.Reslice"/>). Each quad keeps its corners (bl, tl, tr, br in Sonolus screen
    /// units), its texture rectangle (left, bottom, right, top, 0 to 1 from the image's bottom-left), its colour
    /// (RGBA bytes, alpha included) and its z. The renderer sorts and uploads them; this class has no engine
    /// dependency, so tests and offline previews run the same code. Allocates only when a frame has more quads than
    /// any frame before it.
    /// </summary>
    public sealed class SonolusQuadBatch
    {
        private const int INITIAL_QUADS = 2048;
        private const float TEXEL_WIDTH = 1f / NextSekaiSkinLayout.WIDTH;
        private const float TEXEL_HEIGHT = 1f / NextSekaiSkinLayout.HEIGHT;

        /// <summary>How many strips a stage piece is cut into, so its texture follows the depth down the screen.</summary>
        public const int STAGE_STRIPS = 32;

        // Where upstream's stage quads end when the level has dynamic stages and the camera is level
        // (DynamicLayout.stage_lane_t and stage_lane_b, sekai/lib/layout.py: LANE_T and LANE_B + 3).
        public const double DEFAULT_STAGE_TOP = 47.0 / 850.0;
        public const double DEFAULT_STAGE_BOTTOM = 1176.0 / 850.0 + 3.0;

        // longNoteLine.png's bands of rows: normal held, normal, critical held, critical (SonolusSkinMap.Connection).
        private const int RIBBON_BAND_ROWS = 4;

        // DynamicLayout.stage_lane_t and stage_lane_b: fields 15 and 16 of the level memory, which the class starts.
        private const int STAGE_TOP_FIELD = 15;
        private const int STAGE_BOTTOM_FIELD = 16;

        private readonly SonolusSpriteStyle[] _styles;
        private readonly byte[] _spriteColors;
        private readonly SonolusDrawLayer[] _spriteLayers;

        // The body slices waiting for the rest of their note: left, then middle.
        private readonly double[] _pendingCorners = new double[16];
        private readonly int[] _pendingSprites = new int[2];
        private readonly double[] _pendingDepths = new double[2];
        private readonly double[] _pendingAlphas = new double[2];
        private int _pending;
        private readonly double[] _quad = new double[8];
        private readonly double[] _placed = new double[8];
        private readonly double[] _slices = new double[24];
        private readonly double[] _strip = new double[8];
        private double _stageTop = DEFAULT_STAGE_TOP;
        private double _stageBottom = DEFAULT_STAGE_BOTTOM;
        private int _lastSprite = -1;
        private double _lastAlpha;

        private float[] _corners = new float[INITIAL_QUADS * 8];
        private float[] _texture = new float[INITIAL_QUADS * 4];
        private byte[] _colors = new byte[INITIAL_QUADS * 4];
        private double[] _depths = new double[INITIAL_QUADS];
        private SonolusDrawLayer[] _layers = new SonolusDrawLayer[INITIAL_QUADS];
        private bool[] _flat = new bool[INITIAL_QUADS];
        private bool[] _recolor = new bool[INITIAL_QUADS];
        private int[] _order = new int[INITIAL_QUADS];
        private int[] _merge = new int[INITIAL_QUADS];

        /// <param name="spriteNames">The engine's sprites, in id order.</param>
        /// <param name="ribbonOpacity">The player's long-note body opacity (0 to 1), applied to hold ribbons as the live view does.</param>
        /// <param name="defaultStage">
        /// The level has no stages of its own and is drawn on the engine's default stage (<see cref="SonolusLevel.HasStages"/>):
        /// its sprites are looked up as <see cref="SonolusSkinMap.OnDefaultStage"/> says.
        /// </param>
        /// <param name="hideSlotEffects">
        /// Hides the engine's slot-flash and rising slot-glow sprites while still reporting them present, so they do
        /// not stack over the live's own hit effects (<c>TapEffectView</c>).
        /// </param>
        public SonolusQuadBatch(IReadOnlyList<string> spriteNames, float ribbonOpacity = 1f, bool defaultStage = false,
            bool hideSlotEffects = false)
        {
            _styles = new SonolusSpriteStyle[spriteNames.Count];
            _spriteColors = new byte[spriteNames.Count * 4];
            _spriteLayers = new SonolusDrawLayer[spriteNames.Count];
            for (int i = 0; i < spriteNames.Count; i++)
            {
                string name = spriteNames[i];
                var style = hideSlotEffects && SonolusSkinMap.IsSlotEffect(name)
                    ? SonolusSpriteStyle.Hidden
                    : SonolusSpriteStyle.For(defaultStage ? SonolusSkinMap.OnDefaultStage(name) : name);
                _styles[i] = style;
                _spriteLayers[i] = SonolusSkinMap.LayerOf(name);
                _spriteColors[i * 4] = Byte(style.R);
                _spriteColors[i * 4 + 1] = Byte(style.G);
                _spriteColors[i * 4 + 2] = Byte(style.B);
                bool ribbon = style.Region == (int)SkinPiece.HoldLine;
                _spriteColors[i * 4 + 3] = Byte(ribbon ? style.A * ribbonOpacity : style.A);
            }
        }

        /// <summary>Quads stored since <see cref="Clear"/>; call <see cref="Flush"/> first so held slices count.</summary>
        public int Count { get; private set; }

        /// <summary>How many quads the arrays hold before they grow.</summary>
        public int Capacity => _depths.Length;

        public float[] Corners => _corners;

        public float[] TextureRects => _texture;

        public byte[] Colors => _colors;

        public double[] Depths => _depths;

        /// <summary>
        /// Per quad: its texture is laid on the corners as they are, without <see cref="Weights"/>. A note body is: its
        /// cell reaches well past the body's rows, so the weights of the whole quad would put the rows of the art that
        /// stand on the judgement line, and on the node beside it, a tenth of the body's height off from them.
        /// </summary>
        public bool[] Flat => _flat;

        /// <summary>Per quad: whether the shader replaces hue from luminance (<see cref="SonolusSpriteStyle.Recolor"/>).</summary>
        public bool[] Recolor => _recolor;

        /// <summary>
        /// The quads in drawing order after <see cref="Sort"/>: ascending z, equal z in call order, except that the
        /// stage of a depth comes first and its ribbons come before its first note.
        /// </summary>
        public int[] Order => _order;

        /// <summary>What quad <paramref name="quad"/> is (see <see cref="SonolusDrawLayer"/>).</summary>
        public SonolusDrawLayer LayerOfQuad(int quad) => _layers[quad];

        public ref readonly SonolusSpriteStyle StyleOf(int spriteId) => ref _styles[spriteId];

        public bool HasSprite(int spriteId) => spriteId >= 0 && spriteId < _styles.Length && _styles[spriteId].IsDrawn;

        /// <summary>
        /// The depths the engine's stage quads run between, top and bottom (DynamicLayout.stage_lane_t and
        /// stage_lane_b, read from the level memory); <see cref="SonolusSpriteKind.Floor"/> pieces put their rows by
        /// them. The engine lays the stage out as a frame starts, so the values read before a frame are the last
        /// frame's, which is close enough for a camera that moves smoothly.
        /// </summary>
        public void SetStageDepths(SonolusPlayRuntime runtime) =>
            SetStageDepths(runtime.ReadGlobal(SonolusPlayRuntime.LEVEL_MEMORY, STAGE_TOP_FIELD),
                runtime.ReadGlobal(SonolusPlayRuntime.LEVEL_MEMORY, STAGE_BOTTOM_FIELD));

        /// <inheritdoc cref="SetStageDepths(SonolusPlayRuntime)"/>
        public void SetStageDepths(double top, double bottom)
        {
            if (double.IsNaN(top) || double.IsNaN(bottom) || Math.Abs(bottom - top) < 1e-6) return;
            _stageTop = top;
            _stageBottom = bottom;
        }

        public void Clear()
        {
            Count = 0;
            _lastSprite = -1;
            _pending = 0;
        }

        /// <summary>Stores slices still waiting for the rest of their body; call before reading the quads.</summary>
        public void Flush()
        {
            for (int slot = 0; slot < _pending; slot++)
            {
                AddBodySlice(_pendingSprites[slot], new ReadOnlySpan<double>(_pendingCorners, slot * 8, 8), _pendingDepths[slot],
                    _pendingAlphas[slot], slot, 1);
            }

            _pending = 0;
        }

        /// <summary>
        /// Stores held slices and fills <see cref="Order"/>, with a stable merge sort that does not allocate. Ties keep
        /// call order as in Sonolus, which for this engine means the level's entity order, since it gives nearly every
        /// sprite the same z; a level lists its hold bodies after its notes, and a level without stage entities has
        /// its default stage drawn after everything, so quads of one depth are then arranged so that the stage lies
        /// under the ribbons and the ribbons under the notes (<see cref="Seat"/>).
        /// </summary>
        public void Sort()
        {
            Flush();
            int count = Count;
            int[] from = _order, to = _merge;
            for (int i = 0; i < count; i++) from[i] = i;
            for (int width = 1; width < count; width *= 2)
            {
                for (int start = 0; start < count; start += 2 * width)
                {
                    int middle = Math.Min(start + width, count), end = Math.Min(start + 2 * width, count);
                    int a = start, b = middle, k = start;
                    while (a < middle && b < end) to[k++] = _depths[from[b]] < _depths[from[a]] ? from[b++] : from[a++];
                    while (a < middle) to[k++] = from[a++];
                    while (b < end) to[k++] = from[b++];
                }

                int[] swap = from;
                from = to;
                to = swap;
            }

            Seat(from, to, count);
            _order = to;
            _merge = from;
        }

        /// <summary>
        /// Within each run of equal z, moves the stage pieces to its start, followed by stage covers, in their own
        /// order, as the live view draws its lane and cover under the appearance line and notes; then moves the
        /// ribbons that come after the run's first note up to just before it, in their own order, so the notes (and
        /// their arrows and nodes) are drawn over every ribbon of that depth. Everything else keeps the order the
        /// calls left it in. Writes the result to <paramref name="to"/>.
        /// </summary>
        private void Seat(int[] from, int[] to, int count)
        {
            int start = 0;
            while (start < count)
            {
                double z = _depths[from[start]];
                int end = start + 1;
                while (end < count && _depths[from[end]] == z) end++;

                int w = start, firstNote = end;
                for (int k = start; k < end; k++)
                {
                    SonolusDrawLayer layer = _layers[from[k]];
                    if (layer == SonolusDrawLayer.Stage) to[w++] = from[k];
                    else if (layer == SonolusDrawLayer.Note && firstNote == end) firstNote = k;
                }

                for (int k = start; k < end; k++)
                {
                    if (_layers[from[k]] == SonolusDrawLayer.Cover) to[w++] = from[k];
                }

                for (int k = start; k < firstNote; k++)
                {
                    SonolusDrawLayer layer = _layers[from[k]];
                    if (layer != SonolusDrawLayer.Stage && layer != SonolusDrawLayer.Cover) to[w++] = from[k];
                }

                for (int k = firstNote; k < end; k++)
                {
                    if (_layers[from[k]] == SonolusDrawLayer.Ribbon) to[w++] = from[k];
                }

                for (int k = firstNote; k < end; k++)
                {
                    SonolusDrawLayer layer = _layers[from[k]];
                    if (layer != SonolusDrawLayer.Ribbon && layer != SonolusDrawLayer.Stage && layer != SonolusDrawLayer.Cover)
                    {
                        to[w++] = from[k];
                    }
                }

                start = end;
            }
        }

        public void Draw(int spriteId, double x1, double y1, double x2, double y2, double x3, double y3, double x4, double y4,
            double z, double alpha)
        {
            if (!HasSprite(spriteId) || alpha <= 0) return;
            var quad = _quad;
            quad[0] = x1;
            quad[1] = y1;
            quad[2] = x2;
            quad[3] = y2;
            quad[4] = x3;
            quad[5] = y3;
            quad[6] = x4;
            quad[7] = y4;
            double a = Math.Min(alpha, 1.0);
            ref readonly SonolusSpriteStyle style = ref _styles[spriteId];
            switch (style.Kind)
            {
                case SonolusSpriteKind.BodyLeft:
                    Flush();
                    Hold(0, spriteId, z, a);
                    return;
                case SonolusSpriteKind.BodyMiddle:
                    if (_pending == 1 && Matches(0, spriteId, z))
                    {
                        Hold(1, spriteId, z, a);
                        return;
                    }

                    Flush();
                    AddBodySlice(spriteId, quad, z, a, 1, 1);
                    return;
                case SonolusSpriteKind.BodyRight:
                    if (_pending == 2 && Matches(0, spriteId, z) && Matches(1, spriteId, z))
                    {
                        AddBody(spriteId, quad, z, a);
                        return;
                    }

                    Flush();
                    AddBodySlice(spriteId, quad, z, a, 2, 1);
                    return;
                case SonolusSpriteKind.Floor:
                    Flush();
                    AddFloor(spriteId, quad, z, a);
                    return;
                case SonolusSpriteKind.Bar:
                    Flush();
                    AddBar(spriteId, quad, z, a);
                    return;
                case SonolusSpriteKind.Hidden:
                    return;
                default:
                    Flush();
                    SonolusSkinGeometry.Place(quad, style, _placed);
                    if (PulseLastRibbon(spriteId, z, a)) return;
                    Add(_placed, spriteId, style.X0, style.Y0, style.X1, style.Y1, a, z);
                    return;
            }
        }

        /// <summary>
        /// Weights for drawing a quad's texture in perspective: interpolating (u q, v q, q) across the quad's two
        /// triangles and dividing by q per pixel maps the texture as onto a plane seen in perspective, so a trapezoid
        /// does not kink along its diagonal. Each corner's weight is how far the diagonals' crossing is from the
        /// opposite corner over how far from it; a quad whose diagonals do not cross inside it gets ones.
        /// </summary>
        public static void Weights(float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3,
            out float q0, out float q1, out float q2, out float q3)
        {
            // The diagonals run corner 0 to 2 and 1 to 3; they cross at 0 + t (2 - 0) = 1 + s (3 - 1).
            float ax = x2 - x0, ay = y2 - y0, bx = x3 - x1, by = y3 - y1;
            float denominator = ax * by - ay * bx;
            q0 = q1 = q2 = q3 = 1f;
            if (Math.Abs(denominator) < 1e-12f) return;
            float t = ((x1 - x0) * by - (y1 - y0) * bx) / denominator;
            float s = ((x1 - x0) * ay - (y1 - y0) * ax) / denominator;
            if (t <= 0f || t >= 1f || s <= 0f || s >= 1f) return;
            q0 = 1f / (1f - t);
            q2 = 1f / t;
            q1 = 1f / (1f - s);
            q3 = 1f / s;
        }

        private void Hold(int slot, int spriteId, double z, double alpha)
        {
            Array.Copy(_quad, 0, _pendingCorners, slot * 8, 8);
            _pendingSprites[slot] = spriteId;
            _pendingDepths[slot] = z;
            _pendingAlphas[slot] = alpha;
            _pending = slot + 1;
        }

        /// <summary>The same note: the same cell and colour styling at the same depth.</summary>
        private bool Matches(int slot, int spriteId, double z)
        {
            if (_pendingDepths[slot] != z) return false;
            int pendingSprite = _pendingSprites[slot];
            ref readonly SonolusSpriteStyle a = ref _styles[pendingSprite];
            ref readonly SonolusSpriteStyle b = ref _styles[spriteId];
            return a.Region == b.Region && a.Recolor == b.Recolor
                && _spriteColors[pendingSprite * 4] == _spriteColors[spriteId * 4]
                && _spriteColors[pendingSprite * 4 + 1] == _spriteColors[spriteId * 4 + 1]
                && _spriteColors[pendingSprite * 4 + 2] == _spriteColors[spriteId * 4 + 2];
        }

        private void AddBody(int rightSprite, double[] right, double z, double alpha)
        {
            ref readonly SonolusSpriteStyle style = ref _styles[rightSprite];
            SonolusSkinGeometry.Reslice(new ReadOnlySpan<double>(_pendingCorners, 0, 8), right, style.Slim, _slices, out double endShare);
            _pending = 0;
            for (int part = 0; part < 3; part++)
            {
                // A body no wider than its two ends has no middle.
                if (part == 1 && endShare < 1) continue;
                AddBodySlice(rightSprite, new ReadOnlySpan<double>(_slices, part * 8, 8), z, alpha, part, endShare);
            }
        }

        /// <summary>
        /// A stage piece in <see cref="STAGE_STRIPS"/> strips across its length. The quad's bottom edge is at the stage's
        /// bottom depth and its top edge at the top one, and on a stage seen at the engine's tilt the depth runs evenly
        /// along the screen between them, so each strip's rows are the depths at its two edges. Drawing the whole quad
        /// with one texture rectangle would spread the rows as a plane seen in perspective does, which puts the art
        /// for the judgement line far from it.
        /// </summary>
        private void AddFloor(int spriteId, double[] quad, double z, double alpha)
        {
            ref readonly SonolusSpriteStyle style = ref _styles[spriteId];
            for (int k = 0; k < STAGE_STRIPS; k++)
            {
                double from = (double)k / STAGE_STRIPS, to = (double)(k + 1) / STAGE_STRIPS;
                Edge(quad, 0, 2, from, _strip, 0);
                Edge(quad, 0, 2, to, _strip, 2);
                Edge(quad, 6, 4, to, _strip, 4);
                Edge(quad, 6, 4, from, _strip, 6);
                SonolusSkinGeometry.Place(_strip, style, _placed);
                float bottom = StageRow(style, _stageBottom + (_stageTop - _stageBottom) * from);
                float top = StageRow(style, _stageBottom + (_stageTop - _stageBottom) * to);
                Add(_placed, spriteId, style.X0, top, style.X1, bottom, alpha, z);
            }
        }

        /// <summary>The row of a stage piece at a depth, kept within the outer rows' middles.</summary>
        private static float StageRow(in SonolusSpriteStyle style, double depth)
        {
            float rows = style.Y1 - style.Y0;
            float row = (float)(depth / NextSekaiSkinLayout.STAGE_DEPTH * rows);
            return style.Y0 + Math.Max(0.5f, Math.Min(rows - 0.5f, row));
        }

        private static void Edge(double[] quad, int from, int to, double t, double[] into, int at)
        {
            into[at] = quad[from] + (quad[to] - quad[from]) * t;
            into[at + 1] = quad[from + 1] + (quad[to + 1] - quad[from + 1]) * t;
        }

        /// <summary>
        /// The judgement line in three slices: its ends drawn at the quad's height, so the rounded corners and the
        /// diamonds keep their shape, and the middle stretched between them. A line too short for both ends keeps
        /// as much of each as fits.
        /// </summary>
        private void AddBar(int spriteId, double[] quad, double z, double alpha)
        {
            ref readonly SonolusSpriteStyle style = ref _styles[spriteId];
            double bottom = Distance(quad, 0, 6), top = Distance(quad, 2, 4);
            double height = Math.Sqrt(Square(quad[2] + quad[4] - quad[0] - quad[6]) + Square(quad[3] + quad[5] - quad[1] - quad[7])) * 0.5;
            double width = (bottom + top) * 0.5;
            if (width <= 1e-9 || height <= 1e-9) return;

            // u per texture pixel, at the quad's own height.
            double perPixel = height / NextSekaiSkinLayout.BAR_SLAB / width;
            double cut = Math.Min(0.5, (NextSekaiSkinLayout.BAR_CAP - NextSekaiSkinLayout.BAR_MARGIN) * perPixel);
            float end = (float)(NextSekaiSkinLayout.BAR_MARGIN + cut / perPixel);
            float outside = (float)(NextSekaiSkinLayout.BAR_MARGIN * perPixel);
            AddBarSlice(spriteId, quad, style, style.X0, style.X0 + end, -outside, (float)cut, alpha, z);
            if (cut < 0.5)
            {
                float middle = style.X0 + NextSekaiSkinLayout.BAR_CAP;
                AddBarSlice(spriteId, quad, style, middle, middle + NextSekaiSkinLayout.BAR_MIDDLE, (float)cut, (float)(1 - cut), alpha, z);
            }

            AddBarSlice(spriteId, quad, style, style.X1 - end, style.X1, (float)(1 - cut), 1 + outside, alpha, z);
        }

        private void AddBarSlice(int spriteId, double[] quad, in SonolusSpriteStyle style, float x0, float x1, float u0, float u1,
            double alpha, double z)
        {
            var slice = new SonolusSpriteStyle(SonolusSpriteKind.Plain, style.Region, x0, style.Y0, x1, style.Y1, u0, u1, style.V0,
                style.V1, false, 1, 1, 1, 1);
            SonolusSkinGeometry.Place(quad, slice, _placed);
            Add(_placed, spriteId, x0, style.Y0, x1, style.Y1, alpha, z);
        }

        private static double Distance(double[] quad, int a, int b) =>
            Math.Sqrt(Square(quad[b] - quad[a]) + Square(quad[b + 1] - quad[a + 1]));

        private static double Square(double value) => value * value;

        private void AddBodySlice(int spriteId, ReadOnlySpan<double> slice, double z, double alpha, int part, double endShare)
        {
            ref readonly SonolusSpriteStyle style = ref _styles[spriteId];
            SonolusSkinGeometry.BodySlice(part, endShare, out float x0, out float x1, out float u0, out float u1);
            var placed = new SonolusSpriteStyle(SonolusSpriteKind.Plain, style.Region, x0, style.Y0, x1, style.Y1, u0, u1,
                style.V0, style.V1, style.Slim, 1, 1, 1, 1);
            SonolusSkinGeometry.Place(slice, placed, _placed);
            Add(_placed, spriteId, x0, style.Y0, x1, style.Y1, alpha, z, true);
        }

        /// <summary>
        /// A held hold's body: upstream draws each piece of it in the normal band and then again, at the same corners,
        /// in the held band, the two alphas crossfading in turn (sekai/lib/connector.py). Two half-clear layers cover
        /// more than one, so the body would be less clear than the live view's, which draws one layer whose colour
        /// moves between the two bands. The held piece is folded into the normal one before it instead: the piece
        /// takes the two layers' combined alpha, and samples the row where the two bands meet, which the bilinear
        /// filter blends in the held layer's share. Returns false when the sprite is not a held band or the quad
        /// before it is not its normal piece.
        /// </summary>
        private bool PulseLastRibbon(int spriteId, double z, double alpha)
        {
            ref readonly SonolusSpriteStyle style = ref _styles[spriteId];
            if (style.Region != (int)SkinPiece.HoldLine || Count == 0 || _lastSprite < 0) return false;
            int band = (int)style.Y0 / RIBBON_BAND_ROWS;
            ref readonly SonolusSpriteStyle last = ref _styles[_lastSprite];
            if (band % 2 != 0 || last.Region != (int)SkinPiece.HoldLine || (int)last.Y0 / RIBBON_BAND_ROWS != band + 1) return false;
            if (last.Recolor != style.Recolor
                || _spriteColors[_lastSprite * 4] != _spriteColors[spriteId * 4]
                || _spriteColors[_lastSprite * 4 + 1] != _spriteColors[spriteId * 4 + 1]
                || _spriteColors[_lastSprite * 4 + 2] != _spriteColors[spriteId * 4 + 2])
            {
                return false;
            }

            int quad = Count - 1;
            if (_depths[quad] != z) return false;
            for (int k = 0; k < 8; k++)
            {
                if (_corners[quad * 8 + k] != (float)_placed[k]) return false;
            }

            // The held layer over the normal one; its share runs from the middle of the normal band's first row to the
            // middle of the held band's last row.
            double cover = _lastAlpha + alpha - _lastAlpha * alpha;
            float held = (float)(alpha / cover);
            float row = (band + 1) * RIBBON_BAND_ROWS + 0.5f - held;
            float v = 1f - (NextSekaiSkinLayout.RegionAt(style.Region).Y + row) * TEXEL_HEIGHT;
            _texture[quad * 4 + 1] = v;
            _texture[quad * 4 + 3] = v;
            _colors[quad * 4 + 3] = (byte)Math.Round(_spriteColors[_lastSprite * 4 + 3] * cover);
            _lastAlpha = cover;
            return true;
        }

        private void Add(double[] corners, int spriteId, float x0, float y0, float x1, float y1, double alpha, double z,
            bool flat = false)
        {
            _lastSprite = spriteId;
            _lastAlpha = alpha;
            if (Count == _depths.Length) Grow();
            int i = Count++;
            int c = i * 8;
            for (int k = 0; k < 8; k++) _corners[c + k] = (float)corners[k];

            // Pixel rectangle to texture coordinates: x across, and v up from the bottom of the image.
            SkinRegion area = NextSekaiSkinLayout.RegionAt(_styles[spriteId].Region);
            int r = i * 4;
            _texture[r] = (area.X + x0) * TEXEL_WIDTH;
            _texture[r + 1] = 1f - (area.Y + y1) * TEXEL_HEIGHT;
            _texture[r + 2] = (area.X + x1) * TEXEL_WIDTH;
            _texture[r + 3] = 1f - (area.Y + y0) * TEXEL_HEIGHT;
            int s = spriteId * 4;
            _colors[r] = _spriteColors[s];
            _colors[r + 1] = _spriteColors[s + 1];
            _colors[r + 2] = _spriteColors[s + 2];
            _colors[r + 3] = (byte)Math.Round(_spriteColors[s + 3] * alpha);
            _depths[i] = z;
            _layers[i] = _spriteLayers[spriteId];
            _flat[i] = flat;
            _recolor[i] = _styles[spriteId].Recolor;
        }

        private void Grow()
        {
            int size = _depths.Length * 2;
            Array.Resize(ref _layers, size);
            Array.Resize(ref _flat, size);
            Array.Resize(ref _recolor, size);
            Array.Resize(ref _corners, size * 8);
            Array.Resize(ref _texture, size * 4);
            Array.Resize(ref _colors, size * 4);
            Array.Resize(ref _depths, size);
            _order = new int[size];
            _merge = new int[size];
        }

        private static byte Byte(float value) => (byte)Math.Round(Math.Max(0f, Math.Min(1f, value)) * 255f);
    }
}
