using System.Windows.Media;

namespace DragonButler.App.Preview;

/// <summary>四种候选风格。</summary>
internal enum PreviewStyle
{
    /// <summary>A · Win11 原生 Fluent：云雾浅色、圆角 8、左侧导航。</summary>
    Fluent = 0,

    /// <summary>B · 深色科技：接近 #1a1b26 的底、一个青蓝强调色、等宽数字。</summary>
    DeepDark = 1,

    /// <summary>C · 极简浅色卡片：白底大留白、12px 圆角白卡 + 浅阴影。</summary>
    PaperCard = 2,

    /// <summary>D · 紧凑实用：小而密、行高紧、一屏放完、几乎无装饰。</summary>
    Compact = 3,
}

/// <summary>
/// 一套风格的视觉参数。
///
/// <para>
/// 把「颜色 + 圆角 + 间距 + 字号 + 字体」收成一个对象，渲染代码只认这些字段，
/// 四种风格共用同一段布局逻辑。这样「换个风格」真的只是换一组数字，
/// 而不是四份各自长歪的界面——样稿阶段最怕的就是四份各写一遍，
/// 用户挑完之后没法把选中那套的东西复用到正式界面。
/// </para>
/// </summary>
internal sealed record PreviewPalette
{
    public required PreviewStyle Style { get; init; }

    /// <summary>切换条上显示的名字。</summary>
    public required string Title { get; init; }

    /// <summary>一句话说这套的气质从哪来。</summary>
    public required string Origin { get; init; }

    public bool Dark { get; init; }

    public required Color WindowTop { get; init; }

    public required Color WindowBottom { get; init; }

    public required Color Card { get; init; }

    public required Color CardBorder { get; init; }

    public required Color TextPrimary { get; init; }

    public required Color TextSecondary { get; init; }

    public required Color TextTertiary { get; init; }

    public required Color Accent { get; init; }

    public required Color AccentText { get; init; }

    public required Color Divider { get; init; }

    public required Color Inset { get; init; }

    public double CardRadius { get; init; } = 8;

    public double CardPadding { get; init; } = 16;

    /// <summary>卡片之间的间距。</summary>
    public double Gap { get; init; } = 12;

    public double TitleSize { get; init; } = 14;

    public double BodySize { get; init; } = 12.5;

    public double HintSize { get; init; } = 11;

    /// <summary>行与行之间的垂直间距。</summary>
    public double RowGap { get; init; } = 10;

    public string FontFamily { get; init; } = "Microsoft YaHei UI, Segoe UI";

    /// <summary>时间数字用等宽（B 风格的特征之一）。</summary>
    public bool MonoNumbers { get; init; }

    /// <summary>卡片要不要淡阴影（C 风格的特征）。</summary>
    public bool CardShadow { get; init; }

    /// <summary>要不要左侧导航栏（A 风格的特征）。</summary>
    public bool LeftRail { get; init; }

    /// <summary>背景用渐变近似 Mica（A 风格）。</summary>
    public bool MistBackground { get; init; }

    /// <summary>卡片描边之外再加一圈微光（B 风格）。</summary>
    public bool GlowBorder { get; init; }

    public Brush WindowBrush => MistBackground
        ? new LinearGradientBrush(WindowTop, WindowBottom, 135)
        : new SolidColorBrush(WindowBottom);

    public SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>数字用的字体：等宽风格走 Consolas，其余跟正文。</summary>
    public FontFamily NumberFont => MonoNumbers
        ? new FontFamily("Consolas, Cascadia Mono, Courier New")
        : new FontFamily(FontFamily);

    public static PreviewPalette For(PreviewStyle style) => style switch
    {
        PreviewStyle.Fluent => Fluent,
        PreviewStyle.DeepDark => Deep,
        PreviewStyle.PaperCard => Paper,
        _ => CompactStyle,
    };

    // ── A · Win11 原生 Fluent ────────────────────────────────────────────
    // 浅色云雾底 + 白色卡片 + 系统强调色的蓝。圆角 8 是 Win11 内容区的常用值，
    // 比 12 克制、比 4 柔和。左侧导航是这套最显眼的结构特征。
    private static readonly PreviewPalette Fluent = new()
    {
        Style = PreviewStyle.Fluent,
        Title = "A · Win11 原生",
        Origin = "WinUI Gallery / PowerToys / WPF UI",
        Dark = false,
        WindowTop = Color.FromRgb(0xF3, 0xF6, 0xFB),
        WindowBottom = Color.FromRgb(0xE8, 0xEE, 0xF7),
        Card = Color.FromRgb(0xFF, 0xFF, 0xFF),
        CardBorder = Color.FromRgb(0xE1, 0xE6, 0xEF),
        TextPrimary = Color.FromRgb(0x1B, 0x1F, 0x26),
        TextSecondary = Color.FromRgb(0x4C, 0x54, 0x62),
        TextTertiary = Color.FromRgb(0x77, 0x80, 0x90),
        Accent = Color.FromRgb(0x00, 0x67, 0xC0),
        AccentText = Color.FromRgb(0xFF, 0xFF, 0xFF),
        Divider = Color.FromRgb(0xEC, 0xEF, 0xF4),
        Inset = Color.FromRgb(0xF4, 0xF7, 0xFB),
        CardRadius = 8,
        CardPadding = 16,
        Gap = 12,
        TitleSize = 14,
        BodySize = 12.5,
        HintSize = 11,
        RowGap = 10,
        LeftRail = true,
        MistBackground = true,
    };

    // ── B · 深色科技 ────────────────────────────────────────────────────
    // 底 #1A1B26（Tokyo Night 那一族的底色），强调色定死青蓝 #2AC3DE，
    // 不再加紫——两种强调色一起用就变成「渐变乱飞」。
    // 卡片 1px 描边 + 内圈微光模拟「屏幕发光」，时间数字用等宽。
    private static readonly PreviewPalette Deep = new()
    {
        Style = PreviewStyle.DeepDark,
        Title = "B · 深色科技",
        Origin = "BetterGI 本体 · 深色控制台气质",
        Dark = true,
        WindowTop = Color.FromRgb(0x16, 0x17, 0x21),
        WindowBottom = Color.FromRgb(0x1A, 0x1B, 0x26),
        Card = Color.FromRgb(0x20, 0x22, 0x30),
        CardBorder = Color.FromRgb(0x2C, 0x30, 0x42),
        TextPrimary = Color.FromRgb(0xE6, 0xEA, 0xF4),
        TextSecondary = Color.FromRgb(0xA6, 0xAE, 0xC2),
        TextTertiary = Color.FromRgb(0x6E, 0x77, 0x8E),
        Accent = Color.FromRgb(0x2A, 0xC3, 0xDE),
        AccentText = Color.FromRgb(0x0E, 0x14, 0x1C),
        Divider = Color.FromRgb(0x2A, 0x2D, 0x3C),
        Inset = Color.FromRgb(0x1B, 0x1C, 0x28),
        CardRadius = 6,
        CardPadding = 15,
        Gap = 12,
        TitleSize = 14,
        BodySize = 12.5,
        HintSize = 11,
        RowGap = 10,
        MonoNumbers = true,
        GlowBorder = true,
    };

    // ── C · 极简浅色卡片 ────────────────────────────────────────────────
    // 白底、12px 圆角、浅阴影、卡片内字少行稀。正文用深灰 #2B2F36 而不是纯黑，
    // 纯黑在大片留白里会显得刺眼。强调色只用一个沉稳的靛蓝。
    private static readonly PreviewPalette Paper = new()
    {
        Style = PreviewStyle.PaperCard,
        Title = "C · 极简卡片",
        Origin = "Files 文件管理器 · 大留白卡片",
        Dark = false,
        WindowTop = Color.FromRgb(0xF7, 0xF8, 0xFA),
        WindowBottom = Color.FromRgb(0xF2, 0xF4, 0xF7),
        Card = Color.FromRgb(0xFF, 0xFF, 0xFF),
        CardBorder = Color.FromRgb(0xEA, 0xED, 0xF2),
        TextPrimary = Color.FromRgb(0x2B, 0x2F, 0x36),
        TextSecondary = Color.FromRgb(0x5C, 0x63, 0x70),
        TextTertiary = Color.FromRgb(0x8B, 0x92, 0x9E),
        Accent = Color.FromRgb(0x4A, 0x5B, 0xD6),
        AccentText = Color.FromRgb(0xFF, 0xFF, 0xFF),
        Divider = Color.FromRgb(0xF0, 0xF2, 0xF6),
        Inset = Color.FromRgb(0xF8, 0xF9, 0xFB),
        CardRadius = 12,
        CardPadding = 20,
        Gap = 18,
        TitleSize = 15,
        BodySize = 13,
        HintSize = 11.5,
        RowGap = 16,
        CardShadow = true,
    };

    // ── D · 紧凑实用 ────────────────────────────────────────────────────
    // 浅灰底、圆角 4、行高压到 6、字号压到 11.5，四张卡一屏放完。
    // 几乎不留装饰：分隔线是唯一的分组手段。
    private static readonly PreviewPalette CompactStyle = new()
    {
        Style = PreviewStyle.Compact,
        Title = "D · 紧凑实用",
        Origin = "PowerToys 设置页 · 高信息密度",
        Dark = false,
        WindowTop = Color.FromRgb(0xFA, 0xFA, 0xFB),
        WindowBottom = Color.FromRgb(0xF6, 0xF6, 0xF8),
        Card = Color.FromRgb(0xFF, 0xFF, 0xFF),
        CardBorder = Color.FromRgb(0xE3, 0xE4, 0xE8),
        TextPrimary = Color.FromRgb(0x22, 0x24, 0x28),
        TextSecondary = Color.FromRgb(0x55, 0x58, 0x5F),
        TextTertiary = Color.FromRgb(0x84, 0x88, 0x90),
        Accent = Color.FromRgb(0x0F, 0x6C, 0xBD),
        AccentText = Color.FromRgb(0xFF, 0xFF, 0xFF),
        Divider = Color.FromRgb(0xEE, 0xEF, 0xF2),
        Inset = Color.FromRgb(0xF7, 0xF7, 0xF9),
        CardRadius = 4,
        CardPadding = 10,
        Gap = 8,
        TitleSize = 12.5,
        BodySize = 11.5,
        HintSize = 10.5,
        RowGap = 6,
    };
}
