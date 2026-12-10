using System;
using System.Threading;
using System.Threading.Tasks;

namespace Miyoushe.Plugin.Protocol;

/// <summary>
/// 「拿一份能签到的 cookie_token」这件事本身。
///
/// <para>
/// <b>为什么要单独一层</b>：换票有两条路，走哪条、失败了怎么说话，是策略不是协议。
/// 把它从 <c>MiyousheQrSession</c> 里抽出来，才能在不联网的情况下测「passport 失败了
/// 会不会退回老路」「两条都失败时那句话里有没有把两条的原因都带上」。
/// </para>
///
/// <para>
/// <b>顺序</b>：先 passport（一次），失败再走老路（那条自带版本阶梯）。
/// 2026-12-10 实验 A 证明 passport 端点对死 stoken 会如实回 <c>-100</c>，
/// 而老路对着同一份死 stoken 回 <c>-464</c>（它先过客户端身份、走不到 token 效验）。
/// 顺序反过来就永远先吃一条没有信息量的 -464，日志里看不出到底是号的问题还是版本的问题。
/// </para>
/// </summary>
public static class MiyousheTokenExchange
{
    /// <summary>这一次的票是从哪条路换来的。用户可见的说明与日志都按它选措辞。</summary>
    public enum Route
    {
        /// <summary>没换到。</summary>
        None = 0,

        /// <summary>passport 端点（<see cref="MiyoushePassportExchange"/>）。</summary>
        Passport = 1,

        /// <summary>老路 <c>getCookieAccountInfoBySToken</c>（带版本阶梯）。</summary>
        Legacy = 2,
    }

    /// <summary>两条路各自的回话。<c>Note</c> 只说结果，不含 token。</summary>
    public readonly record struct Outcome(string Token, Route Via, string Note);

    /// <summary>
    /// 换一张 cookie_token。**不抛**：两条路都失败时返回 <see cref="Route.None"/> 与一句
    /// 把两条原因都带上的人话，交给调用方决定是「存 stoken 直签」还是判失败。
    /// </summary>
    /// <param name="credential">手上这份凭证，至少要 stoken。</param>
    /// <param name="deviceId">扫码那一次的 device_id；换一个服务端就当成另一台设备。</param>
    /// <param name="passport">passport 换票。生产传 <see cref="MiyoushePassportExchange.ExchangeAsync"/>。</param>
    /// <param name="legacy">老路换票。生产传 <see cref="MiyousheApi.RefreshCookieTokenAsync"/>。</param>
    /// <param name="token">取消。</param>
    public static async Task<Outcome> AcquireAsync(
        MiyousheCredential credential,
        string? deviceId,
        Func<string, string, string, CancellationToken, Task<(int Http, int Retcode, string Message, string CookieToken)>> passport,
        Func<MiyousheCredential, CancellationToken, string?, Task<(bool Ok, string CookieToken, string Message)>> legacy,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(passport);
        ArgumentNullException.ThrowIfNull(legacy);

        if (credential.Stoken.Length == 0)
            return new Outcome("", Route.None, "没有 stoken，换不了签到凭证。");

        string device = string.IsNullOrWhiteSpace(deviceId)
            ? credential.DeviceId
            : deviceId.Trim();

        // ---- 一、passport（只打一次，不做阶梯）----
        string passportNote = "";
        try
        {
            var (http, code, message, fresh) =
                await passport(credential.Stoken, credential.Mid, device, token).ConfigureAwait(false);

            if (fresh.Length > 0)
                return new Outcome(fresh, Route.Passport, "passport 换票成功。");

            passportNote = http != 200
                ? "passport→HTTP " + http
                : "passport→" + code + "（" + Redact.Line(message) + "）";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            passportNote = "passport→" + Redact.Line(ex.Message);
        }

        // ---- 二、老路（自带版本阶梯）----
        try
        {
            var (ok, fresh, why) = await legacy(credential, token, device).ConfigureAwait(false);
            if (ok && fresh.Length > 0)
                return new Outcome(fresh, Route.Legacy, "老路换票成功。");

            string legacyNote = why.Length > 0 ? Redact.Line(why) : "老路没给 cookie_token";
            return new Outcome("", Route.None, passportNote + "；" + legacyNote);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new Outcome("", Route.None,
                passportNote + "；老路→" + Redact.Line(ex.Message));
        }
    }
}
