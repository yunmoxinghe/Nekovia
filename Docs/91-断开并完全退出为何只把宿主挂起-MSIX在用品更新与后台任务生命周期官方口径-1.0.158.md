# 91 · 「断开并完全退出」为什么只把插件宿主挂起，而不是结束它

时间：2026-11-11。触发：用户实测「断开并完全退出」按钮结束不了后台插件，插件进程变成**已挂起**，
要求联网搜官方最佳实践。§一~§八 只成文口径与判据；改法 §五 的 **A 条已按哥哥「在插件进程调用」的
口径落地**，实现、判据与未覆盖面记在 **§九**（B/C/D 与 8.5 仍未做）。

---

## 一、结论（因果链，短版）

1. 本品**故意**在整个 VPN 会话期间攥着一个后台任务 deferral，直到平台回调 `Disconnect` 才放
   （`ClashUWP/Vpn/VpnBackgroundTask.cs:38` 原话：**「完成 deferral 就是允许平台挂起宿主」**）。
   放掉 deferral ⇒ 宿主进入"可被平台生命周期管理"的状态。
2. 平台生命周期管理对"没事做的包应用进程"的**唯一动作是挂起**，不是终止。官方口径：操作系统
   「may elect to terminate a suspended app」—— 是"可能、为了回收资源才"，没有任何时限承诺。
   ⇒ "等它自己退出"这条等待本身没有终点。
3. `QuitForUpdate` 第③段等的恰恰是"进程消失"：`OpenProcess` 轮询 20×500ms
   （`ClashUWP/Backend/QuitForUpdate.cs:119-134`）。**挂起的进程 `OpenProcess` 照样成功**
   ⇒ 十轮跑完判 `Alive` ⇒ 回「插件宿主进程仍在运行…请稍等几秒再点一次」，界面永远不退出。
4. 也就是说：按钮的行为不是 bug 触发，是**判据选错**——它要求了一件平台从不承诺的事。
   官方推荐的收尾路径里，让进程真正消失的办法只有一个：**应用自己退出**
   （「要求用户彻底关闭应用程序」），而这品的宿主进程从来没被要求自己退出过。

---

## 二、官方口径逐格（原文 + 出处 + 对本品的含义）

| # | 判据 | 官方原文（逐字） | 出处 | 对本品的含义 |
|---|---|---|---|---|
| 1 | 挂起 ≠ 释放包 | 「MSIX 不会在进程使用它时修改包。可执行文件和 DLL 可以映射到正在运行的进程，应用程序可能具有活动文件、注册表或进程间通信操作。」 | [MSIX 故障排除指南](https://learn.microsoft.com/zh-cn/windows/msix/msix-troubleshooting-guide) | 只要宿主进程还存在（哪怕挂起），`ClashUWP.dll` 就仍被映射，更新仍会撞 `ERROR_PACKAGES_IN_USE (0x80073D02)`。 |
| 2 | 首选修法 | 「首选修复：在重试部署之前，要求用户彻底关闭应用程序。检查使用包的后台进程、服务或进程外组件。」 | 同上 | 「彻底关闭」= 进程消失。等挂起不是彻底关闭 ⇒ 本品必须自己把宿主进程收掉，或明确告诉用户"没收到"。 |
| 3 | 强杀是次选，且被明令慎用 | 「`-ForceTargetApplicationShutdown`…如果应用程序没有关闭，此选项可以终止它。当应用可能会丢失未保存的工作或中断长时间运行的操作时，请勿使用强制关闭。」 | 同上 | 这不是我们的杠杆：出包/安装走 VS 与商店，且下一条直接把强杀路径判死。 |
| 4 | **本品已声明 defer，强杀被忽略** | 「在 Windows 11 版本 24H2 及更高版本上，包可以声明值为 `defer` 的 `uap17:UpdateWhileInUse` 清单元素。**此包级设置优先于强制关闭选项**。」+ schema 页「any force update options specified with `AddPackageOptions.ForceTargetAppShutdown`, `RegisterPackageOptions.ForceTargetAppShutdown`, or `DeploymentOptions.ForceApplicationShutdown` **will be ignored**」 | 同上 · [element-uap17-updatewhileinuse](https://learn.microsoft.com/en-us/uwp/schemas/appxmanifest/uap7-schema/updatewhileinuse) | 清单里现成就有这一行：`ClashUWP/Package.appxmanifest:69`。本机 26300 ≥ 26100 ⇒ **任何强杀都无效**，更新只会"暂存 + 下次激活再注册"。⇒ ③段要求"进程必须没了"在这台机器上不但做不到，而且**根本不需要**做到。 |
| 5 | 延后注册的正规出口 | 「`-DeferRegistrationWhenPackagesAreInUse` 暂存更新并延后注册…Windows 会在套件可更新时完成注册，例如在后续激活期间。」+「可以调用 `PackageDeploymentManager.IsPackageRegistrationPending` 来检测当前用户先前延后的套件注册」 | 同上 | 真正该给用户看的"下一次会生效"这句话，官方是有检测 API 的；本品的判据里没有它。 |
| 6 | deferral 的语义边界 | 「Otherwise your background task may be terminated prematurely when the Run method returns.」 | [后台任务指南 / guidelines-for-background-tasks](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/guidelines-for-background-tasks) | 官方只担保"不 Complete 会怎样"，从不担保"Complete 之后进程会退出"。仓库注释把这层读对了（`VpnBackgroundTask.cs:33-46`），代码判据却读反了。 |
| 7 | 挂起的回收是平台的自由 | 「A UWP app is suspended shortly after the user minimizes it or switches to another app… the operating system **may elect** to terminate a suspended app **in order to free up** [resources]」 | [UWP 应用生命周期](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/app-lifecycle) | 「可能」+「为了回收资源」= 没有时限、没有条件 ⇒ 轮询等 pid 消失必然有时等不到。 |
| 8 | 应用自己退出是受支持动作 | `CoreApplication.Exit` ——「Shuts down the app.」；Win10 起不再按应用崩溃记账；**「Don't call this method from within an activation event handler.」** | [CoreApplication.Exit](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.core.coreapplication.exit) | 唯一能让宿主进程真的消失的原语。注意线程/时机限制：不能在激活事件处理器里调，且要经主线程调度。 |
| 9 | 关窗后要释放后台工作 | 「アプリが閉じたときにバックグラウンド処理を取り消す…これにより、アプリが表示されなくなった後に、システム リソースを保持できなくなります。」（关闭时取消剩余后台工作，好让系统回收资源） | [优化后台活动](https://learn.microsoft.com/ja-jp/windows/apps/develop/performance/optimize-background-activity) | 官方对"关掉之后仍占资源"的态度是：主动取消 + 主动退出，不是等系统挂起。 |

---

## 三、仓库现状（这条链在代码里长什么样）

- 攥 deferral：`ClashUWP/Vpn/VpnBackgroundTask.cs:78` `ReleaseDeferrals`（会话级只留一个）；
  放它的唯一调用点在 `ClashUWP/Vpn/ClashVpnPlugin.cs:2426` —— `Disconnect` 的 `finally`，
  位置在 `channel.Stop()` 之后，注释写明「通道已经拆了，宿主再被挂起不会伤到数据面」。
  ⇒ **放 deferral 之后，没有任何人要求宿主退出**，剩下就是平台挂起。
- UI 侧退出只关自己：`ClashUWP/Frontend/MainComponent.cs:2426` 是
  `Windows.UI.Xaml.Application.Current?.Exit()`，臂 C 下插件宿主是**另一个 pid**，关不掉它。
- ③ 段的等待：`ClashUWP/Backend/QuitForUpdate.cs:119-134` + `ProbeHost`（`OpenProcess
  PROCESS_QUERY_LIMITED_INFORMATION`）。挂起进程 → 打开成功 → 映像名含 `ClashUWP.exe` → `Alive`。
- 已有的自我退出先例：`ClashUWP/App.cs:1189` `ExitIfHeadless` —— 正是「本进程没有窗口内容 ⇒
  `Application.Current.Exit()`」，而且 `App.cs:133-150` 那段一手实证说明 **vpnClient 宿主进程跑的
  就是同一个 `Main`、有 XAML 帧但没有内容树** ⇒ 它的 `Window.Current?.Content` 为 null，
  这个先例对本品宿主是成立的。（`App.cs:162-164` 还留了顺序教训：**先 Complete deferral 再退进程**，
  反过来平台会把这拍当成"任务被外部终止"记账。）
- ③ 段还有一个同形状的漏：它只查**证据文件里那一个 pid**。若平台在等待期间用新 pid 重建了宿主，
  旧 pid 消失照样回 `Ok` ⇒ "宿主已退出"这句话在那一路是不成立的。

---

## 四、把「已挂起」看成正常结果，还是当成必须消掉的状态

文档给的答复是明确的：**更新是否受阻只看进程在不在，不看它挂不挂**（§二 1、2 条）。
而 §二 4 条又给出另一头：本品清单已经声明 `UpdateWhileInUse=defer`，24H2+ 上部署方**不会**强杀，
更新会暂存、在下次激活时注册。⇒ 于是"必须让宿主消失"这个前置条件，在本机这代系统上
既做不到（平台不杀）、也不必要（不必杀掉才能更新成功，只是本次不会立刻生效）。

两句话并不矛盾，它们分别否掉了两个极端：
- 不能对用户说"已退出" —— 包还在被挂起进程映射，注册还没发生；
- 也不必把用户堵在"宿主仍在运行，请再点一次" —— 这一点永远等不来。

---

## 五、建议（A 已做 → §九；B/C/D 与 8.5 仍未做）

按侵入性从小到大三条，互相可叠：

- **A. 让宿主真的退（推荐，且是唯一符合官方"首选修复"的做法）—— ★ 已按此条落地，见 §九**
  给"为更新而退出"这条路加一个一次性开关：`QuitForUpdate` 在要求 `Disconnect` 之前置位 ⇒
  插件在 `ReleaseDeferrals` 之后（顺序照 `App.cs:162-164`）若本进程无窗口内容，
  经**主线程调度**调 `CoreApplication.Exit()`（不要在平台回调线程上直接调，理由见 §二 8）；
  ③ 段照旧轮询 pid，此时才真的能等到 `Gone`。普通断开不置位 ⇒ 会话行为与现在逐字一致，
  不碰 828 那条已被实测钉死的时序。
- **B. 把判据换成诚实的那一句**
  ③ 段超时不再直接判失败，而是分两路：`Suspending` 形状（进程在但会话已收干净）⇒
  回「已断开，插件宿主处于挂起；本包声明了 UpdateWhileInUse=defer，更新会暂存并在下次启动时注册」，
  并允许界面退出；只有"会话没收干净"才拦。理由：defer 已经证明强杀无效，拦着不让退出对用户没有收益。
- **C. 用官方检测 API 把"下次生效"变成可读状态**
  界面/诊断里加一次 `PackageDeploymentManager.IsPackageRegistrationPending` 读数（§二 5）。
  注意这条要先验投影可用性：本品是 UWP + .NET Native AOT，该 API 属 WindowsAppSDK 投影，
  拿不到就如实记下"未接"，不要硬塞。

顺带该修的漏：③ 段的"宿主已退出"应当是"没有**任何**插件宿主 pid 存活 + 没有新 pid 顶上来"，
而不是只看旧的那一个（§三 最后一条）。

---

## 六、未证死的一腿（诚实记账）

「挂起的进程是否**确实**让 0x80073D02 发生」这一条，官方只有间接口径（§二 1「进程使用它时不修改包」
+ §二 2「检查使用包的后台进程」），没有一句话直接写"suspended 也算 in use"。
深入讲这一段的 Inside MSIX 博文（`devblogs.microsoft.com/insidemsix/msix-servicing-while-in-use/`）
本次抓取被额度确认挡住，没读成 ⇒ 这一腿留白。
能一次证死它的只有本机实测：宿主挂起状态下用 VS 直接部署同包新版本，看成败与是否转成"待注册"。
——这属于部署动作，按 `AGENTS.md` 第 2 条要走 VS、不自制脚本，所以由哥哥自己点。

---

## 七、「UWP 完全退出」官方最佳实践（第二轮检索补录）

第一轮问的是"更新为什么被挡"，第二轮单独问"UWP 怎么才算完全退出"。逐字原文如下。

| # | 判据 | 官方原文（逐字） | 出处 | 对本品 |
|---|---|---|---|---|
| 7.1 | **给用户一个退出按钮是合法用法** | 「Use this method to provide UI that enables users to exit your app. Normally, however, you should not provide this UI because the system automatically manages app lifetime and terminates suspended apps as needed to free resources.」 | [Application.Exit](https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.application.exit?view=winrt-28000) | 「断开并完全退出」这个按钮本身不是反模式 —— 官方明确给"exit UI"留了位置；被否掉的只是"默认就该有"。本品有超出默认的理由（要释放包）。 |
| 7.2 | **自检式关闭是例外通道，要有硬理由** | 「We recommend that apps **not close themselves programmatically unless absolutely necessary**. For example, if an app detects a memory leak, it can close itself to ensure the security of the user's personal data.」 | [UWP 应用生命周期](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/app-lifecycle) | 走 §五 A（宿主自己 `Exit`）时，这条就是"正当理由"要写清楚的地方：会话已优雅断开 + 包的更新被这个进程占住 ⇒ 不是随手关。 |
| 7.3 | **用户关闭 ≠ 进程终止** | 「There is **not an event** to indicate that the user closed the app. When an app is closed by the user, it is **first suspended** … in Windows 8.1 and later, after an app has been closed by the user, the app is removed from the screen and switch list **but not explicitly terminated**.」 | 同上 | 这一格直接解释实测现象：UWP 里"关掉"从来不产生进程消失。而表格里 `ClosedByUser` 那行又写「it is first suspended and then terminated」—— 现行页两处口径不一致，**不能拿它当"等着就会被终止"的依据**。 |
| 7.4 | **挂起没有时限，终止不通知** | 「Your app may be suspended for **hours or days**」；「Apps **don't receive a notification** that they are being terminated」 | 同上 | ③ 段那 10 秒轮询对上了这句：与"hours or days"相比，任何有限等待都注定回 `Alive`。 |
| 7.5 | **挂起前必须交还独占资源** | 「You should release exclusive resources and file handles so that other apps can access them while your app is suspended. Examples of exclusive resources include cameras, I/O devices, external devices, **and network resources**.」 | 同上（App suspend） | 本品这条已经在做：`Disconnect` 的 `finally` 里 `channel.Stop()`（官方："Disassociates and closes the outerTunnelTransport connection to the VPN server"）先于 `ReleaseDeferrals`。**但"句柄交还"不等于"映像文件解除映射"** —— 7.5 救不了 §二 1 那条。 |
| 7.6 | **deferral 不延长时限**（作用域要看清） | 「A deferral doesn't increase the amount of time you have to run your code before your app is terminated. It only delays termination until either the deferral's *Complete* method is called, **or the deadline passes - whichever comes first**.」 | 同上（Asynchronous work and Deferrals） | ★ 这段讲的是 **Suspending / EnteredBackground** 的 deferral，不是 `IBackgroundTaskInstance.GetDeferral()`。本品会话级攥的是后者，没有那种 deadline ⇒ **不要把 7.6 接到 `HeldDeferrals` 上**，那是不同原语。 |
| 7.7 | **`CoreApplication.Exit` 的限制** | 「Starting with Windows 10, calling this method is no longer is treated as an app crash.」+「**Don't call this method from within an activation event handler.**」 | [CoreApplication.Exit](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.core.coreapplication.exit?view=winrt-28000) | 两条都吃进：① 主动退不按崩溃记账（更新自愈的"上次是否正常退出"判据要跟着分清"用户关前台"与"为更新退宿主"，别把后者写成崩溃、也别写成正常退出）；② `Disconnect` 不是激活事件处理器，但它是平台回调线程 ⇒ **经主线程调度再调**，别在回调线程上直接 `Exit`。 |
| 7.8 | **`Exiting` 事件不带任何理由** | 整页只有一句：「Occurs when the app is shutting down.」，事件参数是 `IInspectable`/`object`，**无 Remarks、无取消能力** | [CoreApplication.Exiting](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.core.coreapplication.exiting?view=winrt-28000) | `ClashUWP/App.cs:123` 那个 `Exiting` 订阅**只能留证据、不能问缘由**：拿不到"为什么退"，也无法取消。所以 `MarkCleanExit` 的判据必须是外部状态（`IsPluginHost` / `_exitHeadlessWithoutCleanMark`），现状正是这样，别改成指望事件参数。 |
| 7.9 | **后台任务侧的"完全停"另有三招** | 「Ensure that your app's ungrouped background tasks are present in `BackgroundTaskBuilder.AllTasks`. Re-register the ones that are not present. **Unregister any tasks that are no longer needed.**」+「To ensure that your Universal Windows app continues to run properly after you release an update, call **`RemoveAccess`** and then call **`RequestAccessAsync`** when your app launches after being updated.」 | [用后台任务支持你的应用](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/support-your-app-with-background-tasks) | 这一维**本品已合规**：`ClashUWP/Backend/BackgroundRefresh.cs:173`（`AllTasks` 自检）、`:112`/`:134`（`Unregister`）、`:193`（`RemoveAccess`）。⇒ 退出流程不用再动它；也提醒：**vpnClient 不在这套登记里**（清单声明、由 VPN 平台自动注册），`Unregister`/`RemoveAccess` 都拔不掉它，别指望用它来结束宿主。 |
| 7.10 | **关掉之后不要继续占资源** | 「When your app shuts down, cancel any remaining background tasks using `CancellationToken` patterns. This prevents your app from holding system resources after it is no longer visible.」 | [优化后台活动](https://learn.microsoft.com/en-us/windows/apps/develop/performance/optimize-background-activity) | 对照 `QuitForUpdate.PrepareAsync` 第一行就 `HealthMonitor.Cancel()`，方向一致；补一条判据：走 §五 A 之前，插件宿主里那些循环（看门狗、心跳、内核守护）也要有对应的取消，否则退出会撞"收尾还没跑完"。 |

### 七·小结：官方的「完全退出」到底是什么

三句话，按重要性排：

1. **UWP 里没有"关掉就消失"这回事** —— 关闭 = 先挂起、且不显式终止（7.3），挂起可以持续数小时数天（7.4）。
   任何"等系统把进程收走"的实现都是等一个没有期限的承诺。
2. **要让进程真的消失，唯一的 sanctioned 原语是应用自己调 `Exit`** —— 而且官方给这条路留了明确的适用面
   （7.1「供退出 UI 使用」+ 7.2「确有绝对必要」），限制只有两条（不按崩溃记账、别在激活处理器里调，7.7）。
3. **在退出之前把资源交干净** —— 句柄/网络资源（7.5）、循环与取消（7.10）、后台登记自检（7.9）。
   这三件事本品都已存在，缺的只是"宿主自己 `Exit`"这最后一环。

⇒ 于是 §五 A 不是自创招数，它正是 7.1/7.2/7.7 三条拼出来的官方姿势；
§五 B 则是承认 7.3/7.4 的现实：拿不到"进程消失"就把话说成"挂起 + 下次激活注册"，不许骗。

---

## 八、第三轮：官方对"怎样才算把 UWP 退干净"的直接回答

第二轮拿到"官方姿势"，这一轮专挑**手段本身**的原文。六条，其中两条是本品的新缺口/新解。

| # | 判据 | 官方原文（逐字） | 出处 | 对本品 |
|---|---|---|---|---|
| 8.1 | **常规通道只有一条：显式 Exit** | 「A desktop app terminates when: The user closes the last window. / **Your code calls `Application.Current.Exit()`.** / The process is ended externally (Task Manager, system shutdown).」+「There is no "terminated by the system to free resources" state as in UWP. **Your app runs until it explicitly exits.**」对照表：「Automatic suspension (PLM) — UWP: **Yes — after a few seconds in background**」 | [Windows App SDK 桌面应用生命周期](https://learn.microsoft.com/en-us/windows/apps/develop/launch/app-lifecycle) | 本页写的是桌面模型，但它把 UWP 那一列单独列出来 ⇒ 反证本品处境：**UWP 里"关掉"不产生终止，只有 `Exit()` 产生**。而 `Exit()` 是每进程各调一次的东西 —— 臂 C 下 UI 调它管不到宿主。 |
| 8.2 | **被动通道在桌面设备上更弱** | 「For **all device families except desktop**, if the device becomes low on memory, background tasks may be terminated. If an out of memory exception is not surfaced, or the app does not handle it, then the background task will be terminated **without warning and without raising the OnCanceled event**.」 | [后台任务指南](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/guidelines-for-background-tasks) | ★ 本品目标设备族就是 desktop ⇒ "内存吃紧时系统总会收掉它"这个指望在 PC 上被官方自己削掉一层。§四 那句"等它退出等于等一个没有期限的承诺"因此更硬。 |
| 8.3 | **平台主动端掉整个进程的唯一官方措辞** | 「When cancelling a task, ensure that the `BackgroundActivated` event handler exits before the cancellation occurs **or the whole process will be terminated**.」 | 同上（in-process checklist） | 这条 `App.cs:265` 已记过（"否则整个进程会被终止"）。⚠️ 它是**后果**不是**手段**：取消由平台发起、不可请求、且发生在 `Canceled` 那一路（本品实测 29 ms 后即 `Suspending`），不能拿来当"退出按钮"的实现路径。 |
| 8.4 | **`Executable` 的官方含义 —— 臂 C 那行为现在有了官方词** | 「**Do not specify an `Executable` element in the manifest unless you are using a trigger that should be run in the same context as the app** (such as the `ControlChannelTrigger`).」 | 同上（out-of-process checklist） | ⇒ 清单里 `Executable="$targetnametoken$.exe"` **不是违例，而是官方留的那唯一例外**：vpnClient 属"必须跑在应用自己上下文里"的任务。1.0.102 臂 B 删掉它撞的 `0x80080204`「此类型的任务需要自定义后台任务宿主」由此获得官方解释：**去掉 Executable = 要求平台用通用 backgroundTaskHost 承接，而 vpnClient 承接不了**。另注：那句"same context as the app"指的是**该 `<Application>` 入口自己的进程** ⇒ 挂在 `VpnHost` 上就是宿主 pid，挂在 `App` 上就是 UI pid（单入口那趟正是后者，与 `QuitForUpdate` 的 `pid == Environment.ProcessId` 守卫互证）。 |
| 8.5 | **新缺口：官方要求的 `ServicingComplete` 一条没做** | 「**Prepare for app updates:** If your app will be updated, create and register a **ServicingComplete** background task to **unregister background tasks for the previous version** of the app, and **register the background tasks for the new version**. This is also an appropriate time to perform app updates that may be necessary outside the context of running in the foreground.」 | 同上 | ★ 实测本仓**零命中**：`grep -rn "ServicingComplete" ClashUWP Tools --include=*.cs` 无结果。现有的 [BackgroundRefresh.cs:173/193](file:///C:/Users/gold/source/repos/ClashUWP/ClashUWP/Backend/BackgroundRefresh.cs#L173) 只做 `AllTasks` 自检 + `RemoveAccess`→`RequestAccessAsync`（对应另一句官方要求），**没做更新那一拍**。⇒ 记为缺口：升级后"旧版登记"的清理由官方指定在 `ServicingComplete` 里跑，本品现在靠前台启动时自检兜。 |
| 8.6 | **跨进程强杀的官方边界（候选 D，未验）** | 「`TerminateProcess`…句柄必须具有 **`PROCESS_TERMINATE`** 访问权限」+「进程终止后，使用打开进程句柄调用 `TerminateProcess` 失败，`ERROR_ACCESS_DENIED (5)`」 | [TerminateProcess](https://learn.microsoft.com/zh-cn/windows/desktop/api/processthreadsapi/nf-processthreadsapi-terminateprocess) | UI 理论上可以给宿主 pid 开 `PROCESS_TERMINATE` 再端（`QuitForUpdate` 现在开的是 `PROCESS_QUERY_LIMITED_INFORMATION`）。**两条不做的理由**：① AppContainer 内能否拿到该权限**未经本机验证**（同一容器不等于同一进程）；② 硬杀跳过 `GracefulTeardown`/`channel.Stop` 那套收尾，官方在 MSIX 页也明说「当应用可能会丢失未保存的工作或中断长时间运行的操作时，请勿使用强制关闭」。⇒ 只当兜底候选，不当首选。 |

### 八·小结：官方的"完全退出"到底怎么给

三句话：

1. **只有显式 `Exit()` 是常规通道**，且它**逐进程**生效（8.1）。臂 C 下要退的是宿主那个 pid，
   所以必须由宿主自己调，UI 调不到 —— 这正是 §五 A 的落点。
2. **被动通道都指望不上**：桌面设备族连"内存回收终止后台任务"都不保证（8.2），
   平台取消是后果不是手段且不可请求（8.3），`Suspending` 可以持续数小时数天（7.4）。
3. **退之前该做的官方清单**：`Exit()` UI 合法（7.1）、自检关闭要有硬理由（7.2）、
   句柄与网络资源交还（7.5）、剩余后台工作取消（7.10）、后台登记自检（7.9）、
   ★ 以及本品**还缺**的 `ServicingComplete`（8.5）。

⇒ 三批口径合起来仍然指向同一个改法：**§五 A（宿主自 `Exit`）+ §五 B（拿不到就说挂起）**，
外加一个新发现的待补项 **8.5**。是否动手、动哪几条，等点头。

---

## 九、已做：§五 A 落地（2026-11-11，哥哥口径「在插件进程调用」）

### 9.1 改了哪五处

| 文件 | 改动 | 为什么落在这个位置 |
|---|---|---|
| `ClashUWP/Backend/QuitRequestRecord.cs`（新增） | 纯数据层：`Format` / `Evaluate` + `QuitRequestVerdict { None, Expired, Self, Requested }` + TTL 90 s | 与 `SessionLiveRecord` 同规格 —— 判据本身只有字符串与减法，独立成文件才进得了离线夹具（已在 `YamlShapeTest.csproj` link） |
| `ClashUWP/Backend/UpdateRecovery.cs` | `MarkQuitRequested()` / `TakeQuitRequest()` / `ClearQuitRequest()`；文件分工表加一行 `quit-request.txt` | 这一族"同步、原子、不抛"的小文件写入（`.tmp` + `File.Move(…, true)`）现成在这里，宿主证据与退出请求共用一条落盘路径 |
| `ClashUWP/Backend/QuitForUpdate.cs` | 新增 **⓪ 步**：在 ① 要求断开之前 `MarkQuitRequested()`；**不在 `finally` 里删** | 见 9.3 第 1、3 格 |
| `ClashUWP/Vpn/VpnBackgroundTask.cs` | `ReleaseDeferrals` 末尾 `ExitHostIfQuitRequested(why)`；顺手把"没攥着 deferral 就整段 `return`"改成"不 Complete，但仍走一次退出检查" | 会话收尾的唯一落点（`ClashVpnPlugin.cs:2426` 的 `Disconnect` finally） |
| `ClashUWP/App.cs` | `ExitIfHeadless` 由 `private` 改 `internal` | 复用同一份"本进程无窗口内容 ⇒ `Application.Current.Exit()`"，不另起第二套退出姿势 |

### 9.2 握手形状与四条闸

```
UI（QuitForUpdate ⓪）──写──> quit-request.txt {Role=UI, Time, Version, Pid}
                                    │
                          读 + 删（一次性）
                                    ▼
              宿主 VpnBackgroundTask.ReleaseDeferrals（deferral 已全部 Complete）
                                    ▼
        CoreApplication.MainView.Dispatcher.RunAsync ──> App.ExitIfHeadless ──> Application.Current.Exit()
```

| 闸 | 判据 | 挡住什么 |
|---|---|---|
| 角色闸 | `UpdateRecovery.IsPluginHost` | **单入口形态**下这段代码就跑在 UI 进程里 —— 在那里 `Exit` 等于把用户前台杀在 ②③ 判完之前 |
| 会话闸 | 只在 `ReleaseDeferrals` 里检查（会话已收干净、`channel.Stop()` 已跑） | 会话中途自杀 = 隧道凭空消失，且踩 `VpnBackgroundTask.cs:33-46` 那条 828 时序 |
| 请求者闸 | `Pid != Environment.ProcessId` | 与清单形状**无关**的第二道"别自杀"（`HostArgs` 判据在单入口下给不出宿主身份） |
| 时效闸 | `now - Time ∈ [0, 90 s]`（未来时间戳同样拒） | 上一条没被消费的请求不许在下次会话里误杀；时钟倒挂不猜 |

四条任一不成立 ⇒ **什么都不做**，普通断开与改动前逐字一致。

### 9.3 三个"写反了不抛异常"的顺序（全部进了夹具）

1. **请求必须早于断开**：平台的 `Disconnect` 回调就发生在这一次断开里面，晚写等于没写。
2. **先 `Complete` 再退进程**：照 [`App.cs:162-164`](file:///C:/Users/gold/source/repos/ClashUWP/ClashUWP/App.cs#L162) 的一手教训 —— 反过来平台把这拍记成"任务被外部终止"。
3. **删除权在读侧**（★ 本轮唯一与直觉相反的一条）。① 段"收到尾"的判据是连续两轮非 `Connected`，而 **`Disconnecting` 也算非 `Connected`**（[`GracefulTeardown.cs:320-331`](file:///C:/Users/gold/source/repos/ClashUWP/ClashUWP/Vpn/GracefulTeardown.cs#L320)）⇒ UI 宣布"收干净"的那一刻，插件的 `Disconnect` 完全可能还没跑。UI 若在 `finally` 里抢删，就是把请求丢进时序缝里，症状与本篇要修的 bug 一模一样，而且第二次点时台上已没有会话，连"再等一次 `Disconnect`"的机会都没有。
   ⇒ 读的人删；没人读就靠 TTL 自然失效。

### 9.4 线程与日志（官方限制的落点）

- `Disconnect` 跑在平台回调线程上，而 `ExitIfHeadless` 要读 `Window.Current` / `Application.Current`（线程亲和），官方对 `CoreApplication.Exit` 又明写「Don't call this method from within an activation event handler」（§二 8、§7.7）⇒ 一律经 `CoreApplication.MainView.Dispatcher.RunAsync` 回主线程。取不到调度器就留一行 `Warn` 退回"交给平台回收"（＝改动前行为），**绝不**在回调线程上硬调。
- ★ 本仓此前 `Dispatcher` 零命中（`grep -rn "Dispatcher" ClashUWP --include=*.cs` 无结果）⇒ 这是第一处跨线程调度；`MainView` / `Dispatcher` / `RunAsync` 三个成员的投影可用性由主工程编译通过背书，不是按命名空间猜的。
- `RollingLog.Flush(500)` 排在 `Exit` 之前。`RollingLog` 注释禁的是"还在转数据的通道里 Flush"；此处 `channel.Stop()` 已完成、deferral 已 `Complete`，这条隧道不再有下一个包 ⇒ 用一次有界等待换"宿主到底有没有自己退过"这行查得到的事实。

### 9.5 验证

| 判据 | 结果 |
|---|---|
| 离线夹具 `dotnet run --project Tools/YamlShapeTest` | **ALL OFFLINE TESTS PASSED**：新增 10 条数据层判据 + 5 条源码顺序闸（含与入口形状无关的那条 `pid == Environment.ProcessId` 旧守卫） |
| 主工程编译（VS 18 MSBuild，`-t:Build -p:Configuration=Debug -p:Platform=x64`） | 0 error 0 warning；产物 mtime 已刷（`bin/x64/Debug/…/ClashUWP.dll`，2026-11-11 02:00:36）⇒ 新文件确实进了编译 |
| 真机「断开并完全退出」→ 宿主 pid 真消失 | **未验**（要一次真实会话 + 一次真实点按钮）。取证看 `plugin.log` 那一行 `收到「为安装更新退出」请求：宿主主动退出 pid=…` |

### 9.6 这条改动**没有**覆盖的（逐条记账，别当成已修）

1. **第二次点仍救不回来**：宿主已挂起且台上没有会话时，① 直接按"已断开"处理 ⇒ 插件侧没有任何代码在跑 ⇒ 请求无人消费 ⇒ ③ 继续判 `Alive`。这一格只有 §五 B（判据换成"会话已收干净 + 宿主挂起 + 本包 `UpdateWhileInUse=defer` ⇒ 下次激活注册"，并放行界面退出）能修。
2. **旧版宿主读不懂这份文件**：进程还活着但跑的是上一版二进制时，请求对它不存在。`defer` 语义不受影响，但"点一次必成"不成立。
3. **`Exit` 到进程真没之间取决于主线程消息泵**：③ 段 10 s 轮询正常够用；主线程若被卡住仍会读回 `Alive` —— 届时 `plugin.log` 里那行 Warn 能分清"没收到请求"与"收到了没退成"。
4. §五 **B**（诚实判据）、**C**（`IsPackageRegistrationPending`）、候选 **D**（`TerminateProcess`）与 **8.5**（`ServicingComplete`）全部仍未做。
5. **版本号没动**（仍 `1.0.158.0`）⇒ 本机装的还是旧包，本改动要重装才生效；重装本身走 §四 的 `defer` 路径，属部署动作，按 `AGENTS.md` 第 2 条由哥哥在 VS 里点。
