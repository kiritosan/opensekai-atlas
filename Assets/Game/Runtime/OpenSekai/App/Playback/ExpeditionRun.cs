using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Playback;
using Sekai;
using UnityEngine;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.Playback
{
    internal sealed class ExpeditionRoute
    {
        private const string PREFIX = "AtlasExpedition/1:";
        internal const int STAGES = 3;
        private const int CHARTS = 5;
        private const int MAX_CODE = 8192;

        internal string Week { get; }
        internal IReadOnlyList<DanLibrarySong> Songs { get; }

        private ExpeditionRoute(string week, DanLibrarySong[] songs) => (Week, Songs) = (week, Array.AsReadOnly(songs));

        internal static ExpeditionRoute Generate(IEnumerable<SongPackageItem> items, DateTime utcNow)
        {
            int days = ((int)utcNow.DayOfWeek + 6) % 7;
            string week = utcNow.Date.AddDays(-days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var candidates = items.Where(DanLibrarySong.IsCandidate)
                .OrderBy(item => Seed(week, item.ScoreKey), StringComparer.Ordinal)
                .ThenBy(item => item.Entry.RootDirectory, StringComparer.Ordinal)
                .GroupBy(item => item.ScoreKey, StringComparer.Ordinal)
                .Select(group => group.First()).Take(CHARTS).ToArray();
            if (candidates.Length != CHARTS)
                throw new InvalidOperationException(L.T("生成远征路线需要五张不同的可玩谱面。"));
            // The higher-level member of each pair earns the recovery bonus.
            for (int i = 1; i < CHARTS; i += 2)
                if (candidates[i].Entry.Manifest.playLevel > candidates[i + 1].Entry.Manifest.playLevel)
                    (candidates[i], candidates[i + 1]) = (candidates[i + 1], candidates[i]);
            return FromReferences(week, candidates.Select(DanLibrarySong.InstalledReferenceFor).ToArray());
        }

        private static string Seed(string week, string key)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(week + key)));
        }

        internal DanLibrarySong GetSong(int stage, int choice)
        {
            if (stage < 0 || stage >= STAGES || choice < 0 || choice > (stage == 0 ? 0 : 1))
                throw new ArgumentOutOfRangeException(nameof(choice));
            return Songs[stage == 0 ? 0 : stage * 2 - 1 + choice];
        }

        internal string Share() => PREFIX + JsonConvert.SerializeObject(new
        {
            week = Week,
            songs = Songs.Select(song => song.Reference).ToArray()
        }, Formatting.None);

        internal static ExpeditionRoute Parse(string code)
        {
            if (code == null || code.Length > MAX_CODE)
                throw new FormatException(L.T("剪贴板里没有有效的远征路线。"));
            string routeLine = code.Split('\n').Select(line => line.Trim())
                .LastOrDefault(line => line.StartsWith(PREFIX, StringComparison.Ordinal));
            if (routeLine == null) throw new FormatException(L.T("剪贴板里没有有效的远征路线。"));
            var json = JObject.Parse(routeLine.Substring(PREFIX.Length));
            return FromReferences((string)json["week"], (json["songs"] as JArray)?.Values<string>().ToArray());
        }

        private static ExpeditionRoute FromReferences(string week, string[] references)
        {
            if (!DateTime.TryParseExact(week, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                || references?.Length != CHARTS)
                throw new FormatException(L.T("路线必须包含起点和两组二选一谱面。"));
            var songs = new DanLibrarySong[CHARTS];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < songs.Length; i++)
                if (references[i]?.Length > 1024 || !DanLibrarySong.TryParse(references[i], out songs[i]) || !seen.Add(songs[i].ScoreKey))
                    throw new FormatException(L.T("路线含有重复或无效的谱面。"));
            return new ExpeditionRoute(week, songs);
        }
    }

    internal sealed class ExpeditionRun
    {
        internal const int MAX_LIFE = 1000;
        internal const int RECOVERY = 180;
        private static readonly DanDamage _damage = new DanDamage(0, 2, 8, 18, 34);

        internal static ExpeditionRun Current { get; private set; }
        private static bool _returnPending;

        internal ExpeditionRoute Route { get; }
        internal int Stage { get; private set; }
        internal int Life { get; private set; } = MAX_LIFE;
        internal int TotalScore { get; private set; }
        internal bool Finished { get; private set; }
        internal bool Cleared => Stage == ExpeditionRoute.STAGES;
        internal string LastResult { get; private set; }
        private readonly List<string> _playedTitles = new List<string>(ExpeditionRoute.STAGES);
        internal string RouteTaken => string.Join(" → ", _playedTitles);

        internal ExpeditionRun(ExpeditionRoute route) => Route = route ?? throw new ArgumentNullException(nameof(route));

        internal static void Begin(ExpeditionRoute route) => Current = new ExpeditionRun(route);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Current = null;
            _returnPending = false;
        }

        internal static bool TakeReturn()
        {
            bool returning = _returnPending;
            _returnPending = false;
            return returning;
        }

        internal async UniTask<PlayStartResult> PlayAsync(int choice, CancellationToken token, Action<string> status)
        {
            DanLibrarySong candidate = Route.GetSong(Stage, choice);
            int stage = Stage;
            int startingLife = Life;
            status?.Invoke(L.T("正在校验曲包和音乐…"));
            DanSongPreparation preparation = new DanSongPreparation(SonolusLevelInstaller.Shared,
                Path.Combine(Application.temporaryCachePath, "AtlasExpedition"));
            bool started = false;
            try
            {
                var song = await preparation.PrepareAsync(candidate.Reference, token);
                (PlayResultKind Kind, int Life, int Score)? outcome = null;
                var live = new DanLiveSong(MAX_LIFE, startingLife, _damage, null,
                    (kind, score, _) => outcome = (kind, score.life, score.totalScore),
                    restart =>
                    {
                        preparation.Dispose();
                        if (!restart && outcome is { } played)
                            CompleteStage(stage, choice, song.Title, played.Kind, played.Life, played.Score);
                        _returnPending = true;
                        SceneManager.Instance.RequestScene(SceneManager.Scene.Library);
                    }, isLastSong: true);
                PlayStartResult result = await PlayService.Instance.StartAsync(
                    new PlayRequest(song.Directory, live, SceneManager.Scene.Library, false), token, status);
                started = result.Started;
                return result;
            }
            finally
            {
                if (!started) preparation.Dispose();
            }
        }

        internal void CompleteStage(int stage, int choice, string title, PlayResultKind kind, int life, int score)
        {
            if (Finished || Stage != stage) return;
            Life = Math.Clamp(life, 0, MAX_LIFE);
            TotalScore += score;
            _playedTitles.Add(title);
            if (kind == PlayResultKind.Completed)
            {
                if (choice == 1) Life = Math.Min(Life + RECOVERY, MAX_LIFE);
                Stage++;
                Finished = Cleared;
            }
            else Finished = true;
            LastResult = L.T("{0}  ·  {1:N0} 分  ·  剩余生命 {2}", title, score, Life);
        }
    }
}
