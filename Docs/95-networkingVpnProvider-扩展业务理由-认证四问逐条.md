# 95 · networkingVpnProvider 扩展业务理由（认证四问逐条）

> 触发：2026-11-20 收到 Microsoft Store 认证团队（Anastasia）回信 —— 上一版理由"说明了怎么用"，但
> 需要**更详细的解释**，并明确列出了四问：业务必要性 / 范围与访问权限 / 保障措施 / 保证。
> 本篇就是这四问的成稿：**英文可直接粘 Partner Center**，另有紧凑版与邮件回信 cover。
> 建文时间：2026-11-20。对应产品 `9NV6BMCQ21G1` / 包身份 `8B8CC4F4.ClashUWP`。
> ★【2026-12-21】本轮的 500 字符版已由 [Docs/99 §四](99-复审补充二-新增防护-路由验证-CLI鉴权-控制器锁定.md) 更新
>   （加入 `NEW:` 新增防护信息）；§二 四问全文仍有效，重提时 500 字符框用 99 的版本、Notes 用 99 §三 B。
> ★【2026-12-09 命名订正】产品名统一为 **Nekovia**；`ClashUWP` 只作为
> **Partner Center 预留的包身份**（`8B8CC4F4.ClashUWP`，见 `Nekovia/Package.StoreAssociation.xml`）
> 与历史文档里的当时名称存在。产品名与包身份是两件事，包身份不随改名变动（改则上传被退，Docs/90 §一）。

---

## 一、这次为什么又没过（先把诊断说清楚）

回信的四问，是审核侧的**评分表**，不是修辞：

1. **Business necessity** —— 为什么必须有这个能力，以及**为什么替代方案或更低权限的实现不够**。
2. **Scope and access** —— 能力在**什么方式、什么时间**被使用，以及**如何把访问限制在所需功能**。
3. **Safeguards** —— 防滥用、防非预期行为、防用户伤害的措施，**包括用户控制**。
4. **Guarantee** —— 确认只用于所述目的，包括数据访问/写入上的限制。

对照 Docs/41 §二 那版（约 300 词）：它只正面回答了第 1 问的前半（"怎么用"），
第 1 问的后半（替代方案比较）、第 2 问的"限制"、第 3 问、第 4 问**都没有独立段落**。
审核侧看到的是一段产品自述，而不是一张逐条应答的表 —— 这就是"需要更详细解释"的落点。

本篇的写法照三条纪律：

- **每句都要能被包或源码核对**（出处见 §五），不写"为了更好体验""符合行业惯例"这类不可核的话；
- **不引用查不到的编号**（Docs/89 §二：`10.6.3`、`10.1.1.11` 在公开政策页查无此条，别写成"per policy …"）；
- **不把这封回信与工单 `2610230060002631` 混在一起**（对方明说只看认证结果与政策，看不到别的团队的工单）。
  ⇒ 下面正文里**一个 `headless` / `AppListEntry` 字样都没有**。

---

## 二、完整版（英文，优先用这一版）

> 粘之前先看字段有没有字数计数。没有上限就用这一版；有上限（例如只允许两千字符）用 §三 紧凑版。
> 段落标题按回信的四问逐字对齐，审核侧不用交叉比对。

```
networkingVpnProvider - expanded business justification

Product: Nekovia (Store ID 9NV6BMCQ21G1; Store-reserved package identity 8B8CC4F4.ClashUWP).

Nekovia is a VPN client for Windows, shipped as an MSIX package. It has no servers, no nodes, no
accounts and no bundled subscription: the user supplies a subscription (a configuration from a service
they already pay for, or from a server they run themselves), and the app connects the device to the
endpoints that subscription names. The tunnel is implemented as a Windows VPN plug-in because the
outbound protocols those subscriptions use - for example Shadowsocks, VMess/VLESS, Trojan, Hysteria -
are not implemented by Windows itself. networkingVpnProvider is the capability that makes this possible
for a packaged app, and it is the only capability we request beyond ordinary network access.

1. Business necessity: why the app needs networkingVpnProvider, and why alternative or lower-privilege
implementations are not sufficient

The product's function is a system-wide tunnel, not a per-application proxy setting. Someone who installs
a VPN client expects every program on the device to be covered - including UWP/AppContainer apps, games,
command-line tools and system components that have no proxy setting at all - and expects DNS to follow
the tunnel. That is the product; without it there is nothing to install.

Three implementing routes exist, and only one of them is available to a packaged app:

(a) Windows' own VPN client. Windows implements a fixed set of protocols (IKEv2, L2TP, SSTP, PPTP). The
endpoints our users own do not speak those; they speak the protocols listed above, which the subscription
defines. The documented extension point for a third-party protocol is IVpnPlugIn with VpnChannel - that is,
exactly networkingVpnProvider. The built-in client is not a lesser version of our feature: it cannot
connect to these servers at all.

(b) A kernel driver (WFP callout, TAP or WinTun) plus an elevated service. This is how many desktop VPN
clients achieve system-wide capture, and it requires administrator rights, driver signing and a
distribution channel outside the Store. An MSIX package cannot install a driver, and we deliberately do
not request runFullTrust or an elevated service. It would also take the session out of Windows' own VPN
controls, which is worse for the user, not better.

(c) A local HTTP/SOCKS proxy, or a helper that points other applications at one. This is the
lower-privilege implementation in the literal sense, and it fails the product's core promise: only
applications that choose to honour a proxy are covered; UDP and DNS are not; UWP apps ignore system
proxy settings; and the user ends up believing the device is protected while part of its traffic is not.
That is the specific harm a VPN exists to prevent, so we will not ship it as a substitute.

The capability also buys user protection that no driver-based design can: the session is owned by the
platform, appears as a normal VPN profile in Windows Settings, and can be stopped there without our
application running.

Consequence: without networkingVpnProvider this product has no implementation. Denying the capability
does not produce a narrower version of Nekovia; it produces no Nekovia.

2. Scope and access: how and when the capability is used, and how access is confined to the required
functionality

Manifest. The package declares four capabilities: internetClient, internetClientServer,
privateNetworkClientServer and the restricted capability networkingVpnProvider. It does not declare
runFullTrust, broadFileSystemAccess, packagesManagement or appDiagnostics, and it registers no startup
task.

API surface, and who calls it.
- Profile management (VpnManagementAgent). The UI calls AddProfileFromObjectAsync, GetProfilesAsync,
  ConnectProfileAsync, DisconnectProfileAsync and DeleteProfileAsync, and only against profiles the app
  created itself. It identifies those by package family name plus its own configuration schema, and
  refuses to modify any other profile.
- Protocol (IVpnPlugIn), implemented in one class inside the package's vpnClient activation host:
  Connect, Disconnect, Encapsulate, Decapsulate, GetKeepAlivePayload. The UI process never opens a
  VpnChannel.
- Channel (VpnChannel): AssociateTransport, StartWithTrafficFilter (assigned addresses, interface id,
  route scope, name-resolution scope, MTU and frame size, outer transport, traffic-filter assignment),
  Stop, TerminateConnection, LogDiagnosticMessage, and packet-buffer append/flush for packets returning
  from the tunnel.

When it is used.
- A profile for the user's subscription is created when the user adds a subscription or presses
  "create/rebuild profile". Profiles we create have AlwaysOn = false, and we write no application triggers
  unless the user manually sets that advanced key, so Windows never dials them at sign-in or on app
  launch.
- A session that carries user traffic begins only on an explicit connect: the Connect button in our app,
  or the user pressing Connect in Windows' own VPN UI (Settings or quick settings). Nothing dials on a
  timer or at sign-in, and opening a clash:// link only pre-fills a subscription URL and waits for the
  user to confirm the fetch. (After a package update the app runs a one-time self-check that briefly
  activates its own plug-in with a profile routed only to the documentation subnet 203.0.113.0/24 and
  carrying no user traffic, to confirm the component survived servicing; it is torn down and deleted
  immediately.)
- A session ends when the user disconnects (in our UI, in the notification, or in Windows Settings),
  when the user deletes the subscription or the profile, at sign-out, or when the app's watchdog finds
  the tunnel unusable and asks the platform to disconnect. The app holds at most one session at a time
  and tears down its own previous channel before accepting a new one.
- The periodic subscription refresh (in-process, user-configured interval) fetches the user's own
  subscription URL and rewrites configuration. It never connects.

Scope of capture, and how it is narrowed.
- While a session is up, the tunnel captures the device's IP traffic, as every VPN client does. Within
  it, three user-controlled layers decide what happens: the rules in the user's own subscription
  (proxy, direct or block, including domain and geo rules); a per-application list the user edits in
  the app (at most 100 entries, each DIRECT or REJECT, malformed lines refused with a stated reason);
  and the node or group the user selects.
- LAN destinations are reached only where the user's rules send traffic there; the app does not scan,
  enumerate or discover devices. The engine's control interface binds to 127.0.0.1 and is not exposed
  to the LAN or the internet.
- If the profile configuration is missing or invalid, or the platform data-plane APIs are absent on the
  OS build, Connect aborts before Start, so no half-open tunnel is left behind.

3. Safeguards: measures against misuse, unintended behaviour and user harm, including user controls

Consent and visibility. Every session is started from a platform-owned surface - our Connect button,
which calls the same platform API as Windows' VPN page, or Windows' VPN page itself - and afterwards the
session is a normal entry in Settings > Network & internet > VPN with the platform's own state. Our app
shows live connection state and posts a status notification carrying a Disconnect action, so a session
can be ended without opening the app.

User controls. The user can disconnect from our UI, from the notification or from Windows Settings; delete
the profile or the subscription, which removes the entry; choose nodes and groups; restrict IPv6; edit
the per-application list; and replace the DNS resolvers. None of this requires the app to be trusted
with anything beyond its own profiles.

No false "connected" state. While a session runs, the app probes the tunnel and the physical link. Two
consecutive probe failures, or more than one platform-initiated redial that the app did not ask for,
trip the watchdog: it asks the platform to disconnect and reports the failure in the UI and in the local
log. We do not display a connected state we cannot verify, and we do not advertise a kill switch we do
not have.

Safe teardown (a fixed defect, not a design intention). An earlier build deleted a profile while the
platform still considered its session live; the result was a root name-resolution rule and routes left
pointing at a dead interface, and the machine lost networking until the user reset it. The current code
disconnects first, waits until the platform reports the session is no longer connected (two consecutive
readings), and only then deletes the profile; if the platform does not confirm, it refuses to delete and
reports instead. After teardown it runs a read-only residual check. The UI and the plug-in use this single
implementation.

No content handling. The engine routes packets. It does not terminate TLS, does not install certificates,
does not decrypt, rewrite or inject payloads, and displays no advertising. Its decisions use the
destination address and port and, for domain rules, the hostname produced by the user's own DNS
resolution.

Data. Nothing is sent to the developer: no telemetry, analytics, advertising or crash SDK, and no
developer-operated endpoint of any kind. Outbound destinations are limited to the subscription host the
user typed, the nodes the subscription declares, a fixed list of public resolvers contacted with bare
TCP handshakes for health probes, the DoH resolvers in the generated configuration (user-replaceable),
and one status-code-only latency URL; all are enumerated in the privacy policy. Logs are local, rolling
and size-capped, and may contain the subscription URL and node names; they are never uploaded. Profile
writes are limited to profiles the app owns.

4. Assurance: the capability is used only for the stated purpose

Nekovia will use networkingVpnProvider only to create, run and tear down a tunnel that the user started,
to endpoints the user supplied. We will not use it to route traffic through infrastructure we operate (we
operate none), to monetize, sell or share traffic or metadata, to inject or modify content, to create
sessions the user did not ask for, or for analytics of any kind. The tunnel's scope stays the device's
own traffic; it is never extended to other devices or used to relay third-party traffic. The app is free,
has no account, no advertising and no in-app purchases.

Data restrictions follow from that: no payload retention, no history of destinations, no account and no
server-side store. What the app writes stays in its package's LocalState and is removed on uninstall.

If our use of the capability changes materially - a relay we operate, a different capture scope, or an
automatic or background session - we will submit a new justification before shipping that change.

The claims above can be checked. Source: https://github.com/yunmoxinghe/Nekovia
Privacy policy: https://github.com/yunmoxinghe/Nekovia/blob/main/Docs/PrivacyPolicy.md
Support contact: yunmoxinghe@outlook.com

We are requesting this capability for this product only.
```

---

## 三、实测是 500 字符硬上限 —— 框里只贴这一版（旧紧凑版作废）

> 实测：这个说明框在 **500 字符**处截断（用户贴回来的那段正好 500 字符，断在 `i.e. this capability.`）。
> §二 完整版（约 11,000 字符）和上一版紧凑版（约 2,800 字符）都进不去，**别再往这个框里粘长文**。
> 分工改成：框里 = 下面的 500 字符摘要（英文 490 / 中文 492，二选一）；完整论证 = 邮件回信（§四）+ 认证备注。

```
Need: Windows lacks SS/VMess/Trojan; a packaged app needs IVpnPlugIn. Plain proxies miss UDP/DNS; drivers need admin+signing.
Scope: 4 caps, no runFullTrust; UI: own profiles only, AlwaysOn=false; only plug-in host opens channel; user Connect only.
Safety: stoppable in Settings/notification; per-app bypass; failures: disconnect+report, no fake state; teardown verified.
Pledge: user-supplied endpoints only; no dev servers, monetization, interception, ads/telemetry; writes: own profiles.
```

字符数：**490 / 500**（含三处换行；不含文末空行）。粘之前用记事本核一遍长度；页面有计数器就以计数器为准。

四行与四问的对应：`Need`＝业务必要性（含"替代方案为何不够"）；`Scope`＝方式与时间＋访问如何被限制；
`Safety`＝防滥用/防伤害＋用户控制；`Pledge`＝只用于所述目的＋数据写入限制。

被这 500 字符挤掉、但仍必须出现在邮件里的：协议族展开、逐条 API、`AlwaysOn` 与启动任务、逐应用名单（≤100）、
收尾顺序与残留自检、零遥测与本地日志。审核员若要细节，邮件里有完整版。

### 中文版（492 字符，同一 500 定额下能装下更多内容）

```
必要性：Windows 只实现 IKEv2/L2TP/SSTP/PPTP，不实现订阅里的协议；打包应用做系统级隧道只能用 IVpnPlugIn。驱动方案需管理员权限与签名，MSIX 无法安装；代理只覆盖愿意走代理的应用，UDP、DNS、UWP 全漏，正是 VPN 要防的伤害。
范围：清单仅 4 项能力，无 runFullTrust、无启动任务；界面只用 VpnManagementAgent 管理自建 profile（AlwaysOn=false）；只有插件宿主开 VpnChannel；承载用户流量的会话只由用户点击连接发起（应用或系统 VPN 页），同时最多一条；定时刷新不拨号。
保障：设置与通知均可随时断开、可删 profile；逐应用旁路名单（≤100 条，仅 DIRECT/REJECT）；连续探测失败即断开并上报，不伪装已连接；收尾先断开、等平台确认再删条目，并做残留自检；不终止 TLS、不装证书、不改写或注入内容。
保证：只连用户自供端点、只由用户发起；无我方服务器；不采集上传流量与元数据、无遥测，日志仅本机；写入仅限本应用 profile；用途有变先重新申报。
```

字符数：**492 / 500**（含三处换行；不含文末空行）。

为什么中文更划算：中文字符的信息密度约为英文两倍，同一 500 定额里，英文版只能留骨架，
中文版把"逐应用名单 ≤100、收尾等平台确认、零遥测/日志仅本机"这些可核细节都装进去了 ——
第 2、3 问的"措施"在中文版里是**有数字、有顺序**的，不是形容词。

选择建议：页面是中文界面、或你更愿意用中文陈述，用这一版；但审核侧若是英文读者，机翻可能吃掉
`AlwaysOn=false`、`DIRECT/REJECT` 这类关键点，所以**英文全文仍要发到 Anastasia 的邮件线程**（§四）。

### 上一版紧凑版（已被 500 字符上限废掉，仅留档）

```
Nekovia is a VPN client for Windows. It ships no servers or nodes; the user supplies a subscription
and the app tunnels the device to the endpoints it names. The protocols involved (Shadowsocks, VMess/
VLESS, Trojan, Hysteria) are not implemented by Windows.

Business necessity
Windows' own client only speaks IKEv2/L2TP/SSTP/PPTP, not the protocols our users' servers run; the documented
extension point for a third-party protocol in a packaged app is IVpnPlugIn/VpnChannel, i.e. this capability.
Driver-based designs (WFP/TAP/WinTun) need administrator rights, driver signing and a non-Store channel;
an MSIX package cannot install a driver and we do not request runFullTrust. Local proxies cover only
applications that honour them and leave UDP and DNS outside the tunnel - the exact harm a VPN prevents.
Without the capability the product has no implementation.

Scope and access
The package declares internetClient, internetClientServer, privateNetworkClientServer and networkingVpnProvider;
no runFullTrust, no startup task. The UI uses only VpnManagementAgent verbs and only on profiles it created
(AlwaysOn=false). IVpnPlugIn runs in the vpnClient host; the UI never opens a VpnChannel. A session carrying
user traffic starts only on an explicit Connect in our app or in Windows' VPN UI, and ends on user disconnect,
profile deletion, sign-out or watchdog teardown; one session at a time. Capture is the device's own IP traffic
while the session is up, narrowed by the subscription's rules and a user-edited per-app list (max 100,
DIRECT/REJECT only). The engine's control interface binds to 127.0.0.1.

Safeguards
Session state is visible in Windows Settings and in a notification with a Disconnect action; the user can stop
it from any of those surfaces, delete the profile, choose nodes, edit the bypass list and replace DNS resolvers.
Repeated probe failures or unrequested platform redials make the app disconnect and report rather than show a
connected state it cannot verify; we do not claim a kill switch. Teardown waits for platform confirmation
before deleting the profile and runs a residual check, so no ghost routes or DNS policy are left behind.
No TLS interception, no certificates, no payload modification, no advertising. No telemetry; logs stay local.

Assurance
Used only for user-initiated tunnels to user-supplied endpoints. No infrastructure we operate, no monetization
or sharing of traffic or metadata, no automatic sessions, no use for analytics. Writes are limited to our own
profiles; data stays in the package's LocalState and is removed on uninstall. If our use changes materially we
will resubmit. Source: https://github.com/yunmoxinghe/Nekovia - Privacy policy:
https://github.com/yunmoxinghe/Nekovia/blob/main/Docs/PrivacyPolicy.md - Contact: yunmoxinghe@outlook.com
```

---

## 四、邮件回信 cover（走 Anastasia 那条线程时，正文之前先放这段）

```
Anastasia - thank you for the specific feedback. I rewrote the justification around the four points you
listed. The Partner Center explanation field accepts only 500 characters, so it now carries a four-line
summary; the full justification is below, in your order, so it can be reviewed without cross-referencing.

To be clear about the package: the capabilities declared are unchanged - internetClient, internetClientServer,
privateNetworkClientServer and networkingVpnProvider - and the app still requests no runFullTrust, installs
no driver and connects only on an explicit user action. Nothing about the product's behaviour changed in this
resubmission; what changed is the explanation.

Happy to answer any follow-up on the four sections.
```

---

## 五、逐条事实出处（你自己核对用，不进提交正文）

| 正文里的说法 | 仓内出处（现读） |
| --- | --- |
| 清单只有四条能力，无 `runFullTrust` / 无启动任务 | `Nekovia/Package.appxmanifest` 的 `<Capabilities>` 段（只有三条普通 + 一条 `rescap:networkingVpnProvider`；全文无 `runFullTrust`、无 `startupTask`） |
| 插件实现 `IVpnPlugIn`，`StartWithTrafficFilter` 的参数面 | `Nekovia/Vpn/ClashVpnPlugin.cs:633`（`Connect`）、`:1147-1158`（`StartWithTrafficFilter` 九参） |
| 默认不分应用分流时不装 traffic filter（`null` = 全部进隧道） | 同上 `:1107-1119`、`:1125`、`:1158` |
| `AlwaysOn = false` | `Nekovia/Backend/VpnProfileSetup.cs:265-266` |
| 建 profile 与连接是两个独立用户动作 | `Nekovia/Frontend/MainComponent.cs:919`（「建/重建 profile」按钮）、`Nekovia/Backend/VpnSession.cs:23-27` |
| 找不到 profile 时**不自动建**，只提示重建 | `Nekovia/Backend/VpnProfileSetup.cs:613` |
| 应用触发位缺省关 | `Nekovia/Vpn/LocalSettings.cs:996-997`（`DefaultProfileAppTriggers = false`） |
| 定时刷新只抓订阅、不拨号 | `Nekovia/Backend/BackgroundRefresh.cs`、`SubscriptionAutoUpdater.cs:21` |
| 单会话；新连接先收尾旧 channel | `ClashVpnPlugin.cs:733-761` |
| 失败在建连阶段中止（配置非法 / 数据面 API 缺席） | `ClashVpnPlugin.cs:676-702`、`:779-786` |
| 看门狗阈值：连续 2 轮失败、非本次发起的重拨 >1 | `Nekovia/Vpn/SessionWatchdogPolicy.cs:13-15` |
| 收尾顺序：先断开、等到非 Connected（连续两轮）再删 | `Nekovia/Vpn/GracefulTeardown.cs:42-51` |
| 收尾后只读残留自检 | 同上 `:49-50` |
| 曾经的「删 profile 时平台仍 CONN=1 ⇒ NRPT/幽灵路由 ⇒ 整机断网」 | 同上 `:16-26`（Docs/08 §10.10 的实机事故） |
| 应用分流名单 ≤100 条、去向只收 `DIRECT`/`REJECT`、非法行出声 | `Nekovia/Vpn/AppSplit.cs:105`、`:114`、`:163-168` |
| 内核 REST 只绑 `127.0.0.1` | `Docs/PrivacyPolicy.md` 第三节末（与 `MihomoController` 一致） |
| 零遥测、无开发者服务器、日志只在本机 | `Docs/PrivacyPolicy.md` 第一、二、三节 |
| 更新后自检会短暂拨一条 `Nekovia-Hostcheck`（只含 `203.0.113.0/24`，无用户流量） | `Nekovia/Backend/VpnProfileSetup.cs:2361-2425` |

---

## 六、三处「你可以决定删不删」的表述（我的建议都留在正文里）

1. **点名协议族（Shadowsocks / VMess / Trojan / Hysteria）** —— 建议**保留**。
   "为什么 Windows 自带客户端不够"这条论证全靠它；写虚了（"一些私有协议"）反而像在回避。
   全文没有任何"绕过/解锁/审查"字样，只按"用户自己的订阅与服务端"叙述。
2. **明说"不宣称 kill switch"** —— 建议**保留**。
   这一条是第 3 问（防用户伤害）里最容易加分的诚实项：隧道被拆除后设备回到正常联网，
   我们承诺的是"这个切换必须可见、必须被报告"，绝不装作还连着。
3. **更新后自检那句（`Nekovia-Hostcheck`）** —— 建议**保留**。
   `UpdateRecovery` 在包更新后确实会拨一条只含文档网段的探测条目（见 §五末行）。
   正文若不写它，就不能说"任何情况下都不会自动拨号"；写了它，第 2 问的"何时使用"才是完整答案，
   而且这条自检不承载用户流量、拨完即删，是加分不是减分。

---

## 七、贴之前的三件事

1. **这个框就是 500 字符上限**（实测，见 §三）。只贴 §三 的摘要版（英文 490 或中文 492）；§二 完整版进回信邮件与认证备注，
   不要再往框里粘长文 —— 会被截在任意半个句子上，比没有更糟。
2. **框里放摘要、邮件里放全文**：`Submission options → Restricted capabilities` 贴 §三 的 490 字符版；
   回给 Anastasia 的邮件用 §四 的 cover + §二 的正文。她的信要求"通过合作伙伴中心提供"，但 500 字符
   装不下四问的细节，邮件正是补细节的地方，两者不冲突。
3. **配套的测试备注**（Notes for certification）仍然要写清楚"没有订阅时怎么验界面、有订阅时怎么验拨号"。
   理由写得再完整，如果审核员无法实际拨号，仍可能以"无法验证"另起一条拒绝 —— 这一条不在本次回信的
   四问里，但它是同一轮认证的另一道门（Docs/41 §五）。是否给一个短期测试订阅，仍是你定。

---

## 八、本篇的可核性

- 回信四问原文由用户在 2026-11-20 转来（英文，逐条列点）。
- 正文里所有关于本应用的事实，均按 §五 的文件行号**现读于本仓**（2026-11-20）；
  关于 Windows 协议栈与 MSIX 不能装驱动的两句，是平台通识表述，未逐字引官方页。
- **没有任何一句来自微软的口头承诺**；批不批仍在审核侧，本篇只保证"答满四问、每句可核"。
