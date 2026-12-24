using System;
using System.IO;
using DragonButler.App.M1;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// 关机倒计时的后台接线（UI 在 MainWindow.FinishRows.cs 首页「跑完收尾」卡）。
/// 顺序铁律：结束时先亮屏、再放声音、再挂倒计时——由 OnBgiChanged 保证。
/// </summary>
public partial class MainWindow
{
    private ShutdownRunner? _shutdown;
    private Action? _shutdownRefresh;

    internal static string ShutdownLogPath => ShutdownJournal.ResolvePath();

    private ShutdownRunner EnsureShutdown()
    {
        if (_shutdown != null) return _shutdown;
        _shutdown = new ShutdownRunner(_store);
        _shutdown.Changed += () => _shutdownRefresh?.Invoke();
        return _shutdown;
    }

    private string? StartShutdownCountdown(RunVerdict verdict, string ruleName)
    {
        ShutdownRunner runner = EnsureShutdown();
        string? problem = runner.StartCountdown(verdict.Phase, verdict.Reason);
        if (problem == null)
        {
            JournalShutdown(ruleName, verdict);
            return null;
        }
        return problem;
    }

    private static void JournalShutdown(string ruleName, RunVerdict verdict)
    {
        try
        {
            ShutdownJournal.Write("规则触发关机", $"「{ruleName}」｜{verdict.Phase}｜{verdict.Reason}");
        }
        catch (IOException)
        {
            // 倒计时结束时 ShutdownRunner.Fire 还会写正式记录。
        }
    }

    private void AbortShutdownIfRunning() => EnsureShutdown().AbortIfRunning();
}
