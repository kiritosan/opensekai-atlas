using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.App.Library
{
    /// <summary>
    /// The iOS document picker and export sheet, through NativeFilePicker. A cancelled pick yields
    /// null and a cancelled export false. The picked file is a copy the picker made in the app's temporary
    /// folders (<see cref="IsPickedCopy(string)"/>), which the caller may delete.
    ///
    /// An answer that never comes does not keep the caller waiting for good (<see cref="IosPickWatch{T}"/>):
    /// once the plugin is idle without having answered, or past <see cref="IosPickWatch{T}.DEADLINE_SECONDS"/>,
    /// the pick counts as cancelled and the plugin is made idle again, so later picks are not refused as busy.
    /// </summary>
    internal static class IosDocumentPicker
    {
        /// <summary>Declared in Info.plist by <c>IosPlistBuildStep</c>, so .oskp files are selectable.</summary>
        internal const string SONG_PACKAGE_TYPE = "io.github.opensekai.oskp";

        internal const string ZIP_TYPE = "public.zip-archive";

        private static object _active;

        /// <summary>Whether a pick or an export is still waiting for its answer.</summary>
        internal static bool IsBusy => _active != null || NativeFilePicker.IsFilePickerBusy();

        internal static Task<string> OpenSongPackageAsync(CancellationToken cancel = default) => PickAsync(cancel, ZIP_TYPE, SONG_PACKAGE_TYPE);

        internal static Task<string> OpenBackgroundAsync(CancellationToken cancel) => PickAsync(cancel, "public.png", "public.jpeg");

        internal static Task<string> OpenZipAsync(CancellationToken cancel = default) => PickAsync(cancel, ZIP_TYPE);

        private static async Task<string> PickAsync(CancellationToken cancel, params string[] types)
        {
            cancel.ThrowIfCancellationRequested();
            EnsureIdle();
            var watch = new IosPickWatch<string>(null);
            using CancellationTokenRegistration registration = cancel.Register(watch.Abandon);
            return await Run(watch, () => NativeFilePicker.PickFile(path => watch.Complete(string.IsNullOrEmpty(path) ? null : path), types));
        }

        /// <summary>Offers the file to the system's export sheet; true once the player saved it somewhere.</summary>
        internal static Task<bool> ExportAsync(string path)
        {
            EnsureIdle();
            var watch = new IosPickWatch<bool>(false);
            return Run(watch, () => NativeFilePicker.ExportFile(path, success => watch.Complete(success)));
        }

        private static async Task<T> Run<T>(IosPickWatch<T> watch, Action start)
        {
            _active = watch;
            try
            {
                watch.ResetPlugin = ResetPlugin;
                start();
                watch.WatchAsync().Forget();
                T result = await watch.Result;
                // Required, not belt and braces: do not remove. Every caller goes on to touch the UI. The answer's
                // continuations run asynchronously (RunContinuationsAsynchronously, so the plugin's callback or
                // GiveUp finishes before the caller resumes), which may put them on the thread pool; where this
                // method resumes would then depend on the synchronisation context and awaiter of whoever started
                // the pick. This hop makes the rest of the pick, and every caller after it, run on the main thread.
                await UniTask.SwitchToMainThread();
                return result;
            }
            finally
            {
                if (ReferenceEquals(_active, watch)) _active = null;
            }
        }

        private static void EnsureIdle()
        {
            if (IsBusy)
            {
                throw new InvalidOperationException(L.T("已有文件选择操作正在进行。"));
            }
        }

        /// <summary>
        /// Makes the plugin idle again: it answers the pick it still holds as cancelled, so it no longer reports
        /// itself busy. Only on iOS, where the plugin's receiver exists.
        /// </summary>
        private static void ResetPlugin()
        {
#if UNITY_IOS && !UNITY_EDITOR
            var receiver = UnityEngine.Object.FindAnyObjectByType<NativeFilePickerNamespace.FPResultCallbackiOS>();
            if (receiver != null && NativeFilePicker.IsFilePickerBusy()) receiver.OnOperationCancelled(null);
#endif
        }

        /// <summary>
        /// Whether <paramref name="path"/> is a copy the picker made: the document picker copies the chosen
        /// file into the app's <c>tmp/…-Inbox</c>. A path anywhere else is never the caller's to delete.
        /// </summary>
        internal static bool IsPickedCopy(string path) => IsPickedCopy(path, PickedCopyRoots());

        internal static bool IsPickedCopy(string path, IEnumerable<string> roots)
        {
            if (string.IsNullOrEmpty(path) || roots == null) return false;
            string full = Comparable(path);
            if (full == null) return false;
            foreach (string root in roots)
            {
                string folder = Comparable(root);
                if (string.IsNullOrEmpty(folder)) continue;
                if (!folder.EndsWith("/", StringComparison.Ordinal)) folder += "/";
                if (full.Length > folder.Length && full.StartsWith(folder, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private static IEnumerable<string> PickedCopyRoots()
        {
            yield return Path.GetTempPath();
            yield return Application.temporaryCachePath;
            // persistentDataPath is the container's Documents; its tmp sits beside it.
            string documents = Application.persistentDataPath;
            string container = string.IsNullOrEmpty(documents) ? null : Path.GetDirectoryName(documents.TrimEnd('/', '\\'));
            if (!string.IsNullOrEmpty(container)) yield return Path.Combine(container, "tmp");
        }

        /// <summary>
        /// A full path with forward slashes and without iOS's <c>/private</c> prefix: the system hands out
        /// <c>/private/var/…</c> and <c>/var/…</c> for the same folder.
        /// </summary>
        private static string Comparable(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }

            full = full.Replace('\\', '/');
            const string PRIVATE = "/private/";
            if (full.StartsWith(PRIVATE, StringComparison.Ordinal)) full = full.Substring(PRIVATE.Length - 1);
            return full;
        }
    }

    /// <summary>
    /// Waits for one answer of the iOS picker, and gives up on it rather than waiting for good. The plugin
    /// polls the native picker itself and answers "cancelled" once it is gone; what it cannot see is an answer
    /// lost on the way, or a picker that never opened. So: once the plugin has been idle for
    /// <see cref="RESULT_GRACE_SECONDS"/> without an answer, or the pick has been waiting
    /// <see cref="DEADLINE_SECONDS"/>, it counts as cancelled and the plugin is made idle too.
    ///
    /// Coming back to the game is not itself a sign: the picker is shown inside the app and is still up when
    /// the player returns from another one.
    /// </summary>
    internal sealed class IosPickWatch<T>
    {
        /// <summary>How long the plugin may be idle before the answer that did not come counts as a cancel.</summary>
        internal const float RESULT_GRACE_SECONDS = 5f;

        /// <summary>
        /// How long a pick may wait at all. Generous, since a large file from a cloud provider is copied before
        /// the picker answers, but a picker that never answers does not keep every later pick busy for good.
        /// </summary>
        internal const float DEADLINE_SECONDS = 600f;

        private const int WATCH_INTERVAL_MS = 1000;

        private readonly TaskCompletionSource<T> _result =
            new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly T _cancelled;
        private float _startedAt = -1f;
        private float _idleSince = -1f;

        /// <param name="cancelled">What a cancelled pick answers.</param>
        internal IosPickWatch(T cancelled)
        {
            _cancelled = cancelled;
        }

        /// <summary>The plugin and the clock, replaced by tests: iOS's bridge is not there in the editor.</summary>
        internal Func<bool> PluginBusy = NativeFilePicker.IsFilePickerBusy;
        internal Action ResetPlugin;
        internal Func<float> Clock = () => Time.realtimeSinceStartup;

        internal Task<T> Result => _result.Task;

        internal void Complete(T value) => _result.TrySetResult(value);

        /// <summary>The player stopped waiting for a picker that did not come up.</summary>
        internal void Abandon()
        {
            if (!_result.Task.IsCompleted) GiveUp("[Documents] The iOS pick was cancelled in the game.");
        }

        internal async UniTaskVoid WatchAsync()
        {
            while (!_result.Task.IsCompleted)
            {
                await UniTask.Delay(WATCH_INTERVAL_MS, DelayType.Realtime);
                Tick();
            }
        }

        internal void Tick()
        {
            if (_result.Task.IsCompleted) return;
            float now = Clock();
            if (_startedAt < 0f) _startedAt = now;
            if (now - _startedAt >= DEADLINE_SECONDS)
            {
                GiveUp("[Documents] The iOS picker gave no answer before its deadline; treated as cancelled.");
                return;
            }

            if (PluginBusy())
            {
                _idleSince = -1f;
                return;
            }

            if (_idleSince < 0f) _idleSince = now;
            if (now - _idleSince < RESULT_GRACE_SECONDS) return;
            GiveUp("[Documents] The iOS picker went idle without an answer; treated as cancelled.");
        }

        private void GiveUp(string warning)
        {
            Debug.LogWarning(warning);
            // Answered first: the plugin's own cancel then finds the pick already settled.
            _result.TrySetResult(_cancelled);
            try
            {
                ResetPlugin?.Invoke();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }
    }
}
