namespace DragonButler.Core.Miyoushe;

/// <summary>
/// 米游社的非敏感状态，记在 shell.json 里（v2 / B1）。
///
/// <para>
/// <b>红线：凭证绝不进这里。</b>这个对象会跟着 <c>shell.json</c> 明文躺在
/// <c>%LocalAppData%</c> 里，任何人打开就是一目了然。所以只放「上次什么时候签的、
/// 结果是什么、下次什么时候该签」——这些都是用户自己在界面上看得见的东西。
/// 真正要保密的那几样（cookie / stoken / stuid / mid）走 <see cref="CredentialVault"/>，
/// 那条路是 DPAPI 加过密的。
/// </para>
///
/// <para>
/// <see cref="LastResult"/> 写进去之前要过 <see cref="Redact.Line"/>：签到接口的回包
/// 万一哪天把某个字段回显进 message，这里不至于把它抄进一个明文文件。
/// </para>
/// </summary>
public sealed class MiyousheStatus
{
    /// <summary>要不要在界面上提供签到。默认关——它是联网动作，不该出厂就替用户打开。</summary>
    public bool Enabled { get; set; }

    /// <summary>上次签的结果，一句话。没签过就是空串。</summary>
    public string LastResult { get; set; } = "";

    /// <summary>上次签的时刻。没签过就是 <see cref="DateTimeOffset.MinValue"/>。</summary>
    public DateTimeOffset LastAt { get; set; } = DateTimeOffset.MinValue;

    /// <summary>上次签成没成。没签过按 false 算。</summary>
    public bool LastOk { get; set; }

    /// <summary>上次登录的是谁（昵称）。空串表示不知道。</summary>
    public string Nickname { get; set; } = "";

    /// <summary>签过没有。</summary>
    public bool HasRun => LastAt > DateTimeOffset.MinValue;

    /// <summary>「上次：今天 09:12 签到成功」这样的说法；没签过返回空串。</summary>
    public string DescribeLast()
    {
        if (!HasRun) return "";
        string when = LastAt.LocalDateTime.Date == DateTimeOffset.Now.LocalDateTime.Date
            ? LastAt.LocalDateTime.ToString("HH:mm")
            : LastAt.LocalDateTime.ToString("M月d日 HH:mm");
        string what = Redact.Line(LastResult);
        return what.Length > 0 ? $"上次：{when}　{what}" : $"上次：{when}";
    }

    /// <summary>把一次结果记进来。凭证不在这一层，所以这里没什么可泄漏的。</summary>
    public void Record(SignOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        LastAt = outcome.At;
        LastOk = outcome.Ok;
        LastResult = Redact.Line(outcome.Message);
        if (outcome.Nickname.Length > 0) Nickname = outcome.Nickname;
    }
}
