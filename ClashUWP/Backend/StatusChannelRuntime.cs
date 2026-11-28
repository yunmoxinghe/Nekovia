using System;
using System.Threading.Tasks;

using ClashUWP.Backend.Mihomo;

namespace ClashUWP.Backend
{
    /// <summary>
    /// 【后端 · 状态通道的 I/O 层】把平台读数、内核快照、订阅引用三路并成<b>一份</b>快照。
    ///
    /// 【★ 为什么必须只有一次 <c>GetProfilesAsync</c>】
    ///   <c>OurStatusAsync</c> 与 <c>ConnectedSubIdAsync</c> 过去各自全量枚举一遍 profile 存储，
    ///   3 秒轮询里就是两次 RPC。除了慢，两次之间平台可能换态 ⇒ 界面出现
    ///   "状态 Connected、订阅 id 空"这种自相矛盾的一拍。现在
    ///   <see cref="VpnProfileSetup.ReadSessionProbeAsync"/> 一次枚举同时产出两者。
    ///
    /// 【★ 三路并发，不是串行】
    ///   平台读数、内核回环、订阅文件互不依赖；串行会把一次 UI 刷新的延迟叠成三份。
    ///   每一路各自兜底：一路坏了只让那一格降级，不会让整份快照失败。
    ///
    /// 【★ 这一层允许有缓存，但只能有"订阅引用"这一格】
    ///   平台与内核读数必须每拍现读（它们就是"现在"）。订阅 id/显示名/上次拉取时间是
    ///   文件内容，10 秒内不会变；缓存 10 秒省下的是一轮 <c>settings.txt</c> + 目录列一遍。
    ///   ★ 显示名不是 id：快照里带的是 <c>SubId</c>，显示名只在 <c>DisplayArg</c> 里。
    ///
    /// 【★ 本类不碰 UI】定时/后台/CLI 都能调，不依赖 <c>MainComponent</c>、不依赖 Render。
    /// </summary>
    internal static class StatusChannelRuntime
    {
        internal enum ReadMode
        {
            /// <summary>内核全量：/configs + /proxies + /connections + /providers（配置视图兜底）。</summary>
            Full = 0,
            /// <summary>轻量：/configs + /connections，组/提供方沿用上一次全量结果。</summary>
            Light,
        }

        /// <summary>订阅引用的缓存窗口。见类注释最后一段。</summary>
        private const long SubscriptionCacheMs = 10_000;

        private static readonly object SubLock = new object();
        private static StatusChannel.SubscriptionRef? _sub;
        private static long _subMono;
        /// <summary>失效代数：写订阅（拉取/切换/删除）时 +1，在飞的重建只允许回填自己的那一代。</summary>
        private static long _subGeneration;

        /// <summary>
        /// 一次完整读数。并发安全；Revision 在<b>读开始时</b>取，同一 Epoch 内单调。
        /// ★【1.0.157 · P6】取号点必须是方法入口，不能是返回前：并发两次读（UI 2s 轮询 +
        ///   CLI <c>snapshot</c>）时，"先开始、后完成"的那次若在返回前取号，会拿到更大的 Revision，
        ///   <c>Accept</c> 就会用它覆盖先到的较新数据（最多一拍显示旧值/读不出）。
        ///   改成开始顺序后，后完成的旧读只会拿到更小的号，被 <c>Accept</c> 直接丢掉。
        /// ★【1.0.156 · P2】<paramref name="includeSubscription"/>=false 时<b>不读订阅引用</b>：
        ///   3 秒轮询（<c>MainComponent</c>）从不消费这一格，而它的重建要读两遍
        ///   <c>settings.txt</c> 并把 <c>subscriptions\</c> 下每份 YAML 全解析一遍。
        ///   CLI / app-service 的 <c>snapshot</c> 仍走默认 true —— 对外语义一字不改。
        /// </summary>
        internal static async Task<StatusChannel.Snapshot> ReadAsync(
            ReadMode mode = ReadMode.Full, bool includeSubscription = true)
        {
            // 速率走内核 1Hz 推送；这里只保证流在跑（幂等，重复调用无副作用）。
            KernelTrafficStream.EnsureStarted();

            long revision = StatusChannel.NextRevision();

            Task<VpnProfileSetup.SessionProbe> probeTask = SafeProbeAsync();
            Task<KernelView.Snapshot> kernelTask = SafeKernelAsync(mode);
            Task<StatusChannel.SubscriptionRef> subTask = includeSubscription
                ? ReadSubscriptionAsync()
                // ★ 不读也给"空引用"而不是 null：下游 Project/ToJson 的合同不变，
                //   消费侧（UI）本来就不读这一格。
                : Task.FromResult(StatusChannel.MakeSubscription("", "", null));

            await Task.WhenAll(probeTask, kernelTask, subTask).ConfigureAwait(false);

            VpnProfileSetup.SessionProbe probe = await probeTask.ConfigureAwait(false);
            KernelView.Snapshot kernel = await kernelTask.ConfigureAwait(false);
            StatusChannel.SubscriptionRef sub = await subTask.ConfigureAwait(false);

            StatusChannel.PlatformReading platform = StatusChannel.ReadPlatform(
                probe.Status, probe.SubId, probe.ProfileName, probe.Found);

            return StatusChannel.Project(
                platform, kernel, sub,
                revision,
                DateTimeOffset.Now,
                Environment.TickCount64,
                StatusChannel.Epoch);
        }

        /// <summary>
        /// 老调用方（CLI / 哨兵）只问"状态那一句"。<b>不读内核</b>：
        /// 这一路过去也只有平台读数，多打一次 /configs 只会把哨兵节拍拖慢。
        /// </summary>
        internal static async Task<string> LegacyStatusAsync()
        {
            VpnProfileSetup.SessionProbe probe = await SafeProbeAsync().ConfigureAwait(false);
            StatusChannel.PlatformReading platform = StatusChannel.ReadPlatform(
                probe.Status, probe.SubId, probe.ProfileName, probe.Found);
            return StatusChannel.LegacyStatusText(platform);
        }

        /// <summary>老调用方问"连的是哪条订阅"：空串 = 没连 / 连的是基础 profile。</summary>
        internal static async Task<string> LegacyConnectedSubAsync()
        {
            VpnProfileSetup.SessionProbe probe = await SafeProbeAsync().ConfigureAwait(false);
            StatusChannel.PlatformReading platform = StatusChannel.ReadPlatform(
                probe.Status, probe.SubId, probe.ProfileName, probe.Found);
            return platform.Phase == StatusChannel.ConnectionPhase.Connected
                ? platform.ConnectedSubId
                : "";
        }

        /// <summary>app service 的 <c>snapshot</c> 动词：同一份结构化数据，轻量读。</summary>
        internal static async Task<string> SnapshotJsonAsync()
        {
            // ★ CLI / app-service 语义必须带订阅引用：<c>includeSubscription</c> 的
            //   默认值就是 true，这里显式写出来，防止以后有人把默认值改成 UI 侧的 false，
            //   把 snapshot 悄悄变成"没有订阅字段"的空壳（P2 的坑）。
            StatusChannel.Snapshot s = await ReadAsync(
                ReadMode.Light, includeSubscription: true).ConfigureAwait(false);
            return StatusChannel.ToJson(s);
        }

        /// <summary>订阅变了（拉取/切换/删除）就让它立刻失效，下一拍重建。</summary>
        internal static void InvalidateSubscription()
        {
            lock (SubLock)
            {
                _subMono = 0;
                // ★ 代数 +1：已经在飞的那次重建是按旧文件算的，不许它回来把旧值又存进缓存
                //   （否则"切完订阅"最多还要再等一个 10 秒窗口才看得到新值）。
                _subGeneration++;
            }
        }

        // ── 三路各自兜底 ──────────────────────────────────────────────────

        private static async Task<VpnProfileSetup.SessionProbe> SafeProbeAsync()
        {
            try
            {
                return await VpnProfileSetup.ReadSessionProbeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // ★ 读不出 ≠ 没配置。给"读不出"那一档（可重试），不要把用户的 Connected 报成断裂。
                return VpnProfileSetup.SessionProbe.Unreadable;
            }
        }

        private static async Task<KernelView.Snapshot> SafeKernelAsync(ReadMode mode)
        {
            try
            {
                return mode == ReadMode.Full
                    ? await KernelView.LoadAsync().ConfigureAwait(false)
                    : await KernelView.LoadLightAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // KernelView 内部已经分段落兜底；走到这里说明是它自己之外的异常（例如配置视图）。
                // 只留类型名，异常原文不进快照（快照只带机器码）。
                return KernelView.Snapshot.Failed($"读内核失败: {ex.GetType().Name}");
            }
        }

        private static async Task<StatusChannel.SubscriptionRef> ReadSubscriptionAsync()
        {
            long generation;
            lock (SubLock)
            {
                if (_sub != null && Environment.TickCount64 - _subMono < SubscriptionCacheMs)
                    return _sub;
                generation = _subGeneration;
            }

            try
            {
                // 返回的是 (id, url) 元组；这里只要 id。
                var (activeId, _) = await SubscriptionManager.GetActiveAsync().ConfigureAwait(false);
                var list = await SubscriptionManager.ListAsync().ConfigureAwait(false);

                SubscriptionManager.Profile? self = null;
                foreach (SubscriptionManager.Profile p in list)
                {
                    // ★ 判等走唯一口径（大小写在 settings 值与文件名之间可以不一致）。
                    if (SubscriptionManager.IdEquals(p.Id, activeId)) { self = p; break; }
                }

                // DateTime → DateTimeOffset：FetchedAt 是文件 mtime 的本地时间，
                // 这里只给人看（Age 一律用 ObservedMonoMs），带本地偏移是诚实的。
                DateTimeOffset? at = self == null
                    ? null
                    : new DateTimeOffset(self.FetchedAt);

                StatusChannel.SubscriptionRef sub = StatusChannel.MakeSubscription(
                    activeId, self?.Name, at);

                lock (SubLock)
                {
                    // ★ 这一代没被写订阅作废才回填；否则本轮结果直接丢弃（下一拍重建）。
                    if (generation == _subGeneration)
                    {
                        _sub = sub;
                        _subMono = Environment.TickCount64;
                    }
                }
                return sub;
            }
            catch (Exception)
            {
                // 订阅文件读不出来不该让整份状态失败：保留上一次，没有就给空引用。
                lock (SubLock)
                {
                    if (_sub != null) return _sub;
                }
                return StatusChannel.MakeSubscription("", "", null);
            }
        }
    }
}
