# Docs/82 重查代码：本包里哪些代码会把 VPN 条目做成"僵尸"（1.0.139.2 现读，只查不改）

**触发**：用户 2026-10-31 01:0x 指令「**重新检查代码，是否有导致系统条目故障的代码**」。
起因是上一轮我给的取证顺序被点破「又在制造僵尸条目」（Docs/81 §九.四 已改写：先 `none` 后 `tcp`）。
这一批**只读源码、只成文，一行代码都没动**（修法列在 §三，等批准）。

**判据来源**：两名审查员并行读码 + 我自己逐条复核他们给的 `文件:行号`（[[feedback-code-review-before-fix]]）。
凡我没在原文里核到的行号一律不写。下面每条都能按 `文件:行号` 现读。

---

## 一 结论先给

有，而且是**两类叠在一起**才成立 —— 单独任何一类都不足以解释真机那一枪：

1. **执行面**：`Connect` 是平台**同步回调**，而我们的同步链路上有**三处原生调用**（`clash_bridge_stop` /
   `clash_bridge_get_packet` 循环 / `clash_bridge_start`）只有托管 `try/catch`。
   托管 catch 兜得住 `DllNotFoundException`/`SEHException`，**兜不住原生 AV，更兜不住 Go c-shared 边界的 runtime exit**
   ⇒ 宿主无声消失、零 WER/AppCrash（与 §Docs/81 七.b 实物完全吻合）⇒ 平台在那条 profile 上留下 transport 占用（4328）= 僵尸条目。
   **1.0.139.2 只加了读数，没有把这三个崩面挪出平台同步线程** ⇒ 崩一次就再中毒一次。
2. **判据面**：那道"会话期间不写存储"的全局闸**看不见两类真实存在的会话** ——
   ①已经中毒的条目自己读不出（`状态读不出` 被读成"没连着"）；②**探测条目拨起来的会话被按名字整体排除在外**。
   ⇒ 闸回 `Clean` 之后照常 Add/Update，而那一刻平台仍记着会话 = 官方背书的那条诞生条件（Intune/VPNv2「活动会话期间删除/并发改写 VPN 条目 ⇒ 掉线」）。

★ 同时要说清**没有的东西**：全仓（插件/宿主进程内）**没有一处** `Environment.Exit` / `FailFast` / `Process.Kill`；
`DebugCommandLoop` 只在前台进程跑、命令表里没有杀进程；没有任何裸 `Save()` 或手改 `rasphone.pbk` 的代码；
`ProfileStore` 把全部管理面 RPC 串行化（读 3 s / 写 45 s 预算，`ProfileStore.cs:95/:106`，未返回时拒绝发第二条）。
⇒ "代码主动杀宿主"不成立，条目故障只能来自 §一.1 的被动死亡 + §一.2 的判据盲区。

---

## 二 证据表（逐条我核过）

### 2.1 执行面：`Connect` 同步链上的原生崩面

| `文件:行号` | 哪一段 | 现在有没有保护 | 为什么兜不住 | 原文摘录 |
|---|---|---|---|---|
| `ClashVpnPlugin.cs:2746` → `:2752` | A 段：常驻且档 ≥2 且内核无 v6 ⇒ 停桥重建 | 外层 `try/catch`（约 `:2750-2758`） | 原生 stop 里 AV / Go exit 直接带走进程 | `int stopRc = MihomoBridge.clash_bridge_stop();` |
| `ClashVpnPlugin.cs:2769` → `:2953` → `:2961` | B 段：排空回程队列，**最多 4096 轮**原生取包 | `catch` 是**空吞**（`:2967-2970`「桥没起来时这里会抛/返回 -1，无所谓」） | 头号嫌疑：循环体在原生里崩，托管 catch 什么都收不到，且**它跑在平台同步线程上** | `int rc = MihomoBridge.clash_bridge_get_packet(buf, buf.Length, out int len);` |
| `ClashVpnPlugin.cs:2796` | 全量起桥 | 已挪到 `Task.Run` + `Wait(20s)` | ★ 20 s 那个 `Wait` **只防挂不防死**：线程池线程里的原生崩照样带走整个进程 | `var startTask = Task.Run(() => MihomoBridge.Start(config, (int)_config.Mtu, mmdbDir));` |
| `ClashVpnPlugin.cs:1349` | `Connect` 的 **catch 收尾**里再停桥 | 无独立 try | 收尾阶段原生崩 ⇒ 连"回话给平台"都发不出去 | `MihomoBridge.clash_bridge_stop();` |
| `ClashVpnPlugin.cs:2459` | `Disconnect` 收尾（`residentBridge=0`） | 被 `Disconnect` 的托管 try 兜 | 同上：托管兜不住原生 | `MihomoBridge.clash_bridge_stop();` |
| `ClashVpnPlugin.cs:3155` | G6 网络变化重绑（并发线程，`Monitor.TryEnter(10s)` 持 `s_bridgeGate`） | 托管 try | 原生崩 ⇒ **锁和进程同亡**，后续任何走 `s_bridgeGate` 的路径永久不可用（重启前） | `var task = Task.Run(() => MihomoBridge.Start(cfg, mtu, mmdb));` |
| `ClashVpnPlugin.cs:769/:776/:793/:826/:901/:957` | `Connect` 主 try（张开在 `:1011`）**之前**的托管段 | **无外层 catch ⇒ 异常漏出 `Connect`** | 不会打死进程，但漏异常 = 平台静默不再交包（run 34 形状），也是"连不上又没错误"的一种 | `LocalSettings.Load();` / `DnsConfig.Load()` / `KernelConfig.Transform(...)` / `BuildRoutes()` |
| `mmdbDir` / `Fingerprint`（`:2650`、`:2775`/`:3260`） | C 段与取值 | 各自有 try；`Fingerprint` 纯托管 | **打不死进程** —— 这两处是"过了 B"的探针，不是嫌疑 | `mmdbDir = KernelHome.Ensure();` / `$"{s.Length}:{s.GetHashCode():X8}"` |

静态位与并发（核过）：`s_bridgeResident`/`s_bridgeGate`/`s_lastConfigFingerprint` 的读写全在 `lock`/`Monitor.TryEnter` 内
（`:1341`、`:2429`、`:2665`、`:3142`），`s_bridgeGlobal` 是 `volatile` ⇒ 没有"漏锁"；
但**上一会话遗留、没被 `Disconnect` 回调停掉的 `SessionWatchdog`** 可以在我们正起桥时 trip ⇒
`GracefulTeardown.DisconnectThenDeleteAsync` 与起桥链在 `s_bridgeGate` 上交错（动作是平台断连，不是杀进程）。

`RollingLog.Flush(30)` 那四处（`:2738/:2767/:2774/:2794`）：**不引入互锁**，
`WaitSessionDown`… 不，是 `RollingLog.cs:138` 的 `while (_queue.Count > 0 && DateTime.Now < deadline) Thread.Sleep(10);`
—— 有界、不持交叉锁，最坏合计 ~120 ms。⇒ 1.0.139.2 这批日志**不是**新的崩面，也不是僵尸来源。

### 2.2 判据面：闸的四个盲区（全在 `VpnProfileSetup.cs`）

| `文件:行号` | 盲区 | 后果 | 原文摘录 |
|---|---|---|---|
| `:139-148` | `StatusOf` 把属性读抛的异常**吞成字符串** `状态读不出` | 这是逐条降级的正确修法（Docs/45 §八），但它同时喂给下面那条判据 | `catch { return StatusUnreadable; }` |
| `:1138-1139` | `IsActiveSessionStatus(st) => st is "Connected" or "Connecting"` | ★ **`状态读不出` 不是会话态** ⇒ 中毒条目在判据里长得像"没连着" | 同上 |
| `:866-867` + `:925-933` | `ProveNoLiveSessionAsync` 判据①因此漏掉中毒条目 | 类注释**自认这是"明知故留"的口子**（1.0.110 · Docs/55 §八），理由是"否则本机现在这条 `[星链机场]` 会把此后所有对账永久锁死" | 「★【1.0.110】这条口子是<b>明知故留</b>的，别再把它读成"写入闸能看见会话"」 |
| `:892-894`（`ownerUnknownIsDirty:false`） | 写入模式（Add/Update）下"读不到默认路由归属"**降级成附注、不算拒绝** | 判据②这条补盲在"整机没网 / `GetInternetConnectionProfile()` 返 null"时整段失效；删除模式仍从严 | 「清单内无 Connected/Connecting（默认路由归属读不到，写入不需要这条判据）」 |
| `:863`、`:1073`、`:1111`、`:1763`、`:1908`、`:523` | ★ **探测条目按名字被六处排除**：`ClashUWP-Probe` / `ClashUWP-Dataface` | **探针自己拨号建立的会话对全项目所有"有没有会话"判据隐形** ⇒ 探针在飞时，订阅/基础条目的 Add/Update 照走 | `if (pp.ProfileName is "ClashUWP-Probe" or "ClashUWP-Dataface") continue;` |

探针这一支的完整形状（`StartupProbes.cs` + `VpnProfileSetup.cs`）：

| `文件:行号` | 动作 | 有没有闸 |
|---|---|---|
| `StartupProbes.cs:81` → `:120` → 之后 `ConnectProfileAsync` | 判"有没有活会话"用的是 `FindActiveSessionAsync`（**同样按名字排除探针自己**）→ Add 一条 `ClashUWP-Dataface` → 拨它 | 只有这一条弱判据；**没有** `ProveStoreWriteSafeAsync` |
| `VpnProfileSetup.cs:2192` → `:2202` → `:2214` → `:2234` | `ProbeConnectAsync`：判活会话 → **删** probe → **Add** probe → **Connect** probe（一次判据、三次写 + 造会话） | 同上 |
| `StartupProbes.cs:242-278` | 收尾：`EnsureTornDownAsync` 不过就**拒绝删除**、把 `ClashUWP-Dataface` 留在清单里 | ★ 这一步本身是对的（防 2026-10-16 孤儿 NRPT），但**留下的那条正好处在"所有判据都不看它"的名字上** ⇒ 若它停在 `Connecting`，此后每一轮写入都判"干净" |
| `AppSettings.cs:49-50`、`:81-84` | 缓解：`DefaultAutoProbe = false`，启动探测要手改 `autoProbe=1` 才跑；`ProbeConnect` 只按需 | 缺省机器上这条盲区不主动张开 ⇒ 风险面 = 我们自己跑诊断的那几十秒 |

写入点清点（谁过闸、谁没复判）：

| `文件:行号` | 写什么 | 前置判据 |
|---|---|---|
| `:1265` → `:1291` | 订阅条目 **Add** | `ProveStoreWriteSafeAsync`（盲区见上） |
| `:1327` → `:1338` → `:1356` | 订阅条目 **Update**（`UpdateProfileFromObjectAsync`） | ★ **多一层逐条判据**：`StatusOf(existing) != "Disconnected"` 就跳过 ⇒ `状态读不出` 在这一路被**保守挡住**（做对了） |
| `:1439` → `:1470` | 基础条目 Update | 同 `:1338` 那一层 |
| `RecreateProfileAsync:422` → `:433/:434` 删探测 → `:436` 删基础 → `:462` **Add** → `:478` 订阅条目重建 | 一整串写 | ★ **只在 `:422` 过闸一次**，Add 之前不复判；删除侧各自有闸（见下"做对了的"） |
| `:1549`、`:1696`、`:1937`、`:2249` | 清扫/删除 | 走 `GracefulTeardown.EnsureTornDownAsync` |
| `HealthMonitor.cs:547` | 物理看门狗删 profile | 走 `DisconnectThenDeleteAsync`（内含闸） |

### 2.3 做对了的、**不构成缺口**的四处（写下来免得下次又被当病翻）

1. `GracefulTeardown.cs:182-192`：`EnsureTornDownAsync` 一进来就判 `st0.StartsWith("读状态异常")` ⇒ **`(false, "状态读不出 ⇒ 不能按'没连着'放行删除")`**
   （1.0.96 改的，旧写法 `st0 != "Connected" ⇒ 放行` 正是把失败读数当证据）。
2. `GracefulTeardown.cs:316-334`：`WaitSessionDownAsync` 里**读数失败的那一轮不算"收到尾"**（`else if (!st.StartsWith("读状态异常"))`），代价写明是中毒期间走满 `WaitSeconds` 再回"未等到收尾"。
3. `VpnProfileSetup.cs:2284-2309`：`DeleteByNameAsync` 删任何一条前先 `EnsureSessionTornDownAsync(name)`，不过就 `删=拒绝(会话未收干净)` ⇒ 我一度怀疑"重建路径裸删探针"，**现读证伪**（审查员给的这条我没直接采信，核到实现才否定）。
4. `ProfileStore.cs:95/:106` + `Run` 的 `:⓪`：读 3 s / 写 45 s 预算、串行闸、上一条未返回就拒绝发第二条 —— 并发打同一 agent 这个形状已经关掉了。

---

## 三 若要修，按性价比排（**本批未动代码**，等批准）

1. **把 A/B 两段原生调用挪出平台同步 `Connect` 线程**（`:2752`、`:2769`）。最低成本、最高收益的一步：
   `clash_bridge_start` 本来就已经在 `Task.Run` 里（`:2796`），stop/drain 却是同步的。
   ★ 其中 B 段还有一格**免费**的收窄：`DrainBridgeQueue` 的注释自记"常驻桥的上一会话可能留包"（`:2951`），
   那么 `!s_bridgeResident`（本进程首次）这一路**根本没有队可排** ⇒ 首次路径直接跳过 drain = 零行为差、少一个原生崩面。
   验收形状：同样两把枪（先 `none` 后 `tcp`），区别是崩了也只崩在池线程，`Connect` 那侧还能回话给平台。
2. **会话判据把探测条目算进去**（`:863/:1073/:1111/:1763/:1908/:523` 这六处的语义要分成两件事：
   "归属/显示"可以不算探针，"**有没有会话**"必须算）。这一步**没有假阴性代价** —— 探针是诊断，
   为它跳过一次对账不影响任何用户功能（`VpnProfileSetup.cs:2190` 已有这个口径："探测是诊断，跳过它不影响任何用户功能"）。
   ★ `状态读不出` 那一格**不要**直接改成"拒绝写入"：本机现在就有一条中毒条目，加严 = 此后所有对账永久锁死（`:928` 那句担心的就是这个）。
   正确形状是"**这条自己不当写入对象 + 记欠账等干净窗口**"，而不是整轮拒绝。
3. **`RecreateProfileAsync` 在 `:462` 的 Add 之前复判一次**：`:422` 那一次判据与 Add 之间已经隔了三笔删除，
   中间平台自动重拨/我们自己的动作都能起会话。复判的代价只是"这一轮不重建、欠给台账"。

★ 明确不做：不在这批动 `Connect` 的错误处理形状（`:1011` 那道 try 前移属于行为改动，要单独一批 + 单独夹具）；
不把 `RollingLog.Flush` 撤掉（它不是崩面，撤了归因表退化）。

---

## 四 与本轮取证顺序的关系

- 本批**没有代码改动** ⇒ 机上的 1.0.139.2 仍是 Docs/81 §九 那版（三段进/出行 + 四处 `Flush(30)`）。
- 取证顺序照旧按 Docs/81 §九.四 更正后的：**窗口一 `filterProtocol=none`**（零新增僵尸风险，兼验 `.2` 这批日志自身落盘）→
  **窗口二才 `tcp`**（明写代价：可能再造一个僵尸条目、再要一次重启）。机上那一格已从 `tcp` 翻回 `none`
  （`diff` 只一行，原形状备份在 `settings.txt.proto139.tcp`）。
- §三.1/§三.2 若要落地，**排在窗口一之后**：窗口一的六行基线是判断"改线程形状有没有帮"的唯一对照，
  在没基线之前先改，等于把两件事一次读（[[feedback-verify-official-first]]、[[feedback-vpn-forensics-metrics]] ⑥）。

相关：[[project-profile-status-read-poisoning]]、[[project-app-split-attribution]]、[[project-rolling-log-channel]]、[[feedback-vpn-forensics-metrics]] ⑬、Docs/81、Docs/78 §12.10、Docs/51、Docs/52、Docs/55 §八、Docs/45 §八/§九。
