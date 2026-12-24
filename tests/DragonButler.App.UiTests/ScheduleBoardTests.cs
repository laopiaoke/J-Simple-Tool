using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DragonButler.Core;
using DragonButler.Core.M2;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 / S1 的界面判据：排班表看得见、加得进、拦得住、删得掉、内置那条不给改。
///
/// <para>
/// 这里不等到点真跑（那是真机自测的事，一趟要等一分钟）。这一组守的是
/// 「表上写的东西和设置文件里的是不是同一件事」——那是排班表最容易骗人的地方：
/// 界面加了一行、文件里没有，或者反过来。
/// </para>
/// </summary>
public sealed partial class ShellTests
{
    private static readonly string[] ShiftIds =
    {
        "Shift_Summary",
        "Shift_NewTime",
        "Shift_NewAction",
        "Shift_Add",
        "Shift_Hint",
    };

    /// <summary>
    /// 打开「凯瑟琳值勤表」。v2 / B2：排班表从一条龙窗搬到了这一扇窗，
    /// 这条路径也就跟着搬——排班只在这一处改，测试也只在那一处找控件。
    /// </summary>
    private static Window OpenShift(Shell shell)
    {
        Click(shell.Launcher, "Launcher_Card_Shift");
        Assert.True(shell.WaitForFeatureWindow(total: 1), "点凯瑟琳值勤表卡之后没有出现功能窗");
        return shell.SingleFeatureWindow()!;
    }

    [Fact]
    public void 排班表_那几样东西都在界面上()
    {
        using var shell = Shell.Launch();
        Window feature = OpenShift(shell);

        foreach (string id in ShiftIds)
        {
            Assert.NotNull(Find(feature, id));
        }
    }

    [Fact]
    public void 排班表_内置行在唯一表格里改时间且不能被单独删除()
    {
        using var shell = Shell.Launch();
        Window feature = OpenShift(shell);

        // 2026-12-24 用户拍板合并双头为一张表：内置行的时间框（Schedule_TimeBox）就在表里直接改，
        // 内置行仍不给单独的行内改/删小按钮（防误删内置规则），自定义行才有。
        Assert.NotNull(FindOrNull(feature, "Schedule_TimeBox"));
        Assert.Null(FindOrNull(feature, "Shift_Save_" + RuleSeed.DailyRunId));
        Assert.Null(FindOrNull(feature, "Shift_Delete_" + RuleSeed.DailyRunId));
    }

    [Fact]
    public void 排班表_加一条就落盘而且重开还在()
    {
        using var shell = Shell.Launch();
        Window feature = OpenShift(shell);

        TextBox time = Find(feature, "Shift_NewTime").AsTextBox();
        time.Text = "05:20";
        time.Focus();
        Thread.Sleep(Settle);
        Click(feature, "Shift_Add");
        Thread.Sleep(Settle);

        // 磁盘上是真的多了一条「到点」规则，不只是界面上多了一行。
        ShellSettings saved = new ShellSettingsStore(shell.SettingsPath).Load();
        RuleDefinition? added = saved.Rules.FirstOrDefault(r =>
            r.Trigger?.Kind == RuleTriggerKind.AtTime && r.Trigger.Time == "05:20");
        Assert.NotNull(added);
        Assert.True(added!.Enabled);
        Assert.Equal(RuleActionKind.StartRun, added.Actions[0].Kind);

        // 表上那行也在：时间格子带它的标识。
        Assert.NotNull(Find(feature, "Shift_Time_" + added.Id));

        // 关掉窗口再从启动器点开：还在。
        Window again = OpenShift(shell);
        Assert.NotNull(Find(again, "Shift_Time_" + added.Id));
    }

    [Fact]
    public void 排班表_同一分钟同一个动作会被拦住()
    {
        using var shell = Shell.Launch();
        Window feature = OpenShift(shell);

        // 先加一条 06:10 开跑。
        TextBox time = Find(feature, "Shift_NewTime").AsTextBox();
        time.Text = "06:10";
        time.Focus();
        Thread.Sleep(Settle);
        Click(feature, "Shift_Add");
        Thread.Sleep(Settle);

        int before = new ShellSettingsStore(shell.SettingsPath).Load().Rules
            .Count(r => r.Trigger?.Kind == RuleTriggerKind.AtTime);

        // 再加一条同一分钟的同一个动作：该被拦住并说人话。
        time = Find(feature, "Shift_NewTime").AsTextBox();
        time.Text = "06:10";
        time.Focus();
        Thread.Sleep(Settle);
        Click(feature, "Shift_Add");
        Thread.Sleep(Settle);

        string hint = Find(feature, "Shift_Hint").Name;
        Assert.Contains("06:10", hint, StringComparison.Ordinal);
        Assert.Contains("换个时间", hint, StringComparison.Ordinal);

        int after = new ShellSettingsStore(shell.SettingsPath).Load().Rules
            .Count(r => r.Trigger?.Kind == RuleTriggerKind.AtTime);
        Assert.Equal(before, after);
    }

    [Fact]
    public void 排班表_删掉之后表上文件和内存都没有()
    {
        using var shell = Shell.Launch();
        Window feature = OpenShift(shell);

        TextBox time = Find(feature, "Shift_NewTime").AsTextBox();
        time.Text = "07:40";
        time.Focus();
        Thread.Sleep(Settle);
        Click(feature, "Shift_Add");
        Thread.Sleep(Settle);

        ShellSettings saved = new ShellSettingsStore(shell.SettingsPath).Load();
        RuleDefinition added = Assert.Single(saved.Rules, r =>
            r.Trigger?.Kind == RuleTriggerKind.AtTime && r.Trigger.Time == "07:40");

        // 两下才真删：第一下变成「真删？」，第二下才动手。删错了不丢别的数据，
        // 但没有弹窗可问，两下确认是这里能做到的最轻的保护。
        Click(feature, "Shift_Delete_" + added.Id);
        Thread.Sleep(Settle);
        Assert.NotNull(FindOrNull(feature, "Shift_Time_" + added.Id));

        Click(feature, "Shift_Delete_" + added.Id);
        Thread.Sleep(Settle);

        Assert.Null(FindOrNull(feature, "Shift_Time_" + added.Id));
        ShellSettings after = new ShellSettingsStore(shell.SettingsPath).Load();
        Assert.DoesNotContain(after.Rules, r => r.Id == added.Id);
    }

    [Fact]
    public void 排班表_关掉一个班次只是关掉不是删掉()
    {
        using var shell = Shell.Launch();
        Window feature = OpenShift(shell);

        TextBox time = Find(feature, "Shift_NewTime").AsTextBox();
        time.Text = "08:30";
        time.Focus();
        Thread.Sleep(Settle);
        Click(feature, "Shift_Add");
        Thread.Sleep(Settle);

        ShellSettings saved = new ShellSettingsStore(shell.SettingsPath).Load();
        RuleDefinition added = Assert.Single(saved.Rules, r =>
            r.Trigger?.Kind == RuleTriggerKind.AtTime && r.Trigger.Time == "08:30");

        Click(feature, "Shift_Enabled_" + added.Id);
        Thread.Sleep(Settle);

        ShellSettings off = new ShellSettingsStore(shell.SettingsPath).Load();
        RuleDefinition after = Assert.Single(off.Rules, r => r.Id == added.Id);
        Assert.False(after.Enabled);
        Assert.Equal("08:30", after.Trigger.Time);
    }
}
