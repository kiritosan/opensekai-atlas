using System;
using System.Collections.Generic;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 段位奖励: the plate a passed 段位 gives, drawn large over its name and what it is, with when the
    /// 段位 was first passed and how it has gone since. The 段位 sibling of <see cref="AchievementRewardPanel"/>.
    /// </summary>
    internal sealed class DanRewardPanel : IDisposable
    {
        private const float WIDTH = 1080f;
        private const float HEIGHT = 640f;
        private const float FOOTER = 84f;

        private static readonly Vector2 _medalSize = new Vector2(640f, 136f);

        private readonly RectTransform _root;
        private readonly LibraryModal _modal;
        private MedalPlate _medal;
        private TextMeshProUGUI _name;
        private TextMeshProUGUI _note;
        private Image _footer;
        private Image _footerIcon;
        private TextMeshProUGUI _state;

        /// <summary>Only the card; <see cref="Build"/> fills it, a step a frame while the page is prepared.</summary>
        internal DanRewardPanel(RectTransform layer)
        {
            _root = LibraryUi.CreateRect("DanReward", layer);
            _root.gameObject.SetActive(false);
            LibraryUi.Stretch(_root);
            _modal = new LibraryModal(_root, new Vector2(WIDTH, HEIGHT), L.T("段位奖励"), Close, withSubtitle: true);
        }

        internal IEnumerable<object> Build()
        {
            // The plate over its name, as 成就奖励 draws a medal.
            RectTransform stage = LibraryUi.CreateRect("Stage", _modal.Body);
            LibraryWidgets.Inset(stage, 0f, FOOTER + 16f, 0f, 0f);
            RectTransform picture = LibraryUi.CreateRect("Picture", stage);
            Vector2 center = new Vector2(0.5f, 0.5f);
            LibraryWidgets.Place(picture, center, center, new Vector2(0f, 38f), Vector2.zero);
            _medal = new MedalPlate(picture, "RewardMedal", _medalSize, glow: true);
            yield return null;
            _name = LibraryWidgets.Label("Name", stage, string.Empty, 25f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold,
                TextAlignmentOptions.Center);
            LibraryWidgets.BottomStrip(_name.rectTransform, 0f, 0f, 32f, 36f);
            _note = LibraryWidgets.Label("Note", stage, string.Empty, 18f, LibraryTheme.Colors.TextMuted, FontStyles.Normal,
                TextAlignmentOptions.Center);
            LibraryWidgets.BottomStrip(_note.rectTransform, 0f, 0f, 2f, 28f);

            _footer = LibraryWidgets.Panel("Footer", _modal.Body, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
            LibraryWidgets.BottomStrip(_footer.rectTransform, 0f, 0f, 0f, FOOTER);
            _footerIcon = LibraryWidgets.Icon(_footer.transform, LibraryIcon.Check, LibraryTheme.Colors.TextMuted, 28f);
            LibraryWidgets.Place(_footerIcon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(26f, 0f), new Vector2(28f, 28f));
            _state = LibraryWidgets.Label("RewardState", _footer.transform, string.Empty, 21f, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.Inset(_state.rectTransform, 72f, 0f, 24f, 0f);
        }

        internal bool IsOpen => _modal.IsOpen;

        /// <param name="medal">A 段位's plate.</param>
        /// <param name="attempts">That 段位's attempts, in any order.</param>
        internal void Open(Medal medal, IReadOnlyList<DanAttempt> attempts)
        {
            DanDefinition dan = medal.Dan;
            MedalLook look = MedalLook.Of(medal);
            _modal.Subtitle.text = Subtitle(dan);
            _medal.SetLocked(false);
            _medal.SetLook(look);
            _medal.Shine(0.25f);
            _name.text = L.T("奖牌「{0}」", MedalCopy.Name(medal));
            // L10N: {0} is the medal's tier (铜, 银, 金…).
            _note.text = L.T("{0}段位牌，可以佩戴在个人信息页和首页", MedalCopy.Tier(dan.Tier));

            _footer.color = HomeTheme.Colors.WithAlpha(look.Color, 30);
            _footerIcon.color = look.Color;
            _state.text = State(dan, attempts);
            _modal.Open();
        }

        internal void Close() => _modal.Close();

        public void Dispose()
        {
            _medal?.Dispose();
            _modal.Dispose();
        }

        /// <summary>"「…」  ·  3 首曲目连续挑战，初始生命值 1,000".</summary>
        internal static string Subtitle(DanDefinition dan) =>
            UiText.Quoted(dan.Label) + "  ·  "
            + L.N("{0} 首曲目连续挑战，初始生命值 {1}", "{0} 首曲目连续挑战，初始生命值 {1}", dan.Songs.Count, DanCopy.Number(dan.InitialLife));

        /// <summary>
        /// "首次通过  ·  2026-11-30 21:04  ·  共通过 2 次  ·  最高剩余生命值 640"; only "已通过" when no
        /// passing attempt is kept (its records were imported without them).
        /// </summary>
        internal static string State(DanDefinition dan, IReadOnlyList<DanAttempt> attempts)
        {
            DateTimeOffset? first = null;
            int passes = 0;
            int bestLife = -1;
            foreach (DanAttempt attempt in attempts)
            {
                if (attempt.DefinitionId != dan.Id || attempt.Outcome != DanOutcome.Passed) continue;
                passes++;
                if (first == null || attempt.StartedUtc < first.Value) first = attempt.StartedUtc;
                bestLife = Math.Max(bestLife, attempt.RemainingLife(dan));
            }

            if (passes == 0) return L.T("已通过");
            return L.T("首次通过") + "  ·  " + AchievementCopy.When(first.Value) + "  ·  " + L.N("共通过 {0} 次", "共通过 {0} 次", passes)
                + "  ·  " + DanCopy.BestRemainingLife + " " + DanCopy.Number(bestLife);
        }
    }
}
