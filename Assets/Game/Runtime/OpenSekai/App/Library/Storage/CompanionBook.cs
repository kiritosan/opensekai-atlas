using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Storage;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.Library
{
    internal sealed class CompanionBond
    {
        public int Sessions { get; set; }
        public int Masteries { get; set; }
        public DateTime First { get; set; }
        public DateTime Mastery { get; set; }
        public DateTime Perfect { get; set; }
        internal string Title => Experience >= 100 ? L.T("默契搭档") : Experience >= 50 ? L.T("节奏同盟") :
            Experience >= 10 ? L.T("练习拍档") : L.T("初次相遇");
        internal int Experience => Sessions + 3 * Masteries;

        internal void Record(DateTime day, bool mastery, bool perfect)
        {
            if (mastery) Masteries++;
            else Sessions++;
            First = Earlier(First, day.Date);
            if (mastery) Mastery = Earlier(Mastery, day.Date);
            if (perfect) Perfect = Earlier(Perfect, day.Date);
        }

        internal void Merge(CompanionBond other)
        {
            Sessions = Math.Max(Sessions, other.Sessions);
            Masteries = Math.Max(Masteries, other.Masteries);
            First = Earlier(First, other.First);
            Mastery = Earlier(Mastery, other.Mastery);
            Perfect = Earlier(Perfect, other.Perfect);
        }

        private static DateTime Earlier(DateTime a, DateTime b) => a == default || b != default && b < a ? b : a;
    }

    internal sealed class CompanionRotation
    {
        internal enum Schedule { Off, Daily, Period, Sessions }
        internal enum Selection { Series, Favorites, Pool }

        public Schedule Mode { get; set; }
        public Selection Scope { get; set; }
        public int Interval { get; set; } = 3;
        public int Completed { get; set; }
        public long Stamp { get; set; }
        public List<string> Pool { get; set; } = new();

        internal bool Valid => (uint)Mode <= 3 && (uint)Scope <= 2 && Interval is >= 1 and <= 10 &&
            Completed >= 0 && Completed <= Interval && Stamp >= 0 && Pool != null && Pool.Count <= 256 &&
            Pool.All(id => !string.IsNullOrEmpty(id) && id.Length <= 260) && Pool.Distinct().Count() == Pool.Count;

        private long Window(DateTime now)
        {
            if (Mode == Schedule.Daily) return now.AddHours(-4).Date.Ticks;
            int start = now.Hour switch { < 5 => 0, < 11 => 5, < 14 => 11, < 18 => 14, < 22 => 18, _ => 22 };
            return now.Date.AddHours(start).Ticks;
        }

        internal void Reset(DateTime now)
        {
            Stamp = Window(now);
            Completed = 0;
        }

        internal void Record()
        {
            if (Mode == Schedule.Sessions && Completed < Interval) Completed++;
        }

        internal bool Due(DateTime now) => Mode switch
        {
            Schedule.Daily or Schedule.Period => Window(now) > Stamp,
            Schedule.Sessions => Completed >= Interval,
            _ => false
        };

        internal bool Includes(string id, bool sameSeries, bool favorite) => Scope switch
        {
            Selection.Series => sameSeries,
            Selection.Favorites => favorite,
            Selection.Pool => Pool.Contains(id),
            _ => false
        };

        internal static string Pick(IEnumerable<string> ids, string current, Random random)
        {
            var options = ids.Where(id => id != current).Distinct().ToArray();
            return options.Length == 0 ? null : options[random.Next(options.Length)];
        }
    }

    internal sealed class CompanionBook
    {
        internal const int LIMIT = 512 * 1024;
        internal const string DEFAULT = "默认伙伴"; // l10n-ignore: persisted companion-profile key, not interface text
        public Dictionary<string, CompanionBond> Bonds { get; set; } = new();
        public string Birthday { get; set; }
        internal static bool ValidBirthday(string value) => string.IsNullOrEmpty(value) ||
            DateTime.TryParseExact("2000" + value, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out _);

        internal string SpecialGreeting(CompanionBond bond, DateTime day)
        {
            if (day.ToString("MMdd", System.Globalization.CultureInfo.InvariantCulture) == Birthday)
                return L.T("生日快乐！今天的第一首歌，选你最喜欢的那首吧。");
            if (bond.First != default && day.Year > bond.First.Year && bond.First.AddYears(day.Year - bond.First.Year) == day.Date)
                return L.T("同行 {0} 周年快乐！还记得第一次一起打歌吗？", day.Year - bond.First.Year);
            if (day.Month == 1 && day.Day == 1) return L.T("新年快乐！一起为今年定个小目标吧。");
            if (day.Month == 12 && day.Day == 31) return L.T("今年辛苦啦！用喜欢的曲子为这一年收尾吧。");
            return null;
        }

        internal string Greeting(CompanionBond bond, DateTime day, int hour = -1) =>
            SpecialGreeting(bond, day) ?? TimedGreeting(hour);

        internal static string TimedGreeting(int hour)
        {
            return hour switch
            {
                < 0 => L.T("欢迎回来！今天想练哪首曲子？"),
                < 5 => L.T("夜深啦，放松一下手指，记得早点休息。"),
                < 11 => L.T("早上好！先来一首熟悉的歌热热手吧。"),
                < 14 => L.T("中午好！午休时间，想听哪首歌？"),
                < 18 => L.T("下午好！今天想攻克哪个难点？"),
                < 22 => L.T("晚上好！来一首喜欢的歌放松一下吧。"),
                _ => L.T("这么晚还在练习呀，别忘了休息。")
            };
        }

        public CompanionPreferences Preferences { get; set; }
        public Dictionary<string, CompanionPreferences> Partners { get; set; } = new();

        public CompanionRotation Rotation { get; set; } = new();
        public List<string> Recent { get; set; } = new();
        public Dictionary<string, string> ProfileLinks { get; set; } = new();

        internal string Profile(string key) => ProfileLinks.TryGetValue(key, out var parent) ? parent : key;

        internal void Remember(string id)
        {
            Recent.Remove(id);
            Recent.Insert(0, id);
            if (Recent.Count > 24) Recent.RemoveAt(24);
        }

        internal void Link(string key, string target)
        {
            if (ProfileLinks.ContainsKey(key)) { ProfileLinks.Remove(key); return; }
            target = Profile(target);
            if (key == target || ProfileLinks.ContainsValue(key) || ProfileLinks.Count >= 256)
                throw new InvalidOperationException(L.T("请选择不同的服装档案，已有其他服装引用的主档不能改绑"));
            ProfileLinks[key] = target;
        }

        internal CompanionPreferences SettingsFor(string key)
        {
            key = Profile(key);
            if (Partners.TryGetValue(key, out var prefs)) return prefs;
            return Partners.Count == 0 && Preferences != null ? Preferences : new CompanionPreferences();
        }

        internal void SetSettings(string key, CompanionPreferences prefs)
        {
            Partners[Profile(key)] = prefs;
            Preferences = null;
        }

        public CompanionPreset[] Slots { get; set; } = new CompanionPreset[3];

        internal static string Identity(MaterialPackBindings bindings)
        {
            var idle = bindings?.Hud.FirstOrDefault(b => b.Slot == MaterialHudSlots.COMPANION_IDLE);
            return idle?.Source != null && InstalledMaterialPack.TryParseReference(idle.Source, out var pack, out _, out var group)
                ? pack + "/" + (idle.Media?.Script?.CharacterId ?? group) : DEFAULT;
        }

        internal CompanionBond For(string key)
        {
            key = Profile(key);
            if (!Bonds.TryGetValue(key, out var bond)) Bonds[key] = bond = new CompanionBond();
            return bond;
        }

        internal bool Merge(CompanionBook other)
        {
            if (other == null) return false;
            string before = Encode();
            Birthday ??= other.Birthday;
            if (Rotation.Mode == CompanionRotation.Schedule.Off && Rotation.Pool.Count == 0)
                Rotation = other.Rotation;
            else Rotation.Pool = Rotation.Pool.Union(other.Rotation.Pool).Take(256).ToList();
            Recent = Recent.Concat(other.Recent).Distinct().Take(24).ToList();
            foreach (var pair in other.ProfileLinks)
                if (ProfileLinks.Count < 256 && !ProfileLinks.ContainsKey(pair.Value) && !ProfileLinks.ContainsValue(pair.Key))
                    ProfileLinks.TryAdd(pair.Key, pair.Value);
            if (Partners.Count == 0) Preferences ??= other.Preferences;
            foreach (var pair in other.Partners) Partners.TryAdd(pair.Key, pair.Value);
            for (int i = 0; i < Slots.Length; i++) Slots[i] ??= other.Slots[i];
            foreach (var pair in other.Bonds)
            {
                if (!Bonds.TryGetValue(pair.Key, out var entry)) Bonds[pair.Key] = entry = new CompanionBond();
                entry.Merge(pair.Value);
            }
            return before != Encode();
        }

        internal string Encode()
        {
            string json = JsonConvert.SerializeObject(this);
            if (ProfileBackupArchive.Utf8.GetByteCount(json) > LIMIT) throw new InvalidDataException(L.T("伙伴档案超出容量"));
            return json;
        }

        internal static CompanionBook Decode(string json)
        {
            var book = ProfileBackupArchive.Parse(json).ToObject<CompanionBook>();
            if (book?.Recent == null || book.Rotation?.Valid != true || book.Recent.Count > 24 || book.Recent.Any(k => string.IsNullOrEmpty(k) || k.Length > 260) ||
                book.ProfileLinks == null || book.ProfileLinks.Count > 256 || book.ProfileLinks.Any(p =>
                    p.Key.Length is 0 or > 260 || string.IsNullOrEmpty(p.Value) || p.Value.Length > 260 ||
                    book.ProfileLinks.ContainsKey(p.Value)) || book.Bonds == null || book.Partners == null ||
                book.Partners.Any(pair => pair.Key.Length is 0 or > 260 || pair.Value?.Valid != true) || !ValidBirthday(book.Birthday) || book.Slots?.Length != 3 || book.Preferences?.Valid == false ||
                book.Bonds.Any(x => x.Key.Length is 0 or > 260 || x.Value == null ||
                    (uint)x.Value.Sessions > 100000000 || (uint)x.Value.Masteries > 100000000) ||
                book.Slots.Any(s => s != null && (s.Preferences?.Valid != true || s.Packs == null ||
                    !float.IsFinite(s.Volume) || !float.IsFinite(s.Scale) || !float.IsFinite(s.X) || !float.IsFinite(s.Y))))
                throw new InvalidDataException(L.T("伙伴档案格式错误"));
            return book;
        }
    }

    public sealed partial class PlayerProfileStore
    {
        internal const string COMPANION_FILE = "companions.json";
        private string CompanionPath => Path.Combine(_directory, COMPANION_FILE);
        internal bool HasCompanions => File.Exists(CompanionPath);
        internal CompanionBook ReadCompanions() => HasCompanions
            ? CompanionBook.Decode(File.ReadAllText(CompanionPath)) : new CompanionBook();

        internal void SaveCompanions(CompanionBook book)
        {
            RequireIdle();
            Directory.CreateDirectory(_directory);
            AtomicFile.WriteAllText(CompanionPath, book.Encode());
        }
    }
}
