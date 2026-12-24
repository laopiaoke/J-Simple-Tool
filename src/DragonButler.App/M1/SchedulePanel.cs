using System;
using System.Collections.Generic;
using System.Linq;

namespace DragonButler.App.M1;

/// <summary>
/// 定时相关留痕的静态存取（原「定时启动」面板已并入定时排班唯一表格，这里只保留记录存取）。
/// 记录页从这里读取定时触发/跳过记录。
/// </summary>
internal static class SchedulePanel
{
    private static readonly List<string> Notes = new();

    public static void Note(string text)
    {
        Notes.Insert(0, $"{DateTimeOffset.Now:HH:mm:ss}　{text}");
        while (Notes.Count > 5) Notes.RemoveAt(Notes.Count - 1);
    }

    public static IReadOnlyList<string> SnapshotNotes() => Notes.ToArray();
}
