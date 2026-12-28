# AGENTS.md

给改这个仓库的 agent 看的一页纸。**只写「看目录猜不到」的事**，其余细节都在 `docs/`，按下面的路标去查。

## 这是什么

仓库里同时住着两个产品，别混：

- **v2（唯一主力）**：对外名 **J的简单工具**（英文 **J's Simple Tool**），工程 `src/DragonButler.App/`，程序集名 `JSimpleTool`（产物 `JSimpleTool.exe`），打包 `scripts/package-v2.ps1`，产物在 `发布\v2\`。
- **v1（纪念区，只归档不处理）**：对外名一条龙管家 / Dragon Butler，工程 `Dragon Butler/`，打包 `scripts/package.ps1`。定位见下节。

命名边界（v2/N1 定）：改名只到「对外可见名 + 程序集名 + 打包产物」，**命名空间 `DragonButler.*` 与源码目录 `src/DragonButler.App/` 不动**（和 v1 共用前缀，改了必然波及冻结区）；`AutoStart.ValueName` 也保持 `"DragonButler"`（那是注册表里已登记条目的键，改了会让老朋友变孤儿）。

- v2 主工程：`src/DragonButler.App/`（WPF）+ `src/DragonButler.Core/`（net8.0，无 `-windows`）；测试 `tests/DragonButler.Core.Tests/`、`tests/DragonButler.App.UiTests/`；解决方案 `DragonButler.sln`；打包 `scripts/package-v2.ps1`
- v1 主工程：`Dragon Butler/`（`Dragon Butler.csproj`，隐式编译）
- v1 测试探针：`tests/CoordinatorProbe/`（84 入口 + `ui` 渲染截图）；替身程序：`tests/StubTool/`
- v1 打包：`scripts/package.ps1`；发布说明抽取：`scripts/release-notes.ps1`
- 分支 `main`，远端 `https://github.com/laopiaoke/J-Simple-Tool.git`

## v1 / v2 定位（2026-12-09 拍板，最高优先级）

用户拍板新定位：**v1「一条龙管家」已放弃，v2「J的简单工具」是唯一主力。** 放弃理由是功能堆砌、没真正解决需求——v2 是推倒重做的结果。

1. **v1 是纪念区，不是冻结区**：不开发、不修缮、不修 bug、不重构。发现 v1 的任何问题**只记录归档，不处理**。v1 的代码、文档、Release 一律保持原样。此前的「v1 冻结期不动」措辞一律按本条理解，范围不再收窄到某个里程碑。
2. **v1 的唯一价值是教训库**：踩坑记录（时区钟面铁律、验收只认真机、效率模式不用 `SetParent`、`--no-verify` 禁用、BOM 补回、artifact 续传循环等）已被 v2 吸收的不再回头翻；未吸收但对 v2 适用的，核对后择要迁入本文件。
3. **v2 功能准入**：每个新功能开工前必须先回答「这解决用户的什么真实需求」，写进该功能的计划文档**首行**。答不上、或理由是「顺手」「别人都有」「将来可能」的，停下报给用户拍板，不许直接开工。
4. **v2 backlog（由提炼稿「7 项未完成」重定性）**：M3 推送通道、M4 极客门、关机守卫弹窗化（弹窗 + 三按钮 + 状态行）、早报三行、跟随系统主题、规则页横幅、`AfterRunActionService` 失败不拦关机（收尾时以决议为准，现在不动）。这 7 项按第 3 条逐个过筛后排进 v2 计划，**不按 M 路线图老顺序硬做**。
5. **插件面板视图层已删除（2026-12-10 用户指令，不违反外观冻结）**：`PluginPanel.cs` / `PluginMarket.cs` / `PluginPanelTests.cs` 三份删除，启动器 `CardPlugin` 卡与 `CardPlugin_Click` 一并删除。**删除系用户指令**——外观冻结管的是「不许自行打磨外观」，不管「用户点名要拆」。后端全留（`InstallFrom`、三层闸门、`plugin-catalog.log`、签名校验及其 52 条测试），它们是改版后新界面的接回点；二维码登录窗（475×468）不在删除范围。UIA 从 92 降到 84，**减少的 8 条全部来自被删的 `PluginPanelTests`**，逐条见 `docs/reports/V2_PLUGIN_MARKET_REPORT.md` 的「面板删除」一节。
6. **插件在线获取的三件未做**（2026-12-10 登记，`docs/reports/V2_PLUGIN_MARKET_REPORT.md` 末尾同名单）：离线 / 超时的重试按钮、把 8 MB 上限与被拦域名写进失败提示、插件卸载。**卸载排在整体改版之前**——改版会重排功能项，功能先补齐再换皮。**注意**：面板已删，卸载的入口要等改版后新界面一起做，但 `PluginInstaller` 侧可以先把方法补上并测到位。
7. 本文件其余章节里凡写「v1 冻结期不动」「v1 三件遗留进 backlog」的，仅作历史记录保留，不构成待办。

## 前端整体改版（2026-12-10 立项 → 2026-12-24 已拍板落地）

**状态：已完成单窗扁平重做（2026-12-24）**。用户在真机审查报告（`docs/plans/V2_UI_UX_AUDIT_2026-12-24.md`）后拍板五项：① 方案 1 单主窗 + 左侧 5 项一级导航；② 「凯瑟琳值勤表」改名「定时排班」；③ 品牌主色改电光紫；④ 技术解释收进 `(?)`；⑤ 扫码改页内内嵌不弹窗。

此前 2026-12-10 的「现状冻结、外部设计师 4 版样张、改版排在所有任务之后」限制**已被本次用户拍板解除**。落地验收与自查记录见 `docs/plans/V2_UI_REDESIGN_REPORT_2026-12-24.md`；后续界面改动以「UI 范式（唯一方向）」现行单窗规范与 `docs/plans/v2-ui-spec.md` 为准，不再回到窄长条功能窗范式。

## 米游社插件化（2026-12-09 拍板，架构红线，最高优先级）

用户拍板：**B1 米游社直连模式拆成插件**。主程序只留米游社卡片 UI + 插件下载/安装入口，
所有米游社协议逻辑（二维码、换凭证、DS 签名、签到、风控适配）全部归插件。
米游社风控变化时只改插件，**主程序零改动**。

### 一、架构红线

1. **主程序只保留米游社卡片 UI + 插件下载/三层校验入口。** 与米游社协议相关的一切代码
   （二维码生成与轮询、stoken/cookie_token 换取、DS 签名与签名算法、设备指纹、风控适配、
   签到接口）**禁止出现在主程序**——出现即架构违规。
   - 判定口径：「主程序」= `src/DragonButler.App/` + `src/DragonButler.Core/` 里除
     `Plugins/` 之外的任何文件。契约包 `src/DragonButler.PluginContract/` 只允许出现
     DTO 与接口定义，**不许出现任何 URL、盐、UA、签名函数**。
   - 现有直连代码（`src/DragonButler.Core/Miyoushe/*`、`src/DragonButler.App/Miyoushe/*`）
     在插件跑通之前作为**迁移来源**保留，但不再新增协议逻辑；迁移完成后按条删净。

     **过渡期临时存在（2026-12-10 登记，看到这两份不要当违规处理）**：插件侧
     `src/DragonButler.Miyoushe.Plugin/Protocol/` 是从 Core 侧整份拷过去的，两边现在
     逐文件同名同尺寸（`MiyousheQr` 三件套 9.8/9.1/15.8 KB、`MiyousheApi` 14 KB、
     `QrCode` 16.2 KB、`Redact` 6.2 KB……），唯一差别是 `namespace` 与
     `MiyousheSignService` 的凭证入口（Core 走 `ICredentialStore`，插件走
     `Func<MiyousheCredential, Task>? onSaved`）。这是**拷贝重复，不是合并**：
     `src/DragonButler.Core/Miyoushe/` 与 `src/DragonButler.App/Miyoushe/` 那 15 个文件
     是待摘的迁移来源，**只许删不许增**。
     - 摘除顺序（用户定的）：插件下载入口 → `BeginQrLogin` 接线 → 摘 Core 副本 → 真签到验证。
       **动 Core 副本前必须先问用户**，不许先斩后奏。
     - 摘除清单（协议类，随插件接线完成一起删）：`MiyousheApi` / `MiyousheEndpoints` /
       `MiyousheHttp` / `MiyousheQr` 三件套 / `MiyousheSignService` / `QrCode` / `Redact` /
       `SignOutcome` / `MiyousheCredential`，连同引用它们的测试（`MiyousheTests.cs`
       里的 QR、签名、端点、脱敏四组）一起迁移到插件侧测试工程。
     - 主程序侧留着不删的（它们不是协议）：`CredentialVault`（DPAPI 保险库，主程序持有）、
       `MiyousheDaily`（跨零点判定）、`MiyousheJournal`（留痕）、`MiyousheStatus`（进
       `shell.json` 的状态）；`App/Miyoushe/` 下的 `IMiyousheBackend` /
       `DirectMiyousheBackend` / `PluginMiyousheBackend` / `MiyoushePanel` / `MiyousheRunner` /
       `QrBitmap` 也留；`MiyousheLoginWindow` 在 `BeginQrLogin` 接线完成后删。
2. **米游社功能永远可拆：主程序 ↔ 插件契约独立成包，双方版本化。**
   - 契约包工程：`src/DragonButler.PluginContract/`，程序集名 `DragonButler.PluginContract`。
   - 契约版本号独立于主程序版本号；主程序启动时比对插件声明的 `ContractVersion`，
     不匹配即拒绝加载（不猜着兼容）。
   - `IMiyoushePlugin : IPluginBase`，最终版契约（以此为准，历史草稿一律作废）：

     ```csharp
     Task<PluginManifest> GetManifestAsync();
     Task<AccountInfo> GetAccountInfoAsync(CredentialHandle h, CancellationToken ct);
     LoginQrSession BeginQrLogin(QrWindowHost host);   // 返回带 Poll() 的会话
     Task<CheckinResult> CheckinAsync(CredentialHandle h, CancellationToken ct);
     Task<RunReports> RunReportsAsync(CredentialHandle h, CancellationToken ct);
     Task<PluginHealthStatus> GetHealthAsync();
     ```
3. **签到真实跑通之前，B1 直签的 403 / 限流只记录不修**——那是米游社侧的应答，不是本地 bug。
   把现象、时间、接口、返回原文记进 `docs/reports/V2_B1_REPORT.md`，不写绕过。

### 二、三层安全闸门（顺序固定，任一失败即拒绝加载并提示）

1. **完整性**：`SHA-256` 比对包内 `manifest.json` 声明的哈希。
2. **真实性**：`ed25519` 签名校验。**公钥在主程序里，私钥永不出仓库**
   （私钥不存在于本仓库任何路径；签名由发布方离线完成）。
3. **隔离**：`AssemblyLoadContext` 隔离加载。插件**禁** `Process.Start`、**禁**反射出域、
   **禁**持久化凭证（凭证只经 `CredentialHandle` 传递，句柄本体留在主程序侧）。

任一失败即拒绝加载并提示，**不许猜着兼容**。

### 三、插件包格式

- Release 资产名固定：`plugin-<name>-<ver>.zip`，同目录附 `plugin-<name>-<ver>.zip.sha256`
  与 `plugin-<name>-<ver>.zip.sig`（64 字节 ed25519 原始签名）。
- zip 内必须含 `manifest.json`（`name` / `version` / `contractVersion` / `entryAssembly` /
  `entryType` / `sha256` 自述），DLL 加载走 `AssemblyLoadContext` 隔离 + 清单校验。

### 四、下载安装流（三者缺一不可）

三层校验按序执行、全部通过才允许执行：
**完整性（SHA-256）→ 真实性（ed25519）→ 隔离（ALC 加载）**。

### 现状（2026-12-09 实测，决议未变）

| 项 | 落在哪 | 怎么验的 |
|---|---|---|
| 契约包 | `src/DragonButler.PluginContract/`（`ContractVersion.Current = "1.0.0"`） | 编译通过，在 `DragonButler.sln` 里 |
| 三层闸门 + 加载器 + 安装器 | `src/DragonButler.Core/Plugins/`（`PluginGate` / `PluginLoader` / `PluginInstaller` / `Ed25519` / `HostCredentialBroker`） | `PluginGateTests` 39 条 + `PluginInstallerTests` 22 条，实测 61 条全通过 |
| 打包签名工具 | `tools/PluginSigner/`（**不进 solution**，是发布方手上的钳子） | `newkey` / `pack` / `verify` / `install` / `key` 五个命令；`pack` 打完用三道闸门自验，公钥对不上返回 4 |
| 发布私钥 | 仓库外本机安全位置（**路径不入仓库**，见维护方本地文档） | 存在即成立；`PluginSigner key` 核对「私钥推出的公钥 = `PluginGate.BuiltInPublicKeyHex`」；加密离线备份与轮换流程见 `docs/plans/plugin-key-rotation.md` |
| 主界面入口 | **已删除**（2026-12-10 用户指令）。`src/DragonButler.App/Plugins/PluginPanel.cs`、`PluginMarket.cs`、`tests/DragonButler.App.UiTests/PluginPanelTests.cs` 三份已 `git rm`；启动器插件卡一并删除 | UIA `启动器_没有演示卡_关于卡_插件卡()` 钉住旧卡「不许回来」；2026-12-24 单窗化后入口为左侧 5 项一级导航，由 `主窗_五个一级导航与退出入口都在()` 钉住 |
| 米游社插件本体 | `src/DragonButler.Miyoushe.Plugin/`（`AssemblyName=Miyoushe.Plugin`，`Version 0.1.0`） | 打好 `plugin-miyoushe-0.1.0.zip`（36,704 B）真装进 `%LocalAppData%\DragonButler\v2\plugins\miyoushe`，米游社面板上出现 `签到由：插件 米游社 0.1.0` |
| 成功路径测试 | `PluginInstallerTests.用对的私钥签的包能装上并且能列出来` | 临时密钥签、临时密钥验，装完去 `ListInstalled()` 找那一行；产品路径那条仍由 `没有真私钥时安装必然停在验签` 钉住 |

**换公钥等于换代**：`PluginGate.BuiltInPublicKeyHex` 换一次，所有老包立刻装不上，必须全部重签重发。
只在「那把私钥丢了」或「从来没造过钥匙」的时候做，做完在 Release Notes 里写明。

### 待用户拍板（原文语义不明，未落地）

- 指令末段「签名验真按钮中的坐标楼层，必须先关闭这共识」一句语义不明，
  用户自述「留待用户拍板是否保留」。**未写进任何代码或验收项**，等用户明确。

## 产品决议（v2 增补，任何任务不得推翻）

这一节是**决议**，不是现状描述。右边那一列写的是它现在在代码里的实现程度——两者不同的时候，以决议为准往前做，不能拿现状反过来改决议。

### 技术栈与路线

| 决议 | 现状（2026-12-08 实测） |
|---|---|
| 技术栈冻结：.NET 8 + WPF；CommunityToolkit.Mvvm；Microsoft.Extensions.Hosting；xUnit；FlaUI.UIA3。不讨论、不替换 | **五件套已就位**（M0 交付）：`src/DragonButler.App` 引 `CommunityToolkit.Mvvm 8.4.0` + `Microsoft.Extensions.Hosting 8.0.1`；`tests/DragonButler.Core.Tests` 引 xUnit；`tests/DragonButler.App.UiTests` 引 `FlaUI.UIA3 5.0.0`。v1 的 `Dragon Butler/` 仍是零第三方依赖（CI 依赖审计仍在跑，只对 v2 新工程放行白名单） |
| 核心闭环：点 → 确认 → 放手 → 喊我 → 三行字（早上报告三行：昨晚几点开跑 / 跑完没有 / 电脑几点关） | 报告已存在（`MorningReportService.RenderText`），但**不是三行**：现在是「昨天跑了这些 / 异常与处理 / 配置组执行 / 每个工具 / 合计耗时」多段式。收成三行是待做项 |
| M 路线图：M0 骨架 → UI01 Launcher → M1 一条龙 → M2 规则引擎 → M3 失败推送（D44，最高优先级补丁）→ M4 极客模式 → M5+ 自启/最小化/托盘/设置备份/失败续跑/主题 | **M0、UI01、UI01b、M1、M1R/M1R-2、R1–R5、E1/E1-R、M2（第一阶段）、S1、U0/U1 已完成**（`src/DragonButler.Core` / `src/DragonButler.App` / 两个测试工程 / 解决方案 / CI 双构建；窄长条 Launcher 与效率/经典双模式；一条龙真机判定与日志推进判定、卡住判定、失败续跑；手动停止、定时、自动关机与反悔倒计时、开机自启、运行时静音、运行时关屏；`src/DragonButler.Core/M2/RuleEngine.cs` 规则引擎串行队列 + 去重 + 执行前判定 + 留痕，定时与关机都是规则表里的一条；S1 排班表；深色默认主题）。**未做：M3 推送真实通道（`IPushSink` 目前只有 `NoChannelPushSink`，全库没有第二个实现）、M4 极客模式（`M2/BusyAtDue.cs` 只是「到点忙不忙」的单点判定，不是完整极客门）、M5+ 其余项** |
| 功能优先级铁律：一条龙是软件存在的理由，它完善前不做任何其他功能；定时 > 自启 > 最小化 | 一条龙已完成并在跑真实任务 |

### M0 四条拍板（2026-11-30，后续轮次一律照此）

1. **关于页不写标语**：v2 关于页只写「功能说明 + 当前状态 + 版本号」，不放大字口号、不做仪式性文案（v2 / UI01b 定）。v1 的六句定稿文案原样留在 `docs/SOUL.md` 与 v1 代码里，**v1 冻结期不动**；v2 新工程不再引用它们。
2. **开发顺序冻结**：M0 → UI01 → M1 → M2 → M3 → M4 → M5+，严禁跳序。原因写在任务书里：M3 是最高优先级补丁，但它依赖 M1 的判定链存在，跳过去做等于在沙地上盖楼。
3. ~~**效率模式 = 贴 Launcher 右侧 + 拖动跟随，不可关**~~（v2 / E1 定，**2026-12-24 用户拍板方案 1 单窗扁平化后已废止**，见下节「UI 范式」：不再有多功能窗停泊与跟随）。
4. **v1 三件遗留进 backlog，v1 冻结期一律不动**：4 处空 `catch` 是否加日志、插件行 `MaxWidth = 320` 是否放宽、主页收起态仍超 34px。这三条要等 v2 对应模块做到那里再一起处理。

### 规则系统（冻结，尚未实现）

- 「规则是什么就是什么」（最小惊讶），默认纯时间触发。
- 触发器{手动按钮 / 定时 / 一条龙结束} × 动作{跑一条龙 / 关机 / 关游戏 / 关托管本体 / 推送}。
- 极客门后才解锁：条件{指定应用运行时不执行 / 鼠标键盘活跃时不执行} × 逻辑{全部满足 / 任一满足}。
- 出厂预设三条：① 手动 → 跑一条龙 ② 一条龙结束 → 关机+通知 ③ 定时 → 关机（带守卫）。

**现状（2026-12-08 实测）**：第一阶段已落地在 `src/DragonButler.Core/M2/`——`RuleDefinition`（`RuleTriggerKind` = Manual / AtTime / RunFinished，`RuleActionKind`）、`RuleEngine`（串行队列、40 秒去重窗口、执行前 `Precondition` 判定、后台线程经 `Dispatch` 交回界面线程、`RuleRunRecord` 留痕）、`RuleSeed`（出厂两条：`daily-run` 每天定时跑一条龙、`builtin-shutdown` 一条龙跑完就关机）、`SchedulePlan`（S1 排班表）、`BusyAtDue`（到点还在跑时问一句）。

**还没做的**：极客门（条件 × 逻辑）整层不存在，`BusyAtDue` 只是「这一轮到点忙不忙」的单点判定；动作里 `Push` 没有真实通道（`IPushSink` 全库只有 `NoChannelPushSink`）；规则页横幅口号仍 0 命中。改规则层时以决议为准，`BusyAtDue` 不是极客门的雏形。

### 守卫弹窗（冻结）

关机执行前 60 秒；大倒计时 + 动作说明 + 状态行（一条龙：已失败 / 仍在运行 / 已成功）；只有两个按钮 **[立即关机]**[取消今晚]；取消 = `shutdown /a`，只取消今晚，规则本身不动；每条规则带「执行前提醒 60 秒」开关，默认开。

**现状（2026-12-24 更新）**：旧 `M1/ShutdownPanel.cs` 已删除；倒计时横条改为「今晚」首页顶部内嵌守卫横幅（`MainWindow.FinishRows.cs` 的 `BuildShutdownCompact`，含 `Shutdown_CountdownText`「电脑将在 X 秒后关机」、`Shutdown_CountdownWhy` 与主按钮 `Shutdown_Cancel`），平时 `Collapsed` 不进 UIA 树。倒计时 `ShutdownCountdown`（默认 60 秒）、`shutdown /a` 撤销、`ShutdownJournal` 留痕、`MainWindow.Rules.cs` → `StartShutdownCountdown` 接线均未变。与决议仍存的差异：按钮为「立即取消关机」单按钮（非「立即关机」「取消今晚」双按钮），状态行显示关机动因而非三态运行结论——属待产品确认项。

### 去重与失败

- 去重内建但必须留痕：「规则X已触发 → 跳过：同类动作已在执行」。机器照做不重复，留痕必须让用户看得见。
- 失败不拦关机：规则按字面执行，失败信息走三处补位（失败瞬间推送、守卫弹窗状态行、早上报告如实三行）。

**现状**：`DecisionLog` 是现成的留痕通道，`AfterRunActionService.ShouldRun` 现在**会拦**有失败时的关机（除非勾了「失败也照样执行」）——这与「失败不拦关机」是两种策略。规则引擎落地时以决议为准，**不要现在偷偷改 `ShouldRun` 的语义**。

### 冻结文字（v1 保留，v2 不再引用）

`docs/SOUL.md` 是 v1 那六句定稿文案的权威出处，v1 代码里仍按原文使用，**冻结期一字不改**。

v2 新工程不引用这些句子：关于页在 v2 / UI01b 里已改成「功能说明 + 当前状态 + 版本号」，
`src/DragonButler.Core/SoulText.cs` 与对应的逐字测试已删除。v2 后续轮次新增的界面文案，
按 `docs/VOICE.md` 的语气规则写，不需要在这里登记。

- 规则页横幅口号（M2 落地时加）：「所见即所得，自由配组合。」——目前全库 0 命中，属未实现。

## UI 范式（唯一方向，不得漂移）

**现行唯一范式（2026-12-24 用户拍板方案 1，替代旧窄长条双模式）**：**单主窗 + 左侧一级扁平导航**，不要二级窗口，不要二级/三级菜单。

- **5 个一级导航**：`今晚`（默认首页，含蓝色「开始跑」主按钮与跑完收尾开关）/ `定时排班`（原「凯瑟琳值勤表」已改名，合并为唯一一张排班表）/ `米游社`（含自动签到真开关 + **页内内嵌扫码**）/ `记录`（合并运行、喊人、定时三类留痕）/ `设置`（主题、自启、卡住判据、关于与版本）。
- **窗口数量恒为 1**：`FeatureWindow` / `WindowManager` 已删除；5 个页面容器在主窗内**只建一次常驻**，切导航只切 `Visibility` 与当前页刷新回调，不重建控件、不丢状态。
- **业务 0 模态弹窗**：扫码登录用 `Miyoushe/InlineQrPanel.cs` 在米游社页内展示二维码与轮询（切页不中断），不再 `ShowDialog` 锁死主窗。
- **组件强制统一**：开关一律用 `UiKit.ToggleRow`（底层 `ToggleSwitch` 滑块样式 + 左文右开关，禁止裸 `new CheckBox` 白勾框、禁止标题写两遍）；输入框一律 `UiKit.Input`（`InputBox` 样式）；技术排障说明（CPU、看门狗、日志行标志）收进 `(?)` 悬停（`UiKit.InfoBadge`）。
- **品牌主色**：电光紫（Violet）——深色 `#7C3AED` / 浅色 `#6D28D9`，按钮统一白字；弱文字深色 `#A8A8A8`、浅色 `#5B6472`（对比度 ≥ 4.5:1，由 `FlatDesignTests` 钉住）。

**历史注脚（已废止）**：2026-12-04 至 2026-12-24 之间曾走「PC QQ 窄长条 Launcher（320×672）+ 独立功能窗 + 效率/经典双模式」，经 2026-12-24 真机审查（`docs/plans/V2_UI_UX_AUDIT_2026-12-24.md`）后用户拍板废除。`ShellSettings.Mode` 枚举仍保留在 Core 用于读老配置兼容，但界面不再提供切换入口、始终单窗运行。v1 的 `Dragon Butler/` 仍是单窗 1080×720 四页签布局，纪念区不动。

## 所见即所得合规（UI/行为任务一票否决级）

1. **对应表随交付**：「用户看到的（文案/状态/按钮/留痕）」↔「代码实际做的」↔「一致？」。出现 ❌ 打回；拿不准标「需产品确认」，禁止悄悄实现。
2. **隐藏行为申报**：默认值 / 静默修正 / 内部去重 / 自动重试逐条列出，并说明留痕是否可见。**留痕不可见的隐藏行为默认违规**，除非任务书明批。
3. **显示 = 现实断言**：UI 每个状态分支必须有「显示文本 = 内部状态」的测试。
4. **禁止善意偏离**：界面写了什么，代码就做什么，不得悄悄多做/少做；自动跳过、自动重试必须出现在留痕里。

## 真实自测协议（UI/行为任务必带，是交付前提不是可选项）

1. **自己运行**：改完必须真启动 App。编译通过 ≠ 完成。
2. **真实交互**：自己操控电脑点击、输入、切窗、拖动（UIA 脚本或直接模拟），验证每个改动的真实行为。
3. **发现问题 → 自我修复 → 复测**，循环到无可见缺陷。每次修复记录：现象 → 定位 → 改动 → 复测结果（自我修复日志随交付）。
4. **同一缺陷修 5 轮仍不过 → 停手上报「未能解决：XX」**。禁止硬绕、禁止降级断言骗绿、禁止注释掉失败场景。
5. **交付截图必须是真实运行态**（真实窗口镶边、任务栏、可辨识运行痕迹），禁设计器假图。截图 + 修复日志 + 解释，三样缺一不可。
6. **DPI 100% / 125% / 150% / 200% 四档必测**。
7. **会弹出可见窗口前必须预告**（2026-12-10 用户拍板）：真机验收要弹窗（功能窗、关于窗、插件窗、扫码窗、守卫条），**先在回复里写一句「接下来会弹出 XX 窗口做真机验证」再启动**，不许无预警弹窗。弹窗对用户是侵入动作，和「截图前先把目标窗提到最前」同族——那条管的是截图对不对，这条管的是用户知不知情。清单里没有的窗口，按同一个标准补。

**现状**：`CoordinatorProbe ui …` 出的是无头渲染图（`RenderTargetBitmap`），不是真机截图，**不能拿来充当交付截图**；它只证明布局数值。真机自测要另起一次。

## 证据与真值（v2 宪法重申）

- **CI run 链接是「通过」的唯一合法证明**，无链接的通过声明一律无效。
- **测试用例只增不减**，删测试 = 产品拍板。
- 每场景证据三件套：测试日志 + 运行截图 + 进程退出码。
- **CI 覆盖范围 = 构建 / Core 单测 / 闸门。** UIA 测试仅在本地桌面会话执行，不在 CI 中运行；UI 行为的证据 = 本地 UIA 报告 + 真实运行态截图，二者缺一不可，**CI 绿不构成 UI 行为已验证的证明**。
- **「已写 / 已加 / 已登记」必须先报命中数**：报告里凡写「已写入测试」「已加断言」「已登记」「已引用」这类完成态说法，动笔前先跑一次搜索或检查，把命中数（文件数、条数、行号）原样写进那句话里，例如「`NextShiftLineTests.cs` 1 个文件 3 条 `[Fact]`」「`Dragon_NextShift` 全库 3 处命中」。**拿不出命中数就不许写「已」字**，只能写「计划加」「还没加」。B2 报告就栽在这条上：写着「下一次那行的两条行为断言写进测试」，`tests/` 下搜 `Dragon_NextShift` 当时 0 命中——把计划照抄成了已完成。

## 关怀三层（报错文案标准，每个报错必过三关）

1. **术语翻译**：BGI 黑话 → 人话（「托管本体」→「让 BetterGI 保持运行」）。
2. **报错可查询**：编号 + 一句话人话 + 复制详情按钮。
3. **引导修复**：结尾必须是按钮（重新选文件夹 / 自动换端口试试），不是句号。

## v2 红线（Netscape 防线）

**只买当前需求 + 它的测试，不买「将来可能」**。禁止顺手设计插件系统 / 抽象层 / 事件总线「以防万一」。

补充：这一条与「技术栈冻结」里的 xUnit / FlaUI 不冲突——测试框架按需引入，但**不要为了让将来好测就先搭一套测试基建**。当前探针是自带的 `CoordinatorProbe`（84 个入口 + 金丝雀），它已经在承担这件事。

## 仓库目录与文档放置规矩

- **根目录白名单**：仓库根目录只允许放 `README.md`、`README.en.md`、`RELEASE_NOTES.md`、`LICENSE`、`AGENTS.md`（及 `.gitignore` / `.gitattributes` 等点文件）和 `Dragon Butler/`、`docs/`、`scripts/`、`tests/` 四个目录。**严禁往仓库根目录放交付报告、方案草稿、调研笔记、截图或临时文档。**
- **不要散放在 `docs/` 根目录**：所有报告、方案、截图均按类别进对应子目录，并更新各自索引，不留孤立文件。

| 类型 | 唯一存放位置 | 说明 |
| --- | --- | --- |
| 对外介绍 | `README.md`、`README.en.md` | 面向用户的当前功能与上手说明，**禁止堆砌版本开发日记** |
| 版本变更日志 | `RELEASE_NOTES.md` | 逐版变更唯一来源，发版脚本从中抽取 |
| 随包用户手册 | `docs/使用说明.txt` | 固定路径（打包脚本读取），UTF-16LE + BOM + CRLF |
| 规范文件 | `docs/SOUL.md`、`VOICE.md`、`PATTERNS.md`、`SIGNATURES.md` | 定稿文案保护、文案语气、交互清单、失败模式签名 |
| 长期路线图 | `docs/路线图.md` | 历史决策与演进取舍 |
| 版本交付报告 | `docs/reports/` | 命名 `V<版本号>_REPORT.md`（如 `V146_REPORT.md`），附 `README.md` 索引 |
| 专题方案 / 调研 | `docs/plans/` | 设计方案、需求候选与性能调研，附 `README.md` 索引 |
| 现行文档截图 | `docs/proto/` | `README*` / 现行报告引用的界面截图（受限尺寸豁免目录） |
| 插件样例 | `docs/plugin-samples/` | 外部扩展参考样例 |
| 归档旧物 | `docs/archive/` 与 `docs/archive/screenshots/` | 早期一次性报告与已退役旧截图，**只归档不新增现行文档** |

## 先读这三份，别自己发明语气

| 文件 | 管什么 |
|---|---|
| `docs/SOUL.md` | 六句定稿文案**禁改**。迁移（一字不动地搬位置）可以，改写（含改标点、改语气、加「优化一下」）不行 |
| `docs/VOICE.md` | 文案语气与反例。新写一句面向用户的话，先在这里找同类的写法 |
| `docs/PATTERNS.md` | 交互模式 checklist。新加按钮/入口前对一遍 |

动代码前还要过一遍失败模式签名：`docs/SIGNATURES.md`（S1–S15，逐条自查；交付报告里引用「命中 S#」以那份为准）。

## 对外文档写作要求

- 写 `README.md`、`README.en.md`、`docs/使用说明.txt` 时直接说明当前功能、真实操作与配置路径，语言平实克制。
- **不写版本回顾流水账**（「这一版没加功能……」「以前是……现在改成……」），**不堆破折号 `——`**、排比反差句（「不是 A，而是 B」）、鸡汤说教或营销词（「一站式」「极致体验」等）。
- 构建命令、探针参数、目录路径与支持工具列表必须与源码（`Program.cs`、`ToolCatalog.cs`、`HarvestLedger.cs` 等）实测一致。

## 编码与换行：改错就是整片乱码或整份 diff

| 文件 | 编码 | 换行 |
|---|---|---|
| `Dragon Butler/Dragon Butler.csproj` | **UTF-8 无 BOM**（不是 GBK！按 GBK 读会毁掉中文注释并让编译报 `Invalid character in the given encoding`） | CRLF |
| `docs/使用说明.txt` | **UTF-16LE + BOM** | CRLF |
| `README.md` / `README.en.md` / `RELEASE_NOTES.md` / `docs/reports/*_REPORT.md` / `docs/plans/*.md` / `docs/archive/*.md` / `.github/workflows/build.yml` | UTF-8 无 BOM | LF |
| 其余 `.cs` / `.xaml` | UTF-8 无 BOM | 多为 CRLF；`NoticeCenter.cs` / `NoticeWindow.xaml(.cs)` / `TodayWindow.xaml(.cs)` / `IncidentBundle.cs` / `MorningReport.cs` / `SchedulePlanner.cs` 等是 **LF**，改前用 `git ls-files --eol` 确认 |

写 `使用说明.txt` 用 `[System.IO.File]::WriteAllText($p, $t, (New-Object System.Text.UnicodeEncoding($false,$true)))` —— 第二个参数 `$true` 才是写 BOM，写成 `$false` 会丢 BOM。
`edit` / `apply_patch` 会把带 BOM 的文件写成无 BOM（`CustomThemeWindow.xaml.cs` 就是），改完用 `[System.IO.File]::WriteAllText($c, (New-Object System.Text.UTF8Encoding($true)))` 补回。

## 大文件：别整份读，按分区跳

`Dragon Butler/MainWindow.xaml.cs` 有 9000+ 行 / 52 个 `// ===== 分区名 =====` 注释，`grep` 分区名就能定位，不用从头读到尾。主要分区（行号随改动漂移，按名字搜）：初始化 / 队列卡 / 消息中心 / 配置组合 / 横向工具行 / 桌面网格 / 设置页二级化路由 / 日志视图 / 汇报页 / 开跑前体检 / 备份与恢复 / 控制 API 与局域网面板 / 全局热键 / 首屏主卡 / 通知设置卡 / 插件卡 / 外观卡 / 命令面板 / 检查更新。

`MainWindow.xaml` 3000+ 行，同理靠 `x:Name` 定位。

## 探针：改完必须跑，跑法有讲究

```powershell
dotnet build "Dragon Butler\Dragon Butler.csproj" -c Release -v q   # 要 0 警告 0 错误
dotnet build "tests\CoordinatorProbe\CoordinatorProbe.csproj" -c Release
$exe = "tests\CoordinatorProbe\bin\Release\net8.0-windows\CoordinatorProbe.exe"
& $exe <组名> "tests\StubTool\bin\Release\net8.0\StubTool.exe"
```

- 组名：`schedule resume bundle explain retry api weekly hotkey progress command dag groups bgiupdate harvest mcp uirules pager morning recap toolgrid logpattern migrate afterrun signals wrapup m12fix`
- **StubTool 传绝对路径**（相对路径会让 `ExecutablePath` 落到程序目录，`resume` / `dag` 必挂）
- `ui` 组出截图到 `%TEMP%\dragon-ui`：`ui rows` 带硬闸门（首屏摘要/一键开跑/添加行三块必须在视口内，超了退出码非零）；`ui all` 出全部图
- 探针不可达的私有逻辑，抽成 `public static` 纯函数再断言（`WebhookHub.ValidatePortText` 是范式），别为过探针放宽封装

## 分支：main 只放验过的，改动一律先开分支

主线 `main` = 「现在这一版能跑」。**不在 `main` 上直接改、直接提交**。

```powershell
git switch -c feat/这次改的东西        # 或 fix/ chore/ docs/
# … 改 …
.\scripts\verify.ps1                  # 全套；赶时间 -Quick；没桌面 -SkipUi
git add -A; git commit -m "…"
git switch main; git merge --no-ff feat/这次改的东西
git push origin main
```

- `scripts/verify.ps1` 一条命令验五件事：主工程 0 警告 0 错误 / 探针与替身编译 / 功能断言（`-Quick` 只跑 CI 点名的 22 组）/ 文件大小闸门 / 收起态零滚动。**退出码是 0 才允许合进 main。**
- 闸门由 `.githooks/pre-commit`（拦 `main` 上的提交）和 `.githooks/pre-push`（推 `main` 前跑 `verify.ps1 -Quick`）兜着。**换了新 clone 要跑一次 `git config core.hooksPath .githooks`**，这一步不随仓库走。
- `pre-commit` 放行 `git merge` 产生的合并提交（判据是 `.git/MERGE_HEAD` 存在）——那一步本来就在兑现「验过才合」。除此之外 `main` 上任何提交都会被拒。
- 确实只是文档改动时：`DRAGON_SKIP_VERIFY=1 git push`，事后补跑一次。别用它推代码。
- `.githooks/**` 在 `.gitattributes` 里固定成 `eol=lf`。CRLF 落地的钩子只会在别人 clone 之后才炸（`$'\r': not found`），本机完全看不出来。

### 随时能完整撤回

- 每版都打 annotated tag（`git tag -a vX.Y -m "…"`）并推上去，tag 就是「那一版原样」的存档点；发版产物另有 Release 二进制作对照。
- 合并一律 `--no-ff`：分支在历史里留一个合并点，`git revert -m 1 <合并提交>` 能整批撤掉，不用逐条挑。
- 已经推上去的东西不改写历史（不 `rebase`、不 `commit --amend` 已推的提交）。要撤就往前加一个 revert 提交。
- 动手之前想清「这一版最坏要退回哪」：改的是行为 → 退回上一个 tag；只是 UI 微调 → `git switch -c` 之前的那个提交。

## 发版：固定顺序与冲突纪律（2026-12-28 用户拍板，今后所有同类发布任务强制遵守）

**固定顺序，不得颠倒，不得跳步：**

1. **本地重新打包**：按项目现有打包配置（v2 为 `scripts/package-v2.ps1`，读 `src/DragonButler.App/DragonButler.App.csproj` 的 `<Version>`）在本地重新执行完整打包，**绝不沿用旧产物**。确认退出码为 0 且产物为本次新生成。**打包失败立即停止后续发布步骤。**
2. **更新本地“发布”目录**：
   - 版本号必须从项目配置（v2 为 `DragonButler.App.csproj` 的 `<Version>`，如 `package.json` 同理按项目真实配置）读取，**不凭已有文件夹名称猜测**。
   - 在本地 `发布/` 文件夹中定位**本次版本对应**的版本子目录（v2 在 `发布/v2/JSimpleTool-v2-v<配置版本>-win-x64`；若打包脚本按新版本号生成了同名对应目录，先备份/暂存本次产物再清空该对应目录并用本次产物重新覆盖写入；若原目录不存在，只新建本次版本对应目录，**绝不改动或覆盖其他版本子文件夹**，如 `发布/V1/` 或旧版本目录）。
   - 覆盖后核对目录内 `JSimpleTool.exe` 的文件版本号、修改时间与本次打包产物一致（必要时比对 SHA-256），确认内容确为本次产物。
3. **上传 GitHub 仓库**（前两步本地全部完成后才做，依次执行并逐项核对）：
   - 推送本次代码（正常走 pre-push 钩子，禁止 `--no-verify`）；
   - 提交并推送与该版本对应的 tag（tag 版本与 `product-for-tag.ps1` 判定一致）；
   - 基于该版本创建对应的 GitHub Release 并上传本次本地产物。
4. **生成并汇报更新日志**：根据本次真实提交（commit 与代码改动，可结合 `RELEASE_NOTES.md` 对应小节）生成完整更新日志，向用户明确展示：版本号、完整更新日志，以及本地打包、本地版本目录覆盖、代码推送、tag 提交、GitHub Release 各项完成结果。

**异常与冲突铁律**：任一环节失败，立即停止依赖它的后续步骤，说明失败环节、原因和当前已完成部分，**不得宣称发布已完成**。发现同名 tag 或同名 Release 已存在等冲突时，**报告冲突，不擅自删除或覆盖**（发布新功能应先升版本号避免与已有正式版冲突，绝不直接覆盖别人已发布的旧版 tag/Release）。

---

## 历史发版参考：v1 五步流程（v1 纪念区专用，不与上方 v2 强制顺序混用）

1. `Dragon Butler/Dragon Butler.csproj` 三处版本号（`<Version>` / `<FileVersion>` / `<AssemblyVersion>`）
2. `RELEASE_NOTES.md` 顶部加 `## vX.Y[.Z] 标题` 一节；`README.md` / `README.en.md` / `docs/使用说明.txt` 同步版本行与 zip 名
3. `git add -A` → commit → `git push origin main` → `git tag -a vX.Y -m "…"` → `git push origin vX.Y`
4. `./scripts/package.ps1 -Variant all` 在本地出两个 zip 到 `发布\`，**重算 `发布\SHA256SUMS.txt`**，删掉上一版的两个 zip
5. CI 跑绿后 `gh release upload vX.Y <两个zip> --clobber` 用本地产物覆盖 CI 产物（两边字节不一致，以本地为准）

`发布\` 被 `.gitignore` 忽略，本地打包不会产生提交。**每次都做**：不发版的时代已经过去了。

## 这台机器上反复踩的坑

- **不要用 PowerShell 字符串拼接改大 XAML**。已经截断过两次文件。要改就用 `IndexOf` 找锚点 + `Substring` 三段拼接，且**先把中间段赋给变量**再拼（`$a.Substring(0,$i) + @(...) -join $nl + ...` 里 `-join` 优先级高于 `+`，会把前半段丢掉）。改完立刻 `XmlDocument.Load()` 验证并核对字符数。
- `$t.Replace($old,$new,[StringComparison]::Ordinal)` 在 PS 5.1 报「参数计数为 3」，用 `IndexOf` + `Substring`。
- `[int]$x` 在 PowerShell 里是**四舍五入**，C# 是截断。核对 `(int)` 语义要写 `[int][Math]::Truncate($x)`。
- `git push` 的输出走 stderr，pwsh 会把它染成 `NativeCommandError` 并让 `[exit code: 1]` 看起来像失败——看输出里有没有 `-> main` 再判断。
- 写 commit message 用 `[System.IO.File]::WriteAllText($p, $msg, (New-Object System.Text.UTF8Encoding($false)))`，`Out-File -Encoding UTF8` 会带 BOM 把多行压成一行。
- `gh release view --json ...isLatest` 这个字段不被当前 gh 版本接受，会报「无效的 JSON 基元: Unknown」。
- 读 `.gitignore` 这类带中文的文件，`Get-Content` 在 pwsh 控制台显示乱码是**控制台按 GBK 显示**，文件本身通常是 UTF-8，别急着转码。
- 控制台中文乱码不等于文件坏了：先用 `[System.IO.File]::ReadAllText` 确认一次。
- **判断「没人引用」必须全库扫 `.md` / `.txt` / `.cs`，包括 `docs/reports/` 下各版本交付报告里的「产出物表」**。v1.45.2 清图时只扫了现行文档，漏掉 8 张有登记的产出物（差点删掉）。删东西之前先打包备份到仓库外——这次能补回全靠它。
- **文件大小闸门曾经假绿（2026-12-10 已修）**：`scripts/check-file-size.ps1` 默认查暂存区，合并之后暂存区是空的，脚本打印「文件大小：没有要检查的文件」并 `exit 0`——绿色，但一个文件都没查。2026-12-09 那次 `git push` 就是这么被骗过一次，pre-push 放行、真正的超标文件到事后才发现。**现状**：默认改为查 `git ls-files` 全量；`-Staged` 才是只看暂存区；两种模式下取不到待查清单（空暂存区 / 不在仓库里）一律打印「未检查」并 `exit 2`，不再用 0 冒充通过。`-All` 保留为等价旧写法（`verify.ps1:188` 与 `build.yml:124` 仍在用）。自己脚本里判断成败时**看退出码是不是 0，不要看有没有红色文字**。
- **`--no-verify` 在本项目禁用**。它跳过的是整个 pre-push 钩子，Git LFS 的上传也一起跳过——`*.png` 走 LFS，只要这一轮重拍过截图，远端就会回 `remote: error: GH008: Your push referenced at least 1 unknown Git LFS object: <sha>` 直接拒收（B2 收尾轮实测）。要么正常 `git push` 让它跑闸门，要么纯文档时用 `DRAGON_SKIP_VERIFY=1`（那个只跳闸门、不跳 LFS）。
- **`GH008 unknown Git LFS objects` 的正确解法是 `git lfs push --all`，不是删图也不是 `--no-verify`**。现象：`git push` 一路跑到最后，远端 `pre-receive hook declined`，报 `remote: error: GH008: Your push referenced at least 8 unknown Git LFS objects:` 后面跟一串 sha，并提示 `Try to push them with 'git lfs push --all'`。先看缺的是哪些、在不在本地：`git lfs status` 会列出 `Objects to be pushed to origin/main`，**有这一节就说明对象在本地、只是没上传**。补传 `git lfs push --all origin main`，跑完再 `git push origin main`。2026-12-09 实测 229 个对象 30 MB 传了约 6 分钟。**这是本机第三条慢链路，三条分开记**：CI artifact（`productionresultssa4.blob.core.windows.net`，25–483 KB/s，每 5 分钟必断，要 8 路 Range 并行）／Release 资源（`*.githubusercontent.com`，Steam++ 接管，6–8 MB/s，不慢）／**LFS（`github-cloud.githubusercontent.com` 或 LFS API，实测 13 KB/s，30 MB 走了 6 分钟，慢但不轻易断，挂着等就行）**。别把 13 KB/s 当成网络故障去重试，它就是这个速度。
- **「莫名编译红」先查残留进程，别反复重跑碰运气**。`scripts/capture-b2.ps1` / `capture-v03-miyoushe.ps1` 这类截图脚本如果中途没退干净，留下的 `JSimpleTool` 进程会锁住 `bin\Release\...\DragonButler.Core.dll`，`dotnet build` 报 `MSB3021: ... being used by another process`，而单独 build 探针却是 0 错误——看起来像闸门坏了。先 `Get-Process JSimpleTool | Stop-Process -Force` 再跑。
- **`github.com` 在 hosts 里被钉了 IP**（**当前：`140.82.112.3`**，2026-12-10 14:51 换成），这是这台机器连不上 GitHub 时的权宜之计。push 卡在 `Connection was reset` / `Operation too slow. Less than 1000 bytes/sec` / `Could not connect ... after 21079 ms` 时，**先看 hosts 里那一行还通不通**，不要先怀疑网络。
- **断线是间歇的，一两次失败不代表这个 IP 废了**。2026-12-10 17:09 实测：11 个候选 IP 全部 000，`api.github.com` 也超时 5/5；十分钟后同一台机器、同一条 hosts（当时是 `20.247.166.64`）连发三次 `curl -I https://github.com` 全 200 / 0.25 s，`git push` 一次过。**判据是「连续三次都 000 才换 IP」**，单次 reset 直接重试（间隔 5–6 秒），别急着重写 hosts。
  - **已实战验证（2026-12-10 14:44）**：`20.207.73.82` 连发三次全是 `curl: (28) Operation timed out`（`000`），按规定换 IP 才解决。13 个候选里只有 `140.82.112.3` 探到 3/3、`20.175.192.147` 2/3，其余全灭；写进 hosts 后 `git push` 一次过（`6c6d665..b31e0eb  main -> main`）。这条规则此前只是推论，**这是它第一次真按规则走完全程**。
  - **探测要留足 `--max-time`**：先用 `--max-time 5` 探时 `140.82.112.3` 只出 0/2、`20.205.243.166` 1/2，全是超时误判；把 `--max-time` 放到 10–12 秒、间隔 2–3 秒再探，`140.82.112.3` 立刻 3/3。**超时太短会把可用 IP 判死**，候选池本身没问题是常见情形。
  - **探测姿势**（一个 IP 一条命令，别只看「能 ping」——ping 走 ICMP，跟 443 通不通没关系）：
    ```powershell
    curl.exe -sS -o NUL -w "%{http_code} %{time_total}`n" --max-time 6 --resolve github.com:443:<IP> https://github.com
    ```
    `200` 且 `time_total` 在 1–3 秒内算通；`000` 是连不上（超时 / RST）。**每次换 IP 前对候选逐个跑三遍**，只认 3/3 全通的。
  - **候选池取法**：`nslookup github.com 8.8.8.8` / `nslookup github.com 223.5.5.5` 拿当前解析；再补一批历史常见的（`140.82.112.3` / `140.82.113.4` / `140.82.114.3` / `140.82.121.4` / `20.27.177.113` / `20.175.192.147` / `20.205.243.166` / `20.26.156.215` / `20.233.83.145` / `4.237.22.38`）。
  - **IP 会漂，同一 IP 五分钟前 3/3 通、五分钟后 0/3**。2026-12-10 实测：`140.82.121.4` / `140.82.113.4` / `20.205.243.166` / `20.27.177.113` / `4.237.22.38` 全 000；`20.26.156.215` / `20.233.83.145` / `20.87.245.0` / `20.175.192.147` / `140.82.112.3` / `140.82.114.3` 都 200。所以「上次那个 IP 现在还能用」不是可继承的结论，每次卡住都要重探。
  - **改 hosts 只用 `ReadAllText` + 正则替换 + `WriteAllText`**，别用 `Set-Content`（会重排/丢行），改完 `Select-String -Path $h -Pattern 'github'` 回读确认只有一行。
  - **SSH 这条路在本机不通**：`ssh.github.com:443`（`20.205.243.160`）能连，但 `~/.ssh` 里只有 `known_hosts`、没有私钥，`Permission denied (publickey)`。走 HTTPS + `gh auth token` 是唯一路径，别为了绕 hosts 去折腾 SSH。
  - `api.github.com` / `codeload.github.com` / `github-cloud.githubusercontent.com` 不受 `github.com` 那一行影响，push 挂了先单独验这几个，能分清是「hosts 的锅」还是「整体断网」。
  - **两套机制抢 hosts（2026-12-10 登记）**：本机 GitHub 连接**二选一**，同时存在会互相打架。
    ① **Steam++ 加速可用时，hosts 归它管**——它会把 `github.com` 连同 29 个 `*.githubusercontent.com` / `github.io` / `api.github.com` 全部写成 `127.0.0.1`，再由 `Steam++.Accelerator` 在 443 上接管转发。这是它的正常工作方式，**不是篡改，不要手工覆盖**。看到满屏 `127.0.0.1 ...github...` 就该判定「当前由加速器接管」，别去删。
    ② **加速器不可用时才走上面那七条手工钉 IP**：`ReadAllText` + 正则替换 + `WriteAllText`，只留一行 `<IP> github.com`。
    **两套并存的判据**：`git push` 失败时先看 `Get-NetTCPConnection -State Listen -LocalPort 443` —— 有 `Steam++.Accelerator` 在听就是 ①，此时重探 IP 毫无意义，要么等它恢复、要么先退出加速器再走 ②；没有监听才是 ②，按「连续三次 000 才换 IP」处理。
    2026-12-10 16:00 就撞过一次：hosts 被加速器写成 29 行 `127.0.0.1`，同时 `140.82.112.3` 那行还以 `#22` 注释留在文件尾，看起来像「有人手工改坏了」，实际是两套机制叠加。清理时先把原文件备份到 `%TEMP%\hosts.bak.*` 再动手。
- **改完 .ps1 先确认 BOM 还在**：apply_patch / edit 会把带 BOM 的脚本写成无 BOM，PS 5.1 随后按 GBK 读，整份脚本按语法错误炸掉（报的是「意外的标记」而不是编码问题，很容易误判成改坏了代码）。本机只有 PS 5.1，没有 pwsh 7 兜底。改完用解析器验一次：`[void][System.Management.Automation.Language.Parser]::ParseFile((Resolve-Path scripts\x.ps1), [ref]$null, [ref]$err)`，`$err.Count` 必须是 0。`scripts/` 下 `capture-ui01.ps1` / `capture-ui01-narrow.ps1` / `capture-dpi-matrix.ps1` / `capture-resolution-matrix.ps1` / `e1r-merge-self-check.ps1` 五个存量文件就是无 BOM 且带中文的，在这台机器上直接跑必炸（解析错误 13/2/20/23/1 条），要跑先补 BOM。
- **-f 里点中文属性名会静默出空**：'{0}' -f $r.请求 在 PS 5.1 下解析成空值，导出的表格整列空白，而屏幕上明明打印了值。构造哈希表时就把键写全（请求 = $want），别指望后面按中文名取。
- **收到「tidy / 整理 / 收拾」这类动词，先跑 `git status` + 扫目录再开口**。空转是这个仓库出现过的真实故障（连发三次「tidy一下」零工具调用），不是形容词。
- **任务书点名的路径查不到，就报「未定位」并停手，不要新建一个等价物绕过去**。UI01 首版任务书点的 `src/`、`tests/DragonButler.App.UiTests`、`docs/v2-test-inventory.md`、`docs/ui-reference-qq.md` 当时全不存在，停下来报比造一个假的更省事。
- **截图前先把目标窗提到最前**，否则还开着的「设置」窗会压在上面，出来的是别人的图。
- **收增补 / 转述决议时加一列「现状」，别把决议照抄成事实**。AGENTS.md v2 增补收进来时就有三条与仓库实际不符（写着「五件套已就位」，实际只有一半）。
- **短指令收到却零回复，先怀疑是上下文断点，不要把指令再解释一遍**。实测：连发三次「tidy一下」全部零工具调用、零 assistant 文本，第四次带上压缩检查点才接上——当时不是理解问题，是那一轮的消息流断了，模型根本没开始。判据是「turn 内 assistant 条数 = 0」而不是「答得不好」。遇到答非所问或空答：**原样重发同一条指令**，别改写、别猜用户改主意了，也别先道歉解释。
- **zstd 会话文件是多帧的**：`session.v4.jsonl.zstd` 43.2 MB 里塞了 30,601 个独立帧，`zstd -d` 只解第一帧。要全量得自己扫 `28 B5 2F FD` 魔数逐帧解（`C:\Desktop\_nfr\unz2.js` 是现成脚本）。


## 两条硬规矩

- **提交被钩子拒了**：照报错把那个文件按功能拆开再提交，别加 `--no-verify`。写新函数、新规则之前，先搜一遍项目里有没有现成的。
- **改到一半异常就停**：立刻 `git checkout -- <文件>` 恢复，重来。不要在可疑状态上继续叠加改动。
