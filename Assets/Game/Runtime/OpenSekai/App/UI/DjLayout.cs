using UnityEngine;

namespace OpenSekai.App.UI
{
    internal enum DjDeck { Auto, Left, Right, Dual }

    // All horizontal positions are fractions of the same highway rect, including touch input.
    internal readonly struct DjLayout
    {
        internal DjDeck Deck { get; }
        internal float Left { get; }
        internal float Right { get; }
        internal float Width { get; }
        internal float Track => Right - Left;
        internal bool Framed { get; }
        internal float KeyLeft => Left + (Framed ? Track * .12f : 0);
        internal float KeyWidth => Framed ? Track * .725f : Track;
        internal int Count => Deck == DjDeck.Dual ? 2 : 1;
        internal float Line => Count == 2 ? .19f : .31f;

        internal DjLayout(DjDeck deck, int percent, bool framed = false)
        {
            Framed = framed;
            Deck = deck;
            Width = Mathf.Clamp(percent, 25, 45) * .01f / (deck == DjDeck.Dual ? 2 : 1);
            Left = deck == DjDeck.Right ? 0 : Width;
            Right = deck == DjDeck.Left ? 1 : 1 - Width;
        }

        internal float Center(int index) => Deck == DjDeck.Right || index == 1 ? 1 - Width / 2 : Width / 2;
        internal float Radius(Rect r) => Mathf.Min(r.width * Width * .42f, r.height * Line * .94f);
        internal int Lane(float x, int keys) =>
            x < Left || (Right < 1 && x >= Right) ? keys :
                Mathf.Clamp((int)((x - KeyLeft) * keys / KeyWidth), 0, keys - 1);

        internal static DjDeck Resolve(DjDeck choice, int width, int height, float dpi)
        {
            if (choice != DjDeck.Auto) return choice;
            int shorter = Mathf.Min(width, height);
            bool tablet = dpi >= 100 && dpi <= 1000 ? shorter / dpi >= 4f :
                shorter > 0 && Mathf.Max(width, height) <= shorter * 1.68f;
            return tablet ? DjDeck.Left : DjDeck.Dual;
        }

        internal static DjDeck Choice => (DjDeck)Mathf.Clamp(PlayerPrefs.GetInt("dj.deck"), 0, 3);
        internal static int Speed => Mathf.Clamp(PlayerPrefs.GetInt("dj.speed", 10), 5, 30);
        internal static DjLayout Current
        {
            get
            {
                var deck = Resolve(Choice, Screen.width, Screen.height, Application.isEditor ? 0 : Screen.dpi);
                return new DjLayout(deck, PlayerPrefs.GetInt(deck == DjDeck.Dual ? "dj.dualWidth" : "dj.width",
                    deck == DjDeck.Dual ? 45 : 35));
            }
        }

        internal static float Travel(int speed) => 1.2857143f * 10 / Mathf.Clamp(speed, 5, 30);
    }
}
