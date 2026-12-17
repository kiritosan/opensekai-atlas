using System;
using System.Collections.Generic;
using System.Linq;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.Library
{
    public sealed partial class PlayerProfileStore
    {
        /// <summary>Every medal the player owns: passed 段位, newest saved first, then the ones unlocked achievements gave, by achievement id.</summary>
        public IReadOnlyList<Medal> ReadMedals() => Medals(ReadDanArchive(), RewardAchievements(), DebugProfile.MedalIds);

        /// <summary>
        /// Wears the medal in <paramref name="slot"/>; null leaves the slot empty. A medal of its
        /// family (<see cref="Medal.Family"/>; itself among them) worn in the other slot trades places
        /// with this slot's, so the two slots never hold one family twice.
        /// </summary>
        public void WearMedal(int slot, string key)
        {
            RequireIdle();
            if (slot < 0 || slot >= Medal.SLOTS) throw new ArgumentOutOfRangeException(nameof(slot));
            var owned = ReadMedals();
            Medal medal = key == null ? null
                : owned.FirstOrDefault(each => each.Key == key) ?? throw new InvalidOperationException(L.T("尚未取得该奖牌。"));
            var archive = ReadDanArchive().Copy();
            DropHiddenTwins(archive, owned);
            if (medal != null)
            {
                for (int other = 0; other < Medal.SLOTS; other++)
                {
                    if (other == slot || FamilyOf(archive.Worn[other], owned) != medal.Family) continue;
                    archive.Worn[other] = archive.Worn[slot];
                }
            }

            archive.Worn[slot] = key;
            WriteDan(archive);
        }

        /// <summary>
        /// Empties a slot whose medal is hidden behind an earlier one of its family (two worn before
        /// only one was allowed; see <see cref="WornMedals"/>), so changing the other slot never brings
        /// it back, and what is saved is what was shown.
        /// </summary>
        private static void DropHiddenTwins(DanArchive archive, IReadOnlyList<Medal> owned)
        {
            for (int i = 1; i < archive.Worn.Length; i++)
            {
                string family = FamilyOf(archive.Worn[i], owned);
                if (family != null && archive.Worn.Take(i).Any(earlier => FamilyOf(earlier, owned) == family)) archive.Worn[i] = null;
            }
        }

        /// <summary>The family of the worn <paramref name="key"/>; null for none, or a medal no longer owned.</summary>
        private static string FamilyOf(string key, IReadOnlyList<Medal> owned) =>
            key == null ? null : owned.FirstOrDefault(medal => medal.Key == key)?.Family;

        /// <summary>
        /// Wears the medal without naming a slot: in place of one of its family, else in the first
        /// free one, else in place of the last. Returns the slot it is worn in; one already worn stays
        /// where it is.
        /// </summary>
        public int WearMedal(string key)
        {
            RequireIdle();
            if (key == null) throw new ArgumentNullException(nameof(key));
            // A slot whose medal is gone (its record was deleted) counts as free.
            var worn = WornMedals(ReadDanArchive(), RewardAchievements, DebugProfile.MedalIds);
            int slot = Array.FindIndex(worn, medal => medal?.Key == key);
            if (slot >= 0) return slot;
            string family = ReadMedals().FirstOrDefault(medal => medal.Key == key)?.Family;
            slot = Array.FindIndex(worn, medal => medal != null && medal.Family == family);
            if (slot >= 0)
            {
                WearMedal(slot, key);
                return slot;
            }

            slot = Array.IndexOf(worn, null);
            if (slot < 0) slot = Medal.SLOTS - 1;
            WearMedal(slot, key);
            return slot;
        }

        /// <summary>Takes the medal off, wherever it is worn.</summary>
        public void RemoveMedal(string key)
        {
            RequireIdle();
            if (key == null) return;
            var archive = ReadDanArchive().Copy();
            if (Array.IndexOf(archive.Worn, key) < 0) return;
            DropHiddenTwins(archive, ReadMedals());
            archive.TakeOff(key);
            WriteDan(archive);
        }

        /// <summary>
        /// The medal in each slot, null where none is worn or the worn one is no longer owned. Of two
        /// of one family, worn before only one was allowed, the first slot's is shown.
        /// </summary>
        internal static Medal[] WornMedals(DanArchive archive, Func<IReadOnlyList<AchievementProgress>> achievements, string[] debugMedals = null)
        {
            // Achievements are only worked out for a player who wears one.
            var owned = Medals(archive, archive.Worn.Any(Medal.IsAchievementKey) ? achievements() : Array.Empty<AchievementProgress>(), debugMedals);
            var worn = archive.Worn.Select(key => key == null ? null : owned.FirstOrDefault(medal => medal.Key == key)).ToArray();
            for (int i = 1; i < worn.Length; i++)
            {
                if (worn[i] != null && worn.Take(i).Any(earlier => earlier?.Family == worn[i].Family)) worn[i] = null;
            }

            return worn;
        }

        /// <summary>Passed 段位 first, newest saved first; then the achievements' medals by achievement id.</summary>
        private static IReadOnlyList<Medal> Medals(DanArchive archive, IReadOnlyList<AchievementProgress> achievements, string[] debugMedals)
        {
            var earned = new HashSet<string>(archive.Earned(), StringComparer.Ordinal);
            var dans = archive.DecodeDefinitions().Values.Where(definition => earned.Contains(definition.Id)).Reverse().Select(Medal.Of);
            var rewards = achievements.Where(progress => progress.Goal.GivesMedal && progress.State == AchievementState.Unlocked)
                .Select(Medal.Of).ToList();
            if (debugMedals != null && debugMedals.Length > 0)
            {
                var keys = rewards.Select(medal => medal.Key).ToHashSet(StringComparer.Ordinal);
                foreach (string id in debugMedals)
                {
                    var goal = AchievementGoals.Find(id);
                    if (goal?.GivesMedal == true && keys.Add(Medal.AchievementKey(id)))
                        rewards.Add(Medal.Of(new AchievementProgress(goal)));
                }
            }
            return dans.Concat(rewards.OrderBy(medal => medal.Achievement.Id, StringComparer.Ordinal)).ToList();
        }
    }
}
