# B1 米游社签到：方案（已批准 · A 路线，未动代码）

> **状态：已批准（路线 A：独立功能窗，暂住本体）。** 2026-12-08 拍板。
> 批准范围仅限「走哪条路」与凭据存放方案，代码尚未开始；实施顺序见文末「七、验收清单」。

> 任务名里的 B1 在仓库里查不到定义（全库 `.md` / `.txt` 里 `\bB1\b` 零命中），按「米游社签到」理解。
> 本文只回答三件事：**凭据怎么加密存、存在哪、怎么保证绝不出本机**，外加一个必须先拍的岔路口。

---

## 零、先跑一次连通性，再谈代码

v1.34 把米游社整段删掉的理由是原文：「米游社这段时间连着加强校验，扫码拿到的凭证经常当天就失效」。
那是两三个月前的结论，现在不能拿它当现状，也不能拿它当「不必试」的理由。

**动手前第一个动作**（不写产品代码，一个临时控制台工程）：用手头一份真 cookie 打一次
`POST https://bbs-api.mihoyo.com/apihub/app/api/signIn`，body `{"gids":[1,2,3,4,5,6,8]}`，看三件事：

1. 还回不回 `retcode: 0`；
2. `DS` 签名（salt `t0qEgfub6cvueAPgR5m9aQWWVciEer7v`，`r` 取 100001–200000）还认不认；
3. cookie 过期后 `getCookieAccountInfoBySToken` 还能不能换回新的 `cookie_token`。

三条里有一条不通，这个任务当场改成「先修凭证链」或者停手报告，而不是硬写一个跑不起来的界面。

---

## 一、凭据存在哪

| 项 | 位置 | 为什么是这里 |
| --- | --- | --- |
| 密文 | `%LocalAppData%\DragonButler\v2\miyoushe.secret` | 与 `shell.json`、`mute.log`、`shutdown.log` 同目录，沿用既有约定（`MuteGuard.BaseDir()` 就是这么拼的） |
| 明文 | **任何地方都不落盘** | 只在进程内存里活一次请求的时间，用完立即 `Array.Clear` |
| 非敏感状态 | `shell.json` 里新增 `MiyousheEnabled` / `MiyousheLastResult` / `MiyousheLastAt` | 结果与开关不是秘密，放设置里才能被预览、被导出、被规则引擎读 |

**关键决定：凭据不进 `shell.json`。** 理由是硬性的，不是洁癖：

- `shell.json` 是明文 JSON（`ShellSettingsStore.Save` 直接 `File.WriteAllText`），
  且 `PreviewData` 会把它的路径显示在样稿窗上、设置备份会整份拷走；
- 混进去就等于**每一次保存设置都在磁盘上留一份新的明文**，而且历史备份里全是；
- v1 的 `IncidentBundle.IsSensitiveKey` 那条经验就是为此存在的（键名带 `token` 的会被盖住），
  但那是「事后打码」，不如一开始就不写进去。

文件格式：单文件二进制，`MAGIC(8B) | VERSION(4B) | DPAPI blob`。MAGIC 用 `JSTSEAL1`，
读到 MAGIC 不对就**当没有凭据**（不抛异常、不试图兼容），用户重新登录一次即可。

---

## 二、怎么加密

**Windows DPAPI，user scope，通过 `crypt32.dll` P/Invoke 调 `CryptProtectData` / `CryptUnprotectData`。**

为什么不用 `System.Security.Cryptography.ProtectedData`：它在 `net8.0` 下**不是框架自带**，
实测编译期就报

```
error CS1069: 未能在命名空间"System.Security.Cryptography"中找到类型名"ProtectedData"。
此类型已转发到程序集"System.Security.Cryptography.ProtectedData"…
```

要加 NuGet 包，撞「零 NuGet」红线。而 `crypt32` 那一层是系统 DLL，P/Invoke 直接可用。

**已在本机实测通过**（临时探针，`net8.0`，未改仓库任何文件）：

```
cipher 284 B, head=01000000D08C9DDF      ← DPAPI blob 标准魔数
roundtrip=True
plaintext-in-cipher=False                ← 密文里搜不到明文
```

参数：`CRYPTPROTECT_UI_FORBIDDEN (0x1)`，无额外 entropy，user scope（不加 `CRYPTPROTECT_LOCAL_MACHINE`）。
不加 entropy 是有意的：加 entropy 只是把密钥藏进代码里，同机的攻击者照样能从二进制里抠出来，
而它会让我们将来换实现时解不开旧文件。

**这条边界必须写进界面，不许含糊**：DPAPI user scope 保护的是「**别的用户账户**读不到」，
不是「**同账户下别的程序**读不到」。同一个 Windows 登录用户跑的任何程序，只要知道路径就能解开。
所以真正的防线不在这 284 字节密文上，在下一节。

不加第二层 AES-GCM 套在 DPAPI 外面。理由：密钥只能硬编码或派生自机器标识，两者都是
「把钥匙和锁放在同一个抽屉里」，增加的是代码量不是安全性。**有那功夫不如把出口收紧。**

---

## 三、怎么保证绝不出本机

这一节是可验证的机制，不是承诺。四条，每条都有对应的断言或检查命令。

### 1. 出口白名单：全程序只认两个 host

```csharp
internal static class MiyousheEndpoints
{
    internal const string Bbs = "https://bbs-api.mihoyo.com";      // 签到
    internal const string Passport = "https://api-takumi.mihoyo.com"; // 换 cookie_token
    // 除这两个常量外，全类不许出现第二个 host 字面量。
}
```

- 所有请求走同一个 `MiyousheHttp.SendAsync(url, ...)`，`url` 只能由上面两个常量拼出来；
- **不跟随重定向**（`HttpClientHandler.AllowAutoRedirect = false`）——302 到别处就是一次外带；
- 探针断言：反射扫 `Miysoushe*` 命名空间下所有字符串常量，出现 `http` 且不在白名单里即失败。

### 2. 日志脱敏：任何输出先过一遍 `RedactCredential`

```csharp
internal static string Redact(string line)
// cookie_token / stoken / ltuid / account_id / mid 的值 → <已隐藏>
// 整串 Cookie 头 → Cookie: <已隐藏>
```

- 签到成功/失败写的是「原神已签、星铁已签」这种结果话术，本来就不含凭据；
- 但 `HttpRequestException` 的 message 有可能把 URL 和 header 带出来，
  所以**异常也过 redact**，这是唯一容易漏的路径；
- 探针断言：构造一条含 `cookie_token=abc123` 的假异常，走一遍日志，落盘文件里搜不到 `abc123`。

### 3. 不进任何「会被带走」的通道

| 通道 | 处置 |
| --- | --- |
| 设置备份 / 导出配置包 | `miyoushe.secret` **不在备份范围**，且不提供「导出凭据」入口 |
| 现场包 / 崩溃上报 | 不存在这个功能；将来有的话，`miyoushe.secret` 按路径前缀排除 |
| 推送 / 通知正文 | 只写结果（哪个版块签上了），不写任何凭据片段 |
| 剪贴板 | 只有「粘贴 cookie」一个方向（用户 → 程序），没有反方向 |

### 4. 交付时自证

每次改完跑一遍，把输出贴进报告：

```powershell
# 1) 产物目录里不该出现明文凭据
Get-ChildItem "$env:LocalAppData\DragonButler\v2" -Recurse |
  Select-String -Pattern "cookie_token=|stoken=|ltuid=" -SimpleMatch   # 期望 0 命中

# 2) 密文文件头是 DPAPI blob，不是明文
$b = [IO.File]::ReadAllBytes("$env:LocalAppData\DragonButler\v2\miyoushe.secret")
($b[8..11] -join ',')   # 期望 1,0,0,0 → 后面跟 D0 8C 9D DF
```

---

## 四、先拍的岔路口：做成插件，还是先做成独立功能窗

`docs/plans/插件计划.md` 的既定决议是：米游社签到 = **H1 插件**，不进本体。
理由是「代码在里面，就一定会被读、被改、被误解」+「故障会污染主流程」。

但 v2 目前**没有插件宿主**：`src/` 下零个 `Plugin*` 文件，`ShellSettings` 里也没有插件字段。
插件宿主不在冻结的 M 路线图（M0 → UI01 → M1 → M2 → M3 → M4 → M5+）里。

| | 路线 A：独立功能窗 | 路线 B：先搭插件宿主 |
| --- | --- | --- |
| 落点 | `src/DragonButler.App/B1/MiyoushePanel.cs` + `Core/B1/` 纯逻辑 | `Core/Plugin/` 宿主 + `B1` 作为第一个插件 |
| 工作量 | 中等，一天量级 | 大，宿主本身就要设计加载/隔离/超时/清单 |
| 与插件计划 | 违背（但可标注「暂住本体，宿主就绪后搬」） | 符合 |
| 与 v2 红线 | 符合：只买当前需求 | 违一点：为「将来可能」先搭基建 |
| 与开发顺序冻结 | M2 已完，B1 不在序列里，属于加塞 | 加塞两次 |

**已批准走 A**（2026-12-08），并在 `MiyoushePanel` 顶部留一行注释写明「这是暂住，插件宿主落地后整目录搬走」。
理由：插件宿主现在做出来只有 B1 一个住户，接口一定是想出来的而不是被需求压出来的，
这正是 `插件计划.md` 第五节自己反对的做法（「等同一个需求被三个人问过再动手」）。
待插件开发规范落地、有第二个住户时再谈搬迁。

---

## 五、界面与接入（两条路线都一样）

- **一处入口**：Launcher 卡池里多一张「米游社签到」卡（`Launcher_Card_Miyoushe`），
  没登录时卡片显示「未登录」，点开是功能窗。
- **功能窗内容**：登录区（粘 cookie + stoken / 开浏览器收 cookie 两条路，沿用 v1 样例的两条）+ 上次签到结果 + 一个「现在签一次」按钮。
- **不自动签到**：默认关。要每天自动签，由用户自己在规则页建一条「定时 → 跑米游社签到」，
  M2 的 `RuleActionKind` 加一个 `MiyousheSign` 即可，不新造调度。
- **失败走通知**：M3 的 `IPushSink` 现在只有 `NoChannelPushSink`，所以这一版失败只写本地记录 + 界面显示，
  等 M3 真实通道落地再接推送。不假装推送能用。

---

## 六、可复用资产（不重写）

`docs/plugin-samples/miyoushe/` 下 8 个文件是 v1 打磨过的完整实现，直接搬：

| 文件 | 拿什么 |
| --- | --- |
| `MiyousheBbs.cs` (19.8 KB) | 签到接口、`DS` 签名（两条 salt）、`RefreshCookieTokenAsync`、`NicknameAsync`、`FromCookieString` 剥四件套 |
| `EdgeCdp.cs` (11.4 KB) | 起 Edge + DevTools 协议读 cookie（`Network.getAllCookies`） |
| `QrCode.cs` (16.1 KB) | 自写二维码编码器，已与 python `qrcode` 逐格对齐 6 个用例 |
| `MiyousheQr.cs` / `QrBitmap.cs` | 扫码登录链路 + 位图渲染 |
| `MiyousheLoginWindow.xaml(.cs)` | 两条登录路径的界面与接线 |
| `MiyousheService.cs` | 签到四步收口（查凭证 → 续期 → 签 → 写结果） |

搬的时候只改一处：`MiyousheService` 现在读 `AppState.Settings.MiyousheCookie`，
v2 要改成走 `CredentialVault.Load()`，其余逻辑不动。

---

## 七、验收清单（方案点头后才排期）

1. 连通性探针三条全通（本文第零节）；
2. `DragonButler.Core.Tests` 新增：DPAPI roundtrip、MAGIC 损坏时降级为空、出口白名单扫描、redact 断言；
3. 磁盘扫描 0 命中明文凭据（第 3.4 节的命令）；
4. 真机跑一次真签到，截图 + 结果文本；
5. 拔网线跑一次，确认失败文案是人话且不崩。
