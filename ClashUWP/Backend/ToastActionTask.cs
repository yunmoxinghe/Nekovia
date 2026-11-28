using System;
using System.Threading;

using Windows.ApplicationModel.Background;

using ClashUWP.Vpn;

namespace ClashUWP.Backend
{
    /// <summary>
    /// ★【1.0.156】通知按钮的<b>后台</b>激活通道（进程内 <c>ToastNotificationActionTrigger</c>）。
    ///
    /// 【治的是什么】1.0.122~1.0.155 的「断开连接」按钮写的是 <c>activationType='protocol'</c>，
    ///   而 <b>协议激活 = 前台激活</b>：平台先把本应用前台化（冷启动走开屏图 / <c>SplashScreen</c>，
    ///   热启动把活动窗口提到最前），再派发 <c>Activated</c>。代码里"先静默看一眼 URI、
    ///   是断开就不建外壳"只能省掉<b>建窗口</b>这一步，省不掉平台那次前台化 ——
    ///   用户看到的就是"闪一下"。这是激活类型决定的，补丁式地"建完再藏"同样治不了，
    ///   而且 1.0.155 装机实测已证明它仍在闪。
    ///
    /// 【为什么这样就不闪】<c>activationType='background'</c> 的官方语义是
    ///   "<i>Your corresponding background task is triggered, and you can execute code in the
    ///   background without interrupting the user</i>"。它<b>不</b>走前台激活，
    ///   平台不建窗口、不放开屏图，代码在 <see cref="App.OnBackgroundActivated"/> 里跑完即回收。
    ///
    /// 【为什么不改清单】官方《Create and register an in-process background task》§The manifest：
    ///   "Unlike out-of-process background tasks, you are <b>not required</b> to add background
    ///   task information to the package manifest in order to run in-process background tasks."
    ///   本包已有的 <see cref="BackgroundRefresh"/>（TimeTrigger）就是同一种形态，已装机验证：
    ///   注册时<b>不设</b> <c>TaskEntryPoint</c>，平台按默认入口把激活派给
    ///   <c>App.OnBackgroundActivated</c>。
    ///
    /// 【注册点为什么在 <see cref="BackgroundRefresh"/> 里】官方要求 UWP 应用在注册任何后台
    ///   触发器<b>之前</b>先 <c>BackgroundExecutionManager.RequestAccessAsync()</c>，
    ///   而那个调用（以及更新后的 <c>RemoveAccess</c>+重申请）只在一处、带锁地发生。
    ///   在这里另起一条申请链会和它抢"先 Remove 再申请"的次序，所以只借它那一次结果。
    /// </summary>
    internal static class ToastActionTask
    {
        /// <summary>
        /// 注册名（去重与激活分流都以它为准）。
        /// ★ 与 <see cref="BackgroundRefresh.TaskName"/> 分开：两条任务的触发器与语义都不同。
        /// </summary>
        internal const string TaskName = "ClashUWP.ToastAction";

        private static int _started;

        /// <summary>
        /// 幂等注册。调用方必须<b>已经</b>拿到后台访问许可（见类注释）。
        /// 同步 <c>Register()</c> 很快；注册失败只影响"通知按钮点了有没有反应"，
        /// 所以不抛、只留一行 —— 否则一次注册异常会连带把定时更新的注册也带停。
        /// </summary>
        internal static void EnsureRegistered()
        {
            if (Interlocked.Exchange(ref _started, 1) != 0) return;
            try
            {
                foreach (var kv in BackgroundTaskRegistration.AllTasks)
                {
                    if (kv.Value.Name == TaskName)
                    {
                        // 与定时任务同一条口径：已存在就沿用，不重注册（重注册不会改变语义，
                        //   但会在系统里换一条新任务，旧的残留要等下次卸载）。
                        RollingLog.Info("toast",
                            $"通知动作任务已存在，跳过注册 name={TaskName}（按钮=后台激活）");
                        return;
                    }
                }

                var builder = new BackgroundTaskBuilder
                {
                    // ★ 不设 TaskEntryPoint：进程内任务的默认入口就是 App.OnBackgroundActivated。
                    Name = TaskName
                };
                builder.SetTrigger(new ToastNotificationActionTrigger());

                BackgroundTaskRegistration reg = builder.Register();
                RollingLog.Info("toast",
                    $"通知动作任务已注册 name={reg.Name}（按钮=后台激活，不建窗口、不放开屏图）");
            }
            catch (Exception ex)
            {
                // 出声必须行内可见：注册失败时按钮会"点了没反应"，相比"闪一下"更难自查。
                RollingLog.Error("toast",
                    "注册通知动作任务失败 ⇒「断开连接」按钮将点了没反应（不会再闪窗）", ex);
            }
        }
    }
}
