using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.Shared.Localization;
using Sekai;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal static class LibraryUi
    {
        private static readonly Action<TMP_TextInfo> _evenLetterGaps = EvenLetterGaps;
        private static readonly string[] _cjkFontCandidates =
        {
            "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Noto Sans CJK SC",
            "Source Han Sans SC", "PingFang SC", "Hiragino Sans GB", "Arial Unicode MS"
        };

        private static TMP_FontAsset _cjkFontAsset;
        private static TMP_FontAsset _boldCjkFontAsset;
        private static TMP_FontAsset _condensedFontAsset;
        private static TMP_FontAsset _bakedCondensed;
        private static bool _cjkFontResolved;
        private static LanguageInfo _fontLanguage;

        private const string CONDENSED_WARM_CHARACTERS =
            " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~";

        /// <summary>
        /// Signs the pages build into their numbers and captions (4 × 2, −12 ms, 1–3, A → B). None
        /// is in the baked atlases, and a glyph added after start-up costs a long frame each time.
        /// </summary>
        private const string SYMBOL_WARM_CHARACTERS = "×−–—→←↑↓·…•±°";

        /// <summary>
        /// The outermost canvas above <paramref name="component"/>, or null. The pages hide by switching
        /// this one off and leave their objects active, so OnDisable does not mark a page going away:
        /// a part that must stop or let go then reads this canvas instead.
        /// </summary>
        internal static Canvas RootCanvasOf(Component component)
        {
            Canvas root = null;
            for (Transform parent = component.transform; parent != null; parent = parent.parent)
            {
                if (parent.TryGetComponent(out Canvas canvas)) root = canvas;
            }

            return root;
        }

        /// <summary>
        /// Runs a part's build to the end. A part that can build in pieces takes <c>stepwise</c>: its
        /// owner then advances <c>Steps</c> one piece per build step, and everyone else gets it whole.
        /// </summary>
        internal static void RunSteps(IEnumerator<object> steps)
        {
            while (steps.MoveNext()) { }
        }

        /// <summary>False while the page holding <paramref name="component"/> is hidden (see <see cref="IsShown"/>).</summary>
        internal static bool IsOnShownCanvas(Component component)
        {
            // A card that hides by switching its own canvas off (LibraryModal's stayAwake) is not drawn either.
            Canvas root = null;
            for (Transform parent = component.transform; parent != null; parent = parent.parent)
            {
                if (!parent.TryGetComponent(out Canvas canvas)) continue;
                if (!canvas.enabled) return false;
                root = canvas;
            }

            return root == null || IsShown(root);
        }

        /// <summary>
        /// True while the outermost canvas <paramref name="root"/> is drawn. A page hides either by switching
        /// its canvas off or, once drawn ahead, by switching off only the camera that draws it.
        /// </summary>
        /// <summary>
        /// The canvases from <paramref name="component"/> up to its root, innermost first, for a per-frame
        /// <see cref="IsChainShown"/>. Rebuild it when the hierarchy changes (OnTransformParentChanged,
        /// OnCanvasHierarchyChanged).
        /// </summary>
        internal static Canvas[] CanvasChainOf(Component component)
        {
            var chain = new List<Canvas>(2);
            for (Transform parent = component.transform; parent != null; parent = parent.parent)
            {
                if (parent.TryGetComponent(out Canvas canvas)) chain.Add(canvas);
            }

            return chain.ToArray();
        }

        /// <summary><see cref="IsOnShownCanvas"/> over a chain from <see cref="CanvasChainOf"/>.</summary>
        internal static bool IsChainShown(Canvas[] chain)
        {
            for (int i = 0; i < chain.Length; i++)
            {
                if (chain[i] == null || !chain[i].enabled) return false;
            }

            return chain.Length == 0 || IsShown(chain[chain.Length - 1]);
        }

        internal static bool IsShown(Canvas root) =>
            root.enabled && (root.renderMode != RenderMode.ScreenSpaceCamera || root.worldCamera == null || root.worldCamera.enabled);

        /// <summary>
        /// A page that hides by switching only its camera off says so here, since none of its components
        /// hears that as a change to their canvas. A gesture in progress listens while it lasts and lets go
        /// when the outermost canvas named is its own.
        /// </summary>
        internal static event Action<Canvas> PageHidden;

        internal static void RaisePageHidden(Canvas root) => PageHidden?.Invoke(root);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPageHidden() => PageHidden = null;

        internal static void UseCondensedFont(TextMeshProUGUI label)
        {
            TMP_FontAsset condensed = ResolveCondensedFont();
            if (condensed != null)
            {
                label.font = condensed;
                label.fontStyle &= ~FontStyles.Bold;
            }
        }

        private static TMP_FontAsset ResolveCondensedFont()
        {
            if (_condensedFontAsset == null)
            {
                Font font = ResourceCatalog.CondensedTtfFont.Load();
                if (font != null)
                {
                    _condensedFontAsset = TMP_FontAsset.CreateFontAsset(font);
                    TMP_FontAsset fallback = ResolveCjkFont();
                    if (fallback != null)
                    {
                        _condensedFontAsset.fallbackFontAssetTable = new List<TMP_FontAsset> { fallback };
                    }
                }
            }

            return _condensedFontAsset;
        }

        internal static void UseSpacedCondensedFont(TextMeshProUGUI label, float spacing, bool bakedLetters = false)
        {
            // The shipped atlas already contains the full Latin alphabet used by fixed captions.
            if (bakedLetters && (_bakedCondensed != null || ResourceCatalog.CondensedLatinFont.TryLoad(out _bakedCondensed)))
            {
                label.font = _bakedCondensed;
                label.fontStyle &= ~FontStyles.Bold;
            }
            else UseCondensedFont(label);
            SetLetterSpacing(label, spacing);
        }

        /// <summary>
        /// The small spaced line over a title, its text from <c>L.Eyebrow</c>. In languages not written in
        /// Chinese characters, kana or hangul it holds a translated subtitle written in normal case, so the
        /// label shows it in capitals like the English word it replaces.
        /// </summary>
        internal static void UseEyebrowFont(TextMeshProUGUI label, float spacing)
        {
            UseSpacedCondensedFont(label, spacing);
            label.fontStyle |= FontStyles.UpperCase;
        }

        /// <summary>Smallest size, as a share of the authored one, <see cref="FitWidth"/> shrinks a label to.</summary>
        internal const float FIT_MIN_RATIO = 0.75f;

        /// <summary>
        /// For a fixed-width control (a button, a tab, a card title): text too long for it shrinks, down to
        /// <see cref="FIT_MIN_RATIO"/> of its size, before it is cut with an ellipsis. Translations run longer
        /// than the Chinese the controls were drawn for. Text that fits keeps its size and costs one layout
        /// pass, so this stays off list rows, which rebind their text while scrolling (ui-frame-budget).
        /// </summary>
        internal static void FitWidth(TextMeshProUGUI label)
        {
            float size = label.enableAutoSizing ? label.fontSizeMax : label.fontSize;
            label.fontSizeMax = size;
            label.fontSizeMin = Mathf.Floor(size * FIT_MIN_RATIO);
            label.enableAutoSizing = true;
            label.overflowMode = TextOverflowModes.Ellipsis;
        }

        /// <summary>Changes a label's size; a <see cref="FitWidth"/> label keeps shrinking from the new size.</summary>
        internal static void SetFontSize(TextMeshProUGUI label, float size)
        {
            label.fontSize = size;
            if (!label.enableAutoSizing) return;
            label.fontSizeMax = size;
            label.fontSizeMin = Mathf.Floor(size * FIT_MIN_RATIO);
        }

        /// <summary>
        /// Letter spacing tuned for Chinese prose: kept in the CJK languages, dropped in the others, where
        /// spaced-out lowercase reads poorly. Spaced capitals (eyebrows, the wordmark) use
        /// <see cref="SetLetterSpacing"/> and keep their spacing in every language.
        /// </summary>
        internal static void SetTextSpacing(TextMeshProUGUI label, float spacing)
        {
            SetLetterSpacing(label, L.Language.IsCjk ? spacing : 0f);
        }

        internal static void SetLetterSpacing(TextMeshProUGUI label, float spacing)
        {
            // TMP can suppress characterSpacing on a kern pair. Keep explicit tracking independent
            // of which pair records the shared dynamic font has loaded when this label rebuilds.
            label.fontFeatures.Remove(OTL_FeatureTag.kern);
            // Animation and recycled rows may reapply the style to the same label.
            label.OnPreRenderText -= _evenLetterGaps;
            label.OnPreRenderText += _evenLetterGaps;
            label.characterSpacing = spacing;
            label.havePropertiesChanged = true;
        }

        private static void EvenLetterGaps(TMP_TextInfo textInfo)
        {
            if (textInfo.lineCount != 1)
            {
                return;
            }

            TMP_CharacterInfo[] characters = textInfo.characterInfo;
            float totalGap = 0f;
            int gapCount = 0;
            for (int i = 1; i < textInfo.characterCount; i++)
            {
                if (IsUppercaseLetterPair(characters[i - 1], characters[i]))
                {
                    totalGap += characters[i].bottomLeft.x - characters[i - 1].topRight.x;
                    gapCount++;
                }
            }

            if (gapCount == 0)
            {
                return;
            }

            // Redistribute the space between uppercase letters, keeping other gaps and the total width.
            float gap = totalGap / gapCount;
            float offset = 0f;
            for (int i = 1; i < textInfo.characterCount; i++)
            {
                TMP_CharacterInfo character = characters[i];
                if (!character.isVisible)
                {
                    continue;
                }

                TMP_CharacterInfo previous = characters[i - 1];
                if (IsUppercaseLetterPair(previous, character))
                {
                    offset += gap - (character.bottomLeft.x - previous.topRight.x);
                }

                Vector3[] vertices = textInfo.meshInfo[character.materialReferenceIndex].vertices;
                for (int corner = 0; corner < 4; corner++)
                {
                    vertices[character.vertexIndex + corner].x += offset;
                }
            }
        }

        private static bool IsUppercaseLetterPair(TMP_CharacterInfo left, TMP_CharacterInfo right)
        {
            return left.isVisible && right.isVisible && left.character is >= 'A' and <= 'Z' && right.character is >= 'A' and <= 'Z';
        }

        internal static RectTransform CreateRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        internal static Image CreateImage(string name, Transform parent, Color32 color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image image = go.GetComponent<Image>();
            image.color = color;
            return image;
        }

        /// <summary>
        /// The library labels mix simplified Chinese with the project's Japanese typeface, so this page
        /// resolves a CJK font itself: the project's dynamic asset first (it ships with the ellipsis
        /// glyph already baked), then the bundled TTF, then an installed OS family. Every source still
        /// goes through <see cref="EnsureRequiredGlyphs"/> as a belt-and-braces guard.
        /// </summary>
        /// <summary>Drops the page fonts resolved for the previous language; the next label resolves them again.</summary>
        private static void ForgetFonts()
        {
            _cjkFontAsset = null;
            _boldCjkFontAsset = null;
            _cjkFontResolved = false;
            _bakedGlyphs[0] = null;
            _bakedGlyphs[1] = null;
        }

        private static TMP_FontAsset ResolveCjkFont()
        {
            if (_cjkFontResolved && _fontLanguage == L.Language)
            {
                return _cjkFontAsset;
            }

            // A language with other glyph forms (Japanese) draws with other fonts: resolve them again.
            if (_cjkFontResolved) ForgetFonts();
            _cjkFontResolved = true;
            _fontLanguage = L.Language;

            // Preferred: the project's own dynamic asset. It is a real serialized TMP asset, and the
            // ellipsis glyph is baked into it at edit time, so TMP's overflow mode finds the character
            // without any runtime rasterization. That mattered: building an asset from the TTF with
            // CreateFontAsset at runtime only produced the character entry, not its glyph, on device —
            // the seed logged "has=True chars=1" and TMP still truncated every label 0.8 s later.
            _cjkFontAsset = LoadProjectFontFallback();

            // Second: the bundled TTF, for a build whose font asset is missing from Resources.
            if (_cjkFontAsset == null)
            {
                _cjkFontAsset = LoadBundledFont();
            }

            string[] installed = Font.GetOSInstalledFontNames();
            for (int i = 0; i < _cjkFontCandidates.Length && _cjkFontAsset == null; i++)
            {
                string candidate = FindInstalledFont(installed, _cjkFontCandidates[i]);
                if (candidate == null)
                {
                    continue;
                }

                _cjkFontAsset = CreateFontAsset(candidate);
            }

            // GDI may report localized family names (for example "微软雅黑" on a zh-CN system),
            // so fall back to substring markers in both languages.
            string[] markers = { "YaHei", "雅黑", "SimHei", "黑体", "MSYH", "DengXian", "等线", "SimSun", "宋体", "Noto Sans SC", "Noto Sans CJK", "Source Han" }; // l10n-ignore: font family names
            for (int m = 0; m < markers.Length && _cjkFontAsset == null; m++)
            {
                for (int i = 0; i < installed.Length && _cjkFontAsset == null; i++)
                {
                    if (installed[i].IndexOf(markers[m], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _cjkFontAsset = CreateFontAsset(installed[i]);
                    }
                }
            }

            if (_cjkFontAsset == null)
            {
                _cjkFontAsset = LoadProjectFontFallback();
            }

            Debug.Log("[LibraryScreen] CJK font: " + (_cjkFontAsset != null ? _cjkFontAsset.name : "<none>")
                + " / os fonts: " + installed.Length
                + " / first: " + string.Join(" | ", installed, 0, Math.Min(12, installed.Length)));
            if (_condensedFontAsset != null) LanguageFonts.LinkFallback(_condensedFontAsset, _cjkFontAsset);
            return EnsureRequiredGlyphs(_cjkFontAsset);
        }

        private static readonly HashSet<uint>[] _bakedGlyphs = new HashSet<uint>[GlyphWarmCache.FONT_COUNT];
        private static string[] _keptGlyphs;

        /// <summary>
        /// Where the glyph cache lives. Null leaves it to the player's data folder, and to nothing
        /// in the editor, where the fonts already keep what they add and tests must not write there.
        /// </summary>
        internal static string GlyphCachePath { get; set; }

        /// <summary>
        /// Adds the glyphs of <paramref name="text"/>, and those earlier sessions had to add, to the
        /// page fonts ahead of the labels that will show them. Added in one batch they cost a
        /// fraction of what the same glyphs cost when each label adds its own in the frame it
        /// first draws.
        /// </summary>
        internal static void WarmGlyphs(string text)
        {
            TMP_FontAsset[] fonts = PageFonts();
            for (int i = 0; i < fonts.Length; i++)
            {
                if (_bakedGlyphs[i] != null || fonts[i] == null) continue;
                // What the font holds before anything is warmed is not worth keeping in the cache.
                _bakedGlyphs[i] = new HashSet<uint>();
                foreach (TMP_Character character in fonts[i].characterTable) _bakedGlyphs[i].Add(character.unicode);
            }

            _keptGlyphs ??= GlyphWarmCache.Read(ResolveGlyphCachePath());
            string cjk = SYMBOL_WARM_CHARACTERS + text;
            fonts[0]?.TryAddCharacters(cjk + _keptGlyphs[0]);
            fonts[1]?.TryAddCharacters(cjk + _keptGlyphs[1]);
            // Numbers and Latin captions use the condensed face, built at run time with an empty atlas.
            fonts[2]?.TryAddCharacters(CONDENSED_WARM_CHARACTERS + SYMBOL_WARM_CHARACTERS + _keptGlyphs[2]);
            // TMP looks the ellipsis up in a label's own font first, without fallbacks. The baked condensed
            // face falls back to the bold base font and the live front view uses it directly, so that font
            // adds the glyph at the first such label, and its first kerning lookup stalls that frame's
            // render by about 80 ms on device. Here the stall lands in the unseen frame.
            EnsureRequiredGlyphs(ResourceCatalog.BoldBaseFont.Load());
        }

        /// <summary>Main-thread time the stepwise glyph adds may take in one frame.</summary>
        private const double GLYPH_FRAME_BUDGET_MS = 6.0;

        /// <summary>Glyphs one font update adds: each costs about 1.8 ms on a Dimensity 8100, plus about 3 ms an update.</summary>
        private const int GLYPHS_PER_UPDATE = 3;

        /// <summary>
        /// Adds the glyphs of text that arrived at run time (a server's chart titles, names and tags)
        /// to the page fonts before the labels that show it draw, a few each frame. A label adding its
        /// own glyphs does it in the frame it first draws or scrolls in, all of them at once (a page of
        /// new titles took over a second); here no frame spends more than about
        /// <see cref="GLYPH_FRAME_BUDGET_MS"/>. Glyphs a font holds already cost nothing.
        /// </summary>
        /// <param name="regular">Text regular labels will show.</param>
        /// <param name="bold">Text bold labels will show (titles).</param>
        internal static async UniTask AddGlyphsAsync(string regular, string bold, CancellationToken cancellationToken)
        {
            TMP_FontAsset[] fonts = PageFonts();
            var work = new List<(TMP_FontAsset Font, string Glyphs)>();
            Missing(fonts[0], regular, work);
            Missing(fonts[1], bold, work);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            foreach ((TMP_FontAsset font, string glyphs) in work)
            {
                if (watch.Elapsed.TotalMilliseconds >= GLYPH_FRAME_BUDGET_MS)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                    watch.Restart();
                }

                using (FrameSpans.Measure("glyphs.add")) font.TryAddCharacters(glyphs);
            }
        }

        // The characters of text the font lacks, in groups of GLYPHS_PER_UPDATE, surrogate pairs kept whole.
        private static void Missing(TMP_FontAsset font, string text, List<(TMP_FontAsset, string)> work)
        {
            if (font == null || string.IsNullOrEmpty(text)) return;
            var seen = new HashSet<int>();
            var group = new System.Text.StringBuilder();
            int count = 0;
            for (int i = 0; i < text.Length; i++)
            {
                int code = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
                    ? char.ConvertToUtf32(text[i], text[++i])
                    : text[i];
                bool blank = code <= char.MaxValue && (char.IsWhiteSpace((char)code) || char.IsControl((char)code) || char.IsSurrogate((char)code));
                if (blank || !seen.Add(code) || font.HasCharacter(code)) continue;
                group.Append(char.ConvertFromUtf32(code));
                if (++count < GLYPHS_PER_UPDATE) continue;
                work.Add((font, group.ToString()));
                group.Clear();
                count = 0;
            }

            if (count > 0) work.Add((font, group.ToString()));
        }

        /// <summary>Writes down what the fonts added since <see cref="WarmGlyphs"/>, if anything is new.</summary>
        internal static void SaveGlyphCache()
        {
            string path = ResolveGlyphCachePath();
            if (_keptGlyphs == null || path == null) return;

            TMP_FontAsset[] fonts = PageFonts();
            var glyphs = new string[GlyphWarmCache.FONT_COUNT];
            bool changed = false;
            for (int i = 0; i < glyphs.Length; i++)
            {
                var added = new System.Text.StringBuilder();
                if (fonts[i] != null && _bakedGlyphs[i] != null)
                {
                    foreach (TMP_Character character in fonts[i].characterTable)
                    {
                        if (!_bakedGlyphs[i].Contains(character.unicode)) added.Append(char.ConvertFromUtf32((int)character.unicode));
                    }
                }

                glyphs[i] = GlyphWarmCache.Merge(_keptGlyphs[i], added.ToString(), GlyphWarmCache.MAX_GLYPHS);
                changed |= glyphs[i] != _keptGlyphs[i];
            }

            if (!changed) return;
            try
            {
                GlyphWarmCache.Write(path, glyphs);
                _keptGlyphs = glyphs;
            }
            catch (Exception exception) when (exception is System.IO.IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogWarning("[LibraryUi] Could not save the glyph cache: " + exception.Message);
            }
        }

        /// <summary>
        /// How many characters the page fonts hold now. It only grows, and a frame in which it
        /// grew spent time adding glyphs. Loads nothing, so it is cheap enough to ask every frame.
        /// </summary>
        internal static int LoadedGlyphCount => CountOf(_cjkFontAsset) + CountOf(_boldCjkFontAsset) + CountOf(_condensedFontAsset);

        private static int CountOf(TMP_FontAsset font) => font != null ? font.characterTable.Count : 0;

        private static TMP_FontAsset[] PageFonts()
        {
            TMP_FontAsset medium = ResolveCjkFont();
            if (_boldCjkFontAsset == null)
            {
                _boldCjkFontAsset = EnsureRequiredGlyphs(LanguageFonts.Dynamic(true));
            }

            return new[] { medium, _boldCjkFontAsset, ResolveCondensedFont() };
        }

        private static string ResolveGlyphCachePath()
        {
            if (GlyphCachePath != null) return GlyphCachePath;
            return Application.isEditor ? null : System.IO.Path.Combine(Application.persistentDataPath, "glyph-cache.txt");
        }

        /// <summary>Horizontal ellipsis, the only character TMP asks for that no label spells out.</summary>
        private const char ELLIPSIS_CHARACTER = '\u2026';

        /// <summary>
        /// Seeds the glyph TMP's ellipsis overflow asks for. TMP only calls HasCharacter when it decides
        /// how to overflow a label, so a font asset without the character truncates instead of
        /// ellipsizing. The project asset now ships the glyph baked in, which makes this a no-op on the
        /// normal path; it still covers the bundled-TTF and OS-font fallbacks, whose assets start with an
        /// empty character table.
        /// </summary>
        internal static TMP_FontAsset EnsureRequiredGlyphs(TMP_FontAsset asset)
        {
            if (asset == null)
            {
                return null;
            }

            if (!asset.HasCharacter(ELLIPSIS_CHARACTER) && !asset.TryAddCharacters("\u2026"))
            {
                Debug.LogWarning("[LibraryScreen] Font asset " + asset.name + " cannot add the ellipsis glyph.");
            }

            return asset;
        }

        private static TMP_FontAsset LoadBundledFont()
        {
            Font font;
            try
            {
                font = ResourceCatalog.MediumTtfFont.Load();
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[LibraryScreen] Could not load bundled font: " + exception.Message);
                return null;
            }

            if (font == null)
            {
                return null;
            }

            try
            {
                TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(font);
                if (asset != null)
                {
                    asset.name = "SourceHanSansSC-Medium";
                }
                return asset;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[LibraryScreen] Could not build TMP asset from bundled font: " + exception.Message);
                return null;
            }
        }

        /// <summary>
        /// The project's dynamic font for the current language (<see cref="LanguageFonts"/>): SC, or the
        /// Japanese forms falling back to SC. Also the last resort when the OS exposes no CJK family.
        /// </summary>
        private static TMP_FontAsset LoadProjectFontFallback()
        {
            return LanguageFonts.Dynamic(false) ?? LanguageFonts.Dynamic(true);
        }

        private static string FindInstalledFont(string[] installed, string preferred)
        {
            for (int i = 0; i < installed.Length; i++)
            {
                if (string.Equals(installed[i], preferred, StringComparison.OrdinalIgnoreCase))
                {
                    return installed[i];
                }
            }
            return null;
        }

        private static TMP_FontAsset CreateFontAsset(string osFontName)
        {
            try
            {
                Font osFont = Font.CreateDynamicFontFromOSFont(osFontName, 36);
                if (osFont == null)
                {
                    return null;
                }

                TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(osFont);
                if (asset != null)
                {
                    asset.name = "LibraryScreen-" + osFontName;
                }
                return asset;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[LibraryScreen] Could not build font asset from " + osFontName + ": " + exception.Message);
                return null;
            }
        }

        internal static TextMeshProUGUI CreateText(
            string name, Transform parent, string value, float fontSize, FontStyles style, TextAlignmentOptions alignment)
        {
            // Initialize TMP before parenting: hidden panels measure their labels during construction.
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI text = go.GetComponent<TextMeshProUGUI>();
            text.text = value ?? string.Empty;
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = Color.white;
            text.raycastTarget = false;
            ApplyCjkTextStyle(text, style);
            return text;
        }

        internal static void ApplyCjkTextStyle(TextMeshProUGUI text, FontStyles style)
        {
            TMP_FontAsset font = ResolveCjkFont();
            if ((style & FontStyles.Bold) != 0)
            {
                if (_boldCjkFontAsset == null)
                {
                    _boldCjkFontAsset = EnsureRequiredGlyphs(LanguageFonts.Dynamic(true));
                }
                if (_boldCjkFontAsset != null)
                {
                    font = _boldCjkFontAsset;
                    style &= ~FontStyles.Bold;
                }
            }

            if (font != null)
            {
                text.font = font;
            }
            text.fontStyle = style;
        }

        internal static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
