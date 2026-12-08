# 插件开发规范（v2）

> 目的：让想写插件的人只看这一份就能写出来，不用读主程序源码。
> **当前状态：v2 还没有插件加载器。** 这份规范是写给你照着写代码用的，写好的插件放进目录也不会被运行——
> 主界面的「插件」卡点开会把这句话原样告诉你。加载器接上以后，这份文档不需要改。

---

## 一、插件是什么

插件是一个独立编译的 `.dll`，放在主程序旁边的一个子目录里，由主程序在启动时扫描、加载、定时调用。

它和主程序的关系只有三条：

1. 主程序调你的 `Initialize` 一次，然后每隔几秒调一次 `Tick`。
2. 你只能通过主程序交给你的那只手（`IPluginHost`）做事：报状态、发通知、写自己的日志、存自己的设置、触发一次开跑、读 BGI 日志。
3. 你碰不到界面、碰不到主程序设置、碰不到别的插件的目录。

**插件能造成的最大破坏是「自己坏了」。** 抛异常、死循环、卡住十秒以上，主程序只会停用你这一个插件并记一行日志，其余照常。

---

## 二、目录结构

```
JSimpleTool.exe
插件\
  mihoyo-signin\            ← 目录名就是插件 id（metadata 里写了 id 就以 metadata 为准）
    metadata.json           ← 必填，见第三节
    Plugin.dll              ← 入口程序集，默认就叫这个名字
    （你自己的其它 dll / 资源，随便放，但只能在自己的目录里）
```

规则：

- 只扫**一层**子目录。`插件\a\b\` 里的东西不会被看到。
- 目录名只能是字母、数字、`-`、`_`。带中文、空格、点的目录会被跳过并记一行日志。
- `metadata.json` 缺失、字段不全、JSON 写坏、入口 dll 不存在——都只跳过这一个插件，主程序照常启动。
- 插件目录不在主程序的打包产物里，用户自己放、自己删。没有「一键安装」。

---

## 三、`metadata.json`

```json
{
  "id": "mihoyo-signin",
  "name": "米游社多账号签到",
  "version": "0.3.1",
  "author": "你的名字",
  "hosts": ["api-takumi.mihoyo.com", "webapi.mihoyo.com"],
  "needs": "本地保存账号 Cookie；每天访问一次米游社签到接口",
  "assembly": "Plugin.dll"
}
```

| 字段 | 必填 | 说明 |
|---|---|---|
| `id` | 否 | 留空就用目录名。只能是字母数字 `-` `_`。用来区分设置文件与日志文件名 |
| `name` | **是** | 显示在插件列表里的名字 |
| `version` | **是** | 你自己的版本号，主程序不校验格式，只显示 |
| `author` | 否 | 显示用 |
| `hosts` | 否 | 你要访问的域名清单。**只展示给用户看，运行时不拦截**——做不到的事不假装做到 |
| `needs` | 否 | 一句话说清你要什么（凭据？网络？文件？），原样显示在列表里，用户装之前就看得到 |
| `assembly` | 否 | 入口文件名，默认 `Plugin.dll`。只能是平铺文件名，带路径的会被当成没写 |

写 `hosts` 和 `needs` 是这个规范里唯一「靠自觉」的部分：用户看到的就是你写的这句话，你少写一样权限，用户就少一次判断依据。

---

## 四、要实现的两个方法

> 下面两节的接口形状来自 v1 已经跑过的契约（`Dragon Butler\PluginContract.cs`）。v2 会照这个形状接，
> 但目前两个工程里都还没有加载器代码——**接口本身是定稿的，实现还没到。**

```csharp
namespace DragonButler.Plugins;

public interface IPlugin : IDisposable
{
    /// <summary>启动时调一次。host 之后一直可用。</summary>
    void Initialize(IPluginHost host);

    /// <summary>主程序每隔几秒调一次。轮询、定时任务都放这里。</summary>
    void Tick();
}
```

约束（违反会怎样写在括号里）：

1. `Initialize` 与 `Tick` 都在**后台线程**调用，不要碰 UI（碰了会抛跨线程异常，插件被停用）。
2. 两个方法都有 **10 秒超时**，超时后本插件被标记为无响应，不再调用（不会重试，不会自动恢复）。
3. 抛异常不会让主程序崩，只会让这个插件被停用并记一行日志（这次运行期间不再调用）。
4. `Tick` 里不要做阻塞几秒的网络请求。要轮询就自己记时间戳，一次 `Tick` 只发一个请求。
5. `Dispose` 会被调用一次。自己开的文件、句柄在里面关掉。

---

## 五、你能用的那只手：`IPluginHost`

```csharp
public interface IPluginHost
{
    string PluginId { get; }
    PluginStatus Status { get; }
    void Notify(string level, string title, string message);
    void Log(string text);
    string GetSetting(string key);
    void SetSetting(string key, string value);
    bool StartQueue();
    string ReadBgiLog(int maxChars);
}
```

| 成员 | 能做什么 | 边界 |
|---|---|---|
| `PluginId` | 你自己的 id | 就是目录名或 metadata 里的 id |
| `Status` | 主程序状态快照：`Running` / `CurrentToolId` / `DoneToday` / `LeftToday` / `HostVersion` | **只读**。每读一次拿到的都是新快照，可以放心缓存一份做对比 |
| `Notify(level, title, message)` | 走主程序已配好的通知渠道发一条 | `level` 取 `"Info"` / `"Warning"` / `"Critical"`（字符串常量在 `PluginNotifyLevel`）。渠道由用户在设置里配，你不要自己实现推送 |
| `Log(text)` | 写自己的日志 `全部日志\plugin-{id}.log` | 和主日志分开。一行一条，别写多行文本 |
| `GetSetting(key)` | 读自己的设置 `插件\{id}\settings.json` | 没有这个 key 返回空串。主设置里不会出现你的字段 |
| `SetSetting(key, value)` | 写自己的设置 | 立即落盘。别拿它存大块二进制 |
| `StartQueue()` | 相当于用户点了一次「开始跑」 | 队列正在跑时返回 `false`。**不要循环重试**——那是替用户做决定 |
| `ReadBgiLog(maxChars)` | 读今天 BGI 日志的末尾若干字符 | 只读，最多 `maxChars` 字符。找不到日志返回空串，自己判断怎么处理 |

**拿不到的东西（这一节是设计立场，不是尚未实现）**：

| 拿不到 | 为什么 |
|---|---|
| 主程序的 UI 控件树 | 能改界面就能把主界面改成任何样子，「不影响本体」不成立 |
| 主程序设置对象的引用 | 同上。你要存东西就存自己目录里 |
| 任意路径读写 | 只能读写自己目录。要 BGI 日志走 `ReadBgiLog` |
| 网络白名单之外的拦截能力 | 没有运行时网络拦截。你在 `hosts` 里声明，用户自己判断 |
| 静默安装 / 自动更新 | 插件只能手动放进目录 |

---

## 六、加载规则（你的插件会怎么被对待）

这一节是**规范**，不是现状描述：v1 已经按这套规则实现过一回（`Dragon Butler\PluginLoader.cs` +
`PluginContract.cs`），v2 接加载器时照这个形状来。现在没有加载器，所以放进去的插件不会被扫描。

1. **一个插件一个 `AssemblyLoadContext`**（`isCollectible: true`）。你加载的第三方 dll 留在你自己的上下文里，不会污染主程序。
2. **启动时扫描，失败即跳过**。任何一步读不懂都只记一行日志。
3. **调用带超时**（10 秒），超时后不再调用。
4. **顺序不保证**。不要假设另一个插件已经 `Initialize` 过。
5. **插件之间不通信**。需要共享就走用户能看见的地方（配置文件、通知），不要走进程内静态字段。

---

## 七、写一个最小插件（完整示例）

**`MyPlugin.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <UseWPF>false</UseWPF>
    <!-- 关键：不要把主程序或它的契约 dll 复制进输出目录 -->
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>
</Project>
```

**`Plugin.cs`**

```csharp
using System;
using DragonButler.Plugins;

namespace MyPlugin;

public sealed class Plugin : IPlugin
{
    private IPluginHost? _host;
    private DateTime _lastCheck = DateTime.MinValue;

    public void Initialize(IPluginHost host)
    {
        _host = host;
        host.Log($"启动，主程序版本 {host.Status.HostVersion}");
    }

    public void Tick()
    {
        if (_host is null) return;

        // 自己控节奏：Tick 每几秒来一次，别每次都发请求
        if ((DateTime.UtcNow - _lastCheck).TotalMinutes < 30) return;
        _lastCheck = DateTime.UtcNow;

        var s = _host.Status;
        if (s.Running) return;   // 一条龙在跑，别插队

        string cookie = _host.GetSetting("cookie");
        if (string.IsNullOrEmpty(cookie))
        {
            _host.Notify(PluginNotifyLevel.Warning, "还没填 Cookie", "在插件设置里填一次就行。");
            return;
        }

        try
        {
            // 你自己的业务
            _host.Notify(PluginNotifyLevel.Info, "签到完成", $"今天 {s.DoneToday} 个工具已跑完。");
        }
        catch (Exception ex)
        {
            _host.Log("签到失败：" + ex.Message);
        }
    }

    public void Dispose() { }
}
```

**编译与放置**

```powershell
dotnet build MyPlugin.csproj -c Release
# 产物：bin\Release\net8.0-windows\MyPlugin.dll（连同依赖）
# 改名成 Plugin.dll，连同 metadata.json 放进 插件\my-plugin\
```

**为什么 `EnableDynamicLoading` 要开**：它保证输出目录里带着你自己的 `deps.json`，插件加载器靠它解析你的依赖。不开的话，你引用的第三方库在运行时找不到。

**不要把 `DragonButler.Core.dll` / 主程序的 exe 复制进插件目录**。契约类型由加载器所在的上下文提供，你只是「引用」它，不是「打包」它。

---

## 八、调试

- 日志：`全部日志\plugin-{id}.log`。你的 `Log()` 写在这，加载失败的原因也写在这（加载器写，格式一样）。
- 插件被跳过时，主程序界面里能看到一句人话（缺 metadata / 缺 dll / id 不合法），日志里有更细的一行。
- 想看「加载器到底怎么判」：`PluginLoader.RefuseReason` / `EffectiveId` / `EffectiveAssembly` / `IsSafeId` / `ParseMeta` 都是纯函数，v1 的探针按这几条断言过。你自己也可以照这几条先自测一遍元数据。

---

## 九、发布前检查清单

- [ ] `metadata.json` 里 `name` / `version` 都写了
- [ ] `hosts` 里列全了要访问的域名，`needs` 说清了要什么凭据
- [ ] 入口文件名与 `assembly` 一致（默认 `Plugin.dll`）
- [ ] 目录名只用字母数字 `-` `_`
- [ ] 没有把主程序的 dll 复制进插件目录
- [ ] `Tick` 里没有超过两秒的阻塞调用
- [ ] 所有网络异常都 `catch` 住并 `Log()`，不让异常穿出去
- [ ] `Dispose` 关掉了自己开的东西
- [ ] 在一台**没装过你的插件依赖**的机器上试一次（插件目录是独立上下文，缺依赖会在加载时就失败）

---

## 十、这一轮为什么只写规范

插件运行环境是「高风险功能的容器」——米游社签到要存 Cookie、抽卡记录要拿 authkey，这些逻辑一旦进主仓库，
每个来问的人都会问「我能不能用」，答案永远是「能，但你别用」，而故障会算在主程序头上。

所以顺序是：**先有规范与目录约定，再等同一个需求被三个人问过，才动手写加载器。**
现在的状态是「规范写完了，加载器没接」——放进去的插件不会运行，界面上也如实这么写。
