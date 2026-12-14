using System;
using LitMotion;
using LitMotion.Extensions;
using OpenSekai.App.Server;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// One server in the list, as a card in the home page's look. <see cref="Root"/> stands in the card's place on the
    /// grid; the frame in it is what moves, so a card can be drawn away from its place and glide back to it.
    /// </summary>
    internal sealed class ServerCard : IDisposable
    {
        private const float ART_SIZE = 150f;

        /// <summary>A lifted card's size. The press that lifted it still shrinks the card inside by 2.5%.</summary>
        private const float LIFTED_SCALE = 1.07f;

        /// <summary>A lifted card's shadow; on the grid it is <see cref="LibraryTheme.CoverShadow.OPACITY"/>.</summary>
        private const byte LIFTED_SHADOW = 170;

        private readonly HomeCardFrame _frame;
        private readonly string _name;
        private readonly string _address;
        private readonly ServerKind _kind;
        private MotionHandle _glide;
        private MotionHandle _lift;
        private float _raised;
        private int _slot = -1;

        internal ServerCard(RectTransform parent, ServerEntry entry, Action<ServerEntry> open, Action<ServerEntry> more)
        {
            Entry = entry;
            _name = entry.Name;
            _address = entry.DisplayAddress;
            _kind = entry.Kind;
            bool sonolus = entry.Kind == ServerKind.Sonolus;
            Color32 tint = sonolus ? HomeTheme.Colors.Periwinkle : HomeTheme.Colors.Rose;
            Root = LibraryUi.CreateRect("Server-" + entry.Id, parent);
            _frame = new HomeCardFrame(Root, "Card", HomeTheme.Layout.CARD_RADIUS, () => open(entry), 0.975f);
            LibraryUi.Stretch(_frame.Root);
            RectTransform content = _frame.Content;

            Image glow = LibraryUi.CreateImage("Glow", content, HomeTheme.Colors.WithAlpha(tint, 36));
            glow.sprite = LibraryShapes.Glow();
            glow.raycastTarget = false;
            LibraryWidgets.Place(glow.rectTransform, new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(-90f, -70f), new Vector2(520f, 520f));
            Image art = LibraryWidgets.Icon(content, sonolus ? LibraryIcon.Globe : LibraryIcon.Browser, HomeTheme.Colors.WithAlpha(tint, 70), ART_SIZE);
            LibraryWidgets.Place(art.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-34f, -70f), new Vector2(ART_SIZE, ART_SIZE));

            float pad = 36f;
            TextMeshProUGUI eyebrow = LibraryWidgets.Label("Eyebrow", content, L.Keep(sonolus ? "SONOLUS" : "WEB"), 20f, tint);
            LibraryUi.UseSpacedCondensedFont(eyebrow, 26f);
            LibraryWidgets.TopStrip(eyebrow.rectTransform, pad, pad + 120f, pad - 4f, 28f);

            TextMeshProUGUI title = ServerWidgets.ServerLabel("Title", content, entry.Name, 40f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryWidgets.TopStrip(title.rectTransform, pad, pad + 100f, pad + 34f, 54f);
            TextMeshProUGUI address = ServerWidgets.ServerLabel("Address", content, entry.DisplayAddress, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.TopStrip(address.rectTransform, pad, pad + 100f, pad + 94f, 30f);

            string what = sonolus ? L.T("游戏内浏览 · 高级搜索 · 下载")
                : Application.platform == RuntimePlatform.Android || Application.platform == RuntimePlatform.IPhonePlayer
                    ? L.T("曲包下载后自动导入")
                    : L.T("网页浏览 · 曲包下载");
            RectTransform chip = ServerWidgets.Chip(content, what, sonolus ? LibraryIcon.Search : LibraryIcon.Download,
                HomeTheme.Colors.Chip, LibraryTheme.Colors.TextSecondary, out float chipWidth, 44f);
            LibraryWidgets.Place(chip, Vector2.zero, Vector2.zero, new Vector2(pad, pad - 6f), new Vector2(chipWidth, 44f));

            Button moreButton = ServerWidgets.IconButton(content, "More", LibraryIcon.More, () => more(entry), UiCue.None, 60f);
            LibraryWidgets.Place((RectTransform)moreButton.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-pad + 8f, pad - 14f), new Vector2(60f, 60f));
        }

        internal ServerEntry Entry { get; }
        internal RectTransform Root { get; }

        /// <summary>What takes the pointer.</summary>
        internal GameObject Surface => _frame.Surface.gameObject;

        /// <summary>Where the card is drawn: the middle of its top edge, in the list's content.</summary>
        internal Vector2 Position => (Vector2)Root.localPosition + _frame.Root.anchoredPosition;

        /// <summary>The card is of <paramref name="entry"/> and still says what it says now.</summary>
        internal bool Shows(ServerEntry entry) =>
            entry == Entry && entry.Name == _name && entry.Kind == _kind && entry.DisplayAddress == _address;

        /// <summary>Gives the card its place on the grid. Columns are fractions of the width, so the grid follows the screen.</summary>
        internal void Place(int slot)
        {
            _slot = slot;
            int column = slot % ServerCardGrid.COLUMNS;
            float top = -(ServerCardGrid.PAD + slot / ServerCardGrid.COLUMNS * (ServerCardGrid.CARD_HEIGHT + ServerCardGrid.GAP));
            Root.anchorMin = new Vector2((float)column / ServerCardGrid.COLUMNS, 1f);
            Root.anchorMax = new Vector2((float)(column + 1) / ServerCardGrid.COLUMNS, 1f);
            Root.pivot = new Vector2(0.5f, 1f);
            float left = column == 0 ? ServerCardGrid.PAD : ServerCardGrid.GAP * 0.5f;
            float right = column == ServerCardGrid.COLUMNS - 1 ? ServerCardGrid.PAD : ServerCardGrid.GAP * 0.5f;
            Root.offsetMin = new Vector2(left, top - ServerCardGrid.CARD_HEIGHT);
            Root.offsetMax = new Vector2(-right, top);
        }

        /// <summary>Gives the card its place and moves it there from where it is drawn.</summary>
        internal void GlideTo(int slot)
        {
            bool gliding = _glide.IsActive();
            if (slot == _slot && (gliding || _frame.Root.anchoredPosition == Vector2.zero)) return;
            Vector2 from = Position;
            _glide.TryCancel();
            Place(slot);
            _glide = LMotion.Create(from - (Vector2)Root.localPosition, Vector2.zero, LibraryTheme.Motion.STANDARD)
                .WithEase(LibraryTheme.Motion.ENTER_EASE)
                .WithScheduler(HomeMotion.Scheduler)
                .BindToAnchoredPosition(_frame.Root);
        }

        /// <summary>Raises the card over the others; from here <see cref="Carry"/> moves it.</summary>
        internal void Lift()
        {
            _glide.TryCancel();
            Root.SetAsLastSibling();
            Raise(1f);
        }

        /// <summary>Gives the lifted card its place and draws it at <paramref name="position"/>.</summary>
        internal void Carry(int slot, Vector2 position)
        {
            if (slot != _slot) Place(slot);
            _frame.Root.anchoredPosition = position - (Vector2)Root.localPosition;
        }

        /// <summary>Lowers the card and lets it glide to its place.</summary>
        internal void PutDown()
        {
            Raise(0f);
            GlideTo(_slot);
        }

        private void Raise(float to)
        {
            _lift.TryCancel();
            _lift = LMotion.Create(_raised, to, LibraryTheme.Motion.STANDARD)
                .WithEase(LibraryTheme.Motion.ENTER_EASE)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(SetRaised);
        }

        private void SetRaised(float raised)
        {
            _raised = raised;
            _frame.Root.localScale = Vector3.one * Mathf.Lerp(1f, LIFTED_SCALE, raised);
            _frame.Shadow.color = LibraryTheme.Colors.Shade((byte)Mathf.Lerp(LibraryTheme.CoverShadow.OPACITY, LIFTED_SHADOW, raised));
        }

        /// <summary>Ends what moves the card and stands it in its place.</summary>
        internal void Rest()
        {
            StopMotions();
            SetRaised(0f);
            _frame.Root.anchoredPosition = Vector2.zero;
        }

        internal void SetEnter(float progress)
        {
            // The cascade ends by standing its cards in place, also when it ends because they are going.
            if (Root == null) return;
            _frame.Group.alpha = progress;
            _frame.Root.anchoredPosition = new Vector2(0f, -HomeTheme.Motion.ENTER_RISE * 0.6f * (1f - progress));
        }

        internal void StopMotions()
        {
            _glide.TryCancel();
            _lift.TryCancel();
        }

        public void Dispose()
        {
            StopMotions();
            UnityEngine.Object.Destroy(Root.gameObject);
        }
    }
}
