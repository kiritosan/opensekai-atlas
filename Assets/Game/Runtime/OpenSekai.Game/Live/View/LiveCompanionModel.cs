using System;
using System.Collections.Generic;
using OpenSekai.MaterialPacks;
using UnityEngine;

namespace Sekai.Live
{
    public enum CompanionPerformanceMode { Automatic, Fixed, Song }

    /// <summary>Follow authored sections in order. Only a new session rewinds to the initial loop.</summary>
    public sealed class CompanionStageClock
    {
        public int Index { get; private set; } = -1;
        public float Start { get; private set; }
        public float Next { get; private set; }

        public void Reset(float entry, float loop, int index = -1, float start = 0)
        {
            Index = index;
            Start = start;
            Next = start + Duration(entry, loop);
        }

        public void Advance(float entry, float loop)
        {
            Index++;
            Start = Next;
            Next += Duration(entry, loop);
        }

        public void PreviewNext(float elapsed) => Next = elapsed;

        // Switch at a complete loop boundary, even for clips shorter than the minimum hold.
        private static float Duration(float entry, float loop) =>
            entry + (loop > 0 ? loop * System.Math.Max(2, MathF.Ceiling(12f / loop)) : 12f);
    }

    /// <summary>Common playback and placement for bundled or pack-provided companion models.</summary>
    public abstract class LiveCompanionModel : MonoBehaviour
    {
        public static Func<Transform, MaterialCompanionAsset, IReadOnlyDictionary<string, byte[]>, LiveCompanionModel>
            PackLoader { get; set; }

        public virtual int CurrentStage => 0;
        public virtual void ConfigureStages(CompanionPerformanceMode mode, int start) { }
        public virtual void FinishPerformance() { }
        public virtual bool PreviewNextStage(float elapsed) => false;
        public virtual void Mouth(float level) { }
        public abstract bool Supported { get; }
        public virtual Vector2 FramingSize => Vector2.zero;
        public abstract bool AttachCamera(Camera camera);

        /// <summary>Attaches the model before or after the lane's transparent sprites.</summary>
        public virtual bool AttachCamera(Camera camera, bool foreground) => AttachCamera(camera);
        public abstract float ReactionDuration(LiveCompanionPose pose);
        public abstract void Sample(LiveCompanionPose pose, float elapsed, float alpha, bool entered);

        internal static LiveCompanionModel Create(Transform parent, LiveHudSkin skin)
        {
            LiveCompanionModel model;
            if (skin.CompanionAsset != null)
            {
                if (skin.CompanionFiles == null) return null;
                try { model = PackLoader?.Invoke(parent, skin.CompanionAsset, skin.CompanionFiles); }
                catch (Exception error)
                {
                    Debug.LogWarning("[Companion] Live2D 加载失败：" + error.Message);
                    return null;
                }
            }
            else
            {
                if (string.IsNullOrEmpty(skin.CompanionModel)) return null;
                var prefab = Resources.Load<GameObject>("live/companions/" + skin.CompanionModel)?.GetComponent<LiveCompanionModel>();
                if (prefab == null || !prefab.Supported)
                {
                    Debug.LogWarning("[Companion] " + skin.CompanionModel +
                        (prefab == null ? " · 安装包缺少内置模型" : " · 内置模型或 Cubism 运行库不可用"));
                    return null;
                }
                model = Instantiate(prefab, parent, false);
            }

            if (model == null) return null;
            foreach (Transform node in model.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = parent.gameObject.layer;
            return model;
        }
    }
}
