using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using TMPro;
using UnityEngine;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal sealed class CompanionAlbum : IDisposable
    {
        private readonly LibraryModal _modal;
        private readonly TextMeshProUGUI _report, _hint;
        private readonly TextMeshProUGUI[] _cards = new TextMeshProUGUI[3];
        private readonly TMP_InputField _birthday;
        private CompanionBook _book;
        private string[] _keys;
        private int _index;
        internal bool IsOpen => _modal.IsOpen;

        internal CompanionAlbum(Transform parent)
        {
            var root = LibraryUi.CreateRect("CompanionAlbum", parent);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(1060, 620), L.T("同行纪念册"), Close, withSubtitle: true);
            _modal.Subtitle.richText = false;
            for (int i = 0; i < _cards.Length; i++)
            {
                var card = LibraryWidgets.Panel("Memory", _modal.Body, 20, LibraryTheme.Colors.Control);
                LibraryWidgets.Place(card.rectTransform, Vector2.up, Vector2.up, new Vector2(330 * i, 0), new Vector2(316, 112));
                var label = _cards[i] = LibraryWidgets.Label("Date", card.transform, "", 24,
                    LibraryTheme.Colors.TextPrimary, alignment: TextAlignmentOptions.Center);
                LibraryUi.Stretch(label.rectTransform);
            }
            _report = LibraryWidgets.Label("Week", _modal.Body, "", 22, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.TopStrip(_report.rectTransform, 0, 0, 126, 138);
            _report.richText = false;
            _report.textWrappingMode = TextWrappingModes.Normal;
            _hint = LibraryWidgets.Label("Hint", _modal.Body, "", 19, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.TopStrip(_hint.rectTransform, 0, 0, 265, 54);
            _birthday = LibraryWidgets.TextField("Birthday", _modal.Body, 58, L.T("生日月日，如 0309"));
            _birthday.characterLimit = 4;
            _birthday.contentType = TMP_InputField.ContentType.IntegerNumber;
            LibraryWidgets.TopStrip(_birthday.GetComponent<RectTransform>(), 0, 708, 338, 58);
            void Add(string text, int x, UnityEngine.Events.UnityAction click)
            {
                var button = LibraryWidgets.PillButton(text, _modal.Body, text, click, 202, 58,
                    LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 21);
                LibraryWidgets.Place((RectTransform)button.transform, Vector2.up, Vector2.up,
                    new Vector2(x, -338), new Vector2(202, 58));
            }
            Add(L.T("保存生日"), 290, SaveBirthday);
            Add(L.T("上一位"), 555, () => Move(-1));
            Add(L.T("下一位"), 775, () => Move(1));
            _modal.Close();
        }

        internal void Open(CompanionBook book, string current)
        {
            _book = book;
            _keys = new[] { current }.Concat(book.Bonds.Keys.OrderBy(k => k, StringComparer.Ordinal)).Distinct().ToArray();
            _index = 0;
            Move(0);
            _birthday.SetTextWithoutNotify(book.Birthday ?? "");
            _hint.text = L.T("生日仅记录月日，留空保存可清除。同行累计达到 10、50、100 点经验会解锁新称号。");
            try { _report.text = Weekly(TrainingHistory.Completed(), AtlasFootprintView.GameToday); }
            catch (Exception error) { _report.text = L.T("周报读取失败 · {0}", error.Message); }
            _modal.Open();
        }

        internal static string Weekly(IEnumerable<CustomMusicScorePlayHistoryRecord> history, DateTime end)
        {
            string to = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string from = end.AddDays(-6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var plays = history.Where(p => string.CompareOrdinal(p.GameDay, from) >= 0 &&
                string.CompareOrdinal(p.GameDay, to) <= 0).ToArray();
            string period = L.T("全档案周报    {0} 至 {1}", from, to);
            if (plays.Length == 0) return L.T("{0}\n这七天还没有手动完成记录，选一首熟悉的曲子热身吧。", period);
            int days = plays.Select(p => p.GameDay).Distinct().Count();
            int fc = plays.Count(p => p.IsFullCombo || p.IsAllPerfect);
            int ap = plays.Count(p => p.IsAllPerfect);
            double rate = plays.Sum(p => (double)p.PerfectCount) / Math.Max(1, plays.Sum(p => (double)p.TotalComboCount));
            string advice = fc < plays.Length / 2d ? L.T("优先复习错题本里的断连片段。") :
                ap < fc ? L.T("从已经全连的曲子中选一首冲 AP 吧。") : L.T("尝试一个新的专项训练吧。");
            string practice = L.N("练习 {0} 天", "练习 {0} 天", days);
            string completed = L.N("完成 {0} 局", "完成 {0} 局", plays.Length);
            string fullCombo = L.N("FC（含 AP）{0} 局", "FC（含 AP）{0} 局", fc);
            string allPerfect = L.N("AP {0} 局", "AP {0} 局", ap);
            string stats = L.T("{0}  ·  {1}  ·  {2}  ·  {3}", practice, completed, fullCombo, allPerfect);
            return L.T("{0}\n{1}\nPerfect 率 {2}    {3}", period, stats,
                rate.ToString("P1", CultureInfo.InvariantCulture), advice);
        }

        private void Move(int delta)
        {
            _index = (_index + delta + _keys.Length) % _keys.Length;
            string key = _keys[_index];
            if (!_book.Bonds.TryGetValue(key, out var bond)) bond = new CompanionBond();
            _modal.Subtitle.text = $"{_index + 1} / {_keys.Length}   {bond.Title}  ·  Lv.{1 + bond.Experience / 10}  ·  {key}";
            string Date(DateTime d) => d == default ? L.T("待解锁") : d.ToString("yyyy-MM-dd");
            _cards[0].text = L.T("首次同行") + "\n" + Date(bond.First);
            _cards[1].text = L.T("首次掌握") + "\n" + Date(bond.Mastery);
            _cards[2].text = L.T("首次 AP") + "\n" + Date(bond.Perfect);
        }

        private void SaveBirthday()
        {
            string value = _birthday.text;
            if (!CompanionBook.ValidBirthday(value)) { _hint.text = L.T("请使用四位月日，如 0309。留空保存可清除。"); return; }
            string previous = _book.Birthday;
            try
            {
                _book.Birthday = value;
                PlayerProfileStore.Local.SaveCompanions(_book);
                _hint.text = value.Length == 0 ? L.T("已清除生日") : L.T("已保存生日，伙伴将在当天送上问候。");
            }
            catch (Exception error) { _book.Birthday = previous; _hint.text = L.T("保存失败 · {0}", error.Message); }
        }

        internal void Close() => _modal.Close();
        public void Dispose() => _modal.Dispose();
    }
}
