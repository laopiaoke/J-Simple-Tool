using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using DragonButler.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// 系统托盘与开机自启最小化验收（2026-12-28 新增，纯增量测试）。
/// 所有场景都用独立临时设置文件且 DRAGONBUTLER_AUTOSTART_OFF=1 保护系统注册表（除测试里专门不碰注册表的断言外）。
/// </summary>
public sealed partial class ShellTests
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern IntPtr FindWindow(string cls, string? name);

    [Fact]
    public void 托盘_设置页有开机自启时最小化到托盘开关且落盘()
    {
        using var shell = Shell.Launch();
        Click(shell.Launcher, "Launcher_Card_Settings");
        Thread.Sleep(Settle);

        var store = new ShellSettingsStore(shell.SettingsPath);
        Assert.False(store.Load().AutoStartMinimizeToTray);

        var el = Find(shell.Launcher, "AutoStart_MinimizeToTray");
        el.Patterns.Toggle.Pattern.Toggle();
        Thread.Sleep(Settle);
        Assert.True(store.Load().AutoStartMinimizeToTray);

        el = Find(shell.Launcher, "AutoStart_MinimizeToTray");
        el.Patterns.Toggle.Pattern.Toggle();
        Thread.Sleep(Settle);
        Assert.False(store.Load().AutoStartMinimizeToTray);
        Click(shell.Launcher, "Launcher_ExitButton");
        WaitUntil(() => { shell.Process.Refresh(); return shell.Process.HasExited; }, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void 托盘_关闭主窗驻留后左键单击恢复_主窗退出按钮真退出()
    {
        using var shell = Shell.Launch();
        int pid = shell.Process.Id;
        Click(shell.Launcher, "Launcher_CloseButton");
        Thread.Sleep(1000);

        Assert.False(shell.Process.HasExited, "点关闭按钮后进程不应直接退出");
        Assert.Null(VisibleMainWindow(shell, pid));

        ClickTrayWithMouse(shell, pid, rightClick: false);
        var restored = WaitUntil(() => VisibleMainWindow(shell, pid) != null, TimeSpan.FromSeconds(8));
        Assert.True(restored, "左键单击托盘图标后主窗未恢复显示");

        var main = VisibleMainWindow(shell, pid)!;
        Click(main, "Launcher_ExitButton");
        Assert.True(WaitUntil(() => { shell.Process.Refresh(); return shell.Process.HasExited; }, TimeSpan.FromSeconds(10)), "主窗退出管家按钮未结束进程");
        Assert.Equal(0, shell.Process.ExitCode);
    }

    [Fact]
    public void 托盘_右键菜单三项齐全_显示主窗口与退出有效()
    {
        using var shell = Shell.Launch();
        int pid = shell.Process.Id;
        Click(shell.Launcher, "Launcher_CloseButton");
        Thread.Sleep(1000);

        Assert.True(OpenTrayMenu(shell, pid), "右键托盘图标未弹出菜单");
        var names = MenuNamesFor(pid);
        Assert.Contains(names, n => n.Contains("显示主窗口"));
        Assert.Contains(names, n => n.Contains("开机自启"));
        Assert.Contains(names, n => n.Contains("退出"));

        Assert.True(ClickMenuItemFor(pid, "显示主窗口"));
        Assert.True(WaitUntil(() => VisibleMainWindow(shell, pid) != null, TimeSpan.FromSeconds(8)), "菜单显示主窗口无效");

        Click(VisibleMainWindow(shell, pid)!, "Launcher_CloseButton");
        Thread.Sleep(1000);
        Assert.True(OpenTrayMenu(shell, pid));
        Assert.True(ClickMenuItemFor(pid, "退出"));
        Assert.True(WaitUntil(() => { shell.Process.Refresh(); return shell.Process.HasExited; }, TimeSpan.FromSeconds(10)), "托盘右键退出未结束进程");
        Assert.Equal(0, shell.Process.ExitCode);
    }

    [Fact]
    public void 托盘_右键菜单开机自启开关切换写设置并同步设置页()
    {
        using var shell = Shell.Launch();
        int pid = shell.Process.Id;
        var store = new ShellSettingsStore(shell.SettingsPath);
        bool before = store.Load().AutoStartEnabled;

        Click(shell.Launcher, "Launcher_CloseButton");
        Thread.Sleep(1000);
        Assert.True(OpenTrayMenu(shell, pid));
        string autoItem = MenuNamesFor(pid).First(n => n.Contains("开机自启"));
        Assert.True(ClickMenuItemFor(pid, autoItem));
        Thread.Sleep(600);
        Assert.Equal(!before, store.Load().AutoStartEnabled);

        Window? m4 = null; for (int i = 0; i < 3 && m4 == null; i++) { ClickTrayWithMouse(shell, pid, rightClick: false); m4 = VisibleMainWindow(shell, pid) ?? (WaitUntil(() => (m4 = VisibleMainWindow(shell, pid)) != null, TimeSpan.FromSeconds(5)) ? m4 : null); }
        var main = m4 ?? throw new Exception("左键托盘后未显示主窗");
        Click(main, "Launcher_Card_Settings");
        Thread.Sleep(600);
        var state = Find(main, "AutoStart_Enabled").Patterns.Toggle.Pattern.ToggleState.Value;
        Assert.Equal(!before ? ToggleState.On : ToggleState.Off, state);
    }

    [Fact]
    public void 托盘_自启参数且开启最小化时只驻留托盘_左键呼出可正常退出()
    {
        string dir = MakeTempDir("tray-autostart");
        try
        {
            string settings = Path.Combine(dir, "shell.json");
            File.WriteAllText(settings, "{\"Theme\":\"dark\",\"AutoStartEnabled\":true,\"AutoStartMinimizeToTray\":true}");
            Process p = StartIsolated(settings, autostartArg: true);
            try
            {
                Thread.Sleep(3000);
                p.Refresh();
                Assert.False(p.HasExited, "自启驻留托盘模式下进程不应退出");
                Assert.Null(VisibleMainWindow(null, p.Id));

                                ClickTrayWithMouse(null!, p.Id, rightClick: false);
                Window? wv = null; Assert.True(WaitUntil(() => (wv = VisibleMainWindow(null, p.Id)) != null, TimeSpan.FromSeconds(10))); Window w = wv!;
                Click(w, "Launcher_ExitButton");
                Assert.True(WaitUntil(() => { p.Refresh(); return p.HasExited; }, TimeSpan.FromSeconds(10)));
                Assert.Equal(0, p.ExitCode);
            }
            finally { KillQuiet(p); }
        }
        finally { TryDeleteDir(dir); }
    }

    [Fact]
    public void 托盘_手动启动或未开启开关的自启启动均正常显示主窗()
    {
        string dir = MakeTempDir("tray-show");
        try
        {
            // 1. Manual start with option ON -> still shows main window
            string s1 = Path.Combine(dir, "s1.json");
            File.WriteAllText(s1, "{\"Theme\":\"dark\",\"AutoStartMinimizeToTray\":true}");
            Process p1 = StartIsolated(s1, autostartArg: false);
            try
            {
                                Assert.True(WaitUntil(() => VisibleMainWindow(null, p1.Id) != null, TimeSpan.FromSeconds(15)), "手动启动（开了最小化到托盘选项）也应正常显示主窗");
                Click(VisibleMainWindow(null, p1.Id)!, "Launcher_ExitButton");
                Assert.True(WaitUntil(() => { p1.Refresh(); return p1.HasExited; }, TimeSpan.FromSeconds(10)));
            }
            finally { KillQuiet(p1); }

            // 2. Autostart arg with option OFF -> shows main window
            string s2 = Path.Combine(dir, "s2.json");
            File.WriteAllText(s2, "{\"Theme\":\"dark\",\"AutoStartMinimizeToTray\":false}");
            Process p2 = StartIsolated(s2, autostartArg: true);
            try
            {
                                Assert.True(WaitUntil(() => VisibleMainWindow(null, p2.Id) != null, TimeSpan.FromSeconds(15)), "自启但未开启最小化到托盘选项时应正常显示主窗");
                Click(VisibleMainWindow(null, p2.Id)!, "Launcher_ExitButton");
                Assert.True(WaitUntil(() => { p2.Refresh(); return p2.HasExited; }, TimeSpan.FromSeconds(10)));
            }
            finally { KillQuiet(p2); }
        }
        finally { TryDeleteDir(dir); }
    }

    // ---- local helpers (isolated processes with DRAGONBUTLER_AUTOSTART_OFF=1) ----

    private static string MakeTempDir(string tag)
    {
        string d = Path.Combine(Path.GetTempPath(), tag + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    private static Process StartIsolated(string settingsPath, bool autostartArg)
    {
        var psi = new ProcessStartInfo(LocateAppExe(), autostartArg ? "--autostart" : "") { UseShellExecute = false };
        psi.Environment[ShellSettingsStore.PathVariable] = settingsPath;
        psi.Environment["DRAGONBUTLER_AUTOSTART_OFF"] = "1";
        return Process.Start(psi)!;
    }

    private static Window? VisibleMainWindow(Shell? shell, int pid)
    {
        var auto = SharedTrayAuto.Value;
        foreach (AutomationElement el in auto.GetDesktop().FindAllChildren())
        {
            try
            {
                if (el.Properties.ProcessId.ValueOrDefault != pid) continue;
                if ((el.Name ?? "") != "J的简单工具") continue;
                var w = el.AsWindow();
                if (!w.IsOffscreen) return w;
            }
            catch { }
        }
        return null;
    }

    private static readonly Lazy<FlaUI.UIA3.UIA3Automation> SharedTrayAuto = new(() => new FlaUI.UIA3.UIA3Automation());

    private static Window WaitVisible(Shell shell, int pid)
    {
        Window? w = null;
        WaitUntil(() => (w = VisibleMainWindow(shell, pid)) != null, TimeSpan.FromSeconds(10));
        return w ?? throw new InvalidOperationException("主窗未显示");
    }

    private static List<AutomationElement> TrayButtonsIn(AutomationElement root)
    {
        var list = new List<AutomationElement>();
        try
        {
            foreach (var b in root.FindAllDescendants(cf => cf.ByControlType(ControlType.Button)))
            {
                try
                {
                    if ((b.ClassName ?? "").StartsWith("SystemTray", StringComparison.Ordinal) && (b.Name ?? "") == "J的简单工具")
                        if (b.BoundingRectangle.Width > 0) list.Add(b);
                }
                catch { }
            }
        }
        catch { }
        return list;
    }

    private static List<AutomationElement> TrayContainers()
    {
        var list = new List<AutomationElement>();
        foreach (IntPtr h in new[] { FindWindow("Shell_TrayWnd", null), FindWindow("NotifyOverflow", null) })
            if (h != IntPtr.Zero) { try { list.Add(SharedTrayAuto.Value.FromHandle(h)!); } catch { } }
        foreach (AutomationElement top in SharedTrayAuto.Value.GetDesktop().FindAllChildren())
        {
            try
            {
                string c = top.ClassName ?? "";
                if (c.Contains("Xaml") || c.Contains("Island") || c.Contains("Overflow") || c.Contains("Popup")) list.Add(top);
            }
            catch { }
        }
        return list;
    }

    private static AutomationElement? FindTrayButtonUi()
    {
        for (int i = 0; i < 4; i++)
        {
            foreach (var c in TrayContainers()) { var f = TrayButtonsIn(c); if (f.Count > 0) return f[0]; }
            // Click chevron to open overflow flyout (only if no flyout icon visible below taskbar)
            bool flyoutOpen = false;
            foreach (var c in TrayContainers())
                foreach (var b in c.FindAllDescendants(cf => cf.ByControlType(ControlType.Button)))
                    try { var r = b.BoundingRectangle; if (r.Top > 800 && r.Bottom < 1025) { flyoutOpen = true; break; } } catch { }
            if (!flyoutOpen)
            {
                IntPtr tray = FindWindow("Shell_TrayWnd", null);
                if (tray != IntPtr.Zero)
                {
                    foreach (var b in SharedTrayAuto.Value.FromHandle(tray)!.FindAllDescendants(cf => cf.ByControlType(ControlType.Button)))
                        try { if ((b.Name ?? "").Contains("隐藏的图标")) { RealMouseClick(b.BoundingRectangle.X + b.BoundingRectangle.Width / 2, b.BoundingRectangle.Y + b.BoundingRectangle.Height / 2, false); break; } } catch { }
                }
            }
            Thread.Sleep(800);
        }
        return null;
    }

    private static void RealMouseClick(int x, int y, bool right)
    {
        SetCursorPos(x, y);
        Thread.Sleep(120);
        if (right)
        {
            mouse_event(0x0008, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(40);
            mouse_event(0x0010, 0, 0, 0, UIntPtr.Zero);
        }
        else
        {
            mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(40);
            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        }
        Thread.Sleep(600);
    }

    private static void ClickTrayWithMouse(Shell shell, int pid, bool rightClick)
    {
        AutomationElement? btn = FindTrayButtonUi();
        Assert.NotNull(btn);
        var r = btn!.BoundingRectangle;
        RealMouseClick(r.X + r.Width / 2, r.Y + r.Height / 2, rightClick);
    }

    private static bool OpenTrayMenu(Shell shell, int pid)
    {
        for (int i = 0; i < 3; i++)
        {
            ClickTrayWithMouse(shell, pid, rightClick: true);
            if (MenuNamesFor(pid).Count > 0) return true;
            Thread.Sleep(400);
        }
        return MenuNamesFor(pid).Count > 0;
    }

    private static List<string> MenuNamesFor(int pid)
    {
        var names = new List<string>();
        foreach (AutomationElement top in SharedTrayAuto.Value.GetDesktop().FindAllChildren())
        {
            try
            {
                if (top.Properties.ProcessId.ValueOrDefault != pid) continue;
                string cls = top.ClassName ?? "";
                if (cls != "#32768" && !cls.StartsWith("WindowsForms10.Window", StringComparison.Ordinal)) continue;
                foreach (var m in top.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem)))
                    names.Add(m.Name ?? "");
            }
            catch { }
        }
        return names;
    }

    private static bool ClickMenuItemFor(int pid, string exactName)
    {
        foreach (AutomationElement top in SharedTrayAuto.Value.GetDesktop().FindAllChildren())
        {
            try
            {
                if (top.Properties.ProcessId.ValueOrDefault != pid) continue;
                foreach (var m in top.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem)))
                {
                    if ((m.Name ?? "") == exactName)
                    {
                        if (m.Patterns.Invoke.PatternOrDefault != null) m.Patterns.Invoke.Pattern.Invoke();
                        else m.Click();
                        Thread.Sleep(600);
                        return true;
                    }
                }
            }
            catch { }
        }
        return false;
    }

    private static void KillQuiet(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
    }

    private static void TryDeleteDir(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }
}
