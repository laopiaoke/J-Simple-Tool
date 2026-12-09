using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.App.Theme;
using DragonButler.Core.Plugins;

namespace DragonButler.App.Plugins;

/// <summary>
/// 插件那一屏（v2 / 插件化）。
///
/// <para>
/// 这一屏做两件事：<b>列出装了什么</b>、<b>从一个 zip 装新的</b>。
/// 它不做第三件事——不提供「在线获取插件列表」。下载是另一条链路
/// （谁下、从哪下、断了怎么续），和「这个包能不能信」无关，
/// 搅在一起之后装失败了分不清是网断了还是签不对。
/// </para>
///
/// <para>
/// <b>装不上的时候必须说清卡在哪一道闸门。</b>三层校验（完整性 → 真实性 → 隔离）
/// 任一失败都会给一句人话，这一屏原样显示那句，不包装成「安装失败，请重试」——
/// 后者会让用户反复重试一个永远不会过的包。
/// </para>
/// </summary>
internal static class PluginPanel
{
    private static Brush Primary => ThemePalette.TextPrimary;
    private static Brush Secondary => ThemePalette.TextSecondary;
    private static Brush Dim => ThemePalette.TextDim;
    private static Brush Good => ThemePalette.Good;
    private static Brush Warn => ThemePalette.Warn;

    /// <summary>造出整块。</summary>
    public static UIElement Build(out Action refresh)
    {
        // 安装时把凭证通道一起交过去：装的那一刻就要绑定宿主，
        // 事后再给意味着插件得自己存着「我还欠一个 host」。
        var installer = new PluginInstaller(PluginInstaller.DefaultRoot, new HostCredentialBroker());

        var host = new StackPanel();

        host.Children.Add(new TextBlock
        {
            Text = "插件",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = Primary,
            TextWrapping = TextWrapping.Wrap,
        });

        var intro = new TextBlock
        {
            Text = "插件是一个 zip 包，装的时候会过三道校验：包有没有被改过（SHA-256）、"
                 + "是不是我们签的（ed25519 签名）、装进来之后能不能和主程序隔开（独立加载上下文）。"
                 + "任一道不过就不装。",
            FontSize = 12,
            LineHeight = 20,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Secondary,
        };
        AutomationProperties.SetAutomationId(intro, "Plugin_IntroText");
        host.Children.Add(intro);

        // ===== 按钮行 =====
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 12, 0, 0),
        };

        Button install = Small("Plugin_InstallButton", "从文件安装…", "选一个 plugin-<名字>-<版本>.zip。", true);
        row.Children.Add(install);

        Button open = Small("Plugin_OpenFolderButton", "打开插件目录", "看看已经装了什么。", false);
        open.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(open);

        host.Children.Add(row);

        // ===== 结果行 =====
        var state = new TextBlock
        {
            FontSize = 11.5,
            LineHeight = 19,
            Margin = new Thickness(0, 12, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Secondary,
        };
        AutomationProperties.SetAutomationId(state, "Plugin_StateText");
        host.Children.Add(state);

        // ===== 已装列表 =====
        // 列表容器是一个 StackPanel。StackPanel 在 UI 自动化树里没有 peer，
        // 往上挂 AutomationId 查不到——所以「有没有东西」要靠里面的行，
        // 而不是靠这个容器。
        var list = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        host.Children.Add(list);

        // ===== 在线获取 =====
        // 排在已装列表后面：先看「我装了什么」，再看「还能装什么」。
        // 装成功之后由它回调 Repaint，让上面那块立刻长出新行。
        host.Children.Add(PluginMarket.Build(installer, () => Repaint()));

        // ===== 限制说明 =====
        host.Children.Add(new TextBlock
        {
            Text = "插件在这台电脑上跑，和主程序是同一个进程。加载隔离管的是「依赖不打架、"
                 + "升级不带崩」，不是安全沙箱——真正的边界是「只装签过名的包」，"
                 + "所以不要装来路不明的 zip。",
            FontSize = 10.5,
            LineHeight = 17,
            Margin = new Thickness(0, 12, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Dim,
        });

        // ===== 画列表 =====
        void Repaint()
        {
            list.Children.Clear();

            IReadOnlyList<InstalledPlugin> installed;
            try
            {
                installed = installer.ListInstalled();
            }
            catch (IOException ex)
            {
                state.Text = "插件目录读不出来：" + ex.Message;
                state.Foreground = Warn;
                return;
            }
            catch (UnauthorizedAccessException ex)
            {
                state.Text = "没有权限读插件目录：" + ex.Message;
                state.Foreground = Warn;
                return;
            }

            if (installed.Count == 0)
            {
                list.Children.Add(new TextBlock
                {
                    Text = "还没装任何插件。装好的会出现在这里。",
                    FontSize = 12,
                    LineHeight = 19,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Dim,
                });
                AutomationProperties.SetAutomationId(list.Children[0], "Plugin_EmptyLine");
                return;
            }

            foreach (InstalledPlugin plugin in installed)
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

                var stack = new StackPanel();

                string title = string.IsNullOrEmpty(plugin.Version)
                    ? plugin.Name
                    : plugin.Name + "　" + plugin.Version;

                var titleLine = new TextBlock
                {
                    Text = title,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = plugin.Usable ? Good : Primary,
                    TextWrapping = TextWrapping.Wrap,
                };
                // Border 不进自动化树，id 只能挂在能读到的那个 TextBlock 上。
                AutomationProperties.SetAutomationId(titleLine, "Plugin_RowTitle_" + plugin.Name);
                stack.Children.Add(titleLine);

                var detailLine = new TextBlock
                {
                    Text = plugin.Usable ? "装好了。" : "装上了但用不了：" + plugin.Problem,
                    FontSize = 11,
                    LineHeight = 18,
                    Margin = new Thickness(0, 5, 0, 0),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = plugin.Usable ? Secondary : Warn,
                };
                AutomationProperties.SetAutomationId(detailLine, "Plugin_RowDetail_" + plugin.Name);
                stack.Children.Add(detailLine);

                card.Child = stack;
                list.Children.Add(card);
            }
        }

        // ===== 安装 =====
        install.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选一个插件包",
                Filter = "插件包 (*.zip)|*.zip|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false,
            };

            if (dialog.ShowDialog(Window.GetWindow(host)) != true) return;

            PluginInstallResult result;
            try
            {
                result = installer.InstallFrom(dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                state.Text = "装的过程中出错了：" + ex.Message;
                state.Foreground = Warn;
                Repaint();
                return;
            }

            if (result.Installed)
            {
                state.Text = $"装好了：{result.Manifest!.Name} {result.Manifest.Version}。";
                state.Foreground = Secondary;
            }
            else
            {
                // 卡在哪一道就说哪一道，不说「安装失败，请重试」。
                state.Text = $"{DescribeStep(result.Step)}没过：{result.Reason}";
                state.Foreground = Warn;
            }

            Repaint();
        };

        open.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(installer.Root);
                Process.Start(new ProcessStartInfo
                {
                    FileName = installer.Root,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                          or System.ComponentModel.Win32Exception)
            {
                state.Text = "打不开插件目录：" + ex.Message + "　路径：" + installer.Root;
                state.Foreground = Warn;
            }
        };

        Repaint();
        refresh = Repaint;
        return host;
    }

    /// <summary>
    /// 闸门名字翻成人话。这里不改写失败原因，只改标题——
    /// 「完整性没过」比「Integrity 没过」少一次翻译，而原因那半句原样保留。
    /// </summary>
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

    private static Button Small(string automationId, string text, string tip, bool primary)
    {
        var button = new Button
        {
            Style = (Style)Application.Current.FindResource(primary ? "PanelPrimaryButton" : "PanelButton"),
            Content = text,
            Height = 30,
            Padding = new Thickness(14, 0, 14, 0),
            FontSize = 12,
            ToolTip = tip,
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = primary ? ThemePalette.Accent : ThemePalette.Inset,
            Foreground = primary ? ThemePalette.AccentText : ThemePalette.TextPrimary,
            BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, text);
        return button;
    }
}
