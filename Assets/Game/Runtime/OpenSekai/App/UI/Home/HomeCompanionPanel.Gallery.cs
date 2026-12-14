using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using Sekai.Live;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace OpenSekai.App.UI
{
    internal sealed partial class HomeCompanionPanel
    {
        private LibraryModal _wardrobe;
        private Action<bool> _closeWardrobe;
        private CompanionStage _galleryPreview;

        internal static string SeriesOf(string packId, MaterialPackGroup group)
        {
            if (!string.IsNullOrEmpty(group.CompanionSeries)) return group.CompanionSeries;
            string role = group.Sprites[MaterialHudSlots.COMPANION_IDLE].Script?.CharacterId;
            if (string.IsNullOrEmpty(role)) return packId + "/" + group.Id;
            // Only collapse numbered supplements within the same publisher and character.
            int part = packId.LastIndexOf("-part", StringComparison.Ordinal);
            if (part > 0 && part + 5 < packId.Length && packId.Skip(part + 5).All(c => c >= '0' && c <= '9'))
                packId = packId.Substring(0, part);
            return packId + "/" + role;
        }

        private sealed class Outfit
        {
            internal InstalledMaterialPack Pack { get; }
            internal MaterialPackGroup Group { get; }
            internal MaterialSpriteSlot Art => Group.Sprites[MaterialHudSlots.COMPANION_IDLE];
            internal string Id => Pack.PackId + "/" + Group.Id;
            internal string Source => Pack.GroupReference(Group.Id);
            internal string Role => Pack.PackId + "/" + (Art.Script?.CharacterId ?? Group.Id);
            internal string Series { get; }
            internal string Suit => Art.Script?.CostumeId ?? Group.Id;
            internal string Name => Group.DisplayName ?? Group.Id;
            internal bool Voiced { get; }

            internal Outfit(InstalledMaterialPack pack, MaterialPackGroup group)
            {
                Pack = pack;
                Group = group;
                Series = SeriesOf(pack.PackId, group);
                Voiced = Art.Script?.Events.Values.Any(list => list.Any(o => o.Clip != null)) == true ||
                    pack.Groups.Any(g => g.Category == "audio" && (g.Id == Art.CompanionVoiceGroup ||
                        Art.CompanionVoiceGroup == null && Art.Script?.CharacterId == null) &&
                        MaterialPackAudio.CompanionSlots.Any(g.Provides));
            }
        }

        private void OpenWardrobe()
        {
            if (_store == null || _wardrobe != null || _closeVoices != null) return;
            var state = _store.List();
            var outfits = state.Installed.SelectMany(p => p.Groups.Where(g => g.Provides(MaterialHudSlots.COMPANION_IDLE))
                .Select(g => new Outfit(p, g))).ToArray();
            if (outfits.Length == 0) { _status.text = "请先安装伙伴资源包"; return; }
            string active = _store.Bind(state.ActiveConfiguration()).Hud
                .FirstOrDefault(x => x.Slot == MaterialHudSlots.COMPANION_IDLE)?.Source;
            var currentPack = outfits.FirstOrDefault(e => e.Source == active)?.Pack;
            var all = outfits.GroupBy(e => e.Id).Select(group => group.FirstOrDefault(e => e.Pack == currentPack)
                ?? group.Last()).OrderBy(e => e.Series).ThenBy(e => e.Role).ThenBy(e => e.Name).ToArray();
            var root = LibraryUi.CreateRect("Wardrobe", _parent);
            LibraryUi.Stretch(root);
            var cards = new Button[6];
            var images = new RawImage[6];
            var textures = new RenderTexture[6];
            CancellationTokenSource art = null, loading = null;
            Outfit[] visible = all;
            Outfit selected = all.FirstOrDefault(x => x.Source == active) ?? all[0];
            int page = Array.IndexOf(all, selected) / cards.Length;
            bool favorite = false, voiced = false, recent = false, pinned = false;
            int pose = 0;
            Release();

            void ClearArt()
            {
                art?.Cancel();
                art?.Dispose();
                for (int i = 0; i < images.Length; i++)
                {
                    images[i].texture = null;
                    images[i].enabled = false;
                    if (textures[i] == null) continue;
                    textures[i].Release();
                    Object.Destroy(textures[i]);
                    textures[i] = null;
                }
            }
            void StopPreview()
            {
                loading?.Cancel();
                loading?.Dispose();
                loading = null;
                _galleryPreview?.Dispose();
                _galleryPreview = null;
            }
            void Close(bool reload)
            {
                _closeWardrobe = null;
                ClearArt();
                StopPreview();
                _wardrobe.Dispose();
                Object.Destroy(root.gameObject);
                _wardrobe = null;
                if (reload) Reload();
            }
            _wardrobe = new LibraryModal(root, new Vector2(1200, 650), "伙伴图鉴", () => Close(true), withSubtitle: true);
            _wardrobe.Subtitle.richText = false;
            _closeWardrobe = Close;
            var body = _wardrobe.Body;
            var search = LibraryWidgets.TextField("Search", body, 46, "搜索角色、服装或包名");
            search.richText = false;
            LibraryWidgets.TopStrip(search.GetComponent<RectTransform>(), 0, 812, 0, 46);
            var preview = LibraryUi.CreateRect("Preview", body).gameObject.AddComponent<RawImage>();
            LibraryWidgets.Place(preview.rectTransform, Vector2.up, Vector2.up, new Vector2(766, -58), new Vector2(262, 262));
            preview.enabled = false;
            preview.raycastTarget = false;
            var info = LibraryWidgets.Label("Info", body, "", 18, LibraryTheme.Colors.TextPrimary);
            info.richText = false;
            info.enableAutoSizing = true;
            info.fontSizeMin = 13;
            info.fontSizeMax = 18;
            info.textWrappingMode = TextWrappingModes.Normal;
            LibraryWidgets.TopStrip(info.rectTransform, 690, 0, 322, 66);

            Button Add(string title, int x, int y, int width, Action onClick) =>
                PanelButton(_wardrobe, title, x, y, width, onClick, 44, 18);
            void Title(Button button, string value) => button.GetComponentInChildren<TextMeshProUGUI>().text = value;
            bool Star(Outfit e) => _book.Partners.TryGetValue(_book.Profile(e.Role), out var saved)
                ? saved.FavoriteOutfits.Contains(e.Suit)
                : _book.Partners.Count == 0 && _book.Preferences?.FavoriteOutfits.Contains(e.Suit) == true;
            string pinnedRole = null, pinnedSeries = null;
            Button share = null;
            Button fav = null, sound = null, last = null, role = null;
            fav = Add("收藏", 322, 0, 106, () => { favorite = !favorite; Filter(); });
            sound = Add("有语音", 436, 0, 108, () => { voiced = !voiced; Filter(); });
            last = Add("最近", 552, 0, 116, () => { recent = !recent; Filter(); });
            role = Add("同角色", 690, 0, 130, () => { pinned = !pinned; Filter(); });
            Add("切换帧率", 828, 0, 126, () =>
            {
                _preferences.PreviewFps = _preferences.PreviewFps switch { 0 => 15, 15 => 30, 30 => 60, _ => 0 };
                Save();
                if (_galleryPreview != null && selected != null && _book.Profile(selected.Role) == _book.Profile(_identity))
                    _galleryPreview.FrameLimit = _preferences.PreviewFps;
                info.text = "当前伙伴帧率 · " + (_preferences.PreviewFps == 0 ? "自动" : _preferences.PreviewFps.ToString());
            });
            Add("清空缓存", 962, 0, 142, () => { CompanionMediaCache.Clear(); info.text = "已清空预览缓存"; });

            async UniTaskVoid Thumbnails(Outfit[] entries, CancellationToken token)
            {
                for (int i = 0; i < entries.Length; i++)
                {
                    try
                    {
                        await UniTask.NextFrame(cancellationToken: token);
                        var obj = entries[i];
                        var sprite = obj.Art;
                        string path = Path.Combine(_store.VersionPath(obj.Pack), sprite.File);
                        var bytes = await Task.Run(() => MaterialPackArchive.ReadVerified(path, sprite.Hash), token);
                        token.ThrowIfCancellationRequested();
                        var tex = MaterialPackTexture.Decode(bytes, path);
                        try
                        {
                            var rect = sprite.Rect;
                            float w = rect[2], height = rect[3];
                            float ratio = Mathf.Min(168 / w, 106 / height);
                            images[i].rectTransform.sizeDelta = new Vector2(w, height) * ratio;
                            var rt = textures[i] = new RenderTexture(192, 192, 0, RenderTextureFormat.ARGB32);
                            var previous = RenderTexture.active;
                            try
                            {
                                Graphics.Blit(tex, rt, new Vector2(w / tex.width, height / tex.height),
                                    new Vector2((float)rect[0] / tex.width, (float)rect[1] / tex.height));
                            }
                            finally { RenderTexture.active = previous; }
                            images[i].texture = rt;
                            images[i].enabled = true;
                        }
                        finally { MaterialPackTexture.Release(tex); }
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex) { Debug.LogWarning("[Wardrobe] " + ex.Message); }
                }
            }

            async UniTaskVoid Show(Outfit outfit, CancellationToken token)
            {
                CompanionStage pending = null;
                try
                {
                    await UniTask.NextFrame(cancellationToken: token);
                    var config = state.ActiveConfiguration();
                    config.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = outfit.Source;
                    var bindings = _store.Bind(config);
                    var prefs = _book.SettingsFor(outfit.Role);
                    bool light = prefs.Light(SystemInfo.systemMemorySize, SystemInfo.processorCount);
                    for (;;)
                    {
                        pending = new CompanionStage { FrameLimit = prefs.PreviewFps };
                        bool ready;
                        try { ready = await pending.Load(bindings, preview, light, token); }
                        catch (Exception) when (!light && !token.IsCancellationRequested) { ready = false; }
                        token.ThrowIfCancellationRequested();
                        if (ready) break;
                        if (light) { info.text = "当前形象不可用，请检查伙伴设置"; return; }
                        pending.Dispose();
                        pending = null;
                        light = true;
                    }
                    _galleryPreview = pending;
                    pending = null;
                    _galleryPreview.BindBanks(_store);
                    Describe();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { if (!token.IsCancellationRequested) info.text = ex.Message; }
                finally { pending?.Dispose(); }
            }

            void Describe()
            {
                if (selected == null) return;
                _book.Bonds.TryGetValue(_book.Profile(selected.Role), out var bond);
                bool linkedRole = _book.ProfileLinks.ContainsKey(selected.Role);
                bool same = all.Any(e => e.Source == active && e.Series == selected.Series && selected.Role != e.Role);
                string linked = linkedRole ? " · 共享档案" : same ? " · 同系列" : "";
                Title(share, linkedRole ? "解除档案共享" : same ? "关联同系列档案" : "共享档案");
                info.text = $"{selected.Name} · {selected.Pack.Version}{linked}\n{selected.Role} · 同行 {bond?.Sessions ?? 0} 局";
            }
            void Choose(Outfit item)
            {
                StopPreview();
                selected = item;
                Title(share, "共享 / 解除档案");
                pose = 0;
                if (item == null) { info.text = "没有符合条件的服装"; return; }
                Describe();
                loading = new CancellationTokenSource();
                Show(item, loading.Token).Forget();
            }
            void DrawPage()
            {
                ClearArt();
                art = new CancellationTokenSource();
                int pages = Math.Max(1, (visible.Length + 5) / 6);
                page = Math.Clamp(page, 0, pages - 1);
                _wardrobe.Subtitle.text = $"{visible.Length} 套 · {page + 1}/{pages} 页 · 点选预览，应用后保存为混搭";
                var items = visible.Skip(page * 6).Take(6).ToArray();
                for (int i = 0; i < 6; i++)
                {
                    cards[i].gameObject.SetActive(i < items.Length);
                    if (i >= items.Length) continue;
                    var item = items[i];
                    Title(cards[i], (Star(item) ? "★ " : "") + (item.Source == active ? "● " : "") + item.Name);
                }
                Thumbnails(items, art.Token).Forget();
                Choose(items.Contains(selected) ? selected : items.FirstOrDefault());
            }

            void Filter()
            {
                if (pinned && pinnedRole == null)
                {
                    pinnedRole = _book.Profile(selected?.Role ?? _identity);
                    pinnedSeries = selected?.Series;
                }
                if (!pinned) pinnedRole = null;
                string query = search.text.Trim();
                var matches = all.Where(e => (!pinned || e.Series == pinnedSeries || _book.Profile(e.Role) == pinnedRole) && (!favorite || Star(e)) &&
                    (!voiced || e.Voiced) && (e.Name + " " + e.Role + " " + e.Suit + " " + e.Series).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
                if (recent) matches = matches.Where(e => _book.Recent.Contains(e.Id)).OrderBy(e => _book.Recent.IndexOf(e.Id));
                visible = matches.ToArray();
                Title(fav, favorite ? "★ 收藏" : "收藏");
                Title(sound, voiced ? "✓ 有语音" : "有语音");
                Title(last, recent ? "✓ 最近" : "最近");
                Title(role, pinned ? "✓ 同角色" : "同角色");
                page = 0;
                DrawPage();
            }
            for (int i = 0; i < 6; i++)
            {
                int n = i;
                var card = cards[i] = PanelButton(_wardrobe, "服装", i % 3 * 226, 58 + i / 3 * 166, 216,
                    () => Choose(visible[page * 6 + n]), 156, 17);
                var label = card.GetComponentInChildren<TextMeshProUGUI>();
                LibraryWidgets.TopStrip(label.rectTransform, 10, 10, 113, 35);
                label.enableAutoSizing = true;
                label.fontSizeMin = 12;
                label.fontSizeMax = 17;
                images[i] = LibraryUi.CreateRect("Art", card.transform).gameObject.AddComponent<RawImage>();
                images[i].raycastTarget = false;
                LibraryWidgets.Place(images[i].rectTransform, new Vector2(.5f, 1), new Vector2(.5f, .5f),
                    new Vector2(0, -60), Vector2.one);
            }
            Add("上一页", 0, 398, 138, () => { page--; DrawPage(); });
            Add("下一页", 148, 398, 138, () => { page++; DrawPage(); });
            Add("收藏 / 取消", 296, 398, 158, () =>
            {
                if (selected == null) return;
                var prefs = _book.SettingsFor(selected.Role);
                if (!prefs.FavoriteOutfits.Remove(selected.Suit))
                {
                    if (prefs.FavoriteOutfits.Count >= 256) { info.text = "收藏已满"; return; }
                    prefs.FavoriteOutfits.Add(selected.Suit);
                }
                _book.SetSettings(selected.Role, prefs);
                if (_book.Profile(selected.Role) == _book.Profile(_identity)) _preferences = prefs;
                PlayerProfileStore.Local.SaveCompanions(_book);
                if (favorite) Filter();
                else DrawPage();
            });
            share = Add("共享 / 解除档案", 464, 398, 204, () =>
            {
                if (selected == null) return;
                try
                {
                    _book.Link(selected.Role, _identity);
                    _preferences = _book.SettingsFor(_identity);
                    PlayerProfileStore.Local.SaveCompanions(_book);
                    Describe();
                }
                catch (Exception e) { info.text = e.Message; }
            });
            Add("动作试听", 690, 398, 132, () =>
            {
                if (_galleryPreview == null || selected == null) return;
                pose = pose % 10 + 1;
                int index = new[] { 0, 1, 15, 6, 14, 11, 10, 16, 0, 2, 3 }[pose];
                var prefs = _book.SettingsFor(selected.Role);
                var option = prefs.Options(index, selected.Art.Script)[0];
                if (!_galleryPreview.PlayBank(prefs.Voices, index, (LiveCompanionPose)pose, out _))
                    _galleryPreview.React((LiveCompanionPose)pose, option.Voice, option.Clip);
                info.text = selected.Name + " · " + _poses[pose];
            });
            void Apply(bool pin)
            {
                if (selected == null) return;
                try
                {
                    var config = state.ActiveConfiguration();
                    config.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = selected.Source;
                    _store.SaveConfiguration(config, state.Revision);
                    var prefs = _book.SettingsFor(selected.Role);
                    if (pin) prefs.Pinned = true;
                    _book.SetSettings(selected.Role, prefs);
                    _book.Remember(selected.Id);
                    PlayerProfileStore.Local.SaveCompanions(_book);
                    _index = _variant = 0;
                    _reduced = false;
                    Close(true);
                }
                catch (Exception e) { info.text = e.Message; }
            }
            Add("应用", 830, 398, 100, () => Apply(false));
            Add("设为首页伙伴", 938, 398, 166, () => Apply(true));
            search.onValueChanged.AddListener(_ => Filter());
            _wardrobe.Open();
            DrawPage();
        }
    }
}
