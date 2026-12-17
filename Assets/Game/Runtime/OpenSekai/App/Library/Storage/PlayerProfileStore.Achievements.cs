using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Storage;

namespace OpenSekai.App.Library
{
    public sealed partial class PlayerProfileStore
    {
        internal const string ACHIEVEMENTS_FILE = "achievements.json";
        private string ClaimsPath => Path.Combine(_directory, ACHIEVEMENTS_FILE);
        private AchievementClaims _cachedClaims;
        internal DateTimeOffset? SampleClaimTime { get; set; }
        private AchievementClaims ReadClaims() => _cachedClaims ??= LoadClaims();
        private AchievementClaims LoadClaims() => File.Exists(ClaimsPath)
            ? DecodeOrSetAside(ClaimsPath, AchievementClaims.Decode) ?? new AchievementClaims() : new AchievementClaims();

        /// <summary>
        /// Decodes a profile file. One that no longer decodes (cut short by a power loss, or edited by hand) is
        /// renamed to <c>&lt;name&gt;.corrupt-&lt;time&gt;</c> and read as empty, instead of failing every play that
        /// follows: each settlement reads both 段位 and achievement files before it writes the history
        /// (code review 2026-12-02 I3). The renamed copy stays for a manual recovery.
        /// </summary>
        private static T DecodeOrSetAside<T>(string path, Func<string, T> decode) where T : class
        {
            try
            {
                return decode(File.ReadAllText(path));
            }
            catch (Exception error) when (error is JsonException or InvalidDataException or FormatException
                or ArgumentException or InvalidOperationException)
            {
                string aside = path + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
                UnityEngine.Debug.LogWarning($"[Profile] {Path.GetFileName(path)} could not be read and was set aside as {Path.GetFileName(aside)}: {error.Message}");
                try { File.Move(path, aside); }
                catch (Exception move) when (move is IOException or UnauthorizedAccessException)
                {
                    UnityEngine.Debug.LogWarning("[Profile] " + move.Message);
                }
                return null;
            }
        }

        /// <summary>Every goal with its progress, and which of the reached ones the player has unlocked.</summary>
        public IReadOnlyList<AchievementProgress> ReadAchievements()
        {
            var history = History;
            var claims = ReadClaims();
            long revision = history.AchievementRevision;
            if (_progress != null && _progressHistory == history && _progressRevision == revision && _progressClaims == claims)
                return _progress;

            _progress = claims.Apply(history);
            _progressHistory = history;
            _progressRevision = revision;
            _progressClaims = claims;
            return _progress;
        }

        private RankingHistory _progressHistory;
        private long _progressRevision;
        private AchievementClaims _progressClaims;
        private IReadOnlyList<AchievementProgress> _progress;

        /// <summary>
        /// Unlocks a reached goal, which hands over its medal and avatar. Levels are unlocked in
        /// order. One already unlocked stays as it is.
        /// </summary>
        public void UnlockAchievement(string id) => ClaimAchievement(id);

        public (bool NewlyClaimed, string MedalKey, string AvatarId) ClaimAchievement(string id)
        {
            RequireIdle();
            var series = AchievementSeries.Group(ReadAchievements()).FirstOrDefault(item => item.IndexOf(id) >= 0)
                ?? throw new InvalidOperationException(L.T("没有这项成就。"));
            int step = series.IndexOf(id);
            var state = series.Steps[step].State;
            if (state == AchievementState.Unlocked) return (false, null, null);
            if (step != series.UnlockedCount || state != AchievementState.Claimable)
                throw new InvalidOperationException(L.T("该成就还不能解锁。"));
            var goal = series.Steps[step].Goal;
            var avatar = goal.AvatarId != null && !OwnsAvatar(goal.AvatarId) ? goal.AvatarId : null;
            WriteClaims(ReadClaims().With(id, SampleClaimTime ?? DateTimeOffset.UtcNow));
            return (true, goal.GivesMedal ? Medal.AchievementKey(id) : null, avatar);
        }

        /// <summary>
        /// False for an avatar that an achievement gives and the player has not unlocked, and for one the
        /// 商店 sells (<see cref="ShopAvatars"/>) and the player has not bought.
        /// </summary>
        public bool OwnsAvatar(string avatarId) => OwnsAvatar(avatarId, RewardAchievements, Spending);

        internal static bool OwnsAvatar(string avatarId, Func<IReadOnlyList<AchievementProgress>> rewards, CoinSpending spending)
        {
            if (ShopAvatars.Sells(avatarId)) return spending.Bought(ShopAvatars.ItemId(avatarId));
            var goal = AchievementGoals.ForAvatar(avatarId);
            return goal == null || rewards().Any(item => item.Goal.AvatarId == avatarId && item.State == AchievementState.Unlocked);
        }

        internal bool OwnsAvatarFromRewards(string avatarId, IReadOnlyList<AchievementProgress> rewards) =>
            OwnsAvatar(avatarId, () => rewards, Spending);

        internal IReadOnlyList<AchievementProgress> RewardAchievements() => ReadClaims().Rewards(History);

        internal void RecordRetryStart(string id, string scoreKey, string sourceId, string source)
        {
            if (!AchievementClaims.RetryStart.IsValid(id, scoreKey, sourceId, source)) return;
            var start = new AchievementClaims.RetryStart { Time = DateTimeOffset.UtcNow, ScoreKey = scoreKey, SourceId = sourceId, Source = source };
            try
            {
                RequireIdle();
                var current = ReadClaims();
                var next = current.WithRetry(id, start);
                if (ReferenceEquals(current, next)) return;
                WriteClaims(next);
                History.AppendAchievement(new AchievementEvent { Time = start.Time, Id = id, SongNumber = -1, RetryKey = scoreKey });
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // The settled record also carries the start evidence if this write fails.
                UnityEngine.Debug.LogWarning("[Achievement] " + error.Message);
            }
        }

        private void WriteClaims(AchievementClaims claims)
        {
            AtomicFile.WriteAllText(ClaimsPath, JsonConvert.SerializeObject(claims));
            _cachedClaims = claims;
            CancelPendingPreview();
        }
    }
}
