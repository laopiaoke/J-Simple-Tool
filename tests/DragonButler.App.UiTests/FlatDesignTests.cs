using System.IO;
using System.Threading;
using DragonButler.Core;
using DragonButler.Core.Miyoushe;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>2026-12-24 单窗扁平重做新增特性验收（不替换任何旧用例，纯增量）。</summary>
public sealed partial class ShellTests
{
    [Fact]
    public void 扁平首页_启动后无需点卡直接看到开始跑与排班入口()
    {
        using var shell = Shell.Launch();
        // 不点任何导航，默认首页就该直接有「开始跑」主按钮
        var start = Find(shell.Launcher, "Bgi_Start");
        Assert.True(start.IsEnabled, "首页开始跑按钮默认不可点");
        Assert.Contains("一条龙", Find(shell.Launcher, "PageTitleText").Name);
        Assert.Equal("当前页", Find(shell.Launcher, "Launcher_Card_Dragon").Properties.ItemStatus.ValueOrDefault);
    }

    [Fact]
    public void 米游社_自动签到真开关可切换并写入设置()
    {
        string dir = Path.Combine(Path.GetTempPath(), "flat-mys-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string secret = Path.Combine(dir, "miyoushe.secret");
        try
        {
            CredentialVault.Save(secret, new MiyousheCredential
            {
                Cookie = "cookie_token=fake_test_token; stuid=12345",
                Stoken = "v2_fake_stoken",
                Stuid = "12345",
                Mid = "mid123",
                DeviceId = Guid.NewGuid().ToString(),
            });

            using Shell shell = Shell.Launch(LauncherMode.Efficiency, 1, new[] { ("DRAGONBUTLER_MIYOUSHE_SECRET", secret) });
            Click(shell.Launcher, "Launcher_Card_Miyoushe");
            Thread.Sleep(Settle);

            Click(shell.Launcher, "Miyoushe_AutoSignToggle");
            Thread.Sleep(Settle);
            Assert.True(new ShellSettingsStore(shell.SettingsPath).Load().Miyoushe.Enabled, "打开自动签到开关后未写进设置文件");

            Click(shell.Launcher, "Miyoushe_AutoSignToggle");
            Thread.Sleep(Settle);
            Assert.False(new ShellSettingsStore(shell.SettingsPath).Load().Miyoushe.Enabled, "关闭自动签到开关后未写进设置文件");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void 米游社_内嵌扫码不弹模态窗且不锁死切页()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Miyoushe");
        Thread.Sleep(Settle);
        Assert.Equal(1, shell.CountAppWindows());

        // 点扫码登录：即使有网拿到二维码，也只应在主窗内部展开，绝不开新窗口
        Click(shell.Launcher, "Miyoushe_LoginButton");
        Thread.Sleep(2500);
        Assert.Equal(1, shell.CountAppWindows());

        // 开着二维码面板也能直接切去别的页面，不被模态弹窗锁死
        Click(shell.Launcher, "Launcher_Card_Shift");
        Thread.Sleep(Settle);
        Assert.Contains("定时排班", Find(shell.Launcher, "PageTitleText").Name);
        Assert.Equal(1, shell.CountAppWindows());

        // 切回来取消扫码清理会话（面板在树里才点）
        Click(shell.Launcher, "Launcher_Card_Miyoushe");
        Thread.Sleep(Settle);
        if (FindOrNull(shell.Launcher, "Miyoushe_LoginCancel") != null)
        {
            Click(shell.Launcher, "Miyoushe_LoginCancel");
            Thread.Sleep(Settle);
        }
    }

    [Fact]
    public void 配色令牌_深浅弱文字与品牌按钮对比度全部达4点5()
    {
        (string name, string fg, string bg)[] checks =
        {
            ("深色 TextDim on 卡片底", "A8A8A8", "2B2B2B"),
            ("深色 TextDim on 窗口底", "A8A8A8", "202020"),
            ("浅色 TextDim on 窗口底", "5B6472", "F3F6FB"),
            ("浅色 TextDim on 白卡", "5B6472", "FFFFFF"),
            ("浅色 Warn on 白底", "8F4E00", "FFFFFF"),
            ("浅色 Good on 白底", "1F7A43", "FFFFFF"),
            ("深色品牌主色与白字", "FFFFFF", "7C3AED"),
            ("深色品牌悬停与白字", "FFFFFF", "8548F2"),
            ("浅色品牌主色与白字", "FFFFFF", "6D28D9"),
        };
        foreach (var (name, fg, bg) in checks)
        {
            double ratio = Contrast(fg, bg);
            Assert.True(ratio >= 4.5, $"{name} 对比度 {ratio:F2} < 4.5");
        }
    }

    private static double Contrast(string hexFg, string hexBg)
    {
        double L(string h)
        {
            double C(int i) { double v = Convert.ToInt32(h.Substring(i, 2), 16) / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
            return 0.2126 * C(0) + 0.7152 * C(2) + 0.0722 * C(4);
        }
        double l1 = L(hexFg), l2 = L(hexBg);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }
}
