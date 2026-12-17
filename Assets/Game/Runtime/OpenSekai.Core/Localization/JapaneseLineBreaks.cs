using System.Text;

namespace OpenSekai.Shared.Localization
{
    /// <summary>
    /// Where Japanese may wrap. Text renderers break Japanese between any two characters (「くだ / さい。」); a
    /// Japanese reader expects whole phrases. <see cref="Mark"/> puts a zero-width space at each phrase boundary,
    /// and the renderer, told that kana and kanji may not start a line, wraps only there. The phrases come from
    /// the scripts alone, with no dictionary: a phrase ends after punctuation (、。！), before an opening bracket,
    /// and after its particle, a run of hiragana before the next kanji or katakana word; a closing bracket keeps
    /// the particle after it (「…」を). A single hiragana counts as
    /// a particle only if it is one (を, に, の…); otherwise it is okurigana inside a word (引き継ぐ, 取り消し).
    /// </summary>
    public static class JapaneseLineBreaks
    {
        /// <summary>The break mark: a zero-width space.</summary>
        public const char BREAK = '​';

        private const string PARTICLES = "をはがにのでともへや"; // l10n-ignore
        private const string OPENING = "「『（【〈《〔［｛｟〘〖〝"; // l10n-ignore
        private const string CLOSING = "」』）】〉》〕］｝｠〙〗〟"; // l10n-ignore
        private const string PUNCTUATION = "、。，．・：；？！…‥"; // l10n-ignore

        private enum Kind
        {
            Space,
            Hiragana,
            Katakana,
            Kanji,
            Opening,
            Closing,
            Punctuation,
            Placeholder,
            Other,
        }

        /// <summary>True for the languages whose text is marked: only Japanese.</summary>
        public static bool AppliesTo(LanguageInfo language) => language != null && language.Code == "ja";

        /// <summary>True for the kana and kanji that may not start a line once text is marked.</summary>
        public static bool IsPhraseCharacter(char c)
        {
            Kind kind = KindOf(c);
            return kind == Kind.Hiragana || kind == Kind.Katakana || kind == Kind.Kanji;
        }

        /// <summary>
        /// <paramref name="text"/> with a <see cref="BREAK"/> at each phrase boundary. Format placeholders and
        /// rich-text tags are kept whole; text without kana or kanji comes back as it is.
        /// </summary>
        public static string Mark(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            StringBuilder builder = null;
            Kind previous = Kind.Space;
            int hiraganaRun = 0;
            char lastHiragana = '\0';
            int i = 0;
            while (i < text.Length)
            {
                int length = UnitLength(text, i, out Kind kind);
                if (length == 0)
                {
                    // A tag: copied, and invisible to the phrase rules on either side of it.
                    int end = text.IndexOf('>', i);
                    builder?.Append(text, i, end - i + 1);
                    i = end + 1;
                    continue;
                }

                bool particle = hiraganaRun >= 2 || (hiraganaRun == 1 && PARTICLES.IndexOf(lastHiragana) >= 0);
                if (Boundary(previous, kind, particle))
                {
                    if (builder == null) builder = new StringBuilder(text, 0, i, text.Length + 8);
                    builder.Append(BREAK);
                }

                builder?.Append(text, i, length);
                if (kind == Kind.Hiragana)
                {
                    hiraganaRun = previous == Kind.Hiragana ? hiraganaRun + 1 : 1;
                    lastHiragana = text[i];
                }
                else
                {
                    hiraganaRun = 0;
                }

                previous = kind;
                i += length;
            }

            return builder == null ? text : builder.ToString();
        }

        private static bool Boundary(Kind previous, Kind next, bool afterParticle)
        {
            if (previous == Kind.Space || next == Kind.Space) return false;
            if (next == Kind.Closing || next == Kind.Punctuation || previous == Kind.Opening) return false;
            if (previous == Kind.Punctuation) return next != Kind.Other;
            if (next == Kind.Opening) return true;
            if (previous == Kind.Closing) return next == Kind.Kanji || next == Kind.Katakana;
            return previous == Kind.Hiragana && afterParticle
                && (next == Kind.Kanji || next == Kind.Katakana || next == Kind.Placeholder);
        }

        /// <summary>The length of the unit at <paramref name="i"/>: 0 for a rich-text tag.</summary>
        private static int UnitLength(string text, int i, out Kind kind)
        {
            char c = text[i];
            if (c == '<')
            {
                int end = text.IndexOf('>', i + 1);
                if (end > i + 1 && IsTag(text, i + 1, end))
                {
                    kind = Kind.Other;
                    return 0;
                }
            }

            if (c == '{' && i + 1 < text.Length && text[i + 1] != '{')
            {
                int end = text.IndexOf('}', i + 1);
                if (end > i + 1 && char.IsDigit(text[i + 1]))
                {
                    kind = Kind.Placeholder;
                    return end - i + 1;
                }
            }

            kind = KindOf(c);
            return char.IsHighSurrogate(c) && i + 1 < text.Length ? 2 : 1;
        }

        private static bool IsTag(string text, int start, int end)
        {
            // <b>, </color>, <color=#FFF>, <size=80%>: a name of letters, maybe after a slash.
            int i = text[start] == '/' ? start + 1 : start;
            if (i >= end || !IsAsciiLetter(text[i])) return false;
            while (i < end && (IsAsciiLetter(text[i]) || text[i] == '-')) i++;
            return i == end || text[i] == '=' || text[i] == ' ';
        }

        private static bool IsAsciiLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

        private static Kind KindOf(char c)
        {
            if (char.IsWhiteSpace(c) || c == BREAK) return Kind.Space;
            if (c >= 'ぁ' && c <= 'ゟ') return Kind.Hiragana;
            if (c == '・') return Kind.Punctuation;
            if ((c >= '゠' && c <= 'ヿ') || (c >= 'ㇰ' && c <= 'ㇿ') || (c >= 'ｦ' && c <= 'ﾟ'))
            {
                return Kind.Katakana;
            }

            if ((c >= '一' && c <= '鿿') || (c >= '㐀' && c <= '䶿') || (c >= '豈' && c <= '﫿')
                || c == '々' || c == '〆' || c == '〇' || c == '〻')
            {
                return Kind.Kanji;
            }

            if (OPENING.IndexOf(c) >= 0) return Kind.Opening;
            if (CLOSING.IndexOf(c) >= 0) return Kind.Closing;
            if (PUNCTUATION.IndexOf(c) >= 0) return Kind.Punctuation;
            return Kind.Other;
        }
    }
}
