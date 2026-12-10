# v2 插件在线获取入口 · 交付报告

分支 `feat/plugin-download-entry` → 合并提交 `2a03050`；修复 `fix/plugin-market-staging-dir` → 合并提交 `109f4a0`。

## 这一轮解决什么

插件窗之前只有一个「从文件安装…」，用户得自己去找 zip、下三件套、再挑文件。这一轮补上一个入口：
**从 Release 里列出三件齐全的包，点一下下载并安装，仍然走原来那三道闸门。**

主程序不因为多这个入口就放宽任何一条：下载回来的包和手动挑的包走的是同一个 `InstallFrom`。

## 用户看到什么 / 代码做什么

| 用户看到的 | 代码实际做的 | 一致？ |
|---|---|---|
| 「在线获取」+ 一句说明 | `PluginMarket.Build()` 段落标题 + 说明文字 | ✅ |
| 打开插件窗时状态行是「点『刷新列表』看看线上有什么。」 | `Say(...)` 只在构造时写一次，**没有任何自动请求** | ✅ |
| 点「刷新列表」→「有 1 个可以装。」 | `LoadAsync()` 取 `PluginCatalog.ApiUrl`，`Parse` 后按数量写状态行 | ✅ |
| 每条包显示「名字 版本 大小 KB」+「下载并安装」 | `PluginOffer.Display` + `Plugin_OfferInstall_<name>` | ✅ |
| 点安装 → 「正在下载 …」→「装好了：miyoushe 0.1.0。」 | `InstallAsync`：下载到 `.downloads/<name>-<version>` → `InstallFrom` → `onInstalled()` 重画已装列表 | ✅ |
| 下载失败 → 「下载没完成：<原话>」 | `DownloadAsync` 返回的问题原文，不吞 | ✅ |
| 闸门没过 → 「<第几道>没过：<原因>」 | `DescribeStep(result.Step)` + `result.Reason` | ✅ |
| 已装列表里只出现真插件 | `ListInstalled` 跳过点开头内部目录 | ✅（本轮修复） |

## 隐藏行为申报

| 行为 | 默认值 | 留痕可见？ |
|---|---|---|
| 打开插件窗不联网 | 无自动请求 | ✅ 状态行明写「点『刷新列表』」 |
| 单并发：刷新与安装互斥 | `bool busy` | ⚠️ 互斥时不写提示，按钮变灰。判断为可接受：按钮灰掉就是可见状态 |
| 下载暂存目录 `.downloads` | 装完 `finally` 里连目录一起删 | ✅ 「打开插件目录」里看不到残留 |
| 单包上限 8 MB | `PluginCatalog.MaxPackageBytes` | ❌ 超限只说「包太大」，不说上限数字。记为待改 |
| 只认 https + 白名单域名 | `AllowedHosts` 四个 | ⚠️ 拦下来时状态行说「地址不在白名单里」，不说具体域名 |
| 同一插件多个 Release 取版本高的 | `IsNewer` 先 `Version.TryParse` 再退字符串 | ✅ 列表里只出现一条，版本号可见 |

## 测试

| 层 | 数量 | 位置 |
|---|---|---|
| Core：目录解析与下载 | 11 条，全用假 `HttpFetcher`，不碰网络 | `tests/DragonButler.Core.Tests/PluginCatalogTests.cs` |
| Core：安装器回归 | +1 条（点开头目录不进清单） | `tests/DragonButler.Core.Tests/PluginInstallerTests.cs` |
| UIA：入口与「不偷偷联网」 | +2 条 | `tests/DragonButler.App.UiTests/PluginPanelTests.cs` |

假 `HttpFetcher` 覆盖的边界：缺签名的包不收、白名单外地址不收、草稿发布不收、多版本取高、
下载中途失败要把已写的清干净、超上限不落盘、网络断了返回原话不抛、`IsAllowed` 只认 https。

## 真机验收

判据用**打包后的 `发布\v2\JSimpleTool-v2-v0.3-win-x64\JSimpleTool.exe`**，不是 `bin` 里的开发产物。

步骤：清空 `%LocalAppData%\DragonButler\v2\plugins` → 起 App → 点插件卡 → 点「刷新列表」
→ 点「下载并安装」。

| 时刻 | 屏幕 | 磁盘 |
|---|---|---|
| 打开 | 已装列表「还没装任何插件」；在线获取「点『刷新列表』看看线上有什么。」 | 空目录 |
| 刷新后 | 「有 1 个可以装。」；卡片「miyoushe 0.1.0 35 KB」 | 空目录 |
| 装完 | 「装好了：miyoushe 0.1.0。」；已装列表只有 `miyoushe 0.1.0 / 装好了。` | `miyoushe\` 下 4 个文件，`.downloads` 已清 |

截图：

- [点刷新后、装之前](../proto/v2-plugin-market-before.png)
- [装好之后](../proto/v2-plugin-market-installed.png)

## 自我修复日志

### 1. `.downloads` 被当成一个插件列出来

- **现象**：装完之后已装列表多出一行「.downloads　装上了但用不了：目录里没有 zip 包」。
- **定位**：`PluginInstaller.ListInstalled` 遍历 `_root` 下所有子目录，只跳过了 `*.installing`；
  下载暂存目录 `.downloads` 是这一轮新加的，没进跳过名单。
- **改动**：跳过点开头目录（插件名不可能以点开头，点前缀本来留给主程序自己）；
  `InstallAsync` 的 `finally` 里连 `.downloads` 一起删。
- **复测**：清空插件目录重跑，列表只剩 `miyoushe` 一行；磁盘上无 `.downloads`。

### 2. 首轮真机装不上（网络，不是代码）

- **现象**：点「下载并安装」后停在「正在下载…」，最后报「下载失败：… (github.com:443)」。
- **定位**：本机 hosts 把 `github.com` 钉在 `140.82.114.3`，实测三次只通 0 次；
  逐个探候选 IP，`20.175.192.147` 三次全通。同一时刻 `curl` 直取资产也是通的——不是代码问题。
- **改动**：hosts 换成 `20.175.192.147`。无代码改动。
- **复测**：同一步骤一次成功。

## 顺带修的老坑

`scripts/check-file-size.ps1` 原来默认查暂存区，合并之后暂存区为空，
脚本打印「没有要检查的文件」并 `exit 0`——绿色，但一个文件都没查。
现在默认查 `git ls-files` 全量，`-Staged` 才看暂存区，取不到清单一律 `exit 2`。

## 闸门

`.\scripts\verify.ps1 -Quick` 退出码 0：

```
主工程编译        警告 0 / 错误 0
探针与替身编译    OK
功能断言          22 组全过
v2 xUnit（Core）  480 通过 / 0 失败
v2 真启动（FlaUI） 84 通过 / 0 失败（面板删除前是 92，减少的 8 条见下节）
文件大小闸门      OK（上限 20 KB，白名单 14 个存量文件）
收起态零滚动      ZERO-SCROLL fold summary=True start=True add=True
```

## 面板删除（2026-12-10 用户指令）

用户点名拆掉插件面板的**视图层**，理由是外观与 UI01 范式脱节、而这套外观本来就要被整体改版推翻。
这条属用户指令，不违反「外观冻结」——外观冻结管的是「不许自行打磨」，不管「用户点名要拆」。

删除提交 `e4714ed`「feat(app): 删除插件面板视图层，后端全留」，7 files changed, +19 / −837：

| 文件 | 变更 |
|---|---|
| `src/DragonButler.App/Plugins/PluginPanel.cs` | −307（整份删） |
| `src/DragonButler.App/Plugins/PluginMarket.cs` | −266（整份删） |
| `tests/DragonButler.App.UiTests/PluginPanelTests.cs` | −216（整份删） |
| `src/DragonButler.App/MainWindow.xaml` | 删 `CardPlugin` 整块（`Launcher_Card_Plugin`、`CardPlugin_Click`），原处留一行注释指向 Core 后端 |
| `src/DragonButler.App/MainWindow.xaml.cs` | −20：`CardPlugin_Click` 整段删（含它建 `FeatureWindow` 的那几行） |
| `tests/DragonButler.App.UiTests/ShellTests.cs` | `启动器_八个入口都在()` 改名 `启动器_七个入口都在()`，入口表删 `Launcher_Card_Plugin` 一条；`启动器_没有演示卡_关于卡_插件卡()` 钉住「插件卡不许回来」 |
| `AGENTS.md` | +7：记「插件面板视图层已删除（删除系用户指令，不违反外观冻结）」 |

**后端一行没动**：`PluginInstaller.InstallFrom`、三层闸门（SHA-256 → ed25519 → `AssemblyLoadContext`）、
`plugin-catalog.log` 流水账、签名校验逻辑与 `PluginGateTests` 39 条 + `PluginInstallerTests` 22 条
全部保留，它们是改版后新界面的接回点。二维码登录窗（475×468）不在删除范围。

被删的 8 条 UIA 用例，逐条列出（`git show e4714ed^:tests/DragonButler.App.UiTests/PluginPanelTests.cs`）：

1. `插件_这一屏该有的几样都在()`
2. `插件_空目录时说还没装()`
3. `插件_坏掉的那一条会被列出来并写明原因()`
4. `插件_不再说加载器还没接上()`
5. `插件_安装按钮能点()`
6. `插件_启动器卡片不再说让别人写()`
7. `插件_在线获取入口在且刷新鲜可点()`
8. `插件_打开时不偷偷联网()`

UIA 总量 92 → 84，**减少的 8 条全部来自这一份文件**，没有别处被动过。
入口「不许回来」由 `ShellTests.启动器_七个入口都在()` 与 `启动器_没有演示卡_关于卡_插件卡()` 钉住。

## 线上资产

`v0.3` Release 现有五项：

| 资产 | 字节 |
|---|---|
| `JSimpleTool-v2-v0.3-win-x64.zip` | 66,861,095 |
| `SHA256SUMS.txt` | 99 |
| `plugin-miyoushe-0.1.0.zip` | 36,731 |
| `plugin-miyoushe-0.1.0.zip.sha256` | 92 |
| `plugin-miyoushe-0.1.0.zip.sig` | 64 |

插件包用发布私钥签的。私钥放在**仓库外的本机安全位置**，不进仓库、不进任何同步盘；
具体路径与保管方式见本地文档，不在本文重复。打包工具自验通过后才上传，所以列表里这一条装得上。

## 还没做的

- 离线 / 超时的重试按钮：现在失败只能再点一次「下载并安装」。
- 上限数字、被拦下的域名写清楚：见上文「隐藏行为申报」两处 ❌/⚠️。
- 插件列表里的「卸载」：这一轮没碰。
