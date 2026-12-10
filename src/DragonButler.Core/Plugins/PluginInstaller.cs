using DragonButler.PluginContract;

namespace DragonButler.Core.Plugins;

/// <summary>
/// 插件安装：从「三个同级文件」到「装进插件目录并可被列出」。
///
/// <para>
/// <b>为什么安装器只认目录不认网址。</b>下载是另一件事——谁下、从哪下、
/// 断了怎么续，都和「这个包能不能信」无关。把两件事搅在一起的结果是：
/// 装失败的包里分不清是网断了还是签不对，而这两件事的处理方式完全不同。
/// 所以这里只吃本地路径，三件东西必须已经躺在同一个目录里：
/// </para>
///
/// <code>
/// plugin-miyoushe-1.0.0.zip
/// plugin-miyoushe-1.0.0.zip.sha256
/// plugin-miyoushe-1.0.0.zip.sig
/// </code>
///
/// <para>
/// <b>装的过程是「先全部验完，再动磁盘」。</b>不是边验边拷——那样任何一个
/// 中途失败都会在插件目录里留半份东西，下次启动被当成「坏插件」反复报错，
/// 用户还得自己去找那个目录删。
/// </para>
/// </summary>
public sealed class PluginInstaller
{
    private readonly string _root;
    private readonly PluginLoader _loader = new();
    private readonly IPluginHostServices? _hostServices;
    private readonly string? _publicKeyHex;

    /// <summary>
    /// 造一个安装器。<paramref name="root"/> 是插件根目录，
    /// 每个插件一个子目录（子目录名 = 清单里的 name）。
    /// </summary>
    public PluginInstaller(string root)
        : this(root, null)
    {
    }

    /// <summary>
    /// 造一个安装器，并且把宿主那只手一起交给插件。
    /// <paramref name="hostServices"/> 为 null 时，要凭证的插件装得上但用不了——
    /// 这是有意的：装与用是两件事，不该因为没登录就连装都装不了。
    /// </summary>
    public PluginInstaller(string root, IPluginHostServices? hostServices)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = root;
        _hostServices = hostServices;
    }

    /// <summary>
    /// 造一个用指定验签公钥的安装器。<b>只给测试与打包自检用</b>——
    /// 产品路径永远走 <see cref="PluginGate.BuiltInPublicKeyHex"/>。
    ///
    /// <para>
    /// 存在的理由：发布私钥不在仓库里，所以「装着装着成功了」这条路在测试里本来没法覆盖，
    /// 只能验「每道闸门都会拒」。有了这个重载，测试可以自己造一对临时密钥，
    /// 把成功路径（验签通过 → 落盘 → 能被列出来 → 能建出实例）整条跑通。
    /// 换公钥的口子只开在构造函数上，装包时用哪把钥匙仍由调用方在造安装器时定，
    /// 装到一半换钥匙是不可能的。
    /// </para>
    /// </summary>
    public PluginInstaller(string root, IPluginHostServices? hostServices, string publicKeyHex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(publicKeyHex);
        _root = root;
        _hostServices = hostServices;
        _publicKeyHex = publicKeyHex;
    }

    /// <summary>
    /// 环境变量：覆盖插件目录。测试靠它把目录指到临时路径，
    /// 否则断言「现在一个都没装」会被开发机上装过的那几个打翻。
    /// </summary>
    public const string RootVariable = "DRAGONBUTLER_PLUGIN_ROOT";

    /// <summary>默认插件根目录：<c>%LocalAppData%\DragonButler\v2\plugins</c>。</summary>
    public static string DefaultRoot
    {
        get
        {
            string? overridden = Environment.GetEnvironmentVariable(RootVariable);
            if (!string.IsNullOrWhiteSpace(overridden)) return overridden;

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DragonButler", "v2", "plugins");
        }
    }

    /// <summary>插件根目录。</summary>
    public string Root => _root;

    /// <summary>
    /// 从一个 zip 路径装。三件套必须同名同目录：
    /// <c>x.zip</c>、<c>x.zip.sha256</c>、<c>x.zip.sig</c>。
    /// </summary>
    public PluginInstallResult InstallFrom(string packagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);

        if (!File.Exists(packagePath))
            return PluginInstallResult.Fail(GateStep.Manifest, $"找不到这个文件：{packagePath}");

        // ── 文件名 → name / version ──
        if (!TryParseAssetName(Path.GetFileName(packagePath), out string name, out string version, out string why))
            return PluginInstallResult.Fail(GateStep.Naming, why);

        // ── 三个同级文件 ──
        string shaPath = packagePath + ".sha256";
        if (!File.Exists(shaPath))
            return PluginInstallResult.Fail(GateStep.Integrity, $"缺 {Path.GetFileName(shaPath)}，没法核对完整性。");

        if (!PluginGate.TryParseSha256File(File.ReadAllText(shaPath), out string expectedSha))
            return PluginInstallResult.Fail(GateStep.Integrity, $"{Path.GetFileName(shaPath)} 里不是一串 SHA-256。");

        string sigPath = packagePath + PluginGate.SignatureSuffix;
        if (!File.Exists(sigPath))
            return PluginInstallResult.Fail(GateStep.Authenticity, $"缺 {Path.GetFileName(sigPath)}，没法验签。");

        byte[] signature = File.ReadAllBytes(sigPath);
        if (signature.Length != Ed25519.SignatureSize)
        {
            return PluginInstallResult.Fail(GateStep.Authenticity,
                $"{Path.GetFileName(sigPath)} 是 {signature.Length} 字节，签名应该是 64 字节。");
        }

        // ── 三层闸门 ──
        byte[] package = File.ReadAllBytes(packagePath);
        PluginLoadResult loaded = _loader.LoadWithKey(
            package, expectedSha, signature, name, version, _publicKeyHex, _hostServices);
        if (!loaded.Loaded)
            return PluginInstallResult.Fail(loaded.Gate.Step, loaded.Gate.Reason, loaded.Manifest);

        // ── 落盘 ──
        // 走到这里三层都过了。先写临时目录，成功之后整体改名换上去：
        // 半份文件永远不会出现在正式目录里。
        string target = Path.Combine(_root, loaded.Manifest!.Name);
        string staging = target + ".installing";

        try
        {
            DeleteDirectoryQuietly(staging);
            Directory.CreateDirectory(staging);

            string zipName = Path.GetFileName(packagePath);
            File.Copy(packagePath, Path.Combine(staging, zipName), overwrite: true);
            File.Copy(shaPath, Path.Combine(staging, Path.GetFileName(shaPath)), overwrite: true);
            File.Copy(sigPath, Path.Combine(staging, Path.GetFileName(sigPath)), overwrite: true);

            // 入口 DLL 单独放一份，装的时候已经验过它的哈希，这里只是把它摆到能加载的位置。
            ExtractEntry(package, loaded.Manifest, staging);

            DeleteDirectoryQuietly(target);
            Directory.Move(staging, target);
        }
        catch (IOException ex)
        {
            DeleteDirectoryQuietly(staging);
            return PluginInstallResult.Fail(GateStep.Isolation,
                $"文件已经验过了，但写不进插件目录：{ex.Message}", loaded.Manifest);
        }
        catch (UnauthorizedAccessException ex)
        {
            DeleteDirectoryQuietly(staging);
            return PluginInstallResult.Fail(GateStep.Isolation,
                $"没有权限写插件目录：{ex.Message}", loaded.Manifest);
        }

        return PluginInstallResult.Ok(loaded.Manifest, target);
    }

    /// <summary>
    /// 列出插件目录里已经装好的插件。坏掉的那几个会带着原因出现在
    /// <see cref="InstalledPlugin.Problem"/> 里，而不是被悄悄跳过——
    /// 「装了但用不了」和「没装」对用户是两件事。
    /// </summary>
    public IReadOnlyList<InstalledPlugin> ListInstalled()
    {
        var found = new List<InstalledPlugin>();
        if (!Directory.Exists(_root)) return found;

        foreach (string dir in Directory.GetDirectories(_root))
        {
            string name = Path.GetFileName(dir);

            // 点开头的是主程序自己的内部目录（下载暂存 .downloads、安装中的 *.installing
            // 也被改写成了点前缀），不是用户装的插件。把它们列出来会变成一行
            // 「装上了但用不了：目录里没有 zip 包」，纯属吓人。
            if (name.StartsWith(".", StringComparison.Ordinal)) continue;
            if (name.EndsWith(".installing", StringComparison.Ordinal)) continue;

            string? zip = Directory.EnumerateFiles(dir, "*.zip").FirstOrDefault();
            if (zip == null)
            {
                found.Add(new InstalledPlugin(name, "", "", null, "目录里没有 zip 包。"));
                continue;
            }

            if (!TryParseAssetName(Path.GetFileName(zip), out string pName, out string pVersion, out string why))
            {
                found.Add(new InstalledPlugin(name, "", "", null, why));
                continue;
            }

            string sigPath = zip + PluginGate.SignatureSuffix;
            string shaPath = zip + ".sha256";
            if (!File.Exists(sigPath) || !File.Exists(shaPath) || !PluginGate.TryParseSha256File(File.ReadAllText(shaPath), out string sha))
            {
                found.Add(new InstalledPlugin(pName, pVersion, dir, null, "缺 .sha256 或 .sig，装的时候不完整。"));
                continue;
            }

            PluginLoadResult result = _loader.LoadWithKey(
                File.ReadAllBytes(zip), sha, File.ReadAllBytes(sigPath), pName, pVersion,
                _publicKeyHex, _hostServices);
            found.Add(new InstalledPlugin(
                result.Manifest?.Name ?? pName,
                result.Manifest?.Version ?? pVersion,
                dir,
                result.Loaded ? result.Plugin : null,
                result.Loaded ? null : result.Gate.Reason));
        }

        return found;
    }

    /// <summary>
    /// 从资产名里拆出名字与版本：<c>plugin-&lt;name&gt;-&lt;ver&gt;.zip</c>。
    /// 名字里允许有连字符，所以<b>从右往左</b>找第一个「像版本号」的段。
    /// </summary>
    public static bool TryParseAssetName(string fileName, out string name, out string version, out string why)
    {
        name = "";
        version = "";
        why = "";

        const string prefix = "plugin-";
        const string suffix = ".zip";

        if (!fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            why = $"文件名要以 {prefix} 开头：plugin-<名字>-<版本>.zip";
            return false;
        }
        if (!fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            why = $"文件名要以 {suffix} 结尾。";
            return false;
        }

        string stem = fileName[prefix.Length..^suffix.Length];
        int cut = stem.LastIndexOf('-');
        if (cut <= 0 || cut == stem.Length - 1)
        {
            why = "文件名里要同时有名字和版本：plugin-<名字>-<版本>.zip";
            return false;
        }

        string maybeVersion = stem[(cut + 1)..];
        if (!char.IsDigit(maybeVersion[0]))
        {
            // 「plugin-x-1.0.0-beta.zip」会落到这里。这条错要说清是「不支持预发布后缀」，
            // 而不是笼统的「命名不对」——否则用户会去改名字，而问题在版本号格式上。
            string head = stem[..cut];
            int prev = head.LastIndexOf('-');
            if (prev > 0 && head[(prev + 1)..].Length > 0 && char.IsDigit(head[prev + 1]))
            {
                why = $"版本号里只允许数字和点，不支持「-{maybeVersion}」这类预发布后缀。";
            }
            else
            {
                why = $"版本号要以数字开头，这里是「{maybeVersion}」。";
            }
            return false;
        }
        if (maybeVersion.Any(c => !char.IsDigit(c) && c != '.'))
        {
            why = $"版本号里只允许数字和点，这里是「{maybeVersion}」。";
            return false;
        }

        name = stem[..cut];
        version = maybeVersion;
        return true;
    }

    private static void ExtractEntry(byte[] package, PluginPackageManifest manifest, string staging)
    {
        using var zip = new System.IO.Compression.ZipArchive(
            new MemoryStream(package, writable: false), System.IO.Compression.ZipArchiveMode.Read);
        System.IO.Compression.ZipArchiveEntry? entry = zip.GetEntry(manifest.EntryAssembly.Replace('\\', '/'));
        if (entry == null) return;

        string target = Path.Combine(staging, Path.GetFileName(manifest.EntryAssembly));
        using Stream source = entry.Open();
        using var file = File.Create(target);
        source.CopyTo(file);
    }

    private static void DeleteDirectoryQuietly(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { /* 删不掉就留着，下一次安装前会再试一次 */ }
        catch (UnauthorizedAccessException) { /* 同上 */ }
    }
}

/// <summary>插件目录里的一个条目。</summary>
/// <param name="Name">清单里的名字；清单坏了就用目录名。</param>
/// <param name="Version">清单里的版本；读不出来就是空串。</param>
/// <param name="Directory">装在哪。</param>
/// <param name="Plugin">装上了就有实例。列清单时不执行插件代码，所以这里通常是 null。</param>
/// <param name="Problem">装上了但用不了的原因。为空表示这一条是好的。</param>
public sealed record InstalledPlugin(
    string Name, string Version, string Directory, IPluginBase? Plugin, string? Problem)
{
    /// <summary>能不能用。界面上据此决定是显示灰字还是给按钮。</summary>
    public bool Usable => Problem == null;
}

/// <summary>装完的结果。失败时 <see cref="Step"/> 指出卡在哪一道。</summary>
public sealed record PluginInstallResult
{
    public bool Installed { get; init; }
    public GateStep Step { get; init; }
    public string Reason { get; init; } = "";
    public PluginPackageManifest? Manifest { get; init; }
    public string Directory { get; init; } = "";

    public static PluginInstallResult Ok(PluginPackageManifest manifest, string directory)
        => new() { Installed = true, Step = GateStep.Isolation, Manifest = manifest, Directory = directory };

    public static PluginInstallResult Fail(GateStep step, string reason, PluginPackageManifest? manifest = null)
        => new() { Installed = false, Step = step, Reason = reason, Manifest = manifest };
}
