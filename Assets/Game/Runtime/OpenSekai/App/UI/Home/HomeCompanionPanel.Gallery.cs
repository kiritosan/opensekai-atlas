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
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal sealed partial class HomeCompanionPanel
    {
        private LibraryModal _wardrobe;
        private Action<bool> _closeWardrobe;
        private CompanionStage _galleryPreview;
        private int _galleryStage = -1;
        private Action _stageChanged;

        internal static string SeriesOf(string packId, MaterialPackGroup group) =>
            packId + "/" + group.Sprites[MaterialHudSlots.COMPANION_IDLE].Script.CharacterId;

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
            internal string Name => Group.DisplayName ?? Group.Id;
            internal bool Voiced { get; }

            internal Outfit(InstalledMaterialPack pack, MaterialPackGroup group)
            {
                Pack = pack;
                Group = group;
                Series = SeriesOf(pack.PackId, group);
                Voiced = Art.CompanionAsset.Speech.Length > 0 || Art.Script?.Events.Values.Any(list => list.Any(o => o.Clip != null)) == true ||
                    pack.Groups.Any(g => g.Category == "audio" && g.Id == Art.CompanionVoiceGroup &&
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
            state.Installed.SelectMany(p => p.Groups.Where(g => g.Sprites.TryGetValue(MaterialHudSlots.COMPANION_IDLE, out var idle) &&
                idle.CompanionAsset != null && idle.Script?.CharacterId != null && idle.Script.CostumeId != null)
                .Select(g => new Outfit(p, g))).ToArray();

        private static Outfit[] LatestOutfits(Outfit[] outfits, InstalledMaterialPack currentPack) =>
            outfits.GroupBy(e => (e.Role, e.Suit))
                .Select(group => group.FirstOrDefault(e => e.Pack == currentPack) ?? group.Last())
                .OrderBy(e => e.Series).ThenBy(e => e.Name).ToArray();

        private void OpenWardrobe()
        {
            if (_store == null || _wardrobe != null) return;
            var state = _store.List();
            var outfits = InstalledOutfits(state);
            if (outfits.Length == 0) { _status.text = L.T("请先安装伙伴资源包"); return; }
            string active = _store.Bind(state.ActiveConfiguration()).Hud
                .FirstOrDefault(x => x.Slot == MaterialHudSlots.COMPANION_IDLE)?.Source;
            var activeOutfit = outfits.FirstOrDefault(e => e.Source == active);
            var all = LatestOutfits(outfits, activeOutfit?.Pack);
            var root = LibraryUi.CreateRect("Wardrobe", _parent);
            LibraryUi.Stretch(root);
            var cards = new Button[6];
            var images = new RawImage[6];
            var textures = new RenderTexture[6];
            CancellationTokenSource art = null, loading = null;
            Outfit[] visible = all;
            Outfit selected = activeOutfit ?? all[0];
            int page = Array.IndexOf(all, selected) / cards.Length;
            bool favorite = false, voiced = false, recent = false, pinned = false;
            bool details = false, previewFailed = false;
            var series = Array.Empty<Outfit>();
            int clip = 0;
            CompanionPreferences.Performance plan = null;
            Button playMode = null, startStage = null, previousStage = null, nextStage = null;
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
                _galleryStage = -1;
            }
            void Close(bool reload)
            {
                _closeWardrobe = null;
                _stageChanged = null;
                ClearArt();
                StopPreview();
                _wardrobe.Dispose();
                Object.Destroy(root.gameObject);
                _wardrobe = null;
                if (reload) Reload();
            }
            _wardrobe = new LibraryModal(root, new Vector2(1200, 650), L.T("伙伴图鉴"), () => Close(true), withSubtitle: true);
            _wardrobe.Subtitle.richText = false;
            _closeWardrobe = Close;
            var body = _wardrobe.Body;
            var search = LibraryWidgets.TextField("Search", body, 46, L.T("搜索角色、服装或包名"));
            search.richText = false;
            LibraryWidgets.TopStrip(search.GetComponent<RectTransform>(), 0, 794, 0, 46);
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
            Button previous = null, next = null, detail = null, favoriteButton = null;
            Button share = null, pool = null;
            Button fav = null, sound = null, last = null, role = null;
            fav = Add(L.T("收藏"), 322, 0, 106, () => { favorite = !favorite; Filter(); });
            sound = Add(L.T("有语音"), 436, 0, 108, () => { voiced = !voiced; Filter(); });
            last = Add(L.T("最近"), 552, 0, 116, () => { recent = !recent; Filter(); });
            role = Add(L.T("同角色"), 690, 0, 130, () => { pinned = !pinned; Filter(); });
            void UpdatePool() => Title(pool, selected != null && _book.Rotation.Pool.Contains(selected.Id) ? L.T("移出轮换") : L.T("加入轮换"));
            pool = Add(L.T("加入轮换"), 828, 0, 126, () =>
            {
                if (selected == null) return;
                var ids = _book.Rotation.Pool;
                if (!ids.Remove(selected.Id))
                {
                    if (ids.Count >= 256) { info.text = L.T("轮换池已满"); return; }
                    ids.Add(selected.Id);
                }
                PlayerProfileStore.Local.SaveCompanions(_book);
                Refresh();
                UpdatePool();
                info.text = L.N("自选池 · {0} 套，在我的伙伴选择自选池并开启轮换", "自选池 · {0} 套，在我的伙伴选择自选池并开启轮换", ids.Count);
            });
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
            Button audition = null;
            void DescribeDetail()
            {
                if (!details || selected == null) return;
                _book.Bonds.TryGetValue(_book.Profile(selected.Role), out var bond);
                bool staged = selected.Stages > 0;
                previous.interactable = next.interactable = series.Length > 1;
                playMode.gameObject.SetActive(staged);
                startStage.gameObject.SetActive(staged);
                previousStage.gameObject.SetActive(staged);
                nextStage.gameObject.SetActive(staged);
                Title(playMode, plan.Mode switch
                {
                    CompanionPerformanceMode.Fixed => L.T("固定阶段"),
                    CompanionPerformanceMode.Song => L.T("跟随歌曲"),
                    _ => L.T("自动推进")
                });
                Title(startStage, L.T("起始 {0} / {1}", plan.Start + 1, selected.Stages + 1));
                string first = bond?.First > DateTime.MinValue ? bond.First.ToString("yyyy-MM-dd") : L.T("尚未记录");
                heading.text = (Star(selected) ? "★ " : "") + selected.Name;
                string bondTitle = bond?.Title ?? L.T("初次相遇");
                string sessions = L.N("同行 {0} 局", "同行 {0} 局", bond?.Sessions ?? 0);
                string masteries = L.N("精通 {0} 次", "精通 {0} 次", bond?.Masteries ?? 0);
                string favorites = L.N("已收藏 {0} 个形象", "已收藏 {0} 个形象", series.Count(Star));
                stats.text = L.T("{0}  ·  {1}  ·  {2}\n初遇 {3}  ·  经验 {4}  ·  {5}",
                    bondTitle, sessions, masteries, first, bond?.Experience ?? 0, favorites);
                assets.text = !staged ? L.T("这套服装使用固定待机。") : plan.Mode switch
                {
                    CompanionPerformanceMode.Fixed => L.T("整首歌保持起始阶段。"),
                    CompanionPerformanceMode.Song => L.T("跟随谱面节奏切换阶段，图鉴中按时间预览。"),
                    _ => L.T("按顺序切换阶段，到最后一段后保持。")
                };
                _wardrobe.Subtitle.text = L.T("服装 {0} / {1}", Array.IndexOf(series, selected) + 1, series.Length);
                hint.text = "";
                UpdateStage();
            }

            void UpdateStage()
            {
                if (!details || selected == null) return;
                int current = _galleryPreview?.CurrentStage ?? plan.Start;
                var bank = selected.Art.CompanionAsset.SpeechAt(current);
                audition.gameObject.SetActive(bank != null);
                string soundLabel = bank == null ? (selected.Voiced ? L.T("随包语音") : L.T("无语音")) :
                    L.N("随包语音 · {0} 条", "随包语音 · {0} 条", bank.Clips.Length);
                voices.text = selected.Stages == 0 ? soundLabel :
                    L.T("当前阶段 {0}/{1}  ·  {2}", current + 1, selected.Stages + 1, soundLabel);
            }
            _stageChanged = UpdateStage;

            void Audition()
            {
                if (_galleryPreview?.ShowingModel != true) return;
                var bank = selected.Art.CompanionAsset.SpeechAt(_galleryPreview.CurrentStage);
                if (bank == null) return;
                clip %= bank.Clips.Length;
                var voice = bank.Clips[clip++];
                hint.text = _galleryPreview.TryVoice(voice, LiveCompanionPose.Hello)
                    ? $"{clip}/{bank.Clips.Length}  {CompanionVoices.Subtitle(voice)}" : L.T("请先启用伙伴语音");
            }
            Button DetailButton(string title, int x, Action action, int top = 278)
            {
                var button = Add(title, x, top, 156, action);
                button.transform.SetParent(detailRoot, false);
                return button;
            }
            audition = DetailButton(L.T("试听下一条"), 0, Audition);
            playMode = DetailButton(L.T("自动推进"), 0, () =>
            {
                plan.Mode = (CompanionPerformanceMode)(((int)plan.Mode + 1) % 3);
                _galleryPreview?.Configure(plan);
                DescribeDetail();
            }, 222);
            startStage = DetailButton(L.T("起始阶段"), 170, () =>
            {
                plan.Start = (plan.Start + 1) % (selected.Stages + 1);
                _galleryPreview?.Configure(plan);
                DescribeDetail();
            }, 222);
            previousStage = DetailButton(L.T("上一阶段"), 340, () =>
            {
                if (_galleryPreview?.ShowingModel != true) { hint.text = L.T("需要 Live2D 模型"); return; }
                var previewPlan = plan.Copy();
                previewPlan.Start = Math.Max(0, _galleryPreview.CurrentStage - 1);
                previewPlan.Mode = CompanionPerformanceMode.Fixed;
                _galleryPreview.Configure(previewPlan);
                hint.text = L.T("预览阶段 {0} · 不影响起始设置", previewPlan.Start + 1);
            }, 222);
            nextStage = DetailButton(L.T("下一阶段"), 510, () =>
            {
                if (_galleryPreview == null) { hint.text = L.T("请等待预览加载"); return; }
                if (selected.Art.CompanionAsset?.IdleStages.Length is not > 0)
                    hint.text = L.T("当前形象没有额外待机阶段");
                else if (!_galleryPreview.Continuous || !_galleryPreview.ShowingModel)
                    hint.text = L.T("需要支持分段预览的 Live2D 模型");
                else hint.text = _galleryPreview.PreviewNextStage() ? L.T("正在进入下一阶段") : L.T("过渡尚未结束或已到最后阶段");
            }, 222);

            void Navigate(int direction)
            {
                if (!details) { page += direction; DrawPage(); return; }
                if (series.Length < 2) return;
                var item = series[(Array.IndexOf(series, selected) + direction + series.Length) % series.Length];
                Choose(item);
                DescribeDetail();
            }
            void ToggleDetail()
            {
                if (selected == null) return;
                details = !details;
                detailRoot.gameObject.SetActive(details);
                foreach (var control in new[] { search.gameObject, fav.gameObject, sound.gameObject, last.gameObject, role.gameObject })
                    control.SetActive(!details);
                Title(detail, details ? L.T("返回图鉴") : L.T("服装详情"));
                Title(previous, details ? L.T("上个形象") : L.T("上一页"));
                Title(next, details ? L.T("下个形象") : L.T("下一页"));
                _wardrobe.Title.text = details ? L.T("服装详情") : L.T("伙伴图鉴");
                Describe();
                if (details)
                {
                    ClearArt();
                    art = null;
                    foreach (var card in cards) card.gameObject.SetActive(false);
                    series = all.Where(e => e.Role == selected.Role).ToArray();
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
            detail = Add(L.T("服装详情"), 962, 0, 142, ToggleDetail);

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
                    // Let a burst of taps settle before binding and reading a model.
                    await UniTask.Delay(120, ignoreTimeScale: true, cancellationToken: token);
                    var config = state.ActiveConfiguration();
                    config.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = outfit.Source;
                    var bindings = _store.Bind(config);
                    var prefs = _book.SettingsFor(outfit.Role);
                    var settings = LiveSettingsStore.Shared.Load();
                    bool light = settings.LightCompanion(SystemInfo.systemMemorySize, SystemInfo.processorCount);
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
                        if (light) { previewFailed = true; info.text = L.T("当前形象不可用，请检查伙伴设置"); return; }
                        pending.Dispose();
                        pending = null;
                        light = true;
                    }
                    _galleryPreview = pending;
                    pending = null;
                    if (outfit.Stages > 0) _galleryPreview.Configure(plan);
                    Describe();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { if (!token.IsCancellationRequested) { previewFailed = true; info.text = ex.Message; } }
                finally { pending?.Dispose(); }
            }

            void Describe()
            {
                if (selected == null) return;
                _book.Bonds.TryGetValue(_book.Profile(selected.Role), out var bond);
                bool linkedRole = _book.ProfileLinks.ContainsKey(selected.Role);
                share.gameObject.SetActive(details && (linkedRole || selected.Role != _identity));
                Title(share, linkedRole ? L.T("解除档案共享") : L.T("共享档案"));
                Title(favoriteButton, Star(selected) ? L.T("取消收藏") : L.T("收藏"));
                string status = previewFailed ? L.T("当前形象不可用，请检查伙伴设置") :
                    _galleryPreview == null ? L.T("加载中") : selected.Source == active ? L.T("使用中") : L.T("预览中");
                string sessionsTogether = L.N("同行 {0} 局", "同行 {0} 局", bond?.Sessions ?? 0);
                info.text = L.T("{0}  ·  {1}\n{2}", selected.Name, status, sessionsTogether);
            }
            void Choose(Outfit item)
            {
                if (item != null && item == selected && loading != null && !previewFailed)
                {
                    Describe();
                    return;
                }
                StopPreview();
                selected = item;
                previewFailed = false;
                clip = 0;
                if (item != null)
                {
                    plan = _book.SettingsFor(item.Role).ForOutfit(item.Id, item.Stages);
                }
                UpdatePool();
                share.gameObject.SetActive(false);
                favoriteButton.interactable = detail.interactable = pool.interactable = item != null;
                pose = 0;
                if (item == null) { info.text = L.T("没有符合条件的服装"); return; }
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
                previous.interactable = page > 0;
                next.interactable = page < pages - 1;
                _wardrobe.Subtitle.text = L.T("{0} 套 · {1}/{2} 页 · 点选预览，应用后生效",
                    visible.Length, page + 1, pages);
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
                if (details) return;
                if (pinned && pinnedRole == null)
                {
                    pinnedRole = _book.Profile(selected?.Role ?? _identity);
                    pinnedSeries = selected?.Series;
                }
                if (!pinned) pinnedRole = null;
                string query = search.text.Trim();
                var matches = all.Where(e =>
                    (!pinned || e.Series == pinnedSeries || _book.Profile(e.Role) == pinnedRole) && (!favorite || Star(e)) &&
                    (!voiced || e.Voiced) && (e.Name + " " + e.Role + " " + e.Suit + " " + e.Series).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
                if (recent) matches = matches.Where(e => _book.Recent.Contains(e.Id)).OrderBy(e => _book.Recent.IndexOf(e.Id));
                visible = matches.ToArray();
                Title(fav, favorite ? L.T("★ 收藏") : L.T("收藏"));
                Title(sound, voiced ? L.T("✓ 有语音") : L.T("有语音"));
                Title(last, recent ? L.T("✓ 最近") : L.T("最近"));
                Title(role, pinned ? L.T("✓ 同角色") : L.T("同角色"));
                page = 0;
                DrawPage();
            }
            for (int i = 0; i < 6; i++)
            {
                int n = i;
                var card = cards[i] = PanelButton(_wardrobe, L.T("服装"), i % 3 * 226, 58 + i / 3 * 166, 216,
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
            previous = Add(L.T("上一页"), 0, 398, 138, () => Navigate(-1));
            next = Add(L.T("下一页"), 148, 398, 138, () => Navigate(1));
            favoriteButton = Add(L.T("收藏"), 296, 398, 158, () =>
            {
                if (selected == null) return;
                var prefs = _book.SettingsFor(selected.Role);
                if (!prefs.FavoriteOutfits.Remove(selected.Suit))
                {
                    if (prefs.FavoriteOutfits.Count >= 256) { info.text = L.T("收藏已满"); return; }
                    prefs.FavoriteOutfits.Add(selected.Suit);
                }
                _book.SetSettings(selected.Role, prefs);
                if (_book.Profile(selected.Role) == _book.Profile(_identity)) _preferences = prefs;
                PlayerProfileStore.Local.SaveCompanions(_book);
                Describe();
                if (details) DescribeDetail();
                else if (favorite) Filter();
                else DrawPage();
            });
            share = Add(L.T("共享 / 解除档案"), 464, 398, 204, () =>
            {
                if (selected == null) return;
                try
                {
                    _book.Link(selected.Role, _identity);
                    _preferences = _book.SettingsFor(_identity);
                    PlayerProfileStore.Local.SaveCompanions(_book);
                    Describe();
                    if (details) DescribeDetail();
                }
                catch (Exception e) { info.text = e.Message; }
            });
            Add(L.T("预览互动"), 690, 398, 132, () =>
            {
                if (_galleryPreview == null || selected == null) return;
                pose = pose % 10 + 1;
                int index = new[] { 0, 1, 15, 6, 14, 11, 10, 16, 0, 2, 3 }[pose];
                var prefs = _book.SettingsFor(selected.Role);
                var option = prefs.Options(index, selected.Art.Script)[0];
                if (!_galleryPreview.PlayBank(index, (LiveCompanionPose)pose, out var subtitle))
                    _galleryPreview.ReactEvent(prefs, index, (LiveCompanionPose)pose, option.Voice, option.Clip);
                info.text = !string.IsNullOrEmpty(subtitle) ? subtitle : _galleryPreview.Continuous
                    ? selected.Name + L.T(" · 保持当前舞台阶段，仅试听语音")
                    : selected.Name + " · " + L.T(_poses[pose]);
            });
            void Apply(bool pin)
            {
                if (selected == null) return;
                if (_galleryPreview == null)
                {
                    _wardrobe.Subtitle.text = previewFailed ? L.T("当前形象不可用，请检查伙伴设置") : L.T("加载中");
                    return;
                }
                if (!_galleryPreview.ShowingModel) return;
                try
                {
                    var config = state.ActiveConfiguration();
                    config.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = selected.Source;
                    _store.SaveConfiguration(config, state.Revision);
                    var prefs = _book.SettingsFor(selected.Role);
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
            Add(L.T("应用"), 830, 398, 100, () => Apply(false));
            Add(L.T("设为首页伙伴"), 938, 398, 166, () => Apply(true));
            search.onValueChanged.AddListener(_ => Filter());
            _wardrobe.Open();
            DrawPage();
        }
    }
}
