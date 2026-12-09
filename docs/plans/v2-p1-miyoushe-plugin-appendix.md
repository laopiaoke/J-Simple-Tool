# 附录：第三方米游社插件 —— 修缮清单、工作量、证据索引

> 配套主报告：[`v2-p1-miyoushe-plugin-intake.md`](v2-p1-miyoushe-plugin-intake.md)
> 本文件只回答三件事：**要改什么**（第一、二节）、**要花多久**（第三节）、**凭什么这么说**（第四节）。
> 所有路径以 `tools/_intake/MihoyoBBSTools/MihoyoBBSTools/` 为根（下称「包根」）。

---

## 一、修缮清单（8 项，按「必须改」到「建议改」排）

| # | 问题 | 位置 | 改法 | 不改的后果 | 工时 |
| --- | --- | --- | --- | --- | --- |
| 1 | 验证码默认打第三方公网 | `captcha.py:4` | 默认值改 `http://127.0.0.1:9645/pass_nine`；两个调用点显式传参 | 触发验证码时把 gt/challenge 送给 `121.4.78.52` | 0.5 h |
| 2 | 日志 DEBUG 写出明文凭证 | `config/logging.ini` | 根与 fileHandler 都降到 `INFO`；`loghelper.py` 补 `httpcore` → `CRITICAL` | `cookie_token_v2` 明文落盘 | 0.5 h |
| 3 | 日志已含 6 条真实凭证 | `logging.log`（651 KB） | 删除或截断；加 `RotatingFileHandler(maxBytes=2MB, backupCount=1)` | 打包/截图/发教程即泄露 | 0.5 h |
| 4 | 缺两个真实依赖 | 包根 venv | 装 `pytz`、`crontab`（或把 `push.py` 的 pytz 用法换成标准库 `zoneinfo`） | 推送时抛 `ModuleNotFoundError` | 1.5 h |
| 5 | venv 311 MB 且含无关重包 | `venv/Lib/site-packages` | 重建干净 venv（只装 4 个依赖）；或保留但接受体积 | 安装包体积、审计噪音 | 2 h |
| 6 | `CAPTCHA_ENDPOINT` 是死配置 | `config/config.yaml:8` | 要么让 `captcha.py` 读它，要么从 yaml 与 README 里删掉 | 用户以为配了本地打码，实际没生效 | 0.5 h |
| 7 | 许可证归属链不清 | `LICENSE` / `README.md:3` | 接入时在 `docs/` 写清「MIT / Womsxd 2021-2022 / 经 bcmdy 增强版」 | 合规上说不清 | 0.5 h |
| 8 | 缺 `pytz` 时静默 | `push.py` | 把 import 提到模块顶层，缺了就早失败 | 跑完签到才发现推不出去 | 0.5 h |

**前 3 项合称「安全三连」，共 1.5 h。选 A 路线时先做这三项，再谈接入。**

### 1.1 第 1 项补丁全文

```python
# captcha.py 第 4 行，改前
def captcha(gt, challenge, endpoint: str = "http://121.4.78.52:9645/pass_nine"):

# 改后
def captcha(gt, challenge, endpoint: str = "http://127.0.0.1:9645/pass_nine"):
```

再给两处调用点显式传参，避免将来默认值又被改回去：

```python
# gamecheckin.py:110
validate = captcha.game_captcha(data["data"]["gt"], data["data"]["challenge"],
                                endpoint=_captcha_endpoint())

# mihoyobbs.py:87
validate = captcha.bbs_captcha(data["data"]["gt"], data["data"]["challenge"],
                               endpoint=_captcha_endpoint())
```

`_captcha_endpoint()` 从环境变量读，读不到才回落到本地默认值：

```python
import os

def _captcha_endpoint() -> str:
    return os.environ.get("AutoMihoyoBBS_captcha_endpoint",
                          "http://127.0.0.1:9645/pass_nine")
```

### 1.2 第 2 项补丁全文

```ini
# config/logging.ini 改后
[logger_root]
level=INFO
handlers=consoleHandler,fileHandler

[handler_fileHandler]
class=handlers.RotatingFileHandler
level=INFO
formatter=formatter
args=('logging.log', 'a', 2097152, 1, 'utf-8')
```

```python
# loghelper.py 第 15-17 行附近，补一条
logging.getLogger("httpx").setLevel(logging.CRITICAL)
logging.getLogger("httpcore").setLevel(logging.CRITICAL)   # ← 新增，凭证就漏在这一层
```

### 1.3 第 3 项：清理已有凭证

```
包根\logging.log  651,410 B / 1,270 行
含 Set-Cookie 73 行、cookie_token_v2= 6 次、ltoken 13 次
```

处理后必须复核为 0：

```powershell
$p = "tools\_intake\MihoyoBBSTools\MihoyoBBSTools\logging.log"
Remove-Item $p -Force -ErrorAction SilentlyContinue
Test-Path $p                                    # 期望 False
```

同时把 `config/config.yaml` 里残留的 9 位 stuid 一并清空（当前 cookie/stoken/mid 已是空，stuid 非空）。

---

## 二、安全三连（1.5 h，选 A 时先做）

按顺序执行，每步都有复核命令。

**① 断开第三方打码（0.5 h）**

```powershell
cd tools\_intake\MihoyoBBSTools\MihoyoBBSTools
Select-String -Path captcha.py -Pattern "121\.4\.78\.52"        # 改前：1 处命中（第 4 行）
# …改…
Select-String -Path *.py -Pattern "121\.4\.78\.52"              # 改后：0 处
Select-String -Path config\config.yaml -Pattern "121\.4\.78\.52" # 改后：0 处
```

**② 日志降级（0.5 h）**

```powershell
venv\python.exe -c "import logging, loghelper, httpx; print(logging.getLogger().level) "  # 改后应为 20（INFO）
```

**③ 清凭证（0.5 h）**

```powershell
Test-Path logging.log                                            # 期望 False
Select-String -Path logging.log -Pattern "cookie_token_v2" -ErrorAction SilentlyContinue  # 期望无输出
```

---

## 三、工作量分解（选 A 路线，合计 19.5 h）

| 阶段 | 内容 | 工时 | 产出 |
| --- | --- | --- | --- |
| S0 | 安全三连（第 1–3 项） | 1.5 h | 包可安全交付 |
| S1 | 补依赖 + 死配置清理（第 4、6、8 项） | 2.5 h | `main()` 能在目标机跑通 |
| S2 | venv 处置（第 5 项） | 2 h | 干净 venv 或明确保留 311 MB |
| S3 | 写 `MiyousheRunner` 接入层 | 6 h | 起进程 / 解析 / 退出码 / 超时 / kill 树 |
| S4 | 界面接线 + 留痕 | 4.5 h | `CardMiyoushe_Click` 换实现、结果进消息中心 |
| S5 | 真机验证 + 截图 | 3 h | 真跑一趟签到 + 红绿对照 |
| **合计** | | **19.5 h** | |

### 3.1 S3 接入层设计（复用现成设施，不新造轮子）

`src/DragonButler.Core/M1/ProcessRun.cs` 已经给了全部需要的原语：

| 需求 | 现成方法 |
| --- | --- |
| 起进程 | `Start(fileName, arguments, workingDirectory, now, note)` |
| 退出码 | `ExitCode` 属性 |
| 退出通知 | `Exited` 事件 |
| 收输出 | `FeedProgress(reading, note, now)` |
| 强杀（含子进程） | `Kill(entireProcessTree: true)` |
| 超时轮询 | `Tick(now)` |

`MiyousheRunner` 只需包一层：

```
起  : python.exe <包根>\.abgi_mihoyo_account_runner.py <包根> <临时 yaml>
读  : 逐行读 stdout，以 "__ABGI_MYS_RESULT__" 前缀截取 JSON
判  : 退出码 + JSON 的 status 字段（0/1/2/3）
收  : 超时（默认 600 s）即 Kill(entireProcessTree: true)
清  : 临时 yaml 用后立即删除（它含明文 cookie）
```

**临时 yaml 的处理是这条路线的最大风险点**：Python 只吃明文 yaml，所以 DPAPI 容器里的 cookie 必须解密一次再落到临时文件。缓解手段：

1. 路径放 `%LocalAppData%\DragonButler\v2\tmp\`，文件名带随机后缀；
2. 进程退出后 `try/finally` 立即删除，不等 GC；
3. 写入后立刻 `File.SetAttributes(..., Hidden)`；
4. 全程不写进任何日志。

这四条都做到，也只是「短暂明文」，**达不到 B1 那条路线的「全程不出内存」**。这也是主报告推荐 C 的原因之一。

### 3.2 S4 界面接线的落点

| 文件 | 现状 | 改动 |
| --- | --- | --- |
| `src/DragonButler.App/MainWindow.xaml:143` | 副标题「功能开发中，先占个位置」 | 改成实际状态文案 |
| `src/DragonButler.App/MainWindow.xaml.cs:120` | `CardMiyoushe_Click` → `NoticeBody(...)` | 换成真窗口 |
| `src/DragonButler.App/MainWindow.xaml.cs:122-128` | 「这个功能还在准备中…不会连你的账号」 | 删除或改写 |

按 AGENTS.md「所见即所得合规」，这三处改完必须同步一份「用户看到的 ↔ 代码实际做的 ↔ 一致？」对应表。

---

## 四、证据索引

每条结论对应的可复核命令。全部在本机实测过。

| 结论 | 证据 |
| --- | --- |
| zip 20883 条目、越界 0 | `ZipFile.OpenRead` 遍历 + `FullName.Contains("..")` 计数 |
| 解压 18794 文件 / 312 MB | `Get-ChildItem -Recurse -File \| Measure-Object Length -Sum` |
| 源码 25 个 `.py` / 3462 行 | 逐文件 `ReadAllLines().Count` 求和 |
| Python 3.10.12（Anaconda） | `venv\python.exe -c "import sys;print(sys.version)"` |
| 4 个依赖，缺 2 个 | `importlib.util.find_spec("crontab"/"pytz"/"win11toast"/"wxpusher")` 全 None |
| 88 个顶层包、无关重包 0 引用 | `os.listdir(site-packages)` + AST 解析 25 文件全部 `Import`/`ImportFrom` |
| `import main` 可过 | `venv\python.exe -c "import main"` 无输出 |
| 验证码打第三方 | `captcha.py:4`、`config/config.yaml:8`、`gamecheckin.py:110`、`mihoyobbs.py:87` |
| `CAPTCHA_ENDPOINT` 0 处读取 | 全库 `getenv\|environ` 正则，逐条列出 16 处命中均与此键无关 |
| 日志含明文凭证 | `logging.log` 正则：`Set-Cookie` 73 / `cookie_token_v2=v2_` 6 / `ltoken` 13 |
| 日志 DEBUG 根因 | `config/logging.ini` 两处 `level=DEBUG`；`loghelper.py:15-17` 只压 httpx |
| 凭证全明文 | `config.py:130` / `config.py:158` / `login.py` 的 `save_config()` 调用点 |
| 无隐蔽行为 | `os.system`=2（`docker.py:36,38`）、其余 14 个关键词全 0 |
| 无 `.pth` 后门 | 2 条 `.pth` 均为 setuptools / pywin32 官方文件；`sitecustomize.py` 0 处 |
| 许可证 MIT | `LICENSE` 1089 B，`'MIT License'` True、`'GNU AFFERO\|Affero'` False |
| 运行时只连米哈游 | 日志 `https://host` 正则，8 个主机 7 个 miyoushe/mihoyo |
| 仓库已有 2164 行 C# | `docs/plugin-samples/miyoushe/` 8 文件行数逐个数 |
| 两处 salt 同源 | `MiyousheBbs.cs:141-142` vs `setting.py:26-45` |
| 外挂进程设施已备 | `src/DragonButler.Core/M1/ProcessRun.cs` 的 `Start`/`Exited`/`Kill` |

### 4.1 三个「当场可重跑」的命令

**① 重算源码行数**

```powershell
$root = "tools\_intake\MihoyoBBSTools\MihoyoBBSTools"
Get-ChildItem $root -Filter *.py -File | Where-Object { $_.FullName -notmatch '\\venv\\' } |
  ForEach-Object { "{0,-34} {1,5}" -f $_.Name, (Get-Content $_.FullName).Count } |
  Sort-Object
```

**② 复核「凭证是否还在日志里」**

```powershell
$log = Join-Path $root "logging.log"
if (Test-Path $log) {
  $t = [System.IO.File]::ReadAllText($log)
  "cookie_token_v2 = " + ([regex]::Matches($t, "cookie_token_v2=v2_")).Count
  "Set-Cookie     = " + ([regex]::Matches($t, "Set-Cookie")).Count
} else { "logging.log 不存在" }
```

**③ 复核「验证码还打不打第三方」**

```powershell
Get-ChildItem $root -Filter *.py -File | Where-Object { $_.FullName -notmatch '\\venv\\' } |
  Select-String -Pattern "121\.4\.78\.52" | ForEach-Object { "$($_.Filename):$($_.LineNumber)  $($_.Line.Trim())" }
```

期望：第三条命令在安全三连之后**无输出**。

---

## 五、若不选 A，这三节怎么处理

- 选 **B1**（C# 重写四块能力）：第一、二节整节作废，包只当参考；第三节的 S3/S4 换成「搬 `docs/plugin-samples/miyoushe/` + 补 `gamecheckin` 移植」，约 12 h。
- 选 **B3**（只修包安全）：只做第一、二节，1.5 h 收工。
- 选 **C**（不用）：第一节第 7 项（许可证归属）仍要写进 `docs/plans/第三批候选.md`，其余作废。
