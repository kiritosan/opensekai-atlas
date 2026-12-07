using System;
using LitMotion;
using OpenSekai.Shared.UI;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Design tokens of the library page: every color, size, radius and animation timing the page
    /// uses comes from here, so the look is tuned in one place. Sizes are in canvas units at the
    /// 1920×1080 reference resolution. The colors a theme changes are views onto the preset in use
    /// (<see cref="UiTheme.Current"/>).
    /// </summary>
    internal static class LibraryTheme
    {
        internal static class Colors
        {
            // What a theme changes: read from the preset in use, never cached in a static field.
            internal static Color32 Ground => UiTheme.Current.Ground;
            internal static Color32 Surface => UiTheme.Current.Surface;
            internal static Color32 SurfaceSelected => UiTheme.Current.SurfaceSelected;
            internal static Color32 SurfaceRaised => UiTheme.Current.SurfaceRaised;
            internal static Color32 Control => UiTheme.Current.Control;
            internal static Color32 ControlActive => UiTheme.Current.ControlActive;
            internal static Color32 Hairline => UiTheme.Current.Hairline;
            internal static Color32 CoverPlaceholder => UiTheme.Current.CoverPlaceholder;

            /// <summary>A card that lets the page's glow through: the record card, the chart details.</summary>
            internal static Color32 CardGlass => UiTheme.Current.CardGlass;

            internal static Color32 TextPrimary => UiTheme.Current.TextPrimary;
            internal static Color32 TextSecondary => UiTheme.Current.TextSecondary;
            internal static Color32 TextMuted => UiTheme.Current.TextMuted;
            internal static Color32 TextOnAccent => UiTheme.Current.TextOnAccent;
            internal static Color32 Warning => UiTheme.Current.Warning;
            internal static Color32 Danger => UiTheme.Current.Danger;
            internal static Color32 DangerSurface => UiTheme.Current.DangerSurface;
            internal static Color32 Success => UiTheme.Current.Success;

            /// <summary>Dims the page under a modal card.</summary>
            internal static Color32 Scrim => UiTheme.Current.Scrim;

            /// <summary>Accent used until a jacket supplies its own.</summary>
            internal static Color32 DefaultAccent => UiTheme.Current.Accent;

            /// <summary>Selected text in an input field.</summary>
            internal static Color32 Selection => UiTheme.Current.Selection;

            /// <summary>The lifting color (white on a dark ground) at <paramref name="alpha"/>: tracks, rings, faint fills.</summary>
            internal static Color32 Overlay(byte alpha) => UiTheme.Current.OverlayAt(alpha);

            /// <summary>The darkening color at <paramref name="alpha"/>: shadows, dimming over a picture.</summary>
            internal static Color32 Shade(byte alpha) => UiTheme.Current.ShadeAt(alpha);

            // What stays the same under every theme: colors that carry a meaning of their own.

            /// <summary>ALL PERFECT runs pink to violet to cyan. The result page and the library badges share it.</summary>
            internal static readonly Color32[] AllPerfectStops =
            {
                new Color32(255, 146, 214, 255),
                new Color32(186, 158, 255, 255),
                new Color32(112, 224, 255, 255)
            };
            internal static readonly Color32 AllPerfectGlow = new Color32(206, 150, 255, 100);
            internal static readonly Color32 AllPerfectInk = new Color32(36, 18, 58, 255);

            /// <summary>FULL COMBO is a gold ramp, light at the top.</summary>
            internal static readonly Color32 FullComboTop = new Color32(255, 238, 176, 255);
            internal static readonly Color32 FullComboBottom = new Color32(255, 176, 84, 255);
            internal static readonly Color32 FullComboGlow = new Color32(255, 190, 96, 90);
            internal static readonly Color32 FullComboInk = new Color32(74, 38, 4, 255);

            /// <summary>
            /// One color per judgement grade, PERFECT to MISS. Every page that lists the five grades
            /// names them in these, so a grade is told by its color before its name is read.
            /// </summary>
            internal static readonly Color32[] Judgements =
            {
                new Color32(255, 206, 120, 255),
                new Color32(255, 140, 186, 255),
                new Color32(122, 182, 255, 255),
                new Color32(123, 216, 143, 255),
                new Color32(154, 166, 181, 255)
            };

            /// <summary>The two sides of a hit's timing on the result page's 延迟统计: before the note, cool; after it, warm.</summary>
            internal static readonly Color32 TimingEarly = new Color32(112, 196, 255, 255);
            internal static readonly Color32 TimingLate = new Color32(255, 158, 112, 255);

            /// <summary>Ranked charts: the 详情 banner and the RANKED tag on list cells.</summary>
            internal static readonly Color32 Ranked = new Color32(255, 210, 122, 255);
            internal static readonly Color32 RankedLight = new Color32(255, 247, 222, 255);

            /// <summary>The faint gold fill behind a RANKED tag that sits on a card rather than on a picture.</summary>
            internal static readonly Color32 RankedSurface = new Color32(255, 210, 122, 22);

            /// <summary>Each play mode owns one color: its square icon, and its whole row once it is on.</summary>
            internal static readonly Color32 ModeAuto = new Color32(112, 196, 255, 255);
            internal static readonly Color32 ModePractice = new Color32(126, 222, 150, 255);
            internal static readonly Color32 ModeConstantScroll = new Color32(190, 162, 255, 255);
            internal static readonly Color32 ModeDeath = new Color32(255, 112, 138, 255);
            internal static readonly Color32 ModePerfect = new Color32(255, 208, 96, 255);

            /// <summary>A solid color sampled along <see cref="AllPerfectStops"/>, 0 at pink and 1 at cyan.</summary>
            internal static Color AllPerfectAt(float position)
            {
                float scaled = Mathf.Clamp01(position) * (AllPerfectStops.Length - 1);
                int stop = Mathf.Min((int)scaled, AllPerfectStops.Length - 2);
                return Color.Lerp(AllPerfectStops[stop], AllPerfectStops[stop + 1], scaled - stop);
            }

            /// <summary>Label color of a manifest <c>musicDifficultyType</c>; unknown types read as plain text.</summary>
            internal static Color32 Difficulty(string difficultyType) => UiPalette.Difficulty(difficultyType) ?? TextSecondary;
        }

        internal static class Spacing
        {
            internal const float S = 8f;
            internal const float M = 16f;
            internal const float L = 24f;
            internal const float PAGE_MARGIN = 64f;
        }

        /// <summary>
        /// Corner radii, the way the skin in use draws them (<see cref="UiSkin"/>). Pass them to the
        /// shape and widget builders as they are; a skin that cuts corners returns them negative, so
        /// take <see cref="Mathf.Abs(float)"/> before doing layout arithmetic with one.
        /// </summary>
        internal static class Radius
        {
            internal static float CHIP => UiSkin.Current.Frame(8f);
            internal static float COVER_SMALL => UiSkin.Current.Frame(12f);
            internal static float ROW => UiSkin.Current.Frame(18f);
            internal static float PANEL => UiSkin.Current.Frame(24f);

            /// <summary>The large content cards of a page.</summary>
            internal static float CARD => UiSkin.Current.Frame(30f);

            /// <summary>Any other frame's corner, for a size the named ones do not cover.</summary>
            internal static float Frame(float radius) => UiSkin.Current.Frame(radius);

            /// <summary>The corner of a pill-shaped control: a button, a field, a tag.</summary>
            internal static float Pill(float height) => UiSkin.Current.Pill(height);

            /// <summary><paramref name="radius"/> made larger by <paramref name="by"/> (smaller when negative), whatever its sign.</summary>
            internal static float Grow(float radius, float by) => radius < 0f ? Mathf.Min(radius - by, -0.5f) : Mathf.Max(radius + by, 0f);
        }

        /// <summary>
        /// The soft drop shadow under a jacket. Home cards use the same values so a card and a
        /// cover cast the same shadow, with the same thickness on every side.
        /// </summary>
        internal static class CoverShadow
        {
            internal const float BLUR = 28f;
            internal const float DROP = 4f;
            internal const byte OPACITY = 65;
        }

        internal static class FontSize
        {
            internal const float CAPTION = 18f;
            internal const float BODY = 20f;
            internal const float ROW_TITLE = 26f;
            internal const float PAGE_TITLE = 40f;
            internal const float DETAIL_TITLE = 46f;
            internal const float SCORE = 60f;
        }

        internal static class Layout
        {
            internal const float TOP_BAR_HEIGHT = 120f;
            internal const float CONTROL_HEIGHT = 72f;
            internal const float ROW_HEIGHT = 100f;
            internal const float ROW_SPACING = 8f;
            internal const float ROW_COVER_SIZE = 72f;
            internal const int GRID_COLUMNS = 4;
            internal const float GRID_SPACING_X = 20f;
            internal const float GRID_SPACING_Y = 24f;

            /// <summary>Height under a grid cover that holds the title line.</summary>
            internal const float GRID_TITLE_HEIGHT = 38f;

            internal const float DETAIL_COVER_SIZE = 380f;
            internal const float PRIMARY_BUTTON_HEIGHT = 88f;

            /// <summary>Height of a modal card's title area.</summary>
            internal const float MODAL_HEADER_HEIGHT = 112f;
            internal const float MODAL_PADDING = 40f;
            internal const float MODAL_BUTTON_HEIGHT = 76f;

            /// <summary>One line of a grouped settings section.</summary>
            internal const float SETTING_ROW_HEIGHT = 72f;
            internal const float SECTION_CAPTION_HEIGHT = 40f;
            internal const float SECTION_GAP = 24f;
        }

        /// <summary>
        /// Timings and easings for library animations. Cell binding during scroll applies its
        /// visual state directly; entrance animations are reserved for a new list.
        /// </summary>
        internal static class Motion
        {
            internal const float FAST = 0.15f;
            internal const float STANDARD = 0.22f;
            internal const float SLOW = 0.4f;

            /// <summary>Delay between consecutive rows when a list animates in.</summary>
            internal const float STAGGER = 0.025f;

            internal const float PRESS_SCALE = 0.97f;
            internal const float SELECTED_TILE_SCALE = 1.02f;
            internal const float SELECTED_ROW_SHIFT = 14f;

            /// <summary>Seconds the old preview takes to fade out and the new one to fade in.</summary>
            internal const float PREVIEW_FADE = 0.5f;

            internal const Ease ENTER_EASE = Ease.OutCubic;
            internal const Ease EXIT_EASE = Ease.InCubic;
            internal const Ease SELECT_EASE = Ease.OutBack;
            internal const Ease FADE_EASE = Ease.OutQuad;
        }
    }
}
