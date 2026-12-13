using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Storage;

namespace OpenSekai.App.Library
{
    internal sealed class CompanionBond
    {
        public int Sessions { get; set; }
        public int Masteries { get; set; }
        public DateTime First { get; set; }
        public DateTime Mastery { get; set; }
        public DateTime Perfect { get; set; }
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

    internal sealed class CompanionBook
    {
        internal const int LIMIT = 512 * 1024;
        internal const string DEFAULT = "默认伙伴";
        public Dictionary<string, CompanionBond> Bonds { get; set; } = new();
        public CompanionPreferences Preferences { get; set; }
        public CompanionPreset[] Slots { get; set; } = new CompanionPreset[3];

        internal static string Identity(MaterialPackBindings bindings)
        {
            var idle = bindings?.Hud.FirstOrDefault(b => b.Slot == MaterialHudSlots.COMPANION_IDLE);
            return idle?.Source != null && InstalledMaterialPack.TryParseReference(idle.Source, out var pack, out _, out var group)
                ? pack + "/" + group : DEFAULT;
        }

        internal CompanionBond For(string key)
        {
            if (!Bonds.TryGetValue(key, out var bond)) Bonds[key] = bond = new CompanionBond();
            return bond;
        }

        internal bool Merge(CompanionBook other)
        {
            if (other == null) return false;
            string before = Encode();
            Preferences ??= other.Preferences;
            for (int i = 0; i < Slots.Length; i++) Slots[i] ??= other.Slots[i];
            foreach (var pair in other.Bonds) For(pair.Key).Merge(pair.Value);
            return before != Encode();
        }

        internal string Encode()
        {
            string json = JsonConvert.SerializeObject(this);
            if (ProfileBackupArchive.Utf8.GetByteCount(json) > LIMIT) throw new InvalidDataException("伙伴档案超出容量");
            return json;
        }

        internal static CompanionBook Decode(string json)
        {
            var book = ProfileBackupArchive.Parse(json).ToObject<CompanionBook>();
            if (book?.Bonds == null || book.Slots?.Length != 3 || book.Preferences?.Valid == false ||
                book.Bonds.Any(x => x.Key.Length is 0 or > 260 || x.Value == null ||
                    (uint)x.Value.Sessions > 100000000 || (uint)x.Value.Masteries > 100000000) ||
                book.Slots.Any(s => s != null && (s.Preferences?.Valid != true || s.Packs == null ||
                    !float.IsFinite(s.Volume) || !float.IsFinite(s.Scale) || !float.IsFinite(s.X) || !float.IsFinite(s.Y))))
                throw new InvalidDataException("伙伴档案格式错误");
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
