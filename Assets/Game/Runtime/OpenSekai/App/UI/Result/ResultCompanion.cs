using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using Sekai.Live;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed class ResultCompanion
    {
        private readonly RectTransform _panel;
        private readonly Button _button;
        private readonly TextMeshProUGUI _caption, _line;
        private readonly RawImage _image;
        private CancellationTokenSource _loading;
        private CompanionStage _stage;
        private (string Caption, string Line, LiveCompanionPose Pose, int Voice) _reaction;
        private static string _lastChart;
        private static WeakReference<PlayResult> _last;
        private static int _failures;

        internal ResultCompanion(RectTransform cover)
        {
            _panel = LibraryWidgets.Panel("Partner", cover, 25, LibraryTheme.Colors.Control).rectTransform;
            LibraryUi.Stretch(_panel);
            _image = LibraryUi.CreateRect("Portrait", _panel).gameObject.AddComponent<RawImage>();
            _image.raycastTarget = false;
            LibraryWidgets.Place(_image.rectTransform, Vector2.up, Vector2.up, new Vector2(75, -6), new Vector2(270, 270));
            _line = LibraryWidgets.Label("Reaction", _panel, "", 20, LibraryTheme.Colors.TextPrimary,
                alignment: TextAlignmentOptions.Center);
            _line.textWrappingMode = TextWrappingModes.Normal;
            LibraryWidgets.TopStrip(_line.rectTransform, 14, 14, 274, 72);
            _button = LibraryWidgets.PillButton("PartnerReaction", cover, "", Toggle, 300, 54,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 20);
            LibraryWidgets.Place((RectTransform)_button.transform, Vector2.up, Vector2.up,
                new Vector2(60, -350), new Vector2(300, 54));
            _caption = _button.GetComponentInChildren<TextMeshProUGUI>();
            Close();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            _last = null;
            _lastChart = null;
            _failures = 0;
        }

        internal static (string Caption, string Line, LiveCompanionPose Pose, int Voice) Reaction(
            ClearAward award, bool record, int failures, int breaks)
        {
            if (failures >= 2) return ("缓一缓吧", $"这首连续 {failures} 次没通过了。休息一下，再从难点前几秒开始吧。", LiveCompanionPose.Coach, 5);
            if (failures == 1) return ("再试一次", "先把断连的片段放慢，找到节奏后再回到原速。", LiveCompanionPose.Failure, 3);
            if (award == ClearAward.AllPerfect) return ("全 Perfect！", "每一个判定都拿到了 Perfect！今天这一局值得纪念。", LiveCompanionPose.AllPerfect, 6);
            if (award == ClearAward.FullCombo) return (record ? "全连 · 积分新高" : "全连达成", "从头到尾没有断连！看看偏移统计，下一步试试冲 AP。", LiveCompanionPose.FullCombo, 2);
            if (record) return ("单谱积分新高", "这首的最高积分又提升了，保持这个节奏！", LiveCompanionPose.Celebrate, 1);
            if (breaks is > 0 and <= 3) return ("就差一点", $"只有 {breaks} 个断连判定了，去错题本复习一下吧。", LiveCompanionPose.Coach, 5);
            return ("演奏完成", "辛苦了！看看今天的训练报告，或者挑首喜欢的歌放松一下。", LiveCompanionPose.Clear, 1);
        }

        internal void Bind(PlayResult result, RankingSettlement ranking)
        {
            Close();
            bool show = !result.IsAuto && result.AutoCount == 0 && !result.IsPractice &&
                result.Kind is PlayResultKind.Completed or PlayResultKind.Failed;
            _button.gameObject.SetActive(show);
            if (!show) return;
            string chart = ranking?.ScoreKey ?? result.MistakeChartHash ?? result.PackageDirectory;
            if (_last == null || !_last.TryGetTarget(out var previous) || previous != result)
            {
                _last = new WeakReference<PlayResult>(result);
                _failures = result.Kind == PlayResultKind.Failed ?
                    (!string.IsNullOrEmpty(chart) && chart == _lastChart ? _failures + 1 : 1) : 0;
                _lastChart = chart;
            }
            _reaction = Reaction(result.Award, ranking?.Before.ChartBest.HasValue == true && ranking.ChartImproved,
                _failures, result.Good + result.Bad + result.Miss);
            _caption.text = "伙伴 · " + _reaction.Caption;
        }

        private void Toggle()
        {
            if (_panel.gameObject.activeSelf) { Close(); return; }
            _panel.gameObject.SetActive(true);
            _caption.text = "收起 · 查看封面";
            _line.text = _reaction.Line;
            _loading = new CancellationTokenSource();
            Load(_loading.Token).Forget();
        }

        private async UniTaskVoid Load(CancellationToken token)
        {
            CompanionStage pending = null;
            try
            {
                await UniTask.NextFrame(cancellationToken: token);
                var store = await MaterialPackStore.OpenSharedAsync();
                token.ThrowIfCancellationRequested();
                var bindings = store.Bind(store.List().ActiveConfiguration());
                var prefs = PlayerProfileStore.Local.ReadCompanions().Preferences ?? new CompanionPreferences();
                bool light = prefs.Light(SystemInfo.systemMemorySize, SystemInfo.processorCount);
                for (;;)
                {
                    pending = new CompanionStage();
                    if (await pending.Load(bindings, _image, light, token))
                    {
                        token.ThrowIfCancellationRequested();
                        _stage = pending;
                        pending = null;
                        _stage.React(_reaction.Pose, _reaction.Voice);
                        return;
                    }
                    if (light) break;
                    pending.Dispose();
                    pending = null;
                    light = true;
                }
                LibraryWidgets.TopStrip(_line.rectTransform, 28, 28, 50, 230);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { if (!token.IsCancellationRequested) Debug.LogWarning("[Result] " + e.Message); }
            finally { pending?.Dispose(); }
        }

        internal void Tick() => _stage?.Tick();

        internal void Close()
        {
            _loading?.Cancel();
            _loading?.Dispose();
            _loading = null;
            _stage?.Dispose();
            _stage = null;
            if (_panel == null) return;
            _image.enabled = false;
            _panel.gameObject.SetActive(false);
            _caption.text = "伙伴 · " + _reaction.Caption;
            LibraryWidgets.TopStrip(_line.rectTransform, 14, 14, 274, 72);
        }
    }
}
