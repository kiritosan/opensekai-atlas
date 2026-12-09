using System;

namespace OpenSekai.NextSekai
{
    /// <summary>
    /// Time bounds of a prepared Next SEKAI level in chart seconds: judged notes for gameplay end, and the earliest
    /// visible activity (judged notes, visual-only notes, and active stage/camera events) for intro run-in and skip.
    /// </summary>
    public readonly struct SonolusTimelineBounds
    {
        private const double VALUE_EPSILON = 1e-9;
        private const int EASE_NONE = 0;
        private const int EASE_ZERO = 38;
        private const int EASE_STEP = 40;

        private static readonly string[] _stageFirstChangeFields =
        {
            "firstMaskChange",
            "firstPivotChange",
            "firstStyleChange",
            "firstTransformChange",
        };

        private static readonly string[] _styleAlphaFields =
        {
            "laneAlpha",
            "judgeLineAlpha",
            "divisionLineAlpha",
            "noteAlpha",
        };

        public bool HasNotes { get; }

        /// <summary>Earliest chart activity in chart seconds (judged note, visual note, or stage/camera change).</summary>
        public double FirstActivity { get; }

        /// <summary>Earliest judged (input) note in chart seconds, or NaN when <see cref="HasNotes"/> is false.</summary>
        public double FirstNote { get; }

        /// <summary>Latest judged (input) note in chart seconds, or NaN when <see cref="HasNotes"/> is false.</summary>
        public double LastNote { get; }

        public SonolusTimelineBounds(bool hasNotes, double firstActivity, double firstNote, double lastNote)
        {
            HasNotes = hasNotes;
            FirstActivity = firstActivity;
            FirstNote = firstNote;
            LastNote = lastNote;
        }

        /// <summary>Computes the note and earliest-activity bounds of a prepared runtime.</summary>
        public static SonolusTimelineBounds Compute(SonolusPlayRuntime runtime)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));

            double firstNote = double.PositiveInfinity;
            double lastNote = double.NegativeInfinity;
            double firstActivity = double.PositiveInfinity;

            for (int e = 0; e < runtime.LevelEntityCount; e++)
            {
                int archetypeId = runtime.ArchetypeOf(e);
                SonolusArchetype archetype = runtime.Engine.Archetypes[archetypeId];
                if (archetype.HasInput)
                {
                    double time = runtime.EntityData(e, SonolusAutoplay.NOTE_TARGET_TIME);
                    if (!IsFinite(time)) continue;
                    if (time < firstNote) firstNote = time;
                    if (time > lastNote) lastNote = time;
                    if (time < firstActivity) firstActivity = time;
                    continue;
                }

                string name = archetype.Name;
                if (IsVisualNoteArchetype(name))
                {
                    double time = VisualNoteTime(runtime, archetype, e);
                    if (IsFinite(time) && time < firstActivity) firstActivity = time;
                }
                else if (IsStageOrCameraChangeArchetype(name))
                {
                    double time = StageOrCameraChangeTime(runtime, archetype, archetypeId, e);
                    if (IsFinite(time) && time < firstActivity) firstActivity = time;
                }
                else if (name == "Stage")
                {
                    double time = DelayedStageAppearTime(runtime, archetype, e);
                    if (IsFinite(time) && time < firstActivity) firstActivity = time;
                }
            }

            bool hasNotes = firstNote <= lastNote;
            if (!hasNotes) return new SonolusTimelineBounds(false, double.NaN, double.NaN, double.NaN);
            return new SonolusTimelineBounds(true, Math.Min(firstNote, firstActivity), firstNote, lastNote);
        }

        private static bool IsVisualNoteArchetype(string name) =>
            name == "AnchorNote"
            || (name.StartsWith("Fake", StringComparison.Ordinal) && name.EndsWith("Note", StringComparison.Ordinal));

        private static bool IsStageOrCameraChangeArchetype(string name) =>
            name == "CameraChange"
            || name == "StageTransformChange"
            || name == "StageMaskChange"
            || name == "StagePivotChange"
            || name == "StageStyleChange";

        private static bool IsIgnoredChangeField(string name) =>
            name == "#BEAT"
            || name == "next"
            || name == "ease"
            || name == "stage"
            || name == "editorLane";

        private static double VisualNoteTime(SonolusPlayRuntime runtime, SonolusArchetype archetype, int entity)
        {
            int beatIndex = archetype.ImportIndex("#BEAT");
            if (beatIndex < 0) return double.NaN;
            double beat = runtime.EntityData(entity, beatIndex);
            return IsFinite(beat) ? runtime.BeatToTime(beat) : double.NaN;
        }

        private static double StageOrCameraChangeTime(SonolusPlayRuntime runtime, SonolusArchetype archetype, int archetypeId, int entity)
        {
            int nextIndex = archetype.ImportIndex("next");
            int beatIndex = archetype.ImportIndex("#BEAT");
            int easeIndex = archetype.ImportIndex("ease");
            if (nextIndex < 0 || beatIndex < 0) return double.NaN;

            int nextEntity = (int)Math.Round(runtime.EntityData(entity, nextIndex));
            if (nextEntity <= 0 || nextEntity >= runtime.LevelEntityCount || runtime.ArchetypeOf(nextEntity) != archetypeId)
            {
                return double.NaN;
            }

            bool changed = false;
            foreach (var pair in archetype.Imports)
            {
                if (IsIgnoredChangeField(pair.Key)) continue;
                double current = runtime.EntityData(entity, pair.Value);
                double target = runtime.EntityData(nextEntity, pair.Value);
                if (Math.Abs(current - target) > VALUE_EPSILON)
                {
                    changed = true;
                    break;
                }
            }

            if (!changed) return double.NaN;

            double startBeat = runtime.EntityData(entity, beatIndex);
            double endBeat = runtime.EntityData(nextEntity, beatIndex);
            if (!IsFinite(startBeat) || !IsFinite(endBeat)) return double.NaN;

            double startTime = runtime.BeatToTime(startBeat);
            double endTime = runtime.BeatToTime(endBeat);
            int ease = easeIndex >= 0 ? (int)Math.Round(runtime.EntityData(entity, easeIndex)) : EASE_NONE;
            if (ease == EASE_NONE || ease == EASE_ZERO) return endTime;
            if (ease == EASE_STEP) return 0.5 * (startTime + endTime);
            return startTime;
        }

        private static double DelayedStageAppearTime(SonolusPlayRuntime runtime, SonolusArchetype stageArchetype, int stageEntity)
        {
            int fromStartIndex = stageArchetype.ImportIndex("fromStart");
            if (fromStartIndex < 0 || Math.Abs(runtime.EntityData(stageEntity, fromStartIndex)) > VALUE_EPSILON)
            {
                return double.NaN;
            }

            // A stage that spawns completely transparent is not visible until a style change fades it in.
            int styleRefIndex = stageArchetype.ImportIndex("firstStyleChange");
            if (styleRefIndex >= 0)
            {
                int styleEntity = (int)Math.Round(runtime.EntityData(stageEntity, styleRefIndex));
                if (styleEntity > 0 && styleEntity < runtime.LevelEntityCount && IsCompletelyHiddenStyle(runtime, styleEntity))
                {
                    return double.NaN;
                }
            }

            double earliestBeat = double.PositiveInfinity;
            for (int i = 0; i < _stageFirstChangeFields.Length; i++)
            {
                int refIndex = stageArchetype.ImportIndex(_stageFirstChangeFields[i]);
                if (refIndex < 0) continue;
                int target = (int)Math.Round(runtime.EntityData(stageEntity, refIndex));
                if (target <= 0 || target >= runtime.LevelEntityCount) continue;

                SonolusArchetype targetArchetype = runtime.Engine.Archetypes[runtime.ArchetypeOf(target)];
                int beatIndex = targetArchetype.ImportIndex("#BEAT");
                if (beatIndex < 0) continue;

                double beat = runtime.EntityData(target, beatIndex);
                if (IsFinite(beat) && beat < earliestBeat) earliestBeat = beat;
            }

            return double.IsPositiveInfinity(earliestBeat) ? double.NaN : runtime.BeatToTime(earliestBeat);
        }

        private static bool IsCompletelyHiddenStyle(SonolusPlayRuntime runtime, int styleEntity)
        {
            SonolusArchetype archetype = runtime.Engine.Archetypes[runtime.ArchetypeOf(styleEntity)];
            for (int i = 0; i < _styleAlphaFields.Length; i++)
            {
                int index = archetype.ImportIndex(_styleAlphaFields[i]);
                if (index >= 0 && runtime.EntityData(styleEntity, index) > VALUE_EPSILON) return false;
            }

            return true;
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
