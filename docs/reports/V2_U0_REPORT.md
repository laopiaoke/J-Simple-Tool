# v2 / U0 · 界面风格四选一样稿

## 〇 一句话结论

四套风格做成了同一个程序里可切换的样稿（`--ui-preview A|B|C|D`），三张必需卡片全部用真实设置数据渲染，四条界面测试 + 四张主界面图 + 四张排班表特写都在；**功能代码只动了自动开跑那一处（用户拍板的第三条），其余一个字没改**。

---

## 一 先行落地：三条已拍板决议

### 决议 ① 同一分钟同一动作维持硬拦

**改了吗**：没有。现状已经拦。

**证据**：`src/DragonButler.Core/M2/RuleDefinition.cs:175` 的 `Check` 注释写明「拦的只有两种：同一分钟里已经有同样的动作……；只提醒不拦的是同一分钟里有别的班次」。规则表里两条同分钟同动作的班次，第二条加不进去。

### 决议 ② 只排静音/关屏维持硬拦

**改了吗**：没有。现状已经拦。

**证据**：`src/DragonButler.Core/M2/RuleDefinition.cs:149` 的 `OrphanState` 给出拒收理由：「静音和关屏是跟着一条龙跑的时候用的……只排一个「到点静音」，跑起来就没有结束的那一刻」。理由是以「这趟什么时候结束」为准的还原逻辑，没有结束点就无从还原。

### 决议 ③ BetterGI 已在跑时不再默默跳过，改为问一句

这条是**真改动**，按先红后绿做的。

**红**（`tests/DragonButler.Core.Tests/BusyAtDueTests.cs` 先写完再跑）：

```
error CS0246: 未能找到类型或命名空间名"BusyAtDueResult"（是否缺少 using 指令或程序集引用?）
error CS0103: 当前上下文中不存在名称"BusyAtDue"
error CS0103: 当前上下文中不存在名称"BusyDecision"
```

7 条编译错误，`EXIT=1`。

**绿**：新建 `src/DragonButler.Core/M2/BusyAtDue.cs`（2,770 B）：

```csharp
public enum BusyDecision { Continue = 0, Skip = 1 }

public sealed record BusyAtDueResult(BusyDecision Decision, string Note);

public static BusyAtDueResult Resolve(bool alreadyRunning, bool? answer, string? ruleName)
```

四分支的留痕话术：

| 情形 | 决定 | 留痕 |
|---|---|---|
| 没在跑 | `Continue` | `{名}：没在跑，照常开这一趟。` |
| 在跑，用户选继续 | `Continue` | `{名}：上一趟还在跑，你选择继续，又开了一趟。` |
| 在跑，用户选跳过 | `Skip` | `{名}：上一趟还在跑，你说这次跳过。` |
| 在跑，没问到人 | `Skip` | `{名}：上一趟还在跑，没能问到你，按跳过处理。` |

第四分支为什么这么定（写进代码注释）：不能假装问过——那是留假痕；也不能默默照跑——两趟会抢同一个判定机。所以取「跳过」并在留痕里如实说「没问到」。

`dotnet test` → **失败 0，通过 294**。

**接线**（`src/DragonButler.App/M1/ScheduleRunner.cs`）：新增 `public Func<string, bool?>? BusyAsk { get; set; }`，`Pulse()` 的 `SkippedBusy` 分支改成先问再判：

```csharp
bool? answer = BusyAsk?.Invoke(question);
BusyAtDueResult verdict = BusyAtDue.Resolve(alreadyRunning: true, answer, name);
```

`Continue` 就走 `Fire?.Invoke(rule)`，否则把 `verdict.Note` 交给 `Skipped`（进「定时记录」）。

**弹框**（新建 `src/DragonButler.App/M1/BusyAsk.cs`，6,232 B）：不用 `MessageBox`，因为它会把按钮写成系统语言、深色界面里突然白一块，而且「继续」只能叫「是」。自建一扇小窗：标题「这一轮到点了」、正文是问题、底下一句「选了哪样都会记在「定时记录」里。」、两个按钮 **跳过在左 / 继续开一趟在右**，Esc 等于跳过。

连点防护：`if (answer != null) return;` 之后先 `IsEnabled = false` 再 `Close()`。

**接线自检**：`dotnet build` → 0 警告 0 错误。

---

## 二 四个样稿

### 怎么切换

```
JSimpleTool.exe --ui-preview A     # Win11 原生
JSimpleTool.exe --ui-preview B     # 深色科技
JSimpleTool.exe --ui-preview C     # 极简卡片
JSimpleTool.exe --ui-preview D     # 紧凑实用
```

不带参数是 A。窗口顶部有一排「界面风格 A/B/C/D」按钮，**当场可以来回点着比**，不用开四个程序并排看。

样稿窗不建主窗、不跑一条龙、不碰设置：里面所有开关只改内存。这一点界面底部那行小字也写着（「这里的开关只在这个窗口里生效，不会改你的设置」），并有测试钉住（见第四节）。

### 四套的具体数字

| | A · Win11 原生 | B · 深色科技 | C · 极简卡片 | D · 紧凑实用 |
|---|---|---|---|---|
| 参考谱系 | WinUI Gallery / PowerToys / WPF UI | BetterGI 本体 | Files 文件管理器 | PowerToys 设置页 |
| 窗体底 | `#F3F6FB → #E8EEF7` 135° 渐变 | `#161721 → #1A1B26` | `#F7F8FA → #F2F4F7` | `#FAFAFB → #F6F6F8` |
| 卡片面 / 边 | `#FFFFFF` / `#E1E6EF` | `#202230` / `#2C3042` | `#FFFFFF` / `#EAEDF2` | `#FFFFFF` / `#E3E4E8` |
| 正文 / 次要 / 提示 | `#1B1F26` / `#4C5462` / `#778090` | `#E6EAF4` / `#A6AEC2` / `#6E778E` | `#2B2F36` / `#5C6370` / `#8B929E` | `#222428` / `#55585F` / `#848890` |
| 强调色 | `#0067C0` | **`#2AC3DE`**（青蓝，定死） | `#4A5BD6` | `#0F6CBD` |
| 卡片圆角 | 8 | 6 | 12 | 4 |
| 卡片内边距 | 16 | 15 | 20 | 10 |
| 卡间距 | 12 | 12 | 18 | 8 |
| 字号 标题/正文/提示 | 14 / 12.5 / 11 | 14 / 12.5 / 11 | 15 / 13 / 11.5 | 12.5 / 11.5 / 10.5 |
| 时间数字 | 比例字体 | **等宽**（Consolas 系） | 比例字体 | 比例字体 |
| 卡片效果 | 无 | 青蓝微光描边 | 18px 浅阴影 | 无 |
| 左侧导航 | **有**（168px） | 无 | 无 | 无 |

三张必需卡片（排班表 / 一条龙 / 跑完收尾）四套都有，内容同源。

### 主界面截图

| A | B |
|---|---|
| ![A](../proto/u0_style_a.png) | ![B](../proto/u0_style_b.png) |

| C | D |
|---|---|
| ![C](../proto/u0_style_c.png) | ![D](../proto/u0_style_d.png) |

### 排班表特写（同一条班次，四种画法）

| A | B |
|---|---|
| ![A](../proto/u0_schedule_a.png) | ![B](../proto/u0_schedule_b.png) |

| C | D |
|---|---|
| ![C](../proto/u0_schedule_c.png) | ![D](../proto/u0_schedule_d.png) |

四张特写里都是同一条真数据：`02:00 · 开跑一条龙 · 现在关着`，摘要「排了 1 个点，现在关着：02:00」。差别只在线条、留白和字重。

### 对比表

| | 优点 | 缺点 | 适合什么使用习惯 |
|---|---|---|---|
| **A · Win11 原生** | 和系统一个模子，用户零学习成本；左侧导航以后扩页签不用重新设计；浅色底夜里看着不刺眼 | 最「没有性格」的一套；渐变底在低色深屏幕上会有轻微色带；左侧导航占 168px，320 宽的启动器那边用不上 | 只用这一台 Windows，喜欢「像系统自带」的 |
| **B · 深色科技** | 夜间挂机不刺眼，和 BetterGI 本体气质接近；等宽数字让「02:00」这类时间对齐得很整齐；微光描边把卡片边界说清楚了 | 深色底上细字容易发虚，字号小于 11 就别用了；打印/截图给朋友看时对比度偏强 | 主要夜里用，屏幕摆在床边 |
| **C · 极简卡片** | 留白最大，一眼只看得到三件事；阴影让层次不用靠边框；强调色克制，开着的开关才显眼 | 一屏放不下太多东西，卡片再多个就得滚；12px 圆角 + 阴影在低分屏上略糊 | 只在开跑前后各看一眼，不常驻 |
| **D · 紧凑实用** | 一屏能多看两行；信息密度高，改设置时来回滚得少；控件小，鼠标移动距离短 | 10.5px 提示字在 125% 缩放下已经很吃力；行太密时容易点错相邻的开关 | 天天改设置、手上活多的人 |

---

## 三 验证过什么

### 编译与闸门

| 项 | 结果 |
|---|---|
| `dotnet build`（App） | **0 警告 0 错误** |
| `scripts\verify.ps1 -SkipUi` | `EXIT=0`，`闸门通过：可以合进 main。` |
| v1 探针 | 22 组全绿 |
| Core 单测 | **294 通过 / 0 失败** |
| 文件大小闸门 | OK（20 KB 上限，白名单 14 个存量文件） |

### 界面测试

```
已通过! - 失败: 0，通过: 68，已跳过: 0，总计: 68，持续时间: 4 m 7 s
```

其中新增 4 条（`tests/DragonButler.App.UiTests/PreviewWindowTests.cs`，9,665 B）：

| 测试 | 钉住的是什么 |
|---|---|
| `四套风格都能开出来` | 四套逐一套都真起进程、都找到 `Preview_Window`、切换条四个按钮都在 |
| `排班表显示的是设置文件里的真数据` | 造一份「03:30 开一条龙」的设置文件 → 界面上 `Preview_ShiftTime_daily-run` 的文本**等于** `03:30`；摘要含「今晚 1 个点」；反悔秒数显示 `45 秒`（不是写死的 60） |
| `切风格之后数据还在` | 点 B 之后再读：`03:30` 还在、`排班表` 还在、还能找到 C 的按钮 |
| `样稿里的开关只改界面不改设置文件` | 点一下开关，设置文件**字节不变**（`Convert.ToBase64String` 比对） |

第二条之所以要「真文件」，是因为上一轮排班表刚出过一次「摘要说还没有排班、表上却有一行」的口径不一致——那种 bug 只有拿真数据渲染才照得出来。

### 切换真的生效（截图级证据）

`scripts/ui-preview-shots.ps1` 最后一段：开 A → 拍 `u0-switch-before.png` → 用 UIA 点 B 按钮 → 拍 `u0-switch-after.png` → 读窗口内一个像素的亮度。

```
SWITCH after=#1A1B26 lum=28
SWITCH ok
```

判据是「切到深色之后亮度必须 ≤ 120」。**第一次这条是红的**：采样点取在窗口顶端附近，打在白色标题栏上，读到 `lum=243`——那不是切换没生效，是断言取错了地方，改成取窗口底部 60px 处就对了（这个位置在客户区里）。

### 采样点对照

| 采点 | 切换前（A） | 切换后（B） |
|---|---|---|
| 窗口中部 | `#FFFFFF`（卡片） | `#202230`（卡片） |
| 窗口底部 | `#F2F5FB`（背景） | `#1A1B26`（背景） |

### 过程中的自我修复

| 现象 | 根因 | 改动 | 复测 |
|---|---|---|---|
| 编译 `CS1744`：命名参数 `trailing` 已被位置参数赋值 | `SettingLine` 同时有 `out` 参数和可选参数，调用处混用两种写法 | 拆成 `SettingToggleLine` / `SettingTextLine` 两个薄壳，底层只留一条三参 `SettingLine` | 0/0 |
| 截图里开关旁边有个白色方框和勾 | 只换了 `CheckBox.Content`，默认模板仍会先画自己的方框和勾 | 给 `CheckBox` 换 `ControlTemplate`，visual tree 只留一个 `ContentPresenter`；控件还是 `CheckBox`，`TogglePattern` 保留 | 重拍后干净 |
| 四个样稿进程关不掉，exe 被锁、编译失败 | `Process.Kill(entireProcessTree: true)` 在 PowerShell 5.1 里调不到（找不到单参重载） | 改 `Stop-Process -Id … -Force` | `left=0`，编译恢复 0/0 |
| 截图找不到排班表卡 | 把 `AutomationId` 挂在 `Grid` / `Border` 上——纯布局元素不进 UIA 树 | 锚点改挂到会进树的 `TextBlock` 上（`Preview_Schedule_Title` / `Preview_Schedule_AddText` / `Preview_ShiftTime_*`） | 四张特写全部裁出来 |
| 切换判定假红 `lum=243` | 采样点落在白色标题栏 | 采点改到窗口底部客户区 | `lum=28`，`SWITCH ok` |
| `scripts/*.ps1` 被 `powershell -File` 读成乱码 | `write` 写出的是 UTF-8 无 BOM，PS 5.1 按 ANSI 读 | `[System.IO.File]::WriteAllText(..., UTF8Encoding($true))` 补 BOM 并统一 CRLF | 解析通过 |

---

### CI 包真实下载核对

分支 ui-preview 手动触发了一次 CI（gh workflow run build.yml --ref ui-preview）：
[run 47631940620](https://github.com/laopiaoke/J-Simple-Tool/actions/runs/47631940620) → conclusion=success，
构建与验收 与 2 程序包（可下载） 两个 job 绿，打包与发布 按预期 skip（分支不是 tag）。

下载用的是仓库自带的 scripts/download-ci-artifact.ps1（curl + 断点续传），**不是浏览器点**：

| 项 | CI 产物（jsimpletool-v2-184） | 本地打包 |
|---|---|---|
| 压缩包 | 66,939,953 B | 66,792,044 B |
| 解出来的 exe | 72,379,151 B | 72,391,062 B |
| exe SHA256 | 89AE33117103F6258526BE0CDE054BA78D98D2297725391B0D9D03F8F2F84D1A |  37291073900546835991630ECC084E55A2C1FB4A64000139D6E6617BCB0560B |
| FileVersion | 0.2.0.0 | 0.2.0.0 |
| ProductVersion | 0.2.0+7ac4e240… | 0.2.0+7ac4e240… |
| ProductName | J的简单工具 | J的简单工具 |
| 怎么用.txt | 15,226 B，SHA256 6C0F7B0D… | 15,226 B，同前 |

下载耗时 **7 分 31 秒 / 66,939,953 B（平均 167 KB/s）**，比 S1 那次的 251 KB/s 慢，和之前测到的
「国际链路 34–58 KB/s 起步、偶尔能上 1.5 MB/s」是同一类抖动，不是这次改动带来的。

CI 包里的 exe 也真跑了两下：

- --ui-preview C → UIA 读到 wins=Preview_Window，窗口真起来了；
- --mute-read → exit=0，输出 muted=False 音量=40% 原始=0.4。

exe 与本地差 11,911 B、zip 差 147,909 B，来源是两边 publish 的确定性差异（S1、N1 两次都是同一量级，
12,081 / 12,115 B），版本号与文本文件逐字节一致。

## 四 跑起来是什么样

### 头部一句能说清「接下来会发生什么」

摘要走的是 `SchedulePlan.DescribeSummary`——**和正式界面同一个函数**，不另写一套。所以上一轮修掉的「有班次却说还没有排班」不会再从样稿这一侧冒出来。

头条那句原来只写「下一次：明天 02:00」，没有下一次时回落成「还没有排班。」，于是会出现「头条说没有排班、卡片里说排了 1 个点现在关着」。现在三态分开：

- 有下一次 → `下一次：今天 02:00`
- 有班次但全关着 → `现在没有开着的班次，不会自动跑。`
- 真的一条都没有 → `还没有排班。`

### 开关的连点防护

四个样稿共用 `<see cref="PreviewParts.Toggle"/>`：胶囊 + 圆点，`Checked`/`Unchecked` 只换颜色。因为它本质是 `CheckBox`，UIA 的 `TogglePattern`、键盘空格、Tab 焦点全都还在——探针和辅助技术都能用。

---

## 五 没做到 / 要注意

1. **颜色差别 UIA 看不见**。四套风格真正的差异在像素上，所以那部分靠截图 + 读像素（`SWITCH ok`）证；界面测试只覆盖「结构、真数据、不落盘」。两者互补，单拎哪个都不够。
2. **样稿只有一屏**。任务书要求的三张卡都在，但正式界面里的其他卡（留痕、喊人记录、定时记录、插件……）没有做进样稿——一轮只比风格，不做全面重做。
3. **左侧导航是占位**。「今晚/规则/记录/设置」四项里只有「今晚」是当前页，其余三项点了没有反应，也没有做禁用态的说明——它是用来给「A 这套适不适合做多页签」这个问题提供判断依据的，不是真导航。
4. **A 的渐变底不做跟随系统强调色**。任务书里「跟随系统强调色」需要读注册表里的系统主题色并响应变化，那是正式实施时才值得做的接线，样稿里固定成 `#0067C0`（Win11 默认强调色）。
5. **四级 DPI 没逐档量**。样稿窗按 96 DPI 的逻辑单位写死宽高（900×760），在 125% / 150% 下会等比放大，可能在低分屏上超出屏幕高度。真机截图是在当前 150% 缩放下拍的（截出来 1125×950 物理像素，正好等于逻辑值除以 1.5 再乘回去）。
6. **样稿不落盘是刻意的**。用户为了比较风格会反复点开关，如果落盘就是「看个样稿把设置改坏了」。这一点有测试钉住，不是口头承诺。

---

## 六 改动清单

### 新增（11 个）

| 文件 | 字节 | 是什么 |
|---|---|---|
| `src/DragonButler.Core/M2/BusyAtDue.cs` | 2,770 | 决议③ 的判定与留痕话术（纯函数） |
| `src/DragonButler.App/M1/BusyAsk.cs` | 6,232 | 决议③ 的弹框（自建小窗，不用 MessageBox） |
| `src/DragonButler.App/Preview/PreviewData.cs` | 3,705 | 从真设置文件读三张卡要用的数据，只读 |
| `src/DragonButler.App/Preview/PreviewPalette.cs` | 9,543 | 四套风格的全部数值（颜色/圆角/间距/字号/字体） |
| `src/DragonButler.App/Preview/PreviewParts.cs` | 14,402 | 卡片、行、开关、导航栏的渲染 |
| `src/DragonButler.App/Preview/PreviewWindow.cs` | 7,361 | 样稿窗与顶部切换条 |
| `tests/DragonButler.Core.Tests/BusyAtDueTests.cs` | 2,614 | 决议③ 五条 |
| `tests/DragonButler.App.UiTests/PreviewWindowTests.cs` | 9,665 | 样稿四条 |
| `scripts/ui-preview-shots.ps1` | 9,554 | 四套截图 + 切换验证 |
| `docs/proto/u0_style_{a,b,c,d}.png` | 70,282 / 72,696 / 80,356 / 46,728 | 四张主界面 |
| `docs/proto/u0_schedule_{a,b,c,d}.png` | 7,205 / 13,489 / 15,033 / 5,995 | 四张排班表特写 |

### 修改（3 个）

| 文件 | 改了什么 |
|---|---|
| `src/DragonButler.App/App.xaml.cs` | 新增 `--ui-preview` 分支（`UiPreviewSwitch` + `TryRunUiPreview`），认出后不调 `base.OnStartup` |
| `src/DragonButler.App/M1/ScheduleRunner.cs` | 新增 `BusyAsk` 回调；`SkippedBusy` 分支从「直接跳过」改成「问一句再判」 |
| `src/DragonButler.App/MainWindow.Schedule.cs` | `EnsureSchedule()` 里接上 `_schedule.BusyAsk = AskBusyAtDue;` |

功能代码别的没动。v1 冻结区（`Dragon Butler/`）一行没碰。
