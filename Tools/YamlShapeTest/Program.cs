// YAML 行式判据离线夹具（Docs/30）。
// 覆盖五组"不需要设备、不需要内核、不碰网络"的判据：
//   ① KernelConfig 的 url-test tolerance 锁死（块写法 / 行内写法 / 键位先后 / 无键补写）
//   ② SubscriptionView 的条目计数（节点数、规则数、组名）不再把嵌套列表数成条目
//   ③ MihomoController.ReadProxiesTable 的组/节点/内置策略分类（安卓 convertProxies 等价物）
//   ④ MihomoController.SplitSelectArg 的组名最长前缀匹配（组名带空格不再被拆错）
//   ⑤ KernelConfig.ReasonIfNoOutbound 的"空壳不拨号"判据（该拦的拦、能用的绝不拦）
// 用法：dotnet run --project Tools/YamlShapeTest
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

using Nekovia.Backend;
using Nekovia.Backend.Mihomo;
using Nekovia.Frontend;
using Nekovia.Vpn;

using Kind = Nekovia.Backend.SelectionReplayPolicy.Kind;
using Stage = Nekovia.Backend.ConfigApplyPolicy.ApplyStage;
using Act = Nekovia.Backend.ConfigApplyPolicy.NextAction;

internal static class Program
{
    private static int _fail;

    private static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name +
                          (detail.Length > 0 ? "  " + detail : ""));
        if (!ok) _fail++;
    }

    private static int Main()
    {
        ToleranceBlockStyle();
        ToleranceOtherShapes();
        SubscriptionCounts();
        ProxyClassification();
        SelectArgSplit();
        OutboundGuard();

        // ★【1.0.81】本轮新增的回归（M1–M4 / Q1–Q8）
        SubscriptionShapeProbe();
        ProviderView();
        RelaySelectable();
        ProviderNameFlow();

        // ★【1.0.81 · Q4】选择持久化存储的编解码往返（纯函数，离线可测）
        SelectionStoreRoundTrip();

        // ★【1.0.81 · M7/Q10】GET /providers/proxies 解析（纯函数，离线可测）
        ProviderTable();
        // ★【1.0.81 · M8/Q12】重载结果解析：核心拒收/异常必须判成失败，不能"落盘即成功"
        ReloadAcceptance();

        // ★【1.0.81 · Q11/Q13 收尾】同名/重名节点的检测与碰撞感知
        DuplicateNames();
        NameCollision();

        // ★【1.0.84】"选择节点这个组显示成一个节点" —— 一列混排的组行判定数据面
        MemberRows();

        // ★【1.0.84 → 1.0.93 重写】组测速（安卓那枚 ⚡）：路由从 PUT /proxies/…/healthcheck
        //   改成官方唯一的 GET /group/{组}/delay；编码判据留着，另加响应体解析
        GroupHealthCheckUrl();

        // ★【1.0.118 · 配置视图】内核不可达时从 config.yaml 出组/节点/预设的整条判据
        ConfigViewShapes();
        ConfigViewFallback();
        ConfigViewPreset();
        ConfigViewKernelParity();

        // ★【当前批次】会话保险丝不再因固定运行时长拆健康隧道。
        SessionWatchdogTrips();
        // ★【当前批次】节点选择台账的回放判据（旧实现用一只 bool 闩，回放不到的那两条在这里钉死）。
        SelectionReplayPlan();
        // ★【当前批次】G6 P3：绑定网卡体检 —— "桥绑的卡已经断了"必须是动手的正证据。
        AdapterBoundHealth();
        // ★【当前批次】G7：路由表四桶的形状 —— v6 排除路由整条缺失、::/0 必须被拒。
        Ipv6RoutePlanShapes();
        // ★【当前批次】G4/G5：活动连接强断的三段纯判据 —— id 读得到、URL 会转义、
        //   日志等级只在认识的值上恢复（这一条错了会把用户的 warning 悄悄改成 info）。
        ConnectionKillShapes();
        LogLevelPreserveShapes();
        // ★【当前批次】G6 · 实时流量：累计字节 → 速率的差分判据（三条全零=没读到，
        //   计数器变小=不许取绝对值，首样=不许画 0 B/s）。
        TrafficRateShapes();
        // ★【当前批次】G6 · 代理页排序：默认必须是原序（作者排布），
        //   按延迟时"未测的 -1"绝不能排到最前、组与内置策略绝不当真节点参与序列。
        NodeSortShapes();
        // ★【当前批次】G6 · 订阅定时自动更新：默认关、到点就动手（1.0.122 对齐 Verge，
        //   不再有"会话中不动手"这一项）、失败必须退避。
        SubscriptionAutoShapes();
        // ★【当前批次】通知点击的落点：nekovia://open / disconnect?n= 必须在被当成
        //   "不认识的协议"之前分流出去 —— 这一条错了就是"点了通知没反应"。
        ToastActionShapes();

        // ★【1.0.123 · 更新生效阶梯】"正文落盘之后怎么真的生效"的分支表。
        //   这一张表的两端都动过用户的网络（该重拨时不重拨=更新永远不生效；
        //   不该重拨时重拨=把还能用的隧道拆了），而中间那几档在装机上要么难复现
        //   要么代价是整机断网 ⇒ 只能在离线钉死。
        ConfigApplyLadderShapes();

        // ★【1.0.125 · 读数诚实性】"内核这一轮没答"与"内核没在跑"的分档判据。
        //   合成异常就能钉死 —— 它是纯类型判定，不需要真打一次回环。
        //   这条错了的代价在界面上：拆隧道那几十秒会凭空冒出一句"内核：未连接"，
        //   下一拍又自己变回去（Docs/66 记了实物）。
        KernelAnswerShapes();

        // ★【1.0.126 · IPv6 档 1/2 的两条真缺陷】候选清单的族别 + 顶层 ipv6 与订阅原文无关。
        //   这两条装机读不回来（本机没有全局 IPv6，档 1/2 从未拨过），而失败模式是
        //   "看起来一切正常"：档 1 抬上去后拨 v6 节点会自环，或同一个档 1 在不同机场
        //   内核能力不一样。只有离线能钉。
        Ipv6ArmFixShapes126();

        // ★★【1.0.127 · 1.0.126 的第三处漏项】台账<b>读侧</b>的自愈。
        //   1.0.126 只修生产端，而生产端在台账没过 TTL（6 小时）时整轮不跑，
        //   装机判据因此是 v6ex=0 —— 修复"在包里"却从没执行过。这条在离线才钉得住：
        //   它要的是一个"上一代写下的旧形状台账"，装机上要么已经被人工 Stale= 洗掉、
        //   要么就要等 6 小时，都不能当单变量。
        LedgerRepairShapes127();

        // ★【1.0.128】界面上那行"本机 v6 面貌"读数的文案。它是纯函数，必须钉：
        //   Unknown（读不到）一旦被写成"没有 v6"，就等于在界面上把未知报成安全 ——
        //   而 AppContainer 里能不能枚举到地址至今没有实物，Unknown 是会真出现的档。
        Ipv6FaceLineShapes128();

        // ★【1.0.129】三档写出来的 v6 键与 mihomo 自己的默认值对齐（对照 Verge 源码那批）。
        Ipv6VergeAlignShapes129();

        // ★【1.0.134 · 行内 dns 按档改写】<c>dns: {…}</c> / <c>tun: {…}</c> 这类行内流式订阅
        //   以前整块不改且不出声（Docs/68 §七 的真债）：同一个档位两种数据面，快照上看不出差别。
        //   这一组钉的是行内改写器的三类边界 —— 该改的改到、不敢动的出声、跑两遍逐字相同。
        InlineShapes134();

        // ★【1.0.136 · MTU 单一来源】1400 从前在 C# 侧有四份（VpnPluginConfig、KernelConfig 的
        //   tun 种子块、ClashVpnPlugin.s_lastBridgeMtu 初值、两处手抄的 profile XML）。
        //   这一组钉三件事：数字只剩一处、profile 里的畸形 mtu/maxFrame 折不出非法值、
        //   以及被撤回的那条末尾兜底不许再以"减法"的形式回来（<maxFrame>0</maxFrame> 会把
        //   mtu 算成 4294967295 送进 VpnChannel.Start）。
        MtuShapes136();

        // ★【1.0.138 · Docs/76 补用批】traffic filter 三格 / 接口标识 / 前景激活字面量 /
        //   这一批新把手的默认值表。前三条的平台对象离线拿不到，而装错的方向
        //   （整机旁路、节点宿主不可达、弹不出 UI）都不是"少一条"而是"更糟"。
        PlatformGapShapes138();

        // ★【G9 · 系统应用分流的离线判据】名单如何折成 PROCESS-NAME/PROCESS-PATH、
        //   为什么要排在订阅 rules 首条前、哪些形态必须出声拒绝。这里只证明装配形状；
        //   “沙箱能否识别第三方进程”和“目标链是否真的改变”必须由真机 connections 证明。
        AppSplitShapes();

        // ★【1.0.138.6 · 归因判读本身】上一版探针把"只看见自己 + 取表被拒"印成"有戏"，
        //   而这句话是会被界面/日志/Docs 当结论读的。判据搬进 ProcessLookupVerdict
        //   就是为了在这里用假读数钉死：什么形状算有戏、什么形状必须明说静默不命中。
        ProbeVerdictShapes138();

        // ★【1.0.140 · Docs/82 §三.2】"台上有没有会话"收成一份词表之后，它必须能被假读数钉死。
        //   这一组是<b>本批唯一能证 §三.2 的手段</b>：装机上要复现"探针正停在 Connecting 的那一秒
        //   恰好有一次订阅 Add"只能靠碰运气，而判据本身的三种形状（有会话 / 读不出 / 干净）
        //   全部是纯数据进、结论出。措辞也一起钉 —— 那几句话同时是 Docs/51/52/55/57 里的历史证据。
        SessionVocabularyShapes140();

        // ★【1.0.141 · 状态通道】快照 + 修订号：重复幂等、乱序丢弃、Epoch 换代、断连收敛、
        //   挂起恢复只认最后状态（靠 Age/Expired 判据）、内核可达与平台阶段正交。
        StatusChannelShapes141();

        // ★【1.0.154 · 宿主判据】旧判据"args 里出现 -ServerName 就算插件宿主"把 UI 进程
        //   也认成宿主（平台给两只都带 -ServerName，区别只在值的第一段是 App 还是 VpnHost）。
        //   这条判据写反了不抛异常，只会让后台注册、定时激活、CleanExit 三条链路静默消失 ——
        //   所以必须用实测的两条命令行原样钉在离线夹具里。
        HostArgShapes154();

        // ★【1.0.155 · 会话证据 pid 语义】session-live.txt 里只有一个 Pid 时，
        //   UI 进程写的那条会被当成宿主 pid（实测 "Live=0 Pid=25452" 覆盖插件 Live=1），
        //   用户于是被误报"宿主仍在"。角色必须与写入者绑定，读侧只认 Role=Plugin。
        SessionLiveShapes155();

        // ★【1.0.156 · P1】config.yaml 解析缓存的失效判据：离线点节点只改 selection.txt，
        //   只按 config 的 mtime 缓存会让界面永远显示旧选择 —— 必须把台账戳也进 key。
        ConfigViewCacheShapes156();

        // ★【1.0.156 · P3/P4】"读不出不产生边沿"与回填退避。两条在装机上都只表现为
        //   "每 2 秒一声日志"，离线不钉住就只能等用户撞上。
        PollEdgeShapes156();

        // ★【1.0.157 · 第 1 批】三条纯逻辑判据（不碰设备、不碰内核、不碰网络）：
        //   P1 切订阅"会重拨"的支不再白等 10 s 前台热重载；
        //   P3 连接列表的 UI 签名必须看见"条数不变但内容变了"；
        //   P6 revision 必须按"开始顺序"取号，迟到的旧读数不许覆盖新读数。
        SwitchReloadPolicyShapes157();
        KernelSignatureShapes157();
        RevisionStartOrderShapes157();

        // ★【1.0.158 · Docs/91 §五 A】"为安装更新退出宿主"的一次性请求判据。
        //   漏判 ⇒ 按钮永远回"宿主仍在运行"；误判 ⇒ 宿主（单入口时连 UI 一起）自我消失。
        //   两边都只在装机上表现为一句话，而且"复现一次更新被挡"要真装一次更新 ⇒ 只能离线钉。
        QuitRequestShapes158();

        // ★【Docs/96 · A 臂】物理出口落进内核配置的那一格。离线能钉的只有"装配形状"：
        //   名字怎么写进 YAML（引号/空格）、顶层两行能不能一起落地（旧写法只落第一行）、
        //   空名必须不写、同值必须幂等。真机上"这张卡对不对"只能由 Egress= 日志证明。
        InterfaceNameShapes96();

        // ★【1.0.170 · 复审加固】REST 控制器 / 监听面 / 高危顶层键锁定与剥离。
        ControllerExposureLockShapes170();

        Console.WriteLine(_fail == 0 ? "ALL OFFLINE TESTS PASSED" : _fail + " FAIL");
        return _fail == 0 ? 0 : 1;
    }

    // ── ① tolerance 锁死 ────────────────────────────────────────────────

    /// <summary>把 proxy-groups 段单独拎出来跑 LockUrlTestTolerance，返回改后的行。</summary>
    private static List<string> LockGroups(string groupsYaml)
    {
        var lines = new List<string>(groupsYaml.Replace("\r\n", "\n").Split('\n'));
        KernelConfig.LockUrlTestTolerance(lines);
        return lines;
    }

    private static int CountToleranceLines(List<string> lines) =>
        lines.Count(l => l.Trim().StartsWith("tolerance:"));

    private static void ToleranceBlockStyle()
    {
        // 块写法：type 在前、成员列表在中、tolerance 在后 —— 1.0.74 及以前<b>整组被跳过</b>
        //（内层扫描在第一条成员行就 break），实测内核里仍是 tolerance: 30。
        string y =
            "proxy-groups:\n" +
            "  - name: 自动优选\n" +
            "    type: url-test\n" +
            "    proxies:\n" +
            "      - 🇺🇸 01\n" +
            "      - 🇺🇸 02\n" +
            "    tolerance: 30\n" +
            "    lazy: true\n" +
            "  - name: 备用\n" +
            "    type: fallback\n" +
            "    proxies:\n" +
            "      - 🇭🇰 01\n" +
            "    timeout: 5000\n";

        var lines = LockGroups(y);
        Check("块写法: 成员行之后的 tolerance 被锁死",
              lines.Any(l => l.Trim() == "tolerance: 999999"), Join(lines));
        Check("块写法: 没有重复键（tolerance 只有一行）",
              CountToleranceLines(lines) == 1, "count=" + CountToleranceLines(lines));
        Check("块写法: fallback 组不动（它语义就是挂了才换）",
              !lines.Any(l => l.Contains("timeout: 999999")));
        Check("块写法: 缩进原样保留（四空格）",
              lines.Any(l => l == "    tolerance: 999999"), Join(lines));

        // 两个块写法组：各自锁各自的，不能把第一个的 tolerance 改两遍 / 漏改第二个。
        string two =
            "proxy-groups:\n" +
            "  - name: A\n" +
            "    type: url-test\n" +
            "    proxies:\n" +
            "      - a1\n" +
            "    tolerance: 30\n" +
            "  - name: B\n" +
            "    type: url-test\n" +
            "    proxies:\n" +
            "      - b1\n" +
            "    tolerance: 50\n";
        var tl = LockGroups(two);
        Check("块写法: 两个 url-test 组都锁",
              CountToleranceLines(tl) == 2 &&
              tl.All(l => !l.Trim().StartsWith("tolerance: 3") && !l.Trim().StartsWith("tolerance: 5")),
              Join(tl));
    }

    private static void ToleranceOtherShapes()
    {
        // tolerance 写在 type <b>之前</b>：只能改写那一行，不能补第二行（yaml.v3 对
        // 同一映射里的重复键是直接报错的 —— 那就是"改坏 YAML"）。
        string before =
            "proxy-groups:\n" +
            "  - name: A\n" +
            "    tolerance: 30\n" +
            "    type: url-test\n" +
            "    proxies:\n" +
            "      - a1\n";
        var bl = LockGroups(before);
        Check("键序倒置: 改写已有行而不是补新行",
              CountToleranceLines(bl) == 1 &&
              bl.Any(l => l.Trim() == "tolerance: 999999"), Join(bl));

        // 完全没有 tolerance 键：mihomo 的 url-test 默认是 0（更快就切），必须补写。
        string none =
            "proxy-groups:\n" +
            "  - name: A\n" +
            "    type: url-test\n" +
            "    proxies:\n" +
            "      - a1\n" +
            "      - a2\n";
        var nl = LockGroups(none);
        Check("无 tolerance 键: 按本组缩进补写一行",
              CountToleranceLines(nl) == 1 && nl.Any(l => l == "    tolerance: 999999"), Join(nl));

        // 行内流式（订阅最常见写法）：原有行为不能退化。
        string flow =
            "proxy-groups:\n" +
            "  - { name: A, type: url-test, proxies: [a1, a2], tolerance: 30 }\n" +
            "  - { name: B, type: url-test, proxies: [b1] }\n";
        var fl = LockGroups(flow);
        Check("行内写法: 数字值被替换",
              fl.Any(l => l.Contains("tolerance: 999999 }") || l.Contains("tolerance: 999999,")), Join(fl));
        Check("行内写法: 无键时补在 } 之前",
              fl.Count(l => l.Contains("tolerance: 999999")) == 2, Join(fl));

        // 端到端：走 Transform（含 dns/tun 注入），tolerance 仍是锁死的，且 JSON 兜底不碰。
        string sub =
            "mode: rule\n" +
            "proxy-groups:\n" +
            "  - name: A\n" +
            "    type: url-test\n" +
            "    proxies:\n" +
            "      - a1\n" +
            "    tolerance: 30\n";
        string outText = KernelConfig.Transform(sub, null, null, 0, "",
            out string splitNote, out string dnsNote);
        Check("Transform 端到端: 块写法 tolerance 已锁",
              outText.Contains("tolerance: 999999") && !outText.Contains("tolerance: 30"),
              splitNote + " / " + dnsNote);
        Check("Transform: 兜底 JSON 不被行式解析器碰",
              KernelConfig.Transform("{\"mode\":\"rule\"}", null, null, 0, "",
                  out _, out _) == "{\"mode\":\"rule\"}");
    }

    // ── ② 订阅条目计数 ──────────────────────────────────────────────────

    private static void SubscriptionCounts()
    {
        // 节点内部带嵌套列表（client-ips）——旧判据把 2 个数成 4。
        string y =
            "proxies:\n" +
            "  - name: A\n" +
            "    type: vless\n" +
            "    server: 1.2.3.4\n" +
            "    client-ips:\n" +
            "      - 10.0.0.1\n" +
            "      - 10.0.0.2\n" +
            "  - name: B\n" +
            "    type: ss\n" +
            "    cipher: aes-256-gcm\n" +
            "rules:\n" +
            "  - DOMAIN-SUFFIX,a.com,DIRECT\n" +
            "  - MATCH,Proxy\n" +
            "proxy-groups:\n" +
            "  - name: 美国 01 直连\n" +
            "    type: select\n" +
            "    proxies:\n" +
            "      - A\n" +
            "      - B\n" +
            "  - { name: 自动, type: url-test, proxies: [A, B], tolerance: 30 }\n";

        var info = SubscriptionView.Parse(y, y.Length, DateTime.Now);
        Check("计数: 嵌套列表不算节点（2 个就是 2 个）", info.NodeCount == 2, "node=" + info.NodeCount);
        Check("计数: 协议分布不虚高",
              info.Protocols.Sum(p => p.Value) == 2 &&
              info.Protocols.Any(p => p.Key == "vless") &&
              info.Protocols.Any(p => p.Key == "ss"),
              string.Join(",", info.Protocols.Select(p => p.Key + "×" + p.Value)));
        Check("计数: 规则 2 条", info.RuleCount == 2, "rule=" + info.RuleCount);
        Check("计数: 组 2 个，组名里的空格原样保留",
              info.GroupCount == 2 && info.GroupNames.Contains("美国 01 直连"),
              string.Join(" | ", info.GroupNames));

        // 行内流式订阅（多数机场的形态）不能因为加了缩进判据而数不到。
        string flow =
            "proxies:\n" +
            "  - { name: a, type: ss, server: 1.1.1.1 }\n" +
            "  - { name: b, type: trojan, server: 2.2.2.2 }\n" +
            "rules:\n" +
            "  - MATCH,DIRECT\n";
        var f = SubscriptionView.Parse(flow, flow.Length, DateTime.Now);
        Check("计数: 行内写法仍是 2 节点 1 规则",
              f.NodeCount == 2 && f.RuleCount == 1, $"node={f.NodeCount} rule={f.RuleCount}");

        // 零缩进列表（`proxies:` 后直接 `- name:`，YAML 合法写法）
        string flat =
            "proxies:\n" +
            "- name: a\n" +
            "  type: ss\n" +
            "- name: b\n" +
            "  type: vless\n" +
            "proxy-groups:\n" +
            "- { name: G, type: select, proxies: [a, b] }\n" +
            "rules:\n" +
            "- MATCH,G\n";
        var p = SubscriptionView.Parse(flat, flat.Length, DateTime.Now);
        Check("计数: 零缩进列表也能数对", p.NodeCount == 2, "node=" + p.NodeCount);
        Check("计数: 零缩进时下一段顶层键仍能收尾（组 1、规则 1）",
              p.GroupCount == 1 && p.RuleCount == 1, $"group={p.GroupCount} rule={p.RuleCount}");
    }

    // ── ③ /proxies 分类 ────────────────────────────────────────────────

    private const string ProxiesJson = """
    {"proxies":{
      "GLOBAL":{"name":"GLOBAL","type":"Selector","now":"A","all":["A","B","DIRECT"]},
      "A":{"name":"A","type":"SS","history":[{"delay":123}]},
      "B":{"name":"B","type":"Trojan","history":[]},
      "嵌套组":{"name":"嵌套组","type":"Selector","now":"A","all":["A","B"]},
      "美国 01 直连":{"name":"美国 01 直连","type":"URLTest","now":"B",
                     "all":["A","B","嵌套组","DIRECT","自动优选"]},
      "自动优选":{"name":"自动优选","type":"URLTest","now":"A","all":["A","B"],"history":[]},
      "DIRECT":{"name":"DIRECT","type":"Direct","all":["DIRECT"],"history":[]},
      "REJECT":{"name":"REJECT","type":"Reject","all":["REJECT"]}
    }}
    """;

    private static void ProxyClassification()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(ProxiesJson);
        var (groups, delay, byName, _) = MihomoController.ReadProxiesTable(doc.RootElement);

        Check("分类: GLOBAL 与内置策略不进可切换组表",
              groups.All(g => g.Name is not ("GLOBAL" or "DIRECT" or "REJECT")),
              string.Join(" | ", groups.Select(g => g.Name)));

        Check("分类: 嵌套组被标成组（不是节点）",
              byName["嵌套组"].IsGroup && byName["嵌套组"].Type == "Selector",
              byName["嵌套组"].ToString());
        Check("分类: 真节点不是组、不是策略，类型是协议名",
              !byName["A"].IsGroup && !byName["A"].IsBuiltin && byName["A"].Type == "SS");
        Check("分类: DIRECT 是内置策略、不算组",
              byName["DIRECT"].IsBuiltin && !byName["DIRECT"].IsGroup &&
              byName["DIRECT"].Type == "Direct");
        Check("分类: 延迟只挂在自己条目上（B 没测过）",
              delay.ContainsKey("A") && delay["A"] == 123 && !delay.ContainsKey("B"),
              string.Join(",", delay.Select(kv => kv.Key + "=" + kv.Value)));

        var g = groups.First(x => x.Name == "美国 01 直连");
        Check("分类: 组表按原样带上空格组名", g.Type == "URLTest" && g.Now == "B");

        // KernelView 层（UI 直接吃的结构）
        var members = g.Members.Select((name, idx) => (name, idx)).ToList();
        Check("分类: 成员数与 all 一致", members.Count == 5, "n=" + members.Count);

        // 用 KernelView 的 Group 记录复核"真节点数"与"能不能手选"
        var vm = new List<KernelView.Member>();
        foreach (string name in g.Members)
        {
            byName.TryGetValue(name, out var i);
            vm.Add(new KernelView.Member(name, delay.TryGetValue(name, out long d) ? d : -1L,
                i?.Type ?? "", i?.IsGroup ?? false, i?.IsBuiltin ?? false, i?.Now ?? "",
                i?.ProviderName ?? ""));
        }
        var kg = new KernelView.Group(g.Name, g.Type, g.Now, vm);
        Check("视图: 真节点数=2（A/B），组与策略不算", kg.RealNodeCount == 2, "real=" + kg.RealNodeCount);
        Check("视图: URLTest 组不可手选（安卓只在 Selector 才接点行动作）", !kg.IsUserSelectable);
        Check("视图: Selector 组可手选",
              new KernelView.Group("s", "Selector", "A", vm).IsUserSelectable);
    }

    // ── ④ select 参数拆分 ──────────────────────────────────────────────

    private static void SelectArgSplit()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(ProxiesJson);
        var groups = MihomoController.ReadProxiesTable(doc.RootElement).Groups;

        var (g1, n1) = MihomoController.SplitSelectArg("美国 01 直连 A", groups);
        Check("拆分: 组名带空格也能整名命中", g1 == "美国 01 直连" && n1 == "A", $"[{g1}] [{n1}]");

        var (g2, n2) = MihomoController.SplitSelectArg("美国 01 直连 嵌套组", groups);
        Check("拆分: 成员是嵌套组时也不误判组名", g2 == "美国 01 直连" && n2 == "嵌套组", $"[{g2}] [{n2}]");

        var (g3, n3) = MihomoController.SplitSelectArg("自动优选 A", groups);
        Check("拆分: 组名互为前缀时取最长（不误命中短名）", g3 == "自动优选" && n3 == "A", $"[{g3}] [{n3}]");

        var (g4, n4) = MihomoController.SplitSelectArg("A", groups);
        Check("拆分: 只给一段时当节点名、组名留空由调用方补", g4 == "" && n4 == "A", $"[{g4}] [{n4}]");

        var (g5, n5) = MihomoController.SplitSelectArg("不存在的组 A", groups);
        Check("拆分: 组名匹配不到才退回空格口径（报错才有的可抄）",
              g5 == "不存在的组" && n5 == "A", $"[{g5}] [{n5}]");

        // 旧口径在这里必然失败：第一个空格前是"美国"，而"美国"不是任何组名。
        var (g6, n6) = MihomoController.SplitSelectArg("美国 01 直连 B", groups);
        Check("拆分: 回归 —— 旧'第一个空格'口径会拆出半截组名",
              g6 == "美国 01 直连" && !groups.Any(x => x.Name == "美国"), $"[{g6}] [{n6}]");
    }

    // ── ⑤ 空壳不拨号：ReasonIfNoOutbound ───────────────────────────────

    /// <summary>拦（返回理由非空）时把理由原样带进检查输出，放行时给空串。</summary>
    private static void Blocked(string name, string config, bool shouldBlock)
    {
        string reason = KernelConfig.ReasonIfNoOutbound(config);
        Check(name + $"（应{(shouldBlock ? "拦" : "放行")}）",
              (reason.Length > 0) == shouldBlock,
              reason.Length > 0 ? "理由=" + reason : "放行");
    }

    private static void OutboundGuard()
    {
        // 插件内置兜底那份（ClashVpnPlugin.LoadMihomoConfig 的最后一支）—— 一个节点都没有。
        Blocked("兜底: 内置 JSON 兜底不算可用出站", """
            {
              "mode": "rule",
              "log-level": "info",
              "ipv6": false,
              "tun": { "enable": false, "stack": "gvisor" }
            }
            """, true);

        Blocked("兜底: JSON 里有 proxies 数组就放行",
            """{ "mode": "rule", "proxies": [ { "name": "A", "type": "ss" } ] }""", false);

        Blocked("兜底: 空配置", "", true);

        string twoNodes = """
            proxies:
              - name: A
                type: ss
                server: 1.2.3.4
              - name: B
                type: trojan
            proxy-groups:
              - name: 自动优选
                type: url-test
                proxies: [A, B]
            rules:
              - MATCH,自动优选
            """;
        Blocked("块写法: 两条命名节点就是可用出站", twoNodes, false);

        // 行内/锚点/!include：数不清条目 ≠ 没有条目。判据误杀 = 用户连不上网。
        Blocked("行内写法: flow 列表不能当空",
            """proxies: [{name: A, type: ss, server: 1.2.3.4}, {name: B, type: trojan}]""", false);
        Blocked("外部引入: !include 的节点由内核读文件",
            "proxies: !include proxies.yaml\nproxy-groups:\n  - name: g\n    type: select\n", false);
        Blocked("锚点写法: *ref 指向别处定义的节点",
            "proxies: *base\nx-base: &base [{name: A}]\n", false);

        // 只有 "-" 把 name 换行写：合法 YAML，条目在，就该放行。
        Blocked("块写法: 裸破折号（name 写在下一行）也算有条目",
            "proxies:\n  -\n    name: A\n    type: ss\n", false);

        Blocked("空壳: proxies 段是 []",
            "proxies: []\nproxy-groups:\n  - name: g\n    type: select\n    proxies: [DIRECT]\n", true);
        Blocked("空壳: proxies 段下面直接是下一个顶层键",
            "proxies:\nproxy-groups:\n  - name: g\n    type: select\n", true);
        Blocked("空壳: 根本没有 proxies 段",
            "mode: rule\ndns:\n  enhanced-mode: fake-ip\n", true);
        Blocked("空壳: 只有注释行的 proxies 段",
            "proxies:\n  # 这一份订阅把节点挪走了\nproxy-providers: {}\n", true);

        // proxy-providers 的节点由内核运行时自己拉，行数上看不见 ⇒ 放行，不能误杀。
        Blocked("providers: 块写法非空即放行",
            "proxy-providers:\n  p1:\n    type: http\n    url: https://x/y\n", false);
        Blocked("providers: 行内写法非空即放行",
            "proxy-providers: {p1: {type: http, url: https://x/y}}", false);

        // 判据本身出错时一律放行（catch 兜住）—— 这里用 null 走空串分支确认不抛。
        Check("健壮性: 判据不抛异常（null 也只当空配置拦下）",
              KernelConfig.ReasonIfNoOutbound(null!)!.Length > 0);

        // BOM 会让第一行键匹配不上；匹配不到 proxies 在这里等于拒绝连接 ⇒ 必须摘掉。
        Blocked("BOM: 首行带 BOM 的订阅不能被误杀", "\uFEFF" + twoNodes, false);

        // 端到端：Transform 改写后的订阅仍然放行（改写器不该把出站改掉）。
        string transformed = KernelConfig.Transform(twoNodes, null, null, 0, "",
            out _, out _);
        Blocked("端到端: Transform 之后照样放行", transformed, false);
    }

    // ── ⑥ 订阅形态校验（M1 / Q1 / Q2）───────────────────────────────────

    private static void SubscriptionShapeProbe()
    {
        // 纯 proxy-providers 订阅（无顶层 proxies:）—— Q1/Q2 第二点：旧判据会整体拒收。
        string providersOnly =
            "proxy-providers:\n" +
            "  p1:\n" +
            "    type: http\n" +
            "    url: https://x/y\n" +
            "proxy-groups:\n" +
            "  - name: g\n" +
            "    type: select\n" +
            "    use: [p1]\n";
        var a = SubscriptionShape.ProbeShape(providersOnly);
        Check("形态: 纯 proxy-providers 订阅被接受（不误拒）", a.Ok, a.Error ?? "");

        // 标准带 proxies: 的订阅。
        string normal = "proxies:\n  - { name: a, type: ss }\n";
        Check("形态: 标准 proxies 订阅被接受", SubscriptionShape.ProbeShape(normal).Ok);

        // HTML 错误页（首字符 <）—— Q2 第三点：含 "proxies" 字眼的网关页旧判据会误收并覆盖缓存。
        string htmlPage =
            "<html><body><h1>403 Forbidden</h1><p>please login to view proxies</p></body></html>";
        var h = SubscriptionShape.ProbeShape(htmlPage);
        Check("形态: HTML 错误页被拒（首字符 <）", !h.Ok, h.Error ?? "");

        // <!DOCTYPE 形态。
        string docType = "<!DOCTYPE html><html><body>access denied, no proxies here</body></html>";
        Check("形态: <!DOCTYPE 页面被拒", !SubscriptionShape.ProbeShape(docType).Ok);

        // 正文夹带 <html 但不在开头 —— 仍应拒（错误页常见形态）。
        string midHtml = "HTTP/1.1 200 OK\n<html><body>proxies list</body></html>";
        Check("形态: 正文含 <html 被拒", !SubscriptionShape.ProbeShape(midHtml).Ok);

        // 没有顶层键的纯文本（既不是 YAML 订阅也不是 HTML）。
        string garbage = "this is just some random text without any clash keys";
        Check("形态: 无顶层键的纯文本被拒", !SubscriptionShape.ProbeShape(garbage).Ok);

        // 空内容。
        Check("形态: 空/空白内容被拒", !SubscriptionShape.ProbeShape("   ").Ok);

        // 注释里写了 proxies: 但不在行首 —— 不应误判为顶层键。
        string commentOnly = "# 说明：proxies: 写在注释里\nrules:\n  - MATCH,DIRECT\n";
        Check("形态: 仅注释里出现键名不算（无真实顶层键）",
              !SubscriptionShape.ProbeShape(commentOnly).Ok);
    }

    // ── ⑦ 提供方识别（M2 / Q3）─────────────────────────────────────────

    private static void ProviderView()
    {
        // inline 提供方 + payload 节点；顶层无 proxies: —— Q3：旧版数成 0 节点。
        string inline =
            "proxy-providers:\n" +
            "  p1:\n" +
            "    type: inline\n" +
            "    payload:\n" +
            "      - name: n1\n" +
            "        type: ss\n" +
            "        server: 1.1.1.1\n" +
            "      - name: n2\n" +
            "        type: trojan\n" +
            "        server: 2.2.2.2\n" +
            "proxy-groups:\n" +
            "  - name: g\n" +
            "    type: select\n" +
            "    use: [p1]\n";
        var i1 = SubscriptionView.Parse(inline, inline.Length, DateTime.Now);
        Check("提供方: inline 提供方被识别（ProviderCount=1）",
              i1.ProviderCount == 1, "prov=" + i1.ProviderCount);
        Check("提供方: inline 的 payload 节点被数到（InlineProviderNodes=2）",
              i1.InlineProviderNodes == 2, "inline=" + i1.InlineProviderNodes);
        Check("提供方: HasProviders 为真", i1.HasProviders);
        Check("提供方: 纯提供方订阅不再显示 0 节点（shown = 0+2 = 2）",
              (i1.NodeCount + i1.InlineProviderNodes) == 2,
              "shown=" + (i1.NodeCount + i1.InlineProviderNodes));

        // http 提供方：节点是内核运行时拉的，行式数不到 ⇒ ProviderCount=1 但 InlineProviderNodes=0。
        string http =
            "proxy-providers:\n" +
            "  p2:\n" +
            "    type: http\n" +
            "    url: https://x/y\n" +
            "    interval: 3600\n";
        var i2 = SubscriptionView.Parse(http, http.Length, DateTime.Now);
        Check("提供方: http 提供方被识别但数不到节点",
              i2.ProviderCount == 1 && i2.InlineProviderNodes == 0,
              $"prov={i2.ProviderCount} inline={i2.InlineProviderNodes}");

        // 普通订阅不应被误标为含提供方。
        string normal = "proxies:\n  - { name: a, type: ss }\n";
        var i3 = SubscriptionView.Parse(normal, normal.Length, DateTime.Now);
        Check("提供方: 普通订阅 ProviderCount=0 且 HasProviders 为假",
              i3.ProviderCount == 0 && !i3.HasProviders);

        // 列表写法（每项 - name:）也应被正确数到（映射写法是上面那条，两条互补）。
        string listForm =
            "proxy-providers:\n" +
            "  - name: lp1\n" +
            "    type: inline\n" +
            "    payload:\n" +
            "      - name: ln1\n" +
            "        type: ss\n" +
            "      - name: ln2\n" +
            "        type: ss\n" +
            "      - name: ln3\n" +
            "        type: ss\n";
        var i4 = SubscriptionView.Parse(listForm, listForm.Length, DateTime.Now);
        Check("提供方: 列表写法也被识别（ProviderCount=1, InlineProviderNodes=3）",
              i4.ProviderCount == 1 && i4.InlineProviderNodes == 3,
              $"prov={i4.ProviderCount} inline={i4.InlineProviderNodes}");
    }

    // ── ⑧ relay 组可手选（M3 / Q6 / Q7）────────────────────────────────

    private const string RelayJson = """
    {"proxies":{
      "A":{"name":"A","type":"SS","history":[]},
      "B":{"name":"B","type":"Trojan","history":[]},
      "中继":{"name":"中继","type":"Relay","now":"A","all":["A","B"]},
      "负载":{"name":"负载","type":"LoadBalance","now":"A","all":["A","B"],"history":[]}
    }}
    """;

    private static void RelaySelectable()
    {
        // Q6/Q7：relay 与 Selector 同属手动组，应可手选；LoadBalance 仍不可手选。
        var empty = new System.Collections.Generic.List<KernelView.Member>();
        Check("组: Relay 组可手选（驼峰）",
              new KernelView.Group("r", "Relay", "A", empty).IsUserSelectable);
        Check("组: relay 组可手选（配置写法）",
              new KernelView.Group("r", "relay", "A", empty).IsUserSelectable);
        Check("组: Selector 组可手选",
              new KernelView.Group("s", "Selector", "A", empty).IsUserSelectable);
        Check("组: URLTest 组不可手选（自动组）",
              !new KernelView.Group("u", "URLTest", "A", empty).IsUserSelectable);
        Check("组: LoadBalance 组不可手选（保持只读）",
              !new KernelView.Group("l", "LoadBalance", "A", empty).IsUserSelectable);

        // 底层 ReadProxiesTable 把 Relay 收进组表（IsSelectableGroupType 认 relay）；
        // LoadBalance 也仍收进组表，只是 UI 层 IsUserSelectable 判定其不可手选。
        using var doc = System.Text.Json.JsonDocument.Parse(RelayJson);
        var groups = MihomoController.ReadProxiesTable(doc.RootElement).Groups;
        Check("组: ReadProxiesTable 把 Relay 组收进组表",
              groups.Any(g => g.Name == "中继" && g.Type == "Relay"),
              string.Join(" | ", groups.Select(g => g.Name + ":" + g.Type)));
        Check("组: ReadProxiesTable 仍把 LoadBalance 收进组表（仅 UI 层不可手选）",
              groups.Any(g => g.Name == "负载" && g.Type == "LoadBalance"));
    }

    // ── ⑨ 提供方节点来源（M4 / Q8）─────────────────────────────────────

    private const string ProviderNameJson = """
    {"proxies":{
      "GLOBAL":{"name":"GLOBAL","type":"Selector","now":"直给节点","all":["直给节点","节点P1","DIRECT"]},
      "直给节点":{"name":"直给节点","type":"SS","history":[]},
      "节点P1":{"name":"节点P1","type":"Trojan","provider-name":"我的提供方","history":[]},
      "DIRECT":{"name":"DIRECT","type":"Direct","all":["DIRECT"]}
    }}
    """;

    private static void ProviderNameFlow()
    {
        // Q8：官方 GET /proxies 把提供方节点提升为顶层条目并附 provider-name。
        using var doc = System.Text.Json.JsonDocument.Parse(ProviderNameJson);
        var (_, _, byName, _) = MihomoController.ReadProxiesTable(doc.RootElement);

        Check("来源: 提供方节点带 provider-name",
              byName.TryGetValue("节点P1", out var p) && p.ProviderName == "我的提供方",
              byName.TryGetValue("节点P1", out var pp) ? pp.ProviderName ?? "(缺失)" : "(键缺失)");

        Check("来源: 订阅直给节点不带 provider-name",
              byName.TryGetValue("直给节点", out var d) && d.ProviderName.Length == 0);

        // 流经 KernelView.Member（UI 副标题依赖它）。
        Check("来源: provider-name 流经 KernelView.Member",
              MemberProviderName(byName, "节点P1") == "我的提供方");
    }

    private static string MemberProviderName(
        System.Collections.Generic.Dictionary<string, MihomoController.ProxyInfo> byName, string name)
    {
        byName.TryGetValue(name, out var i);
        var m = new KernelView.Member(name, -1L, i?.Type ?? "", i?.IsGroup ?? false,
            i?.IsBuiltin ?? false, i?.Now ?? "", i?.ProviderName ?? "");
        return m.ProviderName;
    }

    // ── ★【1.0.81 · Q4】选择持久化编解码往返 ─────────────────────────────

    private static void SelectionStoreRoundTrip()
    {
        // Q4：组名/节点名常带空格、中文、emoji，甚至字面量 "="，必须用 UrlEncode
        //   才能安全"按第一个 = 切"。这里钉死往返与非法行处理。
        (string g, string n)[] cases =
        {
            ("美国 01 直连", "香港节点 A"),
            ("组=名", "节点=名"),                       // 字面量 "=" 不能破坏切分
            ("中文组", "🚀 节点"),
            (" 首尾空格组 ", " 节点 "),
            ("", "空组被拒绝"),
        };
        foreach (var (g, n) in cases)
        {
            if (g.Length == 0)
            {
                var (dg, dn) = SelectionStore.DecodeLine(SelectionStore.EncodeLine(g, n));
                Check("选择编解码: 空组名编码后不可还原",
                      dg == null && dn == null);
                continue;
            }
            string line = SelectionStore.EncodeLine(g, n);
            var (rg, rn) = SelectionStore.DecodeLine(line);
            Check($"选择编解码: 往返一致 [{g}]",
                  rg == g && rn == n,
                  $"got=({rg ?? "null"},{rn ?? "null"})");
        }

        // 非法行：注释 / 空 / 无 "="。
        Check("选择编解码: 注释行被忽略", SelectionStore.DecodeLine("# 注释").Item1 == null);
        Check("选择编解码: 空行被忽略",   SelectionStore.DecodeLine("   ").Item1 == null);
        Check("选择编解码: 无 = 被忽略",  SelectionStore.DecodeLine("只有组名").Item1 == null);
    }

    // ── ★【1.0.81 · M7/Q10】GET /providers/proxies 解析 ───────────────────────

    private static void ProviderTable()
    {
        // ★ 官方 GET /providers/proxies 的真实形态：providers 是个对象，
        //   每个提供方有 vehicleType（Http/File/Inline）、proxies 数组（已加载节点）、
        //   updatedAt、以及仅 http 订阅才有的 subscriptionInfo（流量/到期）。
        string json = @"{
          ""providers"": {
            ""机场A"": {
              ""name"": ""机场A"",
              ""vehicleType"": ""Http"",
              ""proxies"": [ {""name"":""n1""}, {""name"":""n2""}, {""name"":""n3""} ],
              ""updatedAt"": ""2024-01-01T00:00:00Z"",
              ""subscriptionInfo"": { ""upload"": 100, ""download"": 200, ""total"": 1000, ""expire"": 1700000000000 }
            },
            ""本地B"": {
              ""name"": ""本地B"",
              ""vehicleType"": ""File"",
              ""proxies"": [ {""name"":""x""} ]
            }
          }
        }";
        using var doc = JsonDocument.Parse(json);
        var list = MihomoController.ReadProvidersTable(doc.RootElement);

        Check("提供方: 解析出 2 个提供方", list.Count == 2, $"got={list.Count}");
        var a = list.FirstOrDefault(p => p.Name == "机场A");
        var b = list.FirstOrDefault(p => p.Name == "本地B");
        Check("提供方: 机场A vehicleType=Http", a?.VehicleType == "Http");
        Check("提供方: 机场A 节点数=3", a?.NodeCount == 3, $"got={a?.NodeCount}");
        Check("提供方: 机场A updatedAt 已读", (a?.UpdatedAt?.Length ?? 0) > 0);
        Check("提供方: 机场A 订阅总量=1000", a?.SubTotal == 1000, $"got={a?.SubTotal}");
        Check("提供方: 机场A 订阅到期已读", a?.SubExpire == 1700000000000, $"got={a?.SubExpire}");
        Check("提供方: 本地B vehicleType=File", b?.VehicleType == "File");
        Check("提供方: 本地B 节点数=1", b?.NodeCount == 1, $"got={b?.NodeCount}");
        Check("提供方: 本地B 无订阅信息（total=0）", b?.SubTotal == 0);

        // 缺 providers 键 / 空对象 → 空列表，不抛。
        using var empty = JsonDocument.Parse("{ \"proxies\": {} }");
        var e = MihomoController.ReadProvidersTable(empty.RootElement);
        Check("提供方: 无 providers 段返回空列表", e.Count == 0);

        // 提供方缺 name 字段 → 兜底用对象 key。
        using var noname = JsonDocument.Parse("{ \"providers\": { \"兜底名\": { \"vehicleType\": \"Inline\", \"proxies\": [] } } }");
        var n = MihomoController.ReadProvidersTable(noname.RootElement);
        Check("提供方: 缺 name 时用对象 key 兜底", n.Count == 1 && n[0].Name == "兜底名");
    }

    // ── ★【1.0.81 · M8/Q12】重载结果解析：核心拒收/异常必须判成失败 ────────────

    private static void ReloadAcceptance()
    {
        // ★ Q12 的核心：RunReloadAsync 把内核对非法配置的拒收（非 2xx + 原因）拼进文本，
        //   这里据"重载成功"前缀判真值。只有真正的 2xx 才算成功，其余一律失败 ——
        //   否则"落盘即成功"会把核心拒绝伪装成"已拉取/已切"假成功。
        Check("重载接受度: 2xx 才算成功",
              MihomoController.IsReloadSuccess("重载成功（HTTP 200）：C:\\x\\config.kernel.yaml"));
        Check("重载接受度: 404 拒收算失败",
              !MihomoController.IsReloadSuccess("重载失败（HTTP 404）：path is not a absolute path"));
        Check("重载接受度: 400 解析错误算失败",
              !MihomoController.IsReloadSuccess("重载失败（HTTP 400）：parse error at line 3"));
        Check("重载接受度: 请求没发出去算失败",
              !MihomoController.IsReloadSuccess("reload 失败: System.Net.Http.HttpRequestException: 连接被拒绝"));
        Check("重载接受度: 缺参数算失败",
              !MihomoController.IsReloadSuccess("reload 需要参数：reload <config.kernel.yaml 的绝对路径>"));
        Check("重载接受度: null 算失败", !MihomoController.IsReloadSuccess(null!));
    }

    // ── ★【1.0.81 · Q13 收尾】订阅重名检测 ─────────────────────────────
    // 节点名 / 组名 / 内置策略保留名共享 mihomo 的扁平命名空间，重名会被内核折叠或
    // 报错且行为未定义。这里在"唯一能观察重名"的订阅解析层把重名抓出来。

    private static void DuplicateNames()
    {
        // 两个节点同名（proxies: 列表里出现两次）—— mihomo 未定义行为，必须报。
        string sameNode =
            "proxies:\n" +
            "  - name: A\n" +
            "    type: ss\n" +
            "    server: 1.1.1.1\n" +
            "  - name: A\n" +
            "    type: trojan\n" +
            "    server: 2.2.2.2\n" +
            "proxy-groups:\n" +
            "  - name: G\n" +
            "    type: select\n" +
            "    proxies: [A]\n";
        var d1 = SubscriptionView.Parse(sameNode, sameNode.Length, DateTime.Now);
        Check("重名: 两个同名节点被检出（DuplicateNames 含 A）",
              d1.HasDuplicateNames && d1.DuplicateNames.Contains("A"),
              string.Join(",", d1.DuplicateNames));

        // 节点名 == 组名：撞进同一个扁平命名空间，内核会折叠/报错。
        string nodeEqGroup =
            "proxies:\n" +
            "  - name: X\n" +
            "    type: ss\n" +
            "proxy-groups:\n" +
            "  - name: X\n" +
            "    type: select\n" +
            "    proxies: [X]\n";
        var d2 = SubscriptionView.Parse(nodeEqGroup, nodeEqGroup.Length, DateTime.Now);
        Check("重名: 节点名与组名相同被检出（含 X）",
              d2.HasDuplicateNames && d2.DuplicateNames.Contains("X"),
              string.Join(",", d2.DuplicateNames));

        // 节点名撞内置策略保留名（DIRECT）：同样是内核会折叠的冲突。
        string hitsBuiltin =
            "proxies:\n" +
            "  - name: DIRECT\n" +
            "    type: ss\n" +
            "proxy-groups:\n" +
            "  - name: g\n" +
            "    type: select\n" +
            "    proxies: [DIRECT]\n";
        var d3 = SubscriptionView.Parse(hitsBuiltin, hitsBuiltin.Length, DateTime.Now);
        Check("重名: 节点名撞内置策略保留名被检出（含 DIRECT）",
              d3.HasDuplicateNames && d3.DuplicateNames.Contains("DIRECT"),
              string.Join(",", d3.DuplicateNames));

        // 干净的订阅：节点名与组名都不重、也不撞保留名 → 无重名。
        string clean =
            "proxies:\n" +
            "  - name: a\n" +
            "    type: ss\n" +
            "  - name: b\n" +
            "    type: trojan\n" +
            "proxy-groups:\n" +
            "  - name: g\n" +
            "    type: select\n" +
            "    proxies: [a, b]\n";
        var c = SubscriptionView.Parse(clean, clean.Length, DateTime.Now);
        Check("重名: 干净订阅 DuplicateNames 为空",
              !c.HasDuplicateNames && c.DuplicateNames.Count == 0,
              string.Join(",", c.DuplicateNames));
    }

    // ── ★【1.0.81 · Q11 收尾】/proxies 同名碰撞感知 ──────────────────────
    // 扁平 ByName 字典一旦遇到同名条目会静默覆盖、元数据错位。这里确认：正常响应
    // Duplicates=0（碰撞感知已接线、且良构输入不触发），且"嵌套组 vs 真节点"的
    // 成员分类在组作用域内是稳的（这正是 Q11 残留的那条展示层风险）。

    private const string CollisionJson = """
    {"proxies":{
      "G":{"name":"G","type":"Selector","now":"A","all":["A","嵌套组","DIRECT"]},
      "A":{"name":"A","type":"SS","history":[{"delay":88}]},
      "嵌套组":{"name":"嵌套组","type":"Selector","now":"A","all":["A"]},
      "DIRECT":{"name":"DIRECT","type":"Direct","all":["DIRECT"]}
    }}
    """;

    private static void NameCollision()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(CollisionJson);
        var (groups, delay, byName, duplicates) = MihomoController.ReadProxiesTable(doc.RootElement);

        // 良构响应不应触发碰撞计数（证明碰撞感知已接线且正常输入为 0）。
        Check("碰撞: 良构 /proxies 响应 Duplicates=0",
              duplicates == 0, "duplicates=" + duplicates);

        // 关键分类稳健性：组 G 的成员同时含真节点(A)、嵌套组(嵌套组)、内置策略(DIRECT)，
        // 三者必须各自标对——不能因为扁平 ByName 而把嵌套组误标成节点、或把 DIRECT 当成节点。
        Check("碰撞: 嵌套组成员被正确标成组（不是节点）",
              byName["嵌套组"].IsGroup && !byName["嵌套组"].IsBuiltin,
              byName["嵌套组"].ToString());
        Check("碰撞: 真节点 A 不被误标成组/策略",
              !byName["A"].IsGroup && !byName["A"].IsBuiltin && byName["A"].Type == "SS");
        Check("碰撞: DIRECT 仍是内置策略", byName["DIRECT"].IsBuiltin);
        Check("碰撞: 延迟只挂在节点 A 上（嵌套组/策略无延迟）",
              delay.TryGetValue("A", out long d) && d == 88 && !delay.ContainsKey("嵌套组"),
              string.Join(",", delay.Select(kv => kv.Key + "=" + kv.Value)));

        // 流经 KernelView：组 G 的真节点数应为 1（A），嵌套组与 DIRECT 都不算节点。
        var vm = new List<KernelView.Member>();
        var g = groups.First(x => x.Name == "G");
        foreach (string name in g.Members)
        {
            byName.TryGetValue(name, out var i);
            vm.Add(new KernelView.Member(name, delay.TryGetValue(name, out long dd) ? dd : -1L,
                i?.Type ?? "", i?.IsGroup ?? false, i?.IsBuiltin ?? false, i?.Now ?? "",
                i?.ProviderName ?? ""));
        }
        var kg = new KernelView.Group(g.Name, g.Type, g.Now, vm);
        Check("碰撞: 组 G 真节点数=1（嵌套组/策略不计），分类稳健",
              kg.RealNodeCount == 1, "real=" + kg.RealNodeCount);
    }

    // ── ★【1.0.84】成员行的"组 vs 节点"判定（安卓版一列混排所需的数据面） ──
    // 症状：<c>🔰 选择节点</c> 这个<b>组</b>在成员区里是一行和真节点完全同款的按钮
    // （1.0.75 把分类算对了、但呈现层没变）⇒ 哥哥报的"选择节点还是显示成一个节点"。
    // 1.0.84 先按"三块分栏 + 进组按钮"做过一版，那是<b>自创</b>、不是安卓；已收回成
    // 安卓原形：顶部一排=组页签、下面一块=该组那一页（标题=组名）、<b>页内一列混排</b>，
    // 组行靠"加粗 + 灰字副标题"与节点行拉开层级。于是这里钉的是<b>那一列依赖的数据面</b>：
    //   ① 顺序必须还是内核给的 <c>all</c> 原序（分档/重排会把订阅作者的顺序弄丢）；
    //   ② 组行要能认出自己是组，并拿到<b>自己</b>的类型/现值/真节点数（副标题三样）；
    //   ③ 延迟只挂真节点，不挂组；
    //   ④ "能不能手选"全工程一份判据（Q7 分过叉）。
    // 夹具形状 = 装机实测那份 iKuuu_V2（📺 动画疯 = [🔰 选择节点, DIRECT]，
    // 🔰 选择节点 = 真节点 + DIRECT），节点数缩到 2 个好看清。

    private const string NestedJson = """
    {"proxies":{
      "🔰 选择节点":{"name":"🔰 选择节点","type":"Selector","now":"🇯🇵 日本1","all":["🇯🇵 日本1","🇯🇵 日本2","DIRECT"]},
      "📺 动画疯":{"name":"📺 动画疯","type":"Selector","now":"🔰 选择节点","all":["🔰 选择节点","DIRECT"]},
      "自动优选":{"name":"自动优选","type":"URLTest","now":"🇯🇵 日本1","all":["🇯🇵 日本1","DIRECT"]},
      "套壳自动":{"name":"套壳自动","type":"Selector","now":"自动优选","all":["自动优选","DIRECT"]},
      "🇯🇵 日本1":{"name":"🇯🇵 日本1","type":"Vmess","history":[{"delay":120}]},
      "🇯🇵 日本2":{"name":"🇯🇵 日本2","type":"Vmess"},
      "DIRECT":{"name":"DIRECT","type":"Direct","all":["DIRECT"]}
    }}
    """;

    private static void MemberRows()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(NestedJson);
        var (gs, delay, byName, dup) = MihomoController.ReadProxiesTable(doc.RootElement);
        var groups = KernelView.BuildGroups(gs, byName, delay);

        Check("行: 夹具本身无同名碰撞（判据不掺水）", dup == 0, "duplicates=" + dup);

        var anime = KernelView.Find(groups, "📺 动画疯");
        Check("行: 成员顺序 = 内核给的 all 原序（一列混排、不重排不分块）",
              anime is not null &&
              anime.Members[0].Name == "🔰 选择节点" && anime.Members[1].Name == "DIRECT",
              string.Join(" | ", anime!.Members.Select(m => m.Name)));

        var head = anime.Members[0];
        Check("行: 组行认得出自己是组，且自带类型与现值（副标题三样齐）",
              head.IsGroup && !head.IsBuiltin && head.Type == "Selector" && head.Now == "🇯🇵 日本1",
              head.ToString());
        var sub = KernelView.Find(groups, head.Name);
        Check("行: 组行副标题里的『真节点』取子组自己的计数（=2），不是父组的（=0）",
              sub is not null && sub.RealNodeCount == 2 && anime.RealNodeCount == 0,
              $"子组={sub?.RealNodeCount} 父组={anime.RealNodeCount}");
        Check("行: 组行自己没有延迟（延迟只挂真节点，安卓同一口径）",
              head.DelayMs == -1 && anime.Members[1].DelayMs == -1,
              $"组={head.DelayMs} DIRECT={anime.Members[1].DelayMs}");
        var selector = KernelView.Find(groups, "🔰 选择节点")!;
        Check("行: 真节点行带协议类型与延迟，未测的节点 delay=-1（UI 据此不画胶囊）",
              selector.Members[0].Type == "Vmess" && selector.Members[0].DelayMs == 120 &&
              selector.Members[1].DelayMs == -1,
              $"n1={selector.Members[0].DelayMs} n2={selector.Members[1].DelayMs}");
        Check("行: 内置策略单列一档（IsBuiltin，既不是组也不算真节点）",
              anime.Members[1].IsBuiltin && !anime.Members[1].IsGroup &&
              selector.RealNodeCount == 2 && selector.Members.Count == 3,
              $"DIRECT={anime.Members[1].IsBuiltin} real={selector.RealNodeCount}");

        // 能不能手选：全工程一份判据，组与"成员是不是可手选的子组"共用同一个函数。
        var auto = KernelView.Find(groups, "自动优选")!;
        var shell = KernelView.Find(groups, "套壳自动")!;
        Check("行: 手选判据同源 —— Selector 可、URLTest 不可；自动组的成员照样算子组",
              selector.IsUserSelectable && anime.IsUserSelectable &&
              !auto.IsUserSelectable && KernelView.IsUserSelectableType("Selector") &&
              !KernelView.IsUserSelectableType("URLTest") &&
              shell.Members[0].IsGroup && shell.Members[0].Name == "自动优选",
              $"select={selector.IsUserSelectable} urltest={auto.IsUserSelectable}");

        // Find 必须 Ordinal 原样比：组名带 emoji、带空格是订阅常态，任何规范化都会找不到组。
        Check("行: Find 原样匹配（多一个前导空格 / 去掉空格 都找不到）",
              sub != null && KernelView.Find(groups, " 🔰 选择节点") is null &&
              KernelView.Find(groups, "🔰选择节点") is null);
    }

    // ── ★【1.0.93】组测速（安卓那枚 ⚡）：路由拼装 + 响应解析 ──────────────────
    // 【为什么这轮重写这里】旧实现打的是 <c>PUT /proxies/{组}/healthcheck</c> —— 那是
    //   <b>clash premium 的老 API，本内核 mihomo 没有这条路由</b>（官方
    //   hub/route/proxies.go:26-33 里 /proxies/{name} 只挂 GET /、GET /delay、PUT /、DELETE /），
    //   点一次必吃 404 ⇒ 这就是"测速不可用"的本体。
    //   新路 = GET /group/{组}/delay?timeout=&url=（官方 hub/route/groups.go:21-26、69-93）。
    // 【能离线钉的两件事】① URL 拼装：组名编码、timeout 必填、组自己的 testUrl 优先并编码；
    //   ② 响应解析：官方成功体是裸 map[string]uint16 且<b>只含拨通的节点</b>
    //   （groupbase.go:245-251 仅在 err==nil 时写表），504 的错误体同为对象但值是字符串
    //   ⇒ 靠"值必须是数字"把两种形状一次分开。

    private static void GroupHealthCheckUrl()
    {
        const string Prefix = "http://127.0.0.1:9090/group/";

        string plain = MihomoController.GroupHealthCheckUrl("G", "", 8000);
        Check("测速: 路由形状 = /group/{组}/delay（不再是 /proxies/…/healthcheck）",
              plain.StartsWith(Prefix + "G/delay?") &&
              !plain.Contains("/proxies/") && !plain.Contains("healthcheck"), plain);

        Check("测速: timeout 原样进 query（官方 ParseInt 失败直接 400，少它等于这一枪没打出去）",
              plain.Contains("?timeout=8000&url="), plain);

        Check("测速: 组没配 testUrl 时用兜底地址（与单节点 delay 通道同一个地址，不另立标准）",
              plain.EndsWith("&url=" + System.Uri.EscapeDataString(MihomoController.DefaultGroupTestUrl)),
              plain);

        string emoji = MihomoController.GroupHealthCheckUrl("🔰 选择节点", "", 5000);
        Check("测速: emoji + 空格的组名按 EscapeDataString 原样编码（不多编、不漏编）",
              emoji.StartsWith(Prefix + System.Uri.EscapeDataString("🔰 选择节点") + "/delay"), emoji);

        // 关键防线：组名里的 "/" 必须被编码掉，否则路由被切成两段、打到别的接口上。
        string slashy = MihomoController.GroupHealthCheckUrl("加速/代理", "", 5000);
        Check("测速: 组名里的 / 被编码成 %2F（否则一条请求落在两段路由）",
              slashy.StartsWith(Prefix + "%E5%8A%A0%E9%80%9F%2F%E4%BB%A3%E7%90%86/delay"), slashy);

        string own = MihomoController.GroupHealthCheckUrl("G",
            "http://x.example.com/generate_204?a=1&b=2", 8000);
        Check("测速: 组自己配的 testUrl 优先用（不覆盖机场的设定）",
              own.EndsWith("&url=" + System.Uri.EscapeDataString(
                  "http://x.example.com/generate_204?a=1&b=2")), own);
        Check("测速: 带 & 的测速地址编码后只剩一个裸 &（query 不被截断）",
              own.LastIndexOf('&') == own.IndexOf("&url=", StringComparison.Ordinal), own);

        using var ok = JsonDocument.Parse("""{"🇯🇵 日本1":123,"🇭🇰 香港2":45}""");
        var dm = MihomoController.ReadGroupDelayMap(ok.RootElement);
        Check("测速解析: 裸对象按 名字→延迟 收下（节点名原样，不做加工）",
              dm.Count == 2 && dm["🇯🇵 日本1"] == 123 && dm["🇭🇰 香港2"] == 45,
              string.Join(",", dm.Select(kv => kv.Key + "=" + kv.Value)));

        using var err = JsonDocument.Parse("""{"error":"get delay: all proxies timeout"}""");
        Check("测速解析: 错误体不算任何节点（全组不通时官方回 504 + 字符串值，两种形状靠值类型分）",
              MihomoController.ReadGroupDelayMap(err.RootElement).Count == 0);

        using var mixed = JsonDocument.Parse("""{"活的":7,"死的":0,"没测过":null}""");
        var dm2 = MihomoController.ReadGroupDelayMap(mixed.RootElement);
        Check("测速解析: 数字值原样留下（0 是官方「本轮不通」的写法，渲染归上层），非数字跳过",
              dm2.Count == 2 && dm2["死的"] == 0 && dm2["活的"] == 7,
              string.Join(",", dm2.Select(kv => kv.Key + "=" + kv.Value)));

        using var arr = JsonDocument.Parse("[]");
        Check("测速解析: 不是对象（异常形状）给空表，不抛",
              MihomoController.ReadGroupDelayMap(arr.RootElement).Count == 0);
    }

    // ── ★【1.0.118 · 配置视图】ConfigNodeView：内核不可达时的节点浏览判据 ──────
    // 【为什么这组测试值得存在】本批的主修是把代理页的数据源从"只有内核 REST"
    //   扩成"REST 不可达时回退到磁盘订阅原文"。这条回退全是行式解析（flow/块/
    //   引号/注释/BOM/嵌套子列表），与 ②③⑤ 同属"不需要设备、不碰网络就能钉死"的
    //   判据 —— 而它一旦数错，界面上"预设选了谁"就会与下次回放的 PUT 内容分叉。

    /// <summary>两种节点写法共用的块形状预期：G=[日本 01(ss,1.2.3.4,8443), 自动, DIRECT, 未知]。</summary>
    private const string FlowConfig =
        "mode: rule\n" +
        "proxies:\n" +
        "  - { name: '日本 01', type: ss, server: 1.2.3.4, port: 8443, cipher: 'aes-256-gcm', password: 'a:1 #2' }\n" +
        "  - { name: 香港 02, type: trojan, server: 5.6.7.8, port: 443 }\n" +
        "proxy-groups:\n" +
        "  - { name: 节点选择, type: select, proxies: ['日本 01', 香港 02, DIRECT] }\n" +
        "  - { name: 自动, type: url-test, proxies: ['日本 01', 香港 02], url: 'http://x/g', interval: 60 }\n" +
        "  - { name: 门户, type: select, proxies: [节点选择, 自动, DIRECT] }\n" +
        "rules:\n" +
        "  - MATCH,节点选择\n";

    /// <summary>与 FlowConfig 同语义的块写法（含裸破折号条目与行尾注释）。</summary>
    private const string BlockConfig =
        "proxies:\n" +
        "  - name: '日本 01'\n" +
        "    type: ss\n" +
        "    server: 1.2.3.4\n" +
        "    port: 8443   # 端口带尾注\n" +
        "    client-ips:\n" +
        "      - 10.0.0.1\n" +
        "      - 10.0.0.2\n" +
        "  -\n" +
        "    name: 香港 02\n" +
        "    type: trojan\n" +
        "    server: 5.6.7.8\n" +
        "    port: 443\n" +
        "proxy-groups:\n" +
        "  - name: 节点选择\n" +
        "    type: select\n" +
        "    proxies:\n" +
        "      - '日本 01'\n" +
        "      - 香港 02\n" +
        "      - DIRECT\n" +
        "  - name: 自动\n" +
        "    type: url-test\n" +
        "    proxies: ['日本 01', 香港 02]\n";

    private static KernelView.Member? MemberOf(KernelView.Group? g, string name)
    {
        if (g == null) return null;
        foreach (var m in g.Members)
            if (m.Name == name) return m;
        return null;
    }

    private static void ConfigViewShapes()
    {
        // ── 行内流式 ──
        var v = ConfigNodeView.Parse(FlowConfig);
        Check("配置视图: flow 订阅解析出 3 个组",
              v.Found && v.Groups.Count == 3, $"found={v.Found} n=" + v.Groups.Count);

        var sel = KernelView.Find(v.Groups, "节点选择");
        var jp = MemberOf(sel, "日本 01");
        Check("配置视图: 带引号含空格的原样保真，server/port 详情字段带出（§4.1）",
              jp != null && !jp.IsGroup && !jp.IsBuiltin && jp.Type == "ss" &&
              jp.Server == "1.2.3.4" && jp.Port == "8443",
              jp?.ToString() ?? "(缺)");
        Check("配置视图: 引号里的 ': ' 与 '#' 不是分隔/注释（密码原样）",
              jp != null && KernelView.Find(v.Groups, "自动") != null &&
              MemberOf(KernelView.Find(v.Groups, "自动"), "日本 01")?.Type == "ss");
        Check("配置视图: 嵌套组成员标成组、拿到子组类型（不混排成节点）",
              MemberOf(KernelView.Find(v.Groups, "门户"), "节点选择") is { IsGroup: true } ng &&
              ng.Type == "select",
              MemberOf(KernelView.Find(v.Groups, "门户"), "节点选择")?.ToString() ?? "(缺)");
        Check("配置视图: DIRECT 标成内置策略、不算真节点",
              MemberOf(sel, "DIRECT") is { IsBuiltin: true } && sel!.RealNodeCount == 2,
              $"real={sel?.RealNodeCount}");

        // ── 台账只给手动组落现值 ──
        var led = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["节点选择"] = "日本 01",
            ["自动"] = "香港 02",        // 自动组：台账本不该有；就算有也不落 Now
            ["节点选择2"] = "x",          // 不存在的组：无害
        };
        var v2 = ConfigNodeView.Parse(FlowConfig, led);
        Check("配置视图: Selector 组现值=台账预设；自动组照旧无现值",
              KernelView.Find(v2.Groups, "节点选择")!.Now == "日本 01" &&
              KernelView.Find(v2.Groups, "自动")!.Now == "",
              $"sel={KernelView.Find(v2.Groups, "节点选择")?.Now} auto={KernelView.Find(v2.Groups, "自动")?.Now}");
        Check("配置视图: 嵌套组行也带自己的预设现值（副标题那一样）",
              MemberOf(KernelView.Find(v2.Groups, "门户"), "节点选择")?.Now == "日本 01");
        Check("配置视图: 台账点名不在成员表里 → Now 留空（不显示一个点不到的预设）",
              ConfigNodeView.Parse(FlowConfig, new Dictionary<string, string> { ["节点选择"] = "不存在的节点" })
                  .Groups.First(g => g.Name == "节点选择").Now == "");

        // ── 块写法：与 flow 同一套条目判据 ──
        var b = ConfigNodeView.Parse(BlockConfig);
        var bsel = KernelView.Find(b.Groups, "节点选择");
        Check("配置视图: 块写法解析出组与成员（裸破折号条目也收）",
              b.Found && b.Groups.Count == 2 && bsel != null && bsel.Members.Count == 3,
              $"n={b.Groups.Count} members={bsel?.Members.Count}");
        var bj = MemberOf(bsel, "日本 01");
        Check("配置视图: 块写法节点带 type/server/port，行尾注释被剥掉",
              bj != null && bj.Type == "ss" &&
              bj.Server == "1.2.3.4" && bj.Port == "8443",
              bj?.ToString() ?? "(缺)");
        Check("配置视图: 节点内部嵌套列表（client-ips）不当成员（1.0.75 同款纠偏）",
              bsel!.Members.All(m => m.Name != "10.0.0.1") && bsel.Members.Count == 3);
        Check("配置视图: 块写法的 url-test 组也拿得到成员",
              MemberOf(KernelView.Find(b.Groups, "自动"), "香港 02") is { Type: "trojan" });

        // ── 键名大小写（订阅里见过 Name:/Type:）──
        var caps = ConfigNodeView.Parse(
            "Proxies:\n  - { Name: A, Type: ss, Server: 9.9.9.9, Port: 8388 }\n" +
            "Proxy-Groups:\n  - { Name: G, Type: select, Proxies: [A] }\n");
        Check("配置视图: 键名忽略大小写，值原样（不做规范化）",
              MemberOf(KernelView.Find(caps.Groups, "G"), "A") is { Type: "ss", Server: "9.9.9.9" });
    }

    private static void ConfigViewFallback()
    {
        // 无组/仅提供方/兜底 JSON/空文件/BOM+CRLF —— 每种"列不出"都要有明确出口，绝不空白。
        var nodesOnly = ConfigNodeView.Parse(
            "proxies:\n  - { name: a, type: ss, server: 1.1.1.1, port: 443 }\n");
        Check("回退: 纯节点订阅如实报『有节点无组』，不猜组",
              nodesOnly.Found && nodesOnly.Groups.Count == 0 &&
              nodesOnly.Note.Contains("proxy-groups"), nodesOnly.Note);

        var provOnly = ConfigNodeView.Parse(
            "proxy-providers:\n  p1:\n    type: http\n    url: https://x/y\n");
        Check("回退: 纯提供方订阅如实报『需内核运行才展开』",
              provOnly.Found && provOnly.Groups.Count == 0 &&
              provOnly.Note.Contains("proxy-providers"), provOnly.Note);

        var json = ConfigNodeView.Parse("{\"mode\":\"rule\",\"proxies\":[]}");
        Check("回退: 内置兜底 JSON 不当 YAML 碰（Found=false + 人话理由）",
              !json.Found && json.Groups.Count == 0 && json.Error.Contains("JSON"), json.Error);

        Check("回退: 空内容 Found=false 不抛", !ConfigNodeView.Parse("").Found);

        var bom = ConfigNodeView.Parse("\uFEFF" + FlowConfig.Replace("\n", "\r\n"));
        Check("回退: BOM+CRLF 的订阅照样解析出 3 组", bom.Found && bom.Groups.Count == 3,
            $"found={bom.Found} n={bom.Groups.Count}");

        // use: 提供方 → 占位行 + Note，且占位行绝不该被当成可选节点（见 ConfigViewPreset）。
        var withUse = ConfigNodeView.Parse(
            "proxy-providers:\n  p1:\n    type: http\n    url: https://x/y\n" +
            "proxy-groups:\n  - { name: G, type: select, proxies: [DIRECT], use: [p1] }\n");
        var g1 = KernelView.Find(withUse.Groups, "G");
        Check("回退: use 的提供方成占位行（Type=Provider、带来源名）",
              MemberOf(g1, "p1") is { Type: "Provider" } pm && pm.ProviderName == "p1",
              MemberOf(g1, "p1")?.ToString() ?? "(缺)");
        Check("回退: 提供方占位有 Note 出口（不是静默多出一行）",
              withUse.Note.Contains("订阅源"), withUse.Note);
    }

    private static void ConfigViewPreset()
    {
        var groups = ConfigNodeView.Parse(FlowConfig).Groups;

        string ok = ConfigNodeView.RecordPreset(groups, "节点选择", "日本 01");
        Check("预设: 合法手动组+成员 → 文案是『记为预设/回放生效』，不是『已切换』",
              ok.Contains("预设选择") && ok.Contains("回放") && !ok.Contains("已切换"), ok);
        // ★ 离线环境下 SelectionStore.Record 的落盘被编译桩兜成"读写都失败"，
        //   RecordPreset 不抛即是预期（IO 失败不影响文案的校验分支 —— 与产品同 catch）。

        string miss = ConfigNodeView.RecordPreset(groups, "没有这个组", "日本 01");
        Check("预设: 组不存在被拒", miss.Contains("没有组") || miss.Contains("配置里没有"), miss);

        string auto = ConfigNodeView.RecordPreset(groups, "自动", "日本 01");
        Check("预设: 自动组不可手选（与实时视图同一口径）", auto.Contains("自动组"), auto);

        string ghost = ConfigNodeView.RecordPreset(groups, "节点选择", "不在成员表");
        Check("预设: 成员不在表里被拒（大小写敏感原样比）", ghost.Contains("成员表里没有"), ghost);

        var withUse = ConfigNodeView.Parse(
            "proxy-groups:\n  - { name: G, type: select, proxies: [DIRECT], use: [p1] }\n").Groups;
        string prov = ConfigNodeView.RecordPreset(withUse, "G", "p1");
        Check("预设: 提供方占位行被拒（回放会 PUT 一个内核不认的名字）",
              prov.Contains("占位行"), prov);

        string builtin = ConfigNodeView.RecordPreset(groups, "节点选择", "DIRECT");
        Check("预设: 内置策略允许（回放时内核认这些名字，与实时路径一致）",
              builtin.Contains("预设选择"), builtin);
    }

    // ── ★【1.0.118 对照官方】与内核 (mihomo Meta 分支) 解析语义的一致性判据 ──────
    // 每条都在 baseline/_mihomo 源码里对过位置（Docs/61 §七）：
    //   inline payload 内核真读（adapter/provider/parser.go NewInlineProvider）⇒ 视图必须列成节点；
    //   顶层键 go-yaml v3 大小写敏感、无 proxy 单数（config/config.go 的 yaml 标签）⇒ 警示；
    //   节点重名 = 硬失败（config.go:909）；include-all*/filter = 运行态展开（outboundgroup/parser.go:69-118）；
    //   提供方名 default = 保留名（config.go:934）。

    private static void ConfigViewKernelParity()
    {
        // ① inline 提供方（映射写法 + 块 payload）→ 节点表收全，成员成真节点
        var inlineMap = ConfigNodeView.Parse(
            "proxy-providers:\n" +
            "  p1:\n" +
            "    type: inline\n" +
            "    payload:\n" +
            "      - { name: n1, type: ss, server: 1.1.1.1, port: 8008 }\n" +
            "      - name: n2\n" +
            "        type: trojan\n" +
            "        server: 2.2.2.2\n" +
            "        port: 443\n" +
            "proxy-groups:\n" +
            "  - { name: G, type: select, proxies: [DIRECT], use: [p1] }\n");
        var g1 = KernelView.Find(inlineMap.Groups, "G");
        string g1m = g1 == null ? "(noG)"
            : string.Join("|", g1.Members.Select(mm => mm.Name + ":" + mm.Type + "@" + mm.Server));
        Check("内核对照: inline payload 节点收进表（n1/n2 成真节点带 server/port）",
              MemberOf(g1, "n1") is { IsGroup: false, IsBuiltin: false, Type: "ss", Server: "1.1.1.1", Port: "8008" } &&
              MemberOf(g1, "n2")?.Type == "trojan",
              "members=[" + g1m + "]");
        Check("内核对照: inline 提供方不再多出占位行（use 仍进 Note 说明）",
              MemberOf(g1, "p1") == null && inlineMap.Note.Contains("订阅源"), inlineMap.Note);

        // inline 提供方（列表写法 + 行内 payload）
        var inlineList = ConfigNodeView.Parse(
            "proxy-providers:\n" +
            "  - name: lp\n" +
            "    type: inline\n" +
            "    payload: [ { name: m1, type: vless, server: 3.3.3.3, port: 8443 } ]\n" +
            "proxy-groups:\n" +
            "  - { name: G, type: select, use: [lp] }\n");
        Check("内核对照: 列表写法 + 行内 payload 也收节点",
              MemberOf(KernelView.Find(inlineList.Groups, "G"), "m1") is { Type: "vless", Server: "3.3.3.3" },
              MemberOf(KernelView.Find(inlineList.Groups, "G"), "m1")?.ToString() ?? "(缺)");

        // ② 顶层键大小写：`Proxies:` 内核不加载 ⇒ 数据照样列（磁盘事实）+ 警示必须出口
        var capsWarn = ConfigNodeView.Parse(
            "Proxies:\n  - { name: a, type: ss, server: 1.1.1.1, port: 1 }\n" +
            "Proxy-Groups:\n  - { name: G, type: select, proxies: [a] }\n");
        Check("内核对照: 大写顶层键仍列数据且 Note 警示『内核不认』",
              capsWarn.Found && capsWarn.Groups.Count == 1 &&
              (capsWarn.Note.Contains("Proxies:") || capsWarn.Note.Contains("Proxies")), capsWarn.Note);

        // `proxy:` 单数（legacy 写法）：内核同样不认
        var singular = ConfigNodeView.Parse(
            "proxy:\n  - { name: a, type: ss }\nproxy-groups:\n  - { name: G, type: select, proxies: [a] }\n");
        Check("内核对照: proxy 单数键点名『不会被加载』，成员成『未知节点』不猜类型",
              singular.Note.Contains("proxy") && MemberOf(KernelView.Find(singular.Groups, "G"), "a") is { } ua &&
              !ua.IsGroup && !ua.IsBuiltin && ua.Type == "", singular.Note);

        // ③ 节点重名 = 内核硬失败 ⇒ 视图如实警示
        var dup = ConfigNodeView.Parse(
            "proxies:\n  - { name: A, type: ss, server: 1.1.1.1, port: 1 }\n" +
            "  - { name: A, type: trojan, server: 2.2.2.2, port: 2 }\n" +
            "proxy-groups:\n  - { name: G, type: select, proxies: [A] }\n");
        Check("内核对照: 节点重名按『内核起不来』警示（config.go:909 硬失败）",
              dup.Note.Contains("重名") && dup.Note.Contains("起不来"), dup.Note);

        // ④ include-all / filter：成员由内核运行态展开 ⇒ 视图声明"可能少于内核"
        var incl = ConfigNodeView.Parse(
            "proxies:\n  - { name: a, type: ss, server: 1.1.1.1, port: 1 }\n" +
            "proxy-groups:\n  - { name: G, type: select, include-all: true }\n");
        Check("内核对照: include-all 组给出『运行态展开』警示",
              incl.Groups.Count == 1 && incl.Note.Contains("运行态展开"), incl.Note);
        var filt = ConfigNodeView.Parse(
            "proxies:\n  - { name: a, type: ss, server: 1.1.1.1, port: 1 }\n" +
            "proxy-groups:\n  - { name: G, type: select, proxies: [a], filter: '香港' }\n");
        Check("内核对照: filter 组同样给『运行态展开』警示", filt.Note.Contains("运行态展开"), filt.Note);

        // ⑤ 提供方保留名 default（config.go:934 直接报错）
        var reserved = ConfigNodeView.Parse(
            "proxy-providers:\n  default:\n    type: http\n    url: https://x/y\n" +
            "proxy-groups:\n  - { name: G, type: select, proxies: [DIRECT], use: [default] }\n");
        Check("内核对照: 提供方名 default 的保留名警示",
              reserved.Note.Contains("default"), reserved.Note);
    }

    // ── ★ 会话保险丝：健康会话不得被固定时长拆掉 ────────────────────────
    private static void SessionWatchdogTrips()
    {
        Check("保险丝: 健康会话超过 30 分钟不触发",
              SessionWatchdogPolicy.EvaluateTrip(1801, 0, 0, 0) == null);
        Check("保险丝: 健康会话长时间运行仍不触发",
              SessionWatchdogPolicy.EvaluateTrip(86_400, 0, 0, 0) == null);
        Check("保险丝: 一轮探针抖动不触发",
              SessionWatchdogPolicy.EvaluateTrip(10, 1, 0, 0) == null);
        Check("保险丝: 连续两轮隧道探针失败触发",
              SessionWatchdogPolicy.EvaluateTrip(20, 2, 0, 0) != null);
        Check("保险丝: fake-ip 宽限期不判死",
              SessionWatchdogPolicy.EvaluateTrip(20, 0, 2, 0) == null);
        Check("保险丝: fake-ip 过宽限期连续两轮判死",
              SessionWatchdogPolicy.EvaluateTrip(31, 0, 2, 0) != null);
        Check("保险丝: 允许一次平台自愈重拨",
              SessionWatchdogPolicy.EvaluateTrip(10, 0, 0, 1) == null);
        Check("保险丝: 第二次非本次重拨触发",
              SessionWatchdogPolicy.EvaluateTrip(10, 0, 0, 2) != null);
    }

    // ── ★ 台账回放判据：内核现值 vs selection.txt ────────────────────────
    // 【这条为什么值得离线钉死】旧实现在 ReplaySelectionsAsync 里内联判据，两个缺陷
    //   都没被任何测试拦住：① 用一只 bool 闩当"已回放"，置位在读台账之前 ⇒ 内核起来后
    //   新写入的每条记录永不回放；② 忽略 PUT 的成败，失败也计入 applied。
    //   判据抽成 SelectionReplayPolicy 后，"什么算漂移"离线就能逐字钉住。
    private static void SelectionReplayPlan()
    {
        var ledger = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["美国 01"] = "🇺🇸 LA-1",          // 组名带空格、节点名带 emoji：订阅里的常态
            ["香港 02"] = "HK-2",
            ["自动优选"] = "JP-3",
            ["已消失的组"] = "X-9",
        };
        var groups = new List<KernelView.Group>
        {
            // 内核刚重启：手动组的 now 退回配置默认值（home 只读，cache.db 不跨重启）
            KGroup("美国 01", "Selector", "🇺🇸 NY-0", "🇺🇸 LA-1", "🇺🇸 NY-0"),
            KGroup("香港 02", "Selector", "HK-2", "HK-1", "HK-2"),   // 本就连着台账值
            KGroup("自动优选", "URLTest", "JP-3", "JP-3", "JP-4"),   // 自动组：不回放
            KGroup("直连中转", "Relay", "CN-1", "CN-1", "CN-2"),     // relay 是手动组
        };

        var plan = SelectionReplayPolicy.Plan(
            ledger, SelectionReplayPolicy.StatesFromKernelGroups(groups));

        Check("回放: 内核重启后 now 退回默认值 ⇒ 判为漂移，需要 PUT",
              plan.Single(i => i.Group == "美国 01").Decision == Kind.Put);
        Check("回放: 内核本就选着台账值 ⇒ AlreadySelected，一个 PUT 都不发",
              plan.Single(i => i.Group == "香港 02").Decision == Kind.AlreadySelected);
        Check("回放: 自动组（URLTest）不回放，即便台账值和 now 恰好相同",
              plan.Single(i => i.Group == "自动优选").Decision == Kind.SkipNotManual);
        Check("回放: 内核组表里没有这个组 ⇒ 跳过（订阅换了，不删台账）",
              plan.Single(i => i.Group == "已消失的组").Decision == Kind.SkipGroupMissing);
        Check("回放: 计划覆盖台账每一条，不多不少", plan.Count == ledger.Count, "count=" + plan.Count);
        Check("回放: 组名/节点名原样比对（Ordinal，emoji 与空格不参与规范化）",
              plan.Single(i => i.Group == "美国 01").Node == "🇺🇸 LA-1");

        // 节点不在成员表（订阅换了、组还在）→ 跳过而非 PUT：PUT 一个内核不认的名字是错的
        var moved = new Dictionary<string, string>(StringComparer.Ordinal) { ["美国 01"] = "🇺🇸 LA-9" };
        Check("回放: 节点已不在该组成员表 ⇒ SkipNodeMissing，不拿脏名字去 PUT",
              SelectionReplayPolicy.Plan(moved,
                  SelectionReplayPolicy.StatesFromKernelGroups(groups))
                  .Single().Decision == Kind.SkipNodeMissing);
        // 大小写敏感的同一判据（与实时切换口径一致）
        var cased = new Dictionary<string, string>(StringComparer.Ordinal) { ["美国 01"] = "🇺🇸 la-1" };
        Check("回放: 节点名区分大小写（与 SelectCoreAsync 同一口径）",
              SelectionReplayPolicy.Plan(cased,
                  SelectionReplayPolicy.StatesFromKernelGroups(groups))
                  .Single().Decision == Kind.SkipNodeMissing);
        // relay 与 Selector 同为手动组（1.0.81 M3 那条口径）
        var relayLedger = new Dictionary<string, string>(StringComparer.Ordinal) { ["直连中转"] = "CN-2" };
        Check("回放: Relay 组算手动组，漂移后照样 PUT",
              SelectionReplayPolicy.Plan(relayLedger,
                  SelectionReplayPolicy.StatesFromKernelGroups(groups))
                  .Single().Decision == Kind.Put);
        // 成员表里的嵌套组/内置策略是合法目标（内核认这些名字），不该判成"节点不存在"
        var nested = new List<KernelView.Group>
        {
            KGroup("套娃", "Selector", "🇺🇸 LA-1", "内层组", "DIRECT", "🇺🇸 LA-1"),
        };
        var nestedLedger = new Dictionary<string, string>(StringComparer.Ordinal) { ["套娃"] = "内层组" };
        Check("回放: 成员是嵌套组名也照常回放（PUT 组名对内核合法）",
              SelectionReplayPolicy.Plan(nestedLedger,
                  SelectionReplayPolicy.StatesFromKernelGroups(nested))
                  .Single().Decision == Kind.Put);

        // ── 台账快照：驱动"这一版试过没有"的比对，必须与字典枚举顺序无关 ──
        var a = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["美国 01"] = "🇺🇸 LA-1", ["香港 02"] = "HK-2",
        };
        var b = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["香港 02"] = "HK-2", ["美国 01"] = "🇺🇸 LA-1",   // 同内容、插入顺序相反
        };
        Check("回放: 快照与字典枚举顺序无关（否则'试过没有'永远比不中）",
              SelectionReplayPolicy.Snapshot(a) == SelectionReplayPolicy.Snapshot(b));
        b["美国 01"] = "🇺🇸 NY-0";
        Check("回放: 台账内容一变，快照就变（冷却判据跟着失效才重试）",
              SelectionReplayPolicy.Snapshot(a) != SelectionReplayPolicy.Snapshot(b));
        Check("回放: 空台账快照是空串、计划是空表",
              SelectionReplayPolicy.Snapshot(new Dictionary<string, string>()).Length == 0 &&
              SelectionReplayPolicy.Plan(new Dictionary<string, string>(),
                  SelectionReplayPolicy.StatesFromKernelGroups(groups)).Count == 0);
        // 快照的编码与落盘同一份（EncodeLine），组名里的 = 与空格不会把比对搞乱
        var tricky = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["A=B 组"] = "节点=1",
        };
        string trickyLine = SelectionReplayPolicy.Snapshot(tricky).TrimEnd('\n');
        var back = SelectionStore.DecodeLine(trickyLine);
        Check("回放: 组名/节点名含 = 时快照仍可解（与 selection.txt 同一编码）",
              back.Group == "A=B 组" && back.Node == "节点=1", trickyLine);
    }

    private static KernelView.Group KGroup(
        string name, string type, string now, params string[] members)
    {
        var ms = new List<KernelView.Member>();
        foreach (string m in members)
            ms.Add(new KernelView.Member(m, -1L, "", false, false, "", ""));
        return new KernelView.Group(name, type, now, ms);
    }

    // ── ★ G6 P3：绑定网卡体检（常驻桥复用那条假信号）─────────────────────
    // 【钉住什么】Docs/32 §四 P3 的实录形态：bound_iface=Meta（别的程序留下的 wintun，
    //   已经 Disconnected），出口早回到 WLAN，而旧判据只看 WinRT 的 profile 枚举 ⇒
    //   报"指纹=未变"，连"可疑"都没说出来。判据现在分两半：有正证据的坏（断了/没 IP/没绑）
    //   才动手，不确定的（名字找不到、落在隧道上）只报 —— 这条分工比"能不能重绑"更重要。
    private static void AdapterBoundHealth()
    {
        var table = new List<AdapterHealth.Adapter>
        {
            Adp("WLAN", "Intel(R) Wi-Fi 6 AX201", "Up", "Wireless80211", true),
            Adp("Meta", "Wintun Userspace Tunnel", "Up", "Ethernet", true),
            Adp("vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter", "Up", "Ethernet", true),
            Adp("蓝牙网络连接", "Bluetooth Device Pane Adapter", "Down", "Ethernet", false),
            Adp("以太网 3", "Realtek USB GbE Family Controller", "Up", "Ethernet", false),
        };

        Check("P3: 绑定的卡 Up 且有 IPv4 又是物理卡 ⇒ 正常，不动手",
              AdapterHealth.Evaluate("WLAN", table) == AdapterHealth.Bound.Ok &&
              !AdapterHealth.ShouldRebind(AdapterHealth.Bound.Ok));
        Check("P3: 绑定的卡断开（Meta 那次就是这个形态）⇒ 动手重绑",
              AdapterHealth.Evaluate("Meta", DownMeta(table)) == AdapterHealth.Bound.NotUp &&
              AdapterHealth.ShouldRebind(AdapterHealth.Bound.NotUp));
        Check("P3: Up 但没有 IPv4 ⇒ 拨出去必然不通，动手",
              AdapterHealth.Evaluate("以太网 3", table) == AdapterHealth.Bound.NoIpv4 &&
              AdapterHealth.ShouldRebind(AdapterHealth.Bound.NoIpv4));
        Check("P3: 桥回话里没有绑定名 ⇒ 本来就没绑，动手",
              AdapterHealth.Evaluate("", table) == AdapterHealth.Bound.None &&
              AdapterHealth.ShouldRebind(AdapterHealth.Bound.None));
        Check("P3: 名字在表里找不到 ⇒ 只报不猜、不动手（可能只是命名口径不一致）",
              AdapterHealth.Evaluate("不存在的卡", table) == AdapterHealth.Bound.Missing &&
              !AdapterHealth.ShouldRebind(AdapterHealth.Bound.Missing));
        Check("P3: 空表（采集失败）也归到『找不到』那一档，绝不据它以动手",
              AdapterHealth.Evaluate("WLAN", new List<AdapterHealth.Adapter>())
                  == AdapterHealth.Bound.Missing);
        Check("P3: 绑在隧道设备上（wintun 的 Meta）⇒ 只报，重跑探测也挑不出它",
              AdapterHealth.Evaluate("Meta", table) == AdapterHealth.Bound.Tunnelish &&
              !AdapterHealth.ShouldRebind(AdapterHealth.Bound.Tunnelish));
        Check("P3: Hyper-V 虚拟网卡同判『不像物理出口』（描述里的 hyper-v 命中）",
              AdapterHealth.Evaluate("vEthernet (Default Switch)", table) == AdapterHealth.Bound.Tunnelish);
        Check("P3: 名字忽略大小写能对上（Go 与 .NET 都取友好名，大小写差不能判成『找不到』)",
              AdapterHealth.Evaluate("wlan", table) == AdapterHealth.Bound.Ok);
        Check("P3: 名字对不上时用驱动描述兜一层（bound 写成描述也不算找不到）",
              AdapterHealth.Evaluate("Intel(R) Wi-Fi 6 AX201", table) == AdapterHealth.Bound.Ok);

        // 指纹那一段：链路状态必须改指纹，否则"卡掉了"在前后两次读数里长得一样
        string f1 = AdapterHealth.Format(table);
        var shuffled = new List<AdapterHealth.Adapter>(table);
        shuffled.Reverse();
        Check("P3: 指纹里的适配器串与枚举顺序无关（比的是内容不是顺序）",
              f1 == AdapterHealth.Format(shuffled), f1);
        Check("P3: 指纹带状态与有无 IPv4（Down / 没 IP 都必须改串）",
              f1.Contains("WLAN:Up+4") && f1.Contains("蓝牙网络连接:Down-4") &&
              f1.Contains("以太网 3:Up-4"));
        Check("P3: 卡掉了 ⇒ 指纹变（旧判据漏掉的就是这一步）",
              AdapterHealth.Format(DownMeta(table)) != f1);
        Check("P3: 采集失败（空表）在指纹里是可见的 sys=?，不是空段",
              AdapterHealth.Format(new List<AdapterHealth.Adapter>()) == "sys=?");
        var many = new List<AdapterHealth.Adapter>();
        for (int i = 0; i < 30; i++) many.Add(Adp($"卡{i}", "", "Up", "Ethernet", true));
        Check("P3: 指纹截断要说出来（+N 条没列），不能静默少几张卡",
              AdapterHealth.Format(many).Contains("…(+" ), AdapterHealth.Format(many));
    }

    /// <summary>把表里的 Meta 改成断开（Docs/32 P3 那次实录的形态）。</summary>
    private static List<AdapterHealth.Adapter> DownMeta(List<AdapterHealth.Adapter> table)
    {
        var copy = new List<AdapterHealth.Adapter>(table);
        for (int i = 0; i < copy.Count; i++)
            if (copy[i].Name == "Meta")
                copy[i] = Adp("Meta", "Wintun Userspace Tunnel", "Down", "Ethernet", false);
        return copy;
    }

    private static AdapterHealth.Adapter Adp(
        string name, string desc, string status, string type, bool hasIpv4) =>
        new(name, desc, status, type, hasIpv4);

    // ── ★ G7：路由表四桶的形状（IPv6 绕过 VPN 那条缺口）────────────────────
    // 【钉住什么】BuildRoutes 造的是平台对象，离线拿不到；搬进 RouteInclusion 之后
    //   "哪些 CIDR 进哪个桶"第一次能被断言。要钉的四条都是装机读不回来的：
    //   ① arm=0 必须逐字旧行为（v6 两个桶都空）；
    //   ② ipv6≥1 时 v6 节点服务器的宿主路由必须存在且是 /128 —— 旧实现整条缺失，
    //      拨向 v6 节点的外层包会落进自家 2000::/3（自环黑洞），而这台机器没有 v6 网络；
    //   ③ 任何前缀 0 的 v6 段都不许进 include（先遣 docs/96：::/0 会把 VPN 变成 v4 默认路由）；
    //   ④ profile 里的 v6 段不许再被塞进 v4 桶。
    private static void Ipv6RoutePlanShapes()
    {
        var profileIn = new List<string> { "0.0.0.0/0" };
        var narrowIn = new List<string> { "198.18.0.0/16", "223.5.5.5/32" };
        var profileEx = new List<string> { "192.168.0.0/16", "10.0.0.0/8", "172.16.0.0/12" };
        var nodeEx = new List<string> { "1.2.3.4/32", "2408:800:1234::1/32" };   // 第二条是 NodeRoutes 旧拼法
        const string Pool = "fdfe:dcba:9876::/64";

        RouteInclusion.Plan In(int arm, bool narrow = false,
            List<string>? ex = null, List<string>? nodes = null, bool nodeSwitch = true,
            string pool = Pool) =>
            RouteInclusion.Build(new RouteInclusion.Input(
                profileIn, narrowIn, narrow, arm, pool,
                ex ?? profileEx, nodes ?? nodeEx, nodeSwitch));

        RouteInclusion.Plan p0 = In(0);
        Check("G7: arm=0 时 v6 的 include 桶为空（逐字旧行为）",
              p0.Ipv6Includes.Count == 0, string.Join(",", p0.Ipv6Includes));
        Check("G7: arm=0 时 v6 的 exclude 桶也为空（接口上没有 v6 地址，不顺手加 v6 路由）",
              p0.Ipv6Excludes.Count == 0, string.Join(",", p0.Ipv6Excludes));
        Check("G7: arm=0 时 v6 节点排除被丢弃但必须点名（不是静默少一条防线）",
              p0.Dropped.Any(d => d.Contains("节点排除 v6 且 arm=0")), string.Join(" | ", p0.Dropped));
        Check("G7: arm=0 的 v4 桶与旧实现一致：0.0.0.0/0 + 三条局域网段 + v4 节点 /32",
              p0.Ipv4Includes.SequenceEqual(new[] { "0.0.0.0/0" }) &&
              p0.Ipv4Excludes.Count == 4 && p0.Ipv4Excludes.Contains("1.2.3.4/32"),
              p0.Describe());

        RouteInclusion.Plan p1 = In(1);
        Check("G7: arm=1 只下发 2000::/3（不是 ::/0）",
              p1.Ipv6Includes.SequenceEqual(new[] { "2000::/3" }), string.Join(",", p1.Ipv6Includes));
        Check("G7: arm=1 时 v6 节点服务器进 v6 exclude 且前缀纠正成 /128",
              p1.Ipv6Excludes.Contains("2408:800:1234::1/128") &&
              !p1.Ipv6Excludes.Any(x => x.EndsWith("/32") && x.Contains(":")),
              string.Join(",", p1.Ipv6Excludes));
        Check("G7: arm=1 时 v4 节点排除不受影响（仍在 v4 桶、仍是 /32）",
              p1.Ipv4Excludes.Contains("1.2.3.4/32"));

        RouteInclusion.Plan p2 = In(2);
        Check("G7: arm=2 额外把 ULA 假 IP 池拉进隧道（它不在 2000::/3 里）",
              p2.Ipv6Includes.SequenceEqual(new[] { "2000::/3", Pool }),
              string.Join(",", p2.Ipv6Includes));

        var globalPool = RouteInclusion.Ipv6IncludeRoutes(2, "2400:3200::/64");
        Check("G7: 假 IP 池落在全局单播段里时不重复下发（已被 2000::/3 覆盖）",
              globalPool.SequenceEqual(new[] { "2000::/3" }), string.Join(",", globalPool));
        var zero = RouteInclusion.Ipv6IncludeRoutes(2, "::/0");
        Check("G7: ★ 铁律 —— 池子写成 ::/0 也绝不进 include（前缀 0 一律拒绝）",
              zero.SequenceEqual(new[] { "2000::/3" }) && !zero.Any(c => c.EndsWith("/0")),
              string.Join(",", zero));
        Check("G7: IsBlockedV6Include 只认前缀 0",
              RouteInclusion.IsBlockedV6Include(0) && !RouteInclusion.IsBlockedV6Include(3));
        Check("G7: arm=1 不含池前缀（档 1 不答 AAAA，加了也没流量）",
              !p1.Ipv6Includes.Contains(Pool));
        Check("G7: 非法池串出声且不崩",
              RouteInclusion.Ipv6IncludeRoutes(2, "不是 CIDR").SequenceEqual(new[] { "2000::/3" }));

        RouteInclusion.Plan v6exInProfile = In(1, ex: new List<string> { "192.168.0.0/16", "fd00::/8" });
        Check("G7: profile 里的 v6 排除段进 v6 桶，不再被塞进 v4 桶",
              v6exInProfile.Ipv6Excludes.Contains("fd00::/8") &&
              !v6exInProfile.Ipv4Excludes.Any(x => x.Contains(":")),
              v6exInProfile.Describe());
        RouteInclusion.Plan v6exDrop = In(0,
            ex: new List<string> { "2001:db8::/32" }, nodes: new List<string>());
        Check("G7: arm=0 时 profile 的 v6 段被丢弃并点名（旧实现会把它当 v4 路由装出去）",
              v6exDrop.Ipv4Excludes.All(x => !x.Contains(":")) && v6exDrop.Ipv6Excludes.Count == 0 &&
              v6exDrop.Dropped.Any(d => d.Contains("exclude v6 且 arm=0")),
              string.Join(" | ", v6exDrop.Dropped));
        RouteInclusion.Plan narrow = In(0, narrow: true);
        Check("G7: narrow 时 v4 include 用假 IP 池 + 隧道 DNS，不再用 0.0.0.0/0",
              narrow.Ipv4Includes.SequenceEqual(narrowIn), string.Join(",", narrow.Ipv4Includes));
        RouteInclusion.Plan mixed = In(0, ex: profileEx,
            nodes: new List<string> { "1.1.1.1/32", "1.1.1.1/32" });
        Check("G7: 排除路由去重（大小写不敏感，重复节点 IP 不重复下发）",
              mixed.Ipv4Excludes.Count(x => x.Equals("1.1.1.1/32", StringComparison.OrdinalIgnoreCase)) == 1);
        RouteInclusion.Plan off = In(1, nodeSwitch: false);
        Check("G7: nodeExclusions=0 时 v4/v6 两个桶都不带节点宿主路由（单变量开关语义不变）",
              !off.Ipv4Excludes.Contains("1.2.3.4/32") && off.Ipv6Excludes.Count == 0,
              off.Describe());
        RouteInclusion.Plan mixedFam = RouteInclusion.Build(new RouteInclusion.Input(
            new List<string> { "0.0.0.0/0", "fe80::/10" }, narrowIn, false, 0, Pool,
            profileEx, nodeEx, true));
        Check("G7: v6 段混进 include 名单时不进 v4 桶、并留一条剔除记录",
              !mixedFam.Ipv4Includes.Any(x => x.Contains(":")) &&
              mixedFam.Dropped.Any(d => d.Contains("include v6 不进 v4 桶")),
              string.Join(" | ", mixedFam.Dropped));

        // ── 地址族判据 ────────────────────────────────────────────────────
        Check("G7: 全局单播 v6 判定 —— 2408:/2000: 是，fe80::/::1/fd00::/ff02:: 都不是",
              RouteInclusion.IsGlobalUnicastV6("2408:800:1234::1") &&
              RouteInclusion.IsGlobalUnicastV6("2000::") &&
              !RouteInclusion.IsGlobalUnicastV6("fe80::1") &&
              !RouteInclusion.IsGlobalUnicastV6("::1") &&
              !RouteInclusion.IsGlobalUnicastV6("fd00::1") &&
              !RouteInclusion.IsGlobalUnicastV6("ff02::1") &&
              !RouteInclusion.IsGlobalUnicastV6("1fff::"));
        Check("G7: v6 字面量带 %zone 也能判（链路本地常带区域 id）",
              !RouteInclusion.IsGlobalUnicastV6("fe80::1%12") &&
              RouteInclusion.TryParseV6("fe80::1%12", out _));
        Check("G7: HasGlobalUnicastV6 混合清单里挑得出全局地址",
              RouteInclusion.HasGlobalUnicastV6(new[] { "::1", "fe80::a", "1.2.3.4", "240e::1" }) &&
              !RouteInclusion.HasGlobalUnicastV6(new[] { "::1", "fe80::a" }));
        Check("G7: 采集失败必须判 Unknown，不能判成『没有 v6』（读不到 ≠ 安全）",
              RouteInclusion.ClassifyV6Face(new List<string> { "2408::1" }, collectFailed: true)
                  == RouteInclusion.V6Face.Unknown &&
              RouteInclusion.ClassifyV6Face(new List<string>(), collectFailed: false)
                  == RouteInclusion.V6Face.None &&
              RouteInclusion.ClassifyV6Face(new List<string> { "2408::1" }, collectFailed: false)
                  == RouteInclusion.V6Face.Global);
        Check("G7: 泄漏说明三档各有各的话，arm≥1 时不输出",
              RouteInclusion.LeakNote(0, RouteInclusion.V6Face.Global).Contains("泄漏") &&
              RouteInclusion.LeakNote(0, RouteInclusion.V6Face.None).Contains("没有 v6 泄漏面") &&
              RouteInclusion.LeakNote(0, RouteInclusion.V6Face.Unknown).Contains("未知") &&
              RouteInclusion.LeakNote(1, RouteInclusion.V6Face.Global).Length == 0);
        Check("G7: SplitCidr 按族校验前缀上限（v4 /33、v6 /129 都算非法）",
              !RouteInclusion.SplitCidr("1.2.3.4/33", out _, out _, out _) &&
              !RouteInclusion.SplitCidr("::1/129", out _, out _, out _) &&
              RouteInclusion.SplitCidr("::1/128", out _, out _, out bool v6) && v6);
        Check("G7: HostRoute 按族给宿主前缀（NodeRoutes 的候选串用它生成）",
              RouteInclusion.HostRoute("1.2.3.4") == "1.2.3.4/32" &&
              RouteInclusion.HostRoute("2408::1") == "2408::1/128");
        Check("G7: 摘要一行、可进快照（不换行、四桶计数都在）",
              !p1.Describe().Contains('\n') && p1.Describe().Contains("v6in=[2000::/3]") &&
              p1.Describe().Contains("v6ex="), p1.Describe());
    }

    // ── ★【1.0.126 · IPv6 档 1/2 的两条真缺陷】─────────────────────────────
    // 这两条都是<b>只在生产端可断言</b>的形状，装机上读不回来（本机没有全局 IPv6，
    // 档 1/2 从未拨过），而它们的失败模式恰好是"看起来一切正常"：
    //   ① 节点排除候选以前在生产端按 v4 筛 —— v6 节点地址被存成空列表，候选清单里
    //      永远没有 v6，于是档 1 下发 2000::/3 之后<b>拨向 v6 节点的外层包正好落进自家
    //      include、没有 /128 排除兜它</b>（自环黑洞）。消费端 RouteInclusion.Build 的
    //      /128 判据 1.0.119 就写对了，所以这条错在只有生产端能钉。
    //   ② 档 1 的内核 v6 形态以前取决于订阅原文：本档只保证"不写 true"，订阅自己写了
    //      ipv6: true 就照样开 —— 同一个档 1 在不同机场下内核能力不同。
    private static void Ipv6ArmFixShapes126()
    {
        // ── ① 候选清单：族别只决定前缀长度，不决定要不要产出 ──────────────
        var cand = RouteInclusion.HostRouteCandidates(
            new[] { "1.2.3.4", "2408:800:1234::1", "2408:800:1234::1", "5.6.7.8" }, 500);
        Check("1.0.126 候选: v6 台账值必须产出 /128（旧实现按 v4 筛，v6 永远为空）",
              cand.Contains("2408:800:1234::1/128"), string.Join(",", cand));
        Check("1.0.126 候选: v4 仍是 /32，同一地址不重复产出",
              cand.Contains("1.2.3.4/32") &&
              cand.Count(x => x.Contains("2408")) == 1, string.Join(",", cand));
        Check("1.0.126 候选: ★ 生产端不按档位筛（档 0 丢弃这件事只留给 Build 一处，且要点名）",
              RouteInclusion.HostRouteCandidates(new[] { "fd00::1" }, 500)
                  .SequenceEqual(new[] { "fd00::1/128" }));
        Check("1.0.126 候选: 空串跳过（台账里解析不出地址时留的就是空值行）",
              RouteInclusion.HostRouteCandidates(new[] { "", "1.1.1.1", "" }, 500)
                  .SequenceEqual(new[] { "1.1.1.1/32" }));
        Check("1.0.126 候选: 到 max 立刻收口（路由表条数上限不许被台账冲穿）",
              RouteInclusion.HostRouteCandidates(
                  Enumerable.Range(1, 900).Select(i => $"2408:800:{i:x}::1"), 3).Count == 3);
        // 端到端（消费端 + 生产端同一条链）：v6 节点地址经过候选清单，最终在 arm=1 的
        // exclude 桶里出现。以前这条链断在生产端，桶里永远是空的。
        var viaCandidates = RouteInclusion.HostRouteCandidates(new[] { "2408:800:1234::1" }, 500);
        var planFromCandidates = RouteInclusion.Build(new RouteInclusion.Input(
            new List<string> { "0.0.0.0/0" }, new List<string>(), false, 1, "fdfe:dcba:9876::/64",
            new List<string>(), viaCandidates, true));
        Check("1.0.126 端到端: v6 节点地址 → 候选 → arm=1 的 v6 exclude 桶（自环黑洞那条链补齐）",
              planFromCandidates.Ipv6Excludes.Contains("2408:800:1234::1/128") &&
              planFromCandidates.Ipv6Includes.Contains("2000::/3"),
              planFromCandidates.Describe());

        // ── ② 档位区间的读写同一个契约（界面出口新加的第 3 个调用点）──────────
        Check("1.0.126 区间: 0/1/2 三档读回原值；3 与空值一律回落 0（不许就近取一档）",
              SettingsParse.Int(SettingsParse.Parse("ipv6=0"), "ipv6", 0,
                                LocalSettings.Ipv6ArmMin, LocalSettings.Ipv6ArmMax, null) == 0 &&
              SettingsParse.Int(SettingsParse.Parse("ipv6=1"), "ipv6", 0,
                                LocalSettings.Ipv6ArmMin, LocalSettings.Ipv6ArmMax, null) == 1 &&
              SettingsParse.Int(SettingsParse.Parse("ipv6=2"), "ipv6", 0,
                                LocalSettings.Ipv6ArmMin, LocalSettings.Ipv6ArmMax, null) == 2 &&
              SettingsParse.Int(SettingsParse.Parse("ipv6=3"), "ipv6", 0,
                                LocalSettings.Ipv6ArmMin, LocalSettings.Ipv6ArmMax, null) == 0 &&
              SettingsParse.Int(SettingsParse.Parse("ipv6="), "ipv6", 0,
                                LocalSettings.Ipv6ArmMin, LocalSettings.Ipv6ArmMax, null) == 0);

        // ── ③ 顶层内核 v6 开关与订阅原文无关 ────────────────────────────────
        const string Pool6 = "fdfe:dcba:9876::/64";
        const string Body = "proxy-groups:\n  - name: A\n    type: select\n    proxies:\n      - DIRECT\n";
        string NoIpv6Key = "mode: rule\n" + Body;
        string SubSaysTrue = "mode: rule\nipv6: true\n" + Body;

        string Arm0Bare = KernelConfig.Transform(NoIpv6Key, null, null, 0, Pool6, out _, out _);
        Check("1.0.126 顶层 ipv6: 档 0 逐字旧行为 —— 订阅没写就不补（默认档不许改内核形态）",
              TopIpv6Value(Arm0Bare) == null, string.Join(" | ", TopIpv6Lines(Arm0Bare)));

        string Arm0True = KernelConfig.Transform(SubSaysTrue, null, null, 0, Pool6, out _, out _);
        Check("1.0.126 顶层 ipv6: 档 0 连订阅自己写了 true 也不碰（本批之前的行为，必须原样保持）",
              TopIpv6Value(Arm0True) == "true", string.Join(" | ", TopIpv6Lines(Arm0True)));

        string Arm1Bare = KernelConfig.Transform(NoIpv6Key, null, null, 1, Pool6, out _, out _);
        Check("1.0.126 顶层 ipv6: 档 1 即使订阅没写，也显式补 false",
              TopIpv6Value(Arm1Bare) == "false", string.Join(" | ", TopIpv6Lines(Arm1Bare)));

        string Arm1True = KernelConfig.Transform(SubSaysTrue, null, null, 1, Pool6, out _, out _);
        Check("1.0.126 顶层 ipv6: ★ 档 1 把订阅的 true 改成 false —— 同一个档位在所有机场一个形态",
              TopIpv6Value(Arm1True) == "false", string.Join(" | ", TopIpv6Lines(Arm1True)));

        string Arm2True = KernelConfig.Transform(SubSaysTrue, null, null, 2, Pool6, out _, out _);
        Check("1.0.126 顶层 ipv6: 档 2 写 true（2 降回 1 不留上一轮的 true：由同一处改写保证）",
              TopIpv6Value(Arm2True) == "true", string.Join(" | ", TopIpv6Lines(Arm2True)));

        Check("1.0.126 顶层 ipv6: 只动顶层那一行，dns 块里的同名 ipv6 字段各归各的（不重复、不误伤）",
              TopIpv6Lines(Arm1True).Count == 1 &&
              Arm1True.Contains("    ipv6: false"), string.Join(" | ", TopIpv6Lines(Arm1True)));
    }

    /// <summary>
    /// ★【1.0.129 · 对照 Clash Verge / mihomo 源码】三档写出来的 v6 键与上游默认值对齐。
    ///
    /// 读源码才发现的三件事，都只能离线钉：
    ///   ① mihomo 的顶层 <c>ipv6</c> 默认是 <b>true</b>、<c>dns.ipv6</c> 默认是 false、
    ///      <c>tun.inet6-address</c> 默认 <c>fdfe:dcba:9876::1/126</c> —— 所以档 0
    ///      "不写"不等于"关 v6"，它就是上游默认形态；
    ///   ② 档 0 以前在<b>新建</b> dns 块时也写一行 <c>ipv6: false</c> —— 值与上游默认相同
    ///      （行为无差），但破了"档 0 一个字节都不碰 v6 键"的契约，本批删掉；
    ///   ③ 档 1/2 的 dns.ipv6 必须跟着档位走（Verge 的 <c>use_tun</c> 就是这么把
    ///      dns.ipv6 绑到顶层 ipv6 上的），订阅原文不许决定它。
    /// </summary>
    private static void Ipv6VergeAlignShapes129()
    {
        const string Pool6 = "fdfe:dcba:9876::/64";
        const string Bare = "mode: rule\nproxy-groups:\n  - name: A\n    type: select\n    proxies:\n      - DIRECT\n";

        string arm0 = KernelConfig.Transform(Bare, null, null, 0, Pool6, out _, out _);
        Check("1.0.129 档 0: 新建的 dns/tun 块里一个 v6 键都不写（上游默认顶层 true / dns.ipv6 false）",
              !arm0.Split('\n').Any(l => l.Contains("ipv6", StringComparison.OrdinalIgnoreCase)),
              string.Join(" | ", arm0.Split('\n')
                  .Where(l => l.Contains("ipv6", StringComparison.OrdinalIgnoreCase))));

        string arm1 = KernelConfig.Transform(Bare, null, null, 1, Pool6, out _, out _);
        Check("1.0.129 档 1: 顶层 false + dns.ipv6 false，且不写池/内核 v6 地址（清空交给 parseIPV6）",
              TopIpv6Value(arm1) == "false" && arm1.Contains("    ipv6: false") &&
              !arm1.Contains("fake-ip-range6") && !arm1.Contains("inet6-address"),
              arm1);

        string arm2 = KernelConfig.Transform(Bare, null, null, 2, Pool6, out _, out _);
        Check("1.0.129 档 2: 顶层 true + dns.ipv6 true + 池 + 内核地址（池网络号+1、/126，同上游默认形态）",
              TopIpv6Value(arm2) == "true" && arm2.Contains("    ipv6: true") &&
              arm2.Contains("fake-ip-range6: " + Pool6) &&
              arm2.Contains("inet6-address: [fdfe:dcba:9876::1/126]"),
              arm2);

        const string SubDns = "mode: rule\nipv6: true\ndns:\n    enable: true\n" +
                              "    enhanced-mode: fake-ip\n    ipv6: false\n";
        string subArm1 = KernelConfig.Transform(SubDns, null, null, 1, Pool6, out _, out _);
        Check("1.0.129 档 1: 订阅 dns 块写了 ipv6: true 也压回 false（与顶层 false 同一个闸）",
              subArm1.Contains("    ipv6: false") && !subArm1.Contains("ipv6: true"), subArm1);

        string subArm2 = KernelConfig.Transform(SubDns, null, null, 2, Pool6, out _, out _);
        Check("1.0.129 档 2: 订阅 dns.ipv6 false 也抬成 true（AAAA 回假 v6 的前提）",
              subArm2.Contains("    ipv6: true") && !subArm2.Contains("ipv6: false"), subArm2);

        // ★ 档 2 的 v6 池必须与 include 路由 / tun.inet6-address 同源。订阅自带不同的池时，
        //   原先原样保留 ⇒ 假 v6 不落在任何进隧道的 include 里（档 2 的"全链路"断在 DNS）。
        const string SubPool6 = "mode: rule\ndns:\n    enable: true\n    enhanced-mode: fake-ip\n" +
                                "    fake-ip-range6: fd99:1::/64\n";
        string poolArm2 = KernelConfig.Transform(SubPool6, null, null, 2, Pool6, out _, out string poolNote2);
        Check("1.0.129 档 2: 订阅的 fake-ip-range6 与生效池不同 ⇒ 改成生效池并出声（否则假 v6 不进隧道）",
              poolArm2.Contains("fake-ip-range6: " + Pool6) && !poolArm2.Contains("fd99:1::") &&
              // ★【1.0.135 · 措辞归一】旧文案是这一格自己拼的"覆盖订阅"，块写手现在统一说
              //   <c>{键}:{旧值}→{新值}</c>。比旧文案多带的信息是"从哪个池改过来的"（取证要的正是这个）。
              poolNote2.Contains($"fake-ip-range6:fd99:1::/64→{Pool6}"), poolArm2 + " || " + poolNote2);

        string poolArm2Same = KernelConfig.Transform(
            SubPool6.Replace("fd99:1::/64", "fdfe:dcba:9876::0/64"), null, null, 2, Pool6,
            out _, out string poolNote2b);
        Check("1.0.129 档 2: 订阅池与生效池同一网络号（写法不同）⇒ 不改也不出声",
              poolArm2Same.Contains("fake-ip-range6: fdfe:dcba:9876::0/64") &&
              !poolNote2b.Contains("fake-ip-range6"), poolArm2Same + " || " + poolNote2b);

        string poolArm1 = KernelConfig.Transform(SubPool6, null, null, 1, Pool6, out _, out _);
        Check("1.0.129 档 1: 订阅的 fake-ip-range6 一个字节都不碰（顶层 false 解析时清空，改原文无收益）",
              poolArm1.Contains("fake-ip-range6: fd99:1::/64"), poolArm1);

        // ★ 同批顺带修掉的日志噪声（Docs/67 §十二.4）：`routes` 行原先把 `剔除=` 印两遍。
        //   调用方那处已删，这里钉住 Describe() 自己是唯一的出处。
        RouteInclusion.Plan withDrop = RouteInclusion.Build(new RouteInclusion.Input(
            new List<string> { "1.2.3.4/33" }, new List<string>(), false, 0, Pool6,
            new List<string>(), new List<string>(), false));
        RouteInclusion.Plan noDrop = RouteInclusion.Build(new RouteInclusion.Input(
            new List<string> { "0.0.0.0/0" }, new List<string>(), false, 0, Pool6,
            new List<string>(), new List<string>(), false));
        Check("1.0.129 routes 判据行的 剔除= 只印一次（Dropped>0 一个、Dropped=0 不出现）",
              withDrop.Dropped.Count > 0 && Occurrences(withDrop.Describe(), "剔除=") == 1 &&
              Occurrences(noDrop.Describe(), "剔除=") == 0,
              withDrop.Describe() + " || " + noDrop.Describe());
    }

    /// <summary>
    /// ★【1.0.134 · 行内 dns 按档改写】行内流式订阅（<c>dns: {…}</c> / <c>tun: {…}</c>）的改写判据。
    ///
    /// 【这一组钉的是什么】Docs/68 §七 记的真债：这类订阅以前<b>整块不改且不出声</b>，
    ///   于是同一个档位有两种数据面 —— 块写法拿到 fake-ip + 档位 v6 键全套，行内写法拿到
    ///   订阅原文（常见就是 <c>enhanced-mode: redir-host</c>，而 run 24 实测 redir-host 下
    ///   国内解析器给污染答案、域名流量必死），且快照里一行线索都没有。
    /// 【三类边界，缺一类都算没钉住】
    ///   ① 该改的改到，且与块写法那一支<b>同一份键表</b>（含"缺才补"与"已满足不动"两种语义）；
    ///   ② 不敢动的出声：跨行流式、<c>key:value</c> 无空格（流式里那是一个标量）——
    ///      改坏 YAML 的代价是"内核起不来但隧道照装"（run 25），宁可漏改；
    ///   ③ 幂等：跑第二遍逐字相同。补写键如果不判已存在，重复连接会把同一个键写出两三个，
    ///      而 yaml.v3 对重复键<b>直接报错</b>。
    /// </summary>
    private static void InlineShapes134()
    {
        const string Pool6 = "fdfe:dcba:9876::/64";
        const string Head = "mode: rule\n";
        const string InlineDns = Head +
            "dns: {enable: true, enhanced-mode: redir-host, ipv6: false, " +
            "nameserver: ['https://doh.pub/dns-query', 'https://dns.alidns.com/dns-query']}\n";

        static string DnsRow(string yaml) => yaml.Split('\n').First(l => l.StartsWith("dns:"));

        // ── ① 键表与块写法对齐 ────────────────────────────────────────────
        string i2 = KernelConfig.Transform(InlineDns, null, null, 2, Pool6, out _, out string n2);
        string row2 = DnsRow(i2);
        Check("1.0.134 行内 dns: redir-host 被强制成 fake-ip（数据面地基，不分档位）",
              row2.Contains("enhanced-mode: fake-ip") && !row2.Contains("redir-host"), row2);
        Check("1.0.134 行内 dns 档 2: 订阅的 ipv6: false 抬成 true，缺的 v6 池补生效池（与 include 路由同源）",
              row2.Contains("ipv6: true") && row2.Contains("fake-ip-range6: " + Pool6) &&
              TopIpv6Value(i2) == "true", row2);
        Check("1.0.134 行内 dns: 缺 fake-ip-range / fake-ip-filter 也补（同块写法那一份键表）",
              row2.Contains("fake-ip-range: 198.18.0.1/16") &&
              row2.Contains("fake-ip-filter: ['*.lan'"), row2);
        Check("1.0.134 行内 dns: 白名单外的段逐字保留 —— nameserver 里带引号的逗号不许被当成段分隔",
              row2.Contains("nameserver: ['https://doh.pub/dns-query', 'https://dns.alidns.com/dns-query']"), row2);
        Check("1.0.134 行内 dns: 补写不写出重复键（一个键只出现一次；yaml.v3 遇重复键直接报错）",
              Occurrences(row2, "enhanced-mode:") == 1 && Occurrences(row2, "ipv6:") == 1 &&
              Occurrences(row2, "fake-ip-range:") == 1 && Occurrences(row2, "fake-ip-range6:") == 1, row2);
        Check("1.0.134 行内 dns: 改写要出声（快照 DNS覆盖= 里看得见改了哪几个键）",
              n2.Contains("行内") && n2.Contains("enhanced-mode"), n2);
        Check("1.0.134 行内 dns: ★ 跑第二遍逐字相同（幂等 ⇒ 多轮热重载不会越插越多）",
              KernelConfig.Transform(i2, null, null, 2, Pool6, out _, out _) == i2, DnsRow(i2));

        string i1 = KernelConfig.Transform(InlineDns, null, null, 1, Pool6, out _, out _);
        string row1 = DnsRow(i1);
        Check("1.0.134 行内 dns 档 1: 压成 ipv6: false（AAAA 封堵），但不写 v6 池（顶层 false 时那是死配置）",
              row1.Contains("ipv6: false") && !row1.Contains("fake-ip-range6") &&
              TopIpv6Value(i1) == "false", row1);

        string i0 = KernelConfig.Transform(InlineDns, null, null, 0, Pool6, out _, out _);
        string row0 = DnsRow(i0);
        Check("1.0.134 行内 dns 档 0: fake-ip 照强制（与档位无关），v6 键按订阅原文且顶层不写",
              row0.Contains("enhanced-mode: fake-ip") && row0.Contains("ipv6: false") &&
              !row0.Contains("fake-ip-range6") && TopIpv6Value(i0) == null, row0);

        const string InlinePool6Diff = Head + "dns: {enhanced-mode: fake-ip, fake-ip-range6: fd99:1::/64}\n";
        string p1 = KernelConfig.Transform(InlinePool6Diff, null, null, 1, Pool6, out _, out _);
        Check("1.0.134 行内 dns 档 1: 订阅的 v6 池一个字节不碰（同块写法：清空交给 parseIPV6）",
              DnsRow(p1).Contains("fake-ip-range6: fd99:1::/64"), DnsRow(p1));
        string p2 = KernelConfig.Transform(InlinePool6Diff, null, null, 2, Pool6, out _, out string np2);
        Check("1.0.134 行内 dns 档 2: 与生效池不同的订阅池改成生效池，并在出声里带上旧值",
              DnsRow(p2).Contains("fake-ip-range6: " + Pool6) && !p2.Contains("fd99:1::") &&
              np2.Contains("fake-ip-range6:fd99:1::/64→"), p2 + " || " + np2);
        string p2same = KernelConfig.Transform(
            InlinePool6Diff.Replace("fd99:1::/64", "fdfe:dcba:9876::0/64"), null, null, 2, Pool6,
            out _, out string np2same);
        Check("1.0.134 行内 dns 档 2: 同一网络号只是写法不同 ⇒ 不改也不提这个键（归一后比较，同 1.0.129）",
              DnsRow(p2same).Contains("fake-ip-range6: fdfe:dcba:9876::0/64") &&
              !np2same.Contains("fake-ip-range6"), p2same + " || " + np2same);

        string emptyMap = KernelConfig.Transform(Head + "dns: {}\n", null, null, 0, Pool6, out _, out _);
        Check("1.0.134 行内 dns: 空映射 {} 补齐时不写出 {, …}（头一个键前面不许有逗号）",
              emptyMap.Contains("dns: {enhanced-mode: fake-ip, fake-ip-range: 198.18.0.1/16"), emptyMap);

        // ── ② 不敢动就出声 ───────────────────────────────────────────────
        string cross = KernelConfig.Transform(
            Head + "dns: {enable: true,\n      enhanced-mode: redir-host}\n", null, null, 2, Pool6,
            out _, out string nCross);
        Check("1.0.134 行内 dns 跨行流式: 整行解析不开 ⇒ 一条不改（改坏 YAML 的代价见 run 25）但要出声",
              cross.Contains("enhanced-mode: redir-host") && nCross.Contains("一条未改") &&
              nCross.Contains("跨行"), nCross);

        string noSpace = KernelConfig.Transform(Head + "dns: {enhanced-mode:redir-host}\n",
                                                null, null, 2, Pool6, out _, out string nNoSpace);
        Check("1.0.134 行内 dns: key:value 冒号后无空格，在流式里那是一个标量 ⇒ 不猜、不改、出声",
              noSpace.Contains("enhanced-mode:redir-host") && nNoSpace.Contains("一条未改") &&
              nNoSpace.Contains("没有空格"), nNoSpace);

        // ★ 判据本身的一条订正：键行带注释不等于行内写法。
        string commented = KernelConfig.Transform(
            Head + "dns: # 订阅说明\n    enable: true\n    enhanced-mode: redir-host\n",
            null, null, 2, Pool6, out _, out _);
        Check("1.0.134 判据订正: `dns: # 注释` 是块写法（旧判据把注释当值 ⇒ 整块静默不改）",
              commented.Contains("    enhanced-mode: fake-ip") && commented.Contains("    ipv6: true"),
              commented);

        string blockEmpty = KernelConfig.Transform(
            Head + "dns:\n    enhanced-mode:\n    enable: true\n", null, null, 2, Pool6,
            out _, out string nBlockEmpty);
        Check("1.0.134 块写法 enhanced-mode 值为空: 仍按原样不动（插同缩进行会把它下面的子键挂到新键上），但从静默变出声",
              blockEmpty.Contains("    enhanced-mode:\n") && !blockEmpty.Contains("fake-ip-range") &&
              nBlockEmpty.Contains("enhanced-mode 是块写法"), nBlockEmpty);

        // ── ③ 行内 tun ───────────────────────────────────────────────────
        string tun = KernelConfig.Transform(Head + "tun: {enable: 'true', stack: gvisor}\n",
                                            null, null, 0, Pool6, out _, out string nTun);
        Check("1.0.134 行内 tun: 缺 dns-hijack 也补（块写法那一支一直会补，行内以前只改已有的键）",
              tun.Contains("dns-hijack: [any:53]"), nTun + " || " + tun);
        Check("1.0.134 行内 tun: enable 写成带引号的 'true' —— 旧正则 /enable:\\s*true/ 漏的那格现在也改 false",
              tun.Contains("enable: false") && !tun.Contains("'true'"), tun);

        string tunCross = KernelConfig.Transform(Head + "tun: {enable: true,\n      stack: gvisor}\n",
                                                 null, null, 0, Pool6, out _, out string nTunCross);
        Check("1.0.134 行内 tun 跨行流式: 退回旧正则 —— enable 在本行仍必须改（否则内核去建 wintun），并说明只改了这些",
              tunCross.Contains("enable: false") && nTunCross.Contains("只按旧正则改"), nTunCross);

        string tun6 = KernelConfig.Transform(Head + "tun: {enable: false, dns-hijack: [any:53]}\n",
                                             null, null, 2, Pool6, out _, out _);
        Check("1.0.134 行内 tun 档 2: 缺 inet6-address 补生效池网络号+1（与块写法同为缺才补）",
              tun6.Contains("inet6-address: [fdfe:dcba:9876::1/126]"), tun6);

        string tunHijackKept = KernelConfig.Transform(
            Head + "dns:\n    enhanced-mode: fake-ip\ntun: {enable: false, dns-hijack: ['223.5.5.5:53', any:53]}\n",
            null, null, 0, Pool6, out _, out _);
        Check("1.0.134 行内 tun: 现值里已有 any:53 ⇒ 整段不动（订阅另外写的劫持地址是它的，别丢）",
              tunHijackKept.Contains("dns-hijack: ['223.5.5.5:53', any:53]"), tunHijackKept);

        // ── ④ 1.0.134 留下的那一格：行内订阅上的用户覆盖（本批关掉）────────────
        // 1.0.134 的判据是"行内 dns 上一条覆盖都不叠"，因为覆盖那一路只在块写法上跑。
        // 权威键表之后，覆盖是<b>表里的一行</b>，块写法与行内写法拿同一批行 ⇒ 这一格变成
        // "覆盖真的落进行内配置"；而整行解析不开时，仍旧是全有或全无 + 两件事都说清。
        DnsConfig overrides = DnsConfig.Parse("nameserver = 223.5.5.5\nfake-ip-range = 198.20.0.1/16\n");
        Check("1.0.134 夹具前提: 这两条覆盖本身是有效项（不是被 Validate 拒了才没应用）",
              overrides.Entries.Count == 2 && overrides.Rejected.Count == 0,
              overrides.Describe());
        string inlineWithOverride = KernelConfig.Transform(InlineDns, null, overrides, 2, Pool6,
                                                           out _, out string nInlineOv);
        Check("1.0.135 ★ 行内 dns 上用户覆盖真的落地（档位键与覆盖同一批行，不再半应用）",
              overrides.IsEmpty == false &&
              DnsRow(inlineWithOverride).Contains("nameserver: ['223.5.5.5']") &&
              DnsRow(inlineWithOverride).Contains("fake-ip-range: 198.20.0.1/16") &&
              DnsRow(inlineWithOverride).Contains("enhanced-mode: fake-ip") &&
              nInlineOv.Contains("应用 2 项"),
              nInlineOv + " || " + DnsRow(inlineWithOverride));
        Check("1.0.135 行内 dns 覆盖：★ 跑第二遍逐字相同（补写的覆盖键不能越插越多）",
              KernelConfig.Transform(inlineWithOverride, null, overrides, 2, Pool6, out _, out _)
                  == inlineWithOverride, DnsRow(inlineWithOverride));

        // ── ⑤ 控制组：同一份覆盖在块写法上照旧叠进去 ─────────────────────────
        // ★ 控制组的价值在 1.0.135 之后更大了：行内那一支现在也会"应用 N 项"，
        //   没有这块对照，就无法判断"应用"是不是同一把尺。
        string blockWithOverride = KernelConfig.Transform(
            Head + "dns:\n    enable: true\n    nameserver: ['223.6.6.6']\n", null, overrides, 2, Pool6,
            out _, out string nBlockOv);
        Check("1.0.134 控制组: 同一份覆盖在块写法上确实叠进去（也盖掉我们刚补的默认池）⇒ 上一条不是判据失效",
              nBlockOv.Contains("应用 2 项") &&
              blockWithOverride.Contains("nameserver: ['223.5.5.5']") &&
              blockWithOverride.Contains("fake-ip-range: 198.20.0.1/16"), nBlockOv + " || " + blockWithOverride);

        // ★ 两种写法拿到的<b>键与值</b>必须一致（值也一样）—— 这正是"同一个决定只写一遍"的判据。
        //   不逐行比结构：块写法与行内写法的落点本来就不同（前者插行、后者在同一行里补段），
        //   要钉的是"这一档最终写了哪几格、每格什么值"。
        static bool HasAll(string yaml, params string[] keys) => keys.All(yaml.Contains);
        string[] sixDecisions =
        {
            "enhanced-mode: fake-ip", "ipv6: true", "fake-ip-range: 198.20.0.1/16",
            "fake-ip-range6: fdfe:dcba:9876::/64", "fake-ip-filter:", "nameserver: ['223.5.5.5']",
        };
        Check("1.0.135 ★ 行内与块写法最终写出的格与值相同（同一个档位只有一套数据面）",
              HasAll(inlineWithOverride, sixDecisions) && HasAll(blockWithOverride, sixDecisions),
              DnsRow(inlineWithOverride) + " || " + string.Join(" / ",
                  blockWithOverride.Split('\n').Where(l => l.StartsWith("    "))));

        // ★ 表驱动最容易悄悄改掉的是**行的位置**（改动前是命令式一段一段 Insert，
        //   现在是"行序 = 插入顺序 + 锚点"）。这一条把块写法新建键的落点逐字钉死：
        //   enhanced-mode（锚点空 ⇒ 作第一个子键）→ ipv6（锚 enhanced-mode）→
        //   fake-ip-range（锚 enhanced-mode，且这条是用户覆盖）→ fake-ip-range6（锚 fake-ip-range）→
        //   fake-ip-filter（锚 fake-ip-range）→ 订阅原有行（enable / nameserver）在后。
        // 只取 dns 段：本份配置没有 tun 块，写手会补一个种子块，整份扫"4 空格开头"会把它算进来。
        static string[] DnsBlockChildKeys(string yaml)
        {
            var keys = new List<string>();
            bool inDns = false;
            foreach (string l in yaml.Split('\n'))
            {
                if (l.StartsWith("dns:"))
                {
                    inDns = true;
                    continue;
                }
                if (!inDns)
                    continue;
                if (l.Trim().Length == 0)
                    continue;
                if (!char.IsWhiteSpace(l[0]))
                    break;
                string t = l.TrimStart();
                keys.Add(t.Substring(0, t.IndexOf(':')));
            }
            return keys.ToArray();
        }
        string[] blockOrder = DnsBlockChildKeys(blockWithOverride);
        Check("1.0.135 ★ 块写法的插入次序与 1.0.134 逐字相同（行表只是换了决定处，没换落点）",
              string.Join(",", blockOrder) ==
              "enhanced-mode,ipv6,fake-ip-range,fake-ip-range6,fake-ip-filter,enable,nameserver",
              string.Join(",", blockOrder));

        // ── ⑥ 整行不敢动时：覆盖与档位键一起按原文，但两条都要喊 ───────────────
        string crossOv = KernelConfig.Transform(
            Head + "dns: {enable: true,\n      enhanced-mode: redir-host}\n", null, overrides, 2, Pool6,
            out _, out string nCrossOv);
        Check("1.0.135 跨行流式 + 覆盖: 全有或全无（一条不落地退回原文）且两件事同时出声",
              nCrossOv.Contains("一条未改") && nCrossOv.Contains("2 项均未应用") &&
              nCrossOv.Contains("行内整行未改") && !crossOv.Contains("223.5.5.5") &&
              !crossOv.Contains("198.20.0.1/16") && crossOv.Contains("redir-host"), nCrossOv);

        // ── ⑦ 被权威表丢掉的覆盖（对照 Verge 的 overridden）必须指名说清 ────────
        const string Arm1Block = Head + "dns:\n    enable: true\n    enhanced-mode: fake-ip\n";
        DnsConfig v6Override = DnsConfig.Parse("ipv6 = true\n");
        string discarded = KernelConfig.Transform(Arm1Block, null, v6Override, 1, Pool6,
                                                 out _, out string nDiscarded);
        Check("1.0.135 档 1 + 用户写 dns.ipv6=true: 这一格归应用 ⇒ 不写、并点名说清被丢掉与为什么",
              discarded.Contains("    ipv6: false") && !discarded.Contains("    ipv6: true") &&
              nDiscarded.Contains("1 项均未应用：ipv6(由 settings 档位决定（当前档 1 ⇒ false）"),
              nDiscarded);
        DnsConfig v6Same = DnsConfig.Parse("ipv6 = false\n");
        string sameValue = KernelConfig.Transform(Arm1Block, null, v6Same, 1, Pool6,
                                                 out _, out string nSameValue);
        Check("1.0.135 同值不算丢弃: 用户写的与档位要写的是同一个值 ⇒ 不再谎报\"均未应用\"（旧写法照报）",
              sameValue.Contains("    ipv6: false") &&
              nSameValue.Contains("与生效值一致（无需改动）") && !nSameValue.Contains("均未应用"),
              nSameValue);
        DnsConfig range6AtArm1 = DnsConfig.Parse("fake-ip-range6 = fd99:1::/64\n");
        string deadRange6 = KernelConfig.Transform(Arm1Block, null, range6AtArm1, 1, Pool6,
                                                  out _, out string nDeadRange6);
        Check("1.0.135 档 <2 的 fake-ip-range6 是死配置: 一个字节不写 ⇒ 必然算丢弃（同值也不能免）",
              !deadRange6.Contains("fake-ip-range6") &&
              nDeadRange6.Contains("fake-ip-range6(需 ipv6=2"), nDeadRange6 + " || " + deadRange6);

        // ── ⑧ tun 块写法不再"改了也不吭声"；enable 缺键不补（表说了算）──────────
        string tunBlock = KernelConfig.Transform(
            Head + "tun:\n    enable: true\n    stack: gvisor\n    dns-hijack: [any:53]\n",
            null, null, 0, Pool6, out _, out string nTunBlock);
        Check("1.0.135 tun 块写法: enable 被压回 false 这件事现在也要出声（1.0.134 是改完不动声色）",
              tunBlock.Contains("    enable: false") &&
              nTunBlock.Contains("tun 块写法：改 enable:true→false"), nTunBlock);
        // 只看 tun 那一段：订阅没有 dns 块时我们会新建一个，里面本来就有 <c>enable: true</c> ——
        // 按整份 YAML 判"还有没有 enable:"会把它算进来，判据就空转了。
        static string TunSection(string yaml)
        {
            var list = new List<string>();
            bool inTun = false;
            foreach (string l in yaml.Split('\n'))
            {
                if (l.StartsWith("tun:"))
                {
                    inTun = true;
                    list.Add(l);
                    continue;
                }
                if (!inTun)
                    continue;
                if (l.Trim().Length > 0 && !char.IsWhiteSpace(l[0]))
                    break;
                list.Add(l);
            }
            return string.Join("\n", list);
        }

        string tunNoEnable = KernelConfig.Transform(Head + "tun:\n    stack: gvisor\n",
                                                    null, null, 0, Pool6, out _, out string nTunNoEnable);
        Check("1.0.135 tun 缺 enable 不补（mihomo 默认就是 false，补一行等于替订阅作者说话），" +
              "但缺的 dns-hijack 照补",
              !TunSection(tunNoEnable).Contains("enable:") &&
              TunSection(tunNoEnable).Contains("dns-hijack: [any:53]") &&
              nTunNoEnable.Contains("补 dns-hijack"), TunSection(tunNoEnable) + " || " + nTunNoEnable);
        string inlineTunNoEnable = KernelConfig.Transform(Head + "tun: {stack: gvisor}\n",
                                                         null, null, 0, Pool6, out _, out _);
        Check("1.0.135 ★ 行为变化：行内 tun 缺 enable 时也不再补（1.0.134 用 Align 补了，与块写法不一致）",
              !TunSection(inlineTunNoEnable).Contains("enable:") &&
              inlineTunNoEnable.Contains("dns-hijack: [any:53]"), TunSection(inlineTunNoEnable));
        string tunParent = KernelConfig.Transform(
            Head + "tun:\n    enable:\n    stack: gvisor\n", null, null, 0, Pool6,
            out _, out string nTunParent);
        Check("1.0.135 tun enable 是块父键（值为空）: 不动它，但从静默变出声（run 25 的孤儿行同源）",
              TunSection(tunParent).Contains("    enable:") &&
              nTunParent.Contains("enable(块写法，未替换)"), nTunParent);
    }

    private static int Occurrences(string s, string needle)
    {
        int n = 0;
        for (int i = s.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = s.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            n++;
        return n;
    }

    /// <summary>
    /// ★【1.0.127】台账读侧自愈的判据。
    /// 实物（Docs/67 §八）：1.0.126 装机后第一次 arm=1 拨号的判据行是
    /// <c>routes arm=1 … v4ex=37 v6ex=0</c> —— 手工往 <c>node-exclusions.txt</c>
    /// 补一行 <c>Stale=…</c> 逼一次全量重解析，才变回 <c>v6ex=3</c> 并把三条 <c>/128</c>
    /// 装到物理 WLAN 网卡上。也就是说 1.0.126 的修复<b>在包里但一次都没跑</b>：
    /// 缓存没过 TTL 时 <c>RefreshBlocking</c> 整个分支都被跳过，旧文件里
    /// "v6 字面量键 = 空值" 那几行被原样读回、再原样写回。
    /// 判据只有一条：<b>键本身是不是地址字面量</b>。是 ⇒ 键就是答案，不需要解析；
    /// 不是（域名）⇒ 空值是"这一轮解析失败/没有 AAAA"的真实记录，不许凭空填。
    /// </summary>
    private static void LedgerRepairShapes127()
    {
        // ── ① 疤本身：装机实物那三条 v6 空值行 ────────────────────────────
        List<string> repairedV6 = RouteInclusion.RepairLedgerEntry(
            "2604:a00:101:2b:25::1", new List<string>());
        Check("1.0.127 补漏: v6 字面量键的空值补成该地址（旧代码按族筛留下的疤，实物 3 条）",
              repairedV6.Count == 1 && repairedV6[0] == "2604:a00:101:2b:25::1",
              string.Join(",", repairedV6));

        List<string> repairedV4 = RouteInclusion.RepairLedgerEntry(
            "149.28.10.20", new List<string>());
        Check("1.0.127 补漏: v4 字面量键的空值同样补 —— 疤不分族，只认『键是地址』",
              repairedV4.SequenceEqual(new[] { "149.28.10.20" }), string.Join(",", repairedV4));

        // ── ② 不许越界：域名键的空值是真实记录 ────────────────────────────
        Check("1.0.127 补漏: ★ 域名键的空值保持为空（那是『没解析出来』，不是『没写进去』）",
              RouteInclusion.RepairLedgerEntry("hk-a.example.com", new List<string>()).Count == 0);
        Check("1.0.127 补漏: 带尾点的 FQDN 也不算地址（别把主机名读成 0.0.0.0 之类）",
              RouteInclusion.RepairLedgerEntry("host.local.", new List<string>()).Count == 0);

        // ── ③ 有值一律不动，且幂等（下一次连接不会把补出来的再改回去）────────
        List<string> withValues = new() { "1.2.3.4", "2408:800:1234::1" };
        Check("1.0.127 补漏: 非空值原样返回（一个地址都不多、一个都不删）",
              ReferenceEquals(withValues, RouteInclusion.RepairLedgerEntry("1.2.3.4", withValues)) &&
              withValues.SequenceEqual(new[] { "1.2.3.4", "2408:800:1234::1" }));
        Check("1.0.127 补漏: 幂等 —— 补出来的形态再过一次不产生第二个值",
              RouteInclusion.RepairLedgerEntry("2604:a00:101:2b:25::1", repairedV6)
                  .SequenceEqual(repairedV6));

        // ── ④ 规范形态：补出来的值必须和解析器写台账时的写法一致 ────────────
        //    否则同一个节点在台账里留两行（大写键一行、小写值一行），下一次读又是空值。
        List<string> canonical = RouteInclusion.RepairLedgerEntry(
            "2604:A00:101:2B:25::1", new List<string>());
        Check("1.0.127 补漏: 大小写/展开形态的键补成 IPAddress 的规范写法（与解析器同源，落盘不自愈失败）",
              canonical.Count == 1 && canonical[0] == "2604:a00:101:2b:25::1",
              string.Join(",", canonical));

        // ── ⑤ 端到端：读台账 → 补漏 → 候选 → arm=1 的 v6 排除桶 ────────────
        //    这一条才是装机判据 v6ex=0 → v6ex=3 的那条链，逐字照实物摆。
        var ledger = new List<(string Host, List<string> Values)>
        {
            ("2604:a00:101:2b:25::1", new List<string>()),          // 疤：v6 字面量键空值
            ("2a01:4:cafe::9", new List<string>()),                 // 疤：同上
            ("149.28.10.20", new List<string> { "149.28.10.20" }),  // 正常：v4 已解析
            ("hk-a.example.com", new List<string>()),               // 正常：域名解析失败
        };
        var chain = RouteInclusion.HostRouteCandidates(
            ledger.Select(kv => RouteInclusion.RepairLedgerEntry(kv.Host, kv.Values))
                  .SelectMany(x => x), 500);
        var arm1 = RouteInclusion.Build(new RouteInclusion.Input(
            new List<string> { "0.0.0.0/0" }, new List<string>(), false, 1, "fdfe:dcba:9876::/64",
            new List<string>(), chain, true));
        Check("1.0.127 端到端: 旧形状台账在 arm=1 下产出 2 条 v6 /128 + 1 条 v4 /32（v6ex 不再是 0）",
              arm1.Ipv6Excludes.Contains("2604:a00:101:2b:25::1/128") &&
              arm1.Ipv6Excludes.Contains("2a01:4:cafe::9/128") &&
              arm1.Ipv4Excludes.Contains("149.28.10.20/32") &&
              !arm1.Ipv6Excludes.Any(r => r.StartsWith("hk-a")), arm1.Describe());
        var arm0 = RouteInclusion.Build(new RouteInclusion.Input(
            new List<string> { "0.0.0.0/0" }, new List<string>(), false, 0, "fdfe:dcba:9876::/64",
            new List<string>(), chain, true));
        Check("1.0.127 端到端: 默认档 arm=0 逐字旧行为 —— v6 一条都不下发，且必须点名丢弃",
              arm0.Ipv6Excludes.Count == 0 &&
              arm0.Dropped.Any(d => d.Contains("节点排除 v6 且 arm=0") &&
                                    d.Contains("2604:a00:101:2b:25::1/128")), arm0.Describe());
    }

    /// <summary>
    /// 【1.0.128】界面「本机 v6 面貌」那一行的文案。
    /// 钉它的理由只有一条：<b>Unknown 不许被说成"没有 v6"</b> —— 读数分三档，
    /// 而"读不到"在界面上如果长得和"确实没有"一样，用户就会把未知当安全，
    /// 抬档决策于是建立在一句假话上（AppContainer 里能不能枚举地址至今零实物，
    /// Unknown 不是理论档：装机日志里 arm=0 那行读数出现 0 次，正是没实物）。
    /// </summary>
    private static void Ipv6FaceLineShapes128()
    {
        const RouteInclusion.V6Face G = RouteInclusion.V6Face.Global;
        const RouteInclusion.V6Face N = RouteInclusion.V6Face.None;
        const RouteInclusion.V6Face U = RouteInclusion.V6Face.Unknown;

        string lineG = RouteInclusion.FaceLine(G, "有全局 v6 2604::1");
        Check("1.0.128 读数: 有全局 v6 ⇒ 明说泄漏面存在，且把实物地址带上",
              lineG.Contains("泄漏面存在") && lineG.Contains("2604::1"), lineG);

        string lineN = RouteInclusion.FaceLine(N, "读到 3 个 v6 地址，全部非全局");
        Check("1.0.128 读数: 无全局 v6 ⇒ 明说这条网络上抬档不改变任何东西",
              lineN.Contains("没有 v6 泄漏面") && lineN.Contains("不改变任何东西"), lineN);

        string lineU = RouteInclusion.FaceLine(U, "采集失败=UnauthorizedAccessException");
        Check("1.0.128 读数: 读不到 ⇒ 只说未知，并明写「不等于安全」",
              lineU.Contains("读不到") && lineU.Contains("不等于安全"), lineU);

        // 这一条是本节的全部理由：Unknown 与 None 的文案必须一眼可分。
        Check("1.0.128 读数: 「读不到」绝不写成「没有」（两档文案互斥）",
              !lineU.Contains("没有 v6 泄漏面") && !lineN.Contains("读不到"),
              lineU + " ‖ " + lineN);

        // 读数与档位无关：LeakNote 在 arm≥1 回空串（那是 arm=0 的后果播报），
        // 而界面上这一行三档都得在 —— 否则档 1/2 看不见自己堵的面到底存不存在。
        Check("1.0.128 读数: FaceLine 三档都有话（对比 LeakNote 只在 arm=0 说话）",
              lineG.Length > 0 && lineN.Length > 0 && lineU.Length > 0 &&
              RouteInclusion.LeakNote(1, G).Length == 0 &&
              RouteInclusion.LeakNote(0, G).Contains("泄漏"),
              RouteInclusion.LeakNote(1, G) + "‖" + RouteInclusion.LeakNote(0, G));

        // detail 原样透传：界面那行是唯一能看出"采集到底返回了什么"的地方，
        // 掐短或改写会让 Unknown 与 None 又长得一样。
        Check("1.0.128 读数: detail 逐字进末尾（不截断、不改写）",
              RouteInclusion.FaceLine(N, "读到 0 个 v6 地址，全部非全局")
                  .EndsWith("读到 0 个 v6 地址，全部非全局"));
    }

    /// <summary>
    /// 顶层（第 0 列起笔）<c>ipv6:</c> 的值；文件里没有这个键返回 null。
    /// ★ 缩进行一律不算 —— <c>dns:</c> 块里也有一个 <c>ipv6</c>，那是另一个字段（AAAA 解析开关）。
    /// </summary>
    private static string? TopIpv6Value(string yaml)
    {
        List<string> lines = TopIpv6Lines(yaml);
        if (lines.Count == 0)
            return null;
        string line = lines[0];
        int idx = line.IndexOf(':');
        return idx < 0 ? null : line.Substring(idx + 1).Trim();
    }

    private static List<string> TopIpv6Lines(string yaml) =>
        yaml.Replace("\r\n", "\n").Split('\n').Where(l => l.StartsWith("ipv6")).ToList();

    // ── 【当前批次】G4：活动连接强断 ─────────────────────────────────────
    // 这一组的三条都是"装机会静默失效"的形状：id 没读出来 → 按钮画得出来但无断可依；
    // metadata 被当字符串 → 整列显示 UUID（1.0.75 真栽过）；端口/流量是字符串 → 显示 0。
    // ParseConnections 是纯函数（内核原文进、Conn 列表出），所以能在这里逐字钉住。
    private static void ConnectionKillShapes()
    {
        static List<KernelView.Conn> Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return KernelView.ParseConnections(doc.RootElement);
        }

        // ① 官方形态：metadata 是对象、端口是数字、流量是数字。
        var a = Parse(@"{""connections"":[{
            ""id"":""1f2c3d4e-5566-7788-99aa-bb0011223344"",
            ""chains"":[""直接连接"",""DIRECT""],
            ""metadata"":{""network"":""tcp"",""host"":""www.google.com"",
                          ""destinationPort"":443,""destinationIP"":""142.250.0.1""},
            ""upload"":209,""download"":102400}],
            ""up"":209,""down"":102400}");
        Check("G4: ★ id 读得出来（旧记录没有这一列 ⇒ 界面画得出「断开」也无从可断）",
              a.Count == 1 && a[0].Id == "1f2c3d4e-5566-7788-99aa-bb0011223344",
              a.Count == 0 ? "(空表)" : a[0].Id);
        Check("G4: metadata 按对象取（1.0.75 那次当字符串读 ⇒ 整列显示 UUID）",
              a[0].Target == "www.google.com:443", a[0].Target);
        Check("G4: network 读出来（断 UDP 会被应用马上重发，不显示协议就没法解释）",
              a[0].Network == "tcp", a[0].Network);
        Check("G4: 链路拼成 chains 的一行文本",
              a[0].Chain == "直接连接 > DIRECT", a[0].Chain);
        Check("G4: 上下行是数字时照读",
              a[0].Upload == 209 && a[0].Download == 102400,
              $"{a[0].Upload}/{a[0].Download}");

        // ② 老 Clash 那一族：数字写成字符串。旧实现只认 Number，于是界面永远"↑0 ↓0"，
        //   而"读不出来"和"读出来是 0"在界面上长得一模一样。
        var b = Parse(@"{""connections"":[{
            ""id"":""x1"",""metadata"":{""network"":""udp"",""host"":""a.b.c"",""destinationPort"":""53""},
            ""upload"":""1024"",""download"":""2048""}]}");
        Check("G4: ★ 端口/流量是字符串数字时也读得出来（不再静默成 0）",
              b[0].Target == "a.b.c:53" && b[0].Upload == 1024 && b[0].Download == 2048,
              $"{b[0].Target} ↑{b[0].Upload} ↓{b[0].Download}");
        Check("G4: udp 也照读", b[0].Network == "udp", b[0].Network);

        // ③ 兜底行的身份：host 缺失时退 sniffHost、再退 destinationIP；全都没有时
        //   必须是"目标未知"这句人话，不能再拿 id 顶上（id 现在有自己那一列）。
        var c1 = Parse(@"{""connections"":[{""id"":""u1"",""metadata"":{""sniffHost"":""sniffed.example""}}]}");
        Check("G4: 没有 host 时退 sniffHost（增强模式的真实来源）",
              c1[0].Target == "sniffed.example", c1[0].Target);
        var c2 = Parse(@"{""connections"":[{""id"":""u2"",""metadata"":{""destinationIP"":""1.1.1.1"",""destinationPort"":853}}]}");
        Check("G4: 连 sniffHost 也没有时退 destinationIP:port",
              c2[0].Target == "1.1.1.1:853", c2[0].Target);
        var c3 = Parse(@"{""connections"":[{""id"":""u3-uuid-like-0000""}]}");
        Check("G4: ★ metadata 整块缺失时明说「目标未知」，不再拿 id 冒充目标",
              c3[0].Target == "(目标未知)" && !c3[0].Target.Contains("u3") &&
              c3[0].Id == "u3-uuid-like-0000", c3[0].Target);

        // ④ 形状不对时不抛：这是 UI 每 3 秒都要走的读路径，抛一次就是整块白屏。
        Check("G4: connections 不是数组（旧内核/错误响应）→ 空表，不抛",
              Parse(@"{""error"":""boom""}").Count == 0 && Parse("[]").Count == 0);
        Check("G4: 数组里混进非对象条目时跳过那一条，不牵连其余",
              Parse(@"{""connections"":[""junk"",{""id"":""ok1""}]}").Count == 1);

        // ⑤ URL 转义：id 现在有三个来源（内核回话 / 命令文件原文 / 界面缓存的旧列表），
        //   带 / ? # 的值会把 DELETE 打到别的路径上去。
        Check("G4: ★ DELETE 的 URL 对 id 转义 —— 斜杠/问号/井号都被压成 %XX",
              MihomoController.ConnectionDeleteUri("a/b?c#d") ==
                  "http://127.0.0.1:9090/connections/a%2Fb%3Fc%23d",
              MihomoController.ConnectionDeleteUri("a/b?c#d"));
        Check("G4: 正常 UUID 转义后逐字不变（转义不能把好值改坏）",
              MihomoController.ConnectionDeleteUri("1f2c3d4e-5566-7788-99aa-bb0011223344") ==
                  "http://127.0.0.1:9090/connections/1f2c3d4e-5566-7788-99aa-bb0011223344");
        Check("G4: 空 id 仍是一个合法 URL（拒绝它是对上层的职责，不在这条里静默）",
              MihomoController.ConnectionDeleteUri("") == "http://127.0.0.1:9090/connections/");
    }

    // ── 【当前批次】G5：日志等级不被"看日志"这个动作改掉 ─────────────────
    // 旧实现无条件抬 debug、无条件恢复成 info —— 用户把内核设成 warning，
    // 界面上点一次"抓取 12 秒"就把它变成 info，且界面上不会有任何痕迹。
    private static void LogLevelPreserveShapes()
    {
        static (bool, string) Plan(string lvl) => MihomoController.LogStreamLevelPlan(lvl);

        Check("G5: 内核本已是 debug → 不抬、恢复也是 debug（不做无谓的 PATCH）",
              Plan("debug") == (false, "debug"));
        Check("G5: 认识的四档各自恢复回自己，一律不再硬编码 info",
              Plan("warning") == (true, "warning") && Plan("error") == (true, "error") &&
              Plan("silent") == (true, "silent") && Plan("info") == (true, "info"));
        Check("G5: 大小写与前后空格先归一再判（DEBUG 也是 debug，不该被当脏值改掉）",
              Plan("  Debug ") == (false, "debug") && Plan("WARNING") == (true, "warning"));
        Check("G5: ★ 脏值/空串一律恢复成 info，绝不把原样字符串拼进 PATCH 的 JSON 体",
              Plan("") == (true, "info") &&
              Plan("verbo") == (true, "info") &&
              Plan("debug\",\"interface-name\":\"") == (true, "info"),
              Plan("debug\",\"interface-name\":\"").Item2);
        Check("G5: 白名单就是内核那五个值，多一个都不认",
              !MihomoController.IsKnownLogLevel("trace") &&
              new[] { "silent", "error", "warning", "info", "debug" }
                  .All(MihomoController.IsKnownLogLevel));
    }

    // ── 【当前批次】G6 · 实时流量：累计 → 速率 ───────────────────────────
    // 官方 mihomo v1.19.32 的 GET /connections 响应体里那三个根字段是<b>累计量</b>
    // （tunnel/statistic/manager.go:124），每秒 blip 只在 WebSocket 推送里。
    // 我们不开新通道，走差分 —— 于是差分的三条"会把绿读反"的形状必须离线钉死。
    private static void TrafficRateShapes()
    {
        static KernelView.Traffic Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return KernelView.ParseTraffic(doc.RootElement);
        }

        // ① 字段名逐字对照官方 struct 的 json tag（写错一个字母就是永远 0，且不会报错）。
        var t = Parse(@"{""downloadTotal"":4096,""uploadTotal"":1024,""memory"":56623104,""connections"":[]}");
        Check("流量: 按官方 tag 读 uploadTotal / downloadTotal / memory",
              t.Upload == 1024 && t.Download == 4096 && t.Memory == 56623104,
              $"{t.Upload}/{t.Download}/{t.Memory}");
        Check("流量: 三字段全缺 → 三个 0（= 没读到，不是读到 0）",
              Parse(@"{""connections"":[]}").Equals(new KernelView.Traffic(0, 0, 0)));
        Check("流量: 根不是对象 → 三个 0，不抛",
              Parse("[]").Equals(default(KernelView.Traffic)) &&
              Parse(@"{""error"":""x""}").Equals(default(KernelView.Traffic)));
        Check("流量: 部分缺键只让那一项为 0，不牵连其余",
              Parse(@"{""downloadTotal"":7,""memory"":9}").Upload == 0 &&
              Parse(@"{""downloadTotal"":7,""memory"":9}").Download == 7);

        var t0 = new DateTime(2026, 10, 25, 10, 0, 0);
        var t3 = t0.AddSeconds(3);

        // ② 正常差分：3 秒里走了 3072 下行 / 1536 上行 ⇒ 1024 B/s 与 512 B/s。
        var ok = TrafficRate.Between(1000, 2000, t0, 1000 + 1536, 2000 + 3072, t3);
        Check("流量: 差分 = 增量/间隔（3 秒 3072B ⇒ 1024 B/s）",
              ok.Known && ok.Down == 1024 && ok.Up == 512, ok.Describe());

        // ③ 三条"不许报 0"的未知形状 —— 0 和"读不到"在界面上必须长得不一样。
        Check("流量: ★ 首个样本判未知（不画 0 B/s：刚连上和真没流量界面同形）",
              !TrafficRate.Between(0, 0, default, 5000, 9000, t0).Known &&
              TrafficRate.Between(0, 0, default, 5000, 9000, t0).WhyUnknown!.Contains("首次采样"));
        Check("流量: ★ 计数器变小判未知，绝不取绝对值（重启会被读成一次突发大流量）",
              !TrafficRate.Between(9000, 9000, t0, 10, 10, t3).Known &&
              TrafficRate.Between(9000, 9000, t0, 10, 10, t3).WhyUnknown!.Contains("重启"));
        Check("流量: ★ 上行跌而下行没跌也算重启（任一计数器回退就整组不可信，不半真半假）",
              !TrafficRate.Between(9000, 100, t0, 10, 500, t3).Known);
        Check("流量: 间隔非正判未知且不做除零（时钟回拨/同轮重复采）",
              !TrafficRate.Between(1, 1, t3, 5, 5, t0).Known &&
              !TrafficRate.Between(1, 1, t0, 5, 5, t0).Known);
        Check("流量: 空载是真值 —— 增量 0 必须判 Known 且速率真是 0",
              TrafficRate.Between(1000, 2000, t0, 1000, 2000, t3).Known &&
              TrafficRate.Between(1000, 2000, t0, 1000, 2000, t3).Down == 0);
        Check("流量: 未知时的文本是「↑—　↓—（原因）」，不是数字",
              TrafficRate.Between(0, 0, default, 5, 5, t0).Describe().Contains("↑—"),
              TrafficRate.Between(0, 0, default, 5, 5, t0).Describe());

        // ④ 单位表
        Check("流量: 速率单位分档（B/s / KB/s / MB/s）",
              TrafficRate.Rate.PerSecond(512) == "512B/s" &&
              TrafficRate.Rate.PerSecond(2048) == "2.0KB/s" &&
              TrafficRate.Rate.PerSecond(5 * 1024 * 1024) == "5.0MB/s",
              TrafficRate.Rate.PerSecond(5 * 1024 * 1024));
        Check("流量: 累计单位不带 /s",
              TrafficRate.Bytes(1024) == "1.0KB" && TrafficRate.Bytes(0) == "0B",
              TrafficRate.Bytes(1024));

        // ⑤ "三条全零才是没读到"这条判据：内存是把它和"隧道空载"分开的那一项。
        Check("流量: ★ 三条全零 → 读不到；有内存没流量 → 是真空载，不是没读到",
              TrafficRate.DescribeTotals(0, 0, 0).Contains("读不到") &&
              !TrafficRate.DescribeTotals(0, 0, 56623104).Contains("累计 读不到") &&
              TrafficRate.DescribeTotals(0, 0, 56623104).Contains("累计 ↑0B ↓0B"),
              TrafficRate.DescribeTotals(0, 0, 56623104));
        Check("流量: 老内核没有 memory 字段时内存单独判读不到，流量照画",
              TrafficRate.DescribeTotals(2048, 4096, 0).Contains("内存 读不到") &&
              TrafficRate.DescribeTotals(2048, 4096, 0).Contains("↑2.0KB"),
              TrafficRate.DescribeTotals(2048, 4096, 0));
    }

    private static string Join(List<string> lines) =>
        "[" + string.Join("⏎", lines.Where(l => l.Trim().Length > 0)) + "]";

    // ── ★【1.0.119 · 代理页排序】────────────────────────────────────────

    private static KernelView.Member Mem(string name, long delay,
                                         bool group = false, bool builtin = false) =>
        new(name, delay, group ? "url-test" : "ss", group, builtin, "", "");

    private static string Names(List<KernelView.Member> ms) =>
        string.Join(",", ms.Select(m => m.Name));

    private static void NodeSortShapes()
    {
        // 一组"作者有意排布"的真实形状：组在第一、内置策略在中间、节点混排。
        var src = new List<KernelView.Member>
        {
            Mem("🔰 选择节点", -1, group: true),
            Mem("📺 动画疯", -1, group: true),
            Mem("DIRECT", -1, builtin: true),
            Mem("B-慢", 300),
            Mem("a-中", 120),
            Mem("C-不通", 0),
            Mem("D-未测", -1),
            Mem("E-未测", -1),
        };

        // ① 默认必须是原序：界面拿的就是 Mode.Original，Order 对它一条都不动。
        Check("排序: ★ Original 逐字不动 —— 作者顺序（🔰 在第一位）是订阅的有意排布",
              Names(NodeSort.Order(src, NodeSort.Mode.Original)) == Names(src));

        // ② 分档判据本身（-1 组 / 0 不通 / >0 真延迟 / -1 普通 = 未测）
        Check("排序: 分档 —— 真延迟 0 档、不通 1 档、未测 2 档、组与内置不进序列",
              NodeSort.DelayBucket(Mem("x", 120)) == 0 &&
              NodeSort.DelayBucket(Mem("x", 0)) == 1 &&
              NodeSort.DelayBucket(Mem("x", -1)) == 2 &&
              NodeSort.DelayBucket(Mem("g", -1, group: true)) == -1 &&
              NodeSort.DelayBucket(Mem("DIRECT", -1, builtin: true)) == -1);

        // ③ ★ 本版最容易犯的错：拿 DelayMs 升序排会把"没测过"的 -1 排到最前。
        var byDelay = NodeSort.Order(src, NodeSort.Mode.Delay);
        Check("排序: ★ 按延迟时未测（-1）绝不排在有延迟的节点前面",
              byDelay.IndexOf(byDelay.First(m => m.Name == "D-未测")) >
              byDelay.IndexOf(byDelay.First(m => m.Name == "a-中")),
              Names(byDelay));
        Check("排序: 按延迟的完整序列 —— 组/内置留在原索引，真节点 120→300→不通→未测",
              Names(byDelay) == "🔰 选择节点,📺 动画疯,DIRECT,a-中,B-慢,C-不通,D-未测,E-未测",
              Names(byDelay));

        // ④ 排序只换顺序，不增删（"排序顺手过滤掉几条"是最阴的失效形状）
        Check("排序: 三种模式长度都等于输入（不增删）",
              NodeSort.Order(src, NodeSort.Mode.Original).Count == src.Count &&
              byDelay.Count == src.Count &&
              NodeSort.Order(src, NodeSort.Mode.Name).Count == src.Count);

        // ⑤ 名称排序：大小写不敏感（订阅里中英混排），且全表参与（组也按名排，
        //    因为这一档的语义就是"给我一个字母序的查找视图"，与延迟档的"别把组当节点"不同）。
        var byName = NodeSort.Order(src, NodeSort.Mode.Name);
        Check("排序: 按名称忽略大小写，a-中 排在 B-慢 前",
              byName.IndexOf(byName.First(m => m.Name == "a-中")) <
              byName.IndexOf(byName.First(m => m.Name == "B-慢")),
              Names(byName));

        // ⑥ 同档保持原序，不制造假比较（两条都未测 ⇒ D 在 E 前）
        Check("排序: 同为未测保持原序（D 在 E 前，不产生随机换位）",
              byDelay.IndexOf(byDelay.First(m => m.Name == "D-未测")) <
              byDelay.IndexOf(byDelay.First(m => m.Name == "E-未测")));

        // ⑦ 摘要必须把"多少条没测过"说出来 —— 否则 30/32 未测时前几名会被读成"最快"
        Check("排序: 延迟摘要 —— 有延迟 2 / 不通 1 / 未测 2（组与内置不计入）",
              NodeSort.DelaySummary(src) == "有延迟 2　不通 1　未测 2",
              NodeSort.DelaySummary(src));
    }

    // ── ★【1.0.119 · 订阅定时自动更新】──────────────────────────────────

    private static void SubscriptionAutoShapes()
    {
        var t0 = new DateTime(2026, 10, 25, 10, 0, 0);

        // ① 档位归一：认不出来一律「关」，不"就近取一档"。
        // ★【1.0.156】单位改成分钟：15 分钟档是新档；整数小时档（360/720/1440/4320）语义不变。
        Check("自动: NormalizeMinutes 只认白名单；认不出来/越界一律=关（不就近取一档）",
              SubscriptionAutoPolicy.NormalizeMinutes("15", null) == 15 &&
              SubscriptionAutoPolicy.NormalizeMinutes(" 360 ", null) == 360 &&
              SubscriptionAutoPolicy.NormalizeMinutes("0", null) == 0 &&
              SubscriptionAutoPolicy.NormalizeMinutes("", null) == 0 &&
              SubscriptionAutoPolicy.NormalizeMinutes(null, null) == 0 &&
              SubscriptionAutoPolicy.NormalizeMinutes("6", null) == 0 &&     // 小时值不走新键
              SubscriptionAutoPolicy.NormalizeMinutes("1", null) == 0 &&
              SubscriptionAutoPolicy.NormalizeMinutes("1000", null) == 0 &&
              SubscriptionAutoPolicy.NormalizeMinutes("abc", null) == 0);
        Check("1.0.156 15 分钟档在表里，且 0<15<60 → 所有 >Off 的判据都成立（不会漏成「关」）",
              SubscriptionAutoPolicy.IntervalMinutes.Contains(15) &&
              SubscriptionAutoPolicy.IsOn(15) &&
              SubscriptionAutoPolicy.IntervalMinutes[0] == SubscriptionAutoPolicy.Off);
        Check("自动: 关闭那一档永远排第一（默认值必须是「什么都不改」）",
              !SubscriptionAutoPolicy.IsOn(0) && SubscriptionAutoPolicy.IsOn(360));

        // ★【1.0.133】"关"从散着的 0 收成 Off 一处；出声边界同 SettingsParse：
        //   写了但被改掉才记一行，空值/缺键静默取默认。
        Check("1.0.133 Off == 0 且就是白名单第一格（搬家没改语义）",
              SubscriptionAutoPolicy.Off == 0 &&
              SubscriptionAutoPolicy.IntervalMinutes[0] == SubscriptionAutoPolicy.Off &&
              SubscriptionAutoPolicy.Label(SubscriptionAutoPolicy.Off) == "关闭");

        Nekovia.Vpn.RollingLog.Clear();
        int junk = SubscriptionAutoPolicy.NormalizeMinutes("abc", "appsettings");
        int onWhitelist = SubscriptionAutoPolicy.NormalizeMinutes("720", "appsettings");
        Check("1.0.156 NormalizeMinutes 认不出/不在档位 → 出声一行；在白名单 → 不出声",
              junk == SubscriptionAutoPolicy.Off && onWhitelist == 720 &&
              Nekovia.Vpn.RollingLog.Count("appsettings", "subAutoMinutes") == 1,
              "行数=" + Nekovia.Vpn.RollingLog.Count("appsettings", "subAutoMinutes"));

        Nekovia.Vpn.RollingLog.Clear();
        int empty = SubscriptionAutoPolicy.NormalizeMinutes("", "appsettings");
        Check("1.0.133 空值（没表过态）→ 关，且不出声",
              empty == SubscriptionAutoPolicy.Off &&
              Nekovia.Vpn.RollingLog.Lines.Count == 0,
              "记了 " + Nekovia.Vpn.RollingLog.Lines.Count + " 行");

        // ★【1.0.156】旧键兼容读入：已装机 settings.txt 里的 subAutoHours 必须还原成
        //   同一个档位（6 小时还是 6 小时），绝不许因为"15 分钟档新增"而变成别的档。
        Check("1.0.156 旧键 subAutoHours 折算：6→360 / 12→720 / 72→4320 / 0→0；非白名单仍是「关」",
              SubscriptionAutoPolicy.LegacyHoursToMinutes("6", null) == 360 &&
              SubscriptionAutoPolicy.LegacyHoursToMinutes("12", null) == 720 &&
              SubscriptionAutoPolicy.LegacyHoursToMinutes("72", null) == 4320 &&
              SubscriptionAutoPolicy.LegacyHoursToMinutes("0", null) == 0 &&
              SubscriptionAutoPolicy.LegacyHoursToMinutes("15", null) == 0 &&
              SubscriptionAutoPolicy.LegacyHoursToMinutes("1", null) == 0);
        Check("1.0.156 两个键并存按行号判胜负：后写的赢（手工追加 subAutoHours=0 仍然有效）",
              SubscriptionAutoPolicy.ResolveStored(2, "360", 1, "6", null) == 360 &&
              SubscriptionAutoPolicy.ResolveStored(1, "360", 2, "0", null) == 0 &&
              SubscriptionAutoPolicy.ResolveStored(2, "15", 3, "6", null) == 360 &&
              SubscriptionAutoPolicy.ResolveStored(1, "360", 0, null, null) == 360 &&
              SubscriptionAutoPolicy.ResolveStored(0, null, 1, "6", null) == 360 &&
              SubscriptionAutoPolicy.ResolveStored(0, null, 0, null, null) == 0);
        Check("1.0.156 LastLineOf 取最后一次出现的行号（大小写不敏感、跳过注释/空行）",
              Nekovia.Vpn.SettingsParse.LastLineOf(
                  "# subAutoMinutes=15\nsubAutoMinutes=360\n\nSubAutoMinutes=15\n", "subAutoMinutes") == 4 &&
              Nekovia.Vpn.SettingsParse.LastLineOf("no such key\n", "subAutoMinutes") == 0);

        // ② ★★【1.0.122 · 口径换了】连着 VPN 也照样动手：判据里再没有"会话"这一项。
        //   现读 clash-verge-rev：自动与手动是同一个 feat::update_profile（timer.rs 到点只调它），
        //   其判据只有"远程订阅 + 有 URL + allow_auto_update + 到点"四条，没有一条看在不在连；
        //   更新的是当前那份就走 update_config_with_force（PUT /configs?force=true 原地热重载），
        //   不重启内核、不断流。我们这一路本来就等价（FetchAsync(activate:true) + 写 profile
        //   那条照旧过 1.0.101 的写入闸）。证据逐条在 Docs/63 §四。
        Check("自动: ★ 到点就动手 —— 形参里没有会话状态（1.0.122 对齐 Verge，旧「会话中 Skip」已删）",
              SubscriptionAutoPolicy.Decide(360, t0.AddHours(7), t0, false, true).ShouldRun &&
              SubscriptionAutoPolicy.Decide(360, t0.AddHours(7), t0, false, true)
                  .Why.Contains("已过"));
        Check("自动: 切订阅进行中同样 Skip（两条流程叠在一起写 config.yaml 就是交叉写）",
              !SubscriptionAutoPolicy.Decide(360, t0.AddHours(7), t0, true, true).ShouldRun &&
              SubscriptionAutoPolicy.Decide(360, t0.AddHours(7), t0, true, true)
                  .Why.Contains("切订阅"));

        // ③ 关闭 / 没有生效订阅 / 读不到上次时间 —— 三种"没有对象"，理由各不同
        Check("自动: 关闭 → Skip 且理由是「关闭」（不许静默）",
              !SubscriptionAutoPolicy.Decide(0, t0.AddYears(1), t0, false, true).ShouldRun &&
              SubscriptionAutoPolicy.Decide(0, t0.AddYears(1), t0, false, true)
                  .Why == "自动更新=关闭");
        Check("自动: 没有生效订阅 → Skip（不许自己去拉「最近一份」）",
              !SubscriptionAutoPolicy.Decide(360, t0.AddHours(7), t0, false, false).ShouldRun &&
              SubscriptionAutoPolicy.Decide(360, t0.AddHours(7), t0, false, false)
                  .Why.Contains("没有生效订阅"));
        Check("自动: ★ 上次拉取时间读不到 → Skip，不拿 DateTime.Now 猜一个",
              !SubscriptionAutoPolicy.Decide(360, t0.AddHours(7), null, false, true).ShouldRun &&
              SubscriptionAutoPolicy.Decide(360, t0.AddHours(7), null, false, true)
                  .Why.Contains("不猜"));

        // ④ 到点判据：边界"正好到点"必须算到点（>=），差一分钟不算
        Check("自动: 没到点 → Skip 且把下次时间写进理由",
              !SubscriptionAutoPolicy.Decide(360, t0.AddMinutes(359), t0, false, true).ShouldRun &&
              SubscriptionAutoPolicy.Decide(360, t0.AddMinutes(359), t0, false, true)
                  .Why.Contains("还没到点"));
        Check("自动: 正好到点 → Run（边界不吞一次）",
              SubscriptionAutoPolicy.Decide(360, t0.AddHours(6), t0, false, true).ShouldRun);

        // ⑤ ★ 失败退避：小时档仍是 6×2^(n-1)、48h 封顶；成功一次（n=0）回到正常间隔
        Check("自动: 退避序列 6→12→24→48→48（封顶，不指数爆炸）",
              Shift(t0, 360, 1) == t0.AddHours(6 + 6) &&
              Shift(t0, 360, 2) == t0.AddHours(6 + 12) &&
              Shift(t0, 360, 3) == t0.AddHours(6 + 24) &&
              Shift(t0, 360, 4) == t0.AddHours(6 + 48) &&
              Shift(t0, 360, 9) == t0.AddHours(6 + 48));
        Check("自动: 失败 0 次就是正常间隔（退避不是常态）",
              Shift(t0, 360, 0) == t0.AddHours(6));
        Check("自动: ★ 退避期间「没到点」是真的没到点 —— 一次 403 不能变成 5 分钟一次的骚扰",
              !SubscriptionAutoPolicy.Decide(360, t0.AddHours(8), t0, false, true, 1).ShouldRun &&
              SubscriptionAutoPolicy.Decide(360, t0.AddHours(8), t0, false, true, 1)
                  .Why.Contains("退避中") &&
              Shift(t0, 360, 1) == t0.AddHours(12));

        // ★【1.0.156】15 分钟档必须"精确落在 15"：到点、退避基数都不能被别的档的常量带跑。
        Check("1.0.156 15 分钟档：到点时刻正好 +15 分钟（不是 +6 小时，也不是 +5 分钟）",
              SubscriptionAutoPolicy.DueAt(t0, 15, 0) == t0.AddMinutes(15) &&
              !SubscriptionAutoPolicy.Decide(15, t0.AddMinutes(14), t0, false, true).ShouldRun &&
              SubscriptionAutoPolicy.Decide(15, t0.AddMinutes(15), t0, false, true).ShouldRun);
        Check("1.0.156 15 分钟档的退避从 15 分钟起（不会一次失败就退到 6 小时后）",
              Shift(t0, 15, 1) == t0.AddMinutes(15 + 15) &&
              Shift(t0, 15, 2) == t0.AddMinutes(15 + 30) &&
              Shift(t0, 15, 3) == t0.AddMinutes(15 + 60) &&
              Shift(t0, 15, 10) == t0.AddMinutes(15 + 2880) &&
              Shift(t0, 360, 1) == t0.AddHours(12));   // 小时档不受影响

        // ⑥ 关闭时"下次"必须是 null，界面那行必须写「关闭」而不是空白
        Check("自动: 关闭 → NextDueAt=null（不是「现在」）",
              SubscriptionAutoPolicy.NextDueAt(t0, 0, 0) == null &&
              SubscriptionAutoPolicy.NextDueAt(t0, 0, 3) == null);
        Check("自动: 界面那行 —— 关闭写「关闭」、退避写清退避、正常写下次时间",
              SubscriptionAutoPolicy.StatusLine(0, null, 0) == "自动更新 关闭" &&
              SubscriptionAutoPolicy.StatusLine(360, t0.AddHours(6), 0).Contains("下次 10-25 16:00") &&
              SubscriptionAutoPolicy.StatusLine(360, t0.AddHours(12), 2).Contains("连续失败 2 次"),
              SubscriptionAutoPolicy.StatusLine(360, t0.AddHours(12), 2));
        Check("1.0.156 档位标签：15 分钟档写「每 15 分钟 / 15m」，小时档照旧",
              SubscriptionAutoPolicy.Label(15) == "每 15 分钟" &&
              SubscriptionAutoPolicy.ShortLabel(15) == "15m" &&
              SubscriptionAutoPolicy.Label(360) == "每 6 小时" &&
              SubscriptionAutoPolicy.ShortLabel(360) == "6h");
    }

    private static DateTime Shift(DateTime fetchedAt, int minutes, int failStreak) =>
        SubscriptionAutoPolicy.DueAt(fetchedAt, minutes, failStreak);

    // ── ★【1.0.122 · 通知点击的落点】────────────────────────────────────

    /// <summary>
    /// 状态通知的两条点击（正文 <c>nekovia://open</c>、按钮 <c>nekovia://disconnect?n=…</c>）
    /// 必须被认成"动作"，且<b>不许</b>把订阅导入截走。
    /// ★ 为什么这一组判据值得离线钉：装机上"点了通知没反应"和"点了通知导入被吞了"
    ///   是同一种症状，只有分流顺序本身能在没有设备的情况下钉死。
    /// </summary>
    private static void ToastActionShapes()
    {
        // ① 正文点击 = open，不带凭据
        var open = SubscriptionProtocol.TryParseAppAction("nekovia://open");
        Check("通知: nekovia://open 认成 open 动作（无凭据）",
              open != null && open.Value.Name == "open" && !open.Value.IsDisconnect && open.Value.Nonce == "",
              open?.ToString() ?? "null");

        // ② 按钮点击 = disconnect + ?n= 那串凭据
        var disc = SubscriptionProtocol.TryParseAppAction("nekovia://disconnect?n=a1b2c3d4e5f60718");
        Check("通知: nekovia://disconnect?n=… 认成 disconnect 且带出凭据",
              disc != null && disc.Value.IsDisconnect &&
              disc.Value.Nonce == "a1b2c3d4e5f60718",
              disc?.ToString() ?? "null");

        // ③ ★★ 分流顺序的代价：TryParse 认不了这两个 URI。
        //   前台若先跑 TryParse，点击会被记成"nekovia:// 里没有 url 参数"然后整条返回，
        //   窗口不会动 —— 这就是"点了没反应"的形状。这条判据钉的是顺序不能反。
        Check("通知: ★ TryParse 认不了动作 URI（所以动作必须排在它前面分流）",
              !SubscriptionProtocol.TryParse("nekovia://open").Ok &&
              !SubscriptionProtocol.TryParse("nekovia://disconnect?n=abc").Ok);

        // ④ 带 url / u 参数的是导入，不许被截走
        var imp = SubscriptionProtocol.TryParseAppAction(
            "nekovia://subscribe?url=https%3A%2F%2Fexample.com%2Fsub");
        Check("通知: 带 url 参数的 nekovia:// 不当动作（留给导入）",
              imp == null &&
              SubscriptionProtocol.TryParse(
                  "nekovia://subscribe?url=https%3A%2F%2Fexample.com%2Fsub").Ok);
        Check("通知: 带 u 参数的别名同样不当动作",
              SubscriptionProtocol.TryParseAppAction("nekovia://open?u=https%3A%2F%2Fa.com%2Fb") == null);

        // ⑤ 只认这两个词：别的动作词、别的 scheme 一律 null
        Check("通知: 认识之外的动作词一律 null（nekovia://fetch / settings / 空 host）",
              SubscriptionProtocol.TryParseAppAction("nekovia://fetch") == null &&
              SubscriptionProtocol.TryParseAppAction("nekovia://settings") == null &&
              SubscriptionProtocol.TryParseAppAction("nekovia://") == null);
        Check("通知: 不是 nekovia 的一律 null（含 clash:// 那一族与裸 URL）",
              SubscriptionProtocol.TryParseAppAction(
                  "clash://install-config?url=https%3A%2F%2Fexample.com%2Fsub") == null &&
              SubscriptionProtocol.TryParseAppAction("https://example.com/sub") == null &&
              SubscriptionProtocol.TryParseAppAction("file:///C:/windows/win.ini") == null);

        // ⑥ ★ 参数是不可信输入：null / 空串 / 垃圾一律 null 且永不抛
        bool threw = false;
        try
        {
            _ = SubscriptionProtocol.TryParseAppAction(null);
            _ = SubscriptionProtocol.TryParseAppAction("");
            _ = SubscriptionProtocol.TryParseAppAction("   ");
            _ = SubscriptionProtocol.TryParseAppAction("::::");
            _ = SubscriptionProtocol.TryParseAppAction("nekovia://disconnect?n=%E4%B8%AD");
            _ = SubscriptionProtocol.TryParseAppAction("nekovia://open#frag");
        }
        catch (Exception ex)
        {
            threw = true;
            Console.WriteLine("   异常: " + ex.GetType().Name + ": " + ex.Message);
        }
        Check("通知: ★ 畸形/恶意输入不抛异常（协议参数是不可信输入）", !threw);

        // ⑦ 动作词大小写不敏感（界面文案以后可能写成 Open），凭据大小写<b>敏感</b>
        Check("通知: 动作词认大小写不敏感，凭据串原样取出（比对在 StatusToast 侧）",
              SubscriptionProtocol.TryParseAppAction("NEKOVIA://Open") is { Name: "open" } &&
              SubscriptionProtocol.TryParseAppAction("nekovia://DISCONNECT?n=AbC") is
                  { IsDisconnect: true } a2 && a2.Nonce == "AbC");
    }

    /// <summary>
    /// ★【1.0.123 · 更新生效阶梯】"正文已经落盘，接下来怎么让它真的生效"这张分支表。
    ///
    /// 【为什么这张表必须在离线钉】它的两个失败方向都要拿用户的网络才看得见：
    ///   · 少动一次（会话活着而内核不认这份配置，只回一句"下次连接自动加载"）
    ///     ⇒ 用户的订阅永远停在旧的那份，而他以为自动更新在跑；
    ///   · 多动一次（核心明确拒收、或会话状态根本读不出，照样拆隧道重拨）
    ///     ⇒ 把一条还能用的隧道换成起不来的那条。
    ///   而"会话活着 + 内核不可达"这一格要装机复现，得先把隧道搞成半死 ——
    ///   那是不能拿用户网络试的形状。
    ///
    /// 【与 Verge 的对照】<c>reload_or_restart</c>（manager/config.rs:443-464）是同一张表的原型：
    ///   原地 reload 成功就到此为止；原地不成才 restart 内核。差别只在我们没有 Verge 那道
    ///   apply 前的 <c>CoreConfigValidator</c>，所以"被拒收"这一格我们不动隧道（细则 Docs/64 §二）。
    /// </summary>
    private static void ConfigApplyLadderShapes()
    {
        Stage[] stages = { Stage.Landed, Stage.Accepted, Stage.Refused, Stage.SilentAfterAccept };
        SessionPresence[] presences =
            { SessionPresence.NotAsked, SessionPresence.NoSession,
              SessionPresence.LiveSession, SessionPresence.Unreadable };

        // ① 原地成功是唯一"不看会话状态也算成"的一格，而且不许为它多读一次 profile 清单
        var okInPlace = ConfigApplyPolicy.Decide(Stage.Accepted, SessionPresence.NotAsked, false);
        Check("阶梯: Accepted ⇒ 不动隧道、算成功（会话状态压根没读）",
              okInPlace.Action == Act.None && okInPlace.Ok &&
              okInPlace.Why.Contains("原地生效", StringComparison.Ordinal), okInPlace.Why);
        Check("阶梯: Accepted 时 presence/切订阅中都改不了结论（成功路不被后续判据翻案）",
              stages.Length > 0 && presences.All(pr =>
                  new[] { false, true }.All(sw =>
                  {
                      var d = ConfigApplyPolicy.Decide(Stage.Accepted, pr, sw);
                      return d.Action == Act.None && d.Ok;
                  })));

        // ② ★ 被拒收 = 这份配置 mihomo 不要。重拨只会把还能用的隧道换成起不来的那条 ⇒ 永不动
        Check("阶梯: Refused ⇒ 任何会话状态都不重拨，且判失败",
              presences.All(pr =>
              {
                  var d = ConfigApplyPolicy.Decide(Stage.Refused, pr, false);
                  return d.Action == Act.None && !d.Ok;
              }) && presences.All(pr =>
                  ConfigApplyPolicy.Decide(Stage.Refused, pr, true).Action == Act.None));
        Check("阶梯: Refused 的回话带出「不自动重拨」的出口（不许只留一句失败）",
              ConfigApplyPolicy.Decide(Stage.Refused, SessionPresence.LiveSession, false)
                  .Why.Contains("不自动重拨", StringComparison.Ordinal));

        // ③ ★★ 核心那一格：会话活着 + 内核不认这份配置 ⇒ "下次连接自动加载"是谎，必须自己补一次重拨
        var liveLand = ConfigApplyPolicy.Decide(Stage.Landed, SessionPresence.LiveSession, false);
        Check("阶梯: ★ 内核不可达但会话活着 ⇒ 自动重拨一次（对齐 reload_or_restart 的 restart 一支）",
              liveLand.Action == Act.ReconnectOnce, liveLand.Why);
        var liveSilent = ConfigApplyPolicy.Decide(Stage.SilentAfterAccept,
            SessionPresence.LiveSession, false);
        Check("阶梯: ★ 重载被接受后核心失联、会话仍记着 ⇒ 同样重拨一次",
              liveSilent.Action == Act.ReconnectOnce, liveSilent.Why);

        // ④ 台上没会话 ⇒ 只保证文件就位，绝不能凭空拨出一条隧道（"空壳不拨号"是已验收口径）
        var noLand = ConfigApplyPolicy.Decide(Stage.Landed, SessionPresence.NoSession, false);
        Check("阶梯: 内核不可达且无会话 ⇒ 不动手、算成功（下次连接自然加载）",
              noLand.Action == Act.None && noLand.Ok &&
              noLand.Why.Contains("不凭空拨号", StringComparison.Ordinal), noLand.Why);
        Check("阶梯: 核心失联但无会话 ⇒ 同样不拨（会话自己没了，不属于本阶梯的动作）",
              ConfigApplyPolicy.Decide(Stage.SilentAfterAccept,
                  SessionPresence.NoSession, false) is (var a, true, _) && a == Act.None);

        // ⑤ ★ 读数坏掉 ⇒ "有没有会话"不可知。Docs/51 §七.4 实测过"判据逐字成立而平台回
        //   AlreadyConnected"，所以这一格绝不能当"没会话"，更不能当"有会话"去拨
        var unLand = ConfigApplyPolicy.Decide(Stage.Landed, SessionPresence.Unreadable, false);
        Check("阶梯: ★ 会话状态读不出 ⇒ 绝不动隧道，且如实报「未能确认已应用」（不写成成功）",
              unLand.Action == Act.None && !unLand.Ok &&
              unLand.Why.Contains("未能确认已应用", StringComparison.Ordinal), unLand.Why);
        Check("阶梯: 读不出 + 核心失联 同样不拨不报成功",
              ConfigApplyPolicy.Decide(Stage.SilentAfterAccept,
                  SessionPresence.Unreadable, false) is (var a2, false, _));

        // ⑥ 调用方漏读状态（NotAsked）⇒ 保守到"不动 + 未确认"，不许拿没读的状态去拨号
        Check("阶梯: presence=NotAsked 落在要动隧道的支上 ⇒ 按不可知处理（漏读不等于可以拨）",
              ConfigApplyPolicy.Decide(Stage.Landed, SessionPresence.NotAsked, false)
                  .Action == Act.None &&
              ConfigApplyPolicy.Decide(Stage.SilentAfterAccept,
                  SessionPresence.NotAsked, false).Action == Act.None);

        // ⑦ 切订阅正在进行 ⇒ 三段式自己会重拨，本阶梯绝不另开一次（两条流程叠着拨就是重拨环的苗子）
        var switching = ConfigApplyPolicy.Decide(Stage.Landed, SessionPresence.LiveSession, true);
        Check("阶梯: ★ 切订阅进行中 ⇒ 不另开重拨，交给那一次的「先断开→后修改→再重连」",
              switching.Action == Act.None && switching.Ok &&
              switching.Why.Contains("切订阅", StringComparison.Ordinal), switching.Why);
        Check("阶梯: 切订阅进行中 + 核心失联 ⇒ 同样交给那一次（不拨第二次）",
              ConfigApplyPolicy.Decide(Stage.SilentAfterAccept,
                  SessionPresence.LiveSession, true).Action == Act.None);

        // ⑧ ★★ 穷举闸门：整张表里<b>只有</b>两格会动隧道 ——
        //   (Landed | SilentAfterAccept) × LiveSession × 非切订阅中。多一格就是回归。
        var dialCells = (from st in stages
                         from pr in presences
                         from sw in new[] { false, true }
                         where ConfigApplyPolicy.Decide(st, pr, sw).Action == Act.ReconnectOnce
                         select $"{st}/{pr}/{sw}").ToList();
        Check("阶梯: ★★★ 全表只有 2 格产出「自动重拨」（多一格或少一格都是判据漂了）",
              dialCells.Count == 2 &&
              dialCells.Contains("Landed/LiveSession/False") &&
              dialCells.Contains("SilentAfterAccept/LiveSession/False"),
              string.Join("、", dialCells));

        // ⑨ 每条结论都带人话理由（Skip 不许静默，口径同 SubscriptionAutoPolicy）；
        //   且回话里不许漏 HTML 标签进界面（1.0.120 那次 <b> 直接印在按钮上的同族坑）
        int whyBad = 0;
        foreach (Stage st in stages)
            foreach (SessionPresence pr in presences)
                foreach (bool sw in new[] { false, true })
                {
                    var d = ConfigApplyPolicy.Decide(st, pr, sw);
                    if (d.Why.Length == 0 || d.Why.IndexOf('<') >= 0 || d.Why.IndexOf('>') >= 0)
                        whyBad++;
                }
        Check("阶梯: 每一格都给出非空理由，且理由里没有标签/尖括号（界面文案契约）",
              whyBad == 0, "不合格的格数=" + whyBad);
    }

    /// <summary>
    /// ★【1.0.125 · 读数诚实性】<c>KernelView.IsNoAnswer</c> 的分档：
    ///   "这一轮没答"（超时/取消）与"问到并被拒绝"必须是两档，界面据此措辞。
    ///   【为什么这两档必须分开】回环端口<b>关着</b>是瞬时 <c>HttpRequestException</c>，
    ///   那一句支持"内核未运行"；端口<b>开着而对面不回话</b>（内核正在启动、或正随隧道
    ///   收尾）是 10 秒超时 ⇒ <c>TaskCanceledException</c>，那一句什么都不能支持。
    ///   合成异常就够 —— 这条判据只认异常类型，不打网络。
    /// </summary>
    private static void KernelAnswerShapes()
    {
        Check("内核分档: HttpClient 超时（TaskCanceledException）= 这一轮没答",
              KernelView.IsNoAnswer(new System.Threading.Tasks.TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 10 seconds elapsing")));

        // .NET 5+ 的真实形状：外层 TaskCanceledException，内层才是 TimeoutException。
        // UI 只看外层类型，所以这条必须和上一条同档（分档判据漏掉内层形状就是谎报）。
        Check("内核分档: 内层 TimeoutException 的那个形状同档（.NET 超时原话）",
              KernelView.IsNoAnswer(new System.Threading.Tasks.TaskCanceledException("canceled", new TimeoutException("the operation timed out"))));

        Check("内核分档: 裸 TimeoutException 同档",
              KernelView.IsNoAnswer(new TimeoutException("the operation timed out")));

        Check("内核分档: 我们自己取消的（OperationCanceledException）也算没答，不算内核没跑",
              KernelView.IsNoAnswer(new OperationCanceledException("poll stopped")));

        Check("内核分档: 端口关着被拒绝（HttpRequestException）= 问到并确认不可达，不许归进\"没答\"",
              !KernelView.IsNoAnswer(new System.Net.Http.HttpRequestException(
                  "No connection could be made because the target machine actively refused it. (127.0.0.1:9090)")));

        Check("内核分档: 内核答了但原文不是 JSON = 另一回事，不许冒充超时那一档",
              !KernelView.IsNoAnswer(new System.Text.Json.JsonException("invalid JSON")));

        // 默认档必须是"没答=否"：配置视图那条回路径如果默认成 true，
        // 每个"端口关着"的正常空态都会改口说"本轮没问到"，判据就反过来骗人了。
        Check("内核分档: Failed 快照的超时位默认 false（默认档不许自称超时）",
              !KernelView.Snapshot.Failed("x").QueryTimedOut);
    }

    // ── ⑲ 1.0.136 · MTU / maxFrame 的单一来源与区间回落 ────────────────────

    /// <summary>
    /// ★【1.0.136】<c>VpnPluginConfig.ParseFrameSizes</c> 是唯一决定 mtu/maxFrame 的地方：
    ///   缺省、读不出、为 0、越界、两格配反五种形态都在那里折一次，并且越界的必须出声。
    ///   判据分四组：① 缺省与往返不许多嘴；② 两条被修掉的洞（uint 下溢、mtu &lt; 1280 打死 v6）；
    ///   ③ 不变式对任意畸形输入都成立；④ 内核种子块与 profile 用同一个数（1400 只剩一处）。
    /// </summary>
    private static void MtuShapes136()
    {
        // ── ① 缺省与往返 ─────────────────────────────────────────────────
        var roundTrip = VpnPluginConfig.Parse(new VpnPluginConfig().ToXml());
        Check("1.0.136 profile 往返: 前台 ToXml → 插件 Parse = 1400/1500，且一个字节都没夹（不出声）",
              roundTrip.Mtu == 1400 && roundTrip.MaxFrame == 1500 &&
              roundTrip.FrameSizeNote.Length == 0,
              $"{roundTrip.Mtu}/{roundTrip.MaxFrame} note=[{roundTrip.FrameSizeNote}]");

        var bare = VpnPluginConfig.Parse("<clash><clientIpV4>10.7.0.2</clientIpV4></clash>");
        Check("1.0.136 没写 mtu/maxFrame 是\"用缺省\"，不是异常 ⇒ 不许占出声通道",
              bare.Mtu == VpnPluginConfig.DefaultMtu &&
              bare.MaxFrame == VpnPluginConfig.DefaultMaxFrame &&
              bare.FrameSizeNote.Length == 0, $"[{bare.FrameSizeNote}]");

        Check("1.0.136 缺省对 = 官方上限对，且 mtu &lt; maxFrame（官方 Remarks 逐字）",
              VpnPluginConfig.DefaultMtu == VpnPluginConfig.MtuHardLimit &&
              VpnPluginConfig.DefaultMaxFrame == VpnPluginConfig.MaxFrameHardLimit &&
              VpnPluginConfig.DefaultMtu < VpnPluginConfig.DefaultMaxFrame,
              $"{VpnPluginConfig.DefaultMtu}/{VpnPluginConfig.DefaultMaxFrame}");

        // ── ② 两条被修掉的洞 ─────────────────────────────────────────────
        var zeroFrame = VpnPluginConfig.Parse("<clash><maxFrame>0</maxFrame></clash>");
        Check("1.0.136 ★ &lt;maxFrame&gt;0&lt;/maxFrame&gt; 不再把 mtu 算成 uint 下溢（旧兜底 MaxFrame-1）",
              zeroFrame.Mtu == VpnPluginConfig.MtuHardLimit &&
              zeroFrame.MaxFrame == VpnPluginConfig.DefaultMaxFrame &&
              zeroFrame.Mtu < zeroFrame.MaxFrame,
              $"{zeroFrame.Mtu}/{zeroFrame.MaxFrame} note=[{zeroFrame.FrameSizeNote}]");
        Check("1.0.136 &lt;maxFrame&gt;0&lt;/maxFrame&gt; 这一格要出声（静默回落就是 1.0.132 那条债）",
              zeroFrame.FrameSizeNote.Contains("maxFrame"), $"[{zeroFrame.FrameSizeNote}]");

        var smallMtu = VpnPluginConfig.Parse("<clash><mtu>100</mtu></clash>");
        Check("1.0.136 ★ mtu 低于 IPv6 最小链路 MTU 时夹到 1280，不放它打死整个 v6 数据面" +
              "（gvisor calculateNetworkMTU: linkMTU<1280 ⇒ ErrInvalidEndpointState）",
              smallMtu.Mtu == VpnPluginConfig.Ipv6MinimumLinkMtu &&
              smallMtu.MaxFrame > smallMtu.Mtu,
              $"{smallMtu.Mtu}/{smallMtu.MaxFrame} note=[{smallMtu.FrameSizeNote}]");
        Check("1.0.136 夹到 1280 也要出声，说清是从多少夹过来的",
              smallMtu.FrameSizeNote.Contains("100") && smallMtu.FrameSizeNote.Contains("1280"),
              $"[{smallMtu.FrameSizeNote}]");

        var bigMtu = VpnPluginConfig.Parse("<clash><mtu>9000</mtu></clash>");
        Check("1.0.136 mtu=9000 夹回官方上限 1400（平台明文 at most 1400），并保住 mtu&lt;maxFrame",
              bigMtu.Mtu == VpnPluginConfig.MtuHardLimit && bigMtu.MaxFrame == 1500 &&
              bigMtu.FrameSizeNote.Contains("9000"),
              $"{bigMtu.Mtu}/{bigMtu.MaxFrame} note=[{bigMtu.FrameSizeNote}]");

        var garbage = VpnPluginConfig.Parse("<clash><mtu>1400x</mtu><maxFrame>-1</maxFrame></clash>");
        Check("1.0.136 读不出（带单位/负号）⇒ 两格各回缺省，且两格都在出声里点名",
              garbage.Mtu == 1400 && garbage.MaxFrame == 1500 &&
              garbage.FrameSizeNote.Contains("mtu") && garbage.FrameSizeNote.Contains("maxFrame"),
              $"[{garbage.FrameSizeNote}]");

        // ── ③ 不变式：任意畸形输入都折不出非法值 ─────────────────────────
        string[] nasty = new[] { "", "0", "1", "1279", "1280", "1400", "1401", "1499", "1500",
                                 "9000", "4294967295", "-1", " 1400 ", "1e3", "abc" };
        var badShape = new List<string>();
        foreach (string a in nasty)
            foreach (string b in nasty)
            {
                // 空串 = 元素没值，Parse 的 Element() 把它当"没写"；其余都算显式输入。
                VpnPluginConfig c = VpnPluginConfig.Parse(
                    $"<clash><mtu>{a}</mtu><maxFrame>{b}</maxFrame></clash>");
                bool legal = c.Mtu >= VpnPluginConfig.Ipv6MinimumLinkMtu &&
                             c.Mtu <= VpnPluginConfig.MtuHardLimit &&
                             c.MaxFrame > c.Mtu &&
                             c.MaxFrame <= VpnPluginConfig.MaxFrameHardLimit;
                if (!legal) badShape.Add($"mtu=[{a}] maxFrame=[{b}] → {c.Mtu}/{c.MaxFrame}");
            }
        Check($"1.0.136 ★ 不变式：{nasty.Length * nasty.Length} 组畸形 mtu/maxFrame 组合，" +
              "折出来恒在 [1280,1400] 且 maxFrame ∈ (mtu,1500]",
              badShape.Count == 0, string.Join(" | ", badShape.Take(6)));

        var crossed = VpnPluginConfig.Parse("<clash><mtu>1400</mtu><maxFrame>1300</maxFrame></clash>");
        Check("1.0.136 两格配反（maxFrame &lt; mtu）由 maxFrame 的下界排除，不再靠末尾减法",
              crossed.Mtu == 1400 && crossed.MaxFrame == 1401 &&
              crossed.FrameSizeNote.Contains("maxFrame"),
              $"{crossed.Mtu}/{crossed.MaxFrame} note=[{crossed.FrameSizeNote}]");

        // ── ④ 1400 只剩一处：内核种子块跟着常量走 ─────────────────────────
        string noTun = KernelConfig.Transform("mode: rule\nproxies:\n  - name: a\n", null, null,
                                              0, "fdfe:dcba:9876::/64", out _, out _);
        string? mtuRow = noTun.Split('\n').FirstOrDefault(l => l.Trim().StartsWith("mtu:"));
        Check("1.0.136 ★ 种子 tun 块的 mtu 行 = VpnPluginConfig.DefaultMtu（不是第二份字面量）",
              mtuRow == "    mtu: " + VpnPluginConfig.DefaultMtu.ToString(
                  System.Globalization.CultureInfo.InvariantCulture),
              $"实际行=[{mtuRow ?? "<无>"}]");
        Check("1.0.136 种子块的 mtu 与 profile 的缺省 mtu 同一个数（接口 MTU 与内核 MTU 不许分叉）",
              mtuRow != null && VpnPluginConfig.Parse(new VpnPluginConfig().ToXml()).Mtu == 1400 &&
              mtuRow.Contains("1400"), $"[{mtuRow}]");
        Check("1.0.136 种子块跑第二遍逐字相同（幂等：热重载不会多出第二个 mtu 行）",
              KernelConfig.Transform(noTun, null, null, 0, "fdfe:dcba:9876::/64", out _, out _) == noTun,
              $"[{mtuRow}]");

        // ★ 这一条是本批的"三处已归一"证据：订阅自带 tun: 块而没有 mtu 行时，我们不补
        //   （生效值走 clash_bridge_start 的入参，YAML 那格只是文本）—— 记下这个边界，
        //   免得以后有人以为"块写法也该被权威表管"。
        string tunNoMtu = KernelConfig.Transform("mode: rule\ntun:\n    enable: true\n    stack: system\n",
                                                  null, null, 0, "", out _, out _);
        Check("1.0.136 订阅已有的 tun 块不会被补 mtu 行（种子块才有这一格；边界是刻意的）",
              !tunNoMtu.Contains("mtu:"), tunNoMtu.Replace("\n", "\\n"));
    }

    // ── ★【1.0.138 · Docs/76 补用批】────────────────────────────────────

    /// <summary>从可执行目录向上找仓内文件（<c>dotnet run</c> 的 cwd 不能假定是仓根）。</summary>
    private static string? ReadRepoFile(string relative)
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            string p = System.IO.Path.Combine(dir.FullName, relative);
            if (System.IO.File.Exists(p))
                return System.IO.File.ReadAllText(p);
        }
        return null;
    }

    /// <summary>
    /// 剥掉 XML 注释后的清单原文（读不到 ⇒ 空串，调用方按"读不到"报 detail）。
    /// 【为什么判清单形状必须先过这里】<c>Package.appxmanifest</c> 的注释里存着臂 C 的整块历史
    /// 原文，里面就写着第二个 &lt;Application Id="VpnHost"&gt; 和 AppListEntry="none" ——
    /// 按原文 <c>Contains</c> 判"有没有隐藏入口"会假绿（Docs/47 §九 记过这条误读陷阱）。
    /// </summary>
    private static string StripXmlComments(string? xml)
        => System.Text.RegularExpressions.Regex.Replace(
               xml ?? string.Empty, "<!--.*?-->", " ",
               System.Text.RegularExpressions.RegexOptions.Singleline);

    /// <summary>非重叠出现次数（清单里数 &lt;Application&gt; 入口用）。</summary>
    private static int CountOccurrences(string haystack, string needle)
    {
        int n = 0, at = 0;
        while ((at = haystack.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
        {
            n++;
            at += needle.Length;
        }
        return n;
    }

    private static void PlatformGapShapes138()
    {
        const string selfPfn = "Nekovia_qv6l5m2krxkp0";

        // ── ① filterApps 的条目判据（VpnFilterSpec.ParseApps）───────────────
        //   ★ 这一份语法被两处共用：VpnTrafficFilter 的 app 条目与
        //   VpnPlugInProfile.AppTriggers（VpnProfileSetup 的预配写入）。
        var d0 = new List<string>();
        var apps = VpnFilterSpec.ParseApps(
            @"path:C:\Games\a b.exe, pfn:Microsoft.WindowsCalculator_8wekyb3d8bbwe, fqbn:C:\x\y.exe",
            selfPfn, d0);
        Check("1.0.138 filterApps: 路径自带冒号不被切两半（path 的 value = 冒号之后全部）",
              apps.Count == 3 && apps[0].Kind == "path" && apps[0].Value == @"C:\Games\a b.exe" &&
              apps[1].Kind == "pfn" && apps[2].Kind == "fqbn" && d0.Count == 0,
              string.Join(" | ", apps) + " dropped=" + string.Join("/", d0));

        var d1 = new List<string>();
        var selfForce = VpnFilterSpec.ParseApps("pfn:" + selfPfn.ToUpperInvariant() + ":force", selfPfn, d1);
        Check("1.0.138 ★ 本包 force 降级 split 并出声（进程内自环 run 13/15/16/17；PFN 大小写不敏感）",
              selfForce.Count == 1 && !selfForce[0].ForceTunnel && d1.Count == 1 && d1[0].Contains("本包"),
              "drop=" + string.Join("/", d1));

        var d2 = new List<string>();
        var otherForce = VpnFilterSpec.ParseApps("pfn:Other.App_abc:force", selfPfn, d2);
        Check("1.0.138 别的包 force 保留（ForceAllTrafficOverVpn 只在别人身上是分流而不是自环）",
              otherForce.Count == 1 && otherForce[0].ForceTunnel && d2.Count == 0,
              "drop=" + string.Join("/", d2));

        var d3 = new List<string>();
        var badApps = VpnFilterSpec.ParseApps("name:x, pfn:, :y, pfn:ok.app", selfPfn, d3);
        Check("1.0.138 半认出的条目整条丢弃并记原因（kind 不认 / 值空 / 缺前缀）",
              badApps.Count == 1 && badApps[0].Value == "ok.app" && d3.Count == 3,
              "kept=" + badApps.Count + " drop=" + string.Join("/", d3));

        var d4 = new List<string>();
        var multiline = VpnFilterSpec.ParseApps("pfn:a.b\n\npath:D:\\e f\\g.exe\n", selfPfn, d4);
        Check("1.0.138 换行也当分隔符（手改 settings.txt 竖着写更常见）",
              multiline.Count == 2 && multiline[1].Value == @"D:\e f\g.exe" && d4.Count == 0,
              "kept=" + multiline.Count);

        // ── ② 六位与协议的文本判据（VpnFilterSpec.Parse）───────────────────
        var r = VpnFilterSpec.Parse(new VpnFilterSpec.Input(
            Apps: "", Protocol: "TCP",
            RemoteAddresses: "10.0.0.1, 2001:db8::1, 1.2.3.4/33",
            RemotePorts: "443, 80-8080, 443-80, 70000",
            LocalAddresses: "192.168.1.0/24", LocalPorts: "53",
            AppClaims: " S-1-1-0 ; ;S-1-16-12288 ", SelfPackageFamilyName: selfPfn));
        Check("1.0.138 协议名大小写归一（TCP → tcp；平台枚举的映射在 VpnAppIds）",
              r.Protocols.SequenceEqual(new[] { "tcp" }), string.Join(",", r.Protocols));
        Check("1.0.138 裸地址按族补全长前缀（v4→/32、v6→/128），越界前缀整条丢弃",
              r.RemoteAddresses.SequenceEqual(new[] { "10.0.0.1/32", "2001:db8::1/128" }),
              string.Join(",", r.RemoteAddresses));
        Check("1.0.138 端口：越界与倒序区间整条丢弃、合法区间原样（1 越界地址 + 2 端口 = 3 条出声）",
              r.RemotePorts.SequenceEqual(new[] { "443", "80-8080" }) && r.Dropped.Count == 3,
              string.Join(",", r.RemotePorts) + " dropped=" + string.Join("/", r.Dropped));
        Check("1.0.138 claims 按 ; 切、空项丢（SDDL 里的逗号不能被当分隔符）",
              r.AppClaims.SequenceEqual(new[] { "S-1-1-0", "S-1-16-12288" }),
              string.Join("|", r.AppClaims));

        var badProto = VpnFilterSpec.Parse(new VpnFilterSpec.Input(
            Apps: "", Protocol: "sctp", RemoteAddresses: "", RemotePorts: "",
            LocalAddresses: "", LocalPorts: "", AppClaims: "", SelfPackageFamilyName: selfPfn));
        Check("1.0.138 不认识的协议整项丢弃并出声（不猜成 udp；全不认才回落 none）",
              badProto.Protocols.SequenceEqual(new[] { "none" }) && badProto.Dropped.Count == 1,
              string.Join(",", badProto.Protocols) + " dropped=" + string.Join("/", badProto.Dropped));
        string desc = badProto.Describe();
        Check("1.0.138 判据行：空清单显式印 (空)、丢弃数同批出现、单行不刷长文本",
              desc.Contains("apps=[(空)]") && desc.Contains("remAddr=[(空)]") &&
              desc.Contains("丢弃=1") && desc.IndexOf('\n') < 0, desc);

        // ── ②''【1.0.139 · Docs/80 §2.10】协议是<b>列表</b>，且摊平成"一条 filter 一行"───
        //   平台一条 filter 只能挂一个 VpnIPProtocol、官方枚举无 Any 档 ⇒ "tcp,udp" 必须两条。
        var twoProto = VpnFilterSpec.Parse(new VpnFilterSpec.Input(
            Apps: @"path:C:\Windows\System32\curl.exe:split, pfn:Other.App_abc:force",
            Protocol: "TCP, udp ,tcp", RemoteAddresses: "223.5.5.5/32", RemotePorts: "443-443",
            LocalAddresses: "", LocalPorts: "", AppClaims: "", SelfPackageFamilyName: selfPfn));
        Check("1.0.139 协议列表：大小写归一 + 按首次出现顺序去重（tcp,udp 不是 udp,tcp）",
              twoProto.Protocols.SequenceEqual(new[] { "tcp", "udp" }),
              string.Join(",", twoProto.Protocols));
        Check("1.0.139 ★ 摊平条数 = 本包 1 条 + 名单应用数 × 协议数（2×2 ⇒ 共 5）",
              twoProto.Filters.Count == 5 && twoProto.Describe().Contains("plan=5"),
              "plan=" + twoProto.Filters.Count + " " + twoProto.Describe());
        Check("1.0.139 ★ 本包那条永远在最前、只有一条、协议 none 且 Unrestricted（不被目的地收窄）",
              twoProto.Filters[0].Unrestricted && twoProto.Filters[0].Protocol == "none" &&
              twoProto.Filters[0].Target.Kind == "pfn" &&
              twoProto.Filters[0].Target.Value == selfPfn &&
              !twoProto.Filters[0].Target.ForceTunnel &&
              twoProto.Filters.Skip(1).All(x => !x.Unrestricted),
              string.Join(" | ", twoProto.Filters));
        Check("1.0.139 名单里每个应用各摊到两个协议，且 :force/:split 逐条保留在应用上",
              twoProto.Filters[1].Target.Value == @"C:\Windows\System32\curl.exe" &&
              !twoProto.Filters[1].Target.ForceTunnel && twoProto.Filters[1].Protocol == "tcp" &&
              twoProto.Filters[2].Protocol == "udp" &&
              twoProto.Filters[3].Target.ForceTunnel && twoProto.Filters[3].Target.Value == "Other.App_abc" &&
              twoProto.Filters[3].Protocol == "tcp" && twoProto.Filters[4].Protocol == "udp",
              string.Join(" | ", twoProto.Filters));
        Check("1.0.139 判据行 proto= 是列表形状（快照读得出这一轮到底摊了哪几个协议）",
              twoProto.Describe().Contains("proto=[tcp,udp]"), twoProto.Describe());

        var noneWithReal = VpnFilterSpec.Parse(new VpnFilterSpec.Input(
            Apps: "pfn:a.b", Protocol: "none,tcp", RemoteAddresses: "", RemotePorts: "",
            LocalAddresses: "", LocalPorts: "", AppClaims: "", SelfPackageFamilyName: selfPfn));
        Check("1.0.139 none 与显式协议同时出现 ⇒ 丢 none 并出声（None=0 不是\"不限\"）",
              noneWithReal.Protocols.SequenceEqual(new[] { "tcp" }) &&
              noneWithReal.Dropped.Count == 1 &&
              noneWithReal.Dropped[0].Contains("永不匹配"),
              string.Join(",", noneWithReal.Protocols) + " dropped=" + string.Join("/", noneWithReal.Dropped));

        var onlyNone = VpnFilterSpec.Parse(new VpnFilterSpec.Input(
            Apps: "pfn:a.b, pfn:c.d", Protocol: "none", RemoteAddresses: "", RemotePorts: "",
            LocalAddresses: "", LocalPorts: "", AppClaims: "", SelfPackageFamilyName: selfPfn));
        Check("1.0.139 ★ 协议只剩 none 而名单非空 ⇒ 出声（提示=，不是丢弃=）：这一组大概一条都不命中",
              onlyNone.Notices.Count == 1 && onlyNone.Notices[0].Contains("2 条 filter") &&
              onlyNone.Dropped.Count == 0 && onlyNone.Describe().Contains("提示=1"),
              "notices=" + string.Join("/", onlyNone.Notices) + " " + onlyNone.Describe());

        var noApps = VpnFilterSpec.Parse(new VpnFilterSpec.Input(
            Apps: "", Protocol: "", RemoteAddresses: "", RemotePorts: "",
            LocalAddresses: "", LocalPorts: "", AppClaims: "", SelfPackageFamilyName: selfPfn));
        Check("1.0.139 空值回落 none 但不误报（名单空 ⇒ 没有\"可能永不命中\"可念）；本包那条仍在",
              noApps.Protocols.SequenceEqual(new[] { "none" }) &&
              noApps.Notices.Count == 0 && noApps.Dropped.Count == 0 &&
              noApps.Filters.Count == 1 && noApps.Filters[0].Unrestricted,
              "n=" + noApps.Filters.Count + " dropped=" + string.Join("/", noApps.Dropped) +
              " notices=" + string.Join("/", noApps.Notices));

        //   缺省表与解析<b>必须同一条</b>：这一格分叉过一次就是 1.0.132 抬 ipv6 那次的形状
        //   （缺省写"tcp,udp"，解析读成一条 ⇒ 以为覆盖两族，实则只摊了 tcp）。
        var defProto = VpnFilterSpec.Parse(new VpnFilterSpec.Input(
            Apps: "pfn:a.b", Protocol: LocalSettings.DefaultFilterProtocol, RemoteAddresses: "",
            RemotePorts: "", LocalAddresses: "", LocalPorts: "", AppClaims: "",
            SelfPackageFamilyName: selfPfn));
        Check("1.0.139 ★ DefaultFilterProtocol 缺省串被解析成两条协议、摊成 3 条 filter" +
              "（缺省表与判据同源；旧缺省 none 会让名单里的 filter 一条都不命中）",
              defProto.Protocols.SequenceEqual(new[] { "tcp", "udp" }) &&
              defProto.Filters.Count == 3 && defProto.Notices.Count == 0,
              string.Join(",", defProto.Protocols) + " plan=" + defProto.Filters.Count +
              " notices=" + string.Join("/", defProto.Notices));

        // ── ②' 臂 → 两个布尔（VpnFilterSpec.Allowances，1.0.138.4 新增 3 号臂）────
        //   0 = 不构造 assignment；1 = 全 false（19-1）；2 = 只抬 Outbound（19-2）；
        //   3 = 两个都抬（本次取证臂）。负值/越界按 0 处理（调用方在 min 处已夹过）。
        var a0 = VpnFilterSpec.Allowances(0);
        var a1 = VpnFilterSpec.Allowances(1);
        var a2 = VpnFilterSpec.Allowances(2);
        var a3 = VpnFilterSpec.Allowances(3);
        Check("1.0.138.4 臂→布尔映射：1=全 false、2=只 out、3=两个都抬（3 号臂是新增取证臂）",
              !a0.AllowInbound && !a0.AllowOutbound &&
              !a1.AllowInbound && !a1.AllowOutbound &&
              !a2.AllowInbound && a2.AllowOutbound &&
              a3.AllowInbound && a3.AllowOutbound,
              $"0=({a0.AllowInbound},{a0.AllowOutbound}) 1=({a1.AllowInbound},{a1.AllowOutbound}) " +
              $"2=({a2.AllowInbound},{a2.AllowOutbound}) 3=({a3.AllowInbound},{a3.AllowOutbound})");
        Check("1.0.138.4 负臂/越界臂不产生第三种形状（单调，不会凭空抬 Inbound）",
              !VpnFilterSpec.Allowances(-1).AllowInbound &&
              VpnFilterSpec.Allowances(9).AllowInbound &&
              VpnFilterSpec.Allowances(9).AllowOutbound);

        // ── ③ 平台局域网豁免位与四个桶分家（RouteInclusion）────────────────
        var inc = new RouteInclusion.Input(
            ProfileIncludes: new[] { "0.0.0.0/0" },
            NarrowIncludes: Array.Empty<string>(),
            UseNarrowIncludes: false,
            Ipv6Arm: 0,
            Ipv6Pool: "",
            ProfileExcludes: new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16",
                                     "169.254.0.0/16", "8.8.8.0/24" },
            NodeExcludes: Array.Empty<string>(),
            ApplyNodeExcludes: false,
            ExcludeLocalSubnets: 1);
        var onPlan = RouteInclusion.Build(inc);
        var offPlan = RouteInclusion.Build(inc with { ExcludeLocalSubnets = 0 });
        Check("1.0.138 ★ 平台位=1 时四个桶逐字不变（平台位是布尔，不替换我们的排除列表）",
              onPlan.Ipv4Excludes.Count == 5 && offPlan.Ipv4Excludes.Count == 5 &&
              onPlan.Ipv4Excludes.SequenceEqual(offPlan.Ipv4Excludes),
              string.Join(",", onPlan.Ipv4Excludes));
        Check("1.0.138 ★ 只数\"局域网形状\"的 v4 排除段（RFC1918 三段 + 169.254/16；8.8.8.0/24 不算）",
              onPlan.PlatformLocalSubnetExempt && onPlan.LocalSubnetShaped == 4,
              "shaped=" + onPlan.LocalSubnetShaped);
        Check("1.0.138 关=逐字旧行为：不设位、不算数、判据行不长出这一段",
              !offPlan.PlatformLocalSubnetExempt && offPlan.LocalSubnetShaped == 0 &&
              !offPlan.Describe().Contains("平台局域网豁免") &&
              onPlan.Describe().Contains("平台局域网豁免=1 局域网形状v4段=4"),
              onPlan.Describe());

        // ── ④ 接口标识的 8 字节闸门（InterfaceIdSpec）──────────────────────
        bool okDashed = InterfaceIdSpec.TryParse("fe80:0000:0000:0001", out byte[] idA);
        bool okPlain = InterfaceIdSpec.TryParse("FE80000000000001", out byte[] idB);
        Check("1.0.138 接口标识两种写法解出同一组字节（长度恰好 8）",
              okDashed && okPlain && idA.Length == 8 && idA.SequenceEqual(idB),
              InterfaceIdSpec.Format(idA) + " / " + InterfaceIdSpec.Format(idB));
        Check("1.0.138 接口标识回显统一成 xxxx:xxxx:xxxx:xxxx（小写，判据行与日志共用）",
              InterfaceIdSpec.Format(idA) == "fe80:0000:0000:0001", InterfaceIdSpec.Format(idA));
        string[] badIds =
        {
            "", " ", "fe80", "fe80:0000:0000:000", "fe80:0000:0000:00001",
            "fe8000000000000", "fe800000000000011", "gggg:0000:0000:0001",
            "fe80-0000-0000-0001", "1:2", "fe80:0000:0000:0001:",
        };
        var accepted = badIds.Where(x => InterfaceIdSpec.TryParse(x, out _)).ToList();
        Check("1.0.138 非法接口标识一律拒绝（不猜、不截断 —— 静默错位的方向是地址对不上）",
              accepted.Count == 0, string.Join("|", accepted));
        Check("1.0.138 缺省空串 = 不设这一格（null 是合规的老行为）",
              LocalSettings.DefaultTunnelInterfaceId.Length == 0 &&
              !InterfaceIdSpec.TryParse(LocalSettings.DefaultTunnelInterfaceId, out _));

        // ── ⑤ 这一批把手的默认值表（风险臂按用户口径默认开，例外逐条写死）────────
        Check("1.0.138 ★ 这一批唯一抬起的平台位：excludeLocalSubnets=1（平台随会话撤销豁免）",
              LocalSettings.DefaultExcludeLocalSubnets == 1);
        Check("1.0.138 ★ selfSplit 缺省仍是 0：1/2 号臂被实测判死（Docs/08 §5.2 的 19-1、Docs/32），" +
              "3 号臂只做取证也不抬缺省 —— filter 那三格是\"已接线、按需生效\"，不是死代码",
              LocalSettings.DefaultSelfSplitTunnel == 0 &&
              LocalSettings.SelfSplitTunnelMin == 0 &&
              LocalSettings.SelfSplitTunnelMax == 3);
        Check("1.0.138 低风险默认开：活动边沿订阅、会话槽、流首包采样 12 条",
              LocalSettings.DefaultActivityProbe &&
              LocalSettings.DefaultPlugInContextEnabled &&
              LocalSettings.DefaultAppIdSample == 12);
        Check("1.0.138 默认关的三格：前景激活 / profile 触发器 / 路由镜像写",
              !LocalSettings.DefaultActivateForeground &&
              !LocalSettings.DefaultProfileAppTriggers &&
              !LocalSettings.DefaultProfileMirrorRoutes);
        Check("1.0.138 凭据缓存位默认开（官方样例同一格；我们没有凭据模型 ⇒ 只是平台侧缓存）",
              LocalSettings.DefaultProfileRememberCredentials);
        Check("1.0.138 采样条数缺省落在自己的区间里（0..64）",
              LocalSettings.DefaultAppIdSample >= LocalSettings.AppIdSampleMin &&
              LocalSettings.DefaultAppIdSample <= LocalSettings.AppIdSampleMax);

        // ── ⑥ 字段初值 / 重置块 / 常量表三者不许分叉 ────────────────────────
        LocalSettings.SelfSplitTunnel = 3;
        LocalSettings.ExcludeLocalSubnets = 0;
        LocalSettings.ActivityProbe = false;
        LocalSettings.AppIdSample = 3;
        LocalSettings.PlugInContextEnabled = false;
        LocalSettings.ActivateForeground = true;
        LocalSettings.ProfileRememberCredentials = false;
        LocalSettings.ProfileAppTriggers = true;
        LocalSettings.ProfileTriggerApps = "pfn:x";
        LocalSettings.ProfileMirrorRoutes = true;
        LocalSettings.FilterApps = "pfn:x";
        LocalSettings.FilterProtocol = "udp";
        LocalSettings.TunnelInterfaceId = "fe80:0000:0000:0001";
        LocalSettings.ResetToDefaults();
        Check("1.0.138 ★ ResetToDefaults 把这一批 13 格全部落回缺省表",
              LocalSettings.SelfSplitTunnel == LocalSettings.DefaultSelfSplitTunnel &&
              LocalSettings.ExcludeLocalSubnets == LocalSettings.DefaultExcludeLocalSubnets &&
              LocalSettings.ActivityProbe == LocalSettings.DefaultActivityProbe &&
              LocalSettings.AppIdSample == LocalSettings.DefaultAppIdSample &&
              LocalSettings.PlugInContextEnabled == LocalSettings.DefaultPlugInContextEnabled &&
              LocalSettings.ActivateForeground == LocalSettings.DefaultActivateForeground &&
              LocalSettings.ProfileRememberCredentials == LocalSettings.DefaultProfileRememberCredentials &&
              LocalSettings.ProfileAppTriggers == LocalSettings.DefaultProfileAppTriggers &&
              LocalSettings.ProfileTriggerApps == LocalSettings.DefaultProfileTriggerApps &&
              LocalSettings.ProfileMirrorRoutes == LocalSettings.DefaultProfileMirrorRoutes &&
              LocalSettings.FilterApps == LocalSettings.DefaultFilterApps &&
              LocalSettings.FilterProtocol == LocalSettings.DefaultFilterProtocol &&
              LocalSettings.TunnelInterfaceId == LocalSettings.DefaultTunnelInterfaceId,
              $"selfSplit={LocalSettings.SelfSplitTunnel} local={LocalSettings.ExcludeLocalSubnets} " +
              $"act={LocalSettings.ActivityProbe} sample={LocalSettings.AppIdSample}");

        // ── ⑦ 前景激活的入口 Id 必须与清单逐字相同 ────────────────────────
        // ★【2026-11-10】判清单形状一律先剥 XML 注释：本文件的注释里存着臂 C 的历史原文
        //   （含第二个 <Application Id="VpnHost"> 与 AppListEntry="none"），按原文 Contains
        //   判会假绿 —— 这条陷阱 Docs/47 §九 记过一次，这次是它自己咬上来。
        string manifest = StripXmlComments(
            ReadRepoFile(System.IO.Path.Combine("Nekovia", "Package.appxmanifest")));
        Check("1.0.138 ★ ForegroundActivation.AppEntryId 与清单里带 UI 的入口逐字相同" +
              "（ActivateForeground 第一参是 packageRelativeAppId，不是 URI）",
              manifest.Length > 0 &&
              manifest.Contains("<Application Id=\"" + ForegroundActivation.AppEntryId + "\""),
              manifest.Length == 0 ? "读不到 Nekovia/Package.appxmanifest" :
                                     "AppEntryId=" + ForegroundActivation.AppEntryId);
        Check("1.0.138 那个 Id 不是无头宿主入口（拉错入口 = 界面弹不出来，插件侧等到超时）",
              ForegroundActivation.AppEntryId != HostArgs.VpnHostApplicationId);

        // ★★【2026-11-11 · 形状闸改回臂 C】用户指令「本机保留臂 C」「改回双入口，给我升级包」⇒
        //   本树的 resting 形态就是两入口：可见的 App + 隐藏的 VpnHost 承载 vpnClient，
        //   买回"关窗不断流"（Docs/53 §五 装机实证：界面 pid 与宿主 pid 是两个进程）。
        //   商店那一维并没有消失：1.0.143.2 认证被拒（Policies 10.6.3 + 10.1.1.11，原文 Docs/89），
        //   HeadlessAppBypass 豁免还没批 ⇒ 出商店上传包那趟要临时撤掉 VpnHost、把 vpnClient 挪回 App，
        //   同时 Publisher 换成商店身份，出完两格一起改回（runbook 在 Docs/90 §四/§七）。
        //   ⇒ 出商店包时本闸会红，那是预期的，别顺着红灯把臂 C 又撤一遍。
        int appEntryCount = CountOccurrences(manifest, "<Application Id=");
        int vpnHostAt = manifest.IndexOf(
            "<Application Id=\"" + HostArgs.VpnHostApplicationId + "\"", StringComparison.Ordinal);
        int noneAt = manifest.IndexOf("AppListEntry=\"none\"", StringComparison.Ordinal);
        int bgTaskAt = manifest.IndexOf("Category=\"windows.backgroundTasks\"", StringComparison.Ordinal);
        Check("2026-11-11 ★ 臂 C 形状：两个 <Application>，第二条是 VpnHost 且只有它带 AppListEntry=\"none\"",
              appEntryCount == 2 && vpnHostAt > 0 && noneAt > vpnHostAt &&
              CountOccurrences(manifest, "AppListEntry") == 1,
              "入口数=" + appEntryCount + " VpnHost@" + vpnHostAt + " none@" + noneAt);
        Check("2026-11-11 vpnClient 挂在 VpnHost 上而不是 App：Extension 带 Executable（臂 B 删它 ⇒" +
              " 0x80080204）且 EntryPoint 与 Package 级 ActivatableClassId 逐字相同",
              vpnHostAt > 0 && bgTaskAt > vpnHostAt &&
              manifest.Contains("Executable=\"$targetnametoken$.exe\"") &&
              manifest.Contains("EntryPoint=\"Nekovia.Vpn.VpnBackgroundTask\"") &&
              manifest.Contains("ActivatableClassId=\"Nekovia.Vpn.VpnBackgroundTask\""),
              "两处字符串必须一字不差，平台是纯清单驱动 LoadLibrary 取激活工厂");

        // ★【2026-11-11】这条守卫与入口形状无关，两种形状下都对，别因为回到臂 C 就删它：
        //   单入口那趟（商店临时版）vpnClient 与 UI 同进程，MarkCanceled 落进 update-cancel.txt 的
        //   Role=Plugin + Pid 就是本进程自己，QuitForUpdate 第③段若照旧 OpenProcess 等它退出，
        //   等到的是自己 ⇒ "断开并完全退出"永远回"宿主仍在运行"，更新入口被自己堵死。
        string quitSrc = ReadRepoFile(
            System.IO.Path.Combine("Nekovia", "Backend", "QuitForUpdate.cs")) ?? "";
        Check("2026-11-11 QuitForUpdate ③ 段：宿主 pid 等于本进程时按\"无外部宿主\"放行" +
              "（单入口形态下插件活在 UI 进程里，等它就是等自己）",
              quitSrc.Contains("pid == Environment.ProcessId") &&
              quitSrc.IndexOf("pid == Environment.ProcessId", StringComparison.Ordinal) <
              quitSrc.IndexOf("ProbeHost(pid)", StringComparison.Ordinal),
              quitSrc.Length == 0 ? "读不到 Nekovia/Backend/QuitForUpdate.cs"
                                  : "守卫在 ③ 段 OpenProcess 轮询之前");

        // ── ★【2026-11-11 · Docs/91 §五 A】宿主自己退：三处顺序都是判据，写反了不报错 ──
        //   ① 请求必须<b>早于</b>发起断开：平台的 Disconnect 回调发生在这一次断开里面，晚写等于没写。
        Check("2026-11-11 §五 A：quit-request 在要求断开之前落盘" +
              "（晚写就赶不上插件的 Disconnect 收尾）",
              quitSrc.Contains("UpdateRecovery.MarkQuitRequested()") &&
              quitSrc.IndexOf("MarkQuitRequested", StringComparison.Ordinal) <
              quitSrc.IndexOf("EnsureTornDownAsync", StringComparison.Ordinal),
              quitSrc.Length == 0 ? "读不到 Nekovia/Backend/QuitForUpdate.cs" : "顺序已核");

        //   ② 删除权归<b>读取方</b>。UI 在 finally 里删会输给时序：① 段的"收到尾"判据是
        //      连续两轮非 Connected，而 Disconnecting 也算非 Connected ⇒ 那一刻插件的
        //      Disconnect 可能还没跑，请求已经被删 ⇒ 宿主继续挂起，第二次点又没有会话可断，
        //      按钮被永久堵死（这正是本条要修的现场）。
        Check("2026-11-11 §五 A：UI 侧不删 quit-request（删除权在读侧，抢删会把请求丢在时序里）",
              !quitSrc.Contains("ClearQuitRequest"),
              "QuitForUpdate.cs 里出现 ClearQuitRequest = UI 抢在插件之前删");

        //   ③ 退出必须排在 Complete <b>之后</b>，且只能在主线程上调（App.cs:162-164 的顺序教训）。
        string bgtaskSrc = ReadRepoFile(
            System.IO.Path.Combine("Nekovia", "Vpn", "VpnBackgroundTask.cs")) ?? "";
        Check("2026-11-11 §五 A：先 Complete 全部 deferral，再检查退出请求" +
              "（反过来平台把这拍记成\"任务被外部终止\"）",
              bgtaskSrc.Contains("ExitHostIfQuitRequested(why)") &&
              bgtaskSrc.IndexOf("d.Complete()", StringComparison.Ordinal) <
              bgtaskSrc.IndexOf("ExitHostIfQuitRequested(why)", StringComparison.Ordinal),
              bgtaskSrc.Length == 0 ? "读不到 Nekovia/Vpn/VpnBackgroundTask.cs" : "顺序已核");

        Check("2026-11-11 §五 A：Exit 经主线程调度，绝不在平台回调线程上直接调" +
              "（官方对 CoreApplication.Exit 的限制，且 Window/Application.Current 带线程亲和）",
              bgtaskSrc.Contains("CoreApplication.MainView?.Dispatcher") &&
              bgtaskSrc.Contains("dispatcher.RunAsync") &&
              bgtaskSrc.IndexOf("RunAsync", StringComparison.Ordinal) <
              bgtaskSrc.IndexOf("ExitIfHeadless", StringComparison.Ordinal),
              "ExitIfHeadless 必须只出现在 RunAsync 的委托里");

        Check("2026-11-11 §五 A：只有插件宿主才自检退出（单入口形态下这段跑在 UI 进程里，" +
              "在那里 Exit 等于把用户前台杀在 ②③ 判完之前）",
              bgtaskSrc.Contains("if (!UpdateRecovery.IsPluginHost) return;"),
              "闸必须早于 TakeQuitRequest");

        // ── ⑧ 数据面能力闸（PlatformCapability）：缺成员就不 Start，探针故障不拆连接 ──
        var allPresent = PlatformCapability.Check((t, m, n) => true, () => true);
        Check("1.0.138 闸：六员全在 ⇒ 放行，contract12 记账为 1",
              allPresent.DataPlanePresent && allPresent.Missing.Length == 0 &&
              !allPresent.ProbeFaulted && allPresent.ContractV12 &&
              allPresent.Describe().StartsWith("dataplane=ok"), allPresent.Describe());

        var missingOne = PlatformCapability.Check(
            (t, m, n) => m != "FlushVpnSendPacketBuffers", () => false);
        Check("1.0.138 ★ 闸：缺一员 ⇒ 不放行、缺席点名（send 池 7188 那条正建立在这一员上）",
              !missingOne.DataPlanePresent && missingOne.Missing == "FlushVpnSendPacketBuffers" &&
              !missingOne.ContractV12 && missingOne.Describe().Contains("不 Start") &&
              missingOne.Describe().Contains("FlushVpnSendPacketBuffers"), missingOne.Describe());

        var faulted = PlatformCapability.Check(
            (t, m, n) => throw new InvalidOperationException("元数据查询炸了"), () => true);
        Check("1.0.138 ★ 闸：探针抛异常 ⇒ fail-open（照旧 Start）+ 明说\"未问到\"，不据此拆会话",
              faulted.DataPlanePresent && faulted.ProbeFaulted && faulted.Missing.Length == 0 &&
              faulted.Describe().Contains("未问到") &&
              faulted.Describe().Contains("元数据查询炸了"), faulted.Describe());

        var contractBoom = PlatformCapability.Check(
            (t, m, n) => true, () => throw new Exception("x"));
        Check("1.0.138 闸：contract 查询坏只影响记账那一格（不参与拆连接判定）",
              contractBoom.DataPlanePresent && !contractBoom.ContractV12, contractBoom.Describe());

        Check("1.0.138 闸的成员表就是数据面那六员（Get/Flush 0 参 ×4、Append 1 参 ×2，无重复）",
              PlatformCapability.DataPlaneRequired.Length == 6 &&
              PlatformCapability.DataPlaneRequired.All(
                  x => x.Parameters == (x.Member.StartsWith("Append") ? 1u : 0u)) &&
              PlatformCapability.DataPlaneRequired.Select(x => x.Member).Distinct().Count() == 6,
              string.Join(",", PlatformCapability.DataPlaneRequired.Select(x => x.Member)));

        var fgMember = PlatformCapability.ActivateForegroundMember;
        Check("1.0.138 可选能力：ActivateForeground 按 名字+参数个数 查（2 参，同官方 sample）",
              fgMember.Type == "Windows.Networking.Vpn.VpnChannel" &&
              fgMember.Member == "ActivateForeground" && fgMember.Parameters == 2 &&
              PlatformCapability.OptionalMemberPresent((t, m, n) => true, fgMember) &&
              !PlatformCapability.OptionalMemberPresent((t, m, n) => false, fgMember) &&
              !PlatformCapability.OptionalMemberPresent((t, m, n) => throw new Exception("x"), fgMember),
              fgMember.Type + "." + fgMember.Member + "/" + fgMember.Parameters);

        PlatformCapability.ResetCacheForTests();
        var firstCheck = PlatformCapability.CheckDataPlane();
        bool lastSet = PlatformCapability.Last.HasValue;
        var secondCheck = PlatformCapability.CheckDataPlane();
        Check("1.0.138 产品入口：缓存只问一次，结论原样留给快照（桩恒 false ⇒ 六员全缺、不放行）",
              lastSet && !firstCheck.DataPlanePresent &&
              firstCheck.Missing.Split(',').Length == 6 &&
              secondCheck.Missing == firstCheck.Missing &&
              secondCheck.DataPlanePresent == firstCheck.DataPlanePresent,
              firstCheck.Describe());
    }

    private static void AppSplitShapes()
    {
        const string Pool6 = "fdfe:dcba:9876::/64";

        var split = AppSplit.Parse(
            "path|C:\\Windows\\System32\\curl.exe|direct\n" +
            "NAME|nslookup.exe|reject\n" +
            "path|C:\\Program Files\\Test App\\app.exe|REJECT\n");
        Check("G9 名单: kind/target 大小写归一且身份逐字保留",
              split.Rules.Count == 3 && split.Rejected.Count == 0 &&
              split.Rules[0].Kind == "path" && split.Rules[0].Target == "DIRECT" &&
              split.Rules[1].Kind == "name" && split.Rules[1].Identity == "nslookup.exe" &&
              split.Rules[2].Identity == @"C:\Program Files\Test App\app.exe",
              string.Join(" | ", split.Rules.Select(r => $"{r.Kind}|{r.Identity}|{r.Target}")));

        IList<string> rules = split.ToMihomoRules();
        Check("G9 规则: path→PROCESS-PATH、name→PROCESS-NAME，一行一条且不含 YAML 引号",
              rules.SequenceEqual(new[]
              {
                  @"PROCESS-PATH,C:\Windows\System32\curl.exe,DIRECT",
                  "PROCESS-NAME,nslookup.exe,REJECT",
                  @"PROCESS-PATH,C:\Program Files\Test App\app.exe,REJECT",
              }), string.Join(" | ", rules));

        var groupTarget = AppSplit.Parse("name|chrome.exe|星链机场\n");
        Check("G9 安全闸: 未知组名必须拒绝，绝不能把整份配置解析失败留给内核",
              groupTarget.IsEmpty && groupTarget.Rejected.Count == 1 &&
              groupTarget.Rejected[0].Contains("DIRECT / REJECT"),
              string.Join(" | ", groupTarget.Rejected));

        var unsafeIdentity = AppSplit.Parse("name|bad,name.exe|DIRECT\npath||DIRECT\n");
        Check("G9 字符闸: 含逗号或空的标识拒绝（会破坏 mihomo 规则/YAML）",
              unsafeIdentity.IsEmpty && unsafeIdentity.Rejected.Count == 2,
              string.Join(" | ", unsafeIdentity.Rejected));

        string yaml =
            "rules:\n" +
            "  - 'DOMAIN-SUFFIX,local,DIRECT'\n" +
            "  - 'MATCH,DIRECT'\n";
        string injected = KernelConfig.Transform(yaml, split, null, 0, Pool6,
                                                  out string splitNote, out _);
        string[] outLines = injected.Split('\n');
        int rulesLine = Array.FindIndex(outLines, l => l.Trim() == "rules:");
        int curlLine = Array.FindIndex(outLines, l => l.Contains(@"PROCESS-PATH,C:\Windows\System32\curl.exe,DIRECT",
            StringComparison.Ordinal));
        int nsLookupLine = Array.FindIndex(outLines, l => l.Contains("PROCESS-NAME,nslookup.exe,REJECT",
            StringComparison.Ordinal));
        int spacesLine = Array.FindIndex(outLines,
            l => l.Contains(@"PROCESS-PATH,C:\Program Files\Test App\app.exe,REJECT", StringComparison.Ordinal));
        int originalLine = Array.FindIndex(outLines, l => l.Contains("DOMAIN-SUFFIX,local,DIRECT",
            StringComparison.Ordinal));

        Check("G9 注入: PROCESS 规则位于订阅首条规则之前（首条命中即停，否则兜底会吞掉）",
              rulesLine >= 0 && curlLine == rulesLine + 1 && nsLookupLine == rulesLine + 2 &&
              spacesLine == rulesLine + 3 && originalLine > spacesLine,
              $"rules={rulesLine} curl={curlLine} nslookup={nsLookupLine} spaces={spacesLine} original={originalLine}");
        Check("G9 注入: 沿用订阅第一条目两空格缩进并用单引号保 Windows 路径",
              outLines[curlLine] == @"  - 'PROCESS-PATH,C:\Windows\System32\curl.exe,DIRECT'" &&
              outLines[spacesLine] == @"  - 'PROCESS-PATH,C:\Program Files\Test App\app.exe,REJECT'",
              outLines[spacesLine]);
        Check("G9 注入: 三条 name/path 各自计数并在 note 中如实记账",
              splitNote == "注入 3 条（PROCESS-NAME×1, PROCESS-PATH×2）", splitNote);
        Check("G9 注入: 原有两条订阅规则一条不少（未匹配流量仍按原链）",
              injected.Contains("DOMAIN-SUFFIX,local,DIRECT") && injected.Contains("MATCH,DIRECT"),
              string.Join(" | ", outLines.Where(l => l.Contains("- '"))));

        string noRulesBase = "mode: rule\n";
        string noRules = KernelConfig.Transform(noRulesBase, split, null, 0, Pool6,
                                                 out string noRulesNote, out _);
        Check("G9 边界: 无 rules 块时不注入 PROCESS 行并明确出声（不能让名单静默落空）",
              !noRules.Contains("PROCESS-") && noRulesNote.Contains("没有 rules 块"), noRulesNote);

        string inline = KernelConfig.Transform("rules: [ 'MATCH,DIRECT' ]\n", split, null, 0, Pool6,
                                                out string inlineNote, out _);
        Check("G9 边界: 行内 rules 不动（改流式块风险高）且必须报原因",
              inline.Contains("rules: [ 'MATCH,DIRECT' ]") && inlineNote.Contains("行内流式"), inlineNote);

        string empty = KernelConfig.Transform("rules:\n", split, null, 0, Pool6,
                                               out string emptyNote, out _);
        Check("G9 边界: rules 块无条目时报“没有任何条目”",
              emptyNote.Contains("没有任何条目"), emptyNote);

        string untouched = KernelConfig.Transform(yaml, AppSplit.Parse(""), null, 0, Pool6,
                                                   out string emptyListNote, out _);
        Check("G9 空名单: 不注入 PROCESS 行，rules 段逐字保留（空名单=功能完全关闭）",
              !untouched.Contains("PROCESS-") && untouched.Contains(yaml) &&
              emptyListNote == "无名单，rules 未动", emptyListNote);

        var mixed = AppSplit.Parse(
            "name|good.exe|DIRECT\n" +
            "bad|身份|DIRECT\n" +
            "name|second.exe|REJECT\n");
        string mixedYaml = KernelConfig.Transform(yaml, mixed, null, 0, Pool6, out string mixedNote, out _);
        Check("G9 畸形行: 合法两条照常注入，畸形一条拒绝并在 note 中计数",
              mixed.Rules.Count == 2 && mixed.Rejected.Count == 1 &&
              mixedNote == "注入 2 条（PROCESS-NAME×2, PROCESS-PATH×0），畸形 1 行已忽略" &&
              mixedYaml.Contains("PROCESS-NAME,good.exe,DIRECT") &&
              !mixedYaml.Contains("PROCESS-NAME,身份"), mixedNote);
    }

    // ── ⑨ 1.0.138.6：归因判读本身（探针那句结论） ─────────────────────────
    //
    // 【这一组为什么值得单独钉】PROCESS-NAME/PROCESS-PATH 这条功能最坏的失败形态是
    //   "名单存得下、规则注得进、内核永远不命中，而且不报错"。能把它变成"能看见的答案"的
    //   就是探针那一句结论 —— 而 1.0.138.5 那句结论<b>错过一次方向</b>：
    //   前台实测「TcpTable 失败 rc=5 + 除自己外只看见 Idle + 路径成功 1（那 1 个是本包自己）」
    //   被旧判读（只看 ok > 0）印成了 "⇒ PROCESS-NAME/PROCESS-PATH 有戏"。
    //   一句会被界面、logtail、Docs 当结论读的话，不能靠现场推理，必须用假读数钉死。
    private static void ProbeVerdictShapes138()
    {
        // ① 1.0.138.5 前台那次真实读数的形状 —— 必须判"不成立"，并且把"静默"说出来。
        var onDevice = new ProcessLookupVerdict.Reading(
            IsAppContainer: true, TcpTableReadable: false,
            ForeignPathOk: 0, SelfPathOk: 1, OpenProcessDenied: 0, VisibleForeignProcesses: 0);
        Check("G9 判读: 容器内 + 取表被拒 + 只读到自己 ⇒ 不许报有戏（1.0.138.5 那句假绿灯）",
              !ProcessLookupVerdict.CanAttribute(onDevice) &&
              !ProcessLookupVerdict.Describe(onDevice).Contains("有戏") &&
              ProcessLookupVerdict.Describe(onDevice).Contains("AppContainer") &&
              ProcessLookupVerdict.Describe(onDevice).Contains("静默"),
              ProcessLookupVerdict.Describe(onDevice));

        // ② 唯一算"有戏"的形状：取表给结果，且读到的是<b>别人</b>。
        var works = new ProcessLookupVerdict.Reading(
            IsAppContainer: false, TcpTableReadable: true,
            ForeignPathOk: 3, SelfPathOk: 1, OpenProcessDenied: 0, VisibleForeignProcesses: 200);
        Check("G9 判读: 取表可读 + 别人路径成功 ⇒ 才允许报有戏",
              ProcessLookupVerdict.CanAttribute(works) &&
              ProcessLookupVerdict.Describe(works).Contains("有戏"),
              ProcessLookupVerdict.Describe(works));

        // ③ 真值表：两个条件缺一就不成立（"别人成功但表读不到"是最容易被误读的一格 ——
        //    没有 端口→pid，OpenProcess 成功了也没有对象可查）。
        Check("G9 判读: 取表被挡时，即使读到别人路径也不算成立（没有 pid 可查）",
              !ProcessLookupVerdict.CanAttribute(new ProcessLookupVerdict.Reading(
                  false, false, 5, 1, 0, 100)) &&
              !ProcessLookupVerdict.CanAttribute(new ProcessLookupVerdict.Reading(
                  false, true, 0, 1, 0, 100)) &&
              ProcessLookupVerdict.CanAttribute(new ProcessLookupVerdict.Reading(
                  false, true, 1, 0, 0, 100)) &&
              !ProcessLookupVerdict.CanAttribute(new ProcessLookupVerdict.Reading(
                  false, false, 0, 0, 0, 0)),
              "四格真值表");

        // ④ 非容器但只读到自己：原因句必须说"只读到自己"，不许赖给 AppContainer
        //    （赖错原因的下一步就是去改清单，而该改的是机制）。
        var noContainerSelfOnly = new ProcessLookupVerdict.Reading(
            IsAppContainer: false, TcpTableReadable: true,
            ForeignPathOk: 0, SelfPathOk: 1, OpenProcessDenied: 12, VisibleForeignProcesses: 300);
        string d4 = ProcessLookupVerdict.Describe(noContainerSelfOnly);
        Check("G9 判读: 非容器 + 表可读 + 只有self ⇒ 原因写\"只读到自己\"，不提容器",
              !ProcessLookupVerdict.CanAttribute(noContainerSelfOnly) &&
              d4.Contains("只读到自己") && !d4.Contains("AppContainer"), d4);

        // ⑤ 非容器且一个路径都没读到 —— 第三种原因，不能和第 ④ 格混成一句。
        string d5 = ProcessLookupVerdict.Describe(new ProcessLookupVerdict.Reading(
            false, true, 0, 0, 12, 300));
        Check("G9 判读: 非容器 + 表可读 + self 也没有 ⇒ 原因写\"一个路径都没读到\"",
              d5.Contains("一个路径都没读到") && !d5.Contains("只读到自己"), d5);
    }

    // ── 【1.0.140 · Docs/82 §三.2】会话词表：谁算会话、读不出算什么 ────────
    //
    // 【这一组为什么值得单独钉】"有没有会话"这一句原本抄在 VpnProfileSetup 的六处循环里，
    //   其中五处写的是 <c>if (name is "Nekovia-Probe" or "Nekovia-Dataface") continue;</c>。
    //   那行的本意是"探测条目不是用户条目，别把它算进归属/显示"，但它顺手把"它此刻是不是那条
    //   活会话"也跳掉了 —— 而探测条目<b>真的会拨号</b>（StartupProbes 建完就 ConnectProfileAsync）。
    //   于是探针在飞的那几十秒里，全局写入闸回"干净"，订阅/基础条目的 Add·Update 就落在
    //   "平台仍记着会话"的那一刻 = Docs/51/Docs/52 那条最可疑的僵尸条目诞生形状（官方也背书：
    //   Intune/VPNv2 的已知问题是"活动会话期间删除或并发改写条目 ⇒ 掉线"）。
    //   ★ 装机上复现那一秒要靠碰运气；判据本身是纯数据进、结论出 ⇒ 只能在这里钉死。
    private static void SessionVocabularyShapes140()
    {
        // ① 本批的实质变化：探测条目自己挂着会话 ⇒ 必须算会话。
        SessionScan probeLive = SessionVocabulary.Scan(new[]
        {
            new ProfileReading("Nekovia-Probe", "Connected", true),
        });
        Check("会话词表: 探测条目 Connected ⇒ 算会话（旧写法按名字 continue，写入闸在这种时刻判'干净'）",
              probeLive.HasLiveSession && probeLive.Live.Count == 1 &&
              probeLive.Live[0] == "[Nekovia-Probe] 状态=Connected",
              string.Join("、", probeLive.Live));

        // ② 另一半：探针在 Connecting（拨号在路上）同样算 —— 官方那把尺子是两个态。
        SessionScan probeConnecting = SessionVocabulary.Scan(new[]
        {
            new ProfileReading("Nekovia-Dataface", "Connecting", true),
        });
        Check("会话词表: Dataface 探针 Connecting ⇒ 同样算会话（Connecting 是拨号在路上的那个态）",
              probeConnecting.HasLiveSession &&
              probeConnecting.Proof("").Contains("Nekovia-Dataface"),
              probeConnecting.Proof(""));

        // ③ 但"探针存在"本身不等于会话：Disconnected 的残留条目不该把对账永久锁死。
        SessionScan probeIdle = SessionVocabulary.Scan(new[]
        {
            new ProfileReading("Nekovia-Probe", "Disconnected", true),
            new ProfileReading("星链机场", "Disconnected", true),
        });
        Check("会话词表: 断开态的探测条目不算会话（收紧判据不许把对账锁死）",
              !probeIdle.HasLiveSession && probeIdle.UnreadableNames.Count == 0,
              probeIdle.Proof(""));

        // ④ 外来条目（别的 VPN app 同名）不参与判定 —— IsOurs 这一维仍然归调用方。
        Check("会话词表: IsOurs=false 的 Connected 条目不算本包的会话",
              !SessionVocabulary.Scan(new[]
              {
                  new ProfileReading("SomeOtherVpn", "Connected", false),
              }).HasLiveSession);

        // ⑤ 中毒条目（0x80070006）：不整轮拒绝，但判据句必须点名"这几条看不见"。
        //    ★ 两半都要钉：只钉"不拒绝"会退回旧写法那句冒充看过全场；
        //      只钉"点名"则有人会把读不出当成会话态，本机一条坏条目锁死全部对账。
        SessionScan poisoned = SessionVocabulary.Scan(new[]
        {
            new ProfileReading("星链机场", SessionVocabulary.Unreadable, true),
            new ProfileReading("Nekovia", "Disconnected", true),
        });
        string poisonedProof = poisoned.Proof("默认路由在「TP-LINK_81D1」");
        Check("会话词表: 状态读不出 ⇒ 不判成会话（否则本机那条中毒条目永久锁死对账）",
              !poisoned.HasLiveSession && poisoned.UnreadableNames.Count == 1 &&
              poisoned.UnreadableNames[0] == "星链机场",
              string.Join("、", poisoned.UnreadableNames));
        Check("会话词表: 但有坏读数时判据句必须点名『看不见』，不许再用肯定句式冒充",
              poisonedProof.Contains("状态读不出") && poisonedProof.Contains("看不见") &&
              poisonedProof.Contains("星链机场") &&
              // 干净那一档的基句必须仍然在里面（profile-* 那些行有 Contains 读者）
              poisonedProof.StartsWith("清单内无 Connected/Connecting", StringComparison.Ordinal) &&
              poisonedProof.Contains("默认路由在「TP-LINK_81D1」"),
              poisonedProof);

        // ⑥ 三态里的"干净"那一档：措辞逐字保持 1.0.139 及以前的形状。
        SessionScan clean = SessionVocabulary.Scan(new[]
        {
            new ProfileReading("Nekovia", "Disconnected", true),
        });
        Check("会话词表: 干净 ⇒ 判据句逐字是旧措辞（历史证据与 Contains 读者都对得上）",
              !clean.HasLiveSession && clean.UnreadableNames.Count == 0 &&
              clean.Proof("") == "清单内无 Connected/Connecting" &&
              clean.Proof("默认路由在「WLAN」") == "清单内无 Connected/Connecting，默认路由在「WLAN」",
              clean.Proof("默认路由在「WLAN」"));

        // ⑦ 有会话那一档的措辞同样是旧的原话（"本包 [名字] 状态=X"）。
        Check("会话词表: 有会话 ⇒ 判据句是旧原话『本包 [名字] 状态=X』",
              probeLive.Proof("") == "本包 [Nekovia-Probe] 状态=Connected",
              probeLive.Proof(""));

        // ⑧ 会话态词表本身：只有平台明写的两个态算会话。
        Check("会话词表: 只有 Connected/Connecting 算会话（Disconnected/读不出/空/未认识别的态都不算）",
              SessionVocabulary.IsActive("Connected") && SessionVocabulary.IsActive("Connecting") &&
              !SessionVocabulary.IsActive("Disconnected") &&
              !SessionVocabulary.IsActive(SessionVocabulary.Unreadable) &&
              !SessionVocabulary.IsActive("") && !SessionVocabulary.IsActive("NeedsAuthentication"),
              "六格真值表");

        // ⑨ 探测名字表只服务"归属/显示"那一维：这里判名字，不参与会话判定。
        Check("会话词表: 两个探测名字都认，用户条目与空名都不认",
              SessionVocabulary.IsProbeName("Nekovia-Probe") &&
              SessionVocabulary.IsProbeName("Nekovia-Dataface") &&
              !SessionVocabulary.IsProbeName("Nekovia") &&
              !SessionVocabulary.IsProbeName("星链机场") &&
              !SessionVocabulary.IsProbeName(null),
              "名字表");

        // ⑩ 多条同时活（官方说至多一条，但平台从没保证过 —— Docs/43 那把 ≥5m56s 的实测就是反例）：
        //    判据要<b>全部点名</b>而不是"取第一条"，否则第二场会话在日志里隐形。
        SessionScan twoLive = SessionVocabulary.Scan(new[]
        {
            new ProfileReading("星链机场", "Connected", true),
            new ProfileReading("Nekovia-Probe", "Connecting", true),
        });
        Check("会话词表: 出现多条活会话时全部点名（旧写法遇到第一条就 return，第二条隐形）",
              twoLive.HasLiveSession && twoLive.Live.Count == 2 &&
              twoLive.Proof("") == "本包 [星链机场] 状态=Connected、[Nekovia-Probe] 状态=Connecting",
              twoLive.Proof(""));

        // ⑪ 空清单（一台干净机器 / 清单里一条本包条目都没有）必须落在"干净"那一档，
        //    不能因为没读数就退回不可知 —— 那会让首次安装连条目都建不出来。
        SessionScan none = SessionVocabulary.Scan(Array.Empty<ProfileReading>());
        Check("会话词表: 空清单 ⇒ 干净（不是不可知），首次安装才建得出条目",
              !none.HasLiveSession && none.UnreadableNames.Count == 0 &&
              none.Proof("") == "清单内无 Connected/Connecting",
              none.Proof(""));
    }

    // ── ★【1.0.141 · 状态通道】快照 + 修订号 ────────────────────────────

    /// <summary>
    /// 把"一份状态"做成快照的判据钉死。这一组全部是<b>纯投影</b>（平台读数 + 内核快照 +
    /// 时钟 + 序号进，快照出），不读文件、不碰 WinRT、不联网。
    ///
    /// 为什么值得存在：这四条（重复幂等 / 乱序丢弃 / 断连收敛 / 挂起恢复只认最后状态）
    /// 在装机上分别需要"推送重发"、"推送乱序"、"真实会话断开"、"真实挂起再恢复"，
    /// 没有一个能靠点几下按钮复现；而判据一旦写反，界面会长期停在错误状态且日志无痕
    /// （1.0.96/1.0.99 的「状态永久停在上一句」就是这一族）。
    /// </summary>
    private static void StatusChannelShapes141()
    {
        DateTimeOffset t0 = new DateTimeOffset(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);
        StatusChannel.SubscriptionRef sub =
            StatusChannel.MakeSubscription("sub-a", "星链机场", t0);

        StatusChannel.PlatformReading connected =
            StatusChannel.ReadPlatform("Connected", "sub-a", "Nekovia", true);

        StatusChannel.Snapshot s1 = StatusChannel.Project(connected, null, sub, 1, t0, 1000, "e1");
        StatusChannel.Snapshot s1Dup = StatusChannel.Project(connected, null, sub, 1, t0, 1000, "e1");
        StatusChannel.Snapshot s2 = StatusChannel.Project(connected, null, sub, 2, t0, 2000, "e1");

        // ① 重复推送幂等：同一 Epoch + 同一 Revision 不覆盖已应用的那份。
        Check("状态通道: 同一份快照重复到达 ⇒ 不接受（推送重发幂等）",
              !StatusChannel.Accept(s1, s1Dup));
        Check("状态通道: 拿到更新的 revision ⇒ 接受",
              StatusChannel.Accept(s1, s2));

        // ② 乱序丢弃：rev 1 在 rev 2 之后到，必须丢。
        Check("状态通道: 乱序（已应用 rev2 后收到 rev1）⇒ 丢弃",
              !StatusChannel.Accept(s2, s1));

        // ③ Epoch 换代：新生产者（进程重启）无条件接受，旧序号作废。
        StatusChannel.Snapshot otherEpoch =
            StatusChannel.Project(connected, null, sub, 0, t0, 3000, "e2");
        Check("状态通道: Epoch 改变 ⇒ 无条件接受（旧生产者的序号不再可比）",
              StatusChannel.Accept(s2, otherEpoch));
        Check("状态通道: 版本认不出 ⇒ 一律拒绝（不许把未来契约当现在读）",
              !StatusChannel.Accept(null, otherEpoch with { SchemaVersion = 99 }));

        // ④ 断连收敛：断开后不许还带着 Connected 的尾巴（订阅 id 必须清空、失败必须为空）。
        StatusChannel.PlatformReading disconnected =
            StatusChannel.ReadPlatform("Disconnected", "sub-a", "Nekovia", true);
        StatusChannel.Snapshot sd =
            StatusChannel.Project(disconnected, null, sub, 3, t0, 2100, "e1");
        Check("状态通道: 断连后 Phase=Disconnected、且不再携带订阅 id",
              sd.Phase == StatusChannel.ConnectionPhase.Disconnected &&
              sd.ConnectedSubId.Length == 0);
        Check("状态通道: 断开态不因内核缺席报失败（内核不在是正常状态，不是红灯）",
              sd.Failure == null);
        Check("状态通道: 断连快照的旧连接态不会被读出来（LegacyStatusText 跟着 Phase 走）",
              StatusChannel.LegacyStatusText(sd) == "Disconnected",
              StatusChannel.LegacyStatusText(sd));

        // ⑤ 挂起恢复只认最后状态：靠单调时间戳算 Age，墙钟被改也不影响；
        //    过期就强制重取（不再回放旧增量）。
        Check("状态通道: Age 用单调时间戳（1000→6000 = 5000ms）",
              StatusChannel.AgeMs(1000, 6000) == 5000);
        Check("状态通道: 单调时间戳倒退 ⇒ Age 夹到 0，不出现负值",
              StatusChannel.AgeMs(6000, 1000) == 0);
        Check("状态通道: 超过阈值判过期（挂起恢复/断线后必须重取快照，不重放）",
              StatusChannel.Expired(s1, 6000, 4000) &&
              !StatusChannel.Expired(s1, 3000, 4000));
        Check("状态通道: 增量 revision 必须严格大于快照基线才接受（先订阅再取快照的时序）",
              !StatusChannel.AcceptIncrement(s2, "e1", 2) &&
              StatusChannel.AcceptIncrement(s2, "e1", 3) &&
              !StatusChannel.AcceptIncrement(s2, "e2", 3));

        // ⑥ 三条轴正交：平台说 Connected 不等于代理可用；内核不可达必须单独标出来。
        KernelView.Snapshot kfail = KernelView.Snapshot.Failed("回环超时");
        StatusChannel.Snapshot sk =
            StatusChannel.Project(connected, kfail, sub, 4, t0, 7000, "e1");
        Check("状态通道: 平台 Connected + 内核不可达 ⇒ Phase 仍是 Connected、KernelReachable=false",
              sk.Phase == StatusChannel.ConnectionPhase.Connected && !sk.KernelReachable);
        Check("状态通道: 上面的组合必须报 Transient（可重试），而不是把 Connected 当成绿",
              sk.Failure != null &&
              sk.Failure.Category == StatusChannel.FailureCategory.Transient &&
              sk.Failure.Retryable);

        // ⑦ 错误词表：Profile缺失 = 没配置（不可重试、建议重建），读不出 = 可重试。
        StatusChannel.PlatformReading missing =
            StatusChannel.ReadPlatform("Profile缺失", "", "", false);
        Check("状态通道: Profile缺失 ⇒ NotConfigured / RecreateProfile（不是可重试的闪烁）",
              missing.Failure != null &&
              missing.Failure.Category == StatusChannel.FailureCategory.NotConfigured &&
              missing.Failure.Action == StatusChannel.SuggestedAction.RecreateProfile);
        StatusChannel.PlatformReading unreadable =
            StatusChannel.ReadPlatform("状态读不出", "", "Nekovia", true);
        Check("状态通道: 状态读不出 ⇒ Unknown + Unavailable + Retry（不猜成断开）",
              unreadable.Phase == StatusChannel.ConnectionPhase.Unknown &&
              unreadable.Quality == StatusChannel.DataQuality.Unavailable &&
              unreadable.Failure != null && unreadable.Failure.Retryable);

        Check("状态通道: VpnManagementErrorStatus=ProfileNotFound ⇒ 建议重建 profile",
              StatusChannel.Failures.FromVpnError("ProfileNotFound").Action
                  == StatusChannel.SuggestedAction.RecreateProfile);
        Check("状态通道: AlreadyConnected ⇒ Conflict（与进行中的会话撞了，不是配置坏）",
              StatusChannel.Failures.FromVpnError("AlreadyConnected").Category
                  == StatusChannel.FailureCategory.Conflict);
        Check("状态通道: 不认识的枚举名 ⇒ InternalBug + 可重试（不许报成安全）",
              StatusChannel.Failures.FromVpnError("SomeFutureStatus").Category
                  == StatusChannel.FailureCategory.InternalBug);

        // ⑧ 显示名不是 id：SubId 原样、显示名只进 DisplayArg。
        Check("状态通道: 订阅 SubId 与显示名分两格（重名订阅不能靠名字当身份）",
              sub.SubId == "sub-a" && sub.DisplayKey == "subscription.name" &&
              sub.DisplayArg == "星链机场");
        Check("状态通道: 没名字时走 unnamed 键，不把 id 伪装成名字",
              StatusChannel.MakeSubscription("sub-a", "", null).DisplayKey
                  == "subscription.unnamed");

        // ⑨ 对外 JSON 只带机器码，不带异常原文/人读句子。
        string json = StatusChannel.ToJson(sk);
        Check("状态通道: JSON 带 phase/quality/kernelReachable/failure 等结构化字段",
              json.Contains("\"phase\":\"Connected\"") &&
              json.Contains("\"kernelReachable\":false") &&
              json.Contains("\"code\":\"kernel.unreachable\""));
        Check("状态通道: JSON 不含人读异常文本字段（错误只进日志）",
              !json.Contains("\"message\"") && !json.Contains("\"error\""));
    }

    /// <summary>
    /// 【1.0.154 · 插件宿主判据】实测两种命令行形态必须判对。
    /// 两条原文取自本机 <c>app.log</c>（2026-11-07）：UI 进程与 vpnClient 宿主都带
    /// <c>-ServerName</c>，唯一的区别是值的第一段（清单 <c>&lt;Application Id&gt;</c>）。
    /// 旧判据只问"有没有这个参数"，于是 UI 也被当成宿主，
    /// <c>BackgroundRefresh.Start()</c> / 定时激活 / <c>CleanExit</c> 三处一起失效。
    /// </summary>
    private static void HostArgShapes154()
    {
        const string uiArgs =
            "-ServerName:App.AppXz00vnenkc87fg47v3xv0vq5sn5fnac7n.mca";
        const string hostArgs =
            "-ServerName:VpnHost.AppX678ngvjh9atxbqysjts920mek3b0xjjm.mca";

        Check("宿主判据: UI 进程（值首段 App）⇒ 不是宿主（这才是 1.0.152 的回归点）",
              !HostArgs.IsVpnHost(new[] { uiArgs }));
        Check("宿主判据: 插件宿主（值首段 VpnHost）⇒ 是宿主",
              HostArgs.IsVpnHost(new[] { hostArgs }));

        // 大小写与引号：平台目前给的是无引号原样，但 WinRT/命令行两种呈现都见过。
        Check("宿主判据: 键与值大小写不同也认得（SERVERNAME / VPNHOST）",
              HostArgs.IsVpnHost(new[]
              {
                  "-SERVERNAME:VPNHOST.AppX678ngvjh9atxbqysjts920mek3b0xjjm.mca"
              }));
        Check("宿主判据: 整个参数被引号包住（\"-ServerName:VpnHost…\"）⇒ 是宿主",
              HostArgs.IsVpnHost(new[]
              {
                  "\"-ServerName:VpnHost.AppX678ngvjh9atxbqysjts920mek3b0xjjm.mca\""
              }));
        Check("宿主判据: 键值分成两个参数 ⇒ 仍是宿主",
              HostArgs.IsVpnHost(new[]
              {
                  "-ServerName", "VpnHost.AppX678ngvjh9atxbqysjts920mek3b0xjjm.mca"
              }));
        Check("宿主判据: 斜杠形态 /ServerName:VpnHost… ⇒ 是宿主",
              HostArgs.IsVpnHost(new[]
              {
                  "/ServerName:VpnHost.AppX678ngvjh9atxbqysjts920mek3b0xjjm.mca"
              }));
        Check("宿主判据: AppService 命名形态 …!VpnHost ⇒ 仍归一成 VpnHost",
              HostArgs.IsVpnHost(new[] { "-ServerName:App.AppXz00vnenk!VpnHost" }));

        // 多参数：UI 那一条先出现、宿主那一条后出现，不能因为"先看到 App"就提前放弃。
        Check("宿主判据: 同一次启动里先有 App 再有 VpnHost ⇒ 命中任意一条即为宿主",
              HostArgs.IsVpnHost(new[] { uiArgs, hostArgs }));

        // 安全回退：没有参数 / 只有参数名没有值 / 键名不同 / 值不是 VpnHost。
        Check("宿主判据: 无参数（null）⇒ 回退成普通 UI", !HostArgs.IsVpnHost(null));
        Check("宿主判据: 空数组 ⇒ 回退成普通 UI", !HostArgs.IsVpnHost(new string[0]));
        Check("宿主判据: 只有 -ServerName 没有值 ⇒ 不当宿主",
              !HostArgs.IsVpnHost(new[] { "-ServerName" }));
        Check("宿主判据: 其它键名（-Something:VpnHost…）⇒ 不当宿主",
              !HostArgs.IsVpnHost(new[]
              {
                  "-Something:VpnHost.AppX678ngvjh9atxbqysjts920mek3b0xjjm.mca"
              }));
        Check("宿主判据: 不认识的 ServerName 值 ⇒ 不当宿主",
              !HostArgs.IsVpnHost(new[] { "-ServerName:SomeOther.AppX123" }));

        // 应用 id 的归一化（判据只认首段，显示名/包族哈希都不参与身份）。
        Check("宿主判据: ApplicationIdOf(VpnHost.AppX…mca) == VpnHost",
              HostArgs.ApplicationIdOf(
                  "VpnHost.AppX678ngvjh9atxbqysjts920mek3b0xjjm.mca") == "VpnHost");
        Check("宿主判据: ApplicationIdOf(x!VpnHost) == VpnHost",
              HostArgs.ApplicationIdOf("x!VpnHost") == "VpnHost");
        Check("宿主判据: ApplicationIdOf(\"\") == \"\"（不抛）",
              HostArgs.ApplicationIdOf("").Length == 0);
    }

    /// <summary>
    /// 【1.0.155 · 会话证据】pid 必须绑定写入者角色。
    /// 现象：前台 UI 进程也调 <c>NoteSessionLive</c>，把插件写下的 <c>Live=1</c> 覆盖成
    /// <c>Live=0 Pid=UI</c>；文件里只有一个 Pid，读侧分辨不出它属于谁，
    /// <c>QuitForUpdate</c> 于是把 UI 进程当成"宿主仍在"，把用户堵在退出流程里。
    /// 这四条判据在装机上只会表现为"用户被堵住 / 误放行"，必须离线钉死。
    /// </summary>
    private static void SessionLiveShapes155()
    {
        // 插件宿主写下的形态（1.0.155 起带 Role）。
        string plugin = SessionLiveRecord.Format(
            true, SessionLiveRecord.PluginRole,
            new DateTime(2026, 11, 8, 10, 0, 0), "1.0.154.0", 1234);
        // UI 进程写下的形态：同样的 Live/Pid 形状，但角色是 UI。
        string ui = SessionLiveRecord.Format(
            false, SessionLiveRecord.UiRole,
            new DateTime(2026, 11, 8, 10, 0, 1), "1.0.154.0", 25452);
        // 旧格式：本次修复之前的文件，没有 Role 字段（可能是 UI 覆盖后的产物）。
        string legacy = "Live=0\r\nTime=2026-11-08 10:00:00.000\r\nVersion=1.0.154.0\r\nPid=25452\r\n";

        // ① 只有 UI 写过 ⇒ 不返回 pid（"不返回"= Source 不是 Trusted 且 Pid=0）。
        HostPidEvidence onlyUi = SessionLiveRecord.ReadHostPid(ui, "");
        Check("会话证据: 只有 UI 写过的记录 ⇒ 不可信、不返回 pid",
              onlyUi.Source == HostPidSource.Untrusted && onlyUi.Pid == 0);

        // ② 插件写过后 UI 再写：UI 落自己的文件，宿主那份不被覆盖，仍读得到插件 pid。
        Check("会话证据: 角色决定文件（插件写 session-live.txt / UI 写 session-ui.txt）",
              SessionLiveRecord.FileFor(SessionLiveRecord.PluginRole)
                  == SessionLiveRecord.PluginFile &&
              SessionLiveRecord.FileFor(SessionLiveRecord.UiRole)
                  == SessionLiveRecord.UiFile &&
              SessionLiveRecord.PluginFile != SessionLiveRecord.UiFile);
        HostPidEvidence afterUi = SessionLiveRecord.ReadHostPid(plugin, "");
        Check("会话证据: 插件写过后 UI 再写不覆盖宿主 pid（仍读到插件 pid=1234）",
              afterUi.Source == HostPidSource.Trusted && afterUi.Pid == 1234);

        // ③ 旧格式（无角色字段）⇒ 一律不可信：既不当"宿主还活着"，也不放行退出。
        HostPidEvidence old = SessionLiveRecord.ReadHostPid(legacy, "");
        Check("会话证据: 旧格式（无 Role）⇒ 不可信（不返回 pid，也不当成没有宿主）",
              old.Source == HostPidSource.Untrusted && old.Pid == 0);

        // ④ 宿主写完退出后：pid 仍在文件里，读侧能拿到（由 OpenProcess 判 Gone/Alive）。
        HostPidEvidence trusted = SessionLiveRecord.ReadHostPid(plugin, "");
        Check("会话证据: 宿主写完退出后仍能读到宿主 pid（来源=Trusted）",
              trusted.Source == HostPidSource.Trusted && trusted.Pid == 1234);

        // ⑤ 兜底与优先级：会话文件缺失时用取消文件的插件角色；不可信不冒充"没有"。
        string cancelTrusted =
            "Time=2026-11-08 10:00:00.000\r\nReason=ServicingUpdate\r\nSessionLive=True\r\n" +
            "Version=1.0.154.0\r\nRole=Plugin\r\nPid=5678\r\n";
        Check("会话证据: 会话文件缺失时，取消文件里的插件 pid 可用",
              SessionLiveRecord.ReadHostPid("", cancelTrusted) is { Source: HostPidSource.Trusted, Pid: 5678 });
        Check("会话证据: 两份都缺 ⇒ None（本安装以来插件没启动过）",
              SessionLiveRecord.ReadHostPid("", "").Source == HostPidSource.None);
        Check("会话证据: 旧的取消文件（无 Role）同样不可信",
              SessionLiveRecord.ReadHostPid(
                  "", "Time=x\r\nPid=5678\r\n").Source == HostPidSource.Untrusted);
        Check("会话证据: 会话文件不可信但取消文件可信时，取取消文件的可信 pid",
              SessionLiveRecord.ReadHostPid(ui, cancelTrusted) is
                  { Source: HostPidSource.Trusted, Pid: 5678 });

        // ⑥ 会话态（prevLive）也只认插件角色，避免 UI 写的 Live=0 被当成宿主会话态。
        (bool pluginLive, DateTime pluginTime) = SessionLiveRecord.ReadSessionState(plugin);
        (bool uiLive, DateTime uiTime) = SessionLiveRecord.ReadSessionState(ui);
        Check("会话证据: ReadSessionState 只采信插件写的 Live",
              pluginLive && pluginTime == new DateTime(2026, 11, 8, 10, 0, 0));
        Check("会话证据: UI 写的 Live 不被当成宿主会话态",
              !uiLive && uiTime == DateTime.MinValue);

        // ⑦ 同一文件里 Live 与 Pid 同属一个写入者（Format 把 Role 与两者写在一起）。
        Check("会话证据: 格式含 Role/Live/Pid，且 Live 与 Pid 出自同一次写入",
              plugin.Contains("Role=Plugin") && plugin.Contains("Live=1") && plugin.Contains("Pid=1234"));
    }

    // ── ★【1.0.156 · P1】config.yaml 解析缓存的失效判据 ─────────────────

    private static void ConfigViewCacheShapes156()
    {
        ConfigNodeView.ResetCache();

        var view = new ConfigNodeView.View(
            true, "", Array.Empty<KernelView.Group>(), "note-1");
        var key = new ConfigNodeView.CacheKey(
            ConfigTicks: 100, ConfigSize: 471_900, SelectionTicks: 200, SelectionSize: 12);
        ConfigNodeView.StoreCache(key, view);

        Check("P1 缓存: 戳完全不变 ⇒ 命中同一份视图",
              ReferenceEquals(ConfigNodeView.TryCacheHit(key), view));

        // 离线态点节点：config.yaml 一个字都没动，只有 selection.txt 的 mtime 变了。
        var selectionTouched = new ConfigNodeView.CacheKey(
            ConfigTicks: 100, ConfigSize: 471_900, SelectionTicks: 201, SelectionSize: 12);
        Check("P1 缓存: 台账 mtime 变（离线点节点）⇒ 必须失效",
              ConfigNodeView.TryCacheHit(selectionTouched) == null);

        var configSizeTouched = new ConfigNodeView.CacheKey(
            ConfigTicks: 100, ConfigSize: 471_901, SelectionTicks: 200, SelectionSize: 12);
        Check("P1 缓存: config 的 size 变 ⇒ 失效",
              ConfigNodeView.TryCacheHit(configSizeTouched) == null);

        var configTouched = new ConfigNodeView.CacheKey(
            ConfigTicks: 101, ConfigSize: 471_900, SelectionTicks: 200, SelectionSize: 12);
        Check("P1 缓存: config 的 mtime 变 ⇒ 失效",
              ConfigNodeView.TryCacheHit(configTouched) == null);

        ConfigNodeView.ResetCache();
        Check("P1 缓存: ResetCache 之后旧 key 一定 miss",
              ConfigNodeView.TryCacheHit(key) == null);
    }

    // ── ★【1.0.156 · P3/P4】读不出不产生边沿 / 回填退避 ─────────────────

    private static void PollEdgeShapes156()
    {
        const StatusChannel.ConnectionPhase unknown = StatusChannel.ConnectionPhase.Unknown;
        const StatusChannel.ConnectionPhase connected = StatusChannel.ConnectionPhase.Connected;
        const StatusChannel.ConnectionPhase connecting = StatusChannel.ConnectionPhase.Connecting;

        // ① P3：读不出（Unknown）不是"隧道断了"。
        Check("P3 边沿: Unknown ⇒ 平台不可读", !PollEdgePolicy.PlatformReadable(unknown));
        Check("P3 边沿: Unknown 时 subId 从非空变空也不算边沿",
              !PollEdgePolicy.IsSessionEdge(unknown, "sub-a", ""));
        Check("P3 边沿: 可读且 subId 没变 ⇒ 无边沿",
              !PollEdgePolicy.IsSessionEdge(connected, "sub-a", "sub-a"));
        Check("P3 边沿: 可读且 subId 变了 ⇒ 有边沿",
              PollEdgePolicy.IsSessionEdge(connected, "sub-a", "sub-b"));

        // ② P4：adopt 的边沿 + 退避。
        long now = 1000;
        long retryAt = now + 60_000;
        Check("P4 回填: 同一条 connectedSub 失败后，退避窗口内不再试",
              !PollEdgePolicy.AdoptDue(connected, "sub-a", "sub-b", false,
                                       "sub-a", now, retryAt));
        Check("P4 回填: 退避到点后允许重试",
              PollEdgePolicy.AdoptDue(connected, "sub-a", "sub-b", false,
                                      "sub-a", retryAt, retryAt));
        Check("P4 回填: connectedSub 变了（真边沿）⇒ 立刻试，不等退避",
              PollEdgePolicy.AdoptDue(connected, "sub-c", "sub-b", false,
                                      "sub-a", now, retryAt));
        Check("P4 回填: 读不出 ⇒ 不试",
              !PollEdgePolicy.AdoptDue(unknown, "sub-a", "sub-b", false, "", now, 0));
        Check("P4 回填: 切换窗口 ⇒ 让路",
              !PollEdgePolicy.AdoptDue(connecting, "sub-a", "sub-b", true, "", now, 0));
        Check("P4 回填: 已经一致 / 没有隧道 ⇒ 不试",
              !PollEdgePolicy.AdoptDue(connected, "sub-a", "sub-a", false, "", now, 0) &&
              !PollEdgePolicy.AdoptDue(connected, "", "sub-b", false, "", now, 0));

        // ③ 退避档：单调不减、封顶 30 分钟、首档不许回到"每 2 秒"。
        bool monotonic = true;
        long prev = 0;
        for (int streak = 1; streak <= 8; streak++)
        {
            long d = PollEdgePolicy.AdoptRetryDelayMs(streak);
            if (d < prev) monotonic = false;
            prev = d;
        }
        Check("P4 退避: 间隔单调不减", monotonic);
        Check("P4 退避: 首档 2 分钟（不再每 2 秒刷 Warn）",
              PollEdgePolicy.AdoptRetryDelayMs(1) == 2 * 60 * 1000L);
        Check("P4 退避: 封顶 30 分钟",
              PollEdgePolicy.AdoptRetryDelayMs(9) == 30 * 60 * 1000L);
    }

    // ── ★【1.0.157 · P1】切订阅：会重拨的支不再白等前台热重载 ──────────────

    /// <summary>
    /// P1 的判据表：<b>会重拨</b>的那一支（<c>TornDown</c>）跳过修改段的
    /// <c>ReloadActiveConfigAsync</c>；不重拨的支（<c>Refused</c> / <c>AlreadyTarget</c> /
    /// <c>NoSession</c> / <c>SessionStateUnknown</c>）照旧热重载。
    ///
    /// 为什么必须离线钉：这条判据写反的两种代价都不会自己报错 ——
    ///   · 把 TornDown 判成"要热重载"：切换慢回 21 s（实测 01:20:55→01:21:16），
    ///     其中 10 s 是那次注定被重拨覆盖的 <c>PUT /configs</c>；
    ///   · 把不重拨的支判成"跳过"：新订阅正文落了盘却没有热重载，而隧道又没被拆，
    ///     用户看到的是"切了订阅但节点/规则没变"（这条更糟，所以三支必须逐支断言）。
    /// ★ <c>Refused</c> 在 <c>VpnSession.SwitchSubscriptionAsync</c> 里根本到不了修改段
    ///   （拆不干净就整段停手），但判据仍要求它"保留"：出口一旦重排，语义不能靠位置来保证。
    /// </summary>
    private static void SwitchReloadPolicyShapes157()
    {
        Check("P1: TornDown（会重拨）⇒ 跳过修改段的前台热重载",
              !SwitchReloadPolicy.NeedsForegroundReload(VpnProfileSetup.SwitchSeat.TornDown));
        Check("P1: Refused（整段停手、不重拨）⇒ 必须保留热重载判据",
              SwitchReloadPolicy.NeedsForegroundReload(VpnProfileSetup.SwitchSeat.Refused));
        Check("P1: AlreadyTarget（已在目标订阅、不重拨）⇒ 必须保留热重载",
              SwitchReloadPolicy.NeedsForegroundReload(VpnProfileSetup.SwitchSeat.AlreadyTarget));
        // 另两支同样不重拨：不能因为"顺手"就把它们也划进跳过支。
        Check("P1: NoSession（没有会话可重拨）⇒ 保留热重载",
              SwitchReloadPolicy.NeedsForegroundReload(VpnProfileSetup.SwitchSeat.NoSession));
        Check("P1: SessionStateUnknown（读不出、不重拨）⇒ 保留热重载",
              SwitchReloadPolicy.NeedsForegroundReload(VpnProfileSetup.SwitchSeat.SessionStateUnknown));
    }

    // ── ★【1.0.157 · P3】连接列表的 UI 签名 ────────────────────────────

    /// <summary>
    /// 旧签名只比 <c>Connections.Count</c>：条数不变、但换了一条连接（或同一位置换了目标/链路）
    /// 时签名相同 ⇒ <c>MainComponent</c> 不调用 <c>_setSnap</c> ⇒ 连接页停在旧内容。
    /// 这一组把"条数不变但内容变"的四列（Id / Network / Target / Chain）逐列钉住，
    /// 同时钉住"字节数不进签名"（否则每拍都在变，整页重渲染，正好是槽位化要避免的）。
    /// </summary>
    private static void KernelSignatureShapes157()
    {
        var providers = Array.Empty<MihomoController.ProviderInfo>();

        KernelView.Snapshot Make(IReadOnlyList<KernelView.Conn> conns) => new(
            true, "", "rule", "info", "",
            Array.Empty<KernelView.Group>(), conns, providers);

        var a = new KernelView.Conn("id-1", "api.example.com", "节点 A", 0, 0, "tcp");
        var b = new KernelView.Conn("id-2", "cdn.example.com", "节点 B", 0, 0, "udp");

        string baseSig = KernelSignature.Build(Make(new[] { a, b }));
        Check("P3 签名: 同一份连接列表 ⇒ 签名相同",
              KernelSignature.Build(Make(new[] { a, b })) == baseSig);

        // 条数不变、内容变：四列各变一次，签名都必须跟着变。
        Check("P3 签名: 条数不变但 Id 变 ⇒ 签名必须变",
              KernelSignature.Build(Make(new[]
              {
                  new KernelView.Conn("id-9", "api.example.com", "节点 A", 0, 0, "tcp"), b
              })) != baseSig);
        Check("P3 签名: 条数不变但 Target 变 ⇒ 签名必须变",
              KernelSignature.Build(Make(new[]
              {
                  new KernelView.Conn("id-1", "api2.example.com", "节点 A", 0, 0, "tcp"), b
              })) != baseSig);
        Check("P3 签名: 条数不变但 Chain 变 ⇒ 签名必须变",
              KernelSignature.Build(Make(new[]
              {
                  new KernelView.Conn("id-1", "api.example.com", "节点 C", 0, 0, "tcp"), b
              })) != baseSig);
        Check("P3 签名: 条数不变但 Network 变 ⇒ 签名必须变",
              KernelSignature.Build(Make(new[]
              {
                  new KernelView.Conn("id-1", "api.example.com", "节点 A", 0, 0, "udp"), b
              })) != baseSig);
        Check("P3 签名: 条数不变但顺序变 ⇒ 签名必须变",
              KernelSignature.Build(Make(new[] { b, a })) != baseSig);

        Check("P3 签名: 条数变 ⇒ 签名必须变",
              KernelSignature.Build(Make(new[] { a })) != baseSig);

        // 字节数刻意不进签名：只变 Upload/Download 时必须仍是同一签名。
        Check("P3 签名: 只变上下行字节 ⇒ 签名不变（不按每拍整页重渲染）",
              KernelSignature.Build(Make(new[]
              {
                  new KernelView.Conn("id-1", "api.example.com", "节点 A", 999, 888, "tcp"),
                  new KernelView.Conn("id-2", "cdn.example.com", "节点 B", 777, 666, "udp")
              })) == baseSig);
    }

    // ── ★【1.0.157 · P6】revision 按"开始顺序"取号 ─────────────────────

    /// <summary>
    /// 取号从"读完时"挪到"读开始时"：同一拍里若 A 先开始、B 后开始，而 B 先读完落地，
    /// A 晚读完回来时拿到的号必须<b>更小</b>，于是 <c>StatusChannel.Accept</c> 丢掉它，
    /// 不会用更旧的数据覆盖 B（1.0.141 的 Accept 只认严格更新的 revision）。
    /// 这里用真实的 <c>NextRevision</c> 与 <c>Project</c> 复刻这条时序 ——
    /// 装机上要撞出"先开始后完成"只能靠 3 秒轮询与慢端点，离线能把顺序直接排出来。
    /// </summary>
    private static void RevisionStartOrderShapes157()
    {
        DateTimeOffset t0 = new DateTimeOffset(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);
        StatusChannel.SubscriptionRef sub =
            StatusChannel.MakeSubscription("sub-a", "星链机场", t0);
        StatusChannel.PlatformReading connected =
            StatusChannel.ReadPlatform("Connected", "sub-a", "Nekovia", true);

        // A 先开始读，B 后开始读 ⇒ B 的票更大（"开始顺序"）。
        long revA = StatusChannel.NextRevision();
        long revB = StatusChannel.NextRevision();
        Check("P6: 后开始的那一轮拿到更大的 revision（取号是开始顺序）", revB > revA);

        StatusChannel.Snapshot sa =
            StatusChannel.Project(connected, null, sub, revA, t0, 1000, "e1");
        StatusChannel.Snapshot sb =
            StatusChannel.Project(connected, null, sub, revB, t0, 2000, "e1");

        // 乱序：B（后开始）先读完并落地；A（先开始）晚回来 —— 必须被丢弃。
        Check("P6: 后开始的 B 先落地 ⇒ 接受", StatusChannel.Accept(null, sb));
        Check("P6: 先开始但后完成的 A 回来 ⇒ 丢弃，不覆盖 B 的更新数据",
              !StatusChannel.Accept(sb, sa));

        // 对照：若沿用"完成顺序"取号（A 晚完成 ⇒ 拿到更大的号），Accept 会收下它 ——
        // 这正是 P6 要消灭的覆盖路径。
        Check("P6 对照: 完成顺序取号时迟到的 A 会被接受（旧行为的危害）",
              StatusChannel.Accept(sb, sa with { Revision = revB + 1 }));
    }

    // ── ★【1.0.158 · Docs/91 §五 A】「为安装更新退出宿主」的一次性请求 ────

    /// <summary>
    /// 【1.0.158 · §五 A】<c>quit-request.txt</c> 的判读。
    /// 现场：断开后平台只把 vpnClient 宿主<b>挂起</b>，而 <c>QuitForUpdate</c> ③ 段等的是 pid 消失
    ///   （<c>OpenProcess</c> 对挂起进程照样成功）⇒ 按钮永远回"宿主仍在运行，请稍等再点一次"。
    ///   官方对"挂起多久会被终止"没有任何承诺，所以出路只有让<b>宿主自己</b> Exit；
    ///   而"该退"这个决定是 UI 做的 ⇒ 中间那份握手必须双向可靠：
    ///   漏判 = 按钮继续堵死；误判 = 宿主在用户毫无预期的时刻自我消失，
    ///   单入口形态下更是 UI 直接自杀在 ②③ 判完之前。两种后果装机都只表现为一句话，只能离线钉。
    /// </summary>
    private static void QuitRequestShapes158()
    {
        var t0 = new DateTime(2026, 11, 11, 12, 0, 0);
        const int uiPid = 4000;
        const int hostPid = 7516;
        string fresh = QuitRequestRecord.Format(uiPid, t0, "1.0.158.0");

        Check("退出请求: 新鲜且来自别的进程 ⇒ 放行宿主自退",
              QuitRequestRecord.Evaluate(fresh, hostPid, t0.AddSeconds(5)) == QuitRequestVerdict.Requested,
              fresh.Replace("\r\n", "|"));

        // TTL 上界内外各一分钟之差，就是"退"与"不退"。跨过 20s 的等收尾上限是硬要求
        //（GracefulTeardown.WaitSeconds=20），所以这里量两端。
        Check("退出请求: 恰好 TTL 上界 ⇒ 仍放行；超一秒 ⇒ 过期不放行",
              QuitRequestRecord.Evaluate(fresh, hostPid,
                  t0.AddSeconds(QuitRequestRecord.TtlSeconds)) == QuitRequestVerdict.Requested &&
              QuitRequestRecord.Evaluate(fresh, hostPid,
                  t0.AddSeconds(QuitRequestRecord.TtlSeconds + 1)) == QuitRequestVerdict.Expired);
        Check("退出请求: TTL 必须盖住等收尾的上限（20 s）+ 平台调度余量，否则请求自己先过期",
              QuitRequestRecord.TtlSeconds > GracefulTeardownWaitSeconds + 10,
              $"Ttl={QuitRequestRecord.TtlSeconds}");

        // 单入口形态：写请求的那个进程就是宿主。这条判据与清单形状无关，是 IsPluginHost 之外的第二道闸。
        Check("退出请求: 写入者就是本进程 ⇒ Self（绝不据此自杀）",
              QuitRequestRecord.Evaluate(fresh, uiPid, t0.AddSeconds(1)) == QuitRequestVerdict.Self);

        // 时钟倒挂（改系统时间 / NTP 回拨）：未来的时间戳不许读成"新鲜"。
        Check("退出请求: 时间戳来自未来 ⇒ 按过期处置（不猜时钟，宁可什么都不做）",
              QuitRequestRecord.Evaluate(fresh, hostPid, t0.AddSeconds(-1)) == QuitRequestVerdict.Expired);

        // 角色：只有 UI 写的才算请求。宿主自己写的、旧格式（没有 Role）一律不认。
        Check("退出请求: Role 不是 UI（含无 Role 的旧文件）⇒ None",
              QuitRequestRecord.Evaluate(
                  "Role=Plugin\r\nTime=2026-11-11 12:00:00.000\r\nPid=4000\r\n",
                  hostPid, t0.AddSeconds(1)) == QuitRequestVerdict.None &&
              QuitRequestRecord.Evaluate(
                  "Time=2026-11-11 12:00:00.000\r\nPid=4000\r\n",
                  hostPid, t0.AddSeconds(1)) == QuitRequestVerdict.None);

        Check("退出请求: 缺 / 坏 / 零 Pid ⇒ None（认不出请求者就无法判是不是自己）",
              QuitRequestRecord.Evaluate("Role=UI\r\nTime=2026-11-11 12:00:00.000\r\n", hostPid, t0)
                  == QuitRequestVerdict.None &&
              QuitRequestRecord.Evaluate("Role=UI\r\nPid=abc\r\n", hostPid, t0) == QuitRequestVerdict.None &&
              QuitRequestRecord.Evaluate("Role=UI\r\nPid=0\r\n", hostPid, t0) == QuitRequestVerdict.None);

        Check("退出请求: 空文本 / null / 只有空白 ⇒ None（普通断开，行为与改动前逐字一致）",
              QuitRequestRecord.Evaluate("", hostPid, t0) == QuitRequestVerdict.None &&
              QuitRequestRecord.Evaluate(null, hostPid, t0) == QuitRequestVerdict.None &&
              QuitRequestRecord.Evaluate("   \r\n ", hostPid, t0) == QuitRequestVerdict.None);

        Check("退出请求: Time 读不出来 ⇒ 过期处置（不凭一份不知道多旧的请求杀进程）",
              QuitRequestRecord.Evaluate("Role=UI\r\nTime=昨天\r\nPid=4000\r\n", hostPid, t0)
                  == QuitRequestVerdict.Expired);

        // 落盘格式：Time 必须是不变文化。用当前区域格式写，中文系统上读回来就是"永远过期"。
        DateTime written = default;
        bool roundTrip = DateTime.TryParse(
            SessionLiveRecord.Field(fresh, "Time"),
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out written);
        Check("退出请求: Format 三件套齐全 + Time 用不变文化（跨语言往返不丢）",
              roundTrip && written == t0 &&
              fresh.Contains("Role=" + QuitRequestRecord.RequesterRole) &&
              fresh.Contains($"Pid={uiPid}") && fresh.Contains("Version=1.0.158.0"),
              fresh.Replace("\r\n", "|"));
    }

    /// <summary>
    /// ★【Docs/96 · A 臂】顶层 <c>interface-name</c> 的装配形状（离线能钉的全部）。
    ///
    /// 【为什么这组判据值得存在】mihomo <c>executor.ApplyConfig</c> <b>无条件</b>执行
    ///   <c>dialer.DefaultInterface.Store(general.Interface)</c>：配置里缺这一格 = 空串 =
    ///   把启动前绑好的物理出口清掉。于是"这一行到底写没写进去、写成什么形状"直接决定
    ///   数据面走物理卡还是落回隧道；而它错了在本机只表现为"国内网站全死"，看不出根因。
    ///   ★ 真机上"选的这张卡对不对"离线钉不了，那一条由 <c>Egress=…</c> 与
    ///   <c>PATCH interface-name</c> 的日志证明（96 篇 §5.4）。
    /// </summary>
    private static void InterfaceNameShapes96()
    {
        const string Pool6 = "fdfe:dcba:9876::/64";
        const string Head = "mode: rule\nmixed-port: 7890\n";

        static bool HasLine(string yaml, string exact)
        {
            foreach (string l in yaml.Replace("\r\n", "\n").Split('\n'))
                if (l == exact) return true;
            return false;
        }

        // ① 有名字 ⇒ 顶层补一行，值带双引号（引号是为了带空格/非 ASCII 的友好名不拆行）
        string a0 = KernelConfig.Transform(Head, null, null, 0, Pool6, out _, out _, "WLAN");
        Check("iface-name: 顶层补 interface-name（带引号）",
              HasLine(a0, "interface-name: \"WLAN\""), a0.Replace("\n", "|"));

        // ② ★ 顶层两行必须一起落地：旧写法"改一格就 return"，改完 ipv6 就把这一行跳过
        string a1 = KernelConfig.Transform(Head, null, null, 1, Pool6, out _, out _, "WLAN");
        Check("iface-name: ipv6 与 interface-name 同时落地",
              HasLine(a1, "ipv6: false") && HasLine(a1, "interface-name: \"WLAN\""),
              a1.Replace("\n", "|"));

        // ③ 出口没确定（降级口）⇒ 一个字节不加；让 Go 退回枚举，而不是拿空串冒充"已绑定"
        string a2 = KernelConfig.Transform(Head, null, null, 0, Pool6, out _, out _, "");
        Check("iface-name: 未确定出口 ⇒ 不写这一格",
              !a2.Contains("interface-name", StringComparison.Ordinal), a2.Replace("\n", "|"));

        // ④ 幂等：同一份出口再改写一次，不许出现第二行、也不许把引号改掉
        string a3 = KernelConfig.Transform(a0, null, null, 0, Pool6, out _, out _, "WLAN");
        Check("iface-name: 同值幂等（不重复插入）", a3 == a0, a3.Replace("\n", "|"));

        // ⑤ 带空格的友好名：引号必须包住整串，否则 YAML 会把一行读成两截
        string a4 = KernelConfig.Transform(Head, null, null, 0, Pool6, out _, out _, "以太网 2");
        Check("iface-name: 带空格的友好名不拆行",
              HasLine(a4, "interface-name: \"以太网 2\""), a4.Replace("\n", "|"));

        // ⑥ 订阅原文已有一格：同值认下（不改写），不同值钉成本次出口
        string subSame = Head + "interface-name: WLAN\n";
        string a5 = KernelConfig.Transform(subSame, null, null, 0, Pool6, out _, out _, "WLAN");
        Check("iface-name: 订阅原文同值（无引号）⇒ 认下不改",
              HasLine(a5, "interface-name: WLAN"), a5.Replace("\n", "|"));

        string subOther = Head + "interface-name: \"以太网\"\n";
        string a6 = KernelConfig.Transform(subOther, null, null, 0, Pool6, out _, out _, "WLAN");
        Check("iface-name: 订阅原文是别的卡 ⇒ 钉成本次出口",
              HasLine(a6, "interface-name: \"WLAN\"") && !a6.Contains("\"以太网\"", StringComparison.Ordinal),
              a6.Replace("\n", "|"));
    }

    // ── ★【1.0.170 · 复审加固】REST 控制器 / 监听面 / 高危顶层键锁定与剥离 ────

    private static void ControllerExposureLockShapes170()
    {
        static bool HasLine(string text, string exact) =>
            text.Replace("\r\n", "\n").Split('\n').Any(l => l == exact);

        const string Pool6 = "fdfe:dcba:9876::/64";
        const string Body = "proxy-groups:\n  - name: A\n    type: select\n    proxies:\n      - DIRECT\n";

        // ① 缺省补回环控制器与 allow-lan: false，且不凭空插入 bind-address
        string bare = KernelConfig.Transform("mode: rule\n" + Body, null, null, 0, Pool6, out _, out _);
        Check("1.0.170 控制器锁: 缺省补 external-controller=\"127.0.0.1:9090\" 与 allow-lan: false",
              HasLine(bare, "external-controller: \"127.0.0.1:9090\"") &&
              HasLine(bare, "allow-lan: false") &&
              !bare.Contains("bind-address", StringComparison.Ordinal),
              bare.Replace("\n", "|"));

        // ② 订阅企图暴露局域网/全网卡时被强制改写回环
        string exposed =
            "mode: rule\n" +
            "external-controller: 0.0.0.0:9090\n" +
            "allow-lan: true\n" +
            "bind-address: \"*\"\n" +
            Body;
        string locked = KernelConfig.Transform(exposed, null, null, 0, Pool6, out _, out _);
        Check("1.0.170 控制器锁: 0.0.0.0:9090 / allow-lan: true / bind-address: '*' 均强制回环",
              HasLine(locked, "external-controller: \"127.0.0.1:9090\"") &&
              HasLine(locked, "allow-lan: false") &&
              HasLine(locked, "bind-address: \"127.0.0.1\"") &&
              !locked.Contains("0.0.0.0:9090", StringComparison.Ordinal) &&
              !locked.Contains("allow-lan: true", StringComparison.Ordinal) &&
              !locked.Contains("bind-address: \"*\"", StringComparison.Ordinal),
              locked.Replace("\n", "|"));

        // ③ 块写法/空值 external-controller 也被强改为标量并删子行
        string blockCtrl =
            "mode: rule\n" +
            "external-controller:\n" +
            "  host: 0.0.0.0\n" +
            "  port: 9090\n" +
            Body;
        string blockLocked = KernelConfig.Transform(blockCtrl, null, null, 0, Pool6, out _, out _);
        Check("1.0.170 控制器锁: 块写法 external-controller 被强制覆盖且子行移除",
              HasLine(blockLocked, "external-controller: \"127.0.0.1:9090\"") &&
              !blockLocked.Contains("host: 0.0.0.0", StringComparison.Ordinal) &&
              !blockLocked.Contains("port: 9090", StringComparison.Ordinal),
              blockLocked.Replace("\n", "|"));

        // ④ 高危替代暴露键（TLS / Unix / Pipe / CORS 多行块 / external-ui / external-ui-url）全剥离
        string extraKeys =
            "mode: rule\n" +
            "external-controller-tls: 0.0.0.0:9443\n" +
            "external-controller-unix: /tmp/mihomo.sock\n" +
            "external-controller-pipe: \\\\.\\pipe\\mihomo\n" +
            "external-controller-cors:\n" +
            "  allow-origins:\n" +
            "    - '*'\n" +
            "  allow-private-network: true\n" +
            "external-ui: ui\n" +
            "external-ui-url: https://example.com/ui.zip\n" +
            Body;
        string stripped = KernelConfig.Transform(extraKeys, null, null, 0, Pool6, out _, out _);
        Check("1.0.170 控制器锁: TLS/Unix/Pipe/CORS/external-ui 高危顶层键及其子块全移除",
              !stripped.Contains("external-controller-tls", StringComparison.Ordinal) &&
              !stripped.Contains("external-controller-unix", StringComparison.Ordinal) &&
              !stripped.Contains("external-controller-pipe", StringComparison.Ordinal) &&
              !stripped.Contains("external-controller-cors", StringComparison.Ordinal) &&
              !stripped.Contains("allow-origins", StringComparison.Ordinal) &&
              !stripped.Contains("allow-private-network", StringComparison.Ordinal) &&
              !stripped.Contains("external-ui", StringComparison.Ordinal),
              stripped.Replace("\n", "|"));

        // ⑤ 幂等性：再次 Transform 不产生重复行
        string twice = KernelConfig.Transform(locked, null, null, 0, Pool6, out _, out _);
        Check("1.0.170 控制器锁: 同输入幂等", twice == locked, twice.Replace("\n", "|"));
    }

    /// <summary>
    /// <c>GracefulTeardown.WaitSeconds</c> 的副本。夹具 link 的是纯数据文件，
    /// <c>GracefulTeardown</c> 整个带 WinRT，拉不进来 —— 但"退出请求的 TTL 必须盖得住等收尾的上限"
    /// 这一条判据值得钉：它漂了就是"请求自己先过期"，装机上表现为按钮又回到永远等不到。
    /// 现抄现比，改动时这里会红。
    /// </summary>
    private const int GracefulTeardownWaitSeconds = 20;
}
