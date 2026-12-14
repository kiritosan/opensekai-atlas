using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.App.UI;
using OpenSekai.Shared.Localization;

namespace OpenSekai.Tests.EditMode
{
    /// <summary>
    /// Achievement and shop names in an interface that is not Chinese: the goal and avatar tables, built before the
    /// language loads, are translated when they are read; a tiered title translates its name and keeps its tier; the
    /// achievement lines built once per language are built again after the language changes.
    /// </summary>
    public class AchievementShopLanguageTests
    {
        private const string ENGLISH_PO =
            "msgid \"\"\n" +
            "msgstr \"\"\n" +
            "\"Language: en\\n\"\n" +
            "\"Plural-Forms: nplurals=2; plural=(n != 1);\\n\"\n" +
            "\n" +
            "msgid \"再来一曲\"\n" +
            "msgstr \"Encore\"\n" +
            "\n" +
            "msgid \"通关 {1} 局，每首曲目至少 1 分钟\"\n" +
            "msgid_plural \"通关 {1} 局，每首曲目至少 1 分钟\"\n" +
            "msgstr[0] \"Clear {1} play of a minute or more\"\n" +
            "msgstr[1] \"Clear {1} plays of a minute or more\"\n" +
            "\n" +
            "msgid \"音符\"\n" +
            "msgstr \"Note\"\n" +
            "\n" +
            "msgid \"头像\"\n" +
            "msgstr \"Avatars\"\n";

        [SetUp]
        public void SetUp() => L.Load(Languages.Find(Languages.ENGLISH), code => code == Languages.ENGLISH ? ENGLISH_PO : null);

        [TearDown]
        public void TearDown() => L.Reset();

        [Test]
        public void TieredTitlesTranslateTheNameAndKeepTheTier()
        {
            Assert.That(AchievementGoals.Find("SET-02").Title, Is.EqualTo("Encore · 2"));
            AchievementGoal medal = AchievementGoals.Find("SET-03");
            Assert.That((medal.MedalName, medal.MedalDisplayName), Is.EqualTo(("Encore", "Encore I")));

            L.Reset();
            Assert.That(AchievementGoals.Find("SET-02").Title, Is.EqualTo("再来一曲 · 2"));
        }

        [Test]
        public void SeriesLinesAreBuiltAgainInTheNewLanguage()
        {
            AchievementGoal goal = AchievementGoals.Find("SET-02");
            Assert.That(AchievementSeriesCopy.For(goal).Goal, Is.EqualTo("Clear 10 plays of a minute or more"));

            L.Reset();
            AchievementLook chinese = AchievementSeriesCopy.For(goal);
            Assert.That((chinese.Title, chinese.Goal), Is.EqualTo(("再来一曲 · 2", "通关 10 局，每首曲目至少 1 分钟")),
                "the English line built a moment ago is not served after the language changes");
        }

        [Test]
        public void ShopNamesAreTranslatedWhenRead()
        {
            Assert.That(ShopCopy.Avatar("note").Title, Is.EqualTo("Note"));
            Assert.That(ShopCopy.Name(ShopCategory.Avatar), Is.EqualTo("Avatars"));

            L.Reset();
            Assert.That(ShopCopy.Avatar("note").Title, Is.EqualTo("音符"));
        }
    }
}
