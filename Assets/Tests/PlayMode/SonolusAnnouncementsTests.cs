using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.App.Server;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Sonolus;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>The 公告 page: the server's card first, then its posts; text as written, links only through the link card.</summary>
    public sealed class SonolusAnnouncementsTests
    {
        [UnityTest]
        public IEnumerator ShowsTheServerCardThenPostsAndOpensLinksOnlyThroughTheLinkCard()
        {
            SonolusServerAddress address = SonolusServerAddress.Parse("example.com");
            var session = new SonolusSession(new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl), address);
            SonolusServerInfo info = SonolusServerInfo.From(JObject.Parse(@"{ ""title"": ""Example <b>server</b>"",
                ""description"": ""Hello. Support us at https://ko-fi.com/example."", ""buttons"": [ { ""type"": ""level"" }, { ""type"": ""post"" } ] }"));
            List<SonolusPost> posts = SonolusPost.ListFrom(JArray.Parse(@"[
                { ""name"": ""donations"", ""title"": ""Supporting us"", ""author"": ""Staff"", ""time"": 1757099699000 },
                { ""name"": ""welcome"", ""title"": ""Welcome"" } ]"), 20);
            int announcementCalls = 0;
            var postCalls = new List<string>();
            UniTask<SonolusAnnouncements> GetAnnouncements(CancellationToken token)
            {
                announcementCalls++;
                return UniTask.FromResult(new SonolusAnnouncements(info, posts, null));
            }

            UniTask<SonolusPostDetails> GetPost(string name, CancellationToken token)
            {
                postCalls.Add(name);
                return UniTask.FromResult(SonolusPostDetails.From(new JObject
                {
                    ["item"] = new JObject { ["name"] = name, ["title"] = name },
                    ["description"] = name == "donations" ? "<i>Thanks</i>\nhttps://patreon.com/example\nhttps://ko-fi.com/example" : null
                }));
            }

            ServerScreen screen = ServerScreen.Create();
            SonolusAnnouncementsPage page = null;
            try
            {
                screen.SupportHints = null;
                screen.SetPresented(true, false);
                page = new SonolusAnnouncementsPage(screen, session, GetAnnouncements, GetPost);
                screen.Push(page, false);

                Assert.That(page.IsLoaded, Is.True);
                Assert.That(page.EntryCount, Is.EqualTo(3), "the server's card and two posts");
                Assert.That(page.ArticleText, Does.Contain("Example <b>server</b>"), "server text is plain");
                Assert.That(page.ArticleText, Does.Contain("https://ko-fi.com/example"));
                Assert.That(session.Announcements, Is.Not.Null);

                page.TapLink(0);
                Assert.That(page.LinkPanel.IsOpen, Is.True, "a tap shows the link before anything opens");
                Assert.That(page.LinkPanel.Link, Is.EqualTo("https://ko-fi.com/example"));
                Assert.That(page.TryHandleBack(), Is.True);
                Assert.That(page.LinkPanel.IsOpen, Is.False);
                Assert.That(page.TryHandleBack(), Is.False);

                page.Select(1);
                Assert.That(postCalls, Is.EqualTo(new[] { "donations" }));
                Assert.That(page.ArticleText, Does.Contain("<i>Thanks</i>"));
                page.TapLink(1);
                Assert.That(page.LinkPanel.Link, Is.EqualTo("https://ko-fi.com/example"));
                page.LinkPanel.Close();

                page.Select(2);
                Assert.That(page.ArticleText, Does.Contain("这条公告没有正文。"));
                page.Select(1);
                Assert.That(postCalls, Is.EqualTo(new[] { "donations", "welcome" }), "a post read once is kept");

                var again = new SonolusAnnouncementsPage(screen, session, GetAnnouncements, GetPost);
                screen.Push(again, false);
                Assert.That(announcementCalls, Is.EqualTo(1), "opened again on the same visit, the page asks nothing");
                Assert.That(again.EntryCount, Is.EqualTo(3));
            }
            finally
            {
                page?.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }

            yield return null;
        }

        // review-1 (2026-12-09) P2-1, P2-2, P3-2: switching A → B → A while A loads asks for A once; a post read stays
        // read for the visit, past the page; refresh (the button or a pull) reads the list again, not the server's card,
        // and keeps the post texts (review 2026-12-10 L13); a second refresh while it loads does nothing, and one within the
        // cooldown of the last read only says how long to wait.
        [UnityTest]
        public IEnumerator PostsAreAskedOnceAVisitAndRefreshReadsOnlyTheList()
        {
            SonolusServerAddress address = SonolusServerAddress.Parse("example.com");
            var session = new SonolusSession(new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl), address);
            SonolusServerInfo info = SonolusServerInfo.From(JObject.Parse(@"{ ""title"": ""Example"", ""buttons"": [ { ""type"": ""post"" } ] }"));
            session.Info = info;
            float now = 0f;
            session.Clock = () => now;
            List<SonolusPost> posts = SonolusPost.ListFrom(JArray.Parse(@"[ { ""name"": ""a"", ""title"": ""A"" }, { ""name"": ""b"", ""title"": ""B"" } ]"), 20);
            var announcementCalls = new List<UniTaskCompletionSource<SonolusAnnouncements>>();
            var postCalls = new List<string>();
            var pending = new Dictionary<string, UniTaskCompletionSource<SonolusPostDetails>>();
            UniTask<SonolusAnnouncements> GetAnnouncements(CancellationToken token)
            {
                var source = new UniTaskCompletionSource<SonolusAnnouncements>();
                announcementCalls.Add(source);
                return source.Task;
            }

            UniTask<SonolusPostDetails> GetPost(string name, CancellationToken token)
            {
                postCalls.Add(name);
                pending[name] = new UniTaskCompletionSource<SonolusPostDetails>();
                return pending[name].Task;
            }

            SonolusPostDetails Details(string text) => SonolusPostDetails.From(new JObject
            {
                ["item"] = new JObject { ["name"] = "whatever the page says" },
                ["description"] = text
            });

            ServerScreen screen = ServerScreen.Create();
            SonolusAnnouncementsPage page = null;
            try
            {
                screen.SupportHints = null;
                screen.SetPresented(true, false);
                page = new SonolusAnnouncementsPage(screen, session, GetAnnouncements, GetPost);
                screen.Push(page, false);
                announcementCalls[0].TrySetResult(new SonolusAnnouncements(info, posts, null));
                yield return null;
                Assert.That(page.EntryCount, Is.EqualTo(3));

                page.Select(1);
                page.Select(2);
                page.Select(1);
                Assert.That(postCalls, Is.EqualTo(new[] { "a", "b" }), "A, still on its way, is not asked for again");
                pending["a"].TrySetResult(Details("text of A"));
                yield return null;
                Assert.That(page.ArticleText, Does.Contain("text of A"));
                Assert.That(page.ArticleText, Does.Contain("A"), "the heading is the list's");
                pending["b"].TrySetResult(Details("text of B"));
                yield return null;
                page.Select(2);
                Assert.That(page.ArticleText, Does.Contain("text of B"), "B finished while A was shown, into the cache");

                // Another page on the same visit: the posts read stay read.
                screen.Back();
                var again = new SonolusAnnouncementsPage(screen, session, GetAnnouncements, GetPost);
                screen.Push(again, false);
                again.Select(1);
                again.Select(2);
                Assert.That(postCalls, Is.EqualTo(new[] { "a", "b" }));
                Assert.That(announcementCalls, Has.Count.EqualTo(1));

                // Refresh: within the cooldown of the first read, only a toast; after it, the list again, the card kept;
                // a second tap while it loads sends nothing.
                Button refresh = again.Root.GetComponentsInChildren<Button>(true).First(button => button.name == "Refresh");
                now = SonolusSession.REFRESH_COOLDOWN_SECONDS - 0.5f;
                refresh.onClick.Invoke();
                Assert.That(announcementCalls, Has.Count.EqualTo(1), "too soon after the page read it");
                Assert.That(ToastShows(screen, "刚刚刷新过，1 秒后才能再刷新。"), Is.True);
                now = SonolusSession.REFRESH_COOLDOWN_SECONDS;
                refresh.onClick.Invoke();
                refresh.onClick.Invoke();
                Assert.That(announcementCalls, Has.Count.EqualTo(2));
                Assert.That(session.Info, Is.SameAs(info), "the server's card is kept");
                announcementCalls[1].TrySetResult(new SonolusAnnouncements(info, posts, null));
                yield return null;
                again.Select(1);
                Assert.That(postCalls, Is.EqualTo(new[] { "a", "b" }), "the post texts are kept");
                Assert.That(again.ArticleText, Does.Contain("text of A"));

                // Pulling the list down: a short pull does nothing; past the mark it refreshes, and again while that
                // loads, nothing.
                PullToRefresh pull = again.Root.GetComponentInChildren<PullToRefresh>();
                Pull(pull, PullToRefresh.THRESHOLD * 0.5f);
                Assert.That(announcementCalls, Has.Count.EqualTo(2), "a short pull");
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS - 1f;
                Pull(pull, PullToRefresh.THRESHOLD + 10f);
                Assert.That(announcementCalls, Has.Count.EqualTo(2), "a pull waits out the cooldown like the button");
                now += 1f;
                Pull(pull, PullToRefresh.THRESHOLD + 10f);
                Pull(pull, PullToRefresh.THRESHOLD + 10f);
                Assert.That(announcementCalls, Has.Count.EqualTo(3));
                announcementCalls[2].TrySetResult(new SonolusAnnouncements(info, posts, null));
                yield return null;
                Assert.That(again.EntryCount, Is.EqualTo(3));
                again.Select(1);
                Assert.That(postCalls, Is.EqualTo(new[] { "a", "b" }));
                Assert.That(session.Info, Is.SameAs(info));
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // Review 2026-12-10 L11: a refresh that fails, as an error or as posts that could not be read, keeps the posts and
        // the text on screen, and says so.
        [UnityTest]
        public IEnumerator AFailedRefreshKeepsThePosts()
        {
            SonolusServerAddress address = SonolusServerAddress.Parse("example.com");
            float now = 0f;
            var session = new SonolusSession(new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl), address) { Clock = () => now };
            SonolusServerInfo info = SonolusServerInfo.From(JObject.Parse(@"{ ""title"": ""Example"", ""buttons"": [ { ""type"": ""post"" } ] }"));
            List<SonolusPost> posts = SonolusPost.ListFrom(JArray.Parse(@"[ { ""name"": ""a"", ""title"": ""A"" } ]"), 20);
            var kept = new SonolusAnnouncements(info, posts, null);
            UniTaskCompletionSource<SonolusAnnouncements> answer = null;
            int postCalls = 0;
            ServerScreen screen = ServerScreen.Create();
            try
            {
                screen.SupportHints = null;
                screen.SetPresented(true, false);
                var page = new SonolusAnnouncementsPage(screen, session, token => (answer = new UniTaskCompletionSource<SonolusAnnouncements>()).Task,
                    (name, token) =>
                    {
                        postCalls++;
                        return UniTask.FromResult(SonolusPostDetails.From(new JObject { ["item"] = new JObject { ["name"] = name }, ["description"] = "text of A" }));
                    });
                screen.Push(page, false);
                answer.TrySetResult(kept);
                yield return null;
                page.Select(1);
                Button refresh = page.Root.GetComponentsInChildren<Button>(true).First(button => button.name == "Refresh");

                foreach (bool thrown in new[] { true, false })
                {
                    now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                    refresh.onClick.Invoke();
                    yield return null;
                    Assert.That(page.EntryCount, Is.EqualTo(2), "kept while the new list is on its way");
                    Assert.That(page.ArticleText, Does.Contain("text of A"));
                    if (thrown) answer.TrySetException(new SonolusException("服务器暂时不可用（503）。"));
                    else answer.TrySetResult(new SonolusAnnouncements(info, null, "服务器暂时不可用（502）。"));
                    yield return null;
                    Assert.That(page.EntryCount, Is.EqualTo(2), "kept when it fails");
                    Assert.That(page.ArticleText, Does.Contain("text of A"));
                    Assert.That(session.Announcements, Is.SameAs(kept), "for the next page of this visit too");
                    Assert.That(ToastShows(screen, "没能刷新：服务器暂时不可用（" + (thrown ? "503" : "502") + "）。"), Is.True);
                }

                // One that succeeds keeps the post being read on screen, without asking for it again.
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                refresh.onClick.Invoke();
                answer.TrySetResult(new SonolusAnnouncements(info, SonolusPost.ListFrom(JArray.Parse(@"[ { ""name"": ""b"", ""title"": ""B"" }, { ""name"": ""a"", ""title"": ""A"" } ]"), 20), null));
                yield return null;
                Assert.That(page.EntryCount, Is.EqualTo(3));
                Assert.That(page.ArticleText, Does.Contain("text of A"));
                Assert.That(postCalls, Is.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        internal static bool ToastShows(ServerScreen screen, string message) =>
            screen.GetComponentsInChildren<TMP_Text>(true).Any(text => text.text == message);

        /// <summary>A drag on the list that ends with its content <paramref name="distance"/> past the top.</summary>
        internal static void Pull(PullToRefresh pull, float distance)
        {
            ScrollRect scroll = pull.GetComponent<ScrollRect>();
            var drag = new PointerEventData(EventSystem.current);
            pull.OnBeginDrag(drag);
            scroll.content.anchoredPosition = new Vector2(0f, -distance);
            pull.OnEndDrag(drag);
            scroll.content.anchoredPosition = Vector2.zero;
        }

        [UnityTest]
        public IEnumerator PostsThatFailLeaveTheServerCardStanding()
        {
            SonolusServerAddress address = SonolusServerAddress.Parse("example.com");
            var session = new SonolusSession(new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl), address);
            SonolusServerInfo info = SonolusServerInfo.From(JObject.Parse(@"{ ""title"": ""Example"", ""buttons"": [ { ""type"": ""post"" } ] }"));
            ServerScreen screen = ServerScreen.Create();
            try
            {
                screen.SupportHints = null;
                screen.SetPresented(true, false);
                var page = new SonolusAnnouncementsPage(screen, session,
                    token => UniTask.FromResult(new SonolusAnnouncements(info, null, "服务器暂时不可用（503）。")),
                    (name, token) => throw new InvalidOperationException("no posts to read"));
                screen.Push(page, false);

                Assert.That(page.EntryCount, Is.EqualTo(1));
                Assert.That(page.ArticleText, Does.Contain("服务器没有写简介。"));
                string list = string.Join("\n", Array.ConvertAll(page.Root.Find("Body/List").GetComponentsInChildren<TMP_Text>(), text => text.text));
                Assert.That(list, Does.Contain("公告列表没能读取：服务器暂时不可用（503）。"));
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }

            yield return null;
        }
    }
}
