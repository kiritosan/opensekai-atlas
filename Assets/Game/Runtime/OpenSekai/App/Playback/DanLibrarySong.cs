using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;

namespace OpenSekai.App.Playback
{
    /// <summary>A package reference that works across installs, independently of the local package directory.</summary>
    internal sealed class DanLibrarySong
    {
        private const string PREFIX = "opensekai-chart:";

        private static readonly ConcurrentDictionary<string, (long Length, DateTime Written, string Hash)> _audioHashes =
            new ConcurrentDictionary<string, (long Length, DateTime Written, string Hash)>(StringComparer.Ordinal);

        internal string ScoreKey { get; }
        internal string AudioHash { get; }
        internal string Title { get; }
        internal string PageUrl { get; }
        internal string Reference => PREFIX + ScoreKey + "/" + AudioHash + "/" + Uri.EscapeDataString(Title)
            + "/" + Uri.EscapeDataString(PageUrl ?? string.Empty);

        private DanLibrarySong(string scoreKey, string audioHash, string title, string pageUrl)
            => (ScoreKey, AudioHash, Title, PageUrl) = (scoreKey.ToLowerInvariant(), audioHash.ToLowerInvariant(), title, pageUrl);

        internal static bool TryParse(string reference, out DanLibrarySong song)
        {
            song = null;
            if (reference == null || !reference.StartsWith(PREFIX, StringComparison.Ordinal)) return false;
            string[] fields = reference.Substring(PREFIX.Length).Split('/');
            if (fields.Length != 4 || !IsHash(fields[0]) || !IsHash(fields[1])) return false;
            string title = Uri.UnescapeDataString(fields[2]);
            string page = Uri.UnescapeDataString(fields[3]);
            if (string.IsNullOrWhiteSpace(title) || title.Any(char.IsControl)
                || (page.Length > 0 && !SongPackageSource.TryHttps(page, out _))) return false;
            song = new DanLibrarySong(fields[0], fields[1], title, page.Length > 0 ? page : null);
            return true;
        }

        internal static bool IsCandidate(SongPackageItem item) => item.HasManifest && item.HasScore && item.HasAudio
            && IsHash(item.ScoreKey);

        internal static string ReferenceFor(SongPackageItem item)
        {
            SongPackageSource source = SongPackageSource.Read(item.Entry);
            if (source?.SonolusLevelUrl != null
                && SonolusServerAddress.TryParse(source.SonolusLevelUrl, out var server, out var level, out _)
                && SonolusLevelInstaller.Shared.FindPlayableInstalled(server, level)?.RootDirectory == item.Entry.RootDirectory)
                return source.SonolusLevelUrl;

            return InstalledReferenceFor(item, source);
        }

        internal static string InstalledReferenceFor(SongPackageItem item) => InstalledReferenceFor(item, item.Source);

        private static string InstalledReferenceFor(SongPackageItem item, SongPackageSource source)
        {
            string audioHash = AudioHashOf(item.Entry.AudioPath);
            if (!IsHash(audioHash)) return null;
            var manifest = item.Entry.Manifest;
            string title = string.IsNullOrWhiteSpace(manifest.title) ? manifest.scoreTitle : manifest.title;
            title = string.IsNullOrWhiteSpace(title) ? "未命名谱面" : new string(title.Trim().Where(c => !char.IsControl(c)).ToArray()); // l10n-ignore: part of the shared reference, which the course id hashes
            if (string.IsNullOrWhiteSpace(title)) title = "未命名谱面"; // l10n-ignore: part of the shared reference
            return new DanLibrarySong(item.ScoreKey, audioHash, title, source?.PageUrl).Reference;
        }

        internal SongPackageItem FindInstalled(SongPackageManager manager)
            => manager.LoadItems().FirstOrDefault(item => IsCandidate(item) && item.ScoreKey == ScoreKey
                && MatchesAudio(item.Entry.AudioPath));

        internal bool MatchesAudio(string path) => AudioHashOf(path) == AudioHash;

        /// <summary>
        /// The hash of the audio file at <paramref name="path"/>, read again only when the file's
        /// size or write time changed. Hashing a song takes over ten milliseconds on a mid-range
        /// phone, and a course page asks for every one of its songs each time it opens.
        /// </summary>
        internal static string AudioHashOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            long length;
            DateTime written;
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists) return string.Empty;
                length = file.Length;
                written = file.LastWriteTimeUtc;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return SongPackageHash.Compute(path);
            }

            if (_audioHashes.TryGetValue(path, out var known) && known.Length == length && known.Written == written) return known.Hash;
            string hash = SongPackageHash.Compute(path);
            if (hash.Length > 0) _audioHashes[path] = (length, written, hash);
            return hash;
        }

        /// <summary>
        /// Hashes, off the calling thread, the audio of the installed charts that
        /// <paramref name="references"/> name, so the page that shows them finds the answers ready.
        /// </summary>
        internal static Task WarmAudioHashes(IEnumerable<string> references, SongPackageManager manager)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (string reference in references)
            {
                if (TryParse(reference, out DanLibrarySong song)) keys.Add(song.ScoreKey);
            }

            var paths = new List<string>();
            if (keys.Count > 0)
            {
                foreach (SongPackageItem item in manager.LoadItems())
                {
                    if (IsCandidate(item) && keys.Contains(item.ScoreKey)) paths.Add(item.Entry.AudioPath);
                }
            }

            if (paths.Count == 0) return Task.CompletedTask;
            return Task.Run(() =>
            {
                foreach (string path in paths) AudioHashOf(path);
            });
        }

        private static bool IsHash(string value) => value?.Length == 64 && value.All(Uri.IsHexDigit);
    }
}
