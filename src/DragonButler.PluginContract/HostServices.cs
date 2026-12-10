namespace DragonButler.PluginContract;

/// <summary>
/// 凭证明文的一次性信封。<b>只在主程序与插件之间传递，不落盘、不进日志。</b>
///
/// <para>
/// 为什么必须有一个「带明文的 DTO」：插件要签到就得真的发那个请求，
/// 发请求就得带 cookie。而 <see cref="CredentialHandle"/> 是不透明引用，
/// 插件自己解不开。所以主程序在调用那一刻把明文递过去，调用结束就作废。
/// </para>
///
/// <para>
/// <b>这个类型的存在不改变红线</b>：插件仍然不允许持久化凭证（写文件、写设置、
/// 塞进自己的静态字段留到下一次）。那三条没有运行时拦截器，边界是「这样的包我们不签」。
/// 这里做的事只是让「不持久化」成为唯一可行的用法——每次要用都得重新问主程序要。
/// </para>
/// </summary>
public sealed record MiyousheCredentialEnvelope
{
    /// <summary>cookie 串（<c>cookie_token</c> / <c>ltuid</c> 那一组）。</summary>
    public string Cookie { get; init; } = "";

    /// <summary>stoken。<b>只在需要换 cookie_token 时用。</b>空串表示这份凭证没有 stoken。</summary>
    public string Stoken { get; init; } = "";

    /// <summary>米游社账号的数字 id（stuid）。</summary>
    public string Stuid { get; init; } = "";

    /// <summary>米游社的 mid（bbs uid）。</summary>
    public string Mid { get; init; } = "";

    /// <summary>
    /// 扫码那一次的 device_id。**签到与换 cookie 都必须带同一个**：
    /// 换一个服务端就当成另一台设备，回 403 / -464 / -3503，人看着像「凭证失效」。
    /// </summary>
    public string DeviceId { get; init; } = "";

    /// <summary>展示名。可能是空串——查不到昵称不影响签到。</summary>
    public string Nickname { get; init; } = "";

    /// <summary>这份凭证写下的时刻。插件用它判断「是不是该先换一次」。</summary>
    public DateTimeOffset SavedAt { get; init; }
}

/// <summary>
/// 主程序交给插件的那只手（凭证专用）。
///
/// <para>
/// <b>为什么单独成接口、而不是塞进 <see cref="IMiyoushePlugin"/> 的六个方法里</b>：
/// 六个方法描述的是「插件会做什么」，这个接口描述的是「插件能问主程序要什么」。
/// 两者混在一起，插件作者会以为每个方法都该带一个 host 参数。
/// 分开之后，插件的实现只需要额外声明 <see cref="IHostBound"/>。
/// </para>
/// </summary>
public interface IPluginHostServices
{
    /// <summary>
    /// 按句柄解出凭证明文。<paramref name="handle"/> 是 <see cref="CredentialHandle.None"/>
    /// 或已失效时返回 <c>null</c>——<b>不抛异常</b>，因为「没登录」是正常状态，不是故障。
    /// </summary>
    Task<MiyousheCredentialEnvelope?> OpenCredentialAsync(CredentialHandle handle, CancellationToken ct);

    /// <summary>
    /// 建一条新凭证并返回它的句柄。<b>首次登录的唯一入口</b>——
    /// 没有它，插件扫完码手里只有明文、拿不到句柄，等于换不了账号。
    ///
    /// <para>
    /// 主程序负责把明文写进保险库、分配句柄；插件拿到句柄之后就该把明文丢掉。
    /// </para>
    /// </summary>
    Task<CredentialHandle> CreateCredentialAsync(MiyousheCredentialEnvelope envelope, CancellationToken ct);

    /// <summary>
    /// 把刷新后的凭证写回主程序。stoken 轮换之后必须回写，否则下次要用旧的那份就过期了。
    /// <paramref name="handle"/> 决定写回哪一条。
    /// </summary>
    Task SaveCredentialAsync(CredentialHandle handle, MiyousheCredentialEnvelope envelope, CancellationToken ct);
}

/// <summary>
/// 想拿到 <see cref="IPluginHostServices"/> 的插件实现这个。
///
/// <para>
/// 加载器在造出实例之后、返回给调用方之前调一次 <see cref="Bind"/>。
/// 没实现这个接口的插件照常加载——它们只是不需要凭证。
/// </para>
/// </summary>
public interface IHostBound
{
    /// <summary>装载时调一次。之后宿主一直可用，插件不要自己换掉它。</summary>
    void Bind(IPluginHostServices host);
}
