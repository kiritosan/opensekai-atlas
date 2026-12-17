using System;
using NUnit.Framework;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    /// <summary>
    /// Sonolus text in an interface that is not Chinese: the standard keys come from the translation file,
    /// units pick their plural, punctuation is the language's own, the publishers' Chinese renderings
    /// step aside for their own words, and the server is asked for the interface's language.
    /// </summary>
    public class SonolusTextLanguageTests
    {
        private const string ENGLISH_PO =
            "msgid \"\"\n" +
            "msgstr \"\"\n" +
            "\"Language: en\\n\"\n" +
            "\"Plural-Forms: nplurals=2; plural=(n != 1);\\n\"\n" +
            "\n" +
            "msgid \"随机\"\n" +
            "msgstr \"Random\"\n" +
            "\n" +
            "msgid \"作者\"\n" +
            "msgstr \"Author\"\n" +
            "\n" +
            "msgid \"{1} 小时前\"\n" +
            "msgid_plural \"{1} 小时前\"\n" +
            "msgstr[0] \"{1} hour ago\"\n" +
            "msgstr[1] \"{1} hours ago\"\n" +
            "\n" +
            "msgid \"{1} 分钟前\"\n" +
            "msgid_plural \"{1} 分钟前\"\n" +
            "msgstr[0] \"{1} minute ago\"\n" +
            "msgstr[1] \"{1} minutes ago\"\n";

        private static readonly DateTimeOffset _now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000L);

        [SetUp]
        public void SetUp() => L.Load(Languages.Find(Languages.ENGLISH), code => code == Languages.ENGLISH ? ENGLISH_PO : null);

        [TearDown]
        public void TearDown() => L.Reset();

        private static string Render(string text, SonolusServerAddress server = null) => SonolusText.Localize(text, server, _now);

        [Test]
        public void StandardKeysAndPunctuationFollowTheInterfaceLanguage()
        {
            Assert.That(Render("#RANDOM"), Is.EqualTo("Random"));
            Assert.That(Render("#AUTHOR:#SEPARATOR_COLON:Kai"), Is.EqualTo("Author: Kai"));
            Assert.That(Render("#SURROUND_PARENTHESES:#MASTER"), Is.EqualTo(" (MASTER)"));
            Assert.That(Render("##LOCALIZE:{\"zhs\":\"连击\",\"en\":\"Combo\"}"), Is.EqualTo("Combo"), "the interface's language first");
            Assert.That(SonolusClient.Localization, Is.EqualTo("en"));
        }

        [Test]
        public void UnitsTakeThePluralTheirCountNeeds()
        {
            Assert.That(Render("##TIME_RELATIVE:" + (_now.ToUnixTimeMilliseconds() - 3_600_000L)), Is.EqualTo("1 hour ago"));
            Assert.That(Render("##TIME_RELATIVE:" + (_now.ToUnixTimeMilliseconds() - 3 * 3_600_000L)), Is.EqualTo("3 hours ago"));
            Assert.That(Render("#HOUR_PAST:5"), Is.EqualTo("5 hours ago"), "a unit key with its number");
            Assert.That(Render("2m ago", SonolusServerAddress.Parse("untitledcharts.com")), Is.EqualTo("2 minutes ago"));
        }

        [Test]
        public void PublishersKeepTheirOwnWordsOutsideChinese()
        {
            var untitledCharts = SonolusServerAddress.Parse("untitledcharts.com");
            Assert.That(Render("Dynamic Stages", untitledCharts), Is.EqualTo("Dynamic Stages"));
            Assert.That(Render("Staff Pick", untitledCharts), Is.EqualTo("Staff Pick"));
            L.Reset();
            Assert.That(Render("Staff Pick", untitledCharts), Is.EqualTo("精选"), "the Chinese rendering is for a Chinese interface");
        }
    }
}
