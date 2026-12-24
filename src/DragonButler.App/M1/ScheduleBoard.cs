using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DragonButler.App.Theme;
using DragonButler.Core;
using DragonButler.Core.M1;
using DragonButler.Core.M2;

namespace DragonButler.App.M1;

/// <summary>
/// 「定时排班」唯一表格（2026-12-24 合并原「定时启动」与「排班表」双头结构）：
/// 内置每天班次就是表的第一行（时间框可直接改），自定义班次列在下面，开关统一 ToggleSwitch。
/// 所有规则写盘逻辑沿用 SchedulePlan.Check / RuleSeed.Project，一个时间只有一个真相。
/// </summary>
internal static class ScheduleBoard
{
    private static Brush Primary => ThemePalette.TextPrimary;
    private static Brush Secondary => ThemePalette.TextSecondary;
    private static Brush Dim => ThemePalette.TextDim;
    private static Brush Warn => ThemePalette.Warn;
    private static Brush Good => ThemePalette.Good;

    public static UIElement Build(ScheduleRunner runner, ShellSettingsStore store, out Action refresh)
    {
        var host = new StackPanel();

        var next = UiKit.Text("", 13, Secondary, bold: true);
        AutomationProperties.SetAutomationId(next, "Schedule_NextText");
        host.Children.Add(next);

        var limits = UiKit.Text("电脑关机或睡眠时不跑，需要电脑开机且管家开着。", 12, Dim);
        limits.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetAutomationId(limits, "Schedule_LimitsText");
        host.Children.Add(limits);

        var scheduleHint = UiKit.Text("", 12, Dim);
        scheduleHint.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetAutomationId(scheduleHint, "Schedule_HintText");
        host.Children.Add(scheduleHint);

        // 表格上方的内置时间保存与取消工具（内置行的时间框 ID = Schedule_TimeBox）
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
        var save = UiKit.Button("Schedule_Save", "保存时间修改", primary: false, height: 32);
        save.ToolTip = "把第一行每天班次的时间保存下来";
        save.Margin = new Thickness(0, 0, 8, 0);
        bar.Children.Add(save);
        var cancel = UiKit.Button("Schedule_Cancel", "取消每天定时", primary: false, height: 32);
        cancel.ToolTip = "取消后每天固定班不再响，设的时间还留着";
        bar.Children.Add(cancel);
        host.Children.Add(bar);

        var rows = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        host.Children.Add(rows);

        var summary = UiKit.Text("", 12, Secondary);
        summary.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetAutomationId(summary, "Shift_Summary");
        host.Children.Add(summary);

        // 新增一行：时间输入 + 普通动作说明（不再像假下拉框）+ 加一条按钮
        var addCard = new Border
        {
            Background = ThemePalette.Inset,
            BorderBrush = ThemePalette.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 10, 0, 0),
        };
        var addStack = new StackPanel();
        var addRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        addRow.Children.Add(UiKit.Text("加一条班次：", 13, Primary));
        var newTime = UiKit.Input("Shift_NewTime", "新班次的时间（HH:mm）", "03:00", 80);
        newTime.Margin = new Thickness(8, 0, 0, 0);
        addRow.Children.Add(newTime);

        var newAction = UiKit.Text("到点开跑一条龙", 12.5, Secondary);
        newAction.VerticalAlignment = VerticalAlignment.Center;
        newAction.Margin = new Thickness(12, 0, 12, 0);
        UiKit.SetId(newAction, "Shift_NewAction", "新班次要做什么");
        addRow.Children.Add(newAction);

        var add = UiKit.Button("Shift_Add", "加一条", primary: true, height: 32);
        addRow.Children.Add(add);
        addStack.Children.Add(addRow);

        var hint = UiKit.Text("", 12, Dim);
        hint.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetAutomationId(hint, "Shift_Hint");
        addStack.Children.Add(hint);
        addCard.Child = addStack;
        host.Children.Add(addCard);

        // 定时留痕摘要：在排班页也能直接看到定时触发/取消/跳过记录
        var logSummary = UiKit.Text("还没有定时记录", 12, Secondary);
        logSummary.Margin = new Thickness(0, 10, 0, 0);
        AutomationProperties.SetAutomationId(logSummary, "Schedule_LogSummary");
        host.Children.Add(logSummary);
        var logHost = new StackPanel();
        AutomationProperties.SetAutomationId(logHost, "Schedule_LogHost");
        host.Children.Add(logHost);

        Action repaint = () => { };
        void SetHint(string text, Brush brush) { hint.Text = text; hint.Foreground = brush; }

        ShellSettings Load() { ShellSettings s = store.Load(); RuleSeed.Normalize(s); return s; }
        void Commit(ShellSettings settings) { store.Save(settings); runner.Replan(); }

        void SaveBuiltIn()
        {
            TextBox? box = FindIdBox(rows, "Schedule_TimeBox");
            if (box == null || !DailySchedule.TryParse(box.Text, out TimeOnly time))
            {
                scheduleHint.Text = "时间得写成 02:00 这样（24 小时制）。现在还是原来那个点。";
                scheduleHint.Foreground = Warn;
                return;
            }
            box.Text = DailySchedule.Format(time);
            runner.Apply(new DailySchedule(true, time));
            scheduleHint.Text = $"记住了：每天 {DailySchedule.Format(time)} 跑（到点自动开跑一条龙）。";
            scheduleHint.Foreground = Secondary;
            repaint();
        }

        void CancelBuiltIn()
        {
            runner.Apply(new DailySchedule(false, runner.Schedule.Time));
            SchedulePanel.Note("定时已取消。");
            scheduleHint.Text = "定时已取消。到点不会再跑，设的时间还留着，随时能再开。";
            scheduleHint.Foreground = Secondary;
            repaint();
        }

        save.Click += (_, _) => SaveBuiltIn();
        cancel.Click += (_, _) => CancelBuiltIn();

        void AddShift()
        {
            if (!DailySchedule.TryParse(newTime.Text, out TimeOnly time))
            {
                SetHint("时间得写成 03:00 这样（24 小时制）。", Warn);
                return;
            }
            string formatted = DailySchedule.Format(time);
            RuleActionKind action = RuleActionKind.StartRun;
            ShellSettings settings = Load();
            RuleDefinition candidate = SchedulePlan.NewRule(settings.Rules, formatted, action);
            RuleCheck check = SchedulePlan.Check(settings.Rules, candidate);
            if (!check.Ok) { SetHint(check.Message, Warn); return; }

            settings.Rules.Add(candidate);
            Commit(settings);
            newTime.Text = formatted;
            SetHint(check.Message.Length > 0 ? check.Message : $"加上了：{formatted} 开跑一条龙。",
                check.Message.Length > 0 ? Secondary : Good);
            repaint();
        }

        void ToggleShift(RuleDefinition rule, bool on)
        {
            ShellSettings settings = Load();
            RuleDefinition? target = SchedulePlan.Find(settings.Rules, rule.Id);
            if (target == null) return;
            target.Enabled = on;
            Commit(settings);
            SetHint(on ? $"「{target.Name}」会照常到点执行。" : $"「{target.Name}」关掉了，到点不做。", Secondary);
            repaint();
        }

        void RetimeShift(RuleDefinition rule, TextBox box)
        {
            if (!DailySchedule.TryParse(box.Text, out TimeOnly time))
            {
                SetHint("时间得写成 03:00 这样（24 小时制）。这次没改。", Warn);
                return;
            }
            ShellSettings settings = Load();
            RuleDefinition? target = SchedulePlan.Find(settings.Rules, rule.Id);
            if (target?.Trigger == null) return;
            string formatted = DailySchedule.Format(time);
            string old = target.Trigger.Time;
            target.Trigger.Time = formatted;
            target.Name = SchedulePlan.DefaultName(formatted, target.Actions.Count > 0 ? target.Actions[0].Kind : RuleActionKind.StartRun);
            RuleCheck check = SchedulePlan.Check(settings.Rules, target);
            if (!check.Ok) { target.Trigger.Time = old; SetHint(check.Message, Warn); return; }
            Commit(settings);
            SetHint($"改成 {formatted} 了。", Good);
            repaint();
        }

        void RemoveShift(RuleDefinition rule)
        {
            ShellSettings settings = Load();
            settings.Rules.RemoveAll(r => r != null && r.Id == rule.Id);
            Commit(settings);
            SetHint($"删掉了「{rule.Name}」。", Secondary);
            repaint();
        }

        Border BuildRow(RuleDefinition rule, ScheduleRow row, DateTimeOffset now, bool paintingFlagOut)
        {
            var card = new Border
            {
                Background = ThemePalette.Inset,
                BorderBrush = ThemePalette.CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 4, 0, 0),
            };
            var line = new Grid { VerticalAlignment = VerticalAlignment.Center };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 第一列：时间（内置行用 Schedule_TimeBox 可编辑；自定义行可改）
            var timePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!row.EditedHere)
            {
                var box = UiKit.Input("Schedule_TimeBox", "每天几点跑（HH:mm）", row.Time, 80);
                box.Height = 32;
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) SaveBuiltIn(); };
                timePanel.Children.Add(box);
            }
            else
            {
                var box = UiKit.Input("Shift_Time_" + row.RuleId, $"{row.Name} 的时间", row.Time, 80);
                box.Height = 30;
                timePanel.Children.Add(box);
                var saveBtn = UiKit.Button("Shift_Save_" + row.RuleId, "改", false, 30);
                saveBtn.Padding = new Thickness(10, 0, 10, 0);
                saveBtn.Margin = new Thickness(6, 0, 0, 0);
                saveBtn.Click += (_, _) => RetimeShift(rule, box);
                timePanel.Children.Add(saveBtn);
            }
            Grid.SetColumn(timePanel, 0);
            line.Children.Add(timePanel);

            // 第二列：干什么 + 状态文字（字号 12.5 / 12）
            var what = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            what.Children.Add(UiKit.Text(row.EditedHere ? row.Name : "每天固定开跑一条龙", 13, Primary, bold: true));
            var sub = UiKit.Text(row.ActionText + FiredText(row, now), 12, SchedulePlan.HasRunToday(row, now) ? Good : Dim);
            sub.Margin = new Thickness(0, 2, 0, 0);
            what.Children.Add(sub);
            Grid.SetColumn(what, 1);
            line.Children.Add(what);

            // 第三列：带文字标签的 ToggleSwitch + 删除按钮
            var tail = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var stateLabel = UiKit.Text(row.Enabled ? "开" : "关", 12, row.Enabled ? ThemePalette.Accent : Dim);
            stateLabel.VerticalAlignment = VerticalAlignment.Center;
            stateLabel.Margin = new Thickness(0, 0, 6, 0);
            tail.Children.Add(stateLabel);

            var toggle = new CheckBox
            {
                Style = (Style)Application.Current.FindResource("ToggleSwitch"),
                IsChecked = row.Enabled,
                Margin = new Thickness(0, 0, 8, 0),
            };
            UiKit.SetId(toggle, "Shift_Enabled_" + row.RuleId, $"「{row.Name}」到点开关");
            bool painting = false;
            toggle.Checked += (_, _) => { if (!painting) ToggleShift(rule, true); };
            toggle.Unchecked += (_, _) => { if (!painting) ToggleShift(rule, false); };
            // 保证内部 painting 门控在重画时不误触发
            painting = true; toggle.IsChecked = row.Enabled; painting = false;
            tail.Children.Add(toggle);

            if (row.EditedHere)
            {
                var del = UiKit.Button("Shift_Delete_" + row.RuleId, "删", false, 30);
                del.Padding = new Thickness(10, 0, 10, 0);
                del.Height = 30;
                bool armed = false;
                var resetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                resetTimer.Tick += (_, _) => { armed = false; del.Content = "删"; del.Foreground = Primary; resetTimer.Stop(); };
                del.Click += (_, _) =>
                {
                    if (!armed)
                    {
                        armed = true;
                        del.Content = "真删？";
                        del.Foreground = ThemePalette.Bad;
                        resetTimer.Start();
                        return;
                    }
                    resetTimer.Stop();
                    RemoveShift(rule);
                };
                tail.Children.Add(del);
            }

            Grid.SetColumn(tail, 2);
            line.Children.Add(tail);
            card.Child = line;
            return card;
        }

        add.Click += (_, _) => AddShift();
        newTime.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddShift(); };

        refresh = () =>
        {
            ShellSettings settings = Load();
            DailySchedule schedule = runner.Schedule;
            next.Text = schedule.Enabled ? runner.DescribeBuiltInNext() : "定时已取消。";
            next.Foreground = schedule.Enabled ? ThemePalette.Accent : Dim;
            cancel.IsEnabled = schedule.Enabled;

            IReadOnlyList<ScheduleRow> list = SchedulePlan.Rows(settings.Rules);
            DateTimeOffset now = DateTimeOffset.Now;
            summary.Text = list.Count == 0 ? "还没有排班" : SchedulePlan.DescribeSummary(list);
            summary.Foreground = Secondary;

            var notes = SchedulePanel.SnapshotNotes();
            logSummary.Text = notes.Count == 0 ? "还没有定时记录" : $"定时记录（最近 {notes.Count} 条）：";
            logHost.Children.Clear();
            foreach (string n in notes)
            {
                var nl = UiKit.Text(n, 12, Secondary);
                nl.Margin = new Thickness(0, 2, 0, 0);
                logHost.Children.Add(nl);
            }

            rows.Children.Clear();
            foreach (ScheduleRow row in list)
            {
                RuleDefinition? rule = SchedulePlan.Find(settings.Rules, row.RuleId);
                if (rule == null) continue;
                rows.Children.Add(BuildRow(rule, row, now, false));
            }
        };

        repaint = refresh;
        refresh();
        return host;
    }

    private static string FiredText(ScheduleRow row, DateTimeOffset now)
        => SchedulePlan.HasRunToday(row, now) ? " · " + DescribeWhen(row.LastFiredAt) : "";

    private static string DescribeWhen(string lastFiredAt)
    {
        if (!DateTime.TryParse(lastFiredAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime at)) return "今天跑过";
        return $"今天 {at:HH:mm} 跑过";
    }

    private static TextBox? FindIdBox(DependencyObject root, string id)
    {
        if (root is TextBox tb && AutomationProperties.GetAutomationId(tb) == id) return tb;
        foreach (var c in LogicalTreeHelper.GetChildren(root))
            if (c is DependencyObject d) { var r = FindIdBox(d, id); if (r != null) return r; }
        return null;
    }
}
