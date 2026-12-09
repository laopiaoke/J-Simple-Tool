namespace DragonButler.Core.Miyoushe;

/// <summary>
/// 签一次米游社的结果（v2 / B1）。
///
/// <para>
/// <see cref="Message"/> 一定是一句能直接贴到界面上的话；<see cref="NeedLogin"/> 单独拎出来，
/// 是因为「没登录」和「签失败」对用户意味着完全不同的下一步——前者要点「扫码登录」，
/// 后者只需要等一会儿再试。界面靠这个布尔值决定摆哪个按钮，不靠去猜文案里有没有「登录」两个字。
/// </para>
/// </summary>
public sealed class SignOutcome
{
    /// <summary>签成了没有。没登录算 false，同时 <see cref="NeedLogin"/> 为 true。</summary>
    public bool Ok { get; init; }

    /// <summary>是不是「缺凭证、要用户扫码」这一档。</summary>
    public bool NeedLogin { get; init; }

    /// <summary>一句话，直接显示。</summary>
    public string Message { get; init; } = "";

    /// <summary>这一趟发生在什么时候。</summary>
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;

    /// <summary>这次登录的是谁。拿不到就是空串（不影响签到）。</summary>
    public string Nickname { get; init; } = "";

    /// <summary>米游币加了多少。0 表示没加或者没报。</summary>
    public int Coin { get; init; }

    /// <summary>这一趟有没有用 stoken 换过 cookie_token。</summary>
    public bool Refreshed { get; init; }

    /// <summary>造一个「还没登录」的结果。</summary>
    public static SignOutcome Login(string why) => new()
    {
        Ok = false,
        NeedLogin = true,
        Message = why,
    };
}
