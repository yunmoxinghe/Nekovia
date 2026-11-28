using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ClashUWP.Vpn
{
    /// <summary>
    /// ★【Docs/96 · A 臂】物理出口 = <b>VpnChannel.Start 之前</b>真实默认路由选中的那张网卡。
    ///
    /// ══ 为什么要有这个类（96 篇 §1.1 的三条事实）══
    ///   ① Go 侧 <c>detectDefaultInterface</c>（<c>Tools/mihomo-bridge/bridge/core.go</c>）是
    ///      "枚举 UP 接口 → 排除虚拟 → 取第一个有 IPv4 的"，<b>不是默认出口判定</b>：
    ///      多网卡（有线 + Wi-Fi 并存）、第三方 VPN 残留、Hyper-V 之类虚拟卡在前时都可能选错。
    ///   ② mihomo 的 DNS/DoH、DIRECT 与代理出站都读 <c>dialer.DefaultInterface</c>
    ///      ⇒ "绑没绑对物理网卡"比"路由表里有没有更具体路由"更关键。
    ///   ③ <c>Find-NetRoute</c> 只说明系统路由选择，<b>不能</b>单独证明绑了 IP_UNICAST_IF 的
    ///      socket 走哪张卡（96 篇 §1.1.2 的实测：绑 WLAN 的查询能压过 223.5.5.5/32 的 VPN 路由）。
    ///   ⇒ 唯一在<b>装路由之前</b>就能拿到"默认出口是谁"的证据是：让操作系统自己选一次源地址
    ///     （UDP <c>connect</c> 不握手、不发包，只走一次路由查找），再把那个源地址映射回网卡。
    ///
    /// ══ 判据边界（96 篇 §4.1）══
    ///   · 采集时点必须在 <c>VpnChannel.Start</c> 之前；之后默认路由可能是我们自己。
    ///   · 只认<b>正证据</b>：源地址属于哪张卡的哪条单播地址，就是哪张卡；源地址落在我们自己的
    ///     L3 接口上 ⇒ 判"不可用"，不写、不猜。
    ///   · 拿不到正证据时<b>明确降级</b>（<see cref="Reading.Authoritative"/> = false，Name 为空），
    ///     由调用方把空名交给 Go，让它退回旧的接口枚举并出声 —— 绝不把"猜"写成"已绑定物理网卡"。
    ///   · 名字与索引都要留：<c>IF_INDEX</c> 变了而名字没变（拔插后同名重建）也要能看出来。
    ///
    /// ══ 为什么记录还落一份到 LocalState ══
    ///   前台 <c>SubscriptionReload.RegenerateEffectiveFile</code> 会用<b>同一个</c> KernelConfig.Transform</b>
    ///   重生成 <c>config.kernel.yaml</c> 并 PUT 热重载。那份文件必须带着同一个 <c>interface-name</c>，
    ///   否则一次前台热重载就把插件刚绑好的出口清空（mihomo <c>executor.go:412</c> 无条件
    ///   <c>dialer.DefaultInterface.Store(general.Interface)</c>）。两个进程共享 LocalState，
    ///   所以这边写、那边读，出口仍然只有一份来源。
    /// </summary>
    internal static class PhysicalEgress
    {
        /// <summary>记录文件名（LocalState 下，插件与前台两个进程都能读）。</summary>
        internal const string FileName = "physical-egress.txt";

        /// <summary>
        /// 探针目标：<b>IP 字面量</b>，不依赖 DNS（DNS 故障不该被读成"没有出口"）。
        /// 顺序 = 本轮实测把握度（96 篇 §5.2 把 223.6.6.6 记为本轮可用的候选）。
        /// ★ 这里只借它们让操作系统回答"默认路由从哪个源地址发"，不向它们发任何包。
        /// </summary>
        private static readonly string[] ProbeTargets = { "223.6.6.6", "223.5.5.5", "8.8.8.8" };

        /// <summary>一次采集的结果。字段齐全是 96 篇 §4.1.3 要求的"至少保存"。不可变。</summary>
        internal sealed class Reading
        {
            internal Reading(string name, int ifIndex, string gateway, string reason, string detail,
                             bool authoritative, long tick)
            {
                Name = name;
                IfIndex = ifIndex;
                Gateway = gateway;
                Reason = reason;
                Detail = detail;
                Authoritative = authoritative;
                Tick = tick;
            }

            /// <summary>接口友好名（与 Go 侧 <c>ifc.Name</c>、内核 <c>interface-name</c> 同一套写法）。空 = 未确定。</summary>
            internal string Name { get; }

            /// <summary>接口索引（<c>IPv4InterfaceProperties.Index</c>）；-1 = 读不到。</summary>
            internal int IfIndex { get; }

            /// <summary>该接口的第一个 IPv4 默认网关；空 = 读不到。</summary>
            internal string Gateway { get; }

            /// <summary>选择原因（进日志与持久记录的一格）。</summary>
            internal string Reason { get; }

            /// <summary>证据细节（源地址 / 探针目标 / 冲突记录 / 失败原因）。</summary>
            internal string Detail { get; }

            /// <summary>是否拿到了正证据。假 ⇒ 调用方必须降级（空名交给 Go 去枚举）。</summary>
            internal bool Authoritative { get; }

            /// <summary>采集时刻（<c>Environment.TickCount64</c>，只用于"这份记录有多旧"）。</summary>
            internal long Tick { get; }

            /// <summary>交给 <c>interface-name</c> 的值：只有可信读数才给名字，否则空串。</summary>
            internal string ForConfig => Authoritative ? Name : "";

            /// <summary>96 篇 §4.2 的日志行。<b>行格式是验收判据</b>，别随手改字段名。</summary>
            internal string LogLine => Authoritative
                ? $"物理出口选择={Name} ifIndex={IfIndex} gateway={(Gateway.Length == 0 ? "(无)" : Gateway)} " +
                  $"source=pre-start-default-route 原因={Reason} 证据={Detail}"
                : $"物理出口选择=未知；pre-start 结果不可用；退回接口枚举（非权威） 原因={Reason} 证据={Detail}";

            /// <summary>持久记录的一行（键值对；前台读回时按同一把尺子解析）。</summary>
            internal string PersistLine => string.Join(" ",
                "Name=" + (Name.Length == 0 ? "-" : Name),
                "IfIndex=" + IfIndex.ToString(CultureInfo.InvariantCulture),
                "Gateway=" + (Gateway.Length == 0 ? "-" : Gateway),
                "Source=pre-start-default-route",
                "Authoritative=" + (Authoritative ? "1" : "0"),
                "Captured=" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                "Tick=" + Tick.ToString(CultureInfo.InvariantCulture),
                "Reason=" + Reason,
                "Detail=" + Detail);
        }

        private static readonly object Gate = new();
        private static Reading _current = Unknown("尚未采集");
        private static int _captured;   // 0 = 本进程还没采过（前台读持久记录时用得上）

        /// <summary>最近一次采集结果（绝不返回 null）。</summary>
        internal static Reading Current
        {
            get { lock (Gate) { return _current; } }
        }

        /// <summary>本进程是否已采过（前台进程没有采集点，读的是持久记录）。</summary>
        internal static bool HasCaptured
        {
            get { lock (Gate) { return Volatile.Read(ref _captured) != 0; } }
        }

        /// <summary>可信读数里的出口名；不可信或未采集 ⇒ 空串（调用方按"未知"降级）。</summary>
        internal static string CurrentName => Current.ForConfig;

        /// <summary>出口名，可信就用记录，否则退回调用方给的旧读数（Go 侧 <c>BoundInterface</c>）。</summary>
        internal static string CurrentNameOr(string fallback)
        {
            string n = CurrentName;
            return n.Length > 0 ? n : fallback;
        }

        /// <summary>
        /// 采一次并落记录。绝不抛 —— 调用点在平台同步的 <c>Connect</c> 里，
        /// 这里失败最多退化成"非权威"，不能把一次拨号拦下来（口径同 96 篇 §4.1.6）。
        /// </summary>
        internal static Reading Capture(string reason)
        {
            Reading r;
            try
            {
                r = Probe(reason);
            }
            catch (Exception ex)
            {
                r = Unknown($"采集异常 {ex.GetType().Name}: {ex.Message}");
            }

            lock (Gate) { _current = r; }
            Volatile.Write(ref _captured, 1);

            try { Persist(r); } catch { /* 落盘失败不影响本次判定，前台只是读不到 */ }
            try
            {
                if (r.Authoritative) RollingLog.Info("egress", r.LogLine);
                else RollingLog.Warn("egress", r.LogLine);
            }
            catch { /* 日志出口偶尔不可用 */ }
            try
            {
                ClashVpnPlugin.LogSession(
                    $"evt=egress name={(r.Name.Length == 0 ? "-" : r.Name)} ifIndex={r.IfIndex} " +
                    $"authoritative={(r.Authoritative ? 1 : 0)} reason={reason}");
            }
            catch { /* 会话日志同样只是证据，不是判据 */ }
            return r;
        }

        /// <summary>
        /// 从 LocalState 读回上一次（插件进程写的）记录里的出口名；不可用返回空串。
        /// ★ 只给前台用（它没有"Start 之前"这个时点）：读同一份记录，不另做一次探测。
        /// ★ 两道复核，缺一不可：
        ///   ① <c>Authoritative=1</c> —— 非权威记录本来就不该进内核；
        ///   ② 这张卡<b>现在还在、还是 Up</b> —— 记录可能来自上一次会话（换了网/拔了网卡）。
        ///      名字对得上且网卡在，出口就还是这张卡（SSID/网关变不改变"从哪张卡出"）；
        ///      卡没了或掉了就必须放弃，否则会把内核对端钉在一张不存在的网卡上
        ///      （mihomo <c>iface.ResolveInterface</c> 失败 ⇒ 所有出站全废）。
        /// </summary>
        internal static string ReadPersistedName()
        {
            try
            {
                string path = PersistedPath();
                if (path.Length == 0 || !System.IO.File.Exists(path))
                    return "";

                string name = "";
                bool authoritative = false;
                foreach (string kv in System.IO.File.ReadAllText(path).Split(' '))
                {
                    int eq = kv.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = kv.Substring(0, eq);
                    string v = kv.Substring(eq + 1).Trim();
                    if (k.Equals("Name", StringComparison.Ordinal)) name = v == "-" ? "" : v;
                    else if (k.Equals("Authoritative", StringComparison.Ordinal)) authoritative = v == "1";
                }
                if (!authoritative || name.Length == 0)
                    return "";

                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (!string.Equals(ni.Name, name, StringComparison.Ordinal)) continue;
                    if (ni.OperationalStatus != OperationalStatus.Up)
                        return "";
                    if (IsOurs(name))
                        return "";
                    return name;
                }
            }
            catch { /* 读不到/查不到就当没有记录 —— 前台退回今天的空串行为 */ }
            return "";
        }

        // ────────────────────────────────────────────────────────────────────
        // 探测
        // ────────────────────────────────────────────────────────────────────

        private static Reading Probe(string reason)
        {
            var evidence = new StringBuilder();
            var seen = new List<string>();

            // ① 让操作系统选一次源地址。UDP connect 不握手、不发包，只触发一次路由查找。
            foreach (string target in ProbeTargets)
            {
                string src = TrySourceAddress(target, out string why);
                if (src.Length == 0)
                {
                    evidence.Append($"{target}=×({why}) ");
                    continue;
                }
                evidence.Append($"{target}→src={src} ");
                if (!seen.Contains(src)) seen.Add(src);
            }

            if (seen.Count > 1)
            {
                // 不同目标选出不同源地址 ⇒ 存在更具体的路由，不能当"默认出口"直说。
                evidence.Append($"★冲突：{seen.Count} 个源地址 [{string.Join(",", seen)}] ");
                return Unknown("探针目标给出多个源地址（存在更具体路由）", evidence.ToString());
            }
            if (seen.Count == 0)
                return Unknown("UDP 探针全部失败（无路由/栈拒绝）", evidence.ToString());

            // ② 源地址 → 网卡。这是正证据：该地址就是这张卡上的一条单播地址。
            string owner = "";
            int ownerIndex = -1;
            string ownerGateway = "";
            string ownerStatus = "";
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    bool match = false;
                    try
                    {
                        foreach (UnicastIPAddressInformation u in ni.GetIPProperties().UnicastAddresses)
                        {
                            if (u.Address.AddressFamily == AddressFamily.InterNetwork &&
                                u.Address.ToString() == seen[0]) { match = true; break; }
                        }
                    }
                    catch { /* 单张卡读不到不影响别人 */ }
                    if (!match) continue;

                    owner = ni.Name;
                    ownerStatus = ni.OperationalStatus.ToString();
                    try { ownerIndex = ni.GetIPProperties().GetIPv4Properties()?.Index ?? -1; }
                    catch { ownerIndex = -1; }
                    ownerGateway = FirstGateway(ni);
                    break;
                }
            }
            catch (Exception ex)
            {
                return Unknown($"源地址 {seen[0]} 映射网卡失败 {ex.GetType().Name}", evidence.ToString());
            }

            if (owner.Length == 0)
                return Unknown($"源地址 {seen[0]} 在适配器表里找不到归属卡", evidence.ToString());

            // ③ 可能是我们自己的隧道（理论上 Start 之前不会，但第三方 VPN 会在）。
            if (IsOurs(owner))
                return Unknown($"源地址落在自家 L3 接口 [{owner}] 上", evidence.ToString());
            if (!string.Equals(ownerStatus, "Up", StringComparison.OrdinalIgnoreCase))
                return Unknown($"选中的卡 [{owner}] 状态={ownerStatus}", evidence.ToString());

            evidence.Append($"归属={owner} ifIndex={ownerIndex} status={ownerStatus} ");
            return new Reading(owner, ownerIndex, ownerGateway,
                $"pre-start-default-route:{reason}", evidence.ToString().Trim(), true,
                Environment.TickCount64);
        }

        /// <summary>UDP 探针：返回操作系统为这个目标选的源 IPv4 地址；失败返回空串。</summary>
        private static string TrySourceAddress(string target, out string why)
        {
            why = "";
            try
            {
                IPAddress dst = IPAddress.Parse(target);
                using var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                sock.Connect(new IPEndPoint(dst, 53));
                var local = sock.LocalEndPoint as IPEndPoint;
                if (local == null || local.Address.Equals(IPAddress.Any))
                {
                    why = "源地址未分配";
                    return "";
                }
                return local.Address.ToString();
            }
            catch (Exception ex)
            {
                why = ex.GetType().Name;
                return "";
            }
        }

        /// <summary>该卡的第一个 IPv4 默认网关（读不到返回空串，不抛）。</summary>
        private static string FirstGateway(NetworkInterface ni)
        {
            try
            {
                foreach (GatewayIPAddressInformation g in ni.GetIPProperties().GatewayAddresses)
                {
                    if (g.Address == null || g.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (g.Address.Equals(IPAddress.Any)) continue;
                    return g.Address.ToString();
                }
            }
            catch { /* 读不到网关不影响出口判定本身 */ }
            return "";
        }

        /// <summary>是不是我们自己的 L3 接口（名字以 profile 名开头，与路由桶同一套判据）。</summary>
        private static bool IsOurs(string name) =>
            name.StartsWith(GracefulTeardown.ProfileName, StringComparison.OrdinalIgnoreCase);

        private static Reading Unknown(string reason, string detail = "") =>
            new("", -1, "", reason, detail, false, Environment.TickCount64);

        // ────────────────────────────────────────────────────────────────────
        // 持久记录（两个进程共享 LocalState）
        // ────────────────────────────────────────────────────────────────────

        private static string PersistedPath()
        {
            try
            {
                string dir = Windows.Storage.ApplicationData.Current.LocalFolder.Path;
                return dir.Length == 0 ? "" : System.IO.Path.Combine(dir, FileName);
            }
            catch { return ""; }
        }

        private static void Persist(Reading r)
        {
            string path = PersistedPath();
            if (path.Length == 0) return;
            System.IO.File.WriteAllText(path, r.PersistLine + "\r\n", new UTF8Encoding(false));
        }
    }
}
