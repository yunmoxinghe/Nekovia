# 63 · 1.0.122：状态通知的点击改走协议激活回前台 / 订阅自动更新对齐 Clash Verge（连着 VPN 也照样更新）

> 版本：`Package.appxmanifest` `1.0.121.0 → 1.0.122.0`。
> 触发：用户口径「点击通知时唤起的不是前台ui，联网搜索最佳修复方案，另外，自动更新订阅支持一下连接状态更新」，
>   第二问（"支持连接状态更新"要哪种语义）得到「跟随clash verge行为」。
> ★ **证据状态（写这份文档时的实情）**：
>   - §一 的取证链**全部来自装机实物**（本机 1.0.121 的 `wpndatabase.db` + `logs/app.log`），不靠推断。
>     ★★★【2026-10-31 第四次核实】**这句已不成立**：§1.1 只有"存库 XML 那两行"是读出来的实物；
>     "⇒ 点击落在无头 `!VpnHost` 入口"是推断且被时间线证伪（`!VpnHost` 1.0.106 才有，症状 1.0.81 就报）；
>     §1.2 那两次"冷起"也不是点击进程（是手动重开的前台，且它们有 `已订阅` 行 ⇒ XAML 是初始化好的）。
>     ⇒ 本批修法的性质从"根因修复"改记为"**已装机验证有效的解**"，旧症状真因仍未定（§六 第 1b 行）。
>   - §三 的**前提已在本机单独验过**（2026-10-25 20:03/20:09 两次 `clashuwp://open` 激活）——
>     那一遍装的是**旧版 1.0.121**，验的是"协议激活这条路本身带回不回前台 UI"，与我的改动无关。
>   - §三 的**修法本身（1.0.122）未装机**：通知真的点了能回前台、按钮真的能断开，
>     都还在 §六 那张表上挂着"未验"。
>   - §四 的口径来自**现读 Clash Verge 源码**（文件:行在下面逐条写着），
>     离线夹具把新判据钉死了（`Tools/YamlShapeTest` 全绿）；**连着隧道到点真的更新了一次**未验。

---

## 一、症状与取证链：点击状态通知，唤起的不是前台 UI

### 1.1 装机实物：那条通知的 XML 长什么样

从 `%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db` 里读出的**本机实际存着的那条**
（`tr -d '\000'` 去掉 UTF-16 的 NUL 后 grep；这是 1.0.81 设计、一直装到 1.0.121 的形态）：

```xml
<toast launch="action=viewMainWindow">
  <visual><binding template="ToastGeneric">
    <text>{statusTitle}</text><text>{statusRate}</text><text>{statusTotal}</text>
  </binding></visual>
  <actions><action content="断开连接" activationType="foreground" arg…
```

两条事实，都是**读出来的**不是推测的：

1. **根元素只有 `launch`，没有 `activationType`** ⇒ 官方那张表写得很死：按钮的
   `ActivationType` **默认为前台**，正文同理。所以点正文 = **前台激活"引发这条通知的那个 AUMID"**。
2. **那枚按钮明写了 `activationType="foreground"`**，`arguments` 是自定义串
   （`action=…` / `disconnect`），要应用自己在激活参数里认。

而引发这条通知的进程是**插件宿主**（`StatusToast.Start` 只在 VPN 插件侧跑）。
从 1.0.106 起宿主挂在**第二个** `<Application Id="VpnHost">` 上（`AppListEntry="none"`，
`D:\fluentapps\repos\ClashUWP\ClashUWP\Package.appxmanifest:233`），
⇒ `CreateToastNotifier()` 拿到的是 `…!VpnHost` 这个 AUMID，
点击的默认前台激活去的就是**那个无头入口**。

同一个库里 `!App` 与 `!VpnHost` **两条都注册着**（`app:immersive`，日期都到 2026-10-25），
这一条只证明"两个入口都能收通知"，不证明点击落到了哪一个 —— 所以下面用日志判。

★★★【2026-10-31 第三次核实：**上面"⇒ 落点=无头 `!VpnHost`"这一步是推断，且被时间线证伪**】
本节只有前两行"读出来的事实"站得住（XML 只有 `launch`、按钮明写 `foreground` ⇒ 点正文/按钮 = **前台激活**）。
从"引发进程是插件宿主"跳到"前台激活就落在 `!VpnHost` 那个进程/入口"中间**隔着三个没验的环节**：
① `CreateToastNotifier()` 无参重载在任务宿主里到底解析成哪个 AUMID —— 从未读到运行时实物；
② "前台激活引发它的那个 AUMID"这句官方口径只到 **AUMID 字符串**层面，**没有**说过
  "激活就把那个次级入口当作前台应用起进程"；
③ 最关键的一条**时间线反证**：`<Application Id="VpnHost">` 是 **1.0.106** 才加进清单的
  （`git log -S'Id="VpnHost"' -- ClashUWP/Package.appxmanifest` → 唯一命中 `8ae2ffb` 2026-10-24，
   清单注释原文："VPN 插件后台任务的声明【1.0.106 起挪到下面第二个 Application 入口 VpnHost】"）；
  而"点通知唤不起前台 UI"这个症状**最早在 1.0.81 就写进了代码注释**（`7a977bb:App.cs:460`
  "★【1.0.81】把主窗口带到前台：Toast 点击时调用"），1.0.77~1.0.105 整段时期清单里
  **只有 `!App` 一个入口** ⇒ 那个时期不可能存在"落到 `!VpnHost`"这回事。
  ⇒ 本节的因果版应写成：**旧版症状的落点未知**，`!VpnHost` 只是"1.0.106 之后多出来的一个可能去向"，
  而 §1.2 那两条实物日志（1.0.121，双入口时期）显示的进程形状**是完整前台 XAML 启动**（有 `已订阅` 行），
  既不是无头宿主形状（那形状连 `已订阅` 都没有），也不是激活形状（没有 `激活 kind=` / `toast` 行）——
  **三种候选里一个都没命中**，所以旧症状的真因**仍未定**，本批"改走协议激活 + 显式绑 `!App`"
  的实际性质是**一条已装机验证有效的修法**（§六 第 4 行真人点到），不是"已证死的根因修复"。

### 1.2 ~~装机实物：点击时刻的日志里**没有任何激活分发**~~（★ 2026-10-31 判定：本节记录的两次"冷起"是手动重开的前台进程，不是点击进程 —— 实物保留，结论挪到本节末尾的订正表）

`app.log` 里用户点通知的两个时刻，各冷起了一个进程，而**整条启动里没有一行 `激活 kind=`**：

```
19:17:44.202 pid=3316 app 启动 version=…/1.0.121.0 pid=3316
19:17:44.767 pid=3316 protocol 已订阅 CoreApplicationView.Activated
19:17:44.875 pid=3316 health-arm 武装健康哨兵（认领模式：会话非本前台发起）
19:18:01.038 pid=3316 lifecycle Suspending            ← 16.8 秒后被挂起，全程没有窗口
19:24:29.092 pid=4612 app 启动 …                      ← 第二次点击，同一形状
19:24:29.594 pid=4612 protocol 已订阅 CoreApplicationView.Activated
19:26:46.767 pid=4612 lifecycle Suspending
```

反面证据也要如实记：`UserClick` 这个 `ToastDismissedReason` 在
`app.log` / `app.log.1` / `app.log.2` / `plugin.log` / `plugin.log.1` **五个文件里一次都没有**
（`grep -c` 全为 0），出现过的只有 `TimedOut` / `UserCanceled` / `ApplicationHidden`。
★【2026-10-26 订正】这半句**不是证据**，本段当时把它当反面证据记是记错了：装机 1.0.123 后
  拿真人点击做 §六 第 4 行那一手时，点击之后 `app.log` / `plugin.log` 里**同样一行点击回调都没有**
  （只有 `update:NotificationNotFound` 和 `dismissed:TimedOut`，见 §六 第 9 行）。
  ⇒ 正文点击走协议激活时平台根本不给 `Dismissed` 回调，"零 `UserClick`" 在**修好和没修两种情况下都会成立**
  ⇒ 结构上分不开这两种情况，所以它既不能支持也不能反对任何结论。本段真正有效的只有"整条启动里
  零行 `激活 kind=` + 全程没有窗口"那一条。
  ★【2026-10-31 再订正】连这句剩下的"那一条"也不成立 —— 见本节末尾的核实订正：那两个进程是
  手动重开的前台，"零激活行"恰是正常 Launch 打开的形状。

⇒ 用户看到的"点了没反应（前台 UI 没起来）"在日志里的形状是：
**起了一个进程，跑了完整的应用启动，从没收到任何激活事件，然后被挂起。**

★★★【2026-10-31 核实订正：本节那两次"冷起"**不是点击进程**，上面这条形状归因整段作废】
重读同日 Docs/62 §六 表（第 439/441 行）时它就写明了 pid 3316 的因果 —— **前台被关掉又重开
（6368 → 3316）**，且本段引的 `health-arm 认领模式` 那行只可能由 **MainComponent 的 3 秒轮询**
喂出（`ProfileGate.AdoptLiveSession` → `VpnSession.AdoptLiveSessionIfUnprotected`，前台路径），
`health-precheck 第 1 次读状态=Connected` 同理 ⇒ 那两次"冷起"的外壳是建好的、UI 在跑。
2026-10-31 在同机同版（1.0.140）把"打开程序的三种形状"重新实测，判别器从此钉死：

| 形状 | 一手实物（2026-10-31） | 判别器 |
| --- | --- | --- |
| 正常 **Launch 打开**（`shell:AppsFolder\…!App`） | 22:43:21 pid 2488：`app 启动` → `protocol 已订阅 CoreApplicationView.Activated` → 对账/dump 行；**全程零行 `激活 kind=`**；`ApplicationFrameHost pid 9964` 上挂着真窗口 `MainWindowTitle=ClashUWP` | 冷 Launch **不派发** `OnActivated` —— "零激活行"是任何一次正常打开的形状，**不是**"点击落空"的证据 |
| **协议冷启动**（`clash://install-config` 导入） | 22:33:29 pid 14528：`激活 kind=Protocol`（.596）**在前**、`已订阅`（29.750）**在后**，中间夹 `外壳未建，补调 OnLaunched(null) 创建 UI` | 非 Launch 激活先进 `OnActivated`，外壳由它补建 |
| **无头宿主进程**（vpnClient 任务） | 22:33:56 pid 7516：`app 启动`（= `Main` 在这个进程里也跑了，逐字见 §1.2c 第 4 条）+ `bgtask 插件进程启动`（平台反复新建任务实例复用同进程）+ `lifecycle Suspending/Resuming`；**该时刻没有 `已订阅` ⇒ `OnLaunched` 尚未跑**，也没有任何 `激活 kind=` | ★【2026-10-31 第四次核实订正】原文写"任务宿主里 XAML 外壳与两条分发入口**都不存在**"—— **"不存在"过头**：`Main` 无条件跑到 `Application.Start(new App())` ⇒ XAML 层在、frame 在，**缺的只是内容树**；两条分发入口也**会**存在，只要该入口被前台化并收到一次 `Launch`（实物 = 同一 pid 在 22:43:10 的 `装配完成→已订阅`）。准确口径：**任务宿主出生时不收 `Launch` ⇒ 停在"有 XAML、无内容树"的空帧**。★【第三次核实限定，仍成立】这句**只描述这一形状本身**，它不是旧 toast 症状的根因（旧 XML 是 `foreground` 激活，不走任务入口，见 §1.2b 第 4 条）|
| **shell 激活无头入口** | `Start-Process explorer.exe 'shell:AppsFolder\…!VpnHost'`：系统不理会 —— 不起进程、日志零新增 | `!VpnHost` 没有用户侧的"打开"路径。★★★【2026-10-31 22:4x **当场反例，本行判据作废**】机器上当时有一个**活着**的 `!VpnHost` 任务宿主 pid 7516，于是出现了一个**带 `!VpnHost` DisplayName 的真实外壳窗口**（见本节末"现场反例"段）⇒ 原判据成立的条件是"该入口**没有在跑的进程**"，有进程时系统会**路由进活着的进程**而不是"无视" |

**★ 现场反例（2026-10-31 22:43 一手，只读未点）**：用户报"点通知中心的应用标题会开出一个没有 XAML 的空 CoreWindow，点内容才正常开 XAML"。
去现读机器状态，抓到的是这组实物：

```
Get-Process ClashUWP → pid 7516, MainWindowTitle=(空), StartTime 22:33:56        ← vpnClient 任务宿主
ApplicationFrameHost pid 9964 → MainWindowTitle="ClashUWP VPN 插件宿主"           ← !VpnHost 的清单 DisplayName
winapp ui list-windows → HWND 3080792: "ClashUWP VPN 插件宿主" (1222x960, foreground)
plugin.log 22:43:09.810 pid=7516 lifecycle Resuming（app 恢复）
plugin.log 22:43:10.173 pid=7516 protocol 已订阅 CoreApplicationView.Activated     ← 只有 OnLaunched 会打的行
plugin.log / app.log 22:4x 区间 零行 `激活 kind=` ⇒ 这一次进入是 Launch 形状，不是激活形状
winapp ui inspect --window 3080792 --depth 4 → 满树 XAML：
    Text "当前状态：Disconnected" / Button "连接 VPN" / Text "代理组 11 个　活动连接 0 条"
```

三条读数，各管一件事：
① **"无头入口不能有窗口"这条判据作废**（上表第四行）：`!VpnHost` 名下真的挂着一个 1222x960 的
   ApplicationFrameWindow，标题就是它的 DisplayName。原判据只在"该入口没有在跑的进程"时成立；
   有活进程时平台**路由进那个进程**，不是"无视"。
② **"空 CoreWindow"是这只帧的存量态，不是中间态**（★【2026-10-31 第四次核实订正】原文写成
   "最多 ~360 ms 的中间态"，把方向说反了）：宿主进程 22:33:56 出生时空帧就已经在
   （`Main` 无条件跑到 `Application.Start`，但没人给它派发 Launch，见 §1.2c 第 4 条），
   到 22:43:10 才第一次被填满 ⇒ **空窗可长期存在约 9 分钟**；
   `Resuming`（09.810）→ `已订阅`（10.173）那 363 ms 只是**从"被前台化"到"被填满"**的那一段，
   而它是否每次都会发生**未采证** ⇒ 用户报的"点标题开出一只空窗口"与"过一会儿里面有 UI"**两句可以同时为真**。
③ ★【2026-10-31 第四次核实：本条原文与 §1.2c 第 3 条自相矛盾，改掉】原文写"官方没有
   '点标题走一个入口、点正文走另一个入口'这种不对称"—— **不对称是真的，就是 §1.2c 第 3 条那两条路径**：
   正文/按钮由 toast 自己的 `launch`+`activationType` 决定（本包现写 `protocol` ⇒ 只能进声明了
   `uap:Protocol` 的 `!App`），属性区那一行的应用名**不看我们的 XML**、按**通知归属的 AUMID** 前台化。
   ⇒ 所以"标题与正文落到不同入口"在本包**结构上成立**，只是**还没被点击实物钉死**。
   ★★ 一处现读的张力要记着（别让 1c 白跑）：`22:34:00.403 plugin I toast 启动：… 发送器=
      8B8CC4F4.ClashUWP_4tjvwvefxrz66!App` ⇒ 1.0.123-B 已把归属显式绑到 **`!App`**，
      按上面那条模型**点标题也该前台化 `!App`**、而不是开出 `!VpnHost` 那只空帧。
      二者只有一方为真：要么"发送器字符串"不等于"通知中心属性区归属的 AUMID"（未证），
      要么那次空帧不是标题点击开的（Alt-Tab / 任务视图 / 先前那次前台化留下的存量帧）。
      ⇒ 1c 的三件实物现在加第 4 件：点标题时**frame 窗口的标题**是 `ClashUWP` 还是 `…插件宿主`
      —— 这一格直接把上面这个二选一判掉。
⇒ 要钉死这条观察，缺的是一次**可复现对照**（未做，列在 §六 第 1b 行旁边）：
   同一条通知分别只点组头（应用名）与只点正文，各留三件实物 ——
   (a) `激活 kind=` 有无；(b) `app.log` 还是 `plugin.log` 里出现 `已订阅`（= 哪个入口/哪个 pid 跑的）；
   (c) `winapp ui list-windows` 里 frame 窗口标题是 `ClashUWP` 还是 `ClashUWP VPN 插件宿主`。
   ★ 读法提醒：`MainWindowTitle` 为空 ≠ 无窗口（外壳窗口挂在 ApplicationFrameHost 名下，见 [[project-uia-testing-toolchain]]），
     这一格当年就是靠它把"宿主没窗口"读死的。

### 1.2c 【2026-10-31 重学：CoreWindow 与 XAML 是两层 —— 这一层才解释得动"点标题开空窗口 / 点正文开正常 UI"】

前面 §1.2b 把官方模型停在"`OnLaunched` / `OnActivated` 谁被调"这一层，**缺了下面这一层**，
所以解释不了用户报的那个不对称。补齐（全部逐字引官方）：

1. **分层** —— [使用 ApplicationView 显示多个视图](https://learn.microsoft.com/zh-cn/windows/uwp/ui-input/application-view)：
   "CoreApplicationView 把一个 **CoreWindow** 和一个 CoreDispatcher 组合在一起……
   同样地，**XAML 框架把 CoreWindow 包进一个 `Windows.UI.Xaml.Window` 对象**。"
   ⇒ `CoreWindow` 归 **view**（OS 给每个视图的窗口），`Window.Current` 归 **XAML 那层**，两者**各有各的生命周期**。
2. **"有窗口但没 XAML"是文档里的正常形状** —— [如何激活应用（DirectX 和 C++）](https://learn.microsoft.com/zh-cn/windows/uwp/gaming/how-to-activate-an-app-directx-and-cpp)：
   "应用启动时，**必须获取对应用的 CoreWindow 的引用**……通过调用 **CoreWindow::Activate** 激活主应用窗口"，
   代码注释"**Run() won't start until the CoreWindow is activated**"；
   [设置游戏项目](https://learn.microsoft.com/zh-cn/windows/uwp/gaming/tutorial--setting-up-the-games-infrastructure)
   给出 `IFrameworkView` 的顺序 `Initialize → Loaded → SetWindow(CoreWindow) → Activated → Run`
   ⇒ 一个 view 可以**已激活、有 frame、客户区空的**，只因为它那层跑的不是 XAML 那个 IFrameworkViewSource。
3. **两条路径的落点由不同东西决定**（这是不对称的本体）：
   · **正文/前台按钮** = 一次激活事件，目标由 **toast 自己的 `launch`/`activationType`** 决定；
     本包现在是 `activationType='protocol'` ⇒ 只能进声明了 `uap:Protocol` 的 **`!App`**
     （[负责处理 URI 激活](https://learn.microsoft.com/zh-cn/windows/apps/develop/launch/handle-uri-activation)：
     "应用仅接收包清单中列出的 URI 方案的激活事件"）⇒ 那里 XAML 那层在，
     `HandleActivation` 还会补外壳（`App.cs:392-396` 实物 `外壳未建，补调 OnLaunched(null) 创建 UI`）⇒ **有 UI**。
   · **属性区域那一行的应用名/图标** = 不是 `launch` 那条。
     [应用通知内容](https://learn.microsoft.com/zh-cn/windows/apps/develop/notifications/app-notifications/app-notifications-content)：
     "**从 Windows 11 开始，应用的名称和图标会显示在此区域中**……省略号菜单，允许用户快速禁用应用的通知或
     **转到应用的 Windows 设置页面**" ⇒ 它归的是**通知所归属的那个 AUMID**，
     动作是"把那个入口前台化"，**按 AUMID 走**、不看我们的协议声明。
4. ★★【2026-10-31 第四次核实：**本条原文写反了一半，现读代码订正**】
   原文说"`!VpnHost` 任务宿主**有 CoreWindow、没有 `Windows.UI.Xaml.Window`**"—— **后半句错**：
   `Main`（`App.cs:32-92`）是这个包**两个 `<Application>` 入口共用**的唯一 exe 入口，而且**无条件**跑到底：
   `RollingLog.Init(Role.App)` → `StartupProbe.Start()` → 订阅 `Suspending/Resuming/Exiting` →
   **`Windows.UI.Xaml.Application.Start(_ => new App())`**。
   ⇒ 宿主进程里 XAML 那一层**起来了**（我们的 `App` 就是 `Windows.UI.Xaml.Application` 的实例，
     `ApplicationFrameHost` 也确给它挂了一只标题为 `!VpnHost` 清单 DisplayName 的 frame）；
     缺的是**内容树** `Window.Current.Content`。
     ★ 措辞边界：`Window.Current` 本身**是否非 null 未直接实测** —— 我们的判据写成
       `Window.Current?.Content == null`，"窗口为 null"与"窗口在但内容为 null"两种情况**读不出区别**；
       但 22:43:10 那次 `base.OnLaunched` 干净地把内容树建在了**同一只 HWND 3080792** 上
       （inspect 满树 UI）⇒ 至少"到那一刻为止 XAML 那层可用"是实的。
     因为外壳**只在 `OnLaunched` 里建**（`:244-266`），而任务宿主**出生那 9 分钟里没有任何 `OnLaunched`
     形状的行**（无 `装配完成`/`已订阅`）⇒ 它没有收到过 `Launch` 派发；
     ★ "前台化=派发 Launch"这句**不等于**它对任何动作都成立 —— 那是 §1.2c 第 5 条里我踩过的未采路由。
   ★ 实物（22:33:56 那次出生，逐字）：
     `56.770 [app.log] pid=7516 app 启动`（= `Main` 在宿主进程里跑过）
     `56.878 [plugin.log] pid=7516 bgtask 插件进程启动`（= 同一 pid、108 ms 后 `VpnBackgroundTask.Run`
       进来，`RollingLog.Init(Role.Plugin)` 把**进程级** role 变量翻走）
     `56.894 [plugin.log] pid=7516 probe 启动探针完成`（= `Main` 里那条异步尾巴从此写进 plugin.log）
   ⇒ 空帧的**存量期是 9 分钟**（22:33:56 建好 → 22:43:10 才被填满），不是"中间态"。
5. ★★★【本条整段作废：它是我上一轮留到最后的一处因果幻觉】
   原文："外壳不补建是因为 `HandleActivation` 在非 Protocol 时早退（`App.cs:376-380` 在 `:392-396` 之前）"。
   ★★★★★【2026-10-31 第五次核实：**"整段作废"这句本身过头，本条升回"对症候选"，但理由要换**】
   用户贴来一份外部答案（要旨：*"CoreWindow 的激活与 XAML 内容初始化是两条独立路径；前台激活没人接住，
   系统就只做最基本的'显示窗口'"*）之后，重读下面三条"推翻"，发现其中两条是我自己写过头的：
   ① ~~"前台化一个入口派发的是 `Launch`"~~ —— **这一步从未采到**。我唯一的实物是"某次进入**形如 Launch**
      且把 view 填满了"（pid 7516，22:43:10），它只证明**派发真的会填满这个 view**，
      **不证明**"点通知标题那一下就是这个派发"。 ⇒ 由①推出的"早退结构性无关"**不成立**。
   ② ~~"全日志 `非协议激活，忽略` 零次出现 ⇒ 那条早退从未执行"~~ —— **这条论证是废的**：
      自订 hook（① 那条 `CoreApplicationView.Activated`）是**只在 `OnLaunched` 里装、且闸在进程级 static**，
      而 7516 在 22:43:10 之前**压根没装** ⇒ 那里根本没有 `HandleActivation` 的执行者。
      "零次出现"有两种读法（没有投递 / 有投递但没执行者），**我按对自己有利的那种读了**。
   ③ 仍然站住的只有一条：pid 7516 在 22:43:10 那遍是**真 Launch**（`diag 装配完成`←`MainComponent.cs:267`
      → `dump 清点完成`←`Diagnostics.cs:53` → `已订阅`，零 `激活 kind=`）⇒ 那次不是激活形状。
   ⇒ **重新定性**：那份外部答案的"盲区"层与第 4 条的"存量空帧"是**同一件事的两半** ——
     空帧（无内容树）是出生时就注定的，而"前台激活有没有被接住"决定它**会不会被填满**；
     我们代码里两半都有对应缺口：**(a) `EnsureActivationSubscribed` 的闸是进程级 static ⇒ 第二个/后建的
     view 永远没有自订 hook**；**(b) `HandleActivation` 只对 Protocol 补外壳，非协议前台激活只留一行
     `非协议激活，忽略` 就 return**（`:376-380` 在 `:392-396` 之前）。
   ⇒ **修法候选升回对症**（★ 上一轮我把它降级成"保险"，那句撤）：
     ① 补外壳提到 kind 判断**之前**（"任何前台激活，`Window.Current?.Content == null` 就先建外壳"）；
     ② 订阅改成**按 view**（遍历 `CoreApplication.IViews` 各挂一条，闸从进程级 static 换成 view 级集合）；
     ③ 无头宿主入口不该起 UI（`Main` 认出入口，`VpnHost` 不走 `Application.Start`）。
     ①②是低风险纯前台侧；③ 动入口形态，会连带臂 C 那条"宿主独立 pid"的装机判据一起重验。
   ★★ **仍然不能写成已证**：这三条哪一条才是用户那一次的实际成因，**只有点一次才知道**（§六 1c）。
   ⇒ **代码里真正的缺口换成这一条（现读，与症状直接对得上）**：
     `Main` 不区分入口 ⇒ 无头宿主进程**自带一只可见、可被前台化的空帧**（`AppListEntry="none"`
     只把它从开始菜单拿掉，不阻止前台化），且前台那套（`StartupProbe`、生命周期钩子、
     之后一旦被派发的 `OnLaunched`→完整 UI）都跑在插件宿主进程里。
     副产物一条：`EnsureActivationSubscribed` 用**进程级 static** `_activationSubscribed` 做闸，
     只把自订 hook 挂到**第一次跑 `OnLaunched` 的那个 view** ⇒ pid 7516 在 22:33:56~22:43:10 之间
     若被协议激活，① 那条自订 hook 还没装上，只剩 ② `OnActivated` override。

★ **边界（别把它读成已证）**：`HWND 3080792` 那只 frame 是**哪一次动作**造出来的，我**没采到**；
且同一 pid 7516 随后 `22:43:09.810 Resuming → 22:43:10.173 已订阅` 说明**它后来真跑了 XAML `OnLaunched`**，
inspect 到的是满树 UI。
★★【2026-10-31 第四次核实：本段末句的措辞按现读代码改掉】原文"**XAML 层**被补上"不准 ——
XAML 那一层（`Application`/`Window.Current`）从 `Main` 跑到 `Application.Start` 起就在了，
被补上的是**内容树** `Window.Current.Content`；而补它的动作**只有一种**：**平台给该入口派发 `Launch`**
（→ `OnLaunched` → `base.OnLaunched` 建 Reactor 外壳），**不是**"任何一条分发"：
协议/vpn 前台那两类激活走的是 `HandleActivation`，它在**已经活着**的 view 里只在前台化**目标入口**时才顺带触发。
⇒ 准确说法是"**那个入口的 view 可以长期停在'有 XAML、无内容树'的空帧，直到一次 `Launch` 派发把内容树建起来**"。
要闭合仍缺那两次对照点击（§六 第 1c 行，含新加的第 4 件实物）。

⇒ 本节旧证据把**对照组当成了实验组**（与 Docs/45 §九"读错对照组"同型）；"全程没有窗口"
在日志里本来就没有支撑，且与 `health-arm`/`health-precheck` 行方向相反，一并撤。
★★★【2026-10-31 第三次核实：**"本批结论不降级"这句要降级，下面①③整段作废**】
①/③ 靠的是"点击落在 `!VpnHost`"，而那是推断且被时间线证伪（见 §1.1 末的★★★块：
`!VpnHost` 入口 1.0.106 才有，症状 1.0.81 就报）⇒ **落点未知，不是 `!VpnHost`**。
更要紧的是：这两段一直把"旧症状 = XAML 没初始化"当被解释项，**而那正是本轮的因果幻觉本体** ——
上表第三行（无头宿主）与 §1.2 那两条 1.0.121 实物日志是**两种不同形状**，
1.0.121 那两条有 `protocol 已订阅` ⇒ 它们跑的**就是完整的前台 XAML/Reactor 启动**，
XAML 是初始化了的。**"点通知标题时 XAML 没初始化"这个前提本身没有实物支撑**，
它来自本会话顺着用户提问把"无头宿主形状"（真实存在，属于任务进程）错接成"点击进程的形状"。
⇒ 重新记账，现在**只有这些站得住**：
  A. 官方模型四句（见 §1.2b）：冷 Launch 只走 `OnLaunched`；正文/前台按钮点击走 `OnActivated`
     且此时 `OnLaunched` 不被调；后台激活走 `IBackgroundTask.Run`（**这条正好排除旧版**：
     旧 XML 明写 `foreground`，不是后台激活）；非启动激活要自己补外壳（官方样板如此）。
  B. 旧代码（1.0.81~1.0.121）**设计上会接** `ToastNotificationActivatedEventArgs`，
     且冷路径 `ActivateMainWindow()` 会补建外壳再 `Activate()`（`7a977bb:App.cs:463-490` 现读）。
  C. 已装机的实物判别器三形状（上表），以及"通知正文点击走协议激活时平台不给 `Dismissed` 回调"。
  D. **本批修法有效**：`activationType='protocol'` + 显式 `CreateToastNotifier(…!App)`
     ⇒ 1.0.123.0 真人点到正文与按钮都回前台（§六 第 4 行）。
  E. **旧症状的真因仍未定**，而且候选已经收窄成一个具体缺口：1.0.121 那两条日志的形状是
     "完整前台 Launch、**零 `激活 kind=` / 零 `toast` 行**、约 17 s / 2 min 后 `Suspending`"。
     按 A 的第二句，若点击真被当作前台激活投递，就该有 `激活 kind=ToastNotification`（旧代码
     第一行无条件记）；按官方口径又"不该调 `OnLaunched`" —— 那两条**既没激活行、又跑了 `OnLaunched`**，
     两个官方形状都不符 ⇒ 要么那次进程根本不是点击起的（回到"归因未证"），
     要么前台激活被路由成了别的东西。**这一步只能靠新实验定**（见 §六 新增未验行）。
★ 如实记（保留）：旧版点击**那一刻**的日志从未被采到（原始 `LocalState` 已随卸载重装删除）。

### 1.2b 【2026-10-31 联网重查 UWP 生命周期模型：本轮所有说法逐字对官方页重验】

用户质疑"上下文完全错误"后重抓官方原文（中文页，逐字），四条各自落实如下。

1. **冷 Launch 只走 `OnLaunched`** —— [app-lifecycle]："**启动应用时调用 OnLaunched** 方法。
   它传递了 LaunchActivatedEventArgs 参数"；[Application.OnActivated] Remarks：
   "在通过常规启动以外的某种方式激活应用程序时调用"＋"例如，当用户正常（点击应用磁贴）
   启动应用时，**仅调用 OnLaunched 方法**"
   ⇒ 上表第一行"零激活行"是规范行为，本条**成立**（与上表一致，不改）。
2. **点通知正文/标题 = `OnActivated`，冷启动也一样，且 `OnLaunched` 不会被调** ——
   [app-notifications-uwp] 逐字："当用户单击您的通知（或具有前台激活功能的通知按钮）时，
   应用的 `OnActivated` 方法将被调用。**`OnLaunched` 不调用通知激活**，即使应用已关闭且首次启动。
   我们建议将 `OnLaunched` 和 `OnActivated` 组合成一个共享的初始化方法。"
   ⇒ 本条**成立**；另注意"标题不是独立点击目标"——正文（含标题行）是一个整体命中区，
   官方 `ActivationKind.ToastNotification`(1010) 的措辞就是"点击 Toast 通知的**正文**或在
   Toast 通知中执行操作"，所以"点标题 vs 点正文"在平台侧**没有两种形状**，只有一种。
3. **非启动激活时框架不替你建外壳** —— 同一页 C#/C++ 样板的 `OnActivated` 里显式写着
   `if (rootFrame?.Content == null) { rootFrame?.Navigate(typeof(MainPage)); }`
   `Window.Current.Activate();`
   ⇒ 官方口径就是"这条路上 UI 要自己补建"，我们的 `外壳未建，补调 OnLaunched(null)`
   是与官方同型的做法，不是绕路；本条把原来"靠实测推断"升级为**有原文背书**。
4. ★★★ **本条修正本轮第二处因果幻觉：`OnBackgroundActivated`/`Run` 这条入口事实，
   解释不了旧症状，别把它当根因。**
   [create-and-register-an-inproc-background-task]："对于进程内后台活动……默认入口点，
   这是应用程序对象上名为 **OnBackgroundActivated()** 的新受保护方法"；进程外任务的入口是
   [create-and-register-a-background-task] 的 `IBackgroundTask.Run(IBackgroundTaskInstance)`。
   这两句只描述**后台任务激活**那条路（以及 `activationType='background'` 的通知按钮 ——
   [send-local-toast-cpp-uwp]："当您在通知上指定背景启用时，将会执行背景工作，而不是启用前景 app"）。
   而 §1.1 读出来的实物是旧 XML 明写 `activationType='foreground'` ⇒ **旧版点击从来就不走任务入口这条路**，
   "任务宿主的入口是 `Run`" 对旧症状**无关**，只能用来解释"为什么无头宿主进程里永远长不出窗口"
   （上表第三行那个形状本身）。本节此前把它写成"所以旧代码接不住/落点在 `!VpnHost`"的支撑，
   是把**两条不同的分发链叠成了一条** ⇒ 撤。

⇒ **本轮的因果幻觉本体与更正**：我（在追问"点通知标题为什么没初始化 XAML"时）
   顺着问题本身，把上表第三行"无头宿主没有 XAML 外壳"这个**真实事实**，接到了"点击进程"上，
   造出一条"点击 → 落 `!VpnHost` → 任务宿主没有 `OnActivated` 入口 → XAML 没初始化"的链条。
   它有三处断裂：(a) 落点未证（§1.1 末★★★，且时间线反证：1.0.81 时清单只有一个入口）；
   (b) 旧 XML 是 `foreground`，走的不是后台任务那条入口（本条 4）；
   (c) 唯一与"点击"沾过边的实物日志（1.0.121 那两条）形状是 `app 启动 → 已订阅 → health-arm → Suspending`，
       **`已订阅` 这一行本身就是 XAML/Reactor 已经初始化**的证据 ⇒ 被解释项不成立。
   ⇒ 现在的诚实口径：**旧症状（点通知回不到前台 UI）真因未定**；
   本批修法（协议激活 + 显式绑 `!App`）是**装机验证有效的解**，不必依赖根因才能成立。

**参考（2026-10-31 抓取的官方页，逐字引用出处）**
- [通用 Windows 平台（UWP）应用程序生命周期](https://learn.microsoft.com/zh-cn/windows/uwp/launch-resume/app-lifecycle)
- [Application.OnActivated](https://learn.microsoft.com/zh-cn/uwp/api/windows.ui.xaml.application.onactivated?view=winrt-26100)
- [ActivationKind](https://learn.microsoft.com/zh-cn/uwp/api/windows.applicationmodel.activation.activationkind?view=winrt-26100)
- [将应用通知与 UWP 应用配合使用](https://learn.microsoft.com/zh-cn/windows/uwp/develop/app-notifications-uwp)
- [ToastNotification 类（"UWP 应用程序应使用 OnActivated 来处理 Toast 激活"）](https://learn.microsoft.com/zh-cn/uwp/api/windows.ui.notifications.toastnotification?view=winrt-10240)
- [负责处理 URI 激活（"在 UWP 应用中，OnActivated 事件处理程序接收所有激活事件"）](https://learn.microsoft.com/zh-cn/windows/apps/develop/launch/handle-uri-activation)
- [创建和注册进程内后台任务（OnBackgroundActivated）](https://learn.microsoft.com/zh-cn/windows/uwp/launch-resume/create-and-register-an-inproc-background-task)
- [创建和注册进程外后台任务（IBackgroundTask.Run）](https://learn.microsoft.com/en-us/windows/uwp/launch-resume/create-and-register-a-background-task)
- [后台任务指南](https://learn.microsoft.com/zh-cn/windows/uwp/launch-resume/guidelines-for-background-tasks)
- [从 UWP 到 WinUI 3 迁移的应用通知（UWP 前台激活入口 = OnActivated）](https://learn.microsoft.com/zh-cn/windows/apps/windows-app-sdk/migrate-to-windows-app-sdk/guides/toast-notifications)

### 1.3 为什么 1.0.81 那套写法必然落空（三条各自独立成立）

1. `launch="action=viewMainWindow"` 要靠 `ToastNotificationActivationInfo`
   （`args.Kind == ToastNotification`）才读得到。实测**这条激活从未到达过任何处理口**：
   `HandleActivation` 第一行就无条件记 `激活 kind=…`（`App.cs:343`），而 §1.2 那两次冷起
   一行都没有 ⇒ override 与自订 hook 两条都没被喂到。
   ★【2026-10-31 订正】"**实测**从未到达"这句的证据被撤 —— §1.2 那两次"冷起"现读是手动重开的
   前台进程（正常 Launch 本来就没有激活行），点击那一刻的宿主日志从未采到。
   而且本节旧句"即使喂到 `kind=ToastNotification`，旧代码也接不住"**同样错了**：
   现读 `7a977bb:App.cs:321-348`，1.0.81~1.0.121 的 `OnActivated` 开头有专门的 toast 分支，
   `ActivateMainWindow()`（`:463-490`）连"外壳没建就补建"都写了 —— 旧代码**设计上是想接住的**。
   本条真正站得住的是：这条接收链的前置条件在点击落点上不成立 ——
   (a) 它要求 `!VpnHost` 那个进程里有活着的 XAML Application 被平台喂激活：宿主实测连
       `OnLaunched` 都不跑（§1.2 订正表第三行），`OnActivated` 是否会被喂进任务宿主**未采到**；
   (b) 即便喂到并走了补建支，产出的是 `!VpnHost` 名下的新窗口 —— ③ 的"另一个入口、另一个 pid"
       问题原样存在，用户要的前台 UI 还是起不来。
   ⇒ 落点改成协议的理由从"接不住"修正为"**根本不会在那个入口里长出你要的窗口**"。
   ★【2026-10-31 §1.2b 再收敛】上面 (a) 里"`OnActivated` 是否会被喂进任务宿主未采到"
   按官方口径**降级为不需要采**：后台任务的入口是 `IBackgroundTask.Run` / 进程内
   `OnBackgroundActivated()`（§1.2b 第 4 条），与 XAML `Application.OnActivated` 不是同一条链
   ⇒ 本条所有"接不住 / 喂到 / 从未到达处理口"的措辞统一读作"**入口不同**"，
   不再依赖那次未采到的投递日志。
   ★★★【2026-10-31 第四次核实：**上面这条"降级为不需要采"是我今天自己加的，作废**】
   它犯了两件事：① 把"旧点击落在无头 `!VpnHost`"当已证 —— 现读时间线（§1.1 末★★★）
   `!VpnHost` 入口 1.0.106 才有、症状 1.0.81 就报，旧版大部分时期清单只有 `!App` 一个入口；
   ② 用"任务宿主的入口是 `Run`"去解释 `activationType='foreground'` 的点击 —— 那是两条不同分发链
   （§1.2b 第 4 条）。⇒ 本条 (a)(b) 里所有以 `!VpnHost` 为主语的推论一起按"未证"重记，
   **旧症状真因仍未定**，需要补的实验在 §六 第 1b 行；本批改协议激活的理由退回
   "**这条已装机验证实测能带回前台 UI**"（第 4 行），而不是"绕开了一个已证死的根因"。
   ★ 但不要把它读成"`OnActivated` 从不分发"：§3.3 证明**协议冷启动**时它确实被调到了
     （`激活 kind=Protocol` 出现在我们自己订阅 `CoreApplicationView.Activated` 之前；
     2026-10-31 pid 14528 同版又复现了一遍）。
     1.0.53 那句"Reactor 那条启动路径没有分发出口"记的是**当时的观察范围**（协议那条）。
     ★【2026-10-31 再订正】原句"toast 的默认前台激活没有出口"按现读只能说到**宿主进程没有
     任何 XAML 分发出口**（它连 `OnLaunched` 都不跑）；至于点击会不会把 `OnActivated(ToastNotification)`
     递进宿主进程，是 §1.2 订正里那条**未测空格** —— 两种情况的终点一样：外壳没建、UI 不在那个进程里。
2. `hintAfterActivationBehavior="pendingUpdate"` 救不了它：官方原话 ——
   "**这仅适用于具有 `ActivationType` 属于 `Background` 的按钮**"。
   ★ 订正（对着 Docs/34 原文核过，不凭记忆）：Docs/34 第 13/83 行写的是
     "`activationType='foreground'` + `hintAfterActivationBehavior='pendingUpdate'`……
     按钮点击触发前台激活（App.OnActivated 会被调用）"。
     这两处前提**都不成立**：pendingUpdate 要的是**后台**激活按钮
     （Docs/34 第 213 行自己引的那句就写着"应立即从**后台任务**更新该通知"，
     却把按钮写成了 `foreground` —— 同一段里引用和实现是矛盾的，当时没看出来），
     而 `OnActivated` 也从未因这条通知被调用过（§1.2 的零分发就是证据）。
     ★【2026-10-31 订正】括号里这条证据已作废（见 §1.2 末订正）；但本条不靠它 ——
     pendingUpdate 只服务后台激活按钮，这一半是官方原文，独立成立。
     ⇒ 1.0.122 把这个 hint 整个删掉，不再依赖它。
3. 无头入口被前台激活不会建窗口：`ReactorApplication.OnLaunched` 才是唯一建外壳的地方，
   而它没被调（这正是 §三 那条兜底要解决的问题）。
   ★【2026-10-31 升格为实测】"宿主进程不跑 OnLaunched"由推断变成同版重测：22:33:56 pid 7516
   的宿主日志只有 `bgtask`/`lifecycle` 行、没有只有 `OnLaunched` 才会打的 `已订阅` 行；
   且 `shell:AppsFolder\…!VpnHost` 被系统直接无视（不起进程、零日志）—— 见 §1.2 订正表。
   ★★★【2026-10-31 第四次核实限定】**本条只证"任务宿主那个进程长不出窗口"，不证"旧点击落在那儿"**。
   标题"1.0.81 那套写法必然落空（三条各自独立成立）"按现读要降为"**三条都只在'点击落到无头入口'
   这个未证前提下才成立**"——1.0.81~1.0.105 清单里根本没有第二个入口（§1.1 末★★★的时间线反证），
   所以本小节整段的"必然"二字作废，改读作"若落在无头入口则会落空"。
   旧代码真正的已知缺陷只剩一条**与入口无关**的：`hintAfterActivationBehavior='pendingUpdate'`
   挂在前台按钮上（本小节第 2 条的前半，官方原文独立成立）。

---

## 二、官方口径（联网查证，逐条可点）

| 结论 | 出处 |
| --- | --- |
| Toast 根元素有 `Launch`（"Toast 激活应用程序时传递给应用程序的字符串"）与 `ActivationType`（"**指定当用户单击此 Toast 正文时将使用的激活类型**"）两个独立属性 | [Toast 内容架构](https://learn.microsoft.com/zh-cn/windows/apps/develop/notifications/app-notifications/toast-schema) |
| 按钮 `ActivationType` 的默认值是**前台**（"控制单击时此按钮将使用的激活类型。**默认为前台**"） | 同上 |
| 同一张表里 `ProtocolActivationTargetApplicationPfn` 的说明证实 `ToastActivationType.Protocol` 是**按协议 URI 激活**（"如果使用 `ToastActivationType.Protocol`，您可以选择指定目标 PFN，这样即使有多个应用程序注册处理同一协议的 URI，也始终会启动您所需的应用程序"）—— 本包只有一个候选，不需要 PFN | 同上 |
| `pendingUpdate` 只对 **`ActivationType=Background`** 的按钮生效（"请注意，这仅适用于具有 `ActivationType` 属于 `Background` 的按钮"） | [Toast提示：更新激活挂起](https://learn.microsoft.com/zh-cn/windows/apps/develop/notifications/app-notifications/toast-pending-update?tabs=builder-syntax) |
| 协议激活的语义是"应用启动 URI，其方案名称此应用注册为处理"；**应用仅接收包清单中列出的 URI 方案**的激活事件 ⇒ 由 `<Application>` 上声明的 `uap:Protocol` 决定谁收到 | [ExtendedActivationKind](https://learn.microsoft.com/zh-cn/windows/windows-app-sdk/api/winrt/microsoft.windows.applifecycle.extendedactivationkind?view=windows-app-sdk-1.2) · [负责处理 URI 激活](https://learn.microsoft.com/zh-cn/windows/uwp/launch-resume/handle-uri-activation/) |
| UWP 里 `OnActivated` 收所有激活事件、`Kind` 判类型；WinUI 侧也可用 `AppInstance.GetActivatedEventArgs()` 读激活参数 | [负责处理 URI 激活](https://learn.microsoft.com/zh-cn/windows/apps/develop/launch/handle-uri-activation) |
| ★【2026-10-31 补】`ActivationKind` 表逐字原文：`ToastNotification`（1010）"**当用户点击 Toast 通知的正文或在 Toast 通知中执行操作时，应用已激活**"；`Launch`（0）"用户启动应用或点击内容磁贴" ⇒ 正文点击与正常打开是**两种互斥的激活种类**，分别走 `OnActivated` 与 `OnLaunched` | [ActivationKind 枚举](https://learn.microsoft.com/zh-cn/uwp/api/windows.applicationmodel.activation.activationkind?view=winrt-26100) |
| ★【2026-10-31 补】生命周期页原文："**启动应用时调用 OnLaunched**"；"与用户启动相比，应用可由系统激活……可能由合约（如共享协定）激活。或者，可以激活它以处理自定义 URI 协议或……文件"，由 `OnActivated`/专用 override 处理 ⇒ "正常打开只有 `OnLaunched` 链、零 `激活 kind=` 行"是官方形状，不是异常 | [UWP 应用程序生命周期](https://learn.microsoft.com/zh-cn/windows/uwp/launch-resume/app-lifecycle) |
| ★【2026-10-31 补 · 本轮关键】通知激活的官方一句："当用户单击您的通知（或具有前台激活功能的通知按钮）时，应用的 `OnActivated` 方法将被调用。**`OnLaunched` 不调用通知激活，即使应用已关闭且首次启动**。我们建议将 `OnLaunched` 和 `OnActivated` 组合成一个共享的初始化方法。" 同页 C#/C++ 样板在 `OnActivated` 里**自己补外壳**（`if (rootFrame?.Content == null) rootFrame?.Navigate(...)` + `Window.Current.Activate()`）⇒ 非启动激活不建 UI 是官方预期，得自己补 | [将应用通知与 UWP 应用配合使用](https://learn.microsoft.com/zh-cn/windows/uwp/develop/app-notifications-uwp) · [从 C++ UWP 应用发送本地 app 通知](https://learn.microsoft.com/zh-cn/windows/apps/develop/notifications/app-notifications/send-local-toast-cpp-uwp?tabs=builder-syntax) |
| ★【2026-10-31 补 · 用来**排除**一条错误归因】"当您在通知上指定**背景启用**时（或在通知内的按钮上），将会执行背景工作，而不是启用前景 app"；后台任务自己的入口是 `IBackgroundTask.Run`（进程外）/ `OnBackgroundActivated()`（进程内） ⇒ 旧 XML 明写 `activationType='foreground'`，**从来不经过任务入口那条链**，所以"任务宿主没有 `OnActivated`"不能当旧症状的根因 | [从 C++ UWP 应用发送本地 app 通知](https://learn.microsoft.com/zh-cn/windows/apps/develop/notifications/app-notifications/send-local-toast-cpp-uwp?tabs=builder-syntax) · [创建和注册进程内后台任务](https://learn.microsoft.com/zh-cn/windows/uwp/launch-resume/create-and-register-an-inproc-background-task) · [从 UWP 到 WinUI 3 迁移的应用通知（"后台激活入口：作为后台任务单独处理"）](https://learn.microsoft.com/zh-cn/windows/apps/windows-app-sdk/migrate-to-windows-app-sdk/guides/toast-notifications) |

★ 两条 Learn 页面在 `en-us` 路径下 404、只有 `zh-cn` 可取（本文引的是 `zh-cn` 原文）；
  引用一律以搜索返回的原文片段为准，没有凭记忆改写。

---

## 三、修法：正文与按钮都写 `activationType='protocol'`

### 3.1 为什么是协议激活，而不是别的三条路

| 备选 | 为什么不走 |
| --- | --- |
| 把 `uap:Protocol` 也声明到 `VpnHost` 上 | 两个入口声明同一 scheme 会把"谁收到"变成系统选择，等于把一条**已被装机证明可用**的通道（`App` 的协议导入）搞成变量；而通知需要的恰恰是确定性。 |
| 改回 `foreground` + 读 `ToastNotificationActivationInfo` | 前台激活去的还是**引发通知的那个 AUMID**（`!VpnHost`，无头），换个 args 类型不会让它长出窗口。 |
| 按钮走 `background` 后台任务 + `pendingUpdate` | 能成立（官方语义就在），但要把"断开 VPN"塞进 `windows.backgroundTasks` 执行环境，而那条通道现在归 `vpnClient` 任务用；本批只是修"点了回不回前台"，不值得为它新增一个后台任务身份。 |
| **协议激活（选定）** | OS **按 URI** 解析到声明该 scheme 的 `<Application Id="App">`，与"通知由哪个 AUMID 引发"完全解耦；而这条分发路径是本仓**唯一被装机证明会触发**的那条（§3.3 当场又验了一次）。 |

### 3.2 改了什么（代码）

`ClashUWP/Vpn/StatusToast.cs:738` 的 `StatusXml()`：

```csharp
"<toast launch='clashuwp://open' activationType='protocol'>" + … +
  "<actions>" +
    $"<action content='断开连接' activationType='protocol' arguments='clashuwp://disconnect?n={_nonce}'/>" +
```
（同时删掉了 1.0.81 那个 `hintAfterActivationBehavior='pendingUpdate'` —— 依据见 §1.3 第 2 条。）

`ClashUWP/App.cs:422` 在 `SubscriptionProtocol.TryParse(raw)` **之前**分流：

```csharp
var act = SubscriptionProtocol.TryParseAppAction(raw);
if (act != null) { HandleAppAction(act.Value); return; }
```
`HandleAppAction`（`App.cs:493`）先 `ActivateMainWindow()`，`disconnect` 再走
`DisconnectFromActivationAsync`（`App.cs:509`）。
★ 顺序是硬要求：`TryParse` 认不出 `clashuwp://open`，会回"clashuwp:// 里没有 url 参数"
  然后**整条返回**（§3.3 那份实物就是这句话），动作永远轮不到。

`ClashUWP/Backend/SubscriptionProtocol.cs:128` 新增 `TryParseAppAction`：
只认 `clashuwp://` 的 `open` / `disconnect` 两个词；**带 `url`/`u` 参数的一律不当动作**（留给导入）。

### 3.3 ★ 前提已在本机单独验过（装的是旧版 1.0.121）

修法成立与否有个前置问题：**协议激活到底带不带回前台 UI？** 这一条不需要新包就能验，
所以我先拿现装的 1.0.121 验了（20:03:26、20:09:37 各一次 `Start-Process clashuwp://open`）：

```
20:03:26.607 pid=8840  app 启动 version=…/1.0.121.0
20:03:27.448 pid=8840  protocol 激活 kind=Protocol argsType=…ProtocolActivatedEventArgs
20:03:27.449 pid=8840  protocol 外壳未建，补调 OnLaunched(null) 创建 UI
20:03:27.728 reactor-startup.log  [reactor] build NavigationViewElement …   ← UI 树真的建了
20:03:27.863 pid=8840  protocol 收到激活 uri=clashuwp://open/
20:03:27.863 pid=8840  protocol 解析失败: clashuwp:// 里没有 url 参数        ← §3.2 那句"必须先分流"的实物
20:09:…      ApplicationFrameHost pid=14992  MainWindowTitle = "ClashUWP"   ← 窗口在
```

三条结论，都只依赖实物：
1. **协议激活 → 外壳补建 → Reactor 建出 UI 树 → 有标题为 ClashUWP 的窗口**。
   ⇒ §3.1 选的那条路是通的，这不是推断。
2. 到达 `HandleActivation` 的那一行 `激活 kind=` 出现在 `已订阅 CoreApplicationView.Activated`
   **之前**（27.448 < 27.863）⇒ 冷启动时这一分发来自 `App.OnActivated` 那条 override
   （`App.cs:325` 现在原样转发 `HandleActivation`），不是我们自订的那条 hook。
   ★ 这条**部分推翻**了 1.0.53 的记法（"Reactor 那条启动路径没有分发出口"）：
     至少协议冷启动有出口。两条都汇到 `HandleActivation` 是对的设计，不必争谁唯一。
3. `uri=clashuwp://open/` —— **尾斜杠是系统加的**，`Host` 仍是 `open` ⇒ 判据按 host 认词是对的，
   别按整串相等比（夹具第 ①② 条钉的就是这个）。
4. 顺带记一条：第一次激活留下的 pid=8840 在第二次点击时**已经不在了**，
   系统重新冷起了 pid=17648（同一条日志形状）。所以"点通知"在真实使用中走的就是
   **冷启动 + 外壳补建**那支，不是热激活。

★ 这一遍**没有**产生任何网络后果：`autoProbe=0` ⇒ `diag 探测=跳过（本次进程不建 profile、不连 VPN）`，
  隧道是用户自己那一条，全程没动。

---

## 四、订阅自动更新：对齐 Clash Verge，撤销"会话进行中不动手"

用户口径是「跟随clash verge行为」，所以先把它读一遍再动自己的代码。
★ 读的是 `main` 分支**实物文件**（curl 下来逐行看的），不是文档、不是二手博客。

### 4.1 Verge 的自动路径（文件:行）

| 事实 | 出处 |
| --- | --- |
| 到点执行的就是那一个函数：`async_task` 里 `feat::update_profile(uid, None, false)` —— 第三个参数是 `is_mannual_trigger` | `src-tauri/src/core/timer.rs:471-475` |
| `update_profile` 与手动更新**同一个函数**，只靠 `is_mannual_trigger` 分流 | `src-tauri/src/feat/profile.rs:203` |
| 动手前的判据只有四条：`is_remote` / `item.url` 存在 / `allow_auto_update`（且**只在自动路径生效**）/ 到点 | `feat/profile.rs:76-84`、`core/timer.rs:159-164`、`:220-222` |
| ★★ **整条链里没有一处问"VPN 连没连"**：`timer.rs` 里那个 `running` 是**同一个 uid 的防重入**（`mark_task_running`，"already running, skip"），不是会话状态 | `core/timer.rs:356/373/393/397` |
| 更新的是当前那份就 `CoreManager::global().update_config_with_force(is_mannual_trigger)` —— 即**原地刷配置** | `feat/profile.rs:214-219` |
| 刷新的闸是"退中/重入/防抖"三处，返回 `Skipped`/`Busy`；自动路径把它们当**非致命**（"本次配置刷新已跳过"） | `core/manager/config.rs:183-208`、`feat/profile.rs:224-226` |

⇒ **Verge 的行为 = 到点就拉、拉完原地热重载，连接状态完全不参与判断。**
   "支持连接状态更新"按这个口径就是：**连着 VPN 也照样更新，并且更新真的进到正在跑的隧道里。**

### 4.2 我们这一路本来就等价（现读自己的代码）

`SubscriptionManager.FetchAsync(url, activate:true)`（`Backend/SubscriptionManager.cs:99`）做的是：
形态校验 → `_fetchGate` 串行 → 写 `subscriptions\{id}.yaml` → 注册系统 profile（`EnsureSubscriptionProfileResultAsync`）
→ 写生效的 `config.yaml` → `SetActiveAsync` → `ReloadActiveConfigAsync()`（`PUT /configs?force=true`，
`Backend/Mihomo/MihomoController.cs:226`）。
代码注释里 1.0.79 就写着「UX 对齐 Verge：拉取并启用后原地热重载，**不必断重连**」。
⇒ 它**不重启内核、不拆隧道**，热重载换的是隧道**里面**的节点/规则。
    `SubscriptionAutoUpdater`（`Backend/SubscriptionAutoUpdater.cs:99`）走的就是这一条，
    所以那一层原先加的 `sessionActive` Skip 拦的是一件**本来就不会发生**的事。

★ 一处**刻意保留的差异**（不是遗漏）：Verge 自动路径传 `force=false`，命中 debounce 就跳过本次刷新；
  我们一直传 `force=true`。理由是 `SubscriptionReload.RegenerateEffectiveFile()` 每次都真的重写了
  `config.yaml`，不刷就等于没更新。这一条**没有取证**（§六 第 5 行）。

### 4.3 Docs/55 那条纪律为什么管不到这里

Docs/55「切订阅=先断开→后修改→再重连」管的是**切换订阅**——换的是"哪一份配置在生效"，
profile/隧道身份会变，那是会真断流的操作。
本节是**同一份订阅的内容更新**，`SetActiveAsync` 的目标没变。
⇒ 把两者当同一件事，就是我当初多拦的那一步。Docs/62 §六 6.3 护栏 1 已按这条就地订正。

### 4.4 代码改动（判据层删掉一整个维度）

- `Backend/SubscriptionAutoPolicy.cs:110` —— `Decide` 的 `sessionActive` 形参与那条 Skip **整段删除**，
  类注释换成 §4.1/§4.2 的口径并逐条带文件:行。
- `Backend/SubscriptionAutoUpdater.cs:90-100` —— 每一拍不再先 `ProfileGate.StatusAsync()` 算会话状态，
  直接把 `ProfileGate.SwitchInProgress` 传进 `Decide`。
  ★ 保留的是"**切订阅进行中** Skip"：两条流程叠在一起写 `config.yaml` 是交叉写，
    这对应 Verge 的 `Busy`（同一个更新在跑就跳过），不是会话。
- `Frontend/MainComponent.cs:875` —— 界面那行小字换口径：
  「到点就拉，连着 VPN 也照样更新…系统 profile 那条路另有更里层的闸：会话期间不写存储、断开后自动补」。
- 默认档位仍是 **0=关**，"认不出的档位当关"、"失败退避 `min(6×2^(n-1),48)`" 两条护栏**没动**
  （它们和会话无关，且各自有夹具断言）。

---

## 五、改动清单（本批全部）

| 文件 | 改动 |
| --- | --- |
| `ClashUWP/Vpn/StatusToast.cs` | `StatusXml()` 两行都改 `activationType='protocol'`（正文 `clashuwp://open`、按钮 `clashuwp://disconnect?n=<nonce>`）；删 `pendingUpdate` hint；新增 `NonceFile`/`_nonce`/`SaveNonceAsync`/`MatchesNonceAsync`（`114/234/241/261`） |
| `ClashUWP/App.cs` | `OnActivated` 只转发 `HandleActivation`（删掉那段从未被执行的 1.0.81 toast 分支）；`HandleActivation` 加动作分流（`422`）；新增 `HandleAppAction`（`493`）与 nonce 闸门后的 `DisconnectFromActivationAsync`（`509`）；删除无引用的 `TriggerDisconnectFromToast` |
| `ClashUWP/Backend/SubscriptionProtocol.cs` | 新增 `AppAction` record 与 `TryParseAppAction`（`101/128`），带"带 url 参数不当动作"这条边界 |
| `ClashUWP/Backend/SubscriptionAutoPolicy.cs` | 删 `sessionActive` 形参与 Skip；类注释换成 Verge 口径（文件:行） |
| `ClashUWP/Backend/SubscriptionAutoUpdater.cs` | 不再读会话状态；注释同步 |
| `ClashUWP/Frontend/MainComponent.cs` | 订阅页那三行小字换口径（`875`） |
| `Tools/YamlShapeTest/YamlShapeTest.csproj` | 把 `SubscriptionProtocol.cs` 链进夹具（纯 `System`，无 WinRT） |
| `Tools/YamlShapeTest/Program.cs` | `SubscriptionAutoShapes` ②/③/④/⑤ 全部换成新 arity（旧的"会话中=Skip"断言删除）；新增 `ToastActionShapes` 七组断言 |
| `Docs/62` | §六 6.3 护栏 1/2 标为**已撤销**并写依据；§八 第 15/16 行换判据（第 16 行作废）；表下那段风险声明改为历史记录 |
| `Docs/63` | 本文件 |

★ 装机那遍之前先记一件事：`settings.txt` 里 `subAutoHours=6` 是**用户自己点的**
  （19:17 那遍还是 0，20:03 起读回 6）。装上 1.0.122 后这一档就代表
  "到点会在你连着的时候真的重写生效配置并热重载" —— 要不要留着，是用户决定，不替他改。

---

## 六、装机成败表（本批）

| # | 命题 | 状态 | 证据 / 缺什么 |
| --- | --- | --- | --- |
| 1 | 旧版点击通知唤起的不是前台 UI | ✗ **真因未定**（★ 2026-10-31 第三次核实：本行曾三次改写，前两版都建在推断上）| 现在站得住的只有：§1.1 存库 XML（旧版是 `foreground` 激活 + `launch='action=viewMainWindow'`，这是**读出来的**）；旧代码 `7a977bb:App.cs:321-348` **设计上会接** toast 并补建外壳。已作废的两条：~~落点=无头 `!VpnHost`~~（§1.1 末★★★：`!VpnHost` 入口 1.0.106 才有、症状 1.0.81 就报，且 `CreateToastNotifier()` 无参在宿主里解析成哪个 AUMID 从未读到实物）；~~"任务宿主没有 `OnActivated` 入口"当根因~~（§1.2b 第 4 条：旧版走 `foreground`，本来就不经过任务入口那条链）。★ 关键更正：唯一与"点击"沾过边的 1.0.121 实物日志里有 `protocol 已订阅` ⇒ **那个进程 XAML 是初始化好的**，"点通知标题时 XAML 没初始化"是被追问顺出来的**假前提**，本行不再按它解释。⇒ 修法成立不依赖根因：见第 4 行真人点到 |
| 1b | 旧版前台激活（`foreground` + 自定义 `launch` 串）在本包双入口清单下具体落到哪个入口/pid | ✗ **未验（本轮新列，这是唯一能定旧症状真因的实验）** | 需要的实物只有一行：旧形状那条通知被点时，进程里有没有 `激活 kind=ToastNotification` / `toast Toast 激活 argument=…`。做法=在**隔离的测试实例**上用 `activationType='foreground'` 重发一条同形通知再点（当前装机版是 `protocol`，改它要 bump＋重包，且必须避开真订阅与隧道）；判据按 §1.2 订正表的三种形状读。**本批未做**，未做之前本行与第 1 行都按"未定"记账。**【2026-11-01 · 1.0.141 更新】** 这行的前置条件已经变了，不用再"自己造一条同形通知"：① `ToastNotification` 这一支**已补接**（Docs/84 §三，旧代码 1.0.81 有、1.0.122 删掉，本轮按两段式 AOT 投影重写并记 `path=`）；② 本包**现成**有一条 foreground 通知 —— `StatusToast.GuideXml()` 是裸 `<toast>`（无 `launch`/`activationType` ⇒ 默认 foreground），正文点击回来的 Kind 就是 `ToastNotification`，且它不碰隧道 ⇒ **零网络可跑**。⇒ 本行仍是"未验"，但缺的只剩"装机点一次"，不再缺代码 |
| 1c | 用户口径"点通知中心的**应用标题**开出一个无 XAML 的空 CoreWindow，点内容才正确开 XAML" | △→○ **2026-10-31 第四次核实：不对称在结构上成立，成因已换成现读代码那一条**（§1.2c 第 3/4 条 + §1.2"现场反例"三条读数）| 现在给得出机制的那半：**正文/按钮**由 `<toast>` 的 `launch`+`activationType` 决定 ⇒ 本包写 `protocol` ⇒ 只会进声明了 `uap:Protocol` 的 `!App`；**属性区那一行的应用名**不看我们的 XML、按**通知归属的 AUMID** 把那个入口前台化。而本包代码里 `Main`（两个入口共用的唯一 exe 入口）**无条件跑到 `Windows.UI.Xaml.Application.Start(_ => new App())`** ⇒ vpnClient 任务宿主进程**出生就带一只有 frame、有 XAML、无内容树的空窗口**（`AppListEntry="none"` 只拿掉开始菜单项，不阻止前台化），它**不收 `Launch` 就永远不建外壳** —— 实物：pid 7516 `22:33:56.770 app 启动` → 该空帧存到 `22:43:10` 才被一次纯 Launch 填满（中间**零 `激活 kind=`**、**零 `非协议激活，忽略`**）。已作废的两条：~~无头入口没有窗口~~、~~~360 ms 中间态~~（存量期实测约 9 分钟）。★★【第五次核实】第三条曾写的"作废"要撤：~~`HandleActivation` 非协议早退导致不补建~~ —— 我当时给的两条反证都不成立：「Launch 走 `OnLaunched` 根本不经过它」里的**"前台化入口=派发 Launch"这一步从未采到**；「全日志那条早退从未出现」是**废论证**（那只 view 连自订 hook 都还没装，"零次"读不出是"没有投递"还是"有投递但没有执行者"）。⇒ 本行改为**双缺口**记账：① 出生即空帧（`Main` 认不出入口，见 §1.2c 第 4 条）＋ ② 前台激活可能没被接住（`_activationSubscribed` 是进程级 static ⇒ 后建 view 无 hook；`HandleActivation` 非协议只记一行就 return、不建外壳）。两条都对症，用户那次究竟卡在哪一条**仍要点一次才知道**。**仍未钉死的一格**：那次空帧到底是不是"点标题"开的 —— `22:34:00.403 plugin I toast 启动：… 发送器=…!App` 说明归属已显式绑到 `!App`，按上面模型点标题**应该**前台化 `!App` 而不是 `!VpnHost`。⇒ 实验（未做）：分别只点组头与只点正文，各记 ① `激活 kind=` 有无；② `已订阅`/`装配完成` 落在 `app.log` 还是 `plugin.log`（= 哪个 pid 跑的）；③ frame 标题 `ClashUWP` 还是 `ClashUWP VPN 插件宿主`；④ 新加：**通知中心里那条通知当前显示的应用名**（把"发送器字符串≠属性区归属"这一格单独判掉）|
| 1d | ★ **现读代码得到的缺陷本身**（不依赖任何点击实验）：无头宿主进程跑了整套前台启动 | ✓ **代码级成立**（`App.cs:32-92` 现读 + 22:33:56 逐字实物）| 后果四条：① 该进程有一只可被前台化的空帧（本行上面那条）；② `StartupProbe`、`Suspending/Resuming/Exiting` 钩子都跑在插件宿主里；③ `RollingLog.Init` 的**进程级 role 变量**被 `Run` 从 `App` 翻成 `Plugin` ⇒ 同一 pid 的行按**调用路径**分裂进两个文件（`56.894 probe 启动探针完成` 就是 `Main` 发起的却写进 plugin.log）—— 取证读法要按这个来；④ `EnsureActivationSubscribed` 的 `_activationSubscribed` 是**进程级 static**，自订 hook 只挂到**第一次跑 `OnLaunched` 的那个 view** ⇒ pid 7516 在 22:33:56~22:43:10 之间被协议激活时 ① 那条还没装。**本批未动代码**：改法三选一/可叠 —— (甲) 让 `Main` 认出入口（无头宿主不走 `Application.Start`），
   代价是要动入口形态并复验臂 C 那条"宿主独立 pid"的判据，风险面最大；
   (乙) 订阅改成**按 view**（`CoreApplication.IViews` 各挂一条，闸从进程级 static 换成 view 级集合）；
   (丙) `HandleActivation` 把"补外壳"提到 kind 判断**之前**（任何前台激活只要 `Content == null` 就先建）。
   ★【2026-10-31 第五次核实】上一版这里只写了 (甲) 并把 (丙) 说成"无用/只是保险"—— 那句撤：
   支撑 (丙) 降级的那两条反证本身有问题（见 §1.2c 第 5 条①②）。
   (乙)(丙) 是**纯前台侧、低风险**的对症改动，但**改完仍要点一次通知才知道有没有治到** ⇒ 别当根因修复上报 |
| 1e | ★【2026-11-01 · 1.0.141 · Docs/84】上一行的三候选落地进度 | (丙) **已落地**，(乙)(甲) 未做 | **(丙)**：`HandleActivation` 里补外壳那段已提到 kind 判断**之前**（`App.cs:424-438`，判据行改成 `外壳未建，补调 OnLaunched(null) 创建 UI kind=…`，第一次能读出"是哪一类激活触发了补建"）；协议那条原来的局部补建删掉、统一吃这一处（对协议支效果等价）。**同时补了一支本文件以前没记过账的空接**：`ActivationKind.ToastNotification` —— 现读 git 证明它 1.0.81（`806e715`）写过、1.0.122（`6743f7c`）整段删掉，此后撞上 `Kind != Protocol` 那行"忽略"；新支 `HandleToastActivation`（`App.cs:663`）走两段式 AOT 投影 + `IsSecondDelivery` 去重 + 只带回前台，旧串 `action=disconnect`（foreground 那条天生无 nonce）**只记 Warn、拒绝断开**。★ 本包现成有活样本会走这条：`StatusToast.GuideXml()` 是裸 `<toast>`（默认 foreground），**故意没改成 protocol** ⇒ 零网络点一次就能验（判据行见 Docs/84 §六）。**(乙) 仍未做**：闸还是进程级 static `_activationSubscribed`；本批故意不叠，免得"哪一处救的场"读不出来。**(甲) 仍未做**：`Main` 依旧不认入口 ⇒ 宿主出生即空帧这条**没变**。⇒ **本行只登记代码状态：哪条对因仍未定，三条候选都改完也还要点一次通知才算验** |
| 2 | 协议激活这条路带回前台 UI | ★ **已验（实物，旧版上验的）** | §3.3：`kind=Protocol` → 外壳补建 → Reactor 建 UI 树 → `MainWindowTitle="ClashUWP"` |
| 3 | `clashuwp://open` / `disconnect?n=` 的识别与"不截走导入" | ★ **已验（实物）** | 2026-10-26 00:28 装机后（这批代码随 **1.0.123.0** 那份包第一次上机——`1.0.122.0` 只出过包、从未装机）：`protocol 收到激活 uri=clashuwp://open/` → `toast 通知激活动作 action=open nonce=无`；`?n=deadbeef` → `action=disconnect nonce=有`。解析在真包上跑通 |
| 4 | 点**正文**回到前台 UI | ★ **已验（实物：点击经系统命中测试投递，2026-10-26 00:46，1.0.123.0）** | 触发方式：通知中心（`HWND 853452`，`ShellExperienceHost` pid 6900）里对那条 toast 的 ListItem 走 `winapp ui click`（SendInput 鼠标模拟，落点 1650,225 = ListItem 中心）——**不是**协议启动器。★ 如实分级：手指不是人按的，但**"哪条 URI 被投给哪个入口"这一步是 `ShellExperienceHost` + 通知平台做的**，我的代码没有参与投递；与 §3.3 那遍"`Start-Process` 直接喂 URI 给自己"是两种强度的证据，这一遍补的正是平台投递那一环。★ 前置条件与 §3.3 那遍同样硬：点击时**只有 `-ServerName:VpnHost` 的 pid 18812 在跑**，`!App` 进程压根不存在，且 `rasdial = Connected to ClashUWP`（活会话）。点击后 0.7 s 内 `app.log`：`app 启动 pid=10920` → `protocol 激活 kind=Protocol argsType=…ProtocolActivatedEventArgs` → `protocol 外壳未建，补调 OnLaunched(null) 创建 UI` → `protocol 投影成功 path=as` → `protocol 收到激活 uri=clashuwp://open/` → `toast 通知激活动作 action=open nonce=无` → `toast 已将主窗口激活到前台`；`Get-CimInstance` 当场看见第二个 pid 10920 `-ServerName:App.AppX…`。★ UIA 复核是真 UI 不是空壳：`ApplicationFrameHost` 下 `HWND 3801818 Window "ClashUWP" 772x985 foreground`，树里 `当前状态：Connected`、`内核：已连接　mode=rule`、`代理组 3 个　活动连接 57 条`、实时流量在涨。★ 隧道未动：点击后 `rasdial` 仍 `Connected to ClashUWP`，`app.log` 里没有任何 disconnect 行（正文那一路 `nonce=无`，本就不该碰会话）。**这一行闭合了本批最后一格** |
| 5 | 点「断开连接」**真的断开**（nonce 对得上） | ★ **已验（实物：通知中心里点到按钮，2026-10-26 00:51，1.0.123.0）** | 走法：展开那条 toast（`btn-expandbutton` → `VerbButton "断开连接" (1424,330 452x48)`，展开态里**只有这一个**动作按钮）→ `winapp ui click VerbButton`。★ 这一次前台 `App` 进程**是活的**（pid 10920，§六 第 4 行那一下点起来的），所以吃到的是**热激活**那条路径，与冷启动互补。日志：`00:51:19.127 protocol CoreApplicationView.Activated kind=Protocol` → `protocol 收到激活 uri=clashuwp://disconnect/?n=6e7df2cb1a1c4faf` → `toast 通知激活动作 action=disconnect nonce=有` → `session 用户发起断开（已解除健康哨兵）` → `profile-disconnect 断开=Ok（请求已受理…）`；插件侧同刻 `physical-watchdog-plugin 停止（平台回调 Disconnect）`、`net-follow 停止`、`session 会话结束，存活 550s encap=35060 inj=32598`。收尾三面干净：`rasdial = No connections`、`DnrPolicy` 键不存在（NRPT=0）、默认路由只有一条 `ifIndex=22 → 192.168.0.1`（WLAN）、`Get-NetIPInterface -ConnectionState Connected` 里没有任何 VPN 接口 ⇒ **没有自动重拨**。★ 旧的那遍（`00:29:33` 经启动器 + 从 `toast-nonce.txt` 现读 nonce）仍算另一次实物，本行现在两种触发形态都有 |
| 6 | 伪造/网页触发的 `clashuwp://disconnect` **不动手** | ★ **已验（实物）** | `00:28:59.452 pid=6480 app W toast 断开按钮凭据不匹配（通知里那串与本包记录的不同），拒绝 —— 这条激活不是本应用的通知发出来的`，同刻 `profiles` 回读 `状态=Connected` ⇒ 只留一行拒绝，隧道没动。这条正是当初设计里"外部可触发的协议 + 有网络后果的动作"那道闸 |
| 7 | 自动更新到点时**连着 VPN 也更新**，且不拆隧道 | ✗ 未验（等一次到点） | 本轮只跑了**手动**那一条：活会话里 `subupdate` → `生效阶梯 stage=Accepted presence=NotAsked action=None … 隧道未断`（全文见 Docs/64 §七 #4）。★ 顺带查实：这台机器 `settings.txt` 最后一行是 `subAutoHours=6`，**不是默认 0** ⇒ 到点那一轮迟早会自己在活会话里跑，届时看 `sub-auto` + `evt=hb alive=` 是否连续不重置 |
| 8 | 撤销会话护栏后**没有造出僵尸 profile** | △ 半验 | `profile-sub-sync 启动对账：订阅 2 份 + 基础 profile 1 条，新增 0 / 更新 0 / 已就位 3 / 跳过 0 / 失败 0；prune 幽灵 profile：删 0 / 留 0`（00:28:59、00:29:34 两次）。★ 按 [[project-g6-traffic-sort-autoupdate]] 的口径，这是"本来无事可做"，**不能读成闸拦下了一次写** |
| 9 | 点击**不吃补发额度、不弹引导** | ★ **已验（实物，随 §六 第 4 行那一手一起做）** | 结论与当初担心的两个方向都不是：正文点击走协议激活时，平台**一个 `Dismissed` 回调都不给**。点击时刻（00:46:00.7）之后 `plugin.log` 只有两行、都与点击无关：`00:46:01.318 update:NotificationNotFound（非用户划掉：只按节流补发，不计额度）`、`00:46:03.388 dismissed:TimedOut（横幅到期：只记账）`；`UserClick` 在装 1.0.123 后的 `app.log`/`plugin.log` 里仍是 0，而 `UserCanceled` 只有 2 条、时间戳都是 **10-25 的 18:11:55 / 20:45:29**（那是真的划掉，不是点击）。★ 引导那条从未发出过：`grep 引导` 只命中启动配置行 `引导通知=每天一次`，零条实际发送。⇒ 本批"修好 A 可能弄脏 B"那道敞口**不存在**，§七 第 3 条那个"分开记账"的修法不必做 |
| 10 | `pendingUpdate` 删除后那条通知在点击后不再原位更新 | ★ **已验（实物，答案与当初写的预期相反但无害）** | 实测形状：点击**本身就把那条通知从通知中心摘掉了**（平台行为，不是我们的代码），所以 0.6 s 后下一次原位刷新拿到 `00:46:01.318 update:NotificationNotFound（非用户划掉：只按节流补发，不计额度）`⇒ 走补发通道重新 `Show`。★ 补发的效果在通知中心树里直接读到：组 `grp-clashuwp-6aca「来自 ClashUWP 的通知」` 下**仍只有一条** `itm-clashuwp89kbs59-6ad9`，时间戳从「接收于 0:42」变成「接收于 0:46」，正文 `累计 ↑ 13.27 MB ↓ 4.51 MB` 与前台 UI 同一时刻对得上 ⇒ 原位通道断掉时**不堆积、不重复、额度不动**（`补发上限=3` 从头到尾没被计数消耗，日志里 `第 N 次` 是回调序号不是额度）。⇒ 本行原命题"点击后不再原位更新"成立，但它是**补发**接住的，不是"没影响"；引导那条依旧零发送 |

---

## 七、本批没做 / 遗留

1. **`plugin.log` 里同一个 pid 每 ~25 秒一行"插件进程启动"**（19:52:46 起 pid 15912 反复出现，
   伴随 `Suspending`/`Resuming`/`bgtask Run 返回`）。§六 6.5 那遍就看到了，本批**没有展开分析**，
   也没有改它 —— 它不影响本批两条命题的成立，但它是"无头宿主到底被系统重新激活了几次"的证据，
   下次查 `VpnHost` 入口行为时从这里接。
2. 通知的**引导那条**（`GuideXml`，`StatusToast.cs:758`）没动：它的按钮本来就是
   `activationType='protocol' arguments='ms-settings:notifications'`，与本批的口径天然一致。
3. ~~§六 第 9 行如果实测成 `UserCanceled`，正确修法不是忍着，而是**把引导阈值与点击分开记账**；
   未测之前不写代码（口径同 1.0.78 "判据不可信绝不动手"）。~~
   ★【2026-10-26 已验，不必做】正文点击根本不产生 `Dismissed` 回调（实物见 §六 第 9 行），
   既不是 `UserClick` 也不会被记成 `UserCanceled` ⇒ 没有需要分开记账的两件事，本条作废、不写代码。
4. `App.OnActivated` 与 `CoreApplicationView.Activated` 两条入口都在（§3.3 第 2 条）——
   Docs/29/34 里"Reactor 那条启动路径没有分发出口"这句**需要按 §3.3 订正**，
   本批只在 `App.cs:317` 的注释与 Docs/63 里改了说法，**没有回改 Docs/34 全文**。
   ★【2026-10-26 00:51 实物把这句彻底钉死】1.0.53/1.0.57 那句"override 只是兜底、
   真正会触发的只有 `CoreApplicationView.Activated`"**是错的**：热激活（前台进程已活着）时
   **两条都触发**，`App.cs:325` 的 override 确实被 Reactor 喂到了 ⇒ 见下面第 5 条。
   冷启动时只有 override 那条（自订 hook 是 `OnLaunched` 里才装上的，§六 第 4 行 00:46 那遍
   的顺序就是这个形状：`.911 激活` → `.911 补调 OnLaunched` → `034 已订阅`）。
5. ★ **新暴露的缺陷：热激活下同一次点击被处理两遍**（1.0.123.0 实物，非本批引入，
   是 1.0.57 那次"两条入口都汇到 `HandleActivation`"的形状第一次被真实点击喂出来）。
   一手日志（`clashuwp://disconnect` 那一下）：
   ```
   00:51:19.125 toast 通知激活动作 action=disconnect nonce=有     ← 第 1 遍（OnActivated override）
   00:51:19.125 toast 已将主窗口激活到前台
   00:51:19.127 protocol CoreApplicationView.Activated kind=Protocol ← 第 2 遍（自订 hook）
   00:51:19.127 protocol 收到激活 uri=clashuwp://disconnect/?n=6e7df2cb1a1c4faf
   00:51:19.127 toast 通知激活动作 action=disconnect nonce=有
   00:51:19.128 session 用户发起断开（已解除健康哨兵）
   00:51:19.130 session 用户发起断开（已解除健康哨兵）            ← 两遍各发一次
   00:51:19.400 profile-disconnect 断开=Ok
   00:51:19.412 profile-disconnect 断开=NoConnection             ← 第二遍时平台侧已无会话
   ```
   ⇒ 后果实测**良性**（断开幂等，第二遍拿到 `NoConnection` 并按已断开处理；`open` 只是把窗口
   再激活一次；`subscribe` 只是重填输入框）。但它是"**有网络后果的动作被执行两遍**"这个形状，
   所以不当它不存在来写。
   ★【1.0.124 已按候选 ① 落地】`HandleActivation` 在 `收到激活 uri=` 之后加了一道按 URI 的
   2 秒窗口收口（`IsSecondDelivery`），命中时记 `同一次激活的第二次到达，跳过` 再返回 ——
   没有取消任何一条入口（两条都留着当分发保险，只让动作走一次）；候选 ②「比 args 引用」被否掉，
   理由是两条入口递来的是**不同投影实例**（override 给 `IActivatedEventArgs`，自订 hook 给
   `ActivatedEventArgs` 包装），比引用相等结构上永远不成立。**装机判据**：点一次正文，`app.log` 里
   应当是「一行 `通知激活动作` + 一行 `第二次到达，跳过`」，两行动作行 = 去重没生效。
   ★★【2026-10-26 02:05 装机实物成立，1.0.124.0】判据改用**不碰隧道的 `clashuwp://open`** 取证
   （前台进程活着时 `Start-Process 'clashuwp://open'` 一下，`open` 那支只调 `ActivateMainWindow`，
   零网络后果），pid 12532 一遍落下的行数逐字对上：`收到激活 uri=clashuwp://open/` **两行**、
   `通知激活动作 action=open` **一行**、`已将主窗口激活到前台` **一行**、`同一次激活的第二次到达，跳过` **一行**。
   对照 00:51 那遍未修前的形状（两行动作 + `断开=Ok`/`断开=NoConnection` 各一行）⇒ 本条缺陷闭环。
   ★★ 同一批 02:18:41 在**真会话**里从通知中心点到「断开连接」按钮那一遍也拿到了：两行 `收到激活` +
   一行 `通知激活动作 action=disconnect nonce=有` + 一行 `同一次激活的第二次到达，跳过` +
   **一行** `session 用户发起断开` + **一行** `断开=Ok`（未修前那两行断开、`NoConnection` 那一行彻底消失）
   ⇒ 闸拦住的正是"有网络后果的那一支"。逐字与整场拨号实测在 **Docs/65 §四 4.1**。
   细则与冷启动那一半的实物见 **Docs/65 §四**。
