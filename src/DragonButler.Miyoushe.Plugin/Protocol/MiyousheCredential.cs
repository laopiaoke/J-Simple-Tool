using System.Text.Json;
using System.Text.Json.Serialization;

namespace Miyoushe.Plugin.Protocol;

/// <summary>
/// 米游社登录后的那四件套（v2 / B1）。
///
/// <para>
/// <b>这是一个「只进不出」的对象</b>：它的 <c>ToString()</c> 与所有日志路径都不会吐出真值。
/// 真值只能通过 <see cref="CookieHeader"/> 交给 HTTP 层，以及 <see cref="ToJson"/>
/// 交给 <see cref="CredentialVault"/> 加密。
/// </para>
///
/// <para>
/// 字段来源说明：<c>Cookie</c> 是 <c>cookie_token</c> 那条 cookie 串（签到认它）；
/// <c>Stoken</c> 用来在 cookie 过期前续期；<c>Stuid</c> / <c>Mid</c> 是拼 cookie 头要用的账号标识，
/// 其中 v2_ 开头的 stoken 必须带 mid，否则续期接口会回 -3503。
/// </para>
/// </summary>
public sealed class MiyousheCredential
{
    /// <summary>cookie 串，至少含 <c>cookie_token=</c>。</summary>
    [JsonPropertyName("cookie")]
    public string Cookie { get; set; } = "";

    /// <summary>续期用的 stoken。可以是空的——那种情况只能签到到 cookie 过期为止。</summary>
    [JsonPropertyName("stoken")]
    public string Stoken { get; set; } = "";

    /// <summary>账号 uid（ltuid / account_id 那一路）。</summary>
    [JsonPropertyName("stuid")]
    public string Stuid { get; set; } = "";

    /// <summary>mid（account_mid_v2 / ltmid_v2）。</summary>
    [JsonPropertyName("mid")]
    public string Mid { get; set; } = "";

    /// <summary>昵称。非敏感，但和凭据一起存省一次网络请求。</summary>
    [JsonPropertyName("nickname")]
    public string Nickname { get; set; } = "";

    /// <summary>
    /// 登录那一次的 device_id。**签到与续期都必须带同一个**——
    /// 2026-12-10 实测：只有 stoken 时按 cookie 算出来的 device_id 会退化成固定串，
    /// 与扫码那台设备对不上，签到直接 403。空串表示这份老凭据没记过，退回按 cookie 算。
    /// </summary>
    [JsonPropertyName("deviceId")]
    public string DeviceId { get; set; } = "";

    /// <summary>登录成功的时刻。报告里只用它说「几时登的」，不含任何凭证。</summary>
    [JsonPropertyName("at")]
    public DateTimeOffset At { get; set; }

    /// <summary>有 cookie 才算「登录过」。空壳对象不算。</summary>
    [JsonIgnore]
    public bool HasCookie => !string.IsNullOrWhiteSpace(Cookie);

    /// <summary>有 stoken 就能续期，界面上那一行据此说「到期会自动续」。</summary>
    [JsonIgnore]
    public bool CanRefresh => !string.IsNullOrWhiteSpace(Stoken);

    /// <summary>
    /// 有没有 stoken + uid 这一对。2026-12-10 实测：换 cookie_token 十条路全 -464，
    /// 但扫码回包本身就带 stoken 与 uid，拿它们拼 cookie 头可以直接签到。
    /// 所以「能签到」不再等价于「有 cookie_token」。
    /// </summary>
    [JsonIgnore]
    public bool HasStokenIdentity => !string.IsNullOrWhiteSpace(Stoken) && !string.IsNullOrWhiteSpace(Stuid);

    /// <summary>这份凭证够不够签一次：有 cookie_token，或者有 stoken + uid。</summary>
    [JsonIgnore]
    public bool CanSign => HasCookie || HasStokenIdentity;

    /// <summary>
    /// 拼成请求头里的 Cookie 值：cookie 串 + 账号标识 + stoken。
    /// 顺序按米游社那边的习惯，先 cookie 再标识再 stoken。
    /// </summary>
    public string CookieHeader()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(Cookie)) parts.Add(Cookie.Trim().TrimEnd(';'));

        if (!string.IsNullOrWhiteSpace(Stuid))
        {
            // 裸键 stuid / mid 不能省：换 cookie_token 那个接口只认裸键，
            // 只给 ltuid_v2 / ltmid_v2 这类别名时一律回 -100「登录状态失效」——
            // 看起来像 token 过期，其实是不认识这台设备（2026-12-09、12-10 两次实测）。
            parts.Add("ltuid=" + Stuid.Trim());
            parts.Add("account_id=" + Stuid.Trim());
            parts.Add("ltuid_v2=" + Stuid.Trim());
            parts.Add("account_id_v2=" + Stuid.Trim());
            parts.Add("stuid=" + Stuid.Trim());
        }

        if (!string.IsNullOrWhiteSpace(Mid))
        {
            parts.Add("ltmid=" + Mid.Trim());
            parts.Add("ltmid_v2=" + Mid.Trim());
            parts.Add("mid=" + Mid.Trim());
        }

        if (!string.IsNullOrWhiteSpace(Stoken))
        {
            parts.Add("stoken=" + Stoken.Trim());
            parts.Add("stoken_v2=" + Stoken.Trim());
        }

        return string.Join("; ", parts);
    }

    internal string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    internal static MiyousheCredential? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<MiyousheCredential>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>日志、异常、界面诊断里要打一嘴时用这个，绝不吐真值。</summary>
    public override string ToString()
        => $"米游社凭据（cookie {Redact.Presence(Cookie)}，stoken {Redact.Presence(Stoken)}）";
}
