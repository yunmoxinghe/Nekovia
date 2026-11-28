using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

using Windows.Networking.Vpn;

using ClashUWP.Vpn;

namespace ClashUWP.Backend
{
    /// <summary>
    /// 【安装更新前置动作 · 「断开并完全退出」】一次动作做完四件事：
    ///
    ///   ⓪ <b>立请求</b>：写 <c>quit-request.txt</c>（<see cref="UpdateRecovery.MarkQuitRequested"/>），
    ///      让插件宿主在会话收尾时<b>自己退出进程</b>。放在要求断开之前 —— 平台的 <c>Disconnect</c>
    ///      回调就发生在这次断开里，晚写等于没写。为什么非要宿主自己退：见 <c>Docs/91</c> §一~§四
    ///      （平台只挂起，不终止；挂起的进程 <c>OpenProcess</c> 照样成功）。
    ///   ① <b>优雅断开</b>：复用 <see cref="Vpn.GracefulTeardown.EnsureTornDownAsync"/>（发平台断开并
    ///      <b>等</b>会话收干净），<b>不删条目</b> —— 条目归 ProfileGate/对账管，退出动作没有删除权；
    ///   ② <b>复查</b>：用 <see cref="VpnProfileSetup.ReadSessionPresenceAsync"/> 确认台上<b>没有</b>
    ///      任何会话（含探测条目）；
    ///   ③ <b>核实宿主已退出</b>：AppContainer 里枚举进程只看得见自己，所以"宿主还在不在"唯一可信的
    ///      依据是插件自己落盘的 pid（<see cref="UpdateRecovery.ReadHostPidEvidence"/>）+ <c>OpenProcess</c>。
    ///      ★ 只认插件宿主写下的 pid（Role=Plugin）：UI 也写会话证据，但写的是另一个文件；
    ///        角色未知/旧格式一律视为不可信，既不当成"宿主仍活着"，也不当成"没有宿主"而放行。
    ///      ★【2026-11-11】该 pid 等于本进程时按"无外部宿主"放行：单入口清单下 vpnClient 就活在
    ///        UI 进程里，等它退出等于等自己。
    ///
    /// ★ 只有三段都成立才回 <c>Ok</c>；前台拿到 Ok 才退出 UI。任何一段不成立都<b>不退出</b>，
    ///   把原话给人看 —— "假装退出成功"会让用户下一次更新继续撞 <c>0x80073D02</c>。
    /// ★ 失败一律进 <c>app.log</c>（tag=quit-for-update），不吞异常。
    /// </summary>
    internal static partial class QuitForUpdate
    {
        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const uint ErrorAccessDenied = 5;
        private const uint ErrorInvalidParameter = 87;

        /// <summary>等宿主进程退出的轮数 × 间隔（500ms × 20 = 最多 10s）。</summary>
        private const int HostExitPollRounds = 20;
        private const int HostExitPollMs = 500;

        private enum HostState
        {
            /// <summary>pid 已不存在（或该 pid 已被别的进程复用）⇒ 宿主确实退出。</summary>
            Gone,

            /// <summary>进程还在，且映像确实是本包的 ClashUWP.exe。</summary>
            Alive,

            /// <summary>无法核实（打开进程被拒等）—— 必须如实报，不能当成功。</summary>
            Unverifiable,
        }

        /// <summary>准备退出：置退出请求 → 断开 → 复查无会话 → 核实宿主进程已退出。</summary>
        internal static async Task<(bool Ok, string Report)> PrepareAsync()
        {
            var sb = new StringBuilder();
            try
            {
                RollingLog.Info("quit-for-update", "开始：断开并释放包（不删条目）");

                // 手动断开即解除健康哨兵：否则前台那条看门狗可能在断开后把会话拨回去。
                HealthMonitor.Cancel();

                // ★【2026-11-11 · Docs/91 §五 A】在要求断开<b>之前</b>立"宿主自己退出"的请求。
                //   为什么必须在这里：平台回调插件 <c>Disconnect</c> 就发生在这一次断开里面，
                //   请求晚一步写就等于没写。而"等宿主消失"这件事平台从来不担保 ——
                //   会话结束后平台只把宿主<b>挂起</b>（挂起可以持续数小时到数天、且不通知应用），
                //   ③ 段的 OpenProcess 对挂起进程照样成功 ⇒ 只能由宿主自己 Exit。
                //   删除由读取方（插件宿主）负责，这里不删，理由见 UpdateRecovery.TakeQuitRequest 的注释。
                UpdateRecovery.MarkQuitRequested();

                // ① 优雅断开。★ 目标必须是"当前活动会话"（订阅条目的名字不是基础 profile 的
                //   ClashUWP），不能只按基础名字找。
                VpnPlugInProfile? active = await VpnProfileSetup.FindActiveSessionAsync();
                if (active == null)
                {
                    sb.AppendLine("① 断开: 平台没有活动会话（按已断开处理）");
                }
                else
                {
                    (bool torn, string detail) = await GracefulTeardown.EnsureTornDownAsync(active);
                    sb.AppendLine($"① 断开: [{active.ProfileName}] 收尾={(torn ? "ok" : "失败")} {detail}");
                    if (!torn)
                        return Fail(sb, "会话没有确认收干净（平台仍显示它在线），现在退出并不能释放包。" +
                                       "请到 系统设置→VPN 把这条断开后再点一次。");
                }

                // ② 复查：只信"清单里没有任何会话态条目"这一条判据（连探测条目一起算）。
                SessionPresence presence = await VpnProfileSetup.ReadSessionPresenceAsync();
                sb.AppendLine($"② 会话复查: {presence}");
                if (presence == SessionPresence.Unreadable)
                    return Fail(sb, "有一条系统 VPN 条目的状态读不出来，无法确认会话已经收干净。" +
                                   "请到 系统设置→VPN 看一眼并断开后再点一次。");
                if (presence != SessionPresence.NoSession)
                    return Fail(sb, "还有一条会话没有收干净（可能是探测条目），现在退出仍会让更新撞 0x80073D02。" +
                                   "请到 系统设置→VPN 断开后再点一次。");

                // ③ 宿主进程：pid 来自插件自己的证据文件，不能用进程枚举代替。
                //    ★ 只认插件宿主写下的 pid：UI 也写会话证据，旧写法里那个 pid 属于 UI 进程
                //      （曾把用户误报成"宿主仍在"）。不可信时既不判"活着"，也不放行。
                HostPidEvidence evidence = UpdateRecovery.ReadHostPidEvidence();
                if (evidence.Source == HostPidSource.Untrusted)
                {
                    sb.AppendLine("③ 宿主: 会话证据不是插件宿主写下的（角色未知/旧格式/UI 覆盖），pid 不可信");
                    return Fail(sb, "无法在本应用容器内核实插件宿主是否已退出：会话证据文件不是插件宿主写的" +
                                   "（角色未知或旧格式）。请打开任务管理器确认没有 ClashUWP.exe（-ServerName:VpnHost）后再安装更新。");
                }
                if (evidence.Source == HostPidSource.None)
                {
                    sb.AppendLine("③ 宿主: 没有插件宿主 pid 证据（本安装以来插件还没启动过），无进程需要退出");
                    return Success(sb, "已断开：没有活动 VPN 会话，也没有需要退出的插件宿主进程。现在可以安装更新。");
                }

                int pid = evidence.Pid;

                // ★【2026-11-11】宿主 pid 就是本进程 ⇒ 没有"别人"要等。
                //   清单撤掉第二个 <Application Id="VpnHost"> 后，vpnClient 由平台按 Package 级
                //   inProcessServer 载入 UI 进程，MarkCanceled 落进 update-cancel.txt 的
                //   Role=Plugin + Pid 因此是本进程自己的 pid —— 再拿 OpenProcess 等它退出，
                //   等到的是自己，永远回"宿主仍在运行"，退出以更新这条路被自己堵死。
                //   臂 C 形状下同一分支也会出现（前台在跑时激活被路由进同一个 pid）。
                if (pid == Environment.ProcessId)
                {
                    sb.AppendLine("③ 宿主: 证据里的宿主 pid 就是本进程（插件与 UI 同进程），无外部宿主需要退出");
                    return Success(sb, "已断开：插件宿主与本进程是同一个，断开已在本进程内收尾。现在可以安装更新。");
                }

                HostState state = HostState.Unverifiable;
                string hostDetail = "";
                for (int i = 0; i < HostExitPollRounds; i++)
                {
                    (state, hostDetail) = ProbeHost(pid);
                    if (state != HostState.Alive)
                        break;
                    await Task.Delay(HostExitPollMs);
                }
                sb.AppendLine($"③ 宿主: pid={pid} state={state} {hostDetail}");
                if (state == HostState.Alive)
                    return Fail(sb, $"插件宿主进程（pid={pid}）仍在运行，现在退出它也不会释放包。" +
                                   "请稍等几秒再点一次；如果一直不退出，重启系统后再安装更新。");
                if (state != HostState.Gone)
                    return Fail(sb, $"插件宿主进程（pid={pid}）是否已退出，在本应用容器内无法核实（{hostDetail}）。" +
                                   "请打开任务管理器确认没有 ClashUWP.exe（-ServerName:VpnHost）后再安装更新。");

                return Success(sb, $"已断开：没有活动 VPN 会话，插件宿主进程（pid={pid}）已退出。现在可以安装更新。");
            }
            catch (Exception ex)
            {
                // 这一层 catches 只负责"写日志 + 给人话"，不把失败改成成功。
                RollingLog.Error("quit-for-update", "准备退出时异常", ex);
                return (false, $"准备退出时出错：{ex.GetType().Name}: {ex.Message}。" +
                               "界面没有退出，请重试或改用 系统设置→VPN 手动断开。");
            }
        }

        private static (bool Ok, string Report) Success(StringBuilder detail, string message)
        {
            detail.AppendLine("结果: 成功");
            RollingLog.Info("quit-for-update", detail.ToString().Replace("\r\n", " | "));
            return (true, message);
        }

        private static (bool Ok, string Report) Fail(StringBuilder detail, string message)
        {
            detail.AppendLine("结果: 失败");
            RollingLog.Warn("quit-for-update", detail.ToString().Replace("\r\n", " | "));
            return (false, message);
        }

        /// <summary>
        /// 按 pid 判断宿主是否还活着。
        ///   · OpenProcess 成功 ⇒ 再加一道"映像是不是 ClashUWP.exe"：pid 可能已被别的进程复用；
        ///   · ERROR_INVALID_PARAMETER(87) ⇒ pid 不存在；
        ///   · ERROR_ACCESS_DENIED(5) ⇒ 无权核实（如实回 Unverifiable，不猜）。
        /// </summary>
        private static (HostState State, string Detail) ProbeHost(int pid)
        {
            IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, 0, (uint)pid);
            if (handle == IntPtr.Zero)
            {
                uint err = (uint)Marshal.GetLastPInvokeError();
                if (err == ErrorInvalidParameter)
                    return (HostState.Gone, "OpenProcess=ERROR_INVALID_PARAMETER(87)，pid 不存在");
                if (err == ErrorAccessDenied)
                    return (HostState.Unverifiable, "OpenProcess=ERROR_ACCESS_DENIED(5)，读不到这个 pid");
                return (HostState.Unverifiable, $"OpenProcess 失败 err={err}");
            }

            try
            {
                var name = new char[260];
                uint size = (uint)name.Length;
                if (QueryFullProcessImageName(handle, 0, name, ref size) && size > 0)
                {
                    string path = new string(name, 0, (int)size);
                    if (path.IndexOf("ClashUWP.exe", StringComparison.OrdinalIgnoreCase) < 0)
                        return (HostState.Gone, $"pid 已被其他进程复用（{path}）");
                    return (HostState.Alive, $"进程在（{path}）");
                }
                return (HostState.Alive, "进程在（OpenProcess 成功，但读不到映像路径）");
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        // ★ 与 ProcessLookupProbe 同一套写法：本工程开了 DisableRuntimeMarshalling，
        //   所以必须用 LibraryImport（源生成器在编译期写死封送），不能用 DllImport。
        [LibraryImport("kernel32.dll", SetLastError = true)]
        private static partial IntPtr OpenProcess(uint access, int inheritHandle, uint pid);

        [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool QueryFullProcessImageName(IntPtr process, uint flags,
            char[] exeName, ref uint size);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CloseHandle(IntPtr handle);
    }
}
