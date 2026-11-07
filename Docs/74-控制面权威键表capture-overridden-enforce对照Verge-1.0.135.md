# 74 · 控制面权威键表：`capture` / `overridden` / `enforce` 整套搬到 C#（1.0.135）

版本：`1.0.135.0`（`Package.appxmanifest` `<Version>`；同版本重装会撞 `0x80073CFB`，只能换号）。
本批**没有建立过 VPN 会话**，没有碰整机网络，没有写过 `debug-cmd.txt`，没有装过机。
前序：Docs/71 §五.1 与 Docs/72 §六.1（这两处记的是"整套 `capture/enforce` 不做"，本批把它兑现并就地订正）、
Docs/73 §一.6（本批关掉的那一格）、Docs/68 §七.2/§七.3、Docs/23 §5.2（覆盖那一路的原文，本批重写）、
Docs/12 §9.4（插件与前台逐字相同的单源契约）、run 25（改坏 YAML 的代价模型）。
官方对照：Clash Verge **现读** `src-tauri/src/enhance/mod.rs`（main 分支，2026-10-29 用 `gh api` 取的当前文件，1913 行）。

---

## 一、结论先写

1. **"这一格最终写什么、谁说了算"现在只有一处定义**：`ClashUWP/Vpn/ConfigAuthority.cs` 的
   `AuthorityPlan.Capture(ipv6Arm, ipv6FakeRange, dns)`。改动前它散在**四处**、**两种写法**（§二）。
2. **三个写手只读表**：顶层 `ApplyTopRows`、块写法 `ApplyRowsToBlock`、行内写法 `TryPatchInline`
   —— 三个方法里**不再出现** `ipv6Arm`／`Inet6FromPool`／`SameV6Pool`／"用户能不能覆盖这一键"的判断。
   分层判据：**改档位、改池子、加一个可覆盖的键 ⇒ 只改这张表**；新第三种 YAML 写法 ⇒ 只多写一个落地器。
3. **对照 Verge 的三态都有了对应物**：`capture`（派生完拍一张表）、`overridden`（`DiscardList` ⇒
   用户写了但表不让写的键，逐条带原因）、`enforce`（两个写手按表把值钉回去）。
   ★ 三条**有意不同**的地方逐条写在 §五，包括"我们没抄的两格"，不是遗漏。
4. **1.0.134 留下的"行内订阅叠不上 `dns-config.txt` 的覆盖"关掉了**：覆盖现在是表里的行
   （`Fold` / `AppendUserOnlyRows`），行内与块写法消费同一批行 ⇒ 夹具直接断言
   **两种写法最终写出的格与值相同**（§六）。
5. **出声面扩大**：块写法的 dns/tun 两支、顶层那一格从"改完不动声色"变成逐格出声；
   tun 段第一次进记账与话术；`applied==0 && 无丢弃` 不再谎报"均未应用"，改说
   `全部 N 项与生效值一致（无需改动）`。措辞骨架仍是 1.0.40 那一套，**换掉的是数的人**。
6. **行为等价性靠"行序钉死"而不是靠肉眼**：新加一条夹具把块写法新建键的落点逐字钉成
   `enhanced-mode,ipv6,fake-ip-range,fake-ip-range6,fake-ip-filter,<订阅原有行>` ——
   这条链正是 1.0.134 之前命令式插入（`enhanced → range → filter`）的结果位置（§四.③、§六）。

---

## 二、改动前：同一个决定住在四个地方

现读 HEAD（`bdfb197`，= 1.0.132 那次提交）的 `ClashUWP/Vpn/KernelConfig.cs`；
1.0.134 的行内改写器是**未提交的工作树**状态，它的结构以 Docs/73 §三 那张 `InlinePin` 表为记录。

| # | 决定 | 改动前住在哪 | 重复的写法 |
| --- | --- | --- | --- |
| ① | 档 ≥1 写不写顶层 `ipv6`、写什么 | `Transform:119-120` → `EnsureTopLevelIpv6(lines, ipv6Arm >= 2)` | 命令式，档位判断在调用点 |
| ② | dns 段六格（`enhanced-mode`/`fake-ip-range`/`fake-ip-filter`/`ipv6`/`fake-ip-range6`/池同源比对） | `EnsureDnsBlock:173-320`（`:190/:195/:238/:261/:275` 五处 `ipv6Arm`） | 一段 if 一段 `Insert`，锚点靠 `enhanced`/`fake-ip-range` 两个局部变量串起来 |
| ③ | tun 段三格（`enable`/`dns-hijack`/`inet6-address`） | `EnsureTunBlock:326-430`（`:331/:343/:365/:384/:427`） | 同一批判断**再写一遍**，`Inet6FromPool` 在其中算一次 |
| ④ | **用户能不能覆盖这一键** | `ApplyDnsOverrides:453-500`：`if (key == "ipv6" && ipv6Arm >= 1) 跳过`、`if (key == "fake-ip-range6" && ipv6Arm < 2) 跳过` | 第三份档位判断 + 自己数"应用了几条" + 自己拼话术 |
| ⑤ | 行内订阅的同一批格 | 1.0.134 的 `InlinePin` 列表（Docs/73 §三） | **与 ② 逐格手工对齐**，靠夹具保证、不靠定义 |

这就是 1.0.132（档位缺省）→ 1.0.133（全部 20+4 个把手）→ 1.0.133.2（动词/名词/判等）→ 1.0.134（YAML 扫描器）
那条纪律的**第五、第六次出现**，而且这次是**动词加名词一起重复**：
"该不该写这一格"（决定）和"怎么把它写进去"（动作）混在同一段代码里，所以每个新形状都要把两样一起抄。

**本批实际踩到的两个坑**（都是这一类，都是自查/夹具暴露的，不是编译器报的）：

- C# 语言坑：`cond ? new AuthorityRow(...) : new AuthorityRow(...) { Anchor = ... }` 里，
  对象初始化器**只绑它紧邻的那个 `new`**，不是整个三元表达式。第一次跑夹具时档 ≥1 的
  `dns.ipv6` / `fake-ip-range6` 锚点全成了空串 ⇒ 补插位置从"紧跟 `enhanced-mode`"变成"块首"，
  行序与旧实现不再逐字相同。改成两支各写一次 `Anchor`，并把这条写进 `Capture` 的注释。
- 语义坑：`TryApplyInlineRow` 曾在"键已存在"分支里也走 `PinIfPresent ⇒ 不改` ⇒
  `tun: {enable: true}` 会被当成"已有键、缺键不补"而漏改（那是 run 25 那一类代价：
  内核去建 wintun）。删掉那一行，`PinIfPresent 不补`**只**保留在缺键分支。

---

## 三、这张表：`ConfigAuthority.cs` 的形状

```
ConfigSection { Top | Dns | Tun }                    // 段 → 块键名（Top 是顶层一行）
RowAction     { Pin | PinIfPresent | IfMissing | Never }
RowOwner      { App | AppOrUser | Subscription }     // 谁的话赢
AuthorityRow  { Section, Key, Value, Action, Owner, Reason,
                AcceptExisting?, Anchor, SequenceOk, FromUser }
AuthorityPlan { Capture() / Fold() / AppendUserOnlyRows() / DiscardList() / Of() / Find() }
DiscardedOverride { Key, UserValue, Reason }         // = Verge 的 overridden 产物
```

四个动作各自的含义（★ 表只回答"落什么"，不回答"怎么落"）：

| Action | 含义 | 表里的例子 |
| --- | --- | --- |
| `Pin` | 已有键就改、缺了就补（除非 `AcceptExisting` 认下现值） | `dns.enhanced-mode`、`dns.ipv6`（档 ≥1）、`dns.fake-ip-range6`（档 2）、`tun.dns-hijack`、所有用户覆盖行 |
| `PinIfPresent` | 已有键才钉，**缺了不补** | `tun.enable` —— mihomo 的 `RawTun.Enable` 默认就是 false，补一行等于替订阅作者说话 |
| `IfMissing` | 缺才补，订阅写了就归订阅 | `dns.fake-ip-range`、`dns.fake-ip-filter`、`tun.inet6-address`（档 2） |
| `Never` | 这一档根本不许有这一格：不写、不改，用户写了要丢弃并出声 | 档 0 的顶层 `ipv6` 与 `dns.ipv6`；档 <2 的 `fake-ip-range6` |

`Owner` 三态决定 `Fold` 怎么处理用户那句：`App` ⇒ 表原样，用户的话进 `Discarded`；
`AppOrUser` ⇒ 用户写了就把行换成 `Pin` 并置 `FromUser`；`Subscription` ⇒ 表不主动写，用户写了才叠。

逐格清单（★ 这就是"整套"的全部内容；行的**顺序 = 块写法的插入顺序**，是刻意的）：

| 段 | 键 | 档 0 | 档 1 | 档 2 | Owner | 锚点 |
| --- | --- | --- | --- | --- | --- | --- |
| Top | `ipv6` | `Never`（按订阅原文） | `Pin false` | `Pin true` | App | — |
| Dns | `enhanced-mode` | `Pin fake-ip` | 同 | 同 | App | 块首（第一个子键） |
| Dns | `fake-ip-range` | `IfMissing 198.18.0.1/16` | 同 | 同 | AppOrUser | `enhanced-mode` |
| Dns | `fake-ip-filter` | `IfMissing`（`FakeIpFilterValue()`） | 同 | 同 | AppOrUser | `fake-ip-range` |
| Dns | `ipv6` | `Never` | `Pin false` | `Pin true` | App | `enhanced-mode` |
| Dns | `fake-ip-range6` | `Never` | `Never`（死配置） | `Pin 生效池`（`AcceptExisting = SameV6Pool`） | App | `fake-ip-range` |
| Dns | 用户写了、表里没有行的键（除 `nrpt-dns`） | `Pin 用户的值` | 同 | 同 | Subscription | 块尾 |
| Tun | `enable` | `PinIfPresent false` | 同 | 同 | App | — |
| Tun | `dns-hijack` | `Pin [any:53]`（`SequenceOk`，认 `any:53`/`0.0.0.0:53`） | 同 | 同 | App | — |
| Tun | `inet6-address` | 不在表里 | 不在表里 | `IfMissing [池网络号+1/126]` | AppOrUser | `enable` |

**不在这张表里的东西**（★ 有意的边界）：`dns.enable`、`default-nameserver`、`nameserver`、`fallback`
那几行是"最小可用块"模板的形状行，不是权威格 —— 订阅作者想改就在 `dns-config.txt` 写，覆盖那一路会叠。
`external-controller` / `mixed-port` / `mode` / `secret` 也不在表里：我们**不接管**这些键（见 §五）。

---

## 四、落地：三个写手 + 一份记账 + 一段话术

### ① `Transform` 的新顺序（唯一一次决策）

```csharp
AuthorityPlan plan = AuthorityPlan.Capture(ipv6Arm, ipv6FakeRange, dns);   // capture
string topNote  = ApplyTopRows(lines, plan);
string poolNote = EnsureDnsBlock(lines, plan, dnsWrites);
string tunNote  = EnsureTunBlock(lines, plan);
string overrideNote = DescribeOverrides(dns, plan, dnsWrites);             // 数的人换成读记账的
// 三段出声用「；」拼接；顶层必须在 dns/tun 之前（mihomo config.go:716 parseIPV6）
```

### ② 记账单位 `RowWrite`（写手对**每一行**留一条，五种结局）

`Satisfied`（现值已满足／这一档不该写／缺键不补）· `Replaced`（整行替换）·
`Inserted`（补写：块尾插行、块序列补条目、行内补键）· `ShapeRefused`（形状不允许：
值为空的块父键、整行解析不开、压根没有 dns 块）· `Stopped`（上游那格没落成，这一格连带按订阅原文）。

★ 为什么必须有它：1.0.40 起"用户那几行有没有落地"是**覆盖那一路自己数**的；
现在写的人换成了块写手/行内写手（它们按整张表走，分不清哪一行是用户来的），
**数的人必须换成读记账的那个**。否则"谁的话赢了"又要靠两边约定俗成 —— 那正是本批在收的债。

### ③ 块写法 `ApplyRowsToBlock` 的形状规则（不在表里，属于"怎么落"）

- 键存在且值非空 ⇒ 允许整行替换（保留原缩进）；
- 键存在但**值为空**（块序列/块映射的父键）⇒ 不许整行替换（run 25 的孤儿行就是这么来的）。
  唯一有第二种合法形状的 `tun.dns-hijack`（`SequenceOk`）走 `BackfillSequenceItem` 往条目末尾补一行；
- 缺键 ⇒ 按 `Anchor` 插：块首 / 紧跟某个键 / 块尾。锚点那行读不开或根本不在 ⇒ 退回
  "上一条真正落成的键"，再兜不住就块尾（★ 只在块内才敢用 `lastWritten`，插到 `end` 之后就是隔壁段了）；
- `enhanced-mode` 那一格被拒 ⇒ `anchorBroken` ⇒ **档位 dns 键一并按订阅原文**（它们的同缩进补插锚点
  全在它身上，插下去会把它的更深缩进子键挂到新键上）；★ 用户那些行落点是块尾，不受影响 ——
  这与 1.0.134 之前"`EnsureDnsBlock` 早退、`ApplyDnsOverrides` 照跑"的产物逐字相同。

### ④ 行内写法：整行读不开 ⇒ 一条不改，但**两件事都说**

`TryPatchInline` 里任何一格存疑就把原行放回（all-or-nothing），并把这个拒绝**逐行记进账**
（`AddInlineRefusal`：只记 `FromUser` 的那些，理由 `行内整行未改（<原因>）`）⇒ 快照里同时看得见
"dns 行内写法一条未改（…）——fake-ip、档位 dns 键与用户覆盖都按订阅原文"与
"2 项均未应用：nameserver(行内整行未改（花括号未在本行闭合（跨行流式写法））)、fake-ip-range(...)"。
`FakeIpFilter` 的读入口改成 `FakeIpFilterValue()`（表在另一个文件，清单内容不许有第二份）。

### ⑤ 话术 `DescribeOverrides`：两类来源在这里合流

- `应用 N 项` 只数 `FromUser` 且真落了地的那些（1.0.40 的口径）；
- "跳过"= 形状拒绝（写手说的）**＋** `plan.Discarded`（表说的，= Verge 的 `overridden`）；
  以前后者是硬编码在 `ApplyDnsOverrides` 里的两处 `if (key==...)`；
- ★ **同值不再算丢弃**（`SameOverrideValue`；v6 池按归一形比）⇒ `applied==0 && 无丢弃` 时说
  `全部 N 项与生效值一致（无需改动）`，不再说"N 项均未应用"。
- ★ `RowAction.Never` **一律**出声，同值也不能免（这一档一个字节都不写 ⇒ 用户那句话必然没落地；
  档 <2 的 `fake-ip-range6` 就是这一格，措辞 `需 ipv6=2（这档写了也是死配置）`）。
- 退役的旧文案：`N 项未应用：dns 是行内流式写法`、`覆盖订阅`（1.0.129 那两处改成统一的
  `{key}:{cur}→{value}` 句式）。

### ⑥ 五处有意的行为/措辞差异（都有夹具，不是顺手改的）

| # | 差异 | 换来什么 | 为什么可以改 |
| --- | --- | --- | --- |
| ① | 行内 `tun:` 缺 `enable` **不再补** | 与块写法、与 mihomo 默认（`RawTun.Enable=false`）一致 | 行为等价（不写 = 默认 false），差异只是"订阅作者的话里多了一行我们写的" |
| ② | 同值覆盖不再算丢弃 | "跳过了 ipv6"现在真的意味着"配置里写的不是你要的那个值" | 旧的混在一起，读的人无法判断自己是不是丢了配置 |
| ③ | 档 <2 的 `fake-ip-range6` **必算**丢弃 | 那条覆盖确实没落地 | `Never` 时配置里一个字节都没有 |
| ④ | 块写法 dns/tun 两支与顶层那一格从静默变出声 | 代价不再只能靠猜（1.0.134 说块写法是"唯一没出声的代价格"） | 纯增加，不改配置 |
| ⑤ | `tun.inet6-address` 锚到 `enable` | 稀有形状里落点与旧代码不同（键序差异） | 语义等价；真订阅没有 `tun:` 块，种子路径不受影响 |

---

## 五、对照 Clash Verge：抄了什么、哪两格没抄、第三条结构差异

现读 `src-tauri/src/enhance/mod.rs`（main）的七处：

| Verge | 行号（现读） | 我们的对应物 |
| --- | --- | --- |
| `CONTROL_PLANE_KEYS`（`ipv6` 在 `:326`） | `:308-330` | 表的 `ConfigSection.Top` 那一格（我们**只**接管它，见下） |
| `AuthoritativeFields`（`control_plane` / `tun` / `dns` / `hosts`） | `:331-336` | `AuthorityPlan`（段：Top / Dns / Tun；无 `hosts`） |
| `capture()` | `:339-346` | `AuthorityPlan.Capture()` |
| `enforce()` = `enforce_control_plane` + `enforce_tun` + `dns.extend` | `:348-360`、`:457`、`:494` | 三个写手按表落地（顶层 / `ApplyRowsToBlock` / `TryPatchInline`） |
| `current()` + `overridden(before, after)` | `:362-402` | `DiscardList()`（静态比一次，见第三条差异） |
| `discarded_note`：`` `{key}` is managed by Settings; the value written here was discarded `` | `:404-409` | `DiscardedOverride.Reason` + 快照 `DNS覆盖=` 里那句 `键(原因)` |
| `notify_discarded_keys()`（同一组键只提示一次） | `:427-441` | **不做**（见下第二格） |

**没抄的两格（做不到整套就明说哪一格不做）**：

1. **不删键。** Verge 的 `enforce_control_plane` 注释原文是"快照缺失的控制面键从最终配置删除"
   （`:457-466`：`if !snapshot.contains_key(key) { config.remove(key) } config.extend(snapshot)`）。
   我们不删：订阅里的 `external-controller`/`mixed-port`/`mode`/`secret` 是它自己的话，
   我们只诊断不一致（`MihomoController.DiagnoseKernelAsync` 那条 ⚠ 行）。
   删键属于另一类代价（改的是订阅作者的话），不在这条债里。
2. **不做丢弃去重。** Verge 的 `notify_discarded_keys` 靠 `notice.last == keys` 保持安静
   （`:429-432`）。我们的出口是每次 `Transform` 都写进快照 `DNS覆盖=` 一行 —— 那是**事件行**不是通知，
   去重会让同一个纯函数对同一输入给出两种输出，直接破掉 Docs/12 §9.4
   "插件与前台两条路产出逐字相同"的契约。所以这是选择，不是遗漏。

**第三条是结构差异，不是取舍**：Verge 的 `overridden(before, after)` 是**逐步做差** ——
每个 merge/script 前后各拍一次 `current()`（`:257`/`:270`、`:560`/`:572`），因为它面前是一整条可变链。
我们的覆盖源只有 `dns-config.txt` 一处、且 `Transform` 是纯函数，所以拿"用户写的值 vs 生效值"
**静态比一次**即可，也无法造出 before/after 两个快照。两者回答的是同一个问题
（"你写的这句没落地"），而且**判据同向**：Verge 的后半句是 `after.get(key) != self.get(key)`
—— 差到应用值就不算被丢弃，这正是我们"同值不算丢弃"的那条。

顺带一条与 §四⑤ 同源的对照：Verge 的键集合里 `ipv6` 是**顶层**控制面键（`:326`），
`dns` 那一层的 `ipv6`/`fake-ip-range6` 走 `apply_dns_settings`（`:859`）而非 `CONTROL_PLANE_KEYS`。
我们两张都接管（顶层 + `dns.ipv6`），因为 1.0.126 的实物教训是"档 1 不写顶层 false ⇒
同一个档在不同机场下内核 v6 能力不同"（Docs/67 §八、Docs/68 §四第 6 行）。

---

## 六、验证

- `Tools\run-offline-tests.cmd` → **531 PASS / 0 FAIL**（四夹具全跑）。
- 其中 `Tools\YamlShapeTest` → **394 PASS**（本批 **+11**，全部在 `InlineShapes134()` 里加判据）。新增的：
  - **行内覆盖真的落地**：`应用 2 项` + 行内那行里出现 `nameserver: ['223.5.5.5']` 与
    `fake-ip-range: 198.20.0.1/16`，且 `enhanced-mode: fake-ip` 同在；
  - **行内 + 覆盖幂等**：同一份输入跑第二遍逐字相同（补写的覆盖键不许越插越多）；
  - ★ **行内与块写出同一套格与同一套值**（六格全中）—— 这就是"同一个档位只有一套数据面"的判据；
  - ★ **块写法行序钉死**：`enhanced-mode,ipv6,fake-ip-range,fake-ip-range6,fake-ip-filter,enable,nameserver`
    （§四.③ 那条链的落点）；
  - **跨行流式 + 覆盖**：一条不落地退回原文，且"一条未改"与"2 项均未应用：…(行内整行未改（…）)"同时出现；
  - **丢弃点名**：档 1 + 用户写 `ipv6 = true` ⇒ 配置里是 `ipv6: false`，出声
    `1 项均未应用：ipv6(由 settings 档位决定（当前档 1 ⇒ false）`；
  - **同值不算丢弃**：档 1 + 用户写 `ipv6 = false` ⇒ `全部 1 项与生效值一致（无需改动）`，不再出现"均未应用"；
  - **`Never` 必算丢弃**：档 1 + `fake-ip-range6 = fd99:1::/64` ⇒ 配置里无此键，出声含 `fake-ip-range6(需 ipv6=2`；
  - **tun 块写法出声**：`tun 块写法：改 enable:true→false`；缺 `dns-hijack` ⇒ `补 dns-hijack=[any:53]；未动 enable(块写法，未替换)`；
  - **★ 行为变化钉住**：行内 tun 缺 `enable` 也不再补（与块写法同判据）；
    块写法 `enable:` 值为空（父键）⇒ 不动它但**从静默变出声**。
- **假判据被现场拆掉一次**（记在这里防下批重犯）：`!tunNoEnable.Contains("enable:")` 会被
  自动新建的 dns 块里那句 `    enable: true` 满足 ⇒ 改成局部 `TunSection(yaml)` 只看 tun 段。
  同一处还有一对重复条件（`!…Contains("enable:")` 写了两遍）一并清掉。
- `dotnet build -c Debug -p:Platform=x64 -t:Rebuild` → **0 警告 0 错误**；
  `dotnet build -c Release -p:Platform=x64 -t:Rebuild` → **0 警告 0 错误**（无警告记账）。
- 装配检查：`Tools/YamlShapeTest/YamlShapeTest.csproj` 新增 `Compile Include=..\..\ClashUWP\Vpn\ConfigAuthority.cs`
  （带理由注释）—— **漏一份 = 编译不过；补一份副本 = 本批要消灭的第二来源**，所以只能 link。
- 本轮修掉的编译错（都进过 0 警告 0 错误）：`SectionKey` 误写在命名空间层（CS1519/CS1513，
  删除并顺带删掉没人读的 `AuthorityPlan.Rows`）；`Anchor` 只读却用初始化器赋值（CS0200 ⇒ 改 `init`）；
  `AppendUserOnlyRows` 缺 `ipv6FakeRange` 参数。

---

## 六之二、补做取证：真订阅新旧双跑（2026-10-29）

- 基线：`bdfb1970a15013a06fb0bca0864bcac3fc7d6e06`（1.0.132 收尾那次提交）。
  用 `git worktree add --detach .local/mihomo-check/base-bdfb197 bdfb197` 取，**没有 stash、
  没有动当前工作树**；跑完 `git worktree remove` 清掉。旧稿“必须 stash、风险不可接受”作废。
- 同一份真订阅原文（md5 `8aa9049a25e327b4e81b9710e0175a18`，483,203 B，mtime 2026-10-29 22:03:19）
  分别喂给基线与当前工作树的 `KernelConfig.Transform`，比 `config.yaml` 字节。
- 五份块写法形状（本机订阅实际会走的那一路）：`block-a0` / `block-a1` / `block-a2` /
  `block-a1-common`（2 项覆盖）/ `block-a2-v6`（v6 池覆盖）。
- 结果：**五份 `config.yaml` 全部逐字相同**（`cmp` 无输出，md5 两两相同）：
  `block-a0 79f5571f…`、`block-a1 e806e191…`、`block-a2 9892a0c3…`、
  `block-a1-common bbbad2e4…`、`block-a2-v6 4b9cf1f5…`
  ⇒ 1.0.135 的键表重构没有改变块写法写出的格与值。
- `notes.txt` 的差异逐条可解释，且都是本批想要的：
  - 三份无覆盖：新版多一句 `顶层补 ipv6=false/true`；旧版只有 `总闸关闭（dnsConfig=0）`。
  - `block-a1-common`：旧 `应用 2 项`；新 `顶层补 ipv6=false；dns 块写法：改 …；应用 2 项`（多了逐格账）。
  - `block-a2-v6`：旧 `应用 2 项（跳过 ipv6(由 settings 档位决定)）`；新
    `…应用 1 项（跳过 fake-ip-range6(档 2 的 v6 池由 settings.txt ipv6FakeRange 单源下发)）`
    —— 跳过对象从 `ipv6` 换成 `fake-ip-range6`，与 §三/§四 的新判据一致。
- ★ 口径：这只覆盖**块写法**五格。`inline` / `mixed` 没有 1.0.135 之前的“真实订阅输入”
  （原文顶层没有 `dns:`/`tun:`，是夹具补出来的），双跑做不了（不是没做）；行内这一路的等价性
  仍靠 §六 的夹具 + Docs/73 §六之二的 mihomo 离线加载。**不能**把本条写成“整批零行为变化”。
- 双跑顺手发现一处**只影响话术、不影响字节**的缺陷，记在 §七.8。

---

## 七、仍未验 / 明确边界（不写成"已修好"）

1. ~~**真订阅新旧输出的逐字对照实验没做。**~~ ★【2026-10-29 **已补做**，§六之二】基线
   `bdfb197` 的临时 worktree + 同一份真订阅原文，块写法五份 `config.yaml` 全部逐字相同；
   `notes.txt` 的差异逐条可解释（新增顶层账、跳过对象从 `ipv6` 换成 `fake-ip-range6`）。
   旧稿“必须 stash、风险不可接受”不成立，已作废。**仍未覆盖**：行内/混合写法没有历史真实输入，
   双跑无法做；这一路仍只有夹具证据。
2. **装机不覆盖这一路**（与 Docs/73 §七.1 同一格）：写稿时（2026-10-28 21:56）本机订阅
   `dns:` 是块写法、顶层无 `tun:`；★ 2026-10-29 22:03 重取 `LocalState\config.yaml`
   （md5 `8aa9049a…`）**顶层已无 `dns:`/`tun:`**，块是产品补的。两份都不能证明行内这一路有真订阅输入
   ⇒ 本批没装机、没拨号、没热重载，全部判据是离线的。
3. **内核真起得来** —— ★【2026-10-29 **已补做**，Docs/73 §六之二】同版本
   `verge-mihomo.exe -t -d` 对 12 份产出全部成功，3 份畸形全部失败（校验有力量），幂等成立。
   **边界**：`-t` 只做配置解析与初始化，不建 TUN、不跑 fake-ip DNS、不经过 `clash_bridge`；
   且 `verge-mihomo.exe` 与桥内 `clash_bridge.dll` 同版本号但不是同一产物
   ⇒ 能写“mihomo 能加载”，不能写“桥内能起/能上网”。
4. **快照里 `DNS覆盖=` 的读者（前台界面文案、`logtail`）没有为新句式改过**：新增的
   `tun 块写法：…`、`顶层 ipv6:…→…`、`全部 N 项与生效值一致（无需改动）` 三段仍走同一行拼接，
   前台只做原样显示 ⇒ 若有按前缀切句的地方需要复看（本批读过的出口没有这种切法）。
5. ★【1.0.136 **已结**，Docs/75】`mtu: 1400` 在种子块里已不再写死（`EnsureTunBlock` 那一行改为引用
   `VpnPluginConfig.DefaultMtu`），mtu/maxFrame 的区间、缺省、越界回落与出声全在 `ParseFrameSizes` 一处。
   同一行记的另一半"回程超 MTU 的 ICMPv6 Packet Too Big"**现读官方内核后被判定不该由我们实现，已撤回**
   （gvisor 自己分片、自己发 PTB；fake-ip 源地址无可达接收者）—— 证据与理由见 Docs/75 §六，
   本批那句"属 1.0.136"里的第二半在此作废。
6. 桥内 `ip version error` 原文出处 ⇒ **1.0.137**（Docs/68 §八那行、Docs/70 §四）。
   ★【1.0.137 交付】出处链 + 库内字节 + 两处旧口径订正已入 **Docs/77**（§二 六站、§三 dll、§五.1 测速不出声、
   §五.2 delay 固定话术）；唯一仍开的是桥内运行时那一行没捞到（Docs/77 §六，要一次被批准的档 1 拨号窗口）。
7. `hosts` 那格（Verge `AuthoritativeFields.hosts`）我们没有对应物：本项目不写 `hosts`，
   也没有" hosts 归应用"的宣称 —— 记在这里免得被读成"整套已经一模一样"。
8. ★【2026-10-29 双跑发现，**未修**】同值覆盖仍被写成“改”：`block-a1-common` 里
   `fake-ip-range` 的覆盖值与生效值相同（都是 `198.20.0.1/16`），`notes.txt` 仍出
   `改 fake-ip-range:198.20.0.1/16→198.20.0.1/16`，并与另一项一起计入 `应用 2 项`。
   **配置字节不受影响**（新旧双跑逐字相同、幂等也成立），受影响的是话术：读者会以为这一格被改过。
   根因在写手：`ApplyRowsToBlock` 对 `FromUser` 行不做同值判断就直接替换并记 `Replaced`；
   读侧 `DiscardList` 已有 `SameOverrideValue`，写侧没有复用。
   下一步：写侧同值记 `Satisfied`、不写“改”，并明确 `应用 N 项` 是“生效项数”（当前语义，含同值）
   还是“改动项数”，避免与逐格“改”字面冲突。**本批只取证，不改代码** —— 代码改动要另起批次、
   另配夹具与版本号。

---

## 八、收尾判据（下批开工前先过一遍）

- [x] `Tools\run-offline-tests.cmd` 全绿（531 PASS）；`YamlShapeTest` 394 PASS（+11）。
- [x] Debug 与 Release 各 `-t:Rebuild` 一遍，0 警告 0 错误（无警告记账）。
- [x] 版本 `1.0.135.0` 进 `Package.appxmanifest`。
- [x] 官方对照**现读**（`gh api` 取 main 的 `src-tauri/src/enhance/mod.rs`），
    旧文里那条路径写法错误（`config/enhance.rs`）已订正进 `ConfigAuthority.cs` 类头。
- [x] Docs/23 §5.2 **整节重写**（`ApplyDnsOverrides` 已删）；Docs/23 §1 夹具说明、§8.2/§8.3 就地订正。
- [x] Docs/71 §一.4、§五.1、§五.2 尾句，Docs/72 §二表后那句、§六.1/§六.2，
    Docs/73 开头后续 + §一.6 + §六④ + §七.3/4/5，Docs/68 §七.3 + §八表第 4 行 —— 全部就地标注，旧文不删。
- [x] 全程未建 VPN 会话、未碰整机网络、未写 `debug-cmd.txt`、未装机。
- [x] ★ 2026-10-29 补做：基线 `bdfb197` 双跑，块写法五份 `config.yaml` 逐字相同（§六之二）；
  mihomo 离线加载 12/12 + 3 条畸形负控 + 幂等（Docs/73 §六之二）。
- [ ] 同值覆盖的“改 X→X”话术缺陷（§七.8）：待下一批另起。
- [ ] 装机：待批准（本批改动面在 YAML 改写的决定层，前台启动路径读不到，只有拨号或热重载才跑）。
- [ ] 提交：待批准（`1.0.133/.1/.2/134` 同样未提交；按批分笔，批准不跨批）。
