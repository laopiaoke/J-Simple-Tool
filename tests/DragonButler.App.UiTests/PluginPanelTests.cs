using System;
using System.IO;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// v2 / 插件化：插件那一屏真的接了安装入口，而且空的时候说的是实话。
///
/// <para>
/// 这一组<b>绝不装任何包</b>：真包装不上（发布私钥不在仓库里，见
/// <see cref="DragonButler.Core.Plugins.PluginGate.BuiltInPublicKeyHex"/>），
/// 而假包会走到验签那一步就停。这里守的是「屏幕上的东西和磁盘上的状态对得上」：
/// 空目录时说「还没装」，有坏插件时把那一条列出来并写明原因。
/// </para>
///
/// <para>
/// 插件目录用环境变量指到临时路径。不这样的话，开发机上装过的那几个插件会让
/// 「应该显示空」的断言反过来红。
/// </para>
/// </summary>
public sealed partial class ShellTests
{
    private sealed class PluginSandbox : IDisposable
    {
        private readonly string _dir;

        internal PluginSandbox()
        {
            _dir = Path.Combine(Path.GetTempPath(), "dragon-plugin-ui-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(_dir);
            Root = Path.Combine(_dir, "plugins");
            Env = new[] { ("DRAGONBUTLER_PLUGIN_ROOT", Root) };
        }

        internal string Root { get; }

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

        /// <summary>启动一个用这套沙箱目录的管家，并打开插件窗。</summary>
        internal Shell Open(out Window window)
        {
            Shell shell = Shell.Launch(LauncherMode.Efficiency, 1, Env);
            Click(shell.Launcher, "Launcher_Card_Plugin");
            Assert.True(shell.WaitForFeatureWindow(total: 1), "点插件卡之后没有出现功能窗");

            Window? found = shell.SingleFeatureWindow();
            Assert.NotNull(found);
            window = found!;
            return shell;
        }
    }

    /// <summary>这一屏该有的几样都在：说明、两个按钮、状态行、列表。</summary>
    [Fact]
    public void 插件_这一屏该有的几样都在()
    {
        using var sandbox = new PluginSandbox();
        using Shell shell = sandbox.Open(out Window window);

        foreach (string id in new[]
                 {
                     "Plugin_IntroText",
                     "Plugin_InstallButton",
                     "Plugin_OpenFolderButton",
                     "Plugin_StateText",
                 })
        {
            Assert.NotNull(Find(window, id));
        }
    }

    /// <summary>
    /// 空目录时必须明说「还没装」。空白列表会让人以为界面挂了，
    /// 或者以为「装了但读不出来」。
    /// </summary>
    [Fact]
    public void 插件_空目录时说还没装()
    {
        using var sandbox = new PluginSandbox();
        using Shell shell = sandbox.Open(out Window window);

        string text = Find(window, "Plugin_EmptyLine").Name;
        _ = shell;

        Assert.Contains("还没装", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// 有一个装不上（目录里只有空壳）的插件时，列表里要出现这一条并写明原因，
    /// 不能静默跳过。「装了但用不了」与「没装」对用户是两件事。
    /// </summary>
    [Fact]
    public void 插件_坏掉的那一条会被列出来并写明原因()
    {
        using var sandbox = new PluginSandbox();
        Directory.CreateDirectory(Path.Combine(sandbox.Root, "miyoushe"));

        using Shell shell = sandbox.Open(out Window window);

        AutomationElement? row = Find(window, "Plugin_RowDetail_miyoushe");
        Assert.NotNull(row);
        _ = shell;

        string text = row!.Name;
        Assert.Contains("用不了", text, StringComparison.Ordinal);
        Assert.Contains("zip", text, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 这一屏不能再说「加载器还没接上」。那句话现在是假的——
    /// 接了没接，用户从按钮能不能点就能看出来，何必再骗一句。
    /// </summary>
    [Fact]
    public void 插件_不再说加载器还没接上()
    {
        using var sandbox = new PluginSandbox();
        using Shell shell = sandbox.Open(out Window window);

        string all = Find(window, "Plugin_IntroText").Name
                     + " " + Find(window, "Plugin_StateText").Name;

        Assert.DoesNotContain("还没接", all, StringComparison.Ordinal);
        Assert.DoesNotContain("不会被运行", all, StringComparison.Ordinal);
        _ = shell;
    }

    /// <summary>安装按钮真的能点（不是看着像按钮但禁用）。</summary>
    [Fact]
    public void 插件_安装按钮能点()
    {
        using var sandbox = new PluginSandbox();
        using Shell shell = sandbox.Open(out Window window);

        Assert.True(Find(window, "Plugin_InstallButton").AsButton().IsEnabled);
        _ = shell;
    }

    /// <summary>启动器上的插件卡副标题说的是「装插件」，不再是「先占个位置」。</summary>
    [Fact]
    public void 插件_启动器卡片不再说让别人写()
    {
        using var sandbox = new PluginSandbox();
        using Shell shell = sandbox.Open(out Window window);
        _ = window;

        var card = shell.Launcher.FindFirstDescendant(cf => cf.ByAutomationId("Launcher_Card_Plugin"));
        Assert.NotNull(card);

        string text = CollectRowText(card!);
        Assert.DoesNotContain("别人写", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// 在线获取那一段在：刷新按钮与状态行都在，且按钮能点。
    /// 这一条不点刷新——点了会真连 api.github.com，离线时白等三十秒。
    /// </summary>
    [Fact]
    public void 插件_在线获取入口在且刷新鲜可点()
    {
        using var sandbox = new PluginSandbox();
        using Shell shell = sandbox.Open(out Window window);

        AutomationElement? refresh = Find(window, "Plugin_RefreshButton");
        Assert.NotNull(refresh);
        Assert.True(refresh!.AsButton().IsEnabled, "「刷新列表」看着是按钮，但不能点");

        Assert.NotNull(Find(window, "Plugin_MarketStateText"));
        _ = shell;
    }

    /// <summary>
    /// 打开这一屏不许自己联网：状态行必须停在「点刷新」，
    /// 不能一打开就变成「正在取…」或直接列出什么。
    /// </summary>
    [Fact]
    public void 插件_打开时不偷偷联网()
    {
        using var sandbox = new PluginSandbox();
        using Shell shell = sandbox.Open(out Window window);

        string text = Find(window, "Plugin_MarketStateText").Name;
        _ = shell;

        Assert.Contains("刷新列表", text, StringComparison.Ordinal);
        Assert.DoesNotContain("正在取", text, StringComparison.Ordinal);
    }

    /// <summary>把一棵子树里的字全拼起来（卡片与行都是容器里套 TextBlock）。</summary>
    private static string CollectRowText(AutomationElement root)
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
}
