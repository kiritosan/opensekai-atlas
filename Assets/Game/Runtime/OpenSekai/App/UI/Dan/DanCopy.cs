using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Playback;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// What the pages know about one song of a 段位 before it is played: the link, the server and
    /// level it names and, when the chart is on this device, its title, difficulty and jacket.
    /// </summary>
    internal sealed class DanSongInfo
    {
        private DanSongInfo(string link)
        {
            Link = link;
        }

        internal string Link { get; }
        internal string Host { get; private set; }
        internal string LevelName { get; private set; }
        internal string PageUrl { get; private set; }
        internal bool RequiresLocalPackage { get; private set; }
        internal string Availability => Installed ? L.T("本机已有") : PageUrl != null ? L.T("手动下载")
            : RequiresLocalPackage ? L.T("需要导入曲包") : L.T("挑战前下载曲包");
        internal string ManualDownloadPage => Installed ? null : PageUrl;

        /// <summary>The song's title: the installed chart's, then one a past attempt saved, then the level's name.</summary>
        internal string Title { get; private set; }

        /// <summary>"MASTER 30", or null when the chart is not on this device.</summary>
        internal string Difficulty { get; private set; }

        internal string DifficultyType { get; private set; }
        internal string Charter { get; private set; }
        internal bool Installed { get; private set; }
        internal bool Valid { get; private set; }
        internal string JacketPath { get; private set; }
        internal long JacketVersion { get; private set; }

        /// <param name="savedTitle">A title an attempt saved for this song, used when the chart is not installed.</param>
        internal static DanSongInfo Resolve(string link, string savedTitle = null)
        {
            var info = new DanSongInfo(link);
            SonolusServerAddress server = null;
            string level = null;
            bool local = DanLibrarySong.TryParse(link, out var librarySong);
            if (!local && (!SonolusServerAddress.TryParse(link, out server, out level, out _) || string.IsNullOrEmpty(level)))
            {
                info.Title = string.IsNullOrWhiteSpace(link) ? L.T("未填写链接") : link.Trim();
                return info;
            }

            info.Valid = true;
            info.RequiresLocalPackage = local;
            info.PageUrl = librarySong?.PageUrl;
            info.Host = SongPackageSource.TryHttps(info.PageUrl, out Uri page) ? page.Host : server?.Host ?? L.T("曲库");
            info.LevelName = level;
            info.Title = !string.IsNullOrWhiteSpace(savedTitle) ? savedTitle : librarySong?.Title ?? level;
            try
            {
                SongPackage package = local ? librarySong.FindInstalled(SongPackageManager.Shared)?.Entry
                    : SonolusLevelInstaller.Shared.FindPlayableInstalled(server, level);
                if (package?.Manifest != null)
                {
                    info.Installed = true;
                    info.Fill(package);
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is InvalidDataException || exception is FormatException)
            {
                Debug.LogWarning("[Dan] Could not look up an installed chart: " + exception.Message);
            }

            return info;
        }

        /// <summary>The song from the copy a running course pinned; <paramref name="link"/> names it when that copy is gone.</summary>
        internal static DanSongInfo FromDirectory(string directory, string link)
        {
            DanSongInfo info = Resolve(link);
            if (string.IsNullOrEmpty(directory)) return info;
            try
            {
                SongPackage package = SongPackageStorage.LoadEntry(directory);
                if (package?.Manifest != null) info.Fill(package);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is InvalidDataException || exception is FormatException)
            {
                Debug.LogWarning("[Dan] Could not read the next song: " + exception.Message);
            }

            return info;
        }

        private void Fill(SongPackage package)
        {
            var manifest = package.Manifest;
            string title = string.IsNullOrWhiteSpace(manifest.title) ? manifest.scoreTitle : manifest.title;
            if (!string.IsNullOrWhiteSpace(title)) Title = title;
            DifficultyType = manifest.musicDifficultyType;
            string name = string.IsNullOrWhiteSpace(manifest.musicDifficultyType) ? null : manifest.musicDifficultyType.Trim().ToUpperInvariant();
            string number = manifest.playLevel > 0 ? manifest.playLevel.ToString(CultureInfo.InvariantCulture) : null;
            Difficulty = name != null && number != null ? name + " " + number : name ?? (number != null ? "Lv." + number : null);
            Charter = string.IsNullOrWhiteSpace(manifest.userName) ? null : manifest.userName.Trim();
            if (File.Exists(package.JacketPath))
            {
                JacketPath = package.JacketPath;
                JacketVersion = File.GetLastWriteTimeUtc(package.JacketPath).Ticks;
            }
        }
    }

    /// <summary>One saved 段位 with what the player has done with it, newest attempt first.</summary>
    internal sealed class DanRecord
    {
        internal DanRecord(DanDefinition definition, IReadOnlyList<DanAttempt> attempts, bool earned, bool equipped)
        {
            Definition = definition;
            Attempts = attempts;
            Earned = earned;
            Equipped = equipped;
            foreach (DanAttempt attempt in attempts)
            {
                int cleared = DanCopy.Cleared(attempt);
                if (cleared > FurthestCleared) FurthestCleared = cleared;
                if (attempt.Outcome == DanOutcome.Passed)
                {
                    Passes++;
                    int life = attempt.RemainingLife(definition);
                    if (life > BestLife) BestLife = life;
                }
            }
        }

        internal DanDefinition Definition { get; }
        internal IReadOnlyList<DanAttempt> Attempts { get; }
        internal bool Earned { get; }
        internal bool Equipped { get; }
        internal int Passes { get; }

        /// <summary>Most songs one attempt finished.</summary>
        internal int FurthestCleared { get; }

        /// <summary>Most life a passing attempt kept; -1 before the first pass.</summary>
        internal int BestLife { get; } = -1;

        internal DanAttempt Latest => Attempts.Count > 0 ? Attempts[0] : null;
    }

    /// <summary>The words, numbers and colors of the 段位 pages, kept apart from their layout.</summary>
    internal static class DanCopy
    {
        internal static string BestRemainingLife => L.T("最高剩余生命值");

        internal static readonly string[] JudgeNames = { "PERFECT", "GREAT", "GOOD", "BAD", "MISS" };

        internal static Color32[] JudgeColors => LibraryTheme.Colors.Judgements;

        internal static readonly Color32 Pass = new Color32(255, 206, 120, 255);
        internal static Color32 Life => LibraryTheme.Colors.Success;
        internal static Color32 LifeLow => LibraryTheme.Colors.Danger;

        internal static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        internal static int Damage(DanDamage damage, int judge)
        {
            switch (judge)
            {
                case 0: return damage.Perfect;
                case 1: return damage.Great;
                case 2: return damage.Good;
                case 3: return damage.Bad;
                default: return damage.Miss;
            }
        }

        /// <summary>A judgment's cost as the damage table shows it: "−3", or "0" when it costs nothing.</summary>
        internal static string Cost(int cost) => cost > 0 ? "−" + Number(cost) : "0";

        internal static int Judgments(DanSongResult song, int judge)
        {
            switch (judge)
            {
                case 0: return song.Score.perfectCount;
                case 1: return song.Score.greatCount;
                case 2: return song.Score.goodCount;
                case 3: return song.Score.badCount;
                default: return song.Score.missCount;
            }
        }

        /// <summary>Songs of the attempt that ended with the song completed.</summary>
        internal static int Cleared(DanAttempt attempt)
        {
            int cleared = 0;
            foreach (DanSongResult song in attempt.Songs)
            {
                if (song.Kind == PlayResultKind.Completed) cleared++;
            }

            return cleared;
        }

        internal static string Outcome(DanOutcome outcome)
        {
            switch (outcome)
            {
                case DanOutcome.Passed: return L.T("通过");
                case DanOutcome.Failed: return L.T("未通过");
                default: return L.T("未完成");
            }
        }

        /// <summary>The spaced-caps stamp beside <see cref="Outcome"/>; empty where the verdict already reads the same
        /// (English "Passed PASSED").</summary>
        internal static string OutcomeLatin(DanOutcome outcome)
        {
            string latin;
            switch (outcome)
            {
                case DanOutcome.Passed: latin = "PASSED"; break;
                case DanOutcome.Failed: latin = "FAILED"; break;
                default: latin = "INCOMPLETE"; break;
            }

            return string.Equals(Outcome(outcome), latin, StringComparison.OrdinalIgnoreCase) ? string.Empty : latin;
        }

        internal static Color32 OutcomeColor(DanOutcome outcome)
        {
            switch (outcome)
            {
                case DanOutcome.Passed: return Pass;
                case DanOutcome.Failed: return LibraryTheme.Colors.Danger;
                default: return LibraryTheme.Colors.TextSecondary;
            }
        }

        /// <summary>How one song of an attempt ended.</summary>
        internal static string SongEnd(PlayResultKind kind)
        {
            switch (kind)
            {
                case PlayResultKind.Completed: return L.T("完成");
                case PlayResultKind.Failed: return L.T("生命耗尽");
                default: return L.T("中途退出");
            }
        }

        internal static Color32 SongEndColor(PlayResultKind kind)
        {
            switch (kind)
            {
                case PlayResultKind.Completed: return Life;
                case PlayResultKind.Failed: return LibraryTheme.Colors.Danger;
                default: return LibraryTheme.Colors.Warning;
            }
        }

        internal static Color32 LifeColor(int life, int initial) =>
            initial > 0 && life * 5 <= initial ? LifeLow : Life;

        /// <summary>"1:23" for a position in a song.</summary>
        internal static string Clock(long milliseconds)
        {
            long seconds = Math.Max(0L, milliseconds) / 1000L;
            return (seconds / 60L).ToString(CultureInfo.InvariantCulture) + ":" + (seconds % 60L).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// "3F2A9C": the head of the course's id, short enough to read out and compare. The id hashes the share text the course
        /// writes back out, not what was pasted, so spacing, line breaks and field order never change
        /// it; any change to the songs, rules or plate does.
        /// </summary>
        internal static string Fingerprint(DanDefinition definition) => definition.Id.Substring(0, 6).ToUpperInvariant();

        /// <summary>"3 首  ·  生命值 100".</summary>
        internal static string Shape(DanDefinition definition) =>
            L.N("{0} 首", "{0} 首", definition.Songs.Count) + "  ·  " + L.T("生命值 {0}", Number(definition.InitialLife));

        /// <summary>What the player has done with a 段位, for its list row.</summary>
        internal static string Status(DanRecord record)
        {
            int count = record.Definition.Songs.Count;
            if (record.Earned)
            {
                return record.BestLife >= 0
                    ? L.T("已通过") + "  ·  " + BestRemainingLife + " " + Number(record.BestLife)
                    : L.T("已通过");
            }

            if (record.Attempts.Count == 0) return L.T("尚未挑战");
            return L.N("最远完成 {1} / {0} 首", "最远完成 {1} / {0} 首", count, record.FurthestCleared)
                + "  ·  " + L.N("挑战 {0} 次", "挑战 {0} 次", record.Attempts.Count);
        }

        internal static string Rules(DanDefinition definition) => string.Join("  ·  ",
            definition.AllowPause ? L.T("允许暂停") : L.T("禁止暂停"),
            definition.FailOnZero ? L.T("生命耗尽时失败") : L.T("生命耗尽后可打完整套"),
            definition.RestEnabled && definition.RestSeconds > 0
                ? L.T("曲间休息 {0} 秒", definition.RestSeconds) : L.T("无曲间休息"));

        /// <summary>One attempt in a line: how far it got and what was left.</summary>
        internal static string Attempt(DanAttempt attempt, DanDefinition definition)
        {
            int count = definition.Songs.Count;
            int life = attempt.RemainingLife(definition);
            switch (attempt.Outcome)
            {
                case DanOutcome.Passed:
                    return L.N("完成全部 {0} 首", "完成全部 {0} 首", count)
                        + "  ·  " + L.T("剩余生命值 {0} / {1}", Number(life), Number(definition.InitialLife));
                case DanOutcome.Failed:
                    return definition.FailOnZero ? L.T("第 {0} 首生命耗尽", attempt.Songs.Count) : L.T("已打完整套，剩余生命值为 0");
                default:
                    return attempt.Songs.Count == 0 || attempt.Songs[attempt.Songs.Count - 1].Kind == PlayResultKind.Completed
                        ? L.N("完成 {1} / {0} 首后中断", "完成 {1} / {0} 首后中断", count, Cleared(attempt))
                        : L.T("第 {0} 首中途退出", attempt.Songs.Count);
            }
        }

        internal static string When(DateTimeOffset when) =>
            when.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);

        /// <summary>A plain-language reason for a field the definition refused.</summary>
        internal static string Field(DanFieldException exception, int songCount = 0)
        {
            string field = exception.Field ?? string.Empty;
            if (field.StartsWith("songs[", StringComparison.Ordinal))
            {
                int close = field.IndexOf(']');
                if (close > 6 && int.TryParse(field.Substring(6, close - 6), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                {
                    return L.T("第 {0} 首的链接无法识别，请使用谱面的分享链接", index + 1);
                }
            }

            switch (field)
            {
                case "version": return L.T("无法识别 Open Sekai 段位分享文本的版本");
                case "json": return L.T("分享文本不完整或已损坏，请重新复制");
                case "initialLife": return L.T("初始生命值需要是大于 0 的整数");
                case "damage": return L.T("缺少生命值扣减表");
                case "songs": return songCount < 2 ? L.T("段位至少需要两首曲目") : L.T("曲目列表无效");
                case "style": return L.T("缺少段位牌样式");
                case "style.label": return L.T("段位名不能为空，也不能包含控制字符");
                case "style.emblem": return L.T("段位牌图案无效");
                case "style.color": return L.T("颜色需要写成 #RRGGBB，例如 #526DC8");
                case "style.tier": return L.T("段位牌的阶位无效");
                case "style.grade": return L.T("段位牌的级别需要是 I 到 X 或 α 到 ω");
            }

            if (field.StartsWith("damage.", StringComparison.Ordinal))
            {
                string judge = field.Substring(7);
                int at = Array.IndexOf(JudgeNames, judge.ToUpperInvariant());
                return at >= 0
                    ? L.T("{0} 的生命值扣减需要是不小于 0 的整数", JudgeNames[at])
                    : L.T("生命值扣减表里有无法识别的项目：{0}", judge);
            }

            return L.T("分享文本里有无法识别的字段：{0}", field);
        }

        /// <summary>The lines of a pasted text that name a level, in order: for adding many songs at once.</summary>
        internal static List<string> LevelLinks(string text)
        {
            var links = new List<string>();
            if (string.IsNullOrEmpty(text)) return links;
            foreach (string token in text.Split(new[] { ' ', '\n', '\r', '\t', ',', '，' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (SonolusServerAddress.TryParse(token, out _, out string level, out _) && !string.IsNullOrEmpty(level))
                {
                    links.Add(token.Trim());
                }
            }

            return links;
        }

        /// <summary>True when the text looks like a shared 段位 (its first line is the format prefix).</summary>
        internal static bool IsShareText(string text) =>
            text != null && text.TrimStart().StartsWith(DanDefinition.PREFIX, StringComparison.Ordinal);
    }
}
