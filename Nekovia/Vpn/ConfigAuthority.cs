using System;
using System.Collections.Generic;

namespace Nekovia.Vpn
{
    /// <summary>
    /// ★【1.0.135 · 控制面权威键表】"这一格最终写什么、谁说了算"的<b>唯一定义处</b>。
    ///
    /// 【为什么现在要有它】对照 Clash Verge 的 <c>AuthoritativeFields</c>
    ///   （★ 现读 v2.x 的 <c>src-tauri/src/enhance/mod.rs</c> —— 路径不是 <c>config/enhance.rs</c>，
    ///   那份在更早的版本里：<c>:339 capture()</c> 派生完拍快照、<c>:348 enforce()</c> 最后一次把
    ///   应用值盖回去、<c>:379 overridden()</c> 在<b>每一步 merge/script 前后</b>各拍一次做差、
    ///   <c>:404 discarded_note()</c> 那句 "is managed by Settings; the value written here was
    ///   discarded"、<c>:427 notify_discarded_keys()</c> 同一组键只提示一次），
    ///   我们这边同样的"决定"此前散在<b>三个地方、两种写法</b>：
    ///     · <c>EnsureDnsBlock</c>（块写法，命令式：一段 if 一段 Insert）；
    ///     · <c>EnsureInlineDnsLine</c> / <c>EnsureTunBlock</c> 行内那两支（1.0.134 新加的
    ///       <c>InlinePin</c> 列表 —— 与块写法<b>逐格手工对齐</b>，靠夹具保证不靠定义）；
    ///     · <c>ApplyDnsOverrides</c>（用户覆盖能不能进，写死 <c>if (key=="ipv6" &amp;&amp; arm&gt;=1)</c>）。
    ///   这正是 1.0.132/1.0.133/1.0.134 那条纪律的第五、第六次出现："同一个决定住在几个地方"，
    ///   而且这次是<b>动词加名词</b>一起重复。
    ///
    /// 【这一层只回答三件事】
    ///   ① 这一档<b>该不该</b>写这一格（<see cref="RowAction.Never"/> = 该键在这个档位是死配置）；
    ///   ② 写的话写<b>什么值</b>（生效池、档位布尔、用户覆盖折叠后的值都在这算完）；
    ///   ③ <b>谁的话赢</b>（<see cref="RowOwner"/>：<c>App</c> 钉住 ⇒ 订阅与 <c>dns-config.txt</c>
    ///      都不许动，被丢的那条进 <see cref="AuthorityPlan.Discarded"/> 出声；
    ///      <c>AppOrUser</c> ⇒ 用户写了听用户的，否则缺才补应用默认；
    ///      <c>Subscription</c> ⇒ 我们不主动写，用户写了才叠）。
    ///
    /// 【不回答什么】<b>形状</b>不归这里 —— "块写法值为空是父键所以不能整行替换"、
    ///   "<c>dns-hijack</c> 的块序列要往条目末尾补一行"、"行内读不开就整行不动"，
    ///   那些是 <c>KernelConfig</c> 两个写手（块 / 行内）各自的本事。
    ///   ★ 分层的判据：改档位/改池子/加一个用户可覆盖的键 ⇒ <b>只改这张表</b>；
    ///     新第三种 YAML 写法 ⇒ 只多写一个"按行表落地"的写手。
    ///
    /// 【明确没抄 Verge 的两格（做不到整套就明说哪一格不做）】
    ///   · Verge 的 <c>enforce_control_plane</c>（<c>enhance/mod.rs:457-466</c>）会把<b>快照里没有</b>
    ///     的控制面键从最终配置<b>删掉</b>。我们<b>不</b>整体删未知键，但为了封堵导入配置暴露
    ///     控制面/监听面的风险，本表强制锁定 <c>external-controller</c>（<c>127.0.0.1:9090</c>）、
    ///     <c>allow-lan</c>（<c>false</c>），以及出现时锁定 <c>bind-address</c>（<c>127.0.0.1</c>）；
    ///     同时 <c>KernelConfig.StripUnsafeTopKeys</c> 会移除 TLS/Unix/Pipe 控制器、CORS 与 external-ui 键。
    ///     <c>mixed-port</c> / <c>mode</c> / <c>secret</c> 仍归订阅，由诊断提示差异。
    ///   · Verge 的 <c>notify_discarded_keys</c>（<c>:427-441</c>）对"同一组丢弃键"只提示一次
    ///     （<c>notice.last == keys</c> 直接 return）。我们的出口是每次 <c>Transform</c> 都写进
    ///     快照 <c>DNS覆盖=</c> 一行 —— 那是<b>事件行</b>不是通知，去重会让同一个纯函数对同一输入
    ///     给出两种输出，破掉 Docs/12 §9.4 "插件与前台两条路产出逐字相同"的契约。
    ///     所以这里<b>不做去重</b>，是选择不是遗漏。
    /// </summary>
    internal static class ConfigAuthority
    {
    }

    /// <summary>权威键所在的段。</summary>
    internal enum ConfigSection
    {
        /// <summary>顶层（第 0 列起笔）。</summary>
        Top,
        /// <summary><c>dns:</c> 块内。</summary>
        Dns,
        /// <summary><c>tun:</c> 块内。</summary>
        Tun,
    }

    /// <summary>这一格怎么落到配置里。</summary>
    internal enum RowAction
    {
        /// <summary>一定要是这个值：已有键就改，缺了就补（除非 <see cref="AuthorityRow.AcceptExisting"/> 认下现值）。</summary>
        Pin,
        /// <summary>已有键才钉；缺了<b>不补</b>（<c>tun.enable</c> —— mihomo 默认就是 false，补一行等于替订阅作者说话）。</summary>
        PinIfPresent,
        /// <summary>缺才补，订阅写了就归订阅。</summary>
        IfMissing,
        /// <summary>这一档不该有这一格：不写、不改，用户写了要丢弃并出声。</summary>
        Never,
    }

    /// <summary>这一格最终谁说了算。</summary>
    internal enum RowOwner
    {
        /// <summary>应用独占：订阅与 <c>dns-config.txt</c> 都不许把它挪走。</summary>
        App,
        /// <summary>应用给默认、用户可覆盖（1.0.40 的契约：覆盖叠在派生值之后）。</summary>
        AppOrUser,
        /// <summary>不归我们主动写；用户 <c>dns-config.txt</c> 写了才叠。</summary>
        Subscription,
    }

    /// <summary>
    /// 权威表的一行。不可变 —— <see cref="AuthorityPlan"/> 一次算完，两个写手只读。
    /// </summary>
    internal sealed class AuthorityRow
    {
        internal AuthorityRow(ConfigSection section, string key, string value, RowAction action,
                              RowOwner owner, string reason,
                              Func<string, bool>? acceptExisting = null, string anchor = "")
        {
            Section = section;
            Key = key;
            Value = value;
            Action = action;
            Owner = owner;
            Reason = reason;
            AcceptExisting = acceptExisting;
            Anchor = anchor;
        }

        internal ConfigSection Section { get; }
        internal string Key { get; }

        /// <summary>要写成的值（<see cref="RowAction.Never"/> 时为 <c>""</c>）。</summary>
        internal string Value { get; }

        internal RowAction Action { get; }
        internal RowOwner Owner { get; }

        /// <summary>出声里"这一格为什么这么定"的一句话（进快照 <c>DNS覆盖=</c>）。</summary>
        internal string Reason { get; }

        /// <summary>
        /// 现值满足就直接不动（<c>fake-ip-range6</c> 按归一后比较、<c>dns-hijack</c> 认
        /// <c>any:53</c> 与 <c>0.0.0.0:53</c> 两种写法）。返回 true ⇒ 这一格"已满足"。
        /// </summary>
        internal Func<string, bool>? AcceptExisting { get; }

        /// <summary>
        /// 块写法缺键时的插入锚点：<c>""</c> = 作为第一个子键；<c>"k"</c> = 紧跟键 <c>k</c>；
        /// <c>AnchorTail</c> = 插到块尾（用户覆盖今天的插入点，保持逐字不变）。
        /// ★ <c>init</c>：行是逐格写死的，锚点跟着行一起给（构造参数一多就更该用初始化器点名）。
        /// </summary>
        internal string Anchor { get; init; }

        /// <summary>插入锚点：块尾。</summary>
        internal const string AnchorTail = "@tail";

        /// <summary>
        /// 值为空时允许按<b>块序列</b>处理（往 <c>- xxx</c> 条目末尾补一行）而不是拒绝。
        /// ★ 全表只有 <c>tun.dns-hijack</c> 有第二种合法形状，所以这个逃生口只给它
        ///   （run 25 的孤儿行就是这么来的：<c>dns-hijack:</c> 换行跟 <c>- any:53</c>）。
        /// </summary>
        internal bool SequenceOk { get; init; }

        /// <summary>
        /// 这一格的值是<b>用户在 <c>dns-config.txt</c> 写的</b>（而不是档位/池子推出来的）。
        /// 两个用途：① 出声里"应用 N 项"只数这种行（1.0.40 的口径）；
        /// ② 派生那一半读不开时（<c>enhanced-mode:</c> 是块父键），用户那一半仍要落进配置，
        ///   只是锚点退回块尾 —— 这是 1.0.134 之前<b>两支各写一遍</b>的实际行为，这里收进表里。
        /// </summary>
        internal bool FromUser { get; init; }
    }

    /// <summary>用户在 <c>dns-config.txt</c> 写了、但被这张表丢掉的值（必须出声）。</summary>
    internal sealed class DiscardedOverride
    {
        internal DiscardedOverride(string key, string userValue, string reason)
        {
            Key = key;
            UserValue = userValue;
            Reason = reason;
        }

        internal string Key { get; }
        internal string UserValue { get; }
        internal string Reason { get; }
    }

    /// <summary>
    /// 一次 <see cref="Capture"/> 的结果：生效的键表 + 被丢弃的用户覆盖。
    /// ★ 纯函数：同样的（档位、生效池、覆盖文件）必然得到逐字相同的一份 ——
    ///   这是 <c>KernelConfig.Transform</c> 能继续当纯函数的前提（Docs/12 §9.4 的单源契约）。
    /// </summary>
    internal sealed class AuthorityPlan
    {
        private readonly List<AuthorityRow> _rows = new();

        internal IReadOnlyList<DiscardedOverride> Discarded { get; private set; } =
            Array.Empty<DiscardedOverride>();

        internal IEnumerable<AuthorityRow> Of(ConfigSection section)
        {
            foreach (AuthorityRow r in _rows)
            {
                if (r.Section == section)
                    yield return r;
            }
        }

        /// <summary>按段找一行（写手不需要，诊断与夹具要用）。</summary>
        internal AuthorityRow? Find(ConfigSection section, string key)
        {
            foreach (AuthorityRow r in Of(section))
            {
                if (string.Equals(r.Key, key, StringComparison.Ordinal))
                    return r;
            }
            return null;
        }

        /// <summary>
        /// 【capture】把"这一档 + 这个池 + 这份用户覆盖"算成一张表。
        ///
        /// 【行的顺序 = 块写法的插入顺序】这是刻意的：改动前 <c>EnsureDnsBlock</c> 的
        ///   插入次序是 enhanced-mode → fake-ip-range → fake-ip-filter → ipv6 → fake-ip-range6
        ///   （锚点分别是"首个子键 / enhanced / fake-ip-range / enhanced / fake-ip-range"），
        ///   照这个次序消费本表就能<b>逐字</b>复现今天的输出 —— 本批的目标是"决定只有一处"，
        ///   不是"顺手改一下行的位置"。
        /// </summary>
        internal static AuthorityPlan Capture(int ipv6Arm, string ipv6FakeRange, DnsConfig? dns,
                                               string interfaceName = "")
        {
            var plan = new AuthorityPlan();

            // ── 顶层 ipv6（★ 必须在 dns/tun 之前：mihomo config.go:716 parseIPV6）──
            plan._rows.Add(ipv6Arm >= 1
                ? new AuthorityRow(ConfigSection.Top, "ipv6", ipv6Arm >= 2 ? "true" : "false",
                                   RowAction.Pin, RowOwner.App,
                                   ipv6Arm >= 2 ? "档 2 ⇒ 开内核 v6 栈" : "档 1 ⇒ 关并堵 AAAA 泄漏")
                : new AuthorityRow(ConfigSection.Top, "ipv6", "", RowAction.Never,
                                   RowOwner.Subscription, "档 0 ⇒ 一个字节不碰（上游默认 true，快照只表意图）"));

            // ── 顶层 external-controller 与 allow-lan（★ 审慎加固：封堵无鉴权 REST 暴露面）──
            plan._rows.Add(new AuthorityRow(ConfigSection.Top, "external-controller", "\"127.0.0.1:9090\"",
                               RowAction.Pin, RowOwner.App,
                               "安全加固：强制外部控制器只绑定本地回环 127.0.0.1:9090，拒绝订阅篡改",
                               acceptExisting: cur => string.Equals(YamlFlowScan.Unquote(cur), "127.0.0.1:9090",
                                                                    StringComparison.Ordinal)));

            plan._rows.Add(new AuthorityRow(ConfigSection.Top, "allow-lan", "false",
                               RowAction.Pin, RowOwner.App,
                               "安全加固：禁止局域网共享代理入口，强制为 false",
                               acceptExisting: cur => string.Equals(cur.Trim(), "false",
                                                                    StringComparison.Ordinal)));

            plan._rows.Add(new AuthorityRow(ConfigSection.Top, "bind-address", "\"127.0.0.1\"",
                               RowAction.PinIfPresent, RowOwner.App,
                               "安全加固：订阅若写了 bind-address（如 '*' 或 '0.0.0.0'），强制回环 127.0.0.1",
                               acceptExisting: cur => string.Equals(YamlFlowScan.Unquote(cur), "127.0.0.1",
                                                                    StringComparison.Ordinal)));
            //   【为什么它必须归应用】mihomo 的 <c>executor.ApplyConfig</c> <b>无条件</b>执行
            //     <c>dialer.DefaultInterface.Store(general.Interface)</c>（v1.19.32 executor.go:412）：
            //     配置里没有这一格 ⇒ 就是空串 ⇒ 把桥启动前刚绑好的出口<b>清掉</b>。
            //     今天正是这个形态（快照里 BoundIface=WLAN 只反映 Go 枚举结果，内核实际是空绑）。
            //   【为什么值来自 <see cref="PhysicalEgress"/> 而不是这里算】探测在栈上做
            //     （UDP 源地址 → 网卡），本表只拿已经判定过的名字；空串 ⇒ 不写这一行，
            //     让 Go 退回自己的枚举并出声（96 篇 §4.1.5/§4.1.6 的降级口径）。
            //   【为什么引号】Windows 接口友好名可以带空格与非 ASCII（"以太网 2"），
            //     不加引号在 YAML 里能把一行拆成两截。比较时按去引号后的原文比。
            if (interfaceName.Length > 0)
            {
                string quoted = "\"" + interfaceName.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                plan._rows.Add(new AuthorityRow(ConfigSection.Top, "interface-name", quoted,
                    RowAction.Pin, RowOwner.App,
                    "Docs/96 A 臂：物理出口＝Start 前默认路由，内核出站必须绑它（防自环/防绑错卡）",
                    acceptExisting: cur => string.Equals(YamlFlowScan.Unquote(cur), interfaceName,
                                                         StringComparison.Ordinal)));
            }


            // ── dns：顺序即插入顺序（见方法注释）───────────────────────────────
            plan._rows.Add(Fold(dns, new AuthorityRow(ConfigSection.Dns, "enhanced-mode", "fake-ip",
                RowAction.Pin, RowOwner.App, "fake-ip 是数据面地基，不分档位（Docs/08 §9 run 24）"),
                ipv6Arm, ipv6FakeRange));

            plan._rows.Add(Fold(dns, new AuthorityRow(ConfigSection.Dns, "fake-ip-range",
                KernelConfig.FakeIpRange, RowAction.IfMissing, RowOwner.AppOrUser,
                "缺才补：订阅写了 v4 池就归订阅", anchor: "enhanced-mode"),
                ipv6Arm, ipv6FakeRange));

            plan._rows.Add(Fold(dns, new AuthorityRow(ConfigSection.Dns, "fake-ip-filter",
                KernelConfig.FakeIpFilterValue(), RowAction.IfMissing, RowOwner.AppOrUser,
                "缺才补：假 IP 不劫持的域名清单", anchor: "fake-ip-range"),
                ipv6Arm, ipv6FakeRange));

            // 档位键 ipv6 与 fake-ip-range6：先按档位定归属，再叠用户覆盖。
            // ★ 两支都要点名写 Anchor —— 对象初始化器绑的是<b>它紧挨着的那个 new</b>，
            //   写在三元运算符后面只作用于后一支（第一次跑夹具时档 ≥1 的锚点全成了空串，
            //   补插位置因此从"紧跟 enhanced-mode"变成"块首"，行序与旧实现不再逐字相同）。
            AuthorityRow dnsIpv6 = ipv6Arm >= 1
                ? new AuthorityRow(ConfigSection.Dns, "ipv6", ipv6Arm >= 2 ? "true" : "false",
                                   RowAction.Pin, RowOwner.App,
                                   ipv6Arm >= 2 ? "档 2 ⇒ AAAA 回假 v6" : "档 1 ⇒ 不答 AAAA（泄漏封堵的一半）")
                { Anchor = "enhanced-mode" }
                : new AuthorityRow(ConfigSection.Dns, "ipv6", "", RowAction.Never,
                                   RowOwner.Subscription, "档 0 ⇒ dns.ipv6 按订阅原文")
                { Anchor = "enhanced-mode" };
            plan._rows.Add(Fold(dns, dnsIpv6, ipv6Arm, ipv6FakeRange));

            AuthorityRow range6 = ipv6Arm >= 2
                ? new AuthorityRow(ConfigSection.Dns, "fake-ip-range6", ipv6FakeRange,
                                   RowAction.Pin, RowOwner.App,
                                   "档 2 ⇒ v6 池必须与 include 路由、tun.inet6-address 同源（1.0.129）",
                                   acceptExisting: cur => KernelConfig.SameV6Pool(cur, ipv6FakeRange))
                { Anchor = "fake-ip-range" }
                : new AuthorityRow(ConfigSection.Dns, "fake-ip-range6", "", RowAction.Never,
                                   RowOwner.App, "这档不写 v6 池：顶层 false 会让 parseIPV6 清空它，写了是死配置")
                { Anchor = "fake-ip-range" };
            plan._rows.Add(Fold(dns, range6, ipv6Arm, ipv6FakeRange));

            // ── 用户写了、但表里没有行的那些键：整条替换（1.0.40 的覆盖语义）──────
            AppendUserOnlyRows(plan, dns, ipv6FakeRange);

            // ── tun ─────────────────────────────────────────────────────────
            plan._rows.Add(new AuthorityRow(ConfigSection.Tun, "enable", "false",
                RowAction.PinIfPresent, RowOwner.App,
                "wintun 在 UWP 沙箱里建不出来 ⇒ enable 必须假；缺了不补（mihomo 默认就是 false）"));

            AuthorityRow hijack = new(ConfigSection.Tun, "dns-hijack", "[any:53]",
                RowAction.Pin, RowOwner.App, "fake-ip 靠的就是这个劫持器",
                acceptExisting: cur => cur.Contains("any:53", StringComparison.Ordinal) ||
                                       cur.Contains("0.0.0.0:53", StringComparison.Ordinal))
            { SequenceOk = true };
            plan._rows.Add(hijack);

            if (ipv6Arm >= 2)
            {
                string inet6 = KernelConfig.Inet6FromPool(ipv6FakeRange);
                plan._rows.Add(new AuthorityRow(ConfigSection.Tun, "inet6-address", $"[{inet6}]",
                    RowAction.IfMissing, RowOwner.AppOrUser,
                    "档 2 ⇒ 内核栈自己的 v6 地址（池网络号+1/126），缺才补", anchor: "enable"));
            }

            plan.Discarded = DiscardList(dns, ipv6Arm, ipv6FakeRange, plan);
            return plan;
        }

        /// <summary>
        /// 把用户对这一行的表态叠进表：<see cref="RowOwner.App"/> ⇒ 原样保留（用户的值进
        /// <see cref="Discarded"/>）；<see cref="RowOwner.AppOrUser"/> ⇒ 用户写了就换成
        /// <see cref="RowAction.Pin"/>（整条替换）；<see cref="RowOwner.Subscription"/> ⇒
        /// 用户写了才叠（<see cref="RowAction.Pin"/>，锚点在块尾）。
        /// </summary>
        private static AuthorityRow Fold(DnsConfig? dns, AuthorityRow row, int ipv6Arm, string ipv6FakeRange)
        {
            if (dns == null || dns.IsEmpty || row.Owner == RowOwner.App)
                return row;
            string user = dns.Get(row.Key);
            if (user.Length == 0)
                return row;

            string value = KernelConfig.FormatOverrideValue(row.Key, user, ipv6FakeRange);
            return new AuthorityRow(row.Section, row.Key, value, RowAction.Pin, row.Owner,
                                    "用户在 dns-config.txt 写了这一格 ⇒ 整条替换（1.0.40 契约）",
                                    acceptExisting: row.AcceptExisting)
            { Anchor = row.Anchor.Length == 0 ? AuthorityRow.AnchorTail : row.Anchor, FromUser = true };
        }

        /// <summary>表里没有行、但用户在覆盖文件里写了的键 ⇒ 直接成为 Pin 行。</summary>
        private static void AppendUserOnlyRows(AuthorityPlan plan, DnsConfig? dns, string ipv6FakeRange)
        {
            if (dns == null || dns.IsEmpty)
                return;
            foreach (DnsEntry e in dns.Entries)
            {
                string key = e.Key;
                if (key == "nrpt-dns")
                    continue;                       // 只给 NRPT，不进 YAML
                if (plan.Find(ConfigSection.Dns, key) != null)
                    continue;                       // 已有行，Fold 处理过了
                string value = KernelConfig.FormatOverrideValue(key, e.Value, ipv6FakeRange);
                plan._rows.Add(new AuthorityRow(ConfigSection.Dns, key, value, RowAction.Pin,
                    RowOwner.Subscription, "用户在 dns-config.txt 写了这一格 ⇒ 整条替换（1.0.40 契约）")
                { Anchor = AuthorityRow.AnchorTail, FromUser = true });
            }
        }

        /// <summary>
        /// 【overridden】用户写了、但这张表不让写的键 —— Verge 那句
        ///   <c>`{key}` is managed by Settings; the value written here was discarded</c>
        ///   （<c>enhance/mod.rs:404 discarded_note</c>）的对应物。
        /// ★ <b>形状与 Verge 不同，这是事实不是遗漏</b>：Verge 的 <c>overridden(before, after)</c>
        ///   是<b>逐步做差</b>（<c>:257/:270</c>、<c>:560/:572</c> —— 每个 merge/script 前后各拍一次
        ///   <c>current()</c>），因为它有一整条可变链；我们的覆盖源只有 <c>dns-config.txt</c> 一处、
        ///   且 <c>Transform</c> 是纯函数，所以拿"用户写的值 vs 生效值"<b>静态比一次</b>即可，
        ///   不必也无法造出 before/after 两个快照。两者回答的是同一个问题（"你写的这句没落地"）。
        /// ★ 两条口径与 1.0.134 之前不同，都是有意的：
        ///   · <b>同值不算丢弃</b>：用户写 <c>ipv6 = true</c> 而档 2 也要 true，那一句落进配置的
        ///     就是他要的值 ⇒ 没有东西被丢掉 ⇒ 不出声（旧写法无论同不同值都报"跳过"，
        ///     把"没生效"与"不必生效"混成一条，读的人无法判断自己是不是丢了配置）。
        ///     ★ 这一条与 Verge 同向：<c>overridden</c> 的后半判据就是
        ///     <c>after.get(key) != self.get(key)</c> —— 差到了应用值就不算被丢弃。
        ///   · <b>去重不做</b>（理由见类头：我们的出口是快照的事件行，不是 UI 通知）。
        /// </summary>
        private static IReadOnlyList<DiscardedOverride> DiscardList(
            DnsConfig? dns, int ipv6Arm, string ipv6FakeRange, AuthorityPlan plan)
        {
            var list = new List<DiscardedOverride>();
            if (dns == null || dns.IsEmpty)
                return list;

            foreach (DnsEntry e in dns.Entries)
            {
                if (e.Key == "nrpt-dns")
                    continue;
                AuthorityRow? row = plan.Find(ConfigSection.Dns, e.Key);
                if (row == null || row.Owner != RowOwner.App || row.FromUser)
                    continue;                       // 用户的话这一格算
                // ★ <see cref="RowAction.Never"/> 一律出声：这一档根本不许有这一格，
                //   配置里一个字节都没写 ⇒ 用户那句话必然没落地，与"写的值和他要的一样"不同。
                //   （档 &lt;2 的 <c>fake-ip-range6</c> 就是这一格：顶层 false 时
                //   <c>parseIPV6</c> 会把它清空，1.0.134 的措辞"需 ipv6=2"就是这条判据。）
                if (row.Action != RowAction.Never &&
                    KernelConfig.SameOverrideValue(e.Key, e.Value, row.Value, ipv6FakeRange))
                    continue;                       // 与生效值本来就一致 ⇒ 没有东西被丢掉

                string why = e.Key switch
                {
                    "ipv6" => $"由 settings 档位决定（当前档 {ipv6Arm} ⇒ {row.Value}）",
                    "fake-ip-range6" => ipv6Arm < 2 ? "需 ipv6=2（这档写了也是死配置）"
                                                    : "档 2 的 v6 池由 settings.txt ipv6FakeRange 单源下发",
                    "enhanced-mode" => "本项目的假 IP 路由与看门狗判据只认 fake-ip",
                    _ => row.Reason,
                };
                list.Add(new DiscardedOverride(e.Key, e.Value, why));
            }
            return list;
        }
    }
}
