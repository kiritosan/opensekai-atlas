using System;
using System.Collections.Generic;

namespace OpenSekai.MaterialPacks
{
    public static class MaterialLaneSlots
    {
        public const string BASE = "lane.base";
        public const string DIVIDERS = "lane.dividers";
        public const string JUDGE_LINE = "lane.judgeLine";

        // The dynamic stage's own pieces, laid flat as its skin atlas holds them (NextSekaiSkinLayout,
        // NextSekaiSkinSlots.Stage). The live view's three layers above are drawn in its perspective and do not fit
        // the engine's quads; a dynamic stage without one of these keeps its built-in piece.
        public const string STAGE_FLOOR = "lane.stage.floor";
        public const string STAGE_DIVIDER = "lane.stage.divider";
        public const string STAGE_BORDER = "lane.stage.border";
        public const string STAGE_JUDGE_LINE = "lane.stage.judgeLine";
        public const string STAGE_JUDGE_TICK = "lane.stage.judgeTick";
        public const string STAGE_JUDGE_EDGE = "lane.stage.judgeEdge";

        private static readonly HashSet<string> _slots = new(StringComparer.Ordinal)
        {
            BASE, DIVIDERS, JUDGE_LINE, STAGE_FLOOR, STAGE_DIVIDER, STAGE_BORDER, STAGE_JUDGE_LINE, STAGE_JUDGE_TICK,
            STAGE_JUDGE_EDGE,
        };

        public static IEnumerable<string> Slots => _slots;
        public static bool HasSlot(string name) => _slots.Contains(name);
    }
}
