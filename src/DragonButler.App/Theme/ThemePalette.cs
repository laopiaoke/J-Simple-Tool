using System.Windows;
using System.Windows.Media;

namespace DragonButler.App.Theme;

/// <summary>
/// 全程序唯一的调色板。切主题时只改每个 <see cref="SolidColorBrush"/> 的 Color，不换实例，
/// 引用它的面板自己重绘。
///
/// 2026-12-24 扁平重做：品牌主色换成电光紫（Violet），AccentText 深浅统一白字；
/// TextDim、浅色 Warn/Good 全部调整到 WCAG AA ≥ 4.5:1（含卡片底）。
/// 新增 AccentSoft：左侧导航选中项的淡紫底色。
/// </summary>
internal static class ThemePalette
{
    // ── 文字（初值深色） ──
    internal static readonly SolidColorBrush TextPrimary = Make(0xF0, 0xF0, 0xF0);
    internal static readonly SolidColorBrush TextSecondary = Make(0xB4, 0xB4, 0xB4);
    internal static readonly SolidColorBrush TextDim = Make(0xA8, 0xA8, 0xA8);

    // ── 状态色 ──
    internal static readonly SolidColorBrush Good = Make(0x5C, 0xB8, 0x7A);
    internal static readonly SolidColorBrush Warn = Make(0xE0, 0x8C, 0x3A);
    internal static readonly SolidColorBrush Bad = Make(0xD8, 0x5C, 0x5C);
    internal static readonly SolidColorBrush Info = Make(0x5C, 0xAE, 0xD8);

    // ── 品牌主色与它的前景 ──
    internal static readonly SolidColorBrush Accent = Make(0x7C, 0x3A, 0xED);
    internal static readonly SolidColorBrush AccentText = Make(0xFF, 0xFF, 0xFF);
    internal static readonly SolidColorBrush AccentHover = Make(0x85, 0x48, 0xF2);
    internal static readonly SolidColorBrush AccentSoft = Make(0x2E, 0x22, 0x48);
    internal static readonly SolidColorBrush Focus = Make(0xA7, 0x8B, 0xFA);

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

    // ── 提示条 ──
    internal static readonly SolidColorBrush NoticeWarnBg = Make(0x3A, 0x2E, 0x1E);
    internal static readonly SolidColorBrush NoticeWarnBorder = Make(0x6A, 0x52, 0x30);
    internal static readonly SolidColorBrush NoticeInfoBg = Make(0x22, 0x2A, 0x2E);
    internal static readonly SolidColorBrush NoticeInfoBorder = Make(0x33, 0x50, 0x5F);

    // ── 幽灵按钮悬停 ──
    internal static readonly SolidColorBrush GhostHoverBg = Make(0x2E, 0x2E, 0x2E);
    internal static readonly SolidColorBrush GhostHoverBorder = Make(0x48, 0x48, 0x48);
    internal static readonly SolidColorBrush DangerHoverBg = Make(0x33, 0x22, 0x22);
    internal static readonly SolidColorBrush DangerHoverBorder = Make(0x5A, 0x3A, 0x3A);

    internal static bool IsDark { get; private set; } = true;

    internal static void Apply(bool dark)
    {
        IsDark = dark;
        if (dark)
        {
            Set(TextPrimary, 0xF0, 0xF0, 0xF0);
            Set(TextSecondary, 0xB4, 0xB4, 0xB4);
            Set(TextDim, 0xA8, 0xA8, 0xA8);

            Set(Good, 0x5C, 0xB8, 0x7A);
            Set(Warn, 0xE0, 0x8C, 0x3A);
            Set(Bad, 0xD8, 0x5C, 0x5C);
            Set(Info, 0x5C, 0xAE, 0xD8);

            Set(Accent, 0x7C, 0x3A, 0xED);
            Set(AccentText, 0xFF, 0xFF, 0xFF);
            Set(AccentHover, 0x85, 0x48, 0xF2);
            Set(AccentSoft, 0x2E, 0x22, 0x48);
            Set(Focus, 0xA7, 0x8B, 0xFA);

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
            Set(TextPrimary, 0x1B, 0x1F, 0x26);
            Set(TextSecondary, 0x4C, 0x54, 0x62);
            Set(TextDim, 0x5B, 0x64, 0x72);

            Set(Good, 0x1F, 0x7A, 0x43);
            Set(Warn, 0x8F, 0x4E, 0x00);
            Set(Bad, 0xC0, 0x39, 0x2B);
            Set(Info, 0x0F, 0x6C, 0xBD);

            Set(Accent, 0x6D, 0x28, 0xD9);
            Set(AccentText, 0xFF, 0xFF, 0xFF);
            Set(AccentHover, 0x5B, 0x21, 0xB6);
            Set(AccentSoft, 0xEF, 0xE7, 0xFD);
            Set(Focus, 0x6D, 0x28, 0xD9);

            Set(WindowBg, 0xF3, 0xF6, 0xFB);
            Set(CardBg, 0xFF, 0xFF, 0xFF);
            Set(CardBorder, 0xE1, 0xE6, 0xEF);
            Set(CardHover, 0xF7, 0xFA, 0xFE);
            Set(CardBorderHover, 0xC8, 0xD6, 0xE8);
            Set(AltCard, 0xFB, 0xFC, 0xFE);
            Set(Inset, 0xF4, 0xF7, 0xFB);
            Set(InsetBorder, 0xE1, 0xE6, 0xEF);
            Set(Divider, 0xE8, 0xEC, 0xF2);

            Set(InputBg, 0xF4, 0xF7, 0xFB);
            Set(InputBorder, 0xD0, 0xD8, 0xE4);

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
        dict["AccentSoftBrush"] = Copy(AccentSoft);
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

    private static SolidColorBrush Copy(SolidColorBrush source) => new(source.Color);
    private static SolidColorBrush Make(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));
}
