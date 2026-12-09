# 41 · Partner Center 商店提交材料（逐字段可粘贴）

> 触发：用户「用 uia 操作浏览器进入合作伙伴中心，尝试上传商店，要填的表有点多，我懒得写了，你写下」。
> 本篇就是那些"表"的**成稿**：每个字段一段可直接粘进 Partner Center 的文本，粘之前不用你再想措辞。
> 口径：①凡是**官方规格**（字数上限、图片尺寸、必填项）都带 learn.microsoft.com 出处；
> ②凡是**关于本应用的事实**都带仓内现读出处（文件:行号）或装机一手日志；
> ③**我不能替你决定的事**统一列在 §七，标了【待你定】的字段在拿到答案前不要提交。
> 建文时间：2026-10-22 02:0x。装机版本 1.0.91.0。
>
> ★【2026-12-09 命名与身份订正】产品名统一为 **Nekovia**；商店一览、网站（仓库首页）、
> 隐私政策都写 Nekovia。`ClashUWP` 只保留在两类地方：
>   ① **Partner Center 预留的包身份** `8B8CC4F4.ClashUWP`（`Nekovia/Package.StoreAssociation.xml` 的
>      `<MainPackageIdentityName>` / `<ReservedName>`；改它 = 上传按"无效的包族名"退回，Docs/90 §一）；
>   ② 本篇里**已经发出**的工单/邮件原文与 2026-11 之前的实测记录——那是当时的事实，不改写。
> 包身份、PFN（`8B8CC4F4.ClashUWP_4tjvwvefxrz66`）、LocalState 路径都由 ① 派生，不随产品改名。

---

## 一、先说这次"进浏览器"的实测结果：卡在微软登录，进不去仪表板

不是我没试，是**内置浏览器过不去这道门**，取证如下（全是本批现读）：

1. 导航 `https://partner.microsoft.com/zh-cn/dashboard/home` ⇒ 302 到
   `login.microsoftonline.com/common/oauth2/v2.0/authorize?client_id=fabfbdc4-…`（合作伙伴中心那个租户），
   页面停在标题「登录到您的帐户」+ 一级标题「尝试使你登录」+ 一个 `progressbar "请稍候"`，
   **连续 4 次快照、等了两分多钟都没有换成输入账号密码的表单**。
2. `list_network_requests` 里那一支关键请求都 200 了：`GET https://login.live.com/Me.htm?v=3`（静默 SSO 用来探
   已登录 MSA 的隐藏 iframe，`evaluate_script` 现读到这枚 iframe 是 `hidden: true`），
   但 `document.cookie.length` 只有 **7** —— 也就是 **Entra 那侧根本没有可用会话**，静默 SSO 只能无限等。
3. 直接在地址栏加 `&prompt=login` 强制交互式，**仍然停在同一页**；再导航 `https://login.live.com/` 单独看，
   页面只剩 logo 和页脚，`visibleInputs: []`（**一个可见输入框都没渲染出来**）。
4. `list_console_messages` 全程 0 条 —— 排除了"脚本报错中断"这种能自查的因，指向**内嵌浏览器把跨站存储/
   第三方 Cookie 挡了**，而微软这套 attemptSSO 在被挡时不会降级成表单，就是干等。

⇒ **结论**：这条路由你本人在**已经登录过微软账号的浏览器**里走最省事（`D:\fluentapps` 那边你日常用的 Edge 就有会话）。
要么①你在内置浏览器窗口里手动完成一次登录（登录态会留在内置浏览器的 profile 里，之后我就能一路点下去），
要么②你把 §二～§六 的文本贴进你自己的 Edge 里的 Partner Center 页面，我只管把文本和包准备好。
**我不碰你的账号密码和 2FA**，这条没有商量余地。

顺带一条**好消息**（现读 `Nekovia/Package.StoreAssociation.xml`，23042 字节，未跟踪文件）：

```
<Publisher>CN=A19C62A9-1AA6-44AB-9F57-2DE6C380D9C9</Publisher>      ← 与 Package.appxmanifest:47 逐字相同
<PublisherDisplayName>云漠星</PublisherDisplayName>
<DeveloperAccountType>MSA</DeveloperAccountType>
<ProductReservedInfo><MainPackageIdentityName>8B8CC4F4.ClashUWP</MainPackageIdentityName>
                     <ReservedNames><ReservedName>ClashUWP</ReservedName></ReservedNames>
<PackageInfoList LandingUrl="https://devcenterapi.dce.mp.microsoft.com/dashboard/Application?appId=9NV6BMCQ21G1" />
```

⇒ **商品早在 Partner Center 保留过了**，产品号 `9NV6BMCQ21G1`，预留身份 `8B8CC4F4.ClashUWP` 与清单 `Identity Name`
（`Package.appxmanifest:45-48`）**逐字相同**。所以 Docs/29 §4-B.2 那条"要不要改身份"的疑问是**已解决**，
这次不用改名、不用重新预留、不用担心身份对不上被拒。同账号下还有 `8B8CC4F4.EasePDF` 等三个包。

---

## 二、受限能力说明（Submission options → Restricted capabilities）★ 唯一的真门

官方口径（Docs/29 §4-A 已定，出处 [App capability declarations](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/app-capability-declarations)）：
上传含 `<rescap:Capability>` 的包时平台会要求逐条说明"怎么用、为什么必须"；`networkingVpnProvider`
在受限能力表里**没有**"多数情况不批"的附加语；侧载不受此限。

我们清单里声明的三条（现读 `Package.appxmanifest:170-189`）：`internetClient`、`internetClientServer`、
`privateNetworkClientServer`、`rescap: networkingVpnProvider`。前两条非受限，要填的是后三条。

**下面这段直接粘（中文页用中文版，英文页用英文版）**：

> 本应用是 Clash/mihomo 协议的用户态客户端，不自带任何节点或加速服务，只连接**用户自己提供**的订阅与服务器。
>
> **networkingVpnProvider** —— 用来通过 Windows 内置 VPN 平台建立隧道，这是本应用的核心功能，也是唯一受支持的实现方式：
> ① 包内实现 `IVpnPlugIn`（`Nekovia/Vpn/ClashVpnPlugin.cs`），在 `Connect` 回调里用 `VpnChannel.StartWithTrafficFilterAsync`
> 建立会话，由 mihomo 内核在用户态完成报文的封装/解封装（对应 `Encapsulate`/`Decapsulate`）；
> ② 用 `VpnManagementAgent` + `VpnProfile` 在本机创建、更新、删除**属于本应用自己的** VPN profile，
> 用户在界面点"连接/断开"时才调用 `ConnectProfileAsync`/`DisconnectProfile`，不做任何静默拨号；
> ③ 隧道的 DNS 与路由（NRPT、traffic filter）由 Windows VPN 平台按官方契约下发，本应用不自行改写系统路由表、
> 不安装任何内核驱动。没有这条能力，UWP 沙箱内的应用无法创建任何 VPN 会话，本应用只剩一个读不到状态的界面。
>
> **internetClientServer** —— 应用内前台与同包内核之间通过 `127.0.0.1:9090` 的 REST 控制接口和 DNS/代理监听端口通信，
> 需要在本机绑定端口并接受回环连接（`Mihomo/MihomoController.cs:595-596` 的 `NewLoopbackClient` 就是这条回环，
> 且显式 `UseProxy = false` 以免被自己下发的代理劫走）。
>
> **privateNetworkClientServer** —— 订阅规则里允许直连局域网段（DIRECT 规则与用户自定义的分流），
> 因此需要访问本机所在局域网；仅按用户订阅中声明的规则访问，不扫描、不枚举设备。
>
> 用户如何获益：在自己电脑上用系统原生 VPN 入口（通知区盾标、设置→网络和 Internet→VPN）跑自己的 Clash 订阅，
> 断网时由应用内的健康哨兵回退到直连，不需要管理员权限、不需要第三方驱动。
> 若没有这些能力：应用无法建立隧道，也无法显示内核状态，功能整体不成立。

**英文版**（同一页可切语言时备用，逐段对应上面）：

> Nekovia is a user-mode client for the Clash/mihomo protocol. It ships no servers; it only connects to
> subscriptions and endpoints the user supplies.
>
> **networkingVpnProvider** — required for the app's core feature and is the only supported way to implement it:
> the package implements `IVpnPlugIn` and opens the tunnel with `VpnChannel.StartWithTrafficFilterAsync`; the bundled
> mihomo core performs encapsulation/decapsulation in user mode. The app creates, updates and removes **its own**
> `VpnProfile` objects through `VpnManagementAgent`, and `ConnectProfileAsync` is only invoked when the user presses
> Connect — never silently. DNS and route policies (NRPT, traffic filters) are applied by the Windows VPN platform
> per its documented contract; the app never rewrites the system routing table and installs no kernel driver.
> Without this capability a UWP-sandboxed app cannot create a VPN session at all, and the app would be only a shell.
>
> **internetClientServer** — the foreground UI talks to the mihomo core inside the same package over the loopback
> REST control endpoint (127.0.0.1:9090) plus local DNS/proxy listeners, so the app must bind and accept loopback
> sockets on the local machine.
>
> **privateNetworkClientServer** — subscription rules may legitimately send traffic directly to LAN destinations
> (DIRECT rules and user-defined routing), so local-network access is required. Access is limited to what the user's
> own subscription declares; the app does not scan or enumerate devices.
>
> Customer benefit: run your own Clash subscription through the native Windows VPN entry points (taskbar shield,
> Settings › Network › VPN) with no admin rights and no third-party driver, with a built-in health sentinel that
> falls back to direct connection when the tunnel is unhealthy. Without these capabilities the app does not function.

**别写的话**（Docs/29 §4-A 的口径）：不要出现"接管全局路由 / 修改系统路由表 / 需要管理员驱动"这类表述，
我们实际做的也不是这样。

---

## 三、商店一览元数据（Store listing → Product info / Listings）

官方字数与图片规格（出处见每行末尾）：产品名称最多 256 字符；描述必填、最多 10000 纯文本字符；
"此版本中有哪些新增功能"最多 1500 字符且**首次提交应留空**；产品功能最多 20 项、每项不超过 200 字符且
**不要自带项目符号**；截图至少 1 张、桌面系列最多 10 张、PNG、单张不超过 50 MB、桌面尺寸不小于 1366×768、
支持 4K（3840×2160），每张可配不超过 200 字符说明；搜索项在导入/导出映射里是 `SearchTerms1..7` ⇒ **7 个**。
来源：[添加和编辑 MSIX 应用的应用商店一览信息](https://learn.microsoft.com/zh-cn/windows/apps/publish/publish-your-app/add-and-edit-store-listing-info)、
[为 MSIX 应用添加应用屏幕截图、图像和预告片](https://learn.microsoft.com/zh-cn/windows/apps/publish/publish-your-app/msix/screenshots-and-images)、
[为 MSI/EXE 应用导入和导出应用商店一览](https://learn.microsoft.com/zh-cn/windows/apps/publish/publish-your-app/msi/import-and-export-store-listings)、
[将应用提交到 Microsoft Store（FAQ）](https://learn.microsoft.com/zh-cn/windows/apps/publish/faq/submit-your-app)。

### 3.1 产品名称

填 **`Nekovia`**。产品名与包身份是两件事：商店一览/网站/隐私政策用 Nekovia，
清单 `Identity/@Name` 仍是 Partner Center 预留的 `8B8CC4F4.ClashUWP`（不可改，见卷首订正）。
清单里的用户可见名称是中文名 `猫猫隧隧`（`Package.appxmanifest` 的 `Properties/DisplayName` 与
`Application/VisualElements/@DisplayName`），不是包身份。

★ 历史提示（2026-12-09 前的口径，已不适用）：当时建议产品名填 `ClashUWP`，并提示名字里带
`Clash` 有商店策略 11.2 的知识产权风险。产品改名 Nekovia 后，商店一览名称不再使用该名字；
"兼容 Clash / mihomo 订阅"只作为功能描述出现。

### 3.2 简短描述（Short description）

```
在 Windows 上用系统自带 VPN 平台跑你自己的 Clash/mihomo 订阅：导入订阅链接、按分组挑节点、一键建立系统隧道，界面里能看内核状态并一键诊断。本应用不提供任何节点或加速服务。
```

（约 90 字，远低于常见上限；页面若有更严格的字数提示以提示为准 —— 这条上限本批未在官方页面核到，故不声称。）

### 3.3 描述（必填，最多 10000 字符）★ 直接粘这一整段

```
Nekovia 是一个运行在 Windows 上的 Clash / mihomo 协议客户端。它把"代理"做成 Windows 原生 VPN 的样子：
用系统自带的 VPN 平台（Windows.Networking.Vpn）建立隧道，所以你在通知区能看到那枚盾标，
在"设置 → 网络和 Internet → VPN"里能看到并管理本应用创建的连接，不需要管理员权限，也不需要安装第三方驱动。

【重要：本应用不提供任何节点、机场或加速服务】
它只是一个播放器，不是内容源。你需要自己持有可用的订阅链接（Clash / mihomo 格式的 YAML 订阅或节点链接）。
没有订阅链接的用户装上应用后什么也连不上，请谨慎下载。本应用不内置、不转发、不出售任何第三方服务器。

【主要功能】
· 订阅管理：粘贴订阅 URL 一键拉取并解析，支持订阅分组、节点重命名显示、切换与删除。
  也支持通过 clash:// 协议链接把订阅地址带进应用（只填 URL，不会静默导入、不会自动连接）。
· 节点与策略组：按订阅自带的 provider/分组结构展示，支持手动选择与自动选择（url-test）。
· 系统 VPN 集成：为每个订阅创建属于应用自己的 VPN profile，用户点击才拨号；断开后不留残留。
· 内核透明化：应用内可见 mihomo 内核的实时状态、连接列表与诊断结果（配置文件、控制端口是否一致等），
  出问题能一眼看到是"没连上"还是"内核没起来"。
· 健康守护：拨号期间持续探测连通性，隧道判定不可信时不改你的系统状态；异常时可回退直连。
· 命令行遥控：配套 CLI 通过应用内 AppService 通道查询会话状态、驱动诊断命令，便于脚本化排障。

【怎么用（第一次）】
1) 打开应用，进入"订阅"页，把你的订阅 URL 粘贴进来并拉取；
2) 拉取成功后为这份订阅"建/重建 profile"（这会在本机创建一个 Nekovia 的 VPN 连接条目）；
3) 点"连接 VPN"。系统会弹出 VPN 连接确认，同意后隧道建立，通知区出现盾标；
4) 想排查问题就点"诊断内核"，或在"设置 → 网络和 Internet → VPN"里看系统侧的条目。

【数据与隐私】
本应用不向开发者上传任何数据：没有账号体系、没有统计埋点、没有广告 SDK，源码公开可查。
你的订阅 URL、选中的节点、内核配置与运行日志只保存在应用包内的私有目录（LocalState）里，
卸载即删除。网络请求只会发往这几类目标：1) 你粘贴的订阅 URL 自己的宿主；2) 你订阅里声明的
服务器；3) 少量不含任何身份信息的连通性探测（对公共 DNS 服务与一个域名做 TCP 握手，用来判断
隧道是否失效）；4) 内核默认使用的 DoH 解析器与一个只返回状态码的测速地址（都可在配置里替换）。
完整清单见隐私政策（地址填在提交的指定区域，不在这里重复）。

【系统要求与已知限制】
· 仅支持 x64 设备（内核的桥接库目前只出了 x64），暂不支持 arm64 设备。
· 需要 Windows 10 版本 1803（10.0.17763）或更高；已在 Windows 11 26100 上实测。
· 应用依赖 WinUI 2.8 与 VCLibs 14.00 框架包，由 Microsoft Store 自动处理。
· 与其他 VPN/代理客户端（例如同时接管默认路由的桌面代理工具）同时运行时可能互相抢占路由；
  建议同一时间只启用一条隧道。
· 这是一个仍在快速迭代的产品，个别边界场景（同时切换多条 VPN 连接等）仍在验证中。

【联系与反馈】
支持渠道：<【待你定：支持 URL 或邮箱】>
隐私政策：<【待你定：隐私政策 URL】>
```

### 3.4 产品功能（≤20 项，每项 ≤200 字符，别加自己的项目符号）

```
导入你自己的 Clash/mihomo 订阅链接
用 Windows 原生 VPN 平台建立隧道，无需管理员权限
不内置任何节点或加速服务
订阅分组与节点策略组选择
应用内查看内核状态与连接列表
一键诊断配置与控制端口一致性
拨号期间的连通性健康守护
订阅地址与日志只存在本机包内
clash:// 协议带入订阅链接
配套命令行工具远程查询与排障
```

### 3.5 "此版本中有哪些新增功能？"

**首次提交留空**（官方：「如果这是您首次提交应用，请将此字段留空」，出处见 §三 开头那份一览页面）。
后续更新才写，上限 1500 字符，届时从 `Docs/` 的批次记录里摘用户能感知的那几条。

### 3.6 分类与搜索项

- 类别：**工具 / Utilities and Tools**（页面若有"效率"或"系统工具"子类目选之；这是 VPN 客户端的常规归属）。
- 搜索项（7 个）：`clash` 、`mihomo` 、`vpn 客户端`、`订阅` 、`代理` 、`wintun 替代` 、`clash for windows`。
  ★ 注意别用 `wintun` 当卖点：本应用走的是系统 VPN 平台，不含 wintun 驱动，这条只作搜索词、
  说明文字里不提；若担心误导审核，可把第 6 项换成 `系统 vpn`。

---

## 四、隐私声明页（Partner Center 的隐私问卷）—— 逐条答案与依据

问卷条目名各版本页面略有差异，**答案本身**按下面这套口径勾，依据都是现读的：

| 问的问题 | 选 | 依据（可复核） |
| --- | --- | --- |
| 是否收集个人信息 / 是否向第三方分享 | **否** | 全仓 `grep` 只有两类 `HttpClient`：拉用户订阅（`Backend/SubscriptionManager.cs:113`）和打本机回环 REST（`Backend/Mihomo/MihomoController.cs:41-42`、`:595-596`、`Vpn/SessionReset.cs:83`、`Vpn/SessionWatchdog.cs:352`、`Vpn/ClashVpnPlugin.cs:2566`/`:2764`），**没有任何 telemetry / Analytics / ApplicationInsights 依赖**（本批现读，无匹配） |
| 是否有账号登录 / 需要邮箱 | **否** | 应用无账号体系 |
| 位置 / 相机 / 麦克风等传感器 | **否** | 清单未声明（`Package.appxmanifest:170-189` 只有网络 + VPN 四类） |
| 数据是否存储在本机 | **是**（仅本机、包内 LocalState） | 订阅与内核配置写 `LocalState`（`Docs/38` 与 `Backend/LocalStatePaths.cs`）；日志在 `LocalState/logs/app.log`、`plugin.log`（记忆条目 Rolling log channel） |
| 是否会传输"个人数据"（订阅 URL、节点名） | **只发往用户自己指定的服务器** | 订阅 URL 由用户输入，请求目标是 URL 自身的宿主；节点流量目标是用户订阅声明的服务器 —— 这条要在隐私政策里写明白，别写成"不联网" |
| 第三方广告 / 应用内购 | **无** | 包内无相关代码与依赖 |
| 数据删除 | **卸载即清除**（包目录随包移除） | MSIX 行为；注意我们侧发流程里"换签名证书=换包家族"那条不影响商店签名形态 |

**隐私政策 URL 是必填项**（策略 10.5.1：产品访问/收集/传输个人信息就必须有隐私政策，提交时要求填 URL；
出处同上那份策略页）。⇒ 见 §七-1，这条我给不了你，必须是你自己的一个公开可访问页面。
好消息：本应用零遥测，隐私政策可以写得很短，我可以在拿到托管位置后代你起草（要覆盖：收集什么、
用途、存储位置与保留期、第三方、用户如何控制与删除、变更通知）。

---

## 五、测试人员备注（Notes for certification testers）

策略 10.3.x 会要"可测试"：需要订阅才能跑通的产品，如果审核员没法验证拨号，第一次提交容易挂在"无法测试"
（Docs/29 §4-C 已记这条）。建议粘这段：

```
请先读这一段，能省很多来回：

1) 本应用是客户端，不自带任何服务器。完整验证"连接成功"需要一个可用的 Clash/mihomo 订阅链接，
   由用户自备。若你们没有测试凭据，请按第 3 步验证"无订阅时的界面与错误处理"，那部分不需要外网。
2) 首次使用：订阅页 → 粘贴订阅 URL → 拉取 → 为该订阅"建/重建 profile" → 点"连接 VPN"。
   系统会弹出 Windows 原生 VPN 连接确认框，同意后才会建隧道。
3) 不依赖网络的验收点：应用能正常打开并在几个页面间切换；诊断页会显示内核配置与 REST 控制端口的状态
   （未连接时显示"✗ REST API 不可达 (127.0.0.1:9090)"是正常的，因为内核未运行，不代表损坏）；
   删除订阅/删除 profile 不应留下系统 VPN 条目。
4) 若你们需要测试凭据以便验证真实拨号，请在反馈中说明，我们提供一个短期可用的测试订阅链接。
5) 已知限制：仅 x64；不支持 arm64；与同时接管默认路由的其他代理客户端并存时可能互相抢占，
   请在干净环境验证。
6) 日志位置（包内）：LocalState/logs/app.log 与 LocalState/logs/plugin.log，两个文件都要（判据行按调用路径分文件）。
```

★ 第 4 条要不要真的给一个测试订阅、给哪一份、给多久 —— 这是【待你定】，见 §七-4；
本仓里现成的那份 `RyjBM4AAk7gx`（星链机场）**是你自己的付费订阅**，我不擅自写进提交材料。

---

## 六、包上传（Packages）这一页要做的事与现状态

- 要传的包：`ClashUWP\AppPackages\ClashUWP_1.0.91.0_x64_Test\ClashUWP_1.0.91.0_x64.msix`
  （51,618,732 字节，`SHA256=30393F20…D0DDA4`，包标识 `8B8CC4F4.ClashUWP_1.0.91.0_x64__4tjvwvefxrz66`）。
  与保留身份一致（§一），架构 `AppxBundlePlatforms=x64`（`ClashUWP.csproj:115`）。

- ★ **签名这一条已经核掉了**（先前记为"未验"，现已现读官方页面订正）：
  [App package requirements for MSIX app](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/app-package-requirements)
  的 "Code signing for Microsoft Store submissions" 一节原文说了四件事：
  ①提交给商店的 MSIX/AppX **不需要**用 CA 根签书的证书；②商店在认证通过后**自动用微软证书重新签名**；
  ③不需要为提交提供 .pfx 或 .cer；④"the Store replaces any existing signature"。
  ⇒ **我们现在这份用 `FB3309A6…` 重签过的侧发包可以直接传**，`ClashUWP.csproj:98` 的
  `AppxPackageSigningEnabled=true` 与侧发签名形态**不用为了提交而改**；Docs/29 §4-B.3 那条待办
  在这里被官方页面**关掉了**（它只在"用 VS 的商店发布配置出包"那个语境里还有意义）。
  注意同一节的对立面：只有提交 **MSI/EXE 安装包**时才要求开发者自己 Authenticode 签 —— 我们不是这种形态。

- ★ 官方更建议传 **`.msixupload`** 而不是裸 `.msix`（同一页："For UWP apps, we recommend that you always upload the
  .msixupload or .appxupload file in the Packages page"）。`…_Test\` 目录里那份 87,284 字节的
  `ClashUWP_1.0.91.0_x64.appxsym`（压缩后的公开符号）就是 `.msixupload` 会带的东西 —— 不带的话
  Partner Center 的崩溃分析（Health reporting）没有符号可看。**做 upload 包这一步要走 VS / uwp-bridge 的
  PublishAppxPackage 通道（AGENTS.md 口径），不自制脚本。**

- ★ 顺带确认的两条硬规则（同一页）：①UWP 包版本号的**第四段必须为 0**（商店会自己改），
  我们 `1.0.91.0` 合规；②`.msix` 单包上限 25 GB、Block map 用 SHA-256，都无风险；
  ③清单里必须带上与开发者账号绑定的身份信息 —— 这正是 §一 那份 `Package.StoreAssociation.xml` 的作用，
  页面原话是"没有这些自动补进清单的信息，**可能会遇到包上传失败**"（所以我们这份关联文件别删，
  它现在是 .gitignore 里的未跟踪文件，重装/换机要记得它必须存在）。

- 截图：**一张都还没有**。包里的 `Assets\StoreLogo.png` 是 50×50（现读），一览要的是 ≥1366×768 的桌面截图，
  两者不是一回事。我可以下一步用 UIA + 窗口截图出 4 张 16:9（1920×1080）再按页面要求裁 —— 这需要应用在前台跑，
  不碰网络，安全。

- 语言：一览至少要有一种商店支持的语言（同一页的支持语言表里有 `zh-Hans`/`zh-cn` 与 `en-*`）；
  本次先只建 **中文（简体）** 一览，英文版等 §三 的文案翻好再补（多语言一览每套都要单独传截图）。

- 提交前本地跑一遍 WACK / `Windows App Certification Kit`（Docs/29 §4-C 的既有口径；
  同一页原文也把它列为"build 之前先测"）。这一步没做，且它会暴露 AOT/原生 dll 载荷问题；
  工具在你机器上是 VS 18 Community 带的，走 VS 通道跑。

- **我不会替你点"提交认证"**。填到可提交状态后停下来给你过目 —— 提交是会进入外部审核流程的动作。

---

## 七、【待你定】这 5 件事不解决就只能停在草稿

1. **隐私政策 URL**（必填）。你有现成页面吗？没有的话我按 §四 的事实代写一份，你放到任意可公开访问的地方
   （GitHub Pages / 你的博客）都行。
2. **支持 URL 或支持邮箱**（一览里的"联系人信息"）。§三-3.3 结尾留了占位。
3. **定价与可用市场**：默认建议 **免费**、市场全选或只选中国大陆。你定。
4. **是否给审核员提供测试订阅**：给的话给哪一条、有效期多久；不给就要接受 §五-3 那种"只验界面"的路径，
   第一次提交可能因此被退回。
5. **商店名**：已定为 `Nekovia`（2026-12-09）；包身份 `8B8CC4F4.ClashUWP` 是预留值，不随产品名改（§3.1）。

---

## 八、这一篇的可复核性

- 登录卡点：§一 表 1–4 条，全部是本批浏览器工具的实际返回（快照、网络列表、`evaluate_script` 结果）。
- 商店已保留：`Nekovia/Package.StoreAssociation.xml` 首行区与末段（§一 引用），
  与 `Package.appxmanifest:45-48`、`:53-54` 对得上。
- 零遥测：本批在 `Nekovia/**` 全量 grep `telemetry|Analytics|TrackManager|ApplicationInsights|WebSocket` 的
  实际命中清单（§四 表里列到具体行号），无匹配即无该依赖。
- 官方规格数字：§三 开头那段的四条 learn 链接 + §六 那条 [App package requirements for MSIX app](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/app-package-requirements)（含"商店会自动重签、不需要你提供 pfx"原文），均可点开核对。
- 没做/没验的：**§二 那段受限能力文案是我按代码现读写的，没有经过任何微软渠道预沟通，批不批不在我手里**；
  WACK 未跑；截图未生成；Partner Center 页面本身的字段名与顺序**没有一手截图**（登录没过去，§一），
  拿到会话后要先照页面实际字段核一遍再粘，页面若与本篇不一致**以页面为准**并在本篇订正。

## 九、隐藏次级入口与 HeadlessAppBypass 豁免工单文本（2026-10-23 增）

**为什么会多出这一节**：1.0.106 的臂 C 把 `vpnClient` 后台任务挂到了第二个 `<Application Id="VpnHost">` 上，
那个入口用 `AppListEntry="none"` 隐藏（修"关窗 2 s 断流"，见 Docs/53 §五）。本地打包/注册已证不拦，
但**商店包验收这一维会拦**：两家第三方一手写明"次级入口带 `AppListEntry="none"` 需要账号级 `HeadlessAppBypass`
豁免，否则 Store package validation rejects the submission"（原文与取法在 Docs/47 §四 T16/T17）。
该豁免**不是清单里可声明的能力**，是打在开发者账号上的标记 ⇒ 只能开支持工单问微软。

正在审的 `ClashUWP_1.0.91.0_x64` 那份是单入口、一个 `none` 都没有 ⇒ **本节对当前这次认证不影响**，
只在换成臂 C 的包之前必须二选一（取舍表在 Docs/53 §三 末）。

### 9.1 提交前自查（30 秒，别浪费一次工单往返）

先确认账号是否**已经**有豁免：随便打一个带 `AppListEntry="none"` 次级入口的包（我们现成的 1.0.106 就是），
走 Partner Center 的包验证。**通过 = 已有豁免，本节作废**；报"headless / 无权创建无头应用"字样 = 提交 9.2 的工单。
（我这边 0 样本，不知道我们账号有没有；这一步只能在你已登录的会话里做。）
   ★【2026-11-05 补】通道与范围口径已改：一手样本写的是**先发邮件 `storeops@microsoft.com` 带 Store ID，豁免在上传前打到产品上**，工单是退路 ⇒ 见 §十。本节那步自查的取舍（要不要先吃一次被拒换两个读数）挪到 §10.2。

### 9.2 工单正文（英文，直接粘）

> Subject: Request for the account-level HeadlessAppBypass waiver (hidden secondary Application entry, VPN plugin host)
>
> Product: Nekovia (appId 9NV6BMCQ21G1). Package identity: `8B8CC4F4.ClashUWP`, planned submission `1.0.106.0`, x64, MSIX.
>
> We need to keep a **secondary** `<Application>` entry in our package manifest hidden from the Start menu via
> `AppListEntry="none"`. The entry is not a user-launchable application: it is the activation host for the platform's
> `windows.backgroundTasks` / `<uap:Task Type="vpnClient" />` extensibility point, i.e. our VPN protocol plugin. It has
> no UI and cannot be launched by a user, so a Start-menu entry for it would only be a dead tile.
>
> This is exactly the shape of Microsoft's own UWP VPN plugin sample (`microsoft/UwpVpnPluginSample`,
> `CSharp/TestVpnPluginApp/Package.appxmanifest`), whose second `<Application Id="Plugin">` also carries
> `AppListEntry="none"` and hosts the `vpnClient` task, with the comment "vital to keep them running in two separate
> processes, so if one is closed, it won't terminate the other". We are not trying to ship a headless product:
>
> - our **primary** entry `<Application Id="App">` is visible in the Start menu, launches normally, and carries the whole
>   user experience. Reviewers can launch it, and the product is fully testable through it (Store policies 10.3, 10.4.2, 10.4.3 are satisfied by the primary entry).
> - separating the plugin host into its own Application entry is required for correct behaviour, not cosmetics: with the
>   task hosted on the primary entry, closing the app window tears down the VPN tunnel for about 2 seconds.
>
> Request: grant the account-level HeadlessAppBypass waiver for this developer account so that package acceptance
> validation accepts the hidden secondary entry. If the waiver is not available for our account type, please tell us the
> supported alternative; our fallback would be to remove `AppListEntry` and ship a Start-menu item named
> "Nekovia VPN 插件宿主" that does nothing when clicked, which we believe is worse for users.
>
> Relevant capability: `networkingVpnProvider` (VPN plugin) — its submission-time justification is handled separately.

### 9.3 工单正文（中文对照，若选中文工单）

主题：为开发者账号申请 HeadlessAppBypass 豁免（清单中次级 `<Application>` 入口需以 `AppListEntry="none"` 隐藏）
产品：Nekovia，appId `9NV6BMCQ21G1`，包身份 `8B8CC4F4.ClashUWP`，拟提交 `1.0.106.0` x64 MSIX。
被隐藏的入口不是可启动应用，而是平台 `windows.backgroundTasks` / `vpnClient` 扩展点的激活宿主（我们的 VPN 协议插件），
无 UI、用户点击无意义。该形状与微软官方 `UwpVpnPluginSample` 的清单逐字一致（sample 的第二个 `<Application Id="Plugin">`
同样 `AppListEntry="none"` 并承载 `vpnClient` 任务）。主入口 `App` 可见、可正常启动、承载全部用户体验，
策略 10.3 / 10.4.2 / 10.4.3 的可测可启动要求由主入口满足。请求：为本账号授予该豁免；
若本账号类型不可得，请告知受支持的做法 —— 我们的退路是删掉 `AppListEntry`、发一条点击无反应的
"Nekovia VPN 插件宿主"开始菜单项，这对用户是更差的结果。

### 9.4 本篇这一节的可复核性

- T16/T17 原文与取法逐字记在 Docs/47 §四；官方 sample 清单原文取法记在 Docs/53 §五.①。
- **没有一手的部分**（照 §八 的老规矩明写）：工单该选哪个类目、多久答复、个人开发者能否拿到 —— 我一次都没走过，
  进到 Help + support 之后**以页面实际类目为准**，别照抄任何别人猜的类目名。
- 9.1 那步没做（要你的登录会话），所以本节既不是"必须提交"也不是"不必提交"，是一张等你按下按钮的表。

## 十、HeadlessAppBypass 邮件版（primary 通道，2026-11-05 增）

§9.2/§9.3 那张工单 2026-10-23 提交（`2610230060002631`，Open）到今天第 13 天无回音。本轮取证改了两件事（证据在 [Docs/47 §四 T18/T19/T20](47-唯一数据源-清单与进程实例模型-多实例与无头口径.md)、§十一）：

1. **通道有主次**：一手样本给的是先发邮件到 `storeops@microsoft.com`（NanaZip 作者本人走通过、confy 把它列为 primary），工单是约两周无回音之后的退路 ⇒ **本节的邮件和 §9.2 的工单并行，不撤工单**。
2. **打标范围是产品，不是账号**：一手报错写 "associated to **this app**"、批准回信写 "for the requested **product**"、申请时要给的就是 12 字符 Store ID。§9.2 工单标题里的 "account permission" 比对方能给的口径宽，邮件正文按产品写。
3. **时序**：豁免要**在上传包之前**打到产品上（T18 原话，作者自己限定 as of December 2021）⇒ 上传一次被拒的包不是前置条件，但也别把它当"免费的自查"，见下面 §10.2。
4. ⚠️ `partnerops@microsoft.com` 是历史无应答的死地址（T19 点名），别投。官方文档里 `storeops@microsoft.com` 只出现在 OEM 预装包咨询页，这条豁免用途**没有任何官方页面背书**，只有账号自述 ⇒ 按"通道可能已变"来用，不回音就退回 §9.2 工单加催。

### 10.1 邮件正文（英文，直接粘；storeops 是全球信箱，用英文）

收件人：`storeops@microsoft.com`
主题：`HeadlessAppBypass waiver request for product 9NV6BMCQ21G1 (Nekovia)`
（★ 若沿用 2026-11 的原邮件线程，对方看到的旧主题里写的是当时的名字 ClashUWP；正文以 Nekovia 为准。）

> Store ID (12-character app ID): **9NV6BMCQ21G1**
> Product: Nekovia — Windows UWP/MSIX app, x64, free.
> Package/Identity/Name: `8B8CC4F4.ClashUWP`
> Package/Identity/Publisher: `CN=A19C62A9-1AA6-44AB-9F57-2DE6C380D9C9`
> Package Family Name: `8B8CC4F4.ClashUWP_4tjvwvefxrz66`
> Publisher display name: 云漠星
> Package version we will submit once the waiver is enabled: `1.0.144.2`
>
> Request: please enable the **HeadlessAppBypass** waiver for this product **before we upload the package**.
>
> What we need it for: our package manifest has two `<Application>` entries.
>
> - `<Application Id="App">` — the primary entry. It is visible in the Start menu, launches normally and carries the
>   entire user experience. Store policies 10.3, 10.4.2 and 10.4.3 are satisfied by this entry; reviewers can test the
>   product through it.
> - `<Application Id="VpnHost">` — a **secondary** entry that we want to hide with `AppListEntry="none"`. It is not a
>   user-launchable application. It exists only as the activation host for `windows.backgroundTasks` /
>   `<uap:Task Type="vpnClient" />`, i.e. our VPN protocol plugin, which by design has no UI. Giving it a Start-menu
>   entry would only add a dead tile.
>
> This is the shape Microsoft's own VPN plugin sample ships: `microsoft/UwpVpnPluginSample`,
> `CSharp/TestVpnPluginApp/Package.appxmanifest` — its second `<Application Id="Plugin">` also carries
> `AppListEntry="none"` and hosts the `vpnClient` task, with the comment "vital to keep them running in two separate
> processes, so if one is closed, it won't terminate the other". Keeping the plugin host in its own entry is required
> for correct behaviour: when the `vpnClient` task is hosted on the primary entry, closing the app window tears the VPN
> tunnel down for about two seconds.
>
> We are not shipping a headless product — the package has a visible, launchable UI. We are only hiding the secondary
> entry. Locally, `Add-AppxPackage` registers this manifest without any problem, so this is a Store-side waiver request
> only.
>
> A Partner Center support ticket is already open for the same request: **2610230060002631** (created 2026-10-23,
> "App Management"). Replies there go to yunmoxinghe@outlook.com. Please feel free to consolidate the two.
>
> If the waiver is not available for this product, please tell us the supported alternative. Our fallback is to drop
> `AppListEntry` and ship a Start-menu item named "Nekovia VPN 插件宿主" that does nothing when clicked, which we
> believe is worse for users.

### 10.2 要不要先上传一次做自查（§9.1 那步）

§9.1 那个"先打一个带 `none` 的包看产品有没有豁免"的自查仍然有效，但按 T18 的时序，**预期结果是吃一次包验收拒绝**，拿到的是"这账号/产品有没有豁免 + 回显原文"两个此前 0 样本的读数。取舍归你：

- 想省一次被拒：先发 §10.1 邮件，等回信（成功标志是那句 "We have enabled the HeadlessAppBypass waiver for the requested product"），再上传臂 C 的包。
- 想立刻确定：直接上传 1.0.144.2（或任一 `1.0.x` 臂 C 包）。被拒不消耗商品，也不影响 §10.1 的申请；被拒的原文正好是要贴在工单/邮件里的那段。
- ⚠️ 我没做也做不了这一步：要你的 Partner Center 登录会话，我不碰你的账户页。Docs/42 记过"上传包的内层版本会被陈旧清单钉死"那一类回显，与本节是两件事，别混。

### 10.3 本节的可复核性

- T18 原文取法、T19/T20 的仓库与文件路径、逐字引文都在 [Docs/47 §四](47-唯一数据源-清单与进程实例模型-多实例与无头口径.md) 与 §十一。
- **本节一手的部分**：身份五项以 `Nekovia/Package.StoreAssociation.xml` 与装机 `Get-AppxPackage` 为准 ——
  Store ID `9NV6BMCQ21G1`、预留包身份 `8B8CC4F4.ClashUWP`、Publisher `CN=A19C62A9-1AA6-44AB-9F57-2DE6C380D9C9`、
  PFN `8B8CC4F4.ClashUWP_4tjvwvefxrz66`、PublisherDisplayName `云漠星`。
  ★ 源清单的 `Identity/@Publisher` 在**本机侧发**档里会是本地证书 Subject（例如 `CN=云漠星`），
  出商店上传包时按 Docs/90 §四 临时换成上面的商店 Publisher；两格一起改、出完改回。
  `VpnHost` 与 `AppListEntry="none"` 现读于 `Nekovia/Package.appxmanifest` 的 `VpnHost` 段（不写死行号，避免漂）。
- **仍非一手的部分**：`storeops@microsoft.com` 在 2026 年是否仍受理、多久回、个人开发者拿不拿得到 —— 全部是别人账号的自述，我们自己 0 回音样本；工单类别（§9.2 用的 App Management）与 T19 推荐的 Account Management 不一致，**以页面实际类目为准**。

## 十一、reportapp@microsoft.com 回表（2026-11-05 当天有回音，★ 目前唯一一条我们自己走通的通道）

事实订正两条，都推翻了本篇此前的判断：

1. **`reportapp@microsoft.com` 不是"被拒之后的申诉口"，是 HeadlessAppBypass 的正口。**我们 2026-11-05 11:03 发出、当天就收到《Store Certification Team》的九项表单，**没有任何一次被拒记录**作前置 ⇒ §十 那句"storeops 是 primary"是按别人的自述排的序，我们自己的实测次序相反。
2. **表单卡的是材料，不是形状。**它要的是：隐私政策 **URL**（必填）+ 开发者网站或支持联系方式（至少一项）+ "政策与联系方式已写进提交"的确认 + 三段"为什么要无头 / 为什么对用户必要 / 后台到底干什么"。发出时前三项我们都缺 ⇒ 本节按现状补齐。

### 11.1 补上的材料

- **隐私政策已成文并托管**：[Docs/PrivacyPolicy.md](PrivacyPolicy.md)，推到公开仓库后 URL =
  `https://github.com/yunmoxinghe/Nekovia/blob/main/Docs/PrivacyPolicy.md`。
  ★ 这一版**订正了旧口径**：Docs/42 §3.2 贴进"文本"框那 993 字写的是"网络请求只可能到达订阅宿主与订阅声明的代理服务器两类目标"—— 现读代码不成立，还漏了三类：连通性/健康探针（`HealthMonitor.cs:380-383`、`PhysicalNetworkProbe.cs:59-62`、`GracefulTeardown.cs:350-352`：223.5.5.5 / 119.29.29.29 / 114.114.114.114 / 223.6.6.6 / 119.28.28.28 / 8.8.8.8 / 1.1.1.1 / www.baidu.com 的 TCP 握手）、内核默认下发的 DoH 解析器（`KernelConfig.cs:264-265`：doh.pub、dns.alidns.com、223.5.5.5、223.6.6.6）、分组测速 URL（`MihomoController.cs:752`/`:1053`：`http://www.gstatic.com/generate_204`）。新版逐条列出并明写"这些都不是开发者运营的"，另加一张"谁能看到什么"表。
- **支持联系方式**：`yunmoxinghe@outlook.com`（2026-11-05 定）。Developer Website 用仓库 `https://github.com/yunmoxinghe/Nekovia`（公开，源码可核 §11.2 第 9 项里那些"零遥测"的说法）。

### 11.2 回信正文（英文，直接粘；收件人保持原线程 reportapp@microsoft.com）

主题沿用原线程：`RE: [EXTERNAL] HeadlessAppBypass waiver request for product 9NV6BMCQ21G1 (ClashUWP)`。
（原线程主题里的 ClashUWP 是**当时名称**，保留以便对方按原线程检索；正文改用 Nekovia。）

> Thank you for the fast reply. Here are the nine items.
>
> **1. App name:** Nekovia
> **2. Store ID:** 9NV6BMCQ21G1
> **3. Privacy Policy URL:** https://github.com/yunmoxinghe/Nekovia/blob/main/Docs/PrivacyPolicy.md
> (The English half is the second section of the same page; plain-text version:
> https://raw.githubusercontent.com/yunmoxinghe/Nekovia/main/Docs/PrivacyPolicy.md )
> **4. Developer Website:** https://github.com/yunmoxinghe/Nekovia — the public source repository of this app. I do
> not run a separate marketing site; the repository is what a reviewer or user would read in order to verify the claims
> below.
> **5. Support Contact:** yunmoxinghe@outlook.com
> **6. Confirmation that the Privacy Policy URL and the Developer Website / Support Contact are included in the product
> submission:** Confirmed. On the Partner Center submission for this product, the Properties page now uses the
> **privacy policy URL** option with the link in item 3, and the Store listing's support info carries the contact in
> item 5 and the link in item 4. (An earlier draft of this product used the free-text privacy-policy option instead of
> a URL; that text has been replaced by the hosted page above.)
>
> **7. Why does your app require to work this way with headless execution, and how are you using it?**
>
> Our manifest contains two `<Application>` entries, and only the **secondary** one is hidden.
>
> - `<Application Id="App">` is the primary entry: visible in the Start menu, launches normally, and carries the entire
>   user interface. Everything a reviewer or a user can do with Nekovia is done through it, so Store policies 10.3,
>   10.4.2 and 10.4.3 are satisfied by this entry alone.
> - `<Application Id="VpnHost">` exists solely as the activation host for the platform extensibility point
>   `windows.backgroundTasks` / `<uap:Task Type="vpnClient" />`, i.e. our VPN protocol plugin. It has no UI, contains no
>   user-facing command, and cannot meaningfully be launched — a Start-menu tile for it would be a dead tile, which is
>   the only reason we ask for `AppListEntry="none"`.
>
> How it is used: when the user turns the VPN on, Windows activates the `vpnClient` task inside that entry's process.
> The plugin then runs the data plane — routing, DNS handling, and forwarding through the proxy servers defined by the
> user's own subscription — for the duration of the session the user started. When the user disconnects, from our UI or
> from Windows Settings, the session and the task end.
>
> Why it must be a separate entry rather than hosted on the primary one: with the `vpnClient` task declared on the
> primary entry, closing the app window tore the tunnel down after roughly two seconds, because the host process is
> terminated together with the UI. That is a real defect, not a preference — the user believes they are behind a VPN
> while their traffic has already fallen back to the clear network. Microsoft's own sample documents the same
> conclusion: `microsoft/UwpVpnPluginSample`, `CSharp/TestVpnPluginApp/Package.appxmanifest`, whose second
> `<Application Id="Plugin">` likewise carries `AppListEntry="none"` and hosts the `vpnClient` task, with the comment
> "vital to keep them running in two separate processes, so if one is closed, it won't terminate the other".
> So we are not asking to ship a headless product; we are asking to hide one manifest entry that the VPN platform itself
> requires.
>
> **8. We would also like to understand why this is essential for users since it bypasses Store controls meant to
> empower and inform users?**
>
> The control at stake is "every application in the package shows up as a launchable tile". In our case that control
> buys the user nothing and actively misleads them: a second tile labelled "Nekovia VPN plugin host" that does nothing
> when clicked looks like a broken app, and most users would read it as two apps.
>
> What the user keeps regardless of the waiver:
> - the tunnel stays alive while the window is closed, which is what a VPN is for — the alternative is that their
>   traffic silently becomes unprotected;
> - the connection state is visible in Windows Settings > Network & internet > VPN, which is the OS's own surface for
>   this plugin class, plus a live status notification from our app that carries a disconnect action;
> - a privacy policy (item 3) that states in plain language what the background component is, when it runs, and what it
>   sends where;
> - the restricted capability `networkingVpnProvider` is declared and justified in the submission, so the platform's own
>   review still sees exactly which entry point is being used.
>
> Nothing about informing or empowering the user is lost by hiding a non-launchable host; the only thing lost is a dead
> tile. Our fallback if the waiver is unavailable is to remove `AppListEntry="none"` and ship that dead tile, which we
> consider the worse outcome for users — that is why we are asking first.
>
> **9. What does the background app do and how are you limiting it to only what's necessary to protect user safety and
> privacy?**
>
> What it does: only the `vpnClient` protocol plugin — routing, DNS handling, and forwarding of the traffic the tunnel
> captures, according to the rules in the user's own subscription.
>
> How it is limited:
> - **One background task, one trigger.** `<uap:Task Type="vpnClient" />` is the only task declared in the manifest.
>   There is no time-triggered, maintenance, push or background-execution task and no startup-task registration. The
>   hidden entry is activated by the VPN platform, and only for a session the user started.
> - **Least privilege.** The package declares `internetClient`, `internetClientServer`, `privateNetworkClientServer` and
>   the restricted capability `networkingVpnProvider`. It does **not** declare `runFullTrust` or `broadFileSystemAccess`,
>   and has no `packagesManagement` or `appDiagnostics` access.
> - **No data leaves toward us.** Zero telemetry, no analytics/ads/crash SDK, and no code path that contacts a developer
>   server — the source is public precisely so this claim can be checked. Everything the app stores (subscription URLs
>   and the configurations they deliver, settings, and local rolling logs) stays in the package's own `LocalState` folder
>   and is removed on uninstall; there is no server-side record for us to hold or to delete.
> - **Bounded outbound destinations.** Requests can only reach: the host of the subscription URL the user typed; the
>   proxy servers the user's subscription declares; a small set of connectivity probes that are bare TCP handshakes with
>   no payload and no identifying information (the public resolvers 223.5.5.5, 119.29.29.29, 114.114.114.114, 223.6.6.6,
>   119.28.28.28, 8.8.8.8, 1.1.1.1 and www.baidu.com), used solely to decide whether to redial or to tear down;
>   DNS-over-HTTPS resolvers (doh.pub, dns.alidns.com, 223.5.5.5, 223.6.6.6), which carry the domain names being
>   resolved and which the user can replace; and one status-code-only latency-test URL
>   (`http://www.gstatic.com/generate_204`) issued through the user's own nodes. All of these are enumerated in the
>   privacy policy, together with a table of who can see what at each step.
> - **The local control plane stays local.** The embedded kernel's REST controller binds to `127.0.0.1` only, so the
>   tunnel is not exposed to the LAN or the internet.
> - **User-visible and user-stoppable.** Connection status is surfaced in the app and in a notification with a
>   disconnect action, and the session can be stopped from Windows Settings without opening the app.
>
> Two housekeeping notes:
> - A Partner Center support ticket for the same request is still open: **2610230060002631** (created 2026-10-23,
>   category App Management). Please consolidate it with this thread if that is easier.
> - Per the guidance we have seen, the waiver has to be enabled on the product **before** the package containing the
>   hidden entry is uploaded, so we are holding the upload until you confirm.
>
> yunmoxinghe@outlook.com

### 11.3 按下发送之前必须真做完的三件事（否则第 6 项是假话）

1. **推送政策文件**：★ **2026-11-05 已完成** —— 提交 `5b620d4`（只含 `Docs/PrivacyPolicy.md` 一个文件），`origin/main` 已到该提交；`blob` 与 `raw` 两条 URL 匿名 `curl` 均 **200**，英文版在同一页内。⚠️ 本轮第一次 `git commit` 把索引里**先前已暂存**的 `ClashUWP/{Backend => Vpn}/ProcessLookupProbe.cs` 一起带了进去（裸 commit 提交的是索引），已 `git reset --soft HEAD~1` 撤回重做，改用 `git commit --only -- Docs/PrivacyPolicy.md`；那条 rename 现仍在暂存区未动。⇒ 教训：**工作区有大片在途改动时，提交新文件一律带 `--only <路径>`，并在 push 前看 `git show --stat`。** 政策 URL = `https://github.com/yunmoxinghe/Nekovia/blob/main/Docs/PrivacyPolicy.md` 现在就是第 3 格能填的真链接。
2. **隐私政策换分支**：★ **2026-11-05 实机订正点位** —— 那条带"是/否"单选和"网址"输入框的东西在**商店列表 → 隐私声明和自定义条款**这一页（截图实证：选了"是"之后"网址"变必填、红字"此项为必填项"），**不是**我先前说的"概览里的性质/属性行"；两处名字都像"属性"，我当时把它们合成一处了。Docs/42 §3.2 记的"当初贴 993 字文本"那一处若要一并核销，得另找它的入口，别默认这页填了 URL 那处就自动同步。
   粘的值与九项表第 3 格**逐字一致**：`https://github.com/yunmoxinghe/Nekovia/blob/main/Docs/PrivacyPolicy.md`（别带尾随空格；`raw.githubusercontent.com` 那条也通，但商店页是给人点开的，用 blob）。
   ⚠️ 这一步改的是已进审核的材料 —— 当前那次认证还在审（Docs/42 §一），要不要现在改这一份、还是等结果，归你定。
3. **支持信息填上**：★ **2026-11-05 点位定死（官方页 + 用户实机两路）** —— 用户已把"商店列表"整页翻完，**该页没有支持信息块**；官方 [为 MSIX 应用创建应用提交](https://learn.microsoft.com/zh-cn/windows/apps/publish/publish-your-app/msix/create-app-submission) 的"**属性页**"字段表逐字列出：类别（必需）／子类别（不是必需）／辅助类别（不是必需）／**隐私策略 URL**（"如果你的应用收集/传输个人信息，则需要"）／**网站**（不是必需）／**支持联系方式**（"如果您的产品在 Xbox 上可用，则为必需"）。⇒ 去顶部那个与"年龄分级/套餐/提交选项"并排的"**属性**"页签，找"网站"和"支持联系方式"两个框：网站 = `https://github.com/yunmoxinghe/Nekovia`，支持联系方式 = `yunmoxinghe@outlook.com`（官方口径允许 URL 或邮箱二选一，电话留空；我们不上 Xbox 所以这条选填，但 §11.2 第 6 项要的就是它）。⚠️ 若属性页里另有一格"隐私策略 URL"，它与"商店列表 → 隐私声明和自定义条款"那格是**两个入口**，填同一条链接、别一处文本一处 URL。
   ★ 同页 FAQ（[将应用提交到 Microsoft Store](https://learn.microsoft.com/zh-cn/windows/apps/publish/faq/submit-your-app)）逐字写着"**说明字段不支持可单击的链接**……要在应用提交的**指定区域**中包括 URL 和支持信息" ⇒ 描述正文里贴的那两条 URL 只是给人抄的纯文本，第 6 项"已写进提交"要靠上面这些指定区域；别拿描述当依据。
   ⚠️ 官方两页正文我这轮**没能逐字打开**（本机 `curl` 到 learn.microsoft.com 报 schannel 握手失败 0x35，WebFetch 同站点亦失败 —— 与本仓 Docs 记过的"常驻 wintun 抢默认路由污染可达性"同形），上面引文来自搜索给出的官方页摘要；填之前以页面实际标签为准。
   （先前记的"一览里的'联系人信息'"作废：现界面商店列表页无此块。另记一条实机排除：**"提交选项"这一页只有"受限功能"和"硬件模拟器"两块**，受限功能现读为已勾选并显示"符合（网络VPN提供程序）"，那是 §二 那道真门，与本节无关。）

这三步都要你的登录会话，我不碰。做完再发 11.2，第 6 项才站得住。

### 11.4 本节的可复核性

- **一手**：九项表单原文、发出与收到回音的时间（2026-11-05 11:03 发、同日回）都在本线程邮件里；身份五项见 [Docs/47 §十一](47-唯一数据源-清单与进程实例模型-多实例与无头口径.md)；`VpnHost` / `AppListEntry="none"` / `vpnClient` 现读于 `Nekovia/Package.appxmanifest` 的 `VpnHost` 段；探针与 DoH 端点逐条给到文件行号（§11.1）。
- **非一手、别当承诺**：批不批、多久批、个人开发者能否拿到仍是 0 样本（回音 ≠ 批准）。第 7/8 项里"关窗 2 秒断流""臂 A / 臂 B 在注册期被拒 `0x80080204`"的表述来自 [Docs/53](53-关窗2秒断联-臂A臂B注册期被拒-臂C把插件宿主挪到第二个Application入口已修好-1.0.102实验-1.0.106修复.md)，是本机实测，不是官方结论。

### 11.5 逐格可粘贴纯文本（★ 微软给的是九格表单，不是邮件正文；本节是把 §11.2 拆进格子里，去掉 markdown 装饰）

1. App name

```
Nekovia
```

2. Store ID

```
9NV6BMCQ21G1
```

3. Privacy Policy URL

```
https://github.com/yunmoxinghe/Nekovia/blob/main/Docs/PrivacyPolicy.md
```

4. Developer Website (if any)

```
https://github.com/yunmoxinghe/Nekovia
```

5. Support Contact (if any)

```
yunmoxinghe@outlook.com
```

6. Please confirm the provided Privacy Policy URL and Developer Website/Support Contact are included in the product submission

```
Confirmed. The Properties page of this submission now uses the "privacy policy URL" option with the link in item 3 (an earlier draft used the free-text option; that text has been replaced by the hosted page), and the Store listing's support info carries the contact in item 5 and the link in item 4.
```

⚠️ 这一格在 §11.3 那三步（推政策、属性页换 URL 分支、一览填支持信息）真做完之前不能填 Confirmed；没做完就填 `Will be entered in the submission before the package containing this entry is uploaded.`

7. Why does your app require to work this way with headless execution and how you are using it?

```
Our manifest has two Application entries and only the secondary one is hidden.

Application Id="App" is the primary entry: visible in the Start menu, launches normally, and carries the entire user interface, so Store policies 10.3, 10.4.2 and 10.4.3 are satisfied by this entry alone.

Application Id="VpnHost" exists solely as the activation host for the platform extensibility point windows.backgroundTasks / <uap:Task Type="vpnClient" />, i.e. our VPN protocol plugin. It has no UI, contains no user-facing command, and cannot meaningfully be launched; a Start-menu tile for it would be a dead tile, which is the only reason we ask for AppListEntry="none".

How it is used: when the user turns the VPN on, Windows activates the vpnClient task inside that entry's process. The plugin runs routing, DNS handling and forwarding through the proxy servers defined by the user's own subscription, for as long as the session the user started. When the user disconnects, from our app or from Windows Settings, the session and the task end.

Why it must be a separate entry: with the vpnClient task declared on the primary entry, closing the app window tore the tunnel down after roughly two seconds, because the host process is terminated together with the UI. That is a defect, not a preference: the user believes they are behind a VPN while their traffic has already fallen back to the clear network. Microsoft's own sample documents the same conclusion: microsoft/UwpVpnPluginSample, CSharp/TestVpnPluginApp/Package.appxmanifest, whose second Application Id="Plugin" likewise carries AppListEntry="none" and hosts the vpnClient task, with the comment "vital to keep them running in two separate processes, so if one is closed, it won't terminate the other".

We are not asking to ship a headless product; we are asking to hide one manifest entry that the VPN platform itself requires.
```

8. We would also like to understand why this is essential for users since it bypasses Store controls meant to empower and inform users?

```
The control at stake is "every application in the package shows up as a launchable tile". In our case that control buys the user nothing and actively misleads them: a second tile labelled "Nekovia VPN plugin host" that does nothing when clicked looks like a broken app, and most users would read it as two apps.

Everything that actually informs and empowers the user is kept:
- the tunnel state is visible in Windows Settings > Network & internet > VPN, which is the operating system's own surface for this plugin class, plus a live status notification from our app that carries a disconnect action, so the session can be stopped without opening the app;
- the restricted capability networkingVpnProvider is declared and justified in the submission, so the platform's review still sees exactly which entry point is being used;
- the privacy policy in item 3 states in plain language what the background component is, when it runs, and what it sends where.

Why the behaviour itself is essential: a VPN whose tunnel dies two seconds after the window closes silently exposes the user's traffic. That is a safety problem, not a convenience one.

Our fallback if the waiver is unavailable is to remove AppListEntry="none" and ship that dead tile, which we consider the worse outcome for users. That is why we are asking first.
```

9. What does the background app do and how are you limiting it to only what's necessary to protect user safety and privacy?

```
What it does: only the vpnClient protocol plugin, i.e. routing, DNS handling and forwarding of the traffic the tunnel captures, according to the rules in the user's own subscription.

How it is limited:
- One background task, one trigger. <uap:Task Type="vpnClient" /> is the only task declared in the manifest. There is no time-triggered, maintenance, push or background-execution task and no startup-task registration. The hidden entry is activated by the VPN platform, and only for a session the user started.
- Least privilege. The package declares internetClient, internetClientServer, privateNetworkClientServer and the restricted capability networkingVpnProvider. It does not declare runFullTrust or broadFileSystemAccess, and has no packagesManagement or appDiagnostics access.
- No data leaves toward us. Zero telemetry, no analytics, advertising or crash SDK, and no code path that contacts a developer server; the source repository in item 4 is public precisely so this claim can be checked. Everything the app stores (subscription URLs and the configurations they deliver, settings, and local rolling logs) stays in the package's own LocalState folder and is removed on uninstall, so there is no server-side record for us to hold or delete.
- Bounded outbound destinations. Requests can only reach: the host of the subscription URL the user typed; the proxy servers the user's subscription declares; a small set of connectivity probes that are bare TCP handshakes with no payload and no identifying information (223.5.5.5, 119.29.29.29, 114.114.114.114, 223.6.6.6, 119.28.28.28, 8.8.8.8, 1.1.1.1 and www.baidu.com), used solely to decide whether to redial or to tear down; DNS-over-HTTPS resolvers (doh.pub, dns.alidns.com, 223.5.5.5, 223.6.6.6), which carry the domain names being resolved and which the user can replace; and one status-code-only latency-test URL, http://www.gstatic.com/generate_204, issued through the user's own nodes. All of these are enumerated in the privacy policy, together with a table of who can see what at each step.
- The local control plane stays local. The embedded kernel's REST controller binds to 127.0.0.1 only, so the tunnel is not exposed to the LAN or the internet.
- User-visible and user-stoppable, as described in item 8.

One limitation we cannot promise away: the subscription provider and the node operator are services the user chooses; their retention policies are disclosed in the privacy policy but are not ours to control.
```

表单若另有一栏自由留言/附件说明，补一句：`A Partner Center support ticket for the same request is open: 2610230060002631 (2026-10-23, App Management). Per the guidance we have seen the waiver must be enabled on the product before we upload the package containing the hidden entry, so we are holding the upload until you confirm.`

---

## 十二、2026-11-11 轮回表：工单回了，而且**带着一次真拒绝**（★ 口径必须换，§11.5 那份不能再照粘）

### 12.0 这次回音是谁、回了什么（一手原文与逐条取证在 [Docs/89 §一 / §二](89-商店一手拒绝原文-单入口临时版出包-九项表怎么填-1.0.158.md)）

- 回的是**工单** `2610230060002631`（2026-10-23 提，第 19 天回），发件 `supportmail@techsupport.microsoft.com`（DevCenter Support），**不是** §十/§十一 那条 `reportapp` 线程。
- 信里装着**两件不同的事**：① 一次认证未通过，点名 `Policies 10.6.3 Capabilities` + `10.1.1.11 On Device Tiles`，申诉去向又指回 `reportapp@microsoft.com`；② 工程团队要 6–9 格材料才继续启用豁免。1–5 格**微软已替我们填好**。
- ★ 她那句"您的提交被拒是因为缺少与 Headless App 配置相关的权限，**对吗？**"是**问句**（英文原句以 `is that correct?` 收尾）。**"因为缺豁免所以被拒"目前没有任何一手文字支撑**，回表里别把它当已确认的因果写进去。
- ★ **那两个政策编号在公开政策页查不到**：v7.20 现行页与归档 v7.16.1 两版都逐字打开过 —— `10.6 Capabilities` 整节只有一段、无 `.3` 子条；`10.1.1` 是 8 条无编号 bullet、无 `.11`；全页搜 `On Device Tiles` **0 命中**。⇒ **本轮所有对外文本一律引用条文原文或不引用编号**，别写"per policy 10.6.3"。

### 12.1 口径为什么必须换（这是本节存在的全部理由）

§11.5 第 7 格第一句是 `Our manifest has two Application entries and only the secondary one is hidden.`
**现在这句话不成立了**：为了让商店先过，1.0.158.0 出的是**单入口包**（第二个入口整块撤下，`vpnClient` 挂回唯一可见入口）。
⇒ 表里再写"两个入口、隐藏了第二个"就是给审核侧一份**和上传的包不符**的描述。新的说法：**当前包里没有隐藏入口；我们申请豁免是为了在下一个版本把它加回来。**

### 12.2 逐格可粘贴纯文本（★ 用这份，别用 §11.5）

1. App name

```
Nekovia
```

2. Store ID

```
9NV6BMCQ21G1
```

3. Privacy Policy URL

```
https://github.com/yunmoxinghe/Nekovia/blob/main/Docs/PrivacyPolicy.md
```

4. Developer Website (if any)

```
https://github.com/yunmoxinghe/Nekovia
```

5. Support Contact (if any)

```
yunmoxinghe@outlook.com
```

6. Please confirm the provided Privacy Policy URL and Developer Website/Support Contact are included in the product submission

★ 两版选一发，**按属性页那两格的真状态选**（政策 URL 那一处 2026-11-05 已实机落地，走的是 URL 分支不是自由文本，见 §11.3 第 2 条）：

**6-a —— 属性页「网站 / 支持联系方式」两格确实已填**（在你已登录的会话里看一眼才算，我核不到）：

```
Confirmed. The privacy policy URL in item 3 is entered in this product's submission on the Store listing's "Privacy policy and custom terms" page using the URL field (not the free-text option). The website in item 4 and the support contact in item 5 are entered on the submission's Properties page.
```

**6-b —— 那两格还没填 / 页面上找不到**（诚实版，信息量比光秃秃的 "Will be entered" 大）：

```
Partly. The privacy policy URL in item 3 is already in the submission: the Store listing's "Privacy policy and custom terms" page uses the URL field with exactly that link (it previously used the free-text option; that text was replaced by the hosted page). The website in item 4 and the support contact in item 5 are published on that privacy policy page and in the public repository, and I am adding them to the submission's Properties page fields as well. I would rather say "not yet" here than confirm a field I have not filled.
```

7. Why does your app require to work this way with headless execution and how you are using it?

```
First, so your read of the package is not wrong: the package currently in certification (version 1.0.158.0) contains exactly ONE Application entry, it is visible in the Start menu, and it declares no AppListEntry attribute at all. There is nothing hidden in the package we submitted, which is why we did not wait for the waiver before uploading it.

We are asking for the waiver for the NEXT version. The app is a VPN client whose data plane is a windows.backgroundTasks / <uap:Task Type="vpnClient"/> protocol plugin. In the current single-entry shape that plugin is hosted in the same process as the user interface, and measured on a real machine that costs a defect: closing the app window makes the platform cancel the session and re-dial, and for about two seconds the user's traffic goes out on the clear network while the UI still looks connected. A VPN that silently unprotected traffic for two seconds every time you close the window is a safety problem, not a cosmetic one.

The fix the platform itself documents is a second Application entry that hosts only the vpnClient task, so the session survives the UI process. Microsoft's own sample does exactly this: microsoft/UwpVpnPluginSample, CSharp/TestVpnPluginApp/Package.appxmanifest declares a second <Application Id="Plugin"> with AppListEntry="none" carrying the vpnClient task, commented "vital to keep them running in two separate processes, so if one is closed, it won't terminate the other".

We tried to avoid needing the waiver at all, and both alternatives fail at manifest registration on a real machine (error 0x80080204, from the registry step, not from a design opinion):
- keeping one entry and marking it uap10:SupportsMultipleInstances="true" while the vpnClient extension still declares Executable is rejected: "cannot specify an executable when SupportsMultipleInstances is true";
- keeping multi-instance and removing that Executable is also rejected: "this task type requires a custom background task host".
So for a vpnClient plugin, a custom host declaration and multi-instance cannot coexist. That leaves either shipping a dead Start-menu tile for a host entry that has no UI and nothing to click, or hiding it.

What the hidden entry does: nothing a user can invoke. No UI, no command, no tile, and it is only ever activated by the VPN platform for a session the user started. Everything a reviewer or a user can actually do with Nekovia is done through the single visible entry, so the product remains fully testable through it.

So the request is narrow: not "let us ship a headless app", but "let us hide one manifest entry whose only purpose is to keep a VPN session alive, and which the platform's own sample hides the same way".
```

8. We would also like to understand why this is essential for users since it bypasses Store controls meant to empower and inform users?

```
The control at stake is "every application in the package shows up as a launchable tile". In this package that control buys the user nothing and misleads them: the second entry has no UI and no command, so its tile would be a dead tile that looks like a broken app, and most users would read one product as two.

The honest comparison is between two states of the same product, and we are currently living in the worse one:
- without the waiver we ship the single-entry package now in certification, which passes the tile rule and pays for it with the two-second unprotected window every time the user closes the app;
- with the waiver we hide a non-launchable host, and the user keeps the protection they installed a VPN for.

Nothing that actually informs or empowers the user is lost either way:
- the session is visible and stoppable in Windows Settings > Network & internet > VPN, which is the operating system's own surface for this plugin class, and it can be disconnected there without opening our app;
- the app shows live connection state and posts a status notification carrying a disconnect action;
- the restricted capability networkingVpnProvider is declared and justified in the submission, so the platform's own review still sees exactly which entry point is in use;
- the privacy policy in item 3 says in plain language what the background component is, when it runs and what it sends where.

One correction rather than a claim: we cannot confirm from the certificate report that this submission failed because the waiver was missing. The report cites two policy numbers, and we checked the published policies (version 7.20 and the archived 7.16.1): section 10.6 "Capabilities" has no sub-clause .3, 10.1.1 is an unnumbered list of eight bullets, and the phrase "On Device Tiles" does not appear in either document. If those numbers come from an internal rule set, we would like the text of the rule so our next submission addresses it instead of guessing at it.
```

9. What does the background app do and how are you limiting it to only what's necessary to protect user safety and privacy?

```
What it does: only the vpnClient protocol plugin, i.e. routing, DNS handling and forwarding of the traffic the tunnel captures, according to the rules in the user's own subscription. It is activated by the VPN platform, and only for a session the user started.

How it is limited:
- One background task, one trigger. <uap:Task Type="vpnClient" /> is the only task declared in the manifest. There is no time-triggered, maintenance, push or background-execution task and no startup-task registration.
- Least privilege. The package declares internetClient, internetClientServer, privateNetworkClientServer and the restricted capability networkingVpnProvider. It does not declare runFullTrust or broadFileSystemAccess, and has no packagesManagement or appDiagnostics access.
- No data leaves toward us. Zero telemetry, no analytics, advertising or crash SDK, and no code path that contacts a developer server; the source repository in item 4 is public precisely so this claim can be checked. Everything the app stores (subscription URLs and the configurations they deliver, settings, and local rolling logs) stays in the package's own LocalState folder and is removed on uninstall, so there is no server-side record for us to hold or delete.
- Bounded outbound destinations. Requests can only reach: the host of the subscription URL the user typed; the proxy servers the user's subscription declares; a small set of connectivity probes that are bare TCP handshakes with no payload and no identifying information (223.5.5.5, 119.29.29.29, 114.114.114.114, 223.6.6.6, 119.28.28.28, 8.8.8.8, 1.1.1.1 and www.baidu.com), used solely to decide whether to redial or to tear down; DNS-over-HTTPS resolvers (doh.pub, dns.alidns.com, 223.5.5.5, 223.6.6.6), which carry the domain names being resolved and which the user can replace; and one status-code-only latency-test URL, http://www.gstatic.com/generate_204, issued through the user's own nodes. All of these are enumerated in the privacy policy, together with a table of who can see what at each step.
- The local control plane stays local. The embedded kernel's REST controller binds to 127.0.0.1 only, so the tunnel is not exposed to the LAN or the internet.
- User-visible and user-stoppable, as described in item 8.

One limitation we cannot promise away: the subscription provider and the node operator are services the user chooses; their retention policies are disclosed in the privacy policy but are not ours to control.
```

### 12.3 本轮附在表末的两句话（替掉 §11.5 那句"we are holding the upload"）

那句 `we are holding the upload until you confirm` **现在是假话了** —— 包已经上传并在认证里。换成这两句：

```
Two status notes, so the table is not read against a stale package: (1) the package in certification today is the single-entry build 1.0.158.0 and contains no hidden entry, so this request is for the follow-up version, not for the one under review; (2) the same request is open as Partner Center ticket 2610230060002631 (2026-10-23, App Management), which is where this table came from - please keep one thread, whichever is easier.
```

### 12.4 发送次序（与"商店先过"这件事的关系）

1. **单入口包（1.0.158.0）照常提交认证** —— 它不含隐藏入口，**不需要**豁免就能过包验收；这一版的作用是把产品从"被拒"里拿出来，让商店链接不断。
2. **回这张表**（同一工单线程，收件人保持原线程）。
3. 豁免**打到产品**之后：revert 清单那次提交 ⇒ 臂 C 形状、夹具三条判据跟着改回、重新出包并**装机复验**那 2 s 间隙确实没了，再上传（Docs/89 §七 写了恢复路径的六步）。
4. 若第 3 步之前又要出新版本号，**不要**把隐藏入口提前塞进包 —— 判据是 Docs/47 §五·丙 那条：豁免没落地时同一个臂 C 包重试多少次都会停在同一个错误上。

### 12.5 本节的可复核性

- **一手**：工单邮件全文（中英同一封，含两个编号的原句、`is that correct?` 那个问句、九格原文与 1–5 已被微软填好的状态）由用户 2026-11-10 转来；政策页两版逐字打开（v7.20 现行、v7.16.1 归档）；单入口形状与包内清单核验见 [Docs/89 §四 / §六](89-商店一手拒绝原文-单入口临时版出包-九项表怎么填-1.0.158.md)；臂 A/B 的 `0x80080204` 与 2 s 间隙是 Docs/53 的本机实测。
- **仍待你确认**：第 6 格选 6-a 还是 6-b —— 属性页那两格只有在你已登录的 Partner Center 会话里才看得见；§11.3 第 3 条记过点位（顶部与"年龄分级/套餐/提交选项"并排的**属性**页签，找"网站"和"支持联系方式"）。
- **不是结论**：这次拒绝到底是不是因为缺豁免（§12.0）；第 7/8 格里对审核侧读法的猜测（Docs/89 §二 那条 `circumvent operating system checks for capability usage` 是**我的推断**，本节正文里**没有**引用它，故不必担心文本把它当微软的意思讲了）。
