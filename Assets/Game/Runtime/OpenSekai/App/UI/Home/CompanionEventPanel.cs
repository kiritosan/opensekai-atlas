using System;
using OpenSekai.MaterialPacks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal sealed class CompanionEventPanel : IDisposable
    {
        private static readonly int[] _starts = { 0, 4, 7, 10, 17, 23, 31 };
        private readonly LibraryModal _modal;
        private readonly Func<int, string> _name;
        private readonly Button _custom;
        private readonly Action<int, int, bool> _select;
        private readonly Button[] _events = new Button[8];
        private readonly TextMeshProUGUI[] _labels = new TextMeshProUGUI[8];
        private readonly TextMeshProUGUI _summary, _variant;
        private CompanionPreferences _prefs;
        private CompanionScript _script;
        private int _index, _number, _group;
        private string _confirm;

        internal bool IsOpen => _modal.IsOpen;

        internal CompanionEventPanel(Transform parent, Func<int, string> name, Action<int, int, bool> select)
        {
            _name = name;
            _select = select;
            var root = LibraryUi.CreateRect("CompanionEvents", parent);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(1040, 600), L.T("互动事件"), Close, withSubtitle: true);
            var groups = new[] { L.T("日常"), L.T("触摸分区"), L.T("待机"), L.T("结算"), L.T("时段"), L.T("自定义") };
            for (int i = 0; i < groups.Length; i++)
            {
                int group = i;
                var tab = Add(groups[i], i * 162, 0, 149, () => Choose(_starts[group], 0));
                if (i == 5) _custom = tab;
            }
            for (int i = 0; i < _events.Length; i++)
            {
                int item = i;
                _events[i] = Add(L.T("事件"), i % 4 * 243, 72 + i / 4 * 62, 230, () => Choose(_starts[_group] + item, 0));
                _labels[i] = _events[i].GetComponentInChildren<TextMeshProUGUI>();
                _labels[i].richText = false;
            }
            _summary = LibraryWidgets.Label("Preview", _modal.Body, "", 22, LibraryTheme.Colors.TextPrimary);
            _summary.richText = false;
            _summary.textWrappingMode = TextWrappingModes.Normal;
            LibraryWidgets.TopStrip(_summary.rectTransform, 0, 0, 196, 68);
            _variant = Add(L.T("组合"), 0, 272, 229, Next).GetComponentInChildren<TextMeshProUGUI>();
            Add(L.T("新增组合"), 243, 272, 230, Duplicate);
            Add(L.T("删除组合"), 486, 272, 230, () => Change(false));
            Add(L.T("恢复默认"), 729, 272, 230, () => Change(true));
            Add(L.T("选中并试听 · 返回伙伴面板编辑动作、语音与台词"), 0, 342, 959, () =>
            {
                Close();
                _select(_index, _number, true);
            });
            _modal.Close();
        }

        private Button Add(string text, int x, int y, int width, Action click)
        {
            var button = LibraryWidgets.PillButton(text, _modal.Body, text, () => click(), width, 54,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 22);
            LibraryWidgets.Place((RectTransform)button.transform, Vector2.up, Vector2.up, new Vector2(x, -y), new Vector2(width, 54));
            return button;
        }

        internal void Open(CompanionPreferences prefs, CompanionScript script, int index, int number)
        {
            _prefs = prefs;
            _script = script;
            _custom.interactable = script?.Names.Length > 0;
            if (index >= CompanionScript.CUSTOM_START + (script?.Names.Length ?? 0)) index = 0;
            _modal.Open();
            Choose(index, number);
        }

        private void Choose(int index, int number)
        {
            _confirm = null;
            _index = index;
            _group = Array.FindLastIndex(_starts, start => start <= index);
            for (int i = 0; i < _events.Length; i++)
            {
                int id = _starts[_group] + i;
                bool visible = id < _starts[_group + 1] && id < CompanionScript.CUSTOM_START + (_script?.Names.Length ?? 0);
                _events[i].gameObject.SetActive(visible);
                if (visible) _labels[i].text = (id == index ? "● " : "") + _name(id);
            }
            var options = _prefs.Options(index, _script);
            _number = Math.Clamp(number, 0, options.Count - 1);
            _variant.text = L.T("切换组合  {0} / {1}", _number + 1, options.Count);
            var action = options[_number];
            _summary.text = UiText.Quoted(_name(index)) + (string.IsNullOrWhiteSpace(action.Line) ? L.T("使用默认台词") : action.Line);
            _modal.Subtitle.text = (_group == 1 || _group == 5) && !_prefs.Zoned ? L.T("请先在伙伴面板打开分区互动，才能触发这些事件") :
                _group == 2 && !_prefs.IdleEnabled ? L.T("请先在伙伴面板打开待机互动，才能自动触发") :
                L.T("每个事件最多 8 组。实际触发时随机选组，连续两次避开同一组。");
        }

        private void Next() => Choose(_index, (_number + 1) % _prefs.Options(_index, _script).Count);

        private void Duplicate()
        {
            if (_prefs.Options(_index, _script).Count >= 8) { _summary.text = L.T("已达到 8 组上限"); return; }
            var options = _prefs.Edit(_index, _script);
            var current = options[_number];
            options.Add(new CompanionPreferences.Interaction { Pose = current.Pose, Voice = current.Voice, Clip = current.Clip, Line = current.Line });
            Choose(_index, options.Count - 1);
            _select(_index, _number, false);
        }

        private void Change(bool reset)
        {
            if (!reset && _prefs.Options(_index, _script).Count == 1) { _summary.text = L.T("至少保留一组"); return; }
            string confirm = reset ? L.T("再次点击恢复此事件的资源包或游戏默认设置") : L.T("再次点击删除当前组合");
            if (_confirm != confirm) { _summary.text = _confirm = confirm; return; }
            if (reset) _prefs.ResetEvent(_index);
            else _prefs.Edit(_index, _script).RemoveAt(_number);
            Choose(_index, reset ? 0 : _number);
            _select(_index, _number, false);
        }

        internal void Close() => _modal.Close();
        public void Dispose() => _modal.Dispose();
    }
}
