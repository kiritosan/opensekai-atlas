using System;
using System.IO;
using System.Threading.Tasks;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Saves a log archive where the player chooses: the archive is written to a temporary folder,
    /// offered to the system's save dialog and removed again. Cancelling yields false; I/O failures
    /// fault the task.
    /// </summary>
    internal static class LocalLogExport
    {
        /// <summary>Offers a finished archive to the player; true once it is saved. Tests replace the dialog here.</summary>
        internal static Func<string, Task<bool>> Save { get; set; } = SaveWithSystemDialogAsync;

        /// <param name="writeArchive">Writes the archive into the folder it is given and returns its path.</param>
        internal static async Task<bool> ExportAsync(Func<string, string> writeArchive)
        {
            string directory = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                return await Save(writeArchive(directory));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        internal static async Task<bool> SaveWithSystemDialogAsync(string archive)
        {
#if UNITY_EDITOR
            await Task.CompletedTask;
            string destination = UnityEditor.EditorUtility.SaveFilePanel(L.T("导出日志"), "", Path.GetFileNameWithoutExtension(archive), "zip");
            if (string.IsNullOrEmpty(destination)) return false;
            File.Copy(archive, destination, true);
            return true;
#elif UNITY_ANDROID
            return await OpenSekai.App.Library.AndroidDocumentPicker.SaveAsync(archive) != null;
#elif UNITY_IOS
            return await OpenSekai.App.Library.IosDocumentPicker.ExportAsync(archive);
#else
            await Task.CompletedTask;
            throw new PlatformNotSupportedException();
#endif
        }
    }
}
