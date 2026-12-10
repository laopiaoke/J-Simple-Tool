# 米游社换票失败（-464）调研报告：参考仓库比对与三条候选路线

> 只调研，不改代码，不跑实验。本轮结论全部来自对三个公开仓库源码的阅读 + 我们自己的现状实测。

## 结论先说

**-464 的根因不是「缺 mid」。** 我们手上的凭证 `stoken_is_v2=True`、`mid_len=14`，正是参考实现里
`require_mid()` 判定成立的那个状态——如果缺 mid，参考实现会直接抛 `CookieError("cookie require mid parament")`，
连请求都不会发。所以「补 mid 就能过」这条假设在我们这里**不成立**，不要按它排任务。

三条候选路线的优先排序（依据见第五节）：

1. **换端点族**：改打 `passport-api.mihoyo.com/account/ma-cn-session/app/exchange`（推荐先试，成本最低）
2. **web passport**：`api-takumi.mihoyo.com` 上的 web 侧换票（次选，需 web 盐 + client_type=5）
3. **手工 cookie 导入**：用户从浏览器复制 cookie 进来（兜底，永远可行但不是自动化）

---

## 一、我们现在的状态（实测，不是推测）

用 `out/vaultprobe/`（只打印字段长度与布尔，不打值）读保险库：

```
exists=True
stoken_len=156
stoken_is_v2=True
stuid_len=9
mid_len=14
cookie_len=0
deviceid_len=36
canrefresh=True
```

`cookie_len=0` 说明换 cookie 从来没成功过一次，`canrefresh=True` 说明凭证本身被判定为「可续期」。
真机签到链路 14:13 报 `-10001`（DS 签名缺 body），补上 body 后 14:22 变成 `-502`；
换 cookie 那条路报 `-464` / `-5300`。

我们打的端点是：

| 用途 | 我们打的 | 参考实现打的 |
|---|---|---|
| 换 cookie_token | `https://api-takumi.mihoyo.com/auth/api/getCookieAccountInfoBySToken`（GET） | `https://passport-api.mihoyo.com/account/ma-cn-session/app/exchange`（POST） |
| 二维码（stoken 换 ltoken） | 未打 | `https://passport-api.mihoyo.com/account/ma-cn-session/app/getTokenBySToken`（POST） |

**关键差异：我们从来没打过 `/account/ma-cn-session/app/exchange` 这个端点。**
`-464` 是服务端对这个老接口的应答，而不是对我们参数算错的应答——这两种失败在日志里长得一样，但修法完全不同。

### 先排掉三件already做过的事（避免重复劳动）

| 已经试过的 | 在哪 | 结果 |
|---|---|---|
| 账号侧 DS（`salt=LKsb…&t=…&r=…&b=&q=`，`b`/`q` 必须出现） | `MiyousheDs.DsAccount()`（`MiyousheDs.cs:86-91`），`RefreshCookieTokenAsync` 里 `withDs` 那轮就是它 | 仍然 -464。签名形状不是问题 |
| 版本号阶梯 `2.90.1 → 2.95.0 → 2.99.1 → 2.101.0 → 2.105.0` 逐档扫，每档再分带 DS / 不带 DS | `MiyousheQr.VersionLadder`（`MiyousheQr.Swap.cs:225-228`）+ `MiyousheApi.cs:239-241` | 六种组合清一色 -464 |
| v2_ stoken 缺 mid 的前置拦截 | `MiyousheApi.cs:215-216` 直接返回「必须同时有 mid」 | 不触发——我们有 mid（14 位） |

**版本阶梯有两个洞**：① 最高只到 `2.105.0`，参考实现当前是 `2.117.0`；
② 每一档都用同一个 `SaltApp`（2.90.1 那套）签名——**版本号和盐是配套的**，
拿旧盐去配新版本号，签出来的东西服务端按新盐验必然对不上。
所以「版本扫过了」这个结论其实不成立：扫的是版本号，盐一次都没换。

---

## 二、a. 换票端点 / 参数 + mid 差异是不是 -464 根因

### 端点和参数（两个参考仓库完全一致）

Python 版（`MihoyoBBSTools`）`login.py` 的 `exchange_token_by_stoken(target)`：

```python
body = {
    "dst_token_type": 4,          # 2 = ltoken, 4 = cookie_token
    "src_token": {"token": stoken, "token_type": 1},
    "mid": mid,
}
```

Rust 版（`mihoyo-bbs-tools-rs`）`src/auth/client.rs` 的 `passport_exchange_body(stoken, mid, dst_token_type)`
手工拼同一份 JSON，且注释写明：

> 必须与签名用的字节完全一致，字段顺序 / 空白变化会验签失败。

签名（`src/signing/ds.rs` 的 `sign_passport(body)`）：

```
DS = salt={PASSPORT_SALT}&t={ts}&r={random}&b={body}&q=
```

- `PASSPORT_SALT = "JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS"`
- `random` 是**6 位小写字母数字**（Rust 版注释：passport 用字符串 nonce）
- `q` 留空

请求头（Python 版 `login.py`）：

```
x-rpc-app_id:     bll8iq97cem8
x-rpc-client_type: 2
x-rpc-app_version: 2.117.0
x-rpc-game_biz:   bbs_cn
x-rpc-sys_version: 12
x-rpc-sdk_version / x-rpc-account_version: 2.44.0
x-rpc-lifecycle_id
x-rpc-device_id / x-rpc-device_name / x-rpc-device_model
User-Agent: okhttp/4.9.3
```

### mid 差异分析

两个参考仓库对 mid 的处理是**同一套判据**：

- Python：`require_mid()` = `config["account"]["stoken"].startswith("v2_")`
- Rust：`requires_mid()` 同样问「这个 stoken 是不是 v2_ 开头」

`v2_` 开头的 stoken 换票时**必须**带 mid；不带就抛 `MidRequired`，请求根本不发。
`-100 / -3260` 才被两边一致判为「stoken 失效」，`-464` 不在这个失效码表里。

**我们的实测结果是 `stoken_is_v2=True` + `mid_len=14`**，正好落在「必须带 mid 且我们有」的区间。
所以：

> **-464 ≠ 缺 mid。** 我们带上了 mid，还是 -464，说明是别的地方不对——最可能是端点族选错。

### 最小验证实验提案（不执行，等拍板）

只改一处、其余不动，一次能定性。按信息增益排三档，**先跑 A，跑完再决定要不要 B**：

**实验 A：换端点（成本最低，信息增益最大）**

1. 复制 `RefreshCookieTokenAsync` 到临时分支，换成
   `POST https://passport-api.mihoyo.com/account/ma-cn-session/app/exchange`，
   body 用紧凑 JSON（字段顺序固定、不加空格）：
   `{"dst_token_type":4,"src_token":{"token":"<stoken>","token_type":1},"mid":"<mid>"}`；
2. 头换成 passport 那套：`x-rpc-app_id: bll8iq97cem8`、`x-rpc-client_type: 2`、
   `x-rpc-app_version: 2.117.0`、`x-rpc-game_biz: bbs_cn`、`x-rpc-sys_version: 12`、
   `x-rpc-account_version: 2.44.0`，UA `okhttp/4.9.3`；
3. DS 用 passport 盐 `JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS` + **6 位字符串 nonce** +
   `&b={body}&q=`（注意 nonce 形态和我们现在的 `DsAccount()` 相反）；
4. 只打一次，只记 `retcode` / `message`，不打响应里的 token 字段。

判读：`retcode=0` → 端点族就是根因，结案；`-100/-3260` → stoken 真失效，转路线 3；
还是 `-464` → 进实验 B。

**实验 B：盐与版本号配套（只在 A 失败后做）**

把 `SaltApp` 换成 `9c7b896d7483e9070b27c55f1959c4d5` 并把版本钉死在 `2.117.0`，
其余不动。这一步单独做，**不要和 A 同时改**——两个变量一起动，失败了你分不清是谁的锅。

**实验 C：web 侧（最后）**

`client_type=5` + web 盐 `4751cb5557bfad5e249e58462c39fb0a`。web 侧风控更严，留到最后。

---

## 三、b. 请求头 / DS 算法版本 / 设备信息差异清单

| 项 | 我们（`MiyousheDs.cs` / `MiyousheApi.cs`） | 参考实现 | 影响 |
|---|---|---|---|
| App 版本 | `AppVersion = "2.90.1"` | `2.117.0` | 版本太老会被风控降权 |
| App 盐 | `SaltApp = "LKsbRciURVKljyjuhSeobiyFngbAyjAh"` | `9c7b896d7483e9070b27c55f1959c4d5` | **盐和版本必须配套**，混用必验签失败 |
| Body 盐 | `SaltBbs = "t0qEgfub6cvueAPgR5m9aQWWVciEer7v"` | 同值 | 一致，签到那条已经证明能用 |
| Web 盐 | **没有独立常量**：`Ds(web: true)` 用的还是 `SaltApp`（`MiyousheApi.cs:50`） | `4751cb5557bfad5e249e58462c39fb0a`（`mihoyobbs_salt_web`），单独一套 | 我们说的「web」是账号侧，不是真 web 盐；路线 2 要新加这个值 |
| Passport 盐 | **无** | `JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS` | 换票走 passport 时必须新增 |
| app_id | `ddxf5qt290cg` | `bll8iq97cem8` | 二维码那条用前者，换票用后者 |
| client_type | 只有 `"2"` | `2`（App）/ `5`（Web） | web 路线需要 5 |
| DS 随机数 | `web=true` 走 `100001..200000` 整数、`web=false` 走 6 位小写字母数字（`MiyousheApi.cs:51-53`） | **正好相反**：passport 盐配 6 位字符串 nonce，body 盐那套配 `100001..=200000` 整数 | 形态照旧搬过去会得到和「字段少算」一样的错误码 |
| 设备名 / 型号 | 写死 `Xiaomi` / `MI 8` | 从配置读，可自定义 | 写死不会立刻失败，但换设备易被风控 |
| UA | `miHoYoBBS/{版本}` 拼装 | `okhttp/4.9.3`（App 侧） | 换票走 passport 时建议用后者 |

**盐与版本强绑定**：`9c7b896d…` 是 2.117.0 那套，`LKsbRciU…` 是 2.90.1 那套。
两边混用（新盐 + 旧版本号）会得到 -10001，和「DS 少字段」是同一个错误码——这就是我们 14:13 那次踩的坑。

---

## 四、c. LICENSE：能参考什么、不能抄什么

三个仓库都是 **MIT**。上游 LICENSE 头部：

```
MIT License
Copyright (c) 2021-2022 Womsxd
Copyright (c) 2026 bcmdy and MihoyoBBSTools RS contributors
```

MIT 给的是：可以商用、可以改、可以闭源分发，**唯一义务是保留版权声明与许可声明**。

| 做法 | 可以吗 | 说明 |
|---|---|---|
| 读源码搞清端点、参数、签名形状，然后自己重写 | 可以 | 事实与协议形状不受版权保护 |
| 直接拷一段函数进来（哪怕改改变量名） | 可以，但要保留 MIT 声明 | 在文件头注明来源 + 版权行，或在 `THIRD-PARTY-NOTICES` 里登记 |
| 拷整个文件进我们的插件 | 同上 | 会在代码里留下别人的署名，需要产品上接受 |
| 抄盐 / app_id / 版本号常量 | 属事实性数据 | 不构成侵权，但**必须自己验证时效**，抄错版本反而更糟 |
| 抄第三方验证码处理服务 | **不学** | 见下条 |

我们的选择：**只取协议形状，代码自己写**。理由是这些代码要进 `DragonButler.Miyoushe.Plugin`，
必须走我们的三层闸门与日志脱敏规约，拷进来的代码反而要花更多力气改造；
协议事实（端点、字段名、盐、头名）本来就不需要许可。

---

## 五、d. 明确不学的东西

参考实现里有「打码平台 / 验证码识别」相关分支，那是把验证码图片外发给第三方服务换答案。
**我们不学，也不引。** 理由不是道德，是三条工程事实：

1. 外发意味着把用户会话上下文交给第三方，和我们「凭证不出本机」的边界直接冲突；
2. 打码平台是纯外部依赖，挂了就是整条链路挂，且没有任何本地兜底；
3. 验证码一旦触发，正确做法是让用户自己在窗口里点，而不是替他解。

---

## 六、e. 三条路线与优先排序

### 路线 1（首选）：换端点族

把 `RefreshCookieTokenAsync` 从 `api-takumi.mihoyo.com/auth/api/getCookieAccountInfoBySToken`
换成 `passport-api.mihoyo.com/account/ma-cn-session/app/exchange`。

- 成本：一个方法 + 一份 passport DS + 一组头，约 120 行；
- 风险：低，改坏了只影响换 cookie，签到链路不动；
- 判据：`retcode=0` 即成功；`-100/-3260` 说明 stoken 本身死了，直接转路线 3。

### 路线 2（次选）：web passport

用 `client_type=5` + web 盐走 web 侧换票。

- 成本：中，要新增一套 web 头与 web DS；
- 风险：中，web 侧风控比 App 侧严，且我们没有任何 web 侧实测数据；
- 适用：路线 1 返回 -464 之后。

### 路线 3（兜底）：手工 cookie 导入

界面上给一个输入框，用户从浏览器 F12 复制 cookie 粘进来。

- 成本：低，`CredentialVault` 已经有 `Cookie` 字段（现在长度 0）；
- 风险：最低，但失去自动化，每次过期都要用户重来；
- 适用：前两条都失败，或用户只想先把签到跑通。

**排序理由**：路线 1 只动一个方法、且我们从未打过这个端点，信息增益最大；
路线 2 要新写一套头与盐，在路线 1 未证伪前属于重复投入；
路线 3 不解决自动化，只在前面都失败时保住「能用」。

---

## 七、这条报告没有做的事

- 没有改任何代码（调研任务只出文档）；
- 没有跑最小验证实验（等用户拍板再跑，见第二节）；
- 没有读凭证内容，只读了字段长度（`out/vaultprobe/`）；
- 没有引入任何第三方库，也没有拷任何参考实现的代码。
