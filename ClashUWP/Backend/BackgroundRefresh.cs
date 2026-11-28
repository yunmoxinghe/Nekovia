using System;
using System.Threading;
using System.Threading.Tasks;

using Windows.ApplicationModel.Background;
using Windows.Storage;

using ClashUWP.Vpn;

namespace ClashUWP.Backend
{
    /// <summary>
    /// ★【定时自动更新订阅】进程内后台任务（<c>TimeTrigger</c>）：应用没开着也能按档位拉一次。
    ///
    /// 【为什么可以"不改清单"】官方《Create and register an in-process background task》
    ///   §The manifest 写明：进程内任务<b>不</b>需要在清单里声明；只有 out-of-process 任务
    ///   必须声明（否则注册抛异常、认证也过不了）。本类注册时<b>不设</b>
    ///   <c>TaskEntryPoint</c>，平台按默认入口把激活派给 <c>App.OnBackgroundActivated</c>。
    ///
    /// 【为什么不放 OnLaunched】注册必须在<b>每个</b>可能承载激活的进程里发生一次，而
    ///   <c>OnLaunched</c> 只有"用户正常启动并建窗口"才走；无窗口的 AppService 实例不走它。
    ///   所以挂在 <c>App.Main</c> 里、<see cref="UpdateRecovery.IsPluginHost"/> 判定之后
    ///   （插件宿主进程不注册 —— 它开着的时候就在转发包，定时更新那一轮不该跟它抢
    ///   配置、热重载和系统 profile 的写入）。
    ///
    /// 【与前台环的关系】前台仍是 <see cref="SubscriptionAutoUpdater.StartOnce"/> 的
    ///   <see cref="SubscriptionAutoPolicy.CheckEvery"/> 环；本类只是"应用不在时"的补充
    ///   （不是替代）。两条路落到同一个单轮入口与同一把 <see cref="ProfileGate"/> 闸。
    /// </summary>
    internal static class BackgroundRefresh
    {
        /// <summary>
        /// 注册名。去重与激活分流都以它为准。
        /// ★ 改名等于换一条任务：旧注册会一直留在系统里，所以这个名字是长期契约。
        /// </summary>
        internal const string TaskName = "ClashUWP.SubscriptionAutoUpdate";

        /// <summary>官方下限：<c>TimeTrigger</c> 的 <c>freshnessTime</c> 小于 15 分钟时注册直接抛。</summary>
        private const int MinIntervalMinutes = 15;

        /// <summary>记录"上次注册时是哪个包版本"，用来在应用更新后按官方要求重置后台访问。</summary>
        private const string VersionKey = "subAutoTaskVersion";

        private static int _started;

        /// <summary>注册/重注册互斥：<c>Start</c> 与改档位后的 <see cref="OnIntervalChanged"/> 可能撞上。</summary>
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        /// <summary>
        /// 幂等注册（<c>App.Main</c> 里每个非插件宿主进程调一次）。
        /// 不阻塞入口线程：<c>RequestAccessAsync</c> / <c>Register</c> 都是 WinRT 异步，
        /// 在这里 <c>GetAwaiter().GetResult()</c> 就是 STA 上的标准死锁形状。
        /// </summary>
        internal static void Start()
        {
            if (Interlocked.Exchange(ref _started, 1) != 0) return;
            _ = ApplyAsync(force: false);
        }

        /// <summary>
        /// 档位变化后重注册（<see cref="ProfileGate.SetSubscriptionAutoMinutesAsync"/> 收尾时调）。
        /// 首次注册还没跑完时直接返回：那一路自己会读到新档位。
        /// </summary>
        internal static void OnIntervalChanged()
        {
            if (Volatile.Read(ref _started) == 0) return;
            _ = ApplyAsync(force: true);
        }

        private static async Task ApplyAsync(bool force)
        {
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                // ★ 注册发生在任何 UI 装配之前，settings.txt 不会有人替我们读：
                //   不先 Load，SubAutoMinutes 永远是默认 0（=关），这个任务就永远不注册。
                await AppSettings.LoadAsync().ConfigureAwait(false);

                int minutes = AppSettings.SubAutoMinutes;
                // ★【1.0.156】档位现在直接就是分钟（15/360/720/1440/4320），不再换算；
                //   仍然夹一道官方下限。15 分钟档正好等于下限，`Math.Max` 不会把它抬高。
                if (minutes > 0)
                    minutes = Math.Max(MinIntervalMinutes, minutes);

                // 官方 in-process 文档：应用更新后必须 RemoveAccess 再 RequestAccessAsync。
                // 只在"版本变了"的那一次做，不是每次启动都做。
                MaybeResetAccessAfterUpdate();

                BackgroundAccessStatus status = await BackgroundExecutionManager.RequestAccessAsync();
                RollingLog.Info("sub-task", $"后台访问申请结果={status}");
                if (!IsAllowed(status))
                {
                    // ★ 不允许就出声：否则用户只会看到"开了自动更新但关了应用就不动"。
                    RollingLog.Warn("sub-task",
                        $"后台访问未获准（{status}）⇒ 定时更新不注册；应用开着时的前台环照常。" +
                        "DeniedByUser/DeniedBySystemPolicy 对应 设置→系统→电池/后台应用 里的限制");
                    return;
                }

                // ★【1.0.156】通知按钮的后台激活通道（另一条进程内任务，名字见 TaskName）。
                //   借这里已经拿到的许可注册一次：官方要求"注册任何触发器之前先申请后台访问"，
                //   而这条申请链只在这里、带锁地跑。它与下面的档位分支<b>无关</b> ——
                //   "自动更新关了"也必须注册，否则通知上的「断开连接」点了没反应。
                ToastActionTask.EnsureRegistered();

                IBackgroundTaskRegistration? existing = FindExisting();

                if (minutes == 0)
                {
                    if (existing != null)
                    {
                        existing.Unregister(false);
                        RollingLog.Info("sub-task", $"档位=关，已注销定时任务 name={TaskName}");
                    }
                    else
                    {
                        RollingLog.Info("sub-task", "自动更新档位=关，不注册定时任务");
                    }
                    return;
                }

                if (existing != null && !force)
                {
                    // ★ 保留原注册 = 保留原来的下一次触发时刻。
                    //   每次启动都重注册会把"下次"推成"启动时刻 + 间隔"，
                    //   常开应用的用户反而永远等不到那一拍。
                    RollingLog.Info("sub-task",
                        $"定时任务已存在，跳过注册 name={TaskName}（触发间隔沿用上次注册）");
                    return;
                }

                if (existing != null)
                {
                    existing.Unregister(false);
                    RollingLog.Info("sub-task", $"档位变化，先注销旧注册 name={TaskName}");
                }

                var builder = new BackgroundTaskBuilder
                {
                    // ★ 不设 TaskEntryPoint：进程内任务的默认入口就是 App.OnBackgroundActivated。
                    Name = TaskName
                };
                builder.SetTrigger(new TimeTrigger((uint)minutes, false));

                // ★ 离线时让平台把这一拍压后，而不是让我们在 30 秒执行窗口里等网络超时。
                builder.AddCondition(new SystemCondition(SystemConditionType.InternetAvailable));

                BackgroundTaskRegistration reg = builder.Register();
                RollingLog.Info("sub-task",
                    $"定时任务已注册 name={reg.Name} 间隔={minutes} 分钟 " +
                    $"下次≈{DateTime.Now.AddMinutes(minutes):MM-dd HH:mm}");
            }
            catch (Exception ex)
            {
                // 注册失败只影响"应用关着时的那条路"；前台环与手动更新都不受影响。
                RollingLog.Error("sub-task", "注册定时更新任务失败（前台环不受影响）", ex);
            }
            finally
            {
                Gate.Release();
            }
        }

        private static bool IsAllowed(BackgroundAccessStatus status) =>
            status == BackgroundAccessStatus.AlwaysAllowed ||
            status == BackgroundAccessStatus.AllowedSubjectToSystemPolicy ||
            // 下面两档在 1607 之后已弃用，但老系统仍可能返回，按"允许"处理。
            status == BackgroundAccessStatus.AllowedWithAlwaysOnRealTimeConnectivity ||
            status == BackgroundAccessStatus.AllowedMayUseActiveRealTimeConnectivity;

        private static IBackgroundTaskRegistration? FindExisting()
        {
            foreach (var kv in BackgroundTaskRegistration.AllTasks)
            {
                if (kv.Value.Name == TaskName) return kv.Value;
            }
            return null;
        }

        /// <summary>
        /// 应用更新后重置后台访问（官方要求更新后 <c>RemoveAccess</c> 再 <c>RequestAccessAsync</c>）。
        /// 用包版本做"是不是更新后的第一次启动"，避免每次启动都重置。
        /// </summary>
        private static void MaybeResetAccessAfterUpdate()
        {
            try
            {
                string now = RollingLog.PackageVersion();
                var values = ApplicationData.Current.LocalSettings.Values;
                string last = values[VersionKey] as string ?? "";
                if (last == now) return;

                BackgroundExecutionManager.RemoveAccess();
                values[VersionKey] = now;
                RollingLog.Info("sub-task", $"版本变化 {last}→{now}：已重置后台访问，随后重新申请");
            }
            catch (Exception ex)
            {
                // 这一步失败不阻断注册：RequestAccessAsync 仍会发一次。
                RollingLog.Warn("sub-task",
                    $"更新后重置后台访问失败（继续申请）err={ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
