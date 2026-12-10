using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Miyoushe.Plugin.Protocol;

/// <summary>
/// 用 stoken 换 cookie_token 的 passport 端点族（v2 / B1，实验 A）。
///
/// <para>
/// <b>为什么另起一套而不改 <see cref="MiyousheApi.RefreshCookieTokenAsync"/></b>：
/// 那条老路打的是 <c>api-takumi.mihoyo.com/auth/api/getCookieAccountInfoBySToken</c>，
/// 2026-12-10 真机六种键形状 × 五个版本号清一色回 <c>-464</c>。参考实现（两个 MIT 仓库
/// 完全一致）用的是另一族端点 <c>passport-api.mihoyo.com/account/ma-cn-session/app/exchange</c>，
/// 请求形态也不同：POST + 紧凑 JSON + 另一把盐 + 字符串 nonce。这是三条差异叠在一起，
/// 所以单独一处实现、单独一次请求，好让「换端点」这**一个变量**能被单独判读。
/// </para>
///
/// <para>
/// <b>与老实现的四处差别</b>（都是参考实现里写死的，不是我们猜的）：
/// ① 端点 <c>passport-api.mihoyo.com</c>，不是 <c>api-takumi</c>；
/// ② 盐 <c>JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS</c>，不是签到那把；
/// ③ <c>r</c> 是 6 位小写字母数字<b>字符串</b>——注意这和 <c>DsAccount()</c> 的整数形态相反，
///    别照搬；
/// ④ body 是 POST 的紧凑 JSON，且<b>必须与签名用的字节完全一致</b>（字段顺序、空白都不能变）。
/// </para>
///
/// <para>
/// <b>红线</b>：这里不持久化任何凭证。方法只把换到的 <c>cookie_token</c> 交回给调用方，
/// 入库由主程序侧的 <c>CredentialHandle</c> / 保险库做（插件不许自己写盘）。
/// 另外不打响应里的 token 字段——调用方只该记 <c>retcode</c> 与 <c>message</c>。
/// </para>
/// </summary>
public static class MiyoushePassportExchange
{
    /// <summary>换票端点。stoken → cookie_token（<c>dst_token_type=4</c>）。</summary>
    public const string ExchangeUrl =
        "https://passport-api.mihoyo.com/account/ma-cn-session/app/exchange";

    /// <summary>passport 那套盐。与 <see cref="MiyousheDs.SaltApp"/> / <see cref="MiyousheDs.SaltBbs"/> 都不是同一把。</summary>
    public const string PassportSalt = "JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS";

    /// <summary>App 身份。参考实现里 <c>VERIFY_KEY == APP_ID</c>，就是这个值。</summary>
    public const string AppId = "bll8iq97cem8";

    /// <summary>参考实现钉的版本号。实验 A 只换端点，版本这一维跟着参考走、单独记录。</summary>
    public const string AppVersion = "2.117.0";

    /// <summary>账号接口版本（<c>x-rpc-account_version</c> / <c>x-rpc-sdk_version</c>）。</summary>
    public const string AccountVersion = "2.44.0";

    /// <summary>目标票种：2 = ltoken，4 = cookie_token。</summary>
    public const int DstCookieToken = 4;

    /// <summary>来源票种：1 = stoken。</summary>
    public const int SrcStoken = 1;

    /// <summary>
    /// 拼请求体。<b>顺序固定、不加空白</b>——签名算的就是这串字节，格式化一下验签就挂。
    /// 抽出来是为了让单元测试能逐字断言（这种错在真机上只表现为一个 retcode）。
    /// </summary>
    public static string BuildBody(string stoken, string mid)
    {
        // 手拼而不是 JsonSerializer：需要保证字节级稳定，序列化器的字段顺序是它的实现细节。
        var sb = new StringBuilder(stoken.Length + mid.Length + 80);
        sb.Append("{\"dst_token_type\":").Append(DstCookieToken.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"src_token\":{\"token\":");
        AppendJsonString(sb, stoken);
        sb.Append(",\"token_type\":").Append(SrcStoken.ToString(CultureInfo.InvariantCulture));
        sb.Append("},\"mid\":");
        AppendJsonString(sb, mid);
        sb.Append('}');
        return sb.ToString();
    }

    /// <summary>
    /// 算 passport 的 DS：<c>salt&amp;t&amp;r&amp;b=&lt;body&gt;&amp;q=</c>，
    /// <c>r</c> 是 6 位小写字母数字字符串。与 <see cref="MiyousheDs.DsAccount"/> 的差别只在
    /// 盐和 <c>r</c> 的形态，形状（b 在前、q 空着但必须出现）是同一套。
    /// </summary>
    public static string Ds(string body, string? query = null)
    {
        long t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string r = StringNonce(6);
        string raw = $"salt={PassportSalt}&t={t}&r={r}&b={body}&q={query ?? ""}";
        return $"{t},{r},{MiyousheDs.Md5Of(raw)}";
    }

    /// <summary>6 位小写字母数字。passport 用字符串 nonce，别换成整数。</summary>
    public static string StringNonce(int len)
    {
        const string pool = "abcdefghijklmnopqrstuvwxyz0123456789";
        var sb = new StringBuilder(len);
        for (int i = 0; i < len; i++) sb.Append(pool[RandomNumberGenerator.GetInt32(pool.Length)]);
        return sb.ToString();
    }

    /// <summary>
    /// 打一次换票请求。**只打一次**——这是实验的纪律，不做版本阶梯、不做多重拼法重试。
    /// 回包只解析 <c>retcode</c> / <c>message</c> / <c>data.cookie_token</c>，
    /// 其余字段一律不读（响应里还有别的 token，读了就有写进日志的风险）。
    /// </summary>
    /// <returns>
    /// <c>Retcode</c> / <c>Message</c> 原样交回给调用方记日志；
    /// <c>CookieToken</c> 非空表示换成了，调用方负责入库；<c>Http</c> 是 HTTP 状态码，
    /// 非 200 时 <c>Retcode</c> 无意义。
    /// </returns>
    public static async Task<(int Http, int Retcode, string Message, string CookieToken)> ExchangeAsync(
        string stoken, string mid, string deviceId, CancellationToken token)
    {
        string body = BuildBody(stoken, mid);
        using var req = new HttpRequestMessage(HttpMethod.Post, ExchangeUrl);
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");

        // 头照参考实现那一套。缺 DS 或 app_id 会被网关直接挡在业务逻辑之前。
        req.Headers.TryAddWithoutValidation("DS", Ds(body));
        req.Headers.TryAddWithoutValidation("x-rpc-app_id", AppId);
        req.Headers.TryAddWithoutValidation("x-rpc-client_type", "2");
        req.Headers.TryAddWithoutValidation("x-rpc-app_version", AppVersion);
        req.Headers.TryAddWithoutValidation("x-rpc-game_biz", "bbs_cn");
        req.Headers.TryAddWithoutValidation("x-rpc-sys_version", "12");
        req.Headers.TryAddWithoutValidation("x-rpc-sdk_version", AccountVersion);
        req.Headers.TryAddWithoutValidation("x-rpc-account_version", AccountVersion);
        if (!string.IsNullOrWhiteSpace(deviceId))
            req.Headers.TryAddWithoutValidation("x-rpc-device_id", deviceId);
        req.Headers.TryAddWithoutValidation("Origin", MiyousheDs.Origin);
        req.Headers.TryAddWithoutValidation("Referer", MiyousheDs.Origin + "/");

        var (status, text) = await MiyousheHttp.SendAsync(req, token).ConfigureAwait(false);
        if (status != HttpStatusCode.OK)
            return ((int)status, 0, "", "");

        var (code, msg, data) = MiyousheApi.Split(text);
        string fresh = data.ValueKind == JsonValueKind.Object
                       && data.TryGetProperty("cookie_token", out var v)
            ? v.GetString() ?? ""
            : "";
        return (200, code, msg, fresh);
    }

    private static void AppendJsonString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }
}
