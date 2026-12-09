using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using DragonButler.Core.Plugins;
using DragonButler.PluginContract;
using Xunit;
using static DragonButler.Core.Tests.PluginTestSupport;

namespace DragonButler.Core.Tests;

/// <summary>
/// 插件三层闸门的端到端用例：打一个真包、算哈希、签名、过闸门、ALC 装载、拿到实例。
///
/// <para>
/// 从 <c>PluginGateTests.cs</c> 切出来的——那份到 24.3 KB 超过仓库 20 KB 闸门。
/// 切法是「单层断言」与「串起来跑」分开：上面那份证明每一层会拒，
/// 本文件证明它们<b>合起来能放行</b>。两条缺一条，闸门都算没验过。
/// </para>
/// </summary>
public sealed class PluginEndToEndTests
{    // ───────────────────────── 端到端：装一个真插件 ─────────────────────────

    /// <summary>
    /// 打进 zip、算哈希、签名、过闸门、ALC 装载、拿到实例。
    /// <b>这条是「三层闸门串起来真的能装」的唯一证明</b>；
    /// 上面那些单层断言只证明每一层会拒，不证明它们能合起来放行。
    /// </summary>
    [Fact]
    public void 合法插件包能过三层闸门并拿到实例()
    {
        byte[] package = BuildPackage("miyoushe", "1.0.0", typeof(FakePlugin).Assembly.Location, out string sha);
        byte[] signature = Ed25519.Sign(TestSeed, PluginGate.SignaturePayload("miyoushe", "1.0.0", sha));

        using var loader = new PluginLoader();
        PluginLoadResult result = loader.LoadWithKey(
            package, sha, signature, "miyoushe", "1.0.0", TestPublicKeyHex);

        Assert.True(result.Loaded, result.Gate.Reason);
        Assert.NotNull(result.Plugin);
        Assert.Equal("miyoushe", result.Manifest!.Name);
        Assert.Equal(GateStep.Isolation, result.Gate.Step);
    }

    /// <summary>
    /// 要凭证的插件：装载那一刻就得拿到宿主那只手。
    ///
    /// <para>
    /// <b>为什么必须在装载时给、而不是事后调一个 setter</b>：事后给意味着插件要自己
    /// 存着「我还欠一个 host」，那段状态就是插件写 bug 的源头。装载器手上已经有宿主了，
    /// 交过去是顺手的事。
    /// </para>
    /// </summary>
    [Fact]
    public void 要凭证的插件装载时就拿到宿主()
    {
        byte[] package = BuildPackage("miyoushe", "1.0.0", typeof(FakePlugin).Assembly.Location, out string sha,
            entryType: typeof(HostBoundFakePlugin).FullName);
        byte[] signature = Ed25519.Sign(TestSeed, PluginGate.SignaturePayload("miyoushe", "1.0.0", sha));

        using var loader = new PluginLoader();
        PluginLoadResult result = loader.LoadWithKey(
            package, sha, signature, "miyoushe", "1.0.0", TestPublicKeyHex,
            hostServices: NoopHost.Instance);

        Assert.True(result.Loaded, result.Gate.Reason);
        Assert.NotNull(result.Plugin);

        // 实例是 ALC 里那份程序集建出来的，类型身份跟测试里的 HostBoundFakePlugin 不是同一个
        // （只有契约程序集是共享的）。所以按名字认，宿主按共享接口认。
        Type type = result.Plugin!.GetType();
        Assert.Equal(typeof(HostBoundFakePlugin).FullName, type.FullName);

        object? host = type.GetProperty("Host")?.GetValue(result.Plugin);
        Assert.Same(NoopHost.Instance, host);
        Assert.Equal(1, type.GetProperty("BindCount")?.GetValue(result.Plugin));
    }

    /// <summary>
    /// 不要凭证的插件：不给宿主也照常装上。
    /// <b>这条守的是「我没要凭证」不能变成装不上的理由。</b>
    /// </summary>
    [Fact]
    public void 不要凭证的插件不传宿主也能装()
    {
        byte[] package = BuildPackage("miyoushe", "1.0.0", typeof(FakePlugin).Assembly.Location, out string sha);
        byte[] signature = Ed25519.Sign(TestSeed, PluginGate.SignaturePayload("miyoushe", "1.0.0", sha));

        using var loader = new PluginLoader();
        PluginLoadResult result = loader.LoadWithKey(
            package, sha, signature, "miyoushe", "1.0.0", TestPublicKeyHex);

        Assert.True(result.Loaded, result.Gate.Reason);
        Assert.Equal(typeof(FakePlugin).FullName, result.Plugin!.GetType().FullName);
    }

    /// <summary>签名用另一把钥匙签的：拒，且拒绝点必须是第二层，不是第一层。</summary>
    [Fact]
    public void 签名不对时拒在真实性这一层()
    {
        byte[] package = BuildPackage("miyoushe", "1.0.0", typeof(FakePlugin).Assembly.Location, out string sha);
        byte[] wrong = Ed25519.Sign(SHA256.HashData(TestSeed), PluginGate.SignaturePayload("miyoushe", "1.0.0", sha));

        using var loader = new PluginLoader();
        PluginLoadResult result = loader.LoadWithKey(package, sha, wrong, "miyoushe", "1.0.0", TestPublicKeyHex);

        Assert.False(result.Loaded);
        Assert.Equal(GateStep.Authenticity, result.Gate.Step);
    }

    /// <summary>拿产品内置公钥去验测试种子签的包：必须拒。两把钥匙不是同一把。</summary>
    [Fact]
    public void 换钥匙签的包用内置公钥验不过()
    {
        byte[] package = BuildPackage("miyoushe", "1.0.0", typeof(FakePlugin).Assembly.Location, out string sha);
        byte[] signature = Ed25519.Sign(TestSeed, PluginGate.SignaturePayload("miyoushe", "1.0.0", sha));

        using var loader = new PluginLoader();
        PluginLoadResult result = loader.Load(package, sha, signature, "miyoushe", "1.0.0");

        Assert.False(result.Loaded);
        Assert.Equal(GateStep.Authenticity, result.Gate.Step);
    }

    /// <summary>文件名里的版本与清单不一致：拒绝，并点名两边各是什么。</summary>
    [Fact]
    public void 文件名与清单不一致时拒绝()
    {
        byte[] package = BuildPackage("miyoushe", "1.0.0", typeof(FakePlugin).Assembly.Location, out string sha);
        byte[] signature = Ed25519.Sign(TestSeed, PluginGate.SignaturePayload("miyoushe", "1.0.0", sha));

        using var loader = new PluginLoader();
        PluginLoadResult result = loader.LoadWithKey(package, sha, signature, "miyoushe", "2.0.0", TestPublicKeyHex);

        Assert.False(result.Loaded);
        Assert.Equal(GateStep.Naming, result.Gate.Step);
        Assert.Contains("两者必须一致", result.Gate.Reason, StringComparison.Ordinal);
    }

    /// <summary>契约版本被改成别的：拒，且拒绝点是契约那一道，不是哈希也不是签名。</summary>
    [Fact]
    public void 契约版本不符时拒在契约这一层()
    {
        byte[] package = BuildPackage("miyoushe", "1.0.0", typeof(FakePlugin).Assembly.Location, out string sha,
            contractVersion: "0.0.1");
        byte[] signature = Ed25519.Sign(TestSeed, PluginGate.SignaturePayload("miyoushe", "1.0.0", sha));

        using var loader = new PluginLoader();
        PluginLoadResult result = loader.LoadWithKey(package, sha, signature, "miyoushe", "1.0.0", TestPublicKeyHex);

        Assert.False(result.Loaded);
        Assert.Equal(GateStep.Contract, result.Gate.Step);
        Assert.Contains("契约版本对不上", result.Gate.Reason, StringComparison.Ordinal);
    }

    /// <summary>包坏了（不是 zip）：拒绝，不抛。</summary>
    [Fact]
    public void 不是zip时拒绝不抛()
    {
        using var loader = new PluginLoader();
        PluginLoadResult result = loader.LoadWithKey(
            Encoding.UTF8.GetBytes("plain text"), PluginGate.Sha256Hex(Encoding.UTF8.GetBytes("plain text")),
            new byte[64], "miyoushe", "1.0.0", TestPublicKeyHex);

        Assert.False(result.Loaded);
        Assert.Equal(GateStep.Manifest, result.Gate.Step);
        Assert.Contains("不是合法的 zip", result.Gate.Reason, StringComparison.Ordinal);
    }

    /// <summary>包里没有 manifest.json：拒绝。</summary>
    [Fact]
    public void 缺清单时拒绝()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry entry = zip.CreateEntry("readme.txt");
            using var w = new StreamWriter(entry.Open(), Encoding.UTF8);
            w.Write("这个包里什么都没有。");
        }

        byte[] package = ms.ToArray();
        using var loader = new PluginLoader();
        PluginLoadResult result = loader.LoadWithKey(
            package, PluginGate.Sha256Hex(package), new byte[64], "miyoushe", "1.0.0", TestPublicKeyHex);

        Assert.False(result.Loaded);
        Assert.Contains("没有 manifest.json", result.Gate.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// zip 内的 DLL 被换过、但清单里的 sha256 还是老值：拒绝。
    /// <b>这条防的是「包里塞第二个 DLL」和「改 DLL 不改清单」。</b>
    /// </summary>
    [Fact]
    public void 入口程序集被换过时拒绝()
    {
        byte[] package = BuildPackage("miyoushe", "1.0.0", typeof(FakePlugin).Assembly.Location, out string sha,
            entryShaOverride: new string('a', 64));
        byte[] signature = Ed25519.Sign(TestSeed, PluginGate.SignaturePayload("miyoushe", "1.0.0", sha));

        using var loader = new PluginLoader();
        PluginLoadResult result = loader.LoadWithKey(package, sha, signature, "miyoushe", "1.0.0", TestPublicKeyHex);

        Assert.False(result.Loaded);
        Assert.Equal(GateStep.Integrity, result.Gate.Step);
        Assert.Contains("入口程序集哈希对不上", result.Gate.Reason, StringComparison.Ordinal);
    }

}
