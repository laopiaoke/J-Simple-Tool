using System.IO;
using System.IO.Compression;
using System.Text;
using DragonButler.Core.Plugins;
using DragonButler.PluginContract;

namespace DragonButler.Core.Tests;

/// <summary>
/// 插件闸门测试的公共物料：测试种子、公钥、以及「现造一个插件包」。
///
/// <para>
/// 原来这些和用例挤在 <c>PluginGateTests.cs</c> 里，那份到 24.3 KB 超过仓库 20 KB 闸门。
/// 按「物料 / 用例」切开，两个用例文件都用 <c>using static</c> 引进来，用例正文一个字没改。
/// </para>
/// </summary>
internal static class PluginTestSupport
{
    /// <summary>测试专用种子。产品里的私钥不在这里，也不在仓库任何地方。</summary>
    internal static readonly byte[] TestSeed = Convert.FromHexString(
        "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");

    internal static readonly byte[] TestPublicKey = Ed25519.PublicKeyFromSeed(TestSeed);

    internal static string TestPublicKeyHex => Ed25519.ToHex(TestPublicKey);
    /// <summary>
    /// 现造一个插件包：<c>manifest.json</c> + 入口 DLL。
    /// <b>包哈希不写进包内</b>（那是自指），由调用方拿 <paramref name="packageSha"/> 去当外部 .sha256。
    /// </summary>
    internal static byte[] BuildPackage(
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
