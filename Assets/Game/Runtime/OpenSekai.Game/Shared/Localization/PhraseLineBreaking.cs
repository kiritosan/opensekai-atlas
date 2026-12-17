using System.Collections.Generic;
using TMPro;

namespace OpenSekai.Shared.Localization
{
    /// <summary>
    /// Makes TextMesh Pro wrap Japanese only at the phrase marks <see cref="JapaneseLineBreaks"/> puts in its
    /// translations. TMP breaks between two CJK characters unless the second may not start a line, so while
    /// Japanese is shown every kana and kanji joins that list; the marks, zero-width spaces, are breaks TMP
    /// always takes. Text with no marks (a chart title) still wraps character by character once a line has
    /// nowhere else to break, as before.
    /// </summary>
    internal static class PhraseLineBreaking
    {
        // The list the characters went into, and those added: the list's own (ー, 々) stay when they come out.
        private static HashSet<uint> _changed;
        private static readonly List<uint> _added = new();

        /// <summary>True while TMP's current list holds the kana and kanji.</summary>
        internal static bool IsOn => _changed != null && _changed == TMP_Settings.linebreakingRules.followingCharacters;

        internal static void Use(bool on)
        {
            HashSet<uint> following = TMP_Settings.linebreakingRules.followingCharacters;
            // TMP builds a new list when its rules are reloaded; the old one is put back and the new one changed.
            if (_changed != null && (!on || _changed != following))
            {
                foreach (uint c in _added) _changed.Remove(c);
                _added.Clear();
                _changed = null;
            }

            if (!on || _changed != null) return;
            _changed = following;
            for (int c = 0x3000; c <= 0xFAFF; c++)
            {
                if (JapaneseLineBreaks.IsPhraseCharacter((char)c) && following.Add((uint)c)) _added.Add((uint)c);
            }
        }
    }
}
