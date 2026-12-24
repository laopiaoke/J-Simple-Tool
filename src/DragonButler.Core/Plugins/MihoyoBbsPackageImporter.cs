using System.IO.Compression;

namespace DragonButler.Core.Plugins;

/// <summary>
/// 第三方 MihoyoBBSTools 包的「单独导入」器：整包原样解压，不打散、不改代码。
/// 与 ABGI 的规则一致——压缩包解压后必须能唯一识别出 <c>MihoyoBBSTools</c> 目录。
/// </summary>
public static class MihoyoBbsPackageImporter
{
    private const string RunnerName = ".abgi_mihoyo_account_runner.py";

    /// <summary>默认整包导入目录：%LocalAppData%\DragonButler\v2\tools\MihoyoBBSTools。</summary>
    public static string DefaultPackageDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DragonButler", "v2", "tools", "MihoyoBBSTools");

    /// <summary>
    /// 把原 zip 导入到 destinationRoot\MihoyoBBSTools：
    /// <list type="bullet">
    /// <item>拒绝路径穿越、绝对路径、根目录散文件与多个顶层目录（防打散/混放）。</item>
    /// <item>要求包内自带 main.py、.abgi_mihoyo_account_runner.py 与 venv\python.exe。</item>
    /// <item>只删除包里残留的 logging.log（含他人明文 cookie_token 日志），其余文件一字节不改。</item>
    /// <item>目标目录已存在时先改名备份为 MihoyoBBSTools.bak-时间戳 再替换，不直接覆盖删旧包。</item>
    /// </list>
    /// </summary>
    public static string Import(string zipPath, string? destinationRoot = null)
    {
        if (!File.Exists(zipPath)) throw new FileNotFoundException("找不到 MihoyoBBSTools 压缩包。", zipPath);
        string root = destinationRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DragonButler", "v2", "tools");
        Directory.CreateDirectory(root);

        using var zip = ZipFile.OpenRead(zipPath);
        ValidateTopLevel(zip);

        string staging = Path.Combine(root, ".staging-" + Guid.NewGuid().ToString("N"));
        try
        {
            zip.ExtractToDirectory(staging);
            string pkg = Path.Combine(staging, "MihoyoBBSTools");
            string py = Path.Combine(pkg, "venv", "python.exe");
            if (!File.Exists(Path.Combine(pkg, "main.py")) || !File.Exists(Path.Combine(pkg, RunnerName)) || !File.Exists(py))
                throw new InvalidOperationException("包内容不完整：必须包含 main.py、.abgi_mihoyo_account_runner.py 与 venv\\python.exe，请用完整原包单独导入。");

            string leakedLog = Path.Combine(pkg, "logging.log");
            if (File.Exists(leakedLog)) File.Delete(leakedLog);

            string dest = Path.Combine(root, "MihoyoBBSTools");
            if (Directory.Exists(dest))
            {
                string backup = Path.Combine(root, "MihoyoBBSTools.bak-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
                Directory.Move(dest, backup);
            }
            Directory.Move(pkg, dest);
            return dest;
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                try { Directory.Delete(staging, recursive: true); } catch { }
            }
        }
    }

    private static void ValidateTopLevel(ZipArchive zip)
    {
        var tops = new HashSet<string>(StringComparer.Ordinal);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string rel = (entry.FullName ?? "").Replace('\\', '/');
            if (rel.Length == 0) continue;
            if (rel.StartsWith('/') || rel.Contains(':')) throw new InvalidOperationException($"压缩包含非法路径：{rel}");
            string[] parts = rel.Split('/');
            if (parts.Any(p => p == "..")) throw new InvalidOperationException($"压缩包含越界路径：{rel}");
            if (parts[0] == "__MACOSX") continue;
            tops.Add(parts[0]);
            if (parts.Length == 1 && !rel.EndsWith('/'))
                throw new InvalidOperationException("压缩包根目录有散文件，要求只含一个 MihoyoBBSTools 目录（请用原包单独导入）。");
        }
        if (!tops.SetEquals(new[] { "MihoyoBBSTools" }))
            throw new InvalidOperationException($"压缩包顶层目录无法唯一识别为 MihoyoBBSTools（当前：{string.Join(", ", tops)}）。");
    }
}
