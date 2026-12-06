using System;
using System.Collections.Generic;
using System.Linq;
using DragonButler.Core.M1;
using DragonButler.Core.M2;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 多班次的表。和 <see cref="ScheduleClockTests"/> 守的是同一件事的两半：
/// 那边守「一个点别响两次」，这边守「好几个点各响各的，且不同时开两趟」。
/// </summary>
public sealed class ShiftClockTests
{
    private static DateTimeOffset At(int hour, int minute) =>
        new(2026, 12, 6, hour, minute, 0, TimeSpan.FromHours(8));

    private static RuleDefinition Shift(string id, string time, bool enabled = true)
    {
        return new RuleDefinition
        {
            Id = id,
            Name = id,
            Enabled = enabled,
            Trigger = RuleTrigger.AtTime(time),
            Actions = new List<RuleAction> { RuleAction.Of(RuleActionKind.StartRun) },
        };
    }

    [Fact]
    public void 刚排好不会立刻响()
    {
        var clock = new ShiftClock();
        var rules = new List<RuleDefinition> { Shift("custom-1", "02:00") };

        clock.Reset(rules, At(3, 0));
        ShiftTick tick = clock.Check(rules, At(3, 0), busy: false);

        Assert.Empty(tick.Due);
        Assert.Empty(tick.SkippedBusy);
        Assert.False(tick.Anything);
        Assert.Equal(At(2, 0).AddDays(1), clock.Next["custom-1"]);
    }

    [Fact]
    public void 到点交出去并推到明天()
    {
        var clock = new ShiftClock();
        var rules = new List<RuleDefinition> { Shift("custom-1", "02:00") };
        clock.Reset(rules, At(1, 0));

        ShiftTick tick = clock.Check(rules, At(2, 0), busy: false);

        Assert.Single(tick.Due);
        Assert.Equal("custom-1", tick.Due[0].Id);
        Assert.Equal(At(2, 0).AddDays(1), clock.Next["custom-1"]);

        // 同一分钟里再探一次不该又响：这就是「先推到明天再判」的意义。
        Assert.Empty(clock.Check(rules, At(2, 0).AddSeconds(30), busy: false).Due);
        Assert.Empty(clock.Check(rules, At(2, 0).AddSeconds(59), busy: false).Due);
    }

    [Fact]
    public void 上一趟还在跑就只记跳过不交出去()
    {
        var clock = new ShiftClock();
        var rules = new List<RuleDefinition> { Shift("custom-1", "02:00") };
        clock.Reset(rules, At(1, 0));

        ShiftTick tick = clock.Check(rules, At(2, 0), busy: true);

        Assert.Empty(tick.Due);
        Assert.Single(tick.SkippedBusy);
        // 跳过也要推明天，否则一忙起来每分钟都报一次跳过。
        Assert.Equal(At(2, 0).AddDays(1), clock.Next["custom-1"]);
        Assert.Empty(clock.Check(rules, At(2, 0).AddSeconds(30), busy: true).SkippedBusy);
    }

    [Fact]
    public void 关掉的班次到点也不响()
    {
        var clock = new ShiftClock();
        var rules = new List<RuleDefinition> { Shift("custom-1", "02:00", enabled: false) };
        clock.Reset(rules, At(1, 0));

        ShiftTick tick = clock.Check(rules, At(2, 0), busy: false);

        Assert.Empty(tick.Due);
        Assert.Empty(tick.SkippedBusy);
    }

    [Fact]
    public void 两个班次同一分钟一起交出去()
    {
        var clock = new ShiftClock();
        var rules = new List<RuleDefinition>
        {
            Shift("custom-1", "02:00"),
            Shift("custom-2", "02:00"),
        };
        clock.Reset(rules, At(1, 0));

        ShiftTick tick = clock.Check(rules, At(2, 0), busy: false);

        Assert.Equal(new[] { "custom-1", "custom-2" }, tick.Due.Select(r => r.Id).OrderBy(x => x).ToArray());
    }

    [Fact]
    public void 删掉的班次不再占着表()
    {
        var clock = new ShiftClock();
        clock.Reset(new List<RuleDefinition> { Shift("custom-1", "02:00"), Shift("custom-2", "03:00") }, At(1, 0));
        Assert.Equal(2, clock.Next.Count);

        clock.Check(new List<RuleDefinition> { Shift("custom-1", "02:00") }, At(1, 30), busy: false);

        Assert.Single(clock.Next);
        Assert.True(clock.Next.ContainsKey("custom-1"));
    }

    [Fact]
    public void 新加的班次先排上这一拍不响()
    {
        var clock = new ShiftClock();
        clock.Reset(new List<RuleDefinition> { Shift("custom-1", "02:00") }, At(1, 0));

        var withNew = new List<RuleDefinition> { Shift("custom-1", "02:00"), Shift("custom-2", "01:00") };
        ShiftTick tick = clock.Check(withNew, At(1, 0), busy: false);

        Assert.Empty(tick.Due);
        Assert.Equal(At(1, 0).AddDays(1), clock.Next["custom-2"]);
    }

    [Fact]
    public void 手动改过时间之后按新时间排()
    {
        var clock = new ShiftClock();
        RuleDefinition rule = Shift("custom-1", "02:00");
        clock.Reset(new List<RuleDefinition> { rule }, At(1, 0));

        rule.Trigger = RuleTrigger.AtTime("05:00");
        clock.Reschedule(rule, At(1, 0));

        Assert.Equal(At(5, 0), clock.Next["custom-1"]);
        Assert.Single(clock.Check(new List<RuleDefinition> { rule }, At(5, 0), busy: false).Due);
    }

    [Fact]
    public void 时间看不懂的班次不排期也不响()
    {
        var clock = new ShiftClock();
        var rules = new List<RuleDefinition> { Shift("custom-1", "二十五点") };

        clock.Reset(rules, At(1, 0));
        ShiftTick tick = clock.Check(rules, At(1, 30), busy: false);

        Assert.Empty(clock.Next);
        Assert.False(tick.Anything);
    }

    [Fact]
    public void 清空之后什么都不响()
    {
        var clock = new ShiftClock();
        var rules = new List<RuleDefinition> { Shift("custom-1", "02:00") };
        clock.Reset(rules, At(1, 0));

        clock.Clear();

        Assert.Empty(clock.Next);
        Assert.False(clock.Check(rules, At(2, 0), busy: false).Anything);
    }
}
