using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Miyoushe.Plugin.Protocol;

/// <summary>
/// 米游社的客户端常量与 DS 签名（v2 / B1）。从 <see cref="MiyousheApi"/> 拆出来的一份，
/// 只因为那个文件顶到 20 KB 闸门；行为一字未改。
///
/// <para>
/// <b>为什么签名必须冒充客户端</b>：服务端靠它区分「App 发的」和「网页发的」，
/// 少一个头、盐用错一个，回来的就是 10001 或 1034，看起来像「登录过期」或「风控」，
/// 其实是我们在冒充一个不存在的客户端。盐是官方客户端里明文的东西，不是破解。
/// </para>
///
/// <para>
/// <b>2026-12-10 实测的两条硬结论</b>（探针见 <c>out/probe-*.ps1</c>，结论进
/// <c>docs/reports/V2_B1_REPORT.md</c>「四之二」节）：
/// ① 请求必须带 <c>Origin</c> / <c>Referer</c>，否则网关在业务逻辑之前直接回 HTTP 403
/// 纯文本 <c>Forbidden</c>，长得像凭证失效；
/// ② 签到那一路只接受 <c>salt&amp;t&amp;r&amp;b=&lt;body&gt;&amp;q=</c> 形状，
/// <see cref="Ds"/> 的社区分支算的是 <c>salt&amp;t&amp;r</c>，被回 <c>-10001</c>。
/// </para>
/// </summary>
public static class MiyousheDs
{
    /// <summary>账号类接口用的盐（web=true 那一路）。</summary>
    public const string SaltApp = "LKsbRciURVKljyjuhSeobiyFngbAyjAh";

    /// <summary>社区类接口用的盐（web=false 那一路）。签到走这个。</summary>
    public const string SaltBbs = "t0qEgfub6cvueAPgR5m9aQWWVciEer7v";

    /// <summary>客户端版本号。米游社按它判新旧，太旧会直接被挡。</summary>
    public const string AppVersion = "2.90.1";

    /// <summary>客户端类型：2 = 安卓 App。</summary>
    public const string ClientType = "2";

    /// <summary>请求来源。少了它网关直接 403，见类型注释里的第 ① 条。</summary>
    public const string Origin = "https://app.mihoyo.com";

    /// <summary>一次签到覆盖的版块：崩3 / 原神 / 崩2 / 未定 / 大别野 / 星铁 / 绝区零。</summary>
    public static readonly int[] DefaultGids = { 1, 2, 3, 4, 5, 6, 8 };

    /// <summary>
    /// 算 DS。web=false 走社区那套盐，web=true 走账号那套盐；
    /// <c>r</c> 的取法两边也不一样：社区版是 6 位小写字母数字，账号版是 10 万到 20 万的整数。
    ///
    /// <para>
    /// <b>带 body 的请求必须把 body 拼进签名</b>（<c>&amp;b=&lt;body&gt;&amp;q=</c>），
    /// 跟走哪套盐无关。2026-12-10 实测：签到走社区盐、只算 <c>salt&amp;t&amp;r</c> 时
    /// 服务端回 <c>-10001 invalid request</c>；同一份 body 拼进去立刻变成 <c>-502</c>
    /// （进业务层了）。历史上的 bug 是调用点没把 body 传进来，不是形状选错。
    /// </para>
    /// </summary>
    public static string Ds(bool web, string? query = null, string? body = null)
    {
        long t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string salt = web ? SaltApp : SaltBbs;
        string r = web
            ? RandomNumberGenerator.GetInt32(100001, 200000).ToString(CultureInfo.InvariantCulture)
            : RandomString(6);

        string raw = body != null
            ? $"salt={salt}&t={t}&r={r}&b={body}&q={query ?? ""}"
            : $"salt={salt}&t={t}&r={r}";

        return $"{t},{r},{Md5(raw)}";
    }

    /// <summary>
    /// 账号那套 DS（<c>salt=LKsb…&amp;t=…&amp;r=…&amp;b=&amp;q=</c>）。
    ///
    /// <para>
    /// <b>为什么单独一个方法</b>：<see cref="Ds"/> 的 web 分支要求传 body 才补 b/q，而换
    /// cookie_token 是 GET、没有 body，套过去算出来的是社区那套形状，服务端不认，
    /// 回的正是 -464「请使用最新版本产品」——看着像要升级客户端，其实是签名没对。
    /// 账号接口的规矩是 b、q 两个键<b>必须出现、值可以是空串</b>。
    /// </para>
    /// </summary>
    /// <param name="query">
    /// 请求的 query 串（不带 <c>?</c>）。有 query 的 GET 必须把参数原样拼进签名，
    /// 不然服务端算出来的是另一串哈希，等于没签名。传 null 就是空 q。
    /// </param>
    public static string DsAccount(string? query = null)
    {
        long t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string r = RandomNumberGenerator.GetInt32(100001, 200000).ToString(CultureInfo.InvariantCulture);
        return $"{t},{r},{Md5($"salt={SaltApp}&t={t}&r={r}&b=&q={query ?? ""}")}";
    }

    private static string RandomString(int len)
    {
        const string pool = "abcdefghijklmnopqrstuvwxyz0123456789";
        var sb = new StringBuilder(len);
        for (int i = 0; i < len; i++) sb.Append(pool[RandomNumberGenerator.GetInt32(pool.Length)]);
        return sb.ToString();
    }

    /// <summary>
    /// 小写十六进制 MD5。给 passport 那套签名用（<see cref="MiyoushePassportExchange"/>）——
    /// 两个类用的是同一个摘要，没必要各自实现一份，重复实现迟早会有一边改错。
    /// </summary>
    public static string Md5Of(string s) => Md5(s);

    private static string Md5(string s)
    {
        byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes(s));
        var sb = new StringBuilder(32);
        foreach (byte b in hash) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        return sb.ToString();
    }
}
