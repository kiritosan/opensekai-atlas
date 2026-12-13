using System;
using System.Text;
using System.Collections.Generic;
using OpenSekai.Charts;
using OpenSekai.Shared.Diagnostics;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.Diagnostics
{
    /// <summary>
    /// Optional frame pacing HUD, controlled from settings. Draws an IMGUI overlay and logs one line every
    /// two seconds (readable through `adb logcat -s Unity`), which is how on-device numbers get
    /// collected while the developer plays a chart. Per-frame long-frame and stage breakdowns are
    /// controlled independently by <see cref="LongFrameLog.Enabled"/> (default on).
    ///
    /// All statistics are computed per one second window: the first window after start is skipped
    /// because it still contains loading hitches, and the buffer is cleared after every window so an
    /// old 55 Hz idle sample can never leak into a 165 Hz gameplay number.
    /// </summary>
    public sealed class PerformanceHud : MonoBehaviour
    {
        private const float SAMPLE_WINDOW_SECONDS = 1f;
        private const float LOG_INTERVAL_SECONDS = 2f;
        private const string ENABLED_PREF_KEY = "diagnostics.performance_hud.enabled";

        private const string PANEL_KEY = "diagnostics.player_panel.enabled";
        private static PerformanceHud _instance;
        private bool _trace;
        private GUIStyle _style;
        private string _display;
        private readonly FrameTail _tail = new();

        public static bool PanelEnabled
        {
            get => PlayerPrefs.GetInt(PANEL_KEY, 0) != 0;
            set
            {
                PlayerPrefs.SetInt(PANEL_KEY, value ? 1 : 0);
                PlayerPrefs.Save();
                if (_instance != null) _instance.RefreshVisibility();
            }
        }

        public static bool Enabled
        {
            get => PlayerPrefs.GetInt(ENABLED_PREF_KEY, 0) != 0;
            set
            {
                PlayerPrefs.SetInt(ENABLED_PREF_KEY, value ? 1 : 0);
                PlayerPrefs.Save();
                if (_instance != null) _instance.RefreshVisibility();
            }
        }

        private float[] _samples = new float[512];
        private int _sampleCount;
        private float _windowStartTime;
        private float _logStartTime;
        private bool _warmedUp;

        private float _lastFps;
        private float _lastAvgMs;
        private float _lastP50;
        private float _lastP95;
        private float _lastP99;
        private float _lastWorstMs;
        private int _lastFrames;
        private float _liveWorstMs;
        private BaseLiveController _liveController;
        private MusicScore _tickScore;
        private List<MusicScoreInfo> _tickTimeline;
        private float _nextControllerSearch;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null)
            {
                return;
            }

            var host = new GameObject("OpenSekai.PerformanceHud");
            DontDestroyOnLoad(host);
            host.SetActive(false);
            _instance = host.AddComponent<PerformanceHud>();
            _instance.RefreshVisibility();
            // Awake/OnDestroy must run even when neither diagnostic switch has ever been enabled.
            // Only the component is disabled, so the hidden HUD still owns its subscription.
            host.SetActive(true);
        }

        private void Awake() => LiveTrace.EnabledChanged += OnTestModeChanged;

        private void RefreshVisibility()
        {
            _trace = LiveTrace.Enabled && Enabled;
            enabled = _trace || PanelEnabled;
        }

        private void OnTestModeChanged(bool enabled) => RefreshVisibility();

        private void OnDestroy()
        {
            LiveTrace.EnabledChanged -= OnTestModeChanged;
            if (_instance == this) _instance = null;
        }

        private void OnEnable()
        {
            _sampleCount = 0;
            _lastFrames = 0;
            _lastFps = 0f;
            _lastWorstMs = 0f;
            _liveWorstMs = 0f;
            _warmedUp = false;
            _windowStartTime = Time.unscaledTime;
            _logStartTime = Time.unscaledTime;
            _tail.Reset();
            _display = "FPS  ...";
            if (_trace) LogDeviceInfo();
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused && isActiveAndEnabled) OnEnable();
        }

        private void LogDeviceInfo()
        {
            Resolution resolution = Screen.currentResolution;
            var builder = new StringBuilder();
            builder.Append("[PerfHud] device=").Append(SystemInfo.deviceModel)
                .Append(" gpu=").Append(SystemInfo.graphicsDeviceName)
                .Append(" api=").Append(SystemInfo.graphicsDeviceType)
                .Append(" cpu=").Append(SystemInfo.processorCount).Append(" cores")
                .Append(" mem=").Append(SystemInfo.systemMemorySize).Append(" MB")
                .Append(" window=").Append(Screen.width).Append('x').Append(Screen.height)
                .Append(" screen=").Append(resolution.width).Append('x').Append(resolution.height)
                .Append(" refresh=").Append(resolution.refreshRateRatio.value.ToString("F1"))
                .Append(" targetFrameRate=").Append(Application.targetFrameRate)
                .Append(" vsyncCount=").Append(QualitySettings.vSyncCount);
            LiveTrace.WritePerformance(builder.ToString());
            // The output latency the device adds is part of the same picture as the frame pacing.
            LiveTrace.WritePerformance("[PerfHud] " + Sekai.AudioOutputTuning.Report);
        }

        private void Update()
        {
            if (_trace && _liveController == null && Time.unscaledTime >= _nextControllerSearch)
            {
                _liveController = UnityEngine.Object.FindFirstObjectByType<BaseLiveController>();
                _nextControllerSearch = Time.unscaledTime + 0.5f;
            }

            float delta = Time.unscaledDeltaTime;
            if (delta <= 0f)
            {
                return;
            }

            float ms = delta * 1000f;
            if (_sampleCount == _samples.Length)
            {
                Array.Resize(ref _samples, _samples.Length * 2);
            }
            _samples[_sampleCount++] = ms;

            if (_warmedUp) _tail.Add(ms);
            if (ms > _liveWorstMs)
            {
                _liveWorstMs = ms;
            }

            float now = Time.unscaledTime;
            if (now - _windowStartTime >= SAMPLE_WINDOW_SECONDS)
            {
                CloseWindow(now - _windowStartTime);
                _windowStartTime = now;
            }

            if (_trace && now - _logStartTime >= LOG_INTERVAL_SECONDS)
            {
                LogWindow();
                _logStartTime = now;
            }
        }

        private void CloseWindow(float elapsed)
        {
            if (_sampleCount == 0 || elapsed <= 0f)
            {
                return;
            }

            var copy = _samples;
            Array.Sort(copy, 0, _sampleCount);

            if (!_warmedUp)
            {
                // The first window still contains the loading hitch, skip it.
                _warmedUp = true;
                _sampleCount = 0;
                _liveWorstMs = 0f;
                return;
            }

            _lastFrames = _sampleCount;
            _lastFps = _sampleCount / elapsed;
            _lastWorstMs = _liveWorstMs;
            _lastP50 = copy[Mathf.Clamp((int)(_sampleCount * 0.50f), 0, _sampleCount - 1)];
            _lastP95 = copy[Mathf.Clamp((int)(_sampleCount * 0.95f), 0, _sampleCount - 1)];
            _lastP99 = copy[Mathf.Clamp((int)(_sampleCount * 0.99f), 0, _sampleCount - 1)];

            float sum = 0f;
            for (int i = 0; i < _sampleCount; i++)
            {
                sum += copy[i];
            }
            _lastAvgMs = sum / _sampleCount;
            _tail.Summarize(LongFrameLog.ResolveThresholdMs());
            long memory = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / (1024 * 1024);
            _display = $"FPS {_lastFps:F0}    AVG {_lastAvgMs:F1} ms    1% LOW {_tail.Low:F0} FPS" +
                $"\nP95 {_lastP95:F1} ms    MAX {_lastWorstMs:F1} ms    Unity {memory} MiB" +
                $"\nSLOW {_tail.Slow} / {_tail.Count}    >= {_tail.Threshold:F1} ms    {_tail.Seconds:F1} s";

            _sampleCount = 0;
            _liveWorstMs = 0f;
        }

        private void LogWindow()
        {
            if (_lastFrames <= 0)
            {
                return;
            }

            LiveTrace.WritePerformance("[PerfHud] fps=" + _lastFps.ToString("F1")
                + " frames=" + _lastFrames
                + " avgMs=" + _lastAvgMs.ToString("F2")
                + " p50=" + _lastP50.ToString("F2")
                + " p95=" + _lastP95.ToString("F2")
                + " p99=" + _lastP99.ToString("F2")
                + " worst=" + _lastWorstMs.ToString("F2")
                + " res=" + Screen.width + "x" + Screen.height);
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperLeft };
            _style.fontSize = Mathf.Clamp(Screen.height / 44, 13, Mathf.Max(13, Screen.width / 27));
            _style.normal.textColor = Color.white;
            var safe = Screen.safeArea;
            var rect = new Rect(safe.xMin + 12, Screen.height - safe.yMax + 10,
                Mathf.Min(safe.width - 24, _style.fontSize * 25), _style.fontSize * (_trace ? 5.6f : 4.4f));
            var previous = GUI.color;
            GUI.color = new Color(0, 0, 0, .72f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            rect.x += 6;
            GUI.Label(rect, _trace ? _display + $"\n{Screen.width}x{Screen.height}   Tick " + CurrentTick() : _display, _style);
            GUI.color = previous;
        }

        private string CurrentTick()
        {
            if (_liveController == null || !_liveController.HasActiveTimeline)
                return "--";

            MusicScore score = _liveController.BootData?.MusicData?.MusicScore;
            if (score == null || score.musicScoreInfoArray == null || score.musicScoreInfoArray.Length == 0)
                return "--";

            if (!ReferenceEquals(score, _tickScore))
            {
                _tickScore = score;
                _tickTimeline = ChartTimeline.CreateSortedMusicScoreInfoList(score.musicScoreInfoArray);
            }

            MusicScoreInfo frame = MusicScore.CurrentFrameInfo;
            return ChartTimeline.CalculateTicksFromBarAndProgressSorted(frame.bar, frame.barProgress, _tickTimeline).ToString();
        }
    }
}
