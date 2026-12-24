using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace DragonButler.App.Theme;

/// <summary>
/// 统一 UI 组件工厂：所有页面只从这里拿卡片、开关行、按钮、输入框，
/// 不再各写一套字号、边距、圆角和颜色。开关一律用 ToggleSwitch 滑块样式（底层 CheckBox 保 TogglePattern）。
/// </summary>
internal static class UiKit
{
    internal static Brush Primary => ThemePalette.TextPrimary;
    internal static Brush Secondary => ThemePalette.TextSecondary;
    internal static Brush Dim => ThemePalette.TextDim;

    internal static TextBlock Text(string text, double size = 12.5, Brush? brush = null, bool bold = false)
        => new()
        {
            Text = text,
            FontSize = size,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = brush ?? Primary,
            TextWrapping = TextWrapping.Wrap,
        };

    internal static TextBlock Hint(string text, double size = 12)
        => Text(text, size, Secondary);

    /// <summary>圆角卡片容器（CardBg + 1px 边 + 16 内边距）。</summary>
    internal static Border Card(out StackPanel content, string? title = null, string? hint = null, string? techTip = null)
    {
        var panel = new StackPanel();
        var border = new Border
        {
            Background = ThemePalette.CardBg,
            BorderBrush = ThemePalette.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(0, 0, 0, 12),
            Child = panel,
        };
        if (title != null) panel.Children.Add(SectionTitle(title, hint, techTip));
        content = panel;
        return border;
    }

    /// <summary>区块标题 + 可选一句短说明 + 可选 (?) 技术细节悬停提示。</summary>
    internal static UIElement SectionTitle(string title, string? hint = null, string? techTip = null)
    {
        var wrap = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Text(title, 14, Primary, bold: true));
        if (!string.IsNullOrEmpty(techTip)) row.Children.Add(InfoBadge(techTip));
        wrap.Children.Add(row);
        if (!string.IsNullOrEmpty(hint))
        {
            var h = Hint(hint, 12);
            h.Margin = new Thickness(0, 3, 0, 0);
            wrap.Children.Add(h);
        }
        return wrap;
    }

    /// <summary>悬停 (? ) 小标记：把技术原理、排障细节收进去，不占界面版面。</summary>
    internal static UIElement InfoBadge(string techDetail)
    {
        var badge = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = ThemePalette.Inset,
            BorderBrush = ThemePalette.InputBorder,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = techDetail,
            Cursor = System.Windows.Input.Cursors.Help,
            Child = new TextBlock
            {
                Text = "?",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Secondary,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        AutomationProperties.SetAutomationId(badge, "Ui_TechInfoBadge");
        return badge;
    }

    /// <summary>
    /// 标准「左文右开关」行：左边标题（13px SemiBold）+ 一句话说明（12px），右边胶囊滑块。
    /// CheckBox 本身 Content 为空、AutomationName 设为标题，保证读屏名与看见的字一致。
    /// </summary>
    internal static UIElement ToggleRow(
        string automationId,
        string title,
        string hint,
        bool initial,
        Action<bool>? onChanged = null,
        string? techTip = null)
        => ToggleRow(automationId, title, hint, initial, out _, onChanged, techTip);

    internal static UIElement ToggleRow(
        string automationId,
        string title,
        string hint,
        bool initial,
        out CheckBox toggle,
        Action<bool>? onChanged = null,
        string? techTip = null)
    {
        var row = new Grid { Margin = new Thickness(0, 6, 0, 6), MinHeight = 44 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(Text(title, 13.5, Primary, bold: true));
        if (!string.IsNullOrEmpty(techTip)) titleRow.Children.Add(InfoBadge(techTip));
        left.Children.Add(titleRow);
        if (!string.IsNullOrWhiteSpace(hint))
        {
            var h = Hint(hint, 12);
            h.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(h);
        }
        Grid.SetColumn(left, 0);
        row.Children.Add(left);

        toggle = new CheckBox
        {
            Style = (Style)Application.Current.FindResource("ToggleSwitch"),
            IsChecked = initial,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        AutomationProperties.SetAutomationId(toggle, automationId);
        AutomationProperties.SetName(toggle, title);
        Grid.SetColumn(toggle, 1);
        row.Children.Add(toggle);

        if (onChanged != null)
        {
            toggle.Checked += (_, _) => onChanged(true);
            toggle.Unchecked += (_, _) => onChanged(false);
        }
        return row;
    }

    internal static Button Button(string automationId, string text, bool primary = false, double height = 34)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.FindResource(primary ? "PanelPrimaryButton" : "PanelButton"),
            Content = text,
            Height = height,
            Padding = new Thickness(16, 0, 16, 0),
            FontSize = primary ? 13 : 12.5,
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        AutomationProperties.SetAutomationId(b, automationId);
        AutomationProperties.SetName(b, text);
        return b;
    }

    internal static TextBox Input(string automationId, string name, string text, double width = 72)
    {
        var box = new TextBox
        {
            Style = (Style)Application.Current.FindResource("InputBox"),
            Text = text,
            Width = width,
            Height = 32,
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(box, automationId);
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>横向左标签右内容的一行（输入框、下拉按钮组用）。</summary>
    internal static Grid FormRow(string label, UIElement control, string? suffix = null)
    {
        var row = new Grid { Margin = new Thickness(0, 6, 0, 6), MinHeight = 40 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var l = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        l.Children.Add(Text(label, 13, Primary));
        Grid.SetColumn(l, 0);
        row.Children.Add(l);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        ((FrameworkElement)control).VerticalAlignment = VerticalAlignment.Center;
        right.Children.Add(control);
        if (!string.IsNullOrEmpty(suffix))
        {
            var s = Text(suffix, 12, Secondary);
            s.Margin = new Thickness(8, 0, 0, 0);
            right.Children.Add(s);
        }
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        return row;
    }

    internal static void SetNameSafe(DependencyObject el, string name)
        => AutomationProperties.SetName(el, name);

    internal static void SetId(UIElement el, string id, string? name = null)
    {
        AutomationProperties.SetAutomationId(el, id);
        if (name != null) AutomationProperties.SetName(el, name);
    }
}
