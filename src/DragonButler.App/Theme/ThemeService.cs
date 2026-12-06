using System.Windows;
using DragonButler.Core;
using Microsoft.Win32;

namespace DragonButler.App.Theme;

/// <summary>
/// 主题的总开关（v2 / U1）：读用户的选择、问系统现在是深是浅、把结果落到调色板上。
///
/// <para>
/// 界面各处只调 <see cref="Apply"/> 或读 <see cref="Current"/>，不自己判断深浅——
/// 判断只在这一个地方做，否则迟早会出现「设置页说深色、卡片是浅色」。
/// </para>
/// </summary>
internal static class ThemeService
{
    /// <summary>Windows 深色模式的注册表位置（「设置 → 个性化 → 颜色」里那个「应用模式」）。</summary>
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>用户在设置里选的那个（可能是「跟随系统」）。</summary>
    internal static ThemeKind Choice { get; private set; } = ThemeKind.Dark;

    /// <summary>当前真正画出来的那套（只会是深色或浅色）。</summary>
    internal static ThemeKind Current { get; private set; } = ThemeKind.Dark;

    /// <summary>深浅变了之后要做的事（重建界面、改窗口底色之类）。参数是「现在是不是深色」。</summary>
    internal static event Action<bool>? Changed;

    /// <summary>启动时调一次：从设置读出选择，落到调色板，不触发 <see cref="Changed"/> 之外的事。</summary>
    internal static void Initialize(ShellSettings settings)
    {
        Choice = ThemeResolver.Parse(settings.Theme);
        ApplyChoice(Choice, settings, persist: false, notify: false);
    }

    /// <summary>
    /// 用户在设置里点了某一项。立即生效、立即存盘。
    /// </summary>
    internal static void SetChoice(ThemeKind choice, ShellSettings settings)
    {
        if (Choice == choice && Current == ThemeResolver.Resolve(choice, SystemDark()))
        {
            // 选的是同一项、解析出来也一样：不重画，免得界面白闪一下。
            return;
        }

        ApplyChoice(choice, settings, persist: true, notify: true);
    }

    /// <summary>
    /// 系统主题变了（用户去 Windows 设置里改了「应用模式」）时调一下。
    /// 只有当前选的是「跟随系统」才真的重画。
    /// </summary>
    internal static void RefreshFromSystem(ShellSettings settings)
    {
        if (Choice != ThemeKind.System) return;
        ApplyChoice(Choice, settings, persist: false, notify: true);
    }

    /// <summary>Windows 现在的「应用模式」是不是深色。读不到就当深色（默认走深色，不凭空调成亮的）。</summary>
    internal static bool SystemDark()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            if (key?.GetValue("AppsUseLightTheme") is int light)
            {
                // 这个值是「浅色模式」开关：1 = 浅色，0 = 深色。
                return light == 0;
            }
        }
        catch
        {
            // 读注册表失败不是错误路径：按默认深色走，界面上不会因此报错。
        }

        return true;
    }

    private static void ApplyChoice(ThemeKind choice, ShellSettings settings, bool persist, bool notify)
    {
        Choice = choice;
        ThemeKind resolved = ThemeResolver.Resolve(choice, SystemDark());
        Current = resolved;

        bool dark = resolved == ThemeKind.Dark;
        ThemePalette.Apply(dark);

        // 换完色要把资源字典重挂一遍。字典里存的是副本（ResourceDictionary 会把它们冻结），
        // 只改调色板里的实例，XAML 那边取到的仍是旧副本，界面不会变。
        // 重挂之后 DynamicResource 会自己重新解析，控件树不用碰。
        if (System.Windows.Application.Current is System.Windows.Application app)
        {
            ThemePalette.RegisterResources(app.Resources);
        }

        if (persist)
        {
            settings.Theme = ThemeResolver.ToSetting(choice);
            try
            {
                new ShellSettingsStore(ShellSettingsStore.ResolvePath()).Save(settings);
            }
            catch
            {
                // 存不上也照样切：界面已经变了，下次启动回到原来的主题而已。
            }
        }

        if (notify) Changed?.Invoke(dark);
    }

    /// <summary>给界面显示的一句话，例如「深色（现在是深色）」。</summary>
    internal static string Describe()
    {
        if (Choice == ThemeKind.System)
        {
            return "跟随系统（现在是" + (Current == ThemeKind.Dark ? "深色" : "浅色") + "）";
        }

        return ThemeResolver.NameOf(Choice);
    }

    /// <summary>窗口底色、标题栏底色这些要跟着主题走的地方，统一从这里取。</summary>
    internal static System.Windows.Media.Brush WindowBackground() => ThemePalette.WindowBg;

    /// <summary>把当前主题刷到某个窗口上（新建窗口时调）。</summary>
    internal static void PaintWindow(Window window)
    {
        if (window == null) return;
        window.Background = ThemePalette.WindowBg;
        window.Foreground = ThemePalette.TextPrimary;
        if (window.FindName("Frame") is System.Windows.Controls.Border frame)
        {
            frame.BorderBrush = ThemePalette.CardBorder;
        }
    }
}
