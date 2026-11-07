# 77 · `ip version error` 的原文出处：官方六站链 + 出厂桥库的字节取证 + 两条被说反的口径（1.0.137）

本篇只干一件事：把"档 1 把 v6 字面量节点掐死"这句话背后的**那句原文到底从哪来、能不能在我们的桥里看到、
以及它会不会顺手印进 API 正文**三件事一次说清，并把此前台账里两处**说反的**就地订正。
配置层的档位语义不在本篇（那是 Docs/68），本篇是**取证与出处**。

版本口径：现读 **mihomo v1.19.32**（与 `go.mod` 钉的版本一致）。
两条通道互相对过：本地全量副本 `D:\fluentapps\tmp\mihomo-full`，以及 `gh api` 按同一 tag 取的原文 ——
本轮引用的**每一个行号都在本地副本里重读并 `sed` 打印过**，两通道逐字一致。

---

## 一、结论（先给可引用的六条）

1. **原文是一条可逐字定位的链，不是孤立字符串**：`ip version error` 定义在
   `component/resolver/resolver.go:43`（`ErrIPVersion`），它由 `:74` 产生，
   被 `component/dialer/dialer.go:400` 包成 `dns resolve failed: %w`，
   再由出站协议层装饰成 `%s connect error: %w`（或 `%s`），
   最后由 `tunnel/tunnel.go:627 logMetadataErr()` 以 **warning** 级打成一行日志。六站，行号见 §二。
2. **我们的档 1 走的是"改道"那一站，不是"v6 关闭"那一站**：顶层 `ipv6: false` ⇒ `DisableIPv6=true` ⇒
   `LookupIPWithResolver:165` 把不带族后缀的 `tcp/udp` 改道到 `LookupIPv4WithResolver` ⇒ v6 字面量在 `:74` 死 ⇒
   所以拿到的是 **`ip version error`**；对称的 `ipv6 disabled`（`ErrIPv6Disabled`，`:44`）只在
   network 已被写成 `tcp6/udp6` 时从 `:107/:108` 出来。**两句不同，别再当同一件事说**（§二.4）。
3. **这一行只出现在内核日志流里，REST 拿不到原因**：`GET /proxies/{name}/delay` 在拨号失败时
   必然 `delay == 0` ⇒ 走 `hub/route/proxies.go:135-143` 的
   `newError("An error occurred in the delay test")` ⇒ 正文是
   `{"message":"An error occurred in the delay test"}`。
   ★ 旧写法（本篇初稿前的代码注释）说正文是空对象 `{}`，**作废**，理由见 §五.2。
4. **测速/健康检查不会印这一行**：`adapter/provider/healthcheck.go:183` 是
   `_, _ = p.URLTest(…)` —— 错误**直接丢弃**，前后只有两行 Debug（`:182`/`:184`）。
   ⇒ Docs/68 §十一.3 那句"每轮 url-test 都拿一次 `ip version error`，只在内核 warning 里出声"**是错的**，
   已就地订正（§五.1）。
5. **出厂桥库里确实带着这些字节**：`clash_bridge.dll`（112,392,267 B，md5
   `9d40e491330e93acd29b5eb2cbc754b1`，仓库里五份副本逐字相同）里
   `ip version error` 命中 1 处（offset 32,769,894）、`dns resolve failed: %w` 1 处、
   `An error occurred in the delay test` 1 处、`connect error` 系列 **5 个不同字面量**、
   `ipv6 disabled` 1 处。⇒ **源码同版本 + 字节在库内**成立；
   **运行时看到那一行仍未取证**（§六）。
6. **捞日志时"一次拨号出几行"由协议决定**：`shouldStopRetry`（`tunnel/tunnel.go:723-734`）认得
   `ErrIPVersion` ⇒ `%w` 那批协议一次拨号**只出一行**；而 vmess/vless 的装饰是
   `%s connect error: %s` + `err.Error()`（链断）⇒ 同一原因会**重试到十次、出十行**（§四）。
   ★ 我们订阅里那 4 个 v6 字面量节点是 hysteria2 ×3 + tuic ×1，它们**连 `connect error` 那层装饰都没有**
   （`hysteria2.go:292` 把 `outbound.dialer.DialContext` 直接交给 QUIC），
   ⇒ 形状应是以 `dns resolve failed: ip version error` 收尾的一行，**照这个形状去找**。

---

## 二、六站链（逐字行号）

| 站 | 位置 | 逐字内容（现读） |
| --- | --- | --- |
| ① 定义 | `component/resolver/resolver.go:42-44` | `ErrIPNotFound = errors.New("couldn't find ip")`／**`ErrIPVersion = errors.New("ip version error")`**／`ErrIPv6Disabled = errors.New("ipv6 disabled")` |
| ② 产生 | `component/resolver/resolver.go:59` `LookupIPv4WithResolver` → `:69 ParseAddr` 成功、`:73 !ip.Is4()` → **`:74 return []netip.Addr{}, ErrIPVersion`** | "拿 v6 字面量去要 v4" |
| ②′ 对称产生 | `:106 LookupIPv6WithResolver` → `:107 if DisableIPv6 { :108 return nil, ErrIPv6Disabled }`；`:120` ParseAddr 是 v6 就放行、否则 **`:124 return nil, ErrIPVersion`** | 两个不同的串，见 §二.4 |
| ③ 改道 | `:155 LookupIPWithResolver` → **`:165 } else if DisableIPv6 { return LookupIPv4WithResolver(ctx, host, r) }`** | 我们档 1 的入口 |
| ④ 包装 | `component/dialer/dialer.go:380 parseAddr()`（由 `:41 DialContext` 的 `:53` 调用；`:43-50` 会按 `WithOnlySingleStack` 把 network 改写成 `tcp4/tcp6/udp4/udp6`）→ `:393/:395/:397` 三选一 → **`:400 return nil, "-1", fmt.Errorf("dns resolve failed: %w", err)`** | 第一层装饰 |
| ⑤ 协议层 | `adapter/outbound/socks5.go:53/74/96/108`、`trojan.go:223/231/245/253`、`shadowsocks.go:171/225`（另有 `:182 (restls)`、`:188 (jls)`）、`shadowsocksr.go:71`、`snell.go:121`、`sudoku.go:323`、`http.go:52/66`、`gost_relay.go:42`（UDP 那支 `:59`）＝ `%s connect error: %w`；`vmess.go:409/417/430/438/604`、`vless.go:355/363/376/384` ＝ **`%s connect error: %s` + `err.Error()`** | 第二层装饰；vmess/vless 在此**断链** |
| ⑥ 成行 | `tunnel/tunnel.go:627 logMetadataErr()`：`:629`（无规则）`log.Warnln("[%s] dial %s %s --> %s error: %s", …)`；`:631`（有规则）多一段 `(match %s/%s)` | **等级 = warning** |

### 2.1 为什么"这一行是 log.Warnln"决定了取证方式

`log/log.go:18-19` 的 `init()` 里 `log.SetOutput(os.Stdout)` —— 我们宿主进程（`!VpnHost`，无头）
没有控制台，所以 stdout 那一路**在装机上读不到**；另一路是 `log/log.go:14-15` 的
`logCh`/`source` 与 REST `GET /logs`（`hub/route/server.go:124`）。
⇒ 出口只有 `/logs`，也就是界面的「内核日志」按钮与 `debug logs`（`MihomoController.RunLogStreamAsync`）。
⇒ 又因为等级是 **warning**，我们的缺省 `log-level: info` 下 `/logs` **照样推**；
抬 debug 是为了看别的（绑卡那类：`component/dialer/bind_windows.go:26` 的 `fmt.Errorf("bind4: %w", err)`
走的是 Debug）。

### 2.2 门是"谁写进来的"，不是"配置的缺省"

`component/resolver/resolver.go:30-32` 的包级变量**缺省就是 `true`**（注释逐字：
"default value is true"），但它总会被 `hub/executor/executor.go:396`
（`updateGeneral` 里 `resolver.DisableIPv6 = !general.IPv6`）覆盖；
而 `general.IPv6` 来自 `config/config.go:483 DefaultRawConfig()` 的 `:488 IPv6: true`（→ `:785` 进 `Config.General`）
⇒ **顶层 `ipv6` 不写 = `DisableIPv6=false` = 放行 v6**，这就是 Docs/68 说的"档 0 的'不写'= 上游默认（不是关）"的三条落点。
热重载另有一条窄一点的：`hub/route/configs.go:396-398` 是 `if general.IPv6 != nil { resolver.DisableIPv6 = !*general.IPv6 }`
（PATCH 的 `configSchema.IPv6` 是 `*bool`，`configs.go:55`）⇒ **PATCH 里不带这个键就不动它**。
★ 附带一条读数口径：`GET /configs` 报的 `ipv6` 字段是 `hub/executor/executor.go:159` 的
`IPv6: !resolver.DisableIPv6` —— 它读的是**那个运行期全局变量**，不是 YAML 文本。

### 2.3 还有一处同样产生 `ErrIPVersion`（本轮不采用，记账）

`dns/resolver.go:346-356`（`(*Resolver).lookupIP`）：host 能 `ParseAddr` 时按 `dnsType` 判族，
`A` 配 v6 字面量 / `AAAA` 配 v4 字面量 ⇒ `:355 return []netip.Addr{}, resolver.ErrIPVersion`。
这条走的是内核 DNS 服务本身，不是节点服务器地址解析；
**档 1 装机只观察到通用 503，不能仅凭状态码把它归到 §二.1-③ 这条改道**：503 正文不带原因串，
`ErrIPVersion` 与其它拨号失败在 REST 层不可区分。源码链与桥库字节只能证明这条路径**存在**；
桥内运行时是否真的走到它，仍以 §六 的 `/logs` 取证为准。

### 2.4 两句串各对应一条路（本批最容易说反的地方）

| 观察到的串 | 触发条件 | 位置 |
| --- | --- | --- |
| `ip version error` | 节点 server 是 **v6 字面量**，且 `DisableIPv6=true`，且 network **不带族后缀**（`tcp`/`udp`） | `resolver.go:165 → :59 → :74` |
| `ip version error` | 节点 server 是 **v4 字面量**，但 network 被强制成 `tcp6/udp6`（`prefer` = `IPv6Only`，`adapter/outbound/base.go:155-163` → `dialer.go:43-50`） | `resolver.go:106 → :124` |
| `ipv6 disabled` | network 已是 `tcp6/udp6` **且** `DisableIPv6=true` —— 在函数第一行就拒，连 ParseAddr 都不做 | `resolver.go:107-108` |

⇒ **档 1 装机只看到通用 503；第一行那个串来自独立二进制 clean-room 与静态链预期，尚未在桥内运行时捞到**
（订阅里 4 个节点是 v6 字面量、YAML 没写 `ipv6:`/`single-stack` 那类把手，所以若桥内走到该链，
预期是第一行；这只是待验路径，不是桥内实测）。以后若看到 `ipv6 disabled`，说明**节点侧带了强制族**
的字段，是另一条路，别回来改本篇的链。

---

## 三、出厂桥库的字节取证（可复现命令）

对象：`Tools/mihomo-bridge/clash_bridge.dll` —— 与下列四份是**同一文件**（逐字节）：
`ClashUWP/bin/x64/{Debug,Release}/net10.0-windows10.0.26100.0/win-x64/clash_bridge.dll`、
`ClashUWP/bin/{Debug,Release}/net10.0-windows10.0.26100.0/win-x64/publish/clash_bridge.dll`。

```
md5sum 与 stat -c%s（Git Bash，无自制脚本，AGENTS.md §2）
  112392267  9d40e491330e93acd29b5eb2cbc754b1   ×5
grep -aob "<字面量>" clash_bridge.dll      # 只读，输出偏移
```

| 字面量 | 命中数 | 首个 offset | 上下文（前后各取若干字节，可判相邻关系） |
| --- | --- | --- | --- |
| `ip version error` | 1 | 32,769,894 | `…couldn't find ip`‖`ip version error`‖`pkg/buffer.chunk…`（`:42` 与 `:43` 两个 `errors.New` 的串在 rodata 里**相邻**，`couldn't find ip` 落在 32,769,878，差 16 B） |
| `dns resolve failed: %w` | 1 | 32,836,040 | `…SKIP_SYSTEM_IPV6_CHECK`‖`dns resolve failed: %w`‖`unsupported network %s…` |
| `connect error` 系列 | 5 | 32,815,026 起 | `%s connect error: %w`(32,815,026)、`%s connect error: %s`(32,815,086)、`%s udp connect error: %w`(32,861,755)、`%s (jls) connect error: %w`(32,887,499)、`%s (restls) connect error: %w`(32,924,371) |
| `An error occurred in the delay test` | 1 | 33,000,315 | `%s: duplicate group name`…‖`An error occurred in the delay test`‖`External controller serve error: %s` |
| `ipv6 disabled` | 1 | 32,744,569 | — |
| `github.com/metacubex/mihomo/component/resolver` | 63 | — | 符号/包路径出现 63 次（说明 resolver 包确实被链进来） |

★ **两条读数口径，否则会把自己的证据读成倍数**：
① Go 会把**相同的字符串字面量合并**，所以"`connect error` 命中 5"= **5 个不同形状**（含 `%w`/`%s`/`(jls)`/`(restls)`/`udp`），
**不是** 5 个调用点。调用点实数（本轮现读，§二 第⑤站）：
`grep -rn 'connect error: %w"' adapter/outbound/*.go` = **19 处 / 8 文件**，
`grep -rn 'connect error: %s"' …` = **11 处**（vmess/vless 那批），
`grep -rn 'connect error' …` = **30 处 / 10 文件**（含 `(jls)`/`(restls)`/`udp` 那三个变体）。
② 字节在库内只证明**这个字符串被链进来了**，不证明运行时真会走到那一行 ——
运行时那一步仍是未取证（§六），**别把本节写成"桥内已证实会印"**。

---

## 四、一次拨号出几行（协议相关）

`tunnel/tunnel.go:739 retry[T any](ctx, ft, fe)`：`:741 for i := 0; i < 10; i++` →
`:742 t, err = ft(ctx)` → `:744 if err != nil {` → **`:745 fe(err)`**（`fe` 就是 `logMetadataErr`，
调用点在 TCP 那支 `:608`、UDP 那支 `:472`）→ **`:747 if shouldStopRetry(err) { return }`** → 否则 `:749 s.Wait(ctx)` 后继续。

`shouldStopRetry`（`:723-734`）认四种错误并**立即停止重试**：
`ErrIPNotFound`(`:724`)、**`ErrIPVersion`(`:727`)**、`ErrIPv6Disabled`(`:730`)、`loopback.ErrReject`(`:733`)。

| 协议 | 第⑤站的装饰 | `errors.Is(err, ErrIPVersion)` | 一次拨号的日志行数 |
| --- | --- | --- | --- |
| ss / ssr / snell / sudoku / trojan / http / socks5 / gost | `%s connect error: %w` | 成立 | **1 行**（第一次失败即停止重试） |
| vmess / vless | `%s connect error: %s` + `err.Error()` | **不成立**（链被摊平） | 最多 **10 行**（每次重试都打一行） |
| hysteria2 / tuic | 无 `connect error` 层，bare `return nil, err`；`hysteria2.go:292` 把 `outbound.dialer.DialContext` 交给 QUIC | 成立 | **1 行**，且行尾是 `dns resolve failed: ip version error` |

⇒ 我们订阅里那 4 个 `ipv6-高速-*` 节点属第三行 ⇒ **抬 debug、捞 30 s 也只会希望看到一行**；
数行数时先认协议。★ 顺带一条既有的取证纪律：同一动作在日志里可能是一轮多行，**计数要去重**（Docs/72 §九.7 同族）。

---

## 五、两条被说反的口径（就地订正）

### 5.1 "每轮测速都会拿到一句 `ip version error`" —— 错

Docs/68 §十一.3 第 2 条原先写：4 个 v6 节点同时在 `自动选择`(url-test) 与 `故障转移`(fallback) 组里，
"每轮测速都拿一次 `ip version error`，只在内核 warning 里出声"。现读源码：

- `adapter/provider/healthcheck.go:178-186`：`:182 log.Debugln("Health Checking, proxy…")` →
  **`:183 _, _ = p.URLTest(ctx, url, expectedStatus)`**（错误丢弃）→ `:184 log.Debugln("Health Checked, proxy: …, alive: %t, delay: %d ms uid: {%s}")`。
  ⇒ 健康检查这条路**不产生**任何 dial 失败日志行，只产生两行 Debug。
- `adapter/outboundgroup/groupbase.go:237 URLTest`（组级）只往 map 里收 delay，
  失败侧只有 `:285`/`:293` 两行 Debug（`first failed` / `failed count: %d`）与
  `:295` 一行 Warn（"because %s failed multiple times, activate health check"，那是**触发健康检查**，不是原因串）。

⇒ 正确说法：**这 4 条节点在 url-test/fallback 里表现为"永远失败、delay 无值"，
但失败原因不落日志**；原因串只在**真流量**拨号失败时由 `logMetadataErr` 出（§二 第⑥站 + §四）。
Docs/68 §十一.3 已就地订正并指向本篇。

### 5.2 "delay 接口的 503 正文是空对象 `{}`" —— 作废

本篇初稿前的代码注释（`MihomoController`）写过：`render.JSON(w, r, err)` 里 `err` 是 `*fmt.wrapError`
（字段不可导出）⇒ 正文 `{}`，以此解释装机只看到 503。现读两支：

- `hub/route/proxies.go:128 delay, err := proxy.URLTest(ctx, url, expectedStatus)`；
  `:135 if err != nil || delay == 0 {` → `:136 StatusServiceUnavailable` →
  `:137 if err != nil && delay != 0 { :138 render.JSON(w, r, err) } else { :140 render.JSON(w, r, newError("An error occurred in the delay test")) }`。
- `adapter/adapter.go:166 URLTest` 是**命名返回** `(t uint16, err error)`：
  `:210 instance, err := p.DialContext(ctx, &addr); if err != nil { return }` ⇒ 拨号失败时 `t` 从未被赋值 = **0**；
  `t` 只在拿到响应后于 `:277 t = uint16(time.Since(start)/time.Millisecond)` 赋值（`:278-282` 还把 0 抬成 1）。

⇒ 拨号失败这一支**必然** `delay == 0` ⇒ 走 `newError(...)`，正文是
`{"message":"An error occurred in the delay test"}`（`hub/route/errors.go:12-24`：
`HTTPError{ Message string \`json:"message"\` }`）；`:138` 那支对"拨号失败"**走不到**。
⇒ 结论没变、机制换了：**原因串不在 API 正文里**（不管正文是固定话术还是 `{}`），
但引用时要用"固定话术"这一支，`{}` 那句已在 `MihomoController.cs` 注释里作废。

---

## 六、还没做的那一步（唯一缺口）

**桥内运行时捞到那一行 —— 仍未做。** 已成立的是：同一 v1.19.32 源码 + 同一条 `executor` 初始化路径 +
§三 的字节证据 + 装机上档 1 的行为等价（Docs/70 §四：同组 v6 字面量节点 `delay` 回 503、同组 DIRECT 200）。
未成立的只有一件：**我们链进插件的那个桥，在真流量拨 v6 字面量节点失败时，`/logs` 里真的推出一行
`[TCP] dial ipv6-高速-… --> … error: dns resolve failed: ip version error`**。

要闭合需要（**都需要用户单独批准，本批一条都没做**）：

1. 一次档 1 的拨号窗口（`settings.txt` 的 `ipv6=1`，断开再连一次生效）；
2. 一条**真流量**进隧道并命中该 v6 字面量节点（§四：hysteria2/tuic 只需一次连接，不必抬 debug；
   抬 debug 只在想看 `bind4:` 那类时才需要）；
3. 窗口内点界面「内核日志」按钮（或 `debug logs`）抓 `/logs` ≥ 10 s。
   ★ 纪律：`debug-cmd.txt` 未经明确指定**一条不写**（本篇不给可直接粘贴的命令文件）；
   收工判据照旧 —— `rasdial` 空、`nrpt=0`、`settings.txt` 的 `ipv6=` 落回缺省（缺键 = 默认档 2）。

**判据写法（到时照此读）**：
- 捞到 → 档 1 的代价从"行为等价"升级为"原文一致"，Docs/68 §八 与 Docs/70 §五 那两行可以划掉；
- 捞不到但有 503 → 优先怀疑**根本没发起拨号**（路由/规则没把这条流量交给该节点），
  而不是怀疑 §二 的链；
- 捞到 `ipv6 disabled` → 见 §二.4，说明节点带了强制族，属另一条路。

---

## 七、顺带读到、但本篇不处理的（记账）

1. `adapter/outbound/hysteria2.go:195-199`：`option.UdpMTU == 0` 时取 `1200 - 3 = 1197`，
   注释逐字写它来自"quic-go's MaxDatagramSize"。⇒ 我们的 `mtu=1400`（Docs/75）**管不到这一层**：
   v6 QUIC 出站自己把数据报限到 1197。这条对"v6 大包"那格有直接意义，**本轮未追**（仍挂 1.0.136 之后的未验清单）。
2. `config/config.go:1680-1684 parseIPV6()`：`if !rawCfg.IPv6 || !verifyIP6() { FakeIPRange6 = ""; Tun.Inet6Address = nil }`，
   而 `verifyIP6()` 在 `config/utils.go:189` 读 `SKIP_SYSTEM_IPV6_CHECK`（`strconv.ParseBool(os.Getenv(…))`）
   —— 与 Docs/68 §三 一致，本轮复核行号无变；`SKIP_SYSTEM_IPV6_CHECK` 这个串也在出厂 dll 里（offset 32,836,018）。
3. **绑卡那一路的闸门**（本轮现读，未装机、未抬 debug）：
   `component/dialer/bind_windows.go:39 bindControl` 的 `:42`
   `if err == nil && !addrPort.Addr().IsGlobalUnicast() { return }` —— 这里 `address` 是 Go 交给
   `Control` 的**本地**地址（不是远端），⇒ 本地地址不是全局单播时**直接不 bind**，
   于是 `bind4: %w`（`:26`）那一行根本不会出现：**"没有 `bind4:`"≠"bind 成功"**。
   远端的同类闸门在 `component/dialer/bind.go:55 fallbackBindIfaceToDialer` 的 `:56`
   （`if !destination.IsGlobalUnicast() { return nil }`）。
   ★ Go 的 `IsGlobalUnicast()` 把 ULA 也算全局单播（Docs/68 末口径），我们的泄漏面判据只认 `2000::/3`
   ⇒ 两个谓词别混读；§六 那次窗口若顺带抬了 debug，读 `bind4:` 时要先认这条静默分支。

4. **本篇没有兑现 Docs/75 §十一 第 7 项**：那行写的是"`ipv6ClientAddress` 等 settings 侧把手若配了非法值，
   出声路径不在这条通道里（属 1.0.137 之后评估）"。1.0.137 是**取证与措辞订正批**（零行为改动），
   没碰那个把手 ⇒ **该项仍开着**，且它的性质与 1.0.132/133 那条"回落要点名出声"同族，
   下次要动就按那一批的纪律做（单一来源 + 出声 + 夹具），别单点塞 `null` 分支。

---

## 八、本批改动与验证

代码（**全部是注释/界面文案，零行为改动**）：

| 文件 | 改了哪一处 |
| --- | --- |
| `ClashUWP/Backend/Mihomo/MihomoController.cs` | `RunLogStreamAsync` 的 summary：★【1.0.137】六站链 + 四条结论（warning 级 / 测速不出声 / delay 固定话术 / 行数按协议）+ 出口两条 + 未取证声明；原 § Docs/76 引用改 Docs/77 |
| `ClashUWP/Vpn/LocalSettings.cs` | 档 1 代价那段的出处表述：从"四站"改成可定位的链（含 `:165 改道` 与 `shouldStopRetry`），并把"delay 不带原因串"落到固定话术 |
| `ClashUWP/Frontend/MainComponent.cs` | 两处界面文案（装机实测状态、档 1 代价注）：去掉"官方 clean-room 原文"这种含糊归属，明写"只出现在内核 warning 日志流 / delay 接口不回它 / 桥内运行时取证仍未做" |

文档就地订正（本篇之外动过的每一处，逐条可对）：
`Docs/68` = §十一.3 第 2 条（url-test 那句划掉重写）、§十一 末"外推边界"段（补两块垫脚、结论不变）、
§八 现用表"桥内也产出同一句"那行（改成分层读数）、§八 历史表"4 个节点每轮测速"那行（括号内那句订正）、
§十二.2 第 3 条（该行何时出、出几行、503 正文怎么读）与第 6 条（"日志里没有"的两条静默分支）；
`Docs/70` = §四 末"但另一行不能宣布 closes"那段、§七 未验表该行；
`Docs/72` §六 第 4 项；`Docs/73` §七 第 7 项；`Docs/74` §七 第 6 项；
`Docs/22` = 三档对照表的档 1 行（补两串不同 warning 的分别）与 §1.0.129 clean-room 订正那段（加本篇指针）。
★ 代码注释里"正文是空对象 `{}`"那处旧写法已由本篇 §五.2 作废，`MihomoController.cs` 同步改掉。

验证（本轮实际跑过的，不外推）：

- 源码侧：§二/§四/§五 引用的**每一个行号**都用 `sed -n` 在本地副本打印并逐字比对；
  出站装饰层的计数（`%w` 19 处 / 8 文件、`%s` 11 处、合计 30 处 / 10 文件）见 §三 口径①。
- 字节侧：§三 表格是 `md5sum` + `stat -c%s` + `grep -aob` 的**实际输出**（五个 offset 与上下文串都取自 `dd` 打印）。
- `gh api search/code` 在本机**再次不可信**（对 `(jls) connect error` 返回 `total_count=0`，而源码里确有）
  ⇒ 判"某符号在上游存在与否"只认 clone/副本本地 grep，沿用 Docs/72 §八.5 口径。
- C# 侧：`Tools/run-offline-tests.cmd` 四夹具全量 + Debug/Release `-t:Rebuild` 各 0 警告 0 错误（结果见 §九）。
- **未做**：装机、拨号、写 `debug-cmd.txt`、抬 debug —— 本篇没有运行时结论，§六 是唯一缺口。

---

## 九、验证读数（离线，本轮实际跑完）

四夹具全量（`Tools/run-offline-tests.cmd`，输出按 `===` 头分段计数）：

| 夹具 | 条数 |
| --- | --- |
| YAML line-shape guards（1.0.75 起，含 1.0.134–1.0.136 那三批） | 409 |
| DnsConfig parse / validate / pool cascade（1.0.40） | 109 |
| Subscription name header parsing（1.0.72） | 18 |
| IpPacket checksum / multicast（G7） | 10 |
| **合计** | **546 PASS / 0 FAIL**，脚本尾行 `ALL OFFLINE TESTS PASSED` |

★ **546 与 1.0.136 那批逐格相同** —— 本批（1.0.137）**没有新增夹具，也不该有**：
改动全是注释与界面文案，没有新的纯函数或新的判定规则可钉。
⇒ 这一条读数在这里的作用是**反向证据**：证明改注释没有把行为带跑。
（要钉住本篇结论本身，能钉的只有"运行时捞到那一行"，而那需要拨号窗口 ⇒ 归 §六，不归夹具。）

主工程两次全量重建（VS18 Community 的 MSBuild，`-t:Rebuild`，日志写到 `%TEMP%`，不落在仓库里）：

| 配置 | 结果 |
| --- | --- |
| `ClashUWP.csproj -p:Configuration=Debug -p:Platform=x64` | exit 0；`warning`/`error` 计数 **0 / 0**；产物 `ClashUWP\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\ClashUWP.dll` |
| `ClashUWP.csproj -p:Configuration=Release -p:Platform=x64` | exit 0；`warning`/`error` 计数 **0 / 0**；产物 `…\bin\x64\Release\…\ClashUWP.dll` |

★ 本批动了三处 XML 文档注释（`MihomoController.cs` 那段里含 `<c>`、`&amp;&amp;`、`&lt;`），
0 警告即证明转义没有破注释；**没有**留"已知警告记账"（[[feedback-no-warning-debt]]）。

版本：`Package.appxmanifest` 已 bump 到 **`1.0.137.0`**；★**本批未打包、未装机**
（装机与逐批提交是同一次待批准动作，见任务 #21）。
`Docs/75 §十一` 那条"1.0.136 未装机"的边界在本批**同样成立** —— 本机装的仍是 **1.0.133.2**。
