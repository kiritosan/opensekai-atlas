using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace OpenSekai.Infrastructure.Sonolus
{
    /// <summary>One post as a server's post list describes it: an announcement, a news item, a collaboration page.</summary>
    public sealed class SonolusPost
    {
        public string Name { get; private set; }
        public string Title { get; private set; }
        public string Author { get; private set; }
        public DateTimeOffset? Time { get; private set; }
        public IReadOnlyList<SonolusTag> Tags { get; private set; }
        public SonolusSrl Thumbnail { get; private set; }

        public static SonolusPost From(JToken token)
        {
            if (!(token is JObject value))
            {
                return null;
            }

            string name = Json.String(value, "name");
            if (string.IsNullOrEmpty(name) || IsReserved(name))
            {
                return null;
            }

            return new SonolusPost
            {
                Name = name,
                Title = Json.Text(value, "title") is string title && !string.IsNullOrWhiteSpace(title) ? title : name,
                Author = Json.Text(value, "author") ?? string.Empty,
                Time = SonolusComment.TimeOf(Json.Number(value, "time")),
                Tags = SonolusTag.ListFrom(value["tags"]),
                Thumbnail = SonolusSrl.From(value["thumbnail"])
            };
        }

        /// <summary>
        /// Names whose page cannot be asked for: <c>/posts/{name}</c> would be another route (<c>/posts/info</c>,
        /// <c>/posts/list</c>) or, as <c>.</c> and <c>..</c>, leave the post routes altogether.
        /// </summary>
        internal static bool IsReserved(string name) => name == "." || name == ".." || name == "info" || name == "list";

        /// <summary>
        /// At most <paramref name="limit"/> posts, each name once; at most four times that many items are looked at,
        /// so an answer padded with unusable or repeated items costs no more than a short one.
        /// </summary>
        internal static List<SonolusPost> ListFrom(JToken token, int limit)
        {
            var posts = new List<SonolusPost>();
            if (!(token is JArray array))
            {
                return posts;
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            int scanned = 0;
            foreach (JToken item in array)
            {
                if (posts.Count == limit || scanned++ == limit * 4) break;
                SonolusPost post = From(item);
                if (post != null && names.Add(post.Name))
                {
                    posts.Add(post);
                }
            }

            return posts;
        }
    }

    /// <summary>
    /// A post's page: <c>GET /sonolus/posts/{name}</c>. Only the text is shown; the heading is the one the post list
    /// gave, so what the page says about its own item is not checked against it.
    /// </summary>
    public sealed class SonolusPostDetails
    {
        /// <summary>The page's own item; null when it names none that can be read.</summary>
        public SonolusPost Post { get; private set; }

        /// <summary>As sent; rendered as Sonolus text where shown.</summary>
        public string Description { get; private set; }

        /// <returns>Null unless the answer is a post page: an object with an <c>item</c> object.</returns>
        public static SonolusPostDetails From(JToken token)
        {
            if (!(token is JObject value) || !(value["item"] is JObject item))
            {
                return null;
            }

            return new SonolusPostDetails { Post = SonolusPost.From(item), Description = Json.String(value, "description") };
        }
    }

    /// <summary>
    /// What a server says about itself, as the announcements page shows it: its own card from <c>/info</c> and the
    /// posts it leads with. A server that sorts posts into sections (Next SEKAI's #ANNOUNCEMENT among players' posts)
    /// gives that section; any other gives the first post section of its post home page.
    /// </summary>
    public sealed class SonolusAnnouncements
    {
        /// <summary>Posts the page lists at most: one page of a server's list, never a feed to scroll through.</summary>
        internal const int MAX_POSTS = 20;

        /// <summary>Links one text offers at most.</summary>
        internal const int MAX_LINKS = 8;

        internal const string ANNOUNCEMENT_SECTION = "#ANNOUNCEMENT";

        private static readonly Regex _link = new Regex(@"https?://[^\s<>""'`()\[\]{}（）【】「」《》，。、；！？]+",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        public SonolusAnnouncements(SonolusServerInfo info, IReadOnlyList<SonolusPost> posts, string postsError, bool foundPostsList = false)
        {
            Info = info ?? throw new ArgumentNullException(nameof(info));
            Posts = posts ?? Array.Empty<SonolusPost>();
            PostsError = postsError;
            FoundPostsList = foundPostsList;
        }

        /// <summary>
        /// The post home page was missing (404 or 422) and the posts came from <c>/posts/list</c> instead: worth keeping
        /// with the server's card, so later visits ask the list straight away.
        /// </summary>
        public bool FoundPostsList { get; }

        public SonolusServerInfo Info { get; }
        public IReadOnlyList<SonolusPost> Posts { get; }

        /// <summary>Why the posts could not be read while the server's card could; null when they could, or there are none.</summary>
        public string PostsError { get; }

        /// <summary>
        /// The posts the post home page leads with: its #ANNOUNCEMENT section when it has one (Next SEKAI keeps its
        /// own there, among players' posts), else its first post section (sekai.best, Sbuga). Empty when it has
        /// neither; no other page is asked for them. At most <see cref="SonolusLimits.SECTIONS"/> sections are looked at.
        /// </summary>
        internal static List<SonolusPost> PostsOf(JToken postsInfo)
        {
            if (!(postsInfo is JObject value) || !(value["sections"] is JArray sections))
            {
                return new List<SonolusPost>();
            }

            JObject first = null;
            int scanned = 0;
            foreach (JToken item in sections)
            {
                if (scanned++ == SonolusLimits.SECTIONS) break;
                if (!(item is JObject section) || (Json.String(section, "itemType") ?? "post") != "post") continue;
                if (Json.String(section, "title") == ANNOUNCEMENT_SECTION)
                {
                    return SonolusPost.ListFrom(section["items"], MAX_POSTS);
                }

                first ??= section;
            }

            return first != null ? SonolusPost.ListFrom(first["items"], MAX_POSTS) : new List<SonolusPost>();
        }

        /// <summary>Characters of a link offered at most; a longer one is not listed.</summary>
        internal const int MAX_LINK_LENGTH = 2048;

        /// <summary>
        /// The http and https addresses in <paramref name="text"/>, each once, in order, at most <see cref="MAX_LINKS"/>;
        /// trailing punctuation a sentence puts after an address is left out. Each is given as parsed
        /// (<see cref="Uri.AbsoluteUri"/>), so what the link card shows is what the browser is handed.
        /// </summary>
        public static IReadOnlyList<string> LinksIn(string text)
        {
            var links = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                return links;
            }

            foreach (Match match in _link.Matches(text))
            {
                string link = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', '~', '*', '_');
                if (links.Count == MAX_LINKS) break;
                if (link.Length <= MAX_LINK_LENGTH
                    && Uri.TryCreate(link, UriKind.Absolute, out Uri uri)
                    && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                    && !string.IsNullOrEmpty(uri.Host)
                    && string.IsNullOrEmpty(uri.UserInfo)
                    && uri.AbsoluteUri.Length <= MAX_LINK_LENGTH
                    && !links.Contains(uri.AbsoluteUri))
                {
                    links.Add(uri.AbsoluteUri);
                }
            }

            return links;
        }
    }
}
