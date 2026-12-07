using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Packages;
using UnityEngine.TestTools;

namespace OpenSekai.Tests.EditMode.Sonolus
{
    public sealed class SonolusInstallIndexTests
    {
        private string _root;
        private string _indexDirectory;
        private SongPackageManager _packages;
        private SonolusServerAddress _server;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "sonolus-install-" + Guid.NewGuid().ToString("N"));
            _indexDirectory = Path.Combine(_root, "index");
            _packages = new SongPackageManager(Path.Combine(_root, "library"), Path.Combine(_root, "temp"));
            _server = SonolusServerAddress.Parse("example.com");
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, recursive: true);

        [UnityTest]
        public IEnumerator ExistingSbugaDownloadRestoresRankFromLocalFiles() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            string name = "rank-test-" + Guid.NewGuid().ToString("N");
            string stage = StagePackage(withCover: false);
            var item = Level(name: name).Raw;
            item["rating"] = 30;
            item["data"]["hash"] = SonolusLevelInstaller.Sha1Hex(File.ReadAllBytes(Path.Combine(stage, "score.json")));
            var level = SonolusLevel.From(item);
            var source = new JObject { ["server"] = server.BaseUrl, ["name"] = name, ["details"] = new JObject { ["item"] = item } };
            File.WriteAllText(Path.Combine(stage, SonolusLevelInstaller.SOURCE_FILE_NAME), source.ToString());
            var package = CreateInstaller().PublishPackage(stage, server, level);
            string key = ChartRankCache.Key(SongPackageSource.Read(package));
            Assert.That(key, Is.EqualTo(ChartRankCache.SonolusKey(server, name)));
            try
            {
                await CreateInstaller().RestoreSbugaRankAsync(server, name, package);
                var restored = ChartRankCache.Read(key);
                Assert.That(restored.Matches(SongPackageHash.Compute(package.ScorePath), 30), Is.True);
                File.AppendAllText(package.ScorePath, " ");
                Assert.That(restored.Matches(SongPackageHash.Compute(package.ScorePath), 30), Is.False);
            }
            finally
            {
                File.Delete(Path.Combine(UnityEngine.Application.persistentDataPath, "ChartRanks", key + ".json"));
            }
        });

        [Test]
        public void MusicAndCoverChangesAreDetectedAfterRestart()
        {
            string staged = StagePackage(withCover: true);
            CreateInstaller().PublishPackage(staged, _server, Level());

            var reloaded = CreateInstaller();
            Assert.That(reloaded.StateOf(_server, Level()), Is.EqualTo(SonolusInstallState.Installed));
            Assert.That(reloaded.StateOf(_server, Level(bgmHash: "new-music")), Is.EqualTo(SonolusInstallState.Outdated));
            Assert.That(reloaded.StateOf(_server, Level(coverHash: "new-cover")), Is.EqualTo(SonolusInstallState.Outdated));
            Assert.That(reloaded.StateOf(_server, Level(coverHash: null)), Is.EqualTo(SonolusInstallState.Outdated));
        }

        [Test]
        public void ACopyWhoseScoreWasDeletedIsNotDownloadedAsFarAsItsPageGoes()
        {
            string staged = StagePackage(withCover: true);
            var package = CreateInstaller().PublishPackage(staged, _server, Level());
            var installer = CreateInstaller();
            Assert.That(installer.PlayableStateOf(_server, Level()), Is.EqualTo(SonolusInstallState.Installed));
            Assert.That(installer.PlayableStateOf(_server, Level(bgmHash: "new-music")), Is.EqualTo(SonolusInstallState.Outdated));

            File.Delete(package.ScorePath);
            Assert.That(installer.StateOf(_server, Level()), Is.EqualTo(SonolusInstallState.Installed), "the index still holds it");
            Assert.That(installer.PlayableStateOf(_server, Level()), Is.EqualTo(SonolusInstallState.Missing), "so 下载 may fetch it again");
            Assert.That(installer.FindPlayableInstalled(_server, Level().Name), Is.Null, "and 游玩 does not hand the broken folder on");
        }

        [Test]
        public void PublishingWithADamagedIndexRowPreservesGoodRowsAndTheOriginalIndex()
        {
            var installer = CreateInstaller();
            var first = Level(name: "previous");
            var previous = installer.PublishPackage(StagePackage(withCover: true), _server, first);
            string index = Path.Combine(_indexDirectory, "sonolus-downloads.json");
            var rows = JObject.Parse(File.ReadAllText(index));
            rows["broken"] = new JObject();
            File.WriteAllText(index, rows.ToString());
            byte[] before = File.ReadAllBytes(index);
            var next = installer.PublishPackage(StagePackage(withCover: true), _server, Level());
            var fresh = CreateInstaller();
            Assert.That(fresh.FindInstalled(_server, first.Name), Is.EqualTo(previous.RootDirectory));
            Assert.That(fresh.FindInstalled(_server, Level().Name), Is.EqualTo(next.RootDirectory));
            Assert.That(File.ReadAllBytes(Directory.GetFiles(_indexDirectory, "*.bak").Single()), Is.EqualTo(before));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void MissingSongDataOrAudioRequiresPreparationAgain(bool removeChart)
        {
            var installer = CreateInstaller();
            var level = Level();
            var package = installer.PublishPackage(StagePackage(withCover: true), _server, level);
            Assert.That(installer.FindPlayableInstalled(_server, level.Name), Is.Not.Null);
            File.Delete(removeChart ? package.ScorePath : package.AudioPath);
            Assert.That(installer.FindPlayableInstalled(_server, level.Name), Is.Null);
            Assert.That(installer.FindInstalled(_server, level.Name), Is.EqualTo(package.RootDirectory));
        }

        [Test]
        public void MissingOptionalCoverLeavesThePackageAvailableAndCanBeRetried()
        {
            SongPackage package = CreateInstaller().PublishPackage(StagePackage(withCover: false), _server, Level());

            var reloaded = CreateInstaller();
            Assert.That(reloaded.FindInstalled(_server, Level().Name), Is.EqualTo(package.RootDirectory));
            Assert.That(File.Exists(package.AudioPath), Is.True);
            Assert.That(reloaded.StateOf(_server, Level()), Is.EqualTo(SonolusInstallState.Outdated));
            Assert.That(reloaded.StateOf(_server, Level(coverHash: null)), Is.EqualTo(SonolusInstallState.Installed));
        }

        [Test]
        public void FailedIndexCommitKeepsThePreviousPackageAndAllowsARetry()
        {
            var installer = CreateInstaller();
            var oldLevel = Level();
            var newLevel = Level(bgmHash: "new-music");
            SongPackage old = installer.PublishPackage(StagePackage(withCover: true), _server, oldLevel);
            string update = StagePackage(withCover: true);
            string heldIndex = Path.Combine(_root, "held-index");
            Directory.Move(_indexDirectory, heldIndex);
            try
            {
                File.WriteAllText(_indexDirectory, "Index storage is unavailable for this update.");
                Assert.Throws<SonolusException>(() => installer.PublishPackage(update, _server, newLevel));
                Assert.That(installer.FindInstalled(_server, oldLevel.Name), Is.EqualTo(old.RootDirectory));
                Assert.That(_packages.LoadItems().Count, Is.EqualTo(1));
            }
            finally
            {
                File.Delete(_indexDirectory);
                Directory.Move(heldIndex, _indexDirectory);
            }

            Assert.That(CreateInstaller().StateOf(_server, oldLevel), Is.EqualTo(SonolusInstallState.Installed));
            SongPackage updated = installer.PublishPackage(update, _server, newLevel);
            Assert.That(CreateInstaller().FindInstalled(_server, newLevel.Name), Is.EqualTo(updated.RootDirectory));
            Assert.That(CreateInstaller().StateOf(_server, newLevel), Is.EqualTo(SonolusInstallState.Installed));
            Assert.That(Directory.Exists(old.RootDirectory), Is.False);
            Assert.That(_packages.LoadItems().Count, Is.EqualTo(1));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void RestartRecoversTheIndexedPackageAndLeavesManualCopiesAlone(bool indexCommitted, bool directoryAlreadyRemoved)
        {
            var installer = CreateInstaller();
            var oldLevel = Level();
            var newLevel = Level(bgmHash: "new-music");
            var unrelatedLevel = Level(name: "unrelated");
            SongPackage unrelated = installer.PublishPackage(StagePackage(withCover: true), _server, unrelatedLevel);
            SongPackage old = installer.PublishPackage(StagePackage(withCover: true), _server, oldLevel);
            string downloads = Directory.CreateDirectory(Path.Combine(_root, "staging")).FullName;
            string download = Path.Combine(downloads, Guid.NewGuid().ToString("N"));
            Directory.Move(StagePackage(withCover: true), download);
            SongPackage pending = installer.PreparePublish(download, _server, newLevel, ownsDownloadStage: true);
            Assert.That(Directory.Exists(pending.RootDirectory), Is.True);
            Assert.That(installer.FindInstalled(_server, oldLevel.Name), Is.EqualTo(old.RootDirectory));

            SongPackage kept = indexCommitted ? pending : old;
            SongPackage discarded = indexCommitted ? old : pending;
            SongPackage manualCopy = _packages.ImportFolder(discarded.RootDirectory);
            File.Copy(discarded.ManifestPath, manualCopy.ManifestPath, overwrite: true);
            Assert.That(File.ReadAllText(manualCopy.ManifestPath), Is.EqualTo(File.ReadAllText(discarded.ManifestPath)));

            // Keep a real cache on disk that still lists both installs when recovery starts.
            Assert.That(_packages.RescanItems().Select(item => item.Entry.RootDirectory), Does.Contain(discarded.RootDirectory));
            string journal = Path.Combine(_indexDirectory, "sonolus-downloads.json.pending");
            var operation = Guid.Parse((string)JObject.Parse(File.ReadAllText(journal))["Id"]);
            string retired = _packages.ImportStagingPath(operation);
            if (indexCommitted)
                installer.CommitPublication(_server, newLevel, pending);
            if (directoryAlreadyRemoved)
                Directory.Move(discarded.RootDirectory, retired);

            for (int restart = 0; restart < 2; restart++)
            {
                var reloadedPackages = new SongPackageManager(_packages.RootDirectory, Path.Combine(_root, "temp"));
                var reloadedInstaller = CreateInstaller(reloadedPackages);
                Assert.That(reloadedInstaller.FindInstalled(_server, oldLevel.Name), Is.EqualTo(kept.RootDirectory));
                Assert.That(reloadedInstaller.StateOf(_server, indexCommitted ? newLevel : oldLevel), Is.EqualTo(SonolusInstallState.Installed));
                Assert.That(reloadedInstaller.FindInstalled(_server, unrelatedLevel.Name), Is.EqualTo(unrelated.RootDirectory));
                Assert.That(Directory.Exists(discarded.RootDirectory), Is.False);
                Assert.That(Directory.Exists(retired), Is.False);
                Assert.That(Directory.Exists(download), Is.False);
                Assert.That(File.Exists(journal), Is.False);
                Assert.That(File.Exists(manualCopy.ManifestPath), Is.True);
                Assert.That(reloadedPackages.LoadItems().Select(item => item.Entry.RootDirectory), Is.EquivalentTo(new[]
                {
                    kept.RootDirectory, manualCopy.RootDirectory, unrelated.RootDirectory
                }));
            }
        }

        [Test]
        public void UnreadableIndexDefersCleanupUntilTheSelectedEditionCanBeVerified()
        {
            var installer = CreateInstaller();
            var old = installer.PublishPackage(StagePackage(true), _server, Level());
            var incoming = installer.PreparePublish(StagePackage(true), _server, Level(bgmHash: "new"));
            string indexPath = Path.Combine(_indexDirectory, "sonolus-downloads.json");
            string validIndex = File.ReadAllText(indexPath);
            File.WriteAllText(indexPath, "{");
            CreateInstaller();
            Assert.That(File.Exists(old.ManifestPath), Is.True);
            Assert.That(File.Exists(incoming.ManifestPath), Is.True);

            File.WriteAllText(indexPath, validIndex);
            Assert.That(CreateInstaller().FindInstalled(_server, Level().Name), Is.EqualTo(old.RootDirectory));
            Assert.That(Directory.Exists(incoming.RootDirectory), Is.False);
        }

        [Test]
        public void AnUnmarkedReplacementAtTheIncomingPathSurvivesCleanup()
        {
            var installer = CreateInstaller();
            var old = installer.PublishPackage(StagePackage(true), _server, Level());
            var incoming = installer.PreparePublish(StagePackage(true), _server, Level(bgmHash: "new"));
            Directory.Move(incoming.RootDirectory, Path.Combine(_root, "moved-by-owner"));
            Directory.Move(StagePackage(false), incoming.RootDirectory);

            var restarted = CreateInstaller();
            Assert.That(restarted.FindInstalled(_server, Level().Name), Is.EqualTo(old.RootDirectory));
            Assert.That(File.Exists(incoming.ManifestPath), Is.True);
            Assert.That(_packages.LoadItems().Count, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator CancellationAfterTheWorkerWritesLeavesNoPackageOrStagingFiles() => UniTask.ToCoroutine(async () =>
        {
            var installer = CreateInstaller();
            var level = Level();
            using var cancellation = new CancellationTokenSource();
            string writtenFile = null;
            try
            {
                await installer.StageAndPublishAsync(_server, level, directory =>
                {
                    string file = Path.Combine(directory, "score.json");
                    File.WriteAllText(file, "{}");
                    writtenFile = file;
                    cancellation.Cancel();
                }, null, cancellation.Token);
                Assert.Fail("The publish step should observe the cancellation.");
            }
            catch (OperationCanceledException)
            {
                Assert.That(cancellation.IsCancellationRequested, Is.True);
            }

            Assert.That(writtenFile, Is.Not.Null);
            Assert.That(Directory.EnumerateFileSystemEntries(Path.Combine(_root, "staging")), Is.Empty);
            Assert.That(installer.FindInstalled(_server, level.Name), Is.Null);
            Assert.That(_packages.LoadItems(), Is.Empty);
        });

        // A server that declares one SHA-1 for its chart and serves a file with another, as Sbuga does for some levels.
        [UnityTest]
        public IEnumerator AMismatchedChartStopsTheDownloadWithoutAPrompt() => UniTask.ToCoroutine(() => DeclineAsync(withPrompt: false));

        [UnityTest]
        public IEnumerator AMismatchedChartTheOwnerDeclinesLeavesNothingBehind() => UniTask.ToCoroutine(() => DeclineAsync(withPrompt: true));

        [UnityTest]
        public IEnumerator AMismatchedChartTheOwnerKeepsIsInstalledButNeverRanked() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var details = ServedLevel(server, out string rankKey);
            try
            {
                SongPackage package = await InstallServedAsync(server, details, (_, _) => UniTask.FromResult(true));

                Assert.That(File.ReadAllBytes(package.ScorePath), Is.EqualTo(_servedChart), "the downloaded bytes are kept");
                var installer = CreateInstaller();
                Assert.That(installer.FindInstalled(server, details.Level.Name), Is.EqualTo(package.RootDirectory));
                Assert.That(installer.StateOf(server, details.Level), Is.EqualTo(SonolusInstallState.Installed),
                    "the server's own hash is recorded, so the same answer does not read as an update");
                string scoreKey = SongPackageHash.Compute(package.ScorePath);
                var verdict = ChartRankCache.Read(rankKey);
                Assert.That(verdict, Is.Not.Null);
                Assert.That(verdict.Matches(scoreKey, 30), Is.False, "a chart the server did not vouch for is Unranked");

                // Revisiting the page checks the file against the server's hash again and agrees.
                await installer.ObserveRankAsync(server, details.Level, CancellationToken.None);
                Assert.That(ChartRankCache.Read(rankKey).Matches(scoreKey, 30), Is.False);
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

        [UnityTest]
        public IEnumerator AnInstallTakesTheCoverTheServerPagesAlreadyDownloaded() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var details = ServedLevel(server, out string rankKey, withCover: true);
            KeepCover(server, details, _servedCover);
            try
            {
                SongPackage package = await InstallServedAsync(server, details, (_, _) => UniTask.FromResult(true));
                Assert.That(File.ReadAllBytes(Path.Combine(package.RootDirectory, "jacket.png")), Is.EqualTo(_servedCover),
                    "the cover comes from the cache; asking the server for it fails this test");
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

        [UnityTest]
        public IEnumerator AKeptCoverThatIsNotTheOneTheLevelNamesIsDownloadedAgain() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var details = ServedLevel(server, out string rankKey, withCover: true);
            byte[] other = (byte[])_servedCover.Clone();
            other[other.Length - 1] ^= 0xFF;
            KeepCover(server, details, other);
            try
            {
                SongPackage package = await InstallServedAsync(server, details, (_, _) => UniTask.FromResult(true), _servedCover);
                Assert.That(File.ReadAllBytes(Path.Combine(package.RootDirectory, "jacket.png")), Is.EqualTo(_servedCover));
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

        private void KeepCover(SonolusServerAddress server, SonolusLevelDetails details, byte[] bytes)
        {
            string path = SonolusCoverCache.PathOf(CoverDirectory, server, details.Level.Cover);
            Directory.CreateDirectory(CoverDirectory);
            File.WriteAllBytes(path, bytes);
        }

        private string CoverDirectory => Path.Combine(_root, "covers");

        private async UniTask DeclineAsync(bool withPrompt)
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var details = ServedLevel(server, out string rankKey);
            int asked = 0;
            SonolusHashMismatchPrompt decline = (mismatch, _) =>
            {
                asked++;
                Assert.That(mismatch.Item, Is.EqualTo("谱面"));
                Assert.That(mismatch.Expected, Is.EqualTo(DECLARED_CHART_HASH));
                Assert.That(mismatch.Actual, Is.EqualTo(SonolusLevelInstaller.Sha1Hex(_servedChart)));
                Assert.That(mismatch.Optional, Is.False);
                return UniTask.FromResult(false);
            };
            try
            {
                SonolusException failure = null;
                try { await InstallServedAsync(server, details, withPrompt ? decline : null); }
                catch (SonolusException exception) { failure = exception; }

                Assert.That(failure?.Message, Does.Contain("谱面校验失败"));
                Assert.That(asked, Is.EqualTo(withPrompt ? 1 : 0));
                Assert.That(CreateInstaller().FindInstalled(server, details.Level.Name), Is.Null);
                Assert.That(_packages.LoadItems(), Is.Empty);
                Assert.That(ChartRankCache.Read(rankKey), Is.Null);
                string staging = Path.Combine(_root, "staging");
                Assert.That(!Directory.Exists(staging) || !Directory.EnumerateFileSystemEntries(staging).Any(), Is.True);
            }
            finally
            {
                ForgetRank(rankKey);
            }
        }

        private const string DECLARED_CHART_HASH = "507fdaf5b1e2df13e9692c06244d1fa4a05158b0";
        private static readonly byte[] _servedChart = Encoding.UTF8.GetBytes("{\"bgmOffset\":0,\"entities\":[]}");
        private static readonly byte[] _servedAudio = Encoding.ASCII.GetBytes("RIFF\0\0\0\0WAVEfmt audio fixture");
        private static readonly byte[] _servedCover = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };

        private static SonolusLevelDetails ServedLevel(SonolusServerAddress server, out string rankKey, bool withCover = false)
        {
            string name = "mismatch-" + Guid.NewGuid().ToString("N");
            rankKey = ChartRankCache.SonolusKey(server, name);
            return SonolusLevelDetails.From(new JObject
            {
                ["item"] = new JObject
                {
                    ["name"] = name,
                    ["version"] = 1,
                    ["rating"] = 30,
                    ["engine"] = new JObject { ["name"] = SonolusLevelInstaller.SUPPORTED_ENGINE },
                    ["data"] = new JObject { ["hash"] = DECLARED_CHART_HASH, ["url"] = "/chart" },
                    ["bgm"] = new JObject { ["hash"] = SonolusLevelInstaller.Sha1Hex(_servedAudio), ["url"] = "/music" },
                    ["cover"] = withCover ? new JObject { ["hash"] = SonolusLevelInstaller.Sha1Hex(_servedCover), ["url"] = "/cover" } : null
                }
            });
        }

        // Runs a real install against local files standing in for the server's chart and music.
        private async UniTask<SongPackage> InstallServedAsync(SonolusServerAddress server, SonolusLevelDetails details,
            SonolusHashMismatchPrompt prompt, byte[] servedCover = null)
        {
            string served = Directory.CreateDirectory(Path.Combine(_root, "served")).FullName;
            string chart = Path.Combine(served, "chart");
            string music = Path.Combine(served, "music");
            File.WriteAllBytes(chart, _servedChart);
            File.WriteAllBytes(music, _servedAudio);
            string cover = Path.Combine(served, "cover");
            File.WriteAllBytes(cover, servedCover ?? Array.Empty<byte>());
            var previous = SonolusClient.CaptureResponder;
            try
            {
                SonolusClient.CaptureResponder = url => new Uri(url.EndsWith("/chart", StringComparison.Ordinal) ? chart
                    : url.EndsWith("/music", StringComparison.Ordinal) ? music
                    : url.EndsWith("/cover", StringComparison.Ordinal) && servedCover != null ? cover : throw new AssertionException("unexpected request " + url)).AbsoluteUri;
                return await CreateInstaller().InstallAsync(new SonolusClient(server), details, null, CancellationToken.None, prompt);
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
            }
        }

        private static void ForgetRank(string key)
        {
            if (key != null) ChartRankCache.Forget(key);
        }

        private SonolusLevelInstaller CreateInstaller(SongPackageManager packages = null) => new SonolusLevelInstaller(
            packages ?? _packages, _indexDirectory, Path.Combine(_root, "staging")) { CoverCacheDirectory = CoverDirectory };

        private string StagePackage(bool withCover)
        {
            string path = Path.Combine(_root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, SongPackageStorage.MANIFEST_FILE_NAME),
                @"{""id"":""fixture"",""audioFileName"":""audio.ogg"",""jacketFileName"":""jacket.png""}");
            File.WriteAllText(Path.Combine(path, "score.json"), "{}");
            File.WriteAllText(Path.Combine(path, "audio.ogg"), "Audio fixture");
            if (withCover) File.WriteAllText(Path.Combine(path, "jacket.png"), "Cover fixture");
            return path;
        }

        private static SonolusLevel Level(string bgmHash = "music", string coverHash = "cover", string name = "level") => SonolusLevel.From(new JObject
        {
            ["name"] = name,
            ["version"] = 1,
            ["data"] = new JObject { ["hash"] = "chart", ["url"] = "/chart" },
            ["bgm"] = new JObject { ["hash"] = bgmHash, ["url"] = "/music" },
            ["cover"] = coverHash == null ? null : new JObject { ["hash"] = coverHash, ["url"] = "/cover" }
        });
    }
}
