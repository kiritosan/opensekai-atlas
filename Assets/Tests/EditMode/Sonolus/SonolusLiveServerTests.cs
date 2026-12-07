using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Playback;
using NUnit.Framework;
using OpenSekai.Infrastructure.Charts;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Packages;
using Sekai;
using UnityEngine.TestTools;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    /// <summary>
    /// Optional, against a live server: reads its level home page and search form, lists and
    /// searches, then installs the first NextRUSH+ level into a scratch library and checks the
    /// package. Skipped unless <c>OPENSEKAI_SONOLUS_LIVE</c> names a server (e.g. untitledcharts.com).
    /// </summary>
    public sealed class SonolusLiveServerTests
    {
        private const string NEXT_SEKAI_SERVER = "https://coconut.sonolus.com/next-sekai";

        [UnityTest]
        public IEnumerator BrowsesAndInstallsFromALiveServer() => UniTask.ToCoroutine(async () =>
        {
            string server = Environment.GetEnvironmentVariable("OPENSEKAI_SONOLUS_LIVE");
            if (string.IsNullOrEmpty(server))
            {
                Assert.Ignore("Optional integration test: set OPENSEKAI_SONOLUS_LIVE to a Sonolus server, e.g. untitledcharts.com.");
            }

            var client = new SonolusClient(SonolusServerAddress.Parse(server));
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            CancellationToken token = timeout.Token;

            SonolusServerInfo info = await client.GetServerInfoAsync(token);
            Assert.That(info.HasLevels, Is.True);
            SonolusLevelsInfo levels = await client.GetLevelsInfoAsync(token);
            Assert.That(levels.Sections, Is.Not.Empty, "the level home page has sections");

            SonolusPage<SonolusLevel> first = await client.ListLevelsAsync(null, 0, null, token);
            SonolusPage<SonolusLevel> second = await client.ListLevelsAsync(null, 1, first.Cursor, token);
            Assert.That(first.Items, Is.Not.Empty);
            Assert.That(second.Items.Select(level => level.Name), Is.Not.EqualTo(first.Items.Select(level => level.Name)), "page 1 differs from page 0");

            // The first level can use an unsupported stage even when the server engine is recognized.
            string name = client.Address.BaseUrl == NEXT_SEKAI_SERVER ? "coconut-next-sekai-28703"
                : first.Items.First(level => SonolusLevelInstaller.IsSupported(level, out _)).Name;
            SonolusLevelDetails details = await client.GetLevelAsync(name, token);
            Assert.That(details.Level.Data, Is.Not.Null);

            string root = Path.Combine(Path.GetTempPath(), "sonolus-live-" + Guid.NewGuid().ToString("N"));
            try
            {
                var packages = new SongPackageManager(Path.Combine(root, "library"), Path.Combine(root, "tmp"));
                var installer = new SonolusLevelInstaller(packages, root, Path.Combine(root, "staging"));
                float last = 0f;
                SongPackage package = await installer.InstallAsync(client, details, (progress, _) => last = progress, token);

                Assert.That(last, Is.EqualTo(1f));
                Assert.That(package.Manifest.chartFormat, Is.EqualTo(NextRushChartLoader.FORMAT));
                Assert.That(File.Exists(package.ScorePath) && File.Exists(package.AudioPath), Is.True);
                Assert.That(File.Exists(Path.Combine(package.RootDirectory, SonolusLevelInstaller.SOURCE_FILE_NAME)), Is.True);
                Assert.That(SonolusLevelInstaller.Sha1Hex(File.ReadAllBytes(package.ScorePath)), Is.EqualTo(details.Level.Data.Hash).IgnoreCase,
                    "the chart is kept byte for byte");
                var chart = RuntimeChartLoader.Load(package, ResourceCatalog.LiveBundleConfig.Load());
                Assert.That(chart.HasPlayableNotes, Is.True);
                Assert.That(installer.StateOf(client.Address, details.Level), Is.EqualTo(SonolusInstallState.Installed));
                Assert.That(installer.FindInstalled(client.Address, name), Is.EqualTo(package.RootDirectory));
                Assert.That(packages.LoadItems().Count, Is.EqualTo(1));
                if (client.Address.BaseUrl == NEXT_SEKAI_SERVER)
                {
                    var item = packages.LoadItems().Single();
                    Assert.That(ChartRankLookup.CachedLabel(item), Is.EqualTo(ChartRankLookup.RANKED));
                }
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        });

        [UnityTest]
        public IEnumerator OfficialNextSekaiExplainsUnsupportedChartsBeforeFetchingMusic() => UniTask.ToCoroutine(async () =>
        {
            if (Environment.GetEnvironmentVariable("OPENSEKAI_SONOLUS_LIVE")?.TrimEnd('/') != NEXT_SEKAI_SERVER)
                Assert.Ignore("Requires the Next SEKAI official server.");

            var client = new SonolusClient(SonolusServerAddress.Parse(NEXT_SEKAI_SERVER));
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var token = timeout.Token;
            string root = Path.Combine(Path.GetTempPath(), "sonolus-next-sekai-" + Guid.NewGuid().ToString("N"));
            bool enabled = NextSekaiEngineSwitch.Enabled;
            // While the switch is on, the Next SEKAI engine plays what the original engine refuses
            // (docs/plans/next-sekai-stage-engine.md), so only the switched-off installer explains a refusal.
            NextSekaiEngineSwitch.Enabled = false;
            try
            {
                var packages = new SongPackageManager(Path.Combine(root, "library"), Path.Combine(root, "tmp"));
                var installer = new SonolusLevelInstaller(packages, root, Path.Combine(root, "staging"));
                foreach (var (name, reason) in new[] { ("coconut-next-sekai-28784", "音符高度") })
                {
                    var details = await client.GetLevelAsync(name, token);
                    foreach (bool temporary in new[] { false, true })
                    {
                        bool reachedMusic = false;
                        void Progress(float _, string message) => reachedMusic |= message.Contains("音乐");
                        try
                        {
                            if (temporary) await installer.LoadTemporaryAsync(client, details, Progress, token);
                            else await installer.InstallAsync(client, details, Progress, token);
                            Assert.Fail("Unsupported chart was accepted: " + name);
                        }
                        catch (SonolusException e) { Assert.That(e.Message, Does.Contain(reason)); }
                        Assert.That(reachedMusic, Is.False);
                        Assert.That(installer.StateOf(client.Address, details.Level), Is.EqualTo(SonolusInstallState.Missing));
                    }
                }
            }
            finally
            {
                NextSekaiEngineSwitch.Enabled = enabled;
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        });
    }
}
