using System;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession
    {
        private static readonly Color32 _ink = new(12, 18, 33, 255);
        private static readonly Color32 _panel = new(29, 42, 64, 255);
        private static readonly Color32 _muted = new(177, 197, 218, 255);
        private RectTransform _page;
        private RectTransform _stage;
        private DjBoard _board;
        private TextMeshProUGUI _score;
        private TextMeshProUGUI _feedback;

        private static void Area(RectTransform rect, float left, float bottom, float right, float top)
        {
            rect.anchorMin = new Vector2(left, bottom);
            rect.anchorMax = new Vector2(right, top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static TextMeshProUGUI Label(Transform parent, string text, float x, float y,
            float right, float top, float size, Color32 color, TextAlignmentOptions align = TextAlignmentOptions.Center)
        {
            var label = LibraryWidgets.Label("Label", parent, text, size, color, FontStyles.Bold, align);
            label.richText = false;
            Area(label.rectTransform, x, y, right, top);
            LibraryUi.FitWidth(label);
            return label;
        }

        private static void Button(Transform parent, string name, string text, UnityAction action, float x,
            float y, float w, bool active = false)
        {
            var button = LibraryWidgets.PillButton(name, parent, text, action, 210, 62,
                active ? DjBoard.Mint : _panel, active ? _ink : Color.white, 25, FontStyles.Bold);
            Area((RectTransform)button.transform, x, y, x + w, y + .085f);
            button.navigation = new Navigation { mode = Navigation.Mode.None };
        }

        private void ClearPage()
        {
            if (_page == null) return;
            _page.gameObject.SetActive(false);
            Destroy(_page.gameObject);
            _page = null;
        }

        private RectTransform Surface(string name)
        {
            var image = LibraryUi.CreateImage(name, transform, _ink);
            image.raycastTarget = true;
            LibraryUi.Stretch(image.rectTransform);
            return image.rectTransform;
        }

        private void Page(string title, bool paused = false)
        {
            ClearPage();
            _page = Surface("DjMenu");
            Label(_page, "ATLAS   /   DJ", .06f, .855f, .27f, .96f, 33, DjBoard.Mint, TextAlignmentOptions.Left);
            Label(_page, title, .28f, .855f, .72f, .96f, 34, Color.white);
            Button(_page, "Exit", _phase == Phase.Menu ? L.T("关闭") : L.T("退出"), Back, .81f, .865f, .13f);
            if (paused) Label(_page, LibraryModel.BuildTitle(Current), .1f, .5f, .9f, .66f, 48, Color.white);
        }

        private void Menu()
        {
            StopSong();
            _phase = Phase.Menu;
            MenuStage();
            if (_selected == null)
            {
                Label(_page, L.T("请先在曲库中选择有音乐和谱面的歌曲。"), .1f, .4f, .9f, .6f, 32, Color.white);
                return;
            }
            MenuButton("Single", "SINGLE", () => { _radio = false; Menu(); }, .26f, .791f, .234f, !_radio);
            MenuButton("Radio", "RADIO  /  " + L.T("今日歌单"), () => { _radio = true; Menu(); }, .506f, .791f, .234f, _radio);
            for (int i = 0; i < (_radio ? _daily.Length : 1); i++)
            {
                var song = _radio ? _daily[i] : _selected;
                float y = _radio ? .703f - i * .065f : .637f;
                bool done = _radio && PlayerPrefs.GetString("dj.radio." + i) == _day + Id(song);
                Label(_page, done ? L.T("完成") : $"0{i + 1}", .369f, y, .413f, y + .065f, 21, _rose);
                Label(_page, LibraryModel.BuildTitle(song), .417f, y, .659f, y + .065f, _radio ? 24 : 36,
                    Color.white, TextAlignmentOptions.Left);
                Label(_page, $"Lv. {song.Entry.Manifest.playLevel}", .662f, y, .735f, y + .065f, 23, _rose);
            }
            MenuButton("2K", "2K", () => { _keys = 2; Menu(); }, .26f, .457f, .132f, _keys == 2);
            MenuButton("4K", "4K", () => { _keys = 4; Menu(); }, .402f, .457f, .132f, _keys == 4);
            MenuButton("Mirror", _mirror ? L.T("镜像 开") : L.T("镜像 关"),
                () => { _mirror = !_mirror; Menu(); }, .544f, .457f, .196f, _mirror);
            LayoutControls();
            SpeedControls(.26f, .202f);
            MenuButton("Auto", L.T("自动演奏"), () => Begin(true), .26f, .057f, .162f);
            MenuButton("Start", L.T("开始演奏"), () => Begin(false), .432f, .057f, .308f, true);
        }

        private void LayoutControls()
        {
            var layout = DjLayout.Current;
            var choice = DjLayout.Choice;
            string Name(DjDeck deck) => deck switch
            {
                DjDeck.Mix => L.Keep("MIX"),
                DjDeck.Left => L.Keep("LEFT"),
                DjDeck.Right => L.Keep("RIGHT"),
                _ => L.Keep("DUAL")
            };
            Label(_page, L.T("布局"), .26f, .332f, .318f, .417f, 24, _muted, TextAlignmentOptions.Left);
            void Option(DjDeck deck, float x, float width)
            {
                string title = deck == DjDeck.Auto ? L.T("自动") + (choice == DjDeck.Auto ? " · " + Name(layout.Deck) : "") : Name(deck);
                MenuButton("Deck" + deck, title, () =>
                {
                    PlayerPrefs.SetInt("dj.deck", (int)deck);
                    PlayerPrefs.Save();
                    Menu();
                }, x, .332f, width, deck == choice);
            }
            Option(DjDeck.Auto, .32f, .11f);
            Option(DjDeck.Left, .436f, .07f);
            Option(DjDeck.Right, .512f, .08f);
            Option(DjDeck.Dual, .598f, .07f);
            Option(DjDeck.Mix, .674f, .066f);
            if (layout.Mix)
            {
                Label(_page, L.Keep("MIX") + $"   /   {_keys}K", .54f, .202f, .74f, .287f, 24, _rose);
                return;
            }
            int width = Mathf.RoundToInt(100 * layout.Width * layout.Count);
            void Resize(int delta)
            {
                PlayerPrefs.SetInt(layout.Count == 2 ? "dj.dualWidth" : "dj.width", Mathf.Clamp(width + delta, 25, 45));
                PlayerPrefs.Save();
                Menu();
            }
            MenuButton("Narrow", "−", () => Resize(-5), .54f, .202f, .045f);
            Label(_page, L.Keep("DECK") + "  " + width + "%", .585f, .202f, .695f, .287f, 22, _rose);
            MenuButton("Widen", "+", () => Resize(5), .695f, .202f, .045f);
        }

        private void SpeedControls(float x, float y)
        {
            bool menu = _phase == Phase.Menu;
            float scale = menu ? .65f : 1;
            Label(_page, L.T("音符流速"), x, y, x + .14f * scale, y + .085f, 24, _muted, TextAlignmentOptions.Left);
            var value = Label(_page, "", x + .205f * scale, y, x + .335f * scale, y + .085f, 30, menu ? _rose : DjBoard.Mint);
            int speed = DjLayout.Speed;
            void Refresh() => value.text = $"{speed / 10f:0.0}×";
            void Change(int delta)
            {
                speed = Mathf.Clamp(speed + delta, 5, 30);
                PlayerPrefs.SetInt("dj.speed", speed);
                PlayerPrefs.Save();
                if (_board != null) _board.SetSpeed(speed);
                Refresh();
            }
            Refresh();
            if (menu)
            {
                MenuButton("Slower", "−", () => Change(-1), x + .14f * scale, y, .065f * scale);
                MenuButton("Faster", "+", () => Change(1), x + .335f * scale, y, .065f * scale);
                return;
            }
            Button(_page, "Slower", "−", () => Change(-1), x + .14f, y, .065f);
            Button(_page, "Faster", "+", () => Change(1), x + .335f, y, .065f);
        }

        private void Begin(bool auto)
        {
            _auto = auto;
            _index = _total = 0;
            PlayerPrefs.SetInt("dj.keys", _keys);
            StartSong();
        }

        private void BuildStage(Sprite cover)
        {
            ClearPage();
            _stage = Surface("DjLive");
            _board = DjBoard.Create(_stage, _chart, _run, _theme, cover);
            var highway = (RectTransform)_board.transform.parent;
            if (_board.Layout.Mix)
            {
                Area(highway, 0, 0, 1, 1);
                var header = LibraryUi.CreateImage("MixHeader", _stage, new Color32(10, 8, 19, 225));
                Area(header.rectTransform, .66f, .82f, 1, 1);
                header.raycastTarget = false;
                BuildHud(highway, _board.Layout);
                Button(_stage, "Pause", L.Keep("II"), Pause, .9f, .895f, .07f);
                return;
            }
            Area(highway, .02f, .015f, .98f, .865f);
            string mode = _auto ? "AUTO" : "DJ";
            bool themed = _theme["dj.lane.hud"] != null || _theme["dj.lane.perfect"] != null;
            if (themed)
            {
                Label(_stage, $"{mode}   /   {_keys}K", .023f, .94f, .191f, .99f, 21, new Color32(202, 187, 255, 255), TextAlignmentOptions.Left);
                Label(_stage, LibraryModel.BuildTitle(Current), .023f, .875f, .191f, .94f, 26, Color.white, TextAlignmentOptions.Left);
            }
            else
            {
                Label(_stage, $"{mode}   /   {_keys}K", .035f, .88f, .16f, .98f, 29, DjBoard.Mint);
                Label(_stage, LibraryModel.BuildTitle(Current), .17f, .88f, .46f, .98f, 27, Color.white, TextAlignmentOptions.Left);
            }
            BuildHud(highway, _board.Layout);
            Button(_stage, "Pause", L.T("暂停"), Pause, .82f, .887f, .14f);
            var layout = _board.Layout;
            if (_board.HasPanel) return;
            string keys = _keys == 2 ? "FJ" : "DFJK";
            float step = layout.KeyWidth / _keys;
            for (int i = 0; i < _keys; i++)
            {
                float x = layout.KeyLeft + step * i;
                Label(highway, keys[i].ToString(), x, .02f, x + step, .155f, 34, Color.white);
            }
        }

        private void Controls(bool paused)
        {
            if (paused) SpeedControls(.30f, .31f);
            Button(_page, "Retry", L.T("重试"), StartSong, .29f, .105f, .2f);
            if (paused) Button(_page, "Resume", L.T("继续"), Resume, .51f, .105f, .2f, true);
            else if (_radio && _index + 1 < _daily.Length)
                Button(_page, "Next", L.T("下一首"), AdvanceSong, .51f, .105f, .2f, true);
            else Button(_page, "Done", L.T("完成"), Menu, .51f, .105f, .2f, true);
        }

        private void Result(int best)
        {
            Page((_auto ? "AUTO   /   " : "") + (_radio ? $"RADIO   {_index + 1} / {_daily.Length}" : $"{_keys}K   /   RESULT"));
            Label(_page, LibraryModel.BuildTitle(Current), .1f, .705f, .9f, .81f, 35, Color.white);
            Label(_page, _run.Score.ToString("N0"), .12f, .49f, .88f, .7f, 92, DjBoard.Mint);
            Label(_page, $"{L.T("最高分")}   {best:N0}      /      {L.T("最大连击")}   {_run.MaxCombo}" +
                (_radio ? $"      /      TOTAL   {_total + _run.Score:N0}" : ""), .06f, .39f, .94f, .485f, 26, _muted);
            Label(_page, $"PERFECT   {_run.Count(DjGrade.Perfect)}      GREAT   {_run.Count(DjGrade.Great)}" +
                $"      GOOD   {_run.Count(DjGrade.Good)}      MISS   {_run.Count(DjGrade.Miss)}",
                .06f, .26f, .94f, .36f, 28, Color.white);
            Controls(false);
        }
    }
}
