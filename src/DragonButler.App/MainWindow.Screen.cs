using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.App.M1;
using DragonButler.Core;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>
/// 启动器里与「一条龙运行时关屏」有关的那部分。
///
/// <para>
/// 单独一个 partial 文件的理由同 <c>MainWindow.Mute.cs</c>：主文件贴着 20 KB 的
/// 闸门上限，而关屏这一块自成一段。
/// </para>
///
/// <para>
/// 时序是这一档最容易做坏的地方，而且任务书点名了顺序：
/// <b>结束 → 先亮屏 → 恢复声音 → 再挂关机倒计时</b>。
/// 万一用户在 60 秒里点取消，屏幕和声音都必须是已经回来的状态——
/// 谁也不想在「关机已取消」的提示旁边面对一块黑屏。
/// </para>
/// </summary>
public partial class MainWindow
{

    /// <summary>关屏这件事的执行者。整窗生命周期内只建一次。</summary>
    private ScreenRunner? _screen;

    /// <summary>关屏那一块的刷新回调。窗口重建时会换成新的。</summary>
    private Action? _screenRefresh;

    /// <summary>关屏这一档的磁盘流水账路径（自检脚本要读它）。</summary>
    internal static string ScreenLogPath => ScreenGuard.LogPath();

    /// <summary>最近一次关屏没成功的原因，界面直接显示。</summary>
    private string _screenLastProblem = "";

    /// <summary>拿到（必要时建出）关屏执行者。</summary>
    private ScreenRunner EnsureScreen()
    {
        if (_screen != null) return _screen;

        _screen = new ScreenRunner(_store);
        _screen.Changed += () => _screenRefresh?.Invoke();
        return _screen;
    }

    /// <summary>
    /// 开跑那一刻：先把屏幕关掉，再真正启动。
    ///
    /// <para>
    /// 关屏失败不拦开跑——用户要的是跑一条龙，不是关灯。失败原因写进界面上那一行。
    /// </para>
    /// </summary>
    private string? ScreenBeforeRun(string reason)
    {
        ScreenRunner screen = EnsureScreen();
        string? problem = screen.OnRunStarted(reason);
        _screenLastProblem = problem ?? "";
        return problem;
    }

    /// <summary>规则表里的「关屏」动作：只负责关，不负责还（还原跟着这一趟的生命周期走）。</summary>
    private string? ScreenBeforeRunRule(string reason) => ScreenBeforeRun(reason);

    /// <summary>
    /// 一趟结束时：先把屏幕点亮，再让别的事情继续。
    ///
    /// <para>
    /// 必须比 <see cref="RestoreAfterRun"/>（恢复声音）和关机倒计时都早。
    /// 只亮屏不做别的，所以这里不需要判断 verdict——屏幕黑着就要亮。
    /// </para>
    /// </summary>
    private void RestoreScreenAfterRun()
    {
        if (_screen == null || !_screen.IsBlanked) return;

        RunVerdict? verdict = _bgi?.Supervisor.Verdict;
        if (verdict != null)
        {
            _screen.OnRunEnded(verdict.Phase);
        }
        else if (_bgi?.IsRunning != true)
        {
            // 没有判定、也没有在跑：这一趟压根没起来，屏幕得还回去。
            _screen.OnRunEnded(RunPhase.Stopped);
        }
        else
        {
            return;
        }

        _screenLastProblem = "";
    }
}
