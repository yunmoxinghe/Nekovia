# 88 · MSB4036 的根在 VS 给 UseUwp 工程钉死的 MSIX 工具链上；本批顶到 1.7.260930100（主应用 1.0.147.2 → 1.0.148.0）

本批只做一件事：把「打商店包时报 `未找到"WinAppSdkSignAppxPackageBundle"任务`」这条 **MSBuild 侧的拼写缺陷**
用一个属性顶掉。不动 `.csproj.user` 的打包模式，不动签名策略，不动清单资产。

---

## 1. 现场（一手：本机文件逐行读过）

报错落点 `microsoft.windows.sdk.buildtools.msix\1.7.20250806.1\build\Microsoft.Windows.SDK.BuildTools.MSIX.Packaging.targets:2326`。

| 判据 | 读数 | 出处 |
| --- | --- | --- |
| 被调用的任务名 | `WinAppSdkSignAppxPackageBundle` | `Packaging.targets:2326`（在 `_CreateUploadResourcePackages` :2303 内） |
| 同文件声明的签名任务 | 只有 `...Crypto.WinAppSdkSignAppxPackage` | `Packaging.targets:58` |
| 声明过 Bundle 版签名任务吗 | **全文件 0 处 UsingTask** | 同上，逐行扫过 |
| 该 target 的进入条件 | `BuildAppxUploadPackageForUap == 'true'` 且 `AppxBundleResourcePacksProducingPlatform == $(PackageArchitecture)` | `:2306-2308`，后者默认取 `AppxBundleLastPlatform`（`:4647`） |
| 谁把 upload 打开 | `UapAppxPackageBuildMode`：StoreOnly / CI / StoreAndSideload → `true`（`:321-327`）；SideloadOnly → `false`（`:311-317`）；命令行未显式设 BuildMode 时 `:1580-1586` 默认关掉 | 同文件 |
| 本机当前档位 | `UapAppxPackageBuildMode=StoreOnly` | `ClashUWP/ClashUWP.csproj.user` |

⇒ 这解释了上游那个"奇怪"的形状：**侧载档永远不炸，商店档/CI 档才炸**。
上游 `microsoft/WindowsAppSDK#5820`（area-Packaging，2026-02-06 关闭）的复现步骤是
"清单里加 `scale-100` 缩放视觉资产即复现、删掉即好"——因为资源包批处理项只有真出 scale 资源时才非空；
重复单 `microsoft-ui-xaml#10793` / `#10683`，maintainer 记修在 `1.7.251221100`。

### 1.1 还没钉死的一格（写清楚，不含糊）

`:2326` 那个任务元素自带条件 `'$(AppxPackageSigningEnabled)' == 'true'`，而本工程 `ClashUWP.csproj:103` 是
`AppxPackageSigningEnabled=False`，VS 引擎求值实测也是 `False`：

```
MicrosoftWindowsSDKBuildToolsMSIXPackageVersion : 1.7.260930100
MsixTaskAssembly            : ...\microsoft.windows.sdk.buildtools.msix\1.7.260930100\build\..\tools\net472\Microsoft.Windows.SDK.BuildTools.MSIX.dll
BuildAppxUploadPackageForUap: true
AppxPackageSigningEnabled   : False
```

⇒ 命令行 MSBuild 执行到该元素时理应跳过它；而哥哥报的条目是「错误(**活动**)」，那是 VS 项目系统
**求值期**错误列表，不等于构建真跑到了 `:2326`。到底是"只挂在活动列表里"还是"VS 创建应用包向导
在构建期把 signing 置真、真阻断商店档"，要靠一次 VS 实测分辨。**本批的改法两种情形都消**（新版 targets 里
那个名字根本不存在了），所以不必先把这一格猜死再动手。

---

## 2. 根因归属：不是本工程，是 VS 兜底的版本号

VS 18（2026 Community）
`MSBuild\Microsoft\WindowsXaml\v18.0\8.21\Microsoft.Windows.UI.Xaml.CSharp.ModernNET.Targets`：

- `:302` — `MicrosoftWindowsSDKBuildToolsMSIXPackageVersion` 在自身为空时兜底成 **`1.7.20250806.1`**；
- `:343` — 再以 `IncludeAssets="build" PrivateAssets="all" IsImplicitlyDefined="true"` 的隐式
  `PackageReference` 注入。

`:302` 带 `Condition="'$(...)' == ''"` ⇒ **工程侧先赋值就能顶掉**，这正是本批唯一的改动面：

```xml
<PropertyGroup>
  <MicrosoftWindowsSDKBuildToolsMSIXPackageVersion>1.7.260930100</MicrosoftWindowsSDKBuildToolsMSIXPackageVersion>
</PropertyGroup>
```

★ 顺带纠正一条我中途说错的判据：本工程的 `obj\project.assets.json` 里**根本没有 Microsoft.WindowsAppSDK**
（依赖是 `Reactor.Uwp` + `Microsoft.Windows.CsWinRT`），所以"WindowsAppSDK.Base 要求 MSIX ≥ 1.7.251221100，
因此旧版是被谁误钉的"这条推理对本工程不成立——版本号就是 VS 给的，与 Docs/87 之前 csproj 注释里
那句"VS 给 UseUwp 工程钉的就是 1.7.20250806.1"一致。

---

## 3. 版本选型：为什么不选"刚修拼写"的那一版

对三个版本的 targets 做了**任务名交叉扫描**（`UsingTask` 声明集 vs 全部 `<WinAppSdk*>` 调用点）：

| 版本 | 未声明的任务调用 | `_GenerateAppxUploadSymbolPackage` 有 `DependsOnTargets=_EnsurePdbCmfExeFullPath` 吗 |
| --- | --- | --- |
| 1.7.20250806.1 | `WinAppSdkSignAppxPackageBundle @ :2326` | 无 |
| 1.7.251221100 | 0 处 | **仍无** |
| 1.7.260930100 | 0 处 | **有**（`:2773`） |

（三个版本都还有一个 `WinAppSdkWin32Manifest`，那是 `ItemGroup` 里的**项名**不是任务，属扫描器误报。）

⇒ 选 `1.7.260930100`：它同时把 Docs 里挂着的 **MSB4044**（`MsPdbCmfExeFullpath` 未赋值）根因修掉，
`csproj` 里那个 `ClashUwpEnsurePdbCmfExeFullPath` 兜底 Target 因此从"必需"降为"保险"——**保留不删**，
谁把版本号改回 VS 默认它立刻又是必需的。原来记的"救不回的一半"（bundle 链上 `:3039` 那个 sideload
`.appxsym` 静默不出）按新版判据应当随换版恢复，这条**没上机验过，属推断**。

`1.7.260930100` 在本机 NuGet 缓存里 nupkg + `tools/net6.0` + `tools/net472` 任务 DLL 齐全，无网也能还原
（镜像上另有更新的 `1.7.261102100`，但本机没缓存，离线不可依赖）。

---

## 4. 明确不做的事

- **不改 `.csproj.user` 的 StoreOnly**。把 `BuildAppxUploadPackageForUap` 关成 false 能绕开坏 target，
  但那是"躲"不是"修"，代价是商店档不再产出 `.msixupload` / 资源包。
- **不手改 NuGet 缓存里那份 targets**（上游 thread 里有 GitHub Action 打完 restore 改文件的偏方）。
  污染全机其它工程，下次还原即失效。
- **不删清单里的 scale-\* 视觉资产**。上游有人靠删图标"解决"，代价是多 DPI 磁贴。

---

## 5. 验证账

| 项 | 状态 |
| --- | --- |
| VS 引擎 `MSBuild -t:Restore -p:RestoreForce=true`（Release/x64） | 通过；`project.assets.json` 解析到 `Microsoft.Windows.SDK.BuildTools.MSIX >= 1.7.260930100`，`nuget.g.props` 导入的也是 260930100 |
| 有效属性求值（VS 引擎） | 见 §1.1 四行读数 |
| Debug\|x64 纯编译（VS 引擎，不部署） | `exit=0`，`-v:q` 零输出（0 错误 0 警告） |
| MSIX 全链（bundle / symbol package / .msixupload） | **未验证** —— 必须哥哥在 VS 里跑一次「项目 → 生成/发布 → 创建应用包」StoreOnly 档 |
| 界面 | 一行都没眼睛看过（本批不涉及呈现层） |

### 5.1 本批自伤一次，记录以免重犯

先用 `dotnet restore` 做过校验，结果 `obj\project.assets.json` 被写成**不含任何 BuildTools/MSIX 条目**的图——
`dotnet` CLI（SDK 10.0.403）不导入 `Program Files\Microsoft Visual Studio\18\...\MSBuild\Microsoft\WindowsXaml\`
下那套私有 targets，隐式 `PackageReference` 整条都不存在。已用 VS 自己的 `MSBuild.exe -t:Restore -p:RestoreForce=true`
重做还原纠正。
⇒ **本工程的还原/编译校验只能用 VS 的 MSBuild.exe，不能用 `dotnet` CLI**。

---

## 6. 欠账（不在本批范围内，只登记）

工作区在我动手前就是脏的（`git status` 314 项），`Package.appxmanifest` 里除本批版本行外，还带着
**1.0.132 → 1.0.147** 的未提交改动和 VisualElements 磁贴（`ShortName="clash"`、`Square71x71Logo`、
`Square310x310Logo`、`ShowNameOnTiles`）那一批。Docs 最新编号是 87（对应 1.0.143），
即 **1.0.144–1.0.147 无档**。本批不代填那三批，只把 1.0.148 记全。
