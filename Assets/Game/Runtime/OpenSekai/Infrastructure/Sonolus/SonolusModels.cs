using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Packages;

namespace OpenSekai.Infrastructure.Sonolus
{
    // What the client reads from a Sonolus server. Parsing is tolerant: a missing or mistyped
    // field reads as empty, never throws, because servers add fields and leave optional ones out.
    // Names a level, comment or record shows (title, artists, author...) are rendered as Sonolus
    // text here; labels, tags and descriptions stay as sent and are rendered where shown.
    // Only what the game shows or downloads is kept. A list item keeps no JSON of its own; only a level's details
    // keep their whole response (SonolusLevelDetails.Raw), for the package's sonolus-source.json. Spec: https://wiki.sonolus.com/custom-server-specs/

    /// <summary>A Sonolus resource locator: an optional SHA-1 of the bytes and where to get them.</summary>
    public sealed class SonolusSrl
    {
        public SonolusSrl(string hash, string url)
        {
            Hash = hash;
            Url = url;
        }

        public string Hash { get; }
        public string Url { get; }

        public bool IsEmpty => string.IsNullOrEmpty(Url);

        /// <summary>The declared hash in lowercase when it is a SHA-1 (40 hex digits) the bytes can be checked against; else null.</summary>
        internal string Sha1
        {
            get
            {
                if (Hash == null || Hash.Length != 40) return null;
                foreach (char c in Hash)
                {
                    if (!Uri.IsHexDigit(c)) return null;
                }

                return Hash.ToLowerInvariant();
            }
        }

        /// <summary>
        /// Cache name for bytes whose SHA-1 is the declared one. Such bytes are the same file wherever they came
        /// from, so a signed or moving URL, a mirror and another level with the same art share one copy; null when
        /// the declaration is not a SHA-1.
        /// </summary>
        internal string VerifiedCacheKey => Sha1 == null ? null : "sha1-" + Sha1;

        /// <summary>Whether <paramref name="bytes"/> are what the declared SHA-1 names.</summary>
        internal bool IsVerifiedBy(byte[] bytes) =>
            Sha1 != null && bytes != null && string.Equals(SonolusLevelInstaller.Sha1Hex(bytes), Sha1, StringComparison.Ordinal);

        /// <summary>
        /// Cache name for bytes that cannot be checked or did not match: scoped to their endpoint and declaration,
        /// since servers sometimes reuse a declared hash for unrelated files.
        /// </summary>
        internal string MediaCacheKey(SonolusServerAddress server)
        {
            if (IsEmpty) return null;
            string url = server?.Resolve(Url) ?? Url;
            using var sha = SHA256.Create();
            byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(url + "\n" + Hash?.ToLowerInvariant()));
            return "media-" + BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();
        }

        internal static SonolusSrl From(JToken token)
        {
            if (!(token is JObject value))
            {
                return null;
            }

            string url = Json.String(value, "url");
            return string.IsNullOrEmpty(url) ? null : new SonolusSrl(Json.String(value, "hash"), url);
        }
    }

    /// <summary>A small labelled chip on an item: a title, an icon name, or both.</summary>
    public sealed class SonolusTag
    {
        public SonolusTag(string title, string icon)
        {
            Title = title;
            Icon = icon;
        }

        public string Title { get; }
        public string Icon { get; }

        internal static List<SonolusTag> ListFrom(JToken token)
        {
            var tags = new List<SonolusTag>();
            if (token is JArray array)
            {
                foreach (JToken item in array)
                {
                    if (tags.Count == SonolusLimits.TAGS) break;
                    if (item is JObject tag)
                    {
                        string title = Json.String(tag, "title");
                        string icon = Json.String(tag, "icon");
                        if (!string.IsNullOrEmpty(title) || !string.IsNullOrEmpty(icon))
                        {
                            tags.Add(new SonolusTag(title, icon));
                        }
                    }
                }
            }

            return tags;
        }
    }

    /// <summary>One level as the list, the sections and the detail page describe it.</summary>
    public sealed class SonolusLevel
    {
        public string Name { get; private set; }
        public string Source { get; private set; }
        public int Version { get; private set; }
        public double Rating { get; private set; }
        public string Title { get; private set; }
        public string Artists { get; private set; }
        public string Author { get; private set; }
        public IReadOnlyList<SonolusTag> Tags { get; private set; }
        public string EngineName { get; private set; }
        public string EngineTitle { get; private set; }
        public int EngineVersion { get; private set; }
        public SonolusSrl Cover { get; private set; }
        public SonolusSrl Bgm { get; private set; }
        /// <summary>
        /// The preview clip; null when there is none, or when it is the level's music under another name (the same
        /// URL or the same SHA-1): the whole song is not downloaded to listen to (P2-12).
        /// </summary>
        public SonolusSrl Preview { get; private set; }
        public SonolusSrl Data { get; private set; }

        /// <summary>The rating as the server would print it: whole numbers without decimals.</summary>
        public string RatingText => Rating == Math.Floor(Rating)
            ? ((long)Rating).ToString(CultureInfo.InvariantCulture)
            : Rating.ToString("0.#", CultureInfo.InvariantCulture);

        public static SonolusLevel From(JToken token)
        {
            if (!(token is JObject value))
            {
                return null;
            }

            string name = Json.String(value, "name");
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            var engine = value["engine"] as JObject;
            SonolusSrl bgm = SonolusSrl.From(value["bgm"]);
            SonolusSrl preview = SonolusSrl.From(value["preview"]);
            return new SonolusLevel
            {
                Name = name,
                Source = Json.String(value, "source"),
                Version = (int)Json.Number(value, "version"),
                Rating = RatingOf(value),
                // A title that cleans to nothing (only control characters) falls back to the name, as a missing one does.
                Title = Json.Text(value, "title") is string title && !string.IsNullOrWhiteSpace(title) ? title : name,
                Artists = Json.Text(value, "artists") ?? string.Empty,
                Author = Json.Text(value, "author") ?? string.Empty,
                Tags = SonolusTag.ListFrom(value["tags"]),
                EngineName = engine != null ? Json.String(engine, "name") : null,
                EngineTitle = engine != null ? Json.String(engine, "title") : null,
                EngineVersion = engine != null ? (int)Json.Number(engine, "version") : 0,
                Cover = SonolusSrl.From(value["cover"]),
                Bgm = bgm,
                Preview = IsTheMusic(preview, bgm) ? null : preview,
                Data = SonolusSrl.From(value["data"])
            };
        }

        // A rating past the level cap (or none, or NaN) is no level: it would otherwise be written into the manifest
        // and the Ranked verdict, and from there into points, coins and achievements (P3-13).
        private static double RatingOf(JObject value)
        {
            double rating = Json.Number(value, "rating");
            return rating > 0 && rating <= SongPackageManifest.MAX_PLAY_LEVEL ? rating : 0;
        }

        private static bool IsTheMusic(SonolusSrl preview, SonolusSrl bgm)
        {
            if (preview == null || bgm == null) return false;
            return string.Equals(preview.Url, bgm.Url, StringComparison.Ordinal)
                || preview.Sha1 != null && preview.Sha1 == bgm.Sha1;
        }

        internal static List<SonolusLevel> ListFrom(JToken token, int limit = SonolusLimits.PAGE_ITEMS)
        {
            var levels = new List<SonolusLevel>();
            if (token is JArray array)
            {
                foreach (JToken item in array)
                {
                    if (levels.Count == limit) break;
                    SonolusLevel level = From(item);
                    if (level != null)
                    {
                        levels.Add(level);
                    }
                }
            }

            return levels;
        }
    }

    /// <summary>A row of items on a server's level home page (newest, random, staff picks...).</summary>
    public sealed class SonolusSection
    {
        public string Title { get; private set; }
        public string Icon { get; private set; }
        public string Description { get; private set; }
        public string ItemType { get; private set; }
        public IReadOnlyList<SonolusLevel> Levels { get; private set; }

        /// <summary>Optional search that lists the whole section, as a query string.</summary>
        public string SearchValues { get; private set; }

        internal static List<SonolusSection> ListFrom(JToken token)
        {
            var sections = new List<SonolusSection>();
            if (!(token is JArray array))
            {
                return sections;
            }

            foreach (JToken item in array)
            {
                if (sections.Count == SonolusLimits.SECTIONS) break;
                if (!(item is JObject value))
                {
                    continue;
                }

                string type = Json.String(value, "itemType");
                if (type != null && type != "level")
                {
                    continue;
                }

                var section = new SonolusSection
                {
                    Title = Json.String(value, "title") ?? string.Empty,
                    Icon = Json.String(value, "icon"),
                    Description = Json.String(value, "description"),
                    ItemType = type ?? "level",
                    Levels = SonolusLevel.ListFrom(value["items"], SonolusLimits.SECTION_ITEMS),
                    SearchValues = Json.String(value, "searchValues")
                };
                if (section.Levels.Count > 0)
                {
                    sections.Add(section);
                }
            }

            return sections;
        }
    }

    /// <summary>One choice of a select or multi search option.</summary>
    public sealed class SonolusOptionValue
    {
        public SonolusOptionValue(string name, string title)
        {
            Name = name;
            Title = title;
        }

        public string Name { get; }
        public string Title { get; }
    }

    /// <summary>
    /// One field of a search form. Types the game can show: text, textArea, slider, toggle,
    /// select and multi; any other type is kept but not drawn (and not sent).
    /// </summary>
    public sealed class SonolusSearchOption
    {
        public string Query { get; private set; }
        public string Name { get; private set; }
        public string Description { get; private set; }
        public string Type { get; private set; }
        public bool Required { get; private set; }

        /// <summary>Default value as text; for multi, the default flags joined by commas.</summary>
        public string Default { get; private set; }
        public string Placeholder { get; private set; }
        public int Limit { get; private set; }
        public double Min { get; private set; }
        public double Max { get; private set; }
        public double Step { get; private set; }
        public string Unit { get; private set; }
        public IReadOnlyList<SonolusOptionValue> Values { get; private set; }

        /// <summary>Default flags of a multi option, one per value.</summary>
        public IReadOnlyList<bool> DefaultFlags { get; private set; }

        public bool IsSupported =>
            Type == "text" || Type == "textArea" || Type == "slider" || Type == "toggle" || Type == "select" || Type == "multi";

        internal static SonolusSearchOption From(JObject value)
        {
            string type = Json.String(value, "type") ?? string.Empty;
            var values = new List<SonolusOptionValue>();
            if (value["values"] is JArray array)
            {
                foreach (JToken item in array)
                {
                    if (values.Count == SonolusLimits.OPTION_VALUES) break;
                    if (item is JObject choice)
                    {
                        string name = Json.String(choice, "name");
                        if (name != null)
                        {
                            values.Add(new SonolusOptionValue(name, Json.String(choice, "title") ?? name));
                        }
                    }
                    else if (item.Type == JTokenType.String)
                    {
                        // Older servers list bare titles; their index is the value.
                        values.Add(new SonolusOptionValue(values.Count.ToString(CultureInfo.InvariantCulture), Json.Clean((string)item)));
                    }
                }
            }

            var flags = new List<bool>();
            JToken def = value["def"];
            string defaultText;
            if (def is JArray defArray)
            {
                foreach (JToken flag in defArray)
                {
                    if (flags.Count == SonolusLimits.OPTION_VALUES) break;
                    flags.Add(flag.Type == JTokenType.Boolean && (bool)flag);
                }

                defaultText = null;
            }
            else if (def == null || def.Type == JTokenType.Null)
            {
                defaultText = null;
            }
            else if (def.Type == JTokenType.Boolean)
            {
                defaultText = (bool)def ? "1" : "0";
            }
            else if (def.Type == JTokenType.Float || def.Type == JTokenType.Integer)
            {
                defaultText = ((double)def).ToString("R", CultureInfo.InvariantCulture);
            }
            else
            {
                defaultText = Json.Clean(def.ToString());
            }

            double step = Json.Number(value, "step");
            return new SonolusSearchOption
            {
                Query = Json.String(value, "query") ?? string.Empty,
                Name = Json.String(value, "name") ?? string.Empty,
                Description = Json.String(value, "description"),
                Type = type,
                Required = Json.Bool(value, "required"),
                Default = defaultText,
                Placeholder = Json.String(value, "placeholder"),
                Limit = (int)Json.Number(value, "limit"),
                Min = Json.Number(value, "min"),
                Max = Json.Number(value, "max"),
                Step = step > 0d ? step : 1d,
                Unit = Json.String(value, "unit"),
                Values = values,
                DefaultFlags = flags
            };
        }
    }

    /// <summary>A search form the server offers (Sonolus calls these "searches").</summary>
    public sealed class SonolusSearch
    {
        public string Type { get; private set; }
        public string Title { get; private set; }
        public string Icon { get; private set; }
        public IReadOnlyList<SonolusSearchOption> Options { get; private set; }

        /// <summary>
        /// Parameters the client adds to an advanced search itself. <c>keywords</c> is not one of them: the client sends
        /// it only for a quick search, and servers declare it in their advanced forms (#KEYWORDS).
        /// </summary>
        private static readonly string[] _reservedQueries = { "type", "page", "cursor", "localization" };

        internal static List<SonolusSearch> ListFrom(JToken token)
        {
            var searches = new List<SonolusSearch>();
            if (!(token is JArray array))
            {
                return searches;
            }

            foreach (JToken item in array)
            {
                if (searches.Count == SonolusLimits.SEARCHES) break;
                if (!(item is JObject value))
                {
                    continue;
                }

                List<SonolusSearchOption> options = OptionsFrom(value["options"], _reservedQueries);
                string type = Json.String(value, "type");
                if (string.IsNullOrEmpty(type))
                {
                    continue;
                }

                searches.Add(new SonolusSearch
                {
                    Type = type,
                    Title = Json.String(value, "title") ?? type,
                    Icon = Json.String(value, "icon"),
                    Options = options
                });
            }

            return searches;
        }

        /// <summary>The type of the form <see cref="Configuration"/> makes: not a search the server knows.</summary>
        internal const string CONFIGURATION_TYPE = "#configuration";

        /// <summary>
        /// Parameters a server's configuration may not name: everything the client sends itself on some request,
        /// <c>keywords</c> included, since configuration goes along with every request, quick searches too.
        /// </summary>
        private static readonly string[] _reservedConfiguration = { "type", "page", "cursor", "localization", "keywords" };

        /// <summary>
        /// The server's configuration (<c>/info</c>'s <c>configuration.options</c>) as a form the search card can show:
        /// its fields are the same kinds a search has.
        /// </summary>
        internal static SonolusSearch Configuration(JToken configuration) => new SonolusSearch
        {
            Type = CONFIGURATION_TYPE,
            Title = L.T("服务器设置"),
            Options = OptionsFrom((configuration as JObject)?["options"], _reservedConfiguration)
        };

        // Each query is sent once: a repeated one keeps the first, and an empty or reserved one (the client sends those
        // itself) is dropped (P2-15).
        private static List<SonolusSearchOption> OptionsFrom(JToken token, string[] reserved)
        {
            var options = new List<SonolusSearchOption>();
            var queries = new HashSet<string>(StringComparer.Ordinal);
            if (!(token is JArray list))
            {
                return options;
            }

            foreach (JToken option in list)
            {
                if (options.Count == SonolusLimits.SEARCH_OPTIONS) break;
                if (option is JObject field)
                {
                    SonolusSearchOption parsed = SonolusSearchOption.From(field);
                    if (string.IsNullOrEmpty(parsed.Query) || Array.IndexOf(reserved, parsed.Query) >= 0
                        || !queries.Add(parsed.Query)) continue;
                    options.Add(parsed);
                }
            }

            return options;
        }

        /// <summary>Whether the form has a field the card can show.</summary>
        internal bool HasSupportedOptions
        {
            get
            {
                foreach (SonolusSearchOption option in Options)
                {
                    if (option.IsSupported) return true;
                }

                return false;
            }
        }
    }

    /// <summary>The server's own card: <c>GET /sonolus/info</c>.</summary>
    public sealed class SonolusServerInfo
    {
        /// <summary>Entries of <c>buttons</c> looked at, at most.</summary>
        internal const int MAX_BUTTONS = 64;

        /// <summary>Characters of a server's settings kept with its saved card, at most (<see cref="CardOf"/>).</summary>
        internal const int MAX_CARD_CONFIGURATION_CHARS = 64 * 1024;

        public string Title { get; private set; }
        public string Description { get; private set; }
        public SonolusSrl Banner { get; private set; }

        /// <summary>False when the server's button list leaves levels out.</summary>
        public bool HasLevels { get; private set; }

        /// <summary>Whether the server's button list offers posts (announcements, news).</summary>
        public bool HasPosts { get; private set; }

        /// <summary>The server's settings (<c>configuration.options</c>), as a form; never null, often without fields.</summary>
        public SonolusSearch Configuration { get; private set; }

        /// <summary>The server declared settings too large to keep with its saved card, so none are shown.</summary>
        public bool ConfigurationOmitted { get; private set; }

        /// <summary>
        /// The server's post home page was found missing (404 or 422) once, so its announcements are the first page of
        /// <c>/posts/list</c> from then on (<see cref="WithPostsFromList"/>). Only a kept card says so, never <c>/info</c>.
        /// </summary>
        public bool PostsFromList { get; private set; }

        private const string POSTS_FROM = "postsFrom";
        private const string POSTS_FROM_LIST = "list";

        /// <summary>A copy of a kept card that says the server's announcements come from <c>/posts/list</c>.</summary>
        internal static JObject WithPostsFromList(JObject card)
        {
            var marked = (JObject)card.DeepClone();
            marked[POSTS_FROM] = POSTS_FROM_LIST;
            return marked;
        }

        /// <summary>
        /// What the game keeps of <c>/info</c> in the server list, read once (when the server is added, or the first
        /// time a server saved before this was opened) and used from then on instead of asking again: the title and
        /// description as cleaned, whether it offers levels and posts, and its settings as sent, unless they run past
        /// <see cref="MAX_CARD_CONFIGURATION_CHARS"/>. <see cref="From"/> reads it back like an answer. Null for anything
        /// that is not a Sonolus <c>/info</c>.
        /// </summary>
        internal static JObject CardOf(JToken token)
        {
            SonolusServerInfo info = From(token);
            if (info == null)
            {
                return null;
            }

            var buttons = new JArray();
            if (info.HasLevels) buttons.Add(new JObject { ["type"] = "level" });
            if (info.HasPosts) buttons.Add(new JObject { ["type"] = "post" });
            var card = new JObject { ["title"] = info.Title, ["buttons"] = buttons };
            if (info.Description != null)
            {
                card["description"] = info.Description;
            }

            if (((JObject)token)["configuration"] is JObject configuration)
            {
                if (configuration.ToString(Newtonsoft.Json.Formatting.None).Length <= MAX_CARD_CONFIGURATION_CHARS)
                {
                    card["configuration"] = configuration.DeepClone();
                }
                else
                {
                    card["configurationOmitted"] = true;
                }
            }

            return card;
        }

        /// <returns>
        /// Null unless the answer has the one thing every Sonolus <c>/info</c> has, a <c>buttons</c> array (some real
        /// servers leave out <c>title</c>): any other JSON is not a Sonolus server.
        /// </returns>
        public static SonolusServerInfo From(JToken token)
        {
            if (!(token is JObject value) || !(value["buttons"] is JArray buttons))
            {
                return null;
            }

            bool hasLevels = false;
            bool hasPosts = false;
            int scanned = 0;
            foreach (JToken button in buttons)
            {
                // A real server has a dozen buttons at most; a padded list is not read to its end.
                if (scanned++ == MAX_BUTTONS || (hasLevels && hasPosts)) break;
                string type = button is JObject entry ? Json.String(entry, "type") : null;
                hasLevels |= type == "level";
                hasPosts |= type == "post";
            }

            return new SonolusServerInfo
            {
                Title = Json.String(value, "title") ?? string.Empty,
                Description = Json.String(value, "description"),
                Banner = SonolusSrl.From(value["banner"]),
                HasLevels = hasLevels,
                HasPosts = hasPosts,
                Configuration = SonolusSearch.Configuration(value["configuration"]),
                ConfigurationOmitted = value["configurationOmitted"] is JValue omitted && omitted.Type == JTokenType.Boolean && (bool)omitted,
                PostsFromList = Json.String(value, POSTS_FROM) == POSTS_FROM_LIST
            };
        }
    }

    /// <summary>The level home page: <c>GET /sonolus/levels/info</c>.</summary>
    public sealed class SonolusLevelsInfo
    {
        public IReadOnlyList<SonolusSection> Sections { get; private set; }
        public IReadOnlyList<SonolusSearch> Searches { get; private set; }
        public SonolusSrl Banner { get; private set; }

        public static SonolusLevelsInfo From(JToken token)
        {
            var value = token as JObject ?? new JObject();
            return new SonolusLevelsInfo
            {
                Sections = SonolusSection.ListFrom(value["sections"]),
                Searches = SonolusSearch.ListFrom(value["searches"]),
                Banner = SonolusSrl.From(value["banner"])
            };
        }
    }

    /// <summary>
    /// One page of a paged list. A server pages either by number (<see cref="PageCount"/> pages)
    /// or by cursor (a negative page count, and <see cref="Cursor"/> fetches what follows).
    /// </summary>
    public sealed class SonolusPage<T>
    {
        public SonolusPage(IReadOnlyList<T> items, int pageCount, string cursor)
        {
            Items = items;
            PageCount = pageCount;
            Cursor = cursor;
        }

        public IReadOnlyList<T> Items { get; }
        public int PageCount { get; }
        public string Cursor { get; }

        public bool UsesCursor => PageCount < 0;

        /// <summary>Whether another page follows <paramref name="page"/>.</summary>
        public bool HasMoreAfter(int page) => UsesCursor ? !string.IsNullOrEmpty(Cursor) : page + 1 < PageCount;
    }

    /// <summary>A leaderboard the detail page lists.</summary>
    public sealed class SonolusLeaderboard
    {
        public SonolusLeaderboard(string name, string title, string description)
        {
            Name = name;
            Title = title;
            Description = description;
        }

        public string Name { get; }
        public string Title { get; }
        public string Description { get; }
    }

    /// <summary>The level detail page: <c>GET /sonolus/levels/{name}</c>.</summary>
    public sealed class SonolusLevelDetails
    {
        public SonolusLevel Level { get; private set; }
        public string Description { get; private set; }
        public bool HasCommunity { get; private set; }
        public IReadOnlyList<SonolusLeaderboard> Leaderboards { get; private set; }
        public IReadOnlyList<SonolusSection> Sections { get; private set; }

        /// <summary>The whole response, kept in the package's sonolus-source.json.</summary>
        public JObject Raw { get; private set; }

        public static SonolusLevelDetails From(JToken token)
        {
            var value = token as JObject;
            SonolusLevel level = value != null ? SonolusLevel.From(value["item"]) : null;
            if (level == null)
            {
                return null;
            }

            var leaderboards = new List<SonolusLeaderboard>();
            if (value["leaderboards"] is JArray boards)
            {
                foreach (JToken board in boards)
                {
                    if (leaderboards.Count == SonolusLimits.LEADERBOARDS) break;
                    if (board is JObject entry)
                    {
                        string name = Json.String(entry, "name");
                        if (!string.IsNullOrEmpty(name))
                        {
                            leaderboards.Add(new SonolusLeaderboard(name, Json.String(entry, "title") ?? name, Json.String(entry, "description")));
                        }
                    }
                }
            }

            return new SonolusLevelDetails
            {
                Level = level,
                Description = Json.String(value, "description"),
                HasCommunity = Json.Bool(value, "hasCommunity"),
                Leaderboards = leaderboards,
                Sections = SonolusSection.ListFrom(value["sections"]),
                Raw = value
            };
        }
    }

    /// <summary>A comment on a level's community page.</summary>
    public sealed class SonolusComment
    {
        public string Name { get; private set; }
        public string Author { get; private set; }
        public DateTimeOffset? Time { get; private set; }
        public string Content { get; private set; }

        internal static List<SonolusComment> ListFrom(JToken token)
        {
            var comments = new List<SonolusComment>();
            if (!(token is JArray array))
            {
                return comments;
            }

            foreach (JToken item in array)
            {
                if (comments.Count == SonolusLimits.PAGE_ITEMS) break;
                if (!(item is JObject value))
                {
                    continue;
                }

                double time = Json.Number(value, "time");
                comments.Add(new SonolusComment
                {
                    Name = Json.String(value, "name"),
                    Author = Json.Text(value, "author") ?? string.Empty,
                    Time = TimeOf(time),
                    Content = Json.Text(value, "content") ?? string.Empty
                });
            }

            return comments;
        }

        private static readonly double _maxTimeMilliseconds = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

        // A time outside what DateTimeOffset holds (a microsecond stamp, 1e18, NaN) reads as no time.
        internal static DateTimeOffset? TimeOf(double milliseconds) =>
            milliseconds > 0d && milliseconds <= _maxTimeMilliseconds
                ? DateTimeOffset.FromUnixTimeMilliseconds((long)milliseconds)
                : (DateTimeOffset?)null;
    }

    /// <summary>One line of a leaderboard: rank and value are display text the server formats.</summary>
    public sealed class SonolusRecord
    {
        public string Name { get; private set; }
        public string Rank { get; private set; }
        public string Player { get; private set; }
        public string Value { get; private set; }

        internal static List<SonolusRecord> ListFrom(JToken token)
        {
            var records = new List<SonolusRecord>();
            if (!(token is JArray array))
            {
                return records;
            }

            foreach (JToken item in array)
            {
                if (records.Count == SonolusLimits.PAGE_ITEMS) break;
                if (item is JObject value)
                {
                    records.Add(new SonolusRecord
                    {
                        Name = Json.String(value, "name"),
                        Rank = Json.Text(value, "rank") ?? string.Empty,
                        Player = Json.Text(value, "player") ?? string.Empty,
                        Value = Json.Text(value, "value") ?? string.Empty
                    });
                }
            }

            return records;
        }
    }

    /// <summary>
    /// How much of a server's answer is kept (P1-2). A server alone could otherwise build cards, rows and strings
    /// until the app runs out of memory or stalls; what is past a limit is dropped quietly. Real servers sit far below
    /// these: a home section shows about 5–20 levels, a list page 20–30, a level a handful of tags, the largest search
    /// form seen (UntitledCharts) 14 fields.
    /// </summary>
    internal static class SonolusLimits
    {
        internal const int SECTIONS = 16;
        internal const int SECTION_ITEMS = 50;
        internal const int PAGE_ITEMS = 200;
        internal const int TAGS = 32;
        internal const int SEARCHES = 16;
        internal const int SEARCH_OPTIONS = 64;
        internal const int OPTION_VALUES = 256;
        internal const int LEADERBOARDS = 32;

        /// <summary>The largest page count read; UntitledCharts has about 1,600 pages.</summary>
        internal const int PAGE_COUNT = 100000;

        /// <summary>Levels one list or search shows at most before it stops asking for more pages (P2-11).</summary>
        internal const int LIST_ITEMS = 5000;

        /// <summary>Comments or leaderboard rows a level page shows at most, however many pages are tapped open.</summary>
        internal const int DETAIL_ROWS = 1000;

        /// <summary>Characters of any one string: titles, descriptions, comments, search defaults, URLs.</summary>
        internal const int STRING_LENGTH = 8192;
    }

    /// <summary>Lenient field readers: a missing or mistyped field reads as its empty value.</summary>
    internal static class Json
    {
        internal static string String(JObject value, string key)
        {
            JToken token = value[key];
            if (token == null || token.Type == JTokenType.Null || token.Type == JTokenType.Object || token.Type == JTokenType.Array)
            {
                return null;
            }

            return Clean(token.Type == JTokenType.String ? (string)token : token.ToString());
        }

        /// <summary>
        /// <paramref name="text"/> without control characters other than line feed and tab (P3-23), cut to
        /// <see cref="SonolusLimits.STRING_LENGTH"/> characters, never between the halves of a surrogate pair (P1-2).
        /// A string that needs neither comes back as it is.
        /// </summary>
        internal static string Clean(string text)
        {
            if (text == null) return null;
            int controls = 0;
            foreach (char c in text)
            {
                if (IsStripped(c)) controls++;
            }

            if (controls > 0)
            {
                var kept = new StringBuilder(Math.Min(text.Length - controls, SonolusLimits.STRING_LENGTH));
                foreach (char c in text)
                {
                    if (kept.Length == SonolusLimits.STRING_LENGTH) break;
                    if (!IsStripped(c)) kept.Append(c);
                }

                // Cut at the limit like the other branch: never the first half of a pair without its second.
                if (kept.Length == SonolusLimits.STRING_LENGTH && char.IsHighSurrogate(kept[kept.Length - 1]))
                {
                    kept.Length--;
                }

                text = kept.ToString();
            }

            if (text.Length <= SonolusLimits.STRING_LENGTH) return text;
            int length = SonolusLimits.STRING_LENGTH;
            if (char.IsHighSurrogate(text[length - 1])) length--;
            return text.Substring(0, length);
        }

        private static bool IsStripped(char c) => (char.IsControl(c) && c != '\n' && c != '\t') || IsBidiControl(c);

        /// <summary>
        /// Marks that reorder the text around them (U+061C, U+200E, U+200F, U+202A–U+202E, U+2066–U+2069). They are
        /// format characters, not control ones, and in a server's text they could show an address backwards.
        /// </summary>
        internal static bool IsBidiControl(char c) =>
            c == '\u061C' || c == '\u200E' || c == '\u200F' || (c >= '\u202A' && c <= '\u202E') || (c >= '\u2066' && c <= '\u2069');

        /// <summary>
        /// A display field rendered as Sonolus text (<c>##:name#123</c> reads name#123), or null.
        /// Only for text that never names a relative time, since the rendering is kept.
        /// </summary>
        internal static string Text(JObject value, string key)
        {
            string text = String(value, key);
            return text == null ? null : SonolusText.Localize(text);
        }

        internal static double Number(JObject value, string key)
        {
            JToken token = value[key];
            if (token == null)
            {
                return 0d;
            }

            if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
            {
                return (double)token;
            }

            return token.Type == JTokenType.String
                && double.TryParse((string)token, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                ? parsed
                : 0d;
        }

        /// <summary>
        /// <c>pageCount</c> clamped as a double before it becomes an int, so no platform's out-of-range conversion
        /// decides it (P2-11): negative means cursor paging, NaN means no page after this one.
        /// </summary>
        internal static int PageCount(JObject value)
        {
            double count = Number(value, "pageCount");
            if (double.IsNaN(count)) return 0;
            if (count < 0d) return -1;
            return (int)Math.Min(count, SonolusLimits.PAGE_COUNT);
        }

        internal static bool Bool(JObject value, string key)
        {
            JToken token = value[key];
            return token != null && token.Type == JTokenType.Boolean && (bool)token;
        }
    }
}
