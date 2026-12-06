using System.Windows;
using System.Windows.Media;

namespace DragonButler.App.Theme;

/// <summary>
/// 全程序唯一的调色板（v2 / U1）。
///
/// <para>
/// <b>为什么是「一组可变色的画刷」而不是「切主题时重建界面」</b>：面板类原来各自
/// <c>new SolidColorBrush(Color.FromRgb(...))</c> 声明一套静态画刷，切主题要重建整棵控件树，
/// 滚动位置、输入框里没提交的文字、展开状态全会丢。这里的做法是：画刷实例只建一次，
/// 切主题时只改每个实例的 <see cref="SolidColorBrush.Color"/>。WPF 对画刷是引用监听，
/// 改颜色会让所有引用它的控件自己重绘，不用碰控件树。
/// </para>
///
/// <para>
/// <b>铁律：这里所有画刷都<b>不要 Freeze</b>，<see cref="Apply"/> 也永远只改 Color、
/// 绝不重新赋值字段。</b> 一旦把某个字段换成新实例，面板里那些
/// <c>private static readonly Brush Primary = ThemePalette.TextPrimary;</c> 抓着的就是旧对象，
/// 那块界面从此不再跟随主题——而且不会有任何报错，只有颜色不对。
/// </para>
///
/// <para>
/// 深色是默认（用户挑的：「我不喜欢白底黑字太亮了」）。深色不用纯黑纯白：
/// 底色取 Win11 深色设置页那一级 <c>#202020</c>，卡片比底色浅一级 <c>#2B2B2B</c>，
/// 正文是米白 <c>#F0F0F0</c> 而不是纯白。
/// </para>
/// </summary>
internal static class ThemePalette
{
    // ── 文字 ──
    internal static readonly SolidColorBrush TextPrimary = Make(0xF0, 0xF0, 0xF0);
    internal static readonly SolidColorBrush TextSecondary = Make(0xB4, 0xB4, 0xB4);
    internal static readonly SolidColorBrush TextDim = Make(0x8A, 0x8A, 0x8A);

    // ── 状态色 ──
    internal static readonly SolidColorBrush Good = Make(0x5C, 0xB8, 0x7A);
    internal static readonly SolidColorBrush Warn = Make(0xE0, 0x8C, 0x3A);
    internal static readonly SolidColorBrush Bad = Make(0xD8, 0x5C, 0x5C);
    internal static readonly SolidColorBrush Info = Make(0x5C, 0xAE, 0xD8);

    // ── 强调色与它的前景 ──
    internal static readonly SolidColorBrush Accent = Make(0x3B, 0x8E, 0xEA);
    internal static readonly SolidColorBrush AccentText = Make(0x0E, 0x16, 0x20);
    internal static readonly SolidColorBrush AccentHover = Make(0x5A, 0xA2, 0xF0);
    internal static readonly SolidColorBrush Focus = Make(0x4A, 0x9B, 0xFF);

    // ── 面与边 ──
    internal static readonly SolidColorBrush WindowBg = Make(0x20, 0x20, 0x20);
    internal static readonly SolidColorBrush CardBg = Make(0x2B, 0x2B, 0x2B);
    internal static readonly SolidColorBrush CardBorder = Make(0x3A, 0x3A, 0x3A);
    internal static readonly SolidColorBrush CardHover = Make(0x33, 0x33, 0x33);
    internal static readonly SolidColorBrush CardBorderHover = Make(0x4A, 0x4A, 0x4A);
    internal static readonly SolidColorBrush AltCard = Make(0x26, 0x26, 0x26);
    internal static readonly SolidColorBrush Inset = Make(0x22, 0x22, 0x22);
    internal static readonly SolidColorBrush InsetBorder = Make(0x3A, 0x3A, 0x3A);
    internal static readonly SolidColorBrush Divider = Make(0x38, 0x38, 0x38);

    // ── 输入框 ──
    internal static readonly SolidColorBrush InputBg = Make(0x26, 0x26, 0x26);
    internal static readonly SolidColorBrush InputBorder = Make(0x45, 0x45, 0x45);

    // ── 提示条（两条：提醒 / 信息）──
    internal static readonly SolidColorBrush NoticeWarnBg = Make(0x3A, 0x2E, 0x1E);
    internal static readonly SolidColorBrush NoticeWarnBorder = Make(0x6A, 0x52, 0x30);
    internal static readonly SolidColorBrush NoticeInfoBg = Make(0x22, 0x2A, 0x2E);
    internal static readonly SolidColorBrush NoticeInfoBorder = Make(0x33, 0x50, 0x5F);

    // ── 顶部条上的两枚小按钮 ──
    internal static readonly SolidColorBrush GhostHoverBg = Make(0x2E, 0x2E, 0x2E);
    internal static readonly SolidColorBrush GhostHoverBorder = Make(0x48, 0x48, 0x48);
    internal static readonly SolidColorBrush DangerHoverBg = Make(0x33, 0x22, 0x22);
    internal static readonly SolidColorBrush DangerHoverBorder = Make(0x5A, 0x3A, 0x3A);

    /// <summary>当前是不是深色。切主题后各面板按需读它决定个别细节。</summary>
    internal static bool IsDark { get; private set; } = true;

    /// <summary>
    /// 把整套颜色改到深色或浅色。只改 Color，不换实例（理由见类型注释）。
    /// </summary>
    /// <param name="dark">true = 深色。</param>
    internal static void Apply(bool dark)
    {
        IsDark = dark;

        if (dark)
        {
            Set(TextPrimary, 0xF0, 0xF0, 0xF0);
            Set(TextSecondary, 0xB4, 0xB4, 0xB4);
            Set(TextDim, 0x8A, 0x8A, 0x8A);

            Set(Good, 0x5C, 0xB8, 0x7A);
            Set(Warn, 0xE0, 0x8C, 0x3A);
            Set(Bad, 0xD8, 0x5C, 0x5C);
            Set(Info, 0x5C, 0xAE, 0xD8);

            Set(Accent, 0x3B, 0x8E, 0xEA);
            Set(AccentText, 0x0E, 0x16, 0x20);
            Set(AccentHover, 0x5A, 0xA2, 0xF0);
            Set(Focus, 0x4A, 0x9B, 0xFF);

            Set(WindowBg, 0x20, 0x20, 0x20);
            Set(CardBg, 0x2B, 0x2B, 0x2B);
            Set(CardBorder, 0x3A, 0x3A, 0x3A);
            Set(CardHover, 0x33, 0x33, 0x33);
            Set(CardBorderHover, 0x4A, 0x4A, 0x4A);
            Set(AltCard, 0x26, 0x26, 0x26);
            Set(Inset, 0x22, 0x22, 0x22);
            Set(InsetBorder, 0x3A, 0x3A, 0x3A);
            Set(Divider, 0x38, 0x38, 0x38);

            Set(InputBg, 0x26, 0x26, 0x26);
            Set(InputBorder, 0x45, 0x45, 0x45);

            Set(NoticeWarnBg, 0x3A, 0x2E, 0x1E);
            Set(NoticeWarnBorder, 0x6A, 0x52, 0x30);
            Set(NoticeInfoBg, 0x22, 0x2A, 0x2E);
            Set(NoticeInfoBorder, 0x33, 0x50, 0x5F);

            Set(GhostHoverBg, 0x2E, 0x2E, 0x2E);
            Set(GhostHoverBorder, 0x48, 0x48, 0x48);
            Set(DangerHoverBg, 0x33, 0x22, 0x22);
            Set(DangerHoverBorder, 0x5A, 0x3A, 0x3A);
        }
        else
        {
            // 浅色就是 U0 样稿 A 那一套，逐项对过。
            Set(TextPrimary, 0x1B, 0x1F, 0x26);
            Set(TextSecondary, 0x4C, 0x54, 0x62);
            Set(TextDim, 0x77, 0x80, 0x90);

            Set(Good, 0x2F, 0x8F, 0x55);
            Set(Warn, 0xB4, 0x65, 0x0F);
            Set(Bad, 0xC0, 0x39, 0x2B);
            Set(Info, 0x0F, 0x6C, 0xBD);

            Set(Accent, 0x00, 0x67, 0xC0);
            Set(AccentText, 0xFF, 0xFF, 0xFF);
            Set(AccentHover, 0x1A, 0x7A, 0xD0);
            Set(Focus, 0x00, 0x67, 0xC0);

            Set(WindowBg, 0xF3, 0xF6, 0xFB);
            Set(CardBg, 0xFF, 0xFF, 0xFF);
            Set(CardBorder, 0xE1, 0xE6, 0xEF);
            Set(CardHover, 0xF7, 0xFA, 0xFE);
            Set(CardBorderHover, 0xC8, 0xD6, 0xE8);
            Set(AltCard, 0xFB, 0xFC, 0xFE);
            Set(Inset, 0xF4, 0xF7, 0xFB);
            Set(InsetBorder, 0xE1, 0xE6, 0xEF);
            Set(Divider, 0xE8, 0xEC, 0xF2);

            Set(InputBg, 0xFF, 0xFF, 0xFF);
            Set(InputBorder, 0xC9, 0xD3, 0xE0);

            Set(NoticeWarnBg, 0xFF, 0xF4, 0xE5);
            Set(NoticeWarnBorder, 0xF0, 0xD9, 0xB5);
            Set(NoticeInfoBg, 0xEA, 0xF4, 0xFB);
            Set(NoticeInfoBorder, 0xC7, 0xE0, 0xF1);

            Set(GhostHoverBg, 0xE9, 0xEF, 0xF7);
            Set(GhostHoverBorder, 0xD2, 0xDD, 0xEC);
            Set(DangerHoverBg, 0xFD, 0xEC, 0xEA);
            Set(DangerHoverBorder, 0xF3, 0xC9, 0xC4);
        }
    }

    /// <summary>
    /// 把当前这套颜色挂进应用资源，XAML 里用 <c>{DynamicResource XxxBrush}</c> 就能取到。
    ///
    /// <para>
    /// <b>为什么挂进去的是副本而不是上面那些实例</b>：ResourceDictionary 为了性能会把存进去的
    /// <see cref="Freezable"/> 冻结（<c>IsFrozen = true</c>），之后再改 <c>Color</c> 就抛
    /// <c>InvalidOperationException: 无法在对象上设置属性，因为它处于只读状态</c>。
    /// 这条在深色下看不出来——初值本来就是深色，<see cref="Set"/> 里「颜色没变就不写」的短路
    /// 把问题挡住了，一换浅色立刻崩在启动路径上（实测：<c>0xE0434352</c>）。
    /// </para>
    ///
    /// <para>
    /// 所以分工是：代码里拿着的那些实例负责可变（面板引用它、切主题改它），
    /// 资源字典里放一次性副本负责给 XAML 用。每次切主题重挂一遍，
    /// <c>DynamicResource</c> 会自己重新解析，界面整体换色，控件树一根都不用动。
    /// </para>
    /// </summary>
    internal static void RegisterResources(ResourceDictionary dict)
    {
        dict["TextPrimaryBrush"] = Copy(TextPrimary);
        dict["TextSecondaryBrush"] = Copy(TextSecondary);
        dict["TextDimBrush"] = Copy(TextDim);

        dict["GoodBrush"] = Copy(Good);
        dict["WarnBrush"] = Copy(Warn);
        dict["BadBrush"] = Copy(Bad);
        dict["InfoBrush"] = Copy(Info);

        dict["AccentBrush"] = Copy(Accent);
        dict["AccentTextBrush"] = Copy(AccentText);
        dict["AccentHoverBrush"] = Copy(AccentHover);
        dict["FocusBrush"] = Copy(Focus);

        dict["WindowBgBrush"] = Copy(WindowBg);
        dict["CardBgBrush"] = Copy(CardBg);
        dict["CardBorderBrush"] = Copy(CardBorder);
        dict["CardHoverBrush"] = Copy(CardHover);
        dict["CardBorderHoverBrush"] = Copy(CardBorderHover);
        dict["AltCardBrush"] = Copy(AltCard);
        dict["InsetBrush"] = Copy(Inset);
        dict["InsetBorderBrush"] = Copy(InsetBorder);
        dict["DividerBrush"] = Copy(Divider);

        dict["InputBgBrush"] = Copy(InputBg);
        dict["InputBorderBrush"] = Copy(InputBorder);

        dict["NoticeWarnBgBrush"] = Copy(NoticeWarnBg);
        dict["NoticeWarnBorderBrush"] = Copy(NoticeWarnBorder);
        dict["NoticeInfoBgBrush"] = Copy(NoticeInfoBg);
        dict["NoticeInfoBorderBrush"] = Copy(NoticeInfoBorder);

        dict["GhostHoverBgBrush"] = Copy(GhostHoverBg);
        dict["GhostHoverBorderBrush"] = Copy(GhostHoverBorder);
        dict["DangerHoverBgBrush"] = Copy(DangerHoverBg);
        dict["DangerHoverBorderBrush"] = Copy(DangerHoverBorder);
    }

    private static void Set(SolidColorBrush brush, byte r, byte g, byte b)
    {
        Color c = Color.FromRgb(r, g, b);
        if (brush.Color != c) brush.Color = c;
    }

    /// <summary>按当前颜色造一份新画刷，交给资源字典去冻结。</summary>
    private static SolidColorBrush Copy(SolidColorBrush source) => new(source.Color);

    /// <summary>建画刷。注意<b>不 Freeze</b>——冻结之后改 Color 会抛异常。</summary>
    private static SolidColorBrush Make(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));
}
