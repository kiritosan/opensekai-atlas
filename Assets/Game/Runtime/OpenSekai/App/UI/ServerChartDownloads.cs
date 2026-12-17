using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Packages;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>Persistent download tracking; only extraction/validation runs on a worker.</summary>
    public sealed class ServerChartDownloads : MonoBehaviour
    {
        public static ServerChartDownloads Current { get; private set; }
        public event Action<string> StatusChanged;
#pragma warning disable CS0067 // Raised by the mobile (Android / iOS) import path.
        public event Action Imported;
#pragma warning restore CS0067
        private readonly HashSet<string> _attempted = new HashSet<string>();
        private Task _import;
        private float _progress;
        private string _lastStatus;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void _OpenSekaiWebView_Open(string url, string title);

        [DllImport("__Internal")]
        private static extern IntPtr _OpenSekaiWebView_Query();

        [DllImport("__Internal")]
        private static extern void _OpenSekaiWebView_Free(IntPtr json);

        [DllImport("__Internal")]
        private static extern void _OpenSekaiWebView_Acknowledge(string id);

        [DllImport("__Internal")]
        private static extern void _OpenSekaiWebView_Cancel(string id);
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            if (Current != null) return;
            var host = new GameObject("ServerChartDownloads");
            DontDestroyOnLoad(host);
            Current = host.AddComponent<ServerChartDownloads>();
        }

        /// <summary>
        /// Opens a chart website in the system WebView (an Android activity or an iOS WKWebView
        /// modal, with a back button in its bar). Downloads started there are picked up and
        /// imported on return.
        /// </summary>
        /// <param name="url">HTTPS page to open: the address of a server the player added.</param>
        /// <param name="title">Shown in the browser's bar.</param>
        public static void Open(string url, string title = null)
        {
            Initialize();
            Current._lastStatus = null;
            if (string.IsNullOrEmpty(url))
            {
                Current.Report(L.T("没有要打开的网址。"));
                return;
            }

#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            try
            {
                Current._attempted.Clear(); // Retained archives can be retried by opening Server again.
                NativeOpen(url, title ?? string.Empty);
            }
            catch (Exception e) { Current.Report(L.T("无法打开谱面服务器：{0}", e.Message)); }
#else
            Application.OpenURL(url);
            Current.Report(L.T("已在系统浏览器中打开。下载曲包后，请在曲库点「导入」。"));
#endif
        }

        private IEnumerator Start()
        {
            while (true)
            {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                try { Poll(); }
                catch (Exception e) { Report(L.T("无法查询曲包下载状态：{0}", e.Message)); }
#endif
                yield return new WaitForSecondsRealtime(1f);
            }
        }

#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        private static void NativeOpen(string url, string title)
        {
#if UNITY_ANDROID
            using var plugin = new AndroidJavaClass("com.opensekai.MiniWebView");
            plugin.CallStatic("open", url, title);
#elif UNITY_IOS
            _OpenSekaiWebView_Open(url, title);
#endif
        }

        private static string NativeQuery()
        {
#if UNITY_ANDROID
            using var plugin = new AndroidJavaClass("com.opensekai.MiniWebView");
            return plugin.CallStatic<string>("query");
#elif UNITY_IOS
            IntPtr json = _OpenSekaiWebView_Query();
            try { return Marshal.PtrToStringUTF8(json) ?? "[]"; }
            finally { _OpenSekaiWebView_Free(json); }
#endif
        }

        private static void NativeAcknowledge(string id)
        {
#if UNITY_ANDROID
            using var plugin = new AndroidJavaClass("com.opensekai.MiniWebView");
            plugin.CallStatic("acknowledge", id);
#elif UNITY_IOS
            _OpenSekaiWebView_Acknowledge(id);
#endif
        }

        private static void NativeCancel(string id)
        {
#if UNITY_ANDROID
            using var plugin = new AndroidJavaClass("com.opensekai.MiniWebView");
            plugin.CallStatic("cancel", id);
#elif UNITY_IOS
            _OpenSekaiWebView_Cancel(id);
#endif
        }

        private void Poll()
        {
            bool importing = _import != null && !_import.IsCompleted;
            if (importing)
            {
                Report(L.T("正在解压并导入曲包 {0}%", Mathf.RoundToInt(Volatile.Read(ref _progress) * 100)));
            }
            foreach (JObject item in JArray.Parse(NativeQuery()))
            {
                string id = (string)item["id"];
                int status = (int)item["status"];
                long bytes = (long?)item["bytes"] ?? 0;
                long total = (long?)item["total"] ?? -1;
                if (bytes > SafeZipExtractor.MAX_TOTAL_BYTES || total > SafeZipExtractor.MAX_TOTAL_BYTES)
                {
                    NativeCancel(id);
                    Report(L.T("曲包下载超过 2 GiB，已取消。"));
                    continue;
                }
                if (!importing && status == 8 && !_attempted.Contains(id))
                {
                    _attempted.Add(id);
                    _progress = 0;
                    string zone = item["chartZone"]?.Type == JTokenType.String ? (string)item["chartZone"] : null;
                    int.TryParse(item["chartLevel"]?.ToString(), out int level);
                    _import = ImportAsync(id, (string)item["path"],
                        SongPackageSource.FromWeb((string)item["pageUrl"], (string)item["downloadUrl"]),
                        zone, level);
                    return; // Serialize imports and shared library-cache updates.
                }
                if (status == 16 && _attempted.Add(id))
                {
                    Report(L.T("曲包下载失败（{0}），请在服务器中重新下载。", item["reason"]));
                    NativeCancel(id);
                }
                else if (!importing && status == 4) Report(L.T("曲包下载已暂停，等待网络恢复（{0}）", item["reason"]));
                else if (!importing && (status == 1 || status == 2))
                    Report(total > 0 ? L.T("曲包下载中 {0}%", bytes * 100 / total) : L.T("曲包下载中 {0} KiB", bytes / 1024));
            }
        }

        private async Task ImportAsync(string id, string path, SongPackageSource source, string zone, int level)
        {
            SongPackageManager manager;
            SongPackage package;
            try
            {
                string downloads = Path.GetFullPath(Path.Combine(Application.persistentDataPath, "Downloads")) + Path.DirectorySeparatorChar;
                if (!Path.GetFullPath(path).StartsWith(downloads, StringComparison.Ordinal))
                    throw new InvalidDataException(L.T("曲包文件位于应用下载目录之外。"));
                // Resolve Shared on Unity's thread before starting work (its paths use Unity APIs).
                manager = SongPackageManager.Shared;
                package = await manager.ImportDownloadedZipAsync(path, id, value => Volatile.Write(ref _progress, value), source);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ServerChartDownloads] " + e);
#if UNITY_IOS
                // Only a file that is not a song package is given up, archive and all (P2-6). A disk that was full or a
                // file that could not be read now may import next time; dropping it would mean downloading it again.
                if (e is InvalidDataException)
                {
                    NativeCancel(id);
                    Report(L.T("曲包自动导入失败：{0}。请在服务器中重新下载。", e.Message));
                    return;
                }
#endif
                Report(L.T("曲包自动导入失败：{0}。重新打开服务器可重试。", e.Message));
                return;
            }

            // The package is in the library from here on: what follows failing does not undo that, nor keep the
            // download around to be imported a second time.
            try
            {
                string key = ChartRankCache.Key(source);
                if (key != null)
                    ChartRankCache.RecordWebDownload(key, zone, level, manager.ScoreKeyOf(package), package.Manifest.playLevel);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ServerChartDownloads] 无法记录下载谱面的 Ranked 信息：" + e);
            }

            // The package is in the library: the download is acknowledged whatever becomes of its file, or the
            // next poll would import it again (P2-15). Acknowledged first: dying between the two steps then leaves
            // only a stray file, not a native record pointing at a deleted one. This task is not awaited, so a throw
            // would vanish: failures are logged. When neither the acknowledgement nor a cancel takes the record
            // away, the file stays too, so the record does not point at nothing and fail every time the server opens
            // (a later session imports it again instead).
            if (Settle(id, NativeAcknowledge, "确认") || Settle(id, NativeCancel, "取消")) // l10n-ignore: words for the log
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Debug.LogWarning("[ServerChartDownloads] 无法删除已导入的下载文件 " + path + "：" + e.Message);
                }
            }

            RaiseImported();
            Report(L.T("曲包已自动导入曲库"));
        }

        /// <summary>
        /// Tells each listener on its own (P3-12): one that throws neither stops the others nor the success report,
        /// and this task is not awaited, so its exception is logged here rather than lost.
        /// </summary>
        private void RaiseImported()
        {
            Action imported = Imported;
            if (imported == null) return;
            foreach (Delegate handler in imported.GetInvocationList())
            {
                try
                {
                    ((Action)handler)();
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
        }

        private static bool Settle(string id, Action<string> native, string what)
        {
            try
            {
                native(id);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ServerChartDownloads] 无法" + what + "已导入的下载 " + id + "：" + e);
                return false;
            }
        }
#endif

        private void Report(string message)
        {
            if (_lastStatus == message) return;
            _lastStatus = message;
            StatusChanged?.Invoke(message);
            Debug.Log("[ServerChartDownloads] " + message);
        }

        private void OnDestroy() { if (Current == this) Current = null; }
    }
}
