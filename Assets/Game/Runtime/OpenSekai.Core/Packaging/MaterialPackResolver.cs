using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenSekai.Shared.Localization;

namespace OpenSekai.MaterialPacks
{
    public class MaterialGroupSelection
    {
        public List<string> Groups { get; set; } = new();
        // A null value explicitly selects the built-in resource for this slot.
        public Dictionary<string, string> Overrides { get; set; } = new();

        /// <summary>A deep copy as <typeparamref name="T"/> (the audio selection is its own type).</summary>
        public static T CopyAs<T>(MaterialGroupSelection source) where T : MaterialGroupSelection, new() => new()
        {
            Groups = new List<string>(source?.Groups ?? new List<string>()),
            Overrides = new Dictionary<string, string>(source?.Overrides ?? new Dictionary<string, string>(), StringComparer.Ordinal)
        };

        /// <summary>Same groups in the same order and the same per-slot choices.</summary>
        public bool SameAs(MaterialGroupSelection other) =>
            other != null && Groups.SequenceEqual(other.Groups, StringComparer.Ordinal)
            && Overrides.Count == other.Overrides.Count
            && Overrides.All(item => other.Overrides.TryGetValue(item.Key, out string value) && value == item.Value);
    }

    /// <summary>
    /// What one slot resolves to under a selection, for the resource pack page: the source group
    /// (null for the category's built-in), why (<c>override</c>, <c>priority</c>, <c>builtin</c>),
    /// which enabled groups could provide it, and whether the bound media is a sequence or layout.
    /// </summary>
    public sealed class MaterialSlotState
    {
        public string Slot { get; internal set; }
        public string Source { get; internal set; }
        public string Reason { get; internal set; }
        public string[] Candidates { get; internal set; }
        public bool IsSequence { get; internal set; }
        public bool IsLayout { get; internal set; }
        internal string Path { get; set; }
        internal string PackRoot { get; set; }
        internal MaterialMediaSlot Media { get; set; }
        internal MaterialBackgroundScene Background { get; set; }

        /// <summary>Explicitly set to the built-in, as opposed to falling through to it.</summary>
        public bool IsExplicitBuiltin => Reason == REASON_OVERRIDE && Source == null;

        public const string REASON_OVERRIDE = "override";
        public const string REASON_PRIORITY = "priority";
        public const string REASON_BUILTIN = "builtin";
    }

    public sealed class MaterialAudioSelection : MaterialGroupSelection { }
    public sealed class MaterialBackgroundBinding : MaterialBinding<MaterialBackgroundScene>
    {
        internal IEnumerable<MaterialSpriteBinding> Images()
        {
            for (int i = 0; i < Media.Layers.Length; i++)
            {
                var layer = Media.Layers[i];
                string key = MaterialBackgroundScene.LayerKey(i);
                if (layer.Image != null) yield return Bind(key, layer.Image);
                if (layer.Masks == null) continue;
                for (int j = 0; j < layer.Masks.Length; j++) yield return Bind(MaterialBackgroundScene.MaskKey(i, j), layer.Masks[j].Image);
            }
        }

        private MaterialSpriteBinding Bind(string key, MaterialSpriteSlot image) => new()
        {
            Slot = key, Source = Source, Media = image, Path = System.IO.Path.Combine(PackRoot, image.File)
        };
    }

    public sealed class MaterialAudioBinding : MaterialBinding<MaterialAudioSlot> { }
    public sealed class MaterialSpriteBinding : MaterialBinding<MaterialSpriteSlot>
    {
        internal IEnumerable<MaterialSpriteBinding> Images()
        {
            if (MaterialSpriteSlot.IsLayout(Slot)) yield break;
            if (Media.Layers == null) { yield return this; yield break; }
            for (int i = 0; i < Media.Layers.Length; i++)
            {
                var layer = Media.Layers[i];
                yield return new MaterialSpriteBinding { Slot = Slot + "/" + i, Source = Source,
                    Path = System.IO.Path.Combine(PackRoot, layer.File),
                    Media = new MaterialSpriteSlot { File = layer.File, Hash = layer.Hash, Width = layer.Width, Height = layer.Height } };
            }
        }
    }

    public class MaterialBinding<T> where T : class
    {
        public string Slot { get; internal set; }
        public string Source { get; internal set; }
        public string Reason { get; internal set; }
        public string[] Candidates { get; internal set; }
        internal string PackRoot { get; set; }
        internal string Path { get; set; }
        internal T Media { get; set; }
    }

    public static class MaterialPackResolver
    {
        /// <summary>Decoded bytes one category may take: its PCM for audio, its RGBA32 textures otherwise.</summary>
        public const int MAX_DECODED_BYTES = 32 * 1024 * 1024;

        /// <summary>Decoded RGBA32 bytes one pack-provided companion model's textures may take.</summary>
        public const int MAX_COMPANION_TEXTURE_BYTES = 32 * 1024 * 1024;

        /// <summary>
        /// Decoded RGBA32 bytes the image categories of one configuration may take together: each is
        /// decoded on its own, so eight categories at their own budget alone came to 256 MB (X-C4). All of it is
        /// held for the whole live; six full categories fit. Not yet measured on a phone with 2 to 3 GB of memory.
        /// </summary>
        public const int MAX_TOTAL_TEXTURE_BYTES = 192 * 1024 * 1024;

        /// <summary>For messages; rounded up, so that a size just past a budget never reads as the budget.</summary>
        private static string Megabytes(long bytes) =>
            (Math.Ceiling(bytes / (1024.0 * 1024.0) * 10.0) / 10.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB";

        public static List<MaterialAudioBinding> Resolve(IEnumerable<InstalledMaterialPack> packs, MaterialAudioSelection selection, string installedRoot) =>
            Resolve(packs, selection, installedRoot, null);

        internal static List<MaterialAudioBinding> Resolve(IEnumerable<InstalledMaterialPack> packs, MaterialAudioSelection selection,
            string installedRoot, MaterialSpriteBinding companion)
        {
            if (UsesCompanionVoice(companion))
            {
                // A pinned companion takes its reactions from the same installed revision as its art.
                InstalledMaterialPack.TryParseReference(companion.Source, out string packId, out string digest, out _);
                var pack = packs.FirstOrDefault(p => p.PackId == packId && p.Digest == digest);
                string voiceGroup = companion.Media?.CompanionVoiceGroup;
                var voices = pack?.Groups.Where(g => g.Category == MaterialCategories.AUDIO
                    && (voiceGroup == null ? companion.Media?.Script?.CharacterId == null : g.Id == voiceGroup)).ToArray();
                selection = MaterialGroupSelection.CopyAs<MaterialAudioSelection>(selection);
                foreach (string slot in MaterialPackAudio.CompanionSlots)
                {
                    var group = voices?.FirstOrDefault(g => g.Provides(slot));
                    selection.Overrides[slot] = group == null ? null : pack.GroupReference(group.Id);
                }
            }
            var bindings = ResolveSlots<MaterialAudioSlot, MaterialAudioBinding>(packs, selection, installedRoot,
                "audio", MaterialPackAudio.Slots, group => group.Slots);
            var decoded = new HashSet<(string hash, int start, int end)>();
            long bytes = 0;
            foreach (var binding in bindings.Where(b => b.Source != null))
            {
                var media = binding.Media;
                if (decoded.Add((media.Hash, media.Start, media.End))) bytes += (long)(media.End - media.Start) * media.Channels * 4;
                if (MaterialPackAudio.AlsoUsesOneShot(binding.Slot) && decoded.Add((media.Hash, 0, media.Frames)))
                    bytes += (long)media.Frames * media.Channels * 4;
                if (bytes > MAX_DECODED_BYTES) throw new InvalidDataException(L.T("{0}：所选音效解码后共 {1}，上限 {2}。", binding.Slot, Megabytes(bytes), Megabytes(MAX_DECODED_BYTES)));
            }
            return bindings;
        }

        internal static bool UsesCompanionVoice(MaterialSpriteBinding companion) =>
            companion?.Reason == MaterialSlotState.REASON_OVERRIDE || companion?.Media?.CompanionVoiceGroup != null;

        public static List<MaterialSpriteBinding> ResolveCombo(IEnumerable<InstalledMaterialPack> packs, MaterialGroupSelection selection, string installedRoot)
        {
            return ResolveSprites(packs, selection, installedRoot, "combo", MaterialComboSlots.Slots);
        }

        public static List<MaterialSpriteBinding> ResolveJudgment(IEnumerable<InstalledMaterialPack> packs, MaterialGroupSelection selection, string installedRoot)
        {
            return ResolveSprites(packs, selection, installedRoot, "judgment", MaterialJudgmentSlots.Slots);
        }

        public static List<MaterialSpriteBinding> ResolveHitFx(IEnumerable<InstalledMaterialPack> packs, MaterialGroupSelection selection, string installedRoot)
        {
            return ResolveSprites(packs, selection, installedRoot, "hitFx", MaterialHitFxSlots.Slots);
        }

        public static List<MaterialSpriteBinding> ResolveNotes(IEnumerable<InstalledMaterialPack> packs, MaterialGroupSelection selection, string installedRoot)
        {
            return ResolveSprites(packs, selection, installedRoot, "notes", MaterialNoteSlots.Slots);
        }

        public static List<MaterialSpriteBinding> ResolveLane(IEnumerable<InstalledMaterialPack> packs, MaterialGroupSelection selection, string installedRoot)
        {
            return ResolveSprites(packs, selection, installedRoot, "lane", MaterialLaneSlots.Slots);
        }

        public static List<MaterialSpriteBinding> ResolveHud(IEnumerable<InstalledMaterialPack> packs, MaterialGroupSelection selection, string installedRoot)
        {
            var bindings = ResolveSlots<MaterialSpriteSlot, MaterialSpriteBinding>(packs, selection, installedRoot,
                MaterialCategories.HUD, MaterialHudSlots.Slots, group => group.Sprites,
                slot => MaterialHudSlots.IsCompanion(slot) ? MaterialHudSlots.COMPANION_IDLE : slot);
            var costs = HudTextureCosts(bindings);
            if (costs.SpriteMode > MAX_DECODED_BYTES)
                throw new InvalidDataException(L.T("{0} 纹理需要 {1} 字节，预算 {2} 字节。", MaterialCategories.HUD, costs.SpriteMode, MAX_DECODED_BYTES));
            if (costs.Model > MAX_COMPANION_TEXTURE_BYTES)
                throw new InvalidDataException(L.T("陪伴角色 Live2D 纹理需要 {0} 字节，预算 {1} 字节。", costs.Model, MAX_COMPANION_TEXTURE_BYTES));
            return bindings;
        }

        public static List<MaterialSpriteBinding> ResolveResultFx(IEnumerable<InstalledMaterialPack> packs, MaterialGroupSelection selection, string installedRoot)
        {
            return ResolveSprites(packs, selection, installedRoot, "resultFx", MaterialResultFxSlots.Slots);
        }

        public static MaterialBackgroundBinding ResolveBackground(IEnumerable<InstalledMaterialPack> packs, MaterialGroupSelection selection, string installedRoot)
        {
            var binding = ResolveSlots<MaterialBackgroundScene, MaterialBackgroundBinding>(packs, selection, installedRoot, "background",
                new[] { MaterialBackgroundScene.SLOT }, group => new Dictionary<string, MaterialBackgroundScene> { [MaterialBackgroundScene.SLOT] = group.Background }).Single();
            if (binding.Source != null) CheckTextureBudget("background", binding.Images());
            return binding;
        }

        private static List<MaterialSpriteBinding> ResolveSprites(IEnumerable<InstalledMaterialPack> packs, MaterialGroupSelection selection,
            string installedRoot, string category, IEnumerable<string> slots)
        {
            var bindings = ResolveSlots<MaterialSpriteSlot, MaterialSpriteBinding>(packs, selection, installedRoot,
                category, slots, group => group.Sprites);
            CheckTextureBudget(category, bindings.Where(b => b.Source != null).SelectMany(b => b.Images()));
            return bindings;
        }

        private static void CheckTextureBudget(string category, IEnumerable<MaterialSpriteBinding> images)
        {
            long bytes = TextureBytes(images);
            if (bytes > MAX_DECODED_BYTES) throw new InvalidDataException(L.T("{0} 所选图片解码后共 {1}，上限 {2}。", category, Megabytes(bytes), Megabytes(MAX_DECODED_BYTES)));
        }

        /// <summary>
        /// HUD bytes with the companion counted as the worse of its two exclusive display modes:
        /// pose sprites, or the decoded textures of a pack-provided Live2D model. Bundled models are
        /// baseline assets and have no portable manifest size, so they do not replace the pose cost here.
        /// </summary>
        private static long HudTextureBytes(IEnumerable<MaterialSpriteBinding> bindings)
        {
            var costs = HudTextureCosts(bindings);
            if (costs.Model <= 0) return costs.SpriteMode;
            return Math.Max(costs.SpriteMode, costs.WithoutCompanion + costs.Model);
        }

        private static (long SpriteMode, long WithoutCompanion, long Model) HudTextureCosts(IEnumerable<MaterialSpriteBinding> bindings)
        {
            var selected = bindings.Where(b => b.Source != null).ToArray();
            long spriteMode = TextureBytes(selected.SelectMany(b => b.Images()));
            long withoutCompanion = TextureBytes(selected.Where(b => !MaterialHudSlots.IsCompanion(b.Slot)).SelectMany(b => b.Images()));
            long model = selected.FirstOrDefault(b => b.Slot == MaterialHudSlots.COMPANION_IDLE)?.Media?.CompanionAsset?.TextureBytes ?? 0;
            return (spriteMode, withoutCompanion, model);
        }

        /// <summary>RGBA32 bytes of the distinct images among <paramref name="images"/>, as one category decodes them.</summary>
        private static long TextureBytes(IEnumerable<MaterialSpriteBinding> images) =>
            images.GroupBy(b => b.Media.Hash).Sum(g => (long)g.First().Media.Width * g.First().Media.Height * 4);

        /// <summary>
        /// Refuses a configuration whose image categories (<paramref name="sprites"/>, each as resolved, and
        /// <paramref name="background"/>) together decode past <see cref="MAX_TOTAL_TEXTURE_BYTES"/>.
        /// </summary>
        public static void CheckTotalTextureBudget(
            IEnumerable<(string Category, IReadOnlyList<MaterialSpriteBinding> Bindings)> sprites,
            MaterialBackgroundBinding background)
        {
            long total = background?.Source != null ? TextureBytes(background.Images()) : 0;
            foreach (var (category, bindings) in sprites)
                if (bindings != null)
                    total += category == MaterialCategories.HUD
                        ? HudTextureBytes(bindings)
                        : TextureBytes(bindings.Where(b => b.Source != null).SelectMany(b => b.Images()));
            if (total > MAX_TOTAL_TEXTURE_BYTES)
                throw new InvalidDataException(L.T("各类别所选图片解码后合计 {0}，上限 {1}。", Megabytes(total), Megabytes(MAX_TOTAL_TEXTURE_BYTES)));
        }

        private static List<TBinding> ResolveSlots<TMedia, TBinding>(IEnumerable<InstalledMaterialPack> packs,
            MaterialGroupSelection selection, string installedRoot, string category, IEnumerable<string> slots,
            Func<MaterialPackGroup, Dictionary<string, TMedia>> entries, Func<string, string> sourceSlot = null)
            where TMedia : class where TBinding : MaterialBinding<TMedia>, new()
        {
            if (selection?.Groups == null || selection.Overrides == null)
                throw new InvalidDataException(L.T("{0} 选择无效。", category));
            var groups = packs.SelectMany(pack => pack.Groups.Where(group => group.Category == category).Select(group => (pack, group)))
                .ToDictionary(x => x.pack.GroupReference(x.group.Id), StringComparer.Ordinal);
            foreach (string id in selection.Groups)
                if (id == null || !groups.ContainsKey(id)) throw new InvalidDataException(L.T("未知资源组 {0}", id));
            foreach (var item in selection.Overrides)
                if (!slots.Contains(item.Key) || item.Value != null &&
                    (!groups.TryGetValue(item.Value, out var g) || !entries(g.group).ContainsKey(item.Key)))
                    throw new InvalidDataException(L.T("无效的逐槽选择 {0}", item.Key));
            var bindings = new List<TBinding>();
            foreach (string slot in slots)
            {
                string sourceKey = sourceSlot?.Invoke(slot) ?? slot;
                var candidates = selection.Groups.Where(id => entries(groups[id].group).ContainsKey(sourceKey)).Distinct().ToArray();
                bool assigned = selection.Overrides.TryGetValue(sourceKey, out string source);
                if (!assigned) source = candidates.FirstOrDefault();
                if (source != null && sourceKey != slot && !entries(groups[source].group).ContainsKey(slot)) source = null;
                var binding = new TBinding { Slot = slot, Candidates = candidates, Source = source,
                    Reason = assigned ? MaterialSlotState.REASON_OVERRIDE
                        : source == null ? MaterialSlotState.REASON_BUILTIN : MaterialSlotState.REASON_PRIORITY };
                if (source != null)
                {
                    var (pack, group) = groups[source];
                    var media = entries(group)[slot];
                    binding.Media = media;
                    binding.PackRoot = VersionPath(installedRoot, pack);
                    if (media is MaterialMediaSlot file && !MaterialSpriteSlot.IsLayout(slot))
                    {
                        MaterialPackManifest.CheckPath(file.File);
                        binding.Path = Path.Combine(binding.PackRoot, file.File);
                    }
                }
                bindings.Add(binding);
            }
            return bindings;
        }

        /// <summary>Resolves every category of <paramref name="configuration"/>; throws on the first invalid choice or exceeded budget.</summary>
        public static void Validate(IReadOnlyCollection<InstalledMaterialPack> packs, MaterialPackConfiguration configuration, string installedRoot)
        {
            if (configuration == null) throw new ArgumentNullException(nameof(configuration));
            if (configuration.Builtin?.IsValid() != true) throw new InvalidDataException(L.T("内置套装选择无效。"));
            var sprites = new List<(string Category, IReadOnlyList<MaterialSpriteBinding> Bindings)>();
            MaterialBackgroundBinding background = null;
            MaterialSpriteBinding companion = null;
            foreach (string category in MaterialCategories.All.Where(c => c != MaterialCategories.AUDIO))
            {
                try
                {
                    var selection = configuration.Get(category);
                    if (category == MaterialCategories.BACKGROUND) background = ResolveBackground(packs, selection, installedRoot);
                    else if (category == MaterialCategories.HUD)
                    {
                        var hud = ResolveHud(packs, selection, installedRoot);
                        sprites.Add((category, hud));
                        companion = hud.First(b => b.Slot == MaterialHudSlots.COMPANION_IDLE);
                    }
                    else sprites.Add((category, ResolveSprites(packs, selection, installedRoot, category, MaterialCategories.Slots(category))));
                }
                // L10N: {0} is a resource category's id, {1} what is wrong with its selection.
                catch (InvalidDataException e) { throw new InvalidDataException(L.T("{0}：{1}", category, e.Message), e); }
            }
            try
            {
                Resolve(packs, configuration.Audio, installedRoot);
                if (UsesCompanionVoice(companion)) Resolve(packs, configuration.Audio, installedRoot, companion);
            }
            catch (InvalidDataException e) { throw new InvalidDataException(MaterialCategories.AUDIO + "：" + e.Message, e); }
            CheckTotalTextureBudget(sprites, background);
        }

        /// <summary>Every slot of <paramref name="category"/> under <paramref name="selection"/>, in registry order.</summary>
        public static List<MaterialSlotState> Describe(IEnumerable<InstalledMaterialPack> packs, string category,
            MaterialGroupSelection selection, string installedRoot)
        {
            var list = packs as IReadOnlyCollection<InstalledMaterialPack> ?? packs.ToArray();
            switch (category)
            {
                case MaterialCategories.AUDIO:
                    return Resolve(list, MaterialGroupSelection.CopyAs<MaterialAudioSelection>(selection), installedRoot)
                        .Select(b => new MaterialSlotState { Slot = b.Slot, Source = b.Source, Reason = b.Reason,
                            Candidates = b.Candidates, Path = b.Path, PackRoot = b.PackRoot, Media = b.Media }).ToList();
                case MaterialCategories.BACKGROUND:
                    var background = ResolveBackground(list, selection, installedRoot);
                    return new List<MaterialSlotState> { new() { Slot = background.Slot, Source = background.Source,
                        Reason = background.Reason, Candidates = background.Candidates, PackRoot = background.PackRoot,
                        Background = background.Media } };
                default:
                    if (!MaterialCategories.IsKnown(category)) throw new InvalidDataException(L.T("未知资源类别 {0}", category));
                    var sprites = category == MaterialCategories.HUD ? ResolveHud(list, selection, installedRoot)
                        : ResolveSprites(list, selection, installedRoot, category, MaterialCategories.Slots(category));
                    return sprites
                        .Select(b => new MaterialSlotState { Slot = b.Slot, Source = b.Source, Reason = b.Reason,
                            Candidates = b.Candidates, Path = b.Path, PackRoot = b.PackRoot, Media = b.Media,
                            IsSequence = b.Media?.Layers != null, IsLayout = MaterialSpriteSlot.IsLayout(b.Slot) }).ToList();
            }
        }

        /// <summary>
        /// Slots whose own choice does not show under these states because a whole-sequence
        /// override takes over their template: a result event drawn as a sequence hides every
        /// part of that event (and its layout); a hit effect drawn as a sequence hides its trail.
        /// </summary>
        public static HashSet<string> HiddenSlots(string category, IEnumerable<MaterialSlotState> states)
        {
            var hidden = new HashSet<string>(StringComparer.Ordinal);
            var list = states.ToList();
            foreach (var state in list.Where(s => s.Source != null && s.IsSequence))
            {
                if (category == MaterialCategories.RESULT_FX && MaterialResultFxSlots.IsEvent(state.Slot))
                    foreach (var part in list) { if (part.Slot.StartsWith(state.Slot + ".", StringComparison.Ordinal)) hidden.Add(part.Slot); }
                else if (category == MaterialCategories.HIT_FX && !MaterialHitFxSlots.IsTrail(state.Slot))
                    hidden.Add(state.Slot + ".trail");
            }
            return hidden;
        }

        /// <summary>The enabled group whose COMBO layout applies: the first one in order that has a layout, or null.</summary>
        public static string ComboLayoutSource(IEnumerable<InstalledMaterialPack> packs, MaterialGroupSelection selection)
        {
            var layouts = new HashSet<string>(packs.SelectMany(p => p.Groups.Where(g => g.Category == MaterialCategories.COMBO && g.Layout != null)
                .Select(g => p.GroupReference(g.Id))), StringComparer.Ordinal);
            return selection?.Groups?.FirstOrDefault(layouts.Contains);
        }

        internal static string VersionPath(string installedRoot, InstalledMaterialPack pack)
        {
            MaterialPackManifest.CheckPath(pack.PackId);
            if (pack.PackId.Contains("/") || pack.Digest?.Length != 64 || !pack.Digest.All(Uri.IsHexDigit))
                throw new InvalidDataException(L.T("资源包修订路径无效。"));
            return Path.Combine(installedRoot, pack.PackId, pack.Digest);
        }

    }
}
