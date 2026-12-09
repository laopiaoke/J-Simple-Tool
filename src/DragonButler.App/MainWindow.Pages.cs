using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.App.M1;
using DragonButler.App.Theme;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// 启动器里「设置」与「关于」两扇窗的内容（v2 / U1 从 MainWindow.xaml.cs 拆出来）。
///
/// <para>
/// 拆的理由是单文件 20 KB 的闸门：这两个页面的代码加起来四百多行，
/// 和窗口生命周期无关，堆在同一个文件里只会越滚越难扫。逻辑一个字没动。
/// </para>
/// </summary>
public partial class MainWindow
{
    private UIElement SettingsBody()
    {
        var panel = new StackPanel();

        // v2 / U1：主题放第一块。它是「这台电脑上一眼看到的样子」，
        // 比窗口摆法更常被翻到，所以排在前面。
        panel.Children.Add(BuildThemeSection(_store));

        panel.Children.Add(new TextBlock
        {
            Text = "窗口摆法",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        });

        panel.Children.Add(new TextBlock
        {
            Text = "效率模式：功能窗贴在启动器右边、接成一个整体。拖窄条它跟着走，"
                 + "拖功能窗的标题栏等于把两扇一起拖——它们不会分开。"
                 + "经典模式：每张卡各开一扇窗，各拖各的。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 11,
            LineHeight = 19,
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Theme.ThemePalette.TextSecondary,
        });

        // v2 / E1：这里原来有一个「移动主窗时功能窗跟随」的复选框。
        // 它就是「假模式」的来源——关掉之后效率模式和经典模式完全一样。
        // 跟随是效率模式的定义，不是可选项，所以只在下面说清两种模式各自什么样。
        panel.Children.Add(new TextBlock
        {
            Text = "在启动器底部那个小按键上切换。效率模式下两扇窗是一个整体，"
                 + "想各拖各的请切到经典模式。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 11,
            LineHeight = 18,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Theme.ThemePalette.TextDim,
        });

        // v2 / R1：「卡住」判据放在这里。用户要能看见、能改，并且知道它看的是什么。
        panel.Children.Add(new TextBlock
        {
            Text = "多久没动静算卡住",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 20, 0, 0),
        });

        panel.Children.Add(new TextBlock
        {
            Text = "一条龙跑起来之后，管家会盯着两份日志有没有新内容。"
                 + "两份都长时间不写，就认为它卡住了，界面上写「卡住不动了」，"
                 + "并在留痕里记一条。"
                 + "\n\n为什么不看 CPU：BetterGI 在等游戏进场的时候 CPU 能占到一百多到四百多，"
                 + "拿「CPU 很低」当卡住判据，正常跑的时候反而永远不报。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 11,
            LineHeight = 18,
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Theme.ThemePalette.TextSecondary,
        });

        ShellSettings current = _store.Load();

        var threshold = new TextBox
        {
            Text = ShellSettings.ClampNoProgressMinutes(current.NoProgressMinutes)
                .ToString(System.Globalization.CultureInfo.InvariantCulture),
            Width = 56,
            Height = 28,
            Margin = new Thickness(0, 10, 0, 0),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Left,
            TextAlignment = TextAlignment.Center,
            Background = Theme.ThemePalette.InputBg,
            Foreground = Theme.ThemePalette.TextPrimary,
            BorderBrush = Theme.ThemePalette.InputBorder,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(threshold, "Settings_NoProgressMinutes");
        System.Windows.Automation.AutomationProperties.SetName(threshold, "多久没动静算卡住（分钟）");

        var thresholdRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 0),
        };
        thresholdRow.Children.Add(threshold);
        thresholdRow.Children.Add(new TextBlock
        {
            Text = "分钟（1–60，默认 10）",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Foreground = Theme.ThemePalette.TextDim,
        });
        panel.Children.Add(thresholdRow);

        var hint = new TextBlock
        {
            Text = "改完按回车或点到别处就记住了。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 10.5,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = Theme.ThemePalette.TextDim,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(hint, "Settings_NoProgressHint");
        panel.Children.Add(hint);

        void Commit()
        {
            string raw = threshold.Text.Trim();
            if (!int.TryParse(raw, out int minutes))
            {
                hint.Text = "得填一个整数分钟数，已经按原来那个值留着。";
                threshold.Text = ShellSettings
                    .ClampNoProgressMinutes(_store.Load().NoProgressMinutes)
                    .ToString(System.Globalization.CultureInfo.InvariantCulture);
                return;
            }

            int clamped = ShellSettings.ClampNoProgressMinutes(minutes);
            ShellSettings s = _store.Load();
            s.NoProgressMinutes = clamped;
            _store.Save(s);

            threshold.Text = clamped.ToString(System.Globalization.CultureInfo.InvariantCulture);
            hint.Text = clamped == minutes
                ? $"记住了：{clamped} 分钟没动静就算卡住。下一趟生效。"
                : $"填的 {minutes} 超出范围，已按 {clamped} 分钟记下。下一趟生效。";
        }

        threshold.LostFocus += (_, _) => Commit();
        threshold.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) Commit();
        };

        // v2 / R3-B+：开机自启。和上面两块一样是「这台电脑上的管家怎么运行」，
        // 所以并进设置窗，不另开一屏。
        panel.Children.Add(M1.AutoStartPanel.Build(_store, out _));

        // v2 / B2：原来首页那张「关于」卡删掉了，内容挪到这里。
        // 挪而不是删：用户点「关于」是想确认「这软件干什么、我这版到哪一步了」，
        // 这两件事不该跟着一张卡一起消失。
        panel.Children.Add(BuildAboutSection());

        return panel;
    }

    /// <summary>
    /// 主题三选一（v2 / U1）：深色 / 浅色 / 跟随系统。
    ///
    /// <para>
    /// 用三个 RadioButton 而不是下拉框：只有三项、每项都是一眼能认的词，
    /// 摆出来让人直接点比展开一次下拉快。也正因为它是 RadioButton，
    /// UIA 里有 SelectionItemPattern，界面测试能真的点它。
    /// </para>
    ///
    /// <para>
    /// 点了立即生效：改调色板的颜色 → 所有窗口自绘重画 → 存盘。
    /// 不重启、不重建窗口，所以功能窗滚到哪就停在哪。
    /// </para>
    /// </summary>
    private static UIElement BuildThemeSection(ShellSettingsStore store)
    {
        var box = new StackPanel();

        box.Children.Add(new TextBlock
        {
            Text = "界面颜色",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        });

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 10, 0, 0),
        };

        ThemeKind current = ThemeService.Choice;
        var chips = new List<RadioButton>();
        foreach (ThemeKind kind in ThemeResolver.Choices)
        {
            var chip = new RadioButton
            {
                Content = ThemeResolver.NameOf(kind),
                GroupName = "ThemeChoice",
                Style = (Style)Application.Current.FindResource("ModeChip"),
                MinWidth = 76,
                Margin = new Thickness(0, 0, 8, 0),
                IsChecked = kind == current,
                Tag = kind,
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(chip, "Settings_Theme_" + ThemeResolver.ToSetting(kind));
            System.Windows.Automation.AutomationProperties.SetName(chip, ThemeResolver.NameOf(kind));
            chips.Add(chip);
            row.Children.Add(chip);
        }

        box.Children.Add(row);

        var hint = new TextBlock
        {
            Text = "现在是：" + ThemeService.Describe() + "。改了立刻生效，不用重启。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 10.5,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Theme.ThemePalette.TextDim,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(hint, "Settings_ThemeHint");
        box.Children.Add(hint);

        void Pick(ThemeKind kind)
        {
            ShellSettings s = store.Load();
            ThemeService.SetChoice(kind, s);
            foreach (RadioButton chip in chips)
            {
                chip.IsChecked = (ThemeKind)chip.Tag! == ThemeService.Choice;
            }

            hint.Text = "现在是：" + ThemeService.Describe() + "。改了立刻生效，不用重启。";
        }

        foreach (RadioButton chip in chips)
        {
            ThemeKind kind = (ThemeKind)chip.Tag!;
            chip.Checked += (_, _) => Pick(kind);
        }

        return box;
    }
    /// <summary>
    /// 设置窗末尾的「关于」一块：写清这是什么、现在做到哪一步、版本号。
    ///
    /// <para>
    /// v2 / B2：原来首页第五张卡是「关于」，这一轮卡删了，内容整块搬进设置页。
    /// 搬的理由：用户要去设置页找的已经是「这台电脑上这软件怎么工作」，
    /// 而「这是什么东西、什么版本」属于同一类问题，不值得为它单开一扇窗。
    /// </para>
    ///
    /// <para>
    /// 这里不放任何仪式性文案，也不做「必须单行」的排版约束。两个控件的
    /// AutomationId（<c>About_StateText</c> / <c>About_VersionText</c>）保持不变，
    /// 界面测试与 DPI 取证脚本都靠它们定位。
    /// </para>
    /// </summary>
    private static UIElement BuildAboutSection()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 22, 0, 0) };

        panel.Children.Add(new TextBlock
        {
            Text = "关于",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        });

        panel.Children.Add(new TextBlock
        {
            Text = "J的简单工具",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 10, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        });

        panel.Children.Add(new TextBlock
        {
            Text = "替你在挂机软件里按下「开始」，盯着它跑完，跑完按你说的关机、睡眠或者叫你一声。"
                 + "托管、定时、失败推送都在这一个程序里，不需要另装服务端。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 12,
            LineHeight = 20,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        });

        var state = new TextBlock
        {
            Text = "当前状态：一条龙、开机自启、定时与排班、关机守卫都能用；"
                 + "失败推送还没有真实通道，插件这一轮只出了规范；米游社能扫码登录并签到，"
                 + "但只做签到，看体力、每日任务还没接。",
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 12,
            LineHeight = 20,
            Margin = new Thickness(0, 12, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(state, "About_StateText");
        panel.Children.Add(state);

        var version = new TextBlock
        {
            Text = AboutVersion,
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 11,
            Margin = new Thickness(0, 12, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Theme.ThemePalette.TextDim,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(version, "About_VersionText");
        panel.Children.Add(version);

        return panel;
    }

    /// <summary>
    /// 关于窗里显示的版本号。取程序集版本的第 3 段（<c>1.47.1.0</c> → <c>v1.47.1</c>），
    /// 与本软件一贯的叫法对齐；取不到就写「未知」，不抛。
    /// </summary>
    private static string AboutVersion
    {
        get
        {
            Version? v = typeof(MainWindow).Assembly.GetName().Version;
            if (v == null) return "未知";
            string text = $"v{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
            return text;
        }
    }
}
