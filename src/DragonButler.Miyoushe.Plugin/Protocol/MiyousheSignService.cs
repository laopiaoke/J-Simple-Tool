using Miyoushe.Plugin.Protocol;

namespace Miyoushe.Plugin.Protocol;

/// <summary>
/// 签一次米游社（v2 / B1）。
///
/// <para>
/// 顺序是有讲究的，别调：
/// </para>
/// <list type="number">
/// <item>没有凭证 → 直接回「还没登录」，<b>不发任何请求</b>。任务书写死「不许用假数据继续」，
///   这里就是那条要求的落点。</item>
/// <item>有 stoken 就先换 cookie_token。<b>换不成不算死</b>——手上那份可能还没过期，
///   接着拿它去签，签不成再报，比一上来就拦下来更贴合实际。</item>
/// <item>补昵称。查不到不影响签到，所以失败就当没说。</item>
/// <item>签到。</item>
/// </list>
///
/// <para>
/// <b>这一层不写日志文件</b>：只返回结果，写不写、写哪里由界面层决定。这样
/// 「日志里不许出现凭证」只有一处需要守（<c>MiyousheJournal</c>），不用在每个分支里各守一遍。
/// </para>
/// </summary>
public static class MiyousheSignService
{
    /// <summary>
    /// 签一次。<paramref name="store"/> 给的是读写凭证的通道，签完拿了新 cookie 会写回去。
    /// </summary>
    /// <param name="cred">主程序交给本次调用的凭证。null 表示没登录。</param>
    /// <param name="onSaved">续期或补昵称之后要回写给主程序。可以为 null。</param>
    public static async Task<SignOutcome> RunAsync(
        MiyousheCredential? cred,
        Func<MiyousheCredential, Task>? onSaved,
        CancellationToken token)
    {
        if (cred == null || !cred.CanSign)
            return SignOutcome.Login("还没登录米游社。");

        bool refreshed = false;

        // 步骤 2：续期。手上连 cookie_token 都没有时不去续——2026-12-10 实测那种情况
        // 十条换法一律 -464，续一次要白等十轮请求，签到还等着；直接拿 stoken 去试更快。
        if (cred.CanRefresh && cred.HasCookie)
        {
            var (ok, fresh, why) = await MiyousheApi
                .RefreshCookieTokenAsync(cred, token, cred.DeviceId)
                .ConfigureAwait(false);
            if (ok && fresh.Length > 0)
            {
                cred.Cookie = MiyousheApi.ReplaceCookieToken(cred.Cookie, fresh);
                cred.At = DateTimeOffset.Now;
                if (onSaved != null) await onSaved(cred).ConfigureAwait(false);
                refreshed = true;
            }
            else if (why.Length > 0)
            {
                // 续期失败继续往下走：手上这份也许还能用，签不动的时候那句话更准确。
            }
        }

        string cookie = cred.CookieHeader();

        // 步骤 3：昵称。
        string nickname = cred.Nickname;
        if (nickname.Length == 0)
        {
            string? looked = await MiyousheApi
                .NicknameAsync(cookie, token, cred.DeviceId)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(looked))
            {
                nickname = looked.Trim();
                cred.Nickname = nickname;
                if (onSaved != null) await onSaved(cred).ConfigureAwait(false);
            }
        }

        // 步骤 4：签到。
        var (signOk, message, coin) = await MiyousheApi.SignInAsync(
            cookie, MiyousheDs.DefaultGids, token, cred.DeviceId).ConfigureAwait(false);

        return new SignOutcome
        {
            Ok = signOk,
            NeedLogin = !signOk && IsCredentialProblem(message),
            Message = message,
            Nickname = nickname,
            Coin = coin,
            Refreshed = refreshed,
        };
    }

    /// <summary>
    /// 这句失败是不是「凭证没了」这一档。是的话界面要摆「扫码登录」而不是「重试」。
    ///
    /// <para>
    /// 判据是接口层翻译过的那几句话：登录态过期、401/403。这里读的是我们自己写的中文，
    /// 不是服务端原文，所以不用担心措辞漂移。
    /// </para>
    /// </summary>
    public static bool IsCredentialProblem(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;
        return message.Contains("登录态过期", StringComparison.Ordinal)
            || message.Contains("重新登录", StringComparison.Ordinal)
            || message.Contains("凭证", StringComparison.Ordinal);
    }
}
