# 86 · CLI 补读写两侧：IPv6 档位 / DNS 覆盖 / 应用分流名单（主应用 1.0.141 → 1.0.142，CLI 1.0.6 → 1.0.7）

> 触发：Docs/85 把"说真话"那一半收完（版本、口径、`--json`、退出码、前缀坑），
> 结论里还留着一条**功能面**的缺口 —— 命令表只有读侧和"运行态"，三处**只有界面一个入口**的设置，
> 命令行侧连读都读不到，写更不用说。用户给的范围逐字是：
> **「补读写两侧（state 级，不碰隧道）」**，并明确"要 reload 才影响正在跑的内核"必须说出来。
>
> 这一批因此只动两张表和三个模型的面：**不新增碰隧道的命令、不改界面行为、不发任何写命令到真机**。

---

## 1. 补的是哪三个面（改动前它们只有界面一个入口）

| 面 | 判定的权威模型（唯一真值表） | 唯一写入口 | 改动前命令表里有什么 |
| --- | --- | --- | --- |
| 隧道 IPv6 档位（0/1/2） | `LocalSettings.ParseIpv6Arm`（`ClashUWP/Vpn/LocalSettings.cs:605`，区间常量 `Ipv6ArmMin/Max` 在 `:585/:587`） | `ProfileGate.SetIpv6ArmAsync`（`Backend/ProfileGate.cs:179`）→ `AppSettings.SetIpv6ArmAsync`（`Backend/AppSettings.cs:278`） | 一条都没有 —— 只有界面上那三枚按钮（`Frontend/MainComponent.cs:1168`） |
| DNS 覆盖（`dns-config.txt`） | `DnsConfig.Validate`（`Vpn/DnsConfig.cs:235`）+ `Parse`（`:173`），白名单键 `DnsConfig.Keys`（`:76`） | `DnsConfigStore.SaveAsync`（`Backend/DnsConfigStore.cs:61`） | 一条都没有 |
| 应用分流名单（`split-apps.txt`） | `AppSplit.Parse`（`Vpn/AppSplit.cs:130`），去向 `AllowedTargets`（`:114`） | `AppSplitStore.SaveAsync`（`Backend/AppSplitStore.cs:113`） | 只有读：`appsplit`（`:319`）、`appsplit-probe` |

三处共同点：**插件每次 `Connect` 现读、热重载时再读一次**，所以"改文件"和"改正在跑的东西"是两件事 ——
这正是命令侧必须把生效边界写进原文的理由，而不是等人去踩。

---

## 2. 三条共同纪律（八条命令都照这三条写）

| 纪律 | 为什么 | 落到哪 |
| --- | --- | --- |
| ① 判定只经各自的权威模型，本文件不重写一套 | 两份真值表早晚漂，漂了 CLI 会拦掉合法命令（口径同 Docs/85 §1 第二格） | `ParseIpv6Arm` / `DnsConfig.Validate` / `AppSplit.Parse` 是八条里唯一的判定来源 |
| ② 拒绝时说"未写入"，并且**真的**什么都不写 | 把越界值悄悄归一成默认档再落盘 = 命令方以为改了 A 档、实际改了 B 档 | `ipv6 7` 不写（读侧的 `NormalizeIpv6Arm`（`AppSettings.cs:258`）会压成默认档，那是**读侧**口径，写侧不照抄）；`dns-set` 白名单外不写；同名进程 `appsplit-add` 不写 |
| ③ 写完**不自动热重载** | "正在跑的隧道/内核配置"不是设置项的权限（同 `ProfileGate` 那条"改档不顺带重连"） | 每条写命令末尾统一挂 `SettingsReloadTail`（`DebugCommandLoop.cs:367`），只指路、不代做 |

---

## 3. 八条命令的语义与边界

全部 `Danger.State`、全部**不要 `--force`**（逐条核对过：只落 `LocalState` 的文本文件，不建/删系统 VPN profile、不拨号、不断线 —— 对比 `connect/disconnect/recreate/subuse` 那四条 `tunnel`）。

| 命令 | 参数口径 | 做什么 | 生效边界（原文里都写着） |
| --- | --- | --- | --- |
| `ipv6` | 无参=读 | 回磁盘档位（经 `ParseIpv6Arm`）+ `settings.txt` 那一行原文 + 前台内存现值 + 三档语义 | 只读 |
| `ipv6 <0\|1\|2>` | 越界/非整数当场拒 | `ProfileGate.SetIpv6ArmAsync`：追加一行 `settings.txt` + 同时改 `AppSettings.Ipv6Arm` 与 `LocalSettings.Ipv6` 两份现值 | 换隧道的 v6 地址与 include 路由要**断开再连**（`StartWithTrafficFilter` 一次定死）；`reload` 只换内核配置那一半 |
| `dns` | 无参 | 有效 N 项 / 被拒 M 行 / 总闸 `dnsConfig` 开没开（带 `settings.txt` 原值）/ 逐条现值 / 上一条会话 `Dns=` 快照 / 白名单键 | 只读 |
| `dns-set <key> <value>` | 第一个空格切键，其余整段算值（值可带逗号） | `DnsConfig.Validate` 过关才写；同名项替换；`ToText()` → `DnsConfigStore.SaveAsync` | 不自动 reload |
| `dns-del <key>` | 键小写归一 | 没有该项 ⇒ "未写入"；有 ⇒ 移除后整份重写 | 同上 |
| `dns-clear` | 无参 | 本来就空 ⇒ **不写文件**；否则写一份只有说明头的文件 | 同上 |
| `appsplit-add <name\|path> <标识> [DIRECT\|REJECT]` | 末词恰为 `DIRECT/REJECT` 才当去向，中间整段算标识（全路径可带空格）；缺省 `DIRECT` | 拼成 `kind\|标识\|去向` 交给 `AppSplit.Parse` 单源校验；同名进程已有规则 ⇒ 当场拒 | 同上 |
| `appsplit-del <标识>` | 大小写不敏感 | 命中几条删几条（同名多条正是 `add` 拒绝留下的历史文件） | 同上 |
| `appsplit-clear` | 无参 | 空名单 ⇒ 不写文件；否则回"清空 N 条" | 同上 |

两处只有读命令侧才说得出的东西：
- **磁盘档位 ≠ 前台内存现值**时，回显里直接给出对齐动作 `发一次 ipv6 <磁盘档>`（写的值与磁盘相同，只等于把内存现值钉回磁盘口径）—— 纯读命令不对齐任何东西，这句是本批自查时改掉的（原先写的是"跑一次本命令不带参即可"）。
- **总闸 `dnsConfig=0` 时整个文件不读**，此时"配了没生效"是设计行为而不是故障 ⇒ `dns` 把这一格和 `settings.txt` 原值一起报出来，否则读命令的人会拿一份正确的覆盖清单去查一个被闸掐死的开关。

---

## 4. 收成单一来源的地方（本批真正的"修"，不只是"加"）

| 项 | 改动 |
| --- | --- |
| 档位短名 | `LocalSettings.Ipv6ArmShort`（`Vpn/LocalSettings.cs:627`）新增；界面那份 `MainComponent.Ipv6ArmShort`（`Frontend/MainComponent.cs:1177`）改为**委托**它 ⇒ 按钮文案与命令回显同一个来源，不再两份名字 |
| DNS 总闸键名 | `LocalSettings.DnsConfigKey`（`:927`）新增，`LocalSettings.Load()` 里的字面量 `"dnsConfig"` 换成它，`dns` 命令也读它 |
| 生效说明 | `SettingsReloadTail`（`DebugCommandLoop.cs:367`）一处措辞、六个写出口共用。它**只**补命令行侧那个名字叫 `reload` 的指路，不复述两个 `SaveAsync` 已经说过的"断开再连或热重载都生效"—— 两处各写一遍就是漂 |
| 整份重写代价 | `RewrittenNote`（`:562`）一处、六出口共用 |
| 被拒原文的消失 | `DroppedRejectedNote`（`:575`）：`DnsConfig.ToText()`（`Vpn/DnsConfig.cs:368`）与 `AppSplit.ToText()`（`Vpn/AppSplit.cs:182`）都**只写通过校验的条目** ⇒ 文件里原本被拒的那几行在这次落盘后消失。它们本来就不会进内核配置，但"删掉了我的脏原文"不能从"已存 N 项"里推出来，所以单独出声；本来就没写过文件的分支（`dns-clear`/`appsplit-clear` 撞上"规则为空但有畸形行"）明说"原样留着没动"。放命令侧而不是 `SaveAsync` 里，是因为 `AppSplitStore.SaveAsync` 的返回从**重写后的回读**算出（回读必然 0 条被拒），它看不见掉了多少 |
| CLI 不抄 DNS 白名单 | `CommandCatalog.cs:381-384` 记了理由：白名单权威是 `DnsConfig.Keys`，名单外的键由**服务端**用它自己那份拒绝 ⇒ 两边永远漂不出"CLI 拦掉一条合法命令"。顺带把 `dns-set` 说明里手抄的"那 14 个白名单键"改成"先跑 dns 看服务端那份"（数字也是抄的，加一个键就谎报） |

---

## 5. 匹配口径：八条都不进前缀族

服务端 `bind/mode/delay/select/connections/logtail/reload/profiles/sub*` 用 `StartsWith`（Docs/85 §1 那条会**改变动作**的坑）。新八臂一律写成 `c == "x" || c.StartsWith("x ")` 或直接整词（`DebugCommandLoop.cs:148-164`）：
- 名字多打一个字母 ⇒ 落 `default`，只是"未知命令"，不会把 `dns-setx foo=1` 执行成 `dns-set`；
- `appsplit` 与 `appsplit-probe` 本来就是**整词**匹配 ⇒ `appsplit-add …` 不会被前面那臂吃掉（这点必须核对：它们在 switch 里排在前面）；
- CLI 侧 `PrefixMatched`（`CommandCatalog.cs:167`）**没加**新条目，`--commands --json` 里八条全是 `match=exact`、`needsForce=false`（实测见 §6）。

---

## 6. 实测

### 6.1 编译与离线夹具（本机，2026-11-03）

| 项 | 结果 |
| --- | --- |
| `dotnet build ClashUWP -c Debug -p:Platform=x64` | **0 警告 0 错误** |
| `dotnet build ClashUWP -c Release -p:Platform=x64` | **0 警告 0 错误** |
| `dotnet build ClashUWP.Cli -c Release` | **0 警告 0 错误** |
| `Tools/DnsConfigTest` | `ALL PASS`（含 1.0.133 那批"字段初值 == 默认常量 20 格全表"，新增的 `DnsConfigKey` 没打破它） |
| `Tools/YamlShapeTest` | `ALL OFFLINE TESTS PASSED` |

### 6.2 机器可读表与本地闸门（未打包 CLI 1.0.7）

`--commands --json`：`version=1.0.7 commands=33 meta=7`；八条逐条 ——
`dns danger=read`，`ipv6 / dns-set / dns-del / dns-clear / appsplit-add / appsplit-del / appsplit-clear danger=state`，
全部 `match=exact`、`needsForce=false`，参数列与 §3 逐字一致。

本地拦下（**全部 exit=4，一条都没下发**）：

| 输入 | 拒因（原文摘录） |
| --- | --- |
| `ipv6 7` / `ipv6 -1` / `ipv6 two` | `ipv6 只接受 0 / 1 / 2，或不带参只读，收到"7"。服务端对越界值同样当场拒（不悄悄归一成默认档）—— 拦在这里省一个来回` |
| `dns-set nameserver`（缺值） | `dns-set 需要键和值两段…白名单键与逐键要求先跑一次 dns 看` |
| `dns-del` / `appsplit-del`（零参） | `…需要参数：…先跑 dns/appsplit 抄确切名字` |
| `appsplit-add name`（只一段） | `appsplit-add 至少要有 kind 和标识两段…（带空格的全路径原样写、不要加引号，引号会进名单）` |
| `dns-clear foo`（零参命令带参） | `「dns-clear」不接受参数，收到的是"foo"。服务端按整行原文匹配命令名，多带的词会让它变成未知命令` |
| `dns-setx foo=1` / `ipv6x 1`（未登记名） | `未登记…最接近的命令：dns-set` / `最接近的命令：ipv6`，`已被本地拦下：没有把这条发出去` |

### 6.3 打给**已装的 1.0.141**（只发只读，取证用）

| 项 | 结果 | 读数 |
| --- | --- | --- |
| `clashuwp-cli ipv6` | `未知命令: ipv6（支持 status/connect …/reload [配置绝对路径]；★ 已无 watchdog-off）`，**exit=0** | 新命令在主应用旧版本上不存在 ⇒ **写侧八臂要端到端验必须重装主应用**；`exit=0` 恰是 Docs/85 §1 第四格那条"0=服务端已应答，不等于动作成功"的形状 |
| `clashuwp-cli dns` | 同上，**exit=0** | 同上 |
| `clashuwp-cli appsplit` | `名单条目=0 畸形=0（空名单：下次连接不改 rules）… 注入=无名单，rules 未动 插件宿主归因探针=(未跑)`，**exit=0** | 既有的读侧命令未被这批改动打破 |

★ 顺带一格**订正**：1.0.141 那句"未知命令（支持 …）"的自述清单里**连 `appsplit` / `appsplit-probe` 都没列**（`appsplit` 明明能跑）——
即服务端自己那份说明书也漏了两条已有命令。`DebugCommandLoop.cs:240` 的这条长串在本批补齐（含新八条），
`Docs/13 §3` 里那份手抄名单同步改成指向单一来源。

---

## 7. 明确没做的

1. **装机复验没做**。写侧八臂只过了编译与读码；要端到端验必须重装主应用 `1.0.142.0`，
   而 `doctor` 阶段 5 现读显示 `ClashUWP (基础)` profile **状态=Connected**（隧道正在跑）——
   原地升级会动到用户本机的可用网络，按纪律（memory「Never hog the machine's network」）这一步**等用户点头**。
2. **CLI 的 1.0.7.0 包还没打、也没装**：装了也只能对旧主应用失败，与主应用一起装才有意义。
   清单版本已就位（`ClashUWP.Cli/Package.appxmanifest` = `1.0.7.0`、`ClashUWP/Package.appxmanifest:48` = `1.0.142.0`）。
3. **一条写命令都没发过真机**。`ipv6`/`dns-set`/`appsplit-add` 落的都是本机在用的 `settings.txt`、
   `dns-config.txt`、`split-apps.txt`，按"碰配置的写要逐条指定"的纪律留给用户点。
4. **`dnsConfig` 总闸的写没做**：`dns` 读得出它是 0 还是 1（并把 `settings.txt` 原值一起报），
   但没有"打开/关掉这份文件"的命令 —— 那要动 `settings.txt` 的另一个键，本批范围里没这一条。
5. **界面文案没跟着改**（除了 `Ipv6ArmShort` 那处委托）。界面上"改档要断开再连"那句话还是原样。
6. **`appsplit-add` 不校验进程是否真的存在**：归因那一面是 `appsplit-probe` 的活，
   写命令只保证"这一行能被同一个解析器读回成一条规则"，不保证"内核认得出这个应用"。

---

## 8. 落点清单

| 文件 | 改了什么 |
| --- | --- |
| `ClashUWP/Backend/DebugCommandLoop.cs` | 八臂（`:148-164`）+ 八个 helper（`:387/:415/:446/:481/:515/:539/:593/:648/:679`）+ `ReadSettingsMapAsync`（`:698`，缺文件=空表，不复用 `ReadIfExistsAsync` 的占位串）+ 三段共用文案（`:367/:562/:575`）+ 类头【命令表】与 `default` 的自述清单补齐（`:26-27`、`:240`） |
| `ClashUWP/Vpn/LocalSettings.cs` | `Ipv6ArmShort`（`:627`）、`DnsConfigKey`（`:927`）两处单一来源；`Load()` 里的 `"dnsConfig"` 字面量换成常量 |
| `ClashUWP/Frontend/MainComponent.cs` | `Ipv6ArmShort` 改为委托（`:1177`） |
| `ClashUWP.Cli/CommandCatalog.cs` | `Commands[]` 八条（`:85-105`）+ 六段 `Validate`（`:385-415`）+ `dns-set` 说明去掉手抄的键数 |
| `ClashUWP.Cli/Program.cs` · `ClashUWP.Cli.csproj` · `ClashUWP.Cli/Package.appxmanifest` | `FallbackCliVersion` 与版本 `1.0.7`；表格列宽 `-12 → -14`（`appsplit-clear` 这类名字原来会被截行） |
| `ClashUWP/Package.appxmanifest` | `Version` `1.0.141.0 → 1.0.142.0`（`:48`） |
| `Docs/13` §3 | 手抄命令名单改为指向单一来源，并记 1.0.141 那格漏列 `appsplit` 的订正 |
