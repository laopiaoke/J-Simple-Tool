using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using DragonButler.App.M1;
using DragonButler.Core;
using DragonButler.Core.M1;
using DragonButler.Core.M2;

namespace DragonButler.App;

/// <summary>
/// 启动器里与「凯瑟琳值勤表」（定时与排班）有关的那部分。
///
/// <para>
/// 从 <c>MainWindow.xaml.cs</c> 拆出来：那个文件已经接近 20 KB 的闸门上限，
/// 而排班这一块自成一段，放在一起看反而更难找。
/// </para>
/// </summary>
public partial class MainWindow
{
    /// <summary>定时的表。整窗生命周期内只建一次，切卡回来还接着算。</summary>
    private ScheduleRunner? _schedule;

    /// <summary>定时那一块的刷新回调。窗口重建时会换成新的。</summary>
    private Action? _scheduleRefresh;

    /// <summary>排班表那一块的刷新。和 _scheduleRefresh 分开：上面那块和下面那张表各自重画。</summary>
    private Action? _scheduleBoardRefresh;

    /// <summary>一条龙窗里那行只读的「下一次：××」的刷新。两个窗口各刷各的。</summary>
    private Action? _nextShiftRefresh;

    /// <summary>一条龙真跑的运行对象。整窗生命周期内只建一次，切卡回来还留着上一趟的记录。</summary>
    private BgiRunSession? _bgi;

    /// <summary>当前那条一条龙面板的刷新回调。窗口重建时会换成新的。</summary>
    private Action? _bgiRefresh;

    /// <summary>
    /// 一条龙那张卡用的「卡住」阈值：读设置里那一项（默认 10 分钟）。
    ///
    /// <para>
    /// 环境变量 <c>DRAGONBUTLER_DRAGON_THRESHOLD_SECONDS</c> 是联调钩子，能让「卡住」秒级触发；
    /// 用户面这一项走设置，最小 1 分钟，免得手滑成 0 之后一直在喊。
    /// </para>
    ///
    /// <para>
    /// 这段原来住在已删掉的「真机」卡里。搬到这儿是因为它现在唯一的调用方是一条龙——
    /// 阈值是「这条一条龙多久算卡」，跟「盯哪个进程」没关系。
    /// </para>
    /// </summary>
    private TimeSpan DragonThreshold(ShellSettings settings)
    {
        string? raw = Environment.GetEnvironmentVariable("DRAGONBUTLER_DRAGON_THRESHOLD_SECONDS");
        if (!string.IsNullOrWhiteSpace(raw)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            && seconds > 0)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return TimeSpan.FromMinutes(ShellSettings.ClampNoProgressMinutes(settings.NoProgressMinutes));
    }

    /// <summary>
    /// 「一条龙」这张卡：真的把 BetterGI 开起来跑一趟。
    ///
    /// <para>
    /// v2 / B2：定时那一块搬走了，独立成「凯瑟琳值勤表」卡。这里只留一行只读的
    /// 「下一次：××」，点它跳到值勤表——想看下一次又不想翻两张卡的人有这一行就够了，
    /// 而排班表的增删改只发生在值勤表那一扇窗里，一处输入、一处留痕。
    /// </para>
    /// </summary>
    private void CardDragon_Click(object sender, RoutedEventArgs e)
    {
        _bgi ??= new BgiRunSession("一条龙", new NoChannelPushSink(), DragonThreshold(_store.Load()));
        BgiRunSession session = _bgi;

        var host = new StackPanel();
        host.Children.Add(BgiRunPanel.Build(
            session,
            () => BgiRunPlan.For(DragonConfig.Executable, DragonConfig.ConfigName, DateTimeOffset.Now),
            () =>
            {
                // v2 / M2-2：手动开跑也走 StartDragonCore。
                //
                // 原来这段 lambda 自己抄了一遍「撤倒计时 → 静音 → 关屏 → StartWith」，
                // 唯一的差别是它不看 StartWith 的返回值。代价是：路径填错、BGI 不在了、
                // 端口被占——任何一种「没能启动」都会留下静音和黑屏没人还，
                // 用户看到的是「点了开始、说没能启动、声音却没了」。
                // 顺序和留痕都只有一份实现，才不会有第二种行为。
                StartDragonCore("手动开跑");
                return session;
            },
            () => session.Stop("用户点了停下"),
            out _bgiRefresh));

        host.Children.Add(BuildNextShiftLine());
        host.Children.Add(BuildShutdownSection());

        // v2 / R4：静音那一块排在关机下面。理由：关机是最后一道，静音属于「跑的时候怎么待着」，
        // 由近及远——先看这次跑成什么样，再看要不要静音，最后才是关机。
        host.Children.Add(BuildMuteSection());

        // v2 / R5：关屏紧挨着静音。两块都是「跑的时候怎么待着」，而且恢复时是连着的两步。
        host.Children.Add(BuildScreenSection());

        session.Changed -= OnBgiChanged;
        session.Changed += OnBgiChanged;

        EnsureSchedule();

        // 上一趟跑完、倒计时还在走的时候，用户重开这张卡就该看到还在走的那几十秒，
        // 而不是一片空白——这一步由上面的 BuildShutdownSection 读执行者当前状态完成。
        // v2 / M2-2：「该不该关」不在这里判，判在规则引擎。

        _manager!.Open(
            "dragon",
            "一条龙",
            host,
            "真的把 BetterGI 开起来跑这条配置。认日志里那一行「一条龙和配置组任务结束」为跑完。");
    }

    /// <summary>
    /// 「凯瑟琳值勤表」这张卡：几点开跑、几点收工，都在这扇窗里排。
    ///
    /// <para>
    /// v2 / B2：这一块原来挂在一条龙窗里。搬出来的理由不是「一卡一窗」的形式洁癖，
    /// 而是排班这件事本身就跨着好几件事（开跑、关机、以后还会更多的动作），
    /// 塞在「这一趟跑得怎么样」的窗口下面，用户要排一次班得先看一堆跟排班无关的读数。
    /// </para>
    ///
    /// <para>
    /// 开跑链路一个字没动：<see cref="StartDragonCore"/> 与 <c>_bgi</c> 仍是唯一入口，
    /// 这一扇窗只是把「什么时候该跑」交出去，跑还是那一趟跑。
    /// </para>
    /// </summary>
    private void CardShift_Click(object sender, RoutedEventArgs e)
    {
        EnsureSchedule();

        var host = new StackPanel();
        host.Children.Add(BuildScheduleSection());

        _manager!.Open(
            "shift",
            "凯瑟琳值勤表",
            host,
            "到点自己开跑，不用你爬起来按。时间按这台电脑的钟算。");
    }

    /// <summary>
    /// 一条龙窗里那行只读的「下一次：××」。
    ///
    /// <para>
    /// 只读：这里不放输入框、不放保存按钮，改时间只有值勤表一处能改。
    /// 没有排班时显示「暂无排班」，不是空白也不是整行消失——一行字忽然不见，
    /// 用户第一反应是界面坏了，而不是「我没排班」。
    /// </para>
    ///
    /// <para>
    /// 刷新各自独立：这行自己订阅 <see cref="ScheduleRunner.Changed"/>，
    /// 不去借值勤表那扇窗的刷新委托。两扇窗互相驱动的话，谁先关谁就把对方的刷新带走。
    /// </para>
    /// </summary>
    private UIElement BuildNextShiftLine()
    {
        ScheduleRunner runner = EnsureSchedule();

        var line = new Button
        {
            Style = (Style)Application.Current.FindResource("PanelButton"),
            Height = 30,
            Padding = new Thickness(12, 0, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 16, 0, 0),
            FontSize = 11.5,
            ToolTip = "点一下打开凯瑟琳值勤表，在那儿排班。",
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(line, "Dragon_NextShift");

        // 这里故意不设 AutomationProperties.Name：设了就把按钮的可读名钉死成一句话，
        // 屏幕阅读器和 UIA 都读不到上面那行「下一次：…」，自动测试也没法验内容。
        // Button 的 Name 默认取 Content，正好是用户看到的那句话。
        line.Click += (_, _) => CardShift_Click(this, new RoutedEventArgs());

        var refresh = new Action(() =>
        {
            // 没有排班时明确写「暂无排班」。DescribeNext 在没有下一次时给的是
            // 「还没有排班。」，那句话在值勤表里当摘要合适，摆在这一行按钮上太长。
            line.Content = runner.NextAt is null ? "暂无排班" : runner.DescribeNext();
        });
        _nextShiftRefresh = refresh;

        runner.Changed -= _onScheduleChangedForNextLine;
        _onScheduleChangedForNextLine = () => _nextShiftRefresh?.Invoke();
        runner.Changed += _onScheduleChangedForNextLine;

        refresh();
        return line;
    }

    /// <summary>这行「下一次」自己的订阅。存成字段是为了重复开卡时不叠加订阅者。</summary>
    private Action? _onScheduleChangedForNextLine;

    private void OnBgiChanged()
    {
        _bgiRefresh?.Invoke();

        // 每一拍都问一句「这一趟结束了吗」。判定刚落定的那一刻就靠这里
        // 把倒计时挂上去——不能等到下一拍，那样用户会先看到一个静止的「已完成」。
        //
        // v2 / R4：顺序是「先恢复声音，再挂关机倒计时」。反过来的话，用户在
        // 60 秒反悔期里点取消，会遇到「关机取消了，但声音还没回来」。
        //
        // v2 / R5：亮屏再往前一步。完整顺序是「亮屏 → 恢复声音 → 挂关机倒计时」，
        // 任务书点名了这一条：倒计时里点取消时，屏幕和声音都必须是已经回来的。
        if (_bgi?.Supervisor.IsDecided == true)
        {
            RestoreScreenAfterRun();
            RestoreAfterRun();

            // v2 / M2-2：「跑完之后该干什么」只由规则引擎一处说了算。
            // 亮屏和恢复音量必须排在它前面——用户点取消关机时，
            // 屏幕和声音都该已经是回来的状态。
            FireRunFinishedRules();
        }
        else
        {
            // 每一拍顺手问一次「用户是不是自己把屏幕碰亮了」。系统不会为这件事
            // 发任何事件，只能靠轮询；不轮的话横条会一直写着「黑屏中」，
            // 而屏幕其实早就亮了——那是界面在说谎。
            _screen?.Pulse();
        }
    }

    /// <summary>
    /// 拿到（必要时建出）定时器，并把「到点开跑」这条链接上。
    ///
    /// <para>
    /// 到点做的事和手动点「开始跑」走的是同一个入口 <see cref="StartDragonBySchedule"/>，
    /// 区别只有一条：留痕里多一行「定时触发」。两套流程会长出两种行为，
    /// 而这正是定时功能最容易被做坏的地方。
    /// </para>
    /// </summary>
    private ScheduleRunner EnsureSchedule()
    {
        if (_schedule != null) return _schedule;

        _schedule = new ScheduleRunner(_store);

        // 到点那一刻「忙不忙」问的是真事：上一趟还在跑就不许再开一趟，
        // 两趟同时开会在同一台判定机上互相覆盖留痕。
        _schedule.BusyCheck = () => _bgi?.IsRunning == true;

        // v2 / U0：忙的时候问一句「跳过还是继续」，答案进留痕。
        // 以前是默默跳过——用户第二天只看到「跳过」，不知道当时能不能选。
        _schedule.BusyAsk = AskBusyAtDue;

        // v2 / M2：到点不再直接开跑，先问规则表「这个点该做什么」。
        // v2 / S1：班次表逐条交出来，一次只让引擎跑那一条（见 FireScheduleRules）。
        _schedule.Fire += rule => FireScheduleRules(rule.Id);

        _schedule.Skipped += message =>
        {
            SchedulePanel.Note(message);
            _scheduleRefresh?.Invoke();
        };

        _schedule.Changed += () => _scheduleRefresh?.Invoke();
        _schedule.Start();

        return _schedule;
    }

    /// <summary>
    /// 定时到点，开一趟。
    ///
    /// <para>
    /// 这里不新建运行对象：如果用户之前手动跑过，那一份留痕应该被新的一趟覆盖而不是
    /// 换成另一个对象——否则界面上会同时存在两条时间线。
    /// </para>
    ///
    /// <para>
    /// v2 / S1：<paramref name="ruleName"/> 是排班表上那一条的名字。以前这里写死
    /// 「每天 02:00」，自定义班次（03:30 关机）到点开跑也这么写，用户就分不清
    /// 是哪一条干的。留痕要能指认到底是谁。
    /// </para>
    /// </summary>
    private string? StartDragonBySchedule(string? ruleName = null)
    {
        string slot = DailySchedule.Format(_schedule!.Schedule.Time);
        string note = string.IsNullOrWhiteSpace(ruleName)
            ? $"定时触发：每天 {slot}"
            : $"定时触发：{ruleName}";
        return StartDragonCore(note);
    }

    /// <summary>规则表里不是「到点」的那些触发要开跑时走这里（本条规则手动执行一次）。</summary>
    private string? StartDragonByManualRule() => StartDragonCore("规则触发：手动执行");

    /// <summary>
    /// 真正把这一趟开起来。手动、定时、规则表三条路最后都落到这里。
    ///
    /// <para>
    /// 三处共用一个入口是有意的：静音和关屏的先后、失败之后要不要还回去、
    /// 留痕写在哪一行——这些顺序只要抄一遍就会长出第二种行为。
    /// </para>
    /// </summary>
    private string? StartDragonCore(string note)
    {
        DateTimeOffset now = DateTimeOffset.Now;
        _bgi ??= new BgiRunSession("一条龙", new NoChannelPushSink(), DragonThreshold(_store.Load()));

        // 留痕那张卡是「定时启动」的，所以定时那几路开头写「到点了」；手动开跑
        // 借用同一段代码，但说「开跑了」——不然用户手动点一下，记录里写「到点了」，
        // 会让他以为程序自己在动。
        bool scheduled = note.StartsWith("定时触发", StringComparison.Ordinal);

        if (_bgi.IsRunning)
        {
            // 记完必须重画。这里以前直接 return，于是那句话留在了内存里，
            // 界面上还是「还没有记录」——用户看到的和程序知道的不是一回事。
            SchedulePanel.Note(scheduled ? "到点了，但上一趟还在跑，这一轮跳过。" : "上一趟还在跑，这一轮跳过。");
            _scheduleRefresh?.Invoke();
            return "上一趟还在跑，这一轮跳过。";
        }

        BgiRunPlan plan = BgiRunPlan.For(DragonConfig.Executable, DragonConfig.ConfigName, now);

        // v2 / R3：开跑之前先把上一轮没走完的关机倒计时撤掉。不加这一句，
        // 用户点完「开始跑」还可能被上次排的关机打断——那正是「我刚说继续，它却说你该睡了」。
        AbortShutdownIfRunning();

        // v2 / R4：先静音再启动。反过来的话，BGI 启动那两三秒的声音会漏出来，
        // 而那时候正是最吵的一段。
        string? muteProblem = MuteBeforeRun(note);

        // v2 / R5：声音关掉之后再关屏。屏幕一黑用户就看不清界面，所以放在最后。
        string? screenProblem = ScreenBeforeRun(note);

        bool ok = _bgi.StartWith(plan, now, note);
        if (!ok)
        {
            // 静音成功了但没能跑起来：立刻把声音还回去，否则用户点了开始、
            // 看到「没能启动」，声音却没了——他会以为程序把电脑搞坏了。
            // 屏幕同理，而且它的顺序在前。
            RestoreScreenAfterRun();
            RestoreAfterRun();
        }

        SchedulePanel.Note(ok
            ? (scheduled ? $"到点了，已经开始跑（{note}）。" : $"开跑了（{note}）。")
            : (scheduled
                ? $"到点了，但没能开起来：{_bgi.StartError ?? "原因见窗口里那一行"}。"
                : $"没能开起来：{_bgi.StartError ?? "原因见窗口里那一行"}。"));

        _bgiRefresh?.Invoke();
        _scheduleRefresh?.Invoke();

        // v2 / M2：返回给规则引擎看。null = 开跑了；非空 = 没能开跑的那句原因。
        // 不写成 bool，是因为留痕要的是「为什么没跑」而不是「没跑」。
        if (!ok) return _bgi.StartError ?? "没能开起来，原因见窗口里那一行";

        // 开跑成功但静音/关屏没做成，也要如实进留痕——但不算「开跑失败」，
        // 因为用户要的是跑，静音是附加项。
        if (muteProblem != null || screenProblem != null)
        {
            var parts = new List<string>();
            if (muteProblem != null) parts.Add("静音没做成：" + muteProblem);
            if (screenProblem != null) parts.Add("关屏没做成：" + screenProblem);
            return string.Join("；", parts);
        }

        return null;
    }

    /// <summary>
    /// 到点了但上一趟还在跑：弹一句问用户，答案原样交给
    /// <see cref="BusyAtDue"/> 判定。
    ///
    /// <para>
    /// 从 <see cref="EnsureSchedule"/> 里拆出来，只因为那一段已经写了不少注释，
    /// 再塞逻辑进去会看不清「哪句是判定、哪句是弹框」。
    /// </para>
    /// </summary>
    private static bool? AskBusyAtDue(string question) => BusyAsk.Ask(question);

    /// <summary>造出「定时启动」那一块，并把它接进值勤表那扇窗的刷新链。</summary>
    private UIElement BuildScheduleSection()
    {
        ScheduleRunner runner = EnsureSchedule();
        UIElement section = SchedulePanel.Build(runner, out Action refresh);

        // v2 / B2：这里不再顺手重画一条龙窗。
        //
        // 以前两扇窗是同一扇，重画一处等于重画另一处；现在分开之后如果还串着，
        // 关掉值勤表再开一条龙，_scheduleRefresh 就指向一份已经不在屏幕上的控件，
        // 刷的是空气。两个窗口各刷各的，跨窗口的联动只走下面那条 runner.Changed。
        _scheduleRefresh = refresh;
        return WrapScheduleSections(section, runner);
    }

    /// <summary>
    /// 把「每天几点跑」和下面的排班表叠成一个块。
    ///
    /// <para>
    /// 两块分开写但放在一起：上面的只管内置那一条的时间，下面的列出整张表。
    /// 用户看的时候是一件事——「我今晚都排了什么」，所以给一个刷新的出口。
    /// </para>
    /// </summary>
    private UIElement WrapScheduleSections(UIElement top, ScheduleRunner runner)
    {
        var host = new StackPanel();
        host.Children.Add(top);

        UIElement board = ScheduleBoard.Build(runner, _store, out Action boardRefresh);

        // 两处刷新要合并，不能互相覆盖：上面那块重画时不带下面，下面那块重画时不带上面，
        // 各自都会留下陈旧的一行。先取旧的，再串上新的。
        Action? previousRefresh = _scheduleBoardRefresh;
        _scheduleBoardRefresh = () =>
        {
            boardRefresh();
            previousRefresh?.Invoke();
        };

        host.Children.Add(board);
        return host;
    }
}
