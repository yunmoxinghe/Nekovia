# 75 · MTU / maxFrame 收成单一来源并加 1280 下界；回程超 MTU 对照 gvisor 后撤回"我们自己发 PTB"这条债（1.0.136）

版本：`1.0.136.0`（`ClashUWP/Package.appxmanifest` `<Version>`；同版本重装会撞 `0x80073CFB`，只能换号）。
本批**没有装过机**、**没有建立过 VPN 会话**、没有碰整机网络、没有写过 `debug-cmd.txt`。
前序：Docs/73 §七.6 与 Docs/74 §七.5（这两处把"MTU 单一来源 + 回程超 MTU 的 ICMPv6 Packet Too Big"记成 1.0.136 的活，本批兑现其中一半、**证伪另一半**，并就地订正）、
Docs/71 §五.1 与 Docs/72（"越界回落必须出声"那条纪律的出处，本批第一次把它用到 profile 数值上）、
Docs/09 §C6 与 Docs/117 行（`big=0` 的取证口径）、Docs/08 与 Docs/15 的实测快照、Docs/12 §9.4（插件与前台逐字相同的单源契约）。
官方对照：**现读** learn.microsoft.com 的 `VpnChannel.Start`（V1）与 `VpnChannel.StartWithTrafficFilter`（V2）参数条文，
以及本仓库桥所用的 `github.com/MetaCubeX/gvisor`（`go.mod` 钉 `v0.0.0-20260922041103-e2cbcd6e7400`，`gh api` 现读该 commit 的文件原文）。

---

## 一、结论先写

1. **`mtu` / `maxFrame` 的四种畸形形态（读不出、为 0、越界、两格配反）现在只在一处处置**：
   `ClashUWP/Vpn/VpnPluginConfig.cs` 的 `ParseFrameSizes`（+ 一格一实现的 `ReadSize`）。
   `Parse` 只负责把 XML 元素原文取出来，`ClashVpnPlugin` 只负责把已经折好的值交给平台和桥。
2. **修掉两条真缺陷**（都在这一个函数里，见 §四）：
   ① `<maxFrame>0</maxFrame>` 让旧兜底算出 `Mtu = 0 - 1 = 4294967295` 送进 `VpnChannel.Start(mtuSize)`；
   ② `mtu` 从前**没有下界**，一旦低于 1280，默认档 2 下官方内核对每一个 v6 出包直接返回 `ErrInvalidEndpointState`
   ⇒ v6 全灭而隧道照装、日志里只有超时。
3. **1400 在 C# 侧从 4 个来源收成 1 个**：`VpnPluginConfig.MtuHardLimit`。
   种子 tun 块、插件静态初值 `s_lastBridgeMtu`、两处手抄 profile XML 各抄过一份字面量，现在全部引用它。
4. **两处手抄的 profile schema 折回同一个生成器**（`StartupProbes.cs` / `VpnProfileSetup.cs` 改走
   `new VpnPluginConfig()` + `ToXml()`），顺带消灭 `10.7.0.2` 与 `1500` 的重复；解析结果逐字不变（§七）。
5. **回程超 MTU 的"分片 / ICMPv6 Packet Too Big"这条债被官方源码证伪，本批明确撤回**（§五）。
   现读 gvisor 后确认：这两件事上游内核已经做了，而我们在 C# 侧再写一遍不但重复，还**更错**
   —— 回程包的源地址是 fake-ip，网络上并不存在可达接收者。这里只留下"第一个被丢的包长什么样"的取证（`OversizedFirst=`）。
6. **验证终值**：四夹具 **546 PASS / 0 FAIL**（1.0.135 收尾是 531 ⇒ 本批 +15，全在 `Tools/YamlShapeTest`，该夹具 394 ⇒ 409）；
   `dotnet build -c Debug -p:Platform=x64 -t:Rebuild` 与 `-c Release` 各一遍 **0 警告 0 错误**（无警告记账）。
   **装机证据为零**：本批没有上机，所有结论都是离线 + 官方源码级（§十一）。

---

## 二、官方口径：这两格到底是谁的尺寸

两条页面的参数条文逐字相同（现读）：

- `mtuSize` — "A UINT16 value specifying the MTU size of the VPN L3 network interface.
  **This is also the size of the IVpnPacketBuffers in the Receive pool.**
  This value should be configured to be **at most 1400**."
- `maxFrameSize` — "…the max size of the frame defined by the VPN protocol encapsulation without counting
  the outerTunnelTransport. **This is also the size of the IVpnPacketBuffers in the Send pool.**
  This value should be configured as **mtuSize + [size of encapsulation headers]**, and **should be <=1500**.
  If it would be greater than 1500 either mtuSize or encapsulation header size should be reduced
  as the platform limits the framesize to 1500."
- "The mtuSize must always be smaller than the maxFrameSize." —— ★ 这句**只在 V1 `Start` 的 Remarks** 里，
  V2 `StartWithTrafficFilter` 页面没有 Remarks。所以引文要标出处，别把 V1 的话当 V2 原文（这条已写进代码注释顶部）。

由此得到三件对本批有决定性的事：

1. **`packet.Length > outBuffer.Buffer.Capacity` 有唯一含义**：Receive 池 buffer 容量就是 `mtuSize`，
   所以这个比较等于"内核回了个比接口 MTU 还长的包"，不是"池子恰好这么大、我们运气不好"。
2. **我们这层 L3 直传没有封装头** ⇒ 官方那句 `mtuSize + [encapsulation headers]` 对本插件就是 `+0`；
   `1400 / 1500` 只是"平台把帧长限死在 1500"那条上限，不违反任何约束（也解释了为什么 `MaxFrame - Mtu = 100` 不是必须）。
3. **"谁说了算"这一问在本插件有明确答案**：接口 MTU 与内核 MTU 是**同一个 C# 变量**
   `_config.Mtu` —— 它既进 `VpnChannel.Start / StartWithTrafficFilter` 的 `mtuSize`，
   又进 `clash_bridge_start(cfg, mtu, …)` 的入参（`ClashVpnPlugin.cs:2574` 留档、`:2809` 重绑复用）。
   YAML 里那个 `tun: mtu:` **不是生效来源**：桥侧 Go（`Tools/mihomo-bridge/bridge/core.go:164-169`，现读）是

   ```go
   if mtu == 0 { mtu = tunCfg.MTU }
   if mtu == 0 { mtu = 1400 }
   ```

   只有入参为 0 才回头看 YAML，而 C# 恒传非 0 ⇒ 那一行只是"让落盘的配置文本与接口实际值说同一件事"。

---

## 三、改动前：同一个决定住在四个地方

| # | 位置 | 它当时说了什么 |
|---|---|---|
| 1 | `VpnPluginConfig.Parse` | `Math.Min(…, 1400)` / `Math.Min(…, 1500)` 两个夹界 + 末尾一条 `if (Mtu >= MaxFrame) Mtu = MaxFrame - 1;` |
| 2 | `KernelConfig` 种子 tun 块 | `lines.Add("    mtu: 1400")` 字面量 |
| 3 | `ClashVpnPlugin.s_lastBridgeMtu` | `private static int s_lastBridgeMtu = 1400;` 第二份字面量 |
| 4 | `StartupProbes.cs` / `VpnProfileSetup.cs` | 两处**手抄的 profile XML**：`<clientIpV4>10.7.0.2</clientIpV4><mtu>1400</mtu><maxFrame>1500</maxFrame>` |

第 1 行是"决策"被拆成三处（两个 `Math.Min` + 一条减法）；2/3/4 是"数字"被抄成四份。
这是本项目**第七次**出现"同一个决定写了两遍"这一族（1.0.132 档位 → 1.0.133 把手 → 1.0.133.2 动词/名词/判等 →
1.0.134 YAML 扫描 → 1.0.135 权威键表 → 本批 MTU 数字 + profile schema）。

---

## 四、单一来源：`ParseFrameSizes` 与处置表

```csharp
public const uint MtuHardLimit       = 1400;   // 官方 "at most 1400"
public const uint MaxFrameHardLimit  = 1500;   // 官方 "should be <=1500"
public const uint Ipv6MinimumLinkMtu = 1280;   // RFC 8200 §5 / gvisor calculateNetworkMTU
public const uint DefaultMtu         = MtuHardLimit;
public const uint DefaultMaxFrame    = MaxFrameHardLimit;

internal static (uint Mtu, uint MaxFrame, string Note) ParseFrameSizes(string? rawMtu, string? rawMaxFrame)
{
    var notes = new List<string>();
    uint mtu = ReadSize(rawMtu, DefaultMtu, Ipv6MinimumLinkMtu, MtuHardLimit, "mtu", notes);
    uint maxFrame = ReadSize(rawMaxFrame, DefaultMaxFrame, mtu + 1, MaxFrameHardLimit, "maxFrame", notes);
    return (mtu, maxFrame, string.Join("；", notes));
}
```

**处置表**（`ReadSize` 一格一实现；除"没写"以外全部出声）：

| 输入形态 | 结果 | 出声 |
|---|---|---|
| 元素缺失 | 缺省（1400 / 1500） | 不出声（没写 = 用缺省，不是异常） |
| 读不出（非十进制无符号；带 `+`/`-`、空格、科学计数） | 该格回缺省 | ✅「`mtu=1400x` 读不出或为 0，按缺省 1400」 |
| 值为 `0` | 该格回缺省 | ✅（与桥侧 Go 的 `mtu == 0` 同口径："0 = 没指定"） |
| `mtu` 越界 | 夹到 `[1280, 1400]` | ✅「`mtu=100` 低于下界 1280，夹到 1280」 |
| `maxFrame` 越界或**配反** | 夹到 `[mtu+1, 1500]` | ✅「`maxFrame=1300` 低于下界 1401，夹到 1401」 |

**为什么 `mtu + 1` 不会溢出**：`mtu` 已先夹到 ≤1400 ⇒ `1400 + 1 ≤ 1500` = 上界，区间恒非空。
于是官方那句 "mtuSize must always be smaller than the maxFrameSize" **由构造成立**，
末尾那条减法兜底成了第二处实现（而且自己就是 bug），本批删掉。

### 被这个函数修掉的两条洞

**① uint 下溢进平台。** 旧代码：`maxFrame = Math.Min(0, 1500) = 0`，
于是末尾兜底 `Mtu = MaxFrame - 1 = 0 - 1 = 4294967295`（`uint`），
这个值直接进 `VpnChannel.Start(mtuSize)` —— 官方明文 "at most 1400" 的那一格拿到 `uint` 最大值。
今天 profile 是我们自己生成的，写不出这个值；但它是**可到达的代码路径**，且 1.0.133 之后 profile 里
`<mtu>/<maxFrame>` 是 `ToXml()` 恒写的两格，任何一次手写/回滚都踩得到。

**② mtu 没有下界。** `<mtu>100</mtu>` 从前原样生效。默认档 2（1.0.130 起）下，官方内核的
`calculateNetworkMTU` 对**每一个 v6 出包**返回 `ErrInvalidEndpointState`（证据见 §五）
⇒ 隧道正常建立、v6 一个包都写不出去，日志里只有超时。这是"看起来在跑"的纯黑洞，比崩更难查。

---

## 五、1280 下界的证据链（现读官方内核 + RFC）

- `pkg/tcpip/header/ipv6.go:105`（MetaCubeX/gvisor @ `e2cbcd6e7400`）：
  `IPv6MinimumMTU = 1280`，注释引 RFC 8200。
- `pkg/tcpip/network/ipv6/ipv6.go:2758`：
  `if linkMTU < header.IPv6MinimumMTU { return 0, &tcpip.ErrInvalidEndpointState{} }`
- 它是内核往本机写每一个 v6 包都要走的一行：`ipv6.go:861 writePacket()`，其中 `:890` 调 `calculateNetworkMTU`。
- RFC 8200 §5：IPv6 节点必须接受 1280 字节的可分片包；小于 1280 的链路不是合法 IPv6 链路。

⇒ 1280 不是"知识背景"，是**本仓库桥所用内核的硬闸**，所以它进 `VpnPluginConfig` 当常量、进区间、进夹具判据文案。

---

## 六、撤回的债：回程超 MTU 由我们分片 / 发 ICMPv6 Packet Too Big

**先前记的债**（Docs/73 §七.6 第 180 行、Docs/74 §七.5 第 264 行）：
「回程超 MTU 的 ICMPv6 Packet Too Big ⇒ 1.0.136」；
`InjectAppend` 的旧注释也写着"真内核进来后这里要分片"。

**现读官方内核后判定：这两件事不该由我们在 C# 侧实现。** gvisor 的 `writePacket()`（同一 commit）已经做了：

- `:896` `packetMustBeFragmented` 分支 —— 栈自己生成的超长 v6 包由内核自己分片，每片 ≤ MTU，
  所以我们从 Receive 池看到的每一片**本来就** ≤ `mtuSize`；
- `:897` 对标记 `IsForwardedPacket` 的超长 v6 包直接 `return &tcpip.ErrMessageTooLong{}`
  （注释引 RFC 2460 §4.5："IPv6 只由源节点分片，不由路由器分片"）；
- `:1118` `returnError(&icmpReasonPacketTooBig{})` —— 由内核按 **RFC 4443 §3.2** 给源发 Packet Too Big；
- `:2853` gvisor 的默认 ICMP 限速专门把 Packet Too Big 排除在外（与 Linux sysctl 一致）。

**而且第二遍更错**：这些回程包的源地址是 fake-ip（`198.18.0.0/16`、`fdfe:dcba:9876::/64`），
它在网络上并不存在可达接收者 ⇒ 由插件补发 ICMP 只会是往黑洞里写包。
在 C# 侧重写分片还会与内核的分片决定冲突（同一个决定写两遍，且我们这层看不到内核的 fragment header 决策）。

**这条分支为什么留着**：唯一理由是"万一真出现"（官方文档没说 Receive 池不可能收到超长包）。
它的处置保持"既不灌协议栈（`Buffer.Length = 0` 还池子）、也不静默"：
计数 `OversizedDropped` 之外，本批新增**第一个被丢包的形状** ——
`s_oversizedFirst` = `第 N 个 len=…B cap=… ` + `IpPacket.Describe(packet, packet.Length)`（换行压平），
进快照独立一行 `OversizedFirst=`（字段名保留在行首，避免前缀匹配歧义）。

**取证口径（别把没触发读成已验证）**：历次实测这一支恒为 0
—— Docs/08 `:841`/`:933` 与 Docs/15 `:180` 的快照都是 `OversizedDropped=0`；
Docs/09 §C6 那行早就写下"补'该分支实测从未触发（`big=0`）'，别让人以为它被验证过"。
本批把这条纪律兑现：`s_oversizedPackets` 的注释明确写"历次实测恒为 0，现在是**证伪用**"，
快照注释写"历次实测恒为空 = 这一支从未触发"。⇒ **`OversizedFirst` 为空是预期，不是证据**。

---

## 七、profile schema 的两处手抄折回 `ToXml()`

`Backend/StartupProbes.cs`（probe profile）与 `Backend/VpnProfileSetup.cs`（`ProbeConnectAsync` 的 safeConfig）
从前各抄一份 `<clash>` XML 字符串。现在：

```csharp
var probeConfig = new VpnPluginConfig();
probeConfig.IncludeRoutes.Clear();
probeConfig.IncludeRoutes.Add("203.0.113.0/24");
probeConfig.IncludeRoutes.Add("8.8.8.8/32");
… CustomConfiguration = probeConfig.ToXml() …
```

**【解析结果逐字不变】** 这两处原先不写 `<dns>` / `<excludeRoute>` / `<clientIpV6>`，
靠的是 `Parse` 回落到缺省；现在 `ToXml()` 显式写出的正是**同一批缺省值**
（`223.5.5.5`/`119.29.29.29`、三条私网 `excludeRoute`、`fd66:6:6600::2`）⇒ 插件拿到的对象一个字段都没变，
变的只有 profile 里存的文本长度。路由仍是那两条（probe 的小路由），这是**唯一**的业务差异。
顺带消灭 `10.7.0.2` 与 `1500` 的重复字面量。

**【为什么这属于 MTU 这一批】** 1400 的四个来源里有两个就是这两段手抄 XML；
"schema 抄两遍"与"数字抄四遍"是同一个病的两侧，分开做会留下第三份 schema。

---

## 八、出声的三个落点（1.0.132/133 那条纪律第一次用在 profile 数值上）

1. `ClashVpnPlugin` 的 `ClashUWP: mtu=… maxFrame=… ip=…` 诊断行 —— 在 `Start` **之前**，
   所以"Start 之后没走到 `evt=start`"那一类失败也还能看到 profile 被折成了什么；
   `FrameSizeNote` 非空时追加 `（…）`。
2. `evt=start` 判据行末尾 ` mtuNote=[…]` —— **只在尾部追加**，不动既有列名与顺序（心跳/判据行是机器契约）。
3. 会话快照新增两行：`OversizedFirst=…` 与
   `Mtu=… MaxFrame=… BridgeMtu=… FrameSizeNote=…` —— 这一行就是"三者同源"的事后证据：
   接口 MTU、帧长、桥的 `mtu` 入参任何一格分叉都能在这一行看出来。

**为什么 `FrameSizeNote` 不进 `ToXml()`**：它是解析结果的注记，不是连接参数。
写回 profile 会让"下一轮 `Parse` 看到的输入"带上上一轮的诊断 —— 那是个回声。

**为什么种子 `mtu:` 行不进 1.0.135 的权威键表**：进表就会变成"改写订阅已有 tun 块时顺手补一行 mtu"，
而那一格从来没被要求过（夹具 `订阅已有的 tun 块不会被补 mtu 行` 把这个边界钉死）。
种子块那一行只服务"配置文本与实际值说同一件事"，且生效值本来就来自 `clash_bridge_start` 入参（§二.3）。

---

## 九、Go 侧不改的理由（明说，不是遗漏）

`Tools/mihomo-bridge/bridge/core.go:164-169` 那两个 `if mtu == 0` 是**第二处 1400 的实现**，
按本批纪律本该一起收；但**本机没有 Go 工具链**（`where go`、`C:\Program Files\Go`、`C:\Users\gold\go` 全空）
⇒ 改了编不出 `clash_bridge.dll`，编不出就是没验。本批**只读**该文件作为口径证据，一行未动。
现实影响有限：C# 恒传非 0，Go 那两个分支今天不可达；一旦哪天要传 0，Go 侧那 1400 必须同步，这一条留在 §十一。

---

## 十、验证

- `MSYS2_ARG_CONV_EXCL='*' cmd.exe /c "Tools\run-offline-tests.cmd"` → **546 PASS / 0 FAIL**（四夹具全跑，
  `ALL PASS` ×3 + `ALL OFFLINE TESTS PASSED`）。其中 `Tools\YamlShapeTest` **409 PASS**（1.0.135 是 394 ⇒ 本批 **+15**，
  新增函数 `MtuShapes136()`，在主流程 `InlineShapes134()` 之后注册）。本批关键判据：
  - **profile 往返**：前台 `ToXml()` → 插件 `Parse` = `1400/1500` 且 `note=[]`（一个字节都没夹 ⇒ 不许出声）；
  - ★ **`<maxFrame>0</maxFrame>` 不再算成 uint 下溢** → `1400/1500` + 出声（旧兜底 `MaxFrame-1` 那条 bug 的回归判据）；
  - ★ **低于 1280 夹到 1280** + 出声里说清从多少夹来（判据文案直接带 `gvisor calculateNetworkMTU: linkMTU<1280 ⇒ ErrInvalidEndpointState`）；
  - **`mtu=9000` 夹回 1400** 并保住 `mtu < maxFrame`；
  - **读不出**（`1400x` / `-1`）⇒ 两格各回缺省且**两格都在出声里点名**；
  - ★ **不变式：225 组畸形组合**（15 × 15 交叉）折出来恒满足
    `Mtu ∈ [1280, 1400] ∧ MaxFrame ∈ (Mtu, 1500]` —— 这一条把"决策拆三处"可能留下的任何缝隙都堵成判据；
  - **两格配反**（`maxFrame=1300, mtu=1400`）由下界排除 → `1400/1401`，不再靠末尾减法；
  - ★ **种子 tun 块的 mtu 行 = `VpnPluginConfig.DefaultMtu`**（`[    mtu: 1400]`，不是第二份字面量）；
  - **种子块与 profile 缺省同一个数**（接口 MTU 与内核 MTU 不许分叉）；
  - **幂等**：同一份 YAML 跑第二遍逐字相同（热重载不会多出第二个 `mtu:` 行）；
  - **边界**：订阅已有的 tun 块**不会被补** `mtu:` 行（刻意的，理由见 §八）。
- `dotnet build -c Debug -p:Platform=x64 -t:Rebuild` → **0 警告 0 错误**（8.68 s，版本 bump 后重跑）；
  `dotnet build -c Release -p:Platform=x64 -t:Rebuild` → **0 警告 0 错误**（11.75 s，无警告记账）。
- 代码搜索确认（`grep -rn "1400\|1500" --include=*.cs Backend Frontend Vpn`，剔除注释行）：
  MTU 语义的命中只剩 `VpnPluginConfig.cs:47-48` 那两条常量定义，
  加上 `ClashVpnPlugin.cs:903-904` 两条**行尾注释**（`// mtuSize ★ ≤ 1400` 之类，值来自 `_config`）；
  其余 `1500` 全是无关超时（`Task.Delay(1500)`、`SessionReset.Run("start", 1500)`、`timeoutMs = 15000`）。
- 本批**没有**做的事：装机、拨号、写 `debug-cmd.txt`、占用整机网络（读官方文档/源码除外）。

---

## 十一、仍未验 / 明确边界（不写成"已修好"）

1. **装机证据为零。** 装的是 1.0.133.2；1.0.134.0 / 1.0.135.0 / 1.0.136.0 三批都还没上机
   （待批准，且 `Add-AppxPackage` 升级要吃掉两个 pid，见 memory: MSIX CLI packaging rules）。
   所以"profile 里的 `mtuNote` 在真机上长什么样""快照那两行是否按预期出现"都**未验**。
2. **超 MTU 分支的真内核行为未验，而且不打算由本批验。** 要造出"内核回一个 > `mtuSize` 的 v6 包"
   需要一个已建立会话的窗口（本线从未授权），且 §六 已说明上游内核自己会分片/发 PTB ⇒
   真实触发路径可能就是"永远不会"。`OversizedFirst` 为空**不是**证据。
3. **`ReadSize` 的口径是"缺省对 = 上限对"**：`DefaultMtu = MtuHardLimit`、`DefaultMaxFrame = MaxFrameHardLimit`，
   即缺省直接把两格顶到官方上限。这是既有行为（值没改，一直是 1400/1500），本批改的是**它出现在几个地方**。
   ⇒ 任何"降 MTU 换小包"的新需求都要走新把手，而不是改这两个常量（改了会让 §四 的区间与出声文案一起漂移）。
4. **种子块的残余边界（明说没修）**：若 profile 的 `mtu` 被改成非缺省值（今天**没有**这个把手），
   种子 `mtu:` 行仍写缺省值，与实际接口 MTU 不同源。桥侧以 `clash_bridge_start` 入参为准 ⇒ 不影响数据面，
   只影响"落盘文本与实际是否说同一件事"。
5. **Go 侧那两处 `if mtu == 0` 未同步**（§九）：本机无工具链。今天不可达，但不是已收的债。
6. **同类项未修**：`Parse` 里 `<clientIpV6>` 的非法值仍**静默**回落缺省
   （`if (rawV6 != null && IsIpv6Literal(rawV6)) config.ClientIpV6 = rawV6;`）。
   本批只收数值区间；地址字面量的"回落判据 + 出声通道"要和 `IsIpv6Literal` 的接受集一起设计，单独立项，不顺手做半截。
7. **`ipv6ClientAddress` 等 settings 侧把手**若配了非法值，出声路径不在这条通道里（本批未覆盖，属 1.0.137 之后评估）。

---

## 十二、收尾判据（下批开工前先过一遍）

- 四夹具 **546 PASS / 0 FAIL**；`Tools\YamlShapeTest` 409 PASS（含 `MtuShapes136()` 的 15 条）。
- Debug 与 Release 各 `-t:Rebuild` 一遍，**0 警告 0 错误**，无警告记账。
- `Package.appxmanifest` = `1.0.136.0`。
- 生产代码里 `1400` / `1500` 只在 `VpnPluginConfig.MtuHardLimit` / `MaxFrameHardLimit` 两处定义，其余全是引用。
- `mtu` / `maxFrame` 的处置只在 `ParseFrameSizes` 一处；`Parse` 末尾不得再有减法兜底。
- Docs/73 §七.6 与 Docs/74 §七.5 那两句已就地订正（MTU 单一来源 = 已完成；回程 PTB = **撤回**，理由在本文 §六）。
- 未验清单（§十一）随批传递，不得在装机前写成"IPv6 彻底修好"。
