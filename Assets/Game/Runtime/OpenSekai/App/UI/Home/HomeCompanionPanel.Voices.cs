using System;
using System.Collections.Generic;
using System.Linq;
using OpenSekai.MaterialPacks;
using OpenSekai.Infrastructure.Packages;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed class CompanionVoices
    {
        internal sealed class Tune
        {
            public int Volume { get; set; } = 100;
            public int Chance { get; set; } = 100;
            public bool Favorite { get; set; }
            public string Caption { get; set; }
        }

        public string Bank { get; set; }
        public Dictionary<string, Tune> Settings { get; set; } = new();
        public Dictionary<int, string> Overrides { get; set; } = new();

        internal bool Valid => (Bank == null || InstalledMaterialPack.TryParseReference(Bank, out _, out _, out _)) &&
            Settings != null && Settings.Count <= 512 && Settings.All(p => CompanionScript.IsClip(p.Key) &&
                p.Value != null && (uint)p.Value.Volume <= 100 && (uint)p.Value.Chance <= 100 &&
                !(p.Value.Caption?.Length > 80)) && Overrides != null &&
            Overrides.All(p => (uint)p.Key < CompanionScript.LIMIT && CompanionScript.IsClip(p.Value));

        internal CompanionVoices PreviewBank(string key) => key == Bank ? this :
            new CompanionVoices { Bank = key, Settings = Settings };

        internal void ApplyBank(string key)
        {
            if (Bank == key) return;
            Bank = key;
            Overrides.Clear();
        }

        internal Tune Get(string id) => Settings.TryGetValue(id, out var tune) ? tune : new Tune();

        internal CompanionVoice Pick(CompanionVoice[] clips, int index, System.Random random)
        {
            if (clips == null) return null;
            if (Overrides.TryGetValue(index, out var key))
            {
                var chosen = clips.FirstOrDefault(c => c.Clip == key);
                if (chosen != null) return random.Next(100) < Get(key).Chance ? chosen : null;
            }
            var matches = clips.Where(c => c.Events.Contains(index)).ToArray();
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
            modal = new LibraryModal(root, new Vector2(1080, 650), "语音库 · " + EventName(_index), Close, withSubtitle: true);
            modal.Subtitle.richText = false;
            _closeVoices = Close;
            _queue = new CompanionQueue();
            var summary = LibraryWidgets.Label("Voice", modal.Body, "", 20, LibraryTheme.Colors.TextPrimary);
            summary.richText = false;
            LibraryWidgets.TopStrip(summary.rectTransform, 0, 0, 285, 50);
            void Reset()
            {
                prefs.Bank = null;
                prefs.Overrides.Clear();
                Save();
                Close();
            }
            PanelButton(modal, "恢复随包语音", 804, 0, 190, Reset);
            if (banks.Length == 0)
            {
                modal.Subtitle.text = "请从资源包页面安装独立语音包";
                modal.Open();
                return;
            }
            int bank = Math.Max(0, Array.FindIndex(banks, b => b.Key == prefs.Bank));
            int page = 0;
            bool favorites = false;
            CompanionVoice current = null;
            CompanionVoice[] filtered = Array.Empty<CompanionVoice>();
            var caption = LibraryWidgets.TextField("Caption", modal.Body, 46, "字幕（可选，最多 80 字）");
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
                string recommendation = scores.ContainsKey(active.Key) ? "推荐 · " : "";
                modal.Subtitle.text = $"{bank + 1}/{banks.Length}  {recommendation}{pack?.PackId} v{pack?.Version}  {(active.Key == prefs.Bank ? "使用中" : "")}  ·  {page + 1}/{pages} 页";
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
                caption.SetTextWithoutNotify(tune?.Caption ?? current?.Caption ?? "");
                summary.text = current == null ? "点选语音试听" :
                    $"{current.Name}   音量 {tune.Volume}%   概率 {tune.Chance}%  " +
                    (prefs.Bank == active.Key && prefs.Overrides.TryGetValue(_index, out var id) && id == current.Clip ? "已绑定" : "");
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
                { summary.text = "单角色最多自定义 512 条"; return; }
                var item = prefs.Get(current.Clip);
                change(item);
                prefs.Settings[current.Clip] = item;
                Save();
                Refresh();
            }
            void Activate(bool bind)
            {
                if (bind && current == null) return;
                prefs.ApplyBank(banks[bank].Key);
                if (bind) prefs.Overrides[_index] = current.Clip;
                else prefs.Overrides.Remove(_index);
                Save();
                Refresh();
            }
            PanelButton(modal, "上个包", 0, 0, 140, () => Choose(-1));
            PanelButton(modal, "下个包", 150, 0, 140, () => Choose(1));
            PanelButton(modal, "收藏 / 全部", 300, 0, 150, () => { favorites = !favorites; Filter(); });
            PanelButton(modal, "上一页", 460, 0, 150, () => { page--; Refresh(); });
            PanelButton(modal, "下一页", 620, 0, 160, () => { page++; Refresh(); });
            for (int i = 0; i < rows.Length; i++)
            {
                int n = i;
                rows[i] = PanelButton(modal, "试听", i % 2 * 504, 58 + i / 2 * 56, 490, () =>
                {
                    current = filtered[page * 8 + n];
                    Refresh();
                    if (_stage?.TryVoice(banks[bank].Root, current, prefs.Get(current.Clip), Current.Pose) != true)
                        summary.text = "请启用伙伴和伙伴语音，并检查音量";
                });
            }
            PanelButton(modal, "保存字幕", 804, 338, 190, () => Edit(x => x.Caption = caption.text.Trim()));
            PanelButton(modal, "收藏 / 取消", 0, 396, 170, () => Edit(x => x.Favorite = !x.Favorite));
            PanelButton(modal, "音量 +25%", 180, 396, 170, () => Edit(x => x.Volume = (x.Volume + 25) % 125));
            PanelButton(modal, "概率 +25%", 360, 396, 170, () => Edit(x => x.Chance = (x.Chance + 25) % 125));
            PanelButton(modal, "启用包 · 自动", 540, 396, 204, () => Activate(false));
            PanelButton(modal, "绑定当前事件", 754, 396, 240, () => Activate(true));
            Filter();
            modal.Open();
        }
    }
}
