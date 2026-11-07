# 76 · 系统侧 VPN 平台能力差集：平台有、我们零调用的那十几格（调研批，不改代码）

版本：本批**不改产品代码、不 bump 版本、不打包**。工作树里的产品版本仍是 `1.0.136.0`（Docs/75）。
前序：Docs/09（逐条 API 正确性审计）、Docs/39（26100 与 28000 元数据对照）、Docs/UWP VPN Plugin API 清单与更新时间.md、
Docs/44 与 Docs/46（对齐官方 sample 的判据两篇）、Docs/12 §G（安卓侧对照）、Docs/20（应用分流）、Docs/22/67/70（IPv6 三档）、Docs/38 §十四（重连识别）。
触发：用户 2026-10-29 两句问话 ——「vpn plugin 支持开机自动连接吗」与「还有啥缺失」。开机自动连那一条的结论在 §三.10/§三.11 与 §七.4。

本批**没有**建立 VPN 会话、没有碰整机网络、没有写 `debug-cmd.txt`、没有装机。对外的动作只有两类：现读 learn.microsoft.com，现读本机 SDK 元数据与仓库代码。

---

## 一、结论先写

1. **差集是真的，而且每一条都能复跑**：A 档 15 格（§三）满足"官方文档有这一员 + 本仓 `grep` 零引用"两个条件，判据表在 §二。
2. **本批最实际的一条缺失不是功能，是闸**：`Append/Flush/GetVpn*PacketBuffer` 那一族官方要求 **10.0.20348 / UniversalApiContract v12**，而我们 `TargetPlatformMinVersion=10.0.17763.0`、全仓 `ApiInformation` **0 命中** ⇒ 20348 以下我们的数据面**整条不可用且没有降级、没有出声**（§五）。这条不在任何既有 Docs 的遗留清单里。
3. **平台侧不存在"路由插件""自主退出""Notify\*"**：`VpnRoutingPlugin`、`RequestShutdown`、`SetVpnDeploymentInfo`、`NotifyStatus`、`VpnStaticRoute`、`VpnSiteLocal2Route`、`VpnActivationType`、`VpnMedias` 在 26100 与 28000 联合元数据里**字符串 0 命中**，`VpnChannel` 官方成员表里也没有（§四）。"Connecting 悬挂无出口"这条病仍然只能靠自研 —— 与 Docs/46 的实测口径一致。
4. **24H2 那一族有文档页、没有编译面**：`Get/SetAlwaysOnActiveProfile`、`ConnectionDetail`、`DisconnectReason`、`SetErrorMessage(String, UInt32)` 四员的 Learn 摘要是**空的**，且返回类型 `VpnConnectionDetailsPreview`/`VpnDisconnectReasonPreview` 与名字 `AlwaysOnActiveProfile` 在本机 26100 **和** 28000 元数据里都查不到 ⇒ 用我们这套 SDK 编不出来（§四.表 C）。
5. **"开机自动连"在平台侧其实是三型**，`AlwaysOn` 只是其中一型；另两型是 app-trigger（profile 位 `VpnPlugInProfile.AppTriggers`，我们零调用）与 name-based trigger。三型都只到**登录时**，登录前（device tunnel）官方明文排除第三方（§七.4）。
6. **一处旧文档要订正**：Docs/39 §三 第 9 行那句"26100 另有 `SetErrorMessage(String, UInt32)`（contract v19.0）"与本仓自己的转储 `.local/vpnapi/VpnChannel_26100.cs:80` **相互矛盾**（那里只有单参重载）。本批只记录不动旧文（工作树里叠着六批未提交改动，Docs/39 随时可能被并行批次改到）。

---

## 二、取证方法（三条命令逐字可复跑）

### ① 代码引用计数（"我们到底调没调"）

```
cd ClashUWP && for n in ExcludeLocalSubnets ActivityStateChange PlugInContext ActivateForeground \
  AppTriggers RememberCredentials VpnInterfaceId WebProxyUris ForceAllTrafficOverVpn \
  RemoteAddressRanges RequestCredentials ConnectProfileWithPasswordCredential ; do \
  printf "%-40s %s\n" "$n" "$(grep -rn "$n" --include=*.cs . | wc -l)"; done
```

结果（2026-10-29）：除 `ActivateForeground`=3、`ForceAllTrafficOverVpn`=1 之外**全部为 0**。
那两处非零**逐行现读后确认都在注释里**（`ClashVpnPlugin.cs:721`、`:1036`、`:1196` 是条文引用；`:3555` 是枚举说明），**不是调用点** ⇒ 判据成立，本表把它们记为"读到过条文、从未调用"。

我们实际用到的面（现读，插件侧 15 个成员）：
`Id`、`Configuration`（→`.CustomField`）、`AssociateTransport`、`StartWithTrafficFilter`（11 参 V2）、`Stop`、`TerminateConnection`、`SetErrorMessage(String)`、`LogDiagnosticMessage`、`SystemHealth`、`Get/Append/Flush{Send,Receive}PacketBuffer*`；
对象面：`VpnRouteAssignment`+`VpnRoute`、`VpnDomainNameAssignment`+`VpnDomainNameInfo`、`VpnTrafficFilterAssignment`+`VpnTrafficFilter`+`VpnAppId`；
前台侧 `VpnManagementAgent` 只用 6 个方法（`GetProfilesAsync`/`Connect`/`Disconnect`/`Delete`/`AddProfileFromObject`/`UpdateProfileFromObject`）。

★【1.0.138 之后的现读，见 Docs/78】上面这两段是**接线前**的读数，本批接完之后已经变了：`ActivateForeground` 不再只在注释里（`ClashVpnPlugin.cs:4046` + `App.cs:492`，缺省关）；新增调用面 `VpnRouteAssignment.ExcludeLocalSubnets`、`VpnTrafficFilter` 的 `AppIdType`/`RoutingPolicyType`/`IPProtocol`/`LocalAddressRange`/`RemoteAddressRange`/`RemotePortRange`、`VpnChannel.ActivityStateChange`（订阅）、`VpnChannel.PlugInContext`、`VpnProfile.AppTriggers`/`RememberCredentials`（写入侧）、`VpnPacketBuffer.AppId`/`TransportAffinity`/`TransportContext`（只读；后两员元数据上是 get+set，我们刻意不写）、`VpnInterfaceId`。逐格接线点与"哪几格仍缺省关"以 Docs/78 §二/§三 为准；本表的"零调用"意义从此只对**未接线**那几行成立。

### ② 本机 SDK 元数据检索（"这一员存不存在"）

```
for n in <名字>; do printf "%-34s 26100:%s 28000:%s\n" "$n" \
  "$(grep -aic "$n" "/c/Program Files (x86)/Windows Kits/10/UnionMetadata/10.0.26100.0/Windows.winmd")" \
  "$(grep -aic "$n" ".../10.0.28000.0/Windows.winmd")"; done
```

| 检索名 | 26100 | 28000 | 判读 |
| --- | --- | --- | --- |
| `ExcludeLocalSubnets` / `ActivityStateChange` / `PlugInContext` / `AppTriggers` / `RememberCredentials` / `WebProxyUris` / `ForceAllTrafficOverVpn` / `VpnInterfaceId` | ≥1 | ≥1 | **编译面存在**，与 Learn 一致 ⇒ 只能列为候选，运行时可用性逐员另验（`ActivityStateChange` 已在 Docs/78 实测反例） |
| `AlwaysOn` | 2 | 2 | 存在（对照项，证明检索法有效） |
| `AlwaysOnActiveProfile` | **0** | **0** | 编译面查不到（B 档） |
| `VpnConnectionDetailsPreview` / `VpnDisconnectReasonPreview` | **0** | **0** | 类型缺失（B 档） |
| `VpnRoutingPlugin` / `RequestShutdown` / `NotifyStatus` / `VpnStaticRoute` / `SiteLocal` / `VpnActivationType` / `VpnMedias` | **0** | **0** | 不存在（§四） |

同目录还有 Docs/39 那次留下的 ilspycmd 转储：`.local/vpnapi/VpnChannel_26100.cs`、`_28000.cs`、`VpnManagementAgent_26100.cs`、`VpnPacketBuffer_26100.cs`、`VpnPlugInProfile_26100.cs`。本批用它复核了两件事：`SetErrorMessage` 在 26100/28000 **都只有单参重载**（`:80`），`VpnManagementAgent_26100.cs` 里 **`AlwaysOn` 0 命中**。

### ③ Learn 现读（2026-10-29，全部 winrt-28000 moniker）

`vpnchannel`、`vpnchannel.appendvpnsendpacketbuffer`、`vpnchannel.disconnectreason`、`vpnchannel.connectiondetail`、
`vpnrouteassignment`、`vpnpacketbuffer`、`vpntrafficfilter`、`vpnappidtype`、`vpnroutingpolicytype`、
`vpnpluginprofile`、`vpnmanagementagent`、`vpndomainnameinfo`、
`mdm/vpnv2-profile-xsd`、`windows-server/.../overview-always-on-vpn`、`windows-server/.../vpn-device-tunnel-config`、
`security/operating-system-security/network-security/vpn/vpn-auto-trigger-profile`。
下面凡引号内英文都是**页面原文**。

---

## 三、A 档：平台有、我们零调用，且各对一个已记档的痛点

> 每格的读法：**原文** = 官方语义；**引入** = 设备家族/API contract；**我们** = 现状（文件:行，现读）；**买到** = 换成它得到什么；**代价** = 为什么不是白拿；**第一步** = 若要立项，先做什么可判。

### 1. `VpnRouteAssignment.ExcludeLocalSubnets`
- 原文：*"Gets or sets whether the physical infrastructure network, such as the local subnet, should always be exempted from flowing over the VPN interface."*
- 引入：10240 / v1.0（`VpnRouteAssignment` 整类）。属性与四个 `Ipv4/Ipv6{Inclusion,Exclusion}Routes` 同页。
- 我们：只用四个路由列表，局域网排除段是自己拼的（`Vpn/RouteInclusion.cs:114-115` 起"先 profile 的局域网段，再节点宿主路由"；`NodeRoutes.cs:58` 有 `MaxExclusionRoutes = 240` 的量闸）。
- 买到：排除项改由**平台安装、并随会话撤销**。本仓最贵的一类事故是"拆 VPN 拆不干净 ⇒ 根 NRPT + 死接口幽灵路由 ⇒ 整机断网"（memory: Orphan NRPT machine blackout、Docs/13），少写一条自己维护的排除路由就少一个我们要手动收的口。
- 代价：它是布尔不是列表，语义是"物理基础设施网络"，**与"节点宿主必须可达"不是同一件事** —— 我们那批排除路由里属于"节点 /32"的那些不能靠它（`RouteInclusion` 现在把两类混在一个循环里、共用一个去重集）。所以它是**减面**不是替换。
- 第一步：先只做一次对照实验 —— 同一份订阅、同一台网络，`ExcludeLocalSubnets=true` 与我们自拼的 RFC1918 段，`Get-NetRoute` 差集 + 局域网可达性各拍一张；不改生产代码。

### 2. `VpnPacketBuffer.AppId`
- 原文：*"Gets the app ID representing the app that caused this packet to flow. **This is present only on the first packet of a flow.** The presence of this property indicates it is the first packet."*
- 引入：10240 / v1.0（`VpnPacketBuffer` 整类）；`IVpnPacketBuffer2` 承载（元数据命中确认）。
- 我们：收发环上实用的是 `Buffer` 与 `Status`（见 §三.14），`grep "\.AppId"` 在 `Vpn/` 下 **0 命中** ⇒ 包级应用归属从未读过。
- 买到：平台一手给的 per-flow 归属。我们现在的应用分流靠内核反查（`Backend/ProcessLookupProbe.cs:12-27`：mihomo 用 `GetExtendedTcpTable/UdpTable` + `OpenProcess` + `QueryFullProcessImageNameW`，注释里自己写明"任何一步被沙箱挡住，名单就是存得下、注得进、但永远不命中 —— 而且不报错"）。平台侧归属不经过这套端口表，也就没有那张"永远不命中且不报错"的静默失败面。
- 代价：只在流首包出现 ⇒ 必须自己维护"首包 → 五元组"映射，等于新增一份有生命周期的表；而且它给的是 `VpnAppId`（PFN 或路径），与内核 `PROCESS-PATH` 规则的字面匹配口径不是一套字符串。
- 第一步：在 debug-cmd 通道里加一条**只读**采样：连续 N 个收包上打印 `AppId` 是否非空、是什么类型 —— 先证它在容器里给不给，再谈接线。

### 3. `VpnAppIdType.FullyQualifiedBinaryName`(1) / `FilePath`(2)
- 原文（枚举三值）：`PackageFamilyName=0` "Package family name."、`FullyQualifiedBinaryName=1` "Fully qualified binary name (FQBN)."、`FilePath=2` "File path."
- 引入：10240 / v1.0。
- 我们：`ClashVpnPlugin.cs:3590` 只构造 `new VpnAppId(VpnAppIdType.PackageFamilyName, pfn)`。
- 买到：**Win32 进程第一次能进 traffic filter 名单**。今天的形状是"只有 UWP 包应用可点名"，而我们判据环境里最烦人的那一位（常驻 Clash Verge 的桌面版 `Meta` wintun 抢默认路由，memory: Local network baseline）恰恰是 Win32 进程。
- 代价：`FilePath` 的字符串规范化、大小写、是否跟随重解析点，官方**无明文**；FQBN 的构造规则文档也没给。这一格在没实测之前不能写进产品。
- 第一步：拿一个桌面 exe 的绝对路径造 filter，实测"该进程流量走不走隧道"，三种写法（正斜杠/反斜杠/短名）各一次。

### 4. `VpnTrafficFilter` 其余六位（`Protocol`/`RemoteAddressRanges`/`RemotePortRanges`/`LocalAddressRanges`/`LocalPortRanges`/`AppClaims`）
- 原文：`Protocol` "Gets or sets the IP protocol that is allowed by this traffic filter."；`RemoteAddressRanges` "Gets a list of the remote address ranges that are allowed by this traffic filter."；`LocalPortRanges` "…Specially useful for identifying SMB."；`AppClaims` "Gets a security descriptor specifying the set of checks of claims a process must have to be allowed by this traffic filter."
- 引入：10240 / v1.0。注意四个 `*Ranges` 是 **Gets**（列表，构造后可 `Add`，但不可整体赋值）。
- 我们：`ClashVpnPlugin.cs:3583-3595` 只设 `AllowInbound=false`、`AllowOutbound=(arm>=2)`、`AppId`、`RoutingPolicyType=SplitRouting`，其余六位全空。
- 买到：能把"某些目的段/端口对该应用直通"表达成**平台层规则**，也就是把一部分 DIRECT 兜底从内核搬到平台，少一层我们自己的状态机。
- 代价：与本仓的"数据面真相只在内核"这条取向相反 —— 规则一分为二之后，快照与 `logtail` 的读者要同时看两处才读得懂一条流为什么走/不走隧道；Docs/12 §9.4 的"插件与前台逐字相同"契约也会被摊薄。
- 第一步：不改产品，只在实验臂上做一次"某目的网段对该 app 强制隧道"，看平台装出来的 filter 与内核 `route` 判谁的（预期两者会打架，那本身就是结论）。

### 5. `VpnRoutingPolicyType.ForceAllTrafficOverVpn`(1)
- 原文（枚举两位）：`SplitRouting=0` "…split tunneled and allowed to talk through other interfaces"；`ForceAllTrafficOverVpn=1` "…force tunneled through the VPN interface"。类页对 `RoutingPolicyType` 的表述：*"Gets or sets whether the apps allowed by this traffic filter are force tunneled through the VPN interface, or whether they are split tunneled and allowed to talk through other interfaces."*
- 引入：10240 / v1.0。
- 我们：只用 `SplitRouting`（`:3592`）。
- 买到：**用户那个"include 路由 vs 抬默认路由"的选择，平台侧本来就有这一位**。按 app 强制入隧，比我们在路由表上做 `0.0.0.0/0` 窄得多，也不需要为自环做排除。
- 代价：它作用在 filter（按应用）而不是全局，不能替"默认档全流量"这一格；与 §三.1 的 `ExcludeLocalSubnets` 组合时优先级如何，官方无明文。
- 第一步：一臂实验 —— 同一 app 同时命中 `ForceAllTrafficOverVpn` 的 filter 与一条我们自己的 include 路由，看谁赢；结论写回 Docs/20。

### 6. `VpnChannel.ActivityStateChange`
- 原文：*"Event raised when the channel's activity state has changed. Used by VPN plug-ins to determine whether the channel is **active with traffic or idle**."*（同页的旧 `ActivityChange` 描述是 "Not supported."，属文档占位不是废弃，口径见 Docs/39 §七。）
- 引入：10240 家族；args 类型 `VpnChannelActivityStateChangedArgs`（26100 与 28000 元数据各命中 2，C#/WinRT 投影里也可订阅，见 `.local/vpnapi/VpnChannel_projection.cs:137-145`）。
- 我们：0 引用。
- 买到：API 审计里那笔明账的质量债 —— Docs/09 §A5"档 2 每包 Flush 会把裸 LUD 重复发往外层黑洞"。有了活跃/空闲边沿，就能把"每包刷"换成"活跃期批量、空闲边沿收尾"，并拿空闲边沿做**在借未还断言**（send 池 7188 那次事故的同类自检，memory: Send buffer pool 7188）。
- 代价：边沿语义（多久算 idle、事件是否可靠）官方无明文，属于必须先实测的时序性 API；插件里加订阅点要过 Docs/48 的分层与热路径记账纪律（热路径禁记日志）。
- 第一步：插件里加一次性诊断（只记 3 条：进入 active、进入 idle、会话结束），跑一次短会话，看它到底给不给边沿。这**需要一次被批准的拨号窗口**，本批不做。

### 7. `VpnChannel.PlugInContext`
- 原文：*"Gets or sets a context object that VPN plug-ins can use to associate their internal state with a VpnChannel object for later use while the session is in progress."*
- 引入：10240 / v1.0。
- 我们：0 引用；识别"这是不是重连"靠进程级静态字段（Docs/38 §十四、Docs/44 #6 那笔账）。
- 买到：per-channel 状态槽，把"同一进程里第几次 Connect 算重连"从猜变成读。
- 代价：只在单进程多 channel 时才有价值，而我们 1.0.77 后是 one-profile-per-process + 第二个 `Application` 入口 `VpnHost`（Docs/29、Docs/53）⇒ 真实收益可能只是把现有静态字段搬个家，属于整洁性而非缺陷修复。
- 第一步：先列一张"现在有哪些进程级状态其实是会话级"的清单（`s_connectCalls`、`_started`、计数器族），再决定搬不搬。

### 8. `VpnPlugInProfile.AppTriggers`
- 原文：*"Gets a list of apps that will trigger the VPN connection to connect."*（**get-only**）
- 引入：10240 / v1.0。
- 我们：0 引用。
- 买到：这是"自动连"三型里的 **app-trigger 型**（官方页：Application trigger / Name-based trigger / Always On，见 [vpn-auto-trigger-profile](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/vpn/vpn-auto-trigger-profile)）。上一轮讨论的"后期加开关"如果只做 `AlwaysOn`，其实只兑现了三型之一。
- 代价：get-only ⇒ 由预配方（ProfileXML / MDM / 设置里的"自动连接"）决定，我们**作为 profile 创建方写不进去**（`AddProfileFromObjectAsync` 那条路上没有可写的触发列表）。要真用就得走 `AddProfileFromXmlAsync` 的 ProfileXML，而本仓刻意没走 XML 那条面（Docs/09 §合规项）。⇒ 这一格对我们是"看得见但摸不到"，除非改预配路线。
- 第一步：先证伪 —— 用 `AddProfileFromXmlAsync` 建一条带 `<Triggers>` 的测试 profile，读回 `AppTriggers` 看有没有东西；不成立就永久划掉。
- ★【1.0.138 订正，见 Docs/78 §七.1】上面"写不进去"这句**错了**：属性确实没有 setter，但值是**可变 `IList<VpnAppId>`**
  （`.local/vpnapi/VpnPlugInProfile_26100.cs:84`）⇒ `AddProfileFromObjectAsync` 那条路上 **`Clear()`/`Add()` 都写得进去**。
  1.0.138 已接写入侧（`Backend/VpnProfileSetup.ApplyProfileExtras`），缺省**关**（`profileAppTriggers=0`）；
  "平台是否持久化、会不会被覆盖"仍**未上机验证**。

### 9. `VpnPlugInProfile.RememberCredentials`
- 原文：*"Gets or sets whether the credentials for the VPN profile will be cached. If TRUE, the credentials for the VPN profile will be cached where applicable."*
- 引入：10240 / v1.0。
- 我们：0 引用；整条凭据面（`RequestCredentials*`、`VpnCredential`、`ConnectProfileWithPasswordCredentialAsync`）**全部零调用**，因为我们是无凭据模型（认证参数塞在 `CustomConfiguration` 的 XML 里）。
- 买到：**登录时自动连的前置**。无人值守那一次连接如果平台需要凭据，这一格（或 `ConnectProfileWithPasswordCredentialAsync`）就是它的出口 —— 上一轮那个"登录时拨号能否静默拿到凭据"的悬问，官方没有直接答案，这两员是最接近的机制。
- 代价：引入凭据缓存等于引入"凭据落在哪、谁能读"的新暴露面；商店提交材料要跟着改（Docs/41 那六段）。
- 第一步：保持无凭据模型不变，先做一次 `AlwaysOn=true` 的**测试 profile**（只此一条、不动产品默认），看那一次登录连接会不会卡在要凭据。这一步就能把"要不要 `RememberCredentials`"变成有答案的问题。

### 10. `VpnChannel.ActivateForeground(String, ValueSet)`
- 原文：*"Activates the VPN app in the foreground… You can call **ActivateForeground** only from your implementation of IVpnPlugin.Connect. **While the app is in the foreground, the regular Connect timeout is paused.** The ActivateForeground call will be cancelled if there's a long pause (about 10 minutes). If unable to launch, then the plugin should ideally support an authentication method that doesn't need user interface (UI)."*
- 引入：类页的 Version history 只列到 1803，**没有给这一员的版本号**（元数据面在 26100/28000 命中，`.local/vpnapi/VpnChannel_26100.cs:152`）⇒ "22000/IVpnChannel6" 这类说法本批**不予采信**，判据是元数据 + 转储。
- 我们：条文在三处注释里被引用过（`ClashVpnPlugin.cs:721`、`:1036`、`:1196`），**从未调用**。
- 买到：官方唯一承认的"调节 Connect 超时"的把手。Docs/09 §B2 与 Docs/38 §十一 一直在猜那个超时数值，这里给了明文（前台期间暂停、约 10 分钟取消）。
- 代价：要落 `VpnForegroundActivatedEventArgs`/`VpnForegroundActivationOperation` 的回路，而我们的前台激活现在只处理协议激活与 toast nonce（Docs/63/64）⇒ 等于新增一条激活通道；且"把前台拉起来暂停超时"正是本项目刻意避免的动作（自动弹前台 = 用户反感的那一类）。
- 第一步：只在"需要用户参与"的分支上考虑（例如内核起不来、要人点重试），且默认关；先写清这条通道的退出边界，避免撞 Docs/46"官方形状在 Connecting 悬挂时一层出口都没有"。
- ★【1.0.138 订正，见 Docs/78 §七.2】本节漏记了一件对本格最值钱的事实：**官方 sample 自己就调了它** ——
  `.local/ref/sample_VpnPlugin.cs:231` 是 `channel.ActivateForeground("App", new ValueSet())`（在 `TestActivateForeground` 分支里，
  拿它取 Username/Password）。⇒ 第一参是清单里的**包内入口 Id**（元数据 `:152` 逐字 `packageRelativeAppId`），不是 URI；
  返回的 `ValueSet` 由前台 `ActivationOperation.Complete(...)` 交回。1.0.138 已接（插件 `ClashVpnPlugin.cs:4046` +
  前台 `App.cs:492`），缺省**关**。

### 11. `VpnManagementAgent.ConnectProfileWithPasswordCredentialAsync(IVpnProfile, PasswordCredential)`
- 原文：*"Connects to a VPN profile using a specified set of password credentials."*
- 引入：10240 / v1.0。
- 我们：0 引用（前台只用 `ConnectProfileAsync`）。
- 买到：拨号方直接带凭据，绕开"插件回头向平台要凭据"那一整圈（`RequestCredentialsAsync` 原文：*"A VPN plug-in **must** request credentials before using any type of credential, even if the intent is not to invoke user interaction for it."* —— 这条"必须先请求"的强约束对我们目前是空转，因为我们根本不用凭据）。
- 代价：同 §三.9，凭据一进前台就多一处落盘/内存暴露；而且 `PasswordCredential` 要求凭据资源名，UWP 侧用 `PasswordVault`，跨包重启后的可用性另说。
- 第一步：不立项。等 §三.9 的 `AlwaysOn` 测试证明"登录时那一次确实要凭据"再回来看这一格。
- ★【1.0.138 复核，见 Docs/78 §5.1】不接的结论不变，但**理由要换**（旧文把"落盘暴露"当主因，方向反了）：
  ①参数说明原文是 *"The current password used by the user to log on to the VPN server."*，插件 profile 没有"登录 VPN 服务器"这一步 ⇒
  对我们它等价于 `ConnectProfileAsync`，**买不到东西**；②真主因是"**没有对象可交**"（认证在 mihomo 的 Go 侧），
  编一个假凭据只会把"不用凭据"的正确状态改成"凭据错"；③`RequestCredentialsAsync` 那句 must-request 约束的前提是
  "使用某种凭据"，我们一种都不用 ⇒ 空转（三参重载摘要原文，元数据 `VpnChannel_26100.cs:103/:108/:112`）。

### 12. `VpnInterfaceId`（我们现在传 `null`）
- 原文：`VpnChannel.StartWithTrafficFilter(..., VpnInterfaceId, ...)` 的第 3 参；`VpnInterfaceId` 承载 IPv6 地址的接口标识部分（Docs/09 §1 已把它的定义逐字记过，A5 那条"它只是 IPv6 接口标识"的判错已订正）。
- 引入：10240 / v1.0（元数据命中 3）。
- 我们：`ClashVpnPlugin.cs:900` 那一行实参是 `null`，注释已按 Docs/09 §B4 判定"传 null 合规"。
- 买到：**档 2 时给 VPN 接口一个固定的 EUI-64 尾段** ⇒ 隧道内我们那批 `fdfe:…`/`inet6-address` 相关的地址可复现，取证时"接口标识"不再是每次开机随机。
- 代价：与假 IP v6 池、`RouteInclusion` 的 `/128` 候选、NRPT 下发是**同一族配置**，动它要把 Docs/68 §七.1（池为什么选 ULA）那条推理重走一遍；收益主要是取证可复现，不是修 bug。
- 第一步：不改。若下一批要做"隧道内 v6 地址可复现"，把它列进那一格的清单里，别单点动。

### 13. `VpnDomainNameInfo.WebProxyServers` / `WebProxyUris`（以及第 4 个构造参）
- 原文：类摘要 *"…It can specify the DNS servers to use for name resolution of the namespace, **the web proxies to use when connecting to the namespace**, or whether it should be exempted from the policy itself."*；`WebProxyUris` "Gets a web proxy URI… the URI can specify a custom port number, while WebProxyServers value assumes port 80… even though the property name is plural, the returned list of URIs never has more than one element."；`WebProxyUris` 是 1607/14393 加的（页面 Version history）。
- 引入：整类 10240；`WebProxyServers` 是工厂重载的**第 4 个构造参数**（类页只列这一个构造：`VpnDomainNameInfo(String, VpnDomainNameType, IIterable<HostName>, IIterable<HostName>)`）。
- 我们：`ClashVpnPlugin.cs:3636` 现读 —— `new VpnDomainNameInfo(".", VpnDomainNameType.Suffix, dnsServers, null)`，第 4 参（web proxy 列表）**恒传 null**；`grep WebProxyUris` 在产品代码里 0 命中。
- 买到：NRPT 级别的代理位是白送的（平台预配），不需要内核参与；`fake-ip` 场景下某些"只走系统代理"的排障可以少拨一次。
- 代价：它会把"域名 → 走哪儿"的真相再加一条来源，而 Docs/23 那一族的纪律恰恰是"DNS 只有一条通道 + 越界必须出声"。低优先级。
- 第一步：不立项。这一格没有待修的债，只是一个"构造参数第 4 位现成空着"的事实；若哪天出现"某些命名空间走系统代理"的真实需求，直接从第 4 参接，不必新增对象形状。
- ★【1.0.138 复核，见 Docs/78 §5.2】上面"代价"只写了**次级**理由。真拦路条件有两条：
  ①**没有可交的端点** —— 唯一候选是 mihomo 的本地 mixed 端口，它在宿主回环上，**AppContainer 应用够不着**（UWP 环回隔离），
  填进去等于把那些应用的 HTTP 指到不可达端口；②bridge 没起来时该条 NRPT 仍生效 ⇒ 多一个"VPN 已连接但网页全灭"的失败形态。

### 14. `VpnPacketBufferList` 的 `Clear()` / `AddAtBegin()` / `RemoveAtEnd()` / `Status`，与 `VpnPacketBuffer.TransportAffinity` / `TransportContext`
- 原文：`Clear` "Removes all the IVpnPacketBuffer objects from a IVpnPacketBufferList."；`Status`（buffer 上）"The status property may be used to report errors when manipulating the IVpnPacketBufferList."；`TransportAffinity` "Gets or sets a number specifying which transport object to use as specified in the VpnChannel:Start* methods. This allows the selection between the main and the optional transports."；`TransportContext` 是 1803 加的。
- 我们：`grep AddAtBegin` 3 处全在注释里（`ClashVpnPlugin.cs:1440`、`:1668`、`LocalSettings.cs:245`）⇒ 列表的 mutator 面里 `Clear`/`AddAtBegin`/`RemoveAtEnd` **零调用**，实用的是 `Size`（`:1421`）+ `RemoveAtBegin` + `Append`（档 4 那一路）。`VpnPacketBuffer.Status` 与"只在 C# 侧记数"不同，**已经在读**（`:1834` 起，T3 的 `encapBuffer.Status` 计数，注释 `:1827-1829` 还写明了它在 26100 投影里存在、枚举只有 `Ok`/`InvalidBufferSize` 两值）；`TransportAffinity`/`TransportContext` 则 `grep` 零命中。
- 买到：`Clear` 是同类里唯一"整链交还平台"的原语 —— 这正是档 3 死于 C#/WinRT 投影缺 `First()`（Docs/09 §15）之后，档 4 实验最省事的形状（今天的档 4 是"摘出来处理完再 `Append` 塞回队尾"，见 `:1491-1495`）。`TransportContext` 则是平台告诉插件"这一帧该发给哪个 transport"，与我们"单外层传输"的形状目前对不上。
  ★【1.0.138 复核撤回，见 Docs/78 §5.3】"整链交还平台"这句是**推测**，不是条文：`Clear` 的官方描述整句只有 *"Removes all the IVpnPacketBuffer objects from a IVpnPacketBufferList."*
  （2026-10-29 现读），**没有池归还/所有权**任何一句。所以它买到的到底是"省事的归还"还是"丢包 + 漏还"，**未知**；
  另需订正一处口径：`RemoveAtBegin` 其实**在档 4 里用着**（`:1710-1714`），"mutator 族零调用"只对 `Clear`/`AddAtBegin`/`RemoveAtEnd` 成立。
- 代价：档 3 的前科说明**投影缺成员**这一类只能在真包里验；`TransportAffinity` 与多传输（`IVpnChannel4` 一族）绑定，而 `StartReconnectingTransport` 已被官方判死（§四.3），单传输形态下它没有对手方。
- 第一步：若做档 4（把 `packets` 整链交回平台自清），判据用 Docs/09 §15 那三条：包数守恒、在借未还归零、无 send 池冻结。

### 15. `VpnPlugInProfile` 的 `Routes` / `DomainNameInfoList` / `TrafficFilters`（profile 侧那三位）
- 原文：`Routes` "Gets a list of routes that must go over the VPN interface in the case of a Split Tunneled VPN."；`DomainNameInfoList` "Gets a list of Name Resolution Policy Table (NRPT) rules for the VPN plug-in profile."；`TrafficFilters` "Gets a list of Traffic Filters (including per App) included in the VPN profile."
- 引入：10240 / v1.0（类页 Version history 只列 1607 加的 `ConnectionStatus` 与 `RequireVpnClientAppUI`）。
- 我们：三位全空，配置全走 `CustomConfiguration` 那份自写 XML（`VpnPluginConfig.ToXml()`）。
- 买到：把"路由面/NRPT 面/分流面"的**声明**搬到预配层，系统 VPN 页与快速设置能读到，插件 `Start` 时也可交叉核对（现在是两个世界：profile 里只有 `ServerUris` 与 `CustomConfiguration`）。
- 代价：一旦预配里也有路由/NRPT，就出现**谁赢**的新问题（我们在 §控制面已经因为"两处写同一格"还了六次债，Docs/71→75）；这一格是**主动引入第二读者**，除非先把权威表扩段，否则不做。
- 第一步：不立项，只在 Docs/74 的权威表语境下把它记为"第四段候选（profile 预配段）"。
- ★【1.0.138 复核，见 Docs/78 §5.4】补上旧文漏掉的**主因**：我们的路由集合是每次拨号**现算**的
  （节点 /32 排除随订阅变、假 IP 池随档位变、局域网豁免随网卡变），而 profile 只在**新建/更新那一刻**写一次
  ⇒ 写进去的是一张**必然过期的快照**，而它是**平台在拨号时自己装**的，我们看不见也改不了（除非重建 profile）。
  "谁赢"只是次级理由。读侧仍只做探测（非空即 `Warn`）。

---

## 四、明确不存在或被官方判死（列出来是为了别再试）

1. `VpnRoutingPlugin` —— 26100/28000 元数据 0 命中，`Windows.Networking.Vpn` 命名空间类型清单里也没有。Windows 11 没有这个名字。
2. `VpnChannel.RequestShutdown` / `SetVpnDeploymentInfo` / 任何 `Notify*` —— 元数据 0 命中，`VpnChannel` 官方成员表（类页 Properties/Methods/Events 全列）里也没有。⇒ 再次坐实 Docs/39 §四与 `ClashVpnPlugin.cs:2529-2539` 那段：插件侧只有 `Stop` / `TerminateConnection` / `SetErrorMessage` 三个出口，三个我们都在用。
3. `VpnChannel.StartReconnectingTransport` —— 成员存在（类页列出，1803/17134 加入），但原文判死：*"Important — **This API is not implemented, and we recommend that you do not call it.**"* ⇒ 换网重绑没有官方替身，`Vpn/NetworkFollow.cs` 只能继续自研。
4. `VpnStaticRoute` / `VpnSiteLocal2Route` / `VpnActivationType` / `VpnProfile`（类名）/ `VpnProfile.DeviceMetadata` / `VpnMedias` / `VpnRoute` 的路由 ID 或 metric 扩展 —— 元数据全 0 命中；`VpnRoute` 只有 `Address` 与 `PrefixSize`（页面原文 `Address` 里"ID or the address"是措辞，不是第二成员）。
5. 旧式一员（`Start` V1、`RequestVpnPacketBuffer`、`RequestCustomPrompt(IVpnCustomPrompt)`、`SetAllowedSslTlsVersions`、`VpnNamespaceAssignment`、`VpnPickedCredential`）：Docs/39 §四已逐条钉死"0 命中且不该用"，本批复核后**没有翻案**。
   ★【1.0.138 复核补充】同步版 `VpnChannel.RequestCredentials`（返回 `VpnPickedCredential`）也应列进这一条：
   它的返回类型在类页上被判为 *"**VpnPickedCredential** is not supported and may be altered or unavailable in the future.
   Instead, use VpnCredential."*（2026-10-29 现读），异步三档 `RequestCredentialsAsync` 才返回 `VpnCredential`
   （`VpnChannel_26100.cs:103/:108/:112`）⇒ 若将来要碰凭据面，只走异步那一族，同步这一个别再引。
   ★【1.0.138 复核补充 2】`SetAllowedSslTlsVersions` 与 `VpnChannel.ActivityChange` 这两员的官方页正文
   **整段只有 "Not supported."**（10240→28000 全 moniker 一致，2026-10-29 现读）—— 前者在这条清单里，
   后者此前只被当成"旧事件"，现在有明文：平台自己说不支持。见 Docs/78 §5.6 的 a/b 两行。
6. RAS/Win32 那侧（`RasDial` / `RasEnumConnections` / `RasHangUp` / `RasGetConnectProtocolStatistics`）：本机 SDK 头 `Ras.h:36` 是 `WINAPI_FAMILY_PARTITION(WINAPI_PARTITION_DESKTOP | WINAPI_PARTITION_PKG_CMDTOOLS)`，我们清单是 `Windows.Universal` 设备家族且无 `runFullTrust` ⇒ **容器内不可调**，知道有就够了。（`um/vpnotify.h` 是视频端口通知，与 VPN 无关，别再按名字当线索。）
7. `Autologon`（pbk 那个键）：learn.microsoft.com 上**没有任何解释页**，电话簿文件页只讲条目结构与 RasDial 流程 ⇒ "它是开机自动拨号"属于社区口径，不作依据。

---

## 五、本批唯一建议立刻做的一条：数据面的版本闸

- 事实链三行，都可复跑：
  1. `ClashUWP/ClashUWP.csproj:5` → `<TargetPlatformMinVersion>10.0.17763.0</TargetPlatformMinVersion>`。
  2. `VpnChannel.AppendVpnSendPacketBuffer` 页面原文的 Windows requirements → *"Device family: **Windows 10, version 2104 (introduced in 10.0.20348.0)**；API contract: UniversalApiContract (**introduced in v12.0**)"*（页面 moniker 从 winrt-20348 起，更早的 moniker 不适用）。
  3. 全仓 `grep -rn "ApiInformation" --include=*.cs ClashUWP/` → **0**。
- 推论：我们的数据面完全建立在 `Get/Append/Flush*PacketBuffer*` 这一族上（Docs/09 §A5、memory: Send buffer pool 7188 定的正是这一族为产品默认形态）。在 < 20348 的系统上，`StartWithTrafficFilter` 之后的第一帧就落到一个**平台承诺不存在**的成员上。
- **未验部分（明说）**：失败形态是抛异常、静默丢包、还是"隧道装上但内核没包"，本批**无从判断** —— 手上没有一台 17763–19041 的机器，也没有对应日志。Docs/39 §五那句"低于 20348 数据面直接不可用"同样是元数据面推理，不是实测。
- 建议的处置形态（不属于本批，留给下一批）：闸 + 出声，一条都不许少 ——
  `ApiInformation.IsApiContractPresent("Windows.Foundation.UniversalApiContract", 12)` 为假时**不进 `Start`**，走 `TerminateConnection`，同时把结论写进滚动日志与快照（沿用 1.0.133 那条"读侧必须出声、`warnChannel` 必填"的纪律，Docs/72 §六）。
  不静默降级、不"先试试再说"。
- 另一侧同族的账：`VpnProfileSetup` 写 profile、`VpnManagementAgent` 那 6 个方法、`VpnTrafficFilterAssignment` 全在 10240 家族内 ⇒ 只有数据面这一族有版本风险，闸只需要一处。

★【1.0.138 已落地，见 Docs/78 §七.3】上面"建议形态"里那句 `IsApiContractPresent(…, 12)` **只写对了一半**：

1. **形状来自官方，不是我们发明的。** 现读 `.local/ref/sample_VpnPlugin.cs:2001` 的 `CheckAPIsExist(VpnChannel)`，它挡的正是这同族成员（外加 `ActivateForeground`），用的也是**逐成员** `ApiInformation.IsMethodPresent(类型, 成员, 参数个数)`，不是按版本号猜；文件注释原文 *"If they don't exist, we cause the app to fail to connect."*，调用点在 `:148`（`Connect` 开头），失败即 `throw`。
2. **`IsApiContractPresent` 降级为记账列。** 判据是"成员在不在"，contract 只是事后区分"contract 没到"与"contract 到了但成员缺"这两种不同机器；本批实现里它是判据行那格 `contract12=`，**不参与拆连接**。
3. **落地位置**：`ClashUWP/Vpn/PlatformCapability.cs`（六员表 `DataPlaneRequired` 是唯一来源；`Check` 是纯函数，可注入探针；`CheckDataPlane()` 进程级缓存并存入 `Last`），调用点 `ClashUWP/Vpn/ClashVpnPlugin.cs:637`——缺席走 `AbortOrThrow` + 滚动日志 `capability` 行 + `evt=connect-abort stage=capability`，**不进 `Start`**。
4. **一处刻意的偏离**：sample 探针失败直接抛，我们 **fail-open**（照旧 Start，只记一整行 `Warn`）。理由是"没问到"≠"问到不在"，与 Docs/33 哨兵、Docs/45 读数中毒同一条纪律（判据不可信绝不动手）；拿一次元数据查询失败去拆一条**本来能连通**的会话，方向反了。
5. §五 末尾那条"失败形态未验"**仍然成立**：闸只保证"缺成员时不 Start"，没有回答"17763–20347 上缺的到底是这几员还是另有一层"。离线矩阵已钉（YamlShapeTest 1.0.138 组），真机仍是零样本。

---

## 六、B 档：有文档页、但本机编译面查不到（先证伪再立项）

| 成员 | Learn 现状（2026-10-29 现读） | 元数据（26100 / 28000） | 判读 |
| --- | --- | --- | --- |
| `VpnManagementAgent.Get/SetAlwaysOnActiveProfile(Async)` | 列在 Methods 表里，**摘要为空**；页面 moniker 含 26100/28000 | `AlwaysOnActiveProfile` **0 / 0**；`.local/vpnapi/VpnManagementAgent_26100.cs` 里 `AlwaysOn` 0 命中 | 文档承认有、SDK 不承认有 ⇒ 编不出来。语义只能从 auto-trigger 页倒推："多 profile 都 AlwaysOn 时只有被选为 Active 的那条生效" —— 这正好是我们多订阅多 profile 的形状，值得在有元数据的环境里重查一次 |
| `VpnChannel.ConnectionDetail` → `VpnConnectionDetailsPreview` | 属性页存在（moniker 仅 winrt-26100/28000），**摘要空** | `ConnectionDetail` 0、类型名 0 | 同上；这一员在 26100 的 winmd 里查不到，与我们本机 SDK 的 26100 转储相互矛盾，需要 Docs/39 那套 ilspycmd 流程在新 SDK 上重跑一次才能定案 |
| `VpnChannel.DisconnectReason` → `VpnDisconnectReasonPreview` | 属性页原文：Windows requirements = *"Windows 11, version 24H2 (introduced in 10.0.26100.0)；UniversalApiContract (introduced in v19.0)"*，返回类型 `VpnDisconnectReasonPreview` | 成员名 1 命中、类型名 0 命中 | 成员名字有、类型缺 ⇒ 投影不出可用属性。这是"为什么断的"唯一官方通道，对本仓 Docs/45 读数中毒那一族判据本该值钱；**卡在编译面，不在语义面** |
| `VpnChannel.SetErrorMessage(String, UInt32)` | 类页里列出且摘要为空；单参版显示 "Not supported."（占位，见 Docs/39 §七） | 转储 `VpnChannel_26100.cs:80` 与 `_28000.cs:80` **只有单参** | ★ 与 Docs/39 §三 第 9 行"26100 另有双参重载"**矛盾**，以转储为准 ⇒ 带错误码那半截（系统 VPN 页能显示我们给的失败原因）当前编不出来 |

一句话：这四个的共性是**文档已写、元数据未到**（24H2/v19 那一代），不是"我们漏用了"。要把它们变成候选，先决条件是换 SDK 重跑 Docs/39 的转储流程并留一手"能编过"的证据。

---

## 七、与"自动连"有关的三句结论（回答用户上一问的完整版）

1. **`AlwaysOn` 只到登录时**：ProfileXML 原文 *"AlwaysOn: … **This will automatically connect the VPN at sign-in** and will stay connected until the user manually disconnects."*；Intune 页把触发事件写成 *"Users sign in to their devices. The network on the device changes. The screen… turns back on…"*。
2. **登录前对第三方明文关闭**：*"Device tunnel can only be configured on domain-joined devices running Windows 10 Enterprise or Education version 1709 or later. **There is no support for third-party control of the device tunnel**"*，且 IKEv2 only。
3. **我们这侧的既有事实**：四处创建 profile 全写 `AlwaysOn = false`（`Backend/VpnProfileSetup.cs:250-251`、`:1188`、`:2094`，`Backend/StartupProbes.cs:105`），注释口径就是"骨架期先关掉，免得调试时甩不掉"；启动自动拨号的雷由 `settings.txt: autoProbe=1` 门控且缺省关（`Backend/AppSettings.cs:47-50`、`Backend/Diagnostics.cs:103-106`）。**清单里没有 `windows.startupTask`**（`Package.appxmanifest` 只有 `windows.backgroundTasks` 挂 `VpnPlugin`），所以"开机拉起"这一格目前是空的 —— 但按 §七.1，做自动连不需要它。
4. **后期那个开关的完整形状（建议，未实现）**：三态而不是布尔（不自动连 / 登录时自动连=本平台 `AlwaysOn` / 仅本 app 触发=`AppTriggers`，第三态按 §三.8 很可能做不到，先证伪）；打开前必须复核两条既有债 —— 拆干净（Docs/13 与 memory: Orphan NRPT machine blackout 的收工判据 `nrpt=0`、死接口路由=0）与不自动重拨（memory: Redial 828 loop、`HealthMonitor` 的 `MaxUnmanagedRedials` 闸）。

---

## 八、仍未验 / 明确边界（不写成"已核实"）

1. 本表每一格的"买到什么"**全部是文档级推理，一格未实测**；唯一例外是 §三.14 提到的档 3 投影缺成员（Docs/09 §15 已有真包前科）。
2. `AppId` 在 AppContainer 里到底给不给结果 —— 不知道。旁边的类比证据只能说明"端口表反查这条路可行"（`Backend/ProcessLookupProbe.cs` 的实测结论），不能推到 `IVpnPacketBuffer2.AppId`。
3. `FilePath`/FQBN 的字符串规范、`ForceAllTrafficOverVpn` 与我们 include 路由的优先级、`ActivityStateChange` 的 idle 判定时长 —— 官方**无明文**，三条都要实测才有答案，而实测需要一次被批准的拨号窗口。
4. §五 的失败形态（异常 / 静默 / 隧道装上但没包）未验，且我们没有任何一台 17763–20347 的设备；这条只能做成"预防性闸"，做不成"复现后修复"。
5. 本批不覆盖功能面缺口（逐秒流量曲线、跨全部组批量测活、节点搜索、主题、订阅导入导出等）—— 那一份是 Docs/26 的现役替代品，本批只补系统侧；功能面结论以现读代码为准，勿再引用 Docs/26 的表格状态（该文 §⓪.1 自己已声明过期）。
6. 状态基线：HEAD 仍是 `bdfb197`（= 1.0.132），工作树叠着 1.0.133/.1/.2/134/135/136 **六批未提交**；装机最新 1.0.133.2。本批（1.0.138）在这之上**产生了代码**：11 格接线 + 4 个纯判定层 + 数据面能力闸 + 清单 bump 到 1.0.138.0，见 Docs/78；本批仍未装机、未拨号。

---

## 九、收尾判据（本批）

- [x] 引用计数表（§二.①）与元数据检索表（§二.②）各跑一遍，数字落在文档里；两处非零（`ActivateForeground`、`ForceAllTrafficOverVpn`）逐行现读确认为注释。
- [x] Learn 现读 16 页（§二.③），凡引号内英文均出自当日抓取，winrt-28000 与 winrt-26100 moniker 混用处已注明。
- [x] 与 Docs/39 的转储交叉核对（`.local/vpnapi/`），发现并记录一处旧文矛盾（§一.6 / §六末行）。
- [x] 未改产品代码、未 bump `Package.appxmanifest`、未建会话、未碰整机网络、未写 `debug-cmd.txt`、未装机。
- [x] **自检拆掉三处假引用**（记下来防下批复犯）：① §三.13 原写"`WebProxyServers` 是第二个构造参数、三参工厂重载"—— 现读 `:3636` 后订正为四参、第 4 位传 null；② §三.14 与 §三.2 原写"`Status` 我们只在 C# 侧记数 / 读侧只用 `Buffer`"—— 现读 `:1834` 后订正，`Status` **早就在读**（T3 那一路）；③ §三.10 的 `ActivateForeground` 原打算按旧口径写"22000/IVpnChannel6"，类页 Version history 只列到 1803 ⇒ 改成只引元数据与转储。三处都是"二手汇报未落地成行号"造成的，凡进文档的行号一律自己 `sed` 一遍。
- [x] Docs/39 §三 第 9 行那句 `SetErrorMessage` 双参重载**已订正**（1.0.138，见 Docs/78 §七.4：26100/28000 转储只有单参）。
- [x] §五 的闸**已落地**（1.0.138，`Vpn/PlatformCapability.cs` + `ClashVpnPlugin.cs:637`），形状按官方 sample 的逐成员 `IsMethodPresent`，不是自创的版本号闸；`IsApiContractPresent` 只做 `contract12=` 记账。
