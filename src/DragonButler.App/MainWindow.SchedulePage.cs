using System;
using System.Windows;
using System.Windows.Controls;
using DragonButler.App.M1;
using DragonButler.App.Theme;

namespace DragonButler.App;

/// <summary>「定时排班」页：一张合并表格搞定所有班次，不再分「定时启动」和「排班表」两块。</summary>
public partial class MainWindow
{
    private UIElement BuildSchedulePage()
    {
        var host = new StackPanel();
        ScheduleRunner runner = EnsureSchedule();
        var card = UiKit.Card(out StackPanel body, "全部班次",
            "第一行是每天固定班次，下面是你自己加的班次；滑块关掉只停这一次，时间保留。",
            techTip: "所有班次来自同一张规则表（core 的 SchedulePlan）。内置行的时间在表里直接改后点「保存时间修改」；冲突时间会在保存前拦住。");

        UIElement table = ScheduleBoard.Build(runner, _store, out Action refresh);
        body.Children.Add(table);
        host.Children.Add(card);

        _schedulePageRefresh = refresh;
        _scheduleRefresh = refresh;
        refresh();
        return host;
    }
}
