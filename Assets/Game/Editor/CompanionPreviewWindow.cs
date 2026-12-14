using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using Sekai.Live;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.EditorTools
{
    internal sealed class CompanionPreviewWindow : EditorWindow
    {
        private string _zip, _status;
        private string[] _groups = Array.Empty<string>();
        private int _index, _voice;
        private LiveCompanionPose _pose;
        private CompanionStage _stage;
        private RawImage _image;
        private CancellationTokenSource _loading;
        private string _directory;
        private int _frame = -1;
        private CompanionScript _script;
        private int _response;
        private CompanionScript.Option[] _options = Array.Empty<CompanionScript.Option>();
        private string[] _labels = Array.Empty<string>();

        [MenuItem("OpenSekai/Companion/Preview ZIP")]
        private static void Open() => GetWindow<CompanionPreviewWindow>("伙伴预览");

        private void OnGUI()
        {
            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("请先在 Library 场景按 Play。", MessageType.Info);
                return;
            }
            using (new EditorGUI.DisabledScope(_loading != null))
            {
                if (GUILayout.Button("选择伙伴 ZIP"))
                {
                    string path = EditorUtility.OpenFilePanel("伙伴预览", "", "zip");
                    if (path.Length > 0) { _zip = path; _index = 0; _ = Load(); }
                }
                if (_groups.Length > 0)
                {
                    int next = EditorGUILayout.Popup("服装", _index, _groups);
                    if (next != _index) { _index = next; _ = Load(); }
                }
                if (!string.IsNullOrEmpty(_zip) && GUILayout.Button("重新读取")) _ = Load();
            }
            GUILayout.Label(_status ?? "");
            if (_stage == null || _image == null) return;
            _pose = (LiveCompanionPose)EditorGUILayout.EnumPopup("姿态与表情", _pose);
            _voice = EditorGUILayout.IntSlider("语音槽（0 静音）", _voice, 0, 6);
            if (GUILayout.Button("播放组合")) _stage.React(_pose, _voice);
            if (_options.Length > 0)
            {
                _response = EditorGUILayout.Popup("事件 / 反应", _response, _labels);
                var action = _options[_response];
                if (GUILayout.Button("播放事件与独立语音")) _stage.React((LiveCompanionPose)action.Pose, action.Voice, action.Clip);
                GUILayout.Label(action.Line ?? "");
            }
            if (GUILayout.Button("停止")) _stage.React(LiveCompanionPose.Idle, 0);
            var rect = GUILayoutUtility.GetRect(100, 10000, 100, 10000, GUILayout.ExpandHeight(true));
            if (_image.texture != null) GUI.DrawTexture(rect, _image.texture, ScaleMode.ScaleToFit);
        }

        private void Update()
        {
            if (_stage == null || _frame == Time.frameCount || !EditorApplication.isPlaying) return;
            _frame = Time.frameCount;
            _stage.Tick();
            Repaint();
        }

        private async Task Load()
        {
            if (_loading != null) return;
            Release();
            _status = "读取中…";
            using var source = new CancellationTokenSource();
            _loading = source;
            var token = source.Token;
            string dir = Path.Combine(Path.GetTempPath(), "AtlasPreview-" + Guid.NewGuid().ToString("N"));
            CompanionStage stage = null;
            GameObject host = null;
            try
            {
                var store = new MaterialPackStore(dir);
                var pack = await store.ImportAsync(_zip, token);
                token.ThrowIfCancellationRequested();
                var groups = pack.Groups.Where(g => g.Provides(MaterialHudSlots.COMPANION_IDLE)).ToArray();
                _groups = groups.Select(g => g.DisplayName ?? g.Id).ToArray();
                if (groups.Length == 0) throw new InvalidDataException("没有伙伴组");
                _index = Math.Min(_index, groups.Length - 1);
                var config = new MaterialPackConfiguration();
                config.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = pack.GroupReference(groups[_index].Id);
                var bindings = store.Bind(config);
                _script = CompanionStage.Script(bindings) ?? new CompanionScript();
                _options = _script.Events.Values.SelectMany(x => x).ToArray();
                _labels = _script.Events.SelectMany(p => p.Value.Select((_, i) => $"{p.Key} · {i + 1}")).ToArray();
                _response = 0;
                host = new GameObject("Preview surface", typeof(RectTransform), typeof(RawImage));
                host.hideFlags = HideFlags.HideAndDontSave;
                var image = host.GetComponent<RawImage>();
                stage = new CompanionStage();
                if (!await stage.Load(bindings, image, false, token)) throw new InvalidDataException("检查伙伴显示设置和模型适配器");
                token.ThrowIfCancellationRequested();
                _stage = stage;
                _image = image;
                _directory = dir;
                _status = pack.PackId;
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { _status = error.Message; }
            finally
            {
                _loading = null;
                if (_directory != dir)
                {
                    stage?.Dispose();
                    if (host != null) Destroy(host);
                    Cleanup(dir);
                }
            }
        }

        private static void Cleanup(string path)
        {
            if (path == null) return;
            try { if (Directory.Exists(path)) Directory.Delete(path, true); }
            catch (Exception e) { Debug.LogWarning(e.Message); }
        }

        private void OnEnable() => EditorApplication.playModeStateChanged += StateChanged;
        private void StateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode) Release();
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= StateChanged;
            Release();
        }

        private void Release()
        {
            _loading?.Cancel();
            _stage?.Dispose();
            _stage = null;
            if (_image != null) Destroy(_image.gameObject);
            Cleanup(_directory);
            _directory = null;
        }
    }
}
