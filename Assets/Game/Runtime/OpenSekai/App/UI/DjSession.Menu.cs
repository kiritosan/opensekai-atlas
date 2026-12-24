using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession
    {
        private static readonly Color32 _rose = new(255, 132, 210, 255);
        private static readonly Color32 _violet = new(113, 70, 239, 255);
        private CancellationTokenSource _menuLoad;
        private DjTheme _menuArt;
        private DjPortrait _portrait;
        private DjPortrait _partner;
        private bool _resultArt;
        private bool _greeted;
        private RawImage _grid;
        private RawImage _leftArt;
        private RawImage _rightArt;
        private RawImage _vinyl;
        private TextMeshProUGUI _menuTitle;

        private void ReleaseMenuArt()
        {
            _menuLoad?.Cancel();
            _menuLoad?.Dispose();
            _menuLoad = null;
            _menuArt?.Dispose();
            _menuArt = null;
        }

        private async UniTask LoadMenuArt(CancellationToken token)
        {
            try
            {
                var store = await MaterialPackStore.OpenSharedAsync();
                token.ThrowIfCancellationRequested();
                _menuArt = await DjTheme.Load(store, null, token, menuOnly: true, result: _resultArt);
                ShowMenuArt(_menuArt);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) { Debug.LogWarning($"DJ menu: {e.Message}"); }
        }

        private void ShowMenuArt(DjTheme art)
        {
            void Bind(RawImage layer, string slot)
            {
                if (layer == null) return;
                layer.texture = art[slot];
                layer.enabled = layer.texture != null;
            }
            if (_menuTitle != null && art["dj.background.wings"] != null)
                _menuTitle.text = L.Keep("ONE MORE MIX");
            Bind(_grid, "dj.background");
            Bind(_leftArt, "dj.background.wings");
            Bind(_rightArt, "dj.background.wings");
            Bind(_vinyl, "dj.record");
            if (art.Left == null || art == _theme || _leftArt == null) return;
            _leftArt.enabled = _rightArt.enabled = false;
            if (_resultArt)
            {
                ShowLiveResult(art);
            }
            else
            {
                _portrait = new DjPortrait(art, _leftArt.rectTransform, true);
                _partner = new DjPortrait(art, _rightArt.rectTransform, false);
                if (_phase == Phase.Menu)
                {
                    string motion = !_greeted ? "body_hello" : _radio ? "body_happy" : "body_uphand";
                    _portrait.Pose(motion);
                    _partner.Pose(motion);
                    _greeted = true;
                }
            }
        }

        private void Strip(Transform parent, float x, float y, float right, float top, Color32 color)
        {
            var panel = LibraryUi.CreateImage("Trim", parent, color);
            panel.raycastTarget = false;
            Area(panel.rectTransform, x, y, right, top);
        }

        private async UniTask ShowJacket(SongPackageItem item, RectTransform parent, CancellationToken token)
        {
            if (!item.HasJacket) return;
            try
            {
                var jacket = await _covers.LoadAsync(item.Entry.JacketPath, item.LastWriteTime.Ticks, token);
                if (token.IsCancellationRequested || parent == null || jacket.Sprite == null) return;
                var art = LibraryUi.CreateImage("Cover", parent, Color.white);
                art.sprite = jacket.Sprite;
                art.preserveAspect = true;
                art.raycastTarget = false;
                LibraryUi.Stretch(art.rectTransform);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) { Debug.LogWarning($"DJ jacket: {e.Message}"); }
        }

        private void ShowSingle()
        {
            void Step(int step)
            {
                _songIndex = (_songIndex + step + _songs.Length) % _songs.Length;
                _selected = _songs[_songIndex];
                Menu();
            }
            if (_songs.Length > 1)
            {
                MenuButton("PreviousSong", "<", () => Step(-1), .373f, .58f, .048f);
                MenuButton("NextSong", ">", () => Step(1), .684f, .58f, .048f);
            }
            Label(_page, LibraryModel.BuildTitle(_selected), .377f, .668f, .652f, .762f, 36,
                Color.white, TextAlignmentOptions.Left);
            Label(_page, $"Lv. {_selected.Entry.Manifest.playLevel}", .656f, .679f, .733f, .753f, 25, _rose);
            Label(_page, _selected.Entry.Manifest.composer, .425f, .583f, .68f, .659f, 22, _muted);
            ShowJacket(_selected, _vinyl.rectTransform, _menuLoad.Token).Forget();
        }

        private void MenuButton(string name, string text, UnityAction action, float x, float y, float width,
            bool selected = false)
        {
            bool start = name is "Start" or "Resume" or "Done" or "Next" or "Library";
            var fill = start ? _rose : selected ? _violet : new Color32(36, 33, 52, 255);
            var panel = LibraryUi.CreateImage(name, _page, fill);
            panel.raycastTarget = true;
            Area(panel.rectTransform, x, y, x + width, y + .085f);
            var button = panel.gameObject.AddComponent<Button>();
            button.targetGraphic = panel;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(action);
            UiSound.Bind(button, UiCue.Press);
            LibraryPressFeedback.Attach(panel.gameObject);
            Strip(panel.transform, 0, 0, 1, .055f, selected ? _rose : new Color32(105, 95, 132, 255));
            Label(panel.transform, text, .055f, .03f, .945f, 1, start ? 30 : 24, start ? _ink : Color.white);
        }

        private void MenuStage(bool setup = true)
        {
            ClearPage();
            _page = Surface("DjMenu");
            RawImage Art(string name, float x, float y, float right, float top, Rect crop)
            {
                var area = LibraryUi.CreateRect(name, _page);
                Area(area, x, y, right, top);
                var image = area.gameObject.AddComponent<RawImage>();
                image.uvRect = crop;
                image.raycastTarget = false;
                image.enabled = false;
                return image;
            }
            _grid = Art("Grid", 0, 0, 1, 1, new Rect(0, 0, 1, 1));
            _grid.color = new Color(1, 1, 1, .55f);
            _leftArt = Art("Left", 0, .085f, .244f, .875f, new Rect(.046f, .056f, .30f, .754f));
            _rightArt = Art("Right", .756f, .085f, 1, .875f, new Rect(.676f, .056f, .30f, .754f));
            Strip(_page, .244f, 0, .756f, 1, new Color32(12, 10, 22, 249));
            Strip(_page, .242f, 0, .244f, 1, _rose);
            Strip(_page, .756f, 0, .758f, 1, _violet);
            Strip(_page, .26f, .565f, .74f, .775f, new Color32(35, 26, 55, 255));
            Strip(_page, .26f, .565f, .264f, .775f, _rose);
            _vinyl = Art("Record", .27f, .58f, .366f, .76f, new Rect(0, 0, 1, 1));
            var sleeve = LibraryUi.CreateRect("Sleeve", _page);
            Area(sleeve, .27f, .58f, .366f, .76f);
            _vinyl.transform.SetParent(sleeve, false);
            LibraryUi.Stretch(_vinyl.rectTransform);
            var fit = _vinyl.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectRatio = 1;
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            _menuTitle = Label(_page, L.Keep("MIX STATION"), .26f, .898f, .74f, .997f, 54, Color.white);
            _menuTitle.fontStyle = FontStyles.Bold | FontStyles.Italic;
            Gradient(_menuTitle, _rose);
            if (_resultArt != (_phase == Phase.Result))
            {
                ReleaseMenuArt();
                _resultArt = _phase == Phase.Result;
            }
            if (_theme != null) ShowMenuArt(_theme);
            if (_menuArt != null) ShowMenuArt(_menuArt);
            else if (_menuLoad == null)
            {
                _menuLoad = new CancellationTokenSource();
                LoadMenuArt(_menuLoad.Token).Forget();
            }
            MenuButton("Exit", setup ? L.T("关闭") : L.T("退出"), Back, .87f, .895f, .11f);
        }
    }
}
