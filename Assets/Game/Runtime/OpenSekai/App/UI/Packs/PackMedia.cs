using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Localization;
using Sekai;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Media the resource pack page shows: pack icons (kept while the page lives), preview
    /// textures (released when a preview card closes) and one audition at a time. Every file is
    /// read back and checked against the hash its installed revision recorded, the same check the
    /// live makes, so a preview shows exactly what a live would use. Nothing here writes the
    /// configuration.
    /// </summary>
    internal sealed class PackMedia : IDisposable
    {
        private readonly Dictionary<string, UniTask<Texture2D>> _previewTextures = new Dictionary<string, UniTask<Texture2D>>(StringComparer.Ordinal);
        private readonly List<Texture2D> _loadedPreview = new List<Texture2D>();
        private readonly List<Sprite> _previewSprites = new List<Sprite>();
        private readonly Dictionary<string, Sprite> _icons = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private readonly HashSet<string> _iconFailures = new HashSet<string>(StringComparer.Ordinal);
        private readonly AudioSource _source;
        private CancellationTokenSource _playLoad;
        private AudioClip _clip;
        private uint _builtinPlayback;
        private const int LOOP_AUDITION_ROUNDS = 3;
        private const float LOOP_AUDITION_SECONDS = 2f;
        private float _playingUntil;

        internal PackMedia(GameObject host)
        {
            _source = host.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.priority = SoundManager.UI_PRIORITY;
            _source.spatialBlend = 0f;
            _source.ignoreListenerPause = true;
        }

        /// <summary>Key of what is being auditioned, or null.</summary>
        internal string PlayingKey { get; private set; }

        /// <summary>Raised when an audition starts or stops, so buttons can switch between play and stop.</summary>
        internal event Action PlaybackChanged;

        // ------------------------------------------------------------------ icons

        /// <summary>The pack's icon, or null when it has none or it cannot be read (the view draws its default).</summary>
        internal async UniTask<Sprite> LoadIconAsync(MaterialPackStore store, InstalledMaterialPack pack, CancellationToken token)
        {
            if (store == null || pack?.Icon == null) return null;
            string key = pack.Icon.Hash;
            if (_icons.TryGetValue(key, out Sprite cached) && cached != null) return cached;
            if (_iconFailures.Contains(key)) return null;
            try
            {
                string path = store.IconPath(pack);
                Texture2D texture = await DecodeAsync(path, pack.Icon.Hash, pack.Icon.File, token);
                if (texture == null) return null;
                texture = Shrink(texture, MAX_ICON_SIZE);
                // Another request for the same icon may have finished while this one decoded.
                if (_icons.TryGetValue(key, out cached) && cached != null)
                {
                    MaterialPackTexture.Release(texture);
                    return cached;
                }

                Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
                sprite.name = "PackIcon-" + pack.PackId;
                _icons[key] = sprite;
                return sprite;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception e) when (IsMediaFailure(e))
            {
                _iconFailures.Add(key);
                Debug.LogWarning("[PackMedia] 无法读取图标 " + pack.PackId + "：" + e.Message);
                return null;
            }
        }

        // ------------------------------------------------------------------ preview images

        /// <summary>
        /// A sprite of <paramref name="item"/>'s rect inside its verified PNG. Throws for a file that
        /// is missing, changed or undecodable; the caller shows that tile as not previewable.
        /// </summary>
        internal async UniTask<Sprite> LoadPreviewAsync(MaterialPreviewItem item, CancellationToken token)
        {
            if (item?.Media == null || item.Path == null) return null;
            string key = item.Media.Hash;
            if (!_previewTextures.TryGetValue(key, out UniTask<Texture2D> load))
            {
                load = DecodeAsync(item.Path, item.Media.Hash, item.File, CancellationToken.None, ReservePreview).Preserve();
                _previewTextures[key] = load;
            }

            Texture2D texture = await load;
            token.ThrowIfCancellationRequested();
            if (texture == null) return null;
            if (!_loadedPreview.Contains(texture)) _loadedPreview.Add(texture);
            return CreateSprite(texture, item.Rect);
        }

        /// <summary>A built-in sprite or texture from the note skin resources, for the built-in preview.</summary>
        internal static Sprite LoadBuiltinNote(int set, string slot)
        {
            string bundle = LiveConfig.GetNoteBundleName(Mathf.Clamp(set - 1, 0, 1));
            string name = BuiltinNoteResource(slot);
            if (name == null) return null;
            // Each resource is loaded once for the process: every load takes another reference on the bundle,
            // and a texture resource would get a new sprite per preview (R-C-g8). The cache is read first.
            string key = bundle + "/" + name;
            if (_builtinSprites.TryGetValue(key, out Sprite sprite) && sprite != null) return sprite;
            sprite = AssetBundleUtility.LoadAsset<Sprite>(bundle, name);
            if (sprite != null)
            {
                _builtinSprites[key] = sprite;
                return sprite;
            }
            Texture2D texture = AssetBundleUtility.LoadAsset<Texture2D>(bundle, name);
            if (texture == null) return null;
            sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
            _builtinSprites[key] = sprite;
            return sprite;
        }

        private static readonly Dictionary<string, Sprite> _builtinSprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);

        private static string BuiltinNoteResource(string slot)
        {
            switch (slot)
            {
                case "notes.line.long": return "longNoteLine";
                case "notes.line.guide": return "traceLine_eff";
                case "notes.line.simultaneous": return "simultaneousLine";
                default:
                    return slot.StartsWith("notes.", StringComparison.Ordinal) ? slot.Substring("notes.".Length) : null;
            }
        }

        private Sprite CreateSprite(Texture2D texture, float[] rect)
        {
            Rect area = new Rect(0f, 0f, texture.width, texture.height);
            if (rect != null && rect.Length == 4)
            {
                float x = Mathf.Clamp(rect[0], 0f, texture.width - 1f);
                float width = Mathf.Clamp(rect[2], 1f, texture.width - x);
                float height = Mathf.Clamp(rect[3], 1f, texture.height);
                // Pack rects are measured from the top edge; Unity's from the bottom.
                float y = Mathf.Clamp(texture.height - rect[1] - height, 0f, texture.height - height);
                area = new Rect(x, y, width, height);
            }

            Sprite sprite = Sprite.Create(texture, area, new Vector2(0.5f, 0.5f), 100f);
            _previewSprites.Add(sprite);
            return sprite;
        }

        /// <summary>Destroys the preview card's textures and sprites; icons stay.</summary>
        internal void ReleasePreview()
        {
            foreach (Sprite sprite in _previewSprites)
            {
                if (sprite != null) UnityEngine.Object.Destroy(sprite);
            }

            _previewSprites.Clear();
            foreach (KeyValuePair<string, UniTask<Texture2D>> pending in _previewTextures)
            {
                ReleaseWhenDone(pending.Value).Forget();
            }

            _previewTextures.Clear();
            _loadedPreview.Clear();
            _previewBytes = 0;
        }

        /// <summary>
        /// What one preview card may decode in all. A pack's PNGs compress far better than the 64 MB
        /// archive limit suggests, and a group can list hundreds of them: past this the tiles show
        /// as not previewable instead of decoding into an out-of-memory kill (R-I7).
        /// </summary>
        internal const long PREVIEW_DECODE_BUDGET = 2L * MaterialPackResolver.MAX_DECODED_BYTES;

        private long _previewBytes;

        internal void ReservePreview(int width, int height)
        {
            long bytes = (long)width * height * 4;
            if (_previewBytes + bytes > PREVIEW_DECODE_BUDGET)
                throw new InvalidDataException(L.T("预览图合计超出 {0} MB，其余不再预览。", PREVIEW_DECODE_BUDGET / (1024 * 1024)));
            _previewBytes += bytes;
        }

        private static async UniTaskVoid ReleaseWhenDone(UniTask<Texture2D> load)
        {
            try
            {
                Texture2D texture = await load;
                if (texture != null) MaterialPackTexture.Release(texture);
            }
            catch (Exception)
            {
                // A failed load has nothing to release.
            }
        }

        // ------------------------------------------------------------------ audition

        /// <summary>Plays one installed sound from the start; a second call with the same key stops it.</summary>
        internal async UniTask<bool> ToggleAsync(string key, MaterialPreviewItem item)
        {
            if (PlayingKey == key)
            {
                Stop();
                return true;
            }

            Stop();
            if (item?.Media is not MaterialAudioSlot audio || item.Path == null) return false;
            var cancellation = new CancellationTokenSource();
            _playLoad = cancellation;
            PlayingKey = key;
            MenuMusic.Hold(_source, true);
            PlaybackChanged?.Invoke();
            try
            {
                // A hold slot plays only its loop frames in a live, over and over; the audition plays the
                // same, a few rounds, rather than the whole file the live never plays (X-C6).
                bool loop = MaterialPackAudio.UsesLoop(item.Slot);
                int start = loop ? audio.Start : 0;
                var (wave, samples) = await Task.Run(() =>
                {
                    byte[] bytes = MaterialPackArchive.ReadVerified(item.Path, audio.Hash);
                    MaterialPackWave read = MaterialPackWave.Read(bytes);
                    return (read, read.Decode(bytes, start, loop ? audio.End : read.Frames));
                }, cancellation.Token);
                if (cancellation.IsCancellationRequested || _playLoad != cancellation) return true;
                int frames = samples.Length / wave.Channels;
                _clip = AudioClip.Create(item.File, frames, wave.Channels, wave.Rate, false);
                _clip.SetData(samples, 0);
                _source.clip = _clip;
                _source.loop = loop;
                AudioSourceGain.Apply(_source, SoundManager.Instance.GetEffectVolume(MaterialPackAudio.Cue(item.Slot)));
                _source.Play();
                _playingUntil = Time.unscaledTime + (loop ? Mathf.Max(LOOP_AUDITION_ROUNDS * _clip.length, LOOP_AUDITION_SECONDS) : _clip.length) + 0.05f;
                return true;
            }
            catch (OperationCanceledException)
            {
                return true;
            }
            catch (Exception e) when (IsMediaFailure(e))
            {
                Debug.LogWarning("[PackMedia] 无法试听 " + item.Slot + "：" + e.Message);
                if (_playLoad == cancellation) Stop();
                return false;
            }
            finally
            {
                if (_playLoad == cancellation) _playLoad = null;
                cancellation.Dispose();
            }
        }

        /// <summary>Plays the built-in sound of <paramref name="slot"/>; false when the game cannot.</summary>
        internal bool ToggleBuiltin(string key, string slot)
        {
            if (PlayingKey == key)
            {
                Stop();
                return true;
            }

            Stop();
            SoundManager sound = SoundManager.Instance;
            if (sound == null || !MaterialPackAudio.HasSlot(slot)) return false;
            try
            {
                sound.LoadSoundBundle(LiveConfig.BUILTIN_HIT_SOUND_BUNDLE, false);
                sound.LoadSoundBundle(LiveConfig.LIVE_COMMON_SOUND_BUNDLE, false);
                _builtinPlayback = sound.PlaySE(MaterialPackAudio.Cue(slot));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PackMedia] 无法试听内置 " + slot + "：" + e.Message);
                _builtinPlayback = 0;
            }

            if (_builtinPlayback == 0) return false;
            PlayingKey = key;
            MenuMusic.Hold(_source, true);
            _playingUntil = Time.unscaledTime + 4f;
            PlaybackChanged?.Invoke();
            return true;
        }

        internal void Stop()
        {
            _playLoad?.Cancel();
            _playLoad = null;
            if (_source != null) _source.Stop();
            if (_builtinPlayback != 0)
            {
                try { SoundManager.Instance?.StopSE(_builtinPlayback); }
                catch (Exception) { /* The player may already be gone. */ }
                _builtinPlayback = 0;
            }

            if (_clip != null)
            {
                if (_source != null) _source.clip = null;
                UnityEngine.Object.Destroy(_clip);
                _clip = null;
            }

            bool changed = PlayingKey != null;
            PlayingKey = null;
            MenuMusic.Hold(_source, false);
            if (changed) PlaybackChanged?.Invoke();
        }

        /// <summary>Clears the playing state once a sound has run out, so its button turns back to play.</summary>
        internal void Tick()
        {
            if (PlayingKey == null || _playLoad != null) return;
            bool sourceDone = _clip != null && !_source.isPlaying;
            if (sourceDone || Time.unscaledTime > _playingUntil) Stop();
        }

        public void Dispose()
        {
            Stop();
            ReleasePreview();
            foreach (Sprite sprite in _icons.Values)
            {
                if (sprite == null) continue;
                Texture2D texture = sprite.texture;
                UnityEngine.Object.Destroy(sprite);
                if (texture != null) MaterialPackTexture.Release(texture);
            }

            _icons.Clear();
        }

        private static async UniTask<Texture2D> DecodeAsync(string path, string hash, string name, CancellationToken token,
            Action<int, int> reserve = null)
        {
            if (string.IsNullOrEmpty(path)) return null;
            byte[] bytes = await Task.Run(() => MaterialPackArchive.ReadVerified(path, hash), token);
            token.ThrowIfCancellationRequested();
            if (reserve != null)
            {
                var (width, height) = MaterialPackTexture.Dimensions(bytes, name);
                reserve(width, height);
            }
            await DecodeTurn(token);
            return MaterialPackTexture.Decode(bytes, name);
        }

        // An icon draws at most this large; the pack may ship it at up to 2048² (R-C-g2).
        private const int MAX_ICON_SIZE = 256;
        private static int _decodeFrame = -1;

        /// <summary>
        /// One full decode per rendered frame: a page of icons or a preview grid otherwise decodes all
        /// of them in the frame their reads finish (R-C-g1, R-C-g2).
        /// </summary>
        private static async UniTask DecodeTurn(CancellationToken token)
        {
            if (!Application.isPlaying) return;
            while (_decodeFrame == Time.frameCount) await UniTask.Yield(PlayerLoopTiming.Update, token);
            _decodeFrame = Time.frameCount;
        }

        /// <summary>
        /// A copy no larger than <paramref name="max"/> on either side, made on the GPU; the full-size
        /// texture is released. The original is kept when the device cannot convert.
        /// </summary>
        private static Texture2D Shrink(Texture2D source, int max)
        {
            int longest = Mathf.Max(source.width, source.height);
            if (longest <= max) return source;
            float scale = (float)max / longest;
            var small = new Texture2D(Mathf.Max(1, Mathf.RoundToInt(source.width * scale)),
                Mathf.Max(1, Mathf.RoundToInt(source.height * scale)), TextureFormat.RGBA32, false)
            {
                name = source.name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            if (!Graphics.ConvertTexture(source, small))
            {
                UnityEngine.Object.Destroy(small);
                return source;
            }
            MaterialPackTexture.Release(source);
            return small;
        }

        internal static bool IsMediaFailure(Exception e) =>
            e is IOException or InvalidDataException or UnauthorizedAccessException or UnityException or ArgumentException;
    }
}
