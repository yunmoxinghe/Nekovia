using System;
using System.Threading;

namespace ClashUWP.Backend
{
    /// <summary>
    /// 【后端 · 状态契约】一次读数 = 一份不可变快照，带 <c>Epoch</c> + 单调 <c>Revision</c>。
    ///
    /// 【★ 为什么不再用 bool / 一句人话当状态】
    ///   界面、CLI、哨兵过去各自读 <c>OurStatusAsync</c> / <c>ConnectedSubIdAsync</c>，
    ///   两句话之间没有任何一致性保证：一个说 Connected、另一个说没有订阅 id 的瞬间是存在
    ///   （平台在两次 <c>GetProfilesAsync</c> 之间正好换了态）。本文件把"这一轮看到的东西"
    ///   收成<b>一份</b>快照，调用方只读一次。
    ///
    /// 【★ 三条正交轴，不许折叠】
    ///   · <see cref="ConnectionPhase"/>：平台会话在什么阶段；
    ///   · <see cref="KernelReachable"/>：内核回环 API 答不答话；
    ///   · <see cref="DataQuality"/>：这份快照里的数据新不新。
    ///   "平台说连上了"<b>不等于</b>"代理可用"（内核可能还没起来、或正在被拆），
    ///   反过来"内核答话"也不等于"隧道在"（内核可能只是没被收走）。把三者折成一个 bool
    ///   正是旧实现最容易骗人的地方。
    ///
    /// 【★ Epoch + Revision 只解决"同一生产者内的先后"】
    ///   进程重启 → 新 <c>Epoch</c>，旧值一律作废（<see cref="Accept"/>）。
    ///   Revision 与墙钟无关：系统改时间不会让序号倒退，也不会让两份快照"看起来更新"。
    ///   <see cref="Snapshot.ObservedMonoMs"/>（<c>Environment.TickCount64</c>）专门用来算
    ///   Age，<see cref="Snapshot.ObservedAt"/> 只给人看。
    ///
    /// 【★ 本文件是纯的】不读文件、不碰 WinRT、不联网：平台读数 + 内核快照 + 时钟 + 序号
    ///   进，快照出。离线夹具（<c>Tools/YamlShapeTest</c>）因此可以直接钉判据。
    ///   真正做 I/O 的那一层在 <c>StatusChannelRuntime</c>。
    ///
    /// 【★ 为后续推送预留的时序（本批不实现推送，只保证契约支持）】
    ///   ① 先订阅；② 再取快照；③ 丢弃 <c>revision &lt;= snapshot.revision</c> 的增量
    ///   （<see cref="Accept"/>）；④ 断线或快照过期（<see cref="AgeMs"/> 超阈值）一律重新
    ///   取快照，<b>不重放</b>历史增量。Epoch 不同 ⇒ 无条件重取。
    ///
    /// 【★ 错误文本不进接口字段】
    ///   <see cref="Failure"/> 只有机器码 + 分类 + 是否可重试 + 建议动作；
    ///   人读的异常原文继续只进滚动日志。理由：这些字段会被 CLI 与未来推送消费，
    ///   一段中文/英文句子既不能判等也不能本地化，还会把 token/URL 带出去。
    /// </summary>
    internal static class StatusChannel
    {
        /// <summary>契约版本。加字段可以，改语义必须进版本号。</summary>
        internal const int SchemaVersion = 1;

        /// <summary>
        /// 本进程的生产者实例 id。★ 不是随机数好看用的：两份快照来自不同进程时，
        /// Revision 的比较毫无意义（各自从 0 数），必须先比 Epoch。
        /// </summary>
        internal static readonly string Epoch = Guid.NewGuid().ToString("N");

        private static long _revision;

        /// <summary>只在<b>一次完整读数</b>里取一次；同一 Epoch 内严格单调。</summary>
        internal static long NextRevision() => Interlocked.Increment(ref _revision);

        // ── 契约 ──────────────────────────────────────────────────────────

        /// <summary>平台会话阶段。<b>不要再用 bool</b>：Connecting/Disconnecting 是真会出现的中间态。</summary>
        internal enum ConnectionPhase
        {
            Unknown = 0,
            Disconnected,
            Connecting,
            Connected,
            Disconnecting,
            Failed,
        }

        /// <summary>数据新鲜度。Unavailable 比 Stale 更糟，排序见 <see cref="QualityRank"/>。</summary>
        internal enum DataQuality
        {
            Unavailable = 0,
            Stale,
            Fresh,
        }

        /// <summary>
        /// 失败分类。<b>分类只回答"该谁动手"</b>：Transient=再试；NeedsUserAction=用户要同意/去设置；
        /// NotConfigured=没建/没配；Conflict=与进行中的操作撞了；Unsupported=平台/版本不支持；
        /// InternalBug=我们自己的判据坏了。
        /// </summary>
        internal enum FailureCategory
        {
            Transient = 0,
            NeedsUserAction,
            NotConfigured,
            Conflict,
            Unsupported,
            InternalBug,
        }

        /// <summary>建议动作。★ 是枚举不是句子 —— 句子由各自界面本地化。</summary>
        internal enum SuggestedAction
        {
            None = 0,
            Retry,
            WaitForSession,
            OpenSystemVpnSettings,
            RecreateProfile,
            CheckSubscription,
            ReportBug,
        }

        /// <summary>结构化失败。人读文本不在这里（见类注释最后一段）。</summary>
        internal sealed record Failure(
            string Code,
            FailureCategory Category,
            bool Retryable,
            SuggestedAction Action);

        /// <summary>
        /// 订阅引用。<see cref="SubId"/> 是稳定 id；显示名<b>永远不能</b>当 id 用
        /// （同一机场两条链接同名是实测过的，见 <c>SubscriptionManager</c> 的注册注释）。
        /// <see cref="DisplayKey"/> + <see cref="DisplayArg"/> 给界面做本地化：
        /// 有名字 → <c>subscription.name</c>，没名字 → <c>subscription.unnamed</c>。
        /// </summary>
        internal sealed record SubscriptionRef(
            string SubId,
            string DisplayKey,
            string DisplayArg,
            DateTimeOffset? FetchedAt);

        /// <summary>系统 VPN profile 的引用（名字是平台对象的名字，不是订阅名）。</summary>
        internal sealed record ProfileRef(string Name, bool Present);

        /// <summary>最近一次成功的动作。<see cref="At"/> 是墙钟，只给人看。</summary>
        internal sealed record LastSuccess(string What, DateTimeOffset At);

        /// <summary>
        /// 平台读数（投影的输入，不是对外快照）。
        /// <see cref="StatusText"/> 是平台原样 token；对外只暴露 <see cref="ConnectionPhase"/>。
        /// </summary>
        internal sealed record PlatformReading(
            string StatusText,
            string ConnectedSubId,
            string ProfileName,
            bool ProfileFound,
            ConnectionPhase Phase,
            DataQuality Quality,
            Failure? Failure);

        /// <summary>一份完整快照。不可变；字段只增不改语义。</summary>
        internal sealed record Snapshot(
            int SchemaVersion,
            string Epoch,
            long Revision,
            DateTimeOffset ObservedAt,
            long ObservedMonoMs,
            ConnectionPhase Phase,
            DataQuality Quality,
            bool KernelReachable,
            string ConnectedSubId,
            SubscriptionRef Subscription,
            ProfileRef Profile,
            LastSuccess? LastSuccess,
            Failure? Failure,
            ClashUWP.Backend.Mihomo.KernelView.Snapshot? Kernel);

        // ── 错误词表（唯一出处）────────────────────────────────────────────

        internal static class Failures
        {
            internal static readonly Failure ProfileMissing =
                new("profile.missing", FailureCategory.NotConfigured, false, SuggestedAction.RecreateProfile);

            internal static readonly Failure StatusUnreadable =
                new("status.unreadable", FailureCategory.Transient, true, SuggestedAction.Retry);

            internal static readonly Failure VpnFailed =
                new("vpn.failed", FailureCategory.Transient, true, SuggestedAction.Retry);

            internal static readonly Failure KernelTimeout =
                new("kernel.timeout", FailureCategory.Transient, true, SuggestedAction.Retry);

            internal static readonly Failure KernelUnreachable =
                new("kernel.unreachable", FailureCategory.Transient, true, SuggestedAction.Retry);

            /// <summary>
            /// 平台 profile 存储串行层拒绝发这一枪（上一条调用还没返回）。
            /// 属于 Conflict：不是配置坏了，也不是网络坏了，等会话落地即可。
            /// </summary>
            internal static readonly Failure ProfileStoreBusy =
                new("profile.store.busy", FailureCategory.Conflict, true, SuggestedAction.WaitForSession);

            /// <summary>
            /// 把 <c>VpnManagementErrorStatus</c> 的名字折成分类。
            /// ★ 用<b>名字</b>而不是数值：枚举成员随 SDK 增删，数值写死会在升级 SDK 时静默错位。
            /// 未知名字一律 InternalBug + 可重试，宁可多试一次也不要把未知报成安全。
            /// </summary>
            internal static Failure FromVpnError(string? statusName)
            {
                switch (statusName)
                {
                    case null:
                    case "":
                    case "Ok":
                        return new Failure("vpn.ok", FailureCategory.Transient, true, SuggestedAction.None);
                    case "ProfileNotFound":
                    case "InvalidProfileName":
                    case "InvalidConfiguration":
                        return new Failure("vpn.profile.invalid", FailureCategory.NotConfigured,
                            false, SuggestedAction.RecreateProfile);
                    case "AlreadyConnected":
                    case "NotConnected":
                        return new Failure("vpn.session.conflict", FailureCategory.Conflict,
                            false, SuggestedAction.WaitForSession);
                    case "UserNotConsented":
                    case "UserRequiredInteraction":
                        return new Failure("vpn.consent", FailureCategory.NeedsUserAction,
                            false, SuggestedAction.OpenSystemVpnSettings);
                    case "VpnUnsupported":
                    case "NotSupported":
                        return new Failure("vpn.unsupported", FailureCategory.Unsupported,
                            false, SuggestedAction.None);
                    default:
                        return new Failure("vpn.other." + statusName, FailureCategory.InternalBug,
                            true, SuggestedAction.ReportBug);
                }
            }
        }

        // ── 投影（纯函数）────────────────────────────────────────────────

        /// <summary>
        /// 平台原样 token → 读数。
        /// ★ "Profile缺失" 与 <c>StatusUnreadable</c> 是两个不同病因：
        ///   前者没配置（RecreateProfile），后者这一轮读不出（可重试）。
        /// </summary>
        internal static PlatformReading ReadPlatform(
            string? statusText, string? connectedSubId, string? profileName, bool profileFound)
        {
            string st = statusText ?? "";
            string sub = connectedSubId ?? "";
            string name = profileName ?? "";

            if (!profileFound || st == "Profile缺失")
            {
                return new PlatformReading(st, "", name, false,
                    ConnectionPhase.Unknown, DataQuality.Unavailable, Failures.ProfileMissing);
            }

            ConnectionPhase phase = MapPhase(st);
            if (phase == ConnectionPhase.Unknown)
            {
                // 平台给了个我们不认识的 token（或属性读失败）：判据不可信，不能猜成"断开"。
                return new PlatformReading(st, "", name, true,
                    ConnectionPhase.Unknown, DataQuality.Unavailable, Failures.StatusUnreadable);
            }

            // 只有 Connected 才携带订阅 id：Connecting 期间改生效态会把"尝试"当成"已切换"。
            return new PlatformReading(st,
                phase == ConnectionPhase.Connected ? sub : "",
                name, true, phase, DataQuality.Fresh,
                phase == ConnectionPhase.Failed ? Failures.VpnFailed : null);
        }

        /// <summary>平台连接状态文本 → 阶段。认不出的返回 Unknown（由调用方降级成 StatusUnreadable）。</summary>
        internal static ConnectionPhase MapPhase(string? statusText)
        {
            switch (statusText)
            {
                case "Connected": return ConnectionPhase.Connected;
                case "Connecting": return ConnectionPhase.Connecting;
                case "Disconnecting": return ConnectionPhase.Disconnecting;
                case "Disconnected": return ConnectionPhase.Disconnected;
                case "Failed": return ConnectionPhase.Failed;
                default: return ConnectionPhase.Unknown;
            }
        }

        /// <summary>订阅引用的唯一构造口径（有名字 / 没名字两档）。</summary>
        internal static SubscriptionRef MakeSubscription(
            string? subId, string? displayName, DateTimeOffset? fetchedAt)
        {
            string id = subId ?? "";
            string name = displayName ?? "";
            return new SubscriptionRef(id,
                name.Length > 0 ? "subscription.name" : "subscription.unnamed",
                name,
                fetchedAt);
        }

        /// <summary>
        /// 投影：平台读数 + 内核快照 + 订阅引用 + 时钟 + 序号 → 快照。<b>无 I/O</b>。
        ///
        /// 内核失败的归属：只有<b>平台说 Connected</b> 时"内核不可达"才算失败
        /// （内核本该在跑）。断开态下内核不在是正常的，不许凭空冒一条红灯。
        /// </summary>
        internal static Snapshot Project(
            PlatformReading platform,
            ClashUWP.Backend.Mihomo.KernelView.Snapshot? kernel,
            SubscriptionRef? subscription,
            long revision,
            DateTimeOffset observedAt,
            long observedMonoMs,
            string? epoch)
        {
            bool kernelReachable = kernel != null && kernel.Ok;
            Failure? failure = platform.Failure;

            if (platform.Phase == ConnectionPhase.Connected && !kernelReachable)
            {
                failure ??= kernel != null && kernel.QueryTimedOut
                    ? Failures.KernelTimeout
                    : Failures.KernelUnreachable;
            }

            DataQuality quality = platform.Quality;
            if (platform.Phase == ConnectionPhase.Connected)
            {
                // 连接态才把内核的新鲜度合进来：断开态里 UI 展示内核数据本来就是"上一轮"的，
                // 但那是预期行为，不该因此把整份快照标成 Stale。
                DataQuality kernelQuality = kernel == null
                    ? DataQuality.Unavailable
                    : kernel.Quality;
                quality = Worse(quality, kernelQuality);
            }

            SubscriptionRef sub = subscription ?? MakeSubscription("", "", null);
            LastSuccess? last = sub.FetchedAt is { } at
                ? new LastSuccess("subscription.fetch", at)
                : null;

            return new Snapshot(
                SchemaVersion,
                epoch ?? Epoch,
                revision,
                observedAt,
                observedMonoMs,
                platform.Phase,
                quality,
                kernelReachable,
                platform.ConnectedSubId ?? "",
                sub,
                new ProfileRef(platform.ProfileName ?? "", platform.ProfileFound),
                last,
                failure,
                kernel);
        }

        /// <summary>新鲜度取更差的一档（Unavailable &gt; Stale &gt; Fresh）。</summary>
        internal static DataQuality Worse(DataQuality a, DataQuality b) =>
            QualityRank(a) <= QualityRank(b) ? a : b;

        private static int QualityRank(DataQuality q) => q switch
        {
            DataQuality.Fresh => 2,
            DataQuality.Stale => 1,
            _ => 0,
        };

        // ── 修订号判据（未来推送也走这里）────────────────────────────────

        /// <summary>
        /// 新来的快照该不该覆盖已应用的那份。
        /// 规则：Schema 必须认识；Epoch 不同 ⇒ 接受（新生产者）；同 Epoch ⇒ Revision 必须更大。
        /// </summary>
        internal static bool Accept(Snapshot? applied, Snapshot incoming)
        {
            if (incoming.SchemaVersion != SchemaVersion) return false;
            if (applied == null) return true;
            if (!string.Equals(applied.Epoch, incoming.Epoch, StringComparison.Ordinal)) return true;
            return incoming.Revision > applied.Revision;
        }

        /// <summary>
        /// 增量判据（推送用）：订阅之后取到的快照 revision 之前的增量一律丢弃。
        /// 本批不推送，函数先立住 —— 时序见类注释。
        /// </summary>
        internal static bool AcceptIncrement(Snapshot baseline, string incrementEpoch, long incrementRevision) =>
            string.Equals(baseline.Epoch, incrementEpoch, StringComparison.Ordinal)
            && incrementRevision > baseline.Revision;

        /// <summary>Age（毫秒）。用单调时间戳算，系统改时间不影响。</summary>
        internal static long AgeMs(long observedMonoMs, long nowMonoMs) =>
            nowMonoMs <= observedMonoMs ? 0 : nowMonoMs - observedMonoMs;

        /// <summary>快照是否过期（推送/短缓存都该先问这一句）。</summary>
        internal static bool Expired(Snapshot s, long nowMonoMs, long maxAgeMs) =>
            AgeMs(s.ObservedMonoMs, nowMonoMs) > maxAgeMs;

        // ── 兼容老调用方 / 序列化 ────────────────────────────────────────

        /// <summary>
        /// 老调用方（CLI、哨兵、界面）认的那几个 token。派生自阶段，不再回读平台。
        /// ★ <c>ProfileGate.StatusUnreadable</c> 与这里同值（"状态读不出"）。
        /// </summary>
        internal static string LegacyStatusText(Snapshot s)
        {
            if (!s.Profile.Present) return "Profile缺失";
            if (s.Phase == ConnectionPhase.Unknown && s.Quality == DataQuality.Unavailable)
                return "状态读不出";
            return PhaseToken(s.Phase);
        }

        /// <summary>平台读数直接派生（老调用方不读内核，用这一支）。</summary>
        internal static string LegacyStatusText(PlatformReading p)
        {
            if (!p.ProfileFound) return "Profile缺失";
            return PhaseToken(p.Phase);
        }

        private static string PhaseToken(ConnectionPhase phase) => phase switch
        {
            ConnectionPhase.Connected => "Connected",
            ConnectionPhase.Connecting => "Connecting",
            ConnectionPhase.Disconnecting => "Disconnecting",
            ConnectionPhase.Disconnected => "Disconnected",
            ConnectionPhase.Failed => "Failed",
            _ => "状态读不出",
        };

        /// <summary>
        /// app service 的 <c>snapshot</c> 动词输出：与界面同一份结构化数据。
        /// ★ 刻意不带 <see cref="Snapshot.Kernel"/> 的组/连接全量 —— 那是页面数据，
        ///   不是状态总线；把几千条连接塞进 ValueSet 会把"取状态"变成高频搬砖。
        /// 字段名用 camelCase，枚举一律字符串（CLI 不该依赖数值序）。
        /// </summary>
        internal static string ToJson(Snapshot s)
        {
            string failure = s.Failure == null ? "null" : JsonObject(
                ("code", JsonString(s.Failure.Code)),
                ("category", JsonString(s.Failure.Category.ToString())),
                ("retryable", JsonBool(s.Failure.Retryable)),
                ("action", JsonString(s.Failure.Action.ToString())));

            string kernel = s.Kernel == null ? "null" : JsonObject(
                ("reachable", JsonBool(s.KernelReachable)),
                ("ok", JsonBool(s.Kernel.Ok)),
                ("quality", JsonString(s.Kernel.Quality.ToString())),
                ("fromConfigFile", JsonBool(s.Kernel.FromConfigFile)),
                ("queryTimedOut", JsonBool(s.Kernel.QueryTimedOut)),
                // ★【1.0.156】活性之外的字段级可用性（见 KernelView.Snapshot 的注释）：
                //   ok=true 而这两项 false 表示"内核在答话，但某一轮的组表/连接没读到"。
                ("groupsValid", JsonBool(s.Kernel.GroupsValid)),
                ("trafficValid", JsonBool(s.Kernel.TrafficValid)));

            string subscription = JsonObject(
                ("subId", JsonString(s.Subscription.SubId)),
                ("displayKey", JsonString(s.Subscription.DisplayKey)),
                ("displayArg", JsonString(s.Subscription.DisplayArg)),
                ("fetchedAt", s.Subscription.FetchedAt == null
                    ? "null"
                    : JsonString(s.Subscription.FetchedAt.Value.ToString("O"))));

            string profile = JsonObject(
                ("name", JsonString(s.Profile.Name)),
                ("present", JsonBool(s.Profile.Present)));

            string lastSuccess = s.LastSuccess == null ? "null" : JsonObject(
                ("what", JsonString(s.LastSuccess.What)),
                ("at", JsonString(s.LastSuccess.At.ToString("O"))));

            return JsonObject(
                ("schemaVersion", JsonNumber(s.SchemaVersion)),
                ("epoch", JsonString(s.Epoch)),
                ("revision", JsonNumber(s.Revision)),
                ("observedAt", JsonString(s.ObservedAt.ToString("O"))),
                ("observedMonoMs", JsonNumber(s.ObservedMonoMs)),
                ("phase", JsonString(s.Phase.ToString())),
                ("quality", JsonString(s.Quality.ToString())),
                ("kernelReachable", JsonBool(s.KernelReachable)),
                ("connectedSubId", JsonString(s.ConnectedSubId)),
                ("subscription", subscription),
                ("profile", profile),
                ("lastSuccess", lastSuccess),
                ("failure", failure),
                ("kernel", kernel));
        }

        // ★【1.0.141】手写 JSON，不用反射序列化：本包会走 NativeAOT/裁剪，
        //   <c>JsonSerializer.Serialize(object)</c> 在裁剪后会因匿名类型元数据缺失而失败
        //   （构建时的 IL2026/IL3050 就是这个警告）。这里只需要一层扁平对象，手写更小也更稳。

        private static string JsonObject(params (string Name, string Raw)[] props)
        {
            var sb = new System.Text.StringBuilder(64);
            sb.Append('{');
            for (int i = 0; i < props.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('"').Append(props[i].Name).Append("\":").Append(props[i].Raw);
            }
            return sb.Append('}').ToString();
        }

        private static string JsonNumber(long v) => v.ToString();

        private static string JsonBool(bool v) => v ? "true" : "false";

        private static string JsonString(string? v)
        {
            if (v == null) return "null";
            var sb = new System.Text.StringBuilder(v.Length + 2);
            sb.Append('"');
            foreach (char c in v)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
