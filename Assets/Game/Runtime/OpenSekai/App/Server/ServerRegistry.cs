using OpenSekai.Shared.Storage;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.App.Server
{
    /// <summary>How the game talks to a server.</summary>
    public enum ServerKind
    {
        /// <summary>A Sonolus server, browsed with the game's own pages.</summary>
        Sonolus,

        /// <summary>A chart website, opened in the system WebView; its downloads import themselves.</summary>
        WebView
    }

    /// <summary>One saved server.</summary>
    public sealed class ServerEntry
    {
        public ServerEntry(string id, ServerKind kind, string name, string address)
        {
            Id = id;
            Kind = kind;
            Name = name;
            Address = address;
        }

        public string Id { get; }
        public ServerKind Kind { get; internal set; }
        public string Name { get; internal set; }

        /// <summary>For Sonolus, the server's base address; for a website, the HTTPS page it opens on.</summary>
        public string Address { get; internal set; }

        internal JObject AdvancedSearch { get; set; }

        /// <summary>
        /// The server settings the player chose (<c>{ "type": "#configuration", "values": { query: value } }</c>), sent with
        /// every request to the server; null while they are the server's defaults.
        /// </summary>
        internal JObject Configuration { get; set; }

        /// <summary>
        /// The server's own card, kept from <c>/info</c> (<see cref="SonolusServerInfo.CardOf"/>): read when the server was
        /// added, and used for its notice strip, announcements and settings instead of asking again. Null for a website,
        /// and for a Sonolus server whose card could not be read.
        /// </summary>
        internal JObject Card { get; set; }

        /// <summary>
        /// The card was asked for once, whether or not it came. A server saved before cards were kept has neither, and is
        /// asked once the first time it is opened; after that only the player's taps ask again, while the card is missing.
        /// </summary>
        internal bool CardRequested { get; set; }

        /// <summary>A copy to save in place of this entry, every field carried over.</summary>
        internal ServerEntry Copy() => new ServerEntry(Id, Kind, Name, Address)
        {
            AdvancedSearch = AdvancedSearch,
            Configuration = Configuration,
            Card = Card,
            CardRequested = CardRequested
        };

        /// <summary>The saved server settings as query parameters, in the order saved; empty when there are none.</summary>
        internal List<KeyValuePair<string, string>> ConfigurationQuery
        {
            get
            {
                var query = new List<KeyValuePair<string, string>>();
                if (Configuration?["values"] is JObject values)
                {
                    foreach (JProperty value in values.Properties())
                    {
                        if (value.Value is JValue text && text.Type == JTokenType.String)
                        {
                            query.Add(new KeyValuePair<string, string>(value.Name, (string)text));
                        }
                    }
                }

                return query;
            }
        }

        /// <summary>The host shown under the name.</summary>
        public string DisplayAddress
        {
            get
            {
                if (Uri.TryCreate(Address, UriKind.Absolute, out Uri uri))
                {
                    return uri.Host + uri.AbsolutePath.TrimEnd('/');
                }

                return Address;
            }
        }
    }

    /// <summary>
    /// The servers the player added. The game ships with none: the list starts empty and every
    /// server is one the player chose. Saved as JSON in the app's data folder; read and written by
    /// hand rather than by reflection so IL2CPP stripping cannot break it.
    /// </summary>
    public sealed class ServerRegistry
    {
        private const string FILE_NAME = "servers.json";

        private static ServerRegistry _shared;
        private readonly string _path;
        private readonly List<ServerEntry> _servers = new List<ServerEntry>();

        public ServerRegistry(string directory)
        {
            _path = Path.Combine(directory, FILE_NAME);
            Load();
        }

        public static ServerRegistry Shared => _shared ?? (_shared = new ServerRegistry(Application.persistentDataPath));

        public event Action Changed;

        private void RaiseChanged() => Changed?.Invoke();

        public IReadOnlyList<ServerEntry> Servers => _servers;

        public ServerEntry Find(string id) => _servers.Find(server => server.Id == id);

        /// <summary>
        /// Checks and adds a server. Sonolus addresses are normalized (share links and
        /// <c>sonolus://</c> links reduce to their server); a website must be HTTPS.
        /// </summary>
        /// <param name="error">Why it was refused, for the UI.</param>
        /// <param name="card">A Sonolus server's card, as read to check the address (<see cref="SonolusClient.GetServerCardAsync"/>).</param>
        public ServerEntry TryAdd(ServerKind kind, string name, string address, out string error, JObject card = null)
        {
            string normalized = Normalize(kind, address, null, out error);
            if (normalized == null)
            {
                return null;
            }

            bool sonolus = kind == ServerKind.Sonolus;
            var entry = new ServerEntry("user-" + Guid.NewGuid().ToString("N").Substring(0, 12), kind, TitleOf(name, normalized), normalized)
            {
                Card = sonolus ? card : null,
                CardRequested = sonolus && card != null
            };
            var updated = new List<ServerEntry>(_servers) { entry };
            if (!TrySave(updated, out error))
            {
                return null;
            }

            _servers.Add(entry);
            RaiseChanged();
            return entry;
        }

        public bool TryRename(ServerEntry entry, string name, out string error)
        {
            int index = _servers.IndexOf(entry);
            error = null;
            if (index < 0 || string.IsNullOrWhiteSpace(name))
            {
                error = index < 0 ? L.T("服务器已不在列表中。") : L.T("请输入服务器名称。");
                return false;
            }

            string title = name.Trim();
            if (entry.Name == title)
            {
                return true;
            }

            var updated = new List<ServerEntry>(_servers);
            ServerEntry renamed = entry.Copy();
            renamed.Name = title;
            updated[index] = renamed;
            if (!TrySave(updated, out error))
            {
                return false;
            }

            entry.Name = title;
            RaiseChanged();
            return true;
        }

        /// <summary>
        /// Changes a saved server's type, name and address in place, keeping its place in the list.
        /// Its saved filters, settings and card stay only while it is still the same server; a card read for the new
        /// address (<paramref name="card"/>) takes the old one's place.
        /// </summary>
        public bool TryUpdate(ServerEntry entry, ServerKind kind, string name, string address, out string error, JObject card = null)
        {
            int index = _servers.IndexOf(entry);
            if (index < 0)
            {
                error = L.T("服务器已不在列表中。");
                return false;
            }

            string normalized = Normalize(kind, address, entry, out error);
            if (normalized == null)
            {
                return false;
            }

            string title = TitleOf(name, normalized);
            bool same = entry.Kind == kind && SameAddress(entry.Address, normalized);
            JObject search = same ? entry.AdvancedSearch : null;
            JObject configuration = same ? entry.Configuration : null;
            bool sonolus = kind == ServerKind.Sonolus;
            JObject kept = !sonolus ? null : card ?? (same ? entry.Card : null);
            bool requested = sonolus && (card != null || (same && entry.CardRequested));
            var updated = new List<ServerEntry>(_servers);
            updated[index] = new ServerEntry(entry.Id, kind, title, normalized)
            {
                AdvancedSearch = search, Configuration = configuration, Card = kept, CardRequested = requested
            };
            if (!TrySave(updated, out error))
            {
                return false;
            }

            entry.Kind = kind;
            entry.Name = title;
            entry.Address = normalized;
            entry.AdvancedSearch = search;
            entry.Configuration = configuration;
            entry.Card = kept;
            entry.CardRequested = requested;
            RaiseChanged();
            return true;
        }

        public bool TryRemove(ServerEntry entry, out string error)
        {
            int index = _servers.IndexOf(entry);
            if (index < 0)
            {
                error = L.T("服务器已不在列表中。");
                return false;
            }

            var updated = new List<ServerEntry>(_servers);
            updated.RemoveAt(index);
            if (!TrySave(updated, out error))
            {
                return false;
            }

            _servers.RemoveAt(index);
            RaiseChanged();
            return true;
        }

        /// <summary>
        /// Puts the servers in the order of <paramref name="order"/>, which is also the order the list shows and the
        /// file keeps. It has to name every saved server exactly once; an order that changes nothing is not saved again.
        /// </summary>
        public bool TryReorder(IReadOnlyList<ServerEntry> order, out string error)
        {
            error = null;
            if (order.Count != _servers.Count || !new HashSet<ServerEntry>(order).SetEquals(_servers))
            {
                error = L.T("服务器列表已经变化，请重新排序。");
                return false;
            }

            var updated = new List<ServerEntry>(order);
            if (updated.SequenceEqual(_servers))
            {
                return true;
            }

            if (!TrySave(updated, out error))
            {
                return false;
            }

            _servers.Clear();
            _servers.AddRange(updated);
            RaiseChanged();
            return true;
        }

        /// <summary>Puts a server at the front of the list.</summary>
        public bool TryMoveToFront(ServerEntry entry, out string error)
        {
            if (!_servers.Contains(entry))
            {
                error = L.T("服务器已不在列表中。");
                return false;
            }

            var order = new List<ServerEntry>(_servers);
            order.Remove(entry);
            order.Insert(0, entry);
            return TryReorder(order, out error);
        }

        internal bool TrySaveAdvancedSearch(ServerEntry entry, string searchType,
            IReadOnlyList<KeyValuePair<string, string>> query, out string error)
        {
            error = null;
            int index = _servers.IndexOf(entry);
            if (index < 0 || entry.Kind != ServerKind.Sonolus) return true;

            JObject search = null;
            if (query != null)
            {
                var values = new JObject();
                foreach (var field in query)
                {
                    if (field.Key != "type") values[field.Key] = field.Value;
                }

                search = new JObject { ["type"] = searchType, ["values"] = values };
            }

            if (JToken.DeepEquals(entry.AdvancedSearch, search)) return true;

            var updated = new List<ServerEntry>(_servers);
            ServerEntry saved = entry.Copy();
            saved.AdvancedSearch = search;
            updated[index] = saved;
            if (!TrySave(updated, out error)) return false;

            entry.AdvancedSearch = search;
            return true;
        }

        /// <summary>Keeps the server settings the player chose; null puts the server's defaults back.</summary>
        internal bool TrySaveConfiguration(ServerEntry entry, IReadOnlyList<KeyValuePair<string, string>> query, out string error)
        {
            error = null;
            int index = _servers.IndexOf(entry);
            if (index < 0 || entry.Kind != ServerKind.Sonolus) return true;

            JObject configuration = null;
            if (query != null)
            {
                var values = new JObject();
                foreach (var field in query)
                {
                    if (field.Key != "type") values[field.Key] = field.Value;
                }

                configuration = new JObject { ["type"] = SonolusSearch.CONFIGURATION_TYPE, ["values"] = values };
            }

            if (JToken.DeepEquals(entry.Configuration, configuration)) return true;

            var updated = new List<ServerEntry>(_servers);
            ServerEntry saved = entry.Copy();
            saved.Configuration = configuration;
            updated[index] = saved;
            if (!TrySave(updated, out error)) return false;

            entry.Configuration = configuration;
            return true;
        }

        /// <summary>
        /// Keeps what came of asking a Sonolus server for its card: the card, or null when it could not be read. Either
        /// way the server counts as asked (<see cref="ServerEntry.CardRequested"/>). An entry not in the list (a server
        /// opened only for screenshots) keeps it in memory alone.
        /// </summary>
        internal bool TrySaveCard(ServerEntry entry, JObject card, out string error)
        {
            error = null;
            if (entry.Kind != ServerKind.Sonolus) return true;
            JObject kept = card ?? entry.Card;
            if (entry.CardRequested && JToken.DeepEquals(entry.Card, kept)) return true;

            int index = _servers.IndexOf(entry);
            if (index >= 0)
            {
                var updated = new List<ServerEntry>(_servers);
                ServerEntry saved = entry.Copy();
                saved.Card = kept;
                saved.CardRequested = true;
                updated[index] = saved;
                if (!TrySave(updated, out error)) return false;
            }

            entry.Card = kept;
            entry.CardRequested = true;
            return true;
        }

        /// <summary>An HTTPS address with its query and fragment kept, or null with the reason.</summary>
        internal static string NormalizeWebAddress(string address, out string error)
        {
            error = null;
            string text = (address ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                error = L.T("请输入网址。");
                return null;
            }

            if (text.IndexOf("://", StringComparison.Ordinal) < 0)
            {
                text = "https://" + text;
            }

            if (!Uri.TryCreate(text, UriKind.Absolute, out Uri uri) || string.IsNullOrEmpty(uri.Host))
            {
                error = L.T("网址无效。");
                return null;
            }

            if (uri.Scheme != Uri.UriSchemeHttps)
            {
                error = L.T("网页服务器仅支持 HTTPS。");
                return null;
            }

            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                error = L.T("网址不能包含账号信息。");
                return null;
            }

            return uri.AbsoluteUri;
        }

        /// <summary>The address as saved, or null with the reason: unusable, or already in the list (other than <paramref name="self"/>).</summary>
        private string Normalize(ServerKind kind, string address, ServerEntry self, out string error)
        {
            error = null;
            string normalized;
            if (kind == ServerKind.Sonolus)
            {
                if (!SonolusServerAddress.TryParse(address, out SonolusServerAddress parsed, out _, out error))
                {
                    return null;
                }

                normalized = parsed.BaseUrl;
            }
            else
            {
                normalized = NormalizeWebAddress(address, out error);
                if (normalized == null)
                {
                    return null;
                }
            }

            foreach (ServerEntry existing in _servers)
            {
                if (existing != self && existing.Kind == kind && SameAddress(existing.Address, normalized))
                {
                    error = L.T("已经添加过这个服务器：{0}", existing.Name);
                    return null;
                }
            }

            return normalized;
        }

        private static string TitleOf(string name, string address)
        {
            string title = string.IsNullOrWhiteSpace(name) ? HostOf(address) : name.Trim();
            return title.Length > 40 ? title.Substring(0, 40) : title;
        }

        private static string HostOf(string address) =>
            Uri.TryCreate(address, UriKind.Absolute, out Uri uri) ? uri.Host : address;

        private static bool SameAddress(string a, string b) =>
            string.Equals(a?.TrimEnd('/'), b?.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

        private void Load()
        {
            if (!File.Exists(_path))
            {
                return;
            }

            JToken parsed;
            try
            {
                parsed = JToken.Parse(File.ReadAllText(_path));
            }
            catch (Exception exception)
            {
                Quarantine("unreadable: " + exception.Message);
                return;
            }

            if (!(parsed is JObject root))
            {
                Quarantine("not a JSON object");
                return;
            }

            JToken list = root["servers"];
            if (list == null)
            {
                return;
            }

            if (!(list is JArray servers))
            {
                Debug.LogWarning("[Servers] Saved server list has no array of servers (" + list.Type + "); starting empty.");
                return;
            }

            foreach (JToken token in servers)
            {
                try
                {
                    ServerEntry entry = EntryOf(token);
                    if (entry != null)
                    {
                        _servers.Add(entry);
                    }
                }
                catch (Exception exception)
                {
                    // One bad entry costs that server only (P2-16).
                    Debug.LogWarning("[Servers] Skipped an unreadable saved server: " + exception.Message);
                }
            }
        }

        private static ServerEntry EntryOf(JToken token)
        {
            if (!(token is JObject value))
            {
                return null;
            }

            string id = (string)value["id"];
            string address = (string)value["address"];
            string name = (string)value["name"];
            ServerKind kind = string.Equals((string)value["kind"], "webview", StringComparison.OrdinalIgnoreCase)
                ? ServerKind.WebView
                : ServerKind.Sonolus;
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(address))
            {
                return null;
            }

            return new ServerEntry(id, kind, string.IsNullOrEmpty(name) ? HostOf(address) : name, address)
            {
                AdvancedSearch = kind == ServerKind.Sonolus ? value["advancedSearch"] as JObject : null,
                Configuration = kind == ServerKind.Sonolus ? value["configuration"] as JObject : null,
                Card = kind == ServerKind.Sonolus ? value["card"] as JObject : null,
                CardRequested = kind == ServerKind.Sonolus && (value["card"] is JObject
                    || (value["cardRequested"] is JValue requested && requested.Type == JTokenType.Boolean && (bool)requested))
            };
        }

        /// <summary>
        /// Moves a saved list that cannot be read aside, so the next save starts a new file instead of
        /// overwriting the player's servers (P2-16). The file stays next to it for recovery by hand.
        /// </summary>
        private void Quarantine(string reason)
        {
            string aside = _path + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
            try
            {
                if (File.Exists(aside))
                {
                    aside += "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                }

                File.Move(_path, aside);
                Debug.LogWarning("[Servers] Saved server list " + reason + "; moved it to " + Path.GetFileName(aside) + " and started empty.");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Servers] Saved server list " + reason + ", and it could not be moved aside: " + exception.Message);
            }
        }

        private bool TrySave(IReadOnlyList<ServerEntry> entries, out string error)
        {
            var servers = new JArray();
            foreach (ServerEntry server in entries)
            {
                var value = new JObject
                {
                    ["id"] = server.Id,
                    ["kind"] = server.Kind == ServerKind.WebView ? "webview" : "sonolus",
                    ["name"] = server.Name,
                    ["address"] = server.Address
                };
                if (server.AdvancedSearch != null) value["advancedSearch"] = server.AdvancedSearch.DeepClone();
                if (server.Configuration != null) value["configuration"] = server.Configuration.DeepClone();
                if (server.Card != null) value["card"] = server.Card.DeepClone();
                else if (server.CardRequested) value["cardRequested"] = true;
                servers.Add(value);
            }

            var root = new JObject
            {
                ["version"] = 1,
                ["servers"] = servers
            };

            try
            {
                AtomicFile.WriteAllText(_path, root.ToString(Formatting.Indented));
                error = null;
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Servers] Could not save the server list: " + exception.Message);
                error = L.T("无法保存服务器列表，请检查应用存储后重试。");
                return false;
            }
        }
    }
}
