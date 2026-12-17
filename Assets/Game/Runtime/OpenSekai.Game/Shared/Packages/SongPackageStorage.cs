using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CP;
using Newtonsoft.Json;

using OpenSekai.Shared.Localization;
using UnityEngine;
using OpenSekai.Shared.Packages;

namespace OpenSekai.Shared.Packages
{
	public static class SongPackageStorage
	{
		public const string DIRECTORY_NAME = "CustomMusicScores";
		public const string MANIFEST_FILE_NAME = "manifest.json";
		public const string PLAY_HISTORY_FILE_NAME = "PlayHistory.jsonl";


		public static string RootDirectory => Path.Combine(Application.persistentDataPath, DIRECTORY_NAME);

		public static string PlayHistoryPath => Path.Combine(ActivePlayerDirectory(RootDirectory), PLAY_HISTORY_FILE_NAME);

		public const string ACTIVE_ARCHIVE_POINTER = "active";

		/// <summary>Names the generation that was active before the last switch; empty for the original one.</summary>
		public const string PREVIOUS_ARCHIVE_POINTER = "previous";

		// Before the first restore, games continue appending to the original history file.
		// A pointer cut off by a power loss falls back to the generation it replaced, which is
		// kept until the next switch, and from there to the original history (R-I4).
		public static string ActivePlayerDirectory(string root)
		{
			string archives = Path.Combine(root, "PlayerArchives");
			string active = Path.Combine(archives, ACTIVE_ARCHIVE_POINTER);
			// No pointer at all is the original history, unless a switch wrote "previous": then the active
			// pointer was lost mid-write and the generation it replaced still holds the newer history.
			if (!File.Exists(active) && !File.Exists(Path.Combine(archives, PREVIOUS_ARCHIVE_POINTER))) return root;
			if (TryGeneration(archives, active, out string directory)) return directory;
			if (TryGeneration(archives, Path.Combine(archives, PREVIOUS_ARCHIVE_POINTER), out directory))
			{
				Debug.LogWarning("[Profile] The active player archive is unreadable; using the previous one.");
				return directory;
			}
			Debug.LogWarning("[Profile] The active player archive is unreadable; using the original history.");
			return root;
		}

		private static bool TryGeneration(string archives, string pointer, out string directory)
		{
			directory = null;
			try
			{
				if (!File.Exists(pointer)) return false;
				string generation = File.ReadAllText(pointer).Trim();
				if (!Guid.TryParseExact(generation, "N", out _)) return false;
				directory = Path.Combine(archives, generation);
				return File.Exists(Path.Combine(directory, PLAY_HISTORY_FILE_NAME));
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				return false;
			}
		}

		public static SongPackage[] LoadAllEntries()
		{
			if (!Directory.Exists(RootDirectory))
			{
				return Array.Empty<SongPackage>();
			}

			List<SongPackage> entries = new List<SongPackage>();
			foreach (string directory in Directory.GetDirectories(RootDirectory))
			{
				SongPackage entry = LoadEntry(directory);
				if (entry != null)
				{
					entries.Add(entry);
				}
			}

			return entries
				.OrderByDescending(x => File.GetLastWriteTimeUtc(x.ManifestPath))
				.ThenBy(x => x.Manifest.scoreTitle, StringComparer.OrdinalIgnoreCase)
				.ToArray();
		}

		public static SongPackage LoadEntry(string rootDirectory)
		{
			if (string.IsNullOrEmpty(rootDirectory))
			{
				return null;
			}

			string manifestPath = Path.Combine(rootDirectory, MANIFEST_FILE_NAME);
			try
			{
				RejectReparsePoint(rootDirectory);
				RejectReparsePoint(manifestPath);
				if (!File.Exists(manifestPath)) return null;
				SongPackageManifest manifest = JsonConvert.DeserializeObject<SongPackageManifest>(File.ReadAllText(manifestPath));
				if (manifest == null)
				{
					return null;
				}

				manifest.Normalize();
				ValidateManifestPaths(manifest);
				return new SongPackage(rootDirectory, manifest);
			}
			catch (Exception exception)
			{
				LogUtility.LogWarning("Failed to load custom music score manifest. path:{0} error:{1}", manifestPath, exception.Message);
				return null;
			}
		}



		public static string GenerateShortId() => SongPackageManifest.GenerateShortId();

		/// <summary>
		/// The most UTF-8 bytes of a title kept in a folder name. Most file systems allow 255 bytes a name; a
		/// title from a server or an imported package can be longer (P3-11), and the id still has to fit after it.
		/// </summary>
		public const int MAX_TITLE_BYTES = 120;

		public static string CreateFolderName(SongPackageManifest manifest)
		{
			if (manifest == null)
			{
				return GenerateShortId();
			}

			manifest.Normalize();
			ValidatePathComponent(manifest.id, nameof(manifest.id));
			string title = TruncateUtf8(SanitizeFileName(manifest.title), MAX_TITLE_BYTES).TrimEnd('_', '.');
			if (string.IsNullOrEmpty(title))
			{
				title = "Untitled";
			}
			string name = title + "_" + manifest.id;
			return IsReservedDeviceName(name) ? "_" + name : name;
		}

		public static void ValidateManifestPaths(SongPackageManifest manifest)
		{
			ValidatePathComponent(manifest.id, nameof(manifest.id));
			ValidateOptionalFileName(manifest.scoreFileName, nameof(manifest.scoreFileName));
			ValidateOptionalFileName(manifest.audioFileName, nameof(manifest.audioFileName));
			ValidateOptionalFileName(manifest.jacketFileName, nameof(manifest.jacketFileName));
			ValidateOptionalFileName(manifest.videoFileName, nameof(manifest.videoFileName));
		}

		private static void ValidateOptionalFileName(string value, string field)
		{
			if (!string.IsNullOrEmpty(value)) ValidatePathComponent(value, field);
		}

		public static void ValidatePathComponent(string value, string field)
		{
			if (string.IsNullOrWhiteSpace(value) || value.EndsWith(".", StringComparison.Ordinal)
				|| value.EndsWith(" ", StringComparison.Ordinal) || value.Any(IsInvalidFileNameChar)
				|| IsReservedDeviceName(value))
			{
				throw new InvalidDataException(L.T("曲包路径字段必须是单个有效的文件名：{0}", field));
			}
		}

		public static bool IsInvalidFileNameChar(char value) => char.IsControl(value) || "<>:\"/\\|?*".IndexOf(value) >= 0;

		private static bool IsReservedDeviceName(string value)
		{
			int dot = value.IndexOf('.');
			string name = (dot < 0 ? value : value.Substring(0, dot)).TrimEnd(' ').ToUpperInvariant();
			return name is "CON" or "PRN" or "AUX" or "NUL"
				|| name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal))
					&& "123456789¹²³".IndexOf(name[3]) >= 0;
		}

		public static void RejectReparsePoint(string path)
		{
			try
			{
				string fullPath = Path.GetFullPath(path);
				if (fullPath.Length > Path.GetPathRoot(fullPath).Length)
					fullPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
				if ((File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
					throw new InvalidDataException(L.T("曲包路径不支持符号链接或目录联接。"));
			}
			catch (FileNotFoundException) { }
			catch (DirectoryNotFoundException) { }
		}

		/// <summary>The longest start of <paramref name="value"/> within <paramref name="maxBytes"/> UTF-8 bytes, never splitting a surrogate pair.</summary>
		internal static string TruncateUtf8(string value, int maxBytes)
		{
			int bytes = 0;
			for (int i = 0; i < value.Length; i++)
			{
				bool pair = char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]);
				int size = pair ? 4 : value[i] < 0x80 ? 1 : value[i] < 0x800 ? 2 : 3;
				if (bytes + size > maxBytes)
				{
					return value.Substring(0, i);
				}

				bytes += size;
				if (pair)
				{
					i++;
				}
			}

			return value;
		}

		private static string SanitizeFileName(string value)
		{
			if (string.IsNullOrWhiteSpace(value))
			{
				return string.Empty;
			}

			char[] chars = value.Trim().Select(c => IsInvalidFileNameChar(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray();
			string result = new string(chars);
			while (result.Contains("__"))
			{
				result = result.Replace("__", "_");
			}
			return result.Trim('_');
		}
	}
}
