using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.App.Theme;
using DragonButler.Core.Plugins;

namespace DragonButler.App.Plugins;

/// <summary>
/// 插件那一屏的「在线获取」这一段：列出发布里三件齐全的包，点一下下下来装上。
///
/// <para>
/// <b>下载和信任是两件事，这里只干前一件。</b>下完的包原样交给
/// <see cref="PluginInstaller.InstallFrom"/>，三道闸门一道不少；
/// 这一段不偷偷放宽任何一条，也绝不因为「是官方地址下的」就跳过验签——
/// 地址白名单管的是「别去奇怪的地方取」，签名管的是「取回来的确实是我们发的」，
/// 两者不能互相顶替。
/// </para>
///
/// <para>
/// <b>失败要说清是哪一步。</b>取列表失败、下载失败、哪道闸门没过，是三句不同的话。
/// 合并成「安装失败」之后，用户只能反复点，而其中只有第三种是重试有意义的。
/// </para>
/// </summary>
internal static class PluginMarket
{
    private static Brush Primary => ThemePalette.TextPrimary;
    private static Brush Secondary => ThemePalette.TextSecondary;
    private static Brush Dim => ThemePalette.TextDim;
    private static Brush Good => ThemePalette.Good;
    private static Brush Warn => ThemePalette.Warn;

    /// <summary>下载落在插件根目录下的这个子目录里，装完就删。</summary>
    private const string DownloadFolder = ".downloads";

    /// <summary>
    /// 造出「在线获取」那一段。<paramref name="onInstalled"/> 在装成功后调用，
    /// 让外面那块列表跟着刷新——两处各自维护一份「装了什么」迟早对不上。
    /// </summary>
    public static UIElement Build(PluginInstaller installer, Action onInstalled)
    {
        var host = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };

        host.Children.Add(new TextBlock
        {
            Text = "在线获取",
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Primary,
            TextWrapping = TextWrapping.Wrap,
        });

        host.Children.Add(new TextBlock
        {
            Text = "列的是发布里三件齐全的包（zip、哈希、签名）。下回来照样过三道校验，"
                 + "所以「从哪下的」和「能不能装」是分开的两件事。",
            FontSize = 11.5,
            LineHeight = 19,
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Secondary,
        });

        var refreshButton = Small("Plugin_RefreshButton", "刷新列表", "重新取一次在线列表。");
        refreshButton.Margin = new Thickness(0, 10, 0, 0);
        host.Children.Add(refreshButton);

        var state = new TextBlock
        {
            FontSize = 11.5,
            LineHeight = 19,
            Margin = new Thickness(0, 10, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Secondary,
        };
        AutomationProperties.SetAutomationId(state, "Plugin_MarketStateText");
        host.Children.Add(state);

        var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        host.Children.Add(list);

        // 一次只允许一个下载在跑：两个下载同时写同一个目录，删目录那步会互相踩。
        bool busy = false;

        void Say(string text, Brush brush)
        {
            state.Text = text;
            state.Foreground = brush;
        }

        async Task LoadAsync()
        {
            if (busy) return;
            busy = true;
            refreshButton.IsEnabled = false;
            Say("正在取在线列表…", Secondary);

            try
            {
                HttpFetcher fetch = PluginCatalog.CreateHttpFetcher();
                (IReadOnlyList<PluginOffer> offers, string? problem) =
                    await PluginCatalog.FetchAsync(fetch, CancellationToken.None);

                Paint(offers);

                if (problem != null) Say(problem, Warn);
                else if (offers.Count == 0) Say("发布里现在没有可装的插件。", Dim);
                else Say($"有 {offers.Count} 个可以装。", Secondary);
            }
            finally
            {
                busy = false;
                refreshButton.IsEnabled = true;
            }
        }

        void Paint(IReadOnlyList<PluginOffer> offers)
        {
            list.Children.Clear();

            foreach (PluginOffer offer in offers)
            {
                var card = new Border
                {
                    Margin = new Thickness(0, 0, 0, 8),
                    Padding = new Thickness(14, 11, 14, 11),
                    CornerRadius = new CornerRadius(8),
                    Background = ThemePalette.AltCard,
                    BorderBrush = ThemePalette.CardBorder,
                    BorderThickness = new Thickness(1),
                };

                var grid = new DockPanel();

                var install = Small("Plugin_OfferInstall_" + offer.Name, "下载并安装", "下回来之后过三道校验，不过就不装。");
                install.VerticalAlignment = VerticalAlignment.Center;
                install.Margin = new Thickness(10, 0, 0, 0);
                install.Click += async (_, _) => await InstallAsync(offer, install);
                DockPanel.SetDock(install, Dock.Right);
                grid.Children.Add(install);

                var line = new TextBlock
                {
                    Text = offer.Display,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Primary,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                AutomationProperties.SetAutomationId(line, "Plugin_OfferTitle_" + offer.Name);
                grid.Children.Add(line);

                card.Child = grid;
                list.Children.Add(card);
            }
        }

        async Task InstallAsync(PluginOffer offer, Button button)
        {
            if (busy) return;
            busy = true;
            button.IsEnabled = false;
            Say($"正在下载 {offer.Name} {offer.Version}…", Secondary);

            string staging = Path.Combine(installer.Root, DownloadFolder, offer.Name + "-" + offer.Version);

            try
            {
                HttpFetcher fetch = PluginCatalog.CreateHttpFetcher();
                (string? zip, string? downloadProblem) =
                    await PluginCatalog.DownloadAsync(offer, staging, fetch, CancellationToken.None);

                if (zip == null)
                {
                    Say("下载没完成：" + downloadProblem, Warn);
                    return;
                }

                Say($"下好了，正在校验并安装 {offer.Name} {offer.Version}…", Secondary);

                PluginInstallResult result = installer.InstallFrom(zip);

                if (result.Installed)
                {
                    Say($"装好了：{result.Manifest!.Name} {result.Manifest.Version}。", Good);
                    onInstalled();
                }
                else
                {
                    // 哪一道没过就说哪一道。这句话和「下载失败」是两回事，别合并成一类。
                    Say($"{DescribeStep(result.Step)}没过：{result.Reason}", Warn);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Say("装的时候出错了：" + ex.Message, Warn);
            }
            finally
            {
                DeleteQuietly(staging);

                // 暂存目录本身也收掉：它在插件根下，留着会让「打开插件目录」多出一个空文件夹。
                DeleteQuietly(Path.Combine(installer.Root, DownloadFolder));
                busy = false;
                button.IsEnabled = true;
            }
        }

        refreshButton.Click += async (_, _) => await LoadAsync();

        // 不自动去取。打开一屏就偷偷联网属于「用户看不见的行为」，
        // 而且离线时白等 30 秒。这里只写一句「点一下就有了」，由人决定什么时候发请求。
        Say("点「刷新列表」看看线上有什么。", Dim);

        return host;
    }

    private static void DeleteQuietly(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>闸门名字翻成人话。原因那半句原样保留，只改标题。</summary>
    private static string DescribeStep(GateStep step) => step switch
    {
        GateStep.Naming => "文件名核对",
        GateStep.Manifest => "包里那张清单",
        GateStep.Integrity => "完整性校验",
        GateStep.Authenticity => "签名校验",
        GateStep.Contract => "契约版本核对",
        GateStep.Isolation => "隔离加载",
        _ => "校验",
    };

    private static Button Small(string automationId, string text, string tip)
    {
        var button = new Button
        {
            Style = (Style)Application.Current.FindResource("PanelButton"),
            Content = text,
            Height = 28,
            Padding = new Thickness(12, 0, 12, 0),
            FontSize = 11.5,
            ToolTip = tip,
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = ThemePalette.Inset,
            Foreground = ThemePalette.TextPrimary,
            BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, text);
        return button;
    }
}
