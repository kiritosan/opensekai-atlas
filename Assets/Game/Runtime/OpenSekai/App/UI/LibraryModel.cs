using System;
using System.Collections.Generic;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Packages;

namespace OpenSekai.App.UI
{
    internal enum LibrarySortKey
    {
        Title,
        Level,
        RecentlyPlayed,
        Imported,
        BestScore,
        Charter
    }

    internal enum LibrarySortDirection
    {
        Ascending,
        Descending
    }

    internal enum LibraryGroupKey
    {
        None,
        Difficulty,
        Level,
        Charter,
        Singer,
        ClearStatus,
        RankStatus,
        Collections
    }

    internal enum LibraryViewMode
    {
        List,
        Grid
    }

    /// <summary>One chip of the group bar: a group name and how many packages it holds.</summary>
    internal readonly struct LibraryGroup
    {
        internal LibraryGroup(string name, int count)
        {
            Name = name;
            Count = count;
        }

        internal string Name { get; }
        internal int Count { get; }
    }

    /// <summary>What the list shows after search, grouping and sorting.</summary>
    internal sealed class LibraryListing
    {
        internal LibraryListing(
            int totalCount, int matchCount, IReadOnlyList<LibraryGroup> groups, string selectedGroup,
            IReadOnlyList<SongPackageItem> items)
        {
            TotalCount = totalCount;
            MatchCount = matchCount;
            Groups = groups;
            SelectedGroup = selectedGroup;
            Items = items;
        }

        /// <summary>Packages in the library, before any filter.</summary>
        internal int TotalCount { get; }

        /// <summary>Packages that match the search text, across all groups.</summary>
        internal int MatchCount { get; }

        /// <summary>Groups in display order; empty when grouping is off.</summary>
        internal IReadOnlyList<LibraryGroup> Groups { get; }

        /// <summary>The group the list is narrowed to; null shows every group.</summary>
        internal string SelectedGroup { get; }

        internal IReadOnlyList<SongPackageItem> Items { get; }
    }

    /// <summary>
    /// Search, grouping and sorting of the library, with no Unity objects involved. The presenter
    /// owns one instance, changes its options from user input and asks it for a listing.
    /// </summary>
    internal sealed class LibraryModel
    {
        private const string UNKNOWN_DIFFICULTY = "未知";
        private const string UNSET_FIELD = "未填写";
        private const string LEVEL_LOW = "Lv 1–19";
        private const string LEVEL_MID = "Lv 20–29";
        private const string LEVEL_HIGH = "Lv 30+";
        private const string LEVEL_NONE = "未定级";
        internal const string BADGE_ALL_PERFECT = "AP";
        internal const string BADGE_FULL_COMBO = "FC";
        private const string CLEAR_ALL_PERFECT = "ALL PERFECT";
        private const string CLEAR_FULL_COMBO = "FULL COMBO";
        private const string CLEAR_CLEARED = "已通关";
        private const string CLEAR_FAILED = "未通关";
        private const string CLEAR_UNPLAYED = "未游玩";

        /// <summary>Stands in for everything about the 随机 entry.</summary>
        internal const string UNKNOWN = "???";

        /// <summary>
        /// The 随机 entry at the end of the library's list. It is no package (it has no entry): its details are
        /// all question marks, and starting it plays a song drawn from the list.
        /// </summary>
        internal static readonly SongPackageItem Random =
            new SongPackageItem(null, default, true, true, true, false, default);

        private static readonly string[] _difficultyOrder = { "EASY", "NORMAL", "HARD", "EXPERT", "MASTER", "APPEND" };
        private static readonly string[] _levelOrder = { LEVEL_LOW, LEVEL_MID, LEVEL_HIGH, LEVEL_NONE };
        private static readonly string[] _rankOrder = { ChartRankLookup.RANKED, ChartRankLookup.UNRANKED, ChartRankLookup.PENDING };
        private static readonly string[] _clearOrder =
        {
            CLEAR_ALL_PERFECT, CLEAR_FULL_COMBO, CLEAR_CLEARED, CLEAR_FAILED, CLEAR_UNPLAYED
        };

        private static readonly IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> _noHistory =
            new Dictionary<string, CustomMusicScorePlayHistorySummary>();

        internal static readonly IReadOnlyList<LibrarySortKey> SortKeys = new[]
        {
            LibrarySortKey.Title, LibrarySortKey.Level, LibrarySortKey.RecentlyPlayed,
            LibrarySortKey.Imported, LibrarySortKey.BestScore, LibrarySortKey.Charter
        };

        internal static readonly IReadOnlyList<LibraryGroupKey> GroupKeys = new[]
        {
            LibraryGroupKey.None, LibraryGroupKey.Difficulty, LibraryGroupKey.Level,
            LibraryGroupKey.Charter, LibraryGroupKey.Singer, LibraryGroupKey.ClearStatus, LibraryGroupKey.RankStatus, LibraryGroupKey.Collections
        };

        private readonly Dictionary<LibrarySortKey, LibrarySortDirection> _directions =
            new Dictionary<LibrarySortKey, LibrarySortDirection>();

        internal LibrarySortKey SortKey { get; set; } = LibrarySortKey.Title;

        /// <summary>The way the current key sorts. Every key keeps its own.</summary>
        internal LibrarySortDirection SortDirection
        {
            get => DirectionOf(SortKey);
            set => SetDirection(SortKey, value);
        }

        internal LibraryCollections Collections { get; set; } = new();
        internal LibraryGroupKey GroupKey { get; private set; } = LibraryGroupKey.None;

        /// <summary>Group the list is narrowed to; null shows every group.</summary>
        internal string SelectedGroup { get; set; }

        internal string SearchText { get; set; } = string.Empty;

        /// <summary>Switches the grouping and goes back to showing every group.</summary>
        internal void SetGroupKey(LibraryGroupKey key)
        {
            GroupKey = key;
            SelectedGroup = null;
        }

        internal LibrarySortDirection DirectionOf(LibrarySortKey key) =>
            _directions.TryGetValue(key, out LibrarySortDirection direction) ? direction : DefaultDirection(key);

        internal void SetDirection(LibrarySortKey key, LibrarySortDirection direction) => _directions[key] = direction;

        /// <summary>Names start at A; levels, scores and times start at the highest and the latest.</summary>
        private static LibrarySortDirection DefaultDirection(LibrarySortKey key) =>
            key == LibrarySortKey.Title || key == LibrarySortKey.Charter
                ? LibrarySortDirection.Ascending
                : LibrarySortDirection.Descending;

        internal static string Label(LibrarySortKey key)
        {
            switch (key)
            {
                case LibrarySortKey.Level: return "等级";
                case LibrarySortKey.RecentlyPlayed: return "最近游玩";
                case LibrarySortKey.Imported: return "导入时间";
                case LibrarySortKey.BestScore: return "最高分";
                case LibrarySortKey.Charter: return "谱面作者";
                default: return "标题";
            }
        }

        internal static string Label(LibraryGroupKey key)
        {
            switch (key)
            {
                case LibraryGroupKey.Difficulty: return "难度";
                case LibraryGroupKey.Level: return "等级";
                case LibraryGroupKey.Charter: return "谱面作者";
                case LibraryGroupKey.Singer: return "演唱";
                case LibraryGroupKey.ClearStatus: return "通关状态";
                case LibraryGroupKey.RankStatus: return "Ranked 状态";
                case LibraryGroupKey.Collections: return "收藏与歌单";
                default: return "不分组";
            }
        }

        internal LibraryListing Build(
            IReadOnlyList<SongPackageItem> items,
            IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history = null)
        {
            history = history ?? _noHistory;
            var matches = new List<SongPackageItem>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                if (MatchesSearch(items[i]))
                {
                    matches.Add(items[i]);
                }
            }

            IReadOnlyList<LibraryGroup> groups = GroupKey == LibraryGroupKey.Collections
                ? Collections.Groups(matches) : BuildGroups(matches, history);
            string selectedGroup = null;
            for (int i = 0; i < groups.Count; i++)
            {
                if (string.Equals(groups[i].Name, SelectedGroup, StringComparison.Ordinal))
                {
                    selectedGroup = SelectedGroup;
                    break;
                }
            }

            // A group that no longer exists (search narrowed, package deleted) falls back to "all".
            SelectedGroup = selectedGroup;

            var visible = new List<SongPackageItem>(matches.Count);
            for (int i = 0; i < matches.Count; i++)
            {
                if (selectedGroup == null || (GroupKey == LibraryGroupKey.Collections
                    ? Collections.Contains(selectedGroup, matches[i]) : GroupOf(matches[i], history) == selectedGroup))
                {
                    visible.Add(matches[i]);
                }
            }

            visible.Sort((a, b) => Compare(a, b, history));
            return new LibraryListing(items.Count, matches.Count, groups, selectedGroup, visible);
        }

        internal static bool IsRandom(SongPackageItem item) => ReferenceEquals(item, Random);

        internal static string BuildTitle(SongPackageItem item)
        {
            if (IsRandom(item))
            {
                return "随机";
            }

            SongPackageManifest manifest = item.Entry?.Manifest;
            if (manifest == null)
            {
                return "未命名曲包";
            }
            return string.IsNullOrWhiteSpace(manifest.title) ? (manifest.scoreTitle ?? "未命名曲包") : manifest.title;
        }

        /// <summary>Second line of a row: who sings and who charted, or what is missing.</summary>
        internal static string BuildMeta(SongPackageItem item)
        {
            if (IsRandom(item))
            {
                return UNKNOWN + " · 谱面作者 " + UNKNOWN;
            }

            if (!IsPlayable(item))
            {
                return item.StatusText + "，无法演奏";
            }

            SongPackageManifest manifest = item.Entry?.Manifest;
            string singer = manifest?.singer;
            string charter = manifest?.userName;
            if (string.IsNullOrWhiteSpace(singer) && string.IsNullOrWhiteSpace(charter))
            {
                return string.Empty;
            }
            if (string.IsNullOrWhiteSpace(charter))
            {
                return singer;
            }
            return string.IsNullOrWhiteSpace(singer) ? "谱面作者 " + charter : singer + " · 谱面作者 " + charter;
        }

        internal static bool IsPlayable(SongPackageItem item)
        {
            return item != null && item.HasManifest && item.HasScore && item.HasAudio;
        }

        internal static string DifficultyLabel(SongPackageItem item)
        {
            if (IsRandom(item))
            {
                return UNKNOWN;
            }

            string type = item.Entry?.Manifest?.musicDifficultyType;
            return string.IsNullOrWhiteSpace(type) ? UNKNOWN_DIFFICULTY : type.ToUpperInvariant();
        }

        internal static int PlayLevelOf(SongPackageItem item)
        {
            return item?.Entry?.Manifest != null ? item.Entry.Manifest.playLevel : 0;
        }

        /// <summary>The level as a cell shows it.</summary>
        internal static string LevelLabel(SongPackageItem item)
        {
            int level = PlayLevelOf(item);
            return IsRandom(item) ? "??" : level > 0 ? level.ToString() : "—";
        }

        /// <summary>Short clear badge for a cell: AP, FC or nothing.</summary>
        internal static string ClearBadge(CustomMusicScorePlayHistorySummary summary)
        {
            CustomMusicScorePlayHistoryRecord best = summary?.Best;
            if (best == null)
            {
                return string.Empty;
            }
            return best.IsAllPerfect ? BADGE_ALL_PERFECT : best.IsFullCombo ? BADGE_FULL_COMBO : string.Empty;
        }

        /// <summary>True when the local record says this copy plays Ranked; unverified charts are not.</summary>
        internal static bool IsRanked(SongPackageItem item) =>
            item != null && ChartRankLookup.CachedLabel(item) == ChartRankLookup.RANKED;

        internal static string ClearLabel(CustomMusicScorePlayHistorySummary summary)
        {
            CustomMusicScorePlayHistoryRecord best = summary?.Best;
            if (best == null)
            {
                return CLEAR_UNPLAYED;
            }
            if (best.IsAllPerfect)
            {
                return CLEAR_ALL_PERFECT;
            }
            if (best.IsFullCombo)
            {
                return CLEAR_FULL_COMBO;
            }
            return string.Equals(best.ClearType, "life_zero", StringComparison.Ordinal) ? CLEAR_FAILED : CLEAR_CLEARED;
        }

        internal static CustomMusicScorePlayHistorySummary SummaryOf(
            SongPackageItem item, IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history)
        {
            string key = item?.ScoreKey;
            if (history == null || string.IsNullOrEmpty(key))
            {
                return null;
            }
            // A copy of a chart another server also serves shares that chart's summary (SameChart); a history read
            // before the game learned so still keeps it under the score key.
            return history.TryGetValue(CustomMusicScorePlayHistoryStorage.SummaryKeyOf(key), out CustomMusicScorePlayHistorySummary summary)
                || history.TryGetValue(key, out summary) ? summary : null;
        }

        /// <summary>Whether <paramref name="summaryKey"/>, as <see cref="CustomMusicScorePlayHistoryStorage.Recorded"/> names it, is this package's.</summary>
        internal static bool HasSummaryKey(SongPackageItem item, string summaryKey) =>
            !string.IsNullOrEmpty(item?.ScoreKey) && (string.Equals(item.ScoreKey, summaryKey, StringComparison.Ordinal)
                || string.Equals(CustomMusicScorePlayHistoryStorage.SummaryKeyOf(item.ScoreKey), summaryKey, StringComparison.Ordinal));

        private bool MatchesSearch(SongPackageItem item)
        {
            string query = SearchText?.Trim();
            if (string.IsNullOrEmpty(query))
            {
                return true;
            }

            SongPackageManifest manifest = item.Entry?.Manifest;
            return Contains(BuildTitle(item), query)
                || Contains(manifest?.scoreTitle, query)
                || Contains(manifest?.singer, query)
                || Contains(manifest?.composer, query)
                || Contains(manifest?.userName, query);
        }

        private static bool Contains(string text, string query)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private IReadOnlyList<LibraryGroup> BuildGroups(
            List<SongPackageItem> items, IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history)
        {
            if (GroupKey == LibraryGroupKey.None)
            {
                return Array.Empty<LibraryGroup>();
            }

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < items.Count; i++)
            {
                string name = GroupOf(items[i], history);
                counts.TryGetValue(name, out int count);
                counts[name] = count + 1;
            }

            var names = new List<string>(counts.Keys);
            string[] order = FixedOrder();
            names.Sort((a, b) => CompareGroupNames(a, b, order));

            var groups = new List<LibraryGroup>(names.Count);
            for (int i = 0; i < names.Count; i++)
            {
                groups.Add(new LibraryGroup(names[i], counts[names[i]]));
            }
            return groups;
        }

        private string[] FixedOrder()
        {
            switch (GroupKey)
            {
                case LibraryGroupKey.Difficulty: return _difficultyOrder;
                case LibraryGroupKey.Level: return _levelOrder;
                case LibraryGroupKey.ClearStatus: return _clearOrder;
                case LibraryGroupKey.RankStatus: return _rankOrder;
                default: return Array.Empty<string>();
            }
        }

        /// <summary>Names with a fixed place come first in that order; the rest follow alphabetically, placeholders last.</summary>
        private static int CompareGroupNames(string a, string b, string[] order)
        {
            int rankA = Array.IndexOf(order, a);
            int rankB = Array.IndexOf(order, b);
            if (rankA >= 0 || rankB >= 0)
            {
                if (rankA < 0)
                {
                    return 1;
                }
                if (rankB < 0)
                {
                    return -1;
                }
                return rankA.CompareTo(rankB);
            }

            bool placeholderA = a == UNSET_FIELD || a == UNKNOWN_DIFFICULTY;
            bool placeholderB = b == UNSET_FIELD || b == UNKNOWN_DIFFICULTY;
            if (placeholderA != placeholderB)
            {
                return placeholderA ? 1 : -1;
            }
            return string.Compare(a, b, StringComparison.CurrentCulture);
        }

        private string GroupOf(
            SongPackageItem item, IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history)
        {
            SongPackageManifest manifest = item.Entry?.Manifest;
            switch (GroupKey)
            {
                case LibraryGroupKey.Difficulty:
                    return DifficultyLabel(item);
                case LibraryGroupKey.Level:
                    int level = PlayLevelOf(item);
                    return level <= 0 ? LEVEL_NONE : level < 20 ? LEVEL_LOW : level < 30 ? LEVEL_MID : LEVEL_HIGH;
                case LibraryGroupKey.Charter:
                    return string.IsNullOrWhiteSpace(manifest?.userName) ? UNSET_FIELD : manifest.userName.Trim();
                case LibraryGroupKey.Singer:
                    return string.IsNullOrWhiteSpace(manifest?.singer) ? UNSET_FIELD : manifest.singer.Trim();
                case LibraryGroupKey.ClearStatus:
                    return ClearLabel(SummaryOf(item, history));
                case LibraryGroupKey.RankStatus:
                    return ChartRankLookup.CachedLabel(item);
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// Packages without a value for the key (never played, no level, no charter) come last either way,
        /// and packages that tie on the key are in title order either way.
        /// </summary>
        private int Compare(
            SongPackageItem a, SongPackageItem b,
            IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history)
        {
            int pinned = Collections.Contains(LibraryCollections.PINNED, b).CompareTo(Collections.Contains(LibraryCollections.PINNED, a));
            if (pinned != 0) return pinned;
            bool hasA = HasSortValue(a, history);
            bool hasB = HasSortValue(b, history);
            if (hasA != hasB)
            {
                return hasA ? -1 : 1;
            }

            int result = 0;
            if (hasA)
            {
                result = SortDirection == LibrarySortDirection.Ascending
                    ? CompareAscending(a, b, history)
                    : CompareAscending(b, a, history);
            }

            return result != 0 ? result : CompareTitles(a, b);
        }

        private bool HasSortValue(
            SongPackageItem item, IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history)
        {
            switch (SortKey)
            {
                case LibrarySortKey.Level: return PlayLevelOf(item) > 0;
                case LibrarySortKey.RecentlyPlayed: return LastPlayedOf(item, history).Length > 0;
                case LibrarySortKey.BestScore: return BestScoreOf(item, history) >= 0;
                case LibrarySortKey.Charter: return CharterOf(item).Length > 0;
                default: return true;
            }
        }

        private int CompareAscending(
            SongPackageItem a, SongPackageItem b,
            IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history)
        {
            switch (SortKey)
            {
                case LibrarySortKey.Level:
                    return PlayLevelOf(a).CompareTo(PlayLevelOf(b));
                case LibrarySortKey.RecentlyPlayed:
                    return string.CompareOrdinal(LastPlayedOf(a, history), LastPlayedOf(b, history));
                case LibrarySortKey.Imported:
                    return a.ImportedAt.CompareTo(b.ImportedAt);
                case LibrarySortKey.BestScore:
                    return BestScoreOf(a, history).CompareTo(BestScoreOf(b, history));
                case LibrarySortKey.Charter:
                    return string.Compare(CharterOf(a), CharterOf(b), StringComparison.CurrentCulture);
                default:
                    return CompareTitles(a, b);
            }
        }

        private static int CompareTitles(SongPackageItem a, SongPackageItem b) =>
            string.Compare(BuildTitle(a), BuildTitle(b), StringComparison.CurrentCulture);

        private static string CharterOf(SongPackageItem item) => item.Entry?.Manifest?.userName?.Trim() ?? string.Empty;

        private static string LastPlayedOf(
            SongPackageItem item, IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history)
        {
            return SummaryOf(item, history)?.LastPlayedAtUtc ?? string.Empty;
        }

        private static int BestScoreOf(
            SongPackageItem item, IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history)
        {
            CustomMusicScorePlayHistoryRecord best = SummaryOf(item, history)?.Best;
            return best != null ? best.TotalScore : -1;
        }
    }
}
