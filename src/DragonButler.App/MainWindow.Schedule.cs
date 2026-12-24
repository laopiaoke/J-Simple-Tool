using System;
using System.Globalization;
using DragonButler.App.M1;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// 一条龙运行与定时的后台调度核心（2026-12-24 扁平重做后只保留后台逻辑）。
/// UI 构建在 MainWindow.Tonight.cs（首页）与 MainWindow.SchedulePage.cs（定时排班页）。
/// </summary>
public partial class MainWindow
{
    private ScheduleRunner? _schedule;
    private Action? _scheduleRefresh;
    private BgiRunSession? _bgi;
    private Action? _bgiRefresh;

    private TimeSpan DragonThreshold(ShellSettings settings)
    {
        string? raw = Environment.GetEnvironmentVariable("DRAGONBUTLER_DRAGON_THRESHOLD_SECONDS");
        if (!string.IsNullOrWhiteSpace(raw)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            && seconds > 0)
        {
            return TimeSpan.FromSeconds(seconds);
        }
        return TimeSpan.FromMinutes(ShellSettings.ClampNoProgressMinutes(settings.NoProgressMinutes));
    }

    private BgiRunSession EnsureBgiSession()
    {
        if (_bgi != null) return _bgi;
        _bgi = new BgiRunSession("一条龙", new NoChannelPushSink(), DragonThreshold(_store.Load()));
        _bgi.Changed += OnBgiChanged;
        return _bgi;
    }

    private ScheduleRunner EnsureSchedule()
    {
        if (_schedule != null) return _schedule;

        _schedule = new ScheduleRunner(_store);
        _schedule.BusyCheck = () => _bgi?.IsRunning == true;
        _schedule.BusyAsk = AskBusyAtDue;
        _schedule.Fire += rule => FireScheduleRules(rule.Id);
        _schedule.Skipped += message =>
        {
            SchedulePanel.Note(message);
            _scheduleRefresh?.Invoke();
            _tonightRefresh?.Invoke();
        };
        _schedule.Changed += () =>
        {
            _scheduleRefresh?.Invoke();
            _tonightRefresh?.Invoke();
            UpdateBottomStatus();
        };
        _schedule.Start();
        return _schedule;
    }

    private void OnBgiChanged()
    {
        // 判定刚落定：先恢复屏幕与声音，再交给规则引擎决定是否挂关机倒计时（顺序铁律不变）。
        if (_bgi?.Supervisor.IsDecided == true)
        {
            RestoreScreenAfterRun();
            RestoreAfterRun();
            FireRunFinishedRules();
        }
        else
        {
            _screen?.Pulse();
        }

        _bgiRefresh?.Invoke();
        _tonightRefresh?.Invoke();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            UpdateBottomStatus();
            if (_currentPage == "records") _recordsRefresh?.Invoke();
        }));
    }

    private string? StartDragonBySchedule(string? ruleName = null)
    {
        string slot = DailySchedule.Format(_schedule!.Schedule.Time);
        string note = string.IsNullOrWhiteSpace(ruleName)
            ? $"定时触发：每天 {slot}"
            : $"定时触发：{ruleName}";
        return StartDragonCore(note);
    }

    private string? StartDragonByManualRule() => StartDragonCore("规则触发：手动执行");

    private string? StartDragonCore(string note)
    {
        DateTimeOffset now = DateTimeOffset.Now;
        EnsureBgiSession();

        bool scheduled = note.StartsWith("定时触发", StringComparison.Ordinal);
        if (_bgi!.IsRunning)
        {
            SchedulePanel.Note(scheduled ? "到点了，但上一趟还在跑，这一轮跳过。" : "上一趟还在跑，这一轮跳过。");
            _scheduleRefresh?.Invoke();
            _tonightRefresh?.Invoke();
            return "上一趟还在跑，这一轮跳过。";
        }

        BgiRunPlan plan = BgiRunPlan.For(DragonConfig.Executable, DragonConfig.ConfigName, now);
        AbortShutdownIfRunning();

        string? muteProblem = MuteBeforeRun(note);
        string? screenProblem = ScreenBeforeRun(note);

        bool ok = _bgi.StartWith(plan, now, note);
        if (!ok)
        {
            RestoreScreenAfterRun();
            RestoreAfterRun();
        }

        SchedulePanel.Note(ok
            ? (scheduled ? $"到点了，已经开始跑（{note}）。" : $"开跑了（{note}）。")
            : (scheduled
                ? $"到点了，但没能开起来：{_bgi.StartError ?? "原因见窗口里那一行"}。"
                : $"没能开起来：{_bgi.StartError ?? "原因见窗口里那一行"}。"));

        _scheduleRefresh?.Invoke();
        _tonightRefresh?.Invoke();

        if (!ok) return _bgi.StartError ?? "没能开起来，原因见窗口里那一行";

        if (muteProblem != null || screenProblem != null)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (muteProblem != null) parts.Add("静音没做成：" + muteProblem);
            if (screenProblem != null) parts.Add("关屏没做成：" + screenProblem);
            return string.Join("；", parts);
        }
        return null;
    }

    private static bool? AskBusyAtDue(string question) => BusyAsk.Ask(question);
}
