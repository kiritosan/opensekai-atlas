using System.Collections.Generic;
using NUnit.Framework;
using OpenSekai.Shared.Localization;

namespace OpenSekai.Tests.Core
{
    /// <summary>
    /// The PO reader, the language choice and <see cref="L"/>'s look-up, fallback and formatting. Each test
    /// loads its own small catalogs and puts <see cref="L"/> back to the source language afterwards.
    /// </summary>
    public class LocalizationTests
    {
        private const string HEADER = "msgid \"\"\nmsgstr \"\"\n\"Content-Type: text/plain; charset=UTF-8\\n\"\n\n";

        private readonly List<string> _warnings = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _warnings.Clear();
            L.Warned += _warnings.Add;
        }

        [TearDown]
        public void TearDown()
        {
            L.Warned -= _warnings.Add;
            L.Reset();
            Languages.ResetOffered();
        }

        // ---------------------------------------------------------------- PO files

        [Test]
        public void ParseReadsContextsContinuationsAndEscapes()
        {
            PoCatalog catalog = PoCatalog.Parse(HEADER
                + "#. 按钮\nmsgctxt \"button\"\nmsgid \"删除\"\nmsgstr \"Delete\"\n\n"
                + "msgid \"删除\"\nmsgstr \"Deletion\"\n\n"
                + "msgid \"\"\n\"第一行\\n\"\n\"第二行\"\nmsgstr \"\"\n\"Line one\\n\"\n\"Line \\\"two\\\"\\t\\\\\"\n");

            Assert.That(catalog.Errors, Is.Empty);
            Assert.That(catalog.Count, Is.EqualTo(3));
            Assert.That(catalog.TryGet("button", "删除", out string[] button), Is.True);
            Assert.That(button, Is.EqualTo(new[] { "Delete" }));
            Assert.That(catalog.TryGet(null, "删除", out string[] plain), Is.True);
            Assert.That(plain, Is.EqualTo(new[] { "Deletion" }));
            Assert.That(catalog.TryGet(null, "第一行\n第二行", out string[] lines), Is.True);
            Assert.That(lines, Is.EqualTo(new[] { "Line one\nLine \"two\"\t\\" }));
        }

        [Test]
        public void ParseReadsPluralForms()
        {
            PoCatalog catalog = PoCatalog.Parse(HEADER
                + "msgid \"{0} 首\"\nmsgid_plural \"{0} 首\"\nmsgstr[0] \"{0} song\"\nmsgstr[1] \"{0} songs\"\n");

            Assert.That(catalog.Errors, Is.Empty);
            Assert.That(catalog.TryGet(null, "{0} 首", out string[] forms), Is.True);
            Assert.That(forms, Is.EqualTo(new[] { "{0} song", "{0} songs" }));
        }

        [Test]
        public void UntranslatedFuzzyAndIncompleteEntriesAreLeftOut()
        {
            PoCatalog catalog = PoCatalog.Parse(HEADER
                + "msgid \"空的\"\nmsgstr \"\"\n\n"
                + "#, fuzzy\nmsgid \"待复核\"\nmsgstr \"Needs review\"\n\n"
                + "msgid \"{0} 张\"\nmsgid_plural \"{0} 张\"\nmsgstr[0] \"{0} chart\"\nmsgstr[1] \"\"\n\n"
                + "#~ msgid \"废弃\"\n#~ msgstr \"Obsolete\"\n\n"
                + "msgid \"保留\"\nmsgstr \"Kept\"\n");

            Assert.That(catalog.Errors, Is.Empty);
            Assert.That(catalog.Count, Is.EqualTo(1));
            Assert.That(catalog.TryGet(null, "保留", out _), Is.True);
            Assert.That(catalog.TryGet(null, "待复核", out _), Is.False);
            Assert.That(catalog.TryGet(null, "{0} 张", out _), Is.False);
            Assert.That(catalog.TryGet(null, "废弃", out _), Is.False);
        }

        [Test]
        public void EntriesWithoutBlankLinesBetweenThemAreSeparate()
        {
            PoCatalog catalog = PoCatalog.Parse("msgid \"一\"\nmsgstr \"One\"\n#. 注释\nmsgid \"二\"\nmsgstr \"Two\"\nmsgid \"三\"\nmsgstr \"Three\"\n");

            Assert.That(catalog.Errors, Is.Empty);
            Assert.That(catalog.Count, Is.EqualTo(3));
        }

        [Test]
        public void MalformedLinesAreReportedAndTheRestIsKept()
        {
            PoCatalog catalog = PoCatalog.Parse("﻿msgid \"坏\"\nmsgstr \"Bad\\q\"\n\nmsgid \"好\"\nmsgstr \"Good\"\n\nmsgunknown \"x\"\n");

            Assert.That(catalog.Errors, Has.Count.EqualTo(2));
            Assert.That(catalog.Errors[0], Does.StartWith("line 2:"));
            Assert.That(catalog.TryGet(null, "坏", out _), Is.False);
            Assert.That(catalog.TryGet(null, "好", out string[] good), Is.True);
            Assert.That(good, Is.EqualTo(new[] { "Good" }));
        }

        [Test]
        public void ParseAcceptsNothing()
        {
            Assert.That(PoCatalog.Parse(null).Count, Is.Zero);
            Assert.That(PoCatalog.Parse(string.Empty).Errors, Is.Empty);
        }

        // ---------------------------------------------------------------- choosing a language

        [Test]
        public void ALanguageIsOfferedOnceItsTranslationShips()
        {
            Assert.That(Languages.Offered(false).ConvertAll(language => language.Code),
                Is.EqualTo(new[] { Languages.SOURCE, Languages.ENGLISH, "ja", "zh-Hant", "ko", "es", "pt-BR", "fr", "de", "it", "ru", "id", "vi" }));
            Assert.That(Languages.Resolve(null, "Japanese", false).Code, Is.EqualTo("ja"));

            // A language still being translated is passed over for English.
            Languages.Offer("ko", false);
            Assert.That(Languages.Resolve("ko", "Korean", false).Code, Is.EqualTo(Languages.ENGLISH));
        }

        [Test]
        public void ThePseudoLanguageIsOfferedOnlyInDevelopment()
        {
            Assert.That(Languages.Resolve(Languages.PSEUDO, "ChineseSimplified", false).Code, Is.EqualTo(Languages.SOURCE));
            Assert.That(Languages.Resolve(Languages.PSEUDO, "English", true).Code, Is.EqualTo(Languages.PSEUDO));
            Assert.That(Languages.Offered(true)[Languages.Offered(true).Count - 1].Code, Is.EqualTo(Languages.PSEUDO));
        }

        [TestCase(null, "Japanese", "ja")]
        [TestCase(null, "ChineseTraditional", "zh-Hant")]
        [TestCase(null, "Chinese", "zh-Hans")]
        [TestCase(null, "Portuguese", "pt-BR")]
        [TestCase(null, "Thai", "en")]
        [TestCase(null, null, "en")]
        [TestCase("ko", "Japanese", "ko")]
        [TestCase("xx", "Japanese", "ja")]
        public void TheSavedChoiceWinsThenTheSystemThenEnglish(string saved, string system, string expected)
        {
            foreach (LanguageInfo language in Languages.All)
            {
                if (language.Tier != LanguageTier.Pseudo) Languages.Offer(language.Code, true);
            }

            Assert.That(Languages.Resolve(saved, system, false).Code, Is.EqualTo(expected));
        }

        [Test]
        public void EveryLanguageHasADistinctCodeAndAFallbackThatExists()
        {
            var codes = new HashSet<string>();
            foreach (LanguageInfo language in Languages.All)
            {
                Assert.That(codes.Add(language.Code), Is.True, language.Code);
                if (language.Fallback != null) Assert.That(Languages.Find(language.Fallback), Is.Not.Null, language.Code);
                Assert.That(language.PluralFormsHeader, Does.StartWith("nplurals="), language.Code);
            }
        }

        [TestCase("en", 1, 0)]
        [TestCase("en", 0, 1)]
        [TestCase("en", 2, 1)]
        [TestCase("fr", 0, 0)]
        [TestCase("fr", 2, 1)]
        [TestCase("ru", 1, 0)]
        [TestCase("ru", 3, 1)]
        [TestCase("ru", 5, 2)]
        [TestCase("ru", 11, 2)]
        [TestCase("ru", 21, 0)]
        [TestCase("ru", 112, 2)]
        [TestCase("ja", 5, 0)]
        public void PluralIndexFollowsTheLanguage(string code, long count, int index)
        {
            Assert.That(Languages.Find(code).PluralIndex(count), Is.EqualTo(index));
        }

        // ---------------------------------------------------------------- looking up

        [Test]
        public void TheSourceLanguageShowsTheTextItself()
        {
            Assert.That(L.Language.Code, Is.EqualTo(Languages.SOURCE));
            Assert.That(L.T("删除这条记录"), Is.EqualTo("删除这条记录"));
            Assert.That(L.T("共 {0} 首", 12), Is.EqualTo("共 12 首"));
            Assert.That(L.N("{0} 首", "{0} 首", 3), Is.EqualTo("3 首"));
        }

        [Test]
        public void MissingMessagesFallBackThroughTheChain()
        {
            Load("ja", new Dictionary<string, string>
            {
                ["ja"] = HEADER + "msgid \"设置\"\nmsgstr \"設定\"\n",
                ["en"] = HEADER + "msgid \"设置\"\nmsgstr \"Settings\"\n\nmsgid \"商店\"\nmsgstr \"Shop\"\n",
            });

            Assert.That(L.T("设置"), Is.EqualTo("設定"));
            Assert.That(L.T("商店"), Is.EqualTo("Shop"));
            Assert.That(L.T("成就"), Is.EqualTo("成就"));
            Assert.That(_warnings, Is.Empty);
        }

        [Test]
        public void ContextsAreLookedUpSeparately()
        {
            Load("en", new Dictionary<string, string>
            {
                ["en"] = HEADER + "msgctxt \"button\"\nmsgid \"删除\"\nmsgstr \"Delete\"\n\nmsgid \"删除\"\nmsgstr \"Deletion\"\n",
            });

            Assert.That(L.TC("button", "删除"), Is.EqualTo("Delete"));
            Assert.That(L.T("删除"), Is.EqualTo("Deletion"));
            Assert.That(L.TC("title", "删除"), Is.EqualTo("删除"));
        }

        [Test]
        public void AnotherLanguageIsLookedUpWithoutSwitchingTheInterface()
        {
            var files = new Dictionary<string, string>
            {
                ["en"] = HEADER + "msgid \"切换到{0}\"\nmsgstr \"Switch to {0}\"\n",
                ["ja"] = HEADER + "msgid \"切换到{0}\"\nmsgstr \"{0}に切り替え\"\n",
            };
            Load("en", files);

            L.Translation japanese = L.In(Languages.Find("ja"), code => files.TryGetValue(code, out string text) ? text : null);
            Assert.That(japanese.Language.Code, Is.EqualTo("ja"));
            Assert.That(japanese.T("切换到{0}", "日本語"), Does.StartWith("日本語").And.EndWith("切り替え"));
            Assert.That(L.Language.Code, Is.EqualTo("en"), "the interface keeps its language");
            Assert.That(L.T("切换到{0}", "日本語"), Is.EqualTo("Switch to 日本語"));
            Assert.That(L.In(Languages.Find("zh-Hans"), code => null).T("切换到{0}", "简体中文"), Is.EqualTo("切换到简体中文"),
                "the source language is the text itself");
        }

        [Test]
        public void ArgumentsUseTheInvariantCulture()
        {
            Load("en", new Dictionary<string, string>
            {
                ["en"] = HEADER + "msgid \"准确率 {0:0.00}%\"\nmsgstr \"Accuracy {0:0.00}%\"\n",
            });

            Assert.That(L.T("准确率 {0:0.00}%", 98.5f), Is.EqualTo("Accuracy 98.50%"));
        }

        [Test]
        public void PluralsPickTheFormOfTheLanguageThatHadTheMessage()
        {
            Load("ja", new Dictionary<string, string>
            {
                ["ja"] = HEADER,
                ["en"] = HEADER + "msgid \"{0} 首\"\nmsgid_plural \"{0} 首\"\nmsgstr[0] \"{0} song\"\nmsgstr[1] \"{0} songs\"\n",
            });

            Assert.That(L.N("{0} 首", "{0} 首", 1), Is.EqualTo("1 song"));
            Assert.That(L.N("{0} 首", "{0} 首", 4), Is.EqualTo("4 songs"));
            Assert.That(L.N("{0} 首，共 {1} 分钟", "{0} 首，共 {1} 分钟", 4, 9), Is.EqualTo("4 首，共 9 分钟"));
        }

        [Test]
        public void ATranslationThatDoesNotFitItsArgumentsFallsBackToTheSource()
        {
            Load("en", new Dictionary<string, string>
            {
                ["en"] = HEADER + "msgid \"共 {0} 首\"\nmsgstr \"{1} songs\"\n",
            });

            Assert.That(L.T("共 {0} 首", 5), Is.EqualTo("共 5 首"));
            Assert.That(_warnings, Has.Count.EqualTo(1));
        }

        [Test]
        public void BrokenFilesAndMissingFilesAreReported()
        {
            Load("ja", new Dictionary<string, string>
            {
                ["ja"] = "msgid \"设置\"\nmsgstr \"設定\n",
            });

            Assert.That(L.T("设置"), Is.EqualTo("设置"));
            Assert.That(_warnings, Has.Count.EqualTo(2));
            Assert.That(_warnings[0], Does.StartWith("ja.po line 2"));
            Assert.That(_warnings[1], Does.Contain("en"));
        }

        [Test]
        public void EyebrowsKeepTheWordInCjkLanguagesAndTranslateTheGlossElsewhere()
        {
            Assert.That(L.Eyebrow("SERVER", "发现新谱面"), Is.EqualTo("SERVER"));

            var files = new Dictionary<string, string>
            {
                ["ja"] = HEADER + "msgctxt \"eyebrow\"\nmsgid \"发现新谱面\"\nmsgstr \"新しい譜面を探す\"\n",
                ["en"] = HEADER + "msgctxt \"eyebrow\"\nmsgid \"发现新谱面\"\nmsgstr \"Find new charts\"\n",
            };
            Load("ja", files);
            Assert.That(L.Eyebrow("SERVER", "发现新谱面"), Is.EqualTo("SERVER"));

            Load("en", files);
            Assert.That(L.Eyebrow("SERVER", "发现新谱面"), Is.EqualTo("Find new charts"));
            Assert.That(L.Eyebrow("SHOP", "花掉你的金币"), Is.EqualTo("SHOP"));
            Assert.That(L.T("发现新谱面"), Is.EqualTo("发现新谱面"));
        }

        [Test]
        public void KeepLeavesTheTextAlone()
        {
            Load(Languages.PSEUDO, new Dictionary<string, string>());
            Assert.That(L.Keep("FULL COMBO"), Is.EqualTo("FULL COMBO"));
        }

        [Test]
        public void ThePseudoLanguageBracketsAndLengthensWithoutBreakingPlaceholders()
        {
            Load(Languages.PSEUDO, new Dictionary<string, string>());

            string shown = L.T("共 {0} 首", 7);
            Assert.That(shown, Does.StartWith("[共 7 首 "));
            Assert.That(shown, Does.EndWith("]"));
            Assert.That(shown.Length, Is.GreaterThan("[共 7 首]".Length + 2));
            Assert.That(L.T("<b>粗体</b>"), Does.StartWith("[<b>粗体</b> "));
            Assert.That(L.Eyebrow("SERVER", "发现新谱面"), Does.StartWith("[发现新谱面 "));
            Assert.That(L.T(string.Empty), Is.Empty);
        }

        // ---------------------------------------------------------------- Japanese line breaks

        private const string BREAK = "​";

        [TestCase("設定を変更してください。", "設定を|変更してください。")]
        [TestCase("ライフを引き継いで複数の曲に連続挑戦", "ライフを|引き継いで|複数の|曲に|連続挑戦")]
        [TestCase("取り消しました。次のプレイから反映されます", "取り消しました。|次の|プレイから|反映されます")]
        [TestCase("「段位を貼り付け」を開いて確認", "「段位を|貼り付け」を|開いて|確認")]
        [TestCase("曲間休憩（秒）", "曲間休憩|（秒）")]
        [TestCase("あと{1}ポイント", "あと|{1}ポイント")]
        [TestCase("アイコン・テーマ・動く背景", "アイコン・|テーマ・|動く背景")]
        [TestCase("<b>設定</b>を<color=#FFF>変更</color>", "<b>設定</b>を<color=#FFF>|変更</color>")]
        [TestCase("全曲でPERFECT率99%以上", "全曲でPERFECT率99%以上")]
        public void JapaneseIsMarkedBetweenPhrases(string text, string marked)
        {
            Assert.That(JapaneseLineBreaks.Mark(text), Is.EqualTo(marked.Replace("|", BREAK)));
        }

        [Test]
        public void OnlyTheJapaneseCatalogIsMarked()
        {
            const string TEXT = "设定后请重试";
            var files = new Dictionary<string, string>
            {
                ["ja"] = HEADER + "msgid \"" + TEXT + "\"\nmsgstr \"設定してから再試行してください\"\n",
                ["en"] = HEADER + "msgid \"" + TEXT + "\"\nmsgstr \"Set it, then try again\"\n",
                ["zh-Hant"] = HEADER + "msgid \"" + TEXT + "\"\nmsgstr \"設定後請重試\"\n",
            };

            Load("ja", files);
            Assert.That(L.T(TEXT), Is.EqualTo("設定してから" + BREAK + "再試行してください"));
            Assert.That(Punctuation.ListSeparator, Is.EqualTo("、" + BREAK));
            Assert.That(Punctuation.Sentences("一。", "二。"), Is.EqualTo("一。" + BREAK + "二。"));
            Load("zh-Hant", files);
            Assert.That(L.T(TEXT), Is.EqualTo("設定後請重試"));
            Assert.That(Punctuation.ListSeparator, Is.EqualTo("、"));
        }

        private static void Load(string code, Dictionary<string, string> files)
        {
            L.Load(Languages.Find(code), language => files.TryGetValue(language, out string text) ? text : null);
        }
    }
}
