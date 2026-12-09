using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEngine;

namespace OpenSekai.EditorTools
{
    /// <summary>
    /// Signs the APK with both the v1 (JAR) and v2 schemes. With minSdk 26 the Android Gradle plugin
    /// signs v2 only, which every supported device accepts, but tools and installers that read only
    /// META-INF report such an APK as unsigned. Turning v1 on as well changes neither the key nor the
    /// certificate, so earlier releases still update in place.
    /// </summary>
    public sealed class ReleaseSigningGradleStep : IPostGenerateGradleAndroidProject
    {
        private const string LAUNCHER_GRADLE = "launcher/build.gradle";

        // Unity writes the keystore into `signingConfigs { release { ... keyPassword '...' } }`.
        private static readonly Regex _releaseKeyPassword = new Regex(
            @"(signingConfigs\s*\{\s*release\s*\{[^}]*?^([ \t]*)keyPassword[^\r\n]*)",
            RegexOptions.Multiline | RegexOptions.Singleline);

        public int callbackOrder => 0;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            if (!PlayerSettings.Android.useCustomKeystore)
            {
                return;
            }

            // The callback receives unityLibrary; the signing config lives in the sibling launcher module.
            DirectoryInfo gradleRoot = Directory.GetParent(path) ?? new DirectoryInfo(path);
            string gradlePath = Path.Combine(gradleRoot.FullName, LAUNCHER_GRADLE);
            if (!File.Exists(gradlePath))
            {
                throw new BuildFailedException("[ReleaseSigning] launcher Gradle file not found: " + gradlePath);
            }

            string original = File.ReadAllText(gradlePath);
            if (!TryEnableV1AndV2(original, out string signed))
            {
                throw new BuildFailedException("[ReleaseSigning] no release signingConfig in " + gradlePath
                    + "; the APK would ship without a v1 signature.");
            }

            if (signed != original)
            {
                File.WriteAllText(gradlePath, signed);
            }

            Debug.Log("[ReleaseSigning] release signingConfig signs v1 and v2.");
        }

        /// <summary>
        /// Adds <c>enableV1Signing true</c> and <c>enableV2Signing true</c> to the release signing
        /// config. False when the Gradle text has no release signing config to add them to.
        /// </summary>
        public static bool TryEnableV1AndV2(string gradle, out string result)
        {
            result = gradle;
            if (gradle == null)
            {
                return false;
            }

            Match match = _releaseKeyPassword.Match(gradle);
            if (!match.Success)
            {
                return false;
            }

            // Already done only when the release config itself has the line; one in another config
            // (debug, a comment block elsewhere) does not sign the release APK.
            int blockEnd = gradle.IndexOf('}', match.Index + match.Length);
            string releaseBlock = gradle.Substring(match.Index, (blockEnd < 0 ? gradle.Length : blockEnd) - match.Index);
            if (Regex.IsMatch(releaseBlock, @"^\s*enableV1Signing\b", RegexOptions.Multiline))
            {
                return true;
            }

            string indent = match.Groups[2].Value;
            string newline = gradle.Contains("\r\n") ? "\r\n" : "\n";
            string added = newline + indent + "enableV1Signing true" + newline + indent + "enableV2Signing true";
            int at = match.Index + match.Length;
            result = gradle.Substring(0, at) + added + gradle.Substring(at);
            return true;
        }
    }
}
