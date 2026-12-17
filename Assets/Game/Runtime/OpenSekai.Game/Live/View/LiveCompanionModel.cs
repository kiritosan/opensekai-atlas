using System;
using OpenSekai.Shared.Scoring;
using System.Collections.Generic;
using OpenSekai.MaterialPacks;
using UnityEngine;
using OpenSekai.Shared.Localization;

namespace Sekai.Live
{
    public enum CompanionPerformanceMode { Automatic, Fixed, Song }

    public static class CompanionTimeline
    {
        // Keep short authored entries visible even when the two poses are far apart.
        public static float BlendSeconds(float distance, float clipLength)
        {
            float duration = .12f + .34f * Math.Clamp(distance, 0f, 1f);
            return clipLength > 0 ? Math.Min(duration, clipLength * .5f) : duration;
        }

        // Pick a nearby phrase without changing the order authored by the model creator.
        public static float[] Build(ChartPatterns chart, int transitions)
        {
            if (chart == null || chart.DurationSeconds <= 0 || transitions <= 0) return Array.Empty<float>();
            double span = chart.DurationSeconds / (transitions + 1);
            var cues = new float[transitions];
            var phrases = new[] { ChartPattern.All, ChartPattern.LateBurst, ChartPattern.Finale,
                ChartPattern.HoldFlicks, ChartPattern.Wide, ChartPattern.Alternating, ChartPattern.Chords };
            for (int i = 0; i < transitions; i++)
            {
                double target = chart.FirstSecond + (i + 1) * span;
                double at = target;
                foreach (var pattern in phrases)
                {
                    var clip = chart.PracticeClip(pattern);
                    if (!clip.HasValue || Math.Abs(clip.Value.Start - target) > span * .3) continue;
                    at = clip.Value.Start;
                    break;
                }
                cues[i] = (float)at;
            }
            return cues;
        }

        public static int Section(float[] cues, float time)
        {
            int section = 0;
            while (section < cues.Length && time >= cues[section]) section++;
            return section;
        }
    }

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
        private const string RESOURCE_FOLDER = "live/companions/";

        public static Func<Transform, MaterialCompanionAsset, IReadOnlyDictionary<string, byte[]>, LiveCompanionModel>
            PackLoader { get; set; }

        public virtual void ConfigureSong(float[] cues) { }
        public virtual string MotionInfo => "";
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
                var prefab = Resources.Load<GameObject>(RESOURCE_FOLDER + skin.CompanionModel)?.GetComponent<LiveCompanionModel>();
                if (prefab == null || !prefab.Supported)
                {
                    Debug.LogWarning("[Companion] " + skin.CompanionModel +
                        (prefab == null ? " · 安装包缺少内置模型" : " · 内置模型或 Cubism 运行库不可用")); // l10n-ignore: diagnostic log only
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
