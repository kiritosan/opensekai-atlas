using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The log sections of the 开发 settings tab. On the left the system log and the play logs each have
    /// their keep limit, the space they take and a two-tap clear, and the system log an export; the
    /// line under them carries the hint and whatever the last change has to say. On the right is
    /// the list of rounds that have play logs, each with when it was played, its song and an
    /// export of its own.
    /// </summary>
    internal sealed class LocalLogPanel
    {
        private const float STATUS_GAP = 20f;
        private const float STATUS_HEIGHT = 32f;
        private const float ROUND_HEIGHT = 76f;
        // Each round's 导出 button grows with its label (エクスポート) between these widths.
        private const float ROUND_EXPORT_MIN = 112f;
        private const float ROUND_EXPORT_MAX = 176f;
        private const int MAX_LISTED_ROUNDS = 50;

        private static readonly Vector2 _right = new Vector2(1f, 0.5f);

        private readonly TextMeshProUGUI _status;
        private readonly Action _refreshSystem;
        private readonly Action _refreshPlay;
        private readonly RectTransform _list;
        private readonly TextMeshProUGUI _empty;
        private GameObject _roundGroup;
        private string _listed;
        private Button _pendingClear;
        private bool _exporting;

        internal float ControlsHeight { get; }

        internal LocalLogPanel(RectTransform content, RectTransform controls, LibrarySettingRows rows, float rightColumn)
        {
            _refreshSystem = AddGroup(controls, rows, L.T("系统日志"), L.T("保留行数"), 3, 0f, LocalLogs.MAX_LINES,
                () => LocalLogs.LineLimit, LocalLogs.SetLineLimit, () => LocalLogs.SystemBytes, LocalLogs.ClearSystem,
                out LibrarySettingRows.Section system);
            RectTransform exportRow = system.AddRow(L.T("导出系统日志"), out _);
            Button export = LibraryWidgets.PillButton("Export", exportRow, L.T("导出"), () => Export(LocalLogs.WriteSystemArchive, L.T("系统日志")),
                160f, 50f, LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.Place((RectTransform)export.transform, _right, _right, new Vector2(-16f, 0f), new Vector2(160f, 50f));

            float top = LibrarySettingRows.SectionHeight(3) + LibraryTheme.Layout.SECTION_GAP;
            _refreshPlay = AddGroup(controls, rows, L.T("游玩测试日志"), L.T("保留局数"), 2, top, LocalLogs.MAX_ROUNDS,
                () => LocalLogs.RoundLimit, LocalLogs.SetRoundLimit, () => LocalLogs.PlayBytes, LocalLogs.ClearPlay, out _);

            top += LibrarySettingRows.SectionHeight(2) + STATUS_GAP;
            _status = LibraryWidgets.Label("Status", controls, Hint, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(_status.rectTransform, 8f, 0f, top, STATUS_HEIGHT);
            ControlsHeight = top + STATUS_HEIGHT;

            // The list scrolls on its own, so the limits beside it stay in place.
            float caption = LibraryTheme.Layout.SECTION_CAPTION_HEIGHT;
            TextMeshProUGUI captionText = LibraryWidgets.Label("Caption-游玩日志", content, L.T("游玩日志"), // l10n-ignore: the object name stays in Chinese
                LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted, FontStyles.Bold);
            LibraryWidgets.TopStrip(captionText.rectTransform, rightColumn + 8f, 0f, 0f, caption - 10f);
            captionText.alignment = TextAlignmentOptions.BottomLeft;
            RectTransform area = LibraryUi.CreateRect("Rounds", content);
            LibraryWidgets.TopStrip(area, rightColumn, 0f, caption, ControlsHeight + 8f - caption);
            _list = LibrarySettingsPanel.ScrollBody(area, out _);

            _empty = LibraryWidgets.Label("Empty", area, L.T("还没有游玩日志。开启测试模式后，每次开局记录一份。"),
                LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.TopStrip(_empty.rectTransform, 8f, 0f, 12f, STATUS_HEIGHT);
        }

        /// <summary>Reads the limits, sizes and rounds again and disarms a pending clear; the tab calls it when shown.</summary>
        internal void Refresh()
        {
            _pendingClear = null;
            _status.text = Hint;
            using (FrameSpans.Measure("logs.sizes"))
            {
                _refreshSystem();
                _refreshPlay();
            }
            RefreshRounds();
        }

        private Action AddGroup(RectTransform content, LibrarySettingRows rows, string title, string limitTitle, int lines, float top,
            int maximum, Func<int> getLimit, Action<int> setLimit, Func<long> bytes, Action clear,
            out LibrarySettingRows.Section section)
        {
            section = rows.AddSection(content, title, lines, 0f, 0f, top);
            var row = section.AddRow(limitTitle, out _);
            var field = LibraryWidgets.TextField("Limit", row, 50f, $"1–{maximum}");
            field.contentType = TMP_InputField.ContentType.IntegerNumber;
            field.characterLimit = 9;
            LibraryWidgets.Place((RectTransform)field.transform, _right, _right, new Vector2(-16f, 0f), new Vector2(180f, 50f));
            var usage = section.AddRow(L.T("占用空间"), out _);
            var size = LibraryWidgets.Label("Size", usage, "", 22f, LibraryTheme.Colors.TextSecondary,
                alignment: TextAlignmentOptions.Right);
            LibraryWidgets.Place(size.rectTransform, _right, _right, new Vector2(-194f, 0f), new Vector2(240f, 50f));
            var button = LibraryWidgets.PillButton("Clear", usage, L.T("清空"), null, 160f, 50f,
                LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.Place((RectTransform)button.transform, _right, _right, new Vector2(-16f, 0f), new Vector2(160f, 50f));
            var label = button.GetComponentInChildren<TextMeshProUGUI>(true);

            field.onEndEdit.AddListener(text =>
            {
                if (!int.TryParse(text, out int value) || value < 1 || value > maximum)
                {
                    Refresh();
                    _status.text = L.T("请输入 1 到 {0} 之间的整数。", maximum);
                    return;
                }
                if (value != getLimit()) Apply(() => setLimit(value));
                else Refresh();
            });
            button.onClick.AddListener(() =>
            {
                if (_pendingClear == button)
                {
                    Apply(clear);
                    return;
                }
                Refresh();
                _pendingClear = button;
                label.text = L.T("确认清空");
                // L10N: {0} 是「系统日志」或「游玩测试日志」
                _status.text = L.T("再次点击将删除全部{0}。", title);
            });
            return () =>
            {
                field.SetTextWithoutNotify(getLimit().ToString());
                label.text = L.T("清空");
                try
                {
                    size.text = FormatBytes(bytes());
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    size.text = L.T("读取失败");
                }
            };
        }

        private static string Hint => L.T("旧版追踪和延迟采样缺少局标识，每个文件按一局计入。");

        private static string FormatBytes(long n) =>
            n < 1024 ? $"{n} B" : n < 1048576 ? $"{n / 1024d:0.#} KiB" : $"{n / 1048576d:0.##} MiB";

        private void Apply(Action change)
        {
            try
            {
                change();
                Refresh();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Refresh();
                _status.text = L.T("无法更新日志，请刷新后重试。");
            }
        }

        // ------------------------------------------------------------------ rounds

        private void RefreshRounds()
        {
            IReadOnlyList<PlayLogRound> rounds;
            try
            {
                using (FrameSpans.Measure("logs.list")) rounds = LocalLogs.ListRounds();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                rounds = Array.Empty<PlayLogRound>();
            }

            // Rebuilt only when the rounds changed, so a button never destroys itself while it is being tapped.
            var signature = new StringBuilder();
            foreach (PlayLogRound round in rounds)
            {
                signature.Append(round.Id).Append('|').Append(round.Bytes).Append('|').Append(round.Song).Append('\n');
            }
            if (_roundGroup != null && signature.ToString() == _listed)
            {
                return;
            }

            _listed = signature.ToString();
            if (_roundGroup != null)
            {
                _roundGroup.transform.SetParent(null, false);
                if (Application.isPlaying) UnityEngine.Object.Destroy(_roundGroup);
                else UnityEngine.Object.DestroyImmediate(_roundGroup);
            }

            int count = Mathf.Min(rounds.Count, MAX_LISTED_ROUNDS);
            _empty.gameObject.SetActive(count == 0);
            Image group = LibraryWidgets.Panel("RoundGroup", _list, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
            _roundGroup = group.gameObject;
            LibraryWidgets.TopStrip(group.rectTransform, 0f, 0f, 0f, count * ROUND_HEIGHT);
            group.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            LibraryWidgets.Outline(group, LibraryTheme.Radius.ROW);
            group.gameObject.SetActive(count > 0);
            using (FrameSpans.Measure("logs.rows"))
            {
                for (int i = 0; i < count; i++)
                {
                    AddRound(group.rectTransform, rounds[i], i);
                }
            }

            _list.sizeDelta = new Vector2(0f, count * ROUND_HEIGHT + 8f);
        }

        private void AddRound(RectTransform group, PlayLogRound round, int index)
        {
            RectTransform row = LibraryUi.CreateRect("Round-" + round.Id, group);
            LibraryWidgets.TopStrip(row, 0f, 0f, index * ROUND_HEIGHT, ROUND_HEIGHT);
            if (index > 0)
            {
                Image divider = LibraryUi.CreateImage("Divider", row, LibraryTheme.Colors.Hairline);
                divider.raycastTarget = false;
                LibraryWidgets.TopStrip(divider.rectTransform, 24f, 0f, 0f, 1f);
            }

            bool named = !string.IsNullOrEmpty(round.Song);
            TextMeshProUGUI song = LibraryWidgets.Label("Song", row, named ? round.Song : L.T("未记录歌曲"), 22f,
                named ? LibraryTheme.Colors.TextPrimary : LibraryTheme.Colors.TextSecondary);
            Button export = LibraryWidgets.PillButton("Export", row, L.T("导出"), null, ROUND_EXPORT_MAX, 50f,
                LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary);
            float exportWidth = LibraryWidgets.FitPill(export, ROUND_EXPORT_MIN, ROUND_EXPORT_MAX);
            LibraryWidgets.Place((RectTransform)export.transform, _right, _right, new Vector2(-16f, 0f), new Vector2(exportWidth, 50f));
            float textRight = exportWidth + 36f;
            LibraryWidgets.Inset(song.rectTransform, 24f, 36f, textRight, 10f);
            TextMeshProUGUI detail = LibraryWidgets.Label("Detail", row,
                round.StartedAt.ToString("yyyy-MM-dd HH:mm:ss") + "  ·  " + FormatBytes(round.Bytes),
                LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            LibraryWidgets.Inset(detail.rectTransform, 24f, 10f, textRight, 42f);

            string id = round.Id;
            // L10N: 填进「正在导出{0}…」「已导出{0}。」里的名词短语
            string what = named ? L.T("「{0}」的日志", round.Song) : L.T("这一局的日志");
            export.onClick.AddListener(() => Export(directory => LocalLogs.WriteRoundArchive(id, directory), what));
        }

        /// <summary>Packs what <paramref name="write"/> collects and hands it to the system's save dialog.</summary>
        private async void Export(Func<string, string> write, string what)
        {
            if (_exporting)
            {
                return;
            }

            _exporting = true;
            Refresh();
            // L10N: {0} 是「系统日志」或「这一局的日志」这类名词短语
            _status.text = L.T("正在导出{0}…", what);
            try
            {
                bool saved = await LocalLogExport.ExportAsync(write);
                // The card may be gone by the time the dialog closes.
                if (_status == null) return;
                Refresh();
                // L10N: {0} 是「系统日志」或「这一局的日志」这类名词短语
                if (saved) _status.text = L.T("已导出{0}。", what);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException)
            {
                Debug.LogWarning("[Logs] Export failed: " + e.Message);
                if (_status == null) return;
                Refresh();
                // L10N: {0} 是系统给出的错误信息，通常是英文
                _status.text = L.T("导出失败：{0}", e.Message);
            }
            finally
            {
                _exporting = false;
            }
        }
    }
}
