using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using OpenSekai.Shared.Storage;
using UnityEngine;

namespace OpenSekai.App.Playback
{
    internal static class GhostReplayStore
    {
        private const string PREFIX = "AtlasGhost/1:";
        private const int MAX_CODE = 250000;
        private static readonly object _gate = new object();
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
                throw new FormatException("剪贴板里没有有效的幽灵记录。");
            using var text = new StringReader(code.Substring(PREFIX.Length));
            using var reader = new JsonTextReader(text) { MaxDepth = 4 };
            var json = JObject.Load(reader);
            if (reader.Read() || json["scores"] is not JArray scores || json["combos"] is not JArray combos
                || scores.Count > GhostReplay.MAX_SAMPLES || combos.Count > GhostReplay.MAX_SAMPLES
                || scores.Any(value => value.Type != JTokenType.Integer) || combos.Any(value => value.Type != JTokenType.Integer))
                throw new FormatException("幽灵记录中的采样不完整。");
            return new GhostReplay((string)json["chart"], (int)json["rules"], scores.Values<int>().ToArray(),
                combos.Values<int>().ToArray());
        }

        internal static Task<GhostReplay> ReadBest(string chartKey)
        {
            string path = PathFor(chartKey);
            return Task.Run(() => Read(path));
        }

        internal static string DescribeChallenge(PlayResult result, string separator)
        {
            if (result.GhostReplay == null || result.GhostOpponent == null) return string.Empty;
            var comparison = result.GhostReplay.Compare(result.GhostOpponent);
            string lead = comparison.OvertakeMs is long time
                ? "最近一次进入领先 " + TimeSpan.FromMilliseconds(time).ToString(@"mm\:ss")
                : "最大落后 " + (-comparison.PeakDeficit).ToString("N0");
            return $"幽灵分差 {comparison.FinalDelta:+#,0;-#,0;0}" + separator + lead;
        }

        internal static void Record(PlayResult result)
        {
            if (result.GhostOpponent != null) LastChallenge = result;
            if (result.GhostReplay is not GhostReplay replay) return;
            string path = PathFor(replay.ChartKey);
            Task.Run(() =>
            {
                try
                {
                    lock (_gate)
                    {
                        var old = Read(path);
                        if (old != null && old.Matches(replay.ChartKey, replay.RulesVersion) && old.FinalScore >= replay.FinalScore) return;
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        AtomicFile.WriteAllText(path, Export(replay));
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Debug.LogWarning("[Ghost] 无法保存幽灵记录：" + error.Message);
                }
            });
        }

        private static string PathFor(string chartKey)
        {
            if (chartKey?.Length != 64 || !chartKey.All(Uri.IsHexDigit))
                throw new ArgumentException("Invalid chart key.", nameof(chartKey));
            return Path.Combine(DirectoryOverride ?? Path.Combine(Application.persistentDataPath, "AtlasGhosts"),
                chartKey.ToLowerInvariant() + ".txt");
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
