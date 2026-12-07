using OpenSekai.Charts;

namespace OpenSekai.App.Playback
{
    /// <summary>
    /// Whether charts with a dynamic stage go to the Next SEKAI engine. On since the device acceptance of
    /// 2026-12-04 (docs/plans/next-sekai-stage-engine.md). Turned off, those charts are refused as before, with the
    /// original engine's message, and the server installer checks them with its compiler again. Tests that depend on
    /// either state set it and restore it. The switch also governs the fallback for charts the original engine refuses.
    /// </summary>
    public static class NextSekaiEngineSwitch
    {
        public static bool Enabled { get; set; } = true;

        /// <summary>The chart goes to the Next SEKAI engine.</summary>
        public static bool Plays(NextRushCompatibilityReport report) => Enabled && report.IsDynamicStagePlayable;

        /// <summary>
        /// A chart the original engine refuses goes to the Next SEKAI engine instead, when that engine can load it
        /// (docs/architecture/native-next-rush.md, "回退到 Next SEKAI 引擎").
        /// </summary>
        public static bool TakesRefused(NextRushCompatibilityReport report) => Enabled && report.IsUpstreamPlayable;
    }
}
