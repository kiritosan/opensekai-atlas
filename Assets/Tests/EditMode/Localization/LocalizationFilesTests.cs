using NUnit.Framework;
using OpenSekai.Shared.Localization;
using Sekai;
using UnityEngine;

namespace OpenSekai.Tests.EditMode.Localization
{
    /// <summary>
    /// The PO files shipped under Resources/Localization import as text, parse cleanly and carry the plural
    /// rule the language table uses; the loader and the legacy wording keys read through <see cref="L"/>.
    /// </summary>
    public class LocalizationFilesTests
    {
        [TearDown]
        public void TearDown()
        {
            L.Reset();
            Languages.ResetOffered();
        }

        [Test]
        public void EveryTranslatedLanguageHasAFileThatParsesCleanly()
        {
            foreach (LanguageInfo language in Languages.All)
            {
                if (language.Tier == LanguageTier.Source || language.Tier == LanguageTier.Pseudo) continue;
                var asset = Resources.Load<TextAsset>("Localization/" + language.Code + ".po");
                Assert.That(asset, Is.Not.Null, language.Code + ".po.txt did not import as a TextAsset");
                PoCatalog catalog = PoCatalog.Parse(asset.text);
                Assert.That(catalog.Errors, Is.Empty, language.Code);
                StringAssert.Contains("\"Plural-Forms: " + language.PluralFormsHeader + "\\n\"", asset.text, language.Code);
                StringAssert.Contains("\"Language: " + language.Code.Replace('-', '_') + "\\n\"", asset.text, language.Code);
            }
        }

        [Test]
        public void EveryShippedLanguageLoadsAndTranslatesTheInterface()
        {
            foreach (LanguageInfo language in Languages.Offered(false))
            {
                if (language.Tier == LanguageTier.Source) continue;
                Assert.That(LocalizationStartup.Apply(language.Code).Code, Is.EqualTo(language.Code));
                Assert.That(L.T("设置"), Is.Not.EqualTo("设置"), language.Code);
                string plural = L.N("需要 {0} 个数值", "需要 {0} 个数值", 3, 3);
                Assert.That(plural, Does.Contain("3").And.Not.EqualTo("需要 3 个数值"), language.Code);
            }
        }

        [Test]
        public void TheLoaderSwitchesToTheSavedLanguageWhenItIsOffered()
        {
            Assert.That(LocalizationStartup.Development, Is.True, "the editor counts as a development build");
            Assert.That(LocalizationStartup.Apply(Languages.PSEUDO).Code, Is.EqualTo(Languages.PSEUDO));
            Assert.That(L.T("设置"), Does.StartWith("[设置 "));

            Assert.That(LocalizationStartup.Apply("ja").Code, Is.EqualTo("ja"));
            Assert.That(L.T("设置"), Is.EqualTo("設定"));

            Assert.That(LocalizationStartup.Apply("ko").Code, Is.EqualTo("ko"));
            Assert.That(L.T("设置"), Is.EqualTo("설정"));

            // A language that is not offered is passed over for the system's, English or the source language.
            Languages.Offer("ko", false);
            Assert.That(LocalizationStartup.Apply("ko").Code, Is.Not.EqualTo("ko"));
        }

        [Test]
        public void LegacyWordingKeysReadThroughL()
        {
            Assert.That(WordingManager.Get("WORD_CANCEL"), Is.EqualTo("取消"));
            Assert.That(WordingManager.Get("MSG_PAUSE_LIVE_RETRY"), Is.EqualTo("要从头重新开始这一局吗？"));
            Assert.That(WordingManager.Get("WORD_INSTRUMENTLE_VERSION_NAMES"), Is.EqualTo("-"));
            Assert.That(WordingManager.Get("MSG_NOT_A_KEY"), Is.Empty);
            Assert.That(WordingManager.Get(null), Is.Empty);

            L.Load(Languages.Find(Languages.PSEUDO), _ => null);
            Assert.That(WordingManager.Get("WORD_CANCEL"), Does.StartWith("[取消 "));
        }
    }
}
