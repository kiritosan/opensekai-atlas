using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using OpenSekai.Shared.Localization;

namespace OpenSekai.Infrastructure.Sonolus
{
    /// <summary>
    /// Renders Sonolus text for display. Servers write labels as text constants the client
    /// localizes, following https://wiki.sonolus.com/custom-server-specs/misc/text-localization:
    /// <list type="bullet">
    /// <item><c>#KEY</c> is the key's text; <c>#KEY:argument</c> puts the argument in the text's
    /// <c>{0}</c>, or appends it when there is none. The argument is itself text, so keys nest
    /// (<c>#AUTHOR:#SEPARATOR_COLON:Kai</c> reads 作者：Kai).</item>
    /// <item><c>##:literal</c> escapes; <c>##LOCALIZE:{json}</c> picks a language;
    /// <c>##TIME_RELATIVE:ms</c> and <c>##TIME_FULL:ms</c> format a Unix time.</item>
    /// <item>Multi-line text is read one line at a time.</item>
    /// </list>
    /// Known publishers also have translations for their own display text. Query keys and values
    /// must always come from the original response.
    /// </summary>
    public static class SonolusText
    {
        private const int MAX_DEPTH = 32;
        private const string PLACEHOLDER_SUFFIX = "_PLACEHOLDER";

        // After the interface's own language: English, then Simplified and Traditional Chinese, then the first one given.
        private static readonly string[] _languages = { "en", "zhs", "zh-Hans", "zh-CN", "zh", "zht", "zh-Hant" };

        private static readonly Regex _untitledChartsAgo = new Regex(@"^(\d+)(mo|yr|y|w|d|h|m|s) ago$", RegexOptions.CultureInvariant);

        // Standard Sonolus constants (the Text list of @sonolus/core). "{0}" marks where an
        // argument goes; without it the argument follows the text.
        private static readonly Dictionary<string, string> _table = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Separators and wrappers
            ["#PREFIX_LIST"] = "· ",
            ["#PREFIX_QUOTE"] = "> ",
            ["#SEPARATOR_SPACE"] = " ",
            ["#SEPARATOR_AND"] = " & ",
            ["#SEPARATOR_PLUS"] = " + ",
            ["#SEPARATOR_SLASH"] = " / ",
            ["#SEPARATOR_LESSER"] = " < ",
            ["#SEPARATOR_GREATER"] = " > ",
            ["#SEPARATOR_QUOTE_SINGLE_LEFT"] = "‘",
            ["#SEPARATOR_QUOTE_SINGLE_RIGHT"] = "’",
            ["#SEPARATOR_QUOTE_DOUBLE_LEFT"] = "“",
            ["#SEPARATOR_QUOTE_DOUBLE_RIGHT"] = "”",
            ["#SEPARATOR_BRACKET_LEFT"] = "[",
            ["#SEPARATOR_BRACKET_RIGHT"] = "]",
            ["#SURROUND_QUOTES_SINGLE"] = "‘{0}’",
            ["#SURROUND_QUOTES_DOUBLE"] = "“{0}”",
            ["#SURROUND_BRACKETS"] = "[{0}]",

            // Item kinds
            ["#CUSTOM_SERVER"] = L.Mark("自定义服务器"),
            ["#COLLECTION"] = L.Mark("合集"),
            ["#SERVER"] = L.Mark("服务器"),
            ["#POST"] = L.Mark("帖子"),
            ["#PLAYLIST"] = L.Mark("歌单"),
            ["#LEVEL"] = L.Mark("谱面"),
            ["#LEVELS"] = L.Mark("谱面"),
            ["#SKIN"] = L.Mark("皮肤"),
            ["#BACKGROUND"] = L.Mark("背景"),
            ["#EFFECT"] = L.Mark("音效"),
            ["#PARTICLE"] = L.Mark("粒子"),
            ["#ENGINE"] = L.Mark("引擎"),
            ["#REPLAY"] = L.Mark("回放"),
            ["#USER"] = L.Mark("用户"),
            ["#ROOM"] = L.Mark("房间"),

            // Results
            ["#GRADE"] = L.Mark("评级"),
            ["#ARCADE_SCORE"] = L.Mark("街机分数"),
            ["#ACCURACY_SCORE"] = L.Mark("准确度分数"),
            ["#COMBO"] = L.Mark("连击"),
            ["#PERFECT"] = "PERFECT",
            ["#GREAT"] = "GREAT",
            ["#GOOD"] = "GOOD",
            ["#MISS"] = "MISS",
            ["#JUDGMENT"] = L.Mark("判定"),
            ["#ACCURACY"] = L.Mark("准确度"),
            ["#SCORE"] = L.Mark("分数"),
            ["#RANKING"] = L.Mark("排名"),

            // Fields, search and sorting
            ["#FILTER"] = L.Mark("筛选"),
            ["#SORT"] = L.Mark("排序"),
            ["#SORT_BY"] = L.Mark("排序方式"),
            ["#SORT_ORDER"] = L.Mark("排序顺序"),
            ["#ORDER"] = L.Mark("顺序"),
            ["#KEYWORDS"] = L.Mark("关键词"),
            ["#KEYWORD"] = L.Mark("关键词"),
            ["#NAME"] = L.Mark("名称"),
            ["#SOURCE"] = L.Mark("来源"),
            ["#RATING"] = L.Mark("等级"),
            ["#RATING_MINIMUM"] = L.Mark("最低等级"),
            ["#RATING_MAXIMUM"] = L.Mark("最高等级"),
            ["#MIN_RATING"] = L.Mark("最低等级"),
            ["#MAX_RATING"] = L.Mark("最高等级"),
            ["#TITLE"] = L.Mark("标题"),
            ["#SUBTITLE"] = L.Mark("副标题"),
            ["#ARTISTS"] = L.Mark("艺术家"),
            ["#TIME"] = L.Mark("时间"),
            ["#DATE"] = L.Mark("日期"),
            ["#AUTHOR"] = L.Mark("作者"),
            ["#AUTHORS"] = L.Mark("作者"),
            ["#COAUTHOR"] = L.Mark("共同作者"),
            ["#COLLABORATOR"] = L.Mark("合作者"),
            ["#LYRICIST"] = L.Mark("作词"),
            ["#COMPOSER"] = L.Mark("作曲"),
            ["#ARRANGER"] = L.Mark("编曲"),
            ["#DESCRIPTION"] = L.Mark("描述"),
            ["#GENRE"] = L.Mark("曲风"),
            ["#TYPE"] = L.Mark("类型"),
            ["#CATEGORY"] = L.Mark("分类"),
            ["#STATUS"] = L.Mark("状态"),
            ["#LANGUAGE"] = L.Mark("语言"),
            ["#DIFFICULTY"] = L.Mark("难度"),
            ["#VERSION"] = L.Mark("版本"),
            ["#LENGTH"] = L.Mark("时长"),
            ["#LENGTH_MINIMUM"] = L.Mark("最短时长"),
            ["#LENGTH_MAXIMUM"] = L.Mark("最长时长"),
            ["#ADDITIONAL_INFORMATION"] = L.Mark("附加信息"),
            ["#TIMEZONE"] = L.Mark("时区"),
            ["#REGION"] = L.Mark("地区"),
            ["#TAG"] = L.Mark("标签"),
            ["#TAGS"] = L.Mark("标签"),
            ["#INCLUDE_TAG"] = L.Mark("包含标签"),
            ["#EXCLUDE_TAG"] = L.Mark("排除标签"),
            ["#CONTENT"] = L.Mark("内容"),
            ["#COMMENT"] = L.Mark("评论"),
            ["#COMMENTS"] = L.Mark("评论"),
            ["#MESSAGE"] = L.Mark("消息"),
            ["#NOTIFICATION"] = L.Mark("通知"),
            ["#ROLE"] = L.Mark("身份"),
            ["#PERMISSION"] = L.Mark("权限"),
            ["#SEARCH"] = L.Mark("搜索"),
            ["#ADVANCED"] = L.Mark("高级"),
            ["#QUICK"] = L.Mark("快速"),
            ["#PUBLISHED_AT"] = L.Mark("发布时间"),
            ["#CREATED_AT"] = L.Mark("上传时间"),
            ["#UPDATED_AT"] = L.Mark("更新时间"),
            ["#PLAYS"] = L.Mark("游玩次数"),
            ["#DOWNLOADS"] = L.Mark("下载次数"),
            ["#LIKES"] = L.Mark("点赞数"),

            // Common values
            ["#ON"] = L.Mark("开"),
            ["#OFF"] = L.Mark("关"),
            ["#YES"] = L.Mark("是"),
            ["#NO"] = L.Mark("否"),
            ["#NONE"] = L.Mark("无"),
            ["#ANY"] = L.Mark("任意"),
            ["#ALL"] = L.Mark("全部"),
            ["#OTHERS"] = L.Mark("其他"),
            ["#SHORT"] = L.Mark("短"),
            ["#LONG"] = L.Mark("长"),
            ["#HIGH"] = L.Mark("高"),
            ["#MID"] = L.Mark("中"),
            ["#LOW"] = L.Mark("低"),
            ["#ASCENDING"] = L.Mark("升序"),
            ["#DESCENDING"] = L.Mark("降序"),
            ["#DEFAULT"] = L.Mark("默认"),
            ["#RANDOM"] = L.Mark("随机"),

            // Difficulties stay in the game's own capitals
            ["#SIMPLE"] = "SIMPLE",
            ["#EASY"] = "EASY",
            ["#NORMAL"] = "NORMAL",
            ["#HARD"] = "HARD",
            ["#EXPERT"] = "EXPERT",
            ["#MASTER"] = "MASTER",
            ["#APPEND"] = "APPEND",
            ["#PRO"] = "PRO",
            ["#TECHNICAL"] = "TECHNICAL",
            ["#SPECIAL"] = "SPECIAL",

            // Units and times
            ["#PERCENTAGE_UNIT"] = "{0}%",

            // Sections
            ["#NEWEST"] = L.Mark("最新"),
            ["#OLDEST"] = L.Mark("最早"),
            ["#RECOMMENDED"] = L.Mark("推荐"),
            ["#POPULAR"] = L.Mark("人气"),
            ["#FEATURED"] = L.Mark("特别推荐"),
            ["#TRENDING"] = L.Mark("趋势"),
            ["#HOT"] = L.Mark("热门"),
            ["#NEW"] = L.Mark("新"),
            ["#STAFF_PICK"] = L.Mark("精选"),
            ["#COMPETITIVE"] = L.Mark("竞技"),
            ["#TOURNAMENT"] = L.Mark("比赛"),
            ["#HOLIDAY"] = L.Mark("节日"),
            ["#LIMITED"] = L.Mark("限定"),
            ["#ANNOUNCEMENT"] = L.Mark("公告"),
            ["#INFORMATION"] = L.Mark("信息"),
            ["#HELP"] = L.Mark("帮助"),
            ["#MAINTENANCE"] = L.Mark("维护"),
            ["#EVENT"] = L.Mark("活动"),
            ["#UPDATE"] = L.Mark("更新"),
            ["#RELATED"] = L.Mark("相关"),
            ["#SAME_AUTHOR"] = L.Mark("同一作者"),
            ["#SAME_ARTISTS"] = L.Mark("同一艺术家"),
            ["#SAME_RATING"] = L.Mark("同等级"),
            ["#SAME_CATEGORY"] = L.Mark("同分类"),
            ["#SAME_DIFFICULTY"] = L.Mark("同难度"),
            ["#SAME_GENRE"] = L.Mark("同曲风"),
            ["#SAME_VERSION"] = L.Mark("同版本"),
            ["#OTHER_AUTHORS"] = L.Mark("其他作者"),
            ["#OTHER_ARTISTS"] = L.Mark("其他艺术家"),
            ["#OTHER_RATINGS"] = L.Mark("其他等级"),
            ["#OTHER_CATEGORIES"] = L.Mark("其他分类"),
            ["#OTHER_DIFFICULTIES"] = L.Mark("其他难度"),
            ["#OTHER_GENRES"] = L.Mark("其他曲风"),
            ["#OTHER_VERSIONS"] = L.Mark("其他版本"),

            // Visibility and level tags
            ["#DRAFT"] = L.Mark("草稿"),
            ["#PUBLIC"] = L.Mark("公开"),
            ["#PRIVATE"] = L.Mark("私有"),
            ["#UNLISTED"] = L.Mark("未列出"),
            ["#FAVORITE"] = L.Mark("最爱"),
            ["#POP"] = L.Mark("流行"),
            ["#ROCK"] = L.Mark("摇滚"),
            ["#HIPHOP"] = L.Mark("嘻哈"),
            ["#COUNTRY"] = L.Mark("乡村"),
            ["#ELECTRONIC"] = L.Mark("电子"),
            ["#METAL"] = L.Mark("金属"),
            ["#CLASSICAL"] = L.Mark("古典"),
            ["#FOLK"] = L.Mark("民谣"),
            ["#INDIE"] = L.Mark("独立"),
            ["#ANIME"] = L.Mark("动画"),
            ["#VOCALOID"] = "VOCALOID",
            ["#REMIX"] = L.Mark("混音"),
            ["#INSTRUMENTAL"] = L.Mark("纯音乐"),
            ["#SHORT_VERSION"] = L.Mark("短版"),
            ["#LONG_VERSION"] = L.Mark("长版"),
            ["#CUT_VERSION"] = L.Mark("剪辑版"),
            ["#FULL_VERSION"] = L.Mark("完整版"),
            ["#EXTENDED_VERSION"] = L.Mark("加长版"),
            ["#LIVE_VERSION"] = L.Mark("现场版"),
            ["#MEDLEY"] = L.Mark("串烧"),
            ["#EXPLICIT"] = L.Mark("露骨内容"),
            ["#MULTI_FINGER"] = L.Mark("多指"),
            ["#FULL_HAND"] = L.Mark("全手"),
            ["#CROSS_HAND"] = L.Mark("交叉手"),
            ["#GIMMICK"] = L.Mark("特殊机制"),
            ["#EPILEPSY"] = L.Mark("光敏警告"),
            ["#COLLABORATION"] = L.Mark("合作"),

            // People
            ["#OWNER"] = L.Mark("所有者"),
            ["#ADMIN"] = L.Mark("管理员"),
            ["#DEVELOPER"] = L.Mark("开发者"),
            ["#MODERATOR"] = L.Mark("版主"),
            ["#REVIEWER"] = L.Mark("审核员"),
            ["#BANNED"] = L.Mark("已封禁"),
            ["#PLAYER"] = L.Mark("玩家"),
            ["#WINNER"] = L.Mark("获胜者"),

            // Actions and states
            ["#ADD"] = L.Mark("添加"),
            ["#ADDED"] = L.Mark("已添加"),
            ["#CREATE"] = L.Mark("创建"),
            ["#CREATED"] = L.Mark("已创建"),
            ["#REPLY"] = L.Mark("回复"),
            ["#REPLIED"] = L.Mark("已回复"),
            ["#REVIEW"] = L.Mark("审核"),
            ["#REVIEWING"] = L.Mark("审核中…"),
            ["#REVIEWED"] = L.Mark("已审核"),
            ["#VERIFY"] = L.Mark("验证"),
            ["#VERIFYING"] = L.Mark("验证中…"),
            ["#VERIFIED"] = L.Mark("已验证"),
            ["#UPLOAD"] = L.Mark("上传"),
            ["#UPLOADING"] = L.Mark("上传中…"),
            ["#UPLOADED"] = L.Mark("已上传"),
            ["#SUBMIT"] = L.Mark("提交"),
            ["#SUBMITTING"] = L.Mark("提交中…"),
            ["#SUBMITTED"] = L.Mark("已提交"),
            ["#EDIT"] = L.Mark("编辑"),
            ["#EDITING"] = L.Mark("编辑中…"),
            ["#EDITED"] = L.Mark("已编辑"),
            ["#LIKE"] = L.Mark("点赞"),
            ["#LIKED"] = L.Mark("已点赞"),
            ["#DISLIKE"] = L.Mark("点踩"),
            ["#DISLIKED"] = L.Mark("已点踩"),
            ["#BOOKMARK"] = L.Mark("收藏"),
            ["#BOOKMARKED"] = L.Mark("已收藏"),
            ["#DELETE"] = L.Mark("删除"),
            ["#DELETED"] = L.Mark("已删除"),
            ["#REMOVED"] = L.Mark("已移除"),
            ["#RESTORED"] = L.Mark("已恢复"),
            ["#LOCK"] = L.Mark("锁定"),
            ["#LOCKED"] = L.Mark("已锁定"),
            ["#UNLOCKED"] = L.Mark("已解锁"),
            ["#PIN"] = L.Mark("置顶"),
            ["#PINNED"] = L.Mark("已置顶"),
            ["#UNPINNED"] = L.Mark("已取消置顶"),
            ["#FOLLOWING"] = L.Mark("关注中"),
            ["#FOLLOWED"] = L.Mark("已关注"),
            ["#SUBSCRIBED"] = L.Mark("已订阅"),
            ["#PUBLISH"] = L.Mark("发布"),
            ["#PUBLISHING"] = L.Mark("发布中…"),
            ["#PUBLISHED"] = L.Mark("已发布"),
            ["#APPROVED"] = L.Mark("已通过"),
            ["#DENIED"] = L.Mark("已拒绝"),
            ["#ACCEPTED"] = L.Mark("已接受"),
            ["#REJECTED"] = L.Mark("已驳回"),
            ["#STARRED"] = L.Mark("已标星")
        };

        // Publishers' own display text in Simplified Chinese, applied only when the interface is: other
        // languages show the publisher's words as sent, which beats a translation of a translation.
        // l10n-ignore-begin: Chinese renderings of publisher text, not interface text
        private static readonly Dictionary<string, string> _untitledCharts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Advanced Search"] = "高级搜索",
            ["Enter text"] = "输入文字",
            ["Random Rated Chart"] = "随机评定谱面",
            ["Rated Charts"] = "评定谱面",
            ["Which charts to show by staff rating. Starts from what you set in Configuration."] = "按团队评定筛选要显示的谱面，初始值取自你在服务器配置中的设置。",
            ["Unrated"] = "未评定",
            ["Staff Pick"] = "精选",
            ["Spotlight"] = "聚光推荐",
            ["Don't Filter by Staff Pick"] = "不限",
            ["Only Staff Picks"] = "仅精选谱面",
            ["Only Not Staff Picks"] = "仅非精选谱面",
            ["Minimum Rating"] = "最低等级",
            ["Maximum Rating"] = "最高等级",
            ["Title Contains"] = "标题包含",
            ["Chart Author Name Contains"] = "谱面作者名称包含",
            ["Charter Name Contains"] = "谱师名称包含",
            ["Description Contains"] = "简介包含",
            ["Artists Contains"] = "艺术家名称包含",
            ["Minimum Likes"] = "最少点赞数",
            ["Maximum Likes"] = "最多点赞数",
            ["Minimum Comments"] = "最少评论数",
            ["Maximum Comments"] = "最多评论数",
            ["Tags (comma-separated)"] = "标签（用英文逗号分隔）",
            ["Enter tags"] = "输入标签",
            ["Must include tags"] = "必须包含的标签",
            ["Must not include tags"] = "必须排除的标签",
            ["Multi-Finger Recommended"] = "建议多指",
            ["3 Fingers"] = "3 指",
            ["4 Fingers"] = "4 指",
            ["5 Fingers"] = "5 指",
            ["6+ Fingers"] = "6 指以上",
            ["Showcase Chart"] = "展示谱",
            ["Stamina Chart"] = "耐力谱",
            ["Long Chart"] = "长谱",
            ["Short Chart"] = "短谱",
            ["Dynamic Stages"] = "动态舞台",
            ["Sort By"] = "排序方式",
            ["Sort by options.\nNote: Title is sorted from A-Z when descending."] = "排序依据。\n注意：选择降序时，标题按 A–Z 排列。",
            ["Date Published"] = "发布时间",
            ["Date Uploaded"] = "上传时间",
            ["Rating"] = "等级",
            ["Likes"] = "点赞数",
            ["Comments Count"] = "评论数",
            ["Trending"] = "热度",
            ["Title (A-Z)"] = "标题（A–Z）",
            ["Sort Order"] = "排序顺序",
            ["Descending"] = "降序",
            ["Ascending"] = "升序",
            ["Random Staff Pick"] = "随机精选",
            ["Staff picks are charts we've reviewed and found both fun and playable!"] = "精选谱面由团队审核，兼顾趣味性和可玩性。",
            ["Arcade Score"] = "街机分数",
            ["Accuracy Score"] = "准确度分数",
            ["Arcade Score (no speed bonus)"] = "街机分数（无速度加成）",
            ["Ranked Match"] = "排位赛",
            ["Least Combo Breaks"] = "最少断连",
            ["Least Misses"] = "最少 MISS",
            ["Perfect Count"] = "PERFECT 数"
        };

        private static readonly Dictionary<string, string> _sbuga = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["#ADVANCED"] = "高级搜索",
            ["#ARTISTS"] = "演唱者",
            ["#CATEGORY"] = "演唱版本",
            ["Descending"] = "降序",
            ["Ascending"] = "升序",
            ["Ascending or Descending"] = "升序或降序",
            ["25時、ナイトコードで。"] = "25时，在 Nightcord。",
            ["ALL ORIGINAL ユニット"] = "全原创组合",
            ["ALLユニット"] = "全组合",
            ["バーチャル・シンガー"] = "虚拟歌手",
            ["Nightcord at 25:00 ver."] = "25时，在 Nightcord。版",
            ["COLORFUL LIVE ver."] = "COLORFUL LIVE 版",
            ["Instrumental ver."] = "纯伴奏版",
            ["Leo/need ver."] = "Leo/need 版",
            ["MORE MORE JUMP！ ver."] = "MORE MORE JUMP！版",
            ["VIRTUAL SINGER ver."] = "虚拟歌手版",
            ["Vivid BAD SQUAD ver."] = "Vivid BAD SQUAD 版",
            ["COLORFUL STAGE! The Movie ver."] = "《世界计划》剧场版",
            ["Ensemble Stars!! Crossover ver."] = "《偶像梦幻祭！！》联动版",
            ["Cover ver."] = "其他演唱版",
            ["April Fool's ver."] = "愚人节版",
            ["コネクトライブ(DAY1)ver."] = "Connect Live 第 1 天版",
            ["コネクトライブ(DAY1/DAY2)ver."] = "Connect Live 第 1、2 天版",
            ["Connect Live (DAY1 Night) ver."] = "Connect Live 第 1 天晚场版",
            ["Connect Live (DAY1 Day) ver."] = "Connect Live 第 1 天日场版",
            ["コネクトライブ(DAY2)ver."] = "Connect Live 第 2 天版",
            ["Connect Live (DAY2 Night) ver."] = "Connect Live 第 2 天晚场版",
            ["Connect Live (DAY2 Day) ver."] = "Connect Live 第 2 天日场版",
            ["Connect Live ver."] = "Connect Live 版",
            ["SEKAI ver."] = "SEKAI 版",
            ["Wonderlands×Showtime ver."] = "Wonderlands×Showtime 版"
        };

        private static readonly Dictionary<string, string> _nextSekai = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["#ADVANCED"] = "高级搜索",
            ["6+ Input"] = "6 指以上",
            ["Dynamic Stages"] = "动态舞台",
            ["CotW"] = "本周谱面"
        };
        // l10n-ignore-end

        /// <summary>Renders Sonolus text, with the translations of this publisher's own display text.</summary>
        public static string Localize(string text, SonolusServerAddress server = null) => Localize(text, server, DateTimeOffset.UtcNow);

        /// <summary><see cref="Localize(string, SonolusServerAddress)"/> with relative times measured from <paramref name="now"/>.</summary>
        internal static string Localize(string text, SonolusServerAddress server, DateTimeOffset now)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            Dictionary<string, string> publisher = PublisherTable(server);
            if (publisher != null && publisher.TryGetValue(text, out string whole))
            {
                return InChinese ? whole : text;
            }

            if (text.IndexOf('\n') < 0)
            {
                return Evaluate(text, publisher, now, 0);
            }

            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = Evaluate(lines[i].TrimEnd('\r'), publisher, now, 0);
            }

            return string.Join("\n", lines);
        }

        private static Dictionary<string, string> PublisherTable(SonolusServerAddress server)
        {
            switch (server?.Host)
            {
                case "untitledcharts.com":
                case "untitledcharts.com:443":
                    return _untitledCharts;
                case "sonolus.sbuga.com":
                case "sonolus.sbuga.com:443":
                    return _sbuga;
                case "coconut.sonolus.com":
                case "coconut.sonolus.com:443":
                    return server.Prefix == "/next-sekai" ? _nextSekai : null;
                default:
                    return null;
            }
        }

        private static string Evaluate(string text, Dictionary<string, string> publisher, DateTimeOffset now, int depth)
        {
            if (publisher != null && publisher.TryGetValue(text, out string translated))
            {
                return InChinese ? translated : text;
            }

            if (ReferenceEquals(publisher, _untitledCharts) && TryUntitledChartsAgo(text, out string ago))
            {
                return ago;
            }

            if (text.Length < 2 || text[0] != '#' || depth > MAX_DEPTH)
            {
                return text;
            }

            int colon = text.IndexOf(':');
            string head = colon < 0 ? text : text.Substring(0, colon);
            string argument = colon < 0 ? null : text.Substring(colon + 1);
            if (head[1] == '#')
            {
                return Function(head, argument, now) ?? text;
            }

            if (!IsKey(head))
            {
                return text;
            }

            string value = argument == null ? string.Empty : Evaluate(argument, publisher, now, depth + 1);
            if (argument != null && TryCount(value, out long count))
            {
                string counted = Counted(head, count, value);
                if (counted != null)
                {
                    return counted;
                }
            }

            string template = Template(head, publisher);
            return template.Contains("{0}") ? template.Replace("{0}", value) : template + value;
        }

        /// <summary>True when the interface is in Simplified Chinese, the language the publisher tables are written in.</summary>
        private static bool InChinese => L.Language.Code == Languages.SOURCE;

        private static bool TryCount(string value, out long count)
        {
            count = 0L;
            if (!double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                || double.IsNaN(number) || Math.Abs(number) > long.MaxValue / 2)
            {
                return false;
            }

            // 1.5 hours reads as plural; only a whole 1 takes the singular.
            count = number == Math.Floor(number) ? (long)Math.Abs(number) : 2L;
            return true;
        }

        /// <summary>
        /// The units and relative times, by count so each language picks its plural; the number is shown as
        /// <paramref name="shown"/>. Null for every other key.
        /// </summary>
        private static string Counted(string key, long count, string shown)
        {
            // L10N: {1} 是服务器给出的数字，按数量取单复数
            switch (key)
            {
                case "#YEAR_UNIT": return L.N("{1} 年", "{1} 年", count, shown);
                case "#MONTH_UNIT": return L.N("{1} 个月", "{1} 个月", count, shown);
                case "#DAY_UNIT": return L.N("{1} 天", "{1} 天", count, shown);
                case "#HOUR_UNIT": return L.N("{1} 小时", "{1} 小时", count, shown);
                case "#MINUTE_UNIT": return L.N("{1} 分钟", "{1} 分钟", count, shown);
                case "#SECOND_UNIT": return L.N("{1} 秒", "{1} 秒", count, shown);
                case "#MILLISECOND_UNIT": return L.N("{1} 毫秒", "{1} 毫秒", count, shown);
                case "#YEAR_PAST": return L.N("{1} 年前", "{1} 年前", count, shown);
                case "#MONTH_PAST": return L.N("{1} 个月前", "{1} 个月前", count, shown);
                case "#WEEK_PAST": return L.N("{1} 周前", "{1} 周前", count, shown);
                case "#DAY_PAST": return L.N("{1} 天前", "{1} 天前", count, shown);
                case "#HOUR_PAST": return L.N("{1} 小时前", "{1} 小时前", count, shown);
                case "#MINUTE_PAST": return L.N("{1} 分钟前", "{1} 分钟前", count, shown);
                case "#SECOND_PAST": return L.N("{1} 秒前", "{1} 秒前", count, shown);
                case "#MILLISECOND_PAST": return L.N("{1} 毫秒前", "{1} 毫秒前", count, shown);
                case "#YEAR_FUTURE": return L.N("{1} 年后", "{1} 年后", count, shown);
                case "#MONTH_FUTURE": return L.N("{1} 个月后", "{1} 个月后", count, shown);
                case "#DAY_FUTURE": return L.N("{1} 天后", "{1} 天后", count, shown);
                case "#HOUR_FUTURE": return L.N("{1} 小时后", "{1} 小时后", count, shown);
                case "#MINUTE_FUTURE": return L.N("{1} 分钟后", "{1} 分钟后", count, shown);
                case "#SECOND_FUTURE": return L.N("{1} 秒后", "{1} 秒后", count, shown);
                case "#MILLISECOND_FUTURE": return L.N("{1} 毫秒后", "{1} 毫秒后", count, shown);
                default: return null;
            }
        }

        /// <summary>Punctuation in the language's own style (<see cref="Shared.Localization.Punctuation"/>). Null for every other key.</summary>
        private static string Punctuation(string key)
        {
            switch (key)
            {
                case "#SEPARATOR_COMMA": return Shared.Localization.Punctuation.Comma;
                case "#SEPARATOR_COLON": return Shared.Localization.Punctuation.Colon;
                case "#SEPARATOR_PARENTHESIS_LEFT": return Shared.Localization.Punctuation.OpenParenthesis;
                case "#SEPARATOR_PARENTHESIS_RIGHT": return Shared.Localization.Punctuation.CloseParenthesis;
                case "#SURROUND_PARENTHESES": return Shared.Localization.Punctuation.Parenthesized("{0}");
                default: return null;
            }
        }

        // A key is # then capitals, digits and underscores, starting with a letter, so "#1" stays as written.
        private static bool IsKey(string head)
        {
            if (head.Length < 2 || head[1] < 'A' || head[1] > 'Z')
            {
                return false;
            }

            for (int i = 2; i < head.Length; i++)
            {
                char c = head[i];
                if (!(c >= 'A' && c <= 'Z') && !(c >= '0' && c <= '9') && c != '_')
                {
                    return false;
                }
            }

            return true;
        }

        private static string Template(string key, Dictionary<string, string> publisher)
        {
            if (InChinese && publisher != null && publisher.TryGetValue(key, out string own))
            {
                return own;
            }

            string punctuation = Punctuation(key);
            if (punctuation != null)
            {
                return punctuation;
            }

            if (_table.TryGetValue(key, out string text))
            {
                return L.T(text);
            }

            if (key.EndsWith(PLACEHOLDER_SUFFIX, StringComparison.Ordinal)
                && _table.TryGetValue(key.Substring(0, key.Length - PLACEHOLDER_SUFFIX.Length), out string field))
            {
                // L10N: 搜索框的占位文字，{0} 是字段名
                return L.T("输入{0}", L.T(field));
            }

            string words = key.Substring(1).Replace('_', ' ').ToLowerInvariant();
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(words);
        }

        // ##-functions; null leaves the text as written.
        private static string Function(string head, string argument, DateTimeOffset now)
        {
            switch (head)
            {
                case "##":
                    return argument;
                case "##LOCALIZE":
                    return argument == null ? null : PickLanguage(argument) ?? argument;
                case "##TIME_RELATIVE":
                    return TryTime(argument, out long relative) ? Relative(relative, now) : argument;
                case "##TIME_FULL":
                    return TryTime(argument, out long full)
                        ? DateTimeOffset.FromUnixTimeMilliseconds(full).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                        : argument;
                default:
                    return argument;
            }
        }

        private static string PickLanguage(string json)
        {
            JObject texts;
            try
            {
                texts = JObject.Parse(json);
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return null;
            }

            foreach (string language in PreferredLanguages())
            {
                if (texts[language] is JValue value && value.Type == JTokenType.String)
                {
                    return (string)value;
                }
            }

            foreach (JProperty property in texts.Properties())
            {
                if (property.Value.Type == JTokenType.String)
                {
                    return (string)property.Value;
                }
            }

            return null;
        }

        /// <summary>The interface's language first, by Sonolus code and by tag; Chinese readers take the other script before English.</summary>
        private static IEnumerable<string> PreferredLanguages()
        {
            LanguageInfo language = L.Language;
            if (language.SonolusCode != null) yield return language.SonolusCode;
            yield return language.Code;
            int dash = language.Code.IndexOf('-');
            if (dash > 0) yield return language.Code.Substring(0, dash);
            if (language.Code == Languages.SOURCE) yield return "zh-CN";
            if (language.Code == "zh-Hant")
            {
                yield return "zh-TW";
                yield return "zhs";
                yield return "zh-Hans";
            }

            foreach (string code in _languages) yield return code;
        }

        private static bool TryTime(string argument, out long milliseconds)
        {
            milliseconds = 0L;
            if (argument == null
                || !double.TryParse(argument.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || double.IsNaN(value) || Math.Abs(value) > 253402300799000d)
            {
                return false;
            }

            milliseconds = (long)value;
            return true;
        }

        private static string Relative(long milliseconds, DateTimeOffset now)
        {
            long difference = milliseconds - now.ToUnixTimeMilliseconds();
            bool future = difference > 0L;
            long span = Math.Abs(difference);
            const long SECOND = 1000L;
            const long MINUTE = 60L * SECOND;
            const long HOUR = 60L * MINUTE;
            const long DAY = 24L * HOUR;
            if (span < SECOND)
            {
                return future ? L.T("即将") : L.T("刚刚");
            }

            (string unit, long size) = span >= 365L * DAY ? ("YEAR", 365L * DAY)
                : span >= 30L * DAY ? ("MONTH", 30L * DAY)
                : span >= DAY ? ("DAY", DAY)
                : span >= HOUR ? ("HOUR", HOUR)
                : span >= MINUTE ? ("MINUTE", MINUTE)
                : ("SECOND", SECOND);
            long count = span / size;
            return Counted("#" + unit + (future ? "_FUTURE" : "_PAST"), count, count.ToString(CultureInfo.InvariantCulture));
        }

        // UntitledCharts formats its own times ("2m ago", "11h ago") instead of sending ##TIME_RELATIVE.
        private static bool TryUntitledChartsAgo(string text, out string translated)
        {
            translated = null;
            Match match = _untitledChartsAgo.Match(text);
            if (!match.Success)
            {
                return false;
            }

            string key = match.Groups[2].Value switch
            {
                "s" => "#SECOND_PAST",
                "m" => "#MINUTE_PAST",
                "h" => "#HOUR_PAST",
                "d" => "#DAY_PAST",
                "w" => "#WEEK_PAST",
                "mo" => "#MONTH_PAST",
                _ => "#YEAR_PAST"
            };
            string shown = match.Groups[1].Value;
            translated = Counted(key, long.TryParse(shown, NumberStyles.None, CultureInfo.InvariantCulture, out long count) ? count : 2L, shown);
            return true;
        }
    }
}
