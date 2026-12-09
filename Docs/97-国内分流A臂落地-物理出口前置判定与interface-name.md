# 97-国内分流 A 臂落地：物理出口前置判定 + 内核接口名显式落地（1.0.163 本机测试包）

日期：2026-11-22
依据：`Docs/96-国内分流修复操作手册-DNS角色与物理出口.md` §四 阶段 A
交付：`ClashUWP/AppPackages/ClashUWP_1.0.163.0_Test/ClashUWP_1.0.163.0_x64_arm64.msixbundle`（65,195,384 B，已签名）

> ★【2026-12-09 命名订正】产品名已改为 **Nekovia**；下面的**当前代码路径**已换成 `Nekovia/...`。
> 本文记录的 1.0.163 产物路径、包内 `ClashUWP.dll`、`CN=gold` 签名等是**当时的事实**，按原样保留；
> 包身份 `8B8CC4F4.ClashUWP` 是 Partner Center 预留值，不随产品改名。

---

## 一、一句话结论

把"物理出口是谁"的判定从 Go 侧**启动后枚举**改到 C# 侧**`VpnChannel.Start` 之前**用默认路由取证，
并把结果显式写成 mihomo 的顶层 `interface-name`，同时在起桥/复用/换网/热重载四条路上用
`PATCH /configs` 把同一份记录写回 `dialer.DefaultInterface`。

**这一批同时关掉了一条一直存在的漏洞**：mihomo `executor.ApplyConfig`
（v1.19.32 `hub/executor/executor.go:412`）**无条件**执行
`dialer.DefaultInterface.Store(config.General.Interface)`。我们此前生成的 `config.kernel.yaml`
里**没有** `interface-name` 这一格 ⇒ 每次 `ApplyConfig` 都把桥侧刚 `Store` 的网卡名清成空串。
也就是说快照里的 `BoundIface=WLAN` 只反映"Go 枚举到了什么"，**不是内核实际绑定**（96 篇 §1.1 的
"BoundIface 骗人"这次拿到了源码级解释）。

---

## 二、与 96 篇的偏差（必须明说）

96 篇 §四 要求"把接口名显式传给 Go（`MihomoBridge` 只扩展 ABI）"。**本批没有改 Go 源码、没有重建
`clash_bridge.dll`**，原因是本机当前的构建前提不成立：

- `go env GOMODCACHE` = `C:\Users\gold\go\pkg\mod`，**该目录不存在**（mihomo 及依赖全无缓存）；
- 全盘没有 `gcc.exe`（`C:\msys64` 只剩一个 `IHGW`，VS 18 也没装 LLVM/clang）；c-shared 交叉编译必须有 gcc；
- `proxy.golang.org` 与 `goproxy.cn` 都连不上（`goproxy.io`/阿里云镜像是通的，但模块全量重下 + 装
  130 MB 的 mingw 才能出 112 MB 的桥，属于"为了改一行要重建整条工具链"）。

所以本批走的是**语义等价、落地更少**的一条：接口名走 mihomo 自己的权威键 `interface-name`
（`config/config.go:434` 的 `RawGeneral` 根级键，`executor.go:412` 的同一个 `Store`），C# 侧只负责
"判定"和"写这一格"，不再让任何一方"再枚举一次"。**Go 侧 `detectDefaultInterface` 仍在，只在 C#
判定降级时当兜底，并在日志里出声**（96 篇 §4.1.5 的降级口径保住了）。

⇒ 96 篇 §九.2 里"若改了 Go 桥，还需确认新 `clash_bridge.dll` 进包"这条**本批不适用**：
包内 `clash_bridge.dll` 与 1.0.159 同源未变，判据见 §五。

若后续要回到 96 篇的 ABI 写法，前置条件是：装 mingw + 重建 `GOMODCACHE` + 复现
`go build -buildmode=c-shared`（现有 DLL 的构建信息是 `go1.27.1`，本机 Go 版本恰好一致）。

---

## 三、改了哪里（每条都只留一处判定）

| 文件 | 改动 | 判据 |
| --- | --- | --- |
| `Nekovia/Vpn/PhysicalEgress.cs`（新） | UDP 探针取**默认路由选中的源地址** → 映射到网卡（名/`IF_INDEX`/网关/状态）；落 `LocalState\physical-egress.txt`；给出 `物理出口选择=… source=pre-start-default-route` 日志行 | 只认正证据：源地址属于哪张卡的单播地址；源地址落在自家 `ClashUWP` L3 接口、网卡非 Up、探针给出多个源地址（存在更具体路由）⇒ 判**不可用**，空名降级 |
| `Nekovia/Vpn/ConfigAuthority.cs` | 新增应用权威行：顶层 `interface-name`（`Pin`/`App`），值来自 `PhysicalEgress`，带 `AcceptExisting`（去引号比对） | 只在不降级时加行；空名 ⇒ 一个字节不写 |
| `Nekovia/Vpn/KernelConfig.cs` | `Transform(... , string interfaceName = "")`；`ApplyTopRows` 从"改一格就 return"改成**逐格累加** | 顶层现在有两行（`ipv6` + `interface-name`），旧写法只会落地第一行 —— 这条不改，`interface-name` 会被静默跳过 |
| `Nekovia/Vpn/ClashVpnPlugin.cs` | ① `Connect` 里在 `VpnChannel.Start` **之前**采一次并传进改写器；② 起桥后（冷启动/常驻复用）用同一份记录 `PATCH`；③ 换网重绑前**重新采集**（名字与 `IF_INDEX` 都比），重绑成立后再 `PATCH`；④ `RestoreInterfaceBindingAsync` 的取值次序改为"显式参数 → 本次记录 → Go `BoundInterface()` → 上次快照"；⑤ 快照新增 `Egress=`（与 `BoundIface=` 分列）；⑥ `NetworkFollow` 基线改读同一份记录 | 冷启动：`interface-name` 由 `ApplyConfig` 落地；常驻复用：那条路**不重跑 `ApplyConfig`**，`PATCH` 才是真正的写手；降级时只出 warn、不 `PATCH` |
| `Nekovia/Backend/SubscriptionReload.cs` | 前台热重载同源：读 `physical-egress.txt` 的 `Name`，经 `ReadPersistedName()` 复核（`Authoritative=1` + 该网卡**现在还在且 Up**）后才传进 `Transform` | 不传的后果是把插件刚钉好的出口在热重载那一刻清空（同一个开关两种行为） |
| `Tools/DnsConfigTest/Stubs.cs` | 补 `Nekovia.Backend.SubscriptionManager` 的 `ActiveKey/NameKey` 一对常量桩 | 这是**既有红灯**（工作区里 `LocalSettings.cs` 已引用前台键，夹具没链）——本批跑离线测试时它先炸，补桩后全绿 |
| `Tools/YamlShapeTest/Program.cs` | 新增 `InterfaceNameShapes96()` 七条断言 | 见 §四 |

**日志口径**（96 篇 §4.2）：通道 `egress`；行格式
`物理出口选择={name} ifIndex={n} gateway={gw} source=pre-start-default-route 原因=… 证据=…`；
降级行 `物理出口选择=未知；pre-start 结果不可用；退回接口枚举（非权威） 原因=… 证据=…`。
`iface-bind` 保留原样（`PATCH interface-name=… -> 200/4xx`），会话日志新增 `evt=egress`，
换网重绑行新增 `egress=… ifIndex={旧}→{新}`。

---

## 四、离线证据（本机跑过，全绿）

- `Tools\run-offline-tests.cmd` ⇒ **ALL OFFLINE TESTS PASSED**（含原生 IpPacket、DnsConfig、
  YamlShapeTest、会话词表/状态通道/退出请求等全部组）。
- 新增的七条断言（`iface-name:` 前缀）：
  1. 顶层补 `interface-name: "WLAN"`（值带引号，带空格的友好名不拆行）；
  2. **`ipv6: false` 与 `interface-name` 同时落地**（旧 `ApplyTopRows` 只落第一行，这条正是它的回归）；
  3. 空名 ⇒ 一个字节不加（降级口）；
  4. 同值再改写 ⇒ 幂等（不重复插入、不改引号）；
  5. `interface-name: "以太网 2"` 仍是单行；
  6. 订阅原文写了无引号的同值 ⇒ 认下不改；
  7. 订阅原文是别的卡 ⇒ 钉成本次出口。
- 编译：`winapp run --no-launch -c Debug` 的构建阶段 ⇒ **0 错误**（14 个 CA1416 老警告，属历史存量）；
  Release 打包构建 ⇒ **0 错误**（28 个同名警告）。
- 包内 `ClashUWP.dll` 的 UTF-16 字面量里能找到 `physical-egress.txt` / `物理出口选择` /
  `net-rebind:` / `bridge-reuse` / `iface-bind` ⇒ 新代码确实进了包（不是"只编了源码没打包"）。

**没做到的**：`winapp run --no-launch -c Debug` 的**部署**这一步失败了 ——
项目模式下它要求输出目录有 `AppxManifest.xml`（本工程的布局在 `Appx\` 下且不含资产），
`AppxManifest.xml(172,27): 0x80070002 … 找不到初始屏幕图像 [SplashScreen.png]`。
这是工具形态与本工程打包布局不匹配，**不是本次代码问题**；96 篇 §九.2 那条"静默部署成功"本批按
"编译通过 + 出包并验证签名/载荷"代替，真机验证改由测试包承担（§七）。

---

## 五、包读数（XML DOM 读数，不是原文 grep）

| 核验项 | 读数 | 判据 |
| --- | --- | --- |
| bundle 路径 | `ClashUWP/AppPackages/ClashUWP_1.0.163.0_Test/ClashUWP_1.0.163.0_x64_arm64.msixbundle` | — |
| 大小 | 65,195,384 B | 与 1.0.159（64,9xx,xxx）同量级 |
| 签名 | `Get-AuthenticodeSignature` = **Valid**，`CN=gold`，`EDF4E8E0A70864E1F82376012ADE32DAD509DE9F` | 清单 Publisher 同为 `CN=gold` ⇒ 同一家族 `y0tg80em3rma2`，可升级已装 1.0.159 |
| 证书信任 | CurrentUser/LocalMachine 的 TrustedPeople + Root 四处都在 | 双击即可装，不需要再导证书 |
| bundle Identity | `8B8CC4F4.ClashUWP / CN=gold / 1.0.163.0` | 版本 163 > 已装 159 ⇒ 升级不是降级 |
| bundle 组成 | x64 52,458,042 + arm64 12,411,303 + `scale-100/125/150/400` 四个资源包 | 与已装 1.0.159 **同形状** ⇒ 不触发"资源包缺失/降级" |
| 内层 x64 Identity | `8B8CC4F4.ClashUWP / CN=gold / 1.0.163.0 / ProcessorArchitecture=x64` | 与 bundle 一致 |
| 能力 | `internetClient, internetClientServer, privateNetworkClientServer, networkingVpnProvider` | 与 1.0.159 逐字相同 |
| 载荷 | `ClashUWP.dll` 21,339,648 B、`BSJB` 不存在 | 真 native AOT（比 1.0.158 的 21,330,944 大 8,704 B，与本次新增代码吻合） |
| 桥 | `clash_bridge.dll` 未重建（与 1.0.159 同一份） | 本批未改 Go，§二 已说明 |
| 打包身份的两格 | 清单 `Publisher` 出包前临时改为 `CN=gold`，**出完已改回** `CN=A19C62A9…` | AGENTS/90 篇的"两份包两套身份"纪律 |
| 出包配方 | `POST /build`（VS 18 MSBuild）：`SideloadOnly` + `GenerateAppxPackageOnBuild=true` + `IncludePublishItemsOutputGroup=true` + `AppxBundle=Always` + `x64\|arm64` + `GenerateTemporaryStoreCertificate=false` + **`AppxPackageSigningEnabled=true`** | 最后这一格是关键：csproj 里是 `False`（商店档用），侧发档必须显式置 true，否则出一份 `NotSigned` 的 bundle（本批第一次就踩到了） |

---

## 六、未验（下一轮必须回答）

1. **`Egress=` 的读数对不对**：本机现在是 Wi-Fi + 可能的虚拟卡环境，真机日志要能看到
   `物理出口选择=WLAN ifIndex=… gateway=192.168.… source=pre-start-default-route`，
   并且与用户实际在用的那张卡一致。插件进程是 AppContainer，`System.Net.Sockets` 的 UDP
   `connect` 在**真 plug-in 进程**里能不能拿到源地址，本批**没在真机上验过**（拿到不到会走降级行，
   不会崩，但也就等于没修好）。
2. **`PATCH` 是否真的改了内核绑定**：只有 `iface-bind … PATCH interface-name=WLAN -> 200` 这一行
   还不够，96 篇 §5.4 的判据是 DNS/DoH 的**实际出口**。下一步用 DNS 查询源端口/网卡归属，
   或直接看自环是否消失。
3. **国内分流的用户可见结论**（96 篇 §十一）：国内域名是否不再经代理、节点连通是否保住。
   **这条只能由装机测试回答，本篇不给结论。**
4. 常驻复用那一支（`ResidentBridge=true`）必须单独测一次：它的 `PATCH` 是唯一写手，
   如果 `ApplyConfig` 之后没被覆盖，会在 `iface-bind` 里看不到 `bridge-reuse` 那一行。

---

## 七、测试步骤（给装机测试用）

1. 装 `ClashUWP_1.0.163.0_x64_arm64.msixbundle`（证书已受信，双击 / `Add-AppxPackage` 均可）。
2. 连一次（非常驻）⇒ 看 `logs/plugin.log`（或 `app.log`）里 `egress` 通道：
   - 首行 `物理出口选择=… source=pre-start-default-route`；
   - 随后 `/configs` 的 `PATCH interface-name=… -> 200`。
3. 断开再连一次（常驻桥复用）⇒ 必须有 `via=bridge-reuse` 的 `iface-bind` 行，
   且 `dataface-plugin.txt` 里 `Egress=` 与 `BoundIface=` 允许不同（`Egress` 才是权威）。
4. 拔网/换网（Wi-Fi→有线）⇒ `net-follow` 的"重绑"行必须带 `egress=… ifIndex=旧→新`，
   后面跟一条 `net-rebind:…` 的 PATCH。
5. 前台点一次「重载」⇒ 看 `config.kernel.yaml` 里 `interface-name` 还在（这说明前台读到了同一份记录）。
6. 判"修好"的唯一口径仍是 96 篇 §六 的用户可见结论：国内域名直连、节点可用、不再自环。
   只看 `BoundIface=WLAN` 不算数（本批已证它从来不代表内核绑定）。
