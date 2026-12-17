using OpenSekai.Shared.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OpenSekai.App.Library;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 编辑资料: the nickname in a text field and the built-in avatars in a grid, with the choice
    /// previewed large on the left. Nothing is saved until 保存; an empty nickname cannot be saved.
    /// Avatars that achievements give stay dark with a lock until they are unlocked; the ones the
    /// 商店 sells stay dim with a coin until they are bought.
    /// An avatar id from a newer version or a backup stays as it is unless another one is picked.
    /// </summary>
    internal sealed class ProfileEditPanel : IDisposable
    {
        private const float TILE = 112f;
        private const float PREVIEW_SIZE = 188f;
        private const int COLUMNS = 6;
        private const float LEFT_WIDTH = 300f;
        private const float BUTTON_WIDTH = 200f;
        private const float ROW_STEP = TILE + 28f;

        private readonly RectTransform _root;
        private readonly LibraryModal _modal;
        private readonly ScrollRect _scroll;
        private readonly ProfileAvatarView _preview;
        private readonly TMP_InputField _nickname;
        private readonly TextMeshProUGUI _hint;
        private readonly List<Tile> _tiles = new List<Tile>();
        private readonly TextMeshProUGUI _lockNote;
        private readonly Button _save;
        private readonly Func<string, string, bool> _onSave;
        private string _avatarId;

        internal static void PrepareShapes(LibraryShapes.RoundPreload shapes)
        {
            ProfileAvatarView.PrepareShapes(shapes, TILE);
            ProfileAvatarView.PrepareShapes(shapes, PREVIEW_SIZE);
            shapes.Add((TILE + 12f) * 0.5f, 3f);
        }

        /// <param name="onSave">Saves nickname and avatar id; true closes the card.</param>
        internal ProfileEditPanel(RectTransform layer, Func<string, string, bool> onSave, bool deferTiles = false)
        {
            _onSave = onSave;
            _root = LibraryUi.CreateRect("ProfileEdit", layer);
            LibraryUi.Stretch(_root);
            _modal = new LibraryModal(_root, new Vector2(1240f, 860f), L.T("编辑资料"), Close, withSubtitle: true, stayAwake: true);
            _modal.Subtitle.text = L.T("头像与昵称保存在本机，导出备份时一并带走");
            RectTransform body = _modal.Body;
            Vector2 topLeft = new Vector2(0f, 1f);

            RectTransform left = LibraryUi.CreateRect("Left", body);
            left.anchorMin = Vector2.zero;
            left.anchorMax = new Vector2(0f, 1f);
            left.pivot = new Vector2(0f, 0.5f);
            left.offsetMin = new Vector2(0f, LibraryTheme.Layout.MODAL_BUTTON_HEIGHT + 24f);
            left.offsetMax = new Vector2(LEFT_WIDTH, 0f);
            _preview = new ProfileAvatarView(left, "Preview", PREVIEW_SIZE);
            LibraryWidgets.Place(_preview.Root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(PREVIEW_SIZE, PREVIEW_SIZE));
            TextMeshProUGUI nameCaption = LibraryWidgets.Label("NameCaption", left, L.T("昵称"), 18f, LibraryTheme.Colors.TextMuted, FontStyles.Bold);
            LibraryWidgets.TopStrip(nameCaption.rectTransform, 6f, 0f, 228f, 26f);
            _nickname = LibraryWidgets.TextField("Nickname", left, 64f, L.T("输入昵称"), LibraryIcon.User, 22f);
            LibraryWidgets.TopStrip((RectTransform)_nickname.transform, 0f, 0f, 260f, 64f);
            _nickname.characterLimit = ProfileCopy.NICKNAME_LIMIT;
            _nickname.textComponent.richText = false;
            _nickname.onValidateInput = (text, index, character) => char.IsControl(character) ? '\0' : character;
            _nickname.onValueChanged.AddListener(_ => Validate());
            _nickname.onSubmit.AddListener(_ => Save());
            _hint = LibraryWidgets.Label("Hint", left, string.Empty, 17f, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(_hint.rectTransform, 8f, 0f, 334f, 24f);

            RectTransform right = LibraryUi.CreateRect("Right", body);
            LibraryWidgets.Inset(right, LEFT_WIDTH + 48f, LibraryTheme.Layout.MODAL_BUTTON_HEIGHT + 24f, 0f, 0f);
            TextMeshProUGUI gridCaption = LibraryWidgets.Label("GridCaption", right, L.T("选择头像"), 18f, LibraryTheme.Colors.TextMuted, FontStyles.Bold);
            LibraryWidgets.TopStrip(gridCaption.rectTransform, 4f, 0f, 0f, 26f);
            RectTransform area = LibraryUi.CreateRect("Grid", right);
            LibraryWidgets.Inset(area, 0f, 0f, 0f, 32f);
            PackWidgets.Scroll(area, out _scroll);
            _scroll.onValueChanged.AddListener(_ => UpdateVisibleAvatars());
            _lockNote = LibraryWidgets.Label("LockNote", body, string.Empty, 18f, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.BottomStrip(_lockNote.rectTransform, 4f, (BUTTON_WIDTH + 16f) * 2f + 16f, 0f, LibraryTheme.Layout.MODAL_BUTTON_HEIGHT);

            float height = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            _save = ServerWidgets.LabelledButton(body, "Save", L.T("保存"), LibraryIcon.Check, Save, BUTTON_WIDTH, height,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None);
            LibraryWidgets.Place((RectTransform)_save.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero,
                new Vector2(BUTTON_WIDTH, height));
            Button cancel = LibraryWidgets.PillButton("Cancel", body, L.T("取消"), Close, BUTTON_WIDTH, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Close);
            LibraryWidgets.Outline((Image)cancel.targetGraphic, height * 0.5f);
            LibraryWidgets.Place((RectTransform)cancel.transform, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-(BUTTON_WIDTH + 16f), 0f), new Vector2(BUTTON_WIDTH, height));
            // Stays active behind its switched-off canvas (the modal's stayAwake).
            if (!deferTiles)
                foreach (var step in BuildTiles()) { }
        }

        internal IEnumerable<object> BuildTiles()
        {
            RectTransform grid = _scroll.content;
            IReadOnlyList<ProfileAvatars.Avatar> avatars = ProfileAvatars.All;
            // The rows a first opening shows, scrolled to the top, wake as they are built: the card stays awake
            // behind its canvas, and waking them all in one step rebuilt ~25 ms of graphics on a Dimensity 8100.
            int shown = (Mathf.CeilToInt(_scroll.viewport.rect.height / ROW_STEP) + 1) * COLUMNS;
            grid.sizeDelta = new Vector2(0f, (avatars.Count + COLUMNS - 1) / COLUMNS * ROW_STEP);
            for (int i = 0; i < avatars.Count; i++)
            {
                string id = avatars[i].Id;
                int column = i % COLUMNS;
                int row = i / COLUMNS;
                RectTransform tile = LibraryUi.CreateRect("Tile" + id, grid);
                tile.anchorMin = new Vector2(column / (float)COLUMNS, 1f);
                tile.anchorMax = new Vector2((column + 1) / (float)COLUMNS, 1f);
                tile.pivot = new Vector2(0.5f, 1f);
                tile.sizeDelta = new Vector2(0f, TILE + 12f);
                tile.anchoredPosition = new Vector2(0f, -row * ROW_STEP - 8f);
                Image ring = LibraryWidgets.Shape("Selected", tile, LibraryShapes.Ring((TILE + 12f) * 0.5f, 3f), Color.white);
                LibraryWidgets.Place(ring.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                    new Vector2(TILE + 12f, TILE + 12f));
                var view = new ProfileAvatarView(tile, "Avatar", TILE, glow: false);
                LibraryWidgets.Place(view.Root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(TILE, TILE));
                view.SetAvatar(id);
                Image hit = LibraryUi.CreateImage("Hit", tile, Color.clear);
                hit.raycastTarget = true;
                LibraryWidgets.Place(hit.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                    new Vector2(TILE + 12f, TILE + 12f));
                Button button = hit.gameObject.AddComponent<Button>();
                button.targetGraphic = hit;
                button.transition = Selectable.Transition.None;
                var entry = new Tile(id, ring, view.Root);
                tile.gameObject.SetActive(i < shown);
                button.onClick.AddListener(() => Tap(entry));
                LibraryPressFeedback.Attach(hit.gameObject, view.Root);
                _tiles.Add(entry);
                yield return null;
            }

            UpdateVisibleAvatars();
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <param name="goals">Decide which of the avatars achievements give are unlocked.</param>
        /// <param name="ownsAvatar">Whether the player has an avatar; without it, nothing sold in the 商店 is bought.</param>
        internal void Open(ProfileAppearance current, IReadOnlyList<AchievementProgress> goals, Func<string, bool> ownsAvatar = null)
        {
            _nickname.SetTextWithoutNotify(current?.Nickname ?? string.Empty);
            _lockNote.text = string.Empty;
            using (FrameSpans.Measure("edit.bind")) foreach (Tile tile in _tiles) tile.Bind(goals, ownsAvatar);
            using (FrameSpans.Measure("edit.choose")) Choose(current?.AvatarId ?? ProfileAvatars.DEFAULT_ID, false);
            Validate();
            _modal.Open();
            ShowChosen();
            using (FrameSpans.Measure("edit.visible")) UpdateVisibleAvatars();
        }

        /// <summary>Scrolls to the row with the avatar in use.</summary>
        private void ShowChosen()
        {
            int index = Math.Max(0, _tiles.FindIndex(tile => string.Equals(tile.Id, _avatarId, StringComparison.Ordinal)));
            float hidden = Mathf.Max(0f, _scroll.content.sizeDelta.y - _scroll.viewport.rect.height);
            float top = index / COLUMNS * ROW_STEP - ROW_STEP;
            _scroll.StopMovement();
            _scroll.content.anchoredPosition = new Vector2(0f, Mathf.Clamp(top, 0f, hidden));
        }

        private void UpdateVisibleAvatars()
        {
            float top = _scroll.content.anchoredPosition.y;
            int first = Mathf.Max(0, Mathf.FloorToInt(top / ROW_STEP) - 1) * COLUMNS;
            int end = (Mathf.CeilToInt((top + _scroll.viewport.rect.height) / ROW_STEP) + 1) * COLUMNS;
            for (int i = 0; i < _tiles.Count; i++)
            {
                GameObject tile = _tiles[i].Root;
                bool visible = i >= first && i < end;
                if (tile.activeSelf != visible) tile.SetActive(visible);
            }
        }

        internal void Close()
        {
            _nickname.DeactivateInputField();
            _modal.Close();
        }

        public void Dispose() => _modal.Dispose();

        private void Choose(string id, bool sound)
        {
            _avatarId = id;
            _preview.SetAvatar(id);
            ProfileAvatars.Avatar avatar = ProfileAvatars.Find(id);
            foreach (Tile tile in _tiles)
            {
                bool chosen = string.Equals(tile.Id, id, StringComparison.Ordinal);
                tile.Ring.color = chosen ? (Color)avatar.Color : Color.clear;
            }

            if (sound)
            {
                UiSound.Play(UiCue.Select);
            }
        }

        private void Tap(Tile tile)
        {
            if (tile.Giver != null)
            {
                UiSound.Play(UiCue.Blocked);
                _lockNote.text = L.T("解锁成就「{0}」后可用", AchievementCopy.For(tile.Giver).Title);
                return;
            }

            if (tile.Price > 0)
            {
                UiSound.Play(UiCue.Blocked);
                _lockNote.text = ShopCopy.AvatarOnSale(tile.Price);
                return;
            }

            _lockNote.text = string.Empty;
            Choose(tile.Id, true);
        }

        private bool Validate()
        {
            string name = (_nickname.text ?? string.Empty).Trim();
            bool valid = name.Length > 0;
            _hint.text = valid ? name.Length + " / " + ProfileCopy.NICKNAME_LIMIT : L.T("昵称不能为空");
            _hint.color = valid ? LibraryTheme.Colors.TextMuted : LibraryTheme.Colors.Danger;
            PackWidgets.SetEnabled(_save, valid);
            return valid;
        }

        private void Save()
        {
            if (!Validate())
            {
                UiSound.Play(UiCue.Blocked);
                return;
            }

            if (_onSave((_nickname.text ?? string.Empty).Trim(), _avatarId))
            {
                Close();
            }
        }

        /// <summary>One avatar in the grid.</summary>
        private sealed class Tile
        {
            private readonly CanvasGroup _group;
            private readonly Image _lock;
            private readonly Image _coin;

            internal Tile(string id, Image ring, RectTransform avatar)
            {
                Id = id;
                Root = avatar.parent.gameObject;
                Ring = ring;
                _group = avatar.gameObject.AddComponent<CanvasGroup>();
                _group.blocksRaycasts = false;
                _lock = LibraryWidgets.Panel("Lock", avatar.parent, 16f, LibraryTheme.Colors.SurfaceSelected);
                Vector2 center = new Vector2(0.5f, 0.5f);
                LibraryWidgets.Place(_lock.rectTransform, center, center, new Vector2(TILE * 0.34f, -TILE * 0.34f), new Vector2(32f, 32f));
                LibraryWidgets.Icon(_lock.transform, LibraryIcon.Lock, LibraryTheme.Colors.TextSecondary, 19f);
                _coin = LibraryWidgets.Panel("OnSale", avatar.parent, 16f, LibraryTheme.Colors.SurfaceSelected);
                LibraryWidgets.Place(_coin.rectTransform, center, center, new Vector2(TILE * 0.34f, -TILE * 0.34f), new Vector2(32f, 32f));
                LibraryWidgets.CoinIcon(_coin.transform, 20f);
            }

            internal string Id { get; }

            internal GameObject Root { get; }
            internal Image Ring { get; }

            /// <summary>The achievement that gives it, while that is not unlocked; null for an avatar to choose freely.</summary>
            internal AchievementProgress Giver { get; private set; }

            /// <summary>What it costs in the 商店 while it is not bought; 0 for an avatar to choose freely.</summary>
            internal int Price { get; private set; }

            internal void Bind(IReadOnlyList<AchievementProgress> goals, Func<string, bool> ownsAvatar)
            {
                Giver = null;
                foreach (AchievementProgress goal in goals)
                {
                    if (goal.Goal.AvatarId == Id && goal.State != AchievementState.Unlocked && ownsAvatar?.Invoke(Id) != true) Giver = goal;
                }

                Price = ShopAvatars.Sells(Id) && ownsAvatar?.Invoke(Id) != true ? ShopAvatars.PriceOf(Id) : 0;
                // Something on sale stays a little clearer than a reward still to earn: it can be had today.
                _group.alpha = Giver != null ? 0.3f : Price > 0 ? 0.45f : 1f;
                _lock.gameObject.SetActive(Giver != null);
                _coin.gameObject.SetActive(Price > 0);
            }
        }
    }

    /// <summary>
    /// What a backup would change, before anything changes: how many runs are new, already here
    /// or in conflict (conflicts keep the local run), lines without a play id (skipped), whether
    /// the backup's avatar and nickname come along, and the Ranking Score before and after. 确认合并
    /// commits exactly this preview; a backup that adds nothing only offers 知道了.
    /// </summary>
    internal sealed class ProfileImportPanel : IDisposable
    {
        private const float TILE_HEIGHT = 128f;
        private const float ROW_HEIGHT = 64f;
        private const float BUTTON_WIDTH = 220f;

        private readonly RectTransform _root;
        private readonly LibraryModal _modal;
        private readonly TextMeshProUGUI[] _values = new TextMeshProUGUI[3];
        private readonly TextMeshProUGUI[] _captions = new TextMeshProUGUI[3];
        private readonly ProfileAvatarView _avatar;
        private readonly TextMeshProUGUI _appearance;
        private readonly RankingBadge _badge;
        private readonly TextMeshProUGUI _ranking;
        private readonly TextMeshProUGUI _notes;
        private readonly Button _confirm;
        private readonly Button _cancel;
        private Action _onConfirm;
        private Action _onCancel;

        internal ProfileImportPanel(RectTransform layer)
        {
            _root = LibraryUi.CreateRect("ProfileImport", layer);
            LibraryUi.Stretch(_root);
            _modal = new LibraryModal(_root, new Vector2(1120f, 760f), L.T("导入备份"), () => _onCancel?.Invoke(), withSubtitle: true);
            _modal.Subtitle.text = L.T("确认合并前不会改动本机档案，同一局只会计入一次");
            RectTransform body = _modal.Body;

            string[] names = { "Added", "Duplicates", "Conflicts" };
            for (int i = 0; i < 3; i++)
            {
                Image tile = PackWidgets.Group(body, names[i]);
                tile.rectTransform.anchorMin = new Vector2(i / 3f, 1f);
                tile.rectTransform.anchorMax = new Vector2((i + 1) / 3f, 1f);
                tile.rectTransform.pivot = new Vector2(0.5f, 1f);
                tile.rectTransform.offsetMin = new Vector2(i == 0 ? 0f : 10f, -TILE_HEIGHT);
                tile.rectTransform.offsetMax = new Vector2(i == 2 ? 0f : -10f, 0f);
                _values[i] = LibraryWidgets.Label("Value", tile.transform, "0", 64f, LibraryTheme.Colors.TextPrimary);
                LibraryUi.UseCondensedFont(_values[i]);
                _values[i].overflowMode = TextOverflowModes.Overflow;
                _values[i].alignment = TextAlignmentOptions.BottomLeft;
                LibraryWidgets.TopStrip(_values[i].rectTransform, 26f, 20f, 6f, 76f);
                _captions[i] = LibraryWidgets.Label("Caption", tile.transform, string.Empty, 18f, LibraryTheme.Colors.TextMuted);
                LibraryWidgets.BottomStrip(_captions[i].rectTransform, 28f, 20f, 18f, 26f);
            }

            float top = TILE_HEIGHT + 26f;
            Vector2 topLeft = new Vector2(0f, 1f);
            _avatar = new ProfileAvatarView(body, "Avatar", 56f, glow: false);
            LibraryWidgets.Place(_avatar.Root, topLeft, new Vector2(0.5f, 0.5f), new Vector2(32f, -(top + ROW_HEIGHT * 0.5f)),
                new Vector2(56f, 56f));
            _appearance = PackWidgets.UserLabel("Appearance", body, string.Empty, 22f, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.TopStrip(_appearance.rectTransform, 84f, 0f, top + 14f, 36f);

            top += ROW_HEIGHT + 12f;
            _badge = new RankingBadge(body, 58f);
            LibraryWidgets.Place(_badge.Root, topLeft, new Vector2(0.5f, 0.5f), new Vector2(32f, -(top + ROW_HEIGHT * 0.5f)),
                new Vector2(58f, 58f));
            _ranking = LibraryWidgets.Label("Ranking", body, string.Empty, 22f, LibraryTheme.Colors.TextPrimary);
            _ranking.richText = true;
            LibraryWidgets.TopStrip(_ranking.rectTransform, 84f, 0f, top + 14f, 36f);

            top += ROW_HEIGHT + 20f;
            _notes = PackWidgets.Paragraph(body, "Notes", string.Empty, 18f, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.Inset(_notes.rectTransform, 0f, LibraryTheme.Layout.MODAL_BUTTON_HEIGHT + 20f, 0f, top);

            float height = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            _confirm = ServerWidgets.LabelledButton(body, "Confirm", L.T("确认合并"), LibraryIcon.Check, () => _onConfirm?.Invoke(),
                BUTTON_WIDTH, height, LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None);
            LibraryWidgets.Place((RectTransform)_confirm.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero,
                new Vector2(BUTTON_WIDTH, height));
            _cancel = LibraryWidgets.PillButton("Cancel", body, L.T("取消"), () => _onCancel?.Invoke(), BUTTON_WIDTH, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: UiCue.Close);
            LibraryWidgets.Outline((Image)_cancel.targetGraphic, height * 0.5f);
            _root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <param name="before">The profile as it is now, for the Ranking Score before the merge.</param>
        internal void Show(ProfileImportPreview preview, PlayerProfileSnapshot before, Action confirm, Action cancel)
        {
            _onConfirm = confirm;
            _onCancel = cancel;
            int conflicts = preview.ConflictingIds?.Count ?? 0;
            int missing = preview.MissingIdLines?.Count ?? 0;
            SetTile(0, preview.Added, L.T("局新的游玩"), preview.Added > 0 ? HomeTheme.Colors.Violet : LibraryTheme.Colors.TextPrimary);
            SetTile(1, preview.Duplicates, L.T("局已在本机，跳过"), LibraryTheme.Colors.TextPrimary);
            SetTile(2, conflicts, L.T("局与本机不同，保留本机"), conflicts > 0 ? LibraryTheme.Colors.Warning : LibraryTheme.Colors.TextPrimary);

            ProfileAppearance appearance = preview.Result?.Appearance;
            _avatar.SetAvatar(appearance?.AvatarId ?? ProfileAvatars.DEFAULT_ID);
            _appearance.text = preview.RestoresAppearance
                ? L.T("恢复备份中的头像与昵称「{0}」", appearance?.Nickname)
                : L.T("保留本机的头像与昵称「{0}」", appearance?.Nickname);

            if (preview.TrainingChanged) _appearance.text += L.T(" · 合并训练数据");
            if (preview.CompanionsChanged) _appearance.text += L.T(" · 合并伙伴档案");
            long from = before?.RankingScore ?? 0L;
            long to = preview.Result?.RankingScore ?? from;
            int tierFrom = before?.RankingTier ?? 0;
            int tierTo = preview.Result?.RankingTier ?? tierFrom;
            _badge.SetTier(tierTo);
            if (to != from)
            {
                long delta = to - from;
                string sign = delta > 0 ? "+" : string.Empty;
                _ranking.text = "Ranking Score  " + ProfileCopy.Number(from) + "  →  " + ProfileCopy.Number(to)
                    + "  <color=#C2AEFF>" + sign + ProfileCopy.Number(delta) + "</color>"
                    + (tierTo != tierFrom ? "    " + RankingTiers.Name(tierFrom) + " → " + RankingTiers.Name(tierTo) : string.Empty);
            }
            else
            {
                _ranking.text = L.T("Ranking Score 保持 {0}", ProfileCopy.Number(from));
            }

            var notes = new StringBuilder();
            if (preview.PurchasesAdded > 0)
                notes.Append(L.N("新增 {0} 笔兑换记录。", "新增 {0} 笔兑换记录。", preview.PurchasesAdded)).Append('\n');
            if (preview.PurchasesRemoved > 0)
                notes.Append(L.N("金币不足，将撤销 {0} 笔本地兑换。", "金币不足，将撤销 {0} 笔本地兑换。", preview.PurchasesRemoved)).Append('\n');
            if (before != null && preview.Result != null && before.Coins != preview.Result.Coins)
                notes.Append(L.T("金币余额 {0} → {1}。", ProfileCopy.Number(before.Coins), ProfileCopy.Number(preview.Result.Coins))).Append('\n');
            if (conflicts > 0)
            {
                // L10N: {0} lists the plays (shortened ids) that the backup and this device both have, with different contents.
                notes.Append(L.T("与本机同一局但内容不同：{0}。这些局保留本机记录。", ProfileCopy.Ids(preview.ConflictingIds))).Append('\n');
            }

            if (missing > 0)
            {
                // L10N: {0} names the lines of the backup's history ("第 3、7 行").
                notes.Append(L.T("备份历史{0}缺少局 ID，无法判断是否重复，已跳过。", ProfileCopy.Lines(preview.MissingIdLines))).Append('\n');
            }

            int danAdded = preview.DanDefinitionsAdded + preview.DanAttemptsAdded;
            int danConflicts = preview.DanConflictingIds?.Count ?? 0;
            if (danAdded > 0 || preview.DanDuplicates > 0 || danConflicts > 0)
            {
                var parts = new List<string>();
                if (preview.DanDefinitionsAdded > 0)
                    parts.Add(L.N("新增 {1} 套段位", "新增 {1} 套段位", preview.DanDefinitionsAdded, ProfileCopy.Number(preview.DanDefinitionsAdded)));
                if (preview.DanAttemptsAdded > 0)
                    parts.Add(L.N("{1} 次挑战记录", "{1} 次挑战记录", preview.DanAttemptsAdded, ProfileCopy.Number(preview.DanAttemptsAdded)));
                if (preview.DanDuplicates > 0)
                    parts.Add(L.N("{1} 项已在本机", "{1} 项已在本机", preview.DanDuplicates, ProfileCopy.Number(preview.DanDuplicates)));
                if (danConflicts > 0)
                    parts.Add(L.N("{1} 次挑战与本机不同，保留本机", "{1} 次挑战与本机不同，保留本机", danConflicts, ProfileCopy.Number(danConflicts)));
                // L10N: {0} lists what the backup's dan courses bring, as clauses joined by the language's comma.
                notes.Append(L.T("段位：{0}。", string.Join(Punctuation.Comma, parts)));
                notes.Append('\n');
            }

            if (preview.RestoresAppearance && preview.Result != null)
            {
                string worn = UiText.QuotedList(preview.Result.WornMedals.Where(m => m != null).Select(MedalCopy.Name));
                // L10N: {0} names the medals the backup had on, each in its own quotes.
                if (worn.Length > 0) notes.Append(L.T("会恢复佩戴{0}。", worn)).Append('\n');
            }

            bool changes = preview.HasChanges;
            if (!changes)
            {
                notes.Append(L.T("备份里没有本机缺少的内容，无需合并。"));
            }
            else if (notes.Length == 0)
            {
                notes.Append(L.T("所有记录均通过校验。合并后 Best 30 按全部记录重新计算。\n"));
            }

            int reached = preview.ReachedAchievementIds?.Count ?? 0;
            if (changes && reached > 0)
            {
                // L10N: {0} names the achievements, each in its own quotes ("「A」「B」 and 3 more").
                notes.Append(L.T("合并后可解锁成就：{0}。", AchievementCopy.Names(preview.ReachedAchievementIds)));
            }

            _notes.text = notes.ToString().TrimEnd('\n');

            float height = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            _confirm.gameObject.SetActive(changes);
            ((TextMeshProUGUI)_cancel.GetComponentInChildren<TextMeshProUGUI>()).text = changes ? L.T("取消") : L.T("知道了");
            LibraryWidgets.Place((RectTransform)_cancel.transform, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(changes ? -(BUTTON_WIDTH + 16f) : 0f, 0f), new Vector2(BUTTON_WIDTH, height));
            PackWidgets.SetEnabled(_confirm, true);
            PackWidgets.SetEnabled(_cancel, true);
            _modal.Open();
        }

        /// <summary>Holds both buttons while a confirm is being written.</summary>
        internal void SetWorking(bool working)
        {
            PackWidgets.SetEnabled(_confirm, !working);
            PackWidgets.SetEnabled(_cancel, !working);
        }

        internal void Close()
        {
            _onConfirm = null;
            _onCancel = null;
            _modal.Close();
        }

        public void Dispose() => _modal.Dispose();

        private void SetTile(int index, int value, string caption, Color32 color)
        {
            _values[index].text = ProfileCopy.Number(value);
            _values[index].color = color;
            _captions[index].text = caption;
        }
    }

    /// <summary>
    /// Confirms deleting history the way the package card confirms 删除曲包. The first tap turns
    /// the row red and shakes it, and the second deletes. One run can always be deleted. Clearing
    /// everything needs a backup of the current history. Without one the card says so and offers
    /// 导出备份 in place of the delete row.
    /// </summary>
    internal sealed class ProfileDeletePanel : IDisposable
    {
        internal const string ROOT_NAME = "ProfileDelete";

        private readonly LibraryModal _modal;
        private readonly LibraryActionRow _delete;
        private readonly LibraryActionRow _export;
        private Action _onDelete;
        private Action _onExport;

        internal ProfileDeletePanel(RectTransform layer)
        {
            RectTransform root = LibraryUi.CreateRect(ROOT_NAME, layer);
            LibraryUi.Stretch(root);
            float header = LibraryTheme.Layout.MODAL_HEADER_HEIGHT;
            float height = header + 8f + LibraryActionRow.HEIGHT + LibraryTheme.Layout.MODAL_PADDING;
            _modal = new LibraryModal(root, new Vector2(780f, height), string.Empty, Close, withSubtitle: true);
            _modal.Title.fontSize = 30f;
            _modal.Title.richText = false;
            _modal.Subtitle.richText = false;
            RectTransform body = _modal.Body;
            body.offsetMax = new Vector2(body.offsetMax.x, -header - 8f);

            _delete = new LibraryActionRow(body, 0, "Delete", LibraryIcon.Trash, string.Empty, string.Empty, string.Empty, string.Empty,
                LibraryTheme.Colors.Danger, LibraryTheme.Colors.Danger, OnDeleteClicked);
            _export = new LibraryActionRow(body, 0, "Export", LibraryIcon.Export, L.T("导出备份"), L.T("导出成功后会回到这里，继续清空"),
                string.Empty, string.Empty, HomeTheme.Colors.Violet, HomeTheme.Colors.Violet, OnExportClicked);
            root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <param name="standing">The run's place in the Best 30, or 0 when it holds none.</param>
        /// <param name="backedUp">True when the last backup holds the whole current history, so this run too.</param>
        internal void ShowRun(CustomMusicScorePlayHistoryRecord play, int standing, bool backedUp, Action delete)
        {
            ProfileCopy.TryWhen(play, out string date, out string time);
            string when = string.IsNullOrEmpty(time) ? date : date + " " + time;
            Present(ProfileCopy.Title(play),
                ProfileCopy.Difficulty(play) + "  ·  " + when + "  ·  " + ProfileCopy.Number(play.TotalScore), delete, null);
            _delete.SetText(L.T("删除这条记录"),
                standing > 0 ? L.T("Best 30 第 {0} 名，删除后重算排名与金币", standing) : L.T("删除后将按剩余记录重算金币"),
                L.T("再点一次确认删除"),
                backedUp ? L.T("可从已导出的备份恢复") : L.T("此操作无法撤销"));
        }

        /// <param name="backedUp">False shows 导出备份 instead of the delete row.</param>
        internal void ShowClear(int count, bool backedUp, Action delete, Action export)
        {
            if (backedUp)
            {
                Present(L.T("清空全部历史"), L.N("共 {1} 局游玩记录，当前历史已备份", "共 {1} 局游玩记录，当前历史已备份", count, ProfileCopy.Number(count)),
                    delete, null);
                _delete.SetText(L.T("删除全部记录"), L.T("Best 30 清零，金币扣除全部打歌收入"),
                    L.T("再点一次确认清空"), L.T("可从已导出的备份恢复"));
            }
            else
            {
                Present(L.T("清空前需要备份"), L.N("清空后只能从备份恢复，请先导出当前的 {1} 局记录", "清空后只能从备份恢复，请先导出当前的 {1} 局记录",
                    count, ProfileCopy.Number(count)),
                    null, export);
            }
        }

        internal void Close()
        {
            _onDelete = null;
            _onExport = null;
            _delete.SetArmed(false, false);
            _modal.Close();
        }

        public void Dispose()
        {
            _delete.Dispose();
            _export.Dispose();
            _modal.Dispose();
        }

        private void Present(string title, string subtitle, Action delete, Action export)
        {
            _modal.Title.text = title;
            _modal.Subtitle.text = subtitle;
            _onDelete = delete;
            _onExport = export;
            _delete.Rect.gameObject.SetActive(delete != null);
            _export.Rect.gameObject.SetActive(export != null);
            _delete.SetArmed(false, false);
            _modal.Open(delete != null ? UiCue.Open : UiCue.Blocked);
        }

        private void OnDeleteClicked()
        {
            if (!_delete.Armed)
            {
                UiSound.Play(UiCue.Warning);
                _delete.SetArmed(true, true);
                return;
            }

            Action action = _onDelete;
            Close();
            action?.Invoke();
        }

        private void OnExportClicked()
        {
            Action action = _onExport;
            Close();
            action?.Invoke();
        }
    }
}
