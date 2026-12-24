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
/// 启动器里与「一条龙运行时静音」有关的那部分。
///
/// <para>
/// 单独一个 partial 文件的理由同 <c>MainWindow.Schedule.cs</c>：那个文件已经贴着
/// 20 KB 的闸门上限，而静音这一块自成一段。
/// </para>
///
/// <para>
/// 时序是这一档最容易做坏的地方，写在 <see cref="CardDragonMuteHooks"/> 与
/// <see cref="OnBgiChanged"/> 里：<b>开跑前静音</b>、<b>判定落定那一刻先恢复声音、
/// 再让关机倒计时去挂</b>。顺序反了，用户在 60 秒里点取消就会遇到「关机取消了，
/// 但声音还没回来」。
/// </para>
/// </summary>
public partial class MainWindow
{

    /// <summary>静音这件事的执行者。整窗生命周期内只建一次。</summary>
    private MuteRunner? _mute;

    /// <summary>静音那一块的刷新回调。窗口重建时会换成新的。</summary>
    private Action? _muteRefresh;

    /// <summary>静音这一档的磁盘流水账路径（自检脚本要读它）。</summary>
    internal static string MuteLogPath => MuteGuard.LogPath();

    /// <summary>拿到（必要时建出）静音执行者。</summary>
    private MuteRunner EnsureMute()
    {
        if (_mute != null) return _mute;

        _mute = new MuteRunner(_store);
        _mute.Changed += () => _muteRefresh?.Invoke();
        return _mute;
    }

    /// <summary>
    /// 开跑那一刻：先静音，再真正启动。
    ///
    /// <para>
    /// 静音失败不拦开跑——用户要的是跑一条龙，不是静音。
    /// 失败原因会写进界面上那一行，让他知道这次没静下来。
    /// </para>
    /// </summary>
    private string? MuteBeforeRun(string reason)
    {
        MuteRunner mute = EnsureMute();
        string? problem = mute.OnRunStarted(reason);
        _muteLastProblem = problem ?? "";
        return problem;
    }

    /// <summary>最近一次静音没成功的原因，界面直接显示。</summary>
    private string _muteLastProblem = "";

    /// <summary>
    /// 一趟结束时：先把声音恢复回来，再让别的事情（关机倒计时）继续。
    ///
    /// <para>
    /// 顺序不许换。关机倒计时一旦挂上，60 秒之后电脑就没了；
    /// 用户在那一分钟里点取消，听到的必须是已经回来的声音。
    /// </para>
    ///
    /// <para>
    /// 没判定也要能恢复：开跑失败（进程没起来）那种情况根本不会有 verdict，
    /// 而那时候声音已经被我们关掉了——不还回去，用户就是「点了开始、
    /// 看到没能启动、然后电脑没声音了」。
    /// </para>
    /// </summary>
    private void RestoreAfterRun()
    {
        if (_mute == null || !_mute.IsMuted) return;

        RunVerdict? verdict = _bgi?.Supervisor.Verdict;
        if (verdict != null)
        {
            _mute.OnRunEnded(verdict.Phase);
        }
        else if (_bgi?.IsRunning != true)
        {
            // 没有判定、也没有在跑：说明这一趟压根没起来。
            _mute.OnRunEnded(RunPhase.Stopped);
        }
        else
        {
            return;
        }

        _muteLastProblem = "";
    }
}
