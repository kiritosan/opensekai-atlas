using OpenSekai.Shared.Diagnostics;
using System;
using System.Collections.Generic;
using System.Globalization;
using LitMotion;
using OpenSekai.App.Library;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>The two lists on the 个人信息 page.</summary>
    internal enum ProfileTab
    {
        Best30,
        History
    }

    /// <summary>
    /// Layout and binding of the 个人信息 page. On the left, the player's card: avatar and nickname
    /// (tap either to edit them), the Ranking Score with its tier badge (tap it for every tier's
    /// badge), and the two worn medals (tap either to change it).
    /// On the right, the Best 30 (one line per chart, by contribution) or the whole history (one
    /// line per run, newest first) in a recycling list. The page reads everything from its
    /// <see cref="ProfileScreen"/> and never computes a score itself. Sizes are canvas units at the
    /// 1920×1080 reference; the left card anchors its parts to its top and bottom so a short
    /// phone screen only narrows the gap between them.
    /// </summary>
    internal sealed class ProfileView : IDisposable
    {
        private const float LEFT_WIDTH = 520f;
        private const float COLUMN_GAP = 28f;
        private static float CARD_RADIUS => LibraryTheme.Radius.CARD;
        private const float PAD = 36f;
        internal const float AVATAR_SIZE = 128f;
        private const float BADGE_SIZE = 118f;
        /// <summary>The picker's plate, so a medal looks the same where it is chosen and where it is worn.</summary>
        private const float MEDAL_WIDTH = 400f;
        private const float MEDAL_HEIGHT = 80f;

        /// <summary>Room for the special medals' peaks, which rise into the plate's own inset above.</summary>
        private const float MEDAL_GAP = 26f;
        private const float TAB_HEIGHT = 56f;
        private const float LIST_PAD = 16f;

        private static readonly Color32[] _podium =
        {
            new Color32(255, 214, 120, 255),
            new Color32(214, 222, 235, 255),
            new Color32(232, 170, 128, 255)
        };

        private static readonly Color32 _standing = new Color32(194, 174, 255, 255);

        private readonly ProfileScreen _screen;
        private readonly RectTransform _root;
        private CanvasGroup _leftGroup;
        private RectTransform _leftCard;
        private CanvasGroup _rightGroup;
        private RectTransform _rightCard;
        private TextMeshProUGUI _subtitle;
        private ProfileAvatarView _avatar;
        private TextMeshProUGUI _nickname;
        private TextMeshProUGUI _meta;
        private RankingBadge _badge;
        private TextMeshProUGUI _total;
        private TextMeshProUGUI _tier;
        private TextMeshProUGUI _nextTier;
        private readonly MedalPlate[] _medals = new MedalPlate[Medal.SLOTS];
        private TextMeshProUGUI _medalNote;
        private HomePageTabs _tabs;
        private TextMeshProUGUI _summary;
        private Button _clearHistory;
        private VirtualListView _list;
        private ServerStatusView _status;
        private readonly Dictionary<RectTransform, ProfileRow> _rows = new Dictionary<RectTransform, ProfileRow>();
        private MotionHandle _enter;
        private ProfileTab _tab;

        internal ProfileView(RectTransform parent, ProfileScreen screen)
        {
            _screen = screen;
            _root = LibraryUi.CreateRect("ProfilePage", parent);
            LibraryUi.Stretch(_root);
        }

        internal IEnumerable<object> Build()
        {
            var screen = _screen;

            RectTransform bar = ServerWidgets.TopBar(_root, L.T("个人信息"), screen.Back, screen.OpenSettings, out _, out _subtitle,
                out float rightInset);
            float height = LibraryTheme.Layout.CONTROL_HEIGHT;
            const float BUTTON_WIDTH = 212f;
            var resources = LibraryWidgets.PillButton("ResourceBackup", bar, L.T("资源备份"), screen.OpenResources, 154, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 23);
            LibraryWidgets.Place((RectTransform)resources.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-(rightInset + 2 * (BUTTON_WIDTH + 16f)), 0f), new Vector2(154, height));
            Button import = ServerWidgets.LabelledButton(bar, "Import", L.T("导入备份"), LibraryIcon.Download, screen.Import, BUTTON_WIDTH, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None);
            LibraryWidgets.Outline((Image)import.targetGraphic, height * 0.5f);
            LibraryWidgets.Place((RectTransform)import.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-rightInset, 0f),
                new Vector2(BUTTON_WIDTH, height));
            Button export = ServerWidgets.LabelledButton(bar, "Export", L.T("导出备份"), LibraryIcon.Export, screen.Export, BUTTON_WIDTH, height,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.None);
            LibraryWidgets.Place((RectTransform)export.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-(rightInset + BUTTON_WIDTH + 16f), 0f), new Vector2(BUTTON_WIDTH, height));

            float margin = LibraryTheme.Spacing.PAGE_MARGIN;
            RectTransform body = LibraryUi.CreateRect("Body", _root);
            LibraryWidgets.Inset(body, margin, 48f, margin, LibraryTheme.Layout.TOP_BAR_HEIGHT + 8f);

            yield return null;
            // ---------------------------------------------------------------- the player's card
            RectTransform left = LibraryUi.CreateRect("Left", body);
            left.anchorMin = Vector2.zero;
            left.anchorMax = new Vector2(0f, 1f);
            left.pivot = new Vector2(0f, 0.5f);
            left.offsetMin = Vector2.zero;
            left.offsetMax = new Vector2(LEFT_WIDTH, 0f);
            _leftGroup = left.gameObject.AddComponent<CanvasGroup>();
            _leftCard = left;
            RectTransform card = Card(left, "PlayerCard");
            Vector2 topLeft = new Vector2(0f, 1f);

            _avatar = new ProfileAvatarView(card, "Avatar", AVATAR_SIZE);
            LibraryWidgets.Place(_avatar.Root, topLeft, topLeft, new Vector2(PAD, -PAD), new Vector2(AVATAR_SIZE, AVATAR_SIZE));
            Image avatarHit = LibraryUi.CreateImage("Hit", _avatar.Root, Color.clear);
            avatarHit.raycastTarget = true;
            LibraryUi.Stretch(avatarHit.rectTransform);
            Button avatarButton = avatarHit.gameObject.AddComponent<Button>();
            avatarButton.targetGraphic = avatarHit;
            avatarButton.transition = Selectable.Transition.None;
            avatarButton.onClick.AddListener(screen.OpenEditor);
            LibraryPressFeedback.Attach(avatarHit.gameObject, _avatar.Root);

            float nameLeft = PAD + AVATAR_SIZE + 24f;
            _nickname = PackWidgets.UserLabel("Nickname", card, string.Empty, 42f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            Strip(_nickname.rectTransform, nameLeft, PAD, PAD + 2f, 56f);
            // The narrow card leaves a long nickname little room; it shrinks before it is cut.
            _nickname.enableAutoSizing = true;
            _nickname.fontSizeMin = 28f;
            _nickname.fontSizeMax = 42f;
            _meta = LibraryWidgets.Label("Meta", card, string.Empty, 19f, LibraryTheme.Colors.TextMuted);
            Strip(_meta.rectTransform, nameLeft, PAD, PAD + 60f, 28f);
            const float EDIT_WIDTH = 170f;
            const float EDIT_HEIGHT = 46f;
            Button edit = ServerWidgets.LabelledButton(card, "Edit", L.T("编辑资料"), LibraryIcon.User, screen.OpenEditor, EDIT_WIDTH, EDIT_HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, UiCue.None, 18f);
            LibraryWidgets.Outline((Image)edit.targetGraphic, EDIT_HEIGHT * 0.5f);
            LibraryWidgets.Place((RectTransform)edit.transform, topLeft, topLeft, new Vector2(nameLeft, -(PAD + 96f)),
                new Vector2(EDIT_WIDTH, EDIT_HEIGHT));

            yield return null;
            // The rule sits as far under the edit button as the ranking caption sits under the rule.
            float rankTop = PAD + AVATAR_SIZE + 54f;
            Divider(card, rankTop - 16f, true);
            TextMeshProUGUI rankCaption = LibraryWidgets.Label("RankingCaption", card, L.Keep("RANKING SCORE"), 20f,
                LibraryTheme.Colors.TextMuted, alignment: TextAlignmentOptions.CenterGeoAligned);
            LibraryUi.UseSpacedCondensedFont(rankCaption, -4f);
            LibraryWidgets.Place(rankCaption.rectTransform, topLeft, topLeft, new Vector2(PAD, -(rankTop + 8f)),
                new Vector2(BADGE_SIZE, 26f));
            float badgeTop = rankTop + 46f;
            _badge = new RankingBadge(card, BADGE_SIZE, animate: true);
            LibraryWidgets.Place(_badge.Root, topLeft, new Vector2(0.5f, 0.5f),
                new Vector2(PAD + BADGE_SIZE * 0.5f, -(badgeTop + BADGE_SIZE * 0.5f)), new Vector2(BADGE_SIZE, BADGE_SIZE));
            Image badgeHit = LibraryUi.CreateImage("Hit", _badge.Root, Color.clear);
            badgeHit.raycastTarget = true;
            LibraryUi.Stretch(badgeHit.rectTransform);
            Button badgeButton = badgeHit.gameObject.AddComponent<Button>();
            badgeButton.targetGraphic = badgeHit;
            badgeButton.transition = Selectable.Transition.None;
            badgeButton.onClick.AddListener(screen.OpenBadges);
            LibraryPressFeedback.Attach(badgeHit.gameObject, _badge.Root);
            float totalLeft = PAD + BADGE_SIZE + 26f;
            _total = LibraryWidgets.Label("Total", card, "0", 88f, LibraryTheme.Colors.TextPrimary);
            LibraryUi.UseCondensedFont(_total);
            _total.overflowMode = TextOverflowModes.Overflow;
            _total.alignment = TextAlignmentOptions.BottomLeft;
            Strip(_total.rectTransform, totalLeft - 4f, PAD, badgeTop - 14f, 96f);
            _tier = LibraryWidgets.Label("Tier", card, string.Empty, 24f, LibraryTheme.Colors.TextSecondary, FontStyles.Bold);
            Strip(_tier.rectTransform, totalLeft, PAD, badgeTop + 84f, 34f);
            LibraryUi.FitWidth(_tier);
            float nextTierTop = badgeTop + BADGE_SIZE + 18f;
            _nextTier = LibraryWidgets.Label("NextTier", card, string.Empty, 20f, LibraryTheme.Colors.TextSecondary);
            Strip(_nextTier.rectTransform, PAD, PAD, nextTierTop, 28f);

            yield return null;
            // The worn medals, from the bottom up: note, second slot, first slot, rule.
            _medalNote = LibraryWidgets.Label("MedalNote", card, string.Empty, 17f, LibraryTheme.Colors.TextMuted);
            // Low enough that the special medals' frames, which reach a quarter of a plate below it, stay clear.
            LibraryWidgets.BottomStrip(_medalNote.rectTransform, PAD, PAD, PAD - 20f, 26f);
            float medalTop = PAD + 28f;
            for (int i = Medal.SLOTS - 1; i >= 0; i--)
            {
                yield return null;
                _medals[i] = MedalSlot(card, i, medalTop);
                medalTop += MEDAL_HEIGHT + MEDAL_GAP;
            }

            // Clear of the top plate's peaks, which rise a quarter of a plate above it.
            Divider(card, medalTop - MEDAL_GAP + MEDAL_HEIGHT * 0.25f + 12f, false);

            yield return null;
            // ---------------------------------------------------------------- the lists
            RectTransform right = LibraryUi.CreateRect("Right", body);
            LibraryWidgets.Inset(right, LEFT_WIDTH + COLUMN_GAP, 0f, 0f, 0f);
            _rightGroup = right.gameObject.AddComponent<CanvasGroup>();
            _rightCard = right;
            RectTransform lists = Card(right, "ListCard");
            _tabs = new HomePageTabs(lists, new[] { "Best 30", L.T("全部历史") }, index => ShowTab((ProfileTab)index, true), 196f, TAB_HEIGHT, 21f);
            LibraryWidgets.Place(_tabs.Root, topLeft, topLeft, new Vector2(28f, -26f), _tabs.Root.sizeDelta);
            _summary = LibraryWidgets.Label("Summary", lists, string.Empty, 19f, LibraryTheme.Colors.TextMuted, FontStyles.Normal,
                TextAlignmentOptions.Right);
            LibraryWidgets.TopStrip(_summary.rectTransform, 460f, 34f, 26f, TAB_HEIGHT);
            _clearHistory = ServerWidgets.LabelledButton(lists, "ClearHistory", L.T("清空历史"), LibraryIcon.Trash,
                screen.RequestClearHistory, 178f, TAB_HEIGHT, LibraryTheme.Colors.DangerSurface, LibraryTheme.Colors.Danger, UiCue.None);
            LibraryWidgets.Place((RectTransform)_clearHistory.transform, Vector2.one, Vector2.one,
                new Vector2(-28f, -26f), new Vector2(178f, TAB_HEIGHT));

            RectTransform listArea = LibraryUi.CreateRect("ListArea", lists);
            LibraryWidgets.Inset(listArea, LIST_PAD, LIST_PAD, LIST_PAD, 26f + TAB_HEIGHT + 18f);
            PackWidgets.Scroll(listArea, out ScrollRect scroll);
            _list = VirtualListView.Attach(scroll,
                width => VirtualListLayout.Rows(width, ProfileRow.HEIGHT, 8f, 0f, 12f),
                CreateRow, BindRow, ReleaseRow);
            _status = new ServerStatusView(listArea);
            // A screenful of rows, one a frame: the first showing made them at once (~21 ms on a Dimensity 8100).
            while (_list.PrewarmCell(PREWARMED_ROWS)) yield return null;
        }

        /// <summary>More rows than the list can show at once; only the screenful is made.</summary>
        private const int PREWARMED_ROWS = 100;

        internal RectTransform Root => _root;

        internal ProfileTab Tab => _tab;

        /// <summary>Redraws everything from the screen's current snapshot.</summary>
        internal void Bind(bool keepScroll = false)
        {
            PlayerProfileSnapshot snapshot = _screen.Snapshot;
            Best30Snapshot best = snapshot?.Best30;
            int plays = _screen.HistoryCount;
            int charts = best?.Entries.Count ?? 0;
            long total = snapshot?.RankingScore ?? 0L;
            int tier = snapshot?.RankingTier ?? 0;
            bool readable = snapshot != null;

            _avatar.SetAvatar(snapshot?.Appearance.AvatarId ?? ProfileAvatars.DEFAULT_ID);
            _nickname.text = snapshot?.Appearance.Nickname ?? "—";
            _meta.text = readable ? L.T("本机档案") + "  ·  " + L.N("{1} 次游玩", "{1} 次游玩", plays, ProfileCopy.Number(plays)) : L.T("档案暂时无法读取");
            _badge.SetTier(tier);
            _total.text = readable ? ProfileCopy.Number(total) : "—";
            _tier.text = RankingTiers.Label(tier);
            RankingTiers.Paint(_tier, tier);
            _nextTier.text = best != null ? ProfileCopy.NextTier(total) : string.Empty;

            int owned = _screen.Medals.Count;
            for (int i = 0; i < _medals.Length; i++)
            {
                Medal worn = snapshot?.WornMedals[i];
                if (worn == null)
                {
                    _medals[i].SetEmpty(owned > 0 ? L.T("未佩戴奖牌") : L.T("未取得奖牌"));
                    continue;
                }

                _medals[i].SetLook(MedalLook.Of(worn));
                _medals[i].SetLocked(false);
            }

            _medalNote.text = owned > 0
                ? L.N("已取得 {0} 块奖牌，点按即可更换", "已取得 {0} 块奖牌，点按即可更换", owned)
                : L.T("奖牌来自段位挑战和部分成就");

            _tabs.SetLabel(0, "Best 30  " + Count(charts));
            _tabs.SetLabel(1, L.T("全部历史") + "  " + Count(plays));
            if (best != null && SumOfEntries(best) != best.Total)
            {
                // The page shows both numbers; they must agree (one contribution per chart).
                Debug.LogWarning("[Profile] Best 30 entries add up to " + SumOfEntries(best) + " but the total is " + best.Total + ".");
            }

            ShowTab(_tab, keepScroll);
        }

        /// <summary>Shows a list; <paramref name="keepScroll"/> false starts it from the top.</summary>
        internal void ShowTab(ProfileTab tab, bool keepScroll)
        {
            bool changed = tab != _tab;
            _tab = tab;
            _tabs.Apply((int)tab);
            if (changed)
            {
                UiSound.Play(UiCue.Select);
            }

            PlayerProfileSnapshot snapshot = _screen.Snapshot;
            bool historyTab = tab == ProfileTab.History;
            _subtitle.text = historyTab && _screen.HistoryCount > 0
                ? L.T("长按一条记录即可删除。清空全部历史前，请先导出备份。")
                : L.T("头像、昵称与游玩记录都保存在本机，可以导出备份");
            // Always tappable: without a backup the card it opens asks for one.
            _clearHistory.gameObject.SetActive(historyTab && snapshot != null && _screen.HistoryCount > 0);
            LibraryWidgets.TopStrip(_summary.rectTransform, 436f, historyTab ? 222f : 34f, 26f, TAB_HEIGHT);
            if (snapshot == null)
            {
                _summary.text = string.Empty;
                _list.SetItemCount(0);
                _status.ShowError(_screen.LoadError ?? L.T("档案暂时无法读取"), _screen.Reload);
                return;
            }

            int count;
            if (tab == ProfileTab.Best30)
            {
                count = snapshot.Best30.Entries.Count;
                _summary.text = count == 0
                    ? L.T("每张谱面只取最高的一次，最多 30 张")
                    : L.N("{0} 张谱面合计 {1}", "{0} 张谱面合计 {1}", count, ProfileCopy.Number(SumOfEntries(snapshot.Best30)))
                        + "  ·  " + L.T("每张取最高一次");
            }
            else
            {
                count = _screen.HistoryCount;
                _summary.text = count == 0 ? string.Empty : _screen.HistoryBackedUp ? L.T("已备份") : L.T("待备份");
            }

            _list.SetItemCount(count, keepScroll && !changed);
            if (count > 0)
            {
                _status.Hide();
            }
            else if (tab == ProfileTab.Best30)
            {
                _status.ShowMessage(L.T("还没有计入 Best 30 的成绩\n手动通关 Ranked 谱面并达到 C 级，即可获得积分"));
            }
            else
            {
                _status.ShowMessage(L.T("还没有游玩记录"));
            }
        }

        /// <summary>The two cards rise in one after the other, as the page comes up.</summary>
        private bool _listPending;

        /// <summary>
        /// The list's rows are bound one a frame from here on, by <see cref="ContinueListBinding"/>: its card rises
        /// 0.1 s after the page, and binding a screenful in the page's first frame took ~14 ms on a Dimensity 8100.
        /// </summary>
        internal void DeferListBinding()
        {
            _list.DeferBinding = true;
            _listPending = true;
        }

        /// <summary>Binds the next row of a deferred list; call once a frame.</summary>
        internal void ContinueListBinding()
        {
            if (!_listPending) return;
            bool done;
            using (FrameSpans.Measure("profile.row")) done = _list.BindNextVisibleCell();
            if (!done) return;
            _list.DeferBinding = false;
            _listPending = false;
        }

        internal void PlayEnter()
        {
            _enter.TryCancel();
            _enter = LMotion.Create(0f, 1f, 0.62f)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() => ApplyEnter(1f))
                .WithOnCancel(() => ApplyEnter(1f))
                .Bind(ApplyEnter);
        }

        public void Dispose()
        {
            _enter.TryCancel();
            _status?.Dispose();
            foreach (MedalPlate medal in _medals) medal?.Dispose();
        }

        private void ApplyEnter(float time)
        {
            Rise(_leftCard, _leftGroup, HomeMotion.Span(time, 0.02f, 0.45f, Ease.OutCubic));
            Rise(_rightCard, _rightGroup, HomeMotion.Span(time, 0.1f, 0.45f, Ease.OutCubic));
        }

        private static void Rise(RectTransform rect, CanvasGroup group, float progress)
        {
            group.alpha = progress;
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, -36f * (1f - progress));
        }

        // ---------------------------------------------------------------- rows

        private RectTransform CreateRow(RectTransform content)
        {
            var row = new ProfileRow(content);
            row.Hold.LongPressed = _screen.RequestDeleteHistory;
            _rows[row.Root] = row;
            return row.Root;
        }

        private void ReleaseRow(RectTransform cell)
        {
            if (_rows.TryGetValue(cell, out ProfileRow row))
            {
                row.Index = -1;
                row.Hold.Bind(null);
                row.Version++;
            }
        }

        private void BindRow(RectTransform cell, int index)
        {
            ProfileRow row = _rows[cell];
            row.Index = index;
            row.Version++;
            if (_tab == ProfileTab.Best30)
            {
                BindBest(row, index);
            }
            else
            {
                BindHistory(row, index);
            }
        }

        private void BindBest(ProfileRow row, int index)
        {
            IReadOnlyList<Best30Entry> entries = _screen.Snapshot?.Best30.Entries;
            if (entries == null || index >= entries.Count)
            {
                row.SetMissing();
                return;
            }

            Best30Entry entry = entries[index];
            CustomMusicScorePlayHistoryRecord play = entry.Play;
            Color32 lead = index < _podium.Length ? _podium[index] : LibraryTheme.Colors.TextMuted;
            row.SetLead((index + 1).ToString(CultureInfo.InvariantCulture), null, lead, index < 3 ? 44f : 36f);
            string when = DateTimeOffset.TryParse(play.PlayedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal,
                out DateTimeOffset played) ? "  ·  " + HomeScreen.DescribeWhen(played) : string.Empty;
            row.SetSong(ProfileCopy.Title(play), ProfileCopy.Difficulty(play), ProfileCopy.DifficultyColor(play),
                ProfileCopy.Number(play.TotalScore) + when);
            row.SetTag(ProfileCopy.AwardTag(entry.Award), ProfileCopy.AwardColor(entry.Award));
            row.SetValue(ProfileCopy.Number(entry.Points), LibraryTheme.Colors.TextPrimary, L.T("积分"), LibraryTheme.Colors.TextMuted);
            _screen.RequestJacket(play.ScoreKey, row);
        }

        private void BindHistory(ProfileRow row, int index)
        {
            CustomMusicScorePlayHistoryRecord play = _screen.HistoryAt(index);
            row.Hold.Bind(play);
            if (play == null)
            {
                row.SetMissing();
                return;
            }

            ProfileCopy.TryWhen(play, out string date, out string time);
            row.SetLead(date, time, LibraryTheme.Colors.TextSecondary, date.Length > 5 ? 22f : 30f);
            string mode = ProfileCopy.IsAuto(play) ? LibraryModes.AutoTitle : LibraryModes.ManualTitle;
            string combo = play.TotalComboCount > 0
                ? "  ·  " + L.T("连击 {0} / {1}", ProfileCopy.Number(play.MaxCombo), ProfileCopy.Number(play.TotalComboCount))
                : string.Empty;
            row.SetSong(ProfileCopy.Title(play), ProfileCopy.Difficulty(play), ProfileCopy.DifficultyColor(play), mode + combo);
            string tag = ProfileCopy.EndTag(play, out Color32 tagColor);
            row.SetTag(tag, tagColor);

            string caption;
            Color32 captionColor;
            if (_screen.TryStanding(play.RecordId, out int position, out long points))
            {
                caption = L.T("Best 30 · 第 {0} 名", position) + " · " + L.N("{1} 积分", "{1} 积分", points, ProfileCopy.Number(points));
                captionColor = _standing;
            }
            else
            {
                caption = ProfileCopy.HistoryNote(play);
                captionColor = LibraryTheme.Colors.TextMuted;
            }

            bool finished = play.EndReason == PlayResultKind.Completed && !ProfileCopy.IsAuto(play);
            row.SetValue(ProfileCopy.Number(play.TotalScore), finished ? LibraryTheme.Colors.TextPrimary : LibraryTheme.Colors.TextSecondary,
                caption, captionColor);
            _screen.RequestJacket(play.ScoreKey, row);
        }

        // ---------------------------------------------------------------- building

        private MedalPlate MedalSlot(RectTransform card, int slot, float bottom)
        {
            var plate = new MedalPlate(card, "Medal" + slot, new Vector2(MEDAL_WIDTH, MEDAL_HEIGHT), shadow: false);
            // Centered in the card, whatever its width.
            Vector2 bottomCenter = new Vector2(0.5f, 0f);
            LibraryWidgets.Place(plate.Root, bottomCenter, bottomCenter, new Vector2(0f, bottom), plate.Root.sizeDelta);
            Image hit = LibraryUi.CreateImage("Hit", plate.Root, Color.clear);
            hit.raycastTarget = true;
            LibraryUi.Stretch(hit.rectTransform);
            Button button = hit.gameObject.AddComponent<Button>();
            button.targetGraphic = hit;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => _screen.OpenMedals(slot));
            LibraryPressFeedback.Attach(hit.gameObject, plate.Root, 0.985f);
            return plate;
        }

        /// <summary>The page's own card: a raised surface with the home cards' light from above.</summary>
        private static RectTransform Card(RectTransform parent, string name)
        {
            RectTransform root = LibraryUi.CreateRect(name, parent);
            LibraryUi.Stretch(root);
            LibraryWidgets.Shadow(root, CARD_RADIUS, LibraryTheme.CoverShadow.BLUR, LibraryTheme.CoverShadow.DROP, LibraryTheme.CoverShadow.OPACITY);
            Image surface = LibraryWidgets.Panel("Surface", root, CARD_RADIUS, HomeTheme.Colors.Card);
            LibraryUi.Stretch(surface.rectTransform);
            surface.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            Image highlight = LibraryWidgets.Shape("Highlight", surface.transform, HomeShapes.FadeUp(), HomeTheme.Colors.CardHighlight);
            highlight.type = Image.Type.Simple;
            LibraryWidgets.TopStrip(highlight.rectTransform, 0f, 0f, 0f, 140f);
            RectTransform content = LibraryUi.CreateRect("Content", surface.transform);
            LibraryUi.Stretch(content);
            LibraryWidgets.Outline(surface, CARD_RADIUS, root);
            return content;
        }

        private static void Divider(RectTransform card, float offset, bool fromTop)
        {
            Image line = LibraryUi.CreateImage("Divider", card, LibraryTheme.Colors.Hairline);
            line.raycastTarget = false;
            if (fromTop)
            {
                LibraryWidgets.TopStrip(line.rectTransform, PAD, PAD, offset, 1f);
            }
            else
            {
                LibraryWidgets.BottomStrip(line.rectTransform, PAD, PAD, offset, 1f);
            }
        }

        private static void Strip(RectTransform rect, float left, float right, float top, float height) =>
            LibraryWidgets.TopStrip(rect, left, right, top, height);

        private static string Count(int value) =>
            "<color=#9AA6B5>" + value.ToString(CultureInfo.InvariantCulture) + "</color>";

        private static long SumOfEntries(Best30Snapshot best)
        {
            long sum = 0;
            foreach (Best30Entry entry in best.Entries)
            {
                sum += entry.Points;
            }

            return sum;
        }
    }
}
