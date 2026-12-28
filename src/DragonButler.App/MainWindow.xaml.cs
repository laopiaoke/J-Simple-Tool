using System;
using System.Windows;
using System.Windows.Controls;
using DragonButler.Core;
using DragonButler.Core.Plugins;

namespace DragonButler.App;

/// <summary>
/// 单主窗外壳（2026-12-24 用户拍板方案 1）：左侧 5 个一级导航 + 右侧常驻页面区。
/// 5 个页面只建一次并常驻内存，切换只切 Visibility——不重建控件、不丢滚动位置、不丢刷新回调，
/// 也不存在「功能窗」与「跨窗找开关」的多窗口跳转。
/// </summary>
public partial class MainWindow : Window
{
    private readonly ShellSettingsStore _store;

    private Miyoushe.MiyousheRunner? _miyoushe;
    private Action? _miyousheRefresh;

    private string _currentPage = "tonight";
    private bool _cleanedUp;
    private Action? _recordsRefresh;
    private Action? _settingsPageRefresh;
    private Action? _schedulePageRefresh;

    public MainWindow()
    {
        InitializeComponent();

        _store = new ShellSettingsStore(ShellSettingsStore.ResolvePath());

        // 先建好常驻运行对象（不跑就不会启动外部进程），再建 5 个页面。
        EnsureMiyoushe().Start();
        EnsureSchedule();
        EnsureBgiSession();

        BuildPages();
        InitializeTrayIcon();

        ThemeServiceInitializedHook();
        ApplyFittedSize();
        ShowPage("tonight", resetScroll: false);

        UiDiagnostics.DumpAfterFirstFrame(this);
    }

    private void ThemeServiceInitializedHook()
    {
        Theme.ThemeService.Changed += _ => Dispatcher.BeginInvoke(new Action(() =>
        {
            // 资源字典里的 Brush 副本会重挂，XAML DynamicResource 自刷；
            // 代码里用 ThemePalette 画刷的页面因引用不变也自刷。
        }));
    }

    private void ApplyFittedSize()
    {
        Rect work = SystemParameters.WorkArea;
        double w = Math.Min(Width, Math.Max(MinWidth, work.Width - 64));
        double h = Math.Min(Height, Math.Max(MinHeight, work.Height - 48));
        Width = w;
        Height = h;
        Left = Math.Max(work.Left + 16, work.Left + (work.Width - w) / 2);
        Top = Math.Max(work.Top + 12, work.Top + (work.Height - h) / 2);
    }

    private void BuildPages()
    {
        var tonight = BuildTonightPage();
        PageTonight.Children.Add(tonight);

        var schedule = BuildSchedulePage();
        PageSchedule.Children.Add(schedule);

        Action mRefresh = () => { };
        var miyoushe = Miyoushe.MiyoushePanel.Build(_store, EnsureMiyoushe(), out mRefresh, cancel => _inlineQrCancel = cancel);
        _miyousheRefresh = mRefresh;
        PageMiyoushe.Children.Add(miyoushe);

        PageRecords.Children.Add(BuildRecordsPage());
        PageSettings.Children.Add(BuildSettingsPage());
    }

    public void ShowPage(string page, bool resetScroll = true)
    {
        if (_currentPage == "settings" && page != "settings") _settingsCommit?.Invoke();
        _currentPage = page;
        PageTonight.Visibility = page == "tonight" ? Visibility.Visible : Visibility.Collapsed;
        PageSchedule.Visibility = page == "schedule" ? Visibility.Visible : Visibility.Collapsed;
        PageMiyoushe.Visibility = page == "miyoushe" ? Visibility.Visible : Visibility.Collapsed;
        PageRecords.Visibility = page == "records" ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;

        NavTonight.Tag = page == "tonight" ? "Selected" : null;
        NavSchedule.Tag = page == "schedule" ? "Selected" : null;
        NavMiyoushe.Tag = page == "miyoushe" ? "Selected" : null;
        NavRecords.Tag = page == "records" ? "Selected" : null;
        NavSettings.Tag = page == "settings" ? "Selected" : null;

        System.Windows.Automation.AutomationProperties.SetItemStatus(NavTonight, page == "tonight" ? "当前页" : "");
        System.Windows.Automation.AutomationProperties.SetItemStatus(NavSchedule, page == "schedule" ? "当前页" : "");
        System.Windows.Automation.AutomationProperties.SetItemStatus(NavMiyoushe, page == "miyoushe" ? "当前页" : "");
        System.Windows.Automation.AutomationProperties.SetItemStatus(NavRecords, page == "records" ? "当前页" : "");
        System.Windows.Automation.AutomationProperties.SetItemStatus(NavSettings, page == "settings" ? "当前页" : "");

        switch (page)
        {
            case "tonight":
                PageTitleText.Text = "今晚 · 一条龙";
                PageSubtitleText.Text = "点「开始跑」立即跑一趟；改了右侧的开关，下一趟自动生效。";
                _tonightRefresh?.Invoke();
                break;
            case "schedule":
                PageTitleText.Text = "定时排班";
                PageSubtitleText.Text = "几点开跑都列在这一张表里，一行一个班次。";
                _schedulePageRefresh?.Invoke();
                break;
            case "miyoushe":
                PageTitleText.Text = "米游社";
                PageSubtitleText.Text = "扫码登录后开启每天自动签到；内嵌二维码不挡你干别的。";
                _miyousheRefresh?.Invoke();
                break;
            case "records":
                PageTitleText.Text = "记录";
                PageSubtitleText.Text = "跑过几次、提醒过几次、定时跳过原因，都在这一页。";
                _recordsRefresh?.Invoke();
                break;
            case "settings":
                PageTitleText.Text = "设置";
                PageSubtitleText.Text = "改完立即保存到本机设置文件，不用重启。";
                _settingsPageRefresh?.Invoke();
                break;
        }

        if (resetScroll) BodyScroll.ScrollToTop();
        UpdateBottomStatus();
    }

    private void UpdateBottomStatus()
    {
        string run = _bgi != null && _bgi.IsRunning ? "一条龙正在运行" : "当前空闲";
        string sched = _schedule != null && _schedule.Schedule.Enabled ? "每天定时已开" : "每天定时未开";
        StatusLabel.Text = $"{run} · {sched} · 设置保存在本机";
        SideStatusText.Text = _bgi != null && _bgi.IsRunning
            ? "正在跑一条龙…"
            : (_schedule != null ? _schedule.DescribeBuiltInNext() : "还没排班");
    }

    private void NavTonight_Click(object sender, RoutedEventArgs e) => ShowPage("tonight");
    private void NavSchedule_Click(object sender, RoutedEventArgs e) => ShowPage("schedule");
    private void NavMiyoushe_Click(object sender, RoutedEventArgs e) => ShowPage("miyoushe");
    private void NavRecords_Click(object sender, RoutedEventArgs e) => ShowPage("records");
    private void NavSettings_Click(object sender, RoutedEventArgs e) => ShowPage("settings");

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
    private void ExitButton_Click(object sender, RoutedEventArgs e) => ExitApplication();

    protected override void OnClosed(EventArgs e)
    {
        DisposeTrayIcon();
        if (!_cleanedUp)
        {
            _cleanedUp = true;
            try { _inlineQrCancel?.Invoke(); } catch { }
            try { _miyoushe?.Dispose(); } catch { }
            try { _schedule?.Dispose(); } catch { }
            try { _screen?.ReleaseOnExit(); } catch { }
            try { _mute?.ReleaseOnExit(); } catch { }
        }
        base.OnClosed(e);
    }

    // 由 MiyoushePanel 注册的「收起内嵌扫码」动作（窗口关闭时一并停掉轮询会话）
    private Action? _inlineQrCancel;

    private Miyoushe.MiyousheRunner EnsureMiyoushe()
    {
        if (_miyoushe != null) return _miyoushe;
        _miyoushe = new Miyoushe.MiyousheRunner(
            _store, new Core.Miyoushe.FileCredentialStore(), PickMiyousheBackend());
        _miyoushe.Changed += () => Dispatcher.BeginInvoke(new Action(() => _miyousheRefresh?.Invoke()));
        return _miyoushe;
    }

    private static Miyoushe.IMiyousheBackend PickMiyousheBackend()
    {
        var broker = new HostCredentialBroker();
        var installer = new PluginInstaller(PluginInstaller.DefaultRoot, broker);
        Miyoushe.PluginMiyousheBackend? plugin =
            Miyoushe.PluginMiyousheBackend.TryCreate(installer, broker, out _);
        if (plugin != null) return plugin;
        return new Miyoushe.DirectMiyousheBackend();
    }
}
