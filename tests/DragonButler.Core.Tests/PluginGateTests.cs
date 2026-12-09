using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using DragonButler.Core.Plugins;
using Xunit;
using DragonButler.PluginContract;

namespace DragonButler.Core.Tests;

/// <summary>
/// 插件三层闸门（完整性 → 真实性 → 隔离）。
///
/// <para>
/// <b>测的是「该拒的必须拒」</b>，不是「好包能过」。一条只验 happy path 的
/// 加载闸门测试等于没测——真出事的那一天，出事的一定是被改过的包。
/// 所以这里每条用例都是「少一个字节 / 换一个字段 / 换一把钥匙」，断言拒绝，
/// 并断言拒绝原因指向对的那一道闸门。
/// </para>
///
/// <para>
/// 公钥是 <see cref="PluginGate.BuiltInPublicKeyHex"/> 那把，私钥用 RFC 8032
/// 的测试向量种子现算——它只活在这份测试里，不进产品代码。
/// </para>
/// </summary>
public sealed class PluginGateTests
{
    /// <summary>测试专用种子。产品里的私钥不在这里，也不在仓库任何地方。</summary>
    private static readonly byte[] TestSeed = Convert.FromHexString(
        "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");

    private static readonly byte[] TestPublicKey = Ed25519.PublicKeyFromSeed(TestSeed);

    private static string TestPublicKeyHex => Ed25519.ToHex(TestPublicKey);

    // ───────────────────────── Ed25519 ─────────────────────────

    /// <summary>
    /// RFC 8032 §7.1 第一条测试向量：种子 → 公钥 → 空消息签名，三段逐字节比对。
    /// <b>这条不过，说明曲线运算写错了</b>，后面的闸门测试全是空的。
    /// </summary>
    [Fact]
    public void RFC8032第一组向量逐字节一致()
    {
        byte[] seed = Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
        byte[] expectedPublic = Convert.FromHexString(
            "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
        byte[] expectedSignature = Convert.FromHexString(
            "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b");

        Assert.Equal(expectedPublic, Ed25519.PublicKeyFromSeed(seed));
        Assert.Equal(expectedSignature, Ed25519.Sign(seed, ReadOnlySpan<byte>.Empty));
        Assert.True(Ed25519.Verify(expectedPublic, ReadOnlySpan<byte>.Empty, expectedSignature));
    }

    /// <summary>
    /// 内置公钥必须是 32 字节、合法的 0-9a-f 常量，且<b>不是任何公开测试向量里的那把</b>。
    ///
    /// <para>
    /// 这条是防真事故的：内置公钥曾经直接抄了 RFC 8032 第一组向量的公钥，
    /// 而那个向量的种子是公开在 RFC 文本里的，等于把私钥印在说明书上。
    /// 「用测试向量当生产公钥」这类错误不会让任何测试变红，只会让验签恒真。
    /// </para>
    /// </summary>
    [Fact]
    public void 内置公钥不是任何公开测试向量()
    {
        string builtIn = PluginGate.BuiltInPublicKeyHex;

        Assert.Equal(64, builtIn.Length);
        Assert.All(builtIn, c => Assert.True(
            (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'),
            $"内置公钥里有非法十六进制字符 {c}"));

        Assert.NotEqual(
            "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a",
            builtIn);
        Assert.NotEqual(
            "3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c",
            builtIn);
        Assert.NotEqual(
            "fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025",
            builtIn);

        Assert.Equal(32, Ed25519.FromHex(builtIn)!.Length);
    }

    /// <summary>
    /// 内置公钥与测试种子必须是两把不同的钥匙。这条变红说明有人为了「让测试好过」
    /// 把内置公钥改成了测试种子对应的那把。
    /// </summary>
    [Fact]
    public void 内置公钥与测试种子不是同一对()
    {
        Assert.NotEqual(PluginGate.BuiltInPublicKeyHex, TestPublicKeyHex);
    }
    /// <summary>改消息一个字节，签名必须验不过。</summary>
    [Fact]
    public void 改一个字节之后签名验不过()
    {
        byte[] message = Encoding.UTF8.GetBytes("plugin-A|1.0.0|abc");
        byte[] signature = Ed25519.Sign(TestSeed, message);

        byte[] tampered = (byte[])message.Clone();
        tampered[0] ^= 0x01;

        Assert.True(Ed25519.Verify(TestPublicKey, message, signature));
        Assert.False(Ed25519.Verify(TestPublicKey, tampered, signature));
    }

    /// <summary>换一把公钥，签名必须验不过（不能因为「格式合法」就放行）。</summary>
    [Fact]
    public void 换公钥之后签名验不过()
    {
        byte[] message = Encoding.UTF8.GetBytes("plugin-A|1.0.0|abc");
        byte[] signature = Ed25519.Sign(TestSeed, message);
        byte[] otherKey = Ed25519.PublicKeyFromSeed(SHA256.HashData(TestSeed));

        Assert.False(Ed25519.Verify(otherKey, message, signature));
    }

    /// <summary>长度不对时返回 false，不抛。加载闸门里异常与「验不过」必须同一条路。</summary>
    [Theory]
    [InlineData(31)]
    [InlineData(33)]
    public void 公钥长度不对返回false不抛(int length)
    {
        byte[] signature = new byte[Ed25519.SignatureSize];
        byte[] key = new byte[length];
        Assert.False(Ed25519.Verify(key, ReadOnlySpan<byte>.Empty, signature));
    }

    // ───────────────────────── 第一层：完整性 ─────────────────────────

    [Fact]
    public void 完整性通过时哈希一致()
    {
        byte[] package = Encoding.UTF8.GetBytes("not really a zip");
        string sha = PluginGate.Sha256Hex(package);

        GateResult result = PluginGate.CheckIntegrity(package, sha);

        Assert.True(result.Passed);
        Assert.Equal(GateStep.Integrity, result.Step);
    }

    /// <summary>少一个字节就被拦，且原因里要出现「对不上」这个判据词。</summary>
    [Fact]
    public void 包被改一个字节完整性就红()
    {
        byte[] package = Encoding.UTF8.GetBytes("not really a zip");
        string sha = PluginGate.Sha256Hex(package);

        byte[] tampered = (byte[])package.Clone();
        tampered[^1] ^= 0xFF;

        GateResult result = PluginGate.CheckIntegrity(tampered, sha);

        Assert.False(result.Passed);
        Assert.Equal(GateStep.Integrity, result.Step);
        Assert.Contains("对不上", result.Reason, StringComparison.Ordinal);
    }

    /// <summary>没有 .sha256 文件就没有可比的东西——拒绝，不给默认放行。</summary>
    [Fact]
    public void 没有sha256文件时完整性红()
    {
        GateResult result = PluginGate.CheckIntegrity(new byte[] { 1, 2, 3 }, "");

        Assert.False(result.Passed);
        Assert.Contains("没有 .sha256 文件", result.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// 清单里另写了一份 packageSha256、与外部 .sha256 对不上：
    /// 拒绝。两份说法不一致时，「以哪份为准」本身就是漏洞。
    /// </summary>
    [Fact]
    public void 清单与外部哈希不一致时完整性红()
    {
        byte[] package = Encoding.UTF8.GetBytes("not really a zip");
        string sha = PluginGate.Sha256Hex(package);
        var manifest = new PluginPackageManifest { PackageSha256 = new string('0', 64) };

        GateResult result = PluginGate.CheckIntegrity(package, sha, manifest);

        Assert.False(result.Passed);
        Assert.Contains("不一致", result.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>.sha256</c> 文件的两种写法都要认：
    /// 光秃秃一串哈希，以及 <c>sha256sum</c> 的「哈希 + 空格 + 文件名」。
    /// </summary>
    [Theory]
    [InlineData("deadbeef00000000000000000000000000000000000000000000000000000000")]
    [InlineData("deadbeef00000000000000000000000000000000000000000000000000000000  plugin-miyoushe-1.0.0.zip")]
    public void sha256文件两种写法都能解析(string content)
    {
        Assert.True(PluginGate.TryParseSha256File(content, out string hash));
        Assert.Equal("deadbeef00000000000000000000000000000000000000000000000000000000", hash);
    }

    [Theory]
    [InlineData("")]
    [InlineData("deadbeef")]
    [InlineData("zzzzzzzz00000000000000000000000000000000000000000000000000000000")]
    public void sha256文件格式不对时返回false(string content)
    {
        Assert.False(PluginGate.TryParseSha256File(content, out _));
    }
    // ───────────────────────── 第二层：真实性 ─────────────────────────

    [Fact]
    public void 签名正确时真实性通过()
    {
        byte[] payload = PluginGate.SignaturePayload("miyoushe", "1.0.0", "deadbeef");
        byte[] signature = Ed25519.Sign(TestSeed, payload);

        GateResult result = PluginGate.CheckAuthenticity("miyoushe", "1.0.0", "deadbeef", signature, TestPublicKeyHex);

        Assert.True(result.Passed);
        Assert.Equal(GateStep.Authenticity, result.Step);
    }

    /// <summary>
    /// 打包之后又改了版本号：签名是对旧三段做的，验不过。
    /// <b>这是最容易被忽略的一类篡改</b>——包没变，只是清单里的 version 变了。
    /// </summary>
    [Fact]
    public void 签名之后改版本号真实性就红()
    {
        byte[] payload = PluginGate.SignaturePayload("miyoushe", "1.0.0", "deadbeef");
        byte[] signature = Ed25519.Sign(TestSeed, payload);

        GateResult result = PluginGate.CheckAuthenticity("miyoushe", "9.9.9", "deadbeef", signature, TestPublicKeyHex);

        Assert.False(result.Passed);
        Assert.Equal(GateStep.Authenticity, result.Step);
        Assert.Contains("签名验不过", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void 签名长度不对时真实性红()
    {
        GateResult result = PluginGate.CheckAuthenticity("m", "1", "h", new byte[10], TestPublicKeyHex);

        Assert.False(result.Passed);
        Assert.Contains("64 字节", result.Reason, StringComparison.Ordinal);
    }

    // ───────────────────────── 契约版本 ─────────────────────────

    [Fact]
    public void 契约版本相等才放行()
    {
        var manifest = new PluginPackageManifest { ContractVersion = ContractVersion.Current };
        Assert.True(PluginGate.CheckContract(manifest).Passed);
    }

    [Theory]
    [InlineData("0.9.0")]
    [InlineData("1.0.1")]
    [InlineData("")]
    public void 契约版本不等一律拒绝不做范围兼容(string version)
    {
        var manifest = new PluginPackageManifest { ContractVersion = version };
        GateResult result = PluginGate.CheckContract(manifest);

        Assert.False(result.Passed);
        Assert.Equal(GateStep.Contract, result.Step);
        Assert.Contains("契约版本对不上", result.Reason, StringComparison.Ordinal);
    }

    // ───────────────────────── 清单解析 ─────────────────────────

    [Fact]
    public void 清单字段名大小写不敏感()
    {
        const string json = """
        {
          "Name": "miyoushe",
          "VERSION": "1.0.0",
          "contractVersion": "1.0.0",
          "entryAssembly": "Miyoushe.Plugin.dll",
          "entryType": "Miyoushe.Plugin.MiyoushePlugin",
          "sha256": "ABCDEF",
          "packageSha256": "123456"
        }
        """;

        PluginPackageManifest? manifest = PluginPackageManifest.Parse(json, out string why);

        Assert.Null(why == "" ? null : why);
        Assert.NotNull(manifest);
        Assert.Equal("miyoushe", manifest!.Name);
        Assert.Equal("1.0.0", manifest.Version);
        Assert.Equal("abcdef", manifest.EntrySha256);   // 统一小写，日志与比对不再大小写踩坑
        Assert.Equal("Miyoushe.Plugin.dll", manifest.EntryAssembly);
    }

    [Fact]
    public void 清单不是JSON时返回null并给原因()
    {
        PluginPackageManifest? manifest = PluginPackageManifest.Parse("{ not json", out string why);

        Assert.Null(manifest);
        Assert.Contains("不是合法 JSON", why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"version":"1","entryAssembly":"a.dll","entryType":"T"}""", "缺 name")]
    [InlineData("""{"name":"n","entryAssembly":"a.dll","entryType":"T"}""", "缺 version")]
    [InlineData("""{"name":"n","version":"1","entryType":"T"}""", "缺 entryAssembly")]
    [InlineData("""{"name":"n","version":"1","entryAssembly":"a.dll"}""", "缺 entryType")]
    public void 清单缺必填字段时点名缺哪个(string json, string expected)
    {
        PluginPackageManifest? manifest = PluginPackageManifest.Parse(json, out string why);

        Assert.Null(manifest);
        Assert.Contains(expected, why, StringComparison.Ordinal);
    }

    // ───────────────────────── 端到端：装一个真插件 ─────────────────────────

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

    // ───────────────────────── 辅助 ─────────────────────────

    /// <summary>
    /// 现造一个插件包：<c>manifest.json</c> + 入口 DLL。
    /// <b>包哈希不写进包内</b>（那是自指），由调用方拿 <paramref name="packageSha"/> 去当外部 .sha256。
    /// </summary>
    private static byte[] BuildPackage(
        string name, string version, string assemblyPath, out string packageSha,
        string? contractVersion = null, string? entryShaOverride = null,
        string? entryType = null)
    {
        byte[] dll = File.ReadAllBytes(assemblyPath);
        string entrySha = entryShaOverride ?? PluginGate.Sha256Hex(dll);
        string entryAssembly = Path.GetFileName(assemblyPath);

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry entry = zip.CreateEntry(entryAssembly, CompressionLevel.Fastest);
            using (Stream es = entry.Open()) es.Write(dll, 0, dll.Length);

            ZipArchiveEntry manifestEntry = zip.CreateEntry("manifest.json", CompressionLevel.Fastest);
            using var mw = new StreamWriter(manifestEntry.Open(), new UTF8Encoding(false));
            mw.Write($$"""
            {
              "name": "{{name}}",
              "version": "{{version}}",
              "contractVersion": "{{contractVersion ?? ContractVersion.Current}}",
              "entryAssembly": "{{entryAssembly}}",
              "entryType": "{{entryType ?? typeof(FakePlugin).FullName}}",
              "sha256": "{{entrySha}}"
            }
            """);
        }

        byte[] package = ms.ToArray();
        packageSha = PluginGate.Sha256Hex(package);
        return package;
    }
}

/// <summary>
/// 测试用插件。它<strong>不是</strong>米游社插件——只是最小可装载的实现，
/// 用来证明「闸门放行之后 ALC 里真的能建出实例」。
/// </summary>
public sealed class FakePlugin : IPluginBase
{
    public Guid Id { get; } = Guid.Parse("11111111-2222-3333-4444-555555555555");

    public string Name => "测试插件";

    public string Version => "1.0.0";
}

/// <summary>
/// 要凭证的测试插件：证明「装载时把宿主那只手交过去」这条路真的通了。
///
/// <para>
/// <b>为什么单独一个类而不是让 <see cref="FakePlugin"/> 实现 <see cref="IHostBound"/></b>：
/// 两条路都要有覆盖——不实现 <see cref="IHostBound"/> 的插件必须照常装得上，
/// 否则「我没要凭证」会变成一种装不上的理由。
/// </para>
/// </summary>
public sealed class HostBoundFakePlugin : IPluginBase, IHostBound
{
    public Guid Id { get; } = Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa");

    public string Name => "要凭证的测试插件";

    public string Version => "1.0.0";

    /// <summary>装载时拿到的宿主。没交过来的话这里是 null。</summary>
    public IPluginHostServices? Host { get; private set; }

    /// <summary>被绑定过几次。绑两次说明加载器重复调了。</summary>
    public int BindCount { get; private set; }

    public void Bind(IPluginHostServices host)
    {
        Host = host;
        BindCount++;
    }
}

/// <summary>
/// 什么都不做的宿主。只为证明「宿主真的被交过去了」——
/// 它要能凭据就露馅了：装载测试不该碰真保险库。
/// </summary>
public sealed class NoopHost : IPluginHostServices
{
    public static readonly NoopHost Instance = new();

    public Task<MiyousheCredentialEnvelope?> OpenCredentialAsync(CredentialHandle handle, CancellationToken ct)
        => Task.FromResult<MiyousheCredentialEnvelope?>(null);

    public Task<CredentialHandle> CreateCredentialAsync(MiyousheCredentialEnvelope envelope, CancellationToken ct)
        => Task.FromResult(CredentialHandle.None);

    public Task SaveCredentialAsync(
        CredentialHandle handle, MiyousheCredentialEnvelope envelope, CancellationToken ct) => Task.CompletedTask;
}
