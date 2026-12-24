using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

using Windows.Storage;

namespace Nekovia.Vpn
{
    /// <summary>
    /// 「交给 mihomo 的那份 YAML」的就地改写器。五件事，各自只认一个块：
    ///   <c>dns:</c> 强制 fake-ip、<c>tun:</c> 关掉内核自己的网卡、
    ///   <c>proxy-groups:</c> 把 url-test 的 tolerance 锁死（只测速不换节点）、
    ///   <c>rules:</c> 在开头注入应用分流规则（<see cref="AppSplit"/>，1.0.35 / G9）、
    ///   <c>dns:</c> 再叠一层用户覆盖（<see cref="DnsConfig"/>，1.0.69 / DNS 可配）。
    ///
    /// 【为什么必须在代码里改，而不是手改 LocalState\config.yaml】
    ///   2026-10-16 run 24 的结论链（Docs/08 §9）：
    ///     · <c>redir-host</c>（订阅默认）下，应用连的是<b>真 IP</b>。本机三个国内解析器
    ///       （路由器 192.168.0.1、223.5.5.5、119.29.29.29）对 www.google.com 全给污染答案
    ///       （24-B 实测拿到 <c>2001::1,104.244.42.197</c>），域名流量因此必死；
    ///     · <c>fake-ip</c> 让劫持器<b>立刻回假 IP</b>（24-A：<c>www.google.com → 198.18.0.15</c>），
    ///       不需要先解析出真 IP，污染根本没有机会参与；应用连 198.18.x → 命中
    ///       include 0.0.0.0/0 → 进隧道 → 内核按<b>域名</b>选规则经节点出站。
    ///       头条判据第一次成立：<c>https://www.google.com/generate_204 = 204 / 2.87 s</c>，
    ///       <c>raw.githubusercontent.com = 200</c>（未连接时两条都是 8 s 超时）。
    ///   这条路径<b>只有内核配置知道</b>，所以必须写进代码；前台生成的订阅配置一直是
    ///   redir-host，实测时靠手改文件才验出结论，不能作为交付形态。
    ///
    /// 【为什么改文本而不是 PATCH /configs】
    ///   mihomo 的 REST 控制器不能改 <c>dns.enhanced-mode</c>（<c>PATCH /configs</c> 只接受
    ///   mixed-port/mode/interface-name 等少数键），换 enhanced-mode 只能走
    ///   <c>PUT /configs?path=</c> 的整份重载 —— 即"磁盘上那份文件"说了算。
    ///   所以这里把改写结果<b>落成一个新文件</b>（<c>config.kernel.yaml</c>），
    ///   冷启动用内存文本、常驻热重载用它的绝对路径，两者指向同一份内容，
    ///   热重载不会把 fake-ip 覆盖回订阅原文（run 24 就是靠 hotReload=0 才没被覆盖，
    ///   那是实验形态，不能留给产品）。
    ///
    /// 【为什么按块解析而不是正则全文替换】
    ///   <c>enable: true</c> 这一行在 <c>dns:</c> 块里是"DNS 总开关"（该留 true），
    ///   在 <c>tun:</c> 块里是"wintun 设备"（在 UWP 沙箱内必然失败，必须 false）。
    ///   全文替换会把前者一起改掉。这里只认"顶层键 → 其后直到下一个顶层键"的行区间。
    /// </summary>
    internal static partial class KernelConfig
    {
        /// <summary>改写后落盘的文件名（与订阅原文 <c>config.yaml</c> 同目录，便于 proxy-provider 相对路径照旧）。</summary>
        internal const string EffectiveFileName = "config.kernel.yaml";

        /// <summary>
        /// fake-ip 地址池（mihomo 侧的写法，主机位非零也无妨，mihomo 按 /16 划池）。
        /// 与 <see cref="VpnPluginConfig"/> 的 include 0.0.0.0/0 天然相容；换网卡、换网络都不失效。
        /// </summary>
        internal const string FakeIpRange = "198.18.0.1/16";

        /// <summary>
        /// 同一个池的<b>路由写法</b>（网络地址 /16）。
        /// 为什么必须分两个常量：<c>VpnRoute</c> 要的是网络号，把 <c>198.18.0.1/16</c>
        /// 直接塞给 <c>StartWithTrafficFilter</c> 的路由表是拿主机位当网络号 ——
        /// mihomo 那边无所谓，路由层可不无所谓。窄 include（<c>includeMode=narrow</c>）用它。
        /// </summary>
        internal const string FakeIpRoute = "198.18.0.0/16";

        /// <summary>
        /// 不进 fake-ip 名单的域名（这些走真解析，直连才有意义）：
        /// msn 探针与局域网名必须留真 IP，否则 Windows 的联网探测和本机名解析会被假 IP 糊住。
        /// </summary>
        private const string FakeIpFilter =
            "['*.lan', 'localhost', '+.localdomain', '+.msftconnecttest.com', '+.msftncsi.com']";

        /// <summary>
        /// ★【1.0.135 · 权威键表】<see cref="FakeIpFilter"/> 的对外读入口。
        /// 表在 <see cref="ConfigAuthority"/>（另一个文件、同一个装配），它要写这一格就得读这个值；
        /// 而"清单内容"本身不许有第二份 —— 所以给读方法而不是把常量搬出去再抄一遍。
        /// </summary>
        internal static string FakeIpFilterValue() => FakeIpFilter;

        /// <summary>
        /// 把订阅/前台 YAML 改成"本插件能跑通数据面"的形态。
        /// 输入不是 YAML（比如内置兜底那份 JSON）时原样返回。任何异常原样返回 ——
        /// 改写失败最多退回到 redir-host 的老行为，绝不能让 Connect 抛在平台回调里。
        ///
        /// ★【1.0.35】不再有"只传文本"的重载：应用分流名单是这次改写的<b>输入之一</b>，
        ///   漏传就等于"静默不注入"。<see cref="ClashVpnPlugin"/> 步 4.1 与
        ///   <see cref="Nekovia.Backend.SubscriptionReload"/> 两条路必须都走这一个入口、
        ///   产出<b>逐字相同</b>的那份 <c>config.kernel.yaml</c>
        ///   （Docs/12 §9.4 的"单源"约定：少一条注入，热重载就会把名单覆盖回订阅原文）。
        /// </summary>
        internal static string Transform(string yaml, AppSplit? split, DnsConfig? dns,
                                         int ipv6Arm, string ipv6FakeRange,
                                         out string splitNote, out string dnsNote,
                                         string interfaceName = "")
        {
            splitNote = "未处理";
            dnsNote = "未处理";
            try
            {
                if (string.IsNullOrWhiteSpace(yaml))
                {
                    splitNote = split == null || split.IsEmpty ? "无名单，配置未动" : "配置为空，名单忽略";
                    dnsNote = dns == null || dns.IsEmpty ? "无覆盖" : "配置为空，覆盖忽略";
                    return yaml;
                }
                // 内置兜底配置是 JSON（首字符 '{'），不该用行式 YAML 解析器碰它。
                if (yaml.TrimStart().StartsWith("{"))
                {
                    splitNote = split == null || split.IsEmpty ? "无名单，配置未动" : "兜底 JSON 不注入名单";
                    dnsNote = dns == null || dns.IsEmpty ? "无覆盖" : "兜底 JSON 不叠 DNS 覆盖";
                    return yaml;
                }

                List<string> lines = new(yaml.Replace("\r\n", "\n").Split('\n'));
                // ★【1.0.135 · capture】"这一档该写哪些格、每格什么值、用户的话算不算"
                //   在这一次算完（对照 Clash Verge 的 AuthoritativeFields::capture）。
                //   下面三个写手（顶层 / dns / tun）与覆盖那一路都只<b>读</b>这张表，
                //   不再各自判断档位 —— 那正是 1.0.132/133/134 一路在收的"同一个决定写两遍"，
                //   而 dns 侧写过三遍（块写法一段 if、行内一份 pin 列表、覆盖一路硬编码 if）。
                AuthorityPlan plan = AuthorityPlan.Capture(ipv6Arm, ipv6FakeRange, dns, interfaceName);

                // ★【1.0.39 · G7】顶层 ipv6 必须在 dns/tun 之前 —— mihomo 的
                //   config.go:716 `parseIPV6(rawCfg)` 的注释原文就是 "must before DNS and Tun"，
                //   而它的实现（:1680-1682）在开关关闭或本机无全局 v6 时会把
                //   `tun.inet6-address` / `dns.fake-ip-range6` 整个清空。
                // ★【1.0.126】档 1 也写（写 false），不再"不碰订阅原文"：
                //   不碰的后果是同一个档 1 在不同机场下内核 v6 能力不同（订阅写 true 就是 true），
                //   而且档 2 用过再降回 1 时磁盘上留着上一轮写的 true。
                //   档 1 的语义本来就是"堵泄漏、内核不转发 v6"（顶层 false 让 <c>parseIPV6</c>
                //   把 <c>inet6-address</c>/<c>fake-ip-range6</c> 清空，桥侧 gvisor 栈因此没有 v6），
                //   写 false 只是让这个档与订阅无关。
                // ★【1.0.129 · 对照 Verge 源码】档 0 的"不写"不等于"关"：mihomo 的顶层
                //   <c>ipv6</c> 默认是 <b>true</b>（<c>DefaultRawConfig</c>），且
                //   <c>RawTun.Inet6Address</c> 默认 <c>fdfe:dcba:9876::1/126</c> —— 所以在
                //   有全局 v6 的宿主上，档 0 的内核栈本来就可能带 v6 地址。快照里的
                //   <c>v6栈=</c> 只反映<b>档位意图</b>，不是实测值；别拿它当"本机没有 v6"的证据。
                string topNote = ApplyTopRows(lines, plan);
                string stripNote = StripUnsafeTopKeys(lines);
                if (stripNote.Length > 0)
                    topNote = topNote.Length > 0 ? topNote + "；" + stripNote : stripNote;

                // ★【1.0.40 · DNS 可配】覆盖与派生值现在是<b>同一次</b>写入：
                //   表里的行已经折好了用户的话（<c>AuthorityPlan.Fold</c>），
                //   所以块写法与行内写法拿的是同一份结果 —— 1.0.134 之前行内拿不到覆盖，
                //   就是因为覆盖那一路只在块写法上跑。
                var dnsWrites = new List<RowWrite>();
                string poolNote = EnsureDnsBlock(lines, plan, dnsWrites);
                string tunNote = EnsureTunBlock(lines, plan);
                string overrideNote = DescribeOverrides(dns, plan, dnsWrites);
                // ★【1.0.134】tun 侧的出声并进同一行：行内写法改了什么 / 为什么只按旧正则改，
                //   都该在快照里看得见（这两支以前一条都不出）。
                // ★【1.0.135】块写法这一支也一并出声了（以前"改了也不吭声"是唯一没出声的代价格），
                //   顶层那一格同理（档 ≥1 而顶层 ipv6 是块父键时以前静默不改）。
                if (topNote.Length > 0)
                    poolNote = poolNote.Length > 0 ? topNote + "；" + poolNote : topNote;
                if (tunNote.Length > 0)
                    poolNote = poolNote.Length > 0 ? poolNote + "；" + tunNote : tunNote;
                dnsNote = poolNote.Length > 0 ? poolNote + "；" + overrideNote : overrideNote;
                LockUrlTestTolerance(lines);
                InjectAppSplitRules(lines, split, out splitNote);

                StringBuilder sb = new(lines.Count * 24);
                for (int i = 0; i < lines.Count; i++)
                {
                    if (i > 0)
                        sb.Append('\n');
                    sb.Append(lines[i]);
                }
                return sb.ToString();
            }
            catch
            {
                splitNote = "改写异常，退回原文";
                dnsNote = "改写异常，覆盖未应用";
                return yaml;
            }
        }

        /// <summary>把改写结果写进 LocalState，返回绝对路径；写失败返回 null（调用方据此跳过热重载）。</summary>
        internal static string? WriteEffectiveFile(string text)
        {
            try
            {
                StorageFile file = ApplicationData.Current.LocalFolder
                    .CreateFileAsync(EffectiveFileName, CreationCollisionOption.ReplaceExisting)
                    .AsTask().GetAwaiter().GetResult();
                FileIO.WriteTextAsync(file, text).AsTask().GetAwaiter().GetResult();
                return file.Path;
            }
            catch
            {
                return null;
            }
        }

        // ── 实现细节 ────────────────────────────────────────────────────────

        /// <summary>
        /// <c>dns:</c> 段的写手。★【1.0.135 · 行表驱动】本方法不再判断档位：
        /// 该写哪些格、每格写什么值、用户的话算不算，全在 <see cref="AuthorityPlan"/> 里 ——
        /// <c>ipv6Arm</c> 与 <c>ipv6FakeRange</c> 只在 <c>Capture</c> 那一次参与决策。
        /// 这一支以前自己写着六格（enhanced-mode 强制、range/filter 缺才补、
        /// 档 ≥1 的 ipv6、档 2 的 range6 同源比对），<see cref="EnsureInlineDnsLine"/>
        /// 再照抄一份行内 pin，<see cref="ApplyDnsOverrides"/> 第三份"用户能不能覆盖"的硬编码 if。
        ///
        /// 【三条形状分支，落的是同一张表】
        ///   · 顶层没有 <c>dns:</c> ⇒ 先插<b>最小可用块</b>模板（其中 v6 那两行也从表里取值，
        ///     所以"档 0 不写、档 1 写 false、档 2 写生效池"只有一处定义），再照常跑一遍行表：
        ///     模板已经满足的行一个字节不动，用户覆盖的行落进块尾 —— 与 1.0.134 之前
        ///     "模板 + 二次覆盖遍历"的产物逐字相同；
        ///   · <c>dns: {…}</c> 行内 ⇒ <see cref="EnsureInlineDnsLine"/>（同一批行；
        ///     1.0.134 之前这一支拿不到用户覆盖，就是因为覆盖那一路只在块写法上跑）；
        ///   · 块写法 ⇒ <see cref="ApplyRowsToBlock"/>。
        ///
        /// 【返回值】"改了哪些格"的出声。<b>★ 1.0.135 起块写法这一支也出声</b>：
        ///   以前它只有档 2 换池那格留一句，其余"改完不动声色"，而 run 25 那类代价
        ///   事后只能靠猜。<paramref name="writes"/> 逐行记下结果，
        ///   <see cref="DescribeOverrides"/> 据此算"应用 N 项 / 哪格被丢掉"。
        /// </summary>
        private static string EnsureDnsBlock(List<string> lines, AuthorityPlan plan, List<RowWrite> writes)
        {
            IReadOnlyList<AuthorityRow> rows = Rows(plan, ConfigSection.Dns);
            int start = FindTopLevelKey(lines, "dns");
            if (start >= 0 && IsInlineBlock(lines, start))
                return EnsureInlineDnsLine(lines, start, rows, writes);
            if (start < 0)
            {
                AppendMinimalDnsBlock(lines, plan);
                start = FindTopLevelKey(lines, "dns");
            }
            if (start < 0)
            {
                // 防御分支：刚插的 `dns:` 在第 0 列，正常进不来。
                //   留下来的意义是让"覆盖一条没落"这件事照旧出声（同 1.0.40 的那句措辞）。
                foreach (AuthorityRow row in rows)
                {
                    if (row.FromUser)
                        writes.Add(new RowWrite(ConfigSection.Dns, row.Key, true,
                                                RowWrite.ShapeRefused, "配置里没有 dns 块"));
                }
                return "";
            }
            return ApplyRowsToBlock(lines, "dns", start, rows, writes);
        }

        /// <summary>
        /// 顶层没有 <c>dns:</c> 时的<b>最小可用块</b>模板（订阅只写代理不写 DNS 的情况）。
        /// ★【1.0.135】v6 那两行按表取值，不再在这里重复 <c>ipv6Arm</c> 判断：
        ///   表说这一档有这一格就写、说没有就不写（<see cref="RowAction.Never"/>）。
        ///   其余几行（<c>enable</c> / <c>default-nameserver</c> / <c>nameserver</c> /
        ///   <c>fallback</c>）是"这份配置能用"的形状，<b>不是权威格</b> —— 表不管它们，
        ///   订阅作者想改就在 <c>dns-config.txt</c> 里写，覆盖那一路会叠。
        /// </summary>
        private static void AppendMinimalDnsBlock(List<string> lines, AuthorityPlan plan)
        {
            // 插到文件末尾。注意前面必须已有换行收尾。
            if (lines.Count > 0 && lines[^1].Trim().Length > 0)
                lines.Add("");
            lines.Add("dns:");
            lines.Add("    enable: true");
            AuthorityRow? dnsIpv6 = plan.Find(ConfigSection.Dns, "ipv6");
            if (dnsIpv6 != null && dnsIpv6.Action != RowAction.Never)
                lines.Add("    ipv6: " + dnsIpv6.Value);
            lines.Add("    default-nameserver: [223.5.5.5, 119.29.29.29]");
            lines.Add("    enhanced-mode: " + Value(plan, ConfigSection.Dns, "enhanced-mode", "fake-ip"));
            lines.Add("    fake-ip-range: " + Value(plan, ConfigSection.Dns, "fake-ip-range", FakeIpRange));
            AuthorityRow? range6 = plan.Find(ConfigSection.Dns, "fake-ip-range6");
            if (range6 != null && range6.Action != RowAction.Never)
                lines.Add("    fake-ip-range6: " + range6.Value);
            lines.Add("    fake-ip-filter: " + Value(plan, ConfigSection.Dns, "fake-ip-filter", FakeIpFilter));
            lines.Add("    nameserver: ['https://doh.pub/dns-query', 'https://dns.alidns.com/dns-query']");
            lines.Add("    fallback: ['https://223.5.5.5/dns-query', 'https://223.6.6.6/dns-query']");
        }

        /// <summary>表里那一格的值；表里没有这一格时用调用给的默认（只服务于新建块模板）。</summary>
        private static string Value(AuthorityPlan plan, ConfigSection section, string key, string fallback)
        {
            AuthorityRow? row = plan.Find(section, key);
            return row is { Action: not RowAction.Never } ? row.Value : fallback;
        }

        /// <summary>把某一段的行取成数组（写手要反复遍历，且 <c>Of</c> 是惰性枚举）。</summary>
        private static IReadOnlyList<AuthorityRow> Rows(AuthorityPlan plan, ConfigSection section)
        {
            var list = new List<AuthorityRow>();
            foreach (AuthorityRow row in plan.Of(section))
            {
                list.Add(row);
            }
            return list;
        }

        /// <summary>
        /// ★【1.0.135 · 块写法写手】按表把一行落到某个块里。
        ///
        /// 【形状规则（这部分不在表里，是"怎么落"而不是"落什么"）】
        ///   · 键存在且<b>值非空</b> ⇒ 允许整行替换（保留原缩进，同 <see cref="KeyLine"/>）；
        ///   · 键存在但<b>值为空</b> = 块序列/块映射的父键 ⇒ 不许整行替换，那会把它下面的
        ///     <c>- xxx</c> 变成孤儿行（run 25：<c>yaml: line 576: did not find expected key</c>
        ///     ⇒ 内核起不来、隧道照装 ⇒ 整机黑洞）。唯一有第二种合法形状的
        ///     <c>dns-hijack</c>（<see cref="AuthorityRow.SequenceOk"/>）走
        ///     <see cref="BackfillSequenceItem"/> 往条目末尾<b>补一行</b>；
        ///   · 缺键 ⇒ 按 <see cref="AuthorityRow.Anchor"/> 插：块首 / 某个键之后 / 块尾。
        ///     锚点那一行读不开（值是空的父键）或根本不在 ⇒ 退回块尾，绝不插在它后面。
        ///
        /// 【<c>enhanced-mode</c> 那一格被拒 ⇒ 档位键连带不动】它的同缩进补插锚点全在它身上，
        ///   插下去会把它的子键挂到新键上（bool 收到映射 ⇒ 又是一次改坏 YAML）；
        ///   而<b>用户</b>那些行落点是块尾，不受影响 —— 与 1.0.134 之前
        ///   "<c>EnsureDnsBlock</c> 早退、<c>ApplyDnsOverrides</c> 照跑"的产物逐字相同。
        ///
        /// 【<paramref name="writes"/> 可为 null】<c>dns-config.txt</c> 的白名单全是 dns 键
        ///   ⇒ tun 那一段没有"用户覆盖有没有落地"要回答（<see cref="DescribeOverrides"/> 只读
        ///   dns 的记账），tun 侧的出声走返回值。
        /// </summary>
        private static string ApplyRowsToBlock(List<string> lines, string blockKey, int start,
                                               IReadOnlyList<AuthorityRow> rows, List<RowWrite>? writes)
        {
            var replaced = new List<string>();
            var inserted = new List<string>();
            var refused = new List<string>();
            bool anchorBroken = false;
            int lastWritten = -1;

            foreach (AuthorityRow row in rows)
            {
                if (row.Action == RowAction.Never)
                    continue;       // 这一档不该有这一格；用户要是写了，Discarded 那一路会喊
                if (anchorBroken && !row.FromUser)
                {
                    writes?.Add(new RowWrite(row.Section, row.Key, false, RowWrite.Stopped,
                                             "上游键未强制，档位键按订阅原文"));
                    continue;
                }

                int end = EndOfBlock(lines, start);
                int at = FindKeyInRange(lines, start + 1, end, row.Key);
                if (at >= 0)
                {
                    string cur = ValueOf(lines[at]);
                    if (cur.Length == 0)
                    {
                        if (row.SequenceOk)
                        {
                            // 块序列：只看它自己的条目里有没有生效值要的项，缺了就往条目末尾补一行。
                            int added = BackfillSequenceItem(lines, at, row);
                            lastWritten = added >= 0 ? added : lastWritten;
                            if (added >= 0)
                                inserted.Add($"{row.Key}+=any:53");
                            writes?.Add(new RowWrite(row.Section, row.Key, row.FromUser,
                                                     added >= 0 ? RowWrite.Inserted : RowWrite.Satisfied, ""));
                        }
                        else
                        {
                            refused.Add($"{row.Key}(块写法，未替换)");
                            writes?.Add(new RowWrite(row.Section, row.Key, row.FromUser,
                                                     RowWrite.ShapeRefused, "块写法，未替换"));
                            // enhanced-mode 是整个 dns 段的锚点根：它读不开 ⇒ 依赖它的档位键连带不动。
                            //   （它的补插锚点全在它身上：插在它后面会把它的更深缩进子键挂到新键上，
                            //   bool 收到映射 ⇒ 又是一次改坏 YAML。）
                            if (string.Equals(row.Key, "enhanced-mode", StringComparison.Ordinal))
                                anchorBroken = true;
                        }
                        continue;
                    }
                    if (row.Action == RowAction.IfMissing && !row.FromUser)
                    {
                        // 缺才补 ⇒ 订阅写了就归订阅（一个字节不动，连格式都不规整）
                        writes?.Add(new RowWrite(row.Section, row.Key, false, RowWrite.Satisfied, ""));
                        continue;
                    }
                    if (!row.FromUser && RowSatisfied(row, cur))
                    {
                        writes?.Add(new RowWrite(row.Section, row.Key, false, RowWrite.Satisfied, ""));
                        continue;
                    }
                    lines[at] = KeyLine(lines[at], row.Key, row.Value);
                    lastWritten = at;
                    replaced.Add($"{row.Key}:{Shorten(cur)}→{row.Value}");
                    writes?.Add(new RowWrite(row.Section, row.Key, row.FromUser, RowWrite.Replaced, ""));
                    continue;
                }

                // 缺键
                if (row.Action == RowAction.PinIfPresent)
                {
                    // 例如 tun.enable：mihomo 默认就是 false，补一行等于替订阅作者说话。
                    writes?.Add(new RowWrite(row.Section, row.Key, false, RowWrite.Satisfied, "缺键不补"));
                    continue;
                }
                (int index, string indent) = ResolveInsertPoint(
                    lines, start, EndOfBlock(lines, start), row, lastWritten, anchorBroken);
                lines.Insert(index, indent + row.Key + ": " + row.Value);
                lastWritten = index;
                inserted.Add($"{row.Key}={row.Value}");
                writes?.Add(new RowWrite(row.Section, row.Key, row.FromUser, RowWrite.Inserted, ""));
            }

            if (anchorBroken)
                refused.Insert(0, "enhanced-mode 是块写法（值为空）未强制，档位 dns 键一并按订阅原文");

            var parts = new List<string>();
            if (replaced.Count > 0)
                parts.Add("改 " + string.Join("、", replaced));
            if (inserted.Count > 0)
                parts.Add("补 " + string.Join("、", inserted));
            if (refused.Count > 0)
                parts.Add("未动 " + string.Join("、", refused));
            if (parts.Count == 0)
                return "";
            return blockKey + " 块写法：" + string.Join("；", parts);
        }

        /// <summary>
        /// 缺键时的插入点。<paramref name="anchorBroken"/> ⇒ 用户的行退回块尾（锚点那一格没落成，
        /// 不能插在它后面）；锚点键不存在、或存在但值是空的父键 ⇒ 也退回块尾。
        /// 块尾用 <see cref="ChildIndent"/>，与 1.0.40 起覆盖那一路的落点一致。
        /// </summary>
        private static (int Index, string Indent) ResolveInsertPoint(
            List<string> lines, int start, int end, AuthorityRow row, int lastWritten, bool anchorBroken)
        {
            string tailIndent = new string(' ', ChildIndent(lines, start, end));
            if (anchorBroken || row.Anchor.Length == 0 ||
                string.Equals(row.Anchor, AuthorityRow.AnchorTail, StringComparison.Ordinal))
            {
                if (!anchorBroken && row.Anchor.Length == 0)
                    return (start + 1, tailIndent);       // 作为第一个子键（同 1.0.134 之前的 enhanced-mode）
                return (end, tailIndent);
            }
            int at = FindKeyInRange(lines, start + 1, end, row.Anchor);
            if (at >= 0 && ValueOf(lines[at]).Length > 0)
                return (at + 1, LeadingSpaces(lines[at]));
            // 锚点那一格不存在（或值为空读不开）⇒ 跟着<b>上一条真正落成的键</b>走，
            //   与 1.0.134 之前"enhanced → range → filter"那条链的顺序语义一致；
            //   再兜不住就块尾。★ 只在块内才敢用 lastWritten（插到 end 之后就是隔壁段了）。
            if (lastWritten >= start + 1 && lastWritten < end && ValueOf(lines[lastWritten]).Length > 0)
                return (lastWritten + 1, LeadingSpaces(lines[lastWritten]));
            return (end, tailIndent);
        }

        /// <summary>
        /// 块序列（<c>dns-hijack:</c> 换行跟 <c>- any:53</c>）里补上生效值要的那一项。
        /// ★ 只在<strong>条目末尾插一行</strong>，绝不整行替换父键 —— 那就是 run 25 的孤儿行。
        /// 返回插入所在行号；已含该项（或结构读不开）返回 -1，调用方按"已满足"处理。
        /// </summary>
        private static int BackfillSequenceItem(List<string> lines, int at, AuthorityRow row)
        {
            string want = SequenceWanted(row.Value);     // <c>[any:53]</c> ⇒ <c>any:53</c>
            int last = at;
            for (int i = at + 1; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                if (t.Length == 0)
                    continue;
                if (!t.StartsWith("-"))
                    break;
                last = i;
                if (t.Contains(want, StringComparison.Ordinal) ||
                    (want == "any:53" && t.Contains("0.0.0.0:53", StringComparison.Ordinal)))
                    return -1;                           // 已有 ⇒ 一个字节不动
            }
            string itemIndent = last > at
                ? LeadingSpaces(lines[last])
                : LeadingSpaces(lines[at]) + "  ";
            lines.Insert(last + 1, itemIndent + "- " + want);
            return last + 1;
        }

        /// <summary>生效值 <c>[any:53]</c> / <c>'any:53'</c> 里那个真正要比对的条目文本。</summary>
        private static string SequenceWanted(string value)
        {
            string s = value.Trim();
            if (s.StartsWith("["))
                s = s.TrimStart('[').TrimEnd(']');
            return YamlFlowScan.Unquote(s.Trim());
        }

        /// <summary>这一格的现值算不算"已经满足"（满足 ⇒ 连格式都不规整，一个字节不动）。</summary>
        private static bool RowSatisfied(AuthorityRow row, string currentValue) =>
            row.AcceptExisting != null
                ? row.AcceptExisting(currentValue)
                : string.Equals(currentValue, row.Value, StringComparison.Ordinal);

        /// <summary>
        /// ★【1.0.134 · 行内 dns 按档改写 → 1.0.135 行表驱动】<c>dns: {…}</c> 这一支。
        /// 行表与块写法<b>完全同一批行</b>（含折好用户覆盖的那些），
        /// 所以 1.0.134 留下的"行内订阅拿不到 dns-config.txt 的覆盖"这一格关掉了。
        ///
        /// 【不敢动就出声、而且全有或全无】<see cref="TryPatchInline"/> 判整行解析不开时
        ///   一条不改（含用户覆盖），并把用户那几格逐行记成"形状不允许"⇒
        ///   <see cref="DescribeOverrides"/> 那边同时看得见"档位键没改"与"N 项覆盖没落"。
        /// </summary>
        private static string EnsureInlineDnsLine(List<string> lines, int start,
                                                  IReadOnlyList<AuthorityRow> rows, List<RowWrite> writes)
        {
            if (!TryPatchInline(lines[start], rows, writes, out string patched,
                                out string replaced, out string inserted, out string why))
                return $"dns 行内写法一条未改（{why}）——fake-ip、档位 dns 键与用户覆盖都按订阅原文";

            lines[start] = patched;
            if (replaced.Length == 0 && inserted.Length == 0)
                return "dns 行内写法：档位键已满足，未改";
            var parts = new List<string>();
            if (replaced.Length > 0)
                parts.Add("改 " + replaced);
            if (inserted.Length > 0)
                parts.Add("补 " + inserted);
            return "dns 行内写法：" + string.Join("；", parts);
        }

        /// <summary>
        /// 顶层 <c>ipv6:</c> 那一格。★【1.0.135】"要不要写、写什么"从表里取，
        /// 本方法只管形状（已有键且值非空才整行替换；值为空的父键不动、但出声）。
        /// ★【1.0.39 · G7】这一格必须在 dns/tun <b>之前</b>落 —— mihomo 的
        ///   <c>parseIPV6</c>（<c>config.go:716/:1679-1682</c>）在关掉它时会把
        ///   <c>tun.inet6-address</c> 与 <c>dns.fake-ip-range6</c> 整个清空。
        /// ★ 档 0 表里是 <see cref="RowAction.Never"/> ⇒ 一个字节都不碰
        ///   （那是"与 1.0.69 逐字一致"的凭据，也是 1.0.129 对照 Verge 后确认的上游默认形态）。
        /// </summary>
        private static string ApplyTopRows(List<string> lines, AuthorityPlan plan)
        {
            // ★【Docs/96 · A 臂】这里从"改一格就 return"改成"逐格累加"：顶层现在有两行
            //   （ipv6 与 interface-name），旧写法只会落地第一行 —— 第二行会被静默跳过，
            //   而它正是"配置里没有这一格 ⇒ ApplyConfig 把出口清成空串"的修法。
            //   只有一行生效时输出与旧实现逐字相同（拼出来的仍是那一句）。
            var notes = new List<string>();
            foreach (AuthorityRow row in plan.Of(ConfigSection.Top))
            {
                if (row.Action == RowAction.Never)
                    continue;
                int at = FindTopLevelKey(lines, row.Key);
                if (at >= 0)
                {
                    string cur = ValueOf(lines[at]);
                    if (cur.Length == 0)
                    {
                        if (row.Owner == RowOwner.App &&
                            row.Key is "external-controller" or "allow-lan" or "bind-address")
                        {
                            RemoveIndentedChildren(lines, at);
                            lines[at] = row.Key + ": " + row.Value;
                            notes.Add($"顶层 {row.Key}:(块)→{row.Value}");
                            continue;
                        }
                        notes.Add($"顶层 {row.Key} 是块写法（值为空）未强制，档位按订阅原文");
                        continue;
                    }
                    if (RowSatisfied(row, cur))
                        continue;
                    lines[at] = row.Key + ": " + row.Value;
                    notes.Add($"顶层 {row.Key}:{Shorten(cur)}→{row.Value}");
                    continue;
                }

                if (row.Action == RowAction.PinIfPresent)
                    continue;

                // 插到"文件头注释 / 文档分隔符"之后，保持 YAML 可读且不破坏 ---。
                int insert = 0;
                while (insert < lines.Count)
                {
                    string t = lines[insert].Trim();
                    if (t.Length == 0 || t.StartsWith("#") || t == "---" || t == "...")
                        insert++;
                    else
                        break;
                }
                lines.Insert(insert, row.Key + ": " + row.Value);
                notes.Add($"顶层补 {row.Key}={row.Value}");
            }
            return string.Join("；", notes);
        }

        private static readonly string[] UnsafeTopKeys =
        {
            "external-controller-tls",
            "external-controller-unix",
            "external-controller-pipe",
            "external-controller-cors",
            "external-ui",
            "external-ui-url",
        };

        /// <summary>
        /// 移除可能把控制器/管理界面暴露到本机其它进程、局域网或外网的顶层键（含其缩进子块）。
        /// </summary>
        private static string StripUnsafeTopKeys(List<string> lines)
        {
            var removed = new List<string>();
            foreach (string key in UnsafeTopKeys)
            {
                while (true)
                {
                    int at = FindTopLevelKey(lines, key);
                    if (at < 0)
                        break;
                    RemoveIndentedChildren(lines, at);
                    lines.RemoveAt(at);
                    if (!removed.Contains(key))
                        removed.Add(key);
                }
            }
            return removed.Count > 0 ? "移除高危顶层键:" + string.Join(",", removed) : "";
        }

        /// <summary>移除顶层键行 <paramref name="at"/> 下方的缩进子行（以及紧随其后的空行不误删下一顶层键）。</summary>
        private static void RemoveIndentedChildren(List<string> lines, int at)
        {
            int next = at + 1;
            while (next < lines.Count)
            {
                string line = lines[next];
                if (line.Length == 0)
                {
                    int look = next + 1;
                    while (look < lines.Count && lines[look].Length == 0)
                        look++;
                    if (look < lines.Count && IsIndentedOrListItem(lines[look]))
                    {
                        lines.RemoveAt(next);
                        continue;
                    }
                    break;
                }
                if (IsIndentedOrListItem(line))
                {
                    lines.RemoveAt(next);
                    continue;
                }
                break;
            }
        }

        private static bool IsIndentedOrListItem(string line) =>
            line[0] == ' ' || line[0] == '\t' || line[0] == '-';

        /// <summary>
        /// <c>tun:</c> 段的写手。★【1.0.135 · 行表驱动】与 <see cref="EnsureDnsBlock"/> 同一张表：
        ///   <c>enable</c> 强制 false（executor 见 true 会建 wintun 设备，UWP 沙箱内必失败，
        ///   见 <see cref="ClashVpnPlugin"/> 步 7 的注释）、<c>dns-hijack</c> 必须含 <c>any:53</c>
        ///   （fake-ip 靠的就是这个劫持器）、档 2 补 <c>inet6-address</c>。
        ///   本方法不再出现 <c>ipv6Arm</c>／<c>Inet6FromPool</c> —— "这一档有没有这一格"与
        ///   "池 → 内核地址"的推导在 <see cref="AuthorityPlan.Capture"/> 里各只有一次。
        ///
        /// 【两条形状分支的老代码留着，各有各的理由】
        ///   · 完全没有 <c>tun:</c> ⇒ 补一个种子块（★【1.0.136】里面的 <c>mtu:</c> 一行
        ///     引用 <see cref="VpnPluginConfig.DefaultMtu"/>，不再是第二份字面量）；
        ///   · <c>tun: {…}</c> 整行解析不开（跨行流式最常见）⇒ 退回旧的两处正则。这里
        ///     <b>不能</b>什么都不做：enable 若写在本行，漏改就是内核去建 wintun、失败后隧道照装。
        ///     代价换成一句出声。
        ///
        /// 【★ 一处有意的行为变化】行内写法里 <c>enable</c> <b>缺键时不再补</b>：
        ///   表里这一格是 <see cref="RowAction.PinIfPresent"/>（mihomo 的 <c>RawTun.Enable</c> 默认
        ///   就是 false，补一行等于替订阅作者说话），块写法一直这么办，1.0.134 的行内那支却
        ///   用 <c>Align</c> 补了 —— 同一个决定两种写法，本批按表归一。
        ///   行为等价（不写 = 默认 false），差异只在"订阅作者的话里多了一行我们写的"。
        /// </summary>
        private static string EnsureTunBlock(List<string> lines, AuthorityPlan plan)
        {
            IReadOnlyList<AuthorityRow> rows = Rows(plan, ConfigSection.Tun);
            int start = FindTopLevelKey(lines, "tun");
            if (start >= 0 && IsInlineBlock(lines, start))
            {
                if (TryPatchInline(lines[start], rows, null, out string patched,
                                   out string replaced, out string inserted, out string why))
                {
                    lines[start] = patched;
                    if (replaced.Length == 0 && inserted.Length == 0)
                        return "tun 行内写法：enable/dns-hijack 已满足，未改";
                    var parts = new List<string>();
                    if (replaced.Length > 0)
                        parts.Add("改 " + replaced);
                    if (inserted.Length > 0)
                        parts.Add("补 " + inserted);
                    return "tun 行内写法：" + string.Join("；", parts);
                }

                // 整行解析不开 ⇒ 退回 1.0.134 之前的两处正则（见上面"两条形状分支"）。
                lines[start] = InlineRegex().Replace(lines[start], "enable: false");
                if (!lines[start].Contains("any:53") && !lines[start].Contains("0.0.0.0:53"))
                    lines[start] = HijackRegex().Replace(lines[start], "dns-hijack: [any:53]");
                return $"tun 行内写法只按旧正则改 enable/dns-hijack（{why}）";
            }
            if (start < 0)
            {
                if (lines.Count > 0 && lines[^1].Trim().Length > 0)
                    lines.Add("");
                lines.Add("tun:");
                lines.Add("    enable: " + Value(plan, ConfigSection.Tun, "enable", "false"));
                lines.Add("    stack: gvisor");
                lines.Add("    dns-hijack: " + Value(plan, ConfigSection.Tun, "dns-hijack", "[any:53]"));
                AuthorityRow? inet6 = plan.Find(ConfigSection.Tun, "inet6-address");
                if (inet6 != null && inet6.Action != RowAction.Never)
                    lines.Add("    inet6-address: " + inet6.Value);
                // ★【1.0.136 · 不再是字面量】这一格引用 VpnPluginConfig.DefaultMtu（1400 在 C# 侧
                //   因此只剩 VpnPluginConfig 一处）。
                //   【为什么不把它做成权威表的一格】生效的 MTU 不在 YAML 里，在
                //   <c>clash_bridge_start(cfg, mtu, …)</c> 的入参里（Go 侧 <c>core.go:164</c>
                //   只在 <c>mtu == 0</c> 时才回头看 <c>tun.mtu</c>，而 C# 传的是
                //   <c>_config.Mtu</c>，恒非 0）⇒ 这一格只是"让落盘的配置文本与接口实际值说同一件事"。
                //   进了权威表就会变成"改写订阅已有的 tun 块时顺手补一行 mtu"，
                //   而那一格从来没被要求过（Docs/75 §四）。
                //   【残余边界（明说没修）】profile 的 mtu 若被改成非缺省值（今天没有这个把手），
                //   这一行仍写缺省值，与实际接口 MTU 不同源 —— 桥侧以入参为准，所以不影响数据面。
                lines.Add("    mtu: " + VpnPluginConfig.DefaultMtu.ToString(
                    System.Globalization.CultureInfo.InvariantCulture));
                return "";
            }

            // 块写法：与 dns 段同一个落地器（enable 的"值为空 = 块父键"那一格在这里也只是不动、
            //   不再静默 —— 1.0.134 留下的"唯一没出声的代价格"就是它）。
            return ApplyRowsToBlock(lines, "tun", start, rows, null);
        }

        /// <summary>
        /// ★【1.0.135 · 写手的记账单位】权威表的一格落到配置里<b>的结果</b>。
        ///
        /// 【为什么需要它】"用户写在 <c>dns-config.txt</c> 的那几行到底有没有落地"这件事，
        ///   1.0.40 起是<b>覆盖那一路自己数</b>的（它自己写 YAML、自己计数、自己拼话术）。
        ///   现在写的人换成了块写手 / 行内写手（它们按整张表走，分不清哪一行是用户来的），
        ///   数的人必须换成读记账的 <see cref="DescribeOverrides"/> —— 否则"谁的话赢了"
        ///   这件事又要靠两边约定俗成，而那正是本批在收的债。
        ///
        /// 【一条纪律】写手对<b>每一行</b>留一条记录（含档位键），只有
        ///   <see cref="DescribeOverrides"/> 消费 <see cref="FromUser"/> 那几条；
        ///   形状类拒绝（<see cref="ShapeRefused"/>/<see cref="Stopped"/>）同时是
        ///   "这一格没落成"的唯一事实来源，措辞由这里拼，不由写手拼第二份。
        /// </summary>
        private readonly struct RowWrite
        {
            /// <summary>现值已满足／这一档不该写／缺键不补 ⇒ 一个字节没动。</summary>
            internal const int Satisfied = 0;

            /// <summary>整行替换。</summary>
            internal const int Replaced = 1;

            /// <summary>补写（块尾插行、块序列补条目、行内补键）。</summary>
            internal const int Inserted = 2;

            /// <summary>形状不允许：值为空的块父键、整行解析不开、压根没有 dns 块。</summary>
            internal const int ShapeRefused = 3;

            /// <summary>上游那一格没落成 ⇒ 这一格连带按订阅原文（锚点挂在它身上）。</summary>
            internal const int Stopped = 4;

            internal RowWrite(ConfigSection section, string key, bool fromUser, int kind, string reason)
            {
                Section = section;
                Key = key;
                FromUser = fromUser;
                Kind = kind;
                Reason = reason;
            }

            internal ConfigSection Section { get; }
            internal string Key { get; }

            /// <summary>这一格是用户在 <c>dns-config.txt</c> 写的，还是档位派生的。</summary>
            internal bool FromUser { get; }

            /// <summary>上面那五个常量之一。</summary>
            internal int Kind { get; }

            /// <summary>没落地时的理由（进"跳过 …"那一串；落地时为空串）。</summary>
            internal string Reason { get; }
        }

        /// <summary>
        /// ★【1.0.135 · 出声】把"用户那几行覆盖的结局"拼成快照里 <c>DNS覆盖=</c> 那一句。
        /// 措辞骨架沿用 1.0.40 的 <c>ApplyDnsOverrides</c>（<c>应用 N 项（跳过 …）</c> /
        /// <c>N 项均未应用：…</c> / <c>内核 dns 块未动（只有 NRPT 覆盖 N 项）</c> /
        /// <c>总闸关闭（dnsConfig=0）</c> / <c>无覆盖</c>），换掉的是<b>数的人</b>：
        ///   · 应用的条数 = <paramref name="dnsWrites"/> 里 <see cref="RowWrite.FromUser"/>
        ///     且真落了地的那些（块写手与行内写手各记各的，不再自己数）；
        ///   · "跳过"的两类来源在这里合流 —— 形状拒绝（写手说的）与<b>被权威表丢掉的</b>
        ///     （<see cref="AuthorityPlan.Discarded"/>，对照 Verge 的 <c>overridden</c>）。
        ///     以前只有前者，后者是硬编码在两处的 <c>if (key=="ipv6" &amp;&amp; arm&gt;=1)</c>；
        ///   · ★ 同值不再算丢弃（<c>DiscardList</c> 的判据），所以"跳过 ipv6"现在意味着
        ///     "配置里写的确实不是你要的那个值"。
        /// </summary>
        private static string DescribeOverrides(DnsConfig? dns, AuthorityPlan plan,
                                                IReadOnlyList<RowWrite> dnsWrites)
        {
            if (dns == null)
                return "总闸关闭（dnsConfig=0）";
            if (dns.IsEmpty)
                return dns.Rejected.Count > 0
                    ? $"0 项有效（{dns.Rejected.Count} 行被拒，见 channel=dns 日志）"
                    : "无覆盖";

            int applied = 0;
            int nrptOnly = 0;
            var skipped = new List<string>();

            foreach (RowWrite w in dnsWrites)
            {
                if (!w.FromUser)
                    continue;                       // 档位派生的那些由块/行内写手自己出声
                if (w.Kind == RowWrite.Replaced || w.Kind == RowWrite.Inserted)
                {
                    applied++;
                    continue;
                }
                skipped.Add($"{w.Key}({w.Reason})");
            }
            foreach (DiscardedOverride d in plan.Discarded)
                skipped.Add($"{d.Key}({d.Reason})");
            foreach (DnsEntry e in dns.Entries)
            {
                if (e.Key == "nrpt-dns")
                    nrptOnly++;                     // 只给 NRPT，不进 YAML
            }

            string nrptPart = nrptOnly > 0 ? $"，nrpt-dns→NRPT×{nrptOnly}" : "";
            string rejectedPart = dns.Rejected.Count > 0 ? $"，另拒 {dns.Rejected.Count} 行" : "";
            if (applied == 0 && skipped.Count == 0)
            {
                // 只有 NRPT 覆盖 ⇒ 内核那份一个字都不该动（1.0.40 起就是这一句）。
                if (nrptOnly > 0)
                    return $"内核 dns 块未动（只有 NRPT 覆盖 {nrptOnly} 项）" + rejectedPart;
                // ★ 一条没落、一条也没被丢 ⇒ 用户写的值与生效值<b>本来就是同一个值</b>
                //   （<c>DiscardList</c> 的"同值不算丢弃"）。旧写法在这种场合说"均未应用"，
                //   读的人会以为覆盖没生效 —— 而配置里就是他写的那一句。
                return $"全部 {dns.Entries.Count} 项与生效值一致（无需改动）" +
                       nrptPart + rejectedPart;
            }
            return applied == 0
                ? $"{dns.Entries.Count} 项均未应用" +
                  (skipped.Count > 0 ? $"：{string.Join("、", skipped)}" : "") + nrptPart + rejectedPart
                : $"应用 {applied} 项" +
                  (skipped.Count > 0 ? $"（跳过 {string.Join("、", skipped)}）" : "") +
                  nrptPart + rejectedPart;
        }

        /// <summary>
        /// 行内整行不敢动 ⇒ 把<b>用户</b>那几格逐条记成形状拒绝（档位键的"没改"已经在
        /// <see cref="EnsureInlineDnsLine"/> 的返回值里说了，这里只管覆盖那一路要数的）。
        /// </summary>
        private static void AddInlineRefusal(List<RowWrite> writes, IReadOnlyList<AuthorityRow> rows,
                                             string why)
        {
            foreach (AuthorityRow row in rows)
            {
                if (!row.FromUser)
                    continue;
                writes.Add(new RowWrite(row.Section, row.Key, true, RowWrite.ShapeRefused,
                                        $"行内整行未改（{why}）"));
            }
        }

        /// <summary>
        /// ★【1.0.135 · 权威键表】把 <c>dns-config.txt</c> 里<b>用户原文</b>的那一条值，
        /// 转成要写进 YAML 的形态。这是 1.0.40 起 <see cref="ApplyDnsOverrides"/> 内部那段
        /// if/else 的原样搬出 —— 搬出来是为了让它只有<b>一个</b>调用者可以拿到：
        /// <see cref="AuthorityPlan"/> 折叠用户覆盖时（<c>Fold</c>）与判定"这个覆盖到底有没有
        /// 被丢掉"时（<c>SameOverrideValue</c>）必须走同一个转换，否则"界面说应用了、
        /// 配置里却是另一种写法"这类分歧会重新长出来。
        ///
        /// 【<c>fake-ip-range6</c> 为什么写生效池而不是用户原文】1.0.129 起的单源纪律：
        ///   include 路由与 <c>tun.inet6-address</c> 都由生效池推出，DNS 池若用用户原文
        ///   （可能没归一、可能是 <c>::0/64</c> 那种等价写法）就多出第二个来源。
        ///   调用方已经把 dns-config 的 <c>fake-ip-range6</c> 折进 <paramref name="ipv6FakeRange"/>，
        ///   所以这里返回生效池并不丢用户的话 —— 它就是用户那句话的归一形。
        /// </summary>
        internal static string FormatOverrideValue(string key, string userValue, string ipv6FakeRange)
        {
            if (key == "fake-ip-range6")
                return ipv6FakeRange;
            if (key == "enhanced-mode")
                return "fake-ip";       // 只放行 fake-ip 是 DnsConfig.Validate 的闸门，写不出别的
            if (key == "ipv6" || key == "prefer-h3")
                return DnsConfig.ParseBool(userValue, out bool b) ? (b ? "true" : "false") : "";
            if (DnsConfig.IsListKey(key))
                return DnsConfig.ToInlineList(userValue);
            return userValue;
        }

        /// <summary>
        /// ★【1.0.135 · 出声的分界线】用户写的这一条与生效值<b>是不是同一个值</b>。
        /// 一致 ⇒ 没有东西被丢掉 ⇒ <see cref="AuthorityPlan.Discarded"/> 不收它（快照里别
        /// 喊"跳过了 ipv6"，其实配置里就是他要的值）；不一致 ⇒ 必须喊。
        /// v6 池按归一形比（<c>fd66:6:6600::0/64</c> 与 <c>fd66:6:6600::/64</c> 是同一个池）。
        /// </summary>
        internal static bool SameOverrideValue(
            string key, string userValue, string effectiveValue, string ipv6FakeRange)
        {
            if (key == "fake-ip-range6")
                return SameV6Pool(userValue, effectiveValue.Length == 0 ? ipv6FakeRange : effectiveValue);
            string ours = FormatOverrideValue(key, userValue, ipv6FakeRange);
            return ours.Length > 0 && string.Equals(ours, effectiveValue, StringComparison.Ordinal);
        }

        /// <summary>
        /// 由 fake-ip v6 池推出内核栈自己的 v6 地址（网络号 +1，/126）。
        /// 例：<c>fdfe:dcba:9876::/64</c> → <c>fdfe:dcba:9876::1/126</c>。
        /// 池值已经过 <see cref="LocalSettings.TryNormalizeV6Prefix"/> 归一；这里再兜一次底。
        /// ★【1.0.135】<c>internal</c>：<see cref="ConfigAuthority"/> 的 tun 行要算同一个值，
        ///   而"池 → 内核地址"这条推导只许有一份。
        /// </summary>
        internal static string Inet6FromPool(string pool)
        {
            if (!LocalSettings.TryNormalizeV6Prefix(pool, out string normalized))
                normalized = LocalSettings.DefaultIpv6FakeRange;

            string network = normalized.Substring(0, normalized.IndexOf('/'));
            byte[] bytes = System.Net.IPAddress.Parse(network).GetAddressBytes();
            for (int i = bytes.Length - 1; i >= 0; i--)
            {
                if (++bytes[i] != 0)
                    break;
            }
            return $"{new System.Net.IPAddress(bytes)}/126";
        }

        /// <summary>
        /// 订阅里的 <c>fake-ip-range6</c> 是否就是生效池（按归一形比较，避免
        /// <c>fd66:6:6600::0/64</c> 与 <c>fd66:6:6600::/64</c> 被当成不同值）。
        /// 归一失败（非 ULA / 畸形）一律判"不同"—— 那种值不能当路由与内核地址的来源。
        /// ★【1.0.135】<c>internal</c>：<see cref="ConfigAuthority"/> 的 <c>fake-ip-range6</c>
        ///   行（<c>AcceptExisting</c> 与 <see cref="SameOverrideValue"/>）要用<b>同一个</b>判据 ——
        ///   块写法、行内写法和"这条覆盖算不算被丢掉"三处若各写一份归一比较，
        ///   就会出现"配置里改了、快照说没改"这类分歧。
        /// </summary>
        internal static bool SameV6Pool(string subscriptionValue, string effectivePool) =>
            LocalSettings.TryNormalizeV6Prefix(subscriptionValue, out string normalized) &&
            string.Equals(normalized, effectivePool, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// ★【1.0.48】把 <c>proxy-groups</c> 里 <b>url-test</b> 组的 <c>tolerance</c> 提到极大值
        /// ⇒ <b>只测速、不换节点</b>。
        ///
        /// 【为什么需要它 —— 2026-10-18 实测出来的真问题】
        ///   订阅给的组是（实测原文）：
        ///   <c>{ name: 星链机场, type: url-test, proxies: [32 个节点], url: 'http://www.gstatic.com/generate_204',
        ///   interval: 300, lazy: false, tolerance: 30 }</c>
        ///   <c>tolerance</c> 的语义（mihomo 官方）：<b>新节点比当前节点快出这个毫秒数才切</b>。
        ///   30ms 的容差在 32 个节点、延迟普遍 200~500ms 的池子里 = <b>几乎每轮都切</b>。
        ///   实测后果：<b>出口 IP 每 5 分钟在德国/印度/俄罗斯/美国之间跳</b>
        ///   （实测取到过 85.209.48.141 / 115.187.16.7 / 45.90.216.242 / 107.150.1.135）。
        ///   出口 IP 乱跳的直接后果是 Cloudflare / OpenAI 的风控把连接打成 challenge：
        ///   <c>chatgpt.com</c> 返回 <c>403</c> + <c>Cf-Mitigated: challenge</c>，
        ///   页面表现就是"<b>连了一半</b>"（TCP/TLS 都通，HTTP 层被拦）。
        ///   ⇒ <b>IP 稳定是风控通过的前提</b>，而"稳定"只能靠"不自动换节点"拿到。
        ///
        /// 【★ 为什么不用 tolerance=0 或改组类型】
        ///   · <c>tolerance: 0</c> = 严格跟最低延迟 ⇒ <b>换得更勤</b>，正好相反。
        ///   · 改成 <c>type: select</c> = 不再自动测速 ⇒ <b>延迟列全空</b>，
        ///     反而丢了"只测速"这件事（用户要的就是测速照做、节点不动）。
        ///   ⇒ 把 tolerance 抬到"实际不可能达到"的量级，是<b>唯一同时满足两个要求</b>的改法：
        ///     <b>测速照常进行</b>（history 一直更新，UI 的 delay 列照常有值），
        ///     <b>但永远不会因为延迟差而切换</b>。
        ///
        /// 【★ 取值 999999 的理由】mihomo 判定是"新节点快出 tolerance 毫秒才切"，
        ///   实测节点延迟在 0~1760ms 量级，999999ms（≈16.6 分钟）远大于任何真实差值
        ///   ⇒ 等价于"永不自动切换"，但仍走同一条测速路径（不改变内核行为形态，只改阈值）。
        ///
        /// 【★ 改写范围：只动 url-test 组的 tolerance】
        ///   · <c>fallback</c> 组是"当前节点挂了才换"（顺序敏感），那个语义<b>正是我们要的</b>，不动。
        ///   · <c>select</c> 组不测速，没有 tolerance 键，不动。
        ///   · 只在<b>行内流式</b>的组定义里替换（订阅的写法就是行内），
        ///     块写法（<c>- name: x</c> 换行 <c>  type: url-test</c>）另有一支处理。
        /// </summary>
        /// <summary>
        /// ★【1.0.75 纠偏】块写法组的边界判据。
        ///
        /// 旧写法是"往下扫到<b>任何</b>以 <c>- </c> 开头的行就停"，本意是"到下一个组为止"。
        /// 但块写法的组长这样：
        /// <code>
        ///   - name: 美国自动
        ///     type: url-test
        ///     proxies:
        ///       - 🇺🇸 01        ← 也是 "- " 开头，可它是<b>本组的成员行</b>
        ///       - 🇺🇸 02
        ///     tolerance: 30
        /// </code>
        /// <c>type:</c> 行往下第一眼就撞见 <c>proxies:</c> 里的成员行，于是 break，
        /// <c>tolerance</c> 永远扫不到 —— 实测这份订阅的块写法组到内核里仍是
        /// <c>tolerance: 30</c>，出口 IP 照跳（1.0.35 那次"锁死切换"对块写法<b>从未生效</b>）。
        ///
        /// 【新判据】真正的"下一个组"是<b>与本组列表项同一列</b>（或更左）的 <c>- </c>；
        ///   更深的是本组内部的成员/子键，continue 越过去。
        ///   本组列表项在哪一列，由 <c>type:</c> 行<b>往上</b>找第一个更左的 <c>- </c> 得出
        ///   —— 与 <see cref="ChildIndent"/> 同一思路：缩进是订阅给的，不写死。
        /// ★ 判不出列（向上找不到更左的 <c>- </c>）就<b>整组不动</b>：
        ///   这里宁可漏改一条 tolerance，也不能把 YAML 改坏（run 25 的教训见
        ///   <see cref="InjectAppSplitRules"/> 注释：改坏 YAML 的代价是"内核没起来但隧道照装"）。
        /// </summary>
        /// <returns>本次锁定/补写的 tolerance 行数（诊断与离线测试用）。</returns>
        internal static int LockUrlTestTolerance(List<string> lines)
        {
            const string locked = "999999";
            int touched = 0;

            int start = FindTopLevelKey(lines, "proxy-groups");
            if (start < 0)
                return 0;

            int end = EndOfBlock(lines, start);

            for (int i = start + 1; i < end; i++)
            {
                string line = lines[i];
                if (line.Trim().Length == 0)
                    continue;

                // 块写法的组：`- name: x` 之后才是 `type: url-test` 等子键。
                // ★ 必须先判"这一行是不是 type 行"，否则块写法会被下面的行内分支抢走
                //   （块写法的 type 行内容也是 "type: url-test"，Contains 一样成立），
                //   而它的 tolerance 在**另一行** ⇒ 行内分支找不到、块分支又进不去 ⇒ 漏改。
                if (line.TrimStart().StartsWith("type:") ||
                    line.TrimStart().StartsWith("type :"))
                {
                    if (!line.Contains("url-test"))
                        continue;

                    int typeCol = LeadingSpaces(line).Length;

                    // ① 定界：本组列表项的 "- " 在哪一列、在哪一行（向上找第一个比 type 行更左的）。
                    int itemCol = -1;
                    int itemLine = -1;
                    for (int k = i - 1; k > start; k--)
                    {
                        string up = lines[k].TrimStart();
                        if (!(up.StartsWith("- ") || up == "-"))
                            continue;
                        int col = LeadingSpaces(lines[k]).Length;
                        if (col < typeCol) { itemCol = col; itemLine = k; break; }
                    }
                    if (itemCol < 0)
                        continue;   // 定不了界就整组不动（见上面那条"宁可漏改"）

                    // ② 先往<b>上</b>看：有的订阅把 tolerance 写在 type 之前
                    //   （`- name / tolerance / type / proxies`）。这一条必须查，
                    //   否则下面只会往下找 → 找不到 → 补一行 → <b>同一个映射里两个 tolerance 键</b>，
                    //   而 yaml.v3 对重复键是<b>直接报错</b>的 —— 那就是"改坏 YAML"，
                    //   代价见 InjectAppSplitRules 的注释（内核起不来但隧道照装）。
                    int tol = -1;
                    for (int k = i - 1; k > itemLine; k--)
                    {
                        string t = lines[k].Trim();
                        if (t.StartsWith("tolerance:")) { tol = k; break; }
                    }

                    // ③ 在本组的区间内找 tolerance；没有就在 type 行同缩进<b>补一行</b>。
                    //    补这行是有原因的：mihomo 的 url-test 默认 tolerance = 0，
                    //    等于"只要有人更快就切"，比 30 更糟；订阅里不写这个键的组
                    //    以前会被整个跳过，行为上就是"这份订阅没被锁过"。
                    if (tol < 0)
                    {
                        for (int j = i + 1; j < end; j++)
                        {
                            string raw = lines[j];
                            string t = raw.Trim();
                            if (t.Length == 0)
                                continue;

                            bool isDash = t.StartsWith("- ") || t == "-";
                            if (isDash && LeadingSpaces(raw).Length <= itemCol)
                                break;                      // 这才是下一个组
                            if (isDash)
                                continue;                   // ★ 本组的成员行，越过（旧写法在这里 break ⇒ 漏改）

                            // 比本组列表项还左的非空行 = 这块已经结束（理论上 EndOfBlock 已挡）
                            if (!isDash && LeadingSpaces(raw).Length <= itemCol && t.Contains(':'))
                                break;

                            if (t.StartsWith("tolerance:"))
                            {
                                tol = j;
                                break;
                            }
                        }
                    }

                    if (tol >= 0)
                    {
                        lines[tol] = KeyLine(lines[tol], "tolerance", locked);
                        touched++;
                    }
                    else
                    {
                        lines.Insert(i + 1, LeadingSpaces(line) + "tolerance: " + locked);
                        touched++;
                        end++;   // 插了一行，块尾要跟着挪，否则后续循环少扫一行
                    }
                    continue;
                }

                // ① 行内流式：`- { name: x, type: url-test, ..., tolerance: 30 }`
                if (line.Contains("type: url-test") || line.Contains("type:url-test"))
                {
                    if (line.Contains("tolerance:"))
                    {
                        lines[i] = ToleranceRegex().Replace(line, "tolerance: " + locked);
                        touched++;
                    }
                    else
                    {
                        // 没有 tolerance 键 ⇒ 补一个（插在行尾的 " }" 之前）。
                        int close = line.LastIndexOf('}');
                        if (close > 0)
                        {
                            string head = line.Substring(0, close).TrimEnd();
                            string tail = line.Substring(close);
                            lines[i] = head + ", tolerance: " + locked + " " + tail;
                            touched++;
                        }
                    }
                    continue;
                }
            }
            return touched;
        }

        /// <summary>
        /// ★【1.0.75 · 空壳不拨号】这份配置<b>能不能真把流量送出去</b>？
        /// 能就回空串；不能就回一句可直接给用户/日志看的理由。
        ///
        /// 【为什么必须有这一条】安卓版在这一点上是<b>硬失败</b>的：
        ///   <c>ClashService.kt</c> 的启动流程是
        ///   <c>try { Clash.start() } catch (e: Exception) { reason = e.message }
        ///   finally { withContext(NonCancellable) { stopSelf() } }</c> ——
        ///   配置不可用就<b>把服务停掉并带上原因</b>，绝不"先接着，回头再说"。
        ///   我们以前相反：订阅正文读不到就回落内置兜底（那份兜底里<b>一个节点都没有</b>），
        ///   于是平台侧是一条<b>状态 Connected、却没有任何出站能承接流量</b>的隧道 ——
        ///   用户看到的"空回环连接"就是它：面板显示已连接、图标是盾、可哪儿都打不开，
        ///   而健康哨兵要 30s×10 轮才兜住（memory「Never hog the machine's network」）。
        ///   隧道期间的 0.0.0.0/0 没有内核承接就是黑洞（run 25 原话），
        ///   所以"连接成功但配置是空的"比"连接失败"更贵。
        ///
        /// 【判据：有没有可用的<b>出站</b>，不是有没有文件】
        ///   · <c>proxies:</c> 段里至少一条<b>列表项</b>（缩进判据同
        ///     <see cref="FindTopLevelKey"/>/<see cref="EndOfBlock"/>：嵌套子列表不算条目）；
        ///     行内写法（flow 列表 / 锚点 / <c>!include</c>）写在键行冒号后面 ——
        ///     这种形态数不清，但<b>一律放行</b>，见下面"假阳性危险"；
        ///   · 或者 <c>proxy-providers:</c> 段非空 —— 那种订阅的节点由内核自己拉，
        ///     行数上看不出来，不能误杀；
        ///   · 内置兜底那份是 JSON（首字符 <c>{</c>），里面没有 <c>"proxies"</c> ⇒ 不可用。
        ///
        /// 【★ 判据本身失败时一律放行】返回空串 = "不拦"。这里<b>假阴性是安全的、
        ///   假阳性是危险的</b>：判据抛异常就拒绝连接，等于把"我们解析不懂的订阅格式"
        ///   变成"用户连不上网"。宁可放过一个空壳（还有 failFast 那条内核启动失败兜着），
        ///   也不能拦掉一份能用的订阅。
        /// </summary>
        internal static string ReasonIfNoOutbound(string config)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(config))
                    return "交给内核的配置是空的";

                string trimmed = config.TrimStart();

                // ① 内置兜底（JSON）：没有 proxies 数组就是零出站。
                if (trimmed.StartsWith("{"))
                    return config.Contains("\"proxies\"")
                        ? ""
                        : "内置兜底配置不含任何节点（订阅正文缺失或读失败）";

                string[] lines = config.Replace("\r\n", "\n").Split('\n');
                // BOM 会让第一行的键匹配不上（<see cref="FindTopLevelKey"/> 按零缩进精确匹配），
                // 而"匹配不到 proxies"在这里是<b>拒绝连接</b>的判据 —— 先把它摘掉。
                if (lines.Length > 0 && lines[0].Length > 0 && lines[0][0] == '\uFEFF')
                    lines[0] = lines[0].Substring(1);

                int start = FindTopLevelKey(new List<string>(lines), "proxies");
                if (start >= 0)
                {
                    // 行内写法：flow 列表、YAML 锚点、<c>!include</c> 全把内容写在键行冒号后面。
                    // 这些形态<b>数不清条目，但"数不清"绝不等于"没有"</b> ——
                    // 只要冒号后有真内容就放行（拦掉一份能用的订阅比放过一个空壳严重得多）。
                    if (InlineAfterKey(lines[start]).Length > 0) return "";

                    int end = EndOfBlock(new List<string>(lines), start);
                    int itemCol = -1;
                    for (int i = start + 1; i < end; i++)
                    {
                        string t = lines[i].Trim();
                        if (t.Length == 0 || t.StartsWith("#")) continue;
                        int col = LeadingSpaces(lines[i]).Length;
                        bool isDash = t.StartsWith("- ") || t == "-" || t.StartsWith("-\t");
                        if (!isDash) continue;
                        if (itemCol < 0) itemCol = col;
                        if (col != itemCol) continue;              // 更深的是节点自己的子列表
                        // 到这儿就放行：本判据问的是"<b>有没有</b>条目"，
                        // 不是"能不能数出节点名"（数名字是 SubscriptionView 的活）。
                        // 只写 <c>-</c> 把 name 换到下一行的合法写法不能当空。
                        return "";
                    }
                }

                // ② proxy-providers：节点由内核运行时拉取，行数上看不见，放行。
                List<string> all = new(lines);
                int pp = FindTopLevelKey(all, "proxy-providers");
                if (pp >= 0 && InlineAfterKey(all[pp]).Length > 0)
                    return "";
                if (pp >= 0)
                {
                    int ppEnd = EndOfBlock(all, pp);
                    for (int i = pp + 1; i < ppEnd; i++)
                    {
                        string t = all[i].Trim();
                        if (t.Length == 0 || t.StartsWith("#")) continue;
                        return "";     // 段里有任何内容就按"有节点来源"处理
                    }
                }

                return start < 0
                    ? "配置里没有 proxies 段（一个可用出站都没有）"
                    : "配置的 proxies 段是空的（0 个节点）";
            }
            catch
            {
                // 判据自己出错 ⇒ 不拦（见上条"假阴性安全、假阳性危险"）。
                return "";
            }
        }

        /// <summary>
        /// 键行冒号后面的<b>行内内容</b>：flow 列表（<c>[{name: A}]</c>）、空列表（<c>[]</c>/<c>{}</c>）、
        /// YAML 锚点（<c>*base</c>）、外部引入（<c>!include x.yaml</c>）、尾注（<c># …</c>）都写在这里。
        /// 纯键行（冒号后什么都没有，或只有一个注释/空集合）返回空串。
        /// 给 <see cref="ReasonIfNoOutbound"/> 用：它只需要知道"冒号后面到底有没有东西"。
        /// </summary>
        private static string InlineAfterKey(string line)
        {
            int c = line.IndexOf(':');
            if (c < 0 || c + 1 >= line.Length) return "";
            string rest = line.Substring(c + 1).Trim();
            if (rest.Length == 0 || rest.StartsWith("#")) return "";
            if (rest is "[]" or "{}") return "";
            return rest;
        }

        /// <summary>
        /// ★【1.0.35 · G9 应用分流】把 <see cref="AppSplit"/> 名单转成
        /// <c>PROCESS-NAME</c> / <c>PROCESS-PATH</c> 规则，<b>插到订阅 <c>rules:</c> 的最前面</b>。
        ///
        /// 【为什么插在开头】mihomo 是<b>第一条命中即停</b>（<c>tunnel/tunnel.go</c> 的
        ///   <c>match()</c> 按顺序遍历 <c>Rules</c>），而订阅末尾恒有一条兜底
        ///   （<c>MATCH</c> 或 <c>GEOIP/…</c> 序列）。插在末尾等于永远轮不到。
        ///
        /// 【为什么单引号包住整条规则】照抄订阅自己的写法（实测
        ///   <c>.local/config.yaml:52</c> 是 <c>    - 'DOMAIN,xxx,DIRECT'</c>，四空格缩进 + 单引号）。
        ///   单引号标量里 <c>\</c> 是字面量，不做转义处理 ⇒ Windows 路径
        ///   <c>C:\Program Files\...\x.exe</c> 能原样进规则；
        ///   而 <see cref="AppSplit.IsSafeToken"/> 已经挡掉了 <c>'</c>，不存在提前闭合引号的可能。
        ///
        /// 【缩进从订阅的第一条规则行取，不写死】订阅有两派写法（四空格 / 两空格），
        ///   写死会把 YAML 改成另一个层级 —— 与 <see cref="EnsureDnsBlock"/> 里
        ///   <c>ChildIndent</c> 同一个理由。
        ///
        /// ★【三种"不注入"都要把原因交回调用方】没有 <c>rules:</c> 块、
        ///   <c>rules:</c> 是行内流式写法（<see cref="IsInlineBlock"/>）、块里一条子项都没有 ——
        ///   前两种改下去就是拿 YAML 冒险（run 25 的 <c>yaml: line 576</c> 教训：
        ///   改坏 YAML 的代价是"内核没起来但隧道照装"的整机黑洞），
        ///   第三种说明这份配置本来就不完整。三档一律<b>宁可漏改</b>，
        ///   但必须让 <c>note</c> 说明白，界面与日志里看得见"名单写了却没生效"。
        /// </summary>
        private static void InjectAppSplitRules(List<string> lines, AppSplit? split, out string note)
        {
            note = "无名单，rules 未动";
            if (split == null || split.IsEmpty)
                return;

            int ruleCount = split.Rules.Count;
            int badCount = split.Rejected.Count;

            int start = FindTopLevelKey(lines, "rules");
            if (start < 0)
            {
                note = DescribeSkip(ruleCount, badCount, "配置里没有 rules 块");
                return;
            }
            if (IsInlineBlock(lines, start))
            {
                note = DescribeSkip(ruleCount, badCount, "rules 是行内流式写法，不动它");
                return;
            }

            int end = EndOfBlock(lines, start);

            int firstItem = -1;
            for (int i = start + 1; i < end; i++)
            {
                if (lines[i].TrimStart().StartsWith("-"))
                {
                    firstItem = i;
                    break;
                }
            }
            if (firstItem < 0)
            {
                note = DescribeSkip(ruleCount, badCount, "rules 块里没有任何条目");
                return;
            }

            string indent = LeadingSpaces(lines[firstItem]);
            IList<string> rules = split.ToMihomoRules();

            // 倒序插入同一个位置 = 正序排在订阅规则之前（List.Insert 会把已插入的下推）。
            for (int k = rules.Count - 1; k >= 0; k--)
                lines.Insert(start + 1, indent + "- '" + rules[k] + "'");

            int nameCount = 0;
            int pathCount = 0;
            foreach (AppSplitRule r in split.Rules)
            {
                if (r.Kind == "path") pathCount++;
                else nameCount++;
            }

            note = $"注入 {rules.Count} 条（PROCESS-NAME×{nameCount}, PROCESS-PATH×{pathCount}）" +
                   (badCount > 0 ? $"，畸形 {badCount} 行已忽略" : "");
        }

        /// <summary>没注入时的原因句式，把"名单有几条、几行畸形"一起带上，界面直接显示。</summary>
        private static string DescribeSkip(int ruleCount, int badCount, string reason) =>
            $"{ruleCount} 条未注入：{reason}" + (badCount > 0 ? $"（另有畸形 {badCount} 行）" : "");

        /// <summary>
        /// 这一行是不是"行内流式"写法 —— 即 <c>dns: {a: 1, b: 2}</c> / <c>tun: {enable: true}</c>。
        ///
        /// ★【1.0.134】判据换成"<b>冒号右边去掉尾注释还剩内容</b>"：
        ///   旧判据直接看冒号右边，于是 <c>dns: # 订阅说明</c> 这种"键行带注释、子键在下面"的
        ///   块写法被当成行内 ⇒ <see cref="EnsureDnsBlock"/> 整块不改。这不是假想：
        ///   机场订阅里 <c>dns:</c> 后面跟注释是常见写法，而它掉进的正是下面那条静默分支。
        ///
        /// ★【1.0.134】行内写法不再是"整块放弃"：档位关键键交给
        ///   <see cref="TryPatchInline"/> 定向改（只碰白名单键、只在整行解析得开时才动）。
        ///   块写法里"值为空的键 = 块序列/块映射的父键"那种孤儿行危险在行内不存在
        ///   —— 行内每个值都在同一行上，改的只是值文本或往 <c>}</c> 前插一段。
        /// </summary>
        private static bool IsInlineBlock(List<string> lines, int start) =>
            TopLevelValueOf(lines[start]).Length > 0;

        /// <summary>
        /// 顶层键行冒号右边的值，去掉<b>行尾注释</b>（顶层、引号外的 <c> #…</c>）后 Trim。
        /// 与 <see cref="ValueOf"/> 的分工：<c>ValueOf</c> 只管"有没有值"的粗判（块写法路径用，
        /// 那里多带一段注释只会让判据走"不改"那一侧，安全）；这里给行内判据与行内改写器用，
        /// 必须把 <c>… } # 注释</c> 摘干净才能找到 <c>}</c>。
        /// </summary>
        private static string TopLevelValueOf(string line)
        {
            int colon = line.IndexOf(':');
            if (colon < 0)
                return "";
            string rest = line.Substring(colon + 1);
            int cut = YamlFlowScan.IndexCommentOutside(rest);
            if (cut >= 0)
                rest = rest.Substring(0, cut);
            return rest.Trim();
        }

        /// <summary>行内流式映射里的一段：键（去掉引号）+ 值在<b>原行</b>里的绝对区间。</summary>
        private readonly struct InlineSegment
        {
            internal readonly string Key;
            internal readonly int ValueStart;
            internal readonly int ValueEnd;

            internal InlineSegment(string key, int valueStart, int valueEnd)
            {
                Key = key;
                ValueStart = valueStart;
                ValueEnd = valueEnd;
            }
        }

        /// <summary>
        /// ★【1.0.134 · 行内 dns 按档改写 → 1.0.135 行表驱动】行内流式映射的定向改键器（唯一一份）。
        ///
        /// 【为什么必须有这一支】<c>dns: {enhanced-mode: redir-host, …}</c> 是机场订阅的常见写法。
        ///   1.0.133 及以前这一支是 <c>return ""</c>（整块不改、且不出声），于是这类订阅拿的是
        ///   <b>另一套数据面</b>：<c>redir-host</c> 下应用连真 IP，而本机三个国内解析器
        ///   对 www.google.com 给污染答案（Docs/08 §9 的 run 24 实测），域名流量必死；
        ///   档 1 的 AAAA 封堵、档 2 的 v6 池同源也一起落空，而快照上看不出任何异常。
        ///
        /// 【三条安全边界】代价的算法同 run 25（改坏 YAML ⇒ 内核起不来但隧道照装 ⇒ 整机黑洞）：
        ///   · <b>整行解析得开才动</b>：花括号不在本行闭合（跨行流式）、引号不闭合、
        ///     某段不是 <c>key: value</c>（流式里 <c>enable:true</c> 无空格是<b>一个标量</b>，不是键值对）
        ///     ⇒ 一条不改，把理由回给调用方出声；
        ///   · 只碰<b>表里有的</b>键（= 白名单），其余段<b>逐字保留</b>（含值里的括号与引号）；
        ///   · 改值只替换"冒号右边那段"，键名、缩进、分隔符、<c>}</c> 后的注释都不动。
        ///
        /// 【全有或全无】解析类失败是行级的（每一行都会撞同一个 <paramref name="why"/>）
        ///   ⇒ 一条不落地退回原文。<paramref name="writes"/> 非 null 时把用户那几格逐条记成拒绝，
        ///   这样"档位键没改"与"N 项覆盖没落"在快照里同时看得见。
        ///   表里一个键只有一行（<c>Fold</c> 就地替换、<c>AppendUserOnlyRows</c> 只补表里没有的），
        ///   所以不存在 1.0.134 那版"pins 里重复的键按后写的赢"这种约定。
        /// </summary>
        /// <param name="writes">逐行记账（<c>dns</c> 段传列表，<c>tun</c> 段传 null：白名单全是 dns 键，
        ///   覆盖那一路没有要数的人）。</param>
        /// <param name="patched">改写后的整行（失败时是原文）。</param>
        /// <param name="replaced">改值的键，形如 <c>enhanced-mode:redir-host→fake-ip</c>，顿号分隔。</param>
        /// <param name="inserted">补写的键，形如 <c>ipv6=true</c>，顿号分隔。</param>
        /// <param name="why">不敢动的理由（<paramref name="replaced"/>/<paramref name="inserted"/> 为空时看它）。</param>
        /// <returns>整行解析得开（哪怕一条都没改）= true。</returns>
        private static bool TryPatchInline(string line, IReadOnlyList<AuthorityRow> rows,
                                           List<RowWrite>? writes,
                                           out string patched, out string replaced,
                                           out string inserted, out string why)
        {
            patched = line;
            replaced = "";
            inserted = "";
            why = "";
            var rep = new List<string>();
            var ins = new List<string>();

            foreach (AuthorityRow row in rows)
            {
                if (row.Action == RowAction.Never)
                    continue;           // 这一档不该有这一格（表说的，这里不再判一次档位）
                if (!TryApplyInlineRow(ref patched, row, out int kind, out string note, out why))
                {
                    patched = line;   // 一条不落地退回原文
                    replaced = "";
                    inserted = "";
                    if (writes != null)
                        AddInlineRefusal(writes, rows, why);
                    return false;
                }
                if (kind == RowWrite.Replaced)
                    rep.Add(note);
                else if (kind == RowWrite.Inserted)
                    ins.Add(note);
                writes?.Add(new RowWrite(row.Section, row.Key, row.FromUser, kind, ""));
            }

            replaced = string.Join("、", rep);
            inserted = string.Join("、", ins);
            return true;
        }

        /// <summary>
        /// 往一行上落<b>表里的一格</b>。<paramref name="kind"/> 直接用
        /// <see cref="RowWrite"/> 的那几个常量：
        ///   <see cref="RowWrite.Satisfied"/> = 不动（已满足／"缺才补"撞见订阅自己写的值／
        ///   <see cref="RowAction.PinIfPresent"/> 缺键不补），
        ///   <see cref="RowWrite.Replaced"/> = 改值，<see cref="RowWrite.Inserted"/> = 补键；
        /// 返回 false = 整行不敢动（理由在 <paramref name="why"/>）。
        /// </summary>
        private static bool TryApplyInlineRow(ref string line, AuthorityRow row, out int kind,
                                              out string note, out string why)
        {
            kind = RowWrite.Satisfied;
            note = "";
            why = "";

            if (!TryFindInlineBraces(line, out int open, out int close, out why))
                return false;
            if (!TryScanInlineSegments(line, open, close, out List<InlineSegment> segments, out why))
                return false;

            for (int i = 0; i < segments.Count; i++)
            {
                if (!string.Equals(segments[i].Key, row.Key, StringComparison.Ordinal))
                    continue;                       // YAML 键大小写敏感 ⇒ 逐字比
                string cur = line.Substring(segments[i].ValueStart,
                                            segments[i].ValueEnd - segments[i].ValueStart);
                if (row.Action == RowAction.IfMissing && !row.FromUser)
                    return true;                    // 键已存在：订阅自己写的值归订阅
                if (!row.FromUser && RowSatisfied(row, cur))
                    return true;                    // 已满足，连格式都不必动
                line = line.Substring(0, segments[i].ValueStart) + row.Value +
                       line.Substring(segments[i].ValueEnd);
                kind = RowWrite.Replaced;
                note = $"{row.Key}:{Shorten(cur)}→{row.Value}";
                return true;
            }

            if (row.Action == RowAction.PinIfPresent && !row.FromUser)
                return true;                        // ★ 缺键不补（块写法同一格也是这么办的）

            // 缺键 ⇒ 补在 } 之前。tun: {} 这种空映射不能带逗号，否则成了 {, …}。
            string head = line.Substring(0, close);
            string tail = line.Substring(close);
            string trimmedHead = head.TrimEnd();
            string sep = trimmedHead.EndsWith("{", StringComparison.Ordinal) ? "" :
                         trimmedHead.EndsWith(",", StringComparison.Ordinal) ? " " : ", ";
            line = head + sep + row.Key + ": " + row.Value + tail;
            kind = RowWrite.Inserted;
            note = $"{row.Key}={row.Value}";
            return true;
        }

        /// <summary>出声用的截断：值可能是 <c>['a','b','c']</c> 这种长串，别把快照行撑爆。</summary>
        private static string Shorten(string value)
        {
            const int max = 24;
            if (value.Length <= max)
                return value;
            return value.Substring(0, max) + "…";
        }

        /// <summary>
        /// 定位一行行内流式映射的 <c>{</c> / <c>}</c>（扫描原语在 <see cref="YamlFlowScan"/>）。
        /// 失败即"这行不敢动"：跨行流式、括号不配对、<c>}</c> 后还有非注释内容、
        /// 键名与 <c>{</c> 之间还有别的东西（锚点/别名那种形态认不全）。
        /// </summary>
        private static bool TryFindInlineBraces(string line, out int open, out int close, out string why)
        {
            open = -1;
            close = -1;
            why = "";

            int brace = line.IndexOf('{');
            if (brace < 0)
            {
                why = "冒号右边不是流式映射（没有 {）";
                return false;
            }
            if (!line.Substring(0, brace).TrimEnd().EndsWith(":", StringComparison.Ordinal))
            {
                why = "键名与 { 之间还有别的内容";
                return false;
            }

            int end = YamlFlowScan.IndexMatchingBrace(line, brace);
            if (end == -1)
            {
                why = "花括号未在本行闭合（跨行流式写法）";
                return false;
            }
            if (end == -2)
            {
                why = "括号不配对";
                return false;
            }
            if (end == -3)
            {
                why = "引号未在本行闭合";
                return false;
            }
            open = brace;
            close = end;

            string after = line.Substring(close + 1).Trim();
            if (after.Length > 0 && !after.StartsWith("#", StringComparison.Ordinal))
            {
                why = "} 之后还有内容";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 把 <c>(open, close)</c> 之间的顶层逗号切段（<see cref="YamlFlowScan.FlowRanges"/>），
        /// 每段读成 <c>key: value</c> + 值的绝对区间。
        /// 任何一段读不成键值对 ⇒ 整行判"不敢动"（宁可一条不改，也不要改坏）。
        /// </summary>
        private static bool TryScanInlineSegments(string line, int open, int close,
                                                  out List<InlineSegment> segments, out string why)
        {
            segments = new List<InlineSegment>();
            why = "";

            List<(int Start, int Stop)> ranges =
                YamlFlowScan.FlowRanges(line, open + 1, close, out bool malformed);
            if (malformed)
            {
                why = "段内引号或括号不配对";
                return false;
            }

            foreach (var (start, stop) in ranges)
            {
                if (!TryReadInlineSegment(line, start, stop, out InlineSegment seg, out why))
                    return false;
                if (seg.Key.Length > 0)
                    segments.Add(seg);
            }
            return true;
        }

        /// <summary>
        /// 读一段。空段（尾随逗号）算"没有键"跳过；引号键与无引号键都支持
        /// （冒号与引号都由 <see cref="YamlFlowScan"/> 判，这里只加"写侧"那条更严的约束）。
        /// ★ <c>key:value</c>（冒号后没空格）在流式上下文里是<b>一个标量</b>而不是键值对
        ///   ⇒ 判"不敢动"，不猜。
        /// </summary>
        private static bool TryReadInlineSegment(string line, int from, int to,
                                                 out InlineSegment segment, out string why)
        {
            segment = default;
            why = "";

            int i = from;
            while (i < to && char.IsWhiteSpace(line[i]))
                i++;
            int end = to;
            while (end > i && char.IsWhiteSpace(line[end - 1]))
                end--;
            if (end == i)
            {
                segment = new InlineSegment("", i, i);   // 空段（尾随逗号）：没有键，调用方跳过
                return true;
            }

            int colon = YamlFlowScan.IndexTopLevelColon(line, i, end);
            if (colon < 0)
            {
                why = "段里没有冒号（这一行不是流式映射）";
                return false;
            }
            string key = YamlFlowScan.Unquote(line.Substring(i, colon - i).Trim());
            if (key.Length == 0)
            {
                why = "冒号左边不是键名（标签/锚点那种认不全）";
                return false;
            }

            int v = colon + 1;
            while (v < end && char.IsWhiteSpace(line[v]))
                v++;
            if (v == colon + 1 && colon + 1 < end)
            {
                why = $"键 {key} 的冒号后没有空格（流式里那是一个标量）";
                return false;
            }
            segment = new InlineSegment(key, v, end);
            return true;
        }

        /// <summary>找顶层键（缩进 0 且形如 <c>key:</c>）的行号，找不到返回 -1。</summary>
        private static int FindTopLevelKey(List<string> lines, string key)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                string l = lines[i];
                if (l.Length == 0 || char.IsWhiteSpace(l[0]))
                    continue;
                string t = l.TrimEnd();
                if (t == key + ":" || t.StartsWith(key + ": ") || t.StartsWith(key + ":\t"))
                    return i;
            }
            return -1;
        }

        /// <summary>块尾（不含）：下一个顶层键所在行，或文件尾。</summary>
        private static int EndOfBlock(List<string> lines, int start)
        {
            for (int i = start + 1; i < lines.Count; i++)
            {
                string l = lines[i];
                if (l.Length == 0)
                    continue;
                if (!char.IsWhiteSpace(l[0]) && l.Contains(':') && !l.TrimStart().StartsWith("-"))
                    return i;
            }
            return lines.Count;
        }

        /// <summary>块内第一个子键的缩进宽度；块是空的话退回 4。</summary>
        private static int ChildIndent(List<string> lines, int start, int end)
        {
            for (int i = start + 1; i < end; i++)
            {
                string l = lines[i];
                if (l.Trim().Length == 0 || l.TrimStart().StartsWith("#"))
                    continue;
                int n = LeadingSpaces(l).Length;
                if (n > 0)
                    return n;
            }
            return 4;
        }

        /// <summary>在 [from, to) 行区间内找子键（忽略缩进层级，取第一个命中）。</summary>
        private static int FindKeyInRange(List<string> lines, int from, int to, string key)
        {
            for (int i = from; i < to; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith(key + ":") || t.StartsWith(key + " :"))
                    return i;
            }
            return -1;
        }

        private static string LeadingSpaces(string line)
        {
            int n = 0;
            while (n < line.Length && (line[n] == ' ' || line[n] == '\t'))
                n++;
            return line.Substring(0, n);
        }

        /// <summary>冒号右边的值（去空格），用于判断 dns-hijack 里有没有 any:53。</summary>
        private static string ValueOf(string line)
        {
            int idx = line.IndexOf(':');
            return idx < 0 ? "" : line.Substring(idx + 1).Trim();
        }

        /// <summary>保留原缩进，把某行的键值改成给定值。</summary>
        private static string KeyLine(string line, string key, string value) =>
            LeadingSpaces(line) + key + ": " + value;

        /// <summary>行内写法里的 <c>enable: true</c>（只可能出现在已经锁定的那一行）。</summary>
        [GeneratedRegex(@"enable:\s*true", RegexOptions.CultureInvariant)]
        private static partial Regex InlineRegex();

        /// <summary>行内写法里的 <c>dns-hijack: [...]</c>。</summary>
        [GeneratedRegex(@"dns-hijack:\s*\[[^\]]*\]", RegexOptions.CultureInvariant)]
        private static partial Regex HijackRegex();

        /// <summary>
        /// 行内写法里的 <c>tolerance: &lt;数字&gt;</c>（url-test 组的切换容差）。
        /// ★ 只匹配<b>数字</b>值：订阅里若有 <c>tolerance: '30'</c>（带引号）不匹配，
        ///   那种写法留着别动 —— 宁可漏改也不能把 YAML 改坏。
        /// </summary>
        [GeneratedRegex(@"tolerance:\s*\d+", RegexOptions.CultureInvariant)]
        private static partial Regex ToleranceRegex();
    }
}
