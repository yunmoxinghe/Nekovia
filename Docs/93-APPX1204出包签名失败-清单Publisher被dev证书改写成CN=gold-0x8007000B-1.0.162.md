# 93-APPX1204 出包签名失败：清单 Publisher 被 dev 证书改写成 CN=gold，商店一次性证书签不上（0x8007000B）

日期：2026-11-19
触发：VS 里跑 Release / ARM64 / StoreOnly（`.csproj.user` 就是 StoreOnly），错误列表给出

```
错误(活动) APPX1204 Failed to sign '…\win-arm64\Upload\ClashUWP_1.0.162.0_scale-100.msix'.
          SignTool Error: An unexpected internal error has occurred.
```

报错位置（一手，本机文件）：`microsoft.windows.sdk.buildtools.msix\1.7.260930100\build\Microsoft.Windows.SDK.BuildTools.MSIX.Packaging.targets:2056`
—— 即 `_CreateUploadResourcePackages`（:2033）里对**资源包**的那次 `WinAppSdkSignAppxPackage` 调用。

## 一、一句话结论

包内 `Identity/@Publisher` 是 `CN=gold`（本机侧发开发身份），而 StoreOnly 档自动生成的一次性商店证书
Subject 是 `CN=A19C62A9-1AA6-44AB-9F57-2DE6C380D9C9`（商店身份）。两者不相等 ⇒ SignTool 报
`0x8007000B`（Event ID 150），VS 再包装成 APPX1204。

源头那一行是 `ClashUWP.csproj:237`：

```xml
<PackageCertificateKeyFile>ClashUWP_TemporaryKey.pfx</PackageCertificateKeyFile>
```

清单生成任务收到了这张 Subject=`CN=gold` 的 pfx，把**源清单里的商店 Publisher 改写成了 `CN=gold`**。

## 二、一手读数

| 对象 | 读数 | 判定 |
| --- | --- | --- |
| 源 `ClashUWP\Package.appxmanifest:48` | `Publisher="CN=A19C62A9-1AA6-44AB-9F57-2DE6C380D9C9"`，`Version="1.0.162.0"` | 商店身份（本次为出商店包改的） |
| `Package.StoreAssociation.xml:3` | `<Publisher>CN=A19C62A9-1AA6-44AB-9F57-2DE6C380D9C9</Publisher>` | 与源清单一致 |
| 生成清单 `bin\arm64\…\win-arm64\AppxManifest.xml:44` | `Publisher="CN=gold"` | **与源不一致** |
| 打进 `ClashUWP_1.0.162.0_arm64.msix` 的 `AppxManifest.xml` | 同为 `CN=gold` | 不是"只看中间文件"的误判 |
| `ClashUWP\ClashUWP_TemporaryKey.pfx` | Subject=`CN=gold`，thumbprint `EDF4E8E0…D509DE9F`，HasPrivateKey=True | 本机开发证书 |
| `ClashUWP.csproj:237` | `PackageCertificateKeyFile=ClashUWP_TemporaryKey.pfx` | 唯一带 `CN=gold` 的构建输入 |
| `ClashUWP.csproj:113` + `.csproj.user` | `GenerateTemporaryStoreCertificate=True` + `UapAppxPackageBuildMode=StoreOnly` | 会生成一次性商店证书（Subject 取自 StoreAssociation） |
| 产物签名状态 | 1.0.160 / 1.0.162 的 arm64 与 x64 四个 `.msix` 全部 `NotSigned`；`BundleArtifacts\Upload` 只有两个 txt，没有 `.msixupload` | 整条上传链在签名这一步断掉 |

生成清单与源清单逐行比对，差异只有 `Identity` 那一格（Publisher 被换成 `CN=gold`、补了
`ProcessorArchitecture`），其余注释、`uap17:UpdateWhileInUse`、`1.0.162.0` 都是本次改动后的新内容
⇒ **是这次生成时被改写，不是拿了旧文件。**

## 三、原始错误码复现（不是推测）

把 `ClashUWP_1.0.162.0_scale-100.msix` 复制两份到 `%TEMP%\clashsigntest`（仓库产物一个字节没动），
用 `Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe` 各签一次：

| 试签所用证书 | 输出 |
| --- | --- |
| `CN=gold / EDF4E8E0…`（= csproj:237 那张 pfx） | `Successfully signed`，exit 0 |
| `CN=A19C62A9… / FDF80AAA…`（商店身份那一张） | `Error: SignerSign() failed (-2147024885/0x8007000b)` + `SignTool Error: An unexpected internal error has occurred.`，exit 1 |

⇒ 与 VS 上报逐字同形。微软口径：`0x8007000B` 的内部错误对应 **Event ID 150 —— 应用清单发布者名称
必须与签名证书的使用者名称完全匹配**（Learn: SignTool 已知问题 / MSIX troubleshooting guide）。
⇒ 同一份包，只换证书一个成一个不成，说明包本身完好，错在"清单发布者与证书主体不配对"。

## 四、根因链

1. **清单生成阶段**：`_GenerateCurrentProjectAppxManifest`（:3512）调用
   `WinAppSdkGenerateAppxManifest` 时，把 `CertificateFile="$(PackageCertificateKeyFile)"` 一并给了任务（:3556）。
   源清单写的是商店身份，但传入的证书 Subject 是 `CN=gold` ⇒ 产物清单的 `Identity` 被改写。
2. **签名阶段**：StoreOnly 档 `BuildAppxUploadPackageForUap=true` + `GenerateTemporaryStoreCertificate=true`
   ⇒ `_ValidateSigningCertificate`（:560）按 StoreAssociation 的 Publisher 建一次性商店证书
   （Subject=`CN=A19C62A9…`），并在同一 target 里把 `PackageCertificateKeyFile` 清空（:581-583）。
3. **两者叠加**：包 `CN=gold` + 证书 `CN=A19C62A9…` ⇒ `0x8007000B` ⇒ APPX1204。
   失败落在资源包，但同一批主包同样没签上，整条 StoreOnly 链（bundle / symbol / `.msixupload`）都没走完。
4. **为什么 1.0.158 能出商店包**（Docs/90 §6.2：清单与 signer 都是 `CN=A19C62A9… / FDF80AAA…`）：
   那次走的是 Docs/90 §五 的显式命令行配方，其中 `PackageCertificateKeyFile=` 是**空**
   （Docs/90 :137）。pfx 一回到配置，清单就被它带着走 ⇒ "pfx 置空"不是可选项，是让两套身份不打架的前提。

一句话判据：**源清单 Publisher、构建期证书 Subject、真正用于签名的证书 Subject，三者必须是同一串。**

## 五、修法（按这次要出哪种包二选一，均在 VS 里改、VS 里跑）

**A. 要商店上传包（清单 `CN=A19C62A9…` + StoreOnly）**
删掉（或条件化）`ClashUWP.csproj:237` 的 `PackageCertificateKeyFile`。
之后清单生成收不到 pfx ⇒ 产物保持 `CN=A19C62A9…`；一次性商店证书 Subject 也是同一串 ⇒ 签名通过。

**B. 要本机侧发升级包（清单 `CN=gold` + pfx `EDF4E8E0…`）**
清单 `Publisher` 改回 `CN=gold`，pfx 留着，同时关掉商店档
（`UapAppxPackageBuildMode=SideloadOnly` 或 `GenerateTemporaryStoreCertificate=false`），
否则一次性商店证书又会来配 `CN=gold` 的清单。本机侧发仍按 Docs/30 用 `FB3309A6…` 重签。

## 六、复验判据（三条都要过，不能只看退出码）

1. `bin\arm64\…\win-arm64\Upload\AppxManifest.xml` 的 `Identity/@Publisher` == 本次目标身份的串；
2. 四个 `.msix` 的 `Get-AuthenticodeSignature` 全为 `Valid`，signer Subject == 同一串；
3. `AppPackages\` 下出现本次版本的 `.msixupload`（或 `.msixbundle`，取决于档位）。

## 七、顺带读数

- 报错只落在 `_scale-100.msix`，但 1.0.160 与 1.0.162 的 arm64 / x64 主包也全未签名 ⇒ 不是资源包单独的问题。
- 就算签过去了，这批包身份是 `CN=gold`，上传 Partner Center 会按 Docs/90 §一 的原样退
  （"无效软件包发布者名称：CN=gold（预期：CN=A19C62A9…）"）。这次签名失败反而把一份传不上去的包拦在了本地。
- 别绕道：不改 NuGet 缓存里的 targets，也不手签 `bin` 里的 msix —— 手签会让 Upload 里出现一份与构建链无关的
  签名状态，下一次 bundle 步骤照旧拿未签输入。

## 八、未验与待办

- 未验（本篇属强推定）：`WinAppSdkGenerateAppxManifest` 在收到 `CertificateFile` 时改写
  `Identity/@Publisher` 的具体代码路径。判据是"源 `CN=A19C62A9…` / 产物 `CN=gold` / 任务确实收到该参数"三格并存。
  删行重跑后若产物仍是 `CN=gold`，说明还有第二个改写源，回来再查。
- 待办：按 §五 A 或 B 在 VS 里改一行并重跑一次"创建应用包"，按 §六 三条收口。

## 九、修复记录（2026-11-19，按 §五 A）

**改了哪一行**（`ClashUWP\ClashUWP.csproj:236` 附近）：

```xml
<PackageCertificateKeyFile Condition="'$(UapAppxPackageBuildMode)' == 'SideloadOnly'">ClashUWP_TemporaryKey.pfx</PackageCertificateKeyFile>
```

原来是无条件赋值。现在 **StoreOnly 档这一格为空，SideloadOnly 档才给 pfx**。
清单 `Package.appxmanifest` 与 `ClashUWP_TemporaryKey.pfx` 文件本身都没动。

**求值核对**（`dotnet msbuild -getProperty:PackageCertificateKeyFile`，只做求值、不跑目标）：

| 传入档位 | `PackageCertificateKeyFile` 求值 |
| --- | --- |
| `UapAppxPackageBuildMode=StoreOnly` | 空 ✔（正是 `.csproj.user:5` 的现状） |
| `UapAppxPackageBuildMode=SideloadOnly` | `ClashUWP_TemporaryKey.pfx` ✔ |
| 不传档位 | 空 ✔（宁可不给，也不让它去改写清单） |

**为什么这样就通**（本条链上的三个事实，均为一手读数）：

1. `Packaging.targets:319-321`：`StoreOnly`（且非 Debug）⇒ `BuildAppxUploadPackageForUap=true`；
   `:310-315`：`SideloadOnly` ⇒ `false`。
2. `csproj:113` `GenerateTemporaryStoreCertificate=True` + 上一条 ⇒ `:569`
   `WinAppSdkGenerateDisposableSigningCertificate` 会按 `StoreAssociationFile` 建一次性商店证书
   （Subject=`CN=A19C62A9…`），并把 thumbprint 灌进 `PackageCertificateThumbprint`（`:572`）。
3. pfx 为空 ⇒ 清单生成收不到 `CertificateFile`，源清单的商店 Publisher 不被顶掉 ⇒ 包内 Publisher 与
   一次性证书 Subject 同一串 ⇒ 签名通过。

**顺带的好处**：`:581-583` 那步"先清空 pfx 再校验"的时序依赖不再起作用 ——
再也不会出现"清单生成先跑、pfx 后清空"这种只在某个入口才成立的顺序。两种档位各自自洽：

| 档位 | pfx | 一次性商店证书 | 清单 Publisher | 结果 |
| --- | --- | --- | --- | --- |
| StoreOnly | 空 | 生成（`CN=A19C62A9…`） | `CN=A19C62A9…` | 同串 |
| SideloadOnly | `CN=gold` | 不生成（upload 标志为 false） | `CN=gold`（由 pfx 带入） | 同串 |

**还没做的一步**：本批只改了配置并做了求值核对，**没有跑打包**（部署/出包按项目规则走 VS）。
请在 VS 里重跑一次「创建应用包」StoreOnly，然后按 §六 三条验收：

1. `bin\arm64\…\win-arm64\Upload\AppxManifest.xml` 里 `Identity/@Publisher` 应为 `CN=A19C62A9…`；
2. 四个 `.msix` 的 `Get-AuthenticodeSignature` 全 `Valid`，signer Subject 同一串；
3. `AppPackages\` 下出现 `ClashUWP_1.0.16x.0_*.msixupload`。

若第 1 条仍是 `CN=gold`，说明还有第二个改写源（见 §八 的未验项），回来再查。

