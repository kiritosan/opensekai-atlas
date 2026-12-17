// Input for Tools/l10n-extract.ps1's own check (Tools/verify-structure.ps1). Not compiled.
using OpenSekai.Shared.Localization;

namespace Sample
{
    internal static class Sample
    {
        // L10N: 页签，约 3 个汉字宽
        private static readonly string[] _tabs = { L.Mark("游玩"), L.Mark("判定") };

        internal static void Build(int count, string name)
        {
            // L10N: 按钮，约 4 个汉字宽
            Button(L.T("删除"));
            Button(L.TC("menu", "删除"));
            Label(L.T("共 {0} 首", count)); // L10N: 曲库页头的计数
            Label(L.N("{0} 个文件", "{0} 个文件", count));
            Label(L.Eyebrow("SERVER", "发现新谱面"));
            Label(L.T("第一行\n第二行"));
            Label(L.T("拼" + "接"));
            Label(L.T("引号\"和反斜杠\\"));
            Label(L.Keep("FULL COMBO"));
            Label(L.T(_tabs[0]));
            Label(L.T("改过的原文"));
            Label(
                // L10N: 写在参数上方的说明
                L.T("参数行"));
        }

        private static void Button(string text) { }

        private static void Label(string text) { }
    }
}
