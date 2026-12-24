using Miyoushe.Plugin.Protocol;
using Xunit;

namespace DragonButler.Miyoushe.Plugin.Tests;

/// <summary>
/// retcode → 人话的翻译表。
/// <para>
/// 这组只钉两条：<b>-502 不许翻译成「重新登录」</b>，以及不认识的码必须把服务端原话
/// 带出来（那是唯一线索）。前者是 2026-12-10 实测换来的：不带 Cookie、带假
/// cookie_token、带真 stoken 三种都回同一个 -502，换凭证一点用没有；
/// 界面上摆「重新登录」只会让用户白扫一次码。
/// </para>
/// </summary>
public class ExplainTests
{
    [Fact]
    public void _502不能说成重新登录()
    {
        string text = MiyousheApi.Explain(-502, "Something went wrong...please retry later");

        Assert.DoesNotContain("重新登录", text);
        Assert.Contains("-502", text);
        Assert.Contains("过一阵", text);
    }

    [Theory]
    [InlineData(-100)]
    [InlineData(10001)]
    [InlineData(-10002)]
    [InlineData(10002)]
    public void 登录态失效的四个码都要说重新登录(int code)
    {
        Assert.Contains("重新登录", MiyousheApi.Explain(code, "whatever"));
    }

    [Fact]
    public void 没见过的码要把服务端原话带出来()
    {
        string text = MiyousheApi.Explain(-464, "登录状态失效，请重新扫码");

        Assert.Contains("-464", text);
        Assert.Contains("登录状态失效", text);
    }

    [Fact]
    public void 成功码不返回任何提示()
    {
        Assert.Equal("", MiyousheApi.Explain(0));
    }
}
