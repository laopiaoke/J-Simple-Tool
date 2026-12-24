using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.App.M1;
using DragonButler.App.Theme;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// 「今晚 · 一条龙」首页：开跑主按钮在第一眼 + 跑完收尾一行一个开关 + 下一次排班与最近动态摘要。
/// 单页内点击「管理排班」只切左栏选中项，不开新窗。
/// </summary>
public partial class MainWindow
{
    private Action? _tonightRefresh;

    private UIElement BuildTonightPage()
    {
        BgiRunSession session = EnsureBgiSession();
        var root = new StackPanel();

        var cols = new Grid();
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.12, GridUnitType.Star) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(cols);

        // ── 左列：开跑卡 + 排班卡 ──
        var left = new StackPanel();
        Grid.SetColumn(left, 0);
        cols.Children.Add(left);

        var runCard = UiKit.Card(out StackPanel runBody, "一条龙运行",
            techTip: "跑 BetterGI 当前选中的一条龙配置；认日志里的完成标志判断跑完，超过设定时间没进展会提醒你。");

        var stateText = UiKit.Text("还没开始", 18, ThemePalette.TextPrimary, bold: true);
        UiKit.SetId(stateText, "Bgi_StateText");
        runBody.Children.Add(stateText);

        var elapsedText = UiKit.Text("还没开始跑。", 13, ThemePalette.TextSecondary);
        elapsedText.Margin = new Thickness(0, 4, 0, 0);
        UiKit.SetId(elapsedText, "Bgi_ElapsedText");
        runBody.Children.Add(elapsedText);

        var planText = UiKit.Text("准备好跑：BetterGI 一条龙", 12.5, ThemePalette.TextSecondary);
        planText.Margin = new Thickness(0, 10, 0, 0);
        UiKit.SetId(planText, "Bgi_PlanText");
        runBody.Children.Add(planText);

        var thresholdText = UiKit.Text("没有进展超过 10 分钟会提醒你（只看日志，不看 CPU）", 12, ThemePalette.TextDim);
        thresholdText.Margin = new Thickness(0, 6, 0, 0);
        thresholdText.ToolTip = "只看日志有没有新内容，不看 CPU——BetterGI 等游戏进场时 CPU 占用高，拿 CPU 当判据永远不会报。";
        UiKit.SetId(thresholdText, "Bgi_ThresholdText");
        runBody.Children.Add(thresholdText);

        // 保留隐藏 ID 兼容，不占版面：详情放上面的 ToolTip
        var detail = UiKit.Text("", 11, ThemePalette.TextDim);
        detail.Visibility = Visibility.Collapsed;
        UiKit.SetId(detail, "Bgi_DetailText");
        runBody.Children.Add(detail);
        var watched = UiKit.Text("", 11, ThemePalette.TextDim);
        watched.Visibility = Visibility.Collapsed;
        UiKit.SetId(watched, "Bgi_WatchedText");
        runBody.Children.Add(watched);
        var evidence = UiKit.Text("", 11, ThemePalette.TextDim);
        evidence.Visibility = Visibility.Collapsed;
        UiKit.SetId(evidence, "Bgi_EvidenceText");
        runBody.Children.Add(evidence);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        var startBtn = UiKit.Button("Bgi_Start", "开始跑", primary: true, height: 44);
        startBtn.Width = 168;
        startBtn.FontSize = 15;
        startBtn.ToolTip = "立即把 BetterGI 开起来跑一趟";
        startBtn.Margin = new Thickness(0, 0, 10, 0);
        btnRow.Children.Add(startBtn);

        var stopBtn = UiKit.Button("Bgi_Stop", "停止", primary: false, height: 44);
        stopBtn.Width = 104;
        stopBtn.FontSize = 14;
        stopBtn.ToolTip = "只停这一次，不动配好的定时与设置";
        btnRow.Children.Add(stopBtn);
        runBody.Children.Add(btnRow);

        left.Children.Add(runCard);

        // 排班卡（含 Dragon_NextShift 跳转按钮，点击切到「定时排班」页）
        var schedCard = UiKit.Card(out StackPanel schedBody, "定时排班");
        var nextShiftBtn = UiKit.Button("Dragon_NextShift", "暂无排班", primary: false, height: 34);
        nextShiftBtn.HorizontalAlignment = HorizontalAlignment.Left;
        nextShiftBtn.ToolTip = "点一下去「定时排班」页改时间、加班次";
        schedBody.Children.Add(nextShiftBtn);

        var schedHint = UiKit.Text("点上面去「定时排班」页管理所有班次 →", 12, ThemePalette.TextDim);
        schedHint.Margin = new Thickness(0, 6, 0, 0);
        schedBody.Children.Add(schedHint);
        left.Children.Add(schedCard);

        // ── 右列：跑完收尾卡 + 最近动态卡 ──
        var right = new StackPanel();
        Grid.SetColumn(right, 2);
        cols.Children.Add(right);

        var finishCard = UiKit.Card(out StackPanel finishBody, "跑完收尾", "一行一个开关，标题不重复");
        var shutdownPart = BuildShutdownCompact(out Action refreshShutdown, out Border countdownBanner);
        // 守卫倒计时横幅放到首页最顶部全宽，倒数时不用找
        countdownBanner.Margin = new Thickness(0, 0, 0, 12);
        root.Children.Insert(0, countdownBanner);

        finishBody.Children.Add(shutdownPart);
        finishBody.Children.Add(new Border { Style = (Style)FindResource("SectionDivider") });

        finishBody.Children.Add(BuildMuteCompact(out Action refreshMute));
        finishBody.Children.Add(new Border { Style = (Style)FindResource("SectionDivider") });

        finishBody.Children.Add(BuildScreenCompact(out Action refreshScreen));
        right.Children.Add(finishCard);

        // 最近动态摘要
        var recentCard = UiKit.Card(out StackPanel recentBody, "最近动态");
        var recentText = UiKit.Text("今天还没有运行记录", 12.5, ThemePalette.TextSecondary);
        recentBody.Children.Add(recentText);
        var goRecords = UiKit.Button("Tonight_GoRecords", "查看全部记录 →", primary: false, height: 32);
        goRecords.HorizontalAlignment = HorizontalAlignment.Left;
        goRecords.Margin = new Thickness(0, 8, 0, 0);
        goRecords.Click += (_, _) => ShowPage("records");
        recentBody.Children.Add(goRecords);
        right.Children.Add(recentCard);

        // 刷新逻辑
        Action refreshBgi = () =>
        {
            (string text, Brush brush) = DescribePhase(session.Supervisor);
            stateText.Text = text;
            stateText.Foreground = brush;
            elapsedText.Text = DescribeElapsed(session);

            planText.Text = session.HasStarted ? session.CurrentPlan.DescribeForUser() : "准备开跑：BetterGI 一条龙（当前选中的配置）";
            planText.ToolTip = session.CurrentPlan.DescribeForUser() + "；认日志里的完成标志判跑完（默认：一条龙和配置组任务结束）";
            thresholdText.Text = $"没有进展超过 {DescribeSpan(session.Supervisor.NoProgressThreshold)}会提醒你（只看日志，不看 CPU）";
            detail.Text = session.Supervisor.Verdict?.Reason ?? "还没结论";

            startBtn.IsEnabled = !session.IsRunning;
            stopBtn.IsEnabled = session.IsRunning;

            ScheduleRunner runner = EnsureSchedule();
            nextShiftBtn.Content = runner.NextAt is null ? "暂无排班" : runner.DescribeNext();
            UiKit.SetNameSafe(nextShiftBtn, (string)nextShiftBtn.Content);

            recentText.Text = session.Supervisor.Records.Count == 0
                ? "今天还没有运行记录"
                : $"{session.Supervisor.Records[session.Supervisor.Records.Count - 1].Phase} · 共记 {session.Supervisor.Records.Count} 条";
            UpdateBottomStatus();
        };

        startBtn.Click += (_, _) =>
        {
            ScheduleRunner _ = EnsureSchedule();
            StartDragonCore("手动开跑");
            refreshBgi();
        };
        stopBtn.Click += (_, _) =>
        {
            session.Stop("用户点了停止");
            refreshBgi();
        };
        nextShiftBtn.Click += (_, _) => ShowPage("schedule");

        _bgiRefresh = refreshBgi;
        _tonightRefresh = () =>
        {
            refreshBgi();
            refreshShutdown();
            refreshMute();
            refreshScreen();
        };

        refreshBgi();
        refreshShutdown();
        refreshMute();
        refreshScreen();
        return root;
    }

    private static string DescribeSpan(TimeSpan span)
        => span.TotalMinutes >= 1 ? $"{span.TotalMinutes:F0} 分钟" : $"{span.TotalSeconds:F0} 秒";

    private static (string Text, Brush Brush) DescribePhase(RunSupervisor sup) => sup.Phase switch
    {
        RunPhase.Idle => ("还没开始", ThemePalette.TextSecondary),
        RunPhase.Launching => ("正在启动", ThemePalette.TextSecondary),
        RunPhase.Running => ("运行中", ThemePalette.TextPrimary),
        RunPhase.WaitingAfterExit => ("运行中 · 进程已退出，等完成信号", ThemePalette.Warn),
        RunPhase.Succeeded => ("已完成", ThemePalette.Good),
        RunPhase.Failed => ("已失败", ThemePalette.Bad),
        RunPhase.NoProgress => ("卡住不动了 · 已经喊过你一次", ThemePalette.Warn),
        RunPhase.Stopped => ("已停止", ThemePalette.TextSecondary),
        _ => ("未知", ThemePalette.TextSecondary),
    };

    private static string DescribeElapsed(BgiRunSession session)
    {
        if (!session.HasStarted) return "还没开始跑。";
        TimeSpan span = session.Supervisor.Elapsed(DateTimeOffset.Now);
        string duration = span.TotalMinutes >= 1
            ? $"{(int)span.TotalMinutes} 分 {span.Seconds} 秒"
            : $"{Math.Max(0, (int)span.TotalSeconds)} 秒";
        return session.Supervisor.IsDecided ? $"这一趟跑了 {duration}。" : $"已经跑了 {duration}。";
    }
}