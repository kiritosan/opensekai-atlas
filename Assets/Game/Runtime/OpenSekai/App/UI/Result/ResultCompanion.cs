using System;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using OpenSekai.MaterialPacks;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using OpenSekai.Shared.Settings;
using Sekai;
using Sekai.Live;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using OpenSekai.Shared.Localization;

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
        private CancellationTokenSource _voiceLifetime;
        private Task<CompanionVoice> _announcement;
        private TaskCompletionSource<bool> _portraitReady;
        private LiveMaterialAudio _audio;
        private readonly System.Random _random = new();
        private (string Source, int Stage) _completed;
        private WeakReference<PlayResult> _boundResult;
        private int _eventIndex;
        private static int _attempts, _priorFailures;
        private int _score;
        private bool _firstClear;
        private static readonly CompanionPicker _picker = new();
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
            _line.richText = false;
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
            _attempts = _priorFailures = _failures = 0;
        }

        internal static int EventIndex(ClearAward award, bool record, int failures, int breaks)
        {
            if (failures >= 2) return 16;
            if (failures == 1) return 15;
            if (award == ClearAward.AllPerfect) return 10;
            if (award == ClearAward.FullCombo) return 11;
            if (record) return 12;
            return breaks is > 0 and <= 3 ? 13 : 14;
        }

        internal static (string Caption, string Line) Message(int index, bool record = false, int failures = 2, int breaks = 1) =>
            index switch
            {
                16 => (L.T("缓一缓吧"), L.N("这首连续 {0} 次没通过了。休息一下，再从难点前几秒开始吧。", "这首连续 {0} 次没通过了。休息一下，再从难点前几秒开始吧。", failures)),
                15 => (L.T("再试一次"), L.T("先把断连的片段放慢，找到节奏后再回到原速。")),
                10 => (L.T("全 Perfect！"), L.T("每一个判定都拿到了 Perfect！今天这一局值得纪念。")),
                11 => (record ? L.T("全连 · 积分新高") : L.T("全连达成"), L.T("从头到尾没有断连！看看偏移统计，下一步试试冲 AP。")),
                12 => (L.T("单谱积分新高"), L.T("这首的最高积分又提升了，保持这个节奏！")),
                13 => (L.T("就差一点"), L.N("只有 {0} 个断连判定了，去错题本复习一下吧。", "只有 {0} 个断连判定了，去错题本复习一下吧。", breaks)),
                14 => (L.T("演奏完成"), L.T("辛苦了！看看今天的训练报告，或者挑首喜欢的歌放松一下。")),
                _ => throw new ArgumentOutOfRangeException(nameof(index))
            };

        internal static (string Caption, string Line, LiveCompanionPose Pose, int Voice) Reaction(
            ClearAward award, bool record, int failures, int breaks, CompanionPreferences preferences = null)
        {
            int index = EventIndex(award, record, failures, breaks);
            var message = Message(index, record, failures, breaks);
            var action = (preferences ?? new CompanionPreferences()).ActionAt(index);
            return (message.Caption, string.IsNullOrWhiteSpace(action.Line) ? message.Line : action.Line, action.Pose, action.Voice);
        }

        internal void Bind(PlayResult result, RankingSettlement ranking)
        {
            bool fresh = _boundResult == null || !_boundResult.TryGetTarget(out var bound) || bound != result;
            if (fresh)
            {
                Close();
                _boundResult = new WeakReference<PlayResult>(result);
                _completed = LiveHudSkin.TakeCompletedStage();
            }
            else if (_loading != null) return;
            var settings = LiveSettingsStore.Shared.Load();
            bool eligible = Eligible(result);
            _button.gameObject.SetActive(eligible && settings.CompanionResultVisible);
            if (!eligible) return;
            string chart = ranking?.ScoreKey ?? result.MistakeChartHash ?? result.PackageDirectory;
            if (_last == null || !_last.TryGetTarget(out var previous) || previous != result)
            {
                bool same = !string.IsNullOrEmpty(chart) && chart == _lastChart;
                _priorFailures = same ? _failures : 0;
                _attempts = same ? _attempts + 1 : 1;
                _last = new WeakReference<PlayResult>(result);
                _failures = result.Kind == PlayResultKind.Failed ?
                    (!string.IsNullOrEmpty(chart) && chart == _lastChart ? _failures + 1 : 1) : 0;
                _lastChart = chart;
            }
            _score = result.Score;
            _firstClear = result.Kind == PlayResultKind.Completed && ranking != null && !ranking.Before.ChartBest.HasValue;
            bool record = ranking?.Before.ChartBest.HasValue == true && ranking.ChartImproved;
            int breaks = result.Good + result.Bad + result.Miss;
            _eventIndex = EventIndex(result.Award, record, _failures, breaks);
            _reaction = Reaction(result.Award, record, _failures, breaks);
            _caption.text = L.T("伙伴 · {0}", _reaction.Caption);
            if (fresh && VoiceEnabled(settings))
            {
                _voiceLifetime = new CancellationTokenSource();
                if (settings.CompanionResultVisible) _portraitReady = new TaskCompletionSource<bool>();
                _announcement = Announce(_voiceLifetime.Token);
            }
            if (fresh && settings.CompanionResultVisible) BeginLoad(true);
        }

        internal static bool Eligible(PlayResult result) =>
            !result.IsAuto && result.AutoCount == 0 && !result.IsPractice &&
            result.Kind is PlayResultKind.Completed or PlayResultKind.Failed;

        internal static bool VoiceEnabled(LiveSettingData settings) =>
            settings.CompanionVoiceEnabled && settings.CompanionResultVoice && settings.CompanionVoiceVolume > 0f;

        // Decode alongside Cubism. Start the recorded line and result pose together.
        private async Task<CompanionVoice> Announce(CancellationToken token)
        {
            try
            {
                await UniTask.NextFrame(cancellationToken: token);
                var store = await MaterialPackStore.OpenSharedAsync();
                token.ThrowIfCancellationRequested();
                var idle = store.Bind(store.List().ActiveConfiguration()).Hud
                    .FirstOrDefault(x => x.Slot == MaterialHudSlots.COMPANION_IDLE);
                var model = idle?.Media?.CompanionAsset;
                if (model == null || model.Speech.Length == 0) return null;
                int stage = CompanionStage.ResultStage(_completed, idle.Source, model.IdleStages.Length);
                var bank = model.SpeechAt(Math.Max(0, stage));
                var clip = CompanionVoices.PickEvent(bank?.Clips, _eventIndex, _random);
                if (clip == null) return null;
                var (wave, samples) = await CompanionStage.DecodeVoice(idle.PackRoot, clip.Clip, false);
                token.ThrowIfCancellationRequested();
                if (_portraitReady != null) await _portraitReady.Task;
                token.ThrowIfCancellationRequested();
                var settings = LiveSettingsStore.Shared.Load();
                if (!VoiceEnabled(settings)) return null;
                _audio = new LiveMaterialAudio(null);
                _audio.Bind(clip.Clip, false, _audio.CreateClip(clip.Clip, wave.Frames, wave.Channels, wave.Rate, samples));
                if (_stage != null ? _stage.PlayPreparedVoice(_audio, clip.Clip) :
                    SoundManager.Instance.TryPlayCompanionVoice(_audio, clip.Clip, settings.CompanionVoiceVolume))
                    return clip;
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { Debug.LogWarning("[Result] Companion voice: " + error.Message); }
            return null;
        }

        private static CompanionPreferences ReadPreferences(string identity)
        {
            try { return PlayerProfileStore.Local.ReadCompanions().SettingsFor(identity); }
            catch (Exception error) { Debug.LogWarning("[Result] " + error.Message); return null; }
        }

        private void Toggle()
        {
            if (_panel.gameObject.activeSelf) { HidePanel(); return; }
            if (_loading != null) HidePanel();
            ShowPanel();
            BeginLoad(false);
        }

        private void ShowPanel()
        {
            _panel.gameObject.SetActive(true);
            _caption.text = L.T("收起 · 查看封面");
        }

        private void BeginLoad(bool automatic)
        {
            _line.text = _reaction.Line;
            _loading = new CancellationTokenSource();
            Load(_loading.Token, automatic).Forget();
        }

        private async UniTaskVoid Load(CancellationToken token, bool automatic)
        {
            CompanionStage pending = null;
            try
            {
                await UniTask.NextFrame(cancellationToken: token);
                var store = await MaterialPackStore.OpenSharedAsync();
                token.ThrowIfCancellationRequested();
                var bindings = store.Bind(store.List().ActiveConfiguration());
                if (automatic && !bindings.Hud.Any(x => x.Slot == MaterialHudSlots.COMPANION_IDLE && x.Media?.CompanionAsset != null))
                    return;
                var prefs = ReadPreferences(CompanionBook.Identity(bindings)) ?? new CompanionPreferences();
                var action = _picker.Pick(prefs, CompanionStage.Script(bindings), _eventIndex,
                    _score, _attempts, _priorFailures, _firstClear, CompanionBook.Identity(bindings), Time.unscaledTimeAsDouble);
                _line.text = string.IsNullOrWhiteSpace(action.Line) ? _reaction.Line : action.Line;
                bool light = LiveSettingsStore.Shared.Load().LightCompanion(SystemInfo.systemMemorySize, SystemInfo.processorCount);
                pending = new CompanionStage();
                if (await pending.Load(bindings, _image, light, token, LiveSettingsStore.Shared.Load().CompanionResultVoice, prefs, _completed, result: true))
                {
                    token.ThrowIfCancellationRequested();
                    if (automatic) ShowPanel();
                    _stage = pending;
                    _stage.FrameLimit = prefs.PreviewFps;
                    pending = null;

                    _portraitReady?.TrySetResult(true);
                    var announced = _announcement == null ? null : await _announcement;
                    token.ThrowIfCancellationRequested();
                    if (announced != null)
                    {
                        _stage.ShowPose(CompanionStage.ResultPose(_eventIndex, action.Pose));
                        string text = CompanionVoices.Subtitle(announced);
                        if (!string.IsNullOrWhiteSpace(text)) _line.text = text;
                    }
                    else if (!_stage.PlayBank(_eventIndex, action.Pose, out var subtitle))
                        _stage.ReactEvent(prefs, _eventIndex, action.Pose, action.Voice, action.Clip);
                    else if (!string.IsNullOrWhiteSpace(subtitle)) _line.text = subtitle;
                    return;
                }
                LibraryWidgets.TopStrip(_line.rectTransform, 28, 28, 50, 230);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { if (!token.IsCancellationRequested) Debug.LogWarning("[Result] " + e.Message); }
            finally
            {
                pending?.Dispose();
                if (automatic && !token.IsCancellationRequested && _stage == null) HidePanel();
            }
        }

        internal void Tick() => _stage?.Tick();

        internal void Close()
        {
            _voiceLifetime?.Cancel();
            _voiceLifetime?.Dispose();
            _voiceLifetime = null;
            _announcement = null;
            HidePanel();
            _audio?.Dispose();
            _audio = null;
        }

        private void HidePanel()
        {
            _portraitReady?.TrySetResult(false);
            _portraitReady = null;
            _loading?.Cancel();
            _loading?.Dispose();
            _loading = null;
            _stage?.Dispose();
            _stage = null;
            if (_panel == null) return;
            _image.enabled = false;
            _panel.gameObject.SetActive(false);
            _caption.text = L.T("伙伴 · {0}", _reaction.Caption);
            LibraryWidgets.TopStrip(_line.rectTransform, 14, 14, 274, 72);
        }
    }
}
