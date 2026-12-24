using System;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace OpenSekai.EditorTools
{
    internal static class DjMotionGallery
    {
        private const string MENU = "OpenSekai/DJ/Export Motion Gallery";
        private const int WIDTH = 320;
        private const int HEIGHT = 368;
        private const int GRID = 4;
        private static bool _busy;

        [MenuItem(MENU, true)]
        private static bool CanExport() => EditorApplication.isPlaying && !_busy;

        [MenuItem(MENU)]
        private static void Export() => Generate(MaterialPackStore.Shared, "TestResults/DjMotionGallery", true).Forget();

        internal static async UniTask Generate(MaterialPackStore store, string folder, bool reveal)
        {
            if (!CanExport()) throw new InvalidOperationException("Enter Play Mode and wait for the current export to finish.");
            _busy = true;
            try
            {
                var token = Application.exitCancellationToken;
                using var theme = await DjTheme.Load(store, null, token, actors: true);
                if (theme.Left == null || theme.Right == null)
                    throw new InvalidDataException("Select a DJ background with both live Spine rigs.");
                string template = File.ReadAllText("Tools/DjMotionGallery.html");
                string destination = Path.GetFullPath(Path.Combine(folder, "index.html"));
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                var rows = new StringBuilder();
                using (var studio = new Studio())
                {
                    await studio.Capture(theme, true, rows, token);
                    await studio.Capture(theme, false, rows, token);
                }
                token.ThrowIfCancellationRequested();
                File.WriteAllText(destination, template.Replace("/*CLIPS*/", rows.ToString()), new UTF8Encoding(false));
                Debug.Log("DJ motion gallery: " + destination);
                if (reveal) EditorUtility.RevealInFinder(destination);
            }
            catch (OperationCanceledException) { }
            finally
            {
                EditorUtility.ClearProgressBar();
                _busy = false;
            }
        }

        private sealed class Studio : IDisposable
        {
            private readonly Camera _camera;
            private readonly RectTransform _canvas;
            private readonly RenderTexture _target;
            private readonly Texture2D _sheet;

            internal Studio()
            {
                _target = RenderTexture.GetTemporary(WIDTH, HEIGHT, 24, RenderTextureFormat.ARGB32);
                _sheet = new Texture2D(WIDTH * GRID, HEIGHT * GRID, TextureFormat.RGB24, false);
                _camera = new GameObject("DJ Preview Camera").AddComponent<Camera>();
                _camera.enabled = false;
                _camera.orthographic = true;
                // Leave space for poses that reach beyond the in-game wing mask.
                _camera.orthographicSize = HEIGHT * .70f;
                _camera.targetTexture = _target;
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.transform.position = new Vector3(16000, 16053, -10);
                _camera.farClipPlane = 20;
                var canvas = new GameObject("DJ Preview Canvas", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.worldCamera = _camera;
                _canvas = (RectTransform)canvas.transform;
                _canvas.position = new Vector3(16000, 16000, 0);
                _canvas.sizeDelta = new Vector2(WIDTH, HEIGHT);
            }

            internal async UniTask Capture(DjTheme theme, bool left, StringBuilder rows, CancellationToken token)
            {
                string actor = left ? "Sera" : "Rane";
                var data = left ? theme.Left : theme.Right;
                _camera.backgroundColor = left ? new Color32(39, 33, 72, 255) : new Color32(60, 29, 52, 255);
                var area = LibraryUi.CreateRect(actor, _canvas);
                LibraryUi.Stretch(area);
                var console = LibraryUi.CreateRect("Console", area);
                console.anchorMin = console.anchorMax = new Vector2(.5f, 0);
                var image = console.gameObject.AddComponent<RawImage>();
                image.texture = theme[left ? "dj-rig/left/deck.png" : "dj-rig/right/deck.png"];
                var mesh = new DjActorMesh(area, theme, left, console);
                int index = 0;
                foreach (var clip in data.Animations)
                {
                    token.ThrowIfCancellationRequested();
                    if (EditorUtility.DisplayCancelableProgressBar("DJ Motion Gallery", actor + " / " + clip.Name,
                        (left ? 0 : .5f) + .5f * index++ / data.Animations.Count))
                        throw new OperationCanceledException();
                    var skeleton = new Spine.Skeleton(data);
                    var state = new Spine.AnimationState(new Spine.AnimationStateData(data));
                    state.SetAnimation(0, clip, false);
                    int count = clip.Duration > 0 ? GRID * GRID : 1;
                    float step = clip.Duration / (GRID * GRID);
                    for (int frame = 0; frame < count; frame++)
                    {
                        int ticks = Mathf.Max(1, Mathf.CeilToInt(step * 60));
                        float dt = frame == 0 ? 0 : step / ticks;
                        for (int i = 0; i < (frame == 0 ? 1 : ticks); i++)
                        {
                            skeleton.Update(dt);
                            state.Update(dt);
                            state.Apply(skeleton);
                            skeleton.UpdateWorldTransform(frame == 0 ? Spine.Physics.Reset : Spine.Physics.Update);
                        }
                        mesh.Draw(skeleton, 1);
                        Canvas.ForceUpdateCanvases();
                        var previous = RenderTexture.active;
                        try
                        {
                            _camera.Render();
                            RenderTexture.active = _target;
                            _sheet.ReadPixels(new Rect(0, 0, WIDTH, HEIGHT), frame % GRID * WIDTH,
                                (GRID - 1 - frame / GRID) * HEIGHT, false);
                        }
                        finally { RenderTexture.active = previous; }
                    }
                    var name = Convert.ToBase64String(Encoding.UTF8.GetBytes(clip.Name));
                    byte[] jpeg;
                    if (count == 1)
                    {
                        var still = new Texture2D(WIDTH, HEIGHT, TextureFormat.RGB24, false);
                        try
                        {
                            still.SetPixels(_sheet.GetPixels(0, HEIGHT * (GRID - 1), WIDTH, HEIGHT));
                            jpeg = still.EncodeToJPG(89);
                        }
                        finally { Object.Destroy(still); }
                    }
                    else jpeg = _sheet.EncodeToJPG(89);
                    rows.Append("['").Append(actor).Append("','").Append(name).Append("',")
                        .Append(Mathf.RoundToInt(clip.Duration * 1000)).Append(',').Append(clip.Timelines.Count)
                        .Append(",'").Append(Convert.ToBase64String(jpeg)).Append("'],").AppendLine();
                    await UniTask.NextFrame(cancellationToken: token);
                }
                area.gameObject.SetActive(false);
            }

            public void Dispose()
            {
                if (_camera != null)
                {
                    _camera.targetTexture = null;
                    Object.Destroy(_camera.gameObject);
                }
                if (_canvas != null) Object.Destroy(_canvas.gameObject);
                Object.Destroy(_sheet);
                RenderTexture.ReleaseTemporary(_target);
            }
        }
    }
}
