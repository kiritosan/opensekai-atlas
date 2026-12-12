using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.App.Server;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Packages;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    /// <summary>
    /// The Sonolus client's pure parts: reading addresses and share links, resolving resource
    /// URLs against a path prefix, parsing server responses (shaped like UntitledCharts', with
    /// synthetic content), mapping a level to a package manifest, and the saved server list.
    /// Nothing here touches the network.
    /// </summary>
    public sealed class SonolusProtocolTests
    {
        // ---------------------------------------------------------------- addresses

        [TestCase("untitledcharts.com", "https://untitledcharts.com", null)]
        [TestCase("https://UntitledCharts.com/", "https://untitledcharts.com", null)]
        [TestCase("https://untitledcharts.com/sonolus", "https://untitledcharts.com", null)]
        [TestCase("https://example.com/custom/", "https://example.com/custom", null)]
        [TestCase("https://example.com/custom/sonolus/", "https://example.com/custom", null)]
        [TestCase("https://untitledcharts.com/levels/UnCh-abc", "https://untitledcharts.com", "UnCh-abc")]
        [TestCase("sonolus://example.com/custom/levels/a%20b", "https://example.com/custom", "a b")]
        [TestCase("https://open.sonolus.com/example.com/custom/levels/x", "https://example.com/custom", "x")]
        [TestCase("https://example.com:8443/levels/x?ref=share#top", "https://example.com:8443", "x")]
        public void ParsesServerAddressesAndShareLinks(string input, string baseUrl, string level)
        {
            Assert.That(SonolusServerAddress.TryParse(input, out SonolusServerAddress address, out string name, out string error), Is.True, error);
            Assert.That(address.BaseUrl, Is.EqualTo(baseUrl));
            Assert.That(name, Is.EqualTo(level));
        }

        [TestCase("")]
        [TestCase("http://example.com")]
        [TestCase("ftp://example.com")]
        [TestCase("https://user@example.com")]
        [TestCase("https://exa mple.com")]
        [TestCase("https://example.com/../x")]
        [TestCase("https://example.com:99999")]
        public void RefusesUnsafeOrBrokenAddresses(string input)
        {
            Assert.That(SonolusServerAddress.TryParse(input, out _, out _, out string error), Is.False);
            Assert.That(error, Is.Not.Empty);
        }

        // P3-13: a rating past the level cap, missing or not a number is no level, so it never reaches the manifest,
        // the Ranked verdict or the player's points.
        [TestCase("35", 35d)]
        [TestCase("100", 100d)]
        [TestCase("101", 0d)]
        [TestCase("1e300", 0d)]
        [TestCase("-3", 0d)]
        [TestCase("\"NaN\"", 0d)]
        [TestCase("null", 0d)]
        public void ARatingPastTheLevelCapIsNoLevel(string rating, double expected)
        {
            SonolusLevel level = SonolusLevel.From(JObject.Parse("{\"name\":\"level\",\"rating\":" + rating + "}"));
            Assert.That(level.Rating, Is.EqualTo(expected));

            var manifest = new SongPackageManifest { playLevel = int.MaxValue };
            manifest.Normalize();
            Assert.That(manifest.playLevel, Is.Zero, "a package already on disk is read the same way");
        }

        // P2-15: each search query is sent once: a repeated one keeps its first declaration, and empty or reserved
        // names (type, page, cursor, localization: the client sends those itself) are dropped.
        [Test]
        public void SearchFormsKeepTheFirstOfARepeatedQueryAndDropReservedOnes()
        {
            var searches = SonolusLevelsInfo.From(JObject.Parse(@"{
                ""searches"": [{
                    ""type"": ""advanced"",
                    ""options"": [
                        { ""query"": ""tags"", ""type"": ""multi"", ""name"": ""A"", ""values"": [{ ""name"": ""a"" }, { ""name"": ""b"" }, { ""name"": ""c"" }] },
                        { ""query"": ""tags"", ""type"": ""multi"", ""name"": ""B"", ""values"": [{ ""name"": ""x"" }] },
                        { ""query"": """", ""type"": ""text"", ""name"": ""empty"" },
                        { ""query"": ""keywords"", ""type"": ""text"", ""name"": ""#KEYWORDS"" },
                        { ""query"": ""page"", ""type"": ""text"", ""name"": ""reserved"" },
                        { ""query"": ""localization"", ""type"": ""text"", ""name"": ""reserved"" },
                        { ""query"": ""author"", ""type"": ""text"", ""name"": ""Author"" }
                    ]
                }]
            }")).Searches;

            Assert.That(searches.Single().Options.Select(option => option.Query), Is.EqualTo(new[] { "tags", "keywords", "author" }),
                "keywords is the advanced form's own field; the client adds it only to a quick search");
            Assert.That(searches.Single().Options[0].Values.Count, Is.EqualTo(3));
        }

        // P2-12: a preview that is the level's music under another name is no preview.
        [TestCase("/music", null, "/music", null, false)]
        [TestCase("/music?v=2", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "/music", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", false)]
        [TestCase("/preview", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "/music", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", true)]
        [TestCase("/preview", "v1", "/music", "v1", true)]
        public void APreviewThatIsTheMusicIsNoPreview(string previewUrl, string previewHash, string bgmUrl, string bgmHash, bool kept)
        {
            SonolusLevel level = SonolusLevel.From(new JObject
            {
                ["name"] = "level",
                ["bgm"] = new JObject { ["url"] = bgmUrl, ["hash"] = bgmHash },
                ["preview"] = new JObject { ["url"] = previewUrl, ["hash"] = previewHash }
            });

            Assert.That(level.Preview != null, Is.EqualTo(kept));
            Assert.That(level.Bgm.Url, Is.EqualTo(bgmUrl));
        }

        [Test]
        public void EndpointsHangOffThePrefixAndEncodeTheQuery()
        {
            SonolusServerAddress address = SonolusServerAddress.Parse("https://example.com/custom");
            string url = address.Endpoint("/levels/list", new[]
            {
                new KeyValuePair<string, string>("type", "quick"),
                new KeyValuePair<string, string>("keywords", "春 & 夏"),
                new KeyValuePair<string, string>("skipped", null)
            });
            Assert.That(url, Is.EqualTo("https://example.com/custom/sonolus/levels/list?type=quick&keywords=%E6%98%A5%20%26%20%E5%A4%8F"));
        }

        [Test]
        public void ResolvesResourceUrlsAgainstTheServerPrefix()
        {
            SonolusServerAddress address = SonolusServerAddress.Parse("https://example.com/custom");
            Assert.That(address.Resolve("/sonolus/repository/abc"), Is.EqualTo("https://example.com/custom/sonolus/repository/abc"));
            Assert.That(address.Resolve("https://cdn.example.net/a/b"), Is.EqualTo("https://cdn.example.net/a/b"));
            Assert.That(address.Resolve("//cdn.example.net/a"), Is.EqualTo("https://cdn.example.net/a"));
            Assert.That(address.Resolve("http://cdn.example.net/a"), Is.Null, "plain HTTP resources are refused");
            Assert.That(address.Resolve("file:///etc/passwd"), Is.Null);
            Assert.That(address.Resolve(null), Is.Null);
        }

        // ---------------------------------------------------------------- responses

        private const string LEVEL_JSON = @"{
            ""name"": ""UnCh-0001"", ""source"": ""https://example.com"", ""version"": 2, ""rating"": 28,
            ""title"": ""Sample Song"", ""artists"": ""Sample Artist"", ""author"": ""Charter#1"",
            ""tags"": [ { ""icon"": ""trophy"" }, { ""title"": ""3d ago"", ""icon"": ""clock"" }, { ""title"": ""Expert"" }, { ""bogus"": 1 } ],
            ""engine"": { ""name"": ""NextRUSH_P"", ""version"": 13, ""title"": ""NextRUSH+"" },
            ""cover"": { ""hash"": ""aa"", ""url"": ""https://cdn.example.com/c"" },
            ""bgm"": { ""hash"": ""bb"", ""url"": ""/sonolus/repository/bb"" },
            ""preview"": { ""url"": ""/p"" },
            ""data"": { ""hash"": ""dd"", ""url"": ""https://cdn.example.com/d"" },
            ""unknownField"": { ""nested"": true }
        }";

        [Test]
        public void ParsesALevelLeniently()
        {
            SonolusLevel level = SonolusLevel.From(JToken.Parse(LEVEL_JSON));
            Assert.That(level.Name, Is.EqualTo("UnCh-0001"));
            Assert.That(level.RatingText, Is.EqualTo("28"));
            Assert.That(level.EngineName, Is.EqualTo("NextRUSH_P"));
            Assert.That(level.Tags.Select(tag => tag.Title ?? "<" + tag.Icon + ">"), Is.EqualTo(new[] { "<trophy>", "3d ago", "Expert" }));
            Assert.That(level.Bgm.Url, Is.EqualTo("/sonolus/repository/bb"));
            Assert.That(level.Preview.Hash, Is.Null);
            Assert.That(SonolusLevel.From(JToken.Parse("{\"title\":\"no name\"}")), Is.Null);
            Assert.That(SonolusLevel.From(JToken.Parse("[]")), Is.Null);
        }

        [Test]
        public void ParsesSectionsAndTheAdvancedSearchForm()
        {
            string json = @"{
              ""sections"": [
                { ""title"": ""#NEWEST"", ""icon"": ""level"", ""itemType"": ""level"", ""items"": [ " + LEVEL_JSON + @" ] },
                { ""title"": ""Skins"", ""itemType"": ""skin"", ""items"": [ { ""name"": ""s"" } ] },
                { ""title"": ""Empty"", ""itemType"": ""level"", ""items"": [] }
              ],
              ""searches"": [ { ""type"": ""advanced"", ""title"": ""Advanced Search"", ""options"": [
                { ""query"": ""keywords"", ""name"": ""#KEYWORDS"", ""type"": ""text"", ""def"": """", ""limit"": 100 },
                { ""query"": ""staff_pick"", ""name"": ""Staff Pick"", ""type"": ""select"", ""def"": ""default"",
                  ""values"": [ { ""name"": ""default"", ""title"": ""#DEFAULT"" }, { ""name"": ""true"", ""title"": ""Only"" } ] },
                { ""query"": ""min_rating"", ""name"": ""Minimum Rating"", ""type"": ""slider"", ""def"": -999, ""min"": -999, ""max"": 999, ""step"": 1 },
                { ""query"": ""genres"", ""name"": ""Genres"", ""type"": ""multi"", ""def"": [ true, false ],
                  ""values"": [ { ""name"": ""pop"", ""title"": ""Pop"" }, { ""name"": ""rock"", ""title"": ""Rock"" } ] },
                { ""query"": ""nsfw"", ""name"": ""NSFW"", ""type"": ""toggle"", ""def"": false },
                { ""query"": ""who"", ""name"": ""Who"", ""type"": ""serverItem"" }
              ] } ]
            }";
            SonolusLevelsInfo info = SonolusLevelsInfo.From(JToken.Parse(json));
            Assert.That(info.Sections.Count, Is.EqualTo(1), "only non-empty level sections are kept");
            Assert.That(SonolusText.Localize(info.Sections[0].Title), Is.EqualTo("最新"));

            SonolusSearch search = info.Searches.Single();
            Assert.That(search.Type, Is.EqualTo("advanced"));
            var untitledCharts = SonolusServerAddress.Parse("untitledcharts.com");
            Assert.That(SonolusText.Localize(search.Title, untitledCharts), Is.EqualTo("高级搜索"));
            Assert.That(SonolusText.Localize(search.Options[1].Name, untitledCharts), Is.EqualTo("精选"));
            Assert.That(search.Options.Select(option => option.IsSupported), Is.EqualTo(new[] { true, true, true, true, true, false }));
            SonolusSearchOption slider = search.Options[2];
            Assert.That(SonolusText.Localize(slider.Name, untitledCharts), Is.EqualTo("最低等级"));
            Assert.That(slider.Default, Is.EqualTo("-999"));
            Assert.That(slider.Min, Is.EqualTo(-999d));
            Assert.That(search.Options[1].Values.Select(value => value.Name), Is.EqualTo(new[] { "default", "true" }));
            Assert.That(search.Options[3].DefaultFlags, Is.EqualTo(new[] { true, false }));
            Assert.That(search.Options[4].Default, Is.EqualTo("0"));
        }

        [Test]
        public void ParsesDetailsCommentsAndRecords()
        {
            SonolusLevelDetails details = SonolusLevelDetails.From(JToken.Parse(@"{
                ""item"": " + LEVEL_JSON + @", ""description"": ""Line one\nLine two"", ""hasCommunity"": true,
                ""leaderboards"": [ { ""name"": ""arcade"", ""title"": ""Arcade Score"" }, { ""title"": ""nameless"" } ], ""sections"": [] }"));
            Assert.That(details.Description, Is.EqualTo("Line one\nLine two"));
            Assert.That(details.HasCommunity, Is.True);
            Assert.That(details.Leaderboards.Select(board => board.Name), Is.EqualTo(new[] { "arcade" }));
            Assert.That(SonolusLevelDetails.From(JToken.Parse("{\"item\":null}")), Is.Null);

            var comments = SonolusComment.ListFrom(JToken.Parse(@"[ { ""name"": ""1"", ""author"": ""A#1"", ""time"": 1771199972192, ""content"": ""nice"" } ]"));
            Assert.That(comments[0].Time.Value.ToUnixTimeMilliseconds(), Is.EqualTo(1771199972192L));
            // A time DateTimeOffset cannot hold (microseconds, 1e18, a huge float) reads as no time instead of throwing.
            var odd = SonolusComment.ListFrom(JToken.Parse(
                @"[ { ""name"": ""1"", ""time"": 1771199972192000 }, { ""name"": ""2"", ""time"": 1e18 }, { ""name"": ""3"", ""time"": 1e300 },
                    { ""name"": ""4"", ""time"": -5 }, { ""name"": ""5"", ""time"": 253402300799999 } ]"));
            Assert.That(odd.Select(comment => comment.Time.HasValue), Is.EqualTo(new[] { false, false, false, false, true }));
            var records = SonolusRecord.ListFrom(JToken.Parse(@"[ { ""rank"": ""#1"", ""player"": ""P#2"", ""value"": ""AP | 1000000"" } ]"));
            Assert.That(records[0].Value, Is.EqualTo("AP | 1000000"));
        }

        // P1-2: every count a server controls is cut to a limit, not an error.
        [Test]
        public void OversizedCountsAreCutToTheirLimits()
        {
            JArray Levels(int count) => new JArray(Enumerable.Range(0, count).Select(i => new JObject { ["name"] = "level-" + i }));

            var level = new JObject
            {
                ["name"] = "tagged",
                ["tags"] = new JArray(Enumerable.Range(0, 100).Select(i => new JObject { ["title"] = "tag " + i }))
            };
            Assert.That(SonolusLevel.From(level).Tags.Count, Is.EqualTo(SonolusLimits.TAGS));
            Assert.That(SonolusLevel.ListFrom(Levels(300)).Count, Is.EqualTo(SonolusLimits.PAGE_ITEMS));

            var sections = new JArray(Enumerable.Range(0, 40).Select(i => new JObject
            {
                ["title"] = "section " + i, ["itemType"] = "level", ["items"] = Levels(80)
            }));
            var values = new JArray(Enumerable.Range(0, 400).Select(i => new JObject { ["name"] = "v" + i, ["title"] = "V" + i }));
            var options = new JArray(Enumerable.Range(0, 100).Select(i => new JObject
            {
                ["query"] = "q" + i, ["name"] = "Q" + i, ["type"] = "select", ["values"] = values
            }));
            var searches = new JArray(Enumerable.Range(0, 30).Select(i => new JObject
            {
                ["type"] = "advanced" + i, ["title"] = "S" + i, ["options"] = options
            }));
            SonolusLevelsInfo info = SonolusLevelsInfo.From(new JObject { ["sections"] = sections, ["searches"] = searches });
            Assert.That(info.Sections.Count, Is.EqualTo(SonolusLimits.SECTIONS));
            Assert.That(info.Sections.All(section => section.Levels.Count == SonolusLimits.SECTION_ITEMS));
            Assert.That(info.Searches.Count, Is.EqualTo(SonolusLimits.SEARCHES));
            Assert.That(info.Searches[0].Options.Count, Is.EqualTo(SonolusLimits.SEARCH_OPTIONS));
            Assert.That(info.Searches[0].Options[0].Values.Count, Is.EqualTo(SonolusLimits.OPTION_VALUES));

            var comments = new JArray(Enumerable.Range(0, 300).Select(i => new JObject { ["name"] = "c" + i, ["content"] = "hi" }));
            Assert.That(SonolusComment.ListFrom(comments).Count, Is.EqualTo(SonolusLimits.PAGE_ITEMS));
            var records = new JArray(Enumerable.Range(0, 300).Select(i => new JObject { ["name"] = "r" + i, ["player"] = "p" }));
            Assert.That(SonolusRecord.ListFrom(records).Count, Is.EqualTo(SonolusLimits.PAGE_ITEMS));
            var boards = new JArray(Enumerable.Range(0, 100).Select(i => new JObject { ["name"] = "b" + i }));
            SonolusLevelDetails details = SonolusLevelDetails.From(new JObject { ["item"] = JObject.Parse(LEVEL_JSON), ["leaderboards"] = boards });
            Assert.That(details.Leaderboards.Count, Is.EqualTo(SonolusLimits.LEADERBOARDS));
        }

        // P1-2 and P3-23: a long string is cut without splitting a surrogate pair; control characters go, line breaks stay.
        [Test]
        public void LongStringsAreCutAndControlCharactersDropped()
        {
            string longTitle = new string('a', SonolusLimits.STRING_LENGTH - 1) + "\U0001F3B5" + new string('b', 100);
            SonolusLevel level = SonolusLevel.From(new JObject { ["name"] = "long", ["title"] = longTitle });
            Assert.That(level.Title.Length, Is.EqualTo(SonolusLimits.STRING_LENGTH - 1), "the emoji's halves stay together or both go");
            Assert.That(char.IsHighSurrogate(level.Title[level.Title.Length - 1]), Is.False);

            SonolusLevelDetails details = SonolusLevelDetails.From(new JObject
            {
                ["item"] = new JObject { ["name"] = "x", ["title"] = "A\u0000B\u0007C\u009F" },
                ["description"] = "one\r\ntwo\tthree\u001B[31m"
            });
            Assert.That(details.Level.Title, Is.EqualTo("ABC"));
            Assert.That(details.Description, Is.EqualTo("one\ntwo\tthree[31m"));

            string padded = new string('\u0001', 20) + new string('c', SonolusLimits.STRING_LENGTH + 5);
            Assert.That(Json.Clean(padded), Is.EqualTo(new string('c', SonolusLimits.STRING_LENGTH)));
            // review-check: the branch that drops control characters cuts at a pair the same way.
            string pairAtTheLimit = "\u0001" + new string('c', SonolusLimits.STRING_LENGTH - 1) + "\U0001F3B5tail";
            Assert.That(Json.Clean(pairAtTheLimit), Is.EqualTo(new string('c', SonolusLimits.STRING_LENGTH - 1)));
            string plain = "<b>tags stay text</b>";
            Assert.That(Json.Clean(plain), Is.SameAs(plain), "a clean string is not copied");
        }

        // review-check: a title that is empty or only spaces shows the level's name instead of a blank card.
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("\u0007")]
        public void ABlankTitleFallsBackToTheName(string title)
        {
            SonolusLevel level = SonolusLevel.From(new JObject { ["name"] = "level-name", ["title"] = title });
            Assert.That(level.Title, Is.EqualTo("level-name"));
        }

        // P2-11: pageCount is clamped on the double, not cast past int on whatever the platform does.
        [TestCase("1e300", SonolusLimits.PAGE_COUNT)]
        [TestCase("3000000000", SonolusLimits.PAGE_COUNT)]
        [TestCase("1577", 1577)]
        [TestCase("2.9", 2)]
        [TestCase("-5", -1)]
        [TestCase("-1e300", -1)]
        [TestCase("\"many\"", 0)]
        [TestCase("\"NaN\"", 0)]
        public void PageCountIsClampedBeforeItBecomesAnInt(string pageCount, int expected)
        {
            Assert.That(Json.PageCount(JObject.Parse("{\"pageCount\":" + pageCount + "}")), Is.EqualTo(expected));
        }

        [Test]
        public void PagesByNumberOrByCursor()
        {
            var numbered = new SonolusPage<int>(new[] { 1 }, 3, null);
            Assert.That(numbered.HasMoreAfter(1), Is.True);
            Assert.That(numbered.HasMoreAfter(2), Is.False);
            var cursor = new SonolusPage<int>(new[] { 1 }, -1, "next");
            Assert.That(cursor.UsesCursor, Is.True);
            Assert.That(cursor.HasMoreAfter(99), Is.True);
            Assert.That(new SonolusPage<int>(new int[0], -1, null).HasMoreAfter(0), Is.False);
        }

        [Test]
        public void LocalizesTextConstants()
        {
            Assert.That(SonolusText.Localize("#RANDOM"), Is.EqualTo("随机"));
            Assert.That(SonolusText.Localize("#SOME_NEW_THING"), Is.EqualTo("Some New Thing"));
            Assert.That(SonolusText.Localize("Plain"), Is.EqualTo("Plain"));
            Assert.That(SonolusText.Localize(null), Is.EqualTo(string.Empty));
            Assert.That(SonolusText.Localize("Staff Pick", SonolusServerAddress.Parse("example.com")), Is.EqualTo("Staff Pick"));
        }

        [Test]
        public void RendersTheSonolusTextGrammar()
        {
            var now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000L);
            string Render(string text, SonolusServerAddress server = null) => SonolusText.Localize(text, server, now);

            Assert.That(Render("#AUTHOR:#SEPARATOR_COLON:Kai"), Is.EqualTo("作者：Kai"), "keys nest, appending when the text has no {0}");
            Assert.That(Render("#GRADE:#SEPARATOR_PLUS:#JUDGMENT:#SEPARATOR_PLUS:#ACCURACY_SCORE"), Is.EqualTo("评级 + 判定 + 准确度分数"));
            Assert.That(Render("#SURROUND_PARENTHESES:#MASTER"), Is.EqualTo("（MASTER）"), "{0} takes the argument");
            Assert.That(Render("##:LandiaMite#1454780"), Is.EqualTo("LandiaMite#1454780"));
            Assert.That(Render("##:#TITLE"), Is.EqualTo("#TITLE"), "an escape is not localized");
            Assert.That(Render("#1"), Is.EqualTo("#1"), "a key starts with a letter");
            Assert.That(Render("#AUTHOR_PLACEHOLDER"), Is.EqualTo("输入作者"));
            Assert.That(Render("##LOCALIZE:{\"en\":\"Notes: 1450\",\"zhs\":\"连击: 1450\"}"), Is.EqualTo("连击: 1450"));
            Assert.That(Render("##LOCALIZE:{\"ja\":\"レベル\",\"en\":\"Level\"}"), Is.EqualTo("Level"));
            Assert.That(Render("##LOCALIZE:{\"ja\":\"レベル\",\"el\":\"Επίπεδο\"}"), Is.EqualTo("レベル"), "otherwise the first language");
            Assert.That(Render("##TIME_RELATIVE:" + (now.ToUnixTimeMilliseconds() - 3 * 3_600_000L)), Is.EqualTo("3 小时前"));
            Assert.That(Render("##TIME_RELATIVE:" + (now.ToUnixTimeMilliseconds() + 2 * 86_400_000L)), Is.EqualTo("2 天后"));
            Assert.That(Render("##TIME_RELATIVE:" + (now.ToUnixTimeMilliseconds() - 400L * 86_400_000L)), Is.EqualTo("1 年前"));
            Assert.That(Render("#PREFIX_LIST:##LOCALIZE:{\"en\":\"BPM: 210\"}\n#PREFIX_LIST:Line"), Is.EqualTo("· BPM: 210\n· Line"),
                "each line is read on its own");

            var untitledCharts = SonolusServerAddress.Parse("untitledcharts.com");
            Assert.That(Render("2m ago", untitledCharts), Is.EqualTo("2 分钟前"));
            Assert.That(Render("#GIMMICK"), Is.EqualTo("特殊机制"));
            Assert.That(Render("Dynamic Stages", untitledCharts), Is.EqualTo("动态舞台"));
            Assert.That(Render("Sort by options.\nNote: Title is sorted from A-Z when descending.", untitledCharts), Does.StartWith("排序依据。\n"));
            var nextSekai = SonolusServerAddress.Parse("https://coconut.sonolus.com/next-sekai");
            Assert.That(Render("6+ Input", nextSekai), Is.EqualTo("6 指以上"));
            Assert.That(Render("6+ Input", untitledCharts), Is.EqualTo("6+ Input"));
        }

        [Test]
        public void ReadsNamesAsTextAndDifficultiesFromConstantTags()
        {
            JObject json = JObject.Parse(LEVEL_JSON);
            json["author"] = "##:LandiaMite#1454780";
            json["title"] = "##LOCALIZE:{\"en\":\"Party\",\"zhs\":\"派对\"}";
            json["tags"] = JArray.Parse("[ { \"title\": \"##TIME_RELATIVE:1796211143802\" }, { \"title\": \"#APPEND\", \"icon\": \"level\" } ]");
            SonolusLevel level = SonolusLevel.From(json);
            Assert.That(level.Author, Is.EqualTo("LandiaMite#1454780"));
            Assert.That(level.Title, Is.EqualTo("派对"));
            Assert.That(level.Tags[0].Title, Is.EqualTo("##TIME_RELATIVE:1796211143802"), "tags stay as sent and render when shown");
            Assert.That(SonolusLevelInstaller.DifficultyOf(level), Is.EqualTo("append"));
            Assert.That(SonolusLevelInstaller.DifficultyNamed("Expert"), Is.EqualTo("expert"));
            Assert.That(SonolusLevelInstaller.DifficultyNamed("#GIMMICK"), Is.Null);

            var records = SonolusRecord.ListFrom(JToken.Parse(@"[ { ""rank"": ""#1"", ""player"": ""##:P#2"", ""value"": ""1000000"" } ]"));
            Assert.That(records[0].Rank, Is.EqualTo("#1"));
            Assert.That(records[0].Player, Is.EqualTo("P#2"));
        }

        // ---------------------------------------------------------------- announcements

        [Test]
        public void ServerInfoSaysWhetherItOffersPosts()
        {
            SonolusServerInfo withPosts = SonolusServerInfo.From(JObject.Parse(@"{ ""title"": ""S"", ""buttons"": [ { ""type"": ""post"" }, { ""type"": ""level"" } ] }"));
            Assert.That(withPosts.HasPosts, Is.True);
            Assert.That(withPosts.HasLevels, Is.True);
            SonolusServerInfo without = SonolusServerInfo.From(JObject.Parse(@"{ ""buttons"": [ { ""type"": ""level"" }, 3, null ] }"));
            Assert.That(without.HasPosts, Is.False);
        }

        [Test]
        public void ServerSettingsAreReadAsAFormWithoutTheParametersTheClientSendsItself()
        {
            // Shaped like sbuga's and sekai.best's configuration.
            SonolusServerInfo info = SonolusServerInfo.From(JObject.Parse(@"{ ""title"": ""S"", ""buttons"": [], ""configuration"": { ""options"": [
                { ""query"": ""showspoilers"", ""name"": ""Show Spoiler Charts"", ""type"": ""toggle"", ""def"": false },
                { ""query"": ""levelbg"", ""name"": ""#BACKGROUND"", ""type"": ""select"", ""def"": ""v3"",
                  ""values"": [ { ""name"": ""v3"", ""title"": ""PJSK V3"" }, { ""name"": ""black"", ""title"": ""Black"" } ] },
                { ""query"": ""spoilers"", ""name"": ""Spoilers"", ""type"": ""multi"", ""def"": [ false, true ],
                  ""values"": [ { ""name"": ""music"", ""title"": ""Music"" }, { ""name"": ""card"", ""title"": ""Card"" } ] },
                { ""query"": ""keywords"", ""name"": ""K"", ""type"": ""text"" },
                { ""query"": ""levelbg"", ""name"": ""again"", ""type"": ""toggle"" },
                { ""query"": ""localization"", ""name"": ""L"", ""type"": ""text"" }
            ] } }"));
            SonolusSearch settings = info.Configuration;
            Assert.That(settings.Type, Is.EqualTo(SonolusSearch.CONFIGURATION_TYPE));
            Assert.That(settings.Options.Select(option => option.Query), Is.EqualTo(new[] { "showspoilers", "levelbg", "spoilers" }),
                "keywords goes with quick searches, a repeat keeps the first");
            Assert.That(settings.HasSupportedOptions, Is.True);
            Assert.That(settings.Options[2].DefaultFlags, Is.EqualTo(new[] { false, true }));

            SonolusSearch none = SonolusServerInfo.From(JObject.Parse(@"{ ""title"": ""C"", ""buttons"": [], ""configuration"": { ""options"": [] } }")).Configuration;
            Assert.That(none.Options, Is.Empty);
            Assert.That(none.HasSupportedOptions, Is.False);
            Assert.That(SonolusServerInfo.From(JObject.Parse(@"{ ""title"": ""old"", ""buttons"": [] }")).Configuration.Options, Is.Empty, "older servers have none");
        }

        [Test]
        public void TheOrderOfTheServersIsSavedWithEverythingTheyKeep()
        {
            string root = Path.Combine(Path.GetTempPath(), "servers-" + Guid.NewGuid().ToString("N"));
            try
            {
                var registry = new ServerRegistry(root);
                ServerEntry a = registry.TryAdd(ServerKind.Sonolus, "a", "example.com/a", out string error);
                ServerEntry b = registry.TryAdd(ServerKind.WebView, "b", "https://example.com/b", out error);
                ServerEntry c = registry.TryAdd(ServerKind.Sonolus, "c", "example.com/c", out error);
                Assert.That(registry.TrySaveConfiguration(c, new[] { new KeyValuePair<string, string>("levelbg", "black") }, out error), Is.True, error);
                int changes = 0;
                registry.Changed += () => changes++;
                string[] Saved() => new ServerRegistry(root).Servers.Select(server => server.Name).ToArray();

                Assert.That(registry.TryReorder(new[] { b, c, a }, out error), Is.True, error);
                Assert.That(registry.Servers, Is.EqualTo(new[] { b, c, a }));
                Assert.That(Saved(), Is.EqualTo(new[] { "b", "c", "a" }));
                Assert.That(changes, Is.EqualTo(1));

                Assert.That(registry.TryMoveToFront(c, out error), Is.True, error);
                Assert.That(Saved(), Is.EqualTo(new[] { "c", "b", "a" }));
                Assert.That(new ServerRegistry(root).Servers[0].ConfigurationQuery, Has.Count.EqualTo(1), "its settings went with it");
                Assert.That(changes, Is.EqualTo(2));

                Assert.That(registry.TryMoveToFront(c, out error), Is.True, "already there");
                Assert.That(changes, Is.EqualTo(2), "nothing changed, nothing said");

                // An order that loses, repeats or adds a server is refused whole.
                var stranger = new ServerEntry("x", ServerKind.Sonolus, "x", "https://example.com/x");
                Assert.That(registry.TryReorder(new[] { a, b }, out error), Is.False);
                Assert.That(registry.TryReorder(new[] { a, b, b }, out error), Is.False);
                Assert.That(registry.TryReorder(new[] { a, b, stranger }, out error), Is.False);
                Assert.That(registry.TryMoveToFront(stranger, out error), Is.False);
                Assert.That(error, Is.Not.Empty);
                Assert.That(Saved(), Is.EqualTo(new[] { "c", "b", "a" }));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void ServerSettingsAreSavedPerServerKeptThroughARenameAndCleared()
        {
            string root = Path.Combine(Path.GetTempPath(), "servers-" + Guid.NewGuid().ToString("N"));
            try
            {
                var registry = new ServerRegistry(root);
                ServerEntry first = registry.TryAdd(ServerKind.Sonolus, "first", "example.com/first", out string error);
                ServerEntry second = registry.TryAdd(ServerKind.Sonolus, "second", "example.com/second", out error);
                Assert.That(first.ConfigurationQuery, Is.Empty);
                var query = new[]
                {
                    new KeyValuePair<string, string>("type", SonolusSearch.CONFIGURATION_TYPE),
                    new KeyValuePair<string, string>("levelbg", "black"),
                    new KeyValuePair<string, string>("spoilers", "music,card")
                };
                Assert.That(registry.TrySaveConfiguration(first, query, out error), Is.True, error);
                Assert.That(registry.TryUpdate(first, ServerKind.Sonolus, "renamed", "https://example.com/first/", out error), Is.True, error);

                ServerEntry saved = new ServerRegistry(root).Find(first.Id);
                Assert.That(saved.ConfigurationQuery, Is.EqualTo(new[]
                {
                    new KeyValuePair<string, string>("levelbg", "black"),
                    new KeyValuePair<string, string>("spoilers", "music,card")
                }), "type is not a setting");
                Assert.That(new ServerRegistry(root).Find(second.Id).Configuration, Is.Null, "another server keeps its own");

                Assert.That(registry.TryUpdate(first, ServerKind.Sonolus, "moved", "example.com/elsewhere", out error), Is.True, error);
                Assert.That(new ServerRegistry(root).Find(first.Id).Configuration, Is.Null, "a different address is a different server");
                Assert.That(registry.TrySaveConfiguration(second, query, out error), Is.True, error);
                Assert.That(registry.TrySaveConfiguration(second, null, out error), Is.True, error);
                Assert.That(new ServerRegistry(root).Find(second.Id).ConfigurationQuery, Is.Empty, "the defaults again");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        // /info is read when a server is added, or once for a server saved before cards were kept; the list keeps the card.
        [Test]
        public void TheServerCardIsKeptWithTheServerAndAskedForOnceForAnOlderSave()
        {
            string root = Path.Combine(Path.GetTempPath(), "servers-" + Guid.NewGuid().ToString("N"));
            try
            {
                JObject card = SonolusServerInfo.CardOf(JObject.Parse(@"{ ""title"": ""S‮"", ""description"": ""Hello"", ""banner"": { ""url"": ""/b"" },
                    ""buttons"": [ { ""type"": ""post"" }, { ""type"": ""level"" }, { ""type"": ""playlist"" } ],
                    ""configuration"": { ""options"": [ { ""query"": ""levelbg"", ""name"": ""B"", ""type"": ""toggle"", ""def"": false } ] } }"));
                Assert.That(card.ToString(Newtonsoft.Json.Formatting.None), Is.EqualTo(
                    @"{""title"":""S"",""buttons"":[{""type"":""level""},{""type"":""post""}],""description"":""Hello"",""configuration"":{""options"":[{""query"":""levelbg"",""name"":""B"",""type"":""toggle"",""def"":false}]}}"),
                    "cleaned text, only the buttons used, settings as sent");

                var registry = new ServerRegistry(root);
                ServerEntry added = registry.TryAdd(ServerKind.Sonolus, "added", "example.com/added", out string error, card);
                Assert.That(added, Is.Not.Null, error);
                Assert.That(registry.TryRename(added, "renamed", out error), Is.True, error);
                Assert.That(registry.TryUpdate(added, ServerKind.Sonolus, "renamed", "https://example.com/added/", out error), Is.True, error);
                ServerEntry saved = new ServerRegistry(root).Find(added.Id);
                Assert.That(saved.CardRequested, Is.True);
                Assert.That(SonolusServerInfo.From(saved.Card).Description, Is.EqualTo("Hello"), "kept through a rename and an edit to the same address");

                // An entry from before cards were kept: asked once, and asked stays asked when the read fails.
                ServerEntry older = registry.TryAdd(ServerKind.Sonolus, "older", "example.com/older", out error);
                Assert.That(older.CardRequested, Is.False);
                Assert.That(registry.TrySaveCard(older, null, out error), Is.True, error);
                saved = new ServerRegistry(root).Find(older.Id);
                Assert.That(saved.CardRequested, Is.True);
                Assert.That(saved.Card, Is.Null);

                // A post home page found missing is remembered with the card, once.
                var session = new OpenSekai.App.UI.SonolusSession(added, SonolusServerAddress.Parse(added.Address), registry);
                session.KeepAnnouncements(new SonolusAnnouncements(session.Info, null, null, foundPostsList: true));
                Assert.That(session.Info.PostsFromList, Is.True);
                saved = new ServerRegistry(root).Find(added.Id);
                Assert.That(SonolusServerInfo.From(saved.Card).PostsFromList, Is.True);
                Assert.That(SonolusServerInfo.From(saved.Card).Description, Is.EqualTo("Hello"), "the rest of the card as it was");

                Assert.That(registry.TryUpdate(added, ServerKind.Sonolus, "moved", "example.com/elsewhere", out error), Is.True, error);
                saved = new ServerRegistry(root).Find(added.Id);
                Assert.That(saved.Card, Is.Null, "another address is another server, its posts asked anew");
                Assert.That(saved.CardRequested, Is.False, "so its card is asked for once");

                // Settings too large to keep leave the card without them, and say so.
                var options = new JArray(Enumerable.Range(0, 64).Select(i => (JToken)new JObject
                {
                    ["query"] = "q" + i, ["name"] = new string('n', 2000), ["type"] = "toggle"
                }));
                JObject large = SonolusServerInfo.CardOf(new JObject { ["buttons"] = new JArray(), ["configuration"] = new JObject { ["options"] = options } });
                Assert.That(large["configuration"], Is.Null);
                SonolusServerInfo omitted = SonolusServerInfo.From(large);
                Assert.That(omitted.ConfigurationOmitted, Is.True);
                Assert.That(omitted.Configuration.Options, Is.Empty);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void ReadsPostsAndTheirDetails()
        {
            // Shaped like Next SEKAI's and sekai.best's post lists.
            List<SonolusPost> posts = SonolusPost.ListFrom(JArray.Parse(@"[
                { ""name"": ""welcome"", ""title"": ""##LOCALIZE:{\""en\"":\""Welcome\"",\""zhs\"":\""欢迎\""}"", ""author"": ""##:Burrito#1000"",
                  ""time"": 1757029181000, ""tags"": [ { ""title"": ""#PINNED"" } ], ""thumbnail"": { ""hash"": ""ab"", ""url"": ""/thumb"" } },
                { ""name"": ""welcome"", ""title"": ""Again"" },
                { ""name"": ""untitled"", ""time"": ""not a time"" },
                { ""title"": ""no name"" },
                ""text""
            ]"), 20);
            Assert.That(posts.Select(post => post.Name), Is.EqualTo(new[] { "welcome", "untitled" }), "names repeat once; nameless items drop");
            Assert.That(posts[0].Title, Is.EqualTo("欢迎"));
            Assert.That(posts[0].Author, Is.EqualTo("Burrito#1000"));
            Assert.That(posts[0].Time, Is.EqualTo(DateTimeOffset.FromUnixTimeMilliseconds(1757029181000)));
            Assert.That(posts[0].Thumbnail.Url, Is.EqualTo("/thumb"));
            Assert.That(posts[1].Title, Is.EqualTo("untitled"), "a post without a title shows its name");
            Assert.That(posts[1].Time, Is.Null);
            Assert.That(SonolusPost.ListFrom(new JArray(Enumerable.Range(0, 30).Select(i => new JObject { ["name"] = "p" + i })), 20), Has.Count.EqualTo(20));

            SonolusPostDetails details = SonolusPostDetails.From(JObject.Parse(@"{ ""item"": { ""name"": ""donations"", ""title"": ""Supporting us"" },
                ""description"": ""Thanks!\nhttps://ko-fi.com/example"", ""actions"": [], ""sections"": [] }"));
            Assert.That(details.Post.Name, Is.EqualTo("donations"));
            Assert.That(details.Description, Is.EqualTo("Thanks!\nhttps://ko-fi.com/example"));
            Assert.That(SonolusPostDetails.From(JObject.Parse(@"{ ""description"": ""no item"" }")), Is.Null);
            SonolusPostDetails nameless = SonolusPostDetails.From(JObject.Parse(@"{ ""item"": { ""title"": ""x"" }, ""description"": ""text"" }"));
            Assert.That(nameless.Description, Is.EqualTo("text"), "a page is read for its text; its item's name is not needed");
            Assert.That(nameless.Post, Is.Null);

            // review-1 P2-4: a name whose page would be another route is not listed.
            List<SonolusPost> reserved = SonolusPost.ListFrom(JArray.Parse(@"[ { ""name"": ""."" }, { ""name"": "".."" }, { ""name"": ""info"" },
                { ""name"": ""list"" }, { ""name"": ""ok"" } ]"), 20);
            Assert.That(reserved.Select(post => post.Name), Is.EqualTo(new[] { "ok" }));

            // review-1 P2-7: unusable items are looked at four times the limit at most.
            var padded = new JArray(Enumerable.Range(0, 100).Select(i => (JToken)new JObject { ["title"] = "nameless" }));
            padded.Add(new JObject { ["name"] = "late" });
            Assert.That(SonolusPost.ListFrom(padded, 20), Is.Empty);
        }

        [Test]
        public void PicksTheAnnouncementSectionOrElseTheFirstPostSection()
        {
            // Next SEKAI mixes players' posts into its list and keeps its own under #ANNOUNCEMENT.
            List<SonolusPost> announcements = SonolusAnnouncements.PostsOf(JObject.Parse(@"{ ""sections"": [
                { ""title"": ""#POST"", ""itemType"": ""post"", ""items"": [ { ""name"": ""player-post"" } ] },
                { ""title"": ""#ANNOUNCEMENT"", ""itemType"": ""post"", ""items"": [ { ""name"": ""party"" }, { ""name"": ""rules"" } ] }
            ] }"));
            Assert.That(announcements.Select(post => post.Name), Is.EqualTo(new[] { "party", "rules" }));

            // sekai.best and Sbuga name their sections otherwise: their first post section, with no second request.
            Assert.That(SonolusAnnouncements.PostsOf(JObject.Parse(@"{ ""sections"": [
                { ""title"": ""#LEVELS"", ""itemType"": ""level"", ""items"": [ { ""name"": ""l"" } ] },
                { ""title"": ""#NEWEST"", ""itemType"": ""post"", ""items"": [ { ""name"": ""a"" } ] } ] }")).Select(post => post.Name),
                Is.EqualTo(new[] { "a" }));
            Assert.That(SonolusAnnouncements.PostsOf(JObject.Parse(@"{ ""sections"": [ { ""title"": ""#ANNOUNCEMENT"", ""itemType"": ""level"", ""items"": [] } ] }")), Is.Empty);
            Assert.That(SonolusAnnouncements.PostsOf(JArray.Parse("[]")), Is.Empty);

            // review-1 P2-7: past SonolusLimits.SECTIONS sections nothing more is looked at.
            var sections = new JArray(Enumerable.Range(0, SonolusLimits.SECTIONS).Select(i => (JToken)new JObject { ["itemType"] = "level" }));
            sections.Add(new JObject { ["title"] = "#ANNOUNCEMENT", ["itemType"] = "post", ["items"] = new JArray(new JObject { ["name"] = "late" }) });
            Assert.That(SonolusAnnouncements.PostsOf(new JObject { ["sections"] = sections }), Is.Empty);
        }

        // review-1 P1-4: what the settings add to each request has a ceiling, measured escaped.
        [Test]
        public void ServerSettingsLongerThanTheLimitDoNotFit()
        {
            Assert.That(SonolusClient.FitsConfiguration(new[] { new KeyValuePair<string, string>("levelbg", "black") }), Is.True);
            Assert.That(SonolusClient.FitsConfiguration(Array.Empty<KeyValuePair<string, string>>()), Is.True);
            Assert.That(SonolusClient.FitsConfiguration(new[] { new KeyValuePair<string, string>("q", new string('a', SonolusClient.MAX_CONFIGURATION_QUERY)) }),
                Is.False);
            // 700 characters that each escape to nine.
            Assert.That(SonolusClient.FitsConfiguration(new[] { new KeyValuePair<string, string>("q", new string('中', 700)) }), Is.False);
            Assert.That(SonolusClient.SameFields(new[] { new KeyValuePair<string, string>("a", "1") }, new[] { new KeyValuePair<string, string>("a", "1") }), Is.True);
            Assert.That(SonolusClient.SameFields(new[] { new KeyValuePair<string, string>("a", "1") }, new[] { new KeyValuePair<string, string>("a", "2") }), Is.False);
        }

        // review-1 P2-5, P2-7: marks that reorder text are not kept, and /info's buttons are looked at 64 at most.
        [Test]
        public void ServerTextLosesBidiMarksAndButtonsAreReadWithinALimit()
        {
            SonolusServerInfo info = SonolusServerInfo.From(JObject.Parse(
                "{ \"title\": \"a\u202Eb\u2066c\u200Fd\", \"buttons\": [ { \"type\": \"level\" } ] }"));
            Assert.That(info.Title, Is.EqualTo("abcd"));

            var buttons = new JArray(Enumerable.Range(0, SonolusServerInfo.MAX_BUTTONS).Select(i => (JToken)new JObject { ["type"] = "other" }));
            buttons.Add(new JObject { ["type"] = "level" });
            Assert.That(SonolusServerInfo.From(new JObject { ["buttons"] = buttons }).HasLevels, Is.False);
        }

        [Test]
        public void FindsTheLinksInAnnouncementText()
        {
            IReadOnlyList<string> links = SonolusAnnouncements.LinksIn(
                "Support us: https://patreon.com/example. Or https://ko-fi.com/x，谢谢！\n"
                + "Discord (https://discord.gg/abc) and again https://patreon.com/example\n"
                + "Not these: ftp://example.com sonolus://example.com https://user:pass@evil.example/ http:/broken");
            Assert.That(links, Is.EqualTo(new[] { "https://patreon.com/example", "https://ko-fi.com/x", "https://discord.gg/abc" }));

            string many = string.Join(" ", Enumerable.Range(0, 12).Select(i => "https://example.com/" + i));
            Assert.That(SonolusAnnouncements.LinksIn(many), Has.Count.EqualTo(SonolusAnnouncements.MAX_LINKS));
            Assert.That(SonolusAnnouncements.LinksIn(null), Is.Empty);

            // review-1 P2-5: the link is given as parsed, which is what opens; one too long to read is not offered.
            Assert.That(SonolusAnnouncements.LinksIn("see https://Example.com"), Is.EqualTo(new[] { "https://example.com/" }));
            Assert.That(SonolusAnnouncements.LinksIn("https://example.com/" + new string('a', SonolusAnnouncements.MAX_LINK_LENGTH)), Is.Empty);
        }

        // ---------------------------------------------------------------- installer mapping

        [Test]
        public void RecognizesBothRushDeploymentsAndTheOfficialNextSekaiEngine()
        {
            SonolusLevel level = SonolusLevel.From(JToken.Parse(LEVEL_JSON));
            Assert.That(SonolusLevelInstaller.IsSupported(level, out _), Is.True);
            JObject other = JObject.Parse(LEVEL_JSON);
            other["engine"]["name"] = "next-rush";
            other["engine"]["title"] = "Next RUSH";
            Assert.That(SonolusLevelInstaller.IsSupported(SonolusLevel.From(other), out _), Is.True);
            other["engine"]["name"] = "coconut-next-sekai-1";
            Assert.That(SonolusLevelInstaller.IsSupported(SonolusLevel.From(other), out _), Is.True);
            other["engine"]["name"] = "next-sekai";
            other["engine"]["title"] = "Next SEKAI";
            Assert.That(SonolusLevelInstaller.IsSupported(SonolusLevel.From(other), out _), Is.True, "sonolus.sekai.best serves the upstream engine under its repository name");
            other["engine"]["name"] = "pjsekai";
            other["engine"]["title"] = "PJSekai";
            Assert.That(SonolusLevelInstaller.IsSupported(SonolusLevel.From(other), out string reason), Is.False);
            Assert.That(reason, Does.Contain("PJSekai"));
        }

        [Test]
        public void MapsALevelToANativePackageManifest()
        {
            SonolusLevelDetails details = SonolusLevelDetails.From(JToken.Parse(@"{ ""item"": " + LEVEL_JSON + @", ""description"": ""desc"" }"));
            var manifest = JObject.Parse(SonolusLevelInstaller.BuildManifest(details, ".mp3", ".png"));
            Assert.That((string)manifest["chartFormat"], Is.EqualTo("next-rush"));
            Assert.That((string)manifest["title"], Is.EqualTo("Sample Song"));
            Assert.That((string)manifest["composer"], Is.EqualTo("Sample Artist"));
            Assert.That((string)manifest["userName"], Is.EqualTo("Charter#1"));
            Assert.That((int)manifest["playLevel"], Is.EqualTo(28));
            Assert.That((string)manifest["musicDifficultyType"], Is.EqualTo("expert"), "the Expert tag names the difficulty");
            Assert.That((string)manifest["scoreFileName"], Is.EqualTo(SonolusLevelInstaller.DATA_FILE_NAME));
            Assert.That((string)manifest["audioFileName"], Is.EqualTo("audio.mp3"));
            Assert.That((string)manifest["jacketFileName"], Is.EqualTo("jacket.png"));

            var noCover = JObject.Parse(SonolusLevelInstaller.BuildManifest(details, ".ogg", null));
            Assert.That((string)noCover["jacketFileName"], Is.Empty);
        }

        [Test]
        public void SniffsMediaByContent()
        {
            Assert.That(SonolusLevelInstaller.AudioExtension(Pad(Encoding.ASCII.GetBytes("ID3"))), Is.EqualTo(".mp3"));
            Assert.That(SonolusLevelInstaller.AudioExtension(Pad(new byte[] { 0xFF, 0xFB })), Is.EqualTo(".mp3"));
            Assert.That(SonolusLevelInstaller.AudioExtension(Pad(Encoding.ASCII.GetBytes("OggS"))), Is.EqualTo(".ogg"));
            Assert.That(SonolusLevelInstaller.AudioExtension(Encoding.ASCII.GetBytes("RIFF0000WAVEfmt ")), Is.EqualTo(".wav"));
            Assert.That(SonolusLevelInstaller.AudioExtension(Pad(Encoding.ASCII.GetBytes("<htm"))), Is.Null);
            Assert.That(SonolusLevelInstaller.ImageExtension(Pad(new byte[] { 0x89, 0x50, 0x4E, 0x47 })), Is.EqualTo(".png"));
            Assert.That(SonolusLevelInstaller.ImageExtension(Pad(new byte[] { 0xFF, 0xD8, 0xFF })), Is.EqualTo(".jpg"));
            Assert.That(SonolusLevelInstaller.ImageExtension(Pad(Encoding.ASCII.GetBytes("GIF8"))), Is.Null);
            Assert.That(SonolusLevelInstaller.Sha1Hex(Encoding.ASCII.GetBytes("abc")), Is.EqualTo("a9993e364706816aba3e25717850c26c9cd0d89d"));
        }

        [Test]
        public void ALevelNeverDownloadedIsMissing()
        {
            string root = Path.Combine(Path.GetTempPath(), "sonolus-index-" + Guid.NewGuid().ToString("N"));
            try
            {
                var installer = new SonolusLevelInstaller(
                    new OpenSekai.Infrastructure.Packages.SongPackageManager(Path.Combine(root, "library"), Path.Combine(root, "tmp")),
                    root, Path.Combine(root, "staging"));
                SonolusServerAddress server = SonolusServerAddress.Parse("example.com");
                SonolusLevel level = SonolusLevel.From(JToken.Parse(LEVEL_JSON));
                Assert.That(installer.StateOf(server, level), Is.EqualTo(SonolusInstallState.Missing));
                Assert.That(installer.FindInstalled(server, level.Name), Is.Null);
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        // ---------------------------------------------------------------- saved servers

        [Test]
        public void ServerListStartsEmptyAndKeepsWhatThePlayerAdds()
        {
            string root = Path.Combine(Path.GetTempPath(), "servers-" + Guid.NewGuid().ToString("N"));
            try
            {
                var registry = new ServerRegistry(root);
                Assert.That(registry.Servers, Is.Empty, "the game ships with no servers");

                ServerEntry added = registry.TryAdd(ServerKind.Sonolus, "", "sonolus://example.com/custom/levels/x", out string error);
                Assert.That(added, Is.Not.Null, error);
                Assert.That(added.Address, Is.EqualTo("https://example.com/custom"));
                Assert.That(added.Name, Is.EqualTo("example.com"));
                Assert.That(registry.TryAdd(ServerKind.Sonolus, "again", "https://example.com/custom/", out error), Is.Null);
                Assert.That(error, Does.Contain("已经添加"));
                Assert.That(registry.TryAdd(ServerKind.WebView, "site", "http://example.com", out error), Is.Null, "websites must be HTTPS");
                ServerEntry site = registry.TryAdd(ServerKind.WebView, "site", "example.org/charts", out error);
                Assert.That(site, Is.Not.Null, error);
                Assert.That(site.Address, Is.EqualTo("https://example.org/charts"));

                var reloaded = new ServerRegistry(root);
                Assert.That(reloaded.Servers.Select(server => server.Address),
                    Is.EqualTo(new[] { "https://example.com/custom", "https://example.org/charts" }));
                Assert.That(reloaded.TryRename(reloaded.Find(site.Id), "renamed", out error), Is.True, error);
                Assert.That(new ServerRegistry(root).Find(site.Id).Name, Is.EqualTo("renamed"));
                Assert.That(reloaded.TryRemove(reloaded.Find(added.Id), out error), Is.True, error);
                Assert.That(new ServerRegistry(root).Servers.Single().Kind, Is.EqualTo(ServerKind.WebView));
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        [Test]
        public void EditingAServerKeepsItsPlaceAndItsFiltersOnlyAtTheSameAddress()
        {
            string root = Path.Combine(Path.GetTempPath(), "servers-" + Guid.NewGuid().ToString("N"));
            try
            {
                var registry = new ServerRegistry(root);
                ServerEntry first = registry.TryAdd(ServerKind.Sonolus, "first", "example.com/first", out string error);
                ServerEntry second = registry.TryAdd(ServerKind.Sonolus, "second", "example.com/second", out error);
                var query = new[] { new KeyValuePair<string, string>("genre", "a") };
                Assert.That(registry.TrySaveAdvancedSearch(first, "advanced", query, out error), Is.True, error);
                int changes = 0;
                registry.Changed += () => changes++;

                Assert.That(registry.TryUpdate(first, ServerKind.Sonolus, "renamed", "https://example.com/first/", out error), Is.True, error);
                Assert.That(first.AdvancedSearch, Is.Not.Null, "the same server keeps its filters");
                Assert.That(registry.TryUpdate(first, ServerKind.Sonolus, "x", "example.com/second", out error), Is.False);
                Assert.That(error, Does.Contain("second"), "another saved server's address is refused");
                Assert.That(registry.TryUpdate(first, ServerKind.WebView, "", "example.org/charts", out error), Is.True, error);
                Assert.That(changes, Is.EqualTo(2));

                Assert.That(registry.Servers, Is.EqualTo(new[] { first, second }), "edited in place");
                var reopened = new ServerRegistry(root);
                ServerEntry saved = reopened.Find(first.Id);
                Assert.That(reopened.Servers.First(), Is.SameAs(saved));
                Assert.That(saved.Kind, Is.EqualTo(ServerKind.WebView));
                Assert.That(saved.Name, Is.EqualTo("example.org"), "an empty name falls back to the host");
                Assert.That(saved.Address, Is.EqualTo("https://example.org/charts"));
                Assert.That(saved.AdvancedSearch, Is.Null, "a different server drops the old filters");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void AdvancedFiltersAreSavedPerServerAndCanBeCleared()
        {
            string root = Path.Combine(Path.GetTempPath(), "servers-" + Guid.NewGuid().ToString("N"));
            try
            {
                var registry = new ServerRegistry(root);
                ServerEntry first = registry.TryAdd(ServerKind.Sonolus, "first", "example.com/first", out string error);
                ServerEntry second = registry.TryAdd(ServerKind.Sonolus, "second", "example.com/second", out error);
                var firstQuery = new[] { new KeyValuePair<string, string>("genre", "a,b") };
                var secondQuery = new[] { new KeyValuePair<string, string>("genre", string.Empty) };
                Assert.That(registry.TrySaveAdvancedSearch(first, "advanced", firstQuery, out error), Is.True, error);
                Assert.That(registry.TrySaveAdvancedSearch(second, "advanced", secondQuery, out error), Is.True, error);
                Assert.That(registry.TryRename(first, "renamed", out error), Is.True, error);

                var reopened = new ServerRegistry(root);
                ServerEntry firstAgain = reopened.Find(first.Id);
                Assert.That((string)firstAgain.AdvancedSearch["type"], Is.EqualTo("advanced"));
                Assert.That((string)firstAgain.AdvancedSearch["values"]["genre"], Is.EqualTo("a,b"));
                Assert.That((string)reopened.Find(second.Id).AdvancedSearch["values"]["genre"], Is.Empty);
                Assert.That(reopened.TrySaveAdvancedSearch(firstAgain, "advanced", null, out error), Is.True, error);

                var afterReset = new ServerRegistry(root);
                Assert.That(afterReset.Find(first.Id).AdvancedSearch, Is.Null);
                Assert.That(afterReset.Find(second.Id).AdvancedSearch, Is.Not.Null);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void FailedServerSaveLeavesTheListAndItsLastSavedContentsIntact()
        {
            string root = Path.Combine(Path.GetTempPath(), "servers-" + Guid.NewGuid().ToString("N"));
            try
            {
                var registry = new ServerRegistry(root);
                ServerEntry existing = registry.TryAdd(ServerKind.Sonolus, "original", "example.com", out string error);
                Assert.That(existing, Is.Not.Null, error);
                string path = Path.Combine(root, "servers.json");
                string savedFile = Path.Combine(root, "previous.json");
                string original = File.ReadAllText(path);
                File.Move(path, savedFile);
                Directory.CreateDirectory(path); // A directory cannot be replaced by the new configuration file.

                int changes = 0;
                registry.Changed += () => changes++;
                Assert.That(registry.TryAdd(ServerKind.WebView, "other", "example.org", out error), Is.Null);
                Assert.That(error, Does.Contain("无法保存服务器列表"));
                Assert.That(registry.TryRename(existing, "new name", out error), Is.False);
                Assert.That(error, Does.Contain("无法保存服务器列表"));
                Assert.That(registry.TryRemove(existing, out error), Is.False);
                Assert.That(error, Does.Contain("无法保存服务器列表"));

                Assert.That(changes, Is.Zero);
                Assert.That(registry.Servers.Single(), Is.SameAs(existing));
                Assert.That(existing.Name, Is.EqualTo("original"));
                Assert.That(Directory.GetFiles(root, "*.tmp"), Is.Empty);
                Directory.Delete(path);
                File.Move(savedFile, path);
                Assert.That(File.ReadAllText(path), Is.EqualTo(original));
                Assert.That(new ServerRegistry(root).Find(existing.Id).Name, Is.EqualTo("original"));
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        [Test]
        public void OldBuiltInEntriesInASavedListAreDropped()
        {
            string root = Path.Combine(Path.GetTempPath(), "servers-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(root);
                File.WriteAllText(Path.Combine(root, "servers.json"), @"{ ""version"": 1, ""hidden"": [ ""builtin-opensekai"" ],
                    ""servers"": [ { ""id"": ""user-1"", ""kind"": ""sonolus"", ""name"": ""Mine"", ""address"": ""https://example.com"" } ] }");
                Assert.That(new ServerRegistry(root).Servers.Select(server => server.Id), Is.EqualTo(new[] { "user-1" }));
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        [Test]
        public void AnUnreadableSavedListIsMovedAsideNotOverwritten()
        {
            string root = Path.Combine(Path.GetTempPath(), "servers-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(root);
                string path = Path.Combine(root, "servers.json");
                const string BROKEN = @"{ ""version"": 1, ""servers"": [ { ""id"": ""user-1"", ""address"": ""https://exa";
                File.WriteAllText(path, BROKEN);

                var registry = new ServerRegistry(root);
                Assert.That(registry.Servers, Is.Empty);
                string[] aside = Directory.GetFiles(root, "servers.json.corrupt-*");
                Assert.That(aside, Has.Length.EqualTo(1), "the unreadable file is kept beside the new one");
                Assert.That(File.ReadAllText(aside[0]), Is.EqualTo(BROKEN));

                Assert.That(registry.TryAdd(ServerKind.Sonolus, "new", "https://example.org", out string error), Is.Not.Null, error);
                Assert.That(File.ReadAllText(aside[0]), Is.EqualTo(BROKEN), "a save after it leaves the old file alone");
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        [Test]
        public void ABadSavedEntrySkipsOnlyItself()
        {
            string root = Path.Combine(Path.GetTempPath(), "servers-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(root);
                File.WriteAllText(Path.Combine(root, "servers.json"), @"{ ""version"": 1, ""servers"": [
                    { ""id"": ""user-1"", ""kind"": ""sonolus"", ""name"": ""One"", ""address"": ""https://one.example"" },
                    { ""id"": { ""nested"": true }, ""address"": ""https://bad.example"" },
                    { ""id"": ""user-3"", ""kind"": [ 1 ], ""address"": ""https://bad.example"" },
                    ""not an object"",
                    { ""id"": ""user-5"", ""kind"": ""webview"", ""name"": ""Five"", ""address"": ""https://five.example"" } ] }");

                Assert.That(new ServerRegistry(root).Servers.Select(server => server.Id), Is.EqualTo(new[] { "user-1", "user-5" }));
                Assert.That(Directory.GetFiles(root, "servers.json.corrupt-*"), Is.Empty);
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        private static byte[] Pad(byte[] prefix)
        {
            var bytes = new byte[16];
            Array.Copy(prefix, bytes, prefix.Length);
            return bytes;
        }
    }
}
