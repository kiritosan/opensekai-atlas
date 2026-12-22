using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework.Json;
using Live2D.Cubism.Rendering;
using OpenSekai.MaterialPacks;
using Sekai.Live;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OpenSekai.LocalLive2D
{
    internal static class CubismPackCompanionLoader
    {
        private const string ROOT = "pack/";

        // Cubism groups identical masks independent of order. A single atlas holds 36
        // groups, multiple atlases hold 32 each. Compute this once at model creation.
        private static int MaskBuffers(IEnumerable<CubismDrawable[]> masks)
        {
            int groups = masks.Select(set => string.Join("\0", set.Select(d => d.Id).OrderBy(id => id, StringComparer.Ordinal)))
                .Distinct().Count();
            return groups <= 36 ? 1 : (groups + 31) / 32;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register() => LiveCompanionModel.PackLoader = Create;

        internal static LiveCompanionModel Create(Transform parent, MaterialCompanionAsset spec,
            IReadOnlyDictionary<string, byte[]> files)
        {
            var root = new GameObject("Cubism companion");
            root.transform.SetParent(parent, false);
            var player = root.AddComponent<CubismCompanionPlayer>();
            var assets = new List<Object>();
            player.OwnRuntimeAssets(assets);
            var textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            var clips = new Dictionary<string, AnimationClip>(StringComparer.Ordinal);
            try
            {
                var source = CubismModel3Json.LoadAtPath(ROOT + spec.File, ReadAsset);
                if (source == null || source.Moc3 == null || !CubismMoc.HasMocConsistency(source.Moc3))
                    throw new InvalidDataException("Cubism 模型与当前运行库不兼容：" + spec.File);
                if (source.Textures == null || source.Textures.Length == 0)
                    throw new InvalidDataException("Cubism 模型缺少贴图：" + spec.File);
                int count = Enum.GetValues(typeof(LiveCompanionPose)).Length;
                player.Entry = new AnimationClip[count];
                player.Loop = new AnimationClip[count];
                foreach (var item in spec.Motions)
                {
                    int pose = (int)Enum.Parse<LiveCompanionPose>(item.Key, true);
                    player.Entry[pose] = Clip(item.Value.Entry);
                    player.Loop[pose] = Clip(item.Value.Loop);
                }

                if (spec.Motions.TryGetValue("idle", out var idle)) player.BaseExit = Clip(idle.Exit);
                if (LiveCompanionModel.HasStagePerformance(spec))
                    player.StagePerformance = player.Entry[(int)LiveCompanionPose.FullCombo];
                foreach (var stage in spec.IdleStages)
                    player.AddIdleStage(Clip(stage.Entry), Clip(stage.Loop), Clip(stage.Exit));

                var model = source.ToModel();
                if (model == null) throw new InvalidDataException("无法实例化 Cubism 模型：" + spec.File);
                model.transform.SetParent(root.transform, false);
                assets.Add(model.Moc);
                player.Model = model;
                foreach (var item in spec.Motions)
                {
                    if (item.Value.Expression == null) continue;
                    var pose = (LiveCompanionPose)Enum.Parse(typeof(LiveCompanionPose), item.Key, true);
                    var json = (string)ReadAsset(typeof(string), ROOT + item.Value.Expression);
                    player.BindExpression(pose, MaterialCompanionExpression.Decode(json));
                }
                player.Controller = model.GetComponent<CubismRenderController>();
                if (player.Controller == null) throw new InvalidDataException("Cubism 模型缺少渲染组件：" + spec.File);
                int drawableBuffers = MaskBuffers(model.Drawables.Where(d => d.IsMasked).Select(d => d.Masks));
                int offscreenBuffers = model.Offscreens == null ? 1 :
                    MaskBuffers(model.Offscreens.Where(o => o.IsMasked).Select(o => o.Masks));
                // Mask-free models have no mask controller. Keep the SDK default for one atlas.
                int buffers = Math.Max(drawableBuffers, offscreenBuffers);
                if (buffers > 1) player.Controller.MaskTextureController.RenderTextureCount = buffers;
                if (model.TryGetComponent<Animator>(out var animator)) animator.enabled = false;
                var rest = new AnimationClip { name = "Companion rest", legacy = true };
                assets.Add(rest);
                foreach (var parameter in model.Parameters)
                    rest.SetCurve("Parameters/" + parameter.Id, typeof(CubismParameter),
                        nameof(CubismParameter.Value), AnimationCurve.Constant(0f, 1f, parameter.DefaultValue));
                foreach (var part in model.Parts)
                    rest.SetCurve("Parts/" + part.Id, typeof(CubismPart),
                        nameof(CubismPart.Opacity), AnimationCurve.Constant(0f, 1f, part.Opacity));
                player.Rest = rest;
                for (int i = 1; i < count; i++)
                    if (player.Entry[i] == null && player.Loop[i] == null)
                        player.Loop[i] = player.Loop[(int)LiveCompanionPose.Idle];

                player.Sample(LiveCompanionPose.Idle, 0f, 1f, true);
                model.ForceUpdateNow();
                player.Controller.OnLateUpdate();
                FrameModel(player);
                return player;
            }
            catch
            {
                if (Application.isPlaying) Object.Destroy(root);
                else Object.DestroyImmediate(root);
                throw;
            }

            object ReadAsset(Type type, string virtualPath)
            {
                virtualPath = virtualPath.Replace('\\', '/');
                if (!virtualPath.StartsWith(ROOT, StringComparison.Ordinal))
                    throw new InvalidDataException("无效的 Cubism 路径：" + virtualPath);
                string path = virtualPath.Substring(ROOT.Length);
                if (!files.TryGetValue(path, out var bytes))
                    throw new InvalidDataException("缺少 Cubism 文件：" + path);
                if (type == typeof(byte[])) return bytes;
                if (type == typeof(string)) return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
                if (type != typeof(Texture2D)) throw new NotSupportedException(type.FullName);
                if (textures.TryGetValue(path, out var texture)) return texture;
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = path, wrapMode = TextureWrapMode.Clamp };
                assets.Add(texture);
                if (!texture.LoadImage(bytes, true)) throw new InvalidDataException("无法读取 Cubism 贴图：" + path);
                textures.Add(path, texture);
                return texture;
            }

            AnimationClip Clip(string path)
            {
                if (path == null) return null;
                if (clips.TryGetValue(path, out var clip)) return clip;
                var motion = CubismMotion3Json.LoadFrom((string)ReadAsset(typeof(string), ROOT + path));
                if (motion == null || !float.IsFinite(motion.Meta.Duration) || motion.Meta.Duration <= 0f || motion.Meta.Duration > 60f)
                    throw new InvalidDataException("无效的 Cubism 动作：" + path);
                clip = motion.ToAnimationClip();
                assets.Add(clip);
                clips.Add(path, clip);
                return clip;
            }
        }

        private static void FrameModel(CubismCompanionPlayer player)
        {
            var model = player.Model;
            var renderers = model.GetComponentsInChildren<MeshRenderer>(true)
                .Where(renderer => renderer.bounds.size.sqrMagnitude > 0f).ToArray();
            if (renderers.Length == 0) throw new InvalidDataException("Cubism 模型缺少可渲染网格。");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
            float scale = Mathf.Min(1.76f / bounds.size.x, 2.25f / bounds.size.y);
            if (!float.IsFinite(scale) || bounds.size.x <= 0f || bounds.size.y <= 0f)
                throw new InvalidDataException("Cubism 模型尺寸无效。");
            model.transform.localScale = Vector3.one * scale;
            model.transform.localPosition = -player.transform.InverseTransformPoint(bounds.center) * scale;
            player.ModelFramingSize = (Vector2)bounds.size * scale * 1.07f;
        }
    }
}
