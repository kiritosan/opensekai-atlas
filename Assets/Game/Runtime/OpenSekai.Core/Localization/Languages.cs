using System;
using System.Collections.Generic;

namespace OpenSekai.Shared.Localization
{
    /// <summary>How far the game stands behind a language.</summary>
    public enum LanguageTier
    {
        /// <summary>The language the interface is written in.</summary>
        Source,

        /// <summary>Fully translated, and every page checked in it.</summary>
        Full,

        /// <summary>Translated, but the pages are not checked in it.</summary>
        Partial,

        /// <summary>A made-up language for finding untranslated text and cramped layouts; development builds only.</summary>
        Pseudo,
    }

    /// <summary>One language the interface can be shown in.</summary>
    public sealed class LanguageInfo
    {
        internal LanguageInfo(string code, string nativeName, LanguageTier tier, string fallback, bool cjk, string sonolus,
            Func<long, int> plural, string pluralForms)
        {
            Code = code;
            NativeName = nativeName;
            Tier = tier;
            Fallback = fallback;
            IsCjk = cjk;
            SonolusCode = sonolus;
            _plural = plural;
            PluralFormsHeader = pluralForms;
        }

        private readonly Func<long, int> _plural;

        /// <summary>The BCP 47 tag; also the name of the PO file. Saved in settings, so never renamed.</summary>
        public string Code { get; }

        /// <summary>The language's name in itself, as the language list shows it.</summary>
        public string NativeName { get; }

        public LanguageTier Tier { get; }

        /// <summary>Where a missing entry is looked up next; null means the source text.</summary>
        public string Fallback { get; }

        /// <summary>
        /// True for the languages written in Chinese characters, kana or hangul. Their pages keep the English
        /// word over a title as decoration (<see cref="L.Eyebrow"/>); the others show a translated subtitle.
        /// </summary>
        public bool IsCjk { get; }

        /// <summary>The code the Sonolus servers know the language by.</summary>
        public string SonolusCode { get; }

        /// <summary>The <c>Plural-Forms</c> line its PO file carries, for translation tools.</summary>
        public string PluralFormsHeader { get; }

        /// <summary>Which plural form a count takes, as an index into an entry's forms.</summary>
        public int PluralIndex(long count) => _plural(count);
    }

    /// <summary>The languages the game knows, and how one is chosen for a player.</summary>
    public static class Languages
    {
        public const string SOURCE = "zh-Hans";
        public const string ENGLISH = "en";
        public const string PSEUDO = "pseudo";

        private const string ONE_FORM = "nplurals=1; plural=0;";
        private const string TWO_FORMS = "nplurals=2; plural=(n != 1);";
        private const string TWO_FORMS_ZERO_SINGULAR = "nplurals=2; plural=(n > 1);";
        private const string SLAVIC_FORMS =
            "nplurals=3; plural=(n%10==1 && n%100!=11 ? 0 : n%10>=2 && n%10<=4 && (n%100<10 || n%100>=20) ? 1 : 2);";

        private static readonly Func<long, int> _oneForm = n => 0;
        private static readonly Func<long, int> _twoForms = n => n == 1 ? 0 : 1;
        private static readonly Func<long, int> _twoFormsZeroSingular = n => n > 1 ? 1 : 0;
        private static readonly Func<long, int> _slavic = n =>
        {
            long abs = Math.Abs(n);
            long ten = abs % 10;
            long hundred = abs % 100;
            if (ten == 1 && hundred != 11) return 0;
            if (ten >= 2 && ten <= 4 && (hundred < 10 || hundred >= 20)) return 1;
            return 2;
        };

        private static readonly LanguageInfo[] _all =
        {
            new LanguageInfo(SOURCE, "简体中文", LanguageTier.Source, null, true, "zhs", _oneForm, ONE_FORM), // l10n-ignore: a language is listed by its own name
            new LanguageInfo(ENGLISH, "English", LanguageTier.Full, null, false, "en", _twoForms, TWO_FORMS),
            new LanguageInfo("ja", "日本語", LanguageTier.Full, ENGLISH, true, "ja", _oneForm, ONE_FORM), // l10n-ignore: a language is listed by its own name
            new LanguageInfo("zh-Hant", "繁體中文", LanguageTier.Partial, null, true, "zht", _oneForm, ONE_FORM), // l10n-ignore: a language is listed by its own name
            new LanguageInfo("ko", "한국어", LanguageTier.Partial, ENGLISH, true, "ko", _oneForm, ONE_FORM),
            new LanguageInfo("es", "Español", LanguageTier.Partial, ENGLISH, false, "es", _twoForms, TWO_FORMS),
            new LanguageInfo("pt-BR", "Português (Brasil)", LanguageTier.Partial, ENGLISH, false, "pt", _twoFormsZeroSingular, TWO_FORMS_ZERO_SINGULAR),
            new LanguageInfo("fr", "Français", LanguageTier.Partial, ENGLISH, false, "fr", _twoFormsZeroSingular, TWO_FORMS_ZERO_SINGULAR),
            new LanguageInfo("de", "Deutsch", LanguageTier.Partial, ENGLISH, false, "de", _twoForms, TWO_FORMS),
            new LanguageInfo("it", "Italiano", LanguageTier.Partial, ENGLISH, false, "it", _twoForms, TWO_FORMS),
            new LanguageInfo("ru", "Русский", LanguageTier.Partial, ENGLISH, false, "ru", _slavic, SLAVIC_FORMS),
            new LanguageInfo("id", "Bahasa Indonesia", LanguageTier.Partial, ENGLISH, false, "id", _oneForm, ONE_FORM),
            new LanguageInfo("vi", "Tiếng Việt", LanguageTier.Partial, ENGLISH, false, "vi", _oneForm, ONE_FORM),
            new LanguageInfo(PSEUDO, "Pseudo", LanguageTier.Pseudo, null, false, "en", _twoForms, TWO_FORMS),
        };

        // UnityEngine.SystemLanguage names (Core has no engine reference) to the language shown for them.
        private static readonly Dictionary<string, string> _systemLanguages = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Chinese"] = SOURCE,
            ["ChineseSimplified"] = SOURCE,
            ["ChineseTraditional"] = "zh-Hant",
            ["English"] = ENGLISH,
            ["Japanese"] = "ja",
            ["Korean"] = "ko",
            ["Spanish"] = "es",
            ["Portuguese"] = "pt-BR",
            ["French"] = "fr",
            ["German"] = "de",
            ["Italian"] = "it",
            ["Russian"] = "ru",
            ["Indonesian"] = "id",
            ["Vietnamese"] = "vi",
        };

        // The languages a player can pick. A language joins this list in the commit that finishes its
        // translation; until then a player whose system is in it sees English, or the source language.
        private static readonly string[] _shipped =
        {
            SOURCE, ENGLISH, "ja", "zh-Hant", "ko", "es", "pt-BR", "fr", "de", "it", "ru", "id", "vi",
        };

        private static readonly HashSet<string> _offered = new HashSet<string>(_shipped, StringComparer.Ordinal);

        /// <summary>Every language the game knows, the source first and the pseudo-language last.</summary>
        public static IReadOnlyList<LanguageInfo> All => _all;

        public static LanguageInfo Source => _all[0];

        public static LanguageInfo Find(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            foreach (LanguageInfo language in _all)
            {
                if (string.Equals(language.Code, code, StringComparison.Ordinal)) return language;
            }

            return null;
        }

        /// <summary>True for a language a player can pick, or that a system language can lead to.</summary>
        public static bool IsOffered(string code, bool development) =>
            code != null && (_offered.Contains(code) || (development && code == PSEUDO));

        /// <summary>The languages the list shows, in table order.</summary>
        public static List<LanguageInfo> Offered(bool development)
        {
            var offered = new List<LanguageInfo>();
            foreach (LanguageInfo language in _all)
            {
                if (IsOffered(language.Code, development)) offered.Add(language);
            }

            return offered;
        }

        /// <summary>The language a system language leads to, or null when the game has none for it.</summary>
        public static string FromSystemLanguage(string systemLanguageName) =>
            systemLanguageName != null && _systemLanguages.TryGetValue(systemLanguageName, out string code) ? code : null;

        /// <summary>
        /// The language to show: the saved choice if it is still offered, else the system's, else English, else
        /// the source language.
        /// </summary>
        /// <param name="saved">The player's choice; null means "follow the system".</param>
        /// <param name="systemLanguageName">The name of the system's <c>UnityEngine.SystemLanguage</c>.</param>
        /// <param name="development">True in the editor and in development builds, where the pseudo-language is offered.</param>
        public static LanguageInfo Resolve(string saved, string systemLanguageName, bool development)
        {
            if (IsOffered(saved, development)) return Find(saved);
            string system = FromSystemLanguage(systemLanguageName);
            if (IsOffered(system, development)) return Find(system);
            return IsOffered(ENGLISH, development) ? Find(ENGLISH) : Source;
        }

        /// <summary>Makes a language selectable or not, for tests; <see cref="ResetOffered"/> restores the shipped set.</summary>
        internal static void Offer(string code, bool offered)
        {
            if (Find(code) == null) throw new ArgumentException("Unknown language: " + code, nameof(code));
            if (offered) _offered.Add(code);
            else if (code != SOURCE) _offered.Remove(code);
        }

        /// <summary>Puts back the languages the game ships with, after a test changed them.</summary>
        internal static void ResetOffered()
        {
            _offered.Clear();
            _offered.UnionWith(_shipped);
        }
    }
}
