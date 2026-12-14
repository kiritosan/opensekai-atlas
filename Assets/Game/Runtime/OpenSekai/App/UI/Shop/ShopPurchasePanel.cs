using OpenSekai.Shared.Diagnostics;
using System;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 兑换: one item large, what it is, and the coins: its price, the balance and what is left after
    /// it. 兑换 spends them; when the balance falls short or the item is already owned, the button
    /// says so instead and cannot be pressed. A background's card is wider: its picture has the screen's
    /// shape, and once the card is up the stage plays there as a live shows it, with no notes
    /// (<see cref="ShopStageDemo"/>). Until it runs, and where it cannot, the drawn picture stays.
    /// </summary>
    internal sealed class ShopPurchasePanel : IDisposable
    {
        private const float WIDTH = 980f;
        private const float HEIGHT = 620f;
        private const float PICTURE = 360f;

        /// <summary>How narrow and how wide a background's picture gets, whatever the screen's shape.</summary>
        private const float STAGE_MIN_WIDTH = 480f;
        private const float STAGE_MAX_WIDTH = 800f;
        private const float COLUMN_GAP = 40f;
        private const float LINE_HEIGHT = 60f;
        private const float BUTTON_WIDTH = 260f;
        private const float CANCEL_WIDTH = 200f;

        private readonly ShopScreen _screen;
        private readonly RectTransform _root;
        private readonly LibraryModal _modal;
        private readonly RectTransform _picture;
        private readonly ShopPreview _preview;
        private readonly ShopStageDemo _demo;
        private readonly RectTransform _live;
        private readonly RawImage _liveImage;
        private readonly AspectRatioFitter _liveFitter;
        private readonly TextMeshProUGUI _description;
        private readonly Line _price;
        private readonly Line _balance;
        private readonly Line _after;
        private readonly RectTransform _ledger;
        private readonly RectTransform _priceCoin;
        private readonly TextMeshProUGUI _note;
        private readonly Button _exchange;
        private readonly Button _cancel;
        private ShopItem _item;
        private float _pictureWidth = PICTURE;

        internal ShopPurchasePanel(RectTransform layer, ShopScreen screen)
        {
            _screen = screen;
            _root = LibraryUi.CreateRect("ShopPurchase", layer);
            LibraryUi.Stretch(_root);
            _modal = new LibraryModal(_root, new Vector2(WIDTH, HEIGHT), string.Empty, Close, withSubtitle: true);
            RectTransform body = _modal.Body;
            Vector2 topLeft = new Vector2(0f, 1f);

            _picture = LibraryUi.CreateRect("Picture", body);
            _preview = new ShopPreview(_picture, "Preview", PICTURE, LibraryTheme.Radius.PANEL);

            // A background playing, over its drawn picture: the live keeps the screen's shape inside the frame.
            Image live = LibraryWidgets.Panel("Live", _picture, LibraryTheme.Radius.PANEL, new Color32(8, 10, 16, 255));
            _live = live.rectTransform;
            LibraryUi.Stretch(_live);
            live.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            _liveImage = new GameObject("Screen", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            _liveImage.transform.SetParent(_live, false);
            LibraryUi.Stretch(_liveImage.rectTransform);
            _liveImage.raycastTarget = false;
            _liveFitter = _liveImage.gameObject.AddComponent<AspectRatioFitter>();
            _liveFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            _liveFitter.aspectRatio = ShopStageDemo.Aspect;
            RectTransform chip = ServerWidgets.Chip(_live, ShopCopy.LivePreview, LibraryIcon.Play, LibraryTheme.Colors.Shade(150),
                LibraryTheme.Colors.TextPrimary, out float chipWidth, 36f);
            // Bottom left: the live's own score and life sit along the top.
            LibraryWidgets.Place(chip, Vector2.zero, Vector2.zero, new Vector2(14f, 14f), new Vector2(chipWidth, 36f));
            _live.gameObject.SetActive(false);
            _demo = new ShopStageDemo(screen.transform);
            _demo.Changed += RefreshLive;

            Image frame = LibraryWidgets.Shape("Outline", _picture, LibraryShapes.Ring(LibraryTheme.Radius.PANEL, 1f), LibraryTheme.Colors.Hairline);
            LibraryUi.Stretch(frame.rectTransform);

            _description = PackWidgets.Paragraph(body, "Description", string.Empty, 20f, LibraryTheme.Colors.TextSecondary);
            Arrange(PICTURE);

            _ledger = LibraryWidgets.Panel("Ledger", body, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control).rectTransform;
            PlaceLedger(3);
            _price = new Line(_ledger, "PriceLine", L.T("价格"), 0);
            _balance = new Line(_ledger, "BalanceLine", ShopCopy.Balance, 1);
            _after = new Line(_ledger, "AfterLine", L.T("兑换后余额"), 2);
            _priceCoin = LibraryWidgets.CoinIcon(_price.Root, 26f);

            float height = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            _note = LibraryWidgets.Label("Note", body, string.Empty, 19f, LibraryTheme.Colors.TextMuted);
            _note.richText = false;
            // Under the picture, level with the buttons.
            LibraryWidgets.BottomStrip(_note.rectTransform, 4f, BUTTON_WIDTH + CANCEL_WIDTH + 40f, 0f, height);
            _exchange = ServerWidgets.LabelledButton(body, "Exchange", ShopCopy.Exchange, LibraryIcon.Check, OnExchange, BUTTON_WIDTH, height,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None);
            LibraryWidgets.Place((RectTransform)_exchange.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(BUTTON_WIDTH, height));
            _cancel = LibraryWidgets.PillButton("Cancel", body, L.T("取消"), Close, CANCEL_WIDTH, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Close);
            LibraryWidgets.Outline((Image)_cancel.targetGraphic, height * 0.5f);
            LibraryWidgets.Place((RectTransform)_cancel.transform, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-(BUTTON_WIDTH + 16f), 0f), new Vector2(CANCEL_WIDTH, height));
            _root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <summary>The item on show; null while closed.</summary>
        internal ShopItem Item => IsOpen ? _item : null;

        internal Button ExchangeButton => _exchange;

        /// <summary>The background playing on the card, when it shows one.</summary>
        internal ShopStageDemo StageDemo => _demo;

        internal void Open(ShopItem item)
        {
            using (FrameSpans.Measure("purchase.bind")) Bind(item);
            _modal.Open();
            using (FrameSpans.Measure("purchase.demo")) _demo.Show(item.StageId);
        }

        /// <summary>Redraws the card for <paramref name="item"/> as the wallet stands now.</summary>
        internal void Bind(ShopItem item)
        {
            _item = item;
            bool owned = _screen.IsOwned(item);
            long balance = _screen.Balance;
            long after = balance - item.Price;
            bool affordable = after >= 0;
            _modal.Title.text = item.Title;
            string usage = ShopCopy.Usage(item.Category, owned);
            _modal.Subtitle.text = usage == null ? ShopCopy.Name(item.Category) : ShopCopy.Name(item.Category) + "  ·  " + usage;
            Arrange(item.StageId != null ? StageWidth() : PICTURE);
            _preview.Bind(item);
            RefreshLive();
            _description.text = string.IsNullOrEmpty(item.Description) ? ShopCopy.Pitch(item.Category) : item.Description;

            string price = ShopCopy.Price(item.Price);
            _price.Bind(price, HomeTheme.Colors.Gold);
            float priceWidth = Mathf.Ceil(_price.Value.GetPreferredValues(price).x);
            LibraryWidgets.Place(_priceCoin, new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-24f - priceWidth - 8f - 13f, 0f),
                new Vector2(26f, 26f));
            _balance.Root.gameObject.SetActive(!owned);
            _after.Root.gameObject.SetActive(!owned);
            _balance.Bind(ShopCopy.Coins(balance), balance < 0 ? LibraryTheme.Colors.Danger : LibraryTheme.Colors.TextPrimary);
            _after.Bind(ShopCopy.Coins(after), affordable ? LibraryTheme.Colors.TextPrimary : LibraryTheme.Colors.Danger);
            // Owned, only the price is left to say.
            PlaceLedger(owned ? 1 : 3);
            _price.SetDivider(!owned);

            BindNote(owned, affordable, after);
            if (owned && ShopScreen.CanUse(item))
            {
                // An owned background or theme is put to use from here, and taken down again.
                bool inUse = _screen.IsInUse(item);
                if (inUse) ServerWidgets.SetLabelledButton(_exchange, ShopCopy.StopUsing, null, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary);
                else ServerWidgets.SetLabelledButton(_exchange, ShopCopy.Use, LibraryIcon.Check, LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent);
                _exchange.interactable = true;
            }
            else if (owned)
            {
                ServerWidgets.SetLabelledButton(_exchange, ShopCopy.Owned, LibraryIcon.Check, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextSecondary);
                _exchange.interactable = false;
            }
            else if (!affordable)
            {
                ServerWidgets.SetLabelledButton(_exchange, ShopCopy.NotEnough, null, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextSecondary);
                _exchange.interactable = false;
            }
            else
            {
                ServerWidgets.SetLabelledButton(_exchange, ShopCopy.Exchange, LibraryIcon.Check, LibraryTheme.Colors.TextPrimary,
                    LibraryTheme.Colors.TextOnAccent);
                _exchange.interactable = true;
            }

            _cancel.GetComponentInChildren<TextMeshProUGUI>().text = owned ? L.T("关闭") : L.T("取消");
        }

        internal void Close()
        {
            using (FrameSpans.Measure("purchase.demoStop")) _demo.Stop();
            using (FrameSpans.Measure("purchase.live")) RefreshLive();
            using (FrameSpans.Measure("purchase.close")) _modal.Close();
        }

        public void Dispose()
        {
            _demo.Changed -= RefreshLive;
            _demo.Dispose();
            _modal.Dispose();
        }

        /// <summary>A background's picture is as wide as the live at the picture's height, within limits.</summary>
        private static float StageWidth() =>
            Mathf.Round(Mathf.Clamp(PICTURE * ShopStageDemo.Aspect, STAGE_MIN_WIDTH, STAGE_MAX_WIDTH));

        /// <summary>Sets the picture's width; the card grows by as much, so the column beside it keeps its own.</summary>
        private void Arrange(float pictureWidth)
        {
            _pictureWidth = pictureWidth;
            Vector2 topLeft = new Vector2(0f, 1f);
            _modal.Resize(new Vector2(WIDTH - PICTURE + pictureWidth, HEIGHT));
            LibraryWidgets.Place(_picture, topLeft, topLeft, Vector2.zero, new Vector2(pictureWidth, PICTURE));
            LibraryWidgets.TopStrip(_description.rectTransform, pictureWidth + COLUMN_GAP, 0f, 0f, PICTURE - LINE_HEIGHT * 3f - 20f);
        }

        /// <summary>Shows the stage over the drawn picture while it plays the card's own item.</summary>
        private void RefreshLive()
        {
            if (_live == null) return;
            bool playing = _demo.IsRunning && _item?.StageId != null && string.Equals(_item.StageId, _demo.StageId, StringComparison.Ordinal);
            _liveImage.texture = _demo.Texture;
            _liveFitter.aspectRatio = ShopStageDemo.Aspect;
            if (_live.gameObject.activeSelf != playing) _live.gameObject.SetActive(playing);
        }

        /// <summary>The ledger ends level with the picture, so the description has the space above it.</summary>
        private void PlaceLedger(int lines) =>
            LibraryWidgets.TopStrip(_ledger, _pictureWidth + COLUMN_GAP, 0f, PICTURE - LINE_HEIGHT * lines, LINE_HEIGHT * lines);

        /// <summary>Beside the buttons: when an owned item was bought, or how many coins are missing.</summary>
        private void BindNote(bool owned, bool affordable, long after)
        {
            if (owned)
            {
                var purchase = _screen.PurchaseOf(_item);
                _note.text = purchase != null ? ShopCopy.BoughtWhen(purchase.Time) : string.Empty;
                _note.color = LibraryTheme.Colors.TextMuted;
                return;
            }

            _note.text = affordable ? string.Empty : ShopCopy.Short(-after);
            _note.color = LibraryTheme.Colors.Danger;
        }

        private void OnExchange()
        {
            if (_item == null) return;
            if (ShopScreen.CanUse(_item) && _screen.IsOwned(_item)) _screen.ToggleUse(_item);
            else _screen.Exchange(_item);
        }

        /// <summary>One line of the ledger: what it is on the left, the coins on the right.</summary>
        private sealed class Line
        {
            private readonly Image _divider;

            internal Line(RectTransform parent, string name, string caption, int index)
            {
                Root = LibraryUi.CreateRect(name, parent);
                LibraryWidgets.TopStrip(Root, 0f, 0f, index * LINE_HEIGHT, LINE_HEIGHT);
                TextMeshProUGUI label = LibraryWidgets.Label("Caption", Root, caption, 20f, LibraryTheme.Colors.TextSecondary);
                LibraryWidgets.Inset(label.rectTransform, 24f, 0f, 200f, 0f);
                Value = LibraryWidgets.Label("Value", Root, string.Empty, 32f, LibraryTheme.Colors.TextPrimary, FontStyles.Normal,
                    TextAlignmentOptions.Right);
                LibraryUi.UseCondensedFont(Value);
                Value.overflowMode = TextOverflowModes.Overflow;
                LibraryWidgets.Inset(Value.rectTransform, 200f, 0f, 24f, 0f);
                _divider = LibraryUi.CreateImage("Divider", Root, LibraryTheme.Colors.Hairline);
                _divider.raycastTarget = false;
                LibraryWidgets.BottomStrip(_divider.rectTransform, 20f, 20f, 0f, 1f);
                _divider.enabled = index < 2;
            }

            internal RectTransform Root { get; }

            internal TextMeshProUGUI Value { get; }

            internal void Bind(string value, Color32 color)
            {
                Value.text = value;
                Value.color = color;
            }

            internal void SetDivider(bool shown) => _divider.enabled = shown;
        }
    }
}
