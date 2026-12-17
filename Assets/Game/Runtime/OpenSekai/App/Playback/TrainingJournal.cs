using System;
using System.Globalization;
using Newtonsoft.Json;
using OpenSekai.App.Library;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using UnityEngine;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.Playback
{
    internal static class TrainingJournal
    {
        private const string KEY = "atlas.training.v1";
        private static TrainingProgress _progress;
        private static string _returnMessage;
        internal static string Companion { get; set; }

        private static void RecordBond(bool mastery, bool perfect)
        {
            try
            {
                var store = PlayerProfileStore.Local;
                var book = store.ReadCompanions();
                book.For(Companion ?? CompanionBook.DEFAULT).Record(DateTime.Now.AddHours(-4), mastery, perfect);
                if (!mastery) book.Rotation.Record();
                store.SaveCompanions(book);
            }
            catch (Exception error) { Debug.LogWarning("[Companion] " + error.Message); }
        }

        internal static void Invalidate() => _progress = null;
        internal static TrainingProgress Progress => _progress ??= Load();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Companion = null;
            _progress = null;
            _returnMessage = null;
        }

        private static TrainingProgress Load()
        {
            try
            {
                var data = JsonConvert.DeserializeObject<TrainingProgress>(TrainingArchive.Preference(KEY));
                if (data?.Recent != null && data.Recent.TrueForAll(run => run?.Samples?.Length == SkillCounts.AXES
                    && run.Perfects?.Length == SkillCounts.AXES && run.Sections != null
                    && run.Sections.TrueForAll(problem => problem != null))) return data;
            }
            catch (JsonException error) { Debug.LogWarning(error.Message); }
            return new TrainingProgress();
        }

        private static void Save()
        {
            TrainingArchive.SavePreference(KEY, JsonConvert.SerializeObject(Progress));
        }

        internal static void Record(PlayResult result)
        {
            if (result.Kind != PlayResultKind.Completed || result.IsPractice || result.IsAuto || result.HasRate
                || result.ConstantScroll || result.DeathMode || result.PerfectMode || result.AutoCount > 0
                || result.Mistakes == null || result.LastMistakePractice != null || string.IsNullOrEmpty(result.MistakeChartHash)) return;
            try
            {
                Progress.Record(result.MistakeChartHash, result.Mistakes, result.PlayLevel, result.Timing);
                RecordBond(false, result.IsAllPerfectClear);
                Progress.CelebrateSession(DateTime.Now.AddHours(-4), result.IsAllPerfectClear);
                Save();
            }
            catch (Exception error) { Debug.LogWarning(error.Message); }
        }

        internal static void Finish(TrainingProgress.Problem problem, AdaptivePractice session)
        {
            string passes = L.N("已练 {0} 遍", "已练 {0} 遍", session.Passes);
            string state = session.Mastered ? L.T("已掌握") : L.T("可继续复习");
            string done = L.T("{0}  ·  {1}", passes, state);
            _returnMessage = session.LastAccuracy.HasValue && session.LastRate == 1
                ? L.T("{0}  ·  原局 {1} → 末遍 {2}", done,
                    problem.Accuracy.ToString("P1", CultureInfo.InvariantCulture),
                    session.LastAccuracy.Value.ToString("P1", CultureInfo.InvariantCulture))
                : done;
            if (!session.Mastered) return;
            if (!problem.Mastered)
            {
                RecordBond(true, false);
                Progress.CountMastery(DateTime.Now.AddHours(-4).Date);
            }
            problem.Mastered = true;
            Save();
        }

        internal static string TakeReturn()
        {
            string message = _returnMessage;
            _returnMessage = null;
            return message;
        }
    }
}
