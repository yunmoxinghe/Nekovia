using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

using Windows.ApplicationModel;
using Windows.ApplicationModel.Background;
using Windows.Networking.Vpn;

using ClashUWP.Vpn;

namespace ClashUWP.Backend
{
    /// <summary>
    /// 【更新/生命周期证据 · 启动自愈】更新强杀没有可靠的"安装前钩子"，外力（App Installer、
    /// Store、系统重启）随时可能直接收走宿主进程。本类只做两件事：
    ///
    ///   1. <b>留证据</b>：<c>Canceled</c> 回调里<b>同步</b>写一个极小文件（不走 200ms 批量日志队列）。
    ///      实测 14:40:06.639 收到 Canceled、.668 就 Suspending —— 29ms 的窗口只够落一行字，
    ///      不能当收尾钩子用。
    ///   2. <b>装后自愈</b>：下次启动读这些痕迹，判断"是不是刚被更新打断过"，
    ///      再对账 profile / PBK / 插件宿主是否真的能被平台拉起来（判据见 EvaluateAsync）。
    ///
    /// 文件分工（全在 LocalState 根）：
    ///   update-cancel.txt   插件进程写：取消时间、reason、当时是否连接态、包版本。
    ///   session-live.txt    插件进程写：最后一次已知的会话状态（1/0）+ 写入者角色（Role=Plugin），
    ///                       供启动侧判断"退出时在连着"，也是宿主 pid 的唯一可信来源。
    ///   session-ui.txt      UI 进程写：同一形状但 Role=UI。<b>不覆盖</b>宿主那份 ——
    ///                       旧写法让 UI 的 Live=0 覆盖了插件的 Live=1，读侧无法分辨 Pid 属于谁。
    ///   update-state.txt    UI 进程写：上次运行的包版本 + 是否正常退出（CleanExit）。
    ///   update-recovery.txt UI 进程写：最近一次自愈做了什么、卡在哪一步（给人看的证据）。
    ///   quit-request.txt    UI 进程写、插件宿主读后删除：一次性的"会话收尾后你自己退出"请求
    ///                       （为什么必须有它：判据见 <see cref="QuitRequestRecord"/>）。
    ///
    /// 为什么拆成多个文件而不是一个 JSON：插件宿主与 UI 是两个进程，
    /// 同一文件互相覆盖会漂；单行小文件各自写各自的，读侧合并判断。
    /// ★ 会话证据按<b>写入者角色</b>分文件（见 <see cref="SessionLiveRecord"/>）：
    ///   pid 的语义必须绑定"这是哪个进程写的"，否则 UI pid 会被当成宿主 pid。
    /// </summary>
    internal static class UpdateRecovery
    {
        private const string StateFile = "update-state.txt";
        private const string CancelFile = "update-cancel.txt";
        private const string ResultFile = "update-recovery.txt";

        /// <summary>本进程是不是 vpnClient 宿主（App.Main 里按参数判定）。</summary>
        internal static bool IsPluginHost;

        private static string Dir => LocalState.Folder.Path;

        private static string PathOf(string name) => Path.Combine(Dir, name);

        /// <summary>
        /// Canceled 回调专用：同步写，保证进程在 29ms 内被收走也能留下这一行。
        /// 只落证据，不做任何恢复动作（恢复留给下次启动）。
        /// </summary>
        internal static void MarkCanceled(BackgroundTaskCancellationReason reason, bool sessionLive)
        {
            string text =
                $"Time={DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)}\r\n" +
                $"Reason={reason}\r\n" +
                $"SessionLive={sessionLive}\r\n" +
                $"Version={RollingLog.PackageVersion()}\r\n" +
                $"Role={SessionLiveRecord.PluginRole}\r\n" +
                $"Pid={Environment.ProcessId}\r\n";
            WriteSync(CancelFile, text);
        }

        /// <summary>
        /// 会话状态变化时（Connect 成功 / 失败收尾 / Disconnect）同步落一版。
        /// ★ 写入者角色决定文件：插件宿主写 <c>session-live.txt</c>，UI 写 <c>session-ui.txt</c>。
        ///   这样 UI 的 Live=0 不会覆盖宿主会话的 pid；Live 与 Pid 也总是同一个写入者。
        /// </summary>
        internal static void NoteSessionLive(bool live)
        {
            string role = IsPluginHost ? SessionLiveRecord.PluginRole : SessionLiveRecord.UiRole;
            WriteSync(SessionLiveRecord.FileFor(role),
                SessionLiveRecord.Format(live, role, DateTime.Now,
                    RollingLog.PackageVersion(), Environment.ProcessId));
        }

        /// <summary>
        /// 同步、原子地覆盖一个小文件。先写 .tmp 再 Move，避免读侧拿到半截内容。
        /// 失败不抛：证据文件写不了也不能把 Canceled 回调或拨号路径带崩。
        /// </summary>
        private static void WriteSync(string name, string text)
        {
            try
            {
                string path = PathOf(name);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                File.Move(tmp, path, true);
            }
            catch (Exception ex)
            {
                RollingLog.Warn("update-recovery", $"写 {name} 失败：{ex.GetType().Name}: {ex.Message}");
            }
        }

        internal static string ReadTextOrEmpty(string name)
        {
            try
            {
                string path = PathOf(name);
                return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
            }
            catch
            {
                return "";
            }
        }

        /// <summary>UI 进程正常退出时调用：把上一次运行标成 CleanExit=true。</summary>
        internal static void MarkCleanExit()
        {
            string old = ReadTextOrEmpty(StateFile);
            string started = Field(old, "StartedAt");
            WriteSync(StateFile,
                $"Version={RollingLog.PackageVersion()}\r\n" +
                $"StartedAt={(string.IsNullOrEmpty(started) ? DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : started)}\r\n" +
                "CleanExit=true\r\n");
        }

        /// <summary>
        /// 读插件宿主最后落盘的进程号（session-live.txt 优先，update-cancel.txt 兜底）。
        /// ★ 只接受<b>插件宿主</b>写下的 pid（Role=Plugin）；角色未知或旧格式一律不可信，
        ///   调用方必须按 <see cref="HostPidSource"/> 分流，不能把"不可信"当成"没有宿主"。
        /// 兼容入口：只要 pid，不区分来源（新代码应直接用 <see cref="ReadHostPidEvidence"/>）。
        /// </summary>
        internal static int ReadHostPid() => ReadHostPidEvidence().Pid;

        /// <summary>
        /// 带来源的宿主 pid 证据：None=从没有过记录，Trusted=插件写的可用 pid，
        /// Untrusted=有记录但不是插件写的（UI 覆盖 / 旧格式）—— 既不能判"活着"也不能放行。
        /// ★【断开并退出】用它核实"宿主进程真的没了" —— AppContainer 里枚举进程看不见别人，
        ///   唯一可信的宿主身份是插件自己写下的 pid（见 Docs 里那只只看得见自己的探针读数）。
        /// </summary>
        internal static HostPidEvidence ReadHostPidEvidence() =>
            SessionLiveRecord.ReadHostPid(
                ReadTextOrEmpty(SessionLiveRecord.PluginFile),
                ReadTextOrEmpty(CancelFile));

        /// <summary>读插件进程落下的"最后一次已知会话状态"（非插件角色/旧格式不采信）。</summary>
        internal static (bool Live, DateTime Time) ReadSessionState() =>
            SessionLiveRecord.ReadSessionState(ReadTextOrEmpty(SessionLiveRecord.PluginFile));

        // ── 「断开并完全退出」的跨进程握手 ────────────────────────────────
        // UI 进程只能要求平台断开会话，而断开之后宿主是被「挂起」不是被终止（判据见 Docs/91）。
        // 包还被这只挂起的进程映射着 ⇒ 更新只能延后注册。要让 pid 真的消失，只有宿主自己调 Exit，
        // 于是这一来一回需要一个不落 UI 就说不清的一次性请求。形状与判据见 QuitRequestRecord。

        /// <summary>
        /// UI 进程在要求平台断开<b>之前</b>立一次"宿主收尾后自己退出"的请求。
        /// ★ 顺序不能反：请求写晚了（等 <c>Disconnect</c> 回来再写）就没人读了 ——
        ///   插件的收尾正好发生在那次断开里面。
        /// </summary>
        internal static void MarkQuitRequested()
        {
            WriteSync(QuitRequestRecord.File, QuitRequestRecord.Format(
                Environment.ProcessId, DateTime.Now, RollingLog.PackageVersion()));
        }

        /// <summary>
        /// 插件宿主在会话收尾（deferral 已全部 Complete）之后取走请求。
        /// ★【删除由读取方负责，UI 不许在 finally 里删】<c>GracefulTeardown</c> 的"收到尾"判据是
        ///   连续两轮非 <c>Connected</c>，而 <c>Disconnecting</c> 也算非 Connected ⇒ UI 那边宣布
        ///   "会话收干净"时，平台的 <c>Disconnect</c> 回调完全可能还没跑到插件这一侧。
        ///   那时 UI 抢先删文件 = 把请求丢掉，宿主继续挂起，用户再点一次也救不回来
        ///   （第二次点的时候根本没有会话，收尾路径不会再走一遍）。
        ///   所以：<b>读的人删</b>；没人读就靠 TTL 自然失效，下一段会话不会误杀。
        /// </summary>
        internal static QuitRequestVerdict TakeQuitRequest()
        {
            QuitRequestVerdict verdict = QuitRequestRecord.Evaluate(
                ReadTextOrEmpty(QuitRequestRecord.File), Environment.ProcessId, DateTime.Now);

            // Requested 用掉了要销账；Expired 是垃圾，顺手清掉，别让它在盘上漂着冒充证据。
            if (verdict == QuitRequestVerdict.Requested || verdict == QuitRequestVerdict.Expired)
                ClearQuitRequest();

            return verdict;
        }

        /// <summary>删除退出请求（幂等、不抛）。</summary>
        internal static void ClearQuitRequest()
        {
            try
            {
                string path = PathOf(QuitRequestRecord.File);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                RollingLog.Warn("update-recovery",
                    $"清 {QuitRequestRecord.File} 失败：{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// 启动侧自愈对账。<b>只在 UI 进程的启动对账里调用一次</b>。
        /// 返回给界面的提示行；空串表示"上次不是更新场景，什么都没做"。
        ///
        /// 触发条件（满足任一）：
        ///   · 包版本变了；
        ///   · Canceled 证据存在，且原因=<c>ServicingUpdate</c>（更新确实来抢过包）。
        /// ★ 取消原因 <c>ExecutionTimeExceeded</c>（后台任务固定的 3 分钟循环）与"取消时是否连接态"
        ///   <b>不再</b>算触发条件：它们只作为证据留在 update-cancel.txt / session-live.txt。
        ///   旧写法把"常规循环取消 + 当时连着"当成更新嫌疑，于是每次启动都跑一遍完整自检链
        ///   （19:50:10 那次就是误触发）。
        /// 没有更新嫌疑时并不"什么都不查"：<see cref="CheckHealthAsync"/> 仍然只读地看
        ///   包状态 / PBK / VPN 条目，硬故障照样给人话提示，只是不跑对账与宿主探测。
        ///
        /// 为什么不能只看"profiles 建好了"：上一次实测 profile 重建成功、连接照旧失败，
        /// 根因是包族停在 DeploymentInProgress, Servicing，平台拒绝激活插件宿主。
        /// 所以这里必须走到"宿主能否被真的拉起来"这一步（判据见 VerifyHostActivationAsync）。
        /// </summary>
        internal static async Task<string> EvaluateAsync()
        {
            string current = RollingLog.PackageVersion();
            string prevState = ReadTextOrEmpty(StateFile);
            string cancel = ReadTextOrEmpty(CancelFile);
            bool prevLive = ReadSessionState().Live;

            string prevVersion = Field(prevState, "Version");
            string reason = Field(cancel, "Reason");
            bool cancelLive = Field(cancel, "SessionLive").Equals("True", StringComparison.OrdinalIgnoreCase);
            bool versionChanged = !string.IsNullOrEmpty(prevVersion) &&
                                  !string.Equals(prevVersion, current, StringComparison.OrdinalIgnoreCase);
            // ★【本轮】只认"包版本变了"或"取消原因就是 ServicingUpdate"。
            //   cancelLive / prevLive 只留给日志与证据文件，不再参与触发判定。
            bool suspect = versionChanged ||
                           (cancel.Length > 0 && reason == nameof(BackgroundTaskCancellationReason.ServicingUpdate));

            // 本次启动先记"未正常退出"；正常退出时 Exiting 会把 CleanExit 改成 true。
            WriteSync(StateFile,
                $"Version={current}\r\n" +
                $"StartedAt={DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}\r\n" +
                "CleanExit=false\r\n");

            if (!suspect)
                return await CheckHealthAsync(versionChanged, reason, cancelLive, prevLive);

            var sb = new StringBuilder();
            sb.AppendLine($"触发: versionChanged={versionChanged} prevVersion={prevVersion} now={current}");
            sb.AppendLine($"      cancelReason={reason} cancelLive={cancelLive} prevSessionLive={prevLive}");

            // ① 包状态：DeploymentInProgress / Servicing 时，激活会被平台挡在进程创建之前。
            PackageStatus status = Package.Current.Status;
            sb.AppendLine($"包状态: DeploymentInProgress={status.DeploymentInProgress} Servicing={status.Servicing} " +
                          $"NeedsRemediation={status.NeedsRemediation} VerifyIsOK={status.VerifyIsOK()}");
            if (status.DeploymentInProgress || status.Servicing)
                return Fail("更新还没装完", sb, "系统仍把本应用标成「升级进行中/维护中」，此时系统不会拉起 VPN 插件（不是外层服务器的问题）。请重启系统后再试。");
            if (status.NeedsRemediation || !status.VerifyIsOK())
                return Fail("应用包状态异常", sb, "系统认为本应用包已损坏或不可用，需要按「设置 → 应用 → 修复/重置」或重新部署后再试。");

            // ② profile / PBK：Reconcile 会补建缺失的系统 profile（含订阅条目）。
            string sync = await ProfileGate.ReconcileAsync("更新后自愈");
            sb.AppendLine($"profile对账: {sync}");
            if (!await VpnProfileSetup.OurProfileExistsAsync())
                return Fail("VPN 条目缺失", sb, "系统里的 ClashUWP VPN 条目仍然不存在，重建没有生效。请按「断开 → 重新打开应用」再试；仍不行就重新部署。");

            string pbk = Path.Combine(LocalState.Folder.Path, "rasphone.pbk");
            bool pbkOk = File.Exists(pbk) && new FileInfo(pbk).Length > 0;
            sb.AppendLine($"pbk: exists={File.Exists(pbk)} size={(File.Exists(pbk) ? new FileInfo(pbk).Length : 0)}");
            if (!pbkOk)
                return Fail("VPN 配置文件不可读", sb, "系统侧的 VPN 配置（rasphone.pbk）不存在或为空，重建失败。请重新打开应用让系统重写；仍不行就重新部署。");

            // ③ 已有活动会话时不并行拨探测（官方建模：至多一条会话）。
            VpnPlugInProfile? live = await VpnProfileSetup.FindActiveSessionAsync();
            if (live != null)
            {
                sb.AppendLine($"已有活动会话 [{live.ProfileName}]，跳过宿主验证");
                WriteResult(sb);
                return "更新后检测到 VPN 已连接，已跳过宿主自检；断开会话后重启应用可完成验证。";
            }

            // ④ 真实验证宿主能否被拉起：拨一条只含文档保留段路由的探测条目，
            //    以"插件进程把 session-live 置 1"作为宿主确实跑起来的判据（不能只看 Connect 返回值）。
            (bool hostOk, string hostDetail) = await VpnProfileSetup.VerifyHostActivationAsync();
            sb.AppendLine($"宿主验证: ok={hostOk} {hostDetail}");
            if (!hostOk)
                return Fail("VPN 插件宿主未被拉起", sb,
                    "更新后自检失败：系统没能启动本应用的 VPN 插件宿主（不是外层服务器的问题）。通常是升级/包状态异常；请重启系统后再试。");

            WriteResult(sb);
            WriteSync(CancelFile, "");
            NoteSessionLive(false);
            return "更新已应用，VPN 组件自检通过（条目、配置、插件宿主均可用）。";
        }

        /// <summary>
        /// 常规启动的轻量体检：<b>只读</b>包状态、PBK、VPN 条目，发现硬故障就给一句人话。
        /// 不跑 profile 对账、不拨探测条目 —— 那两步只在"有更新嫌疑"时跑完整链。
        /// 与完整链的差别只是"深不深"，判据与提示口径保持一致（同样的坏状态给同样的处置）。
        /// </summary>
        private static async Task<string> CheckHealthAsync(
            bool versionChanged, string reason, bool cancelLive, bool prevLive)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"常规启动体检（未触发更新自检）: versionChanged={versionChanged} " +
                          $"cancelReason={reason} cancelLive={cancelLive} prevSessionLive={prevLive}");

            PackageStatus status = Package.Current.Status;
            sb.AppendLine($"包状态: DeploymentInProgress={status.DeploymentInProgress} Servicing={status.Servicing} " +
                          $"NeedsRemediation={status.NeedsRemediation} VerifyIsOK={status.VerifyIsOK()}");
            if (status.DeploymentInProgress || status.Servicing)
                return Fail("更新还没装完", sb, "系统仍把本应用标成「升级进行中/维护中」，此时系统不会拉起 VPN 插件（不是外层服务器的问题）。请重启系统后再试。");
            if (status.NeedsRemediation || !status.VerifyIsOK())
                return Fail("应用包状态异常", sb, "系统认为本应用包已损坏或不可用，需要按「设置 → 应用 → 修复/重置」或重新部署后再试。");

            string pbk = Path.Combine(Dir, "rasphone.pbk");
            bool pbkExists = File.Exists(pbk);
            long pbkSize = pbkExists ? new FileInfo(pbk).Length : 0;
            sb.AppendLine($"pbk: exists={pbkExists} size={pbkSize}");
            if (!pbkExists || pbkSize == 0)
                return Fail("VPN 配置文件不可读", sb, "系统侧的 VPN 配置（rasphone.pbk）不存在或为空。请点「建/重建 profile」或重新打开应用让系统重写；仍不行就重新部署。");

            bool profileExists = await VpnProfileSetup.OurProfileExistsAsync();
            sb.AppendLine($"profile: exists={profileExists}");
            if (!profileExists)
                return Fail("VPN 条目缺失", sb, "系统里没有本应用的 VPN 条目。请点「建/重建 profile」；仍不行就重新部署。");

            // 常规启动不落 update-recovery.txt（那一份只记"自检做过什么"），
            // 但取消证据存在时要在日志里说清"看见了、判断为常规循环、没有升级为自检"。
            if (cancelLive || prevLive || reason.Length > 0)
                RollingLog.Info("update-recovery",
                    $"常规启动：跳过更新自检（体检通过）cancelReason={reason} " +
                    $"cancelLive={cancelLive} prevSessionLive={prevLive}");
            return "";
        }

        private static string Fail(string title, StringBuilder detail, string message)
        {
            detail.AppendLine($"结果: 失败（{title}）");
            WriteResult(detail);
            RollingLog.Warn("update-recovery", $"{title}: {detail.ToString().Replace("\r\n", " | ")}");
            return message;
        }

        private static void WriteResult(StringBuilder detail)
        {
            detail.AppendLine($"Time={DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
            WriteSync(ResultFile, detail.ToString());
        }

        private static string Field(string text, string key)
        {
            foreach (string line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = line.IndexOf('=');
                if (eq > 0 && line.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                    return line.Substring(eq + 1).Trim();
            }
            return "";
        }

    }
}
