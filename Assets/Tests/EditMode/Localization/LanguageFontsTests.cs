using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.Shared.Localization;
using Sekai;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace OpenSekai.Tests.EditMode.Localization
{
    /// <summary>
    /// Per-language typesetting: the Japanese fonts in front of SC in a Japanese interface, the subset they draw
    /// from, line breaking for Japanese and Korean, shrinking text in fixed-width controls, and letter spacing.
    /// </summary>
    public class LanguageFontsTests
    {
        [TearDown]
        public void TearDown()
        {
            LocalizationStartup.Unpin();
            LocalizationStartup.Apply(Languages.SOURCE);
            L.Reset();
        }

        [Test]
        public void AJapaneseInterfacePutsTheJapaneseFormsInFrontOfSimplifiedChinese()
        {
            TMP_FontAsset medium = ResourceCatalog.MediumDynamicFont.Load();
            TMP_FontAsset bold = ResourceCatalog.BoldDynamicFont.Load();
            TMP_FontAsset japaneseMedium = ResourceCatalog.MediumJapaneseFont.Load();
            TMP_FontAsset japaneseBold = ResourceCatalog.BoldJapaneseFont.Load();
            Assert.That(japaneseMedium, Is.Not.Null);
            Assert.That(japaneseBold, Is.Not.Null);

            LocalizationStartup.Pin("ja");
            Assert.That(LocalizationStartup.Apply(Languages.SOURCE).Code, Is.EqualTo("ja"), "a pinned language outlasts the saved one");
            Assert.That(LanguageFonts.Dynamic(false), Is.SameAs(japaneseMedium));
            Assert.That(LanguageFonts.Dynamic(true), Is.SameAs(japaneseBold));
            Assert.That(japaneseMedium.fallbackFontAssetTable, Is.EqualTo(new[] { medium }));
            Assert.That(japaneseBold.fallbackFontAssetTable, Is.EqualTo(new[] { bold }));
            Assert.That(ResourceCatalog.MediumBaseFont.Load().fallbackFontAssetTable, Is.EqualTo(new[] { japaneseMedium }));
            Assert.That(ResourceCatalog.BoldBaseFont.Load().fallbackFontAssetTable, Is.EqualTo(new[] { japaneseBold }));

            LocalizationStartup.Unpin();
            LocalizationStartup.Apply(Languages.SOURCE);
            Assert.That(LanguageFonts.Dynamic(false), Is.SameAs(medium));
            Assert.That(ResourceCatalog.MediumBaseFont.Load().fallbackFontAssetTable, Is.EqualTo(new[] { medium }));
            Assert.That(ResourceCatalog.BoldBaseFont.Load().fallbackFontAssetTable, Is.EqualTo(new[] { bold }));
        }

        [Test]
        public void OtherLanguagesDrawWithSimplifiedChineseAlone()
        {
            foreach (string code in new[] { "en", "zh-Hant", "ko", "ru", Languages.PSEUDO })
            {
                LocalizationStartup.Pin(code);
                Assert.That(LanguageFonts.Dynamic(false), Is.SameAs(ResourceCatalog.MediumDynamicFont.Load()), code);
                Assert.That(LanguageFonts.Dynamic(true), Is.SameAs(ResourceCatalog.BoldDynamicFont.Load()), code);
            }
        }

        [Test]
        public void TheJapaneseFontsHoldJapaneseFormsOnlyAndMatchScMetrics()
        {
            foreach ((TMP_FontAsset japanese, TMP_FontAsset simplified) in new[]
                     {
                         (ResourceCatalog.MediumJapaneseFont.Load(), ResourceCatalog.MediumDynamicFont.Load()),
                         (ResourceCatalog.BoldJapaneseFont.Load(), ResourceCatalog.BoldDynamicFont.Load()),
                     })
            {
                Assert.That(japanese.atlasPopulationMode, Is.EqualTo(AtlasPopulationMode.Dynamic), japanese.name);
                Assert.That(japanese.sourceFontFile, Is.Not.Null, japanese.name);
                // The interface text is baked in (ResourceCatalogTests.TheShippedJapaneseFontsCarryTheInterfaceText);
                // song titles still add glyphs at run time, into the same SC-sized atlas.
                Assert.That(japanese.atlasWidth, Is.EqualTo(simplified.atlasWidth), japanese.name);
                Assert.That(japanese.atlasHeight, Is.EqualTo(simplified.atlasHeight), japanese.name);

                // One baseline and line height with SC, so a line mixing both does not jump.
                Assert.That(japanese.faceInfo.pointSize, Is.EqualTo(simplified.faceInfo.pointSize), japanese.name);
                Assert.That(japanese.faceInfo.lineHeight, Is.EqualTo(simplified.faceInfo.lineHeight), japanese.name);
                Assert.That(japanese.faceInfo.ascentLine, Is.EqualTo(simplified.faceInfo.ascentLine), japanese.name);
                Assert.That(japanese.faceInfo.descentLine, Is.EqualTo(simplified.faceInfo.descentLine), japanese.name);

                Assert.That(FontEngine.LoadFontFace(japanese.sourceFontFile), Is.EqualTo(FontEngineError.Success), japanese.name);
                foreach (char kept in "直骨角。、あアー々…〜ｱ")
                {
                    Assert.That(FontEngine.TryGetGlyphIndex(kept, out uint _), Is.True, japanese.name + " lacks " + kept);
                }

                // Latin is drawn alike in every region and stays with SC, whose atlas ships with it baked.
                foreach (char left in "Aa0 é")
                {
                    Assert.That(FontEngine.TryGetGlyphIndex(left, out uint _), Is.False, japanese.name + " holds " + left);
                }
            }
        }

        [Test]
        public void KoreanBreaksBetweenWordsAndTheOtherLanguagesBetweenCharacters()
        {
            LocalizationStartup.Pin("ko");
            Assert.That(TMP_Settings.useModernHangulLineBreakingRules, Is.True);
            LocalizationStartup.Pin("ja");
            Assert.That(TMP_Settings.useModernHangulLineBreakingRules, Is.False);
            LocalizationStartup.Pin("ko");
            LocalizationStartup.Unpin();
            LocalizationStartup.Apply(Languages.SOURCE);
            Assert.That(TMP_Settings.useModernHangulLineBreakingRules, Is.False);
        }

        [Test]
        public void JapaneseWrapsOnlyBetweenPhrases()
        {
            const string SENTENCE = "ライフを引き継いで複数の曲に連続挑戦します。最後の曲を終えた時点でライフが残っていれば合格です。";
            var root = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            try
            {
                LocalizationStartup.Pin("ja");
                TextMeshProUGUI label = LibraryWidgets.Label("Note", root.transform, JapaneseLineBreaks.Mark(SENTENCE), 24f, Color.white);
                label.textWrappingMode = TextWrappingModes.Normal;
                label.rectTransform.sizeDelta = new Vector2(230f, 600f);
                label.ForceMeshUpdate(true, true);

                TMP_TextInfo info = label.textInfo;
                Assert.That(info.lineCount, Is.GreaterThanOrEqualTo(4), "the label is narrow enough to wrap");
                for (int line = 1; line < info.lineCount; line++)
                {
                    int index = info.characterInfo[info.lineInfo[line].firstCharacterIndex].index;
                    // The mark ends the line before or starts this one.
                    bool atMark = label.text[index] == JapaneseLineBreaks.BREAK || label.text[index - 1] == JapaneseLineBreaks.BREAK;
                    Assert.That(atMark, Is.True, "line " + line + " starts inside a phrase: " + label.text.Substring(index));
                }

                LocalizationStartup.Pin("zh-Hant");
                Assert.That(TMP_Settings.linebreakingRules.followingCharacters.Contains('曲'), Is.False, "Chinese breaks anywhere");
                Assert.That(TMP_Settings.linebreakingRules.followingCharacters.Contains('ー'), Is.True, "the list's own marks stay");
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void JapaneseClosingMarksNeverStartALine()
        {
            TMP_Settings.LoadLinebreakingRules();
            var following = TMP_Settings.linebreakingRules.followingCharacters;
            foreach (char mark in "。、ーっャ」）！？・ゝゞヽヾ々…‥〜")
            {
                Assert.That(following.Contains(mark), Is.True, mark + " may start a line");
            }

            var leading = TMP_Settings.linebreakingRules.leadingCharacters;
            foreach (char mark in "「『（【〔")
            {
                Assert.That(leading.Contains(mark), Is.True, mark + " may end a line");
            }
        }

        [Test]
        public void AFixedWidthButtonShrinksALongLabelBeforeCuttingIt()
        {
            var root = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            try
            {
                Button button = LibraryWidgets.PillButton("Button", root.transform, "设置", null, 160f, 54f,
                    LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 24f);
                TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>();
                Assert.That(label.enableAutoSizing, Is.True);
                Assert.That(label.fontSizeMax, Is.EqualTo(24f));
                Assert.That(label.fontSizeMin, Is.EqualTo(18f));
                Assert.That(label.overflowMode, Is.EqualTo(TextOverflowModes.Ellipsis));

                label.ForceMeshUpdate(true, true);
                Assert.That(label.fontSize, Is.EqualTo(24f), "text that fits keeps its size");

                label.text = "Synchronisierung";
                label.ForceMeshUpdate(true, true);
                Assert.That(label.fontSize, Is.LessThan(24f).And.AtLeast(18f));

                LibraryUi.SetFontSize(label, 28f);
                Assert.That((label.fontSizeMax, label.fontSizeMin), Is.EqualTo((28f, 21f)));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void ProseSpacingIsKeptInCjkLanguagesAndDroppedInOthers()
        {
            var root = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            try
            {
                TextMeshProUGUI label = LibraryWidgets.Label("Tagline", root.transform, "开源下落式音游播放器", 24f, Color.white);
                LibraryUi.SetTextSpacing(label, 24f);
                Assert.That(label.characterSpacing, Is.EqualTo(24f));

                LocalizationStartup.Pin("ja");
                LibraryUi.SetTextSpacing(label, 24f);
                Assert.That(label.characterSpacing, Is.EqualTo(24f));

                LocalizationStartup.Pin("en");
                LibraryUi.SetTextSpacing(label, 24f);
                Assert.That(label.characterSpacing, Is.Zero);

                // Spaced capitals keep their spacing in every language.
                LibraryUi.SetLetterSpacing(label, 30f);
                Assert.That(label.characterSpacing, Is.EqualTo(30f));
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
