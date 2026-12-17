using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LitMotion;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Diagnostics;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.Tests.EditMode
{
    public sealed class ShopPageTests
    {
        private static readonly DateTimeOffset _epoch = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        private static readonly Regex _tileName = new Regex(@"^Item\d+$");
        private static readonly Regex _rowName = new Regex(@"^Purchase\d+$");

        private readonly List<ShopScreen> _screens = new List<ShopScreen>();
        private string _root;
        private GameObject _canvas;
        private RankingHistory _previousHistory;
        private IMotionScheduler _previousScheduler;
        private ManualMotionDispatcher _clock;
        private float _previousVolume;

        [SetUp]
        public void SetUp()
        {
            _previousVolume = UiSound.Volume;
            UiSound.Volume = 0f;
            _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "OpenSekai-Shop-" + Guid.NewGuid().ToString("N"))).FullName;
            _previousHistory = CustomMusicScorePlayHistoryStorage.RankingOverride;
            CustomMusicScorePlayHistoryStorage.Ranking = new RankingHistory(Path.Combine(_root, "results", "PlayHistory.jsonl"),
                new PlayHistorySummaryCache());
            _previousScheduler = HomeMotion.CaptureScheduler;
            _clock = new ManualMotionDispatcher();
            HomeMotion.CaptureScheduler = _clock.Scheduler;
            _canvas = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            ((RectTransform)_canvas.transform).sizeDelta = new Vector2(1920f, 1080f);
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_canvas);
            foreach (ShopScreen screen in _screens)
            {
                if (screen == null) continue;
                // Edit mode never calls OnDestroy, so the page's motions end here.
                screen.SetPresented(false, false);
                UnityEngine.Object.DestroyImmediate(screen.gameObject);
            }

            _screens.Clear();
            UiThemeCatalog.Apply(null);
            HomeMotion.CaptureScheduler = _previousScheduler;
            CustomMusicScorePlayHistoryStorage.RankingOverride = _previousHistory;
            UiSound.Volume = _previousVolume;
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void ACatalogKeepsItsShelfOrderAndCountsEachKind()
        {
            ShopCatalog catalog = Sample();
            Assert.That(catalog.Items.Select(item => item.Id), Is.EqualTo(new[] { "avatar-halo", "theme-dusk", "avatar-wave", "background-aurora" }));
            Assert.That(catalog.Count(ShopCategory.All), Is.EqualTo(4));
            Assert.That(catalog.Count(ShopCategory.Avatar), Is.EqualTo(2));
            Assert.That(catalog.Count(ShopCategory.Theme), Is.EqualTo(1));
            Assert.That(catalog.In(ShopCategory.Avatar).Select(item => item.Id), Is.EqualTo(new[] { "avatar-halo", "avatar-wave" }));
            Assert.That(catalog.Find("theme-dusk").Title, Is.EqualTo("黄昏"));
            Assert.That(catalog.Find("节拍头像"), Is.Null);

            Assert.Throws<ArgumentException>(() => new ShopCatalog(new[] { Avatar("same", 10), Avatar("same", 20) }));
            Assert.Throws<ArgumentException>(() => new ShopItem("all", ShopCategory.All, "全部", null, 10, Color.white));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ShopItem("free", ShopCategory.Theme, "免费", null, 0, Color.white));
        }

        [Test]
        public void TheShopSellsEveryStageAtItsOwnPrice()
        {
            IReadOnlyList<ShopItem> listed = ShopCatalog.Listed.In(ShopCategory.Background);
            Assert.That(listed.Select(item => item.StageId), Is.EqualTo(Sekai.LiveStages.All.Select(stage => stage.Id)));
            Assert.That(listed.Select(item => item.Price), Is.EqualTo(new[] { 3000, 3000, 3000, 10000 }));
            foreach (ShopItem item in listed)
            {
                Sekai.LiveStage stage = Sekai.LiveStages.Find(item.StageId);
                Assert.That(item.Id, Is.EqualTo("background-" + item.StageId));
                Assert.That(item.Price, Is.EqualTo(stage.Price), item.StageId);
                Assert.That(item.Title, Is.Not.EqualTo(item.StageId), item.StageId + " has a name");
                Assert.That(item.Description, Is.Not.Empty, item.StageId);
                Assert.That(item.AvatarId, Is.Null, item.StageId);
            }

            Assert.That(Sekai.LiveStages.Find(null), Is.Null, "no choice is the default stage");
            Assert.That(Sekai.LiveStages.Find("retired"), Is.Null, "a stage no longer on sale falls back to the default one");
        }

        [Test]
        public void TheShopSellsSixAvatarsAtEachOfThreePrices()
        {
            IReadOnlyList<ShopItem> listed = ShopCatalog.Listed.In(ShopCategory.Avatar);
            Assert.That(listed.Select(item => item.Price), Is.EqualTo(Enumerable.Repeat(1000, 6).Concat(Enumerable.Repeat(3000, 6))
                .Concat(Enumerable.Repeat(10000, 6))));
            Assert.That(ShopCatalog.Listed.Items.Take(listed.Count), Is.EqualTo(listed), "the avatars come first on the shelf");
            Assert.That(listed.Take(6).Select(item => item.AvatarId), Is.EqualTo(new[] { "note", "flick", "hexagon", "diamond", "halo", "orbit" }));
            foreach (ShopItem item in listed)
            {
                Assert.That(item.Id, Is.EqualTo("avatar-" + item.AvatarId));
                Assert.That(ProfileAvatars.IsKnown(item.AvatarId), Is.True, item.AvatarId);
                Assert.That(AchievementGoals.ForAvatar(item.AvatarId), Is.Null, item.AvatarId + " is not an achievement's too");
                Assert.That(item.Title, Is.Not.EqualTo(item.AvatarId), item.AvatarId + " has a name");
                Assert.That(item.Description, Is.Not.Empty, item.AvatarId);
            }

            // The ones drawn for the shop; the dearest six move.
            foreach (ShopItem item in listed.Skip(6))
            {
                Assert.That(ProfileAvatars.Find(item.AvatarId).Kind, Is.EqualTo(ProfileAvatars.Emblem.Art), item.AvatarId);
                Assert.That(AvatarArt.Has(item.AvatarId), Is.True, item.AvatarId);
                Assert.That(AvatarArt.Moves(item.AvatarId), Is.EqualTo(item.Price == 10000), item.AvatarId);
                var mesh = new VectorMesh();
                mesh.Begin(100f, 1f);
                AvatarArt.Draw(mesh, item.AvatarId, VectorMesh.Ink.Of(200, 160, 255));
                Assert.That(mesh.Indices.Count, Is.GreaterThan(300), item.AvatarId + " is drawn");
                mesh.Begin(100f, 1f);
                AvatarArt.DrawMotion(mesh, item.AvatarId, VectorMesh.Ink.Of(200, 160, 255), 1.3f);
                Assert.That(mesh.Vertices.Count > 0, Is.EqualTo(item.Price == 10000), item.AvatarId);
            }

            int free = ProfileAvatars.All.Count(avatar => !ShopAvatars.Sells(avatar.Id) && AchievementGoals.ForAvatar(avatar.Id) == null);
            Assert.That(free, Is.EqualTo(6), "the six plainest stay free");
        }

        [Test]
        public void AnAvatarOnSaleIsWornOnlyOnceBought()
        {
            PlayerProfileStore store = WithCoins(1000);
            Assert.That(store.OwnsAvatar("wave"), Is.True, "the icons stay free");
            Assert.That(store.OwnsAvatar("note"), Is.False);
            Assert.That(store.OwnsAvatar("phoenix_feather"), Is.False);
            Assert.Throws<InvalidOperationException>(() => store.SetAppearance("Player", "note"));

            // One chosen before it went on sale is worn as the default until it is bought.
            store.SetAppearance("Player", "wave");
            string profile = Directory.GetFiles(_root, "profile.json", SearchOption.AllDirectories).Single();
            File.WriteAllText(profile, "{\"nickname\":\"Player\",\"avatarId\":\"note\"}");
            Assert.That(new PlayerProfileStore(Path.Combine(_root, "profile")).Read().Appearance.AvatarId, Is.EqualTo("default"));

            ShopScreen screen = Open(store);
            ShopItem note = screen.Catalog.Find("avatar-note");
            Assert.That(note.AvatarId, Is.EqualTo("note"));
            Assert.That(screen.Buy(note), Is.True);
            Assert.That(store.OwnsAvatar("note"), Is.True);
            Assert.That(store.Read().Appearance.AvatarId, Is.EqualTo("note"), "bought, it is worn again");
            Assert.DoesNotThrow(() => store.SetAppearance("Player", "note"));
            Assert.Throws<InvalidOperationException>(() => store.SetAppearance("Player", "flick"));
            Assert.That(new PlayerProfileStore(Path.Combine(_root, "profile")).OwnsAvatar("note"), Is.True);
        }

        [Test]
        public void ThePickerKeepsAvatarsOnSaleUntilTheyAreBought()
        {
            RectTransform layer = LibraryUi.CreateRect("Layer", _canvas.transform);
            string saved = null;
            var picker = new ProfileEditPanel(layer, (name, avatar) =>
            {
                saved = avatar;
                return true;
            });
            try
            {
                picker.Open(new ProfileAppearance("Player", "wave"), Array.Empty<AchievementProgress>(), id => id == "orbit" || !ShopAvatars.Sells(id));
                Assert.That(Find(layer.gameObject, "OnSale", "Tilenote").activeSelf, Is.True);
                Assert.That(Find(layer.gameObject, "OnSale", "Tileorbit").activeSelf, Is.False, "bought");
                Assert.That(Find(layer.gameObject, "OnSale", "Tileheart").activeSelf, Is.False, "free");
                Assert.That(Find(layer.gameObject, "OnSale", "Tilestar_crown").activeSelf, Is.True);

                Find(layer.gameObject, "Hit", "Tilestar_crown").GetComponent<Button>().onClick.Invoke();
                Assert.That(Text(layer.gameObject, "LockNote"), Is.EqualTo("需在商店用 10,000 金币兑换"));
                Find(layer.gameObject, "Hit", "Tileorbit").GetComponent<Button>().onClick.Invoke();
                Assert.That(Text(layer.gameObject, "LockNote"), Is.Empty);
                Find(layer.gameObject, "Save").GetComponent<Button>().onClick.Invoke();
                Assert.That(saved, Is.EqualTo("orbit"));
            }
            finally
            {
                picker.Dispose();
            }
        }

        [Test]
        public void UnderAThemeWithThickerLinesEveryCardAndTileIsOutlinedInIt()
        {
            UiThemeCatalog.Apply(Sekai.UiThemes.BLOCK);
            ShopScreen screen = Open(WithCoins(), Sample());
            screen.SetFilter(ShopCategory.Theme);
            Image[] outlines = screen.GetComponentsInChildren<Image>(true)
                .Where(image => image.name == "Outline" && image.transform.parent != null
                    && (image.transform.parent.Find("Surface") != null || image.transform.parent.Find("Background") != null))
                .ToArray();
            Assert.That(outlines.Count(image => image.transform.parent.Find("Surface") != null), Is.GreaterThan(0), "the page's cards");
            Assert.That(outlines.Count(image => image.transform.parent.name == "Face"), Is.GreaterThan(1), "the tiles and the shelves");
            Assert.That(UiSkin.Current.OutlineWidth, Is.EqualTo(2f));
            foreach (Image outline in outlines)
            {
                Image panel = (outline.transform.parent.Find("Surface") ?? outline.transform.parent.Find("Background")).GetComponent<Image>();
                float radius = LibraryShapes.TryGetFrameRadius(panel.sprite, out float framed) ? framed
                    : outline.transform.parent.Find("Surface") != null ? LibraryTheme.Radius.CARD : LibraryTheme.Radius.PANEL;
                Assert.That(outline.sprite, Is.SameAs(LibraryShapes.Ring(radius, 2f)), outline.transform.parent.parent.name + " is outlined at the theme's 2 px");
            }
        }

        [Test]
        public void WithNothingOnSaleEveryKindSaysWhatIsComing()
        {
            PlayerProfileStore store = WithCoins();
            ShopScreen screen = Open(store, new ShopCatalog(Array.Empty<ShopItem>()));
            Assert.That(Text(screen.gameObject, "Balance"), Is.EqualTo(ShopCopy.Coins(store.ReadCoins())));
            Assert.That(Tiles(screen), Is.Zero);
            Assert.That(Shelves(screen), Is.EqualTo(new[] { "ShelfAvatar", "ShelfTheme", "ShelfBackground" }));
            Assert.That(Text(screen.gameObject, "ShelfTitle"), Is.EqualTo("商品正在准备中，先攒一些金币吧"));
            Assert.That(Text(screen.gameObject, "OwnedCount"), Is.Empty);
            Assert.That(Find(screen.gameObject, "Empty").activeSelf, Is.True, "no purchases yet");

            screen.SetFilter(ShopCategory.Background);
            Assert.That(Shelves(screen), Is.EqualTo(new[] { "ShelfBackground" }));
            Assert.That(Text(screen.gameObject, "ShelfTitle"), Is.EqualTo("动态背景即将上架"));
        }

        [Test]
        public void TheGoodsAreFilteredByKindAndAKindWithoutGoodsShowsItsShelf()
        {
            ShopScreen screen = Open(WithCoins(), Sample());
            Assert.That(Tiles(screen), Is.EqualTo(4));
            Assert.That(Shelves(screen), Is.Empty);
            Assert.That(Text(screen.gameObject, "OwnedCount"), Is.EqualTo("已拥有 0 / 4"));

            screen.SetFilter(ShopCategory.Avatar);
            Assert.That(Tiles(screen), Is.EqualTo(2));
            Assert.That(screen.View.FindTile("avatar-wave"), Is.Not.Null);
            Assert.That(screen.View.FindTile("theme-dusk"), Is.Null);

            var catalog = new ShopCatalog(new[] { Avatar("avatar-halo", 30) });
            screen.Catalog = catalog;
            screen.Reload();
            screen.SetFilter(ShopCategory.Theme);
            Assert.That(Tiles(screen), Is.Zero);
            Assert.That(Shelves(screen), Is.EqualTo(new[] { "ShelfTheme" }));
        }

        [Test]
        public void TheTilesAreMadeAheadWhateverShelfWasLeftChosen()
        {
            ShopScreen screen = ShopScreen.Create();
            _screens.Add(screen);
            screen.Store = WithCoins();
            screen.Catalog = Sample();
            screen.SetFilter(ShopCategory.Avatar);
            int AllTiles() => screen.GetComponentsInChildren<RectTransform>(true).Count(rect => _tileName.IsMatch(rect.name));
            Assert.That(AllTiles(), Is.EqualTo(2));
            // Left on 头像 the page made no more, so 全部 built the rest in the tap's frame (X-E4).
            for (int i = 0; i < 20 && !screen.PrepareEntry(new Vector2(1920f, 1080f), double.MaxValue); i++) { }
            Assert.That(AllTiles(), Is.EqualTo(4));
        }

        [Test]
        public void ExchangingSpendsThePriceOnceAndTheItemIsOwnedFromThen()
        {
            PlayerProfileStore store = WithCoins();
            long before = store.ReadCoins();
            ShopScreen screen = Open(store, Sample());
            ShopItem halo = screen.Catalog.Find("avatar-halo");
            screen.OpenItem(halo);
            Assert.That(screen.PurchasePanel.IsOpen, Is.True);
            Assert.That(screen.PurchasePanel.ExchangeButton.interactable, Is.True);
            Assert.That(Text(screen.PurchasePanel.ExchangeButton.gameObject, "Label"), Is.EqualTo("兑换"));
            Assert.That(Text(screen.gameObject, "Value", "AfterLine"), Is.EqualTo(ShopCopy.Coins(before - halo.Price)));

            screen.PurchasePanel.ExchangeButton.onClick.Invoke();
            Assert.That(screen.PurchasePanel.IsOpen, Is.False);
            Assert.That(store.ReadCoins(), Is.EqualTo(before - halo.Price));
            CoinPurchase purchase = store.ReadPurchases().Single();
            Assert.That((purchase.Id, purchase.Item, purchase.Amount), Is.EqualTo(("shop:avatar-halo", "avatar-halo", halo.Price)));
            Assert.That(screen.IsOwned(halo), Is.True);
            Assert.That(screen.View.FindTile("avatar-halo").IsOwned, Is.True);
            Assert.That(Text(screen.gameObject, "OwnedCount"), Is.EqualTo("已拥有 1 / 4"));

            // The balance counts down to what is left.
            Assert.That(Text(screen.gameObject, "Balance"), Is.EqualTo(ShopCopy.Coins(before)));
            _clock.Update(1d);
            Assert.That(Text(screen.gameObject, "Balance"), Is.EqualTo(ShopCopy.Coins(before - halo.Price)));
            Assert.That(Rows(screen), Is.EqualTo(1));
            Assert.That(Text(screen.gameObject, "Item"), Is.EqualTo("光环"));
            Assert.That(Text(screen.gameObject, "Amount"), Is.EqualTo("−30 金币"));
            Assert.That(Text(screen.gameObject, "StatValue0"), Is.EqualTo("30"));
            Assert.That(Text(screen.gameObject, "StatValue1"), Is.EqualTo("1"));

            // Owned, the card says so and spends nothing more.
            screen.OpenItem(halo);
            Assert.That(screen.PurchasePanel.ExchangeButton.interactable, Is.False);
            Assert.That(Text(screen.PurchasePanel.ExchangeButton.gameObject, "Label"), Is.EqualTo("已拥有"));
            Assert.That(Find(screen.gameObject, "AfterLine").activeSelf, Is.False);
            Assert.That(screen.Buy(halo), Is.True);
            Assert.That(store.ReadPurchases().Count, Is.EqualTo(1), "nothing more is spent");

            // A page opened again reads the same.
            screen.SetPresented(false, false);
            screen.SetPresented(true, false);
            Assert.That(screen.IsOwned(halo), Is.True);
            Assert.That(Text(screen.gameObject, "Balance"), Is.EqualTo(ShopCopy.Coins(before - halo.Price)));
        }

        /// <summary>
        /// A new purchase goes on top and the older rows move down with their own previews: before, each row
        /// was handed its neighbour's item and every preview was drawn again (R-E-g6).
        /// </summary>
        [Test]
        public void AnotherPurchaseMovesTheOlderRowsDownWithTheirPreviews()
        {
            PlayerProfileStore store = WithCoins(100);
            ShopScreen screen = Open(store, Sample());
            screen.Exchange(screen.Catalog.Find("avatar-halo"));
            _clock.Update(1d);
            Transform RowSaying(string title) => screen.GetComponentsInChildren<RectTransform>(false)
                .Where(rect => _rowName.IsMatch(rect.name))
                .Single(rect => rect.Find("Item").GetComponent<TextMeshProUGUI>().text == title);
            Transform halo = RowSaying("光环");
            Transform haloPreview = halo.Find("Glyph/Preview");
            Assert.That(((RectTransform)halo).anchoredPosition.y, Is.Zero);

            _clock.Update(1d);
            screen.Exchange(screen.Catalog.Find("avatar-wave"));
            _clock.Update(1d);
            Assert.That(Rows(screen), Is.EqualTo(2));
            Transform wave = RowSaying("声波");
            Assert.That(RowSaying("光环"), Is.SameAs(halo), "the row stays with its purchase");
            Assert.That(halo.Find("Glyph/Preview"), Is.SameAs(haloPreview));
            Assert.That(((RectTransform)wave).anchoredPosition.y, Is.Zero, "the newest purchase is on top");
            Assert.That(((RectTransform)halo).anchoredPosition.y, Is.LessThan(0f), "the older one moved down");
        }

        [Test]
        public void WhatTheBalanceDoesNotCoverCannotBeExchanged()
        {
            PlayerProfileStore store = WithCoins();
            long balance = store.ReadCoins();
            var catalog = new ShopCatalog(new[] { Avatar("avatar-halo", (int)balance + 25) });
            ShopScreen screen = Open(store, catalog);
            ShopItem halo = catalog.Find("avatar-halo");
            Assert.That(Text(screen.gameObject, "Price"), Is.EqualTo(ShopCopy.Price(halo.Price)));

            screen.OpenItem(halo);
            Assert.That(screen.PurchasePanel.ExchangeButton.interactable, Is.False);
            Assert.That(Text(screen.PurchasePanel.ExchangeButton.gameObject, "Label"), Is.EqualTo("金币不足"));
            Assert.That(Text(screen.gameObject, "Note"), Is.EqualTo("还差 25 金币"));
            Assert.That(Text(screen.gameObject, "Value", "AfterLine"), Is.EqualTo("−25"));

            Assert.That(screen.Buy(halo), Is.False);
            Assert.That(store.ReadPurchases(), Is.Empty);
            Assert.That(store.ReadCoins(), Is.EqualTo(balance));
        }

        [Test]
        public void SettingsRedeemsCreditAndTheRefreshButtonRecalculatesAndUpdatesTheWallet()
        {
            PlayerProfileStore store = WithCoins();
            store.SpendCoins("receipt", "节拍头像", 40);
            ShopScreen screen = Open(store, Sample());
            Assert.That(Rows(screen), Is.EqualTo(1));
            // Not on sale, the purchase keeps the text it was recorded with.
            Assert.That(Text(screen.gameObject, "Item"), Is.EqualTo("节拍头像"));
            Assert.That(Text(screen.gameObject, "Amount"), Is.EqualTo("−40 金币"));
            Assert.That(Find(screen.gameObject, "Plain").activeSelf, Is.True);
            Assert.That(Find(screen.gameObject, "Empty").activeSelf, Is.False);

            long before = screen.Balance;
            screen.OpenSettings();
            var panel = screen.GetComponentInChildren<LibrarySettingsPanel>();
            panel.SelectTab(LibrarySettingsPanel.SettingsTab.Developer);
            Find(panel.gameObject, "DebugCode").GetComponent<TMP_InputField>().text = "DEBUG-COINS";
            Find(panel.gameObject, "Redeem").GetComponent<Button>().onClick.Invoke();
            Assert.That(screen.Balance, Is.EqualTo(before + PlayerProfileStore.DEBUG_COIN_GRANT));
            panel.Hide();
            store.DeleteHistory(store.ReadHistory(0, 1).Records.Single());
            Assert.That(store.ReadPurchases().Count, Is.EqualTo(1));
            var bar = Find(screen.gameObject, "TopBar");
            var refresh = Find(bar, "Refresh").GetComponent<Button>();
            Assert.That(((RectTransform)refresh.transform).anchoredPosition.x,
                Is.LessThan(((RectTransform)Find(bar, "Settings").transform).anchoredPosition.x));
            refresh.onClick.Invoke();
            Assert.That(screen.Balance, Is.Zero);
            Assert.That(Rows(screen), Is.Zero);
            Assert.That(Text(screen.gameObject, "Balance"), Is.EqualTo("0"));
        }

        [Test]
        public void DeveloperLogsWorkWithoutTestModeAndClearTheSelectedCategoryAfterConfirmation()
        {
            var panel = LibrarySettingsPanel.Create(_canvas.transform, null);
            bool testMode = LiveTrace.Enabled;
            int previousLimit = LocalLogs.LineLimit;
            var dir = Directory.CreateDirectory(LocalLogs.DirectoryPath);
            string trace = Path.Combine(dir.FullName, "live-20261128-100001.log");
            File.WriteAllText(trace, "# Open Sekai Atlas live trace\n# song=Night Signal\n[TL][Judge] fixture\n");
            var saved = new List<string>();
            var save = LocalLogExport.Save;
            LocalLogExport.Save = archive =>
            {
                using (var zip = System.IO.Compression.ZipFile.OpenRead(archive))
                    saved.Add(Path.GetFileName(archive) + ":" + string.Join(",", zip.Entries.Select(entry => entry.Name)));
                return System.Threading.Tasks.Task.FromResult(true);
            };
            try
            {
                LiveTrace.Enabled = false;
                panel.Show();
                Find(panel.gameObject, "Tab-开发").GetComponent<Button>().onClick.Invoke();
                var modal = Find(panel.gameObject, "Page-Developer");
                Assert.That(modal.activeInHierarchy, Is.True);
                Assert.That(Find(modal, "Row-进阶追踪选项").activeSelf, Is.False);

                // Each round is listed with its song and when it was played, and exports on its own.
                var round = Find(modal, "Round-20261128-100001");
                Assert.That(Text(round, "Song"), Is.EqualTo("Night Signal"));
                Assert.That(Text(round, "Detail"), Does.StartWith("2026-11-28 10:00:01"));
                Find(round, "Export").GetComponent<Button>().onClick.Invoke();
                Assert.That(saved, Is.EqualTo(new[] { "OpenSekai-play-log-20261128-100001.zip:live-20261128-100001.log" }));
                Assert.That(Text(modal, "Status"), Is.EqualTo("已导出「Night Signal」的日志。"));
                // Edit mode has no log listener; the file the export reads is put there directly.
                File.WriteAllText(Path.Combine(dir.FullName, "system.log"), "a line for the system log");
                Find(modal, "Export", "Section-系统日志").GetComponent<Button>().onClick.Invoke();
                Assert.That(saved.Count, Is.EqualTo(2));
                Assert.That(saved[1], Does.StartWith("OpenSekai-system-log-").And.EndsWith(":system.log"));
                var system = Find(modal, "Section-系统日志");
                var field = Find(system, "Limit").GetComponent<TMP_InputField>();
                field.onEndEdit.Invoke("17");
                Assert.That(field.text, Is.EqualTo("17"));
                field.onEndEdit.Invoke("0");
                Assert.That(field.text, Is.EqualTo("17"));
                var play = Find(modal, "Section-游玩测试日志");
                var clear = Find(play, "Clear").GetComponent<Button>();
                clear.onClick.Invoke();
                Assert.That(File.Exists(trace), Is.True);
                Assert.That(Text(clear.gameObject, "Label"), Is.EqualTo("确认清空"));
                clear.onClick.Invoke();
                Assert.That(File.Exists(trace), Is.False);
                Assert.That(Text(play, "Size"), Is.EqualTo("0 B"));
                Assert.That(modal.GetComponentsInChildren<RectTransform>(true).Select(rect => rect.name), Has.None.StartsWith("Round-"));
                Assert.That(Find(modal, "Empty").activeSelf, Is.True);
                // Nothing to fold away: back leaves the card itself.
                panel.Back();
                Assert.That(panel.IsOpen, Is.False);
            }
            finally
            {
                LocalLogExport.Save = save;
                File.Delete(trace);
                LocalLogs.SetLineLimit(previousLimit);
                LiveTrace.Enabled = testMode;
                panel.SelectTab(default);
                panel.Hide();
            }
        }

        [Test]
        public void SettingsTabsShowOneModuleAtATimeAndReopenOnTheLastOne()
        {
            var panel = LibrarySettingsPanel.Create(_canvas.transform, null);
            string[] tabs = { "游玩", "判定", "画面", "声音", "语言", "开发" };
            string[] rows = { "Row-长条条身不透明度", "Row-音频延迟", "Row-帧率上限", "Row-音乐音量", "Row-跟随系统", "Row-测试模式" };
            try
            {
                panel.SelectTab(default);
                panel.Show();
                for (int i = 0; i < tabs.Length; i++)
                {
                    Find(panel.gameObject, "Tab-" + tabs[i]).GetComponent<Button>().onClick.Invoke();
                    Assert.That((int)panel.CurrentTab, Is.EqualTo(i));
                    for (int other = 0; other < rows.Length; other++)
                    {
                        var row = panel.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(rect => rect.name == rows[other]);
                        if (other > i) Assert.That(row, Is.Null, "unvisited settings tab " + tabs[other]);
                        else Assert.That(row.gameObject.activeInHierarchy, Is.EqualTo(other == i), tabs[i] + " / " + rows[other]);
                    }
                }

                var display = Find(panel.gameObject, "Page-Display");
                Assert.IsNotNull(Find(display, "Row-打歌时显示伙伴"));
                Assert.IsNotNull(Find(display, "CompanionSettings"));
                Assert.IsNotNull(Find(Find(panel.gameObject, "Page-Sound"), "Row-播放伙伴语音"));

                // Note speed sits under the audio latency; the other two offsets are only in the preview card.
                var timing = Find(panel.gameObject, "Page-Timing");
                string[] timingRows = timing.GetComponentsInChildren<RectTransform>(true)
                    .Where(rect => rect.name.StartsWith("Row-")).Select(rect => rect.name).ToArray();
                Assert.That(timingRows.Take(2), Is.EqualTo(new[] { "Row-音频延迟", "Row-音符流速" }));
                Assert.That(timingRows, Has.None.EqualTo("Row-画面延迟").And.None.EqualTo("Row-判定延迟"));

                panel.Hide();
                panel.Show();
                Assert.That(panel.CurrentTab, Is.EqualTo(LibrarySettingsPanel.SettingsTab.Developer));
                Assert.That(Find(panel.gameObject, "Section-游玩测试日志").activeInHierarchy, Is.True);
                Assert.That(Find(panel.gameObject, "Tabs").GetComponentsInChildren<Button>(true).Select(button => button.name),
                    Is.EqualTo(tabs.Select(tab => "Tab-" + tab)));

                Canvas.ForceUpdateCanvases();
                var developer = Find(panel.gameObject, "Page-Developer");
                Vector3 Position(string name) => developer.transform.InverseTransformPoint(Find(developer, name).transform.position);
                Vector3 testMode = Position("Row-测试模式");
                Vector3 systemLog = Position("Section-系统日志");
                Vector3 playLogs = Position("Section-游玩测试日志");
                Vector3 debugCode = Position("Row-调试码");
                Assert.That(testMode.y, Is.GreaterThan(systemLog.y));
                Assert.That(systemLog.y, Is.GreaterThan(playLogs.y));
                Assert.That(playLogs.y, Is.GreaterThan(debugCode.y));
                Assert.That(debugCode.x, Is.EqualTo(testMode.x).Within(0.01f));
                Assert.That(debugCode.x, Is.LessThan(Position("Rounds").x));

                // The resource pack part is reached from the home page only.
                Assert.That(panel.GetComponentsInChildren<RectTransform>(true).Select(rect => rect.name),
                    Has.None.Contains("音符皮肤"));
            }
            finally
            {
                panel.SelectTab(default);
                panel.Hide();
            }
        }

        [Test]
        public void TheHomeCardsGoodsPassBehindAndInFrontOfTheShop()
        {
            RectTransform root = LibraryUi.CreateRect("Art", _canvas.transform);
            var art = new HomeShopArt(root);
            try
            {
                Transform behind = Find(root.gameObject, "Behind").transform;
                Transform ahead = Find(root.gameObject, "Ahead").transform;
                Transform avatar = Find(root.gameObject, "Avatar").transform;
                var parents = new HashSet<Transform>();
                for (float time = 0f; time < 18f; time += 0.5f)
                {
                    art.Tick(time);
                    parents.Add(avatar.parent);
                    Assert.That(avatar.localScale.x, Is.InRange(0.69f, 1.03f));
                }

                Assert.That(parents, Is.EquivalentTo(new[] { behind, ahead }), "an orbit goes round the shop");
                Assert.That(Find(root.gameObject, "Store").transform.GetSiblingIndex(), Is.EqualTo(behind.GetSiblingIndex() + 1));
                Assert.That(Find(root.gameObject, "SignCoin").transform.IsChildOf(Find(root.gameObject, "Sign").transform), Is.True,
                    "the coin hangs on the shop's sign");
            }
            finally
            {
                art.Dispose();
            }
        }

        [Test]
        public void AnOwnedThemeIsPutOnAndTakenOffFromItsCard()
        {
            PlayerProfileStore store = WithCoins();
            var catalog = new ShopCatalog(new[]
            {
                new ShopItem("theme-amber", ShopCategory.Theme, "琥珀", null, 30, Color.white, themeId: Sekai.UiThemes.AMBER)
            });
            ShopScreen screen = Open(store, catalog);
            string saved = null;
            screen.ReadTheme = () => saved;
            screen.WriteTheme = id => saved = id;
            screen.Reload();
            var said = new List<string>();
            screen.ThemeChanged += said.Add;
            ShopItem amber = catalog.Find("theme-amber");
            try
            {
                Assert.That(screen.Buy(amber), Is.True);
                Assert.That(screen.IsInUse(amber), Is.False, "bought is not yet worn");
                Assert.That(UiThemeCatalog.CurrentId, Is.Null);

                screen.OpenItem(amber);
                Assert.That(Text(screen.PurchasePanel.ExchangeButton.gameObject, "Label"), Is.EqualTo("使用"));
                screen.PurchasePanel.ExchangeButton.onClick.Invoke();
                Assert.That(saved, Is.EqualTo(Sekai.UiThemes.AMBER));
                Assert.That(UiThemeCatalog.CurrentId, Is.EqualTo(Sekai.UiThemes.AMBER), "the look is applied before the pages are rebuilt");
                Assert.That(screen.IsInUse(amber), Is.True);
                Assert.That(said, Is.EqualTo(new[] { "正在使用「琥珀」" }), "the host is told to rebuild, with what to say afterwards");

                screen.ToggleUse(amber);
                Assert.That(saved, Is.Null);
                Assert.That(UiThemeCatalog.CurrentId, Is.Null);
                Assert.That(screen.IsInUse(amber), Is.False);
                Assert.That(said.Last(), Is.EqualTo(ShopCopy.ThemeBackToDefault));
            }
            finally
            {
                UiThemeCatalog.Apply(null);
            }
        }

        [Test]
        public void ASavedThemeThisVersionDoesNotSellIsTheDefaultLookAndRebuildsNothing()
        {
            ShopScreen screen = Open(WithCoins());
            screen.ReadTheme = () => "theme-from-a-newer-build";
            var said = new List<string>();
            screen.ThemeChanged += said.Add;
            UiThemeCatalog.Apply(null);
            screen.Reload();
            screen.Reload();
            Assert.That(screen.ThemeInUse, Is.Null);
            Assert.That(said, Is.Empty, "an unknown id is the default look already in use: no rebuild loop");
        }

        // ---------------------------------------------------------------- helpers

        private ShopScreen Open(PlayerProfileStore store, ShopCatalog catalog = null)
        {
            ShopScreen screen = ShopScreen.Create();
            _screens.Add(screen);
            screen.Store = store;
            if (catalog != null) screen.Catalog = catalog;
            screen.SetPresented(true, false);
            return screen;
        }

        /// <summary>A profile with Ranked FULL COMBOs on record (one, unless <paramref name="coins"/> takes more), and the coins they gave.</summary>
        private PlayerProfileStore WithCoins(long coins = 0)
        {
            var store = new PlayerProfileStore(Directory.CreateDirectory(Path.Combine(_root, "profile")).FullName);
            for (int i = 1; i == 1 || store.ReadCoins() < coins; i++)
            {
                Assert.That(i, Is.LessThan(500), "plays enough for " + coins + " coins");
                store.History.Submit(new CustomMusicScorePlayHistoryRecord
                {
                    SchemaVersion = 3, Ranked = true, RecordId = "fc-" + i, ScoreKey = "chart-" + i, PlayedAtUtc = _epoch.AddMinutes(i).ToString("O"),
                    EndReason = PlayResultKind.Completed, Life = 100, PlayLevel = 28, MaximumScore = 1000000, FormulaVersion = RankingRules.FORMULA_VERSION,
                    TotalScore = 1000000, TotalComboCount = 10, MaxCombo = 10, PerfectCount = 10, IsFullCombo = true
                }, null, out _);
            }

            Assert.That(store.ReadCoins(), Is.GreaterThan(30), "the sample play pays for the cheapest item");
            return store;
        }

        private static ShopCatalog Sample() => new ShopCatalog(new[]
        {
            Avatar("avatar-halo", 30, "光环"),
            new ShopItem("theme-dusk", ShopCategory.Theme, "黄昏", "暖色的界面", 60, HomeTheme.Colors.Rose,
                palette: new Color32[] { HomeTheme.Colors.Rose, HomeTheme.Colors.Gold, HomeTheme.Colors.Violet }),
            Avatar("avatar-wave", 45, "声波"),
            new ShopItem("background-aurora", ShopCategory.Background, "极光", "轨道后的极光", 80, HomeTheme.Colors.Periwinkle)
        });

        private static ShopItem Avatar(string id, int price, string title = null) =>
            new ShopItem(id, ShopCategory.Avatar, title ?? id, null, price, HomeTheme.Colors.Violet, avatarId: "halo");

        private static int Tiles(ShopScreen screen) =>
            screen.GetComponentsInChildren<RectTransform>(false).Count(rect => _tileName.IsMatch(rect.name));

        private static int Rows(ShopScreen screen) =>
            screen.GetComponentsInChildren<RectTransform>(false).Count(rect => _rowName.IsMatch(rect.name));

        private static string[] Shelves(ShopScreen screen) =>
            screen.GetComponentsInChildren<RectTransform>(false).Where(rect => rect.name.StartsWith("Shelf") && rect.name != "Shelves" &&
                rect.name != "ShelfTitle").Select(rect => rect.name).ToArray();

        private static GameObject Find(GameObject root, string name) =>
            root.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == name).gameObject;

        /// <summary>The object <paramref name="name"/> under the object <paramref name="parent"/>.</summary>
        private static GameObject Find(GameObject root, string name, string parent) => Find(Find(root, parent), name);

        private static string Text(GameObject root, string name) =>
            root.GetComponentsInChildren<TextMeshProUGUI>(true).Single(label => label.name == name).text;

        /// <summary>The label <paramref name="name"/> under the object <paramref name="parent"/>.</summary>
        private static string Text(GameObject root, string name, string parent) =>
            Find(root, parent).GetComponentsInChildren<TextMeshProUGUI>(true).Single(label => label.name == name).text;
    }
}
