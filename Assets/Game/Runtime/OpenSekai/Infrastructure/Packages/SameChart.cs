using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Storage;
using UnityEngine;

namespace OpenSekai.Infrastructure.Packages
{
    /// <summary>
    /// One chart published by more than one server: Sbuga and sonolus.sekai.best both serve Project SEKAI's charts,
    /// in their own engines' data, so the same chart has a different score key on each. Best 30 and the stored
    /// scores count it as one chart, under the key <see cref="KeyOf(SonolusServerAddress, string)"/> gives.
    /// A play records that key (<c>chartGroup</c>); a play written before it existed is matched through the
    /// score keys the game has seen verified as such a chart, kept in <c>SameCharts.json</c>.
    /// </summary>
    internal static class SameChart
    {
        private const string FILE_NAME = "SameCharts.json";

        // <prefix>-<music>-<vocal>-<difficulty>. A chart belongs to a music and a difficulty; the vocal changes only
        // the audio, and both servers serve the same chart data for every vocal of a music (checked 2026-12-09).
        private static readonly Regex _sbuga = new(@"^sss-([1-9][0-9]{0,8})-[0-9]{1,9}-(easy|normal|hard|expert|master|append)$");
        private static readonly Regex _sekaiBest = new(@"^sekai-best-([1-9][0-9]{0,8})-[0-9]{1,9}-(easy|normal|hard|expert|master|append)$");
        private static readonly IReadOnlyDictionary<string, string> _empty = new Dictionary<string, string>(StringComparer.Ordinal);

        // Replaced whole, never changed in place: a worker reading the history holds the copy it was given.
        private static volatile IReadOnlyDictionary<string, string> _aliases;
        private static int _revision;
        private static string _path;

        /// <summary>Where the aliases are kept; set by tests, the app's data folder otherwise.</summary>
        internal static string FilePath
        {
            get => _path ??= Path.Combine(Application.persistentDataPath, FILE_NAME);
            set
            {
                _path = value;
                _aliases = null;
                _revision++;
            }
        }

        /// <summary>Goes up each time an alias is added, so the scores grouped by the old set can be grouped again.</summary>
        internal static int Revision => _revision;

        internal static bool IsSekaiBest(SonolusServerAddress server) =>
            server?.Host is "sonolus.sekai.best" or "sonolus.sekai.best:443";

        /// <summary>The key both servers' copies of a chart share; null for any other server or level.</summary>
        internal static string KeyOf(SonolusServerAddress server, string levelName)
        {
            if (levelName == null) return null;
            Regex pattern = ChartRankCache.IsSbuga(server) ? _sbuga : IsSekaiBest(server) ? _sekaiBest : null;
            Match match = pattern?.Match(levelName);
            return match is { Success: true } ? "pjsk-" + match.Groups[1].Value + "-" + match.Groups[2].Value : null;
        }

        internal static string KeyOf(SongPackageSource source) =>
            source?.SonolusServerUrl != null && SonolusServerAddress.TryParse(source.SonolusServerUrl, out var server, out _, out _)
                ? KeyOf(server, source.SonolusLevelName) : null;

        /// <summary>
        /// The aliases as now known, score key to chart key; loads the file on first use, so call it on the main thread.
        /// </summary>
        internal static IReadOnlyDictionary<string, string> Aliases => _aliases ??= Load(FilePath);

        /// <summary>The aliases already loaded, or none: for code that may run off the main thread.</summary>
        internal static IReadOnlyDictionary<string, string> Loaded => _aliases ?? _empty;

        /// <summary>What a score key is grouped under: its chart key when it has one, the score key itself otherwise.</summary>
        internal static string Resolve(IReadOnlyDictionary<string, string> aliases, string scoreKey, string chartGroup = null)
        {
            if (!string.IsNullOrEmpty(chartGroup)) return chartGroup;
            return scoreKey != null && aliases != null && aliases.TryGetValue(scoreKey, out string key) ? key : scoreKey;
        }

        /// <summary>Records that <paramref name="scoreKey"/> is this server's verified copy of the chart.</summary>
        internal static void Learn(string scoreKey, string chartKey) =>
            Learn(new[] { new KeyValuePair<string, string>(scoreKey, chartKey) });

        /// <summary>Learns <paramref name="scoreKey"/> when the verdict says it is the level's Ranked chart.</summary>
        internal static void Learn(SonolusServerAddress server, string levelName, ChartRankCache.Verdict verdict)
        {
            if (verdict is { Ranked: true } && !string.IsNullOrEmpty(verdict.ScoreKey))
                Learn(verdict.ScoreKey, KeyOf(server, levelName));
        }

        /// <summary>Adds the pairs not yet known and saves them in one write. A score key keeps the first chart it was given.</summary>
        internal static void Learn(IEnumerable<KeyValuePair<string, string>> pairs)
        {
            IReadOnlyDictionary<string, string> current = Aliases;
            Dictionary<string, string> next = null;
            foreach (var pair in pairs)
            {
                if (string.IsNullOrEmpty(pair.Key) || string.IsNullOrEmpty(pair.Value) || current.ContainsKey(pair.Key)
                    || next?.ContainsKey(pair.Key) == true) continue;
                if (next == null)
                {
                    next = new Dictionary<string, string>(current.Count + 1, StringComparer.Ordinal);
                    foreach (var known in current) next[known.Key] = known.Value;
                }
                next[pair.Key] = pair.Value;
            }
            if (next == null) return;
            _aliases = next;
            _revision++;
            try { AtomicFile.WriteAllText(FilePath, JsonConvert.SerializeObject(next)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Kept in memory for this run; a play records its chart key itself, and the library learns the rest again.
                Debug.LogWarning("[SameChart] " + e.Message);
            }
        }

        /// <summary>
        /// Learns the installed copies whose Ranked verdict names their score key: how plays from before chart keys
        /// were recorded find their chart. Reads each such copy's verdict once; call it on the main thread.
        /// </summary>
        internal static void LearnInstalled(IReadOnlyList<SongPackageItem> items)
        {
            if (items == null) return;
            IReadOnlyDictionary<string, string> known = Aliases;
            List<KeyValuePair<string, string>> found = null;
            for (int i = 0; i < items.Count; i++)
            {
                SongPackageItem item = items[i];
                if (item == null || string.IsNullOrEmpty(item.ScoreKey) || item.RankKey == null || known.ContainsKey(item.ScoreKey)) continue;
                string chart = KeyOf(item.Source);
                if (chart == null) continue;
                ChartRankCache.Verdict verdict = ChartRankCache.Read(item.RankKey);
                if (verdict is { Ranked: true } && verdict.ScoreKey == item.ScoreKey)
                    (found ??= new List<KeyValuePair<string, string>>()).Add(new KeyValuePair<string, string>(item.ScoreKey, chart));
            }
            if (found != null) Learn(found);
        }

        private static IReadOnlyDictionary<string, string> Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    var read = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(path));
                    if (read != null) return new Dictionary<string, string>(read, StringComparer.Ordinal);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                Debug.LogWarning("[SameChart] " + e.Message);
            }
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }
}
