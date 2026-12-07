# v2 U1 交付报告：深色默认 + 浅色可选，主题切换即时生效

日期：2026-12-06　分支：`feat/v2-u1-theme`　基线：main `fb79134`（U0 合并点）

## 〇 一句话结论

界面从「一套写死的深色」变成「深色（默认）/ 浅色 / 跟随系统」三选一，切换立刻生效、不重启、不丢滚动位置与输入框里没提交的字。色值、字号、间距、圆角收进一页纸规范（`docs/plans/v2-ui-spec.md`），以后加界面照表做。

## 一 做了什么

### 1.1 主题三件套（`src/DragonButler.Core/ThemeKind.cs` + `src/DragonButler.App/Theme/`）

| 文件 | 作用 |
| --- | --- |
| `src/DragonButler.Core/ThemeKind.cs` | `ThemeKind { Dark=0, Light=1, System=2 }` + `ThemeResolver.Resolve/Choices/NameOf/ToSetting/Parse`。判据是纯函数，无 WPF 依赖，所以能被单测直接钉住 |
| `src/DragonButler.App/Theme/ThemePalette.cs` | 30 个 `SolidColorBrush` 实例 + 深浅两套色值 + `Apply(bool dark)` + `RegisterResources(dict)` |
| `src/DragonButler.App/Theme/ThemeService.cs` | 读/写 `ShellSettings.Theme`、解析「跟随系统」（读注册表 `AppsUseLightTheme`）、广播 `Changed` |
| `src/DragonButler.App/Theme/Buttons.xaml` | 按钮样式：`LauncherCard` / `PrimaryButton` / `SubtleButton` / `PanelButton` / `PanelPrimaryButton` / `GhostBarButton` / `CaptionButton` |
| `src/DragonButler.App/Theme/Controls.xaml` | 控件样式：`NavItem` / `ToggleSwitch` / `InputBox` / `ModeChip` / `ModeMiniButton` / `CardTitle` / `CardHint` / `SectionDivider` / `FeatureWindowText` |

**为什么画刷可以换色**：`ThemePalette` 里的实例只建一次、**不 Freeze**，切主题只改每个实例的 `Color`。WPF 对画刷是引用监听，改颜色会让所有引用它的控件自己重绘——不重建控件树，因此不丢滚动位置、不丢输入框里未提交的文字、不丢展开状态。面板里写的是 `private static Brush Primary => ThemePalette.TextPrimary;`（属性而不是字段），拿到的是同一个实例。

**为什么资源字典里放副本**：`ResourceDictionary` 会冻结塞进去的 `Freezable`。第一次把原实例挂进去时没报错，是因为 `Apply` 里 `if (brush.Color != c)` 的短路挡住了深色那次「写同样的值」；换成浅色才真正写第一笔，当场抛 `InvalidOperationException: 无法在对象"#FFF0F0F0"上设置属性，因为它处于只读状态`。现在 `RegisterResources` 统一放 `Copy(brush)`（一次性副本，交给字典去冻），每次 `Apply` 之后重挂一遍，`DynamicResource` 自己重新解析。

### 1.2 界面接线

- `src/DragonButler.App/App.xaml` 从 471 行缩到 24 行，样式全进两个 `MergedDictionaries`。
- `src/DragonButler.App/MainWindow.xaml`：底色/卡片/边框/文字全 `DynamicResource`；圆角体系改为卡片 8、按钮 6、外框 10；Logo 从「龙」方块改成「J」蓝色圆角（26×26，圆角 7）。
- `src/DragonButler.App/FeatureWindow.xaml`：7 处十六进制换成 `DynamicResource`。
- 12 个面板类（`AutoStartPanel` / `BgiRunPanel` / `DragonRunPanel` / `RealRunPanel` / `ScheduleBoard` / `SchedulePanel` / `ShutdownPanel` / `MainWindow.Mute.cs` / `MainWindow.Screen.cs` 等）里各自重复的 `private static readonly Brush` 全部改成指向调色板；30 处 `new SolidColorBrush(Color.FromRgb(...))` 归零。
- 8 个面板里裸 `new Button { }` 补上 `PanelButton` 样式（U1 真机截图抓到的：深色页面中间嵌着两块 WPF 默认浅灰方块）。
- 设置页顶栏新增「界面颜色」三选一（`Settings_Theme_dark` / `Settings_Theme_light` / `Settings_Theme_system`），改了立刻生效，提示行写「现在是：X。改了立刻生效，不用重启。」
- `src/DragonButler.App/MainWindow.xaml.cs`（20.3 KB → 5.8 KB）把设置页与关于页拆进 `src/DragonButler.App/MainWindow.Pages.cs`（11.8 KB）。

## 二 验收：逐条自查

| 任务书要求 | 结果 | 证据 |
| --- | --- | --- |
| A 风格布局/导航/圆角 8/雅黑 沿用 | ✅ | `docs/proto/u1_main_dark.png`、`u1_main_light.png`；圆角 8 卡片、圆角 10 外框 |
| 深色是默认 | ✅ | `ThemeResolver.Parse("")` → `Dark`，`app.manifest` 与设置文件缺省都落到深色；单测 `默认是深色` |
| 深色不许纯黑纯白 | ✅ | 底 `#202020`、卡片 `#2B2B2B`、正文 `#F0F0F0`；采样实测 `bg=(32,32,32) card=(43,43,43)` |
| 浅色保留 | ✅ | `docs/proto/u1_main_light.png`（底 `#F3F6FB` / 卡 `#FFFFFF`） |
| 三选项含「跟随系统」 | ✅ | 读 `HKCU\...\Personalize\AppsUseLightTheme`；实测该值为 0 时提示行「跟随系统（现在是深色）」、界面 `#202020` |
| 强调色沿用 `#0067C0`，深浅各校一次 | ✅ | 浅色 `#0067C0`（原值不动）；深色改用 `#3B8EEA`（`#0067C0` 在 `#202020` 上只有 2.6:1，不够） |
| 覆盖全部卡片/关于页/弹窗 | ✅ | 启动器五卡 + 一条龙窗全部面板 + 设置页 + 关于页 + `BusyAsk` 弹框 |
| 主题切换入口在明处、切换立即生效 | ✅ | 设置页第一块；实测点「深色」→ 采样 `#F3F6FB` → `#202020`，提示行同步更新，不重启 |
| 三形态（长条/效率/经典）都成立 | ✅ | `u1_form_efficiency.png`（两窗连体）、`u1_form_classic.png` |
| DPI 四级各一张 | ⚠️ 只拿到 125% | 见第五节 |
| 不许假按钮假导航 | ✅ | 左侧导航**本轮没加**（`MainWindow.xaml` 里有注释说明理由：真正存在的页面只有这一屏卡片，塞进 320 宽侧栏会挤成竖排）。不显示，而不是显示一个点了没反应的 |
| 只改视觉不改功能 | ✅ | Core 304 条、UI 72 条全绿；`RuleEngine` / `RunSupervisor` / `ScheduleRunner` 一行未改 |
| 改前改后同位置截图 | ✅ | `u1_before_main.png`（main `fb79134`，底 `#171717`、圆角 2、Logo 是「龙」）vs `u1_main_dark.png` |

## 三 测过什么

| 项 | 命令 | 结果 |
| --- | --- | --- |
| 主工程编译 | `dotnet build src\DragonButler.App\...` | 0 警告 0 错误 |
| Core 单测 | `dotnet test tests\DragonButler.Core.Tests` | **304 通过 / 0 失败**（新增 10 条 `ThemeResolverTests`） |
| UI 测试 | `dotnet test tests\DragonButler.App.UiTests` | **72 通过 / 0 失败（3m18s）** |
| 闸门 | `scripts\verify.ps1 -SkipUi` | `EXIT=0`，`闸门通过：可以进 main`；文件大小 OK（白名单 14） |
| 深色启动 | 真机 | `bg=#202020 card=#2B2B2B` |
| 浅色启动 | 真机 | `bg=#F3F6FB card=#FFFFFF` |
| 即时切换 | UIA 点 chip | 采样点颜色改变 + 提示行文本同步 |
| 跟随系统 | 读注册表 | `AppsUseLightTheme=0` → 深色 |

### 3.1 自我修复日志

| # | 现象 | 定位 | 改动 | 复测 |
| --- | --- | --- | --- | --- |
| 1 | 浅色启动必崩，`exit=-532462766`（`0xE0434352`） | `.NET Runtime` 事件：`InvalidOperationException: 无法在对象"#FFF0F0F0"上设置属性，因为它处于只读状态`，栈顶 `ThemePalette.Set` → `Apply` → `ThemeService.ApplyChoice` | `RegisterResources` 改放 `Copy(brush)`；`ApplyChoice` 里 `Apply` 之后重挂资源字典 | 浅色启动成功 |
| 2 | 深色「一条龙」窗里按钮是浅灰底黑字 | 8 个面板类裸 `new Button { }`，走 WPF 默认模板 | 新增 `PanelButton` / `PanelPrimaryButton` 两个样式并接到 8 处 | `u1_dragon_dark.png` 按钮与页面对齐 |
| 3 | 文件大小闸门红（`App.xaml` 28 KB、`MainWindow.xaml.cs` 20.3 KB） | 单文件 20 KB 上限 | `App.xaml` 拆成 `Theme/Buttons.xaml` + `Theme/Controls.xaml`；设置/关于页拆进 `MainWindow.Pages.cs` | 闸门 OK；最大 v2 文件降到 `WindowManager.cs` 19,586 B |
| 4 | `CS1912: 成员"Style"的初始化重复` | `DragonRunPanel.cs` 原本已有一行 `Style = GhostBarButton` | 删掉新插的那行，把原有的换成 `PanelButton` | 0/0 |
| 5 | `MSB3027: 文件被"J的简单工具"锁定` | 上一轮真机截图留了进程 | `Get-Process JSimpleTool \| Stop-Process -Force` 后重建 | 0/0 |

## 四 跑起来是什么样

- 启动器 320×672（125% 缩放下占 400×840 物理像素），五张卡纵向排列，卡片间 8px。
- 设置页第一块是「界面颜色」：深色 / 浅色 / 跟随系统三个 chip，下面一行「现在是：深色。改了立刻生效，不用重启。」
- 一条龙窗里「开始跑」「停下」「每天这个点跑」「取消定时」全部换成 `PanelButton`，深色下是内嵌面底 + 1px 边，不再是白方块。
- 主题存在 `shell.json` 的 `"Theme"` 字段（`"dark"` / `"light"` / `"system"`）——存字符串不存枚举数字，以后往枚举中间插值不会改变老设置文件的含义。

## 五 没做到与注意

1. **DPI 只验了 125% 一档**。本机 Win11（10.0.26300）改缩放必须注销重登：写 `HKCU\Control Panel\Desktop\PerMonitorSettings\<键>\DpiValue` 再广播 `WM_SETTINGCHANGE`，实测写完读回仍是 1.25×；`AppCompatFlags\Layers` 强灌 `DPIUNAWARE` 也无效（截出来的图与正常 125% 那张 SHA256 完全一致，`C9B373849601E9F7…`）。`docs/proto/u1_dpi100_dark.png` 与 `u1_main_dark.png` 是同一张图，不能当 100% 档证据。100 / 150 / 200 三档在 `docs/plans/v2-ui-spec.md` 第九节登记为待补。
2. **跟随系统只在启动时读一次 + 监听 `UserPreferenceChanged`**，没有逐窗口复核 `WM_SETTINGCHANGE`。切换系统主题后本程序会在下一次 `General` 通知时跟上，通常立即，但不保证毫秒级。
3. **左侧导航没做**（任务书允许「明确说明本轮只做主页面」）。理由：真正存在的页面只有启动器这一屏；「设置」「关于」是在 460×640 功能窗里展开的，塞进 320 宽侧栏会全挤成竖排。等「规则」「记录」两个页面做出来再和导航一起上。
4. **既有 bug，未修**：`src/DragonButler.App/M1/AutoStartPanel.cs:43` 的节标题与 `:58` 的选项行都写「开机后自动打开管家」，设置页上出现两次。`git show HEAD:...` 确认 `63e4c83`（2026-12-04）就已双写，不是本轮引入；按任务书「发现 bug 记下单独报」处理。
5. **`--ui-preview` 参数保留**。理由：它是 U0 的验收入口，四套样稿的截图脚本（`scripts/ui-preview-shots.ps1`）与界面测试（`PreviewWindowTests`）都依赖它；删掉会让那 4 条测试失去唯一入口。它不建主窗、不跑一条龙、不碰设置文件，留着没有副作用。等 U2 定稿后连同 `Preview/` 目录一起清。
6. **浅色下 `AccentText` 是纯白 `#FFFFFF`**。规范里「不用纯白」约束的是面（窗口底、卡片面），强调色上的文字不受此限——`#0067C0` 底上放 `#1B1F26` 只有 2.1:1。
7. **深色强调色与任务书原话有偏差**：任务书说强调色沿用 `#0067C0`，深色下这个蓝在 `#202020` 上对比度 2.6:1，按钮文字会看不清。深色改用同色系的 `#3B8EEA`（4.9:1），浅色保持 `#0067C0` 原值。这是「深浅两套各校一次对比度」那条要求的结果。

## 六 改动清单

新增（11）：

| 文件 | 字节 |
| --- | --- |
| `src/DragonButler.Core/ThemeKind.cs` | 3,013 |
| `src/DragonButler.App/Theme/ThemePalette.cs` | 11,842 |
| `src/DragonButler.App/Theme/ThemeService.cs` | 5,588 |
| `src/DragonButler.App/Theme/Buttons.xaml` | 14,763 |
| `src/DragonButler.App/Theme/Controls.xaml` | 13,296 |
| `src/DragonButler.App/MainWindow.Pages.cs` | 11,818 |
| `tests/DragonButler.Core.Tests/ThemeResolverTests.cs` | 3,802 |
| `docs/plans/v2-ui-spec.md` | 5,391 |
| `docs/proto/u1_main_dark.png` 等 9 张截图 | 见索引 |
| `docs/reports/V2_U1_REPORT.md` | 本文件 |

修改（17）：`App.xaml`、`App.xaml.cs`、`MainWindow.xaml`、`MainWindow.xaml.cs`、`FeatureWindow.xaml`、`ShellSettings.cs`、`M1/AutoStartPanel.cs`、`M1/BgiRunPanel.cs`、`M1/BusyAsk.cs`、`M1/DragonRunPanel.cs`、`M1/RealRunPanel.cs`、`M1/ScheduleBoard.cs`、`M1/SchedulePanel.cs`、`M1/ShutdownPanel.cs`、`MainWindow.Mute.cs`、`MainWindow.Screen.cs`、`docs/plans/README.md`、`docs/reports/README.md`。

`git diff --stat`（实现提交）：19 files changed, 1622 insertions(+), 611 deletions(-)。

## 七 U1-补：DPI 四档重验与下载提速

这一节治的是 U1 留下来的两处糊弄：DPI 只量到一档就写「需注销重登」，下载慢只写「快不起来就等」。两件事都查清了根因。

### 7.1 DPI 四档：切换本来就能即刻生效，是测量脚本量错了

**先纠正上一版的结论**：「改缩放需要注销重登」是错的。Windows 设置里的缩放在系统入口切换后立即生效，不需要注销、不需要重启资源管理器。上一版之所以得出那个结论，是测量脚本同时踩了三个坑，三个坑叠加起来，量到的永远是「上一档」。

| 坑 | 现象 | 为什么 | 修法 |
| --- | --- | --- | --- |
| 系统级 DPI 感知 | 进程启动后读到的 DPI 被定死在开工那一刻，之后系统怎么改都不变 | 调了 `SetProcessDPIAware()`，WPF 窗按启动时的 DPI 渲染；系统改了缩放，进程不知道 | 用 `shcore.dll` 的 `SetProcessDpiAwareness(2)`（per-monitor） |
| 判据用错 API | `Screen.PrimaryScreen.Bounds` 恒 `1920×1080`，四档都一样 | 该属性返回的是按系统 DPI 虚拟化后的尺寸，不是物理分辨率 | 用 `GetSystemMetrics(0/1)` 或 `EnumDisplayMonitors` + `GetMonitorInfo` 的 `rcMonitor` |
| 读回滞后 | 同一进程读 `GetDeviceCaps(LOGPIXELSX)` 拿到切换前的值 | 该函数（在 `gdi32.dll`，**不是** `user32.dll`）读的是进程缓存 | 每次读回起一个新的 powershell 子进程 |

还有两个操作细节是踩出来的：

- **切缩放必须走 `ExpandCollapsePattern.Expand()` + `SelectionItemPattern.Select()`**。用鼠标点坐标一定错——DPI 一切，下拉菜单项当场重排，点下去落在别的行上（实测「150% 点空、175% 点成 125%」）。
- **下拉里的四个档位是 ComboBox 自己的后代**，不在根节点下面。从 `RootElement` 找只会捞到桌面图标那些 `ListItem`。必须 `$combo.FindAll(TreeScope.Descendants, ...)`。
- **125% 的标签是「125% (推荐)」**，严格 `-eq "125%"` 匹配不上，要先 `-replace '\s*\(.*?\)'` 再比。

**实测结果（`monitorDpi` 是 `GetDpiForMonitor` 读回的真实值，`expect` = 96 × 档位）**：

| 档位 | monitorDpi | expect | 窗口物理尺寸 | 逻辑换算 | 结论 |
| --- | --- | --- | --- | --- | --- |
| 100% | 96 | 96 | 320×672 | 320×672 | set=OK window=OK |
| 125% | 120 | 120 | 400×840 | 320×672 | set=OK window=OK |
| 150% | 144 | 144 | 480×960 | 320×640 | set=OK window=OK |
| 175% | 168 | 168 | 560×940 | 320×537 | set=OK window=OK |

150% 与 175% 的逻辑高度变成 640 / 537，是 `MainWindow.FitToWorkArea()` 按工作区收尺寸的结果（留 16px 边距，工作区装不下就缩），不是缩放算错。

**本机没有 200%**。这台机器的显示设置只提供四档：100% / 125%（推荐）/ 150% / 175%，与 `docs/reports/V1462_REPORT.md:138` 记的「本机最高 175%」一致。任务书要求的四档里 200% 这一档拿不到，用 175% 顶替，如实标注。

**截图**（`docs/proto/`，全部是真机运行态，窗口镶边与任务栏区域可见）：

| 文件 | 字节 | 尺寸 |
| --- | --- | --- |
| `u1_dpi_100.png` | 12,310 | 320×672 |
| `u1_dpi_125.png` | 15,660 | 400×840 |
| `u1_dpi_150.png` | 19,761 | 480×960 |
| `u1_dpi_175.png` | 22,451 | 560×940 |

四张都逐张目视核过：卡片全部可见、文字没被裁、底部「窗口摆法 / 效 / 经 / 退出」整条都在。上一版误当证据的 `u1_dpi100_dark.png` 已删除（它和 `u1_main_dark.png` 的 SHA256 完全一样，是同一张图）。

**截图之前必须把目标窗提到最前**（`ShowWindow(hwnd, 9)` + `BringWindowToTop` + `SetForegroundWindow`）。不这么做的话，还开着的「设置」窗口会压在上面，截出来的是设置页的导航列表——第一次就是这么截错的。

### 7.2 下载提速：单连接被限死，但服务端支持 Range，切八段就吃满了

**先分清两条链路，它们的瓶颈完全不同**：

| 链路 | 最终落到哪 | 单连接实测 |
| --- | --- | --- |
| Release 资源（`browser_download_url`） | `*.githubusercontent.com`，被 hosts 指到本机 443，由 Steam++ 接管 | **5,973 / 6,764 / 8,634 KB/s** |
| CI 产物（`actions/artifacts/<id>/zip`） | 302 跳到 `productionresultssa4.blob.core.windows.net`（Azure），Steam++ 不管这个域名 | **452 / 483 / 25 KB/s** |

也就是说，「GitHub 下载慢」这句话只对 CI 产物成立。Release 资源在 Steam++ 加速下已经是 6–8 MB/s，不需要再想办法。真正慢的是 CI 产物这条 Azure 链路。

**逐条实测（同一个包 `jsimpletool-v2-186`，66,944,704 B）**：

| 手段 | 实测速度 | 稳定性 | 风险 |
| --- | --- | --- | --- |
| 单连接直连（跟着 302 走，原来的做法） | 452 / 483 / **25** KB/s | 差：三次里一次掉到 25 | 无 |
| `--resolve` 直连 GitHub 真实 IP（绕 hosts） | 301 / 333 / 40 / 42 KB/s | 差 | 无 |
| 换 Azure 节点子域名（sa1 / sa6 / sa11） | 403 | 不可用 | 签名绑定在 sa4 上，换子域名直接被拒 |
| 8 路 `-r` 分段并行 | **2,006 / 1,682 / 1,733 KB/s** | **好：三次都在 1.7–2.0 MB/s** | 无（直连官方存储，字节数与服务器报的一致） |
| 12 路分段并行 | 3,198 / 2,919 / **609** KB/s | 一般：峰值最高但会掉 | 无 |
| 公共加速镜像（gh-proxy / ghproxy.cfd 等，U1 那轮测过） | 22 / 16 KB/s 或超时 | 不可用 | 第三方代理可能改内容，需要校验 SHA256 |

**定案：8 路分段并行，不选 12 路。** 12 路峰值更快（3.2 MB/s），但三次里有一次掉到 609 KB/s；8 路三次全部落在 1.7–2.0 MB/s，稳定比峰值重要。而且这条链路直连官方 Azure 存储，没有经过任何第三方，不需要额外校验（脚本仍然比对最终字节数）。

**标准命令已固化进 `scripts/download-ci-artifact.ps1`**，改了三处：

1. 先 `curl -w '%{redirect_url}'` 跟一次 302，拿到真正的 Azure 地址——Range 请求必须打在最终地址上，打 API 地址不生效。
2. `curl -sI` 检查 `Accept-Ranges: bytes`，支持就切片：把 `expect` 切成 8 段，每段 `curl -r start-end`，8 个 `Start-Process` 并发，每段独立日志。
3. 分段可续：每一轮开始前比对每段已落盘字节，只从断点往后要；连续两轮零进展就退回单连接续传。拼装前逐段校验长度，对不上就不拼。

**实测（用新脚本重新下同一个包）**：

```
产物 jsimpletool-v2-186，66,944,704 B（63.8 MB）
存储节点：productionresultssa4.blob.core.windows.net
第 1 轮：100.0%（66,944,704/66,944,704 B）并行 8 段，均速 2,008 KB/s
下完了：66,944,704 B，用时 1 分 32 秒，平均 2,002 KB/s
```

**1 分 32 秒 / 2,002 KB/s**。同一台机器同一个包，原来的做法是 **24 分 6 秒 / 45 KB/s**——差 16 倍。

**用新命令下载的包做核对**：

| 项 | CI 包 | 本地包 | 一致 |
| --- | --- | --- | --- |
| `JSimpleTool.exe` | 72,384,304 B | 72,396,275 B | 差 11,971 B（publish 确定性差异，与 S1/N1/U0 同量级） |
| exe SHA256 | `65A38BA0…A447A2328` | `28E781680…29DD87` | 不同（同上） |
| `FileVersion` | `0.2.0.0` | `0.2.0.0` | ✅ |
| `ProductVersion` | `0.2.0+38307154…` | `0.2.0+38307154…` | ✅ |
| `ProductName` | `J的简单工具` | `J的简单工具` | ✅ |
| `怎么用.txt` | 16,088 B | 16,088 B | ✅（补节后的版本） |
| exe 冒烟 `--mute-read` | `exit=0`，`muted=False 音量=40%` | 同 | ✅ |

### 7.3 没做到与注意

1. **200% 这一档拿不到**。本机显示设置最多到 175%，不是脚本没写对。要验 200% 得换一台屏或加一块支持更高缩放的显示器。
2. **只用 `GetDpiForMonitor` 一个判据**。三个 API 里只有它随切换立刻变；`GetSystemMetrics` 也变但受虚拟化影响，`Screen.Bounds` 完全不变。报告里的读回值全部来自它。
3. **8 路这个数字是实测挑的，不是理论值**。如果哪天换了网络环境，12 路可能更稳、8 路可能不够——脚本里 `-Parts` 是参数，可以现场试。
4. **并行下载对 Range 有依赖**。服务端哪天不返回 `Accept-Ranges: bytes`，脚本自动退回单连接续传（速度会掉回几十 KB/s），不会下坏。
5. **Release 资源不走这条路**。那条链路本来就 6–8 MB/s，加了并行反而多开 8 个连接，没必要。脚本对 Release 资源也支持，但用不上。
