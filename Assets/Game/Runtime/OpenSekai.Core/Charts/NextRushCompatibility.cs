using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenSekai.Shared.Localization;

namespace OpenSekai.Charts
{
    public enum NextRushRevision
    {
        Base = 0,
        Sonolus110 = 1,
        ApparentElevation = 2
    }

    public enum NextRushEntityStatus
    {
        CompilerCandidate,
        IgnoredByProject,
        Unsupported,
        RuntimeOnly,
        Unknown
    }

    public sealed class NextRushCompatibilityReport
    {
        public NextRushRevision? Revision { get; }
        public int InitialLife { get; }
        public IReadOnlyList<(string Archetype, NextRushEntityStatus Status, int Count)> Archetypes { get; }
        public IReadOnlyList<string> UnsupportedFeatures { get; }
        public IReadOnlyList<string> InvalidData { get; }
        public bool PassesPreflight => UnsupportedFeatures.Count == 0 && InvalidData.Count == 0;

        /// <summary>
        /// The chart uses the dynamic stage (Stage, CameraChange and the Stage*Change entities, the ones classified
        /// Unsupported). The original engine cannot play it; the Next SEKAI engine (OpenSekai.NextSekai) can.
        /// </summary>
        public bool HasDynamicStage => Archetypes.Any(a => a.Status == NextRushEntityStatus.Unsupported);

        /// <summary>
        /// The Next SEKAI engine, which runs the upstream play mode itself, can load the chart: nothing in it is
        /// malformed and every entity is one upstream defines. The original engine's feature limits do not apply.
        /// </summary>
        public bool IsUpstreamPlayable => InvalidData.Count == 0
            && Archetypes.All(a => a.Status != NextRushEntityStatus.Unknown);

        /// <summary>A dynamic-stage chart the Next SEKAI engine can load.</summary>
        public bool IsDynamicStagePlayable => HasDynamicStage && IsUpstreamPlayable;

        internal NextRushCompatibilityReport(NextRushRevision? revision, int initialLife,
            List<(string, NextRushEntityStatus, int)> archetypes, List<string> unsupported, List<string> invalid)
        {
            Revision = revision;
            InitialLife = initialLife;
            Archetypes = archetypes.AsReadOnly();
            UnsupportedFeatures = unsupported.AsReadOnly();
            InvalidData = invalid.AsReadOnly();
        }
    }

    /// <summary>Classifies authored entities against the pinned play-mode input. The compiler validates note fields and graphs.</summary>
    public static class NextRushCompatibility
    {
        private static readonly HashSet<string> _noteKinds = new HashSet<string>(StringComparer.Ordinal)
        {
            "TapNote", "FlickNote", "TraceNote", "TraceFlickNote", "ReleaseNote",
            "HeadTapNote", "HeadFlickNote", "HeadTraceNote", "HeadTraceFlickNote", "HeadReleaseNote",
            "TailTapNote", "TailFlickNote", "TailTraceNote", "TailTraceFlickNote", "TailReleaseNote", "TickNote"
        };

        public static NextRushEntityStatus Classify(string archetype)
        {
            switch (archetype)
            {
                case "Skill": case "FeverChance": case "FeverStart": case "EditorGroupFolder": case "EditorStageFolder":
                    return NextRushEntityStatus.IgnoredByProject;
                case "Initialization": case "#BPM_CHANGE": case "#TIMESCALE_GROUP": case "#TIMESCALE_CHANGE":
                case "Connector": case "SimLine": case "TransientHiddenTickNote": case "AnchorNote": case "DamageNote":
                case "TransientHiddenDamageTickNote":
                case "FakeAnchorNote": case "FakeDamageNote":
                case "FakeTransientHiddenTickNote": case "FakeTransientHiddenDamageTickNote":
                    return NextRushEntityStatus.CompilerCandidate;
                case "Stage": case "CameraChange":
                case "StageTransformChange": case "StageMaskChange": case "StagePivotChange": case "StageStyleChange":
                    return NextRushEntityStatus.Unsupported;
                case "StaticStage": case "_InputManager": case "ParticleManager":
                case "SlideManager": case "ConnectorSfxManager":
                case "SlotGlowEffect": case "SlotEffect": case "ComboJudge": case "JudgmentAccuracy": case "DamageFlash":
                    return NextRushEntityStatus.RuntimeOnly;
            }

            if (archetype == null) return NextRushEntityStatus.Unknown;
            string kind = GetNoteKind(WithoutFakePrefix(archetype));
            if (kind == null || !_noteKinds.Contains(kind)) return NextRushEntityStatus.Unknown;
            return NextRushEntityStatus.CompilerCandidate;
        }

        public static string WithoutFakePrefix(string archetype) =>
            archetype.StartsWith("Fake", StringComparison.Ordinal) ? archetype.Substring(4) : archetype;

        public static string GetNoteKind(string archetype)
        {
            if (archetype.StartsWith("Normal", StringComparison.Ordinal)) return archetype.Substring(6);
            if (archetype.StartsWith("Critical", StringComparison.Ordinal)) return archetype.Substring(8);
            return null;
        }

        public static NextRushCompatibilityReport Analyze(NextRushChart source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var archetypes = new List<(string, NextRushEntityStatus, int)>();
            var unsupported = new List<string>();
            var invalid = new List<string>();
            if (Math.Abs(source.BgmOffset) > NextRushChart.MAX_ABSOLUTE_TIME_SECONDS)
                invalid.Add(L.T("bgmOffset 超出播放时间范围"));

            foreach (var group in source.Entities.GroupBy(e => e.Archetype, StringComparer.Ordinal))
            {
                var status = Classify(group.Key);
                archetypes.Add((group.Key, status, group.Count()));
                switch (status)
                {
                    case NextRushEntityStatus.RuntimeOnly:
                        unsupported.Add(L.T("{0} 是引擎内部实体", group.Key));
                        break;
                    case NextRushEntityStatus.Unknown:
                        unsupported.Add(L.T("未知实体 {0}", group.Key));
                        break;
                    case NextRushEntityStatus.Unsupported:
                        unsupported.Add(group.Key);
                        break;
                }
            }

            NextRushRevision? revision = null;
            int initialLife = 1000;
            // Every Initialization runs upstream and each sets the same configuration, so the last one decides.
            var initialization = source.Entities.LastOrDefault(e => e.Archetype == "Initialization");
            if (initialization == null)
                invalid.Add(L.T("缺少 Initialization"));
            else
                revision = AnalyzeInitialization(source, initialization, unsupported, ref initialLife);

            return new NextRushCompatibilityReport(revision, initialLife, archetypes, unsupported, invalid);
        }

        private static NextRushRevision AnalyzeInitialization(NextRushChart source, NextRushEntity entity,
            List<string> unsupported, ref int initialLife)
        {
            // Upstream compares the revision with >=, so values past the latest act as the latest and values
            // below 1 act as the base revision.
            double value = entity.Number("revision", (int)NextRushRevision.Sonolus110);
            var revision = value >= (int)NextRushRevision.ApparentElevation ? NextRushRevision.ApparentElevation
                : value >= (int)NextRushRevision.Sonolus110 ? NextRushRevision.Sonolus110 : NextRushRevision.Base;

            // An integer import truncates. A negative or overlarge life keeps the default.
            double life = Math.Truncate(entity.Number("initialLife", initialLife));
            if (life >= 0 && life <= int.MaxValue) initialLife = (int)life;

            // A reference to anything but a camera reads no camera; the parser already drops dangling references.
            var camera = entity.Reference("firstCamera");
            if (camera != null && source.NamedEntities.TryGetValue(camera, out var target) && target.Archetype == "CameraChange")
                unsupported.Add("Initialization.firstCamera");

            return revision;
        }
    }
}
