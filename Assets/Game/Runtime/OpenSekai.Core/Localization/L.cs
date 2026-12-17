using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OpenSekai.Shared.Localization
{
    /// <summary>
    /// The interface's text in the player's language. Code is written with the Chinese text itself as the
    /// key (<c>L.T("删除这条记录")</c>), so a call reads as what it shows; the translations come from one PO
    /// file per language, loaded once by <see cref="Load"/>. See docs/plans/localization.md.
    /// </summary>
    /// <remarks>
    /// <para>A message missing from the language falls back along <see cref="LanguageInfo.Fallback"/> and
    /// finally to the source text, so an unfinished translation shows Chinese or English, never a key.</para>
    /// <para>Arguments are formatted with the invariant culture. A translation whose placeholders do not
    /// fit its arguments is reported through <see cref="Warned"/> and the source text is used instead.</para>
    /// <para>Look-ups are dictionary reads on a table that is replaced whole, never changed, so any thread
    /// may call in. Call while building a page or changing its state, not every frame.</para>
    /// </remarks>
    public static class L
    {
        /// <summary>The context every <see cref="Eyebrow"/> subtitle is kept under in the PO files.</summary>
        public const string EYEBROW_CONTEXT = "eyebrow";

        private const string PSEUDO_FILLER = "ŀōŗēmīpšũđāłȳ";

        internal sealed class State
        {
            internal State(LanguageInfo language, LanguageInfo[] chainLanguages, PoCatalog[] chain)
            {
                Language = language;
                ChainLanguages = chainLanguages;
                Chain = chain;
            }

            internal LanguageInfo Language { get; }

            internal LanguageInfo[] ChainLanguages { get; }

            internal PoCatalog[] Chain { get; }
        }

        private static volatile State _state = SourceState();

        /// <summary>A problem with a translation file or a translated message, for the log.</summary>
        public static event Action<string> Warned;

        /// <summary>The language the text is in now.</summary>
        public static LanguageInfo Language => _state.Language;

        /// <summary>
        /// Switches to <paramref name="language"/>. <paramref name="readPo"/> returns the PO text for a
        /// language code, or null when there is none; it is asked for the language and each one it falls back to.
        /// </summary>
        public static void Load(LanguageInfo language, Func<string, string> readPo) => _state = Build(language, readPo);

        /// <summary>
        /// <paramref name="language"/>'s translations, apart from the interface's, which stay as they are: for a
        /// line in the language the player is about to switch to. Reads and parses its files on every call.
        /// </summary>
        public static Translation In(LanguageInfo language, Func<string, string> readPo) => new Translation(Build(language, readPo));

        private static State Build(LanguageInfo language, Func<string, string> readPo)
        {
            if (language == null) throw new ArgumentNullException(nameof(language));
            if (readPo == null) throw new ArgumentNullException(nameof(readPo));

            var languages = new List<LanguageInfo>();
            var catalogs = new List<PoCatalog>();
            if (language.Tier != LanguageTier.Source && language.Tier != LanguageTier.Pseudo)
            {
                for (LanguageInfo next = language; next != null && languages.Count < 8; next = Languages.Find(next.Fallback))
                {
                    if (next.Tier == LanguageTier.Source) break;
                    string text = readPo(next.Code);
                    PoCatalog catalog = PoCatalog.Parse(text);
                    if (text == null) RaiseWarned("No translation file for " + next.Code + ".");
                    foreach (string error in catalog.Errors) RaiseWarned(next.Code + ".po " + error);
                    // Japanese wraps between phrases, which only the text itself can show (JapaneseLineBreaks).
                    if (JapaneseLineBreaks.AppliesTo(next)) catalog = catalog.Map(JapaneseLineBreaks.Mark);
                    languages.Add(next);
                    catalogs.Add(catalog);
                }
            }

            return new State(language, languages.ToArray(), catalogs.ToArray());
        }

        /// <summary>Back to the source language, as at start-up.</summary>
        public static void Reset() => _state = SourceState();

        public static string T(string text) => Find(_state, null, text, 1, text, out _);

        public static string T(string text, object arg0) => Format(text, T(text), new[] { arg0 });

        public static string T(string text, object arg0, object arg1) => Format(text, T(text), new[] { arg0, arg1 });

        public static string T(string text, params object[] args) => Format(text, T(text), args);

        /// <summary><see cref="T(string)"/> for a text that needs a different translation in <paramref name="context"/>.</summary>
        public static string TC(string context, string text) => Find(_state, context, text, 1, text, out _);

        public static string TC(string context, string text, params object[] args) => Format(text, TC(context, text), args);

        /// <summary>
        /// A message that depends on a count. <paramref name="count"/> is argument <c>{0}</c>, and
        /// <paramref name="args"/> follow it from <c>{1}</c>.
        /// </summary>
        public static string N(string singular, string plural, long count, params object[] args)
        {
            string source = count == 1 ? singular : plural;
            string format = Find(_state, null, singular, count, source, out _);
            var all = new object[1 + (args?.Length ?? 0)];
            all[0] = count;
            if (args != null) Array.Copy(args, 0, all, 1, args.Length);
            return Format(source, format, all);
        }

        /// <summary>
        /// The small line over a title. Languages written in Chinese characters, kana or hangul show the English
        /// <paramref name="word"/> as decoration; the others would only repeat their title in it, so they show
        /// a short subtitle instead: <paramref name="gloss"/>, translated under <see cref="EYEBROW_CONTEXT"/>.
        /// </summary>
        public static string Eyebrow(string word, string gloss)
        {
            State state = _state;
            if (state.Language.Tier == LanguageTier.Pseudo) return Pseudo(gloss);
            if (state.Language.IsCjk) return word;
            string subtitle = Find(state, EYEBROW_CONTEXT, gloss, 1, null, out bool found);
            return found ? subtitle : word;
        }

        /// <summary>One language's messages, looked up without switching the interface to it (<see cref="In"/>).</summary>
        public sealed class Translation
        {
            private readonly State _state;

            internal Translation(State state) => _state = state;

            public LanguageInfo Language => _state.Language;

            /// <summary><see cref="L.T(string, object[])"/> in <see cref="Language"/>.</summary>
            public string T(string text, params object[] args)
            {
                string format = Find(_state, null, text, 1, text, out _);
                return args == null || args.Length == 0 ? format : Format(text, format, args);
            }
        }

        /// <summary>English shown as it is in every language: a game term or a stamp, never translated.</summary>
        public static string Keep(string text) => text;

        /// <summary>
        /// Marks <paramref name="text"/> for extraction and returns it unchanged, for a table that is filled
        /// before the language is loaded (a static field). Translate it where it is shown, with
        /// <c>L.T(value)</c>.
        /// </summary>
        public static string Mark(string text) => text;

        private static string Find(State state, string context, string id, long count, string source, out bool found)
        {
            found = false;
            if (string.IsNullOrEmpty(id)) return source;
            if (state.Language.Tier == LanguageTier.Pseudo) return Pseudo(source);

            for (int i = 0; i < state.Chain.Length; i++)
            {
                if (state.Chain[i].TryGet(context, id, out string[] forms))
                {
                    found = true;
                    int index = forms.Length == 1 ? 0 : state.ChainLanguages[i].PluralIndex(count);
                    return forms[Math.Min(Math.Max(index, 0), forms.Length - 1)];
                }
            }

            return source;
        }

        private static string Format(string source, string format, object[] args)
        {
            try
            {
                return string.Format(CultureInfo.InvariantCulture, format, args);
            }
            catch (FormatException)
            {
                if (!ReferenceEquals(format, source))
                {
                    RaiseWarned("The " + _state.Language.Code + " translation of \"" + source + "\" does not fit its arguments.");
                    try
                    {
                        return string.Format(CultureInfo.InvariantCulture, source, args);
                    }
                    catch (FormatException)
                    {
                    }
                }

                RaiseWarned("\"" + source + "\" does not fit its arguments.");
                return source;
            }
        }

        /// <summary>
        /// The text bracketed and lengthened, so text that missed <see cref="T(string)"/> stands out bare and a
        /// label too small for a longer language shows it. Placeholders and rich-text tags are kept whole.
        /// </summary>
        internal static string Pseudo(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            int wide = 0;
            int narrow = 0;
            foreach (char c in text)
            {
                if (c >= '⺀') wide++;
                else if (!char.IsWhiteSpace(c)) narrow++;
            }

            // English runs about twice as wide as Chinese; other languages run some 40% longer than English.
            int padding = Math.Max(1, (int)Math.Ceiling(wide * 1.2 + narrow * 0.4));
            var builder = new StringBuilder(text.Length + padding + 3);
            builder.Append('[').Append(text).Append(' ');
            for (int i = 0; i < padding; i++) builder.Append(PSEUDO_FILLER[i % PSEUDO_FILLER.Length]);
            return builder.Append(']').ToString();
        }

        private static State SourceState() => new State(Languages.Source, Array.Empty<LanguageInfo>(), Array.Empty<PoCatalog>());

        private static void RaiseWarned(string message) => Warned?.Invoke(message);
    }
}
