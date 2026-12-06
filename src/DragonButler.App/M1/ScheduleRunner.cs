using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using DragonButler.Core;
using DragonButler.Core.M1;
using DragonButler.Core.M2;

namespace DragonButler.App.M1;

/// <summary>
/// 到点的表：每半秒看一眼规则表里有没有班次到点了，到点就喊出是哪一条。
///
/// <para>
/// 为什么用 <see cref="DispatcherTimer"/> 而不是 <c>System.Threading.Timer</c>：
/// 到点要做的事是「开一趟一条龙」，那件事必须在界面线程上跑（要建控件、要改状态）。
/// 用后台定时器就得自己往 Dispatcher 上转一手，多一处可以写错的地方。
/// </para>
///
/// <para>
/// <b>v2 / S1：从「一个时间」改成「一张表」。</b>原来是 <see cref="ScheduleClock"/> 守着
/// 唯一那条 <see cref="DailySchedule"/>，排班表加进第二个点之后就不够用了：
/// 那种做法要么只认内置那条（自定义班次整晚不响），要么在到点时把所有「到点」规则
/// 一起交给引擎（凌晨两点会把三点的班次也跑掉）。所以换成 <see cref="ShiftClock"/>，
/// 它按标识各记各的下一次，到点只交出真正到点的那几条。
/// </para>
///
/// <para>
/// 每 500 毫秒探一次。一秒一次也够，但半秒能让「设一分钟后的时间」这件事误差更小——
/// 用户填 10:31，10:31:00.9 才响，看起来像晚了。
/// </para>
/// </summary>
internal sealed class ScheduleRunner : IDisposable
{
    private readonly ShellSettingsStore _store;
    private readonly DispatcherTimer _timer;
    private readonly ShiftClock _clock = new();

    public ScheduleRunner(ShellSettingsStore store)
    {
        _store = store;
        Schedule = store.Load().Schedule();
        Rules = store.Load().Rules;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _timer.Tick += (_, _) => Pulse();

        _clock.Reset(Rules, DateTimeOffset.Now);
    }

    /// <summary>内置那条「每天几点跑」的时间。排班表上对它只读，改时间走这里。</summary>
    public DailySchedule Schedule { get; private set; }

    /// <summary>当前认定的一整张班次表（只含「到点」那些）。</summary>
    public IReadOnlyList<RuleDefinition> Rules { get; private set; }

    /// <summary>表上最早的下一次。没有班次是 null。</summary>
    public DateTimeOffset? NextAt =>
        _clock.Next.Count == 0 ? null : _clock.Next.Values.Min();

    /// <summary>某一条班次到点了。参数是那条规则本身，界面据此知道该跑哪一条。</summary>
    public event Action<RuleDefinition>? Fire;

    /// <summary>到点了但上一趟还在跑，这一轮跳过。参数是给用户看的一句话。</summary>
    public event Action<string>? Skipped;

    /// <summary>到点之前问一句「现在忙不忙」。忙就只记跳过，不交出去。</summary>
    public Func<bool>? BusyCheck { get; set; }

    /// <summary>界面要重画时喊一声。</summary>
    public event Action? Changed;

    public void Start()
    {
        // 只要表里有班次就转起来：以前是「内置那条开着才转」，
        // 现在自定义班次也算班次，只看内置那条会让它们永远不响。
        if (Rules.Count > 0) _timer.Start();
    }

    public void Dispose() => _timer.Stop();

    /// <summary>
    /// 换一个内置定时（保存或取消都走这里）。写盘是顺带的——「关掉程序再打开，定时还在」
    /// 靠的就是这一步。
    /// </summary>
    public void Apply(DailySchedule schedule)
    {
        Schedule = schedule;

        ShellSettings settings = _store.Load();
        settings.ApplySchedule(schedule);
        _store.Save(settings);

        Replan();
        Changed?.Invoke();
    }

    /// <summary>
    /// 重新读一遍整张表并重排。新增、删除、改时间、开关某一条之后都要走这里，
    /// 否则表还是旧的：删掉的班次还在响，新加的班次不响。
    /// </summary>
    public void Replan()
    {
        ShellSettings settings = _store.Load();
        Schedule = settings.Schedule();
        Rules = settings.Rules;

        _clock.Reset(Rules, DateTimeOffset.Now);

        if (Rules.Count > 0) _timer.Start();
        else _timer.Stop();

        Changed?.Invoke();
    }

    private void Pulse()
    {
        if (Rules.Count == 0) return;

        DateTimeOffset now = DateTimeOffset.Now;
        bool busy = BusyCheck?.Invoke() == true;
        ShiftTick tick = _clock.Check(Rules, now, busy);

        if (!tick.Anything) return;

        foreach (RuleDefinition rule in tick.Due)
        {
            Fire?.Invoke(rule);
        }

        foreach (RuleDefinition rule in tick.SkippedBusy)
        {
            // 时间戳由 SchedulePanel.Note 统一加，这里不再写一遍——
            // 两边都写会让记录变成「19:16:00　19:16:00 到点了…」。
            Skipped?.Invoke($"到点了，但上一趟还在跑，这一轮跳过（{NameOf(rule)}）。");
        }

        Changed?.Invoke();
    }

    private static string NameOf(RuleDefinition rule)
        => string.IsNullOrWhiteSpace(rule.Name) ? rule.Id : rule.Name;

    /// <summary>「下一次：明天 02:00」。界面与跳过提示共用同一句话，免得两处写得不一样。</summary>
    public string DescribeNext()
    {
        if (NextAt is not { } at) return "还没有排班。";

        DateTimeOffset now = DateTimeOffset.Now;
        int days = (at.Date - now.Date).Days;
        string day = days switch
        {
            0 => "今天",
            1 => "明天",
            2 => "后天",
            _ => $"{at.Month} 月 {at.Day} 日",
        };

        return $"下一次：{day} {at:HH:mm}";
    }

    /// <summary>
    /// 内置那条「每天几点跑」自己的下一次。
    ///
    /// <para>
    /// 和 <see cref="DescribeNext"/> 的区别：那个说的是整张表上最早的一个点，
    /// 排班表里加了 05:00 之后，这块再显示全场最早就会让人以为
    /// 「每天几点跑」被改成了五点。这一块只回答自己那一条。
    /// </para>
    /// </summary>
    public string DescribeBuiltInNext() => Schedule.DescribeNext(DateTimeOffset.Now);
}
