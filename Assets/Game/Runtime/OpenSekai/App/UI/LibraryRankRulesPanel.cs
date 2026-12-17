using System;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 「Ranked 规则」 card, opened from a chart's 详情: which charts are Ranked, how a local copy
    /// keeps that status, how the status is checked, and which plays count toward Best 30.
    /// </summary>
    internal sealed class LibraryRankRulesPanel : IDisposable
    {
        private const float CARD_WIDTH = 1040f;
        private const float CARD_HEIGHT = 900f;
        private const float SCROLL_GUTTER = 16f;

        /// <summary>
        /// The card's text, one translatable paragraph per part so a translator sees each list whole.
        /// Kept in step with RankingRules, Best30Index, ChartRankLookup and CommunityRanks.
        /// </summary>
        internal static string Rules() =>
            Heading(L.T("三个条件都满足才是 Ranked")) +
            Emphasis(L.T("① 在游戏内「服务器」里下载")) +
            // L10N: 「服务器」指游戏内的服务器页面，译名与首页卡片一致
            L.T("游戏靠下载时记下的来源检查 Ranked。从文件导入（包括在浏览器下载后再导入）或本地制作的谱面没有来源，" +
                "一律是 Unranked，即使同一张谱面在发布方那里是 Ranked") + "\n" +
            Emphasis(L.T("② 来自以下来源")) +
            // L10N: 站点名、Staff Pick 和 Spotlight 保留原文
            L.T("· sonolus.sbuga.com 和 sonolus.sekai.best 上的全部谱面\n" +
                "· opensekai.com 标为「上架」的谱面\n" +
                "· UntitledCharts 评为 Staff Pick 或 Spotlight 的谱面\n" +
                "· 玩家在项目仓库申请、经审核收录的谱面（名单随版本更新）\n" +
                "其他服务器的谱面都是 Unranked") + "\n" +
            Emphasis(L.T("③ 与发布版本一致")) +
            L.T("· 谱面文件与发布方的版本完全相同，改动过的谱面会变成 Unranked\n" +
                "· 曲包记录的谱面等级与发布等级相同") + "\n" +
            SECTION_GAP + Heading(L.T("如何确认状态")) +
            // L10N: {0} 是谱面详情卡上的「刷新 Ranked 状态」按钮；「检查」是曲目卡上的按钮，译名与按钮一致
            L.T("· 下载时一并记下状态。有来源链接且状态未知的谱面可点「检查」\n" +
                "· 谱面详情的来源链接下方显示本地记录，点「{0}」可重新联网核验\n" +
                "· 核验收到服务器响应后，同一谱面需等十分钟再核验。网络失败可立即重试\n" +
                "· 返回数据无法解析时记为 Unranked，可从详情页重新核验\n" +
                "· 浏览曲库、打开详情、开局和结算都只读本地记录\n" +
                "· 尚未核验的谱面按 Unranked 计。无来源链接的谱面无法核验", LibraryChartInfoPanel.RefreshLabel) + "\n" +
            SECTION_GAP + Heading(L.T("成绩如何计入 Best 30")) +
            L.T("· 资格在开局时确定，整局按开局时的状态记录\n" +
                "· 手动演奏并通关，结算时生命值大于 0\n" +
                "· 成绩评级达到 C 级（900,000 分）\n" +
                "· 基础积分由谱面等级和分数决定，全连奖励 +5，全 Perfect 奖励 +10，奖励只取较高的一项\n" +
                "· 每张谱面只取最高积分。Best 30 中的谱面积分相加即为 Ranking Score\n" +
                "· Sbuga 与 sekai.best 上同一首歌的同一难度算作一张谱面，最佳成绩和游玩次数也合在一起") + "\n" +
            L.T("Unranked 谱面和不满足条件的成绩仍保存在游玩历史中。");

        private static string Heading(string text) => HEADING + text + HEADING_END;

        private static string Emphasis(string text) => EMPHASIS + text + EMPHASIS_END;

        private const string SECTION_GAP = "\n";
        private const string HEADING = "<size=118%><b><color=#F2F4F7>";
        private const string HEADING_END = "</color></b></size>\n";
        private const string EMPHASIS = "<b><color=#F2F4F7>";
        private const string EMPHASIS_END = "</color></b>\n";

        private readonly LibraryModal _modal;
        private readonly ScrollRect _scroll;
        private readonly RectTransform _content;
        private readonly TextMeshProUGUI _text;

        internal LibraryRankRulesPanel(Transform parent)
        {
            RectTransform root = LibraryUi.CreateRect("LibraryRankRules", parent);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(CARD_WIDTH, CARD_HEIGHT), L.T("Ranked 规则"), Hide);
            RectTransform area = LibraryUi.CreateRect("Rules", _modal.Body);
            LibraryUi.Stretch(area);
            _content = PackWidgets.Scroll(area, out _scroll);
            _text = LibraryUi.CreateText("Text", _content, Rules(), 21f, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            _text.color = LibraryTheme.Colors.TextSecondary;
            _text.richText = true;
            _text.textWrappingMode = TextWrappingModes.Normal;
            _text.overflowMode = TextOverflowModes.Overflow;
            _text.lineSpacing = 18f;
            root.gameObject.SetActive(false);
        }

        internal bool IsOpen => _modal.IsOpen;

        internal void Show()
        {
            _modal.Open();
            Canvas.ForceUpdateCanvases();
            float width = _content.rect.width > 0f
                ? _content.rect.width - SCROLL_GUTTER
                : CARD_WIDTH - LibraryTheme.Layout.MODAL_PADDING * 2f - SCROLL_GUTTER;
            float height = Mathf.Ceil(_text.GetPreferredValues(_text.text, width, 0f).y) + 8f;
            LibraryWidgets.TopStrip(_text.rectTransform, 0f, SCROLL_GUTTER, 0f, height);
            _content.sizeDelta = new Vector2(0f, height);
            _scroll.StopMovement();
            _content.anchoredPosition = Vector2.zero;
        }

        internal void Hide() => _modal.Close();

        public void Dispose() => _modal.Dispose();
    }
}
