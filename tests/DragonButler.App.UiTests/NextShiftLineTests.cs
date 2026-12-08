using System;
using System.Linq;
using System.Threading;
using DragonButler.Core;
using DragonButler.Core.M2;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 / B2 的那一行只读提示：一条龙窗里的「下一次：××」。
///
/// <para>
/// 三件事必须同时成立，缺一条这行就是装饰品：
/// 没有班次时写「暂无排班」（不是空白、不是整行消失）、
/// 排了班次以后写得出那个时间、排班增删与开关之后跟着变——
/// 显示过期时间的提示比不显示更坏。
/// </para>
///
/// <para>
/// 为什么用经典模式：效率模式下永远只有一扇功能窗，点值勤表就把一条龙窗换掉了，
/// 根本验不到「另一个窗口改了排班，这一行的字跟着变」。两扇窗同时开着才验得动。
/// </para>
/// </summary>
public sealed partial class ShellTests
{
    private const string DragonTitle = "一条龙";
    private const string ShiftTitle = "凯瑟琳值勤表";

    /// <summary>打开一条龙窗，返回它。</summary>
    private static Window OpenDragon(Shell shell)
    {
        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(shell.WaitForFeatureWindow(total: 1), "点一条龙卡之后没有出现功能窗");
        Window? window = shell.FeatureWindow(DragonTitle);
        Assert.NotNull(window);
        return window!;
    }

    /// <summary>在那扇已经开着的功能窗上找控件（经典模式下按标题挑，不按「唯一那扇」）。</summary>
    private static Window OpenShiftBesideDragon(Shell shell)
    {
        Click(shell.Launcher, "Launcher_Card_Shift");
        Assert.True(shell.WaitForFeatureWindow(total: 2), "点凯瑟琳值勤表卡之后没有第二扇窗");
        Window? window = shell.FeatureWindow(ShiftTitle);
        Assert.NotNull(window);
        return window!;
    }

    /// <summary>读那一行按钮上的字。</summary>
    private static string NextShiftText(Window dragon) => Find(dragon, "Dragon_NextShift").Name;

    [Fact]
    public void 一条龙窗_没有排班时那一行写暂无排班()
    {
        using var shell = Shell.Launch(LauncherMode.Classic);
        Window dragon = OpenDragon(shell);

        // 出厂状态：内置那条「每天跑」默认是关着的，所以表上没有真会响的班次。
        // 这一行必须写出来，不能空着也不能整行消失——一行字忽然不见，
        // 用户第一反应是界面坏了。
        Assert.Equal("暂无排班", NextShiftText(dragon));
    }

    [Fact]
    public void 一条龙窗_下一次跟着排班增删刷新()
    {
        using var shell = Shell.Launch(LauncherMode.Classic);
        Window dragon = OpenDragon(shell);
        Window shift = OpenShiftBesideDragon(shell);

        // 在值勤表里加一条 05:20 开跑。
        TextBox time = Find(shift, "Shift_NewTime").AsTextBox();
        time.Text = "05:20";
        time.Focus();
        Thread.Sleep(Settle);
        Click(shift, "Shift_Add");
        Thread.Sleep(Settle);

        ShellSettings saved = new ShellSettingsStore(shell.SettingsPath).Load();
        RuleDefinition added = Assert.Single(saved.Rules, r =>
            r.Trigger?.Kind == RuleTriggerKind.AtTime && r.Trigger.Time == "05:20");

        // 一条龙窗没被重开过：这一行是靠自己订阅 runner.Changed 刷出来的。
        // 写死成「开窗时拍一张」的话，这里读到的还是「暂无排班」。
        bool updated = WaitUntil(
            () => NextShiftText(dragon).Contains("05:20", StringComparison.Ordinal),
            TimeSpan.FromSeconds(8));
        Assert.True(updated, $"加了 05:20 之后一行还是「{NextShiftText(dragon)}」");

        // 删掉之后回到「暂无排班」，不许留着一个已经不会发生的时间。
        Click(shift, "Shift_Delete_" + added.Id);
        Thread.Sleep(Settle);
        Click(shift, "Shift_Delete_" + added.Id);
        Thread.Sleep(Settle);

        bool reverted = WaitUntil(
            () => NextShiftText(dragon) == "暂无排班",
            TimeSpan.FromSeconds(8));
        Assert.True(reverted, $"删掉班次之后一行还是「{NextShiftText(dragon)}」");
    }

    [Fact]
    public void 一条龙窗_关掉的班次不算下一次()
    {
        using var shell = Shell.Launch(LauncherMode.Classic);
        Window dragon = OpenDragon(shell);
        Window shift = OpenShiftBesideDragon(shell);

        TextBox time = Find(shift, "Shift_NewTime").AsTextBox();
        time.Text = "09:45";
        time.Focus();
        Thread.Sleep(Settle);
        Click(shift, "Shift_Add");
        Thread.Sleep(Settle);

        ShellSettings saved = new ShellSettingsStore(shell.SettingsPath).Load();
        RuleDefinition added = Assert.Single(saved.Rules, r =>
            r.Trigger?.Kind == RuleTriggerKind.AtTime && r.Trigger.Time == "09:45");
        Assert.True(WaitUntil(
            () => NextShiftText(dragon).Contains("09:45", StringComparison.Ordinal),
            TimeSpan.FromSeconds(8)));

        // 关掉它：班次还在表上（看得见），但到点不响，所以这一行不该再拿它当「下一次」。
        // 班次表那边一直是这个口径（关掉的不算下一次），两个界面说的是同一件事。
        Click(shift, "Shift_Enabled_" + added.Id);
        Thread.Sleep(Settle);

        ShellSettings off = new ShellSettingsStore(shell.SettingsPath).Load();
        Assert.False(Assert.Single(off.Rules, r => r.Id == added.Id).Enabled);

        bool cleared = WaitUntil(
            () => NextShiftText(dragon) == "暂无排班",
            TimeSpan.FromSeconds(8));
        Assert.True(cleared, $"关掉班次之后一行还是「{NextShiftText(dragon)}」");
    }
}
