using System;
using System.Collections.Generic;
using Sekai;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.NextSekai.Live
{
    /// <summary>
    /// The Next SEKAI engine's host: collects a frame's draw calls as quads of the note skin's atlas
    /// (<see cref="SonolusQuadBatch"/>), sorts them by z (ties keep call order, as in Sonolus, with hold ribbons under
    /// the notes of their depth) and writes them into one mesh drawn by an orthographic camera in Sonolus screen
    /// units, with texture coordinates set up for the perspective shader. Particle effects are the live's own hit
    /// effects (<see cref="NextSekaiHitEffects"/>) when the live's views are up; without them they are drawn with the
    /// live's hit effect atlas (<see cref="SonolusParticles"/>), and a resource pack's atlases where it gives them, into
    /// meshes over the stage, adding their light to it.
    /// Sound effects go to <see cref="SonolusSoundEffects"/>. Allocates only when a frame has more quads or effects
    /// than any frame before it. A resource pack's note art is drawn over the atlas when the run starts.
    /// </summary>
    internal sealed class NextSekaiQuadRenderer : ISonolusPlayHost, IDisposable
    {
        private const string EFFECT_ATLAS = "tex_note_common_all_v2.png";

        /// <summary>The stage mesh's sorting order when it is drawn alone, without the live's views.</summary>
        internal const int STAGE_SORTING_ORDER = 0;

        /// <summary>
        /// The particle meshes', one above the stage: they add their light to it, and a stage drawn after them
        /// would cover it where its art is opaque. The views keep the step (<see cref="NextSekaiViewHost.Attach"/>).
        /// </summary>
        internal const int PARTICLE_SORTING_ORDER = STAGE_SORTING_ORDER + 1;

        private readonly SonolusQuadBatch _batch;
        private readonly NextSekaiQuadMesh _stage;
        private readonly SonolusParticles _particles;
        private readonly NextSekaiHitEffects _hitEffects;
        private readonly NextSekaiQuadMesh[] _particleMeshes;
        private readonly string _effectBundle;
        private readonly int[][] _layerOrders;
        private readonly int[] _layerCounts;
        private readonly SonolusSoundEffects _sounds;
        private readonly NextSekaiSkinPatch _skinPatch;
        private int _nextHandle = 1;

        /// <param name="noteSkinIndex">The built-in note skin whose atlas the stage draws with, 0 or 1.</param>
        /// <param name="longNoteOpacity">The player's long-note body opacity, applied to hold ribbons.</param>
        /// <param name="sounds">Where the engine's sound effects go; null plays none.</param>
        /// <param name="particles">Whether the engine's particle effects are drawn; without them it falls back.</param>
        /// <param name="packNotes">The resource pack's note art, drawn over the atlas (<see cref="NextSekaiSkinPatch"/>); null keeps the atlas.</param>
        /// <param name="packLane">The resource pack's lane skin, whose stage slots are drawn over the atlas likewise.</param>
        /// <param name="packEffects">
        /// The resource pack's hit effect atlases: an effect whose slot (<see cref="SonolusParticleSlots"/>) the pack
        /// gives a template file draws from it; null draws every effect from the built-in atlas.
        /// </param>
        /// <param name="effectSet">The hit effect set chosen in the settings, 0 or 1, whose atlas the effects draw with.</param>
        /// <param name="hitEffects">The live's own hit effects, which play the engine's particle effects instead.</param>
        /// <param name="defaultStage">The level has no stages of its own: its default stage's purple judgement line is the live view's.</param>
        public NextSekaiQuadRenderer(SonolusEngine engine, Transform parent, int noteSkinIndex, float longNoteOpacity = 1f,
            SonolusSoundEffects sounds = null, bool particles = true, LiveNoteSkin packNotes = null,
            LiveHitEffectSkin packEffects = null, int effectSet = 0, NextSekaiHitEffects hitEffects = null,
            bool defaultStage = false, LiveSpriteSkin packLane = null)
        {
            _sounds = sounds;
            _hitEffects = particles ? hitEffects : null;
            if (_hitEffects != null) particles = false;
            _batch = new SonolusQuadBatch(engine.SpriteNames, longNoteOpacity, defaultStage, hideSlotEffects: _hitEffects != null);
            Texture texture = AssetBundleUtility.LoadAsset<Texture>(LiveConfig.GetNoteBundleName(noteSkinIndex), NextSekaiSkinLayout.FILE_NAME);
            if (texture == null)
            {
                Debug.LogError($"The note skin has no {NextSekaiSkinLayout.FILE_NAME}; the dynamic stage draws without art.");
                texture = Texture2D.whiteTexture;
            }
            else
            {
                _skinPatch = NextSekaiSkinPatch.Create(texture, packNotes, packLane);
                if (_skinPatch != null) texture = _skinPatch.Texture;
            }

            _stage = new NextSekaiQuadMesh("NextSekaiQuads", parent, texture, false, _batch.Capacity, STAGE_SORTING_ORDER);
            _effectBundle = LiveConfig.GetEffectBundleName(Mathf.Clamp(effectSet, 0, 1));
            Texture effects = particles ? AssetBundleUtility.LoadAsset<Texture>(_effectBundle, EFFECT_ATLAS) : null;
            if (effects != null)
            {
                _particles = new SonolusParticles(engine.ParticleEffectNames);
                List<Texture> textures = EffectTextures(engine.ParticleEffectNames, effects, packEffects, _particles);
                _particleMeshes = new NextSekaiQuadMesh[textures.Count];
                for (int i = 0; i < textures.Count; i++)
                {
                    string name = i == 0 ? "NextSekaiParticles" : "NextSekaiParticles" + i;
                    _particleMeshes[i] = new NextSekaiQuadMesh(name, _stage.Object.transform, textures[i], true, 256,
                        PARTICLE_SORTING_ORDER);
                }

                if (textures.Count > 1)
                {
                    _layerOrders = new int[textures.Count][];
                    for (int i = 0; i < textures.Count; i++) _layerOrders[i] = new int[256];
                    _layerCounts = new int[textures.Count];
                }
            }
            else if (particles)
            {
                Debug.LogError($"The live has no {EFFECT_ATLAS}; the dynamic stage plays no particle effects.");
            }
        }

        public int QuadCount => _batch.Count;

        /// <summary>The resource pack's hit effect atlases the particles draw with besides the built-in one.</summary>
        public int PackEffectAtlasCount => _particleMeshes == null ? 0 : _particleMeshes.Length - 1;

        /// <summary>The resource pack's note and stage slots drawn over the atlas.</summary>
        public int PackSlotCount => _skinPatch?.SlotCount ?? 0;

        /// <summary>The texture the stage draws with.</summary>
        public Texture StageTexture => _stage.Texture;

        /// <summary>Hits the live's own effects played, when they play the engine's.</summary>
        public int HitCount => _hitEffects?.HitCount ?? 0;

        /// <summary>Holds whose effect the live's own effects show now.</summary>
        public int HeldCount => _hitEffects?.HeldCount ?? 0;

        /// <summary>Particle effects alive.</summary>
        public int ParticleCount => _particles?.Count ?? 0;

        /// <summary>Quads the particle effects drew in the last frame.</summary>
        public int ParticleQuadCount => _particles?.QuadCount ?? 0;

        /// <summary>
        /// The object the stage mesh is drawn on, with the particles' as its child; the live's views take it in front
        /// of their camera.
        /// </summary>
        public GameObject Object => _stage.Object;

        /// <summary>
        /// Starts a frame at engine time <paramref name="now"/>; the stage pieces follow the runtime's stage layout
        /// (<see cref="SonolusQuadBatch.SetStageDepths(SonolusPlayRuntime)"/>).
        /// </summary>
        public void BeginFrame(SonolusPlayRuntime runtime, double now)
        {
            _skinPatch?.Restore();
            _batch.Clear();
            _batch.SetStageDepths(runtime);
            _particles?.BeginFrame(now);
            _hitEffects?.BeginFrame(runtime);
        }

        /// <summary>Sorts this frame's quads and uploads them with the particle effects as they are at <paramref name="now"/>.</summary>
        public void EndFrame(double now)
        {
            _batch.Sort();
            _stage.Upload(_batch.Corners, _batch.TextureRects, _batch.Colors, _batch.Order, _batch.Count, _batch.Flat, _batch.Recolor);
            _hitEffects?.EndFrame();
            if (_particles == null) return;
            _particles.Emit(now);
            UploadParticles(_particles.QuadCount);
        }

        /// <summary>Takes every particle effect off the stage: the run is over.</summary>
        public void ClearParticles()
        {
            _hitEffects?.Clear();
            if (_particles == null) return;
            _particles.Clear();
            UploadParticles(0);
        }

        /// <summary>
        /// The built-in hit effect atlas, then each pack atlas an effect draws with, telling the particles which one
        /// each effect takes.
        /// </summary>
        private static List<Texture> EffectTextures(IReadOnlyList<string> names, Texture builtIn, LiveHitEffectSkin pack,
            SonolusParticles particles)
        {
            var textures = new List<Texture> { builtIn };
            if (pack == null) return textures;
            for (int i = 0; i < names.Count; i++)
            {
                string slot = SonolusParticleSlots.SlotOf(names[i]);
                if (slot == null || !pack.TryGetAtlas(slot, out Texture2D atlas)) continue;
                int layer = textures.IndexOf(atlas);
                if (layer < 0)
                {
                    if (textures.Count > byte.MaxValue) continue;
                    textures.Add(atlas);
                    layer = textures.Count - 1;
                }

                particles.SetLayer(i, (byte)layer);
            }

            return textures;
        }

        /// <summary>
        /// Writes the particles' quads into their textures' meshes. Their light adds up, so it does not matter which
        /// mesh draws first.
        /// </summary>
        private void UploadParticles(int count)
        {
            float[] corners = _particles.Corners, rects = _particles.TextureRects;
            byte[] colors = _particles.Colors;
            if (_layerOrders == null)
            {
                _particleMeshes[0].Upload(corners, rects, colors, null, count);
                return;
            }

            Array.Clear(_layerCounts, 0, _layerCounts.Length);
            byte[] layers = _particles.Layers;
            for (int q = 0; q < count; q++)
            {
                int layer = layers[q];
                if (_layerCounts[layer] == _layerOrders[layer].Length) Array.Resize(ref _layerOrders[layer], _layerCounts[layer] * 2);
                _layerOrders[layer][_layerCounts[layer]++] = q;
            }

            for (int i = 0; i < _particleMeshes.Length; i++) _particleMeshes[i].Upload(corners, rects, colors, _layerOrders[i], _layerCounts[i]);
        }

        public bool HasSprite(int spriteId) => _batch.HasSprite(spriteId);

        public bool HasEffectClip(int clipId) => _sounds != null && _sounds.Has(clipId);

        public bool HasParticleEffect(int effectId) =>
            _hitEffects != null ? _hitEffects.Has(effectId) : _particles != null && _particles.Has(effectId);

        public void Draw(int spriteId, double x1, double y1, double x2, double y2, double x3, double y3, double x4,
            double y4, double z, double alpha) =>
            _batch.Draw(spriteId, x1, y1, x2, y2, x3, y3, x4, y4, z, alpha);

        public void PlayEffect(int clipId, double time, double minDistance) => _sounds?.Play(clipId, time, minDistance);

        public int PlayLoopedEffect(int clipId, double time) => _sounds != null ? _sounds.PlayLooped(clipId, time) : _nextHandle++;

        public void StopLoopedEffect(int handle, double time) => _sounds?.StopLooped(handle, time);

        public int SpawnParticleEffect(int effectId, double x1, double y1, double x2, double y2, double x3, double y3,
            double x4, double y4, double duration, bool loop)
        {
            if (_hitEffects != null) return _hitEffects.Spawn(effectId, x1, y1, x2, y2, x3, y3, x4, y4, loop);
            return _particles != null ? _particles.Spawn(effectId, x1, y1, x2, y2, x3, y3, x4, y4, duration, loop) : _nextHandle++;
        }

        public void MoveParticleEffect(int handle, double x1, double y1, double x2, double y2, double x3, double y3,
            double x4, double y4)
        {
            _hitEffects?.Move(handle, x1, y1, x2, y2, x3, y3, x4, y4);
            _particles?.Move(handle, x1, y1, x2, y2, x3, y3, x4, y4);
        }

        public void DestroyParticleEffect(int handle)
        {
            _hitEffects?.Destroy(handle);
            _particles?.Destroy(handle);
        }

        public void Dispose()
        {
            if (_particleMeshes != null)
            {
                foreach (NextSekaiQuadMesh mesh in _particleMeshes) mesh.Dispose();
            }

            _stage.Dispose();
            _skinPatch?.Dispose();
            // The atlas's load took a reference to its bundle on device.
            if (_particleMeshes != null) AssetBundleUtility.UnloadAssetBundle(_effectBundle);
        }
    }
}
