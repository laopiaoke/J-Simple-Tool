using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using DragonButler.App.M1;
using DragonButler.App.Theme;
using DragonButler.Core;
using DrawingIcon = System.Drawing.Icon;
using WinForms = System.Windows.Forms;

namespace DragonButler.App;

/// <summary>
/// 系统托盘与窗口生命周期（2026-12-28 用户拍板托盘需求）：
/// - 点主窗「×」只最小化到托盘驻留，后台定时与签到继续跑，不结束进程；
/// - 只有主窗「退出管家」按钮或托盘右键「退出」才真正退出进程；
/// - 托盘左键单击显示主窗；右键菜单：显示主窗口 / 开机自启开关 / 退出。
/// </summary>
public partial class MainWindow
{
    private WinForms.NotifyIcon? _trayIcon;
    private WinForms.ToolStripMenuItem? _trayAutoStartItem;
    private bool _explicitExit;
    private Action? _autoStartUiRefresh;

    /// <summary>主窗「开机自启时最小化到托盘」开关组件（放进设置页自启开关下方）。</summary>
    private UIElement BuildMinimizeToTrayOption(out Action syncToggle)
    {
        var row = UiKit.ToggleRow("AutoStart_MinimizeToTray", "开机自启时最小化到托盘",
            "开启后开机自启时不弹主窗口，直接驻留托盘；手动双击打开仍正常显示",
            _store.Load().AutoStartMinimizeToTray, out CheckBox toggle);

        bool painting = false;
        toggle.Checked += (_, _) => Save(true);
        toggle.Unchecked += (_, _) => Save(false);

        void Save(bool enabled)
        {
            if (painting) return;
            ShellSettings s = _store.Load();
            s.AutoStartMinimizeToTray = enabled;
            _store.Save(s);
        }

        syncToggle = () =>
        {
            painting = true;
            try { toggle.IsChecked = _store.Load().AutoStartMinimizeToTray; }
            finally { painting = false; }
        };
        return row;
    }

    private void InitializeTrayIcon()
    {
        if (_trayIcon != null) return;

        _trayIcon = new WinForms.NotifyIcon
        {
            Text = "J的简单工具",
            Icon = BuildBrandIcon(),
            Visible = true,
        };
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) RequestShowFromTray();
        };
        // 部分路径（如任务栏隐藏图标溢出面板、键盘选择）只触发 Click 不触发 MouseClick；两者都收，做短时去重。
        _trayIcon.Click += (_, _) => RequestShowFromTray();

        var showItem = new WinForms.ToolStripMenuItem("显示主窗口") { Name = "TrayMenu_ShowMain" };
        showItem.Click += (_, _) => OnUi(ShowMainWindowFromTray);

        _trayAutoStartItem = new WinForms.ToolStripMenuItem("开机自启开关")
        {
            Name = "TrayMenu_AutoStart",
            CheckOnClick = false,
        };
        _trayAutoStartItem.Click += (_, _) => OnUi(ToggleAutoStartFromTray);

        var exitItem = new WinForms.ToolStripMenuItem("退出") { Name = "TrayMenu_Exit" };
        exitItem.Click += (_, _) => OnUi(ExitApplication);

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add(showItem);
        menu.Items.Add(_trayAutoStartItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(exitItem);
        menu.Opening += (_, _) =>
        {
            try { _trayAutoStartItem.Checked = _store.Load().AutoStartEnabled; }
            catch { /* 设置文件瞬时读不到时沿用上次勾选 */ }
        };
        _trayIcon.ContextMenuStrip = menu;
    }

    private void DisposeTrayIcon()
    {
        if (_trayIcon == null) return;
        try
        {
            _trayIcon.Visible = false;
            if (_trayIcon.ContextMenuStrip != null) _trayIcon.ContextMenuStrip.Dispose();
            _trayIcon.Dispose();
        }
        catch { }
        finally { _trayIcon = null; }
    }

    /// <summary>开机自启且用户开了「最小化到托盘」时调用：只建托盘图标，主窗口保持隐藏。</summary>
    public void EnterTrayAtStartup()
    {
        InitializeTrayIcon();
        WindowState = WindowState.Minimized;
        Visibility = Visibility.Collapsed;
        Hide();
    }

    /// <summary>左键单击托盘或点「显示主窗口」：恢复并显示主窗口、带到前台。</summary>
    public void ShowMainWindowFromTray()
    {
        InitializeTrayIcon();
        if (WindowState == WindowState.Minimized || WindowState == WindowState.Maximized)
            WindowState = WindowState.Normal;
        Visibility = Visibility.Visible;
        if (!IsVisible) Show();
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    /// <summary>主窗「退出管家」与托盘菜单「退出」共同走的真退出路径。</summary>
    public void ExitApplication()
    {
        _explicitExit = true;
        DisposeTrayIcon();
        try { Close(); } catch { }
        try { System.Windows.Application.Current?.Shutdown(0); } catch { }
    }

    private void ToggleAutoStartFromTray()
    {
        ShellSettings settings = _store.Load();
        bool wanted = !settings.AutoStartEnabled;
        string? problem = AutoStart.Apply(wanted, Environment.ProcessPath ?? "");
        if (problem != null)
        {
            if (_trayAutoStartItem != null) _trayAutoStartItem.Checked = settings.AutoStartEnabled;
            _trayIcon?.ShowBalloonTip(2500, "开机自启没改成", problem, WinForms.ToolTipIcon.Warning);
            return;
        }

        settings.AutoStartEnabled = wanted;
        _store.Save(settings);
        if (_trayAutoStartItem != null) _trayAutoStartItem.Checked = wanted;
        _autoStartUiRefresh?.Invoke();
        _trayIcon?.ShowBalloonTip(1800, "开机自启", wanted
            ? "已开启开机自启：下次登录 Windows 会自动打开管家。"
            : "已关闭开机自启：下次登录 Windows 不会自动打开管家。", WinForms.ToolTipIcon.Info);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_explicitExit)
        {
            // 用户点窗口 ×、Alt+F4 等关闭动作：只收进托盘，进程继续跑。
            e.Cancel = true;
            InitializeTrayIcon();
            Hide();
            base.OnClosing(e);
            return;
        }
        base.OnClosing(e);
    }

    private DateTime _lastTrayShowAt = DateTime.MinValue;

    private void RequestShowFromTray()
    {
        if ((DateTime.UtcNow - _lastTrayShowAt).TotalMilliseconds < 600) return;
        _lastTrayShowAt = DateTime.UtcNow;
        OnUi(ShowMainWindowFromTray);
    }

    private void OnUi(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.BeginInvoke(new Action(action));
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static DrawingIcon BuildBrandIcon()
    {
        using var bmp = new System.Drawing.Bitmap(64, 64);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(System.Drawing.Color.Transparent);
            using var brush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(124, 58, 237)); // #7C3AED 电光紫
            using var path = RoundedRect(new System.Drawing.Rectangle(2, 2, 60, 60), 14);
            g.FillPath(brush, path);
            using var font = new System.Drawing.Font("Segoe UI", 34f, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
            using var textBrush = new System.Drawing.SolidBrush(System.Drawing.Color.White);
            var format = new System.Drawing.StringFormat { Alignment = System.Drawing.StringAlignment.Center, LineAlignment = System.Drawing.StringAlignment.Center };
            g.DrawString("J", font, textBrush, new System.Drawing.RectangleF(0, 1, 64, 64), format);
        }
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using DrawingIcon temp = DrawingIcon.FromHandle(hIcon);
            return (DrawingIcon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static System.Drawing.Drawing2D.GraphicsPath RoundedRect(System.Drawing.Rectangle rect, int radius)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        int d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
