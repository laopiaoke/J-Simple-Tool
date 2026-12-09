using System.Net;
using System.Text;
using System.Text.Json;

namespace DragonButler.Core.Miyoushe;

/// <summary>
/// 米游社扫码登录的第二半：换 cookie 的那条链路。
///
/// <para>
/// 拆出来的理由只有一条：这个文件原来 33 KB，超过仓库 20 KB 的闸门。
/// 按功能切在「要票 / 扫码轮询」（<c>MiyousheQr.cs</c>）与
/// 「拿 stoken 换 cookie_token」（本文件）之间。
/// </para>
///
/// <para>
/// <b>这块是迁移来源，不是终点。</b>插件跑通之后这一份要按条删净——
/// 协议逻辑归插件，主程序不许留。
/// </para>
/// </summary>
public static partial class MiyousheQr
{
    /// <summary>
    /// 换 cookie_token 时那串 Cookie。
    ///
    /// <para>
    /// <b>必须带裸键 <c>mid</c> 和 <c>stuid</c></b>，只给 <c>ltmid_v2</c> / <c>ltuid</c> 这类
    /// v2 别名，接口一律回 -100「登录状态失效」——看起来像 token 过期，其实是不认识这台设备。
    /// 这是 2026-12-09 拿真 stoken 对比出来的（参考实现发的是 <c>stoken</c> + <c>mid</c> + <c>stuid</c>）。
    /// 别名仍一起带上：签到那边的接口吃的是别名。
    /// </para>
    /// </summary>
    public static string SwapCookie(ScannedCredential src)
    {
        var sb = new StringBuilder();
        sb.Append("stoken=").Append(src.Stoken).Append("; stoken_v2=").Append(src.Stoken);
        if (src.Mid.Length > 0)
            sb.Append("; mid=").Append(src.Mid)
              .Append("; ltmid=").Append(src.Mid)
              .Append("; ltmid_v2=").Append(src.Mid);
        if (src.Stuid.Length > 0)
            sb.Append("; stuid=").Append(src.Stuid)
              .Append("; ltuid=").Append(src.Stuid)
              .Append("; ltuid_v2=").Append(src.Stuid)
              .Append("; account_id=").Append(src.Stuid)
              .Append("; account_id_v2=").Append(src.Stuid);
        return sb.ToString();
    }

    /// <summary>
    /// 用刚拿到的 stoken 去换一份 cookie_token。
    ///
    /// <para>
    /// 米游社 App 扫码回包里经常只有 <c>stoken</c> / <c>ltoken</c> 这一路续期凭证，
    /// <c>cookie_token</c> 要另外去通行证换一次。v2_ 开头的 stoken 必须同时有 ltmid 才能换，
    /// 少一个就会被判「设备可疑」（-3503）——那种情况下如实说出来，别让用户对着
    /// 「重新扫一次」四个字反复试。
    /// </para>
    /// </summary>
    private static async Task<ScannedCredential> SwapCookieAsync(
        ScannedCredential src, CancellationToken token)
    {
        string diag = src.Diagnostic;

        string blocked = SwapBlocker(src);
        if (blocked.Length > 0)
            return Copy(src, diag: diag + " " + blocked);

        // 两件事必须同时做对，缺一个都换不成：
        //
        // ① 键的形状：stoken/uid 走 query，Cookie 里带裸 mid（2026-12-09 真机对比出来的）。
        // ② 请求的身份：这个接口是「拿 App 签发的 stoken 去换网页 cookie」，
        //    所以请求头必须自称是那个 App。实测（同日，对照实验）：空请求和垃圾 token
        //    一律回 -100「登录状态失效」，只有塞真 stoken 才回 -464「请使用最新版本产品」——
        //    说明服务端认出了 token，是身份头没给，不是键名不对。补头之前换六套拼法都是 -464，
        //    所以拼法不再加，先把身份补齐。
        var failures = new List<string>();

        // 两轮身份：先按 App 身份（原来那五套），再按网页身份（第六套起）。
        //
        // 2026-12-09 对照 AUTO-MAS 的实现读出来的差别：它换这个接口时自称的是**网页**——
        // x-rpc-client_type=5、UA 是 miHoYoBBS/2.99.1 的浏览器串、带 Origin/Referer/X-Requested-With，
        // 而且**不带 DS**。我们前五套自称的是 App（client_type=2、okhttp UA），五套清一色 -464。
        // 所以第二轮的差别只在身份头，键形状沿用同一批，好让日志能区分「身份不对」和「键不对」。
        foreach (var (name, cookie, query, web) in SwapPlan(src))
        {
            try
            {
                string url = MiyousheEndpoints.Passport + "/auth/api/getCookieAccountInfoBySToken"
                             + (query.Length > 0 ? "?" + query : "");
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                if (cookie.Length > 0)
                    req.Headers.TryAddWithoutValidation("Cookie", cookie);
                if (web) SwapHeadersWeb(req, src.DeviceId);
                else SwapHeaders(req, src.DeviceId);

                var (status, text) = await MiyousheHttp.SendAsync(req, token).ConfigureAwait(false);
                if (status != HttpStatusCode.OK)
                {
                    failures.Add($"{name}→HTTP {(int)status}");
                    continue;
                }

                var (code, msg, data) = MiyousheApi.Split(text);
                if (code != 0 || data.ValueKind != JsonValueKind.Object)
                {
                    failures.Add(SwapFailure(name, code, msg, src));
                    continue;
                }

                string ct = data.TryGetProperty("cookie_token", out var v) ? v.GetString() ?? "" : "";
                string uid = data.TryGetProperty("uid", out var u) ? u.GetString() ?? "" : "";

                if (ct.Length == 0)
                {
                    failures.Add($"{name}→回包里没 cookie_token");
                    continue;
                }

                return Copy(
                    src,
                    cookie: $"cookie_token={ct}" + (uid.Length > 0 ? $"; ltuid={uid}" : ""),
                    stuid: uid.Length > 0 ? uid : src.Stuid,
                    diag: diag + $" 已用 stoken 换到 cookie_token（{name}）。");
            }
            catch (OperationCanceledException)
            {
                failures.Add($"{name}→超时");
            }
            catch (HttpRequestException ex)
            {
                failures.Add($"{name}→连不上（{Redact.Line(Redact.Url(ex.Message))}）");
            }
        }

        return Copy(src, diag: diag + " stoken 换 cookie_token 没成：" + string.Join("；", failures) + "。");
    }

    /// <summary>
    /// 换 cookie_token 的几套拼法，按「能成的把握」从大到小排。
    ///
    /// <para>
    /// 第一套是 query 形状（<c>?stoken=&amp;uid=</c> + Cookie 里带 mid）——2026-12-09 真机
    /// 扫码后实测，只塞 Cookie 头三套全被拒：两套 -464（服务端没看到 stoken）、一套 -100，
    /// 所以 query 必须排在前面。后三套是历史拼法，留着当对照，也方便哪天真机换规则时
    /// 从日志里直接读出是哪一层变了。
    /// </para>
    ///
    /// <para>抽成 public static 是为了能在单元测试里逐字断言键名——这种错在真机上只表现为一个 retcode。</para>
    /// </summary>
    public static IEnumerable<(string Name, string Cookie, string Query)> SwapCandidates(ScannedCredential src)
    {
        // ① 现行形状：stoken/uid 走 query，Cookie 只带 stoken + 裸 mid
        var qCookie = new StringBuilder();
        qCookie.Append("stoken=").Append(src.Stoken);
        if (src.Mid.Length > 0) qCookie.Append("; mid=").Append(src.Mid);
        string query = "stoken=" + Uri.EscapeDataString(src.Stoken)
                       + "&uid=" + Uri.EscapeDataString(src.Stuid);
        yield return ("query stoken+uid", qCookie.ToString(), query);

        // ② query 里再补一个 mid（有的版本要三个都在 query 里）
        string query3 = query + (src.Mid.Length > 0 ? "&mid=" + Uri.EscapeDataString(src.Mid) : "");
        yield return ("query stoken+uid+mid", qCookie.ToString(), query3);

        // ③ 退回 Cookie 头：裸键 stoken + mid + stuid（参考实现的形状）
        var bare = new StringBuilder();
        bare.Append("stoken=").Append(src.Stoken);
        if (src.Mid.Length > 0) bare.Append("; mid=").Append(src.Mid);
        if (src.Stuid.Length > 0) bare.Append("; stuid=").Append(src.Stuid);
        yield return ("裸键 stoken+mid+stuid", bare.ToString(), "");

        // ④ 裸键 + v2 别名都带上（别名是签到接口吃的）
        yield return ("裸键加 v2 别名", SwapCookie(src), "");

        // ⑤ 只给 v2 别名（改造前的旧拼法，留着当对照）
        var alias = new StringBuilder();
        alias.Append("stoken=").Append(src.Stoken).Append("; stoken_v2=").Append(src.Stoken);
        if (src.Stuid.Length > 0)
            alias.Append("; ltuid=").Append(src.Stuid).Append("; account_id=").Append(src.Stuid);
        if (src.Mid.Length > 0)
            alias.Append("; ltmid=").Append(src.Mid).Append("; ltmid_v2=").Append(src.Mid);
        yield return ("只有 v2 别名", alias.ToString(), "");
    }

    /// <summary>
    /// 换 cookie_token 的完整计划：键形状 × 两套身份。
    ///
    /// <para>
    /// 顺序是有讲究的，日志就靠它读：<b>前五套自称 App</b>（2026-12-09 真机五套全 -464），
    /// <b>第六套起自称网页</b>。同一条键形状在两种身份下结果不同，就证明问题在身份而不在键。
    /// 第二轮只拿参考实现真用过的那一套键（裸 <c>stoken</c> + <c>mid</c> + <c>stuid</c>），
    /// 不再把五种形状重放一遍——那只会让日志变长，不会多出信息。
    /// </para>
    /// </summary>
    public static IEnumerable<(string Name, string Cookie, string Query, bool Web)> SwapPlan(ScannedCredential src)
    {
        foreach (var (name, cookie, query) in SwapCandidates(src))
            yield return (name, cookie, query, false);

        var bareWeb = new StringBuilder();
        bareWeb.Append("stoken=").Append(src.Stoken);
        if (src.Mid.Length > 0) bareWeb.Append("; mid=").Append(src.Mid);
        if (src.Stuid.Length > 0) bareWeb.Append("; stuid=").Append(src.Stuid);
        yield return ("网页身份 裸键 stoken+mid+stuid", bareWeb.ToString(), "", true);
    }

    /// <summary>
    /// 换 cookie 的网页身份头。对着 AUTO-MAS 的 <c>BASE_HEADERS</c> 抄的形状：
    /// <c>client_type=5</c> 表示「网页/活动页客户端」，UA 必须是 miHoYoBBS 的浏览器串，
    /// 另带 <c>Origin</c> / <c>Referer</c> / <c>X-Requested-With</c>——这三样是浏览器才有的，
    /// 少一个都会被认为不是同一种客户端。
    ///
    /// <para>
    /// 与 <see cref="SwapHeaders"/> 一样<b>不加 DS</b>：参考实现在这个接口上没签名也通了，
    /// 补 DS 只会引入时间戳与 salt 两个新变量，先别加。
    /// </para>
    /// </summary>
    private static void SwapHeadersWeb(HttpRequestMessage req, string deviceId)
    {
        req.Headers.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Linux; Android 12; Unspecified Device) AppleWebKit/537.36 "
            + "(KHTML, like Gecko) Version/4.0 Chrome/103.0.5060.129 Mobile Safari/537.36 "
            + "miHoYoBBS/2.99.1");
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        req.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,en-US;q=0.8");
        req.Headers.TryAddWithoutValidation("Origin", "https://webstatic.mihoyo.com");
        req.Headers.TryAddWithoutValidation("Referer", "https://act.mihoyo.com/");
        req.Headers.TryAddWithoutValidation("X-Requested-With", "com.mihoyo.hyperion");
        req.Headers.TryAddWithoutValidation("x-rpc-app_version", "2.99.1");
        req.Headers.TryAddWithoutValidation("x-rpc-client_type", "5");
        req.Headers.TryAddWithoutValidation("x-rpc-channel", "miyousheluodi");
        if (deviceId.Length > 0)
            req.Headers.TryAddWithoutValidation("x-rpc-device_id", deviceId);
    }

    /// <summary>
    /// 这一份凭证能不能去换 cookie_token；不能的话返回原因，能就返回空串。
    ///
    /// <para>抽成纯函数是为了能在测试里断言「压根不触网」——有 HTTP 参与的测试会不稳。</para>
    /// </summary>
    public static string SwapBlocker(ScannedCredential src)
    {
        if (src.Stoken.Length == 0) return "没有 stoken，换不了 cookie_token。";
        if (src.Stuid.Length == 0) return "没有 uid，换不了 cookie_token。";

        // v2_ 开头的 stoken 校验更严：缺 ltmid 一律 -3503「设备可疑」。
        if (src.Stoken.StartsWith("v2_", StringComparison.Ordinal) && src.Mid.Length == 0)
            return "stoken 是 v2_ 开头但没有 ltmid，换不了 cookie_token。";

        return "";
    }

    /// <summary>
    /// 换 cookie 那一个请求的身份头。扫码接口用的就是这一套，换 cookie 也得是同一套——
    /// 缺 <c>x-rpc-app_id</c> 的时候服务端只把请求当「不认识的客户端」，回的是一句
    /// 「请使用最新版本产品」，与 token 有没有过期长得毫不相干。
    /// </summary>
    private static void SwapHeaders(HttpRequestMessage req, string deviceId)
    {
        req.Headers.TryAddWithoutValidation("User-Agent", MiyousheHttp.UserAgent);
        req.Headers.TryAddWithoutValidation("x-rpc-app_id", AppId);
        req.Headers.TryAddWithoutValidation("x-rpc-client_type", "2");
        req.Headers.TryAddWithoutValidation("x-rpc-app_version", MiyousheApi.AppVersion);
        req.Headers.TryAddWithoutValidation("x-rpc-sys_version", "12");
        req.Headers.TryAddWithoutValidation("x-rpc-channel", "miyousheluodi");
        req.Headers.TryAddWithoutValidation("x-rpc-platform", "android");
        req.Headers.TryAddWithoutValidation("x-rpc-device_name", "Xiaomi");
        req.Headers.TryAddWithoutValidation("x-rpc-device_model", "MI 8");
        if (deviceId.Length > 0)
            req.Headers.TryAddWithoutValidation("x-rpc-device_id", deviceId);
    }

    /// <summary>
    /// 把一次换 cookie 的失败翻成人能读的一行。
    ///
    /// <para>
    /// <b>-464 单独认</b>：它的原文是「请使用最新版本产品/链接…或前往 user.mihoyo.com 完成操作」，
    /// 指的不是 token 失效，而是「这号还差一道手续」（通常是实名）或「客户端身份不被认」。
    /// 混在别的码里报出来，用户只会一遍遍重扫。
    /// </para>
    /// </summary>
    public static string SwapFailure(string name, int code, string msg, ScannedCredential src)
    {
        string tail = code switch
        {
            -464 => src.NeedRealPerson
                ? "，回包里 need_realperson 为真，这个号要先去 user.mihoyo.com 实名"
                : "，服务端要更新的客户端身份或去 user.mihoyo.com 补手续",
            -3503 => "，设备被风控（设备号与扫码时不一致会这样）",
            -100 => "，服务端不认这份 stoken",
            _ => "",
        };
        return $"{name}→retcode {code}（{Redact.Line(msg)}）{tail}";
    }

    /// <summary>复制一份、只改指定字段。<see cref="ScannedCredential"/> 是 init-only，改不了原对象。</summary>
    private static ScannedCredential Copy(
        ScannedCredential src, string cookie = "", string stuid = "", string diag = "")
        => new()
        {
            Stoken = src.Stoken,
            Stuid = stuid.Length > 0 ? stuid : src.Stuid,
            Mid = src.Mid,
            Nickname = src.Nickname,
            DeviceId = src.DeviceId,
            NeedRealPerson = src.NeedRealPerson,
            Cookie = cookie.Length > 0 ? cookie : src.Cookie,
            Diagnostic = diag.Length > 0 ? diag : src.Diagnostic,
        };

}
