using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace OpenSekai.App.UI
{
    internal enum LibraryIcon
    {
        Back, Search, Add, Refresh, Settings, List, Grid, Check, Wave, Play, More,
        Close, Minus, ChevronRight, Export, Trash, Info, Forward,
        Heart, Comment, Clock, Trophy, Tag, Globe, Download, Browser, User, Bundle, Star, Lock, Edit,
        ModeAuto, ModePractice, ModeConstantScroll, ModeDeath,
        ToFront
    }

    /// <summary>
    /// Shape sprites the library page draws with: rounded rectangles, rings, a soft glow and a
    /// chevron. They are generated once and cached, white with alpha, so an Image tints them with
    /// its color. Rounded shapes are 9-sliced: one small texture serves every size.
    /// <para>
    /// A negative radius is one that came from the skin (<see cref="UiSkin.Frame"/>,
    /// <see cref="UiSkin.Pill"/>): the corner is cut the way <see cref="UiSkin.Corner"/> says, at the
    /// size of its absolute value. A positive radius is always a plain round corner.
    /// </para>
    /// </summary>
    internal static class LibraryShapes
    {
        // Shapes are drawn at twice the canvas size so corners stay sharp on a phone screen.
        private const int SCALE = 2;
        private const float PIXELS_PER_UNIT = 100f * SCALE;
        private const int GLOW_SIZE = 256;
        private const int HEXAGON_SIZE = 320;
        private const int CORNER_KINDS = 4;

        /// <summary>The small corners of a <see cref="UiCorner.Leaf"/>, as a share of its large ones.</summary>
        private const float LEAF_SMALL = 0.22f;

        private static readonly Dictionary<int, Sprite> _roundedRects = new Dictionary<int, Sprite>();
        private static readonly Dictionary<Sprite, float> _frameRadii = new Dictionary<Sprite, float>();
        private static readonly Dictionary<int, Sprite> _hexagons = new Dictionary<int, Sprite>();
        private static readonly Dictionary<long, Sprite> _rings = new Dictionary<long, Sprite>();
        private static readonly Dictionary<long, Sprite> _shadows = new Dictionary<long, Sprite>();
        private static readonly Dictionary<LibraryIcon, Sprite> _icons = new Dictionary<LibraryIcon, Sprite>();
        private static readonly Dictionary<(bool, int, int, int), Sprite> _awardChips = new Dictionary<(bool, int, int, int), Sprite>();
        private static readonly Dictionary<byte, Task<Sprite>> _ditheredBands = new();
        private static Sprite _glow;
        private static Sprite _band;
        private static Sprite _chevron;

        /// <summary>Filled rectangle with the given corner radius, in canvas units.</summary>
        internal static Sprite RoundedRect(float radius)
        {
            float asked = radius;
            UiCorner corner = CornerOf(ref radius);
            return Frame(corner, radius, asked);
        }

        /// <summary>A filled frame with its corners cut as <paramref name="corner"/>, whatever skin is in use.</summary>
        internal static Sprite Frame(UiCorner corner, float radius) => Frame(corner, radius, corner == UiCorner.Round ? radius : -radius);

        private static Sprite Frame(UiCorner corner, float radius, float asked)
        {
            int pixels = Mathf.Max(1, Mathf.RoundToInt(radius * SCALE));
            int key = pixels * CORNER_KINDS + (int)corner;
            if (!_roundedRects.TryGetValue(key, out Sprite sprite) || sprite == null)
            {
                sprite = CreateSliced(corner + "Rect" + pixels, pixels, 0f, corner);
                _roundedRects[key] = sprite;
            }

            _frameRadii.TryAdd(sprite, asked);
            return sprite;
        }

        /// <summary>
        /// The radius <paramref name="sprite"/> was made with by <see cref="RoundedRect"/>, sign and all, so
        /// an outline can match the panel it goes around; false for any other sprite.
        /// </summary>
        internal static bool TryGetFrameRadius(Sprite sprite, out float radius)
        {
            radius = 0f;
            return sprite != null && _frameRadii.TryGetValue(sprite, out radius);
        }

        /// <summary>Splits a signed radius into the corner to cut and the size to cut it at.</summary>
        private static UiCorner CornerOf(ref float radius)
        {
            if (radius >= 0f) return UiCorner.Round;
            radius = -radius;
            return UiSkin.Current.Corner;
        }

        /// <summary>Outline of a rounded rectangle, stroked inward from its edge.</summary>
        internal static Sprite Ring(float radius, float thickness)
        {
            UiCorner corner = CornerOf(ref radius);
            return FrameRing(corner, radius, thickness);
        }

        /// <summary>The outline of <see cref="Frame(UiCorner, float)"/>.</summary>
        internal static Sprite FrameRing(UiCorner corner, float radius, float thickness)
        {
            int pixels = Mathf.Max(1, Mathf.RoundToInt(radius * SCALE));
            int stroke = Mathf.Max(1, Mathf.RoundToInt(thickness * SCALE));
            long key = ((long)corner << 56) | ((long)pixels << 32) | (uint)stroke;
            if (!_rings.TryGetValue(key, out Sprite sprite) || sprite == null)
            {
                sprite = CreateSliced(corner + "Ring" + pixels + "x" + stroke, pixels, stroke, corner);
                _rings[key] = sprite;
            }

            return sprite;
        }

        // Each home destination describes the large discs and rings its widgets will request.
        // Render the misses in one worker job. Idle pages upload one at a time. A tapped
        // page can use the remaining frame budget to upload more.
        internal sealed class RoundPreload
        {
            private readonly List<(int Radius, int Stroke)> _shapes = new();
            private Task<Color32[][]> _draw;
            private int _next;

            internal void Add(float radius, float thickness = 0)
            {
                int r = Mathf.Max(1, Mathf.RoundToInt(radius * SCALE));
                int s = thickness > 0 ? Mathf.Max(1, Mathf.RoundToInt(thickness * SCALE)) : 0;
                if (!Cached(r, s) && !_shapes.Contains((r, s))) _shapes.Add((r, s));
            }

            private static long RingKey(int r, int s) => ((long)UiCorner.Round << 56) | ((long)r << 32) | (uint)s;

            private static bool Cached(int r, int s) => s == 0
                ? _roundedRects.TryGetValue(r * CORNER_KINDS + (int)UiCorner.Round, out var disc) && disc != null
                : _rings.TryGetValue(RingKey(r, s), out var ring) && ring != null;

            internal bool Advance(double deadline)
            {
                if (_next >= _shapes.Count) return true;
                if (_draw == null)
                {
                    _draw = Task.Run(() =>
                    {
                        var buffers = new Color32[_shapes.Count][];
                        for (int i = 0; i < buffers.Length; i++)
                            buffers[i] = DrawRoundPixels(_shapes[i].Radius, _shapes[i].Stroke);
                        return buffers;
                    });
                }
                if (!_draw.IsCompleted) return false;
                var data = _draw.GetAwaiter().GetResult();
                while (_next < _shapes.Count)
                {
                    int index = _next++;
                    var (r, s) = _shapes[index];
                    if (Cached(r, s)) continue;
                    if (s == 0)
                    {
                        var sprite = UploadRound("RoundRect" + r, r, data[index]);
                        _roundedRects[r * CORNER_KINDS + (int)UiCorner.Round] = sprite;
                    }
                    else _rings[RingKey(r, s)] = UploadRound("RoundRing" + r + "x" + s, r, data[index]);
                    data[index] = null;
                    if (Time.realtimeSinceStartupAsDouble >= deadline) break;
                }
                return _next == _shapes.Count;
            }
        }

        /// <summary>A soft shadow; always round, whatever the skin cuts the panel above it to.</summary>
        internal static Sprite Shadow(float radius, float blur)
        {
            int corner = Mathf.RoundToInt(Mathf.Abs(radius) * SCALE);
            int spread = Mathf.RoundToInt(blur * SCALE);
            long key = ((long)corner << 32) | (uint)spread;
            if (_shadows.TryGetValue(key, out Sprite shadow) && shadow != null)
            {
                return shadow;
            }

            int border = corner + spread;
            int size = border * 2 + 2;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size / 2; y++)
            {
                for (int x = 0; x < size / 2; x++)
                {
                    float dx = x + 0.5f - Mathf.Clamp(x + 0.5f, border, size - border);
                    float dy = y + 0.5f - Mathf.Clamp(y + 0.5f, border, size - border);
                    float distance = Mathf.Max(0f, Mathf.Sqrt(dx * dx + dy * dy) - corner);
                    float fade = 1f - Mathf.Clamp01(distance / spread);
                    var color = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * fade * fade));
                    pixels[y * size + x] = pixels[y * size + size - 1 - x] = color;
                }
                System.Array.Copy(pixels, y * size, pixels, (size - 1 - y) * size, size);
            }

            Texture2D texture = CreateTexture("Shadow" + corner + "x" + spread, size, size, pixels);
            shadow = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f),
                PIXELS_PER_UNIT, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            _shadows[key] = shadow;
            return shadow;
        }

        /// <summary>Round blob that fades to nothing at its edge; scale it up for a background glow.</summary>
        internal static Sprite Glow()
        {
            if (_glow == null)
            {
                _glow = CreateGlow();
            }

            return _glow;
        }

        /// <summary>
        /// Horizontal strip, solid through the middle and fading out toward both ends: the band
        /// and the edge lines of a banner. Stretch it to any size.
        /// </summary>
        internal static Sprite Band()
        {
            if (_band == null)
            {
                const int WIDTH = 512;
                const float FADE = 0.3f;
                var pixels = new Color32[WIDTH];
                for (int x = 0; x < WIDTH; x++)
                {
                    float t = (x + 0.5f) / WIDTH;
                    float edge = Mathf.Clamp01(Mathf.Min(t, 1f - t) / FADE);
                    float alpha = edge * edge * (3f - 2f * edge);
                    pixels[x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }

                Texture2D texture = CreateTexture("Band", WIDTH, 1, pixels);
                _band = Sprite.Create(texture, new Rect(0f, 0f, WIDTH, 1f), new Vector2(0.5f, 0.5f), 100f);
            }

            return _band;
        }

        /// <summary>
        /// <see cref="Band"/> with <paramref name="opacity"/> baked in and the ramp dithered: a faint
        /// band tinted by alpha alone shows each 8-bit step as a stripe. Tint it with an opaque color.
        /// </summary>
        internal static Task<Sprite> DitheredBandAsync(byte opacity)
        {
            if (_ditheredBands.TryGetValue(opacity, out var job) &&
                (!job.IsCompleted || (job.IsCompletedSuccessfully && job.Result != null))) return job;
            return _ditheredBands[opacity] = CreateBandAsync(opacity);
        }

        private static async Task<Sprite> CreateBandAsync(byte opacity)
        {
            const int WIDTH = 1024;
            const int HEIGHT = 48;
            var lifetime = Application.isPlaying ? Application.exitCancellationToken : default;
            var pixels = Application.isPlaying
                ? await Task.Run(() => DrawBand(WIDTH, HEIGHT, opacity), lifetime)
                : DrawBand(WIDTH, HEIGHT, opacity);
            lifetime.ThrowIfCancellationRequested();
            Texture2D texture = CreateTexture("Band" + opacity, WIDTH, HEIGHT, pixels);
            return Sprite.Create(texture, new Rect(0f, 0f, WIDTH, HEIGHT), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Color32[] DrawBand(int width, int height, byte opacity)
        {
            const float FADE = 0.3f;
            var pixels = new Color32[width * height];
            // A fixed seed keeps the dither identical between runs, so screenshots stay comparable.
            var random = new System.Random(20261123 + opacity);
            for (int x = 0; x < width; x++)
            {
                float t = (x + 0.5f) / width;
                float edge = Mathf.Clamp01(Mathf.Min(t, 1f - t) / FADE);
                float alpha = edge * edge * (3f - 2f * edge) * opacity;
                for (int y = 0; y < height; y++)
                {
                    float dithered = alpha + (float)random.NextDouble() - 0.5f;
                    pixels[y * width + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(dithered), 0, opacity));
                }
            }

            return pixels;
        }

        /// <summary>
        /// Rounded rectangle in an award's own colors, drawn at exactly <paramref name="size"/> canvas
        /// units: ALL PERFECT runs its prism across, FULL COMBO a gold ramp upward. Both carry a gloss
        /// over the upper half and a bright rim, equally thick on every side. Use it untinted.
        /// </summary>
        internal static Sprite AwardChip(bool allPerfect, Vector2 size, float radius)
        {
            const float RIM = 1.5f * SCALE;
            int width = Mathf.Max(2, Mathf.RoundToInt(size.x * SCALE));
            int height = Mathf.Max(2, Mathf.RoundToInt(size.y * SCALE));
            int corner = Mathf.Min(Mathf.RoundToInt(radius * SCALE), Mathf.Min(width, height) / 2);
            (bool, int, int, int) key = (allPerfect, width, height, corner);
            if (_awardChips.TryGetValue(key, out Sprite sprite) && sprite != null)
            {
                return sprite;
            }

            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    float dx = px - Mathf.Clamp(px, corner, width - corner);
                    float dy = py - Mathf.Clamp(py, corner, height - corner);
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(corner - distance + 0.5f);
                    float u = px / width;
                    float v = py / height;
                    Color color = allPerfect
                        ? LibraryTheme.Colors.AllPerfectAt(u * 0.85f + (1f - v) * 0.15f)
                        : Color.Lerp(LibraryTheme.Colors.FullComboBottom, LibraryTheme.Colors.FullComboTop, v);
                    float gloss = Mathf.SmoothStep(0f, 1f, (v - 0.48f) / 0.52f) * 0.42f;
                    float edge = Mathf.Clamp01(distance - (corner - RIM) + 0.5f);
                    color = Color.Lerp(Color.Lerp(color, Color.white, gloss), Color.white, edge * 0.6f);
                    color.a = alpha;
                    pixels[y * width + x] = color;
                }
            }

            Texture2D texture = CreateTexture((allPerfect ? "AllPerfect" : "FullCombo") + width + "x" + height, width, height, pixels);
            sprite = Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), PIXELS_PER_UNIT);
            _awardChips[key] = sprite;
            return sprite;
        }

        /// <summary>
        /// Pointy-top hexagon with softened corners, filling a square sprite top to bottom. A
        /// <paramref name="stroke"/> above zero draws only its outline, that fraction of the height thick.
        /// </summary>
        internal static Sprite Hexagon(float stroke = 0f)
        {
            int key = Mathf.RoundToInt(stroke * 1000f);
            if (_hexagons.TryGetValue(key, out Sprite sprite) && sprite != null)
            {
                return sprite;
            }

            const int SIZE = HEXAGON_SIZE;
            const float ROUNDING = SIZE * 0.035f;
            float center = SIZE * 0.5f;
            // Circumradius just inside the square, so the top and bottom corners keep their antialiasing.
            float inradius = (center - 1.5f) * 0.8660254f - ROUNDING;
            float strokePixels = stroke * SIZE;
            var pixels = new Color32[SIZE * SIZE];
            // The signed distance is symmetric about both axes.
            for (int y = 0; y < SIZE / 2; y++)
            {
                for (int x = 0; x < SIZE / 2; x++)
                {
                    float distance = HexagonDistance(x + 0.5f - center, y + 0.5f - center, inradius) - ROUNDING;
                    float alpha = Mathf.Clamp01(0.5f - distance);
                    if (strokePixels > 0f)
                    {
                        alpha -= Mathf.Clamp01(0.5f - (distance + strokePixels));
                    }

                    var color = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));
                    pixels[y * SIZE + x] = pixels[(y + 1) * SIZE - 1 - x] = color;
                }
                System.Array.Copy(pixels, y * SIZE, pixels, (SIZE - 1 - y) * SIZE, SIZE);
            }

            Texture2D texture = CreateTexture("Hexagon" + key, SIZE, SIZE, pixels);
            sprite = Sprite.Create(texture, new Rect(0f, 0f, SIZE, SIZE), new Vector2(0.5f, 0.5f), PIXELS_PER_UNIT, 0, SpriteMeshType.FullRect);
            _hexagons[key] = sprite;
            return sprite;
        }

        /// <summary>Signed distance to a pointy-top hexagon centred on the origin.</summary>
        private static float HexagonDistance(float x, float y, float inradius)
        {
            // The flat-top fold, run on swapped axes so the corners point up and down.
            const float KX = -0.8660254f;
            const float KY = 0.5f;
            const float KZ = 0.57735027f;
            float px = Mathf.Abs(y);
            float py = Mathf.Abs(x);
            float fold = 2f * Mathf.Min(KX * px + KY * py, 0f);
            px -= fold * KX;
            py -= fold * KY;
            px -= Mathf.Clamp(px, -KZ * inradius, KZ * inradius);
            py -= inradius;
            return Mathf.Sqrt(px * px + py * py) * Mathf.Sign(py);
        }

        /// <summary>Small downward chevron for dropdown buttons.</summary>
        internal static Sprite Chevron()
        {
            if (_chevron == null)
            {
                _chevron = CreateChevron();
            }

            return _chevron;
        }

        internal static Sprite Icon(LibraryIcon icon)
        {
            if (_icons.TryGetValue(icon, out Sprite sprite) && sprite != null)
            {
                return sprite;
            }

            const int VIEW_SIZE = 24;
            // The bundle also appears at 120 canvas units on the mode card; a star pops to twice its size.
            // A mode icon shows both on its row's tile and, smaller, on the 模式 button.
            bool mipmapped = icon == LibraryIcon.Star || icon >= LibraryIcon.ModeAuto;
            int scale = icon == LibraryIcon.Bundle ? 8 : mipmapped ? 4 : SCALE;
            int size = VIEW_SIZE * scale;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    var point = new Vector2((x + 0.5f) / scale, VIEW_SIZE - (y + 0.5f) / scale);
                    float alpha = Mathf.Clamp01(0.5f - IconDistance(icon, point) * scale);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            // A star mostly shows at a quarter of its texture; without mipmaps its thin points go ragged there.
            Texture2D texture = CreateTexture(icon.ToString(), size, size, pixels, mipmapped);
            sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f * scale);
            _icons[icon] = sprite;
            return sprite;
        }

        private static float IconDistance(LibraryIcon icon, Vector2 point)
        {
            float Line(float ax, float ay, float bx, float by) =>
                DistanceToSegment(point, new Vector2(ax, ay), new Vector2(bx, by)) - 1.05f;
            float Circle(float x, float y, float radius) =>
                Vector2.Distance(point, new Vector2(x, y)) - radius;
            float Ring(float x, float y, float radius) => Mathf.Abs(Circle(x, y, radius)) - 1f;
            float Box(float x, float y)
            {
                Vector2 delta = point - new Vector2(x, y);
                var edge = new Vector2(Mathf.Max(0f, Mathf.Abs(delta.x) - 1.9f),
                    Mathf.Max(0f, Mathf.Abs(delta.y) - 1.9f));
                return Mathf.Abs(edge.magnitude - 1.4f) - 1f;
            }

            switch (icon)
            {
                case LibraryIcon.Back:
                    return Mathf.Min(Line(5, 12, 19, 12),
                        Mathf.Min(Line(5, 12, 11, 6), Line(5, 12, 11, 18)));
                case LibraryIcon.Search:
                    return Mathf.Min(Ring(10.5f, 10.5f, 6.5f), Line(15.5f, 15.5f, 20f, 20f));
                case LibraryIcon.Add:
                    return Mathf.Min(Line(12, 5, 12, 19), Line(5, 12, 19, 12));
                case LibraryIcon.Refresh:
                    return RefreshDistance(point);
                case LibraryIcon.Settings:
                    return Mathf.Min(Mathf.Min(Line(4, 7, 13, 7), Line(19, 7, 21, 7)),
                        Mathf.Min(Mathf.Min(Line(4, 17, 5, 17), Line(11, 17, 21, 17)),
                            Mathf.Min(Ring(16, 7, 2), Ring(8, 17, 2))));
                case LibraryIcon.List:
                    return Mathf.Min(Line(4, 6, 20, 6), Mathf.Min(Line(4, 12, 20, 12), Line(4, 18, 20, 18)));
                case LibraryIcon.Grid:
                    return Mathf.Min(Mathf.Min(Box(7.2f, 7.2f), Box(16.8f, 7.2f)),
                        Mathf.Min(Box(7.2f, 16.8f), Box(16.8f, 16.8f)));
                case LibraryIcon.Bundle:
                    // A diamond cover with two offset sheets beneath it.
                    float layer = Mathf.Min(Line(3, 7, 12, 2.5f), Line(12, 2.5f, 21, 7));
                    float Fold(float y) => Mathf.Min(Line(3, y, 12, y + 4.5f), Line(12, y + 4.5f, 21, y));
                    return Mathf.Min(Mathf.Min(layer, Fold(7)), Mathf.Min(Fold(12), Fold(17)));
                case LibraryIcon.Check:
                    return Mathf.Min(Line(5, 12, 9.5f, 16.5f), Line(9.5f, 16.5f, 19, 7));
                case LibraryIcon.Wave:
                    return Mathf.Min(Mathf.Min(Line(4, 10, 4, 14), Line(9, 5, 9, 19)),
                        Mathf.Min(Line(14, 8, 14, 16), Line(19, 3, 19, 21)));
                case LibraryIcon.Play:
                    return Mathf.Max(6f - point.x, (Mathf.Abs(point.y - 12f) - (20.5f - point.x) * 0.55f) * 0.88f);
                case LibraryIcon.Close:
                    return Mathf.Min(Line(6.5f, 6.5f, 17.5f, 17.5f), Line(17.5f, 6.5f, 6.5f, 17.5f));
                case LibraryIcon.Minus:
                    return Line(5, 12, 19, 12);
                case LibraryIcon.ChevronRight:
                    return Mathf.Min(Line(9, 5.5f, 15.5f, 12), Line(15.5f, 12, 9, 18.5f));
                case LibraryIcon.Export:
                    return Mathf.Min(
                        Mathf.Min(Line(12, 3.5f, 12, 14.5f), Mathf.Min(Line(12, 3.5f, 7.5f, 8), Line(12, 3.5f, 16.5f, 8))),
                        Mathf.Min(Line(5, 13, 5, 20), Mathf.Min(Line(5, 20, 19, 20), Line(19, 20, 19, 13))));
                case LibraryIcon.Info:
                    return Mathf.Min(Ring(12, 12, 9f), Mathf.Min(Line(12, 11, 12, 16.5f), Circle(12, 7.4f, 1.35f)));
                case LibraryIcon.Forward:
                    return Mathf.Min(Line(5, 12, 19, 12),
                        Mathf.Min(Line(19, 12, 13, 6), Line(19, 12, 13, 18)));
                case LibraryIcon.Trash:
                    return Mathf.Min(
                        Mathf.Min(Line(4, 6.5f, 20, 6.5f), Line(9.5f, 3.5f, 14.5f, 3.5f)),
                        Mathf.Min(Mathf.Min(Line(6.5f, 6.5f, 7.5f, 20), Line(17.5f, 6.5f, 16.5f, 20)),
                            Mathf.Min(Line(7.5f, 20, 16.5f, 20), Mathf.Min(Line(10.5f, 10.5f, 10.5f, 16), Line(13.5f, 10.5f, 13.5f, 16)))));
                case LibraryIcon.Heart:
                    return Mathf.Min(Mathf.Min(Circle(8.4f, 9.6f, 4.1f), Circle(15.6f, 9.6f, 4.1f)),
                        Triangle(point, new Vector2(4.6f, 11.2f), new Vector2(19.4f, 11.2f), new Vector2(12f, 19.8f)));
                case LibraryIcon.Comment:
                    return Mathf.Min(RoundedRectRing(point, new Vector2(12f, 10.5f), new Vector2(8f, 6f), 2.5f),
                        Mathf.Min(Line(8.5f, 16.5f, 7.5f, 20.5f), Line(7.5f, 20.5f, 12.5f, 16.5f)));
                case LibraryIcon.Clock:
                    return Mathf.Min(Ring(12, 12, 8.5f), Mathf.Min(Line(12, 12, 12, 7.2f), Line(12, 12, 15.2f, 14.2f)));
                case LibraryIcon.Trophy:
                    return Mathf.Min(
                        Mathf.Min(Mathf.Max(Ring(12, 8.5f, 5f), 8.5f - point.y), Mathf.Min(Line(7, 4.5f, 17, 4.5f),
                            Mathf.Min(Line(7, 4.5f, 7, 8.5f), Line(17, 4.5f, 17, 8.5f)))),
                        Mathf.Min(Line(12, 13.5f, 12, 18.5f), Line(8, 19.5f, 16, 19.5f)));
                case LibraryIcon.Tag:
                    return Mathf.Min(
                        Mathf.Min(Mathf.Min(Line(4.5f, 4.5f, 12, 4.5f), Line(12, 4.5f, 19.5f, 12)),
                            Mathf.Min(Line(19.5f, 12, 12, 19.5f), Mathf.Min(Line(12, 19.5f, 4.5f, 12), Line(4.5f, 12, 4.5f, 4.5f)))),
                        Ring(8.6f, 8.6f, 1.4f));
                case LibraryIcon.Globe:
                    return Mathf.Min(Ring(12, 12, 8.5f),
                        Mathf.Min(Line(3.5f, 12, 20.5f, 12), Mathf.Abs(Ellipse(point, new Vector2(12f, 12f), new Vector2(4f, 8.5f))) - 1f));
                case LibraryIcon.Download:
                    return Mathf.Min(
                        Mathf.Min(Line(12, 3.5f, 12, 14.5f), Mathf.Min(Line(12, 14.5f, 7.5f, 10), Line(12, 14.5f, 16.5f, 10))),
                        Line(5, 19.5f, 19, 19.5f));
                case LibraryIcon.ToFront:
                    // An arrow up against a bar.
                    return Mathf.Min(
                        Mathf.Min(Line(12, 9.5f, 12, 20.5f), Mathf.Min(Line(12, 9.5f, 7.5f, 14), Line(12, 9.5f, 16.5f, 14))),
                        Line(5, 4.5f, 19, 4.5f));
                case LibraryIcon.Browser:
                    return Mathf.Min(RoundedRectRing(point, new Vector2(12f, 12f), new Vector2(8.5f, 7.5f), 2f),
                        Line(3.5f, 9f, 20.5f, 9f));
                case LibraryIcon.User:
                    return Mathf.Min(Ring(12, 8.2f, 3.6f), Mathf.Max(Ring(12, 21.5f, 7.5f), point.y - 20.5f));
                case LibraryIcon.Star:
                    return Star(point - new Vector2(12f, 12f), 10.4f, 12.8f) - 1f;
                case LibraryIcon.Lock:
                    // A solid body under a tall shackle.
                    return Mathf.Min(RoundedRectRing(point, new Vector2(12f, 15.7f), new Vector2(6.6f, 4.8f), 1.4f, true),
                        Mathf.Min(Mathf.Max(Ring(12, 7.6f, 3.9f), point.y - 7.6f), Mathf.Min(Line(8.1f, 7.6f, 8.1f, 12f), Line(15.9f, 7.6f, 15.9f, 12f))));
                case LibraryIcon.Edit:
                    // A pencil writing on a line.
                    return Mathf.Min(
                        Mathf.Min(Mathf.Min(Line(5.5f, 15.5f, 15f, 6f), Line(8.5f, 18.5f, 18f, 9f)),
                            Mathf.Min(Line(15f, 6f, 18f, 9f), Line(13f, 8f, 16f, 11f))),
                        Mathf.Min(Mathf.Min(Line(5.5f, 15.5f, 4.5f, 19.5f), Line(4.5f, 19.5f, 8.5f, 18.5f)), Line(12.5f, 20f, 19.5f, 20f)));
                case LibraryIcon.ModeAuto:
                    // A play head inside a turning arrow: the chart plays itself.
                    return Mathf.Min(RefreshDistance(point),
                        Triangle(point, new Vector2(10f, 8.6f), new Vector2(10f, 15.4f), new Vector2(15.6f, 12f)) - 0.6f);
                case LibraryIcon.ModePractice:
                    // A crosshair on a target.
                    return Mathf.Min(Mathf.Min(Ring(12, 12, 7.2f), Circle(12, 12, 2.3f)),
                        Mathf.Min(Mathf.Min(Line(12, 2.5f, 12, 5.5f), Line(12, 18.5f, 12, 21.5f)),
                            Mathf.Min(Line(2.5f, 12, 5.5f, 12), Line(18.5f, 12, 21.5f, 12))));
                case LibraryIcon.ModeConstantScroll:
                    // Two arrows falling side by side at one speed.
                    float Fall(float x) => Mathf.Min(Line(x, 4.5f, x, 19.5f),
                        Mathf.Min(Line(x, 19.5f, x - 3f, 16f), Line(x, 19.5f, x + 3f, 16f)));
                    return Mathf.Min(Fall(7.5f), Fall(16.5f));
                case LibraryIcon.ModeDeath:
                    // A skull: eyes, nose and the gaps between its teeth are cut out of the solid head.
                    float head = Mathf.Min(Circle(12, 10.2f, 7.6f),
                        RoundedRectRing(point, new Vector2(12f, 17.6f), new Vector2(3.4f, 2.6f), 1.2f, true));
                    float eyes = Mathf.Min(Circle(8.9f, 10.6f, 2.3f), Circle(15.1f, 10.6f, 2.3f));
                    float nose = Triangle(point, new Vector2(12f, 13.3f), new Vector2(10.9f, 15.3f), new Vector2(13.1f, 15.3f));
                    float Gap(float x) => Mathf.Max(Mathf.Abs(point.x - x) - 0.5f, 17.9f - point.y);
                    return Mathf.Max(head, -Mathf.Min(Mathf.Min(eyes, nose), Mathf.Min(Gap(10.6f), Gap(13.4f))));
                default:
                    return Mathf.Min(Circle(5, 12, 1.9f), Mathf.Min(Circle(12, 12, 1.9f), Circle(19, 12, 1.9f)));
            }
        }

        /// <summary>
        /// Signed distance to a four-pointed star about the origin, points up, down and sideways:
        /// <paramref name="radius"/> to its points. Each side is an arc about the spot
        /// <paramref name="center"/> along both axes; farther out than the points makes the waist fuller.
        /// </summary>
        private static float Star(Vector2 point, float radius, float center)
        {
            float x = Mathf.Abs(point.x);
            float y = Mathf.Abs(point.y);
            var p = new Vector2(Mathf.Max(x, y), Mathf.Min(x, y));
            var tip = new Vector2(radius, 0f);
            Vector2 toTip = tip - new Vector2(center, center);
            Vector2 toPoint = p - new Vector2(center, center);

            // Past the end of the arc the tip is nearest.
            bool pastTip = toTip.x * toPoint.y > toTip.y * toPoint.x;
            return pastTip ? Vector2.Distance(p, tip) : toTip.magnitude - toPoint.magnitude;
        }

        /// <summary>Signed distance to a filled triangle (negative inside).</summary>
        private static float Triangle(Vector2 point, Vector2 a, Vector2 b, Vector2 c)
        {
            float edge = Mathf.Min(DistanceToSegment(point, a, b), Mathf.Min(DistanceToSegment(point, b, c), DistanceToSegment(point, c, a)));
            float Side(Vector2 p0, Vector2 p1) => (p1.x - p0.x) * (point.y - p0.y) - (p1.y - p0.y) * (point.x - p0.x);
            float s0 = Side(a, b), s1 = Side(b, c), s2 = Side(c, a);
            bool inside = (s0 >= 0f && s1 >= 0f && s2 >= 0f) || (s0 <= 0f && s1 <= 0f && s2 <= 0f);
            return inside ? -edge : edge;
        }

        /// <summary>Distance to the stroke of a rounded rectangle, one unit either side of its edge, or to its <paramref name="filled"/> area.</summary>
        private static float RoundedRectRing(Vector2 point, Vector2 center, Vector2 halfSize, float radius, bool filled = false)
        {
            Vector2 d = new Vector2(Mathf.Abs(point.x - center.x), Mathf.Abs(point.y - center.y)) - halfSize + new Vector2(radius, radius);
            float outside = new Vector2(Mathf.Max(d.x, 0f), Mathf.Max(d.y, 0f)).magnitude + Mathf.Min(Mathf.Max(d.x, d.y), 0f) - radius;
            return filled ? outside - 1f : Mathf.Abs(outside) - 1f;
        }

        /// <summary>Approximate signed distance to an ellipse's outline.</summary>
        private static float Ellipse(Vector2 point, Vector2 center, Vector2 radii)
        {
            Vector2 p = point - center;
            float k = new Vector2(p.x / radii.x, p.y / radii.y).magnitude;
            return (k - 1f) * Mathf.Min(radii.x, radii.y);
        }

        private static float RefreshDistance(Vector2 point)
        {
            Vector2 center = new Vector2(12f, 12f);
            Vector2 arcStart = new Vector2(20f, 12f);
            Vector2 arcEnd = new Vector2(17.4f, 6.1f);
            Vector2 direction = point - center;
            Vector2 end = arcEnd - center;

            // In the upper-right gap the nearest point on the arc is one of its rounded ends.
            bool inGap = direction.y < 0f && direction.x * end.y - direction.y * end.x < 0f;
            float arc = inGap
                ? Mathf.Min(Vector2.Distance(point, arcStart), Vector2.Distance(point, arcEnd))
                : Mathf.Abs(direction.magnitude - 8f);

            Vector2 arrowCorner = new Vector2(20f, 9f);
            float arrow = Mathf.Min(
                DistanceToSegment(point, new Vector2(20f, 4f), arrowCorner),
                DistanceToSegment(point, arrowCorner, new Vector2(15f, 9f)));
            return Mathf.Min(arc, arrow) - 1f;
        }

        private static Sprite CreateSliced(string name, int radius, float stroke, UiCorner corner = UiCorner.Round)
        {
            if (corner != UiCorner.Round)
            {
                return CreateCut(name, radius, stroke, corner);
            }


            return UploadRound(name, radius, DrawRoundPixels(radius, stroke));
        }

        private static Color32[] DrawRoundPixels(int radius, float stroke)
        {
            // Two extra pixels in the middle give the 9-slice a center to stretch.
            int size = radius * 2 + 2;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size / 2; y++)
            {
                for (int x = 0; x < size / 2; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    float cx = Mathf.Clamp(px, radius, size - radius);
                    float cy = Mathf.Clamp(py, radius, size - radius);
                    float distance = Mathf.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
                    float alpha = Mathf.Clamp01(radius - distance + 0.5f);
                    if (stroke > 0f)
                    {
                        alpha *= Mathf.Clamp01(distance - (radius - stroke) + 0.5f);
                    }

                    var color = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                    pixels[y * size + x] = pixels[y * size + size - 1 - x] = color;
                }
                System.Array.Copy(pixels, y * size, pixels, (size - 1 - y) * size, size);
            }

            return pixels;
        }

        private static Sprite UploadRound(string name, int radius, Color32[] pixels)
        {
            int size = radius * 2 + 2;
            Texture2D texture = CreateTexture(name, size, size, pixels);
            return Sprite.Create(
                texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), PIXELS_PER_UNIT, 0,
                SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }

        /// <summary>
        /// The 9-slice of a frame whose corners are not round. Distances are signed, negative inside:
        /// the box's own, joined with the corner's cut.
        /// </summary>
        private static Sprite CreateCut(string name, int radius, float stroke, UiCorner corner)
        {
            int size = radius * 2 + 2;
            float middle = size * 0.5f;
            float small = Mathf.Max(2f, radius * LEAF_SMALL);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    // Distances to the nearest vertical and horizontal edge of the box.
                    float u = Mathf.Min(px, size - px);
                    float v = Mathf.Min(py, size - py);
                    float distance = -Mathf.Min(u, v);
                    switch (corner)
                    {
                        case UiCorner.Cut:
                            distance = Mathf.Max(distance, (radius - u - v) * 0.70710678f);
                            break;
                        case UiCorner.Scoop:
                            distance = Mathf.Max(distance, radius - Mathf.Sqrt(u * u + v * v));
                            break;
                        default:
                        {
                            // Texture rows run bottom to top: the top left and the bottom right stay round.
                            bool large = (px < middle) == (py > middle);
                            float r = large ? radius : small;
                            if (u < r && v < r)
                            {
                                distance = Mathf.Sqrt((r - u) * (r - u) + (r - v) * (r - v)) - r;
                            }

                            break;
                        }
                    }

                    float alpha = Mathf.Clamp01(0.5f - distance);
                    if (stroke > 0f)
                    {
                        alpha *= Mathf.Clamp01(distance + stroke + 0.5f);
                    }

                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            Texture2D texture = CreateTexture(name, size, size, pixels);
            return Sprite.Create(
                texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), PIXELS_PER_UNIT, 0,
                SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }

        private static Sprite CreateGlow()
        {
            var pixels = new Color32[GLOW_SIZE * GLOW_SIZE];
            float center = GLOW_SIZE * 0.5f;
            // A fixed seed keeps the dither identical between runs, so screenshots stay comparable.
            var random = new System.Random(20261116);
            for (int y = 0; y < GLOW_SIZE; y++)
            {
                for (int x = 0; x < GLOW_SIZE; x++)
                {
                    float dx = (x + 0.5f - center) / center;
                    float dy = (y + 0.5f - center) / center;
                    float falloff = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    float alpha = falloff * falloff * (3f - 2f * falloff) * 255f;
                    // Dither the 8-bit ramp: a smooth dark gradient stretched over the screen bands
                    // visibly without it.
                    alpha += (float)random.NextDouble() - 0.5f;
                    pixels[y * GLOW_SIZE + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha), 0, 255));
                }
            }

            Texture2D texture = CreateTexture("Glow", GLOW_SIZE, GLOW_SIZE, pixels);
            return Sprite.Create(texture, new Rect(0f, 0f, GLOW_SIZE, GLOW_SIZE), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite CreateChevron()
        {
            const int SIZE = 20 * SCALE;
            const float HALF_STROKE = 1.3f * SCALE;
            var pixels = new Color32[SIZE * SIZE];
            // A "v": two strokes from the upper corners down to the middle.
            var left = new Vector2(SIZE * 0.22f, SIZE * 0.64f);
            var right = new Vector2(SIZE * 0.78f, SIZE * 0.64f);
            var bottom = new Vector2(SIZE * 0.5f, SIZE * 0.36f);
            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    var point = new Vector2(x + 0.5f, y + 0.5f);
                    float distance = Mathf.Min(DistanceToSegment(point, left, bottom), DistanceToSegment(point, right, bottom));
                    float alpha = Mathf.Clamp01(HALF_STROKE - distance + 0.5f);
                    pixels[y * SIZE + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            Texture2D texture = CreateTexture("Chevron", SIZE, SIZE, pixels);
            return Sprite.Create(texture, new Rect(0f, 0f, SIZE, SIZE), new Vector2(0.5f, 0.5f), PIXELS_PER_UNIT);
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            Vector2 segment = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(point - a, segment) / segment.sqrMagnitude);
            return Vector2.Distance(point, a + segment * t);
        }

        private static Texture2D CreateTexture(string name, int width, int height, Color32[] pixels, bool mipmaps = false)
        {
            // Uncompressed on purpose: block compression bands soft alpha ramps.
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, mipmaps)
            {
                name = "LibraryShape-" + name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = mipmaps ? FilterMode.Trilinear : FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixelData(pixels, 0);
            texture.Apply(mipmaps, true);
            return texture;
        }
    }
}
