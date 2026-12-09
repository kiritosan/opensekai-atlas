using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace OpenSekai.Shared.Diagnostics
{
    /// <summary>
    /// Which part of the live pipeline a trace line belongs to. A run usually needs one or two
    /// categories, and every extra one costs logcat ring buffer, so they are switched separately.
    /// </summary>
    [Flags]
    public enum LiveTraceCategory
    {
        None = 0,
        Hold = 1 << 0,
        Tail = 1 << 1,
        Swipe = 1 << 2,
        Judge = 1 << 3,
        Pool = 1 << 4,
        View = 1 << 5,
        Frame = 1 << 6,
        RawTouch = 1 << 7,
        Press = 1 << 8,
        Resident = 1 << 9,
        Release = 1 << 10,
        Audio = 1 << 11,
        All = ~0,
    }

    /// <summary>
    /// Resident diagnostics for the live judgement pipeline, switched from the settings panel.
    /// Off by default and free when off: callers ask <see cref="IsOn"/> first, so nothing is
    /// formatted, concatenated or logged until someone turns a category on.
    ///
    /// Lines land in three places: the ring buffer below (readable in game), <c>Debug.Log</c>
    /// (visible through <c>adb logcat</c>) and a file under <c>persistentDataPath/logs</c> that
    /// survives the process, so a reproduction does not have to be repeated just to capture it.
    /// </summary>
    public static class LiveTrace
    {
        public const string ENABLED_PREF_KEY = "diagnostics.trace.enabled";
        public const string CATEGORY_PREF_KEY = "diagnostics.trace.categories";
        public const string HIGHLIGHT_LAST_PREF_KEY = "diagnostics.highlight_last";
        public const string SHOW_TOUCHES_PREF_KEY = "diagnostics.show_touches";
        public const string JUDGE_LOG_PREF_KEY = "diagnostics.default_trace.judge";
        public const string AUDIO_LOG_PREF_KEY = "diagnostics.default_trace.audio";

        private const int BUFFER_SIZE = 4096;
        private static readonly string[] _buffer = new string[BUFFER_SIZE];
        private static int _next;
        private static int _count;

        private static bool _enabled;
        private static bool _loaded;
        private static bool _highlightLast;
        private static bool _showTouches;
        private static bool _judgeLogEnabled = true;
        private static bool _audioLogEnabled = true;
        private static LiveTraceCategory _categories = LiveTraceCategory.None;
        private static StreamWriter _sink;
        private static bool _sinkFailedThisRound;
        private static string _logFilePath;
        private static bool _inRound;
        private static long _lastStamp;
        internal static string RoundId { get; private set; }

        public static event Action<bool> EnabledChanged;

        public static bool HighlightLast
        {
            get { EnsureLoaded(); return _highlightLast; }
            set
            {
                EnsureLoaded();
                _highlightLast = value;
                PlayerPrefs.SetInt(HIGHLIGHT_LAST_PREF_KEY, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        /// <summary>
        /// Draws every touch where judging placed it, with the lane it resolved to. Takes effect at the
        /// next live start, and only while test mode is on.
        /// </summary>
        public static bool ShowTouches
        {
            get { EnsureLoaded(); return _showTouches; }
            set
            {
                EnsureLoaded();
                _showTouches = value;
                PlayerPrefs.SetInt(SHOW_TOUCHES_PREF_KEY, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        /// <summary>
        /// Low-overhead judgement trace, on by default independent of test mode until the player turns it off.
        /// </summary>
        public static bool JudgeLogEnabled
        {
            get { EnsureLoaded(); return _judgeLogEnabled; }
            set
            {
                EnsureLoaded();
                if (_judgeLogEnabled == value) return;
                _judgeLogEnabled = value;
                PlayerPrefs.SetInt(JUDGE_LOG_PREF_KEY, value ? 1 : 0);
                PlayerPrefs.Save();
                RefreshRoundSink();
            }
        }

        /// <summary>
        /// Low-overhead audio sync trace, on by default independent of test mode until the player turns it off.
        /// </summary>
        public static bool AudioLogEnabled
        {
            get { EnsureLoaded(); return _audioLogEnabled; }
            set
            {
                EnsureLoaded();
                if (_audioLogEnabled == value) return;
                _audioLogEnabled = value;
                PlayerPrefs.SetInt(AUDIO_LOG_PREF_KEY, value ? 1 : 0);
                PlayerPrefs.Save();
                RefreshRoundSink();
            }
        }

        private static bool AnyRoundLogEnabled => _enabled || _judgeLogEnabled || _audioLogEnabled;

        private static void RefreshRoundSink()
        {
            if (!_inRound) return;
            if (AnyRoundLogEnabled) OpenSink();
            else CloseSink();
        }

        public static bool Enabled
        {
            get
            {
                EnsureLoaded();
                return _enabled;
            }
            set
            {
                EnsureLoaded();
                if (_enabled == value)
                {
                    return;
                }

                _enabled = value;
                PlayerPrefs.SetInt(ENABLED_PREF_KEY, value ? 1 : 0);
                PlayerPrefs.Save();

                if (value)
                {
                    if (_inRound) OpenSink();
                    Debug.Log(TraceBanner);
                }
                else
                {
                    if (!AnyRoundLogEnabled) CloseSink();
                }

                EnabledChanged?.Invoke(value);
            }
        }

        public static LiveTraceCategory Categories
        {
            get
            {
                EnsureLoaded();
                return _categories;
            }
            set
            {
                EnsureLoaded();
                _categories = value;
                PlayerPrefs.SetInt(CATEGORY_PREF_KEY, (int)value);
                PlayerPrefs.Save();
            }
        }

        public static string LogFilePath
        {
            get
            {
                EnsureLoaded();
                return _logFilePath;
            }
        }

        /// <summary>True when a line in this category would be kept. Always free to call.</summary>
        public static bool IsOn(LiveTraceCategory category)
        {
            // The preference has to be read here: nothing in the live pipeline touches Enabled, so a
            // session that never opened the settings panel ran with the default (off) even though the
            // switch was on disk.
            EnsureLoaded();

            if ((category & LiveTraceCategory.Judge) != 0 && _judgeLogEnabled) return true;
            if ((category & LiveTraceCategory.Audio) != 0 && _audioLogEnabled) return true;

            if (!_enabled)
            {
                return false;
            }

            return (category & _categories) != 0;
        }

        public static void Write(LiveTraceCategory category, string message)
        {
            if (!IsOn(category))
            {
                return;
            }

            string line = string.Concat("[TL][", category.ToString(), "] ", message);
            Push(line);
            Debug.Log(line);
            WriteToSink(line);
        }

        /// <summary>
        /// A rule that must always hold, whatever category is on: a finished note being judged,
        /// time running backwards, a bar keeping itself alive in the future. Kept even when the
        /// category mask is narrow, because a violation invalidates everything else in the log.
        /// </summary>
        public static void Invariant(bool holds, string message)
        {
            if (holds || !_enabled)
            {
                return;
            }

            string line = string.Concat("[TL][INVARIANT] ", message);
            Push(line);
            Debug.LogWarning(line);
            WriteToSink(line);
        }

        public static void ClearBuffer()
        {
            Array.Clear(_buffer, 0, _buffer.Length);
            _next = 0;
            _count = 0;
        }

        /// <summary>Most recent lines, oldest first. Used by in game dumps and tests.</summary>
        public static string Recent(int maxLines)
        {
            int take = Mathf.Clamp(maxLines, 0, _count);
            StringBuilder builder = new StringBuilder();
            for (int i = _count - take; i < _count; i++)
            {
                int index = ((_next - _count + i) % BUFFER_SIZE + BUFFER_SIZE) % BUFFER_SIZE;
                builder.AppendLine(_buffer[index]);
            }

            return builder.ToString();
        }

        private static void EnsureLoaded()
        {
            if (_loaded)
            {
                return;
            }

            _loaded = true;
            _enabled = PlayerPrefs.GetInt(ENABLED_PREF_KEY, 0) != 0;
            _highlightLast = PlayerPrefs.GetInt(HIGHLIGHT_LAST_PREF_KEY, 0) != 0;
            _showTouches = PlayerPrefs.GetInt(SHOW_TOUCHES_PREF_KEY, 0) != 0;
            _judgeLogEnabled = PlayerPrefs.GetInt(JUDGE_LOG_PREF_KEY, 1) != 0;
            _audioLogEnabled = PlayerPrefs.GetInt(AUDIO_LOG_PREF_KEY, 1) != 0;
            _categories = (LiveTraceCategory)PlayerPrefs.GetInt(CATEGORY_PREF_KEY, 0);
        }

        private static void Push(string line)
        {
            string stamped = string.Concat(DateTime.Now.ToString("HH:mm:ss.fff"), " ", line);
            _buffer[_next] = stamped;
            _next = (_next + 1) % BUFFER_SIZE;
            if (_count < BUFFER_SIZE)
            {
                _count++;
            }
        }

        /// <summary>
        /// Called from the judgement and the audio clock: whatever goes wrong with the file, nothing reaches
        /// the caller. A failure of any kind stops the file for the round (<see cref="DisableSinkForRound"/>).
        /// </summary>
        private static void WriteToSink(string line)
        {
            if (!_inRound || !AnyRoundLogEnabled) return;
            OpenSink();
            if (_sink == null) return;
            try
            {
                _sink.WriteLine(line);
            }
            catch (Exception exception)
            {
                DisableSinkForRound(exception);
            }
        }

        private static string TraceBanner => "[TL][All] trace enabled mask=" + (int)Categories;

        private static void OpenSink()
        {
            if (_sink != null || _sinkFailedThisRound)
            {
                return;
            }

            string directory;
            try
            {
                directory = LocalLogs.DirectoryPath;
                Directory.CreateDirectory(directory);
                if (_logFilePath == null)
                {
                    _lastStamp = Math.Max(DateTime.UtcNow.Ticks, _lastStamp + 1);
                    RoundId = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture)
                        + "-" + _lastStamp.ToString("D19", System.Globalization.CultureInfo.InvariantCulture);
                    _logFilePath = Path.Combine(directory, "live-" + RoundId + ".log");
                }
                var stream = new FileStream(_logFilePath, FileMode.Append, FileAccess.Write, FileShare.Read);
                _sink = new StreamWriter(stream, new UTF8Encoding(false));
                _sink.AutoFlush = true;
                if (stream.Length == 0)
                {
                    _sink.WriteLine("# Open Sekai Atlas live trace " + Application.version + " " + BuildStamp);
                    // The log page lists rounds by this line.
                    if (!string.IsNullOrWhiteSpace(_roundSong))
                        _sink.WriteLine(LocalLogs.SONG_HEADER + _roundSong.Replace('\r', ' ').Replace('\n', ' ').Trim());
                }
                _sink.WriteLine(TraceBanner);
            }
            catch (Exception exception)
            {
                DisableSinkForRound(exception);
                return;
            }

            TrimOldRounds(directory);
        }

        /// <summary>
        /// Removes the rounds past the limit. Not the round's own file: one that cannot go (still open
        /// elsewhere, or not ours to delete) is only reported, and this round goes on writing.
        /// </summary>
        private static void TrimOldRounds(string directory)
        {
            try
            {
                LocalLogs.TrimRounds(directory, LocalLogs.RoundLimit, RoundId);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("LiveTrace could not trim old round logs: " + exception.Message);
                if (!LocalLogs.IsStorageError(exception)) Debug.LogException(exception);
            }
        }

        /// <summary>
        /// Which code this player was built from, as BuildStampBuildStep wrote it; "editor" when no
        /// stamp was baked in. A device log is only comparable with the repository when this matches.
        /// </summary>
        public static string BuildStamp
        {
            get
            {
                if (_buildStamp == null)
                {
                    TextAsset stamp = Sekai.ResourceCatalog.BuildStamp.Load();
                    _buildStamp = stamp != null ? stamp.text.Trim() : "editor";
                }

                return _buildStamp;
            }
        }

        private static string _buildStamp;

        private static void CloseSink()
        {
            var sink = _sink;
            _sink = null;
            try
            {
                sink?.Dispose();
            }
            catch (Exception exception)
            {
                DisableSinkForRound(exception);
            }
        }

        /// <summary>
        /// Stops writing the file until the next round; the lines stay in memory (<see cref="Recent"/>). A full
        /// or unwritable disk is expected and only reported; anything else is a bug in the log itself, logged
        /// once with its stack, but it is not let through to the judgement either.
        /// </summary>
        private static void DisableSinkForRound(Exception exception)
        {
            if (_sinkFailedThisRound) return;
            _sinkFailedThisRound = true;
            CloseSink();
            Debug.LogWarning("LiveTrace stopped writing its log file for this round: " + exception.Message);
            if (!LocalLogs.IsStorageError(exception)) Debug.LogException(exception);
        }

        /// <summary>
        /// Pushes what the writer holds onto disk without closing it. A pause can end in the process
        /// being killed, and the stream keeps a buffer of its own; the file has to be complete before
        /// that, and reopening on resume would start a second file for the same run.
        /// </summary>
        public static void Flush()
        {
            EnsureLoaded();
            try
            {
                _sink?.Flush();
            }
            catch (Exception exception)
            {
                DisableSinkForRound(exception);
            }
        }

        private static string _roundSong;

        /// <param name="song">The title of the song being played; the round's trace file records it.</param>
        internal static void BeginRound(string song = null)
        {
            Shutdown();
            ClearBuffer();
            EnsureLoaded();
            _roundSong = song;
            _inRound = true;
            _sinkFailedThisRound = false;
            if (AnyRoundLogEnabled) OpenSink();
        }

        public static void WritePerformance(string line)
        {
            Debug.Log(line);
            WriteToSink(line);
        }

        public static void Shutdown()
        {
            CloseSink();
            _inRound = false;
            RoundId = null;
            _logFilePath = null;
        }
    }
}
