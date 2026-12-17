using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using OpenSekai.App.Library;
using OpenSekai.App.UI;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace OpenSekai.EditorTools
{
    /// <summary>
    /// Rebuilds the project's TMP font assets from the bundled open-source Source Han Sans SC
    /// weights so the proprietary Rodin fonts can be removed. The rebuild keeps the existing
    /// asset paths, then remaps every serialized reference from the old GUIDs to the new ones.
    /// </summary>
    public static class FontAssetRebuilder
    {
        private const string FONT_FOLDER = "Assets/Game/Resources/Fonts";
        private const string ASSET_FOLDER = "Assets/Graphics/Resources/font";

        private const string MEDIUM_FONT_PATH = FONT_FOLDER + "/SourceHanSansSC-Medium.otf";
        private const string BOLD_FONT_PATH = FONT_FOLDER + "/SourceHanSansSC-Bold.otf";

        // Old slots: DB (demi bold) and EB (extra bold), each with a shell asset and a dynamic asset.
        private const string OLD_DB_BASE = ASSET_FOLDER + "/FOT-RodinNTLGPro-DB SDF_Base.asset";
        private const string OLD_DB_DYNAMIC = ASSET_FOLDER + "/FOT-RodinNTLGPro-DB SDF_Dynamic.asset";
        private const string OLD_EB_BASE = ASSET_FOLDER + "/FOT-RodinNTLGPro-EB SDF_Base.asset";
        private const string OLD_EB_DYNAMIC = ASSET_FOLDER + "/FOT-RodinNTLGPro-EB SDF_Dynamic.asset";
        private const string OLD_DB_BUILTIN = ASSET_FOLDER + "/FOT-RodinNTLGPro-DB-Builtin.asset";
        private const string OLD_EB_BUILTIN = ASSET_FOLDER + "/FOT-RodinNTLGPro-EB-Builtin.asset";
        private const string OLD_DB_OTF = ASSET_FOLDER + "/FOT-RodinNTLGPro-DB.otf";
        private const string OLD_EB_OTF = ASSET_FOLDER + "/FOT-RodinNTLGPro-EB.otf";

        private const string NEW_MEDIUM_BASE = ASSET_FOLDER + "/SourceHanSansSC-Medium SDF_Base.asset";
        private const string NEW_MEDIUM_DYNAMIC = ASSET_FOLDER + "/SourceHanSansSC-Medium SDF_Dynamic.asset";
        private const string NEW_BOLD_BASE = ASSET_FOLDER + "/SourceHanSansSC-Bold SDF_Base.asset";
        private const string NEW_BOLD_DYNAMIC = ASSET_FOLDER + "/SourceHanSansSC-Bold SDF_Dynamic.asset";

        private const string JP_MEDIUM_FONT_PATH = FONT_FOLDER + "/OpenSekaiSansJP-Medium.otf";
        private const string JP_BOLD_FONT_PATH = FONT_FOLDER + "/OpenSekaiSansJP-Bold.otf";
        private const string JP_MEDIUM_DYNAMIC = ASSET_FOLDER + "/OpenSekaiSansJP-Medium SDF_Dynamic.asset";
        private const string JP_BOLD_DYNAMIC = ASSET_FOLDER + "/OpenSekaiSansJP-Bold SDF_Dynamic.asset";
        private const string JAPANESE_CATALOG = "Assets/Game/Resources/Localization/ja.po.txt";

        [MenuItem("OpenSekai/Dev/Fonts/Bake Library Glyphs")]
        public static void BakeLibraryGlyphs()
        {
            // Fixed labels and common title characters. Imported song metadata can still grow the atlas.
            const string LABELS = "…·、，。：（）「」ー☆★♪×–—♥" +
                "曲库首页服务器资源包导入设置返回刷新搜索曲名作者歌手封面占位演唱作曲谱面试听中" +
                "最佳成绩最大连击自动演奏开始缺少音乐文件无法上次游玩还没有记录不完整" +
                "完成一次后这里会显示判定分布和重新的即可首按标题等级最近制谱人难度分组排序" +
                "综合评价达成情况未通关全连完美游玩时间新到旧低高中止失败成绩暂无分类未知" +
                "音量预览详情操作删除取消收藏只看已全部更多精选单人模式" +
                "游玩模式可以同时开启多个模式当前模式的成绩按记录自动演奏手动演奏练习无变速死亡完美" +
                "由系统完成整首演奏用来观看谱面全曲练习可调整倍速和进度忽略谱面里的变速音符匀速下落" +
                "出现非判定就立即重试再点一次关闭断连时立即失败再点一次切到不能与或同时开启已开启互斥" +
                "下落速度跟随倍速判定窗口跟随倍速" +
                "达成目标后在这里点击解锁奖牌和头像随之领取解锁进度累计击打游戏次数最近解锁奖励" +
                "还没有解锁的成就打一局或挑战一个段位进度就会累计起来尚未达成专属头像在编辑资料里选用" +
                "金币稀有奖牌可以佩戴在个人信息页和首页保存选择头像与昵称保存在本机导出备份时一并带走输入不能为空" +
                "部分成就授予成就奖牌首次通过段位取得段位牌可佩戴两块奖牌展示左右槽位不佩戴" +
                "评级徽章点按徽章重播评级升级特效当前评级分起还差档案暂时无法读取" +
                "来源网页曲包下载链接已复制检查刷新中规则尚未核验暂按发布方返回的数据无法解析" +
                "已与发布版本核对成绩可计入此来源不提供谱面内容或等级与发布版本不一致发布方未将此谱面列为";
            var glyphs = new System.Text.StringBuilder(LABELS);
            glyphs.Append("刷新 Ranked 状态").Append("目标已达成，点击这项成就解锁后领取");
            glyphs.Append(HomeMenuCharacters());
            foreach (string name in AchievementCopy.CategoryNames) glyphs.Append(name);
            for (int tier = 0; tier < RankingTiers.Count; tier++) glyphs.Append(RankingTiers.Name(tier));
            foreach (var goal in AchievementGoals.All)
            {
                var look = AchievementCopy.For(goal.Id);
                glyphs.Append(look.Title).Append(look.Goal).Append(look.Rule).Append(look.Latin).Append(look.SubMark);
                glyphs.Append(goal.MedalDisplayName).Append(goal.AvatarName);
            }
            for (char c = ' '; c <= '~'; c++) glyphs.Append(c);
            for (char c = 'ぁ'; c <= 'ゖ'; c++) glyphs.Append(c);
            for (char c = 'ァ'; c <= 'ヺ'; c++) glyphs.Append(c);
            string characters = new string(glyphs.ToString().Distinct().ToArray());
            foreach (string path in new[] { NEW_MEDIUM_DYNAMIC, NEW_BOLD_DYNAMIC })
            {
                string missing = BakeCharacters(path, characters);
                if (missing.Length > 0) Debug.LogWarning("[FontRebuild] Missing library glyphs in " + path + ": " + missing);
            }
        }

        /// <summary>
        /// Bakes every character of the Japanese translation into the JP atlases, so a Japanese interface
        /// does not rasterize its own copy on first sight (a dropped frame in a play). Rerun it after a large
        /// Japanese translation run. Latin, Greek and a few symbols are not in the JP subset; they fall back
        /// to SC and are listed, not treated as an error.
        /// </summary>
        [MenuItem("OpenSekai/Dev/Fonts/Bake Japanese Glyphs")]
        public static void BakeJapaneseGlyphs()
        {
            var glyphs = new System.Text.StringBuilder("…・、。，．：；？！（）「」『』【】〜～ー々〆☆★♪");
            foreach (string line in File.ReadLines(JAPANESE_CATALOG))
            {
                if (!line.StartsWith("msgstr", StringComparison.Ordinal)) continue;
                foreach (char c in line) if (c > '~') glyphs.Append(c);
            }

            for (char c = 'ぁ'; c <= 'ゖ'; c++) glyphs.Append(c);
            for (char c = 'ァ'; c <= 'ヺ'; c++) glyphs.Append(c);
            string characters = new string(glyphs.ToString().Distinct().OrderBy(c => c).ToArray());
            foreach (string path in new[] { JP_MEDIUM_DYNAMIC, JP_BOLD_DYNAMIC })
            {
                string missing = BakeCharacters(path, characters);
                Debug.Log("[FontRebuild] baked " + (characters.Length - missing.Length) + " characters into " + path +
                          (missing.Length > 0 ? "; left to SC: " + missing : string.Empty));
            }
        }

        /// <summary>Command-line entry for <see cref="BakeJapaneseGlyphs"/> (<c>-batchmode -executeMethod</c>).</summary>
        public static void BakeJapaneseGlyphsFromCommandLine()
        {
            BakeJapaneseGlyphs();
            AssetDatabase.SaveAssets();
        }

        // Adds the characters and keeps them through a build: TMP_PreBuildProcessor clears the dynamic data
        // of every asset that has Clear Dynamic Data on Build set. Returns the characters the font lacks.
        private static string BakeCharacters(string path, string characters)
        {
            using (GeneratedAssetSaveGuard.AllowSaves())
            {
                var asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
                asset.TryAddCharacters(characters, out string missing);
                var serialized = new SerializedObject(asset);
                serialized.FindProperty("m_ClearDynamicDataOnBuild").boolValue = false;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                foreach (var atlas in asset.atlasTextures) EditorUtility.SetDirty(atlas);
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssetIfDirty(asset);
                return missing ?? string.Empty;
            }
        }

        // These pages build their controls from C# strings. Collect their fixed Chinese copy at bake
        // time so a new setting, shop item or translated caption does not trigger SDF generation on tap.
        private static string HomeMenuCharacters()
        {
            const string UI = "Assets/Game/Runtime/OpenSekai/App/UI";
            var files = new List<string>();
            foreach (string folder in new[] { "Packs", "Server", "Shop", "Clips", "Dan" })
                files.AddRange(Directory.GetFiles(Path.Combine(UI, folder), "*.cs", SearchOption.AllDirectories));
            foreach (string file in new[] { "LibrarySettingsPanel.cs", "LibrarySettingRows.cs", "LocalLogPanel.cs" })
                files.Add(Path.Combine(UI, file));

            var characters = new SortedSet<char>();
            var literals = new Regex("\"(?:[^\"\\\\]|\\\\.)*\"");
            foreach (string file in files)
            {
                foreach (string line in File.ReadLines(file))
                {
                    if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                    foreach (Match literal in literals.Matches(line))
                        foreach (char c in literal.Value)
                            if (c >= '\u3400' && c <= '\u9fff') characters.Add(c);
                }
            }
            return new string(characters.ToArray());
        }

        [MenuItem("OpenSekai/Dev/Fonts/Build Source Han Sans Assets")]
        public static void BuildAssets()
        {
            Font medium = LoadFont(MEDIUM_FONT_PATH);
            Font bold = LoadFont(BOLD_FONT_PATH);

            // These files are guarded against saves (GeneratedAssetSaveGuard); a re-bake is the one time
            // they are meant to change on disk.
            using (GeneratedAssetSaveGuard.AllowSaves())
            {
                CreateFontAsset(medium, NEW_MEDIUM_BASE, "SourceHanSansSC-Medium SDF_Base");
                CreateFontAsset(medium, NEW_MEDIUM_DYNAMIC, "SourceHanSansSC-Medium SDF_Dynamic");
                CreateFontAsset(bold, NEW_BOLD_BASE, "SourceHanSansSC-Bold SDF_Base");
                CreateFontAsset(bold, NEW_BOLD_DYNAMIC, "SourceHanSansSC-Bold SDF_Dynamic");

                AssetDatabase.Refresh();
            }

            Debug.Log("[FontRebuild] created fonts:\n" + Describe(NEW_MEDIUM_BASE) + Describe(NEW_MEDIUM_DYNAMIC) +
                      Describe(NEW_BOLD_BASE) + Describe(NEW_BOLD_DYNAMIC));
        }

        /// <summary>
        /// Builds the Japanese fonts a Japanese interface puts in front of SC (<c>LanguageFonts</c>).
        /// They come out cold (a 1x1 atlas); run <see cref="BakeJapaneseGlyphs"/> afterwards to bake the interface
        /// text. The source OTFs come from Tools/subset-ui-font.ps1 and hold no Latin, so Latin text keeps
        /// resolving to the SC atlas.
        /// </summary>
        [MenuItem("OpenSekai/Dev/Fonts/Build Japanese Assets")]
        public static void BuildJapaneseAssets()
        {
            Font medium = LoadFont(JP_MEDIUM_FONT_PATH);
            Font bold = LoadFont(JP_BOLD_FONT_PATH);
            using (GeneratedAssetSaveGuard.AllowSaves())
            {
                CreateMatchingFontAsset(medium, JP_MEDIUM_DYNAMIC, "OpenSekaiSansJP-Medium SDF_Dynamic", NEW_MEDIUM_DYNAMIC);
                CreateMatchingFontAsset(bold, JP_BOLD_DYNAMIC, "OpenSekaiSansJP-Bold SDF_Dynamic", NEW_BOLD_DYNAMIC);
                AssetDatabase.Refresh();
            }

            Debug.Log("[FontRebuild] created fonts:\n" + Describe(JP_MEDIUM_DYNAMIC) + Describe(JP_BOLD_DYNAMIC));
        }

        [MenuItem("OpenSekai/Dev/Fonts/Remap References And Delete Rodin")]
        public static void RemapAndDelete()
        {
            var mapping = new Dictionary<string, string>
            {
                { GuidOf(OLD_DB_BASE), GuidOf(NEW_MEDIUM_BASE) },
                { GuidOf(OLD_DB_DYNAMIC), GuidOf(NEW_MEDIUM_DYNAMIC) },
                { GuidOf(OLD_EB_BASE), GuidOf(NEW_BOLD_BASE) },
                { GuidOf(OLD_EB_DYNAMIC), GuidOf(NEW_BOLD_DYNAMIC) },
            };

            foreach (var pair in mapping)
            {
                if (string.IsNullOrEmpty(pair.Key) || string.IsNullOrEmpty(pair.Value))
                {
                    throw new InvalidOperationException("Missing GUID for " + pair.Key + " -> " + pair.Value);
                }
            }

            int files = 0;
            int replacements = 0;
            string[] extensions = { ".prefab", ".unity", ".asset", ".mat" };
            foreach (string path in Directory.GetFiles("Assets", "*.*", SearchOption.AllDirectories))
            {
                string extension = Path.GetExtension(path);
                if (Array.IndexOf(extensions, extension) < 0)
                {
                    continue;
                }

                string text = File.ReadAllText(path);
                string updated = text;
                foreach (var pair in mapping)
                {
                    updated = updated.Replace(pair.Key, pair.Value);
                }

                if (!string.Equals(text, updated, StringComparison.Ordinal))
                {
                    replacements += CountOccurrences(text, mapping);
                    File.WriteAllText(path, updated);
                    files++;
                }
            }

            Debug.Log("[FontRebuild] remapped " + replacements + " references in " + files + " files");

            foreach (string stale in new[] { OLD_DB_BASE, OLD_DB_DYNAMIC, OLD_EB_BASE, OLD_EB_DYNAMIC, OLD_DB_BUILTIN, OLD_EB_BUILTIN, OLD_DB_OTF, OLD_EB_OTF })
            {
                if (File.Exists(stale))
                {
                    AssetDatabase.DeleteAsset(stale);
                    Debug.Log("[FontRebuild] deleted " + stale);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        [MenuItem("OpenSekai/Dev/Fonts/Report")]
        public static void Report()
        {
            Debug.Log("[FontRebuild] " + Describe(NEW_MEDIUM_BASE) + Describe(NEW_MEDIUM_DYNAMIC) +
                      Describe(NEW_BOLD_BASE) + Describe(NEW_BOLD_DYNAMIC));
        }

        private static Font LoadFont(string path)
        {
            Font font = AssetDatabase.LoadAssetAtPath<Font>(path);
            if (font == null)
            {
                throw new InvalidOperationException("Font not found or not imported: " + path);
            }

            return font;
        }

        private static void CreateFontAsset(Font source, string path, string assetName)
        {
            if (File.Exists(path))
            {
                AssetDatabase.DeleteAsset(path);
            }

            TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(
                source,
                90,
                9,
                UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA,
                1024,
                1024,
                AtlasPopulationMode.Dynamic,
                true);

            if (asset == null)
            {
                throw new InvalidOperationException("TMP_FontAsset.CreateFontAsset returned null for " + source.name);
            }

            asset.name = assetName;

            if (asset.material != null)
            {
                asset.material.name = assetName + " Material";
            }

            AssetDatabase.CreateAsset(asset, path);

            if (asset.material != null)
            {
                AssetDatabase.AddObjectToAsset(asset.material, asset);
            }

            if (asset.atlasTextures != null)
            {
                for (int i = 0; i < asset.atlasTextures.Length; i++)
                {
                    if (asset.atlasTextures[i] != null)
                    {
                        asset.atlasTextures[i].name = assetName + " Atlas " + i;
                        AssetDatabase.AddObjectToAsset(asset.atlasTextures[i], asset);
                    }
                }
            }

            EditorUtility.SetDirty(asset);
            // Save only this rebake while the guard is lifted. Other fonts may have pending TMP glyphs.
            AssetDatabase.SaveAssetIfDirty(asset);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        }

        /// <summary>
        /// A cold dynamic asset with the sampling and line metrics of <paramref name="templatePath"/>, so a
        /// line mixing both fonts keeps one baseline and the same line height as the SC interface.
        /// </summary>
        private static void CreateMatchingFontAsset(Font source, string path, string assetName, string templatePath)
        {
            TMP_FontAsset template = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(templatePath);
            if (template == null)
            {
                throw new InvalidOperationException("Template font asset not found: " + templatePath);
            }

            if (File.Exists(path))
            {
                AssetDatabase.DeleteAsset(path);
            }

            TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(
                source,
                (int)template.faceInfo.pointSize,
                template.atlasPadding,
                UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA,
                template.atlasWidth,
                template.atlasHeight,
                AtlasPopulationMode.Dynamic,
                true);
            if (asset == null)
            {
                throw new InvalidOperationException("TMP_FontAsset.CreateFontAsset returned null for " + source.name);
            }

            UnityEngine.TextCore.FaceInfo face = template.faceInfo;
            face.familyName = asset.faceInfo.familyName;
            face.styleName = asset.faceInfo.styleName;
            asset.faceInfo = face;
            asset.name = assetName;
            asset.material.name = assetName + " Material";
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.AddObjectToAsset(asset.material, asset);
            for (int i = 0; i < asset.atlasTextures.Length; i++)
            {
                asset.atlasTextures[i].name = assetName + " Atlas " + i;
                AssetDatabase.AddObjectToAsset(asset.atlasTextures[i], asset);
            }

            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        }

        private static string GuidOf(string path)
        {
            string meta = path + ".meta";
            if (!File.Exists(meta))
            {
                return string.Empty;
            }

            Match match = Regex.Match(File.ReadAllText(meta), "^guid: ([0-9a-f]{32})", RegexOptions.Multiline);
            return match.Success ? match.Groups[1].Value : string.Empty;
        }

        private static int CountOccurrences(string text, Dictionary<string, string> mapping)
        {
            int total = 0;
            foreach (string key in mapping.Keys)
            {
                int index = 0;
                while ((index = text.IndexOf(key, index, StringComparison.Ordinal)) >= 0)
                {
                    total++;
                    index += key.Length;
                }
            }

            return total;
        }

        private static string Describe(string path)
        {
            TMP_FontAsset asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            if (asset == null)
            {
                return "  " + path + " -> missing\n";
            }

            string atlas = asset.atlasTextures != null && asset.atlasTextures.Length > 0 && asset.atlasTextures[0] != null
                ? asset.atlasTextures[0].width + "x" + asset.atlasTextures[0].height
                : "none";

            return "  " + Path.GetFileName(path) + " -> guid=" + GuidOf(path).Substring(0, 8) +
                   " source=" + (asset.sourceFontFile != null ? asset.sourceFontFile.name : "null") +
                   " mode=" + asset.atlasPopulationMode + " atlas=" + atlas +
                   " glyphs=" + asset.glyphTable.Count + "\n";
        }
    }
}
