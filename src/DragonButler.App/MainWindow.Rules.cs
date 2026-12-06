using System;
using DragonButler.Core;
using DragonButler.App.M1;
using DragonButler.Core.M1;
using DragonButler.Core.M2;

namespace DragonButler.App;

/// <summary>
/// 规则引擎在界面这一侧的接线（v2 / M2 第一阶段）。
///
/// <para>
/// 这一版只迁移「定时一条龙」这一条：定时到点 → 引擎 → 动作「开跑一条龙」→
/// 原来的 <see cref="StartDragonBySchedule"/>。老的那条路一行没删，
/// 引擎只是在它前面加了一层查表。
/// </para>
///
/// <para>
/// 独立成一个文件，理由同 <c>MainWindow.Mute.cs</c>：主文件已经接近 20 KB 的闸门上限。
/// </para>
/// </summary>
public partial class MainWindow
{
    /// <summary>规则引擎。整窗只建一次，切卡回来还接着用。</summary>
    private RuleEngine? _rules;

    /// <summary>取（必要时建出）规则引擎，并把留痕接到定时那张卡的记录区。</summary>
    private RuleEngine EnsureRules()
    {
        if (_rules != null) return _rules;

        _rules = new RuleEngine(new WindowRuleExecutor(this));
        // v2 / M2：动作里有「开跑一条龙」，它最后会碰控件。引擎在后台线程上跑，
        // 直接调就会撞上 WPF 的跨线程检查——异常被吞掉，用户看到的是记录区一直空着，
        // 而其实已经跑起来了。所以把执行这一段交回界面线程。
        _rules.Dispatch = work => Dispatcher.BeginInvoke(work);

        // 执行前先问「这会儿能跑吗」。这一句必须存在：定时那条规则的动作是开跑，
        // 而开跑要先静音、关屏。如果等第一个动作做完才发现「上一趟还在跑」，
        // 用户会看到声音关了、屏黑了，却什么都没跑起来。
        _rules.Precondition = _ =>
            _bgi?.IsRunning == true ? "上一趟还在跑，这一轮跳过。" : null;

        _rules.Recorded += record =>
        {
            // 留痕进定时那张卡原有的记录区（最多 5 条，和以前「到点了…」那些行挨着）。
            SchedulePanel.Note(record.ToLine());

            // v2 / S1：真跑过就记一笔，排班表上「今天 02:00 跑过」读的就是它。
            //
            // 必须落盘。引擎那边写不了（设置是每拍从文件读的，写在对象上下一拍就没了），
            // 所以在这里补：读一遍设置、标上时间、存回去。
            // 前提条件拦下的不算——那时一个动作都没做，记成「跑过」就是骗人。
            if (record.Started) RememberFired(record.RuleId, record.At);

            _scheduleRefresh?.Invoke();
            _scheduleBoardRefresh?.Invoke();
        };

        return _rules;
    }

    /// <summary>
    /// 把「这条规则刚跑过」写进设置文件。
    ///
    /// <para>
    /// 单独一段而不是塞在事件处理里：写盘失败（磁盘满、文件被占）时只该少一行标记，
    /// 不该让整个留痕链断掉，所以整段吞掉异常并记一条日志。
    /// </para>
    /// </summary>
    private void RememberFired(string ruleId, DateTimeOffset at)
    {
        if (string.IsNullOrEmpty(ruleId)) return;

        try
        {
            ShellSettings settings = _store.Load();
            RuleSeed.Normalize(settings);
            RuleDefinition? rule = SchedulePlan.Find(settings.Rules, ruleId);
            if (rule == null) return;

            SchedulePlan.MarkFired(rule, at);
            _store.Save(settings);
        }
        catch (Exception ex)
        {
            UiDiagnostics.Trace("排班表：记「今天跑过」失败 " + ex.Message);
        }
    }

    /// <summary>
    /// 到点：只让规则引擎跑**这一条**。
    ///
    /// <para>
    /// 注意这里是「这一条」而不是「这一刻所有到点的」。班次表逐条交出来，
    /// 一次只放一条进去，理由是同一条链上还有「上一趟还在跑就跳过」的判断——
    /// 三条一起放进去，第二条必然被判成忙、留一行「跳过」，而其实它只是排在后面。
    /// </para>
    ///
    /// <para>
    /// 传进来的是标识而不是规则对象：班次表里的那份是上一次排期时读的，
    /// 用户可能刚把它删了或者关掉。以设置文件里那一份为准。
    /// </para>
    /// </summary>
    private void FireScheduleRules(string ruleId)
    {
        ShellSettings settings = _store.Load();
        RuleSeed.Normalize(settings);

        RuleDefinition? rule = SchedulePlan.Find(settings.Rules, ruleId);
        if (rule == null || !rule.Enabled) return;

        RuleEngine engine = EnsureRules();
        engine.Rules = new List<RuleDefinition> { rule };
        engine.Fire(RuleTriggerKind.AtTime, DateTimeOffset.Now);
    }

    /// <summary>
    /// 一趟结束时：把「跑完了」这件事交给规则引擎。
    ///
    /// <para>
    /// 调用点必须是在「亮屏 → 恢复声音」之后——用户点取消关机时，
    /// 屏幕和声音都已经是回来的状态。
    /// </para>
    ///
    /// <para>
    /// v2 / M2-2：这是「跑完之后该干什么」的唯一入口。以前还有一条
    /// <c>ShutdownRunner.NoteRun</c> 自己判该不该关，现在它不再自己判，
    /// 只负责把引擎要的倒计时开起来。
    /// </para>
    /// </summary>
    private void FireRunFinishedRules()
    {
        RunVerdict? verdict = _bgi?.Supervisor.Verdict;
        if (verdict == null) return;

        ShellSettings settings = _store.Load();
        RuleSeed.Normalize(settings);

        RuleEngine engine = EnsureRules();
        engine.Rules = settings.Rules;

        // 同一趟只交一次。verdict 是不可变对象，引用相等就够——
        // 每一拍都调这里，没有这道闸门会反复触发。
        if (ReferenceEquals(_lastFiredVerdict, verdict)) return;
        _lastFiredVerdict = verdict;

        engine.Fire(RuleTriggerKind.RunFinished, DateTimeOffset.Now, verdict);
    }

    /// <summary>已经交给过引擎的那一条判定，避免同一趟反复触发。</summary>
    private RunVerdict? _lastFiredVerdict;

    /// <summary>
    /// 规则动作的执行者。所有副作用都从这里出去，引擎本身不认识窗口和进程。
    /// </summary>
    private sealed class WindowRuleExecutor : IRuleActionExecutor
    {
        private readonly MainWindow _owner;

        public WindowRuleExecutor(MainWindow owner) => _owner = owner;

        public string? Execute(RuleActionKind kind, RuleActionContext context)
        {
            switch (kind)
            {
                case RuleActionKind.StartRun:
                    // 定时那一条走「定时开跑」；别的触发（将来手动 / 一条龙结束）
                    // 走普通开跑，留痕里不会写「定时触发」这种不对的话。
                    //
                    // v2 / S1：内置那条不传名字，让它照旧写「每天 02:00」；
                    // 排班表里自己加的班次传名字，否则三条都写「每天 02:00」，
                    // 用户看不出是哪一条开的。
                    return context.Trigger == RuleTriggerKind.AtTime
                        ? _owner.StartDragonBySchedule(
                            string.Equals(context.RuleId, RuleSeed.DailyRunId, StringComparison.OrdinalIgnoreCase)
                                ? null
                                : context.RuleName)
                        : _owner.StartDragonByManualRule();

                case RuleActionKind.Mute:
                    // 静音的「还原」不挂在动作后面，而是跟着这一趟跑的生命周期：
                    // 跑完 / 失败 / 手动停 / 没起来，四条路都会走到 RestoreAfterRun。
                    // 所以这里只管关，不管还。
                    return _owner.MuteBeforeRun($"规则触发「{context.RuleName}」");

                case RuleActionKind.ScreenOff:
                    return _owner.ScreenBeforeRunRule($"规则触发「{context.RuleName}」");

                case RuleActionKind.Shutdown:
                    if (context.Verdict == null)
                    {
                        // 关机要按结局说人话（跑完了 / 失败了 / 你手动停了）。
                        // 没有这一趟的判定，就不知道该说哪一句。
                        return "「关机」只接在「一条龙结束」后面：这次触发没有刚跑完的一趟，不知道该按什么结局说。";
                    }

                    return _owner.StartShutdownCountdown(context.Verdict, context.RuleName);

                default:
                    return "不认识的动作。";
            }
        }
    }
}
