using System.Text.RegularExpressions;

namespace DragonButler.Core.Miyoushe;

/// <summary>
/// 日志脱敏（v2 / B1）。
///
/// <para>
/// <b>为什么单独一层、而且是白名单式地「按字段名抹」而不是「按长相猜」</b>：米游社的
/// cookie_token 是一串 <c>v2_</c> 开头的长 base64，stoken 也是；但账号 uid 是纯数字，
/// 拿「像不像密钥」去判断必然要么漏要么误伤。这里按字段名匹配，凡是
/// <c>cookie_token / stoken / ltoken / ltuid / account_id / mid / login_ticket</c>
/// 这几样，值一律换掉。
/// </para>
///
/// <para>
/// 调用点有两条硬要求：<b>所有日志出口都过这里</b>，<b>异常消息也过这里</b>。
/// 前者靠约定，后者靠 <see cref="RedactException"/>——HTTP 层抛出来的异常消息里
/// 偶尔会带 URL，URL 偶尔会带 query，query 里偶尔就是凭证。
/// </para>
/// </summary>
public static partial class Redact
{
    /// <summary>抹掉之后统一显示成这个。带尖括号是刻意的：一眼能看出「这里原本有东西」。</summary>
    public const string Mask = "<已隐藏>";

    /// <summary>
    /// 抹掉时连分隔符一起吃掉，只留字段名。
    ///
    /// <para>
    /// <b>为什么不保留 <c>=</c></b>：验收断言是「日志里出现 <c>stoken=</c> / <c>uid=</c> 即判失败」。
    /// 保留等号的话，抹干净了的行仍然长得像 <c>stoken=&lt;已隐藏&gt;</c>，那条断言就只能在
    /// 「正则认得出来」和「正则认不出来」之间二选一；连分隔符一起吃掉，断言可以简单到
    /// 「全库搜 <c>stoken=</c> 一处都没有」，不会因为键名加得不够快而漏。
    /// </para>
    /// </summary>
    private static string Masked(Match m) => m.Groups["key"].Value + Mask;

    /// <summary>
    /// 要抹的字段名。大小写不敏感，前后允许有引号、等号、冒号、空格。
    /// </summary>
    [GeneratedRegex(
        @"(?<key>cookie_token_v2|cookie_token|stoken_v2|stoken|ltoken_v2|ltoken|ltuid_v2|ltuid|uid_v2|uid|account_id_v2|account_id|login_ticket|account_mid_v2|ltmid_v2|ticket_v2|ticket|mid)(?<sep>\s*[=:]\s*""?)(?<val>[^"";,\s}&]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretPattern();

    /// <summary>整串里所有「字段=值」的凭证值都抹掉。null / 空串原样返回。</summary>
    public static string Line(string? line)
    {
        if (string.IsNullOrEmpty(line)) return line ?? "";
        return SecretPattern().Replace(line, Masked);
    }

    /// <summary>
    /// 多行文本逐行抹。留这个入口是为了「日志文件整份过一遍」这种用法，
    /// 行为和 <see cref="Line"/> 完全一样，只是名字更能说明意图。
    /// </summary>
    public static string Block(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        return SecretPattern().Replace(text, Masked);
    }

    /// <summary>
    /// URL 专用：整个 query 段连键带值一起丢掉，只留 <c>协议://主机/路径</c>。
    ///
    /// <para>
    /// 为什么不复用 <see cref="Line"/>：query 里的凭证键名是服务端定的，今天叫 <c>stoken</c>、
    /// 明天可能叫别的；而「要了哪个接口、走没走对主机」只需要路径就够了。按字段名抹，
    /// 漏一个键就是一次泄漏；整段丢掉，漏不了。
    /// </para>
    ///
    /// <para>
    /// 按空白切词再逐词处理：传进来的常常是整句异常消息（<c>GET https://…?stoken=… 失败</c>），
    /// 直接找第一个 <c>?</c> 会把问号后面的整句话一起吞掉，诊断信息就没了。
    /// </para>
    /// </summary>
    public static string Url(string? url)
    {
        if (string.IsNullOrEmpty(url)) return url ?? "";

        string[] parts = url.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return url;

        for (int i = 0; i < parts.Length; i++)
        {
            int q = parts[i].IndexOf('?');
            parts[i] = q < 0
                ? Line(parts[i])
                : Line(parts[i].Substring(0, q)) + "?" + Mask;
        }
        return string.Join(' ', parts);
    }

    /// <summary>
    /// 异常转成一句话，消息先过 <see cref="Line"/>。
    /// <b>只用这一处</b>把异常变成日志文本，别处别自己拼 <c>ex.Message</c>。
    /// </summary>
    public static string RedactException(Exception ex, string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(ex);
        string msg = Line(ex.Message);
        string text = string.IsNullOrEmpty(prefix) ? msg : prefix + "：" + msg;
        return string.IsNullOrEmpty(ex.GetType().Name) ? text : text + "（" + ex.GetType().Name + "）";
    }

    /// <summary>
    /// 「有 / 无」。要说明某份凭据在不在时用它，<b>不要</b>打长度、不要打前几位——
    /// 长度本身就是可用的信息。
    /// </summary>
    public static string Presence(string? value)
        => string.IsNullOrWhiteSpace(value) ? "无" : "有";

    /// <summary>
    /// 断言用的判定：这段文本里还能不能找到真的凭证值。
    /// 供测试与自检使用——命中即失败。
    /// </summary>
    public static bool ContainsSecret(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (Match m in SecretPattern().Matches(text))
        {
            string val = m.Groups["val"].Value;
            if (val.Length > 0 && val != Mask) return true;
        }
        return false;
    }

    /// <summary>把命中的字段名报出来（不含值），用于「哪一条漏了」的诊断。</summary>
    public static IReadOnlyList<string> SecretFields(string? text)
    {
        var fields = new List<string>();
        if (string.IsNullOrEmpty(text)) return fields;
        foreach (Match m in SecretPattern().Matches(text))
        {
            if (m.Groups["val"].Value != Mask) fields.Add(m.Groups["key"].Value);
        }
        return fields;
    }
}
