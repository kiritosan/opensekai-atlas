using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.Infrastructure.Sonolus;
using UnityEngine.TestTools;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    public sealed class SonolusLevelDetailsCacheTests
    {
        private string _root;
        private double _now;
        private Func<string, string> _previousResponder;
        private readonly List<string> _asked = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "sonolus-details-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _now = 100;
            _asked.Clear();
            _previousResponder = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                string name = new Uri(url).AbsolutePath;
                name = name.Substring(name.LastIndexOf('/') + 1);
                _asked.Add(name);
                string path = Path.Combine(_root, name + ".json");
                File.WriteAllText(path, new JObject { ["item"] = new JObject { ["name"] = name, ["title"] = name } }.ToString());
                return new Uri(path).AbsoluteUri;
            };
        }

        [TearDown]
        public void TearDown()
        {
            SonolusClient.CaptureResponder = _previousResponder;
            Directory.Delete(_root, true);
        }

        [UnityTest]
        public IEnumerator ServerSettingsGoWithEveryRequestAndChangingThemForgetsKeptDetails() => UniTask.ToCoroutine(async () =>
        {
            var urls = new List<string>();
            Func<string, string> answer = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                urls.Add(url);
                return answer(url);
            };
            var client = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now)
            {
                Configuration = new[]
                {
                    new KeyValuePair<string, string>("levelbg", "black"),
                    new KeyValuePair<string, string>("genre", "pop")
                }
            };

            await client.ListLevelsAsync(new[]
            {
                new KeyValuePair<string, string>("type", "advanced"),
                new KeyValuePair<string, string>("genre", "rock")
            }, 0, null, CancellationToken.None);
            string list = new Uri(urls[0]).Query;
            Assert.That(list, Does.Contain("levelbg=black"));
            Assert.That(list, Does.Contain("genre=rock").And.Not.Contain("genre=pop"), "the request's own parameter wins");

            await client.GetLevelAsync("alpha", CancellationToken.None);
            Assert.That(new Uri(urls[1]).Query, Does.Contain("levelbg=black"));
            await client.GetLevelAsync("alpha", CancellationToken.None);
            Assert.That(_asked, Is.EqualTo(new[] { "list", "alpha" }));

            client.Configuration = null;
            await client.GetLevelAsync("alpha", CancellationToken.None);
            Assert.That(_asked, Is.EqualTo(new[] { "list", "alpha", "alpha" }), "other settings may change the answer");
            Assert.That(new Uri(urls[2]).Query, Does.Not.Contain("levelbg"));

            client.Configuration = Array.Empty<KeyValuePair<string, string>>();
            await client.GetLevelAsync("alpha", CancellationToken.None);
            Assert.That(_asked, Is.EqualTo(new[] { "list", "alpha", "alpha" }), "the same settings again forget nothing");
        });

        // review-1 (2026-12-09) P1-4, P1-3, P2-3, P2-4: the settings never go with /info, posts cost one request each, a
        // post page is kept whatever name it gives itself, and a name that would lead elsewhere is never sent.
        [UnityTest]
        public IEnumerator InfoGoesWithoutSettingsAndPostsAreOneRequestEach() => UniTask.ToCoroutine(async () =>
        {
            var urls = new List<string>();
            Func<string, string> answer = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                urls.Add(url);
                string path = new Uri(url).AbsolutePath;
                if (path.EndsWith("/sonolus/info", StringComparison.Ordinal))
                {
                    string info = Path.Combine(_root, "server-info.json");
                    File.WriteAllText(info, @"{ ""title"": ""S"", ""buttons"": [ { ""type"": ""level"" }, { ""type"": ""post"" } ] }");
                    return new Uri(info).AbsoluteUri;
                }

                if (path.EndsWith("/sonolus/posts/info", StringComparison.Ordinal))
                {
                    // Neither a post section nor #ANNOUNCEMENT: nothing else is asked.
                    string posts = Path.Combine(_root, "posts-info.json");
                    File.WriteAllText(posts, @"{ ""sections"": [ { ""title"": ""#LEVELS"", ""itemType"": ""level"", ""items"": [] } ] }");
                    return new Uri(posts).AbsoluteUri;
                }

                return answer(url);
            };
            var client = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now)
            {
                Configuration = new[] { new KeyValuePair<string, string>("levelbg", "black") }
            };

            SonolusServerInfo server = await client.GetServerInfoAsync(CancellationToken.None);
            Assert.That(new Uri(urls[0]).Query, Does.Not.Contain("levelbg"), "/info can always be read, whatever was saved");

            SonolusAnnouncements announcements = await client.GetAnnouncementsAsync(server, CancellationToken.None);
            Assert.That(announcements.Posts, Is.Empty);
            Assert.That(announcements.PostsError, Is.Null);
            Assert.That(urls.Count, Is.EqualTo(2), "one post request, no /posts/list after it");

            // The harness answers every post page with an item named after the last path segment; "other" is asked for
            // and the page says it is "other", but a page naming another post is kept just the same.
            SonolusClient.CaptureResponder = url =>
            {
                urls.Add(url);
                string path = Path.Combine(_root, "post.json");
                File.WriteAllText(path, @"{ ""item"": { ""name"": ""not-what-was-asked"" }, ""description"": ""Hello"" }");
                return new Uri(path).AbsoluteUri;
            };
            SonolusPostDetails details = await client.GetPostAsync("other", CancellationToken.None);
            Assert.That(details.Description, Is.EqualTo("Hello"));

            int before = urls.Count;
            foreach (string name in new[] { ".", ".." })
            {
                SonolusException refused = null;
                try
                {
                    await client.GetPostAsync(name, CancellationToken.None);
                }
                catch (SonolusException exception)
                {
                    refused = exception;
                }

                Assert.That(refused, Is.Not.Null, name);
            }

            Assert.That(urls.Count, Is.EqualTo(before), "refused before anything is sent");
        });

        // review-1 P1-3, as amended: a server whose post home page is missing (404, 422: UntitledCharts) is asked for
        // /posts/list in its place, once, and the answer says so for the card to keep; a card that keeps it asks the list
        // alone. Any other failure asks nothing more. Only the game marks a card: /info cannot.
        [UnityTest]
        public IEnumerator AMissingPostHomePageFallsBackToTheListOnceAndIsRemembered() => UniTask.ToCoroutine(async () =>
        {
            string homeStatus = "422 Unprocessable Entity";
            string listStatus = "200 OK";
            var paths = new List<string>();
            using var server = new SonolusRequestGateTests.LocalServer(path =>
            {
                lock (paths) paths.Add(path);
                return path.StartsWith("/sonolus/posts/list", StringComparison.Ordinal)
                    ? Answer(listStatus, @"{ ""pageCount"": 1, ""items"": [ { ""name"": ""p1"", ""title"": ""Hello"" } ] }")
                    : Answer(homeStatus, "{}");
            });
            SonolusClient.CaptureResponder = url => server.Url(new Uri(url).PathAndQuery);
            var client = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now);
            JObject card = SonolusServerInfo.CardOf(JObject.Parse(@"{ ""title"": ""S"", ""buttons"": [ { ""type"": ""post"" } ], ""postsFrom"": ""list"" }"));
            SonolusServerInfo info = SonolusServerInfo.From(card);
            Assert.That(info.PostsFromList, Is.False, "a server cannot mark its own card");

            List<string> Asked()
            {
                lock (paths)
                {
                    var asked = paths.Select(path => path.Split('?')[0]).ToList();
                    paths.Clear();
                    return asked;
                }
            }

            SonolusAnnouncements found = await client.GetAnnouncementsAsync(info, CancellationToken.None);
            Assert.That(Asked(), Is.EqualTo(new[] { "/sonolus/posts/info", "/sonolus/posts/list" }));
            Assert.That(found.FoundPostsList, Is.True);
            Assert.That(found.PostsError, Is.Null);
            Assert.That(found.Posts.Select(post => post.Title), Is.EqualTo(new[] { "Hello" }));

            SonolusServerInfo marked = SonolusServerInfo.From(SonolusServerInfo.WithPostsFromList(card));
            Assert.That(marked.PostsFromList, Is.True);
            SonolusAnnouncements again = await client.GetAnnouncementsAsync(marked, CancellationToken.None);
            Assert.That(Asked(), Is.EqualTo(new[] { "/sonolus/posts/list" }), "the list alone, once remembered");
            Assert.That(again.Posts, Has.Count.EqualTo(1));
            Assert.That(again.FoundPostsList, Is.False, "nothing new to remember");

            // Missing, and the list fails too: still remembered, so the home page is not asked again.
            homeStatus = "404 Not Found";
            listStatus = "500 Internal Server Error";
            SonolusAnnouncements bothFail = await client.GetAnnouncementsAsync(info, CancellationToken.None);
            Assert.That(Asked(), Is.EqualTo(new[] { "/sonolus/posts/info", "/sonolus/posts/list" }));
            Assert.That(bothFail.FoundPostsList, Is.True);
            Assert.That(bothFail.PostsError, Is.Not.Null);

            foreach (string status in new[] { "500 Internal Server Error", "403 Forbidden", "401 Unauthorized" })
            {
                homeStatus = status;
                SonolusAnnouncements failed = await client.GetAnnouncementsAsync(info, CancellationToken.None);
                Assert.That(Asked(), Is.EqualTo(new[] { "/sonolus/posts/info" }), status + ": nothing more is asked");
                Assert.That(failed.FoundPostsList, Is.False, status);
                Assert.That(failed.PostsError, Is.Not.Null, status);
            }
        });

        private static string Answer(string status, string body) =>
            "HTTP/1.1 " + status + "\r\nContent-Type: application/json\r\nContent-Length: " + System.Text.Encoding.UTF8.GetByteCount(body) + "\r\n\r\n" + body;

        [UnityTest]
        public IEnumerator ALevelOpenedAgainSoonIsNotAskedForAgain() => UniTask.ToCoroutine(async () =>
        {
            var client = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now);
            SonolusLevelDetails first = await client.GetLevelAsync("alpha", CancellationToken.None);
            _now += SonolusClient.DETAILS_LIFETIME_SECONDS - 1;
            Assert.That(await client.GetLevelAsync("alpha", CancellationToken.None), Is.SameAs(first));
            await client.GetLevelAsync("beta", CancellationToken.None);
            Assert.That(_asked, Is.EqualTo(new[] { "alpha", "beta" }));

            _now += 2;
            Assert.That(await client.GetLevelAsync("alpha", CancellationToken.None), Is.Not.SameAs(first), "kept details expire");
            await client.ReadLevelDetailsAsync("beta", CancellationToken.None);
            Assert.That(_asked, Is.EqualTo(new[] { "alpha", "beta", "alpha", "beta" }), "a Ranked check always reads the server");

            var other = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now);
            await other.GetLevelAsync("alpha", CancellationToken.None);
            Assert.That(_asked, Has.Count.EqualTo(5), "each server session keeps its own");
        });

        // review-check: each endpoint has its own JSON limit. 3 MiB of details is read (they are kept whole in the
        // package); the same size from a list is refused before parsing.
        [UnityTest]
        public IEnumerator DetailsMayBeLargerThanAList() => UniTask.ToCoroutine(async () =>
        {
            string padding = new string('x', 3 * 1024 * 1024);
            string details = Path.Combine(_root, "big-details.json");
            File.WriteAllText(details, new JObject { ["item"] = new JObject { ["name"] = "big", ["title"] = "big" }, ["description"] = padding }.ToString());
            string list = Path.Combine(_root, "big-list.json");
            File.WriteAllText(list, new JObject { ["items"] = new JArray(), ["pad"] = padding }.ToString());
            SonolusClient.CaptureResponder = url => new Uri(new Uri(url).AbsolutePath.EndsWith("/list") ? list : details).AbsoluteUri;
            var client = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now);

            Assert.That((await client.GetLevelAsync("big", CancellationToken.None)).Level.Name, Is.EqualTo("big"));
            SonolusException refused = null;
            try
            {
                await client.ListLevelsAsync(null, 0, null, CancellationToken.None);
            }
            catch (SonolusException exception)
            {
                refused = exception;
            }

            Assert.That(refused?.IsTooLarge, Is.True);
        });

        [UnityTest]
        public IEnumerator AnExplicitRefreshReplacesFreshCachedDetails() => UniTask.ToCoroutine(async () =>
        {
            var client = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now);
            SonolusLevelDetails first = await client.GetLevelAsync("alpha", CancellationToken.None);
            SonolusLevelDetails refreshed = await client.RefreshLevelAsync("alpha", CancellationToken.None);

            Assert.That(refreshed, Is.Not.SameAs(first));
            Assert.That(await client.GetLevelAsync("alpha", CancellationToken.None), Is.SameAs(refreshed));
            Assert.That(_asked, Is.EqualTo(new[] { "alpha", "alpha" }));
        });

        [UnityTest]
        public IEnumerator AFullCacheLetsOnlyItsLeastRecentlyUsedGo() => UniTask.ToCoroutine(async () =>
        {
            var client = new SonolusClient(SonolusServerAddress.Parse("https://charts.test"), () => _now);
            for (int i = 0; i < SonolusClient.MAX_KEPT_DETAILS; i++)
            {
                await client.GetLevelAsync("level" + i, CancellationToken.None);
            }

            SonolusLevelDetails first = await client.GetLevelAsync("level0", CancellationToken.None);
            await client.GetLevelAsync("one-more", CancellationToken.None);
            _asked.Clear();

            Assert.That(await client.GetLevelAsync("level0", CancellationToken.None), Is.SameAs(first), "read just now, so kept");
            await client.GetLevelAsync("level2", CancellationToken.None);
            Assert.That(_asked, Is.Empty, "the rest stay too");
            await client.GetLevelAsync("level1", CancellationToken.None);
            Assert.That(_asked, Is.EqualTo(new[] { "level1" }), "only the least recently used was let go");
        });
    }
}
