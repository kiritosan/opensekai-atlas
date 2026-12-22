using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Settings;
using Sekai;
using Sekai.Live;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal sealed class CompanionStage : IDisposable
    {
        private MaterialAudioPreparation _assets;
        private LiveCompanionView _view;
        internal string MotionInfo => _view?.MotionInfo;
        private string _voiceName, _lastClip;
        private int _resultStage = -1;

        internal static int ResultStage((string Source, int Stage) completed, string source, int count) =>
            completed.Source != null && completed.Source == source && (uint)completed.Stage <= (uint)count
                ? completed.Stage : -1;
        internal string LastVoice => _view?.LastVoice == null ? null : _voiceName ?? _view.LastVoice;
        internal void Rehearse(LiveCompanionPose trigger)
        {
            Silence();
            _view?.Rehearse(trigger);
        }
        internal void PreviewFinish() => _view?.PreviewFinish();
        internal int CurrentStage => _resultStage >= 0 ? _resultStage : _view?.CurrentStage ?? 0;
        internal void Configure(CompanionPreferences.Performance plan) =>
            _view?.ConfigureStages(plan.Mode, plan.Start);
        internal bool ShowingModel => _view?.ShowingModel == true;
        internal string RenderMode { get; private set; }
        internal bool Continuous => _view?.ContinuousIdle == true;
        internal bool PreviewNextStage() => _view?.PreviewNextStage() == true;
        private Camera _camera;
        private RenderTexture _texture;
        private GameObject _host;
        private RawImage _screen;
        private MaterialSpriteBinding _idle;
        private LiveMaterialAudio _custom;
        private int _request;
        private double _elapsed;
        private CompanionCadence _cadence;
        internal bool Light { get; private set; }

        private bool AllocateTarget(int size)
        {
            _texture = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
            try
            {
                if (_texture.Create()) return true;
            }
            catch (OutOfMemoryException) when (size > 320) { }
            _texture.Release();
            Object.Destroy(_texture);
            _texture = null;
            return false;
        }
        private bool _disposed;
        private bool _cacheVoice;
        private RawImage _ornament;
        private Texture2D _decoration;
        internal int FrameLimit { get; set; }
        private bool _voiceEnabled;
        private readonly System.Threading.SemaphoreSlim _decoder = new(1, 1);

        internal async Task<bool> Load(MaterialPackBindings source, RawImage screen, bool light, CancellationToken token, bool voice = true,
            CompanionPreferences preferences = null, (string Source, int Stage) completed = default, bool sceneActions = false, bool result = false)
        {
            token.ThrowIfCancellationRequested();
            var live = LiveSettingsStore.Shared.Load();
            var settings = new LiveSettingData
            {
                CompanionScale = LiveSettingData.MAX_COMPANION_SCALE,
                CompanionPositionX = .5f, CompanionPositionY = .5f,
                CompanionVoiceEnabled = voice && live.CompanionVoiceEnabled, CompanionVoiceVolume = live.CompanionVoiceVolume,
            };
            _idle = source.Hud.FirstOrDefault(b => b.Slot == MaterialHudSlots.COMPANION_IDLE);
            _cacheVoice = SystemInfo.systemMemorySize > 4096;
            _voiceEnabled = settings.CompanionVoiceEnabled && settings.CompanionVoiceVolume > 0f;
            var bindings = new MaterialPackBindings
            {
                Hud = source.Hud.Where(x => MaterialHudSlots.IsCompanion(x.Slot)).ToArray(),
                Audio = source.Audio.Where(x => MaterialPackAudio.CompanionSlots.Contains(x.Slot)).ToArray()
            };
            _assets = new MaterialAudioPreparation(bindings, null, homePreview: true);
            if (_assets.Hud == null) return false;
            var diagnostics = new List<string>();
            await _assets.PrepareAsync(diagnostics, token, settings);
            token.ThrowIfCancellationRequested();
            foreach (string warning in diagnostics) Debug.LogWarning(warning);

            // Keep the preview outside the home camera's frustum.
            _host = new GameObject("Companion stage");
            _host.transform.position = new Vector3(4096, 0, 0);
            var lens = new GameObject("Portrait camera");
            lens.transform.SetParent(_host.transform, false);
            lens.transform.localPosition = Vector3.back * 10;
            _camera = lens.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.orthographic = true;
            _camera.orthographicSize = 5;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.clear;
            _camera.allowHDR = false;
            _camera.allowMSAA = false;
            int size = light ? 320 : 640;
            // Only the render target depends on resolution. Keep the decoded model for the retry.
            if (!AllocateTarget(size))
            {
                token.ThrowIfCancellationRequested();
                if (light || !AllocateTarget(320)) return false;
                light = true;
                size = 320;
            }
            Light = light;
            _camera.targetTexture = _texture;
            _resultStage = ResultStage(completed, _idle?.Source, _assets.StageCount);
            if (_resultStage >= 0)
            {
                _assets.Hud.InitialStage = _resultStage;
                _assets.Hud.PerformanceMode = CompanionPerformanceMode.Fixed;
            }
            else if (preferences != null && _assets.PerformanceKey != null && _idle?.Media?.CompanionAsset?.SongStages == false)
            {
                var plan = preferences.ForOutfit(_assets.PerformanceKey, _assets.StageCount);
                _assets.Hud.InitialStage = plan.Start;
                _assets.Hud.PerformanceMode = plan.Mode;
            }
            _assets.Hud.HoldResult = result;
            if (sceneActions || result)
            {
                int phase = _assets.Hud.InitialStage;
                if (_assets.Hud.SelectSceneActions(phase)) _resultStage = phase;
            }
            _view = LiveCompanionView.Create(_host.transform, _assets.Hud, _assets.Audio, settings);
            _assets.Hud.ReleasePreviewFiles();
            if (_view == null) return false;
            _view.Place(_camera, new Rect(0, 0, size, size));
            if (!_view.ShowingModel) return false;
            RenderMode = "Live2D";
            var style = _idle?.Media?.Script;
            if (style?.Backdrop != null && UnityEngine.ColorUtility.TryParseHtmlString(style.Backdrop, out var tint))
                _camera.backgroundColor = tint;
            if (!light && CompanionScript.IsClip(style?.Ornament))
            {
                string path = Path.Combine(_idle.PackRoot, CompanionScript.OrnamentFile(style.Ornament));
                var bytes = await Task.Run(() => MaterialPackArchive.ReadVerified(path, style.Ornament), token);
                token.ThrowIfCancellationRequested();
                _decoration = MaterialPackTexture.Decode(bytes, path);
                _ornament = LibraryUi.CreateRect("Decoration", screen.transform).gameObject.AddComponent<RawImage>();
                _ornament.raycastTarget = false;
                _ornament.texture = _decoration;
            }
            Present(screen);
            return true;
        }

        internal void Present(RawImage screen)
        {
            if (_screen != null) { _screen.enabled = false; _screen.texture = null; }
            if (_ornament != null)
            {
                _ornament.transform.SetParent(screen.transform, false);
                LibraryUi.Stretch(_ornament.rectTransform);
            }
            _screen = screen;
            screen.texture = _texture;
            screen.enabled = true;
            _camera.enabled = true;
        }

        internal static CompanionScript Script(MaterialPackBindings source) =>
            source.Hud.FirstOrDefault(x => x.Slot == MaterialHudSlots.COMPANION_IDLE)?.Media?.Script;

        internal Vector2 Point(Vector2 uv) => _view.PreviewPoint(_camera, uv);

        internal static int PreviewLimit(int configured, bool light, bool docked) =>
            configured > 0 ? configured : light || docked ? 15 : 30;

        internal void Tick(bool covered = false, bool docked = false)
        {
            bool visible = !covered && Application.isFocused && _screen != null && _screen.isActiveAndEnabled;
            if (_host.activeSelf != visible) _host.SetActive(visible);
            if (!visible) return;
            float delta = Mathf.Min(Time.unscaledDeltaTime, .1f);
            _elapsed += delta;
            bool render = _cadence.Due(delta, PreviewLimit(FrameLimit, Light, docked));
            if (_camera.enabled != render) _camera.enabled = render;
            if (!render) return;
            _view.Draw((float)_elapsed);
            _elapsed = 0;
        }

        internal void Silence()
        {
            _request++;
            _voiceName = null;
            _view?.StopPreviewVoice();
            _custom?.Dispose();
            _custom = null;
        }

        internal static LiveCompanionPose ResultPose(int index, LiveCompanionPose original) => index switch
        {
            10 => LiveCompanionPose.AllPerfect,
            11 => LiveCompanionPose.FullCombo,
            12 or 13 or 14 => LiveCompanionPose.Clear,
            15 or 16 => LiveCompanionPose.Failure,
            _ => original
        };

        internal void ReactEvent(CompanionPreferences prefs, int index, LiveCompanionPose pose, int voice, string clip)
        {
            // Generated defaults include track numbers, grades and menu prompts.
            // Preserve explicit local edits and the dedicated manual audition path.
            if (_idle?.Media?.CompanionAsset?.ResultsOnly == true && !prefs.Variants.ContainsKey(index))
            {
                voice = 0;
                clip = null;
                pose = ResultPose(index, pose);
            }
            React(pose, voice, clip);
        }

        internal bool PlayPreparedVoice(LiveMaterialAudio audio, string cue) => _view.PreviewVoice(audio, cue);

        internal void ShowPose(LiveCompanionPose pose) => _view.Preview(pose, 0);

        internal void React(LiveCompanionPose pose, int voice, string clip = null)
        {
            Silence();
            if (!_voiceEnabled || !CompanionScript.IsClip(clip) ||
                _idle?.Media?.Script?.Events.Values.Any(options => options.Any(o => o.Clip == clip)) != true)
            {
                _view?.Preview(pose, voice);
                return;
            }
            _view?.Preview(pose, 0);
            _ = PlayClipAsync(clip, _request);
        }

        private readonly System.Random _random = new();

        internal string RehearseVoice(string cue)
        {
            var clip = CompanionVoices.PickLive(_idle?.Media?.CompanionAsset?.SpeechAt(CurrentStage)?.Clips, cue, _random);
            if (clip == null) return L.T("无匹配语音或本次未触发");
            if (!TryVoice(clip, LiveCompanionPose.Idle)) return L.T("语音未启用");
            return CompanionVoices.Subtitle(clip);
        }

        internal bool PlayBank(int index, LiveCompanionPose pose, out string subtitle)
        {
            subtitle = null;
            // Result speech can start before the first animation sample.
            var bank = _idle?.Media?.CompanionAsset?.SpeechAt(CurrentStage);
            var clip = CompanionVoices.PickEvent(bank?.Clips, index, _random, _lastClip);
            if (clip == null) return false;
            if (!TryVoice(clip, ResultPose(index, pose))) return false;
            subtitle = CompanionVoices.Subtitle(clip);
            return true;
        }

        internal bool TryVoice(CompanionVoice clip, LiveCompanionPose pose)
        {
            if (!_voiceEnabled || !CompanionScript.IsClip(clip?.Clip)) return false;
            Silence();
            _view.Preview(pose, 0);
            _lastClip = clip.Clip;
            _voiceName = clip.Name;
            _ = PlayClipAsync(clip.Clip, _request);
            return true;
        }

        internal static Task<(MaterialPackWave wave, float[] samples)> DecodeVoice(string root, string id, bool cache) =>
            Task.Run(() =>
            {
                string path = Path.Combine(root, CompanionScript.ClipFile(id));
                var bytes = cache ? CompanionMediaCache.Voice.Read(path, id) : MaterialPackArchive.ReadVerified(path, id);
                var wave = MaterialPackWave.Read(bytes);
                return (wave, wave.Decode(bytes, 0, wave.Frames));
            });

        private async Task PlayClipAsync(string id, int request)
        {
            await _decoder.WaitAsync();
            try
            {
                if (request != _request) return;
                var (wave, samples) = await DecodeVoice(_idle.PackRoot, id, _cacheVoice);
                if (request != _request) return;
                _custom = new LiveMaterialAudio(null);
                _custom.Bind(id, false, _custom.CreateClip(id, wave.Frames, wave.Channels, wave.Rate, samples));
                _view.PreviewVoice(_custom, id);
            }
            catch (Exception error) { Debug.LogWarning("[Companion] 语音加载失败 " + error.Message); }
            finally { _decoder.Release(); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_screen != null && _screen.texture == _texture) { _screen.enabled = false; _screen.texture = null; }
            Silence();
            if (_ornament != null)
            {
                _ornament.enabled = false;
                Object.Destroy(_ornament.gameObject);
            }
            if (_decoration != null) Object.Destroy(_decoration);
            _view?.Dispose();
            if (_camera != null) { _camera.enabled = false; _camera.targetTexture = null; }
            if (_host != null) Object.Destroy(_host);
            if (_texture != null) { _texture.Release(); Object.Destroy(_texture); }
            _assets?.Hud?.Dispose();
            _assets?.Audio?.Dispose();
        }
    }
}
