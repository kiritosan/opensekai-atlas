using System.Collections.Generic;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>How one medal reads on its plate: its text, what its band shows, color, frame, grade and ground.</summary>
    internal sealed class MedalLook
    {
        internal MedalLook(string label, string emblem, string mark, Color32 color, int tier, string grade, bool patterned,
            string art = null)
        {
            Label = label ?? string.Empty;
            Emblem = emblem;
            Mark = mark;
            Color = color;
            Tier = Mathf.Clamp(tier, MedalTiers.LOWEST, MedalTiers.SPECIAL);
            Grade = string.IsNullOrEmpty(grade) ? null : grade;
            Patterned = patterned;
            Art = art;
        }

        internal string Label { get; }

        /// <summary>The emblem in the band, one of <see cref="DanStyles.Emblems"/>; unused when <see cref="Mark"/> is set.</summary>
        internal string Emblem { get; }

        /// <summary>Short text in the band instead of an emblem (10K, FC, AP); null for an emblem.</summary>
        internal string Mark { get; }

        /// <summary>The achievement emblem in the band (<see cref="MedalEmblemArt"/>), or a special medal, whose whole plate is drawn its own way; null for neither.</summary>
        internal string Art { get; }

        internal Color32 Color { get; }

        internal int Tier { get; }

        /// <summary>One of <see cref="MedalGrades"/>; null for none.</summary>
        internal string Grade { get; }

        /// <summary>The 段位 pattern behind the text, which no other kind of medal has.</summary>
        internal bool Patterned { get; }

        internal static MedalLook Of(Medal medal) =>
            medal.Kind == MedalKind.Dan ? Of(medal.Dan) : Of(AchievementCopy.For(medal.Achievement));

        /// <summary>The worn medals of <paramref name="slots"/>, in order, without the empty slots.</summary>
        internal static IReadOnlyList<MedalLook> Of(IReadOnlyList<Medal> slots)
        {
            var looks = new List<MedalLook>();
            foreach (Medal medal in slots)
            {
                if (medal != null) looks.Add(Of(medal));
            }

            return looks;
        }

        /// <summary>
        /// A 段位 granted a special plate (<see cref="DanSpecialPlates"/>) wears it everywhere its plate shows.
        /// It keeps the course's tier: a drawing that keeps the tier's frame (<see cref="SpecialPlateArt.KeepsTierFrame"/>)
        /// gets one of the five designed frames, as the share text and the 段位奖励 name it, never a sixth (X-F6).
        /// </summary>
        internal static MedalLook Of(DanDefinition definition)
        {
            string special = DanSpecialPlates.FaceOf(definition);
            if (special != null && SpecialPlateArt.Has(special))
                return new MedalLook(definition.Label, definition.Emblem, null, DanStyles.ParseColor(definition.Color), definition.Tier,
                    definition.Grade, false, special);
            return new MedalLook(definition.Label, definition.Emblem, null, DanStyles.ParseColor(definition.Color), definition.Tier,
                definition.Grade, true);
        }

        internal static MedalLook Of(AchievementLook look) => new MedalLook(look.MedalName,
            "trophy", string.IsNullOrEmpty(look.Mark) ? null : look.Mark, look.Tint, look.MedalTier, look.Grade, false, look.Emblem);
    }

    /// <summary>The words around medals.</summary>
    internal static class MedalCopy
    {
        private static readonly string[] _tiers = { L.Mark("初阶"), L.Mark("进阶"), L.Mark("高阶"), L.Mark("星阶"), L.Mark("虹阶"), L.Mark("特殊") };
        private static readonly string[] _slots = { L.Mark("第一块"), L.Mark("第二块"), L.Mark("第三块"), L.Mark("第四块") };

        internal static string Tier(int tier) => L.T(_tiers[Mathf.Clamp(tier, 0, _tiers.Length - 1)]);

        /// <summary>The slot's name, for as many slots as <see cref="Medal.SLOTS"/> has.</summary>
        internal static string Slot(int slot) => slot >= 0 && slot < _slots.Length ? L.T(_slots[slot]) : L.T("第 {0} 块", slot + 1);

        /// <summary>"段位牌" or "成就奖牌" beside a medal in a list: only where it came from, not its tier or rarity.</summary>
        internal static string Describe(Medal medal) => medal.Kind == MedalKind.Dan ? L.T("段位牌") : L.T("成就奖牌");

        /// <summary>The medal's text with its grade, as a toast names it.</summary>
        internal static string Name(Medal medal)
        {
            if (medal.Kind == MedalKind.Achievement) return medal.Achievement.Goal.MedalDisplayName;
            MedalLook look = MedalLook.Of(medal);
            return look.Grade != null ? look.Label + " " + look.Grade : look.Label;
        }
    }
}
