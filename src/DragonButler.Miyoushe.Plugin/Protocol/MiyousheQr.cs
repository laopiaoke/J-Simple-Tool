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
public static class MiyousheQr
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

    /// <summary>
    /// 从确认回包里把凭据拆出来。<c>tokens</c> 是 <c>[{name, token}]</c> 形状，
    /// 官方字段名有过变动，所以按「名字里含 stoken」这种宽口径找，不死记某个名字。
    /// </summary>
    public static ScannedCredential? ParseConfirmed(JsonElement data, out string why)
        => ParseConfirmed(data, "", out why);

    /// <summary>
    /// 同上，多带一个 device_id。<b>换 cookie 必须复用扫码那一次的 device_id</b>：
    /// 换一个会被当成「换了设备」，-3503 那一档就是这么来的。
    /// </summary>
    public static ScannedCredential? ParseConfirmed(JsonElement data, string deviceId, out string why)
    {
        why = "";
        string stoken = "";
        string cookieToken = "";
        string stuid = "";
        string mid = "";
        string nickname = "";
        var names = new List<string>();
        // 每一项还带哪些键名。米游社改过字段名，失败时只靠「name 是空的」猜不出真名，
        // 这里把键名记下来（只记键名，不记值）—日志里就能直接看出该认哪个字段。
        var keysSeen = new List<string>();

        // 「没 tokens 数组」和「有数组但里面的项不是 {name,token}」是两种完全不同的故障，
        // 混成一个「凭证名：（一个都没有）」就分不出来了。分开记。
        string tokenShape = "回包里没有 tokens 这个键";
        if (data.TryGetProperty("tokens", out var tokens))
        {
            if (tokens.ValueKind != JsonValueKind.Array)
            {
                tokenShape = $"tokens 不是数组，是 {tokens.ValueKind}";
            }
            else
            {
                tokenShape = $"tokens 有 {tokens.GetArrayLength()} 项";
                foreach (JsonElement item in tokens.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        names.Add($"非对象({item.ValueKind})");
                        continue;
                    }

                    // 先记名字，再判断值——顺序反了的话，值空的项连名字都记不下来。
                    // 字段名有两代：老回包是 {name, token}，现行回包是 {token_type, token}
                    // （2026-12-09 实测：键名只有 token_type / token，按 name 读会一个都读不到）。
                    string name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (name.Length == 0 && item.TryGetProperty("token_type", out var tt))
                        name = TokenTypeName(tt);
                    string val = item.TryGetProperty("token", out var v) ? v.GetString() ?? "" : "";
                    foreach (JsonProperty p in item.EnumerateObject())
                        if (!keysSeen.Contains(p.Name)) keysSeen.Add(p.Name);
                    names.Add(val.Length > 0 ? name : name + "(空值)");
                    if (val.Length == 0) continue;

                    if (name.Contains("cookie_token", StringComparison.OrdinalIgnoreCase))
                    {
                        cookieToken = val;
                    }
                    else if (name.Contains("stoken", StringComparison.OrdinalIgnoreCase))
                    {
                        // stoken 与 stoken_v2 同时给时 v2 更长效，优先它
                        if (stoken.Length == 0 || name.Contains("v2", StringComparison.OrdinalIgnoreCase))
                            stoken = val;
                    }
                }
            }
        }

        if (data.TryGetProperty("user_info", out var ui) && ui.ValueKind == JsonValueKind.Object)
        {
            nickname = ui.TryGetProperty("nickname", out var nn) ? nn.GetString() ?? "" : "";
            foreach (string key in new[] { "uid", "aid", "mid" })
            {
                if (!ui.TryGetProperty(key, out var k) || k.ValueKind != JsonValueKind.String) continue;
                string val = k.GetString() ?? "";
                if (val.Length == 0) continue;
                if (key == "mid") mid = val;
                else if (stuid.Length == 0) stuid = val;
            }
        }

        if (stoken.Length == 0)
        {
            why = "扫是扫上了，但米游社没给续期凭证（stoken）。这种情况下 cookie 只能用一次，"
                + "下次过期要重新扫。可以先用着。";
        }

        // need_realperson 是 -464 那条提示的落点：接口回「或前往 user.mihoyo.com 完成操作」，
        // 说的就是这面旗。读出来才能把「换不了」和「先实名」分开，不然用户只会反复重扫。
        bool needReal = data.TryGetProperty("need_realperson", out var nr)
                        && nr.ValueKind == JsonValueKind.True;

        string diag = $"{tokenShape}："
            + (names.Count > 0 ? string.Join("、", names) : "无")
            + $"；cookie_token {(cookieToken.Length > 0 ? "有" : "无")}"
            + $"；stoken {(stoken.Length > 0 ? "有" : "无")}"
            + $"；mid {(mid.Length > 0 ? "有" : "无")}"
            + $"；uid {(stuid.Length > 0 ? "有" : "无")}。";
        if (needReal) diag += " need_realperson 为真（这个号要先去 user.mihoyo.com 实名）。";
        if (keysSeen.Count > 0)
            diag += " 令牌项里的键名：" + string.Join("、", keysSeen) + "。";
        if (data.ValueKind == JsonValueKind.Object)
        {
            var top = new List<string>();
            foreach (JsonProperty p in data.EnumerateObject()) top.Add(p.Name);
            diag += " data 的键名：" + string.Join("、", top) + "。";
        }

        var cred = new ScannedCredential
        {
            Stoken = stoken,
            Stuid = stuid,
            Mid = mid,
            Cookie = cookieToken.Length > 0
                ? $"cookie_token={cookieToken}" + (stuid.Length > 0 ? $"; ltuid={stuid}" : "")
                : "",
            Nickname = nickname,
            DeviceId = deviceId,
            NeedRealPerson = needReal,
            Diagnostic = diag,
        };
        return cred;
    }

    /// <summary>
    /// 把 <c>token_type</c> 的数字翻成字段名。现行回包只用数字，不给名字：
    /// 1 = stoken、2 = ltoken、4 = cookie_token（社区实现里的老共识，2026-12-09 实测回包
    /// 只有 <c>token_type</c> / <c>token</c> 两个键）。
    /// <b>认不出的数字原样带出去</b>，不要猜成 stoken——猜错会拿 ltoken 去换 cookie_token，
    /// 回的是 -3503「设备可疑」，看起来像风控其实是自己认错字段。
    /// </summary>
    public static string TokenTypeName(JsonElement type)
    {
        int n = type.ValueKind switch
        {
            JsonValueKind.Number when type.TryGetInt32(out int i) => i,
            JsonValueKind.String when int.TryParse(type.GetString(), out int j) => j,
            _ => -1,
        };
        return n switch
        {
            1 => "stoken",
            2 => "ltoken",
            4 => "cookie_token",
            _ => "token_type=" + (n >= 0 ? n.ToString() : type.ToString()),
        };
    }

    /// <summary>扫码三个接口要的那套头。</summary>
    private static void Headers(HttpRequestMessage req, string deviceId)
    {
        req.Headers.TryAddWithoutValidation("x-rpc-app_id", AppId);
        req.Headers.TryAddWithoutValidation("x-rpc-client_type", "2");
        req.Headers.TryAddWithoutValidation("x-rpc-device_id", deviceId);
        req.Headers.TryAddWithoutValidation("x-rpc-app_version", MiyousheApi.AppVersion);
        req.Headers.TryAddWithoutValidation("x-rpc-sys_version", "12");
        req.Headers.TryAddWithoutValidation("x-rpc-channel", "miyousheluodi");
        req.Headers.TryAddWithoutValidation("x-rpc-device_name", "Xiaomi");
        req.Headers.TryAddWithoutValidation("x-rpc-device_model", "MI 8");
        req.Headers.TryAddWithoutValidation("x-rpc-platform", "android");
        req.Headers.TryAddWithoutValidation("User-Agent", MiyousheHttp.UserAgent);
    }
}
