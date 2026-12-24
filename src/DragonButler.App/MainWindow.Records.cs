using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.App.M1;
using DragonButler.App.Theme;
using DragonButler.Core.M1;

namespace DragonButler.App;

/// <summary>「记录」页：把原先分散在三个窗口里的留痕、喊人记录、定时记录收在一处，方便一眼查清。</summary>
public partial class MainWindow
{
    private UIElement BuildRecordsPage()
    {
        EnsureBgiSession();
        EnsureSchedule();
        var host = new StackPanel();

        var runCard = UiKit.Card(out StackPanel runBody, "一条龙运行记录", "每次判定变化记一条，最多显示最近 20 条");
        var runList = new StackPanel();
        runBody.Children.Add(runList);
        host.Children.Add(runCard);

        var noticeCard = UiKit.Card(out StackPanel noticeBody, "喊人记录", "只有出错、卡住或按你设置提醒你时才记");
        var noticeList = new StackPanel();
        noticeBody.Children.Add(noticeList);
        host.Children.Add(noticeCard);

        var schedCard = UiKit.Card(out StackPanel schedBody, "定时与规则记录", "最近 5 条定时触发与跳过原因");
        var schedList = new StackPanel();
        schedBody.Children.Add(schedList);
        host.Children.Add(schedCard);

        void Repaint()
        {
            runList.Children.Clear();
            var records = EnsureBgiSession().Supervisor.Records;
            if (records.Count == 0) runList.Children.Add(UiKit.Hint("今天还没有跑过。点「今晚」页的「开始跑」或等定时触发后，这里会有记录。"));
            int start = Math.Max(0, records.Count - 20);
            for (int i = records.Count - 1; i >= start; i--)
            {
                RunRecord r = records[i];
                runList.Children.Add(MakeRow(r.Phase.ToString(), r.Reason, r.RecordedAt.ToString("HH:mm:ss")));
            }

            noticeList.Children.Clear();
            var notices = EnsureBgiSession().Supervisor.Notifications.Records;
            if (notices.Count == 0) noticeList.Children.Add(UiKit.Hint("还没有喊过你。出事、卡住或按设置提醒时才记。"));
            for (int i = notices.Count - 1; i >= 0; i--)
            {
                NotifyRecord n = notices[i];
                noticeList.Children.Add(MakeRow(n.Title, n.Detail, n.At.ToString("HH:mm:ss")));
            }

            schedList.Children.Clear();
            IReadOnlyList<string> notes = SchedulePanel.SnapshotNotes();
            if (notes.Count == 0) schedList.Children.Add(UiKit.Hint("还没有定时记录。到点跑过、跳过都会记在这里。"));
            foreach (string line in notes) schedList.Children.Add(UiKit.Text(line, 12.5, ThemePalette.TextSecondary));
        }

        _recordsRefresh = Repaint;
        Repaint();
        return host;
    }

    private static UIElement MakeRow(string title, string detail, string stamp)
    {
        var border = new Border
        {
            BorderBrush = ThemePalette.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 8, 0, 8),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel();
        left.Children.Add(UiKit.Text(title, 13, ThemePalette.TextPrimary, bold: true));
        if (!string.IsNullOrWhiteSpace(detail))
        {
            var d = UiKit.Text(detail, 12, ThemePalette.TextSecondary);
            d.Margin = new Thickness(0, 2, 0, 0);
            left.Children.Add(d);
        }
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var time = UiKit.Text(stamp, 12, ThemePalette.TextDim);
        time.VerticalAlignment = VerticalAlignment.Top;
        time.Margin = new Thickness(12, 2, 0, 0);
        Grid.SetColumn(time, 1);
        grid.Children.Add(time);

        border.Child = grid;
        return border;
    }
}
