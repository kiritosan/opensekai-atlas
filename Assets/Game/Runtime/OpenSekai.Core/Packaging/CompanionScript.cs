using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenSekai.MaterialPacks
{
    // Numeric event IDs match the original home preferences, including the seven result events.
    public sealed class CompanionScript
    {
        public string CharacterName { get; set; }
        public string CharacterId { get; set; }
        public string Backdrop { get; set; }
        public string Ornament { get; set; }
        public static string OrnamentFile(string hash) => "decor/" + hash + ".png";
        public string CostumeId { get; set; }

        private static bool ValidId(string id) => id != null &&
            System.Text.RegularExpressions.Regex.IsMatch(id, @"\A[a-z][a-z0-9-]{0,39}\z");

        public const int TIME_START = 17;
        public const int CUSTOM_START = 23;
        public const int LIMIT = 31;

        public static bool IsClip(string id) => id?.Length == 64 && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
        public static string ClipFile(string id) => "voices/custom/" + id + ".wav";

        public sealed class Option
        {
            public int Weight { get; set; } = 1;
            public int Priority { get; set; }
            public int Cooldown { get; set; }
            public int MinScore { get; set; }
            public int MinAttempts { get; set; }
            public int PriorFailures { get; set; }
            public bool FirstClear { get; set; }
            public int Pose { get; set; }
            public int Voice { get; set; }
            public string Clip { get; set; }
            public string Line { get; set; }
        }

        public sealed class Region
        {
            public int Event { get; set; }
            public double[][] Points { get; set; }

            internal bool Valid()
            {
                if ((Event is < 4 or > 6 && Event is < CUSTOM_START or >= LIMIT) || Points == null || Points.Length is < 3 or > 16 ||
                    Points.Any(p => p?.Length != 2 || p.Any(v => !(v >= 0 && v <= 1)))) return false;
                double twiceArea = 0;
                for (int i = 0; i < Points.Length; i++)
                {
                    var a = Points[i];
                    var b = Points[(i + 1) % Points.Length];
                    twiceArea += a[0] * b[1] - b[0] * a[1];
                }
                return Math.Abs(twiceArea) > .000001;
            }

            internal bool Contains(double x, double y)
            {
                bool inside = false;
                for (int i = 0, j = Points.Length - 1; i < Points.Length; j = i++)
                {
                    var a = Points[i];
                    var b = Points[j];
                    if ((a[1] > y) != (b[1] > y) && x < (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1]) + a[0])
                        inside = !inside;
                }
                return inside;
            }
        }

        public string[] Names { get; set; } = Array.Empty<string>();
        public Dictionary<int, Option[]> Events { get; set; } = new();
        public Region[] Regions { get; set; } = Array.Empty<Region>();

        internal bool Valid() =>
            (Backdrop == null || System.Text.RegularExpressions.Regex.IsMatch(Backdrop, @"\A#[a-fA-F0-9]{6}\z")) &&
            (Ornament == null || IsClip(Ornament)) &&
            (CharacterName == null || (!string.IsNullOrWhiteSpace(CharacterName) && CharacterName.Length <= 64 &&
                CharacterName.All(c => !char.IsControl(c) && c is not ('<' or '>')))) &&
            ((CharacterId == null && CostumeId == null) || (ValidId(CharacterId) && ValidId(CostumeId))) &&
            Names != null && Names.Length <= LIMIT - CUSTOM_START &&
            Names.All(n => !string.IsNullOrWhiteSpace(n) && n.Length <= 8 && n.All(c => !char.IsControl(c) && c != '<' && c != '>')) &&
            Names.Distinct().Count() == Names.Length && Events != null && Regions != null && Regions.Length <= 16 &&
            Regions.All(r => r != null && r.Valid() && r.Event < CUSTOM_START + Names.Length) && Events.All(pair => (uint)pair.Key < CUSTOM_START + Names.Length &&
                pair.Value?.Length is >= 1 and <= 8 && pair.Value.All(o => o != null &&
                    o.Weight is >= 1 and <= 100 && o.Priority is >= 0 and <= 100 &&
                    (uint)o.Cooldown <= 86400 && (uint)o.MinScore <= 1000000 &&
                    (uint)o.MinAttempts <= 10000 && (uint)o.PriorFailures <= 10000 && (o.Clip == null || IsClip(o.Clip)) && (uint)o.Pose <= 10 && (uint)o.Voice <= 6 && !(o.Line?.Length > 30)));

        public int Hit(double x, double y)
        {
            for (int i = Regions.Length - 1; i >= 0; --i)
                if (Regions[i].Contains(x, y)) return Regions[i].Event;
            return 1;
        }
    }
}
