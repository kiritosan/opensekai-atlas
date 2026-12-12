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
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OpenSekai.Tests.PlayMode
{
    public sealed class SonolusBrowseTests
    {
        [UnityTest]
        public IEnumerator LocalizesSbugaSearchLabelsAndKeepsTheServersQueryValues()
        {
            var info = SonolusLevelsInfo.From(JObject.Parse(@"{
                ""searches"": [{ ""type"": ""advanced"", ""title"": ""#ADVANCED"", ""options"": [
                    { ""query"": ""keywords"", ""name"": ""#KEYWORDS"", ""type"": ""text"", ""placeholder"": ""#KEYWORDS_PLACEHOLDER"" },
                    { ""query"": ""category"", ""name"": ""#CATEGORY"", ""type"": ""multi"", ""def"": [true],
                      ""values"": [{ ""name"": ""Inst.ver."", ""title"": ""Instrumental ver."" }] },
                    { ""query"": ""difficulty"", ""name"": ""#DIFFICULTY"", ""type"": ""select"", ""def"": ""append"",
                      ""values"": [{ ""name"": ""append"", ""title"": ""#SPECIAL"" }] },
                    { ""query"": ""order"", ""name"": ""#SORT"", ""type"": ""select"", ""def"": ""desc"",
                      ""values"": [{ ""name"": ""desc"", ""title"": ""Descending"" }] }
                ] }]
            }"));
            var screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                using var panel = new SonolusSearchPanel(screen, SonolusServerAddress.Parse("sonolus.sbuga.com"), null);
                panel.SetSearch(info.Searches.Single());
                var labels = screen.ModalLayer.Find("AdvancedSearch").GetComponentsInChildren<TMP_Text>(true)
                    .Select(label => label.text);
                Assert.That(labels, Is.SupersetOf(new[] { "高级搜索", "输入关键词", "演唱版本", "纯伴奏版", "APPEND", "排序顺序", "降序" }));

                var query = panel.BuildQuery(out bool changed).ToDictionary(pair => pair.Key, pair => pair.Value);
                Assert.That(changed, Is.False);
                Assert.That(query["type"], Is.EqualTo("advanced"));
                Assert.That(query["category"], Is.EqualTo("Inst.ver."));
                Assert.That(query["difficulty"], Is.EqualTo("append"));
                Assert.That(query["order"], Is.EqualTo("desc"));
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator ManySearchTagsWrapInsideTheirRowAndPushTheNextRowDown()
        {
            // Next SEKAI's 包含标签 / 排除标签 list every tag the server knows.
            var values = new JArray(Enumerable.Range(1, 24).Select(i => new JObject { ["name"] = "tag" + i, ["title"] = "Tag number " + i }));
            var info = SonolusLevelsInfo.From(new JObject
            {
                ["searches"] = new JArray(new JObject
                {
                    ["type"] = "advanced",
                    ["title"] = "#ADVANCED",
                    ["options"] = new JArray(
                        new JObject { ["query"] = "tags", ["name"] = "Include tags", ["type"] = "multi", ["values"] = values },
                        new JObject { ["query"] = "author", ["name"] = "Author", ["type"] = "text" })
                })
            });
            var screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                using var panel = new SonolusSearchPanel(screen, SonolusServerAddress.Parse("example.com"), null);
                panel.SetSearch(info.Searches.Single());
                Transform root = screen.ModalLayer.Find("AdvancedSearch");
                var tagRow = (RectTransform)root.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "Row-Include tags");
                var authorRow = (RectTransform)root.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "Row-Author");
                var chipArea = (RectTransform)tagRow.Find("Chips");
                var chips = chipArea.Cast<RectTransform>().ToList();
                Assert.That(chips, Has.Count.EqualTo(24));

                Rect area = WorldRect(chipArea);
                Rect row = WorldRect(tagRow);
                foreach (RectTransform chip in chips)
                {
                    Rect bounds = WorldRect(chip);
                    string name = chip.GetComponentInChildren<TMP_Text>().text;
                    Assert.That(bounds.xMin, Is.GreaterThanOrEqualTo(area.xMin - 0.5f), name + " stays right of the label");
                    Assert.That(bounds.xMax, Is.LessThanOrEqualTo(area.xMax + 0.5f), name + " is not cut off on the right");
                    Assert.That(bounds.yMin, Is.GreaterThanOrEqualTo(row.yMin - 0.5f), name + " is inside its row");
                }

                Assert.That(chips.Select(chip => Mathf.Round(chip.anchoredPosition.y)).Distinct().Count(), Is.GreaterThan(1), "the tags wrap");
                Assert.That(WorldRect(authorRow).yMax, Is.LessThanOrEqualTo(row.yMin + 0.5f), "the next row starts below the last line of tags");
                var group = (RectTransform)tagRow.parent;
                Assert.That(WorldRect(group).yMin, Is.LessThanOrEqualTo(WorldRect(authorRow).yMin + 0.5f), "the group holds every row");
                Assert.That(WorldRect((RectTransform)group.parent).yMin, Is.LessThanOrEqualTo(WorldRect(group).yMin), "the list scrolls down to the last row");
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
            yield return null;
        }

        private static Rect WorldRect(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
        }

        [UnityTest]
        public IEnumerator DetailErrorFollowsTheSelectedTabAndRetryLoadsIt()
        {
            var first = new UniTaskCompletionSource<SonolusLevelDetails>();
            var retry = new UniTaskCompletionSource<SonolusLevelDetails>();
            int calls = 0;
            var address = SonolusServerAddress.Parse("example.com");
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
            var session = new SonolusSession(entry, address);
            var item = new Newtonsoft.Json.Linq.JObject { ["name"] = "test" };
            var screen = ServerScreen.Create();
            SonolusLevelPage page = null;
            try
            {
                screen.SetPresented(true, false);
                page = new SonolusLevelPage(screen, session, SonolusLevel.From(item),
                    (_, __) => ++calls == 1 ? first.Task : retry.Task);
                page.OnShown();
                page.ShowTab(1);
                page.ShowTab(0);
                page.ShowTab(2);
                first.TrySetException(new SonolusException("detail request failed"));
                page.OnHidden();
                page.OnShown();
                page.ShowTab(1);
                var status = page.Root.GetComponentsInChildren<TMP_Text>(true)
                    .Single(text => text.text == "detail request failed" && text.gameObject.activeInHierarchy);
                status.transform.parent.Find("Retry").GetComponent<Button>().onClick.Invoke();
                Assert.That(calls, Is.EqualTo(2));
                retry.TrySetResult(SonolusLevelDetails.From(new Newtonsoft.Json.Linq.JObject { ["item"] = item }));
                Assert.That(page.HasDetails, Is.True);
                Assert.That(status.text, Does.Not.Contain("failed"));
            }
            finally
            {
                page?.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }
            yield return null;
        }

        // Data the parser let through but a page cannot use ends in an error with a retry, not a page
        // stuck on its loading text.
        [UnityTest]
        public IEnumerator AnUnexpectedDetailFailureShowsAnErrorWithRetry()
        {
            int calls = 0;
            var address = SonolusServerAddress.Parse("example.com");
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
            var session = new SonolusSession(entry, address);
            var item = new JObject { ["name"] = "test" };
            var screen = ServerScreen.Create();
            SonolusLevelPage page = null;
            try
            {
                screen.SetPresented(true, false);
                LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("IndexOutOfRangeException"));
                page = new SonolusLevelPage(screen, session, SonolusLevel.From(item), (_, __) => ++calls == 1
                    ? UniTask.FromException<SonolusLevelDetails>(new IndexOutOfRangeException())
                    : UniTask.FromResult(SonolusLevelDetails.From(new JObject { ["item"] = item })));
                page.OnShown();
                var status = page.Root.GetComponentsInChildren<TMP_Text>(true)
                    .Single(text => text.text == "服务器返回了无法识别的数据。" && text.gameObject.activeInHierarchy);
                Button retry = status.transform.parent.Find("Retry").GetComponent<Button>();
                Assert.That(retry.gameObject.activeInHierarchy, Is.True);
                retry.onClick.Invoke();
                Assert.That(calls, Is.EqualTo(2));
                Assert.That(page.HasDetails, Is.True);
            }
            finally
            {
                page?.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator AnUnexpectedListFailureShowsAnErrorWithRetry()
        {
            int calls = 0;
            SonolusServerAddress address = SonolusServerAddress.Parse("example.com");
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
            var session = new SonolusSession(entry, address) { LevelsInfo = SonolusLevelsInfo.From(null) };
            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            try
            {
                screen.SetPresented(true, false);
                LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("InvalidOperationException"));
                browse = new SonolusBrowsePage(screen, session, (query, page, cursor, token) => ++calls == 1
                    ? UniTask.FromException<SonolusPage<SonolusLevel>>(new InvalidOperationException())
                    : UniTask.FromResult(new SonolusPage<SonolusLevel>(Array.Empty<SonolusLevel>(), 0, null)));
                var status = browse.Root.Find("Body/Status/Text").GetComponent<TMP_Text>();

                browse.Search("test chart");
                Assert.That(status.text, Is.EqualTo("服务器返回了无法识别的数据。"));
                Button retry = status.transform.parent.Find("Retry").GetComponent<Button>();
                Assert.That(retry.gameObject.activeInHierarchy, Is.True);
                browse.Root.Find("Modes/Mode-首页").GetComponent<Button>().onClick.Invoke();
                Assert.That(retry.gameObject.activeInHierarchy, Is.False);
                browse.Root.Find("Modes/Mode-搜索结果").GetComponent<Button>().onClick.Invoke();
                Assert.That(retry.gameObject.activeInHierarchy, Is.True, "coming back shows the failure");
                Assert.That(calls, Is.EqualTo(1), "and asks nothing");
                retry.onClick.Invoke();
                Assert.That(calls, Is.EqualTo(2));
                Assert.That(status.text, Is.EqualTo("没有找到符合条件的谱面"));
            }
            finally
            {
                browse?.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator DetailTagsRenderTheirTextAndWrapAboveTheTabs()
        {
            var address = SonolusServerAddress.Parse("https://coconut.sonolus.com/next-sekai");
            var session = new SonolusSession(new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl), address);
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var item = new JObject
            {
                ["name"] = "test",
                ["title"] = "<size=400><color=red>Loud</color>",
                ["author"] = "##:LandiaMite#1454780",
                ["tags"] = new JArray(
                    new JObject { ["title"] = "<b>bold</b>" },
                    new JObject { ["title"] = "269", ["icon"] = "heartHollow" },
                    new JObject { ["title"] = "28", ["icon"] = "comment" },
                    new JObject { ["title"] = "##TIME_RELATIVE:" + (now - 5 * 3_600_000L) },
                    new JObject { ["title"] = "#EPILEPSY", ["icon"] = "warning" },
                    new JObject { ["title"] = "#EXPLICIT", ["icon"] = "warning" },
                    new JObject { ["title"] = "#MASTER" },
                    new JObject { ["title"] = "#MULTI_FINGER" },
                    new JObject { ["title"] = "#GIMMICK" },
                    new JObject { ["title"] = "Dynamic Stages" },
                    new JObject { ["title"] = "NCP 26.11" },
                    new JObject { ["title"] = "CotW", ["icon"] = "medal" },
                    new JObject { ["title"] = "#LONG_VERSION" },
                    new JObject { ["title"] = "6+ Input" },
                    new JObject { ["title"] = "##LOCALIZE:{\"en\":\"Next Charting Party 25.12 Finalist\"}" },
                    new JObject { ["title"] = "#COLLABORATION" })
            };
            var details = SonolusLevelDetails.From(new JObject { ["item"] = item });
            var screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                using var page = new SonolusLevelPage(screen, session, details.Level, (_, __) => UniTask.FromResult(details));
                yield return null;

                var right = (RectTransform)page.Root.Find("Main/Right");
                var tags = (RectTransform)right.Find("Tags");
                Assert.That(tags.rect.width, Is.GreaterThan(0f));
                var chips = tags.Cast<RectTransform>().Where(chip => chip.gameObject.activeSelf).ToList();
                var labels = chips.Select(chip => chip.GetComponentInChildren<TMP_Text>().text).ToList();
                Assert.That(labels, Is.SupersetOf(new[] { "5 小时前", "光敏警告", "MASTER", "多指", "特殊机制", "动态舞台", "本周谱面", "长版" }));
                Assert.That(right.Find("Credit-谱面作者").GetComponent<TMP_Text>().text, Is.EqualTo("LandiaMite#1454780"));

                // P3-23: a server's tags are shown as written, not read as TMP rich text.
                var title = right.Find("Title").GetComponent<TMP_Text>();
                Assert.That(title.richText, Is.False);
                Assert.That(title.text, Is.EqualTo("<size=400><color=red>Loud</color>"));
                TMP_Text bold = chips.Select(chip => chip.GetComponentInChildren<TMP_Text>()).Single(label => label.text == "<b>bold</b>");
                Assert.That(bold.richText, Is.False);
                Assert.That(right.Find("Credit-谱面作者").GetComponent<TMP_Text>().richText, Is.False);

                float rowStep = ServerWidgets.CHIP_HEIGHT;
                Assert.That(chips.Sum(chip => chip.rect.width), Is.GreaterThan(tags.rect.width), "the tags are too many for one row");
                Assert.That(chips.Select(chip => chip.anchoredPosition.y).Distinct().Count(), Is.GreaterThan(1), "the tags wrap onto a second row");
                foreach (RectTransform chip in chips)
                {
                    Assert.That(chip.anchoredPosition.x + chip.rect.width, Is.LessThanOrEqualTo(tags.rect.width + 0.5f), labels[chips.IndexOf(chip)]);
                    Assert.That(-chip.anchoredPosition.y + rowStep, Is.LessThanOrEqualTo(tags.rect.height + 0.5f), "every row is inside the tag strip");
                }

                var tabs = (RectTransform)right.Find("Tabs");
                Assert.That(-tabs.anchoredPosition.y, Is.GreaterThanOrEqualTo(-tags.anchoredPosition.y + tags.rect.height), "the tabs sit below the last row");
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator UninstalledDetailsDistinguishListeningTemporaryPlayAndDownload()
        {
            var address = SonolusServerAddress.Parse("example.invalid");
            var session = new SonolusSession(new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl), address);
            var item = new JObject
            {
                ["name"] = Guid.NewGuid().ToString("N"),
                ["engine"] = new JObject { ["name"] = SonolusLevelInstaller.SUPPORTED_ENGINE },
                ["data"] = new JObject { ["url"] = "/chart" },
                ["bgm"] = new JObject { ["url"] = "/music" },
                ["preview"] = new JObject { ["url"] = "/preview" }
            };
            var details = SonolusLevelDetails.From(new JObject { ["item"] = item });
            var screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                using var page = new SonolusLevelPage(screen, session, details.Level, (_, __) => UniTask.FromResult(details));
                page.OnShown();
                var actions = page.Root.Find("Main/Left");
                Assert.That(screen.Preview.IsLoading, Is.True, "opening the details starts the preview");
                Assert.That(actions.Find("Preview").GetComponentInChildren<TMP_Text>().text, Is.EqualTo("加载试听…"));
                Assert.That(MenuMusic.IsHeldBy(screen.Preview), Is.False, "the menu music plays on while the preview downloads");
                yield return null;

                Assert.That(actions.Find("Play").GetComponentInChildren<TMP_Text>().text, Is.EqualTo("临时游玩"));
                Assert.That(actions.Find("Download").GetComponentInChildren<TMP_Text>().text, Is.EqualTo("下载"));
                Assert.That(actions.Find("State").GetComponent<TMP_Text>().text, Does.Contain("曲包加入曲库"));
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator LevelWithOnlyItsMusicHasNoPreview()
        {
            var address = SonolusServerAddress.Parse("example.invalid");
            var session = new SonolusSession(new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl), address);
            var item = new JObject
            {
                ["name"] = Guid.NewGuid().ToString("N"),
                ["engine"] = new JObject { ["name"] = SonolusLevelInstaller.SUPPORTED_ENGINE },
                ["data"] = new JObject { ["url"] = "/chart" },
                ["bgm"] = new JObject { ["url"] = "/music" }
            };
            var details = SonolusLevelDetails.From(new JObject { ["item"] = item });
            var screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                using var page = new SonolusLevelPage(screen, session, details.Level, (_, __) => UniTask.FromResult(details));
                page.OnShown();
                yield return null;

                var preview = page.Root.Find("Main/Left/Preview");
                Assert.That(screen.Preview.IsLoading || screen.Preview.IsPlaying, Is.False, "the full song is not downloaded to preview");
                Assert.That(preview.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("无试听"));
                preview.GetComponent<Button>().onClick.Invoke();
                Assert.That(screen.Preview.IsLoading, Is.False, "pressing it does not fetch the music either");
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // P2-11: a short page asks for the next one at once, so a server whose cursor never moves or whose pages
        // repeat must not be paged without end.
        [UnityTest]
        public IEnumerator PagingStopsWhenTheCursorDoesNotMoveOrAPageAddsNothingNew()
        {
            int stuckCalls = 0;
            yield return Browse((query, page, cursor, token) =>
            {
                stuckCalls++;
                var level = SonolusLevel.From(new JObject { ["name"] = "stuck-" + stuckCalls });
                return UniTask.FromResult(new SonolusPage<SonolusLevel>(new[] { level }, -1, "same"));
            });
            Assert.That(stuckCalls, Is.EqualTo(2), "the second page sent the cursor it got back, so paging stopped");

            int repeatCalls = 0;
            yield return Browse((query, page, cursor, token) =>
            {
                repeatCalls++;
                var level = SonolusLevel.From(new JObject { ["name"] = "again" });
                return UniTask.FromResult(new SonolusPage<SonolusLevel>(new[] { level, level }, SonolusLimits.PAGE_COUNT, null));
            });
            Assert.That(repeatCalls, Is.EqualTo(2), "a page with no new level ends paging");

            int emptyCalls = 0;
            yield return Browse((query, page, cursor, token) =>
            {
                emptyCalls++;
                SonolusLevel[] levels = page == 0 ? new[] { SonolusLevel.From(new JObject { ["name"] = "only" }) } : Array.Empty<SonolusLevel>();
                return UniTask.FromResult(new SonolusPage<SonolusLevel>(levels, 50, null));
            });
            Assert.That(emptyCalls, Is.EqualTo(2), "an empty page ends paging");

            static IEnumerator Browse(
                Func<IEnumerable<KeyValuePair<string, string>>, int, string, CancellationToken, UniTask<SonolusPage<SonolusLevel>>> list)
            {
                SonolusServerAddress address = SonolusServerAddress.Parse("example.com");
                var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
                var session = new SonolusSession(entry, address) { LevelsInfo = SonolusLevelsInfo.From(null) };
                ServerScreen screen = ServerScreen.Create();
                SonolusBrowsePage browse = null;
                try
                {
                    screen.SetPresented(true, false);
                    browse = new SonolusBrowsePage(screen, session, list);
                    browse.Search("test chart");
                    for (int i = 0; i < 10; i++)
                    {
                        yield return null;
                    }
                }
                finally
                {
                    browse?.Dispose();
                    UnityEngine.Object.Destroy(screen.gameObject);
                }
            }
        }

        // review-check: a list stops at SonolusLimits.LIST_ITEMS and says so; with paging stopped early it shows no
        // page count ("page 1 of 100000, all loaded" would contradict itself).
        [UnityTest]
        public IEnumerator AListStopsAtItsLimitAndSaysSo()
        {
            int calls = 0;
            SonolusLevel[] levels = Enumerable.Range(0, SonolusLimits.LIST_ITEMS + 1000)
                .Select(i => SonolusLevel.From(new JObject { ["name"] = "level-" + i })).ToArray();
            SonolusServerAddress address = SonolusServerAddress.Parse("example.com");
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
            var session = new SonolusSession(entry, address) { LevelsInfo = SonolusLevelsInfo.From(null) };
            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            try
            {
                screen.SetPresented(true, false);
                browse = new SonolusBrowsePage(screen, session, (query, page, cursor, token) =>
                {
                    calls++;
                    return UniTask.FromResult(new SonolusPage<SonolusLevel>(levels, SonolusLimits.PAGE_COUNT, null));
                });
                browse.Search("test chart");
                for (int i = 0; i < 5; i++) yield return null;

                TMP_Text info = browse.Root.GetComponentsInChildren<TMP_Text>(true).Single(text => text.name == "PageInfo");
                Assert.That(calls, Is.EqualTo(1));
                Assert.That(info.text, Does.StartWith(SonolusLimits.LIST_ITEMS + " 首"));
                Assert.That(info.text, Does.Contain("只列出前 " + SonolusLimits.LIST_ITEMS + " 首"));
                Assert.That(info.text, Does.Not.Contain("页"), "no page count once paging stopped before the server's last page");
            }
            finally
            {
                browse?.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // review-check: a home section shows at most HOME_CARDS_PER_SECTION cards. review-1 (2026-12-09) P1-1: entering a
        // server whose card the list keeps asks for /levels/info only, shows the kept card, and coming back asks nothing.
        [UnityTest]
        public IEnumerator HomeAsksOnlyForItsSectionsAndShowsTwentyCardsOfEach()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenSekai-Home-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(root);
            string info = System.IO.Path.Combine(root, "info.json");
            System.IO.File.WriteAllText(info, new JObject
            {
                ["sections"] = new JArray(new JObject
                {
                    ["title"] = "#NEWEST",
                    ["itemType"] = "level",
                    ["items"] = new JArray(Enumerable.Range(0, 30).Select(i => new JObject { ["name"] = "level-" + i, ["title"] = "Level " + i }))
                })
            }.ToString());
            var asked = new List<string>();
            Func<string, string> previous = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                asked.Add(new Uri(url).AbsolutePath);
                return new Uri(info).AbsoluteUri;
            };
            SonolusServerAddress address = SonolusServerAddress.Parse("charts.test");
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl)
            {
                // As adding the server kept it.
                Card = SonolusServerInfo.CardOf(JObject.Parse(@"{ ""title"": ""T"", ""description"": ""Kept text"", ""buttons"": [ { ""type"": ""level"" } ] }")),
                CardRequested = true
            };
            var session = new SonolusSession(entry, address);
            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            try
            {
                screen.SetPresented(true, false);
                browse = new SonolusBrowsePage(screen, session, (query, page, cursor, token) =>
                    UniTask.FromResult(new SonolusPage<SonolusLevel>(Array.Empty<SonolusLevel>(), 0, null)));
                browse.OnShown();
                for (int i = 0; i < 120 && !browse.IsHomeReady; i++) yield return null;
                yield return null;

                Assert.That(asked.Select(path => path.Substring(path.IndexOf("/sonolus/", StringComparison.Ordinal))),
                    Is.EqualTo(new[] { "/sonolus/levels/info" }), "the level home page and nothing else");
                Assert.That(browse.Notice.IsShown, Is.True);
                Assert.That(browse.Notice.Text, Is.EqualTo("Kept text"), "the kept card, without asking");

                // Back from a level page, twice: nothing is asked.
                browse.OnHidden();
                browse.OnShown();
                browse.OnHidden();
                browse.OnShown();
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(asked, Has.Count.EqualTo(1));

                Transform section = browse.Root.GetComponentsInChildren<Transform>(true).Single(child => child.name == "Section-#NEWEST");
                int cards = 0;
                foreach (Transform child in section)
                {
                    if (child.name == "Level") cards++;
                }

                Assert.That(cards, Is.EqualTo(SonolusBrowsePage.HOME_CARDS_PER_SECTION));
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
                browse?.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
                System.IO.Directory.Delete(root, true);
            }
        }

        // review-1 P1-1, P1-2, P1-4, P2-1: a server saved before cards were kept has its card read once, on its first
        // visit, never with the settings, and a settings tap meanwhile waits for that read; saving what is in use asks
        // nothing; a change asks for what is on screen only, once. The next visit uses the kept card.
        [UnityTest]
        public IEnumerator TheNoticeStripLeadsToAnnouncementsAndServerSettingsGoWithTheNextRequests()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenSekai-Notice-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(root);
            string info = System.IO.Path.Combine(root, "info.json");
            string levels = System.IO.Path.Combine(root, "levels.json");
            System.IO.File.WriteAllText(info, new JObject
            {
                ["title"] = "Test server",
                ["description"] = "First <b>line</b>\r\n\n  \nSecond line\nThird line",
                ["buttons"] = new JArray(new JObject { ["type"] = "level" }),
                ["configuration"] = new JObject
                {
                    ["options"] = new JArray(new JObject
                    {
                        ["query"] = "levelbg", ["name"] = "#BACKGROUND", ["description"] = "Pick a <b>background</b>.", ["type"] = "select", ["def"] = "v3",
                        ["values"] = new JArray(new JObject { ["name"] = "v3", ["title"] = "V3" }, new JObject { ["name"] = "black", ["title"] = "Black" })
                    })
                }
            }.ToString());
            System.IO.File.WriteAllText(levels, new JObject
            {
                ["sections"] = new JArray(new JObject
                {
                    ["title"] = "#NEWEST", ["itemType"] = "level",
                    ["items"] = new JArray(new JObject { ["name"] = "level-0", ["title"] = "Level 0" })
                })
            }.ToString());
            var asked = new List<Uri>();
            Func<string, string> previous = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                var uri = new Uri(url);
                asked.Add(uri);
                return new Uri(uri.AbsolutePath.EndsWith("/levels/info", StringComparison.Ordinal) ? levels : info).AbsoluteUri;
            };
            SonolusServerAddress address = SonolusServerAddress.Parse("charts.test");
            // Not in the server list: saving its settings and card writes nothing to disk. No card: saved by an older version.
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
            var session = new SonolusSession(entry, address);
            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            try
            {
                screen.SupportHints = null;
                screen.SetPresented(true, false);
                browse = new SonolusBrowsePage(screen, session, (query, page, cursor, token) =>
                    UniTask.FromResult(new SonolusPage<SonolusLevel>(Array.Empty<SonolusLevel>(), 0, null)));
                screen.Push(browse, false);

                // Two taps while the card is on its way ask for nothing more; the card opens when it comes.
                browse.OpenServerSettings();
                browse.OpenServerSettings();
                for (int i = 0; i < 120 && !(browse.IsHomeReady && browse.IsServerSettingsOpen); i++) yield return null;
                Assert.That(browse.IsServerSettingsOpen, Is.True);
                Assert.That(asked.Select(uri => uri.AbsolutePath.Substring(uri.AbsolutePath.IndexOf("/sonolus/", StringComparison.Ordinal))),
                    Is.EqualTo(new[] { "/sonolus/levels/info", "/sonolus/info" }), "the one read for an older save, and the levels");
                Assert.That(asked.Any(uri => uri.Query.Contains("levelbg")), Is.False, "the server's defaults are not sent");
                Assert.That(entry.CardRequested, Is.True);
                Assert.That(entry.Card, Is.Not.Null, "kept for the next visit");
                Assert.That(screen.GetComponentsInChildren<TextMeshProUGUI>(true).Any(text => text.name == "Note" && text.text == "Pick a <b>background</b>." && !text.richText),
                    Is.True, "each option's description shows under it, as written");
                Assert.That(browse.Notice.Text, Is.EqualTo("First <b>line</b>\nSecond line"),
                    "once read, the card fills the strip: blank lines dropped, two lines kept whole, text as written");
                Assert.That(browse.Notice.Root.GetSiblingIndex(), Is.Zero, "above the sections");
                browse.CloseServerSettings();

                // Saving the defaults that are in use asks nothing.
                int before = asked.Count;
                browse.SaveServerSettings(new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("type", SonolusSearch.CONFIGURATION_TYPE)
                }, false);
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(asked.Count, Is.EqualTo(before));

                var black = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("type", SonolusSearch.CONFIGURATION_TYPE),
                    new KeyValuePair<string, string>("levelbg", "black")
                };
                browse.SaveServerSettings(black, true);
                for (int i = 0; i < 120 && !browse.IsHomeReady; i++) yield return null;
                Uri again = asked.Skip(before).Single();
                Assert.That(again.AbsolutePath, Does.EndWith("/levels/info"), "the home page on screen is read again, and only it");
                Assert.That(again.Query, Does.Contain("levelbg=black"));
                Assert.That(session.Client.Configuration.Select(field => field.Key), Is.EqualTo(new[] { "levelbg" }));

                // The same settings saved again ask nothing.
                before = asked.Count;
                browse.SaveServerSettings(black, true);
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(asked.Count, Is.EqualTo(before));

                // The card is kept: opening the settings again asks nothing.
                browse.OpenServerSettings();
                Assert.That(browse.IsServerSettingsOpen, Is.True);
                browse.CloseServerSettings();

                // The strip opens the announcements with the card already read; no posts, so nothing more is asked.
                browse.Notice.Root.GetComponent<Button>().onClick.Invoke();
                Assert.That(screen.Top, Is.InstanceOf<SonolusAnnouncementsPage>());
                for (int i = 0; i < 30 && !((SonolusAnnouncementsPage)screen.Top).IsLoaded; i++) yield return null;
                Assert.That(((SonolusAnnouncementsPage)screen.Top).IsLoaded, Is.True);
                screen.Back();
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(asked.Count, Is.EqualTo(before), "nor coming back from them");

                // The next visit has the card from the list.
                Assert.That(new SonolusSession(entry, address).Info.Description, Does.StartWith("First"));
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
                UnityEngine.Object.Destroy(screen.gameObject);
                System.IO.Directory.Delete(root, true);
            }
        }

        // review-1 P1-1, P2-6: a card that cannot be read on its one read is not asked for again by itself, on this visit
        // or the next; only a tap asks again. A tap left waiting when the page is covered opens nothing over the page in front.
        [UnityTest]
        public IEnumerator AnUnreadableServerCardIsOnlyAskedAgainOnATap()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenSekai-NoCard-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(root);
            string levels = System.IO.Path.Combine(root, "levels.json");
            string notSonolus = System.IO.Path.Combine(root, "not-sonolus.json");
            string valid = System.IO.Path.Combine(root, "valid.json");
            System.IO.File.WriteAllText(levels, @"{ ""sections"": [ { ""title"": ""#NEWEST"", ""itemType"": ""level"", ""items"": [ { ""name"": ""a"" } ] } ] }");
            System.IO.File.WriteAllText(notSonolus, "{}");
            System.IO.File.WriteAllText(valid, @"{ ""title"": ""S"", ""buttons"": [ { ""type"": ""level"" } ], ""configuration"": { ""options"": [
                { ""query"": ""levelbg"", ""name"": ""B"", ""type"": ""toggle"", ""def"": false } ] } }");
            string card = notSonolus;
            var asked = new List<string>();
            Func<string, string> previous = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                string path = new Uri(url).AbsolutePath;
                asked.Add(path.Substring(path.IndexOf("/sonolus/", StringComparison.Ordinal)));
                return new Uri(path.EndsWith("/levels/info", StringComparison.Ordinal) ? levels : card).AbsoluteUri;
            };
            SonolusServerAddress address = SonolusServerAddress.Parse("charts.test");
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
            var session = new SonolusSession(entry, address);
            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            SonolusBrowsePage next = null;
            try
            {
                screen.SupportHints = null;
                screen.SetPresented(true, false);
                browse = new SonolusBrowsePage(screen, session, (query, page, cursor, token) =>
                    UniTask.FromResult(new SonolusPage<SonolusLevel>(Array.Empty<SonolusLevel>(), 0, null)));
                screen.Push(browse, false);
                for (int i = 0; i < 120 && !(browse.IsHomeReady && !browse.IsWaitingForServerInfo); i++) yield return null;
                Assert.That(browse.IsServerSettingsOpen, Is.False);
                Assert.That(asked, Is.EqualTo(new[] { "/sonolus/levels/info", "/sonolus/info" }), "the one read for an older save");
                Assert.That(browse.Notice.Text, Is.EqualTo(SonolusNoticeBar.UNREAD));

                // The next visit does not try again by itself.
                next = new SonolusBrowsePage(screen, new SonolusSession(entry, address), (query, page, cursor, token) =>
                    UniTask.FromResult(new SonolusPage<SonolusLevel>(Array.Empty<SonolusLevel>(), 0, null)));
                next.OnShown();
                for (int i = 0; i < 120 && !next.IsHomeReady; i++) yield return null;
                Assert.That(asked, Is.EqualTo(new[] { "/sonolus/levels/info", "/sonolus/info", "/sonolus/levels/info" }));
                next.Dispose();
                next = null;
                asked.RemoveAt(2);

                browse.OnHidden();
                browse.OnShown();
                browse.OnHidden();
                browse.OnShown();
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(asked, Has.Count.EqualTo(2), "coming back does not ask for the card again");

                // A tap asks again; covering the page before the answer opens nothing over what covers it.
                card = valid;
                browse.OpenServerSettings();
                browse.OnHidden();
                for (int i = 0; i < 120 && session.Info == null; i++) yield return null;
                Assert.That(session.Info, Is.Not.Null, "the read still finishes into the session");
                Assert.That(entry.Card, Is.Not.Null, "and into the list");
                Assert.That(browse.IsServerSettingsOpen, Is.False);
                Assert.That(asked, Has.Count.EqualTo(3));
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
                next?.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
                System.IO.Directory.Delete(root, true);
            }
        }

        // review-1 P1-4, P1-5: the settings card keeps only the fields moved off their defaults, and builds within one
        // budget however many choices the server declares; it is built when first opened, not when the card arrives.
        [UnityTest]
        public IEnumerator TheSettingsCardKeepsOnlyChangedFieldsAndBuildsWithinItsBudget()
        {
            var options = new JArray(Enumerable.Range(0, SonolusLimits.SEARCH_OPTIONS).Select(i => (JToken)new JObject
            {
                ["query"] = "multi" + i, ["name"] = "M" + i, ["type"] = "multi", ["description"] = string.Join("\n", Enumerable.Range(0, 40).Select(n => "line " + n)),
                ["def"] = new JArray(Enumerable.Range(0, SonolusLimits.OPTION_VALUES).Select(n => (JToken)false)),
                ["values"] = new JArray(Enumerable.Range(0, SonolusLimits.OPTION_VALUES).Select(n => (JToken)new JObject { ["name"] = "v" + n, ["title"] = "V" + n }))
            }));
            SonolusSearch configuration = SonolusServerInfo.From(new JObject
            {
                ["buttons"] = new JArray(),
                ["configuration"] = new JObject { ["options"] = options }
            }).Configuration;
            SonolusServerAddress address = SonolusServerAddress.Parse("charts.test");
            ServerScreen screen = ServerScreen.Create();
            var panel = new SonolusSearchPanel(screen, address, (query, changed) => { }, settings: true);
            try
            {
                screen.SetPresented(true, false);
                panel.SetSearch(configuration, new JObject
                {
                    ["type"] = SonolusSearch.CONFIGURATION_TYPE,
                    ["values"] = new JObject { ["multi3"] = "v1,v2" }
                });
                Assert.That(panel.ChipCount, Is.EqualTo(SonolusSearchPanel.MAX_CHIPS));
                Transform form = screen.ModalLayer.Cast<Transform>().Last(child => child.name == "ServerSettings");
                TextMeshProUGUI[] notes = form.GetComponentsInChildren<TextMeshProUGUI>(true).Where(text => text.name == "Note").ToArray();
                Assert.That(notes.Any(text => text.text == SonolusSearchPanel.TOO_MANY_CHOICES), Is.True);
                Assert.That(notes.Select(text => text.text.Split('\n').Length), Has.All.LessThanOrEqualTo(SonolusSearchPanel.MAX_NOTE_LINES));

                List<KeyValuePair<string, string>> query = panel.BuildQuery(out bool changed);
                Assert.That(changed, Is.True);
                Assert.That(query, Is.EqualTo(new[]
                {
                    new KeyValuePair<string, string>("type", SonolusSearch.CONFIGURATION_TYPE),
                    new KeyValuePair<string, string>("multi3", "v1,v2")
                }), "only the field moved off its default");
            }
            finally
            {
                panel.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator ASearchUnderWayGoesOnBehindTheHomePage([Values("levels", "empty", "failed")] string answer, [Values(false, true)] bool back)
        {
            var requests = new List<(CancellationToken token, UniTaskCompletionSource<SonolusPage<SonolusLevel>> source)>();
            SonolusServerAddress address = SonolusServerAddress.Parse("example.com");
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
            var session = new SonolusSession(entry, address) { LevelsInfo = SonolusLevelsInfo.From(null) };
            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            try
            {
                screen.SetPresented(true, false);
                browse = new SonolusBrowsePage(screen, session, (query, page, cursor, token) =>
                {
                    requests.Add((token, new UniTaskCompletionSource<SonolusPage<SonolusLevel>>()));
                    return requests[requests.Count - 1].source.Task;
                });
                Button home = browse.Root.Find("Modes/Mode-首页").GetComponent<Button>();
                Button results = browse.Root.Find("Modes/Mode-搜索结果").GetComponent<Button>();
                var status = browse.Root.Find("Body/Status/Text").GetComponent<TMP_Text>();

                browse.Search("test chart");
                Assert.That(requests, Has.Count.EqualTo(1));
                for (int i = 0; i < 3; i++)
                {
                    home.onClick.Invoke();
                    Assert.That(status.isActiveAndEnabled, Is.False);
                    if (i < 2 || back) results.onClick.Invoke();
                }

                Assert.That(status.isActiveAndEnabled, Is.EqualTo(back));
                if (back) Assert.That(status.text, Is.EqualTo("正在加载谱面…"));
                Assert.That(requests, Has.Count.EqualTo(1));
                Assert.That(requests[0].token.IsCancellationRequested, Is.False);

                if (answer == "failed")
                {
                    requests[0].source.TrySetException(new SonolusException("服务器暂时不可用（503）。"));
                }
                else
                {
                    requests[0].source.TrySetResult(new SonolusPage<SonolusLevel>(answer == "empty" ? Array.Empty<SonolusLevel>()
                        : new[] { SonolusLevel.From(new JObject { ["name"] = "found", ["title"] = "found" }) }, 1, null));
                }

                yield return null;
                if (!back)
                {
                    Assert.That(status.isActiveAndEnabled, Is.False, "the home page says nothing of it");
                    Assert.That(Shows(browse, "found"), Is.False);
                    results.onClick.Invoke();
                    yield return null;
                }

                string shown = answer == "levels" ? "found" : answer == "empty" ? "没有找到符合条件的谱面" : "服务器暂时不可用（503）。";
                Assert.That(Shows(browse, shown), Is.True);
                Assert.That(status.isActiveAndEnabled, Is.EqualTo(answer != "levels"));
                home.onClick.Invoke();
                results.onClick.Invoke();
                Assert.That(requests, Has.Count.EqualTo(1), "kept as it ended");
            }
            finally
            {
                browse?.Dispose();
                foreach ((_, UniTaskCompletionSource<SonolusPage<SonolusLevel>> source) in requests) source.TrySetCanceled();
                UnityEngine.Object.Destroy(screen.gameObject);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator HomeOnlyRequestsCoversVisibleInViewport()
        {
            string tempDirectory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenSekai-HomeCovers-" + Guid.NewGuid().ToString("N"));
            var requested = new List<string>();
            var pending = new List<UniTaskCompletionSource<byte[]>>();
            SonolusServerAddress address = SonolusServerAddress.Parse("charts.test");
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
            var levels = new JArray(Enumerable.Range(0, 20).Select(i => new JObject
            {
                ["name"] = "level-" + i,
                ["title"] = "Level " + i,
                ["cover"] = new JObject { ["url"] = "/covers/home-" + i + ".png" }
            }));
            var session = new SonolusSession(entry, address)
            {
                LevelsInfo = SonolusLevelsInfo.From(new JObject
                {
                    ["sections"] = new JArray(new JObject
                    {
                        ["title"] = "#NEWEST",
                        ["itemType"] = "level",
                        ["items"] = levels
                    })
                })
            };

            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            try
            {
                screen.SetPresented(true, false);
                screen.Covers?.Dispose();
                screen.Covers = new RemoteCovers(tempDirectory, (_, cover, token) =>
                {
                    requested.Add(cover.Url);
                    var source = new UniTaskCompletionSource<byte[]>();
                    pending.Add(source);
                    return source.Task.AttachExternalCancellation(token);
                });

                browse = new SonolusBrowsePage(screen, session);
                browse.OnShown();
                yield return null;
                yield return null;

                Assert.That(requested, Is.Not.Empty, "visible home cards start requesting covers");
                Assert.That(requested, Does.Contain("/covers/home-0.png"));
                Assert.That(requested, Does.Not.Contain("/covers/home-18.png"), "off-screen home cards do not request covers");
                Assert.That(requested, Does.Not.Contain("/covers/home-19.png"), "off-screen home cards do not request covers");
            }
            finally
            {
                browse?.Dispose();
                foreach (UniTaskCompletionSource<byte[]> source in pending)
                {
                    source.TrySetCanceled();
                }

                UnityEngine.Object.Destroy(screen.gameObject);
                if (System.IO.Directory.Exists(tempDirectory))
                {
                    System.IO.Directory.Delete(tempDirectory, true);
                }
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator FastScrollSuppressesCoverRequestsUntilScrollingStops()
        {
            string tempDirectory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenSekai-GridCovers-" + Guid.NewGuid().ToString("N"));
            var requested = new List<string>();
            var tokens = new List<CancellationToken>();
            var pending = new List<UniTaskCompletionSource<byte[]>>();
            SonolusServerAddress address = SonolusServerAddress.Parse("charts.test");
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
            var allLevels = Enumerable.Range(0, 40).Select(i => SonolusLevel.From(new JObject
            {
                ["name"] = "grid-" + i,
                ["title"] = "Grid " + i,
                ["cover"] = new JObject { ["url"] = "/covers/grid-" + i + ".png" }
            })).ToList();
            var page = new SonolusPage<SonolusLevel>(allLevels, 1, null);
            var session = new SonolusSession(entry, address) { LevelsInfo = SonolusLevelsInfo.From(null) };

            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            try
            {
                screen.SetPresented(true, false);
                screen.Covers?.Dispose();
                screen.Covers = new RemoteCovers(tempDirectory, (_, cover, token) =>
                {
                    requested.Add(cover.Url);
                    tokens.Add(token);
                    var source = new UniTaskCompletionSource<byte[]>();
                    pending.Add(source);
                    return source.Task.AttachExternalCancellation(token);
                });

                browse = new SonolusBrowsePage(screen, session, (_, _, _, _) => UniTask.FromResult(page));
                browse.OnShown();
                browse.ShowAllLevels();
                yield return null;
                yield return null;

                Assert.That(requested, Is.Not.Empty, "initial visible grid cards request covers");
                Assert.That(requested.Count, Is.LessThan(12), "off-screen buffer and distant cards do not request covers");
                Assert.That(requested, Does.Not.Contain("/covers/grid-38.png"));

                ScrollRect scroll = browse.Root.Find("Body/Grid/Levels").GetComponent<ScrollRect>();
                int initialCount = requested.Count;
                List<CancellationToken> initialTokens = new List<CancellationToken>(tokens);

                // Simulate a fast fling down the list.
                scroll.velocity = new Vector2(0f, SonolusBrowsePage.FAST_SCROLL_SPEED * 2f);
                scroll.content.anchoredPosition = new Vector2(0f, 1800f);
                scroll.onValueChanged.Invoke(scroll.normalizedPosition);
                yield return null;

                Assert.That(requested.Count, Is.EqualTo(initialCount), "fast scroll does not start new cover requests");
                Assert.That(initialTokens.Any(t => t.IsCancellationRequested), Is.False,
                    "covers already sent keep downloading through a fast scroll, so coming back needs no new request");

                // Let the sent downloads finish so the visible cards get their turn.
                foreach (UniTaskCompletionSource<byte[]> source in pending.ToList())
                {
                    source.TrySetResult(Array.Empty<byte>());
                }

                // Stop scrolling and wait for the settle delay.
                scroll.velocity = Vector2.zero;
                float deadline = Time.unscaledTime + SonolusBrowsePage.SCROLL_SETTLE_SECONDS + 0.25f;
                while (Time.unscaledTime < deadline && requested.Count == initialCount)
                {
                    yield return null;
                }

                Assert.That(requested.Count, Is.GreaterThan(initialCount), "visible covers start loading once scrolling stops");
                Assert.That(requested.Skip(initialCount), Does.Not.Contain("/covers/grid-0.png"), "off-screen top cards are not requested");
            }
            finally
            {
                browse?.Dispose();
                foreach (UniTaskCompletionSource<byte[]> source in pending)
                {
                    source.TrySetCanceled();
                }

                UnityEngine.Object.Destroy(screen.gameObject);
                if (System.IO.Directory.Exists(tempDirectory))
                {
                    System.IO.Directory.Delete(tempDirectory, true);
                }
            }

            yield return null;
        }

        // Pulling the level list down searches again, like the refresh button; a short pull does nothing.
        [UnityTest]
        public IEnumerator PullingTheLevelsDownSearchesAgain()
        {
            var calls = new List<UniTaskCompletionSource<SonolusPage<SonolusLevel>>>();
            SonolusServerAddress address = SonolusServerAddress.Parse("example.com");
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
            float now = 0f;
            var session = new SonolusSession(entry, address) { LevelsInfo = SonolusLevelsInfo.From(null), Clock = () => now };
            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            try
            {
                screen.SetPresented(true, false);
                browse = new SonolusBrowsePage(screen, session, (query, page, cursor, token) =>
                {
                    var source = new UniTaskCompletionSource<SonolusPage<SonolusLevel>>();
                    calls.Add(source);
                    return source.Task;
                });
                browse.Search("test chart");
                Assert.That(calls, Has.Count.EqualTo(1));
                calls[0].TrySetResult(new SonolusPage<SonolusLevel>(Array.Empty<SonolusLevel>(), 0, null));
                yield return null;

                PullToRefresh pull = browse.Root.Find("Body/Grid/Levels").GetComponent<PullToRefresh>();
                SonolusAnnouncementsTests.Pull(pull, PullToRefresh.THRESHOLD * 0.5f);
                Assert.That(calls, Has.Count.EqualTo(1), "a short pull");
                SonolusAnnouncementsTests.Pull(pull, PullToRefresh.THRESHOLD + 10f);
                Assert.That(calls, Has.Count.EqualTo(1), "too soon after the search");
                now = SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(pull, PullToRefresh.THRESHOLD + 10f);
                SonolusAnnouncementsTests.Pull(pull, PullToRefresh.THRESHOLD + 10f);
                Assert.That(calls, Has.Count.EqualTo(2), "the first page again, and not again while it loads");
                calls[1].TrySetResult(new SonolusPage<SonolusLevel>(Array.Empty<SonolusLevel>(), 0, null));
                yield return null;
            }
            finally
            {
                browse?.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // Pulling a level page's tab down refreshes what that tab shows: the details, the comments from their first page,
        // the leaderboard from its first page. A pull while that tab still loads asks nothing.
        [UnityTest]
        public IEnumerator PullingATabDownRefreshesWhatItShows()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenSekai-Pull-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(root);
            var asked = new List<string>();
            Func<string, string> previous = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                string path = new Uri(url).AbsolutePath;
                if (!path.Contains("/leaderboards/") && !path.Contains("/community/"))
                {
                    return null;
                }

                asked.Add(path);
                JObject body = path.EndsWith("/list", StringComparison.Ordinal)
                    ? new JObject { ["pageCount"] = 1, ["items"] = new JArray() }
                    : new JObject { ["topRecords"] = new JArray() };
                string file = System.IO.Path.Combine(root, asked.Count + ".json");
                System.IO.File.WriteAllText(file, body.ToString());
                return new Uri(file).AbsoluteUri;
            };
            var address = SonolusServerAddress.Parse("pull.test");
            float now = 0f;
            var session = new SonolusSession(new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl), address) { Clock = () => now };
            var details = SonolusLevelDetails.From(new JObject
            {
                ["item"] = new JObject { ["name"] = "pull-" + Guid.NewGuid().ToString("N") },
                ["hasCommunity"] = true,
                ["leaderboards"] = new JArray { new JObject { ["name"] = "a", ["title"] = "A" } }
            });
            int detailCalls = 0;
            UniTaskCompletionSource<SonolusLevelDetails> refreshing = null;
            var screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                using var page = new SonolusLevelPage(screen, session, details.Level, (_, __) =>
                {
                    if (++detailCalls == 1) return UniTask.FromResult(details);
                    refreshing = new UniTaskCompletionSource<SonolusLevelDetails>();
                    return refreshing.Task;
                });
                page.OnShown();
                for (int i = 0; i < 30 && !page.HasDetails; i++) yield return null;
                Assert.That(page.HasDetails, Is.True);
                PullToRefresh[] pulls = page.Root.GetComponentsInChildren<PullToRefresh>(true);
                PullToRefresh On(string parent) => pulls.Single(pull => pull.transform.parent.name == parent);

                SonolusAnnouncementsTests.Pull(On("简介"), PullToRefresh.THRESHOLD * 0.5f);
                Assert.That(detailCalls, Is.EqualTo(1), "a short pull");
                SonolusAnnouncementsTests.Pull(On("简介"), PullToRefresh.THRESHOLD + 10f);
                Assert.That(detailCalls, Is.EqualTo(1), "too soon after the page read them");
                now = SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(On("简介"), PullToRefresh.THRESHOLD + 10f);
                SonolusAnnouncementsTests.Pull(On("简介"), PullToRefresh.THRESHOLD + 10f);
                Assert.That(detailCalls, Is.EqualTo(2), "the details again, and not again while they load");
                refreshing.TrySetResult(details);
                for (int i = 0; i < 10; i++) yield return null;

                page.ShowTab(1);
                yield return WaitForAnswers(asked, 1);
                SonolusAnnouncementsTests.Pull(On("社区"), PullToRefresh.THRESHOLD + 10f);
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(asked, Has.Count.EqualTo(1), "too soon after the tab read them");
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(On("社区"), PullToRefresh.THRESHOLD + 10f);
                SonolusAnnouncementsTests.Pull(On("社区"), PullToRefresh.THRESHOLD + 10f);
                yield return WaitForAnswers(asked, 2);
                Assert.That(asked.Count(path => path.Contains("/community/")), Is.EqualTo(2), "the comments again, once");

                page.ShowTab(2);
                yield return WaitForAnswers(asked, 4);
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(On("Records"), PullToRefresh.THRESHOLD + 10f);
                SonolusAnnouncementsTests.Pull(On("Records"), PullToRefresh.THRESHOLD + 10f);
                yield return WaitForAnswers(asked, 6);
                Assert.That(asked.Count(path => path.Contains("/leaderboards/")), Is.EqualTo(4), "page 0 and the top records, twice");
                Assert.That(detailCalls, Is.EqualTo(2));
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
                UnityEngine.Object.Destroy(screen.gameObject);
                System.IO.Directory.Delete(root, true);
            }
        }

        [UnityTest]
        public IEnumerator SwitchingBackToALeaderboardShowsWhatItShowedWithoutAsking()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenSekai-Boards-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(root);
            var asked = new List<string>();
            Func<string, string> previous = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                string path = new Uri(url).AbsolutePath;
                if (!path.Contains("/leaderboards/"))
                {
                    return null;
                }

                asked.Add(path);
                // Empty records, and empty top records: the empty answer is remembered too.
                JObject body = path.EndsWith("/records/list", StringComparison.Ordinal)
                    ? new JObject { ["pageCount"] = 1, ["items"] = new JArray() }
                    : new JObject { ["topRecords"] = new JArray() };
                string file = System.IO.Path.Combine(root, asked.Count + ".json");
                System.IO.File.WriteAllText(file, body.ToString());
                return new Uri(file).AbsoluteUri;
            };
            var address = SonolusServerAddress.Parse("boards.test");
            var session = new SonolusSession(new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl), address);
            var details = SonolusLevelDetails.From(new JObject
            {
                ["item"] = new JObject { ["name"] = "boards-" + Guid.NewGuid().ToString("N") },
                ["leaderboards"] = new JArray
                {
                    new JObject { ["name"] = "a", ["title"] = "A" },
                    new JObject { ["name"] = "b", ["title"] = "B" }
                }
            });
            var screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                using var page = new SonolusLevelPage(screen, session, details.Level, (_, __) => UniTask.FromResult(details));
                page.OnShown();
                page.ShowTab(2);
                yield return WaitForAnswers(asked, 2);
                page.SelectBoard(1);
                yield return WaitForAnswers(asked, 4);
                Assert.That(asked.Count(path => path.Contains("/leaderboards/a")), Is.EqualTo(2), "page 0, then the top records");

                page.SelectBoard(0);
                for (int i = 0; i < 10; i++) yield return null;
                Assert.That(asked, Has.Count.EqualTo(4), "leaderboard a is not asked for again");
                Assert.That(page.Root.GetComponentsInChildren<TMP_Text>(true).Any(text => text.text == "还没有人上榜" && text.gameObject.activeInHierarchy),
                    Is.True, "and shows what it showed");
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
                UnityEngine.Object.Destroy(screen.gameObject);
                System.IO.Directory.Delete(root, true);
            }
        }

        [UnityTest]
        public IEnumerator APreviewStoppedWhileDownloadingStillLandsInTheCache()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenSekai-PreviewHide-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(root);
            string clip = System.IO.Path.Combine(root, "clip.wav");
            System.IO.File.WriteAllBytes(clip, Wav(8000, 800));
            var asked = new List<string>();
            Func<string, string> previous = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                asked.Add(url);
                return new Uri(clip).AbsoluteUri;
            };
            var address = SonolusServerAddress.Parse("preview.test");
            SonolusSrl preview = SonolusSrl.From(new JObject { ["url"] = "/preview/" + Guid.NewGuid().ToString("N") });
            var screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                var cache = new SonolusPreviewCache(System.IO.Path.Combine(root, "cache"));
                screen.Preview.Cache = cache;
                screen.Preview.Play(address, preview, 0f, 0f);
                Assert.That(screen.Preview.IsLoading, Is.True);
                // What hiding the level page does.
                screen.Preview.Stop();
                Assert.That(screen.Preview.IsLoading, Is.False);

                for (int i = 0; i < 120 && cache.Find(address, preview) == null; i++) yield return null;
                Assert.That(cache.Find(address, preview), Is.Not.Null, "the download went on into the cache");
                Assert.That(screen.Preview.IsPlaying, Is.False, "but nothing started playing");

                screen.Preview.Play(address, preview, 0f, 0f);
                for (int i = 0; i < 60 && !screen.Preview.IsPlaying; i++) yield return null;
                Assert.That(asked, Has.Count.EqualTo(1), "playing it again reads the cache");
                screen.Preview.Stop(false);
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
                UnityEngine.Object.Destroy(screen.gameObject);
                System.IO.Directory.Delete(root, true);
            }
        }

        // review-check: a clip past the size limit is never cached, so without remembering it every visit to the page
        // would download 4 MiB again. It is refused once per session, and the reason is kept for the page to show.
        [UnityTest]
        public IEnumerator APreviewTooLargeToKeepIsNotDownloadedAgain()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenSekai-PreviewLarge-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(root);
            string clip = System.IO.Path.Combine(root, "clip.wav");
            System.IO.File.WriteAllBytes(clip, new byte[SonolusPreviewPlayer.MAX_BYTES + 1]);
            var asked = new List<string>();
            Func<string, string> previous = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                asked.Add(url);
                return new Uri(clip).AbsoluteUri;
            };
            var address = SonolusServerAddress.Parse("preview.test");
            SonolusSrl preview = SonolusSrl.From(new JObject { ["url"] = "/preview/" + Guid.NewGuid().ToString("N") });
            var screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                screen.Preview.Cache = new SonolusPreviewCache(System.IO.Path.Combine(root, "cache"));
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    screen.Preview.Play(address, preview, 0f, 0f);
                    for (int i = 0; i < 240 && screen.Preview.IsLoading; i++) yield return null;
                    Assert.That(screen.Preview.IsLoading || screen.Preview.IsPlaying, Is.False);
                    Assert.That(screen.Preview.LastFailure, Does.Contain("试听文件超过"));
                }

                Assert.That(asked, Has.Count.EqualTo(1), "the second play does not download it again");
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
                UnityEngine.Object.Destroy(screen.gameObject);
                System.IO.Directory.Delete(root, true);
            }
        }

        // Review 2026-12-10 L11, L14: a refresh that fails leaves the home page as it was, and a home page that failed is
        // asked for again only by 重试 or a refresh, not by coming back to it; pulling a list down refreshes that list even
        // when the home page was never read.
        [UnityTest]
        public IEnumerator AHomePageThatFailsKeepsWhatItShowedAndIsNotAskedAgainByComingBack()
        {
            using var server = new FakeServer();
            server.Answer = path => new JObject
            {
                ["sections"] = new JArray(new JObject
                {
                    ["title"] = "Newest",
                    ["itemType"] = "level",
                    ["items"] = new JArray(new JObject { ["name"] = "one", ["title"] = "Level one" })
                })
            };
            float now = 0f;
            SonolusSession session = server.Visit(() => now);
            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            SonolusBrowsePage unread = null;
            int listCalls = 0;
            UniTask<SonolusPage<SonolusLevel>> List(IEnumerable<KeyValuePair<string, string>> query, int page, string cursor, CancellationToken token)
            {
                listCalls++;
                return UniTask.FromResult(new SonolusPage<SonolusLevel>(new[] { SonolusLevel.From(new JObject { ["name"] = "listed" }) }, 1, null));
            }

            try
            {
                screen.SetPresented(true, false);
                browse = new SonolusBrowsePage(screen, session, List);
                browse.OnShown();
                yield return server.Settle(1);
                Assert.That(browse.IsHomeReady, Is.True);
                Assert.That(Shows(browse, "Level one"), Is.True);

                server.Failing = true;
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                PullToRefresh home = browse.Root.GetComponentsInChildren<PullToRefresh>(true).Single(pull => pull.transform.parent.name == "Home");
                SonolusAnnouncementsTests.Pull(home, PullToRefresh.THRESHOLD + 10f);
                yield return null;
                Assert.That(Shows(browse, "Level one"), Is.True, "kept while the new page is on its way");
                yield return server.Settle(2);
                Assert.That(Shows(browse, "Level one"), Is.True, "kept when it fails");
                Assert.That(ToastStartsWith(screen, "没能刷新："), Is.True);
                Assert.That(browse.Root.Find("Body/Status").gameObject.activeSelf, Is.False);
                browse.OnHidden();
                browse.OnShown();
                yield return server.Settle(2);

                // A first read that fails: coming back, or tapping 首页, shows the failure and asks nothing.
                unread = new SonolusBrowsePage(screen, server.Visit(() => now), List);
                unread.OnShown();
                yield return server.Settle(3);
                GameObject retry = unread.Root.Find("Body/Status/Retry").gameObject;
                Assert.That(retry.activeInHierarchy, Is.True);
                unread.OnHidden();
                unread.OnShown();
                unread.Root.Find("Modes/Mode-首页").GetComponent<Button>().onClick.Invoke();
                unread.ShowAllLevels();
                yield return null;
                Assert.That(listCalls, Is.EqualTo(1));
                unread.ShowAllLevels();
                Assert.That(listCalls, Is.EqualTo(1), "全部谱面 is already shown");
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(unread.Root.Find("Body/Grid/Levels").GetComponent<PullToRefresh>(), PullToRefresh.THRESHOLD + 10f);
                yield return server.Settle(3);
                Assert.That(listCalls, Is.EqualTo(2), "the list on screen, not the home page behind it");
                unread.Root.Find("Modes/Mode-首页").GetComponent<Button>().onClick.Invoke();
                yield return server.Settle(3);
                Assert.That(retry.activeInHierarchy, Is.True);
                unread.ShowAllLevels();
                Assert.That(retry.activeInHierarchy, Is.False, "the home page's failure does not cover the list");
                unread.Root.Find("Modes/Mode-首页").GetComponent<Button>().onClick.Invoke();
                server.Failing = false;
                retry.GetComponent<Button>().onClick.Invoke();
                yield return server.Settle(4);
                Assert.That(Shows(unread, "Level one"), Is.True);
            }
            finally
            {
                browse?.Dispose();
                unread?.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // Review 2026-12-10 L11, L15: a pull while a later page loads neither stops that page nor asks for anything; a
        // refresh keeps the list until the new first page is there, and when it fails.
        [UnityTest]
        public IEnumerator RefreshingTheLevelsKeepsThemUntilTheNewPageComes()
        {
            var calls = new List<(int page, CancellationToken token, UniTaskCompletionSource<SonolusPage<SonolusLevel>> source)>();
            SonolusServerAddress address = SonolusServerAddress.Parse("example.com");
            float now = 0f;
            var session = new SonolusSession(new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl), address)
            {
                LevelsInfo = SonolusLevelsInfo.From(null),
                Clock = () => now
            };
            SonolusPage<SonolusLevel> Page(string name, int pageCount) =>
                new SonolusPage<SonolusLevel>(new[] { SonolusLevel.From(new JObject { ["name"] = name, ["title"] = name }) }, pageCount, null);
            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            try
            {
                screen.SetPresented(true, false);
                browse = new SonolusBrowsePage(screen, session, (query, page, cursor, token) =>
                {
                    var source = new UniTaskCompletionSource<SonolusPage<SonolusLevel>>();
                    calls.Add((page, token, source));
                    return source.Task;
                });
                browse.Search("test chart");
                calls[0].source.TrySetResult(Page("first", 2));
                yield return null;
                Assert.That(calls, Has.Count.EqualTo(2));
                Assert.That(calls[1].page, Is.EqualTo(1));

                PullToRefresh pull = browse.Root.Find("Body/Grid/Levels").GetComponent<PullToRefresh>();
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(pull, PullToRefresh.THRESHOLD + 10f);
                Assert.That(calls, Has.Count.EqualTo(2), "the next page is on its way");
                Assert.That(calls[1].token.IsCancellationRequested, Is.False);
                calls[1].source.TrySetResult(Page("second", 2));
                yield return null;
                Assert.That(Shows(browse, "second"), Is.True);

                SonolusAnnouncementsTests.Pull(pull, PullToRefresh.THRESHOLD + 10f);
                Assert.That(calls, Has.Count.EqualTo(3));
                Assert.That(calls[2].page, Is.Zero);
                yield return null;
                Assert.That(Shows(browse, "first") && Shows(browse, "second"), Is.True, "kept while the new page is on its way");
                calls[2].source.TrySetException(new SonolusException("服务器暂时不可用（503）。"));
                yield return null;
                Assert.That(Shows(browse, "first") && Shows(browse, "second"), Is.True, "kept when it fails");
                Assert.That(ToastStartsWith(screen, "没能刷新：服务器暂时不可用（503）。"), Is.True);
                for (int i = 0; i < 5; i++) yield return null;
                Assert.That(calls, Has.Count.EqualTo(3), "nothing is asked again by itself");

                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(pull, PullToRefresh.THRESHOLD + 10f);
                calls[3].source.TrySetResult(Page("new", 1));
                yield return null;
                Assert.That(Shows(browse, "new"), Is.True);
                Assert.That(Shows(browse, "first") || Shows(browse, "second"), Is.False, "replaced, not added to");

                // A refresh goes on behind the home page, and the list is still there on return meanwhile. One that fails
                // there says nothing.
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(pull, PullToRefresh.THRESHOLD + 10f);
                Assert.That(calls, Has.Count.EqualTo(5));
                browse.Root.Find("Modes/Mode-首页").GetComponent<Button>().onClick.Invoke();
                browse.Root.Find("Modes/Mode-搜索结果").GetComponent<Button>().onClick.Invoke();
                yield return null;
                Assert.That(Shows(browse, "new"), Is.True);
                Assert.That(calls, Has.Count.EqualTo(5));
                Assert.That(calls[4].token.IsCancellationRequested, Is.False);
                browse.Root.Find("Modes/Mode-首页").GetComponent<Button>().onClick.Invoke();
                screen.ShowToast("另一条提示");
                calls[4].source.TrySetException(new SonolusException("服务器暂时不可用（503）。"));
                yield return null;
                Assert.That(ToastStartsWith(screen, "没能刷新："), Is.False);
                browse.Root.Find("Modes/Mode-搜索结果").GetComponent<Button>().onClick.Invoke();
                Assert.That(Shows(browse, "new"), Is.True);
                Assert.That(calls, Has.Count.EqualTo(5));

                // A later page that failed holds paging back for a while; a refresh that comes through pages on at once.
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(pull, PullToRefresh.THRESHOLD + 10f);
                calls[5].source.TrySetResult(Page("paged", 2));
                yield return null;
                Assert.That(calls[6].page, Is.EqualTo(1));
                calls[6].source.TrySetException(new SonolusException("服务器暂时不可用（503）。"));
                for (int i = 0; i < 5; i++) yield return null;
                Assert.That(calls, Has.Count.EqualTo(7));
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(pull, PullToRefresh.THRESHOLD + 10f);
                calls[7].source.TrySetResult(Page("again", 2));
                yield return null;
                Assert.That(calls, Has.Count.EqualTo(9));
                Assert.That(calls[8].page, Is.EqualTo(1));
            }
            finally
            {
                browse?.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // Review 2026-12-10 L11: going to the home page and back to 全部谱面 asks nothing, whether the list was read, was
        // empty or failed; only a change of the server settings in between reads it again, once.
        [UnityTest]
        public IEnumerator ComingBackToAllLevelsAsksNothing([Values("read", "empty", "failed")] string first)
        {
            using var server = new FakeServer();
            server.Answer = path => new JObject { ["sections"] = new JArray() };
            SonolusSession session = server.Visit(() => 0f);
            session.LevelsInfo = SonolusLevelsInfo.From(null);
            int calls = 0;
            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            try
            {
                screen.SetPresented(true, false);
                browse = new SonolusBrowsePage(screen, session, (query, page, cursor, token) =>
                {
                    calls++;
                    return first == "failed"
                        ? UniTask.FromException<SonolusPage<SonolusLevel>>(new SonolusException("服务器暂时不可用（503）。"))
                        : UniTask.FromResult(new SonolusPage<SonolusLevel>(
                            first == "empty" ? Array.Empty<SonolusLevel>() : new[] { SonolusLevel.From(new JObject { ["name"] = "one", ["title"] = "one" }) }, 1, null));
                });
                string shown = first == "read" ? "one" : first == "empty" ? "服务器上还没有谱面" : "服务器暂时不可用（503）。";
                Button home = browse.Root.Find("Modes/Mode-首页").GetComponent<Button>();
                Button all = browse.Root.Find("Modes/Mode-全部谱面").GetComponent<Button>();
                all.onClick.Invoke();
                yield return null;
                Assert.That(calls, Is.EqualTo(1));
                Assert.That(Shows(browse, shown), Is.True);
                for (int i = 0; i < 2; i++)
                {
                    home.onClick.Invoke();
                    Assert.That(Shows(browse, shown), Is.False);
                    all.onClick.Invoke();
                    yield return null;
                    Assert.That(Shows(browse, shown), Is.True);
                }

                Assert.That(calls, Is.EqualTo(1));

                // The home page is read with the new settings, and has no sections: it goes on to the list, read again too.
                home.onClick.Invoke();
                browse.SaveServerSettings(new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("type", SonolusSearch.CONFIGURATION_TYPE),
                    new KeyValuePair<string, string>("levelbg", "black")
                }, true);
                yield return server.Settle(1);
                Assert.That(calls, Is.EqualTo(2));
                home.onClick.Invoke();
                all.onClick.Invoke();
                yield return null;
                Assert.That(calls, Is.EqualTo(2));

                // Changed and changed back: the list on hand was read with these settings. The home page now has a section,
                // so it does not go on to the list by itself.
                server.Answer = path => new JObject
                {
                    ["sections"] = new JArray(new JObject
                    {
                        ["title"] = "Newest",
                        ["itemType"] = "level",
                        ["items"] = new JArray(new JObject { ["name"] = "home", ["title"] = "home" })
                    })
                };
                home.onClick.Invoke();
                foreach (string value in new[] { "white", "black" })
                {
                    browse.SaveServerSettings(new List<KeyValuePair<string, string>>
                    {
                        new KeyValuePair<string, string>("type", SonolusSearch.CONFIGURATION_TYPE),
                        new KeyValuePair<string, string>("levelbg", value)
                    }, true);
                    yield return server.Settle(value == "white" ? 2 : 3);
                }

                all.onClick.Invoke();
                yield return null;
                Assert.That(calls, Is.EqualTo(2), "read with the settings in use");
                Assert.That(Shows(browse, shown), Is.True);

                // The same the other way round: the list is on screen, and the home page behind it stays as read.
                foreach (string value in new[] { "white", "black" })
                {
                    browse.SaveServerSettings(new List<KeyValuePair<string, string>>
                    {
                        new KeyValuePair<string, string>("type", SonolusSearch.CONFIGURATION_TYPE),
                        new KeyValuePair<string, string>("levelbg", value)
                    }, true);
                }

                Assert.That(calls, Is.EqualTo(4), "the list on screen, once for each");
                home.onClick.Invoke();
                yield return server.Settle(3);
                Assert.That(Shows(browse, "home"), Is.True);
            }
            finally
            {
                browse?.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // Review 2026-12-10 L11, L12, M2-P2-5: refreshing the comments or a leaderboard keeps the old rows until the new
        // ones come, and when the read fails; the other leaderboards' first pages stay; a leaderboard that failed is asked
        // for again only by 重试 or a refresh, not by tapping the tab or picking it again.
        [UnityTest]
        public IEnumerator RefreshingATabKeepsItsRowsAndAFailureIsNotAskedAgainByTapping()
        {
            using var server = new FakeServer();
            string round = "old";
            server.Answer = path => path.Contains("/community/")
                ? new JObject { ["pageCount"] = 2, ["comments"] = new JArray(new JObject { ["name"] = "c", ["author"] = "x", ["content"] = round + " comment" }) }
                : new JObject { ["pageCount"] = 2, ["records"] = new JArray(new JObject { ["name"] = "r", ["player"] = round + (path.Contains("/leaderboards/a/") ? " a" : " b") }) };
            float now = 0f;
            SonolusSession session = server.Visit(() => now);
            SonolusLevelDetails details = Details("rows-" + Guid.NewGuid().ToString("N"), "a", "b", "c");
            ServerScreen screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                using var page = new SonolusLevelPage(screen, session, details.Level, (_, __) => UniTask.FromResult(details));
                page.OnShown();
                PullToRefresh On(string parent) =>
                    page.Root.GetComponentsInChildren<PullToRefresh>(true).Single(pull => pull.transform.parent.name == parent);

                page.ShowTab(1);
                yield return server.Settle(1);
                Assert.That(Shows(page, "old comment"), Is.True);
                server.Failing = true;
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(On("社区"), PullToRefresh.THRESHOLD + 10f);
                yield return server.Settle(2);
                Assert.That(Shows(page, "old comment"), Is.True, "kept when the refresh fails");
                Assert.That(ToastStartsWith(screen, "没能刷新："), Is.True);
                Assert.That(Shows(page, "加载更多"), Is.True, "and can still be paged");
                server.Failing = false;
                round = "new";
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(On("社区"), PullToRefresh.THRESHOLD + 10f);
                Assert.That(ToastStartsWith(screen, "正在刷新…"), Is.True);
                yield return server.Settle(3);
                Assert.That(Shows(page, "new comment"), Is.True);
                Assert.That(Shows(page, "old comment"), Is.False);

                round = "old";
                page.ShowTab(2);
                yield return server.Settle(4);
                page.SelectBoard(1);
                yield return server.Settle(5);
                Assert.That(Shows(page, "old b"), Is.True);
                page.SelectBoard(0);
                yield return server.Settle(5);
                server.Failing = true;
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(On("Records"), PullToRefresh.THRESHOLD + 10f);
                yield return server.Settle(6);
                Assert.That(Shows(page, "old a"), Is.True, "kept when the refresh fails");
                server.Failing = false;
                round = "new";
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(On("Records"), PullToRefresh.THRESHOLD + 10f);
                yield return server.Settle(7);
                Assert.That(Shows(page, "new a"), Is.True);
                Assert.That(Shows(page, "old a"), Is.False);
                page.SelectBoard(1);
                yield return server.Settle(7);
                Assert.That(Shows(page, "old b"), Is.True, "leaderboard b was not refreshed, nor asked for again");

                // Fails while another tab is open: that tab did not fail, so nothing is said there.
                server.Failing = true;
                screen.ShowToast("另一条提示");
                page.SelectBoard(0);
                now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                SonolusAnnouncementsTests.Pull(On("Records"), PullToRefresh.THRESHOLD + 10f);
                page.ShowTab(0);
                yield return server.Settle(8);
                Assert.That(ToastStartsWith(screen, "没能刷新："), Is.False);
                page.ShowTab(2);
                Assert.That(Shows(page, "new a"), Is.True);

                page.SelectBoard(2);
                yield return server.Settle(9);
                page.ShowTab(0);
                page.ShowTab(2);
                page.ShowTab(2);
                page.SelectBoard(1);
                page.SelectBoard(2);
                yield return server.Settle(9);
                Button retry = page.Root.GetComponentsInChildren<Button>().Single(button => button.name == "Retry");
                server.Failing = false;
                retry.onClick.Invoke();
                yield return server.Settle(10);
                Assert.That(Shows(page, "new b"), Is.True);
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // A leaderboard left while it is read is read to its end, once, however often the player goes back and forth.
        [UnityTest]
        public IEnumerator ALeaderboardBeingReadIsNotAskedForAgainByComingBack([Values(false, true)] bool failing)
        {
            using var server = new FakeServer();
            server.Failing = failing;
            server.Answer = path => new JObject
            {
                ["records"] = new JArray(new JObject { ["name"] = "r", ["player"] = path.Contains("/leaderboards/a/") ? "player of a" : "player of b" })
            };
            SonolusSession session = server.Visit(() => 0f);
            SonolusLevelDetails details = Details("reading-" + Guid.NewGuid().ToString("N"), "a", "b");
            ServerScreen screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                using var page = new SonolusLevelPage(screen, session, details.Level, (_, __) => UniTask.FromResult(details));
                page.OnShown();
                page.ShowTab(2);
                while (server.Asked.Count < 1) yield return null;
                for (int i = 0; i < 3; i++)
                {
                    page.SelectBoard(1);
                    while (server.Asked.Count < 2) yield return null;
                    page.SelectBoard(0);
                }

                yield return server.Settle(2);
                Assert.That(Shows(page, "player of a"), Is.EqualTo(!failing));
                Assert.That(page.Root.GetComponentsInChildren<Button>().Any(button => button.name == "Retry"), Is.EqualTo(failing));
                page.SelectBoard(1);
                yield return server.Settle(2);
                Assert.That(Shows(page, "player of b"), Is.EqualTo(!failing), "read while the other was shown");
                Assert.That(page.Root.GetComponentsInChildren<Button>().Any(button => button.name == "Retry"), Is.EqualTo(failing));
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // Review 2026-12-10 L16: a refresh of the details that moves the leaderboards keeps the one shown; one that takes it
        // away clears its rows and paging, and asks for another only on a tap.
        [UnityTest]
        public IEnumerator LeaderboardsThatChangeWithTheDetailsAreNotAskedForByThemselves()
        {
            using var server = new FakeServer();
            server.Answer = path => new JObject
            {
                ["pageCount"] = 2,
                ["records"] = new JArray(new JObject { ["name"] = "r", ["player"] = "player of " + path.Split('/').SkipWhile(part => part != "leaderboards").ElementAt(1) })
            };
            float now = 0f;
            SonolusSession session = server.Visit(() => now);
            string name = "changing-" + Guid.NewGuid().ToString("N");
            SonolusLevelDetails details = Details(name, "a", "b");
            ServerScreen screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                using var page = new SonolusLevelPage(screen, session, details.Level, (_, __) => UniTask.FromResult(details));
                page.OnShown();
                Button refresh = page.Root.GetComponentsInChildren<Button>(true).First(button => button.name == "Refresh");
                IEnumerator Refresh(params string[] boards)
                {
                    details = Details(name, boards);
                    now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                    refresh.onClick.Invoke();
                    for (int i = 0; i < 10; i++) yield return null;
                }

                page.ShowTab(2);
                yield return server.Settle(1);
                Assert.That(Shows(page, "player of a"), Is.True);

                yield return Refresh("b", "a");
                yield return server.Settle(1);
                Assert.That(Shows(page, "player of a"), Is.True, "only moved");
                page.Root.GetComponentsInChildren<Button>().Single(button => button.name == "More").onClick.Invoke();
                yield return server.Settle(2);
                Assert.That(server.Asked[1], Does.Contain("/leaderboards/a/"), "加载更多 goes on with the leaderboard shown");

                yield return Refresh("b");
                yield return server.Settle(2);
                Assert.That(Shows(page, "player of a"), Is.False);
                page.ShowTab(2);
                yield return server.Settle(3);
                Assert.That(Shows(page, "player of b"), Is.True);

                yield return Refresh();
                yield return server.Settle(3);
                Assert.That(Shows(page, "该谱面没有排行榜"), Is.True);
                Assert.That(Shows(page, "player of b"), Is.False);
                yield return Refresh("a");
                page.ShowTab(2);
                yield return server.Settle(3);
                Assert.That(Shows(page, "player of a"), Is.True, "its first page is still kept");
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // Review 2026-12-11 C5-4: leaderboards a server renames at every refresh do not pile up for the page's life.
        [UnityTest]
        public IEnumerator LeaderboardsThatKeepChangingAreNotAllKept()
        {
            using var server = new FakeServer();
            server.Answer = path => new JObject
            {
                ["pageCount"] = 1,
                ["records"] = new JArray(new JObject { ["name"] = "r", ["player"] = "player of " + path.Split('/').SkipWhile(part => part != "leaderboards").ElementAt(1) })
            };
            float now = 0f;
            SonolusSession session = server.Visit(() => now);
            string name = "renamed-" + Guid.NewGuid().ToString("N");
            string[] Round(int round) => Enumerable.Range(0, SonolusLimits.LEADERBOARDS).Select(i => "r" + round + "-" + i).ToArray();
            SonolusLevelDetails details = Details(name, Round(0));
            ServerScreen screen = ServerScreen.Create();
            try
            {
                screen.SetPresented(true, false);
                using var page = new SonolusLevelPage(screen, session, details.Level, (_, __) => UniTask.FromResult(details));
                page.OnShown();
                page.ShowTab(2);
                for (int round = 0; round < 2; round++)
                {
                    for (int i = 0; i < SonolusLimits.LEADERBOARDS; i++)
                    {
                        page.SelectBoard(i);
                        for (int frame = 0; frame < 2000 && !Shows(page, "player of r" + round + "-" + i); frame++) yield return null;
                        Assert.That(Shows(page, "player of r" + round + "-" + i), Is.True);
                    }

                    details = Details(name, Round(round + 1));
                    now += SonolusSession.REFRESH_COOLDOWN_SECONDS;
                    page.Root.GetComponentsInChildren<Button>(true).First(button => button.name == "Refresh").onClick.Invoke();
                    for (int i = 0; i < 10; i++) yield return null;
                    page.ShowTab(2);
                }

                Assert.That(page.KeptBoards, Is.LessThanOrEqualTo(SonolusLimits.LEADERBOARDS + 1));
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        private static SonolusLevelDetails Details(string name, params string[] boards) => SonolusLevelDetails.From(new JObject
        {
            ["item"] = new JObject { ["name"] = name },
            ["hasCommunity"] = true,
            ["leaderboards"] = new JArray(boards.Select(board => new JObject { ["name"] = board, ["title"] = board.ToUpperInvariant() }))
        });

        /// <summary>Whether a text on the page, switched on, reads exactly <paramref name="text"/>.</summary>
        private static bool Shows(ServerPage page, string text) =>
            page.Root.GetComponentsInChildren<TMP_Text>().Any(label => label.text == text);

        private static bool ToastStartsWith(ServerScreen screen, string start) =>
            screen.GetComponentsInChildren<TMP_Text>(true).Any(text => text.text.StartsWith(start, StringComparison.Ordinal));

        /// <summary>Answers a client's JSON requests from memory, and counts them.</summary>
        private sealed class FakeServer : IDisposable
        {
            private readonly string _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenSekai-Fake-" + Guid.NewGuid().ToString("N"));
            private readonly Func<string, string> _previous = SonolusClient.CaptureResponder;

            internal FakeServer()
            {
                System.IO.Directory.CreateDirectory(_root);
                SonolusClient.CaptureResponder = url =>
                {
                    Asked.Add(new Uri(url).AbsolutePath);
                    string file = System.IO.Path.Combine(_root, Asked.Count + ".json");
                    // A file that is not there fails the request.
                    if (!Failing) System.IO.File.WriteAllText(file, Answer(Asked[Asked.Count - 1]).ToString());
                    return new Uri(file).AbsoluteUri;
                };
            }

            internal List<string> Asked { get; } = new List<string>();
            internal Func<string, JObject> Answer { get; set; }
            internal bool Failing { get; set; }

            /// <summary>A visit to the server, its card already read.</summary>
            internal SonolusSession Visit(Func<float> clock)
            {
                SonolusServerAddress address = SonolusServerAddress.Parse("fake.test");
                var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl) { CardRequested = true };
                return new SonolusSession(entry, address) { Clock = clock };
            }

            /// <summary>Waits for <paramref name="count"/> requests and their answers, then checks there were no more.</summary>
            internal IEnumerator Settle(int count)
            {
                yield return WaitForAnswers(Asked, count);
                Assert.That(Asked, Has.Count.EqualTo(count));
            }

            public void Dispose()
            {
                SonolusClient.CaptureResponder = _previous;
                System.IO.Directory.Delete(_root, true);
            }
        }

        private static IEnumerator WaitForAnswers(List<string> asked, int count)
        {
            // By the clock, not by frames: an answer's file is read off the main thread, and test frames can be very short.
            float limit = Time.realtimeSinceStartup + 10f;
            while (asked.Count < count && Time.realtimeSinceStartup < limit) yield return null;
            // A little longer for the answer to be read and shown, and for any request too many to go out.
            float settled = Time.realtimeSinceStartup + 0.3f;
            for (int i = 0; i < 10 || Time.realtimeSinceStartup < settled; i++) yield return null;
        }

        /// <summary>A silent 16-bit mono WAV.</summary>
        private static byte[] Wav(int rate, int samples)
        {
            var stream = new System.IO.MemoryStream();
            var writer = new System.IO.BinaryWriter(stream);
            writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + samples * 2);
            writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(rate);
            writer.Write(rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            writer.Write(samples * 2);
            writer.Write(new byte[samples * 2]);
            writer.Flush();
            return stream.ToArray();
        }
    }
}
