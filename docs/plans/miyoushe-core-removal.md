# Core 侧米游社协议副本摘除计划

> 状态：**计划，未开工**。开工前过用户这关。
> 前置：`BeginQrLogin` 接线完成，插件能真签到。
> 上游决议：AGENTS.md「米游社插件化」一节的架构红线与摘除顺序。

## 一、这份计划要解决什么

架构红线要求「与米游社协议相关的一切代码禁止出现在主程序」。现在主程序里还躺着一份从原型期留下的直连实现（`src/DragonButler.Core/Miyoushe/` 15 个文件 + `src/DragonButler.App/Miyoushe/` 7 个文件），它是迁移来源，不是终态。

这份计划回答三件事：**哪些文件删、哪些测试跟着走、删完怎么证明协议逻辑在主程序里真的归零了**。

### 「归零」的判据（可执行，不靠感觉）

主程序范围内（`src/DragonButler.Core/` 与 `src/DragonButler.App/` 下除 `Miyoushe/` 与 `Plugins/` 之外的全部文件，加上 `src/DragonButler.PluginContract/` 全部）搜索下列特征串，**命中数必须全为 0**：

| 特征串 | 代表什么 | 当前实测 |
|---|---|---|
| `miyoushe.com` | 接口域名 | 0 |
| `x-rpc` | 米游社专属请求头族 | 0 |
| `ddxf5qt290cg` | DS 签名盐 | 0 |
| `cookie_token` | 凭证字段名（出现在协议与脱敏两处） | 0 |
| `app_version` | 签名参数 | 0 |

主程序里唯一允许出现的米游社相关字样是界面文案（卡片标题、状态行），不含域名、盐、头名、签名函数名。

`mihoyo` 一词允许出现，当前唯一命中是 `src/DragonButler.App/M1/BgiRunSession.cs:109` 的 `"AppData","LocalLow","miHoYo","原神","output_log.txt"`——那是 BetterGI 的日志路径，与米游社协议无关，**不列入检查**。

契约包单独一条硬检查：`src/DragonButler.PluginContract/` 下 `http` / `https` 出现 0 次、无任何 32 位以上 hex 字面量、无 `Sign` 开头的公开方法。契约只允许 DTO 与接口。

## 二、先纠两处清单错误

AGENTS.md 现有的摘除清单把 `SignOutcome`、`MiyousheCredential`、`Redact` 一并列进了「协议类」，按那份清单执行会**编译不过**。实测依据：

1. **`SignOutcome` 必须留。** `src/DragonButler.App/Miyoushe/PluginMiyousheBackend.cs:78` 的 `SignInAsync` 直接 `return new SignOutcome { ... }`，`IMiyousheBackend.cs:31` 的返回类型就是它，`MiyoushePanel.cs` 与 `MiyousheRunner.cs` 也用它。它是**界面与后端之间的结果 DTO**，不是协议。
2. **`MiyousheCredential` 必须留。** `src/DragonButler.Core/Plugins/HostCredentialBroker.cs` 在 L68/L100/L131 调 `CredentialVault.Load/Save`、L72 用 `MiyousheCredentialEnvelope`。凭证由主程序持有（架构红线明写「主程序持有 `CredentialVault`」），DTO 跟着留在主程序侧天经地义；插件只拿 `CredentialHandle`。
3. **`Redact` 必须留。** `MiyousheJournal.cs` 与 `MiyousheStatus.cs:46` 都调 `Redact.Line`，而这两个类在「留着不删」名单里。`Redact` 做的是按字段名抹掉 `stoken=` / `uid=` 这类值的**日志脱敏**，不含 URL、不含盐、不含签名——它是日志工具，不是协议。注意 `src/DragonButler.Core/Plugins/PluginCatalog.cs:348` 有一个**同名私有** `Redact`（抹掉 URL 的 `?` 之后部分），与这个 `DragonButler.Core.Miyoushe.Redact` 无关，别混。

这三条不是「顺便放宽」，是清单与代码对不上时以代码为准——否则摘除当天必然编译红，然后被迫临时加 `#pragma` 或留空壳，那才是真违约。

## 三、逐文件处置

### A. 删除（协议本体，接线完成后删）

`src/DragonButler.Core/Miyoushe/`：

| 文件 | 字节 | 删的理由 | 谁在用（删前必须清掉） |
|---|---|---|---|
| `MiyousheApi.cs` | 14299 | 签到 / 换凭证接口调用 | 仅 `DirectMiyousheBackend` 经 `MiyousheSignService` 间接 |
| `MiyousheEndpoints.cs` | 2881 | 接口 URL 常量 | 同上 |
| `MiyousheHttp.cs` | 4921 | 请求头、UA、cookie 拼装 | 同上 |
| `MiyousheQr.cs` | 10008 | 扫码会话状态机 | `MiyousheQr.Parse.cs` / `.Swap.cs`、`MiyousheLoginWindow`、`QrBitmap` |
| `MiyousheQr.Parse.cs` | 9293 | 二维码响应解析 | 同上 |
| `MiyousheQr.Swap.cs` | 16209 | stoken / cookie_token 换取 | 同上 |
| `MiyousheSignService.cs` | 5610 | DS 签名 + 签到编排 | `DirectMiyousheBackend`、`MiyousheRunner`、`PluginMiyousheBackend:81` |

**`IsCredentialProblem` 是唯一的卡点，需要先挪。** `MiyousheSignService.cs:102` 那个静态方法是三条中文关键词匹配（`登录态过期` / `重新登录` / `凭证`），做的事是「这句话算不算凭证问题」，属于**文案分类**，不是协议。但 `PluginMiyousheBackend.cs:81` 依赖它：

```csharp
NeedLogin = !result.Success && MiyousheSignService.IsCredentialProblem(message),
```

删 `MiyousheSignService.cs` 就会打断插件后端。处置：**把这个方法原样搬到 `SignOutcome.cs` 里，改名 `IsCredentialProblem(string? message)` 挂在 `SignOutcome` 上**，三处调用点跟着改（Core 内部一处、`PluginMiyousheBackend` 一处、`MiyousheStatusTests.cs:130` 那条断言一处）。方法体一个字不改，测试期望值不动。

`src/DragonButler.App/Miyoushe/`：

| 文件 | 字节 | 处置 |
|---|---|---|
| `DirectMiyousheBackend.cs` | 1368 | 删。它唯一的职责是「走本地协议后端」，插件接线后没有第二个形态 |
| `MiyousheLoginWindow.cs` | 14493 | 删。扫码窗改由插件的 `QrWindowHost` / `QrImage` 驱动 |
| `QrBitmap.cs` | 2386 | 删。它的输入是 `QrCode`，插件侧已有 `QrPng`；契约里的 `QrImage` 直接给像素 |

### B. 留下不删（不是协议）

`src/DragonButler.Core/Miyoushe/`：

| 文件 | 字节 | 为什么留 |
|---|---|---|
| `CredentialVault.cs` | 9358 | DPAPI 保险库，主程序持有凭证的落点 |
| `MiyousheCredential.cs` | 4184 | 凭证 DTO，`HostCredentialBroker` 依赖 |
| `SignOutcome.cs` | 1698 | 界面结果 DTO；接收 `IsCredentialProblem` 搬进来 |
| `Redact.cs` | 6311 | 日志脱敏工具，被 Journal 与 Status 依赖 |
| `MiyousheJournal.cs` | 3464 | 留痕 |
| `MiyousheDaily.cs` | 2772 | 跨零点判定，无协议依赖 |
| `MiyousheStatus.cs` | 2720 | 进 `shell.json` 的状态 |

`src/DragonButler.App/Miyoushe/`：`IMiyousheBackend.cs` / `PluginMiyousheBackend.cs` / `MiyoushePanel.cs` / `MiyousheRunner.cs` 全留——它们是界面与插件之间的桥，架构红线明写要留。

### C. 待定，接线后当场判定

| 文件 | 字节 | 判定方法 |
|---|---|---|
| `src/DragonButler.Core/Miyoushe/QrCode.cs` | 16557 | 它是二维码**图像编码**算法，不含米游社任何东西。若接线后主程序不再自己画二维码（由插件 `QrImage` 供图），连带 `QrBitmap` 一起删；若 `QrWindowHost` 仍要求主程序渲染，则保留并把它从「协议」一栏移走 |

## 四、测试怎么迁

现状：**没有任何测试工程引用 `Miyoushe.Plugin`**（`dotnet sln list` 六个工程，两个测试工程只引 `DragonButler.Core`）。所以迁移不是「搬文件」，是「先建收容所」。

### 4.1 先建插件侧测试工程

新建 `tests/DragonButler.Miyoushe.Plugin.Tests/`，引 `src/DragonButler.Miyoushe.Plugin` 与 xUnit，加进 `DragonButler.sln`。这件事必须在删 Core 副本**之前**做完，否则迁移的测试没有落脚点。

### 4.2 逐类去向

`tests/DragonButler.Core.Tests/MiyousheTests.cs`（431 行 / 25 条）：

| 类 | 起始行 | 条数 | 去向 |
|---|---|---|---|
| `MiyousheCredentialVaultTests` | L24 | 7 | **留**。测的是 DPAPI 保险库，主程序职责 |
| `MiyousheEndpointsTests` | L137 | 3 | **迁**。端点常量归插件 |
| `MiyousheRedactTests` | L163 | 10 | **留**。脱敏是主程序日志职责 |
| `MiyousheJournalTests` | L271 | 5 | **留** |

`tests/DragonButler.Core.Tests/MiyousheStatusTests.cs`（503 行 / 31 条）：

| 类 | 起始行 | 条数 | 去向 |
|---|---|---|---|
| `MiyousheJournalCollection` | L16 | — | **留**。`[CollectionDefinition("miyoushe-journal", DisableParallelization = true)]`，`MiyousheTests.cs` 里的 Journal 测试引用它，不能跟着迁走 |
| `MiyousheStatusTests` | L22 | 4 | **留**。改用搬到 `SignOutcome` 上的 `IsCredentialProblem`，断言值不动 |
| `MiyousheSignServiceTests` | L75 | 含 `CountingStore : ICredentialStore` | **拆**：签名相关迁插件侧；`CountingStore` 若只服务签名测试则一起走，否则留在主程序侧供保险库测试用 |
| `MiyousheQrSessionTests` | L134 | 21（`MiyousheQr` 37 处） | **迁**。整类搬插件侧测试工程 |
| `MiyousheCredentialTests` | L462 | 3 | **留**。DTO 序列化 |

迁移的硬要求：**测试条数只增不减**。迁移前后跑一次 `dotnet test`，把「主程序侧 N 条 + 插件侧 M 条」的原始数字写进交付报告，两条加起来不得小于迁移前的 56 条。

## 五、执行顺序

动 Core 副本前**必须先问用户**（架构红线明写）。顺序如下：

1. **建插件侧测试工程**，加进 solution，跑通空工程。此步不碰任何现有文件。
2. **搬 `IsCredentialProblem` 到 `SignOutcome`**，改三处调用点，跑 `MiyousheStatusTests` 全绿。此步仍不删任何东西。
3. **迁移测试**：`MiyousheEndpointsTests`、`MiyousheSignServiceTests`（签名部分）、`MiyousheQrSessionTests` 整类搬到插件侧工程。两边各自跑绿。
4. **删 `src/DragonButler.App/Miyoushe/` 三个文件**（`DirectMiyousheBackend` / `MiyousheLoginWindow` / `QrBitmap`），同时把 `MiyousheRunner.cs:48` 那行 `new FileCredentialStore(), new DirectMiyousheBackend()` 的构造链改成只走插件后端（+ 找不到插件时的明确提示，不许静默退回）。
5. **删 `src/DragonButler.Core/Miyoushe/` 七个协议文件**（含 `QrCode.cs`，若第 C 节判定为删）。
6. **跑归零检查**（第六节），全 0 才允许提交。
7. 更新 AGENTS.md 的摘除清单为「已摘除」并订正第二节的三处。

任何一步编译红就地回滚该步，不在可疑状态上叠加。

## 六、删完怎么验证

三步，缺一不可。

### 6.1 特征串归零（机器判据）

```powershell
# 主程序范围：Core 与 App 下除 Miyoushe/ 与 Plugins/ 之外，加上契约包
$root = "C:\Desktop\Dragon-Butler"
$scope = @(
  (Get-ChildItem "$root\src\DragonButler.Core" -Recurse -Include *.cs | Where-Object { $_.FullName -notmatch '\\Miyoushe\\' -and $_.FullName -notmatch '\\Plugins\\' }),
  (Get-ChildItem "$root\src\DragonButler.App"  -Recurse -Include *.cs,*.xaml | Where-Object { $_.FullName -notmatch '\\Miyoushe\\' }),
  (Get-ChildItem "$root\src\DragonButler.PluginContract" -Recurse -Include *.cs)
)
$needles = 'miyoushe\.com','x-rpc','ddxf5qt290cg','cookie_token','app_version'
$hits = 0
foreach ($n in $needles) {
  $m = $scope | Select-String -Pattern $n
  if ($m) { $hits += $m.Count; $m | ForEach-Object { "命中 $n -> " + $_.Path + ":" + $_.LineNumber } }
}
"总命中 $hits 处（应为 0）"
if ($hits -ne 0) { exit 1 }
```

契约包单独一条：

```powershell
$contract = Get-ChildItem "$root\src\DragonButler.PluginContract" -Recurse -Include *.cs
$bad = $contract | Select-String -Pattern 'https?://'
if ($bad) { $bad | ForEach-Object { $_.Path + ":" + $_.LineNumber }; exit 1 }
"契约包 URL 命中 0 处"
```

### 6.2 编译与测试

```powershell
dotnet build "$root\DragonButler.sln" -c Release -v q      # 0 警告 0 错误
dotnet test  "$root\tests\DragonButler.Core.Tests" -c Release
dotnet test  "$root\tests\DragonButler.Miyoushe.Plugin.Tests" -c Release
```

两个测试工程的条数相加后要 ≥ 迁移前 56，把数字写进报告。

### 6.3 真机跑一趟

真签到走插件后端全程跑通一次，截图记录「签到由：插件 米游社 0.1.0」与签到结果。**这一步按 AGENTS.md 第 7 条先在回复里预告会弹出哪些窗口。**

## 七、回滚

- 分支名 `chore/miyoushe-core-removal`，全程不直接改 `main`。
- 步骤 4、5 分别单独提交，`git revert <sha>` 能只撤掉删除那一层，保留前面搬 `IsCredentialProblem` 与迁测试的成果。
- 万一插件接线退回，`DirectMiyousheBackend` 的删除提交单独 revert 即可恢复直连能力，不必回退整个分支。
