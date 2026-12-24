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
        private TextMeshProUGUI _fastHint;
        private TextMeshProUGUI _slowHint;
        private TextMeshProUGUI _comboTitle;
        private double _fastAt;
        private double _slowAt;
        private readonly char[] _digits = new char[7];
        private TextMeshProUGUI _mixSpeed;
        private RectTransform _verdict;
        private RawImage _gradeArt;

        private void BuildHud(RectTransform highway, DjLayout layout)
        {
            _combo = _rate = _fastHint = _slowHint = _comboTitle = _mixSpeed = null;
            _fastAt = _slowAt = double.NegativeInfinity;
            _verdict = null;
            _gradeArt = null;
            if (_theme["dj.lane.hud"] == null || _theme["dj.lane.perfect"] != null)
            {
                if (_theme["dj.lane.panel"] == null || _theme["dj.lane.perfect"] == null)
                {
                    var info = LibraryUi.CreateRect("LaneHud", highway);
                    float shift = layout.KeyLeft + layout.KeyWidth * .5f - .5f;
                    Area(info, shift, 0, 1 + shift, 1);
                    if (layout.Mix)
                    {
                        float right = Mathf.Max(.704f, layout.Right + .012f);
                        Label(_stage, L.Keep("SCORE"), right, .934f, .832f, .96f, 15, Color.white, TextAlignmentOptions.Left);
                        _score = Label(_stage, "0000000", right, .89f, .855f, .943f, 37, Color.white, TextAlignmentOptions.Left);
                        Label(_stage, L.Keep("SONG TITLE"), right, .855f, .95f, .886f, 15, _muted, TextAlignmentOptions.Left);
                        Label(_stage, LibraryModel.BuildTitle(Current), right, .819f, .98f, .862f, 24, Color.white, TextAlignmentOptions.Left);
                        Label(_stage, L.Keep("ONE MORE MIX"), .027f, .918f, layout.Left - .015f, .975f, 30, Color.white, TextAlignmentOptions.Left);
                        _mixSpeed = Label(_stage, $"{_keys}K   /   {DjLayout.Speed / 10f:0.0}x", .028f, .865f, layout.Left - .015f, .919f, 19, _muted, TextAlignmentOptions.Left);
                    }
                    else
                    {
                        float x = layout.WingStart(true) + .016f;
                        float end = x + layout.Width - .032f;
                        float scoreEnd = end - .13f;
                        bool compact = layout.Width < .4f;
                        float scoreX = compact ? x : x + layout.Width * .39f;
                        if (!compact)
                            Label(_stage, L.Keep("ONE MORE MIX"), x, .918f, scoreX - .01f, .975f, 25, Color.white, TextAlignmentOptions.Left);
                        _mixSpeed = Label(_stage, $"{_keys}K   /   {DjLayout.Speed / 10f:0.0}x", x, .83f,
                            x + layout.Width * .34f, .88f, 19, _muted, TextAlignmentOptions.Left);
                        Label(_stage, L.Keep("SCORE"), scoreX, .946f, scoreEnd, .98f, 15, Color.white, TextAlignmentOptions.Left);
                        _score = Label(_stage, "0000000", scoreX, .884f, scoreEnd, .948f, 34, Color.white, TextAlignmentOptions.Left);
                        Label(_stage, LibraryModel.BuildTitle(Current), x + layout.Width * .36f, .83f, end, .88f, 23, Color.white, TextAlignmentOptions.Left);
                    }
                    _combo = Label(info, "", .39f, .749f, .61f, .875f, 98, new Color32(255, 255, 255, 178));
                    _comboTitle = Label(info, L.Keep("C O M B O"), .39f, .69f, .61f, .763f, 28, new Color32(247, 231, 255, 170));
                    _comboTitle.fontStyle = FontStyles.Normal;
                    _comboTitle.enabled = false;
                    Gradient(_combo, new Color32(255, 169, 218, 255));
                    _rate = Label(info, "100.00%", .432f, .459f, .568f, .503f, 18, Color.white);
                    _fastHint = Label(info, L.Keep("FAST"), .39f, .505f, .48f, .568f, 27, new Color32(164, 172, 255, 0));
                    _slowHint = Label(info, L.Keep("SLOW"), .52f, .505f, .61f, .568f, 27, new Color32(255, 139, 201, 0));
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

        internal static float HintAlpha(double age) =>
            age < 0 || age >= 1 ? 0 : 1 - Mathf.SmoothStep(0, 1, (float)(age * 6 - 5));

        internal static void ScoreDigits(int score, char[] digits)
        {
            for (int i = digits.Length - 1; i >= 0; i--)
            {
                digits[i] = (char)('0' + score % 10);
                score /= 10;
            }
        }

        private void AnimateMixHud(double time)
        {
            _fastHint.alpha = HintAlpha(time - _fastAt);
            _slowHint.alpha = HintAlpha(time - _slowAt);
            float age = (float)(time - _feedbackUntil + .24);
            float pulse = Mathf.Clamp01(Mathf.Min(age * 60, (.1f - age) * 12));
            _combo.rectTransform.localScale = new Vector3(1 + .02f * pulse, 1 + .04f * pulse, 1);
        }

        private void RefreshHud(double time)
        {
            if (_combo == null)
            {
                _score.SetText("{0}     /     {1}", (float)_run.Score, (float)_run.Combo);
                _feedback.color = _run.Last == DjGrade.Miss ? DjBoard.Pink : DjBoard.Mint;
                return;
            }
            if (_rate != null)
            {
                ScoreDigits(_run.Score, _digits);
                _score.SetCharArray(_digits);
                _combo.enabled = _comboTitle.enabled = _run.Combo > 0;
            }
            else _score.SetText("{0}", (float)_run.Score);
            _combo.SetText("{0}", (float)_run.Combo);
            if (_rate != null)
            {
                int value = Mathf.RoundToInt(_run.Rate * 100);
                _rate.SetText("{0}.{1}{2}%", value / 100, value / 10 % 10, value % 10);
                if (_run.LastTiming < 0) _fastAt = time;
                if (_run.LastTiming > 0) _slowAt = time;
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
