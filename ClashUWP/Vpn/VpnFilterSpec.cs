using System;
using System.Collections.Generic;
using System.Globalization;

namespace ClashUWP.Vpn
{
    /// <summary>
    /// 【共享层 · 无状态纯函数】traffic filter 清单的<b>唯一一份</b>文本判据：
    /// 把 <c>settings.txt</c> 里那几格字符串算成"该往平台装哪几条 filter、每条什么形状"。
    ///
    /// ══ 为什么单独一个类 ══
    ///   Docs/76 §三.3/§三.4/§三.5 那三格（<c>VpnAppIdType.FilePath</c>/
    ///   <c>FullyQualifiedBinaryName</c>、<c>VpnTrafficFilter</c> 其余六位、
    ///   <c>VpnRoutingPolicyType.ForceAllTrafficOverVpn</c>）的落点都在同一个对象上
    ///   （<c>VpnTrafficFilter</c>），而那个对象是平台类型 ⇒ 离线拿不到、也没法断言。
    ///   本仓对"平台对象里的判断"的处置一直是同一句话（<see cref="RouteInclusion"/>、
    ///   <see cref="ConfigAuthority"/>）：<b>把判断搬成纯函数，平台对象只做装配</b>。
    ///
    /// ══ 三条不是风格、是血的判据 ══
    ///   ① <b>本包绝不允许 <c>ForceAllTrafficOverVpn</c></b>。
    ///     run 13/15/16/17 那条进程内自环（承载 mihomo 的进程被自己下发的
    ///     <c>0.0.0.0/0</c> 抓回隧道）在设计上只剩"本包 SplitRouting"这一道候选出口
    ///     —— 但 19-1/19-2 没买到（未匹配应用被 deny、回程被挡），且官方对
    ///     <c>SplitRouting</c> 与路由表的先后无明文（见 Docs/78 §4.4）；手滑写成
    ///     <c>pfn:&lt;本包&gt;:force</c> 得到的不是"更强分流"而是<b>连不上</b>，
    ///     这半条是确定的（强制进隧道必然自环）。
    ///     ⇒ 这一条在本类里<b>降级并出声</b>（见 <see cref="Result.Dropped"/>），
    ///       不是注释提醒。
    ///   ② <b>认不出的值一律不装</b>。filter 装错的方向是"整机旁路"或"节点宿主不可达"，
    ///     两种都比"这一条没生效"贵得多 ⇒ 半认出的条目（kind 对但值空、端口区间反了、
    ///     地址段不合法）整条丢弃 + 记原因，沿用 Docs/72 那条"读侧必须出声"。
    ///   ③ <b>默认值与合法形状只有这一处定义</b>。
    ///     键名与缺省住在 <see cref="LocalSettings"/>，本类只管"值怎么读成结构"，
    ///     与 <see cref="SettingsParse"/> 的分工同一口径。
    ///
    /// ══ 文本格式 ══
    ///   <c>filterApps=kind:value[:policy],kind:value[:policy]</c>
    ///     · kind：<c>pfn</c>（包家族名，= <c>VpnAppIdType.PackageFamilyName</c>）/
    ///       <c>path</c>（<c>FilePath</c>）/ <c>fqbn</c>（<c>FullyQualifiedBinaryName</c>）。
    ///       大小写不敏感。
    ///     · value：冒号后面的<b>全部</b>剩余文本（Windows 路径自带冒号，
    ///       <c>path:C:\Games\a.exe</c> 不能被 <c>Split(':')</c> 切两半）。
    ///     · policy：尾缀 <c>:force</c> = <c>ForceAllTrafficOverVpn</c>，
    ///       <c>:split</c> 或不写 = <c>SplitRouting</c>（条文语义见
    ///       <see cref="LocalSettings.SelfSplitTunnel"/> 的注释）。
    ///     · 分隔符：条目之间 <c>,</c> 或换行都收（手改文件时竖着写更常见）。
    ///   <c>filterProtocol=none|tcp|udp|icmp|ipv6icmp|igmp|pgm</c>（逗号分隔的<b>列表</b>，
    ///   缺省见 <see cref="LocalSettings.DefaultFilterProtocol"/>）。
    ///   ★【1.0.139 · Docs/80 §2.10】为什么从标量改成列表：平台一条 filter 只能挂
    ///     <b>一个</b> IP 协议，而官方枚举 <c>VpnIPProtocol</c> 里<b>没有 "Any" 这一档</b>
    ///     （现读 windows-rs <c>metadata/winrt/Windows.Networking.Vpn.rdl:838-846</c>：
    ///     <c>None=0, Icmp=1, Igmp=2, Tcp=6, Udp=17, Ipv6Icmp=58, Pgm=113</c>），条文对
    ///     <c>Protocol</c> 的措辞是"the IP protocol <b>that is allowed</b>"而不是"不限"。
    ///     ⇒ 想同时覆盖 TCP 与 UDP 只有"每个协议各一条 filter"这一种形状；缺省 <c>None</c>
    ///       那一档按同拓扑第三方实测<b>永不匹配</b>（Sallyport <c>spikes/VpnPlugin/Plugin/SpikePlugin.cs:68-76</c>
    ///       + <c>docs/DECISIONS.md</c> D12）。所以本类交出去的是 <see cref="Result.Filters"/>
    ///       —— <b>已经摊平成"一条 filter 一行"</b>的清单，装配侧不再自己决定摊几条。
    ///   <c>filterRemoteAddresses</c> / <c>filterLocalAddresses</c>：CIDR 或裸地址（裸地址按
    ///     该族的全长前缀补齐 —— <c>/32</c>、<c>/128</c>），逗号分隔。
    ///   <c>filterRemotePorts</c> / <c>filterLocalPorts</c>：<c>80</c> 或 <c>80-443</c>，逗号分隔。
    ///   <c>filterAppClaims</c>：<c>;</c> 分隔的 claim 串（条文原文
    ///     <i>"a security descriptor specifying the set of checks of claims a process must have"</i>，
    ///     形态是字符串而不是列表对象 ⇒ 用 <c>;</c> 切，避开 SDDL 里的逗号）。
    ///   ★ 四个 <c>*Ranges</c> 与 <c>AppClaims</c> 在投影里全是 <b>get-only</b> 的
    ///     <c>IList&lt;string&gt;</c>（现读 26100 元数据）⇒ 只能 <c>Add</c>，不能整体赋值；
    ///     本类因此交出去的是"要 Add 的字符串清单"，不是平台对象。
    /// </summary>
    internal static class VpnFilterSpec
    {
        /// <summary>
        /// <c>selfSplitTunnel</c> 的臂 → 两个 assignment 级布尔的<b>唯一</b>映射。
        ///
        /// 【为什么搬成纯函数】这两个布尔是"非空 assignment 下未匹配流量怎么处置"的
        ///   全部自由度；19-1（两个都 false）与 19-2（只抬 Outbound、Inbound 仍 false）
        ///   把结论搅在一起，第三臂要拆开就得把映射写死、让夹具钉住。
        ///   <c>SplitRouting</c> 与路由表的先后是另一格（官方无明文，未验）。
        ///
        ///   0 = 不传 assignment（本函数不该被调用，返回全 false 只是防呆）
        ///   1 = 只装 filter，未匹配流量按 deny（19-1 的形状）
        ///   2 = 只抬 Outbound（19-2 的形状；Inbound 仍 false，回程会被挡）
        ///   3 = 两个都抬（本批新增的第三臂）
        /// </summary>
        internal static (bool AllowInbound, bool AllowOutbound) Allowances(int arm) =>
            (arm >= 3, arm >= 2);

        /// <summary>一条已认下来的应用条目。<see cref="ForceTunnel"/> 为假即 <c>SplitRouting</c>。</summary>
        internal readonly record struct App(string Kind, string Value, bool ForceTunnel);

        /// <summary>
        /// 【1.0.139】<b>摊平后的一条 filter</b>：一个应用 × 一个协议 = 一条（平台一条 filter
        /// 只能挂一个 <c>VpnIPProtocol</c>，理由见类头"文本格式"那一段）。
        ///
        /// <paramref name="Unrestricted"/> = true 表示这条<b>不套</b>四个 <c>*Ranges</c> 与
        /// <c>AppClaims</c>，协议也停在 <c>none</c> —— 只有<b>本包那条旁路</b>用这一形状。
        /// 【为什么单列】那几格现在是<b>赋值级</b>：一填目的地限制，本包那条会跟着一起被收窄
        /// （收窄的是承载 mihomo 的进程不被自己下发的 <c>0.0.0.0/0</c> 抓回隧道那道唯一出口，
        /// run 13/15/16/17）。★ 而且本包那条"协议=none 也没把会话弄死"是<b>已装机读过</b>的形状
        /// （Docs/78 §12.10 B 段 300 s 会话稳定）⇒ 本批只动名单里那些 filter 的形状，
        /// 已验证能活的这一格保持逐字不动，单变量留给真机那一轮。
        /// </summary>
        internal readonly record struct Filter(App Target, string Protocol, bool Unrestricted);

        /// <summary>一次装配需要的全部结论（不可变）。</summary>
        internal readonly record struct Result(
            IReadOnlyList<App> Apps,
            IReadOnlyList<string> Protocols,
            IReadOnlyList<Filter> Filters,
            IReadOnlyList<string> RemoteAddresses,
            IReadOnlyList<string> RemotePorts,
            IReadOnlyList<string> LocalAddresses,
            IReadOnlyList<string> LocalPorts,
            IReadOnlyList<string> AppClaims,
            IReadOnlyList<string> Dropped,
            IReadOnlyList<string> Notices)
        {
            /// <summary>
            /// 判据行本体 —— 快照与滚动日志共用这一个串（行格式是机器契约：单行、不刷长文本）。
            /// 空清单要显式印成 <c>(空)</c>，不能整段省略：省略之后"这次没装 range"和
            /// "这一格从没被读过"在档案里长得一样，正是 Docs/72 §六 要消灭的那类歧义。
            /// ★ <c>plan=</c> 是<b>计划</b>条数，装配侧的 <c>filters=</c> 是<b>实装</b>条数，
            ///   两列并排就是"平台有没有吃我的形状"的第一格读数（对不上 ⇒ 装配或平台层出问题）。
            /// </summary>
            internal string Describe()
            {
                string Show(IEnumerable<string> xs) =>
                    string.Join(",", xs) is { Length: > 0 } s ? s : "(空)";
                var apps = new List<string>();
                foreach (App a in Apps)
                    apps.Add(a.Kind + ":" + a.Value + (a.ForceTunnel ? ":force" : ":split"));
                return $"apps=[{Show(apps)}] proto=[{Show(Protocols)}] plan={Filters.Count} " +
                       $"remAddr=[{Show(RemoteAddresses)}] remPort=[{Show(RemotePorts)}] " +
                       $"locAddr=[{Show(LocalAddresses)}] locPort=[{Show(LocalPorts)}] " +
                       $"claims=[{Show(AppClaims)}]" +
                       (Dropped.Count == 0 ? "" : $" 丢弃={Dropped.Count}") +
                       (Notices.Count == 0 ? "" : $" 提示={Notices.Count}");
            }
        }

        /// <summary>输入：全部是已经过 <see cref="SettingsParse"/> 取值的原始字符串。</summary>
        internal readonly record struct Input(
            string Apps,
            string Protocol,
            string RemoteAddresses,
            string RemotePorts,
            string LocalAddresses,
            string LocalPorts,
            string AppClaims,
            /// <summary>本包 PFN —— 用于判据①（本包不许 force）。空串表示调用方没给。</summary>
            string SelfPackageFamilyName);

        private static readonly string[] ProtocolNames =
            { "none", "icmp", "igmp", "tcp", "udp", "ipv6icmp", "pgm" };

        /// <summary>
        /// 文本 → 结论。纯函数，不碰平台类型、不碰存储。
        /// 三个协议数字不参与解析（<c>VpnIPProtocol</c> 是平台枚举，映射在装配侧），
        /// 这里只保证交出去的名字<b>一定是</b>那七个之一。
        /// ★【1.0.139】协议是<b>列表</b>，并且结论里带 <see cref="Result.Filters"/>
        ///   （应用 × 协议摊平后的"一条 filter 一行"清单）—— 摊几条的判断在这里，
        ///   不在插件装配侧，理由同 <see cref="Allowances"/>：让夹具能钉住形状。
        /// </summary>
        internal static Result Parse(in Input i)
        {
            var dropped = new List<string>();
            var notices = new List<string>();
            List<App> apps = ParseApps(i.Apps, i.SelfPackageFamilyName, dropped);
            List<string> protocols = Protocols(i.Protocol, dropped);
            List<Filter> filters = ExpandFilters(protocols, apps, i.SelfPackageFamilyName);

            // ★ 这一格是本批改形状的<b>理由</b>，也是它的读数：名单非空而协议只剩 none，
            //   按官方枚举（无 Any 档）与第三方实测（None 永不匹配），这些 filter
            //   大概率一条都不命中 —— 出声，但不自作聪明地替用户改成 tcp/udp。
            if (apps.Count > 0 && protocols.Count == 1 && protocols[0] == "none")
                notices.Add($"协议只有 none ⇒ 名单里 {apps.Count} 条 filter 可能一条都不命中" +
                            "（官方 VpnIPProtocol 无 Any 档、第三方实测 None 永不匹配，Docs/80 §2.10）");

            List<string> remAddr = Addresses(i.RemoteAddresses, "filterRemoteAddresses", dropped);
            List<string> remPort = Ports(i.RemotePorts, "filterRemotePorts", dropped);
            List<string> locAddr = Addresses(i.LocalAddresses, "filterLocalAddresses", dropped);
            List<string> locPort = Ports(i.LocalPorts, "filterLocalPorts", dropped);

            var claims = new List<string>();
            foreach (string raw in (i.AppClaims ?? "").Split(';'))
            {
                string c = raw.Trim();
                if (c.Length > 0)
                    claims.Add(c);
            }

            return new Result(apps, protocols, filters, remAddr, remPort, locAddr, locPort,
                              claims, dropped, notices);
        }

        /// <summary>
        /// 协议列表解析：逗号/换行分隔、大小写归一、<b>按首次出现顺序去重</b>
        /// （判据行里读到的顺序=用户写的顺序，不重排，否则"我写了 tcp,udp 却印出 udp,tcp"
        /// 又要回头猜是谁动的）。
        /// · 认不出的名字：整项丢弃 + 出声（沿用判据②"半认出的条目一律不装"）。
        /// · <c>none</c> 与别的协议同时出现：丢 <c>none</c> 并出声 —— <c>None=0</c> 在
        ///   这一族里的语义是"永不匹配"，不是"不限"，留着它会多摊出一条永远不命中的 filter。
        /// · 全空/全不认：回落成单项 <c>none</c>（与 1.0.138 的回落方向一致，且由
        ///   <see cref="Parse"/> 那一条提示把它念出来）。
        /// </summary>
        internal static List<string> Protocols(string? text, List<string> dropped)
        {
            var list = new List<string>();
            foreach (string raw in SplitEntries(text))
            {
                string p = raw.Trim().ToLowerInvariant();
                if (p.Length == 0)
                    continue;
                if (Array.IndexOf(ProtocolNames, p) < 0)
                {
                    dropped.Add($"filterProtocol 不认（只收 {string.Join("/", ProtocolNames)}）=" + One(p));
                    continue;
                }
                if (list.Contains(p))
                    continue;
                list.Add(p);
            }
            if (list.Count > 1 && list.Remove("none"))
                dropped.Add("filterProtocol 里 none 与显式协议同时出现 → 丢 none（None=0=永不匹配，不是不限）");
            if (list.Count == 0)
                list.Add("none");
            return list;
        }

        /// <summary>
        /// 摊平成"一条 filter 一行"：<b>本包那条永远在最前、永远只有一个、永远是裸形状</b>
        /// （<see cref="Filter.Unrestricted"/> 的理由写在那儿），之后是名单里每个应用 × 每个协议。
        /// 顺序即装进 <c>TrafficFilterList</c> 的顺序 —— 平台按清单顺序取第一条匹配，
        /// 本包在前是"旁路优先"的既有口径（1.0.138 装配注释），这里不改。
        /// </summary>
        private static List<Filter> ExpandFilters(List<string> protocols, List<App> apps, string selfPfn)
        {
            var filters = new List<Filter>();
            if (!string.IsNullOrWhiteSpace(selfPfn))
                filters.Add(new Filter(new App("pfn", selfPfn, false), "none", true));
            foreach (App a in apps)
                foreach (string p in protocols)
                    filters.Add(new Filter(a, p, false));
            return filters;
        }

        /// <summary>
        /// 只解析"应用清单"那一格（<c>filterApps</c> 的语法）。
        /// ★ <see cref="Parse"/> 与 <c>VpnPlugInProfile.AppTriggers</c> 的写入侧共用这一份：
        ///   触发列表的条目语法与 filter 的 app 条目逐字相同（<c>kind:值</c>），
        ///   写第二份实现只会让两边某天分叉 —— 而分叉的症状是"filter 认得出、触发器认不出"。
        /// 尾缀 <c>:force</c>/<c>:split</c> 在触发列表里没有对应语义，这里照样剥掉
        /// （<see cref="App.ForceTunnel"/> 仍如实交出去），由调用方决定用不用。
        /// </summary>
        internal static List<App> ParseApps(string? text, string selfPfn, List<string> dropped)
        {
            var apps = new List<App>();
            foreach (string raw in SplitEntries(text))
            {
                string e = raw.Trim();
                if (e.Length == 0)
                    continue;

                int firstColon = e.IndexOf(':');
                if (firstColon <= 0)
                {
                    dropped.Add("filterApps 条目缺 kind: 前缀=" + One(e));
                    continue;
                }
                string kind = e.Substring(0, firstColon).Trim().ToLowerInvariant();
                string rest = e.Substring(firstColon + 1).Trim();
                if (kind != "pfn" && kind != "path" && kind != "fqbn")
                {
                    dropped.Add($"filterApps kind 不认（只收 pfn/path/fqbn）={One(e)}");
                    continue;
                }
                if (rest.Length == 0)
                {
                    dropped.Add("filterApps 值为空=" + One(e));
                    continue;
                }

                // 尾缀只在<b>恰好</b>是 :force/:split 时剥掉；路径里其它冒号一律保留。
                bool force = false;
                int tail = rest.LastIndexOf(':');
                if (tail > 0)
                {
                    string suffix = rest.Substring(tail + 1).Trim().ToLowerInvariant();
                    if (suffix == "force")
                    {
                        force = true;
                        rest = rest.Substring(0, tail).Trim();
                    }
                    else if (suffix == "split")
                    {
                        rest = rest.Substring(0, tail).Trim();
                    }
                }
                if (rest.Length == 0)
                {
                    dropped.Add("filterApps 剥掉 policy 后值为空=" + One(e));
                    continue;
                }

                // ★ 判据①：本包 force = 自环，降级并出声。
                if (force && kind == "pfn" &&
                    rest.Equals(selfPfn, StringComparison.OrdinalIgnoreCase))
                {
                    dropped.Add("本包不许 force（进程内自环，run 13/15/16/17）→ 降级 split=" + One(rest));
                    force = false;
                }
                apps.Add(new App(kind, rest, force));
            }
            return apps;
        }

        /// <summary>条目分隔：<c>,</c> 与换行都收（手改文件时竖着写更常见）。</summary>
        private static IEnumerable<string> SplitEntries(string? text) =>
            (text ?? "").Split(new[] { ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>地址段清单：CIDR 原样收（规范化后），裸地址补该族全长前缀，非法出声丢弃。</summary>
        private static List<string> Addresses(string? text, string key, List<string> dropped)
        {
            var list = new List<string>();
            foreach (string raw in SplitEntries(text))
            {
                string e = raw.Trim();
                if (e.Length == 0)
                    continue;
                if (e.IndexOf('/') < 0)
                {
                    // 裸地址：条文没写平台是否接受"没有前缀的地址"，这里<b>不猜</b>，
                    // 直接补成该族的全长前缀再交出去（等价语义，且不依赖未文档化行为）。
                    e += e.IndexOf(':') >= 0 ? "/128" : "/32";
                }
                if (!RouteInclusion.SplitCidr(e, out string addr, out int prefix, out _))
                {
                    dropped.Add(key + " 不是合法地址/CIDR=" + One(e));
                    continue;
                }
                list.Add(addr + "/" + prefix.ToString(CultureInfo.InvariantCulture));
            }
            return list;
        }

        /// <summary>端口区间清单：<c>80</c> / <c>80-443</c>，区间反了或越界出声丢弃。</summary>
        private static List<string> Ports(string? text, string key, List<string> dropped)
        {
            var list = new List<string>();
            foreach (string raw in SplitEntries(text))
            {
                string e = raw.Trim();
                if (e.Length == 0)
                    continue;
                string[] parts = e.Split('-');
                if (parts.Length == 1)
                {
                    if (int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int one) &&
                        one >= 0 && one <= 65535)
                        list.Add(one.ToString(CultureInfo.InvariantCulture));
                    else
                        dropped.Add($"{key} 端口不在 0..65535=" + One(e));
                    continue;
                }
                if (parts.Length != 2 ||
                    !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int lo) ||
                    !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int hi))
                {
                    dropped.Add($"{key} 端口区间形状不对（应为 起-止）=" + One(e));
                    continue;
                }
                if (lo < 0 || hi > 65535)
                {
                    dropped.Add($"{key} 端口区间越界 0..65535=" + One(e));
                    continue;
                }
                if (lo > hi)
                {
                    dropped.Add($"{key} 区间反了（起>{hi}？）丢弃=" + One(e));
                    continue;
                }
                list.Add(lo.ToString(CultureInfo.InvariantCulture) + "-" + hi.ToString(CultureInfo.InvariantCulture));
            }
            return list;
        }

        /// <summary>进日志的短原话（截断，行格式是机器契约）。</summary>
        private static string One(string s) =>
            s.Length <= 60 ? s : s.Substring(0, 60) + "…";
    }
}
