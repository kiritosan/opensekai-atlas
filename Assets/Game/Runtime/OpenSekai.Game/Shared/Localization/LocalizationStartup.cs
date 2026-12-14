using TMPro;
using UnityEngine;

namespace OpenSekai.Shared.Localization
{
    /// <summary>
    /// Puts <see cref="L"/> into the player's language: the saved choice, else the system's. The translations
    /// are the PO files under Resources/Localization, one per language, named <c>&lt;code&gt;.po.txt</c>: Unity 6
    /// imports a plain <c>.po</c> with its own editor-localization importer, but a <c>.txt</c> as a TextAsset.
    /// </summary>
    public static class LocalizationStartup
    {
        private const string RESOURCE_FOLDER = "Localization/";

        private static bool _logging;

        /// <summary>True in the editor and in development builds, where the pseudo-language is offered.</summary>
        public static bool Development => Debug.isDebugBuild;

        /// <summary>
        /// Loads the language for <paramref name="savedLanguage"/> (null follows the system) unless it is the one
        /// in use already, and returns it.
        /// </summary>
        public static LanguageInfo Apply(string savedLanguage)
        {
            LanguageInfo language = IsPinned ? L.Language : Resolve(savedLanguage);
            Use(language);
            return language;
        }

        /// <summary>
        /// True while a tool holds the language (<see cref="Pin"/>): the saved choice is not applied over it.
        /// </summary>
        public static bool IsPinned { get; private set; }

        /// <summary>
        /// Puts the interface in <paramref name="code"/> for a tool (screenshots), whether or not the language
        /// is offered yet, and keeps it there until play mode ends. The player's choice is neither read nor changed.
        /// </summary>
        public static void Pin(string code)
        {
            LanguageInfo language = Languages.Find(code);
            if (language == null)
            {
                throw new System.ArgumentException("No language has the code " + code + ".", nameof(code));
            }

            IsPinned = true;
            Use(language);
        }

        /// <summary>Releases a <see cref="Pin"/>; the next <see cref="Apply"/> follows the saved choice again.</summary>
        internal static void Unpin() => IsPinned = false;

        private static void Use(LanguageInfo language)
        {
            if (!_logging)
            {
                _logging = true;
                L.Warned += message => Debug.LogWarning("[Localization] " + message);
            }

            if (language != L.Language) L.Load(language, Read);
            // Also when the language stays: an editor play session can start with the last one's fonts linked.
            LanguageFonts.Relink();
            // Korean breaks between words, as Latin text does; Japanese between phrases; Chinese between characters.
            TMP_Settings.useModernHangulLineBreakingRules = language.Code == "ko";
            PhraseLineBreaking.Use(JapaneseLineBreaks.AppliesTo(language));
        }

        /// <summary>The language <paramref name="savedLanguage"/> leads to on this device, without loading it.</summary>
        public static LanguageInfo Resolve(string savedLanguage) =>
            Languages.Resolve(savedLanguage, Application.systemLanguage.ToString(), Development);

        /// <summary><paramref name="language"/>'s translations from the shipped PO files, leaving the interface's as they are.</summary>
        public static L.Translation Translation(LanguageInfo language) => L.In(language, Read);

        private static string Read(string code)
        {
            TextAsset asset = Resources.Load<TextAsset>(RESOURCE_FOLDER + code + ".po");
            return asset != null ? asset.text : null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForPlayMode()
        {
            // Play mode can start without a domain reload; begin each run in the source language as a player would.
            L.Reset();
            PhraseLineBreaking.Use(false);
            IsPinned = false;
        }
    }
}
