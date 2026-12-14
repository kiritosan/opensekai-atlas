using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The server's advanced search as a card of setting rows: one row per field the server
    /// declares (text, number, switch, choice, several choices), with the server's defaults.
    /// 搜索 sends every field; 重置 puts the defaults back. Nothing about any one server is
    /// assumed: the rows come from <c>/sonolus/levels/info</c>. As the server's settings card (<c>/info</c>'s
    /// configuration), 保存 keeps only the fields the player moved off their defaults.
    /// The form is built within one budget whatever the server declares: <see cref="MAX_CHIPS"/> choice chips in all,
    /// and each field's description cut to <see cref="MAX_NOTE_LINES"/> lines.
    /// </summary>
    internal sealed class SonolusSearchPanel : IDisposable
    {
        private const float WIDTH = 1240f;
        private const float HEIGHT = 900f;
        private const float FOOTER = 104f;

        /// <summary>Choice chips the whole form builds at most; a server may declare 64 fields of 256 choices each.</summary>
        internal const int MAX_CHIPS = 512;

        /// <summary>Lines, and characters, of a field's description the form shows at most.</summary>
        internal const int MAX_NOTE_LINES = 4;
        internal const int MAX_NOTE_CHARS = 400;

        internal static string TooManyChoices => L.T("服务器提供的选项过多，只显示了一部分。");

        private readonly ServerScreen _screen;
        private readonly SonolusServerAddress _address;
        private readonly Action<List<KeyValuePair<string, string>>, bool> _run;
        private readonly RectTransform _root;
        private readonly LibraryModal _modal;
        private readonly RectTransform _content;
        private readonly ScrollRect _scroll;
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, bool[]> _flags = new Dictionary<string, bool[]>(StringComparer.Ordinal);
        private LibrarySettingRows _rows = new LibrarySettingRows { PlainText = true };
        private readonly string _caption;
        private readonly bool _settings;
        private SonolusSearch _search;
        private int _chipsLeft = MAX_CHIPS;

        /// <param name="run">Runs the search; the flag says whether any field differs from its default.</param>
        /// <param name="settings">The server's settings (<c>/info</c>'s configuration) instead of a search: the card says so and its
        /// button saves rather than searches.</param>
        internal SonolusSearchPanel(ServerScreen screen, SonolusServerAddress address, Action<List<KeyValuePair<string, string>>, bool> run,
            bool settings = false)
        {
            _screen = screen;
            _address = address;
            _run = run;
            _settings = settings;
            _caption = settings ? L.T("选项") : L.T("搜索条件");
            _root = LibraryUi.CreateRect(settings ? "ServerSettings" : "AdvancedSearch", screen.ModalLayer);
            LibraryUi.Stretch(_root);
            _modal = new LibraryModal(_root, new Vector2(WIDTH, HEIGHT), L.T("高级搜索"), Close, withSubtitle: true);
            _modal.Subtitle.text = settings ? L.T("选项由服务器提供，随每次请求发给这个服务器") : L.T("条件由服务器提供");
            // The title is the server's name for the form (P3-23).
            _modal.Title.richText = false;

            RectTransform area = LibraryUi.CreateRect("Fields", _modal.Body);
            LibraryWidgets.Inset(area, 0f, FOOTER, 0f, 0f);
            _content = ServerWidgets.VerticalList(area, out _scroll, 0f, stack: false);

            float button = LibraryTheme.Layout.MODAL_BUTTON_HEIGHT;
            Button reset = ServerWidgets.LabelledButton(_modal.Body, "Reset", L.T("重置"), LibraryIcon.Refresh, Reset, 200f, button,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.Outline((Image)reset.targetGraphic, button * 0.5f);
            LibraryWidgets.Place((RectTransform)reset.transform, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(200f, button));
            Button search = ServerWidgets.LabelledButton(_modal.Body, "Search", settings ? L.T("保存") : L.T("搜索"), settings ? LibraryIcon.Check : LibraryIcon.Search, Submit, 260f, button,
                LibraryTheme.Colors.TextPrimary, LibraryTheme.Colors.TextOnAccent, UiCue.Forward);
            LibraryWidgets.Place((RectTransform)search.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(260f, button));
            _root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <summary>Choice chips the form built, for tests.</summary>
        internal int ChipCount => MAX_CHIPS - _chipsLeft;

        internal void SetSearch(SonolusSearch search, JObject saved = null)
        {
            _search = search;
            _modal.Title.text = search != null ? SonolusText.Localize(search.Title, _address) : L.T("高级搜索");
            ResetValues();
            RestoreValues(saved);
            Rebuild();
        }

        /// <summary>
        /// Shows <paramref name="saved"/> on the form for <paramref name="search"/>: the rows already built for that same
        /// form are only refilled, so opening the card again builds nothing.
        /// </summary>
        internal void Load(SonolusSearch search, JObject saved)
        {
            if (search == null || search != _search)
            {
                SetSearch(search, saved);
                return;
            }

            ResetValues();
            RestoreValues(saved);
            _rows.Refresh(true);
        }

        internal void Open()
        {
            if (_search == null)
            {
                return;
            }

            _rows.SetAccent(_screen.Accent);
            _rows.Refresh();
            _scroll.verticalNormalizedPosition = 1f;
            _modal.Open();
        }

        internal void Close() => _modal.Close();

        /// <summary>Every field back to the server's default.</summary>
        internal void ResetValues()
        {
            _values.Clear();
            _flags.Clear();
            if (_search == null)
            {
                return;
            }

            foreach (SonolusSearchOption option in _search.Options)
            {
                if (option.Type == "multi")
                {
                    var flags = new bool[option.Values.Count];
                    for (int i = 0; i < flags.Length && i < option.DefaultFlags.Count; i++)
                    {
                        flags[i] = option.DefaultFlags[i];
                    }

                    _flags[option.Query] = flags;
                }
                else
                {
                    _values[option.Query] = DefaultOf(option);
                }
            }
        }

        private void RestoreValues(JObject saved)
        {
            if (_search == null || saved?["type"] is not JValue type || type.Type != JTokenType.String
                || (string)type != _search.Type || saved["values"] is not JObject values) return;

            foreach (SonolusSearchOption option in _search.Options)
            {
                if (!option.IsSupported || string.IsNullOrEmpty(option.Query)
                    || values[option.Query] is not JValue field || field.Type != JTokenType.String) continue;

                string value = (string)field;
                switch (option.Type)
                {
                    case "text":
                    case "textArea":
                        _values[option.Query] = option.Limit > 0 && value.Length > option.Limit
                            ? value.Substring(0, option.Limit) : value;
                        break;
                    case "toggle":
                        if (value == "0" || value == "1") _values[option.Query] = value;
                        break;
                    case "slider":
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                            && !double.IsNaN(number) && !double.IsInfinity(number))
                        {
                            double max = option.Max > option.Min ? option.Max : option.Min + 1d;
                            _values[option.Query] = FormatNumber(Math.Min(max, Math.Max(option.Min, number)));
                        }
                        break;
                    case "select":
                        if (IndexOf(option, value) >= 0) _values[option.Query] = value;
                        break;
                    case "multi":
                        var chosen = new HashSet<string>(value.Split(','), StringComparer.Ordinal);
                        bool[] flags = _flags[option.Query];
                        for (int i = 0; i < Math.Min(flags.Length, option.Values.Count); i++) flags[i] = chosen.Contains(option.Values[i].Name);
                        break;
                }
            }
        }

        public void Dispose()
        {
            _rows.Dispose();
            _modal.Dispose();
        }

        /// <summary>
        /// The query a search with the current values sends; for the settings card, only the fields that differ from
        /// their defaults (with <c>type</c>), since every one of them goes with each later request.
        /// </summary>
        internal List<KeyValuePair<string, string>> BuildQuery(out bool changed)
        {
            changed = false;
            var query = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("type", _search.Type) };
            foreach (SonolusSearchOption option in _search.Options)
            {
                if (!option.IsSupported || string.IsNullOrEmpty(option.Query))
                {
                    continue;
                }

                string value;
                bool moved = false;
                if (option.Type == "multi")
                {
                    var chosen = new List<string>();
                    bool[] flags = _flags[option.Query];
                    for (int i = 0; i < Math.Min(flags.Length, option.Values.Count); i++)
                    {
                        if (flags[i])
                        {
                            chosen.Add(option.Values[i].Name);
                        }

                        bool fallback = i < option.DefaultFlags.Count && option.DefaultFlags[i];
                        moved |= flags[i] != fallback;
                    }

                    value = string.Join(",", chosen);
                }
                else
                {
                    value = _values.TryGetValue(option.Query, out string current) ? current : DefaultOf(option);
                    moved = !string.Equals(value ?? string.Empty, DefaultOf(option) ?? string.Empty, StringComparison.Ordinal);
                }

                changed |= moved;
                if (_settings && !moved)
                {
                    continue;
                }

                query.Add(new KeyValuePair<string, string>(option.Query, value ?? string.Empty));
            }

            return query;
        }

        private void Submit()
        {
            if (_search == null)
            {
                return;
            }

            List<KeyValuePair<string, string>> query = BuildQuery(out bool changed);
            _modal.Close();
            _run?.Invoke(query, changed);
        }

        private void Reset()
        {
            ResetValues();
            _rows.Refresh(true);
        }

        private void Rebuild()
        {
            _chipsLeft = MAX_CHIPS;
            _rows.Dispose();
            _rows = new LibrarySettingRows { PlainText = true };
            for (int i = _content.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.Destroy(_content.GetChild(i).gameObject);
            }

            if (_search == null)
            {
                return;
            }

            var supported = new List<SonolusSearchOption>();
            foreach (SonolusSearchOption option in _search.Options)
            {
                if (option.IsSupported && !string.IsNullOrEmpty(option.Query))
                {
                    supported.Add(option);
                }
            }

            if (supported.Count == 0)
            {
                _content.sizeDelta = Vector2.zero;
                return;
            }

            LibrarySettingRows.Section section = _rows.AddSection(_content, _caption, supported.Count, 0f, 12f, 0f);
            bool cut = false;
            foreach (SonolusSearchOption option in supported)
            {
                cut |= !AddRow(section, option);
            }

            if (cut)
            {
                _rows.AddNote(section, TooManyChoices);
            }

            // A row of many tag chips wraps and grows, so the content follows the rows' real height.
            _content.sizeDelta = new Vector2(0f, LibraryTheme.Layout.SECTION_CAPTION_HEIGHT + section.Height + 24f);
            _rows.Refresh();
        }

        /// <returns>False when the field's choices did not all fit in what was left of <see cref="MAX_CHIPS"/>.</returns>
        private bool AddRow(LibrarySettingRows.Section section, SonolusSearchOption option)
        {
            bool whole = true;
            string label = option.Query == "order" && option.Name == "#SORT"
                ? L.T("排序顺序")
                : SonolusText.Localize(option.Name, _address);
            if (!string.IsNullOrEmpty(option.Unit))
            {
                label += Punctuation.Parenthesized(SonolusText.Localize(option.Unit, _address));
            }

            string key = option.Query;
            switch (option.Type)
            {
                case "text":
                case "textArea":
                    _rows.AddText(section, label, SonolusText.Localize(option.Placeholder, _address), option.Limit,
                        () => Get(key), value => _values[key] = value ?? string.Empty);
                    break;
                case "toggle":
                    _rows.AddSwitch(section, label, () => Get(key) == "1", on => _values[key] = on ? "1" : "0");
                    break;
                case "slider":
                    double min = option.Min;
                    double max = option.Max > option.Min ? option.Max : option.Min + 1d;
                    _rows.AddNumber(section, label,
                        () => double.TryParse(Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : min,
                        value => _values[key] = FormatNumber(value), min, max, option.Step);
                    break;
                case "select":
                {
                    var titles = new List<string>();
                    foreach (SonolusOptionValue value in option.Values)
                    {
                        string title = option.Query == "difficulty" && value.Name == "append" && value.Title == "#SPECIAL"
                            ? "#APPEND"
                            : value.Title;
                        titles.Add(SonolusText.Localize(title, _address));
                    }

                    _rows.AddDropdown(section, label, _screen.Overlay, titles,
                        () => Mathf.Max(0, IndexOf(option, Get(key))),
                        index => _values[key] = option.Values[Mathf.Clamp(index, 0, option.Values.Count - 1)].Name, 380f);
                    break;
                }
                case "multi":
                {
                    if (_chipsLeft == 0)
                    {
                        return false;
                    }

                    var titles = new List<string>();
                    foreach (SonolusOptionValue value in option.Values)
                    {
                        if (titles.Count == _chipsLeft)
                        {
                            whole = false;
                            break;
                        }

                        titles.Add(SonolusText.Localize(value.Title, _address));
                    }

                    _chipsLeft -= titles.Count;

                    // Bounded by the flags this option owns, whatever another option under the same query left.
                    _rows.AddChips(section, label, titles, index => index < _flags[key].Length && _flags[key][index], (index, on) =>
                    {
                        if (index < _flags[key].Length) _flags[key][index] = on;
                    });
                    break;
                }
            }

            // What the field does, in the server's words (Sonolus shows it under the field too).
            if (option.IsSupported)
            {
                _rows.AddNote(section, ShortNote(SonolusText.Localize(option.Description, _address)));
            }

            return whole;
        }

        /// <summary>The first <see cref="MAX_NOTE_LINES"/> lines of a description, at most <see cref="MAX_NOTE_CHARS"/> characters.</summary>
        internal static string ShortNote(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            text = text.Trim();
            int end = 0;
            for (int lines = 0; end < text.Length && end < MAX_NOTE_CHARS; end++)
            {
                if (text[end] == '\n' && ++lines == MAX_NOTE_LINES) break;
            }

            if (end >= text.Length) return text;
            if (char.IsHighSurrogate(text[end - 1])) end--;
            return text.Substring(0, end).TrimEnd() + "…";
        }

        private string Get(string key) => _values.TryGetValue(key, out string value) ? value : string.Empty;

        private static int IndexOf(SonolusSearchOption option, string name)
        {
            for (int i = 0; i < option.Values.Count; i++)
            {
                if (option.Values[i].Name == name)
                {
                    return i;
                }
            }

            return -1;
        }

        private static string DefaultOf(SonolusSearchOption option)
        {
            switch (option.Type)
            {
                case "toggle":
                    return option.Default == "1" || string.Equals(option.Default, "true", StringComparison.OrdinalIgnoreCase) ? "1" : "0";
                case "slider":
                    return option.Default != null && double.TryParse(option.Default, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                        ? FormatNumber(number)
                        : FormatNumber(option.Min);
                case "select":
                    if (option.Default != null && IndexOf(option, option.Default) >= 0)
                    {
                        return option.Default;
                    }

                    // Older servers give the default as an index.
                    if (option.Default != null && int.TryParse(option.Default, out int index) && index >= 0 && index < option.Values.Count)
                    {
                        return option.Values[index].Name;
                    }

                    return option.Values.Count > 0 ? option.Values[0].Name : string.Empty;
                default:
                    return option.Default ?? string.Empty;
            }
        }

        private static string FormatNumber(double value) =>
            Math.Abs(value - Math.Round(value)) < 1e-9
                ? Math.Round(value).ToString(CultureInfo.InvariantCulture)
                : value.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
