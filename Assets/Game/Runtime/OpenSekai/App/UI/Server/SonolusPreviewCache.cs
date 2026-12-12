using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Storage;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Preview clips kept on disk, so opening a level again does not download its preview again.
    /// A clip whose bytes match its declared SHA-1 is kept under that SHA-1, shared by every URL serving
    /// it; any other clip is keyed to its endpoint and resource declaration.
    /// Past <see cref="LimitBytes"/> the clips used longest ago are deleted, never the one just stored.
    /// </summary>
    internal sealed class SonolusPreviewCache
    {
        internal const long DEFAULT_LIMIT_BYTES = 50L * 1024 * 1024;

        private static readonly string[] _extensions = { ".mp3", ".ogg", ".wav" };

        /// <summary>
        /// Held while clips are written and trimmed, on worker threads: downloads of several clips can end at once, and one
        /// deleting a file another has just found would look like a disk that cannot be written to.
        /// </summary>
        private readonly object _writing = new object();

        internal SonolusPreviewCache(string directory, long limitBytes = DEFAULT_LIMIT_BYTES)
        {
            Directory = directory;
            LimitBytes = limitBytes;
        }

        internal string Directory { get; }

        internal long LimitBytes { get; }

        /// <summary>The cached clip for <paramref name="resource"/>, marked as just used; null when there is none.</summary>
        internal string Find(SonolusServerAddress server, SonolusSrl resource) =>
            FindNamed(resource?.VerifiedCacheKey) ?? FindNamed(NameOf(server, resource));

        /// <summary>
        /// Adopts a clip the 1.1.3 cache kept, under its bare declared hash or under its URL (P3-6): bytes that match
        /// the SHA-1 move to the verified name, bytes kept under the URL that cannot be checked move to the clip's own
        /// name, others are deleted. Returns the clip's path when adopted. Reads the file: call off Unity's thread.
        /// </summary>
        internal string AdoptLegacy(SonolusServerAddress server, SonolusSrl resource)
        {
            string verified = resource?.VerifiedCacheKey;
            string own = NameOf(server, resource);
            foreach (string extension in _extensions)
            {
                string ownPath = own == null ? null : Path.Combine(Directory, own + extension);
                // A bare hash that is not a SHA-1 cannot vouch for the bytes: they move to the clip's own name.
                string adopted = SonolusCoverCache.AdoptLegacyFile(SonolusCoverCache.LegacyPathOf(Directory, resource, extension, cover: false),
                        verified == null ? null : Path.Combine(Directory, verified + extension), resource, resource?.Sha1 == null ? ownPath : null)
                    ?? SonolusCoverCache.AdoptLegacyFile(LegacyUrlPathOf(server, resource, extension),
                        verified == null ? null : Path.Combine(Directory, verified + extension), resource,
                        own == null ? null : Path.Combine(Directory, own + extension));
                if (adopted != null)
                {
                    SonolusCoverCache.MarkUsed(adopted);
                    return adopted;
                }
            }

            return null;
        }

        /// <summary>Whether a clip the 1.1.3 cache kept for <paramref name="resource"/> may be on disk.</summary>
        internal bool HasLegacy(SonolusServerAddress server, SonolusSrl resource) =>
            _extensions.Any(extension =>
                SonolusCoverCache.LegacyPathOf(Directory, resource, extension, cover: false) is string byHash && File.Exists(byHash)
                || LegacyUrlPathOf(server, resource, extension) is string byUrl && File.Exists(byUrl));

        /// <summary>
        /// The name the 1.1.3 cache gave a clip it could not name by a hex hash: <c>url-</c> and the first 16 bytes of
        /// the SHA-256 of its resolved URL. Null when it was named by its hash.
        /// </summary>
        internal string LegacyUrlPathOf(SonolusServerAddress server, SonolusSrl resource, string extension)
        {
            if (resource == null || resource.IsEmpty || (!string.IsNullOrEmpty(resource.Hash) && resource.Hash.All(Uri.IsHexDigit)))
            {
                return null;
            }

            string url = server?.Resolve(resource.Url) ?? resource.Url;
            using var sha = SHA256.Create();
            byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(url));
            var name = new StringBuilder("url-", 4 + 32);
            for (int i = 0; i < 16; i++)
            {
                name.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
            }

            return Path.Combine(Directory, name + extension);
        }

        private string FindNamed(string name)
        {
            if (name == null)
            {
                return null;
            }

            foreach (string extension in _extensions)
            {
                string path = Path.Combine(Directory, name + extension);
                if (!File.Exists(path))
                {
                    continue;
                }

                SonolusCoverCache.MarkUsed(path);
                return path;
            }

            return null;
        }

        /// <summary>
        /// Writes a downloaded clip and trims the cache. Returns its path. Call off Unity's thread:
        /// a long preview can be several megabytes.
        /// </summary>
        internal string Store(SonolusServerAddress server, SonolusSrl resource, byte[] bytes, string extension)
        {
            // Bytes that match the declared SHA-1 go under it, shared by every URL that serves them.
            string name = (resource != null && resource.IsVerifiedBy(bytes) ? resource.VerifiedCacheKey : NameOf(server, resource))
                ?? Guid.NewGuid().ToString("N");
            string path = Path.Combine(Directory, name + extension);
            lock (_writing)
            {
                AtomicFile.Write(path, temporary => File.WriteAllBytes(temporary, bytes));
                DeletePart(server, resource);
                Trim(path);
            }

            return path;
        }

        /// <summary>
        /// The first part of a clip kept while the rest is not yet downloaded, marked as just used; null when there is
        /// none. Kept under the clip's own name, as it cannot be checked against a SHA-1.
        /// </summary>
        internal string FindPart(SonolusServerAddress server, SonolusSrl resource) => FindNamed(PartNameOf(server, resource));

        /// <summary>
        /// Writes the first <paramref name="length"/> bytes of a clip as its part, replacing a shorter one but not a
        /// longer one, and trims the cache. The one before stays when that fails. Returns the kept part's path, or null
        /// when the clip has no name.
        /// </summary>
        internal string StorePart(SonolusServerAddress server, SonolusSrl resource, byte[] bytes, int length, string extension)
        {
            string name = PartNameOf(server, resource);
            if (name == null)
            {
                return null;
            }

            lock (_writing)
            {
                if (FindNamed(name) is string kept && new FileInfo(kept).Length >= length)
                {
                    return kept;
                }

                string path = Path.Combine(Directory, name + extension);
                AtomicFile.Write(path, temporary =>
                {
                    using FileStream file = File.Create(temporary);
                    file.Write(bytes, 0, length);
                });
                DeletePart(server, resource, except: extension);
                Trim(path);
                return path;
            }
        }

        /// <summary>Deletes the first part of a clip, if there is one and nothing is reading it.</summary>
        /// <param name="except">The extension of the one to keep, if any.</param>
        private void DeletePart(SonolusServerAddress server, SonolusSrl resource, string except = null)
        {
            string name = PartNameOf(server, resource);
            if (name == null)
            {
                return;
            }

            foreach (string extension in _extensions)
            {
                if (extension == except)
                {
                    continue;
                }

                try
                {
                    File.Delete(Path.Combine(Directory, name + extension));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Still being played on a desktop: the trim takes it later.
                }
            }
        }

        private static string PartNameOf(SonolusServerAddress server, SonolusSrl resource) =>
            NameOf(server, resource) is string name ? name + ".part" : null;

        /// <summary>Deletes the clips used longest ago until the folder fits <see cref="LimitBytes"/>, keeping <paramref name="keep"/>.</summary>
        internal void Trim(string keep)
        {
            if (!System.IO.Directory.Exists(Directory))
            {
                return;
            }

            string kept = keep != null ? Path.GetFullPath(keep) : null;
            FileInfo[] files = new DirectoryInfo(Directory).GetFiles().OrderBy(file => file.LastWriteTimeUtc).ToArray();
            long total = files.Sum(file => file.Length);
            foreach (FileInfo file in files)
            {
                if (total <= LimitBytes)
                {
                    break;
                }

                if (string.Equals(file.FullName, kept, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    long length = file.Length;
                    file.Delete();
                    total -= length;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        internal static string NameOf(SonolusServerAddress server, SonolusSrl resource) => resource?.MediaCacheKey(server);
    }
}
