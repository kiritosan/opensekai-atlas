using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// <c>SameCharts.json</c> keeps which chart each score key is, and every run is grouped by it alone, so one score
    /// key is always one chart whatever names the servers give it. The servers' names are trusted but can be wrong:
    /// a server's newer answer (a download, a visit to the level's page, 检查) replaces the entry, while what is only
    /// remembered (an installed copy, the <c>chartGroup</c> a run recorded, a backup) fills in what is missing.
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

        // The file is there but has not been read (in use, or damaged and not yet renamed): it is never written over.
        private static bool _unread;

        // What the server answered meanwhile. Unlike the rest of what was learned, it outranks the file once that is read.
        private static readonly Dictionary<string, string> _answered = new(StringComparer.Ordinal);

        // The last write failed or waits for the file to be read; the next Learn tries again.
        private static bool _unsaved;

        /// <summary>Raised on the main thread after <see cref="Learn(IEnumerable{KeyValuePair{string, string}}, bool)"/> changed the aliases.</summary>
        internal static event Action Changed;

        /// <summary>Where the aliases are kept; set by tests, the app's data folder otherwise.</summary>
        internal static string FilePath
        {
            get => _path ??= Path.Combine(Application.persistentDataPath, FILE_NAME);
            set
            {
                _path = value;
                _aliases = null;
                _unread = false;
                _unsaved = false;
                _answered.Clear();
                _revision++;
            }
        }

        /// <summary>Goes up each time an alias is added or replaced, so the scores grouped by the old set can be grouped again.</summary>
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
        internal static IReadOnlyDictionary<string, string> Aliases
        {
            get
            {
                if (_aliases != null) return _aliases;
                var read = Load(FilePath);
                _unread = read == null;
                return _aliases = read ?? new Dictionary<string, string>(StringComparer.Ordinal);
            }
        }

        /// <summary>The aliases already loaded, or none: for code that may run off the main thread.</summary>
        internal static IReadOnlyDictionary<string, string> Loaded => _aliases ?? _empty;

        /// <summary>What a score key is grouped under: its chart key when it has one, the score key itself otherwise.</summary>
        internal static string Resolve(IReadOnlyDictionary<string, string> aliases, string scoreKey) =>
            scoreKey != null && aliases != null && aliases.TryGetValue(scoreKey, out string key) ? key : scoreKey;

        /// <param name="replace">The server has just said so; what is only remembered does not replace a known chart.</param>
        internal static void Learn(string scoreKey, string chartKey, bool replace = false) =>
            Learn(new[] { new KeyValuePair<string, string>(scoreKey, chartKey) }, replace);

        /// <summary>Learns the verdict's score key when it says that is the level's Ranked chart.</summary>
        /// <param name="replace">The verdict comes from the server's answer just now, not from files kept on this device.</param>
        internal static void Learn(SonolusServerAddress server, string levelName, ChartRankCache.Verdict verdict, bool replace)
        {
            if (verdict is { Ranked: true } && !string.IsNullOrEmpty(verdict.ScoreKey))
                Learn(verdict.ScoreKey, KeyOf(server, levelName), replace);
        }

        /// <summary>
        /// Adds the pairs not yet known, and with <paramref name="replace"/> also corrects the known ones; saved in one write.
        /// Call it on the main thread.
        /// </summary>
        internal static void Learn(IEnumerable<KeyValuePair<string, string>> pairs, bool replace = false)
        {
            IReadOnlyDictionary<string, string> current = Aliases;
            Dictionary<string, string> next = null;
            foreach (var pair in pairs)
            {
                if (string.IsNullOrEmpty(pair.Key) || string.IsNullOrEmpty(pair.Value)) continue;
                if (replace && _unread) _answered[pair.Key] = pair.Value;
                if ((next ?? current).TryGetValue(pair.Key, out string known) && (!replace || known == pair.Value)) continue;
                next ??= new Dictionary<string, string>(current, StringComparer.Ordinal);
                next[pair.Key] = pair.Value;
            }
            if (next != null)
            {
                _aliases = next;
                _revision++;
            }
            else if (!_unsaved) return;
            if (Save() || next != null) Changed?.Invoke();
        }

        /// <returns>Whether the aliases changed, because a file that could not be read before now was.</returns>
        private static bool Save()
        {
            bool joined = false;
            _unsaved = true;
            if (_unread)
            {
                var read = Load(FilePath);
                if (read == null) return false;
                // The server's answers first, then the file, then what was only remembered while the file was out of reach.
                _aliases = With(With(new Dictionary<string, string>(_answered, StringComparer.Ordinal), read), _aliases);
                _unread = false;
                _answered.Clear();
                _revision++;
                joined = true;
            }
            try
            {
                AtomicFile.WriteAllText(FilePath, JsonConvert.SerializeObject(_aliases), durable: true);
                _unsaved = false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Kept in memory for this run; a play records its chart key itself, and the library learns the rest again.
                Debug.LogWarning("[SameChart] " + e.Message);
            }
            return joined;
        }

        /// <summary><paramref name="aliases"/>, plus the pairs of <paramref name="more"/> whose score key it does not know. Changes neither.</summary>
        internal static IReadOnlyDictionary<string, string> With(
            IReadOnlyDictionary<string, string> aliases, IReadOnlyDictionary<string, string> more)
        {
            Dictionary<string, string> both = null;
            if (more != null)
                foreach (var pair in more)
                    if (!aliases.ContainsKey(pair.Key))
                        (both ??= new Dictionary<string, string>(aliases, StringComparer.Ordinal))[pair.Key] = pair.Value;
            return both ?? aliases;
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

        /// <summary>
        /// The saved aliases: empty when there are none, or when the file was damaged and is now set aside as
        /// <c>SameCharts.json.corrupt-&lt;time&gt;</c>. Null when the file is still in place and could not be read.
        /// </summary>
        private static IReadOnlyDictionary<string, string> Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return new Dictionary<string, string>(StringComparer.Ordinal);
                var aliases = Decode(File.ReadAllText(path));
                if (aliases != null) return aliases;
                string aside = path + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
                File.Move(path, aside);
                Debug.LogWarning("[SameChart] " + FILE_NAME + " could not be read and was set aside as " + Path.GetFileName(aside));
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning("[SameChart] " + e.Message);
                return null;
            }
        }

        /// <summary>Reads a saved table, in the app's folder or a player backup; null when it is not one.</summary>
        internal static IReadOnlyDictionary<string, string> Decode(string json)
        {
            Dictionary<string, string> read;
            try { read = JsonConvert.DeserializeObject<Dictionary<string, string>>(json); }
            catch (JsonException) { return null; }
            if (read == null) return null;
            var aliases = new Dictionary<string, string>(read.Count, StringComparer.Ordinal);
            foreach (var pair in read)
                if (!string.IsNullOrEmpty(pair.Key) && !string.IsNullOrEmpty(pair.Value)) aliases[pair.Key] = pair.Value;
            return aliases;
        }
    }
}
