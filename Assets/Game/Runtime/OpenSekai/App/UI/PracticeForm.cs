using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;

namespace OpenSekai.App.UI
{
    internal static class PracticeForm
    {
        /// <summary>Chart seconds written as "62.5", or as minutes and seconds, "1:02.5".</summary>
        internal static double Seconds(string value)
        {
            string text = (value ?? string.Empty).Trim().Replace('：', ':');
            int colon = text.IndexOf(':');
            if (colon < 0)
            {
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
                    && !double.IsInfinity(seconds) && !double.IsNaN(seconds)) return seconds;
            }
            else if (colon > 0 && colon < text.Length - 1 && colon == text.LastIndexOf(':')
                && int.TryParse(text.Substring(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)
                && double.TryParse(text.Substring(colon + 1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double rest)
                && rest < 60d)
            {
                return minutes * 60d + rest;
            }

            throw new FormatException(L.T("请输入有效的时间，例如 62.5 或 1:02.5。"));
        }

        /// <summary>
        /// "1:02.437" for 62.437 seconds: minutes, then seconds with only the decimals they need (up
        /// to three, so <see cref="Seconds"/> reads back what was saved). A time before the chart's
        /// zero stays in plain seconds.
        /// </summary>
        internal static string Time(double seconds)
        {
            if (seconds < 0d) return seconds.ToString("0.###", CultureInfo.InvariantCulture);
            double rounded = Math.Round(seconds, 3);
            int minutes = (int)(rounded / 60d);
            double rest = rounded - minutes * 60d;
            return minutes.ToString(CultureInfo.InvariantCulture) + ":" + rest.ToString("00.###", CultureInfo.InvariantCulture);
        }

        /// <summary>A clip's range for a line of text: "1:02.4 – 1:15.8", or "– 谱尾" when it plays to the end.</summary>
        internal static string Range(double from, double? to) => Time(from) + " – " + (to.HasValue ? Time(to.Value) : L.T("谱尾"));

        /// <summary>How long a range lasts, "13.4 秒"; null when it plays to the end.</summary>
        internal static string Length(double from, double? to) =>
            to.HasValue ? L.T("{0} 秒", (to.Value - from).ToString("0.#", CultureInfo.InvariantCulture)) : null;

        /// <summary>
        /// A template's passes for a line of text: "0.5x → 0.7x → 1x". A rest saved by an older
        /// version is left out: a clip covers the jump before every pass instead.
        /// </summary>
        internal static string Describe(PracticeTemplate template) =>
            string.Join(" → ", template.Steps.Where(step => step.Kind == PracticeStepKind.Play)
                .Select(step => step.Speed.ToString("0.###", CultureInfo.InvariantCulture) + "x"));

        /// <summary>A second's grace past the song's length, for the chart's offset against its music.</summary>
        private const double SONG_END_GRACE = 1d;

        /// <param name="songSeconds">
        /// How long the song is, when known: a range past it would save but play nothing, or less than it
        /// says (the live clamps it to the song), so it is refused with the length (X-G3).
        /// </param>
        internal static (double start, double? end) ReadRange(string from, string to, double? songSeconds = null)
        {
            double start = string.IsNullOrWhiteSpace(from) ? 0d : Seconds(from);
            double? end = string.IsNullOrWhiteSpace(to) ? null : Seconds(to);
            if (end.HasValue && end.Value <= start) throw new FormatException(L.T("结束时间必须晚于开始时间。"));
            if (songSeconds > 0d)
            {
                if (start >= songSeconds.Value)
                    throw new FormatException(L.T("开始时间超出了歌曲长度（{0}）。", Time(songSeconds.Value)));
                if (end > songSeconds.Value + SONG_END_GRACE)
                    throw new FormatException(L.T("结束时间超出了歌曲长度（{0}），留空即练到谱尾。", Time(songSeconds.Value)));
            }

            return (start, end);
        }

        internal static float Speed(string value)
        {
            if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float speed)
                && speed >= PracticeStep.MIN_SPEED && speed <= PracticeStep.MAX_SPEED) return speed;
            throw new FormatException(L.T("倍速范围为 {0} 至 {1}。", PracticeStep.MIN_SPEED, PracticeStep.MAX_SPEED));
        }

        internal static PracticeTemplate ReadSequence(string name, string sequence)
        {
            var steps = new List<PracticeStep>();
            foreach (string field in sequence.Split(',', '，'))
            {
                string token = field.Trim();
                if (token.Length < 2) throw new FormatException(L.T("请用逗号分隔每一遍的倍速，例如 0.5x, 0.7x, 1x。"));
                string value = token.Substring(0, token.Length - 1);
                switch (char.ToLowerInvariant(token[token.Length - 1]))
                {
                    case 'x':
                    case '×':
                        steps.Add(PracticeStep.Play(Speed(value)));
                        break;
                    case 's':
                        throw new FormatException(L.T("每遍练习前会自动倒计时，请从练习序列移除以 s 结尾的休息步骤。"));
                    default:
                        throw new FormatException(L.T("每一遍写成倍速并以 x 结尾，例如 0.7x。"));
                }
            }
            return new PracticeTemplate(name, steps);
        }

        /// <summary>The passes as the editor writes them; a rest saved by an older version is left out.</summary>
        internal static string FormatSequence(PracticeTemplate template) =>
            string.Join(", ", template.Steps.Where(step => step.Kind == PracticeStepKind.Play)
                .Select(step => step.Speed.ToString("R", CultureInfo.InvariantCulture) + "x"));

        /// <summary>The template with only its passes, for a clip saved while rests still existed.</summary>
        internal static PracticeTemplate WithoutRests(PracticeTemplate template) =>
            new PracticeTemplate(template.Name, template.Steps.Where(step => step.Kind == PracticeStepKind.Play));
    }
}
