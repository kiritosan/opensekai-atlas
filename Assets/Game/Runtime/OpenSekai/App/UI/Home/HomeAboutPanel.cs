using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 关于: the emblem, the name and version, one line on what the app is, and where its code,
    /// fonts, sounds and art come from (the same sources docs/operations/asset-provenance.md lists).
    /// </summary>
    internal sealed class HomeAboutPanel
    {
        private const float CARD_WIDTH = 940f;
        private const float CARD_HEIGHT = 640f;
        private const float EMBLEM_SIZE = 176f;

        private readonly LibraryModal _modal;

        internal HomeAboutPanel(RectTransform parent)
        {
            RectTransform root = LibraryUi.CreateRect("About", parent);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(CARD_WIDTH, CARD_HEIGHT), L.T("关于"), Hide);
            RectTransform body = _modal.Body;
            Vector2 topLeft = new Vector2(0f, 1f);

            RectTransform emblemFrame = LibraryUi.CreateRect("EmblemFrame", body);
            LibraryWidgets.Place(emblemFrame, topLeft, topLeft, new Vector2(-8f, 6f), new Vector2(EMBLEM_SIZE, EMBLEM_SIZE));
            var emblem = new BrandEmblem(emblemFrame, "Emblem");
            LibraryUi.Stretch(emblem.Root);

            float textLeft = EMBLEM_SIZE + 24f;
            TextMeshProUGUI name = HomeView.CreateWordmark("Name", body, 54f, 12f);
            // The condensed face's line is taller than its capitals; ellipsising would hide it.
            name.overflowMode = TextOverflowModes.Overflow;
            Strip(name.rectTransform, textLeft, 0f, 72f);

            TextMeshProUGUI version = LibraryWidgets.Label(
                "Version", body, L.T("版本 {0}", Application.version), LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted);
            Strip(version.rectTransform, textLeft, 72f, 30f);

            TextMeshProUGUI summary = LibraryWidgets.Label(
                // L10N: 关于面板的简介，三行，每行约 20 个汉字宽
                "Summary", body, L.T("开源下落式音游，支持导入本地曲包。\n在 Sonolus 搜索谱面、试听或临时游玩。\n点「下载」将曲包加入曲库，离线也能游玩。"), 22f,
                LibraryTheme.Colors.TextSecondary);
            summary.textWrappingMode = TextWrappingModes.Normal;
            summary.overflowMode = TextOverflowModes.Overflow;
            Strip(summary.rectTransform, textLeft, 120f, 88f);

            // L10N: 关于面板的出处表，左列标题约 3 个汉字宽，右列一行
            string[,] credits =
            {
                { L.T("代码"), "MIT License" },
                { L.T("字体"), L.T("思源黑体 · Noto Sans SC · Barlow Condensed（SIL OFL 1.1）") },
                { L.T("音频"), L.T("自制音效（CC0）· uisfx「zen」界面音效（CC0）") },
                { L.T("美术"), L.T("音符皮肤、HUD、特效与图标均为自制或程序生成") }
            };
            RectTransform list = LibraryUi.CreateRect("Credits", body);
            LibraryWidgets.Inset(list, 0f, 0f, 0f, EMBLEM_SIZE + 44f);
            float rowHeight = LibraryTheme.Layout.SETTING_ROW_HEIGHT - 8f;
            for (int i = 0; i < credits.GetLength(0); i++)
            {
                RectTransform row = LibraryUi.CreateRect("Row" + i, list);
                LibraryWidgets.TopStrip(row, 0f, 0f, i * rowHeight, rowHeight);
                if (i > 0)
                {
                    UnityEngine.UI.Image line = LibraryUi.CreateImage("Divider", row, LibraryTheme.Colors.Hairline);
                    line.raycastTarget = false;
                    LibraryWidgets.TopStrip(line.rectTransform, 0f, 0f, 0f, 1f);
                }

                TextMeshProUGUI label = LibraryWidgets.Label("Label", row, credits[i, 0], LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextMuted);
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = new Vector2(0f, 1f);
                label.rectTransform.pivot = new Vector2(0f, 0.5f);
                label.rectTransform.offsetMin = Vector2.zero;
                label.rectTransform.offsetMax = new Vector2(96f, 0f);
                TextMeshProUGUI value = LibraryWidgets.Label("Value", row, credits[i, 1], LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextPrimary);
                LibraryWidgets.Inset(value.rectTransform, 96f, 0f, 0f, 0f);
            }

            root.gameObject.SetActive(false);

            void Strip(RectTransform rect, float left, float top, float height)
            {
                rect.anchorMin = topLeft;
                rect.anchorMax = Vector2.one;
                rect.pivot = topLeft;
                rect.offsetMin = new Vector2(left, -top - height);
                rect.offsetMax = new Vector2(0f, -top);
            }
        }

        internal bool IsOpen => _modal.IsOpen;

        internal void Show() => _modal.Open();

        internal void Hide() => _modal.Close();

        internal void Dispose() => _modal.Dispose();
    }
}
