using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Live2D.Cubism.Core;
using Live2D.Cubism.Rendering;
using Live2D.Cubism.Rendering.URP;
using Sekai.Live;
using OpenSekai.MaterialPacks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace OpenSekai.LocalLive2D
{
    public sealed class CubismCompanionPlayer : LiveCompanionModel
    {
        public CubismModel Model;
        public CubismRenderController Controller;
        public AnimationClip Rest;
        public AnimationClip[] Entry;
        public AnimationClip[] Loop;
        public Vector2 ModelFramingSize;

        private sealed class Binding
        {
            internal CubismParameter Target { get; set; }
            internal MaterialCompanionExpression.Parameter Modifier { get; set; }
            internal float Basis { get; set; }
        }

        private readonly Dictionary<LiveCompanionPose, (float Fade, Binding[] Bindings)> _expressions = new();
        private Binding[] _applied;

        internal void BindExpression(LiveCompanionPose pose, MaterialCompanionExpression expression)
        {
            var bindings = new List<Binding>();
            foreach (var modifier in expression.Parameters)
            {
                foreach (var parameter in Model.Parameters)
                {
                    if (parameter.Id != modifier.Id) continue;
                    bindings.Add(new Binding { Target = parameter, Modifier = modifier });
                    break;
                }
            }
            _expressions[pose] = (expression.FadeIn, bindings.ToArray());
        }

        private Camera _camera;
        private bool _foreground;
        private AnimationClip _sampled;
        private float _time = -1f;
        private float _modelAlpha = 1f;
        private float _lastAlpha = 1f;
        private LiveCompanionPose? _pose;
        private List<UnityEngine.Object> _runtimeAssets;

        [DllImport("Live2DCubismCore", EntryPoint = "csmGetVersion")]
        private static extern uint GetCoreVersion();

        public override Vector2 FramingSize => ModelFramingSize.x > 0f && ModelFramingSize.y > 0f
            ? ModelFramingSize : new Vector2(1.20f, 2.25f);

        public override bool Supported
        {
            get
            {
                if (Model == null || Controller == null || Rest == null || Entry == null || Loop == null) return false;
                try { return GetCoreVersion() != 0; }
                catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
                {
                    return false;
                }
            }
        }

        public override bool AttachCamera(Camera camera) => AttachCamera(camera, false);

        public override bool AttachCamera(Camera camera, bool foreground)
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline) return false;
            var cameraRenderer = camera.GetUniversalAdditionalCameraData().scriptableRenderer;
            for (int i = 0; i < pipeline.rendererDataList.Length; i++)
            {
                var renderer = pipeline.rendererDataList[i];
                if (renderer == null || pipeline.GetRenderer(i) != cameraRenderer) continue;

                if (!renderer.rendererFeatures.Exists(feature => feature is CompanionCubismRenderPass))
                {
                    var pass = ScriptableObject.CreateInstance<CompanionCubismRenderPass>();
                    pass.hideFlags = HideFlags.HideAndDontSave;
                    renderer.rendererFeatures.Add(pass);
                    renderer.SetDirty();
                }
                // The HUD camera and model transform can reorder tiny Z offsets. Keep the moc's drawable order.
                Controller.SortingMode = CubismSortingMode.BackToFrontOrder;
                _camera = camera;
                _foreground = foreground;
                if (isActiveAndEnabled) CompanionCubismRenderPass.SetCamera(this, _camera, _foreground);
                return true;
            }
            return false;
        }

        public override float ReactionDuration(LiveCompanionPose pose)
        {
            var clip = Entry[(int)pose];
            return clip != null ? clip.length : 1f;
        }

        internal AnimationClip BaseExit { get; set; }
        private readonly List<(AnimationClip Entry, AnimationClip Loop, AnimationClip Exit)> _stages = new();
        private float[] _cues;

        public override void ConfigureSong(float[] cues)
        {
            _cues = (float[])cues.Clone();
            _fromParameters ??= new float[Model.Parameters.Length];
            _fromParts ??= new float[Model.Parts.Length];
            float earliest = _initial == 0 ? Length(Entry[0]) : 0;
            for (int i = 0; i < _cues.Length; i++)
            {
                int target = _initial + i;
                var previous = target == 0 ? Loop[0] : _stages[target - 1].Loop;
                var next = ExitAt(target - 1) ?? _stages[target].Entry ?? _stages[target].Loop;
                float loopStart = i == 0 ? earliest : earliest - 2f;
                float at = Mathf.Max(earliest, _cues[i]);
                // Search five phases once at load, never during a frame or a practice seek.
                if (Length(previous) > 0 && next != null && at - earliest >= .3f)
                {
                    Rest.SampleAnimation(Model.gameObject, 0);
                    next.SampleAnimation(Model.gameObject, 0);
                    CapturePose(0);
                    float best = float.MaxValue;
                    for (int j = -2; j <= 2; ++j)
                    {
                        float candidate = at + j * .15f;
                        Rest.SampleAnimation(Model.gameObject, 0);
                        previous.SampleAnimation(Model.gameObject, Mathf.Repeat(candidate - loopStart, previous.length));
                        float cost = PoseDistance() + Mathf.Abs(j) * .015f;
                        if (cost >= best) continue;
                        best = cost;
                        _cues[i] = candidate;
                    }
                    Rest.SampleAnimation(Model.gameObject, 0);
                    _blendStart = -1;
                }
                else _cues[i] = at;
                earliest = _cues[i] + Length(ExitAt(target - 1)) + Length(_stages[target].Entry) + 2f;
            }
        }

        private int _initial;
        private bool _manual, _skipExit;
        private CompanionPerformanceMode _mode;
        public override string MotionInfo
        {
            get
            {
                string next = CurrentStage >= _stages.Count ? "末段" :
                    _mode == CompanionPerformanceMode.Fixed ? "固定" : $"下一段 {_clock.Next:F1}s";
                return $"{_sampled?.name} {_time:F2}s · blend {_blendDuration:F2}s · {next}";
            }
        }

        public override int CurrentStage => _clock.Index + 1;

        public override void ConfigureStages(CompanionPerformanceMode mode, int start)
        {
            Director?.Reset();
            _finish = false;
            _mode = mode;
            _initial = Mathf.Clamp(start, 0, _stages.Count);
        }

        private float _finishAt;
        private bool _finish;
        public override void FinishPerformance() => _finish = true;
        private readonly CompanionStageClock _clock = new();
        private float[] _fromParameters, _fromParts;
        private float _blendStart = -1f;
        private float _fromOpacity;

        private readonly Dictionary<string, AnimationClip> _performances = new();
        private string _voice;

        internal void ConfigureDirector(CompanionTrigger[] rules, Func<string, AnimationClip> load)
        {
            Director = new CompanionDirector(rules, path =>
            {
                var clip = load(path);
                _performances[path] = clip;
                return clip.length;
            }, Environment.TickCount);
        }

        public override string TakeVoice()
        {
            string cue = _voice;
            _voice = null;
            return cue;
        }

        internal void AddIdleStage(AnimationClip entry, AnimationClip loop, AnimationClip exit)
        {
            _stages.Add((entry, loop, exit));
        }

        private void SampleIdle(ref float elapsed, ref AnimationClip intro, ref AnimationClip hold, bool entered)
        {
            if (entered || _pose != LiveCompanionPose.Idle || elapsed < _clock.Start)
            {
                _skipExit = true;
                _manual = false;
                if (_initial == 0) _clock.Reset(Length(intro), Length(hold));
                else _clock.Reset(0, Length(_stages[_initial - 1].Loop), _initial - 1);
            }
            if (_mode == CompanionPerformanceMode.Song && _cues != null)
            {
                int section = CompanionTimeline.Section(_cues, elapsed);
                _skipExit = section == 0;
                _clock.Reset(0, 0, _initial + section - 1, section == 0 ? 0 : _cues[section - 1]);
            }
            else while ((_manual || _mode != CompanionPerformanceMode.Fixed) && _clock.Index + 1 < _stages.Count && elapsed >= _clock.Next)
            {
                _manual = _skipExit = false;
                var pair = _stages[_clock.Index + 1];
                _clock.Advance(Length(ExitAt(_clock.Index)) + Length(pair.Entry), pair.Loop.length);
            }
            elapsed -= _clock.Start;
            if (_clock.Index < 0) return;
            if (_skipExit)
            {
                intro = null;
                hold = _stages[_clock.Index].Loop;
                return;
            }
            var exit = ExitAt(_clock.Index - 1);
            if (elapsed < Length(exit))
            {
                intro = exit;
                hold = null;
                return;
            }
            elapsed -= Length(exit);
            (intro, hold, _) = _stages[_clock.Index];
        }

        private AnimationClip ExitAt(int index) => index < 0 ? BaseExit : _stages[index].Exit;
        private static float Length(AnimationClip clip) => clip == null ? 0f : clip.length;

        public override bool PreviewNextStage(float elapsed)
        {
            if (_clock.Index + 1 >= _stages.Count) return false;
            if (!_skipExit && _clock.Index >= 0)
            {
                var entry = _stages[_clock.Index].Entry;
                if (elapsed - _clock.Start < Length(ExitAt(_clock.Index - 1)) + Length(entry)) return false;
            }
            _manual = true;
            _clock.PreviewNext(elapsed);
            return true;
        }

        private void CapturePose(float time)
        {
            var parameters = Model.Parameters;
            var parts = Model.Parts;
            for (int i = 0; i < parameters.Length; i++) _fromParameters[i] = parameters[i].Value;
            for (int i = 0; i < parts.Length; i++) _fromParts[i] = parts[i].Opacity;
            _fromOpacity = _modelAlpha;
            _blendStart = time;
        }

        private float _blendDuration;

        private float PoseDistance()
        {
            float sum = 0, peak = 0;
            var parameters = Model.Parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                var p = parameters[i];
                float range = Mathf.Max(.001f, p.MaximumValue - p.MinimumValue);
                float delta = Mathf.Clamp01(Mathf.Abs(_fromParameters[i] - p.Value) / range);
                peak = Mathf.Max(peak, delta);
                sum += delta * delta;
            }
            var parts = Model.Parts;
            for (int i = 0; i < parts.Length; i++)
                peak = Mathf.Max(peak, Mathf.Abs(_fromParts[i] - parts[i].Opacity));
            return .55f * peak + .45f * Mathf.Sqrt(sum / Mathf.Max(1, parameters.Length));
        }

        private void BlendPose(float time)
        {
            if (_blendStart < 0) return;
            float t = Mathf.SmoothStep(0f, 1f, (time - _blendStart) / _blendDuration);
            if (t >= 1f) { _blendStart = -1f; return; }
            var parameters = Model.Parameters;
            var parts = Model.Parts;
            for (int i = 0; i < parameters.Length; i++)
                parameters[i].Value = Mathf.Lerp(_fromParameters[i], parameters[i].Value, t);
            for (int i = 0; i < parts.Length; i++)
                parts[i].Opacity = Mathf.Lerp(_fromParts[i], parts[i].Opacity, t);
            _modelAlpha = Mathf.Lerp(_fromOpacity, _modelAlpha, t);
        }

        public override void Sample(LiveCompanionPose pose, float elapsed, float alpha, bool entered)
        {
            if (_speaking) { _mouth.Value = _basis; _speaking = false; }
            // Restore the sampled base even when the clip is paused or has no curve for this parameter.
            if (_applied != null)
            {
                foreach (var binding in _applied) binding.Target.Value = binding.Basis;
                _applied = null;
            }
            // Allocate during initialization, never on a section change.
            _fromParameters ??= new float[Model.Parameters.Length];
            _fromParts ??= new float[Model.Parts.Length];
            float poseTime = elapsed;
            var intro = Entry[(int)pose];
            var hold = Loop[(int)pose];
            if (pose == LiveCompanionPose.Idle)
            {
                if (entered) _finish = false;
                if (_finish && ExitAt(_clock.Index) != null)
                {
                    if (_sampled != ExitAt(_clock.Index)) _finishAt = elapsed;
                    intro = ExitAt(_clock.Index);
                    hold = null;
                    elapsed -= _finishAt;
                }
                else if (_stages.Count != 0) SampleIdle(ref elapsed, ref intro, ref hold, entered);
            }
            if (Director != null && pose == LiveCompanionPose.Idle && hold != null && elapsed >= Length(intro))
            {
                var sample = Director.Sample(CurrentStage, elapsed - Length(intro), Length(hold), _finish);
                _voice = sample.Voice;
                intro = sample.Motion == null ? null : _performances[sample.Motion];
                elapsed = sample.Time;
            }
            var clip = intro;
            float time = elapsed;
            float introLength = intro != null ? intro.length : 0f;
            if (intro == null || elapsed >= introLength && hold != null)
            {
                clip = hold;
                if (hold != null && hold.length > 0f)
                    time = Mathf.Repeat(elapsed - introLength, hold.length);
            }
            if (clip != null) time = Mathf.Min(time, clip.length);
            bool changed = _pose != pose || entered || _sampled != clip;
            if (poseTime < _blendStart) _blendStart = -1f;
            if (changed)
            {
                if (_pose.HasValue && !(entered && pose == LiveCompanionPose.Idle && _pose == pose))
                    CapturePose(poseTime);
                else _blendStart = -1f;
            }
            if (changed || _blendStart >= 0f) Rest.SampleAnimation(Model.gameObject, 0f);
            if (changed || _time != time || _blendStart >= 0f)
            {
                Controller.Opacity = 1f;
                if (clip != null) clip.SampleAnimation(Model.gameObject, time);
                _modelAlpha = Controller.Opacity;
                if (changed && _blendStart >= 0)
                    _blendDuration = CompanionTimeline.BlendSeconds(PoseDistance(), Length(clip));
                BlendPose(poseTime);
                _sampled = clip;
                _time = time;
                _pose = pose;
                Controller.Opacity = _modelAlpha * alpha;
            }
            else if (_lastAlpha != alpha)
            {
                Controller.Opacity = _modelAlpha * alpha;
            }
            if (_expressions.TryGetValue(pose, out var expression))
            {
                float weight = expression.Fade <= 0 ? 1f : Mathf.Clamp01(elapsed / expression.Fade);
                _applied = expression.Bindings;
                foreach (var binding in _applied)
                {
                    var target = binding.Target;
                    binding.Basis = target.Value;
                    target.Value = binding.Modifier.Apply(binding.Basis, weight, target.MinimumValue, target.MaximumValue);
                }
            }
            _lastAlpha = alpha;
        }

        private CubismParameter _mouth;
        private float _basis;
        private bool _searched, _speaking;

        public override void Mouth(float level)
        {
            if (!_searched)
            {
                _searched = true;
                foreach (var parameter in Model.Parameters)
                    if (parameter.Id == "ParamMouthOpenY") { _mouth = parameter; break; }
            }
            if (_mouth == null || level <= .01f) return;
            _basis = _mouth.Value;
            _speaking = true;
            _mouth.Value = Mathf.Max(_basis, Mathf.Lerp(_mouth.MinimumValue, _mouth.MaximumValue, level));
        }

        private void OnEnable()
        {
            _pose = null;
            if (_camera != null) CompanionCubismRenderPass.SetCamera(this, _camera, _foreground);
        }

        private void OnDisable() => CompanionCubismRenderPass.Remove(this);

        internal void OwnRuntimeAssets(List<UnityEngine.Object> assets) => _runtimeAssets = assets;

        private void OnDestroy()
        {
            if (_runtimeAssets == null) return;
            foreach (var asset in _runtimeAssets) Destroy(asset);
        }
    }

    internal sealed class CompanionCubismRenderPass : CubismRenderPassFeature
    {
        private static readonly Dictionary<CubismCompanionPlayer, (Camera Camera, bool Foreground)> _cameras = new();
        private CubismRenderPass _backgroundPass;
        private CubismRenderPass _foregroundPass;

        internal static void SetCamera(CubismCompanionPlayer model, Camera camera, bool foreground) =>
            _cameras[model] = (camera, foreground);

        internal static void Remove(CubismCompanionPlayer model) => _cameras.Remove(model);

        public override void Create()
        {
            _backgroundPass = new CubismRenderPass
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents,
                requiresIntermediateTexture = true
            };
            _foregroundPass = new CubismRenderPass
            {
                renderPassEvent = RenderPassEvent.AfterRenderingTransparents,
                requiresIntermediateTexture = true
            };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            foreach (var placement in _cameras.Values)
            {
                if (placement.Camera != renderingData.cameraData.camera) continue;
                // A live camera has one companion. The two passes bracket the lane and its notes.
                renderer.EnqueuePass(placement.Foreground ? _foregroundPass : _backgroundPass);
                return;
            }
        }
    }
}
