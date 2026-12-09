# 96 · 国内分流修复操作手册：先修物理出口判定，再按证据拆 DNS

状态：**操作手册，尚未按本文修改代码或配置**。日期：2026-11-22。

适用形态：UWP VPN Plugin + `VirtualTun` + gVisor + 进程内 mihomo；保留 fake-ip、NRPT、规则引擎和现有数据桥。

前序文档：Docs/23（DNS 配置与生效路径）、Docs/32（早期国内站点故障矩阵）、Docs/33（旧结论订正）、Docs/62（换网重绑）、Docs/74（DNS 权威键表）。本文取代“必须新增 `direct-nameserver`”和“应把 `223.5.5.5` 排除出 VPN”这两种过度结论，不删除旧文。

> ★【2026-12-09 命名订正】产品名已由 ClashUWP 改为 **Nekovia**；本文的**当前代码路径**已换成
> `Nekovia/...`。文中的 `ClashUWP` 只出现在两类地方：① Partner Center 预留包身份
> `8B8CC4F4.ClashUWP`（不可改，见 `Nekovia/Package.StoreAssociation.xml`）；② 2026-11 之前的
> 实测/产物记录（当时名称，保留以对照）。新旧装机的 VPN 接口名分别是 `ClashUWP` 与 `Nekovia`，检测时两个都认。

---

## 一、最终执行口径

### 1.1 已确认的事实

1. `VirtualTun + gVisor` 数据面正在搬运包，现有证据不支持更换桥接层。
2. `Find-NetRoute` 显示目的地址走 `ClashUWP`，**不能单独证明 socket 实际回环**。本轮实测 `IP_UNICAST_IF=WLAN` 能压过 `223.5.5.5/32` 的 VPN 路由：
   - 未绑定接口查询 `223.5.5.5`：得到 fake-ip；
   - 绑定 WLAN 后查询同一地址：得到真实 DoH 地址。
3. mihomo 的 DNS/DoH、DIRECT 和代理出站会读取 `dialer.DefaultInterface`。因此“是否绑错物理网卡”比“路由表里有没有更具体路由”更关键。
4. 当前 Go 侧 `detectDefaultInterface()` 是“枚举 UP 接口、排除虚拟接口、取第一个有 IPv4 的接口”，不是实际默认出口判定。多网卡、有线与 Wi-Fi 并存、第三方 VPN 残留时可能选错。
5. **mihomo v1.19.32 未配置 `direct-nameserver` 时，DIRECT 使用主 Resolver**，继续遵循 `nameserver-policy / nameserver / fallback`；不会自动回退到 NRPT 下的系统 DNS，也不会直接使用 fake-ip DNS 服务。
6. `direct-nameserver` 是可选隔离手段，不是官方要求必填项，也不是当前已证实的主修复。
7. 当前实测并非所有国内站点都失败：`baidu/ifeng/xinhuanet` 等可用；`163` 主要暴露 IPv6 fake-ip 路径问题；`sohu/people` 用真实 IP 走物理 WLAN 也超时，不能归为本项目分流故障。

### 1.2 执行优先级

按单变量顺序实施，**每一步验收通过后才决定是否需要下一步**：

| 阶段 | 动作 | 定位 |
| --- | --- | --- |
| A | 在 `VpnChannel.Start` 前确定真实物理默认出口，并复用现有重绑链 | 首选代码修复，证据最充分 |
| B | 检查并必要时分离 bootstrap DNS 与应用/NRPT DNS | 防御性 DNS 加固，按 A/B 结果落地 |
| C | 仅在 DIRECT 解析仍有独立异常时配置 `direct-nameserver` | 可选修复，不默认强写 |
| D | 对非应用 DNS 的固定控制面端点补 exclusion route | 可选防御纵深，不是主修复 |
| E | 单独处理 IPv6 fake-ip 与物理 v6 出口 | 独立问题，不与国内 IPv4 分流混改 |

**明确不做：**不新增 DNS 转发桥；不换 wintun；不把 mihomo 移到特权外部进程；不把 `223.5.5.5`、`119.29.29.29` 从当前应用 DNS 的 VPN include 中排除；不批量把国内域名改为 real-ip。

---

## 二、涉及文件与现有职责

| 文件 | 现有职责 | 本文要求的改法 |
| --- | --- | --- |
| `Nekovia/Vpn/ClashVpnPlugin.cs` | 建路由、启动 `VpnChannel`、启动/复用桥、网络变化重绑、NRPT 生效 DNS | 在 `VpnChannel.Start` 前捕获真实默认出口；把结果交给桥；保留 `NetworkFollow` 与复用重绑 |
| `Nekovia/Vpn/MihomoBridge.cs` | C# ↔ Go ABI | 如需新增参数，只扩展 ABI，不复制一套网卡探测算法 |
| `Nekovia/Vpn/AdapterHealth.cs` | 判断当前绑定接口是否仍健康 | 保留；健康判断不等于默认出口选择 |
| `Tools/mihomo-bridge/bridge/core.go` | `detectDefaultInterface()`、`rebindInterface()`、`DefaultInterface.Store()` | 优先消费 C# 明确传入的出口；旧探测只作缺省兜底并出声 |
| `Nekovia/Vpn/ConfigAuthority.cs` | 决定哪些 DNS 键归应用、订阅或用户 | 不把 `direct-nameserver` 擅自提升为应用权威键 |
| `Nekovia/Vpn/KernelConfig.cs` | 生成最小 DNS 块及最终 YAML | 保持 fake-ip；修改 bootstrap 时只走单一路径并留账 |
| `Nekovia/Vpn/DnsConfig.cs` | `dns-config.txt` 白名单、校验、模板 | 已支持 `default-nameserver`、`direct-nameserver`；当前未支持 `direct-nameserver-follow-policy` |
| `Nekovia/Vpn/RouteInclusion.cs` | include/exclude 四桶 | 仅 D 阶段确有必要时扩展，不作为 A/B/C 的前置改动 |

**不要另起一份“网络是否变化”的监听。**现有 `NetworkFollow → rebindInterface()` 已覆盖常驻桥复用与换网场景；要修的是它拿到的出口依据，而不是再建第二条重绑链。

---

## 三、施工前基线与备份

### 3.1 记录现场

以下命令均为只读。包族如有变化，按实际目录替换。

```powershell
$state = Join-Path $env:LOCALAPPDATA ('Packages\' + (Get-AppxPackage 8B8CC4F4.ClashUWP).PackageFamilyName + '\LocalState')
Get-Content -LiteralPath (Join-Path $state 'dataface-plugin.txt')
Get-NetRoute -AddressFamily IPv4 | Sort-Object RouteMetric,InterfaceMetric
Get-NetAdapter | Sort-Object ifIndex
Get-DnsClientNrptRule
Find-NetRoute -RemoteIPAddress 223.5.5.5
Find-NetRoute -RemoteIPAddress 223.6.6.6
```

需要记录：

- 当前默认路由的接口别名、接口索引、下一跳和 metric；
- `BoundIface` 是否与真实默认出口一致；
- `DnsIntoTunnel`、`Routes`、`IncludeMode`、`Ipv6`；
- `Encapsulated/Injected` 是否增长，`EncapsulateErrors/InjectFailures` 是否为 0；
- 当前 `config.kernel.yaml` 的 `default-nameserver / nameserver / fallback / direct-nameserver`；
- `dns-config.txt` 是否存在。不要根据文件不存在推断设置不存在，最终以 `dataface-plugin.txt` 和生成后的 YAML 为准。

### 3.2 备份配置

在修改 DNS 前备份，禁止覆盖唯一备份。不要把订阅 URL、节点凭证或完整订阅内容复制进文档。

```powershell
$backup = Join-Path $state ('backup-domestic-split-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $backup
Copy-Item -LiteralPath (Join-Path $state 'config.kernel.yaml') -Destination $backup
Copy-Item -LiteralPath (Join-Path $state 'settings.txt') -Destination $backup
if (Test-Path -LiteralPath (Join-Path $state 'dns-config.txt')) {
    Copy-Item -LiteralPath (Join-Path $state 'dns-config.txt') -Destination $backup
}
```

---

## 四、阶段 A：启动前确定真实物理默认出口

### 4.1 实施要求

1. **采集时点必须在 `VpnChannel.Start` 之前。**VPN 路由安装后再看默认路由，可能读到 VPN 自己。
2. 依据实际默认路由和下一跳选择接口，不再以“第一个 UP 且有 IPv4”为正常路径。
3. 同一份结果至少保存：接口友好名、接口索引、下一跳、地址族、采集时间和选择原因。
4. 排除本包接口（新装 `Nekovia`，旧装残留 `ClashUWP`，两个名字都要认）；对第三方 VPN/虚拟接口只按明确证据排除，不能仅凭名称猜物理出口。
5. 将接口名显式传给 Go，由 Go 继续执行唯一的 `dialer.DefaultInterface.Store(name)`。
6. C# 无法确定出口时要明确降级并记录原因；不能静默写成“已绑定物理网卡”。
7. 首次启动、常驻桥复用、换网重绑、热重载后恢复 `interface-name` 必须读同一份出口记录。
8. 网络变化时重新采集；接口名与索引都要校验。只改接口名而不处理索引变化，可能绑定到旧接口。

### 4.2 日志与快照

至少能读到：

```text
物理出口选择=<name> ifIndex=<n> gateway=<ip> source=pre-start-default-route
BoundIface=<name>
重绑原因=<首次启动|常驻复用|网络变化|热重载恢复>
```

若退回旧探测：

```text
物理出口选择=未知；pre-start 结果不可用；退回接口枚举（非权威）
```

**阶段 A 验收先做，不要同时改 DNS。**若 A 后国内 IPv4 分流恢复，B/C 只保留为可选加固，不再以“修故障”为由继续改。

---

## 五、阶段 B：按职责核对 DNS，必要时分离 bootstrap

### 5.1 四种角色不能混为一谈

| 角色 | 配置/入口 | 当前设计要求 |
| --- | --- | --- |
| 应用 DNS / fake-ip 入口 | NRPT、`EffectiveNrptDnsServers()`、narrow include 的 DNS `/32` | 继续进 VPN；当前为 `223.5.5.5 / 119.29.29.29` 时不要排除 |
| DNS 服务器域名自举 | `default-nameserver` | 必须为纯 IP；不能依赖被根 NRPT 接管的系统解析；必须能从绑定的物理接口到达 |
| 主域名解析 | `nameserver-policy / nameserver / fallback` | 保留订阅语义；检查 DoH 域名及其 A/AAAA 是否落进 VPN include |
| DIRECT 出站解析 | `direct-nameserver` | 缺省沿用主 Resolver；只有独立异常证据才拆 |

“角色分离”首先是**逻辑职责清晰**，不是强制每个角色使用不同公网 IP。只有当应用 DNS 与 bootstrap 共用地址造成实际耦合、且 A 后仍有证据时，才做地址分离。

### 5.2 单变量 B 臂

如 A 后仍能复现“主 DNS/GEOIP 解析异常”，可仅覆盖 bootstrap：

```text
# %LOCALAPPDATA%\Packages\<包族>\LocalState\dns-config.txt
default-nameserver = 223.6.6.6
```

边界：

- `223.6.6.6` 是本轮实测可用的候选，不是永久唯一硬编码值；正式产品应允许配置多个经过当前网络验证的 bootstrap。
- 不要把 `system` 当当前根 NRPT 环境下的可靠 bootstrap。
- 本臂不同时修改 `nameserver/fallback/nrpt-dns`，否则无法判断是哪一项起作用。
- 若订阅主 DoH 的域名解析结果包含当前 VPN include 地址，先记录证据，再决定替换上游或依赖接口绑定；不能只看域名品牌判断安全性。
- `nrpt-dns` 是应用 DNS 入口，不要为了“bootstrap 分离”把它一起改成 `223.6.6.6`。

生效与核对：

1. 内核 DNS 覆盖可通过断开后重连或现有热重载入口生效；`nrpt-dns` 变化必须断开再连。
2. 检查生成后的 `config.kernel.yaml`，不能只凭 `dns-config.txt` 已保存就认定生效。
3. 检查 `dataface-plugin.txt` 的 `Dns=` 行，确认应用、跳过、拒绝项与预期一致。
4. 若 DNS 键是块序列父键、跨行流式等当前改写器不支持的形状，按快照拒绝原因处理，不手工制造孤儿 YAML 行。

---

## 六、阶段 C：仅在证据充分时启用 `direct-nameserver`

### 6.1 允许进入 C 臂的条件

必须同时满足：

- A 的物理出口已确认正确；
- 主 DNS 查询能返回真实地址；
- 故障能稳定缩小到 DIRECT 出站域名解析，而不是站点自身、TLS、IPv6、节点或物理网络；
- 有同一站点、同一网络、同一时间的主 Resolver 与 DIRECT Resolver 对照结果。

### 6.2 可选 C 臂配置

```text
# 在 B 臂基础上只增加这一行；若未做 B，不要顺带引入 B
direct-nameserver = 223.6.6.6
```

注意事项：

- 不配置时，mihomo v1.19.32 的 DIRECT 已沿用主 Resolver，因此“补上它”本身不应被宣称必然修复。
- 配置后默认不遵循 `nameserver-policy`；可能改变国内 CDN、按域名分流和 fallback 行为。
- 当前 `DnsConfig.cs` 白名单没有 `direct-nameserver-follow-policy`。若确需暴露该键，先补白名单、校验、模板和夹具，不要直接写入当前 `dns-config.txt`。
- 不使用 `direct-nameserver = system` 作为本项目的默认答案；根 NRPT 下它可能重新进入 fake-ip 入口。
- C 臂若无改善，立即撤回该行，回到最近一个可用臂，不继续堆叠 DNS 上游。

---

## 七、阶段 D：exclusion route 只作可选防御纵深

微软 `Ipv4ExclusionRoutes` 的语义是“不应通过 VPN 接口发送的 IPv4 路由”，但它不是当前故障的默认主修复。

允许考虑的对象：已确定、固定、且**不承担应用 fake-ip DNS 入口**的控制面地址，例如某个独立 bootstrap 或固定 DoH IPv4 端点。

禁止直接加入：

```text
223.5.5.5/32
119.29.29.29/32
```

在当前设计中，这两个地址是 NRPT 应用 DNS；排除后应用查询可能不再进入 mihomo，fake-ip 入口随之失效。

其他边界：

- narrow include 下，本来不在 include 的地址无需重复 exclusion；
- wide include 下，`0.0.0.0/0` 与 exclusion 的重叠行为必须单独实测，不能用 narrow 的结论代替；
- `AssociateTransport` 只用于插件到 VPN 服务器的外层传输 socket，不是任意 mihomo DNS/DoH socket 的保护接口；
- 路由排除与 `IP_UNICAST_IF` 可互补，但日志必须能说明哪条机制实际生效，不能形成两套互相矛盾的“权威路由”。

---

## 八、阶段 E：IPv6 单独验收

IPv6 fake-ip 不能用 IPv4 的结论代替。

当前已见形状：`www.163.com` IPv4 能完成 TLS/HTTP，IPv6 fake-ip 路径 TLS 失败。处理前先分辨：

1. 本机是否有可用全局 IPv6 出口；
2. DIRECT 的 AAAA 是否返回真实 v6；
3. fake-ip6 是否进入 `fdfe:dcba:9876::/64`；
4. gVisor、DIRECT v6 拨号、物理 v6 出口分别是否工作。

没有真实 v6 出口时，可单独评估降低 IPv6 档位或停止下发 fake-ip6；不得把这一改动包装成“国内 IPv4 分流修复”。档位变更必须沿用现有 IPv6 单源配置与四桶路由，不新增第二套开关。

---

## 九、构建与静默部署

### 9.1 只改 `dns-config.txt`

不需要重编或部署。按现有入口热重载或断开再连，并核对生成后的 YAML。

### 9.2 修改任何代码后

先跑项目现有离线测试，再按规定静默部署 Debug 版本。不要自制 `.ps1`，不要绕开项目既有 Visual Studio 构建链。

```powershell
Tools\run-offline-tests.cmd
winapp run --no-launch -c Debug
```

要求：

- 离线测试全绿；
- `winapp run --no-launch -c Debug` 成功完成静默部署；
- 不自动启动应用；
- 记录实际包版本，不能把“源码已改”写成“装机已验”；
- 若改了 Go 桥，还需确认新 `clash_bridge.dll` 确实进入部署包，不能只看 Go 源码或本地产物时间戳。

---

## 十、A/B/C 上机验收

### 10.1 每个臂都执行同一组检查

```powershell
Find-NetRoute -RemoteIPAddress 223.5.5.5
Find-NetRoute -RemoteIPAddress 223.6.6.6
Get-NetRoute -InterfaceAlias 'ClashUWP*','Nekovia*'
Get-DnsClientNrptRule
nslookup doh.pub 223.6.6.6
curl.exe -4 -I --max-time 10 https://www.baidu.com/
curl.exe -4 -I --max-time 10 https://www.163.com/
curl.exe -4 -I --max-time 10 https://www.google.com/generate_204
```

需要 IPv6 时另跑，不与 IPv4 结果合并：

```powershell
curl.exe -6 -I --max-time 10 https://www.baidu.com/
curl.exe -6 -I --max-time 10 https://www.163.com/
```

判读规则：

- `Find-NetRoute` 只说明系统路由选择，不单独证明绑了 `IP_UNICAST_IF` 的 socket 回环。
- `Resolve-DnsName` 在根 NRPT 下返回 `198.18.x.x` 是 fake-ip 入口的正常证据；验证上游真实解析使用 `nslookup <域名> <上游IP>`，不要混用两者。
- HTTP `200/204/403/501` 都可能代表 TLS 和 HTTP 已通；`403/501` 是站点响应，不等于代理失败。重点记录 curl 退出码、TLS 是否完成、HTTP 状态和耗时。
- `google/generate_204` 用于验证代理路径；国内站点用于验证 DIRECT/GEOIP 路径，两者不能互相代替。
- `sohu/people` 已出现真实 IP 走物理 WLAN 也超时，暂不作为本批通过/失败的唯一判据。
- 每臂同时保存 `dataface-plugin.txt`：真实出口、NRPT DNS、include/exclude、包计数和错误计数必须能对上。

### 10.2 通过标准

| 臂 | 通过标准 | 后续动作 |
| --- | --- | --- |
| A | 默认出口选择正确；首次/复用/换网均绑到当前物理接口；国内 IPv4 与代理路径恢复；无新增错误 | 停止扩改，B/C 只记为可选加固 |
| B | 主 DNS/GEOIP 异常消失；应用仍得到 fake-ip；主上游得到真实 IP；规则与节点未变 | 保留最小 DNS 差异，不进入 C |
| C | 只有 DIRECT 的独立异常消失，且未破坏 `nameserver-policy` 所依赖的域名/CDN 行为 | 才考虑保留 `direct-nameserver` |
| D | 仅在绑定失效场景提供额外保护，应用 fake-ip DNS 仍正常 | 保留并补 wide 模式验证，否则撤回 |
| E | IPv4 无回归，IPv6 失败层级被单独定位 | 独立交付，不混入 A/B/C 结论 |

---

## 十一、回滚

### 11.1 DNS 配置回滚

1. 断开 VPN。
2. 若施工前没有 `dns-config.txt`，删除本次新建的文件；若原本存在，用 §3.2 的备份恢复。
3. 不直接手工编辑正在使用的 `config.kernel.yaml` 作为长期修复；通过正常重生成路径恢复。
4. 重新连接后核对 `dataface-plugin.txt` 与生成后的 YAML。
5. 回滚到哪个臂就记录哪个臂，不写“全部恢复原状”而不给证据。

### 11.2 代码回滚

1. 恢复出口选择、ABI、DNS 权威表或路由代码到最近可用版本；
2. 重跑离线测试；
3. 再执行一次 `winapp run --no-launch -c Debug`；
4. 按 §10 重跑最小验收矩阵。

若出现整机解析异常，优先从系统 VPN 界面断开当前连接，再检查是否存在本包或根命名空间 NRPT 残留。不要自动删除全部 NRPT、全部 VPN profile 或物理网卡路由。

---

## 十二、交付记录模板

每次实施只记录实际做过的臂：

```text
日期 / 包版本：
执行臂：A / B / C / D / E
代码改动文件：
DNS 配置差异：
部署命令及结果：
离线测试：
默认出口（name / ifIndex / gateway / source）：
国内 IPv4 矩阵：
代理路径：
IPv6 独立结果：
dataface-plugin.txt 关键行：
未通过项：
回滚状态：
结论：已装机验证 / 仅离线验证 / 未验证
```

禁止事项：不把计划写成已完成；不把 HTTP 403/501 一律判为分流失败；不把个别站点物理直连也失败归因于 mihomo；不把 `direct-nameserver` 写成官方必填最佳实践；不在文档中记录订阅 URL 和凭证。

---

## 十三、官方依据

- mihomo DNS 配置：<https://wiki.metacubex.one/config/dns/>
- mihomo 全局出站接口：<https://wiki.metacubex.one/config/general/>
- v1.19.32 DIRECT/主 Resolver 选择：<https://raw.githubusercontent.com/MetaCubeX/mihomo/v1.19.32/hub/executor/executor.go>
- v1.19.32 DIRECT 出站：<https://raw.githubusercontent.com/MetaCubeX/mihomo/v1.19.32/adapter/outbound/direct.go>
- v1.19.32 DNS Resolver 构造：<https://raw.githubusercontent.com/MetaCubeX/mihomo/v1.19.32/dns/resolver.go>
- v1.19.32 默认接口：<https://raw.githubusercontent.com/MetaCubeX/mihomo/v1.19.32/component/dialer/dialer.go>
- UWP IPv4 exclusion routes：<https://learn.microsoft.com/en-us/uwp/api/windows.networking.vpn.vpnrouteassignment.ipv4exclusionroutes>
- UWP `AssociateTransport`：<https://learn.microsoft.com/en-us/uwp/api/windows.networking.vpn.vpnchannel.associatetransport>
