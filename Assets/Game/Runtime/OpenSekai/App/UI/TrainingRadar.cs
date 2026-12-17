using System.Globalization;
using System.Linq;
using OpenSekai.Shared.Scoring;
using TMPro;
using UnityEngine;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal sealed class TrainingRadar
    {
        private static readonly string[] _names = { L.Mark("点按"), L.Mark("划键"), L.Mark("长条"), L.Mark("摩擦"), L.Mark("尾段") };
        private static readonly string[] _advanced = { L.Mark("速度"), L.Mark("多指"), L.Mark("耐力"), L.Mark("位移"), L.Mark("重复落点") };
        private readonly RectTransform _root;
        private readonly VectorGraphic _chart;
        private readonly TextMeshProUGUI[] _labels = new TextMeshProUGUI[SkillCounts.AXES];
        private readonly TextMeshProUGUI _hint;

        internal TrainingRadar(Transform body)
        {
            _root = LibraryUi.CreateRect("TrainingRadar", body);
            LibraryWidgets.TopStrip(_root, 36, 36, 273, 316);
            _chart = VectorGraphic.Create("Radar", _root);
            LibraryWidgets.Place(_chart.rectTransform, Vector2.up, new Vector2(.5f, .5f), new Vector2(228, -163), new Vector2(250, 250));
            for (int i = 0; i < _labels.Length; i++)
            {
                var label = LibraryWidgets.Label("Axis", _root, "", 20, LibraryTheme.Colors.TextPrimary,
                    alignment: TextAlignmentOptions.Center);
                _labels[i] = label;
                var d = Direction(i);
                LibraryWidgets.Place(label.rectTransform, Vector2.up, new Vector2(.5f, .5f),
                    new Vector2(228 + d.x * 169, -163 + d.y * 138), new Vector2(154, 36));
            }
            _hint = LibraryWidgets.Label("Analysis", _root, "", 23, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.Inset(_hint.rectTransform, 475, 10, 16, 10);
            _hint.textWrappingMode = TextWrappingModes.Normal;
            Hide();
        }

        private static Vector2 Direction(int i)
        {
            float angle = i * Mathf.PI * 2 / SkillCounts.AXES;
            return new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
        }

        internal void Hide() => _root.gameObject.SetActive(false);

        internal void Show(TrainingProgress log, bool advanced = false)
        {
            _root.gameObject.SetActive(true);
            var names = advanced ? _advanced : _names;
            var rates = Enumerable.Range(0, _labels.Length).Select(i => advanced ? log.AdvancedRate(i) : log.PerfectRate(i)).ToArray();
            int weak = -1;
            for (int i = 0; i < rates.Length; i++)
            {
                _labels[i].text = L.T("{0}  {1}", L.T(names[i]),
                    rates[i]?.ToString("P1", CultureInfo.InvariantCulture) ?? "—");
                if (rates[i].HasValue && (weak < 0 || rates[i].Value < rates[weak].Value)) weak = i;
            }
            string suggestion = weak < 0 ? L.T("数据积累中") :
                rates[weak] >= 1 ? L.T("已统计项目均为全 Perfect") : L.T("建议复习 · {0}", L.T(names[weak]));
            string method = advanced ? L.T("每个等级单独算 Perfect 率，再对等级取平均。单级至少 5 个样本。") :
                L.T("按最近 30 局实际判定统计，尾段覆盖最后四分之一时间。");
            _hint.text = L.T("{0}\n\n{1}标有「—」的项目表示样本不足。\n\n回到错题本，优先练反复入选的片段。", suggestion, method);
            _chart.Show((mesh, _) => Draw(mesh, rates), 1f);
        }

        private static void Draw(VectorMesh mesh, double?[] rates)
        {
            Color32 color = LibraryTheme.Colors.DefaultAccent;
            var accent = VectorMesh.Ink.Of(color.r, color.g, color.b);
            Color32 text = LibraryTheme.Colors.TextPrimary;
            var grid = VectorMesh.Ink.Of(text.r, text.g, text.b, .22f);
            for (int i = 0; i < rates.Length; i++)
            {
                int next = (i + 1) % rates.Length;
                var a = Direction(i) * 110;
                var b = Direction(next) * 110;
                mesh.Line(0, 0, a.x, a.y, 1, grid);
                for (float k = .25f; k <= 1; k += .25f)
                    mesh.Line(a.x * k, a.y * k, b.x * k, b.y * k, 1, grid);
                if (!rates[i].HasValue) continue;
                a *= (float)rates[i].Value;
                mesh.Line(0, 0, a.x, a.y, 3, accent);
                if (!rates[next].HasValue) continue;
                b *= (float)rates[next].Value;
                mesh.Triangle(default, new VectorMesh.Point(a.x, a.y), new VectorMesh.Point(b.x, b.y), accent.With(.24f));
                mesh.Line(a.x, a.y, b.x, b.y, 3, accent);
            }
        }
    }
}
