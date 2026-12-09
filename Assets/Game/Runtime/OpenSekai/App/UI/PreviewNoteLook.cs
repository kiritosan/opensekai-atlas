using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Diagnostics;
using Sekai;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The tap note a live would draw with the current resource packs: the built-in set they choose,
    /// with the note slot of a pack laid over it (<see cref="LiveNoteSkin"/>), sized as a note four
    /// lanes wide. Owns the pack's texture when there is one.
    /// </summary>
    internal sealed class PreviewNoteLook : IDisposable
    {
        private const string PREFAB = "NormalNote";
        private const int NOTE_LANES = 4;

        // The built-in sprites' bounds: they outlive the panel, and reading them back stalls the GPU.
        private static readonly Dictionary<Sprite, Rect> _builtinBodies = new Dictionary<Sprite, Rect>();

        // A pack's note is decoded again each time the panel opens, a new texture and sprite each time, so its
        // bounds are kept by what the sprite was made from (PackKey): the same files give the same pixels. One
        // entry: a pack switched or uninstalled gives another key, which drops the old bounds.
        private static string _packBodyKey;
        private static Rect _packBody;

        private LiveNoteSkin _skin;

        private PreviewNoteLook(Sprite sprite, Vector2 size, Vector2 scale, Vector2 offset, LiveNoteSkin skin, string packKey = null)
            : this(sprite, size, scale, offset, skin, skin == null ? BuiltinBounds(sprite) : PackBounds(sprite, packKey))
        {
        }

        private PreviewNoteLook(Sprite sprite, Vector2 size, Vector2 scale, Vector2 offset, LiveNoteSkin skin, Rect body)
        {
            Sprite = sprite;
            Size = size;
            Scale = scale;
            Offset = offset;
            _skin = skin;
            Body = body;
        }

        internal Sprite Sprite { get; }

        /// <summary>The sprite renderer's size in live units, before the note's perspective scale.</summary>
        internal Vector2 Size { get; }

        /// <summary>The pack's scale on top of <see cref="Size"/>.</summary>
        internal Vector2 Scale { get; }

        /// <summary>The pack's offset in live units, multiplied by the perspective scale like the live does.</summary>
        internal Vector2 Offset { get; }

        /// <summary>
        /// The drawn part of <see cref="Sprite"/>, in its pixels from the bottom left of its rectangle: a note
        /// sprite leaves room around the note for its glow.
        /// </summary>
        internal Rect Body { get; }

        /// <summary>The built-in tap note of set <paramref name="set"/> (1 or 2); null when it cannot be loaded.</summary>
        internal static PreviewNoteLook Builtin(int set)
        {
            Sprite reference = Reference(set);
            return reference == null ? null
                : new PreviewNoteLook(reference, LiveUtility.CalcSpriteRendererSize(NOTE_LANES - 1), Vector2.one, Vector2.zero, null);
        }

        /// <summary>
        /// The tap note of the packs a live gets now. Falls back to the built-in set 1 when the packs cannot
        /// be read; a pack file that fails leaves the built-in sprite of the chosen set, as in a live.
        /// </summary>
        internal static async Task<PreviewNoteLook> LoadAsync(CancellationToken token)
        {
            MaterialPackStore store = await MaterialPackStore.OpenSharedAsync();
            token.ThrowIfCancellationRequested();
            MaterialPackBindings bindings = store.Capture();
            LiveNoteSkin skin = null;
            try
            {
                Sprite reference;
                using (FrameSpans.Measure("preview.noteAsset")) reference = Reference(bindings.Builtin.Notes);
                if (reference == null) return Builtin(1);
                string key = "notes." + reference.name;
                string packKey = null;
                foreach (MaterialSpriteBinding binding in bindings.Notes)
                {
                    if (binding.Source == null || binding.Slot != key) continue;
                    try
                    {
                        byte[] bytes = await Task.Run(() => MaterialPackArchive.ReadVerified(binding.Path, binding.Media.Hash), token);
                        token.ThrowIfCancellationRequested();
                        skin ??= new LiveNoteSkin();
                        skin.Bind(binding.Slot, MaterialPackTexture.Decode(bytes, binding.Media.File), binding.Media);
                        packKey = PackKey(packKey, binding);
                    }
                    catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or UnityException)
                    {
                        Debug.LogWarning("[TimingPreview] " + binding.Slot + " (" + binding.Media.File + "): " + e.Message);
                    }
                }

                Vector2 size = LiveUtility.CalcSpriteRendererSize(NOTE_LANES - 1);
                if (skin != null && skin.TryResolve(reference, out Sprite sprite, out Vector2 scale, out Vector2 offset))
                {
                    var look = new PreviewNoteLook(sprite, size, scale, offset, skin, packKey);
                    skin = null;
                    return look;
                }

                return new PreviewNoteLook(reference, size, Vector2.one, Vector2.zero, null);
            }
            finally
            {
                skin?.Dispose();
                store.Release();
            }
        }

        public void Dispose()
        {
            _skin?.Dispose();
            _skin = null;
        }

        /// <summary>A look whose body is already known, without reading any texture back; for tests.</summary>
        internal static PreviewNoteLook WithBody(Sprite sprite, Rect body) =>
            new PreviewNoteLook(sprite, LiveUtility.CalcSpriteRendererSize(NOTE_LANES - 1), Vector2.one, Vector2.zero, null, body);

        /// <summary>What a pack note's pixels come from: each pack file bound to the slot, by its source and content hash.</summary>
        private static string PackKey(string previous, MaterialSpriteBinding binding) =>
            (previous == null ? string.Empty : previous + ";") + binding.Slot + "|" + binding.Source + "|" + binding.Media?.Hash;

        private static Rect BuiltinBounds(Sprite sprite)
        {
            if (_builtinBodies.TryGetValue(sprite, out Rect body)) return body;
            body = OpaqueBounds(sprite);
            _builtinBodies[sprite] = body;
            return body;
        }

        /// <summary>
        /// A pack note's bounds, read back once per pack: the key holds the files it was made from and where the
        /// sprite sits in them, so the same files and slice give the same pixels.
        /// </summary>
        private static Rect PackBounds(Sprite sprite, string packKey)
        {
            if (packKey == null) return OpaqueBounds(sprite);
            string key = packKey + "#" + sprite.textureRect + sprite.textureRectOffset + sprite.packingRotation;
            if (key == _packBodyKey) return _packBody;
            Rect body = OpaqueBounds(sprite);
            _packBodyKey = key;
            _packBody = body;
            return body;
        }

        /// <summary>
        /// The rows and columns of the sprite with any pixel at least half opaque. Read back through a render
        /// texture, since a texture from an asset bundle cannot be read directly; the whole rectangle if that fails.
        /// </summary>
        private static Rect OpaqueBounds(Sprite sprite)
        {
            using var span = FrameSpans.Measure("preview.noteBounds");
            Rect area = sprite.textureRect;
            var whole = new Rect(0f, 0f, sprite.rect.width, sprite.rect.height);
            Texture2D source = sprite.texture;
            if (source == null || sprite.packed && sprite.packingRotation != SpritePackingRotation.None) return whole;

            RenderTexture target = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32);
            RenderTexture active = RenderTexture.active;
            var copy = new Texture2D(Mathf.CeilToInt(area.width), Mathf.CeilToInt(area.height), TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(area.x, area.y, copy.width, copy.height), 0, 0, false);
                Color32[] pixels = copy.GetPixels32();
                int left = copy.width, right = -1, bottom = copy.height, top = -1;
                for (int y = 0; y < copy.height; y++)
                {
                    for (int x = 0; x < copy.width; x++)
                    {
                        if (pixels[y * copy.width + x].a < 128) continue;
                        left = Mathf.Min(left, x);
                        right = Mathf.Max(right, x);
                        bottom = Mathf.Min(bottom, y);
                        top = Mathf.Max(top, y);
                    }
                }

                if (right < left) return whole;
                Vector2 trim = sprite.textureRectOffset;
                return Rect.MinMaxRect(trim.x + left, trim.y + bottom, trim.x + right + 1, trim.y + top + 1);
            }
            finally
            {
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(copy);
            }
        }

        private static Sprite Reference(int set)
        {
            var prefab = AssetBundleUtility.LoadAsset<GameObject>(LiveConfig.GetNoteBundleName(Mathf.Clamp(set, 1, 2) - 1), PREFAB);
            return prefab != null ? prefab.GetComponentInChildren<SpriteRenderer>(true)?.sprite : null;
        }
    }
}
