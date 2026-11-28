using System;
using System.Globalization;

namespace ClashUWP.Backend
{
    /// <summary>会话证据文件的来源判定：可信 / 不可信 / 根本没有。</summary>
    internal enum HostPidSource
    {
        /// <summary>没有任何证据文件（本安装以来插件宿主还没启动过）。</summary>
        None = 0,

        /// <summary>插件宿主自己写下的 pid，可用于 OpenProcess 核实。</summary>
        Trusted,

        /// <summary>文件存在但角色不是插件宿主（UI 写的、旧格式没 Role）—— 一律不可信。</summary>
        Untrusted,
    }

    /// <summary>宿主 pid 证据。只有 <see cref="HostPidSource.Trusted"/> 时 <see cref="Pid"/> 才非 0。</summary>
    internal sealed record HostPidEvidence(HostPidSource Source, int Pid);

    /// <summary>
    /// 【会话证据 · 写入者角色】<c>session-live.txt</c> 的纯数据层（无 I/O、无 WinRT）。
    ///
    /// 【★ 为什么不能只写 Live/Pid】实测本机出现了 <c>Live=0 Pid=25452</c> 覆盖插件写下的
    ///   <c>Live=1</c>：前台 UI 进程也调了 <see cref="UpdateRecovery.NoteSessionLive"/>，
    ///   而文件里只有 <c>Pid</c>，读侧无法分辨这个 pid 属于哪个进程。
    ///   <see cref="QuitForUpdate"/> 拿它当宿主 pid ⇒ 把 UI 进程误报成"宿主仍在"，
    ///   用户被堵在"断开并完全退出"流程里。
    ///
    /// 【★ 写法】角色与连接态分开落两个文件：
    ///   <c>session-live.txt</c> 只由插件宿主写（Role=Plugin），UI 写的是 <c>session-ui.txt</c>。
    ///   这样 UI 的 Live=0 永远不会覆盖宿主会话的 pid；同一文件里的 Live/Pid
    ///   也必然出自同一个写入者（不会出现"Live 来自插件、Pid 来自 UI"的混合）。
    ///
    /// 【★ 读法】只有 Role=Plugin 的 pid 才可信；角色未知或旧格式（无 Role）一律不可信，
    ///   既不当成"宿主还活着"，也不当成"没有宿主需要退出"。
    /// </summary>
    internal static class SessionLiveRecord
    {
        internal const string PluginRole = "Plugin";
        internal const string UiRole = "UI";
        internal const string PluginFile = "session-live.txt";
        internal const string UiFile = "session-ui.txt";

        /// <summary>角色决定文件：插件宿主与会话证据文件一一对应，UI 不碰宿主那份。</summary>
        internal static string FileFor(string role) =>
            string.Equals(role, PluginRole, StringComparison.OrdinalIgnoreCase)
                ? PluginFile
                : UiFile;

        /// <summary>把一次会话态翻转序列化成单行键值文本（Live 与 Pid 同属一个写入者）。</summary>
        internal static string Format(bool live, string role, DateTime time, string version, int pid) =>
            $"Role={role}\r\n" +
            $"Live={(live ? 1 : 0)}\r\n" +
            $"Time={time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)}\r\n" +
            $"Version={version}\r\n" +
            $"Pid={pid}\r\n";

        /// <summary>
        /// 优先会话文件、其次取消文件；只接受插件宿主写下的 pid。
        /// 如果会话文件存在但不可信，而取消文件也没有可信 pid，则回 <c>Untrusted</c>
        /// （而不是 <c>None</c>）—— 让调用方走"无法核实"的保守路径。
        /// </summary>
        internal static HostPidEvidence ReadHostPid(string? sessionText, string? cancelText)
        {
            HostPidEvidence session = FromWritten(sessionText);
            if (session.Source == HostPidSource.Trusted) return session;

            HostPidEvidence cancel = FromWritten(cancelText);
            if (cancel.Source == HostPidSource.Trusted) return cancel;

            // 任何一份"存在但不可信"的证据都说明本安装确实启动过进程，
            // 不能当成"从来没有宿主"而放行退出。
            return session.Source == HostPidSource.Untrusted ? session : cancel;
        }

        /// <summary>
        /// 读插件宿主写下的"最后一次已知会话状态"。非插件角色 / 旧格式一律不采信
        /// （避免把 UI 写的 Live=0 当成宿主的真实会话态）。
        /// </summary>
        internal static (bool Live, DateTime Time) ReadSessionState(string? text)
        {
            if (string.IsNullOrWhiteSpace(text) ||
                !string.Equals(Field(text, "Role"), PluginRole, StringComparison.OrdinalIgnoreCase))
                return (false, DateTime.MinValue);

            bool live = Field(text, "Live") == "1";
            DateTime.TryParse(Field(text, "Time"), CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime time);
            return (live, time);
        }

        private static HostPidEvidence FromWritten(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return new HostPidEvidence(HostPidSource.None, 0);

            string role = Field(text, "Role");
            int pid = 0;
            int.TryParse(Field(text, "Pid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out pid);

            if (!string.Equals(role, PluginRole, StringComparison.OrdinalIgnoreCase))
                return new HostPidEvidence(HostPidSource.Untrusted, 0);

            return pid > 0
                ? new HostPidEvidence(HostPidSource.Trusted, pid)
                // 插件自己的文件里没有可用 pid：同样不能当成"没有宿主"。
                : new HostPidEvidence(HostPidSource.Untrusted, 0);
        }

        /// <summary>
        /// 单行键值取字段。这里的全仓唯一定义：<see cref="QuitRequestRecord"/> 是同一形状的
        /// 另一份证据文件，共用一把尺子，不要再抄第三份。
        /// </summary>
        internal static string Field(string text, string key)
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
