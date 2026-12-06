using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace DragonButler.App.Preview;

/// <summary>
/// 四风格样稿窗口。
///
/// <para>
/// <b>这一轮只做样稿，不做正式界面。</b>窗口里显示的是真数据（读用户的
/// <c>shell.json</c>），但里面所有开关只改内存，不落盘——用户为了比较风格
/// 点来点去，不该把设置改坏。
/// </para>
///
/// <para>
/// <b>为什么四种风格共用一个窗口。</b>放在同一个 exe 里切，用户才能来回比；
/// 四个独立程序要开四个窗口并排看，比较成本高得多。代价是布局只有一套，
/// 风格差异全落在「颜色 + 圆角 + 间距 + 字体」上——这恰好也是把样式抽成
/// <see cref="PreviewPalette"/> 的理由：挑完之后那套数字能直接搬进正式界面。
/// </para>
/// </summary>
internal sealed class PreviewWindow : Window
{
    private readonly PreviewData _data = PreviewData.Load();
    private readonly StackPanel _host = new();
    private readonly StackPanel _switchBar = new();
    private PreviewStyle _style;

    public PreviewWindow(PreviewStyle initial)
    {
        _style = initial;

        Title = "界面风格样稿 · J的简单工具";
        Width = 900;
        Height = 760;
        MinWidth = 760;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        AutomationProperties.SetAutomationId(this, "Preview_Window");

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        Grid.SetRow(_switchBar, 0);
        root.Children.Add(_switchBar);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        AutomationProperties.SetAutomationId(scroll, "Preview_Scroll");
        scroll.Content = _host;
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        Content = root;
        Refresh();
    }

    /// <summary>切一套风格。切换即重画整个内容区，不重建窗口——重建会丢滚动位置。</summary>
    public void Apply(PreviewStyle style)
    {
        _style = style;
        Refresh();
    }

    private void Refresh()
    {
        PreviewPalette p = PreviewPalette.For(_style);

        Background = p.WindowBrush;
        FontFamily = new FontFamily(p.FontFamily);
        Foreground = p.Brush(p.TextPrimary);

        BuildSwitchBar(p);

        _host.Children.Clear();
        _host.Margin = new Thickness(p.LeftRail ? 0 : 18, 14, 18, 18);

        var body = new StackPanel();
        body.Children.Add(Header(p));
        body.Children.Add(PreviewParts.ScheduleCard(p, _data));
        body.Children.Add(PreviewParts.DragonCard(p, _data));
        body.Children.Add(PreviewParts.ShutdownCard(p, _data));
        body.Children.Add(Footer(p));

        if (p.LeftRail)
        {
            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            UIElement rail = PreviewParts.NavRail(p);
            Grid.SetColumn(rail, 0);
            columns.Children.Add(rail);

            var right = new StackPanel { Margin = new Thickness(18, 14, 18, 18) };
            right.Children.Add(body);
            Grid.SetColumn(right, 1);
            columns.Children.Add(right);

            _host.Margin = new Thickness(0);
            _host.Children.Add(columns);
        }
        else
        {
            _host.Children.Add(body);
        }
    }

    private void BuildSwitchBar(PreviewPalette p)
    {
        _switchBar.Children.Clear();
        _switchBar.Orientation = Orientation.Horizontal;
        _switchBar.Margin = new Thickness(18, 12, 18, 0);

        var label = new TextBlock
        {
            Text = "界面风格",
            FontSize = p.HintSize,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            Foreground = p.Brush(p.TextTertiary),
        };
        _switchBar.Children.Add(label);

        foreach (PreviewStyle style in Enum.GetValues<PreviewStyle>())
        {
            PreviewPalette option = PreviewPalette.For(style);
            bool active = style == _style;

            var button = new Button
            {
                Content = option.Title,
                FontSize = p.HintSize,
                Height = 28,
                Padding = new Thickness(11, 0, 11, 0),
                Margin = new Thickness(0, 0, 6, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                BorderThickness = new Thickness(1),
                Background = p.Brush(active ? option.Accent : p.Card),
                Foreground = p.Brush(active ? option.AccentText : p.TextSecondary),
                BorderBrush = p.Brush(active ? option.Accent : p.CardBorder),
            };
            AutomationProperties.SetAutomationId(button, "Preview_Style_" + style);
            AutomationProperties.SetName(button, option.Title);
            button.Click += (_, _) => Apply(style);
            _switchBar.Children.Add(button);
        }

        var hint = new TextBlock
        {
            Text = "切换看看，选一个我照着做",
            FontSize = p.HintSize,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Foreground = p.Brush(p.TextTertiary),
        };
        _switchBar.Children.Add(hint);
    }

    private UIElement Header(PreviewPalette p)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, p.Gap) };

        panel.Children.Add(new TextBlock
        {
            Text = "今晚的安排",
            FontSize = p.TitleSize + 6,
            FontWeight = FontWeights.SemiBold,
            Foreground = p.Brush(p.TextPrimary),
            Margin = new Thickness(0, 0, 0, 4),
        });

        panel.Children.Add(new TextBlock
        {
            // 头条只说「下一次」。没有下一次的时候不能写「还没有排班」——
            // 那跟下面卡片里的「排了 1 个点，现在关着」自相矛盾。
            Text = _data.Next
                ?? (_data.Rows.Count == 0
                    ? "还没有排班。"
                    : "现在没有开着的班次，不会自动跑。"),
            FontSize = p.BodySize,
            Foreground = p.Brush(p.TextSecondary),
        });

        return panel;
    }

    private UIElement Footer(PreviewPalette p)
    {
        return new TextBlock
        {
            Text = $"样稿：{p.Title}（{p.Origin}）。数据来自 {_data.SettingsPath}，"
                 + "这里的开关只在这个窗口里生效，不会改你的设置。",
            FontSize = p.HintSize,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, p.Gap, 2, 0),
            Foreground = p.Brush(p.TextTertiary),
        };
    }
}
