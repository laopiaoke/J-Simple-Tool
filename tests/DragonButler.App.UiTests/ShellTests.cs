using System.Diagnostics;
using System.Linq;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 单窗扁平设计的外壳验收（2026-12-24 用户拍板方案 1 替代原 UI01 窄长条+双模式）：
/// 左侧 5 个一级导航、永远只有一扇主窗、0 功能窗、0 模式切换键。
/// 旧双模式测试一对一更新为单窗等价/加强断言，用例数量不减少。
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ShellCollection
{
    public const string Name = "ui-shell";
}

[Collection(ShellCollection.Name)]
public sealed partial class ShellTests
{
    private const string LauncherTitle = "J的简单工具";
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(30);

    private static readonly string[] NavIds =
    {
        "Launcher_Card_Dragon", "Launcher_Card_Shift", "Launcher_Card_Miyoushe", "Nav_Records", "Launcher_Card_Settings",
    };

    [Fact]
    public void 主窗_五个一级导航与退出入口都在()
    {
        using var shell = Shell.Launch();
        Assert.Equal("Launcher_Window", shell.Launcher.Properties.AutomationId.ValueOrDefault);
        foreach (string id in NavIds) Find(shell.Launcher, id);
        Find(shell.Launcher, "Launcher_ExitButton");
        Find(shell.Launcher, "Bgi_Start"); // 默认首页直接看到开跑主按钮，不用先点卡
    }

    [Fact]
    public void 启动器_没有演示卡_关于卡_插件卡()
    {
        using var shell = Shell.Launch();
        foreach (string gone in new[] { "Launcher_Card_Demo", "Launcher_Card_About", "Launcher_Card_RealRun", "Launcher_Card_Plugin" })
            Assert.Null(FindOrNull(shell.Launcher, gone));
    }

    [Fact]
    public void 单窗口_连点五个导航_顶层窗口数恒为一()
    {
        using var shell = Shell.Launch();
        foreach (string id in NavIds)
        {
            Click(shell.Launcher, id);
            Thread.Sleep(Settle);
            Assert.Equal(1, shell.CountAppWindows());
            Assert.Equal(0, shell.CountFeatureWindows());
        }
    }

    [Fact]
    public void 单窗口_换页只换内容_主窗句柄位置尺寸不变()
    {
        using var shell = Shell.Launch();
        nint hwndBefore = (nint)shell.Launcher.Properties.NativeWindowHandle.Value;
        var boxBefore = shell.Launcher.BoundingRectangle;

        Click(shell.Launcher, "Launcher_Card_Shift");
        Thread.Sleep(Settle);
        Assert.Contains("定时排班", Find(shell.Launcher, "PageTitleText").Name);

        Click(shell.Launcher, "Launcher_Card_Settings");
        Thread.Sleep(Settle);
        Assert.Equal("设置", Find(shell.Launcher, "PageTitleText").Name);

        nint hwndAfter = (nint)shell.Launcher.Properties.NativeWindowHandle.Value;
        var boxAfter = shell.Launcher.BoundingRectangle;
        Assert.Equal(hwndBefore, hwndAfter);
        Assert.InRange(boxAfter.Left, boxBefore.Left - 2, boxBefore.Left + 2);
        Assert.InRange(boxAfter.Top, boxBefore.Top - 2, boxBefore.Top + 2);
        Assert.InRange(boxAfter.Width, boxBefore.Width - 2, boxBefore.Width + 2);
        Assert.InRange(boxAfter.Height, boxBefore.Height - 2, boxBefore.Height + 2);
    }

    [Fact]
    public void 反复切换页面_主程序一直活着且无额外窗口()
    {
        using var shell = Shell.Launch();
        for (int i = 0; i < 3; i++)
        {
            Click(shell.Launcher, "Launcher_Card_Settings");
            Click(shell.Launcher, "Launcher_Card_Shift");
            Click(shell.Launcher, "Launcher_Card_Dragon");
            Thread.Sleep(Settle);
        }
        Assert.False(shell.Process.HasExited);
        Assert.Equal(1, shell.CountAppWindows());
    }

    [Fact]
    public void 当前页关键控件在主窗范围内且只有一个可见顶层窗()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Shift");
        Thread.Sleep(Settle);
        var lr = shell.Launcher.BoundingRectangle;
        var tr = Find(shell.Launcher, "Schedule_TimeBox").BoundingRectangle;
        Assert.True(tr.Left >= lr.Left && tr.Right <= lr.Right, "当前页控件超出主窗范围");
        Assert.Equal(1, shell.CountAppWindows());
    }

    [Fact]
    public void 移动主窗后_左侧导航跟随主窗一起移动()
    {
        using var shell = Shell.Launch();
        var l0 = shell.Launcher.BoundingRectangle;
        var n0 = Find(shell.Launcher, "Launcher_Card_Shift").BoundingRectangle;
        shell.MoveLauncherBy(120, 80);
        Thread.Sleep(Settle);
        var l1 = shell.Launcher.BoundingRectangle;
        var n1 = Find(shell.Launcher, "Launcher_Card_Shift").BoundingRectangle;
        Assert.InRange(l1.Left - l0.Left, 115, 125);
        Assert.InRange(n1.Left - n0.Left, 115, 125);
        Assert.InRange(n1.Top - n0.Top, 75, 85);
    }

    [Fact]
    public void 连续移动主窗三段_导航相对位置始终不变()
    {
        using var shell = Shell.Launch();
        double RelX() => Find(shell.Launcher, "Launcher_Card_Shift").BoundingRectangle.Left - shell.Launcher.BoundingRectangle.Left;
        double first = RelX();
        foreach (var (dx, dy) in new[] { (60, 40), (60, 40), (-90, -30) })
        {
            shell.MoveLauncherBy(dx, dy);
            Thread.Sleep(Settle);
            Assert.InRange(RelX(), first - 2, first + 2);
        }
    }

    [Fact]
    public void 界面没有双模式开关也没有跟随开关()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Settings");
        Thread.Sleep(Settle);
        Assert.Null(FindOrNull(shell.Launcher, "Launcher_ModeToggle_Efficiency"));
        Assert.Null(FindOrNull(shell.Launcher, "Launcher_ModeToggle_Classic"));
        Assert.Null(FindOrNull(shell.Launcher, "Settings_FollowToggle"));
    }

    [Fact]
    public void 五个导航来回切三轮_无残留窗口也无隐藏页控件干扰()
    {
        using var shell = Shell.Launch();
        string[] pageKeyIds = { "Bgi_Start", "Schedule_TimeBox", "Miyoushe_LoginButton", "PageTitleText", "Settings_Theme_dark" };
        for (int round = 0; round < 3; round++)
        {
            for (int i = 0; i < NavIds.Length; i++)
            {
                Click(shell.Launcher, NavIds[i]);
                Thread.Sleep(Settle);
                Find(shell.Launcher, pageKeyIds[i]);
                Assert.Equal(1, shell.CountAppWindows());
            }
        }
        // 最后停在设置页时，今晚页的 Schedule_TimeBox 所在隐藏页控件不得混入（首页没有 Schedule_TimeBox 冲突）
        Assert.Null(FindOrNull(shell.Launcher, "Bgi_Start"));
    }

    [Fact]
    public void 左侧导航_当前页那一项有选中标识_其他项没有()
    {
        using var shell = Shell.Launch();
        Assert.Equal("当前页", Find(shell.Launcher, "Launcher_Card_Dragon").Properties.ItemStatus.ValueOrDefault);
        Assert.Equal("", Find(shell.Launcher, "Launcher_Card_Shift").Properties.ItemStatus.ValueOrDefault ?? "");

        Click(shell.Launcher, "Launcher_Card_Shift");
        Thread.Sleep(Settle);
        Assert.Equal("当前页", Find(shell.Launcher, "Launcher_Card_Shift").Properties.ItemStatus.ValueOrDefault);
        Assert.Equal("", Find(shell.Launcher, "Launcher_Card_Dragon").Properties.ItemStatus.ValueOrDefault ?? "");
    }

    [Fact]
    public void 左侧导航每一项都带中文副标题说明()
    {
        using var shell = Shell.Launch();
        foreach (string id in NavIds)
        {
            var el = Find(shell.Launcher, id);
            bool hasDesc = el.FindAllDescendants().Any(d => d.ControlType == FlaUI.Core.Definitions.ControlType.Text && (d.Name ?? "").Length >= 4);
            Assert.True(hasDesc, $"导航 {id} 缺少副标题说明");
        }
    }

    [Fact]
    public void 主窗最大化再还原_导航与当前页控件完好()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Shift");
        Thread.Sleep(Settle);
        Click(shell.Launcher, "Launcher_MaximizeButton");
        Thread.Sleep(Settle);
        Assert.Equal(1, shell.CountAppWindows());
        Find(shell.Launcher, "Schedule_TimeBox");
        Click(shell.Launcher, "Launcher_MaximizeButton");
        Thread.Sleep(Settle);
        Find(shell.Launcher, "Schedule_TimeBox");
        Assert.Equal(1, shell.CountAppWindows());
    }

    [Fact]
    public void 老设置写经典模式_启动也只有一扇主窗且各页可切()
    {
        using var shell = Shell.Launch(LauncherMode.Classic);
        Assert.Equal(1, shell.CountAppWindows());
        foreach (string id in NavIds)
        {
            Click(shell.Launcher, id);
            Thread.Sleep(Settle);
            Assert.Equal(1, shell.CountAppWindows());
        }
    }

    [Fact]
    public void 连续点遍四个功能导航_永不出现第二扇功能窗()
    {
        using var shell = Shell.Launch(LauncherMode.Classic);
        foreach (string id in new[] { "Launcher_Card_Shift", "Launcher_Card_Settings", "Launcher_Card_Miyoushe", "Launcher_Card_Dragon" })
        {
            Click(shell.Launcher, id);
            Thread.Sleep(Settle);
            Assert.Equal(1, shell.CountAppWindows());
        }
        Assert.Equal(0, shell.CountFeatureWindows());
    }

    [Fact]
    public void 主窗缩到最小尺寸后_五个导航依然可见可切页()
    {
        using var shell = Shell.Launch();
        nint h = (nint)shell.Launcher.Properties.NativeWindowHandle.Value;
        var r = shell.Launcher.BoundingRectangle;
        // 缩到逻辑约 860×560 在 125% 缩放下的物理尺寸（或直接设小让框架夹回 MinSize）
        NativeMethods.SetWindowPos(h, nint.Zero, r.Left, r.Top, 800, 500, NativeMethods.SwpNoZOrder);
        Thread.Sleep(Settle);
        foreach (string id in NavIds)
        {
            var el = Find(shell.Launcher, id);
            Assert.True(el.BoundingRectangle.Width > 0, id + " 宽度为 0");
        }
        Click(shell.Launcher, "Launcher_Card_Settings");
        Thread.Sleep(Settle);
        Assert.Equal("设置", Find(shell.Launcher, "PageTitleText").Name);
    }

    [Fact]
    public void 主题选择会落盘_浅色与深色都写入设置文件()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Settings");
        Thread.Sleep(Settle);
        Select(shell.Launcher, "Settings_Theme_light");
        Thread.Sleep(Settle);
        Assert.Equal("light", new ShellSettingsStore(shell.SettingsPath).Load().Theme);

        Select(shell.Launcher, "Settings_Theme_dark");
        Thread.Sleep(Settle);
        Assert.Equal("dark", new ShellSettingsStore(shell.SettingsPath).Load().Theme);
    }

    [Fact]
    public void 点退出_进程结束且不留窗口()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Shift");
        Assert.True(shell.WaitForFeatureWindow(total: 1));

        Click(shell.Launcher, "Launcher_ExitButton");

        Assert.True(WaitUntil(() => shell.Process.HasExited, TimeSpan.FromSeconds(15)), "点了退出，进程还在");
        Assert.Equal(0, shell.Process.ExitCode);
    }
}
