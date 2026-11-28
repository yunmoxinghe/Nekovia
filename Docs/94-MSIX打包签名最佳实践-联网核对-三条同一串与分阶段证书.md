# 94-MSIX 打包签名最佳实践（联网核对）：三条同一串、分阶段证书、产物与事件日志判据

日期：2026-11-19
由头：上一轮 `0x8007000B`（Docs/93）不是孤例，是"一个身份被两处赋值"这类错误的典型症状。
本篇只收**官方口径 + 本仓库逐条对照**，不新造规范。

## 一、官方分阶段口径（那张表值得记住）

| 阶段 | 微软建议的签名方式 | 关键含义 |
| --- | --- | --- |
| 本地开发和测试 | 自签名证书（WinApp CLI 或 PowerShell + SignTool） | 只对"显式信任了这张证书的机器"有效 |
| 分发给测试人员（侧载） | 自签名证书 + 接收方先信任证书 | 把 `.cer`（仅公钥）给对方装进 `LocalMachine\TrustedPeople` |
| 生产分发 | Azure 工件签名（原 Trusted Signing）；不可用时买 OV 证书 | 私钥不进构建机，信誉挂身份而非证书 |
| Microsoft Store 分发 | **提交时由商店签名** | 无需 CA 证书、无需 pfx/cer；商店会用微软证书**替换**包上任何既有签名 |

三条容易记反的推论：

1. **商店包不需要"受信任证书"。** 商店会重签，所以本地给商店包签名只是为了"让包自洽、能被 MakeAppx/上传链处理"，
   不是为了让用户信任。本仓库 1.0.158 用一次性自签商店身份证书出包，合法性没有问题。
2. **侧发包才需要"信任链"。** 本机 `EDF4E8E0…`（`CN=gold`）那张已经在 `TrustedPeople` + `Root`，这才是它能
   装到本机的原因，跟"商店身份对不对"是两件事。
3. **Azure 工件签名对个人开发者有地区限制**（目前仅美国、加拿大；组织限美/加/欧/英）。国内个人开发者现实选项
   仍然是"商店重签"或"OV 证书"。这条别写进计划当默认方案。

## 二、三条硬规则（都能落成判据）

**R1 · 同一串。**
源清单 `Identity/@Publisher` == 构建期证书的 Subject == 真正签名那张证书的 Subject。
任何一处单独赋值，结果都是 `0x8007000B`（事件 ID 150：清单发布者名称必须与签名证书使用者名称完全匹配）。

**R2 · bundle 内同一身份。**
`.msixbundle` 内各包的清单除 `Identity/ProcessorArchitecture` 外必须一致；`MakeAppx` 只接受"同 identity（Name/Publisher/Version）"的包。
⇒ 同一版 x64 与 arm64 必须来自同一次清单生成；不许一份侧发身份、一份商店身份。

**R3 · 私钥不进仓库、不进包。**
`.pfx` 只放本机或 CI 密钥库；默认口令类证书（`password`）按一次性处理；若真泄露要轮换 —— 删文件不等于撤销历史。

## 三、逐条对照本仓库

| 规则 | 现状（一手读数） | 结论 |
| --- | --- | --- |
| R1 | 源清单 `CN=A19C62A9…`、产物 `CN=gold`、签名证书 `CN=A19C62A9…` | **破**（Docs/93），根在 `csproj:237` 的 pfx |
| R2 | x64 与 arm64 来自同一次清单生成，Publisher 同 | OK，但要维持"同一次生成" |
| R3 | `.gitignore:28` 有 `*.pfx`；`git ls-files` 未跟踪该 pfx；1.0.162 的 msix 内**无** `.pfx/.cer/.p12` | OK（已核） |

R1 的最小修法（不是唯一解，但最省事）：让 pfx 只在侧发档出现，而不是常驻配置。

```xml
<PackageCertificateKeyFile Condition="'$(UapAppxPackageBuildMode)'=='SideloadOnly'">ClashUWP_TemporaryKey.pfx</PackageCertificateKeyFile>
```

一句话记：**StoreOnly 档不许有 pfx，SideloadOnly 档才给 pfx。**
好处不只是"少一次手改"：漏改清单时故障会变成**显性**的"Publisher ≠ 证书"，而不是被 pfx 悄悄把清单改掉、
最后只在签名那一步冒出"unexpected internal error"。

## 四、报错时的固定看诊顺序

1. **事件日志先说人话**：`事件查看器 → 应用程序和服务日志 → Microsoft → Windows → AppxPackagingOM →
   Microsoft-Windows-AppxPackaging/Operational`，取最新错误事件：
   - 150 → 清单 Publisher ≠ 证书 Subject（R1 破）
   - 151 → 签名哈希算法与包块映射不一致（`/fd` 用错）
   - 152 → 包内容与块映射不符（包被改动/损坏，需重新生成）
2. **SignTool 加 `/debug`**：看证书链、身份过滤与时间戳细节。
3. **定位是"包"还是"证书"**：把同一份包复制到临时目录，分别用两张证书各签一次 —— 上一轮就是靠这一步把
   0x8007000B 钉死在身份上，而不是去查 sandbox/targets 版本。
4. **把时间戳单独排除**：先不带 `/tr` 试签，过了再加。正式分发再按官方口径带时间戳
   （工件签名 `https://timestamp.acs.microsoft.com`；OV 证书 `http://timestamp.digicert.com`，`/td SHA256`）。
5. 别把 VS 的 `SignTool Error: An unexpected internal error has occurred.` 当驱动层故障 —— 它只是被压扁的
   HRESULT，原始码在 `Error information:` 后面那行。

## 五、签完必须验的三件产物（退出码不算判据）

1. 包内清单 `Identity/@Publisher` == 本次目标身份（逐字，大小写一致）；
2. 每个 `.msix` 的 Authenticode 状态 `Valid`，signer Subject 同串；
3. 目标档位的最终产物存在：StoreOnly → `.msixupload`；SideloadOnly → `.msixbundle` + `_Test` 目录。
4. 提交商店前再跑一遍 WACK（官方建议，能提前暴露清单/兼容性问题）。

## 六、与本仓库两套身份的关系（别把它当"异常"）

两套身份是本项目常态（Docs/90 §四）：本机 `CN=gold` + pfx `EDF4E8E0…`，商店 `CN=A19C62A9…` + 一次性证书。
真正的风险不是"有两套"，而是**同一棵树里两套同时在场**。所以最稳的纪律是：

- 清单 Publisher 是**唯一真相**，出哪份包就只改这一格，出完改回；
- 构建期证书（pfx / 一次性商店证书）只由档位决定，不跟清单抢方向盘；
- 每次出包都按 §五 验产物 —— 身份这件事，抄录不算核验。

## 七、出处

- 对 MSIX 包进行签名：端到端指南（分阶段表 / Store 重签 / 工件签名 / 时间戳）
  https://learn.microsoft.com/zh-cn/windows/msix/package/sign-msix-package-guide
- SignTool 已知问题与故障排除（0x8007000B 与事件 150/151/152 对照）
  https://learn.microsoft.com/zh-cn/windows/msix/package/signing-known-issues
- MSIX troubleshooting guide（Publisher 必须与证书 subject 逐字段一致；WACK）
  https://learn.microsoft.com/en-sg/windows/msix/msix-troubleshooting-guide
- Security guidance · winapp CLI（pfx 不入库、不打包；默认口令视为一次性）
  https://learn.microsoft.com/en-au/windows/apps/dev-tools/winapp-cli/security
- MSIX 应用包要求（商店重签；bundle 内除 ProcessorArchitecture 外清单必须一致）
  https://learn.microsoft.com/zh-cn/windows/apps/publish/publish-your-app/msix/app-package-requirements
- How to bundle MSIX packages（MakeAppx 只收同 identity 的包）
  https://learn.microsoft.com/ga-ie/windows/msix/packaging-tool/bundle-msix-packages
