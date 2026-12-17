using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.Shared.Localization;

namespace OpenSekai.Tests.EditMode
{
    /// <summary>
    /// The Ranking Score tier's line by language: a two-character name in Chinese, Japanese or Korean is
    /// filled out with its English; a translated name elsewhere is as long already and stands alone.
    /// </summary>
    public class RankingTiersLanguageTests
    {
        private const string ENGLISH_PO =
            "msgid \"\"\n" +
            "msgstr \"\"\n" +
            "\"Language: en\\n\"\n" +
            "\"Plural-Forms: nplurals=2; plural=(n != 1);\\n\"\n" +
            "\n" +
            "msgid \"星尘\"\n" +
            "msgstr \"Stardust\"\n";

        [TearDown]
        public void TearDown() => L.Reset();

        [Test]
        public void ChineseKeepsTheEnglishAfterTheName()
        {
            L.Reset();
            Assert.That(RankingTiers.Name(0), Is.EqualTo("星尘"));
            Assert.That(RankingTiers.Suffix(0), Is.EqualTo("STARDUST"));
            Assert.That(RankingTiers.Label(0), Is.EqualTo("星尘  STARDUST"));
        }

        [Test]
        public void EnglishShowsTheTranslatedNameAlone()
        {
            L.Load(Languages.Find(Languages.ENGLISH), code => code == Languages.ENGLISH ? ENGLISH_PO : null);
            Assert.That(RankingTiers.Name(0), Is.EqualTo("Stardust"));
            Assert.That(RankingTiers.Suffix(0), Is.Empty);
            Assert.That(RankingTiers.Label(0), Is.EqualTo("Stardust"));
            Assert.That(RankingTiers.LatinName(0), Is.EqualTo("STARDUST"), "files and objects keep the English name");
        }
    }
}
