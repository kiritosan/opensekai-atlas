using LitMotion;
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
            _resultReveal.TryCancel();
            _portrait = _partner = null;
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
            MenuStage(false);
            Label(_page, title, .26f, .785f, .74f, .89f, 36, _rose);
            Label(_page, LibraryModel.BuildTitle(Current), .373f, .658f, .724f, .755f, 33, Color.white, TextAlignmentOptions.Left);
            Label(_page, $"{_keys}K    /    Lv. {Current.Entry.Manifest.playLevel}", .373f, .59f, .724f, .662f, 23, _muted, TextAlignmentOptions.Left);
            if (paused)
                Label(_page, $"SCORE   {_run.Score:N0}          COMBO   {_run.Combo}", .26f, .427f, .74f, .53f, 31, Color.white);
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
            if (!_radio) ShowSingle();
            else for (int i = 0; i < _daily.Length; i++)
            {
                var song = _daily[i];
                float y = .703f - i * .065f;
                bool done = PlayerPrefs.GetString("dj.radio." + i) == _day + Id(song);
                Label(_page, done ? L.T("完成") : $"0{i + 1}", .369f, y, .413f, y + .065f, 21, _rose);
                Label(_page, LibraryModel.BuildTitle(song), .417f, y, .659f, y + .065f, 24,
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
                MenuButton("Touch", L.T("触控布局"), OpenTouchPanel, .54f, .202f, .2f, true);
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
            float scale = menu || _board.Layout.Mix ? .65f : 1;
            Label(_page, L.T("音符流速"), x, y, x + .14f * scale, y + .085f, 24, _muted, TextAlignmentOptions.Left);
            var value = Label(_page, "", x + .205f * scale, y, x + .335f * scale, y + .085f, 30, _rose);
            int speed = DjLayout.Speed;
            void Refresh() => value.text = $"{speed / 10f:0.0}×";
            void Change(int delta)
            {
                speed = Mathf.Clamp(speed + delta, 5, 30);
                PlayerPrefs.SetInt("dj.speed", speed);
                PlayerPrefs.Save();
                if (_board != null) _board.SetSpeed(speed);
                if (_mixSpeed != null) _mixSpeed.text = $"{_keys}K   /   {speed / 10f:0.0}x";
                Refresh();
            }
            Refresh();
            MenuButton("Slower", "−", () => Change(-1), x + .14f * scale, y, .065f * scale);
            MenuButton("Faster", "+", () => Change(1), x + .335f * scale, y, .065f * scale);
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
            ReleaseMenuArt();
            _stage = Surface("DjLive");
            _board = DjBoard.Create(_stage, _chart, _run, _theme, cover);
            var highway = (RectTransform)_board.transform.parent;
            if (_board.Layout.Mix)
            {
                Area(highway, 0, 0, 1, 1);
                BuildHud(highway, _board.Layout);
                var pause = LibraryUi.CreateRect("Pause", _stage);
                Area(pause, DjTouchLayout.PAUSE_LEFT, DjTouchLayout.PAUSE_BOTTOM,
                    DjTouchLayout.PAUSE_RIGHT, DjTouchLayout.PAUSE_TOP);
                var hit = pause.gameObject.AddComponent<Image>();
                hit.color = Color.clear;
                var control = pause.gameObject.AddComponent<Button>();
                control.onClick.AddListener(Pause);
                control.navigation = new Navigation { mode = Navigation.Mode.None };
                var plate = LibraryUi.CreateRect("Plate", pause).gameObject.AddComponent<RawImage>();
                Area(plate.rectTransform, .09f, .21f, .91f, .79f);
                plate.texture = _theme["dj-rig/buttons/0.png"];
                plate.raycastTarget = false;
                control.targetGraphic = plate;
                plate.color = plate.texture == null ? _panel : Color.white;
                Label(pause, L.Keep("II"), .1f, .2f, .9f, .8f, 23, Color.white);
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
            if (paused)
            {
                bool mix = _board.Layout.Mix;
                SpeedControls(mix ? .26f : .30f, .31f);
                if (mix) MenuButton("Touch", L.T("触控布局"), OpenTouchPanel, .54f, .31f, .2f, true);
            }
            MenuButton("Retry", L.T("重试"), StartSong, .29f, .105f, .2f);
            if (paused) MenuButton("Resume", L.T("继续"), Resume, .51f, .105f, .2f, true);
            else if (_radio && _index + 1 < _daily.Length)
                MenuButton("Next", L.T("下一首"), AdvanceSong, .51f, .105f, .2f, true);
            else MenuButton("Done", L.T("完成"), Menu, .51f, .105f, .2f, true);
        }

        private void Result(int best)
        {
            Page((_auto ? "AUTO   /   " : "") + (_radio ? $"RADIO   {_index + 1} / {_daily.Length}" : $"{_keys}K   /   RESULT"));

            Label(_page, _run.Score.ToString("N0"), .26f, .401f, .74f, .556f, 82, _rose);
            Label(_page, $"{L.T("最高分")}   {best:N0}      /      {L.T("最大连击")}   {_run.MaxCombo}" +
                (_radio ? $"      /      TOTAL   {_total + _run.Score:N0}" : ""), .27f, .32f, .73f, .398f, 24, _muted);
            Label(_page, $"PERFECT   {_run.Count(DjGrade.Perfect)}      GREAT   {_run.Count(DjGrade.Great)}" +
                $"      GOOD   {_run.Count(DjGrade.Good)}      MISS   {_run.Count(DjGrade.Miss)}",
                .27f, .215f, .73f, .313f, 25, Color.white);
            Controls(false);
        }
    }
}
