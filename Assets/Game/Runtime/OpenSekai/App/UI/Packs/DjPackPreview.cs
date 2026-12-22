using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    // Reuse the live renderer and decoder. Preview never writes play history or touches the music clock.
    internal sealed class DjPackPreview : MonoBehaviour
    {
        private static readonly string[] _sounds = { MaterialPackAudio.DJ_TAP, MaterialPackAudio.DJ_FORWARD, MaterialPackAudio.DJ_REVERSE };
        private readonly Dictionary<string, TextMeshProUGUI> _names = new();
        private PackScreen _screen;
        private RectTransform _stage;
        private DjTheme _theme;
        private DjBoard _board;
        private DjMixer _mixer;
        private CancellationTokenSource _request;
        private float _start;
        private int _beat;
        private TextMeshProUGUI _status;

        internal void Build(PackScreen screen)
        {
            _screen = screen;
            _stage = LibraryUi.CreateImage("Stage", transform, new Color32(12, 18, 33, 255)).rectTransform;
            Place(_stage, 0, .43f, 1, 1);
            _status = LibraryWidgets.Label("Status", transform, "", 22, Color.white, FontStyles.Bold);
            Place(_status.rectTransform, .03f, .922f, .78f, .99f);
            LibraryUi.FitWidth(_status);
            Control("Reset", L.T("恢复默认"), ResetSelection, .79f, .925f, .99f, .99f);
            int index = 0;
            foreach (string slot in MaterialCategories.DjSlots.Concat(_sounds))
            {
                float left = index % 3 / 3f;
                float top = .42f - index / 3 * .105f;
                var text = Control(slot, "", () => Cycle(slot), left + .005f, top - .09f, left + .328f, top);
                text.richText = false;
                _names.Add(slot, text);
                index++;
            }
            for (int i = 0; i < _sounds.Length; i++)
            {
                int at = i;
                Control("Hear" + at, L.T("试听") + "  " + Name(_sounds[i]), () =>
                {
                    if (at == 0) _mixer?.Tap();
                    else _mixer?.Stroke(at == 1 ? 1 : -1, Time.unscaledTimeAsDouble);
                }, i / 3f + .005f, .01f, i / 3f + .328f, .095f);
            }
        }

        private static string Name(string slot) =>
            MaterialSlotCatalog.Slot(MaterialPackAudio.IsDj(slot) ? MaterialCategories.AUDIO : MaterialCategories.DJ, slot).Name;

        private TextMeshProUGUI Control(string id, string label, Action tap, float x, float y, float right, float top)
        {
            var b = LibraryWidgets.PillButton(id, transform, label, () => tap(), 250, 56,
                LibraryTheme.Colors.ControlActive, LibraryTheme.Colors.TextPrimary, 19);
            Place((RectTransform)b.transform, x, y, right, top);
            return b.GetComponentInChildren<TextMeshProUGUI>();
        }

        private static void Place(RectTransform rect, float x, float y, float right, float top)
        {
            rect.anchorMin = new Vector2(x, y);
            rect.anchorMax = new Vector2(right, top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private void Cycle(string slot)
        {
            var next = _screen.BeginEdit();
            string category = MaterialPackAudio.IsDj(slot) ? MaterialCategories.AUDIO : MaterialCategories.DJ;
            var selection = next.Get(category);
            var choices = _screen.State.Installed.SelectMany(p => p.Groups
                .Where(g => g.Category == category && g.Provides(slot)).Select(g => p.GroupReference(g.Id))).ToList();
            if (!selection.Overrides.TryGetValue(slot, out string current))
            {
                selection.Overrides[slot] = choices.FirstOrDefault();
            }
            else if (current == null) selection.Overrides.Remove(slot);
            else selection.Overrides[slot] = choices.Skip(choices.IndexOf(current) + 1).FirstOrDefault();
            _screen.Save(next);
        }

        private void ResetSelection()
        {
            var next = _screen.BeginEdit();
            next.Dj = new MaterialGroupSelection();
            foreach (string slot in _sounds)
            {
                next.Audio.Overrides.Remove(slot);
                if (next.Audio.Groups.Any(id => _screen.State.TryFindGroup(id, out _, out var group) && group.Provides(slot)))
                    next.Audio.Overrides[slot] = null;
            }
            _screen.Save(next);
        }

        internal void Refresh(MaterialPackState state)
        {
            Stop();
            var mix = state.MixConfiguration();
            foreach (var item in _names)
            {
                string slot = item.Key;
                var selection = mix.Get(MaterialPackAudio.IsDj(slot) ? MaterialCategories.AUDIO : MaterialCategories.DJ);
                bool pinned = selection.Overrides.TryGetValue(slot, out string id);
                if (!pinned) id = selection.Groups.FirstOrDefault(key => state.TryFindGroup(key, out _, out var g) && g.Provides(slot));
                string source = id == null ? L.T("内置") : _screen.DescribeGroup(id);
                item.Value.text = Name(slot) + "  /  " + (pinned ? "" : L.T("自动") + " · ") + source;
            }
            _status.text = L.T("加载中");
            _request = new CancellationTokenSource();
            Prepare(mix, _request.Token).Forget();
        }

        private async UniTask Prepare(MaterialPackConfiguration mix, CancellationToken token)
        {
            try
            {
                var theme = await DjTheme.Load(_screen.Store, mix, token);
                if (token.IsCancellationRequested) { theme.Dispose(); return; }
                _theme = theme;
                var local = Sekai.ApplicationLocalSettings.LoadFromStorage();
                _mixer = new DjMixer(transform, theme.Samples, (local.LiveVolume ?? local.SystemVolume)?.Se ?? 1);
                var chart = new DjArrangement(4);
                for (int i = 0; i < 20; i++)
                {
                    double time = i * .4;
                    chart.Add(time, time + (i % 4 == 1 ? .65 : 0), (i * 3) % 12 + 1, i % 8 is 2 or 7);
                }
                _board = DjBoard.Create(_stage, chart, new DjRun(chart), theme, null);
                _board.transform.parent.GetComponent<RectTransform>().anchorMax = new Vector2(1, .84f);
                _board.transform.parent.GetComponent<RectTransform>().anchorMin = new Vector2(0, .035f);
                _status.text = L.Keep("DJ") + "   /   " + L.T("预览") + "   ·   " + L.T("混搭");
                _start = Time.unscaledTime;
                _beat = -1;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested) { _status.text = L.T("加载失败"); Debug.LogWarning(error); }
            }
        }

        private void Update()
        {
            if (_board == null) return;
            float t = (Time.unscaledTime - _start) % 6.4f;
            int beat = (int)(t / .4f);
            int lane = _board.AdvancePreview(t, beat);
            bool stroke = false;
            if (beat != _beat)
            {
                _beat = beat;
                stroke = lane == 4;
                _board.Flash(lane);
                _board.Impact(lane);
            }
            _board.Draw(t, stroke ? 1 : 0, t / 6.4f);
        }

        internal void Stop()
        {
            _request?.Cancel();
            _request?.Dispose();
            _request = null;
            if (_board != null) Destroy(_board.transform.parent.gameObject);
            _board = null;
            _mixer?.Dispose();
            _mixer = null;
            _theme?.Dispose();
            _theme = null;
        }
        private void OnDestroy() => Stop();
    }
}
