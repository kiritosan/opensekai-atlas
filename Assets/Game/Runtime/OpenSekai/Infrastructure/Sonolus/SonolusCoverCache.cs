using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace OpenSekai.Infrastructure.Sonolus
{
    /// <summary>
    /// Where the server pages keep the covers they have downloaded: one file per cover, named by its
    /// SHA-1 when the server gives one, else by its URL. Installing a level reads its cover from here
    /// when the pages have it already, instead of downloading it again.
    /// </summary>
    internal static class SonolusCoverCache
    {
        private const string DIRECTORY = "SonolusCovers";

        internal static string DefaultDirectory => Path.Combine(Application.temporaryCachePath, DIRECTORY);

        /// <summary>The file the cover is kept in, whether or not it is there yet; null when there is no cover.</summary>
        internal static string PathOf(string directory, SonolusServerAddress server, SonolusSrl cover)
        {
            if (directory == null || server == null || cover == null || cover.IsEmpty)
            {
                return null;
            }

            string name = !string.IsNullOrEmpty(cover.Hash) && IsHex(cover.Hash)
                ? cover.Hash.ToLowerInvariant()
                : Fnv(server.Resolve(cover.Url) ?? cover.Url);
            return Path.Combine(directory, name + ".img");
        }

        /// <summary>The cover's bytes when the cache has them; null when it does not or they cannot be read.</summary>
        internal static byte[] TryRead(string directory, SonolusServerAddress server, SonolusSrl cover)
        {
            string path = PathOf(directory, server, cover);
            if (path == null || !File.Exists(path))
            {
                return null;
            }

            try
            {
                return File.ReadAllBytes(path);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static bool IsHex(string text)
        {
            if (text.Length < 16 || text.Length > 128)
            {
                return false;
            }

            foreach (char c in text)
            {
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex)
                {
                    return false;
                }
            }

            return true;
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

                return "u" + hash.ToString("x16");
            }
        }
    }
}
