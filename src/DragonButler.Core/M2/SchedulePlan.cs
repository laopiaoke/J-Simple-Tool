using System;
using System.Collections.Generic;
using System.Linq;
using DragonButler.Core.M1;

namespace DragonButler.Core.M2;

/// <summary>
/// 排班表上的一行。它只是一个「看」的投影，真正的东西仍然是
/// <see cref="RuleDefinition"/>——排班表不自己存一遍时间。
/// </summary>
public sealed record ScheduleRow(
    string RuleId,
    string Name,
    string Time,
    bool Enabled,
    IReadOnlyList<RuleActionKind> Actions,
    bool EditedHere,
    string LastFiredAt = "")
{
    /// <summary>动作串：「开跑一条龙 → 关机」。</summary>
    public string ActionText => Actions.Count == 0
        ? "（什么都不做）"
        : string.Join(" → ", Actions.Select(RuleValidator.Describe));
}

/// <summary>
/// 排班表：把规则表里「到点」的那些挑出来，按时间排好、判冲突、算下一次。
///
/// <para>
/// 为什么不另建一套数据：规矩是「一处数据、一个写入口」。规则表是引擎真正执行的东西，
/// 排班表只是它的另一张脸——另存一份时间，就一定会出现「表上写着 03:00、引擎跑的是 02:00」。
/// 所以这里全部是纯函数：进规则表，出视图；不改任何东西。
/// </para>
///
/// <para>
/// <b>唯一编辑入口的边界</b>：内置那条「每天定时跑一条龙」的活动时间由「每天几点跑」那块改
/// （那里还有一句「下一次：…」的历史）。排班表认得它、显示它，但把它标成
/// <see cref="ScheduleRow.EditedHere"/> = false，不给编辑框。同一个时间只允许一个地方改。
/// </para>
/// </summary>
public static class SchedulePlan
{
    /// <summary>内置那条在排班表上的说明。用户点它想改时间时读这一句。</summary>
    public const string BuiltInHint = "这一条的时间在「每天几点跑一条龙」那块改——同一个时间只留一个入口。";

    /// <summary>
    /// 新增班次时能选的动作：只有「开跑一条龙」。
    ///
    /// <para>
    /// 不是懒：另外三个动作单独排进某个时间点，都是「做了之后没人收尾」。
    /// 关机要按这一趟的结果说话（到点那一刻没有「这一趟」）；
    /// 静音和关屏本来是跑的时候关、跑完自己恢复的一对，单独排一个
    /// 「03:30 静音」，到点真会静，然后这一晚再没有东西会把它打开。
    /// </para>
    /// <para>
    /// 界面上的下拉直接用这一份，别再另抄一遍——两处各写各的，
    /// 迟早会出现「下拉里有、校验必拦」这种点了没反应的东西。
    /// </para>
    /// </summary>
    public static readonly IReadOnlyList<RuleActionKind> EditableActions = new[]
    {
        RuleActionKind.StartRun,
    };

    /// <summary>这条规则算不算一个「班次」：只有「到点」那种才算。</summary>
    public static bool IsScheduled(RuleDefinition? rule) =>
        rule?.Trigger?.Kind == RuleTriggerKind.AtTime;

    /// <summary>
    /// 排好序的班次。按时间升序；同一分钟里按标识排，保证每次渲染顺序一致
    /// （顺序一会儿一样一会儿不一样，用户会以为表在动）。
    /// </summary>
    public static IReadOnlyList<ScheduleRow> Rows(IEnumerable<RuleDefinition>? rules)
    {
        var rows = new List<ScheduleRow>();
        foreach (RuleDefinition rule in rules ?? Enumerable.Empty<RuleDefinition>())
        {
            if (!IsScheduled(rule) || rule is null) continue;

            rows.Add(new ScheduleRow(
                rule.Id,
                string.IsNullOrWhiteSpace(rule.Name) ? rule.Id : rule.Name,
                NormalizeTime(rule.Trigger!.Time),
                rule.Enabled,
                (rule.Actions ?? new List<RuleAction>()).Select(a => a.Kind).ToList(),
                EditedHere: !string.Equals(rule.Id, RuleSeed.DailyRunId, StringComparison.OrdinalIgnoreCase),
                LastFiredAt: rule.LastFiredAt ?? ""));
        }

        return rows
            .OrderBy(r => r.Time, StringComparer.Ordinal)
            .ThenBy(r => r.RuleId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>把用户填的、或者被人手改坏的字符串收成 <c>"02:00"</c>。读不出来就原样返回。</summary>
    public static string NormalizeTime(string? text) =>
        DailySchedule.TryParse(text, out TimeOnly time) ? DailySchedule.Format(time) : (text ?? "").Trim();

    /// <summary>这一班下一次什么时候。读不出来就是 null（界面写「时间看不懂」）。</summary>
    public static DateTimeOffset? NextOccurrence(string time, DateTimeOffset now) =>
        DailySchedule.TryParse(time, out TimeOnly parsed)
            ? new DailySchedule(true, parsed).NextOccurrence(now)
            : null;

    /// <summary>「下一次：明天 02:00」。和「每天几点跑」那块用同一句话，免得两处说法不同。</summary>
    public static string DescribeNext(string time, DateTimeOffset now)
    {
        if (!DailySchedule.TryParse(time, out TimeOnly parsed)) return "时间看不懂。";
        return new DailySchedule(true, parsed).DescribeNext(now);
    }

    /// <summary>表上最近的一个点。没有班次时是 null。</summary>
    public static DateTimeOffset? NextOccurrence(IEnumerable<ScheduleRow> rows, DateTimeOffset now)
    {
        DateTimeOffset? best = null;
        foreach (ScheduleRow row in rows ?? Enumerable.Empty<ScheduleRow>())
        {
            if (!row.Enabled) continue;
            DateTimeOffset? at = NextOccurrence(row.Time, now);
            if (at is not { } value) continue;
            if (best is not { } current || value < current) best = value;
        }
        return best;
    }

    /// <summary>
    /// 表上一共几种动作。卡片头条用它写「今晚 3 个点」这种话，
    /// 用户不用展开就知道自己排了几班。
    /// </summary>
    public static string DescribeSummary(IEnumerable<ScheduleRow>? rows)
    {
        var all = (rows ?? Enumerable.Empty<ScheduleRow>()).ToList();
        var list = all.Where(r => r.Enabled).ToList();

        // 「一个都没排」和「排了但都关着」是两件事，不能都说「还没有排班。」——
        // 下面的表照着 all 渲染，用户眼睛看得见那几行，摘要却说没有，等于自打嘴巴。
        if (all.Count == 0) return "还没有排班。";
        if (list.Count == 0)
        {
            string off = string.Join(" · ", all.Select(r => r.Time));
            return all.Count == 1 ? $"排了 1 个点，现在关着：{off}" : $"排了 {all.Count} 个点，现在都关着：{off}";
        }

        string times = string.Join(" · ", list.Select(r => r.Time));
        string tail = all.Count > list.Count ? $"（另有 {all.Count - list.Count} 个关着）" : "";
        return $"今晚 {list.Count} 个点：{times}{tail}";
    }

    /// <summary>新班次的标识。用 <c>custom-N</c>，不和内置的 <c>daily-run</c> / <c>builtin-shutdown</c> 撞。</summary>
    public static string NextId(IEnumerable<RuleDefinition>? rules)
    {
        var used = new HashSet<string>(
            (rules ?? Enumerable.Empty<RuleDefinition>()).Select(r => r.Id ?? ""),
            StringComparer.OrdinalIgnoreCase);

        for (int i = 1; i < 10_000; i++)
        {
            string id = "custom-" + i;
            if (!used.Contains(id)) return id;
        }

        return "custom-" + Guid.NewGuid().ToString("N")[..8];
    }

    /// <summary>新班次默认叫什么。名字是给人看的，「03:30 关机」比「规则 7」好认。</summary>
    public static string DefaultName(string time, RuleActionKind action) =>
        $"{NormalizeTime(time)} {RuleValidator.Describe(action)}";

    /// <summary>
    /// 判一下这条新班次能不能加。
    ///
    /// <para>
    /// <b>拦</b>的只有两种：同一分钟里已经有同样的动作（后面那条一定什么都不做）、
    /// 以及规则本身不过 <see cref="RuleValidator"/>（比如关机没放最后）。
    /// <b>只提醒不拦</b>的是同一分钟里有别的班次——那是合法的，
    /// 两条会按时间表顺序连着做，但用户该知道这件事。
    /// </para>
    /// </summary>
    public static RuleCheck Check(IEnumerable<RuleDefinition>? rules, RuleDefinition candidate)
    {
        RuleCheck basic = RuleValidator.Check(candidate);
        if (!basic.Ok) return basic;

        if (!IsScheduled(candidate)) return RuleCheck.Pass;

        string time = NormalizeTime(candidate.Trigger!.Time);
        RuleActionKind first = candidate.Actions[0].Kind;

        var sameTime = (rules ?? Enumerable.Empty<RuleDefinition>())
            .Where(r => r != null
                        && !string.Equals(r.Id, candidate.Id, StringComparison.OrdinalIgnoreCase)
                        && IsScheduled(r)
                        && NormalizeTime(r.Trigger!.Time) == time)
            .ToList();

        RuleDefinition? clash = sameTime.FirstOrDefault(r =>
            (r.Actions ?? new List<RuleAction>()).Any(a => a.Kind == first));

        if (clash != null)
        {
            return RuleCheck.Fail(
                $"{time} 已经有一条「{RuleValidator.Describe(first)}」了，再加一条它多半什么都不做。"
                + "换个时间，或者先把那条删掉。");
        }

        if (sameTime.Count > 0)
        {
            string names = string.Join("、", sameTime.Select(r =>
                string.IsNullOrWhiteSpace(r.Name) ? r.Id : r.Name));
            return new RuleCheck(true,
                $"同一分钟里还有「{names}」，两条会按表上的顺序连着做。");
        }

        return RuleCheck.Pass;
    }

    /// <summary>删掉一条班次之后要不要提醒：内置的两条删了会被 <see cref="RuleSeed.Normalize"/> 补回来。</summary>
    public static bool IsBuiltIn(string? ruleId) =>
        string.Equals(ruleId, RuleSeed.DailyRunId, StringComparison.OrdinalIgnoreCase)
        || string.Equals(ruleId, RuleSeed.ShutdownId, StringComparison.OrdinalIgnoreCase);

    /// <summary>记下「这条规则刚刚真的执行过」。排班表靠它画「今天已跑」。</summary>
    public static void MarkFired(RuleDefinition? rule, DateTimeOffset now)
    {
        if (rule == null) return;
        rule.LastFiredAt = now.ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 这条班次今天跑过没有。
    ///
    /// <para>
    /// 判据是「同一个钟面日」：<see cref="RuleDefinition.LastFiredAt"/> 记的是写的那一刻它自己的
    /// 钟面（<see cref="MarkFired"/> 用 <c>now.ToString</c>），所以这里也必须拿同一个钟面去比，
    /// 即 <c>now.DateTime.Date</c>。
    ///
    /// <para>
    /// 曾经写的是 <c>now.LocalDateTime.Date</c>——那是「这台机器的本地日」。两者在本机一致，
    /// 但机器时区和传进来的 offset 不同时就对不上：CI 容器是 UTC，测试里构造的是 +08 的时间，
    /// 于是刚记下的「今天 02:00」被算成了昨天，本地全绿、CI 红。
    /// </para>
    /// </para>
    /// </summary>
    public static bool HasRunToday(ScheduleRow? row, DateTimeOffset now) =>
        row != null && HasRunToday(row.LastFiredAt, now);

    /// <summary>同上，直接吃那个字符串。</summary>
    public static bool HasRunToday(string? lastFiredAt, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(lastFiredAt)) return false;
        if (!DateTime.TryParse(lastFiredAt, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out DateTime at))
        {
            return false;
        }

        return at.Date == now.DateTime.Date;
    }

    /// <summary>「今天 02:00 跑过了」这种一行字。没跑过就是空串，界面不显示。</summary>
    public static string DescribeFired(ScheduleRow? row, DateTimeOffset now)
    {
        if (row == null || !HasRunToday(row, now)) return "";
        return DateTime.TryParse(row.LastFiredAt, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out DateTime at)
            ? $"今天 {at:HH:mm} 跑过"
            : "今天跑过";
    }

    /// <summary>按标识找规则。找不到返回 null（界面据此判断「这一条被人手删掉了」）。</summary>
    public static RuleDefinition? Find(IEnumerable<RuleDefinition>? rules, string? ruleId)
    {
        if (string.IsNullOrWhiteSpace(ruleId)) return null;
        return (rules ?? Enumerable.Empty<RuleDefinition>())
            .FirstOrDefault(r => r != null && string.Equals(r.Id, ruleId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 新班次的骨架。默认「开跑一条龙」，动作留给调用方改。
    /// <para>
    /// 名字不给成「规则 7」：表上都是「03:30 关机」这种，用户一眼认得出哪条是哪条。
    /// </para>
    /// </summary>
    public static RuleDefinition NewRule(IEnumerable<RuleDefinition>? rules, string time, RuleActionKind action)
    {
        string normalized = NormalizeTime(time);
        return new RuleDefinition
        {
            Id = NextId(rules),
            Name = DefaultName(normalized, action),
            Enabled = true,
            Trigger = RuleTrigger.AtTime(normalized),
            Actions = new List<RuleAction> { RuleAction.Of(action) },
        };
    }
}
