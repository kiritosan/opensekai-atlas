using System;
using System.Collections.Generic;
using System.Text;

namespace OpenSekai.Shared.Localization
{
    /// <summary>
    /// The translations of one PO file. Reads the part of the format the game writes: <c>msgctxt</c>,
    /// <c>msgid</c>, <c>msgid_plural</c>, <c>msgstr</c> and <c>msgstr[n]</c>, continuation lines,
    /// <c>#,</c> flags and the usual escapes. Other comments, the header entry and obsolete <c>#~</c> entries
    /// are skipped. An entry that is empty, marked <c>fuzzy</c> or missing one of its plural forms counts as
    /// not translated, so the game falls back as if it were absent.
    /// </summary>
    /// <remarks>
    /// A malformed line does not stop the parse: it is noted in <see cref="Errors"/> and the entry it was in
    /// is dropped. A broken file must not take the interface down with it.
    /// </remarks>
    public sealed class PoCatalog
    {
        /// <summary>The separator gettext puts between a context and its message id.</summary>
        internal const char CONTEXT_SEPARATOR = '\u0004';

        public static readonly PoCatalog Empty = new PoCatalog(new Dictionary<string, string[]>(StringComparer.Ordinal), Array.Empty<string>());

        private readonly Dictionary<string, string[]> _entries;

        private PoCatalog(Dictionary<string, string[]> entries, IReadOnlyList<string> errors)
        {
            _entries = entries;
            Errors = errors;
        }

        /// <summary>Translated entries.</summary>
        public int Count => _entries.Count;

        /// <summary>One line per problem found while parsing, with its line number.</summary>
        public IReadOnlyList<string> Errors { get; }

        /// <summary>The translated forms of <paramref name="id"/> in <paramref name="context"/> (null for none).</summary>
        public bool TryGet(string context, string id, out string[] forms) => _entries.TryGetValue(Key(context, id), out forms);

        /// <summary>A copy with every translated form passed through <paramref name="map"/>.</summary>
        internal PoCatalog Map(Func<string, string> map)
        {
            var entries = new Dictionary<string, string[]>(_entries.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, string[]> entry in _entries)
            {
                var forms = new string[entry.Value.Length];
                for (int i = 0; i < forms.Length; i++) forms[i] = map(entry.Value[i]);
                entries.Add(entry.Key, forms);
            }

            return new PoCatalog(entries, Errors);
        }

        internal static string Key(string context, string id) =>
            string.IsNullOrEmpty(context) ? id : context + CONTEXT_SEPARATOR + id;

        public static PoCatalog Parse(string text)
        {
            var entries = new Dictionary<string, string[]>(StringComparer.Ordinal);
            var errors = new List<string>();
            if (string.IsNullOrEmpty(text)) return new PoCatalog(entries, errors);

            var parser = new Parser(entries, errors);
            int start = text[0] == '﻿' ? 1 : 0;
            int lineNumber = 0;
            while (start <= text.Length)
            {
                int end = text.IndexOf('\n', start);
                if (end < 0) end = text.Length;
                lineNumber++;
                string line = text.Substring(start, end - start).TrimEnd('\r').Trim();
                parser.Line(line, lineNumber);
                start = end + 1;
            }

            parser.Finish();
            return new PoCatalog(entries, errors);
        }

        private sealed class Parser
        {
            private enum Field
            {
                None,
                Context,
                Id,
                Plural,
                Translation,
            }

            private readonly Dictionary<string, string[]> _entries;
            private readonly List<string> _errors;
            private readonly List<StringBuilder> _forms = new List<StringBuilder>();

            private StringBuilder _context;
            private StringBuilder _id;
            private StringBuilder _plural;
            private StringBuilder _current;
            private Field _field;
            private bool _fuzzy;
            private bool _broken;
            private int _entryLine;

            internal Parser(Dictionary<string, string[]> entries, List<string> errors)
            {
                _entries = entries;
                _errors = errors;
            }

            internal void Line(string line, int number)
            {
                if (line.Length == 0)
                {
                    Flush();
                    return;
                }

                if (line[0] == '#')
                {
                    // A comment after the strings starts the next entry.
                    if (_field == Field.Translation) Flush();
                    if (line.StartsWith("#,", StringComparison.Ordinal) && line.IndexOf("fuzzy", StringComparison.Ordinal) >= 0)
                    {
                        _fuzzy = true;
                    }
                    return;
                }

                if (line[0] == '"')
                {
                    if (_current == null) Fail(number, "a continuation line with nothing to continue");
                    else if (!Unquote(line, 0, _current)) Fail(number, "a malformed string");
                    return;
                }

                int space = line.IndexOf(' ');
                string keyword = space < 0 ? line : line.Substring(0, space);
                int valueStart = space < 0 ? line.Length : space + 1;
                switch (keyword)
                {
                    case "msgctxt":
                        if (_field != Field.None) Flush();
                        Begin(number);
                        _context = new StringBuilder();
                        Read(line, valueStart, _context, Field.Context, number);
                        break;
                    case "msgid":
                        if (_field != Field.None && _field != Field.Context) Flush();
                        Begin(number);
                        _id = new StringBuilder();
                        Read(line, valueStart, _id, Field.Id, number);
                        break;
                    case "msgid_plural":
                        if (_field != Field.Id) Fail(number, "msgid_plural without msgid");
                        _plural = new StringBuilder();
                        Read(line, valueStart, _plural, Field.Plural, number);
                        break;
                    case "msgstr":
                        if (_field != Field.Id || _plural != null) Fail(number, "msgstr in the wrong place");
                        Translation(line, valueStart, number);
                        break;
                    default:
                        if (keyword.StartsWith("msgstr[", StringComparison.Ordinal) && keyword.EndsWith("]", StringComparison.Ordinal)
                            && int.TryParse(keyword.Substring(7, keyword.Length - 8), out int index) && index == _forms.Count
                            && _plural != null && (_field == Field.Plural || _field == Field.Translation))
                        {
                            Translation(line, valueStart, number);
                        }
                        else
                        {
                            Fail(number, "an unexpected keyword '" + keyword + "'");
                        }
                        break;
                }
            }

            internal void Finish() => Flush();

            private void Begin(int number)
            {
                if (_entryLine == 0) _entryLine = number;
            }

            private void Translation(string line, int valueStart, int number)
            {
                var form = new StringBuilder();
                _forms.Add(form);
                Read(line, valueStart, form, Field.Translation, number);
            }

            private void Read(string line, int valueStart, StringBuilder target, Field field, int number)
            {
                _field = field;
                _current = target;
                if (valueStart >= line.Length || !Unquote(line, valueStart, target)) Fail(number, "a malformed string");
            }

            private void Fail(int number, string problem)
            {
                _errors.Add("line " + number + ": " + problem);
                _broken = true;
            }

            private void Flush()
            {
                if (!_broken && _id != null && _forms.Count > 0 && !_fuzzy)
                {
                    string id = _id.ToString();
                    var forms = new string[_forms.Count];
                    bool complete = id.Length > 0;
                    for (int i = 0; i < forms.Length; i++)
                    {
                        forms[i] = _forms[i].ToString();
                        if (forms[i].Length == 0) complete = false;
                    }

                    if (complete)
                    {
                        string key = Key(_context?.ToString(), id);
                        if (_entries.ContainsKey(key)) _errors.Add("line " + _entryLine + ": a second entry for the same message");
                        else _entries.Add(key, forms);
                    }
                }

                _context = null;
                _id = null;
                _plural = null;
                _current = null;
                _forms.Clear();
                _field = Field.None;
                _fuzzy = false;
                _broken = false;
                _entryLine = 0;
            }

            /// <summary>Appends the quoted string starting at <paramref name="start"/>, which must end the line.</summary>
            private static bool Unquote(string line, int start, StringBuilder target)
            {
                if (start >= line.Length || line[start] != '"' || line.Length - start < 2 || line[line.Length - 1] != '"')
                {
                    return false;
                }

                int last = line.Length - 1;
                for (int i = start + 1; i < last; i++)
                {
                    char c = line[i];
                    if (c == '"') return false;
                    if (c != '\\')
                    {
                        target.Append(c);
                        continue;
                    }

                    if (++i >= last) return false;
                    switch (line[i])
                    {
                        case 'n': target.Append('\n'); break;
                        case 't': target.Append('\t'); break;
                        case 'r': target.Append('\r'); break;
                        case '"': target.Append('"'); break;
                        case '\\': target.Append('\\'); break;
                        default: return false;
                    }
                }

                return true;
            }
        }
    }
}
