using System;
using System.Collections.Generic;
using System.Linq;
using DragonButler.Core.M2;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 排班表的投影与判冲突。
///
/// <para>
/// 这一组守的是「表上写的和引擎跑的必须是同一件事」：表不自己存时间，
/// 全部从规则表投影出来；冲突判断只拦「一定什么都不做」的那种。
/// </para>
/// </summary>
public sealed class SchedulePlanTests
{
    private static DateTimeOffset At(int hour, int minute) =>
        new(2026, 12, 6, hour, minute, 0, TimeSpan.FromHours(8));

    private static RuleDefinition Shift(
        string id,
        string time,
        bool enabled = true,
        params RuleActionKind[] actions)
    {
        return new RuleDefinition
        {
            Id = id,
            Name = SchedulePlan.DefaultName(time, actions.Length > 0 ? actions[0] : RuleActionKind.StartRun),
            Enabled = enabled,
            Trigger = RuleTrigger.AtTime(time),
            Actions = actions.Select(RuleAction.Of).ToList(),
        };
    }

    private static RuleDefinition RunFinished(string id)
    {
        return new RuleDefinition
        {
            Id = id,
            Name = id,
            Enabled = true,
            Trigger = RuleTrigger.RunFinished(),
            Actions = new List<RuleAction> { RuleAction.Of(RuleActionKind.Shutdown) },
        };
    }

    [Fact]
    public void 只有到点的规则才上排班表()
    {
        var rules = new List<RuleDefinition>
        {
            Shift("custom-1", "03:00", true, RuleActionKind.StartRun),
            RunFinished("after-run"),
            new RuleDefinition { Id = "manual", Name = "手动", Trigger = RuleTrigger.Manual(), Actions = new List<RuleAction> { RuleAction.Of(RuleActionKind.Mute) } },
        };

        var rows = SchedulePlan.Rows(rules);

        Assert.Single(rows);
        Assert.Equal("custom-1", rows[0].RuleId);
    }

    [Fact]
    public void 按时间升序排_同一分钟按标识排()
    {
        var rules = new List<RuleDefinition>
        {
            Shift("custom-3", "05:00", true, RuleActionKind.Shutdown),
            Shift("custom-2", "02:00", true, RuleActionKind.Mute),
            Shift("custom-1", "02:00", true, RuleActionKind.StartRun),
        };

        var rows = SchedulePlan.Rows(rules);

        Assert.Equal(new[] { "custom-1", "custom-2", "custom-3" }, rows.Select(r => r.RuleId).ToArray());
        Assert.Equal(new[] { "02:00", "02:00", "05:00" }, rows.Select(r => r.Time).ToArray());
    }

    [Fact]
    public void 时间写成两千这种也收成带冒号的()
    {
        var rules = new List<RuleDefinition> { Shift("custom-1", "2000", true, RuleActionKind.StartRun) };

        var row = SchedulePlan.Rows(rules)[0];

        Assert.Equal("20:00", row.Time);
    }

    [Fact]
    public void 内置那条标成不在这里编辑()
    {
        var rules = new List<RuleDefinition>
        {
            Shift(RuleSeed.DailyRunId, "02:00", true, RuleActionKind.StartRun),
            Shift("custom-1", "03:00", true, RuleActionKind.Shutdown),
        };

        var rows = SchedulePlan.Rows(rules);

        Assert.False(rows.First(r => r.RuleId == RuleSeed.DailyRunId).EditedHere);
        Assert.True(rows.First(r => r.RuleId == "custom-1").EditedHere);
        Assert.Contains("同一个时间只留一个入口", SchedulePlan.BuiltInHint);
    }

    [Fact]
    public void 头条说清楚今晚几个点()
    {
        var rows = SchedulePlan.Rows(new List<RuleDefinition>
        {
            Shift("custom-1", "02:00", true, RuleActionKind.StartRun),
            Shift("custom-2", "03:30", true, RuleActionKind.Shutdown),
            Shift("custom-3", "04:00", false, RuleActionKind.Mute),
        });

        // custom-3（04:00）是关着的，行照样画在表上，所以要顺带交代一句还有几个关着；
        // 只说「今晚 2 个点」会让用户以为自己少了一行。
        Assert.Equal("今晚 2 个点：02:00 · 03:30（另有 1 个关着）", SchedulePlan.DescribeSummary(rows));
        Assert.Equal("还没有排班。", SchedulePlan.DescribeSummary(Array.Empty<ScheduleRow>()));
    }

    [Fact]
    public void 排了但全关着_摘要不能说还没有排班()
    {
        // 表照着 Rows 渲染（关着的也画出来），摘要不能只数开着的那些——
        // 否则屏幕上明明有一行 02:00，摘要却写「还没有排班。」，自相矛盾。
        var rows = new List<ScheduleRow>
        {
            new("daily-run", "每天定时跑一条龙", "02:00", false,
                new List<RuleActionKind> { RuleActionKind.StartRun }, false, ""),
        };

        Assert.Equal("排了 1 个点，现在关着：02:00", SchedulePlan.DescribeSummary(rows));

        rows.Add(new("custom-1", "自定义", "03:30", false,
            new List<RuleActionKind> { RuleActionKind.StartRun }, true, ""));
        Assert.Equal("排了 2 个点，现在都关着：02:00 · 03:30", SchedulePlan.DescribeSummary(rows));
    }

    [Fact]
    public void 有一部分关着_摘要要点出还有几个关着()
    {
        var rows = new List<ScheduleRow>
        {
            new("daily-run", "每天定时跑一条龙", "02:00", true,
                new List<RuleActionKind> { RuleActionKind.StartRun }, false, ""),
            new("custom-1", "自定义", "03:30", false,
                new List<RuleActionKind> { RuleActionKind.StartRun }, true, ""),
        };

        Assert.Equal("今晚 1 个点：02:00（另有 1 个关着）", SchedulePlan.DescribeSummary(rows));
    }
    [Fact]
    public void 同一分钟同样的动作要拦住()
    {
        var rules = new List<RuleDefinition> { Shift("custom-1", "02:00", true, RuleActionKind.StartRun) };
        RuleDefinition candidate = Shift("custom-2", "02:00", true, RuleActionKind.StartRun);

        RuleCheck check = SchedulePlan.Check(rules, candidate);

        Assert.False(check.Ok);
        Assert.Contains("已经有一条", check.Message);
        Assert.Contains("换个时间", check.Message);
    }

    [Fact]
    public void 同一分钟不同动作只提醒不拦()
    {
        var rules = new List<RuleDefinition> { Shift("custom-1", "02:00", true, RuleActionKind.StartRun) };
        RuleDefinition candidate = Shift("custom-2", "02:00", true, RuleActionKind.Shutdown);

        RuleCheck check = SchedulePlan.Check(rules, candidate);

        Assert.True(check.Ok);
        Assert.Contains("连着做", check.Message);
    }

    [Fact]
    public void 关机没放最后这种规则照样拦()
    {
        var candidate = new RuleDefinition
        {
            Id = "custom-9",
            Name = "坏规则",
            Enabled = true,
            Trigger = RuleTrigger.AtTime("02:00"),
            Actions = new List<RuleAction> { RuleAction.Of(RuleActionKind.Shutdown), RuleAction.Of(RuleActionKind.StartRun) },
        };

        RuleCheck check = SchedulePlan.Check(Array.Empty<RuleDefinition>(), candidate);

        Assert.False(check.Ok);
        Assert.Equal(RuleValidator.ShutdownNotLast, check.Message);
    }

    [Fact]
    public void 新班次的标识不会和内置的撞()
    {
        var rules = new List<RuleDefinition>
        {
            Shift(RuleSeed.DailyRunId, "02:00", true, RuleActionKind.StartRun),
            Shift("custom-1", "03:00", true, RuleActionKind.StartRun),
        };

        Assert.Equal("custom-2", SchedulePlan.NextId(rules));
        Assert.Equal("custom-1", SchedulePlan.NextId(Array.Empty<RuleDefinition>()));
    }

    [Fact]
    public void 记过之后就认得今天跑过()
    {
        RuleDefinition rule = Shift("custom-1", "02:00", true, RuleActionKind.StartRun);

        Assert.False(SchedulePlan.HasRunToday(rule.LastFiredAt, At(3, 0)));
        Assert.Equal("", SchedulePlan.DescribeFired(SchedulePlan.Rows(new[] { rule })[0], At(3, 0)));

        SchedulePlan.MarkFired(rule, At(2, 0));

        Assert.Equal("2026-12-06T02:00", rule.LastFiredAt);
        Assert.True(SchedulePlan.HasRunToday(rule.LastFiredAt, At(3, 0)));
        Assert.Equal("今天 02:00 跑过", SchedulePlan.DescribeFired(SchedulePlan.Rows(new[] { rule })[0], At(3, 0)));
    }

    [Fact]
    public void 写入和比较用同一套钟面_跟机器时区无关()
    {
        // 这条钉的就是 2026-12-06 那次 CI 红：MarkFired 记的是传进来那一刻它自己的钟面，
        // HasRunToday 以前却去比 now.LocalDateTime（这台机器的本地日）。本机是 +08、测试数据
        // 也是 +08，两种写法永远得出同一个答案，所以本地跑多少遍都发现不了；CI 容器是 UTC
        // 才翻车。要在这里复现，就必须造一个「钟面日 ≠ 机器本地日」的时刻。
        //
        // 做法：先取本机今天 00:30 那个瞬间，再把同一个瞬间换算成 -14 小时的钟面表达。
        // 同一瞬间、两种字面：钟面日是昨天，机器本地日是今天。旧写法拿"机器本地日"去比，
        // 必然把刚记下的一条判成"不是今天"；新写法两边都用钟面，答案才稳定。
        // -14 小时是能表达的极端 offset，任何机器时区（-12..+14）下钟面日都会退到昨天，
        // 所以这条测试在哪台机器上都一样，不依赖本机时区。
        TimeSpan machine = TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 6, 0, 30, 0));
        var localToday = new DateTimeOffset(2026, 12, 6, 0, 30, 0, machine);
        DateTimeOffset skewed = localToday.ToOffset(TimeSpan.FromHours(-14));

        Assert.NotEqual(localToday.Date, skewed.Date);

        RuleDefinition rule = Shift("custom-tz", "11:00", true, RuleActionKind.StartRun);
        SchedulePlan.MarkFired(rule, skewed);

        // 钟面字面是「这个瞬间换成 -14 时区怎么说」，随机器时区而变（+08 上是 02:30，
        // UTC 上是 10:30），所以这里算出来比，不写死。写死过一次，CI 又红了一次。
        Assert.Equal(skewed.ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture),
            rule.LastFiredAt);
        Assert.True(SchedulePlan.HasRunToday(rule.LastFiredAt, skewed));

        // 隔一天同一时刻就不算今天了——证明上面那条不是恒真。
        Assert.False(SchedulePlan.HasRunToday(rule.LastFiredAt, skewed.AddDays(1)));
    }

    [Fact]
    public void 昨天跑过的不算今天()
    {
        RuleDefinition rule = Shift("custom-1", "02:00", true, RuleActionKind.StartRun);
        SchedulePlan.MarkFired(rule, At(2, 0).AddDays(-1));

        Assert.False(SchedulePlan.HasRunToday(rule.LastFiredAt, At(3, 0)));
    }

    [Fact]
    public void 下次一点取表上最早的那个()
    {
        var rows = SchedulePlan.Rows(new List<RuleDefinition>
        {
            Shift("custom-1", "05:00", true, RuleActionKind.Shutdown),
            Shift("custom-2", "09:00", true, RuleActionKind.Mute),
        });

        DateTimeOffset? next = SchedulePlan.NextOccurrence(rows, At(6, 0));

        Assert.Equal(At(9, 0), next);
        Assert.Null(SchedulePlan.NextOccurrence(Array.Empty<ScheduleRow>(), At(6, 0)));
    }

    [Fact]
    public void 关掉的班次不算下一次()
    {
        var rows = SchedulePlan.Rows(new List<RuleDefinition>
        {
            Shift("custom-1", "07:00", false, RuleActionKind.Shutdown),
            Shift("custom-2", "09:00", true, RuleActionKind.Mute),
        });

        Assert.Equal(At(9, 0), SchedulePlan.NextOccurrence(rows, At(6, 0)));
    }

    [Fact]
    public void 新班次默认名字带时间和动作()
    {
        RuleDefinition created = SchedulePlan.NewRule(Array.Empty<RuleDefinition>(), "3:30", RuleActionKind.Shutdown);

        Assert.Equal("03:30", created.Trigger.Time);
        Assert.Equal("03:30 关机", created.Name);
        Assert.True(created.Enabled);
        Assert.Equal(RuleActionKind.Shutdown, created.Actions[0].Kind);
    }

    [Fact]
    public void 内置的两条删了会被补回来()
    {
        Assert.True(SchedulePlan.IsBuiltIn(RuleSeed.DailyRunId));
        Assert.True(SchedulePlan.IsBuiltIn(RuleSeed.ShutdownId));
        Assert.False(SchedulePlan.IsBuiltIn("custom-1"));
    }
}
