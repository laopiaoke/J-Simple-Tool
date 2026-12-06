using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.Core;
using DragonButler.Core.M1;
using DragonButler.Core.M2;

namespace DragonButler.App.M1;

/// <summary>
/// 排班表：今晚有几个点、每个点做什么、哪个点已经跑过了。
///
/// <para>
/// 数据不另存一份，全部投影设置文件里那些「到点」规则（<see cref="SchedulePlan.Rows"/>）。
/// 另存一份时间的结果必然是「表上写着 03:00、引擎按 02:00 跑」，
/// 这种错用户看不出来，只会觉得「它昨晚没照我说的做」。
/// </para>
///
/// <para>
/// 和上面那块「每天几点跑」的分工写在界面上：内置那一条（<c>daily-run</c>）的时间
/// 只在上面那块改，这里只显示、不给输入框。一个时间两个入口，等于两个真相。
/// </para>
/// </summary>
internal static class ScheduleBoard
{
    // v2 / U1：颜色不再各自 new 一份，统一指向 ThemePalette 里的唯实例。
    // 切主题时只改那些 SolidColorBrush 的 Color，这里抓着的引用一直有效。
    private static Brush Primary => DragonButler.App.Theme.ThemePalette.TextPrimary;
    private static Brush Secondary => DragonButler.App.Theme.ThemePalette.TextSecondary;
    private static Brush Dim => DragonButler.App.Theme.ThemePalette.TextDim;
    private static Brush Warn => DragonButler.App.Theme.ThemePalette.Warn;
    private static Brush Bad => DragonButler.App.Theme.ThemePalette.Bad;
    private static Brush Good => DragonButler.App.Theme.ThemePalette.Good;

    /// <summary>
    /// 动作下拉里只有「开跑一条龙」。
    ///
    /// <para>
    /// 关机不在里面，不是漏了：它要按这一趟的结果说话（跑完了 / 失败了 / 你手动停了），
    /// 到点那一刻根本没有「这一趟」。放进来用户会加一条「03:30 关机」，
    /// 到点什么都不发生——那正是任务书要拦的「点了没反应」。
    /// </para>
    /// <para>
    /// 静音和关屏也不在里面。它们本来是「跑的时候关掉、跑完自己恢复」的一对，
    /// 单独排一个「到点静音」，到点真会静，然后这一晚再没有东西会把它打开。
    /// 校验层（<c>RuleValidator.OrphanState</c>）也拦着，这里不列只是为了
    /// 让用户一开始就选不到，而不是选完再被拒。
    /// </para>
    /// </summary>
    private static readonly IReadOnlyList<RuleActionKind> MenuActions = SchedulePlan.EditableActions;

    public static UIElement Build(ScheduleRunner runner, ShellSettingsStore store, out Action refresh)
    {
        var host = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };

        host.Children.Add(new TextBlock
        {
            Text = "排班表",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = Primary,
        });

        host.Children.Add(new TextBlock
        {
            Text = "今晚到点做的事都列在下面，一行一件事。改完立刻生效，关掉再打开还在。",
            FontSize = 11,
            LineHeight = 18,
            Margin = new Thickness(0, 5, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Secondary,
        });

        var summary = new TextBlock
        {
            FontSize = 12,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Good,
        };
        AutomationProperties.SetAutomationId(summary, "Shift_Summary");
        host.Children.Add(summary);

        var rows = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        // 这一层故意不给 AutomationId：WPF 的 StackPanel 是纯布局元素，
        // 挂上去也不进 UIA 树（自动测试会以为这一块丢了，R2 时踩过一次）。
        // 要验「表上有几行」就按行自己的 Shift_Time_<id> 去数。
        host.Children.Add(rows);

        // 空态不另起一行文字：上面那句摘要本来就是「还没有排班。」，
        // 再摆一句只说一次的空态提示，等于同一件事说两遍，
        // 而且第二句会随行数显隐，自动测试拿它当「表在不在」的判据就会时有时无。

        // ---- 新增一行 ----
        var addRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 10, 0, 0),
        };

        var newTime = new TextBox
        {
            Text = "03:00",
            Width = 64,
            Height = 28,
            FontSize = 12,
            TextAlignment = TextAlignment.Center,
            Background = DragonButler.App.Theme.ThemePalette.InputBg,
            Foreground = Primary,
            BorderBrush = DragonButler.App.Theme.ThemePalette.InputBorder,
        };
        AutomationProperties.SetAutomationId(newTime, "Shift_NewTime");
        AutomationProperties.SetName(newTime, "新班次的时间（HH:mm）");
        addRow.Children.Add(newTime);

        // 动作只剩「开跑一条龙」一种（理由见 MenuActions）。一级选项的下拉框
        // 摆在那里只是给人一个假选择，所以直接写死一句说明；标识仍然是
        // Shift_NewAction，自动测试照旧按它找。
        var newAction = new TextBlock
        {
            Text = "到点开跑一条龙",
            Width = 118,
            Height = 28,
            FontSize = 12,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Foreground = Secondary,
        };
        AutomationProperties.SetAutomationId(newAction, "Shift_NewAction");
        AutomationProperties.SetName(newAction, "新班次要做什么");
        addRow.Children.Add(newAction);

        Button add = Small("Shift_Add", "加一条", "把这个时间和动作加进排班表。");
        add.Margin = new Thickness(8, 0, 0, 0);
        addRow.Children.Add(add);

        host.Children.Add(addRow);

        var hint = new TextBlock
        {
            FontSize = 10.5,
            LineHeight = 17,
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Dim,
        };
        AutomationProperties.SetAutomationId(hint, "Shift_Hint");
        host.Children.Add(hint);

        Action repaint = () => { };

        void SetHint(string text, Brush brush)
        {
            hint.Text = text;
            hint.Foreground = brush;
        }

        // ---- 存盘：一处写，写完让班次表重排 ----
        void Commit(ShellSettings settings, string what)
        {
            // 保存前先 Project：内置那两条的时间/开关要灌回老字段，
            // 否则界面上「每天几点跑」那一块还显示旧时间。
            _ = what;
            store.Save(settings);
            runner.Replan();
        }

        ShellSettings Load()
        {
            ShellSettings s = store.Load();
            RuleSeed.Normalize(s);
            return s;
        }

        void AddShift()
        {
            if (!DailySchedule.TryParse(newTime.Text, out TimeOnly time))
            {
                SetHint("时间得写成 03:00 这样（24 小时制）。", Warn);
                return;
            }

            string formatted = DailySchedule.Format(time);
            RuleActionKind action = MenuActions[0];

            ShellSettings settings = Load();
            RuleDefinition candidate = SchedulePlan.NewRule(settings.Rules, formatted, action);

            RuleCheck check = SchedulePlan.Check(settings.Rules, candidate);
            if (!check.Ok)
            {
                // 冲突就在这里拦住，不进文件。放进去再报警，等于让用户先踩一脚。
                SetHint(check.Message, Warn);
                return;
            }

            settings.Rules.Add(candidate);
            Commit(settings, "新增班次");

            newTime.Text = formatted;
            SetHint(check.Message.Length > 0 ? check.Message : $"加上了：{formatted} {candidate.Name}。",
                check.Message.Length > 0 ? Secondary : Good);
            repaint();
        }

        void ToggleShift(RuleDefinition rule, bool on)
        {
            ShellSettings settings = Load();
            RuleDefinition? target = SchedulePlan.Find(settings.Rules, rule.Id);
            if (target == null) return;

            target.Enabled = on;
            Commit(settings, "开关班次");
            SetHint(on ? $"「{target.Name}」会照常到点执行。" : $"「{target.Name}」关掉了，到点不做。",
                Secondary);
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
            if (!check.Ok)
            {
                target.Trigger.Time = old;
                SetHint(check.Message, Warn);
                return;
            }

            Commit(settings, "改时间");
            SetHint($"改成 {formatted} 了。", Good);
            repaint();
        }

        void RemoveShift(RuleDefinition rule)
        {
            ShellSettings settings = Load();
            settings.Rules.RemoveAll(r => r != null && r.Id == rule.Id);
            Commit(settings, "删班次");
            SetHint($"删掉了「{rule.Name}」。", Secondary);
            repaint();
        }

        add.Click += (_, _) => AddShift();
        newTime.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) AddShift();
        };

        refresh = () =>
        {
            ShellSettings settings = Load();
            IReadOnlyList<ScheduleRow> list = SchedulePlan.Rows(settings.Rules);
            DateTimeOffset now = DateTimeOffset.Now;

            summary.Text = SchedulePlan.DescribeSummary(list);
            summary.Foreground = list.Count == 0 ? Dim : Good;

            rows.Children.Clear();

            foreach (ScheduleRow row in list)
            {
                RuleDefinition? rule = SchedulePlan.Find(settings.Rules, row.RuleId);
                if (rule == null) continue;
                rows.Children.Add(BuildRow(rule, row, now));
            }
        };

        repaint = refresh;

        // ---- 一行 ----
        Border BuildRow(RuleDefinition rule, ScheduleRow row, DateTimeOffset now)
        {
            var card = new Border
            {
                Background = DragonButler.App.Theme.ThemePalette.InputBg,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 4, 0, 0),
            };

            var line = new StackPanel { Orientation = Orientation.Horizontal };
            card.Child = line;

            // 时间：自己加的可以改，内置的只显示。
            if (row.EditedHere)
            {
                var box = new TextBox
                {
                    Text = row.Time,
                    Width = 62,
                    Height = 26,
                    FontSize = 12,
                    TextAlignment = TextAlignment.Center,
                    Background = DragonButler.App.Theme.ThemePalette.AltCard,
                    Foreground = Primary,
                    BorderBrush = DragonButler.App.Theme.ThemePalette.InputBorder,
                    VerticalContentAlignment = VerticalAlignment.Center,
                };
                AutomationProperties.SetAutomationId(box, "Shift_Time_" + row.RuleId);
                AutomationProperties.SetName(box, $"{row.Name} 的时间");
                line.Children.Add(box);

                Button save = Small("Shift_Save_" + row.RuleId, "改", "把这个时间存下来。");
                save.Margin = new Thickness(6, 0, 0, 0);
                save.Height = 26;
                save.Click += (_, _) => RetimeShift(rule, box);
                line.Children.Add(save);
            }
            else
            {
                var time = new TextBlock
                {
                    Text = row.Time,
                    Width = 62,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Primary,
                };
                AutomationProperties.SetAutomationId(time, "Shift_Time_" + row.RuleId);
                line.Children.Add(time);
            }

            var what = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            what.Children.Add(new TextBlock
            {
                Text = row.Name,
                FontSize = 12,
                Foreground = Primary,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            what.Children.Add(new TextBlock
            {
                Text = row.ActionText + FiredText(row, now),
                FontSize = 10.5,
                Margin = new Thickness(0, 2, 0, 0),
                Foreground = SchedulePlan.HasRunToday(row, now) ? Good : Dim,
            });
            line.Children.Add(what);

            var tail = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            };
            line.Children.Add(tail);

            var toggle = new CheckBox
            {
                IsChecked = row.Enabled,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "关掉之后这个点到点不做，但还留在表上。",
            };
            AutomationProperties.SetAutomationId(toggle, "Shift_Enabled_" + row.RuleId);
            AutomationProperties.SetName(toggle, $"「{row.Name}」到点执行");
            toggle.Checked += (_, _) => ToggleShift(rule, true);
            toggle.Unchecked += (_, _) => ToggleShift(rule, false);
            tail.Children.Add(toggle);

            if (row.EditedHere)
            {
                Button del = Small("Shift_Delete_" + row.RuleId, "删", "从排班表里去掉这一条。");
                del.Margin = new Thickness(8, 0, 0, 0);
                del.Height = 26;
                // 没有弹窗可问，就用两下：先变成「真删？」，再点一下才真删。
                // 比一次点掉安全，也比弹窗省事——这一条删错了不会丢别的数据。
                bool armed = false;
                del.Click += (_, _) =>
                {
                    if (!armed)
                    {
                        armed = true;
                        del.Content = "真删？";
                        del.ToolTip = "再点一下就从表上删掉。";
                        return;
                    }
                    RemoveShift(rule);
                };
                tail.Children.Add(del);
            }

            return card;
        }

        refresh();
        return host;
    }

    private static string FiredText(ScheduleRow row, DateTimeOffset now)
        => SchedulePlan.HasRunToday(row, now) ? " · " + DescribeWhen(row.LastFiredAt) : "";

    private static string DescribeWhen(string lastFiredAt)
    {
        // 「今天 02:00 跑过」里的时间部分。SchedulePlan 已经有整句版本，
        // 这里只要时间，所以自己截一下，避免出现两个「今天」。
        if (!DateTime.TryParse(lastFiredAt, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime at)) return "今天跑过";
        return $"今天 {at:HH:mm} 跑过";
    }

    private static Button Small(string automationId, string text, string tip)
    {
        var b = new Button
        {
            Style = (Style)System.Windows.Application.Current.FindResource("PanelButton"),
            Content = text,
            Height = 26,
            Padding = new Thickness(10, 0, 10, 0),
            FontSize = 11,
            ToolTip = tip,
        };
        AutomationProperties.SetAutomationId(b, automationId);
        return b;
    }
}
