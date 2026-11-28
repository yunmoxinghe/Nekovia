// 结构化状态 —— CLI 只认主应用的 snapshot 动词，不自己拼状态、也不从人读文本里嗅判据。
//
// 【为什么要有这个文件】
//   doctor 早期版本的"内核答话了没有"是从 status 原文的前缀 mode= 嗅出来的，
//   平台状态则干脆没读。两处都是"用文本猜事实"，格式一改判据就静默失效。
//   主应用已经把平台读数 / 内核读数 / 订阅引用投影成一份结构化快照
//   （StatusChannel.ToJson），这里只做两件事：
//     ① 把它解析出来（phase / quality / kernelReachable / 结构化 failure / 订阅）；
//     ② 把 failure 分类折成进程退出码，让脚本能区分"没配置 / 需要用户 / 可重试"。
//
// 【★ 手写解析，不用 System.Text.Json】本工程是 Native AOT（见 csproj），
//   反射式反序列化在裁剪后会失败；快照只是一层扁平对象 + 几个嵌套对象，
//   几十行的递归下降解析器比引 source-gen 更小、也更稳。
//
// 【★ 只解析、不判断】这里不复制服务端的任何判据（比如"只有 Connected 时内核不可达
//   才算失败"）。phase / quality / failure 原样搬出来；判据的权威仍然是
//   StatusChannel.Project，改语义只改那一处。

using System.Text;

namespace ClashUWP.Cli;

/// <summary>结构化失败：错误码 + 分类 + 是否可重试 + 建议动作（与服务端口径一致）。</summary>
internal sealed record FailureInfo(string Code, string Category, bool Retryable, string Action);

/// <summary>
/// 一次状态快照里 CLI 真正消费的字段。
/// 其余字段（observedAt / epoch / lastSuccess）留在原文里，不重复建模。
/// </summary>
internal sealed record StateInfo(
    string Phase,
    bool KernelReachable,
    string Quality,
    string ConnectedSubId,
    long Revision,
    string SubscriptionId,
    string SubscriptionDisplayKey,
    string SubscriptionDisplayArg,
    string SubscriptionFetchedAt,
    bool ProfilePresent,
    bool KernelOk,
    bool KernelFromConfigFile,
    bool KernelQueryTimedOut,
    bool GroupsValid,
    bool TrafficValid,
    FailureInfo? Failure);

internal static class StateJson
{
    /// <summary>
    /// 解析 snapshot 动词的应答；不是快照（空串 / 非 JSON / 缺关键字段）返回 null。
    /// 宁可返回 null 让调用方保留原退出码，也不要把半截数据当事实。
    /// </summary>
    public static StateInfo? TryParse(string? json)
    {
        if (json is null) return null;
        string text = json.Trim();
        if (text.Length == 0 || text[0] != '{') return null;

        object? root;
        try
        {
            var reader = new Reader(text);
            root = reader.ReadValue();
            // 解析完必须恰好到末尾（允许尾随空白）：否则是截断/拼接，不可信。
            if (!reader.AtEnd) return null;
        }
        catch
        {
            return null;
        }

        if (root is not Dictionary<string, object?> o) return null;
        // schemaVersion + phase 是快照的最小指纹；别的动词的 JSON 没有这两个。
        if (!o.ContainsKey("schemaVersion") || !o.ContainsKey("phase")) return null;

        Dictionary<string, object?>? sub = Obj(o, "subscription");
        Dictionary<string, object?>? prof = Obj(o, "profile");
        Dictionary<string, object?>? kernel = Obj(o, "kernel");
        Dictionary<string, object?>? fail = Obj(o, "failure");

        FailureInfo? failure = fail == null
            ? null
            : new FailureInfo(
                Str(fail, "code"), Str(fail, "category"),
                Bool(fail, "retryable"), Str(fail, "action"));

        return new StateInfo(
            Phase: Str(o, "phase"),
            KernelReachable: Bool(o, "kernelReachable"),
            Quality: Str(o, "quality"),
            ConnectedSubId: Str(o, "connectedSubId"),
            Revision: Num(o, "revision"),
            SubscriptionId: Str(sub, "subId"),
            SubscriptionDisplayKey: Str(sub, "displayKey"),
            SubscriptionDisplayArg: Str(sub, "displayArg"),
            SubscriptionFetchedAt: Str(sub, "fetchedAt"),
            ProfilePresent: Bool(prof, "present"),
            KernelOk: Bool(kernel, "ok"),
            KernelFromConfigFile: Bool(kernel, "fromConfigFile"),
            KernelQueryTimedOut: Bool(kernel, "queryTimedOut"),
            GroupsValid: Bool(kernel, "groupsValid"),
            TrafficValid: Bool(kernel, "trafficValid"),
            Failure: failure);
    }

    /// <summary>
    /// failure 分类 → 进程退出码。没有 failure = 0（服务端答了，且这一轮没有报告问题）。
    /// ★ 这只是"状态读数"的判读；connect/disconnect 等动作命令仍按原来的码表走，
    ///   避免把已有调用方的退出码判据改掉。
    /// </summary>
    public static int ExitCodeFor(StateInfo? s)
    {
        if (s?.Failure == null) return ExitCodes.Ok;
        return s.Failure.Category switch
        {
            "NotConfigured" => ExitCodes.NotConfigured,     // 没建/没配
            "NeedsUserAction" => ExitCodes.NeedsUserAction, // 用户要同意/去设置
            "Conflict" => ExitCodes.Conflict,               // 与进行中的操作撞了
            "Unsupported" => ExitCodes.Unsupported,         // 平台/版本不支持
            "InternalBug" => ExitCodes.InternalBug,         // 我们自己的判据坏了
            // Transient 以及未来新增的未知分类：都按"可重试"处理（fail-open 到重试，
            // 因为报成"永久失败"会让脚本直接放弃）。
            _ => ExitCodes.Retryable,
        };
    }

    /// <summary>一行人读摘要，只用于 stderr / doctor 的 notes；机器判读用 JSON 字段。</summary>
    public static string Describe(StateInfo s)
    {
        var sb = new StringBuilder(96);
        sb.Append("phase=").Append(s.Phase)
          .Append(" kernelReachable=").Append(s.KernelReachable ? "true" : "false")
          .Append(" quality=").Append(s.Quality);
        if (s.Failure is { } f)
            sb.Append(" failure=").Append(f.Code)
              .Append(" category=").Append(f.Category)
              .Append(" retryable=").Append(f.Retryable ? "true" : "false")
              .Append(" action=").Append(f.Action);
        return sb.ToString();
    }

    /// <summary>按建议动作给出可以直接抄的下一步（stderr 用，不污染 stdout 原文）。</summary>
    public static string NextHint(FailureInfo f) => f.Action switch
    {
        "Retry" =>
            "下一步：这是临时失败，稍后重试即可（脚本可按退出码 13 重试）；反复出现跑 clashuwp-cli doctor",
        "WaitForSession" =>
            "下一步：有操作正在进行（冲突），等会话落地后再试（退出码 14）",
        "OpenSystemVpnSettings" =>
            "下一步：需要你在系统设置里同意/打开 VPN（退出码 12）：ms-settings:network-vpn",
        "RecreateProfile" =>
            "下一步：系统 VPN profile 缺失或无效，跑 clashuwp-cli --force recreate（退出码 11）",
        "CheckSubscription" =>
            "下一步：检查订阅：clashuwp-cli sublist / clashuwp-cli subupdate",
        "ReportBug" =>
            "下一步：这是判据/内部问题，把这条连同 app.log 报出来（退出码 16）",
        _ => "下一步：clashuwp-cli doctor 逐级体检",
    };

    /// <summary>
    /// 把状态字段<b>追加</b>进一个已有 JSON 对象（调用方保证前面已有内容，每段自带逗号）。
    /// 字段名与主应用 ToJson 同口径（camelCase、枚举字符串），这样同一个脚本两头都认。
    /// </summary>
    public static void AppendJsonFields(StringBuilder sb, StateInfo s)
    {
        sb.Append(",\"phase\":\"").Append(CommandCatalog.JsonStr(s.Phase)).Append('"')
          .Append(",\"kernelReachable\":").Append(s.KernelReachable ? "true" : "false")
          .Append(",\"quality\":\"").Append(CommandCatalog.JsonStr(s.Quality)).Append('"')
          .Append(",\"connectedSubId\":\"").Append(CommandCatalog.JsonStr(s.ConnectedSubId)).Append('"')
          .Append(",\"revision\":").Append(s.Revision)
          .Append(",\"subscription\":{\"subId\":\"").Append(CommandCatalog.JsonStr(s.SubscriptionId))
          .Append("\",\"displayKey\":\"").Append(CommandCatalog.JsonStr(s.SubscriptionDisplayKey))
          .Append("\",\"displayArg\":\"").Append(CommandCatalog.JsonStr(s.SubscriptionDisplayArg))
          .Append("\",\"fetchedAt\":")
          .Append(s.SubscriptionFetchedAt.Length == 0
                ? "null"
                : "\"" + CommandCatalog.JsonStr(s.SubscriptionFetchedAt) + "\"")
          .Append('}')
          .Append(",\"profile\":{\"present\":").Append(s.ProfilePresent ? "true" : "false").Append('}')
          .Append(",\"kernel\":{\"ok\":").Append(s.KernelOk ? "true" : "false")
          .Append(",\"fromConfigFile\":").Append(s.KernelFromConfigFile ? "true" : "false")
          .Append(",\"queryTimedOut\":").Append(s.KernelQueryTimedOut ? "true" : "false")
          .Append(",\"groupsValid\":").Append(s.GroupsValid ? "true" : "false")
          .Append(",\"trafficValid\":").Append(s.TrafficValid ? "true" : "false").Append('}')
          .Append(",\"failure\":");
        if (s.Failure is { } f)
            sb.Append("{\"code\":\"").Append(CommandCatalog.JsonStr(f.Code))
              .Append("\",\"category\":\"").Append(CommandCatalog.JsonStr(f.Category))
              .Append("\",\"retryable\":").Append(f.Retryable ? "true" : "false")
              .Append(",\"action\":\"").Append(CommandCatalog.JsonStr(f.Action)).Append("\"}");
        else
            sb.Append("null");
    }

    private static Dictionary<string, object?>? Obj(Dictionary<string, object?> o, string key) =>
        o.TryGetValue(key, out object? v) && v is Dictionary<string, object?> d ? d : null;

    private static string Str(Dictionary<string, object?>? o, string key) =>
        o is not null && o.TryGetValue(key, out object? v) && v is string s ? s : "";

    private static bool Bool(Dictionary<string, object?>? o, string key) =>
        o is not null && o.TryGetValue(key, out object? v) && v is bool b && b;

    private static long Num(Dictionary<string, object?>? o, string key) =>
        o is not null && o.TryGetValue(key, out object? v)
            ? v switch { long l => l, double d => (long)d, _ => 0 }
            : 0;

    /// <summary>
    /// 最小 JSON 读取器：只支持标准 JSON 值。任何畸形输入都抛异常，
    /// 由 <see cref="TryParse"/> 统一折成 null。
    /// </summary>
    private sealed class Reader
    {
        private readonly string _s;
        private int _i;

        public Reader(string s) { _s = s; }

        /// <summary>是否已到末尾（只允许尾随空白）。</summary>
        public bool AtEnd
        {
            get { SkipWs(); return _i >= _s.Length; }
        }

        public object? ReadValue()
        {
            SkipWs();
            if (_i >= _s.Length) throw new FormatException("意外结尾");
            char c = _s[_i];
            switch (c)
            {
                case '{': return ReadObject();
                case '[': return ReadArray();
                case '"': return ReadString();
                case 't': Literal("true"); return true;
                case 'f': Literal("false"); return false;
                case 'n': Literal("null"); return null;
                default: return ReadNumber();
            }
        }

        private Dictionary<string, object?> ReadObject()
        {
            _i++;                                  // '{'
            var d = new Dictionary<string, object?>(StringComparer.Ordinal);
            SkipWs();
            if (Peek() == '}') { _i++; return d; }
            while (true)
            {
                SkipWs();
                if (Peek() != '"') throw new FormatException("对象键必须是字符串");
                string key = ReadString();
                SkipWs();
                Expect(':');
                d[key] = ReadValue();
                SkipWs();
                char c = Peek();
                if (c == ',') { _i++; continue; }
                if (c == '}') { _i++; return d; }
                throw new FormatException("对象缺少 , 或 }");
            }
        }

        private List<object?> ReadArray()
        {
            _i++;                                  // '['
            var list = new List<object?>();
            SkipWs();
            if (Peek() == ']') { _i++; return list; }
            while (true)
            {
                list.Add(ReadValue());
                SkipWs();
                char c = Peek();
                if (c == ',') { _i++; continue; }
                if (c == ']') { _i++; return list; }
                throw new FormatException("数组缺少 , 或 ]");
            }
        }

        private string ReadString()
        {
            _i++;                                  // '"'
            var sb = new StringBuilder();
            while (true)
            {
                if (_i >= _s.Length) throw new FormatException("字符串未闭合");
                char c = _s[_i++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (_i >= _s.Length) throw new FormatException("转义未闭合");
                    char e = _s[_i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_i + 4 > _s.Length) throw new FormatException("\\u 长度不足");
                            sb.Append((char)Convert.ToInt32(_s.Substring(_i, 4), 16));
                            _i += 4;
                            break;
                        default: throw new FormatException("未知转义 \\" + e);
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
        }

        private object ReadNumber()
        {
            int start = _i;
            if (Peek() == '-') _i++;
            while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
            bool isDouble = false;
            if (_i < _s.Length && _s[_i] == '.')
            {
                isDouble = true;
                _i++;
                while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
            }
            if (_i < _s.Length && (_s[_i] == 'e' || _s[_i] == 'E'))
            {
                isDouble = true;
                _i++;
                if (_i < _s.Length && (_s[_i] == '+' || _s[_i] == '-')) _i++;
                while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
            }
            string raw = _s.Substring(start, _i - start);
            if (raw.Length == 0 || raw == "-") throw new FormatException("非法数字");
            return isDouble ? double.Parse(raw, System.Globalization.CultureInfo.InvariantCulture) : long.Parse(raw);
        }

        private void Literal(string word)
        {
            if (_i + word.Length > _s.Length || _s.Substring(_i, word.Length) != word)
                throw new FormatException("非法字面量");
            _i += word.Length;
        }

        private void Expect(char c)
        {
            if (Peek() != c) throw new FormatException("期望 " + c);
            _i++;
        }

        private char Peek() => _i < _s.Length ? _s[_i] : throw new FormatException("意外结尾");

        private void SkipWs()
        {
            while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
        }
    }
}
