using System;

using ClashUWP.Backend.Mihomo;

namespace ClashUWP.Backend
{
    /// <summary>
    /// 【后端 · 会话边沿与回填退避判据】纯函数，不碰 WinRT、不做 IO。
    ///
    /// ★【1.0.156 · P3/P4】这一份是从 <c>MainComponent</c> 的 3 秒轮询里抽出来的两条判据，
    ///   抽出来<b>只为可离线断言</b>（装机上它们的样子恰好都是"每 2 秒一声"的噪音）：
    ///   · <b>P3</b>：平台状态<b>读不出</b>（<see cref="StatusChannel.ConnectionPhase.Unknown"/>）
    ///     不是"隧道断了"——不许产生边沿（不清空生效订阅、不打"系统侧已断开"、
    ///     不额外跑一轮枚举与对账）。
    ///   · <b>P4</b>：回填（adopt）失败从"电平"改成"边沿 + 退避"：同一条
    ///     <c>connectedSub</c> 失败后不再每 2 秒重试/刷 Warn，而是按 2/5/10/30 分钟退避；
    ///     <c>connectedSub</c> 一变（真边沿）立刻重新尝试。
    ///
    /// ★ 判据的输入刻意全部是<b>值</b>（阶段、两个 id、开关、时刻），没有 Player/Storage 依赖，
    ///   <c>Tools/YamlShapeTest</c> 可以直接钉住"读不出不产生边沿""退避档不会更激进"。
    /// </summary>
    internal static class PollEdgePolicy
    {
        /// <summary>
        /// 这一轮的平台读数可不可信。<c>Unknown</c> = 读失败或认不出的 token
        /// （见 <see cref="StatusChannel.ReadPlatform"/> 的 <c>StatusUnreadable</c> 一档）。
        /// </summary>
        internal static bool PlatformReadable(StatusChannel.ConnectionPhase phase)
            => phase != StatusChannel.ConnectionPhase.Unknown;

        /// <summary>
        /// 会话边沿：<b>可读</b>且 subId 真的变了才算。读不出时一律 false ——
        /// 这一句就是"Unreadable 不产生边沿"的唯一实现（口径与 <see cref="SubscriptionManager.IdEquals"/> 一致）。
        /// </summary>
        internal static bool IsSessionEdge(
            StatusChannel.ConnectionPhase phase, string previousSub, string currentSub)
        {
            if (!PlatformReadable(phase)) return false;
            return !string.Equals(previousSub, currentSub, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 这一轮该不该尝试回填。返回 false 的每一档都必须<b>什么都不做</b>
        /// （旧实现只判了"有 connectedSub / 不在切换 / 与生效不同"三档，于是失败后每 2 秒重来一遍）。
        /// </summary>
        internal static bool AdoptDue(
            StatusChannel.ConnectionPhase phase,
            string connectedSub,
            string activeSubId,
            bool switchInProgress,
            string attemptedFor,
            long nowMonoMs,
            long retryAtMonoMs)
        {
            if (!PlatformReadable(phase)) return false;       // 读不出：连"要不要回填"都不知道
            if (switchInProgress) return false;               // 切换窗口：让路（会撤销用户刚点的切换）
            if (connectedSub.Length == 0) return false;       // 没有隧道连着任何订阅
            if (string.Equals(connectedSub, activeSubId, StringComparison.OrdinalIgnoreCase))
                return false;                                 // 已经一致，无需回填
            // 同一条 connectedSub 已经试过且还在退避窗口里 ⇒ 不试（这就是"电平改边沿"的那一半）。
            if (string.Equals(connectedSub, attemptedFor, StringComparison.OrdinalIgnoreCase))
                return nowMonoMs >= retryAtMonoMs;
            // 新出现的 connectedSub（真边沿）⇒ 立刻试。
            return true;
        }

        /// <summary>
        /// 回填失败后的下次允许时刻之间的间隔：2 / 5 / 10 / 30 分钟，封顶 30 分钟。
        /// ★ 单调递增的判据由夹具钉住（"退避不许比上一档更激进"）。
        /// </summary>
        internal static long AdoptRetryDelayMs(int failStreak)
        {
            // failStreak 从 1 起（第一次失败）。
            switch (failStreak)
            {
                case <= 1: return 2 * 60 * 1000L;
                case 2: return 5 * 60 * 1000L;
                case 3: return 10 * 60 * 1000L;
                default: return 30 * 60 * 1000L;
            }
        }
    }
}
