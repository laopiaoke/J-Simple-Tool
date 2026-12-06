using DragonButler.Core;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 主题判定的单元测试（v2 / U1）。
///
/// <para>
/// 这里钉的是「选了深色就该出深色」这种最基本的事。它看起来不值得测，
/// 但一旦写错，表现是界面颜色不对——而颜色不对在没有测试的时候只能靠人眼发现，
/// 且只在某一种组合下错（比如只有「跟随系统 + 系统是浅色」那条错）。
/// </para>
/// </summary>
public sealed class ThemeResolverTests
{
    [Fact]
    public void 选深色就是深色_不管系统是什么()
    {
        Assert.Equal(ThemeKind.Dark, ThemeResolver.Resolve(ThemeKind.Dark, systemDark: true));
        Assert.Equal(ThemeKind.Dark, ThemeResolver.Resolve(ThemeKind.Dark, systemDark: false));
    }

    [Fact]
    public void 选浅色就是浅色_不管系统是什么()
    {
        Assert.Equal(ThemeKind.Light, ThemeResolver.Resolve(ThemeKind.Light, systemDark: true));
        Assert.Equal(ThemeKind.Light, ThemeResolver.Resolve(ThemeKind.Light, systemDark: false));
    }

    [Fact]
    public void 跟随系统时_系统深色就出深色()
        => Assert.Equal(ThemeKind.Dark, ThemeResolver.Resolve(ThemeKind.System, systemDark: true));

    [Fact]
    public void 跟随系统时_系统浅色就出浅色()
        => Assert.Equal(ThemeKind.Light, ThemeResolver.Resolve(ThemeKind.System, systemDark: false));

    [Fact]
    public void 解析结果永远只有深和浅两种()
    {
        // 「跟随系统」是用户的选择，不是画出来的一套配色。
        // 如果 Resolve 把 System 原样返回，下层就得自己判断，判断迟早会漏一处。
        foreach (ThemeKind choice in ThemeResolver.Choices)
        {
            foreach (bool systemDark in new[] { true, false })
            {
                ThemeKind got = ThemeResolver.Resolve(choice, systemDark);
                Assert.True(got is ThemeKind.Dark or ThemeKind.Light,
                    $"选 {choice}、系统深色={systemDark} 时解析出了 {got}");
            }
        }
    }

    [Fact]
    public void 默认是深色()
    {
        Assert.Equal(ThemeKind.Dark, ThemeResolver.Parse(""));
        Assert.Equal(ThemeKind.Dark, ThemeResolver.Parse(null));
        Assert.Equal(ThemeKind.Dark, ThemeResolver.Parse("随便什么"));
        Assert.Equal(ThemeKind.Dark, ThemeResolver.Parse("  "));
    }

    [Fact]
    public void 存的字符串能原样读回来()
    {
        foreach (ThemeKind kind in ThemeResolver.Choices)
        {
            Assert.Equal(kind, ThemeResolver.Parse(ThemeResolver.ToSetting(kind)));
        }
    }

    [Fact]
    public void 读的时候不挑大小写和空格()
    {
        Assert.Equal(ThemeKind.Light, ThemeResolver.Parse("LIGHT"));
        Assert.Equal(ThemeKind.System, ThemeResolver.Parse(" System "));
    }

    [Fact]
    public void 三个选项都在界面上有名字_并且彼此不同()
    {
        var names = ThemeResolver.Choices.Select(ThemeResolver.NameOf).ToList();
        Assert.Equal(3, names.Count);
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.DoesNotContain(names, n => string.IsNullOrWhiteSpace(n));
    }

    [Fact]
    public void 选项顺序是深色在前()
    {
        // 默认选项排第一：界面上第一块就是「深色」，和「默认深色」对得上。
        Assert.Equal(ThemeKind.Dark, ThemeResolver.Choices[0]);
    }
}
