using System;
using System.Linq;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Settings;
using Sekai;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal static class CompanionVoices
    {
        internal static string Subtitle(CompanionVoice clip) =>
            Subtitle(clip, LiveSettingsStore.Shared.Load().CompanionSubtitles, L.Language.Code);

        internal static string Subtitle(CompanionVoice clip, LiveSettingData.SubtitleMode mode, string language)
        {
            if (clip == null || mode == LiveSettingData.SubtitleMode.Off) return null;
            string preferred = mode switch
            {
                LiveSettingData.SubtitleMode.Chinese => clip.Caption,
                LiveSettingData.SubtitleMode.Japanese => clip.Ja,
                LiveSettingData.SubtitleMode.English => clip.En,
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(preferred)) return preferred;
            return Automatic(clip, language);
        }

        private static string Automatic(CompanionVoice clip, string language) => language switch
        {
            Languages.SOURCE or "zh-Hant" => Text(clip.Caption, clip.Ja, clip.En),
            "ja" => Text(clip.Ja, clip.En, clip.Caption),
            _ => Text(clip.En, clip.Caption, clip.Ja)
        };

        private static string Text(string first, string second, string third) =>
            !string.IsNullOrWhiteSpace(first) ? first : !string.IsNullOrWhiteSpace(second) ? second : third;

        internal static CompanionVoice PickLive(CompanionVoice[] clips, string cue, System.Random random, string exclude = null) =>
            cue == null ? null : Pick(clips, c => c.Cue == cue && c.Clip != exclude, random);

        internal static CompanionVoice PickEvent(CompanionVoice[] clips, int index, System.Random random, string previous = null)
        {
            bool Matches(CompanionVoice clip) => clip.Cue == null && clip.Events.Contains(index);
            return Pick(clips, c => Matches(c) && c.Clip != previous, random)
                ?? (previous == null ? null : Pick(clips, Matches, random));
        }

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
