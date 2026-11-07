# 80 · 各家"分流"方案对照：归因发生在哪一层（官方 trafficFilter / WFP 驱动 / ETW / 目标级预计算 / 平台自带 per-app）

写作时间：2026-10-30。触发：用户"继续搜索，其他项目的分流方案"。
本篇只回答一件事：**别人做分流时，"这条流量属于哪个应用"是在哪一层、由谁算出来的**，以及每一层能不能搬进我们这个"MSIX 包 + AppContainer 插件宿主 + 内嵌 mihomo"的拓扑。

本篇是 Docs/79 §八/§九 的续篇（那两节记的是一轮自我撤回：GitHub code search 整词匹配 ⇒ 别拿"0 命中"当"没人用"的证据）。

---

## 〇 先把两个粒度分开（很多争论其实是在混着说）

| 粒度 | 判据是什么 | 谁不需要归因 |
|---|---|---|
| 按目的地分流 | 目标 IP/网段/域名 | 只需要 L3/L7 目的地址 ⇒ 平台路由表或自家引擎就能做 |
| 按应用分流 | **发起这条流量的进程是谁** | 必须有人把"连接/socket/包"映射回进程 ⇒ **归因层** |

G9 要的是第二行。第二行的难点从来不是规则表达，而是归因由谁给：**用户态自己查表**、**平台给**、还是**内核给**。

---

## 一 分层总表（每格都有出处，逐条见 §二）

| # | 机制 | 归因发生在 | 需要的运行身份 | 粒度 | 对我们可用？ |
|---|---|---|---|---|---|
| 1 | 平台 per-app trafficFilter（插件侧 `channel.StartWithTrafficFilter` + `VpnAppId`） | **Windows 自己**（WFP/ALE 分类，进程对象是现成的） | 插件宿主身份即可（我们已在用） | 按应用 | ★已接、真机数据面塌陷（Docs/78 §12.10）。**但塌陷现在有了机制候选**：我们的 filter 全是 `Protocol=None(0)`，而官方枚举**没有 Any 档**、同拓扑第三方实测"None 永不匹配" ⇒ §2.10 + §三.1 |
| 2 | 平台 per-app trafficFilter（**profile/MDM 侧** `VPNv2/ProfileXML/<TrafficFilter>`） | 同上，平台 | 由预配层写入（我们没接这一路） | 按应用 | **未试**。官方文档的"Sample plug-in VPN profile"里就明列这一节 ⇒ 见 §三 |
| 3 | 自带 WFP classify callout 驱动（Mullvad `win-split-tunnel`） | **内核**（进程对象 + `PsSetCreateProcessNotifyRoutineEx` 进程树） | 内核驱动（签名/INF，商店包装不了） | 按应用（可带子进程传播） | 结论性参考：证明"这件事该在内核做"，产品拓扑不可直接搬 |
| 4 | ETW `Microsoft-Windows-Kernel-Network` 订阅 | **内核事件流**（每条 send/recv/connect 自带 `PID`+四元组） | 需 **SYSTEM/管理员**（Velociraptor 原文：只能以 NT_USER/SYSTEM 附加） | 按应用（推给助手进程，再喂数据面） | 可用但**必须容器外且提权** ⇒ 是"归因从容器外带进来"最好的载体之一，见 §三.3 |
| 5 | 用户态查 TCP 表（mihomo `PROCESS-NAME`/sing-box `route.process`） | **自家进程轮询** | 非打包/全信任桌面进程（容器里 `rc=5`） | 按应用 | ★这就是我们现在的死路（Docs/79 §二 三证）；**两大 Go 内核逐字节同款** ⇒ 见 §2.8 |
| 6 | 目标级预计算集合（VpnHood：桌面大脑算好 per-context SQLite，宿主逐包查） | **容器外预算，容器内查表** | 普通包身份 | 按目的地（不是按应用） | 可直接搬：Docs/79 §五(b) 的实现骨架 |
| 7 | 平台自带 per-app（Android `VpnService.Builder.addAllowedApplication`） | **Android 内核按 uid 过滤** | 无需提权 | 按应用 | 不可搬到 Windows，但它是"为什么安卓版有、我们没有"的正式答案 |
| 8 | WinDivert `FLOW`/`SOCKET` 层（现真仓库 `basil00/WinDivert`） | **内核 WFP callout**，地址结构里直接带 `ProcessId` | 内核驱动（BOOT_START）+ 打开设备要**管理员** | 按连接/按 socket | 不可搬（签名 INF + 提权），但它是"PID 可以由内核白送"的最直白实物 ⇒ 见 §2.7.1 |
| 9 | NetFilter SDK 的 ALE 回调（Netch `Redirector`） | **内核驱动回调**（`info->processId`，连进程名都在特权侧解） | 宿主 `requireAdministrator` + 随包 `nfdriver.sys` | **按应用**（正则匹配进程路径） | 不可搬，但形态与 (b) 最像：驱动给 pid → 用户态名单判成员 ⇒ 见 §2.7.2 |
| 10 | WFP `ALE_{CONNECT,BIND}_REDIRECT` 改写**本地源地址**（Windscribe 拆包版） | **内核**按 `FWPM_CONDITION_ALE_APP_ID` 匹配应用，然后把该 socket 的源 IP 换成 `localIp`/`vpnIp` | 内核驱动 + 全信任 helper | **按应用**，且落到"源 IP"这一格 | ★**不可搬但是本仓 §五(b) 的已做成先例**：Windows 上"每应用一个源 IP"确实能work，只是做成的人用的是 WFP 而不是 VPN 平台 ⇒ 见 §2.7.3 |

---

## 二 逐家的实物证据

### 2.1 官方样例 microsoft/UwpVpnPluginSample（已归档：`archivedAt=2026-06-11T15:15:56Z`，最后推送 2023-12-12；日期经 GraphQL 现读，见 §五）

- `CSharp/TestVpnPluginAppBg/VpnPlugin.cs:483/514/545` —— 三条分支全部 `channel.StartWithTrafficFilter(assignedV4AddressList, …, config.routeAssignment, …, config.trafficFilterAssignment)`。
- `CSharp/TestVpnPluginAppBg/CustomConfiguration.cs:352-353/399-413` —— filter 的造法：`new VpnTrafficFilter(new VpnAppId(apptype, appname))`，`apptype ∈ {PackageFamilyName, FilePath, FullyQualifiedBinaryName}` 由 profile 的 `<trafficfilter>` XML 决定，再 `filter.Protocol`、`filter.RemoteAddressRanges.Add(...)`、`filter.RemotePortRanges.Add(...)`、`filter.AppClaims.Add(...)`。
- ★ 样例**不设** `RoutingPolicyType`（grep `ms_cfg.cs`/`ms_plugin.cs` 无命中）⇒ 用枚举缺省，而 `VpnRoutingPolicyType { SplitRouting = 0, ForceAllTrafficOverVpn = 1 }`（[windows-rs `Windows.Networking.Vpn.rdl`:1003-1006](https://github.com/microsoft/windows-rs/blob/main/metadata/winrt/Windows.Networking.Vpn.rdl)）⇒ 样例的 filter 与我们 `:split` 同形，**不构成对我们判决的反证**。

### 2.2 官方文档：per-app 分流的两个门（重要，我们只接过其中一个）

[VPN profile options](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/vpn/vpn-profile-options) 里"Traffic filters"列在 **Intune/Configuration Manager 可配**的表格里，并且**"Sample plug-in VPN profile"（`<PluginProfile>`，也就是我们这种插件型 profile）的 XML 里直接给了三条 `<TrafficFilter>`**：

```xml
<TrafficFilter>
  <App><Id>%ProgramFiles%\Internet Explorer\iexplore.exe</Id></App>
  <Protocol>6</Protocol>
  <LocalPortRanges>10,20-50,100-200</LocalPortRanges>
  <RemotePortRanges>20-50,100-200,300</RemotePortRanges>
  <RemoteAddressRanges>30.30.0.0/16,10.10.10.10-20.20.20.20</RemoteAddressRanges>
  <!--<RoutingPolicyType>ForceTunnel</RoutingPolicyType>-->
</TrafficFilter>
<TrafficFilter>
  <App><Id>Microsoft.MicrosoftEdge_8wekyb3d8bbwe</Id></App>
  <LocalAddressRanges>3.3.3.3/32,1.1.1.1-2.2.2.2</LocalAddressRanges>
</TrafficFilter>
<TrafficFilter>
  <App><Id>Microsoft.MicrosoftEdge_8wekyb3d8bbwe</Id></App>
  <Claims>O:SYG:SYD:(A;;CC;;;AU)</Claims>
</TrafficFilter>
```

读点三条：
1. **`<App><Id>` 收 Win32 绝对路径（还允许 `%ProgramFiles%` 这类环境变量）**，也收包家族名 ⇒ 平台侧的 per-app 身份模型覆盖桌面应用，这跟 §2.1 的 `VpnAppIdType.FilePath` 一致。
2. 官方每条 filter **都带着条件**（Protocol / Local&RemotePortRanges / Remote&LocalAddressRanges / Claims），第二、三条甚至只有 `LocalAddressRanges` 或只有 `Claims` ⇒ 条文确实**没说**"全空"是"不限"还是"永不匹配"；但 **`Protocol` 那一格本轮已由同拓扑第三方实测填上**（§2.10：缺省 `None(0)` ⇒ 匹配不到任何东西，官方枚举又**没有 Any 档**）⇒ 剩下的未知只落在"地址/端口段全空"这一格，不再包括协议。
3. 这条门是**预配层**（profile），与插件在 `Connect` 里调 `StartWithTrafficFilter` 是**两处不同的写点**。我们只接过后者（`ClashVpnPlugin.cs:1115`），前者在 1.0.138 被**主动**关着（`LocalSettings.ProfileMirrorRoutes` 的注释：同一格两处写=第二个读者，本仓这类债还了六轮），读侧倒是永远开着 —— `ProfileDump.cs:71-86` 会把 `TrafficFilters=` 的数量印出来并 Warn。⇒ **未试门有现成复核通道**。

路由语义的官方原文（[VPN routing decisions](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/vpn/vpn-routing)）：
> "For a UWP VPN plug-in, the app controls the property. If the VPN plug-in indicates the default route for IPv4 and IPv6 as the only two Inclusion routes, the VPN platform marks the connection as Force Tunneled."

⇒ 我们下发 `0.0.0.0/0` ⇒ 平台把连接标成强制隧道，这句现在是官方口径（此前是 `AppSplit.cs` 里我们的自读）。同页另一句也值得记：**"Routes can also be added at connect time through the server for UWP VPN apps"**（连接时的路由由插件给，正是 `VpnRouteAssignment`）。

### 2.3 VpnHood：完全不走平台 per-app，做"容器外预计算 + 逐包查 + fail-closed"

- org 级：`StartWithTrafficFilter` = 0、`StartWithMainTransport` = 2（`src/Core/VpnHood.Core.Client.Devices.WindowsVpnPlugin/WindowsVpnPluginService.cs:54` 注释："IVpnPlugIn.Connect is a synchronous contract: StartWithMainTransport must be called before it returns"）。
- 它的分流是**目的地级**：桌面大脑把国家/IP/域名集合预计算成 per-context 的 SQLite，宿主逐包查成员，**查不到就 fail-closed**（[docs/split-ip/README.md](https://github.com/vpnhood/VpnHood/blob/main/docs/split-ip/README.md)）。文档明写 "split-ip-via-app" **不等于** per-application。
- `WindowsVpnPluginFolders.cs` 注释独立确认：宿主跑在 **AppContainer**、包内 `LocalState` 是应用与宿主**唯一互达**的目录、没有包身份就没有 profile/插件。
- 它还独立记录了同一批平台坑：`AlreadyConnected` 僵尸（"Windows 的 VPN 服务卡在它自己已丢失的那条连接上，应用侧任何调用都结束不了"）、profile 列举 `0x80070006`、外层 server 用 TEST-NET-1、phonebook 落在包内、WMI 被沙箱拒、`IpPrioritizeRemote=0`。

⇒ **可搬的东西**：跨边界只有一个文件通道（我们已经是 `LocalState\*.txt` 的形状）；策略在容器外算完、容器内只做"这包在不在集合里"的判定；判不出来时 fail-closed 而不是静默放行。

### 2.4 Mullvad `win-split-tunnel`：内核 WFP callout 做 per-app 排除（生产级先例）

[mullvad/win-split-tunnel](https://github.com/mullvad/win-split-tunnel)（C++，GPL-3.0，最后推送 2026-09-01，未归档）。README 的 Main features 第一条就是我们要的那件事：**"Exclude network traffic from VPN tunnel based on process paths."** 架构（README "Architecture" 一节 + 源码树）：

- `src/firewall/`（`callouts.cpp`/`classify.cpp`/`appfilters.cpp`/`filters.cpp`/`sublayer.h`）= WFP 集成。README 逐条：*"Socket bind redirection. Excluded apps aren't allowed to bind to `inaddr_any`/`in6addr_any` or bind to the tunnel interface"*、*"Traffic blocking. Excluded apps aren't allowed to communicate inside the tunnel"*、*"Traffic approval to override Mullvad VPN app WFP filters"*。
- `src/procmgmt/` + `src/procmon/` + `src/containers/procregistry.cpp`/`registeredimage.cpp` = 驱动自己维护**完整进程树**，注册进程创建/退出通知，"atomic process classifications remove any races that could enable traffic leaks"、"propagation of exclusion flag to child processes"。
- 用户态只当**配置代理**：agent 提供"要排除的应用路径集合" + 隧道 IP + 主网卡 IP，并负责持续刷新（README：*"the driver needs a user mode agent to initially and continuously provide it with configuration data"*）。
- `leaktest/split-tunnel/st1..st7` = **按编号排的泄漏测试套件**（`leaktest/README.md` + `settings.cpp`）。

⇒ 三个判断：① 这件事在业界的"正解"是**让内核归因**（进程对象本来就在那儿），不是用户态轮询；② 它比我们的 trafficFilter 尝试多做了一层"**bind 侧重定向**"，即排除的应用不许绑隧道地址 —— 我们的模型里对应的缺口是"名单外应用绝不能碰到隧道"，这一格我们只有黑洞哨兵在兜；③ 产品不可搬：内核驱动要签名/INF，MSIX 商店包不可能带（[[project-store-restricted-capability-approval]] 那条审批是 `networkingVpnProvider`，跟驱动无关）。

### 2.5 ETW `Microsoft-Windows-Kernel-Network`：容器外、事件驱动的端口→进程

先例（都是真实在用这套做归因的项目）：

- [domcyrus/rustnet](https://github.com/domcyrus/rustnet) `crates/rustnet-host/src/windows/etw.rs` 头部注释原话：**"…entirely between two refreshes. The Microsoft-Windows-Kernel-Network ETW provider reports the PID and tuple at the time of the network operation."** —— 也就是说他们上 ETW 正是为了补"两次轮询之间的短命连接"（我们 §一 第 5 行那条轮询路线的固有空洞）。实现细节可抄：provider GUID `7dd42a49-5329-4832-8dfd-43d979153a88`（网络）+ `22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716`（Kernel-Process，keyword `0x10` 进程启动）配 `pid→镜像名`；**固定 session 名 + 启动时 `stop_trace_by_name`**，注释理由："Sessions outlive their owning process; without this, a crashed run would leak its session until reboot."
- [Velociraptor](https://github.com/Velocidex/velociraptor) `artifacts/definitions/Windows/ETW/KernelNetwork.yaml`：事件口径 `10=DataSent, 11=DataReceived, 12=ConnectionAttempted, 15=ConnectionAccepted, 42/43=UDP 发/收`；**权限那一格是硬话**：*"NOTE: We can only attach to this provider when running as NT_USER/SYSTEM."*
- 载荷字段（[repnz/etw-providers-docs 的 manifest](https://github.com/repnz/etw-providers-docs/blob/master/Manifests-Win10-18990/Microsoft-Windows-Kernel-Network.xml)）：每条事件带 `PID, size, daddr, saddr, dport, sport, seqnum, connid`（TCP 那几型还有 `startime/endtime/mss/sackopt`），task `TCPIP=10` / `UDPIP=11`，keyword `IPV4=0x10` / `IPV6=0x20`。
- [kevoreilly/CAPEv2](https://github.com/kevoreilly/CAPEv2) `modules/processing/network_etw.py` 给了"多源归因阶梯"的形状：Sysmon EID3（全路径）→ kernel-ETW → DNS→pid 关联 → HTTP (host,uri)→pid，并且**缺源就留空 `process_name`**，不猜。

⇒ 对我们这条路意味着什么：ETW 是**唯一能在容器外拿到"实时四元组+PID"**且**不需要自写驱动**的通道。它直接顶替 Docs/79 §五 (a) 里"`SRC-PORT` 靠轮询追流、首包可能落在规则之前"的那半缺陷 —— 因为 connect 事件在连接建立那一刻就带 pid。代价两条，都是硬的：**(i) 必须提权**（Velociraptor 原文只认 SYSTEM/管理员；我们那个 runFullTrust 的 `ClashUWP.Cli` 桌面桥是否非容器、是否能提权，正是 §五 待验的第一格）；**(ii) ETW 会话是机器级全局资源**，崩溃会漏会话到重启 —— 这条与"实测不得占整机网络/不许留残留"的纪律同类，要单独设计收工判据。

### 2.6 Android：平台自带 per-app，是"为什么 CMFA 有、我们没有"的正式答案

[VpnService.Builder.addAllowedApplication](https://developer.android.com/reference/android/net/VpnService.Builder)：*"Adds an application that's allowed to access the VPN connection. If this method is called at least once, only applications added through this method (and no others) are allowed access. Else (if this method is never called), all applications are allowed by default. If some applications are added, other, un-added applications will use the system network as if the VPN isn't running."*（[官方 VPN 指南](https://developer.android.com/develop/connectivity/vpn) 给的正是 chrome/youtube 白名单那段代码。）

⇒ 一句话：Android 的"未列入的应用像 VPN 不存在一样走物理网卡"是**内核按 uid 做**的、语义写明、不需要归因；Windows 插件侧对应的就是 §一 第 1/2 行那一套 WFP trafficFilter，而它**语义没写全**（未匹配怎么走、空列表是什么，官方无明文 —— 见 `AppSplit.cs` 里那段"官方原文能背书到哪"）。我们和 CMFA 的差距不是规则表达，是平台有没有把归因白送。

（另：`LocalSettings.cs:56` 早记过一条同类对比 —— 安卓 `VpnService.protect()` 那种"这个 socket 绕过隧道"的表达能力，在 UWP 插件侧不存在。）

### 2.7 特权侧归因家族：WinDivert / NetFilter SDK / WFP ALE 重定向（本轮第二路检索，结论逐条现读）

#### 2.7.1 WinDivert —— "PID 由内核白送"的最直白实物

真仓库是 **[basil00/WinDivert](https://github.com/basil00/WinDivert)**（`rdfio/*` 已 404，别再按旧组织名找）。

- [`include/windivert.h`](https://github.com/basil00/WinDivert/blob/master/include/windivert.h)：`:79-80` `WINDIVERT_LAYER_FLOW = 2` / `WINDIVERT_LAYER_SOCKET = 3`；`:100` 与 `:115` 两处 `UINT32 ProcessId;`（FLOW 与 SOCKET 层的地址结构各一），`:129` 是 reflect 层的 handle pid。**⇒ 归因不是它去查表，是它在 flow/socket 层直接给。**
- 装的是内核 callout 驱动：`inf/windivert64.inf:3` `Class=WFPCALLOUTS`、`:33` `StartType=0`（BOOT_START）；`dll/windivert.c` 打开设备走服务安装 ⇒ 要管理员。
- **sing-box 也带这张驱动**（`common/windivert/assets/WinDivert64.sys` 直接嵌进二进制），但它只用在 **`LayerNetwork`**：`protocol/bridge/backend_windows.go:171` `windivert.Open(nil, windivert.LayerNetwork, PriorityHighest, FlagSendOnly)`、`:348` 同样 `LayerNetwork` ⇒ **拿来桥接端口，不拿来归因**；归因仍走 §2.8 的 TCP 表。而 `common/windivert/driver_windows.go:56-57` 把 `ERROR_ACCESS_DENIED` 直译成 `"windivert: open device (administrator required)"` —— 这一行是"这条路的运行身份门槛"的第一手口径。

⇒ 对我们的意义：`FLOW`/`SOCKET` 层是"没有 TCP 轮询空洞、又不用自己写驱动"的归因源，但它的两个前提我们一个都没有（内核驱动 + 管理员）。它存在的价值是**给 §一 第 5 行的"用户态轮询"提供最明确反证**：业界做这件事时，pid 是别人给的，不是自己查的。

#### 2.7.2 Netch —— NetFilter SDK 的 ALE 回调给 pid，连进程名都在特权侧解

**[netchx/netch](https://github.com/netchx/netch)**（GPL-3.0，透明代理重定向器）。

- `Redirector/Redirector.cpp:191` `nf_init("netfilter2", &EventHandler)` ⇒ 用户态客户端接 NetFilter SDK 的 WFP callout 驱动（随包 `Storage/nfdriver.sys` + `Redirector/include/nfapi.h` + `static/nfapi.dll`）。
- `Redirector/EventHandler.cpp:181/191/195/203` 直接用 `info->processId` 判名单；`:43-58` `GetProcessName` **首选 `nf_getProcessNameFromKernel`**，失败才退 `nf_getProcessNameW`（`nfapi.h:276/288`，另有 `nf_adjustProcessPriviledges()` `nfapi.h:292`）。
- 粒度=**按应用**：`bypassList`/`handleList` 是**进程路径正则**（`:77-95` `regex_search(name, wregex(...))`），`:123` 还会回看父进程 `PE.th32ParentProcessID`。
- 运行身份：`RedirectorTester/App.manifest:7` `<requestedExecutionLevel level="requireAdministrator" .../>`。

⇒ 两点可搬的**形状**（不是代码）：① 名单匹配用正则 + 父进程回看，这是"应用集合"在特权侧的最低成本表达；② 名称解析放在驱动里做，而不是拿到 pid 再回用户态 `OpenProcess` —— **我们那次 `rc=5` 的失败正好是后一种**（Docs/79 §二 证 1）。

#### 2.7.3 Windscribe —— 已做成的"每应用源 IP"，靠 WFP 而不是 VPN 平台

★ 仓库名订正：是 **[Windscribe/Desktop-App](https://github.com/Windscribe/Desktop-App)**（"Public mirror of the Windscribe VPN desktop client"，1,148★）；`windscribe/client` **404 不存在**。

- 用户态全信任 helper 下过滤器：`src/helper/windows/split_tunneling/callout_filter.cpp` `:502-504` 把 callout 挂到 `FWPM_LAYER_ALE_BIND_REDIRECT_V4`，`:517-519` 挂 `ALE_CONNECT_REDIRECT_V4`，`:532-534`/`:546-548` 是 V6 两个；过滤器的匹配条件一律是 `condition.fieldKey = FWPM_CONDITION_ALE_APP_ID`（`:591`/`:636`/`:683`/`:721`/`:765`/`:810`），层分别落在 `:610`/`:655`/`:692`/`:739`/`:783`。`:583` 还有一句实测注记：*"According to the tests, it works well and no need to make the FWPM_LAYER_ALE_BIND_REDIRECT_V4 filter for TCP traffic"*（TCP 走 connect 层，非 TCP 走 bind 层）。
- 内核侧动作（`src/splittunneling/windows/CalloutFunctions.c`）：`FwpsAcquireWritableLayerDataPointer` 之后，对 `FWPS_LAYER_ALE_CONNECT_REDIRECT_V4` 的 `FWPS_CONNECT_REQUEST`，按 `calloutData->isExclude` 调 `redirect(&connectRequest->localAddressAndPort, isExclude ? localIp : vpnIp)`；`BIND_REDIRECT_V4` 同一套（对 `FWPS_BIND_REQUEST`）。**⇒ 它把"这条流量属于哪个应用"直接物化成"这个 socket 的源 IP 是哪个"**，数据面只看源 IP 就能分流，零端口表、零轮询。
- 防回环：`:210-220`（connect）与 `:234-245`（bind）各有一段沿 `previousVersion` 链数 `modifierFilterId == filter->filterId` 的计数，"Don't redirect the same socket more than 3 times" ⇒ 超了返回 `STATUS_TOO_MANY_COMMANDS`。

⇒ 三句话结论：① Docs/79 §五(b)"每应用合成源 IP"**不是我们的空想**，Windows 上已有开源实现做到过，只是做在 WFP 层；② 它需要的东西（签名驱动 + 全信任 helper）恰好是我们商店包拓扑里**拿不到的两样**；③ 反过来看我们唯一那扇门：`VpnTrafficFilter` 的 `AppId` 与 `VpnPacketBuffer.AppId` 是平台侧同一类 ALE 归因的**白送接口** —— 所以 §三.1 那一格（换 filter 形状）仍然是代价最小的下一手。

### 2.8 两大 Go 内核：归因层与我们逐字节同款，差别只在"跑在容器外 + 有提权服务兜底"

- **mihomo** [`component/process/process_windows.go`](https://github.com/MetaCubeX/mihomo/blob/Meta/component/process/process_windows.go)（分支 `Meta`）：`:16` `tcpTableFunc = "GetExtendedTcpTable"`、`:18` `"GetExtendedUdpTable"`、`:20` `"QueryFullProcessImageNameW"`、`:210` `windows.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, ...)`；`:188` 处理 `ERROR_INSUFFICIENT_BUFFER` 后重取表。⇒ **与 Docs/79 §二 证 1 里我们复刻的那三步完全一致**，我们撞的 `rc=5` 就是这条链的第二步在 AppContainer 里失败。
  ★ 取证口径订正（本轮现读，见 §五）：`MetaCubeX/mihomo` 的 `fork=false`、`parent=null` —— 我此前"它是 fork ⇒ 代码搜索排除"那句**是错的**。真实原因是它的**默认分支 `main` 已经不是 Go 内核**（`main` 只有 37 个条目，是一包 Python pydantic 模型，仓库描述 "A simple Python Pydantic model for Honkai: Star Rail parsed data from the Mihomo API."），Go 内核在 `Meta`/`Alpha` 等分支上（另有 `Mitm`/`android-open`/`dev-conn-prepare`/`dev-refactor-udp`/`memory`/`rm`）。GitHub 代码搜索只覆盖默认分支 ⇒ **命中 0 的正确解释是"默认分支上没有这段代码"，不是"fork 被排除"**。教训不变但机制变了：**跨分支项目要按分支读文件，别拿全仓搜索命中数当证据。**
- **sing-box** [`common/process/searcher_windows.go`](https://github.com/SagerNet/sing-box/blob/testing/common/process/searcher_windows.go)（分支 `testing`）：`:39-40` `FindProcessInfo(...) → winiphlpapi.FindSocketOwner(network, source, destination)`（`sagernet/sing` 的 `common/winiphlpapi` 里就是 `GetExtendedTcpTable(TcpTableOwnerPidConnections)`），`:88` `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)`、`:95` `QueryFullProcessImageName`。⇒ **同款三步，同款容器外前提**。它多做的两件：`svchost` 归属用注册表 `Parameters\ServiceDll` 补（`:58-79`）；失败后 `ProcessInfo=nil` ⇒ `route/rule/rule_item_process_name.go` 直接判不匹配（**同样 fail-open**）。
- ★ **两家"取不到归因时都不出声"，这一条直接解释我们的现象**：mihomo `tunnel/tunnel.go:352-380` 的 `FindProcess` helper 里，`process.FindProcessName(...)` 失败只 `log.Debugln("[Process] find process error for %s: %v", ...)` 然后**继续往下走**，`metadata.Process` 留空 ⇒ ① 这就是 `/connections` 两列恒 `(空)` 的出处；② **它是 Debug 级**，发布版日志口径（info）里永远不会出现 —— 与 [[feedback-vpn-forensics-metrics]] 的"失败是静默的"同族。开关是顶层 `find-process-mode: strict|always|off`（[`component/process/find_process_mode.go`:9-13](https://github.com/MetaCubeX/mihomo/blob/Alpha/component/process/find_process_mode.go)，`config/config.go:63/444/503`，缺省 `strict`）：`strict` 只在有进程规则时查、`always` 每流查、`off` 不查。⇒ **我们若在诊断期想看全这一行，得把内核日志级别调到 debug，而不是等它在 info 里冒出来。**
- 它对我们的拓扑最有价值的一条是**兜底通道长什么样**：`experimental/boxdd/cmd_service_windows.go:22` `serviceDescriptionText = "Privileged service for sing-box"`（装成系统服务，`:159` 注册描述），对端身份用 `experimental/boxdd/peer_windows.go:89` `windows.GetNamedPipeClientProcessId(...)` 拿 —— **命名管道 + "谁连我我就知道 pid"**，这正是"特权侧代答"的最小实现骨架（它代的是"连接方是谁"，不是"这条流属于谁"，两者别混）。
- 规则侧表达：`docs/configuration/route/index.md:120-126` `find_process` —— *"Only supported on Linux, Windows, and macOS"*，且它只是"没有 `process_name`/`process_path`/`package_name`/`user`/`user_id` 规则时也开启进程查找用于日志"的开关。⇒ 内核系（Linux `af_packet`/netlink、macOS）才谈得上 `user`/`package_name`；Windows 只有 pid→路径这一条。

⇒ 汇总成一句可验收的话：**"用户态查 TCP 表"在 Windows 上是两家 Go 内核的共同选择，而它们都假设自己能以非容器身份运行；把它们放进打包容器里，归因必然与 mihomo 同死 —— 不是我们实现得差，是这一层的运行身份不够。**

### 2.9 三家 GUI 的兜底：谁给内核那张"特权身份"（本轮第三路检索，逐条现读）

内核自己不声明需要特权（官方 wiki 源 `MetaCubeX/Meta-Docs` 全文只有 1 处"管理员"，还在 ntp 页；`docs/config/inbound/tun.md` 只讲防火墙与 DNS 泄露）⇒ **义务全由外壳兜**。三种兜法都是"把内核搬到容器外的特权进程里"：

- **Clash Verge Rev —— 装成 Windows 服务，服务直接 spawn 内核**。仓库 [clash-verge-rev/clash-verge-service](https://github.com/clash-verge-rev/clash-verge-service)：`src/install.rs:215/222` `display_name: "Clash Verge Service"`、`account_name: None, // run as System`；`src/service/core.rs:136` `process::spawn_process(bin_path, &args, log)`、`:191` `process::find_processes("verge-mihomo")` ⇒ **内核是 LocalSystem 服务的子进程**，`GetExtendedTcpTable` 那条链自然通。GUI 自己跑内核只在已经是管理员时（`src-tauri/src/core/manager/lifecycle.rs` 的 `should_wait_for_service`）。★ 另有一条与我们同族的旁证：`src-tauri/src/core/win_uwp.rs` 调 `enableLoopback.exe`（CheckNetIsolation 环回豁免）—— 那是**打包应用的环回问题**，不是分流，别混。
- **Mihomo Party（现名 [mihomo-party-org/clash-party](https://github.com/mihomo-party-org/clash-party)）—— 没有服务，整 GUI 提权重启**：`src/main/core/permissions.ts:259` `throw new Error('Windows platform requires running as administrator')`、`:263 restartAsAdmin(forTun)`、`:287` PowerShell `Start-Process ... -Verb RunAs` ⇒ 内核继承管理员令牌。
- **FlClash（[chen08209/FlClash](https://github.com/chen08209/FlClash)）—— Rust 助手服务**：`services/helper/src/service/windows.rs:26` `SERVICE_NAME = "FlClashHelperService"`、`:27 OWN_PROCESS`、`:43-45` `Run{owner_sid}/Install{owner_pid}/Uninstall` ⇒ 同样把特权面搬进服务。

⇒ 三家**没有一家**试图在打包/受限上下文里做归因；per-app 分流的表达全部退回 mihomo 的 `PROCESS-NAME`/`PROCESS-PATH` 规则，**特权是外壳给的**。这正是 Docs/79 §五 那条"归因从容器外带进来"的产业版本。

### 2.10 ★ 同拓扑第三方实测：Sallyport（C#/WinRT 插件宿主）已经量过我们那一格

**[JiarongGu/Sallyport](https://github.com/JiarongGu/Sallyport)**（默认分支 `main`，最后推送 2026-10-21）。它的 `docs/DECISIONS.md` D12 记录了一次**与我们拓扑相同**的尖峰：MSIX 包 + `vpnClient` 后台任务 + 自定义宿主（`Executable` + `EntryPoint`，`WinRT.Host.dll` in-process），代码在提交 [`e8cb2e4`](https://github.com/JiarongGu/Sallyport/commit/e8cb2e4)（`spikes/VpnPlugin/{Plugin,PluginHost,Control,UdpSend}` + `build.ps1`，事后从主线删除，但 git 里可取）。它的实测四条，逐条对我们有用：

1. **`VpnTrafficFilter.Protocol` 的缺省值让它匹配不到任何东西**。原文：*"App filters work only with an explicit protocol. A filter's `Protocol` defaults to `None` (0) and then matches nothing — curl was refused at once under its plain, lower-case, `%windir%` and device-path forms, at the plug-in and at the profile alike. With `Protocol` TCP and UDP the plain path matched."* 代码侧形状在 `spikes/VpnPlugin/Plugin/SpikePlugin.cs:68-76`：注释 **"`<protocols>tcp,udp</protocols>`: one filter per protocol — a filter's Protocol defaults to None (0)"**，构造是**每个协议一条 filter**（`:76` `new VpnTrafficFilter(new VpnAppId(VpnAppIdType.FilePath, path)) { RoutingPolicyType = policy, Protocol = protocol }`）。
   ★ 官方元数据与条文都不反驳它、反而支持它：现读 [windows-rs `metadata/winrt/Windows.Networking.Vpn.rdl`:838-846](https://github.com/microsoft/windows-rs/blob/main/metadata/winrt/Windows.Networking.Vpn.rdl) ⇒ `enum VpnIPProtocol { None = 0, Tcp = 6, Udp = 17, Icmp = 1, Ipv6Icmp = 58, Igmp = 2, Pgm = 113 }` —— **没有 "Any/All" 这一档**；而 [VpnTrafficFilter 官方页](https://learn.microsoft.com/en-us/uwp/api/windows.networking.vpn.vpntrafficfilter) 对 `Protocol` 的措辞是 *"Gets or sets the IP protocol **that is allowed** by this traffic filter"*。⇒ "缺省=不限"从来不是条文说的，是我们（和很多人）默认的读法。
2. **未匹配流量在 split route 下是"被拒"，不是"绕开 VPN 直连"**：*"under a split route only the listed program's packets reached the plug-in, and an unlisted program's traffic to the routed prefixes was refused, not sent direct."* ⇒ 与 Docs/78 §12.10 判据 1（VPN 路由段对未匹配应用 773 ms 失败）**同向**，是第三方独立复现。
3. **`ForceAllTrafficOverVpn` 关的是应用，不是路由**：*"Force policy confines the program, not the routes: a listed program forced through the VPN could not reach a destination outside the VPN's routes ('unreachable network')."* ⇒ 我们 `:force` 那一档若将来启用，这条是预期行为，不是 bug。
4. **默认路由下 app filter 关不住别人**：*"A default route is not confined by app filters: with 0.0.0.0/0 and the listed program filtered, other programs' connections went into the VPN as it started."* ⇒ **这条是我们从没试过的组合方向**：我们下发 `0.0.0.0/0`（平台标 Force Tunneled，见 §2.2），若"名单内应用被 filter 关出去"这条路走不通，反过来"**默认路由 + filter 把要绕开的应用关到物理网卡**"是同一扇门的另一种用法 —— 但它同样被 1. 那格（Protocol）挡住。
5. 另有一条与我们旧结论同向的：*"The plug-in cannot end its own connection: `TerminateConnection` never did in four runs, and a timer in its process fired late or not at all — the process appears to be suspended between the platform's events."* ⇒ 印证 [[reference-vpnchannel-api-26100]]（插件侧没有自主退出原语）与"宿主两次事件之间被挂起"这一读法。

★ 与我们自己数据的**张力，必须写下来而不是抹平**：B 段（arm=3、`filterProto=none`）仍有 `Encapsulated=1524`，且 `FlowAppId present=12` 全是本包 —— 若"None ⇒ 一条都不匹配"，本包 filter 也不该命中，那 1524 包就该算"未匹配流量进了隧道"，与它第 2 条相反。两种读法都可能：① 本包作为 VPN 的拥有者包被平台另待；② `AllowInbound/AllowOutbound=true` 改变了未匹配的落点（它 `:63` 也是两个同值，但 `<allow>` 具体取过哪些值未逐条核）。⇒ **这恰好是下一轮最好的判据**：只把 `Protocol` 显式填上（其余一格不动），看 `Encapsulated` 是否回到工作态、`FlowAppId present=` 是否第一次出现第三方 —— 回来了就是 1. 成立、我们 arm=3 的"判死"要降级成"下发形状错误"；不回来就是这条第三方结论不外推到 AppContainer，§三 的排序也随之改写。

---

## 三 归因分层落到我们这个拓扑上，还剩哪几格

按"代价从小到大"排：

1. **★ 先把 `Protocol` 显式填上**（本轮新排到第一位，因为 §2.10 把它从"猜想"变成了"有第三方同拓扑实测 + 官方枚举无 Any 档"支撑的一格）。我们 arm=3 那两轮下发的 filter 全是 `Protocol=None`：`LocalSettings.cs:910` `DefaultFilterProtocol = "none"`，`VpnFilterSpec.cs:47` 也只认 `none|tcp|udp|icmp|ipv6icmp|igmp|pgm`（解析不过就回落 `none` 并出声）。
   要做成 Sallyport 那个形状需要一处**小改造**：协议从"标量"变成"列表"，并且**每个协议各生成一条 filter**（平台一条 filter 只能挂一个 `Protocol`，见 §2.10 的 `SpikePlugin.cs:68-76`）；本包那条 filter 与名单 filter 目前共用同一份 spec，所以还是那条老约束 —— 先拆"每条 filter 各自的条件"，否则一填就把"本包旁路"一起收窄（run 13/15/16/17 的黑洞根因）。
   **判据（一条就够）**：只改 `Protocol`、其余一格不动，看 `dataface-plugin.txt` 的 `Encapsulated` 是否回到工作态（对照臂 11923）、`FlowAppId present=` 是否第一次出现**第三方** PFN/path。回来了 ⇒ "第三臂判死"降级为"下发形状错误"，Docs/78 §12.10 的判决要改写重开条件；不回来 ⇒ §2.10 第 1 条不外推到 AppContainer，本路彻底收口，只剩 §三.4。
   ★【落地状态 2026-10-30，深夜再更正】**代码批 + 离线判据已做完（1.0.139，Docs/81）**：`filterProtocol` 成列表、每协议各摊一条 filter、本包那条钉成裸形状不被目的地收窄、缺省 `none`→`tcp,udp`（只在 `selfSplitTunnel` 非 0 时被读 ⇒ 出厂形状不变）。
   ★【2026-10-30 23:31 真机第一枪已跑，Docs/81 §七】形状那一格**实物成立**：`arm=3 … filters=2 == plan=2`、`proto=[tcp]`、四个 range `(空)`、本包那条没被收窄。但**协议到底会不会让 filter 真匹配，这条读数没拿到** —— 宿主在 `bridge-start 设 SKIP_SYSTEM_IPV6_CHECK` 之后再无一行（桥没回报 `rc=0`，无 WER/RasClient 错误事件），随即落 `AlreadyConnected` 僵尸态 ⇒ 只剩重启。⇒ 上面那条判据（`Encapsulated` 回工作态 / `FlowAppId present=` 出第三方）**仍是"待验"**，本篇 §一 第 1 行的"塌陷有机制候选"也就还停在候选。
   ★【1.0.139.**2** 已装机，Docs/81 §九】为了把"崩在哪一段"变成读数，`bridge-start` 到 `本进程首次启动桥` 之间原本不出声的三段（A 停桥重建判断 / B `DrainBridgeQueue` 的原生 `get_packet` 循环 / C `Fingerprint`）各加进+出两行。
   ★ 措辞订正（我自己 `.1` 那版写错的口径，Docs/81 §九.〇''）：**`RollingLog` 不是每行同步 Flush**，它是异步入队 + 单工作线程批量落盘（每批 ≤64 行、**最长 200 ms 才刷一次**，类注释自记"进程被直接杀掉时的损失窗口 ≤ 200 ms"）⇒ 三段只隔几毫秒，硬死时进线会整批丢，光加日志买不到归因。所以每条**进**行后补一次 `RollingLog.Flush(30)`（代价：平台 `Connect` 回调线程上有 ≤30 ms 有界等待，违反 RollingLog 注释里"不要在平台同步回调里调"—— 同一个 `Connect` 本来就同步等 3 s / 20 s，30 ms 不是新形状）。⇒ "进线有、出线没有"才真的钉死那一段。重启后一个窗口同时读"崩在哪一段"与"显式 tcp 会不会打死桥"，再走本节 1→2→3 的顺序。
2. **同一扇门再往后一格：目的地/端口条件**（原 §三.1）。官方每条样例 filter **都带条件**（§2.2 第 2 点），`filterRemoteAddresses`/`filterRemotePorts` 等仍是赋值级、同样要先拆 spec。⇒ 排在 1 之后：**先证协议，再证范围**，一次只动一格，否则两格同时改会读不出是谁的功劳。
3. **换一扇门**：profile/预配侧写 `<TrafficFilter>`（§2.2 第 3 点）。与上两格是不同写点，平台可能在建连前就装好分类；复核通道现成（`ProfileDump` 读侧 + Warn）。代价：违反"同一格两处写"的收债纪律，要先把权威表（`ConfigAuthority` 那一族）扩到 filter，别开第二个读者。★ §2.10 第 1 条里那句"at the plug-in **and at the profile** alike"说明**这一扇门同样吃 `Protocol=None`** —— 所以换门不解决协议那一格，顺序不能倒过来。
4. **容器外归因 + 容器内表达**（Docs/79 §五 (a)/(b) 的具体化）：归因源选 §2.5 的 ETW（事件驱动，无轮询空洞），落点选 (b) 每应用合成源 IP（命中稳定），规则用 `SRC-IP-CIDR`。前置待验两格：本包桌面桥是否非 AppContainer；它在非提权下能否附加 Kernel-Network（Velociraptor 说不行 ⇒ 大概率要提权或做成服务，而服务对商店包是新面积）。
   ★ 本轮新增两条支撑：① **(b) 已被开源做成过** —— Windscribe 的 WFP redirect 就是把"应用"物化成"源 IP"（§2.7.3），所以 (b) 的语义不是幻想，差别只在我们只能用 VPN 平台给的路由 + 自家 gvisor 栈，不能用 callout；② **代答通道的最小骨架有现成参照** —— sing-box 的 boxdd 用"系统服务 + 命名管道 + `GetNamedPipeClientProcessId`"（§2.8），我们若做"容器外助手算、容器内查"，跨边界就该是这个形状（我们现在的 `LocalState\*.txt` 文件通道等价物，只是它没有实时性）。
   ★ §2.9 补上生态口径：三家 GUI 无一例外把内核搬进**特权进程**（LocalSystem 服务 / 提权重启 / 助手服务）之后才有归因 ⇒ 这一格真正的内容是"要不要为商店形态引入服务面"，是产品决策，不是编码问题。
5. **内核归因**（§2.4 / §2.7 全族）：**产品不可搬，本轮把"为什么不可搬"钉死了** —— WinDivert 要 BOOT_START 驱动 + `administrator required`（§2.7.1 那条直译），NetFilter SDK 要随包 `.sys` + `requireAdministrator`（§2.7.2），Mullvad/Windscribe 同理。商店 MSIX 包既不能带签名驱动也没有全信任组件 ⇒ 凡"pid 由内核白送"的方案，在我们的拓扑里都只能当参考实现。

---

## 四 值得抄的工程细节（与结论无关，直接可用）

- **编号泄漏测试套件**（Mullvad `leaktest/split-tunnel/st1..st7`）：把"分流对不对"拆成 st1…st7 一条一条可重跑的泄漏用例。我们 G9 现在只有"三证 + 一次 A/B"，缺的就是这种**可重跑的判据清单**。
- **fail-closed 而不是静默放行**（VpnHood）；对应我们那条纪律：判据不可信绝不动手（[[project-health-watchdog]]）。
- **固定 session 名 + 开机先 stop_trace_by_name**（rustnet）：任何"跨进程/跨会话的全局资源"都要有回收动作，与 [[project-orphan-nrpt-machine-blackout]] 同族。
- **多源归因阶梯 + 缺源留空**（CAPEv2）：与 [[feedback-vpn-forensics-metrics]] 的"通道会说谎"口径一致。
- **名称解析放在特权侧一次做完**（Netch `nf_getProcessNameFromKernel` 优先、`nf_getProcessNameW` 兜底，§2.7.2）：对应我们那条"拿到 pid 之后再 `OpenProcess`"的失败点 —— 若将来做容器外助手，**助手应直接输出路径/包家族名，不要把裸 pid 递进容器**。
- **改写类 callout 必带防回环计数**（Windscribe 沿 `previousVersion` 数同一 filter 的重定向次数，>3 就 `STATUS_TOO_MANY_COMMANDS`，§2.7.3）：我们做"每应用合成源 IP"时同一风险存在（改写后的包再被自己命中），这条是**必须照抄的护栏**，不是可选项。
- **名单匹配用正则 + 回看父进程**（Netch `handleList`/`bypassList` + `th32ParentProcessID`）：我们的 `filterApps` 现在是精确串（`pfn:`/`path:`/`fqbn:`），一旦做容器外助手，"子进程继承归属"这一格迟早要补（Mullvad 也有对应的 `propagation of exclusion flag to child processes`）。

---

## 五 检索状态与自我订正

- **已并入**：容器外重定向/归因驱动这一路（WinDivert、NetFilter SDK/Netch、Windscribe、sing-box 的 WinDivert 用法与 boxdd 提权服务）⇒ §一 第 8/9/10 行 + §2.7/§2.8。本篇这一路的每个 `文件:行` 都是本轮用 GitHub Contents API 现读原文件后写下的（含一次仓库名订正：`windscribe/client` 不存在 ⇒ `Windscribe/Desktop-App`；`rdfio/WinDivert` 404 ⇒ `basil00/WinDivert`）。
- **已并入（第二轮）**：各家 GUI 的 TUN/归因特权模型（Clash Verge Rev 的 LocalSystem 服务、Mihomo Party 的 `-Verb RunAs`、FlClash 的 `FlClashHelperService`）⇒ §2.9；mihomo 的 `find-process-mode` 与取不到归因时的 Debug-only fail-open ⇒ §2.8；★ 以及**唯一一份同拓扑（MSIX + `vpnClient` 插件宿主）的第三方 per-app filter 实测记录** Sallyport `docs/DECISIONS.md` D12 + 尖峰提交 `e8cb2e4` ⇒ §2.10，并据此把 §三 的排序改写为"先证 `Protocol`，再证范围"。
- **仍未并入**：Sallyport 那条尖峰的 `PluginHost`/`Control` 侧源码逐行读法（本轮只读了 `SpikePlugin.cs` 的 filter 构造与 README、`DECISIONS.md` 的结论段）；以及它 `UdpSend/` 那个"复制两份 exe 只差路径"的夹具设计细节 —— 这两处若下一轮真要跑 A/B，值得回头抄成我们的离线夹具。
- ★ 第二轮的钉法：SHA 级引用（mihomo `Alpha`、Verge `dev`、clash-verge-service、sing-box `testing`、clash-party `smart_core`、FlClash `main`）都由并行检索代理取回，**本篇只保留我用 GitHub Contents API 现读原文件后逐条核对过的 `file:line`**；未能现读的（如 Verge GUI 侧 `lifecycle.rs` 的具体行号）在 §2.9 只写成机制描述、不写行号。
- ★★★ **订正本篇先前的一条取证口径**（同样订正 Docs/79 §八 末段与记忆）：我记的"`MetaCubeX/mihomo` 是 fork ⇒ GitHub 代码搜索默认排除 fork ⇒ 对它 0 命中不能读成上游没实现"——**"是 fork"这半句是错的**（现读 API：`fork=false`、`parent=null`）。0 命中的真原因是**该仓库默认分支 `main` 已不含 Go 内核**（`main` 是 37 个条目的 Python pydantic 包），Go 代码在 `Meta`/`Alpha` 分支。⇒ 结论方向不变（**别拿全仓搜索命中数当"没有实现"的证据**），但机制要按"代码搜索只覆盖默认分支 + 多分支项目要按分支读文件"重记。
- **归档日期回补**：`microsoft/UwpVpnPluginSample` 的归档**日期**本轮用 GraphQL 取到了 —— `archivedAt = 2026-06-11T15:15:56Z`（`pushedAt = 2023-12-12T23:00:58Z`）。REST `repos` 里 `archived_at` 为 `null`、`/events` 也查不到 ⇒ 我上一轮因此"撤回 2026-06-11"是**撤错了**，那个日期本来是对的；正确口径是**换 GraphQL 取，别因为 REST 没这个字段就判"取不到"**。
- 本篇所有"0 命中"型证据都跑过控制组（口径见 Docs/79 §九）。
- §三.1 的 filter 形状、§三.3 的两格前置，都是**待测**，不写成结论。本轮没有任何装机/拨号动作。
