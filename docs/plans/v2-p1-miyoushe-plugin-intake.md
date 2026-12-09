# 第三方米游社插件勘察报告（v2 任务书 #P1 · 第一段）

> **状态：第一段完成，等拍板。** 第二段（接入实施）一行代码未动。
> 勘察对象：`C:\Downloads\MihoyoBBSTools.zip`（111,727,188 B，mtime 2026-12-09 12:36:26，原包未动）；解压到 `tools/_intake/MihoyoBBSTools/`（`/tools/` 在 `.gitignore:31` 内，不进版本库）；勘察日期 2026-12-09。
> 配套文件：[`v2-p1-miyoushe-plugin-appendix.md`](v2-p1-miyoushe-plugin-appendix.md)（修缮清单、工作量、证据索引）

---

## 零、先给结论

| 问题 | 结论 |
| --- | --- |
| 能不能直接用 | 能用，但**不能按原样接**。它是个独立的 Python 程序，不是插件 |
| 许可证 | **MIT**（Copyright 2021-2022 Womsxd）。不是 AGPL——先前口头说过 AGPL，那是错的，以此处为准 |
| 最严重的问题 | ① 触发验证码时默认把 gt/challenge 发给**第三方公网服务器** `121.4.78.52:9645`；② 包里残留真实账号的登录凭证（`logging.log` 内 6 条 `cookie_token_v2` 明文响应头 + stuid） |
| 与 B1 的关系 | 功能重合度 **约 60%**（社区签到 + 游戏签到重合；扫码登录、凭据加密、界面、留痕全不重合，而 B1 在本仓库已有 2164 行现成 C#） |
| 建议接入方式 | **当外挂进程调，代码不合入**（理由见第四节） |
| 建议路线 | **C 变体：不用这份 Python 包，回去做 B1；把它当行为对照表**（理由见第五节） |

下面每一条都带证据：文件路径 + 行号 / 命令实测数字。

---

## 一、盘点

### 1.1 规模

zip 条目 **20,883**（`ZipFile.OpenRead` 遍历，**越界路径 0 条**）；解压后 **18,794 文件 / 312 MB**，其中 `venv/` 18,689 文件 / **311 MB** 占 99.7%；源码 `.py`（排除 venv）**25 个 / 3,462 行**；源码区二进制 **0 个**，只有 `__pycache__/*.pyc` 49 个，Python 3.10/3.12/3.13 三套并存（最大 `push.cpython-312.pyc` 27,731 B）——三套 `.pyc` 说明这份包被 3 个不同 Python 版本跑过。

### 1.2 语言与运行时

**Python 3.10.12**（Anaconda 打包），不是 C#/.NET，与本项目**完全异构**：

```
tools/_intake/MihoyoBBSTools/MihoyoBBSTools/venv/python.exe -c "import sys;print(sys.version)"
→ 3.10.12 | packaged by Anaconda, Inc. | (main, Jul  5 2023, 19:01:18) [MSC v.1916 64 bit (AMD64)]
```

`venv/` 是**便携环境**：自带 `python.exe`(92,160 B)、`python310.dll`(4,749,312 B)、`vcruntime140.dll`、`conda-meta` 22 个包记录——不装 Python 也能跑，代价是 311 MB。**本机系统 Python 是 `C:\Users\Administrator\AppData\Local\Microsoft\WindowsApps\python.exe`（商店存根），不能指望它。**

### 1.3 依赖

`requirements.txt` 只有四行：`httpx>=0.26.0` / `crontab~=1.0.1` / `PyYAML~=6.0` / `pytz~=2024.1`。实测 httpx 0.28.1 / PyYAML 6.0.2 / requests 2.32.3；`request.py:13-25` 在 httpx 不可用时回退 `requests`。

**⚠ `venv` 里有大量无关重包，源码一个都没 import**：顶层 88 个包，含 `langchain-0.3.0` 全家桶、`openai-1.65.1`、`qdrant_client-1.13.2`、`redis-5.2.1`、`PyMySQL-1.1.1`、`SQLAlchemy-2.0.38`、`fastapi-0.108.0`、`numpy-1.26.4`、`tiktoken-0.9.0`、`pywin32-308`；AST 解析 25 个源码文件的全部 import，对这些包**命中 0 处**。venv 是从某个 RAG/向量库项目整个拷来的，不是干净构建——这也解释了 311 MB。

**四个真实依赖里 venv 缺两个**：`crontab`、`pytz` 均 MISSING。`crontab` 只在 `docker.py` 用（容器方案，不走）；`pytz` 在 `push.py` 的函数内用——`import main` 实测能过，**真正触发推送时才炸**。`win11toast` / `wxpusher` 也 MISSING，但被 `try/except` 包着（`push.py:434-447`），缺了只打一行错误。实测 `venv\python.exe -c "import main"` 无输出（成功）。

### 1.4 入口与调用方式

| 入口 | 形态 | 说明 |
| --- | --- | --- |
| `main.py:117 def main() -> Tuple[int, str]` | **库函数** | 返回 `(状态码, 人话结果)`，最好的接法 |
| `main.py:154 def task_run() -> None` | 命令行 | `main()` 包一层 + `push.push()`，`__main__` 走这个 |
| `.abgi_mihoyo_account_runner.py` | 专用适配器（92 行） | 见下 |
| `server.py` | 常驻进程 | `time_interval` 默认 720 分钟，stdin 读 `stop/reload/test/single/multi/mod/time/show/add/set` |
| `index.py` / `ql_main.py` / `dacapo_main.py` | 云函数 / 青龙 / DaCapo | 三种别的宿主适配，各 24 / 58 / 518 行 |
| `docker.py` | 容器入口 | **唯一两处** `os.system`（见 2.1） |

状态码（`main.py:22-27`）：`SUCCESS=0` / `FAILURE=1` / `PARTIAL_FAILURE=2` / `CAPTCHA_TRIGGERED=3`。

**`.abgi_mihoyo_account_runner.py` 是唯一为「外部宿主」写的东西**：`RESULT_PREFIX = "__ABGI_MYS_RESULT__"`（第 7 行），用法 `runner.py <包目录> <account config>`；`sys.path.insert(0, tool_dir)`（第 76 行）→ 改 `config.config_Path` 指向宿主给的 yaml（第 81 行）→ 覆盖 `login.get_stoken_cookie` 的补丁（第 28-57 行，v2 stoken 要拼 `mid`）→ 调 `mihoyo_main.main()` → 结果按 `emit_result()`（第 60-65 行）以 `__ABGI_MYS_RESULT__{json}` 打到 stdout。

**但 `ABGI` 在本仓库全库命中 0 处**（扫 `.cs/.xaml/.md/.ps1/.json`，排除 `obj/bin/tools/发布`）。这个 runner 写给的是**另一个宿主**（看名字是 Auto-BetterGI 一类）。回传协议可以照抄，代码不能当契约。

### 1.5 凭证处理（本节最关键）

**结论：全程明文，无加密、无 DPAPI、无 keyring、无内存擦除。** 磁盘是 `config/config.yaml` 明文 YAML（`account.cookie` / `.stoken` / `.mid` / `.stuid`）；`config.py:158 with open(p_path, "w+")` + `yaml.dump(sort_keys=False)` 每次 `save_config()` 重写整份明文，`config.py:130` 读时无校验、无完整性保护；路径可被 `config.py:63-68` 的 `AutoMihoyoBBS_config_path` / `_config_prefix` 改到任意目录；`login.py get_cookie_token_by_stoken()` 打 `api-takumi.mihoyo.com/auth/api/getCookieAccountInfoBySToken` 换新 cookie_token 后**立刻 `save_config()` 落盘**；`clear_cookie()` / `clear_stoken()` 把字段写成字面量 `"CookieError"` / `"StokenError"` 存回去；进程内无 `Array.Clear`、无 `SecureString`；日志见 2.2。

**包里当前实际状态**（只报空/非空，不抄值）：cookie 空 / stuid 非空（9 位）/ stoken 空 / mid 空 / `CAPTCHA_ENDPOINT` 非空（33 字符）。`stuid` 是**真实账号 ID**，出现在 `config.yaml:8` 与 `logging.log` 里 2 次。cookie / stoken 已清空——**但日志没清**。

---

## 二、安全审查

### 2.1 可疑行为全表扫描

扫全部 25 个源码 `.py`（排除 `venv`）：`os.system` **2**（`docker.py:36 os.system("python3 ./main_multi.py autorun")`、`docker.py:38 os.system("python3 ./main.py")`）；`subprocess` / `os.popen` / `eval(` / `exec(` / `__import__` / `base64.b64decode` / `pickle.load` / `socket.` / `ctypes` / `winreg` / `shutil.rmtree` / `startfile` / `reg add` / `APPDATA` / `LocalAppData` **全部 0**。`docker.py` 那两行是容器入口的正常写法（Dockerfile 的 CMD），PC 上不会被调用，写死的是 `./main.py` 相对路径——**不算隐蔽行为**。

文件 IO 全表：`config.py:130`（读 yaml）、`config.py:158`（写 yaml）、`dacapo_main.py:24/50/408/422`（自己的 logging.ini、宿主配置、临时文件）、`push.py:194`（邮件模板）——**无一处写到自身目录之外**。`config.py` 的路径可被环境变量改，但那是给容器/CI 用的，不是隐蔽外传。

**AST 解析**：25 个文件全部通过 `ast.parse`，语法错误 0 处。**`.pth` 自动执行检查**只命中 `distutils-precedence.pth` 与 `pywin32.pth`，均为 setuptools / pywin32 官方自带；`sitecustomize.py` / `usercustomize.py` 0 处。

### 2.2 凭证泄露（实测）

`logging.log`：**651,410 B / 1,270 行**，末条时间戳 `2026-12-09T09:56:38`（今天上午）。命中：`Set-Cookie` **73** 行、`cookie_token_v2=v2_` **6** 次、`ltoken` **13** 次、账号 stuid **2** 次。日志里有**完整的、可以直接拿去用的** `cookie_token_v2` 值（本报告不抄全文）。

根因在 `config/logging.ini`：`[logger_root] level=DEBUG` + `[handler_fileHandler] level=DEBUG`，而 `loghelper.py:15-17` 只把 `httpx` 压到 `CRITICAL`，**没管底层的 `httpcore`**——它在 DEBUG 级会把完整请求头与响应头写出去，`Set-Cookie` 就在里面。

这不是「作者故意偷数据」，是**配置写漏了**。但后果和偷数据一样：**一份能登录你账号的凭证明文躺在磁盘上，任何时候截图/打包/发教程都会一起漏掉。**

### 2.3 ⚠ 最严重：验证码默认打向第三方公网服务器

| 位置 | 内容 |
| --- | --- |
| `captcha.py:4` | `def captcha(gt, challenge, endpoint: str = "http://121.4.78.52:9645/pass_nine"):` |
| `config/config.yaml:8` | `CAPTCHA_ENDPOINT: http://121.4.78.52:9645/pass_nine` |
| `README.md:50` / `captcha.py:10` | 都写 `127.0.0.1:9645`（**与第 4 行不一致**） |

**调用点没传 endpoint，所以一定用代码默认值**：`gamecheckin.py:110 validate = captcha.game_captcha(data["data"]["gt"], data["data"]["challenge"])`、`mihoyobbs.py:87 validate = captcha.bbs_captcha(...)`；两个包装函数（`captcha.py:30` / `:37`）都是 `return captcha(gt, challenge)`。

**而 `CAPTCHA_ENDPOINT` 从来没人读过**：全库 `getenv`/`environ` 只有 7 组命中（`config.py:63-65`、`dacapo_main.py:449-450,497`、`docker.py:20`、`main.py:30,42-44`、`main_multi.py:61-63`、`push.py:44-47`、`ql_main.py:12,55`），**`CAPTCHA_ENDPOINT` 命中 0 处**。

**意味着什么**：只有**触发极验验证码**时才走这条路（`mihoyobbs.py:82` 与 `gamecheckin.py:110`）。一旦走，就把米哈游发给你的 `gt` + `challenge` 发给一台**既不属于米哈游、也不属于本项目**的机器，由它算出 `validate` 发回来。`gt`/`challenge` 不是账号凭证，但它把「你正在登录这个账号」告诉了第三方，且**你最终用的验证码答案来自第三方**。README 写的是「自行部署 `kafuneri/captcha-tools` docker」，作者原意是本地部署——默认值指向公网 IP 是打包者改的或抄来的。缓解成本极低：改 `captcha.py:4` 的默认值，或给两个调用点显式传 endpoint。

### 2.4 许可证

`LICENSE` 1,089 B → **MIT License / Copyright (c) 2021-2022 Womsxd**（`'MIT License'` True、`'GNU AFFERO|Affero'` False）。**是 MIT，不是 AGPL**——先前的口头说法作废。MIT 允许商用、合进闭源、修改，只要保留版权声明与许可全文。

⚠ 但**上游归属有疑点**：`LICENSE` 的版权人是 Womsxd，而 `README.md:3` 自称「基于 Womsxd/MihoyoBBSTools 的增强版」、`git clone --mirror https://github.com/bcmdy/MihoyoBBSTools.git`。bcmdy 加的增强部分（`.abgi_*_runner.py`、`logging.ini` 的 DEBUG、`121.4.78.52` 默认值、Docker/青龙/DaCapo 适配）在这份包里没有独立版权与许可声明。照 MIT 继承站得住，但引用来源要如实写：**MIT / Womsxd 2021-2022 / 经由 bcmdy 的增强版**。

### 2.5 输出到哪些第三方

`push.py`（525 行）实现 19 个推送渠道（telegram / ftqq / pushplus / pushme / cqhttp / smtp / wecom / wecomrobot / pushdeer / dingrobot / feishubot / bark / gotify / ifttt / webhook / qmsg / discord / wxpusher / WinToast），全是**作者把消息推给你**，不是往任意地址发数据。地址与 token 全从 `config/push.ini` 读，当前全是占位符（`push_token=XXXXXX`、`access_token=XXX`），推不出去。**推送层本身干净，但对我们没用**——v2 的 M3 推送通道不该被这 525 行带偏。

### 2.6 运行时实测行为（日志反推）

主机按次数排：`upload-bbs.miyoushe.com` 346 / `bbs-static.miyoushe.com` 321 / `upload-bbs.mihoyo.com` 46 / `prod-vod-sign.miyoushe.com` 20 / `webstatic.mihoyo.com` 13 / `act.mihoyo.com` 11 / `m.miyoushe.com` 3 / `dnspod.qcloud.com` 1（后者是系统 DNS 解析）。**实测没出现 `121.4.78.52`**——那一趟没触发验证码，只证明「那次没走」，不证明「不会走」。

---

## 三、与本项目的关系

### 3.1 功能重合度

**✅ 重合（约 60%）**：社区签到（`mihoyobbs.py` 297 行 ↔ `MiyousheBbs.cs` 382 行）、`DS` 签名（`setting.py:26-45` 六条 salt ↔ `MiyousheBbs.cs:141-142` 两条，**同源**）、cookie_token 续期（`login.py` ↔ `MiyousheBbs.RefreshCookieTokenAsync`）。

**包更全、我们没有的**：看帖 / 点赞 / 取消赞 / 分享（`mihoyobbs.py:197-253`）、游戏签到国服 6 游戏（`gamecheckin.py` 248 行，`MiyousheService` 只签社区）、国际服 / 云游戏 / 网页活动 / 七圣召唤（`hoyo_checkin` / `cloudgames` / `os_cloudgames` / `web_activity` / `competition`）。

**仓库完胜的**：扫码登录（包**没有**，只吃现成 cookie；仓库有 `MiyousheQr.cs` + `MiyousheLoginWindow` + 自写二维码编码器）、凭据加密（包是明文 yaml；仓库有 B1 的 DPAPI + `JSTSEAL1`）、界面（包是命令行）、留痕（包只有 `(int, str)`，仓库有三句话 + 消息中心 + 规则引擎可读）。**验证码两边都不好**：包打第三方，B1 未设计。

**粗算：功能面约 60% 重合，且重合的那 60% 本仓库已有更干净的实现（2164 行 C#，见 3.3）。**

### 3.2 与 `plugin-spec.md` 的差距（仅对照，不作为否决依据）

规范要的是**独立编译的 C# `.dll` 实现 `IPlugin`**（`plugin-spec.md:47-53` 的 `metadata.json` 八字段、`:36` 的 `插件\{id}\` 单层目录、`:143` 的 collectible `AssemblyLoadContext`、`:92` 的 `Initialize`/`Tick` 各 10 秒超时、`IPluginHost` 六个方法）。这份 Python 包**一项都不满足**：无 `metadata.json`、无固定目录结构、一次 `main()` 跑几分钟远超 10 秒契约。**Python 程序永远没法以 `plugin-spec.md` 的形态被加载。要接只能走「外挂进程」，那已是另一套机制，不在现有规范覆盖范围内。**（v2 也还没有加载器，两边都落不了地。）

### 3.3 仓库里已有的资产（重要，之前没被摆到台面上）

`docs/plugin-samples/miyoushe/` 有 **8 个文件 / 2,164 行 C#**，是 v1 打磨过、后来整块搬出主程序留档的完整实现：`QrCode.cs` 437（自写二维码编码器，已与 python `qrcode` 逐格对齐 6 个用例）/ `MiyousheLoginWindow.xaml.cs` 419 / `MiyousheBbs.cs` 382（签到接口、`DS` 签名、`RefreshCookieTokenAsync`、`FromCookieString`）/ `EdgeCdp.cs` 287（DevTools `Network.getAllCookies`）/ `MiyousheQr.cs` 234 / `MiyousheLoginWindow.xaml` 227 / `MiyousheService.cs` 115 / `QrBitmap.cs` 63。

`docs/plans/v2-b1-miyoushe-signin.md:177` 写着「这 8 个文件是 v1 打磨过的完整实现，**直接搬**」，唯一要改的是凭据来源换 `CredentialVault.Load()`。**这批代码与这份 Python 包是同一个血缘**（`MiyousheBbs.cs:136` 注释：「官方客户端里的 salt，公开在 MihoyoBBSTools/setting.py 里」，两条 salt 与 `setting.py` 一模一样）。**我们早就用 C# 抄过这份 Python 包的核心，而且更干净、还补了扫码登录。**

### 3.4 首页「米游社」卡现状

`MainWindow.xaml:132` 是 `<Button x:Name="CardMiyoushe" AutomationId="Launcher_Card_Miyoushe">`，`:138-139` 标题「米游社」，`:143` 副标题「**功能开发中，先占个位置**」；`MainWindow.xaml.cs:120` 的 `CardMiyoushe_Click` 开到 FeatureWindow，正文由 `NoticeBody()` 生成（`:122-128`）。全库 `Miyoushe|米游社` 命中 **206 处**，其中 `src/` 下 12 处。

---

## 四、接入方式分析

| 维度 | A：外挂进程（`python.exe runner.py`） | B：代码合入（C# 重写） |
| --- | --- | --- |
| 运行时 / 体积 | 311 MB 携带式 Python，或要求用户装 Python | 零（.NET 8 已在） |
| 崩溃隔离 | **强**（子进程死主程序无感） | 弱（同进程） |
| 我们的基础设施 | `src/DragonButler.Core/M1/ProcessRun.cs` 已具备 `Start` / `ExitCode` / `Exited` / `Kill(entireProcessTree:true)` / 进度喂入 | 需自己写重试与超时 |
| 凭据 | 必须落一份**明文 yaml** 给 Python 读（`config.config_Path`） | DPAPI 容器，全程不出内存 |
| 验证码 | **默认就会打第三方**（`captcha.py:4`） | 自己决定 |
| 代码量 / 维护 | 接入层约 300 行；跟 bcmdy 的 fork 更新 | 搬 2164 行 + 改凭据层，约 400 行新增；自己改 |
| 与 `plugin-spec.md` | 不在规范内 | 也不在（规范要 dll） |

**若真要接，选 A。** 理由只有一条硬的：它崩了不会拖垮主程序，而它的崩法现在就能预判——缺 `pytz`、缺 `crontab`、`CAPTCHA_ENDPOINT` 读不到、311 MB 环境、3 套 `.pyc`。这些坑都会在运行时冒出来，合进主进程就是把别人的地雷埋在自己脚下。`ProcessRun` 能把「起不来 / 起晚了 / 退出码是多少」全接住，接一层 `MiyousheRunner` 约 300 行。**但我不建议真的接它，见下一节。**

---

## 五、建议：C 变体

三个选项我都能做，但建议把选项 C 细化成**第四个动作**：

> **不用这份 Python 包当运行体；把它当「行为对照表」，回去把 B1 做完。**

**三条理由，按分量排：**

1. **重合的那 60%，我们两年前就用 C# 写过了，而且更干净。** `docs/plugin-samples/miyoushe/` 2164 行，同一个 `MiyousheBbs.cs` 用的是同一批 salt。接 Python 包等于把已解决的问题用更差的方式重解一遍，还多背 311 MB 和一个 Python 运行时。
2. **它只有「游戏签到 + 国际服 + 云游戏 + 网页活动」四块是我们没有的**，价值远低于维护成本——我们的核心是「一条龙跑完就喊我」，不是「把米游社所有羊毛薅一遍」。真要补，照它的 `gamecheckin.py`（248 行）用 C# 写一遍，比接整个 Python 栈便宜。
3. **它的两个严重问题都在「必须改」的位置上**（第三方打码、日志明文凭证），而在 Python 侧改完之后，**下次上游更新就会覆盖回去**——它是 bcmdy 的 fork，不是我们能推动的上游。

**保留的价值**：`gamecheckin.py:96-120` 的签到重试与 429 退避（`time.sleep(10)` + `retries=3`），可照抄算法；`setting.py` 的六条 salt + 分区表 `mihoyobbs_List`（1..9），比我们现在的两条全；`__ABGI_MYS_RESULT__{json}` 回传协议，将来真做外挂进程可直接借；`push.py` 的 19 个渠道清单可当 M3 需求清单看，但别照抄代码（525 行里大半是对老渠道的兼容补丁）。

---

## 六、拍板

请选一项，我按选出的一项开工（第二段）：

**A. 按建议接入** —— 外挂进程（`python.exe` + `__ABGI_MYS_RESULT__`），先做附录第二节的安全三连，再按附录第三节 19.5 h 排。

**B. 换一种接入方式** —— 说明要哪一种：**B1** 代码合进来（`gamecheckin.py` 等四块用 C# 重写合进 `MiyousheService`）/ **B2** 只做外挂进程骨架、游戏签到留空 / **B3** 只修这份包的安全问题（第 1–3 条），不接。

**C. 不用这个插件** —— 回去做 B1（`docs/plans/v2-b1-miyoushe-signin.md`），把这四块能力当「后续可加」记进 `docs/plans/第三批候选.md`。

**我的推荐：C。** 若一定要「让米游社卡这一轮就能点开有东西」，退一步选 **B3 + C 并行**：这一轮只修包的安全问题（1.5 h），同时把 B1 的连通性探针跑起来。

---

## 七、勘察期间发现的主程序问题（单独报，不动）

| # | 现象 | 位置 | 判断 |
| --- | --- | --- | --- |
| 1 | 卡副标题「功能开发中，先占个位置」，点开却说「不会连你的账号」 | `MainWindow.xaml:143` + `.xaml.cs:122-128` | 两句不矛盾，但副标题没告诉用户「点了会有窗口」 |
| 2 | `docs/plugin-samples/miyoushe/` 8 个文件没有 `README.md`，来源只能反查 `docs/路线图.md:2898` | `docs/plugin-samples/` | 按 AGENTS.md「不留孤立文件」应补索引 |
| 3 | `AGENTS.md:144` 把该目录描述为「外部扩展参考样例」，实际只有米游社一个，且是**自己的**代码 | `AGENTS.md:144` | 描述与内容不符 |

这三条**不影响本任务**，已记下，等本轮收尾一起处理。
