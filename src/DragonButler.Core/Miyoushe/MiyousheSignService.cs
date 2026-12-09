using DragonButler.Core.Miyoushe;

namespace DragonButler.Core.Miyoushe;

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
    /// <param name="store">凭证通道。<c>Load()</c> 返回 null 就是没登录。</param>
    /// <param name="onSaved">写回之后要做什么（比如刷一下界面上的昵称）。可以为 null。</param>
    public static async Task<SignOutcome> RunAsync(
        ICredentialStore store,
        Action<MiyousheCredential>? onSaved,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(store);

        MiyousheCredential? cred = store.Load();
        if (cred == null || !cred.HasCookie)
            return SignOutcome.Login("还没登录米游社。");

        bool refreshed = false;

        // 步骤 2：续期。
        if (cred.CanRefresh)
        {
            var (ok, fresh, why) = await MiyousheApi.RefreshCookieTokenAsync(cred, token).ConfigureAwait(false);
            if (ok && fresh.Length > 0)
            {
                cred.Cookie = MiyousheApi.ReplaceCookieToken(cred.Cookie, fresh);
                cred.At = DateTimeOffset.Now;
                store.Save(cred);
                onSaved?.Invoke(cred);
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
            string? looked = await MiyousheApi.NicknameAsync(cookie, token).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(looked))
            {
                nickname = looked.Trim();
                cred.Nickname = nickname;
                store.Save(cred);
                onSaved?.Invoke(cred);
            }
        }

        // 步骤 4：签到。
        var (signOk, message, coin) = await MiyousheApi.SignInAsync(
            cookie, MiyousheApi.DefaultGids, token).ConfigureAwait(false);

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

/// <summary>
/// 凭证的读写通道。之所以抽成接口，是为了让签到流程能拿假凭证跑测试——
/// 真凭证只在这一层的实现里出现，测试代码里一个字都不写。
/// </summary>
public interface ICredentialStore
{
    /// <summary>读。没有就是 null。</summary>
    MiyousheCredential? Load();

    /// <summary>写。签名不变，实现自己决定落到哪。</summary>
    void Save(MiyousheCredential credential);
}

/// <summary>
/// 落到磁盘上的那一份：路径固定，内容 DPAPI 加密。
/// </summary>
public sealed class FileCredentialStore : ICredentialStore
{
    private readonly string _path;

    /// <summary>用默认路径（<c>%LocalAppData%\DragonButler\v2\miyoushe.secret</c>）。</summary>
    public FileCredentialStore() : this(CredentialVault.ResolvePath())
    {
    }

    /// <summary>指定路径。测试用临时目录。</summary>
    public FileCredentialStore(string path) => _path = path;

    /// <summary>这份文件在哪。</summary>
    public string Path => _path;

    public MiyousheCredential? Load() => CredentialVault.Load(_path);

    public void Save(MiyousheCredential credential) => CredentialVault.Save(_path, credential);
}
