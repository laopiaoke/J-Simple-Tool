using DragonButler.Core.M2;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// v2 / U0：到点了但 BetterGI 正在跑，这一轮怎么算。
///
/// <para>
/// 以前这里是硬跳过，一个提示都没有——用户第二天看排班表只知道「跳过」，
/// 不知道当时有没有问过他。改成问一句，答什么就是什么，答案要能进留痕。
/// </para>
/// </summary>
public sealed class BusyAtDueTests
{
    [Fact]
    public void 没在跑就照常开跑()
    {
        BusyAtDueResult r = BusyAtDue.Resolve(alreadyRunning: false, answer: null, ruleName: "02:00");

        Assert.Equal(BusyDecision.Continue, r.Decision);
        Assert.Contains("照常", r.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void 在跑而用户选继续_就继续而且留痕写明是他选的()
    {
        BusyAtDueResult r = BusyAtDue.Resolve(alreadyRunning: true, answer: true, ruleName: "02:00");

        Assert.Equal(BusyDecision.Continue, r.Decision);
        Assert.Contains("你选择继续", r.Note, StringComparison.Ordinal);
        Assert.Contains("02:00", r.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void 在跑而用户选跳过_就跳过而且留痕写明是他选的()
    {
        BusyAtDueResult r = BusyAtDue.Resolve(alreadyRunning: true, answer: false, ruleName: "02:00");

        Assert.Equal(BusyDecision.Skip, r.Decision);
        Assert.Contains("你说这次跳过", r.Note, StringComparison.Ordinal);
        Assert.Contains("02:00", r.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void 在跑但没问到人_按跳过处理并且如实说没问到()
    {
        // 探针模式、或者窗口还没建起来的时候弹不出框。那种情况不能假装问过，
        // 也不能默默照跑——两趟同时开会在同一台判定机上互相覆盖留痕。
        BusyAtDueResult r = BusyAtDue.Resolve(alreadyRunning: true, answer: null, ruleName: "03:30");

        Assert.Equal(BusyDecision.Skip, r.Decision);
        Assert.Contains("没能问到你", r.Note, StringComparison.Ordinal);
        Assert.Contains("03:30", r.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void 问的时候说人话而不是报错码()
    {
        Assert.Contains("BetterGI", BusyAtDue.Question, StringComparison.Ordinal);
        Assert.Contains("跳过", BusyAtDue.Question, StringComparison.Ordinal);
        Assert.Contains("继续", BusyAtDue.Question, StringComparison.Ordinal);
        Assert.DoesNotContain("Error", BusyAtDue.Question, StringComparison.Ordinal);
    }
}
