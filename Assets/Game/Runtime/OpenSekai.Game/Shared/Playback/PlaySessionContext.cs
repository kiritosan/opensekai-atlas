using System;
using UnityEngine;

namespace OpenSekai.Shared.Playback
{
    /// <summary>
    /// Per-session facts that are decided when the chart is loaded and consumed when the result is
    /// written: a session id for correlating logs/history, the hash of the chart file that was read,
    /// and the rules version that produced the score.
    /// </summary>
    public static class PlaySessionContext
    {
        /// <summary>
        /// Bump when judgement windows or scoring coefficients change.
        /// 8 = Next SEKAI 引擎：局终仍未结算的计分音符记 Miss（照常扣血）；评级按谱面自己的 S/A/B/C 阈值（与原生 ScoreLogic 一致）；自动演奏的 Auto 断连（伪 Perfect 模式除外），与原生一致。
        /// 7 = 谱面里 isSkip 的连接点（添加中间点 / 附着点）按可见中间点画出并判定、计连击，不再当隐藏点。
        /// 6 = 装饰条下的划键末端按长条尾划键判（不需按下，长条尾窗口）；中间点从过线帧改为前后 ±5 帧的区间判定；装饰条上标了 judgedOnDecoration 的点与 NextRUSH+ Guide 上无头的附着 Tick 按接触计分；摩擦划键反向划动后手指不离开，也在划动停下后按 Great 结算（原先拖到 Miss）；长条与装饰条末端的摩擦划键按划键尾机制判（不需按下、早划延迟结算），窗口仍为摩擦划键的。
        /// 5 = 旧格式谱面的长条自动连击点按上游生成：格点上有本条自己的节点也照样生成，同一时刻的点各判各的、各计一次。
        /// 4 = 抬手、尾划、擦滑的窗口随倍速缩放；画面延迟不再改变擦滑的判定；同拍候选归属与扣血缩放（11-26 之后的改动）。
        /// 3 = Great 得 85% 基分，Bad 得 20% 基分。
        /// 2 = 1,000,000 改为按音符累积摊分（满判严格等于 1,000,000）；1 = 旧的 floor(1e6/n) 取整。
        /// </summary>
        public const int RULES_VERSION = 8;

        public static string SessionId { get; private set; } = string.Empty;
        public static string ChartHash { get; private set; } = string.Empty;

        public static void Begin(string chartHash)
        {
            SessionId = Guid.NewGuid().ToString("N").Substring(0, 12);
            ChartHash = chartHash ?? string.Empty;
        }

        public static void Clear()
        {
            SessionId = string.Empty;
            ChartHash = string.Empty;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForNewRun()
        {
            Clear();
        }
    }
}
