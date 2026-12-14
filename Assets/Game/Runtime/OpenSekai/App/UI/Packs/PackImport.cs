using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The resource pack page's file picker and its error wording. Android uses the game's own document
    /// picker (like song packages: no storage permission, so a device that never grants one still opens it),
    /// iOS uses NativeFilePicker, the editor opens a ZIP dialog for development. A cancelled pick yields
    /// null; a picker that fails throws, so the page can say why.
    /// </summary>
    internal static class PackImport
    {
        /// <summary>
        /// Picks a ZIP; null when the player chose none. On Android and iOS the path is a copy the caller
        /// removes with <see cref="DiscardPicked"/> once it is done with it. Resumes on the main thread.
        /// </summary>
        /// <param name="onStage">Told on the main thread when the pick moves on; Android only.</param>
        internal static async UniTask<string> PickZipAsync(Action<DocumentPickStage> onStage, CancellationToken cancel)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            string path = await AndroidDocumentPicker.OpenResourcePackAsync(onStage, cancel);
#elif UNITY_IOS && !UNITY_EDITOR
            // iOS filters by type identifier, not MIME type; the picker gives up on an answer that never comes.
            string path = await IosDocumentPicker.OpenZipAsync(cancel);
#elif UNITY_EDITOR
            string path = EditorUtility.OpenFilePanelWithFilters(
                L.T("选择资源包（.zip）"), string.Empty, new[] { L.T("资源包"), "zip", L.T("所有文件"), "*" });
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

        /// <summary>The picked file's name, or null for Android's cache copy, whose name means nothing to the player.</summary>
        internal static string DisplayName(string path)
        {
            string name = Path.GetFileName(path);
            return name == null || name.StartsWith("opensekai-import-", StringComparison.Ordinal) ? null : name;
        }

        /// <summary>
        /// Removes the copy a mobile pick made: Android's cache copy, or the copy iOS's picker made in the app's
        /// temporary folders. A file the editor dialog picked is the developer's and stays, and so does any path
        /// iOS did not copy (<see cref="IosDocumentPicker.IsPickedCopy(string)"/>).
        /// </summary>
        internal static void DiscardPicked(string path)
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

#if UNITY_IOS
            if (!IosDocumentPicker.IsPickedCopy(path))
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

        /// <summary>What a failed import tells the player; keeps the back end's path, group or slot details.</summary>
        internal static string DescribeImport(Exception exception)
        {
            switch (exception)
            {
                case null:
                    return L.T("资源包导入失败。");
                case OperationCanceledException:
                    return L.T("已取消导入。");
                case MaterialPackBusyException:
                    return L.T("本局进行中，结束后再导入资源包。");
                case InvalidDataException invalid:
                    return L.T("不是有效的资源包：{0}", invalid.Message);
                case FileNotFoundException:
                case DirectoryNotFoundException:
                    return L.T("找不到所选文件，请重新选择。");
                case UnauthorizedAccessException:
                    return L.T("没有读取该文件的权限。");
                case DocumentPickerUnavailableException unavailable:
                    return unavailable.Message;
                case IOException io:
                    // The store words a full disk this way; matched on its source text, which is never translated.
                    return io.Message.Contains("空间") // l10n-ignore: matches the store's own message
                        ? L.T("存储空间不足，无法安装资源包。") : L.T("无法读取资源包文件：{0}", io.Message);
                case JsonException json:
                    return L.T("资源包索引无法写入：{0}", json.Message);
                default:
                    Debug.LogWarning("[PackImport] " + exception);
                    return L.T("资源包导入失败：{0}", exception.Message);
            }
        }

        /// <summary>What a failed save, preset or uninstall tells the player; the last valid configuration stays.</summary>
        internal static string DescribeWrite(Exception exception)
        {
            switch (exception)
            {
                case null:
                    return L.T("资源包设置保存失败。");
                case MaterialPackBusyException:
                    return L.T("本局进行中，结束后再更改资源选择。");
                case MaterialPackConflictException:
                    return L.T("资源包选择已在别处更新，已显示最新状态，请重新选择。");
                case InvalidDataException invalid:
                    return L.T("无法保存，已保留之前的选择：{0}", invalid.Message);
                case UnauthorizedAccessException:
                    return L.T("没有写入资源包设置的权限。");
                case IOException io:
                    return L.T("无法写入资源包设置：{0}", io.Message);
                default:
                    Debug.LogWarning("[PackScreen] " + exception);
                    return L.T("资源包设置保存失败：{0}", exception.Message);
            }
        }

        /// <summary>Why the index could not be opened at all.</summary>
        internal static string DescribeOpen(Exception exception) => exception switch
        {
            JsonException or InvalidDataException => L.T("资源包索引已损坏，无法读取：{0}", exception.Message),
            UnauthorizedAccessException => L.T("没有读取资源包目录的权限。"),
            _ => L.T("无法读取已安装的资源包：{0}", exception.Message)
        };
    }
}
