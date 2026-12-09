using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using LitMotion;
using LitMotion.Extensions;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// One level as a wide card, the way the Sonolus app lists items. The cover is dressed like
    /// a library grid tile: difficulty and level in its bottom-right corner, AP / FC of the
    /// downloaded copy in its bottom-left corner and a mark in the top-right corner when the
    /// level is in the library. Beside it: the author, the engine and the RANKED tag on top, then
    /// the title, the artists and the server's tags centered under one another. The section
    /// lists and the paged list share it. Everything it shows comes from the list response and
    /// local records; a card never asks the server for more.
    /// </summary>
    internal sealed class SonolusLevelCard
    {
        internal const float HEIGHT = 220f;

        private const float PADDING = 16f;
        private const float COVER_SIZE = HEIGHT - PADDING * 2f;
        private const float CORNER = 8f;
        private const float CORNER_CHIP_HEIGHT = 28f;
        private const float CORNER_CHIP_PADDING = 10f;
        private const float CORNER_CHIP_GAP = 8f;
        private const float TEXT_GAP = 24f;
        private const float TEXT_RIGHT = 24f;
        private const float TOP_LINE = 18f;
        private const float TOP_LINE_HEIGHT = 28f;
        private const float TAG_HEIGHT = 34f;
        private const float TAG_GAP = 10f;
        private const int MAX_TAGS = 4;
        private const float ENTER_OFFSET = 14f;
        private const float PRESS_SCALE = 0.985f;

        private static Color32 CornerBackground => HomeTheme.Colors.WithAlpha(LibraryTheme.Colors.Ground, 220);

        private readonly Image _cover;
        private readonly RectTransform _corner;
        private readonly TextMeshProUGUI _difficulty;
        private readonly TextMeshProUGUI _level;
        private readonly LibraryAwardBadge _award;
        private readonly GameObject _installed;
        private readonly TextMeshProUGUI _author;
        private readonly TextMeshProUGUI _engine;
        private readonly LibraryRankedTag _ranked;
        private readonly TextMeshProUGUI _title;
        private readonly TextMeshProUGUI _artists;
        private readonly RectTransform _tags;
        private readonly TagChip[] _tagChips = new TagChip[MAX_TAGS];
        private readonly CanvasGroup _group;
        private int _tagCount;
        private CancellationTokenSource _coverLoad;
        private SonolusServerAddress _coverServer;
        private RemoteCovers _covers;
        private SonolusSrl _shownCover;
        private bool _coverAttempted;
        private MotionHandle _enter;

        internal SonolusLevelCard(RectTransform parent, Action<SonolusLevelCard> onClick)
        {
            Root = LibraryUi.CreateRect("Level", parent);
            Body = LibraryUi.CreateRect("Body", Root);
            LibraryUi.Stretch(Body);
            _group = Body.gameObject.AddComponent<CanvasGroup>();
            Image hit = Root.gameObject.AddComponent<Image>();
            hit.color = new Color32(0, 0, 0, 0);
            Button button = Root.gameObject.AddComponent<Button>();
            button.targetGraphic = hit;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => onClick(this));
            LibraryPressFeedback.Attach(Root.gameObject, Body, PRESS_SCALE);

            Image background = LibraryWidgets.Panel("Background", Body, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Surface);
            LibraryUi.Stretch(background.rectTransform);
            Image ring = LibraryWidgets.Shape("Ring", Body, LibraryShapes.Ring(LibraryTheme.Radius.ROW, 1f), LibraryTheme.Colors.Overlay(13));
            LibraryUi.Stretch(ring.rectTransform);

            RectTransform holder = BuildCover(out _cover);
            Image corner = LibraryWidgets.Panel("Difficulty", holder, LibraryTheme.Radius.CHIP, CornerBackground);
            _corner = corner.rectTransform;
            LibraryWidgets.Place(_corner, Vector2.right, Vector2.right, new Vector2(-CORNER, CORNER), new Vector2(COVER_SIZE, CORNER_CHIP_HEIGHT));
            _difficulty = LibraryWidgets.Label("Label", corner.transform, string.Empty, LibraryTheme.FontSize.CAPTION,
                LibraryTheme.Colors.TextSecondary, FontStyles.Bold);
            LibraryUi.UseSpacedCondensedFont(_difficulty, 0f);
            _level = LibraryWidgets.Label("Level", corner.transform, string.Empty, 20f, LibraryTheme.Colors.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Right);
            LibraryUi.UseCondensedFont(_level);
            _level.overflowMode = TextOverflowModes.Overflow;

            // Pinned by its corner, so it stays put when the badge resizes to its letters.
            _award = new LibraryAwardBadge(holder, CORNER_CHIP_HEIGHT, LibraryTheme.Radius.CHIP);
            LibraryWidgets.Place(_award.Root, Vector2.zero, Vector2.zero, new Vector2(CORNER, CORNER), _award.Root.sizeDelta);

            Image mark = LibraryWidgets.Panel("Installed", holder, LibraryTheme.Radius.Pill(30f), CornerBackground);
            LibraryWidgets.Place(mark.rectTransform, Vector2.one, Vector2.one, new Vector2(-CORNER, -CORNER), new Vector2(30f, 30f));
            LibraryWidgets.Icon(mark.transform, LibraryIcon.Check, LibraryTheme.Colors.Success, 20f);
            _installed = mark.gameObject;

            float textLeft = PADDING + COVER_SIZE + TEXT_GAP;
            _author = ServerWidgets.ServerLabel("Author", Body, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            _engine = ServerWidgets.ServerLabel("Engine", Body, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Right);
            _engine.overflowMode = TextOverflowModes.Overflow;
            _ranked = new LibraryRankedTag(Body, TOP_LINE_HEIGHT, 15f, LibraryTheme.Colors.RankedSurface);
            LibraryWidgets.Place(_ranked.Root, Vector2.one, Vector2.one, new Vector2(-TEXT_RIGHT, -TOP_LINE), _ranked.Root.sizeDelta);

            _title = ServerWidgets.ServerLabel("Title", Body, string.Empty, 34f, LibraryTheme.Colors.TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Center);
            LibraryWidgets.TopStrip(_title.rectTransform, textLeft, TEXT_RIGHT, 56f, 46f);
            _artists = ServerWidgets.ServerLabel("Artists", Body, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextSecondary,
                FontStyles.Normal, TextAlignmentOptions.Center);
            LibraryWidgets.TopStrip(_artists.rectTransform, textLeft, TEXT_RIGHT, 106f, 28f);

            _tags = LibraryUi.CreateRect("Tags", Body);
            LibraryWidgets.TopStrip(_tags, textLeft, TEXT_RIGHT, 154f, TAG_HEIGHT);
            for (int i = 0; i < MAX_TAGS; i++)
            {
                _tagChips[i] = new TagChip(_tags);
            }

            // The width is known only once the list or the section sizes the card.
            _tags.gameObject.AddComponent<SonolusLevelCardResize>().Resized += LayoutTags;
        }

        internal RectTransform Root { get; }
        internal RectTransform Body { get; }
        internal SonolusLevel Level { get; private set; }
        internal bool IsCoverLoading => _coverLoad != null;

        /// <param name="installed">The level is in the library.</param>
        /// <param name="badge">AP, FC or empty: what <see cref="LibraryModel.ClearBadge"/> says of the downloaded copy.</param>
        internal void Bind(SonolusSession session, SonolusLevel level, RemoteCovers covers, bool installed, string badge)
        {
            CancelCover();
            KillEnter();
            Level = level;
            _coverServer = session.Address;
            _covers = covers;
            _shownCover = level.Cover;
            _coverAttempted = false;
            _title.text = level.Title;
            _artists.text = level.Artists;
            _author.text = level.Author;
            SetLocalState(installed, badge);
            BindCorner(level);
            BindTopLine(session.Address, level);
            BindTags(session.Address, level);
            LayoutTags();

            _cover.enabled = false;
            _cover.sprite = null;
            _group.alpha = 1f;
            if (level.Cover != null && covers != null && covers.TryGetLoaded(session.Address, level.Cover, out JacketThumbnail loaded))
            {
                ShowCover(loaded);
                _coverAttempted = true;
            }
        }

        /// <summary>
        /// Starts loading the cover when the card is on screen and scrolling has settled;
        /// cancels any in-flight request once it leaves the viewport or while scrolling fast.
        /// </summary>
        internal void SetCoverVisible(bool visible)
        {
            if (!visible)
            {
                CancelCover();
                return;
            }

            if (_cover.enabled || _coverAttempted || _coverLoad != null || _shownCover == null || _covers == null || _coverServer == null)
            {
                return;
            }

            if (_covers.TryGetLoaded(_coverServer, _shownCover, out JacketThumbnail loaded))
            {
                ShowCover(loaded);
                _coverAttempted = true;
                return;
            }

            _coverLoad = new CancellationTokenSource();
            LoadCoverAsync(_coverServer, _shownCover, _covers, _coverLoad.Token).Forget();
        }

        /// <summary>Redraws what the library knows of the level: downloaded or not, and its AP / FC.</summary>
        internal void SetLocalState(bool installed, string badge)
        {
            _installed.SetActive(installed);
            _award.Show(badge);
        }

        internal void PlayEnter(float delay)
        {
            KillEnter();
            _group.alpha = 0f;
            Body.anchoredPosition = new Vector2(0f, -ENTER_OFFSET);
            _enter = LSequence.Create()
                .AppendInterval(delay)
                .Append(LMotion.Create(0f, 1f, LibraryTheme.Motion.STANDARD).WithEase(LibraryTheme.Motion.FADE_EASE).BindToAlpha(_group))
                .Join(LMotion.Create(-ENTER_OFFSET, 0f, LibraryTheme.Motion.STANDARD).WithEase(LibraryTheme.Motion.ENTER_EASE).BindToAnchoredPositionY(Body))
                .Run();
        }

        internal void Release()
        {
            CancelCover();
            KillEnter();
            _cover.sprite = null;
            _cover.enabled = false;
            Level = null;
            _coverServer = null;
            _covers = null;
            _shownCover = null;
            _coverAttempted = false;
        }

        // ---------------------------------------------------------------- building

        private RectTransform BuildCover(out Image cover)
        {
            float radius = LibraryTheme.Radius.COVER_SMALL;
            RectTransform holder = LibraryUi.CreateRect("Holder", Body);
            LibraryWidgets.Place(holder, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(PADDING, 0f), new Vector2(COVER_SIZE, COVER_SIZE));
            Image frame = LibraryWidgets.Panel("Cover", holder, radius, LibraryTheme.Colors.CoverPlaceholder);
            LibraryUi.Stretch(frame.rectTransform);
            frame.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            Image placeholder = LibraryWidgets.Icon(frame.transform, LibraryIcon.Wave, LibraryTheme.Colors.SurfaceSelected, 56f);
            placeholder.name = "Placeholder";
            cover = LibraryUi.CreateImage("Jacket", frame.transform, Color.white);
            cover.raycastTarget = false;
            cover.enabled = false;
            LibraryUi.Stretch(cover.rectTransform);
            Image ring = LibraryWidgets.Shape("Ring", holder, LibraryShapes.Ring(radius, 1f), LibraryTheme.Colors.Control);
            LibraryUi.Stretch(ring.rectTransform);
            return holder;
        }

        // ---------------------------------------------------------------- binding

        /// <summary>
        /// The corner chip as the library's grid draws it: the difficulty a tag names, in its own
        /// color, then the level. A level whose tags name no difficulty reads "LV" instead.
        /// </summary>
        private void BindCorner(SonolusLevel level)
        {
            string difficulty = null;
            IReadOnlyList<SonolusTag> tags = level.Tags;
            for (int i = 0; tags != null && i < tags.Count && difficulty == null; i++)
            {
                difficulty = SonolusLevelInstaller.DifficultyNamed(tags[i].Title);
            }

            _difficulty.text = difficulty != null ? difficulty.ToUpperInvariant() : "LV";
            _difficulty.color = difficulty != null ? LibraryTheme.Colors.Difficulty(difficulty) : LibraryTheme.Colors.TextSecondary;
            _level.text = level.RatingText;

            float levelWidth = Mathf.Ceil(_level.GetPreferredValues(_level.text).x);
            float difficultyWidth = Mathf.Ceil(_difficulty.GetPreferredValues(_difficulty.text).x);
            float width = Mathf.Min(COVER_SIZE - CORNER * 2f,
                CORNER_CHIP_PADDING * 2f + difficultyWidth + CORNER_CHIP_GAP + levelWidth);
            _corner.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            LibraryWidgets.Inset(_difficulty.rectTransform, CORNER_CHIP_PADDING, 0f, CORNER_CHIP_PADDING + levelWidth + CORNER_CHIP_GAP, 0f);
            LibraryWidgets.Inset(_level.rectTransform, width - CORNER_CHIP_PADDING - levelWidth, 0f, CORNER_CHIP_PADDING, 0f);
        }

        /// <summary>From the right: RANKED when the level plays Ranked, the engine, and the author filling the rest.</summary>
        private void BindTopLine(SonolusServerAddress server, SonolusLevel level)
        {
            bool ranked = ChartRankCache.IsRankedLevel(server, level);
            _ranked.Show(ranked);
            float right = ranked ? TEXT_RIGHT + _ranked.Width + LibraryTheme.Spacing.M : TEXT_RIGHT;

            string engine = level.EngineTitle ?? level.EngineName;
            bool hasEngine = !string.IsNullOrEmpty(engine);
            _engine.gameObject.SetActive(hasEngine);
            if (hasEngine)
            {
                _engine.text = engine;
                // Unsupported engines are named in the warning color; the detail page says why.
                _engine.color = SonolusLevelInstaller.IsSupported(level, out _) ? LibraryTheme.Colors.TextMuted : LibraryTheme.Colors.Warning;
                float width = Mathf.Ceil(_engine.GetPreferredValues(engine).x) + 2f;
                LibraryWidgets.Place(_engine.rectTransform, Vector2.one, Vector2.one, new Vector2(-right, -TOP_LINE),
                    new Vector2(width, TOP_LINE_HEIGHT));
                right += width + LibraryTheme.Spacing.M;
            }

            LibraryWidgets.TopStrip(_author.rectTransform, PADDING + COVER_SIZE + TEXT_GAP, right, TOP_LINE, TOP_LINE_HEIGHT);
        }

        /// <summary>
        /// The server's tags as sent, UntitledCharts' staff ratings named the way the detail page
        /// names them. The difficulty is on the cover and RANKED on the top line, so neither repeats here.
        /// </summary>
        private void BindTags(SonolusServerAddress server, SonolusLevel level)
        {
            _tagCount = 0;
            IReadOnlyList<SonolusTag> tags = level.Tags;
            for (int i = 0; tags != null && i < tags.Count && _tagCount < MAX_TAGS; i++)
            {
                SonolusTag tag = tags[i];
                if (SonolusLevelInstaller.DifficultyNamed(tag.Title) != null)
                {
                    continue;
                }

                string rating = ChartRankCache.StaffRating(tag);
                string text = rating ?? SonolusText.Localize(tag.Title, server);
                LibraryIcon? icon = rating != null ? LibraryIcon.Trophy : ServerWidgets.IconFor(tag.Icon);
                if (string.IsNullOrEmpty(text) && !icon.HasValue)
                {
                    continue;
                }

                _tagChips[_tagCount++].Show(text ?? string.Empty, icon);
            }

            for (int i = _tagCount; i < MAX_TAGS; i++)
            {
                _tagChips[i].Hide();
            }
        }

        /// <summary>Centers the tags on their line; the ones that do not fit stay hidden.</summary>
        private void LayoutTags()
        {
            float limit = _tags.rect.width;
            if (limit <= 0f)
            {
                return;
            }

            float total = 0f;
            int fitting = 0;
            for (int i = 0; i < _tagCount; i++)
            {
                float width = _tagChips[i].NaturalWidth;
                float next = fitting == 0 ? width : total + TAG_GAP + width;
                if (fitting > 0 && next > limit)
                {
                    break;
                }

                total = Mathf.Min(next, limit);
                fitting++;
            }

            float x = (limit - total) * 0.5f;
            for (int i = 0; i < _tagCount; i++)
            {
                TagChip chip = _tagChips[i];
                chip.SetVisible(i < fitting);
                if (i >= fitting)
                {
                    continue;
                }

                float width = chip.Fit(limit);
                chip.Root.anchoredPosition = new Vector2(x, 0f);
                x += width + TAG_GAP;
            }
        }

        // ---------------------------------------------------------------- cover

        private async UniTaskVoid LoadCoverAsync(SonolusServerAddress server, SonolusSrl cover, RemoteCovers covers, CancellationToken cancellationToken)
        {
            try
            {
                JacketThumbnail thumbnail = await covers.LoadAsync(server, cover, false, cancellationToken);
                if (!cancellationToken.IsCancellationRequested && ReferenceEquals(_shownCover, cover))
                {
                    _coverAttempted = true;
                    DisposeCoverLoad();
                    ShowCover(thumbnail);
                }
            }
            catch (OperationCanceledException)
            {
                // Recycled, scrolled off screen, or closed before the cover arrived.
            }
            catch (Exception exception)
            {
                // RemoteCovers turns a bad cover into a placeholder; this is a gap, so it is logged and
                // the card keeps its placeholder rather than asking again.
                Debug.LogException(exception);
                if (ReferenceEquals(_shownCover, cover))
                {
                    _coverAttempted = true;
                    DisposeCoverLoad();
                }
            }
        }

        private void ShowCover(JacketThumbnail thumbnail)
        {
            _cover.sprite = thumbnail.Sprite;
            _cover.enabled = thumbnail.Sprite != null;
        }

        private void DisposeCoverLoad()
        {
            if (_coverLoad == null)
            {
                return;
            }

            _coverLoad.Dispose();
            _coverLoad = null;
        }

        private void CancelCover()
        {
            if (_coverLoad == null)
            {
                return;
            }

            _coverLoad.Cancel();
            _coverLoad.Dispose();
            _coverLoad = null;
        }

        private void KillEnter()
        {
            _enter.TryCancel();
            _enter = default;
            _group.alpha = 1f;
            Body.anchoredPosition = Vector2.zero;
        }

        /// <summary>
        /// One pooled tag on the card: a pill sized to its text, with an optional icon in front.
        /// Rebinding only changes its text and icon, so scrolling makes no objects.
        /// </summary>
        private sealed class TagChip
        {
            private const float PAD = TAG_HEIGHT * 0.42f;
            private const float ICON_SIZE = TAG_HEIGHT * 0.5f;
            private const float ICON_GAP = 6f;

            private readonly Image _glyph;
            private readonly TextMeshProUGUI _label;
            private bool _hasIcon;
            private bool _bound;

            internal TagChip(Transform parent)
            {
                Image panel = LibraryWidgets.Panel("Tag", parent, LibraryTheme.Radius.Pill(TAG_HEIGHT), LibraryTheme.Colors.Control);
                Root = panel.rectTransform;
                Root.anchorMin = new Vector2(0f, 0.5f);
                Root.anchorMax = new Vector2(0f, 0.5f);
                Root.pivot = new Vector2(0f, 0.5f);
                _glyph = LibraryWidgets.Icon(Root, LibraryIcon.Tag, LibraryTheme.Colors.TextSecondary, ICON_SIZE);
                LibraryWidgets.Place(_glyph.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(PAD - 2f, 0f),
                    new Vector2(ICON_SIZE, ICON_SIZE));
                _label = ServerWidgets.ServerLabel("Label", Root, string.Empty, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextSecondary,
                    FontStyles.Bold);
                Root.gameObject.SetActive(false);
            }

            internal RectTransform Root { get; }

            /// <summary>The width that shows the whole text.</summary>
            internal float NaturalWidth { get; private set; }

            internal void Show(string text, LibraryIcon? icon)
            {
                _bound = true;
                _label.text = text;
                _hasIcon = icon.HasValue;
                _glyph.enabled = _hasIcon;
                if (_hasIcon)
                {
                    _glyph.sprite = LibraryShapes.Icon(icon.Value);
                }

                float textWidth = text.Length == 0 ? 0f : Mathf.Ceil(_label.GetPreferredValues(text).x) + 1f;
                NaturalWidth = TextLeft + textWidth + (text.Length == 0 ? PAD - ICON_GAP : PAD);
            }

            internal void Hide()
            {
                _bound = false;
                Root.gameObject.SetActive(false);
            }

            internal void SetVisible(bool visible) => Root.gameObject.SetActive(_bound && visible);

            /// <summary>Sizes the chip to its text, or to <paramref name="limit"/> with an ellipsis; returns the width.</summary>
            internal float Fit(float limit)
            {
                bool clamped = NaturalWidth > limit;
                float width = clamped ? limit : NaturalWidth;
                _label.overflowMode = clamped ? TextOverflowModes.Ellipsis : TextOverflowModes.Overflow;
                Root.sizeDelta = new Vector2(width, TAG_HEIGHT);
                LibraryWidgets.Inset(_label.rectTransform, TextLeft, 0f, PAD - 2f, 0f);
                return width;
            }

            private float TextLeft => _hasIcon ? PAD + ICON_SIZE + ICON_GAP : PAD;
        }
    }

    /// <summary>Tells a <see cref="SonolusLevelCard"/> that its tag line changed width.</summary>
    internal sealed class SonolusLevelCardResize : MonoBehaviour
    {
        internal event Action Resized;

        private void OnRectTransformDimensionsChange() => RaiseResized();

        private void RaiseResized() => Resized?.Invoke();
    }
}
