using System.Net;
using System.Net.Http;
using System.Text;

namespace DragonButler.Core.Miyoushe;

/// <summary>
/// 米游社所有网络请求的唯一出口（v2 / B1）。
///
/// <para>
/// <b>它存在的唯一理由是白名单</b>：<see cref="MiyousheEndpoints.IsAllowed"/> 不放行的地址，
/// 在这里当场抛 <see cref="InvalidOperationException"/>，请求根本不会离开这台机器。
/// 把这件事做成一道闸而不是一句约定，是因为「悄悄发出去」这种错误一旦发生，
/// 事后从日志里是看不出来的——它压根不会失败。
/// </para>
///
/// <para>
/// <b>另外两条刻意的选择</b>：<c>AllowAutoRedirect = false</c>（一次跳转就能把请求带去
/// 任意域名，白名单等于白做）；<c>UseCookies = false</c>（cookie 由我们自己拼在头上，
/// 让容器再插一手会出现「你传的和实际发的不是同一份」这种没法查的偏差）。
/// </para>
/// </summary>
public static class MiyousheHttp
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        UseCookies = false,
    })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    /// <summary>请求头里那句 UA。米游社按它判「是不是 App 发的」。</summary>
    public const string UserAgent = "okhttp/4.9.3";

    /// <summary>
    /// 发一次请求。地址不在白名单、或用的是别的域名，直接抛。
    ///
    /// <para>返回值是「状态码 + 正文」，不在这里判成败：网关回 403 和接口回 retcode 10001
    /// 是两种完全不同的失败，上层要分开说人话。</para>
    /// </summary>
    public static async Task<(HttpStatusCode Status, string Body)> SendAsync(
        string url, string? cookie, string? jsonBody, CancellationToken token)
    {
        if (!MiyousheEndpoints.IsAllowed(url))
            throw new InvalidOperationException(
                "这个地址不在米游社白名单里，请求没有发出去：" + Redact.Url(url));

        using var req = new HttpRequestMessage(
            jsonBody == null ? HttpMethod.Get : HttpMethod.Post, url);

        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip");
        if (!string.IsNullOrWhiteSpace(cookie))
            req.Headers.TryAddWithoutValidation("Cookie", cookie);

        if (jsonBody != null)
            req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

        using HttpResponseMessage res = await Client.SendAsync(req, token).ConfigureAwait(false);
        string body = await res.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        return (res.StatusCode, body);
    }

    /// <summary>
    /// 只给「等一次响应」之外什么都不做的场景用（扫码登录那三个接口要自己加头）。
    /// 白名单判据与 <see cref="SendAsync"/> 是同一份。
    /// </summary>
    public static async Task<(HttpStatusCode Status, string Body)> SendAsync(
        HttpRequestMessage request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!MiyousheEndpoints.IsAllowed(request.RequestUri?.ToString()))
            throw new InvalidOperationException(
                "这个地址不在米游社白名单里，请求没有发出去：" + Redact.Url(request.RequestUri?.ToString()));

        using HttpResponseMessage res = await Client.SendAsync(request, token).ConfigureAwait(false);
        string body = await res.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        return (res.StatusCode, body);
    }

    /// <summary>
    /// 「连不连得上」的自检：只发一个 GET 到白名单里的地址，把结果翻成一句话。
    /// 拔网线的时候它返回的是人话，不是 <c>SocketException</c> 的原文。
    /// </summary>
    public static async Task<string> ProbeAsync(CancellationToken token)
    {
        try
        {
            var (status, _) = await SendAsync(MiyousheEndpoints.Bbs + "/", null, null, token)
                .ConfigureAwait(false);
            return status switch
            {
                HttpStatusCode.OK or HttpStatusCode.NotFound or HttpStatusCode.Forbidden
                    => "连得上米游社。",
                _ => $"连得上，但那边回了 {(int)status}。",
            };
        }
        catch (OperationCanceledException)
        {
            return "连米游社超时了。检查一下网络。";
        }
        catch (HttpRequestException ex)
        {
            return Redact.Line("连不上米游社：" + Redact.Url(ex.Message));
        }
    }
}
