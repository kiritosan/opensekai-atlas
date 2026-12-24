using OpenSekai.Shared.Localization;
using Sekai;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession
    {
        private RectTransform _touchPanel;
        private DjTouchLayout _draft;
        private DjTouchLayout _activeMap;
        private Image[] _guides;
        private readonly Image[] _pads = new Image[4];
        private readonly Image[] _dots = new Image[4];
        private readonly Vector2[] _points = new Vector2[4];
        private readonly Vector2[] _startPoints = new Vector2[4];
        private TextMeshProUGUI _touchHint;
        private Image _progressBar;
        private bool _calibrating;
        private float _stable;

        private void SetTouchLayout(DjTouchLayout map)
        {
            _activeMap = map;
            _input.Configure(map);
            if (_guides != null)
                foreach (var guide in _guides) Destroy(guide.gameObject);
            _guides = null;
            if (_auto || map.Guides == DjGuides.Off) return;
            _guides = new Image[_keys];
            for (int i = 0; i < _keys; i++)
            {
                var zone = map.Zone(i);
                float y = Mathf.Clamp(map.Center(i).y, .044f, .56f);
                var guide = LibraryUi.CreateImage("TouchGuide", _stage, Color.clear);
                guide.raycastTarget = false;
                Area(guide.rectTransform, zone.xMin + .003f, y - .042f, zone.xMax - .003f, y + .042f);
                _guides[i] = guide;
            }
            DrawGuides();
        }

        private void DrawGuides()
        {
            for (int i = 0; i < _keys; i++)
            {
                bool down = (_input.Pressed & (1 << i)) != 0;
                Color color = i < _keys / 2 ? _rose : DjBoard.Mint;
                color.a = down ? Mathf.Min(.64f, _activeMap.Opacity * .01f + .22f) :
                    _activeMap.Guides == DjGuides.Always ? _activeMap.Opacity * .01f : 0;
                _guides[i].color = color;
            }
        }

        private void OpenTouchPanel()
        {
            _draft = DjTouchLayout.Load(_keys);
            _calibrating = false;
            RenderTouchPanel();
        }

        private void CloseTouchPanel()
        {
            _touchPanel.gameObject.SetActive(false);
            Destroy(_touchPanel.gameObject);
            _touchPanel = null;
            _calibrating = false;
        }

        private void RenderTouchPanel()
        {
            if (_touchPanel != null)
            {
                _touchPanel.gameObject.SetActive(false);
                Destroy(_touchPanel.gameObject);
            }
            _touchPanel = Surface("TouchLayout");
            var root = _touchPanel;
            var map = _draft;
            void Choice(string id, string text, float x, float y, float width, UnityEngine.Events.UnityAction action,
                bool selected = false)
            {
                var image = LibraryUi.CreateImage(id, root, selected ? _violet : _panel);
                image.raycastTarget = true;
                Area(image.rectTransform, x, y, x + width, y + .078f);
                var button = image.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.onClick.AddListener(action);
                Label(image.transform, text, .03f, 0, .97f, 1, 23, Color.white);
                if (selected) Strip(image.transform, 0, 0, 1, .052f, _rose);
            }
            Label(root, L.T("触控布局") + $"   /   {_keys}K", .04f, .903f, .42f, .987f, 35, Color.white, TextAlignmentOptions.Left);
            Choice("Cancel", L.T("取消"), .69f, .905f, .125f, CloseTouchPanel);
            Choice("Apply", L.T("保存"), .83f, .905f, .13f, () =>
            {
                if (_calibrating) return;
                map.Save();
                if (_phase == Phase.Paused) SetTouchLayout(map);
                CloseTouchPanel();
            }, !_calibrating);
            void Mode(DjTouchMode mode, string text, float x)
            {
                Choice(mode.ToString(), text, x, .798f, .174f, () =>
                {
                    _calibrating = false;
                    if (mode == DjTouchMode.Custom && !map.Calibrated) _calibrating = true;
                    else map.Mode = mode;
                    _stable = 0;
                    RenderTouchPanel();
                }, !_calibrating && map.Mode == mode);
            }
            Mode(DjTouchMode.Original, L.Keep("ORIGINAL"), .04f);
            Mode(DjTouchMode.Wide, L.Keep("WIDE"), .226f);
            Mode(DjTouchMode.Split, L.Keep("SPLIT"), .412f);
            Mode(DjTouchMode.Full, L.Keep("FULL"), .598f);
            Mode(DjTouchMode.Custom, L.T("自定义"), .784f);
            void Step(string id, float x, int value, System.Action<int> change)
            {
                Choice(id + "Minus", "−", x, .688f, .045f, () => { change(-1); RenderTouchPanel(); });
                Label(root, id + "  " + value + "%", x + .048f, .688f, x + .172f, .766f, 19, Color.white);
                Choice(id + "Plus", "+", x + .175f, .688f, .045f, () => { change(1); RenderTouchPanel(); });
            }
            if (!_calibrating)
            {
                if (map.Mode is DjTouchMode.Wide or DjTouchMode.Split)
                    Step("WIDTH", .04f, map.Width, d =>
                    {
                        map.Width = Mathf.Clamp(map.Width + d * 4, 32, 80);
                        map.Gap = Mathf.Min(map.Gap, 100 - map.Width);
                    });
                if (map.Mode == DjTouchMode.Split)
                    Step("GAP", .273f, map.Gap, d => map.Gap = Mathf.Clamp(map.Gap + d * 4, 4, 100 - map.Width));
                if (map.Mode is not (DjTouchMode.Custom or DjTouchMode.Original))
                    Step("Y", .506f, map.Height, d => map.Height = Mathf.Clamp(map.Height + d * 3, 6, 45));
                Step("ALPHA", .739f, map.Opacity, d => map.Opacity = Mathf.Clamp(map.Opacity + d * 5, 5, 50));
                string guides = map.Guides switch
                {
                    DjGuides.Touch => L.T("仅触摸时显示"),
                    DjGuides.Always => L.T("常显"),
                    _ => L.T("隐藏")
                };
                Choice("Guides", guides, .04f, .586f, .2f, () =>
                {
                    map.Guides = (DjGuides)(((int)map.Guides + 1) % 3);
                    RenderTouchPanel();
                });
            }
            Choice("Calibrate", _calibrating ? L.T("取消") : L.T("落点校准"), .76f, .586f, .2f, () =>
            {
                _calibrating = !_calibrating;
                _stable = 0;
                RenderTouchPanel();
            }, _calibrating);
            _touchHint = Label(root, _calibrating ? L.T("在下方同时按住 {0} 指一秒", _keys) :
                L.T("在下方试按，空白处可搓碟"), .245f, .58f, .755f, .67f, 22, DjBoard.Mint);
            Strip(root, 0, .56f, 1, .564f, _violet);
            _progressBar = LibraryUi.CreateImage("Progress", root, _rose);
            _progressBar.raycastTarget = false;
            Area(_progressBar.rectTransform, 0, .56f, 0, .564f);
            for (int i = 0; i < _keys; i++)
            {
                var zone = map.Zone(i);
                var pad = LibraryUi.CreateImage("Pad" + i, root, _panel);
                _pads[i] = pad;
                pad.raycastTarget = false;
                Area(pad.rectTransform, zone.xMin + .002f, zone.yMin, zone.xMax - .002f, .56f);
                pad.gameObject.SetActive(!_calibrating);
                var center = map.Center(i);
                var marker = Label(pad.transform, (i + 1).ToString(), 0, 0, 1, 1, 32, Color.white);
                var local = Rect.PointToNormalized(Rect.MinMaxRect(zone.xMin, zone.yMin, zone.xMax, .56f), center);
                marker.rectTransform.anchorMin = marker.rectTransform.anchorMax = local;
                marker.rectTransform.sizeDelta = new Vector2(60, 60);
                var dot = LibraryUi.CreateImage("Finger", root, Color.white);
                dot.raycastTarget = false;
                dot.rectTransform.sizeDelta = new Vector2(28, 28);
                dot.enabled = false;
                _dots[i] = dot;
            }
        }

        private void TestTouchLayout()
        {
            var canvas = _touchPanel.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var touches = NativeInput.ActiveTouches;
            int count = 0;
            int pressed = 0;
            bool mouse = touches.Count == 0 && NativeInput.PointerPressed;
            for (int i = 0; i < (mouse ? 1 : touches.Count); i++)
            {
                if (!mouse && touches[i].ended) continue;
                Vector2 screen = mouse ? (Vector2)NativeInput.PointerPosition : touches[i].screenPosition;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_touchPanel, screen, camera, out var local)) continue;
                var point = Rect.PointToNormalized(_touchPanel.rect, local);
                if (point.y > .56f) continue;
                if (count == _keys) { count++; break; }
                int j = count++;
                while (j > 0 && _points[j - 1].x > point.x)
                {
                    _points[j] = _points[j - 1];
                    j--;
                }
                _points[j] = point;
                int lane = _draft.Lane(point);
                if (lane >= 0 && lane < _keys) pressed |= 1 << lane;
            }
            bool stable = count == _keys;
            for (int i = 0; i < _keys; i++)
            {
                bool active = (pressed & (1 << i)) != 0;
                Color tint = i < _keys / 2 ? _rose : DjBoard.Mint;
                tint.a = active ? .65f : .08f + _draft.Opacity * .01f;
                _pads[i].color = tint;
                var dot = _dots[i];
                dot.enabled = i < count;
                if (!dot.enabled) continue;
                dot.rectTransform.anchorMin = dot.rectTransform.anchorMax = _points[i];
                if ((_points[i] - _startPoints[i]).sqrMagnitude > .0009f) stable = false;
            }
            if (!_calibrating) return;
            if (!stable || _stable == 0)
            {
                System.Array.Copy(_points, _startPoints, _keys);
                _stable = 0;
            }
            if (count == _keys) _stable += Mathf.Min(Time.unscaledDeltaTime, .1f);
            Area(_progressBar.rectTransform, 0, .56f, Mathf.Clamp01(_stable), .564f);
            if (_stable < 1) return;
            _stable = 0;
            if (_draft.Calibrate(_startPoints))
            {
                _calibrating = false;
                RenderTouchPanel();
            }
            else _touchHint.text = L.T("请将手指左右分开，再试一次");
        }
    }
}
