using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DragonButler.Core.M2;

namespace DragonButler.App.Preview;

/// <summary>
/// 三张卡的渲染。四种风格共用这一段，只换 <see cref="PreviewPalette"/>。
///
/// <para>
/// 卡片内容全是真数据：排班表行来自 <see cref="SchedulePlan.Rows"/>，
/// 关机的反悔秒数来自 <c>ShellSettings.ShutdownSeconds</c>，
/// 静音与关屏两个开关读的是设置里真实的值。
/// </para>
///
/// <para>
/// <b>开关只改内存。</b>样稿不落盘——用户为了比较风格点开关，不该把设置改掉。
/// 这也是为什么这里用 <c>IsChecked</c> 初值 + 本地事件，而不碰 <c>ShellSettingsStore.Save</c>。
/// </para>
/// </summary>
internal static class PreviewParts
{
    private static Border Card(PreviewPalette p, string automationId)
    {
        var border = new Border
        {
            Background = p.Brush(p.Card),
            BorderBrush = p.Brush(p.GlowBorder ? p.Accent : p.CardBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(p.CardRadius),
            Padding = new Thickness(p.CardPadding),
            Margin = new Thickness(0, 0, 0, p.Gap),
        };

        if (p.CardShadow)
        {
            border.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.09,
                Color = Colors.Black,
            };
        }
        else if (p.GlowBorder)
        {
            // 深色那套用「外发光」代替阴影：深底上阴影看不出来，微光才像屏幕在亮。
            border.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 16,
                ShadowDepth = 0,
                Opacity = 0.28,
                Color = p.Accent,
            };
        }

        AutomationProperties.SetAutomationId(border, automationId);
        return border;
    }

    private static TextBlock Label(PreviewPalette p, string text, double size, Color color, bool semi = false)    {
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = p.Brush(color),
            FontWeight = semi ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private static TextBlock Time(PreviewPalette p, string text)
    {
        return new TextBlock
        {
            Text = text,
            FontFamily = p.NumberFont,
            FontSize = p.BodySize + 0.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = p.Brush(p.TextPrimary),
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = p.MonoNumbers ? 52 : 44,
        };
    }

    /// <summary>左侧导航（只有 A 风格用）。条目是真的导航语义，不是装饰。</summary>
    public static UIElement NavRail(PreviewPalette p)
    {
        var rail = new Border
        {
            Background = p.Brush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
            BorderBrush = p.Brush(p.Divider),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(10, 16, 10, 16),
        };
        AutomationProperties.SetAutomationId(rail, "Preview_NavRail");

        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = "J的简单工具",
            FontSize = p.HintSize + 1,
            FontWeight = FontWeights.SemiBold,
            Foreground = p.Brush(p.TextSecondary),
            Margin = new Thickness(8, 0, 0, 14),
        });

        (string Text, bool Active)[] items =
        {
            ("今晚", true),
            ("规则", false),
            ("记录", false),
            ("设置", false),
        };

        foreach ((string text, bool active) in items)
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 2),
                Background = p.Brush(active ? p.Inset : Colors.Transparent),
            };
            AutomationProperties.SetAutomationId(row, "Preview_Nav_" + text);
            row.Child = Label(p, text, p.BodySize, active ? p.TextPrimary : p.TextSecondary, semi: active);
            stack.Children.Add(row);
        }

        rail.Child = stack;
        return rail;
    }

    /// <summary>排班表卡：摘要 + 每一行 + 「加一条」。</summary>
    public static UIElement ScheduleCard(PreviewPalette p, PreviewData data)
    {
        Border card = Card(p, "Preview_Card_Schedule");
        var stack = new StackPanel();

        var title = Label(p, "排班表", p.TitleSize, p.TextPrimary, semi: true);
        // Border 与 Grid 是纯布局元素，不进 UIA 树，外部拿不到它们的位置。
        // 想把这张卡单独截出来，锚点只能挂在会出现的东西上：TextBlock 会。
        AutomationProperties.SetAutomationId(title, "Preview_Schedule_Title");
        stack.Children.Add(title);
        stack.Children.Add(new TextBlock
        {
            Text = data.Summary,
            FontSize = p.HintSize,
            Margin = new Thickness(0, 4, 0, p.RowGap),
            TextWrapping = TextWrapping.Wrap,
            Foreground = p.Brush(p.TextSecondary),
        });

        foreach (ScheduleRow row in data.Rows)
        {
            stack.Children.Add(ScheduleRowView(p, row));
        }

        var add = new Border
        {
            Margin = new Thickness(0, p.RowGap - 2, 0, 0),
            Padding = new Thickness(0, 7, 0, 7),
            CornerRadius = new CornerRadius(p.CardRadius - 2),
            Background = p.Brush(p.Inset),
        };
        AutomationProperties.SetAutomationId(add, "Preview_Schedule_Add");
        TextBlock addText = Label(p, "＋ 加一条班次", p.BodySize, p.Accent, semi: true);
        AutomationProperties.SetAutomationId(addText, "Preview_Schedule_AddText");
        add.Child = addText;
        stack.Children.Add(add);

        card.Child = stack;
        return card;
    }

    private static UIElement ScheduleRowView(PreviewPalette p, ScheduleRow row)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        UIElement time = Time(p, row.Time);
        // Grid 与 StackPanel 是纯布局元素，不进 UIA 树——把它们当锚点，外部永远找不到。
        // 所以整行只给两个「看得见的东西」各挂一个 id：时间与说明。
        AutomationProperties.SetAutomationId((TextBlock) time, "Preview_ShiftTime_" + row.RuleId);
        Grid.SetColumn(time, 0);
        grid.Children.Add(time);

        var middle = new StackPanel { Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        TextBlock action = Label(p, row.ActionText, p.BodySize, row.Enabled ? p.TextPrimary : p.TextTertiary);
        AutomationProperties.SetAutomationId(action, "Preview_ShiftName_" + row.RuleId);
        middle.Children.Add(action);

        if (!row.Enabled)
        {
            TextBlock off = Label(p, "现在关着", p.HintSize - 0.5, p.TextTertiary);
            AutomationProperties.SetAutomationId(off, "Preview_ShiftOff_" + row.RuleId);
            middle.Children.Add(off);
        }

        Grid.SetColumn(middle, 1);
        grid.Children.Add(middle);

        UIElement toggle = Toggle(p, row.Enabled, "Preview_Shift_" + row.RuleId);
        Grid.SetColumn(toggle, 2);
        grid.Children.Add(toggle);

        return grid;
    }

    /// <summary>
    /// 开关。用 CheckBox 而不是自绘——UIA 树里它带 TogglePattern，探针与键盘都能用。
    /// 样式上把方框换成一个胶囊，跟着 <see cref="PreviewPalette.Accent"/> 走。
    /// </summary>
    private static UIElement Toggle(PreviewPalette p, bool on, string automationId)
    {
        var check = new CheckBox
        {
            IsChecked = on,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        AutomationProperties.SetAutomationId(check, automationId);

        var track = new Border
        {
            Width = 34,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = p.Brush(on ? p.Accent : p.Divider),
            BorderThickness = new Thickness(0),
        };

        var knob = new Ellipse
        {
            Width = 12,
            Height = 12,
            Fill = p.Brush(on ? p.AccentText : p.TextTertiary),
            HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(3, 0, 3, 0),
        };

        track.Child = knob;
        check.Content = track;

        // 不换模板的话，CheckBox 会先画它自己那个方框和勾，再把胶囊当作内容排在右边——
        // 截图里就是「一个白方块 + 一个胶囊」。这里把整个视觉换成「只显示 Content」，
        // 但保留 CheckBox 这个控件本身，TogglePattern 还在，键盘和 UIA 都照常能用。
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(
            ContentPresenter.ContentProperty,
            new TemplateBindingExtension(CheckBox.ContentProperty));
        check.Template = new ControlTemplate(typeof(CheckBox)) { VisualTree = presenter };

        // 点的时候只换颜色，不落盘。样稿的开关就是「看得见反馈」，
        // 真实保存走正式界面那一套。
        check.Checked += (_, _) =>
        {
            track.Background = p.Brush(p.Accent);
            knob.Fill = p.Brush(p.AccentText);
            knob.HorizontalAlignment = HorizontalAlignment.Right;
        };
        check.Unchecked += (_, _) =>
        {
            track.Background = p.Brush(p.Divider);
            knob.Fill = p.Brush(p.TextTertiary);
            knob.HorizontalAlignment = HorizontalAlignment.Left;
        };

        return check;
    }

    /// <summary>一条龙卡：内置那条定时 + 一带而过的状态。</summary>
    public static UIElement DragonCard(PreviewPalette p, PreviewData data)
    {
        Border card = Card(p, "Preview_Card_Dragon");
        var stack = new StackPanel();

        stack.Children.Add(Label(p, "一条龙", p.TitleSize, p.TextPrimary, semi: true));

        var line = new Grid { Margin = new Thickness(0, p.RowGap, 0, 0) };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel();
        left.Children.Add(Time(p, data.ScheduleTime));
        Grid.SetColumn(left, 0);
        line.Children.Add(left);

        UIElement toggle = Toggle(p, data.ScheduleEnabled, "Preview_Dragon_Enabled");
        Grid.SetColumn(toggle, 1);
        line.Children.Add(toggle);

        stack.Children.Add(line);

        var hint = Label(
            p,
            data.ScheduleEnabled
                ? "到点自己开一趟，跑完按下面的设置收尾。"
                : "现在没开。打开之后到几点会自己开一趟。",
            p.HintSize,
            p.TextTertiary);
        hint.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(hint);

        card.Child = stack;
        return card;
    }

    /// <summary>关机卡：开关 + 反悔秒数 + 静音/关屏两个附加项。</summary>
    public static UIElement ShutdownCard(PreviewPalette p, PreviewData data)
    {
        Border card = Card(p, "Preview_Card_Shutdown");
        var stack = new StackPanel();

        stack.Children.Add(Label(p, "跑完收尾", p.TitleSize, p.TextPrimary, semi: true));

        stack.Children.Add(SettingToggleLine(p, "跑完关机", data.ShutdownEnabled, "Preview_Shutdown_Enabled"));
        stack.Children.Add(SettingTextLine(p, "反悔时间", $"{data.ShutdownSeconds} 秒", "Preview_Shutdown_Seconds"));
        stack.Children.Add(SettingToggleLine(p, "跑的时候静音", data.MuteEnabled, "Preview_Mute_Enabled"));
        stack.Children.Add(SettingToggleLine(p, "跑的时候关屏", data.ScreenOffEnabled, "Preview_Screen_Enabled"));

        card.Child = stack;
        return card;
    }

    /// <summary>一行「说明 + 开关」。开关只在这个窗口里改颜色，不落盘。</summary>
    private static UIElement SettingToggleLine(PreviewPalette p, string text, bool on, string automationId)
    {
        return SettingLine(p, text, Toggle(p, on, automationId), automationId + "_Row");
    }

    /// <summary>一行「说明 + 一个只读的值」，给「反悔时间 60 秒」这种看的项用。</summary>
    private static UIElement SettingTextLine(PreviewPalette p, string text, string value, string automationId)
    {
        return SettingLine(p, text, Label(p, value, p.BodySize, p.TextPrimary), automationId + "_Row");
    }

    private static UIElement SettingLine(PreviewPalette p, string text, UIElement right, string automationId)
    {
        var grid = new Grid { Margin = new Thickness(0, p.RowGap / 2, 0, p.RowGap / 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        UIElement label = Label(p, text, p.BodySize, p.TextSecondary);
        Grid.SetColumn(label, 0);
        grid.Children.Add(label);

        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        AutomationProperties.SetAutomationId(grid, automationId);
        return grid;
    }
}
