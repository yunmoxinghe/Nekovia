using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace ClashUWP.Vpn
{
    /// <summary>
    /// 【只读探针】回答 Docs/12 §5 第 11 项留给 G9 的前置问题：
    /// <b>"跑内核的那颗进程里，能不能按连接拿到别的可执行路径？"</b>
    ///
    /// 【为什么必须实测，不能靠推理】<c>PROCESS-NAME</c> / <c>PROCESS-PATH</c> 这条规则
    ///   能不能生效，完全取决于内核那两个 Win32 调用在沙箱里给不给结果：
    ///   mihomo 用的是 <c>iphlpapi!GetExtendedTcpTable / GetExtendedUdpTable</c>
    ///   （按 <c>(本地地址, 本地端口)</c> 反查 pid）+ <c>kernel32!OpenProcess</c>
    ///   （只要 <c>PROCESS_QUERY_LIMITED_INFORMATION</c>）+
    ///   <c>kernel32!QueryFullProcessImageNameW</c>（拿路径）——
    ///   逐行见我们 pin 的那版源码 <c>component/process/process_windows.go</c>
    ///   （<c>:16-20</c> 函数名与类别常量、<c>:63-101</c> <c>findProcessName</c> 的
    ///   取表+查行、<c>:200-229</c> <c>getExecPathFromPID</c> 的 OpenProcess/Syscall6）。
    ///   这三步里<b>任何一步</b>被沙箱挡住，名单就是"存得下、注得进、但永远不命中"
    ///   —— 而且不报错（查不到进程 ⇒ <c>metadata.Process</c> 是空串 ⇒ 与任何 pattern 都不相等 ⇒
    ///   规则不命中 ⇒ 走订阅原有规则）。所以必须把它变成一个<b>能看见的答案</b>，
    ///   而不是等用户报"分流没生效"。
    ///
    /// ★★【1.0.138.6 · 本文件从 Backend\ 搬进 Vpn\，并加了第 ⓪ 步】两条理由，都是这轮装机咬出来的：
    ///
    ///   ① **探针以前只在<b>前台</b>跑，而需要归因的是<b>插件宿主</b>那颗进程。**
    ///     Docs/20 §5.2 当时把这条写成"同包同 family 同 capability ⇒ 旁证"，
    ///     这句话把"同包"当成了"同安全上下文"——而本包 1.0.106 起插件挂在第二个入口
    ///     <c>VpnHost</c>（Docs/53 §五），前台与宿主是两个 pid。两者到底是不是同一个
    ///     AppContainer，以前没有一手读数。搬进 <c>Vpn\</c>（Docs/48 准入 (a)：无可变状态、
    ///     纯读）之后，插件在 Connect 里就能自己跑一遍，"旁证"升级为"当事人自述"。
    ///     第 ⓪ 步回显容器 SID 就是为这一步：<b>两边印出的 SID 逐字相同</b>才允许拿前台结论推插件，
    ///     不同就是两个上下文，前台那条读数对插件不作数。
    ///
    ///   ② **上一版的判读句会把"只看见自己"印成"有戏"。**
    ///     前台实测原文（2026-10-30，1.0.138.5）：
    ///       <c>枚举=OK(2 个, 其他进程 1, 可读到名 1: Idle…) TcpTable=失败 rc=5 …
    ///        路径=试 2 个, 成功 1 … 样例=C:\Program Files\WindowsApps\…\ClashUWP.exe ⇒ … 有戏</c>
    ///     那个"成功 1"是本包自己那颗进程，唯一的"其他进程"是 <c>Idle</c>（pid 0，
    ///     <c>OpenProcess</c> 对它本来就该回 <c>ERROR_INVALID_PARAMETER(87)</c>，不是沙箱拒）。
    ///     也就是说：<b>本进程除了自己，一个别的进程都没看见、没读成</b>，
    ///     而旧判读只看 <c>ok > 0</c> 就宣布有戏 —— 这正是本仓反复在治的那类"把绿读反"。
    ///     ⇒ 现在判据只看两件事：**归因到的必须是"别人"**（排除自身 pid），
    ///       并且**取表那一步必须给结果**；容器位单独印出来，不掺进计数。
    ///
    /// 【探针的边界，仍然要说清】
    ///   · ★ 全程只读：不发请求、不动路由、不碰 VPN 会话、不开监听、不写名单。
    ///   · ★ 前台那一臂<b>不自动跑</b>：由设置页那个按钮点出来（口径同 <c>AppSettings.AutoProbe</c>）。
    ///   · ★ 插件那一臂只在<b>名单非空</b>时跑一次（空名单本功能整条不动配置，没有可验的东西），
    ///     结果只进 <c>plugin.log</c> 与 <c>AppSplitProbe=</c> 快照行，不参与任何数据面判定。
    /// </summary>
    internal static partial class ProcessLookupProbe
    {
        /// <summary>与 mihomo 同一个类别值：<c>process_windows.go:17 tcpTablePidConn = 4</c>。</summary>
        private const uint TcpTableOwnerPid = 4;

        private const uint AfINet = 2;
        private const uint ProcessQueryLimitedInformation = 0x1000;

        /// <summary>
        /// 跑一次探针，回一段人读的结论。任何一步失败都只影响那一节的文本，不抛出去。
        /// ★ 同步版本：<b>插件在 Connect 这个同步回调里要用</b>（异步版本 <see cref="RunAsync"/>
        ///   只是给前台留的那句"先画完再干活"）。
        /// </summary>
        internal static string Run()
        {
            try
            {
                (string container, bool isAppContainer) = StepContainer();
                (string enumerate, int visibleForeign) = StepEnumerate();
                (string tcp, bool tcpReadable) = StepTcpTable();
                (string path, int foreignOk, int selfOk, int denied) = StepImagePath();

                var reading = new ProcessLookupVerdict.Reading(
                    isAppContainer, tcpReadable, foreignOk, selfOk, denied, visibleForeign);

                return $"{container} {enumerate} {tcp} {path} " +
                       ProcessLookupVerdict.Describe(reading);
            }
            catch (Exception ex)
            {
                return $"探针异常 {ex.GetType().Name}: {ex.Message}";
            }
        }

        /// <summary>前台那一臂的入口：让 UI 先画完再干活（<c>GetProcesses()</c> 在最慢的机器上要扫几千个句柄）。</summary>
        internal static async Task<string> RunAsync()
        {
            await Task.Yield();
            string report = Run();
            RollingLog.Info("appsplit-probe", report);
            return report;
        }

        //   ★ 本类不留任何可变态（Docs/48 §二 准入 (a)）：插件那一臂的结论由调用方
        //     （<c>ClashVpnPlugin._appSplitProbeNote</c>）自己存，快照行也从那里拼。

        // ── ⓪ 这颗进程到底在不在 AppContainer 里 ─────────────────────────────
        //   这是本轮真正的自变量：前三步的读数全都由它决定。
        //   ★ 印容器 SID 而不只印"是/否"，是为了让前台与插件两边能<b>逐字比对</b>：
        //     相同 ⇒ 前台那条读数可以外推到插件；不同 ⇒ 两个上下文，谁也别替谁说话。
        private static (string Text, bool IsAppContainer) StepContainer()
        {
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out IntPtr token))
                    return ($"容器=OpenProcessToken 失败(err={Marshal.GetLastPInvokeError()})", false);
                try
                {
                    uint[] flag = new uint[1];
                    bool got = GetTokenInformationPointer(token, TokenIsAppContainer, flag,
                        (uint)(flag.Length * 4), out _);
                    bool isContainer = got && flag[0] != 0;

                    string sid = "(读不出)";
                    if (isContainer)
                    {
                        // ★【1.0.138.9 第二轮】按官方 8 字节结构（单个 PSID）直接喂，平台回的是
                        //   <b>err=122 = ERROR_INSUFFICIENT_BUFFER</b>（不是 1734 BAD_LENGTH）——
                        //   也就是说这个系统版本要往这个类里写的字节数<b>比 winnt.h 那份结构大</b>，
                        //   不是"我们少要了一个字段"。所以给一块够大的缓冲区，并把平台自己报的
                        //   <c>required</c> 一起印出来：下一次读数就能直接判断"它到底写了几字节"，
                        //   而不是再猜结构。取第一个 8 字节当 PSID（官方成员顺序就是它打头）。
                        byte[] buf = new byte[128];
                        bool gotSid = GetTokenInformationBytes(token, TokenAppContainerSid,
                            buf, (uint)buf.Length, out uint needed);
                        int err = Marshal.GetLastPInvokeError();
                        sid = gotSid
                            ? SidToString((IntPtr)BitConverter.ToInt64(buf, 0))
                            : $"(调用失败 err={err} required={needed})";   // ★ 与"平台真没 SID"分开印
                    }
                    return ($"容器={(isContainer ? $"AppContainer sid={sid}" : "非 AppContainer")}",
                            isContainer);
                }
                finally { CloseHandle(token); }
            }
            catch (Exception ex)
            {
                return ($"容器=异常 {ex.GetType().Name}", false);
            }
        }

        private static string SidToString(IntPtr sid)
        {
            if (sid == IntPtr.Zero) return "(空 SID)";
            try
            {
                if (!ConvertSidToStringSid(sid, out IntPtr text) || text == IntPtr.Zero)
                    return $"sid?(err={Marshal.GetLastPInvokeError()})";
                try { return Marshal.PtrToStringUni(text) ?? "(空)"; }
                finally { LocalFree(text); }
            }
            catch (Exception ex)
            {
                return $"sid?{ex.GetType().Name}";
            }
        }

        // ── ① 能不能看见<b>别的</b>进程 ──────────────────────────────────────
        //   ★ 1.0.138.6 起这一节单独把"其他进程"数出来并标出是不是只有 Idle：
        //     AppContainer 的进程可见性只覆盖本容器，实测前台那边只剩 pid 0(Idle) + 自己，
        //     旧版把这种形状印成"其他进程 1"再配一句"有戏"，等于把结论藏进格式里。
        private static (string Text, int VisibleForeign) StepEnumerate()
        {
            try
            {
                Process[] all = Process.GetProcesses();
                int myPid = Environment.ProcessId;
                int others = 0;
                int idle = 0;
                int withName = 0;
                var samples = new StringBuilder();
                foreach (Process p in all)
                {
                    if (p.Id == myPid) continue;
                    others++;
                    if (p.Id == 0) { idle++; }
                    try
                    {
                        string name = p.ProcessName;
                        if (name.Length > 0)
                        {
                            withName++;
                            if (samples.Length < 60)
                            {
                                if (samples.Length > 0) samples.Append(", ");
                                samples.Append(name);
                            }
                        }
                    }
                    catch { /* 单个进程读不到名字不算枚举失败 */ }
                    finally { p.Dispose(); }
                }
                string onlyIdle = others - idle == 0 ? " ⇒ 除自己外只看见 Idle，等于看不见任何真进程" : "";
                return ($"枚举=OK({all.Length} 个, 其他进程 {others}(其中 Idle {idle}), " +
                        $"可读到名 {withName}: {samples}…){onlyIdle}", others - idle);
            }
            catch (Exception ex)
            {
                return ($"枚举=失败 {ex.GetType().Name}(err={SafeHr(ex)})", 0);
            }
        }

        // ── ② 能不能拿到"连接→pid"那张表 ───────────────────────────────────
        private static (string Text, bool Readable) StepTcpTable()
        {
            // 只读表头那个 DWORD（行数），不解析行 —— 行结构的字段偏移在 x64/arm64 上不同，
            // 而这个探针要回答的只是"这个调用在沙箱里给不给结果"，不是"我们能不能解析它"。
            //   实际解析由内核自己做（它用的是自己那份 searcher，见 process_windows.go:106-178）。
            // ★ 缓冲区用 char 计长的 uint[]：4096 个 uint = 16 KB，够装几千行；
            //   不够时 API 回 122 并把需要的字节数写回第二个参数，那也算"调用可达"。
            // ★ 缓冲区直接传 <c>uint[]</c>：元素是 blittable，LibraryImport 生成的是<b>固定指针</b>
            //   （不复制、不需要 unsafe），与本包 <c>DisableRuntimeMarshalling=true</c> 的口径一致。
            uint[] buf = new uint[4096];
            uint size = (uint)(buf.Length * 4);
            uint rc = GetExtendedTcpTable(buf, ref size, 0, AfINet, TcpTableOwnerPid, 0);
            if (rc == 0)
            {
                uint rows = buf[0];
                return ($"TcpTable=OK(类 {TcpTableOwnerPid}, {rows} 行, {size} B)", true);
            }
            if (rc == 122)   // ERROR_INSUFFICIENT_BUFFER ⇒ 调用本身通了，只是缓冲区小
                return ($"TcpTable=OK(需 {size} B，本次缓冲 {buf.Length * 4} B，调用可达)", true);
            // rc=5 是 ERROR_ACCESS_DENIED —— AppContainer 拿不到全量连接表的那一臂（前台实测如此）。
            return ($"TcpTable=失败 rc={rc} (win32 err={Marshal.GetLastPInvokeError()})", false);
        }

        // ── ③ 拿到 pid 之后能不能读到<b>别人</b>的可执行文件路径 ─────────────
        private static (string Text, int ForeignOk, int SelfOk, int Denied) StepImagePath()
        {
            int tried = 0, foreignOk = 0, selfOk = 0, denied = 0, badParam = 0;
            int myPid = Environment.ProcessId;
            var firstPath = new StringBuilder();
            uint firstErr = 0;

            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    using (p)
                    {
                        // 只测 12 个：够回答"能不能"，又不至于在慢机器上卡住 UI。
                        if (tried >= 12) break;
                        tried++;
                        bool self = p.Id == myPid;

                        // pid 0（Idle/System 的伪进程）本来就不是可 Open 的对象：
                        // 它回 87(ERROR_INVALID_PARAMETER)，★ 不能记成"沙箱拒绝"。
                        if (p.Id == 0) { badParam++; continue; }

                        IntPtr h = OpenProcess(ProcessQueryLimitedInformation, 0, (uint)p.Id);
                        if (h == IntPtr.Zero)
                        {
                            denied++;
                            if (firstErr == 0) firstErr = (uint)Marshal.GetLastPInvokeError();
                            continue;
                        }
                        try
                        {
                            // 520 = 2×MAX_PATH(260)，够装普通路径。
                            // ★ 内核自己用的是 <c>syscall.MAX_LONG_PATH</c>（32768，
                            //   process_windows.go:216），所以这里<b>可能</b>比它短 ——
                            //   那是<b>探针</b>的上限，不是规则的：路径真那么长时探针会截断，
                            //   但内核那条链照样拿得到。判读时别把"探针截断"当成"读不到"。
                            var name = new char[520];
                            uint chars = (uint)name.Length;
                            if (QueryFullProcessImageName(h, 0, name, ref chars) && chars > 0)
                            {
                                if (self) selfOk++;
                                else
                                {
                                    foreignOk++;
                                    if (firstPath.Length == 0)
                                        firstPath.Append(new string(name, 0, (int)chars));
                                }
                            }
                            else if (firstErr == 0)
                            {
                                firstErr = (uint)Marshal.GetLastPInvokeError();
                            }
                        }
                        finally { CloseHandle(h); }
                    }
                }
            }
            catch (Exception ex)
            {
                return ($"路径=异常 {ex.GetType().Name}", 0, 0, 0);
            }

            // ★ 判读不在这里做 —— 见 <see cref="ProcessLookupVerdict"/>：
            //   "什么读数算有戏"必须是能离线钉的纯函数，而且只看 foreignOk。
            string deniedPart = denied > 0 ? $", OpenProcess 被拒 {denied}" +
                                            (firstErr > 0 ? $"(err {firstErr})" : "") : "";
            string idlePart = badParam > 0 ? $", pid0 跳过 {badParam}" : "";
            string sample = firstPath.Length > 0 ? $", 样例={firstPath}" : "";
            return ($"路径=试 {tried} 个, 别人成功 {foreignOk}, 自己成功 {selfOk}" +
                    $"{deniedPart}{idlePart}{sample}", foreignOk, selfOk, denied);
        }

        private static string SafeHr(Exception ex) =>
            ex is COMException com ? $"0x{com.HResult:X8}" : "n/a";

        // ── P/Invoke ───────────────────────────────────────────────────────
        // ★ 四个入口全部照 mihomo 实际调用的那一组 API 写（见类注释里的源码行号），
        //   这样探针测到的就是内核将要走的那条路，不是一条"差不多"的路。
        //
        // ★★ 一律用 <see cref="LibraryImportAttribute"/> 而不是 <c>DllImport</c>：
        //   主工程开了 <c>DisableRuntimeMarshalling</c>（<c>ClashUWP.csproj:15</c>），
        //   而 <c>DllImport</c> 的 <c>SetLastError=true</c>、<c>ref</c> 参数、
        //   <c>StringBuilder</c> 参数<b>全靠运行时封送</b> —— 编译期只给 CA1420 警告，
        //   跑起来就是"AOT 下这些封送被禁止"的那一类坑（本包 AOT 发布，警告不当错误处理不行）。
        //   LibraryImport 由源生成器把封送代码写死在编译期，是这条路上的唯一正解。
        //
        // ★ BOOL 参数写 <c>int</c>、缓冲区写 <c>char[]</c>/<c>uint[]</c>：
        //   blittable 类型直接生成固定指针，不复制、不用 unsafe。
        //   参数一律裸整型，与 mihomo 的 syscall 形态一致 ——
        //   它传的就是 AF_INET=2 与 tcpTablePidConn=4（process_windows.go:64-104）。
        //   BOOL 返回值必须写明封送（SYSLIB1051 是<b>错误</b>不是警告）：
        //   <c>UnmanagedType.Bool</c> = Win32 的 4 字节 BOOL，与这两个 API 的返回类型一致。
        [LibraryImport("iphlpapi.dll", EntryPoint = "GetExtendedTcpTable", SetLastError = true)]
        private static partial uint GetExtendedTcpTable(uint[] tcpTable, ref uint tcpTableLength,
            int sort, uint afinet, uint tableClass, uint reserved);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        private static partial IntPtr OpenProcess(uint access, int inheritHandle, uint pid);

        [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool QueryFullProcessImageName(IntPtr process, uint flags,
            char[] exeName, ref uint size);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CloseHandle(IntPtr handle);

        // ── 容器位那一组（第 ⓪ 步用；与内核找进程无关，只回答"我们在哪颗笼子里"）──
        //   TOKEN_QUERY=0x0008；TokenIsAppContainer=29；TokenAppContainerSid=31（WINNT.h 的
        //   TOKEN_INFORMATION_CLASS 序：29 IsAppContainer / 30 Capabilities / 31 AppContainerSid /
        //   32 AppContainerNumber —— ★ 31 与 32 差一位就会把"读容器 SID"读成"读那个 DWORD 编号"，
        //   调用照样返回 true，只是结构里的 PSID 永远是 0；1.0.138.6 装机第一次就印成了
        //   "sid=(空 SID)"，靠这行才发现）。两个 GetTokenInformation 重载同名在 LibraryImport
        //   下不能共存，所以按缓冲区形态分开命名、EntryPoint 都指同一个导出。
        private const uint TokenQuery = 0x0008;
        private const int TokenIsAppContainer = 29;
        private const int TokenAppContainerSid = 31;

        [LibraryImport("kernel32.dll")]
        private static partial IntPtr GetCurrentProcess();

        [LibraryImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [LibraryImport("advapi32.dll", EntryPoint = "GetTokenInformation", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetTokenInformationPointer(IntPtr token, int informationClass,
            uint[] buffer, uint length, out uint returnLength);

        /// <summary>
        /// 读 <c>TokenAppContainerSid</c>（类 31）的缓冲区形态。
        ///
        /// 官方语法（learn.microsoft.com /win32/api/winnt/ns-winnt-token_appcontainer_information，
        /// 2018 至今未改）是<b>单成员</b>结构：<c>typedef struct _TOKEN_APPCONTAINER_INFORMATION { PSID TokenAppContainer; }</c>。
        /// ★★【1.0.138.9–10 在这台机上连跑三轮的读数】
        ///   ① 138.7/138.8 用三字段版（DWORD+PSID+LUID，24 字节）⇒ 印 <c>sid=(无)</c>：
        ///     那版把"调用失败"印成了"这个容器没有 SID"，是通道说谎（同 Docs/76 那一类）。
        ///   ② 138.9 第一版按官方 8 字节喂 ⇒ 装机回 <c>err=122</c> = <b>ERROR_INSUFFICIENT_BUFFER</b>
        ///     （不是 1734 BAD_LENGTH）⇒ 这台 26300 上的类 31 要写的字节数<b>比官方那份结构还大</b>，
        ///     "我们的结构抄错了"这条到此被证伪，剩下的只是"它到底要几字节"。
        ///   所以这里给一块 128 字节的缓冲，失败时把平台报的 <c>required</c> 连同错误码一起印出来：
        ///   取前 8 字节当 PSID 的依据是官方成员顺序（<c>TokenAppContainer</c> 打头）。
        ///   ★【1.0.138.10 装机收尾】③ 128 字节这一版<b>读到了</b>：
        ///     <c>sid=S-1-15-2-3843103101-…-2813617411</c>（S-1-15-2-* 正是包 SID 那一族）⇒
        ///     "这台 26300 的类 31 要写的字节数大于 24"由果证实，具体要几字节没再印
        ///     （成功分支不带 required；这条留给下次真要把尺寸写进注释时再捞，
        ///      不影响结论——容器判定用的是类 29 那个布尔，SID 只是"前台/插件可比对"的锚）。
        /// </summary>
        [LibraryImport("advapi32.dll", EntryPoint = "GetTokenInformation", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetTokenInformationBytes(IntPtr token, int informationClass,
            byte[] buffer, uint length, out uint returnLength);

        [LibraryImport("advapi32.dll", EntryPoint = "ConvertSidToStringSidW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool ConvertSidToStringSid(IntPtr sid, out IntPtr stringSid);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        private static partial IntPtr LocalFree(IntPtr handle);
    }
}
