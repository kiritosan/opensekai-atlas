using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace OpenSekai.Infrastructure.Sonolus
{
    /// <summary>
    /// Where server pages keep covers. Installs reuse these bytes if they pass their own verification.
    /// </summary>
    /// <remarks>
    /// The covers and the thumbnails made from them share one quota, <see cref="LIMIT_BYTES"/>. A cover's use is
    /// marked on its access time, never its write time: the thumbnail file names cover the source's write time, so
    /// touching it would orphan every thumbnail on each reuse.
    /// </remarks>
    internal static class SonolusCoverCache
    {
        private const string DIRECTORY = "SonolusCovers";
        private const string THUMBNAIL_DIRECTORY = "SonolusThumbnails";
        private const string COVER_PATTERN = "*.img";
        private const string THUMBNAIL_PATTERN = "*.thumb";
        private const string TEMPORARY_PATTERN = "*.tmp";

        /// <summary>A temporary file older than this is a write that never finished (a crash), not one under way.</summary>
        internal const double STALE_TEMPORARY_MINUTES = 10;
        internal const long LIMIT_BYTES = 128L * 1024 * 1024;

        internal static string DefaultDirectory => Path.Combine(Application.temporaryCachePath, DIRECTORY);

        /// <summary>Where the server pages' cover thumbnails are stored (JacketThumbnails).</summary>
        internal static string DefaultThumbnailDirectory => Path.Combine(Application.temporaryCachePath, THUMBNAIL_DIRECTORY);

        /// <summary>
        /// Where bytes of the cover that cannot be checked, or did not match its SHA-1, are kept, whether or not they are
        /// there yet; null when there is no cover. Also the key a download of it is shared under.
        /// </summary>
        internal static string PathOf(string directory, SonolusServerAddress server, SonolusSrl cover)
        {
            if (directory == null || server == null || cover == null || cover.IsEmpty)
            {
                return null;
            }

            return Path.Combine(directory, cover.MediaCacheKey(server) + ".img");
        }

        /// <summary>Where bytes that match the cover's SHA-1 are kept, on any server; null when it declares none.</summary>
        internal static string VerifiedPathOf(string directory, SonolusSrl cover)
        {
            string key = cover?.VerifiedCacheKey;
            return directory == null || key == null ? null : Path.Combine(directory, key + ".img");
        }

        /// <summary>Where these bytes of the cover belong: the shared verified name when they match its SHA-1.</summary>
        internal static string StorePathOf(string directory, SonolusServerAddress server, SonolusSrl cover, byte[] bytes) =>
            cover != null && cover.IsVerifiedBy(bytes) ? VerifiedPathOf(directory, cover) : PathOf(directory, server, cover);

        /// <summary>The kept file of the cover, verified bytes first; null when there is none.</summary>
        internal static string Find(string directory, SonolusServerAddress server, SonolusSrl cover)
        {
            string verified = VerifiedPathOf(directory, cover);
            if (verified != null && File.Exists(verified)) return verified;
            string other = PathOf(directory, server, cover);
            return other != null && File.Exists(other) ? other : null;
        }

        /// <summary>
        /// Adopts a cover the 1.1.3 cache kept, under its bare declared hash or under its URL (P3-6): bytes that match its
        /// SHA-1 move to the verified name; bytes kept under the URL that cannot be checked move to the cover's own
        /// unverified name; anything else, and anything that is not an image this game would decode, is deleted.
        /// Returns the adopted path. Reads the files: call off Unity's thread.
        /// </summary>
        internal static string AdoptLegacy(string directory, SonolusServerAddress server, SonolusSrl cover, Func<byte[], bool> usable = null)
        {
            string verified = VerifiedPathOf(directory, cover);
            // A bare hash that is not a SHA-1 cannot vouch for the bytes: they move to the cover's own unverified name.
            string unverified = cover?.Sha1 == null ? PathOf(directory, server, cover) : null;
            return AdoptLegacyFile(LegacyPathOf(directory, cover, ".img"), verified, cover, unverified, usable)
                ?? AdoptLegacyFile(LegacyUrlPathOf(directory, server, cover), verified, cover, PathOf(directory, server, cover), usable);
        }

        /// <summary>Whether a file the 1.1.3 cache kept for this cover may be on disk.</summary>
        internal static bool HasLegacy(string directory, SonolusServerAddress server, SonolusSrl cover) =>
            LegacyPathOf(directory, cover, ".img") is string byHash && File.Exists(byHash)
            || LegacyUrlPathOf(directory, server, cover) is string byUrl && File.Exists(byUrl);

        /// <summary>
        /// The name the 1.1.3 caches gave a file by its declared hash: any hash of hex digits, lowercased, between 16 and
        /// 128 of them for a cover (<paramref name="cover"/>) and of any length for a preview clip. Not only a SHA-1: a
        /// 64-digit hash was named the same way. Null when the resource was named by its URL instead.
        /// </summary>
        internal static string LegacyPathOf(string directory, SonolusSrl resource, string extension, bool cover = true)
        {
            string hash = resource?.Hash;
            if (directory == null || string.IsNullOrEmpty(hash) || !hash.All(Uri.IsHexDigit)) return null;
            if (cover && (hash.Length < 16 || hash.Length > 128)) return null;
            return Path.Combine(directory, hash.ToLowerInvariant() + extension);
        }

        /// <summary>
        /// The name the 1.1.3 cover cache gave a cover it could not name by a hash (none, or not 16–128 hex digits):
        /// <c>u</c> and the FNV-1a hash of its resolved URL. Null when it was named by its hash.
        /// </summary>
        internal static string LegacyUrlPathOf(string directory, SonolusServerAddress server, SonolusSrl cover)
        {
            if (directory == null || server == null || cover == null || cover.IsEmpty) return null;
            string hash = cover.Hash;
            if (!string.IsNullOrEmpty(hash) && hash.Length >= 16 && hash.Length <= 128 && hash.All(Uri.IsHexDigit)) return null;
            return Path.Combine(directory, "u" + Fnv(server.Resolve(cover.Url) ?? cover.Url) + ".img");
        }

        /// <summary>
        /// Takes over <paramref name="legacy"/>: to <paramref name="verified"/> when its bytes match the SHA-1, else to
        /// <paramref name="unverified"/> when given, else it is deleted. A file already at the target wins and the old
        /// one goes. One that cannot be read or moved is logged and deleted, so it is not read again before every
        /// download (P3-7). Returns where the bytes now are, or null.
        /// </summary>
        internal static string AdoptLegacyFile(
            string legacy, string verified, SonolusSrl resource, string unverified = null, Func<byte[], bool> usable = null)
        {
            if (legacy == null || (verified == null && unverified == null) || !File.Exists(legacy)) return null;
            string target = null;
            try
            {
                byte[] bytes = File.ReadAllBytes(legacy);
                if (usable == null || usable(bytes))
                {
                    target = verified != null && resource.IsVerifiedBy(bytes) ? verified : unverified;
                }

                if (target == null || File.Exists(target))
                {
                    File.Delete(legacy);
                    return target;
                }

                File.Move(legacy, target);
                return target;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Sonolus] Could not take over cached file " + Path.GetFileName(legacy) + ": " + exception.Message);
                TryDelete(legacy);
                return target != null && File.Exists(target) ? target : null;
            }
        }

        private static string Fnv(string text)
        {
            unchecked
            {
                ulong hash = 14695981039346656037UL;
                foreach (byte b in Encoding.UTF8.GetBytes(text ?? string.Empty))
                {
                    hash ^= b;
                    hash *= 1099511628211UL;
                }

                return hash.ToString("x16");
            }
        }

        /// <summary>
        /// The cover's bytes when the cache has them (verified, then other, then the 1.1.3 name); null when it does not
        /// or they cannot be read. The caller still checks them against the cover's SHA-1.
        /// </summary>
        internal static byte[] TryRead(string directory, SonolusServerAddress server, SonolusSrl cover)
        {
            string path = Find(directory, server, cover);
            if (path == null)
            {
                path = new[] { LegacyPathOf(directory, cover, ".img"), LegacyUrlPathOf(directory, server, cover) }
                    .FirstOrDefault(legacy => legacy != null && File.Exists(legacy));
            }

            if (path == null)
            {
                return null;
            }

            try
            {
                MarkCoverUsed(path);
                return File.ReadAllBytes(path);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>Marks a cached file as just used by its write time; for caches whose files nothing else is named after.</summary>
        internal static void MarkUsed(string path)
        {
            try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>Marks a cover as just used by its access time, leaving the write time its thumbnails are named after.</summary>
        internal static void MarkCoverUsed(string path)
        {
            try { File.SetLastAccessTimeUtc(path, DateTime.UtcNow); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>When a cover was last used: its access time once marked, its write time before that.</summary>
        internal static DateTime LastUsedUtc(FileInfo file)
        {
            DateTime written = file.LastWriteTimeUtc;
            DateTime accessed = file.LastAccessTimeUtc;
            return accessed > written ? accessed : written;
        }

        /// <summary>
        /// Deletes the covers used longest ago, with their thumbnails, until covers and thumbnails together fit
        /// <paramref name="limitBytes"/> (<see cref="LIMIT_BYTES"/> by default), never <paramref name="keep"/>. Thumbnails
        /// that belong to no cover left (an older cover, or one deleted outside this cache) go first. One trim at a
        /// time, whoever calls: two downloads finishing together would otherwise each count the other's files and
        /// delete on a stale listing. Oldest-used goes first, so a cover another download has just written is the
        /// last to go.
        /// </summary>
        /// <param name="thumbnailDirectory">Folder of the thumbnails made from these covers; null when there is none.</param>
        /// <param name="thumbnailsOf">The thumbnail file names a cover at a path, of a length and write time, can have.</param>
        internal static void Trim(string directory, string keep, string thumbnailDirectory,
            Func<string, long, long, IEnumerable<string>> thumbnailsOf, long limitBytes = LIMIT_BYTES)
        {
            lock (_trimLock)
            {
                TrimLocked(directory, keep, thumbnailDirectory, thumbnailsOf, limitBytes);
            }
        }

        private static readonly object _trimLock = new object();

        private static void TrimLocked(string directory, string keep, string thumbnailDirectory,
            Func<string, long, long, IEnumerable<string>> thumbnailsOf, long limitBytes)
        {
            try
            {
                if (directory == null || !Directory.Exists(directory)) return;
                DeleteStaleTemporaries(directory);
                var covers = new DirectoryInfo(directory).GetFiles(COVER_PATTERN)
                    .Select(file => new Cover(file, Path.Combine(directory, file.Name), thumbnailsOf))
                    .OrderBy(cover => cover.LastUsed).ToList();
                long bytes = covers.Sum(cover => cover.Length);

                var thumbnails = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                if (thumbnailDirectory != null && thumbnailsOf != null && Directory.Exists(thumbnailDirectory))
                {
                    // Thumbnails are written the same way, so an interrupted one leaves the same kind of file.
                    DeleteStaleTemporaries(thumbnailDirectory);
                    var owned = new HashSet<string>(covers.SelectMany(cover => cover.Thumbnails), StringComparer.OrdinalIgnoreCase);
                    foreach (FileInfo file in new DirectoryInfo(thumbnailDirectory).GetFiles(THUMBNAIL_PATTERN))
                    {
                        // An orphan goes at once: nothing can ask for it again. One that will not delete still counts.
                        if (owned.Contains(file.Name) || !TryDelete(file.FullName))
                        {
                            thumbnails[file.Name] = file.Length;
                        }
                    }
                }

                bytes += thumbnails.Values.Sum();
                foreach (Cover cover in covers)
                {
                    if (bytes <= limitBytes) break;
                    if (keep != null && string.Equals(Path.GetFullPath(cover.Path), Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)) continue;
                    if (!TryDelete(cover.Path)) continue;
                    bytes -= cover.Length;
                    foreach (string name in cover.Thumbnails)
                    {
                        if (thumbnails.TryGetValue(name, out long length) && TryDelete(Path.Combine(thumbnailDirectory, name)))
                        {
                            bytes -= length;
                            thumbnails.Remove(name);
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>
        /// Deletes what an interrupted atomic write left (<c>&lt;name&gt;.&lt;guid&gt;.tmp</c>), which no cover pattern counts
        /// and nothing else removes (P3-7). Only old ones: a write under way is seconds old.
        /// </summary>
        internal static void DeleteStaleTemporaries(string directory)
        {
            DateTime before = DateTime.UtcNow.AddMinutes(-STALE_TEMPORARY_MINUTES);
            foreach (FileInfo file in new DirectoryInfo(directory).GetFiles(TEMPORARY_PATTERN))
            {
                if (file.LastWriteTimeUtc < before) TryDelete(file.FullName);
            }
        }

        private static bool TryDelete(string path)
        {
            try
            {
                File.Delete(path);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private sealed class Cover
        {
            internal Cover(FileInfo file, string path, Func<string, long, long, IEnumerable<string>> thumbnailsOf)
            {
                Path = path;
                Length = file.Length;
                LastUsed = LastUsedUtc(file);
                Thumbnails = thumbnailsOf?.Invoke(path, file.Length, file.LastWriteTimeUtc.Ticks)?.ToArray() ?? Array.Empty<string>();
            }

            internal string Path { get; }
            internal long Length { get; }
            internal DateTime LastUsed { get; }
            internal string[] Thumbnails { get; }
        }
    }
}
