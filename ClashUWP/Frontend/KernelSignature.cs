using System.Text;

using ClashUWP.Backend.Mihomo;

namespace ClashUWP.Frontend
{
    /// <summary>
    /// ★【1.0.141 · 状态通道】内核快照的"结构槽"签名 —— <b>刻意排除累计流量</b>。
    ///
    /// 【为什么需要】<see cref="KernelView.Snapshot"/> 里 <c>Totals</c> 每秒都在变，
    ///   把它算进「快照变了」等于每拍都进一次 setState ⇒ 整页重渲染（界面会闪）。
    ///   真正需要"整页知道"的变化只有：可达性/错误/模式/日志级别/网卡、组与组的选择、
    ///   连接与提供方的<b>条目内容</b>、数据来源与新鲜度。速率/累计走独立的 traffic 槽。
    ///
    /// 【为什么连接要算进来】连接页的列表长度变化必须能看见；代价是活跃浏览时
    ///   会随新连接重渲染 —— 这比"列表永远停在上一次"可接受（旧实现每 3 秒无条件重渲染，
    ///   本来就是同样的频率）。
    ///
    /// ★【1.0.157 · P3】从"只比条数"扩到"比每条连接的身份"：条数不变、内容替换时
    ///   （关一条开一条，或稳态下载时目标/链路变了）原来的签名不变 ⇒ <c>_setSnap</c> 不跑，
    ///   Home 的连接列表会长期停在旧行上，点"断开"还会打到已关闭的 id（内核 404）。
    ///   只补 <c>Id/Network/Target/Chain</c>，<b>不补字节数</b> —— 字节每拍都变，
    ///   放进来等于回到"每拍整页重渲染"，而流量速率本来就有独立的 traffic 槽。
    ///
    /// ★ 本类单成一份 WinRT-free 文件，供 <c>Tools/YamlShapeTest</c> 逐字 link 离线钉签名行为。
    /// </summary>
    internal static class KernelSignature
    {
        internal static string Build(KernelView.Snapshot s)
        {
            var sb = new StringBuilder(128);
            sb.Append(s.Ok ? '1' : '0')
              .Append('|').Append(s.Error)
              .Append('|').Append(s.Mode)
              .Append('|').Append(s.LogLevel)
              .Append('|').Append(s.InterfaceName)
              .Append('|').Append(s.FromConfigFile ? '1' : '0')
              .Append('|').Append(s.QueryTimedOut ? '1' : '0')
              // ★【1.0.156】字段级可用性也进签名：否则"/proxies 从答到不答"（组表由新变旧）
              //   不会触发重渲染，代理页那句横幅要等到下一次条目变化才出现。
              .Append('|').Append(s.GroupsValid ? '1' : '0')
              .Append('|').Append(s.TrafficValid ? '1' : '0')
              .Append('|').Append(s.Quality)
              .Append('|').Append(s.Connections.Count)
              .Append('|').Append(s.Providers.Count);

            // ★【1.0.157 · P3】连接身份进签名（条数不变但内容变时必须能看见）。
            foreach (KernelView.Conn c in s.Connections)
                sb.Append('|').Append(c.Id).Append(',').Append(c.Network)
                  .Append(',').Append(c.Target).Append(',').Append(c.Chain);

            foreach (KernelView.Group g in s.Groups)
            {
                sb.Append('|').Append(g.Name).Append('=').Append(g.Now);
                // 延迟测试的结果要能刷新到代理页：只比组名/选中项会把"测完还是旧数字"
                // 变成永久状态（旧实现每 3 秒无条件重渲染，本来不存在这个坑）。
                foreach (KernelView.Member m in g.Members)
                    sb.Append(';').Append(m.Name).Append(':').Append(m.DelayMs);
            }
            return sb.ToString();
        }
    }
}
