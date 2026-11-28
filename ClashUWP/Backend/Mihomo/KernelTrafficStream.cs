using System;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using ClashUWP.Vpn;

namespace ClashUWP.Backend.Mihomo
{
    /// <summary>
    /// 【后端 · 内核流量 1Hz 推送】订阅 <c>ws://127.0.0.1:9090/traffic</c>。
    ///
    /// 【★ 为什么不再用"累计字节差分"做主路径】
    ///   差分是三件事凑出来的：两次 <c>/connections</c> 采样、采样间隔、计数器必须单调。
    ///   轮询间隔一自适应（可见 2 秒 / 不可见 30 秒），差分的分母就跟着变，
    ///   30 秒那一拍会把 30 秒平均成"1 秒速率"，数字看着对、其实没有物理意义。
    ///   内核自己每秒推一次 <c>{up,down}</c>，这两个字段<b>就是那一秒的速率</b>，
    ///   不需要我们再拿两个时刻相减。
    ///
    /// 【★ 差分路径保留为兜底】推送断了（内核重启、WS 被回收）时
    ///   <see cref="Latest"/> 返回 null，UI 自动退回 <c>TrafficRate</c> 的差分。
    ///   两条都不可用才显示"首次采样…"，不许把 0 画成 0 B/s。
    ///
    /// 【★ 只做"最新值"，不做历史】这是一条 1Hz 的观察通道，不是总线：
    ///   没有队列、没有回放，慢读者自然跳过中间帧（下一次 <see cref="Latest"/> 拿到的就是最新）。
    /// 本类不依赖 UI / MainComponent，也不参与状态通道的 Revision（速率不进快照）。
    /// </summary>
    internal static class KernelTrafficStream
    {
        /// <summary>一帧推送。<see cref="ObservedMonoMs"/> 用单调时钟，算 Age 不受改系统时间影响。</summary>
        internal readonly record struct Sample(long Up, long Down, long ObservedMonoMs);

        private const string Endpoint = "ws://127.0.0.1:9090/traffic";

        private static readonly object Gate = new object();
        private static Sample? _latest;
        private static int _started;
        private static volatile bool _connected;

        /// <summary>流是否连着（只用于日志/调试，不参与状态判定）。</summary>
        internal static bool Connected => _connected;

        /// <summary>幂等启动。失败不抛，内部 2 秒后重连，直到进程结束。</summary>
        internal static void EnsureStarted()
        {
            if (Interlocked.Exchange(ref _started, 1) != 0) return;
            _ = LoopAsync();
        }

        /// <summary>
        /// 最新一帧；超过 <paramref name="maxAge"/> 没更新就返回 null（读者应退回差分）。
        /// ★ 不排队、不补发：慢读者只拿最新值。
        /// </summary>
        internal static Sample? Latest(TimeSpan maxAge)
        {
            lock (Gate)
            {
                if (_latest == null) return null;
                long age = StatusChannel.AgeMs(_latest.Value.ObservedMonoMs, Environment.TickCount64);
                return age <= maxAge.TotalMilliseconds ? _latest : null;
            }
        }

        private static async Task LoopAsync()
        {
            bool loggedDown = false;

            while (true)
            {
                try
                {
                    using var ws = new ClientWebSocket();
                    await ws.ConnectAsync(new Uri(Endpoint), CancellationToken.None)
                        .ConfigureAwait(false);

                    _connected = true;
                    if (loggedDown)
                    {
                        RollingLog.Info("kernel-traffic", "流量推送已恢复（1Hz）");
                        loggedDown = false;
                    }

                    byte[] buffer = new byte[8192];
                    while (ws.State == WebSocketState.Open)
                    {
                        var sb = new StringBuilder();
                        WebSocketReceiveResult r;
                        do
                        {
                            r = await ws.ReceiveAsync(new ArraySegment<byte>(buffer),
                                    CancellationToken.None)
                                .ConfigureAwait(false);
                            if (r.MessageType == WebSocketMessageType.Close)
                            {
                                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,
                                    "", CancellationToken.None).ConfigureAwait(false);
                                break;
                            }
                            sb.Append(Encoding.UTF8.GetString(buffer, 0, r.Count));
                        }
                        while (!r.EndOfMessage);

                        Sample? s = ParseFrame(sb.ToString());
                        if (s != null)
                        {
                            lock (Gate) _latest = s;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _connected = false;
                    // ★ 只记一次：内核没起时这条会每 2 秒失败一次，逐次记会把 app.log 刷满。
                    //   恢复时再记一行，两个边沿一对就能看出断了多久。
                    if (!loggedDown)
                    {
                        RollingLog.Info("kernel-traffic",
                            $"流量推送不可用（{ex.GetType().Name}），退回累计差分；2 秒后重连");
                        loggedDown = true;
                    }
                }
                finally
                {
                    _connected = false;
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// 解析一帧 <c>{"up":123,"down":456}</c>。纯函数，离线可测。
        /// 两个字段都是"这一秒的字节数"。缺字段/不是数字 ⇒ null（不猜 0）。
        /// </summary>
        internal static Sample? ParseFrame(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;

            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return null;

                long? up = ReadNumber(root, "up");
                long? down = ReadNumber(root, "down");
                if (up == null || down == null) return null;
                if (up < 0 || down < 0) return null;

                return new Sample(up.Value, down.Value, Environment.TickCount64);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static long? ReadNumber(System.Text.Json.JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out System.Text.Json.JsonElement e))
                return null;
            if (e.ValueKind != System.Text.Json.JsonValueKind.Number)
                return null;
            if (!e.TryGetInt64(out long v))
                return null;
            return v;
        }
    }
}
