using System.Net;
using System.Text;
using System.Text.Json;

namespace Miyoushe.Plugin.Protocol;

/// <summary>
/// 米游社扫码登录（v2 / B1，搬自 v1.31 的实测实现）。
///
/// <para>
/// 三条细节是实测踩出来的，改这里之前先读完：
/// </para>
/// <list type="number">
/// <item>createQRLogin 必须带米游社 App 自己的 app_id <c>ddxf5qt290cg</c>。带论坛的
///   <c>bll8iq97uem</c> 或者 1/2/8 一律回 -3005「参数不合法」，看不出是参数错还是接口没了。</item>
/// <item>轮询必须复用<b>创建时那个 device_id</b>。换一个就会被判「换了设备」，回 -3503。</item>
/// <item>扫码页在桌面浏览器里不渲染真二维码（它等用户用手机 App 扫手机那一屏），
///   所以二维码得我们自己画，见 <see cref="QrCode"/>。</item>
/// </list>
///
/// <para>
/// <b>有效期</b>：官方给 3 分钟（180 秒）。本类按 170 秒就判过期——留 10 秒余量，
/// 免得倒计时刚好走到 0 的时候用户正在手机上点确认，回包却already 过期了。
/// </para>
/// </summary>
public static partial class MiyousheQr
{
    /// <summary>米游社 App 的 app_id。别换成论坛那个。</summary>
    public const string AppId = "ddxf5qt290cg";

    /// <summary>二维码有效期（秒），官方口径。</summary>
    public const int LifetimeSeconds = 180;

    /// <summary>本地提前判过期的余量（秒）。</summary>
    public const int SafetyMarginSeconds = 10;

    /// <summary>一次扫码会话。<see cref="DeviceId"/> 必须一直带着，否则轮询被风控挡。</summary>
    public sealed class Session
    {
        public string Ticket { get; init; } = "";
        public string Url { get; init; } = "";
        public string DeviceId { get; init; } = "";
        public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;

        /// <summary>已经过去多少秒。</summary>
        public int ElapsedSeconds => (int)(DateTimeOffset.Now - CreatedAt).TotalSeconds;

        /// <summary>还剩几秒。已经过期返回 0，不返回负数——界面上不显示「-12 秒」。</summary>
        public int RemainingSeconds => Math.Max(0, LifetimeSeconds - SafetyMarginSeconds - ElapsedSeconds);

        /// <summary>本地判过期。</summary>
        public bool Expired => RemainingSeconds <= 0;
    }

    /// <summary>二维码状态。界面上的每一句提示对应这里的一档。</summary>
    public enum QrState
    {
        /// <summary>这轮什么都没问到（网络抖了一下），可以继续轮询。</summary>
        Unknown,

        /// <summary>二维码已经生成，还没人扫。</summary>
        Created,

        /// <summary>扫了，手机上还没点确认。</summary>
        Scanned,

        /// <summary>点了确认，凭据拿到了。</summary>
        Confirmed,

        /// <summary>过期。要么重新发一个，要么让用户手动处理。</summary>
        Expired,

        /// <summary>用户在手机上取消了。</summary>
        Canceled,

        /// <summary>出错了，这一轮到此为止。</summary>
        Failed,
    }

    /// <summary>扫完之后能拿到的东西。字段可能缺——缺哪一样由调用方决定怎么提示。</summary>
    public sealed class ScannedCredential
    {
        public string Stoken { get; init; } = "";
        public string Stuid { get; init; } = "";
        public string Mid { get; init; } = "";
        public string Cookie { get; init; } = "";
        public string Nickname { get; init; } = "";

        /// <summary>扫码时用的 device_id。换 cookie 必须带上同一个，否则服务端看到的是一台新设备。</summary>
        public string DeviceId { get; init; } = "";

        /// <summary>回包里 <c>need_realperson</c> 为真：这个号要先实名才能换 cookie（-464 的原文就指向这里）。</summary>
        public bool NeedRealPerson { get; init; }

        /// <summary>
        /// 回包的结构摘要：只有字段名与「有/无」，没有一个字符的凭证值。
        /// 缺 token 时靠它判断是「名字变了」还是「压根没给」，不必再猜。
        /// </summary>
        public string Diagnostic { get; init; } = "";
    }

    /// <summary>要一个二维码。失败时返回 null + 一句人话。</summary>
    public static async Task<(Session? Session, string Reason)> CreateAsync(CancellationToken token)
    {
        string deviceId = Guid.NewGuid().ToString();
        try
        {
            using var req = new HttpRequestMessage(
                HttpMethod.Post,
                MiyousheEndpoints.QrPassport + "/account/ma-cn-passport/app/createQRLogin");
            req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            Headers(req, deviceId);

            var (status, text) = await MiyousheHttp.SendAsync(req, token).ConfigureAwait(false);
            if (status != HttpStatusCode.OK)
                return (null, $"扫码请求没发出去（HTTP {(int)status}），过一会儿再试。");

            var (code, msg, data) = MiyousheApi.Split(text);
            if (code != 0 || data.ValueKind != JsonValueKind.Object)
                return (null, $"米游社没给二维码（retcode {code}：{Redact.Line(msg)}）。过一会儿再试。");

            string ticket = data.TryGetProperty("ticket", out var t) ? t.GetString() ?? "" : "";
            string url = data.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            if (ticket.Length == 0 || url.Length == 0)
                return (null, "米游社给了空二维码。过一会儿再试。");

            return (new Session { Ticket = ticket, Url = url, DeviceId = deviceId }, "");
        }
        catch (OperationCanceledException)
        {
            return (null, "要二维码的时候超时了。");
        }
        catch (HttpRequestException ex)
        {
            return (null, "连不上米游社：" + Redact.Line(ex.Message));
        }
    }

    /// <summary>问一次「扫了没」。Confirmed 时顺手把 tokens 解析成凭据。</summary>
    public static async Task<(QrState State, ScannedCredential? Credential, string Reason)> PollAsync(
        Session session, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Expired)
            return (QrState.Expired, null, "二维码过期了，重新点一次「扫码登录」。");

        try
        {
            using var req = new HttpRequestMessage(
                HttpMethod.Post,
                MiyousheEndpoints.QrPassport + "/account/ma-cn-passport/app/queryQRLoginStatus");
            req.Content = new StringContent(
                "{\"ticket\":\"" + session.Ticket + "\"}", Encoding.UTF8, "application/json");
            Headers(req, session.DeviceId);

            var (status, text) = await MiyousheHttp.SendAsync(req, token).ConfigureAwait(false);
            if (status != HttpStatusCode.OK)
                return (QrState.Unknown, null, $"查询扫码状态时 HTTP {(int)status}，再试一次。");

            var (code, msg, data) = MiyousheApi.Split(text);

            if (code == -3503)
                return (QrState.Failed, null, "米游社觉得这台设备有点可疑（-3503）。过一会儿重开一次扫码。");

            if (code != 0 || data.ValueKind != JsonValueKind.Object)
                return (QrState.Unknown, null, $"查询扫码状态失败（{code}）：{Redact.Line(msg)}");

            string state = data.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
            switch (state)
            {
                case "Created":
                    return (QrState.Created, null, "");
                case "Scanned":
                    return (QrState.Scanned, null, "扫到了，在手机上点一下确认。");
                case "Confirmed":
                {
                    ScannedCredential? cred = ParseConfirmed(data, session.DeviceId, out string why);
                    if (cred == null) return (QrState.Failed, null, why);

                    // 回包里只有 stoken、没有 cookie_token 是常态（米游社把两件事分开了）。
                    // 这时候拿 stoken 去换一次，换到了就算登录成功——比让用户重新扫一次强。
                    if (cred.Cookie.Length == 0 && cred.Stoken.Length > 0)
                    {
                        ScannedCredential swapped = await SwapCookieAsync(cred, token).ConfigureAwait(false);
                        // 换不到 cookie 是「这次没登上」的一种，不算异常：插件没有写日志的权限，
                        // 诊断串原样留在 ScannedCredential 里，由主程序决定记不记。
                        if (swapped.Cookie.Length == 0)
                        {
                            System.Diagnostics.Debug.WriteLine(
                                "扫码登录没换到 cookie：" + swapped.Diagnostic);
                        }
                        cred = swapped;
                    }

                    return (QrState.Confirmed, cred, "");
                }
                case "Expired":
                    return (QrState.Expired, null, "二维码过期了，重新点一次「扫码登录」。");
                case "Canceled":
                    return (QrState.Canceled, null, "手机上取消了。要登就再点一次。");
                default:
                    return (QrState.Unknown, null, $"没法识别的状态：{Redact.Line(state)}");
            }
        }
        catch (OperationCanceledException)
        {
            return (QrState.Unknown, null, "");
        }
        catch (HttpRequestException ex)
        {
            return (QrState.Unknown, null, "查询失败：" + Redact.Line(ex.Message));
        }
    }
}
