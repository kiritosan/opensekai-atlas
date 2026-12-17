using System;
using System.Linq;
using OpenSekai.MaterialPacks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal static class CompanionVoices
    {
        internal static string Subtitle(CompanionVoice clip) => L.Language.Code switch
        {
            Languages.SOURCE or "zh-Hant" => clip.Caption,
            "ja" => clip.Ja ?? clip.En ?? clip.Caption,
            _ => clip.En ?? clip.Caption
        };

        internal static CompanionVoice PickLive(CompanionVoice[] clips, string cue, System.Random random, string exclude = null) =>
            cue == null ? null : Pick(clips, c => c.Cue == cue && c.Clip != exclude, random);

        internal static CompanionVoice PickEvent(CompanionVoice[] clips, int index, System.Random random) =>
            Pick(clips, c => c.Cue == null && c.Events.Contains(index), random);

        private static CompanionVoice Pick(CompanionVoice[] clips, Func<CompanionVoice, bool> eligible, System.Random random)
        {
            var matches = clips?.Where(eligible).ToArray();
            return matches is { Length: > 0 } ? matches[random.Next(matches.Length)] : null;
        }
    }

    internal sealed partial class HomeCompanionPanel
    {
        private static Button PanelButton(LibraryModal panel, string title, int x, int y, int width,
            Action click, int height = 46, int size = 19)
        {
            var button = LibraryWidgets.PillButton(title, panel.Body, title, () => click(), width, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, size);
            LibraryWidgets.Place((RectTransform)button.transform, Vector2.up, Vector2.up,
                new Vector2(x, -y), new Vector2(width, height));
            button.GetComponentInChildren<TextMeshProUGUI>().richText = false;
            return button;
        }
    }
}
