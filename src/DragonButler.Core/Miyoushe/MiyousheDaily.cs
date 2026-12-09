namespace DragonButler.Core.Miyoushe;

/// <summary>
/// 「现在该不该自动签一次」的判据（v2 / B1）。
///
/// <para>
/// 这个判断单独抽出来，是因为它必须能在测试里对着任意时刻问一遍：
/// 界面上的「每天自己签一次」是承诺，而承诺能不能兑现全看这里。
/// 塞进定时器里就只能在真机上等一天才知道对不对。
/// </para>
///
/// <para>
/// <b>只判四件事，多一条都不判</b>：开关开着、手上有凭证、今天还没签过、现在不是正在签。
/// 「上次失败要不要重试」不在这一层——失败也记了时刻（<see cref="MiyousheStatus.LastAt"/>），
/// 当天不再连着重试，第二天照常签。重试会变成对着米游社刷接口，那是风控的入口。
/// </para>
///
/// <para>
/// <b>钟面</b>：拿 <paramref name="now"/> 自己的 offset 去换算上次那一刻，
/// 两边一定是同一套钟面。用 <c>LastAt.LocalDateTime</c> 比 <c>now.LocalDateTime</c>
/// 在本机会得到同样的答案，换个时区就跑偏——这条在 S1 已经吃过一次亏。
/// </para>
/// </summary>
public static class MiyousheDaily
{
    /// <summary>
    /// 现在该不该签。<paramref name="hasCredential"/> 由调用方看着磁盘给，
    /// 这一层不碰文件系统。
    /// </summary>
    public static bool ShouldSign(MiyousheStatus? status, bool hasCredential, DateTimeOffset now)
    {
        if (status == null) return false;
        if (!status.Enabled) return false;
        if (!hasCredential) return false;

        // 从没签过：第一次登录之后立刻补一次，用户不用等到第二天。
        if (!status.HasRun) return true;

        DateTimeOffset last = status.LastAt.ToOffset(now.Offset);
        return last.Date < now.Date;
    }

    /// <summary>
    /// 说给用户听的下一步：「今天几点签的 / 明天什么时候签」。
    ///
    /// <para>
    /// 界面上要能回答「它到底还会不会动」。只说「已登录」等于把这个问题留给用户自己猜。
    /// </para>
    /// </summary>
    public static string Describe(MiyousheStatus? status, bool hasCredential, DateTimeOffset now)
    {
        if (status == null || !hasCredential) return "";
        if (!status.Enabled) return "自动签到关着，要签点上面那颗按钮。";

        if (!status.HasRun) return "还没签过，开着管家就会补一次。";

        DateTimeOffset last = status.LastAt.ToOffset(now.Offset);
        if (last.Date == now.Date)
            return $"今天 {last:HH:mm} 签过了，明天再签。";

        return "今天还没签，开着管家就会补。";
    }
}
