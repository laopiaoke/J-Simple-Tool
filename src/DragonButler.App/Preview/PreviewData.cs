using System;
using System.Collections.Generic;
using System.Linq;
using DragonButler.Core;
using DragonButler.Core.M1;
using DragonButler.Core.M2;

namespace DragonButler.App.Preview;

/// <summary>
/// 样稿要显示的真数据。
///
/// <para>
/// <b>为什么不写死。</b>任务书写得很清楚：样稿也要显示真实排班表数据，不许拿摆设糊弄。
/// 所以这里读的是用户自己的 <c>shell.json</c>：几条班次、几点、开没开、关机反悔几秒、
/// 静音与关屏那两个开关什么状态——全都是真的。
/// </para>
///
/// <para>
/// <b>只读。</b>这次加载不调 <c>Save</c>，也不在界面上写回任何东西。样稿里的
/// 开关只改自己那份内存状态，关掉窗口就没了——用户挑风格时不该被顺手改掉设置。
/// </para>
/// </summary>
internal sealed class PreviewData
{
    /// <summary>排班表那几行（含关着的），界面照它画。</summary>
    public IReadOnlyList<ScheduleRow> Rows { get; init; } = Array.Empty<ScheduleRow>();

    /// <summary>摘要那一句，和正式界面用同一个函数算，免得两处口径不一致。</summary>
    public string Summary { get; init; } = "";

    /// <summary>下一次几点（「下一次：明天 02:00」）。没有班次时是 null。</summary>
    public string? Next { get; init; }

    /// <summary>「每天几点跑一条龙」那个内置开关与时间。</summary>
    public bool ScheduleEnabled { get; init; }

    public string ScheduleTime { get; init; } = "02:00";

    /// <summary>跑完关机那个开关，以及反悔秒数。</summary>
    public bool ShutdownEnabled { get; init; }

    public int ShutdownSeconds { get; init; } = ShutdownCountdown.DefaultSeconds;

    public bool MuteEnabled { get; init; } = true;

    public bool ScreenOffEnabled { get; init; } = true;

    /// <summary>设置文件的位置。界面上写一行小字，方便用户知道数据从哪来。</summary>
    public string SettingsPath { get; init; } = "";

    public static PreviewData Load()
    {
        var store = new ShellSettingsStore(ShellSettingsStore.ResolvePath());
        ShellSettings settings = store.Load();

        // 补齐内置那两条规则，否则新装机器上排班表是空的，样稿看起来像坏图。
        // Normalize 只改内存对象，不落盘。
        try
        {
            RuleSeed.Normalize(settings);
        }
        catch (Exception)
        {
            // 设置文件坏了也不该让样稿打不开——空表也是一种真实状态。
        }

        List<ScheduleRow> rows = SchedulePlan.Rows(settings.Rules).ToList();
        DateTimeOffset now = DateTimeOffset.Now;

        DateTimeOffset? next = SchedulePlan.NextOccurrence(rows, now);

        return new PreviewData
        {
            Rows = rows,
            Summary = SchedulePlan.DescribeSummary(rows),
            Next = next is { } at ? $"下一次：{DayLabel(at, now)} {at:HH:mm}" : null,
            ScheduleEnabled = settings.ScheduleEnabled,
            ScheduleTime = settings.ScheduleTime,
            ShutdownEnabled = settings.ShutdownEnabled,
            ShutdownSeconds = settings.ShutdownSeconds,
            MuteEnabled = settings.MuteEnabled,
            ScreenOffEnabled = settings.ScreenOffEnabled,
            SettingsPath = store.Path,
        };
    }

    private static string DayLabel(DateTimeOffset at, DateTimeOffset now)
    {
        int days = (at.Date - now.Date).Days;
        return days switch
        {
            0 => "今天",
            1 => "明天",
            2 => "后天",
            _ => $"{at.Month} 月 {at.Day} 日",
        };
    }
}
