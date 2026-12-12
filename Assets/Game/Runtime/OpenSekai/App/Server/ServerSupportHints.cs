using OpenSekai.Shared.Storage;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OpenSekai.App.Server
{
    /// <summary>
    /// Counts the days the player opens each Sonolus server, and says when to suggest once that the server is run by
    /// someone who pays for it: on the <see cref="HINT_DAY"/>th different day, once per server, ever. Days rather than
    /// visits, so going back and forth on one evening does not count as being a regular. Kept apart from the server list
    /// (<c>persistentDataPath/server-visits.json</c>), keyed by address, so a renamed or re-added server keeps its count.
    /// </summary>
    public sealed class ServerSupportHints
    {
        /// <summary>The day, counted in different days the server was opened, the hint shows on.</summary>
        internal const int HINT_DAY = 5;

        /// <summary>Servers remembered at most; past it the one opened longest ago is forgotten.</summary>
        internal const int MAX_SERVERS = 256;

        private const string FILE_NAME = "server-visits.json";
        private const string DAY_FORMAT = "yyyy-MM-dd";

        private static ServerSupportHints _shared;
        private readonly string _path;
        private readonly Dictionary<string, Visits> _servers = new Dictionary<string, Visits>(StringComparer.Ordinal);

        public ServerSupportHints(string directory)
        {
            _path = Path.Combine(directory, FILE_NAME);
            Load();
        }

        public static ServerSupportHints Shared => _shared ?? (_shared = new ServerSupportHints(Application.persistentDataPath));

        /// <summary>
        /// Counts <paramref name="today"/> for the server at <paramref name="address"/> (a second visit on one day counts
        /// nothing) and returns whether this visit is the one to show the hint on. With <paramref name="allowHint"/> off
        /// (the player turned hints off) days are still counted but no hint is due, and none is used up: it
        /// shows on the next visit with hints on, even later the same day.
        /// </summary>
        public bool RecordVisit(string address, DateTime today, bool allowHint)
        {
            string key = KeyOf(address);
            if (key == null) return false;

            string day = today.ToString(DAY_FORMAT, CultureInfo.InvariantCulture);
            _servers.TryGetValue(key, out Visits visits);
            bool newDay = visits.LastDay != day;
            if (newDay)
            {
                visits.Days = Math.Min(visits.Days + 1, int.MaxValue - 1);
                visits.LastDay = day;
            }

            bool hint = allowHint && !visits.Hinted && visits.Days >= HINT_DAY;
            if (!newDay && !hint) return false;

            visits.Hinted |= hint;
            _servers[key] = visits;
            Forget();
            Save();
            return hint;
        }

        internal int DaysOf(string address) => KeyOf(address) is string key && _servers.TryGetValue(key, out Visits visits) ? visits.Days : 0;

        private static string KeyOf(string address)
        {
            string key = address?.Trim().TrimEnd('/').ToLowerInvariant();
            return string.IsNullOrEmpty(key) ? null : key;
        }

        private void Forget()
        {
            while (_servers.Count > MAX_SERVERS)
            {
                string oldest = null;
                string oldestDay = null;
                foreach (KeyValuePair<string, Visits> entry in _servers)
                {
                    if (oldest == null || string.CompareOrdinal(entry.Value.LastDay, oldestDay) < 0)
                    {
                        oldest = entry.Key;
                        oldestDay = entry.Value.LastDay;
                    }
                }

                _servers.Remove(oldest);
            }
        }

        private void Load()
        {
            if (!File.Exists(_path)) return;
            try
            {
                if (!(JToken.Parse(File.ReadAllText(_path)) is JObject root) || !(root["servers"] is JObject servers)) return;
                foreach (JProperty server in servers.Properties())
                {
                    if (!(server.Value is JObject value) || KeyOf(server.Name) is not string key) continue;
                    var visits = new Visits
                    {
                        Days = value["days"]?.Type == JTokenType.Integer ? Math.Max(0, (int)Math.Min((long)value["days"], int.MaxValue - 1)) : 0,
                        LastDay = value["last"]?.Type == JTokenType.String ? (string)value["last"] : null,
                        Hinted = value["hinted"]?.Type == JTokenType.Boolean && (bool)value["hinted"]
                    };
                    _servers[key] = visits;
                }

                Forget();
            }
            catch (Exception exception)
            {
                // Only a count of days is lost: start again rather than stop the server page.
                Debug.LogWarning("[Servers] Could not read the server visit days: " + exception.Message);
                _servers.Clear();
            }
        }

        private void Save()
        {
            var servers = new JObject();
            foreach (KeyValuePair<string, Visits> entry in _servers)
            {
                servers[entry.Key] = new JObject
                {
                    ["days"] = entry.Value.Days,
                    ["last"] = entry.Value.LastDay,
                    ["hinted"] = entry.Value.Hinted
                };
            }

            try
            {
                AtomicFile.WriteAllText(_path, new JObject { ["version"] = 1, ["servers"] = servers }.ToString(Formatting.Indented));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Servers] Could not save the server visit days: " + exception.Message);
            }
        }

        private struct Visits
        {
            internal int Days;
            internal string LastDay;
            internal bool Hinted;
        }
    }
}
