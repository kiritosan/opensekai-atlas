using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Newtonsoft.Json;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Settings;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Storage;
using UnityEngine;

namespace OpenSekai.App.Library
{
    public sealed class HistoryPage
    {
        public int TotalCount { get; }
        public IReadOnlyList<CustomMusicScorePlayHistoryRecord> Records { get; }

        internal HistoryPage(int count, IReadOnlyList<CustomMusicScorePlayHistoryRecord> records)
        {
            TotalCount = count;
            Records = records;
        }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ProfileAppearance
    {
        [JsonProperty("nickname", Required = Required.Always)]
        public string Nickname { get; }
        [JsonProperty("avatarId", Required = Required.Always)]
        public string AvatarId { get; }

        [JsonConstructor]
        public ProfileAppearance(string nickname, string avatarId)
        {
            Nickname = Validate(nickname, nameof(nickname));
            AvatarId = Validate(avatarId, nameof(avatarId));
        }

        private static string Validate(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 128 || Array.Exists(value.ToCharArray(), char.IsControl))
                throw new ArgumentException("Invalid profile field.", field);
            return value.Trim();
        }
    }

    public sealed class PlayerProfileSnapshot
    {
        public long Coins { get; }
        public ProfileAppearance Appearance { get; }
        public Best30Snapshot Best30 { get; }
        public long RankingScore { get; }
        public int RankingTier => OpenSekai.Shared.Playback.RankingRules.Tier(RankingScore);
        public IReadOnlyList<string> EarnedDanIds { get; }

        /// <summary>The medal in each of the <see cref="Medal.SLOTS"/> slots, null where none is worn.</summary>
        public IReadOnlyList<Medal> WornMedals { get; }

        /// <param name="spending">What has been bought: an avatar sold in the 商店 and not bought is worn as the default.</param>
        internal PlayerProfileSnapshot(ProfileAppearance appearance, Best30Snapshot best30, DanArchive archive,
            Func<IReadOnlyList<AchievementProgress>> achievements, CoinSpending spending, long coins, ProfileDebugGrants debug)
        {
            Coins = coins;
            Appearance = PlayerProfileStore.OwnsAvatar(appearance.AvatarId, achievements, spending) ? appearance
                : new ProfileAppearance(appearance.Nickname, PlayerProfileStore.DEFAULT_AVATAR);
            Best30 = best30;
            RankingScore = debug.RankingScore ?? best30.Total;
            EarnedDanIds = new List<string>(archive.Earned()).AsReadOnly();
            WornMedals = Array.AsReadOnly(PlayerProfileStore.WornMedals(archive, achievements, debug.MedalIds));
        }

        public bool IsWorn(string medalKey)
        {
            foreach (var medal in WornMedals)
                if (medal != null && medal.Key == medalKey) return true;
            return false;
        }
    }

    /// <summary>Local player data. Call from the Unity main thread, including confirm and cancel.</summary>
    public sealed partial class PlayerProfileStore
    {
        private const string PROFILE_FILE = "profile.json";
        private static PlayerProfileStore _local;
        public static PlayerProfileStore Local
        {
            get
            {
                if (_local == null)
                {
                    _local = new PlayerProfileStore(SongPackageStorage.RootDirectory, LiveSettingsStore.Shared);
                    _local._legacyTraining = UnityEngine.Application.persistentDataPath;
                    OpenSekai.Shared.Playback.PracticeFiles.ActiveDirectory = () => Local.TrainingDirectory;
                    TrainingArchive.Migrate();
                }
                return _local;
            }
        }

        /// <summary>Whether <paramref name="history"/> is the local store's, without creating the store to find out.</summary>
        internal static bool IsLocalHistory(RankingHistory history) => history != null && _local != null && ReferenceEquals(history, _local.History);

        private readonly string _root;
        private readonly LiveSettingsStore _liveSettings;
        private string _directory;
        internal RankingHistory History { get; private set; }
        internal PlayHistorySummaryCache Summaries { get; private set; }
        private string HistoryPath => Path.Combine(_directory, SongPackageStorage.PLAY_HISTORY_FILE_NAME);
        private string ProfilePath => Path.Combine(_directory, PROFILE_FILE);
        private string Archives => Path.Combine(_root, "PlayerArchives");
        internal const string DEFAULT_AVATAR = "default";
        private static readonly ProfileAppearance _default = new("Player", DEFAULT_AVATAR);

        internal PlayerProfileStore(string root, LiveSettingsStore liveSettings = null)
        {
            _root = root;
            _legacyTraining = root;
            _liveSettings = liveSettings;
            _directory = SongPackageStorage.ActivePlayerDirectory(root);
            Summaries = new PlayHistorySummaryCache();
            History = new RankingHistory(HistoryPath, Summaries)
            {
                DanSource = ReadDanArchive, ClaimsSource = ReadClaims, PreloadSources = ReadSourcesAhead, SourcesStamp = AchievementSourcesStamp
            };
        }

        public PlayerProfileSnapshot Read()
        {
            long coins = ReadCoins();
            return new PlayerProfileSnapshot(ReadAppearance(), History.Read(), ReadDanArchive(), RewardAchievements, Spending, coins, DebugProfile);
        }

        /// <summary>
        /// Gets the profile ready on worker threads for an app about to show it: the play history and
        /// its achievement index are read ahead for this store to take (see <see cref="RankingHistory.Preload"/>),
        /// and a spare store reads the other files once and drops them, so that this store's first reads
        /// find the JSON readers set up and the files in the cache. The spare store only reads.
        /// </summary>
        internal void Preload()
        {
            History.Preload();
            string root = _root;
            Task.Run(() => WarmReaders(root));
        }

        /// <summary>For the history's preload, on its worker: what the achievement index is built from.</summary>
        private (DanArchive, AchievementClaims, string) ReadSourcesAhead()
        {
            // The stamp first: a write while these read makes the result look stale, never current.
            string stamp = AchievementSourcesStamp();
            return (LoadDanArchive(), LoadClaims(), stamp);
        }

        /// <summary>Length and write time of the 段位 and claim files the achievement index reads.</summary>
        private string AchievementSourcesStamp()
        {
            var dan = new FileInfo(DanPath);
            var claims = new FileInfo(ClaimsPath);
            return (dan.Exists ? dan.Length + ":" + dan.LastWriteTimeUtc.Ticks : "-") + "|"
                + (claims.Exists ? claims.Length + ":" + claims.LastWriteTimeUtc.Ticks : "-");
        }

        private static void WarmReaders(string root)
        {
            try
            {
                var spare = new PlayerProfileStore(root);
                spare.ReadAppearance();
                spare.LoadSpending();
            }
            catch (Exception)
            {
                // Only a warm-up: the reads that count report their own failures.
            }
        }
        public HistoryPage ReadHistory(int offset, int limit) => History.ReadPage(offset, limit);

        public void SetAppearance(string nickname, string avatarId)
        {
            RequireIdle();
            var appearance = new ProfileAppearance(nickname, avatarId);
            if (!OwnsAvatar(appearance.AvatarId))
                throw new InvalidOperationException(L.T("尚未取得该头像。"));
            AtomicFile.WriteAllText(ProfilePath, JsonConvert.SerializeObject(appearance));
            CancelPendingPreview();
        }

        private ProfileAppearance ReadAppearance() => File.Exists(ProfilePath)
            ? DecodeAppearance(File.ReadAllText(ProfilePath)) : _default;

        private static ProfileAppearance DecodeAppearance(string json) =>
            JsonConvert.DeserializeObject<ProfileAppearance>(json) ?? throw new InvalidDataException("Missing profile.");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => _local = null;
    }
}
