using System;

namespace DragonButler.Core.M2;

/// <summary>到点了但上一趟还在跑，最后怎么算。</summary>
public enum BusyDecision
{
    /// <summary>照开这一趟。</summary>
    Continue = 0,

    /// <summary>这一轮不跑。</summary>
    Skip = 1,
}

/// <summary>问出来的结果，外加一句要进留痕的话。</summary>
public sealed record BusyAtDueResult(BusyDecision Decision, string Note);

/// <summary>
/// 到点那一刻 BetterGI 还在跑，问不问、怎么算。
///
/// <para>
/// <b>v2 / U0 拍板：不硬拦，弹一句让用户选。</b>以前的写法是
/// <see cref="ShiftClock"/> 直接把它塞进「跳过」，一句话都不问——用户第二天
/// 看排班表只见到「跳过」，不知道当时有没有问过他，也不知道能不能选择接着跑。
/// </para>
///
/// <para>
/// 这里只放判定与文案，「弹框」留给界面层（<c>BusyAsk</c>）。这样 Core 的
/// 单测能把四种组合逐条钉住，不用起窗口。
/// </para>
///
/// <para>
/// <b>没问到人按跳过处理</b>：探针模式、窗口还没建起来、弹框被系统吃掉——
/// 这些情况都拿不到答案。那时候不能假装问过（会留假痕），也不能默默照跑
/// （两趟同时开会在同一台判定机上互相覆盖留痕）。跳过是唯一站得住的默认。
/// </para>
/// </summary>
public static class BusyAtDue
{
    /// <summary>给用户看的那一句。三个词必须都在：谁在跑、跳过、继续。</summary>
    public const string Question =
        "BetterGI 正在运行，这一轮到点了。要这次跳过，还是再开一趟继续？";

    /// <summary>
    /// <paramref name="alreadyRunning"/> 为 false 时 <paramref name="answer"/> 不参与判定。
    /// <paramref name="answer"/> 为 null 表示「没问到人」。
    /// </summary>
    public static BusyAtDueResult Resolve(bool alreadyRunning, bool? answer, string? ruleName)
    {
        string name = string.IsNullOrWhiteSpace(ruleName) ? "这一轮" : ruleName!;

        if (!alreadyRunning)
        {
            return new BusyAtDueResult(BusyDecision.Continue, $"{name}：没在跑，照常开这一趟。");
        }

        return answer switch
        {
            true => new BusyAtDueResult(
                BusyDecision.Continue,
                $"{name}：上一趟还在跑，你选择继续，又开了一趟。"),
            false => new BusyAtDueResult(
                BusyDecision.Skip,
                $"{name}：上一趟还在跑，你说这次跳过。"),
            null => new BusyAtDueResult(
                BusyDecision.Skip,
                $"{name}：上一趟还在跑，没能问到你，按跳过处理。"),
        };
    }
}
