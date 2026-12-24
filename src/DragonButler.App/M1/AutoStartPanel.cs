using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DragonButler.App.Theme;
using DragonButler.Core;

namespace DragonButler.App.M1;

/// <summary>
/// 开机后自动打开管家（紧凑 ToggleSwitch 行，放进设置页「运行」卡，不再重复标题）。
/// painting 防误写闸门保持原逻辑与顺序（测试有源码断言）。
/// </summary>
internal static class AutoStartPanel
{
    public static UIElement Build(ShellSettingsStore store, out Action refresh)
    {
        var host = new StackPanel();

        // 用 UiKit.ToggleRow 保证样式统一，但回调内部由 Apply 控制 painting 闸门。
        UIElement row = UiKit.ToggleRow("AutoStart_Enabled", "开机后自动打开管家",
            "" , store.Load().AutoStartEnabled, out CheckBox toggle);
        host.Children.Add(row);

        TextBlock hint = UiKit.Hint("", 12);
        hint.Margin = new Thickness(0, 2, 0, 0);
        AutomationProperties.SetAutomationId(hint, "AutoStart_Hint");
        host.Children.Add(hint);

        TextBlock limits = UiKit.Text("登录 Windows（输完密码）后打开；不会自己开始跑，也不会自己关机。", 11.5, ThemePalette.TextDim);
        limits.Margin = new Thickness(0, 3, 0, 0);
        AutomationProperties.SetAutomationId(limits, "AutoStart_Limits");
        host.Children.Add(limits);

        Action repaint = () => { };
        bool painting = false;

        void Apply()
        {
            if (painting) return;
            bool wanted = toggle.IsChecked == true;
            ShellSettings settings = store.Load();
            settings.AutoStartEnabled = wanted;

            string? problem = AutoStart.Apply(wanted, ExecutablePath());

            if (problem is not null)
            {
                settings.AutoStartEnabled = !wanted;
                store.Save(settings);
                painting = true;
                try { toggle.IsChecked = !wanted; } finally { painting = false; }
                hint.Text = "没能改成功：" + problem;
                hint.Foreground = ThemePalette.Bad;
                repaint();
                return;
            }

            store.Save(settings);
            hint.Text = wanted
                ? "记住了：以后登录 Windows 就会自己打开管家。"
                : "记住了：以后不会自己打开，想用的时候双击它。";
            hint.Foreground = ThemePalette.TextDim;
            repaint();
        }

        toggle.Checked += (_, _) => Apply();
        toggle.Unchecked += (_, _) => Apply();

        repaint = refresh = () =>
        {
            ShellSettings settings = store.Load();
            painting = true;
            try { toggle.IsChecked = settings.AutoStartEnabled; }
            finally { painting = false; }

            if (!AutoStart.Suppressed
                && settings.AutoStartEnabled
                && !AutoStart.IsRegisteredFor(ExecutablePath()))
            {
                hint.Text = "设置里开着，但系统里那一项没登记上。把它关掉再打开一次就补上了。";
                hint.Foreground = ThemePalette.Bad;
            }
        };

        hint.Text = store.Load().AutoStartEnabled ? "当前已开启" : "当前未开启";
        refresh();
        return host;
    }

    private static string ExecutablePath() => Environment.ProcessPath ?? "";
}
