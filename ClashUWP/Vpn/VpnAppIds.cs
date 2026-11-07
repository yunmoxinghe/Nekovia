using Windows.Networking.Vpn;

namespace ClashUWP.Vpn
{
    /// <summary>
    /// 【共享层 · 平台对象映射】<see cref="VpnFilterSpec"/> 认出来的<b>名字</b> → 平台枚举。
    ///
    /// 【为什么单独一份】两个调用方都要它：插件侧的 <c>VpnTrafficFilter</c> 装配
    /// （<c>BuildSelfSplitFilter</c>）与预配侧的 <c>VpnPlugInProfile.AppTriggers</c>
    /// （<c>VpnProfileSetup</c>）。名字的<b>合法性判断</b>只在 <see cref="VpnFilterSpec"/> 里做一次，
    /// 这里只做 switch —— 两边各抄一份映射，改一处必然漏一处。
    ///
    /// 【不在离线夹具里】本类碰 <c>VpnAppId</c>/<c>VpnIPProtocol</c>（WinRT），
    /// 所以夹具只测 <see cref="VpnFilterSpec"/> 交出来的结构，不测这几个 switch；
    /// 那几个值由元数据钉住（见下面两处注释里的数值）。
    /// </summary>
    internal static class VpnAppIds
    {
        /// <summary>文本 kind → 平台枚举。kind 只可能是 pfn/path/fqbn（<see cref="VpnFilterSpec"/> 已过滤）。</summary>
        internal static VpnAppId FromSpec(VpnFilterSpec.App app) => app.Kind switch
        {
            "path" => new VpnAppId(VpnAppIdType.FilePath, app.Value),
            "fqbn" => new VpnAppId(VpnAppIdType.FullyQualifiedBinaryName, app.Value),
            // pfn（以及任何理论上到不了的其它值）都按包家族名走 ——
            // 留这一支是为了让"新增 kind 忘了映射"退成<b>旧行为</b>而不是抛异常拆连接。
            _ => new VpnAppId(VpnAppIdType.PackageFamilyName, app.Value)
        };

        /// <summary>协议名 → 平台枚举（值取自 26100 元数据：None=0/Icmp=1/Igmp=2/Tcp=6/Udp=17/Ipv6Icmp=58/Pgm=113）。</summary>
        internal static VpnIPProtocol ToProtocol(string name) => name switch
        {
            "tcp" => VpnIPProtocol.Tcp,
            "udp" => VpnIPProtocol.Udp,
            "icmp" => VpnIPProtocol.Icmp,
            "ipv6icmp" => VpnIPProtocol.Ipv6Icmp,
            "igmp" => VpnIPProtocol.Igmp,
            "pgm" => VpnIPProtocol.Pgm,
            _ => VpnIPProtocol.None
        };
    }
}
