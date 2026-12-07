using System;

namespace OpenSekai.NextSekai
{
    /// <summary>A region of the dynamic-stage skin atlas in pixels, measured from the image's top-left corner.</summary>
    public struct SkinRegion
    {
        public readonly int X;
        public readonly int Y;
        public readonly int Width;
        public readonly int Height;

        public SkinRegion(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }
    }

    /// <summary>The pieces of the skin atlas besides the flick arrows.</summary>
    public enum SkinPiece
    {
        // The note cells, 354 x 188 like a cell of notes.png and in its order, then the damage note.
        CriticalNote,
        HoldNote,
        TapNote,
        FlickNote,
        TraceNote,
        CriticalTraceNote,
        FlickTraceNote,
        DamageNote,

        // The slide nodes: 158 x 160 for slides, 104 x 112 for traces.
        Node,
        CriticalNode,
        TraceNode,
        FlickTraceNode,
        CriticalTraceNode,
        DamageNode,

        /// <summary>longNoteLine.png: four bands of four rows, normal held, normal, critical held, critical.</summary>
        HoldLine,

        /// <summary>simultaneousLine.png.</summary>
        SimultaneousLine,

        /// <summary>White shapes the renderer tints: a solid square, a fade to the top, and a soft column of light.</summary>
        Solid,
        Gradient,
        Glow,

        /// <summary>
        /// The live view's lane (lane_base and lane_line) laid flat: x runs across the stage or the line, y down the
        /// stage from depth 0 (the vanishing point) to <see cref="NextSekaiSkinLayout.STAGE_DEPTH"/> (the judgement
        /// line is depth 1). The renderer cuts the quads in strips to keep y along the depth.
        /// </summary>
        StageFloor,
        StageDivider,
        StageBorder,

        /// <summary>
        /// The live view's judgeLine laid flat: its ends (<see cref="NextSekaiSkinLayout.BAR_CAP"/> px each) keep their
        /// shape and the middle stretches. The slab is <see cref="NextSekaiSkinLayout.BAR_SLAB"/> rows high, with
        /// <see cref="NextSekaiSkinLayout.BAR_MARGIN"/> clear pixels around it.
        /// </summary>
        JudgeBar,

        /// <summary>A lane mark on the judgement line, as tall as the line between its two gradient strips.</summary>
        JudgeTick,

        /// <summary>
        /// The border at each end of the judgement line, stretched to the engine's Edge strip. Only a pack has art for
        /// it; the built-in atlas leaves it clear, so a built-in line has no border. Last of the pieces and the lowest,
        /// so the pieces before it sit where they always did.
        /// </summary>
        JudgeEdge,
    }

    /// <summary>
    /// Where each piece of the dynamic-stage skin sits in its atlas, <see cref="FILE_NAME"/> in each note skin's
    /// texture folder. The atlas holds the note skin's own art, drawn by ArtSource/Tools/Notes.cs, so the dynamic
    /// stage looks like the rest of the game. The generator compiles this file too, with the C# 5 compiler of
    /// Windows PowerShell, so it keeps to C# 5.
    /// </summary>
    public static class NextSekaiSkinLayout
    {
        public const string FILE_NAME = "next_sekai.png";
        public const int WIDTH = 2048;
        public const int HEIGHT = 1536;

        /// <summary>Clear pixels around every piece, so bilinear sampling and block compression stay inside it.</summary>
        public const int GUTTER = 4;

        public const int ARROW_SIZES = 6;

        /// <summary>The depth the stage pieces reach at their last row; the judgement line is at depth 1.</summary>
        public const float STAGE_DEPTH = 1.5f;

        /// <summary>The stage pieces' height in pixels.</summary>
        public const int STAGE_ROWS = 256;

        /// <summary>How far the border's texture reaches past the stage's edge, as a share of the border quad.</summary>
        public const float BORDER_REACH = 0.25f;

        public const int BAR_CAP = 48;
        public const int BAR_MARGIN = 6;
        public const int BAR_SLAB = 83;
        public const int BAR_MIDDLE = 256;

        /// <summary>
        /// The end border piece: a square of this many pixels. The engine's border strip covers its middle; the margins
        /// run on under the line's bands and the stage's edge so no seam shows there, and the inner one fades out.
        /// </summary>
        public const int EDGE_SIZE = 16;
        public const float EDGE_MARGIN_OUTER = 0.5f;
        public const float EDGE_MARGIN_INNER = 0.5f;
        public const float EDGE_MARGIN_ALONG = 0.25f;

        // Width and height of flick arrows 1 to 6, then of the diagonal ones (ArtSource/Tools/data/flick-arrows.csv).
        private static readonly int[] _arrowSizes =
        {
            144, 158, 188, 174, 248, 194, 312, 216, 374, 236, 436, 258,
            176, 160, 228, 182, 298, 212, 376, 242, 444, 270, 514, 300,
        };

        private static readonly int _pieceCount = Enum.GetValues(typeof(SkinPiece)).Length;
        private static SkinRegion[] _regions;

        /// <summary>The number of regions: the pieces, then the arrows.</summary>
        public static int RegionCount
        {
            get { return _pieceCount + 4 * ARROW_SIZES; }
        }

        public static SkinRegion Of(SkinPiece piece)
        {
            return Regions()[(int)piece];
        }

        /// <param name="size">1 to 6, the flick arrow for a note that many lanes wide.</param>
        public static SkinRegion Arrow(int size, bool diagonal, bool critical)
        {
            return Regions()[ArrowIndex(size, diagonal, critical)];
        }

        /// <summary>The size of a piece or an arrow, by region index.</summary>
        public static void SizeOf(int index, out int width, out int height)
        {
            if (index >= _pieceCount)
            {
                int arrow = (index - _pieceCount) % (2 * ARROW_SIZES);
                width = _arrowSizes[arrow * 2];
                height = _arrowSizes[arrow * 2 + 1];
                return;
            }

            switch ((SkinPiece)index)
            {
                case SkinPiece.Node:
                case SkinPiece.CriticalNode:
                    width = 158;
                    height = 160;
                    return;
                case SkinPiece.TraceNode:
                case SkinPiece.FlickTraceNode:
                case SkinPiece.CriticalTraceNode:
                case SkinPiece.DamageNode:
                    width = 104;
                    height = 112;
                    return;
                case SkinPiece.HoldLine:
                    width = 306;
                    height = 16;
                    return;
                case SkinPiece.SimultaneousLine:
                    width = 10;
                    height = 40;
                    return;
                case SkinPiece.Solid:
                    width = 16;
                    height = 16;
                    return;
                case SkinPiece.Gradient:
                    width = 16;
                    height = 64;
                    return;
                case SkinPiece.Glow:
                    width = 64;
                    height = 64;
                    return;
                case SkinPiece.StageFloor:
                case SkinPiece.StageBorder:
                    width = 32;
                    height = STAGE_ROWS;
                    return;
                case SkinPiece.StageDivider:
                    width = 16;
                    height = STAGE_ROWS;
                    return;
                case SkinPiece.JudgeBar:
                    width = 2 * BAR_CAP + BAR_MIDDLE;
                    height = BAR_SLAB + 2 * BAR_MARGIN;
                    return;
                case SkinPiece.JudgeTick:
                    width = 16;
                    height = 64;
                    return;
                case SkinPiece.JudgeEdge:
                    width = EDGE_SIZE;
                    height = EDGE_SIZE;
                    return;
                default:
                    width = 354;
                    height = 188;
                    return;
            }
        }

        public static int ArrowIndex(int size, bool diagonal, bool critical)
        {
            if (size < 1 || size > ARROW_SIZES) throw new ArgumentOutOfRangeException("size");
            return _pieceCount + (critical ? 2 * ARROW_SIZES : 0) + (diagonal ? ARROW_SIZES : 0) + size - 1;
        }

        public static SkinRegion RegionAt(int index)
        {
            return Regions()[index];
        }

        private static SkinRegion[] Regions()
        {
            if (_regions == null) _regions = Pack();
            return _regions;
        }

        /// <summary>Shelves, tallest pieces first, each piece in a gutter and on a four-pixel grid.</summary>
        private static SkinRegion[] Pack()
        {
            int count = RegionCount;
            var order = new int[count];
            var heights = new int[count];
            for (int i = 0; i < count; i++)
            {
                int width;
                SizeOf(i, out width, out heights[i]);
                order[i] = i;
            }

            Array.Sort(order, delegate(int a, int b)
            {
                int byHeight = heights[b].CompareTo(heights[a]);
                return byHeight != 0 ? byHeight : a.CompareTo(b);
            });

            var regions = new SkinRegion[count];
            int x = 0, y = 0, shelf = 0;
            foreach (int index in order)
            {
                int width, height;
                SizeOf(index, out width, out height);
                int cellWidth = Align(width + 2 * GUTTER), cellHeight = Align(height + 2 * GUTTER);
                if (x + cellWidth > WIDTH)
                {
                    x = 0;
                    y += shelf;
                    shelf = 0;
                }

                if (shelf == 0) shelf = cellHeight;
                regions[index] = new SkinRegion(x + GUTTER, y + GUTTER, width, height);
                x += cellWidth;
            }

            if (y + shelf > HEIGHT) throw new InvalidOperationException("The skin atlas pieces do not fit.");
            return regions;
        }

        private static int Align(int value)
        {
            return (value + 3) & ~3;
        }
    }
}
