using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenSekai.MaterialPacks
{
    // Numeric event IDs match the original home preferences, including the seven result events.
    public sealed class CompanionScript
    {
        public sealed class Option
        {
            public int Pose { get; set; }
            public int Voice { get; set; }
            public string Line { get; set; }
        }

        public sealed class Region
        {
            public int Event { get; set; }
            public double[][] Points { get; set; }

            internal bool Valid()
            {
                if (Event is < 4 or > 6 || Points == null || Points.Length is < 3 or > 16 ||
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

        public Dictionary<int, Option[]> Events { get; set; } = new();
        public Region[] Regions { get; set; } = Array.Empty<Region>();

        internal bool Valid() => Events != null && Regions != null && Regions.Length <= 16 &&
            Regions.All(r => r != null && r.Valid()) && Events.All(pair => (uint)pair.Key < 17 &&
                pair.Value?.Length is >= 1 and <= 8 && pair.Value.All(o => o != null &&
                    (uint)o.Pose <= 10 && (uint)o.Voice <= 6 && !(o.Line?.Length > 30)));

        public int Hit(double x, double y)
        {
            for (int i = Regions.Length - 1; i >= 0; --i)
                if (Regions[i].Contains(x, y)) return Regions[i].Event;
            return 1;
        }
    }
}
