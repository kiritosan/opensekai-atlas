using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Playback;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.EditorTools.Screenshots
{
    internal sealed partial class ScreenshotDriver
    {
        /// <summary>
        /// Into the 更多 page's idle motion: the 剪辑 playhead early in its slowest play with the room's
        /// first notes landing, mid-way through the second speed, and resting after the last.
        /// </summary>
        private static readonly float[] _moreCardTimes = { 0.42f, 2.9f, 5.05f };

        /// <summary>
        /// The 更多 page and the 剪辑 part on sample clips and templates in a temporary folder (never the
        /// player's own): the page at three moments of its idle motion, the hint a tap on the 多人模式
        /// card brings up, the 剪辑 card growing, the part with nothing saved, then with sample clips on
        /// installed charts and one whose chart is gone: the first clip, a new one, a sequence that does
        /// not read, the missing chart, the delete card and the chart picker, and back to the page.
        /// </summary>
        private IEnumerator MoreShot(Shot shot)
        {
            yield return WaitForLibrary();
            HomeScreen home = HomeScreen.Current;
            if (home == null)
            {
                throw new InvalidOperationException("The Library scene has no home page.");
            }

            string stem = FileStem(shot, null);
            string root = Path.Combine(Path.GetTempPath(), "OpenSekaiShots-Clips-" + Guid.NewGuid().ToString("N"));
            try
            {
                home.UsePracticeStores(new PracticeClipStore(Path.Combine(root, "empty", "clips.json")),
                    new PracticeTemplateStore(Path.Combine(root, "empty", "templates.json")));
                home.SeekIntro(HomeScreen.IntroLength);
                yield return WaitUntil(() => home.IsBrandReady, "the brand emblem");
                yield return new WaitForSecondsRealtime(1.2f);

                home.ShowHomeImmediately();
                home.SeekHomePage(-1f);
                yield return new WaitForSecondsRealtime(0.6f);
                foreach (float time in _moreCardTimes)
                {
                    home.HoldIdle(time);
                    yield return null;
                    yield return Capture(shot, stem + "-cards" + Mathf.RoundToInt(time * 100f), "the 更多 page", null, time);
                }

                home.ShowHomeImmediately();
                home.SeekHomePage(-1f);
                yield return new WaitForSecondsRealtime(0.3f);
                Button multiplayer = home.GetComponentsInChildren<RectTransform>(true)
                    .Single(rect => rect.name == "MultiplayerCard").GetComponentInChildren<Button>();
                multiplayer.onClick.Invoke();
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Capture(shot, stem + "-soon", "a tap on the 多人模式 card", null);

                home.SeekClipsHandoff(0.5f);
                yield return null;
                yield return null;
                yield return Capture(shot, stem + "-handoff", "剪辑 card grown halfway", null, 0.5f);

                home.ShowHomeImmediately();
                home.SeekHomePage(-1f);
                yield return null;
                home.EnterClips();
                yield return WaitUntil(() => home.IsClipsShown, "the 剪辑 page after the hand-over");
                yield return new WaitForSecondsRealtime(1.2f);
                ClipsScreen screen = UnityEngine.Object.FindAnyObjectByType<ClipsScreen>();
                if (screen == null)
                {
                    throw new InvalidOperationException("The 剪辑 part did not open.");
                }

                yield return Capture(shot, stem + "-clips-empty", "nothing saved yet", null);

                PracticeClip missing = ClipSamples(Path.Combine(root, "sample"), out PracticeClipStore clips, out PracticeTemplateStore templates);
                home.UsePracticeStores(clips, templates);
                screen.SetPresented(false, false);
                screen.SetPresented(true, false);
                // The page reads its clips off the main thread.
                yield return WaitUntil(() => screen.Records.Count > 0, "the sample clips");
                PracticeClip first = screen.Records.FirstOrDefault(clip => clip.Id != missing.Id) ?? screen.Records[0];
                screen.Select(first);
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Capture(shot, stem + "-clips", "the sample clips, the first one chosen", null);

                screen.NewClip();
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Capture(shot, stem + "-clips-new", "a new clip on the same chart", null);

                TMP_InputField sequence = screen.GetComponentsInChildren<TMP_InputField>(true).Single(field => field.name == "Sequence");
                sequence.text = "0.5x, 2, 1x";
                yield return null;
                yield return Capture(shot, stem + "-clips-error", "a sequence that does not read", null);

                screen.Select(screen.Records.Single(clip => clip.Id == missing.Id));
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Capture(shot, stem + "-clips-missing", "a clip whose chart is gone", null);

                screen.RequestDelete();
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Capture(shot, stem + "-clips-delete", "deleting a clip", null);
                screen.TryHandleBack();

                screen.PickChart();
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Capture(shot, stem + "-clips-picker", "choosing the chart", null);
                // The grid too; the picker saves its layout, so the player's choice is put back after.
                string savedView = PlayerPrefs.GetString("picker.view", null);
                ILibraryBrowseHost picker = screen.Picker;
                try
                {
                    picker.SetViewMode(LibraryViewMode.Grid);
                    yield return new WaitForSecondsRealtime(0.6f);
                    yield return Capture(shot, stem + "-clips-picker-grid", "choosing the chart, three jackets a row", null);
                }
                finally
                {
                    // Also when the capture throws or is interrupted: SetViewMode saved Grid as the player's
                    // choice. The picker goes back to the saved layout first (it saves again), then the
                    // preference is put back exactly as it was, absent included.
                    try
                    {
                        picker.SetViewMode(Enum.TryParse(savedView, out LibraryViewMode saved) ? saved : LibraryViewMode.List);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[Screenshots] could not put the picker layout back: " + e.Message);
                    }

                    if (savedView == null) PlayerPrefs.DeleteKey("picker.view");
                    else PlayerPrefs.SetString("picker.view", savedView);
                    PlayerPrefs.Save();
                }

                screen.TryHandleBack();

                screen.Back();
                yield return WaitUntil(() => !home.IsClipsShown && home.IsHomeShown && home.HomePage == -1, "back from 剪辑");
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Capture(shot, stem + "-return", "after the 剪辑 back button, on the 更多 page", null);
            }
            finally
            {
                home.UsePracticeStores(null, null);
                home.ShowLibraryImmediately();
                DeleteTemporary(root);
            }
        }

        /// <summary>
        /// Three templates, and clips on the first two installed charts that can be practiced plus one on
        /// a chart no library has; returns that last one.
        /// </summary>
        private static PracticeClip ClipSamples(string folder, out PracticeClipStore clips, out PracticeTemplateStore templates)
        {
            templates = new PracticeTemplateStore(Path.Combine(folder, "templates.json"));
            var store = new PracticeClipStore(Path.Combine(folder, "clips.json"));
            clips = store;
            PracticeTemplate warmUp = PracticeForm.ReadSequence("慢速热身", "0.5x, 0.7x, 1x");
            PracticeTemplate thrice = PracticeForm.ReadSequence("原速三遍", "1x, 1x, 1x");
            PracticeTemplate sprint = PracticeForm.ReadSequence("渐进冲刺", "0.8x, 0.9x, 1x, 1.1x");
            templates.Save(warmUp);
            templates.Save(thrice);
            templates.Save(sprint);

            List<SongPackageItem> charts = SongPackageManager.Shared.LoadItems().Where(ClipsScreen.IsCandidate).Take(2).ToList();
            if (charts.Count > 0)
            {
                Save(charts[0], "a", 62.4, 75.8, warmUp);
                Save(charts[0], "b", 88, 101.5, thrice);
            }

            if (charts.Count > 1) Save(charts[1], "c", 30, 44, sprint);
            var missing = new PracticeClip { Id = "z", ChartKey = "sample-missing-chart", Song = "星海回声", From = 0, To = null, Template = thrice };
            store.Save(missing);
            return missing;

            void Save(SongPackageItem chart, string id, double from, double to, PracticeTemplate template) => store.Save(new PracticeClip
            {
                Id = id, ChartKey = ClipsScreen.ChartKeyOf(chart), Song = LibraryModel.BuildTitle(chart), From = from, To = to, Template = template
            });
        }
    }
}
