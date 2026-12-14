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
using OpenSekai.Shared.Settings;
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

        internal static int RevisionRank(MaterialSpriteSlot art, bool current) =>
            (art.CompanionModel != null || art.CompanionAsset != null ? 2 : 0) + (current ? 1 : 0);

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
            internal int Stages => Art.CompanionAsset?.IdleStages.Length ?? 0;
            internal string Name => Stages > 0 ? (Group.DisplayName ?? Group.Id).Replace(" · 多阶段", "") : Group.DisplayName ?? Group.Id;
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

        internal static void RotateIfDue(MaterialPackStore store, CompanionBook book, DateTime now)
        {
            var rotation = book.Rotation;
            if (!rotation.Due(now)) return;
            var state = store.List();
            var config = state.ActiveConfiguration();
            var active = store.Bind(config).Hud.FirstOrDefault(x => x.Slot == MaterialHudSlots.COMPANION_IDLE)?.Source;
            var installed = InstalledOutfits(state);
            var current = installed.FirstOrDefault(e => e.Source == active);
            var choices = LatestOutfits(installed, current?.Pack)
                .Where(e => rotation.Includes(e.Id, e.Series == current?.Series,
                    book.SettingsFor(e.Role).FavoriteOutfits.Contains(e.Suit)))
                .Where(e => e.Series != current?.Series || e.Suit != current.Suit).ToArray();
            string next = CompanionRotation.Pick(choices.Select(e => e.Id), current?.Id, new System.Random());
            if (next == null) return;
            var selected = choices.First(e => e.Id == next);
            config.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = selected.Source;
            store.SaveConfiguration(config, state.Revision);
            book.Remember(next);
            rotation.Reset(now);
            PlayerProfileStore.Local.SaveCompanions(book);
        }

        private static Outfit[] InstalledOutfits(MaterialPackState state) =>
            state.Installed.SelectMany(p => p.Groups.Where(g => g.Provides(MaterialHudSlots.COMPANION_IDLE))
                .Select(g => new Outfit(p, g))).ToArray();

        private static Outfit[] LatestOutfits(Outfit[] outfits, InstalledMaterialPack currentPack) =>
            outfits.Where(e => !e.Group.Id.EndsWith(".fixed", StringComparison.Ordinal) ||
                !outfits.Any(other => other.Pack == e.Pack && other.Stages > 0 && other.Id + ".fixed" == e.Id && other.Suit == e.Suit))
                .GroupBy(e => e.Id).Select(group =>
                group.OrderBy(e => RevisionRank(e.Art, e.Pack == currentPack)).Last())
                .OrderBy(e => e.Series).ThenBy(e => e.Role).ThenBy(e => e.Name).ToArray();

        private void OpenWardrobe()
        {
            if (_store == null || _wardrobe != null || _closeVoices != null) return;
            var state = _store.List();
            var outfits = InstalledOutfits(state);
            if (outfits.Length == 0) { _status.text = "请先安装伙伴资源包"; return; }
            string active = _store.Bind(state.ActiveConfiguration()).Hud
                .FirstOrDefault(x => x.Slot == MaterialHudSlots.COMPANION_IDLE)?.Source;
            var activeOutfit = outfits.FirstOrDefault(e => e.Source == active);
            var all = LatestOutfits(outfits, activeOutfit?.Pack);
            var legacy = all.FirstOrDefault(x => x.Stages > 0 && x.Id + ".fixed" == activeOutfit?.Id);
            if (legacy != null) active = legacy.Source;
            foreach (var item in all.Where(x => x.Stages > 0))
            {
                string old = item.Id + ".fixed";
                if (_book.Rotation.Pool.Remove(old) && !_book.Rotation.Pool.Contains(item.Id))
                    _book.Rotation.Pool.Add(item.Id);
                if (_book.Recent.Remove(old) && !_book.Recent.Contains(item.Id)) _book.Recent.Add(item.Id);
            }
            var root = LibraryUi.CreateRect("Wardrobe", _parent);
            LibraryUi.Stretch(root);
            var cards = new Button[6];
            var images = new RawImage[6];
            var textures = new RenderTexture[6];
            CancellationTokenSource art = null, loading = null;
            Outfit[] visible = all;
            Outfit selected = legacy ?? all.FirstOrDefault(x => x.Id == activeOutfit?.Id) ?? all[0];
            int page = Array.IndexOf(all, selected) / cards.Length;
            bool favorite = false, voiced = false, recent = false, pinned = false;
            bool details = false;
            var series = Array.Empty<Outfit>();
            var banks = _store.VoiceBanks();
            var choices = Array.Empty<int>();
            int bank = -1, clip = 0;
            CompanionVoices draft = null;
            CompanionPreferences.Performance plan = null;
            Button playMode = null, startStage = null, previousStage = null, nextStage = null;
            string outfitKey = null;
            (string Key, int Count) match = default;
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
            Button share = null, pool = null;
            Button fav = null, sound = null, last = null, role = null;
            fav = Add("收藏", 322, 0, 106, () => { favorite = !favorite; Filter(); });
            sound = Add("有语音", 436, 0, 108, () => { voiced = !voiced; Filter(); });
            last = Add("最近", 552, 0, 116, () => { recent = !recent; Filter(); });
            role = Add("同角色", 690, 0, 130, () => { pinned = !pinned; Filter(); });
            void UpdatePool() => Title(pool, selected != null && _book.Rotation.Pool.Contains(selected.Id) ? "移出轮换" : "加入轮换");
            pool = Add("加入轮换", 828, 0, 126, () =>
            {
                if (selected == null) return;
                var ids = _book.Rotation.Pool;
                if (!ids.Remove(selected.Id))
                {
                    if (ids.Count >= 256) { info.text = "轮换池已满"; return; }
                    ids.Add(selected.Id);
                }
                PlayerProfileStore.Local.SaveCompanions(_book);
                Refresh();
                UpdatePool();
                info.text = $"自选池 · {ids.Count} 套，在我的伙伴选择自选池并开启轮换";
            });
            Button previous = null, next = null, detail = null;
            var detailRoot = LibraryUi.CreateRect("CharacterDetails", body);
            LibraryWidgets.Place(detailRoot, Vector2.up, Vector2.up, Vector2.zero, new Vector2(668, 386));
            detailRoot.gameObject.SetActive(false);
            TextMeshProUGUI Line(string name, int top, int height, int size)
            {
                var line = LibraryWidgets.Label(name, detailRoot, "", size, LibraryTheme.Colors.TextPrimary);
                line.richText = false;
                line.enableAutoSizing = true;
                line.fontSizeMin = 14;
                line.fontSizeMax = size;
                line.textWrappingMode = TextWrappingModes.Normal;
                LibraryWidgets.TopStrip(line.rectTransform, 8, 8, top, height);
                return line;
            }
            var heading = Line("Outfit", 0, 46, 28);
            LibraryWidgets.TopStrip(heading.rectTransform, 8, 234, 0, 46);
            var stats = Line("Record", 48, 56, 18);
            var assets = Line("Resources", 106, 56, 18);
            var voices = Line("VoiceSelection", 164, 50, 18);
            var hint = Line("SelectionHint", 330, 54, 18);
            Button mode = null;
            mode = Add("语音模式", 442, 0, 222, () =>
            {
                draft.Mode = (CompanionVoiceMode)(((int)draft.ActiveMode + 1) % 4);
                if (draft.ActiveMode == CompanionVoiceMode.Fixed && draft.Bank == null && choices.Length > 0)
                    draft.ApplyBank(match.Key ?? banks[choices[0]].Key);
                _galleryPreview?.Silence();
                SelectBank(false);
                DescribeDetail();
            });
            mode.transform.SetParent(detailRoot, false);
            string BankKey() => bank < 0 ? null : banks[choices[bank]].Key;
            void DescribeDetail()
            {
                if (!details || selected == null) return;
                var prefs = _book.SettingsFor(selected.Role);
                _book.Bonds.TryGetValue(_book.Profile(selected.Role), out var bond);
                var asset = selected.Art.CompanionAsset;
                bool staged = selected.Stages > 0;
                playMode.gameObject.SetActive(staged);
                startStage.gameObject.SetActive(staged);
                previousStage.gameObject.SetActive(staged);
                nextStage.gameObject.SetActive(staged);
                Title(playMode, plan.Mode switch
                {
                    CompanionPerformanceMode.Fixed => "固定阶段",
                    CompanionPerformanceMode.Song => "跟随歌曲",
                    _ => "自动推进"
                });
                Title(startStage, $"起始 {plan.Start + 1} / {selected.Stages + 1}");
                string first = bond?.First > DateTime.MinValue ? bond.First.ToString("yyyy-MM-dd") : "尚未记录";
                heading.text = (Star(selected) ? "★ " : "") + selected.Name;
                stats.text = $"{bond?.Title ?? "初次相遇"}  ·  同行 {bond?.Sessions ?? 0} 局  ·  精通 {bond?.Masteries ?? 0} 次\n初遇 {first}  ·  经验 {bond?.Experience ?? 0}  ·  已收藏 {series.Count(Star)} 个形象";
                assets.text = $"{selected.Pack.PackId}  v{selected.Pack.Version}  ·  {selected.Pack.ShortDigest}\n" +
                    $"{(asset != null ? "外置 Live2D" : selected.Art.CompanionModel != null ? "内置 Live2D" : "立绘")}  ·  {asset?.Motions?.Count ?? 0} 个动作  ·  {asset?.IdleStages?.Length ?? 0} 个额外待机阶段";
                _wardrobe.Subtitle.text = $"{selected.Series}  ·  形象 {Array.IndexOf(series, selected) + 1}/{series.Length}  ·  {series.Select(e => e.Pack.PackId).Distinct().Count()} 个角色包";
                voices.text = $"随包语音  ·  {choices.Length} 个可选独立语音库";
                if (bank >= 0)
                {
                    var b = banks[choices[bank]];
                    state.TryFindGroup(b.Key, out var pack, out _);
                    voices.text = $"语音 {bank + 1}/{choices.Length}  ·  {pack?.PackId}  v{pack?.Version}  ·  {b.Clips.Length} 条";
                }
                Title(mode, "语音 · " + draft.ModeName + " ›");
                string wanted = draft.Resolve(outfitKey, match.Key);
                if (wanted != null && bank < 0)
                    hint.text = "所选库未安装 · 使用随包语音，保留绑定";
                else if (draft.ActiveMode == CompanionVoiceMode.Smart && match.Key == null)
                    hint.text = "没有唯一匹配的语音库 · 保留随包语音";
                else
                    hint.text = (match.Key == null ? "暂无明确匹配" : $"匹配 {match.Count} 条 · {match.Key.Split('/')[0]}") +
                        "  ·  应用后保存";
            }
            void SelectBank(bool reset = true)
            {
                if (reset) draft = _book.SettingsFor(selected.Role).Voices.Draft();
                outfitKey = CompanionVoices.OutfitKey(selected.Source, selected.Art.Script);
                match = CompanionVoices.Match(selected.Art.Script, selected.Group.CompanionSeries, banks);
                string current = draft.Resolve(outfitKey, match.Key);
                var scores = VoiceMatches(state, selected.Role);
                choices = Enumerable.Range(0, banks.Length)
                    .Where(i => scores.ContainsKey(banks[i].Key) || banks[i].Key == current || banks[i].Key == match.Key)
                    .OrderByDescending(i => banks[i].Key == match.Key)
                    .ThenByDescending(i => scores.TryGetValue(banks[i].Key, out int score) ? score : 0).ToArray();
                bank = Array.FindIndex(choices, i => banks[i].Key == current);
                clip = 0;
            }
            void MoveBank(int delta)
            {
                if (choices.Length == 0) { hint.text = "没有匹配的语音库，可在伙伴面板手动选择"; return; }
                _galleryPreview?.Silence();
                bank = (bank + 1 + delta + choices.Length + 1) % (choices.Length + 1) - 1;
                draft.Select(outfitKey, BankKey());
                clip = 0;
                DescribeDetail();
            }
            void Audition()
            {
                if (_galleryPreview == null) { hint.text = "请等待角色预览加载完成"; return; }
                var prefs = _book.SettingsFor(selected.Role);
                if (bank < 0)
                {
                    var option = prefs.Options(0, selected.Art.Script)[0];
                    _galleryPreview.React(LiveCompanionPose.Hello, option.Voice, option.Clip);
                    hint.text = "随包问候 · 可在右侧轮换试听动作";
                    return;
                }
                var b = banks[choices[bank]];
                var voice = b.Clips[clip];
                var tune = prefs.Voices.Get(voice.Clip);
                hint.text = _galleryPreview.TryVoice(b.Root, voice, tune, LiveCompanionPose.Hello)
                    ? $"{clip + 1}/{b.Clips.Length}  {voice.Name}  {tune.Caption ?? CompanionVoices.Subtitle(voice)}" : "请先启用伙伴语音";
                clip = (clip + 1) % b.Clips.Length;
            }
            Button DetailButton(string title, int x, Action action, int top = 278)
            {
                var button = Add(title, x, top, 156, action);
                button.transform.SetParent(detailRoot, false);
                return button;
            }
            DetailButton("上个语音库", 0, () => MoveBank(-1));
            DetailButton("下个语音库", 170, () => MoveBank(1));
            DetailButton("试听下一条", 340, Audition);
            playMode = DetailButton("自动推进", 0, () =>
            {
                plan.Mode = (CompanionPerformanceMode)(((int)plan.Mode + 1) % 3);
                _galleryPreview?.Configure(plan);
                DescribeDetail();
            }, 222);
            startStage = DetailButton("起始阶段", 170, () =>
            {
                plan.Start = (plan.Start + 1) % (selected.Stages + 1);
                _galleryPreview?.Configure(plan);
                DescribeDetail();
            }, 222);
            previousStage = DetailButton("上一阶段", 340, () =>
            {
                if (_galleryPreview?.ShowingModel != true) { hint.text = "需要 Live2D 模型"; return; }
                var previewPlan = plan.Copy();
                previewPlan.Start = Math.Max(0, _galleryPreview.CurrentStage - 1);
                previewPlan.Mode = CompanionPerformanceMode.Fixed;
                _galleryPreview.Configure(previewPlan);
                hint.text = $"预览阶段 {previewPlan.Start + 1} · 不影响起始设置";
            }, 222);
            nextStage = DetailButton("下一阶段", 510, () =>
            {
                if (_galleryPreview == null) { hint.text = "请等待预览加载"; return; }
                if (selected.Art.CompanionAsset?.IdleStages.Length is not > 0)
                    hint.text = "当前形象没有额外待机阶段";
                else if (!_galleryPreview.Continuous || !_galleryPreview.ShowingModel)
                    hint.text = "需要支持分段预览的 Live2D 模型";
                else hint.text = _galleryPreview.PreviewNextStage() ? "正在进入下一阶段" : "过渡尚未结束或已到最后阶段";
            }, 222);

            void Navigate(int direction)
            {
                if (!details) { page += direction; DrawPage(); return; }
                var item = series[(Array.IndexOf(series, selected) + direction + series.Length) % series.Length];
                bool keepVoice = _book.Profile(item.Role) == _book.Profile(selected.Role);
                Choose(item);
                SelectBank(!keepVoice);
                DescribeDetail();
            }
            void ToggleDetail()
            {
                if (selected == null) return;
                details = !details;
                detailRoot.gameObject.SetActive(details);
                foreach (var control in new[] { search.gameObject, fav.gameObject, sound.gameObject, last.gameObject, role.gameObject })
                    control.SetActive(!details);
                Title(detail, details ? "返回图鉴" : "角色详情");
                Title(previous, details ? "上个形象" : "上一页");
                Title(next, details ? "下个形象" : "下一页");
                _wardrobe.Title.text = details ? "角色详情" : "伙伴图鉴";
                if (details)
                {
                    ClearArt();
                    art = null;
                    foreach (var card in cards) card.gameObject.SetActive(false);
                    series = all.Where(e => e.Series == selected.Series).ToArray();
                    SelectBank();
                    DescribeDetail();
                }
                else
                {
                    int position = Array.IndexOf(visible, selected);
                    if (position >= 0) page = position / cards.Length;
                    if (favorite) Filter();
                    else DrawPage();
                }
            }
            detail = Add("角色详情", 962, 0, 142, ToggleDetail);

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
                    var settings = LiveSettingsStore.Shared.Load();
                    // Bundled prefabs are available independently of external model support.
                    bool light = outfit.Art.CompanionModel != null
                        ? settings.CompanionDisplay == Sekai.LiveSettingData.CompanionDisplayType.Sprites
                        : settings.LightCompanion(SystemInfo.systemMemorySize, SystemInfo.processorCount);
                    for (;;)
                    {
                        pending = new CompanionStage { FrameLimit = prefs.PreviewFps };
                        bool ready;
                        try { ready = await pending.Load(bindings, preview, light, token); }
                        catch (Exception error) when (!light && !token.IsCancellationRequested)
                        {
                            Debug.LogWarning("[Companion] " + outfit.Id + " · " + error.Message);
                            ready = false;
                        }
                        token.ThrowIfCancellationRequested();
                        if (ready) break;
                        if (light) { info.text = "当前形象不可用，请检查伙伴设置"; return; }
                        pending.Dispose();
                        pending = null;
                        light = true;
                    }
                    _galleryPreview = pending;
                    pending = null;
                    if (outfit.Stages > 0) _galleryPreview.Configure(plan);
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
                info.text = $"{selected.Name} · v{selected.Pack.Version} · {_galleryPreview?.RenderMode ?? "加载中"}{linked}\n{selected.Role} · 同行 {bond?.Sessions ?? 0} 局";
            }
            void Choose(Outfit item)
            {
                StopPreview();
                selected = item;
                if (item != null)
                {
                    plan = _book.SettingsFor(item.Role).ForOutfit(item.Id, item.Stages);
                    if (item == legacy) plan.Mode = CompanionPerformanceMode.Fixed;
                }
                UpdatePool();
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
                    Title(cards[i], (Star(item) ? "★ " : "") + (item.Source == active ? "● " : "") + item.Name +
                        (item.Art.CompanionAsset == null && item.Art.CompanionModel == null ? " · 立绘" : ""));
                }
                Thumbnails(items, art.Token).Forget();
                Choose(items.Contains(selected) ? selected : items.FirstOrDefault());
            }

            void Filter()
            {
                if (details) return;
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
            previous = Add("上一页", 0, 398, 138, () => Navigate(-1));
            next = Add("下一页", 148, 398, 138, () => Navigate(1));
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
                if (details) DescribeDetail();
                else if (favorite) Filter();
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
                    if (details) { SelectBank(); DescribeDetail(); }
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
                var previewVoices = details ? draft : prefs.Voices;
                if (!_galleryPreview.PlayBank(previewVoices, index, (LiveCompanionPose)pose, out _))
                    _galleryPreview.ReactEvent(prefs, index, (LiveCompanionPose)pose, option.Voice, option.Clip);
                info.text = _galleryPreview.Continuous
                    ? selected.Name + " · 保持当前舞台阶段，仅试听语音"
                    : selected.Name + " · " + _poses[pose];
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
                    if (details) prefs.Voices = draft;
                    if (selected.Stages > 0) prefs.Performances[selected.Id] = plan.Copy();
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
