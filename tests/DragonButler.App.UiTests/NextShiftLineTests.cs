using System.Threading;
using DragonButler.Core;
using DragonButler.Core.M2;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// 「今晚」页的「下一次排班」行：无排班写「暂无排班」，增删开关班次后实时更新。
/// 单窗设计下改为「切到定时排班页操作 → 切回今晚页验证」，业务判据不变。
/// </summary>
public sealed partial class ShellTests
{
    private static string NextShiftText(Window dragon) => Find(dragon, "Dragon_NextShift").Name;

    [Fact]
    public void 今晚页_没有排班时那一行写暂无排班()
    {
        using var shell = Shell.Launch();
        Assert.Equal("暂无排班", NextShiftText(shell.Launcher));
    }

    [Fact]
    public void 今晚页_下一次跟着排班增删刷新()
    {
        using var shell = Shell.Launch();

        Click(shell.Launcher, "Launcher_Card_Shift");
        Thread.Sleep(Settle);
        TextBox time = Find(shell.Launcher, "Shift_NewTime").AsTextBox();
        time.Text = "05:20";
        time.Focus();
        Thread.Sleep(Settle);
        Click(shell.Launcher, "Shift_Add");
        Thread.Sleep(Settle);

        ShellSettings saved = new ShellSettingsStore(shell.SettingsPath).Load();
        RuleDefinition added = Assert.Single(saved.Rules, r => r.Trigger?.Kind == RuleTriggerKind.AtTime && r.Trigger.Time == "05:20");

        Click(shell.Launcher, "Launcher_Card_Dragon");
        bool updated = WaitUntil(() => NextShiftText(shell.Launcher).Contains("05:20", StringComparison.Ordinal), TimeSpan.FromSeconds(8));
        Assert.True(updated, $"加了 05:20 后下一班还是「{NextShiftText(shell.Launcher)}」");

        Click(shell.Launcher, "Launcher_Card_Shift");
        Thread.Sleep(Settle);
        Click(shell.Launcher, "Shift_Delete_" + added.Id);
        Thread.Sleep(Settle);
        Click(shell.Launcher, "Shift_Delete_" + added.Id);
        Thread.Sleep(Settle);

        Click(shell.Launcher, "Launcher_Card_Dragon");
        bool reverted = WaitUntil(() => NextShiftText(shell.Launcher) == "暂无排班", TimeSpan.FromSeconds(8));
        Assert.True(reverted, $"删掉班次后下一班还是「{NextShiftText(shell.Launcher)}」");
    }

    [Fact]
    public void 今晚页_关掉的班次不算下一次()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Shift");
        Thread.Sleep(Settle);
        TextBox time = Find(shell.Launcher, "Shift_NewTime").AsTextBox();
        time.Text = "09:45";
        time.Focus();
        Thread.Sleep(Settle);
        Click(shell.Launcher, "Shift_Add");
        Thread.Sleep(Settle);

        ShellSettings saved = new ShellSettingsStore(shell.SettingsPath).Load();
        RuleDefinition added = Assert.Single(saved.Rules, r => r.Trigger?.Kind == RuleTriggerKind.AtTime && r.Trigger.Time == "09:45");

        Click(shell.Launcher, "Launcher_Card_Dragon");
        Assert.True(WaitUntil(() => NextShiftText(shell.Launcher).Contains("09:45", StringComparison.Ordinal), TimeSpan.FromSeconds(8)));

        Click(shell.Launcher, "Launcher_Card_Shift");
        Thread.Sleep(Settle);
        Click(shell.Launcher, "Shift_Enabled_" + added.Id);
        Thread.Sleep(Settle);

        ShellSettings off = new ShellSettingsStore(shell.SettingsPath).Load();
        Assert.False(Assert.Single(off.Rules, r => r.Id == added.Id).Enabled);

        Click(shell.Launcher, "Launcher_Card_Dragon");
        bool cleared = WaitUntil(() => NextShiftText(shell.Launcher) == "暂无排班", TimeSpan.FromSeconds(8));
        Assert.True(cleared, $"关掉班次后下一班还是「{NextShiftText(shell.Launcher)}」");
    }
}
