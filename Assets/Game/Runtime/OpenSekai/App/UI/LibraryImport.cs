using System;
using System.IO;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Platform file dialogs for importing and exporting song packages.
    /// </summary>
    public static class LibraryImport
    {
        /// <summary>Folder picking only exists in the editor; the mobile picker is file-only.</summary>
        public static bool SupportsFolderPick =>
            Application.platform == RuntimePlatform.WindowsEditor
            || Application.platform == RuntimePlatform.OSXEditor
            || Application.platform == RuntimePlatform.LinuxEditor;

        /// <summary>Consume the selected .zip or .oskp during the callback. Cancellation yields null.</summary>
        public static void PickZip(Action<string> onPicked, Action<Exception> onError = null)
        {
            if (onPicked == null)
            {
                return;
            }

#if UNITY_ANDROID && !UNITY_EDITOR
            PickMobileZipAsync(onPicked).Forget(onError ?? Debug.LogException);
#elif UNITY_IOS && !UNITY_EDITOR
            if (IosDocumentPicker.IsBusy)
            {
                onPicked(null);
                return;
            }

            PickMobileZipAsync(onPicked).Forget(onError ?? Debug.LogException);
#elif UNITY_EDITOR
            // Two filters so an exported .oskp (a zip under another name) stays selectable.
            string path = EditorUtility.OpenFilePanelWithFilters(
                "选择曲包（.zip / .oskp）", string.Empty, new[] { "曲包", "zip,oskp", "所有文件", "*" });
            onPicked(string.IsNullOrEmpty(path) ? null : path);
#else
            onPicked(null);
#endif
        }

#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        private static async UniTask PickMobileZipAsync(Action<string> onPicked)
        {
#if UNITY_ANDROID
            string path = await AndroidDocumentPicker.OpenSongPackageAsync();
#else
            string path = await IosDocumentPicker.OpenSongPackageAsync();
#endif
            try
            {
                onPicked(path);
            }
            finally
            {
                if (path != null)
                {
                    try { File.Delete(path); }
                    catch (IOException exception) { Debug.LogWarning(exception); }
                    catch (UnauthorizedAccessException exception) { Debug.LogWarning(exception); }
                }
            }
        }
#endif

        /// <summary>Opens a folder picker; only valid when <see cref="SupportsFolderPick"/> is true.</summary>
        public static void PickFolder(Action<string> onPicked)
        {
            if (onPicked == null)
            {
                return;
            }

            if (!SupportsFolderPick)
            {
                onPicked(null);
                return;
            }

#if UNITY_EDITOR
            string path = EditorUtility.OpenFolderPanel("选择曲包文件夹", string.Empty, string.Empty);
            onPicked(string.IsNullOrEmpty(path) ? null : path);
#else
            onPicked(null);
#endif
        }

        /// <summary>Opens a save dialog for exporting a package; returns null when unavailable or
        /// cancelled, in which case the caller may fall back to a default directory.</summary>
        public static string PickExportDestination(string defaultFileName)
        {
            if (!SupportsFolderPick)
            {
                return null;
            }

#if UNITY_EDITOR
            string path = EditorUtility.SaveFilePanel("导出曲包", string.Empty, defaultFileName, "oskp");
            return string.IsNullOrEmpty(path) ? null : path;
#else
            return null;
#endif
        }

        public static string DescribeFailure(Exception exception)
        {
            if (exception == null)
            {
                return "曲包导入失败。";
            }

            Debug.LogWarning("[LibraryImport] " + exception);

            if (exception is InvalidDataException)
            {
                return "无法导入该曲包，请检查谱面、音乐和清单是否完整。";
            }

            if (exception is IOException)
            {
                return "无法读写曲包文件，请检查文件是否被占用。";
            }

            return "曲包导入失败：" + exception.Message;
        }
    }
}
