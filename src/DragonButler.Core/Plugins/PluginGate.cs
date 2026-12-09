using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DragonButler.Core.Plugins;

/// <summary>
/// 插件包清单：<c>manifest.json</c> 的内存形态。
///
/// <para>
/// <b>两份清单，一个真相。</b>zip 里有一份文件，DL 里自带一份
/// （<see cref="DragonButler.PluginContract.PluginManifest"/>）。
/// 加载前两份必须逐字段一致——任何一处对不上都说明包被动过，
/// 直接拒绝，不挑「以哪份为准」。
/// </para>
/// </summary>
public sealed class PluginPackageManifest
{
    /// <summary>插件名，与 zip 文件名里的 <c>&lt;name&gt;</c> 必须一致。</summary>
    public string Name { get; init; } = "";

    /// <summary>插件版本，与 zip 文件名里的 <c>&lt;ver&gt;</c> 必须一致。</summary>
    public string Version { get; init; } = "";

    /// <summary>契约版本，必须与主程序的 <see cref="DragonButler.PluginContract.ContractVersion.Current"/> 完全相等。</summary>
    public string ContractVersion { get; init; } = "";

    /// <summary>入口程序集在 zip 内的相对路径（正斜杠）。</summary>
    public string EntryAssembly { get; init; } = "";

    /// <summary>入口类型全名。</summary>
    public string EntryType { get; init; } = "";

    /// <summary>入口程序集的 SHA-256（小写十六进制）。</summary>
    public string EntrySha256 { get; init; } = "";

    /// <summary>整个 zip 的 SHA-256（小写十六进制）。</summary>
    public string PackageSha256 { get; init; } = "";


    /// <summary>
    /// 解析 <c>manifest.json</c>。字段名大小写不敏感；
    /// 解析失败返回 null 并把原因写进 <paramref name="reason"/>。
    /// </summary>
    public static PluginPackageManifest? Parse(string json, out string reason)
    {
        reason = "";
        if (string.IsNullOrWhiteSpace(json))
        {
            reason = "manifest.json 是空的。";
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                reason = "manifest.json 的最外层不是对象。";
                return null;
            }

            // 属性名统一小写建索引，之后所有取值都不再受大小写影响。
            // 不用 JsonSerializer 的 PropertyNameCaseInsensitive 是因为它做的是「别名匹配」，
            // 同一份文件里出现 "name" 和 "Name" 两把键时不会报错，只会静默取其中一个。
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String) continue;
                string key = property.Name.ToLowerInvariant();
                if (fields.ContainsKey(key))
                {
                    reason = $"manifest.json 里 {property.Name} 出现了不止一次。";
                    return null;
                }
                fields[key] = property.Value.GetString() ?? "";
            }

            string Get(string name) => fields.TryGetValue(name, out string? v) ? v : "";

            var manifest = new PluginPackageManifest
            {
                Name = Get("name"),
                Version = Get("version"),
                ContractVersion = Get("contractVersion"),
                EntryAssembly = Get("entryAssembly"),
                EntryType = Get("entryType"),
                EntrySha256 = Get("sha256").ToLowerInvariant(),
                PackageSha256 = Get("packageSha256").ToLowerInvariant(),
            };

            if (manifest.Name.Length == 0) { reason = "manifest.json 缺 name。"; return null; }
            if (manifest.Version.Length == 0) { reason = "manifest.json 缺 version。"; return null; }
            if (manifest.EntryType.Length == 0) { reason = "manifest.json 缺 entryType。"; return null; }
            if (manifest.EntryAssembly.Length == 0) { reason = "manifest.json 缺 entryAssembly。"; return null; }

            return manifest;
        }
        catch (JsonException ex)
        {
            reason = "manifest.json 不是合法 JSON：" + ex.Message;
            return null;
        }
    }


    /// <summary>供诊断用：把清单拼成一行（不含任何凭证，只有哈希与版本）。</summary>
    public string Describe()
        => $"name={Name} version={Version} contract={ContractVersion} entry={EntryType}@"
           + (EntryAssembly.Length == 0 ? "(空)" : EntryAssembly);
}

/// <summary>
/// 三层安全闸门：完整性（SHA-256）→ 真实性（ed25519）→ 隔离（ALC 加载）。
///
/// <para>
/// <b>顺序固定，任一失败即拒绝。</b>先验哈希再验签是有原因的：
/// 哈希便宜、签名贵，而且「包少了一个字节」和「签名者不是我们」是两类事故，
/// 顺序反过来会把后者掩盖成前者。隔离放在最后，因为只有前两关都过了，
/// 那个 DLL 才值得被送进一个 AssemblyLoadContext。
/// </para>
/// </summary>
public static class PluginGate
{
    /// <summary>
    /// 主程序内置的公钥（ed25519，32 字节，十六进制）。
    ///
    /// <para>
    /// <b>私钥不在这个仓库里，任何路径都没有。</b>它由发布方离线保管；
    /// 换公钥 = 换代，需要产品拍板并同步发新包，不是改个常量就能糊过去的事。
    /// </para>
    /// </summary>
    public const string BuiltInPublicKeyHex =
        "8c7923d48939aae7e544e244438628f029747a32aba328f3b99204d9135e190a";

    /// <summary>包级签名文件的扩展名。签名对象是「<c>&lt;name&gt;|&lt;version&gt;|&lt;sha256&gt;</c>」这三段的 UTF-8 拼接。</summary>
    public const string SignatureSuffix = ".sig";

    /// <summary>算一个文件的 SHA-256，返回小写十六进制。</summary>
    public static string Sha256Hex(ReadOnlySpan<byte> bytes)
        => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>算一个流的 SHA-256，返回小写十六进制。不关闭流。</summary>
    public static string Sha256Hex(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>
    /// 签名对象：<c>name|version|sha256</c> 的 UTF-8 字节。
    /// <b>三个字段的顺序与分隔符是契约的一部分</b>，改了签名就全废。
    /// </summary>
    public static byte[] SignaturePayload(string name, string version, string sha256)
        => Encoding.UTF8.GetBytes(name + "|" + version + "|" + sha256.ToLowerInvariant());

    /// <summary>
    /// 第一层：完整性。zip 的实际哈希与<b>外部</b>的 <c>.sha256</c> 文件是否一致。
    ///
    /// <para>
    /// <b>为什么哈希在包外面</b>：哈希写进包内就是自指——改了哈希字段，整包哈希又变，
    /// 永远收敛不到不动点。所以按发布规格，<c>plugin-&lt;name&gt;-&lt;ver&gt;.zip.sha256</c>
    /// 是与 zip 同级的独立文件，签名覆盖的是「name|version|sha256」这三段，
    /// 于是「包 → 哈希 → 签名」是一条单向链，链上任何一环被改都会断。
    /// </para>
    ///
    /// <para>
    /// <b>清单里若也写了 packageSha256，必须与外部的相同</b>——两份对不上说明包被动过，
    /// 不挑谁为准。
    /// </para>
    /// </summary>
    public static GateResult CheckIntegrity(byte[] package, string expectedSha256, PluginPackageManifest? manifest = null)
    {
        ArgumentNullException.ThrowIfNull(package);

        if (string.IsNullOrWhiteSpace(expectedSha256))
            return GateResult.Fail(GateStep.Integrity, "没有 .sha256 文件，没法核对完整性。");

        string actual = Sha256Hex(package);
        if (!string.Equals(actual, expectedSha256.Trim().ToLowerInvariant(), StringComparison.Ordinal))
        {
            return GateResult.Fail(GateStep.Integrity,
                $"包哈希对不上：.sha256 写 {Short(expectedSha256)}，实际 {Short(actual)}。这个包在传输中被改过，不要用。");
        }

        if (manifest is { PackageSha256.Length: > 0 }
            && !string.Equals(manifest.PackageSha256, actual, StringComparison.Ordinal))
        {
            return GateResult.Fail(GateStep.Integrity,
                $"清单里的 packageSha256（{Short(manifest.PackageSha256)}）与包的实际哈希（{Short(actual)}）不一致。");
        }

        return GateResult.Pass(GateStep.Integrity);
    }

    /// <summary>
    /// 解析 <c>.sha256</c> 文件。接受两种写法：
    /// 只有一串十六进制（我们的格式），或 <c>sha256sum</c> 的「哈希 + 两个空格 + 文件名」。
    /// </summary>
    public static bool TryParseSha256File(string content, out string hash)
    {
        hash = "";
        if (string.IsNullOrWhiteSpace(content)) return false;

        string first = content.Trim().Split('\n')[0].Trim();
        int space = first.IndexOf(' ', StringComparison.Ordinal);
        if (space > 0) first = first[..space];
        first = first.Trim().ToLowerInvariant();

        if (first.Length != 64) return false;
        if (!first.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;

        hash = first;
        return true;
    }

    /// <summary>
    /// 第二层：真实性。ed25519 验签，公钥默认用内置的那把。
    /// </summary>
    public static GateResult CheckAuthenticity(
        string name, string version, string sha256, byte[] signature, string? publicKeyHex = null)
    {
        ArgumentNullException.ThrowIfNull(signature);

        byte[]? publicKey = Ed25519.FromHex(publicKeyHex ?? BuiltInPublicKeyHex);
        if (publicKey == null || publicKey.Length != Ed25519.PublicKeySize)
            return GateResult.Fail(GateStep.Authenticity, "内置公钥坏了（不是 32 字节的十六进制），这版主程序不能装插件。");

        if (signature.Length != Ed25519.SignatureSize)
            return GateResult.Fail(GateStep.Authenticity,
                $"签名文件长度不对：期望 64 字节，实际 {signature.Length} 字节。");

        byte[] payload = SignaturePayload(name, version, sha256);
        if (!Ed25519.Verify(publicKey, payload, signature))
        {
            return GateResult.Fail(GateStep.Authenticity,
                "签名验不过。包可能是别人重新打的，或者清单里的 name/version/hash 被改过。");
        }
        return GateResult.Pass(GateStep.Authenticity);
    }

    /// <summary>契约版本比对。相等才放行，不做范围兼容。</summary>
    public static GateResult CheckContract(PluginPackageManifest manifest, string? expected = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        string want = expected ?? DragonButler.PluginContract.ContractVersion.Current;

        if (!string.Equals(manifest.ContractVersion, want, StringComparison.Ordinal))
        {
            return GateResult.Fail(GateStep.Contract,
                $"契约版本对不上：插件要 {Or(manifest.ContractVersion)}，主程序是 {want}。"
                + "换一版插件，或者升级主程序。");
        }
        return GateResult.Pass(GateStep.Contract);
    }

    private static string Or(string s) => s.Length == 0 ? "(空)" : s;

    /// <summary>哈希前 12 位。日志与报错里只报这个，够定位、不够伪造。</summary>
    public static string Short(string hash)
        => hash.Length <= 12 ? hash : hash[..12] + "…";
}

/// <summary>闸门走到哪一步。</summary>
public enum GateStep
{
    /// <summary>文件名与清单一致性。</summary>
    Naming,

    /// <summary>清单本身能不能读。</summary>
    Manifest,

    /// <summary>SHA-256。</summary>
    Integrity,

    /// <summary>ed25519。</summary>
    Authenticity,

    /// <summary>契约版本。</summary>
    Contract,

    /// <summary>ALC 隔离加载。</summary>
    Isolation,
}

/// <summary>一道闸门的结果。失败时 <see cref="Reason"/> 必须是一句人话。</summary>
public sealed record GateResult
{
    public bool Passed { get; init; }

    public GateStep Step { get; init; }

    /// <summary>失败原因。<b>直接展示给用户</b>，不要翻译、不要加前缀。</summary>
    public string Reason { get; init; } = "";

    public static GateResult Pass(GateStep step) => new() { Passed = true, Step = step };

    public static GateResult Fail(GateStep step, string reason)
        => new() { Passed = false, Step = step, Reason = reason };
}
