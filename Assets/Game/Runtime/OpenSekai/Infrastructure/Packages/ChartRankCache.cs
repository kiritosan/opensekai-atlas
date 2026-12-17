using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Storage;
using UnityEngine;

namespace OpenSekai.Infrastructure.Packages
{
    // Records live outside imported packages and are keyed by the publisher's chart identity.
    internal static class ChartRankCache
    {
        internal sealed class Verdict
        {
            public string ScoreKey;
            public int Level;
            public bool Ranked;
            public bool UnreadableResponse;
            public string DataHash;

            internal bool Matches(string hash, int level) => Ranked && Level == level && level > 0
                && !string.IsNullOrEmpty(hash) && ScoreKey == hash;

            internal bool SameAs(Verdict other) => other != null && other.ScoreKey == ScoreKey && other.Level == Level
                && other.Ranked == Ranked && other.UnreadableResponse == UnreadableResponse && other.DataHash == DataHash;
        }

        private static readonly Dictionary<string, Verdict> _loaded = new(StringComparer.Ordinal);
        internal static event Action<string> Changed;
        private static readonly Regex _id = new(@"^[1-9][0-9]{0,15}$");
        // UntitledCharts' names are UnCh- and 32 hex digits today. Any other lowercase name of that shape
        // is taken too, so a change of format does not quietly end every Ranked check (P3-16); the key is
        // used as a file name, so only characters safe in one on every file system, and none that differ only
        // in case (iOS's is case-insensitive). Every existing ChartRanks/UnCh-*.json still matches.
        private static readonly Regex _name = new(@"^UnCh-[0-9a-z][0-9a-z_-]{0,63}$");

        internal static string Key(SongPackageSource source)
        {
            if (source?.IsWeb == true)
            {
                string page = WebKey(source.PageUrl);
                string download = WebKey(source.DownloadUrl);
                return page != null && download != null && page != download ? null : page ?? download;
            }
            return source?.SonolusLevelUrl != null
                && SonolusServerAddress.TryParse(source.SonolusLevelUrl, out var server, out var name, out _)
                ? SonolusKey(server, name) : null;
        }

        // A chart page or download link on opensekai.com: the old site's /chart and /download, or the
        // new site's /next/chart (its downloads are signed storage links that carry no ID).
        private static string WebKey(string url)
        {
            if (!SongPackageSource.TryHttps(url, out var uri) || uri.Host != "opensekai.com" || !uri.IsDefaultPort
                || (uri.AbsolutePath != "/chart" && uri.AbsolutePath != "/download" && uri.AbsolutePath != "/next/chart")) return null;
            var ids = uri.Query.TrimStart('?').Split('&').Where(x => x.StartsWith("id=", StringComparison.Ordinal)).ToArray();
            return ids.Length == 1 && _id.IsMatch(ids[0].Substring(3)) ? "os-" + ids[0].Substring(3) : null;
        }

#if UNITY_EDITOR
        /// <summary>Base URL of the editor's sample server, whose charts are looked up like UntitledCharts'. Null in normal use.</summary>
        internal static string CaptureServer { get; set; }
#endif

        internal static string UntitledKey(SonolusServerAddress server, string name) =>
            IsUntitled(server) && name != null && _name.IsMatch(name) ? name : null;

        private static bool IsUntitled(SonolusServerAddress server)
        {
            string url = server?.BaseUrl;
#if UNITY_EDITOR
            if (url != null && url == CaptureServer) return true;
#endif
            return url == "https://untitledcharts.com";
        }

        internal static bool IsSbuga(SonolusServerAddress server) =>
            server?.Host is "sonolus.sbuga.com" or "sonolus.sbuga.com:443";

        /// <summary>A server whose every level is Ranked: Sbuga and sonolus.sekai.best.</summary>
        internal static bool RanksEveryLevel(SonolusServerAddress server) => IsSbuga(server) || SameChart.IsSekaiBest(server);

        /// <summary>Whether the key is one of a server that ranks every level, whose verdict a saved level can restore.</summary>
        internal static bool IsEveryLevelKey(string key) =>
            key != null && (key.StartsWith("sbuga-", StringComparison.Ordinal) || key.StartsWith("sekaibest-", StringComparison.Ordinal));

        internal static string SonolusKey(SonolusServerAddress server, string name)
        {
            if (!RanksEveryLevel(server))
                return UntitledKey(server, name) ?? (CommunityRanks.Find(server, name) != null ? Hashed("community-", server.Key, name) : null);
            if (string.IsNullOrWhiteSpace(name)) return null;
            return IsSbuga(server) ? Hashed("sbuga-", server.Prefix, name) : Hashed("sekaibest-", server.Prefix, name);
        }

        private static string Hashed(string tag, string server, string name)
        {
            using var sha = SHA256.Create();
            byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(server + "/levels/" + Uri.EscapeDataString(name)));
            return tag + BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();
        }

        internal static bool IsRankedLevel(SonolusServerAddress server, SonolusLevel level) =>
            level != null && (RanksEveryLevel(server) || (UntitledKey(server, level.Name) != null && IsStaffRated(level))
                || CommunityRanks.Approves(server, level));

        /// <summary>Whether UntitledCharts' staff rated the level: Staff Pick or Spotlight, both Ranked.</summary>
        internal static bool IsStaffRated(SonolusLevel level) => level?.Tags?.Any(tag => StaffRating(tag) != null) == true;

        /// <summary>
        /// The staff rating an UntitledCharts tag marks, as shown: 精选 (Staff Pick, a trophy) or
        /// 聚光推荐 (Spotlight, an award); null for any other tag.
        /// </summary>
        internal static string StaffRating(SonolusTag tag) =>
            tag == null ? null
            : tag.Icon == "trophy" && (string.IsNullOrEmpty(tag.Title) || string.Equals(tag.Title, "Staff Pick", StringComparison.OrdinalIgnoreCase)) ? L.T("精选") // L10N: UntitledCharts 的 Staff Pick 评级，译文写原文 Staff Pick
            : tag.Icon == "award" && (string.IsNullOrEmpty(tag.Title) || string.Equals(tag.Title, "Spotlight", StringComparison.OrdinalIgnoreCase)) ? L.T("聚光推荐") // L10N: UntitledCharts 的 Spotlight 评级，译文写原文 Spotlight
            : null;

        internal static Verdict FromLevel(SonolusServerAddress server, SonolusLevel level, string scoreKey)
        {
            return new Verdict
            {
                Ranked = IsRankedLevel(server, level), Level = (int)Math.Round(level.Rating), DataHash = level.Data?.Hash,
                ScoreKey = scoreKey
            };
        }

        internal static Verdict FromWeb(string zone, int level, string hash)
        {
            if (level <= 0 || (zone != "quality" && zone != "abstract" && zone != "beginner")) return null;
            return new Verdict { Ranked = zone == "quality", Level = level, ScoreKey = hash };
        }

        internal static Verdict FromUnreadableResponse(string hash, int level) =>
            new() { ScoreKey = hash, Level = level, UnreadableResponse = true };

        /// <param name="zone">The publisher's label the download page carried; null when none came with it.</param>
        internal static void RecordWebDownload(string key, string zone, int publishedLevel, string hash, int installedLevel)
        {
            if (zone == null)
            {
                // No labels came with the download (how the site redirected it): nothing is known yet, which
                // is not an unreadable answer. It stays to be checked, rather than Unranked for good (R-I11).
                Forget(key);
                return;
            }

            Save(key, FromWeb(zone, publishedLevel, hash) ?? FromUnreadableResponse(hash, installedLevel));
        }

        private static string PathOf(string key) => Path.Combine(Application.persistentDataPath, "ChartRanks", key + ".json");

        internal static Verdict Read(string key)
        {
            if (key == null) return null;
            if (_loaded.TryGetValue(key, out var known)) return known;
            try
            {
                string path = PathOf(key);
                known = File.Exists(path) ? JsonConvert.DeserializeObject<Verdict>(File.ReadAllText(path)) : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                Debug.LogWarning("[Ranked] " + e.Message);
            }
            return _loaded[key] = known;
        }

        /// <summary>Drops what is known about <paramref name="key"/>, so it reads as not checked yet.</summary>
        internal static void Forget(string key)
        {
            if (key == null) return;
            _loaded[key] = null;
            try { File.Delete(PathOf(key)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Debug.LogWarning("[Ranked] " + e.Message); }
            Changed?.Invoke(key);
        }

        internal static void Save(string key, Verdict verdict)
        {
            if (key == null || verdict == null) return;
            // Seeing the same verdict again, as on each visit to an installed chart's page, writes and redraws nothing.
            if (verdict.SameAs(Read(key))) return;
            _loaded[key] = verdict;
            try { AtomicFile.WriteAllText(PathOf(key), JsonConvert.SerializeObject(verdict)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Debug.LogWarning("[Ranked] " + e.Message); }
            Changed?.Invoke(key);
        }
    }
}
