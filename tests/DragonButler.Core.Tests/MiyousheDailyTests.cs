using System;
using DragonButler.Core.Miyoushe;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 「每天自己签一次」这个承诺的判据（v2 / B1）。
///
/// <para>
/// 这一组存在的理由很直接：界面上写着「之后每天替你签一遍」。
/// 那句承诺能不能兑现，全在 <see cref="MiyousheDaily.ShouldSign"/> 这一个布尔值上。
/// 它塞在定时器里就只能等一天才知道对不对，所以抽出来对着任意时刻问。
/// </para>
///
/// <para>
/// 日期比较一律用「现在」自己的 offset 换算上次那一刻，不碰 <c>LocalDateTime</c>。
/// 本机时区恰好等于测试数据时，两种写法永远同答案——S1 就是这么漏过去的。
/// </para>
/// </summary>
public sealed class MiyousheDailyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.FromHours(8));

    private static MiyousheStatus Ready() => new() { Enabled = true };

    [Fact]
    public void 没登录就不签()
        => Assert.False(MiyousheDaily.ShouldSign(Ready(), hasCredential: false, Now));

    [Fact]
    public void 开关关着就不签()
    {
        var status = new MiyousheStatus { Enabled = false };
        Assert.False(MiyousheDaily.ShouldSign(status, hasCredential: true, Now));
    }

    [Fact]
    public void 从没签过就签一次()
        => Assert.True(MiyousheDaily.ShouldSign(Ready(), hasCredential: true, Now));

    [Fact]
    public void 今天已经签过就不再签()
    {
        var status = Ready();
        status.Record(new SignOutcome { Ok = true, Message = "7 个版块都签了。", At = Now.AddHours(-1) });

        Assert.False(MiyousheDaily.ShouldSign(status, hasCredential: true, Now));
    }

    [Fact]
    public void 今天失败过也不再连着重试()
    {
        // 失败也记时刻。当天不重试是有意的：一分钟一次的重试等于对着米游社刷接口。
        var status = Ready();
        status.Record(new SignOutcome { Ok = false, Message = "连不上。", At = Now.AddMinutes(-5) });

        Assert.False(MiyousheDaily.ShouldSign(status, hasCredential: true, Now));
    }

    [Fact]
    public void 昨天签过今天就要签()
    {
        var status = Ready();
        status.Record(new SignOutcome { Ok = true, Message = "签了。", At = Now.AddDays(-1) });

        Assert.True(MiyousheDaily.ShouldSign(status, hasCredential: true, Now));
    }

    [Fact]
    public void 跨零点只看日期不看小时()
    {
        // 昨晚 23:00 签的，今天 10:00 已经跨天。差一小时也算跨天。
        //
        // 这里一度写成「减 10 小时」：从 10:00 往前十小时正好落在 00:00，
        // 同一天，测试反而红了——跨零点的用例必须真的跨过去。
        var status = Ready();
        DateTimeOffset last = Now.AddHours(-11);
        Assert.NotEqual(last.Date, Now.Date);

        status.Record(new SignOutcome { Ok = true, Message = "签了。", At = last });

        Assert.True(MiyousheDaily.ShouldSign(status, hasCredential: true, Now));
    }

    [Fact]
    public void 换一个时区看同一个瞬间结论不变()
    {
        // 上一刻用 -14 区记账，现在用 +08 区问。同一个瞬间，两种字面，
        // 但「是不是同一天」这件事在任何时区下都不该翻脸。
        var status = Ready();
        DateTimeOffset lastInstant = Now.AddHours(-2);
        status.Record(new SignOutcome { Ok = true, Message = "签了。", At = lastInstant.ToOffset(TimeSpan.FromHours(-14)) });

        // 先确认这两个字面确实不是同一天（否则这条测试什么也没测到）。
        Assert.NotEqual(lastInstant.Date, lastInstant.ToOffset(TimeSpan.FromHours(-14)).Date);

        // 与 Now 同一天 → 不签。
        Assert.False(MiyousheDaily.ShouldSign(status, hasCredential: true, Now));
    }

    [Fact]
    public void 没有状态对象就什么都不做()
        => Assert.False(MiyousheDaily.ShouldSign(null, hasCredential: true, Now));

    [Fact]
    public void 今天签过时那一行说清明天再签()
    {
        var status = Ready();
        status.Record(new SignOutcome { Ok = true, Message = "签了。", At = Now.AddHours(-1) });

        string text = MiyousheDaily.Describe(status, hasCredential: true, Now);

        Assert.Contains("明天", text, StringComparison.Ordinal);
    }

    [Fact]
    public void 今天还没签时那一行说会补()
    {
        var status = Ready();
        status.Record(new SignOutcome { Ok = true, Message = "签了。", At = Now.AddDays(-2) });

        Assert.Contains("今天还没签", MiyousheDaily.Describe(status, hasCredential: true, Now),
            StringComparison.Ordinal);
    }

    [Fact]
    public void 开关关着时那一行说的是关着()
    {
        var status = new MiyousheStatus { Enabled = false };

        Assert.Contains("关着", MiyousheDaily.Describe(status, hasCredential: true, Now),
            StringComparison.Ordinal);
    }

    [Fact]
    public void 没登录时那一行是空的()
        => Assert.Equal("", MiyousheDaily.Describe(Ready(), hasCredential: false, Now));
}
