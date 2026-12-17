using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using OpenSekai.App.UI;
using OpenSekai.Shared.Storage;
using Sekai;
using UnityEngine;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.Playback
{
    internal sealed class BackgroundGallery
    {
        internal const long MAX_BYTES = 12 * 1024 * 1024;
        internal const int MAX_IMAGES = 40;
        internal static string Root => Path.Combine(Application.persistentDataPath, "AtlasBackgrounds");
        private static string _previous;

        internal sealed class Photo
        {
            public string Id { get; set; } = Guid.NewGuid().ToString("N");
            public int Zoom { get; set; }
            public int Brightness { get; set; } = 7;
            public float X { get; set; } = .5f;
            public float Y { get; set; } = .5f;

            internal string FileAt(string root)
            {
                if (!Guid.TryParseExact(Id, "N", out _)) throw new InvalidDataException(L.T("图片编号无效"));
                return Path.Combine(root, Id + ".img");
            }

            internal Rect Uv(int width, int height, double aspect)
            {
                var r = Crop(width, height, aspect);
                return new Rect(r[0] / (float)width, 1 - (r[1] + r[3]) / (float)height, r[2] / (float)width, r[3] / (float)height);
            }

            // Image rects in pack skins are measured from the top left.
            internal int[] Crop(int width, int height, double aspect)
            {
                double scale = 1 + Zoom * .25;
                int w = Math.Clamp((int)Math.Round(Math.Min(width, height * aspect) / scale), 1, width);
                int h = Math.Clamp((int)Math.Round(Math.Min(height, width / aspect) / scale), 1, height);
                return new[] { (int)Math.Round((width - w) * X), (int)Math.Round((height - h) * Y), w, h };
            }
        }

        public List<Photo> Images { get; set; } = new();
        public Dictionary<string, string> Bindings { get; set; } = new();
        public string Wallpaper { get; set; }
        public string Global { get; set; }
        public bool Shuffle { get; set; }

        internal static BackgroundGallery Read(string root)
        {
            string path = Path.Combine(root, "index.json");
            if (!File.Exists(path)) return new BackgroundGallery();
            return Parse(File.ReadAllText(path));
        }

        internal static BackgroundGallery Parse(string json)
        {
            var data = JsonConvert.DeserializeObject<BackgroundGallery>(json);
            if (data?.Images == null || data.Bindings == null || data.Images.Count > MAX_IMAGES ||
                data.Images.Any(p => p == null || !Guid.TryParseExact(p.Id, "N", out _) || (uint)p.Zoom > 4 ||
                    p.Brightness is < 1 or > 10 || !(p.X >= 0 && p.X <= 1 && p.Y >= 0 && p.Y <= 1)))
                throw new InvalidDataException(L.T("图库索引损坏"));
            var ids = new HashSet<string>(data.Images.Select(p => p.Id), StringComparer.Ordinal);
            if (ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() != data.Images.Count || data.Bindings.Values.Any(id => !ids.Contains(id)) ||
                (data.Wallpaper != null && !ids.Contains(data.Wallpaper)) || (data.Global != null && !ids.Contains(data.Global)))
                throw new InvalidDataException(L.T("图库图片编号重复或关联失效"));
            return data;
        }

        internal void Save(string root) =>
            AtomicFile.WriteAllText(Path.Combine(root, "index.json"), JsonConvert.SerializeObject(this));

        internal Photo Select(string key, string previous, System.Random random)
        {
            if (Bindings.TryGetValue(key, out string id)) return Images.Find(p => p.Id == id);
            if (!Shuffle) return Images.Find(p => p.Id == Global);
            var pool = Images.Where(p => Images.Count == 1 || p.Id != previous).ToArray();
            return pool.Length == 0 ? null : pool[random.Next(pool.Length)];
        }

        internal void Remove(Photo photo)
        {
            Images.Remove(photo);
            if (Wallpaper == photo.Id) Wallpaper = null;
            if (Global == photo.Id) Global = null;
            if (Images.Count == 0) Shuffle = false;
            foreach (string key in Bindings.Where(p => p.Value == photo.Id).Select(p => p.Key).ToArray()) Bindings.Remove(key);
        }

        internal static byte[] ReadImage(string path)
        {
            if (new FileInfo(path).Length > MAX_BYTES) throw new InvalidDataException(L.T("图片超过 12 MiB"));
            var data = File.ReadAllBytes(path);
            if (!ImageBounds.HeaderFits(data)) throw new InvalidDataException(L.T("请选择 PNG 或 JPEG，最长边 4096，最多 8388608 像素"));
            return data;
        }

        internal static Texture2D Decode(byte[] data)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            try
            {
                if (!texture.LoadImage(data, true) || !ImageBounds.Fits(texture.width, texture.height))
                    throw new InvalidDataException(L.T("图片无法解码或尺寸过大"));
                return texture;
            }
            catch { UnityEngine.Object.Destroy(texture); throw; }
        }

        internal static async Task<LiveBackgroundSkin> ForChart(string chart, CancellationToken token)
        {
            string root = Root;
            string previous = _previous;
            var (photo, data) = await Task.Run(() =>
            {
                var selected = Read(root).Select(chart, previous, new System.Random());
                return (selected, selected == null ? null : ReadImage(selected.FileAt(root)));
            }, token);
            token.ThrowIfCancellationRequested();
            if (photo == null) return null;
            var texture = Decode(data);
            try
            {
                var crop = photo.Crop(texture.width, texture.height, Screen.width / (double)Math.Max(1, Screen.height));
                var skin = LiveBackgroundSkin.FromGallery(texture, crop, photo.Brightness / 10f);
                _previous = photo.Id;
                return skin;
            }
            catch { UnityEngine.Object.Destroy(texture); throw; }
        }
    }
}
