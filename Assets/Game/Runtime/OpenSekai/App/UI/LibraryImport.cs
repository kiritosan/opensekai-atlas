using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.Shared.Localization;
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

        /// <summary>
        /// Picks a .zip or .oskp; null when the player chose none, an exception when the picker failed. On Android
        /// and iOS the path is a copy the caller removes with <see cref="DiscardPicked"/>. Resumes on the main thread.
        /// </summary>
        /// <param name="onStage">Told on the main thread when the pick moves on; Android only.</param>
        internal static async UniTask<string> PickZipAsync(Action<DocumentPickStage> onStage, CancellationToken cancel)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            string path = await AndroidDocumentPicker.OpenSongPackageAsync(onStage, cancel);
#elif UNITY_IOS && !UNITY_EDITOR
            string path = await IosDocumentPicker.OpenSongPackageAsync(cancel);
#elif UNITY_EDITOR
            // Two filters so an exported .oskp (a zip under another name) stays selectable.
            string path = EditorUtility.OpenFilePanelWithFilters(
                "选择曲包（.zip / .oskp）", string.Empty, new[] { "曲包", "zip,oskp", "所有文件", "*" }); // l10n-ignore: editor only
#else
            string path = null;
#endif
            await UniTask.SwitchToMainThread();
            if (cancel.IsCancellationRequested)
            {
                DiscardPicked(path);
                throw new OperationCanceledException(cancel);
            }

            return string.IsNullOrEmpty(path) ? null : path;
        }

        /// <summary>Removes the copy a mobile pick made. A file the editor dialog picked is the developer's and stays.</summary>
        internal static void DiscardPicked(string path)
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            if (string.IsNullOrEmpty(path)) return;
            try { File.Delete(path); }
            catch (IOException exception) { Debug.LogWarning(exception); }
            catch (UnauthorizedAccessException exception) { Debug.LogWarning(exception); }
#endif
        }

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
            string path = EditorUtility.OpenFolderPanel("选择曲包文件夹", string.Empty, string.Empty); // l10n-ignore: editor only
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
            string path = EditorUtility.SaveFilePanel("导出曲包", string.Empty, defaultFileName, "oskp"); // l10n-ignore: editor only
            return string.IsNullOrEmpty(path) ? null : path;
#else
            return null;
#endif
        }

        public static string DescribeFailure(Exception exception)
        {
            if (exception == null)
            {
                return L.T("曲包导入失败。");
            }

            Debug.LogWarning("[LibraryImport] " + exception);

            if (exception is InvalidDataException)
            {
                return L.T("无法导入该曲包，请检查谱面、音乐和清单是否完整。");
            }

            if (exception is IOException)
            {
                return L.T("无法读写曲包文件，请检查文件是否被占用。");
            }

            return L.T("曲包导入失败：{0}", exception.Message);
        }
    }
}
