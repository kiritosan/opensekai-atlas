#if UNITY_IOS
using System.IO;
using OpenSekai.Shared.Localization;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.iOS.Xcode;

namespace OpenSekai.EditorTools
{
    /// <summary>
    /// Fills in the exported Xcode project's Info.plist: 120 Hz on ProMotion iPhones, the .oskp type so
    /// the document picker lets a song package be selected, and the interface languages. Compiled only with the iOS
    /// module, which provides <c>UnityEditor.iOS.Xcode</c>.
    /// </summary>
    public sealed class IosPlistBuildStep : IPostprocessBuildWithReport
    {
        // Matches OpenSekai.App.Library.IosDocumentPicker.SONG_PACKAGE_TYPE.
        internal const string SONG_PACKAGE_TYPE = "io.github.opensekai.oskp";

        public int callbackOrder => 10;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.iOS)
            {
                return;
            }

            string plistPath = Path.Combine(report.summary.outputPath, "Info.plist");
            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            Apply(plist.root);
            plist.WriteToFile(plistPath);

            string pbxPath = PBXProject.GetPBXProjectPath(report.summary.outputPath);
            var project = new PBXProject();
            project.ReadFromFile(pbxPath);
            string frameworkTarget = project.GetUnityFrameworkTargetGuid();
            if (!string.IsNullOrEmpty(frameworkTarget))
            {
                project.AddFrameworkToProject(frameworkTarget, "WebKit.framework", false);
                project.WriteToFile(pbxPath);
            }
        }

        internal static void Apply(PlistElementDict root)
        {
            // Without it iPhones cap the app at 60 Hz even when targetFrameRate asks for 120.
            root.SetBoolean("CADisableMinimumFrameDurationOnPhone", true);

            // The languages a player can pick. iOS lists them under the app's own Language setting and reports
            // the one chosen there as the system language; one still being translated would show English.
            PlistElementArray localizations = root.CreateArray("CFBundleLocalizations");
            foreach (LanguageInfo language in Languages.Offered(false))
            {
                localizations.AddString(language.Code);
            }

            PlistElementArray imported = root["UTImportedTypeDeclarations"] as PlistElementArray
                ?? root.CreateArray("UTImportedTypeDeclarations");
            for (int i = imported.values.Count - 1; i >= 0; i--)
            {
                if (imported.values[i] is PlistElementDict existing
                    && existing["UTTypeIdentifier"] is PlistElementString id
                    && id.value == SONG_PACKAGE_TYPE)
                {
                    imported.values.RemoveAt(i);
                }
            }

            PlistElementDict package = imported.AddDict();
            package.SetString("UTTypeIdentifier", SONG_PACKAGE_TYPE);
            package.SetString("UTTypeDescription", "Open Sekai 曲包");
            PlistElementArray conformsTo = package.CreateArray("UTTypeConformsTo");
            conformsTo.AddString("public.zip-archive");
            conformsTo.AddString("public.data");
            PlistElementDict tags = package.CreateDict("UTTypeTagSpecification");
            tags.CreateArray("public.filename-extension").AddString("oskp");
        }
    }
}
#endif
