using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Localization;

namespace OpenSekai.Tests.EditMode
{
    /// <summary>
    /// The resource pack page's names in an interface that is not Chinese: the category table, built before
    /// the language loads, is translated when it is read; slot names put together from parts translate each
    /// part; the eyebrow shows a subtitle; lists take the language's separator.
    /// </summary>
    public class MaterialSlotCatalogLanguageTests
    {
        private const string ENGLISH_PO =
            "msgid \"\"\n" +
            "msgstr \"\"\n" +
            "\"Language: en\\n\"\n" +
            "\"Plural-Forms: nplurals=2; plural=(n != 1);\\n\"\n" +
            "\n" +
            "msgid \"音符皮肤\"\n" +
            "msgstr \"Note skin\"\n" +
            "\n" +
            "msgid \"样式 2\"\n" +
            "msgstr \"Style 2\"\n" +
            "\n" +
            "msgctxt \"eyebrow\"\n" +
            "msgid \"音符的样子\"\n" +
            "msgstr \"How notes look\"\n" +
            "\n" +
            "msgid \"斜划箭头\"\n" +
            "msgstr \"Diagonal flick arrow\"\n" +
            "\n" +
            "msgid \"{0} · 宽 {1}\"\n" +
            "msgstr \"{0} · width {1}\"\n" +
            "\n" +
            "msgid \"CRITICAL 方向箭头\"\n" +
            "msgstr \"CRITICAL flick arrows\"\n" +
            "\n" +
            "msgid \"分数\"\n" +
            "msgstr \"Score\"\n" +
            "\n" +
            "msgid \"数字\"\n" +
            "msgstr \"Digit\"\n" +
            "\n" +
            "msgid \"分数数字\"\n" +
            "msgstr \"Score digits\"\n" +
            "\n" +
            "msgid \"、\"\n" +
            "msgstr \", \"\n";

        [SetUp]
        public void SetUp() => L.Load(Languages.Find(Languages.ENGLISH), code => code == Languages.ENGLISH ? ENGLISH_PO : null);

        [TearDown]
        public void TearDown() => L.Reset();

        [Test]
        public void CategoriesAreTranslatedWhenRead()
        {
            MaterialSlotCatalog.CategoryInfo notes = MaterialSlotCatalog.Category(MaterialCategories.NOTES);
            Assert.That(notes.Title, Is.EqualTo("Note skin"));
            Assert.That(notes.Eyebrow, Is.EqualTo("How notes look"), "a language not written in Chinese characters shows the subtitle");
            Assert.That(MaterialSlotCatalog.BuiltinLabel(MaterialCategories.NOTES, 2), Is.EqualTo("Style 2"));

            L.Reset();
            notes = MaterialSlotCatalog.Category(MaterialCategories.NOTES);
            Assert.That((notes.Title, notes.Eyebrow), Is.EqualTo(("音符皮肤", "NOTE SKIN")));
        }

        [Test]
        public void SlotNamesTranslateEachPart()
        {
            MaterialSlotCatalog.SlotInfo arrow = MaterialSlotCatalog.Slot(MaterialCategories.NOTES, "notes.notes_flick_arrow_crtcl_03_diagonal");
            Assert.That((arrow.Name, arrow.Group), Is.EqualTo(("CRITICAL Diagonal flick arrow · width 3", "CRITICAL flick arrows")));

            MaterialSlotCatalog.SlotInfo digit = MaterialSlotCatalog.Slot(MaterialCategories.HUD, "hud.score.digit");
            Assert.That((digit.Name, digit.Group), Is.EqualTo(("Score Digit", "Score digits")));
        }

        [Test]
        public void ListsTakeTheLanguagesSeparator()
        {
            Assert.That(UiText.List(new[] { "Note skin", "Sounds" }), Is.EqualTo("Note skin, Sounds"));
            L.Reset();
            Assert.That(UiText.List(new[] { "音符皮肤", "音效" }), Is.EqualTo("音符皮肤、音效"));
        }
    }
}
