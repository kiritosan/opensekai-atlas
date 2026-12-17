using System.Collections.Generic;
using Sekai;
using TMPro;

namespace OpenSekai.Shared.Localization
{
    /// <summary>
    /// Which font draws CJK text in the current language. Every interface draws with Source Han Sans SC;
    /// a Japanese one puts the Japanese subset in front of it, so kanji and full-width punctuation take
    /// their Japanese forms. The subset holds no Latin (Tools/subset-ui-font.ps1), which keeps resolving
    /// to the SC atlas and its baked glyphs, and characters outside JIS X 0208 fall back to SC as well.
    /// Other languages leave the Japanese fonts unloaded: SC covers every character they draw.
    /// </summary>
    public static class LanguageFonts
    {
        /// <summary>True when <paramref name="language"/> wants Japanese glyph forms.</summary>
        public static bool UsesJapaneseForms(LanguageInfo language) => language != null && language.Code == "ja";

        /// <summary>
        /// The dynamic font labels of <paramref name="bold"/> weight draw CJK text with in the current
        /// language: the Japanese one (falling back to SC) in Japanese, SC otherwise.
        /// </summary>
        public static TMP_FontAsset Dynamic(bool bold)
        {
            TMP_FontAsset simplified = (bold ? ResourceCatalog.BoldDynamicFont : ResourceCatalog.MediumDynamicFont).Load();
            if (!UsesJapaneseForms(L.Language))
            {
                return simplified;
            }

            TMP_FontAsset japanese = (bold ? ResourceCatalog.BoldJapaneseFont : ResourceCatalog.MediumJapaneseFont).Load();
            if (japanese == null)
            {
                return simplified;
            }

            LinkFallback(japanese, simplified);
            return japanese;
        }

        /// <summary>
        /// Points the two empty base fonts the prefabs use at the current language's dynamic fonts. Called
        /// when a language is loaded; <see cref="FontAssetManager"/> does the same when it sets up.
        /// </summary>
        public static void Relink()
        {
            LinkFallback(ResourceCatalog.BoldBaseFont.Load(), Dynamic(true));
            LinkFallback(ResourceCatalog.MediumBaseFont.Load(), Dynamic(false));
        }

        /// <summary>Makes <paramref name="fallback"/> the only fallback of <paramref name="font"/>.</summary>
        public static void LinkFallback(TMP_FontAsset font, TMP_FontAsset fallback)
        {
            if (font == null || fallback == null || font == fallback)
            {
                return;
            }

            List<TMP_FontAsset> table = font.fallbackFontAssetTable ??= new List<TMP_FontAsset>();
            if (table.Count == 1 && table[0] == fallback)
            {
                return;
            }

            table.Clear();
            table.Add(fallback);
        }
    }
}
