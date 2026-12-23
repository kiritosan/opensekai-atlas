using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Localization;

namespace OpenSekai.Infrastructure.Packages
{
    internal static class MaterialPackArchive
    {
        // Archive limits apply before decoding. Each selected category also has a decoded budget.
        internal const string WING_VIDEO = "dj-wings.mp4";
        internal const int MAX_FILE_BYTES = 8 * 1024 * 1024;
        private const int MAX_MOC_BYTES = 24 * 1024 * 1024;
        private const int MAX_ARCHIVE_BYTES = 64 * 1024 * 1024;
        internal const long MAX_ZIP_BYTES = MAX_ARCHIVE_BYTES + 1024 * 1024;
        private static readonly UTF8Encoding _utf8 = new(false, true);

        internal static InstalledMaterialPack Unpack(string zipPath, string stage, long? available, CancellationToken token)
        {
            using var file = File.OpenRead(zipPath);
            if (file.Length > MAX_ZIP_BYTES) throw new InvalidDataException(L.T("资源包 ZIP 过大。"));
            CheckDirectory(file);
            file.Position = 0;
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            if (zip.Entries.Count > MAX_ENTRIES) throw new InvalidDataException(L.T("资源包最多支持 256 项。"));
            var files = new SortedSet<string>(StringComparer.Ordinal);
            var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                token.ThrowIfCancellationRequested();
                string name = entry.FullName;
                bool directory = name.EndsWith("/", StringComparison.Ordinal);
                if (directory) name = name.Substring(0, name.Length - 1);
                MaterialPackManifest.CheckPath(name);
                if (!entries.Add(name)) throw new InvalidDataException(L.T("重复 ZIP 路径 {0}", name));
                string prefix = "";
                foreach (string part in name.Split('/'))
                {
                    prefix = prefix.Length == 0 ? part : prefix + "/" + part;
                    if (paths.TryGetValue(prefix, out string previous) && prefix != previous)
                        throw new InvalidDataException(L.T("ZIP 路径大小写冲突 {0}", prefix));
                    paths[prefix] = prefix;
                }
                total += entry.Length;
                if (total > MAX_ARCHIVE_BYTES)
                    throw new InvalidDataException(L.T("资源包解压后超过 {0} MB 上限。", MAX_ARCHIVE_BYTES / (1024 * 1024)));
                if (entry.Length > FileBudget(name) || directory && entry.Length != 0
                    || name == "pack.json" && entry.Length > 256 * 1024)
                    throw new InvalidDataException(L.T("资源包文件超过大小限制 {0}", name));
                if (!directory) files.Add(name);
            }
            if (!files.Contains("pack.json")) throw new InvalidDataException(L.T("资源包根目录缺少 pack.json。"));
            SafeZipExtractor.Extract(zip, stage, _ => token.ThrowIfCancellationRequested(), available);
            return Inspect(stage, files, token);
        }

        internal const int MAX_ENTRIES = 256;
        // 256 headers with long names and extra fields still fit; ZipArchive reads it all into memory.
        internal const long MAX_DIRECTORY_BYTES = 1024 * 1024;

        /// <summary>
        /// Reads the entry count and central directory size from the end record (and its ZIP64 form)
        /// before ZipArchive builds an entry object for every header (R-C-g4).
        /// </summary>
        internal static void CheckDirectory(Stream file)
        {
            const int END_SIZE = 22;
            int tail = (int)Math.Min(file.Length, END_SIZE + ushort.MaxValue);
            if (tail < END_SIZE) throw new InvalidDataException(L.T("资源包不是有效的 ZIP。"));
            var buffer = new byte[tail];
            file.Position = file.Length - tail;
            ReadExactly(file, buffer, 0, tail);
            int end = -1;
            for (int i = tail - END_SIZE; i >= 0; i--)
                if (Read32(buffer, i) == 0x06054b50u) { end = i; break; }
            if (end < 0) throw new InvalidDataException(L.T("资源包不是有效的 ZIP。"));
            ulong count = Read16(buffer, end + 10);
            ulong size = Read32(buffer, end + 12);
            if (count == ushort.MaxValue || size == uint.MaxValue)
            {
                // A ZIP64 locator sits right before the end record and points at the ZIP64 end record.
                if (end < 20 || Read32(buffer, end - 20) != 0x07064b50u) throw new InvalidDataException(L.T("资源包不是有效的 ZIP。"));
                ulong at = Read64(buffer, end - 20 + 8);
                if (at > (ulong)file.Length - 56) throw new InvalidDataException(L.T("资源包不是有效的 ZIP。"));
                var record = new byte[56];
                file.Position = (long)at;
                ReadExactly(file, record, 0, record.Length);
                if (Read32(record, 0) != 0x06064b50u) throw new InvalidDataException(L.T("资源包不是有效的 ZIP。"));
                count = Read64(record, 32);
                size = Read64(record, 40);
            }
            if (count > MAX_ENTRIES) throw new InvalidDataException(L.T("资源包最多支持 256 项。"));
            if (size > MAX_DIRECTORY_BYTES) throw new InvalidDataException(L.T("资源包的 ZIP 目录过大。"));
        }

        private static void ReadExactly(Stream stream, byte[] buffer, int offset, int count)
        {
            while (count > 0)
            {
                int read = stream.Read(buffer, offset, count);
                if (read <= 0) throw new InvalidDataException(L.T("资源包不是有效的 ZIP。"));
                offset += read;
                count -= read;
            }
        }

        private static ulong Read16(byte[] b, int i) => (ulong)(b[i] | b[i + 1] << 8);
        private static uint Read32(byte[] b, int i) => (uint)(b[i] | b[i + 1] << 8 | b[i + 2] << 16 | b[i + 3] << 24);
        private static ulong Read64(byte[] b, int i) => Read32(b, i) | (ulong)Read32(b, i + 4) << 32;

        /// <summary>
        /// Re-reads an installed revision's own files and manifest, for an index written before
        /// the manifest's extensions were read. Null when the files no longer match the digest.
        /// </summary>
        internal static InstalledMaterialPack Reinspect(string versionRoot, string expectedDigest, CancellationToken token)
        {
            var root = Path.GetFullPath(versionRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var files = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                token.ThrowIfCancellationRequested();
                string full = Path.GetFullPath(path);
                if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return null;
                if (new FileInfo(full).Length > FileBudget(full)) return null;
                files.Add(full.Substring(root.Length + 1).Replace('\\', '/'));
            }
            if (!files.Contains("pack.json")) return null;
            var pack = Inspect(root, files, token);
            return pack.Digest == expectedDigest ? pack : null;
        }

        /// <summary>Reads a file of an installed revision and checks it still has the hash the index recorded.</summary>
        internal static byte[] ReadVerified(string path, string expectedHash)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > FileBudget(path)) throw new InvalidDataException(L.T("文件大小已改变。"));
            using var reader = new BinaryReader(stream);
            var bytes = reader.ReadBytes((int)stream.Length);
            if (Hex(Hash(bytes)) != expectedHash) throw new InvalidDataException(L.T("文件内容与安装修订不符。"));
            return bytes;
        }

        private static InstalledMaterialPack Inspect(string stage, SortedSet<string> files, CancellationToken token)
        {
            using var digestBytes = new MemoryStream();
            using var digest = new BinaryWriter(digestBytes, _utf8, true);
            var media = new Dictionary<string, (string hash, MaterialPackWave wave)>(StringComparer.Ordinal);
            var images = new Dictionary<string, (string hash, int width, int height)>(StringComparer.Ordinal);
            var rig = new Dictionary<string, string>(StringComparer.Ordinal);
            long rigPixels = 0, portraitPixels = 0, effectPixels = 0;
            string videoHash = null;
            var cubismFiles = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string name in files)
            {
                token.ThrowIfCancellationRequested();
                byte[] bytes = File.ReadAllBytes(Path.Combine(stage, name));
                byte[] hash = Hash(bytes);
                byte[] pathBytes = _utf8.GetBytes(name);
                digest.Write(pathBytes.Length);
                digest.Write(pathBytes);
                digest.Write(hash.Length);
                digest.Write(hash);
                if (name == "pack.json") continue;
                if (name.StartsWith("dj-rig/", StringComparison.Ordinal))
                {
                    if (name.EndsWith(".png", StringComparison.Ordinal))
                    {
                        var size = MaterialPackTexture.Dimensions(bytes, name);
                        if (name.StartsWith("dj-rig/left/", StringComparison.Ordinal) ||
                            name.StartsWith("dj-rig/right/", StringComparison.Ordinal))
                            rigPixels += (long)size.width * size.height;
                        else if (name.StartsWith("dj-rig/buttons/", StringComparison.Ordinal))
                        {
                            if (size.width != 596 || size.height != 133) throw new InvalidDataException(name);
                        }
                        else if (name.StartsWith("dj-rig/fx/", StringComparison.Ordinal))
                        {
                            effectPixels += (long)size.width * size.height;
                            if (effectPixels > 3 * 1024 * 1024) throw new InvalidDataException(name);
                        }
                        else portraitPixels += (long)size.width * size.height;
                        if (portraitPixels > 12 * 1024 * 1024) throw new InvalidDataException(name);
                        if (rigPixels > 24 * 1024 * 1024) throw new InvalidDataException(name);
                    }
                    rig.Add(name, Hex(hash));
                    continue;
                }
                if (name == WING_VIDEO)
                {
                    if (bytes.Length < 32 || Encoding.ASCII.GetString(bytes, 4, 4) != "ftyp")
                        throw new InvalidDataException(WING_VIDEO);
                    videoHash = Hex(hash);
                    continue;
                }
                if (MaterialCompanionAsset.IsCubismFile(name))
                {
                    cubismFiles.Add(name, Hex(hash));
                    continue;
                }
                if (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    var (width, height) = MaterialPackTexture.Dimensions(bytes, name);
                    images.Add(name, (Hex(hash), width, height));
                    continue;
                }
                if (!name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(L.T("需要 WAV 或 PNG：{0}", name));
                try { media.Add(name, (Hex(hash), MaterialPackWave.Read(bytes))); }
                // L10N: {0} is a file in the pack, {1} what is wrong with it.
            catch (InvalidDataException e) { throw new InvalidDataException(L.T("{0}：{1}", name, e.Message), e); }
            }
            string json = _utf8.GetString(File.ReadAllBytes(Path.Combine(stage, "pack.json"))).TrimStart('\uFEFF');
            var pack = MaterialPackManifest.Parse(json, Hex(Hash(digestBytes.ToArray())), media, images, cubismFiles);
            if (rig.Count != 0)
            {
                DjRigFiles.Validate(rig);
                var hosts = pack.Groups.Where(g => g.Category == MaterialCategories.DJ &&
                    g.Sprites.ContainsKey("dj.background.wings")).ToArray();
                if (hosts.Length != 1) throw new InvalidDataException("dj.background.wings");
                hosts[0].Sprites["dj.background.wings"].RigFiles = rig;
            }
            if (videoHash != null)
            {
                bool attached = false;
                foreach (var group in pack.Groups)
                {
                    if (group.Category != MaterialCategories.DJ ||
                        !group.Sprites.TryGetValue("dj.background.wings", out var wings)) continue;
                    wings.WingVideoHash = videoHash;
                    attached = true;
                }
                if (!attached) throw new InvalidDataException(WING_VIDEO);
            }
            var unused = new HashSet<string>(cubismFiles.Keys, StringComparer.Ordinal);
            foreach (var group in pack.Groups)
            {
                if (!group.Sprites.TryGetValue(MaterialHudSlots.COMPANION_IDLE, out var idle)
                    || idle.CompanionAsset == null) continue;
                InspectCompanion(stage, idle.CompanionAsset, images);
                unused.ExceptWith(idle.CompanionAsset.Files.Keys);
            }
            if (unused.Count > 0) throw new InvalidDataException(L.T("存在未声明的 Cubism 文件：{0}", string.Join(", ", unused)));
            return pack;
        }

        private static void InspectCompanion(string stage, MaterialCompanionAsset asset,
            IReadOnlyDictionary<string, (string hash, int width, int height)> images)
        {
            foreach (var path in asset.Motions.Values.Concat(asset.SceneMotions.SelectMany(set => set.Values))
                         .Select(m => m.Expression).Where(p => p != null).Distinct())
                MaterialCompanionExpression.Decode(_utf8.GetString(File.ReadAllBytes(Path.Combine(stage, path))).TrimStart('\uFEFF'));
            JObject model;
            try { model = JObject.Parse(_utf8.GetString(File.ReadAllBytes(Path.Combine(stage, asset.File))).TrimStart('\uFEFF')); }
            catch (Newtonsoft.Json.JsonException e) { throw new InvalidDataException(L.T("无效的 Cubism 模型清单：{0}", asset.File), e); }
            if (model["FileReferences"] is not JObject refs || refs["Textures"] is not JArray textures
                || textures.Count == 0)
                throw new InvalidDataException(L.T("Cubism 模型缺少文件引用或贴图：{0}", asset.File));
            string directory = asset.File.Substring(0, asset.File.LastIndexOf('/') + 1);
            CheckReference(refs["Moc"], ".moc3");
            var texturePaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var texture in textures) texturePaths.Add(CheckReference(texture, ".png"));
            CheckOptional("Physics", ".physics3.json");
            CheckOptional("UserData", ".userdata3.json");
            CheckOptional("DisplayInfo", ".cdi3.json");
            CheckOptional("Pose", ".pose3.json");
            asset.TextureBytes = texturePaths.Sum(path => (long)images[path].width * images[path].height * 4);

            void CheckOptional(string name, string extension)
            {
                if (refs[name] != null && !(refs[name].Type == JTokenType.String && (string)refs[name] == ""))
                    CheckReference(refs[name], extension);
            }

            string CheckReference(JToken token, string extension)
            {
                if (token?.Type != JTokenType.String)
                    throw new InvalidDataException(L.T("无效的 Cubism 文件引用：{0}", asset.File));
                string path = (string)token;
                MaterialPackManifest.CheckPath(path);
                string fullPath = directory + path;
                if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase) || !asset.Files.ContainsKey(fullPath))
                    throw new InvalidDataException(L.T("找不到已声明的 Cubism 文件：{0}", fullPath));
                return fullPath;
            }
        }

        internal static byte[] Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return sha.ComputeHash(bytes);
        }

        internal static string Hex(byte[] hash) => BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();

        private static int FileBudget(string path) =>
            path.EndsWith(".moc3", StringComparison.OrdinalIgnoreCase) ? MAX_MOC_BYTES : MAX_FILE_BYTES;

    }
}
