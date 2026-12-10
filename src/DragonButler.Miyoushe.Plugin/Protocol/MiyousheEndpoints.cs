namespace Miyoushe.Plugin.Protocol;

/// <summary>
/// 米游社的三个域名白名单（v2 / B1）。
///
/// <para>
/// <b>为什么要把域名集中在一个类里</b>：这是「不许悄悄向陌生服务器发数据」那条要求的
/// 技术落点。所有请求都必须经由 <see cref="MiyousheHttp"/>，而它在发出去之前拿这里的
/// 字面量做前缀比对；任何一个不在白名单里的地址都当场抛异常，不会「先发出去再说」。
/// </para>
///
/// <para>
/// <b>顺带挡住一条真实的坑</b>：v1 那批样例代码写的是
/// <c>https://bbs-api.miyoushe.com</c>，而 v2 这边的方案文档与实测探针用的是
/// <c>https://bbs-api.mihoyo.com</c>。两个域名都是米哈游的，前者是米游社品牌域名、
/// 后者是早期域名。这里<b>两个都留</b>，各自起名说清楚，改的时候别只看一个。
/// </para>
/// </summary>
public static class MiyousheEndpoints
{
    /// <summary>社区/签到接口。实测连通的是这一个（mihoyo 那条早期域名）。</summary>
    public const string Bbs = "https://bbs-api.mihoyo.com";

    /// <summary>社区/签到接口的另一个域名（米游社品牌域名）。样例代码用的是它。</summary>
    public const string BbsBrand = "https://bbs-api.miyoushe.com";

    /// <summary>通行证与账号类接口（换 cookie_token、查游戏角色）。</summary>
    public const string Passport = "https://api-takumi.mihoyo.com";

    /// <summary>扫码登录用的通行证（App 端 app_id 专用）。</summary>
    public const string QrPassport = "https://passport-api.miyoushe.com";

    /// <summary>
    /// 通行证第二族：stoken 换 cookie_token 的 <c>/account/ma-cn-session/app/exchange</c> 在这里
    /// （2026-12-10 加，实验 A）。和 <see cref="Passport"/> 不是同一台机器，域名也不同。
    /// </summary>
    public const string PassportApp = "https://passport-api.mihoyo.com";

    /// <summary>允许外连的全部前缀。别往这里加「将来可能用到」的域名。</summary>
    public static readonly string[] Allowed =
    {
        Bbs,
        BbsBrand,
        Passport,
        QrPassport,
        PassportApp,
    };

    /// <summary>
    /// 这个地址在不在白名单里。要求<b>整段前缀匹配</b>且后面紧跟 <c>/</c>，防止
    /// <c>https://bbs-api.mihoyo.com.evil.example</c> 这种后缀攻击混过去。
    /// </summary>
    public static bool IsAllowed(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;

        foreach (string prefix in Allowed)
        {
            if (url.Length <= prefix.Length) continue;
            if (!url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (url[prefix.Length] == '/') return true;
        }
        return false;
    }

    /// <summary>
    /// 本机探针用的一个网关地址。**不属于白名单**，只给「不走网络的单元测试」用，
    /// 名字里带 Sample 是提醒：别把它当产品配置。
    /// </summary>
    public const string SampleBase = "https://bbs-api.mihoyo.com";
}
