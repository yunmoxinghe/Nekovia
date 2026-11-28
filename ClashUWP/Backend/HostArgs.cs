using System;

namespace ClashUWP.Backend
{
    /// <summary>
    /// 【后端 · 启动参数判据】这个进程是 UI，还是 <c>VpnHost</c>（vpnClient 插件宿主）。
    ///
    /// 【★ 为什么要按"值"判，而不是按"有没有这个参数"判】
    ///   实测本机 <c>app.log</c>（2026-11-07，1.0.152/1.0.154）两种进程都带
    ///   <c>-ServerName</c>：
    ///     UI 进程：  <c>-ServerName:App.AppXz00vnenkc87fg47v3xv0vq5sn5fnac7n.mca</c>
    ///     宿主进程：<c>-ServerName:VpnHost.AppX678ngvjh9atxbqysjts920mek3b0xjjm.mca</c>
    ///   区别只在<b>值的第一段</b> —— 清单里两个 <c>&lt;Application Id&gt;</c> 分别是
    ///   <c>App</c> 与 <c>VpnHost</c>。旧判据"args 里出现 -ServerName 就算宿主"因此把
    ///   UI 也认成宿主，三处一起坏：后台任务不注册、定时激活被"宿主直接 return"吞掉、
    ///   退出不写 <c>CleanExit</c>。
    ///
    /// 【★ 为什么这个类放在 Backend 且不碰 WinRT】
    ///   判据是纯字符串处理，放进离线夹具（<c>Tools/YamlShapeTest</c>）就能把
    ///   "实测的两种形态"直接钉成回归 —— 这类判据写反了不会抛异常，
    ///   只会让一整条后台链路静默消失（这次就是 app.log 里 sub-task 行数为 0）。
    ///
    /// 【★ 无参数/读不懂 ⇒ false】
    ///   安全回退成"普通 UI"。宁可少注册一个后台任务，也不能把用户的前台进程当成宿主：
    ///   后者会跳过 <c>CleanExit</c>，直接污染更新自愈的判据。
    /// </summary>
    internal static class HostArgs
    {
        /// <summary>清单里 vpnClient 宿主那条 <c>&lt;Application Id&gt;</c>。</summary>
        internal const string VpnHostApplicationId = "VpnHost";

        /// <summary>
        /// 从命令行参数判定是不是插件宿主。
        /// 兼容：<c>-ServerName:VpnHost.AppX…mca</c>、<c>/ServerName:VpnHost…</c>、
        /// 键值分成两个参数、前后引号、键名大小写不同、以及 <c>…!VpnHost</c> 形态。
        /// </summary>
        internal static bool IsVpnHost(string[]? args)
        {
            if (args == null || args.Length == 0) return false;

            for (int i = 0; i < args.Length; i++)
            {
                string token = (args[i] ?? "").Trim().Trim('"', '\'');
                int colon = token.IndexOf(':');
                string key = (colon >= 0 ? token.Substring(0, colon) : token).TrimStart('-', '/');

                if (!string.Equals(key, "ServerName", StringComparison.OrdinalIgnoreCase))
                    continue;

                string value;
                if (colon >= 0)
                {
                    value = token.Substring(colon + 1).Trim().Trim('"', '\'');
                }
                else if (i + 1 < args.Length)
                {
                    // 兼容"-ServerName"与值分成两个元素的形态。
                    value = (args[++i] ?? "").Trim().Trim('"', '\'');
                }
                else
                {
                    continue;
                }

                if (string.Equals(ApplicationIdOf(value), VpnHostApplicationId,
                        StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 从 ServerName 的值取出应用 id。
        /// 实测值：<c>VpnHost.AppX678ngvjh…mca</c>（<c>&lt;AppId&gt;.AppX&lt;包族哈希&gt;.mca</c>）；
        /// AppService 命名可能出现 <c>…!VpnHost</c>，先取 <c>!</c> 之后。
        /// 两者都归一成 <c>VpnHost</c>。
        /// </summary>
        internal static string ApplicationIdOf(string? serverNameValue)
        {
            string v = (serverNameValue ?? "").Trim().Trim('"', '\'');
            int bang = v.LastIndexOf('!');
            if (bang >= 0) v = v.Substring(bang + 1);
            int dot = v.IndexOf('.');
            return dot > 0 ? v.Substring(0, dot) : v;
        }
    }
}
