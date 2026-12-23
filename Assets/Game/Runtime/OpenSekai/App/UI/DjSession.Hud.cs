using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession
    {
        private TextMeshProUGUI _combo;
        private TextMeshProUGUI _rate;
        private TextMeshProUGUI _timingHint;
        private TextMeshProUGUI _mixSpeed;
        private RectTransform _verdict;
        private RawImage _gradeArt;

        private void BuildHud(RectTransform highway, DjLayout layout)
        {
            _combo = _rate = _timingHint = null;
            _verdict = null;
            _gradeArt = null;
            if (layout.Mix || _theme["dj.lane.perfect"] != null)
            {
                if (layout.Mix)
                {
                    Label(_stage, L.Keep("SCORE"), .68f, .944f, .84f, .993f, 17, Color.white, TextAlignmentOptions.Left);
                    _score = Label(_stage, "0", .68f, .887f, .89f, .952f, 38, Color.white, TextAlignmentOptions.Left);
                    Label(_stage, LibraryModel.BuildTitle(Current), .68f, .825f, .96f, .886f, 23, Color.white, TextAlignmentOptions.Left);
                    Label(_stage, L.Keep("ONE MORE MIX"), .025f, .91f, .32f, .992f, 34, Color.white, TextAlignmentOptions.Left);
                    _mixSpeed = Label(_stage, $"{_keys}K   /   {DjLayout.Speed / 10f:0.0}x", .026f, .843f, .31f, .91f, 22, _muted, TextAlignmentOptions.Left);
                    _combo = Label(highway, "", .39f, .75f, .61f, .875f, 88, new Color32(255, 255, 255, 200));
                    Label(highway, L.Keep("C O M B O"), .39f, .69f, .61f, .76f, 23, _muted);
                    Gradient(_combo, new Color32(255, 169, 218, 255));
                    _rate = Label(highway, "100.00%", .432f, .458f, .568f, .50f, 17, Color.white);
                    _timingHint = Label(highway, "", .385f, .505f, .615f, .559f, 23, Color.white);
                    _timingHint.fontStyle = FontStyles.Bold | FontStyles.Italic;
                }
                else
                {
                    Art(_stage, "dj.lane.score", .45f, .869f, .805f, .998f);
                    Label(_stage, L.Keep("SCORE"), .47f, .943f, .65f, .986f, 18, _muted);
                    Label(_stage, L.Keep("COMBO"), .66f, .943f, .79f, .986f, 18, DjBoard.Pink);
                    _score = Label(_stage, "0", .47f, .878f, .65f, .949f, 38, Color.white);
                    _combo = Label(_stage, "0", .66f, .878f, .79f, .949f, 38, Color.white);
                }
                _verdict = LibraryUi.CreateRect("Grade", highway);
                float center = layout.KeyLeft + layout.KeyWidth / 2;
                float bottom = layout.Line + .105f;
                Area(_verdict, center - layout.KeyWidth * .34f, bottom, center + layout.KeyWidth * .34f, bottom + .08f);
                _gradeArt = _verdict.gameObject.AddComponent<RawImage>();
                _gradeArt.raycastTarget = false;
                _feedback = Label(_verdict, "", 0, 0, 1, 1, 34, Color.white);
                _verdict.gameObject.SetActive(false);
                return;
            }
            if (_theme["dj.lane.hud"] == null)
            {
                Label(_stage, L.Keep("SCORE   /   COMBO"), .46f, .949f, .8f, .992f, 18, _muted);
                _score = Label(_stage, "0     /     0", .46f, .872f, .8f, .951f, 37, Color.white);
                _feedback = Label(highway, "", layout.Left, .65f, layout.Right, .78f, 35, DjBoard.Mint);
                return;
            }

            void Art(Transform parent, string slot, float x, float y, float right, float top)
            {
                var texture = _theme[slot];
                if (texture == null) return;
                var rect = LibraryUi.CreateRect(slot, parent);
                Area(rect, x, y, right, top);
                var image = rect.gameObject.AddComponent<RawImage>();
                image.raycastTarget = false;
                image.texture = texture;
                if (slot == "dj.lane.badge" || slot == "dj.lane.gem")
                {
                    var fit = rect.gameObject.AddComponent<AspectRatioFitter>();
                    fit.aspectRatio = texture.width / (float)texture.height;
                    fit.aspectMode = AspectRatioFitter.AspectMode.WidthControlsHeight;
                }
            }

            TextMeshProUGUI Counter(float x, float right, string title, string motif, Color32 tint)
            {
                var root = LibraryUi.CreateRect(title, _stage);
                Area(root, x, .878f, right, .991f);
                Art(root, motif, 0, .23f, .15f, .75f);
                Art(root, "dj.lane.hud", .15f, .025f, .99f, .085f);
                Label(root, title, .15f, .63f, 1, 1, 18, tint);
                var value = Label(root, "0", .15f, .06f, 1, .69f, 39, Color.white);
                Gradient(value, tint);
                return value;
            }

            _score = Counter(.455f, .646f, L.Keep("SCORE"), "dj.lane.gem", new Color32(144, 220, 255, 255));
            _combo = Counter(.654f, .796f, L.Keep("COMBO"), "dj.lane.badge", new Color32(255, 160, 239, 255));
            var plate = LibraryWidgets.Panel("Verdict", _stage, 24, new Color32(42, 31, 65, 225));
            plate.raycastTarget = false;
            _verdict = plate.rectTransform;
            Area(_verdict, .201f, .885f, .441f, .983f);
            Art(_verdict, "dj.lane.hud", .09f, .02f, .91f, .105f);
            Art(_verdict, "dj.lane.trim", .025f, .21f, .092f, .81f);
            Art(_verdict, "dj.lane.trim", .908f, .21f, .975f, .81f);
            Art(_verdict, "dj.lane.badge", .105f, .31f, .20f, .73f);
            _feedback = Label(_verdict, "", .21f, .08f, .90f, .98f, 42, Color.white);
            _feedback.fontStyle = FontStyles.Bold | FontStyles.Italic;
            _verdict.gameObject.SetActive(false);
        }

        private static void Gradient(TextMeshProUGUI label, Color32 tint)
        {
            label.enableVertexGradient = true;
            label.colorGradient = new VertexGradient(Color.white, Color.white, tint, tint);
        }

        private void RefreshHud()
        {
            if (_combo == null)
            {
                _score.SetText("{0}     /     {1}", (float)_run.Score, (float)_run.Combo);
                _feedback.color = _run.Last == DjGrade.Miss ? DjBoard.Pink : DjBoard.Mint;
                return;
            }
            _score.SetText("{0}", (float)_run.Score);
            _combo.SetText("{0}", (float)_run.Combo);
            if (_rate != null)
            {
                int value = Mathf.RoundToInt(_run.Rate * 100);
                _rate.SetText("{0}.{1}{2}%", value / 100, value / 10 % 10, value % 10);
                _timingHint.text = _run.LastTiming < 0 ? "FAST" : _run.LastTiming > 0 ? "SLOW" : "";
                _timingHint.color = _run.LastTiming < 0 ? new Color32(124, 158, 255, 255) : DjBoard.Pink;
                _timingHint.alignment = _run.LastTiming < 0 ? TextAlignmentOptions.Left : TextAlignmentOptions.Right;
            }
            _verdict.gameObject.SetActive(true);
            if (_gradeArt != null)
            {
                var texture = _theme[_run.Last switch
                {
                    DjGrade.Perfect => "dj.lane.perfect",
                    DjGrade.Great => "dj.lane.great",
                    DjGrade.Good => "dj.lane.good",
                    _ => "dj.lane.miss"
                }];
                _gradeArt.enabled = texture != null;
                _feedback.enabled = texture == null;
                _verdict.localScale = Vector3.one;
                if (texture != null)
                {
                    _gradeArt.texture = texture;
                    var bounds = _verdict.rect;
                    if (bounds.width <= 0 || bounds.height <= 0) return;
                    float width = Mathf.Min(bounds.width, bounds.height * texture.width / texture.height);
                    _verdict.localScale = new Vector3(width / bounds.width,
                        width * texture.height / texture.width / bounds.height, 1);
                }
                return;
            }
            Gradient(_feedback, _run.Last switch
            {
                DjGrade.Perfect => new Color32(255, 153, 252, 255),
                DjGrade.Great => new Color32(126, 216, 255, 255),
                DjGrade.Good => new Color32(151, 248, 221, 255),
                _ => new Color32(255, 99, 122, 255)
            });
        }
    }
}
