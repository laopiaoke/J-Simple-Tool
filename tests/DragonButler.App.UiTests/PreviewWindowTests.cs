using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using DragonButler.Core;
using DragonButler.Core.M2;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using Xunit;

namespace DragonButler.App.UiTests;

/// <summary>
/// 界面风格样稿（v2 / U0）。
///
/// <para>
/// 这一轮交付的是四套可切换的样稿，所以测试要盯住三件容易假绿的事：
/// 四套风格都真能开出来、排班表里显示的是<em>真设置文件里的行</em>而不是写死的假数据、
/// 点开关只改内存不落盘（用户为了比较风格点来点去，不该把设置改坏）。
/// </para>
///
/// <para>
/// 颜色到底变没变，UIA 看不见；那条用截图后读像素来验
/// （<c>scripts/ui-preview-shots.ps1</c> 里的 <c>SWITCH ok</c>）。
/// 这里只验「切过去之后数据还在、还能接着点」，两件事互补。
/// </para>
/// </summary>
public sealed class PreviewWindowTests
{
    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(30);

    private sealed class Preview : IDisposable
    {
        private readonly Process _process;
        private readonly UIA3Automation _automation;

        private Preview(Process process, UIA3Automation automation, string settingsPath, Window window)
        {
            _process = process;
            _automation = automation;
            SettingsPath = settingsPath;
            Window = window;
        }

        internal string SettingsPath { get; }
        internal Window Window { get; }
        internal Process Process => _process;

        internal static Preview Launch(string style, string settingsPath)
        {
            var psi = new ProcessStartInfo(LocateAppExe())
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(LocateAppExe())!,
            };
            psi.ArgumentList.Add("--ui-preview");
            psi.ArgumentList.Add(style);
            psi.Environment[ShellSettingsStore.PathVariable] = settingsPath;

            // 样稿不碰注册表，但把自启关掉更稳：万一将来样稿窗里加了别的东西。
            psi.Environment["DRAGONBUTLER_AUTOSTART_OFF"] = "1";

            var process = Process.Start(psi)!;
            var automation = new UIA3Automation();

            Window? window = WaitForPreviewWindow(automation, process.Id, LaunchTimeout);
            if (window == null)
            {
                Kill(process);
                automation.Dispose();
                throw new InvalidOperationException("样稿窗口没出来");
            }

            return new Preview(process, automation, settingsPath, window);
        }

        public void Dispose()
        {
            try { _automation.Dispose(); } catch { }
            Kill(_process);
        }
    }

    /// <summary>
    /// 造一份「有两条班次」的设置：一条开着（03:30 跑一条龙），一条关着（04:00 关机）。
    /// 用真文件而不是让程序自己生成，才能证明界面上那些字是从文件读出来的。
    /// </summary>
    private static string SeedSettings()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            "dragon-butler-v2",
            "preview-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var settings = new ShellSettings
        {
            ScheduleEnabled = true,
            ScheduleTime = "03:30",
            ShutdownEnabled = true,
            ShutdownSeconds = 45,
            MuteEnabled = true,
            ScreenOffEnabled = false,
        };
        RuleSeed.Normalize(settings);

        var store = new ShellSettingsStore(path);
        store.Save(settings);
        return path;
    }

    private static AutomationElement Find(Window window, string automationId)
    {
        AutomationElement? element = FindOrNull(window, automationId);
        if (element == null)
        {
            throw new InvalidOperationException($"界面上找不到 {automationId}");
        }
        return element;
    }

    private static AutomationElement? FindOrNull(Window window, string automationId)
    {
        return window.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
    }

    [Fact]
    public void 四套风格都能开出来()
    {
        foreach (string style in new[] { "A", "B", "C", "D" })
        {
            string settings = SeedSettings();
            using var preview = Preview.Launch(style, settings);

            Assert.Equal("Preview_Window", preview.Window.Properties.AutomationId.ValueOrDefault);

            // 切换条上四个按钮一个都不能少——少一个，用户就比不了那一种。
            foreach (string id in new[]
                     {
                         "Preview_Style_Fluent",
                         "Preview_Style_DeepDark",
                         "Preview_Style_PaperCard",
                         "Preview_Style_Compact",
                     })
            {
                Find(preview.Window, id);
            }

            File.Delete(settings);
        }
    }

    [Fact]
    public void 排班表显示的是设置文件里的真数据()
    {
        string settings = SeedSettings();
        using var preview = Preview.Launch("A", settings);

        // 03:30 这个时间只在设置文件里出现，界面上有它说明数据是真读出来的。
        // 锚点挂在时间那个 TextBlock 上：Grid 是布局元素，UIA 树里没有它。
        Assert.Equal(
            "03:30",
            Find(preview.Window, "Preview_ShiftTime_daily-run").Name);

        // 摘要那句是 Core 算的，和正式界面同一个函数——两处口径不一致的 bug
        // 上一轮刚在排班表上出过一次（明明有一行却说「还没有排班」）。
        string summary = CollectText(preview.Window);
        Assert.Contains("今晚 1 个点", summary, StringComparison.Ordinal);

        // 反悔秒数也来自文件（45），不是写死的 60。
        Assert.Contains("45 秒", summary, StringComparison.Ordinal);

        File.Delete(settings);
    }

    [Fact]
    public void 切风格之后数据还在()
    {
        string settings = SeedSettings();
        using var preview = Preview.Launch("A", settings);

        AutomationElement target = Find(preview.Window, "Preview_Style_DeepDark");
        target.Patterns.Invoke.Pattern.Invoke();
        Thread.Sleep(700);

        // 切换是重画内容区，不是重建窗口：数据要还在，按钮也要还能用。
        string text = CollectText(preview.Window);
        Assert.Contains("03:30", text, StringComparison.Ordinal);
        Assert.Contains("排班表", text, StringComparison.Ordinal);
        Find(preview.Window, "Preview_Style_Compact");

        File.Delete(settings);
    }

    [Fact]
    public void 样稿里的开关只改界面不改设置文件()
    {
        string settings = SeedSettings();
        byte[] before = File.ReadAllBytes(settings);

        using var preview = Preview.Launch("A", settings);

        // 找一个当前的开关，点一下。
        AutomationElement toggle = Find(preview.Window, "Preview_Mute_Enabled");
        toggle.Patterns.Toggle.Pattern.Toggle();
        Thread.Sleep(400);

        byte[] after = File.ReadAllBytes(settings);
        Assert.Equal(Convert.ToBase64String(before), Convert.ToBase64String(after));

        File.Delete(settings);
    }

    /// <summary>把界面上所有文本拼起来。样稿里的字不多，拼起来看比逐条找稳。</summary>
    private static string CollectText(Window window)
    {
        var texts = window.FindAllDescendants()
            .Select(e => e.Name ?? string.Empty)
            .Where(s => s.Length > 0);
        return string.Join(" | ", texts);
    }

    private static Window? WaitForPreviewWindow(UIA3Automation automation, int processId, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var desktop = automation.GetDesktop();
                foreach (var child in desktop.FindAllChildren())
                {
                    if (child.Properties.ProcessId.ValueOrDefault != processId) continue;
                    if (child.Properties.AutomationId.ValueOrDefault != "Preview_Window") continue;
                    return child.AsWindow();
                }
            }
            catch { }

            Thread.Sleep(200);
        }
        return null;
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            process.WaitForExit(3000);
            process.Dispose();
        }
        catch { }
    }

    private static string LocateAppExe()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "src", "DragonButler.App", "bin");
            if (!Directory.Exists(candidate)) continue;

            string? best = Directory
                .EnumerateFiles(candidate, "JSimpleTool.exe", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (best != null) return best;
        }

        throw new FileNotFoundException("找不到 JSimpleTool.exe，先编译 App 工程");
    }
}
