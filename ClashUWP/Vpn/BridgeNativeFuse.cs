#nullable enable
using System;
using System.IO;
using System.Text;

namespace ClashUWP.Vpn
{
    /// <summary>
    /// ★【1.0.140 · Docs/82 §三.1】桥的<b>原生调用保险丝</b>：一条能活过进程、活过重启的
    ///   "上一次宿主是在哪一次原生调用里没的"记录。
    ///
    /// 【为什么滚动日志不够】<c>RollingLog</c> 的 <c>bridge-step</c> 进/出行已经能做到
    ///   "只见进、不见出 ⇒ 钉在那一段"（1.0.139.2 那批，每条进行后跟一次 <c>Flush(30)</c>）。
    ///   但它有三个够不着的地方：① 日志是 <b>512 KB × 3 滚动</b>的，中毒之后用户往往要隔一天、
    ///   经历若干轮别的动作才重启，那几行可能被滚掉；② 重启后 <c>Add-AppxPackage</c> / 卸载会连带
    ///   删掉包目录里的东西（记忆「Rolling log channel」），而这条文件在 <c>LocalState</c>、
    ///   只要不卸载就留着；③ 界面与 CLI 要能<b>直接读一个答案</b>，而不是从两个日志文件里按时间戳
    ///   合起来排（那条口径本身是取证坑，见 [[feedback-vpn-forensics-metrics]] ⑥）。
    ///
    /// 【为什么必须同步落盘】原生 AV / Go c-shared 边界的 runtime exit 不给托管任何收尾机会，
    ///   而异步日志有 ≤200 ms 的丢失窗口。所以这里走 <see cref="File.AppendAllText"/>：
    ///   每次 <b>开—写—关</b>，写完就在盘上。
    ///
    /// 【为什么这不违反"热路径禁记"】本文件只在<b>一次拨号的三段</b>各写一行（一次连接 ≤6 行），
    ///   一次 Connect 本来就有 ≤3 s 的 transport 等待与 ≤20 s 的 Start 等待在旁边；
    ///   数据面（<c>Encapsulate</c> / 注入泵 / keep-alive）一行都不写 —— 那条是 7188 包停摆的教训。
    ///   ★ 也绝不写进 <c>dataface-sessions.txt</c>：那个汇的行格式是健康哨兵与看门狗数重拨的
    ///     机器契约（前 19 字符 <c>TryParseExact</c>），新格式必须另开文件。
    ///
    /// 【永不抛】保险丝自己不能成为新的失败原因：任何 IO 异常都吞掉，
    ///   读不到就回 <c>null</c>（"没有证据"与"没崩过"在这条通道上是同一个读数，
    ///   所以判据句里只说"未见未完成的原生调用"，不声称"上一轮是干净的"）。
    /// </summary>
    internal static class BridgeNativeFuse
    {
        /// <summary>停桥重建（原生 <c>clash_bridge_stop</c>）。</summary>
        internal const string SegStop = "A-stop";

        /// <summary>排空回程队列（原生 <c>clash_bridge_get_packet</c> 循环）。</summary>
        internal const string SegDrain = "B-drain";

        /// <summary>冷启动桥（原生 <c>clash_bridge_start</c>，在池线程上）。</summary>
        internal const string SegStart = "C-start";

        /// <summary>失败/断开收尾里的停桥（同一段原生，另立名字免得和 A 段混）。</summary>
        internal const string SegStopTeardown = "D-stop-teardown";

        /// <summary>网络变化重绑（原生 <c>clash_bridge_start</c> 的第二条调用路）。</summary>
        internal const string SegRebind = "E-rebind";

        /// <summary>
        /// 平台发起的 <c>Disconnect</c> 收尾里的停桥（<c>residentBridge=0</c> 那一支）。
        /// 【为什么不与 D 共用】两条都是 <c>clash_bridge_stop</c>，但"崩在哪一条"的<b>后果</b>不同：
        ///   D 在 <c>Connect</c> 的 catch 里（崩了连"回话给平台"都发不出去），
        ///   F 在平台已经发起的断开里（崩了只是这条会话收不干净）。合在一个段名上就分不出来。
        /// </summary>
        internal const string SegStopDisconnect = "F-stop-disconnect";

        private const int KeepLines = 60;
        private static readonly object Gate = new();
        private static string? _dir;
        private static string _lastReported = "";

        private static string FilePath
        {
            get
            {
                try
                {
                    if (_dir == null)
                    {
                        try { _dir = Windows.Storage.ApplicationData.Current.LocalFolder.Path; }
                        catch { _dir = Path.GetTempPath(); }   // 非打包上下文（工具/单测）
                    }
                    return Path.Combine(_dir, "bridge-native.txt");
                }
                catch { return "bridge-native.txt"; }
            }
        }

        /// <summary>
        /// 原生调用<b>之前</b>落一行。参数就是段名，正文不带任何可能被误读成"结论"的字。
        /// </summary>
        internal static void Begin(string seg) => Append($"evt=native-begin seg={seg}");

        /// <summary>
        /// 原生调用<b>返回之后</b>落一行（带 rc 与耗时）。有它 ⇒ 那一次没有把宿主带走。
        /// </summary>
        internal static void Done(string seg, string note) => Append($"evt=native-done seg={seg} {note}");

        /// <summary>
        /// 原生调用<b>出预算没回</b>（调用方弃用了那条线程）。和 <see cref="Begin"/> 同属
        ///   "未完成证据"：<c>LastUnfinished</c> 往前扫时先看它，读数是"停在 seg=…（出预算）"，
        ///   比"只有 begin"多一件事——进程<b>还活着</b>，是卡死不是崩。
        /// </summary>
        internal static void Hang(string seg, string note) => Append($"evt=native-hang seg={seg} {note}");

        /// <summary>
        /// 原生调用抛了<b>托管</b>可捕获的异常（P/Invoke 装配层的问题，不是原生内部出事）。
        ///   也算未完成：那一次调用没有正常返回过结果。
        /// </summary>
        internal static void Throw(string seg, string note) => Append($"evt=native-throw seg={seg} {note}");

        private static void Append(string line)
        {
            try
            {
                lock (Gate)
                {
                    string text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "|" + line + "\n";
                    File.AppendAllText(FilePath, text, Encoding.UTF8);
                    Trim();
                }
            }
            catch
            {
                // 保险丝写不上不是错误：归因退化成"只看滚动日志"，连接本身照走。
            }
        }

        /// <summary>只留最后 <see cref="KeepLines"/> 行，免得这个汇无限长。</summary>
        private static void Trim()
        {
            try
            {
                string[] lines = File.ReadAllLines(FilePath);
                if (lines.Length <= KeepLines) return;
                var sb = new StringBuilder();
                for (int i = lines.Length - KeepLines; i < lines.Length; i++)
                    sb.Append(lines[i]).Append('\n');
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { /* 下一次再试 */ }
        }

        /// <summary>
        /// 上一次是不是有一次原生调用<b>没有正常返回过结果</b>（= 宿主很可能就没了在那一段里）。
        /// 回那句原文（含时间戳），没有则回 <c>null</c>。
        /// 【判读口径】"最后一行是 begin" ⇒ 那一次原生调用没回来过；"最后一行是 hang" ⇒
        ///   那一次出预算没回、但进程<b>还活着</b>（卡死，不是崩）。这是<b>强</b>证据但不是证明：
        ///   也可能是这一轮在 begin 之后被平台摘掉、或整台机断电。所以出声只说"停在 seg=…"。
        /// 【为什么从尾往前扫而不配对】begin 与 done 之间的窗口里进程可能死掉，配对逻辑一旦
        ///   依赖"读到一个完整对"就永远读不到崩的那一次。尾行是什么，上一轮就停在什么。
        /// </summary>
        internal static string? LastUnfinished()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                string[] lines = File.ReadAllLines(FilePath);
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0) continue;
                    if (line.Contains("evt=native-done", StringComparison.Ordinal)) return null;
                    if (line.Contains("evt=native-begin", StringComparison.Ordinal) ||
                        line.Contains("evt=native-hang", StringComparison.Ordinal) ||
                        line.Contains("evt=native-throw", StringComparison.Ordinal))
                        return line;
                    // 其它形状（不该出现）：继续往前找，别把没读懂的行当结论。
                }
                return null;
            }
            catch { return null; }
        }

        /// <summary>
        /// 每<b>个进程一次</b>地把 <see cref="LastUnfinished"/> 出声（<c>bridge-fuse</c> 通道）。
        /// 同一句原文已经报过就不再报，免得每次拨号都在日志里叠一行历史。
        /// 【为什么放在 Connect 开头】这一次拨号还没写下任何 begin ⇒ 读到的必然是<b>上一轮</b>的形状。
        /// </summary>
        internal static void ReportOnceIfAny()
        {
            try
            {
                string? line = LastUnfinished();
                if (line == null) return;
                if (string.Equals(line, _lastReported, StringComparison.Ordinal)) return;
                _lastReported = line;
                string shape = line.Contains("evt=native-hang", StringComparison.Ordinal)
                    ? "出预算没回（进程当时还活着 ⇒ 卡死）"
                    : line.Contains("evt=native-throw", StringComparison.Ordinal)
                        ? "抛了托管异常（装配层，不是原生内部）"
                        : "只有进、没有出（宿主多半没在那一段里）";
                RollingLog.Warn("bridge-fuse",
                    $"上一轮有一次原生调用{shape}：{line} " +
                    "⇒ 本轮先照旧尝试，若同一段再次不出，问题在那一段的原生实现");
            }
            catch { /* 出声失败不影响连接 */ }
        }
    }
}
