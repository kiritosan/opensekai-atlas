using UnityEngine;

namespace OpenSekai.App.UI
{
    internal enum DjDeck { Auto, Left, Right, Mix = 4 }

    // All horizontal positions are fractions of the same highway rect, including touch input.
    internal readonly struct DjLayout
    {
        internal DjDeck Deck { get; }
        internal float Left { get; }
        internal float Right { get; }
        internal float Width { get; }
        internal float Track => Right - Left;
        internal bool Framed { get; }
        internal bool Mix => Deck == DjDeck.Mix;
        internal float KeyLeft => Left + (Track - KeyWidth) * .5f;
        internal float KeyWidth => Track * .84375f;
        internal int Count => 1;
        internal float WingStart(bool left) => (Mix ? left : Deck == DjDeck.Left) ? 0 : Right;
        internal float WingWidth(bool left) => Mix ? (left ? Left : 1 - Right) : Width;
        internal float WingBottom => Mix ? 0 : .39f;
        internal float PauseOffset => Deck == DjDeck.Left ? Width - 1 : 0;
        internal float DiscY => Mix ? -.15f : Line;
        internal float Line => .28f;

        internal DjLayout(DjDeck deck, int percent, bool framed = false)
        {
            Framed = framed;
            Deck = deck == DjDeck.Left || deck == DjDeck.Right ? deck : DjDeck.Mix;
            Width = Deck == DjDeck.Mix ? .32f : Mathf.Clamp(percent, 25, 50) * .01f;
            Left = Deck == DjDeck.Mix ? .34f : Deck == DjDeck.Right ? 0 : Width;
            Right = Deck == DjDeck.Mix ? .66f : Deck == DjDeck.Left ? 1 : 1 - Width;
        }

        internal bool AcceptsScratch(int lane, int keys) => lane >= 0 && lane <= keys;

        internal float Center(int index) => Mix ? .5f : Deck == DjDeck.Right ? 1 - Width / 2 : Width / 2;
        internal float Radius(Rect r) => Mix ? r.height * .34f : Mathf.Min(r.width * Width * .42f, r.height * Line * .94f);
        internal int Lane(float x, int keys, float y = .5f) =>
            Mix && y < .20f ? keys :
            x < Left || (Right < 1 && x >= Right) ? keys :
                Mathf.Clamp((int)((x - KeyLeft) * keys / KeyWidth), 0, keys - 1);

        internal static DjDeck Resolve(DjDeck choice, int width, int height, float dpi)
        {
            // Value 3 was the retired two-deck layout. Keep existing MIX saves at 4.
            if (choice != DjDeck.Auto) return choice is DjDeck.Left or DjDeck.Right ? choice : DjDeck.Mix;
            int shorter = Mathf.Min(width, height);
            bool tablet = dpi >= 100 && dpi <= 1000 ? shorter / dpi >= 4f :
                shorter > 0 && Mathf.Max(width, height) <= shorter * 1.68f;
            return tablet ? DjDeck.Left : DjDeck.Mix;
        }

        internal static DjDeck Choice => PlayerPrefs.GetInt("dj.deck") switch { 0 => DjDeck.Auto, 1 => DjDeck.Left, 2 => DjDeck.Right, _ => DjDeck.Mix };
        internal static int Speed => Mathf.Clamp(PlayerPrefs.GetInt("dj.speed", 20), 5, 30);
        internal static DjLayout Current
        {
            get
            {
                var deck = Resolve(Choice, Screen.width, Screen.height, Application.isEditor ? 0 : Screen.dpi);
                return new DjLayout(deck, PlayerPrefs.GetInt("dj.width", 50));
            }
        }

        internal static float Travel(int speed) => 1.2857143f * 10 / Mathf.Clamp(speed, 5, 30);
    }
}
