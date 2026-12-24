using System.Threading;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// 单窗位置行为两条（替代原双模式「功能窗拖得走/拖不走」）：
/// 不再有可脱离主窗的功能窗，挪动主窗时内部导航与内容同步跟随。
/// </summary>
public sealed partial class ShellTests
{
    [Fact]
    public void 单窗模式_移动主窗不会产生脱离的独立功能窗()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Shift");
        Thread.Sleep(Settle);
        shell.MoveFeatureBy(150, 90);
        Thread.Sleep(Settle);
        Assert.Equal(1, shell.CountAppWindows());
        Assert.Equal(0, shell.CountFeatureWindows());
        Find(shell.Launcher, "Schedule_TimeBox");
    }

    [Fact]
    public void 单窗模式_移动主窗后内部布局相对偏移保持不变()
    {
        using var shell = Shell.Launch();
        var navBefore = Find(shell.Launcher, "Launcher_Card_Shift").BoundingRectangle;
        var lBefore = shell.Launcher.BoundingRectangle;
        double relBefore = navBefore.Left - lBefore.Left;

        shell.MoveLauncherBy(100, 60);
        Thread.Sleep(Settle);
        var navAfter = Find(shell.Launcher, "Launcher_Card_Shift").BoundingRectangle;
        var lAfter = shell.Launcher.BoundingRectangle;
        double relAfter = navAfter.Left - lAfter.Left;

        Assert.InRange(relAfter - relBefore, -3, 3);
        Assert.InRange(lAfter.Left - lBefore.Left, 95, 105);
    }
}
