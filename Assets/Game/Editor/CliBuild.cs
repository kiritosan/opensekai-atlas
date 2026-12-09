using System;
using System.IO;
using System.Linq;
using Sekai.EditorTools;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace OpenSekai.EditorTools
{
    /// <summary>
    /// Entry points for `unity build --execute-method OpenSekai.EditorTools.CliBuild.PerformBuild`
    /// (Android APK) and `PerformIosBuild` (Xcode project, see docs/operations/ios-build.md).
    /// Keeps the command-line and in-editor builds on the same scene list and options.
    /// </summary>
    public static class CliBuild
    {
        private static readonly string[] _scenes =
        {
            "Assets/Game/Scenes/Library.unity",
            "Assets/Game/Scenes/TransitionBlank.unity",
            "Assets/Game/Scenes/Core.unity",
            "Assets/Game/Scenes/NextSekaiLive.unity",
        };

        private const string DEFAULT_IOS_OUTPUT_PATH = "Builds/iOS/Xcode";

        /// <summary>The iOS build is side-loaded only, so it reuses the Android package name.</summary>
        internal const string IOS_BUNDLE_IDENTIFIER = "io.github.opensekai";

        public static void PerformBuild()
        {
            // The file carries its version, as the release asset does: OpenSekaiAtlas-v1.1.4.apk.
            string version = PlayerSettings.bundleVersion;
            OpenSekaiAssetBundleBuildPipeline.BuildForTarget(BuildTarget.Android, true);
            Build(BuildTarget.Android, ResolveOutputPath($"Builds/{version}/OpenSekaiAtlas-v{version}.apk"));
            EditorApplication.Exit(0);
        }

        /// <summary>
        /// Exports the Xcode project with iOS bundles and restores the host project's player settings.
        /// </summary>
        public static void PerformIosBuild()
        {
            string identifier = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.iOS);
            string buildNumber = PlayerSettings.iOS.buildNumber;
            try
            {
                if (string.IsNullOrEmpty(identifier))
                    PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, IOS_BUNDLE_IDENTIFIER);

                PlayerSettings.iOS.buildNumber = PlayerSettings.Android.bundleVersionCode.ToString();
                OpenSekaiAssetBundleBuildPipeline.BuildForTarget(BuildTarget.iOS, true);
                Build(BuildTarget.iOS, ResolveOutputPath(DEFAULT_IOS_OUTPUT_PATH));
            }
            finally
            {
                if (string.IsNullOrEmpty(identifier))
                    PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, identifier);
                PlayerSettings.iOS.buildNumber = buildNumber;
            }

            EditorApplication.Exit(0);
        }

        private static void Build(BuildTarget target, string outputPath)
        {
            string directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string[] scenes = _scenes.Where(File.Exists).ToArray();
            if (scenes.Length != _scenes.Length)
            {
                throw new InvalidOperationException(
                    "Missing build scenes: " + string.Join(", ", _scenes.Except(scenes)));
            }

            Debug.Log("[CliBuild] building " + scenes.Length + " scenes for " + target + " -> " + outputPath);

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = target,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            Debug.Log("[CliBuild] result=" + summary.result + " errors=" + summary.totalErrors +
                      " bytes=" + summary.totalSize + " seconds=" + summary.totalTime.TotalSeconds.ToString("0.0"));

            if (summary.result != BuildResult.Succeeded)
            {
                throw new BuildFailedException("Player build failed for " + target + ".");
            }

            // game-ci's build validation fails a custom build method's run unless the log carries
            // this exact text (its own build method prints it on success).
            Debug.Log("[CliBuild] Build succeeded!");
        }

        private static string ResolveOutputPath(string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "-buildOutput", StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }

            return fallback;
        }
    }
}
