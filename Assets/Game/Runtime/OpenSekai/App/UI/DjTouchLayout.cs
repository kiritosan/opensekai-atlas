using UnityEngine;

namespace OpenSekai.App.UI
{
    internal enum DjTouchMode { Original, Wide, Split, Full, Custom }
    internal enum DjGuides { Touch, Always, Off }

    // Normalized in the same RectTransform as DjBoard. X selects the key, Y places its guide.
    internal sealed class DjTouchLayout
    {
        internal const float PAUSE_LEFT = .855f;
        internal const float PAUSE_RIGHT = .973f;
        internal const float PAUSE_BOTTOM = .878f;
        internal const float PAUSE_TOP = .975f;
        internal int Keys { get; }
        internal DjTouchMode Mode { get; set; }
        internal DjGuides Guides { get; set; }
        internal int Width { get; set; } = 56;
        internal int Gap { get; set; } = 16;
        internal int Opacity { get; set; } = 18;
        internal int Height { get; set; } = 14;
        internal bool Calibrated { get; private set; }
        private readonly Vector2[] _centers = new Vector2[4];
        private readonly string _key;
        private readonly DjLayout _stage;

        internal DjTouchLayout(int keys, bool tablet, DjLayout? stage = null)
        {
            Keys = keys;
            _stage = stage ?? new DjLayout(DjDeck.Mix, 32);
            Mode = _stage.Mix && keys == 4 ? DjTouchMode.Split : DjTouchMode.Original;
            _key = "dj.touch." + (tablet ? "tablet." : "phone.") + keys + ".";
            if (!_stage.Mix) _key += _stage.Deck + ".";
        }

        internal static DjTouchLayout Load(int keys)
        {
            bool tablet = DjLayout.Resolve(DjDeck.Auto, Screen.width, Screen.height, Application.isEditor ? 0 : Screen.dpi) == DjDeck.Left;
            var map = new DjTouchLayout(keys, tablet, DjLayout.Current);
            int Read(string name, int fallback, int min, int max) =>
                Mathf.Clamp(PlayerPrefs.GetInt(map._key + name, fallback), min, max);
            if (Read("custom", 0, 0, 1) == 1)
            {
                var points = new Vector2[keys];
                for (int i = 0; i < keys; i++)
                    points[i] = new Vector2(PlayerPrefs.GetFloat(map._key + "x" + i), PlayerPrefs.GetFloat(map._key + "y" + i));
                map.Calibrate(points);
            }
            map.Mode = (DjTouchMode)Read("mode", (int)map.Mode, 0, 4);
            if (map.Mode == DjTouchMode.Custom && !map.Calibrated) map.Mode = DjTouchMode.Split;
            map.Guides = (DjGuides)Read("guides", 0, 0, 2);
            map.Width = Read("width", 56, 32, 80);
            map.Gap = Read("gap", 16, 4, 100 - map.Width);
            map.Height = Read("height", 14, 6, 45);
            map.Opacity = Read("opacity", 18, 5, 50);
            return map;
        }

        internal void Save()
        {
            PlayerPrefs.SetInt(_key + "mode", (int)Mode);
            PlayerPrefs.SetInt(_key + "guides", (int)Guides);
            PlayerPrefs.SetInt(_key + "width", Width);
            PlayerPrefs.SetInt(_key + "gap", Gap);
            PlayerPrefs.SetInt(_key + "height", Height);
            PlayerPrefs.SetInt(_key + "opacity", Opacity);
            PlayerPrefs.SetInt(_key + "custom", Calibrated ? 1 : 0);
            if (Calibrated)
                for (int i = 0; i < Keys; i++)
                {
                    PlayerPrefs.SetFloat(_key + "x" + i, _centers[i].x);
                    PlayerPrefs.SetFloat(_key + "y" + i, _centers[i].y);
                }
            PlayerPrefs.Save();
        }

        internal bool Calibrate(Vector2[] sorted)
        {
            if (sorted.Length < Keys) return false;
            for (int i = 0; i < Keys; i++)
            {
                var p = sorted[i];
                if (!(p.x >= .015f && p.x <= .985f && p.y >= .015f && p.y <= .56f) ||
                    i > 0 && p.x - sorted[i - 1].x < .04f) return false;
            }
            System.Array.Copy(sorted, _centers, Keys);
            Mode = DjTouchMode.Custom;
            Calibrated = true;
            return true;
        }

        internal Rect Zone(int i)
        {
            if (Mode == DjTouchMode.Original)
            {
                var stage = _stage;
                float x = i == 0 ? stage.Left : stage.KeyLeft + i * stage.KeyWidth / Keys;
                float end = i == Keys - 1 ? stage.Right : stage.KeyLeft + (i + 1) * stage.KeyWidth / Keys;
                float bottom = stage.Mix ? .2f : 0;
                return new Rect(x, bottom, end - x, 1 - bottom);
            }
            if (Mode == DjTouchMode.Custom)
            {
                float cx = _centers[i].x;
                float left = i == 0 ? Mathf.Max(0, cx - .09f) : (cx + _centers[i - 1].x) * .5f;
                float right = i == Keys - 1 ? Mathf.Min(1, cx + .09f) : (cx + _centers[i + 1].x) * .5f;
                // Preserve a thumb corridor when the hands are separated.
                if (i == Keys / 2) left = Mathf.Max(left, cx - .085f);
                if (i == Keys / 2 - 1) right = Mathf.Min(right, cx + .085f);
                return new Rect(left, 0, right - left, 1);
            }
            float total = Mode == DjTouchMode.Full ? 1 : Width * .01f;
            float gap = Mode == DjTouchMode.Split ? Gap * .01f : 0;
            float w = total / Keys;
            return new Rect((1 - total - gap) / 2 + i * w + (i < Keys / 2 ? 0 : gap), 0, w, 1);
        }

        internal Vector2 Center(int i) => Mode == DjTouchMode.Custom ? _centers[i] :
            new Vector2(Zone(i).center.x, Mode == DjTouchMode.Original ? .25f : Height * .01f);

        internal int Lane(Vector2 point)
        {
            float pauseX = point.x - _stage.PauseOffset;
            if (pauseX >= PAUSE_LEFT && pauseX <= PAUSE_RIGHT && point.y >= PAUSE_BOTTOM && point.y <= PAUSE_TOP)
                return -1;
            for (int i = Keys - 1; i >= 0; i--)
            {
                Rect zone = Zone(i);
                if (point.x >= zone.xMin && point.x <= zone.xMax + .000001f && point.y >= zone.yMin) return i;
            }
            return Keys;
        }
    }
}
