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

    /// <summary>米游社「每天自己签一次」的执行者。整窗只建一次，见 <see cref="EnsureMiyoushe"/>。</summary>
    private Miyoushe.MiyousheRunner? _miyoushe;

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

        // 米游社的自动签到要在启动时就转起来：用户设了「每天自己签」，
        // 结果要点开那一屏才开始算，等于没设。
        EnsureMiyoushe().Start();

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
    /// 米游社：扫码登录 + 每日签到（v2 / B1）。
    ///
    /// <para>
    /// 这一屏的实现放在 <see cref="Miyoushe.MiyoushePanel"/>，接口层在
    /// <c>DragonButler.Core.Miyoushe</c>，都不依赖启动器本身——将来整块搬去插件宿主
    /// 不用重写。这里只负责把设置文件的出入口递进去。
    /// </para>
    /// </summary>
    private void CardMiyoushe_Click(object sender, RoutedEventArgs e)
    {
        // 刷新回调先声明成空：Open 之后才拿得到功能窗对象，状态行要等那之后才能挂上。
        Action refresh = () => { };
        UIElement body = Miyoushe.MiyoushePanel.Build(_store, EnsureMiyoushe(), out refresh);
        FeatureWindow window = _manager!.Open("miyoushe", "米游社", body, "登录一次，之后每天自己签。");

        // 自动签到签完要能刷到这一屏上。挂在这里而不是建窗口时：窗口关掉之后
        // 这个回调仍然指向已经拆掉的控件，刷了也是白刷——所以窗口一关就摘掉。
        _miyousheRefresh = refresh;
        window.Closed += (_, _) => _miyousheRefresh = null;

        // 设置文件是「谁先读谁说了算」的单一真相：别的窗口改了米游社状态（比如一条龙跑完
        // 顺手签了一次），这里再进来时得按最新的重画，不能拿第一次建出来的旧标签。
        window.SetStatus("登录一次，之后每天自己签。");
        refresh();
    }

    /// <summary>
    /// 拿到（必要时建出）米游社的执行者。
    ///
    /// <para>
    /// 只在启动时建一次：界面与定时器共用同一个对象，否则「现在签一次」和自动签到
    /// 会各自持有一份「正在跑」的闸，两边的请求撞在一起倒是小事，
    /// 两次结果互相覆盖才是用户看得见的错。
    /// </para>
    /// </summary>
    private Miyoushe.MiyousheRunner EnsureMiyoushe()
    {
        if (_miyoushe != null) return _miyoushe;

        _miyoushe = new Miyoushe.MiyousheRunner(
            _store, new Core.Miyoushe.FileCredentialStore(), PickMiyousheBackend());
        _miyoushe.Changed += () => _miyousheRefresh?.Invoke();
        return _miyoushe;
    }

    /// <summary>
    /// 选一条路去签：装了米游社插件就用插件，没装就退回迁移期的直连代码。
    ///
    /// <para>
    /// <b>为什么退回而不是罢工</b>：插件包现在还没发（发布私钥不在仓库里），
    /// 而卡片上「每天替你签一遍」的承诺已经对用户说出口了。退回一条能用的路，
    /// 界面上把「现在是谁在签」写清楚（<see cref="Miyoushe.MiyousheRunner.Source"/>），
    /// 用户不会误以为插件在跑。
    /// </para>
    ///
    /// <para>
    /// 装了插件但装坏了（三层闸门没过、有两个互相打架）时，<b>不退回</b>：
    /// 用插件的人要知道插件坏了，悄悄退回直连会让坏插件永远没人发现。
    /// 那种情况直接把原因交给 <c>PluginBrokenBackend</c>，界面上明写。
    /// </para>
    /// </summary>
    private static Miyoushe.IMiyousheBackend PickMiyousheBackend()
    {
        var installer = new Core.Plugins.PluginInstaller(Core.Plugins.PluginInstaller.DefaultRoot);
        var broker = new Core.Plugins.HostCredentialBroker();

        Miyoushe.PluginMiyousheBackend? plugin =
            Miyoushe.PluginMiyousheBackend.TryCreate(installer, broker, out _);
        if (plugin != null) return plugin;

        return new Miyoushe.DirectMiyousheBackend();
    }

    /// <summary>米游社那一屏的重画回调。窗口关掉后是 null。</summary>
    private Action? _miyousheRefresh;

    /// <summary>
    /// 插件：v2 还没有插件运行环境，所以这一屏只回答「规范在哪、现在能不能装」。
    ///
    /// <para>
    /// 这一屏现在真的会扫插件目录、真的会装包。装的过程过三层闸门，
    /// 卡在哪一道就把那一道的名字和原因显示出来，不包装成「安装失败，请重试」——
    /// 后者会让用户反复重试一个永远不会过的包。
    /// </para>
    /// </summary>
    private void CardPlugin_Click(object sender, RoutedEventArgs e)
    {
        UIElement body = Plugins.PluginPanel.Build(out Action refresh);
        FeatureWindow window = _manager!.Open("plugin", "插件", body, "装插件要过三道校验，不过就不装。");
        window.SetStatus("装插件要过三道校验，不过就不装。");

        // 装完不自动重画已经来不及了：Repaint 在面板里自己调过。这里只保证
        // 窗口重新打开时拿的是磁盘上的新状态，而不是上一次建的旧标签。
        refresh();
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
