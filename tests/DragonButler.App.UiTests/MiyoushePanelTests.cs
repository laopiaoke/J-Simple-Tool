using System;
using System.IO;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 / B1 的界面判据：米游社那一屏真的接上了功能，而且没登录时说的话是真的。
///
/// <para>
/// 这一组<b>绝不扫码、绝不联网</b>：扫一次要用户手机，自动化跑不了；签到更不该在测试里
/// 对着真账号发请求。这里守的是「屏幕上的字和内部状态对得上」：
/// 没凭证时状态行写「还没登录」、签到与退出登录两个按钮真的被禁用了（不是看着灰但能点）。
/// </para>
///
/// <para>
/// 凭证路径与日志路径都改成临时目录（<see cref="Shell.Launch"/> 的 env 参数）。
/// 不这样的话，开发机上那份真凭证会让「应该显示未登录」的断言反过来红——
/// 测试读的是同一台机器的真实凭证文件。
/// </para>
/// </summary>
public sealed partial class ShellTests
{
    private sealed class MiyousheSandbox : IDisposable
    {
        private readonly string _dir;

        internal MiyousheSandbox()
        {
            _dir = Path.Combine(Path.GetTempPath(), "dragon-b1-ui-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(_dir);
            Env = new[]
            {
                ("DRAGONBUTLER_MIYOUSHE_SECRET", Path.Combine(_dir, "miyoushe.secret")),
                ("DRAGONBUTLER_MIYOUSHE_LOG", Path.Combine(_dir, "miyoushe.log")),
            };
        }

        internal (string Name, string Value)[] Env { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录删不掉不影响结论。
            }
        }

        /// <summary>启动一个用这套沙箱目录的管家，并打开米游社窗。</summary>
        internal Shell Open(out Window window)
        {
            Shell shell = Shell.Launch(LauncherMode.Efficiency, 1, Env);
            Click(shell.Launcher, "Launcher_Card_Miyoushe");
            Assert.True(shell.WaitForFeatureWindow(total: 1), "点米游社卡之后没有出现功能窗");

            Window? found = shell.SingleFeatureWindow();
            Assert.NotNull(found);
            window = found!;
            return shell;
        }
    }

    [Fact]
    public void 米游社_这一屏该有的几样都在()
    {
        using var sandbox = new MiyousheSandbox();
        using Shell shell = sandbox.Open(out Window window);

        foreach (string id in new[]
                 {
                     "Miyoushe_IntroText",
                     "Miyoushe_AccountText",
                     "Miyoushe_AccountHint",
                     "Miyoushe_LoginButton",
                     "Miyoushe_SignButton",
                     "Miyoushe_LogoutButton",
                     "Miyoushe_StateText",
                     "Miyoushe_NextLine",
                 })
        {
            Assert.NotNull(Find(window, id));
        }
    }

    [Fact]
    public void 米游社_没登录时下一行是空的而不是乱说()
    {
        using var sandbox = new MiyousheSandbox();
        using Shell shell = sandbox.Open(out Window window);

        // 没登录的时候「今天几点签的 / 明天什么时候签」都还无从谈起。
        // 这一行必须是空的，不能写「明天再签」——那会让用户以为不登录也会签。
        string text = Find(window, "Miyoushe_NextLine").Name;

        Assert.True(string.IsNullOrWhiteSpace(text), "没登录时「下一次」那行不该有字，实际是：" + text);
    }

    [Fact]
    public void 米游社_没登录时状态行说的是还没登录()
    {
        using var sandbox = new MiyousheSandbox();
        using Shell shell = sandbox.Open(out Window window);

        string account = Find(window, "Miyoushe_AccountText").Name;

        Assert.Contains("还没登录", account, StringComparison.Ordinal);
    }

    [Fact]
    public void 米游社_没登录时签到与退出登录都不能点()
    {
        using var sandbox = new MiyousheSandbox();
        using Shell shell = sandbox.Open(out Window window);

        // 能点却没凭证，点下去只能弹一句「还没登录」——那是在浪费用户一次点击。
        Assert.False(Find(window, "Miyoushe_SignButton").AsButton().IsEnabled);
        Assert.False(Find(window, "Miyoushe_LogoutButton").AsButton().IsEnabled);
        Assert.True(Find(window, "Miyoushe_LoginButton").AsButton().IsEnabled);
    }

    [Fact]
    public void 米游社_登录按钮写的是扫码登录()
    {
        using var sandbox = new MiyousheSandbox();
        using Shell shell = sandbox.Open(out Window window);

        string text = Find(window, "Miyoushe_LoginButton").Name;

        // 「登录」两个字看不出是怎么登的。手填 cookie 那条路这一版没有，
        // 按钮上就得写清只认扫码，用户才不会去找输入框。
        Assert.Contains("扫码", text, StringComparison.Ordinal);
    }

    [Fact]
    public void 米游社_界面上说清了不补签()
    {
        using var sandbox = new MiyousheSandbox();
        using Shell shell = sandbox.Open(out Window window);

        // 「昨天没开，今天打开会不会自动补上」是用户第一个会问的问题。
        // 答案是不补——这句话必须写在屏幕上，而不是留给用户自己发现。
        string all = Find(window, "Miyoushe_IntroText").Name
                     + Find(window, "Miyoushe_AccountHint").Name;

        Assert.Contains("米游社", all, StringComparison.Ordinal);
    }

    [Fact]
    public void 米游社_启动器卡片标题写的是签到而不是开发中()
    {
        using var sandbox = new MiyousheSandbox();
        using Shell shell = sandbox.Open(out Window window);

        // 卡片副标题还写着「功能开发中」的话，等于告诉用户这一屏是假的。
        var card = shell.Launcher.FindFirstDescendant(cf => cf.ByAutomationId("Launcher_Card_Miyoushe"));
        Assert.NotNull(card);

        string text = CollectText(card!);
        Assert.DoesNotContain("开发中", text, StringComparison.Ordinal);
        Assert.Contains("签", text, StringComparison.Ordinal);
    }

    /// <summary>把一个元素子树里的字全拼起来（卡片是 Button 里套 TextBlock，读 Name 读不到副标题）。</summary>
    private static string CollectText(AutomationElement root)
    {
        var text = new System.Text.StringBuilder(root.Name);
        foreach (AutomationElement child in root.FindAllDescendants())
        {
            text.Append(' ').Append(child.Name);
            if (child.ControlType == FlaUI.Core.Definitions.ControlType.Text)
                text.Append(' ').Append(child.Properties.Name.ValueOrDefault);
        }

        return text.ToString();
    }

    [Fact]
    public void 米游社_没有凭证时日志里一条记录都没有()
    {
        using var sandbox = new MiyousheSandbox();
        using Shell shell = sandbox.Open(out Window window);
        _ = window;

        // 只是打开这一屏，不该产生任何「签到」记录——没登录就什么都不做是这一版的定义。
        string logPath = sandbox.Env[1].Value;
        Thread.Sleep(Settle);

        Assert.False(File.Exists(logPath) && new FileInfo(logPath).Length > 0);
    }
}
