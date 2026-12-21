using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.UI.Reactor.Core;
using Reactor.Uwp.Hosting;

using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.AppService;
using Windows.ApplicationModel.Background;
using Windows.Foundation.Collections;

using Nekovia.Backend;
using Nekovia.Frontend;
using Nekovia.Vpn;

namespace Nekovia
{
    /// <summary>
    /// Reactor 入口 —— <b>只做入口该做的两件事</b>：起探针、起应用。
    ///
    /// 没有 App.xaml —— Reactor 是"用 C# 描述界面，不写 XAML"，所以这里不是
    /// <c>App : Application</c> + <c>InitializeComponent()</c>，而是
    /// <c>ReactorApplication&lt;T&gt;</c> + 手写 Main。
    ///
    /// 别改回 <c>Frame.Navigate(typeof(Page))</c>：纯 C# 的 Page 没有 XAML 生成的
    /// 元数据提供程序，XAML 框架按 Type 激活不了它，会直接访问冲突崩在 coreclr 里
    /// （事件日志是 Application Error 1000 / Faulting module coreclr.dll）。
    /// 要换页面就换 <c>ReactorApplication&lt;T&gt;</c> 的 T，或走框架自己的导航。
    /// </summary>
    internal sealed partial class App : ReactorApplication<MainComponent>
    {
        /// <summary>
        /// 本进程只为一条通知动作而被拉起（没建过窗口）：退出时不写"正常退出"证据。
        /// 见 <see cref="ExitIfHeadless"/> 与 Main 里 <c>Exiting</c> 钩子的判据。
        /// </summary>
        private static volatile bool _exitHeadlessWithoutCleanMark;

        public static void Main(string[] args)
        {
            // ★ 第一件事：起滚动日志（<c>LocalState\logs\app.log</c>）。
            //   放在所有其它工作之前，因为「进程起来过」本身就是需要取证的一行。
            //   之所以要自建：Debug.WriteLine 带 [Conditional("DEBUG")]，发布版/AOT
            //   里根本不会被编译进去 —— 以前发布版是<b>零日志</b>的。详见 RollingLog 类注释。
            RollingLog.Init(RollingLog.Role.App);
            // ★【1.0.143】把命令行原样记下来：这个 Main 是 UI 入口与 VpnHost 后台宿主
            //   <b>共用</b>的（见下面 2026-10-31 那段），而起 vpnClient 宿主时平台带的
            //   是 <c>-ServerName:VpnHost.AppX…mca</c>（实测），UI 进程则是
            //   <c>-ServerName:App.AppX…mca</c>。以前两种形态在 app.log 里
            //   长得一模一样，只能靠"同 pid 几百毫秒后出现 plugin.log 插件进程启动"猜；
            //   把 args 印出来，"这一只是不是后台宿主"变成一行就能读的事实。
            RollingLog.Info("app", $"启动 version={RollingLog.PackageVersion()} " +
                                   $"pid={System.Environment.ProcessId} " +
                                   $"args=[{string.Join(' ', args)}]");

            // ★【更新自愈】同一个 Main 既是 UI 入口也是 vpnClient 宿主入口。
            //   宿主退出不能被当成"上次正常退出"——否则更新强杀留下的痕迹会被抹掉。
            UpdateRecovery.IsPluginHost = HostArgs.IsVpnHost(args);
            // ★ 一行取证：args 原文已经在上面记过，这里再记判定结果，
            //   下次装机看 app.log 就能确认"这只被当成 UI 还是宿主"，不必再靠猜。
            RollingLog.Info("app", $"pluginHost={UpdateRecovery.IsPluginHost}（按 -ServerName 的值判定）");

            // ★【定时自动更新】进程内 TimeTrigger 任务：只在非插件宿主进程注册。
            //   放这里而不是 OnLaunched：无窗口的 AppService 实例不走 OnLaunched，
            //   而它们同样可能承载系统派来的定时激活（激活入口见 OnBackgroundActivated）。
            //   插件宿主在会话期间一直活着、正在转发包，不该再承担"应用不在时"的补充更新
            //   （跨进程的配置/内核写入互斥也不成立）。
            if (!UpdateRecovery.IsPluginHost)
                BackgroundRefresh.Start();

            // 启动探针（纯读 profile，不碰路由）现在归后端，且<b>不再阻塞启动线程</b>：
            // 原先在这里同步 GetAwaiter().GetResult() 等 WinRT 异步，是 STA 上的标准死锁形状。
            // 详见 StartupProbe 的类注释（审计项 P3）。
            StartupProbe.Start();

            // ★【1.0.53】协议激活订阅<b>不在这里做</b>（1.0.53/1.0.54 实测过两次都不行）：
            //   · 在 Main 里订阅 <c>CoreApplication.GetCurrentView().Activated</c>
            //     ⇒ <c>COMException: 找不到元素</c>（view 还没建，Main 太早）；
            //   · 写 <c>protected override void OnActivated</c> ⇒ 当时观察到"一次都没被调用"。
            //     ★【1.0.123 装机订正】这句只在「当时那两次实验」里成立：热激活（前台进程已活着）
            //     时它确实被调到，而且与下面 ① 那条自订 hook <b>各喂一遍</b>
            //     ⇒ 同一次协议激活被处理两次（一手日志在 Docs/63 §七 第 5 条）。
            //     成因（Reactor 何时接上分发）没查，也不影响本条结论：两条都在，去重归 HandleActivation。
            //   ⇒ 改到 <see cref="OnLaunched"/> 里、<c>base.OnLaunched()</c> 之后：
            //     那时 Reactor 已经建好 Window.Current 并 Activate，view 一定就位。
            //     而协议激活"冷启动"时平台<b>先</b>派发 Activated 再走 Launched 的可能性，
            //     由 <see cref="PendingSubscriptionUrl"/> 兜住（事件可能早于 UI 挂载，
            //     值先暂存，UI 的 UseEffect 挂载时再取走）。

            // ★【1.0.49】订阅 app 生命周期事件 —— 以前<b>一条都没接</b>。
            //   【为什么现在要接】UWP 前台进程会被系统挂起/节流/关闭，
            //   而"进程什么时候要没了"这件事<b>只有这些事件知道</b>。
            //   接上之后至少能做到两件事：
            //     ① 每次挂起/恢复/退出都<b>留一行证据</b>（发布版也能查）——
            //        以前这些时刻在 app.log 里是完全无痕的，
            //        复盘"某个时间点之后 app 就不对了"根本无从下手；
            //     ② 明确知道<b>前台哨兵什么时候会失效</b>：
            //        HealthMonitor 那条物理网络兜底跑在前台，app 一挂起它就停摆
            //        ⇒ 插件进程里那条同功能的看门狗（1.0.49 新增，
            //          Nekovia.Vpn/PhysicalNetworkWatchdog.cs）才是真正可靠的宿主。
            //   ★ 注意：<b>不在这三个事件里做收尾动作</b>（拆隧道之类）——
            //     隧道归平台管，插件侧才是它的宿主；app 退出时拆隧道是错的语义。
            //     这三个钩子只做"记证据 + 标状态"。
            Windows.ApplicationModel.Core.CoreApplication.Suspending += (s, e) =>
            {
                // Deferred 给出收尾窗口的时限（通常几秒），我们不用它做重活，只记一行。
                RollingLog.Info("lifecycle", "Suspending（app 将被挂起/节流）");
                IsSuspended = true;
                try { e.SuspendingOperation.GetDeferral().Complete(); }
                catch { /* 不占这个窗口也一样能挂起 */ }
            };
            Windows.ApplicationModel.Core.CoreApplication.Resuming += (s, e) =>
            {
                RollingLog.Info("lifecycle", "Resuming（app 恢复）");
                IsSuspended = false;
                // ★【1.0.141 · 状态通道】恢复必须立刻刷一次：挂起期间轮询停表，
                //   而状态/内核都可能在这段时间里变过（会话被系统收走、内核重启）。
                SignalResume();
                // ★ 挂起期间 Task.Delay 停表，而订阅自动更新的"到点"只由文件 mtime 与现在时刻决定
                //   ⇒ 恢复这一刻是最该立刻看一眼的时机（环没武装时 Kick 自己返回，插件宿主里无副作用）。
                SubscriptionAutoUpdater.Kick("Resuming");
            };
            Windows.ApplicationModel.Core.CoreApplication.Exiting += (s, e) =>
            {
                RollingLog.Info("lifecycle", "Exiting（app 正在退出）");
                // 只有 UI 进程能代表"用户正常退出"；宿主进程退出不代表会话安全结束。
                // ★ 只为通知按钮临时拉起的无窗口进程也不代表任何一次正常退出（见 ExitIfHeadless）。
                if (!UpdateRecovery.IsPluginHost && !_exitHeadlessWithoutCleanMark)
                    UpdateRecovery.MarkCleanExit();
            };

            Windows.UI.Xaml.Application.Start(_ => new App());
            // ★★【2026-10-31 现读记一条，别再当成"Main 只在 UI 进程里跑"】
            //   本方法是这个包<b>两个 &lt;Application&gt; 入口共用的唯一 exe 入口</b>，而清单里
            //   windows.backgroundTasks 那条 Extension 带着 Executable（1.0.102 臂 B 实测：删掉
            //   只留 EntryPoint ⇒ 0x80080204「此类型的任务需要自定义后台任务宿主」）⇒
            //   平台拉 vpnClient 宿主时<b>跑的就是这个 Main</b>，一路跑到这里起 XAML。
            //   一手实物（pid 7516，同一进程 108 ms 内两行）：
            //     22:33:56.770 [app.log]    app 启动 pid=7516          ← Main
            //     22:33:56.878 [plugin.log] bgtask 插件进程启动 pid=7516 ← VpnBackgroundTask.Run
            //   四个后果：① 宿主进程有一只可被前台化的空帧（有 XAML 那层、无内容树 —— 外壳只在
            //   OnLaunched 里建，而该进程出生后的前 9 分钟里没有任何 OnLaunched 形状的行）；
            //   ② StartupProbe 与三个生命周期钩子
            //   跑在插件宿主里；③ <c>VpnBackgroundTask.Run</c> 里的 <c>Init(Role.Plugin)</c>
            //   把<b>进程级</b> role 变量翻走，于是同一 pid 的行按调用路径分裂进两个文件
            //   （.894 那行 probe 由 Main 发起，却写进了 plugin.log）；
            //   ④ EnsureActivationSubscribed 的闸是进程级 static，自订 hook 只挂到第一个跑
            //   OnLaunched 的 view（7516 直到 22:43:10 才挂上）。
            //   取证与判据：Docs/63 §1.2c 第 4 条、§六 第 1d 行。<b>改法未做</b>（要动入口形态，
            //   会连带臂 C 那条"宿主独立 pid"的装机判据），本批只把事实钉在代码旁边。
        }

        /// <summary>
        /// ★【1.0.156】通知按钮（<c>activationType='background'</c>）的后台激活处理。
        ///
        /// 【与 <see cref="DisconnectFromActivationAsync"/> 的分工】那一支是"协议激活"进来的
        ///   （仍然存在：外部直接唤起 <c>nekovia://disconnect</c>，nonce 对不上就不动手），
        ///   进来时进程已经被平台前台化过；本支是<b>后台激活</b>，进程不起窗口、不放开屏图，
        ///   所以<b>不能</b>调 <see cref="ActivateMainWindow"/>，也不能补建外壳 ——
        ///   用户要的是断开，不是看窗口。
        ///
        /// 【deferral 顺序】先 Complete 再判断要不要退出进程：
        ///   反过来的话 <c>Application.Exit()</c> 可能抢在 Complete 之前结束进程，
        ///   平台会把这拍当成"任务被外部终止"记账。
        ///
        /// 【AOT 投影】<c>IBackgroundTaskInstance.TriggerDetails</c> 声明为 <c>object</c>，
        ///   在 Native AOT 下会退化成 <c>WinRT.IInspectable</c>（同 1.0.44 的 AppService 那条，
        ///   CsWinRT#1860）⇒ 先 <c>as</c>、再 <c>As&lt;T&gt;()</c>，两条都留；<c>As&lt;T&gt;()</c>
        ///   这个调用点同时是让 <c>as</c> 成立的锚点（删掉它投影会被修剪）。
        ///
        /// 【nonce 仍然照验】按钮参数还是 <c>nekovia://disconnect?n=&lt;nonce&gt;</c>：
        ///   后台激活不是"外部可触发"的入口，但解析与判据复用的是同一份
        ///   <see cref="SubscriptionProtocol.TryParseAppAction"/>，少一条分支就少一处可能走样的地方。
        /// </summary>
        private static void HandleToastActionBackground(IBackgroundTaskInstance task)
        {
            BackgroundTaskDeferral? deferral = null;
            try { deferral = task.GetDeferral(); }
            catch (Exception ex)
            {
                RollingLog.Warn("toast",
                    $"通知动作：取 deferral 失败（仍处理一次）err={ex.GetType().Name}: {ex.Message}");
            }

            string argument = "";
            try
            {
                object? raw = task.TriggerDetails;
                // ★ 类型在 Windows.UI.Notifications（不在 Windows.ApplicationModel.Background ——
                //   触发器类在那儿，但"触发器明细"挂在通知域；1.0.156 编译期核实）。
                Windows.UI.Notifications.ToastNotificationActionTriggerDetail? detail =
                    raw as Windows.UI.Notifications.ToastNotificationActionTriggerDetail;
                if (detail is null && raw is not null)
                    detail = global::WinRT.CastExtensions.As<Windows.UI.Notifications.ToastNotificationActionTriggerDetail>(raw);
                argument = detail?.Argument ?? "";
                RollingLog.Info("toast",
                    $"通知动作后台激活 rawType={raw?.GetType().FullName ?? "(null)"} argument={argument}");
            }
            catch (Exception ex)
            {
                RollingLog.Error("toast", "通知动作：TriggerDetails 投影失败（按无动作处理）", ex);
                try { deferral?.Complete(); } catch { /* 进程随任务回收 */ }
                return;
            }

            SubscriptionProtocol.AppAction? parsed = SubscriptionProtocol.TryParseAppAction(argument);
            if (parsed is null || !parsed.Value.IsDisconnect)
            {
                // 不是断开动作：本任务只服务这一个按钮。不建窗口、不激活任何 UI。
                RollingLog.Info("toast", "通知动作后台激活：不是断开动作，忽略");
                try { deferral?.Complete(); } catch { /* 进程随任务回收 */ }
                return;
            }

            string nonce = parsed.Value.Nonce;
            _ = RunAsync(nonce);

            async Task RunAsync(string nonce)
            {
                try
                {
                    // 插件宿主不处理这条动作：断开是"系统 VPN profile"级别的事，
                    //   由带 UI 的那个入口做，与定时更新跳过宿主同一条理由。
                    if (UpdateRecovery.IsPluginHost)
                    {
                        RollingLog.Info("toast", "通知动作：本进程是 VPN 插件宿主，跳过");
                        return;
                    }

                    if (!await StatusToast.MatchesNonceAsync(nonce))
                    {
                        RollingLog.Warn("toast", "通知动作：「断开连接」nonce 不匹配，已拒绝（疑似伪造）");
                        return;
                    }

                    var result = await VpnSession.DisconnectAsync();
                    RollingLog.Info("toast", $"通知「断开连接」结果: {result}");
                }
                catch (Exception ex)
                {
                    RollingLog.Error("toast", "通知「断开连接」失败", ex);
                }
                finally
                {
                    try { deferral?.Complete(); }
                    catch (Exception ex)
                    {
                        RollingLog.Warn("toast",
                            $"通知动作：Complete deferral 失败 err={ex.GetType().Name}: {ex.Message}");
                    }
                    // ★ 只为这条动作拉起来的进程断开完就退：不退出等于留一只无窗口进程
                    //   等平台超时回收。带窗口的那个进程这儿会直接返回（Content != null）。
                    ExitIfHeadless("通知「断开连接」（后台激活）");
                }
            }
        }

        /// <summary>
        /// ★【定时自动更新】TimeTrigger 激活的一轮：取 deferral → 跑单轮 → Complete。
        ///
        /// 【30 秒墙钟】UWP 后台任务有执行时限（本项目按 30 s 设计）。这里自带 25 s 取消，
        ///   给 Complete 与收尾留余量；取消一路传到网络读写与写盘前的检查点。
        ///   超时/取消<b>不算失败</b>：下一拍照常来（判据读文件 mtime，不读"第几拍"）。
        ///
        /// 【取消回调】官方要求处理器在平台取消前退出，否则整个进程会被终止 ⇒
        ///   收到 Canceled 立刻取消 token，让单轮尽快返回、deferral 尽快 Complete。
        ///
        /// 【为什么这里不主动 Exit】该进程可能正是"用户刚点开应用"的那个进程，
        ///   此刻窗口还没建起来；一刀切 Exit 会把用户这次启动杀掉。
        ///   任务完成后若应用本来没在跑，平台自己会挂起/回收进程。
        /// </summary>
        private static void HandleScheduledRefresh(IBackgroundTaskInstance task)
        {
            BackgroundTaskDeferral? deferral = null;
            try { deferral = task.GetDeferral(); }
            catch (Exception ex)
            {
                RollingLog.Warn("sub-task",
                    $"取 deferral 失败（仍跑一轮）err={ex.GetType().Name}: {ex.Message}");
            }

            // 25 s 而不是 30 s：留出 Complete 与日志落盘的余量。
            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            try
            {
                task.Canceled += (sender, reason) =>
                {
                    RollingLog.Warn("sub-task", $"定时任务被取消 reason={reason}，立即收尾");
                    cts.Cancel();
                };
            }
            catch (Exception ex)
            {
                RollingLog.Warn("sub-task",
                    $"订阅 Canceled 事件失败 err={ex.GetType().Name}: {ex.Message}");
            }

            _ = RunAsync();

            async Task RunAsync()
            {
                try
                {
                    if (UpdateRecovery.IsPluginHost)
                    {
                        // ★ 跨进程不参与：插件宿主开着就在转发包，不该在这里动配置/热重载。
                        //   这条日志同时是"任务被派到了插件宿主"的取证。
                        RollingLog.Info("sub-task", "本进程是 VPN 插件宿主，定时更新轮次跳过");
                        return;
                    }

                    RollingLog.Info("sub-task",
                        $"定时激活：开始单轮（实例 {task.InstanceId}）");
                    await SubscriptionAutoUpdater.RunOnceAsync(cts.Token);
                }
                catch (OperationCanceledException)
                {
                    RollingLog.Warn("sub-task", "定时更新本轮超时/被取消，留待下一拍");
                }
                catch (Exception ex)
                {
                    // 这一拍失败不影响注册：系统按间隔还会再来。
                    RollingLog.Error("sub-task", "定时更新本轮异常，留待下一拍", ex);
                }
                finally
                {
                    try { deferral?.Complete(); }
                    catch (Exception ex)
                    {
                        RollingLog.Warn("sub-task",
                            $"Complete deferral 失败 err={ex.GetType().Name}: {ex.Message}");
                    }
                    // 不为 cts 调 Dispose：平台可能在 Complete 之后仍派发 Canceled，
                    // Dispose 后再 Cancel 会抛 ObjectDisposedException；它随实例/进程回收。
                }
            }
        }

        /// <summary>
        /// 【AppService 接点 · in-app「Nekovia.Debug」】nekovia-cli 的遥控入口。
        ///
        /// 【协议】请求 ValueSet["cmd"] = 一行命令原文；响应 ValueSet["out"] 结果文本，
        ///   失败 ValueSet["error"]。命令表与文件回路同源，见 <see cref="DebugCommandLoop"/>。
        ///
        /// 【为什么走 in-app 形态】清单里 windows.appService 扩展不带 EntryPoint ⇒
        ///   连接激活的是<b>本前台进程</b>，RequestReceived 跑在 UI 线程上，
        ///   VpnSession / 健康哨兵 / DebugCommandLoop 的状态直接可及。
        ///
        /// 【★ deferral 生命周期】TaskInstance 的 deferral 要撑到<b>连接关闭</b>
        ///   （ServiceClosed）才 Complete —— 平台靠它决定宿主任务的生死，提前完成
        ///   等于把会话掐了。每个请求另有一层 RequestReceived deferral,
        ///   响应发完才 Complete。
        ///
        /// 【★ 串行闸】同一条连接可能并发到达多条请求（文件回路靠"消费即删"天然
        ///   串行，这里没有那层保护）。connect/disconnect 交错执行是灾难，
        ///   所以命令执行统一过 gate 串行化。
        ///
        /// 【线程】命令体内全是 await,不阻塞 UI;logs/delay 这类长命令在
        ///   await 期间 UI 照常响应。
        /// </summary>
        protected override void OnBackgroundActivated(BackgroundActivatedEventArgs args)
        {
            base.OnBackgroundActivated(args);

            // ★【1.0.156】进门先记一行<b>任务名</b>：这是"平台到底有没有把这一拍送来"的唯一取证。
            //   "通知按钮点了没反应"与"送来了但没匹配上任务名"是两种完全不同的故障，
            //   没有这一行只能靠猜（同 1.0.44 在 TriggerDetails 上吃过的亏）。
            RollingLog.Info("sub-task",
                $"后台激活 name={args.TaskInstance?.Task?.Name ?? "(null)"} " +
                $"instance={args.TaskInstance?.InstanceId.ToString() ?? "(null)"}");

            // ★【定时自动更新】必须<b>最先</b>分流：下面的 AppService 分支按 TriggerDetails
            //   类型判定（AOT 下还会退化成 WinRT.IInspectable），而 TimeTrigger 激活没有
            //   AppServiceTriggerDetails —— 落进去只会被当成"不是 AppService"丢掉。
            if (args.TaskInstance?.Task?.Name == BackgroundRefresh.TaskName)
            {
                HandleScheduledRefresh(args.TaskInstance);
                return;
            }

            // ★★【1.0.156】通知按钮的<b>后台</b>激活：同样必须最先分流，理由与上一条相同 ——
            //   它的 TriggerDetails 是 ToastNotificationActionTriggerDetail，落进下面的
            //   AppService 判定只会被投影失败那条吞掉（还会多打一条 Error）。
            if (args.TaskInstance?.Task?.Name == ToastActionTask.TaskName)
            {
                HandleToastActionBackground(args.TaskInstance);
                return;
            }

            // 【1.0.44 修复 · AOT 下 TriggerDetails 的投影退化】
            //   1.0.43 实测（app.log 03:25:52.294 pid=13120）平台<b>确实投递了</b>本回调,
            //   但 trigger=WinRT.IInspectable —— 也就是 <c>TriggerDetails</c> 这个
            //   声明为 <c>object</c> 的属性在 Native AOT 下拿不到投影类型,于是
            //   <c>is not AppServiceTriggerDetails</c> 永远成立,激活被我们自己丢掉,
            //   客户端只等到 AppServiceResponseStatus.Failure。
            //
            //   这是 C#/WinRT 的已知缺陷(microsoft/CsWinRT#1860:同样是 AOT + in-app
            //   AppService + Win32 助手,cswinrt 2.1.16 就能复现,至今 open)。维护者
            //   的分析：AOT 里推不出 <c>object</c> 的真实类型,而 <c>As&lt;T&gt;()</c>
            //   "ensures the type doesn't get trimmed",单纯 <c>as</c>/(T) 会被修剪器
            //   当成可裁的引用。
            //
            //   ★ 1.0.44 实测补充（app.log 03:41:32.421 pid=16468）：
            //     path=as rawType=Windows.ApplicationModel.AppService.AppServiceTriggerDetails
            //   —— 走通的是<b>普通 as</b>。原因就是上面那条：本方法里留着 <c>As&lt;T&gt;()</c>
            //     这个调用点,投影类型被根住了,<c>TriggerDetails</c> 的 getter 这才返回
            //     真投影类型。所以下面的 <c>As&lt;T&gt;()</c> 既是兜底,<b>也是让 as 成立的
            //     锚点</b>：删掉它,as 分支会退回 WinRT.IInspectable、通道再次静默失效。
            //     两个分支都要留,path= 会告诉我们这次是哪条救的场。
            object? rawTrigger = args.TaskInstance?.TriggerDetails;

            AppServiceTriggerDetails? details = rawTrigger as AppServiceTriggerDetails;
            string path = "as";                       // 非 AOT / 上游修好后仍走这条
            if (details is null && rawTrigger is not null)
            {
                try
                {
                    details = global::WinRT.CastExtensions.As<AppServiceTriggerDetails>(rawTrigger);
                    path = "As<T>";
                }
                catch (Exception ex)
                {
                    // 投影也拿不到:那就是真不是 AppService 激活(或上游又变了)。
                    // 静默 return 在 1.0.42 咬过我们一次,这里把异常和原始类型都记下来。
                    RollingLog.Error("appservice",
                        $"TriggerDetails 投影失败 rawType={rawTrigger.GetType().FullName}", ex);
                    return;
                }
            }

            if (args.TaskInstance is not { } task || details is null)
            {
                RollingLog.Info("appservice",
                    $"无 TaskInstance 或 TriggerDetails 为空，忽略本次激活 " +
                    $"rawType={rawTrigger?.GetType().FullName ?? "(null)"} " +
                    $"hasTask={args.TaskInstance is not null}");
                return;
            }

            // caller=<PFN>:谁连进来。复盘误操作时"哪条命令在什么时候被谁下发过",
            //   这一行就是 AppService 通道的答案(文件通道没有这个信息)。
            // rawType 保留一行:AOT 投影退化如果复发,这里第一个看得见。
            RollingLog.Info("appservice",
                $"连接建立 path={path} rawType={rawTrigger?.GetType().FullName} " +
                $"name={details.Name} caller={details.CallerPackageFamilyName} " +
                $"pid={System.Environment.ProcessId}");

            // ★【身份验证 · 复审补充】只接受本机 CLI 包（Nekovia.Cli_*）或主应用自身的连接。
            //   AppService 是系统托管的本地进程间通道（不监听任何网络端口），但连接方由 PFN 声明；
            //   这里按 CallerPackageFamilyName 做来源校验，其它本地包发来的命令一律拒绝并记录。
            string callerPfn = details.CallerPackageFamilyName ?? "";
            bool callerAllowed =
                callerPfn.StartsWith("Nekovia.Cli_", StringComparison.Ordinal) ||
                callerPfn.StartsWith("8B8CC4F4.ClashUWP_", StringComparison.Ordinal);
            if (!callerAllowed)
                RollingLog.Info("appservice", $"拒绝非授权调用方 caller={callerPfn}");

            var connDeferral = task.GetDeferral();
            var gate = new SemaphoreSlim(1, 1);
            var conn = details.AppServiceConnection;

            // 注:lambda 参数不写显式类型 —— CsWinRT 投影把 TypedEventHandler 的
            //   sender 投成了强类型 AppServiceConnection,写 object? 反而编不过。
            conn.RequestReceived += async (sender, e) =>
            {
                var reqDeferral = e.GetDeferral();
                try
                {
                    if (!callerAllowed)
                    {
                        await e.Request.SendResponseAsync(new ValueSet
                        {
                            ["error"] = "forbidden: caller not allowed",
                        });
                        return;
                    }

                    // 反射核实的真实形状:输入 ValueSet 在 e.Request.Message 上,
                    // 不在 e.Message(args 只有 Request / GetDeferral)。
                    // ★ ValueSet 的值声明成 object,同 TriggerDetails 一样是 AOT 投影退化
                    //   的高危点(CsWinRT#1860 只说了 TriggerDetails,值这条没人验过)。
                    //   一旦退化成 WinRT.IInspectable,"cmd" 会读成空串,表现为"命令没反应"
                    //   这种最难查的假象 —— 所以这里留一条类型日志,不要静默兜空。
                    string raw = "";
                    if (e.Request.Message.TryGetValue("cmd", out object? v))
                    {
                        raw = v as string ?? "";
                        if (v is not null and not string)
                            RollingLog.Info("appservice",
                                $"cmd 值不是 string rawType={v.GetType().FullName}");
                    }

                    string result;
                    await gate.WaitAsync();
                    try { result = await DebugCommandLoop.ExecuteAsync(raw); }
                    finally { gate.Release(); }

                    await e.Request.SendResponseAsync(new ValueSet { ["out"] = result });
                }
                catch (Exception ex)
                {
                    RollingLog.Error("appservice", "request", ex);
                    try
                    {
                        await e.Request.SendResponseAsync(new ValueSet
                        {
                            ["error"] = $"{ex.GetType().Name}: {ex.Message}",
                        });
                    }
                    catch { /* 连接已断:客户端超时自己会退出 */ }
                }
                finally { reqDeferral.Complete(); }
            };

            conn.ServiceClosed += (sender, e) =>
            {
                RollingLog.Info("appservice", $"连接关闭 status={e.Status}");
                connDeferral.Complete();
            };
        }

        /// <summary>
        /// ★【1.0.57】订阅 <c>CoreApplicationView.Activated</c>（协议激活的真正入口）。
        /// 【★ 为什么 OnLaunched 与 OnActivated 两条都要接】1.0.53~1.0.57 实测五轮才钉死：
        ///   · 只写 <c>OnActivated</c> override ⇒ 协议冷启动时它<b>会</b>被调（1.0.56 日志实证：
        ///     "激活 kind=Protocol argsType=WinRT.IInspectable"），但 Reactor 的窗口
        ///     <b>只在 OnLaunched 里建</b> —— 协议冷启动不走 OnLaunched ⇒ <b>UI 白屏</b>
        ///     （1.0.57 实测 Pane 为空，URL 解析成功了却没地方显示）；
        ///   · 在 Main 里订阅 <c>CoreApplication.GetCurrentView().Activated</c>
        ///     ⇒ <c>COMException: 找不到元素</c>（view 未建，Main 比 view 早）。
        ///   ⇒ 订阅放 <c>OnLaunched</c>（view 已就位）；协议冷启动的白屏由
        ///     <see cref="HandleActivation"/> 里补调 <c>base.OnLaunched(null!)</c> 解决
        ///     （反编译确认 Reactor 的 OnLaunched <b>完全不读 args</b>，传 null 安全）。
        /// 【Once 模式】OnLaunched 可能被调多次（多视图），重复订阅会让同一协议触发多次。
        /// </summary>
        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            // ★【1.0.143】OnLaunched 以前在正常路径上完全不落字 —— 复盘"哪一个进程的窗口
            //   被谁填满了"只剩协议/foreground 那几条旁证。这里记一行入口形状：
            //   kind/prelaunch/外壳是否已建，三种情况（首建、重复 Launch、空宿主被前台化）一眼可分。
            //   ★ 判空走一个显式的可空别名而不是就地 args is null / args?.：
            //     本方法有两个调用点（XAML 框架与本类的 OnLaunched(null!)），
            //     所以参数运行时<b>可能</b>是 null；而就地判空会让编译器把 args 的
            //     可空状态并回"可能为 null"，下一行 base.OnLaunched(args) 就报 CS8604。
            //     别名只承担日志，args 保持声明时的状态（1.0.143 编译实测）。
            LaunchActivatedEventArgs? logArgs = args;
            RollingLog.Info("launch",
                logArgs is null
                    ? $"OnLaunched args=null（补建外壳调用） " +
                      $"content={(Windows.UI.Xaml.Window.Current?.Content != null ? "有" : "空")} pid={Environment.ProcessId}"
                    : $"OnLaunched kind={logArgs.Kind} prelaunch={logArgs.PrelaunchActivated} " +
                      $"content={(Windows.UI.Xaml.Window.Current?.Content != null ? "有" : "空")} pid={Environment.ProcessId}");

            // ★★【1.0.72 修复 · 重复 Launch 不许再建一套 Reactor 外壳】
            //   ReactorApplication.OnLaunched 每次都会 <c>new ReactorHost(CreateRootComponent())</c>，
            //   而 <c>Window.Current.Content ??= host.Root</c> 只在空窗口时生效 ——
            //   也就是说第二次 Launch（用户再次点应用图标、系统重放启动激活等）会
            //   <b>新建并渲染一个永远不会上屏的 MainComponent</b>：它的 UseEffect 照跑，
            //   于是多出一条 3 秒轮询（重复的 KernelView / VPN 状态 / 回填判定），
            //   并且这个组件实例不会被卸载（清理函数永远不执行）。
            //   本机 1.0.64 日志实证：同一次激活后 profile-sub-sync 在同一毫秒出现两份、
            //   随后启动对账的 Add 各刷一遍；再叠加下面 Adopt 的旧逻辑就出现"每 3 秒
            //   回填一次"的放大效应。
            //   ⇒ 外壳已经建好时，只补做"激活事件订阅"，不调 base。
            if (Windows.UI.Xaml.Window.Current?.Content != null)
            {
                RollingLog.Info("launch", "已有窗口内容树，跳过重复的 Reactor 外壳构建");
                EnsureActivationSubscribed();
                return;
            }

            base.OnLaunched(args);
            EnsureActivationSubscribed();
        }

        /// <summary>
        /// 订阅 <c>CoreApplicationView.Activated</c>（协议激活的真正入口）。
        /// 必须在窗口/视图就位后调用（见 <see cref="OnLaunched"/> 的说明）；
        /// Once 模式，重复调用无副作用。
        /// </summary>
        private void EnsureActivationSubscribed()
        {
            if (_activationSubscribed) return;
            _activationSubscribed = true;

            try
            {
                Windows.ApplicationModel.Core.CoreApplication.GetCurrentView().Activated += (s, e) =>
                {
                    RollingLog.Info("protocol", $"CoreApplicationView.Activated kind={e.Kind}");
                    HandleActivation(e);
                };
                RollingLog.Info("protocol", "已订阅 CoreApplicationView.Activated");
            }
            catch (Exception ex)
            {
                // 订阅失败不影响启动；真需要协议导入时用户再点一次链接即可。
                RollingLog.Warn("protocol", $"订阅 Activated 失败: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static bool _activationSubscribed;

        /// <summary>
        /// ★【1.0.53】协议激活 —— 浏览器"一键导入 Clash 订阅"的落点。
        ///
        /// 【★ 调用路径（1.0.53~1.0.54 定稿 → 1.0.123 装机订正）】
        ///   ① <c>CoreApplicationView.Activated</c>（<see cref="OnLaunched"/> 里订阅）；
        ///   ② 本 <c>OnActivated</c> override（Reactor 分发的那条）。
        ///   ★★【1.0.123 实物】"只有 ① 会触发、② 是万一将来补上分发的兜底"这句是错的：
        ///     <b>冷启动</b>只有 ②（① 要到 OnLaunched 里才装上，而补建 OnLaunched 正是 ② 触发的）；
        ///     <b>热激活</b>（前台进程已活着）② 与 ① <b>两条都触发</b> ⇒ 同一次激活被喂两遍，
        ///     日志里逐字可见两行 <c>session 用户发起断开</c>。取证链见 Docs/63 §七 第 5 条。
        ///     两遍都是<b>真执行</b>（断开幂等才让后果看起来良性；若是"拉取并启用"那一支，
        ///     就是同一订阅连发两次请求）。★【1.0.124】收口在 <see cref="HandleActivation"/>
        ///     开头的 <see cref="IsSecondDelivery"/>：同一条 URI 在 2 s 内第二次到达就跳过，
        ///     两条分发都保留当投递保险（少一条就回到"通知点了没反应"那一类无声失效）。
        ///     装机判据：一次点击 = 一行 <c>通知激活动作</c> + 一行 <c>第二次到达，跳过</c>。
        ///   两条都汇到 <see cref="HandleActivation"/>，逻辑只有一份。
        ///
        /// 【触发形态】清单里注册了两条协议（见 Package.appxmanifest 的 Extensions）：
        ///   · <c>nekovia://subscribe?url=&lt;订阅链接&gt;</c>（自己的）
        ///   · <c>clash://install-config?url=&lt;订阅链接&gt;</c>（Clash 系通用，
        ///     <b>机场面板那个"一键导入"按钮点的就是它</b>）
        /// 用户在浏览器/聊天窗口点这种链接 ⇒ Windows 按 PFN 弹选择器 ⇒ 选 Nekovia
        /// ⇒ 本方法被调用，进程里 Reactor 那套（MainComponent / UseState）已经就位。
        ///
        /// 【★★ 为什么只"填到输入框"，不自动拉取】
        ///   协议是<b>外部可触发</b>的：任何网页里一个链接都能把本进程唤起，
        ///   而拉取会往那个 URL 发请求（可能带 token，可能被记日志）。
        ///   自动拉 = 用户没确认就把订阅地址发出去，这超出"一键导入"的授权范围。
        ///   ⇒ 这里只做三件安全的事：解析 → 记日志 → 把 URL 填进 UI 的输入框。
        ///     <b>必须用户亲手点「拉取并启用」才真正发请求</b>。
        ///
        ///
        /// ★【1.0.122 订正 → ★★★【2026-10-31 第四次核实：这段的<b>归因那半句作废</b>】】
        ///   原文写"状态通知由插件宿主引发，落在 <c>…!VpnHost</c> 那个无头入口上"—— 那是<b>推断</b>，
        ///   且被时间线证伪：<c>Id="VpnHost"</c> 这个入口 1.0.106（提交 <c>8ae2ffb</c>）才出现，
        ///   而症状注释 1.0.81 就写了 ⇒ 老症状不可能落在一个当时不存在的入口上。
        ///   另外 <c>plugin.log</c> 里有实物 <c>toast 启动：… 发送器=…!App</c>（1.0.123-B 显式绑定），
        ///   所以"归属=无头入口"连前提都不成立。<b>落点未定</b>，取证链与撤账逐字在 Docs/63 §1.1/§1.2c。
        ///   【仍然有效的那半句】通知的正文与按钮现在都写 <c>activationType='protocol'</c>，
        ///   点击以 <c>nekovia://open</c> / <c>nekovia://disconnect?n=…</c> 的<b>协议激活</b>回来，
        ///   而协议激活是本品被装机证明会触发的分发（<c>CoreApplicationView.Activated</c> 与
        ///   本 override 两条，热激活时各喂一遍）⇒ 处理逻辑放在 <see cref="HandleActivation"/> 一份，
        ///   不留第二份。<b>这个改法实测有效，与根因未定是两回事。</b>
        /// </summary>
        protected override void OnActivated(IActivatedEventArgs args)
        {
            // ② 这条在冷启动是唯一会被触发的分发，热启动时与 ① 各喂一遍；
            // 去重不在这里做（那样 ① 那条路就绕过了闸），统一收在 HandleActivation 开头。
            HandleActivation(args);
        }

        /// <summary>
        /// 激活事件的实际处理。★ <see cref="OnActivated"/> 与 <c>CoreApplication.Activated</c>
        /// 两条路都汇到这里，保证逻辑只有一份；★ 热激活时两条各进来一次，
        /// 同一次激活的第二遍由 <see cref="IsSecondDelivery"/> 在这一处收掉。
        /// ★【1.0.141 · Docs/84】处理协议激活、<c>VpnForeground</c> 和 <c>ToastNotification</c>；
        ///   补外壳那一段提到了 kind 判断<b>之前</b> ⇒ 其余 kind 现在只等于"动作不认识"，
        ///   不再等于"给你一只空窗口"。本项目不声明文件/分享扩展。
        /// ★【2026-10-31 现读 + 同日第五次核实，两条各记一半，别只看一条】
        ///   (1) <c>Launch</c> 激活<b>不经过这里</b>（它由 XAML 框架派发成 <see cref="OnLaunched"/>，
        ///       而 <c>OnLaunched</c> 自己就建外壳）—— 实物：pid 7516 在 22:43:10 那遍
        ///       <c>装配完成→已订阅</c> 且零 <c>激活 kind=</c>，是一次真 Launch 把无头宿主的 view 填满了。
        ///   (2) ★ 但<b>不能</b>据此把"窗口是空的"整笔归给 <c>Main</c> 而放掉下面这句
        ///       <c>Kind != Protocol</c> 的早退：<b>"前台化某个入口 = 派发 Launch"这一步从未采到</b>，
        ///       而"全日志 <c>非协议激活，忽略</c> 零次出现"也<b>不是</b>反证 ——
        ///       那只 view 在 22:43:10 之前连自订 hook 都没装（闸是进程级 static），
        ///       根本没有执行者，"零次"读不出"没有投递"还是"有投递但没执行者"。
        ///       ⇒ 本函数是<b>对症候选之一</b>：任何前台激活落进 <c>Content == null</c> 的 view，
        ///         现状是只留一行"忽略"就 return，不建外壳（官方 <c>OnActivated</c> 样板是自己建）。
        ///       细则与撤账逐字在 Docs/63 §1.2c 第 5 条（含第五次核实那段）、§六 第 1c/1d 行。
        ///       ★【1.0.141 · Docs/84】<b>本批已改行为</b>：候选（丙）落地 —— 补外壳提到 kind 判断之前，
        ///         另补接 <c>ToastNotification</c> 一支（候选（乙）"按 view 订阅"仍未做）。
        /// </summary>
        private void HandleActivation(object args)
        {
            // ★ 先无条件记一行<b>真实类型</b>：1.0.56 实测时这里是
            //   "激活 kind=Protocol argsType=WinRT.IInspectable" ——
            //   args 的运行时类型退化成了 IInspectable（AOT 下声明为 object 的属性的老毛病，
            //   与 1.0.44 修 AppService.TriggerDetails 时同一个坑，Docs/09 §13.4），
            //   但 Kind 仍然是 Protocol ⇒ 事件是对的，只是投影断了。
            RollingLog.Info("protocol",
                $"激活 kind={(args is IActivatedEventArgs a ? a.Kind.ToString() : args.GetType().Name)} " +
                $"argsType={args.GetType().FullName}");

            if (args is not IActivatedEventArgs activated)
            {
                RollingLog.Info("protocol", "激活参数不是 IActivatedEventArgs，忽略");
                return;
            }

            // ★【1.0.138 · Docs/76 §三.10】插件侧 ActivateForeground 拉起来的这一支。
            //   它<b>不是</b>协议激活（Kind = VpnForeground，与 protocol 的 URI 参数无关），
            //   必须先分流，否则会被下面那句"非协议激活，忽略"整条吞掉 ——
            //   而插件那一侧是同步等在 Complete 上的，吞掉它等于让那次连接失败
            //   一直悬挂到平台约 10 分钟后取消。
            if (activated.Kind == ActivationKind.VpnForeground)
            {
                HandleForegroundActivation(activated);
                return;
            }

            // ★★【通知「断开连接」只断开、不建窗口】
            //   桌面端协议激活会把这个进程拉起来，而 Reactor 的窗口只在 OnLaunched 里建。
            //   旧顺序是"先补建外壳，再解析协议" ⇒ 冷启动点通知按钮也先弹一只主窗口。
            //   这里在补建之前先静默看一眼 URI：确认是断开动作就跳过整个外壳，
            //   由下面的 HandleAppAction 只做断开（冷启动时断开完还会主动退出）。
            //   只对 Protocol 做这一步；其它 kind 的补建行为一律不变。
            //   ★★【1.0.156】这一支现在<b>只服务外部直接唤起</b> <c>nekovia://disconnect</c>
            //     （nonce 对不上就不动手）。通知上那个按钮已改成后台激活、不进这里 ——
            //     "跳过建窗口"治不了协议激活本身带来的那次前台化（开屏图/窗口前置），
            //     装机实测仍在闪，见 StatusToast.StatusXml 的注释。
            bool disconnectOnly = false;
            if (activated.Kind == ActivationKind.Protocol)
            {
                var early = SubscriptionProtocol.TryParseAppAction(TryReadProtocolUri(activated));
                disconnectOnly = early != null && early.Value.IsDisconnect;
            }

            // ★★★【1.0.141 · Docs/84】补建外壳**提到 kind 判断之前** —— 官方 OnActivated 样板就是这么写的
            //   （"如果 rootFrame 的 Content 为空…Navigate；Window.Current.Activate()"，
            //   见 Docs/63 §1.2b 第 3 条那句"非启动激活要自己补外壳"）。
            //   【治的是什么】任何**前台激活**落进一只 `Window.Current.Content == null` 的 view 时，
            //   旧形状是"记一行 `非协议激活，忽略` 就 return" ⇒ 平台已经把窗口前台化了，
            //   用户看到的就是那只**有 frame、无内容树**的空窗口。
            //   【为什么会存在这种 view】`Main` 是这个包两个 `<Application>` 入口共用的唯一 exe 入口，
            //   它无条件跑到 `Windows.UI.Xaml.Application.Start(_ => new App())` ⇒ vpnClient 任务宿主
            //   进程**出生就带一只空帧**（实物：pid 7516 `22:33:56.770 app 启动` 之后 9 分钟里
            //   没有任何 `OnLaunched` 形状的行）。逐字取证与撤账在 Docs/63 §1.2c 第 4/5 条、§六 1c/1d。
            //   ★ 只在外壳还没建时补（`Content == null`）—— 已经活着时再调会把当前内容树替换掉。
            //   ★ VpnForeground 仍在前面：那一支插件侧是同步等在 Complete 上的，不能被这段抢走。
            try
            {
                if (!disconnectOnly && Windows.UI.Xaml.Window.Current?.Content == null)
                {
                    // 消息原文保持 1.0.57 起那一句（装机的判据行是机器契约），只在后面补 kind
                    //   —— 这样"哪一类激活触发了补建"这一格第一次变得可读。
                    RollingLog.Info("protocol",
                        $"外壳未建，补调 OnLaunched(null) 创建 UI kind={activated.Kind}");
                    OnLaunched(null!);
                }
            }
            catch (Exception ex)
            {
                RollingLog.Warn("protocol", $"补建外壳失败: {ex.GetType().Name}: {ex.Message}");
            }

            // ★★【1.0.141 · Docs/84】`ActivationKind.ToastNotification` 这一支以前是**空接**的。
            //   【官方口径】"当用户单击您的通知……`OnActivated` 方法将被调用，并传入一个
            //   `ToastNotificationActivatedEventArgs` 对象" —— 我们既接了 override 又自订了 hook，
            //   但下面那句 `Kind != Protocol` 把它整条吞掉。
            //   【本包里现在就有活样本】`StatusToast.GuideXml()` 写的是裸 `<toast>`，
            //   既没 `launch` 也没 `activationType` ⇒ 按默认就是 `foreground`
            //   ⇒ 引导那条通知的正文点击回来时 Kind=ToastNotification，正是这一支。
            //   ★ 这一支<b>故意留着</b>当本改动的可测路径（改成 protocol 就没现成的样本了）。
            //   ★【装机后订正】那条通知是<see cref="StatusToast"/> 的<b>会话内</b>补发逻辑发的
            //     （`ClashVpnPlugin.cs:1275` → `StatusToast.Start` → 划掉后发引导），
            //     所以"点一次就能验"要一次<b>活会话</b> ⇒ 碰隧道 ⇒ 动手前要用户点头，<b>不是零网络</b>。
            if (activated.Kind == ActivationKind.ToastNotification)
            {
                HandleToastActivation(activated);
                return;
            }

            if (activated.Kind != ActivationKind.Protocol)
            {
                // ★ 走到这里外壳已经在上面补过了 ⇒ 这一行现在只代表"动作不认识"，
                //   <b>不再</b>等于"给你一只空窗口"。（旧日志里这行零次出现，见 §1.2c 第 5 条②）
                RollingLog.Info("protocol", "非协议激活，忽略");
                return;
            }

            // ★★【1.0.57】协议<b>冷启动</b>时 OnLaunched 不会被调用，而 Reactor 的窗口
            //   只在 OnLaunched 里建 ⇒ UI 白屏（1.0.57 实测：URL 解析成功了，
            //   但 Window 内容树是空的，用户根本看不到输入框）。
            //   ⇒ 补建那一段 1.0.141 起<b>提到了 kind 判断之前</b>（对本支的效果完全等价：
            //     协议激活照样会在解析之前拿到外壳），逐字理由见上面那段注释。
            //   【反编译】ReactorApplication.OnLaunched <b>完全不读 args</b>
            //     （它只做 BootstrapWinUi2 + 建 ReactorHost + Window.Current.Activate），
            //     所以传 null! 是安全的。

            // ★★ AOT 下 args 投影成 WinRT.IInspectable（上面那行实测），
            //   与 1.0.44 修 AppService.TriggerDetails 时<b>完全同一个坑</b>
            //   （CsWinRT#1860：AOT 里推不出 object 的真实类型）。
            //   【★ 写法照抄 1.0.44 那次救活通道的两段式】
            //     ① 先 <c>as</c>（非 AOT / 投影完好时走这条）；
            //     ② as 不到再 <c>global::WinRT.CastExtensions.As&lt;T&gt;()</c>（AOT 兜底）。
            //   【★★ 为什么两段都要留】1.0.44 实测发现：<c>As&lt;T&gt;()</c> 这个调用点
            //     <b>本身就是让 as 成立的锚点</b> —— 它"ensures the type doesn't get trimmed"，
            //     单纯 as/(T) 会被修剪器当成可裁的引用。删掉兜底那段，
            //     as 分支会退回 WinRT.IInspectable、协议导入再次静默失效。
            //     所以下面记一行 path= 告诉我们这次是哪条救的场。
            Windows.ApplicationModel.Activation.ProtocolActivatedEventArgs? protocol =
                activated as Windows.ApplicationModel.Activation.ProtocolActivatedEventArgs;
            string path = "as";
            if (protocol is null)
            {
                try
                {
                    protocol = global::WinRT.CastExtensions.As<
                        Windows.ApplicationModel.Activation.ProtocolActivatedEventArgs>(activated);
                    path = "As<T>";
                }
                catch (Exception ex)
                {
                    RollingLog.Warn("protocol", $"投影 ProtocolActivatedEventArgs 失败: {ex.GetType().Name}: {ex.Message}");
                    return;
                }
            }

            if (protocol is null)
            {
                RollingLog.Warn("protocol", "投影 ProtocolActivatedEventArgs 得到 null");
                return;
            }
            RollingLog.Info("protocol", $"投影成功 path={path}");

            string raw = protocol.Uri?.AbsoluteUri ?? "";
            RollingLog.Info("protocol", $"收到激活 uri={raw}");

            // ★【1.0.124】同一次激活会被喂两遍 —— 1.0.123 装机一手（Docs/63 §七 第 5 条）：
            //   热激活时 <see cref="OnActivated"/> 与自订的 <c>CoreApplicationView.Activated</c>
            //   各进来一次，一次点击落下两行 <c>session 用户发起断开</c>、一遍 <c>断开=Ok</c>
            //   加一遍 <c>断开=NoConnection</c>。后果实测良性（断开幂等），但"有网络后果的动作
            //   被执行两遍"不该留着 ⇒ 按 URI 收口成一次。
            //   窗口取 2 s 而不是"只认同一对象"：两条入口递来的 args 是两个不同的投影实例，
            //   比引用相等结构上永远不成立；而真连着点两下间隔得开 2 s，被吞掉的那次动作本来也幂等。
            //   跳过照旧记一行 —— 装机数"用户动了几次"要按去重后的行数看（见 Docs/63 §六 第 4/5 行）。
            if (IsSecondDelivery(raw))
            {
                RollingLog.Info("protocol", "同一次激活的第二次到达，跳过");
                return;
            }

            // ★★【1.0.122】通知点击回来的也是协议激活，但它<b>不是</b>订阅导入。
            //   必须在 TryParse 之前分流：TryParse 看见 nekovia:// 这种它不认识的
            //   scheme 会回"不认识的协议"，于是整条点击被记成一次解析失败、窗口也不动。
            var act = SubscriptionProtocol.TryParseAppAction(raw);
            if (act != null)
            {
                HandleAppAction(act.Value);
                return;
            }

            SubscriptionProtocol.Result r = SubscriptionProtocol.TryParse(raw);
            if (!r.Ok)
            {
                RollingLog.Warn("protocol", $"解析失败: {r.Error}");
                return;
            }

            RollingLog.Info("protocol", $"解析出订阅 url={r.Url}（等用户确认后拉取）");
            // ★ 进程级暂存：UI 挂载后取走。用 Volatile 写，UI 侧用 Volatile 读 ——
            //   协议激活可能跑在与组件渲染不同的时机（甚至首次渲染之前）。
            System.Threading.Volatile.Write(ref PendingSubscriptionUrl, r.Url);
        }

        /// <summary>
        /// ★【1.0.138 · Docs/76 §三.10】插件侧 <c>VpnChannel.ActivateForeground</c> 的落点。
        ///
        /// 【为什么必须回执】插件那一侧的调用是同步的：它要等这里的
        ///   <c>ActivationOperation.Complete(result)</c> 才返回。不回执 ⇒ 插件线程一直挂着
        ///   （条文：前台期间 Connect 超时暂停、约 10 分钟后取消）⇒ 所以<b>拿到 args 之后
        ///   无论成败都尽量 Complete 一次</b>。
        /// 【键名同源】SharedContext 的键与回执的键都在 <see cref="ForegroundActivation"/>，
        ///   插件侧写的就是这一份，不在这里再抄一遍字面量。
        /// 【AOT】与 1.0.44 / 1.0.56 那两个坑同形：声明为 object 的属性在 AOT 下退化成
        ///   WinRT.IInspectable ⇒ 照抄"先 as、再 As&lt;T&gt;()"的两段式；
        ///   As 那一段本身就是让 as 成立、不被修剪的锚点（删掉它 as 会退回 IInspectable）。
        /// </summary>
        private void HandleForegroundActivation(IActivatedEventArgs activated)
        {
            // 冷启动不走 OnLaunched（Reactor 只在 OnLaunched 里建窗口）⇒ 与协议冷启动
            // 同一个白屏形状。ActivateMainWindow 已经带"窗口为空就补建外壳"那一段。
            ActivateMainWindow();

            Windows.Networking.Vpn.VpnForegroundActivatedEventArgs? fg =
                activated as Windows.Networking.Vpn.VpnForegroundActivatedEventArgs;
            string path = "as";
            if (fg is null)
            {
                try
                {
                    fg = global::WinRT.CastExtensions.As<
                        Windows.Networking.Vpn.VpnForegroundActivatedEventArgs>(activated);
                    path = "As<T>";
                }
                catch (Exception ex)
                {
                    // 到这一支就<b>没有</b>回执可交了：插件侧只能等平台约 10 分钟后取消。
                    // 所以这里不是"忽略"，必须 Warn —— 这是唯一可查的线索。
                    RollingLog.Warn("foreground",
                        "投影 VpnForegroundActivatedEventArgs 失败（插件侧将等到超时）: " +
                        $"{ex.GetType().Name}: {ex.Message}");
                    return;
                }
            }
            if (fg is null)
            {
                RollingLog.Warn("foreground", "投影 VpnForegroundActivatedEventArgs 得到 null（插件侧将等到超时）");
                return;
            }

            string stage = "", reason = "";
            try
            {
                ValueSet? ctx = fg.SharedContext;
                if (ctx is not null)
                {
                    stage = ctx.TryGetValue(ForegroundActivation.ContextStage, out object? v)
                        ? v as string ?? "" : "";
                    reason = ctx.TryGetValue(ForegroundActivation.ContextReason, out object? r)
                        ? r as string ?? "" : "";
                }
            }
            catch (Exception ex)
            {
                RollingLog.Warn("foreground", $"读 SharedContext 失败: {ex.GetType().Name}: {ex.Message}");
            }

            RollingLog.Info("foreground",
                $"VpnForeground 激活 path={path} profile=\"{fg.ProfileName}\" " +
                $"stage={stage} reason={reason} appPid={Environment.ProcessId}");

            // 回执 = 插件侧 ActivateForeground 的返回值。本仓不用它传凭据，
            // 只回一个"人已经被叫出来了"，让插件那一边记一行确定的结论而不是等到超时。
            try
            {
                fg.ActivationOperation.Complete(new ValueSet
                {
                    [ForegroundActivation.ReplyAck] = ForegroundActivation.AckOk,
                });
                RollingLog.Info("foreground", "已回执 ack=1");
            }
            catch (Exception ex)
            {
                RollingLog.Warn("foreground",
                    $"回执 Complete 抛 {ex.GetType().Name}: {ex.Message}（插件侧将等到超时）");
            }
        }

        /// <summary>
        /// ★★【1.0.141 · Docs/84】<c>ActivationKind.ToastNotification</c> 的落点 —— 官方口径：
        ///   "当用户单击您的通知时，系统会调用 <c>OnActivated</c> 方法，并传入一个
        ///   <c>ToastNotificationActivatedEventArgs</c> 对象"。
        ///
        /// 【这一支为什么是空接的】它<b>本来有</b>：<c>1.0.81</c>（提交 <c>806e715</c>）在
        ///   <c>OnActivated</c> 开头写过 <c>args is ToastNotificationActivatedEventArgs</c> 一支，
        ///   识别 <c>action=viewMainWindow</c> / <c>action=disconnect</c>；<c>1.0.122</c>
        ///   （提交 <c>6743f7c</c>）把通知改走协议激活时<b>整段删掉了</b>，此后这条 kind 就撞上
        ///   <c>Kind != Protocol</c> 那句"非协议激活，忽略"。
        ///   ⇒ 本包里现在就还有活样本会走到这里：<see cref="StatusToast"/> 的
        ///   <c>GuideXml()</c> 是裸 <c>&lt;toast&gt;</c>（既没 <c>launch</c> 也没 <c>activationType</c>
        ///   ⇒ 按 schema 默认走 foreground），正文点击回来的 Kind 就是 ToastNotification。
        ///   ★ 那条通知<b>故意不改</b>成 protocol —— 留着当本次改动的可测样本。
        ///     【★★ 装机后订正，别再当成零网络】它是 <see cref="StatusToast"/> 在<b>活会话里</b>
        ///     才发得出的（`ClashVpnPlugin.cs:1275` → `StatusToast.Start`，用户划掉状态通知后发引导）
        ///     ⇒ 点它验这一支需要一次真会话 = 碰整机网络 ⇒ 要用户明确点头。
        ///
        /// 【本支只做一件事：把人带回前台】正文点击的全部意义就是"唤起前台 UI"，
        ///   外壳已由 <see cref="HandleActivation"/> 在 kind 判断之前补过，这里再 <see cref="ActivateMainWindow"/>
        ///   覆盖"窗口已经活着"那一格。<b>不执行任何有网络后果的动作。</b>
        /// 【★★ 旧通知的断开按钮一律拒绝】<c>1.0.81~1.0.121</c> 那批通知还留在通知中心里时，
        ///   它们的按钮是 <c>activationType='foreground' arguments='action=disconnect'</c> ——
        ///   这条路<b>没有 nonce</b>，而 nonce 闸门（<see cref="DisconnectFromActivationAsync"/>）
        ///   的默认是"不放行"。旧串只能被记一行 Warn，不能因为"它来自我们自己"就绕过闸门。
        /// 【AOT】与 1.0.44 / 1.0.56 / 1.0.138 同形：先 <c>as</c>、再 <c>As&lt;T&gt;()</c> 兜底，
        ///   兜底那个调用点本身就是让 <c>as</c> 不被修剪的锚点 ⇒ 两段都要留，并记 <c>path=</c>。
        ///   ★ 与旧代码的实质区别：1.0.81 那支只写 <c>is</c>，AOT 下 <c>args</c> 退化成
        ///   <c>WinRT.IInspectable</c> 时<b>整支静默失效</b> —— 这正好是 §六 1b 那一行从未出现过的
        ///   一个候选解释，本轮把它接上，判据行留在那里等实物。
        /// </summary>
        private void HandleToastActivation(IActivatedEventArgs activated)
        {
            Windows.ApplicationModel.Activation.ToastNotificationActivatedEventArgs? toast =
                activated as Windows.ApplicationModel.Activation.ToastNotificationActivatedEventArgs;
            string path = "as";
            if (toast is null)
            {
                try
                {
                    toast = global::WinRT.CastExtensions.As<
                        Windows.ApplicationModel.Activation.ToastNotificationActivatedEventArgs>(activated);
                    path = "As<T>";
                }
                catch (Exception ex)
                {
                    // 投影断了也要带回前台：这条分发递来的一定是一次"用户点了通知"，
                    //   而外壳已经在 kind 判断之前补过 ⇒ 这里只剩"没有参数可读"，动作照做。
                    RollingLog.Warn("toast",
                        $"投影 ToastNotificationActivatedEventArgs 失败（只带回前台）: {ex.GetType().Name}: {ex.Message}");
                    ActivateMainWindow();
                    return;
                }
            }
            if (toast is null)
            {
                RollingLog.Warn("toast", "投影 ToastNotificationActivatedEventArgs 得到 null（只带回前台）");
                ActivateMainWindow();
                return;
            }

            // 属性名是单数 Argument（UWP 的 ToastNotificationActivatedEventArgs），别写成 arguments。
            string argument = toast.Argument ?? "";
            RollingLog.Info("toast", $"Toast 激活 path={path} argument={argument}");

            // 与协议那条同一个闸：热激活时 OnActivated override 与自订 hook 各喂一遍。
            //   加 "toast:" 前缀避免和 URI 撞键（正文点击的 argument 常是空串）。
            if (IsSecondDelivery("toast:" + argument))
            {
                RollingLog.Info("toast", "同一次激活的第二次到达，跳过");
                return;
            }

            ActivateMainWindow();

            if (argument.Contains("action=disconnect", StringComparison.Ordinal))
            {
                RollingLog.Warn("toast",
                    "旧版通知按钮 action=disconnect 落在 foreground 这条路：无 nonce，拒绝执行断开");
                return;
            }
        }

        /// <summary>
        /// 同一次协议激活的第二次到达（两条入口各喂一遍，判据见 <see cref="HandleActivation"/>）。
        /// 只在"同一个 URI 且 2 秒内"时算重复；两条入口都在主线程派发，不需要再加锁。
        /// </summary>
        private static bool IsSecondDelivery(string uri)
        {
            long now = Environment.TickCount64;
            bool duplicate = uri == _lastActivationUri && now - _lastActivationTick < ActivationDedupeMs;
            _lastActivationUri = uri;
            _lastActivationTick = now;
            return duplicate;
        }

        private static string _lastActivationUri = "";
        private static long _lastActivationTick;
        private const long ActivationDedupeMs = 2000;

        /// <summary>
        /// 最近一次协议激活带入的订阅 URL（空串 = 没有待处理的）。
        /// 由 <see cref="HandleActivation"/> 写、由 MainComponent 的挂载 effect 读并清空。
        /// </summary>
        internal static string PendingSubscriptionUrl = "";

        // ★【1.0.141 · 状态通道】轮询的自适应依据。这两个值只在 UI 进程有意义，
        //   由生命周期事件与 MainComponent 的窗口可见性事件维护；后台任务不读它们。
        internal static volatile bool IsSuspended;
        internal static volatile bool IsWindowVisible = true;

        private static readonly object ResumeLock = new object();
        private static bool _resumePending;
        private static System.Threading.Tasks.TaskCompletionSource<bool>? _resumeTcs;

        /// <summary>
        /// 取"下一次恢复"的等待。已被唤醒且尚未消费时立刻返回已完成任务 ——
        /// 与 <see cref="SubscriptionAutoUpdater.Kick"/> 同一套合并语义。
        /// </summary>
        internal static System.Threading.Tasks.Task ArmResumeWait()
        {
            lock (ResumeLock)
            {
                if (_resumePending)
                {
                    _resumePending = false;
                    return System.Threading.Tasks.Task.CompletedTask;
                }
                if (_resumeTcs == null || _resumeTcs.Task.IsCompleted)
                    _resumeTcs = new System.Threading.Tasks.TaskCompletionSource<bool>();
                return _resumeTcs.Task;
            }
        }

        private static void SignalResume()
        {
            System.Threading.Tasks.TaskCompletionSource<bool>? tcs;
            lock (ResumeLock)
            {
                _resumePending = true;
                tcs = _resumeTcs;
            }
            tcs?.TrySetResult(true);
        }

        /// <summary>
        /// ★【1.0.81】把主窗口带到前台：Toast 点击时调用。
        /// 如果窗口已存在且有内容就 Activate；如果窗口为空则重建 Reactor 外壳。
        /// </summary>
        private static void ActivateMainWindow()
        {
            try
            {
                var window = Windows.UI.Xaml.Window.Current;
                
                // 窗口不存在或内容为空：需要重建 Reactor 外壳（冷启动路径）
                if (window?.Content == null)
                {
                    RollingLog.Info("toast", "窗口内容为空，补建 Reactor 外壳");
                    // ★ 协议冷启动也是这么做的（见 HandleActivation 386-387 行）：
                    //   反编译确认 ReactorApplication.OnLaunched 完全不读 args，传 null! 安全
                    //   它会做 BootstrapWinUi2 + 建 ReactorHost + Window.Current.Activate
                    var app = Windows.UI.Xaml.Application.Current as App;
                    if (app != null)
                    {
                        app.OnLaunched(null!);
                        RollingLog.Info("toast", "已重建 Reactor 外壳并激活窗口");
                    }
                    else
                    {
                        RollingLog.Warn("toast", "Application.Current 为空，无法重建外壳");
                    }
                    return;
                }
                
                // 窗口已经活着且有内容：把它激活到前台
                window.Activate();
                RollingLog.Info("toast", "已将主窗口激活到前台");
            }
            catch (Exception ex)
            {
                RollingLog.Warn("toast", $"激活主窗口失败: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// ★【1.0.122】通知（正文或「断开连接」按钮）点击的动作分发。
        /// 正文点击的<b>全部</b>意义就是"唤起前台 UI"；「断开连接」按钮相反 ——
        /// 用户要的是断开，不是看窗口，所以这一支<b>不</b> ActivateMainWindow。
        /// （冷启动时外壳压根没建，<see cref="HandleActivation"/> 已经跳过补建；
        ///   断开结束后由 <see cref="DisconnectFromActivationAsync"/> 主动退出。）
        /// </summary>
        private void HandleAppAction(SubscriptionProtocol.AppAction act)
        {
            RollingLog.Info("toast", $"通知激活动作 action={act.Name} nonce={(act.Nonce.Length > 0 ? "有" : "无")}");
            if (act.IsDisconnect)
            {
                _ = DisconnectFromActivationAsync(act.Nonce);
                return;
            }
            ActivateMainWindow();
        }

        /// <summary>
        /// ★ 静默读协议 URI：只给"补建外壳之前先判断动作"那一步用，不写日志
        ///   （日志仍由 <see cref="HandleActivation"/> 正规那条两段式投影各记一行，保持机器契约）。
        ///   两段式投影的理由与 1.0.44/1.0.56 相同：AOT 下 object 参数会退化成
        ///   WinRT.IInspectable，先 <c>as</c>、再 <c>As&lt;T&gt;()</c>。
        /// </summary>
        private static string TryReadProtocolUri(IActivatedEventArgs activated)
        {
            try
            {
                Windows.ApplicationModel.Activation.ProtocolActivatedEventArgs? p =
                    activated as Windows.ApplicationModel.Activation.ProtocolActivatedEventArgs;
                if (p is null)
                {
                    p = global::WinRT.CastExtensions.As<
                        Windows.ApplicationModel.Activation.ProtocolActivatedEventArgs>(activated);
                }
                return p?.Uri?.AbsoluteUri ?? "";
            }
            catch
            {
                // 投影失败就按"不是断开动作"处理：走原来的补建外壳路径，行为与改动前一致。
                return "";
            }
        }

        /// <summary>
        /// 从通知按钮发起断开。
        /// ★★ 先验 nonce 再动手：<c>nekovia://</c> 是外部可触发的协议，
        ///   任何网页里一个链接都能把这条动作送进来，而"断开 VPN"是有网络后果的动作。
        ///   nonce 由插件宿主的 <see cref="StatusToast"/> 每次会话生成、写进
        ///   <c>LocalState\toast-nonce.txt</c> 并嵌进行动按钮的 arguments，
        ///   对不上就当伪造处理（<see cref="StatusToast.MatchesNonceAsync"/> 内部记 Why，
        ///   ★ 默认必须是"不放行"—— 读不到文件也判不匹配）。
        /// ★ 冷启动（只为这条按钮拉起来的进程）断开完要主动退出：这次启动没有建过窗口，
        ///   不退出就等于留一只无窗口进程等平台 15 秒超时。
        /// </summary>
        private static async Task DisconnectFromActivationAsync(string nonce)
        {
            try
            {
                if (!await StatusToast.MatchesNonceAsync(nonce)) return;
                var result = await Nekovia.Backend.VpnSession.DisconnectAsync();
                RollingLog.Info("toast", $"通知「断开连接」结果: {result}");
            }
            catch (Exception ex)
            {
                RollingLog.Error("toast", "通知「断开连接」失败", ex);
            }
            finally
            {
                ExitIfHeadless("通知「断开连接」");
            }
        }

        /// <summary>
        /// 本进程没有任何窗口内容 ⇒ 收尾后主动退出。
        /// 调用方有两个，语义同一条：①只为一条通知动作被拉起来的无窗口进程（不退出就等于留一只
        /// 无窗口进程等平台 15 秒超时）；②VPN 插件宿主在"为安装更新而断开"的收尾（平台只挂起、
        /// 不终止，包还被它映射着 ⇒ 更新注册只能延后，见 Docs/91）。
        /// ★ 先把 <see cref="_exitHeadlessWithoutCleanMark"/> 置上：<c>Exiting</c> 里那行
        ///   <c>MarkCleanExit</c> 只代表"用户正常关掉了前台"，这两只都不代表任何一次
        ///   正常退出，写进去会污染更新自愈的"上次是否正常退出"判据。
        /// ★ 只能在<b>主线程</b>上调（<c>Window.Current</c> / <c>Application.Current</c> 带线程亲和），
        ///   插件宿主那条是从平台回调线程经 <c>CoreApplication.MainView.Dispatcher</c> 调度进来的。
        /// </summary>
        internal static void ExitIfHeadless(string why)
        {
            try
            {
                if (Windows.UI.Xaml.Window.Current?.Content != null) return;
                _exitHeadlessWithoutCleanMark = true;
                RollingLog.Info("toast", $"{why}：本进程没有窗口，主动退出");
                Windows.UI.Xaml.Application.Current?.Exit();
            }
            catch (Exception ex)
            {
                RollingLog.Warn("toast", $"{why}：主动退出失败（交给平台回收）err={ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
