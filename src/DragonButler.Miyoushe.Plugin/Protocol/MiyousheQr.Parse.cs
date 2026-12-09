using System.Net;
using System.Text;
using System.Text.Json;

namespace Miyoushe.Plugin.Protocol;

/// <summary>
/// 米游社扫码登录的第三半：把回包读成凭据。
///
/// <para>
/// 拆出来的理由只有一条：<c>MiyousheQr.Swap.cs</c> 原来 23.9 KB，超过仓库 20 KB 的闸门。
/// 切在「怎么换（网络请求）」与「怎么读（回包解析）」之间——
/// 米游社改字段名动的是本文件，改接口动的是那一半。
/// </para>
///
/// <para>
/// <b>这里最贵的一课</b>：官方回包只用 <c>token_type</c> 的数字，不给名字。
/// 1 = stoken、2 = ltoken、4 = cookie_token。认不出的数字原样带出去，<b>不要猜成 stoken</b>——
/// 猜错会拿 ltoken 去换 cookie_token，回的是 -3503「设备可疑」，看起来像风控其实是自己认错字段。
/// </para>
/// </summary>
public static partial class MiyousheQr
{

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
