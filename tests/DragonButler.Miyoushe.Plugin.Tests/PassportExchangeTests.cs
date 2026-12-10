using System.Text;
using Miyoushe.Plugin.Protocol;
using Xunit;

namespace DragonButler.Miyoushe.Plugin.Tests;

/// <summary>
/// passport 换票（实验 A）的纯逻辑断言。**不打网络**——这里断的是「发出去的字节对不对」，
/// 这种事在真机上只表现为一个 retcode，看不出是哪个字符错了。
/// </summary>
public sealed class PassportExchangeTests
{
    /// <summary>
    /// body 必须是紧凑 JSON、字段顺序固定、无空格。签名算的就是这串字节，
    /// 序列化器换个版本把顺序一变，验签就挂，而错误现场只有一个 retcode。
    /// </summary>
    [Fact]
    public void body_是紧凑_json_字段顺序固定()
    {
        string body = MiyoushePassportExchange.BuildBody("v2_abc", "1234567890");
        Assert.Equal(
            "{\"dst_token_type\":4,\"src_token\":{\"token\":\"v2_abc\",\"token_type\":1},\"mid\":\"1234567890\"}",
            body);
        Assert.DoesNotContain(" ", body);
    }

    [Fact]
    public void body_里的引号与反斜杠要被转义()
    {
        string body = MiyoushePassportExchange.BuildBody("a\"b", "c\\d");
        Assert.Contains("\"token\":\"a\\\"b\"", body);
        Assert.Contains("\"mid\":\"c\\\\d\"", body);
    }

    /// <summary>
    /// DS 的第二段必须是 6 位小写字母数字<b>字符串</b>。老实现 <c>DsAccount()</c> 给的是
    /// 10 万到 20 万的整数，两者相反，照搬会算出另一串哈希。
    /// </summary>
    [Theory]
    [InlineData(6)]
    [InlineData(1)]
    [InlineData(16)]
    public void nonce_长度与字符集对得上(int len)
    {
        string r = MiyoushePassportExchange.StringNonce(len);
        Assert.Equal(len, r.Length);
        Assert.All(r, c => Assert.True(
            (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'), "非法字符：" + c));
    }

    /// <summary>DS 形状：<c>t,r,md5(salt&amp;t&amp;r&amp;b=&lt;body&gt;&amp;q=)</c>，三段，逗号分隔。</summary>
    [Fact]
    public void ds_是三段且第二段是六位字符串()
    {
        string ds = MiyoushePassportExchange.Ds("{\"a\":1}");
        string[] parts = ds.Split(',');
        Assert.Equal(3, parts.Length);
        Assert.True(long.TryParse(parts[0], out long t));
        Assert.True(t > 1_700_000_000, "t 看上去不是秒级时间戳：" + parts[0]);
        Assert.Equal(6, parts[1].Length);
        Assert.Equal(32, parts[2].Length);
        Assert.All(parts[2], c => Assert.True((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')));
    }

    /// <summary>
    /// 同一份 body、同一秒内，DS 只该由 <c>r</c> 决定差异——这里只断言「每次算出来不一样」，
    /// 证明 nonce 没被写死成常量（写死过一次的 bug 就是这个形状）。
    /// </summary>
    [Fact]
    public void ds_每次的_nonce_不同()
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < 20; i++) seen.Add(MiyoushePassportExchange.Ds("{}").Split(',')[1]);
        Assert.True(seen.Count > 15, "20 次只出了 " + seen.Count + " 个不同 nonce");
    }

    /// <summary>盐是 passport 那把，不是签到那把，也不是 <c>SaltApp</c>。</summary>
    [Fact]
    public void 盐是_passport_那一把()
    {
        Assert.Equal("JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS", MiyoushePassportExchange.PassportSalt);
        Assert.NotEqual(MiyoushePassportExchange.PassportSalt, MiyousheDs.SaltApp);
        Assert.NotEqual(MiyoushePassportExchange.PassportSalt, MiyousheDs.SaltBbs);
    }

    /// <summary>换票地址必须在白名单里，否则 <c>MiyousheHttp</c> 会当场抛。</summary>
    [Fact]
    public void 换票地址在白名单里()
        => Assert.True(MiyousheEndpoints.IsAllowed(MiyoushePassportExchange.ExchangeUrl));

    /// <summary>
    /// 插件侧白名单是五个域名（四个迁移过来的 + 实验 A 加的 passport 族）。
    /// 这条数字断言的意思是「不许悄悄多开一个出口」：数字变了必须有人承认改过。
    /// </summary>
    [Fact]
    public void 插件白名单只有五个域名()
        => Assert.Equal(5, MiyousheEndpoints.Allowed.Length);

    /// <summary>五个里必须包含换票那台机器，且老四个都还在。</summary>
    [Fact]
    public void 插件白名单包含新旧全部出口()
    {
        Assert.Contains(MiyousheEndpoints.Bbs, MiyousheEndpoints.Allowed);
        Assert.Contains(MiyousheEndpoints.BbsBrand, MiyousheEndpoints.Allowed);
        Assert.Contains(MiyousheEndpoints.Passport, MiyousheEndpoints.Allowed);
        Assert.Contains(MiyousheEndpoints.QrPassport, MiyousheEndpoints.Allowed);
        Assert.Contains(MiyousheEndpoints.PassportApp, MiyousheEndpoints.Allowed);
    }
}
