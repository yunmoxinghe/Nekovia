using System;
using System.Threading.Tasks;

using Nekovia.Backend.Mihomo;
using Nekovia.Vpn;

namespace Nekovia.Backend
{
    /// <summary>
    /// 【后端 · 调试命令分发】一条命令表,两个入口:
    ///   1. 文件回路 <see cref="RunAsync"/>:轮询 <c>LocalState/debug-cmd.txt</c>,
    ///      结果写 <c>LocalState/debug-out.txt</c> —— 免重装 MSIX 就能操作 VPN。
    ///   2. AppService 通道(in-app「Nekovia.Debug」,由 nekovia-cli 调用,
    ///      接点在 <c>App.OnBackgroundActivated</c>):请求 ValueSet["cmd"] 一行命令,
    ///      响应 ValueSet["out"] / ValueSet["error"]。
    /// 两条通道必须逐字同义:同一条命令、同样的参数口径(大小写敏感的网卡名/
    /// 组名/节点名)、同样的 RollingLog("cmd") 记录 —— 误操作复盘时
    /// "哪条命令在什么时候被谁下发过"不能因为走了新门就查不到。
    ///
    /// 【命令表】
    ///   status / connect / disconnect / recreate / probe /
    ///   controller / conf / groups / logs /
    ///   select &lt;组名&gt; &lt;节点名&gt; / bind &lt;网卡名|-&gt; / mode &lt;rule|global|direct&gt; /
    ///   delay [节点名] / connections [kill &lt;id&gt;|kill-all] /
    ///   logtail [app|plugin|sessions] [行数] /
    ///   timeline [分钟] [行数] [-all] [-hb] /
    ///   ★【1.0.142 · Docs/86】appsplit / appsplit-add / appsplit-del / appsplit-clear /
    ///   ipv6 [0|1|2] / dns / dns-set / dns-del / dns-clear
    ///   ★【1.0.143 · Docs/87】timeline 把 app.log / plugin.log / dataface-sessions.txt
    ///     按同一根时间轴合并 —— 828 那条链（平台 20226 → 进程 Suspend → 新 pid 重拨）
    ///     横跨两个汇，分开读永远拼不出先后。
    ///
    /// ★ 命令语义与写它的纪律：凡是 connect / disconnect / recreate / probe
    ///   这类会碰隧道或改 profile 的，外部不明确指定一条就不写。
    ///   ★ groups / conf / logtail / status / connections 是纯读；select / bind / mode / delay 只改
    ///     内核运行态（不动 config.yaml、不重装包），但 select 会改变"下一个节点是谁"，
    ///     复现网络问题时记得它被改过（内核把选择记在 &lt;home&gt;/cache.db，
    ///     而 home 目前是只读目录 ⇒ 重启后回到默认，见 Docs/12 §7）。
    ///   ★ 已删除 watchdog-off：全路由连接取消看门狗 = 整机断网后无法远程恢复。
    ///     现在只有「健康哨兵」这一种自动保护，见 <see cref="HealthMonitor"/>。
    /// </summary>
    internal static class DebugCommandLoop
    {
        /// <summary>
        /// 命令分发核心 —— 输入一行命令原文,返回结果文本。两个入口共用。
        ///
        /// 【异常约定】这里不做兜底 catch:调用方各自决定错误去向 ——
        ///   文件回路写进 debug-out.txt 的 ERROR= 行,AppService 回 ValueSet["error"]。
        /// </summary>
        internal static async Task<string> ExecuteAsync(string raw)
        {
            raw = raw.Trim();
            string cmd = raw.ToLowerInvariant();
            // ★ 参数部分保留原始大小写：网卡友好名（WLAN）是区分大小写的，
            //   mihomo 的 iface 缓存按 net.Interface.Name 精确匹配，
            //   "wlan" 会被判成「找不到网卡」→ 拨号直接失败。
            string arg = raw.IndexOf(' ') < 0
                ? "" : raw.Substring(raw.IndexOf(' ') + 1).Trim();

            // 命令原文进滚动日志：debug-out.txt 只留最后一次结果，
            // 而"哪条命令在什么时候被谁下发过"恰恰是复盘误操作时唯一要看的东西。
            // ★ 安全脱敏：subfetch/fetch 参数是可能含订阅 token 的 URL，日志只留 host。
            RollingLog.Info("cmd", RedactCommandForLog(cmd, arg));

            switch (cmd)
            {
                case "snapshot":
                    // ★【1.0.141 · 状态通道】取<b>当前快照</b>：与界面同一份结构化数据
                    //   （phase / quality / kernelReachable / subscription / failure / revision）。
                    //   ★ 刻意不做订阅推送、不做高频总线：这是一个"问一次答一次"的动词，
                    //   返回的是<b>同一份</b>快照，不另起一套状态副本。
                    //   老的 status/connected 等动词一个不动（CLI 兼容）。
                    return await StatusChannelRuntime.SnapshotJsonAsync();
                case "status":
                    // ★ status：读内核运行态三要素（mode / log-level / interface-name）。
                    //   纯 REST，不碰隧道。G8 的最小可用通道。
                    return await MihomoController.RunStatusAsync();
                // ★ 三个会话动作一律走 VpnSession：武装/解除健康哨兵固定在
                //   VpnSession 里做，不再靠这条回路自己记得。顺序与原来一致：
                //   connect 先武装再连（拨号悬挂由非终态出口处理；Connected 后不再按固定
                //   时长强拆），disconnect 先解除哨兵再断。
                case var c when c == "connect" || c.StartsWith("connect "):
                    // ★ connect [订阅id]：不带参 = 连基础 profile；带参 = 连该订阅专属的系统 profile，
                    //   即「在快速设置里点那条订阅」的自动化等价物（同一平台路径，见 VpnSession.ConnectAsync）。
                    //   ★ subId 用 arg（原大小写）：cmd 已被 ToLowerInvariant，订阅 id 由 URL 派生，
                    //     路径段大小写可能非小写，lower 会拼不出文件名。
                    return await VpnSession.ConnectAsync(arg.Length > 0 ? arg : null);
                case "disconnect":
                    return await VpnSession.DisconnectAsync();
                case "recreate":
                    return await VpnSession.RecreateAsync();
                case "probe":
                    await StartupProbes.RunDatafaceProbeOnceAsync();
                    return await LocalState.ReadIfExistsAsync("dataface-v4.txt");
                case "controller":
                    return await MihomoController.RunControllerProbeAsync();
                case "conf":
                    return await MihomoController.RunConfigsDumpAsync();
                case "groups":
                    // ★ groups：列出可切换的组与成员（带最近一次测速）。
                    //   选节点前必须先看它 —— 组名是订阅派生的中文、节点名带
                    //   emoji 和前导空格，靠猜必错。纯读，不碰隧道。
                    return await MihomoController.RunGroupsAsync();
                case "logs":
                    return await MihomoController.RunLogStreamAsync(12);
                case var c when c.StartsWith("bind"):
                    // bind WLAN / bind -（清空）：运行时改出站绑卡，单变量 A/B 用，
                    // 不必动 config.yaml、也就不必重装包。
                    string want = arg;
                    if (want is "-" or "off" or "none") want = "";
                    return await MihomoController.RunBindAsync(want);
                case var c when c.StartsWith("mode"):
                    // ★ mode <rule|global|direct>：运行时改内核分流模式。
                    //   和 bind 同一个目的：单变量 A/B 不必动 config.yaml，
                    //   也就不必重装包。PATCH /configs 的 mode 字段即时生效。
                    return await MihomoController.RunModeAsync(arg);
                case var c when c.StartsWith("delay"):
                    // delay [节点名]：让内核立刻拨一次该节点并把结果原文带回来。
                    // 不填就用当前选中项。这是「拨号到底死在哪一步」最短的路，
                    // 也绕开了 /logs 的流式时序问题。
                    return await MihomoController.RunDelayAsync(arg);
                case var c when c.StartsWith("select"):
                    // ★ select <组名> <节点名> / select <节点名>：把切换动作
                    //   打进内核（PUT /proxies/{组}，实测只有 PUT 生效）。
                    //   ★【1.0.75 改口径】参数不再按"第一个空格"拆 ——
                    //     后端拿<b>本次 /proxies 的组名做最长前缀匹配</b>还原 (组, 节点)，
                    //     因为订阅派生的组名自己就有空格（实测 11 个组里 10 个带空格），
                    //     旧口径拆出来的是半截组名，绝大多数组根本选不动。
                    //   参数口径：整行先试着用组名当前缀，中不了才退回"第一个空格"，
                    //   所以带空格的节点名照抄可用，带空格的组名现在也可用。
                    //   ⚠ arg 是 Trim 过的：节点名<b>首尾</b>真带空格时这条路喂不进去
                    //     （先 groups 看清名字，那种命名极罕见；UI 走 (组,节点) 两个值，没这问题）。
                    //   只改内核运行态，不动 config.yaml ⇒ 不重装包、不碰隧道；
                    //   但下一次连接真的走哪个节点是它说了算，所以要复现网络
                    //   问题时得记得它把选中项改了。
                    return await MihomoController.RunSelectAsync(arg);
                case var c when c.StartsWith("connections") || c == "conn":
                    // ★ connections [kill <id>|kill-all]：G4 连接视图/强断。
                    //   纯读：列出活动连接的目标、链路、流量；
                    //   kill <id>：强断指定连接（DELETE /connections/{id}）；
                    //   kill-all：清空所有连接（DELETE /connections）。
                    //   不碰隧道也不改 profile，纯 REST 干预通道。
                    return await MihomoController.RunConnectionsAsync(arg);
                case "appsplit-probe":
                    // ★ G9 验收通道 ①：只读复刻内核找进程的三步 Win32 调用。
                    //   不发请求、不改配置、不碰隧道；失败只回一段文字。
                    return await ProcessLookupProbe.RunAsync();
                case "appsplit":
                    // ★ G9 验收通道 ②：读当前 LocalState 名单实际解析成了几条 mihomo 规则，
                    //   并带上上一条会话的两格现场（注入 + 插件宿主归因探针）。
                    //   纯读文件，不写名单、不拨号。
                    return await RunAppSplitStatusAsync();
                // ──【1.0.142 · Docs/86】以下八臂把三处「只有 UI 一个入口」的设置面接进命令表：
                //   IPv6 档位 / DNS 覆盖 / 应用分流名单。级别一律 state ——
                //   逐条核对过：只落 LocalState 的文本文件（IPv6 还多改两份内存现值），
                //   不建/删系统 VPN profile、不拨号、不断线（对比 connect/disconnect/recreate/subuse）。
                //   ★ 都不自动热重载：改完要显式发 reload（或断开再连）才影响正在跑的内核，
                //     这句话在每条写命令的返回原文里（见 SettingsReloadTail）。
                //   ★ 匹配一律"整词或词+空格"，不进 StartsWith 前缀族 ⇒ 名字多打字母只是未知命令。
                case var c when c == "ipv6" || c.StartsWith("ipv6 "):
                    // 不带参 = 读档位；带参 = 写档位（走 ProfileGate 那个唯一写入口）。
                    return await RunIpv6ArmAsync(arg);
                case "dns":
                    return await RunDnsStatusAsync();
                case var c when c == "dns-set" || c.StartsWith("dns-set "):
                    return await RunDnsSetAsync(arg);
                case var c when c == "dns-del" || c.StartsWith("dns-del "):
                    return await RunDnsDelAsync(arg);
                case "dns-clear":
                    return await RunDnsClearAsync();
                case var c when c == "appsplit-add" || c.StartsWith("appsplit-add "):
                    return await RunAppSplitAddAsync(arg);
                case var c when c == "appsplit-del" || c.StartsWith("appsplit-del "):
                    return await RunAppSplitDelAsync(arg);
                case "appsplit-clear":
                    return await RunAppSplitClearAsync();
                case var c when c.StartsWith("logtail"):
                    // ★ logtail：读滚动日志尾部。纯读，不碰隧道也不改 profile。
                    return RunLogTail(arg);
                // ★ 注意：本 switch 匹配的 `cmd` 是<b>整行原文</b>（含参数），
                //   所以带参命令一律写成 "整词 或 整词+空格" 族（与 ipv6 同形）。
                case var c when c == "timeline" || c.StartsWith("timeline "):
                    // ★【1.0.143】三份日志合并视图。纯读：只按时间戳重排、不改任何文件。
                    return RunTimeline(arg);
                case "sub" or "subscription":
                    // ★ sub：读 LocalState\config.yaml 的元信息（节点/规则/组/协议）。
                    //   纯读：不碰隧道、不重装包、不改订阅原文。
                    //   【刻意只读不做管理】从 URL 拉订阅、更新、多 profile 是 Docs/12 §5
                    //   的 G1 缺口，本命令只回答"现在装的是什么订阅"，不假装能换。
                    return SubscriptionView.OneLine(await SubscriptionView.LoadAsync());
                case var c when c.StartsWith("subfetch") || c.StartsWith("fetch"):
                    // ★ subfetch <URL>：拉一份订阅，落成 profile，并立即设为生效。
                    //   ★ 碰什么：写 LocalState\subscriptions\ 与 settings.txt，
                    //     并把生效那份复制到 config.yaml。**不碰隧道、不重启内核** ——
                    //     内核是常驻的，改了文件它不知道，要 reload 才生效（见 reload 命令）。
                    //   ★ 与 MihomoController 相反：这里必须走系统代理（订阅是公网地址，
                    //     用户在墙内；而那边的 UseProxy=false 是防"被自己下发的代理劫走"）。
                    {
                        string u = arg.Length > 0 ? arg : "";
                        if (u.StartsWith("subfetch")) u = u.Substring(8).Trim();
                        var r = await SubscriptionManager.FetchAsync(u, activate: true);
                        return r.Message;
                    }
                case var c when c.StartsWith("subupdate") || c == "update":
                    // ★ subupdate：按当前生效 profile 的 URL 重拉一次。
                    {
                        var r = await SubscriptionManager.UpdateActiveAsync();
                        return r.Message;
                    }
                case var c when c.StartsWith("sublist"):
                    // ★ sublist：列出所有 profile（▶ = 当前生效）。
                    {
                        var active = await SubscriptionManager.GetActiveAsync();
                        var list = await SubscriptionManager.ListAsync();
                        return SubscriptionManager.OneLine(list, active);
                    }
                case var c when c.StartsWith("subuse") || c.StartsWith("subswitch"):
                    // ★ subuse <id>：切到某份 profile（复制到 config.yaml）。
                    //   ★【1.0.86 · Docs/36 A 案】这条现在<b>会碰隧道</b>：ActivateAsync 末尾串行
                    //   把会话切到新订阅的 profile（已连接时先断旧的、等收尾收干净再拨新的）。
                    //   CLI 侧已把它从 state 提到 tunnel 并要求 --force —— 别在没带 --force 的
                    //   自动化里发它，更别在网络敏感时刻发。
                    {
                        string id = arg;
                        foreach (string pfx in new[] { "subuse", "subswitch" })
                            if (id.StartsWith(pfx)) { id = id.Substring(pfx.Length).Trim(); break; }
                        if (id.Length == 0) return "subuse 需要参数：subuse <profile id>（先用 sublist 看）";
                        var r = await SubscriptionManager.ActivateAsync(id);
                        return r.Message;
                    }
                case var c when c.StartsWith("subdel"):
                    // ★ subdel <id>：删一份 profile（不许删当前生效的）。
                    {
                        string id = arg.StartsWith("subdel") ? arg.Substring(6).Trim() : arg;
                        if (id.Length == 0) return "subdel 需要参数：subdel <profile id>";
                        var r = await SubscriptionManager.DeleteAsync(id);
                        return r.Message;
                    }
                case var c when c == "profiles" || c.StartsWith("profiles"):
                    // ★ profiles：列出本包名下的系统 VPN profile（名称/subId/是否进系统UI/状态）。
                    //   纯读。核验「快速设置 VPN 面板会出现哪几条」的判据就在这里 ——
                    //   系统 UI 不可自动化点击，但 RequireVpnClientAppUI 的回读值可以。
                    return await VpnProfileSetup.ListOurProfilesAsync();
                case var c when c.StartsWith("reload"):
                    // ★ reload <绝对路径>：主动热重载内核配置（PUT /configs?force=true）。
                    //   ★ 为什么必须有它：内核是**常驻**的（residentBridge=1），
                    //     Disconnect 不停桥 ⇒ 下次 Connect 走"复用常驻内核"分支，
                    //     内核**不会重新读磁盘上的 config.kernel.yaml**。
                    //     实测：改了磁盘文件的 tolerance，断开重连后 plugin.log 记的仍是
                    //     "复用常驻内核（…配置未变）" ⇒ 改了不生效且无任何提示。
                    //   ★ 不碰隧道（隧道由平台管），但会改内核运行态 ⇒ 与 select/mode/bind 同级。
                    //   路径不给时用默认的 LocalState\config.kernel.yaml。
                    return await MihomoController.RunReloadAsync(
                        arg.Length > 0 ? arg : DefaultKernelConfigPath());
                default:
                    RollingLog.Warn("cmd-unknown", cmd);
                    return $"未知命令: {cmd}（支持 status/connect [订阅id]/disconnect/recreate/probe/controller/conf/groups/profiles/logs/sub/sublist/subfetch <URL>/subupdate/subuse <id>/subdel <id>/select <组名> <节点名>/bind <网卡名|->/mode <rule|global|direct>/delay [节点名]/connections [kill <id>|kill-all]/logtail [app|plugin|sessions] [行数]/timeline [分钟] [行数] [-all] [-hb]/reload [配置绝对路径]/appsplit/appsplit-probe/appsplit-add <name|path> <标识> [DIRECT|REJECT]/appsplit-del <标识>/appsplit-clear/ipv6 [0|1|2]/dns/dns-set <key> <value>/dns-del <key>/dns-clear；★ 已无 watchdog-off）";
            }
        }

        /// <summary>
        /// 默认的内核配置文件路径（<c>LocalState\config.kernel.yaml</c>）。
        /// ★【1.0.89 · Docs/38 §十四】改 <c>internal</c>：全仓只有<b>这里</b>算这个路径是对的
        ///   （走 <c>ApplicationData.Current.LocalFolder</c>），而 <c>MihomoController.DiagnoseKernelAsync</c>
        ///   在 <c>:1571</c> 把包目录名写死成了 <c>421769c5-…_y0tg80em3rma2</c> —— 那是 1.0.75 改名<b>之前</b>
        ///   的家族名（现读 <c>git log -S</c> 为证：主清单 Identity Name 在 <c>3b11f69</c> 才换成
        ///   <c>8B8CC4F4.ClashUWP</c>；这是商店预留的包身份，产品现名 Nekovia），
        ///   所以那条诊断从 1.0.75 起<b>永远</b>打"内核配置文件不存在"。
        ///   出口只留一个：诊断侧引这个方法，不许再自己拼路径。
        /// ★【1.0.91】算法搬进 <see cref="LocalStatePaths"/>，这里只留一层转发。原因是上一批搬完之后
        ///   <c>MihomoController.cs</c> 出现对 <c>DebugCommandLoop</c> 的引用，而离线夹具
        ///   （<c>Tools/YamlShapeTest</c>，靠 link 源文件编译）link 了 <c>MihomoController.cs</c>
        ///   却没 link 也 link 不动这个类 —— 它依赖命令分发、RollingLog、VPN 会话一整条链
        ///   ⇒ 夹具当场 <c>CS0103 不存在名称"DebugCommandLoop"</c>（当时只验了主工程 Debug 编译，没跑夹具，
        ///   属于自查漏掉）。转发的意义：命令侧的既有调用点与文档口径都不用改。
        /// </summary>
        /// <summary>日志脱敏：避免 subfetch/fetch 将带订阅 token 的完整 URL 写入 app.log。</summary>
        private static string RedactCommandForLog(string cmdLower, string arg)
        {
            if (cmdLower.StartsWith("subfetch", StringComparison.Ordinal) ||
                cmdLower.StartsWith("fetch", StringComparison.Ordinal))
            {
                string verb = cmdLower.StartsWith("subfetch", StringComparison.Ordinal) ? "subfetch" : "fetch";
                string host = SubscriptionManager.HostOf(arg);
                return host.Length > 0 ? $"{verb} <redacted:{host}>" : $"{verb} <redacted>";
            }
            return arg.Length > 0 ? $"{cmdLower.Substring(0, cmdLower.IndexOf(' ') < 0 ? cmdLower.Length : cmdLower.IndexOf(' '))} {arg}" : cmdLower;
        }

        internal static string DefaultKernelConfigPath() => LocalStatePaths.DefaultKernelConfigPath();

        /// <summary>
        /// LocalState 文件调试入口 —— 免重装操作 VPN。
        ///
        /// 【用法】写 <c>LocalState/debug-cmd.txt</c>（单行命令），1 秒内被本循环
        /// 消费并重写为 <c>LocalState/debug-out.txt</c>(命令语义见 <see cref="ExecuteAsync"/>)。
        ///
        /// 【为什么还保留文件通道】AppService 通道要求主进程活着且清单已声明
        ///   服务;文件通道是断网自救的兜底(隧道出问题时主应用可能正处于
        ///   非响应态,写文件不依赖任何 IPC 通路)。两条通道并存,命令表同源。
        /// </summary>
        internal static async Task RunAsync()
        {
            while (true)
            {
                // 命令原文提到 try 外面：catch 里也要知道是哪条命令炸的
                // （否则日志只有一句"回路异常"，对不上是哪次下发）。
                string raw = "";
                try
                {
                    Windows.Storage.StorageFile? cmdFile =
                        await LocalState.TryGetFileAsync("debug-cmd.txt");
                    if (cmdFile != null)
                    {
                        raw = (await LocalState.ReadTextAsync(cmdFile)).Trim();
                        // ★ 消费即删：不删的话下一轮会把同一条命令再执行一次 ——
                        //   对 connect/disconnect 这种动作来说，重复执行就是灾难。
                        await LocalState.DeleteQuietAsync(cmdFile);

                        string result = await ExecuteAsync(raw);

                        await LocalState.WriteTextAsync("debug-out.txt",
                            $"cmd={raw.ToLowerInvariant()}\ntime={DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{result}");
                    }
                }
                catch (Exception ex)
                {
                    // ★ 回路的异常只进结果文件，绝不让这个 while 死掉 ——
                    //   它一停，外部就再也无法通过写文件断开 VPN，等于把自己锁死。
                    //   记一行是因为"回路还活着但这条命令炸了"和"回路死了"从外部
                    //   看是同一个现象（debug-out.txt 不再更新），得能在日志里分开。
                    RollingLog.Error("cmd-loop", raw, ex);
                    await LocalState.WriteTextQuietAsync("debug-out.txt",
                        $"ERROR={ex.GetType().Name}: {ex.Message}");
                }

                await Task.Delay(1000);
            }
        }

        /// <summary>
        /// 当前应用分流名单的只读快照：文件解析了几条、生成哪些内核规则、畸形几行，
        /// ★ 再加上<b>上一条会话</b>的两格现场（注入结果 + 插件宿主自己的归因探针）。
        /// 【为什么两格都要】前者回答"那几行进没进内核配置"，后者回答
        ///   "内核在那颗进程里认得出这是哪个应用吗" —— 这条功能最坏的形态是
        ///   "配置对了、规则也注入了、却永远不命中且不报错"，只看第一格会把这种形态读成绿灯。
        /// 【为什么不回答"正在跑的内核 reload 了没有"】那是 <c>conf</c>/<c>connections</c> 的活，
        ///   这里只读文件，不发 REST、不碰隧道。
        /// </summary>
        private static async Task<string> RunAppSplitStatusAsync()
        {
            AppSplitStore.View view = await AppSplitStore.LoadAsync();
            AppSplit split = view.Split;
            string probe = await AppSplitStore.PluginProbeAsync();
            var sb = new System.Text.StringBuilder();
            sb.Append($"名单条目={split.Rules.Count} 畸形={split.Rejected.Count}");
            if (split.IsEmpty)
                sb.Append("（空名单：下次连接不改 rules）");

            if (!split.IsEmpty)
            {
                sb.AppendLine();
                sb.AppendLine("mihomo 规则（订阅 rules 块最前，首条命中即停）:");
                foreach (string rule in split.ToMihomoRules())
                    sb.AppendLine("  " + rule);

                foreach (string reason in split.Rejected)
                    sb.AppendLine("  畸形: " + reason);
            }

            sb.AppendLine();
            sb.AppendLine("上一条会话现场（dataface-plugin.txt，插件在每次连接时写）:");
            sb.AppendLine("  注入=" + view.LastInjection);
            sb.AppendLine("  插件宿主归因探针=" + probe);

            return sb.ToString().TrimEnd();
        }

        // ═════════════════════════════════════════════════════════════════════
        // 【1.0.142 · Docs/86】写侧三族：IPv6 档位 / DNS 覆盖 / 应用分流名单
        //
        // 三条共同的纪律（每条命令都照这三条写，逐条的理由在各自注释里）：
        //   ① 判定只经各自的权威模型（ParseIpv6Arm / DnsConfig.Validate / AppSplit.Parse），
        //      本文件不重写一套 kind/字符/区间校验 —— 两份真值表早晚漂，漂了 CLI 会拦掉合法命令
        //      （口径同 Nekovia.Cli\CommandCatalog.cs 顶部那段）。
        //   ② 拒绝时说"未写入"，并且真的什么都不写。不把越界值悄悄归一成默认档再落盘。
        //   ③ 写完不自动热重载：正在跑的隧道/内核配置不是设置项的权限（同 ProfileGate
        //      "改档不顺带重连"那条），但必须把"怎么让它生效"随原文一起给出去。
        // ═════════════════════════════════════════════════════════════════════

        /// <summary>
        /// 写命令统一挂在返回原文末尾的那句生效说明。
        /// 【为什么单独一个常量】<see cref="DnsConfigStore.SaveAsync"/> 与
        ///   <see cref="AppSplitStore.SaveAsync"/> 各自的返回里已经写了"断开再连或热重载都生效"，
        ///   界面上那句是给用户看的；命令行侧的等价动作有个名字叫 <c>reload</c>，
        ///   这里只补这一层指路，不复述它们已经说过的那半句（两处各写一遍就是漂）。
        /// </summary>
        private const string SettingsReloadTail =
            "\n★ 本命令不自动热重载：要换掉正在跑的内核配置，显式发一次 reload；" +
            "不发就等下一次连接自然生效。";

        /// <summary>
        /// <c>ipv6</c> / <c>ipv6 &lt;0|1|2&gt;</c> —— 隧道 IPv6 处理档位的读与写。
        ///
        /// 【为什么档位的"现在是多少"要读文件而不是读内存】三个读者各有各的读数时刻：
        ///   插件每次 <c>Connect</c> 现读 <c>settings.txt</c>、热重载在
        ///   <see cref="SubscriptionReload.RegenerateEffectiveFile"/> 里先 <c>LocalSettings.Load()</c>
        ///   再取档位、前台按钮只决定界面画哪一枚亮。所以磁盘那一行才是权威，
        ///   内存那份一起报出来，两个数不一致时人才能在命令输出里看见（不猜）。
        /// 【为什么越界当场拒而不归一】<see cref="AppSettings.NormalizeIpv6Arm"/> 把越界值压成
        ///   默认档，那是<b>读侧</b>的保守口径（对照官方"没人表过态就取权威默认"，
        ///   见 <see cref="LocalSettings.ParseIpv6Arm"/>）。写侧照它做，等于把"ipv6 7"悄悄写成 2 ——
        ///   命令方以为改了档，实际改的是另一档。所以这里只接区间内的整数，其余原文拒绝。
        /// 【生效边界】写只落文件 + 改两份现值，<b>不碰隧道</b>：隧道的 v6 地址与 include 路由
        ///   在 <c>StartWithTrafficFilter</c> 时一次定死 ⇒ 要断开再连才换；reload 只换内核配置那一半。
        ///   这句由 <see cref="ProfileGate"/> 与 <see cref="AppSettings"/> 的注释背书，不是新口径。
        /// </summary>
        private static async Task<string> RunIpv6ArmAsync(string arg)
        {
            string want = arg.Trim();
            if (want.Length == 0)
                return await DescribeIpv6ArmAsync();

            if (!int.TryParse(want, out int arm))
                return $"未写入：ipv6 的参数要 {LocalSettings.Ipv6ArmMin}..{LocalSettings.Ipv6ArmMax} 之间的整数，" +
                       $"收到的是“{want}”。\n" + await DescribeIpv6ArmAsync();

            if (arm < LocalSettings.Ipv6ArmMin || arm > LocalSettings.Ipv6ArmMax)
                return $"未写入：档位只在 {LocalSettings.Ipv6ArmMin}..{LocalSettings.Ipv6ArmMax}，「{arm}」不收 —— " +
                       $"读侧对越界值一律回落默认档 {LocalSettings.Ipv6ArmDefault}，" +
                       "写侧照那个口径落盘等于悄悄改了另一档。\n" + await DescribeIpv6ArmAsync();

            await ProfileGate.SetIpv6ArmAsync(arm);
            return $"已写 ipv6={arm}（{LocalSettings.Ipv6ArmShort(arm)}）：settings.txt 追加一行，" +
                   "前台与插件侧两份现值同时改；本命令不碰隧道、不重连。\n" +
                   await DescribeIpv6ArmAsync() +
                   "\n★ 换隧道的 v6 地址与路由要断开再连（reload 只换内核配置那一半）。";
        }

        /// <summary>
        /// 档位的只读原文：<c>ipv6</c> 的本体，也是每次写完之后的回显。
        /// 【三档那几行是从哪来的】压缩自 <see cref="LocalSettings.Ipv6"/> 的注释（判据本体在那里，
        ///   含 Docs/70 §三 的实测泄漏记录）；短名走 <see cref="LocalSettings.Ipv6ArmShort"/>，
        ///   与界面按钮同一个来源。这里不另起一套档位语义。
        /// </summary>
        private static async Task<string> DescribeIpv6ArmAsync()
        {
            System.Collections.Generic.Dictionary<string, string> map = await ReadSettingsMapAsync();
            bool hasKey = map.TryGetValue(LocalSettings.Ipv6Key, out string? rawKey);
            // ★ 读数只经这一个函数：与插件 Load() 同一个口径，越界由它自己出声并回落。
            int disk = LocalSettings.ParseIpv6Arm(map);

            var sb = new System.Text.StringBuilder();
            sb.Append($"档位={disk}（{LocalSettings.Ipv6ArmShort(disk)}） ")
              .Append(hasKey ? $"settings.txt: {LocalSettings.Ipv6Key}={rawKey}"
                             : $"settings.txt 无 {LocalSettings.Ipv6Key} 键 ⇒ 取权威默认 {LocalSettings.Ipv6ArmDefault}")
              .AppendLine($"  前台按钮现值={AppSettings.Ipv6Arm}");
            sb.AppendLine("  0=不动（IPv6 完全不进隧道；在有全局 v6 的网络上 v6 出站绕过代理与规则 = 泄漏档）");
            sb.AppendLine("  1=堵泄漏（隧道给 ULA v6 + 下发 2000::/3，内核 dns.ipv6 强制 false；v6 字面量节点拨不动）");
            sb.AppendLine("  2=全链路（顶层 ipv6: true + tun.inet6-address + dns.ipv6: true + fake-ip-range6 假 IP 池并入 include；默认档）");
            sb.Append("  生效边界：隧道的 v6 地址与 include 路由在 StartWithTrafficFilter 时一次定死 ⇒ 改档要断开再连；" +
                      "reload 会先 LocalSettings.Load() 现读磁盘，只换内核配置那一半。");
            if (disk != AppSettings.Ipv6Arm)
                sb.Append($"\n★ 磁盘档位({disk})与前台内存现值({AppSettings.Ipv6Arm})不一致：界面按钮亮的是内存那份，" +
                          "隧道与热重载吃的都是磁盘那份。多半是启动之后有人手改过 settings.txt —— " +
                          $"发一次 ipv6 {disk} 就能把两边对齐（写的值与磁盘相同，只等于把内存现值钉回磁盘口径）。");
            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// <c>dns</c> —— 读 <c>dns-config.txt</c>：几项会被应用、几行被拒、上一条会话实际覆盖了什么、
        /// 总闸开没开，外加白名单键。纯读，不发 REST、不碰隧道。
        /// 【为什么把总闸也报出来】<c>settings.txt: dnsConfig=0</c> 时整个文件不读，
        ///   此时"配了没生效"是<b>设计行为</b>而不是故障；不报这一格，读命令的人会拿一份正确的
        ///   覆盖清单去查一个被闸掐死的开关。
        /// </summary>
        private static async Task<string> RunDnsStatusAsync()
        {
            DnsConfigStore.View view = await DnsConfigStore.LoadAsync();
            DnsConfig cfg = view.Parsed;
            System.Collections.Generic.Dictionary<string, string> map = await ReadSettingsMapAsync();
            bool gate = SettingsParse.Bool(map, LocalSettings.DnsConfigKey,
                LocalSettings.DefaultDnsConfigEnabled, null);
            string? gateRaw = map.TryGetValue(LocalSettings.DnsConfigKey, out string? g) ? g : null;

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"dns-config.txt：有效={cfg.Entries.Count} 项 被拒={cfg.Rejected.Count} 行  " +
                          $"总闸 {LocalSettings.DnsConfigKey}={(gate ? 1 : 0)}" +
                          (gateRaw == null ? "（键缺失=默认开）" : $"（settings.txt: {LocalSettings.DnsConfigKey}={gateRaw}）"));
            sb.AppendLine("  现值：" + cfg.Describe());
            foreach (DnsEntry e in cfg.Entries)
                sb.AppendLine($"    {e.Key} = {e.Value}");
            foreach (string r in cfg.Rejected)
                sb.AppendLine("    被拒: " + r);
            sb.AppendLine("  上一条会话实际覆盖（dataface-plugin.txt 的 Dns= 行，插件每次连接时写）:");
            sb.AppendLine("    " + view.LastSnapshot);
            sb.Append("  白名单键：" + string.Join(", ", DnsConfig.Keys) +
                      $"\n  写法与逐键校验的出处见 DnsConfig 类注释（对着 mihomo parseDNS 的硬性错误写）。" +
                      $"\n  上限 {DnsConfig.MaxEntries} 行；空文件 = 不改内核配置。");
            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// <c>dns-set &lt;key&gt; &lt;value&gt;</c> —— 新增或替换一条 DNS 覆盖。
        /// 值里可以带逗号（列表类键），所以参数按"第一个空格切键，其余整段算值"，
        /// 与 <c>select</c> 那族"值里保空格"是同一句话；键会被小写归一（服务端就是这么解析的）。
        /// 【为什么不自己判合法性】逐键校验的唯一实现是 <see cref="DnsConfig.Validate"/>，
        ///   它的每条拒绝都对着 mihomo <c>parseDNS</c> 的硬错误；在这儿再写一套必然漂。
        /// 【★ 整份重写】落盘走的是模型 <c>ToText()</c>：文件头部那份说明会替换掉用户手写的注释。
        ///   这句必须出现在返回原文里 —— 看不见它就是"我没让它删我的注释"。
        /// </summary>
        private static async Task<string> RunDnsSetAsync(string arg)
        {
            string rest = arg.Trim();
            if (rest.Length == 0)
                return "dns-set 需要两个词：dns-set <key> <value>（例：dns-set fake-ip-ttl 300）。" +
                       "键的白名单与逐键要求先跑一次 dns 看。";
            int sp = rest.IndexOf(' ');
            string key = (sp < 0 ? rest : rest.Substring(0, sp)).Trim().ToLowerInvariant();
            string value = sp < 0 ? "" : rest.Substring(sp + 1).Trim();
            if (value.Length == 0)
                return $"dns-set 缺值：{key} = ?（留空不是「不改」——内核会把它当显式空列表，整份配置直接失败）";

            string? error = DnsConfig.Validate(key, value);
            if (error != null)
                return $"未写入：{key} = {value} —— {error}（白名单见 dns 那条的输出）";

            DnsConfigStore.View view = await DnsConfigStore.LoadAsync();
            DnsConfig cfg = view.Parsed;
            int dropped = cfg.Rejected.Count;
            int replaced = 0;
            for (int i = cfg.Entries.Count - 1; i >= 0; i--)
                if (cfg.Entries[i].Key == key) { cfg.Entries.RemoveAt(i); replaced++; }
            cfg.Entries.Add(new DnsEntry { Key = key, Value = value });

            return $"dns-set {key} = {value}（{(replaced > 0 ? $"替换原有 {replaced} 条同名项" : "新增")}）⇒ " +
                   await DnsConfigStore.SaveAsync(cfg.ToText()) +
                   RewrittenNote + DroppedRejectedNote(dropped) + SettingsReloadTail;
        }

        /// <summary>
        /// <c>dns-del &lt;key&gt;</c> —— 删掉某一条覆盖，回到"这一项不改内核配置"。
        /// 【为什么没有这一条就得让用户开编辑器】<see cref="RunDnsSetAsync"/> 只能新增/替换；
        ///   删不掉的话"关掉一条覆盖"在命令行侧就无解，而这条功能恰恰最容易需要回退。
        /// </summary>
        private static async Task<string> RunDnsDelAsync(string arg)
        {
            string key = arg.Trim().ToLowerInvariant();
            if (key.Length == 0)
                return "dns-del 需要参数：dns-del <key>（先跑 dns 抄确切键名）。";

            DnsConfigStore.View view = await DnsConfigStore.LoadAsync();
            DnsConfig cfg = view.Parsed;
            int dropped = cfg.Rejected.Count;
            int removed = 0;
            for (int i = cfg.Entries.Count - 1; i >= 0; i--)
                if (cfg.Entries[i].Key == key) { cfg.Entries.RemoveAt(i); removed++; }
            if (removed == 0)
                return $"未写入：dns-config.txt 里没有「{key}」这一项（当前有效 {cfg.Entries.Count} 项，先跑 dns 看）。";

            return $"dns-del 移除 {removed} 条（{key}）⇒ " + await DnsConfigStore.SaveAsync(cfg.ToText()) +
                   RewrittenNote + DroppedRejectedNote(dropped) + SettingsReloadTail;
        }

        /// <summary>
        /// <c>dns-clear</c> —— 清掉全部覆盖（写一份只有说明头的文件，等价于"什么都不改"）。
        /// 【为什么本来就是空时不写文件】"存下了但没改动"和"什么都没做"是两件事，
        ///   留一次落盘会给 dataface 侧多一条无意义的现场；这里直接回"没写文件"。
        /// </summary>
        private static async Task<string> RunDnsClearAsync()
        {
            DnsConfigStore.View view = await DnsConfigStore.LoadAsync();
            if (view.Parsed.IsEmpty)
                return "dns-config.txt 本来就没有有效覆盖 —— 没写文件（内核配置不会被改动）。" +
                    (view.Parsed.Rejected.Count > 0
                        ? $"\n（但文件里有 {view.Parsed.Rejected.Count} 行被拒的原文，原样留着没动 —— " +
                          "要清掉它们得先让其中某行变成合法项再 dns-del，或手改文件）"
                        : "");
            int n = view.Parsed.Entries.Count;
            int dropped = view.Parsed.Rejected.Count;
            return $"dns-clear 清掉 {n} 项 ⇒ " + await DnsConfigStore.SaveAsync(new DnsConfig().ToText()) +
                   RewrittenNote + DroppedRejectedNote(dropped) + SettingsReloadTail;
        }

        /// <summary>
        /// 六个写命令共用的"整份重写"提示（一处措辞，六处出口）。
        /// 【为什么必须写出来】<see cref="DnsConfigStore.SaveAsync"/> 与
        ///   <see cref="AppSplitStore.SaveAsync"/> 都是"模型 <c>ToText()</c> → 落盘"，
        ///   不是增量改一行 —— 文件头那份标准说明会顶掉用户手写的注释。
        ///   界面侧一直是同一条代价（<c>AppSplitStore</c> 类注释里"改完别在界面上点保存"那句），
        ///   但界面上看得见文件头、命令行只看得见返回原文 ⇒ 这句只能放在这里说。
        /// </summary>
        private const string RewrittenNote =
            "\n★ 本命令按模型重写整份文件：文件头会换成标准说明，手写的注释不保留（条目本身逐字保留）。";

        /// <summary>
        /// 整份重写顺手删掉的"被拒原文"要单独出声（dns 三族与 appsplit 三族共用）。
        /// 【为什么】<c>DnsConfig.ToText()</c> 与 <c>AppSplit.ToText()</c> 都只写通过校验的条目，
        ///   所以文件里那些畸形行/白名单外的键在这次落盘后<b>消失</b>。它们本来就不会进内核配置
        ///   ⇒ 删掉不是故障；但"我的注释和那几行脏原文没了"是读命令的人现场能发现、
        ///   却没法从"已存 N 项"里推出的事。不说就是本批一直在治的那个形状：改动了却报得像没动。
        /// 【为什么放在调用方而不是 SaveAsync 里】<c>AppSplitStore.SaveAsync</c> 的返回是从
        ///   <b>重写后的回读</b>算出来的（回读必然 0 条被拒），它看不见被丢掉的那几行 ——
        ///   只有拿到"改之前那份 view"的命令侧知道掉了多少。
        /// </summary>
        private static string DroppedRejectedNote(int rejectedCount) =>
            rejectedCount <= 0
                ? ""
                : $"\n★ 本次重写同时删掉了文件里 {rejectedCount} 行原本就被拒的原文（它们本来也不会进内核配置）。";

        /// <summary>
        /// <c>appsplit-add &lt;name|path&gt; &lt;标识&gt; [DIRECT|REJECT]</c> —— 往名单追加一条规则。
        ///
        /// 【参数为什么这么切】标识可以是<b>可执行文件全路径</b>（里面就有空格，
        ///   如 <c>C:\Program Files\Mozilla Firefox\firefox.exe</c>），所以不能按空格平分：
        ///   第一段是 kind，<b>末尾</b>那个词只在正好等于 DIRECT/REJECT 时才当去向，
        ///   中间整段算标识；缺省去向 = DIRECT。
        /// 【为什么用一条一次 Parse 来验】拼成 <c>kind|标识|去向</c> 交给
        ///   <see cref="AppSplit.Parse"/>，畸形与"去向写了组名"这类拒绝都由它给（同一个解析器，
        ///   不会这边放行、那边落盘时被拒）。
        /// 【为什么同名直接拒而不追加】内核按文件顺序首条命中即停 —— 同一进程两条规则里
        ///   后一条永远不命中，静默追加等于给用户一条假规则。
        /// </summary>
        private static async Task<string> RunAppSplitAddAsync(string arg)
        {
            string rest = arg.Trim();
            if (rest.Length == 0)
                return "appsplit-add 需要参数：appsplit-add <name|path> <进程名或全路径> [DIRECT|REJECT]" +
                       "（缺省去向 DIRECT）。先跑 appsplit 看现有名单与写法。";
            int sp = rest.IndexOf(' ');
            string kind = (sp < 0 ? rest : rest.Substring(0, sp)).Trim().ToLowerInvariant();
            string tail = sp < 0 ? "" : rest.Substring(sp + 1).Trim();
            if (tail.Length == 0)
                return $"appsplit-add 缺标识：kind={kind} 后面要跟进程名（name chrome.exe）或全路径（path C:\\...\\a.exe）。";

            string target = "DIRECT";
            int lastSpace = tail.LastIndexOf(' ');
            if (lastSpace > 0)
            {
                string maybe = tail.Substring(lastSpace + 1).Trim().ToUpperInvariant();
                bool allowed = false;
                foreach (string t in AppSplit.AllowedTargets)
                    if (t == maybe) { allowed = true; break; }
                if (allowed) { target = maybe; tail = tail.Substring(0, lastSpace).Trim(); }
            }
            if (tail.Length == 0)
                return "appsplit-add 缺标识：去掉末尾的去向之后没剩下什么（标识里别只写 DIRECT/REJECT）。";
            // ★ 引号在这条命令里不是转义：参数按原文取，"C:\Program Files\a.exe" 带着引号进名单
            //   就永远匹配不上进程。AI 的直觉恰恰是"含空格就加引号"，所以这里<b>明说拒因</b>
            //   并给出无引号的原话，而不是静默把引号吃掉（吃掉=命令方以为引号有意义）。
            if (tail.Length >= 2 && tail[0] == '"' && tail[tail.Length - 1] == '"')
                return $"未写入：标识两端的引号会原样进名单（本命令按原文取参数，引号不是转义字符）。" +
                       $"去掉引号再来：appsplit-add {kind} {tail.Trim('\"')}";

            AppSplit probe = AppSplit.Parse($"{kind}|{tail}|{target}");
            if (probe.Rejected.Count > 0 || probe.Rules.Count != 1)
                return "未写入：" + (probe.Rejected.Count > 0
                        ? string.Join(" / ", probe.Rejected)
                        : "这一条没能解析成规则") +
                       "（格式 kind|标识|去向：kind 只认 name/path，标识不能含 | , ' ，去向只认 DIRECT/REJECT）";

            AppSplitStore.View view = await AppSplitStore.LoadAsync();
            foreach (AppSplitRule r in view.Split.Rules)
                if (string.Equals(r.Identity, tail, StringComparison.OrdinalIgnoreCase))
                    return $"未写入：名单里已有「{r.Identity}」（{r.Kind} → {r.Target}）。" +
                           "内核按文件顺序首条命中即停，再加同进程的那条永远不会命中 —— " +
                           $"要改去向先 appsplit-del {r.Identity} 再 add。";

            foreach (AppSplitRule r in probe.Rules) view.Split.Rules.Add(r);
            return $"appsplit-add 新增 {kind}|{tail}|{target} ⇒ " +
                   await AppSplitStore.SaveAsync(view.Split) +
                   RewrittenNote + DroppedRejectedNote(view.Split.Rejected.Count) + SettingsReloadTail;
        }

        /// <summary>
        /// <c>appsplit-del &lt;标识&gt;</c> —— 按标识删掉规则（大小写不敏感：进程名在 Windows 上本来就不区分）。
        /// 命中几条删几条 —— 同名多条正是上面 add 拒绝留下的历史文件，删的时候要能一次清干净。
        /// </summary>
        private static async Task<string> RunAppSplitDelAsync(string arg)
        {
            string want = arg.Trim();
            if (want.Length == 0)
                return "appsplit-del 需要参数：appsplit-del <标识>（照抄 appsplit 输出里的进程名或全路径；" +
                       "全路径带空格时整段给出）。";

            AppSplitStore.View view = await AppSplitStore.LoadAsync();
            var keep = new System.Collections.Generic.List<AppSplitRule>();
            int removed = 0;
            foreach (AppSplitRule r in view.Split.Rules)
            {
                if (string.Equals(r.Identity, want, StringComparison.OrdinalIgnoreCase)) removed++;
                else keep.Add(r);
            }
            if (removed == 0)
                return $"未写入：名单里没有「{want}」（现有 {view.Split.Rules.Count} 条，先跑 appsplit 看确切名字）。";

            var next = new AppSplit();
            foreach (AppSplitRule r in keep) next.Rules.Add(r);
            return $"appsplit-del 移除 {removed} 条（{want}），剩 {keep.Count} 条 ⇒ " +
                   await AppSplitStore.SaveAsync(next) +
                   RewrittenNote + DroppedRejectedNote(view.Split.Rejected.Count) + SettingsReloadTail;
        }

        /// <summary>
        /// <c>appsplit-clear</c> —— 清空名单。
        /// 【为什么把条数报出来】这条是唯一"一把抹掉用户手录内容"的命令：
        ///   原文里留着"清掉 N 条"，误发之后才知道该从哪一份现场恢复（名单本身不进 git，
        ///   唯一副本就是这个文件）。
        /// </summary>
        private static async Task<string> RunAppSplitClearAsync()
        {
            AppSplitStore.View view = await AppSplitStore.LoadAsync();
            if (view.Split.IsEmpty)
                return "名单本来就是空的 —— 没写文件（rules 块不会被改动）。" +
                    (view.Split.Rejected.Count > 0
                        ? $"\n（但文件里有 {view.Split.Rejected.Count} 行畸形原文，原样留着没动 —— 要清掉它们得手改文件）"
                        : "");
            int n = view.Split.Rules.Count;
            int dropped = view.Split.Rejected.Count;
            return $"appsplit-clear 清空 {n} 条 ⇒ " + await AppSplitStore.SaveAsync(new AppSplit()) +
                   RewrittenNote + DroppedRejectedNote(dropped) + SettingsReloadTail;
        }

        /// <summary>
        /// 读 <c>settings.txt</c> 成键值表 —— 缺文件返回<b>空表</b>，那是"全新装包什么都没配"的正常状态。
        /// 【为什么不复用 <see cref="LocalState.ReadIfExistsAsync"/>】那个回落值是占位文案，
        ///   直接送进解析器会长出一条假拒绝行（<see cref="AppSplitStore.LoadAsync"/> 里记过同一个坑）。
        /// </summary>
        private static async Task<System.Collections.Generic.Dictionary<string, string>> ReadSettingsMapAsync()
        {
            Windows.Storage.StorageFile? file = await LocalState.TryGetFileAsync(SettingsParse.FileName);
            if (file == null) return SettingsParse.Empty();
            return SettingsParse.Parse(await LocalState.ReadTextAsync(file));
        }

        /// <summary>
        /// <c>logtail [app|plugin|sessions] [行数]</c> —— 读滚动日志尾部。
        ///
        /// 【为什么要这条命令】取证以前要靠桌面端直接打开包目录里的文件，而
        ///   <c>LocalState</c> 在包内（<c>%LOCALAPPDATA%\Packages\&lt;包名&gt;\LocalState</c>），
        ///   包名是个 GUID，每次重装还变；再加上日志按大小滚动出 <c>.1</c> / <c>.2</c>，
        ///   手工找很费劲。这条命令把"取尾部"这件事收进 app 内部，外部只管写一行命令。
        ///
        /// ★ 纯读：不碰隧道、不改 profile、不发消息 —— 按用户的纪律，
        ///   这类只读命令随时可以下发。
        ///
        /// 【为什么默认只给 40 行、上限 400】结果要写进 <c>debug-out.txt</c> 并原样回显，
        ///   把整个日志塞回来会把读它的人淹掉；要看更多就分几次读。
        /// </summary>
        private static string RunLogTail(string arg)
        {
            string[] parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string which = parts.Length > 0 ? parts[0].ToLowerInvariant() : "app";
            int lines = parts.Length > 1 && int.TryParse(parts[1], out int n) ? n : 40;
            if (lines <= 0) lines = 40;
            if (lines > 400) lines = 400;

            // ★ 读之前先把<b>本进程</b>的队列排空一点：日志是攒批落盘的（最多 64 行 / 200 ms），
            //   不 flush 的话"刚发生的事"很可能还排在内存里，读出来像是没记。
            //   这里是 app 的调试回路线程，不是平台同步回调 ⇒ 等得起这 150 ms。
            //   注：plugin 汇归插件进程，前台叫不动它的队列，只能指望那个 200 ms 批窗口。
            RollingLog.Flush(150);

            string body = which switch
            {
                // plugin：vpnClient 后台任务进程写的日志 —— 数据面（Connect/Encapsulate/
                //         Disconnect）那侧的现场只有这个文件里有。
                "plugin" => RollingLog.TailLog(RollingLog.Role.Plugin, lines),
                // sessions：机器在解析的那份会话事件流（重拨保险丝的数据源）。
                "sessions" => RollingLog.TailSessions(lines),
                _ => RollingLog.TailLog(RollingLog.Role.App, lines),
            };

            // ★ 顺带回一句 Diag()：日志自身的健康度（丢了行就是丢了行），
            //   不然"日志里没有"会被误读成"事情没发生"。
            return $"[logtail {which} 尾部 ≤{lines} 行]\n{body}\n{RollingLog.Diag()}";
        }

        /// <summary>
        /// <c>timeline [分钟] [行数] [-all] [-hb]</c> —— 三份日志合并到一根时间轴。
        ///
        /// 【为什么需要它】本轮 828 的形状横跨两个汇：会话事件（S）里有
        ///   <c>evt=connect-begin</c> / <c>evt=disconnect</c>，插件日志（P）里有
        ///   <c>bgtask Run 返回</c> / <c>lifecycle Suspending</c>，平台事件只能人工对表。
        ///   分开读两个文件时"Suspend 在拆之前还是之后"完全靠猜；合并后才看得出。
        ///
        /// 【参数】不写 = 最近 30 分钟、最多 200 行；第一个数字=分钟（≤1440），
        ///   第二个数字=行数（≤800）；<c>-all</c> 取消分钟窗口、<c>-hb</c> 带 10 s 心跳行。
        ///   默认不印心跳行与四类已知噪声（run-enter / run-instance / bgtask 返回 / toast 回调），
        ///   它们会把真正的边沿挤出行数上限。
        ///
        /// ★ 纯读。读之前只排空<b>本进程</b>队列（插件进程的队列叫不动，只能等它自己的批窗口）。
        /// </summary>
        private static string RunTimeline(string arg)
        {
            int minutes = 30, maxLines = 200, numbers = 0;
            bool all = false, hb = false;
            foreach (string tk in arg.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = tk.ToLowerInvariant();
                if (t is "-all" or "--all") { all = true; continue; }
                if (t is "-hb" or "--hb" or "-heartbeats") { hb = true; continue; }
                if (int.TryParse(t, out int n) && n > 0)
                {
                    if (numbers++ == 0) minutes = Math.Min(n, 1440);
                    else maxLines = Math.Min(n, 800);
                }
            }

            RollingLog.Flush(150);
            return $"[timeline 最近 {minutes} 分钟]\n" +
                   $"{RollingLog.Timeline(minutes, all, hb, maxLines)}\n{RollingLog.Diag()}";
        }
    }
}
