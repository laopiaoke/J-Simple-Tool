# 插件开发规范（v2）

> 目的：让想写插件的人只看这一份就能写出来，不用读主程序源码。
> **当前状态：能发也能装。** 加载器与三条闸门在 `src/DragonButler.Core/Plugins/`；
> 打包与签名工具在 `tools/PluginSigner/`（不进 solution，发布方手上的钳子）；
> 发布私钥在仓库外的 `%USERPROFILE%\.dragon\plugin-release-seed.hex`。
> 米游社插件 `plugin-miyoushe-0.1.0.zip` 已用这把钥匙签出来并真装过一次。

---

## 一、插件是什么

插件是一个 zip，里面装着一个 .NET 程序集。主程序在启动时扫插件目录，
把每个包重新过一遍三条闸门，过了才把 DLL 送进一个独立的 `AssemblyLoadContext`。

它和主程序的关系只有两条：

1. 主程序读你的清单，认出你实现的是哪个契约（目前只有米游社一个），然后调对应的方法。
2. 主程序交给你的只有**契约包里定义的东西**：一个不透明的 `CredentialHandle`、
   一个让你画二维码的 `QrWindowHost`、一个 `CancellationToken`。界面、设置文件、
   主程序的静态状态，你都拿不到。

**边界要说清**：`AssemblyLoadContext` 能挡住的是「两个插件依赖打架」和「主程序升级把插件带崩」。
**它挡不住恶意代码**——同一个进程里的托管代码想干坏事，ALC 管不了。
真正的边界是第二道闸门：主程序只装自己签过名的包。

---

## 二、目录与文件

插件装在 `%LocalAppData%\DragonButler\v2\plugins\`，一个插件一个子目录，子目录名是清单里的 `name`：

```
%LocalAppData%\DragonButler\v2\plugins\
  miyoushe\
    plugin-miyoushe-1.0.0.zip        ← 原始包，原样存着，用来复核
    plugin-miyoushe-1.0.0.zip.sha256 ← 包哈希
    plugin-miyoushe-1.0.0.zip.sig    ← 包签名（64 字节）
    Miyoushe.Plugin.dll             ← 从包里解出来的入口程序集
```

发布方给用户的是**三个同级文件**，用户手工放到同一个目录里再装：

```
plugin-miyoushe-1.0.0.zip
plugin-miyoushe-1.0.0.zip.sha256
plugin-miyoushe-1.0.0.zip.sig
```

**文件名里的名字和版本必须与清单一致。** 不一致直接拒，不做「以谁为准」的猜测——
两份说法对不上时，随便挑一份当真的才是漏洞。

---

## 三、清单 `manifest.json`（放在 zip 根目录）

```json
{
  "name": "miyoushe",
  "version": "1.0.0",
  "contractVersion": "1.0.0",
  "entryAssembly": "Miyoushe.Plugin.dll",
  "entryType": "Miyoushe.Plugin.MiyoushePlugin",
  "sha256": "入口程序集的 SHA-256，小写十六进制"
}
```

| 字段 | 必填 | 说明 |
|---|---|---|
| `name` | 是 | 插件名。必须与文件名里的 `<name>` 一致。只当标识用，不显示给用户 |
| `version` | 是 | 你的版本号。必须与文件名里的 `<ver>` 一致。只允许数字和点 |
| `contractVersion` | 否 | 你编译时用的契约版本。未写视为空串，**对不上就拒** |
| `entryAssembly` | 是 | 入口程序集在 zip 里的**平铺文件名**，带路径会被当成找不到 |
| `entryType` | 是 | 实现 `IPluginBase` 的**完整类型名**（含命名空间） |
| `sha256` | 否 | 入口程序集的哈希。写了就核对——防「zip 里塞第二个 DLL」 |
| `packageSha256` | 否 | 若写了，必须与外部 `.sha256` 文件相同，否则拒 |

字段名大小写不敏感（`Name` 与 `name` 都认）。但**同一个字段出现两次直接拒**，
不静默取其中一个。

---

## 四、契约版本

契约版本现在只有一版：`ContractVersion.Current = "1.0.0"`。

```csharp
// DragonButler.PluginContract/ContractVersion.cs
public static class ContractVersion { public const string Current = "1.0.0"; }
```

**契约版本独立于主程序版本号。** 主程序升级不会让插件失效；契约改形状才升这个号，
而那次升级意味着老插件必须重编——不是「猜着兼容」。

---

## 五、要实现什么

目前只有一个契约：`IMiyoushePlugin`。它继承 `IPluginBase`。

```csharp
public interface IPluginBase
{
    Guid Id { get; }
    string Name { get; }
    string Version { get; }
}

public interface IMiyoushePlugin : IPluginBase
{
    Task<PluginManifest> GetManifestAsync();

    Task<AccountInfo> GetAccountInfoAsync(CredentialHandle handle, CancellationToken ct);

    LoginQrSession BeginQrLogin(QrWindowHost host);

    Task<CheckinResult> CheckinAsync(CredentialHandle handle, CancellationToken ct);

    Task<RunReports> RunReportsAsync(CredentialHandle handle, CancellationToken ct);

    Task<PluginHealthStatus> GetHealthAsync();
}
```

### `BeginQrLogin` 为什么是同步的

扫码这件事有两段时间：**要票**（几十到几百毫秒）和**等人扫**（几十秒到几分钟）。
合成 `async Task<LoginQrSession>` 会让调用方只能二选一：要么界面卡住等要票，
要么拿到 `Task` 之后又得再等一层才拿到 `Poll()`。所以这里返回会话对象，
里面自带 `PollAsync`，调用方拿到就能挂到界面上：

```csharp
LoginQrSession session = plugin.BeginQrLogin(new QrWindowHost
{
    Show = png => qrImage.Source = Decode(png),
    SetStatus = text => statusLine.Text = text,
    Close = () => window.Close(),
});

while (!ct.IsCancellationRequested)
{
    QrPollResult poll = await session.PollAsync(ct);
    if (poll.State is QrLoginState.Confirmed or QrLoginState.Expired
                   or QrLoginState.Failed or QrLoginState.Canceled) break;
    await Task.Delay(1000, ct);
}
```

### 你拿不到的东西

| 拿不到 | 为什么 |
|---|---|
| 主程序的界面控件树 | 能改界面就能把主界面改成任何样子 |
| 主程序的设置对象 | 你要存东西就存自己的目录 |
| 凭证的明文 | 凭证只经 `CredentialHandle` 传递，句柄本体留在主程序侧 |
| 任意网络拦截 | 没有运行时网络拦截，也没打算做 |

---

## 六、三层闸门（装的时候按序跑，任一失败即拒）

### 1. 完整性

把 zip 的 SHA-256 与 `.sha256` 文件比对。

**哈希不在包内，在包外。** 写进包内就是自指——改了哈希字段，整包哈希又变，
永远收敛不到不动点。所以 `.sha256` 是与 zip 同级的独立文件。
`.sha256` 接受两种写法：光秃秃一串十六进制，或 `sha256sum` 的「哈希 + 空格 + 文件名」。

若清单里也写了 `packageSha256`，必须与外部的相同。两份对不上就拒。

### 2. 真实性

签名对象是这三段的 UTF-8 拼接：

```
<name>|<version>|<sha256>
```

签名是 ed25519，64 字节。**公钥在主程序里（`PluginGate.BuiltInPublicKeyHex`），私钥不在这个仓库的任何路径。**

换公钥等于换代：要产品拍板，并同步发新包。改个常量就能糊过去的事，改完等于所有人的老包全失效。

**为什么签名覆盖的是这三段而不是包本身**：包可能有几十 MB，签包等于把包读两遍。
但签三段不等于能篡改包——`sha256` 变了签名就验不过，而 `sha256` 又由第一道闸门核住。

### 3. 隔离

`AssemblyLoadContext` 隔离加载，`isCollectible: true`。

- 只共享契约包 `DragonButler.PluginContract`。它在 `Load` 里返回 `null` 回落到默认上下文，
  否则插件看到的 `IMiyoushePlugin` 与主程序不是同一个类型，`is IPluginBase` 恒为 false。
- 其余依赖在插件自己的目录里找（`AssemblyDependencyResolver`）。
- 插件**禁止**：`Process.Start`、反射出域、持久化凭证。

**「禁止」的执行方式要说实话**：这三条没有运行时拦截器。ALC 不是沙箱，
它管的是类型身份与依赖隔离。「禁止」在这里的含义是：**违反的包我们不会签**。

---

## 七、写一个最小插件

**`Miyoushe.Plugin.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <!-- 关键：不要把契约 dll 复制进输出目录 -->
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>

  <ItemGroup>
    <!-- Private=false：只在编译时引用，运行时由主程序提供 -->
    <ProjectReference Include="..\..\src\DragonButler.PluginContract\DragonButler.PluginContract.csproj"
                      Private="false" />
  </ItemGroup>
</Project>
```

**`MiyoushePlugin.cs`**

```csharp
using DragonButler.PluginContract;

namespace Miyoushe.Plugin;

public sealed class MiyoushePlugin : IMiyoushePlugin
{
    public Guid Id { get; } = Guid.Parse("b9f1c1d2-0000-4000-8000-000000000001");
    public string Name => "米游社";
    public string Version => "1.0.0";

    public Task<PluginManifest> GetManifestAsync()
        => Task.FromResult(new PluginManifest
        {
            Name = Name,
            Version = Version,
            ContractVersion = ContractVersion.Current,
            EntryAssembly = "Miyoushe.Plugin.dll",
            EntryType = typeof(MiyoushePlugin).FullName!,
            Sha256 = "",
        });

    public Task<AccountInfo> GetAccountInfoAsync(CredentialHandle handle, CancellationToken ct)
        => Task.FromResult(new AccountInfo { Nickname = "", Uid = "", Level = 0 });

    public LoginQrSession BeginQrLogin(QrWindowHost host)
    {
        host.SetStatus?.Invoke("正在要票……");
        // 你自己的二维码逻辑，画成 PNG 之后交回去
        return new MyQrSession(host);
    }

    public Task<CheckinResult> CheckinAsync(CredentialHandle handle, CancellationToken ct)
        => Task.FromResult(new CheckinResult
        {
            Success = false,
            Details = new[] { "还没接签到接口。" },
        });

    public Task<RunReports> RunReportsAsync(CredentialHandle handle, CancellationToken ct)
        => Task.FromResult(new RunReports());

    public Task<PluginHealthStatus> GetHealthAsync()
        => Task.FromResult(new PluginHealthStatus { Healthy = true });
}
```

**注意 `Private="false"`**：契约类型由主程序的上下文提供。你只是「引用」它，
不是「打包」它。把 `DragonButler.PluginContract.dll` 复制进输出目录会让签名者
分不清你带的是哪一版契约，也让主程序的版本比对失去意义。

---

## 八、打包与签名

用 `tools/PluginSigner/`。它引 `DragonButler.Core` 里的同一份 `Ed25519` 与
`PluginInstaller`——**签与验是同一份代码**，签出来的东西不会跟主程序自己过不去。

```powershell
# 第一次（或换钥匙时）造一对发布密钥。种子写到仓库外，路径不在仓里就对了。
dotnet run --project tools/PluginSigner -- newkey --out "$env:USERPROFILE\.dragon\plugin-release-seed.hex"
# 把打印出来的公钥填进 src/DragonButler.Core/Plugins/PluginGate.cs 的 BuiltInPublicKeyHex
# （换公钥等于换代：老包全部失效，只在没有钥匙的时候做一次）

# 打包：压 zip → 写 .sha256 → 签名 → 用三道闸门自验
dotnet run --project tools/PluginSigner -- pack `
    --build src\DragonButler.Miyoushe.Plugin\bin\Release\net8.0 `
    --name miyoushe --version 0.1.0 `
    --seed-file "$env:USERPROFILE\.dragon\plugin-release-seed.hex"

# 验一个已经打好的包
dotnet run --project tools/PluginSigner -- verify out\plugin-miyoushe-0.1.0.zip

# 本机试装（走的是主程序同一个安装器，不是手工拷目录）
dotnet run --project tools/PluginSigner -- install out\plugin-miyoushe-0.1.0.zip
```

`pack` 打完包会立刻用三道闸门自验一遍，并核对「私钥推出的公钥」与
「主程序内置的公钥」是否一致——不一致直接返回 4，不让一个装不上的包流出去。

签名对象是 `UTF-8("<name>|<version>|<zip 的 sha256 小写十六进制>")`，输出 64 字节原始签名，
写成 `<zip>.sig`。`.sha256` 接受纯哈希，也接受 `sha256sum` 的「哈希 + 两个空格 + 文件名」。

**仓库里没有私钥，也不打算放**——放进仓库就等于公开。丢了私钥的后果是：
以后发不出能被主程序认下的包，只能换公钥重发全部插件。

产物目录 `out/` 在 `.gitignore` 里。插件包不进版本库。

---

## 九、调试

| 现象 | 看哪里 |
|---|---|
| 装上但列出来带红字 | `PluginInstaller.ListInstalled()` 返回的 `Problem` 字段，里面就是闸门的原话 |
| 拒在 `Integrity` | 包被改过，或 `.sha256` 与包不匹配，或清单里的 `packageSha256` 与外部不一致 |
| 拒在 `Authenticity` | `.sig` 不是用发布私钥签的；或签名之后又改了 `version` |
| 拒在 `Contract` | 你编译时用的契约版本与主程序的不同 |
| 拒在 `Isolation` | 程序集不是合法的 .NET 程序集（比如编成了别的平台）；或 `entryType` 里找不到那个类型；或那个类型没实现 `IPluginBase`；或它没有无参构造函数 |
| 拒在 `Naming` | 文件名里的 `<name>-<ver>` 与清单不一致 |

**所有闸门的拒绝理由都是给用户看的一句人话**，不是错误码。
想看更细的：`PluginGate.CheckIntegrity` / `CheckAuthenticity` / `CheckContract` / `TryParseSha256File`
都是纯函数，可以直接在测试里调。

---

## 十、发布前检查清单

- [ ] 文件名是 `plugin-<name>-<ver>.zip`，版本号只有数字和点（不接受 `-beta` 这类后缀）
- [ ] 清单里 `name` / `version` / `entryAssembly` / `entryType` 四项都有，且与文件名一致
- [ ] `contractVersion` 写的是编译时那一版的 `ContractVersion.Current`
- [ ] `.sha256` 与包匹配；`.sig` 是 64 字节
- [ ] 契约 dll 没有被打进 zip
- [ ] 在**没装过你的依赖**的机器上试一次（插件目录是独立上下文，缺依赖会在加载时就失败）
- [ ] 代码里没有 `Process.Start`、没有反射出域、没有把凭证落盘

---

## 十一、从「能验不能发」到「能发能装」

插件运行环境是高风险功能的容器。米游社签到要处理 stoken、cookie_token、设备指纹这些东西，
它们一旦进主仓库，每个来问的人都会问「我能不能用」，而故障会算在主程序头上。

所以顺序是：**先有契约、闸门、规范；有了发布私钥之后才开始真发包。**
这条顺序走完了。下面这张表是完工状态，证据都在仓库里。

状态逐条说清：

| 项 | 状态 | 怎么验的 |
|---|---|---|
| 契约包 | 已落 | `src/DragonButler.PluginContract/` 编译通过；`dotnet sln list` 里有这个工程 |
| ed25519 | 已落 | `PluginGateTests` 里 RFC 8032 第一组向量逐字节比对 |
| 三层闸门 | 已落 | `PluginGateTests` **39 条** + `PluginInstallerTests` **22 条**，实测 61 条全通过（`--filter "FullyQualifiedName~PluginGateTests\|FullyQualifiedName~PluginInstallerTests"`） |
| 安装器 | 已落 | 从三个同级文件装到插件目录；装失败的用例逐条断言「目录里没长出东西」 |
| 成功路径 | 已覆盖 | `PluginInstallerTests.用对的私钥签的包能装上并且能列出来`——临时密钥签、临时密钥验，验签走同一份 `Ed25519`，装完去 `ListInstalled()` 找那一行 |
| 打包签名工具 | 已落 | `tools/PluginSigner/`：`newkey` / `pack` / `verify` / `install` / `key` 五个命令；`pack` 打完自验，公钥对不上直接返回 4 |
| 主界面入口 | 已接 | `src/DragonButler.App/MainWindow.xaml.cs:206` `Plugins.PluginPanel.Build(...)`；界面元素 `Plugin_InstallButton` / `Plugin_OpenFolderButton` / `Plugin_RowTitle_<name>` 实测可见 |
| 发布私钥 | 仓库外 | `%USERPROFILE%\.dragon\plugin-release-seed.hex`；`PluginGate.BuiltInPublicKeyHex` 已换成为这把钥匙对应的公钥 |
| 米游社插件本体 | 已落 | `src/DragonButler.Miyoushe.Plugin/`，产物 `plugin-miyoushe-0.1.0.zip`（36,704 B），真装进 `%LocalAppData%\DragonButler\v2\plugins\miyoushe` 并被主程序认出 |

### 装成功那一次的实际输出

```
打好了：
  out\plugin-miyoushe-0.1.0.zip　36,704 B
  包哈希 3dc42fda78f8682b1a303d245f47ed28751c0fee63924be3d9a728561c7df5c6
  入口哈希 d2c046b7369ac92e954bdc3b03ea727d9d9064035c27cf3a2dd5b2b878b81504
✓ 自验通过：主程序会把它装成 miyoushe 0.1.0
```

改一个字节之后：

```
✗ Integrity 没过：包哈希对不上：.sha256 写 3dc42fda78f8…，实际 428ae185da20…。这个包在传输中被改过，不要用。
```

主程序那边认到的，是米游社面板上那一行 `签到由：插件 米游社 0.1.0`——
主程序里没有一行协议代码，这一句是它自己扫插件目录、过三道闸门、在独立加载上下文里建出实例之后读出来的。
