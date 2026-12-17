using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using OpenSekai.Infrastructure.Packages;

namespace OpenSekai.App.UI
{
    internal sealed class LibraryCollections
    {
        internal const string FAVORITES = "我的收藏"; // l10n-ignore: serialized built-in collection key
        internal const string PINNED = "置顶"; // l10n-ignore: serialized built-in collection key
        private readonly Dictionary<string, HashSet<string>> _lists;

        internal LibraryCollections(string json = null)
        {
            _lists = string.IsNullOrEmpty(json) ? new() :
                JsonConvert.DeserializeObject<Dictionary<string, HashSet<string>>>(json) ?? new();
            _lists[FAVORITES] = _lists.GetValueOrDefault(FAVORITES) ?? new();
            _lists[PINNED] = _lists.GetValueOrDefault(PINNED) ?? new();
        }

        internal string Serialize() => JsonConvert.SerializeObject(_lists);
        internal IEnumerable<string> Names => _lists.Keys.Where(IsCustom).OrderBy(name => name, StringComparer.Ordinal);
        private static bool IsCustom(string name) => name != FAVORITES && name != PINNED && name != "全部"; // l10n-ignore: reserved collection key

        internal static string Key(SongPackageItem song) => string.IsNullOrEmpty(song.ScoreKey)
            ? "folder:" + song.Entry.RootDirectory : song.ScoreKey;

        internal bool Create(string name, SongPackageItem song)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 20 || !IsCustom(name) ||
                name.Any(char.IsControl) || name.Contains('<') || name.Contains('>') || _lists.ContainsKey(name)) return false;
            _lists.Add(name, new HashSet<string> { Key(song) });
            return true;
        }

        internal void Delete(string name)
        {
            if (IsCustom(name)) _lists.Remove(name);
        }

        internal bool Contains(string name, SongPackageItem song) =>
            _lists.TryGetValue(name, out var set) && set != null && set.Contains(Key(song));

        internal void Toggle(string name, SongPackageItem song)
        {
            var key = Key(song);
            var set = _lists[name] ??= new();
            if (!set.Add(key)) set.Remove(key);
        }

        internal LibraryGroup[] Groups(List<SongPackageItem> items) =>
            new[] { FAVORITES, PINNED }.Concat(Names)
                .Select(name => new LibraryGroup(name, items.Count(item => Contains(name, item)))).ToArray();
    }

    // Retain the draw across Library -> Live -> Library. Sorting the same pool does not reset it.
    internal sealed class LibraryDraw
    {
        private HashSet<string> _pool = new();
        private readonly HashSet<string> _played = new();
        private string _last;

        private static string Package(SongPackageItem item) => item.Entry.RootDirectory;

        internal SongPackageItem Pick(List<SongPackageItem> items, Func<int, int> draw)
        {
            var keys = new HashSet<string>(items.Select(Package));
            if (!_pool.SetEquals(keys) || _played.Count == keys.Count) _played.Clear();
            _pool = keys;
            var remaining = items.FindAll(item => !_played.Contains(Package(item)));
            if (remaining.Count > 1 && _played.Count == 0)
                remaining.RemoveAll(item => Package(item) == _last);
            return remaining[draw(remaining.Count)];
        }

        internal void Accept(SongPackageItem item)
        {
            _last = Package(item);
            _played.Add(_last);
        }
    }
}
