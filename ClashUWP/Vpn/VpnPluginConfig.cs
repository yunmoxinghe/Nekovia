using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace ClashUWP.Vpn
{
    /// <summary>
    /// <c>VpnPlugInProfile.CustomConfiguration</c> 的解析结果与生成器。
    ///
    /// 【官方】<c>VpnPlugInProfile.CustomConfiguration</c>：
    ///   <i>"an XML string to configure the VPN plug-in. Refer to the documentation from
    ///      the VPN plug-in for format and support."</i>
    /// → 这段 XML 的格式<b>完全由插件作者自己定义</b>，官方不介入、不校验。
    ///   ClashUWP 的 schema 由本文件一手定义：前台侧 <see cref="ToXml"/> 生成，
    ///   插件侧 <see cref="Parse"/> 解析，两边对着改。
    ///
    /// sample 的 schema（<c><pluginschema></c> 里塞 port/ipAddress/transport/loglevel/routes…）
    /// 也是它自己造的，由它那份 1704 行的 CustomConfiguration.cs 解析 —— 没有任何官方约束，
    /// 所以这里不照抄它的字段名。
    /// </summary>
    internal sealed class VpnPluginConfig
    {
        // ── 官方硬上限（★ 2026-10-28 现读，winrt-26100/28000 两条页面逐字相同）──────────
        // 本工程调的是 V2 的 StartWithTrafficFilter，但 V2 页面<b>没有 Remarks</b>：
        //   mtuSize / maxFrameSize 两段参数说明在 V1 Start 与 V2 StartWithTrafficFilter 上逐字一致，
        //   而 "The mtuSize must always be smaller than the maxFrameSize." 只在 V1 的 Remarks 里出现。
        //   ⇒ 下面每条引文都标了出处，别把 V1 的 Remarks 当成 V2 页面的原文。
        // mtuSize      : "A UINT16 value specifying the MTU size of the VPN L3 network interface.
        //                 This is also the size of the IVpnPacketBuffers in the Receive pool.
        //                 This value should be configured to be at most 1400."
        // maxFrameSize : "…specifying the max size of the frame defined by the VPN protocol
        //                 encapsulation without counting the outerTunnelTransport. This is also
        //                 the size of the IVpnPacketBuffers in the Send pool. This value should
        //                 be configured as mtuSize + [size of encapsulation headers], and
        //                 should be <=1500. If it would be greater than 1500 either mtuSize or
        //                 encapsulation header size should be reduced as the platform limits
        //                 the framesize to 1500."
        // V1 Remarks   : "The mtuSize must always be smaller than the maxFrameSize."
        // ⇒ 两件事是官方明文，不是我们的约定：① Receive 池 buffer 容量 = mtuSize、
        //   Send 池 = maxFrameSize（所以注包时 <c>packet.Length > Buffer.Capacity</c>
        //   的唯一含义是"内核回了个比 mtuSize 还长的包"，见 ClashVpnPlugin.InjectAppend）；
        //   ② 我们这层 L3 直传<b>没有封装头</b>（官方那句 mtuSize+[encapsulation headers]
        //   对本插件就是 +0），1500 只是"平台把帧长限死在 1500"那条上限，不违反任何约束。
        public const uint MtuHardLimit = 1400;
        public const uint MaxFrameHardLimit = 1500;

        /// <summary>
        /// ★【1.0.136 · 单一来源的下界】IPv6 要求的<b>最小链路 MTU</b> = 1280（RFC 8200 §5）。
        ///
        /// 【为什么这是产品约束而不是知识背景】官方内核直接用它当闸：
        ///   本仓库桥所用的 <c>github.com/metacubex/gvisor</c>（go.mod 钉
        ///   <c>v0.0.0-20260922041103-e2cbcd6e7400</c>，现读该 commit）
        ///   <c>pkg/tcpip/header/ipv6.go:105</c> 的那个常量就是它：
        ///   <c>IPv6MinimumMTU = 1280</c>（注释原文引 RFC 8200），而判定在
        ///   <c>pkg/tcpip/network/ipv6/ipv6.go:2758 calculateNetworkMTU()</c>：
        ///   <c>if linkMTU &lt; header.IPv6MinimumMTU { return 0, &amp;tcpip.ErrInvalidEndpointState{} }</c>，
        ///   而它是<b>内核往本机写每一个 v6 包</b>都要走的一行
        ///   （<c>ipv6.go:861 writePacket()</c>，其中 <c>:890</c> 调 <c>calculateNetworkMTU</c>）。
        /// ⇒ mtu 一旦被配成 &lt;1280，默认档 2 下每一个 v6 包都写不出去，
        ///   而本机协议栈与隧道都"照装"—— 那是纯黑洞，日志里只有超时。
        /// 【为什么夹到边界而不是整格回落缺省】两端各按各的边界夹：1280 以下夹到 1280
        ///   （它仍是合法值，且保住 v6 能跑），1400 以上夹到 1400（官方明文上限）；
        ///   只有<b>读不出</b>和 0 才回落缺省 1400。三种处置都出声（<see cref="FrameSizeNote"/>）。
        /// </summary>
        public const uint Ipv6MinimumLinkMtu = 1280;

        /// <summary>
        /// 本 app 每个 VPN profile 的缺省 MTU。★ 前台生成 profile、插件缺省、内核种子块
        ///   （<c>KernelConfig</c> 的 <c>mtu:</c> 行）全部引用这一格 —— 1400 在 C# 侧只出现在
        ///   <see cref="MtuHardLimit"/> 一处，其余都是它的别名或引用。
        /// 【这一批改了什么】值没改（一直是 1400），改的是<b>它出现在几个地方</b>：
        ///   从前种子块、插件静态初值、两处手写 profile XML 各抄一份字面量，
        ///   现在它们全部引用本常量（Docs/75）。
        /// </summary>
        public const uint DefaultMtu = MtuHardLimit;

        /// <summary>缺省最大帧长 = 官方上限 1500；与 <see cref="DefaultMtu"/> 成对引用。</summary>
        public const uint DefaultMaxFrame = MaxFrameHardLimit;

        /// <summary>分配给 VPN 接口的 IPv4 地址（本机这一侧）。</summary>
        public string ClientIpV4 { get; set; } = "10.7.0.2";

        /// <summary>
        /// ★【1.0.39 · G7】分配给 VPN 接口的 IPv6 地址（本机这一侧），默认 ULA
        /// <c>fd66:6:6600::2</c>（RFC 4193 的 <c>fd00::/8</c>）。
        ///
        /// 【为什么必须是 ULA】隧道内地址是链路内约定，不是"猜本机该有哪个公网 v6"；
        ///   先遣项目 docs/96 的最小修复用的就是 <c>fd00::2</c>。
        /// 【生效条件】只有 <c>settings.txt: ipv6=1/2</c> 时才会把它放进
        ///   <c>StartWithTrafficFilter</c> 的 <c>assignedClientIPv6list</c>；
        ///   档 0（默认）时这个值原样存在但<b>不下发</b>，行为与本批之前逐字一致。
        /// 【为什么不能落进 fake-ip v6 池】<c>fdfe:dcba:9876::/64</c> 是 AAAA 假地址段，
        ///   隧道自身地址与它重叠后，日志里"假 IP / 本机地址"就没法区分了。
        /// ★ 与 <see cref="ClientIpV4"/> 一样，这是 profile 携带的连接参数；
        ///   <c>settings.txt: ipv6ClientAddress</c> 可以临时覆盖（见当地读取点）。
        /// </summary>
        public string ClientIpV6 { get; set; } = "fd66:6:6600::2";

        /// <summary>VPN 接口 MTU（官方：也是 Receive 池 buffer 的容量）。
        /// ★【1.0.136】合法区间 <c>[1280, 1400]</c>，由 <see cref="ParseFrameSizes"/> 一处保证；
        ///   属性本身仍可写（为了 <see cref="ToXml"/> 的对称），但<b>唯一的生产写点是 Parse</b>
        ///   —— 前台侧只造默认对象，没有第二处赋值。</summary>
        public uint Mtu { get; set; } = DefaultMtu;

        /// <summary>最大帧长（官方：也是 Send 池 buffer 的容量）。
        /// ★【1.0.136】合法区间 <c>[Mtu+1, 1500]</c>，同一处保证 —— 官方那条
        ///   "mtuSize must always be smaller than the maxFrameSize" 从前靠 Parse 末尾的
        ///   兜底减法维持（那一步会 uint 下溢，见 <see cref="ParseFrameSizes"/>），
        ///   现在由区间的下界直接排除，末尾兜底已删。</summary>
        public uint MaxFrame { get; set; } = DefaultMaxFrame;

        /// <summary>
        /// ★【1.0.136 · 出声通道】本次解析有没有把 mtu/maxFrame 夹过或回落过，原文在这里。
        ///
        /// 【为什么要出声】1.0.132/1.0.133 那条"越界回落必须出声"的纪律（Docs/71/72）
        ///   第一次用到 profile 数值上：静默回落的代价是"用户/我们以为配了 9000，
        ///   实际跑 1400"，而这条只能从日志看出来 —— 界面与快照都不显示 MTU。
        /// 【消费点】<c>ClashVpnPlugin</c> 的 <c>ClashUWP: mtu=…</c> 诊断行与会话快照
        ///   <c>FrameSizeNote=</c> 一行；空串 = 一个字节都没动。
        /// 【为什么不进 <see cref="ToXml"/>】它是解析结果的注记，不是连接参数；写回 profile
        ///   会让"下一轮 Parse 看到的输入"带上上一轮的诊断，那是个回声。
        /// </summary>
        public string FrameSizeNote { get; set; } = "";

        /// <summary>
        /// 要推给 VPN 接口的 DNS 服务器。
        ///
        /// ★ 类型必须是 <see cref="IList{T}"/> 而不是 <c>List&lt;T&gt;</c>：
        ///   本工程是 CsWinRT 组件，所有 public 类型都会被投影进 winmd，
        ///   而 <c>List&lt;T&gt;</c> 不是合法的 WinRT 类型，会报
///   <c>CsWinRT1006: The member 'DnsServers' has the type
    ///   'System.Collections.Generic.List`1' ... not a valid Windows Runtime type</c>。
        ///   IList&lt;T&gt; 会被投影成 <c>Windows.Foundation.Collections.IVector&lt;T&gt;</c>。
        /// ★ 默认值对齐安卓版（ClashMetaForAndroid 的 mihomo <c>config/defaults.go</c>
        ///   + <c>VpnService.Builder.addDnsServer</c>）：国内 DNS <c>223.5.5.5</c> /
        ///   <c>119.29.29.29</c>，不是 1.1.1.1 / 8.8.8.8。
        ///   原默认在国内网络直连不通，隧道内一旦 DNS 出问题就是纯黑洞；
        ///   这两个地址既能被 <c>tun.dns-hijack: [any:53]</c> 正常应答，也符合
        ///   「本机在国内」的基线（见 memory: Local network baseline）。
        /// </summary>
        public IList<string> DnsServers { get; } = new List<string> { "223.5.5.5", "119.29.29.29" };

        /// <summary>走 VPN 的路由（CIDR）。空 = 全走（默认路由）。</summary>
        public IList<string> IncludeRoutes { get; } = new List<string> { "0.0.0.0/0" };

        /// <summary>不走 VPN 的路由（CIDR），用于保留局域网直连。</summary>
        public IList<string> ExcludeRoutes { get; } = new List<string>
        {
            "192.168.0.0/16",
            "10.0.0.0/8",
            "172.16.0.0/12",
        };

        /// <summary>
        /// ★【1.0.62 · 每条订阅一个系统 profile】订阅 id。
        ///
        /// 空串 = 基础 profile（<c>ClashUWP</c>，插件按旧逻辑读 <c>config.yaml</c> 那一份生效副本）；
        /// 非空 = 该订阅对应的系统 VPN profile（<c>ClashUWP-{id}</c>），插件改读
        /// <c>subscriptions/{id}.yaml</c> 这一份<b>该订阅专属</b>的正文，
        /// 从而让 Windows 快速设置 VPN 面板里点哪个 profile 就连哪个订阅。
        ///
        /// 这个值由前台写进 <c>VpnPlugInProfile.CustomConfiguration</c> 的 XML，
        /// 插件在 <c>Connect</c> 里通过 <c>VpnChannel.Configuration.CustomField</c> 读回
        /// （名字不对称：写叫 CustomConfiguration、读叫 CustomField，见 ClashVpnPlugin 步 3 注释）。
        /// </summary>
        public string SubId { get; set; } = "";

        /// <summary>
        /// ★【1.0.81 · 通知优化】订阅显示名（从机场响应头解析出来的友好名称）。
        ///
        /// 用于在状态通知中显示"星链机场"而不是 "RyjBM4AAk7gx" 这种 ID。
        /// 空串时回退到 <see cref="SubId"/>。
        /// </summary>
        public string SubDisplayName { get; set; } = "";

        /// <summary>
        /// ★【快速面板改造】这段 CustomConfiguration 是不是<b>我们 schema</b> 的 XML（root 元素是 <c>clash</c>）。
        ///
        /// 【为什么要它】订阅 profile 的名字从这一版起<b>不再带 <c>ClashUWP · </c> 前缀</b>
        ///   （快速设置里直接显示订阅名），于是"按名字族认领"对它失效 —— 换签名证书
        ///   （＝换包家族哈希）之后，旧家族建的订阅 profile 既不同家族、也不同名字，
        ///   再没有第三条判据它们就是永久幽灵。CustomConfiguration 的 root <c>clash</c>
        ///   是我们自己造的元素名（见 <see cref="ToXml"/>），别人家的 VPN 插件不会写它。
        /// 【为什么不能拿 <see cref="Parse"/> 凑合】Parse 对<b>任何</b>合法 XML 都返回
        ///   默认值不抛（那是给插件侧兜底的契约），判不出"是不是我们的 schema"。
        /// 【纪律】只用于"认领/看见"（IsOurs、prune），不用于"取对象来连"——
        ///   连接永远先同家族，这条判据与 <c>GracefulTeardown.IsOurName</c> 同级兜底。
        /// </summary>
        internal static bool IsOurSchema(string? customConfiguration)
        {
            if (string.IsNullOrWhiteSpace(customConfiguration))
                return false;
            try
            {
                return XElement.Parse(customConfiguration).Name.LocalName == "clash";
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 解析前台下发的 CustomConfiguration。解析不出来就退回默认值，不抛 ——
        /// 插件侧抛异常会让 <c>Connect</c> 直接失败，用户只看到"连不上"。
        /// </summary>
        public static VpnPluginConfig Parse(string? customConfiguration)
        {
            var config = new VpnPluginConfig();
            if (string.IsNullOrWhiteSpace(customConfiguration))
                return config;

            XElement root;
            try
            {
                root = XElement.Parse(customConfiguration);
            }
            catch (Exception)
            {
                return config;
            }

            config.ClientIpV4 = Element(root, "clientIpV4") ?? config.ClientIpV4;

            // ★【1.0.39 · G7】<clientIpV6>：非法值回落默认，不抛。
            //   写错一个字符的代价必须是"这一档没按预期生效"，不能是 Connect 抛在平台回调里。
            string? rawV6 = Element(root, "clientIpV6");
            if (rawV6 != null && IsIpv6Literal(rawV6))
                config.ClientIpV6 = rawV6;

            // ★【1.0.136 · 单一来源】mtu / maxFrame 的"读不出、为 0、越界、两格配反"四种形态
            //   全部交给 ParseFrameSizes 一处处置（含出声）。这里只负责把元素原文取出来。
            (config.Mtu, config.MaxFrame, config.FrameSizeNote) =
                ParseFrameSizes(Element(root, "mtu"), Element(root, "maxFrame"));

var dns = Elements(root, "dns");
            if (dns.Count > 0)
            {
                config.DnsServers.Clear();
                // IList<string> 上没有 AddRange，只能逐个加。
                foreach (string d in dns) config.DnsServers.Add(d);
            }

            var routes = Elements(root, "route");
            if (routes.Count > 0)
            {
                config.IncludeRoutes.Clear();
                foreach (string r in routes) config.IncludeRoutes.Add(r);
            }

            var excludes = Elements(root, "excludeRoute");
            if (excludes.Count > 0)
            {
                config.ExcludeRoutes.Clear();
                foreach (string e in excludes) config.ExcludeRoutes.Add(e);
            }

            // ★【1.0.62】<subId>：订阅 id。只保留安全字符（[A-Za-z0-9._-]），
            //   插件会用它拼 subscriptions/{subId}.yaml 的路径，必须挡掉路径穿越。
            //   （值由我们自己生成的 CustomConfiguration 下发，本就是可信来源；
            //     这里再做一层消毒是纵深防御，避免畸形 XML 把插件引到意外文件。）
            string? rawSub = Element(root, "subId");
            if (!string.IsNullOrWhiteSpace(rawSub))
            {
                var sb2 = new StringBuilder();
                foreach (char c in rawSub)
                    if (char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-')
                        sb2.Append(c);
                config.SubId = sb2.ToString();
            }

            // ★【1.0.81】<subDisplayName>：订阅显示名。用于通知等 UI 展示，
            //   允许中文/emoji 等 Unicode 字符，不做字符过滤。
            string? rawName = Element(root, "subDisplayName");
            if (!string.IsNullOrWhiteSpace(rawName))
                config.SubDisplayName = rawName;

            // ★【1.0.136】这里原来有一条末尾兜底
            //   （<c>if (config.Mtu >= config.MaxFrame) config.Mtu = config.MaxFrame - 1;</c>），已删：
            //   "两格配反"现在是 <see cref="ParseFrameSizes"/> 的 maxFrame 下界（mtu+1），
            //   留着一个减法兜底就是同一个决定的第二处实现 —— 而它自己还是个 bug（见那里的①）。
            return config;
        }

        /// <summary>
        /// ★【1.0.136 · MTU 的单一来源】把 <c>&lt;mtu&gt;</c> / <c>&lt;maxFrame&gt;</c> 两段原文
        ///   折成一对<b>必定合法</b>的值，外加一句出声（没有动过 = 空串）。
        ///
        /// 【为什么收成一处】这四件事从前散在三个地方（两个 <c>Math.Min</c> + Parse 末尾一条减法），
        ///   每一处单独看都对，合起来留了两个洞：
        ///   ① <b>uint 下溢</b>：<c>&lt;maxFrame&gt;0&lt;/maxFrame&gt;</c> → <c>Math.Min(0,1500)=0</c>，
        ///      于是末尾那条兜底算出 <c>Mtu = 0 - 1 = 4294967295</c> 送进
        ///      <c>VpnChannel.Start(mtuSize)</c> —— 官方明文 "at most 1400" 的那一格，
        ///      而平台拿到的是 uint 的最大值。
        ///   ② <b>没有下界</b>：<c>&lt;mtu&gt;100&lt;/mtu&gt;</c> 原样生效，默认档 2 下
        ///      官方内核的 <c>calculateNetworkMTU</c> 对每一个 v6 出包返回
        ///      <c>ErrInvalidEndpointState</c>（引用见 <see cref="Ipv6MinimumLinkMtu"/>）
        ///      ⇒ v6 全灭而隧道照装。
        ///
        /// 【处置表（逐格都出声，除"没写"以外）】
        ///   · 元素缺失 ⇒ 缺省（<see cref="DefaultMtu"/> / <see cref="DefaultMaxFrame"/>），不出声；
        ///   · 读不出（非十进制无符号、含正负号/空格/科学计数）⇒ 缺省 + 出声；
        ///   · 值为 0 ⇒ 缺省 + 出声（与桥侧 Go 的 <c>mtu == 0</c> 同口径："0 = 没指定"）；
        ///   · mtu 越界 ⇒ 夹到 <c>[Ipv6MinimumLinkMtu, MtuHardLimit]</c> + 出声；
        ///   · maxFrame 越界或配反 ⇒ 夹到 <c>[mtu+1, MaxFrameHardLimit]</c> + 出声。
        /// 【为什么 mtu+1 不会溢出】mtu 已先夹到 ≤1400，1400+1 ≤ 1500 = 上界，
        ///   区间恒非空 ⇒ "mtu &lt; maxFrame" 这条官方约束由构造成立，不再需要减法兜底。
        /// </summary>
        internal static (uint Mtu, uint MaxFrame, string Note) ParseFrameSizes(string? rawMtu, string? rawMaxFrame)
        {
            var notes = new List<string>();
            uint mtu = ReadSize(rawMtu, DefaultMtu, Ipv6MinimumLinkMtu, MtuHardLimit, "mtu", notes);
            // maxFrame 的下界跟着 mtu 走 —— 官方那句 "must always be smaller than the maxFrameSize"
            //   在这一格里实现，而不是在调用方再减一次。
            uint maxFrame = ReadSize(rawMaxFrame, DefaultMaxFrame, mtu + 1, MaxFrameHardLimit, "maxFrame", notes);
            return (mtu, maxFrame, string.Join("；", notes));
        }

        /// <summary>
        /// <see cref="ParseFrameSizes"/> 的一格：缺省 / 出声 / 夹界的唯一实现。
        /// 参数名与 XML 元素名一致（<c>mtu</c> / <c>maxFrame</c>），出声的话术里就是它自己。
        /// </summary>
        private static uint ReadSize(string? raw, uint fallback, uint low, uint high,
                                     string elementName, List<string> notes)
        {
            if (raw is null)
                return fallback;                    // 没写 = 用缺省，这不是异常，不出声。

            if (!uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out uint value)
                || value == 0)
            {
                notes.Add($"{elementName}={raw} 读不出或为 0，按缺省 {fallback}");
                return fallback;
            }

            if (value < low)
            {
                notes.Add($"{elementName}={value} 低于下界 {low}，夹到 {low}");
                return low;
            }

            if (value > high)
            {
                notes.Add($"{elementName}={value} 高于上界 {high}，夹到 {high}");
                return high;
            }

            return value;
        }

        /// <summary>生成下发给插件的那段自定义 XML（前台侧用）。</summary>
        public string ToXml()
        {
            var sb = new StringBuilder();
            sb.Append("<clash>");
            sb.Append(CultureInfo.InvariantCulture, $"<clientIpV4>{ClientIpV4}</clientIpV4>");
            // ★【1.0.39 · G7】v6 地址随 profile 走；插件只在 ipv6=1/2 时才下发它。
            sb.Append(CultureInfo.InvariantCulture, $"<clientIpV6>{ClientIpV6}</clientIpV6>");
            sb.Append(CultureInfo.InvariantCulture, $"<mtu>{Mtu}</mtu>");
            sb.Append(CultureInfo.InvariantCulture, $"<maxFrame>{MaxFrame}</maxFrame>");
            foreach (string dns in DnsServers) sb.Append($"<dns>{dns}</dns>");
            foreach (string route in IncludeRoutes) sb.Append($"<route>{route}</route>");
            foreach (string route in ExcludeRoutes) sb.Append($"<excludeRoute>{route}</excludeRoute>");
            if (SubId.Length > 0)
                sb.Append($"<subId>{SubId}</subId>");
            // ★【1.0.81】订阅显示名：用于通知等 UI 展示
            if (SubDisplayName.Length > 0)
                sb.Append($"<subDisplayName>{SubDisplayName}</subDisplayName>");
            sb.Append("</clash>");
            return sb.ToString();
        }

        /// <summary>
        /// 严格 IPv6 字面量：必须是 <see cref="System.Net.Sockets.AddressFamily.InterNetworkV6"/>，
        /// 且不带 <c>%zone</c>（带作用域的地址不能直接做 <c>HostName</c> 的稳定身份）。
        /// 不用"含冒号"这种形状判断 —— <c>a:b</c> 也会过。
        /// </summary>
        internal static bool IsIpv6Literal(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.IndexOf(':') < 0 ||
                value.IndexOf('%') >= 0)
                return false;
            return System.Net.IPAddress.TryParse(value, out System.Net.IPAddress? ip) &&
                   ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 &&
                   !ip.IsIPv4MappedToIPv6;
        }

        private static string? Element(XElement root, string name) =>
            root.Elements(name).FirstOrDefault()?.Value.Trim() is { Length: > 0 } v ? v : null;

        private static List<string> Elements(XElement root, string name) =>
            root.Elements(name)
                .Select(x => x.Value.Trim())
                .Where(x => x.Length > 0)
                .ToList();
    }
}
