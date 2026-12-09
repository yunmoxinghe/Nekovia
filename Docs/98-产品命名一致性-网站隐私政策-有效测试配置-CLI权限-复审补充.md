# 98 · 产品命名一致性、网站/隐私政策、有效测试配置与 CLI 权限（networkingVpnProvider 复审补充）

> 触发：2026-12 的 networkingVpnProvider 受限功能申请被拒。审核原文（用户转来）：
>
> 「确认 Nekovia、ClashUWP、商店 ID 9NV6BMCQ21G1 和发行商云漠星都指向同一个产品和发行商。
> 提供的网站和隐私政策中将应用标注为 ClashUWP，而非 Nekovia。审核说明及涵盖配置文件创建、连接、
> 断开和移除配置文件的有效测试配置。确认配套命令行工具不需要提升权限，也不会超出应用声明的包功能范围。」
>
> 本篇逐条回应这四点。所有值都在本仓**现读**得到出处；不写"应会""应该是"。

---

## 一、一致性：Nekovia、ClashUWP、9NV6BMCQ21G1、云漠星

**结论：四个名字指向同一个产品、同一个发行商。** 其中 `ClashUWP` 是**旧产品名**，
现在只作为 Microsoft Store 分配给本产品的**包身份**保留，不是第二个产品。

| 名称 / 标识 | 当前值 | 性质 | 仓内出处（现读） |
| --- | --- | --- | --- |
| 产品名（商店一览 / 网站 / 隐私政策） | **Nekovia** | 用户看到的产品名 | `README.md` 标题；`Docs/PrivacyPolicy.md` 标题与正文 |
| 历史产品名 | `ClashUWP` | 2026-12-09 前使用；现仅见于历史文档与包身份 | 本仓 `Docs/01–97` 的历史记录；`Docs/41` 卷首订正 |
| Microsoft Store ID | `9NV6BMCQ21G1` | 12 字符产品 ID | `Nekovia/Package.StoreAssociation.xml` 的 `LandingUrl="…?appId=9NV6BMCQ21G1"`；`Docs/41 §一` |
| 预留包身份（`Identity/@Name`） | `8B8CC4F4.ClashUWP` | **商店预留，不可改** | `Nekovia/Package.StoreAssociation.xml`：`<MainPackageIdentityName>8B8CC4F4.ClashUWP</MainPackageIdentityName>`、`<ReservedName>ClashUWP</ReservedName>`；`Nekovia/Package.appxmanifest` 的 `Identity/@Name` |
| 包族名（商店签名包） | `8B8CC4F4.ClashUWP_4tjvwvefxrz66` | 由 `Name + Publisher` 决定 | 同上；`Publisher` 为下列商店身份时即此 PFN |
| 包发布者（商店签名包） | `CN=A19C62A9-1AA6-44AB-9F57-2DE6C380D9C9` | 商店关联的 Publisher | `Nekovia/Package.StoreAssociation.xml` 的 `<Publisher>` |
| 发布者显示名 | **云漠星** | 商店里的发行商名 | `Package.StoreAssociation.xml` 的 `<PublisherDisplayName>`；`Nekovia/Package.appxmanifest` 的 `Properties/PublisherDisplayName` |
| 包内用户可见名称 | 猫猫隧隧 | 清单 `DisplayName`（中文 UI 名） | `Nekovia/Package.appxmanifest` 的 `Properties/DisplayName`、`Application/VisualElements/@DisplayName` |

> 同一份 `Package.StoreAssociation.xml` 的 `<ReservedNames>` 里同时列着
> `ClashUWP`、`Nekovia`、`猫猫隧隧`（第 365–369 行），`<MainPackageIdentityName>` 是
> `8B8CC4F4.ClashUWP`（第 364 行），`LandingUrl` 的 `appId` 是 `9NV6BMCQ21G1`（第 376 行）。
> 即：三个显示名同属一个商店账户/产品线，提交包用的包身份是 ClashUWP 那一格。

### 1.1 为什么包身份不跟着改名

`8B8CC4F4.ClashUWP` 是 Partner Center 在创建产品 `9NV6BMCQ21G1` 时预留的**包身份**，
不是产品名的副本。把它改成 `8B8CC4F4.Nekovia` 会发生两件事（都有本仓一手记录）：

1. 上传时按「无效的包族名」退回 —— 期望值就是预留身份，原文与时间线在 `Docs/90 §一`；
2. PFN、`LocalState` 目录、注册表里的 `PackageId` 全部换家族，老用户数据不继承。

因此本批的改名边界是：**产品名、网站、隐私政策、商店一览、代码命名空间与可执行文件名 → Nekovia；
包身份、PFN、LocalState 路径 → 保持 `ClashUWP`**。清单里已用注释写明这一点
（`Nekovia/Package.appxmanifest` 的 `Identity` 前注释）。

> 给审核侧的一句话版本（可直接粘）：
>
> `Nekovia` is the product name. `ClashUWP` is the former product name and is retained only as the
> Store-reserved package identity `8B8CC4F4.ClashUWP` (PFN `8B8CC4F4.ClashUWP_4tjvwvefxrz66`).
> Store ID `9NV6BMCQ21G1`, the package identity above, and the publisher `云漠星`
> (`CN=A19C62A9-1AA6-44AB-9F57-2DE6C380D9C9`) all refer to this one product.

---

## 二、网站与隐私政策已经统一写 Nekovia

| 位置 | 当前状态 | 证据 |
| --- | --- | --- |
| 网站（公开源码仓库首页） | 仓库已改名 `Nekovia`，首页标题与正文写 Nekovia | `https://github.com/yunmoxinghe/Nekovia`（旧 `/ClashUWP` 由 GitHub 重定向到新地址；`README.md` 标题 `# Nekovia`） |
| 隐私政策 | 标题、适用版本、正文、联系方式全部写 Nekovia | `Docs/PrivacyPolicy.md`（中英双语同页） |
| 商店提交里的隐私政策 URL | 指向上面这份 | `https://github.com/yunmoxinghe/Nekovia/blob/main/Docs/PrivacyPolicy.md` |
| 开发者网站 | 同一个公开仓库 | `https://github.com/yunmoxinghe/Nekovia` |
| 支持联系方式 | `yunmoxinghe@outlook.com` | 隐私政策第八节；商店支持信息 |

隐私政策里唯一还出现 `ClashUWP` 的地方是**沙盒路径**：

```
%LOCALAPPDATA%\Packages\8B8CC4F4.ClashUWP_4tjvwvefxrz66\LocalState
```

那是包族名（包身份派生），不是产品标注。文档里已就地注明"这是 Store 分配的包身份，
不是产品名；产品名是 Nekovia"，中英文各一处。

---

## 三、覆盖"创建 / 连接 / 断开 / 移除"的有效测试配置

### 3.1 测试订阅（自包含，不需要任何外部服务器或测试凭据）

文件：[`Docs/test-subscription.yaml`](test-subscription.yaml)

审核用 URL（公开、无需登录）：

```
https://raw.githubusercontent.com/yunmoxinghe/Nekovia/main/Docs/test-subscription.yaml
```

它不是真实机场订阅，也不含任何账号或节点：

- `proxies` 里只有一条 `TEST-PLACEHOLDER`（`127.0.0.1:9`）。它的唯一作用是满足应用
  "配置里至少有一条出站"的结构判据（`Nekovia/Vpn/KernelConfig.cs` 的 `ReasonIfNoOutbound`）；
- `rules` 只有 `MATCH,DIRECT`，所有流量走内核内置的 `DIRECT` 出站，**不经过任何代理服务器**；
- 隧道仍是 Windows VPN 平台真实建立的会话，所以连接、断开、系统 VPN 条目与通知都是真的。

### 3.2 四条路径的实际操作与预期

| # | 操作 | 预期（审核可观察） |
| --- | --- | --- |
| 1 | 打开 Nekovia → 订阅页 → 粘贴上面的 URL → 拉取 | 订阅出现；节点列表有一条 `TEST-PLACEHOLDER`（它不会被使用） |
| 2 | 对该订阅点「建/重建 profile」 | Windows 设置 → 网络和 Internet → VPN 里出现本应用创建的条目；应用内显示 profile 已就绪 |
| 3 | 点「连接 VPN」，在系统 VPN 确认框同意 | 通知区出现 VPN 盾标；应用显示已连接；可正常打开网页（流量走 DIRECT，不经过第三方） |
| 4 | 断开：应用内「断开」、状态通知上的「断开连接」、或 Windows 设置里断开 | 三者任一都能断开；盾标消失；应用与系统状态一致，不残留"假已连接" |
| 5 | 删除：删除该订阅或删除 profile | 系统 VPN 条目被移除；断开后再删（先等平台确认非 Connected，再删，并做只读残留自检，见 `Nekovia/Vpn/GracefulTeardown.cs`）；不留下孤儿 NRPT / 路由 |

补充（无网络也能验的部分）：不导入任何订阅时，应用能正常打开、切页、显示诊断状态；
未连接时诊断页显示 `✗ REST API 不可达 (127.0.0.1:9090)` 是预期的（内核未运行）。

### 3.3 边界

- 这份 YAML 只是审核夹具，**不随应用分发**，也不代表产品内置任何节点或服务器。
- 若审核环境无法访问 `raw.githubusercontent.com`，可在反馈里说明，我们提供同一份文件的其它静态托管地址；
  不需要、也不会提供用户的真实付费订阅（`Docs/41 §五` 记过这条边界）。

---

## 四、配套命令行工具：不需要提升权限，也不超出已声明包能力

### 4.1 它是什么

`Nekovia.Cli` 是**独立的、可选的**桌面伴侣包（`Nekovia.Cli/Package.appxmanifest`），
不在主包 payload 里，也不参与主 UWP 包的部署（`Nekovia.slnx` 注释："遥控 CLI：纯桌面客户端，不参与 UWP 部署"）。
主包（`8B8CC4F4.ClashUWP`）不包含 `nekovia-cli.exe`。

### 4.2 权限面（逐格现读）

| 问题 | 事实 | 出处 |
| --- | --- | --- |
| 是否需要提升权限 / UAC？ | **不需要**。桌面桥 full-trust，进程以当前用户的标准令牌（mediumIL）运行；清单与工程里没有 `requireAdministrator`，也没有任何自提权/`runas` 代码 | `Nekovia.Cli/Package.appxmanifest`：`EntryPoint="Windows.FullTrustApplication"`；`Nekovia.Cli/Nekovia.Cli.csproj` |
| 它声明了什么能力？ | 只有 `runFullTrust`（桌面桥控制台应用所需）；没有 `networkingVpnProvider`、`broadFileSystemAccess`、`packagesManagement`、`appDiagnostics`，没有启动任务 | `Nekovia.Cli/Package.appxmanifest` 的 `<Capabilities>` |
| 它会建立/修改 VPN 吗？ | **不会**。CLI 源码里没有 `VpnChannel` / `VpnManagementAgent` / `IVpnPlugIn` 调用；它只通过 in-app AppService（`Nekovia.Debug`）把一行文本命令发给主应用，由主应用在自己的能力集内执行 | `Nekovia.Cli/AppServiceChannel.cs`；`Nekovia.Cli/*.cs` 全文无 VPN API |
| 它默认安全吗？ | 读命令（`status` / `profiles` / `logs` 等）直接可用；碰隧道或改状态的命令分级，`connect` / `recreate` 不在命令行显式带 `--force` 会被本地拦下（退出码 7）；`disconnect` 刻意不拦，作为断网逃生口 | `Nekovia.Cli/CommandCatalog.cs`（`Danger.Read/State/Tunnel`、`NeedsForce`） |
| 不装它会影响主应用吗？ | 不影响。它是可选的排障/自动化工具，主应用的全部用户功能不依赖它 | `Nekovia.slnx`；主包工程无 CLI 引用 |

### 4.3 与"应用声明的包功能范围"的关系

主包声明的能力只有四项：`internetClient`、`internetClientServer`、`privateNetworkClientServer`、
`networkingVpnProvider`（`Nekovia/Package.appxmanifest` 的 `<Capabilities>`，全文无 `runFullTrust`、无启动任务）。
CLI 不共享主包的这些能力，也不直接调用它们：它只发文本命令，实际动作发生在主应用进程里，
受主应用自身清单与代码闸门约束。CLI 自己的清单只声明 `runFullTrust` 一项，
没有声明、也没有使用任何清单之外的能力。

> 给审核侧的一句话版本（可直接粘）：
>
> The companion CLI is a separate, optional MSIX (`Nekovia.Cli`). It runs as the signed-in user
> (mediumIL full-trust desktop bridge), does not request elevation or `requireAdministrator`, and
> declares only `runFullTrust` in its own manifest — no `networkingVpnProvider`, no
> `broadFileSystemAccess`, no `packagesManagement`, no `appDiagnostics`, no startup task. It never
> opens a VPN channel or calls the VPN management APIs; it only sends text commands to the main
> app's in-app AppService, and the main app enforces its own declared capabilities. The submitted
> main package does not contain the CLI.

---

## 五、可复核性

- 一致性与包身份：`Nekovia/Package.StoreAssociation.xml`（`Publisher`、`PublisherDisplayName`、
  `MainPackageIdentityName`、`ReservedName`、`LandingUrl`）、`Nekovia/Package.appxmanifest`（`Identity`、
  `Properties`、`Capabilities`）、本机 `Get-AppxPackage` 现读（`Name=8B8CC4F4.ClashUWP`、
  `Version=1.0.166.0`）。
- 网站/隐私政策：`README.md`、`Docs/PrivacyPolicy.md`；公开仓库
  `https://github.com/yunmoxinghe/Nekovia`（旧地址重定向）。
- 测试配置：`Docs/test-subscription.yaml`；出站判据 `Nekovia/Vpn/KernelConfig.cs` 的
  `ReasonIfNoOutbound`；收尾顺序 `Nekovia/Vpn/GracefulTeardown.cs`。
- CLI：`Nekovia.Cli/Package.appxmanifest`、`Nekovia.Cli/AppServiceChannel.cs`、
  `Nekovia.Cli/CommandCatalog.cs`、`Nekovia.slnx`。

---

## 六、历史文档的命名口径（不是这次改名的一部分）

`Docs/01–97` 是**当时的实测/调查记录**。文中的 `ClashUWP` 指当时的产品名，
不能机械替换成 Nekovia，否则会把"当时发生的事实"改写成没发生过的事。
本次只做两类处理：

1. **当前仍在生效的代码路径 / 运行手册**（Docs/41、95、96、97 等）换成 `Nekovia/...`；
2. 历史实测、旧包产物、当时代码名保留 `ClashUWP`，并在文首或就地注明"当时名称"。

产品名与包身份的分工以本篇第一节为准。
