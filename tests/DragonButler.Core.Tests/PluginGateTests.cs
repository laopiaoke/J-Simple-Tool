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

}
