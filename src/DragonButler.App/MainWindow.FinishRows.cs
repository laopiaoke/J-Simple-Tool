using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DragonButler.App.M1;
using DragonButler.App.Theme;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// 首页「跑完收尾」里的关机 / 静音 / 关屏紧凑开关组件。
/// 全部 ToggleSwitch 滑块 + 左文右开关，标题只写一次；技术细节收进 (?) 悬停。
/// </summary>
public partial class MainWindow
{
    private UIElement BuildShutdownCompact(out Action refresh, out Border countdownBanner)
    {
        ShutdownRunner runner = EnsureShutdown();
        var host = new StackPanel();

        var banner = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = ThemePalette.NoticeWarnBg,
            BorderBrush = ThemePalette.Warn,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed,
        };
        var bannerStack = new StackPanel();
        var barHead = UiKit.Text("", 14, ThemePalette.Warn, bold: true);
        UiKit.SetId(barHead, "Shutdown_CountdownText");
        bannerStack.Children.Add(barHead);
        var barWhy = UiKit.Text("", 12, ThemePalette.TextSecondary);
        barWhy.Margin = new Thickness(0, 3, 0, 0);
        UiKit.SetId(barWhy, "Shutdown_CountdownWhy");
        bannerStack.Children.Add(barWhy);
        var cancelBtn = UiKit.Button("Shutdown_Cancel", "立即取消关机", primary: true, height: 34);
        cancelBtn.HorizontalAlignment = HorizontalAlignment.Left;
        cancelBtn.Margin = new Thickness(0, 8, 0, 0);
        bannerStack.Children.Add(cancelBtn);
        banner.Child = bannerStack;
        countdownBanner = banner;

        bool painting = false;
        Action repaint = () => { };

        var tRow = UiKit.ToggleRow("Shutdown_Enabled", "跑完自动关机", "跑完或失败都关机，给你留反悔时间", false, out CheckBox toggle);
        host.Children.Add(tRow);

        var hint = UiKit.Hint("改完秒数按回车即记住", 12);
        UiKit.SetId(hint, "Shutdown_Hint");
        host.Children.Add(hint);

        var mRow = UiKit.ToggleRow("Shutdown_OnManualStop", "手动停止也关机", "你点「停止」时人就在电脑前，默认不关机", false, out CheckBox manual);
        host.Children.Add(mRow);

        var secBox = UiKit.Input("Shutdown_Seconds", "关机前等几秒", "60", 66);
        host.Children.Add(UiKit.FormRow("反悔秒数", secBox, "秒（1–600）"));

        var last = UiKit.Text("", 12, ThemePalette.TextSecondary);
        last.Margin = new Thickness(0, 4, 0, 0);
        UiKit.SetId(last, "Shutdown_LastNote");
        host.Children.Add(last);

        var limits = UiKit.Text("走 Windows 正常关机流程，关机前会先落盘记一条。", 11.5, ThemePalette.TextDim);
        limits.Margin = new Thickness(0, 4, 0, 0);
        limits.ToolTip = "关机走的是 Windows 自己的关机流程，和你点开始菜单里的关机一样。发出关机命令后程序跟着退出，所以关机前会先在磁盘上记一条。";
        UiKit.SetId(limits, "Shutdown_Limits");
        host.Children.Add(limits);

        void Commit()
        {
            ShellSettings settings = _store.Load();
            if (!int.TryParse(secBox.Text.Trim(), out int seconds))
            {
                hint.Text = "秒数得填一个整数。现在还是原来那个。";
                hint.Foreground = ThemePalette.Bad;
                secBox.Text = ShutdownCountdown.ClampSeconds(settings.ShutdownSeconds).ToString();
                return;
            }
            int clamped = ShutdownCountdown.ClampSeconds(seconds);
            settings.ShutdownSeconds = clamped;
            _store.Save(settings);
            hint.Text = clamped == seconds
                ? $"记住了：关机前等 {clamped} 秒。下一趟生效。"
                : $"填的 {seconds} 秒超出范围，已按 {clamped} 秒记下。下一趟生效。";
            hint.Foreground = ThemePalette.TextDim;
            secBox.Text = clamped.ToString();
        }

        toggle.Checked += (_, _) => { if (!painting) ApplyToggle(); };
        toggle.Unchecked += (_, _) => { if (!painting) ApplyToggle(); };
        manual.Checked += (_, _) => { if (!painting) ApplyManual(); };
        manual.Unchecked += (_, _) => { if (!painting) ApplyManual(); };

        void ApplyToggle()
        {
            ShellSettings settings = _store.Load();
            settings.ShutdownEnabled = toggle.IsChecked == true;
            _store.Save(settings);
            hint.Text = settings.ShutdownEnabled ? "记住了：一条龙结束就关电脑，关之前会倒数。" : "记住了：结束后不关机。";
            hint.Foreground = ThemePalette.TextDim;
            repaint();
        }

        void ApplyManual()
        {
            ShellSettings settings = _store.Load();
            settings.ShutdownOnManualStop = manual.IsChecked == true;
            _store.Save(settings);
            hint.Text = settings.ShutdownOnManualStop ? "记住了：你点「停止」也会关机。" : "记住了：你点「停止」不关机。";
            hint.Foreground = ThemePalette.TextDim;
            repaint();
        }

        secBox.LostFocus += (_, _) => { if (!painting) Commit(); };
        secBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        cancelBtn.Click += (_, _) => { if (runner.Cancel()) repaint(); };

        bool barWasUp = false;
        repaint = refresh = () =>
        {
            ShellSettings settings = _store.Load();
            painting = true;
            try
            {
                toggle.IsChecked = settings.ShutdownEnabled;
                manual.IsChecked = settings.ShutdownOnManualStop;
                if (!secBox.IsKeyboardFocusWithin)
                    secBox.Text = ShutdownCountdown.ClampSeconds(settings.ShutdownSeconds).ToString();
            }
            finally { painting = false; }

            ShutdownCountdown cd = runner.Countdown;
            if (cd.IsActive)
            {
                int left = cd.RemainingSeconds(DateTimeOffset.Now);
                barHead.Text = $"电脑将在 {left} 秒后关机";
                barWhy.Text = $"{ShutdownCountdown.DescribeKind(cd.Kind)}（{cd.Reason}）";
                banner.Visibility = Visibility.Visible;
                if (!barWasUp)
                {
                    barWasUp = true;
                    banner.Dispatcher.BeginInvoke(new Action(() => banner.BringIntoView()), System.Windows.Threading.DispatcherPriority.Loaded);
                }
            }
            else
            {
                barWasUp = false;
                banner.Visibility = Visibility.Collapsed;
            }

            string note = runner.LastNote;
            last.Text = note;
            last.Visibility = note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        };

        refresh();
        _shutdownRefresh = refresh;
        return host;
    }

    private UIElement BuildMuteCompact(out Action refresh)
    {
        MuteRunner mute = EnsureMute();
        var host = new StackPanel();

        var activeBar = new Border
        {
            Background = ThemePalette.NoticeWarnBg,
            BorderBrush = ThemePalette.NoticeWarnBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 0, 6),
            Visibility = Visibility.Collapsed,
        };
        var barText = UiKit.Text("", 12, ThemePalette.Warn);
        UiKit.SetId(barText, "Mute_ActiveText");
        activeBar.Child = barText;
        host.Children.Add(activeBar);

        string tech = "声音是整台电脑一起静（按程序静音多进程会漏）。若管家被强行结束（结束进程、蓝屏），配套看门狗进程会把声音恢复；连看门狗也被杀时手动按静音键即可，恢复失败会写在下面那行。";
        var row = UiKit.ToggleRow("Mute_Enabled", "开跑时静音", "开跑关掉电脑声音，结束自动恢复", _store.Load().MuteEnabled, out CheckBox toggle, null, tech);
        host.Children.Add(row);

        var hint = UiKit.Text("开跑前是什么样，结束就恢复成什么样", 11.5, ThemePalette.TextDim);
        UiKit.SetId(hint, "Mute_Hint");
        host.Children.Add(hint);

        var limits = UiKit.Text("整台电脑静音；强行结束也会恢复，恢复失败会写明", 11.5, ThemePalette.TextDim);
        limits.Margin = new Thickness(0, 2, 0, 0);
        UiKit.SetId(limits, "Mute_Limits");
        host.Children.Add(limits);

        var last = UiKit.Text("", 12, ThemePalette.TextSecondary);
        last.Margin = new Thickness(0, 4, 0, 0);
        UiKit.SetId(last, "Mute_LastNote");
        host.Children.Add(last);

        bool painting = false;
        toggle.Checked += (_, _) => Apply(true);
        toggle.Unchecked += (_, _) => Apply(false);

        void Apply(bool wanted)
        {
            if (painting) return;
            ShellSettings settings = _store.Load();
            if (settings.MuteEnabled == wanted) return;
            settings.MuteEnabled = wanted;
            _store.Save(settings);
        }

        refresh = () =>
        {
            painting = true;
            try { toggle.IsChecked = _store.Load().MuteEnabled; } finally { painting = false; }

            if (mute.IsMuted)
            {
                barText.Text = "静音中——声音由管家关闭，结束后恢复";
                activeBar.Visibility = Visibility.Visible;
            }
            else activeBar.Visibility = Visibility.Collapsed;

            if (_muteLastProblem.Length > 0) { last.Text = _muteLastProblem; last.Foreground = ThemePalette.Bad; }
            else if (mute.LastNote.Length > 0) { last.Text = mute.LastNote; last.Foreground = ThemePalette.Good; }
            else { last.Text = "还没动过你的声音"; last.Foreground = ThemePalette.TextDim; }
        };

        _muteRefresh = refresh;
        refresh();
        return host;
    }

    private UIElement BuildScreenCompact(out Action refresh)
    {
        ScreenRunner screen = EnsureScreen();
        var host = new StackPanel();

        var activeBar = new Border
        {
            Background = ThemePalette.NoticeWarnBg,
            BorderBrush = ThemePalette.NoticeWarnBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 0, 6),
            Visibility = Visibility.Collapsed,
        };
        var barText = UiKit.Text("", 12, ThemePalette.Warn);
        UiKit.SetId(barText, "Screen_ActiveText");
        activeBar.Child = barText;
        host.Children.Add(activeBar);

        string tech = "走系统关闭显示器背光接口。黑屏时动鼠标或键盘即亮；程序被强行结束也有看门狗进程把屏幕点亮。";
        var row = UiKit.ToggleRow("Screen_Enabled", "开跑时关屏", "半夜挂机省电不刺眼，结束后自动点亮", _store.Load().ScreenOffEnabled, out CheckBox toggle, null, tech);
        host.Children.Add(row);

        var hint = UiKit.Text("跑完、失败、卡住或手动停下，都会把屏幕点亮", 11.5, ThemePalette.TextDim);
        UiKit.SetId(hint, "Screen_Hint");
        host.Children.Add(hint);

        var limits = UiKit.Text("动鼠标即亮屏；程序强行结束也会恢复，亮屏失败会写明。", 11.5, ThemePalette.TextDim);
        limits.Margin = new Thickness(0, 2, 0, 0);
        UiKit.SetId(limits, "Screen_Limits");
        host.Children.Add(limits);

        var last = UiKit.Text("", 12, ThemePalette.TextSecondary);
        last.Margin = new Thickness(0, 4, 0, 0);
        UiKit.SetId(last, "Screen_LastNote");
        host.Children.Add(last);

        bool painting = false;
        toggle.Checked += (_, _) => Apply(true);
        toggle.Unchecked += (_, _) => Apply(false);

        void Apply(bool wanted)
        {
            if (painting) return;
            ShellSettings settings = _store.Load();
            if (settings.ScreenOffEnabled == wanted) return;
            settings.ScreenOffEnabled = wanted;
            _store.Save(settings);
        }

        refresh = () =>
        {
            painting = true;
            try { toggle.IsChecked = _store.Load().ScreenOffEnabled; } finally { painting = false; }

            if (screen.IsBlanked)
            {
                barText.Text = screen.WokenByUser ? "屏幕被你碰亮了（一条龙仍在跑）" : "黑屏中——结束后自动点亮";
                activeBar.Visibility = Visibility.Visible;
            }
            else activeBar.Visibility = Visibility.Collapsed;

            if (_screenLastProblem.Length > 0) { last.Text = _screenLastProblem; last.Foreground = ThemePalette.Bad; }
            else if (screen.LastNote.Length > 0) { last.Text = screen.LastNote; last.Foreground = ThemePalette.Good; }
            else { last.Text = "还没关过你的屏幕"; last.Foreground = ThemePalette.TextDim; }
        };

        _screenRefresh = refresh;
        refresh();
        return host;
    }
}
