using System;
using System.Threading;
using System.Threading.Tasks;

using ClashUWP.Vpn;

namespace ClashUWP.Backend
{
    /// <summary>
    /// ★【1.0.119 · 订阅定时自动更新】按间隔重新拉取<b>当前生效那份</b>订阅的执行环。
    ///
    /// 【判据不在这里】"该不该动手"整段是纯函数 <see cref="SubscriptionAutoPolicy"/>，
    ///   离线夹具钉着（默认关、认不出的档位当关、失败退避、连着 VPN 也照样动手）。
    ///   本类只做三件事：读现值 → 问判据 → 动手并记账。
    ///
    /// 【★ 两条路：前台环 + 系统定时任务】
    ///   ① 前台环：挂在 <see cref="Diagnostics.StartOnce"/> 上，应用开着时每
    ///      <see cref="SubscriptionAutoPolicy.CheckEvery"/> 拍一次，进程退出即止；
    ///      UWP 被<b>挂起</b>时整个进程冻住，<c>Task.Delay</c> 跟着停表
    ///      （"开着应用"严格说是"处于恢复态"）。
    ///   ② 定时任务：<see cref="BackgroundRefresh"/> 注册的进程内 <c>TimeTrigger</c>，
    ///      应用没开着也能把进程拉起来跑<b>一轮</b>（触发间隔 = 自动更新档位，最小 15 分钟）。
    ///      它调的是同一段判据与同一个单轮入口 <see cref="RunOnceAsync"/>，不是第二套逻辑。
    ///   ★ 界面那行小字必须写「下次 ≈」而不是保证一个时刻：定时任务由系统调度
    ///     （官方：到点后 15 分钟内挑时机），且省电模式/后台应用限制会让它不跑。
    ///     把"没跑"伪装成"已经更新过了"是这一类功能最常见的谎。
    ///
    /// 【为什么用 fetchedAt（文件 mtime）而不是另开一个时间戳文件】
    ///   <c>subscriptions/{id}.yaml</c> 的写入时刻<b>就是</c>"上次拉成功"的时刻，
    ///   而且 <c>SubscriptionManager.ListAsync</c> 已经在读它。再开一个
    ///   <c>lastFetch.txt</c> 会出第二种真相：写失败、或程序在写完 yaml 之前崩，
    ///   两个文件就永久分叉。口径同 <c>Profile.FetchedAt</c>。
    ///
    /// 【连续失败只在内存里计】落盘要往 <c>settings.txt</c> 追加，而那个文件是
    ///   <b>追加胜出</b>的语义，把易变的失败计数写进去会让它只增不减；
    ///   重启后清零的后果只是"多试一次"，可接受。
    /// </summary>
    internal static class SubscriptionAutoUpdater
    {
        private static int _started;
        private static int _failStreak;

        /// <summary>
        /// ★ 首拍只等这么久。实测 UWP 前台经常启动几秒就被挂起（20:56:34 启动 → 20:56:40
        /// Suspending），而旧版首拍要等满一个 <see cref="SubscriptionAutoPolicy.CheckEvery"/>
        /// （5 分钟）—— 在这种使用方式下等于"自动更新永不检查"，日志里连一行 sub-auto 都不会有。
        /// 3 秒足够让启动对账与 settings 落定，又能在挂起前完成第一拍。
        /// </summary>
        private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(3);

        // ★ 叫醒通道：Resuming / 改档位等"刚好有理由马上看一眼"的时机。
        //   用 TaskCompletionSource 而不是信号量：环是 async 的，等待要能 await。
        private static readonly object KickLock = new object();
        private static bool _kickPending;
        private static TaskCompletionSource<bool>? _kickTcs;

        /// <summary>
        /// 当前连续失败次数（界面那句"已退避"要读它）。★ 只暴露读、不暴露写：
        /// 计数归零只有一种方式 —— 真的拉成功一次。
        /// </summary>
        internal static int FailStreak => _failStreak;

        /// <summary>上次判据的结论文本（画在订阅页那行小字上，让用户看得见"为什么没跑"）。</summary>
        internal static string LastNote = "还没检查";

        /// <summary>幂等启动：重复调用只有一次生效。</summary>
        internal static void StartOnce()
        {
            if (Interlocked.Exchange(ref _started, 1) != 0) return;
            _ = LoopAsync();
        }

        /// <summary>
        /// 把等待中的环立刻叫醒（恢复前台、改档位后各叫一次）。环还没武装时无意义，直接返回，
        /// 所以 App 的 Resuming 钩子不必判断当前进程是不是插件宿主。
        /// 重复叫只补一拍：<see cref="_kickPending"/> 会把积压的多次合并成已完成的等待。
        /// </summary>
        internal static void Kick(string why)
        {
            if (Volatile.Read(ref _started) == 0) return;

            TaskCompletionSource<bool>? tcs;
            lock (KickLock)
            {
                _kickPending = true;
                tcs = _kickTcs;
            }
            RollingLog.Info("sub-auto", $"提前叫醒：{why}");
            tcs?.TrySetResult(true);
        }

        /// <summary>取下一次"被叫醒"的等待；已经叫过且尚未消费时立刻返回已完成任务。</summary>
        private static Task ArmKickWait()
        {
            lock (KickLock)
            {
                if (_kickPending)
                {
                    _kickPending = false;
                    return Task.CompletedTask;
                }
                if (_kickTcs == null || _kickTcs.Task.IsCompleted)
                    _kickTcs = new TaskCompletionSource<bool>();
                return _kickTcs.Task;
            }
        }

        private static async Task LoopAsync()
        {
            // ★ 首拍不再等满一个检查节拍：旧注释说"清单还没读上来"，但 ListAsync 读的是
            //   LocalState 里的文件，启动 3 秒后早已就位；而被挂起后 Task.Delay 会停表，
            //   等 5 分钟的实际结果就是"一次都不跑"（本轮取证：19:36→20:56 没有任何 sub-auto 行）。
            //   首拍之后仍按 CheckEvery 节拍；Resuming / 改档位通过 Kick 把等待提前结束。
            RollingLog.Info("sub-auto",
                $"环已武装：首拍 {StartupDelay.TotalSeconds:0}s，之后每 {SubscriptionAutoPolicy.CheckEvery.TotalMinutes:0} 分钟；恢复/改档位会提前叫醒");
            bool first = true;
            while (true)
            {
                Task kick = ArmKickWait();
                Task delay = Task.Delay(first ? StartupDelay : SubscriptionAutoPolicy.CheckEvery);
                first = false;
                await Task.WhenAny(delay, kick);
                try
                {
                    await TickOnceAsync();
                }
                catch (Exception ex)
                {
                    // 环不能死：这一支一死，"自动更新"就变成界面上一句永远不变的谎。
                    // 只记日志不动状态，下一拍照样问。
                    RollingLog.Error("sub-auto", "检查节拍异常（环继续）", ex);
                    LastNote = $"检查异常 {ex.GetType().Name}（环未退出）";
                }
            }
        }

        /// <summary>
        /// ★【定时任务入口】不依赖 <see cref="Diagnostics.StartOnce"/> 的显式单轮：
        ///   由 <c>App.OnBackgroundActivated</c> 在 TimeTrigger 激活时调用。
        ///   ★ 必须先读 settings.txt —— 定时激活可能是平台刚拉起来的空进程，
        ///     没有任何 UI 装配替我们 Load（不读的话 <c>SubAutoMinutes</c> 永远是默认 0=关）。
        /// </summary>
        internal static async Task RunOnceAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            await AppSettings.LoadAsync();
            ct.ThrowIfCancellationRequested();
            await TickOnceAsync(scheduled: true, ct);
        }

        private static async Task TickOnceAsync(bool scheduled = false, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            int minutes = AppSettings.SubAutoMinutes;
            var active = await SubscriptionManager.GetActiveAsync();
            ct.ThrowIfCancellationRequested();
            var profiles = await SubscriptionManager.ListAsync();
            DateTime? fetchedAt = null;
            foreach (var p in profiles)
                // ★【1.0.133.2】判"是不是生效那一份"走唯一口径（<see cref="SubscriptionManager.IdEquals"/>）：
                //   这里以前用 <c>p.Id == active.Id</c>（区分大小写），而 id 的 casing 在
                //   <c>subActive=</c> 的值与 <c>{id}.yaml</c> 的文件名上可以不一致 ⇒ 找不到就是
                //   <c>fetchedAt=null</c>，这一拍"没有上次"⇒ 永远不更新，且一声不出。
                if (SubscriptionManager.IdEquals(p.Id, active.Id)) fetchedAt = p.FetchedAt;

            // ★★【1.0.122 · 这里不再读会话状态】原先每一拍先 <c>ProfileGate.StatusAsync()</c>
            //   再据此 Skip，为的是"别把在跑的隧道换掉"。现读 Verge：自动与手动同一个
            //   <c>update_profile</c>，判据里没有会话这一项，更新当前那份就是
            //   <c>PUT /configs?force=true</c> 原地热重载（证据逐条在
            //   <see cref="SubscriptionAutoPolicy"/> 类注释与 Docs/63 §四）。
            //   我们这一路本来就等价：写正文 + 热重载，而写系统 VPN profile 那一步
            //   照旧过 1.0.101 的全局写入闸（Docs/52：会话挂着就跳过并记欠账、断开后由边沿对账补）。
            //   ⇒ 少读一次状态还有一层好处：判据不再依赖那条最容易中毒的读数
            //     （Docs/45 的 0x80070006 读数污染），到没到点只由文件 mtime 决定。
            var d = SubscriptionAutoPolicy.Decide(minutes, DateTime.Now, fetchedAt,
                                                  ProfileGate.SwitchInProgress,
                                                  active.Id.Length > 0, _failStreak);
            LastNote = d.Why;

            if (!d.ShouldRun)
            {
                // 前台环每 5 分钟一次，逐拍记日志只会刷屏；定时触发是几小时才一次，
                // 必须留证"这一拍来过、为什么没动手"。
                if (scheduled)
                    RollingLog.Info("sub-auto", $"定时触发：本拍跳过 —— {d.Why}");
                return;
            }

            // ★ 定时那一拍不排队等闸：后台任务有 30 秒执行窗口，耗在等闸上比跳过更糟。
            //   同一进程里前台环 5 分钟内还会再来，下一拍自然接上。
            var r = await ProfileGate.UpdateActiveSubscriptionAsync(skipIfBusy: scheduled, ct);

            // ★ 超时/被取消不算"更新失败"：定时任务的下一拍是几小时后，
            //   把取消记进失败退避会让一次 30 秒超时污染后面几拍。
            if (ct.IsCancellationRequested)
            {
                LastNote = "本轮超时/被取消，下一拍再试";
                RollingLog.Warn("sub-auto", "定时触发：本轮超时/被取消，不计失败，留待下一拍");
                return;
            }

            string trigger = scheduled ? "定时" : "前台";
            if (r.Ok)
            {
                _failStreak = 0;
                LastNote = $"已自动更新：{r.Message}";
                RollingLog.Info("sub-auto", $"更新成功（{trigger}触发，间隔 {minutes} 分钟） {r.Message}");
            }
            else
            {
                // 闸门被进行中的变更占着：这一拍让位，不记失败（不是"更新坏了"）。
                if (scheduled && r.Message.StartsWith("ProfileGate=忙", StringComparison.Ordinal))
                {
                    LastNote = $"本轮让给进行中的变更：{r.Message}";
                    RollingLog.Info("sub-auto", $"定时触发：{LastNote}");
                    return;
                }

                _failStreak++;
                // ★ 日志里的"下次"按<b>当前</b> streak 现算：动手之前那个时刻配的是旧 streak，
                //   直接拿来写会把"退避到 12:00"和"已失败 1 次"配成一对，
                //   而按新 streak 真正的下次是 18:00 —— 日志里的时刻必须是这一拍算的。
                //   界面那行"下次"由 <c>MainComponent</c> 自己按现值算，这里不留第二份状态。
                // ★ 定时那一拍<b>不套用</b>前台环的退避：它由系统 TimeTrigger 按固定间隔再来，
                //   把 NextDueAt 写进日志会给出一个系统根本不会遵守的时刻。
                DateTime? nextDue = scheduled ? null
                    : fetchedAt == null ? null
                    : SubscriptionAutoPolicy.NextDueAt(fetchedAt.Value, minutes, _failStreak);
                LastNote = $"自动更新失败（连续 {_failStreak} 次，已退避）：{r.Message}";
                // ★ 失败必须出声：静默失败 = 用户的订阅悄悄过期几周，
                //   而他以为"开了自动更新就不用管"。口径同 1.0.80 的轮询哨兵。
                RollingLog.Warn("sub-auto",
                    $"连续失败 {_failStreak} 次（{trigger}触发），" +
                    (scheduled
                        ? "下一拍由系统定时任务按间隔重试"
                        : $"下次退避到 {(nextDue == null ? "—" : nextDue.Value.ToString("MM-dd HH:mm"))}") +
                    $"：{r.Message}");
            }
        }
    }
}
