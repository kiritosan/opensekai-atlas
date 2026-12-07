using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenSekai.Infrastructure.Sonolus;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Preview clips kept on disk, so opening a level again does not download its preview again.
    /// A clip is named by its SHA-1 when the server gives one, else by a hash of its full URL.
    /// Past <see cref="LimitBytes"/> the clips used longest ago are deleted, never the one just stored.
    /// </summary>
    internal sealed class SonolusPreviewCache
    {
        internal const long DEFAULT_LIMIT_BYTES = 50L * 1024 * 1024;

        private static readonly string[] _extensions = { ".mp3", ".ogg", ".wav" };

        internal SonolusPreviewCache(string directory, long limitBytes = DEFAULT_LIMIT_BYTES)
        {
            Directory = directory;
            LimitBytes = limitBytes;
        }

        internal string Directory { get; }

        internal long LimitBytes { get; }

        /// <summary>The cached clip for <paramref name="resource"/>, marked as just used; null when there is none.</summary>
        internal string Find(SonolusServerAddress server, SonolusSrl resource)
        {
            string name = NameOf(server, resource);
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

                try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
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
            string name = NameOf(server, resource) ?? Guid.NewGuid().ToString("N");
            System.IO.Directory.CreateDirectory(Directory);
            string path = Path.Combine(Directory, name + extension);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".part";
            File.WriteAllBytes(temporary, bytes);
            try
            {
                if (File.Exists(path)) File.Delete(path);
                File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }

            Trim(path);
            return path;
        }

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

        internal static string NameOf(SonolusServerAddress server, SonolusSrl resource)
        {
            if (resource == null || resource.IsEmpty)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(resource.Hash) && resource.Hash.All(Uri.IsHexDigit))
            {
                return resource.Hash.ToLowerInvariant();
            }

            string url = server?.Resolve(resource.Url) ?? resource.Url;
            using var sha = SHA256.Create();
            byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(url));
            var name = new StringBuilder("url-", 4 + 32);
            for (int i = 0; i < 16; i++)
            {
                name.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
            }

            return name.ToString();
        }
    }
}
