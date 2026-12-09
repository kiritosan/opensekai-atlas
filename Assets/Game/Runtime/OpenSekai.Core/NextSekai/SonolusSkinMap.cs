using System;

namespace OpenSekai.NextSekai
{
    /// <summary>
    /// The upstream sprite names and what this skin draws for each (<see cref="SonolusSpriteStyle.For"/>). Sizes follow
    /// the live view's: a lane is 1.19 units, a texture pixel 1/108 of a unit, and a note body is the 83 rows between
    /// notes.png rows 50 and 133, which is the height upstream gives a note.
    /// </summary>
    public static class SonolusSkinMap
    {
        // A note cell of notes.png (docs/operations/notes-atlas-spec.md): the body from x 55 to 299 and rows 50 to 133,
        // its ends 45 px wide, its glow out to 35 px beyond the edge and over rows 1 to 186.
        public const float BODY_LEFT = 55;
        public const float BODY_RIGHT = 299;
        public const float BODY_END = 45;
        public const float BODY_GLOW = 35;
        public const float BODY_TOP = 50;
        public const float BODY_BOTTOM = 133;
        private const float CELL_TOP = 1;
        private const float CELL_BOTTOM = 187;

        /// <summary>Texture pixels per lane at the live view's scale.</summary>
        public const float LANE_PIXELS = 108 * 1.19f;

        // longNoteLine.png: 306 px wide, its rails from x 34 to 38 and 268 to 272. The live view puts the rails' outer
        // edges at the lanes' edges (NoteLineView: the fill 0.1 units narrower than the lanes, 0.4 units of texture
        // outside it); x 33.5 and 272.5 are those edges.
        private const float RIBBON_LEFT = 33.5f;
        private const float RIBBON_RIGHT = 272.5f;

        // The note styles a level can give its notes (sekai/lib/note_style.py), as the last word of a sprite's name.
        private static readonly string[] _styleWords = { "Neutral", "Red", "Green", "Blue", "Yellow", "Purple", "Cyan", "Black" };

        // The interface's colours (ArtSource/Tools/Core/Theme.cs), sRGB.
        private static readonly float[] _ground = Rgb(12, 15, 20);
        private static readonly float[] _violetLight = Mix(Rgb(172, 146, 255), Rgb(255, 255, 255), 0.62f);
        private static readonly float[] _rim = Mix(Rgb(172, 146, 255), Rgb(255, 255, 255), 0.8f);
        private static readonly float[] _laneEdge = Mix(Rgb(120, 156, 255), Rgb(255, 255, 255), 0.1f);
        private static readonly float[] _tap = Rgb(120, 156, 255);
        private static readonly float[] _hold = Rgb(110, 214, 192);
        private static readonly float[] _flick = Rgb(255, 150, 210);
        private static readonly float[] _critical = Rgb(255, 198, 112);
        private static readonly float[] _damage = Rgb(178, 99, 255);
        private static readonly float[] _blue = Rgb(122, 182, 255);
        private static readonly float[] _neutral = Rgb(197, 206, 218);
        private static readonly float[] _black = Rgb(0, 0, 0);
        private static readonly float[] _white = Rgb(255, 255, 255);

        // Luminance-recolor palette matching the native loader (NextRushPalette.cs / NextRushConnectorSegment.PaletteColor).
        private static readonly float[] _paletteNeutral = { 0.5f, 0.5f, 0.5f };
        private static readonly float[] _paletteRed = { 1f, 0.25f, 0.36f };
        private static readonly float[] _paletteGreen = { 0.22f, 1f, 0.60f };
        private static readonly float[] _paletteBlue = { 0.25f, 0.57f, 1f };
        private static readonly float[] _paletteYellow = { 1f, 0.88f, 0.25f };
        private static readonly float[] _palettePurple = { 0.75f, 0.42f, 1f };
        private static readonly float[] _paletteCyan = { 0.26f, 0.95f, 1f };
        private static readonly float[] _paletteBlack = { 0.16f, 0.16f, 0.16f };

        // Solid swatches matching the NextRUSH+ v3 reference skin (NextRushConnectorSegment.GuideColor).
        private static readonly float[] _guideNeutral = Rgb(237, 237, 237);
        private static readonly float[] _guideRed = Rgb(214, 115, 123);
        private static readonly float[] _guideGreen = Rgb(99, 255, 172);
        private static readonly float[] _guideBlue = Rgb(115, 123, 214);
        private static readonly float[] _guideYellow = Rgb(255, 205, 53);
        private static readonly float[] _guidePurple = Rgb(214, 115, 205);
        private static readonly float[] _guideCyan = Rgb(115, 172, 214);

        /// <summary>
        /// Whether <paramref name="name"/> is a hit's slot flash or rising slot glow drawn by the engine's sprite
        /// entities (<c>SlotEffect</c>, <c>SlotGlowEffect</c>). Hidden when the live's own hit effects play the hits,
        /// which already include those lights.
        /// </summary>
        public static bool IsSlotEffect(string name) =>
            !string.IsNullOrEmpty(name) && (name.Contains("Slot Glow") || name.StartsWith("Sekai Slot", StringComparison.Ordinal));

        /// <summary>
        /// The sprite a level without stages of its own draws in place of <paramref name="name"/>. Such a level gets
        /// the engine's default stage, whose judgement line is purple by fiat (sekai/lib/stage.py, draw_basic_stage):
        /// no level chose that colour, so it is drawn as the live view's own line, untinted. A level with stages
        /// colours every line itself (a stage style without one is neutral), so its purple stays purple.
        /// </summary>
        public static string OnDefaultStage(string name)
        {
            const string PURPLE = " Purple";
            return name != null && name.StartsWith("Sekai Judgment", StringComparison.Ordinal)
                && name.EndsWith(PURPLE, StringComparison.Ordinal)
                ? name.Substring(0, name.Length - PURPLE.Length)
                : name;
        }

        public static SonolusSpriteStyle For(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Contains("Preview")) return SonolusSpriteStyle.Missing;
            if (name.StartsWith("#", StringComparison.Ordinal)) return Standard(name);
            if (!name.StartsWith("Sekai ", StringComparison.Ordinal)) return SonolusSpriteStyle.Missing;
            if (name.Contains("Flick Arrow")) return Arrow(name);
            if (name.Contains("Diamond")) return Node(name);
            if (name.Contains("Slide Connection")) return Connection(name);
            if (name.StartsWith("Sekai Guide", StringComparison.Ordinal)) return Shape(SkinPiece.Solid).WithTint(GuideWord(name) ?? _guideGreen, 1f);
            if (name.Contains("Slot Glow")) return Shape(SkinPiece.Glow).WithTint(Word(name) ?? Kind(name), 0.8f);
            if (name.StartsWith("Sekai Slot", StringComparison.Ordinal)) return Shape(SkinPiece.Glow).WithTint(Word(name) ?? Kind(name), 0.5f);
            if (name.StartsWith("Sekai Lane Background", StringComparison.Ordinal)) return Lane(Word(name));
            if (name.StartsWith("Sekai Lane Divider", StringComparison.Ordinal)) return Stage(SkinPiece.StageDivider, 0, 1);
            if (name.StartsWith("Sekai Stage Border", StringComparison.Ordinal))
            {
                return Stage(SkinPiece.StageBorder, 0, 1 + NextSekaiSkinLayout.BORDER_REACH);
            }

            if (name.StartsWith("Sekai Judgment", StringComparison.Ordinal)) return Judgment(name);
            if (name.Contains("Note")) return Body(name);

            // "Sekai Stage" is the fixed stage picture; without it upstream draws the lanes, dividers and borders.
            return SonolusSpriteStyle.Missing;
        }

        /// <summary>
        /// Which layer a sprite belongs to when quads of the same depth are drawn (<see cref="SonolusQuadBatch.Sort"/>).
        /// The engine gives almost every sprite the same z, so what lies over what is the order of the entities in the
        /// level, and a level lists its hold bodies after the notes: the bodies would cover every note they pass under.
        /// A level without stage entities has its default stage drawn after every note, so the lane floor would darken
        /// the notes and the hold bodies under it.
        /// </summary>
        public static SonolusDrawLayer LayerOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return SonolusDrawLayer.Other;
            if (name.StartsWith("#", StringComparison.Ordinal)) return StandardLayerOf(name);
            if (!name.StartsWith("Sekai ", StringComparison.Ordinal)) return SonolusDrawLayer.Other;
            if (name.StartsWith("Sekai Lane", StringComparison.Ordinal) || name.StartsWith("Sekai Stage", StringComparison.Ordinal)
                || name.StartsWith("Sekai Judgment", StringComparison.Ordinal))
            {
                return SonolusDrawLayer.Stage;
            }

            if (name.Contains("Flick Arrow") || name.Contains("Diamond")) return SonolusDrawLayer.Note;
            if (name.Contains("Slide Connection") || name.StartsWith("Sekai Guide", StringComparison.Ordinal))
            {
                return SonolusDrawLayer.Ribbon;
            }

            string style = StyleOf(name);
            if (style != null) name = name.Substring(0, name.Length - style.Length - 1);
            bool slice = name.EndsWith(" Left", StringComparison.Ordinal) || name.EndsWith(" Middle", StringComparison.Ordinal)
                || name.EndsWith(" Right", StringComparison.Ordinal);
            return name.Contains("Note") && slice ? SonolusDrawLayer.Note : SonolusDrawLayer.Other;
        }

        private static SonolusDrawLayer StandardLayerOf(string name)
        {
            switch (name)
            {
                case "#LANE":
                case "#STAGE_MIDDLE":
                case "#STAGE_LEFT_BORDER":
                case "#STAGE_RIGHT_BORDER":
                case "#JUDGMENT_LINE":
                    return SonolusDrawLayer.Stage;
                case "#STAGE_COVER":
                    // Upstream puts cover at Layer(16, -8): above the stage (16, -9) and under ribbons/notes,
                    // because notes above cover_depth are culled/clipped by the engine and STAGE_AND_LINE draws
                    // the appearance line (Sekai Guide Neutral, a Ribbon) over the cover's bottom edge.
                    return SonolusDrawLayer.Cover;
                case "#SIMULTANEOUS_CONNECTION_NEUTRAL":
                    return SonolusDrawLayer.Ribbon;
                default:
                    return SonolusDrawLayer.Other;
            }
        }

        private static SonolusSpriteStyle Standard(string name)
        {
            switch (name)
            {
                case "#STAGE_COVER":
                    return Shape(SkinPiece.Solid).WithTint(_black, 1);
                case "#LANE":
                case "#STAGE_MIDDLE":
                    return Lane(null);
                case "#STAGE_LEFT_BORDER":
                case "#STAGE_RIGHT_BORDER":
                    return Shape(SkinPiece.Solid).WithTint(_laneEdge, 0.86f);
                case "#JUDGMENT_LINE":
                    return Shape(SkinPiece.Solid).WithTint(_rim, 0.95f);
                case "#SIMULTANEOUS_CONNECTION_NEUTRAL":
                    // 40 rows high, the line in the middle; the quad is a body high (83 rows).
                    return Plain((int)SkinPiece.SimultaneousLine, 2, 0, 8, 40, 0, 1, 0.5f - 20 / 83f, 0.5f + 20 / 83f);
            }

            if (name.StartsWith("#GRID", StringComparison.Ordinal)) return Shape(SkinPiece.Solid).WithTint(_violetLight, 0.22f);

            // Note heads, ticks, markers and connections have extended sprites above.
            return SonolusSpriteStyle.Missing;
        }

        /// <summary>
        /// A note body's slice. The note's own kind picks the cell of notes.png; when the level restyles the note in
        /// one of the 8 colours ("Sekai Normal Note Left Neutral", "... Black", ...), the shader recolours the cell
        /// from its luminance so highlights, outlines and pack art stay intact.
        /// </summary>
        private static SonolusSpriteStyle Body(string name)
        {
            string style = StyleOf(name);
            if (style != null) name = name.Substring(0, name.Length - style.Length - 1);

            SonolusSpriteKind kind;
            if (name.EndsWith(" Left", StringComparison.Ordinal)) kind = SonolusSpriteKind.BodyLeft;
            else if (name.EndsWith(" Middle", StringComparison.Ordinal)) kind = SonolusSpriteKind.BodyMiddle;
            else if (name.EndsWith(" Right", StringComparison.Ordinal)) kind = SonolusSpriteKind.BodyRight;
            else return SonolusSpriteStyle.Missing; // "... Basic" and whole-note sprites: upstream uses the slices.

            SkinPiece cell;
            bool critical = name.Contains("Critical") || name.Contains("Yellow");
            bool flick = name.Contains("Flick") || name.Contains("Red");
            bool damage = name.Contains("Damage");
            bool hold = name.Contains("Slide") || name.Contains("Green");
            if (damage) cell = SkinPiece.DamageNote;
            else if (name.Contains("Trace")) cell = critical ? SkinPiece.CriticalTraceNote : flick ? SkinPiece.FlickTraceNote : SkinPiece.TraceNote;
            else if (critical) cell = SkinPiece.CriticalNote;
            else if (flick) cell = SkinPiece.FlickNote;
            else if (hold) cell = SkinPiece.HoldNote;
            else cell = SkinPiece.TapNote;

            bool slim = cell >= SkinPiece.TraceNote;

            // The renderer cuts the body again and picks x per slice; this is the whole cell's height.
            var body = new SonolusSpriteStyle(kind, (int)cell, 0, CELL_TOP, 354, CELL_BOTTOM, 0, 1, BodyV(CELL_BOTTOM),
                BodyV(CELL_TOP), slim, 1, 1, 1, 1);
            return style != null ? body.WithRecolor(Palette(style), 1f) : body;
        }

        /// <summary>Where a row of a note cell goes along v: the body's bottom (row 133) at 0, its top (row 50) at 1.</summary>
        public static float BodyV(float row) => (BODY_BOTTOM - row) / (BODY_BOTTOM - BODY_TOP);

        /// <summary>
        /// Upstream lays a flick arrow out as a square on the judgement line, as wide as half the note (at most 3
        /// lanes) and moving up as it animates. The arrows here are drawn for notes 1 to 6 lanes wide, standing on
        /// the note's middle; upstream picks arrow n for a note n lanes wide, so the square is n / 2 lanes.
        /// </summary>
        private static SonolusSpriteStyle Arrow(string name)
        {
            string style = StyleOf(name);
            if (style != null) name = name.Substring(0, name.Length - style.Length - 1);

            int space = name.LastIndexOf(' ');
            if (!int.TryParse(name.Substring(space + 1), out int size) || size < 1 || size > NextSekaiSkinLayout.ARROW_SIZES)
            {
                return SonolusSpriteStyle.Missing;
            }

            bool critical = name.Contains("Critical") || name.Contains("Yellow");
            bool down = name.Contains(" Down");
            bool diagonal = name.Contains(" Left");
            int region = NextSekaiSkinLayout.ArrowIndex(size, diagonal, critical);
            NextSekaiSkinLayout.SizeOf(region, out int width, out int height);
            float square = size * 0.5f * LANE_PIXELS;
            float half = width * 0.5f / square, top = height / square;

            // Pointing down, the same picture turned over: the tip at the note, the tail above.
            var arrow = Plain(region, 0, 0, width, height, 0.5f - half, 0.5f + half, down ? top : 0, down ? 0 : top);
            return style != null ? arrow.WithRecolor(Palette(style), 1f) : arrow;
        }

        /// <summary>Upstream lays a node out as a square as high as a note body, centred on the lane.</summary>
        private static SonolusSpriteStyle Node(string name)
        {
            // Legacy names ("Sekai Diamond Green", "Sekai Trace Diamond Red") use the trailing colour as the default
            // kind; extended names ("Sekai Normal Slide Diamond Black", "Sekai Critical Trace Diamond Neutral") carry
            // an optional 8-colour style suffix.
            bool legacy = name.StartsWith("Sekai Diamond ", StringComparison.Ordinal)
                || name.StartsWith("Sekai Trace Diamond ", StringComparison.Ordinal);
            string style = legacy ? null : StyleOf(name);
            if (style != null) name = name.Substring(0, name.Length - style.Length - 1);

            bool critical = name.Contains("Critical") || (legacy && name.Contains("Yellow"));
            SkinPiece piece;
            if (name.Contains("Trace"))
            {
                if (critical) piece = SkinPiece.CriticalTraceNode;
                else if (name.Contains("Flick") || (legacy && name.Contains("Red"))) piece = SkinPiece.FlickTraceNode;
                else piece = SkinPiece.TraceNode;
            }
            else
            {
                piece = critical ? SkinPiece.CriticalNode : SkinPiece.Node;
            }

            NextSekaiSkinLayout.SizeOf((int)piece, out int width, out int height);
            float body = BODY_BOTTOM - BODY_TOP;
            float half = width * 0.5f / body, high = height * 0.5f / body;
            var node = Plain((int)piece, 0, 0, width, height, 0.5f - half, 0.5f + half, 0.5f - high, 0.5f + high);
            return style != null ? node.WithRecolor(Palette(style), 1f) : node;
        }

        /// <summary>
        /// A hold's ribbon between two notes: a band of longNoteLine.png across the slide's width, which upstream makes
        /// the notes' width. As in the live view the rails lie just inside the lanes' edges, not past them.
        /// </summary>
        private static SonolusSpriteStyle Connection(string name)
        {
            bool legacy = name.StartsWith("Sekai Active Slide Connection ", StringComparison.Ordinal);
            string style = legacy ? null : StyleOf(name);
            if (style != null) name = name.Substring(0, name.Length - style.Length - 1);

            bool held = name.EndsWith("Active", StringComparison.Ordinal);
            if (name.Contains("Damage"))
            {
                float[] tint = style != null ? GuideWord(" " + style) ?? _damage : _damage;
                return Shape(SkinPiece.Solid).WithTint(tint, held ? 0.7f : 0.45f);
            }

            bool critical = name.Contains("Critical") || (legacy && name.Contains("Yellow"));
            int band = (critical ? 2 : 0) + (held ? 0 : 1);
            var ribbon = Plain((int)SkinPiece.HoldLine, RIBBON_LEFT, band * 4 + 1, RIBBON_RIGHT, band * 4 + 3, 0, 1, 0, 1);
            return style != null ? ribbon.WithRecolor(Palette(style), 1f) : ribbon;
        }

        /// <summary>
        /// The lane background: the live view's lane_base laid flat. Upstream draws it at 0.4 alpha only while it
        /// crossfades two colours, so the art carries its own alpha. The texture is read from the middle of its first
        /// and last columns so the stage's edges stay sharp. A coloured lane (Sekai Lane Background Red, ...) is a
        /// flat tint of its colour: the floor art is near black and would not show one.
        /// </summary>
        private static SonolusSpriteStyle Lane(float[] color)
        {
            NextSekaiSkinLayout.SizeOf((int)SkinPiece.StageFloor, out int width, out _);
            var floor = new SonolusSpriteStyle(SonolusSpriteKind.Floor, (int)SkinPiece.StageFloor, 0.5f, 0, width - 0.5f,
                NextSekaiSkinLayout.STAGE_ROWS, 0, 1, 0, 1, false, 1, 1, 1, 1);
            return color == null ? floor : Shape(SkinPiece.Solid).WithTint(Scale(color, 0.35f), 0.9f);
        }

        private static SonolusSpriteStyle Stage(SkinPiece piece, float u0, float u1)
        {
            NextSekaiSkinLayout.SizeOf((int)piece, out int width, out int height);
            return new SonolusSpriteStyle(SonolusSpriteKind.Floor, (int)piece, 0, 0, width, height, u0, u1, 0, 1, false, 1, 1, 1, 1);
        }

        /// <summary>
        /// The judgement line is the live view's judgeLine: the background quad carries the slab with its rim, ends
        /// and diamonds, the per-lane dividers carry its lane marks. The gradient strips upstream draws on top are
        /// part of that art already. The end borders (the Edge strips) are the pack's art when it has one: the
        /// built-in atlas leaves that piece clear, so a built-in line has none. A coloured line tints the art toward
        /// its colour.
        /// </summary>
        private static SonolusSpriteStyle Judgment(string name)
        {
            float[] color = Word(name);
            float[] tint = color == null ? _white : Mix(color, _white, 0.5f);
            if (name.StartsWith("Sekai Judgment Gradient", StringComparison.Ordinal)) return SonolusSpriteStyle.Hidden;
            if (name.StartsWith("Sekai Judgment Edge Left", StringComparison.Ordinal))
            {
                const float SIZE = NextSekaiSkinLayout.EDGE_SIZE;
                const float ACROSS = SIZE - NextSekaiSkinLayout.EDGE_MARGIN_OUTER - NextSekaiSkinLayout.EDGE_MARGIN_INNER;
                const float ALONG = SIZE - 2 * NextSekaiSkinLayout.EDGE_MARGIN_ALONG;
                return Plain((int)SkinPiece.JudgeEdge, 0, 0, SIZE, SIZE,
                    -NextSekaiSkinLayout.EDGE_MARGIN_OUTER / ACROSS, 1 + NextSekaiSkinLayout.EDGE_MARGIN_INNER / ACROSS,
                    -NextSekaiSkinLayout.EDGE_MARGIN_ALONG / ALONG, 1 + NextSekaiSkinLayout.EDGE_MARGIN_ALONG / ALONG)
                    .WithTint(tint, 1f);
            }

            if (name.StartsWith("Sekai Judgment Background", StringComparison.Ordinal))
            {
                const float MARGIN = NextSekaiSkinLayout.BAR_MARGIN / (float)NextSekaiSkinLayout.BAR_SLAB;
                NextSekaiSkinLayout.SizeOf((int)SkinPiece.JudgeBar, out int width, out int height);
                return new SonolusSpriteStyle(SonolusSpriteKind.Bar, (int)SkinPiece.JudgeBar, 0, 0, width, height, 0, 1, -MARGIN,
                    1 + MARGIN, false, 1, 1, 1, 1).WithTint(tint, 1);
            }

            if (name.StartsWith("Sekai Judgment Center", StringComparison.Ordinal) || name.StartsWith("Sekai Judgment Edge", StringComparison.Ordinal))
            {
                return Plain((int)SkinPiece.JudgeTick, 0, 0, 16, 64, 0, 1, 0, 1).WithTint(tint, 0.6f);
            }

            // The single-line style: the rim alone.
            return Shape(SkinPiece.Solid).WithTint(color ?? _rim, 0.95f);
        }


        private static SonolusSpriteStyle Shape(SkinPiece piece)
        {
            switch (piece)
            {
                case SkinPiece.Glow:
                    return Plain((int)piece, 0, 0, 64, 64, 0, 1, 0, 1);
                default:
                    return Plain((int)piece, 4, 4, 12, 12, 0, 1, 0, 1);
            }
        }

        private static SonolusSpriteStyle Plain(int region, float x0, float y0, float x1, float y1, float u0, float u1, float v0, float v1) =>
            new SonolusSpriteStyle(SonolusSpriteKind.Plain, region, x0, y0, x1, y1, u0, u1, v0, v1, false, 1, 1, 1, 1);

        /// <summary>The style colour a note's sprite name ends with ("... Red"), or null.</summary>
        private static string StyleOf(string name)
        {
            foreach (string word in _styleWords)
            {
                if (name.Length > word.Length && name.EndsWith(word, StringComparison.Ordinal) && name[name.Length - word.Length - 1] == ' ')
                {
                    return word;
                }
            }

            return null;
        }

        /// <summary>The luminance-recolor palette for a style word.</summary>
        private static float[] Palette(string style)
        {
            switch (style)
            {
                case "Neutral": return _paletteNeutral;
                case "Red": return _paletteRed;
                case "Green": return _paletteGreen;
                case "Blue": return _paletteBlue;
                case "Yellow": return _paletteYellow;
                case "Purple": return _palettePurple;
                case "Cyan": return _paletteCyan;
                case "Black": return _paletteBlack;
                default: return _paletteNeutral;
            }
        }

        /// <summary>The solid guide swatch a colour word in the name asks for, or null.</summary>
        private static float[] GuideWord(string name)
        {
            if (Has(name, "Neutral")) return _guideNeutral;
            if (Has(name, "Red")) return _guideRed;
            if (Has(name, "Green")) return _guideGreen;
            if (Has(name, "Blue")) return _guideBlue;
            if (Has(name, "Yellow")) return _guideYellow;
            if (Has(name, "Purple")) return _guidePurple;
            if (Has(name, "Cyan")) return _guideCyan;
            if (Has(name, "Black")) return _black;
            return null;
        }

        /// <summary>The colour a colour word in the name asks for, or null.</summary>
        private static float[] Word(string name)
        {
            if (Has(name, "Red")) return _flick;
            if (Has(name, "Green")) return _hold;
            if (Has(name, "Blue")) return _blue;
            if (Has(name, "Yellow")) return _critical;
            if (Has(name, "Purple")) return _damage;
            if (Has(name, "Cyan")) return _tap;
            if (Has(name, "Black")) return _ground;
            if (Has(name, "Neutral")) return _neutral;
            return null;
        }

        /// <summary>The colour of a note kind named in the sprite, for slot effects without a colour word.</summary>
        private static float[] Kind(string name)
        {
            if (name.Contains("Critical")) return _critical;
            if (name.Contains("Flick")) return _flick;
            if (name.Contains("Slide")) return _hold;
            return _tap;
        }

        private static bool Has(string name, string word) =>
            name.EndsWith(" " + word, StringComparison.Ordinal) || name.Contains(" " + word + " ");

        private static float[] Rgb(int r, int g, int b) => new[] { r / 255f, g / 255f, b / 255f };

        private static float[] Mix(float[] a, float[] b, float t) =>
            new[] { a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t };

        private static float[] Scale(float[] color, float k) => new[] { color[0] * k, color[1] * k, color[2] * k };
    }
}
