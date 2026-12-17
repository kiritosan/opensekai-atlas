using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The built-in bundle and installed revisions share this page and its category, preview
    /// and group selection rows. Only installed revisions have manifest metadata and uninstall.
    /// </summary>
    internal sealed class PackDetailPage : PackPage
    {
        private const float LEFT_WIDTH = 600f;
        private const float COLUMN_GAP = 32f;
        private const float HERO_HEIGHT = 320f;
        private const float ICON_SIZE = 124f;
        private const float GROUP_ROW = 104f;

        private readonly string _packId;
        private readonly string _digest;
        private readonly TextMeshProUGUI _title;
        private readonly TextMeshProUGUI _subtitle;
        private readonly PackIconView _icon;
        private readonly TextMeshProUGUI _name;
        private readonly TextMeshProUGUI _meta;
        private readonly TextMeshProUGUI _counts;
        private readonly RectTransform _presetPanel;
        private readonly TextMeshProUGUI _presetName;
        private readonly TextMeshProUGUI _presetText;
        private readonly RectTransform _presetTag;
        private readonly Button _presetButton;
        private readonly TextMeshProUGUI _legacyHint;
        private readonly RectTransform _groups;
        private readonly ScrollRect _groupScroll;
        private readonly List<GameObject> _rows = new List<GameObject>();
        private readonly PackUninstallPanel _uninstallCard;
        private readonly CancellationTokenSource _iconLoad = new CancellationTokenSource();
        private InstalledMaterialPack _pack;

        private bool IsBuiltin => _packId == null;

        internal PackDetailPage(PackScreen screen, InstalledMaterialPack pack) : base(screen, "PackDetail")
        {
            _packId = pack?.PackId;
            _digest = pack?.Digest;
            RectTransform bar = ServerWidgets.TopBar(Root, string.Empty, screen.Back, screen.OpenSettings, out _title, out _subtitle, out _);
            _title.richText = false;
            _subtitle.richText = false;

            float margin = LibraryTheme.Spacing.PAGE_MARGIN;
            RectTransform body = LibraryUi.CreateRect("Body", Root);
            LibraryWidgets.Inset(body, margin, 40f, margin, LibraryTheme.Layout.TOP_BAR_HEIGHT + 8f);

            RectTransform left = LibraryUi.CreateRect("Left", body);
            left.anchorMin = Vector2.zero;
            left.anchorMax = new Vector2(0f, 1f);
            left.pivot = new Vector2(0f, 0.5f);
            left.offsetMin = Vector2.zero;
            left.offsetMax = new Vector2(LEFT_WIDTH, 0f);

            // The pack itself.
            var hero = new HomeCardFrame(left, "Hero", HomeTheme.Layout.CARD_RADIUS, null, 1f);
            LibraryWidgets.TopStrip(hero.Root, 0f, 0f, 0f, HERO_HEIGHT);
            Image glow = LibraryUi.CreateImage("Glow", hero.Content, HomeTheme.Colors.WithAlpha(HomeTheme.Colors.Rose, 40));
            glow.sprite = LibraryShapes.Glow();
            glow.raycastTarget = false;
            LibraryWidgets.Place(glow.rectTransform, new Vector2(0f, 1f), new Vector2(0.5f, 0.5f), new Vector2(110f, -110f), new Vector2(560f, 560f));
            float pad = HomeTheme.Layout.CARD_PADDING;
            // The built-in bundle wears the same badge as its row in the list; a pack, its own icon.
            RectTransform iconRoot;
            if (IsBuiltin)
            {
                iconRoot = PackWidgets.BuiltinBadge(hero.Content, ICON_SIZE);
            }
            else
            {
                _icon = new PackIconView(hero.Content, ICON_SIZE);
                iconRoot = _icon.Root;
            }
            LibraryWidgets.Place(iconRoot, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(pad, -pad), new Vector2(ICON_SIZE, ICON_SIZE));
            float textLeft = pad + ICON_SIZE + 24f;
            TextMeshProUGUI eyebrow = PackWidgets.Eyebrow(hero.Content, L.Eyebrow("RESOURCE PACK", "资源包"), HomeTheme.Colors.Rose, 18f, 22f);
            LibraryWidgets.TopStrip(eyebrow.rectTransform, textLeft, pad, pad, 26f);
            // IDs have no spaces to wrap at, so a long name shrinks to fit its two lines instead.
            _name = PackWidgets.UserLabel("Name", hero.Content, string.Empty, 38f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            _name.textWrappingMode = TextWrappingModes.Normal;
            _name.alignment = TextAlignmentOptions.TopLeft;
            _name.enableAutoSizing = true;
            _name.fontSizeMin = 22f;
            _name.fontSizeMax = 38f;
            LibraryWidgets.TopStrip(_name.rectTransform, textLeft, pad, pad + 28f, ICON_SIZE - 28f);
            _meta = PackWidgets.UserLabel("Meta", hero.Content, string.Empty, 18f, LibraryTheme.Colors.TextMuted);
            _meta.textWrappingMode = TextWrappingModes.Normal;
            _meta.alignment = TextAlignmentOptions.TopLeft;
            _meta.lineSpacing = 6f;
            LibraryWidgets.TopStrip(_meta.rectTransform, pad, pad, pad + ICON_SIZE + 18f, 56f);
            _counts = LibraryWidgets.Label("Counts", hero.Content, string.Empty, 18f, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.TopStrip(_counts.rectTransform, pad, pad, pad + ICON_SIZE + 80f, 28f);

            // Its preset.
            PackWidgets.Caption(left, IsBuiltin ? L.T("整合包配置") : L.T("随包预设"), 0f, 0f, HERO_HEIGHT + 10f);
            Image preset = PackWidgets.Group(left, "Preset");
            _presetPanel = preset.rectTransform;
            LibraryWidgets.TopStrip(_presetPanel, 0f, 0f, HERO_HEIGHT + 10f + LibraryTheme.Layout.SECTION_CAPTION_HEIGHT, 220f);
            _presetName = PackWidgets.UserLabel("Name", _presetPanel, string.Empty, 28f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.TopStrip(_presetName.rectTransform, 26f, 160f, 20f, 40f);
            _presetTag = PackWidgets.Tag(_presetPanel, L.T("正在使用"), HomeTheme.Colors.Rose, out _, 32f, filled: true);
            LibraryWidgets.Place(_presetTag, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-22f, -24f), _presetTag.sizeDelta);
            _presetText = PackWidgets.Paragraph(_presetPanel, "Text", string.Empty, 18f, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(_presetText.rectTransform, 26f, 26f, 66f, 62f);
            _presetButton = ServerWidgets.LabelledButton(_presetPanel, "UseBundle", L.T("使用整合包"), LibraryIcon.Check, UsePreset, 240f, 60f,
                PackWidgets.Accent, LibraryTheme.Colors.TextOnAccent, UiCue.None);
            LibraryWidgets.Place((RectTransform)_presetButton.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f, 22f), new Vector2(240f, 60f));

            if (!IsBuiltin)
            {
                _legacyHint = PackWidgets.Paragraph(left, "Legacy",
                    L.T("此修订安装于旧版本，暂未读取包名、图标与预设。重新导入同一 ZIP 即可显示。"), 17f, LibraryTheme.Colors.Warning);
                LibraryWidgets.TopStrip(_legacyHint.rectTransform, 8f, 0f, HERO_HEIGHT + 286f, 50f);

                Button uninstall = ServerWidgets.LabelledButton(left, "Uninstall", L.T("卸载此修订"), LibraryIcon.Trash, OpenUninstall, 260f, 64f,
                    LibraryTheme.Colors.DangerSurface, LibraryTheme.Colors.Danger, UiCue.None);
                LibraryWidgets.Place((RectTransform)uninstall.transform, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(260f, 64f));
                _uninstallCard = new PackUninstallPanel(screen);
            }

            // Its groups.
            RectTransform right = LibraryUi.CreateRect("Groups", body);
            LibraryWidgets.Inset(right, LEFT_WIDTH + COLUMN_GAP, 0f, 0f, 0f);
            PackWidgets.Caption(right, L.T("资源组"), 0f, 0f, 0f);
            RectTransform listArea = LibraryUi.CreateRect("List", right);
            LibraryWidgets.Inset(listArea, -6f, 0f, -6f, LibraryTheme.Layout.SECTION_CAPTION_HEIGHT);
            _groups = ServerWidgets.VerticalList(listArea, out _groupScroll, 10f, new RectOffset(6, 6, 0, 16));

        }

        internal override void OnShown() => Refresh();

        internal override void OnStateChanged() => Refresh();

        internal override bool TryHandleBack()
        {
            if (_uninstallCard?.IsOpen == true)
            {
                _uninstallCard.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }

            return false;
        }

        protected override void OnDispose()
        {
            _iconLoad.Cancel();
            _iconLoad.Dispose();
            _uninstallCard?.Dispose();
        }

        private void Refresh()
        {
            MaterialPackState state = Screen.State;
            if (IsBuiltin && state != null)
            {
                var sets = state.Preset.GetBuiltinSets();
                var categories = MaterialCategories.All.Where(MaterialCategories.HasBuiltinSets).ToList();
                _title.text = _name.text = PackScreen.BuiltinBundleName;
                _subtitle.text = L.T("游戏自带资源");
                _meta.text = UiText.List(categories.Select(c => MaterialSlotCatalog.Category(c).Title));
                _counts.text = L.N("{0} 个类别", "{0} 个类别", categories.Count) + "  ·  "
                    + L.N("{0} 个资源组", "{0} 个资源组", categories.Sum(MaterialCategories.BuiltinSetCount));
                _presetName.text = string.Join(L.T(" · "), categories.Select(c => MaterialSlotCatalog.BuiltinLabel(c, sets)));
                _presetText.text = L.T("右侧选用的资源组也用于补全其他整合包和混搭缺少的资源。");
                bool selected = state.IsPresetMode ? state.Preset.IsBuiltin :
                    state.MixConfiguration().SameChoicesAs(new MaterialPackConfiguration { Builtin = sets });
                ShowInUse(state, selected);
                RebuildGroups(state);
                return;
            }
            _pack = state?.FindPack(_packId, _digest);
            if (_pack == null)
            {
                // Uninstalled (here or by a reload): nothing left to show.
                if (Screen.Top == this) Screen.Pop();
                return;
            }

            string name = PackWidgets.PackName(_pack);
            _title.text = name;
            _subtitle.text = "v" + _pack.Version + "  ·  " + _pack.PackId + "  ·  " + _pack.ShortDigest;
            _name.text = name;
            int revisions = state.Installed.Count(p => p.PackId == _pack.PackId);
            _meta.text = L.T("版本 {0}  ·  包 ID {1}", _pack.Version, _pack.PackId) + "\n" + L.T("摘要 {0}…", _pack.Digest.Substring(0, 16))
                + (revisions > 1 ? "  ·  " + L.N("同一包共 {0} 个修订", "同一包共 {0} 个修订", revisions) : string.Empty);
            int categoryCount = _pack.Groups.Select(g => g.Category).Distinct().Count();
            _counts.text = L.N("{0} 个类别", "{0} 个类别", categoryCount) + "  ·  " + L.N("{0} 个资源组", "{0} 个资源组", _pack.Groups.Count)
                + (_pack.Icon == null ? "  ·  " + L.T("无图标") : string.Empty);
            LoadIcon().Forget();

            if (_pack.Preset != null)
            {
                _presetName.text = _pack.Preset.Name;
                string declared = UiText.List(MaterialCategories.All.Where(_pack.Preset.Categories.ContainsKey)
                    .Select(c => MaterialSlotCatalog.Category(c).Title));
                bool choices = MaterialCategories.All.Any(c => MaterialPresets.Options(_pack, c).Count > 1);
                // L10N: {0} lists the categories the pack's preset sets.
                _presetText.text = Punctuation.Sentences(declared.Length > 0 ? L.T("设置 {0}。", declared) : null, L.T("缺少的资源跟随游戏内置整合包。"),
                    choices ? L.T("右侧可为各类别选用资源组。") : null);
                ShowInUse(state, InUse(state));
            }
            else
            {
                _presetName.text = L.T("未附带预设");
                _presetText.text = L.T("可以在混搭的各类别中启用此包的资源组。");
                _presetTag.gameObject.SetActive(false);
                _presetButton.gameObject.SetActive(false);
            }

            _legacyHint.gameObject.SetActive(_pack.MetadataVersion < InstalledMaterialPack.CURRENT_METADATA_VERSION);
            RebuildGroups(state);
        }

        private async UniTaskVoid LoadIcon()
        {
            InstalledMaterialPack pack = _pack;
            Sprite sprite = await Screen.Media.LoadIconAsync(Screen.Store, pack, _iconLoad.Token);
            if (!IsDisposed && _pack == pack) _icon.SetSprite(sprite);
        }

        private void RebuildGroups(MaterialPackState state)
        {
            foreach (GameObject row in _rows)
            {
                row.SetActive(false);
                Object.Destroy(row);
            }
            _rows.Clear();
            if (IsBuiltin)
            {
                var sets = state.Preset.GetBuiltinSets();
                foreach (string category in MaterialCategories.All.Where(MaterialCategories.HasBuiltinSets))
                {
                    AddCaption(category);
                    for (int i = 1; i <= MaterialCategories.BuiltinSetCount(category); i++)
                    {
                        int set = i;
                        bool selected = sets.Get(category) == set;
                        AddGroupRow(category + "-" + set, category, MaterialSlotCatalog.BuiltinLabel(category, set), PackScreen.BuiltinBundleName,
                            selected ? L.T("已选用") : null, selected, () => Screen.Preview.OpenBuiltin(category, set),
                            selected ? null : () => SelectBuiltin(category, set));
                    }
                }
                return;
            }

            AddRevisionChoices(state);
            if (_pack.Preset != null)
            {
                RebuildBundleChoices(state);
                return;
            }

            foreach (string category in MaterialCategories.All)
            {
                List<MaterialPackGroup> groups = _pack.Groups.Where(g => g.Category == category).ToList();
                if (groups.Count == 0) continue;
                AddCaption(category);
                foreach (MaterialPackGroup group in groups) AddInstalledGroup(state, group);
            }
        }

        /// <summary>
        /// A bundle's settings, as the built-in bundle has them: per category, the groups its preset
        /// can use as the main group, the one in use marked. A category with a single option needs
        /// no choice and is left out.
        /// </summary>
        private void RebuildBundleChoices(MaterialPackState state)
        {
            IReadOnlyDictionary<string, string> chosen = state.BundleGroupsOf(_pack.PackId, _pack.Digest);
            foreach (string category in MaterialCategories.All)
            {
                IReadOnlyList<MaterialPackGroup> options = MaterialPresets.Options(_pack, category);
                if (options.Count < 2) continue;
                string main = MaterialPresets.MainGroup(_pack, category, chosen);
                string behind = UiText.List(_pack.Preset.Categories[category].Groups.Skip(1)
                    .Select(id => PackWidgets.GroupName(_pack.Groups.Find(g => g.Id == id))));
                AddCaption(category);
                foreach (MaterialPackGroup group in options)
                {
                    bool selected = group.Id == main;
                    string description = group.Id + "  ·  " + Coverage(group) + (behind.Length > 0 ? "  ·  " + L.T("缺项由 {0} 补上", behind) : string.Empty);
                    string id = group.Id;
                    string groupCategory = category;
                    AddGroupRow(id, category, PackWidgets.GroupName(group), description, selected ? L.T("已选用") : null, selected,
                        () => Screen.Preview.OpenGroup(_pack, group), selected ? null : () => Screen.SaveBundleGroup(_pack, groupCategory, id));
                }
            }

            if (_rows.Count > 0) return;
            RectTransform empty = ServerWidgets.ListItem(_groups, "NoChoices", 120f);
            TextMeshProUGUI text = PackWidgets.Paragraph(empty, "Text",
                L.T("这个整合包的每个类别只有一个资源组，已全部选用，无需设置。"), 19f, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.Inset(text.rectTransform, 8f, 16f, 8f, 16f);
            _rows.Add(empty.gameObject);
        }

        private void AddRevisionChoices(MaterialPackState state)
        {
            var target = _pack;
            foreach (var old in state.Installed.Where(x => x.PackId == target.PackId && x.Digest != target.Digest))
            {
                bool used = MaterialPackStore.References(state, old);
                int added = target.Groups.Count(g => !old.Groups.Any(o => o.Id == g.Id && o.Category == g.Category));
                int removed = old.Groups.Count + added - target.Groups.Count;
                int stages = target.Groups.Count(g => g.Sprites?.Values.Any(s => s.CompanionAsset?.IdleStages?.Length > 0) == true);
                string title = L.T("版本 {0} ({1}) → {2}", old.Version, old.ShortDigest, target.Version);
                string summary = L.T("资源组 +{0} / −{1} · 多阶段待机 {2} · 保留两版", added, removed, stages);
                AddGroupRow(old.Digest, MaterialCategories.HUD, title, summary, used ? L.T("已配置") : null, used,
                    null, used ? () => Screen.SwitchRevision(old, target, state.Revision) : null, true);
            }
        }

        private static string Coverage(MaterialPackGroup group)
        {
            int total = MaterialCategories.Slots(group.Category).Count();
            int provided = MaterialCategories.Slots(group.Category).Count(group.Provides);
            string coverage = group.Category == MaterialCategories.BACKGROUND
                ? L.N("{0} 个图层，整组替换", "{0} 个图层，整组替换", group.Background.Layers.Length)
                : L.N("提供 {1} / {0} 个槽位", "提供 {1} / {0} 个槽位", total, provided);
            if (group.Layout != null) coverage += "  ·  " + L.T("含连击布局");
            if (group.Sprites.Values.Any(s => s.TemplateSet.HasValue))
                coverage += "  ·  " + L.T("模板套装 {0}", group.Sprites.Values.First(s => s.TemplateSet.HasValue).TemplateSet);
            return coverage;
        }

        private void AddCaption(string category)
        {
            var info = MaterialSlotCatalog.Category(category);
            RectTransform caption = ServerWidgets.ListItem(_groups, "Caption-" + category, 44f);
            Image dot = LibraryWidgets.Panel("Dot", caption, 5f, info.Tint);
            LibraryWidgets.Place(dot.rectTransform, Vector2.zero, Vector2.zero, new Vector2(10f, 12f), new Vector2(10f, 10f));
            TextMeshProUGUI label = LibraryWidgets.Label("Label", caption, info.Title + "  ·  " + info.Description, 19f,
                LibraryTheme.Colors.TextSecondary, FontStyles.Bold, TextAlignmentOptions.BottomLeft);
            LibraryWidgets.Inset(label.rectTransform, 30f, 4f, 0f, 0f);
            _rows.Add(caption.gameObject);
        }

        private void SelectBuiltin(string category, int set)
        {
            var state = Screen.State;
            if (state == null) return;
            var sets = state.Preset.GetBuiltinSets();
            sets.Set(category, set);
            Screen.SaveBuiltinBundle(sets, state.Revision);
        }

        private void AddInstalledGroup(MaterialPackState state, MaterialPackGroup group)
        {
            string reference = _pack.GroupReference(group.Id);
            MaterialGroupSelection selection = state.Selection(group.Category);
            int order = selection.Groups.IndexOf(reference);
            // L10N: The group's place in the mix: {0} is 1 for the group that covers all the others.
            string usage = order < 0 ? null : L.T("混搭第 {0} 位", order + 1);
            AddGroupRow(group.Id, group.Category, PackWidgets.GroupName(group), group.Id + "  ·  " + Coverage(group), usage, order == 0,
                () => Screen.Preview.OpenGroup(_pack, group), () => Screen.OpenCategory(group.Category));
        }

        private void AddGroupRow(string id, string category, string title, string description, string usage, bool primary,
            UnityAction previewGroup, UnityAction useGroup, bool revision = false)
        {
            RectTransform row = ServerWidgets.ListItem(_groups, "Group-" + id, GROUP_ROW);
            Image surface = LibraryWidgets.Panel("Surface", row, 22f, HomeTheme.Colors.Card);
            surface.raycastTarget = true;
            LibraryUi.Stretch(surface.rectTransform);
            LibraryWidgets.Outline(surface, 22f);
            TextMeshProUGUI name = PackWidgets.UserLabel("Name", row, title, 24f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.TopStrip(name.rectTransform, 28f, 420f, 16f, 34f);
            TextMeshProUGUI meta = PackWidgets.UserLabel("Meta", row, description, 17f, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(meta.rectTransform, 28f, 420f, 54f, 26f);

            if (usage != null)
            {
                RectTransform tag = PackWidgets.Tag(row, usage, MaterialSlotCatalog.Category(category).Tint, out _, 32f, filled: primary);
                LibraryWidgets.Place(tag, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-300f, 0f), tag.sizeDelta);
            }

            bool confirming = false;
            Button use = null;
            Button preview = null;
            void Confirm(bool pending)
            {
                confirming = pending;
                preview.GetComponentInChildren<TextMeshProUGUI>().text = pending ? L.T("取消") : L.T("保留配置");
                use.GetComponentInChildren<TextMeshProUGUI>().text = pending ? L.T("确认切换") : L.T("切换");
                meta.text = pending ? L.T("迁移此版本的混搭和预设引用，保留原包") : description;
            }
            string previewLabel = revision ? L.T("保留配置") : category == MaterialCategories.AUDIO ? L.T("试听") : L.T("预览");
            preview = ServerWidgets.LabelledButton(row, "Preview", previewLabel, LibraryIcon.Search, () =>
            {
                UiSound.Play(UiCue.Open);
                if (revision)
                {
                    Confirm(false);
                    Screen.ShowToast(L.T("已保留两个版本，配置未变"));
                }
                else previewGroup();
            }, 124f, 56f, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None);
            LibraryWidgets.Place((RectTransform)preview.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-156f, 0f), new Vector2(124f, 56f));
            use = ServerWidgets.LabelledButton(row, "Use", revision ? L.T("切换") : L.T("选用"), LibraryIcon.Forward, () =>
            {
                if (revision && !confirming) Confirm(true);
                else useGroup?.Invoke();
            },
                124f, 56f, LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None);
            LibraryWidgets.Place((RectTransform)use.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-20f, 0f), new Vector2(124f, 56f));
            if (useGroup == null) PackWidgets.SetEnabled(use, false);
            _rows.Add(row.gameObject);
        }

        /// <summary>
        /// The bundle's use button, built-in or installed alike: offering it in 预设 as the preset, in 混搭 as
        /// its starting choices, or standing greyed as 正在使用 once it is.
        /// </summary>
        private void ShowInUse(MaterialPackState state, bool selected)
        {
            _presetTag.gameObject.SetActive(selected);
            _presetButton.gameObject.SetActive(true);
            _presetButton.interactable = !selected;
            if (selected)
                ServerWidgets.SetLabelledButton(_presetButton, L.T("正在使用"), LibraryIcon.Check,
                    LibraryTheme.Colors.Control, LibraryTheme.Colors.TextSecondary);
            else
                ServerWidgets.SetLabelledButton(_presetButton, state.IsPresetMode ? L.T("使用整合包") : L.T("用作混搭起点"),
                    LibraryIcon.Check, PackWidgets.Accent, LibraryTheme.Colors.TextOnAccent);
        }

        private bool InUse(MaterialPackState state)
        {
            if (state.IsPresetMode) return state.Preset.IsFrom(_pack.PackId, _pack.Digest);
            try
            {
                return state.BundleConfiguration(MaterialPresetChoice.FromPack(_pack.PackId, _pack.Digest))
                    .SameChoicesAs(state.MixConfiguration());
            }
            catch (System.IO.InvalidDataException) { return false; }
        }

        private void UsePreset()
        {
            MaterialPackState state = Screen.State;
            if (state == null) return;
            if (IsBuiltin) Screen.UseBundle(MaterialPresetChoice.Builtin(state.Preset.GetBuiltinSets()));
            else if (_pack?.Preset != null) Screen.UseBundle(MaterialPresetChoice.FromPack(_pack.PackId, _pack.Digest));
        }

        private void OpenUninstall()
        {
            if (_pack == null) return;
            if (Screen.IsImporting)
            {
                UiSound.Play(UiCue.Blocked);
                Screen.ShowToast(L.T("正在导入资源包，请稍候。"));
                return;
            }

            _uninstallCard.Open(_pack);
        }
    }
}
