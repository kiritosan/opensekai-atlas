using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using Sekai;
using Sekai.Live;
using UnityEngine;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.Playback
{
    // Only validated bytes are shared. Each stage owns its decoded Unity objects.
    internal sealed class CompanionByteCache
    {
        private readonly Dictionary<string, byte[]> _items = new();
        private readonly Queue<string> _order = new();
        private readonly int _limit;
        private int _size;

        internal CompanionByteCache(int bytes) => _limit = bytes;

        internal byte[] Read(string path, string hash)
        {
            lock (_items)
                if (_items.TryGetValue(hash, out var hit)) return hit;
            var data = MaterialPackArchive.ReadVerified(path, hash);
            if (data.Length > _limit) return data;
            lock (_items)
            {
                if (_items.ContainsKey(hash)) return data;
                while (_size + data.Length > _limit || _items.Count >= 64)
                {
                    string key = _order.Dequeue();
                    _size -= _items[key].Length;
                    _items.Remove(key);
                }
                _items.Add(hash, data);
                _order.Enqueue(hash);
                _size += data.Length;
            }
            return data;
        }

        internal void Clear()
        {
            lock (_items)
            {
                _items.Clear();
                _order.Clear();
                _size = 0;
            }
        }
    }

    internal static class CompanionMediaCache
    {
        internal static CompanionByteCache Voice { get; } = new(2 << 20);
        internal static CompanionByteCache Model { get; } = new(6 << 20);
        internal static CompanionByteCache Texture { get; } = new(4 << 20);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Clear();
            Application.lowMemory -= Clear;
            Application.lowMemory += Clear;
        }

        internal static void Clear()
        {
            Voice.Clear();
            Model.Clear();
            Texture.Clear();
        }
    }

    internal sealed class MaterialAudioPreparation
    {
        private readonly bool _cachePreview;
        private readonly IReadOnlyList<MaterialAudioBinding> _bindings;
        private readonly IReadOnlyList<MaterialSpriteBinding> _sprites;
        internal LiveMaterialAudio Audio { get; }
        // Legacy imports assigned track-complete announcements to combo/break cues.
        internal static bool IsCrew(string source) => source?.StartsWith("local.sdvx.", StringComparison.Ordinal) == true;

        internal static bool IncludeVoice(string source, string slot, bool preview)
        {
            if (slot is MaterialPackAudio.COMPANION_COMBO or MaterialPackAudio.COMPANION_COMBO_ALT or MaterialPackAudio.COMPANION_BREAK)
                return !IsCrew(source);
            return preview || slot is not (MaterialPackAudio.COMPANION_HELLO or MaterialPackAudio.COMPANION_COACH or MaterialPackAudio.COMPANION_MEMORY);
        }

        // In the early numbered imports a change was bound to the preceding loop.
        // Correct only the two known layouts. Never edit cached or installed manifests.
        internal static MaterialCompanionAsset RepairStagePairs(string costume, MaterialCompanionAsset model)
        {
            if (model == null || !model.Motions.TryGetValue("fullCombo", out var finish)) return null;
            // Only the entrance and finale exist in this import. Keep the entrance's last
            // frame until completion instead of looping a transformation with a visible seam.
            if (costume == "usagi-saihate-game" && !model.Motions.ContainsKey("idle") &&
                model.Motions.TryGetValue("hello", out var greeting) && greeting.Entry != null &&
                finish.Entry != null && greeting.Entry != finish.Entry)
            {
                var motions = model.Motions.ToDictionary(pair => pair.Key, pair => pair.Value);
                motions["idle"] = new MaterialCompanionMotion { Entry = greeting.Entry, Exit = finish.Entry };
                return new MaterialCompanionAsset
                {
                    File = model.File, Files = model.Files, TextureBytes = model.TextureBytes,
                    Motions = motions, IdleStages = model.IdleStages
                };
            }
            var sequence = model.IdleStages;
            MaterialCompanionMotion Pair(string entry, int target) => new() { Entry = entry, Loop = sequence[target].Loop };
            MaterialCompanionMotion[] paired;
            if (costume is "rasis-hexathlon-game" or "rasis-hexathlon-bpl" &&
                sequence.Length == 3 && sequence[2].Entry == null && finish.Entry != null)
            {
                // 09 → 10, 11 → 12, 13 → 14.
                paired = new[] { Pair(finish.Entry, 0), Pair(sequence[0].Entry, 1), Pair(sequence[1].Entry, 2) };
            }
            else if (costume is "left-right-hexathlon-game" or "left-right-hexathlon-bpl" &&
                sequence.Length == 8 && sequence[0].Entry == null && sequence[0].Loop == finish.Loop &&
                sequence[6].Entry == null && sequence[7].Entry == null &&
                model.Motions.TryGetValue("celebrate", out var first))
            {
                // Interleaved right/left tracks. Never join a change to the other performer's loop.
                // The missing 05 and 11 transitions use the player's blend instead.
                paired = new[] { Pair(first.Entry, 0), Pair(null, 1), Pair(null, 2), Pair(sequence[2].Entry, 3),
                    Pair(null, 4), Pair(null, 5), Pair(sequence[4].Entry, 6), Pair(sequence[5].Entry, 7) };
            }
            else return null;
            return new MaterialCompanionAsset
            {
                File = model.File, Files = model.Files, Motions = model.Motions,
                TextureBytes = model.TextureBytes, IdleStages = paired
            };
        }

        private readonly MaterialPackStore _voiceStore;
        private readonly bool _homePreview;
        internal string PerformanceKey { get; private set; }
        internal int StageCount { get; private set; }
        internal string CompanionKey { get; }
        private readonly IReadOnlyList<MaterialSpriteBinding> _judgmentSprites;
        private readonly IReadOnlyList<MaterialSpriteBinding> _hitSprites;
        private readonly IReadOnlyList<MaterialSpriteBinding> _noteSprites;
        private readonly IReadOnlyList<MaterialSpriteBinding> _laneSprites;
        private readonly MaterialBackgroundBinding _background;
        internal LiveBackgroundSkin Background { get; private set; }
        private readonly IReadOnlyList<MaterialSpriteBinding> _hudSprites;
        private readonly IReadOnlyList<MaterialSpriteBinding> _resultSprites;
        internal LiveResultEffectSkin ResultFx { get; }
        internal LiveHudSkin Hud { get; }
        internal LiveSpriteSkin Lane { get; }
        internal LiveNoteSkin Notes { get; }
        internal LiveHitEffectSkin HitFx { get; }
        internal LiveSpriteSkin Judgment { get; }
        internal LiveComboSkin Combo { get; }

        /// <summary>The built-in fallback sets fixed for this live, merged into its settings snapshot.</summary>
        internal MaterialBuiltinSelection Builtin { get; }

        /// <summary>A live's preparation: holds the store until the live's audio is released.</summary>
        internal MaterialAudioPreparation(MaterialPackStore store) : this(store.Capture(), store.Release)
        {
            _voiceStore = store;
            LiveHudSkin.TakeCompletedStage(null);
        }

        /// <summary>
        /// Prepares <paramref name="bindings"/>; <paramref name="release"/> runs when the audio is
        /// disposed (null for the resource pack page's demo, which holds nothing).
        /// </summary>
        internal MaterialAudioPreparation(MaterialPackBindings bindings, Action release, bool homePreview = false)
        {
            CompanionKey = OpenSekai.App.Library.CompanionBook.Identity(bindings);
            _homePreview = homePreview;
            _cachePreview = homePreview && SystemInfo.systemMemorySize > 4096;
            _bindings = bindings.Audio.Where(x => IncludeVoice(x.Source, x.Slot, homePreview)).ToArray();
            _sprites = bindings.Combo;
            var layout = bindings.ComboLayout;
            _judgmentSprites = bindings.Judgment;
            _hitSprites = bindings.HitFx;
            _noteSprites = bindings.Notes;
            _laneSprites = bindings.Lane;
            _background = bindings.Background;
            _hudSprites = homePreview ? bindings.Hud : bindings.Hud.Where(x => x.Slot is not
                (MaterialHudSlots.COMPANION_HELLO or MaterialHudSlots.COMPANION_COACH or MaterialHudSlots.COMPANION_MEMORY)).ToArray();
            _resultSprites = bindings.ResultFx;
            // The bindings were taken under one lock, so the sets match the groups.
            Builtin = bindings.Builtin.Copy();
            if (_resultSprites.Any(x => x.Source != null)) ResultFx = new LiveResultEffectSkin();
            if (_hudSprites.Any(x => x.Source != null)) Hud = new LiveHudSkin();
            if (_background?.Source != null) Background = new LiveBackgroundSkin(_background.Media);
            if (_laneSprites.Any(x => x.Source != null)) Lane = new LiveSpriteSkin();
            if (_noteSprites.Any(x => x.Source != null)) Notes = new LiveNoteSkin();
            if (_hitSprites.Any(x => x.Source != null)) HitFx = new LiveHitEffectSkin();
            if (_judgmentSprites.Any(x => x.Source != null)) Judgment = new LiveSpriteSkin();
            if (layout != null || _sprites.Any(x => x.Source != null)) Combo = new LiveComboSkin(layout);
            Audio = new LiveMaterialAudio(release);
        }

        internal async Task PrepareAsync(List<string> diagnostics, CancellationToken token, LiveSettingData settings = null, string galleryChart = null)
        {
            if (Hud != null)
            {
                foreach (var binding in _hudSprites.Where(b => b.Source != null && MaterialHudSlots.IsLayout(b.Slot)))
                    Hud.BindLayout(binding.Slot, binding.Media);
                var hudArt = _hudSprites.Where(b => !MaterialHudSlots.IsLayout(b.Slot) &&
                    (settings?.CompanionLiveVisible != false || !MaterialHudSlots.IsCompanion(b.Slot))).ToArray();
                var companion = hudArt.FirstOrDefault(b => b.Source != null && b.Slot == MaterialHudSlots.COMPANION_IDLE);
                if (companion != null)
                {
                    byte[] ReadFile(string path, string hash) =>
                        _cachePreview ? (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                            ? CompanionMediaCache.Texture : CompanionMediaCache.Model).Read(Path.Combine(companion.PackRoot, path), hash)
                            : MaterialPackArchive.ReadVerified(Path.Combine(companion.PackRoot, path), hash);
                    var idle = companion.Media;
                    var model = idle.CompanionAsset;
                    bool useModel = (settings ?? new LiveSettingData()).UseCompanionModel(model != null || idle.CompanionModel != null);
                    IReadOnlyDictionary<string, byte[]> files = null;
                    if (useModel && model != null)
                    {
                        if (LiveCompanionModel.PackLoader == null)
                            diagnostics.Add(L.T("当前安装包无法加载外置 Live2D 模型。将尝试使用待机图。"));
                        else
                        {
                            try
                            {
                                files = await Task.Run(() => model.Files.ToDictionary(entry => entry.Key, entry =>
                                {
                                    token.ThrowIfCancellationRequested();
                                    return ReadFile(entry.Key, entry.Value);
                                }, StringComparer.Ordinal), token);
                            }
                            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                            {
                                diagnostics.Add(L.T("伙伴模型读取失败：{0}", e.Message));
                            }
                        }
                    }
                    bool crew = IsCrew(companion.Source);
                    bool performance = model?.IdleStages.Length > 0 || crew && companion.Source.EndsWith(".fixed", StringComparison.Ordinal);
                    if (model?.IdleStages.Length > 0 &&
                        InstalledMaterialPack.TryParseReference(companion.Source, out var packId, out _, out var group))
                    {
                        PerformanceKey = packId + "/" + group;
                        StageCount = model.IdleStages.Length;
                        if (!_homePreview)
                        {
                            try
                            {
                                var saved = OpenSekai.App.Library.PlayerProfileStore.Local.ReadCompanions()
                                    .SettingsFor(CompanionKey).ForOutfit(PerformanceKey, StageCount);
                                Hud.InitialStage = saved.Start;
                                Hud.PerformanceMode = saved.Mode;
                            }
                            catch (Exception error) { diagnostics.Add(L.T("伙伴演出设置读取失败 · {0}", error.Message)); }
                        }
                    }
                    Hud.CompanionSource = companion.Source;
                    if (crew && _voiceStore != null && settings?.CompanionVoiceEnabled == true && settings.CompanionVoiceVolume > 0)
                        await PrepareCrewAsync(companion.Source, idle.Script, settings.CompanionInteraction == LiveSettingData.InteractionStyle.Active, diagnostics, token);
                    var repaired = crew || performance ? RepairStagePairs(idle.Script?.CostumeId, model) : null;
                    Hud.BindCompanionModel(idle, files, crew, performance || repaired != null, repaired);
                    if (useModel) hudArt = hudArt.Where(b => b.Slot == MaterialHudSlots.COMPANION_IDLE || !MaterialHudSlots.IsCompanion(b.Slot)).ToArray();
                }
                await PrepareSpritesAsync(hudArt, Hud, diagnostics, token);
            }
            LiveBackgroundSkin gallery = null;
            if (!string.IsNullOrEmpty(galleryChart))
            {
                try { gallery = await BackgroundGallery.ForChart(galleryChart, token); }
                catch (OperationCanceledException) { throw; }
                catch (Exception error) { diagnostics.Add(L.T("图库背景不可用，已恢复默认 · {0}", error.Message)); }
            }
            if (gallery != null)
            {
                Background?.Dispose();
                Background = gallery;
            }
            else if (Background != null) await PrepareSpritesAsync(_background.Images().ToArray(), Background, diagnostics, token);
            await PrepareSpritesAsync(_laneSprites, Lane, diagnostics, token);
            await PrepareSpritesAsync(_noteSprites, Notes, diagnostics, token);
            await PrepareSpritesAsync(_sprites, Combo, diagnostics, token);
            await PrepareSpritesAsync(_judgmentSprites, Judgment, diagnostics, token);
            if (HitFx != null) await PrepareEffectsAsync(_hitSprites, HitFx, diagnostics, token);
            if (ResultFx != null)
            {
                foreach (var binding in _resultSprites.Where(b => b.Source != null && MaterialResultFxSlots.IsLayout(b.Slot)))
                    ResultFx.BindLayout(binding.Slot, binding.Media);
                await PrepareEffectsAsync(_resultSprites, ResultFx, diagnostics, token);
            }
            var cache = new Dictionary<(string hash, int start, int end), AudioClip>();
            foreach (var file in _bindings.Where(x => x.Source != null &&
                (settings?.CompanionLiveVisible != false && settings?.CompanionVoiceEnabled != false ||
                 !MaterialPackAudio.CompanionSlots.Contains(x.Slot))).GroupBy(x => x.Path))
            {
                token.ThrowIfCancellationRequested();
                byte[] bytes;
                MaterialPackWave wave;
                try
                {
                    bytes = await Task.Run(() => Read(file.Key, file.First().Media), token);
                    wave = MaterialPackWave.Read(bytes);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    diagnostics.Add(string.Join(", ", file.Select(x => x.Slot)) + " (" + file.First().Media.File + ")：" + e.Message);
                    continue;
                }
                foreach (var binding in file)
                {
                    try
                    {
                        var media = binding.Media;
                        var clip = await GetClipAsync(media, media.Start, media.End);
                        var hit = MaterialPackAudio.AlsoUsesOneShot(binding.Slot) ? await GetClipAsync(media, 0, wave.Frames) : null;
                        string cue = MaterialPackAudio.Cue(binding.Slot);
                        Audio.Bind(cue, MaterialPackAudio.UsesLoop(binding.Slot), clip);
                        if (hit != null) Audio.Bind(cue, false, hit);
                    }
                    catch (Exception e) when (e is InvalidDataException or UnityException)
                    {
                        diagnostics.Add(binding.Slot + " (" + binding.Media.File + ")：" + e.Message);
                    }
                }

                async Task<AudioClip> GetClipAsync(MaterialAudioSlot media, int start, int end)
                {
                    var key = (media.Hash, start, end);
                    if (cache.TryGetValue(key, out var clip)) return clip;
                    float[] samples = await Task.Run(() => wave.Decode(bytes, start, end), token);
                    token.ThrowIfCancellationRequested();
                    clip = Audio.CreateClip(media.File, end - start, wave.Channels, wave.Rate, samples);
                    cache.Add(key, clip);
                    return clip;
                }
            }
        }

        private async Task PrepareCrewAsync(string source, CompanionScript script, bool active, List<string> diagnostics, CancellationToken token)
        {
            try
            {
                var prefs = Library.PlayerProfileStore.Local.ReadCompanions().SettingsFor(CompanionKey).Voices;
                if (prefs.ActiveMode == CompanionVoiceMode.Bundled) return;
                var banks = _voiceStore.VoiceBanks();
                string match = CompanionVoices.Match(script, _voiceStore.VoiceSeries(source), banks).Key;
                string outfit = CompanionVoices.OutfitKey(source, script);
                await CompanionVoices.LoadIndex();
                var random = new System.Random();
                var prepared = new Dictionary<string, Dictionary<string, string>>();
                Hud.StageCues = new Dictionary<string, string>[StageCount + 1];
                for (int stage = 0; stage <= StageCount; stage++)
                {
                    string key = prefs.ResolveStage(outfit, match, stage, banks);
                    if (key == null) continue;
                    if (!prepared.TryGetValue(key, out var cues))
                    {
                        var bank = Array.Find(banks, b => b.Key == key);
                        if (bank.Clips == null) continue;
                        prepared[key] = cues = new Dictionary<string, string>();
                        await LoadBank(bank.Root, bank.Clips, cues, stage);
                    }
                    Hud.StageCues[stage] = cues;
                }

                async Task LoadBank(string root, CompanionVoice[] clips, Dictionary<string, string> cues, int stage)
                {
                    string praise = null;
                    foreach (string cue in new[] { CrewSpeech.START, CrewSpeech.COMBO, CrewSpeech.BREAK, CrewSpeech.LOW, CrewSpeech.ENCORE })
                    {
                        token.ThrowIfCancellationRequested();
                        if (cue == CrewSpeech.ENCORE && (!active || praise == null)) continue;
                        var clip = cue == CrewSpeech.ENCORE
                            ? prefs.PickLive(clips, CrewSpeech.COMBO, random, praise)
                            : prefs.PickLive(clips, cue, random);
                        if (clip == null) continue;
                        int volume = prefs.Get(clip.Clip).Volume;
                        string path = Path.Combine(root, CompanionScript.ClipFile(clip.Clip));
                        try
                        {
                            var (wave, samples) = await Task.Run(() =>
                            {
                                byte[] data = MaterialPackArchive.ReadVerified(path, clip.Clip);
                                var info = MaterialPackWave.Read(data);
                                if (info.Frames > 6L * info.Rate) throw new InvalidDataException(L.T("局内语音过长"));
                                var pcm = info.Decode(data, 0, info.Frames);
                                if (volume < 100)
                                    for (int i = 0; i < pcm.Length; ++i) pcm[i] *= volume * .01f;
                                return (info, pcm);
                            }, token);
                            token.ThrowIfCancellationRequested();
                            string alias = cue + "." + stage;
                            Audio.Bind(alias, false, Audio.CreateClip(clip.Name, wave.Frames, wave.Channels, wave.Rate, samples));
                            cues.Add(cue, alias);
                            Hud.CrewClipIds[alias] = clip.Clip.Substring(0, 12);
                            if (cue == CrewSpeech.COMBO) praise = clip.Clip;
                        }
                        catch (Exception error) when (error is not OperationCanceledException)
                        {
                            diagnostics.Add(L.T("伙伴语音 {0} · {1}", cue, error.Message));
                        }
                    }
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                diagnostics.Add(L.T("伙伴语音库不可用 · {0}", error.Message));
            }
        }

        private async Task PrepareEffectsAsync(IReadOnlyList<MaterialSpriteBinding> bindings, LiveEffectSkin skin,
            List<string> diagnostics, CancellationToken token)
        {
            var selected = bindings.Where(b => b.Source != null).ToArray();
            await PrepareSpritesAsync(selected.SelectMany(b => b.Images()).ToArray(), skin, diagnostics, token);
            foreach (var binding in selected)
                if (binding.Media.Layers != null) skin.BindSequence(binding.Slot, binding.Media);
        }

        private async Task PrepareSpritesAsync(IReadOnlyList<MaterialSpriteBinding> bindings, LiveSpriteSkin skin,
            List<string> diagnostics, CancellationToken token)
        {
            var textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            foreach (var file in bindings.Where(x => x.Source != null).GroupBy(x => x.Path))
            {
                token.ThrowIfCancellationRequested();
                var media = file.First().Media;
                try
                {
                    byte[] bytes = await Task.Run(() => Read(file.Key, media), token);
                    token.ThrowIfCancellationRequested();
                    if (!textures.TryGetValue(media.Hash, out var texture))
                    {
                        texture = MaterialPackTexture.Decode(bytes, media.File);
                        textures.Add(media.Hash, texture);
                    }
                    foreach (var binding in file) skin.Bind(binding.Slot, texture, binding.Media);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or UnityException)
                {
                    diagnostics.Add(string.Join(", ", file.Select(x => x.Slot)) + " (" + media.File + ")：" + e.Message);
                }
            }
        }

        private byte[] Read(string path, MaterialMediaSlot expected) => _cachePreview
            ? (expected is MaterialAudioSlot ? CompanionMediaCache.Voice : CompanionMediaCache.Texture).Read(path, expected.Hash)
            : MaterialPackArchive.ReadVerified(path, expected.Hash);
    }
}
