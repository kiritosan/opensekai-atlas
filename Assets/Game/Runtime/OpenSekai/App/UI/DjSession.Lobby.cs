using System;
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
        private const int LIST_ROWS = 6;
        private LibraryPreview _preview;
        private RectTransform _lobby;
        private bool _settingsOpen;
        private bool _listOpen;
        private int _listPage;
        private bool HasNextSong => _radio ? _index + 1 < _daily.Length : _songs.Length > 1;

        internal static SongPackageItem InitialSong(SongPackageItem[] songs, SongPackageItem selected, string last)
        {
            if (!string.IsNullOrEmpty(last))
            {
                var remembered = Array.Find(songs, song => Id(song) == last);
                if (remembered != null) return remembered;
            }
            return Playable(selected) ? Array.Find(songs, song => Id(song) == Id(selected)) : null;
        }

        private void SetKeys(int keys)
        {
            _keys = keys;
            PlayerPrefs.SetInt("dj.keys", keys);
            PlayerPrefs.Save();
            RefreshLobby();
        }

        private void PreviewSong() => _preview.Select(_radio ? _daily[0] : _selected);

        private void SelectSong(int index)
        {
            _songIndex = index;
            _selected = _songs[index];
        }

        private void Choose(int index)
        {
            SelectSong(index);
            _portrait?.Pose("body_uphand");
            _partner?.Pose("body_happy");
            PreviewSong();
            ReturnToLobby();
        }

        private void ChangeMode(bool radio)
        {
            if (_radio == radio) return;
            _radio = radio;
            _portrait?.Pose(radio ? "body_happy" : "body_uphand");
            _partner?.Pose(radio ? "body_uphand" : "body_happy");
            PreviewSong();
            RefreshLobby();
        }

        private void ReturnToLobby()
        {
            _settingsOpen = _listOpen = false;
            RefreshLobby();
        }

        private void OpenList()
        {
            _listPage = Math.Max(0, _songIndex) / LIST_ROWS;
            _listOpen = true;
            RefreshLobby();
        }

        // Keep the two live rigs, their animation clocks and the preview voice across selections.
        private void RefreshLobby()
        {
            if (_lobby != null)
            {
                _lobby.gameObject.SetActive(false);
                Destroy(_lobby.gameObject);
            }
            _lobby = LibraryUi.CreateRect("Lobby", _page);
            LibraryUi.Stretch(_lobby);
            _vinyl.transform.parent.gameObject.SetActive(!_listOpen);
            if (_listOpen)
            {
                SongList();
                return;
            }
            if (_settingsOpen)
                Label(_lobby, L.T("设置"), .26f, .79f, .74f, .88f, 33, _rose);
            else
            {
                MenuButton("Single", L.Keep("SINGLE"), () => ChangeMode(false), .26f, .791f, .234f, !_radio);
                MenuButton("Radio", L.Keep("RADIO") + "  /  " + L.T("今日歌单"), () => ChangeMode(true), .506f, .791f, .234f, _radio);
            }
            if (_radio) ProgrammeRows();
            else SongCard();
            if (_settingsOpen)
            {
                SettingsPanel();
                return;
            }
            string layout = DjLayout.Current.Deck.ToString().ToUpperInvariant();
            string mirror = _mirror ? "    /    MIRROR" : "";
            Label(_lobby, $"{_keys}K    /    {layout}    /    {DjLayout.Speed / 10f:0.0}×{mirror}",
                .26f, .295f, .74f, .38f, 26, Color.white);
            MenuButton("Settings", L.T("设置"), () => { _settingsOpen = true; RefreshLobby(); }, .26f, .19f, .154f);
            MenuButton("Auto", L.T("自动演奏"), () => Begin(true), .26f, .079f, .154f);
            MenuButton("Start", L.T("开始演奏"), () => Begin(false), .426f, .079f, .314f, true, .196f);
        }

        private void SongCard()
        {
            var cover = LibraryUi.CreateRect("Jacket", _lobby);
            Area(cover, .27f, .58f, .366f, .76f);
            ShowJacket(_selected, cover, _menuLoad.Token).Forget();
            Label(_lobby, LibraryModel.BuildTitle(_selected), .377f, .668f, .65f, .762f, 36, Color.white, TextAlignmentOptions.Left);
            Label(_lobby, $"Lv. {_selected.Entry.Manifest.playLevel}", .65f, .668f, .733f, .762f, 25, _rose);
            Label(_lobby, _selected.Entry.Manifest.composer, .377f, .58f, .733f, .665f, 23, _muted, TextAlignmentOptions.Left);
            if (_settingsOpen) return;
            var card = LibraryUi.CreateImage("Browse", _lobby, Color.clear);
            Area(card.rectTransform, .26f, .565f, .74f, .775f);
            card.raycastTarget = true;
            card.gameObject.AddComponent<DjSongSwipe>().Bind(OpenList, StepSong);
            if (_songs.Length > 1)
            {
                MenuButton("PreviousSong", "<", () => StepSong(-1), .26f, .46f, .066f);
                MenuButton("NextSong", ">", () => StepSong(1), .674f, .46f, .066f);
            }
            MenuButton("Songs", L.T("曲库") + $"     {_songIndex + 1} / {_songs.Length}", OpenList, .336f, .46f, .328f);
            string key = $"dj.v2.{_keys}.{_selected.ScoreKey}";
            bool known = !string.IsNullOrEmpty(_selected.ScoreKey) && PlayerPrefs.HasKey(key);
            int score = known ? PlayerPrefs.GetInt(key) : 0;
            string rank = known ? DjPortrait.Rank(score) : "—";
            string fc = known && PlayerPrefs.GetInt(key + ".fc") == 1 ? "    FULL COMBO" : "";
            Label(_lobby, L.T("最高分") + "    " + (known ? score.ToString("N0") : "—") + "     /     " + rank + fc,
                .26f, .376f, .74f, .454f, 25, _rose);
        }

        private void StepSong(int direction)
        {
            if (_songs.Length > 1) Choose((_songIndex + direction + _songs.Length) % _songs.Length);
        }

        private void ProgrammeRows()
        {
            int completed = 0;
            float width = .48f / _daily.Length;
            for (int i = 0; i < _daily.Length; i++)
            {
                var song = _daily[i];
                float y = .703f - i * .065f;
                bool done = PlayerPrefs.GetString("dj.radio." + i) == _day + Id(song);
                if (done) completed++;
                if (!_settingsOpen)
                    Strip(_lobby, .26f + i * width, .405f, .26f + (i + 1) * width - .003f, .412f, done ? _rose : _panel);
                Label(_lobby, done ? L.T("完成") : $"0{i + 1}", .369f, y, .413f, y + .065f, 21, _rose);
                Label(_lobby, LibraryModel.BuildTitle(song), .417f, y, .659f, y + .065f, 24, Color.white, TextAlignmentOptions.Left);
                Label(_lobby, $"Lv. {song.Entry.Manifest.playLevel}", .662f, y, .735f, y + .065f, 23, _rose);
            }
            if (!_settingsOpen)
                Label(_lobby, L.T("完成") + $"     {completed} / {_daily.Length}", .26f, .42f, .74f, .53f, 29, _rose);
        }

        private void SongList()
        {
            int pages = (_songs.Length + LIST_ROWS - 1) / LIST_ROWS;
            Strip(_lobby, .25f, .05f, .75f, .887f, _ink);
            Label(_lobby, L.T("曲库") + $"    {_listPage + 1} / {pages}", .26f, .8f, .74f, .88f, 30, _rose);
            for (int row = 0; row < LIST_ROWS; row++)
            {
                int index = _listPage * LIST_ROWS + row;
                if (index >= _songs.Length) break;
                var song = _songs[index];
                MenuButton("Song" + index, LibraryModel.BuildTitle(song) + $"     /     Lv. {song.Entry.Manifest.playLevel}",
                    () => Choose(index), .26f, .693f - row * .1f, .48f, index == _songIndex);
            }
            if (_listPage > 0) MenuButton("PrevPage", L.T("上一页"), () => { _listPage--; RefreshLobby(); }, .26f, .067f, .15f);
            MenuButton("Done", L.T("完成"), ReturnToLobby, .425f, .067f, .15f);
            if (_listPage + 1 < pages) MenuButton("NextPage", L.T("下一页"), () => { _listPage++; RefreshLobby(); }, .59f, .067f, .15f);
        }
    }
}
