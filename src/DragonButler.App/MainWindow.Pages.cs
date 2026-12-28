using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DragonButler.App.M1;
using DragonButler.App.Theme;
using DragonButler.Core;

namespace DragonButler.App;

/// <summary>
/// 「设置」页（单窗内一级导航直达）：外观主题、运行与自启、卡住判据、关于与版本。
/// 关于状态实时读取真实运行信息，不写死过期文案；版本号放显眼位置。
/// </summary>
public partial class MainWindow
{
    private Action? _settingsCommit;

    private UIElement BuildSettingsPage()
    {
        var host = new StackPanel();

        // ── 卡 1：外观主题 ──
        var themeCard = UiKit.Card(out StackPanel themeBody, "外观主题", "点一下立即换色，不用重启");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        var chips = new List<RadioButton>();
        ThemeKind current = ThemeService.Choice;
        foreach (ThemeKind kind in ThemeResolver.Choices)
        {
            var chip = new RadioButton
            {
                Content = ThemeResolver.NameOf(kind),
                GroupName = "ThemeChoice",
                Style = (Style)FindResource("ModeChip"),
                MinWidth = 84,
                Margin = new Thickness(0, 0, 8, 0),
                IsChecked = kind == current,
                Tag = kind,
            };
            UiKit.SetId(chip, "Settings_Theme_" + ThemeResolver.ToSetting(kind), ThemeResolver.NameOf(kind));
            chips.Add(chip);
            row.Children.Add(chip);
        }
        themeBody.Children.Add(row);

        var themeHint = UiKit.Text("现在是：" + ThemeService.Describe() + "。改了立刻生效，不用重启。", 12, ThemePalette.TextDim);
        themeHint.Margin = new Thickness(0, 8, 0, 0);
        UiKit.SetId(themeHint, "Settings_ThemeHint");
        themeBody.Children.Add(themeHint);

        void Pick(ThemeKind kind)
        {
            ThemeService.SetChoice(kind, _store.Load());
            foreach (RadioButton chip in chips) chip.IsChecked = (ThemeKind)chip.Tag! == ThemeService.Choice;
            themeHint.Text = "现在是：" + ThemeService.Describe() + "。改了立刻生效，不用重启。";
        }
        foreach (RadioButton chip in chips)
        {
            ThemeKind kind = (ThemeKind)chip.Tag!;
            chip.Checked += (_, _) => Pick(kind);
        }
        host.Children.Add(themeCard);

        // ── 卡 2：运行与本机 ──
        var runCard = UiKit.Card(out StackPanel runBody, "运行与本机");
        runBody.Children.Add(AutoStartPanel.Build(_store, out Action refreshAutoStart));
        runBody.Children.Add(BuildMinimizeToTrayOption(out Action syncMinimizeTray));
        _autoStartUiRefresh = refreshAutoStart;
        runBody.Children.Add(new Border { Style = (Style)FindResource("SectionDivider") });

        var stuckTitleRow = new StackPanel { Orientation = Orientation.Horizontal };
        stuckTitleRow.Children.Add(UiKit.Text("多久没动静算卡住", 13.5, ThemePalette.TextPrimary, bold: true));
        stuckTitleRow.Children.Add(UiKit.InfoBadge("管家盯着 BetterGI 和一条龙日志有没有新内容：长时间没新行才认为卡住并留痕。不看 CPU——BetterGI 等游戏进场时 CPU 占用能到一两百甚至更高，按 CPU 判会把正常跑当成卡死。"));
        runBody.Children.Add(stuckTitleRow);

        var threshold = UiKit.Input("Settings_NoProgressMinutes", "多久没动静算卡住（分钟）",
            ShellSettings.ClampNoProgressMinutes(_store.Load().NoProgressMinutes).ToString(), 64);
                var thRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        thRow.Children.Add(threshold);
        var unitTxt = UiKit.Text("分钟（1–60，默认 10）", 12, ThemePalette.TextSecondary); unitTxt.VerticalAlignment = VerticalAlignment.Center; unitTxt.Margin = new Thickness(10, 0, 0, 0); thRow.Children.Add(unitTxt);
        runBody.Children.Add(thRow);

        var hint = UiKit.Text("改完按回车或点到别处就记住了。", 12, ThemePalette.TextDim);
        UiKit.SetId(hint, "Settings_NoProgressHint");
        runBody.Children.Add(hint);

        void CommitThreshold()
        {
            string raw = threshold.Text.Trim();
            ShellSettings s = _store.Load();
            if (!int.TryParse(raw, out int minutes))
            {
                hint.Text = "得填一个整数分钟数，已经按原来那个值留着。";
                threshold.Text = ShellSettings.ClampNoProgressMinutes(s.NoProgressMinutes).ToString();
                return;
            }
            int clamped = ShellSettings.ClampNoProgressMinutes(minutes);
            s.NoProgressMinutes = clamped;
            _store.Save(s);
            threshold.Text = clamped.ToString();
            hint.Text = clamped == minutes
                ? $"记住了：{clamped} 分钟没动静就提醒你（下一趟生效）。"
                : $"填的 {minutes} 超出范围，已按 {clamped} 分钟记下。";
        }

        threshold.LostFocus += (_, _) => CommitThreshold();
        threshold.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitThreshold(); };
        _settingsCommit = CommitThreshold;
        host.Children.Add(runCard);

        // ── 卡 3：关于（实时状态，不写死） ──
        var aboutCard = UiKit.Card(out StackPanel aboutBody, "关于与版本");
        aboutBody.Children.Add(UiKit.Text("J的简单工具（v2）", 14, ThemePalette.TextPrimary, bold: true));
        var desc = UiKit.Text("替你按下挂机软件的开始、盯着它跑完，跑完按你的安排关机、静音恢复或叫你一声。", 12.5, ThemePalette.TextSecondary);
        desc.Margin = new Thickness(0, 4, 0, 0);
        aboutBody.Children.Add(desc);

        var stateText = UiKit.Text("", 12.5, ThemePalette.TextSecondary);
        stateText.Margin = new Thickness(0, 8, 0, 0);
        UiKit.SetId(stateText, "About_StateText");
        aboutBody.Children.Add(stateText);

        var ver = typeof(MainWindow).Assembly.GetName().Version;
        string verStr = ver != null ? $"v{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}" : "v0.3.0";
        var versionText = UiKit.Text(verStr + " · 单窗口版", 12, ThemePalette.TextDim);
        versionText.Margin = new Thickness(0, 6, 0, 0);
        UiKit.SetId(versionText, "About_VersionText");
        aboutBody.Children.Add(versionText);

        host.Children.Add(aboutCard);

        _settingsPageRefresh = () =>
        {
            refreshAutoStart();
            syncMinimizeTray();
            ShellSettings s = _store.Load();
            if (!threshold.IsKeyboardFocusWithin)
                threshold.Text = ShellSettings.ClampNoProgressMinutes(s.NoProgressMinutes).ToString();

            string src = EnsureMiyoushe().Source;
            string sched = s.ScheduleEnabled ? $"每天 {s.ScheduleTime} 已开启" : "每天定时未开启";
            stateText.Text = $"当前状态：米游社通道「{src}」；排班{sched}。";
        };
        _settingsPageRefresh();
        return host;
    }
}
