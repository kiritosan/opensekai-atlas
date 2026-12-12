using System;
using System.Collections;
using System.Collections.Generic;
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
            var item = LevelJson(name: name);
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
                await CreateInstaller().RestoreServerRankAsync(server, name, package);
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

        [UnityTest]
        public IEnumerator ExistingSekaiBestDownloadRestoresRankByItsDataAddress() => UniTask.ToCoroutine(async () =>
        {
            // sonolus.sekai.best declares no SHA-1 for its data; the address names the level and its engine's version.
            var server = SonolusServerAddress.Parse("sonolus.sekai.best");
            string music = "9" + new System.Random().Next(10000000, 99999999);
            string name = "sekai-best-" + music + "-1-master";
            string stage = StagePackage(withCover: false);
            var item = LevelJson(name: name);
            item["rating"] = 30;
            item["data"] = new JObject { ["url"] = "/sonolus/levels/" + name + "/data?next-sekai-2.17.1" };
            var source = new JObject { ["server"] = server.BaseUrl, ["name"] = name, ["details"] = new JObject { ["item"] = item } };
            File.WriteAllText(Path.Combine(stage, SonolusLevelInstaller.SOURCE_FILE_NAME), source.ToString());
            var package = CreateInstaller().PublishPackage(stage, server, SonolusLevel.From(item));
            string key = ChartRankCache.Key(SongPackageSource.Read(package));
            Assert.That(key, Is.EqualTo(ChartRankCache.SonolusKey(server, name)));
            string previousAliases = SameChart.FilePath;
            SameChart.FilePath = Path.Combine(_root, "SameCharts.json");
            try
            {
                await CreateInstaller().RestoreServerRankAsync(server, name, package);
                string scoreKey = SongPackageHash.Compute(package.ScorePath);
                Assert.That(ChartRankCache.Read(key).Matches(scoreKey, 30), Is.True);
                Assert.That(SameChart.Aliases[scoreKey], Is.EqualTo("pjsk-" + music + "-master"));

                // A saved level whose data moved is not the level this copy was installed from.
                ChartRankCache.Forget(key);
                item["data"]["url"] = "/sonolus/levels/" + name + "/data?next-sekai-2.18.0";
                File.WriteAllText(Path.Combine(package.RootDirectory, SonolusLevelInstaller.SOURCE_FILE_NAME), source.ToString());
                await CreateInstaller().RestoreServerRankAsync(server, name, package);
                Assert.That(ChartRankCache.Read(key), Is.Null);
            }
            finally
            {
                SameChart.FilePath = previousAliases;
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
        public void MissingOptionalCoverMatchesItsRemoteDeclarationWithoutRequiringAnUpdate()
        {
            SongPackage package = CreateInstaller().PublishPackage(StagePackage(withCover: false), _server, Level());

            var reloaded = CreateInstaller();
            Assert.That(reloaded.FindInstalled(_server, Level().Name), Is.EqualTo(package.RootDirectory));
            Assert.That(File.Exists(package.AudioPath), Is.True);
            Assert.That(reloaded.StateOf(_server, Level()), Is.EqualTo(SonolusInstallState.Installed));
            Assert.That(reloaded.StateOf(_server, Level(coverHash: "new-cover")), Is.EqualTo(SonolusInstallState.Outdated));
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

        // P2-5: an update record that can never be finished is set aside before any request, with the directories it
        // owns, instead of failing every later install after the whole level was downloaded.
        [Test]
        public void AnUpdateRecordTheIndexDisagreesWithIsSetAsideWithWhatItOwns()
        {
            var installer = CreateInstaller();
            SongPackage old = installer.PublishPackage(StagePackage(withCover: true), _server, Level());
            string downloads = Directory.CreateDirectory(Path.Combine(_root, "staging")).FullName;
            string download = Path.Combine(downloads, Guid.NewGuid().ToString("N"));
            Directory.Move(StagePackage(withCover: true), download);
            SongPackage incoming = installer.PreparePublish(download, _server, Level(bgmHash: "new-music"), ownsDownloadStage: true);
            File.WriteAllText(Path.Combine(_indexDirectory, "sonolus-downloads.json"), "{}");

            CreateInstaller().RecoverOrQuarantinePublication();

            Assert.That(File.Exists(Path.Combine(_indexDirectory, "sonolus-downloads.json.pending")), Is.False);
            Assert.That(Directory.GetFiles(_indexDirectory, "sonolus-downloads.json.pending.broken-*"), Has.Length.EqualTo(1));
            Assert.That(Directory.Exists(incoming.RootDirectory), Is.False, "the edition the update was adding is its own");
            Assert.That(Directory.Exists(download), Is.False);
            Assert.That(File.Exists(old.ManifestPath), Is.True, "the copy the player had is left alone");
        }

        [UnityTest]
        public IEnumerator AnUnreadableUpdateRecordIsSetAsideAndTheInstallGoesOn() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var details = ServedLevel(server, out string rankKey, chartHash: SonolusLevelInstaller.Sha1Hex(_servedChart));
            Directory.CreateDirectory(_indexDirectory);
            string pending = Path.Combine(_indexDirectory, "sonolus-downloads.json.pending");
            File.WriteAllText(pending, "{ not json");
            try
            {
                SongPackage package = await InstallServedAsync(server, details, null);
                Assert.That(File.ReadAllBytes(package.ScorePath), Is.EqualTo(_servedChart));
                Assert.That(File.Exists(pending), Is.False);
                Assert.That(Directory.GetFiles(_indexDirectory, "sonolus-downloads.json.pending.broken-*"), Has.Length.EqualTo(1));
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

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
        public IEnumerator AMismatchedChartIsUnrankedUntilReplacedByAVerifiedDownload() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            byte[] repairedChart = Encoding.UTF8.GetBytes("{ \"bgmOffset\": 0, \"entities\": [] }");
            var details = ServedLevel(server, out string rankKey, chartHash: SonolusLevelInstaller.Sha1Hex(repairedChart));
            try
            {
                SongPackage package = await InstallServedAsync(server, details, (_, _) => UniTask.FromResult(true));

                Assert.That(File.ReadAllBytes(package.ScorePath), Is.EqualTo(_servedChart), "the downloaded bytes are kept");
                var installer = CreateInstaller();
                Assert.That(installer.FindInstalled(server, details.Level.Name), Is.EqualTo(package.RootDirectory));
                Assert.That(installer.StateOf(server, details.Level), Is.EqualTo(SonolusInstallState.NeedsRepair));
                string scoreKey = SongPackageHash.Compute(package.ScorePath);
                var verdict = ChartRankCache.Read(rankKey);
                Assert.That(verdict, Is.Not.Null);
                Assert.That(verdict.Matches(scoreKey, 30), Is.False, "a chart the server did not vouch for is Unranked");

                // Revisiting the page checks the file against the server's hash again and agrees.
                await installer.ObserveRankAsync(server, details.Level, CancellationToken.None);
                Assert.That(ChartRankCache.Read(rankKey).Matches(scoreKey, 30), Is.False);

                SongPackage repaired = await InstallServedAsync(server, details, null, servedChart: repairedChart);
                Assert.That(File.ReadAllBytes(repaired.ScorePath), Is.EqualTo(repairedChart));
                Assert.That(CreateInstaller().StateOf(server, details.Level), Is.EqualTo(SonolusInstallState.Installed));
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

        // A server whose declaration is simply wrong serves the same bytes again: a repair settles it instead of
        // asking for another one forever, and the music that matched is not downloaded again.
        [UnityTest]
        public IEnumerator ARepairThatGetsTheSameBytesAgainStopsAskingForRepair() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var details = ServedLevel(server, out string rankKey);
            try
            {
                SongPackage package = await InstallServedAsync(server, details, (_, _) => UniTask.FromResult(true));
                Assert.That(CreateInstaller().StateOf(server, details.Level), Is.EqualTo(SonolusInstallState.NeedsRepair));

                int asked = 0;
                SongPackage repaired = await InstallServedAsync(server, details, (_, _) =>
                {
                    asked++;
                    return UniTask.FromResult(true);
                }, serveMusic: false);

                Assert.That(asked, Is.Zero, "the bytes were accepted before");
                Assert.That(File.ReadAllBytes(repaired.ScorePath), Is.EqualTo(_servedChart));
                Assert.That(CreateInstaller().StateOf(server, details.Level), Is.EqualTo(SonolusInstallState.Installed));
                Assert.That(ChartRankCache.Read(rankKey).Matches(SongPackageHash.Compute(repaired.ScorePath), 30), Is.False,
                    "a chart the server did not vouch for stays Unranked");
                Assert.That(package, Is.Not.Null);
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

        // The cover is optional: keeping one that does not match is the player's choice, not a broken package.
        [UnityTest]
        public IEnumerator AKeptCoverMismatchDoesNotAskForARepair() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            byte[] chart = _servedChart;
            var details = ServedLevel(server, out string rankKey, withCover: true, chartHash: SonolusLevelInstaller.Sha1Hex(chart));
            byte[] otherCover = (byte[])_servedCover.Clone();
            otherCover[otherCover.Length - 1] ^= 0xFF;
            try
            {
                await InstallServedAsync(server, details, (_, _) => UniTask.FromResult(true), otherCover);
                Assert.That(CreateInstaller().StateOf(server, details.Level), Is.EqualTo(SonolusInstallState.Installed));
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

        // A copy from before the index recorded repairs is hashed once: the verdict is saved, and only the score and
        // music count.
        [UnityTest]
        public IEnumerator TheCheckOfAnOlderCopyIsSavedAndIgnoresItsCover() => UniTask.ToCoroutine(async () =>
        {
            string stage = StagePackage(withCover: true);
            string scoreHash = SonolusLevelInstaller.Sha1Hex(File.ReadAllBytes(Path.Combine(stage, "score.json")));
            string audioHash = SonolusLevelInstaller.Sha1Hex(File.ReadAllBytes(Path.Combine(stage, "audio.ogg")));
            SonolusLevel matching = LegacyLevel("matching", scoreHash, audioHash);
            SonolusLevel broken = LegacyLevel("broken", new string('0', 40), audioHash);
            var installer = CreateInstaller();
            installer.PublishPackage(stage, _server, matching);
            installer.PublishPackage(StagePackage(withCover: true), _server, broken);
            string index = Path.Combine(_indexDirectory, "sonolus-downloads.json");
            var rows = JObject.Parse(File.ReadAllText(index));
            foreach (var row in rows.Properties()) ((JObject)row.Value).Remove("needsRepair");
            File.WriteAllText(index, rows.ToString());

            var legacy = CreateInstaller();
            await legacy.CheckLegacyInstallationAsync(_server, matching, CancellationToken.None);
            await legacy.CheckLegacyInstallationAsync(_server, broken, CancellationToken.None);

            var reloaded = CreateInstaller();
            Assert.That(reloaded.StateOf(_server, matching), Is.EqualTo(SonolusInstallState.Installed), "a cover that is not the declared one is no repair");
            Assert.That(reloaded.StateOf(_server, broken), Is.EqualTo(SonolusInstallState.NeedsRepair));
            var saved = JObject.Parse(File.ReadAllText(index));
            Assert.That(saved.Properties().Select(row => row.Value["needsRepair"]?.Type), Has.All.EqualTo(JTokenType.Boolean),
                "both verdicts are on disk");
        });

        private static SonolusLevel LegacyLevel(string name, string scoreHash, string audioHash) => SonolusLevel.From(new JObject
        {
            ["name"] = name,
            ["version"] = 1,
            ["data"] = new JObject { ["hash"] = scoreHash, ["url"] = "/chart" },
            ["bgm"] = new JObject { ["hash"] = audioHash, ["url"] = "/music" },
            ["cover"] = new JObject { ["hash"] = new string('1', 40), ["url"] = "/cover" }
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

        // P3-8: a declaration that is not a SHA-1 cannot be checked. It counts as none: no mismatch prompt, no
        // repair, and the cover the server pages kept is used instead of being downloaded again.
        [UnityTest]
        public IEnumerator ADeclarationThatIsNotASha1IsNotCheckedAndAsksForNoRepair() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var details = ServedLevel(server, out string rankKey, withCover: true,
                chartHash: "sha256-" + new string('a', 64), coverHash: "cover-v2");
            KeepCover(server, details, _servedCover);
            try
            {
                SongPackage package = await InstallServedAsync(server, details,
                    (_, _) => throw new AssertionException("there is nothing to compare against"));
                Assert.That(CreateInstaller().StateOf(server, details.Level), Is.EqualTo(SonolusInstallState.Installed));
                Assert.That(File.ReadAllBytes(Path.Combine(package.RootDirectory, "jacket.png")), Is.EqualTo(_servedCover),
                    "the kept cover is used; asking the server for it fails this test");
                // review-check: the Ranked check takes it as installing did, so a new and an old copy read the same.
                string scoreKey;
                using (var sha256 = System.Security.Cryptography.SHA256.Create())
                    scoreKey = BitConverter.ToString(sha256.ComputeHash(File.ReadAllBytes(package.ScorePath))).Replace("-", "").ToLowerInvariant();
                Assert.That(await ChartRankLookup.VerifyLocalAsync(package, details.Level), Is.EqualTo(scoreKey));
                // M3-P2-3: a caller that has just worked the key out does not have the file read again.
                using (File.Open(package.ScorePath, FileMode.Open, FileAccess.Read, FileShare.None))
                    Assert.That(await ChartRankLookup.VerifyLocalAsync(package, details.Level, scoreKey), Is.EqualTo(scoreKey));
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

        // P3-9: a repair or an update that cannot get the cover keeps the jacket the copy had rather than none.
        [UnityTest]
        public IEnumerator ARepairThatCannotGetTheCoverKeepsTheJacketItHad() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var details = ServedLevel(server, out string rankKey, withCover: true);
            try
            {
                await InstallServedAsync(server, details, (_, _) => UniTask.FromResult(true), _servedCover);
                Assert.That(CreateInstaller().StateOf(server, details.Level), Is.EqualTo(SonolusInstallState.NeedsRepair));
                if (Directory.Exists(CoverDirectory)) Directory.Delete(CoverDirectory, true);

                SongPackage repaired = await InstallServedAsync(server, details, (_, _) => UniTask.FromResult(true),
                    Encoding.ASCII.GetBytes("<html>not found</html>"));
                Assert.That(File.ReadAllBytes(Path.Combine(repaired.RootDirectory, "jacket.png")), Is.EqualTo(_servedCover));
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

        // P3-9 (review-check): the fallback itself. The jacket is not the cover the level names, so the repair asks
        // for the cover; what comes back is not an image, and the jacket the copy had is kept rather than none.
        [UnityTest]
        public IEnumerator ARepairWhoseCoverDownloadFailsFallsBackToTheJacketItHad() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var details = ServedLevel(server, out string rankKey, withCover: true,
                coverHash: SonolusLevelInstaller.Sha1Hex(new byte[] { 1, 2, 3 }));
            try
            {
                await InstallServedAsync(server, details, (_, _) => UniTask.FromResult(true), _servedCover);
                Assert.That(CreateInstaller().StateOf(server, details.Level), Is.EqualTo(SonolusInstallState.NeedsRepair));
                if (Directory.Exists(CoverDirectory)) Directory.Delete(CoverDirectory, true);

                var requests = new List<string>();
                SongPackage repaired = await InstallServedAsync(server, details, (_, _) => UniTask.FromResult(true),
                    Encoding.ASCII.GetBytes("<html>not found</html>"), requests: requests);
                Assert.That(requests, Does.Contain("/cover"), "a jacket that is not the named cover is not reused as it is");
                Assert.That(File.ReadAllBytes(Path.Combine(repaired.RootDirectory, "jacket.png")), Is.EqualTo(_servedCover));
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

        // P2-4: an update fetches only what changed. A new chart reuses the music and the jacket the copy has (their
        // SHA-1 still matches), even with the cover cache emptied.
        [UnityTest]
        public IEnumerator AnUpdateKeepsTheMusicAndCoverThatDidNotChange() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var first = ServedLevel(server, out string rankKey, withCover: true, chartHash: SonolusLevelInstaller.Sha1Hex(_servedChart));
            byte[] newChart = Encoding.UTF8.GetBytes("{ \"bgmOffset\": 0.5, \"entities\": [] }");
            var update = ServedLevel(server, out _, withCover: true, chartHash: SonolusLevelInstaller.Sha1Hex(newChart),
                name: first.Level.Name, version: 2);
            try
            {
                await InstallServedAsync(server, first, null, _servedCover);
                Assert.That(CreateInstaller().StateOf(server, update.Level), Is.EqualTo(SonolusInstallState.Outdated));
                if (Directory.Exists(CoverDirectory)) Directory.Delete(CoverDirectory, true);

                var requests = new List<string>();
                SongPackage updated = await InstallServedAsync(server, update, null, servedChart: newChart, serveMusic: false,
                    requests: requests);

                Assert.That(requests, Is.EqualTo(new[] { "/chart" }), "only the chart changed");
                Assert.That(File.ReadAllBytes(updated.ScorePath), Is.EqualTo(newChart));
                Assert.That(File.ReadAllBytes(updated.AudioPath), Is.EqualTo(_servedAudio));
                Assert.That(File.ReadAllBytes(Path.Combine(updated.RootDirectory, "jacket.png")), Is.EqualTo(_servedCover));
                Assert.That(CreateInstaller().StateOf(server, update.Level), Is.EqualTo(SonolusInstallState.Installed));
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

        [UnityTest]
        public IEnumerator ACoverOnlyChangeFetchesNeitherChartNorMusic() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var first = ServedLevel(server, out string rankKey, withCover: true, chartHash: SonolusLevelInstaller.Sha1Hex(_servedChart));
            byte[] newCover = (byte[])_servedCover.Clone();
            newCover[newCover.Length - 1] ^= 0xFF;
            var update = ServedLevel(server, out _, withCover: true, chartHash: SonolusLevelInstaller.Sha1Hex(_servedChart),
                coverHash: SonolusLevelInstaller.Sha1Hex(newCover), name: first.Level.Name);
            try
            {
                await InstallServedAsync(server, first, null, _servedCover);
                Assert.That(CreateInstaller().StateOf(server, update.Level), Is.EqualTo(SonolusInstallState.Outdated));

                var requests = new List<string>();
                SongPackage updated = await InstallServedAsync(server, update, null, newCover, serveChart: false, serveMusic: false,
                    requests: requests);

                Assert.That(requests, Is.EqualTo(new[] { "/cover" }));
                Assert.That(File.ReadAllBytes(Path.Combine(updated.RootDirectory, "jacket.png")), Is.EqualTo(newCover));
                Assert.That(File.ReadAllBytes(updated.ScorePath), Is.EqualTo(_servedChart));
                Assert.That(ChartRankCache.Read(rankKey).Matches(SongPackageHash.Compute(updated.ScorePath), 30), Is.True,
                    "a reused chart that matches its SHA-1 stays Ranked");
            }
            finally
            {
                ForgetRank(rankKey);
            }
        });

        // Without a SHA-1, a new version says nothing about whether the music is the same: it is fetched again.
        [UnityTest]
        public IEnumerator AnUpdateDoesNotReuseMusicNoSha1Vouches() => UniTask.ToCoroutine(async () =>
        {
            var server = SonolusServerAddress.Parse("sonolus.sbuga.com");
            var first = ServedLevel(server, out string rankKey, chartHash: SonolusLevelInstaller.Sha1Hex(_servedChart), declareMusic: false);
            var update = ServedLevel(server, out _, chartHash: SonolusLevelInstaller.Sha1Hex(_servedChart), name: first.Level.Name,
                version: 2, declareMusic: false);
            try
            {
                await InstallServedAsync(server, first, null);
                Assert.That(CreateInstaller().StateOf(server, update.Level), Is.EqualTo(SonolusInstallState.Outdated));

                var requests = new List<string>();
                await InstallServedAsync(server, update, null, requests: requests);
                Assert.That(requests, Is.EqualTo(new[] { "/music" }), "the chart's SHA-1 vouches for it, nothing does for the music");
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

        private static SonolusLevelDetails ServedLevel(SonolusServerAddress server, out string rankKey, bool withCover = false,
            string chartHash = DECLARED_CHART_HASH, string coverHash = null, string name = null, int version = 1,
            bool declareMusic = true)
        {
            name ??= "mismatch-" + Guid.NewGuid().ToString("N");
            rankKey = ChartRankCache.SonolusKey(server, name);
            return SonolusLevelDetails.From(new JObject
            {
                ["item"] = new JObject
                {
                    ["name"] = name,
                    ["version"] = version,
                    ["rating"] = 30,
                    ["engine"] = new JObject { ["name"] = SonolusLevelInstaller.SUPPORTED_ENGINE },
                    ["data"] = new JObject { ["hash"] = chartHash, ["url"] = "/chart" },
                    ["bgm"] = declareMusic
                        ? new JObject { ["hash"] = SonolusLevelInstaller.Sha1Hex(_servedAudio), ["url"] = "/music" }
                        : new JObject { ["url"] = "/music" },
                    ["cover"] = withCover ? new JObject { ["hash"] = coverHash ?? SonolusLevelInstaller.Sha1Hex(_servedCover), ["url"] = "/cover" } : null
                }
            });
        }

        // Runs a real install against local files standing in for the server's chart and music.
        private async UniTask<SongPackage> InstallServedAsync(SonolusServerAddress server, SonolusLevelDetails details,
            SonolusHashMismatchPrompt prompt, byte[] servedCover = null, byte[] servedChart = null, bool serveMusic = true,
            bool serveChart = true, List<string> requests = null)
        {
            string served = Directory.CreateDirectory(Path.Combine(_root, "served")).FullName;
            string chart = Path.Combine(served, "chart");
            string music = Path.Combine(served, "music");
            File.WriteAllBytes(chart, servedChart ?? _servedChart);
            File.WriteAllBytes(music, _servedAudio);
            string cover = Path.Combine(served, "cover");
            File.WriteAllBytes(cover, servedCover ?? Array.Empty<byte>());
            var previous = SonolusClient.CaptureResponder;
            try
            {
                SonolusClient.CaptureResponder = url =>
                {
                    requests?.Add(url.Substring(url.LastIndexOf('/')));
                    return new Uri(url.EndsWith("/chart", StringComparison.Ordinal) && serveChart ? chart
                        : url.EndsWith("/music", StringComparison.Ordinal) && serveMusic ? music
                        : url.EndsWith("/cover", StringComparison.Ordinal) && servedCover != null ? cover
                        : throw new AssertionException("unexpected request " + url)).AbsoluteUri;
                };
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

        private static SonolusLevel Level(string bgmHash = "music", string coverHash = "cover", string name = "level") =>
            SonolusLevel.From(LevelJson(bgmHash, coverHash, name));

        private static JObject LevelJson(string bgmHash = "music", string coverHash = "cover", string name = "level") => new JObject
        {
            ["name"] = name,
            ["version"] = 1,
            ["data"] = new JObject { ["hash"] = "chart", ["url"] = "/chart" },
            ["bgm"] = new JObject { ["hash"] = bgmHash, ["url"] = "/music" },
            ["cover"] = coverHash == null ? null : new JObject { ["hash"] = coverHash, ["url"] = "/cover" }
        };
    }
}
