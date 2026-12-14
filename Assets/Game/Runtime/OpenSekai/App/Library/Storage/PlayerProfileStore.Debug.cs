using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Storage;

namespace OpenSekai.App.Library
{
    internal sealed class ProfileDebugGrants
    {
        [JsonConstructor]
        public ProfileDebugGrants(int? rankingTier = null, string[] medalIds = null)
        {
            RankingTier = rankingTier;
            MedalIds = medalIds ?? Array.Empty<string>();
        }

        public int? RankingTier { get; }
        public string[] MedalIds { get; }
        [JsonIgnore]
        internal long? RankingScore => RankingTier.HasValue ? RankingRules.TierStart(RankingTier.Value) : (long?)null;
    }

    public sealed partial class PlayerProfileStore
    {
        private string DebugProfilePath => Path.Combine(_root, "debug-profile.json");
        private ProfileDebugGrants _debugProfile;
        private ProfileDebugGrants DebugProfile => _debugProfile ??= File.Exists(DebugProfilePath)
            ? JsonConvert.DeserializeObject<ProfileDebugGrants>(File.ReadAllText(DebugProfilePath))
                ?? throw new InvalidDataException("无效的调试奖励。") // l10n-ignore: a debug file
            : new ProfileDebugGrants();

        private void SaveDebugProfile(ProfileDebugGrants next)
        {
            AtomicFile.WriteAllText(DebugProfilePath, JsonConvert.SerializeObject(next));
            _debugProfile = next;
            CancelPendingPreview();
        }

        // l10n-ignore-begin: debug codes for testers; their feedback is not part of the game
        /// <summary>Returns feedback for a recognized code, or null for an unknown code.</summary>
        public string RedeemDebugCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            string digest = ProfileDebugCodes.Digest(code);
            if (digest == ProfileDebugCodes.COINS)
            {
                GrantDebugCoins();
                return $"已增加 {DEBUG_COIN_GRANT:N0} 临时金币，商店刷新后清除";
            }
            int tier = Array.IndexOf(ProfileDebugCodes.Ranking, digest);
            if (tier >= 0)
            {
                RequireIdle();
                SaveDebugProfile(new ProfileDebugGrants(tier, DebugProfile.MedalIds));
                return $"临时 Ranking Score 已设为 {RankingRules.TierStart(tier):N0}";
            }
            if (digest == ProfileDebugCodes.ALL_MEDALS) return GrantAllDebugMedals();
            if (!ProfileDebugCodes.Medals.TryGetValue(digest, out string id)) return null;
            RequireIdle();
            var goal = AchievementGoals.Find(id);
            if (goal?.GivesMedal != true) return null;
            if (ReadMedals().Any(medal => medal.Key == Medal.AchievementKey(id))) return "已拥有「" + goal.MedalDisplayName + "」";
            SaveDebugProfile(new ProfileDebugGrants(DebugProfile.RankingTier, DebugProfile.MedalIds.Append(id).ToArray()));
            return "已发放临时奖牌「" + goal.MedalDisplayName + "」";
        }

        private string GrantAllDebugMedals()
        {
            RequireIdle();
            var owned = ReadMedals().Select(medal => medal.Key).ToHashSet(StringComparer.Ordinal);
            var missing = AchievementGoals.All
                .Where(goal => goal.GivesMedal && !owned.Contains(Medal.AchievementKey(goal.Id)))
                .Select(goal => goal.Id).ToArray();
            if (missing.Length == 0) return "已拥有全部成就奖牌";
            SaveDebugProfile(new ProfileDebugGrants(DebugProfile.RankingTier, DebugProfile.MedalIds.Concat(missing).ToArray()));
            return $"已发放 {missing.Length} 枚临时成就奖牌";
        }

        // l10n-ignore-end

        public void RefreshRanking()
        {
            RequireIdle();
            History.Reload();
            if (DebugProfile.RankingTier.HasValue)
                SaveDebugProfile(new ProfileDebugGrants(null, DebugProfile.MedalIds));
        }

        public void RefreshMedals()
        {
            RequireIdle();
            var dan = LoadDanArchive();
            var claims = LoadClaims();
            _cachedDan = dan;
            _cachedClaims = claims;
            if (DebugProfile.MedalIds.Length == 0) return;
            var adjusted = DanWithoutDebugSlots();
            if (dan != adjusted) WriteDan(adjusted);
            SaveDebugProfile(new ProfileDebugGrants(DebugProfile.RankingTier));
        }

        // The wearable slots are backed up, but a temporary medal belongs only to this device.
        private DanArchive DanWithoutDebugSlots()
        {
            var dan = ReadDanArchive();
            if (DebugProfile.MedalIds.Length == 0 || !dan.Worn.Any(Medal.IsAchievementKey)) return dan;
            var owned = WornMedals(dan, RewardAchievements);
            var adjusted = dan;
            for (int i = 0; i < owned.Length; i++)
            {
                if (owned[i] != null || !DebugProfile.MedalIds.Any(id => Medal.AchievementKey(id) == dan.Worn[i])) continue;
                if (adjusted == dan) adjusted = dan.Copy();
                adjusted.Worn[i] = null;
            }
            return adjusted;
        }

        internal long? DebugRankingScore => DebugProfile.RankingScore;
    }
}
