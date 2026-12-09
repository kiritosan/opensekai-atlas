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

        // review-check: a home section shows at most HOME_CARDS_PER_SECTION cards, and opening a server's levels asks
        // for /levels/info only: adding the server already asked /info.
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
            var entry = new ServerEntry("test", ServerKind.Sonolus, "Test server", address.BaseUrl);
            var session = new SonolusSession(entry, address);
            ServerScreen screen = ServerScreen.Create();
            SonolusBrowsePage browse = null;
            try
            {
                screen.SetPresented(true, false);
                browse = new SonolusBrowsePage(screen, session, (query, page, cursor, token) =>
                    UniTask.FromResult(new SonolusPage<SonolusLevel>(Array.Empty<SonolusLevel>(), 0, null)));
                browse.OnShown();
                for (int i = 0; i < 120 && session.LevelsInfo == null; i++) yield return null;
                yield return null;

                Assert.That(asked, Has.Count.EqualTo(1));
                Assert.That(asked[0], Does.EndWith("/levels/info"), "no /info: adding the server asked it");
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

        [UnityTest]
        public IEnumerator ReturningFromHomeRestartsTheInterruptedFirstSearchPage()
        {
            var firstPage = new UniTaskCompletionSource<SonolusPage<SonolusLevel>>();
            var resumedPage = new UniTaskCompletionSource<SonolusPage<SonolusLevel>>();
            var requests = new List<(string keywords, int page, string cursor, CancellationToken token)>();
            var empty = new SonolusPage<SonolusLevel>(Array.Empty<SonolusLevel>(), 0, null);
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
                    string keywords = query.Single(pair => pair.Key == "keywords").Value;
                    requests.Add((keywords, page, cursor, token));
                    return requests.Count == 1 ? firstPage.Task : resumedPage.Task;
                });
                Button home = browse.Root.Find("Modes/Mode-首页").GetComponent<Button>();
                Button results = browse.Root.Find("Modes/Mode-搜索结果").GetComponent<Button>();
                var status = browse.Root.Find("Body/Status/Text").GetComponent<TMP_Text>();

                browse.Search("test chart");
                Assert.That(requests, Has.Count.EqualTo(1));
                home.onClick.Invoke();
                Assert.That(requests[0].token.IsCancellationRequested, Is.True);

                results.onClick.Invoke();
                Assert.That(requests, Has.Count.EqualTo(2));
                Assert.That(requests[1].keywords, Is.EqualTo("test chart"));
                Assert.That(requests[1].page, Is.Zero);
                Assert.That(requests[1].cursor, Is.Null);
                Assert.That(requests[1].token.IsCancellationRequested, Is.False);

                firstPage.TrySetResult(empty);
                Assert.That(status.text, Is.EqualTo("正在加载谱面…"));
                resumedPage.TrySetResult(empty);
                Assert.That(status.text, Is.EqualTo("没有找到符合条件的谱面"));

                home.onClick.Invoke();
                results.onClick.Invoke();
                Assert.That(requests, Has.Count.EqualTo(2), "A completed empty search is preserved.");
                Assert.That(status.isActiveAndEnabled, Is.True);
            }
            finally
            {
                browse?.Dispose();
                firstPage.TrySetCanceled();
                resumedPage.TrySetCanceled();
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

        private static IEnumerator WaitForAnswers(List<string> asked, int count)
        {
            for (int i = 0; i < 120 && asked.Count < count; i++) yield return null;
            // A few frames more for the answer to be read and shown.
            for (int i = 0; i < 10; i++) yield return null;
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
