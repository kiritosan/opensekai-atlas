using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using OpenSekai.Shared.Storage;
using UnityEngine;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.Library
{
    internal sealed class TrainingArchive
    {
        internal const int LIMIT = 32 * 1024 * 1024;
        private const string JOURNAL = "atlas.training.v1";
        private const string PLAN = "atlas.daily-training.v1";
        private const string LISTS = "library.collections.v1";
        private const string CLIPS = "practice-clips.json";
        private const string MARKS = "practice-markers.json";
        private const string TEMPLATES = "practice-templates.json";
        private const string GHOSTS = "AtlasGhosts";
        private static readonly string[] _keys = { JOURNAL, PLAN, LISTS };

        public TrainingProgress Journal { get; set; }
        public AtlasModesPanel.TodayPlan Plan { get; set; }
        public Dictionary<string, HashSet<string>> Lists { get; set; } = new();
        public List<PracticeClip> Clips { get; set; } = new();
        public List<PracticeTemplate> Templates { get; set; } = new();
        public Dictionary<string, List<double>> Marks { get; set; } = new();
        public Dictionary<string, string> Ghosts { get; set; } = new();

        internal static string Preference(string key)
        {
            string path = PracticeFiles.PathFor(key + ".json");
            return File.Exists(path) ? File.ReadAllText(path) : PlayerPrefs.GetString(key);
        }

        internal static void SavePreference(string key, string json) =>
            AtomicFile.WriteAllText(PracticeFiles.PathFor(key + ".json"), json);

        internal static void Migrate()
        {
            foreach (string key in _keys)
                if (PlayerPrefs.HasKey(key) && !File.Exists(PracticeFiles.PathFor(key + ".json")))
                    SavePreference(key, PlayerPrefs.GetString(key));
        }

        internal static IEnumerable<string> Paths(string directory)
        {
            foreach (var name in _keys.Select(k => k + ".json").Concat(new[] { CLIPS, MARKS, TEMPLATES }))
            {
                var path = Path.Combine(directory, name);
                if (File.Exists(path)) yield return path;
            }
            var ghosts = Path.Combine(directory, GHOSTS);
            if (Directory.Exists(ghosts))
                foreach (string path in Directory.EnumerateFiles(ghosts, "*.txt").OrderBy(p => p, StringComparer.Ordinal))
                    yield return path;
        }

        internal static TrainingArchive Read(string directory)
        {
            GhostReplayStore.Flush();
            var archive = new TrainingArchive();
            long size = 0;
            foreach (var path in Paths(directory))
            {
                size += new FileInfo(path).Length;
                if (size > LIMIT) throw new InvalidDataException(L.T("训练数据超过 32 MiB"));
                string text = File.ReadAllText(path);
                switch (Path.GetFileName(path))
                {
                    case JOURNAL + ".json": archive.Journal = JsonConvert.DeserializeObject<TrainingProgress>(text); break;
                    case PLAN + ".json": archive.Plan = JsonConvert.DeserializeObject<AtlasModesPanel.TodayPlan>(text); break;
                    case LISTS + ".json": archive.Lists = JsonConvert.DeserializeObject<Dictionary<string, HashSet<string>>>(text); break;
                    case MARKS: archive.Marks = JsonConvert.DeserializeObject<Dictionary<string, List<double>>>(text); break;
                    case CLIPS: archive.Clips = JsonConvert.DeserializeObject<List<PracticeClip>>(text); break;
                    case TEMPLATES: archive.Templates = JsonConvert.DeserializeObject<List<PracticeTemplate>>(text); break;
                    default: archive.Ghosts.Add(Path.GetFileNameWithoutExtension(path).ToLowerInvariant(), text); break;
                }
            }
            archive.Validate();
            return archive;
        }

        internal bool Empty => Journal == null && Plan == null && Lists.Count + Clips.Count + Templates.Count + Marks.Count + Ghosts.Count == 0;

        internal byte[] Encode()
        {
            var bytes = ProfileBackupArchive.Utf8.GetBytes(JsonConvert.SerializeObject(this));
            if (bytes.Length > LIMIT) throw new InvalidDataException(L.T("训练数据超过 32 MiB"));
            return bytes;
        }

        internal static TrainingArchive Decode(string json)
        {
            var data = ProfileBackupArchive.Parse(json).ToObject<TrainingArchive>() ?? throw new InvalidDataException();
            data.Validate();
            return data;
        }

        private void Validate()
        {
            bool Counts(int[] values) => values?.Length == SkillCounts.AXES && values.All(n => (uint)n <= 10000000);
            if (Lists == null || Clips == null || Templates == null || Marks == null || Ghosts == null ||
                Lists.Any(x => x.Key.Length is 0 or > 20 || x.Key.IndexOfAny(new[] { '<', '>' }) >= 0 ||
                    x.Key.Any(char.IsControl) || x.Value == null || x.Value.Any(string.IsNullOrEmpty)) ||
                Clips.Any(c => c?.Template == null || string.IsNullOrEmpty(c.Id) || string.IsNullOrEmpty(c.ChartKey) ||
                    !double.IsFinite(c.From) || c.To.HasValue && !double.IsFinite(c.To.Value)) ||
                Templates.Any(t => t == null) || Marks.Any(x => x.Value == null || x.Value.Any(v => !double.IsFinite(v))) ||
                Plan != null && (Plan.Tasks == null || Plan.Tasks.Count > 4 ||
                    Plan.Tasks.Any(t => t?.Chart == null || !double.IsFinite(t.From) || !double.IsFinite(t.To))) ||
                Journal != null && (Journal.Recent == null || Journal.Recent.Count > TrainingProgress.HISTORY_LIMIT ||
                    Journal.Recent.Any(r => r?.Chart == null || !Counts(r.Samples) || !Counts(r.Perfects) ||
                        r.AdvancedSamples != null && !Counts(r.AdvancedSamples) || r.AdvancedPerfects != null && !Counts(r.AdvancedPerfects) ||
                        !double.IsFinite(r.Mean) || !double.IsFinite(r.Spread) || (uint)r.TimingCount > 10000000 ||
                        r.Sections == null || r.Sections.Any(s => s == null || !double.IsFinite(s.Start) ||
                        !double.IsFinite(s.End) || !double.IsFinite(s.Accuracy)))))
                throw new InvalidDataException(L.T("训练档案格式无效"));
            foreach (var entry in Ghosts)
                if (GhostReplayStore.Import(entry.Value).ChartKey != entry.Key)
                    throw new InvalidDataException(L.T("幽灵记录与谱面不匹配"));
        }

        internal bool Merge(TrainingArchive incoming)
        {
            if (incoming == null) return false;
            var before = Encode();
            foreach (var pair in incoming.Lists)
            {
                if (!Lists.TryGetValue(pair.Key, out var list)) Lists[pair.Key] = list = new();
                list.UnionWith(pair.Value);
            }
            var ids = Clips.Select(c => c.Id).ToHashSet();
            Clips.AddRange(incoming.Clips.Where(c => ids.Add(c.Id)));
            var names = Templates.Select(t => t.Name).ToHashSet();
            Templates.AddRange(incoming.Templates.Where(t => names.Add(t.Name)));
            foreach (var pair in incoming.Marks)
            {
                if (!Marks.TryGetValue(pair.Key, out var marks)) Marks[pair.Key] = marks = new();
                Marks[pair.Key] = marks.Concat(pair.Value).Distinct().Take(PracticeMarkerStore.MAX_MARKS).ToList();
            }
            foreach (var pair in incoming.Ghosts)
            {
                var replay = GhostReplayStore.Import(pair.Value);
                if (Ghosts.TryGetValue(pair.Key, out string code))
                {
                    var local = GhostReplayStore.Import(code);
                    if (local.RulesVersion != replay.RulesVersion ? replay.RulesVersion != PlaySessionContext.RULES_VERSION :
                        local.FinalScore >= replay.FinalScore) continue;
                }
                Ghosts[pair.Key] = pair.Value;
            }
            if (Plan == null || incoming.Plan?.Day > Plan.Day) Plan = incoming.Plan;
            if (Journal == null || Journal.Recent.Count == 0) Journal = incoming.Journal ?? Journal;
            else if (incoming.Journal != null)
            {
                var seen = Journal.Recent.Select(r => JsonConvert.SerializeObject(r)).ToHashSet();
                Journal.Recent.AddRange(incoming.Journal.Recent.Where(r => seen.Add(JsonConvert.SerializeObject(r)))
                    .Take(TrainingProgress.HISTORY_LIMIT - Journal.Recent.Count));
            }
            return !before.SequenceEqual(Encode());
        }

        internal void Stage(string directory)
        {
            Directory.CreateDirectory(directory);
            void Put(string name, object value)
            {
                if (value != null) File.WriteAllText(Path.Combine(directory, name), JsonConvert.SerializeObject(value));
            }
            Put(JOURNAL + ".json", Journal);
            Put(PLAN + ".json", Plan);
            Put(LISTS + ".json", Lists);
            Put(CLIPS, Clips);
            Put(TEMPLATES, Templates);
            Put(MARKS, Marks);
            if (Ghosts.Count > 0) Directory.CreateDirectory(Path.Combine(directory, GHOSTS));
            foreach (var ghost in Ghosts)
                File.WriteAllText(Path.Combine(directory, GHOSTS, ghost.Key + ".txt"), ghost.Value);
        }
    }

    public sealed partial class PlayerProfileStore
    {
        private string _legacyTraining;
        internal string TrainingDirectory => Directory.Exists(Path.Combine(_directory, "training-data"))
            ? Path.Combine(_directory, "training-data") : _legacyTraining;
    }
}
