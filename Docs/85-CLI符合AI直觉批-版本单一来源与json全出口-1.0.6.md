# 85 · CLI 修到"符合 AI 直觉"（ClashUWP.Cli 1.0.5 → 1.0.6）

> 触发：用户问"本机的 cli 功能齐全吗"，实测之后结论是**通道齐全、说明书不齐全**——
> 命令表 25 条与主应用 `DebugCommandLoop` 逐条对齐（一条不缺），
> 但**读它的人（人和 AI 一样）会被告知错的事实**。这一批只改"说真话"这一件事，
> 不新增碰隧道的命令，也不动主应用。

## 1. 判据：什么叫"符合 AI 直觉"

不是"多加功能"，而是**四条不许骗人的接口约定**：

| 约定 | 1.0.5 的违反形态 |
| --- | --- |
| 报出来的版本 = 装的版本 | `--version` 答 `1.0.2`，包实际是 `1.0.5.0`（现读装机：`Get-AppxPackage ClashUWP.Cli` = 1.0.5.0） |
| 说明书 = 服务端行为 | `help select` 教"第一个空格后全算节点名"，服务端 1.0.75 起是**组名最长前缀匹配**（`ClashUWP/Backend/DebugCommandLoop.cs:108-122`） |
| 开关不吃就不吃，不许静默吞 | `status --json` 把 `--json` **静默忽略**，回一段多行中文让脚本按行猜 |
| 退出码不许冒充"动作成功" | `--help` 写 `0=成功`，而服务端只在**抛异常**时才走 `error` 通道（`ClashUWP/App.cs:221-224` 只回 `out`）⇒ `connect` 失败的正常形态是 **exit=0 + 一段失败原文** |

另有一条**会改变动作**的坑，不只是骗人：服务端对 `bind/mode/delay/select/connections/logtail/reload/profiles/sub*`
用 `StartsWith` 匹配 ⇒ 名字多打一个字母不是"未知命令"，而是**落到另一条命令且参数为空**。
`bindx` 会被当成 `bind` + 空参 ⇒ **清空出站绑卡**。1.0.5 只在未登记名后面淡淡一句"可能拼错了"。

## 2. 六处改动（全部在 `ClashUWP.Cli`，主应用零改动）

| # | 改动 | 落点 |
| --- | --- | --- |
| 1 | 版本收成单一来源：装机态读**自己的包身份** `Package.Current.Id.Version`，手工常量降为未打包直跑的兜底并明说 | `Program.cs` `ReadCliVersion()`（原来那个 `CliVersion = "1.0.2"` 常量删掉） |
| 2 | `select` 口径改对：组名/节点名都可带空格，先最长前缀还原、不中才按第一个空格切；`--help` 的示例同步 | `CommandCatalog.cs` Commands[] + HelpText 例子行 |
| 3 | 前缀族显式化：新增 `PrefixMatched` / `MatchOf` / `PrefixOwner`，`help <命令>` 打印"服务端匹配方式"，`--commands --json` 每条带 `match` | `CommandCatalog.cs` |
| 4 | 本地拦两类零歧义笔误：①未登记名给**最接近的命令**（编辑距离 ≤2）与**撞前缀警告**，明显笔误回 4、纯未见过的名维持 fail-closed 回 7，**都不下发**；②零参命令带参（`status foo`）本地拒 | `Program.cs` `PassThroughAsync` + `CommandCatalog.Validate` |
| 5 | `--json` 覆盖所有可机读出口：任意透传命令 / `list` / `version` / `--commands` / `doctor`（阶段数组）；被闸门拦下时也出 JSON，`exit` + `notes` 就是拒因；`guard` **明确拒绝**并指向 `doctor --target --json` | `Program.cs` + `CommandCatalog.ReplyJson` + `Doctor.cs` `Finish()` |
| 6 | 失败原文可判读：`AppServiceResponseStatus` 不再合并成一句"响应状态异常: Failure"，按 `Failure/ResourceLimitsExceeded/MessageSizeTooLarge/AppUnavailable` 分别给人话与下一步；成员名现读投影元数据为证 | `AppServiceChannel.cs` `StatusHint` |

顺带两处一致性：`--commands`（非 json）与 `--commands --json` 现在**都**含本地元命令段（只给一段就是漂）；
`ExitCodes.PackageNotFound` 与 `Usage` 同码 4 这件事在类型注释里写明（机器要区分得看 `text/notes`）。

## 3. 实测（未打包 Debug 产物，全程只发只读命令）

| 项 | 结果 |
| --- | --- |
| `dotnet build -c Release` / `-c Debug` | 各 **0 警告 0 错误**（CA1416 用 `OperatingSystem.IsWindowsVersionAtLeast(10,0,19041)` 显式闸解决，不留警告记账） |
| `--version` | `clashuwp-cli 1.0.5（未打包直跑，取的是兜底常量；装机态读包身份）` |
| `--commands --json` | JSON 合法：`version=1.0.5 commands=25 meta=7 flags=4 notes=4`；`bind` 那条带 `"match":"prefix"`、`"needsForce":false` |
| `status --json` | `{"cmd":"status","exit":0,"answered":true,"text":"mode=rule \| log-level=debug \| …"}` 单行可 `JSON.parse` |
| `stauts`（笔误） | 回"最接近的命令：status"，**exit=4**，未下发 |
| `bindx`（撞前缀） | 回"★ 撞前缀：服务端对 bind 用 StartsWith …清空出站绑卡"，**exit=4**，未下发 |
| `status foo`（零参带参） | 本地拒，**exit=4**，并给出去掉参数的原话 |
| `connect`（不带 --force） | **exit=7** 原文案不变（闸门行为未改） |
| `guard <目标> --json` | **exit=4** 并说明"它是持续观察的流，每行已是单行 kv；单次判定请用 `doctor --target --json`" |
| `doctor --json` | `exit=0 verdict=ok stages=6 issues=[]`，六阶段结构化 |
| `selftest` | 4 项 PASS 不变 |

### 3.1 装机态复跑（`ClashUWP.Cli_1.0.6.0_x64.msix`，2026-11-03）

同一张表的**装机**复跑 —— 上面那轮跑的是 `bin` 里的 exe，走的是兜底分支；这一轮走应用执行别名，
`Package.Current` 分支第一次真被执行到。全程仍只发只读命令（`status` / `doctor` / `selftest`），
`connect`、`bindx`、`stauts`、`status foo`、`guard --json` 五条都被本地拦下、**未下发**。

| 项 | 装机态结果 |
| --- | --- |
| `Get-AppxPackage ClashUWP.Cli` | `1.0.5.0` → **`1.0.6.0`**，`SignatureKind=Developer`，PFN 仍是 `ClashUWP.Cli_y0tg80em3rma2`（原地升级，未卸载） |
| `--version` | **`clashuwp-cli 1.0.6.0`** —— 不再是兜底常量，且"未打包直跑"那句注解随之消失（这就是本批唯一只有装机才验得到的分支） |
| `--version --json` | `{"cmd":"version","exit":0,"answered":true,"text":"1.0.6.0"}` |
| `--commands --json` | JSON 合法：`version=1.0.6.0 commands=25 meta=7 flags=4 notes=4`；`bind` 带 `match=prefix`/`needsForce=false`/`acceptsArgs=true`；`exitCodes` 含 `answered:0` |
| `status --json` | `{"cmd":"status","exit":0,"answered":true,"text":"mode=rule \| log-level=info \| interface-name=(未绑)"}` 单行可 `JSON.parse` |
| `stauts` / `bindx` / `status foo` | 各 **exit=4**，文案与未打包态逐字一致（含"撞前缀 ⇒ 清空出站绑卡"），均未下发 |
| `connect`（无 --force） | **exit=7**，闸门文案不变 |
| `guard status --json` | **exit=4** 并指向 `doctor --target --json` |
| `doctor --json` | `exit=0 verdict=ok stages=6 issues=[]`（阶段 6 `SKIP`：本批不带 `--target`，不碰数据面） |
| `selftest` | 4 项 PASS（`PackageManager` 枚举 229 个包、`OpenAsync` 不存在包→`AppNotInstalled`） |
| `help select` / `help doctor` | 前者多出一行"服务端匹配：StartsWith"、口径为最长前缀匹配；后者**元命令能答**（1.0.5 答"不在命令表里"） |
| 命令表 vs 服务端现读 | `DebugCommandLoop.ExecuteAsync` 的 case 臂（含 `sub`/`subscription`、`fetch`、`update`、`conn`、`subswitch` 别名）与 CLI 的 25 条**逐条对齐，一条不缺**（主应用 1.0.141） |

**打包配方本轮补验一条**：`winapp package ./ClashUWP.Cli/ClashUWP.Cli.csproj -c Release`（project mode）
**不能用于本工程** —— 它先 AOT 发布成功，随后拒绝：`publishes as an unpackaged app (WindowsPackageType=None),
which has no MSIX manifest to package`。原因在本清单是手写的、工程里没有 msbuild 打包目标，
所以 §5.2（Docs/13）那条 folder mode 路线是**唯一**路线，不是历史习惯。

## 4. 明确没做的（下一批要先定范围）

**只读覆盖 = 全部，写侧覆盖 = 缺口**。这些设置目前只有 UI 一个入口，命令表里没有对应动作，
不是说明书漂，是**功能面本身没接**：

- ★【1.0.142 · Docs/86 已补】IPv6 档位 0/1/2（`AppSettings.SetIpv6ArmAsync`，唯一调用方是 `Frontend/MainComponent.cs` 的档位选择器）
- ★【1.0.142 · Docs/86 已补】DNS 覆盖 `dns-config.txt`（`DnsConfigStore.SaveAsync` 同上）
- ★【1.0.142 · Docs/86 已补】应用分流名单**写入**（`AppSplitStore.SaveAsync`；CLI 的 `appsplit` 按设计只读）
- routes 分流桶（`RouteInclusion` 只在插件里消费）、健康哨兵开关（`watchdog-off` 当年是**刻意删的**，别加回来）
- 订阅自动更新小时数 / autoProbe 开关
- ★【1.0.142 · Docs/86 §7 第 4 格】`settings.txt: dnsConfig` 这个**总闸**本身仍没有写命令（`dns` 读得出它是 0/1）

要补就得同时改服务端 `DebugCommandLoop` + 本表 + 纪律：**碰隧道的不新增**，改配置档位的按 state 级并要求 `reload` 才影响在跑的内核。
⇒ 下一批照这一句做了：八条全部 state 级、判定只经各自权威模型、拒绝即不写、写完不自动 reload（范围逐字见 Docs/86 开头）。

## 5. 装机状态

**已装机**（2026-11-03 01:08）：`ClashUWP.Cli` 版本 1.0.5 → 1.0.6（`csproj <Version>` 与清单 `Identity Version`
两处同步，`FallbackCliVersion` 一并推到 `1.0.6` —— 它只服务未打包直跑那种形态，但仍要跟包同源），
`winapp package` folder mode 出 `ClashUWP.Cli\ClashUWP.Cli_1.0.6.0_x64.msix`（3.18 MB，
`Get-AuthenticodeSignature` = **Valid**，签名证书 `ClashUWP/ClashUWP_TemporaryKey.pfx`，`CN=gold`，
thumbprint `EDF4E8E0…`，与已装 1.0.5.0 同 signer ⇒ 走原地升级），
`powershell.exe -NoProfile -Command "Add-AppxPackage -Path '…\ClashUWP.Cli_1.0.6.0_x64.msix'"` 无输出即成功。

装机态复跑见 §3.1：`--version` 已从"兜底常量 1.0.5"变成 **`clashuwp-cli 1.0.6.0`**，
其余 10 项行为与未打包态逐字一致。

★ 本批**只换 CLI 包**：主应用仍是 `8B8CC4F4.ClashUWP_4tjvwvefxrz66` v1.0.141.0，隧道与订阅未动
（`doctor` 阶段 5 显示当前仍是 `ClashUWP (基础)` profile 已连接，与装机前同一状态）。
