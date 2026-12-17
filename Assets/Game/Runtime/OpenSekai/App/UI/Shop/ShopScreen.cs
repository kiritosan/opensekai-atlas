using System;
using System.Collections.Generic;
using System.IO;
using LitMotion;
using OpenSekai.App.Library;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.Shared.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The 商店 part: the coin balance and what it has been spent on on the left, the goods on sale
    /// on the right, by kind (头像, 主题, 动态背景). The balance and the purchases come from
    /// <see cref="PlayerProfileStore.ReadCoins"/> and <see cref="PlayerProfileStore.ReadPurchases"/>
    /// on the main thread each time the part opens; an item is owned once a purchase records it.
    /// Tapping an item opens its exchange card. Like the other parts it builds its own camera and
    /// canvas in the Library scene.
    /// </summary>
    public sealed class ShopScreen : HomePageScreen
    {
        private readonly List<CoinPurchase> _purchases = new List<CoinPurchase>();
        private readonly Dictionary<string, CoinPurchase> _owned = new Dictionary<string, CoinPurchase>(StringComparer.Ordinal);
        private PlayerProfileStore _store;
        private ShopCatalog _catalog;
        private Camera _camera;
        private GameObject _canvasRoot;
        private bool _tilesPrepared;
        /// <summary>What <see cref="BindAhead"/> has drawn: 0 nothing, 1 the wallet, 2 the goods too (or gave up).</summary>
        private int _boundAhead;
        private GraphicRaycaster _raycaster;
        private Image _curtain;
        private MotionHandle _curtainMotion;
        private LibrarySettingsPanel _settings;
        private ShopPurchasePanel _purchase;
        private UiToast _toast;
        private bool _presented;

        /// <summary>The back button (and back with nothing open): leave the part.</summary>
        internal event Action BackRequested;

        internal bool IsPresented => _presented;

        /// <summary>The store the page reads and spends from; the local profile unless a tool swapped in another.</summary>
        internal PlayerProfileStore Store
        {
            get => _store ?? PlayerProfileStore.Local;
            set => _store = value;
        }

        /// <summary>What is on sale; the game's own list unless a tool swapped in another.</summary>
        internal ShopCatalog Catalog
        {
            get => _catalog ?? ShopCatalog.Listed;
            set => _catalog = value;
        }

        internal ShopView View { get; private set; }

        internal RectTransform ModalLayer { get; private set; }

        internal ShopPurchasePanel PurchasePanel => _purchase;

        /// <summary>Coins to spend; below zero when deleted plays took back coins already spent. 0 when they could not be read.</summary>
        internal long Balance { get; private set; }

        /// <summary>Every purchase on record, latest first.</summary>
        internal IReadOnlyList<CoinPurchase> Purchases => _purchases;

        /// <summary>Coins spent in all, over every purchase on record.</summary>
        internal long Spent { get; private set; }

        internal ShopCategory Filter { get; private set; }

        /// <summary>Why the coins could not be read; null when they were.</summary>
        internal string LoadError { get; private set; }

        internal static ShopScreen Create(bool deferBuild = false)
        {
            var host = new GameObject("ShopScreen");
            ShopScreen screen = host.AddComponent<ShopScreen>();
            screen.BeginLayout(screen.Build(), deferBuild);
            return screen;
        }

        // ---------------------------------------------------------------- presentation

        internal override void SetPresented(bool presented, bool animate)
        {
            FinishBuild();
            _presented = presented;
            _curtainMotion.TryCancel();
            _curtainMotion = default;
            _curtain.gameObject.SetActive(false);
            _camera.enabled = presented;
            _raycaster.enabled = presented;
            if (!presented)
            {
                _settings?.Hide();
                _purchase.Close();
                _toast.Hide();
                using (FrameSpans.Measure("shop.stop")) View.Stop();
            }

            // The camera, not the canvas: once shown or drawn ahead the canvas stays on (12.1).
            ShowCanvas(presented);
            if (!presented) return;
            // An animated opening binds the goods over the next frames in PlayEnter; binding them all here
            // first made that split pointless (R-E-g2).
            Reload(false, bindGoods: !animate);
            if (!animate)
            {
                View.SkipEnter();
                return;
            }

            _curtain.gameObject.SetActive(true);
            _curtain.transform.SetAsLastSibling();
            _curtainMotion = LMotion.Create(1f, 0f, LibraryTheme.Motion.SLOW)
                .WithEase(LibraryTheme.Motion.FADE_EASE)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() => _curtain.gameObject.SetActive(false))
                .Bind(alpha => _curtain.color = WithAlpha(LibraryTheme.Colors.Ground, alpha));
            using (FrameSpans.Measure("shop.enter")) View.PlayEnter();
        }

        internal void PlayExit(Action onCovered)
        {
            if (!_presented)
            {
                onCovered?.Invoke();
                return;
            }

            _curtainMotion.TryCancel();
            _curtain.gameObject.SetActive(true);
            _curtain.transform.SetAsLastSibling();
            _curtain.raycastTarget = true;
            _curtainMotion = LMotion.Create(0f, 1f, LibraryTheme.Motion.STANDARD)
                .WithEase(LibraryTheme.Motion.EXIT_EASE)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() =>
                {
                    _curtainMotion = default;
                    onCovered?.Invoke();
                })
                .Bind(alpha => _curtain.color = WithAlpha(LibraryTheme.Colors.Ground, alpha));
        }

        /// <summary>The Android back key: closes the exchange card or the settings when they are open. False with nothing open.</summary>
        internal bool TryHandleBack()
        {
            if (_curtainMotion.IsActive()) return true;
            if (_purchase.IsOpen)
            {
                _purchase.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }

            if (_settings != null && _settings.IsOpen)
            {
                _settings.Back();
                return true;
            }

            return false;
        }

        internal void Back() => BackRequested?.Invoke();

        internal void OpenSettings()
        {
            if (_settings == null) _settings = LibrarySettingsPanel.Create(ModalLayer, null, Store, Reload);
            _settings.transform.SetAsLastSibling();
            _settings.Show();
        }

        // ---------------------------------------------------------------- data

        internal void Reload() => Reload(false);

        internal void RefreshCoins() => Reload(true);

        private void Reload(bool recalculate, bool bindGoods = true)
        {
            FrameSpans.Scope reading = FrameSpans.Measure("shop.read");
            try
            {
                ReadWallet(recalculate);
                LoadError = null;
                StageInUse = (ReadStage ?? ReadSavedStage)();
                ThemeInUse = ReadThemeInUse();
                if (recalculate) _toast.Show(L.T("金币已重新计算"));
            }
            // Only what reading the files can throw: a fault anywhere else was reported as unreadable coins
            // and shut the shop to purchases (X-E6).
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is InvalidDataException || exception is FormatException || exception is OverflowException
                || exception is Newtonsoft.Json.JsonException || exception is InvalidOperationException)
            {
                Debug.LogWarning("[Shop] Could not read the coins: " + exception);
                ClearWallet();
                LoadError = ShopCopy.LoadError(exception);
            }

            reading.Dispose();
            // Coins taken back can take the theme with them; the page that hosts this one redraws itself then.
            if (LoadError == null && ThemeChanged != null && !UiThemeCatalog.IsPinned
                && !string.Equals(ThemeInUse, UiThemeCatalog.CurrentId, StringComparison.Ordinal))
            {
                UiThemeCatalog.Apply(ThemeInUse);
                ThemeChanged.Invoke(null);
            }
            using (FrameSpans.Measure("shop.bind"))
            {
                if (bindGoods) View.Bind();
                else View.BindHeader();
            }
        }

        /// <summary>Shows only the goods of <paramref name="category"/>; <see cref="ShopCategory.All"/> shows every one.</summary>
        private void Update() => View?.ContinueBinding();

        internal void SetFilter(ShopCategory category)
        {
            if (category == Filter) return;
            Filter = category;
            UiSound.Play(UiCue.Select);
            using (FrameSpans.Measure("shop.filter")) View.BindGoods(true);
        }

        /// <summary>The goods the current filter lets through, in shelf order.</summary>
        internal IReadOnlyList<ShopItem> Filtered() => Catalog.In(Filter);

        internal bool IsOwned(ShopItem item) => item != null && _owned.ContainsKey(item.Id);

        /// <summary>
        /// Reads and writes the stage that plays behind the lane, as its <see cref="Sekai.LiveStages"/> id (null: the
        /// default one). The live settings unless a tool swapped in its own, so its pictures leave them alone.
        /// </summary>
        internal Func<string> ReadStage { get; set; }

        internal Action<string> WriteStage { get; set; }

        private static string ReadSavedStage() => OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Load().LiveBackgroundId;

        private static void SaveStage(string id)
        {
            Sekai.LiveSettingData settings = OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Load();
            string previous = settings.LiveBackgroundId;
            settings.LiveBackgroundId = id;
            if (OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Save(settings)) return;
            // Save keeps what it was given in memory even when the disk refused it (R-E-g1).
            settings.LiveBackgroundId = previous;
            throw new IOException("The live settings could not be written.");
        }

        /// <summary>The stage in use when the wallet was last read; null for the default one.</summary>
        internal string StageInUse { get; private set; }

        /// <summary>
        /// Reads and writes the interface theme, as its <see cref="Sekai.UiThemes"/> id (null: the default look).
        /// The live settings unless a tool swapped in its own.
        /// </summary>
        internal Func<string> ReadTheme { get; set; }

        internal Action<string> WriteTheme { get; set; }

        private static string ReadSavedTheme() => OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Load().UiThemeId;

        // An id this version does not sell (left by a newer build, or edited in) is the default look, as
        // UiThemeCatalog applies it; compared raw it never matched CurrentId and rebuilt the home screen
        // on every reload (R-I6).
        private string ReadThemeInUse()
        {
            string id = (ReadTheme ?? ReadSavedTheme)();
            return Sekai.UiThemes.Find(id) == null ? null : id;
        }

        private static void SaveTheme(string id)
        {
            Sekai.LiveSettingData settings = OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Load();
            string previous = settings.UiThemeId;
            settings.UiThemeId = id;
            if (OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Save(settings)) return;
            settings.UiThemeId = previous;
            throw new IOException("The live settings could not be written.");
        }

        /// <summary>The theme in use when the wallet was last read; null for the default look.</summary>
        internal string ThemeInUse { get; private set; }

        /// <summary>
        /// Raised after the theme in use changed and <see cref="UiThemeCatalog"/> has it applied. Every page
        /// built before that still wears the old look, this one included, so the listener rebuilds them; the
        /// argument is what to tell the player once the shop is back, or null.
        /// </summary>
        internal event Action<string> ThemeChanged;

        /// <summary>True for the goods that are put to use from their exchange card: backgrounds and themes.</summary>
        internal static bool CanUse(ShopItem item) => item != null && (item.StageId != null || item.ThemeId != null);

        /// <summary>True for a background or a theme that is owned and is the one in use.</summary>
        internal bool IsInUse(ShopItem item)
        {
            if (!CanUse(item) || !IsOwned(item)) return false;
            return item.ThemeId != null
                ? string.Equals(item.ThemeId, ThemeInUse, StringComparison.Ordinal)
                : string.Equals(item.StageId, StageInUse, StringComparison.Ordinal);
        }

        /// <summary>
        /// The exchange card's 使用 on an owned background: puts it behind the lane, or takes it down again when it
        /// is already there. The card and the shelf are redrawn.
        /// </summary>
        internal void ToggleUse(ShopItem item)
        {
            if (!CanUse(item) || !IsOwned(item)) return;
            if (item.ThemeId != null)
            {
                ToggleTheme(item);
                return;
            }

            string next = IsInUse(item) ? null : item.StageId;
            try
            {
                (WriteStage ?? SaveStage)(next);
                StageInUse = next;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Shop] Could not save the stage: " + exception.Message);
                UiSound.Play(UiCue.Error);
                _toast.Show(ShopCopy.StageNotSaved);
                return;
            }

            UiSound.Play(next != null ? UiCue.Success : UiCue.Select);
            _toast.Show(next != null ? ShopCopy.NowUsing(item) : ShopCopy.BackToDefault);
            View.BindGoods(false, keepScroll: true);
            if (_purchase.IsOpen) _purchase.Bind(item);
        }

        /// <summary>
        /// Puts an owned theme on the interface, or takes it off again when it is the one on. With a listener on
        /// <see cref="ThemeChanged"/> the pages are rebuilt in the new look; without one (a tool showing the
        /// shop alone) the choice is saved and this page says so.
        /// </summary>
        private void ToggleTheme(ShopItem item)
        {
            string next = IsInUse(item) ? null : item.ThemeId;
            try
            {
                (WriteTheme ?? SaveTheme)(next);
                ThemeInUse = next;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Shop] Could not save the theme: " + exception.Message);
                UiSound.Play(UiCue.Error);
                _toast.Show(ShopCopy.StageNotSaved);
                return;
            }

            UiSound.Play(next != null ? UiCue.Success : UiCue.Select);
            string message = next != null ? ShopCopy.NowUsing(item) : ShopCopy.ThemeBackToDefault;
            UiThemeCatalog.Apply(next);
            if (ThemeChanged != null)
            {
                ThemeChanged.Invoke(message);
                return;
            }

            _toast.Show(message);
            View.BindGoods(false, keepScroll: true);
            if (_purchase.IsOpen) _purchase.Bind(item);
        }

        /// <summary>Says <paramref name="message"/> on the page's toast.</summary>
        internal void Say(string message)
        {
            if (!string.IsNullOrEmpty(message)) _toast.Show(message);
        }

        /// <summary>The purchase that bought <paramref name="item"/>; null while it is not owned.</summary>
        internal CoinPurchase PurchaseOf(ShopItem item) => item != null && _owned.TryGetValue(item.Id, out CoinPurchase purchase) ? purchase : null;

        /// <summary>How many of the goods on sale are owned.</summary>
        internal int OwnedCount(IReadOnlyList<ShopItem> items)
        {
            int count = 0;
            foreach (ShopItem item in items)
            {
                if (IsOwned(item)) count++;
            }

            return count;
        }

        /// <summary>What a purchase bought, as the shelf names it; the record's own text for anything no longer on sale.</summary>
        internal string Describe(CoinPurchase purchase, out ShopItem item)
        {
            item = Catalog.Find(purchase.Item);
            return item != null ? item.Title : purchase.Item;
        }

        /// <summary>Opens the exchange card of <paramref name="item"/>.</summary>
        internal void OpenItem(ShopItem item)
        {
            if (item == null) return;
            _purchase.Open(item);
        }

        /// <summary>
        /// Spends the coins on <paramref name="item"/> and reads the wallet again. False when it could
        /// not be bought, which the page says; nothing has changed then. Buying what is already owned
        /// is true and spends nothing.
        /// </summary>
        internal bool Buy(ShopItem item)
        {
            if (item == null || LoadError != null) return false;
            if (IsOwned(item)) return true;
            if (Balance < item.Price)
            {
                UiSound.Play(UiCue.Blocked);
                _toast.Show(ShopCopy.Short(item.Price - Balance));
                return false;
            }

            try
            {
                // False: the same purchase is already on record (a retry after a crash); it is owned all the same.
                Store.SpendCoins(ShopCopy.TransactionId(item), item.Id, item.Price);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException ||
                exception is InvalidOperationException || exception is InvalidDataException)
            {
                Debug.LogWarning("[Shop] Could not buy " + item.Id + ": " + exception.Message);
                bool insufficient = false;
                try
                {
                    ReadWallet();
                    insufficient = Balance < item.Price;
                }
                catch (Exception reread)
                {
                    Debug.LogWarning("[Shop] Could not read the coins again: " + reread.Message);
                }

                UiSound.Play(UiCue.Error);
                _toast.Show(ShopCopy.BuyError(exception, insufficient));
                View.Bind();
                return false;
            }

            try
            {
                ReadWallet();
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException ||
                exception is InvalidOperationException || exception is InvalidDataException)
            {
                // The purchase is on record; only reading the wallet back failed. Saying it was not saved
                // was the opposite of the truth (X-E5).
                Debug.LogWarning("[Shop] Bought " + item.Id + " but could not read the coins again: " + exception.Message);
                ClearWallet();
                LoadError = ShopCopy.LoadError(exception);
                UiSound.Play(UiCue.Error);
                _toast.Show(ShopCopy.BoughtNotShown);
                View.Bind();
                return false;
            }

            return true;
        }

        /// <summary>
        /// The exchange card's 兑换: buys <paramref name="item"/>, closes the card and plays the
        /// purchase on the page. When it could not be bought the card stays open, redrawn as the
        /// wallet stands.
        /// </summary>
        internal void Exchange(ShopItem item)
        {
            if (item == null) return;
            if (IsOwned(item))
            {
                _purchase.Close();
                return;
            }

            long before = Balance;
            if (!Buy(item))
            {
                if (_purchase.IsOpen) _purchase.Bind(item);
                return;
            }

            _purchase.Close();
            UiSound.Play(UiCue.Success);
            View.Bought(item, before);
            Announce(item);
        }

        /// <summary>Says what was just bought.</summary>
        internal void Announce(ShopItem item) => _toast.Show(ShopCopy.Bought(item), 2.6f);

        private void ReadWallet(bool recalculate = false)
        {
            IReadOnlyList<CoinPurchase> purchases = Store.ReadPurchases(out long balance, recalculate);
            ClearWallet();
            Balance = balance;
            _purchases.AddRange(purchases);
            foreach (CoinPurchase purchase in _purchases)
            {
                Spent += purchase.Amount;
                // Latest first: the earliest purchase of an item is the one that bought it.
                _owned[purchase.Item] = purchase;
            }
        }

        private void ClearWallet()
        {
            Balance = 0;
            Spent = 0;
            _purchases.Clear();
            _owned.Clear();
        }

        // ---------------------------------------------------------------- building

        internal override LibraryShapes.RoundPreload ShapesForEntry()
        {
            var shapes = new LibraryShapes.RoundPreload();
            ShopCoin.PrepareShapes(shapes, ShopView.COIN);
            return shapes;
        }

        internal override bool PrepareContent(Vector2 canvasSize, double deadline)
        {
            if (!base.PrepareContent(canvasSize, deadline)) return false;
            // Every tile ahead, whatever shelf is chosen: left on another shelf, the page built none, and
            // going back to 全部 made 20 and more tiles with their previews in the tap's frame (X-E4).
            if (!_tilesPrepared)
            {
                do
                {
                    if (!View.PrepareNextTile(Catalog.Items)) continue;
                    _tilesPrepared = true;
                    return false;
                } while (Time.realtimeSinceStartupAsDouble < deadline);
                return false;
            }

            return BindAhead();
        }

        /// <summary>
        /// Draws the wallet and then the goods once while the page is still hidden, a step each, so
        /// that opening it finds them as they are and has little left to lay out. It leaves the theme
        /// alone: taking one back is for the moment the page is opened. True once both are drawn.
        /// </summary>
        private bool BindAhead()
        {
            switch (_boundAhead)
            {
                case 0:
                    _boundAhead = 1;
                    try
                    {
                        ReadWallet();
                        LoadError = null;
                        StageInUse = (ReadStage ?? ReadSavedStage)();
                        ThemeInUse = ReadThemeInUse();
                    }
                    catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                        || exception is InvalidDataException || exception is FormatException
                        || exception is Newtonsoft.Json.JsonException || exception is InvalidOperationException)
                    {
                        // Opening the page reads the same files and is where a failure is reported. A damaged
                        // save must not throw into the home page's Update (R-E-g4).
                        ClearWallet();
                        _boundAhead = 2;
                        return true;
                    }

                    using (FrameSpans.Measure("shop.bindWallet")) View.BindHeader();
                    return false;
                case 1:
                    _boundAhead = 2;
                    using (FrameSpans.Measure("shop.bindGoods")) View.BindGoods(false);
                    return true;
                default:
                    return true;
            }
        }

        private IEnumerator<object> Build()
        {
            _camera = CreateCamera();
            _camera.enabled = false;
            _camera.transform.SetParent(transform, false);
            _canvasRoot = new GameObject("ShopCanvas", typeof(RectTransform));
            _canvasRoot.SetActive(false);
            _canvasRoot.transform.SetParent(transform, false);
            Canvas canvas = _canvasRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = _camera;
            canvas.planeDistance = 1f;
            canvas.sortingOrder = 10;
            CanvasScaler scaler = _canvasRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            _raycaster = _canvasRoot.AddComponent<GraphicRaycaster>();
            _raycaster.enabled = false;
            // Set up while inactive, so the scaler's OnEnable sees its settings and sizes the canvas now;
            // then active with the canvas off, so each piece pays for its first layout in the build step
            // that makes it and showing the page only switches the canvas on.
            _canvasRoot.SetActive(true);
            canvas.enabled = false;
            PageCanvas = canvas;

            var root = (RectTransform)_canvasRoot.transform;
            Image background = LibraryUi.CreateImage("Background", root, LibraryTheme.Colors.Ground);
            LibraryUi.Stretch(background.rectTransform);
            // The coins' gold behind the wallet; the goods' colors, violet and rose, on the far side.
            AddGlow(root, "GlowGold", HomeTheme.Colors.Gold, 0.14f, new Vector2(0f, 1f), new Vector2(340f, -280f), 1600f);
            AddGlow(root, "GlowViolet", HomeTheme.Colors.Violet, 0.1f, new Vector2(1f, 0f), new Vector2(-300f, 140f), 1600f);
            AddGlow(root, "GlowRose", HomeTheme.Colors.Rose, 0.06f, new Vector2(0.7f, 1f), new Vector2(0f, 60f), 1100f);

            yield return null;
            View = new ShopView(root, this);
            foreach (var step in View.Build()) yield return step;
            ModalLayer = LibraryUi.CreateRect("Modals", root);
            LibraryUi.Stretch(ModalLayer);
            yield return null;
            _purchase = new ShopPurchasePanel(ModalLayer, this);
            _toast = new UiToast(root, 48f, HomeTheme.Colors.Gold);

            _curtain = LibraryUi.CreateImage("Curtain", root, LibraryTheme.Colors.Ground);
            LibraryUi.Stretch(_curtain.rectTransform);
            _curtain.raycastTarget = true;
            _curtain.gameObject.SetActive(false);
        }

        private static void AddGlow(RectTransform root, string name, Color32 tint, float alpha, Vector2 anchor, Vector2 position, float size)
        {
            Image glow = LibraryUi.CreateImage(name, root, new Color(tint.r / 255f, tint.g / 255f, tint.b / 255f, alpha));
            glow.sprite = LibraryShapes.Glow();
            glow.raycastTarget = false;
            LibraryWidgets.Place(glow.rectTransform, anchor, new Vector2(0.5f, 0.5f), position, new Vector2(size, size));
        }

        private static Color WithAlpha(Color32 color, float alpha)
        {
            Color value = color;
            value.a = alpha;
            return value;
        }

        private static Camera CreateCamera()
        {
            var cameraObject = new GameObject("ShopScreenCamera", typeof(Camera));
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = LibraryTheme.Colors.Ground;
            camera.cullingMask = ~0;
            camera.depth = 107f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            return camera;
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            _curtainMotion.TryCancel();
            _purchase?.Dispose();
            _toast?.Dispose();
            View?.Dispose();
            // The camera is a child of this object and goes with it.
        }
    }
}
