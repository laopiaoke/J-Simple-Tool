namespace DragonButler.Core;

/// <summary>
/// 界面上能选的主题（v2 / U1）。
///
/// <para>
/// 只有三个值，不多不少：深色（默认）、浅色、跟随 Windows。
/// 「跟随系统」在渲染层被解析成前两个之一，所以真正画出来的永远只有两套配色——
/// 这样就不存在「第三种配色要单独调」的负担，也不会有第三套对比度没验过。
/// </para>
/// </summary>
public enum ThemeKind
{
    /// <summary>深色。默认。</summary>
    Dark = 0,

    /// <summary>浅色。</summary>
    Light = 1,

    /// <summary>跟随 Windows 的「应用模式」。</summary>
    System = 2,
}

/// <summary>
/// 把「用户选了什么」和「系统现在是深还是浅」合成「这一屏该用哪套颜色」（v2 / U1）。
///
/// <para>
/// 抽成纯函数是为了能被单元测试钉住：这条逻辑一旦错，表现是「选了深色却出来浅色」，
/// 而这种事在没有测试的时候只能靠人眼发现。
/// </para>
/// </summary>
public static class ThemeResolver
{
    /// <summary>
    /// 这一屏实际该用哪套配色。返回值只会是 <see cref="ThemeKind.Dark"/> 或
    /// <see cref="ThemeKind.Light"/>——「跟随系统」在这之前就被解析掉了。
    /// </summary>
    /// <param name="choice">用户在设置里选的。</param>
    /// <param name="systemDark">
    /// Windows 的「应用模式」是不是深色。读不到系统值时传 <c>true</c>：
    /// 不知道就按默认走，而不是凭空调成亮的闪一下。
    /// </param>
    public static ThemeKind Resolve(ThemeKind choice, bool systemDark) => choice switch
    {
        ThemeKind.Light => ThemeKind.Light,
        ThemeKind.System => systemDark ? ThemeKind.Dark : ThemeKind.Light,
        _ => ThemeKind.Dark,
    };

    /// <summary>设置界面上那一行的三个选项，按显示顺序。</summary>
    public static IReadOnlyList<ThemeKind> Choices { get; } = new[]
    {
        ThemeKind.Dark,
        ThemeKind.Light,
        ThemeKind.System,
    };

    /// <summary>给用户看的名字。界面上不许出现枚举名。</summary>
    public static string NameOf(ThemeKind kind) => kind switch
    {
        ThemeKind.Light => "浅色",
        ThemeKind.System => "跟随系统",
        _ => "深色",
    };

    /// <summary>
    /// 保存进设置文件的值。用固定的字符串而不是数字：
    /// 以后往枚举中间插值不会让老设置文件里的数字改变含义。
    /// </summary>
    public static string ToSetting(ThemeKind kind) => kind switch
    {
        ThemeKind.Light => "light",
        ThemeKind.System => "system",
        _ => "dark",
    };

    /// <summary>从设置文件读回来。认不出来的值一律当默认（深色），不抛异常。</summary>
    public static ThemeKind Parse(string? text) => (text ?? "").Trim().ToLowerInvariant() switch
    {
        "light" => ThemeKind.Light,
        "system" => ThemeKind.System,
        "dark" => ThemeKind.Dark,
        _ => ThemeKind.Dark,
    };
}
