using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenSekai.Shared.Localization;

namespace OpenSekai.MaterialPacks
{
    public abstract class MaterialMediaSlot
    {
        public string File { get; set; }
        public string Hash { get; set; }
    }

    public sealed class MaterialAudioSlot : MaterialMediaSlot
    {
        public int Channels { get; set; }
        public int Frames { get; set; }
        public int Start { get; set; }
        public int End { get; set; }
    }

    public sealed class CompanionVoice
    {
        public string Name { get; set; }
        public string Caption { get; set; }
        public string En { get; set; }
        public string Ja { get; set; }
        public string Cue { get; set; }

        private static bool Safe(string value) => value == null || value.Length <= 80 &&
            value.All(c => !char.IsControl(c) && c is not ('<' or '>'));
        public string Clip { get; set; }
        public int[] Events { get; set; } = Array.Empty<int>();
        public bool Valid() => CompanionScript.IsClip(Clip) && !string.IsNullOrWhiteSpace(Name) &&
            Name.Length <= 64 && Safe(Name) && Safe(Caption) && Safe(En) && Safe(Ja) &&
            Events != null && Events.Length <= CompanionScript.LIMIT &&
            (Cue == null ? Events.Length > 0 : Events.Length == 0 && Cue is "crew.start" or "crew.combo" or "crew.break" or "crew.low") &&
            Events.All(i => (uint)i < CompanionScript.LIMIT);
    }

    public sealed class MaterialPackGroup
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string Category { get; set; } = "audio";
        public MaterialBackgroundScene Background { get; set; }
        public MaterialComboLayout Layout { get; set; }
        public Dictionary<string, MaterialAudioSlot> Slots { get; set; } = new();
        public Dictionary<string, MaterialSpriteSlot> Sprites { get; set; } = new();

        /// <summary>True when the group has media (or a layout) for <paramref name="slot"/>.</summary>
        public bool Provides(string slot) => Category switch
        {
            MaterialCategories.AUDIO => Slots?.ContainsKey(slot) == true,
            MaterialCategories.BACKGROUND => slot == MaterialBackgroundScene.SLOT && Background != null,
            _ => Sprites?.ContainsKey(slot) == true
        };
    }

    public sealed class InstalledMaterialPack
    {
        /// <summary>Index entries written before pack names, icons and presets were read have version 0.</summary>
        public const int CURRENT_METADATA_VERSION = 1;

        public string PackId { get; set; }
        public string Digest { get; set; }
        public string Version { get; set; }
        public List<MaterialPackGroup> Groups { get; set; } = new();

        /// <summary>Display name from <c>extensions["opensekai.metadata"]</c>; null falls back to <see cref="PackId"/>.</summary>
        public string DisplayName { get; set; }
        public MaterialPackIcon Icon { get; set; }
        public MaterialPackPreset Preset { get; set; }
        public int MetadataVersion { get; set; }

        public string GroupReference(string groupId) => PackId + "/" + Digest + "/" + groupId;

        /// <summary>First characters of the digest, enough to tell two revisions apart on screen.</summary>
        [JsonIgnore]
        public string ShortDigest => Digest != null && Digest.Length >= 8 ? Digest.Substring(0, 8) : Digest;

        /// <summary>Splits a group reference (<c>packId/digest/groupId</c>); false for anything else.</summary>
        public static bool TryParseReference(string reference, out string packId, out string digest, out string groupId)
        {
            packId = digest = groupId = null;
            if (string.IsNullOrEmpty(reference)) return false;
            int first = reference.IndexOf('/');
            int second = first < 0 ? -1 : reference.IndexOf('/', first + 1);
            if (first <= 0 || second <= first + 1 || second == reference.Length - 1) return false;
            packId = reference.Substring(0, first);
            digest = reference.Substring(first + 1, second - first - 1);
            groupId = reference.Substring(second + 1);
            return groupId.IndexOf('/') < 0;
        }
    }

    public static partial class MaterialPackManifest
    {
        public const string METADATA_EXTENSION = "opensekai.metadata";
        public const string PRESET_EXTENSION = "opensekai.preset";

        // Lengths a pack may give its strings (X-C8): ids, names shown in the UI, anything else (paths too).
        private const int MAX_ID_LENGTH = 128;
        private const int MAX_NAME_LENGTH = 128;
        private const int MAX_TEXT_LENGTH = 512;

        private static readonly Regex _id = new(@"\A[a-z][a-z0-9.-]*\z");
        private static readonly Regex _reserved = new(@"^(con|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static InstalledMaterialPack Parse(string json, string digest,
            IReadOnlyDictionary<string, (string hash, MaterialPackWave wave)> media,
            IReadOnlyDictionary<string, (string hash, int width, int height)> images = null,
            IReadOnlyDictionary<string, string> cubismFiles = null)
        {
            JObject root;
            try
            {
                using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
                root = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (reader.Read()) throw Error(root, L.T("清单末尾有多余内容"));
            }
            catch (JsonException e) { throw new InvalidDataException(L.T("pack.json：{0}", e.Message), e); }
            if (Integer(root["schemaVersion"]) != 1) throw Error(root, L.T("不支持 schemaVersion {0}", root["schemaVersion"]));
            Fields(root, "schemaVersion", "packId", "version", "groups", "extensions");
            var pack = new InstalledMaterialPack { PackId = Id(root, "packId"), Version = Name(root, "version"), Digest = digest };
            CheckPath(pack.PackId);
            if (root["groups"] is not JArray groups || groups.Count == 0) throw Error(root, L.T("需要非空 groups 数组"));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var outfits = new HashSet<string>(StringComparer.Ordinal);
            var banks = new Dictionary<string, CompanionSpeech>();
            if (root["extensions"]?["opensekai.speech"] is JToken speech)
            {
                if (speech is not JObject sets || sets.Count is < 1 or > 64)
                    throw Error(speech, L.T("语音库配置无效"));
                foreach (var property in sets.Properties())
                {
                    if (string.IsNullOrWhiteSpace(property.Name) || property.Name.Length > 96 ||
                        property.Value is not JObject bank || bank["clips"] is not JArray clips || clips.Count is < 1 or > 255)
                        throw Error(property, L.T("语音库配置无效"));
                    Fields(bank, "characterId", "clips");
                    CompanionVoice[] entries;
                    try { entries = clips.ToObject<CompanionVoice[]>(); }
                    catch (JsonException) { throw Error(bank, L.T("语音库配置无效")); }
                    foreach (var voice in entries)
                        if (voice?.Valid() != true || !media.TryGetValue(CompanionScript.ClipFile(voice.Clip), out var wav) ||
                            wav.hash != voice.Clip) throw Error(bank, L.T("语音索引无效或 WAV 校验失败"));
                    banks.Add(property.Name, new CompanionSpeech { Id = property.Name, CharacterId = Id(bank, "characterId"), Clips = entries });
                }
            }
            foreach (JToken element in groups)
            {
                if (element is not JObject group) throw Error(element, L.T("需要资源组对象"));
                var result = new MaterialPackGroup { Id = Id(group, "id") };
            if (!ids.Add(result.Id)) throw Error(group, L.T("重复组 ID {0}", result.Id));
                if (group["displayName"] != null) result.DisplayName = Name(group, "displayName");
                result.Category = Required(group, "category");
                if (!MaterialCategories.IsKnown(result.Category)) throw Error(group, L.T("不支持的类别 {0}", result.Category));
                if (result.Category == "background")
                {
                    Fields(group, "id", "category", "displayName", "layers", "preferVideo", "extensions");
                    if (group["layers"] is not JArray layers || layers.Count is < 1 or > MaterialBackgroundScene.MAX_LAYERS)
                        throw Error(group, L.T("背景需要 1–256 个图层"));
                    if (group["preferVideo"] != null && group["preferVideo"].Type != JTokenType.Boolean)
                        throw Error(group, L.T("preferVideo 需要布尔值"));
                    result.Background = new MaterialBackgroundScene { PreferVideo = (bool?)group["preferVideo"] ?? true,
                        Layers = layers.Select(layer => ParseBackgroundLayer(layer, images, false)).ToArray() };
                    pack.Groups.Add(result);
                    continue;
                }
                Fields(group, "id", "category", "displayName", "slots", "layout", "templateSet", "extensions");
                int? templateSet = null;
                if (group.TryGetValue("templateSet", out var template))
                {
                    templateSet = Integer(template);
                    if (result.Category != "hitFx" || templateSet is not (1 or 2))
                        throw Error(template, L.T("templateSet 仅适用于 hitFx 组，可选 1 或 2"));
                }
                if (group.TryGetValue("layout", out var layout))
                {
                    if (result.Category != "combo" || layout is not JObject obj) throw Error(layout, L.T("需要连击布局对象"));
                    Fields(obj, "position", "scale", "digitsPosition", "burstPosition", "glowPosition");
                    result.Layout = new MaterialComboLayout { Position = Pair(obj, "position"), Scale = Pair(obj, "scale"),
                        DigitsPosition = Pair(obj, "digitsPosition"), BurstPosition = Pair(obj, "burstPosition"), GlowPosition = Pair(obj, "glowPosition") };
                    if (!result.Layout.IsValid()) throw Error(layout, L.T("连击布局数值越界"));
                }
                var companion = result.Category == MaterialCategories.HUD ? group["extensions"]?["opensekai.companion"] : null;
                var slots = group["slots"] as JObject;
            if (group["slots"] != null && slots == null || slots?.HasValues != true && result.Layout == null && companion == null)
                throw Error(group, L.T("需要槽位、连击布局或伙伴"));
                foreach (var property in slots?.Properties() ?? Enumerable.Empty<JProperty>())
                {
                    if (result.Category != "audio")
                    {
                        var sprite = ParseSprite(result.Category, property, images);
                        // Store the group default on each primary slot so per-slot overrides carry their template.
                        if (templateSet.HasValue && !MaterialHitFxSlots.IsTrail(property.Name)) sprite.TemplateSet = templateSet;
                        result.Sprites.Add(property.Name, sprite);
                        continue;
                    }
                    if (!MaterialPackAudio.HasSlot(property.Name) || property.Value is not JObject slot)
                        throw Error(property, L.T("未知槽位或槽位值无效"));
                    Fields(slot, "file", "loopFrames", "extensions");
                    string name = Required(slot, "file");
                    if (!media.TryGetValue(name, out var info)) throw Error(slot, L.T("找不到 WAV {0}", name));
                    if (MaterialPackAudio.IsDj(property.Name) && info.wave.Frames > info.wave.Rate)
                        throw Error(slot, L.T("未知槽位或槽位值无效"));
                    int start = 0, end = info.wave.Frames;
                    if (slot.TryGetValue("loopFrames", out var range))
                    {
                        if (!MaterialPackAudio.UsesLoop(property.Name) || range is not JArray frames || frames.Count != 2)
                            throw Error(range, L.T("此槽位需要有效的循环区间"));
                        start = Integer(frames[0]);
                        end = Integer(frames[1]);
                        if (start < 0 || start >= end || end > info.wave.Frames) throw Error(range, L.T("{0} 的循环采样帧越界", name));
                    }
                    result.Slots.Add(property.Name, new MaterialAudioSlot { File = name, Hash = info.hash,
                        Channels = info.wave.Channels, Frames = info.wave.Frames, Start = start, End = end });
                }
                if (group["extensions"]?["opensekai.voiceLibrary"] != null)
                    throw Error(group, L.T("请导入包含语音的 Live2D 角色包"));
                if (companion != null)
                {
                    if (companion is not JObject poses || poses[MaterialHudSlots.COMPANION_IDLE] == null)
                        throw Error(companion, L.T("伙伴需要待机图"));
                    foreach (var pose in poses.Properties())
                    {
                        if (!MaterialHudSlots.IsCompanion(pose.Name) || result.Sprites.ContainsKey(pose.Name))
                            throw Error(pose, L.T("未知或重复的伙伴槽位"));
                        result.Sprites.Add(pose.Name, ParseSprite("hud", pose, images));
                    }
                }
                if (result.Category == "hud" && group["extensions"]?["opensekai.companionScript"] is JToken script)
                {
                    if (script is not JObject obj || !result.Sprites.TryGetValue(MaterialHudSlots.COMPANION_IDLE, out var sprite))
                        throw Error(script, L.T("伙伴互动需要待机图和配置对象"));
                    Fields(obj, "events", "regions", "names", "characterId", "characterName", "costumeId", "backdrop", "ornament");
                    try { sprite.Script = obj.ToObject<CompanionScript>(); }
                    catch (Exception e) when (e is JsonException or FormatException or OverflowException)
                    {
                        throw Error(script, L.T("伙伴互动格式无效"));
                    }
                    if (!sprite.Script.Valid()) throw Error(script, L.T("伙伴互动或热区超出范围"));
                    string ornament = sprite.Script.Ornament;
                    if (ornament != null && (images == null ||
                        !images.TryGetValue(CompanionScript.OrnamentFile(ornament), out var art) ||
                        art.hash != ornament || art.width > 512 || art.height > 512))
                        throw Error(script, L.T("伙伴装饰需要有效的 512 像素以内 PNG"));
                    foreach (var option in sprite.Script.Events.Values.SelectMany(groupOptions => groupOptions))
                        if (option.Clip != null && (!media.TryGetValue(CompanionScript.ClipFile(option.Clip), out var clip) || clip.hash != option.Clip))
                            throw Error(script, L.T("找不到互动 WAV {0}", option.Clip));
                }
                if (result.Category == "hud" && group["extensions"]?["opensekai.companionModel"] is JToken model)
                {
                    if (model is not JObject spec || !result.Sprites.TryGetValue(MaterialHudSlots.COMPANION_IDLE, out var idle))
                        throw Error(model, L.T("伙伴模型需要待机图和模型对象"));
                    if (spec["crew"] != null) spec = ExpandCrew(spec);
                    Fields(spec, "file", "files", "motions", "idleStages", "sceneMotions", "speech", "resultsOnly", "continuousIdle");
                    idle.CompanionAsset = ParseCompanionAsset(spec, cubismFiles, images);
                    if (model["crew"] is JObject crew)
                    {
                        idle.CompanionAsset.Triggers = ParseTriggers(crew);
                        idle.CompanionAsset.SongStages = (string)crew["clock"] == "song";
                        if (!idle.CompanionAsset.IsValid()) throw CrewError(crew);
                    }
                    else idle.CompanionAsset.SongStages = idle.CompanionAsset.SceneMotions.Length > 0;
                    if (spec["resultsOnly"]?.Type is not (null or JTokenType.Boolean) ||
                        spec["continuousIdle"]?.Type is not (null or JTokenType.Boolean))
                        throw Error(spec, L.T("伙伴互动格式无效"));
                    idle.CompanionAsset.ResultsOnly = (bool?)spec["resultsOnly"] ?? false;
                    idle.CompanionAsset.ContinuousIdle = (bool?)spec["continuousIdle"] ?? false;
                    if (spec["speech"] is JToken route)
                    {
                        if (route is not JArray keys || keys.Count != 1 && keys.Count != idle.CompanionAsset.IdleStages.Length + 1) throw Error(route, L.T("语音库配置无效"));
                        idle.CompanionAsset.Speech = keys.Select(key =>
                        {
                            if (key.Type != JTokenType.String || !banks.TryGetValue((string)key, out var bank) ||
                                bank.CharacterId != idle.Script?.CharacterId) throw Error(key, L.T("语音库配置无效"));
                            return bank;
                        }).ToArray();
                    }
                }
                if (result.Sprites.TryGetValue(MaterialHudSlots.COMPANION_IDLE, out var outfit))
                {
                    if (outfit.CompanionAsset == null || outfit.Script?.CharacterId == null || outfit.Script.CostumeId == null)
                        throw Error(group, L.T("角色需要包内 Live2D 模型、角色 ID 和服装 ID"));
                    string key = outfit.Script.CharacterId + "/" + outfit.Script.CostumeId;
                    if (!outfits.Add(key)) throw Error(group, L.T("重复的角色服装：{0}", key));
                }
                pack.Groups.Add(result);
            }
            ParseExtensions(root, pack, images);
            pack.MetadataVersion = InstalledMaterialPack.CURRENT_METADATA_VERSION;
            return pack;
        }

        private static MaterialCompanionAsset ParseCompanionAsset(JObject spec, IReadOnlyDictionary<string, string> files,
            IReadOnlyDictionary<string, (string hash, int width, int height)> images)
        {
            var asset = new MaterialCompanionAsset { File = Required(spec, "file") };
            if (spec["files"] is not JArray names || names.Count is < 2 or > MaterialCompanionAsset.MAX_FILES)
                throw Error(spec, L.T("需要列出伙伴模型的文件"));
            long textureBytes = 0;
            foreach (var item in names)
            {
                if (item.Type != JTokenType.String) throw Error(item, L.T("需要模型文件路径"));
                string path = (string)item;
                CheckPath(path);
                string hash;
                if (images != null && images.TryGetValue(path, out var image))
                {
                    hash = image.hash;
                    textureBytes += (long)image.width * image.height * 4;
                }
                else if (files == null || !files.TryGetValue(path, out hash))
                    throw Error(item, L.T("找不到模型文件 {0}", path));
                if (!asset.Files.TryAdd(path, hash)) throw Error(item, L.T("模型文件重复 {0}", path));
            }
            if (textureBytes > MaterialPackResolver.MAX_TOTAL_TEXTURE_BYTES)
                throw Error(spec, L.T("模型贴图超出解码预算"));
            if (spec["idleStages"] != null)
            {
                if (spec["idleStages"] is not JArray stages || stages.Count > 8)
                    throw Error(spec, L.T("待机阶段最多 8 组"));
                asset.IdleStages = new MaterialCompanionMotion[stages.Count];
                for (int i = 0; i < stages.Count; i++)
                {
                    if (stages[i] is not JObject stage) throw Error(stages[i], L.T("需要待机阶段对象"));
                    Fields(stage, "entry", "loop", "exit");
                    asset.IdleStages[i] = new MaterialCompanionMotion
                    {
                        Entry = stage["entry"] == null ? null : Required(stage, "entry"),
                        Exit = stage["exit"] == null ? null : Required(stage, "exit"),
                        Loop = Required(stage, "loop")
                    };
                }
            }
            if (spec["motions"] != null) asset.Motions = ParseActions(spec["motions"]);
            if (spec["sceneMotions"] != null)
            {
                if (spec["sceneMotions"] is not JArray sets || sets.Count < 1 ||
                    sets.Count != 1 && sets.Count != asset.IdleStages.Length + 1)
                    throw Error(spec, L.T("模型文件或动作映射无效"));
                asset.SceneMotions = sets.Select(ParseActions).ToArray();
            }

            static Dictionary<string, MaterialCompanionMotion> ParseActions(JToken token)
            {
                var actions = new Dictionary<string, MaterialCompanionMotion>(StringComparer.Ordinal);
                if (token is not JObject motions) throw Error(token, L.T("需要陪伴动作对象"));
                foreach (var pose in motions.Properties())
                {
                    if (pose.Value is not JObject motion) throw Error(pose, L.T("需要进入或循环动作"));
                    Fields(motion, "entry", "loop", "expression", "exit");
                    actions.Add(pose.Name, new MaterialCompanionMotion
                    {
                        Exit = motion["exit"] == null ? null : Required(motion, "exit"),
                        Entry = motion["entry"] == null ? null : Required(motion, "entry"),
                        Loop = motion["loop"] == null ? null : Required(motion, "loop"),
                        Expression = motion["expression"] == null ? null : Required(motion, "expression")
                    });
                }
                return actions;
            }
            if (!asset.IsValid()) throw Error(spec, L.T("模型文件或动作映射无效"));
            return asset;
        }

        /// <summary>
        /// Reads the pack's display name, icon and preset from the root <c>extensions</c> object.
        /// Other namespaces there stay free for other tools; the two of this game are checked as
        /// strictly as the rest of the manifest, so a typo is reported instead of ignored.
        /// </summary>
        private static void ParseExtensions(JObject root, InstalledMaterialPack pack,
            IReadOnlyDictionary<string, (string hash, int width, int height)> images)
        {
            if (root["extensions"] is not JObject extensions) return;
            if (extensions.TryGetValue(METADATA_EXTENSION, out var metadataToken))
            {
                if (metadataToken is not JObject metadata) throw Error(metadataToken, L.T("需要元数据对象"));
                Fields(metadata, "displayName", "icon", "extensions");
                if (metadata["displayName"] != null) pack.DisplayName = Name(metadata, "displayName").Trim();
                if (metadata["icon"] != null)
                {
                    string file = Required(metadata, "icon");
                    CheckPath(file);
                    if (images == null || !images.TryGetValue(file, out var image)) throw Error(metadata["icon"], L.T("找不到图标 PNG {0}", file));
                    pack.Icon = new MaterialPackIcon { File = file, Hash = image.hash, Width = image.width, Height = image.height };
                }
            }
            if (extensions.TryGetValue(PRESET_EXTENSION, out var presetToken))
            {
                if (presetToken is not JObject presetObject) throw Error(presetToken, L.T("需要预设对象"));
                Fields(presetObject, "name", "categories", "extensions");
                var preset = new MaterialPackPreset { Name = Name(presetObject, "name").Trim() };
                if (presetObject["categories"] is not JObject categories) throw Error(presetObject, L.T("预设需要 categories 对象"));
                foreach (var property in categories.Properties())
                {
                    if (property.Value is not JObject category) throw Error(property, L.T("需要类别对象"));
                    Fields(category, "groups", "builtinSet", "overrides", "extensions");
                    var value = new MaterialPresetCategory();
                    if (category["groups"] != null)
                    {
                        if (category["groups"] is not JArray groups) throw Error(category["groups"], L.T("groups 需要数组"));
                        foreach (var group in groups)
                        {
                            if (group.Type != JTokenType.String) throw Error(group, L.T("需要组 ID"));
                            value.Groups.Add((string)group);
                        }
                    }
                    if (category["builtinSet"] != null) value.BuiltinSet = Integer(category["builtinSet"]);
                    if (category.TryGetValue("overrides", out var overridesToken))
                    {
                        if (property.Name != MaterialCategories.AUDIO || overridesToken is not JObject overrides)
                            throw Error(overridesToken, L.T("overrides 仅适用于音效类别，且必须是对象"));
                        foreach (var slot in overrides.Properties())
                        {
                            if (slot.Value.Type is not (JTokenType.Null or JTokenType.String))
                                throw Error(slot, L.T("需要本包音效组 ID 或 null"));
                            value.Overrides.Add(slot.Name, (string)slot.Value);
                        }
                    }
                    preset.Categories.Add(property.Name, value);
                }
                pack.Preset = preset;
                MaterialPresets.Validate(pack);
            }
        }

        internal static bool HasSpriteSlot(string category, string slot) => category switch
        {
            MaterialCategories.DJ => MaterialCategories.DjSlots.Contains(slot) || MaterialCategories.DjParts.Contains(slot),
            "combo" => MaterialComboSlots.HasSlot(slot),
            "judgment" => MaterialJudgmentSlots.HasSlot(slot),
            "notes" => MaterialNoteSlots.HasSlot(slot),
            "resultFx" => MaterialResultFxSlots.HasSlot(slot),
            "hud" => MaterialHudSlots.HasSlot(slot),
            "lane" => MaterialLaneSlots.HasSlot(slot),
            "hitFx" => MaterialHitFxSlots.HasSlot(slot),
            _ => false
        };

        private static MaterialSpriteSlot ParseSprite(string category, JProperty property, IReadOnlyDictionary<string, (string hash, int width, int height)> images)
        {
            bool known = HasSpriteSlot(category, property.Name);
            if (!known || property.Value is not JObject slot)
                throw Error(property, L.T("{0} 槽位或槽位值无效", category));
            if (MaterialSpriteSlot.IsLayout(property.Name))
            {
                Fields(slot, "position", "scale", "extensions");
                var layout = new MaterialSpriteSlot { Position = Pair(slot, "position"), Scale = Pair(slot, "scale") };
                if (!layout.IsValid(property.Name)) throw Error(slot, L.T("布局数值无效"));
                return layout;
            }
            if (category == "hitFx")
            {
                if (!MaterialHitFxSlots.IsTrail(property.Name) && slot["kind"]?.Type == JTokenType.String && (string)slot["kind"] == "sequence")
                    return ParseSequence(property.Name, slot, images);
                if (MaterialHitFxSlots.IsTrail(property.Name)) Fields(slot, "file", "extensions");
                else Fields(slot, "file", "scale", "position", "extensions");
            }
            else if (category == "resultFx")
            {
                if (MaterialResultFxSlots.IsEvent(property.Name))
                {
                    if (Required(slot, "kind") != "sequence") throw Error(slot, L.T("结算演出需要 sequence"));
                    return ParseSequence(property.Name, slot, images);
                }
                if (MaterialResultFxSlots.IsTexture(property.Name)) Fields(slot, "file", "extensions");
                else if (property.Name == MaterialResultFxSlots.BACKGROUND) Fields(slot, "file", "rect", "pivot", "size", "scale", "position", "extensions");
                else Fields(slot, "file", "rect", "pivot", "size", "scale", "extensions");
            }
            else if (category == "hud")
            {
                if (MaterialHudSlots.IsRing(property.Name)) Fields(slot, "file", "scale", "position", "extensions");
                else Fields(slot, "file", "rect", "pivot", "size", "scale", "position", "border", "drawMode", "extensions");
            }
            else if (category == MaterialCategories.DJ) Fields(slot, "file", "extensions");
            else if (category == "lane") Fields(slot, "file", "rect", "pivot", "size", "scale", "position", "extensions");
            else if (category == "notes")
            {
                if (MaterialNoteSlots.IsLine(property.Name)) Fields(slot, "file", "scale", "position", "extensions");
                else Fields(slot, "file", "rect", "pivot", "scale", "position", "extensions");
            }
            else Fields(slot, "file", "rect", "pivot", "scale", "size", "position", "offset", "advance", "opacity", "extensions");
            string file = Required(slot, "file");
            if (images == null || !images.TryGetValue(file, out var image)) throw Error(slot, L.T("找不到 PNG {0}", file));
            var sprite = new MaterialSpriteSlot { File = file, Hash = image.hash, Width = image.width, Height = image.height,
                Rect = new[] { 0, 0, image.width, image.height } };
            if (slot["rect"] is JToken rect)
            {
                if (rect is not JArray items || items.Count != 4) throw Error(rect, L.T("需要 [x,y,w,h]"));
                if (category == "notes") sprite.NoteSlice = items.Select(Number).ToArray();
                else sprite.Rect = items.Select(Integer).ToArray();
            }
            if (slot["drawMode"] != null) sprite.DrawMode = Required(slot, "drawMode");
            sprite.Border = Numbers(slot, "border", 4);
            sprite.Pivot = Pair(slot, "pivot");
            sprite.Scale = Pair(slot, "scale");
            sprite.Size = Pair(slot, "size");
            sprite.Position = Pair(slot, "position");
            sprite.Offset = Pair(slot, "offset");
            if (slot["opacity"] != null) sprite.Opacity = Number(slot["opacity"]);
            if (slot["advance"] != null) sprite.Advance = Number(slot["advance"]);
            if (!sprite.IsValid(property.Name)) throw Error(slot, L.T("切片或布局数值越界"));
            return sprite;

        }

        private static MaterialBackgroundLayer ParseBackgroundLayer(JToken token, IReadOnlyDictionary<string, (string hash, int width, int height)> images, bool mask)
        {
            if (token is not JObject obj) throw Error(token, L.T("需要背景图层对象"));
            string type = mask ? "image" : Required(obj, "type");
            if (mask) Fields(obj, "file", "rect", "size", "scale", "position", "pivot", "rotation", "depth", "cutoff", "extensions");
            else if (type == "image") Fields(obj, "type", "file", "rect", "size", "scale", "position", "pivot", "rotation", "depth", "fit", "color", "mask", "flipX", "flipY", "extensions");
            else if (type == "jacket") Fields(obj, "type", "size", "scale", "position", "pivot", "rotation", "depth", "fit", "color", "mask", "flipX", "flipY", "extensions");
            else throw Error(obj, L.T("图层类型需要 image 或 jacket"));
            var layer = new MaterialBackgroundLayer { Type = type, Size = Pair(obj, "size"), Scale = Pair(obj, "scale"),
                Position = Pair(obj, "position"), Pivot = Pair(obj, "pivot"), Fit = obj["fit"] == null ? null : Required(obj, "fit"),
                Depth = obj["depth"] == null ? 0 : Number(obj["depth"]), Rotation = Numbers(obj, "rotation", 3),
                FlipX = Flag(obj, "flipX"), FlipY = Flag(obj, "flipY"), Color = Numbers(obj, "color", 4), Cutoff = obj["cutoff"] == null ? .5f : Number(obj["cutoff"]) };
            if (!mask && obj["extensions"]?["opensekai.motion"] is JToken motion)
            {
                if (motion is not JObject settings) throw Error(motion, L.T("背景动效需要对象"));
                Fields(settings, "period", "phase", "orbit", "roll");
                layer.Motion = new MaterialBackgroundMotion
                {
                    Period = Number(settings["period"]),
                    Phase = settings["phase"] == null ? 0f : Number(settings["phase"]),
                    Orbit = Pair(settings, "orbit"),
                    Roll = settings["roll"] == null ? 0f : Number(settings["roll"])
                };
            }
            if (type == "image")
            {
                string path = Required(obj, "file");
                if (images == null || !images.TryGetValue(path, out var image)) throw Error(obj, L.T("找不到 PNG {0}", path));
                layer.Image = new MaterialSpriteSlot { File = path, Hash = image.hash, Width = image.width, Height = image.height,
                    Rect = obj["rect"] == null ? new[] { 0, 0, image.width, image.height } : Integers(obj, "rect", 4), Pivot = layer.Pivot };
            }
            if (obj["mask"] is JArray masks)
            {
                if (masks.Count is < 1 or > 16) throw Error(masks, L.T("一层可使用 1–16 个遮罩"));
                layer.Masks = masks.Select(m => ParseBackgroundLayer(m, images, true)).ToArray();
            }
            else if (obj["mask"] != null) layer.Masks = new[] { ParseBackgroundLayer(obj["mask"], images, true) };
            if (!layer.IsValid(mask)) throw Error(obj, L.T("背景图层切片或布局数值越界"));
            return layer;
        }

        private static bool Flag(JObject obj, string field) => obj[field] == null ? false :
            obj[field].Type == JTokenType.Boolean ? (bool)obj[field] : throw Error(obj[field], L.T("需要布尔值"));

        private static float[] Numbers(JObject obj, string field, int count)
        {
            if (obj[field] == null) return null;
            if (obj[field] is not JArray array || array.Count != count) throw Error(obj[field], L.N("需要 {0} 个数值", "需要 {0} 个数值", count));
            return array.Select(Number).ToArray();
        }

        private static MaterialSpriteSlot ParseSequence(string key, JObject slot,
            IReadOnlyDictionary<string, (string hash, int width, int height)> images)
        {
            Fields(slot, "kind", "layers", "position", "scale", "extensions");
            if (slot["layers"] is not JArray items || items.Count is < 1 or > 8) throw Error(slot, L.T("序列需要 1–8 层"));
            var layers = new List<MaterialEffectLayer>();
            foreach (var item in items)
            {
                if (item is not JObject layer) throw Error(item, L.T("需要序列层对象"));
                Fields(layer, "file", "anchor", "size", "scale", "offset", "pivot", "frames", "loopFrameRange", "extensions");
                string anchor = MaterialResultFxSlots.IsEvent(key) || key == "hitFx.screen.damage" ? "center" : "hit";
                if (layer["anchor"] != null && Required(layer, "anchor") != anchor) throw Error(layer, L.T("此槽的锚点为 {0}", anchor));
                string file = Required(layer, "file");
                if (images == null || !images.TryGetValue(file, out var image)) throw Error(layer, L.T("找不到 PNG {0}", file));
                if (layer["frames"] is not JArray frames || frames.Count is < 1 or > 256) throw Error(layer, L.T("需要 1–256 帧"));
                var parsed = new MaterialEffectLayer { File = file, Hash = image.hash, Width = image.width, Height = image.height,
                    Pivot = Pair(layer, "pivot"), Offset = Pair(layer, "offset"), Size = Pair(layer, "size"), Scale = Pair(layer, "scale"),
                    Frames = frames.Select(frame =>
                    {
                        if (frame is not JObject f) throw Error(frame, L.T("需要帧对象"));
                        Fields(f, "rect", "durationMs");
                        return new MaterialEffectFrame { Rect = Integers(f, "rect", 4), DurationMs = Integer(f["durationMs"]) };
                    }).ToArray(),
                    LoopFrameRange = layer["loopFrameRange"] == null ? null : Integers(layer, "loopFrameRange", 2) };
                if (!parsed.IsValid(key)) throw Error(layer, L.T("序列帧、循环或布局越界"));
                layers.Add(parsed);
            }
            var first = layers[0];
            var result = new MaterialSpriteSlot { File = first.File, Hash = first.Hash, Width = first.Width, Height = first.Height,
                Rect = new[] { 0, 0, first.Width, first.Height }, Layers = layers.ToArray(),
                Position = Pair(slot, "position"), Scale = Pair(slot, "scale") };
            if (!result.IsValid(key)) throw Error(slot, L.T("序列布局越界"));
            return result;
        }

        private static int[] Integers(JObject obj, string field, int count)
        {
            if (obj[field] is not JArray array || array.Count != count) throw Error(obj, L.N("{1} 需要 {0} 个整数", "{1} 需要 {0} 个整数", count, field));
            return array.Select(Integer).ToArray();
        }

        private static float[] Pair(JObject obj, string field)
        {
            if (obj[field] == null) return null;
            if (obj[field] is not JArray values || values.Count != 2) throw Error(obj[field], L.T("需要两个数值"));
            return values.Select(Number).ToArray();
        }

        private static InvalidDataException CrewError(JToken token) => Error(token, L.T("模型文件或动作映射无效"));

        private static float Number(JToken token)
        {
            if (token.Type is not (JTokenType.Float or JTokenType.Integer)) throw Error(token, L.T("需要有限数值"));
            double value = (double)token;
            if (double.IsNaN(value) || Math.Abs(value) > float.MaxValue) throw Error(token, L.T("需要有限数值"));
            return (float)value;
        }

        internal static void CheckPath(string path)
        {
            // Unicode normalization is not checked: macOS stores names decomposed (NFD), and such a
            // name is as valid as any other; the manifest only has to spell it the same way (X-C7).
            if (string.IsNullOrEmpty(path) || path.Length > 512 ||
                path.Any(c => c < 32 || "\\:\"*?<>|".Contains(c)))
                throw new InvalidDataException(L.T("无效的资源包路径 {0}", path));
            foreach (string part in path.Split('/'))
                if (part.Length == 0 || part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal) || _reserved.IsMatch(part))
                    throw new InvalidDataException(L.T("无效的资源包路径 {0}", path));
        }

        private static void Fields(JObject obj, params string[] allowed)
        {
            foreach (var field in obj.Properties())
                if (!allowed.Contains(field.Name) || field.Name == "extensions" && field.Value.Type != JTokenType.Object)
                    throw Error(field, L.T("未知字段或无效的扩展数据"));
        }

        private static string Id(JObject obj, string key)
        {
            string value = Required(obj, key);
            if (value.Length > MAX_ID_LENGTH || !_id.IsMatch(value)) throw Error(obj[key], L.T("无效 ID"));
            return value;
        }

        /// <summary>
        /// A non-blank string of at most <see cref="MAX_TEXT_LENGTH"/> characters: names and versions are
        /// drawn on every row of the pack page and copied into the index, so a pack cannot make them huge (X-C8).
        /// </summary>
        private static string Required(JObject obj, string key)
        {
            if (obj[key]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)obj[key])) throw Error(obj, L.T("需要字符串 {0}", key));
            string value = (string)obj[key];
            if (value.Length > MAX_TEXT_LENGTH) throw Error(obj[key], L.N("{1} 超过 {0} 个字符", "{1} 超过 {0} 个字符", MAX_TEXT_LENGTH, key));
            return value;
        }

        /// <summary>A name or version shown in the UI: <see cref="Required"/>, and at most <see cref="MAX_NAME_LENGTH"/> characters.</summary>
        private static string Name(JObject obj, string key)
        {
            string value = Required(obj, key);
            if (value.Length > MAX_NAME_LENGTH) throw Error(obj[key], L.N("{1} 超过 {0} 个字符", "{1} 超过 {0} 个字符", MAX_NAME_LENGTH, key));
            return value;
        }

        private static int Integer(JToken value) => value?.Type == JTokenType.Integer && int.TryParse(value.ToString(), out int number)
            ? number : throw Error(value, L.T("需要整数"));

        private static InvalidDataException Error(JToken token, string message) =>
            // L10N: {0} is where in pack.json the error is, {1} what is wrong there.
            new(L.T("pack.json {0}：{1}", token?.Path, message));
    }
}
