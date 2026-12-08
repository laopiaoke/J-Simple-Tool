using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DragonButler.App.M1;
using DragonButler.App.Theme;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// v2 / UI01 的启动器。窄长条，点卡片开功能窗，底部切模式与退出。
///
/// <para>
/// M0 留下的机制在这里继承：<see cref="FitToWorkArea"/> 让窄屏不越界。
/// 卡片上没有必须单行显示的文字——关于页按正常 WPF 规则换行，
/// 所以早年那套「逐级缩字号保单行」的做法已经不需要了。
/// </para>
/// </summary>
public partial class MainWindow : Window
{
    private readonly ShellSettingsStore _store;
    private WindowManager? _manager;

    public MainWindow()
    {
        InitializeComponent();

        _store = new ShellSettingsStore(ShellSettingsStore.ResolvePath());
        ShellSettings settings = _store.Load();

        // 复选框与单选按钮的初始态必须与读回来的设置一致，
        // 否则「重启后记得上次的选择」只是 UI 上看起来记得。
        ModeEfficiency.IsChecked = settings.Mode == LauncherMode.Efficiency;
        ModeClassic.IsChecked = settings.Mode == LauncherMode.Classic;

        _manager = new WindowManager(this, _store, settings);

        FitToWorkArea();

        ApplyDiagnosticSizeOverride();
        UiDiagnostics.DumpAfterFirstFrame(this);
    }

    /// <summary>
    /// 只给排查用的尺寸覆盖：<c>DRAGONBUTLER_DIAG_SIZE=WxH</c>。
    ///
    /// <para>
    /// 存在的理由：白屏只在这台机器的这个窗口尺寸上出现，要逐档排除
    /// 「是尺寸触发的呈现问题」还是「XAML 本身的问题」，改一次 XAML 重编一次太慢。
    /// 非诊断模式下这个方法直接返回，产品行为不受影响。
    /// </para>
    /// </summary>
    private void ApplyDiagnosticSizeOverride()
    {
        if (!UiDiagnostics.Enabled) return;

        string? spec = Environment.GetEnvironmentVariable("DRAGONBUTLER_DIAG_SIZE");
        if (string.IsNullOrWhiteSpace(spec)) return;

        string[] parts = spec.Split('x', 'X');
        if (parts.Length != 2) return;
        if (!double.TryParse(parts[0], out double w) || !double.TryParse(parts[1], out double h)) return;
        if (w < 100 || h < 100) return;

        MinWidth = 0;
        MinHeight = 0;
        Width = w;
        Height = h;
    }

    /// <summary>给测试与后续任务读的窗口管理器。</summary>
    public WindowManager Manager => _manager!;

    /// <summary>
    /// 把窗口收进当前工作区。M0 的同名方法在这里沿用，只是窗口从
    /// 880×440 变成了 320×672 的长条：越界的风险从「太宽」变成「太高」
    /// （800×600 时 672 DIP 已经快顶满，任务栏一压就出界）。
    /// </summary>
    private void FitToWorkArea()
    {
        const double Margin = 16;

        Rect work = SystemParameters.WorkArea;
        double workW = work.Width - Margin * 2;
        double workH = work.Height - Margin * 2;
        if (workW <= 0 || workH <= 0) return;

        if (Width > workW) Width = workW;
        if (Height > workH) Height = workH;

        // 下限跟着降，否则缩到 752 又被 MinWidth 顶回去，成了空操作。
        if (MinWidth > Width) MinWidth = Width;
        if (MinHeight > Height) MinHeight = Height;

        // 长条靠左站：QQ 的长条也从屏幕左侧起。夹进工作区，别贴到任务栏上。
        Left = Math.Max(work.Left + Margin, work.Left + Margin);
        Top = Math.Max(work.Top + Margin, work.Top + (work.Height - Height) / 2);
    }

    private void CardSettings_Click(object sender, RoutedEventArgs e)
        => _manager!.Open(
            "settings",
            "设置",
            SettingsBody(),
            "改完立刻生效，都存在你自己的设置文件里。");

    /// <summary>
    /// 米游社：占位卡，只开一扇窗把话说清楚。
    ///
    /// <para>
    /// 这张卡背后没有任何功能代码——用户说不着急做，将来照现成的实现走。
    /// 但「点了没反应」是不许出现的，所以窗口照开，里面写清「还在准备中」，
    /// 而不是做成一个点下去什么都不发生的按钮。
    /// </para>
    /// </summary>
    private void CardMiyoushe_Click(object sender, RoutedEventArgs e)
        => _manager!.Open(
            "miyoushe",
            "米游社",
            NoticeBody(
                "这个功能还在准备中",
                "签到、看体力这些事还没接进来。现在点开这一屏只是告诉你位置留好了，"
                + "不会连你的账号，也不用在这儿登录。",
                "Miyoushe_StateText"),
            "占位卡：这一轮只做了外观和这句提示，功能代码一行没写。");

    /// <summary>
    /// 插件：v2 还没有插件运行环境，所以这一屏只回答「规范在哪、现在能不能装」。
    ///
    /// <para>
    /// 写清楚「现在还不能装」比画一个假的插件列表诚实：用户照着做而做不成，
    /// 会以为是自己弄坏了。规范文档的位置写在这里，是因为想写插件的人
    /// 第一步要的就是那一份。
    /// </para>
    /// </summary>
    private void CardPlugin_Click(object sender, RoutedEventArgs e)
        => _manager!.Open(
            "plugin",
            "插件",
            NoticeBody(
                "v2 还没有插件运行环境",
                "规范和目录结构已经写好了，加载器还没接上——所以现在放进去的插件不会被运行。"
                + "\n想看怎么写：仓库里的 docs/plans/plugin-spec.md。"
                + "\n想装现成的：等下一版。",
                "Plugin_StateText"),
            "只写规范，没写加载器。这一屏不会去扫插件目录，也不会运行任何东西。");

    /// <summary>
    /// 一屏「只有一句话和一段说明」的正文，给占位卡用。
    /// 标题一句人话、正文一段解释，两段都不带按钮——点了没反应的东西不该出现在这里。
    /// </summary>
    private static UIElement NoticeBody(string headline, string detail, string automationId)
    {
        var panel = new StackPanel();

        panel.Children.Add(new TextBlock
        {
            Text = headline,
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });

        var body = new TextBlock
        {
            Text = detail,
            Style = (Style)Application.Current.FindResource("FeatureWindowText"),
            FontSize = 12,
            LineHeight = 20,
            Margin = new Thickness(0, 10, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = DragonButler.App.Theme.ThemePalette.TextSecondary,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(body, automationId);
        panel.Children.Add(body);

        return panel;
    }

    private void ModeEfficiency_Checked(object sender, RoutedEventArgs e)
    {
        if (_manager != null) _manager.Mode = LauncherMode.Efficiency;
    }

    private void ModeClassic_Checked(object sender, RoutedEventArgs e)
    {
        if (_manager != null) _manager.Mode = LauncherMode.Classic;
    }

    /// <summary>
    /// 退出：先关掉所有功能窗，再关启动器。
    ///
    /// <para>
    /// 顺序不能反。启动器是 <c>ShutdownMode</c> 的「最后一个窗口」，
    /// 先关它会让消息循环在功能窗还开着的时候就停下来，那些窗变成
    /// 没有消息泵的幽灵窗口——进程退不干净。
    /// </para>
    /// </summary>
    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        _manager?.CloseAll();

        // v2 / R4：进程马上要没了。还在静音的话先把声音放回来——
        // 关掉程序不等于一条龙结束，但「程序都没了、声音还静着」更没道理。
        // v2 / R5：屏幕同理，而且顺序仍然是「先亮屏、再放声音」。
        _screen?.ReleaseOnExit();
        _mute?.ReleaseOnExit();
        Close();
    }
}
