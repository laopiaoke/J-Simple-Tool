using System;
using System.Collections.Generic;
using System.Linq;
using DragonButler.Core.M1;

namespace DragonButler.Core.M2;

/// <summary>一拍的结果：哪些班次到点了，哪些因为「上一趟还在跑」被跳过。</summary>
public sealed record ShiftTick(
    IReadOnlyList<RuleDefinition> Due,
    IReadOnlyList<RuleDefinition> SkippedBusy)
{
    public bool Anything => Due.Count > 0 || SkippedBusy.Count > 0;
}

/// <summary>
/// 多班次的表。和 <see cref="ScheduleClock"/> 是同一个思路，区别是它一次管好几条：
/// 每条「到点」的规则各有一个下一次，到点的那些一起交出去。
///
/// <para>
/// 为什么不复用 <see cref="ScheduleClock"/>：它只认一个 <see cref="DailySchedule"/>，
/// 而排班表上一晚上可以有三个点。拿去跑三次会变成三个定时器各响一次，
/// 「上一趟还在跑」的判断就分成三份，谁也不知道别的班次在跑。
/// </para>
///
/// <para>
/// 敲响之后立刻把该条推到明天，和单条那个一样——不然那一分钟里会每拍判一次到点。
/// </para>
/// </summary>
public sealed class ShiftClock
{
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _next = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>已经排好的下一次。界面显示「下一次：…」时读它，测试也靠它核对。</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> Next
    {
        get { lock (_gate) return new Dictionary<string, DateTimeOffset>(_next, StringComparer.OrdinalIgnoreCase); }
    }

    /// <summary>
    /// 按当前的班次重排。<paramref name="now"/> 之后的点算「下一次」，
    /// 已经过去的算明天——程序早上打开、班次是凌晨两点，不该立刻补跑。
    /// </summary>
    public void Reset(IEnumerable<RuleDefinition>? rules, DateTimeOffset now)
    {
        lock (_gate)
        {
            _next.Clear();
            foreach (RuleDefinition rule in Enumerable(rules))
            {
                if (!SchedulePlan.IsScheduled(rule)) continue;
                if (!DailySchedule.TryParse(rule.Trigger!.Time, out TimeOnly time)) continue;
                _next[rule.Id] = new DailySchedule(true, time).NextOccurrence(now) ?? now.AddDays(1);
            }
        }
    }

    /// <summary>
    /// 探一拍。<paramref name="busy"/> 表示上一趟还在跑——那种情况只记「跳过」，
    /// 不交出去，否则会在同一台判定机上开出第二趟。
    /// </summary>
    public ShiftTick Check(IEnumerable<RuleDefinition>? rules, DateTimeOffset now, bool busy)
    {
        var due = new List<RuleDefinition>();
        var skipped = new List<RuleDefinition>();

        lock (_gate)
        {
            var alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (RuleDefinition rule in Enumerable(rules))
            {
                if (!SchedulePlan.IsScheduled(rule)) continue;
                if (!DailySchedule.TryParse(rule.Trigger!.Time, out TimeOnly time))
                {
                    // 时间读不出来：不排期，也不响。界面上那条会写「时间看不懂」。
                    continue;
                }

                alive.Add(rule.Id);

                if (!_next.TryGetValue(rule.Id, out DateTimeOffset at))
                {
                    // 新加的班次，或者表刚换过：先排上，这一拍不响。
                    _next[rule.Id] = new DailySchedule(true, time).NextOccurrence(now) ?? now.AddDays(1);
                    continue;
                }

                if (now < at) continue;

                // 不管响不响，先推到明天。否则那一分钟里每拍都会判一次到点。
                _next[rule.Id] = at.AddDays(1);

                if (!rule.Enabled) continue;
                if (busy) skipped.Add(rule);
                else due.Add(rule);
            }

            // 删掉的班次不再占着表，否则改回同一个标识会读到别人的旧时间。
            foreach (string gone in _next.Keys.Where(k => !alive.Contains(k)).ToList())
            {
                _next.Remove(gone);
            }
        }

        return new ShiftTick(due, skipped);
    }

    /// <summary>手动改过时间之后，把这一条重排，免得它还惦记着旧点。</summary>
    public void Reschedule(RuleDefinition rule, DateTimeOffset now)
    {
        if (rule == null) return;
        lock (_gate)
        {
            if (SchedulePlan.IsScheduled(rule) && DailySchedule.TryParse(rule.Trigger!.Time, out TimeOnly time))
            {
                _next[rule.Id] = new DailySchedule(true, time).NextOccurrence(now) ?? now.AddDays(1);
            }
            else
            {
                _next.Remove(rule.Id);
            }
        }
    }

    public void Clear()
    {
        lock (_gate) _next.Clear();
    }

    private static IEnumerable<RuleDefinition> Enumerable(IEnumerable<RuleDefinition>? rules) =>
        (rules ?? System.Array.Empty<RuleDefinition>()).Where(r => r != null);
}
