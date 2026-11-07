# 84 · 补接 ToastNotification 激活 + 补外壳提到 kind 判断之前（1.0.141）

批次标记：【1.0.141】。清单 `<Version>` 1.0.140.0 → **1.0.141.0**（`ClashUWP/Package.appxmanifest:48`）。
`ClashUWP.Cli` 是另一个包（自己的 `Package.appxmanifest` 停在 `1.0.5.0`），本批未动它。

承接 Docs/63 §六 第 1c/1d 行记下的**双缺口**与三条修法候选（甲/乙/丙）。本批做掉的是（丙）+ 一支
以前从未被记账、但被用户点出的空接：**`ActivationKind.ToastNotification`**。逐字改动只在
`ClashUWP/App.cs` 一个文件里，另有本文件和 Docs/63 两处读数更新。

---

## 一、这一支为什么是空的 —— 一手证据（不是推断）

现读 git 历史，不是"我们大概没写"：

```
$ git log --oneline -S'ToastNotification' -- ClashUWP/App.cs
6743f7c feat: 1.0.122–1.0.124 通知身份与协议激活 …
806e715 fix: 主应用系统侧 VPN 契约整批（1.0.81→1.0.90）…
```

* `806e715`（1.0.81）**加**过这一支，原文（`git show 806e715:ClashUWP/App.cs` 第 322–345 行，逐字）：

  ```csharp
  protected override void OnActivated(IActivatedEventArgs args)
  {
      // ★【1.0.81】先检查是不是 Toast 激活（要在 HandleActivation 之前判断）
      if (args is Windows.ApplicationModel.Activation.ToastNotificationActivatedEventArgs toastArgs)
      {
          string arguments = toastArgs.Argument ?? "";
          RollingLog.Info("toast", $"Toast 激活 argument={arguments}");
          if (arguments.Contains("action=viewMainWindow")) { ActivateMainWindow(); return; }
          if (arguments.Contains("action=disconnect"))     { TriggerDisconnectFromToast(); return; }
  ```

* `6743f7c`（1.0.122，通知改走协议激活那一笔）把**整段删掉**了 —— 删除时没留兜底，此后这条 kind
  撞上 `HandleActivation` 里那句 `Kind != Protocol` ⇒ 一行 `非协议激活，忽略` 就 return。

* 官方口径（Docs/63 §1.2b 已引过）："当用户单击您的通知时，系统会调用 `OnActivated` 方法，
  并传入一个 `ToastNotificationActivatedEventArgs` 对象" —— 我们既 override 了 `OnActivated`、
  又自订了 `CoreApplicationView.Activated`，两条路都收到了它，然后自己吞掉。

**顺带一条实质区别**（写在这里是为了下次别再把"1.0.81 有过"读成"1.0.81 能用"）：
旧代码只有 `args is ToastNotificationActivatedEventArgs` 这一个 `is`。AOT 下这个 `args` 会退化成
`WinRT.IInspectable`（同一文件里 1.0.56 实测过的那条，`激活 kind=Protocol argsType=WinRT.IInspectable`），
`is` 直接为 false ⇒ **那一支在发布版里可能是静默失效的**。本批按 1.0.44 / 1.0.138 救活过的两段式重写：
先 `as`、`as` 不到再 `global::WinRT.CastExtensions.As<T>()`，并把 `path=as` / `path=As<T>` 记出来
（`As<T>` 那个调用点本身就是让 `as` 不被修剪的锚点，两段都要留）。
⇒ 这也给 Docs/63 §六 1b 那行"旧版前台激活从未采到判据行"补上一个**候选解释**（原来只有"落点未定"），
但候选解释 ≠ 结论，判据行还得装机点一次才算。

## 二、本包现在就有一条活通知会走这条路

`ClashUWP/Vpn/StatusToast.cs` 的 `GuideXml()`（引导那条，现读）：

```csharp
"<toast>" +
  "<visual>" + "<binding template='ToastGeneric'>" +
    "<text>ClashUWP：状态通知被划掉了</text>" + …
  "</visual>" +
  "<actions>" +
    "<action content='打开通知设置' activationType='protocol' arguments='ms-settings:notifications'/>" +
  "</actions>" +
"</toast>";
```

根 `<toast>` 既没有 `launch` 也没有 `activationType` ⇒ 按 toast schema 的默认就是 `foreground`
⇒ **它的正文点击回来的 Kind 就是 `ToastNotification`**，正是以前被吞掉的那一支。
按钮那枚自己写了 `protocol`，走协议那条，两者互不影响。

★ 这条 XML **故意不改**成 `protocol`：它是本批那支新代码在包里唯一的现成样本。
⇒ **但装机后现读代码要订正一句**（原来这里写成"零网络可测"，错了）：引导通知是 `StatusToast` 的
**会话内**补发逻辑发出来的（`ClashVpnPlugin.cs:1275` → `StatusToast.Start` ⇒ 用户划掉状态通知后才发引导），
所以**点它验这一支需要一次真会话 = 碰整机网络** ⇒ 属"动手前要用户点头"那一类，不是零网络。
状态通知 `StatusXml()`（`launch='clashuwp://open' activationType='protocol'`）同样要活会话才发得出。
⇒ 本批装机完成后，这一支的点击验证**仍未做**，缺的是"允许拨一次会话"，不缺代码。

## 三、改了什么（逐条对照）

代码只在 `ClashUWP/App.cs`；行为对照表：

| kind | 1.0.140 及以前 | 1.0.141 |
| --- | --- | --- |
| `VpnForeground` | `HandleForegroundActivation`（在前面，不被新代码抢走） | 不变 |
| 任何 kind，且当前 view `Window.Current?.Content == null` | **不补外壳**；非协议就只留一行"忽略" | **先在 kind 判断之前补**（`OnLaunched(null!)`），记 `外壳未建，补调 OnLaunched(null) 创建 UI kind=…` |
| `ToastNotification` | 撞 `Kind != Protocol` ⇒ `非协议激活，忽略` ⇒ 什么都不做 | `HandleToastActivation`：两段式投影 → 记 `Toast 激活 path=… argument=…` → 过 `IsSecondDelivery` 去重闸 → `ActivateMainWindow()` 带回前台 |
| `Protocol` | 解析前自己补一次外壳（局部 try） | 那段局部补建删掉，改用上面统一的一处；对这条**效果等价**（照样在解析之前拿到外壳），注释保留 `ReactorApplication.OnLaunched 完全不读 args` 那段依据 |
| 其它 kind | `非协议激活，忽略` | 同一行照打，**含义变了**：现在只代表"动作不认识"，不再等于"给你一只空窗口" |

新增函数 `HandleToastActivation`（`App.cs:663`）里两条刻意的安全边界：

1. **不执行任何有网络后果的动作**，正文点击只做"带回前台"。
2. **旧通知的 `action=disconnect` 一律拒绝**。1.0.81~1.0.121 那批通知若还留在通知中心里，
   它们的按钮是 `activationType='foreground' arguments='action=disconnect'`（Docs/34 §表格、
   Docs/63 §1.1 实物），这条路**天生没有 nonce**；而 nonce 闸门
   （`DisconnectFromActivationAsync` → `StatusToast.MatchesNonceAsync`，默认"不放行"）
   不能因为"串来自我们自己"就绕过 ⇒ 只记一行 Warn：
   `旧版通知按钮 action=disconnect 落在 foreground 这条路：无 nonce，拒绝执行断开`。

去重：复用协议那条同一个闸 `IsSecondDelivery`（2 s 窗口），键加 `"toast:"` 前缀避免与 URI 撞车
—— 正文点击的 `argument` 常常是空串，裸空串会跟别的空串历史撞。

★ **这一段不是免费的，如实记一句**：补外壳前置 ⇒ 建 UI 的触发面**变宽**了（以前只有协议冷启动建，
现在任何前台激活只要落进 `Content == null` 的 view 就建）。若某次激活落进的是 vpnClient **任务宿主**
那只 view，结果就是**在后台宿主里建出一整套 Reactor UI**。我的取舍是：那只空帧本来就在那儿（§四 候选甲
没做，`Main` 依旧不认入口），"给它内容"和"给用户一只空窗口"相比前者才是用户要的；且这条只在
**真有一次前台激活落进去**时才发生，不是常态。⇒ 这条取舍要装机读数来判：`外壳未建，补调 OnLaunched(null) 创建 UI kind=…`
这行**落在 `app.log` 还是 `plugin.log`**（= 哪个 pid 建的，见 Docs/63 §六 1d③ 的按调用路径分裂读法）。

## 四、本批没有做的两条（候选甲 / 候选乙）

Docs/63 §六 1d 记的三条候选里：

* （丙）补外壳提到 kind 判断之前 —— **本批做了**。
* （乙）自订 hook 的闸是**进程级 static**（`_activationSubscribed`）⇒ 只挂到第一个跑 `OnLaunched` 的
  view，后建的 view 没有自订 hook。改成按 view 订阅（`CoreApplication.IViews`）本批**未做** ——
  它同样在纯前台侧、同样低风险，但和（丙）叠在一起改会让"哪一处救的场"读不出来；本批只动一处，
  装机读数才干净。
* （甲）`Main` 不认入口 ⇒ vpnClient 任务宿主**出生就带一只有 XAML、无内容树的空帧**。本批**未动**，
  因为要复验臂 C（"宿主 = 独立 pid"这条结论来自 1.0.106，改 `Main` 的分流会碰它）。

★ 三条候选哪一条是**本症状的对因仍然未定**（Docs/63 §1.2c 第 5 条第五次核实逐字）。本批是"把官方
样板要求的两件事补齐"，不是"修好了已证死的根因"。**改完仍要点一次通知才算验**。

## 五、验证跑到哪一步

| 项 | 结果 |
| --- | --- |
| 代码 | 完成，`dotnet build` 两配置通过 |
| Debug 构建（`ClashUWP/ClashUWP.csproj`） | **0 错误**；代码警告 **0**（只剩环境噪音 NU1801，见 §七） |
| Release 构建（同工程） | **0 错误**；代码警告 **0**（同上） |
| `Tools\run-offline-tests.cmd`（四夹具） | **ALL OFFLINE TESTS PASSED**，逐行统计 **622 PASS / 0 FAIL** —— 与 1.0.140（Docs/83 §基线）的 622 条同数 |
| 离线夹具是否加了新断言 | **没加**。这一支的输入是 WinRT 的 `IActivatedEventArgs`，抽不进 WinRT-free 夹具；可测路径在装机侧（§六） |
| 打包 | **完成**（走 VS 的桥接工具，未自制脚本）：`Tools\UwpBridge\uwp-bridge.exe -Build <abs csproj> -Configuration Release -Platform x64 -Target Publish -Json` ⇒ `ok=true`、`PackageSuccessfullyCreated`、109 s ⇒ `ClashUWP\AppPackages\ClashUWP_1.0.141.0_x64_Test\ClashUWP_1.0.141.0_x64.msix`（51,894,908 B） |
| 签名 | `winapp tool signtool -- sign -fd SHA256 -sha1 FB3309A6…C4DBEC2 <msix>` → `Successfully signed`；`verify -pa -all` → `Successfully verified`。★ 坑：`/fd` 这种**斜杠前缀会被 winapp 自己的解析器吃掉**（报 `No file digest algorithm specified`），要写成 `-fd` / `-sha1` / `-pa` / `-all`，且参数段前面加 `--` |
| 装机 | **完成**：`Add-AppxPackage -ForceApplicationShutdown -Path <msix>`（★ 参数名是 `-Path`，`-Package` 在 5.1 里不存在）⇒ `Get-AppxPackage` 现读 `Version 1.0.141.0 / Status=Ok / InstallLocation …_1.0.141.0_x64__4tjvwvefxrz66`。装机前只有一只 `ClashUWP.exe -ServerName:VpnHost`（pid 14156）在跑、`rasdial = No connections` ⇒ 没拆任何隧道 |
| 首启实物（`app.log` 逐字） | `13:15:14.821 pid=19532 app I app 启动 version=8B8CC4F4.ClashUWP/1.0.141.0 pid=19532` ⇒ 跑的是新二进制。同遍：`probe 启动探针完成，profile 数=2` → `已订阅 CoreApplicationView.Activated` → `启动对账：订阅 1 份 + 基础 profile 1 条，新增 0 / 更新 0 / 已就位 2 / 跳过 0 / 失败 0`；`autoProbe=0 subAutoHours=6 ipv6=2`（★ 与 Docs/83 那遍出厂态不同：**这台机器现在有 1 份订阅、2 条 profile**，是用户自己加的）；`providers GET /providers/proxies 失败…HttpRequestException` = 内核没起时的既有形状（Docs/61），非本批引入 |
| 这一支的点击验证 | **未做**。★ 装机后现读代码订正：唯一的 foreground 样本（引导通知）由**活会话内**的补发逻辑发出（`ClashVpnPlugin.cs:1275` → `StatusToast.Start`）⇒ 要验就得拨一次会话 = **占整机网络** ⇒ 等用户点头，不缺代码 |

## 六、装机后要读的判据（需要一次活会话，见 §五 最后一行）

1. **先要一次活会话**（§五 最后一行）：状态通知只在会话里存在，引导通知是"状态通知被划掉"之后才发的
   （`ClashVpnPlugin.cs:1275` → `StatusToast.Start` ⇒ 划掉 → `UserCanceled` → `TryClaimGuideToday()`）。
   ⇒ 拨会话这一步**占整机网络**，要用户明确点头；本机现在有 1 份订阅、`subAutoHours=6`（到点会自己更新，
   动网络前先读 Docs/63 §六 第 7 行那条口径）。
2. 让引导那条通知出现后，在通知中心**点它的正文**（不是属性区的应用名，也不是按钮）。
3. `app.log` 里应当出现：
   * `激活 kind=ToastNotification argsType=…`（`HandleActivation` 开头那行，无条件记）
   * `toast Toast 激活 path=… argument=`（新支的第一行）
   * `toast 已将主窗口激活到前台` 或 `toast 窗口内容为空，补建 Reactor 外壳` + `已重建 Reactor 外壳并激活窗口`
4. 热激活一次点击应当**两行 `Toast 激活` + 一行 `同一次激活的第二次到达，跳过`**（与 Docs/65 §一 那条
   协议侧的形状同构）；只有一行则说明这次只有一条分发被触发 —— 那本身也是一格读数。
5. ★ **旧判据作废**：`非协议激活，忽略` 这一行以前可以读成"这条 kind 没被处理"，从本批起它只代表
   "动作不认识"，且装机日志里它零次出现也不能反证没投递（Docs/63 §1.2c 第 5 条②）。
6. `path=` 那一格是 AOT 侧的读数：发布版若印 `path=As<T>`，说明 `as` 那条在 AOT 里确实断了 ——
   那就是 §一 末尾"1.0.81 那一支静默失效"候选解释的一手证据（现成日志里还没有）。
7. 同一次会话里顺手能读的另一格：状态通知正文点下去走的是**协议**那条（`clashuwp://open`），
   它现在会先经过 §三 的统一补外壳 ⇒ `外壳未建，补调 OnLaunched(null) 创建 UI kind=Protocol`
   这行第一次会带上 `kind=`（旧装机日志里那行没有 kind，见 Docs/63 §六 第 4 行的实物形状）。

⇒ 这一支**代码已装机、判据行未采**：缺的只有一次活会话 + 一次点击（占整机网络，需用户点头），
不缺代码，也不缺工具（`win+n` 开通知中心 + UIA 现取 slug 现点，见 [[project-uia-testing-toolchain]] 那条口径）。

## 七、本批撞到的一条环境问题（会挡住 VS 打包，需处置）

`D:\fluentapps\local-nuget` **已不存在**（今天现读：`D:\fluentapps\` 下只剩 `repos\`；
`share\`、`backups\` 也早没了）。它是机器级
`%APPDATA%\NuGet\NuGet.Config` 里的 `<add key="LocalFluentApps" value="D:\fluentapps\local-nuget" />`，
于是本会话中途开始：

```
error NU1301: 本地源"D:\fluentapps\local-nuget"不存在。   ← 直接失败，还原不出 assets
```

处置（我这次用的）：`dotnet restore ClashUWP/ClashUWP.csproj --ignore-failed-sources` 还原成功
（包都已在 `~\.nuget\packages` 全局缓存里：`reactor.uwp/0.1.0-alpha.13`、`microsoft.ui.reactor/0.1.0-preview.16`），
之后 `dotnet build --no-restore` 两配置各 0 错误。副作用：每次构建回放 **NU1801 警告**（本批计数里的
"24 个警告"全是它，代码警告为 0，已用 `grep -v NU1801` 逐条核实）。

⇒ **本批装机前按选项 ① 处置了**：`mkdir D:\fluentapps\local-nuget`（空目录）。现读效果 ——
`dotnet restore` 与 `dotnet msbuild -t:Restore -p:RestoreForce=true` 都**直接成功、零 NU1301/NU1801**，
桥接工具的 `/restore` 也照样过（它没有透传属性/`-restore=false` 的 CLI 口子，见
`Tools/UwpBridge/Program.cs:437` `RestoreEnabled` 默认 true）。
⇒ 本批 §五 前几行里那些"24 个警告 = NU1801"是**消掉之前**那几遍的读数；
之后的 `uwp-bridge -Target Publish` 那遍日志里 `warning [A-Z]+[0-9]+` **零命中**。
⇒ 那条源仍然挂在 `%APPDATA%\NuGet\NuGet.Config` 里（我没改机器配置）；要彻底清就是选项 ②，随时可做。

## 八、Docs/63 的读数同步

§六 1c/1d 两行已标：候选（丙）**已落地（1.0.141）**、候选（乙）（甲）**仍未做**；
`App.cs` 里三处旧注释同步：`HandleActivation` 摘要去掉"本批只记录，未改行为"、
`OnActivated` 摘要把"只处理协议激活（和 VpnForeground）"改成三条 kind + 补外壳前置、
协议冷启动那段补建注释改成"1.0.141 起提到 kind 判断之前，对本支效果完全等价"。
`StatusToast.GuideXml()` 未动（留作 §二 的活样本）。
