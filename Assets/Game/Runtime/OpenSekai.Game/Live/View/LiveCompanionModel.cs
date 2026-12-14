using System;
using System.Collections.Generic;
using OpenSekai.MaterialPacks;
using UnityEngine;

namespace Sekai.Live
{
    /// <summary>Common playback and placement for bundled or pack-provided companion models.</summary>
    public abstract class LiveCompanionModel : MonoBehaviour
    {
        public static Func<Transform, MaterialCompanionAsset, IReadOnlyDictionary<string, byte[]>, LiveCompanionModel>
            PackLoader { get; set; }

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
                if (prefab == null || !prefab.Supported) return null;
                model = Instantiate(prefab, parent, false);
            }

            if (model == null) return null;
            foreach (Transform node in model.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = parent.gameObject.layer;
            return model;
        }
    }
}
