namespace DragonButler.PluginContract;

/// <summary>
/// 所有插件的最小公约数。主程序只认这一个接口就能把插件列出来、问版本。
/// </summary>
public interface IPluginBase
{
    /// <summary>插件身份。同一个 Id 在同一台机器上只允许装一份。</summary>
    Guid Id { get; }

    /// <summary>给人看的名字，出现在插件列表里。</summary>
    string Name { get; }

    /// <summary>插件自己的版本号，与契约版本无关。</summary>
    string Version { get; }
}

/// <summary>
/// 米游社插件契约（最终版）。
///
/// <para>
/// <b>这条线是给风控变化留的。</b>米游社改接口、换盐、加风控，只需要换插件 DLL，
/// 主程序一行不动。反过来：主程序里出现二维码生成、stoken 换取、DS 签名、
/// 设备指纹、签到接口的任何一行，就是架构违规。
/// </para>
///
/// <para>
/// <b>凭证只经句柄传递。</b>六个方法里没有一个参数或返回值能携带明文凭证——
/// <see cref="CredentialHandle"/> 是不透明引用，真正的值留在主程序的
/// <c>CredentialVault</c> 里。插件想用凭证，只能把句柄原样带回来，
/// 由主程序在调用前解封。这样插件即使被换掉、被打包带走，
/// 也拿不到一份可以离线使用的 cookie。
/// </para>
/// </summary>
public interface IMiyoushePlugin : IPluginBase
{
    /// <summary>
    /// 自述清单。主程序拿到它之后先比对 <see cref="PluginManifest.ContractVersion"/>，
    /// 对不上就拒绝加载，不猜着兼容。
    /// </summary>
    Task<PluginManifest> GetManifestAsync();

    /// <summary>问账号信息（昵称、等级这类展示用字段）。</summary>
    Task<AccountInfo> GetAccountInfoAsync(CredentialHandle handle, CancellationToken ct);

    /// <summary>
    /// 开始一次扫码登录。<b>同步返回</b>一个会话，调用方拿着它轮询。
    ///
    /// <para>
    /// 为什么不是 <c>Task&lt;LoginQrSession&gt;</c>：二维码是「先要票、再等人扫」，
    /// 要票可能要几百毫秒，但「等人扫」是分钟级。把两件事塞进一个 Task 里，
    /// 调用方要么阻塞界面、要么拿不到取消手柄。拆开之后：这个方法只负责要票，
    /// 要不到就抛，要到了立刻返回会话，用户什么时候扫、什么时候取消都由会话管。
    /// </para>
    /// </summary>
    LoginQrSession BeginQrLogin(QrWindowHost host);

    /// <summary>签到。凭证由主程序解封后经句柄引用进出，插件不持有明文。</summary>
    Task<CheckinResult> CheckinAsync(CredentialHandle handle, CancellationToken ct);

    /// <summary>跑一遍报表（当日签到概览、各版块结果）。</summary>
    Task<RunReports> RunReportsAsync(CredentialHandle handle, CancellationToken ct);

    /// <summary>自检：这份插件当前能不能正常工作（网络、接口形状、契约版本）。</summary>
    Task<PluginHealthStatus> GetHealthAsync();
}

/// <summary>
/// 插件清单。<b>包里那份 <c>manifest.json</c> 与它一一对应</b>，
/// 加载前先比对两边的 <see cref="ContractVersion"/> 与 <see cref="Sha256"/>。
/// </summary>
public sealed record PluginManifest
{
    /// <summary>插件名（与 zip 名里的 <c>&lt;name&gt;</c> 一致）。</summary>
    public string Name { get; init; } = "";

    /// <summary>插件版本（与 zip 名里的 <c>&lt;ver&gt;</c> 一致）。</summary>
    public string Version { get; init; } = "";

    /// <summary>
    /// 契约版本。主程序只接受与自身 <see cref="ContractVersion.Current"/> 相等的值。
    /// 大小版本都不做范围兼容——插件是二进制，跨版本的行为差异无法在加载时判定。
    /// </summary>
    public string ContractVersion { get; init; } = "";

    /// <summary>入口程序集文件名（zip 内相对路径）。</summary>
    public string EntryAssembly { get; init; } = "";

    /// <summary>入口类型全名，必须实现 <see cref="IMiyoushePlugin"/>。</summary>
    public string EntryType { get; init; } = "";

    /// <summary>
    /// 入口程序集的 SHA-256（小写十六进制）。与包级 sha256 是两回事：
    /// 包级防传输损坏，这一条防「zip 里被塞了第二个 DLL」。
    /// </summary>
    public string Sha256 { get; init; } = "";
}

/// <summary>契约版本号的唯一出处。改契约时只改这里。</summary>
public static class ContractVersion
{
    /// <summary>当前契约版本。主程序与插件必须完全相等。</summary>
    public const string Current = "1.0.0";
}
