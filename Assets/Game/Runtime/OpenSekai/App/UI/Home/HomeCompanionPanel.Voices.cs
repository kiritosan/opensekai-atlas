using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.MaterialPacks;
using OpenSekai.Infrastructure.Packages;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal enum CompanionVoiceMode { Bundled, Smart, Outfit, Fixed }

    internal sealed class CompanionVoices
    {
        private static Dictionary<string, string> _index;
        internal static string IndexPath => Path.Combine(Application.persistentDataPath, "voice-index.json");
        internal static void SetIndex(Dictionary<string, string> entries) => _index = entries;

        internal static async Task LoadIndex()
        {
            if (_index != null) return;
            string path = IndexPath;
            try
            {
                var data = await Task.Run(() => File.Exists(path)
                    ? CustomizationArchive.DecodeVoiceIndex(File.ReadAllText(path)) : new Dictionary<string, string>());
                _index ??= data;
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Voice index] " + error.Message);
                _index ??= new();
            }
        }

        private static string Tag(CompanionVoice clip) =>
            clip != null && _index != null && _index.TryGetValue(clip.Clip + "/" + clip.Name, out var value) ? value : null;

        internal static string Subtitle(CompanionVoice clip)
        {
            string tag = Tag(clip);
            if (tag?.StartsWith("+", StringComparison.Ordinal) != true) return clip?.Caption;
            string language = L.Language.Code;
            if (language is not (Languages.SOURCE or "zh-Hant"))
            {
                string translated = Translation(language) ?? (language == "en" ? null : Translation("en"));
                if (translated != null) return translated;
            }
            return tag.Substring(tag.StartsWith("+@", StringComparison.Ordinal) ? tag.IndexOf('|') + 1 : 1);

            string Translation(string code) =>
                _index.TryGetValue(clip.Clip + "/@" + code + "/" + clip.Name, out string text)
                && text.StartsWith("+", StringComparison.Ordinal) ? text.Substring(1) : null;
        }

        internal static string Scene(string name, string tag)
        {
            if (tag == null) return null;
            return name switch
            {
                "megamix / mm02" or "modeselect / mode05" when tag.StartsWith("+@start|", StringComparison.Ordinal) => Sekai.Live.CrewSpeech.START,
                "result / result18" or "arena / arena03" when tag.StartsWith("+@combo|", StringComparison.Ordinal) => Sekai.Live.CrewSpeech.COMBO,
                "result / result22" or "tutorial / tt04" when tag.StartsWith("+@break|", StringComparison.Ordinal) => Sekai.Live.CrewSpeech.BREAK,
                "arena / arena04" or "arena / arena06" when tag.StartsWith("+@low|", StringComparison.Ordinal) => Sekai.Live.CrewSpeech.LOW,
                _ => null
            };
        }

        internal CompanionVoice PickLive(CompanionVoice[] clips, string cue, System.Random random, string exclude = null)
        {
            if (clips == null || cue == null) return null;
            var candidates = clips.Where(c => c.Clip != exclude && Scene(c.Name, Tag(c)) == cue && Get(c.Clip).Volume > 0).ToArray();
            if (candidates.Length == 0) return null;
            var clip = candidates[random.Next(candidates.Length)];
            var tune = Get(clip.Clip);
            return tune.Volume > 0 && random.Next(100) < tune.Chance ? clip : null;
        }

        internal static string Status(CompanionVoice clip)
        {
            string tag = Tag(clip);
            string scene = Scene(clip.Name, tag);
            if (scene != null) return scene switch
            {
                Sekai.Live.CrewSpeech.START => L.T("开曲"),
                Sekai.Live.CrewSpeech.COMBO => L.T("连击"),
                Sekai.Live.CrewSpeech.BREAK => L.T("断连"),
                _ => L.T("低生命")
            };
            return StatusLabel(tag);
        }

        internal static string StatusLabel(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return "";
            if (tag[0] == '+') return L.T("自动");
            // Earlier private indexes stored the Chinese label as the status code.
            return tag switch
            {
                "-preview_only" or "-仅试听" => L.T("仅试听"), // l10n-ignore: legacy index key
                "-needs_review" or "-待复核" => L.T("待复核"), // l10n-ignore: legacy index key
                "-silent" or "-静音" => L.T("无声"), // l10n-ignore: legacy index key
                _ => tag.Substring(1)
            };
        }

        internal static bool Eligible(int index, string name, string tag)
        {
            if (tag == null) return MatchesCrewEvent(index, name);
            if (tag[0] != '+' || tag.StartsWith("+@", StringComparison.Ordinal)) return false;
            return MatchesCrewEvent(index, name) || (index, name) is
                (12, "result / result17") or (13 or 14, "result / result18") or
                (15, "result / result19") or (16, "result / result20");
        }

        internal sealed class Tune
        {
            public int Volume { get; set; } = 100;
            public int Chance { get; set; } = 100;
            public bool Favorite { get; set; }
            public string Caption { get; set; }
        }

        // Absent in legacy profiles. Their single selected bank was effectively fixed.
        public CompanionVoiceMode? Mode { get; set; }
        public Dictionary<string, string> OutfitBanks { get; set; } = new();
        public Dictionary<string, Dictionary<int, string>> SavedBindings { get; set; } = new();
        public string Bank { get; set; }
        internal CompanionVoiceMode ActiveMode => Mode ?? (Bank == null ? CompanionVoiceMode.Bundled : CompanionVoiceMode.Fixed);
        internal string ModeName => ActiveMode switch
        {
            CompanionVoiceMode.Smart => L.T("智能匹配"),
            CompanionVoiceMode.Outfit => L.T("按服装记忆"),
            CompanionVoiceMode.Fixed => L.T("固定语音库"),
            _ => L.T("随包默认")
        };

        internal static string OutfitKey(string source, CompanionScript script)
        {
            if (!InstalledMaterialPack.TryParseReference(source, out var pack, out _, out var group)) return null;
            return pack + "/" + (script?.CharacterId ?? group) + "/" + (script?.CostumeId ?? group);
        }

        internal static (string Key, int Count) Match(CompanionScript script, string series,
            (string Key, string Root, CompanionVoice[] Clips, string Series)[] banks)
        {
            if (script?.Events == null) return (null, 0);
            var clips = new HashSet<string>(script.Events.Values.SelectMany(list => list)
                .Select(o => o.Clip).Where(c => c != null), StringComparer.Ordinal);
            if (clips.Count < 2) return (null, 0);
            string best = null;
            int high = 1;
            foreach (var bank in banks)
            {
                if (bank.Series != null && bank.Series != series) continue;
                int count = bank.Clips.Select(c => c.Clip).Distinct().Count(clips.Contains);
                if (count > high) { best = bank.Key; high = count; }
                else if (count == high) best = null;
            }
            return (best, best == null ? 0 : high);
        }

        internal string Resolve(string outfit, string match) => ActiveMode switch
        {
            CompanionVoiceMode.Smart => match,
            CompanionVoiceMode.Outfit => outfit != null && OutfitBanks.TryGetValue(outfit, out var key) ? key : null,
            CompanionVoiceMode.Fixed => Bank,
            _ => null
        };

        public Dictionary<string, string> StageBanks { get; set; } = new();

        internal string ResolveStage(string outfit, string match, int stage,
            (string Key, string Root, CompanionVoice[] Clips, string Series)[] banks)
        {
            string fallback = Resolve(outfit, match);
            if (stage <= 0 || outfit == null || banks == null) return fallback;
            if (ActiveMode == CompanionVoiceMode.Outfit && StageBanks.TryGetValue(stage + "/" + outfit, out var chosen))
                return banks.Any(b => b.Key == chosen) ? chosen : fallback;
            if (ActiveMode != CompanionVoiceMode.Smart || match == null ||
                !outfit.StartsWith("local.sdvx.konoha/", StringComparison.Ordinal) ||
                !match.StartsWith("local.voice.vo035-konoha-before/", StringComparison.Ordinal)) return fallback;
            var after = banks.Where(b => b.Key.StartsWith("local.voice.vo035-konoha-after/", StringComparison.Ordinal)).ToArray();
            return after.Length == 1 ? after[0].Key : fallback;
        }

        internal void SelectStage(string outfit, int stage, string key)
        {
            if (stage <= 0 || outfit == null || ActiveMode != CompanionVoiceMode.Outfit) { Select(outfit, key); return; }
            string id = stage + "/" + outfit;
            if (key == null) StageBanks.Remove(id);
            else StageBanks[id] = key;
        }

        internal CompanionVoices Draft() => new()
        {
            Mode = Mode, Bank = Bank, Settings = Settings, OutfitBanks = new(OutfitBanks), StageBanks = new(StageBanks),
            Overrides = new(Overrides), SavedBindings = SavedBindings.ToDictionary(p => p.Key, p => new Dictionary<int, string>(p.Value))
        };

        internal void Select(string outfit, string key)
        {
            if (ActiveMode == CompanionVoiceMode.Outfit && outfit != null)
            {
                if (key == null) OutfitBanks.Remove(outfit);
                else OutfitBanks[outfit] = key;
                return;
            }
            if (key == null) Mode = CompanionVoiceMode.Bundled;
            else ApplyBank(key);
        }

        internal Dictionary<int, string> Bindings(string key, bool create = false)
        {
            if (key == Bank) return Overrides;
            if (key == null) return null;
            if (!SavedBindings.TryGetValue(key, out var result) && create)
                SavedBindings[key] = result = new();
            return result;
        }

        public Dictionary<string, Tune> Settings { get; set; } = new();
        public Dictionary<int, string> Overrides { get; set; } = new();

        private static bool ValidBank(string key) => key?.Length <= 322 &&
            InstalledMaterialPack.TryParseReference(key, out _, out _, out _);

        private static bool ValidBindings(Dictionary<int, string> map) => map != null &&
            map.All(p => (uint)p.Key < CompanionScript.LIMIT && CompanionScript.IsClip(p.Value));

        internal bool Valid => (Mode == null || (uint)Mode.Value <= (uint)CompanionVoiceMode.Fixed) &&
            (Bank == null || ValidBank(Bank)) && ValidBindings(Overrides) &&
            StageBanks != null && StageBanks.Count <= 2048 && StageBanks.All(p => p.Key.Length is > 2 and <= 388 &&
                p.Key[0] is >= '1' and <= '8' && p.Key[1] == '/' &&
                InstalledMaterialPack.TryParseReference(p.Key.Substring(2), out _, out _, out _) && ValidBank(p.Value)) &&
            OutfitBanks != null && OutfitBanks.All(p => p.Key.Length <= 386 &&
                InstalledMaterialPack.TryParseReference(p.Key, out _, out _, out _) && ValidBank(p.Value)) &&
            SavedBindings != null && SavedBindings.All(p => p.Key != Bank && ValidBank(p.Key) && ValidBindings(p.Value)) &&
            Settings != null && Settings.Count <= 512 && Settings.All(p => CompanionScript.IsClip(p.Key) &&
                p.Value != null && (uint)p.Value.Volume <= 100 && (uint)p.Value.Chance <= 100 &&
                !(p.Value.Caption?.Length > 80));

        internal void ApplyBank(string key)
        {
            Mode = key == null ? CompanionVoiceMode.Bundled : CompanionVoiceMode.Fixed;
            if (Bank == key) return;
            if (Bank != null && Overrides.Count > 0) SavedBindings[Bank] = Overrides;
            Overrides = Bindings(key) ?? new();
            if (key != null) SavedBindings.Remove(key);
            Bank = key;
        }

        internal Tune Get(string id) => Settings.TryGetValue(id, out var tune) ? tune : new Tune();

        internal CompanionVoice Pick(CompanionVoice[] clips, int index, System.Random random) =>
            PickFor(Bank, clips, index, random);

        // Imported system banks also contain grade, mode and menu announcements.
        // Use the named track outcome only after the result is known.
        internal static bool MatchesCrewEvent(int index, string name) => index switch
        {
            0 => name is "entry / entry01" or "entry / entry02",
            1 => name is "customize / cus03" or "customize / cus05",
            10 => name is "comp / comp04" or "comp / comp05",
            11 => name is "comp / comp02" or "comp / comp03",
            12 or 13 or 14 => name == "comp / comp01",
            15 or 16 => name == "comp / comp07",
            _ => false
        };

        internal CompanionVoice PickFor(string bank, CompanionVoice[] clips, int index, System.Random random)
        {
            if (clips == null) return null;
            if (Bindings(bank)?.TryGetValue(index, out var key) == true)
            {
                var chosen = clips.FirstOrDefault(c => c.Clip == key);
                if (chosen != null) return random.Next(100) < Get(key).Chance ? chosen : null;
            }
            bool crew = bank?.StartsWith("local.voice.vo", StringComparison.Ordinal) == true &&
                clips.Any(c => c.Name == "comp / comp01");
            var matches = clips.Where(c => crew ? Eligible(index, c.Name, Tag(c)) : c.Events.Contains(index)).ToArray();
            if (matches.Length == 0) return null;
            var clip = matches[random.Next(matches.Length)];
            return random.Next(100) < Get(clip.Clip).Chance ? clip : null;
        }
    }

    internal sealed partial class HomeCompanionPanel
    {
        private Action _closeVoices;

        private static Button PanelButton(LibraryModal panel, string title, int x, int y, int width,
            Action click, int height = 46, int size = 19)
        {
            var button = LibraryWidgets.PillButton(title, panel.Body, title, () => click(), width, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, size);
            LibraryWidgets.Place((RectTransform)button.transform, Vector2.up, Vector2.up,
                new Vector2(x, -y), new Vector2(width, height));
            button.GetComponentInChildren<TextMeshProUGUI>().richText = false;
            return button;
        }

        internal static Dictionary<string, int> VoiceMatches(MaterialPackState state, string identity)
        {
            var outfits = state.Installed.SelectMany(p => p.Groups.Where(g => g.Provides(MaterialHudSlots.COMPANION_IDLE))
                .Select(g => new Outfit(p, g))).ToArray();
            var series = new HashSet<string>(outfits.Where(e => e.Role == identity).Select(e => e.Series));
            var hashes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var outfit in outfits.Where(e => series.Contains(e.Series)))
            {
                var events = outfit.Art.Script?.Events;
                if (events == null) continue;
                foreach (var option in events.Values.SelectMany(options => options))
                    if (option.Clip != null) hashes.Add(option.Clip);
            }
            var scores = new Dictionary<string, int>();
            foreach (var pack in state.Installed)
            foreach (var group in pack.Groups.Where(g => g.VoiceLibrary?.Length > 0))
            {
                int score = group.CompanionSeries != null ? (series.Contains(group.CompanionSeries) ? 1000 : 0)
                    : group.VoiceLibrary.Select(x => x.Clip).Distinct().Count(hashes.Contains);
                if (score >= 2) scores[pack.GroupReference(group.Id)] = score;
            }
            return scores;
        }

        private void OpenVoices()
        {
            if (_store == null || _closeVoices != null) return;
            var state = _store.List();
            var scores = VoiceMatches(state, _identity);
            var banks = _store.VoiceBanks().OrderByDescending(b => scores.TryGetValue(b.Key, out int score) ? score : 0).ToArray();
            var prefs = _preferences.Voices;
            string source = _store.Bind(state.ActiveConfiguration()).Hud
                .FirstOrDefault(b => b.Slot == MaterialHudSlots.COMPANION_IDLE)?.Source;
            string outfit = CompanionVoices.OutfitKey(source, _script);
            string match = CompanionVoices.Match(_script, _store.VoiceSeries(source), banks).Key;
            string Effective() => prefs.Resolve(outfit, match);
            var root = LibraryUi.CreateRect("VoiceLibrary", _parent);
            LibraryUi.Stretch(root);
            LibraryModal modal = null;
            void Close()
            {
                _closeVoices = null;
                _stage?.Silence();
                modal.Dispose();
                UnityEngine.Object.Destroy(root.gameObject);
            }
            modal = new LibraryModal(root, new Vector2(1080, 650), L.T("语音库 · {0}", EventName(_index)), Close, withSubtitle: true);
            modal.Subtitle.richText = false;
            _closeVoices = Close;
            _queue = new CompanionQueue();
            var summary = LibraryWidgets.Label("Voice", modal.Body, "", 20, LibraryTheme.Colors.TextPrimary);
            summary.richText = false;
            LibraryWidgets.TopStrip(summary.rectTransform, 0, 0, 285, 50);
            void Reset()
            {
                prefs.Mode = CompanionVoiceMode.Bundled;
                Save();
                Close();
            }
            PanelButton(modal, L.T("恢复随包语音"), 804, 0, 190, Reset);
            if (banks.Length == 0)
            {
                modal.Subtitle.text = L.T("请从资源包页面安装独立语音包");
                modal.Open();
                return;
            }
            int bank = Math.Max(0, Array.FindIndex(banks, b => b.Key == Effective()));
            int page = 0;
            bool favorites = false;
            CompanionVoice current = null;
            CompanionVoice[] filtered = Array.Empty<CompanionVoice>();
            var caption = LibraryWidgets.TextField("Caption", modal.Body, 46, L.T("字幕（可选，最多 80 字）"));
            caption.richText = false;
            caption.characterLimit = 80;
            LibraryWidgets.TopStrip(caption.GetComponent<RectTransform>(), 0, 202, 338, 46);
            var rows = new Button[8];
            void Refresh()
            {
                var active = banks[bank];
                int pages = Math.Max(1, (filtered.Length + 7) / 8);
                page = Math.Clamp(page, 0, pages - 1);
                state.TryFindGroup(active.Key, out var pack, out _);
                string recommendation = scores.ContainsKey(active.Key) ? L.T("推荐") : null;
                string inUse = active.Key == Effective() ? L.T("使用中") : null;
                string packInfo = L.T("{0}/{1}  {2} v{3}  {4}", bank + 1, banks.Length, pack?.PackId, pack?.Version, prefs.ModeName);
                if (recommendation != null) packInfo = L.T("{0} · {1}", recommendation, packInfo);
                if (inUse != null) packInfo = L.T("{0} · {1}", packInfo, inUse);
                modal.Subtitle.text = L.T("{0}  ·  {1}/{2} 页", packInfo, page + 1, pages);
                for (int i = 0; i < rows.Length; i++)
                {
                    int n = 8 * page + i;
                    rows[i].gameObject.SetActive(n < filtered.Length);
                    if (n >= filtered.Length) continue;
                    var clip = filtered[n];
                    var label = rows[i].GetComponentInChildren<TextMeshProUGUI>();
                    label.text = (prefs.Get(clip.Clip).Favorite ? "★ " : "") + clip.Name;
                }
                var tune = current == null ? null : prefs.Get(current.Clip);
                caption.SetTextWithoutNotify(tune?.Caption ?? CompanionVoices.Subtitle(current) ?? "");
                bool bound = prefs.Bindings(active.Key)?.TryGetValue(_index, out var id) == true && id == current?.Clip;
                summary.text = current == null ? L.T("点选语音试听") : bound
                    ? L.T("{0} · {1}   音量 {2}%   概率 {3}%   {4}", current.Name, CompanionVoices.Status(current), tune.Volume, tune.Chance, L.T("已绑定"))
                    : L.T("{0} · {1}   音量 {2}%   概率 {3}%", current.Name, CompanionVoices.Status(current), tune.Volume, tune.Chance);
            }
            void Filter()
            {
                filtered = banks[bank].Clips.Where(c => !favorites || prefs.Get(c.Clip).Favorite).ToArray();
                page = 0;
                current = null;
                Refresh();
            }
            void Choose(int delta)
            {
                bank = (bank + delta + banks.Length) % banks.Length;
                Filter();
            }
            void Edit(Action<CompanionVoices.Tune> change)
            {
                if (current == null) return;
                if (prefs.Settings.Count >= 512 && !prefs.Settings.ContainsKey(current.Clip))
                { summary.text = L.T("单角色最多自定义 512 条"); return; }
                var item = prefs.Get(current.Clip);
                change(item);
                prefs.Settings[current.Clip] = item;
                Save();
                Refresh();
            }
            void Activate(bool bind)
            {
                if (bind && current == null) return;
                string key = banks[bank].Key;
                if (key != Effective()) prefs.Select(outfit, key);
                if (bind) prefs.Bindings(key, true)[_index] = current.Clip;
                Save();
                Refresh();
            }
            PanelButton(modal, L.T("上个包"), 0, 0, 140, () => Choose(-1));
            PanelButton(modal, L.T("下个包"), 150, 0, 140, () => Choose(1));
            PanelButton(modal, L.T("收藏 / 全部"), 300, 0, 150, () => { favorites = !favorites; Filter(); });
            PanelButton(modal, L.T("上一页"), 460, 0, 150, () => { page--; Refresh(); });
            PanelButton(modal, L.T("下一页"), 620, 0, 160, () => { page++; Refresh(); });
            for (int i = 0; i < rows.Length; i++)
            {
                int n = i;
                rows[i] = PanelButton(modal, L.T("试听"), i % 2 * 504, 58 + i / 2 * 56, 490, () =>
                {
                    current = filtered[page * 8 + n];
                    Refresh();
                    if (_stage?.TryVoice(banks[bank].Root, current, prefs.Get(current.Clip), Current.Pose) != true)
                        summary.text = L.T("请启用伙伴和伙伴语音，并检查音量");
                });
            }
            PanelButton(modal, L.T("保存字幕"), 804, 338, 190, () => Edit(x => x.Caption = caption.text.Trim()));
            PanelButton(modal, L.T("收藏 / 取消"), 0, 396, 170, () => Edit(x => x.Favorite = !x.Favorite));
            PanelButton(modal, L.T("音量 +25%"), 180, 396, 170, () => Edit(x => x.Volume = (x.Volume + 25) % 125));
            PanelButton(modal, L.T("概率 +25%"), 360, 396, 170, () => Edit(x => x.Chance = (x.Chance + 25) % 125));
            PanelButton(modal, L.T("启用库"), 540, 396, 116, () => Activate(false));
            PanelButton(modal, L.T("绑定当前事件"), 666, 396, 164, () => Activate(true));
            PanelButton(modal, L.T("解除绑定"), 840, 396, 154, () =>
            {
                prefs.Bindings(banks[bank].Key)?.Remove(_index);
                Save();
                Refresh();
            });
            Filter();
            modal.Open();
        }
    }
}
