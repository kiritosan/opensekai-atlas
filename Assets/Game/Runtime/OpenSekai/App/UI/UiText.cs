using System.Collections.Generic;
using System.Linq;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    /// <summary>Punctuation that differs between languages, for text the pages put together.</summary>
    internal static class UiText
    {
        /// <summary>Items in a running list: "音符皮肤、音效" in Chinese, "Note skin, Sounds" in English.</summary>
        internal static string List(IEnumerable<string> items) => string.Join(Punctuation.ListSeparator, items);

        /// <summary>A name set off in quotes: 「万键之路」 in Chinese.</summary>
        // L10N: Sets off a name (an achievement, a preset, a song) within a line.
        internal static string Quoted(string name) => L.T("「{0}」", name);

        /// <summary>Several names, each in its own quotes: 「A」「B」 in Chinese, "A", "B" in English.</summary>
        internal static string QuotedList(IEnumerable<string> names) =>
            string.Join(Punctuation.QuotedSeparator, names.Select(Quoted));
    }
}
