using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.Core.M2;

namespace DragonButler.App.M1;

/// <summary>
/// 「上一趟还在跑，这次跳过还是继续」的那个小窗。
///
/// <para>
/// <b>v2 / U0：为什么不直接用 MessageBox。</b>MessageBox 的按钮是系统语言与系统字体，
/// 在这套深色界面里会突然白一块；而且「继续」在 MessageBox 里只能叫「是」，
/// 用户得自己把「是」翻译成「再开一趟」。这里两个按钮直接写动作名。
/// </para>
///
/// <para>
/// <b>为什么会问、为什么不硬拦。</b>硬拦的问题是用户没有选择权：他可能就想再开一趟
/// （上一趟眼看要跑完了）。问一句代价是两个按钮，收益是「不用去猜程序为什么没动」。
/// </para>
///
/// <para>
/// <b>拿不到答案时返回 null。</b>探针、无人值守、窗口没建起来都算。判定在
/// <see cref="BusyAtDue"/>，那里把 null 当「跳过」并如实写留痕——
/// 不能假装问过，也不能默默照跑。
/// </para>
/// </summary>
internal static class BusyAsk
{
    /// <summary>设成 1 就一律不弹框（探针与无人值守用），等价于「没问到人」。</summary>
    internal const string DisableVariable = "DRAGONBUTLER_BUSYASK_OFF";

    internal static bool Disabled
        => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DisableVariable));

    /// <summary>
    /// 问一句。<paramref name="question"/> 已经带上班次名，原样显示。
    /// 返回 true = 继续，false = 跳过，null = 没问到人。
    /// </summary>
    public static bool? Ask(string question)
    {
        if (Disabled) return null;

        Window? owner = Application.Current?.MainWindow;
        if (owner == null) return null;

        var dialog = new Window
        {
            Title = "这一轮到点了",
            Owner = owner,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            SizeToContent = SizeToContent.Height,
            Width = 380,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            Topmost = owner.Topmost,
        };

        var face = new Border
        {
            Background = DragonButler.App.Theme.ThemePalette.Inset,
            BorderBrush = DragonButler.App.Theme.ThemePalette.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(18, 16, 18, 14),
        };

        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = "这一轮到点了",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = DragonButler.App.Theme.ThemePalette.TextPrimary,
            Margin = new Thickness(0, 0, 0, 8),
        });

        var body = new TextBlock
        {
            Text = question,
            FontSize = 12.5,
            LineHeight = 21,
            TextWrapping = TextWrapping.Wrap,
            Foreground = DragonButler.App.Theme.ThemePalette.TextSecondary,
        };
        AutomationProperties.SetAutomationId(body, "BusyAsk_Body");
        stack.Children.Add(body);

        var hint = new TextBlock
        {
            Text = "选了哪样都会记在「定时记录」里。",
            FontSize = 11,
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = DragonButler.App.Theme.ThemePalette.TextSecondary,
        };
        stack.Children.Add(hint);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };

        bool? answer = null;

        Button MakeButton(string text, string id, bool? value, bool primary)
        {
            var button = new Button
            {
                Content = text,
                Height = 30,
                MinWidth = 88,
                Margin = new Thickness(8, 0, 0, 0),
                Padding = new Thickness(12, 0, 12, 0),
                Style = (Style)System.Windows.Application.Current.FindResource(primary ? "PanelPrimaryButton" : "PanelButton"),
                FontSize = 12,
                Cursor = System.Windows.Input.Cursors.Hand,
                // v2 / U1：跟着主题走。这两个画刷是 ThemePalette 里的唯一实例，
                // 切主题时它们的 Color 会变，这里抓着的引用一直有效。
                Background = primary
                    ? DragonButler.App.Theme.ThemePalette.Accent
                    : DragonButler.App.Theme.ThemePalette.Inset,
                Foreground = primary
                    ? DragonButler.App.Theme.ThemePalette.AccentText
                    : DragonButler.App.Theme.ThemePalette.TextPrimary,
                BorderThickness = new Thickness(0),
            };
            AutomationProperties.SetAutomationId(button, id);
            AutomationProperties.SetName(button, text);

            // 连点防护：点过一次就把两个按钮都关掉，不然会连开两趟。
            button.Click += (_, _) =>
            {
                if (answer != null) return;
                answer = value;
                foreach (UIElement child in buttons.Children)
                {
                    if (child is Control control) control.IsEnabled = false;
                }
                dialog.Close();
            };
            return button;
        }

        // 顺序：跳过在左、继续在右。Continue 是默认按钮（回车即继续），
        // 因为「到点了」本来就意味着用户是想要它跑的。
        buttons.Children.Add(MakeButton("这次跳过", "BusyAsk_Skip", false, primary: false));
        buttons.Children.Add(MakeButton("继续开一趟", "BusyAsk_Continue", true, primary: true));

        stack.Children.Add(buttons);
        face.Child = stack;
        dialog.Content = face;

        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape && answer == null)
            {
                answer = false;
                dialog.Close();
            }
        };

        dialog.ShowDialog();
        return answer;
    }
}
