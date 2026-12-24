using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession
    {
        private enum Shelf { All, Favorites, Recent }
        private const int RECENT_LIMIT = 24;
        private const string RECENT_KEY = "dj.recent.";
        private Shelf _shelf;
        private int[] _visibleSongs;
        private RectTransform _selectionPanel;

        private static string FavoriteKey(SongPackageItem song) => "dj.favorite." + Id(song);

        internal static string[] RecentPlays(IEnumerable<string> previous, string current) =>
            new[] { current }.Concat(previous).Where(id => !string.IsNullOrEmpty(id))
                .Distinct(StringComparer.Ordinal).Take(RECENT_LIMIT).ToArray();

        private static IEnumerable<string> ReadRecent() =>
            Enumerable.Range(0, RECENT_LIMIT).Select(i => PlayerPrefs.GetString(RECENT_KEY + i));

        private static void RememberPlay(string current)
        {
            var recent = RecentPlays(ReadRecent(), current);
            for (int i = 0; i < recent.Length; i++) PlayerPrefs.SetString(RECENT_KEY + i, recent[i]);
        }

        internal static int[] RecentIndices(SongPackageItem[] songs, IEnumerable<string> recent)
        {
            var lookup = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < songs.Length; i++) lookup.TryAdd(Id(songs[i]), i);
            return recent.Where(lookup.ContainsKey).Distinct().Select(id => lookup[id]).ToArray();
        }

        // Packages have chart IDs, so only offer shortcuts between matching music credits.
        internal static int[] Variants(SongPackageItem[] songs, int selected)
        {
            var track = songs[selected].Entry.Manifest;
            if (string.IsNullOrWhiteSpace(track.title)) return new[] { selected };
            return Enumerable.Range(0, songs.Length).Where(i =>
            {
                var m = songs[i].Entry.Manifest;
                return m.title == track.title && m.composer == track.composer && m.singer == track.singer;
            }).OrderBy(i => songs[i].Entry.Manifest.playLevel)
              .ThenBy(i => songs[i].Entry.Manifest.musicDifficultyType, StringComparer.Ordinal).ToArray();
        }

        private void FilterLibrary(Shelf shelf)
        {
            _shelf = shelf;
            var all = Enumerable.Range(0, _songs.Length);
            _visibleSongs = shelf switch
            {
                Shelf.Favorites => all.Where(i => PlayerPrefs.HasKey(FavoriteKey(_songs[i]))).ToArray(),
                Shelf.Recent => RecentIndices(_songs, ReadRecent()),
                _ => all.ToArray()
            };
            _listPage = Math.Max(0, Array.IndexOf(_visibleSongs, _songIndex)) / LIST_ROWS;
        }

        private void BrowseSong(int index)
        {
            if (index == _songIndex) return;
            int previous = _songIndex;
            SelectSong(index);
            RespondToSelection();
            PreviewSong();
            int position = Array.IndexOf(_visibleSongs, index);
            if (position >= 0 && position / LIST_ROWS == _listPage)
            {
                HighlightRow(previous, false);
                HighlightRow(index, true);
                _selectionPanel.gameObject.SetActive(false);
                Destroy(_selectionPanel.gameObject);
                BuildSelection();
                return;
            }
            if (position < 0) FilterLibrary(Shelf.All);
            else _listPage = position / LIST_ROWS;
            RefreshLobby();
        }

        private void ToggleFavorite()
        {
            string key = FavoriteKey(_selected);
            if (PlayerPrefs.HasKey(key)) PlayerPrefs.DeleteKey(key);
            else PlayerPrefs.SetInt(key, 1);
            PlayerPrefs.Save();
            if (_shelf == Shelf.Favorites)
            {
                int page = _listPage;
                FilterLibrary(_shelf);
                _listPage = Math.Min(page, Math.Max(0, _visibleSongs.Length - 1) / LIST_ROWS);
            }
            RefreshLobby();
        }

        private void HighlightRow(int index, bool selected)
        {
            var panel = _lobby.Find("Song" + index);
            if (panel == null) return;
            panel.GetComponent<Image>().color = selected ? _violet : new Color32(36, 33, 52, 255);
            panel.Find("Trim").GetComponent<Image>().color = selected ? _rose : new Color32(105, 95, 132, 255);
        }

        private void BuildSelection()
        {
            _selectionPanel = LibraryUi.CreateRect("Selection", _lobby);
            LibraryUi.Stretch(_selectionPanel);
            _light = Color.clear;
            BuildRecords(_selectionPanel);
            var variants = Variants(_songs, _songIndex);
            string level = LibraryModel.DifficultyLabel(_selected) + "  " + LibraryModel.LevelLabel(_selected);
            if (variants.Length > 1)
            {
                int next = variants[(Array.IndexOf(variants, _songIndex) + 1) % variants.Length];
                MenuButton("Difficulty", level + "   >", () => BrowseSong(next), .26f, .47f, .176f, parent: _selectionPanel);
            }
            else Label(_selectionPanel, level, .26f, .47f, .436f, .555f, 24, _rose);
            MenuButton("2K", "2K", () => SetKeys(2), .444f, .47f, .074f, _keys == 2, parent: _selectionPanel);
            MenuButton("4K", "4K", () => SetKeys(4), .526f, .47f, .074f, _keys == 4, parent: _selectionPanel);
            bool favorite = PlayerPrefs.HasKey(FavoriteKey(_selected));
            MenuButton("Favorite", favorite ? L.T("已收藏") : L.T("收藏"), ToggleFavorite, .608f, .47f, .132f, favorite, parent: _selectionPanel);
        }

        private void SongList()
        {
            void Tab(Shelf shelf, string label, float x)
            {
                MenuButton(shelf.ToString(), label, () => { FilterLibrary(shelf); RefreshLobby(); },
                    x, .79f, .154f, shelf == _shelf);
            }
            Tab(Shelf.All, L.T("全部"), .26f);
            Tab(Shelf.Favorites, L.T("我的收藏"), .423f);
            Tab(Shelf.Recent, L.T("最近游玩"), .586f);
            BuildSelection();
            int pages = Math.Max(1, (_visibleSongs.Length + LIST_ROWS - 1) / LIST_ROWS);
            if (_visibleSongs.Length == 0)
                Label(_lobby, L.T("暂无记录"), .26f, .22f, .74f, .35f, 28, _muted);
            else BindRows(_recordLoad.Token).Forget();
            if (_listPage > 0) MenuButton("PrevPage", "<", () => { _listPage--; RefreshLobby(); }, .26f, .015f, .054f);
            Label(_lobby, $"{_listPage + 1} / {pages}", .315f, .015f, .395f, .10f, 23, _muted);
            if (_listPage + 1 < pages) MenuButton("NextPage", ">", () => { _listPage++; RefreshLobby(); }, .396f, .015f, .054f);
            MenuButton("Back", L.T("完成"), ReturnToLobby, .458f, .015f, .102f);
            MenuButton("Start", L.T("开始演奏"), () => Begin(false), .568f, .015f, .172f);
        }

        private async UniTask BindRows(CancellationToken token)
        {
            try
            {
                for (int row = 0; row < LIST_ROWS; row++)
                {
                    int position = _listPage * LIST_ROWS + row;
                    if (position >= _visibleSongs.Length) break;
                    int index = _visibleSongs[position];
                    var song = _songs[index];
                    string title = LibraryModel.BuildTitle(song);
                    await LibraryUi.AddGlyphsAsync(null, title, token);
                    token.ThrowIfCancellationRequested();
                    var panel = MenuButton("Song" + index, null, () => BrowseSong(index),
                        .26f, .375f - row * .088f, .48f, index == _songIndex, .081f);
                    var box = LibraryUi.CreateRect("Jacket", panel);
                    Area(box, .008f, .09f, .115f, .97f);
                    var jacket = LibraryUi.CreateImage("Cover", box, _ink);
                    jacket.raycastTarget = false;
                    var fit = jacket.gameObject.AddComponent<AspectRatioFitter>();
                    fit.aspectRatio = 1;
                    fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                    if (song.HasJacket) RowCover(song, jacket, token).Forget();
                    else Label(box, $"{index + 1:00}", 0, 0, 1, 1, 21, _muted);
                    Label(panel, title, .125f, .06f, .554f, 1, 25, Color.white, TextAlignmentOptions.Left);
                    Label(panel, "Lv. " + LibraryModel.LevelLabel(song), .56f, .06f, .69f, 1, 22, _rose);
                    string key = $"dj.v2.{_keys}.{song.ScoreKey}";
                    int best = PlayerPrefs.GetInt(key, -1);
                    string score = best < 0 ? "—" : $"{DjPortrait.Rank(best)}    {best:N0}";
                    Label(panel, score, .696f, .06f, .978f, 1, 23, Color.white, TextAlignmentOptions.Right);
                    await UniTask.NextFrame(cancellationToken: token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }

        private async UniTask RowCover(SongPackageItem song, Image image, CancellationToken token)
        {
            try
            {
                var art = await _covers.LoadAsync(song.Entry.JacketPath, song.LastWriteTime.Ticks, token);
                if (token.IsCancellationRequested || image == null || art.Sprite == null) return;
                image.sprite = art.Sprite;
                image.color = Color.white;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) { Debug.LogWarning($"DJ cover: {e.Message}"); }
        }
    }
}
