using NUnit.Framework;
using OpenSekai.EditorTools;

namespace OpenSekai.Tests.EditMode.Structure
{
    public sealed class ReleaseSigningGradleStepTests
    {
        // The shape Unity 6000.6 writes into launcher/build.gradle for a custom keystore.
        private const string LAUNCHER = "android {\n"
            + "    signingConfigs {\n"
            + "        release {\n"
            + "            storeFile file('/p/Tools/signing/opensekai-atlas-release.keystore')\n"
            + "            storePassword 'opensekai'\n"
            + "            keyAlias 'opensekai'\n"
            + "            keyPassword 'opensekai'\n"
            + "        }\n"
            + "    }\n"
            + "    buildTypes {\n"
            + "        release {\n"
            + "            signingConfig signingConfigs.release\n"
            + "        }\n"
            + "    }\n"
            + "}\n";

        [Test]
        public void TheReleaseSigningConfigSignsV1AndV2()
        {
            Assert.That(ReleaseSigningGradleStep.TryEnableV1AndV2(LAUNCHER, out string signed), Is.True);

            StringAssert.Contains("            keyPassword 'opensekai'\n"
                + "            enableV1Signing true\n"
                + "            enableV2Signing true\n"
                + "        }\n"
                + "    }\n"
                + "    buildTypes", signed);
        }

        [Test]
        public void RunningTwiceAddsTheLinesOnce()
        {
            ReleaseSigningGradleStep.TryEnableV1AndV2(LAUNCHER, out string once);
            Assert.That(ReleaseSigningGradleStep.TryEnableV1AndV2(once, out string twice), Is.True);

            Assert.That(twice, Is.EqualTo(once));
        }

        [Test]
        public void AV1LineInAnotherSigningConfigDoesNotCountForRelease()
        {
            string gradle = LAUNCHER.Replace("        }\n    }\n    buildTypes",
                "        }\n        debug {\n            enableV1Signing false\n        }\n    }\n    buildTypes");

            Assert.That(ReleaseSigningGradleStep.TryEnableV1AndV2(gradle, out string signed), Is.True);

            Assert.That(signed, Is.Not.EqualTo(gradle));
            StringAssert.Contains("            keyPassword 'opensekai'\n"
                + "            enableV1Signing true\n"
                + "            enableV2Signing true\n", signed);
            StringAssert.Contains("        debug {\n            enableV1Signing false\n        }\n", signed);
        }

        [Test]
        public void KeepsWindowsLineEndings()
        {
            string crlf = LAUNCHER.Replace("\n", "\r\n");
            ReleaseSigningGradleStep.TryEnableV1AndV2(crlf, out string signed);

            StringAssert.Contains("keyPassword 'opensekai'\r\n            enableV1Signing true\r\n            enableV2Signing true\r\n", signed);
        }

        [Test]
        public void ReportsAGradleFileWithoutAReleaseSigningConfig()
        {
            const string DEBUG_ONLY = "android {\n    buildTypes {\n        debug {\n            signingConfig signingConfigs.debug\n        }\n    }\n}\n";

            Assert.That(ReleaseSigningGradleStep.TryEnableV1AndV2(DEBUG_ONLY, out string result), Is.False);
            Assert.That(result, Is.EqualTo(DEBUG_ONLY));
        }
    }
}
