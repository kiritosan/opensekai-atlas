using System.Collections.Generic;
using System.Linq;

namespace OpenSekai.Shared.Localization
{
    /// <summary>
    /// Punctuation the code puts between translated pieces, in the language's own style: full width with no
    /// spaces in Chinese and Japanese, Latin with spaces elsewhere. Kept out of the translation files, whose
    /// checks hold a translation to its source's leading and trailing spaces, so "、" could never become ", ".
    /// </summary>
    public static class Punctuation
    {
        private static bool Chinese => L.Language.Code is Languages.SOURCE or "zh-Hant";
        private static bool FullWidth => Chinese || Japanese;
        private static bool Japanese => L.Language.Code == "ja";

        // Japanese wraps only where a phrase may end (JapaneseLineBreaks), and a list item or sentence ends one.
        private static string Break => Japanese ? JapaneseLineBreaks.BREAK.ToString() : string.Empty;

        /// <summary>Between the items of a running list: "音符皮肤、音效", "Note skin, Sounds".</summary>
        public static string ListSeparator => FullWidth ? "、" + Break : ", ";

        /// <summary>Between clauses of one sentence: "新增 1 套段位，2 次挑战记录".</summary>
        public static string Comma => Chinese ? "，" : FullWidth ? "、" + Break : ", ";

        /// <summary>Before what a label introduces.</summary>
        public static string Colon => FullWidth ? "：" + Break : ": ";

        /// <summary>Opens a remark after a word, with the space Latin text needs before it.</summary>
        public static string OpenParenthesis => FullWidth ? "（" : " (";

        public static string CloseParenthesis => FullWidth ? "）" : ")";

        /// <summary>A remark after a word: "距离（米）", "Distance (m)".</summary>
        public static string Parenthesized(string text) => OpenParenthesis + text + CloseParenthesis;

        /// <summary>Between names that each come in their own quotes: 「A」「B」, "A", "B".</summary>
        public static string QuotedSeparator => FullWidth ? string.Empty : ", ";

        /// <summary>Sentences one after another, each already ending in its full stop. Empty ones are left out.</summary>
        public static string Sentences(params string[] sentences) => Sentences((IEnumerable<string>)sentences);

        public static string Sentences(IEnumerable<string> sentences) =>
            string.Join(FullWidth ? Break : " ", sentences.Where(s => !string.IsNullOrEmpty(s)));
    }
}
