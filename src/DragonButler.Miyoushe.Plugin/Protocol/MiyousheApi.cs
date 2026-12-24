using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Miyoushe.Plugin.Protocol;

/// <summary>
/// 米游社接口层（v2 / B1）。四个动作：查昵称、查角色、签到、用 stoken 换 cookie_token。
///
/// <para>
/// <b>这一层只做数据，不碰界面、不写日志文件</b>。所有失败都折成
/// <c>(bool Ok, string Message)</c> 这种形状返回，Message 一定是人话；
/// <c>retcode</c> 那种黑话在 <see cref="Explain"/> 里翻译掉。
/// </para>
///
/// <para>
/// <b>签名（DS）为什么必须在这里算</b>：服务端靠它区分「App 发的」和「网页发的」，
/// 少一个头、盐用错一个，回来的就是 10001 或 1034，看起来像「登录过期」或「风控」，
/// 其实是我们在冒充一个不存在的客户端。盐是官方客户端里明文的东西，不是破解。
/// </para>
/// </summary>
public static class MiyousheApi
{

    /// <summary>
    /// 把请求头装齐。缺一个都会被判成「不是官方客户端」，而失败的样子长得像登录过期。
    /// </summary>
    /// <param name="deviceId">
    /// 登录那一次的 device_id。签到与换 cookie 都必须复用它——
    /// 换一个服务端就当另一台设备（403 / -464 / -3503）。空则退回按 cookie 算的稳定值。
    /// </param>
    private static HttpRequestMessage Request(
        string url, string? cookie, string? jsonBody, bool web = false, string? deviceId = null)
    {
        var req = new HttpRequestMessage(jsonBody == null ? HttpMethod.Get : HttpMethod.Post, url);

        // body 必须原样拼进签名：2026-12-10 实测只算 salt&t&r 会被回 -10001，
        // 拼上 b&q= 立刻进业务层。拼的必须与下面 StringContent 用的是同一个字符串。
        req.Headers.TryAddWithoutValidation("DS", MiyousheDs.Ds(web, null, jsonBody));
        req.Headers.TryAddWithoutValidation("x-rpc-app_version", MiyousheDs.AppVersion);
        req.Headers.TryAddWithoutValidation("x-rpc-client_type", MiyousheDs.ClientType);
        req.Headers.TryAddWithoutValidation("x-rpc-device_id",
            string.IsNullOrWhiteSpace(deviceId) ? DeviceIdOf(cookie) : deviceId.Trim());
        req.Headers.TryAddWithoutValidation("x-rpc-device_name", "Xiaomi MI 8");
        req.Headers.TryAddWithoutValidation("x-rpc-device_model", "MI 8");
        req.Headers.TryAddWithoutValidation("x-rpc-sys_version", "12");
        req.Headers.TryAddWithoutValidation("x-rpc-channel", "miyousheluodi");

        // 2026-12-10 实测：不带 Origin / Referer 时，网关在 TLS 之后、业务逻辑之前直接回
        // HTTP 403 "Forbidden"（纯文本 10 字节，body 里连 retcode 都没有）。加上这两个头，
        // 同一个端点立刻变 200。缺了它们，403 长得像「凭证失效」，其实是 WAF 把请求当成
        // 了非浏览器来源。**这两个头是入场券，不是可选装饰。**
        req.Headers.TryAddWithoutValidation("Origin", MiyousheDs.Origin);
        req.Headers.TryAddWithoutValidation("Referer", MiyousheDs.Origin + "/");

        if (!string.IsNullOrWhiteSpace(cookie))
            req.Headers.TryAddWithoutValidation("Cookie", cookie);

        if (jsonBody != null)
            req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

        return req;
    }

    /// <summary>device_id 要是稳定的 GUID 形式，否则米游社把每次请求都当成新设备（等于天天风控）。</summary>
    public static string DeviceIdOf(string? cookie)
    {
        string seed = string.IsNullOrEmpty(cookie) ? "dragon-butler" : cookie;
        byte[] h = MD5.HashData(Encoding.UTF8.GetBytes(seed));
        var hex = new StringBuilder(32);
        foreach (byte b in h) hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        string x = hex.ToString();
        return $"{x[..8]}-{x.Substring(8, 4)}-{x.Substring(12, 4)}-{x.Substring(16, 4)}-{x.Substring(20, 12)}";
    }

    // ===== 回包解析 =====

    /// <summary>取 retcode / message，顺便把 data 摘出来。读不懂时给 -1，不抛。</summary>
    public static (int Code, string Message, JsonElement Data) Split(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            int code = root.TryGetProperty("retcode", out var c) && c.TryGetInt32(out int ci) ? ci : -1;
            string msg = root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
            JsonElement data = root.TryGetProperty("data", out var d) ? d.Clone() : default;
            return (code, msg, data);
        }
        catch (JsonException ex)
        {
            return (-1, "回包读不懂：" + Redact.Line(ex.Message), default);
        }
    }

    /// <summary>
    /// 把 retcode 翻成人话。没见过的码不硬猜，把服务端原话一起递出去——用户搜得到，我们也补得了规则。
    /// <paramref name="message"/> 会被 <see cref="Redact.Line"/> 过一遍，凭证不会跟着出门。
    /// </summary>
    public static string Explain(int code, string? message = null) => code switch
    {
        0 => "",
        -100 or 10001 or -10002 or 10002 => "登录态过期了。重新登录一次就行。",
        1034 or -3503 => "触发了米游社的风控（多半是请求太快或换了网络）。过一会儿再试。",
        5003 => "这个账号还没在米游社绑定角色，先去米游社 App 里绑一下。",
        // -502 单独翻译，因为它长得太像「凭证坏了」，而 2026-12-10 实测证明它不是。
        // 对照实验（同一天、同一个 DS 形状）：完全不发 Cookie、发一个假 cookie_token、
        // 发真 stoken + uid，三种都回一模一样的 -502；换 gids、换 device_id 也不变。
        // 唯一会变的是 DS：不带 b&q= 时立刻 -10001。所以 -502 是「这个端点在这个
        // app_version / client_type 组合下不给业务结果」，不是登录态问题，也不是设备问题。
        // 把它说成「重新登录」会让用户白扫一次码，这里如实说「不是你的问题」。
        -502 => "米游社这个签到端点暂时不给结果（-502），换凭证、换设备都一样。"
                + "不是你这边登录坏了，过一阵再签。",
        // 不认识的码把服务端原话带上（已脱敏）：-464 这类码的意思全在那句话里，
        // 只留一个数字等于把唯一线索扔掉，用户只能一遍遍重扫。
        _ => $"米游社返回了一个没见过的错误码（{code}）：{Redact.Line(message)}",
    };

    /// <summary>网关自己挡下来时回的是 HTML 不是 JSON，这里把它翻成一句能懂的话。</summary>
    private static string HttpExplain(HttpStatusCode status) => (int)status switch
    {
        403 => "米游社把这次请求挡回来了（403）。多半是这份凭证已经失效——重新登录一次。",
        401 => "凭证不被接受（401）。重新登录一次。",
        >= 500 => $"米游社那边出错了（{(int)status}），过一会儿再试。",
        _ => $"请求被拒（HTTP {(int)status}）。",
    };

    // ===== 四个动作 =====

    /// <summary>当前登录的是谁。失败返回 null——查不到名字不影响签到。</summary>
    public static async Task<string?> NicknameAsync(string cookie, CancellationToken token, string? deviceId = null)
    {
        try
        {
            using HttpRequestMessage req =
                Request(MiyousheEndpoints.Bbs + "/apihub/api/getUserInfo", cookie, null, deviceId: deviceId);
            var (status, body) = await MiyousheHttp.SendAsync(req, token).ConfigureAwait(false);
            if (status != HttpStatusCode.OK) return null;

            var (code, _, data) = Split(body);
            if (code != 0) return null;
            if (data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty("user_info", out var ui)
                && ui.TryGetProperty("nickname", out var nn))
                return nn.GetString();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            return null;
        }
        return null;
    }

    /// <summary>签到。一次带全 gids 比一个个签稳——米游社自己的一键签到就是这么干的。</summary>
    public static async Task<(bool Ok, string Message, int Coin)> SignInAsync(
        string cookie, IReadOnlyList<int> gids, CancellationToken token, string? deviceId = null)
    {
        string body = "{\"gids\":" + JsonSerializer.Serialize(gids) + "}";
        try
        {
            using HttpRequestMessage req =
                Request(MiyousheEndpoints.Bbs + "/apihub/app/api/signIn", cookie, body, deviceId: deviceId);
            var (status, text) = await MiyousheHttp.SendAsync(req, token).ConfigureAwait(false);

            if (status != HttpStatusCode.OK)
                return (false, HttpExplain(status), 0);

            var (code, msg, data) = Split(text);
            if (code != 0)
            {
                string human = Explain(code, msg);
                return (false, human.Length > 0 ? human : $"签到没成（retcode {code}）：{Redact.Line(msg)}", 0);
            }

            int coin = 0;
            var notes = new List<string>();
            if (data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty("list", out var arr)
                && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement el in arr.EnumerateArray())
                {
                    string name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    bool signed = el.TryGetProperty("is_sign", out var s) && s.ValueKind == JsonValueKind.True;
                    if (el.TryGetProperty("points", out var p) && p.TryGetInt32(out int pi)) coin += pi;
                    if (signed && name.Length > 0) notes.Add(name);
                }
            }

            string summary = notes.Count > 0
                ? $"签到了 {notes.Count} 个版块（{string.Join("、", notes.Take(4))}{(notes.Count > 4 ? "…" : "")}）"
                : "签到成功";
            if (coin > 0) summary += $"，米游币 +{coin}";
            return (true, summary, coin);
        }
        catch (OperationCanceledException)
        {
            return (false, "等米游社回话超时了。过一会儿再试。", 0);
        }
        catch (HttpRequestException ex)
        {
            return (false, "连不上米游社：" + Redact.Line(ex.Message), 0);
        }
    }

    /// <summary>
    /// 用 stoken 换一份新的 cookie_token。这是「登录一次就能长期用」的关键：
    /// cookie 过期了 stoken 还在，就不用再打扰用户扫码。
    /// </summary>
    /// <param name="deviceId">
    /// 扫码那一次的 device_id。**换 cookie 必须复用同一个**：换一个服务端就当成另一台设备，
    /// 回 -464 / -3503，人看着像「版本太旧」，其实是设备对不上（2026-12-10 分出来的）。
    /// 传空则退回按 cookie/stoken 算出来的稳定值。
    /// </param>
    public static async Task<(bool Ok, string CookieToken, string Message)> RefreshCookieTokenAsync(
        MiyousheCredential credential, CancellationToken token, string? deviceId = null)
    {
        ArgumentNullException.ThrowIfNull(credential);

        if (!credential.CanRefresh) return (false, "", "没有 stoken，没法自动续期。");
        if (credential.Stoken.StartsWith("v2_", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(credential.Mid))
            return (false, "", "stoken 是 v2_ 开头的，必须同时有 mid 才能续期——重新登录一次就好。");

        // 优先级：当次扫码会话的 device_id → 凭证里记的那个 → 按 cookie/stoken 算的稳定值。
        string device = !string.IsNullOrWhiteSpace(deviceId)
            ? deviceId.Trim()
            : !string.IsNullOrWhiteSpace(credential.DeviceId)
                ? credential.DeviceId.Trim()
                : DeviceIdOf(credential.Cookie.Length > 0 ? credential.Cookie : credential.Stoken);

        try
        {
            // 续期只认 stoken + 账号标识，不给 cookie 串（那份可能已经坏了，给过去反而干扰）。
            string cookie = new MiyousheCredential
            {
                Stoken = credential.Stoken,
                Stuid = credential.Stuid,
                Mid = credential.Mid,
            }.CookieHeader();

            // 版本号要一档一档试。2026-12-10 真机：这条路径固定发 2.90.1，
            // 六种键形状清一色回 -464「请使用最新版本产品」——那句话在字面上就指向版本号，
            // 而我们已经两年没动过它。版本是这一轮唯一还没扫过的变量，先把它扫完再谈别的。
            var failures = new List<string>();
            foreach (string version in MiyousheQr.VersionLadder)
            {
                foreach (bool withDs in new[] { true, false })
                {
                    using HttpRequestMessage req = new(HttpMethod.Get,
                        MiyousheEndpoints.Passport + "/auth/api/getCookieAccountInfoBySToken");
                    req.Headers.TryAddWithoutValidation("Cookie", cookie);
                    req.Headers.TryAddWithoutValidation("User-Agent", MiyousheHttp.UserAgent);
                    if (withDs) req.Headers.TryAddWithoutValidation("DS", MiyousheDs.DsAccount());
                    req.Headers.TryAddWithoutValidation("x-rpc-app_id", MiyousheQr.AppId);
                    req.Headers.TryAddWithoutValidation("x-rpc-client_type", MiyousheDs.ClientType);
                    req.Headers.TryAddWithoutValidation("x-rpc-app_version", version);
                    req.Headers.TryAddWithoutValidation("x-rpc-sys_version", "12");
                    req.Headers.TryAddWithoutValidation("x-rpc-channel", "miyousheluodi");
                    req.Headers.TryAddWithoutValidation("x-rpc-platform", "android");
                    req.Headers.TryAddWithoutValidation("x-rpc-device_name", "Xiaomi");
                    req.Headers.TryAddWithoutValidation("x-rpc-device_model", "MI 8");
                    req.Headers.TryAddWithoutValidation("x-rpc-device_id", device);

                    req.Headers.TryAddWithoutValidation("Origin", MiyousheDs.Origin);
                    req.Headers.TryAddWithoutValidation("Referer", MiyousheDs.Origin + "/");

                    var (status, body) = await MiyousheHttp.SendAsync(req, token).ConfigureAwait(false);
                    if (status != HttpStatusCode.OK)
                    {
                        failures.Add($"v{version}{(withDs ? "+DS" : "")}→HTTP {(int)status}");
                        continue;
                    }

                    var (code, msg, data) = Split(body);
                    if (code != 0)
                    {
                        failures.Add($"v{version}{(withDs ? "+DS" : "")}→{code}（{Redact.Line(msg)}）");
                        continue;
                    }

                    string fresh = data.ValueKind == JsonValueKind.Object
                                   && data.TryGetProperty("cookie_token", out var v)
                        ? v.GetString() ?? ""
                        : "";
                    if (fresh.Length == 0)
                    {
                        failures.Add($"v{version}{(withDs ? "+DS" : "")}→回包里没 cookie_token");
                        continue;
                    }

                    return (true, fresh, "");
                }
            }

            // 全试完了，把每一档的回话连版本号一起交出去——只报最后一条会丢掉「哪一档变了」。
            string all = string.Join("；", failures);
            string head = failures.Count > 0 && failures[^1].Contains("-464", StringComparison.Ordinal)
                ? "，服务端一律说「请使用最新版本产品」——要么客户端版本不被认，要么这个号还差一道手续"
                : "";
            return (false, "", "版本号 2.90.1～" + MiyousheQr.VersionLadder[^1]
                + " 挨个试过，都没换成 cookie_token：" + all + head + "。");
        }
        catch (OperationCanceledException)
        {
            return (false, "", "续期时等回话超时了。");
        }
        catch (HttpRequestException ex)
        {
            return (false, "", "续期时连不上米游社：" + Redact.Line(ex.Message));
        }
    }

    /// <summary>
    /// 把 cookie 串里的 cookie_token 换掉，其余字段原样保留。
    /// 只动这一块——别的地方我们并不知道它们是什么，就不动。
    /// </summary>
    public static string ReplaceCookieToken(string? cookie, string fresh)
    {
        if (string.IsNullOrWhiteSpace(cookie)) return "cookie_token=" + fresh;

        var parts = new List<string>();
        bool replaced = false;
        foreach (string part in cookie.Split(';'))
        {
            string p = part.Trim();
            if (p.Length == 0) continue;
            if (p.StartsWith("cookie_token=", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add("cookie_token=" + fresh);
                replaced = true;
            }
            else parts.Add(p);
        }
        if (!replaced) parts.Add("cookie_token=" + fresh);
        return string.Join("; ", parts);
    }
}
