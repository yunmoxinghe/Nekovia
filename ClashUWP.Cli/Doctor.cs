// doctor —— 一条命令回答"这台机器上 ClashUWP 到底能不能用、卡在哪一环"。
//
// 【为什么要专门做它，而不是让人自己拼命令】
//   遥控端这条链上有四个各自会断的点：包没装 → PFN 查不到 → AppService 连不上 →
//   内核没答 → 隧道没通。以前要判断得连发三四条命令（list / selftest / status / profiles），
//   而<b>不知道要发哪几条</b>恰恰就是"要学"的部分。
//   doctor 把这四步按顺序跑一遍，每一步都自带"这步失败意味着什么、下一步该干什么"，
//   并且用同一套退出码 —— 谁读都能定位，不需要先懂这个项目。
//
// 【刻意不发任何碰隧道的命令】只做 read 级：status / profiles 是纯读，
//   数据面那一步（可选 --target）也只是一次 TCP/HTTP 探测，不改路由、不拨号。
//   所以 doctor 可以在任何时候跑，包括正连着的时候。

using System.Text;

namespace ClashUWP.Cli;

internal static class Doctor
{
    private static bool _offline;
    private static bool _json;
    private static string? _targetRaw;
    private static string? _pfn;
    private static int _timeout = 20;
    private static int _probeTimeoutSec = 5;
    private static int _method = 0;   // 0 auto / 1 tcp / 2 http
    private static int _expectStatus;  // 0 = 任何响应都算通；给了就按它卡（配合 generate_204）

    /// <summary>--json 时阶段行先进这个列表，最后一次性吐成数组（人类模式逐行即时打印）。</summary>
    private static readonly List<(int Stage, string State, string Verdict, string Next)> Stages = [];

    /// <summary>阶段行之外的补充说明（比如"这条 WARN 是空闲态"），--json 时进 notes 段。</summary>
    private static readonly List<string> FreeNotes = [];

    /// <summary>
    /// 阶段 3/4 读到的结构化快照。null = 通道不通或 snapshot 解析失败。
    /// --json 时把 phase/kernelReachable/quality/failure 追加进顶层，脚本不必二次解析 text。
    /// </summary>
    private static StateInfo? _state;

    /// <summary>
    /// 阶段编号是固定的：1 包发现 · 2 WinRT/AOT 通路 · 3 AppService 通道 · 4 内核应答 ·
    /// 5 系统 profile · 6 数据面连通（只有给了 --target 才跑）。
    /// 每阶段一行 <c>阶段N · [PASS|FAIL|SKIP] · 结论 · 下一步</c>，扫一眼就知道断在哪。
    /// </summary>
    /// <param name="timeoutOverride">
    /// 来自全局 <c>--timeout</c>（Main 已在路由前把它从参数里摘走，所以这里不再自己解析 ——
    /// 两处解析同一开关必然漂）。给定时用它，否则用体检自己的 20s：
    /// doctor 读的都是纯读命令，20s 不通就是不通，等 120s 只会让人以为卡死。
    /// </param>
    public static async Task<int> RunAsync(List<string> flags, string? pfn, int? timeoutOverride, bool json)
    {
        _pfn = pfn;
        _json = json;
        Stages.Clear();
        FreeNotes.Clear();
        _state = null;
        if (timeoutOverride is > 0) _timeout = timeoutOverride.Value;
        string? err = ParseFlags(flags);
        if (err is not null)
        {
            Console.Error.WriteLine(err);
            Console.Error.WriteLine("用法: clashuwp-cli doctor [--offline] [--target <host|url>] " +
                "[--method tcp|http] [--expect 204] [--probe-timeout 5] [--timeout 20]；配 --json 出阶段数组");
            return ExitCodes.Usage;
        }

        var notes = new List<string>();
        if (!_json)
        {
            Console.WriteLine("clashuwp-cli doctor —— 逐级体检（全程只读，不碰隧道）");
            Console.WriteLine();
        }

        // ── 阶段 1 · 包发现 ────────────────────────────────────────────
        AppServiceChannel.Package? pkg = AppServiceChannel.FindTargetPackage();
        if (pkg is null)
        {
            Line(1, "FAIL", $"目标包未安装（Identity Name={AppServiceChannel.TargetPackageName}）",
                "装 ClashUWP 主包后重跑；本工具不需要主应用正在运行，但包必须在");
            notes.Add("主包缺失");
            return Finish(ExitCodes.PackageNotFound, "blocked", "第 1 步就断了，后面无从谈起");
        }
        string pfnUsed = _pfn ?? pkg.Value.FamilyName;
        Line(1, "PASS", $"已安装 v{pkg.Value.Version} · PFN={pkg.Value.FamilyName}",
            _pfn is null ? "" : $"（--pfn 覆盖了反查结果：{_pfn}）");

        if (_offline)
        {
            Line(2, "SKIP", "--offline：只做包发现", "去掉 --offline 才会连主应用");
            return Finish(ExitCodes.Ok, "package-only", "离线体检完成（只验了包在不在、PFN 与版本）");
        }

        // ── 阶段 2 · 本工具的 WinRT/AOT 通路 ───────────────────────────
        // 不重跑 selftest 的四项（那会再多等 15s），只验最关键的一条：包枚举能力可用
        // —— 第 1 步已经事实上验过了，所以这里直接判 PASS，并把"完整验法"指给用户。
        Line(2, "PASS", "PackageManager 包枚举可用（本进程 WinRT 通路通）",
            "要逐项验 AOT 投影请跑 selftest");

        // ── 阶段 3+4 · AppService 通道 + 内核应答 ──────────────────────
        // ★ 状态判据只认 snapshot：它是主应用与界面同一份投影。
        //   不再从 status 的人读原文里嗅 "mode=" 前缀 —— 服务端改一行文本，那个判据就会静默失效。
        // kernelAwake / anyConnected 留到阶段 5 之后一起判：
        //   没连着的时候内核本来就不跑，"9090 拒连"是<b>空闲态</b>不是故障；
        //   只有"会话显示已连接、内核却不应答"才是真问题。
        bool kernelAwake = false, anyConnected = false;
        AppServiceChannel.Reply snap = await AppServiceChannel.SendAsync(
            "snapshot", pfnUsed, _timeout, retryReadOnly: true);
        _state = snap.Code == ExitCodes.Ok ? StateJson.TryParse(snap.Text) : null;
        if (snap.Code == ExitCodes.Ok)
        {
            if (_state is not null)
            {
                kernelAwake = _state.KernelReachable;
                anyConnected = string.Equals(_state.Phase, "Connected", StringComparison.Ordinal);
                Line(3, "PASS", $"AppService 通道连通，主应用已应答（{StateJson.Describe(_state)}）", "");
                Line(4, kernelAwake ? "PASS" : "WARN", kernelAwake
                    ? $"内核可达（quality={_state.Quality} groupsValid={_state.GroupsValid} " +
                      $"trafficValid={_state.TrafficValid}）"
                    : $"内核不可达（kernelReachable=false quality={_state.Quality}）",
                    kernelAwake ? "" : "结合阶段5 判：没连着时这是空闲态；连着却这样 = 内核没起来，数据面一定不通");
                if (_state.Failure is { } f)
                {
                    FreeNotes.Add(StateJson.NextHint(f));
                    // ★ 快照是权威判据：它报告的 failure 必须让 VERDICT 变 issues，
                    //   哪怕阶段 3–5 各自都 PASS（例如 profile 平台侧缺失、订阅读不出）。
                    notes.Add($"状态快照报告失败: {f.Code}/{f.Category}");
                }
            }
            else
            {
                Line(3, "PASS", "AppService 通道连通，主应用已应答", "");
                Line(4, "WARN", "snapshot 原文无法解析：这一轮判不了内核活性",
                    "跑 clashuwp-cli snapshot --json 看原文；反复如此说明 CLI 解析器或主应用契约漂了");
                notes.Add("snapshot 无法解析");
            }
        }
        else
        {
            Line(3, "FAIL", $"通道不通（exit={snap.Code}）：{OneLine(snap.Text)}",
                snap.Code == ExitCodes.AppUnreachable
                    ? "主应用没在跑或装的版本没声明 ClashUWP.Debug —— 确认主包版本 ≥ 带 AppService 的那版；" +
                      "隧道出问题时改用文件回路 LocalState\\debug-cmd.txt（不依赖任何 IPC 通路）"
                    : "见 --help 的退出码表");
            Line(4, "SKIP", "通道不通，跳过内核应答", "");
            notes.Add("通道不通");
        }

        // ── 阶段 5 · 系统 VPN profile ──────────────────────────────────
        // 判据同样按服务端 ListOurProfilesAsync 的返回形状：
        //   有 profile ⇒ "共 N 条：…"；一条都没有 ⇒ "本包名下没有任何 profile"。
        AppServiceChannel.Reply profiles = await AppServiceChannel.SendAsync(
            "profiles", pfnUsed, _timeout, retryReadOnly: true);
        string profilesText = OneLine(profiles.Text);
        if (profiles.Code == ExitCodes.Ok)
        {
            bool hasOne = profilesText.StartsWith("共", StringComparison.Ordinal);
            // ★ 连接态的唯一判据仍是 snapshot 的 phase；profile 列表只回答"有没有注册 profile"，
            //   不再从它的原文里嗅 "状态=Connected"（那会让同一件事有两个判据）。
            bool connected = anyConnected;
            // 服务端会把试连用的临时 profile 标成 "[探测残留]" —— 它们本该在 probe 跑完自删，
            // 留下了就是"上一轮 probe 没收尾"，会出现在快速设置面板里，得让人知道。
            bool residue = profilesText.Contains("探测残留", StringComparison.Ordinal);
            string tag = (hasOne, connected, residue) switch
            {
                (false, _, _) => "WARN",
                (true, _, true) => "WARN",
                _ => "PASS",
            };
            Line(5, tag, hasOne ? $"{profilesText}{(connected ? "（当前有已连接会话）" : "")}"
                                : $"系统 profile：{profilesText}",
                !hasOne ? "点「建/重建 profile」，或拉取并启用一条订阅（会自动注册订阅专属 profile）"
                        : residue ? "有 [探测残留] 的临时 profile：系统设置→VPN 里删掉它们，或跑 recreate 重建"
                                  : "");
            if (!hasOne) notes.Add("系统 profile 缺失");
            else if (residue) notes.Add("存在探测残留 profile");
        }
        else
        {
            Line(5, "SKIP", $"读不到系统 profile（exit={profiles.Code}）：{profilesText}", "");
            notes.Add("profile 读不到");
        }

        // 阶段 4 的 WARN 到这里才有参照物可判（通道通才有 kernelAwake 与 anyConnected 两个事实）：
        //   · 没连着 + 内核不应答 ⇒ 空闲态，不记 issue（不然每次体检都无病呻吟）；
        //   · 连着 + 内核不应答 ⇒ 真故障：前台说在跑，REST 却拒连，数据面必然不通。
        bool channelOk = snap.Code == ExitCodes.Ok;
        if (channelOk && !kernelAwake)
        {
            if (anyConnected) notes.Add("会话已连接但内核不应答");
            else FreeNotes.Add("说明：阶段4 的 WARN 是空闲态 —— 没有已连接会话时内核本来就不跑，这不算故障。");
        }

        // ── 阶段 6 · 数据面连通（可选）─────────────────────────────────
        if (_targetRaw is null)
        {
            Line(6, "SKIP", "未给 --target：没做数据面连通判定",
                "要判「隧道现在到底通不通」请给目标：doctor --target 223.5.5.5:443 " +
                "或 --target https://www.google.com/generate_204 --expect 204");
        }
        else if (!Probe.TryParse(_targetRaw, out Target t, out string? pe))
        {
            Line(6, "FAIL", $"--target 写法有问题：{pe}", "改成 host / host:port / https://host/path");
            notes.Add("目标写法错误");
        }
        else
        {
            string method = _method switch { 1 => "tcp", 2 => "http", _ => t.Scheme.Length > 0 ? "http" : "tcp" };
            if (method == "http" && t.Scheme.Length == 0) t = t with { Scheme = "https" };
            (bool ok, string why) = method == "http"
                ? await Probe.HttpAsync(t, _probeTimeoutSec, _expectStatus, false)
                : await Probe.TcpAsync(t, _probeTimeoutSec);
            Line(6, ok ? "PASS" : "FAIL", $"{method} {t.Describe} → {why}",
                ok ? "" : "注意 fake-ip 下域名恒解析成功，所以「建不起连」就是隧道没真通；" +
                          "连着的时候这条失败 ⇒ 跑 guard 自动拆，或手工 disconnect");
            if (!ok) notes.Add("数据面不通");
        }

        string verdict = notes.Count == 0 ? "ok" : "issues";
        string reason = notes.Count == 0
            ? "包、通道、profile 就位" +
              (channelOk && !kernelAwake ? "（当前空闲：没有已连接会话，内核未起）" : "，内核应答正常") +
              (_targetRaw is null ? "；未做数据面判定，加 --target 才做" : "；数据面连通已验")
            : string.Join("；", notes);
        return Finish(notes.Count == 0 ? ExitCodes.Ok : ExitCodes.ServerError, verdict, reason);
    }

    /// <summary>
    /// 收口：人类模式打 VERDICT 行，--json 把六阶段 + 结论 + 退出码一次吐成单行 JSON。
    /// 【为什么退出码也进 JSON】doctor 有 issues 时回 3，而 3 在透传里是"服务端报错"——
    ///   读 JSON 的人不必去记这层复用，看 exit 与 verdict 两个字段就够。
    /// </summary>
    private static int Finish(int code, string verdict, string reason)
    {
        if (!_json)
        {
            foreach (string n in FreeNotes) Console.WriteLine($"[doctor] {n}");
            Console.WriteLine();
            Console.WriteLine($"[doctor] VERDICT={verdict} —— {reason}");
        }
        else
        {
            var sb = new StringBuilder();
            sb.Append("{\"tool\":\"clashuwp-cli\",\"cmd\":\"doctor\",\"exit\":").Append(code)
              .Append(",\"verdict\":\"").Append(CommandCatalog.JsonStr(verdict)).Append('"')
              .Append(",\"reason\":\"").Append(CommandCatalog.JsonStr(reason)).Append('"')
              .Append(",\"stages\":[");
            for (int i = 0; i < Stages.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var s = Stages[i];
                sb.Append("{\"stage\":").Append(s.Stage)
                  .Append(",\"state\":\"").Append(CommandCatalog.JsonStr(s.State)).Append('"')
                  .Append(",\"verdict\":\"").Append(CommandCatalog.JsonStr(s.Verdict)).Append('"')
                  .Append(",\"next\":\"").Append(CommandCatalog.JsonStr(s.Next)).Append("\"}");
            }
            sb.Append("],\"issues\":[")
              .Append(verdict == "ok" || verdict == "package-only"
                    ? ""
                    : string.Join(",", SplitIssues(reason).Select(x => "\"" + CommandCatalog.JsonStr(x) + "\"")))
              .Append("]");
            sb.Append(",\"notes\":[")
              .Append(string.Join(",", FreeNotes.Select(x => "\"" + CommandCatalog.JsonStr(x) + "\"")))
              .Append(']');
            // ★ 兼容性：以上字段与顺序不变；快照可用时只在尾部追加结构化字段。
            if (_state is not null) StateJson.AppendJsonFields(sb, _state);
            sb.Append('}');
            Console.WriteLine(sb.ToString());
        }
        return code;
    }

    /// <summary>issues 段：人类串按"；"回切，免得两处各判一遍结论。</summary>
    private static string[] SplitIssues(string reason) =>
        reason.Split('；', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>统一行格式，方便人和机器一样好切：阶段号 + 状态 + 结论 + 下一步。</summary>
    private static void Line(int stage, string state, string verdict, string next)
    {
        if (_json)
        {
            Stages.Add((stage, state, verdict, next));
            return;
        }
        var sb = new StringBuilder();
        sb.Append($"[doctor] 阶段{stage} · [{state}] · {verdict}");
        if (!string.IsNullOrWhiteSpace(next)) sb.Append($"  → 下一步：{next}");
        Console.WriteLine(sb.ToString());
    }

    private static string OneLine(string? s) =>
        (s ?? "").Replace("\r", " ").Replace("\n", " | ").Trim();

    private static string? ParseFlags(List<string> flags)
    {
        for (int i = 0; i < flags.Count; i++)
        {
            bool NeedInt(out int value)
            {
                value = 0;
                if (i + 1 >= flags.Count || !int.TryParse(flags[i + 1], out value)) return false;
                i++;
                return true;
            }

            switch (flags[i])
            {
                case "--offline":
                    _offline = true;
                    break;
                case "--target":
                    if (i + 1 >= flags.Count) return "--target 需要一个目标";
                    _targetRaw = flags[++i];
                    break;
                case "--method":
                    if (i + 1 >= flags.Count) return "--method 需要 tcp 或 http";
                    string m = flags[++i].ToLowerInvariant();
                    if (m == "tcp") _method = 1;
                    else if (m == "http") _method = 2;
                    else return $"--method 只认 tcp/http，收到 {m}";
                    break;
                case "--probe-timeout":
                    if (!NeedInt(out _probeTimeoutSec) || _probeTimeoutSec <= 0)
                        return "--probe-timeout 需要正整数秒";
                    break;
                case "--expect":
                    // 与 guard 同口径：0 = 拿到任何响应就算通，给了码就只认那个码。
                    if (!NeedInt(out _expectStatus) || _expectStatus is < 0 or > 599)
                        return "--expect 需要 0（任何响应都算通）或 100..599 的状态码";
                    break;
                case "--timeout":
                    return "--timeout 是全局开关（放在命令前后都认），这里不该出现 —— 见 --help";
                default:
                    return $"doctor 不认这个开关：{flags[i]}";
            }
        }
        return null;
    }
}
