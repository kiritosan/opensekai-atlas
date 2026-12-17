using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using OpenSekai.Live.Conversion;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Settings;
using Sekai;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Runs one of the shop's stages for its exchange card: the live as the resource pack page's demo
    /// draws it (<see cref="LiveDemoController"/>), with the built-in skins, a chart with no notes and
    /// no result, so only the stage moves behind the empty lanes. It plays whether or not the stage is
    /// owned or in use, always moving, and reads the player's other live settings as they are.
    /// </summary>
    internal sealed class ShopStageDemo : IDisposable
    {
        /// <summary>Far from the page cameras, and from where the resource pack page puts its own demo.</summary>
        private static readonly Vector3 _stagePosition = new Vector3(0f, -8000f, 0f);

        /// <summary>The texture's height; its width follows the screen's shape, as the live lays out for it.</summary>
        private const int TEXTURE_HEIGHT = 720;

        /// <summary>Lets the card spring in before the live's views are built.</summary>
        private const int SETTLE_MILLISECONDS = 280;

        private static string Title => L.T("动态背景预览");

        private readonly Transform _parent;
        private RenderTexture _texture;
        private LiveDemoController _current;
        private string _wanted;
        private CancellationTokenSource _pending;

        internal ShopStageDemo(Transform parent)
        {
            _parent = parent;
        }

        /// <summary>The demo started, stopped or could not start.</summary>
        internal event Action Changed;

        /// <summary>What the demo draws into; null until the first one starts.</summary>
        internal Texture Texture => _texture;

        /// <summary>True once a stage draws into the texture.</summary>
        internal bool IsRunning => _current != null;

        /// <summary>The stage playing or about to; null when there is none.</summary>
        internal string StageId => _wanted;

        /// <summary>The live's width over its height: the screen's.</summary>
        internal static float Aspect =>
            UnityEngine.Screen.height > 0 ? (float)UnityEngine.Screen.width / UnityEngine.Screen.height : 16f / 9f;

        /// <summary>Plays the stage <paramref name="stageId"/>; the one already playing is left alone.</summary>
        internal void Show(string stageId)
        {
            // Outside play mode (the edit mode tests) there is no live to run.
            if (!Application.isPlaying || LiveStages.Find(stageId) == null)
            {
                Stop();
                return;
            }

            if (string.Equals(stageId, _wanted, StringComparison.Ordinal) && (_current != null || _pending != null)) return;
            Stop();
            _wanted = stageId;
            var cancellation = new CancellationTokenSource();
            _pending = cancellation;
            StartAsync(stageId, cancellation).Forget();
        }

        /// <summary>Ends the demo (the card closed).</summary>
        internal void Stop()
        {
            _pending?.Cancel();
            _pending = null;
            _wanted = null;
            // The GPU side goes with the demo; the object stays and is created again for the next one (R-E-g8).
            // Destroy waits for the end of the frame, so the demo is switched off first: releasing a texture a
            // camera still draws into is an error.
            LiveDemoController current = _current;
            _current = null;
            if (current != null)
            {
                if (current.BaseCamera != null) current.BaseCamera.targetTexture = null;
                current.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(current.gameObject);
            }
            if (_texture != null) _texture.Release();
            if (current != null) Changed?.Invoke();
        }

        public void Dispose()
        {
            Stop();
            if (_texture == null) return;
            _texture.Release();
            UnityEngine.Object.Destroy(_texture);
            _texture = null;
        }

        private async UniTaskVoid StartAsync(string stageId, CancellationTokenSource cancellation)
        {
            CancellationToken token = cancellation.Token;
            try
            {
                await UniTask.Delay(SETTLE_MILLISECONDS, DelayType.UnscaledDeltaTime, PlayerLoopTiming.Update, token);
                // The settings read Screen.dpi, which the Editor allows on the main thread only: build them before the worker.
                var conversion = new ChartConversionSettings(ResourceCatalog.LiveBundleConfig.Load());
                MusicScore score = await Task.Run(() => RuntimeChartConverter.Convert(PackDemoChart.Empty(), conversion, true, false), token);
                token.ThrowIfCancellationRequested();
                LiveSettingData settings = LiveSettingsStore.Shared.CaptureSnapshot().ToLegacyData();
                settings.LiveBackgroundId = stageId;
                settings.LiveBackgroundMotion = true;
                FreeLiveBootData boot = PackDemo.CreateBoot(settings, score, Title, null);
                EnsureTexture();
                // The demo owns the boot from here on, and releases it even when it fails to start. Built over
                // several frames, as the resource pack page's demo is, so opening the card does not hold one.
                LiveDemoController next = await LiveDemoController.CreateAsync(_parent, _stagePosition, boot, _texture, token,
                    stageOnly: true);
                if (token.IsCancellationRequested) UnityEngine.Object.Destroy(next.gameObject);
                else _current = next;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException
                or UnityException or ArgumentException or NullReferenceException)
            {
                // A preview is only a preview: the card keeps its drawn picture.
                Debug.LogWarning("[ShopStageDemo] " + e);
            }
            finally
            {
                if (_pending == cancellation) _pending = null;
                cancellation.Dispose();
                Changed?.Invoke();
            }
        }

        private void EnsureTexture()
        {
            int width = Mathf.Max(1, Mathf.RoundToInt(TEXTURE_HEIGHT * Aspect));
            if (_texture != null && _texture.width == width && _texture.height == TEXTURE_HEIGHT)
            {
                if (!_texture.IsCreated()) _texture.Create();
                return;
            }
            if (_texture != null)
            {
                _texture.Release();
                UnityEngine.Object.Destroy(_texture);
            }

            _texture = new RenderTexture(width, TEXTURE_HEIGHT, 24, RenderTextureFormat.ARGB32) { name = "ShopStageDemo", antiAliasing = 1 };
            _texture.Create();
        }
    }
}
