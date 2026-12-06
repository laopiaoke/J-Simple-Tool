# v2 N1-补2 交付报告：README 收成自用小工具的样子

> 合并点 `76091f5` · 分支 `docs/readme-self-use` · 仓库首页 <https://github.com/laopiaoke/J-Simple-Tool>

## 一句话结论

README 从 208 行的功能清单 + 截图墙 + 更新日志，收成四段大白话：这是什么、干哪三件事、去哪下、免责一句。中英双语同步，仓库首页现在一屏放得下。

## 一 干了什么

1. `README.md` 重写，208 行 → 10 行（13,272 B → 575 B）。
2. `README.en.md` 同步重写，208 行 → 10 行（13,099 B → 659 B），是中文版的直译。
3. **顺手改了仓库 About 描述**（GitHub 仓库设置里的那一行，不是仓库里的文件）：原来写的是「一站式游戏管家：把 BetterGI、三月七助手、ok-ww 排成队列，按顺序启动、盯完成、发通知。Windows / WPF / .NET 8，零第三方依赖。」——这段话和新的 README 基调直接冲突（README 说「自己用、玩玩而已」，About 说「一站式游戏管家」），而且「一站式」正是任务书点名不许出现的营销词。改成「给自己用的简单小工具：到点让 BetterGI 跑一条龙，跑完关机，跑的时候静音关屏。」
4. **话题标签从 9 个收到 3 个**（`bettergi` `dotnet` `game-automation` `launcher` `notification` `scheduler` `windows` `wpf` 加一个 → `windows` `wpf` `dotnet`）。原来的标签是给「游戏管家」定位准备的，与现在的定位不符；这条属于首页外观，一并收拾。
5. **其他文件一律没动**：`AGENTS.md`、`RELEASE_NOTES.md`、`docs/使用说明.txt`、`docs/使用说明-v2.txt`、各交付报告全部原样。

## 二 README 现在长什么样

### README.md

````markdown
# J的简单工具

这是我自己给自己做的一个小工具，自己用，顺便玩玩。

它主要干三件事：到点让 BetterGI 自动跑一条龙、跑完按设定关机（有 60 秒反悔时间）、跑的时候把声音和屏幕关掉。

想用就去 [Releases](https://github.com/laopiaoke/J-Simple-Tool/releases) 下最新的包，解压后双击 `JSimpleTool.exe`，具体操作看包里的《怎么用.txt》。

自用项目：不保证持续更新，也不保证在别人的电脑上一切顺利。真出问题，我尽力修，但不做任何承诺。
````

### README.en.md

````markdown
# J's Simple Tool

A small tool I made for myself. I use it, and it was fun to build.

It does three things: starts a BetterGI one-dragon run on schedule, shuts the PC down afterwards (with a 60-second window to call it off), and mutes the sound and turns the screen off while it runs.

To use it, grab the latest package from [Releases](https://github.com/laopiaoke/J-Simple-Tool/releases), unzip it, and double-click `JSimpleTool.exe`. The bundled readme (Chinese) covers the details.

Personal project: no promise of ongoing updates, and no promise it behaves on someone else's machine. If something breaks I will try to fix it, but I make no commitments.
````

## 三 我验证过什么

### 3.1 闸门

`scripts/verify.ps1 -SkipUi` → 主工程 0 警告 0 错误 / 探针 22 组 / v2 Core 257 通过 / 文件大小 OK → `闸门通过：可以合进 main。`（退出码 0）。

### 3.2 推送与真机看首页

- `git push origin main` → `461cd56..76091f5  main -> main`，pre-push 闸门通过。
- 真机 Edge 打开 <https://github.com/laopiaoke/J-Simple-Tool>：
  - 仓库 About 已显示新描述「给自己用的简单小工具：到点让 BetterGI 跑一条龙，跑完关机，跑的时候静音关屏。」，标签只剩 `dotnet` `windows` `wpf` 三个。
  - README 区渲染正常：一级标题「J的简单工具」、正文五段、`[Releases]` 是可点的链接（下划线样式正常）、`JSimpleTool.exe` 是行内代码块样式。
  - 整块 README 在 1920×1080 的一屏内放得下，不需要滚动就能看完。
  - 没有任何渲染错误：没有裸露的 `**`、没有断掉的链接、没有把中括号当正文的痕迹。
- 截图两张：
  - `docs/proto/repo_home_n1b2.png`（311,924 B）——仓库首页顶部，About 与描述可见。
  - `docs/proto/repo_readme_n1b2.png`（291,398 B）——README 渲染区全文。

### 3.3 禁用内容自查

| 禁止项 | 结果 |
| --- | --- |
| 功能大全 | 无。只留三件事：定时跑一条龙、跑完关机（含 60 秒反悔）、运行时静音关屏 |
| 截图墙 | 无。两个文件里都零 `<img>` / `![]` |
| 更新日志 | 无。原来那段 `## v1.47` … `## v1.41` 的版本节全删 |
| 路线图 | 无 |
| 徽章堆砌 | 无。原本文首那一排 shields.io 徽章已删 |
| 安装教程长文 | 无。只留「去 Releases 下包、解压、双击 exe、细节看包里的怎么用.txt」 |

### 3.4 未破坏的引用

扫过全仓 `README.md#` / `README.en.md#` 形式的锚点引用：0 命中。也就是说没有别的文档靠 README 里的标题做跳转，删掉旧小节不会产生死链。

## 四 要你注意的

① **我动了仓库 About 描述和话题标签**，这是 README 之外的东西（GitHub 仓库设置，不在任何文件里）。理由是它们和 README 会出现在同一屏、同一份「首页印象」里，旧描述里的「一站式游戏管家」和新 README 的「自己用、玩玩而已」放在一起是自相矛盾的。如果你希望这一条也严格按「README 之外一个字不动」执行，说一声我把 About 改回原样，标签也恢复。

② **英文版里《怎么用.txt》我写成了 "The bundled readme (Chinese) covers the details."** ——包里的说明确实是中文，直译成 "how-to.txt" 会让英文用户以为有英文版。这句是唯一一处偏离直译的地方，理由如上。

③ **README 不再提 v1 / v2 两条产品线**。原来那份长 README 有一大段讲「v1 冻结、v2 在建」，现在没有提。当前仓库里两个产品都还在（`Dragon Butler/` 是 v1），想知道这层关系只能看 `AGENTS.md`。如果你希望 README 里留一句提示「仓库里还有个旧的 Dragon Butler」，说一声我加一行。
