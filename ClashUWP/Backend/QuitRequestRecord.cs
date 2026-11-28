using System;
using System.Globalization;

namespace ClashUWP.Backend
{
    /// <summary>「为安装更新退出宿主」这条一次性请求的判读结果。</summary>
    internal enum QuitRequestVerdict
    {
        /// <summary>没有请求（文件不存在、为空、角色不对、或读不出请求者）。</summary>
        None = 0,

        /// <summary>请求已过期（或时间戳读不出来 / 来自未来）—— 不许据此退出。</summary>
        Expired,

        /// <summary>请求就是本进程写的（单入口形态：UI 与插件同进程）—— 不许据此退出。</summary>
        Self,

        /// <summary>新鲜且来自别的进程 ⇒ 本进程在会话收尾后应当主动退出。</summary>
        Requested,
    }

    /// <summary>
    /// 【退出请求 · 纯数据层】<c>quit-request.txt</c>（无 I/O、无 WinRT，可直接进离线夹具）。
    ///
    /// 【为什么需要这么个东西】"断开并完全退出"原先只能等<b>平台</b>把宿主收走，而平台在
    ///   会话结束时只把它<b>挂起</b>：官方口径是「挂起可以持续数小时到数天」「应用不会收到任何
    ///   被终止的通知」「用户关闭后不显式终止」。于是 <c>QuitForUpdate</c> ③ 段用
    ///   <c>OpenProcess</c> 等 pid 消失，等到的永远是 <c>Alive</c>
    ///   —— 挂起的进程照样能打开（取证与逐字原文见 <c>Docs/91</c> §一~§四）。
    ///   唯一能让宿主真的消失的原语是应用自己调 <c>Exit</c>，所以这条路必须<b>宿主自己退</b>，
    ///   而"要退了"这个决定是 UI 做的 ⇒ 需要一个跨进程的握手。
    ///
    /// 【★ 为什么是文件而不是 AppService/事件】本品的 UI 与宿主之间没有任何双向通道
    ///   （插件宿主是被 VPN 平台拉起的，不接我们的 AppService 连接）。
    ///   仓里既有的跨进程约定就是 LocalState 根下的单行键值小文件，按<b>写入者角色</b>分文件
    ///   （见 <see cref="SessionLiveRecord"/> 的由来：同一文件被两个进程写会把 pid 的语义搞混）。
    ///   这里只有 UI 写、宿主读，所以角色必须落进文件里，读侧只认 <c>Role=UI</c>。
    ///
    /// 【★ 为什么必须带 TTL 与请求者 pid】这两条是"误杀"与"漏放"之间唯一的界线：
    ///   · 没有 TTL ⇒ 这条请求活到下一次会话，宿主在用户完全没预期的时刻自我消失；
    ///   · 没有 pid ⇒ 单入口形态下写请求的 UI 就是宿主，等于让它在断开中途自杀
    ///     （②③ 还没判完，用户只看到界面凭空没了）。
    ///   两个都缺时一律不退出：漏放的代价是"再点一次"，误杀的代价说不清。
    /// </summary>
    internal static class QuitRequestRecord
    {
        /// <summary>请求文件名（LocalState 根）。</summary>
        internal const string File = "quit-request.txt";

        /// <summary>只有带界面的那个进程能立这条请求；读侧只认这个值。</summary>
        internal const string RequesterRole = "UI";

        /// <summary>
        /// 有效期（秒）。下界要盖住「UI 发起断开 → 平台回调插件 <c>Disconnect</c>」这一段：
        ///   <c>GracefulTeardown.WaitSeconds=20</c> 是等收尾的上限，再加平台调度余量；
        /// 上界要小到"用户这次放弃退出之后，下一段会话不会被上一条请求误杀"。
        /// </summary>
        internal const int TtlSeconds = 90;

        /// <summary>序列化成单行键值文本（与 <see cref="SessionLiveRecord.Format"/> 同一形状）。</summary>
        internal static string Format(int requesterPid, DateTime time, string version) =>
            $"Role={RequesterRole}\r\n" +
            $"Time={time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)}\r\n" +
            $"Version={version}\r\n" +
            $"Pid={requesterPid}\r\n";

        /// <summary>
        /// 判读一份请求文本。<paramref name="now"/> 由调用方传进来，是为了让夹具能把
        /// "过期"这条钉死 —— 判据本身只有一个减法，机时不该参与回归。
        /// 顺序固定：认角色 → 认请求者 → 认自己 → 认时效；任何一条不成立都回"不退出"。
        /// </summary>
        internal static QuitRequestVerdict Evaluate(string? text, int selfPid, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(text)) return QuitRequestVerdict.None;

            if (!string.Equals(SessionLiveRecord.Field(text, "Role"), RequesterRole,
                    StringComparison.OrdinalIgnoreCase))
                return QuitRequestVerdict.None;

            if (!int.TryParse(SessionLiveRecord.Field(text, "Pid"),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out int requester) ||
                requester <= 0)
                return QuitRequestVerdict.None;

            // 自己写的：单入口形态下插件宿主与 UI 同进程（HostArgs 判不出宿主，
            // 但这一条判据与清单形状无关，两种形状都成立）。
            if (requester == selfPid) return QuitRequestVerdict.Self;

            // 时间戳读不出来按过期处理：与其凭一份不知道多旧的请求杀进程，不如什么都不做。
            if (!DateTime.TryParse(SessionLiveRecord.Field(text, "Time"), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime time))
                return QuitRequestVerdict.Expired;

            double ageSeconds = (now - time).TotalSeconds;
            if (ageSeconds < 0 || ageSeconds > TtlSeconds) return QuitRequestVerdict.Expired;

            return QuitRequestVerdict.Requested;
        }
    }
}
