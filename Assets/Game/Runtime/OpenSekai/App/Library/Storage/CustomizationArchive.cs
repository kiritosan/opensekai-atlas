using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Newtonsoft.Json;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.Library
{
    internal static class CustomizationArchive
    {
        internal static Dictionary<string, string> ReadVoiceIndex(string path)
        {
            using var file = File.OpenRead(path);
            using var zip = Open(file, INDEX_LIMIT);
            if (zip.Entries.Count != 1) throw new InvalidDataException(L.T("需要语音字幕索引"));
            return DecodeVoiceIndex(ProfileBackupArchive.Utf8.GetString(Read(zip, "voice-index.json", INDEX_LIMIT)));
        }

        internal static Dictionary<string, string> DecodeVoiceIndex(string json)
        {
            var entries = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
            if (entries == null || entries.Count is < 1 or > 12000 || entries.Any(p =>
                p.Key.Length is < 66 or > 129 || p.Key[64] != '/' || !p.Key.Take(64).All(Uri.IsHexDigit) ||
                string.IsNullOrEmpty(p.Value) || p.Value.Length is < 2 or > 81 || p.Value[0] is not ('+' or '-') ||
                p.Value.Any(c => char.IsControl(c) || c is '<' or '>')))
                throw new InvalidDataException(L.T("语音字幕索引格式错误"));
            return entries;
        }

        private const string GALLERY = "atlas-gallery-v1.json";
        private const string SETTINGS = "atlas-companion-v1.json";
        private const int INDEX_LIMIT = 2 * 1024 * 1024;
        internal const long MAX_ZIP = BackgroundGallery.MAX_BYTES * BackgroundGallery.MAX_IMAGES + INDEX_LIMIT + 1024 * 1024;

        private static void Add(ZipArchive zip, string name, byte[] bytes)
        {
            using var target = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
            target.Write(bytes, 0, bytes.Length);
        }

        private static byte[] Read(ZipArchive zip, string name, long limit)
        {
            var item = zip.GetEntry(name);
            if (item == null || item.Length <= 0 || item.Length > limit) throw new InvalidDataException(L.T("备份条目缺失或超限"));
            using var input = item.Open();
            var bytes = new byte[(int)item.Length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int count = input.Read(bytes, offset, bytes.Length - offset);
                if (count <= 0) throw new InvalidDataException(L.T("备份内容不完整"));
                offset += count;
            }
            if (input.ReadByte() != -1) throw new InvalidDataException(L.T("备份内容超限"));
            return bytes;
        }

        private static ZipArchive Open(FileStream file, long limit)
        {
            if (file.Length > limit) throw new InvalidDataException(L.T("备份文件过大"));
            MaterialPackArchive.CheckDirectory(file);
            file.Position = 0;
            return new ZipArchive(file, ZipArchiveMode.Read);
        }

        internal static void ExportSettings(string path, CompanionBook book)
        {
            var settings = new CompanionBook { Preferences = book.Preferences, Partners = book.Partners, Slots = book.Slots,
                Rotation = new CompanionRotation
                {
                    Mode = book.Rotation.Mode, Scope = book.Rotation.Scope,
                    Interval = book.Rotation.Interval, Pool = book.Rotation.Pool
                }
            };
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            Add(zip, SETTINGS, ProfileBackupArchive.Utf8.GetBytes(settings.Encode()));
        }

        internal static CompanionBook ReadSettings(string path)
        {
            using var file = File.OpenRead(path);
            using var zip = Open(file, CompanionBook.LIMIT * 2);
            if (zip.Entries.Count != 1) throw new InvalidDataException(L.T("请选择伙伴设置备份"));
            var book = CompanionBook.Decode(ProfileBackupArchive.Utf8.GetString(Read(zip, SETTINGS, CompanionBook.LIMIT)));
            if (book.Preferences == null && book.Partners.Count == 0) book.Preferences = new CompanionPreferences();
            return book;
        }

        private static string Name(string id, byte[] bytes)
        {
            using var sha = SHA256.Create();
            return id + "-" + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") + ".img";
        }

        internal static void ExportGallery(string path, string root, CancellationToken token)
        {
            var gallery = BackgroundGallery.Read(root);
            if (gallery.Images.Count == 0) throw new InvalidOperationException(L.T("图库还没有图片"));
            byte[] index = ProfileBackupArchive.Utf8.GetBytes(JsonConvert.SerializeObject(gallery));
            if (index.Length > INDEX_LIMIT) throw new InvalidDataException(L.T("图库索引超过 2 MiB"));
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            Add(zip, GALLERY, index);
            foreach (var photo in gallery.Images)
            {
                token.ThrowIfCancellationRequested();
                var bytes = BackgroundGallery.ReadImage(photo.FileAt(root));
                Add(zip, Name(photo.Id, bytes), bytes);
            }
        }

        // Only publish the new index after all images have passed validation. Never overwrite local files.
        internal static int MergeGallery(string path, string root, CancellationToken token, long? available = null)
        {
            using var file = File.OpenRead(path);
            using var zip = Open(file, MAX_ZIP);
            var incoming = BackgroundGallery.Parse(ProfileBackupArchive.Utf8.GetString(Read(zip, GALLERY, INDEX_LIMIT)));
            if (zip.Entries.Count != incoming.Images.Count + 1) throw new InvalidDataException(L.T("图库文件数量不符"));
            var local = BackgroundGallery.Read(root);
            long needed = SafeZipExtractor.FREE_SPACE_RESERVE_BYTES;
            foreach (var photo in incoming.Images)
            {
                if (local.Images.Any(p => p.Id != photo.Id && string.Equals(p.Id, photo.Id, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException(L.T("图片编号与本机文件冲突"));
                if (!File.Exists(photo.FileAt(root)))
                    needed += Math.Min(BackgroundGallery.MAX_BYTES, zip.Entries.FirstOrDefault(e => e.FullName.StartsWith(photo.Id + "-", StringComparison.Ordinal))?.Length ?? 0);
            }
            if (available.HasValue && needed > available.Value) throw new IOException(L.T("可用空间不足，请先清理存储"));
            var written = new List<string>();
            try
            {
                foreach (var photo in incoming.Images)
                {
                    token.ThrowIfCancellationRequested();
                    string name = zip.Entries.SingleOrDefault(e => e.FullName.StartsWith(photo.Id + "-", StringComparison.Ordinal))?.FullName;
                    if (name == null) throw new InvalidDataException(L.T("备份中缺少图片"));
                    var bytes = Read(zip, name, BackgroundGallery.MAX_BYTES);
                    if (name != Name(photo.Id, bytes) || !ImageBounds.HeaderFits(bytes)) throw new InvalidDataException(L.T("图片损坏或尺寸超限"));
                    string destination = photo.FileAt(root);
                    if (File.Exists(destination))
                    {
                        if (Name(photo.Id, BackgroundGallery.ReadImage(destination)) != name)
                            throw new InvalidDataException(L.T("本机同编号图片内容不同"));
                    }
                    else
                    {
                        Directory.CreateDirectory(root);
                        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
                        written.Add(destination);
                        output.Write(bytes, 0, bytes.Length);
                    }
                    if (local.Images.Any(p => p.Id == photo.Id)) continue;
                    if (local.Images.Count >= BackgroundGallery.MAX_IMAGES) throw new InvalidDataException(L.T("合并后超出图库 40 张上限"));
                    local.Images.Add(photo);
                }
                foreach (var binding in incoming.Bindings) local.Bindings.TryAdd(binding.Key, binding.Value);
                local.Wallpaper ??= incoming.Wallpaper;
                if (local.Global == null && !local.Shuffle)
                {
                    local.Global = incoming.Global;
                    local.Shuffle = incoming.Shuffle;
                }
                token.ThrowIfCancellationRequested();
                local.Save(root);
                return written.Count;
            }
            catch
            {
                foreach (var item in written) File.Delete(item);
                throw;
            }
        }

        internal static void ExportPack(string path, string root, string digest, CancellationToken token)
        {
            var files = new List<string>();
            void Collect(string directory)
            {
                token.ThrowIfCancellationRequested();
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException(L.T("资源包包含链接"));
                if (Directory.Exists(directory))
                {
                    foreach (var item in Directory.EnumerateFileSystemEntries(directory)) Collect(item);
                }
                else files.Add(directory);
            }
            Collect(root);
            if (MaterialPackArchive.Reinspect(root, digest, token) == null) throw new InvalidDataException(L.T("伙伴资源已变化，请重新安装"));
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (string file in files)
            {
                token.ThrowIfCancellationRequested();
                zip.CreateEntryFromFile(file, Path.GetRelativePath(root, file).Replace('\\', '/'), CompressionLevel.NoCompression);
            }
        }
    }
}
