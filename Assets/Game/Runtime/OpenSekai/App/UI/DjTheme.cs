using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using UnityEngine;
using Sekai;

namespace OpenSekai.App.UI
{
    // A snapshot owns its textures, never the installed files. A preview can be cancelled
    // or a pack removed while reading: verify every file before decoding it.
    internal sealed class DjTheme : IDisposable
    {
        private readonly Dictionary<string, Texture2D> _slots = new();
        private readonly Dictionary<string, Texture2D> _textures = new();
        internal Spine.SkeletonData Left { get; private set; }
        internal Spine.SkeletonData Right { get; private set; }
        internal DjParticleRecipe[] Effects { get; private set; }
        internal string WingVideo { get; private set; }
        internal DjSamples Samples { get; private set; }
        internal Texture2D this[string slot] => _slots.TryGetValue(slot, out var texture) ? texture : null;

        internal static async UniTask<DjTheme> Load(MaterialPackStore store, MaterialPackConfiguration configuration,
            CancellationToken token, bool menuOnly = false, bool actors = false, bool result = false)
        {
            var theme = new DjTheme();
            byte[] recipe = null;
            var images = new List<(string Slot, string Hash, byte[] Data)>();
            try
            {
                await UniTask.RunOnThreadPool(() =>
                {
                    var bindings = store.BindDj(configuration);
                    if (!menuOnly) theme.Samples = new DjSamples(bindings.Sounds);
                    var files = new Dictionary<string, byte[]>();
                    foreach (var art in bindings.Art)
                    {
                        token.ThrowIfCancellationRequested();
                        if (art.Source == null) continue;
                        if (menuOnly && art.Slot != "dj.background" && art.Slot != "dj.background.wings" &&
                            art.Slot != "dj.record") continue;
                        if ((actors || menuOnly) && art.Slot == "dj.background.wings" && art.Media.RigFiles != null)
                        {
                            var rig = art.Media.RigFiles;
                            DjRigFiles.Validate(rig);
                            byte[] Read(string name) => MaterialPackArchive.ReadVerified(Path.Combine(art.PackRoot, name), rig[name]);
                            Spine.SkeletonData Parse(string root)
                            {
                                token.ThrowIfCancellationRequested();
                                using var reader = new StreamReader(new MemoryStream(Read(root + "body.atlas")));
                                var atlas = new Spine.Atlas(reader, "", new DjAtlasPages(root));
                                atlas.FlipV();
                                return new Spine.SkeletonBinary(atlas).ReadSkeletonData(new MemoryStream(Read(root + "body.skel")));
                            }
                            Spine.SkeletonData LoadRig(string root)
                            {
                                var data = Parse(root);
                                foreach (var pair in rig)
                                    if (pair.Key.StartsWith(root, StringComparison.Ordinal) &&
                                        pair.Key.EndsWith(".png", StringComparison.Ordinal))
                                        images.Add((pair.Key, pair.Value, Read(pair.Key)));
                                return data;
                            }
                            if (!menuOnly && rig.ContainsKey("dj-rig/fx/layers.bin"))
                            {
                                for (int i = 0; i < 3; i++)
                                {
                                    string name = $"dj-rig/buttons/{i}.png";
                                    if (rig.TryGetValue(name, out var buttonHash)) images.Add((name, buttonHash, Read(name)));
                                }
                                recipe = Read("dj-rig/fx/layers.bin");
                                for (int i = 0; i < 8; i++)
                                {
                                    string name = $"dj-rig/fx/{i}.png";
                                    images.Add((name, rig[name], Read(name)));
                                }
                            }
                            if (!menuOnly)
                            {
                                theme.Left = LoadRig("dj-rig/left/");
                                theme.Right = LoadRig("dj-rig/right/");
                            }
                            else if (rig.ContainsKey("dj-rig/result/body.skel"))
                            {
                                if (result) theme.Left = LoadRig("dj-rig/result/");
                                else
                                {
                                    theme.Left = LoadRig("dj-rig/sera/");
                                    theme.Right = LoadRig("dj-rig/rane/");
                                }
                            }
                        }
                        if (!menuOnly && art.Slot == "dj.background.wings" && art.Media.WingVideoHash != null)
                        {
                            try
                            {
                                string path = Path.Combine(art.PackRoot, MaterialPackArchive.WING_VIDEO);
                                MaterialPackArchive.ReadVerified(path, art.Media.WingVideoHash);
                                theme.WingVideo = path;
                            }
                            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                            {
                                Debug.LogWarning($"DJ video: {e.Message}");
                            }
                        }
                        string hash = art.Media.Hash;
                        try
                        {
                            if (!files.TryGetValue(hash, out var data))
                            {
                                data = MaterialPackArchive.ReadVerified(art.Path, hash);
                                files.Add(hash, data);
                            }
                            images.Add((art.Slot, hash, data));
                        }
                        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                        {
                            Debug.LogWarning($"DJ {art.Slot}: {e.Message}");
                        }
                    }
                }, cancellationToken: token);
                if (recipe != null) theme.Effects = DjParticleRecipe.Read(recipe);
                int decoded = 0;
                foreach (var image in images)
                {
                    token.ThrowIfCancellationRequested();
                    if (!theme._textures.TryGetValue(image.Hash, out var texture))
                    {
                        try { texture = MaterialPackTexture.Decode(image.Data, image.Slot); }
                        catch (Exception e) when (e is InvalidDataException or UnityException)
                        {
                            Debug.LogWarning($"DJ {image.Slot}: {e.Message}");
                            continue;
                        }
                        theme._textures.Add(image.Hash, texture);
                        if (++decoded % 3 == 0) await UniTask.NextFrame(cancellationToken: token);
                    }
                    theme._slots[image.Slot] = texture;
                }
                if (theme.Left != null)
                {
                    foreach (var image in images)
                        if (image.Slot.StartsWith("dj-rig/", StringComparison.Ordinal) && theme[image.Slot] == null)
                        {
                            if (image.Slot.StartsWith("dj-rig/buttons/", StringComparison.Ordinal)) continue;
                            if (image.Slot.StartsWith("dj-rig/fx/", StringComparison.Ordinal)) theme.Effects = null;
                            else theme.Left = theme.Right = null;
                        }
                }
                // Resources owns defaults. Only the externally decoded textures belong to this snapshot.
                void Fallback(string slot, ResourceEntry<Texture2D> entry)
                {
                    if (!theme._slots.ContainsKey(slot)) theme._slots[slot] = entry.Load();
                }
                Fallback("dj.record", ResourceCatalog.DjRecord);
                Fallback("dj.background", ResourceCatalog.DjBackground);
                if (menuOnly) return theme;
                Fallback("dj.tap", ResourceCatalog.DjTap);
                Fallback("dj.scratch", ResourceCatalog.DjScratch);
                Fallback("dj.lane", ResourceCatalog.DjLane);
                Fallback("dj.impact", ResourceCatalog.DjImpact);
                return theme;
            }
            catch
            {
                theme.Dispose();
                throw;
            }
        }

        private sealed class DjAtlasPages : Spine.TextureLoader
        {
            private readonly string _root;
            private int _index;
            internal DjAtlasPages(string root) => _root = root;
            public void Load(Spine.AtlasPage page, string path) => page.rendererObject = _root + _index++ + ".png";
            public void Unload(object texture) { }
        }

        public void Dispose()
        {
            foreach (var texture in _textures.Values) MaterialPackTexture.Release(texture);
            Left = Right = null;
            _textures.Clear();
            _slots.Clear();
        }
    }
}
