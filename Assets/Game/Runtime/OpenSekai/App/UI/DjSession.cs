using LitMotion;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Charts;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Audio;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Settings;
using Sekai;
using Sekai.Live;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession : MonoBehaviour
    {
        private enum Phase { Menu, Loading, Live, Paused, Outro, Result, Error }
        private Phase _phase;
        private SongPackageItem _selected;
        private SongPackageItem[] _songs = Array.Empty<SongPackageItem>();
        private int _songIndex;
        private SongPackageItem[] _daily;
        private string _day;
        private bool _radio;
        private bool _auto;
        private int _keys = 4;
        private int _index;
        private int _total;
        private bool _mirror;
        private string _bestKey;
        private double _offset;
        private double _origin;
        private double _pausedAt;
        private double _end;
        private double _next;
        private double _feedbackUntil;
        private TimingCompensation _timing;
        private AudioSource _source;
        private AudioLowPassFilter _filter;
        private DjArrangement _chart;
        private DjRun _run;
        private DjInput _input;
        private DjMixer _mixer;
        private DjTheme _theme;
        private JacketThumbnails _covers;
        private int _nextAuto;
        private double _autoScratchEnd;
        private double _autoStroke;
        private float _direction;
        private CancellationTokenSource _load;
        private SongPackageItem Current => _radio ? _daily[_index] : _selected;

        internal static SongPackageItem[] Programme(IEnumerable<SongPackageItem> items, DateTime day)
        {
            // Use stable chart identifiers so importing the same chart twice cannot fill two slots.
            var pool = items.Where(Playable).GroupBy(Id).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => g.First()).ToArray();
            var random = new System.Random(day.Year * 1000 + day.DayOfYear);
            for (int i = 0; i < Math.Min(3, pool.Length); i++)
            {
                int at = random.Next(i, pool.Length);
                (pool[i], pool[at]) = (pool[at], pool[i]);
            }
            return pool.Take(3).OrderBy(x => x.Entry.Manifest.playLevel).ToArray();
        }

        private static string Id(SongPackageItem item) =>
            string.IsNullOrEmpty(item.ScoreKey) ? item.Entry.ScorePath : item.ScoreKey;

        private static bool Playable(SongPackageItem item) =>
            item?.Entry?.Manifest != null && item.HasAudio && item.HasScore && item.HasManifest;

        internal void Open(SongPackageItem selected, IReadOnlyList<SongPackageItem> items, bool restoreSong = false)
        {
            _preview = gameObject.AddComponent<LibraryPreview>();
            _source = gameObject.AddComponent<AudioSource>();
            _covers = new JacketThumbnails(LibraryBrowser.ThumbnailDirectory, capacity: 8);
            _source.playOnAwake = false;
            _filter = gameObject.AddComponent<AudioLowPassFilter>();
            _filter.enabled = false;
            var day = DateTime.Now.AddHours(-4).Date;
            _day = day.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
            _daily = Programme(items, day);
            _songs = items.Where(Playable).ToArray();
            _selected = InitialSong(_songs, selected, restoreSong ? PlayerPrefs.GetString("dj.last") : null)
                ?? _daily.FirstOrDefault();
            _songIndex = _selected == null ? -1 : Array.FindIndex(_songs, item => Id(item) == Id(_selected));
            _mirror = LiveSettingsStore.Shared.Load().IsMirror;
            _keys = PlayerPrefs.GetInt("dj.keys", 4) == 2 ? 2 : 4;
            Menu();
        }

        private void StartSong()
        {
            StopSong();
            _preview.StopPreview();
            if (!_radio)
            {
                PlayerPrefs.SetString("dj.last", Id(_selected));
                PlayerPrefs.Save();
            }
            _phase = Phase.Loading;
            _load = new CancellationTokenSource();
            if (!PrepareEntrance()) Page(L.T("加载中"));
            _portrait?.Pose("body_kime");
            _partner?.Pose("body_kime");
            LoadSong(_load.Token).Forget();
        }

        private async UniTask LoadSong(CancellationToken token)
        {
            AudioClip clip = null;
            try
            {
                var item = Current;
                var settings = LiveSettingsStore.Shared.Load();
                _timing = new TimingCompensation(settings.AudioLatencyMs, settings.VisualLatencyMs, settings.JudgeOffsetMs);
                var config = new ChartConversionSettings(ResourceCatalog.LiveBundleConfig.Load());
                int keys = _keys;
                bool mirror = _mirror;
                var store = await MaterialPackStore.OpenSharedAsync();
                token.ThrowIfCancellationRequested();
                _theme = await DjTheme.Load(store, null, token, actors: true);
                var data = await UniTask.RunOnThreadPool(() =>
                {
                    var chart = RuntimeChartLoader.Load(item.Entry, config, false, false);
                    var result = DjConverter.Convert(chart.Score, keys, mirror);
                    return (Chart: result, Tempo: chart.Score.musicScoreInfoArray, Offset: chart.NextRush?.BgmOffset ?? item.Entry.Manifest.fillerSec,
                        Hash: SongPackageHash.Compute(item.Entry.ScorePath));
                }, cancellationToken: token);
                token.ThrowIfCancellationRequested();
                if (data.Chart.Notes.Count == 0) throw new InvalidOperationException(L.T("无法读取谱面文件。"));
                var cover = item.HasJacket
                    ? await _covers.LoadAsync(item.Entry.JacketPath, item.LastWriteTime.Ticks, token)
                    : JacketThumbnail.None;
                token.ThrowIfCancellationRequested();
                clip = await PackageAudio.LoadClipAsync(item.Entry, token);
                token.ThrowIfCancellationRequested();
                if (clip == null) throw new InvalidOperationException(L.T("加载失败"));
                _chart = data.Chart;
                _offset = data.Offset;
                _bestKey = $"dj.v2.{keys}.{data.Hash}";
                _source.clip = clip;
                clip = null;
                var local = ApplicationLocalSettings.LoadFromStorage();
                AudioSourceGain.Apply(_source, (local.LiveVolume ?? local.SystemVolume)?.Bgm ?? 1f);
                _run = new DjRun(_chart);
                _mixer = new DjMixer(transform, _theme.Samples, (local.LiveVolume ?? local.SystemVolume)?.Se ?? 1f);
                _resultCover = cover.Sprite;
                BuildStage(cover.Sprite);
                _board.Tempo = data.Tempo;
                _input = new DjInput(_board, _run, keys, _mixer);
                SetTouchLayout(DjTouchLayout.Load(_keys));
                _nextAuto = 0;
                _autoScratchEnd = double.NegativeInfinity;
                _direction = -1;
                double first = _chart.Notes[0].Start;
                _end = Math.Max(_source.clip.length - _offset, _chart.Notes.Max(n => n.End) + .65);
                _feedbackUntil = double.NegativeInfinity;
                double lead = Math.Min(first - Math.Max(1.65, _board.Travel + .3), -_offset - .55);
                if (_entrance != null)
                {
                    await RevealStage(lead, token);
                    token.ThrowIfCancellationRequested();
                }
                Schedule(lead);
                if (!Application.isFocused) Pause();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                if (token.IsCancellationRequested) return;
                Debug.LogWarning($"DJ: {error}");
                StopSong();
                _phase = Phase.Error;
                Page(L.T("加载失败"));

                Controls(false);
            }
            finally
            {
                if (clip != null) Destroy(clip);
            }
        }

        // DSP time is the common timeline. Seeking on resume also handles a pause before the scheduled start.
        private void Schedule(double time)
        {
            double dsp = AudioSettings.dspTime + .12;
            _origin = dsp - time;
            double position = time + _offset + _timing.AudioLatencyMs / 1000d;
            if (position < _source.clip.length)
            {
                _source.timeSamples = Mathf.Clamp((int)(Math.Max(0, position) * _source.clip.frequency), 0, _source.clip.samples - 1);
                _source.PlayScheduled(dsp + Math.Max(0, -position));
            }
            _phase = Phase.Live;
        }

        private float AutoFeedback(double logic)
        {
            bool scratch = false;
            while (_nextAuto < _chart.Notes.Count && _chart.Notes[_nextAuto].Start <= logic)
            {
                var cue = _chart.Notes[_nextAuto++];
                if (cue.Lane == _keys) _autoScratchEnd = cue.End;
                if (logic - cue.Start > .12) continue;
                _board.Flash(cue.Lane);
                _board.Impact(cue.Lane);
                if (cue.Lane == _keys) scratch = true;
                else _mixer.Tap();
            }
            if (!scratch && (logic >= _autoScratchEnd || logic < _autoStroke)) return 0;
            _autoStroke = logic + .15;
            _direction = -_direction;
            _mixer.Stroke(_direction, logic);
            return _direction;
        }

        private void Update()
        {
            if (_touchPanel != null) { TestTouchLayout(); return; }
            if (_phase == Phase.Outro)
            {
                TickOutro();
                return;
            }
            TickLobby();
            if (_phase == Phase.Result && _next > 0 && Time.unscaledTimeAsDouble >= _next)
            {
                AdvanceSong();
                return;
            }
            if (_phase != Phase.Live) return;
            if (Keyboard.current?.pKey.wasPressedThisFrame == true) { Pause(); return; }
            double time = AudioSettings.dspTime - _origin;
            double logic = time - _timing.LogicDelaySeconds;
            int previous = _run.Judged;
            float turn = _auto ? AutoFeedback(logic) : _input.Poll(logic);
            if (_guides != null) DrawGuides();
            _run.Advance(logic, _input.Through, _auto);
            float progress = (float)((time + _offset) / Math.Max(.001, _end + _offset));
            _board.Draw(time + _timing.VisualLatencyMs / 1000d, turn, progress);
            if (turn != 0)
            {
                _filter.cutoffFrequency = 3500;
                _filter.enabled = true;
            }
            else if (_filter.enabled)
            {
                _filter.cutoffFrequency += Time.unscaledDeltaTime * 85000;
                if (_filter.cutoffFrequency >= 21000) _filter.enabled = false;
            }
            if (previous != _run.Judged)
            {
                _board.React(_run.Last, _run.Combo);
                if (_run.Judged == _chart.Notes.Count) SignalLastNote();
                RefreshHud(time);
                _feedback.text = _run.Last switch
                {
                    DjGrade.Perfect => "PERFECT", DjGrade.Great => "GREAT", DjGrade.Good => "GOOD", _ => "MISS"
                };
                _feedbackUntil = time + (_gradeArt != null ? .24 : .4);
            }
            else if (time > _feedbackUntil && _feedback.text.Length != 0)
            {
                _feedback.text = string.Empty;
                if (_verdict != null) _verdict.gameObject.SetActive(false);
            }
            if (_rate != null)
                AnimateMixHud(time);
            if (_gradeArt != null && _gradeArt.isActiveAndEnabled)
                _gradeArt.color = new Color(1, 1, 1, Mathf.Clamp01((float)(_feedbackUntil - time) / .12f));
            DrawFinalLight(Time.unscaledTimeAsDouble);
            if (time >= _end && _run.Judged == _chart.Notes.Count) BeginOutro(time);
        }

        internal void Pause()
        {
            if (_phase == Phase.Outro) _suppressAdvance = true;
            if (_phase == Phase.Result) _next = 0;
            if (_phase != Phase.Live) return;
            _pausedAt = AudioSettings.dspTime - _origin;
            _mixer.Stop();
            _source.Stop();
            _board.PauseVideo();
            _phase = Phase.Paused;
            Page(L.T("暂停"), true);
            Controls(true);
        }

        private void Resume()
        {
            ClearPage();
            ReleaseMenuArt();
            _board.ResumeVideo();
            _input.ResetPointers();
            // Give the player time to put fingers back on already active holds.
            double logic = _pausedAt - _timing.LogicDelaySeconds;
            for (int i = 0; i < _chart.Notes.Count; i++)
            {
                if (_run.State(i) != DjGrade.Holding) continue;
                int lane = _chart.Notes[i].Lane;
                _input.Through[lane] = Math.Max(_input.Through[lane], logic + .18);
            }
            Schedule(_pausedAt);
        }

        private void SaveScore()
        {
            int best = PlayerPrefs.GetInt(_bestKey);
            _newRecord = !_auto && _run.Score > best;
            if (!_auto)
            {
                RememberPlay(Id(Current));
                best = Math.Max(best, _run.Score);
                PlayerPrefs.SetInt(_bestKey, best);
                if (_run.Count(DjGrade.Miss) == 0) PlayerPrefs.SetInt(_bestKey + ".fc", 1);
                if (_radio) PlayerPrefs.SetString("dj.radio." + _index, _day + Id(Current));
                PlayerPrefs.Save();
            }
            _resultBest = best;
        }

        private void AdvanceSong()
        {
            if (_phase != Phase.Result && _phase != Phase.Error) return;
            _total += _phase == Phase.Result ? _run.Score : 0;
            if (!_radio)
            {
                SelectSong((_songIndex + 1) % _songs.Length);
                Begin(_auto);
                return;
            }
            _index++;
            StartSong();
        }

        private void StopSong()
        {
            _lastNoteAt = double.NegativeInfinity;
            CancelTempo();
            CancelEntrance();
            _mixer?.Dispose();
            _mixer = null;
            _guides = null;
            _input = null;
            _next = 0;
            _load?.Cancel();
            _load?.Dispose();
            _load = null;
            if (_source != null)
            {
                _source.Stop();
                if (_source.clip != null) Destroy(_source.clip);
                _source.clip = null;
                _filter.enabled = false;
            }
            if (_stage != null) Destroy(_stage.gameObject);
            _theme?.Dispose();
            _theme = null;
            _stage = null;
        }

        internal void Back()
        {
            if (_touchPanel != null) CloseTouchPanel();
            else if (_phase == Phase.Outro) CompleteOutro(true);
            else if (_phase == Phase.Live) Pause();
            else if (_phase == Phase.Menu && (_settingsOpen || _listOpen)) ReturnToLobby();
            else if (_phase == Phase.Menu) Close();
            else Menu();
        }

        internal event Action Closed;

        internal void Close()
        {
            gameObject.SetActive(false);
            Destroy(gameObject);
            RaiseClosed();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) { Pause(); _preview?.StopPreview(); }
            else if (_phase == Phase.Menu && _selected != null) PreviewSong();
        }
        private void OnApplicationFocus(bool focused) { if (!focused) Pause(); }
        private void RaiseClosed() => Closed?.Invoke();

        private void OnEnable() => MenuMusic.Hold(this, true);

        private void OnDisable()
        {
            ClearRecords();
            _resultReveal.TryCancel();
            ReleaseMenuArt();
            MenuMusic.Hold(this, false);
            StopSong();
        }
        private void OnDestroy() => _covers?.Dispose();
    }
}
