using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using DragonButler.Core.Plugins;
using DragonButler.PluginContract;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 安装器：从「三个同级文件」到「插件目录里多一个能列出来的条目」。
///
/// <para>
/// <b>这里验的是磁盘上的结果，不是返回值。</b>返回值说自己成功了、
/// 目录里却什么都没有，这种 bug 用户看得见、测试看不见——所以每条成功用例
/// 都去 <see cref="PluginInstaller.ListInstalled"/> 里找那一行，
/// 每条失败用例都断言插件目录<b>没长出东西</b>。
/// </para>
///
/// <para>
/// <b>成功路径怎么测</b>：产品内置公钥对应的私钥不在仓库里（也不该在），
/// 所以走 <see cref="PluginInstaller(string, IPluginHostServices?, string)"/>
/// 这个只给测试用的重载——现场造一对临时密钥，用它签、也用它验。
/// 验签那一步走的是同一份 <see cref="Ed25519"/> 实现，所以「签得出来就装得上」
/// 这条链是真的跑通了，不是绕过。
///
/// <para>
/// 剩下那些用例仍然对内置公钥跑：它们的目的是证明每一道闸门都真的会拒，
/// 而「钥匙不对」恰恰是最该被拒的一种。
/// </para>
/// </summary>
public sealed class PluginInstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "jst-plugin-test-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private PluginInstaller NewInstaller() => new(_root);

    // ───────────────────── 资产名解析 ─────────────────────

    [Theory]
    [InlineData("plugin-miyoushe-1.0.0.zip", "miyoushe", "1.0.0")]
    [InlineData("plugin-my-coin-2.3.1.zip", "my-coin", "2.3.1")]
    [InlineData("plugin-a-1.zip", "a", "1")]
    public void 资产名能拆出名字和版本(string fileName, string name, string version)
    {
        Assert.True(PluginInstaller.TryParseAssetName(fileName, out string actualName, out string actualVersion, out _));
        Assert.Equal(name, actualName);
        Assert.Equal(version, actualVersion);
    }

    /// <summary>
    /// 名字里带连字符时从右往左拆。这条如果写成从左往右，
    /// <c>plugin-my-coin-2.3.1.zip</c> 会被拆成「my / coin-2.3.1」。
    /// </summary>
    [Fact]
    public void 名字带连字符时从右往左拆()
    {
        Assert.True(PluginInstaller.TryParseAssetName(
            "plugin-my-coin-2.3.1.zip", out string name, out string version, out _));
        Assert.Equal("my-coin", name);
        Assert.Equal("2.3.1", version);
    }

    [Theory]
    [InlineData("miyoushe-1.0.0.zip", "plugin-")]
    [InlineData("plugin-miyoushe-1.0.0.rar", ".zip")]
    [InlineData("plugin-1.0.0.zip", "同时有名字和版本")]
    [InlineData("plugin-miyoushe-v1.zip", "要以数字开头")]
    [InlineData("plugin-miyoushe-1.0.0-beta.zip", "不支持「-beta」这类预发布后缀")]
    public void 资产名不合规时点名哪里不对(string fileName, string expected)
    {
        Assert.False(PluginInstaller.TryParseAssetName(fileName, out _, out _, out string why));
        Assert.Contains(expected, why, StringComparison.Ordinal);
    }

    // ───────────────────── 缺文件 ─────────────────────

    /// <summary>找不到包：拒绝，且理由是「找不到这个文件」而不是别的。</summary>
    [Fact]
    public void 包不在时拒绝()
    {
        PluginInstallResult r = NewInstaller().InstallFrom(Path.Combine(_root, "plugin-miyoushe-1.0.0.zip"));

        Assert.False(r.Installed);
        Assert.Contains("找不到这个文件", r.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// 有 zip 没 .sha256：拒绝在完整性这一道。
    /// <b>不能因为「没哈希就不检查」放过去</b>——那是把缺件当成通过。
    /// </summary>
    [Fact]
    public void 缺sha256文件时拒在完整性()
    {
        byte[] package = WritePackage("miyoushe", "1.0.0", file: out string path);

        PluginInstallResult r = NewInstaller().InstallFrom(path);

        Assert.False(r.Installed);
        Assert.Equal(GateStep.Integrity, r.Step);
        Assert.Contains(".sha256，没法核对完整性", r.Reason, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_root, "miyoushe")));
        _ = package;
    }

    /// <summary>有 zip、有 .sha256、没 .sig：拒绝在真实性这一道。</summary>
    [Fact]
    public void 缺签名文件时拒在真实性()
    {
        WritePackage("miyoushe", "1.0.0", file: out string path);
        File.WriteAllText(path + ".sha256", PluginGate.Sha256Hex(File.ReadAllBytes(path)));

        PluginInstallResult r = NewInstaller().InstallFrom(path);

        Assert.False(r.Installed);
        Assert.Equal(GateStep.Authenticity, r.Step);
        Assert.False(Directory.Exists(Path.Combine(_root, "miyoushe")));
    }

    /// <summary>签名文件长度不对：拒绝，并写清「应该是 64 字节」。</summary>
    [Fact]
    public void 签名文件长度不对时拒在真实性()
    {
        WritePackage("miyoushe", "1.0.0", file: out string path);
        File.WriteAllText(path + ".sha256", PluginGate.Sha256Hex(File.ReadAllBytes(path)));
        File.WriteAllBytes(path + ".sig", new byte[10]);

        PluginInstallResult r = NewInstaller().InstallFrom(path);

        Assert.False(r.Installed);
        Assert.Equal(GateStep.Authenticity, r.Step);
        Assert.Contains("64 字节", r.Reason, StringComparison.Ordinal);
    }

    /// <summary>.sha256 里不是哈希：拒绝在完整性。</summary>
    [Fact]
    public void sha256文件内容不对时拒在完整性()
    {
        WritePackage("miyoushe", "1.0.0", file: out string path);
        File.WriteAllText(path + ".sha256", "这不是哈希");
        File.WriteAllBytes(path + ".sig", new byte[64]);

        PluginInstallResult r = NewInstaller().InstallFrom(path);

        Assert.False(r.Installed);
        Assert.Equal(GateStep.Integrity, r.Step);
        Assert.Contains("不是一串 SHA-256", r.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// 哈希对、签名是 64 个零：拒在真实性。
    /// <b>这是最要紧的一条</b>——全零签名是最容易「碰上就过」的伪签名。
    /// </summary>
    [Fact]
    public void 全零签名必须被拒()
    {
        WritePackage("miyoushe", "1.0.0", file: out string path);
        File.WriteAllText(path + ".sha256", PluginGate.Sha256Hex(File.ReadAllBytes(path)));
        File.WriteAllBytes(path + ".sig", new byte[64]);

        PluginInstallResult r = NewInstaller().InstallFrom(path);

        Assert.False(r.Installed);
        Assert.Equal(GateStep.Authenticity, r.Step);
        Assert.False(Directory.Exists(Path.Combine(_root, "miyoushe")));
    }

    /// <summary>
    /// 三道全过、签名也对——但私钥不在仓库里，所以这一路在测试里走不到。
    /// 用这个用例把「走不到」这件事钉在测试里：它断言当前**拒**，
    /// 一旦哪天有人为了让安装测试变绿而把验签短路，这条会立刻红。
    /// </summary>
    [Fact]
    public void 没有真私钥时安装必然停在验签()
    {
        WritePackage("miyoushe", "1.0.0", file: out string path);
        File.WriteAllText(path + ".sha256", PluginGate.Sha256Hex(File.ReadAllBytes(path)));
        // 64 字节「看起来像签名」的东西，但不是真的
        File.WriteAllBytes(path + ".sig", SHA256.HashData(Encoding.UTF8.GetBytes("not a signature")));

        PluginInstallResult r = NewInstaller().InstallFrom(path);

        Assert.False(r.Installed);
        Assert.Equal(GateStep.Authenticity, r.Step);
    }

    // ───────────────────── 成功路径（临时密钥） ─────────────────────

    [Fact]
    public void 用对的私钥签的包能装上并且能列出来()
    {
        byte[] seed = Enumerable.Range(1, Ed25519.SeedSize).Select(i => (byte)i).ToArray();
        string publicKeyHex = Ed25519.ToHex(Ed25519.PublicKeyFromSeed(seed));

        byte[] package = WritePackage("okplug", "1.2.3", out string path);
        string sha = PluginGate.Sha256Hex(package);
        File.WriteAllText(path + ".sha256", sha);
        File.WriteAllBytes(
            path + PluginGate.SignatureSuffix,
            Ed25519.Sign(seed, PluginGate.SignaturePayload("okplug", "1.2.3", sha)));

        PluginInstallResult r = new PluginInstaller(_root, null, publicKeyHex).InstallFrom(path);

        // 返回值说成功不算数，磁盘上真的多了一条才算。
        Assert.True(r.Installed, r.Reason);
        Assert.Equal(GateStep.Isolation, r.Step);
        Assert.NotNull(r.Manifest);
        Assert.Equal("okplug", r.Manifest!.Name);
        Assert.Equal("1.2.3", r.Manifest.Version);

        InstalledPlugin row = Assert.Single(new PluginInstaller(_root, null, publicKeyHex).ListInstalled());
        Assert.Equal("okplug", row.Name);
        Assert.True(row.Usable, row.Problem);
        // 不是 Assert.IsType<FakePlugin>：入口程序集被读进独立的 AssemblyLoadContext，
        // 里面那个 FakePlugin 与测试程序集里的这个 FakePlugin 是两个不同的类型身份。
        // 名字与契约接口能对上，就说明「ALC 里真的建出了实例且实现了 IPluginBase」。
        Assert.Equal("FakePlugin", row.Plugin!.GetType().Name);
        Assert.IsAssignableFrom<IPluginBase>(row.Plugin);
        Assert.True(File.Exists(Path.Combine(r.Directory!, "plugin-okplug-1.2.3.zip")));
    }

    [Fact]
    public void 签名之后又改了版本号会被拒()
    {
        // 真实性那道闸门要挡的正是这个：签名只覆盖 name|version|sha，
        // 有人把版本号从 1.0.0 改成 9.9.9 想骗成新版本，签名就对不上了。
        byte[] seed = Enumerable.Range(1, Ed25519.SeedSize).Select(i => (byte)i).ToArray();
        string publicKeyHex = Ed25519.ToHex(Ed25519.PublicKeyFromSeed(seed));

        byte[] package = WritePackage("okplug", "9.9.9", out string path);
        string sha = PluginGate.Sha256Hex(package);
        File.WriteAllText(path + ".sha256", sha);
        File.WriteAllBytes(
            path + PluginGate.SignatureSuffix,
            Ed25519.Sign(seed, PluginGate.SignaturePayload("okplug", "1.0.0", sha)));

        PluginInstallResult r = new PluginInstaller(_root, null, publicKeyHex).InstallFrom(path);

        Assert.False(r.Installed);
        Assert.Equal(GateStep.Authenticity, r.Step);
        Assert.Empty(new PluginInstaller(_root, null, publicKeyHex).ListInstalled());
    }

    /// <summary>
    /// 用带宿主的安装器装一个要凭证的插件，装完那一刻它手上就该有那只手。
    ///
    /// <para>
    /// <b>这条钉的是一个真出过的 bug</b>：主程序构造 <see cref="PluginInstaller"/> 时只传了
    /// root、没传 <see cref="IPluginHostServices"/>，插件装上之后 <c>Host</c> 是 null，
    /// 扫码拿到码也存不下凭证——界面上说「登录好了」，保险库里空的。
    /// 装得上与用得了是两件事，这条用例管后半件。
    /// </para>
    /// </summary>
    [Fact]
    public void 带宿主装进去的插件当场就能拿到宿主()
    {
        byte[] seed = Enumerable.Range(1, Ed25519.SeedSize).Select(i => (byte)i).ToArray();
        string publicKeyHex = Ed25519.ToHex(Ed25519.PublicKeyFromSeed(seed));

        byte[] package = WritePackage(
            "hostplug", "1.0.0", out string path, typeof(HostBoundFakePlugin).FullName);
        string sha = PluginGate.Sha256Hex(package);
        File.WriteAllText(path + ".sha256", sha);
        File.WriteAllBytes(
            path + PluginGate.SignatureSuffix,
            Ed25519.Sign(seed, PluginGate.SignaturePayload("hostplug", "1.0.0", sha)));

        PluginInstallResult r = new PluginInstaller(_root, NoopHost.Instance, publicKeyHex).InstallFrom(path);

        Assert.True(r.Installed, r.Reason);

        InstalledPlugin row = Assert.Single(new PluginInstaller(_root, NoopHost.Instance, publicKeyHex).ListInstalled());
        Assert.True(row.Usable, row.Problem);

        // ALC 里的类型身份与测试程序集里那个不是同一个，所以用反射读属性，不做 IsType。
        object? host = row.Plugin!.GetType().GetProperty("Host")?.GetValue(row.Plugin);
        Assert.Same(NoopHost.Instance, host);
        Assert.Equal(1, row.Plugin.GetType().GetProperty("BindCount")?.GetValue(row.Plugin));
    }

    /// <summary>
    /// 反面：没传宿主时装得上，但那只手是空的。
    /// 「我没要凭证」不该变成装不上的理由，也不该变成「悄悄给了一个没有宿主的实例」。
    /// </summary>
    [Fact]
    public void 不带宿主装进去时插件手上是空的但照样能装()
    {
        byte[] seed = Enumerable.Range(1, Ed25519.SeedSize).Select(i => (byte)i).ToArray();
        string publicKeyHex = Ed25519.ToHex(Ed25519.PublicKeyFromSeed(seed));

        byte[] package = WritePackage(
            "hostplug", "1.0.0", out string path, typeof(HostBoundFakePlugin).FullName);
        string sha = PluginGate.Sha256Hex(package);
        File.WriteAllText(path + ".sha256", sha);
        File.WriteAllBytes(
            path + PluginGate.SignatureSuffix,
            Ed25519.Sign(seed, PluginGate.SignaturePayload("hostplug", "1.0.0", sha)));

        PluginInstallResult r = new PluginInstaller(_root, null, publicKeyHex).InstallFrom(path);

        Assert.True(r.Installed, r.Reason);

        InstalledPlugin row = Assert.Single(new PluginInstaller(_root, null, publicKeyHex).ListInstalled());
        Assert.True(row.Usable, row.Problem);
        Assert.Null(row.Plugin!.GetType().GetProperty("Host")?.GetValue(row.Plugin));
    }

    [Fact]
    public void 用产品内置公钥验临时私钥签的包必须被拒()
    {
        // 这条把「测试重载」与「产品路径」的边界钉住：
        // 不传公钥时用的仍是内置那把，临时钥匙签的东西一装不上。
        byte[] seed = Enumerable.Range(1, Ed25519.SeedSize).Select(i => (byte)i).ToArray();
        byte[] package = WritePackage("okplug", "1.2.3", out string path);
        string sha = PluginGate.Sha256Hex(package);
        File.WriteAllText(path + ".sha256", sha);
        File.WriteAllBytes(
            path + PluginGate.SignatureSuffix,
            Ed25519.Sign(seed, PluginGate.SignaturePayload("okplug", "1.2.3", sha)));

        PluginInstallResult r = NewInstaller().InstallFrom(path);

        Assert.False(r.Installed);
        Assert.Equal(GateStep.Authenticity, r.Step);
    }

    // ───────────────────── 列清单 ─────────────────────

    [Fact]
    public void 目录不存在时列出零条()
    {
        Assert.Empty(NewInstaller().ListInstalled());
    }

    /// <summary>
    /// 目录里有东西但没 zip：列出这一条并带上原因，不是跳过。
    /// 「装了但用不了」与「没装」对用户是两件事。
    /// </summary>
    [Fact]
    public void 空目录会被列出来并带原因()
    {
        Directory.CreateDirectory(Path.Combine(_root, "miyoushe"));

        IReadOnlyList<InstalledPlugin> list = NewInstaller().ListInstalled();

        Assert.Single(list);
        Assert.Equal("miyoushe", list[0].Name);
        Assert.False(list[0].Usable);
        Assert.Contains("没有 zip 包", list[0].Problem!, StringComparison.Ordinal);
    }

    /// <summary>装到一半留下的 <c>.installing</c> 目录不该出现在清单里。</summary>
    [Fact]
    public void 半成品目录不进清单()
    {
        Directory.CreateDirectory(Path.Combine(_root, "miyoushe.installing"));

        Assert.Empty(NewInstaller().ListInstalled());
    }

    /// <summary>
    /// 点开头的内部目录（下载暂存 <c>.downloads</c>）不该被当成插件。
    /// 真机踩过：装完之后界面上多出一行「.downloads　装上了但用不了：目录里没有 zip 包」。
    /// </summary>
    [Fact]
    public void 下载暂存目录不被当成插件()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".downloads", "miyoushe-0.1.0"));

        Assert.Empty(NewInstaller().ListInstalled());
    }

    // ───────────────────── 辅助 ─────────────────────

    /// <summary>在临时目录里造一个包（只有 zip，不带哈希与签名），返回字节并把路径抛出来。</summary>
    private byte[] WritePackage(string name, string version, out string file, string? entryType = null)
    {
        byte[] dll = File.ReadAllBytes(typeof(PluginInstallerTests).Assembly.Location);
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            string entryName = Path.GetFileName(typeof(PluginInstallerTests).Assembly.Location);
            ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Fastest);
            using (Stream es = entry.Open()) es.Write(dll, 0, dll.Length);

            ZipArchiveEntry manifestEntry = zip.CreateEntry("manifest.json", CompressionLevel.Fastest);
            using var mw = new StreamWriter(manifestEntry.Open(), new UTF8Encoding(false));
            mw.Write($$"""
            {
              "name": "{{name}}",
              "version": "{{version}}",
              "contractVersion": "{{ContractVersion.Current}}",
              "entryAssembly": "{{entryName}}",
              "entryType": "{{entryType ?? typeof(FakePlugin).FullName}}",
              "sha256": "{{PluginGate.Sha256Hex(dll)}}"
            }
            """);
        }

        byte[] package = ms.ToArray();
        Directory.CreateDirectory(_root);
        file = Path.Combine(_root, $"plugin-{name}-{version}.zip");
        File.WriteAllBytes(file, package);
        return package;
    }
}
