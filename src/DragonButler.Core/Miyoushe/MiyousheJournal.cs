using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace DragonButler.Core.Miyoushe;

/// <summary>
/// 米游社这件事的落盘记录（v2 / B1）。
///
/// <para>
/// 单独一份文件，理由和 <c>ShutdownJournal</c> 一样：出问题的时候用户第二天想看一眼
/// 「昨晚签没签成」，界面上那行字早就被别的操作顶掉了。
/// </para>
///
/// <para>
/// <b>每一行出去之前都过 <see cref="Redact.Line"/></b>。这一层是「日志里不许出现凭证」
/// 那条要求的<b>技术落点</b>——只要所有写日志的路径都从这里走，凭证就没有别的出口。
/// 不要为了「方便排查」绕过去直接写文件。
/// </para>
/// </summary>
public static class MiyousheJournal
{
    /// <summary>覆盖日志路径的环境变量名。测试靠它写进临时目录。</summary>
    public const string PathVariable = "DRAGONBUTLER_MIYOUSHE_LOG";

    private static readonly object Gate = new();

    /// <summary>中文保持中文：这份文件是给人看的，不是给程序解析的。</summary>
    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    public static string ResolvePath()
    {
        string? over = Environment.GetEnvironmentVariable(PathVariable);
        if (!string.IsNullOrWhiteSpace(over)) return over;

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DragonButler",
            "v2",
            "miyoushe.log");
    }

    /// <summary>记一条。写不进去不抛——签到本身已经发生了，记不下来不该变成失败。</summary>
    public static void Write(string what, string detail)
    {
        string path = ResolvePath();
        string line = JsonSerializer.Serialize(
            new Dictionary<string, string>
            {
                ["at"] = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                ["what"] = Redact.Line(what),
                ["detail"] = Redact.Line(detail),
            },
            Json);

        try
        {
            lock (Gate)
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.WriteLine(line);
                writer.Flush();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 记不下来就算了。屏上那行字还在，用户至少知道刚才发生了什么。
        }
    }

    /// <summary>读回来（自检与测试用）。读不到就是空。</summary>
    public static IReadOnlyList<string> ReadAll()
    {
        string path = ResolvePath();
        try
        {
            return File.Exists(path) ? File.ReadAllLines(path) : Array.Empty<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }
}
