using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Storage;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenSekai.Charts;
using OpenSekai.Charts.Serialization;
using OpenSekai.Infrastructure.Charts;
using UnityEngine;
using OpenSekai.Shared.Packages;

namespace OpenSekai.Infrastructure.Packages
{
	public sealed class SongPackageManager
    {
        private static SongPackageManager _shared;
        public static SongPackageManager Shared => _shared ?? (_shared = new SongPackageManager(SongPackageStorage.RootDirectory));
        public string RootDirectory { get; }
        private readonly string _temporaryDirectory;
        private readonly SongLibraryCache _cache;
        private static readonly StringComparison _pathComparison = Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        public SongPackageManager(string rootDirectory, string _temporaryDirectory = null)
        {
            RootDirectory = Path.GetFullPath(rootDirectory);
            this._temporaryDirectory = _temporaryDirectory ?? Path.Combine(Application.temporaryCachePath, "CustomMusicScoreManager");
            _cache = new SongLibraryCache(RootDirectory);
        }
		private const string EXPORT_DIRECTORY_NAME = "Exports";


		private readonly HashSet<string> _audioExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{
			".ogg",
			".mp3",
			".wav"
		};

		private readonly HashSet<string> _scoreExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{
			".json",
			".txt",
			".sus",
			".gz"
		};

		/// <summary>
		/// The library as cached, newest first. The first call of a launch reads the saved snapshot
		/// (or scans the folders once when there is none); after that it never touches the disk.
		/// </summary>
		public IReadOnlyList<SongPackageItem> LoadItems()
		{
			SongPackageStorage.RejectReparsePoint(RootDirectory);
			Directory.CreateDirectory(RootDirectory);
			return LearnSameCharts(_cache.Items());
		}

		private IReadOnlyList<SongPackageItem> _learnedFrom;

		/// <summary>
		/// Lets the installed Sbuga and sekai.best copies tell which score keys are one chart (SameChart), once for each
		/// new list: the plays recorded before chart keys find their chart through them. Only the app's own library.
		/// </summary>
		private IReadOnlyList<SongPackageItem> LearnSameCharts(IReadOnlyList<SongPackageItem> items)
		{
			if (ReferenceEquals(this, _shared) && !ReferenceEquals(items, _learnedFrom) && Cysharp.Threading.Tasks.PlayerLoopHelper.IsMainThread)
			{
				_learnedFrom = items;
				SameChart.LearnInstalled(items);
			}
			return items;
		}

		/// <summary>Walks every package folder again and replaces the cache: the refresh button's resync.</summary>
		/// <param name="keepLoudness">
		/// Keep each song's measured loudness while its audio file is unchanged; otherwise every song is measured again.
		/// </param>
		public IReadOnlyList<SongPackageItem> RescanItems(bool keepLoudness = false)
		{
			SongPackageStorage.RejectReparsePoint(RootDirectory);
			Directory.CreateDirectory(RootDirectory);
			_cache.Rescan(keepLoudness);
			return LearnSameCharts(_cache.Items());
		}

		/// <summary>Cached packages whose audio still needs its loudness measured, newest first.</summary>
		public IReadOnlyList<SongPackageItem> ItemsWithoutLoudness() => _cache.Unmeasured();

		/// <summary>
		/// Records a package's measured loudness (null: silent or unreadable, so not measured again).
		/// Held in memory until <see cref="SaveLoudness"/>; false when the package changed meanwhile.
		/// </summary>
		public bool SetLoudness(SongPackageItem item, float? lufs) => _cache.SetLoudness(item, lufs);

		public void SaveLoudness() => _cache.Flush();

		/// <summary>The cached package in this folder, or null. Never loads, scans or writes.</summary>
		public SongPackageItem FindCachedItem(string directory) => _cache.Find(directory);

		/// <summary>
		/// The package's score key: the cached one when this library holds it, otherwise computed
		/// from its files without storing anything (a package played from outside the library).
		/// </summary>
		public string ScoreKeyOf(SongPackage entry)
		{
			if (entry == null)
			{
				return string.Empty;
			}

			SongPackageItem cached = _cache.Find(entry.RootDirectory);
			return !string.IsNullOrEmpty(cached?.ScoreKey)
				? cached.ScoreKey
				: SongPackageHash.Compute(entry.ScorePath);
		}

		/// <summary>Puts the package as now written on disk into the cache and returns it.</summary>
		private SongPackage Track(SongPackage entry)
		{
			if (entry != null)
			{
				_cache.Track(entry.RootDirectory);
			}
			return entry;
		}

		public SongPackage CreateNewEntry()
		{
			Directory.CreateDirectory(RootDirectory);
			SongPackageManifest manifest = new SongPackageManifest
			{
				id = SongPackageStorage.GenerateShortId(),
				importedAtUtc = DateTimeOffset.UtcNow,
				title = L.T("未命名"),
				scoreTitle = L.T("未命名谱面"),
				userName = Environment.UserName,
				composer = string.Empty,
				lyricist = string.Empty,
				arranger = string.Empty,
				singer = string.Empty,
				collaborationLabel = string.Empty,
				audioFileName = "audio.ogg",
				jacketFileName = "jacket.png",
				scoreFileName = "score.json",
				videoFileName = string.Empty,
				fillerSec = 0f,
				secForMusicScoreMaker = 120,
				previewStartTimeSec = 0f,
				musicDifficultyType = "master",
				playLevel = 1
			};
			manifest.Normalize();

			string directory = NewPackageDirectory(manifest);
			Directory.CreateDirectory(directory);
			WriteManifest(directory, manifest);
			WriteDefaultScore(directory, manifest);
			return Track(SongPackageStorage.LoadEntry(directory));
		}

		public SongPackage DuplicateEntry(SongPackage source)
		{
			if (source == null || !Directory.Exists(source.RootDirectory))
			{
				return null;
			}

			SongPackageManifest manifest = CloneManifest(source.Manifest);
			manifest.id = SongPackageStorage.GenerateShortId();
			manifest.importedAtUtc = DateTimeOffset.UtcNow;
			// L10N: The title a copied chart takes; {0} is the original's title.
			manifest.scoreTitle = string.IsNullOrWhiteSpace(manifest.scoreTitle) ? L.T("副本") : L.T("{0} 副本", manifest.scoreTitle);
			manifest.Normalize();

			var planned = new SongPackage(NewPackageDirectory(manifest), manifest);
			return PublishFolder(source.RootDirectory, planned, Guid.NewGuid());
		}

		public void DeleteEntry(SongPackage entry)
		{
			if (entry == null || string.IsNullOrEmpty(entry.RootDirectory) || !Directory.Exists(entry.RootDirectory))
			{
				return;
			}

			string target = RequirePackageDirectory(entry.RootDirectory);
			Directory.Delete(target, true);
			_cache.Untrack(target);
		}

		public SongPackage ImportFolder(string sourceDirectory)
		{
			SongPackage planned = PlanFolderImport(sourceDirectory);
			return planned == null ? null : PublishFolder(sourceDirectory, planned, Guid.NewGuid());
		}

		internal SongPackage PlanFolderImport(string sourceDirectory)
		{
			if (string.IsNullOrEmpty(sourceDirectory) || !Directory.Exists(sourceDirectory))
			{
				return null;
			}

			SongPackageStorage.RejectReparsePoint(sourceDirectory);
			string manifestPath = Path.Combine(sourceDirectory, SongPackageStorage.MANIFEST_FILE_NAME);
			SongPackageStorage.RejectReparsePoint(manifestPath);
			if (!File.Exists(manifestPath)) return null;
			SongPackageManifest manifest = ReadImportManifest(manifestPath);
			manifest.importedAtUtc = DateTimeOffset.UtcNow;
			return new SongPackage(NewPackageDirectory(manifest), manifest);
		}

		internal SongPackage PublishFolder(string sourceDirectory, SongPackage planned, Guid operation, Action<string> finishCopy = null)
		{
			SongPackageStorage.ValidateManifestPaths(planned.Manifest);
			if (PathsEqual(sourceDirectory, RootDirectory) || IsPathInsideDirectory(sourceDirectory, RootDirectory))
				throw new InvalidDataException(L.T("不能将曲库目录或它的上级目录作为曲包导入。"));

			string destination = RequirePackageDirectory(planned.RootDirectory);
			string staging = ImportStagingPath(operation);
			try
			{
				CopyDirectory(sourceDirectory, staging);
				WriteManifest(staging, planned.Manifest);
				Directory.CreateDirectory(RootDirectory);
				finishCopy?.Invoke(staging);
				Directory.Move(staging, destination);
				return Track(planned);
			}
			finally
			{
				if (Directory.Exists(staging)) Directory.Delete(staging, true);
			}
		}

		private static SongPackageManifest ReadImportManifest(string path)
		{
			var manifest = JsonConvert.DeserializeObject<SongPackageManifest>(File.ReadAllText(path));
			if (manifest == null) throw new InvalidDataException(L.T("曲包清单无效。"));
			manifest.Normalize();
			SongPackageStorage.ValidateManifestPaths(manifest);
			return manifest;
		}

		public SongPackage ImportZip(string zipPath)
		{
			if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath))
			{
				return null;
			}

			string tempRoot = CreateTemporaryPath("OpenSekaiCustomScore_");
			Directory.CreateDirectory(tempRoot);
			try
			{
				SafeZipExtractor.Extract(zipPath, tempRoot);
				string entryRoot = FindEntryRoot(tempRoot);
				return ImportFolder(entryRoot);
			}
			finally
			{
				if (Directory.Exists(tempRoot))
				{
					Directory.Delete(tempRoot, true);
				}
			}
		}

        /// <summary>
        /// <see cref="ImportZip"/> with the unpacking on a worker thread. Call on Unity's main thread, where the
        /// package is then read and published.
        /// </summary>
        /// <param name="beforePublish">Awaited once the archive is unpacked, before the main thread takes over.</param>
        public async Task<SongPackage> ImportZipAsync(string zipPath, Func<UniTask> beforePublish = null, CancellationToken token = default)
        {
            if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath)) return null;
            string tempRoot = CreateTemporaryPath("OpenSekaiCustomScore_");
            Directory.CreateDirectory(tempRoot);
            try
            {
                // Android's StatFs query uses JNI. Capture it on Unity's thread before Task.Run.
                long? availableBytes = SafeZipExtractor.GetAvailableBytes(tempRoot);
                await Task.Run(() => SafeZipExtractor.Extract(zipPath, tempRoot, _ => token.ThrowIfCancellationRequested(), availableBytes), token);
                token.ThrowIfCancellationRequested();
                if (beforePublish != null) await beforePublish();
                return ImportFolder(FindEntryRoot(tempRoot));
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }

        /// <summary>Call on Unity's main thread. Extraction reports progress on a worker thread;
        /// callbacks that access Unity objects must dispatch to the main thread. Publication resumes on Unity's context.</summary>
        public Task<SongPackage> ImportDownloadedZipAsync(string zipPath, string downloadId, Action<float> progress = null,
            SongPackageSource source = null) =>
            // A deterministic receipt allows a completed download to be acknowledged after a process restart.
            ImportReceiptZipAsync(zipPath, "server-" + long.Parse(downloadId).ToString(), progress, source);

        private async Task<SongPackage> ImportReceiptZipAsync(string zipPath, string receipt, Action<float> progress,
            SongPackageSource source)
        {
            string installed = RequirePackageDirectory(Path.Combine(RootDirectory, receipt));
            if (File.Exists(Path.Combine(installed, SongPackageStorage.MANIFEST_FILE_NAME)))
            {
                var existing = SongPackageStorage.LoadEntry(installed) ?? throw new InvalidDataException(L.T("已安装曲包的清单无效。"));
                source?.WriteWeb(installed);
                return Track(existing);
            }
            string staging = ImportStagingPath(Guid.NewGuid());
            try
            {
                SongPackage prepared = await PrepareZipAsync(zipPath, staging, progress, source);
                RequirePackageDirectory(installed);
                Directory.CreateDirectory(RootDirectory);
                Directory.Move(prepared.RootDirectory, installed);
                return Track(new SongPackage(installed, prepared.Manifest));
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }

        // Unpacks and checks a downloaded package in staging, ready to be moved into the library.
        private async Task<SongPackage> PrepareZipAsync(string zipPath, string staging, Action<float> progress, SongPackageSource source)
        {
            // Android's StatFs query uses JNI. Capture it on Unity's thread before Task.Run.
            long? availableBytes = SafeZipExtractor.GetAvailableBytes(staging);
            var prepared = await Task.Run(() =>
            {
                SafeZipExtractor.Extract(zipPath, staging, progress, availableBytes);
                string folder = FindEntryRoot(staging);
                if (folder == null) throw new InvalidDataException(L.T("曲包缺少 manifest.json。"));
                var manifest = ReadImportManifest(Path.Combine(folder, SongPackageStorage.MANIFEST_FILE_NAME));
                var entry = new SongPackage(folder, manifest);
                string score = entry.ScorePath;
                if (!File.Exists(score)) throw new InvalidDataException(L.T("曲包缺少谱面文件。"));
                bool native = RuntimeChartLoader.IsNextRushChart(entry);
                bool needsSusConversion = !native && !Path.GetExtension(score).Equals(".json", StringComparison.OrdinalIgnoreCase);
                if (native) NextRushChartLoader.ReadFile(score);
                else if (!needsSusConversion && ChartFileReader.Read(entry) == null) throw new InvalidDataException(L.T("谱面内容无效。"));
                manifest.importedAtUtc = DateTimeOffset.UtcNow;
                WriteManifest(folder, manifest);
                source?.WriteWeb(folder);
                return (entry, needsSusConversion);
            });
            // SUS conversion loads the game's resource configuration and must stay on Unity's thread.
            if (prepared.needsSusConversion) ChartFileReader.Read(prepared.entry);
            return prepared.entry;
        }
		public string ExportZip(SongPackage entry, string destinationPath = null)
		{
			if (entry == null || !Directory.Exists(entry.RootDirectory))
			{
				return null;
			}

			SongPackageStorage.ValidateManifestPaths(entry.Manifest);
			if (string.IsNullOrEmpty(destinationPath))
			{
				string safeTitle = SanitizeFileName(entry.Manifest.scoreTitle);
				if (string.IsNullOrEmpty(safeTitle))
				{
					safeTitle = L.T("未命名");
				}
				destinationPath = GetDefaultExportPath(safeTitle + "_" + entry.Manifest.id + ".zip");
			}

			if (PathsEqual(entry.RootDirectory, destinationPath) || IsPathInsideDirectory(entry.RootDirectory, destinationPath))
				throw new InvalidDataException(L.T("导出文件不能位于曲包目录内。"));
			SongPackageStorage.RejectReparsePoint(destinationPath);
			WalkPackageTree(entry.RootDirectory, null);
			string directory = Path.GetDirectoryName(destinationPath);
			if (!string.IsNullOrEmpty(directory))
			{
				Directory.CreateDirectory(directory);
			}
			if (File.Exists(destinationPath))
			{
				File.Delete(destinationPath);
			}

			string privateSource = Path.Combine(entry.RootDirectory, SongPackageSource.WEB_FILE_NAME);
			using var archive = ZipFile.Open(destinationPath, ZipArchiveMode.Create);
			WalkPackageTree(entry.RootDirectory, item =>
			{
				if (item is FileInfo && PathsEqual(item.FullName, privateSource)) return;
				string name = GetRelativePath(entry.RootDirectory, item.FullName).Replace(Path.DirectorySeparatorChar, '/');
				if (item is DirectoryInfo directoryInfo)
				{
					if (!directoryInfo.EnumerateFileSystemInfos().Any()) archive.CreateEntry(name + "/");
				}
				else archive.CreateEntryFromFile(item.FullName, name, System.IO.Compression.CompressionLevel.Optimal);
			});
			return destinationPath;
		}

		internal string GetDefaultExportPath(string fileName)
		{
			SongPackageStorage.ValidatePathComponent(fileName, nameof(fileName));
			string exportDirectory = RequirePackageDirectory(Path.Combine(RootDirectory, EXPORT_DIRECTORY_NAME));
			return Path.Combine(exportDirectory, fileName);
		}

		public SongPackage SaveManifest(SongPackage entry, SongPackageManifest manifest)
		{
			if (entry == null || manifest == null)
			{
				return entry;
			}

			manifest.Normalize();
			SongPackageStorage.ValidateManifestPaths(manifest);
			manifest.importedAtUtc = entry.Manifest.importedAtUtc ?? manifest.importedAtUtc ?? DateTimeOffset.UtcNow;
			string directory = ResolveManifestSaveDirectory(entry, manifest);
			WriteManifest(directory, manifest);
			SongPackage saved = SongPackageStorage.LoadEntry(directory);
			if (!PathsEqual(Path.GetFullPath(entry.RootDirectory), Path.GetFullPath(directory)))
			{
				// The title changed the folder name: the old folder is gone. The move keeps every file's
				// stamp, so the new folder reuses the old one's score key and loudness.
				if (saved != null)
				{
					_cache.Track(saved.RootDirectory, movedFrom: entry.RootDirectory);
				}
				_cache.Untrack(entry.RootDirectory);
				return saved;
			}
			return Track(saved);
		}

		public SongPackage ReplaceAudioFile(SongPackage entry, string sourcePath)
		{
			return ReplaceEntryFile(
				entry,
				sourcePath,
				"audio",
				_audioExtensions,
				manifest => manifest.audioFileName,
				(manifest, fileName) => manifest.audioFileName = fileName);
		}

		public SongPackage ReplaceScoreFile(SongPackage entry, string sourcePath)
		{
			if (entry == null || string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
			{
				return entry;
			}

			RequirePackageDirectory(entry.RootDirectory);
			SongPackageStorage.ValidateManifestPaths(entry.Manifest);
            if (NextRushChartLoader.IsNativeFileName(sourcePath))
                return ReplaceNativeScoreFile(entry, sourcePath);

			string extension = Path.GetExtension(sourcePath);
			if (string.IsNullOrEmpty(extension) || !_scoreExtensions.Contains(extension))
			{
				throw new InvalidOperationException(L.T("不支持的谱面文件扩展名：{0}", extension));
			}

			Directory.CreateDirectory(entry.RootDirectory);
			SongPackageManifest manifest = CloneManifest(entry.Manifest);
			string destinationPath = Path.Combine(entry.RootDirectory, "score.json");
			SongPackageStorage.RejectReparsePoint(destinationPath);
			var data = ChartFileReader.ReadFile(sourcePath, entry.MusicId);
			if (data == null) throw new InvalidDataException(L.T("无法读取谱面文件。"));
			string previous = manifest.scoreFileName;
			manifest.scoreFileName = "score.json";
			manifest.chartFormat = null;
			PublishEntryFile(entry, destinationPath, manifest, temporary =>
			{
				if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
					File.Copy(sourcePath, temporary);
				else
					File.WriteAllText(temporary, ChartJson.Write(data));
			});
			DeleteExistingScoreFiles(entry.RootDirectory, previous, destinationPath);
			return Track(SongPackageStorage.LoadEntry(entry.RootDirectory));
		}

		private SongPackage ReplaceNativeScoreFile(SongPackage entry, string sourcePath)
		{
			NextRushChartLoader.ReadFile(sourcePath);
			string name = sourcePath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
				? "score.next-rush.json.gz" : "score.next-rush.json";
			string destination = Path.Combine(entry.RootDirectory, name);
			var manifest = CloneManifest(entry.Manifest);
			string previous = manifest.scoreFileName;
			manifest.scoreFileName = name;
			manifest.chartFormat = NextRushChartLoader.FORMAT;
			PublishEntryFile(entry, destination, manifest, temporary => File.Copy(sourcePath, temporary));
			DeleteExistingScoreFiles(entry.RootDirectory, previous, destination);
			return Track(SongPackageStorage.LoadEntry(entry.RootDirectory));
		}

		private void WriteDefaultScore(string directory, SongPackageManifest manifest)
		{
			ChartDocument data = new ChartDocument();
			data.MusicScoreEventDataList.Add(new ChartEvent { id = 1, eventType = ChartEventType.BPM, ticks = 0L, changeValue = 120f });
			data.MusicScoreEventDataList.Add(new ChartEvent { id = 2, eventType = ChartEventType.TimeSignature, ticks = 0L, changeValue = "4/4" });
			data.MusicScoreEventDataList.Add(new ChartEvent { id = 3, eventType = ChartEventType.HighSpeed, ticks = 0L, changeValue = 1f });
			data.MusicScoreEventDataList.Add(new ChartEvent { id = 4, eventType = ChartEventType.SeVolume, ticks = 0L, changeValue = 1f });
			string path = Path.Combine(directory, manifest.scoreFileName);
			File.WriteAllText(path, ChartJson.Write(data));
		}

		private void WriteManifest(string directory, SongPackageManifest manifest)
		{
			SongPackageStorage.ValidateManifestPaths(manifest);
			manifest.importedAtUtc ??= DateTimeOffset.UtcNow;
			Directory.CreateDirectory(directory);
			string json = JsonConvert.SerializeObject(manifest, Formatting.Indented);
			string path = Path.Combine(directory, SongPackageStorage.MANIFEST_FILE_NAME);
			SongPackageStorage.RejectReparsePoint(path);
			AtomicFile.WriteAllText(path, json);
		}

		private string ResolveManifestSaveDirectory(SongPackage entry, SongPackageManifest manifest)
		{
			string currentDirectory = RequirePackageDirectory(entry.RootDirectory);
			if (!Directory.Exists(currentDirectory))
			{
				return currentDirectory;
			}

			string desiredDirectory = RequirePackageDirectory(Path.Combine(RootDirectory, SongPackageStorage.CreateFolderName(manifest)));
			if (PathsEqual(currentDirectory, desiredDirectory))
			{
				return currentDirectory;
			}

			string destination = RequirePackageDirectory(GetUniqueDirectory(desiredDirectory));
			Directory.Move(currentDirectory, destination);
			return destination;
		}

		private SongPackage ReplaceEntryFile(
			SongPackage entry,
			string sourcePath,
			string fixedBaseName,
			HashSet<string> allowedExtensions,
			Func<SongPackageManifest, string> getCurrentFileName,
			Action<SongPackageManifest, string> setFileName,
			Action<string, string, string> writeFile = null)
		{
			if (entry == null || string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
			{
				return entry;
			}

			RequirePackageDirectory(entry.RootDirectory);
			SongPackageStorage.ValidateManifestPaths(entry.Manifest);
			string extension = ResolveSupportedExtension(sourcePath, allowedExtensions);
			if (string.IsNullOrEmpty(extension) || !allowedExtensions.Contains(extension))
			{
				throw new InvalidOperationException(L.T("不支持的文件扩展名：{0}", extension));
			}

			Directory.CreateDirectory(entry.RootDirectory);
			SongPackageManifest manifest = CloneManifest(entry.Manifest);
			string fileName = fixedBaseName + extension.ToLowerInvariant();
			string destinationPath = Path.Combine(entry.RootDirectory, fileName);
			SongPackageStorage.RejectReparsePoint(destinationPath);
			string previous = getCurrentFileName(manifest);
			setFileName(manifest, fileName);
			manifest.Normalize();
			PublishEntryFile(entry, destinationPath, manifest, temporary =>
			{
				if (writeFile != null) writeFile(sourcePath, temporary, extension);
				else File.Copy(sourcePath, temporary);
			});
			DeleteExistingEntrySlotFiles(entry.RootDirectory, fixedBaseName, allowedExtensions, previous, destinationPath);
			return Track(SongPackageStorage.LoadEntry(entry.RootDirectory));
		}

		private void PublishEntryFile(SongPackage entry, string destination, SongPackageManifest manifest, Action<string> stage)
		{
			SongPackageStorage.RejectReparsePoint(destination);
			string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
			string backup = temporary + ".bak";
			try
			{
				stage(temporary);
				bool replacing = File.Exists(destination);
				if (replacing) File.Replace(temporary, destination, backup);
				else File.Move(temporary, destination);
				try
				{
					WriteManifest(entry.RootDirectory, manifest);
				}
				catch
				{
					if (replacing) File.Replace(backup, destination, null);
					else File.Delete(destination);
					throw;
				}
				if (replacing) File.Delete(backup);
			}
			finally
			{
				File.Delete(temporary);
			}
		}

		private string ResolveSupportedExtension(string path, HashSet<string> allowedExtensions)
		{
			string extension = Path.GetExtension(path);
			if (!string.IsNullOrEmpty(extension) && allowedExtensions.Contains(extension))
			{
				return extension;
			}

			string detectedExtension = DetectExtensionFromHeader(path);
			return !string.IsNullOrEmpty(detectedExtension) ? detectedExtension : extension;
		}

		private string DetectExtensionFromHeader(string path)
		{
			if (string.IsNullOrEmpty(path) || !File.Exists(path))
			{
				return string.Empty;
			}

			byte[] header = new byte[12];
			int readCount;
			using (FileStream stream = File.OpenRead(path))
			{
				readCount = stream.Read(header, 0, header.Length);
			}

			if (readCount >= 8
				&& header[0] == 0x89
				&& header[1] == 0x50
				&& header[2] == 0x4E
				&& header[3] == 0x47
				&& header[4] == 0x0D
				&& header[5] == 0x0A
				&& header[6] == 0x1A
				&& header[7] == 0x0A)
			{
				return ".png";
			}

			if (readCount >= 2 && header[0] == 0xFF && header[1] == 0xD8)
			{
				return ".jpg";
			}

			if (readCount >= 4 && header[0] == 0x4F && header[1] == 0x67 && header[2] == 0x67 && header[3] == 0x53)
			{
				return ".ogg";
			}

			if (readCount >= 12
				&& header[0] == 0x52
				&& header[1] == 0x49
				&& header[2] == 0x46
				&& header[3] == 0x46
				&& header[8] == 0x57
				&& header[9] == 0x41
				&& header[10] == 0x56
				&& header[11] == 0x45)
			{
				return ".wav";
			}

			if (readCount >= 3 && header[0] == 0x49 && header[1] == 0x44 && header[2] == 0x33)
			{
				return ".mp3";
			}

			if (readCount >= 2 && header[0] == 0xFF && (header[1] & 0xE0) == 0xE0)
			{
				return ".mp3";
			}

			return string.Empty;
		}

		private void DeleteExistingEntrySlotFiles(
			string rootDirectory,
			string fixedBaseName,
			HashSet<string> allowedExtensions,
			string currentFileName, string keepPath)
		{
			HashSet<string> deletePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (!string.IsNullOrWhiteSpace(currentFileName))
			{
				string fileName = Path.GetFileName(currentFileName);
				if (!string.IsNullOrEmpty(fileName))
				{
					string extension = Path.GetExtension(fileName);
					if (allowedExtensions.Contains(extension))
					{
						deletePaths.Add(Path.Combine(rootDirectory, fileName));
					}
				}
			}

			foreach (string extension in allowedExtensions)
			{
				deletePaths.Add(Path.Combine(rootDirectory, fixedBaseName + extension.ToLowerInvariant()));
			}

			foreach (string path in Directory.GetFiles(rootDirectory))
			{
				if (allowedExtensions.Contains(Path.GetExtension(path)))
				{
					deletePaths.Add(path);
				}
			}

			deletePaths.Remove(keepPath);
			foreach (string path in deletePaths)
			{
				if (File.Exists(path))
				{
					File.Delete(path);
				}
			}
		}

		private void DeleteExistingScoreFiles(string rootDirectory, string currentFileName, string keepPath)
		{
			HashSet<string> deletePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				Path.Combine(rootDirectory, "score.json"),
				Path.Combine(rootDirectory, "score.txt"),
				Path.Combine(rootDirectory, "score.sus")
			};

			if (!string.IsNullOrWhiteSpace(currentFileName))
			{
				string fileName = Path.GetFileName(currentFileName);
				if (!string.IsNullOrEmpty(fileName) && !string.Equals(fileName, SongPackageStorage.MANIFEST_FILE_NAME, StringComparison.OrdinalIgnoreCase))
				{
					string extension = Path.GetExtension(fileName);
					if (_scoreExtensions.Contains(extension))
					{
						deletePaths.Add(Path.Combine(rootDirectory, fileName));
					}
				}
			}

			foreach (string path in Directory.GetFiles(rootDirectory, "score.*"))
			{
				if (_scoreExtensions.Contains(Path.GetExtension(path)))
				{
					deletePaths.Add(path);
				}
			}

			deletePaths.Remove(keepPath);
			foreach (string path in deletePaths)
			{
				if (File.Exists(path))
				{
					File.Delete(path);
				}
			}
		}

		private SongPackageManifest CloneManifest(SongPackageManifest source)
		{
			if (source == null)
			{
				return new SongPackageManifest();
			}

			return JsonConvert.DeserializeObject<SongPackageManifest>(
				JsonConvert.SerializeObject(source)) ?? new SongPackageManifest();
		}

		private string FindEntryRoot(string root)
		{
			if (File.Exists(Path.Combine(root, SongPackageStorage.MANIFEST_FILE_NAME)))
			{
				return root;
			}

			foreach (string directory in Directory.GetDirectories(root))
			{
				string result = FindEntryRoot(directory);
				if (!string.IsNullOrEmpty(result))
				{
					return result;
				}
			}
			return null;
		}

		private void CopyDirectory(string source, string destination)
		{
			Directory.CreateDirectory(destination);
			WalkPackageTree(source, item =>
			{
				string target = Path.Combine(destination, GetRelativePath(source, item.FullName));
				if (item is DirectoryInfo) Directory.CreateDirectory(target);
				else File.Copy(item.FullName, target);
			});
		}

		private static void WalkPackageTree(string root, Action<FileSystemInfo> visit)
		{
			SongPackageStorage.RejectReparsePoint(root);
			var pending = new Stack<DirectoryInfo>();
			pending.Push(new DirectoryInfo(root));
			while (pending.Count > 0)
			{
				foreach (FileSystemInfo item in pending.Pop().EnumerateFileSystemInfos())
				{
					if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
						throw new InvalidDataException(L.T("曲包不支持符号链接或目录联接。"));
					visit?.Invoke(item);
					if (item is DirectoryInfo directory) pending.Push(directory);
				}
			}
		}

		private string NewPackageDirectory(SongPackageManifest manifest)
		{
			string preferred = RequirePackageDirectory(Path.Combine(RootDirectory, SongPackageStorage.CreateFolderName(manifest)));
			return RequirePackageDirectory(GetUniqueDirectory(preferred));
		}

		internal string RequirePackageDirectory(string path)
		{
			string fullPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			string parent = Path.GetDirectoryName(fullPath);
			if (parent == null || !PathsEqual(parent, RootDirectory))
				throw new InvalidOperationException(L.T("曲包目录必须位于曲库根目录下。"));
			SongPackageStorage.RejectReparsePoint(RootDirectory);
			SongPackageStorage.RejectReparsePoint(fullPath);
			return fullPath;
		}

		internal string ImportStagingPath(Guid operation) => Path.Combine(
			Path.GetDirectoryName(RootDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
			".chart-import-" + operation.ToString("N"));

		internal void RefreshCachedDirectory(string directory) => _cache.Track(RequirePackageDirectory(directory), requirePersistence: true);

		internal static void DeleteOwnedTree(string path)
		{
			if (!Directory.Exists(path)) return;
			WalkPackageTree(path, null);
			Directory.Delete(path, true);
		}

		private string GetRelativePath(string root, string path)
		{
			string normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			string normalizedPath = Path.GetFullPath(path);
			if (normalizedPath.Length <= normalizedRoot.Length)
			{
				return string.Empty;
			}

			return normalizedPath.Substring(normalizedRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
		}

		private string GetUniqueDirectory(string directory)
		{
			if (!Directory.Exists(directory))
			{
				return directory;
			}

			for (int i = 2; i < 1000; i++)
			{
				string candidate = directory + "_" + i;
				if (!Directory.Exists(candidate))
				{
					return candidate;
				}
			}

			return directory + "_" + Guid.NewGuid().ToString("N");
		}

		internal bool PathsEqual(string left, string right)
		{
			string normalizedLeft = Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			string normalizedRight = Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			return string.Equals(normalizedLeft, normalizedRight, _pathComparison);
		}

		private bool IsPathInsideDirectory(string directory, string path)
		{
			string normalizedDirectory = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
			string normalizedPath = Path.GetFullPath(path);
			return normalizedPath.StartsWith(normalizedDirectory, _pathComparison);
		}

		private string CreateTemporaryPath(string prefix, string extension = null)
		{
			string tempDirectory = _temporaryDirectory;
			Directory.CreateDirectory(tempDirectory);
			return Path.Combine(tempDirectory, prefix + Guid.NewGuid().ToString("N") + (extension ?? string.Empty));
		}

		private string SanitizeFileName(string value)
		{
			if (string.IsNullOrWhiteSpace(value))
			{
				return string.Empty;
			}

			char[] chars = value.Trim().Select(c => SongPackageStorage.IsInvalidFileNameChar(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray();
			return new string(chars).Trim('_');
		}
	}
}
