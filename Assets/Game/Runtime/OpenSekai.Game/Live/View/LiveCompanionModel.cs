using UnityEngine;

namespace Sekai.Live
{
    /// <summary>A model authored into this installation. Packs may select its registered resource ID.</summary>
    public abstract class LiveCompanionModel : MonoBehaviour
    {
        public abstract bool Supported { get; }
        public virtual Vector2 FramingSize => Vector2.zero;
        public abstract bool AttachCamera(Camera camera);

        /// <summary>Attaches the model before or after the lane's transparent sprites.</summary>
        public virtual bool AttachCamera(Camera camera, bool foreground) => AttachCamera(camera);
        public abstract float ReactionDuration(LiveCompanionPose pose);
        public abstract void Sample(LiveCompanionPose pose, float elapsed, float alpha, bool entered);

        internal static LiveCompanionModel Create(Transform parent, string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var prefab = Resources.Load<GameObject>("live/companions/" + id)?.GetComponent<LiveCompanionModel>();
            if (prefab == null || !prefab.Supported) return null;

            var model = Instantiate(prefab, parent, false);
            foreach (Transform node in model.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = parent.gameObject.layer;
            return model;
        }
    }
}
