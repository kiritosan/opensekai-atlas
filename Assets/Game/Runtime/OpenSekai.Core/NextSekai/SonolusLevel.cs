using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using OpenSekai.Charts;

namespace OpenSekai.NextSekai
{
    /// <summary>One data entry of a level entity: a number, or a reference to another entity by name.</summary>
    public readonly struct SonolusLevelValue
    {
        public string Name { get; }
        public double Value { get; }

        /// <summary>The referenced entity's name, or null for a plain number.</summary>
        public string Reference { get; }

        public SonolusLevelValue(string name, double value, string reference)
        {
            Name = name;
            Value = value;
            Reference = reference;
        }
    }

    public sealed class SonolusLevelEntity
    {
        public string Archetype { get; }

        /// <summary>The name other entities refer to this one by, or null.</summary>
        public string Name { get; }

        public IReadOnlyList<SonolusLevelValue> Data { get; }

        public SonolusLevelEntity(string archetype, string name, IReadOnlyList<SonolusLevelValue> data)
        {
            Archetype = archetype ?? throw new ArgumentNullException(nameof(archetype));
            Name = name;
            Data = data ?? Array.Empty<SonolusLevelValue>();
        }
    }

    /// <summary>A Sonolus level's data: its entities in level order and the background music offset.</summary>
    public sealed class SonolusLevel
    {
        private const string STAGE = "Stage";
        private const string INITIALIZATION = "Initialization";
        private const string BPM_CHANGE = "#BPM_CHANGE";
        private const string TIMESCALE_GROUP = "#TIMESCALE_GROUP";
        private const string TIMESCALE_CHANGE = "#TIMESCALE_CHANGE";
        private const string STAGE_PIVOT_CHANGE = "StagePivotChange";

        private static readonly HashSet<string> _scoredArchetypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "NormalTapNote", "CriticalTapNote",
            "NormalFlickNote", "CriticalFlickNote",
            "NormalTraceNote", "CriticalTraceNote",
            "NormalTraceFlickNote", "CriticalTraceFlickNote",
            "NormalReleaseNote", "CriticalReleaseNote",
            "NormalHeadTapNote", "CriticalHeadTapNote",
            "NormalHeadFlickNote", "CriticalHeadFlickNote",
            "NormalHeadTraceNote", "CriticalHeadTraceNote",
            "NormalHeadTraceFlickNote", "CriticalHeadTraceFlickNote",
            "NormalHeadReleaseNote", "CriticalHeadReleaseNote",
            "NormalTailTapNote", "CriticalTailTapNote",
            "NormalTailFlickNote", "CriticalTailFlickNote",
            "NormalTailTraceNote", "CriticalTailTraceNote",
            "NormalTailTraceFlickNote", "CriticalTailTraceFlickNote",
            "NormalTailReleaseNote", "CriticalTailReleaseNote",
            "NormalTickNote", "CriticalTickNote",
            "DamageNote",
            "TransientHiddenTickNote",
            "TransientHiddenDamageTickNote",
        };

        public double BgmOffset { get; }
        public IReadOnlyList<SonolusLevelEntity> Entities { get; }

        public SonolusLevel(double bgmOffset, IReadOnlyList<SonolusLevelEntity> entities)
        {
            BgmOffset = bgmOffset;
            Entities = entities ?? throw new ArgumentNullException(nameof(entities));
        }

        /// <summary>
        /// Whether the level has stages of its own (a <c>Stage</c> entity). Without one the engine draws its default
        /// stage, whatever stage events the level has.
        /// </summary>
        public bool HasStages
        {
            get
            {
                foreach (SonolusLevelEntity entity in Entities)
                {
                    if (entity.Archetype == STAGE) return true;
                }

                return false;
            }
        }

        /// <summary>The level's initial life from <c>Initialization.initialLife</c>, or 1000 when unspecified.</summary>
        public int InitialLife
        {
            get
            {
                foreach (SonolusLevelEntity entity in Entities)
                {
                    if (entity.Archetype != INITIALIZATION) continue;
                    foreach (SonolusLevelValue value in entity.Data)
                    {
                        if (value.Name != "initialLife" || value.Reference != null) continue;
                        int life = (int)Math.Round(value.Value);
                        return life >= 0 ? life : 1000;
                    }
                }

                return 1000;
            }
        }

        /// <summary>Whether the level contains any scored note entity.</summary>
        public bool HasScoredNotes
        {
            get
            {
                foreach (SonolusLevelEntity entity in Entities)
                {
                    if (IsScoredArchetype(entity.Archetype)) return true;
                }

                return false;
            }
        }

        public static bool IsScoredArchetype(string archetype) =>
            archetype != null && _scoredArchetypes.Contains(archetype);

        public static bool IsDamageArchetype(string archetype) =>
            archetype == "DamageNote" || archetype == "TransientHiddenDamageTickNote";

        /// <summary>
        /// Computes the earliest and latest scored note times in chart seconds without running full engine preparation.
        /// </summary>
        public (bool HasNotes, double FirstNote, double LastNote) ComputeNoteBounds(SonolusEngine engine)
        {
            if (engine == null) throw new ArgumentNullException(nameof(engine));
            var bpmChanges = new List<KeyValuePair<double, double>>();
            foreach (SonolusLevelEntity entity in Entities)
            {
                if (entity.Archetype != BPM_CHANGE) continue;
                double beat = 0.0;
                double bpm = 60.0;
                foreach (SonolusLevelValue value in entity.Data)
                {
                    if (value.Reference != null) continue;
                    if (value.Name == "#BEAT") beat = value.Value;
                    else if (value.Name == "#BPM") bpm = value.Value;
                }

                bpmChanges.Add(new KeyValuePair<double, double>(beat, bpm));
            }

            SonolusPlayRuntime.StableSortBpmChanges(bpmChanges);
            if (bpmChanges.Count == 0) bpmChanges.Add(new KeyValuePair<double, double>(0.0, 60.0));
            else if (bpmChanges[0].Key != 0.0) bpmChanges.Insert(0, new KeyValuePair<double, double>(0.0, bpmChanges[0].Value));

            double first = double.PositiveInfinity;
            double last = double.NegativeInfinity;
            foreach (SonolusLevelEntity entity in Entities)
            {
                int id = engine.ArchetypeId(entity.Archetype);
                if (id < 0 || !engine.Archetypes[id].HasInput) continue;
                double beat = 0.0;
                foreach (SonolusLevelValue value in entity.Data)
                {
                    if (value.Name == "#BEAT" && value.Reference == null) beat = value.Value;
                }

                if (double.IsNaN(beat) || double.IsInfinity(beat)) continue;
                double time = BeatToTime(bpmChanges, beat);
                if (double.IsNaN(time) || double.IsInfinity(time)) continue;
                if (time < first) first = time;
                if (time > last) last = time;
            }

            return first <= last ? (true, first, last) : (false, double.NaN, double.NaN);
        }

        /// <summary>
        /// Returns a copy of the level with scroll speed changes flattened (<paramref name="constantScroll"/>) and/or
        /// scaled by <paramref name="scrollMultiplier"/>. Used for 无变速 and practice speeds where visual scroll rate
        /// differs from judgment window scale.
        /// </summary>
        public SonolusLevel TransformScroll(SonolusEngine engine, bool constantScroll, double scrollMultiplier)
        {
            if (engine == null) throw new ArgumentNullException(nameof(engine));
            bool scaleScroll = Math.Abs(scrollMultiplier - 1.0) > 1e-9;
            if (!constantScroll && !scaleScroll) return this;

            var existingNames = new HashSet<string>(StringComparer.Ordinal);
            var byName = new Dictionary<string, SonolusLevelEntity>(StringComparer.Ordinal);
            double minBeat = 0.0;
            double maxBpm = 60.0;
            foreach (SonolusLevelEntity entity in Entities)
            {
                if (!string.IsNullOrEmpty(entity.Name))
                {
                    existingNames.Add(entity.Name);
                    byName[entity.Name] = entity;
                }

                foreach (SonolusLevelValue value in entity.Data)
                {
                    if (value.Reference != null) continue;
                    if (value.Name == "#BEAT" && !double.IsNaN(value.Value) && !double.IsInfinity(value.Value))
                    {
                        if (value.Value < minBeat) minBeat = value.Value;
                    }
                    else if (entity.Archetype == BPM_CHANGE && value.Name == "#BPM" && value.Value > maxBpm && !double.IsInfinity(value.Value))
                    {
                        maxBpm = value.Value;
                    }
                }
            }

            int syntheticIndex = 0;
            string NextName(string prefix)
            {
                string candidate;
                do
                {
                    candidate = prefix + (syntheticIndex++).ToString(CultureInfo.InvariantCulture);
                }
                while (!existingNames.Add(candidate));

                return candidate;
            }

            // Place synthetic initial markers far enough before beat 0 and every chart beat that they sit before
            // MIN_START_TIME (-2s) and before any note's visual spawn window.
            double earliestBeat = minBeat - Math.Max(100.0, 100.0 * maxBpm / 60.0);
            var result = new List<SonolusLevelEntity>(Entities.Count + 8);
            var syntheticMarkers = new List<SonolusLevelEntity>();
            string defaultGroupName = null;

            string EnsureDefaultGroup()
            {
                if (defaultGroupName != null) return defaultGroupName;
                defaultGroupName = NextName("__os_ts_group_");
                string markerName = NextName("__os_ts_mark_");
                syntheticMarkers.Add(new SonolusLevelEntity(TIMESCALE_CHANGE, markerName, new[]
                {
                    new SonolusLevelValue("#BEAT", earliestBeat, null),
                    new SonolusLevelValue("#TIMESCALE", scrollMultiplier, null),
                    new SonolusLevelValue("#TIMESCALE_GROUP", 0.0, defaultGroupName),
                }));
                syntheticMarkers.Add(new SonolusLevelEntity(TIMESCALE_GROUP, defaultGroupName, new[]
                {
                    new SonolusLevelValue("first", 0.0, markerName),
                }));
                return defaultGroupName;
            }

            foreach (SonolusLevelEntity entity in Entities)
            {
                if (entity.Archetype == TIMESCALE_GROUP)
                {
                    result.Add(TransformGroup(entity, constantScroll, scaleScroll, scrollMultiplier, earliestBeat,
                        byName, NextName, syntheticMarkers));
                    continue;
                }

                if (entity.Archetype == TIMESCALE_CHANGE)
                {
                    result.Add(TransformChange(entity, constantScroll, scaleScroll, scrollMultiplier));
                    continue;
                }

                if (entity.Archetype == STAGE_PIVOT_CHANGE && scaleScroll)
                {
                    result.Add(TransformPivotChange(entity, scrollMultiplier));
                    continue;
                }

                if (scaleScroll)
                {
                    int id = engine.ArchetypeId(entity.Archetype);
                    if (id >= 0 && engine.Archetypes[id].ImportIndex(TIMESCALE_GROUP) >= 0)
                    {
                        result.Add(AssignDefaultGroupIfMissing(entity, byName, EnsureDefaultGroup));
                        continue;
                    }
                }

                result.Add(entity);
            }

            result.AddRange(syntheticMarkers);
            return new SonolusLevel(BgmOffset, result);
        }

        private static SonolusLevelEntity TransformGroup(
            SonolusLevelEntity entity,
            bool constantScroll,
            bool scaleScroll,
            double scrollMultiplier,
            double earliestBeat,
            Dictionary<string, SonolusLevelEntity> byName,
            Func<string, string> nextName,
            List<SonolusLevelEntity> syntheticMarkers)
        {
            string groupName = entity.Name;
            if (scaleScroll && string.IsNullOrEmpty(groupName)) groupName = nextName("__os_ts_group_");

            string firstRef = null;
            var data = new List<SonolusLevelValue>(entity.Data.Count + 1);
            foreach (SonolusLevelValue value in entity.Data)
            {
                if (constantScroll && value.Name == "forceNoteSpeed") continue;
                if (value.Name == "first" && value.Reference != null) firstRef = value.Reference;
                data.Add(value);
            }

            if (scaleScroll)
            {
                bool hasValidFirst = firstRef != null
                    && byName.TryGetValue(firstRef, out SonolusLevelEntity firstEntity)
                    && firstEntity.Archetype == TIMESCALE_CHANGE;

                if (firstRef == null)
                {
                    string markerName = nextName("__os_ts_mark_");
                    syntheticMarkers.Add(new SonolusLevelEntity(TIMESCALE_CHANGE, markerName, new[]
                    {
                        new SonolusLevelValue("#BEAT", earliestBeat, null),
                        new SonolusLevelValue("#TIMESCALE", scrollMultiplier, null),
                        new SonolusLevelValue("#TIMESCALE_GROUP", 0.0, groupName),
                    }));
                    data.Add(new SonolusLevelValue("first", 0.0, markerName));
                }
                else if (hasValidFirst)
                {
                    string markerName = nextName("__os_ts_mark_");
                    syntheticMarkers.Add(new SonolusLevelEntity(TIMESCALE_CHANGE, markerName, new[]
                    {
                        new SonolusLevelValue("#BEAT", earliestBeat, null),
                        new SonolusLevelValue("#TIMESCALE", scrollMultiplier, null),
                        new SonolusLevelValue("#TIMESCALE_SKIP", 0.0, null),
                        new SonolusLevelValue("#TIMESCALE_EASE", 0.0, null),
                        new SonolusLevelValue("transitionStyle", 0.0, null),
                        new SonolusLevelValue("hideNotes", 0.0, null),
                        new SonolusLevelValue("#TIMESCALE_GROUP", 0.0, groupName),
                        new SonolusLevelValue("next", 0.0, firstRef),
                    }));
                    for (int i = 0; i < data.Count; i++)
                    {
                        if (data[i].Name == "first" && data[i].Reference != null)
                            data[i] = new SonolusLevelValue("first", 0.0, markerName);
                    }
                }
            }

            return new SonolusLevelEntity(entity.Archetype, groupName, data);
        }

        private static SonolusLevelEntity TransformChange(
            SonolusLevelEntity entity,
            bool constantScroll,
            bool scaleScroll,
            double scrollMultiplier)
        {
            var data = new List<SonolusLevelValue>(entity.Data.Count + 2);
            bool hasTimescale = false;
            foreach (SonolusLevelValue value in entity.Data)
            {
                if (value.Name == "#TIMESCALE" && value.Reference == null)
                {
                    hasTimescale = true;
                    double scaled = constantScroll ? scrollMultiplier : value.Value * scrollMultiplier;
                    data.Add(new SonolusLevelValue("#TIMESCALE", scaled, null));
                }
                else if (value.Name == "#TIMESCALE_SKIP" && value.Reference == null)
                {
                    double scaled = constantScroll ? 0.0 : value.Value * scrollMultiplier;
                    data.Add(new SonolusLevelValue("#TIMESCALE_SKIP", scaled, null));
                }
                else if (constantScroll && value.Name == "#TIMESCALE_EASE" && value.Reference == null)
                {
                    data.Add(new SonolusLevelValue("#TIMESCALE_EASE", 0.0, null));
                }
                else if (constantScroll && value.Name == "transitionStyle" && value.Reference == null)
                {
                    data.Add(new SonolusLevelValue("transitionStyle", 0.0, null));
                }
                else
                {
                    data.Add(value);
                }
            }

            if ((constantScroll || scaleScroll) && !hasTimescale)
                data.Add(new SonolusLevelValue("#TIMESCALE", scrollMultiplier, null));

            return new SonolusLevelEntity(entity.Archetype, entity.Name, data);
        }

        private static SonolusLevelEntity TransformPivotChange(SonolusLevelEntity entity, double scrollMultiplier)
        {
            bool changed = false;
            var data = new List<SonolusLevelValue>(entity.Data.Count);
            foreach (SonolusLevelValue value in entity.Data)
            {
                if (value.Name == "yBeatOffset" && value.Reference == null && value.Value != 0.0)
                {
                    data.Add(new SonolusLevelValue("yBeatOffset", value.Value * scrollMultiplier, null));
                    changed = true;
                }
                else
                {
                    data.Add(value);
                }
            }

            return changed ? new SonolusLevelEntity(entity.Archetype, entity.Name, data) : entity;
        }

        private static SonolusLevelEntity AssignDefaultGroupIfMissing(
            SonolusLevelEntity entity,
            Dictionary<string, SonolusLevelEntity> byName,
            Func<string> ensureDefaultGroup)
        {
            int groupIndex = -1;
            for (int i = 0; i < entity.Data.Count; i++)
            {
                if (entity.Data[i].Name == TIMESCALE_GROUP) groupIndex = i;
            }

            if (groupIndex >= 0)
            {
                string target = entity.Data[groupIndex].Reference;
                if (target != null && byName.TryGetValue(target, out SonolusLevelEntity groupEntity) && groupEntity.Archetype == TIMESCALE_GROUP)
                {
                    return entity;
                }
            }

            var data = new List<SonolusLevelValue>(entity.Data.Count + 1);
            foreach (SonolusLevelValue value in entity.Data)
            {
                if (value.Name != TIMESCALE_GROUP) data.Add(value);
            }

            data.Add(new SonolusLevelValue(TIMESCALE_GROUP, 0.0, ensureDefaultGroup()));
            return new SonolusLevelEntity(entity.Archetype, entity.Name, data);
        }

        private static double BeatToTime(List<KeyValuePair<double, double>> bpmChanges, double beat)
        {
            double startBeat = bpmChanges[0].Key;
            double bpm = bpmChanges[0].Value;
            double startTime = 0.0;
            for (int i = 1; i < bpmChanges.Count; i++)
            {
                if (bpmChanges[i].Key > beat) break;
                startTime += (bpmChanges[i].Key - startBeat) * 60.0 / bpm;
                startBeat = bpmChanges[i].Key;
                bpm = bpmChanges[i].Value;
            }

            return startTime + (beat - startBeat) * 60.0 / bpm;
        }

        /// <summary>
        /// Discards authored copies of managers the engine spawns itself, and unused authoring entities that are
        /// absent from the engine. Other undefined archetypes stay so the runtime can report them.
        /// </summary>
        public SonolusLevel PlayableBy(SonolusEngine engine)
        {
            if (engine == null) throw new ArgumentNullException(nameof(engine));
            bool Keep(SonolusLevelEntity entity)
            {
                var status = NextRushCompatibility.Classify(entity.Archetype);
                return status != NextRushEntityStatus.RuntimeOnly
                    && (status != NextRushEntityStatus.IgnoredByProject || engine.ArchetypeId(entity.Archetype) >= 0);
            }

            if (Entities.All(Keep)) return this;
            var kept = Entities.Where(Keep).ToList();
            return new SonolusLevel(BgmOffset, kept);
        }

        /// <summary>Reads LevelData JSON, gzip-compressed or not.</summary>
        public static SonolusLevel Load(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            return Parse(SonolusEngineFile.ReadObject(stream));
        }

        public static SonolusLevel Parse(JObject source)
        {
            var entities = new List<SonolusLevelEntity>();
            if (source["entities"] is JArray items)
            {
                foreach (var item in items)
                {
                    var data = new List<SonolusLevelValue>();
                    if (item["data"] is JArray values)
                    {
                        foreach (var value in values)
                        {
                            string reference = value["ref"]?.Type == JTokenType.String ? (string)value["ref"] : null;
                            double number = reference == null ? value.Value<double?>("value") ?? 0.0 : 0.0;
                            data.Add(new SonolusLevelValue((string)value["name"], number, reference));
                        }
                    }

                    string name = item["name"]?.Type == JTokenType.String ? (string)item["name"] : null;
                    entities.Add(new SonolusLevelEntity((string)item["archetype"], name, data));
                }
            }

            return new SonolusLevel(source.Value<double?>("bgmOffset") ?? 0.0, entities);
        }
    }
}
