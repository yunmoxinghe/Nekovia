// 命令表 —— 本文件是 clashuwp-cli 里「有哪些命令、每条能不能随手发」的<b>唯一</b>答案。
//
// 【为什么要把它单独抽出来，而且一份表喂三个用途】
//   旧版只有一段写死在 Usage() 里的一行字符串，和主应用 DebugCommandLoop 的注释各说各话。
//   结果是：不知道命令的人（包括 AI）必须先去读 app 源码才敢下发，
//   而下发错了要到 app 的日志里才发现错了 —— 一次来回。
//   现在 --help / --commands json / 本地参数校验 / 危险命令闸门 <b>全部读这同一张表</b>：
//   加一条命令只需要在 Commands[] 里加一项，四处自动跟上，不会漂。
//
// 【危险分级是这张表的核心，不是注释】
//   read  = 纯读，任何时候都能发，不留副作用；
//   state = 改内核运行态或改订阅文件，不动隧道、不重装包，但会改变"下一次连接走哪个节点"；
//   tunnel= 会拨号/拆隧道/改系统 VPN profile —— 一旦失败就是整机断网。
//   ⇒ tunnel 级里除 disconnect 以外都要求 --force（见 NeedsForce）。
//     disconnect 刻意不拦：它是把网络还回去的<b>逃生口</b>，
//     给逃生口加闸门 = 断网时远程恢复也做不了，那正是 Docs/08 §10.10 付过的学费。
//
// 【口径必须与主应用一致】服务端 DebugCommandLoop.ExecuteAsync 才是命令的真身，
//   这张表只做"透传前的说明书 + 明显笔误的本地拦截"，<b>不</b>在服务端之外再造一套语义。
//
// 【这张表同时是给 AI 读的接口，所以把"猜到会踩"的三件事显式写出来】
//   1. 匹配方式：服务端把整行小写后 switch，bind/mode/delay/select/connections/logtail/
//      reload/profiles/sub* 这些用的是 <b>StartsWith</b> —— 名字多打一个字母不是"未知命令"，
//      而是"落到语义不同的那一条且参数为空"（实测 `bindx` 会被当成 bind + 空参 ⇒ 清空出站绑卡）。
//      见 <see cref="PrefixMatched"/>，help 与 --json 都把它吐出去。
//   2. 退出码 0 只代表"服务端答了"，不代表"动作成了"：App.cs 只在抛异常时才走 error 通道，
//      connect/disconnect 失败的正常形态是<b>退出码 0 + 一段失败原文</b>。所以机器要判成败
//      就读 --json 的 answered/text，别把 exit=0 读成已连接。见 <see cref="ExitCodeNote"/>。
//   3. 本地元命令（doctor/guard/selftest/list/help/commands/version）不在透传表里，
//      只吐 Commands[] 的 --json 会让 AI 以为它们不存在。见 <see cref="MetaCommands"/>。

using System.Text;

namespace ClashUWP.Cli;

internal enum Danger
{
    /// <summary>纯读：不碰隧道、不改 profile、不改内核运行态。</summary>
    Read,
    /// <summary>改运行态/落文件：不碰隧道，但会留下影响下一次连接的状态。</summary>
    State,
    /// <summary>碰隧道或系统 VPN profile：失败形态是整机断网。</summary>
    Tunnel,
}

internal sealed record CommandInfo(
    string Name,
    string Args,
    Danger Danger,
    string Summary,
    string[]? Aliases = null);

internal static class CommandCatalog
{
    /// <summary>
    /// 与主应用 DebugCommandLoop 的命令表逐条对齐。
    /// 顺序即 --help 的分组顺序：读 → 改运行态 → 碰隧道。
    /// </summary>
    public static readonly CommandInfo[] Commands =
    [
        // ── 纯读 ────────────────────────────────────────────────────────
        new("snapshot", "", Danger.Read,
            "与界面同一份结构化状态快照（phase/quality/kernelReachable/结构化 failure/订阅）。" +
            "★ 这是状态类输出的唯一来源：脚本别从 status 的原文里嗅判据；" +
            "退出码按 failure 分类：11 没配置 / 12 需用户处理 / 13 可重试 / 14 冲突 / 15 不支持 / 16 内部问题"),
        new("status", "", Danger.Read,
            "内核运行态三要素：mode / 日志级别 / 出站绑卡"),
        new("groups", "", Danger.Read,
            "列出可切换的组与成员（含最近一次测速）—— 选节点前必看，组名是中文、节点名带 emoji，靠猜必错"),
        new("conf", "", Danger.Read,
            "内核当前生效的配置 dump"),
        new("controller", "", Danger.Read,
            "REST 控制器(127.0.0.1:9090)可达性探针"),
        new("logs", "", Danger.Read,
            "内核日志尾部 12 行"),
        new("logtail", "[app|plugin|sessions] [行数]", Danger.Read,
            "读滚动日志尾部：app=前台，plugin=vpnClient 后台任务(数据面现场)，sessions=会话事件流"),
        new("timeline", "[分钟] [行数] [-all] [-hb]", Danger.Read,
            "三份日志合并到一根时间轴（S=会话事件 A=前台 P=插件），默认最近 30 分钟/200 行；" +
            "★看 828『平台拆了但插件没收到 Disconnect』只能这样读：分开读两份永远拼不出 Suspending 与断开谁先"),
        new("sub", "", Danger.Read,
            "当前生效订阅的元信息(节点/规则/组/协议)",
            ["subscription"]),
        new("sublist", "", Danger.Read,
            "列出全部订阅 profile，▶ = 当前生效"),
        new("profiles", "", Danger.Read,
            "列出本包名下的系统 VPN profile(名称/subId/是否进系统UI/状态)"),
        new("appsplit", "", Danger.Read,
            "读 LocalState 当前应用分流名单，并显示它即将生成的 PROCESS-NAME/PROCESS-PATH 规则"),
        new("appsplit-probe", "", Danger.Read,
            "只读复刻内核找进程的 TcpTable/OpenProcess/QueryFullProcessImageName 三步；不拨号、不改配置"),
        new("dns", "", Danger.Read,
            "读 DNS 覆盖：dns-config.txt 里几项会被应用、几行被拒、总闸 dnsConfig 开没开、上一条会话实际覆盖了什么，外加白名单键"),
        new("ipv6", "[0|1|2]", Danger.State,
            "不带参=读 IPv6 档位（磁盘值/前台现值/三档语义与生效边界）；带参=写 settings.txt 的 ipv6 键。" +
            "★越界值服务端当场拒（不悄悄归一成默认档）。不碰隧道：换隧道的 v6 地址与 include 路由要断开再连，reload 只换内核配置那一半"),
        new("dns-set", "<key> <value>", Danger.State,
            "新增或替换一条 DNS 覆盖（键必须在白名单里、值逐键校验对着 mihomo parseDNS 的硬错误；" +
            "★白名单不在本 CLI 抄第二份，先跑 dns 看服务端那份，名单外的键由服务端当场拒）。" +
            "按模型重写整份文件，手写注释不保留；要 reload 才影响正在跑的内核"),
        new("dns-del", "<key>", Danger.State,
            "删掉一条 DNS 覆盖，回到“这一项不改内核配置”。要 reload 才影响正在跑的内核"),
        new("dns-clear", "", Danger.State,
            "清掉全部 DNS 覆盖（写一份只有说明头的文件）。本来就空则不落盘。要 reload 才影响正在跑的内核"),
        new("appsplit-add", "<name|path> <标识> [DIRECT|REJECT]", Danger.State,
            "往应用分流名单追加一条：name=进程名(chrome.exe)，path=可执行文件全路径（里面可以有空格，" +
            "末尾那个词只有正好是 DIRECT/REJECT 才当去向，缺省 DIRECT）。★带空格的全路径原样写、不要加引号（引号会进名单）；同名进程已有规则时当场拒" +
            "（内核首条命中即停，第二条永远不命中）；要 reload 才注进正在跑的配置"),
        new("appsplit-del", "<标识>", Danger.State,
            "按进程名/全路径删掉名单里的规则（大小写不敏感，命中几条删几条）。要 reload 才注进正在跑的配置"),
        new("appsplit-clear", "", Danger.State,
            "清空整份应用分流名单（原文会报“清掉 N 条”）。要 reload 才注进正在跑的配置"),

        // ── 改运行态 ────────────────────────────────────────────────────
        new("delay", "[节点名]", Danger.State,
            "让内核立刻拨一次该节点并原样带回结果 —— 看「拨号死在哪一步」最短的路"),
        new("connections", "[kill <id>|kill-all]", Danger.State,
            "不带参数=列出活动连接(目标/链路/流量)；kill 强断指定连接或全部",
            ["conn"]),
        new("select", "<组名> <节点名>", Danger.State,
            "切换节点。★组名和节点名都可以带空格：服务端拿本次 /proxies 的组名做最长前缀匹配还原(组,节点)，" +
            "匹配不上才退回按第一个空格切；只有一个组时可只写节点名。大小写敏感，先跑 groups 抄确切名字"),
        new("mode", "<rule|global|direct>", Danger.State,
            "运行时改分流模式，即时生效，不动 config.yaml、不重装包"),
        new("bind", "<网卡名|->", Danger.State,
            "运行时改出站绑定网卡(“bind -”=清空)。大小写敏感：wlan 会被判成找不到网卡"),
        new("reload", "[配置绝对路径]", Danger.State,
            "热重载内核配置(PUT /configs?force=true)。内核常驻 ⇒ 改了磁盘文件不 reload 就不生效且不报错"),
        new("subfetch", "<URL>", Danger.State,
            "按 URL 拉订阅、落成 profile 并设为生效。「不碰隧道」，但要 reload 才影响正在跑的内核",
            ["fetch"]),
        new("subupdate", "", Danger.State,
            "按当前生效 profile 的 URL 重拉一次",
            ["update"]),
        new("subdel", "<id>", Danger.State,
            "删一份 profile(不允许删当前生效的那条)"),

        // ── 碰隧道 ──────────────────────────────────────────────────────
        new("connect", "[订阅id]", Danger.Tunnel,
            "拨号：不带参=连基础 profile，带参=连该订阅专属系统 profile(等价于在快速设置里点那条订阅)。慢，可能几十秒"),
        // ★【1.0.86 · Docs/36 A 案】级别从 state 提到 tunnel，并挪进本分组：
        //   已连接时 subuse 不再只是"复制到 config.yaml"，它会先断旧订阅的 profile 会话、
        //   等收尾收干净，再拨新订阅那条 —— 失败形态和其它 tunnel 命令一样是整机断网。
        //   留在 state 里就是让自动化可以不带 --force 悄悄换隧道，正是 memory
        //   「Never hog the machine's network」要防的那类事。
        new("subuse", "<id>", Danger.Tunnel,
            "切到某份 profile：复制 config.yaml + 热重载 + 把隧道会话串行切到该订阅的 profile(已连接时会先断再拨)。先用 sublist 拿 id",
            ["subswitch"]),
        new("disconnect", "", Danger.Tunnel,
            "拆隧道、把网络还给物理网卡 —— 这是兜底逃生口，本 CLI 不要求 --force"),
        new("recreate", "", Danger.Tunnel,
            "删旧+新建主 VPN profile 并回读验证。会先走 GracefulTeardown 那道闸，收不干净就拒绝删除"),
        new("probe", "", Danger.Tunnel,
            "建临时 profile 逐臂试连(数据面取证)。会真的拨号，跑完自删 —— 别在网络敏感时刻发"),
    ];

    /// <summary>
    /// tunnel 级里<b>需要 --force</b> 的命令。
    /// disconnect 不在这里：它是恢复网络的出口，拦它等于把断网时的远程自救也锁死。
    /// ★【1.0.86】加 <c>subuse</c>：它现在会断旧会话再拨新会话（Docs/36 A 案），
    ///   和 connect 同属"发起拨号"，不能因为名字里带 sub 就当成改文件。
    /// </summary>
    private static readonly string[] ForcedCommands = ["connect", "recreate", "probe", "subuse"];

    public static bool NeedsForce(string name) => ForcedCommands.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 服务端用 <c>StartsWith</c> 匹配的家族（现读 <c>DebugCommandLoop.ExecuteAsync</c> 的 case 标签）。
    /// 【为什么要单独列出来】这是"名字打错"唯一会<b>改变动作</b>而不是只报错的路径：
    ///   <c>bindx</c> 命中 bind 且参数为空 ⇒ 清空出站绑卡；<c>reloadx</c> 命中 reload 且走默认配置路径。
    ///   而 <c>statusx</c> / <c>connectx</c> 这类（含只认 "connect " 带空格的）落到 default，只是未知命令。
    /// 注：connect / conn / update / sub / subscription / disconnect / recreate / probe / controller /
    ///   conf / groups / logs / appsplit / appsplit-probe / status 是整词匹配，不在这个名单里。
    /// </summary>
    private static readonly string[] PrefixMatched =
    [
        "bind", "mode", "delay", "select", "connections", "logtail", "reload", "profiles",
        "subfetch", "fetch", "subupdate", "sublist", "subuse", "subswitch", "subdel",
    ];

    /// <summary>
    /// 服务端怎么匹配这条命令名：<c>prefix</c> = StartsWith（多打字母会被吞成这条命令且参数为空），
    /// <c>exact</c> = 整词相等（多打字母落到 default，只是未知命令）。
    /// </summary>
    public static string MatchOf(string name) =>
        PrefixMatched.Contains(Canonical(name), StringComparer.OrdinalIgnoreCase) ? "prefix" : "exact";

    /// <summary>
    /// 这个名字会不会被服务端的某个前缀匹配吞掉、落到<b>另一条</b>命令上？
    /// 返回那条命令的主名，不会被吞则返回 null。只对本表未登记的名字有意义。
    /// </summary>
    public static string? PrefixOwner(string name)
    {
        if (Find(name) is not null) return null;
        string lower = name.ToLowerInvariant();
        return PrefixMatched
            .Where(p => lower.Length > p.Length && lower.StartsWith(p, StringComparison.Ordinal))
            .OrderByDescending(p => p.Length)
            .Select(p => Canonical(p))
            .FirstOrDefault();
    }

    /// <summary>
    /// 拼写建议：编辑距离 ≤2，或"服务端会把它前缀吞成 X"（见 <see cref="PrefixOwner"/>）。
    /// 【为什么要给这个】未登记的名字走的是 fail-closed（要 --force），
    ///   但 AI 拿到"不认识"三个字只会再猜一次；把最接近的两三个名字摊出来，一轮就收敛。
    /// </summary>
    public static string[] Suggest(string name, int max = 3)
    {
        string lower = name.ToLowerInvariant();
        var scored = new List<(int Distance, string Name)>();
        foreach (CommandInfo c in Commands)
        {
            int d = new[] { c.Name }.Concat(c.Aliases ?? [])
                         .Min(a => EditDistance(lower, a.ToLowerInvariant()));
            scored.Add((d, c.Name));
        }
        string? owner = PrefixOwner(name);
        if (owner is not null) scored.Add((1, owner));
        return scored.Where(x => x.Distance <= 2)
                     .OrderBy(x => x.Distance)
                     .Select(x => x.Name)
                     .Distinct()
                     .Take(max)
                     .ToArray();
    }

    /// <summary>Levenshtein，两行滚动数组——名字就十几个字符，不值得引库。</summary>
    private static int EditDistance(string a, string b)
    {
        int[] prev = new int[b.Length + 1];
        int[] cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1),
                                  prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>
    /// 本地元命令：不透传给主应用，本进程自己答。
    /// 【为什么进表】只吐 <see cref="Commands"/> 的 --json 会让读它的人以为 doctor/guard 不存在，
    ///   而这两条恰恰是"不知道从哪开始"时的第一跳。级别一律 Read：元命令不碰隧道，
    ///   guard 内部那条 disconnect 是它自己的兜底方向（只拆不建），不在这里重复授权。
    /// </summary>
    public static readonly CommandInfo[] MetaCommands =
    [
        new("help", "[命令名]", Danger.Read, "整份说明书；带名字就只讲那一条（级别/参数/是否要 --force）"),
        new("--commands", "", Danger.Read, "命令表；配 --json 出机器可读版（含危险分级、needsForce、匹配方式）"),
        new("--version", "", Danger.Read, "打印本 CLI 自己的版本（装机态取包身份，与 msix 版本号同源）"),
        new("--list", "", Danger.Read, "只打印主包 PFN 与已装版本；配 --json 出 {pfn,version,service}"),
        new("--selftest", "", Danger.Read, "只验本工具的 WinRT/AOT 四项投影，不发命令给主应用"),
        new("doctor", "[--offline] [--target <host|url>] [--method tcp|http] [--expect 204] " +
                      "[--probe-timeout 5] [--timeout 20]，配 --json 出阶段数组",
            Danger.Read, "六阶段逐级体检：包 → 通路 → 通道 → 内核 → profile → 数据面；全程只读"),
        new("guard", "<目标> [--method tcp|http|auto] [--port N] [--interval 15] [--fail-max 3] " +
                     "[--duration 900] [--then disconnect|none] [--expect 204] [--no-proxy] [--cmd-timeout 60]",
            Danger.Read, "连通性兜底：连续连不上就自动 disconnect 并退出。只拆不建；输出是单行 kv，不吃 --json"),
    ];

    /// <summary>全局开关（放在命令前后都认）。</summary>
    public static readonly string[] GlobalFlags =
    [
        "--pfn <PFN>", "--force", "--timeout <秒>", "--json",
    ];

    /// <summary>退出码 0 的确切含义——help 与 --json 共用这一句，不许两处各写一遍。</summary>
    public const string ExitCodeNote =
        "退出码 0 = 服务端已应答，不等于动作成功：主应用只在抛异常时走 error 通道，" +
        "connect/disconnect 失败的正常形态是 exit=0 + 一段失败原文。判成败读原文（或 --json 的 text 字段），" +
        "要确认隧道状态就再发一条 status/profiles。";

    /// <summary>
    /// 前缀族的只读视图 —— help 的那行说明、<c>--commands</c> 的尾巴、撞车判定共用同一份，
    /// 不在两处各抄一遍名单（1.0.89 对 <c>ForcedCommands</c> 认过的账，形状一模一样）。
    /// </summary>
    public static IReadOnlyList<string> PrefixMatchedNames => PrefixMatched;

    /// <summary>按主名或别名查命令；查不到返回 null。</summary>
    public static CommandInfo? Find(string name) =>
        Commands.FirstOrDefault(c =>
            c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            || (c.Aliases?.Contains(name, StringComparer.OrdinalIgnoreCase) ?? false));

    /// <summary>
    /// 查本地元命令（<c>help doctor</c> 要能答，不能回"不在命令表里"）。
    /// 名字里 &lt;c&gt;--&lt;/c&gt; 前缀可省：<c>help selftest</c> 与 <c>help --selftest</c> 同义。
    /// </summary>
    public static CommandInfo? FindMeta(string name)
    {
        string bare = name.StartsWith("--") ? name.Substring(2) : name;
        return MetaCommands.FirstOrDefault(m =>
            m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            || m.Name.Equals(bare, StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.Name.TrimStart('-'), bare, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 取命令级别。<b>未登记的名字一律按 Tunnel 处理</b> —— 这张表漏一条时
    /// 宁可多要一次 --force，也不能把"没见过的命令"当成安全的默认放行。
    /// </summary>
    public static Danger LevelOf(string name) => Find(name)?.Danger ?? Danger.Tunnel;

    /// <summary>命令名的规范写法（别名归一到主名）。</summary>
    public static string Canonical(string name) => Find(name)?.Name ?? name.ToLowerInvariant();

    public static string DangerTag(Danger d) => d switch
    {
        Danger.Read => "read",
        Danger.State => "state",
        _ => "tunnel",
    };

    /// <summary>
    /// 本地参数校验 —— 只挡「服务端一定会拒绝、或语义一定歧义」的形态。
    ///
    /// 【为什么不把校验做厚】真身是主应用的 ExecuteAsync，它在缺参/组名歧义时
    ///   会回一句带下一步的原文（例如 select 缺参就让你先跑 groups）。
    ///   在这边再写一套等价判定，等于把服务端的语义抄第二遍 —— 两份迟早漂，
    ///   漂了之后 CLI 会<b>拦掉一条本来合法</b>的命令，那比不校验更糟。
    /// 【这里拦的三类】① 枚举值写错(mode/bind 的取值是固定集合)；
    ///   ② 必填入参整体缺失；③ 目标 URL 明显不是 URL。都是零歧义的笔误。
    /// </summary>
    public static string? Validate(string name, string arg)
    {
        string trimmed = arg.Trim();

        // 零参命令带参：服务端拿"整行小写"去 switch，多带的词既不是参数也不被忽略 ——
        //   它把命令名变成 "status foo" 这种谁也认不出的串，落到 default 回一句未知命令。
        //   这属于零歧义的笔误，在这边拒掉比让对方读服务端原文快一轮。
        CommandInfo? zeroArg = Find(name);
        if (zeroArg is not null && zeroArg.Args.Length == 0 && trimmed.Length > 0)
            return $"「{zeroArg.Name}」不接受参数，收到的是“{trimmed}”。\n" +
                   $"  服务端按整行原文匹配命令名，多带的词会让它变成未知命令 —— 去掉参数：clashuwp-cli {zeroArg.Name}";

        switch (Canonical(name))
        {
            case "mode":
                if (trimmed.Length == 0)
                    return "mode 需要参数：mode rule | mode global | mode direct";
                if (!new[] { "rule", "global", "direct" }.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                    return $"mode 只认 rule/global/direct，收到“{trimmed}”";
                return null;

            case "bind":
                if (trimmed.Length == 0)
                    return "bind 需要参数：bind <网卡名>（清空用 bind -）。网卡友好名区分大小写，先看 groups/系统设置里的确切名字";
                return null;

            case "select":
                if (trimmed.Length == 0)
                    return "select 需要参数：select <组名> <节点名>（只有一个组时可只写节点名）。先跑 groups 看确切名字";
                return null;

            case "logtail":
            {
                string[] parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 1 &&
                    !new[] { "app", "plugin", "sessions" }.Contains(parts[0], StringComparer.OrdinalIgnoreCase))
                    return $"logtail 只认 app/plugin/sessions，收到“{parts[0]}”";
                if (parts.Length >= 2 &&
                    (!int.TryParse(parts[1], out int n) || n <= 0 || n > 400))
                    return $"logtail 行数需要 1..400 的整数，收到“{parts[1]}”";
                return null;
            }

            case "subfetch":
            case "fetch":
                if (trimmed.Length == 0)
                    return "subfetch 需要订阅 URL：subfetch https://...";
                if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                    !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    return $"subfetch 需要带 scheme 的绝对 URL，收到“{trimmed}”";
                return null;

            case "subuse":
            case "subswitch":
            case "subdel":
                if (trimmed.Length == 0)
                    return $"需要先拿到 id：先跑 sublist，再 {Canonical(name)} <id>";
                return null;

            // ★【1.0.7 · Docs/86】新登记的三族写侧。区间/必填在这里只挡"服务端一定也会拒"的形态，
            //   真值表仍在主应用（0..2 的权威是 ClashUWP\Vpn\LocalSettings.cs 的 Ipv6ArmMin/Max，
            //   DNS 键的白名单与逐键校验的权威是 DnsConfig）—— 所以 DNS 的键名这里<b>不</b>抄一份，
            //   让服务端用它自己那份拒绝，两边永远不会漂出"CLI 拦掉一条合法命令"。
            case "ipv6":
                if (trimmed.Length == 0) return null;          // 不带参 = 纯读，合法
                if (!int.TryParse(trimmed, out int arm) || arm < 0 || arm > 2)
                    return $"ipv6 只接受 0 / 1 / 2，或不带参只读，收到“{trimmed}”。" +
                           "服务端对越界值同样当场拒（不悄悄归一成默认档）—— 拦在这里省一个来回";
                return null;

            case "dns-set":
            {
                string[] kv = trimmed.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (kv.Length < 2 || kv[1].Length == 0)
                    return "dns-set 需要键和值两段：dns-set <key> <value>（例：dns-set fake-ip-ttl 300）。" +
                           "白名单键与逐键要求先跑一次 dns 看";
                return null;
            }

            case "dns-del":
                if (trimmed.Length == 0)
                    return "dns-del 需要参数：dns-del <key>（先跑 dns 抄确切键名）";
                return null;

            case "appsplit-add":
                if (trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 2)
                    return "appsplit-add 至少要有 kind 和标识两段：appsplit-add name chrome.exe" +
                           "（去向缺省 DIRECT；带空格的全路径原样写、不要加引号，引号会进名单）";
                return null;

            case "appsplit-del":
                if (trimmed.Length == 0)
                    return "appsplit-del 需要参数：appsplit-del <标识>（照抄 appsplit 输出里的进程名或全路径）";
                return null;

            case "connections":
            case "conn":
                if (trimmed.StartsWith("kill", StringComparison.OrdinalIgnoreCase))
                {
                    string rest = trimmed.Substring(4).Trim();
                    if (rest.Length == 0)
                        return "connections kill 需要目标：kill <id> 或 kill-all（先不带参数跑一次 connections 看 id）";
                }
                return null;
        }
        return null;
    }

    /// <summary>
    /// --help 的正文。刻意排成"人能扫、机器也能按行拆"的形状：
    ///   每行固定 <c>级别|命令|参数|说明</c> 用竖线分隔 —— AI 直接 split 就能建命令表，
    ///   而竖线在人眼里只是列分隔，不伤阅读。
    /// </summary>
    public static string HelpText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("clashuwp-cli —— ClashUWP 的命令行遥控端（发给主应用的 AppService，命令语义与 debug-cmd 文件回路一致）");
        sb.AppendLine();
        sb.AppendLine("用法:");
        sb.AppendLine("  clashuwp-cli <命令> [参数...]              直接下发（命令见下表）");
        sb.AppendLine("  clashuwp-cli <命令> [参数...] --json       把任何一条的应答包成单行 JSON（脚本/AI 直接解析，不用切换行）");
        sb.AppendLine("  clashuwp-cli --commands --json           机器可读命令表（危险分级 / needsForce / 匹配方式）");
        sb.AppendLine("  clashuwp-cli help <命令>                  只讲那一条：级别、参数口径、要不要 --force");
        sb.AppendLine("  clashuwp-cli doctor                      体检：包在不在、通道通不通、内核答不答");
        sb.AppendLine("  clashuwp-cli guard <目标>                连通性兜底：连不上就自动拆隧道并退出");
        sb.AppendLine("  clashuwp-cli selftest                    只验本工具的 WinRT/AOT 通路，不碰主应用");
        sb.AppendLine("  clashuwp-cli list                        只打印目标包 PFN");
        sb.AppendLine();
        sb.AppendLine("开关:");
        // ★【1.0.89 · Docs/38 §十四 · F5 同族的第二处漂移】这一行原先把命令名<b>手抄</b>成
        //   "（connect/recreate/probe）"，而真正拦人的那张表是上面的 <see cref="ForcedCommands"/>
        //   （<c>:119</c>，1.0.86 起就多了一条 <c>subuse</c>）。
        //   ⇒ 装机读到的 help 教人"三条"，本地闸按四条拦：照 help 敲 <c>clashuwp-cli subuse <id></c>
        //     会拿到退出码 7（"tunnel 命令未加 --force"），而在 help 里查不到 subuse 属于哪一类 ——
        //     这正是本仓已经认过一次账的形状（1.0.84 对 <c>KernelView.Find</c> 的订正：两处各写一遍早晚分叉）。
        //     所以不补字面量，改成<b>由那张表生成这一行</b>，以后加命令不必再记得改说明。
        sb.AppendLine($"  --force            放行 tunnel 级命令（{string.Join("/", ForcedCommands)}）");
        sb.AppendLine("  --timeout <秒>     命令应答超时，默认 120（connect 拨号可能慢）");
        sb.AppendLine("  --pfn <PFN>        指定主应用包家族名，默认按包名反查");
        sb.AppendLine("  --json             单行 JSON 出口：任意透传命令、list、version、--commands、doctor 都吃；");
        sb.AppendLine("                     被本地闸门拦下/校验失败时也会出 JSON，exit 与 notes 就是拒因");
        sb.AppendLine();
        sb.AppendLine("命令表（格式：级别 | 命令 | 参数 | 说明）:");
        sb.AppendLine("  级别: read=纯读随时可发 / state=改运行态或落文件 / tunnel=碰隧道，失败即整机断网");
        foreach (CommandInfo c in Commands)
            sb.AppendLine($"  {DangerTag(c.Danger),-6} | {c.Name,-14} | {(c.Args.Length == 0 ? "-" : c.Args),-24} | {c.Summary}" +
                          (c.Aliases is { Length: > 0 } a ? $"  (别名: {string.Join(",", a)})" : ""));
        sb.AppendLine();
        sb.AppendLine("本地元命令（不透传给主应用，本进程自己答；--commands --json 里的 metaCommands 段同源）:");
        foreach (CommandInfo m in MetaCommands)
            sb.AppendLine($"  {m.Name,-12} | {(m.Args.Length == 0 ? "-" : m.Args)}");
        sb.AppendLine();
        sb.AppendLine("退出码:");
        sb.AppendLine("  0=服务端已应答  2=连不上主应用  3=服务端报错  4=参数/包发现问题  5=命令超时");
        sb.AppendLine("  6=selftest 失败  7=tunnel 命令未加 --force  8=guard 触发且已拆隧道");
        sb.AppendLine("  9=guard 触发但拆隧道失败(隧道可能还在，需人工 disconnect)  10=guard 触发但 --then none 干跑");
        sb.AppendLine("  11=状态快照报告\"没配置\"  12=需要用户处理  13=临时失败可重试  14=操作冲突");
        sb.AppendLine("  15=平台不支持  16=判据/内部问题（11–16 只用于 snapshot 这类带结构化 failure 的状态读数）");
        sb.AppendLine($"  注：{ExitCodeNote}");
        sb.AppendLine();
        sb.AppendLine("两条会咬人的口径（服务端真身是 DebugCommandLoop.ExecuteAsync，现读为证）:");
        sb.AppendLine($"  · 前缀匹配：{string.Join("/", PrefixMatched)} —— 这些名字打错不会被拒，" +
                      "而是落到语义不同的那条且参数为空（bindx ⇒ bind 空参 ⇒ 清空出站绑卡）。" +
                      "所以本表未登记的名字一律要 --force 才发。");
        sb.AppendLine("  · 参数区分大小写：网卡友好名(WLAN)、组名、节点名都按原样匹配，只有命令名会被小写化。");
        sb.AppendLine();
        sb.AppendLine("例子:");
        sb.AppendLine("  clashuwp-cli groups");
        sb.AppendLine("  clashuwp-cli select \"美国组 优先\" \"  直连 1\"   # 组名和节点名都可能带空格，照抄 groups 的输出");
        sb.AppendLine("  clashuwp-cli --force connect RyjBM4AAk7gx");
        sb.AppendLine("  clashuwp-cli logtail plugin 80");
        sb.AppendLine("  clashuwp-cli guard https://www.google.com/generate_204 --interval 10 --fail-max 3");
        return sb.ToString();
    }

    /// <summary>
    /// --commands --json：机器可读命令表。
    /// ★ 手写 JSON 而不用 System.Text.Json 序列化对象 —— 本工程是 Native AOT，
    ///   反射式序列化在 AOT 下要么裁剪报错要么运行时炸；这张表就一维数组，手写最稳。
    /// 【四个顶层段】tool/version（本 CLI 自己）· exitCodes（码表）· commands（透传表）·
    ///   metaCommands + flags + notes（本地面与两条会咬人的口径）。
    ///   后三段是 1.0.6 补的：只吐 commands 时，读 JSON 的 AI 看不到 doctor/guard 存在，
    ///   也读不到"0 不等于动作成功"和"前缀匹配"这两件必须知道的事。
    /// </summary>
    public static string JsonText(string cliVersion)
    {
        var sb = new StringBuilder();
        sb.Append("{\"tool\":\"clashuwp-cli\",\"version\":\"").Append(JsonStr(cliVersion)).Append("\",")
          .Append("\"targetApp\":\"").Append(JsonStr(AppServiceChannel.TargetPackageName)).Append("\",")
          .Append("\"service\":\"").Append(JsonStr(AppServiceChannel.ServiceName)).Append("\",");
        sb.Append("\"exitCodes\":")
          .Append("{\"answered\":0,\"appUnreachable\":2,\"serverError\":3,\"packageNotFound\":4,\"usage\":4,\"timeout\":5,")
          .Append("\"selftestFailed\":6,\"forceRequired\":7,\"guardDisconnected\":8,")
          .Append("\"guardActionFailed\":9,\"guardDryRun\":10,")
          .Append("\"notConfigured\":11,\"needsUserAction\":12,\"retryable\":13,")
          .Append("\"conflict\":14,\"unsupported\":15,\"internalBug\":16},")
          .Append("\"commands\":[");
        bool first = true;
        foreach (CommandInfo c in Commands)
        {
            if (!first) sb.Append(',');
            first = false;
            AppendCommand(sb, c);
        }
        sb.Append("],\"metaCommands\":[");
        first = true;
        foreach (CommandInfo m in MetaCommands)
        {
            if (!first) sb.Append(',');
            first = false;
            AppendCommand(sb, m);
        }
        sb.Append("],\"flags\":[");
        sb.Append(string.Join(",", GlobalFlags.Select(f => "\"" + JsonStr(f) + "\"")));
        sb.Append("],\"notes\":[");
        sb.Append("\"").Append(JsonStr(ExitCodeNote)).Append("\",\"")
          .Append(JsonStr($"前缀匹配的命令族：{string.Join("/", PrefixMatched)} —— " +
                          "未登记的名字会被这些前缀吞掉，落到语义不同的那条且参数为空，所以本 CLI 对未登记名一律要求 --force。"))
          .Append("\",\"").Append(JsonStr("参数区分大小写：网卡友好名/组名/节点名原样匹配，只有命令名被小写化。"))
          .Append("\",\"").Append(JsonStr("select 的组名与节点名都可以带空格：服务端先用本次 /proxies 的组名做最长前缀匹配，不中才按第一个空格切。"))
          .Append("\"]");
        sb.Append("}");
        return sb.ToString();
    }

    private static void AppendCommand(StringBuilder sb, CommandInfo c)
    {
        sb.Append("{\"name\":\"").Append(JsonStr(c.Name)).Append('"')
          .Append(",\"args\":\"").Append(JsonStr(c.Args)).Append('"')
          .Append(",\"danger\":\"").Append(DangerTag(c.Danger)).Append('"')
          .Append(",\"needsForce\":").Append(NeedsForce(c.Name) ? "true" : "false")
          .Append(",\"acceptsArgs\":").Append(c.Args.Length == 0 ? "false" : "true")
          .Append(",\"match\":\"").Append(MatchOf(c.Name)).Append('"')
          .Append(",\"summary\":\"").Append(JsonStr(c.Summary)).Append('"')
          .Append(",\"aliases\":[");
        if (c.Aliases is { Length: > 0 })
            sb.Append(string.Join(",", c.Aliases.Select(a => "\"" + JsonStr(a) + "\"")));
        sb.Append("]}");
    }

    /// <summary>
    /// 单条应答的 JSON 信封（<c>&lt;命令&gt; --json</c>）。
    /// 【为什么字段叫 answered 而不叫 ok】见 <see cref="ExitCodeNote"/> ——
    ///   退出码 0 只证明服务端答了，动作成不成只有原文知道，这里不能替它撒谎。
    /// 【★ 兼容性】前六个字段与顺序保持不变；<paramref name="state"/> 不为 null 时
    ///   在<b>尾部追加</b> phase/kernelReachable/quality/subscription/profile/failure，
    ///   供脚本不必再二次解析 text 里的 JSON。
    /// </summary>
    public static string ReplyJson(
        string cmd, string args, int exit, string text, IEnumerable<string>? notes,
        StateInfo? state = null, bool? answered = null)
    {
        var sb = new StringBuilder();
        sb.Append("{\"tool\":\"clashuwp-cli\",\"cmd\":\"").Append(JsonStr(cmd)).Append('"')
          .Append(",\"args\":\"").Append(JsonStr(args)).Append('"')
          .Append(",\"exit\":").Append(exit)
          .Append(",\"answered\":").Append((answered ?? (exit == ExitCodes.Ok)) ? "true" : "false")
          .Append(",\"text\":\"").Append(JsonStr(text)).Append('"');
        if (notes is { } n && n.Any())
        {
            sb.Append(",\"notes\":[");
            sb.Append(string.Join(",", n.Select(x => "\"" + JsonStr(x) + "\"")));
            sb.Append(']');
        }
        if (state is not null) StateJson.AppendJsonFields(sb, state);
        sb.Append('}');
        return sb.ToString();
    }

    /// <summary>JSON 字符串转义：只处理 AOT 下这张表里真会出现的字符（含中文原样透传）。</summary>
    internal static string JsonStr(string s)
    {
        var sb = new StringBuilder(s.Length + 2);
        foreach (char ch in s)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                    else sb.Append(ch);
                    break;
            }
        }
        return sb.ToString();
    }
}
