using System;
using System.Collections.Generic;
using System.Globalization;
using LitMotion;
using LitMotion.Extensions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Grouped setting rows in the library's look: a muted caption over a rounded group whose
    /// lines are split by hairlines, each line a label on the left and its control on the right
    /// (switch, stepper, millisecond field, segmented choice, dropdown or a link to a sub-page).
    /// Every control reads its value through a getter, so one <see cref="Refresh"/> redraws them
    /// all after any change.
    /// </summary>
    internal sealed class LibrarySettingRows : IDisposable
    {
        private const float CONTROL_HEIGHT = 52f;
        private const float STEP_BUTTON = 52f;
        private const float LABEL_INSET = 24f;
        private const float CONTROL_INSET = 14f;
        private const float SEGMENT_PADDING = 12f;
        private const float SEGMENT_MAX_WIDTH = 176f;
        private const float SWITCH_WIDTH = 64f;
        private const float SWITCH_HEIGHT = 36f;
        private const float KNOB = 28f;

        /// <summary>Step buttons on each side of a step grid's value.</summary>
        internal const int GRID_SLOTS = 3;
        private const float GRID_BUTTON = 64f;
        private const float GRID_VALUE = 120f;
        private const float GRID_GAP = 6f;

        private readonly List<Action> _refreshers = new List<Action>();
        private readonly List<Action<Color32>> _accentListeners = new List<Action<Color32>>();
        private readonly List<IDisposable> _motions = new List<IDisposable>();
        private Color32 _accent = LibraryTheme.Colors.DefaultAccent;
        private bool _animate;

        internal Color32 Accent => _accent;

        /// <summary>
        /// Labels, units, chips and fields added from now on show their text as written, not as TMP rich text: for a
        /// form a server sent (P3-23). Settings forms leave it off.
        /// </summary>
        internal bool PlainText { get; set; }

        internal void SetAccent(Color32 accent)
        {
            _accent = accent;
            foreach (Action<Color32> listener in _accentListeners)
            {
                listener(accent);
            }
        }

        /// <summary>Redraws every control from its getter; animated only for a change the user made.</summary>
        internal void Refresh(bool animate = false)
        {
            _animate = animate;
            foreach (Action refresh in _refreshers)
            {
                refresh();
            }
            _animate = false;
        }

        public void Dispose()
        {
            foreach (IDisposable motion in _motions)
            {
                motion.Dispose();
            }
        }

        // ------------------------------------------------------------------ layout

        /// <summary>Height a section of <paramref name="rows"/> lines takes, caption included.</summary>
        internal static float SectionHeight(int rows)
        {
            return LibraryTheme.Layout.SECTION_CAPTION_HEIGHT + rows * LibraryTheme.Layout.SETTING_ROW_HEIGHT;
        }

        /// <summary>A caption and a rounded group, anchored to the top of <paramref name="parent"/>.</summary>
        internal Section AddSection(RectTransform parent, string caption, int rows, float left, float right, float top)
        {
            TextMeshProUGUI captionText = LibraryWidgets.Label(
                "Caption-" + caption, parent, caption, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted, FontStyles.Bold);
            LibraryWidgets.TopStrip(captionText.rectTransform, left + 8f, right, top, LibraryTheme.Layout.SECTION_CAPTION_HEIGHT - 10f);
            captionText.alignment = TextAlignmentOptions.BottomLeft;
            captionText.richText = !PlainText;

            Image group = LibraryWidgets.Panel("Section-" + caption, parent, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
            LibraryWidgets.TopStrip(group.rectTransform, left, right,
                top + LibraryTheme.Layout.SECTION_CAPTION_HEIGHT, rows * LibraryTheme.Layout.SETTING_ROW_HEIGHT);
            // Clip full-row press highlights to the group's current rounded outline.
            group.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            LibraryWidgets.Outline(group, LibraryTheme.Radius.ROW);
            return new Section(group.rectTransform, PlainText);
        }

        internal sealed class Section
        {
            private readonly RectTransform _group;
            private readonly bool _plainText;
            private int _count;
            private float _height;
            private RectTransform _lastRow;

            internal Section(RectTransform group, bool plainText = false)
            {
                _group = group;
                _plainText = plainText;
            }

            /// <summary>Height of the lines added so far.</summary>
            internal float Height => _height;

            internal void SetVisibleRowCount(int rows)
            {
                _group.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, rows * LibraryTheme.Layout.SETTING_ROW_HEIGHT);
            }

            /// <summary>Next line of the group, with its label; the control goes on its right.</summary>
            internal RectTransform AddRow(string label, out TextMeshProUGUI labelText)
            {
                float height = LibraryTheme.Layout.SETTING_ROW_HEIGHT;
                RectTransform row = LibraryUi.CreateRect("Row-" + label, _group);
                LibraryWidgets.TopStrip(row, 0f, 0f, _height, height);
                if (_count > 0)
                {
                    Image divider = LibraryUi.CreateImage("Divider", row, LibraryTheme.Colors.Hairline);
                    divider.raycastTarget = false;
                    LibraryWidgets.TopStrip(divider.rectTransform, LABEL_INSET, 0f, 0f, 1f);
                }

                labelText = LibraryWidgets.Label(
                    "Label", row, string.Empty, 22f, LibraryTheme.Colors.TextPrimary);
                labelText.richText = !_plainText;
                labelText.text = label;
                LibraryWidgets.Inset(labelText.rectTransform, LABEL_INSET, 0f, 0f, 0f);
                LibraryUi.FitWidth(labelText);
                _count++;
                _height += height;
                _lastRow = row;
                return row;
            }

            /// <summary>
            /// Next line of the group without a label, <paramref name="height"/> tall, for a control of its own;
            /// the group grows to hold it. Without <paramref name="withDivider"/> it reads as part of the line above.
            /// </summary>
            internal RectTransform AddBlock(string name, float height, bool withDivider = true)
            {
                RectTransform block = LibraryUi.CreateRect("Block-" + name, _group);
                LibraryWidgets.TopStrip(block, 0f, 0f, _height, height);
                if (_count > 0 && withDivider)
                {
                    Image divider = LibraryUi.CreateImage("Divider", block, LibraryTheme.Colors.Hairline);
                    divider.raycastTarget = false;
                    LibraryWidgets.TopStrip(divider.rectTransform, LABEL_INSET, 0f, 0f, 1f);
                }

                _count++;
                _height += height;
                _lastRow = block;
                _group.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(_group.rect.height, _height));
                return block;
            }

            /// <summary>
            /// Makes the line added last taller by <paramref name="extra"/>; the group grows with it, so
            /// the lines added after it start lower.
            /// </summary>
            internal void ExtendLastRow(float extra)
            {
                if (_lastRow == null || extra <= 0f)
                {
                    return;
                }

                float current = _lastRow.rect.height;
                LibraryWidgets.TopStrip(_lastRow, 0f, 0f, _height - current, current + extra);
                _height += extra;
                _group.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, _group.rect.height + extra);
            }
        }

        // ------------------------------------------------------------------ controls

        /// <summary>
        /// A muted note under the line added last (what a setting does), wrapped to the group's width; the group
        /// grows to hold all of it. Nothing is added for empty text.
        /// </summary>
        internal TextMeshProUGUI AddNote(Section section, string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            const float BOTTOM = 8f;
            RectTransform block = section.AddBlock("Note", 0f, withDivider: false);
            TextMeshProUGUI note = LibraryWidgets.Label("Note", block, string.Empty, LibraryTheme.FontSize.CAPTION,
                LibraryTheme.Colors.TextMuted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            note.richText = !PlainText;
            note.textWrappingMode = TextWrappingModes.Normal;
            note.overflowMode = TextOverflowModes.Overflow;
            note.text = text.Trim();
            // Measured, not laid out: the card is still hidden while it is built. A preferred height stops at the last
            // line's glyphs; the rest of that line's box (a full line less one glyph) is added back so the note never
            // reaches the row below.
            float width = Mathf.Max(1f, block.rect.width - LABEL_INSET * 2f);
            float glyph = note.GetPreferredValues("X", width, 0f).y;
            float line = note.GetPreferredValues("X\nX", width, 0f).y - glyph;
            float height = Mathf.Ceil(note.GetPreferredValues(note.text, width, 0f).y + Mathf.Max(0f, line - glyph));
            LibraryWidgets.TopStrip(note.rectTransform, LABEL_INSET, LABEL_INSET, 0f, height);
            section.ExtendLastRow(height + BOTTOM);
            return note;
        }

        /// <summary>On/off switch; the whole line toggles it.</summary>
        internal void AddSwitch(Section section, string label, Func<bool> get, Action<bool> set)
        {
            RectTransform row = section.AddRow(label, out TextMeshProUGUI labelText);
            labelText.rectTransform.offsetMax = new Vector2(-(SWITCH_WIDTH + CONTROL_INSET * 2f), 0f);
            Button button = MakeRowButton(row);

            Image track = LibraryWidgets.Panel("Switch", row, SWITCH_HEIGHT * 0.5f, LibraryTheme.Colors.ControlActive);
            LibraryWidgets.Place(track.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-CONTROL_INSET - 10f, 0f), new Vector2(SWITCH_WIDTH, SWITCH_HEIGHT));
            Image knob = LibraryWidgets.Panel("Knob", track.transform, KNOB * 0.5f, LibraryTheme.Colors.TextPrimary);
            RectTransform knobRect = knob.rectTransform;
            LibraryWidgets.Place(knobRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(KNOB, KNOB));

            var motion = new MotionSlot();
            _motions.Add(motion);
            bool on = false;
            void Apply(bool value, bool animate)
            {
                on = value;
                track.color = value ? _accent : (Color32)LibraryTheme.Colors.ControlActive;
                float x = value ? SWITCH_WIDTH - KNOB - 4f : 4f;
                motion.Handle.TryCancel();
                if (animate)
                {
                    motion.Handle = LMotion.Create(knobRect.anchoredPosition.x, x, LibraryTheme.Motion.STANDARD)
                        .WithEase(LibraryTheme.Motion.SELECT_EASE)
                        .BindToAnchoredPositionX(knobRect);
                }
                else
                {
                    knobRect.anchoredPosition = new Vector2(x, 0f);
                }
            }

            button.onClick.AddListener(() =>
            {
                set(!get());
                Refresh(true);
                UiSound.Play(get() ? UiCue.ToggleOn : UiCue.ToggleOff);
            });
            _refreshers.Add(() => Apply(get(), _animate && on != get()));
            _accentListeners.Add(_ => Apply(on, false));
        }

        /// <summary>A − value + stepper for a number clamped to [min, max].</summary>
        internal void AddStepper(
            Section section, string label, Func<float> get, Action<float> set,
            float min, float max, float step, string format, Func<float, string> display = null)
        {
            RectTransform row = section.AddRow(label, out TextMeshProUGUI labelText);
            const float VALUE_WIDTH = 104f;
            float width = STEP_BUTTON * 2f + VALUE_WIDTH;
            labelText.rectTransform.offsetMax = new Vector2(-(width + CONTROL_INSET * 2f), 0f);

            RectTransform group = ControlGroup(row, width);
            StepButton(group, LibraryIcon.Minus, new Vector2(0f, 0.5f), () => Step(-step), UiCue.None);
            StepButton(group, LibraryIcon.Add, new Vector2(1f, 0.5f), () => Step(step), UiCue.None);
            TextMeshProUGUI value = LibraryWidgets.Label(
                "Value", group, string.Empty, 30f, LibraryTheme.Colors.TextPrimary, FontStyles.Normal, TextAlignmentOptions.Center);
            LibraryUi.UseCondensedFont(value);
            LibraryWidgets.Inset(value.rectTransform, STEP_BUTTON, 0f, STEP_BUTTON, 0f);

            void Step(float delta)
            {
                // Round to the step so repeated float additions never drift off the grid.
                float next = Mathf.Round((get() + delta) / step) * step;
                float before = get();
                set(Mathf.Clamp(next, min, max));
                Refresh(true);
                // After set, so a volume row is heard at its new level; at either end it says so.
                UiSound.Play(Mathf.Approximately(before, get()) ? UiCue.Blocked : UiCue.Press);
            }

            _refreshers.Add(() => value.text = display != null
                ? display(get())
                : get().ToString(format, CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// A value between graded − and + buttons, the finest step next to it (−1 −0.1 −0.01 value +0.01
        /// +0.1 +1). The group is as wide for two steps as for three, so the values of a section line up.
        /// </summary>
        /// <param name="steps">Step sizes, finest first; at most <see cref="GRID_SLOTS"/>.</param>
        /// <param name="showHelp">An "i" button beside the label calls it; null leaves the button out.</param>
        /// <returns>The row's label.</returns>
        internal TextMeshProUGUI AddStepGrid(
            Section section, string label, Func<float> get, Action<float> set,
            float min, float max, float[] steps, Func<float, string> display, Action showHelp = null)
        {
            RectTransform row = section.AddRow(label, out TextMeshProUGUI labelText);
            if (showHelp != null) InfoButton(row, labelText, label, showHelp);
            float width = GRID_BUTTON * GRID_SLOTS * 2f + GRID_VALUE + GRID_GAP * GRID_SLOTS * 2f;
            labelText.rectTransform.offsetMax = new Vector2(-(width + CONTROL_INSET * 2f), 0f);
            RectTransform group = ControlGroup(row, width);

            Image field = LibraryWidgets.Panel("Value", group, LibraryTheme.Radius.Pill(CONTROL_HEIGHT), LibraryTheme.Colors.ControlActive);
            Vector2 center = new Vector2(0.5f, 0.5f);
            LibraryWidgets.Place(field.rectTransform, center, center, Vector2.zero, new Vector2(GRID_VALUE, CONTROL_HEIGHT));
            TextMeshProUGUI value = LibraryWidgets.Label(
                "Text", field.transform, string.Empty, 28f, LibraryTheme.Colors.TextPrimary, FontStyles.Normal, TextAlignmentOptions.Center);
            LibraryUi.UseCondensedFont(value);
            LibraryUi.Stretch(value.rectTransform);

            float finest = steps[0];
            for (int i = 0; i < steps.Length && i < GRID_SLOTS; i++)
            {
                float step = steps[i];
                string size = step.ToString("0.###", CultureInfo.InvariantCulture);
                float x = (GRID_VALUE + GRID_BUTTON) * 0.5f + GRID_GAP + i * (GRID_BUTTON + GRID_GAP);
                GridButton(group, "-" + size, -x, () => Step(-step));
                GridButton(group, "+" + size, x, () => Step(step));
            }

            void Step(float delta)
            {
                // Round to the finest step so repeated float additions never drift off the grid.
                float before = get();
                set(Mathf.Clamp(Mathf.Round((before + delta) / finest) * finest, min, max));
                Refresh(true);
                UiSound.Play(Mathf.Approximately(before, get()) ? UiCue.Blocked : UiCue.Press);
            }

            _refreshers.Add(() => value.text = display(get()));
            return labelText;
        }

        /// <summary>An "i" button just after the label's text that opens an explanation of the row.</summary>
        private static void InfoButton(RectTransform row, TextMeshProUGUI labelText, string label, Action showHelp)
        {
            const float INFO_SIZE = 44f;
            Button info = LibraryWidgets.PillButton("Info", row, "i", () => showHelp(), INFO_SIZE, INFO_SIZE,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextSecondary, sound: UiCue.None);
            LibraryWidgets.Place((RectTransform)info.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(LABEL_INSET + labelText.GetPreferredValues(label).x + 8f, 0f), Vector2.one * INFO_SIZE);
        }

        private static void GridButton(RectTransform group, string label, float x, Action onClick)
        {
            Button button = LibraryWidgets.PillButton(
                label, group, label, () => onClick(), GRID_BUTTON, CONTROL_HEIGHT,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 22f, sound: UiCue.None);
            LibraryWidgets.Outline(button.targetGraphic as Image, CONTROL_HEIGHT * 0.5f);
            LibraryUi.UseCondensedFont(button.GetComponentInChildren<TextMeshProUGUI>());
            Vector2 center = new Vector2(0.5f, 0.5f);
            LibraryWidgets.Place((RectTransform)button.transform, center, center, new Vector2(x, 0f),
                new Vector2(GRID_BUTTON, CONTROL_HEIGHT));
        }

        /// <summary>A − field + group for whole milliseconds: tap to type, or nudge by one.</summary>
        internal void AddMilliseconds(Section section, string label, Func<float> get, Action<float> set, Action showHelp)
        {
            RectTransform row = section.AddRow(label, out TextMeshProUGUI labelText);
            InfoButton(row, labelText, label, showHelp);

            const float FIELD_WIDTH = 136f;
            float width = STEP_BUTTON * 2f + FIELD_WIDTH + 16f;
            labelText.rectTransform.offsetMax = new Vector2(-(width + CONTROL_INSET * 2f), 0f);

            RectTransform group = ControlGroup(row, width);
            StepButton(group, LibraryIcon.Minus, new Vector2(0f, 0.5f), () => Nudge(-1f));
            StepButton(group, LibraryIcon.Add, new Vector2(1f, 0.5f), () => Nudge(1f));

            Image background = LibraryWidgets.Panel("Field", group, LibraryTheme.Radius.Pill(CONTROL_HEIGHT), LibraryTheme.Colors.Control);
            background.raycastTarget = true;
            LibraryWidgets.Place(background.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(FIELD_WIDTH, CONTROL_HEIGHT));
            LibraryWidgets.Outline(background, CONTROL_HEIGHT * 0.5f);

            TextMeshProUGUI unit = LibraryWidgets.Label(
                "Unit", background.transform, "ms", LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Right);
            LibraryWidgets.Inset(unit.rectTransform, 0f, 0f, 18f, 0f);

            // Configured while inactive: TMP_InputField builds its caret on enable and needs the
            // text component by then.
            background.gameObject.SetActive(false);
            RectTransform area = LibraryUi.CreateRect("TextArea", background.transform);
            LibraryWidgets.Inset(area, 14f, 4f, 48f, 4f);
            area.gameObject.AddComponent<RectMask2D>();
            TextMeshProUGUI text = LibraryWidgets.Label(
                "Text", area, string.Empty, 30f, LibraryTheme.Colors.TextPrimary, FontStyles.Normal, TextAlignmentOptions.Right);
            LibraryUi.UseCondensedFont(text);
            text.overflowMode = TextOverflowModes.Overflow;
            LibraryUi.Stretch(text.rectTransform);

            TMP_InputField input = background.gameObject.AddComponent<TMP_InputField>();
            input.textViewport = area;
            input.textComponent = text;
            input.targetGraphic = background;
            input.transition = Selectable.Transition.None;
            input.contentType = TMP_InputField.ContentType.IntegerNumber;
            input.characterLimit = 5;
            input.fontAsset = text.font;
            input.pointSize = 30f;
            input.caretColor = LibraryTheme.Colors.TextPrimary;
            input.customCaretColor = true;
            input.selectionColor = LibraryTheme.Colors.Selection;
            input.onSelect.AddListener(_ => background.color = LibraryTheme.Colors.ControlActive);
            input.onEndEdit.AddListener(raw =>
            {
                background.color = LibraryTheme.Colors.Control;
                if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms))
                {
                    set(ms);
                }
                Refresh();
            });
            background.gameObject.SetActive(true);

            void Nudge(float delta)
            {
                set(Mathf.Round(get()) + delta);
                Refresh(true);
            }

            _refreshers.Add(() =>
            {
                if (!input.isFocused)
                {
                    input.SetTextWithoutNotify(Mathf.RoundToInt(get()).ToString(CultureInfo.InvariantCulture));
                }
            });
        }

        /// <summary>
        /// A pill of equal segments, one per choice; the chosen one is filled. The segments widen to the
        /// longest choice in the current language, up to <see cref="SEGMENT_MAX_WIDTH"/>; past that the
        /// choice shrinks to fit.
        /// </summary>
        /// <param name="segmentWidth">The narrowest a segment gets.</param>
        /// <param name="locked">When it answers true the control shows <paramref name="get"/> dimmed and ignores taps.</param>
        internal void AddSegmented(Section section, string label, string[] options, Func<int> get, Action<int> set,
            float segmentWidth = 132f, Func<bool> locked = null)
        {
            RectTransform row = section.AddRow(label, out TextMeshProUGUI labelText);
            segmentWidth = SegmentWidth(row, options, segmentWidth);
            float width = segmentWidth * options.Length + 8f;
            labelText.rectTransform.offsetMax = new Vector2(-(width + CONTROL_INSET * 2f), 0f);

            RectTransform group = ControlGroup(row, width);
            CanvasGroup lockFade = locked != null ? group.gameObject.AddComponent<CanvasGroup>() : null;
            Image track = LibraryWidgets.Panel("Track", group, LibraryTheme.Radius.Pill(CONTROL_HEIGHT), LibraryTheme.Colors.Control);
            LibraryUi.Stretch(track.rectTransform);
            LibraryWidgets.Outline(track, CONTROL_HEIGHT * 0.5f);

            float inner = CONTROL_HEIGHT - 8f;
            Image highlight = LibraryWidgets.Panel("Selected", group, LibraryTheme.Radius.Pill(inner), LibraryTheme.Colors.TextPrimary);
            RectTransform highlightRect = highlight.rectTransform;
            LibraryWidgets.Place(highlightRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(4f, 0f), new Vector2(segmentWidth, inner));

            var labels = new TextMeshProUGUI[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                int index = i;
                Image hit = LibraryUi.CreateImage("Option" + i, group, new Color32(0, 0, 0, 0));
                LibraryWidgets.Place(hit.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(4f + segmentWidth * i, 0f), new Vector2(segmentWidth, inner));
                Button button = hit.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.targetGraphic = hit;
                button.onClick.AddListener(() =>
                {
                    if (locked?.Invoke() == true)
                    {
                        return;
                    }

                    if (get() != index)
                    {
                        set(index);
                        Refresh(true);
                        UiSound.Play(UiCue.Select);
                    }
                });
                labels[i] = LibraryWidgets.Label(
                    "Label", hit.transform, options[i], LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextSecondary,
                    FontStyles.Normal, TextAlignmentOptions.Center);
                LibraryWidgets.Inset(labels[i].rectTransform, SEGMENT_PADDING, 0f, SEGMENT_PADDING, 0f);
                LibraryUi.FitWidth(labels[i]);
            }

            var motion = new MotionSlot();
            _motions.Add(motion);
            _refreshers.Add(() =>
            {
                if (lockFade != null)
                {
                    lockFade.alpha = locked() ? 0.45f : 1f;
                }

                int selected = Mathf.Clamp(get(), 0, options.Length - 1);
                for (int i = 0; i < labels.Length; i++)
                {
                    bool current = i == selected;
                    labels[i].color = current ? LibraryTheme.Colors.TextOnAccent : LibraryTheme.Colors.TextSecondary;
                    LibraryUi.ApplyCjkTextStyle(labels[i], current ? FontStyles.Bold : FontStyles.Normal);
                }

                float x = 4f + segmentWidth * selected;
                motion.Handle.TryCancel();
                if (_animate)
                {
                    motion.Handle = LMotion.Create(highlightRect.anchoredPosition.x, x, LibraryTheme.Motion.STANDARD)
                        .WithEase(LibraryTheme.Motion.ENTER_EASE)
                        .BindToAnchoredPositionX(highlightRect);
                }
                else
                {
                    highlightRect.anchoredPosition = new Vector2(x, 0f);
                }
            });
        }

        // Measured in bold, as the chosen segment is drawn.
        private static float SegmentWidth(RectTransform row, string[] options, float minimum)
        {
            TextMeshProUGUI probe = LibraryWidgets.Label(
                "Probe", row, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextSecondary, FontStyles.Normal);
            LibraryUi.ApplyCjkTextStyle(probe, FontStyles.Bold);
            float widest = 0f;
            foreach (string option in options)
            {
                widest = Mathf.Max(widest, probe.GetPreferredValues(option).x);
            }
            UnityEngine.Object.DestroyImmediate(probe.gameObject);
            return Mathf.Clamp(Mathf.Ceil(widest) + SEGMENT_PADDING * 2f, minimum, SEGMENT_MAX_WIDTH);
        }

        /// <summary>A dropdown of choices, for a list too long for segments.</summary>
        internal void AddDropdown(
            Section section, string label, RectTransform overlay, IReadOnlyList<string> options,
            Func<int> get, Action<int> set, float width = 236f)
        {
            RectTransform row = section.AddRow(label, out TextMeshProUGUI labelText);
            labelText.rectTransform.offsetMax = new Vector2(-(width + CONTROL_INSET * 2f), 0f);
            RectTransform group = ControlGroup(row, width);
            LibraryDropdown dropdown = LibraryDropdown.Create(group, overlay, string.Empty, width, CONTROL_HEIGHT);
            LibraryUi.Stretch((RectTransform)dropdown.transform);

            void Bind()
            {
                dropdown.SetOptions(options, get(), index =>
                {
                    set(index);
                    Refresh(true);
                });
            }

            _refreshers.Add(Bind);
            _accentListeners.Add(dropdown.SetAccent);
        }

        /// <summary>A free text field on the right of the line.</summary>
        internal void AddText(
            Section section, string label, string placeholder, int limit, Func<string> get, Action<string> set, float width = 420f)
        {
            RectTransform row = section.AddRow(label, out TextMeshProUGUI labelText);
            labelText.rectTransform.offsetMax = new Vector2(-(width + CONTROL_INSET * 2f), 0f);
            RectTransform group = ControlGroup(row, width);
            TMP_InputField input = LibraryWidgets.TextField("Field", group, CONTROL_HEIGHT, placeholder ?? string.Empty);
            LibraryUi.Stretch((RectTransform)input.transform);
            if (PlainText)
            {
                input.richText = false;
                input.textComponent.richText = false;
                if (input.placeholder is TMP_Text shown) shown.richText = false;
            }

            if (limit > 0)
            {
                input.characterLimit = limit;
            }

            input.onValueChanged.AddListener(value => set(value));
            _refreshers.Add(() =>
            {
                if (!input.isFocused && input.text != (get() ?? string.Empty))
                {
                    input.SetTextWithoutNotify(get() ?? string.Empty);
                }
            });
        }

        /// <summary>A − field + group for a number in [min, max] on a step grid: tap to type, or nudge by one step.</summary>
        internal void AddNumber(
            Section section, string label, Func<double> get, Action<double> set, double min, double max, double step, string unit = null)
        {
            RectTransform row = section.AddRow(label, out TextMeshProUGUI labelText);
            const float FIELD_WIDTH = 156f;
            float width = STEP_BUTTON * 2f + FIELD_WIDTH + 16f;
            labelText.rectTransform.offsetMax = new Vector2(-(width + CONTROL_INSET * 2f), 0f);
            if (step <= 0d)
            {
                step = 1d;
            }

            bool whole = Math.Abs(step - Math.Round(step)) < 1e-9;
            RectTransform group = ControlGroup(row, width);
            StepButton(group, LibraryIcon.Minus, new Vector2(0f, 0.5f), () => Nudge(-step));
            StepButton(group, LibraryIcon.Add, new Vector2(1f, 0.5f), () => Nudge(step));

            Image background = LibraryWidgets.Panel("Field", group, LibraryTheme.Radius.Pill(CONTROL_HEIGHT), LibraryTheme.Colors.Control);
            background.raycastTarget = true;
            LibraryWidgets.Place(background.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(FIELD_WIDTH, CONTROL_HEIGHT));
            LibraryWidgets.Outline(background, CONTROL_HEIGHT * 0.5f);
            float unitWidth = 0f;
            if (!string.IsNullOrEmpty(unit))
            {
                TextMeshProUGUI unitText = LibraryWidgets.Label(
                    "Unit", background.transform, unit, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted,
                    FontStyles.Normal, TextAlignmentOptions.Right);
                unitText.richText = !PlainText;
                LibraryWidgets.Inset(unitText.rectTransform, 0f, 0f, 18f, 0f);
                unitWidth = 30f;
            }

            background.gameObject.SetActive(false);
            RectTransform area = LibraryUi.CreateRect("TextArea", background.transform);
            LibraryWidgets.Inset(area, 14f, 4f, 18f + unitWidth, 4f);
            area.gameObject.AddComponent<RectMask2D>();
            TextMeshProUGUI text = LibraryWidgets.Label(
                "Text", area, string.Empty, 30f, LibraryTheme.Colors.TextPrimary, FontStyles.Normal, TextAlignmentOptions.Center);
            LibraryUi.UseCondensedFont(text);
            text.overflowMode = TextOverflowModes.Overflow;
            LibraryUi.Stretch(text.rectTransform);

            TMP_InputField input = background.gameObject.AddComponent<TMP_InputField>();
            input.textViewport = area;
            input.textComponent = text;
            input.targetGraphic = background;
            input.transition = Selectable.Transition.None;
            input.contentType = whole ? TMP_InputField.ContentType.IntegerNumber : TMP_InputField.ContentType.DecimalNumber;
            input.characterLimit = 10;
            input.fontAsset = text.font;
            input.pointSize = 30f;
            input.caretColor = LibraryTheme.Colors.TextPrimary;
            input.customCaretColor = true;
            input.selectionColor = LibraryTheme.Colors.Selection;
            input.onSelect.AddListener(_ => background.color = LibraryTheme.Colors.ControlActive);
            input.onEndEdit.AddListener(raw =>
            {
                background.color = LibraryTheme.Colors.Control;
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                {
                    set(Snap(value));
                }

                Refresh();
            });
            background.gameObject.SetActive(true);

            double Snap(double value)
            {
                double snapped = min + Math.Round((value - min) / step) * step;
                return Math.Max(min, Math.Min(max, snapped));
            }

            void Nudge(double delta)
            {
                double before = get();
                set(Snap(before + delta));
                Refresh(true);
                UiSound.Play(Math.Abs(before - get()) < 1e-9 ? UiCue.Blocked : UiCue.Press);
            }

            _refreshers.Add(() =>
            {
                if (!input.isFocused)
                {
                    double value = get();
                    input.SetTextWithoutNotify(whole
                        ? Math.Round(value).ToString(CultureInfo.InvariantCulture)
                        : value.ToString("0.###", CultureInfo.InvariantCulture));
                }
            });
        }

        /// <summary>
        /// Chips that switch on and off independently, for a choice of several at once. They sit
        /// flush right like the other controls; when they do not fit on one line they wrap onto more,
        /// each line flush right, and the row grows to hold them.
        /// </summary>
        internal void AddChips(Section section, string label, IReadOnlyList<string> options, Func<int, bool> get, Action<int, bool> set)
        {
            const float CHIP_HEIGHT = 44f;
            const float CHIP_GAP = 8f;
            float rowHeight = LibraryTheme.Layout.SETTING_ROW_HEIGHT;
            RectTransform row = section.AddRow(label, out TextMeshProUGUI labelText);
            RectTransform group = LibraryUi.CreateRect("Chips", row);
            group.anchorMin = new Vector2(0.38f, 0f);
            group.anchorMax = new Vector2(1f, 1f);
            group.offsetMin = Vector2.zero;
            group.offsetMax = new Vector2(-CONTROL_INSET, 0f);
            // The label stays level with the first line of chips when the row grows.
            LibraryWidgets.TopStrip(labelText.rectTransform, LABEL_INSET, 0f, 0f, rowHeight);
            labelText.rectTransform.anchorMax = new Vector2(0.38f, 1f);

            float available = group.rect.width;
            var chips = new List<(Image Background, TextMeshProUGUI Text)>();
            var rects = new List<RectTransform>(options.Count);
            for (int i = 0; i < options.Count; i++)
            {
                int index = i;
                Button chip = LibraryWidgets.PillButton("Chip" + i, group, options[i], null, 10f, CHIP_HEIGHT,
                    LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, LibraryTheme.FontSize.CAPTION, sound: UiCue.None);
                TextMeshProUGUI text = chip.GetComponentInChildren<TextMeshProUGUI>();
                text.richText = !PlainText;
                float width = Mathf.Ceil(text.GetPreferredValues(options[i]).x) + 36f;
                if (available > 0f && width > available)
                {
                    width = available;
                    text.overflowMode = TextOverflowModes.Ellipsis;
                }

                var rect = (RectTransform)chip.transform;
                rect.anchorMin = new Vector2(1f, 1f);
                rect.anchorMax = new Vector2(1f, 1f);
                rect.pivot = new Vector2(0f, 1f);
                rect.sizeDelta = new Vector2(width, CHIP_HEIGHT);
                rects.Add(rect);
                chip.onClick.AddListener(() =>
                {
                    bool on = !get(index);
                    set(index, on);
                    Refresh(true);
                    UiSound.Play(on ? UiCue.ToggleOn : UiCue.ToggleOff);
                });
                chips.Add(((Image)chip.targetGraphic, text));
            }

            float lineStep = CHIP_HEIGHT + CHIP_GAP;
            int lines = FlowRight(rects, available, CHIP_GAP, (rowHeight - CHIP_HEIGHT) * 0.5f, lineStep);
            section.ExtendLastRow((lines - 1) * lineStep);

            _refreshers.Add(() =>
            {
                for (int i = 0; i < chips.Count; i++)
                {
                    bool on = get(i);
                    chips[i].Background.color = on ? LibraryTheme.Colors.TextPrimary : LibraryTheme.Colors.Control;
                    chips[i].Text.color = on ? LibraryTheme.Colors.TextOnAccent : LibraryTheme.Colors.TextPrimary;
                }
            });
        }

        // Lays chips anchored to the top right corner out in lines, each flush right; a chip that
        // does not fit in the width starts the next line. Returns the number of lines, at least one.
        private static int FlowRight(List<RectTransform> chips, float width, float gap, float top, float lineStep)
        {
            int lines = 0;
            int start = 0;
            while (start < chips.Count)
            {
                float lineWidth = chips[start].sizeDelta.x;
                int end = start + 1;
                while (end < chips.Count && (width <= 0f || lineWidth + gap + chips[end].sizeDelta.x <= width))
                {
                    lineWidth += gap + chips[end].sizeDelta.x;
                    end++;
                }

                float x = -lineWidth;
                for (int i = start; i < end; i++)
                {
                    chips[i].anchoredPosition = new Vector2(x, -(top + lines * lineStep));
                    x += chips[i].sizeDelta.x + gap;
                }

                lines++;
                start = end;
            }

            return Mathf.Max(1, lines);
        }

        /// <summary>A line that opens a sub-page: a muted summary and a chevron.</summary>
        internal GameObject AddLink(Section section, string label, Func<string> describe, Action open)
        {
            RectTransform row = section.AddRow(label, out TextMeshProUGUI labelText);
            labelText.rectTransform.offsetMax = new Vector2(-260f, 0f);
            Button button = MakeRowButton(row);
            button.onClick.AddListener(() => open());
            UiSound.Bind(button, UiCue.Forward);

            Image chevron = LibraryWidgets.Icon(row, LibraryIcon.ChevronRight, LibraryTheme.Colors.TextMuted, 26f);
            LibraryWidgets.Place(chevron.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-CONTROL_INSET - 6f, 0f), new Vector2(26f, 26f));
            TextMeshProUGUI value = LibraryWidgets.Label(
                "Value", row, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted,
                FontStyles.Normal, TextAlignmentOptions.Right);
            LibraryWidgets.Place(value.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-CONTROL_INSET - 44f, 0f), new Vector2(220f, CONTROL_HEIGHT));
            LibraryUi.FitWidth(value);
            if (describe != null)
            {
                _refreshers.Add(() => value.text = describe());
            }
            return row.gameObject;
        }

        /// <summary>
        /// One of several choices, such as a language: the whole line picks it, and a check in the accent color
        /// marks the one in force. <paramref name="describe"/>, if given, adds a muted value before the check.
        /// </summary>
        internal void AddChoice(Section section, string label, Func<string> describe, Func<bool> selected, Action choose)
        {
            RectTransform row = section.AddRow(label, out TextMeshProUGUI labelText);
            // Narrow enough for three columns of choices: the value shrinks to fit rather than the label.
            labelText.rectTransform.offsetMax = new Vector2(-(describe != null ? 214f : 60f), 0f);
            Button button = MakeRowButton(row);

            Vector2 right = new Vector2(1f, 0.5f);
            Image check = LibraryWidgets.Icon(row, LibraryIcon.Check, _accent, 26f);
            LibraryWidgets.Place(check.rectTransform, right, right, new Vector2(-CONTROL_INSET - 6f, 0f), new Vector2(26f, 26f));
            TextMeshProUGUI value = null;
            if (describe != null)
            {
                value = LibraryWidgets.Label("Value", row, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted,
                    FontStyles.Normal, TextAlignmentOptions.Right);
                LibraryWidgets.Place(value.rectTransform, right, right, new Vector2(-CONTROL_INSET - 44f, 0f), new Vector2(150f, CONTROL_HEIGHT));
                LibraryUi.FitWidth(value);
            }

            button.onClick.AddListener(() =>
            {
                if (selected()) return;
                UiSound.Play(UiCue.Select);
                choose();
                Refresh(true);
            });
            _refreshers.Add(() =>
            {
                bool on = selected();
                check.enabled = on;
                LibraryUi.ApplyCjkTextStyle(labelText, on ? FontStyles.Bold : FontStyles.Normal);
                if (value != null) value.text = describe();
            });
            _accentListeners.Add(accent => check.color = accent);
        }

        // ------------------------------------------------------------------ pieces

        private static RectTransform ControlGroup(RectTransform row, float width)
        {
            RectTransform group = LibraryUi.CreateRect("Control", row);
            LibraryWidgets.Place(group, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-CONTROL_INSET, 0f), new Vector2(width, CONTROL_HEIGHT));
            return group;
        }

        private static void StepButton(
            RectTransform group, LibraryIcon icon, Vector2 anchor, Action onClick, UiCue sound = UiCue.Press)
        {
            Button button = LibraryWidgets.PillButton(
                icon.ToString(), group, string.Empty, () => onClick(), STEP_BUTTON, STEP_BUTTON,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, sound: sound);
            LibraryWidgets.Icon(button.transform, icon, LibraryTheme.Colors.TextPrimary, 24f);
            LibraryWidgets.Place((RectTransform)button.transform, anchor, anchor, Vector2.zero,
                new Vector2(STEP_BUTTON, STEP_BUTTON));
        }

        /// <summary>Makes the whole line a button that lights up while pressed.</summary>
        private static Button MakeRowButton(RectTransform row)
        {
            Image hit = row.gameObject.AddComponent<Image>();
            hit.color = new Color32(255, 255, 255, 0);
            Button button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = hit;
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(1f, 1f, 1f, 0f);
            colors.highlightedColor = new Color(1f, 1f, 1f, 0f);
            colors.selectedColor = new Color(1f, 1f, 1f, 0f);
            colors.pressedColor = new Color(1f, 1f, 1f, 0.06f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = LibraryTheme.Motion.FAST;
            button.colors = colors;
            // On a page built while it is showing, the button would fade here from opaque white.
            hit.CrossFadeColor(colors.normalColor, 0f, true, true);
            hit.color = Color.white;
            return button;
        }

        private sealed class MotionSlot : IDisposable
        {
            internal MotionHandle Handle;

            public void Dispose() => Handle.TryCancel();
        }
    }
}
