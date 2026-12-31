// AppService 通道 —— 本工具与主应用之间唯一的那根线。
//
// 【通道选型没变过，但值得留在这】主应用清单声明的是 in-app AppService「Nekovia.Debug」
//   （无 EntryPoint）⇒ 连接激活的是<b>主进程</b>的 App.OnBackgroundActivated，
//   VpnSession / 健康哨兵 / DebugCommandLoop 的状态全部可及。
//   选 background-task AppService 会另起一个空壳宿主进程，那边什么状态都没有。
//
// 【协议】请求 ValueSet{["cmd"]=一行命令}，响应 ValueSet{["out"]=原文} 或 ValueSet{["error"]=原因}。
//   与 LocalState\debug-cmd.txt 文件回路逐字同义 —— 两条通道一份命令表，
//   复盘"哪条命令在什么时候被谁下发过"时不能因为走了新门就查不到。
//
// 【为什么要从 Program.cs 抽出来】以前"连接 + 发送 + 超时 + 错误码"这套只写在 Main 里，
//   guard 要做兜底断开就得再抄一遍；抄一遍就意味着两处对 15s 连接超时
//   这个实测结论的处理可能漂。现在命令透传 / guard 兜底 / doctor 体检共用这一份。
//
// ★ 15s 连接超时是实测结论不是拍的：服务端还没声明该 AppService 时，
//   OpenAsync 不快速失败而是<b>无限挂起</b>（平台在尝试激活主应用进程，2026-10-18 实测），
//   不给连接套超时，CLI 就会无声卡死 —— 对自动化来说卡死比报错严重得多。

using Windows.ApplicationModel.AppService;
using Windows.Foundation.Collections;
using Windows.Management.Deployment;

namespace Nekovia.Cli;

internal static class AppServiceChannel
{
    /// <summary>主应用清单里声明的 AppService 名。</summary>
    public const string ServiceName = "Nekovia.Debug";

    /// <summary>
    /// 主应用 Package.appxmanifest 的 Identity <b>Name</b>（现读为证：
    /// <c>Nekovia/Package.appxmanifest</c> 的 <c>Identity/@Name</c> 与装机
    /// <c>Get-AppxPackage</c> 都是 <c>8B8CC4F4.ClashUWP</c>）。
    /// ★★★ 这里<b>必须保留 ClashUWP</b>，不是漏改：产品名已改为 Nekovia，但
    ///   <c>8B8CC4F4.ClashUWP</c> 是 Partner Center 为产品 <c>9NV6BMCQ21G1</c> 预留的
    ///   **包身份**（现读 <c>Nekovia/Package.StoreAssociation.xml</c> 的
    ///   <c>&lt;MainPackageIdentityName&gt;</c> / <c>&lt;ReservedName&gt;</c>）。
    ///   改掉它等于换一个没有被商店预留的包，上传会按"无效的包族名"退回；
    ///   PFN、LocalState 目录名、注册表里的 PackageId 也都由它派生。产品名与包身份是两回事。
    /// 存 Name、运行时反查 PFN 而不是把 PFN 写死，是因为<b>只有</b> FamilyName 的发布者 hash
    /// 后缀会随签名证书变；换证书时不必来改这里。
    /// ★【1.0.2 → 1.0.3 · Docs/38 §3.4 F5 · 现读 git 历史为证】这里原先写死的是
    ///   <c>421769c5-17f4-4287-b6c1-193222d21e14</c>，<b>在它写下来那天是对的</b>：主清单的
    ///   Identity Name 一直到 <c>3b11f69</c>（1.0.74→1.0.75 那笔）才从那个 GUID 改成
    ///   <c>8B8CC4F4.ClashUWP</c>（顺带换了包家族哈希 ⇒ 老包与新包是两个家族，LocalState 不互通）。
    ///   ⇒ 真根因不是"当初抄错"，是<b>改名那次没有把 CLI 的发现逻辑一起改</b>，
    ///     于是 <c>nekovia-cli profiles</c> / <c>status</c> 这类不带 <c>--pfn</c> 的命令
    ///     从 1.0.75 起<b>一律</b>走到"找不到目标包"（退出码 4），只有手工传 <c>--pfn</c> 才能用 ——
    ///     本工具宣称的"拿过来就会用"这条设计目标从那时起就没成立过，而 <c>Docs/13:93</c>
    ///     那句"主包 Identity Name 是那个 GUID"也从此是<b>历史形态</b>。
    /// </summary>
    // test/gowinrt 试验分支：指向独立试验身份，避免 CLI 误连正式包。
    public const string TargetPackageName = "NekoviaGoWinrt.Experiment";

    /// <summary>连接阶段固定超时（秒）：覆盖主应用冷启动，又不放任平台无限挂起。</summary>
    private const int OpenTimeoutSec = 15;

    /// <summary>
    /// 一次下发的结果。<see cref="Code"/> 直接用进程退出码口径，
    /// 调用方（Main / guard / doctor）据此决定打印什么、返回什么。
    /// <see cref="Transient"/> 只给"只读命令自动重试一次"用（见 <see cref="SendAsync"/>）：
    /// 它表示"这一枪没送达/没答回来"，而不是"命令执行了并失败"。
    /// </summary>
    internal readonly record struct Reply(int Code, string Text, bool Transient = false);

    /// <summary>目标包信息：PFN + 已装版本号。</summary>
    internal readonly record struct Package(string FamilyName, string Version);

    /// <summary>按 Identity Name 反查当前用户已装包（full-trust 桌面进程可直接用 PackageManager）。</summary>
    public static Package? FindTargetPackage()
    {
        try
        {
            var pm = new PackageManager();
            var pkg = pm.FindPackagesForUser("")
                         .FirstOrDefault(p => string.Equals(p.Id.Name, TargetPackageName,
                                                            StringComparison.OrdinalIgnoreCase));
            if (pkg is null) return null;
            // 版本号手工拼而不是 ToString()：CsWinRT 生成的 PackageVersion 结构体
            // 在 AOT 下的 ToString 形态不是"1.0.72.0"这种四段，别让它出现在 doctor 的行里。
            var v = pkg.Id.Version;
            return new Package(pkg.Id.FamilyName, $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}");
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 把一行命令发给主应用并等回话。
    /// 不抛异常 —— 所有失败形态都折成 Reply.Code，调用方只需 switch 退出码。
    ///
    /// 【★ 只读命令的一次性自动重试】<c>AppServiceResponseStatus.Failure</c> 在实测里代表
    ///   "服务端没把应答发回来"（进程正在退出/被挂起），原样重跑一次是安全的，
    ///   也常能好（见 <see cref="StatusHint"/> 的口径）。但重试对<b>写命令</b>是危险的：
    ///   connect/disconnect 可能已经执行过，重发等于再拨一次。所以默认不重试，
    ///   只有调用方明确说"这条是只读"（<paramref name="retryReadOnly"/>）才重试一次。
    /// 【★ 两枪都有上限，且只在前一枪很快失败时重试】OpenAsync 15s、
    ///   SendMessageAsync 用调用方给的口令超时；再加"总耗时没超过 5s 才重试"——
    ///   已经等了很久再重来只会把自动化拖得更久。
    /// </summary>
    public static async Task<Reply> SendAsync(
        string cmd, string? pfnOverride, int timeoutSec, bool retryReadOnly = false)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Reply first = await SendOnceAsync(cmd, pfnOverride, timeoutSec);
        if (!retryReadOnly || !first.Transient || sw.Elapsed >= TimeSpan.FromSeconds(5))
            return first;
        // 300ms 让主应用把上一枪的收尾做完；第二枪就是最终答复。
        await Task.Delay(300);
        return await SendOnceAsync(cmd, pfnOverride, timeoutSec);
    }

    private static async Task<Reply> SendOnceAsync(string cmd, string? pfnOverride, int timeoutSec)
    {
        string? pfn = pfnOverride ?? FindTargetPackage()?.FamilyName;
        if (pfn is null)
            return new Reply(ExitCodes.PackageNotFound,
                $"找不到目标包（Name={TargetPackageName}）—— Nekovia 未安装？先跑 doctor 看包在不在");

        using var conn = new AppServiceConnection
        {
            AppServiceName = ServiceName,
            PackageFamilyName = pfn,
        };

        AppServiceConnectionStatus status;
        try
        {
            status = await conn.OpenAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(OpenTimeoutSec));
        }
        catch (TimeoutException)
        {
            return new Reply(ExitCodes.AppUnreachable,
                $"连接超时（{OpenTimeoutSec}s）：服务端未声明 AppService「{ServiceName}」或主应用激活被挂起");
        }
        catch (Exception ex)
        {
            return new Reply(ExitCodes.AppUnreachable, $"OpenAsync 异常: {ex.Message}", Transient: true);
        }

        if (status != AppServiceConnectionStatus.Success)
        {
            // AppUnavailable 最常见：主应用没在跑且 in-app 激活被挂起/拒绝；
            // AppServiceUnavailable：服务名没对上（服务端还没声明 Nekovia.Debug）。
            string hint = status switch
            {
                AppServiceConnectionStatus.AppNotInstalled => "目标包未安装",
                AppServiceConnectionStatus.AppUnavailable => "主应用不可用（没在跑且激活被拒/挂起）—— 可先跑 doctor",
                AppServiceConnectionStatus.AppServiceUnavailable => $"主应用没声明服务「{ServiceName}」（装的版本太旧？）",
                _ => "",
            };
            // 只有 AppUnavailable 是"这次没握上手"的可重试形态；未安装/服务未声明重试也没用。
            return new Reply(ExitCodes.AppUnreachable,
                $"连接失败: {status}{(hint.Length == 0 ? "" : $"（{hint}）")} service={ServiceName}, pfn={pfn}",
                Transient: status == AppServiceConnectionStatus.AppUnavailable);
        }

        AppServiceResponse resp;
        try
        {
            resp = await conn.SendMessageAsync(new ValueSet { ["cmd"] = cmd })
                             .AsTask().WaitAsync(TimeSpan.FromSeconds(timeoutSec));
        }
        catch (TimeoutException)
        {
            return new Reply(ExitCodes.Timeout, $"命令超时（{timeoutSec}s）: {cmd}");
        }
        catch (Exception ex)
        {
            return new Reply(ExitCodes.AppUnreachable, $"SendMessageAsync 异常: {ex.Message}", Transient: true);
        }

        if (resp.Status != AppServiceResponseStatus.Success)
        {
            // Failure / ResourceLimitsExceeded / AppUnavailable = "这一枪没答回来"，可重试；
            // MessageSizeTooLarge 是请求本身太大，重发只会再撞一次。
            bool transient =
                resp.Status == AppServiceResponseStatus.Failure ||
                resp.Status == AppServiceResponseStatus.ResourceLimitsExceeded ||
                (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) &&
                 resp.Status == AppServiceResponseStatus.AppUnavailable);
            return new Reply(ExitCodes.ServerError, StatusHint(resp.Status, cmd), Transient: transient);
        }

        if (resp.Message.TryGetValue("error", out object? err))
            return new Reply(ExitCodes.ServerError, err?.ToString() ?? "(服务端给了空 error)");

        return new Reply(ExitCodes.Ok,
            resp.Message.TryGetValue("out", out object? outText) ? outText?.ToString() ?? "" : "");
    }

    /// <summary>
    /// 应答状态不是 Success 时的人话原文。
    /// 【为什么要展开】以前这里只回一句 <c>响应状态异常: Failure</c>，读的人无从判起。
    ///   成员名现读投影元数据为证（<c>Microsoft.Windows.SDK.NET.dll</c> 里的
    ///   <c>Windows.ApplicationModel.AppService.AppServiceResponseStatus</c>）：
    ///   Success / Failure / ResourceLimitsExceeded / Unknown / RemoteSystemUnavailable /
    ///   MessageSizeTooLarge / AppUnavailable / … —— 这几件事形态完全不同，
    ///   合并成一句"异常"就是把取证成本转嫁给下一个人。
    ///   实测踩过：<c>logs</c> 回过一次 Status=Failure（内核日志流那 12s 里主应用没能把应答发回来），
    ///   同时 doctor 全绿 —— 只给"异常"两个字就只能重跑碰运气。
    /// </summary>
    private static string StatusHint(AppServiceResponseStatus s, string cmd)
    {
        // AppUnavailable 这个成员本身要 19041+（清单最低 17763 ⇒ CA1416 只认显式版本闸，
        // switch 的 when 子句不算），所以提到外面判。
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) &&
            s == AppServiceResponseStatus.AppUnavailable)
            return $"主应用此刻不可用（没在跑且激活被拒）：{cmd} —— 先打开一次 Nekovia 前台，或跑 doctor 看激活形态";

        return s switch
        {
            AppServiceResponseStatus.Failure =>
                $"主应用没把这条请求的应答发回来（Status=Failure；常见于请求送出时进程正在退出/被挂起，" +
                $"或 handler 没走到 SendResponseAsync）：{cmd} —— 先原样重跑一次；仍失败就跑 doctor，" +
                "或改用文件回路 LocalState\\debug-cmd.txt 对照（它不依赖 IPC 通路）",
            AppServiceResponseStatus.ResourceLimitsExceeded =>
                $"主应用被后台任务资源上限掐住了，请求没跑完：{cmd} —— 稍等再试；连续出现说明前台进程正被系统限流",
            AppServiceResponseStatus.MessageSizeTooLarge =>
                $"应答超出 AppService 消息上限（{cmd}）—— 少要点行：logtail 的行数上限 400，conf 是整份配置 dump",
            _ => $"应答状态异常（{s}）：{cmd} —— 见 --help 的退出码表；反复出现先跑 doctor，再用文件回路对照",
        };
    }
}

/// <summary>
/// 退出码 —— 与 --help 里那行说明、以及 CommandCatalog.JsonText() 的 exitCodes 段同源。
/// 【为什么单独成一个类型】自动化脚本判的是退出码，不是文案；
/// 把数字集中在一处，改文案时不会把码表改漂。
/// ★ 4 是"参数/包发现"一个桶（PackageNotFound 与 Usage 同码，历史上就这么定的），
///   所以机器判读要看 --json 的 text/notes，别指望 4 能区分"没装包"和"写错参数"。
/// </summary>
internal static class ExitCodes
{
    public const int Ok = 0;
    public const int AppUnreachable = 2;
    public const int ServerError = 3;
    public const int PackageNotFound = 4;
    public const int Usage = 4;
    public const int Timeout = 5;
    public const int SelfTestFailed = 6;
    public const int ForceRequired = 7;
    public const int GuardDisconnected = 8;
    public const int GuardActionFailed = 9;
    public const int GuardDryRun = 10;

    // ── 结构化状态（snapshot）的失败分类码 ─────────────────────────────
    // ★ 只用于 snapshot 这类"状态读数"的动词：它带结构化 failure，脚本可据此
    //   区分"没配置 / 需要用户 / 临时可重试"，而不是一律非零。
    //   已有动词（status / connect / profiles …）的码表一个不动，见 ExitCodes 上面的注释。
    /// <summary>没建/没配（例如系统 VPN profile 缺失）。</summary>
    public const int NotConfigured = 11;
    /// <summary>需要用户动手（同意授权、去系统设置打开 VPN）。</summary>
    public const int NeedsUserAction = 12;
    /// <summary>临时失败，可以重试。</summary>
    public const int Retryable = 13;
    /// <summary>与进行中的操作冲突（例如 store 还没落地）。</summary>
    public const int Conflict = 14;
    /// <summary>平台/版本不支持。</summary>
    public const int Unsupported = 15;
    /// <summary>判据/内部问题。</summary>
    public const int InternalBug = 16;
}
