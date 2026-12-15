using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using OpenSekai.Shared.Storage;
using UnityEngine;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.Playback
{
    internal static class GhostReplayStore
    {
        private const string PREFIX = "AtlasGhost/1:";
        private const int MAX_CODE = 250000;
        private static readonly object _gate = new object();
        private static Task _saveQueue = Task.CompletedTask;
        internal static string DirectoryOverride { get; set; }
        internal static PlayResult LastChallenge { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            DirectoryOverride = null;
            LastChallenge = null;
        }

        internal static string Export(GhostReplay replay) => PREFIX + JsonConvert.SerializeObject(new
        {
            chart = replay.ChartKey,
            rules = replay.RulesVersion,
            scores = replay.Scores,
            combos = replay.Combos
        }, Formatting.None);

        internal static GhostReplay Import(string code)
        {
            if (code == null || code.Length > MAX_CODE || !code.StartsWith(PREFIX, StringComparison.Ordinal))
                throw new FormatException(L.T("剪贴板里没有有效的幽灵记录。"));
            using var text = new StringReader(code.Substring(PREFIX.Length));
            using var reader = new JsonTextReader(text) { MaxDepth = 4 };
            var json = JObject.Load(reader);
            if (reader.Read() || json["scores"] is not JArray scores || json["combos"] is not JArray combos
                || scores.Count > GhostReplay.MAX_SAMPLES || combos.Count > GhostReplay.MAX_SAMPLES
                || scores.Any(value => value.Type != JTokenType.Integer) || combos.Any(value => value.Type != JTokenType.Integer))
                throw new FormatException(L.T("幽灵记录中的采样不完整。"));
            return new GhostReplay((string)json["chart"], (int)json["rules"], scores.Values<int>().ToArray(),
                combos.Values<int>().ToArray());
        }

        internal static Task<GhostReplay> ReadBest(string chartKey)
        {
            string path = PathFor(chartKey);
            return ReadAfterSaving(() => Read(path));
        }

        internal static Task<Dictionary<string, GhostReplay>> ReadLibraryBests(IEnumerable<string> chartKeys,
            CancellationToken token)
        {
            string directory = GhostDirectory;
            var keys = new HashSet<string>(chartKeys, StringComparer.OrdinalIgnoreCase);
            return ReadAfterSaving(() =>
            {
                var bests = new Dictionary<string, GhostReplay>(StringComparer.OrdinalIgnoreCase);
                if (keys.Count == 0 || !Directory.Exists(directory)) return bests;
                foreach (string path in Directory.EnumerateFiles(directory, "*.txt"))
                {
                    token.ThrowIfCancellationRequested();
                    string key = Path.GetFileNameWithoutExtension(path);
                    if (!keys.Contains(key)) continue;
                    var replay = Read(path);
                    if (replay?.Matches(key, PlaySessionContext.RULES_VERSION) == true
                        && (!bests.TryGetValue(key, out var current) || replay.FinalScore > current.FinalScore))
                        bests[key] = replay;
                }
                return bests;
            }, token);
        }

        internal static void Flush()
        {
            Task pending;
            lock (_gate) pending = _saveQueue;
            pending.GetAwaiter().GetResult();
        }

        private static async Task<T> ReadAfterSaving<T>(Func<T> read, CancellationToken token = default)
        {
            // Opening the page next to a just-finished result should see that result's saved replay.
            Task pending;
            lock (_gate) pending = _saveQueue;
            await pending.ConfigureAwait(false);
            return await Task.Run(read, token).ConfigureAwait(false);
        }

        internal static string DescribeChallenge(PlayResult result, string separator)
        {
            if (result.GhostReplay == null || result.GhostOpponent == null ||
                !result.GhostReplay.Matches(result.GhostOpponent.ChartKey, result.GhostOpponent.RulesVersion)) return string.Empty;
            var comparison = result.GhostReplay.Compare(result.GhostOpponent);
            string lead = comparison.OvertakeMs is long time
                ? L.T("最近一次进入领先 {0}", TimeSpan.FromMilliseconds(time).ToString(@"mm\:ss"))
                : L.T("最大落后 {0}", (-comparison.PeakDeficit).ToString("N0"));
            return L.T("幽灵分差 {0}", comparison.FinalDelta.ToString("+#,0;-#,0;0")) + separator + lead;
        }

        internal static void Record(PlayResult result)
        {
            if (result.GhostOpponent != null) LastChallenge = result;
            if (result.GhostReplay is not GhostReplay replay) return;
            string path = PathFor(replay.ChartKey);
            lock (_gate) _saveQueue = _saveQueue.ContinueWith(_ => Save(path, replay), TaskScheduler.Default);
        }

        private static void Save(string path, GhostReplay replay)
        {
            try
            {
                var old = Read(path);
                if (old?.Matches(replay.ChartKey, replay.RulesVersion) == true && old.FinalScore >= replay.FinalScore) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                AtomicFile.WriteAllText(path, Export(replay));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning("[Ghost] 无法保存幽灵记录：" + error.Message);
            }
        }

        private static string GhostDirectory => DirectoryOverride ?? PracticeFiles.PathFor("AtlasGhosts");

        private static string PathFor(string chartKey)
        {
            if (!GhostReplay.IsChartKeyValid(chartKey))
                throw new ArgumentException("Invalid chart key.", nameof(chartKey));
            return Path.Combine(GhostDirectory, chartKey.ToLowerInvariant() + ".txt");
        }

        private static GhostReplay Read(string path)
        {
            try
            {
                var file = new FileInfo(path);
                return file.Exists && file.Length <= MAX_CODE ? Import(File.ReadAllText(path)) : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
                or FormatException or ArgumentException or OverflowException)
            {
                return null;
            }
        }
    }
}
