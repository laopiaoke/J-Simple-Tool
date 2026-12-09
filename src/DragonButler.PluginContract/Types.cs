namespace DragonButler.PluginContract;

/// <summary>
/// 凭证句柄。<b>不透明引用，不携带任何明文。</b>
///
/// <para>
/// 插件拿到它、原样带回来，就是全部用法。它<b>不是</b> cookie 字符串，
/// <b>不能</b>被序列化、被写进文件、被拼进 URL。真正的值留在主程序侧的
/// 保险库里，按 <see cref="Id"/> 取。
/// </para>
///
/// <para>
/// <b>为什么用 <see cref="Guid"/> 而不是字符串 key</b>：字符串 key 会被插件
/// 顺手拼进日志或当成 id 用，Guid 一眼就知道「这是内部引用，别打出去」。
/// 而且 Guid 猜不出来，插件没法遍历别人的句柄。
/// </para>
/// </summary>
public sealed record CredentialHandle
{
    /// <summary>保险库里的引用。插件只负责原样带回，不解释它。</summary>
    public Guid Id { get; init; }

    /// <summary>这份凭证属于哪个账号的展示名（不含任何凭证值）。</summary>
    public string AccountLabel { get; init; } = "";

    /// <summary>空句柄：还没登录时用它，方法应当直接返回「没登录」而不是抛。</summary>
    public static CredentialHandle None { get; } = new();
}

/// <summary>
/// 二维码展示宿主。<b>插件把码画出来，主程序决定画在哪。</b>
///
/// <para>
/// 插件不持有 WPF 类型，所以这里传的是「一张图的字节 + 一句提示」，
/// 由主程序负责渲染成窗口。这样插件包不需要引 WPF，
/// 也不会因为主程序换 UI 框架而被迫重编译。
/// </para>
/// </summary>
public sealed class QrWindowHost
{
    /// <summary>把二维码矩阵/图片交给宿主显示。重复调用即刷新。</summary>
    public Action<QrImage>? Show { get; init; }

    /// <summary>更新一行状态文字（「已经扫到了，在手机上点确认」这类）。</summary>
    public Action<string>? SetStatus { get; init; }

    /// <summary>扫码完成或失败后，让宿主关掉这个窗。</summary>
    public Action? Close { get; init; }
}

/// <summary>一张待显示的二维码。PNG 字节流，宿主自己解码。</summary>
public sealed record QrImage
{
    /// <summary>PNG 字节。不落盘、不进日志。</summary>
    public byte[] Png { get; init; } = Array.Empty<byte>();

    /// <summary>边长（像素），仅供宿主布局参考。</summary>
    public int PixelSize { get; init; }
}

/// <summary>一次扫码会话。插件返回它，调用方按自己的节奏轮询。</summary>
public abstract class LoginQrSession : IDisposable
{
    /// <summary>
    /// 问一次「扫了没」。<b>这个方法不阻塞等人扫</b>——没扫就返回
    /// <see cref="QrLoginState.Waiting"/>，调用方自己决定隔多久再问。
    /// </summary>
    public abstract Task<QrPollResult> PollAsync(CancellationToken ct);

    /// <summary>
    /// 还有多少秒失效。0 表示已经过期。宿主用它画倒计时，
    /// <b>不要</b>自己按「生成时刻 + 180 秒」算——插件才知道真实口径。
    /// </summary>
    public abstract int RemainingSeconds { get; }

    /// <summary>放弃这次扫码。宿主关窗时调用。</summary>
    public abstract void Dispose();
}

/// <summary>轮询结果。</summary>
public sealed record QrPollResult
{
    public QrLoginState State { get; init; } = QrLoginState.Waiting;

    /// <summary>登录成功时带回来的凭证句柄（已由插件侧换好，主程序保管）。</summary>
    public CredentialHandle? Handle { get; init; }

    /// <summary>给人看的一句话。失败时必须有；成功时可以为空。</summary>
    public string Message { get; init; } = "";
}

/// <summary>扫码状态。界面上的每一句提示对应这里的一档。</summary>
public enum QrLoginState
{
    /// <summary>码已出，还没人扫。</summary>
    Waiting,

    /// <summary>扫到了，等手机上点确认。</summary>
    Scanned,

    /// <summary>确认了，凭证拿到了。</summary>
    Confirmed,

    /// <summary>过期了，得重新要一张。</summary>
    Expired,

    /// <summary>用户在手机上取消了。</summary>
    Canceled,

    /// <summary>出错了，这一轮到此为止。</summary>
    Failed,
}

/// <summary>账号信息（展示用）。</summary>
public sealed record AccountInfo
{
    public string Nickname { get; init; } = "";
    public string Uid { get; init; } = "";
    public int Level { get; init; }
}

/// <summary>签到结果。</summary>
public sealed record CheckinResult
{
    /// <summary>这一轮签到是否成功。部分成功也算 false，明细在 <see cref="Details"/>。</summary>
    public bool Success { get; init; }

    /// <summary>签到成功的版块数。</summary>
    public int SignedSections { get; init; }

    /// <summary>一共几个版块。</summary>
    public int TotalSections { get; init; }

    /// <summary>拿到了多少米游币。</summary>
    public int Coins { get; init; }

    /// <summary>逐版块明细，一行一句人话。</summary>
    public IReadOnlyList<string> Details { get; init; } = Array.Empty<string>();
}

/// <summary>报表集合。</summary>
public sealed record RunReports
{
    /// <summary>当日签到概览。</summary>
    public CheckinResult? Today { get; init; }

    /// <summary>每个版块一行。</summary>
    public IReadOnlyList<string> Sections { get; init; } = Array.Empty<string>();
}

/// <summary>插件健康状态。</summary>
public sealed record PluginHealthStatus
{
    public bool Healthy { get; init; }

    /// <summary>不健康时的一句话原因。健康时为空。</summary>
    public string Reason { get; init; } = "";

    /// <summary>插件自报的接口形状探测结果（哪个接口通了、哪个变了）。</summary>
    public IReadOnlyList<string> Probes { get; init; } = Array.Empty<string>();
}

/// <summary>
/// 插件抛出的、需要原样展示给用户的错误。
/// 主程序不吞它、不改写它，只把 <see cref="Exception.Message"/> 显示出来。
/// </summary>
public class PluginException : Exception
{
    public PluginException(string message) : base(message)
    {
    }

    public PluginException(string message, Exception inner) : base(message, inner)
    {
    }
}
