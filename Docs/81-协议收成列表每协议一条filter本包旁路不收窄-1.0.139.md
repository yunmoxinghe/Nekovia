# 81 · 协议从标量收成列表，一条 filter 只挂一个协议，本包旁路不被目的地收窄（1.0.139）

写作时间：2026-10-30。触发：用户在两条路里选了「**先做代码批 + 离线测试**」（另一条是先要拨号窗口）。
前序：Docs/78 §12.10（第三臂 `selfSplitTunnel=3` 真机判死，B 段 300 s 会话稳定但数据面塌陷）、
Docs/79（G9 系统分流验收未通过的三证）、Docs/80 §2.10（Sallyport 同拓扑实测：`Protocol=None` 的 filter 永不匹配）
+ §三.1（把"先填协议"排到剩格第一位，并写明要做成那个形状需要的一处小改造）。

版本：`ClashUWP/Package.appxmanifest:48` = **`1.0.139.2`**（代码批本身是 `1.0.139.0`；§九 那批"只加读数"先落成 `.1`、
装了几分钟就发现自己对 `RollingLog` 的落盘口径读错了 ⇒ 补 `Flush(30)` 后重打成 `.2`，**在机上的是 `.2`**。
★ 必须跳最后一位：同版本重装直接撞 `0x80073CFB`，本地 feed 那条缓存纪律在 1.0.76 单清单合并后已不存在）。

---

## 〇 结论先写

1. **本批只动一格**：`filterProtocol` 从"一个标量"变成"逗号分隔的列表"，并且把"名单里的每个应用 × 每个协议各一条 filter"的摊平判断搬进 `VpnFilterSpec`，装配侧只照单装。理由不是风格 —— 平台一条 `VpnTrafficFilter` 只能挂**一个** `VpnIPProtocol`，而官方枚举里**没有 Any 档**（现读 `Windows.Networking.Vpn.rdl:838-846`：`None=0, Icmp=1, Igmp=2, Tcp=6, Udp=17, Ipv6Icmp=58, Pgm=113`），条文措辞是 "the IP protocol **that is allowed**"。
2. **缺省从 `none` 抬成 `tcp,udp`**，但**出厂行为不变**：这一列表只在 `selfSplitTunnel` 非 0 时被读，而它缺省仍是 0（判死闸）。改的是"取证臂一旦抬起就不再注定空转"。
3. **本包那条旁路保持逐字裸形状**（协议 `none`、四个 `*Ranges` 与 `AppClaims` 一条不套）。这条是刻意的，见 §三.2。
4. **验收状态没有变化**：`系统分流正确工作` 仍是**未通过**。★ 修订（同日 23:31 那一轮，§七）：真机那一枪**跑了**，三格里只成了第一格（判据行 `filters=2 == plan=2`、`proto=[tcp]`、四个 range `(空)` 且本包那条没被收窄）；后两格（`Encapsulated` 对基线 11923、`FlowAppId present=` 是否第一次出现第三方身份）**没读到** —— 宿主进程在桥启动那一步之前消失，且无 WER/RasClient 错误事件。这条新失败形态与"分流是否工作"是两件事，拆格见 §八/§九。
5. 离线读数：**YamlShapeTest 472 PASS / 0 FAIL**（含 9 条新断言），四夹具 `run-offline-tests.cmd` = **610 PASS / 0 FAIL** + `ALL OFFLINE TESTS PASSED`；`ClashUWP` Release x64 与 `ClashUWP.Cli` Release **各 0 警告 0 错误**（Debug 在改完当轮已各编一遍同样 0/0）。★ `.1`/`.2` 两批各复跑一遍，同两项仍是 **610 PASS** + Debug/Release 各 **0 警告 0 错误**（见 §九.三）—— 纯加日志，条数不动就是它该有的样子。

---

## 一 为什么只动这一格（依据链，以及不许抹平的反证）

**支持动它的三条**：

1. **官方枚举没有 Any 档**（`rdl:838-846`，现读，不是文档措辞转述）。⇒ "一条 filter 不限协议"这个形状**不存在**；要覆盖 TCP 与 UDP 只能是两条。
2. **同拓扑第三方实测**（Sallyport `spikes/VpnPlugin/Plugin/SpikePlugin.cs:68-76` + `docs/DECISIONS.md` D12，Docs/80 §2.10 逐字引过）：挂 `None(0)` 的 filter **一条都不匹配**。
3. **我们自己那两轮 arm=3 下发的正是这一形状**：`LocalSettings` 旧缺省 `DefaultFilterProtocol = "none"`，`VpnFilterSpec` 认不出来也回落 `none` ⇒ 名单里那几条 filter 从装上去那刻起就可能是空转（Docs/78 §12.10 的"第三臂判死"与它同向 —— 判死的可能是形状，不是门）。

**与它相悖、本批不处理也不许抹平的两处我们自己的读数**（Docs/79 §九.1 同一条纪律）：

- `dataface-plugin.txt` 的 `Encapsulated` 在**无 filter（arm=0）**的会话里是工作态（对照臂 11923 / 1524），而 `Protocol=None` 只影响"匹配"、不影响 include `0.0.0.0/0` 那条隧道路由 —— 所以这一条**不与 2 冲突**，但它也**不是**支持 2 的证据。
- `FlowAppId present=12`（有 per-app filter 时）那 12 条**全是我们本包 PFN**，没有一条第三方。若 `None` 真的永不匹配，那"present=12 从哪来"就要求归因来自本包自身的连接（探针、桥、控制台），这一点与"名单里的第三方 filter 空转"**可以并存**，但**没有一手证据**——只有真机能定这个分叉。

⇒ 所以本批的定位是**把单变量准备好**，不是"修复了分流"。

---

## 二 改了哪四处（逐格）

| 文件 | 改的格 | 旧 → 新 |
|---|---|---|
| `ClashUWP/Vpn/VpnFilterSpec.cs` | 协议解析 | 标量 `Protocol(string)` → `internal static List<string> Protocols(text, dropped)`：逗号/换行分隔、大小写归一、**按首次出现顺序去重**、认不出的整项丢弃 + 出声、`none` 与显式协议同时出现 ⇒ **丢 `none`** 并出声（`None=0` 语义是"永不匹配"不是"不限"，留着它多摊一条永远不命中的 filter）、全空/全不认 ⇒ 回落单项 `none` |
| 同上 | 摊平判断 | 新增 `record Filter(App Target, string Protocol, bool Unrestricted)` + `private static List<Filter> ExpandFilters(...)`：**本包那条永远在最前、永远只有一条、永远裸形状**，其后是"名单每个应用 × 每个协议" |
| 同上 | 结论形状 | `Result` 加 `Protocols` / `Filters` / `Notices` 三格；`Describe()` 里 `proto=` 从标量变 `[...]` 列表，新增 `plan=`（**计划**条数）与 `提示=`（`Notices.Count`） |
| 同上 | 静默失败出口 | `Parse()` 里新增一条提示：名单非空而协议只剩 `none` ⇒ `"协议只有 none ⇒ 名单里 N 条 filter 可能一条都不命中（官方 VpnIPProtocol 无 Any 档、第三方实测 None 永不匹配，Docs/80 §2.10）"`。**只念不改**——不自作聪明替用户抬成 `tcp,udp` |
| `ClashUWP/Vpn/LocalSettings.cs` | 缺省表 | `:934 DefaultFilterProtocol = "none"` → **`"tcp,udp"`**（带理由注释：这一格只有 `SelfSplitTunnel` 非 0 才被读 ⇒ 出厂形状不变；要复现旧形状做对照臂，写 `filterProtocol=none` 一行即可）；`:688` 字段文档改成"逗号分隔列表，每协议摊成一条 filter" |
| 同上 | 旧判决的限定 | `:71` `SelfSplitTunnel` 的三臂文档加一段：**1/2/3 三臂真机下发的 filter 全是 `Protocol=None`** ⇒ 三条判决的读数里混着这一个未排除的形状变量；**但未跑出来之前，这三臂的判决不降级**（不因为找到一个候选机制就把判死改成判活） |
| `ClashUWP/Vpn/ClashVpnPlugin.cs` | 装配循环 | `BuildSelfSplitFilter()` 里"本包一条 + 名单各一条"两次 `AddOneFilter` → **`foreach (VpnFilterSpec.Filter f in spec.Filters) AddOneFilter(assignment, f, spec);`**（摊几条的判断不在这层）；判据行新增 `filters=`（**实装**条数，与 `plan=` 并排即"平台有没有吃我的形状"的第一格读数）；`spec.Notices` 与 `spec.Dropped` 各走一遍 `RollingLog.Warn("filter", …)` |
| 同上 | 单条装配 | `AddOneFilter` 签名换成收 `Filter`；`Protocol = VpnAppIds.ToProtocol(f.Protocol)` 从"整份 spec 的标量"变成"这一行的协议"；`f.Unrestricted` ⇒ **直接 Add 并 return**，四个 `*Ranges` 与 `AppClaims` 一条不套 |
| `Tools/YamlShapeTest/Program.cs` | 夹具 | ② 段原有断言改读 `r.Protocols`；新增 9 条标 `1.0.139` 的断言（见 §四）；`ResetToDefaults` 那 13 格检查仍用 `LocalSettings.DefaultFilterProtocol` 这个名字（名字单数、值变列表 —— 刻意不改名，改名要吃掉一整片一致性检查，收益只有美观） |

---

## 三 刻意没动的三件事（这三条是本批的边界）

1. **不抬 `selfSplitTunnel`**：缺省仍 0。本批改的是"取证臂抬起后的形状"，不是把臂打开。打开与否是拨号窗口那轮的事。
2. **不收窄本包那条旁路**：四个 `*Ranges` 现在是**赋值级**（对整份 assignment 生效），一填目的地，本包那条会跟着一起被限制 —— 而"承载 mihomo 的进程不被自己下发的 `0.0.0.0/0` 抓回隧道"是 run 13/15/16/17 那条黑洞根因仅剩的出口，且"本包这条是裸形状时会话能活"是**已装机读过的**（Docs/78 §12.10 B 段 300 s 稳定）。⇒ 用 `Filter.Unrestricted` 把这一行钉成裸形状，把"要不要给名单 filter 加条件"留给**下一格**（Docs/80 §三.2 明确排的是"先证协议，再证范围"）。
3. **不改协议名的识别表**：`ProtocolNames` 仍是那七个（`none/icmp/igmp/tcp/udp/ipv6icmp/pgm`），`VpnAppIds.ToProtocol` 一个字没动。本批只是允许这一格写多个，并按笛卡尔积摊开。

---

## 四 离线证据（跑的是 `Tools/run-offline-tests.cmd` + 主工程双配置）

YamlShapeTest 新增 9 条（log 行 651-659，逐条名称与读数）：

1. `协议列表：大小写归一 + 按首次出现顺序去重（tcp,udp 不是 udp,tcp）` → `tcp,udp`
2. `★ 摊平条数 = 本包 1 条 + 名单应用数 × 协议数（2×2 ⇒ 共 5）` → `plan=5`
3. `★ 本包那条永远在最前、只有一条、协议 none 且 Unrestricted（不被目的地收窄）`
4. `名单里每个应用各摊到两个协议，且 :force/:split 逐条保留在应用上`
5. `判据行 proto= 是列表形状` → `proto=[tcp,udp] plan=5 …`
6. `none 与显式协议同时出现 ⇒ 丢 none 并出声` → `dropped=…丢 none（None=0=永不匹配，不是不限）`
7. `★ 协议只剩 none 而名单非空 ⇒ 出声（提示=，不是丢弃=）` → `… 提示=1`
8. `空值回落 none 但不误报（名单空 ⇒ 没有"可能永不命中"可念）；本包那条仍在` → `n=1 dropped= notices=`
9. `★ DefaultFilterProtocol 缺省串被解析成两条协议、摊成 3 条 filter（缺省表与判据同源）` → `tcp,udp plan=3 notices=`

回归面：`ResetToDefaults` 那 13 格、`AppEntryId` 与清单逐字相同那格都过（清单只改了 `<Identity Version>`，那一格读的是 `<Application Id>`）。

构建：`dotnet build ClashUWP/ClashUWP.csproj -c Release -p:Platform=x64` → `已成功生成。0 个警告 0 个错误`；
`dotnet build ClashUWP.Cli/ClashUWP.Cli.csproj -c Release` → 同样 0/0；Debug 两轮在改完当轮各编过一遍，同样 0/0。

---

## 五 真机那一枪怎么打（★ 2026-10-30 23:31 已跑，读数见 §七；本节保留原案是为了"一次只动一格"的口径可查）

前置（按既有纪律，动网络前先读、动完必清）：`subAutoHours`（本机 = 6，不是缺省 0 ⇒ 自动更新会在窗口里自己动订阅）、拨号前 `nrpt=0`、无 `ClashUWP` 残留适配器、默认路由只在 WLAN、收工前确认没有自动重拨。

设置（同一份部署可切，不必重装）：`selfSplitTunnel=3`、`filterApps=` 一个**Win32** 目标（判据环境里最干净的是 `path:C:\Windows\System32\curl.exe`）、**`filterProtocol=tcp`**（单协议，先把变量数压到一）。

读数（三格，缺一不可）：
- 判据行 `arm=3 … filters=N plan=N`：两列**必须相等**，不等 ⇒ 装配层就没吃下形状，后面读数全废。
- `dataface-plugin.txt` 的 `Encapsulated` 是否回到工作态（对照臂 11923）。
- `FlowAppId present=` 是否**第一次出现第三方**身份（`present=` 里出现非本包 PFN/path）。

判读：回来了 ⇒ Docs/78 §12.10 的"第三臂判死"降级为"下发形状错误"，重开条件改写；不回来 ⇒ §2.10 第 1 条不外推到 AppContainer，官方 trafficFilter 这一扇门收口，只剩 Docs/80 §三.4（容器外归因 + 容器内表达）与 §三.3（profile/预配侧 `<TrafficFilter>`，注意它同样吃 `Protocol=None`，顺序不能倒）。

---

## 六 本批已知不闭环的地方

1. **`None` 永不匹配是第三方实测，不是官方明文**。官方只写了"the IP protocol that is allowed" + 没有 Any 档。若真机发现 `None` 其实当"不限"用，本批的缺省抬法与提示措辞都要改写。
2. **空 `*Ranges` 与"未限定"在条文里没有区分**（本仓的处置一直是"不猜"：清单为空就一条不 `Add`）。⇒ 名单里那几条 filter 现在仍是"裸 + 指定协议"，目的地那一格留给 §三.2。
3. **`VpnAppIdType.FilePath` 的规范化/大小写/重解析点无明文** —— 三型身份哪一种真在平台层生效，仍然只有拨号窗口能定。代码接上了不等于结论有了。
4. 本批**未提交**。工作树里 1.0.133 起的全部批次（含 `1.0.139.0`/`.1`/`.2`）都等逐批批准。
5. ★ **新增的一条不闭环（§七.b）**：宿主在 `bridge-start` 那两行之间无声消失，**成因未定**。它和"分流能不能工作"是两件事 —— 在它定性之前，本批既不能说"协议那一格有效"，也不能说"无效"。§九 装上的分步读数就是为这一格准备的，重启后第一个窗口出结果。

---

## 七 真机第一轮（1.0.139.0 已装机；2026-10-30 23:31–23:44，一枪未读完）

装机走既有通道：`uwp-bridge -Build … -Target Publish`（VS msbuild，`ok=True exitCode=0`，
产物 `ClashUWP\AppPackages\ClashUWP_1.0.139.0_x64_Test\ClashUWP_1.0.139.0_x64.msix`）→
新自签证书 `88941BBC…` 不在信任库 ⇒ 用同一 publisher 的已受信证书 `115911B5…` `signtool /fd SHA256` 重签 →
`Add-AppxPackage -ForceApplicationShutdown` → 回读 `8B8CC4F4.ClashUWP 1.0.139.0`，`doctor` 六阶段除"空闲态内核未起"外全 PASS。

`settings.txt` 加四行（备份 `settings.txt.proto139.bak`，现场副本 `settings.txt.proto139.live`）：
`selfSplitTunnel=3`、`filterApps=path:C:\Windows\System32\curl.exe:split`、`filterProtocol=tcp`、`panelMultiEntry=1`
（最后一行是 Docs/78 §12.10a 那条闸：不加就把订阅 id 静默归零、拨到被封的基础 profile）。
拨号前判据环境：默认路由只在 WLAN(ifIdx=22)、无 `Meta` wintun 抢路由、`rasdial` 无连接。

### a. 第一格成立：装配吃了新形状

```
23:31:56.475 pid=13092 plugin I filter arm=3 pfn=8B8CC4F4.ClashUWP_4tjvwvefxrz66
  AllowInbound=True AllowOutbound=True filters=2
  apps=[path:C:\Windows\System32\curl.exe:split] proto=[tcp] plan=2
  remAddr=[(空)] remPort=[(空)] locAddr=[(空)] locPort=[(空)] claims=[(空)]
```

`filters=2 == plan=2`（本包 1 + 名单 1 应用 × 1 协议），`proto=[tcp]` 真的写进去了，四个 range 仍是 `(空)` 且本包那条没被收窄 ⇒ **§五 三格里的第一格过关**。

### b. 但会话在桥启动那一步断了 —— 这是本轮的新失败形态，不是原判据

同一 pid 的后续：`23:31:57.833 session L3 隧道接口已建立 … outer=192.0.2.1:9 mtu=1400` →
`23:31:57.851 bridge-start arm=2 设 SKIP_SYSTEM_IPV6_CHECK=1` —— **到此为止**。
1.0.138.4 同位置下一行是 `bridge-start clash_bridge_start 返回 rc=0 用时=241ms`，本轮没有；
`pid=13092` 在 `app.log` 里只有"app 启动"一行，进程随后消失，`Get-VpnConnection` 空、`rasdial` 无连接、默认路由回到 WLAN。
**没有 WER/AppCrash/RasClient 错误事件**（23:31 窗口内 RasClient 只有 20221–20225 正常连上那一组）。
⇒ 这**不是 filter 生效后的行为差异**，而是承载内核的宿主在 `clash_bridge_start` 里没了 ——
`Encapsulated` / `FlowAppId present=` 两格因此**没读到**，§五 的判据本轮未成立。

对照必须记住的形状差：1.0.138.4 那次 arm=3 是 `filterProto=none`、桥起得来、会话活满 300 s（Docs/78 §12.10 B 段）；
本轮唯一改动就是协议那一格从"整份标量 none"变成"名单那条显式 tcp"。
⇒ 所以第一嫌疑是**"显式协议 + 空目的地列表"这一组合把宿主打死**，而不是分流终于开始工作。
**这一句是假设，不是结论** —— 定性要么等桥那行的实物，要么跑 §八 的拆格。

### c. 现场清理（已核）

| 项 | 读数 |
|---|---|
| `Get-DnsClientNrptRule` | **0** |
| `rasdial` | No connections（无平台 autoprofile 活连接） |
| 非 Up 的 `ClashUWP/Meta/本地连接 2` 接口 | 无残留 Up；`本地连接 2`(Wintun) 仍 Disconnected |
| 默认路由 | ifIdx=22 WLAN / 192.168.0.1 一条 |
| 直连可达 | `223.5.5.5:443` TCP **True**（整机网络正常） |
| 自动重拨 | `Get-Process ClashUWP` = **0**（前台/宿主都不在，没有会自己重拨的东西） |
| `settings.txt` | ★ 收工时先回滚到 `.proto139.bak`（四行测试开关撤走），**随后为"重启后补读"又按 `.proto139.live` 原样放回** ⇒ 现在这四行**在机上**（`selfSplitTunnel=3` / `filterApps=path:C:\Windows\System32\curl.exe:split` / `filterProtocol=tcp` / `panelMultiEntry=1`，末四行）。见 §九。 |

### d. 顺带买到一条一手证伪

拨号被拒后依次试过：杀全部 `ClashUWP` 进程、`clashuwp-cli disconnect`、`--force recreate`（删旧建新+订阅条目对账全 Ok、
`prune 幽灵 profile：删 0 / 留 0`）、**提权重启 `RasMan`** —— 四条之后 `connect` 仍回 `AlreadyConnected`（换订阅 profile 回 `Other`）。
⇒ **[[project-profile-status-read-poisoning]] 里"重启 Rasman/RasAuto 未真验伪"那一格，本轮已被一手验伪**：
RasMan 重启后状态 Running，但 transport 占用没解开（与"原始码 4328=rasman transport 占用 ⇒ 只剩重启/打 KB5127648"一致）。

---

## 八 下一枪怎么拆（本轮没读到的两格，别再叠变量）

b 段那个宿主消失点让 §五 的三格只成了第一格，所以剩下的是**先证"协议那一格会不会打死桥"，再证分流**。一次只动一格：

1. **8-1（拆协议格）**：同一 1.0.139.0、同样 `selfSplitTunnel=3` + 同一条 `filterApps`，只把 `filterProtocol` 改回 `none`
   （= 复刻 1.0.138.4 那轮的形状，`plan=2/filters=2` 不变）。
   桥起得来（`clash_bridge_start 返回 rc=0`）⇒ b 段是"显式协议"这一格引发的，属新缺陷，与分流是否工作无关；
   桥照样不起 ⇒ 是 1.0.139.0 装机/桥自身的问题，与本批无关，回去查 `StartMihomoBridge`（[[project-startmihomo-bridge-silent-failure]]）。
2. **8-2（拆目的地格，Docs/80 §三.2）**：只有在 8-1 里"显式 tcp 会打死桥"成立之后才有意义 —— 给名单那条补
   `filterRemoteAddresses`（本包那条仍 `Unrestricted`，靠 `Filter.Unrestricted` 已经拆开，不会连带收窄）。
3. **8-3**：两格都活，才回到 §五 那三格读数（`Encapsulated` 对 11923、`FlowAppId present=` 是否第一次出第三方）。

前置同 §五，另外**这台机现在处在 `AlreadyConnected` 僵尸态**（§八 之前必须先在**无会话时刻**动 profile，
见 [[project-profile-status-read-poisoning]] §七.3），解法只剩重启或打 KB5127648。
★ 现场口径已按 §九 更正：重启**前**四行测试开关是**留在机上的**（不是"已回滚"），
`nrpt=0`、`rasdial` 无连接、默认路由只在 WLAN、`Get-Process ClashUWP`=0 四项已核，重启后不必再清。

---

## 九 重启前先补的那一格：分步出声（装机 build = **1.0.139.2**，`.1` 是同一批的半成品，未提交）

§七.b 的读数缺口很具体：宿主 pid=13092 的最后一行是 `bridge-start … 设 SKIP_SYSTEM_IPV6_CHECK=1`，
下一行应该是 `bridge-start 本进程首次启动桥 …`（健康轮里两行相隔 &lt;1 s）。
**这两行之间恰好三段，而三段原本一行都不出声** ⇒ "崩在哪一段"这件事本轮无法归因，
只剩 §七.b 那句"显式协议 + 空目的地列表"的假设。用户选定顺序是"先补分步日志再重启"，本批就只补读数，不改任何行为。

### 〇'' 先记一条我自己写错的话（`.1` 的教训，别让它留在文档里当依据）

`.1` 装机时我在注释与 §九.二 里写了"`RollingLog` 每行写完立刻 Flush ⇒ 硬死进程吞不掉已经落盘的进线"。
**这句是错的**，而且是没读实现就写下的（[[feedback-code-review-before-fix]] 点的就是这个）。现读 `RollingLog.cs`：
- 类注释自己写着（`:24-30`）"调用方永不阻塞：只做一次入队"、"★ 单工作线程落盘，**每批最多 64 行、最长 200 ms 强制 Flush**，
  进程被平台直接杀掉时的损失窗口 ≤ 200 ms（刻意取舍：换成每行同步刷盘就是把磁盘延迟挂到 VPN 线程旁边）"；
- `Write` → `Enqueue`（`:121`），`WorkerLoop` 的 `TryTake(first, WakeEveryMs=200)` + `BatchMax=64`（`:250-269`），
  落盘那一步才 `fs.Flush(true)`（`:325`，到磁盘、不只到 OS 缓存）。
⇒ 三段之间只隔几毫秒，**硬死时这一批很可能整批没落盘**，进线和出行一起丢 —— 那 §九 这批日志就白加，
读到的还是 §七.b 那个"两行之间什么都没有"。⇒ `.2` 修的是这件事：**每条进线后面跟一次 `RollingLog.Flush(30)`**。

代价写明白，因为它确实违反了一条既有口径：`Flush` 的注释说"**不要**在平台同步回调里调（那是把磁盘延迟接进 VPN 线程）"，
而 `StartMihomoBridge` 正是被 `public void Connect(VpnChannel)` 同步调下去的（调用点 `:1232`，方法体 `:2635` 起）。
选它的理由：同一个 `Connect` 里本来就有阻塞等待 —— transport `ConnectAsync` **等 3 s**（`:926`）、
`clash_bridge_start` **等 20 s**（`:2798`），30 ms ×4 不是新的阻塞形状；
且这四行读数**只用于读数**，分支、顺序、参数一个字没动。★ 若用户认为这 120 ms 也不能要，
退回办法就一句：把四处 `RollingLog.Flush(30)` 删掉，其余照旧（归因表退化成"进线也可能丢"）。

### 一 动了什么（`ClashVpnPlugin.cs`，三进三出 + 四条落盘等待 + 一个格式化助手）

| 段 | 位置 | 加的行 | 这段为什么会杀人 |
|---|---|---|---|
| A | `StartMihomoBridge` 里 IPv6 档 0/1→2 的停桥重建判断（`if (s_bridgeResident && Ipv6>=2 && !s_bridgeKernelV6)`，内含 `clash_bridge_stop()` 原生调用） | `bridge-step step=A 进 停桥重建判断 resident=… arm=… kernelV6=…` | 只有 `resident=1` 才可能真调原生 `clash_bridge_stop`；三个位一起印，顺带回答"这一轮到底是不是常驻" |
| B | `int drained = DrainBridgeQueue();` | `step=B 进 排空回程队列（原生 clash_bridge_get_packet 循环）` / `step=B 出 drained=… 用时=…ms` | **头号嫌疑**：`DrainBridgeQueue` 是对 `clash_bridge.dll` 的 P/Invoke 循环（`clash_bridge_get_packet` ×4096 次），托管侧 `catch {}` 兜不住原生 AV |
| C | `bool configChanged = Fingerprint(config) != …` | `step=C 进 配置指纹 len=…` / `step=C 出 changed=… 走全量启动=…` | 纯托管、不可能打死进程 —— 它的作用是**证明"过了 B"**，把窗口从"两行之间"收到"一段之内" |
| — | 既有的 `本进程首次启动桥 …` 之后 | 不新增行，只补一次 `Flush(30)` | "死在 `clash_bridge_start` 里面"是 §七.b 的另一半假设，这一行是它的前一行，不落盘就分不开"崩在 Start 里"与"崩在 Start 前" |

另收一处同族纪律：新增 `B01(bool)`（`1`/`0`）作布尔读数的唯一写法。日志里同一格"真=1 假=0"
原本散在多行，两处一旦不一致，同一个位在不同行会印成两种形状（1.0.132/1.0.133 那条"判定规则不许写两遍"的同一族）。
★ `B01` **只用于读数**，不参与任何判断。

刻意不动的三件：① 判据行（`filter arm=…`）一个字没改；② 既有行的通道名、字段顺序、正文无换行——
`RollingLog` 的行格式是哨兵 logtail 的机器契约；③ 每段只在**连接这一次**里出两行，不是热路径。
新通道 `bridge-step` 不喂 logtail 的机器判据（`logtail` 是纯尾部打印、`DiagnoseKernelAsync` 只取末 20 行原文），
加通道不会打断任何既有读法。

### 二 归因表（进线已保证落盘，所以"缺哪一行"是可信读数）

前提就是 §九.〇'' 那四条 `Flush(30)`：每条**进**行先落盘（`fs.Flush(true)` 到磁盘），再进那三段里可能打死宿主的调用。
硬死（原生 AV 直接终结进程）之后，磁盘上一定留着"走到过的那一步的进线"。⇒ 归因表闭合：

| 磁盘上最后一行 | 结论 |
|---|---|
| 只有 `bridge-start 设 SKIP_SYSTEM_IPV6_CHECK`，`step=A 进` 都没有 | 死在 A 进线**之前**（那一行日志自身的写入 / `Environment.GetEnvironmentVariable` 那一段）—— §七.b 原本是这一格，现在被单独切出来了 |
| `step=A 进 …resident=1` 之后什么都没有 | 死在 A 段：`clash_bridge_stop()` 原生调用（`resident=0` 时这一段根本不调它 ⇒ 那就只能是"进线之间的别的东西"） |
| `step=B 进` 有、`step=B 出` 没有 | **死在原生 `clash_bridge_get_packet` 循环里**（头号嫌疑）；`出` 带 `用时=…ms`，即使活着也能看出它慢不慢 |
| `step=B 出` 有、`step=C 进` 没有 | 两行之间的托管缝隙（`Stopwatch`/格式化），基本不可能 ⇒ 真出现就查日志本身 |
| `step=C 进` 有、`step=C 出` 没有 | 死在 `Fingerprint(config)`（纯托管 ⇒ 真出现说明是 CLR/内存问题，不是我们的分支） |
| `step=C 出 走全量启动=1` 有、`本进程首次启动桥` 没有 | 那行的**生成**就是问题（`mmdbDir` 取值 / `_config.Mtu` 段） |
| `step=C 出 走全量启动=0` | 压根没进 `if (!s_bridgeResident)` ⇒ 不该有 `本进程首次启动桥`；这一格原本只能猜，现在 `走全量启动=` 直接把它变成读数 |
| `本进程首次启动桥` 有、`clash_bridge_start 返回 rc=` 没有 | 死/卡在 `clash_bridge_start` 里面（§七.b 的另一半假设），与 A/B/C 三段无关 |

★ 反过来也要能读：**六行全在、会话仍没起来** ⇒ 崩不在这里，回查 [[project-startmihomo-bridge-silent-failure]] 与平台侧（`rasdial`/RasClient/WER）。

### 三 离线与构建证据

- `Tools\run-offline-tests.cmd` → **610 PASS / ALL OFFLINE TESTS PASSED**（`.1` 与 `.2` 各跑一遍，条数相同）。
  ★ 这批**没有新增夹具**：三段在 `StartMihomoBridge` 内部，依赖 P/Invoke 与进程级静态位，离线夹具造不出这段；
  610 条是**反向证据**（纯加读数不该动任何既有判据），不是新行为的证据。
- 主工程 `-t:Rebuild`（VS 18 MSBuild，x64，`-v:n` 全量）：Debug **0 个警告 / 0 个错误**、Release **0 个警告 / 0 个错误**
  （`artifacts\build-{debug,release}-1391.log`）。`ClashUWP.Cli` 未被这批触碰。
- 装机（**`.2` 才是最终在机上的那一版**；`.1` 装过但没拨过，被本节 〇'' 那条发现顶掉）：
  `uwp-bridge -Build … -Target Publish` → `AppPackages\ClashUWP_1.0.139.2_x64_Test\…msix` →
  受信证书 `115911B5ABE6C20601F4FB5A1BF2FAB4F8BA2A80` `signtool /fd SHA256` 重签 →
  `Add-AppxPackage -ForceApplicationShutdown` 退出 0 → 回读 `8B8CC4F4.ClashUWP` = **1.0.139.2**，
  包内 `ClashUWP.dll` 时间戳 10-31 00:44（晚于源码，不是旧二进制）。
  ★ 中间撞到一条**机器级阻塞**（不是代码问题，记下来因为它是真的会复发的坑）：`.2` 第一次打包报
  `MakeAppx : error : 0x80070070`（磁盘已满）—— D: 只剩 **35 MB**，本仓自己占 **9.9 GB**
  （`bin\x64\Release` 3.8 GB、`AppPackages\*_Test` 2.6 GB、`AppPackages\*.msixupload` 1.7 GB）。
  经用户选择"**删旧 msixupload**"后：删掉 `AppPackages\` 下 33 个 `*_Test` 之外的 `.msixupload` 上传包
  （最早只到 **1.0.116.0**，目录里**根本没有 1.0.90/1.0.91 那份** ⇒ 我当时给的选项前提写错了，如实记下；
  进审的 1.0.91 早在 Partner Center 那边，本地这份从来不是它），保留最新 `1.0.139.1` 一份 ⇒ 腾出 **1.7 GB** ⇒
  重跑打包 `PackageSuccessfullyCreated`。★ 全程**没动任何 `*_Test` 侧发包、没动 Docs/Tools、没解注册任何包**。
  ★ 顺带一条与本轮无关的现场事实：记忆里的外发演示包目录 `D:\fluentapps\share\ClashUWP-demo-1.0.91\` 现在**不存在**
  （`D:\fluentapps\` 下只剩 `local-nuget`、`repos`）。不是我这次删的（删除循环的当前目录就在 `AppPackages\` 里，
  且只匹配 `*.msixupload`），但下次要外发得重新生成。
- 装机前判据环境：`Get-Process *ClashUWP*` 空、`Get-VpnConnection -AllUserConnection` 空、`Get-DnsClientNrptRule` **0**、默认路由 **1** 条。

### 四 重启后的两枪（顺序已更正：**先 `none`，后 `tcp`**）

★ 本节原来的顺序（tcp 先）是错的，被用户点破「**又在制造僵尸条目**」。机制要说清：
僵尸条目 = rasman 按**连接名**记的 transport 占用（Win32 4328，KB2826164；杀宿主 / `rasdial /d` / 删旧建新 / 提权重启 RasMan 四条出口全实测无效），
而它的**诞生时刻之一就是宿主在 `Connect` 中途死掉** —— §七.b 那一枪正是这样把这台机打进 `AlreadyConnected` 的。
`filterProtocol=tcp` + 空目的地那一格是**已经实测打死过一次宿主**的形状，把它排在重启后第一枪 =
明知可能再造一个僵尸、再吃一次重启，还要拿刚重启干净的窗口去赌 ⇒ 挪到第二位，代价写在脸上。

1. **窗口一（`filterProtocol=none`，复刻 138.4 那轮的形状）** —— 新增僵尸风险为零（那一轮桥起得来、会话活满 300 s、`watchdog-stop 平台回调 Disconnect` 拆干净）。一次买三件：
   - `bridge-step` 六行**应当全在** ⇒ 这才是对 `.2` 这批日志**自身**的验收。★ 验证"分步读数落不落盘"必须在一枪不会打死桥的形状上做，
     否则读不到行时永远分不清"日志没落盘"还是"进程在半路没了"。
   - `filter arm=3 … filters=2 plan=2` 照旧该相等（装配格）。
   - `本进程首次启动桥` + `clash_bridge_start 返回 rc=0` 都在 ⇒ 建立"桥正常"的行距基线，下一枪才有对照。
   ★ 若 none 这一轮桥照样不起 ⇒ §八 8-1 的第二支**提前成立**（与协议那一格无关，回查 [[project-startmihomo-bridge-silent-failure]]），
   **tcp 那一枪从此不用再放**，僵尸不再增加。
2. **窗口二（只把 `filterProtocol` 改回 `tcp`）** —— 这一枪的目的就是复现"打死宿主"，**明写代价：可能再造一个僵尸条目、再要用户重启一次**。
   放第二位才划算：手里有窗口一的六行基线，缺哪一行直接查 §九.二 的归因表，而不是像 §七.b 那样在黑暗里崩。
   ★ 这一轮的读数是"崩在哪一段"，**不指望**分流那两格（`Encapsulated` / `FlowAppId present=`）。
3. 之后才是 8-2（目的地格）与 8-3（`Encapsulated` 对基线 11923、`FlowAppId present=` 第一次出第三方身份）。

★ 把"哪一步会制造僵尸"和"哪一步不会"分开，别再混着自责：**装包这一步本轮没有制造僵尸**（现读证据：装机前后 `rasdial`= **No connections**、
`Get-Process *ClashUWP*` = **0**、`Get-DnsClientNrptRule` = **0**，且 `LocalState\rasphone.pbk` 的 mtime 仍是 **10-30 23:37**
= §七.d 那轮 `--force recreate` 写的，`.2` 装机（00:44）一个条目都没碰）。
会制造僵尸的是**拨号那一枪在半途打死宿主**，以及既有那条硬规矩「活动会话期间不许杀进程装包 / Add·Update 条目」
（见 [[project-profile-status-read-poisoning]]：1.0.101 的 `ProveStoreWriteSafeAsync` 写入闸就是为它设的）。

★ 前置照旧要读的那一行：本机 `subAutoHours=6`（不是缺省 0）⇒ 窗口里自动更新可能自己动订阅，
配置一变就走热重载，给"崩在哪一段"叠一个变量。若窗口一读数含糊，先按 `.proto139.bak` 之外再钉一次
（临时把 `subAutoHours` 也写 `0`）再说，别把两件事一次读。


