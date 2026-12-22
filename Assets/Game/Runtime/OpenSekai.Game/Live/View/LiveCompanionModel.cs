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
        public static float[] Build(ChartPatterns chart, int transitions, List<double> judgments = null)
        {
            if (chart == null || chart.DurationSeconds <= 0 || transitions <= 0) return Array.Empty<float>();
            double span = chart.DurationSeconds / (transitions + 1);
            var cues = new float[transitions];
            // Only the song boot path owns this scratch list. Do not retain it in cached chart analysis.
            judgments?.RemoveAll(time => !double.IsFinite(time));
            judgments?.Sort();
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
                cues[i] = (float)(BurstStart(judgments, target, span, chart.NotesPerSecond) ?? at);
            }
            return cues;
        }

        // Practice clips can extend backwards over a long hold. Anchor a change to the
        // actual increase in judgments, within a separate window for each transition.
        private static double? BurstStart(List<double> notes, double target, double span, double average)
        {
            if (notes == null || notes.Count < 6 || span < 6) return null;
            const double WINDOW = 3;
            int left = 0, right = 0;
            double best = 0;
            double? start = null;
            for (int i = 0; i < notes.Count; i++)
            {
                double time = notes[i];
                if (time < target - span * .3 || i > 0 && notes[i - 1] == time) continue;
                if (time > target + span * .3) break;
                while (notes[left] < time - WINDOW) left++;
                while (right < notes.Count && notes[right] < time + WINDOW) right++;
                int before = i - left;
                int after = right - i;
                if (after < 6 || after < average * WINDOW * 1.25 || after < before * 1.5 ||
                    notes[right - 1] - time < 1) continue;
                double score = (after - before) * (1 - Math.Abs(time - target) / span);
                if (score <= best) continue;
                best = score;
                start = time;
            }
            return start;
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
        public static Func<Transform, MaterialCompanionAsset, IReadOnlyDictionary<string, byte[]>, LiveCompanionModel>
            PackLoader { get; set; }

        // Early KISKIL-LILLA packs put the second-stage performance in the FC slot.
        // Match the actual clips so custom outfits and corrected manifests keep their own timing.
        public static bool HasStagePerformance(MaterialCompanionAsset asset)
        {
            if (asset.IdleStages.Length != 1 || !asset.Motions.TryGetValue("fullCombo", out var fc) ||
                fc.Entry == null || !asset.Files.TryGetValue(fc.Entry, out var hash)) return false;
            var stage = asset.IdleStages[0];
            if (stage.Entry == null || !asset.Files.TryGetValue(stage.Entry, out var transition)) return false;
            return (transition, hash) is
                ("b61397e82378538bae466b6d21552cf7788626396edf006c35fea87c361f53a6", "67f74dc1766333b3752a26c55f0cd8e31a8ae32002ff7b9eeab3a7c5bea5201b") or
                ("d66b0b99d98b78f4f4bd977738bced2279922947fbedd7a88f9655cca1b77d6a", "b781de10c56dc477aa44d764548e6fe177f278ab9c27933a715dde95e6d2e848");
        }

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
            if (skin.CompanionAsset == null || skin.CompanionFiles == null) return null;
            try { model = PackLoader?.Invoke(parent, skin.CompanionAsset, skin.CompanionFiles); }
            catch (Exception error)
            {
                Debug.LogWarning("[Companion] Live2D 加载失败：" + error);
                return null;
            }
            if (model == null) return null;
            foreach (Transform node in model.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = parent.gameObject.layer;
            return model;
        }
    }
}
