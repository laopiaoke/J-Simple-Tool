using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using DragonButler.PluginContract;

namespace DragonButler.Core.Plugins;

/// <summary>
/// 插件加载器：把三层闸门串起来，过了才把 DLL 送进一个独立的
/// <see cref="AssemblyLoadContext"/>。
///
/// <para>
/// <b>隔离在这里意味着什么、不意味着什么。</b>
/// 意味着：插件<b>拿不到</b>主程序的类型（契约包除外）、看不到主程序的静态状态、
/// 卸载时整个 ALC 一起走。不意味着：能拦住恶意代码。同一个进程里的托管代码
/// 想干坏事，ALC 拦不住——真正的边界是「我们只装自己签过名的包」，
/// 也就是第二层闸门。这里负责的是「两个插件的同名依赖不打架」和
/// 「主程序升级不会把插件带崩」。
/// </para>
///
/// <para>
/// <b>ALC 里只共享契约包。</b><see cref="PluginLoadContext.Load"/> 见到
/// <c>DragonButler.PluginContract</c> 时返回 default，请求会回落到默认上下文，
/// 于是插件看到的 <see cref="IMiyoushePlugin"/> 与主程序是同一个类型——
/// 不这么做，<c>is IMiyoushePlugin</c> 永远为 false，插件装上了也用不了。
/// </para>
/// </summary>
public sealed class PluginLoader : IDisposable
{
    private readonly List<PluginLoadContext> _contexts = new();

    /// <summary>
    /// 从 zip 字节装载一个插件。
    ///
    /// <para>
    /// <b>为什么吃字节不吃路径</b>：先落盘再读等于给了一个 DLL 在磁盘上被替换的窗口；
    /// 直接把校验过的字节送进 ALC，校验对象与加载对象是同一份内存。
    /// </para>
    /// </summary>
    /// <param name="package">zip 的原始字节。</param>
    /// <param name="signature">包签名（64 字节）。</param>
    /// <param name="expectedName">文件名里解析出的插件名，必须与清单一致。</param>
    /// <param name="expectedVersion">文件名里解析出的版本，必须与清单一致。</param>
    public PluginLoadResult Load(
        byte[] package, string packageSha256, byte[] signature, string expectedName, string expectedVersion)
        => LoadWithKey(package, packageSha256, signature, expectedName, expectedVersion, null);

    /// <summary>
    /// 同 <see cref="Load"/>，但把宿主那只手一起交过去（<see cref="IHostBound"/> 的插件会拿到它）。
    /// </summary>
    public PluginLoadResult Load(
        byte[] package, string packageSha256, byte[] signature,
        string expectedName, string expectedVersion, IPluginHostServices? hostServices)
        => LoadWithKey(package, packageSha256, signature, expectedName, expectedVersion, null, hostServices);

    /// <summary>
    /// 同 <see cref="Load"/>，但允许换一把验签公钥。
    /// <b>只给测试用</b>：产品路径永远走内置公钥，测试要能塞自己的测试种子，
    /// 否则「验签会拒」这类用例根本没法写——真私钥不在仓库里。
    /// </summary>
    public PluginLoadResult LoadWithKey(
        byte[] package, string packageSha256, byte[] signature,
        string expectedName, string expectedVersion, string? publicKeyHex,
        IPluginHostServices? hostServices = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(signature);

        // ---- 0. 文件名与清单一致 ----
        PluginPackageManifest? manifest;
        byte[] entryBytes;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read);
            ZipArchiveEntry? manifestEntry = zip.GetEntry("manifest.json");
            if (manifestEntry == null)
                return PluginLoadResult.Fail(GateResult.Fail(GateStep.Manifest, "包里没有 manifest.json。"));

            using (var reader = new StreamReader(manifestEntry.Open(), System.Text.Encoding.UTF8))
            {
                manifest = PluginPackageManifest.Parse(reader.ReadToEnd(), out string why);
                if (manifest == null)
                    return PluginLoadResult.Fail(GateResult.Fail(GateStep.Manifest, why));
            }

            if (!string.Equals(manifest.Name, expectedName, StringComparison.Ordinal)
                || !string.Equals(manifest.Version, expectedVersion, StringComparison.Ordinal))
            {
                return PluginLoadResult.Fail(GateResult.Fail(GateStep.Naming,
                    $"文件名写的是 {expectedName}-{expectedVersion}，清单里是 {manifest.Name}-{manifest.Version}。两者必须一致。"));
            }

            ZipArchiveEntry? entry = zip.GetEntry(manifest.EntryAssembly.Replace('\\', '/'));
            if (entry == null)
                return PluginLoadResult.Fail(GateResult.Fail(GateStep.Manifest,
                    $"包里没有清单写的入口程序集：{manifest.EntryAssembly}。"));

            using var ms = new MemoryStream();
            using (var es = entry.Open()) es.CopyTo(ms);
            entryBytes = ms.ToArray();
        }
        catch (InvalidDataException)
        {
            return PluginLoadResult.Fail(GateResult.Fail(GateStep.Manifest, "这个文件不是合法的 zip。"));
        }

        // ---- 1. 完整性 ----
        GateResult integrity = PluginGate.CheckIntegrity(package, packageSha256, manifest);
        if (!integrity.Passed) return PluginLoadResult.Fail(integrity);

        // 入口程序集自身也要对得上，防「zip 里塞了第二个 DLL」
        if (manifest.EntrySha256.Length > 0)
        {
            string actualEntry = PluginGate.Sha256Hex(entryBytes);
            if (!string.Equals(actualEntry, manifest.EntrySha256, StringComparison.Ordinal))
            {
                return PluginLoadResult.Fail(GateResult.Fail(GateStep.Integrity,
                    $"入口程序集哈希对不上：清单写 {PluginGate.Short(manifest.EntrySha256)}，"
                    + $"实际 {PluginGate.Short(actualEntry)}。"));
            }
        }

        // ---- 2. 真实性 ----
        GateResult auth = PluginGate.CheckAuthenticity(
            manifest.Name, manifest.Version, packageSha256, signature, publicKeyHex);
        if (!auth.Passed) return PluginLoadResult.Fail(auth);

        // ---- 3. 契约版本 ----
        GateResult contract = PluginGate.CheckContract(manifest);
        if (!contract.Passed) return PluginLoadResult.Fail(contract);

        // ---- 4. 隔离加载 ----
        var context = new PluginLoadContext(manifest.Name, manifest.EntryAssembly);
        _contexts.Add(context);

        try
        {
            Assembly assembly;
            using (var stream = new MemoryStream(entryBytes, writable: false))
            {
                assembly = context.LoadFromStream(stream);
            }

            Type? entryType = assembly.GetType(manifest.EntryType, throwOnError: false);
            if (entryType == null)
            {
                return PluginLoadResult.Fail(GateResult.Fail(GateStep.Isolation,
                    $"程序集里找不到清单写的类型 {manifest.EntryType}。"));
            }

            if (!typeof(IPluginBase).IsAssignableFrom(entryType))
            {
                return PluginLoadResult.Fail(GateResult.Fail(GateStep.Isolation,
                    $"{manifest.EntryType} 没有实现 IPluginBase。"));
            }

            if (Activator.CreateInstance(entryType) is not IPluginBase instance)
            {
                return PluginLoadResult.Fail(GateResult.Fail(GateStep.Isolation,
                    $"{manifest.EntryType} 建不出来（缺少无参构造函数？）。"));
            }

            // 要凭证的插件在装载时就拿到那只手：之后再给，插件得自己存着，
            // 而「存着」正是我们希望它少做的那件事。
            if (instance is IHostBound bound && hostServices != null)
            {
                try
                {
                    bound.Bind(hostServices);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return PluginLoadResult.Fail(GateResult.Fail(GateStep.Isolation,
                        $"{manifest.EntryType} 接宿主的时候抛了：{ex.Message}"));
                }
            }

            return PluginLoadResult.Ok(instance, manifest, context);
        }
        catch (BadImageFormatException)
        {
            return PluginLoadResult.Fail(GateResult.Fail(GateStep.Isolation,
                "入口程序集不是合法的 .NET 程序集（可能是别的平台编的）。"));
        }
        catch (FileLoadException ex)
        {
            return PluginLoadResult.Fail(GateResult.Fail(GateStep.Isolation,
                "程序集加载被拒：" + ex.Message));
        }
    }

    /// <summary>卸掉所有装过的 ALC。主程序退出时调。</summary>
    public void Dispose()
    {
        foreach (PluginLoadContext context in _contexts) context.Unload();
        _contexts.Clear();
    }
}

/// <summary>
/// 一个插件专用的 <see cref="AssemblyLoadContext"/>。
/// <b>只共享契约包</b>，其余依赖统统在插件自己的目录里找。
/// </summary>
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver? _resolver;

    /// <summary>契约包的程序集名。这一个必须回落到默认上下文。</summary>
    private const string ContractAssembly = "DragonButler.PluginContract";

    public PluginLoadContext(string pluginName, string entryAssemblyPath)
        : base("plugin:" + pluginName, isCollectible: true)
    {
        // 没有磁盘路径就没有 resolver——插件不带私有依赖时这是正常情况。
        if (File.Exists(entryAssemblyPath))
        {
            try { _resolver = new AssemblyDependencyResolver(entryAssemblyPath); }
            catch (InvalidOperationException) { _resolver = null; }
        }
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // 契约包共用主程序那一份，否则类型身份对不上，is IPluginBase 恒为 false。
        if (string.Equals(assemblyName.Name, ContractAssembly, StringComparison.OrdinalIgnoreCase))
            return null;

        string? path = _resolver?.ResolveAssemblyToPath(assemblyName);
        return path != null && File.Exists(path) ? LoadFromAssemblyPath(path) : null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        string? path = _resolver?.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path != null && File.Exists(path) ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
    }
}

/// <summary>装载结果。失败时 <see cref="Gate"/> 带着原因。</summary>
public sealed record PluginLoadResult
{
    /// <summary>装上了就有实例，没装上就是 null。</summary>
    public IPluginBase? Plugin { get; init; }

    /// <summary>装上的那份清单。</summary>
    public PluginPackageManifest? Manifest { get; init; }

    /// <summary>ALC 引用，卸载时要用。</summary>
    public AssemblyLoadContext? Context { get; init; }

    /// <summary>最后一道闸门的结果。装上了就是 <see cref="GateStep.Isolation"/> 通过。</summary>
    public GateResult Gate { get; init; } = GateResult.Fail(GateStep.Manifest, "还没开始装。");

    public bool Loaded => Plugin != null;

    public static PluginLoadResult Ok(IPluginBase plugin, PluginPackageManifest manifest, AssemblyLoadContext context)
        => new()
        {
            Plugin = plugin,
            Manifest = manifest,
            Context = context,
            Gate = GateResult.Pass(GateStep.Isolation),
        };

    public static PluginLoadResult Fail(GateResult gate) => new() { Gate = gate };
}
