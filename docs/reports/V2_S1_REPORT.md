# v2 / S1 排班表交付报告

分支：`feat/v2-s1-schedule` → 合并点并入 `main`
版本：`0.2.0`（本轮不动版本号，S1 属同一版内的功能补齐）

## 〇 第 0 步结论（欠三轮的那笔交代）

任务书要求把「CI 产物下载能不能加速」先交代清楚。结论：**对 GitHub 无效**，一个字都不打折。

### Steam++ 是怎么加速的

两种手段同时在跑：**改 hosts**（`github.com`、`api.github.com`、`objects.githubusercontent.com`、`release-assets.githubusercontent.com` 等 30 个域名指向 `127.0.0.1`）+ **本机 MITM**（`Steam++.Accelerator.exe` 监听 `0.0.0.0:443`，自签证书接管后转发）。系统代理是关的（`ProxyEnable=0`，配置里的 `127.0.0.1:65533` 无人监听），所以流量走向完全由 hosts 决定。

### 实测：走它也快不起来

| 走法 | 实测 |
| --- | --- |
| hosts → Steam++（默认） | 41.4 KB/s |
| `--resolve api.github.com:443:20.205.243.168` 绕开 hosts | 41.5 KB/s |
| 直连 blob 存储 | 43 KB/s |
| 8 路并行各 1 MB | 37 KB/s（总速不涨） |
| blob 经 Steam++ MITM | 34 KB/s |
| 单连接 20 MB 持续 400 秒 | 39 KB/s（15,908,864 B / 400.0 s） |

对照组：同一时刻从国内 npm CDN 拉 4.17 MB 用了 0.7 秒，**5,465 KB/s**。机器带宽没问题，慢在国际链路这一段。公共镜像更差：`gh-proxy.com` 22 KB/s、`ghproxy.cfd` 16 KB/s，其余六七个要么超时要么空响应。

**所以落点不是加速，是让慢变成可以等。**

### 标准下载命令

GitHub 产物会 302 跳到 `productionresultssa17.blob.core.windows.net`，支持 Range。断点续传实测有效（先 `-r 0-3145727` 拿 1,522,612 B，再 `-C -` 续 1,522,604 B）：

```
curl -sL --ssl-no-revoke -C - \
     --retry 3 --retry-delay 2 --retry-all-errors \
     --connect-timeout 15 --max-time 180 \
     -H "Accept: application/vnd.github+json" \
     -H "Authorization: Bearer <token>" \
     -o <本地文件> <artifact 或 release asset 的 API 地址>
```

已固化成 `scripts/download-ci-artifact.ps1`（`-ArtifactId` 走 Actions 产物，`-ReleaseTag` + `-AssetName` 走 Release 资源）。按这套命令跑出来的实测：2,868,096 B / 1 分 15 秒（37 KB/s）；66,918,187 B / 19 分 43 秒（58 KB/s）；另有一次 66,918,238 B / 1 分 43 秒（1,502 KB/s）——说明 37–58 KB/s 是常态而不是硬上限，链路抖动占很大成分。

## 一 任务书五条逐条落地

### 第 1 条 · 先研究 BetterGI 的定时与配置组界面

BetterGI 0.67.0，`C:\APP\BetterGI\BetterGI.exe`，窗口「更好的原神」（1125×750）。它是单表面 WPF 窗口，`EnumChildWindows` 一个子 HWND 都拿不到，只能用 UI Automation 读。

| 看什么 | 实际是什么 |
| --- | --- |
| 主体布局 | 左侧导航（启动 / 实时触发 / 独立任务 / 一条龙 / 全自动（调度器、JS 脚本、地图追踪、录制回放）/ 辅助操控 / 自动演奏 / 快捷键 / 通知）+ 右侧页面 |
| 「一条龙」页怎么列任务 | 左侧一个列表，每行约 72 px：图标 + 任务名 + 右边一个操作按钮；上方有「添加任务组」；支持拖拽排序 |
| 「全自动 → 调度器」怎么列配置组 | 左列表（`ScriptGroup` 类型）+ 右详情；右键增删改、拖拽排序；底部「连续执行」「继续执行」 |
| 数据放哪 | 一条龙的启用与顺序就是 `User\OneDragon\默认配置.json` 里的 `TaskEnabledList` 与 `TaskOrder` 两张表；配置组是 `User\ScriptGroup\*.json`，每个文件带 `index` 和 `name` |

学到的是三条思路：**列表 + 每行几件事**、**启用状态和顺序是数据而不是界面状态**、**拖拽排序要有明确的落点**。没抄任何素材。

### 第 2 条 · 数据必须来自 M2 规则引擎

排班表不另存一份时间。它把 `ShellSettings.Rules` 里 `Trigger.Kind == AtTime` 的那些规则投影成行（`src/DragonButler.Core/M2/SchedulePlan.cs` 的 `SchedulePlan.Rows`），改一行就是改那条规则对象本身，引擎读的是同一份数据。

反过来说得直白些：**如果另存一份时间，结果必然是「表上写着 03:00、引擎按 02:00 跑」**，而这正是任务书第 5 条要防的事。

按时间排序（`OrderBy(Time).ThenBy(RuleId)`），今天跑过的那一行带记号：「开跑一条龙 · 今天 11:09 跑过」。记号落在 `RuleDefinition.LastFiredAt`，由 `MainWindow.Rules.cs` 里 `RuleEngine.Recorded` 事件的处理器 `RememberFired` 写盘。

为什么不能写在 `RuleEngine` 里：设置每一拍都从文件重读、对象换新，写在对象上的记号活不过一拍。

### 第 3 条 · 编辑能力

| 能做什么 | 怎么做 | 落盘时机 |
| --- | --- | --- |
| 改时间 | 行内时间框改完点「改」 | 立刻存盘 + `Replan()` |
| 开关某项 | 行尾那个勾（`Checked` 与 `Unchecked` 都挂——UIA 的 TogglePattern 不触发 `Click`） | 立刻存盘 |
| 新增 | 下方填时间、点「加一条」 | 立刻存盘 |
| 删除 | 「删」点两下，第一下只变文字问一句 | 第二下才删 |

重启不丢：全部落在 `%LOCALAPPDATA%\DragonButler\v2\shell.json` 的规则表里，真机验过（见第三节 B 段「重启后那一行还在」）。

新增的动作类型**只有「到点开跑一条龙」**，理由在下一节。

### 第 4 条 · 冲突提示

| 情况 | 提示 | 拦不拦 |
| --- | --- | --- |
| 同一分钟、同一个动作 | 「06:10 已经有一条「06:10 开跑一条龙」了，再加一条它多半什么都不做。换个时间，或者先把那条删掉。」 | 拦 |
| 同一分钟、不同动作 | 「同一分钟里还有「…」，两条会按表上的顺序连着做。」 | 只提醒 |
| 无限循环（一条龙跑完又去开跑一条龙） | 沿用 `RuleValidator.LoopByRunFinished` | 拦 |
| 关机后面还排了动作 | 沿用 `RuleValidator.ShutdownNotLast` | 拦 |
| 只排静音 / 只排关屏 | 「静音和关屏是跟着一条龙跑的时候用的：开跑时关掉，跑完自己恢复。只排一个「到点静音」，跑起来就没有结束的那一刻，声音会一直静着。」 | 拦 |

最后一条是本轮新加的校验（`RuleValidator.OrphanState`），也是本轮唯一一处**任务书没写、但不加就是埋雷**的地方：静音和关屏本来就是「跟着一趟跑」的生命周期受管的（恢复挂在 `MuteRunner.OnRunEnded` / `ScreenKeeper`），允许单独排一个「03:30 静音」，到点真会静，之后这一晚没有任何东西会把它打开。

拦在两层：Core 的 `RuleValidator.Check`（真值层，探针能断言）+ 界面的动作下拉（只有一项，选都选不出来）。下拉因此从 `ComboBox` 换成一行文字「到点开跑一条龙」——只剩一个选项的下拉是假选择。

### 第 5 条 · 旧定时界面与排班表的分工

同一个时间只留一个入口：

- **内置那条（`daily-run`，「每天定时跑一条龙」）的时间，仍在「每天这个点跑」那块改**。排班表里那一行只显示、不给改删（`ScheduleRow.EditedHere == false`），旁边一行小字：「这一条的时间在「每天几点跑一条龙」那块改——同一个时间只留一个入口。」
- **自定义班次（`custom-N`）只在排班表里改**。

顺带修了一处会误导的显示：那块「下一次：…」原来显示全场最早，排班表里加了 05:00 之后用户会以为自己的「每天几点跑」被改了。改成只回答内置那条（`ScheduleRunner.DescribeBuiltInNext()`）。

## 二 验收逐条自查

| 任务书要求 | 结果 | 证据 |
| --- | --- | --- |
| 第 1 条 BGI 界面研究写成人话报告 | ✅ | 本报告第一节表格 |
| 第 2 条 数据来自规则引擎、按时间排序、今日已跑标记 | ✅ | `SchedulePlan.Rows` / `LastFiredAt`；真机记号「开跑一条龙 · 今天 11:09 跑过」 |
| 第 3 条 改时间 / 开关 / 新增 / 删除，保存即生效，重启不丢 | ✅ | 真机 B 段 8 条 PASS |
| 第 4 条 时间相撞、危险组合拦住 | ✅ | Core 4 条断言 + 真机「同一分钟同一个动作会被拦住」 |
| 第 5 条 不许两处都能改同一个时间 | ✅ | `EditedHere` 分流；`ScheduleBoardTests` 断言内置行没有「改」「删」按钮 |
| 测试：加一项定时 → 到点真执行 → 标记更新 | ✅ | 真机 A 段：11:09 到点，BetterGI 起来（pid 7392），记号出现 |
| 测试：改 / 删 / 关各验一次 | ✅ | 真机 B 段 |
| 测试：重启表还在 | ✅ | 真机 B 段「重启后那一行还在」 |
| 测试：先红后绿至少两处 | ✅ | 见第四节 |
| 禁止：不做新动作类型 | ✅ | `EditableActions` 只有 `StartRun` |
| 禁止：不做 UI 美化 | ✅ | 沿用既有卡片与字体，没动配色与布局范式 |

## 三 真机自测（真实软件，不是替身）

脚本：`scripts/s1-schedule-self-check.ps1`，五段 —— 准备 / A 到点真执行 / B 改时间·关·重启·删 / 收尾（清 `custom-N` 并还原 `shell.json`）。全段跑完 `失败条数：0`、`EXIT=0`。

```
PASS  A/前提_BetterGI 不在运行
PASS  A/表上多了一行            PASS  A/行上时间对得上
PASS  A/文件里也有一条
      BetterGI 起来了（pid 4180）
PASS  A/到点真的开跑了           PASS  A/表上留了「今天跑过」（开跑一条龙 · 今天 11:11 跑过）
PASS  B/先有一条可改的班次       PASS  B/改完行上是新时间
PASS  B/文件里也改了             PASS  B/关掉之后行还在
PASS  B/关掉之后文件里是关着的   PASS  B/重启后那一行还在
PASS  B/第一下只是问一句         PASS  B/第二下才删
PASS  B/文件里也删了
```

旁证（`%LOCALAPPDATA%\DragonButler\v2\`）：
- `mute.log`：`{"at":"2026-12-06 11:11:00","what":"已静音","detail":"…原因：定时触发：11:11 开跑一条龙"}`
- `screen.log`：`{"at":"2026-12-06 11:11:00","what":"屏幕已关闭","detail":"原因：定时触发：11:11 开跑一条龙"}`
- BetterGI 日志 `2026-12-06` 出现 11:01 / 11:11 两批新进程记录（`P19240` / `P4180`）。

截图（`s1-evidence\`）：`s1-01-armed.png`（排好一条 11:11、表上一行）、`s1-02-fired.png`（到点后表上带「今天 11:11 跑过」）、`s1-03-restart.png`（重启后那一行还在）、`s1-04-deleted.png`（删完表里只剩内置那条）。

### 三次失败与修法（自我修复日志）

| # | 现象 | 定位 | 改动 | 复测 |
| --- | --- | --- | --- | --- |
| 1 | `FAIL A/到点真的开跑了 等到 10:49 之后 BGI 日志没动` | BGI 早已在跑（pid 10308，9:48 起），**BGI 是单实例的**，`Start-Process … startOneDragon` 拉起的新实例立刻退出（实测 `pid=11596 hasExited=True`，进程列表仍是 10308，日志长度仍 272,029） | 脚本加前置检查：BGI 在跑就明确报「先关掉再跑这一段」，不替用户关程序 | 关掉 pid 10308 后重跑 |
| 2 | 同上判据仍 FAIL，但 `mute.log`/`screen.log` 都有记录、表上也有记号 | BGI 日志是**带缓冲**写的，一条龙跑起来后可能几分钟才落一次盘 | 判据改成三个取其一：新进程出现 / 界面进运行中 / 日志增长（进程出现最硬——它直接证明到点把程序拉起来了） | `PASS A/到点真的开跑了  BetterGI 起来了（pid 7392）` |
| 3 | 单独跑 `-Only B` 时 4 条全 FAIL（找不到 `Shift_Time_custom-1`） | A 段收尾会把设置还原，表里没有自定义班次，B 段依赖了 A 段的残留数据 | B 段开头自己排一条（放到 45 分钟后，不干扰到点） | 4 FAIL → 8 PASS |

另有两个脚本层坑：`edit` 工具写 `.ps1` 会抹掉 BOM，无 BOM 的 `.ps1` 被 `powershell -File` 按 GBK 读、中文报 `Unexpected token`；`TextBox` 的 UIA `Name` 是标签不是框里的字，读时间必须走 `ValuePattern`。

## 四 测试与闸门

| 项目 | 数字 |
| --- | --- |
| `JSimpleTool` 构建 | 0 警告 0 错误 |
| Core 单测 | **287 通过 / 0 失败**（5 s，含一条时区回归） |
| 界面测试（FlaUI 真启动） | **68 通过 / 0 失败**（4 m 10 s） |
| `scripts/verify.ps1 -SkipUi` | `闸门通过：可以合进 main。` `EXIT=0` |
| 文件大小闸门 | `OK（上限 20 KB，白名单 14 个存量文件）` |
| v1 探针 | 22 组全绿（未受影响） |

新增测试：`SchedulePlanTests` 14 条、`ShiftClockTests` 11 条、`RuleValidationTests` +4 条、`ScheduleBoardTests` 6 条界面。

### 先红后绿两处

1. **动作收窄**：把 `SchedulePlan.EditableActions` 临时加回 `RuleActionKind.Mute` → `新增动作只给开跑一条龙_不给人排不出恢复的班` 立刻 FAIL；还原后全绿。
2. **孤立状态校验**：`RuleValidator.OrphanState` 第一版没加 `AtTime` 判断，直接套在所有触发方式上 → 5 条既有 Core 测试红（`RuleValidationTests` 4 条 + `RuleEngineTests` 1 条）；补上 `Trigger.Kind == AtTime` 后全绿。

### CI 首跑红了：一个只在本机看不见的时区 bug

合并推送后 run [47603527503](https://github.com/laopiaoke/J-Simple-Tool/actions/runs/47603527503) 红在
`v2 xUnit 测试`：`SchedulePlanTests.昨天跑过的不算今天` 与 `记过之后就认得今天跑过` 两条。
本地同一份代码 287 条全过。

根因不是测试写错，是 `SchedulePlan` 自己不一致：

- `MarkFired(rule, now)` 用 `now.ToString("yyyy-MM-ddTHH:mm")` 记**传进来那一刻自己的钟面**；
- `HasRunToday(lastFiredAt, now)` 却用 `at.Date == now.LocalDateTime.Date` 比**这台机器的本地日**。

本机时区是 +08，测试数据 `At()` 也是 `TimeSpan.FromHours(8)`，两种写法永远得出同一个答案，
所以本地跑多少遍都发现不了；CI 容器是 UTC，刚记下的「今天 02:00」当场被算成昨天。
**用户侧的真实后果**：机器时区与系统时区不一致（或跨时区改过系统时间）时，排班表会把「今天跑过」
判成「没跑过」，同一班次一天里再跑一次。

修法是让写入与比较用同一套钟面：`return at.Date == now.DateTime.Date;`（提交 `9a82579`，合并 `45ed874`）。

**补的回归测试踩了同一个坑的第二层**：第一版把期望字面写成 `2026-12-05T02:30`——那是我本机 +08 的结果，
同一瞬间在 UTC 容器里是 `10:30`，于是 run [47604834428](https://github.com/laopiaoke/J-Simple-Tool/actions/runs/47604834428)
又红在测试自己身上。修一个「依赖机器时区」的 bug，测试却自己依赖了机器时区。
最终版本（提交 `7e8b83a`，合并 `505edd3`）三件事都做到了：

1. 构造「钟面日 ≠ 机器本地日」的瞬间：取本机今天 00:30，再换算成 `-14` 小时的钟面表达；
2. 期望值用同一个 `DateTimeOffset` 现算，不写字面；
3. 断言 `Assert.NotEqual(localToday.Date, skewed.Date)` 先证明这个瞬间真的有分歧，再验结果。

实测三态：新写法全绿（287/287）；把 `SchedulePlan` 那行临时改回 `now.LocalDateTime.Date`，这条测试立即红（失败 1 / 总数 1）；改回来再绿。

终验：run [47605589349](https://github.com/laopiaoke/J-Simple-Tool/actions/runs/47605589349) `conclusion=success`。

### 产物与 CI 包比对（真实下载，不是推断）

tag `s1-final` 指向 `505edd3`；CI run [47605589349](https://github.com/laopiaoke/J-Simple-Tool/actions/runs/47605589349) `success`，
artifact `jsimpletool-v2-180` 66,927,610 B，用 `scripts/download-ci-artifact.ps1 -ArtifactId 15969306695` 真实下载（4 分 20 秒 / 251 KB/s）。

| 项 | 本地 `发布\v2\` | CI 产物 | 一致 |
| --- | --- | --- | --- |
| 包体积 | 66,780,736 B | 66,927,610 B | 差 146,874 B（两边 SDK 环境不同，以本地为准） |
| `JSimpleTool.exe` | 72,379,535 B | 72,367,454 B | 差 12,081 B |
| exe SHA256 | `ADC0E799…4D088E67` | `133FC2CE…53397A33` | 不同（同源不同 SDK 补丁，正常） |
| `ProductVersion` | `0.2.0+505edd360807e18886abbaa9819a9208ce293d4b` | 同 | 一致 |
| `FileVersion` | `0.2.0.0` | 同 | 一致 |
| `ProductName` | `J的简单工具` | 同 | 一致 |
| `怎么用.txt` | 15,226 B | 15,226 B | 一致 |

本地包冒烟：`JSimpleTool.exe --mute-read` → `exit=0`，`muted=False 音量=40% 原始=0.4`。

发包：`发布\v2\SHA256SUMS.txt` 重算为 `641703C54F5F74105032AEE0FBA145FA407DB14305A4AFB8A93E877FF15A4C2B  JSimpleTool-v2-v0.2-win-x64.zip`；
`gh release create s1` 附 zip + SHA256SUMS，已建：<https://github.com/laopiaoke/J-Simple-Tool/releases/tag/s1>（`draft=False pre=False`，assets 66,780,736 / 98 B）。

## 四·补 截图这一轮又抓出一处：摘要与表格互相打架

做交付截图时把窗口拉高到能看见整张表，才注意到一句话自相矛盾：

> 排班表 … **还没有排班。**
> `02:00  每天定时跑一条龙  ☐`  ← 表上明明有一行

根因不在渲染，在 `SchedulePlan.DescribeSummary`：它只数 **开着的**班次，`来 0` 就返回「还没有排班。」；而 `Rows()` 把 **关着的**也列出来，界面照 `Rows()` 画。于是「排了但都关着」这个状态被说成「一个都没排」，用户看到表上有一行，摘要却说没有。

修法（`src/DragonButler.Core/M2/SchedulePlan.cs`）：

| 状态 | 修前 | 修后 |
| --- | --- | --- |
| 一条规则都没有 | 还没有排班。 | 还没有排班。（不变） |
| 排了但全关着 | 还没有排班。 | 排了 N 个点，现在关着：02:00 · 03:30 |
| 一部分关着 | 今晚 N 个点：… | 今晚 N 个点：…（另有 M 个关着） |

补两条回归测试钉住后两种说法（`排了但全关着_摘要不能说还没有排班`、`有一部分关着_摘要要点出还有几个关着`），原 `头条说清楚今晚几个点` 的期望按新说法更新并注明缘由。Core 单测 287 → **289**。

**这条不是任务书写进来的**，是截图逼出来的：数值断言全绿、界面测试也全绿，但用户眼睛一看就是错的。记在这里，提醒下一轮：「摘要」与「明细」必须由同一份数据、同一套过滤口径算出来。

### 截图怎么才拍到

排班表排在「一条龙」窗口的中段，窗口默认尺寸下它就在折叠线以下。试过四种推法：`ScrollItemPattern.ScrollIntoView`、滚动条 `RangeValuePattern`、滚轮 `mouse_event`、`SendMessage(WM_MOUSEWHEEL)`——**前三种完全不动**，只有外层 `ScrollPattern.SetScrollPercent` 有效。

还有个更阴的坑：这扇窗会被主程序重新停泊，**量的时候在 `y=4`，真正截图时已经挪到 `y=90`**。第一版判定用屏幕绝对坐标，报「标题在视口内」通过，截出来的图里标题早跑出去了。改成用「相对窗口上沿的偏移」判（130–320 px），并且同时验表尾的「加一条」按钮也在视口里，才稳。

脚本：`scripts/s1-capture-board.ps1`（窗口拉高到 1000×900 + 逐档降滚动百分比 + 相对偏移判定 + 用完还原设置）。产出 `docs/proto/s1_board_normal.png`、`docs/proto/s1_board_editing.png`。
## 五 施工中发现的新问题（记录不动手）

1. **BetterGI 是单实例的，已在跑时再拉一次不跑一条龙。** 这是本轮真机自测撞上的，但它不是排班表的问题——手动点「开始跑」同样会遇到。现在的表现是：界面进入「运行中」、静音和关屏都做了、留痕写「定时触发」，但一条龙其实没起来。要不要在开跑前检测「BGI 已有一个进程在跑」并给出明确提示，属于产品决策，本轮没动。
2. **BGI 日志带缓冲**，外部按日志长度判进度会有几分钟延迟。我们已经有一条「日志增长」判据在用，这里只是提醒：不要用日志长度做秒级判断。
3. **`SchedulePanel` 的「下一次」与排班表的「最早一次」是两件事**，本轮已在文案上分开（前者只答内置那条）。如果后续要显示「全场最早」，得另起一行，别再塞回同一句。

## 六 改动清单

新增（8）：
- `src/DragonButler.Core/M2/SchedulePlan.cs`（12,688 B）—— 行投影、排序、下一个时间点、今日记号、重复检查、自定义 id、可排动作白名单
- `src/DragonButler.Core/M2/ShiftClock.cs`（5,176 B）—— 多班次到点判定
- `src/DragonButler.App/M1/ScheduleBoard.cs`（17,027 B）—— 排班表界面
- `tests/DragonButler.Core.Tests/SchedulePlanTests.cs`（8,517 B）
- `tests/DragonButler.Core.Tests/ShiftClockTests.cs`（5,801 B）
- `tests/DragonButler.App.UiTests/ScheduleBoardTests.cs`（6,822 B）
- `scripts/s1-schedule-self-check.ps1`（16,034 B）—— 真机五段取证脚本
- `scripts/s1-capture-board.ps1`（9,867 B）—— 排班表窗口截图（滚到表头 + 拉高窗口，相对偏移判可见）

修改（9）：
- `src/DragonButler.Core/M2/RuleDefinition.cs` —— 新增 `OrphanState` 校验
- `src/DragonButler.Core/M2/RuleEngine.cs` —— `Recorded` 事件带规则 id 与时间
- `src/DragonButler.App/M1/ScheduleRunner.cs` —— 支持整张表、事件带规则、`Replan()`、`DescribeBuiltInNext()`
- `src/DragonButler.App/M1/SchedulePanel.cs` —— 「下一次」只答内置那条
- `src/DragonButler.App/MainWindow.Rules.cs` —— `FireScheduleRules(ruleId)` 一次只放一条、`RememberFired` 落盘
- `src/DragonButler.App/MainWindow.Schedule.cs` —— 排班表接进「一条龙」窗口、两处刷新合并
- `tests/DragonButler.Core.Tests/RuleValidationTests.cs` —— +4 条
- `docs/使用说明-v2.txt` —— 加「排班表」小节；反悔时间的死数字改成 N 秒（1–600，默认 60）；「规则系统——没做」改成如实说法
- `docs/reports/README.md` —— 索引加本报告

## 七 要不要你拍板

1. **同一分钟、同一动作**现在是硬拦。如果将来要允许「同一分钟跑两趟」，得先解决「两趟并行还是排队」，本轮按「拦」处理。
2. **只排静音/关屏**现在是硬拦。如果确实有人想「到点静音、手动再关」，那就需要给静音加一个「到点恢复」的班次——那是新动作类型，任务书禁止，所以没做。
3. **BGI 已在跑时的提示**（第五节第 1 条）：做不做、怎么措辞，等你定。
