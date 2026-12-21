# 99 · networkingVpnProvider 复审补充二 —— 新增防护 + 路由验证 + CLI 鉴权 + 控制器锁定（1.0.170）

> 触发：2026-12-21 最新打回（用户转来）。原文五条：
> ① 确认 Nekovia、ClashUWP、发行商和商店 ID 之间的关系；
> ② 工作中的测试订阅和审核说明，涵盖配置文件创建、连接、**路由**、断开连接和配置文件移除；
> ③ 对伴随 CLI 的执行上下文、权限、**身份验证**和**远程访问**的明确说明；
> ④ 防止导入配置无意中暴露 **REST 控制器或敏感订阅凭据**的防护措施；
> ⑤ 未提供新信息或扩展信息的提交很可能得出相同的结果。
>
> 对应产品 `9NV6BMCQ21G1` / 包身份 `8B8CC4F4.ClashUWP` / 发行商 云漠星（`CN=A19C62A9-1AA6-44AB-9F57-2DE6C380D9C9`）。
> 前两轮成稿：[Docs/95](95-networkingVpnProvider-扩展业务理由-认证四问逐条.md)（四问全文 + 500 字符版）、
> [Docs/98](98-产品命名一致性-网站隐私政策-有效测试配置-CLI权限-复审补充.md)（身份 / 测试配置 / CLI 权限）。
> 本篇是**这一轮**的可粘贴材料，并列出本轮代码/文档改动。

---

## 一、这次和上一轮（Docs/98）的差异判断

| 条目 | 上一轮（Docs/98 记录） | 这一轮 | 判断 |
|---|---|---|---|
| 身份/命名 | 点名"网站/隐私政策仍标 ClashUWP 而非 Nekovia" | 只说"确认关系" | ✅ 上一轮改名已生效，这轮只需重申关系 |
| 测试配置 | 创建/连接/断开/移除 | **多了"路由"** | ⚠️ 新增：要能观察到流量进隧道 |
| CLI | "不需要提升权限、不超包能力范围" | **执行上下文、权限、身份验证、远程访问** | ⚠️ 从"权限"扩到"鉴权 + 远程访问" |
| REST/凭据 | 无 | **防止导入配置暴露 REST 控制器/订阅凭据** | 🔴 全新；代码已修（见 §二） |
| 结尾 | 无 | "无新信息必同样结果" | 重提必须带新增/扩展信息（§二、§四） |

---

## 二、本次新增 / 扩展的信息（重提的门槛）

**这一节就是"new or expanded information"。重提时务必让审核看到下面四件变化：**

| # | 变化 | 位置（现读） | 性质 |
|---|---|---|---|
| 1 | **REST 控制器强制锁定**：导入的订阅无论写什么，最终内核配置强制 `external-controller: "127.0.0.1:9090"`、`allow-lan: false` | `Nekovia/Vpn/ConfigAuthority.cs:221-233`（由 `KernelConfig.cs:134 ApplyTopRows` 落地，逐格覆盖订阅值） | 代码 · 新防护 |
| 2 | **AppService 调用方校验**：主应用只接受 `Nekovia.Cli_*` 或主应用自身 PFN 的命令，其他本地包一律 `forbidden` 并记日志 | `Nekovia/App.cs:448-458`（连接时判定）+ `:468-477`（请求时拒绝） | 代码 · 新鉴权 |
| 3 | **隐私政策中英文同步**：删掉"若订阅改写则以订阅为准"，改为"强制绑定，任何第三方订阅无法改写" | `Docs/PrivacyPolicy.md:41`（中）/ `:107`（英） | 文档 · 与代码一致 |
| 4 | **审核说明补"路由"验证步骤**：`ipconfig /all`、`route print`、`nslookup`（198.18.0.0/16 fake-IP）三条可观察证据 | 本文件 §三 B（步骤 C） | 材料 · 新内容 |
| 5 | 仓库已改名 `Nekovia`（`github.com/yunmoxinghe/Nekovia`），`ClashUWP` 仅保留为商店预留包身份 | GitHub 线上 | 事实 |

> 上一轮的"只诊断不一致、不删订阅键"（Docs/74 §五 / `ConfigAuthority.cs:40` 旧注释）**已被本批第 1 条取代**——
> 那次是"改的是订阅作者的话，不在这条债里"；审核第 4 条明确要求防护，所以这次**改**。

---

## 三、可直接粘贴的英文材料

### A. 身份关系（一句版，放 Notes 开头）

```
Nekovia is the product name. ClashUWP is the former product name, retained only as the Store-reserved package identity 8B8CC4F4.ClashUWP (PFN 8B8CC4F4.ClashUWP_4tjvwvefxrz66). Store ID 9NV6BMCQ21G1, that package identity and the publisher 云漠星 (CN=A19C62A9-1AA6-44AB-9F57-2DE6C380D9C9) all refer to this one product and this one publisher.
```

### B. Notes for certification（整段可粘：测试订阅 + 创建/连接/路由/断开/移除 + CLI + 防护）

```
Product identity. Nekovia is the product name. ClashUWP is the former product name, retained only as the Store-reserved package identity 8B8CC4F4.ClashUWP (PFN 8B8CC4F4.ClashUWP_4tjvwvefxrz66). Store ID 9NV6BMCQ21G1, that package identity and the publisher 云漠星 (CN=A19C62A9-1AA6-44AB-9F57-2DE6C380D9C9) all refer to this one product and this one publisher.

Test subscription (public, no login, no real account, no node credentials):
https://raw.githubusercontent.com/yunmoxinghe/Nekovia/main/Docs/test-subscription.yaml
It is a self-contained YAML with one placeholder outbound and the rule MATCH,DIRECT. No traffic goes to a third-party proxy server, but the Windows VPN session, interface, routes, DNS handling and profile lifecycle are the real ones.

A. Profile creation
1. Open Nekovia -> Subscriptions -> paste the URL above -> Fetch.
2. Select the subscription -> press "Create / Rebuild profile".
Expected: a VPN entry appears in Windows Settings > Network & internet > VPN; the app shows the profile as ready. AlwaysOn is false and the app registers no startup task.

B. Connect
3. Press "Connect VPN" and accept the Windows VPN prompt.
Expected: Windows and the app both show the session as connected.

C. Routing (verify traffic is captured by the tunnel)
4. While connected, in a terminal:
   - ipconfig /all shows a Nekovia VPN adapter with its own IPv4 address and DNS servers 223.5.5.5 and 119.29.29.29.
   - route print shows the default route 0.0.0.0/0 pointing to that VPN interface.
   - nslookup example.com returns an address in 198.18.0.0/16: this is the kernel's fake-IP answer delivered through the tunnel (port 53 is hijacked by the configuration), which proves DNS traffic enters the tunnel and is processed by the kernel.
   - A normal HTTPS request (e.g. https://www.example.com) succeeds; MATCH,DIRECT makes the kernel send it out directly with no proxy server involved.
These observations show that the device's traffic is routed through the VPN session and the imported configuration's rules are applied.

D. Disconnect
5. Disconnect from the app's Disconnect button, from the Disconnect action on the status notification, or from Windows Settings > VPN.
Expected: all three paths disconnect; the VPN interface and routes disappear; the app and Windows show the same state, with no stale "connected" indication.

E. Profile removal
6. Delete the subscription or the profile in the app.
Expected: the VPN profile is removed from Windows Settings. Teardown first disconnects, waits until the platform reports not connected (two consecutive readings), then deletes the profile and runs a read-only residual check; no orphan routes or DNS rules remain.

F. Without a subscription
7. Without importing anything the app opens, navigates and shows diagnostics. The diagnostic line "REST API unreachable (127.0.0.1:9090)" while disconnected is expected because the kernel is not running.

Companion CLI (Nekovia.Cli)
- Execution context: a separate, optional MSIX console tool (nekovia-cli.exe). It is not part of the submitted main package and the main app does not depend on it. It runs as the signed-in user at mediumIL (Windows.FullTrustApplication), without elevation; there is no requireAdministrator entry and no self-elevation code.
- Permissions: its own manifest declares only runFullTrust. It declares no networkingVpnProvider, no internetClient, no broadFileSystemAccess, no packagesManagement, no appDiagnostics and no startup task. It contains no VpnChannel, VpnManagementAgent or IVpnPlugIn calls; it sends a one-line text command to the main app over the in-app AppService "Nekovia.Debug", and the main app executes it within its own declared capabilities and code gates.
- Authentication: there is no network service and therefore no network authentication. The channel is a local Windows in-app AppService. The main app accepts commands only when the caller's CallerPackageFamilyName is the Nekovia.Cli package (or the app itself); any other local package is rejected with "forbidden: caller not allowed" and logged. No token or password is stored for this channel.
- Remote access: none. The CLI listens on no TCP/UDP port, exposes no HTTP/REST endpoint, and cannot be reached from another device or the network. Its only network activity is outbound connectivity probing when the user runs a probe/doctor command.

Safeguards for imported configuration and credentials
- The REST controller binding is forced, not taken from the subscription: after the imported YAML is processed, the app pins external-controller to 127.0.0.1:9090 and allow-lan to false, overriding any value in the imported file. A subscription that writes 0.0.0.0:9090 or allow-lan: true is rewritten before the kernel starts.
- The controller is reachable only from the same device over loopback; AppContainer loopback isolation blocks other processes outside the package. The app exposes no network-facing service.
- Subscription URL/token and node credentials remain in the package's private LocalState folder. Nothing is uploaded to the developer (no telemetry, analytics, ads or crash SDK). Error text returned to the user drops URL details (only the exception type is reported) and summary views show only the host. The product declaration disables OneDrive automatic backup of app data; uninstall removes LocalState.
- The app does not terminate TLS, install certificates, or decrypt/modify payloads.
```

### C. CLI 单独块（若 Notes 字段有长度限制，把上面 CLI 段挪到这里 / 或作为补充说明）

```
Nekovia.Cli is a separate, optional MSIX console tool; the submitted main package does not contain it.
- Execution context: runs as the signed-in user at mediumIL (Windows.FullTrustApplication), no elevation, no requireAdministrator, no self-elevation code.
- Permissions: declares only runFullTrust; no networkingVpnProvider, no internetClient, no broadFileSystemAccess, no packagesManagement, no appDiagnostics, no startup task. No VPN API calls of any kind.
- Authentication: local in-app AppService only; the main app checks CallerPackageFamilyName and accepts only the Nekovia.Cli package (or itself); others get "forbidden: caller not allowed" and are logged. No stored token/password.
- Remote access: none — no TCP/UDP listener, no HTTP/REST endpoint, local-only. Only outbound probe when the user runs probe/doctor.
```

### D. 防护措施单独块（对应审核第 4 条）

```
Imported configuration cannot expose the REST controller:
- After the imported subscription YAML is processed, the app forcibly pins external-controller to 127.0.0.1:9090 and allow-lan to false; any value written by the subscription (e.g. 0.0.0.0:9090 or allow-lan: true) is overwritten before the kernel starts (ConfigAuthority rows in KernelConfig.Transform; ApplyTopRows writer).
- The controller binds loopback only; AppContainer loopback isolation blocks other processes.
Subscription credentials:
- Subscription URL/token and node credentials stay in the package-private LocalState folder; nothing is uploaded (no telemetry/analytics/ads/crash SDK). Error messages to the user report only the exception type; summary views show only the host. OneDrive automatic backup of app data is disabled in product declarations; uninstall removes LocalState. Logs are local, rolling and never uploaded.
```

---

## 四、受限功能理由框（500 字符上限，495 字符，含新增信息）

> 直接粘 `Submission options -> Restricted capabilities` 的说明框。已用字符数核对：**495 / 500**（含 3 处换行，不含文末换行）。
> 四行对应四问；`NEW:` 后面是这一轮必须让审核看到的**新增信息**。

```
Need: Windows lacks SS/VMess/Trojan; packaged app needs IVpnPlugIn; proxies miss UDP/DNS; drivers need admin
Scope: 4 caps, no runFullTrust; own profiles, AlwaysOn=false; plugin host opens channel; user Connect only
Safety: stoppable in Settings/notification; per-app bypass; fail=disconnect+report; teardown verified; NEW: controller forced 127.0.0.1:9090, allow-lan=false; CLI local-only, no listener, Nekovia.Cli only
Pledge: user endpoints only; no servers/ads/telemetry; writes own profiles
```

> 完整版（四问全文）仍用 Docs/95 §二；本框只放摘要，别往框里粘长文（Docs/95 §三 实测 500 字符截断）。

---

## 五、事实出处（现读，file:line）

| 材料里的说法 | 出处 |
|---|---|
| 强制 `external-controller: "127.0.0.1:9090"`、`allow-lan: false` | `Nekovia/Vpn/ConfigAuthority.cs:221-233` |
| 顶层行写手实际落地（存在则整行替换，不存在则插入） | `Nekovia/Vpn/KernelConfig.cs:134`（调用 `ApplyTopRows`）、`:513-554`（写手） |
| 主应用只接受 CLI/自身 PFN 的 AppService 请求 | `Nekovia/App.cs:448-458`、`:468-477` |
| CLI 只声明 `runFullTrust`、无网络能力/无启动任务 | `Nekovia.Cli/Package.appxmanifest` 的 `<Capabilities>` |
| CLI 连接主应用走 in-app AppService `Nekovia.Debug` | `Nekovia/Package.appxmanifest:213-215`；`Nekovia.Cli/AppServiceChannel.cs:122-125` |
| CLI 无网络监听；只有出站 Probe | `Nekovia.Cli/Probe.cs`（TCP/HTTP 连通用）；`Nekovia.Cli/*.cs` 无 `TcpListener`/`HttpListener`/`WebSocket` |
| 测试订阅是 `MATCH,DIRECT` 自包含夹具 | `Docs/test-subscription.yaml:10,32-33` |
| VPN 接口 DNS `223.5.5.5` / `119.29.29.29`、路由 `0.0.0.0/0` | `Nekovia/Vpn/VpnPluginConfig.cs:144,147` |
| fake-IP 池 `198.18.0.1/16`、DNS 劫持 `[any:53]` | `Nekovia/Vpn/KernelConfig.cs:53,61`；`Nekovia/Vpn/KernelConfig.cs` 的 `dns-hijack` 权威行 |
| 异常文案只回类型、UI 摘要只显示 host | `Nekovia/Backend/SubscriptionManager.cs:145-148`、`:1069-1072` |
| 隐私政策中英文已同步为"强制绑定" | `Docs/PrivacyPolicy.md:41`、`:107` |
| 身份四项（产品名/包身份/商店ID/发行商） | `Docs/98` §一；`Nekovia/Package.StoreAssociation.xml` |

---

## 六、贴之前 checklist

1. **重提必须带"new or expanded information"** —— §四 的 495 字符版含 `NEW:` 句，§三 B 的 Notes 是更新版；两处都换掉旧版。
2. **代码要先提交并推送**：`ConfigAuthority.cs`、`App.cs`、`PrivacyPolicy.md` 的改动目前只在本地；审核看线上仓库与上传的包。
3. **新包必须包含本次加固**（`ConfigAuthority` / `App` 改动），版本高于商店已发布版本。
4. 确认 GitHub 线上仓库名已是 `Nekovia`，`Docs/test-subscription.yaml`、`Docs/PrivacyPolicy.md` 的 raw/blob 链接可达。
5. 核对 500 字符框的页面计数器；不要粘长文。
