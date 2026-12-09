using System;
using System.IO;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using OpenSekai.Infrastructure.Packages;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The resource pack page's file picker and its error wording. Android uses the game's own document
    /// picker (like song packages: no storage permission, so a device that never grants one still opens it),
    /// iOS uses NativeFilePicker, the editor opens a ZIP dialog for development. A cancelled pick reports
    /// null; a picker that fails reports the exception through <c>onError</c>.
    /// </summary>
    internal static class PackImport
    {
        /// <summary>
        /// Hands the picked ZIP to <paramref name="onPicked"/>. On Android and iOS the path is a copy the caller
        /// removes with <see cref="DiscardPicked"/> once it is done with it.
        /// </summary>
        internal static void PickZip(Action<string> onPicked, Action<Exception> onError = null)
        {
            if (onPicked == null)
            {
                return;
            }

#if UNITY_ANDROID && !UNITY_EDITOR
            PickMobileAsync(OpenSekai.App.Library.AndroidDocumentPicker.OpenResourcePackAsync, onPicked, onError).Forget();
#elif UNITY_IOS && !UNITY_EDITOR
            if (OpenSekai.App.Library.IosDocumentPicker.IsBusy)
            {
                onPicked(null);
                return;
            }

            // iOS filters by type identifier, not MIME type; the picker gives up on an answer that never comes.
            PickMobileAsync(OpenSekai.App.Library.IosDocumentPicker.OpenZipAsync, onPicked, onError).Forget();
#elif UNITY_EDITOR
            string path = EditorUtility.OpenFilePanelWithFilters(
                "选择资源包（.zip）", string.Empty, new[] { "资源包", "zip", "所有文件", "*" });
            onPicked(string.IsNullOrEmpty(path) ? null : path);
#else
            onPicked(null);
#endif
        }

#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        private static async UniTaskVoid PickMobileAsync(Func<System.Threading.Tasks.Task<string>> open, Action<string> onPicked,
            Action<Exception> onError)
        {
            string path = null;
            Exception failure = null;
            try
            {
                path = await open();
            }
            catch (Exception e)
            {
                failure = e;
            }

            // Both callbacks touch the page: they run on the main thread whichever thread the picker answered on.
            await UniTask.SwitchToMainThread();
            if (failure != null)
            {
                // A picker that failed is not a cancelled pick: the page says why (and is not left busy), on
                // Android and iOS alike (X-C10).
                Debug.LogWarning("[PackImport] " + failure);
                if (onError != null) onError(failure);
                else onPicked(null);
                return;
            }

            onPicked(string.IsNullOrEmpty(path) ? null : path);
        }
#endif

        /// <summary>
        /// Removes the copy a mobile pick made: Android's cache copy, or the copy iOS's picker made in the app's
        /// temporary folders. A file the editor dialog picked is the developer's and stays, and so does any path
        /// iOS did not copy (<see cref="OpenSekai.App.Library.IosDocumentPicker.IsPickedCopy(string)"/>).
        /// </summary>
        internal static void DiscardPicked(string path)
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

#if UNITY_IOS
            if (!OpenSekai.App.Library.IosDocumentPicker.IsPickedCopy(path))
            {
                Debug.LogWarning("[PackImport] Not the picker's copy, left in place: " + path);
                return;
            }
#endif

            try { File.Delete(path); }
            catch (IOException e) { Debug.LogWarning("[PackImport] " + e); }
            catch (UnauthorizedAccessException e) { Debug.LogWarning("[PackImport] " + e); }
#endif
        }

        /// <summary>Whether the system picker is still open.</summary>
        internal static bool PickerBusy
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return OpenSekai.App.Library.AndroidDocumentPicker.IsBusy;
#elif UNITY_IOS && !UNITY_EDITOR
                return OpenSekai.App.Library.IosDocumentPicker.IsBusy;
#else
                return false;
#endif
            }
        }

        /// <summary>What a failed import tells the player; keeps the back end's path, group or slot details.</summary>
        internal static string DescribeImport(Exception exception)
        {
            switch (exception)
            {
                case null:
                    return "资源包导入失败。";
                case OperationCanceledException:
                    return "已取消导入。";
                case MaterialPackBusyException:
                    return "本局进行中，结束后再导入资源包。";
                case InvalidDataException invalid:
                    return "不是有效的资源包：" + invalid.Message;
                case FileNotFoundException:
                case DirectoryNotFoundException:
                    return "找不到所选文件，请重新选择。";
                case UnauthorizedAccessException:
                    return "没有读取该文件的权限。";
                case IOException io:
                    return io.Message.Contains("空间") ? "存储空间不足，无法安装资源包。" : "无法读取资源包文件：" + io.Message;
                case JsonException json:
                    return "资源包索引无法写入：" + json.Message;
                default:
                    Debug.LogWarning("[PackImport] " + exception);
                    return "资源包导入失败：" + exception.Message;
            }
        }

        /// <summary>What a failed save, preset or uninstall tells the player; the last valid configuration stays.</summary>
        internal static string DescribeWrite(Exception exception)
        {
            switch (exception)
            {
                case null:
                    return "资源包设置保存失败。";
                case MaterialPackBusyException:
                    return "本局进行中，结束后再更改资源选择。";
                case MaterialPackConflictException:
                    return "资源包选择已在别处更新，已显示最新状态，请重新选择。";
                case InvalidDataException invalid:
                    return "无法保存，已保留之前的选择：" + invalid.Message;
                case UnauthorizedAccessException:
                    return "没有写入资源包设置的权限。";
                case IOException io:
                    return "无法写入资源包设置：" + io.Message;
                default:
                    Debug.LogWarning("[PackScreen] " + exception);
                    return "资源包设置保存失败：" + exception.Message;
            }
        }

        /// <summary>Why the index could not be opened at all.</summary>
        internal static string DescribeOpen(Exception exception) => exception switch
        {
            JsonException or InvalidDataException => "资源包索引已损坏，无法读取：" + exception.Message,
            UnauthorizedAccessException => "没有读取资源包目录的权限。",
            _ => "无法读取已安装的资源包：" + exception.Message
        };
    }
}
