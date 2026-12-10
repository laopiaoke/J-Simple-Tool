using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DragonButler.Core.Miyoushe;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// v2 / B1 米游社这一块的单元测试。
///
/// <para>
/// 分四组：<b>凭证容器</b>（DPAPI 进出、坏文件降级）、<b>域名白名单</b>（
/// 「不许悄悄往陌生服务器发数据」的技术落点）、<b>脱敏</b>（日志里不许出现凭证）、
/// <b>流程</b>（没登录时不发请求、「凭证问题」的判定）。
/// </para>
///
/// <para>
/// <b>这一组测试里没有一个真凭证</b>：所有 cookie / stoken 都是 <c>FAKE-</c> 开头的假串，
/// 任务书写死的「测试代码不许硬编码真实 CK」在这里兑现。
/// </para>
/// </summary>
public sealed class MiyousheCredentialVaultTests : IDisposable
{
    private readonly string _dir;

    public MiyousheCredentialVaultTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dragon-b1-vault-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清不掉不影响结论。
        }
    }

    private string PathOf(string name) => Path.Combine(_dir, name);

    private static MiyousheCredential Fake(string cookie = "cookie_token=FAKE-COOKIE") => new()
    {
        Cookie = cookie,
        Stoken = "FAKE-STOKEN",
        Stuid = "100000001",
        Mid = "FAKE-MID",
        Nickname = "测试昵称",
        At = DateTimeOffset.Now,
    };

    [Fact]
    public void Save_然后_Load_能拿回同一份()
    {
        string path = PathOf("a.secret");
        CredentialVault.Save(path, Fake());

        MiyousheCredential? back = CredentialVault.Load(path);

        Assert.NotNull(back);
        Assert.Equal("cookie_token=FAKE-COOKIE", back!.Cookie);
        Assert.Equal("FAKE-STOKEN", back.Stoken);
        Assert.Equal("100000001", back.Stuid);
        Assert.Equal("FAKE-MID", back.Mid);
        Assert.Equal("测试昵称", back.Nickname);
    }

    [Fact]
    public void 落盘内容里看不到明文cookie()
    {
        string path = PathOf("b.secret");
        CredentialVault.Save(path, Fake("cookie_token=SECRET-LOOKING-VALUE"));

        byte[] raw = File.ReadAllBytes(path);

        // DPAPI 之后字节流里不该出现明文的任何一段。
        Assert.DoesNotContain("SECRET-LOOKING-VALUE", System.Text.Encoding.UTF8.GetString(raw));
    }

    [Fact]
    public void 文件头被改坏就当没有凭证()
    {
        string path = PathOf("c.secret");
        CredentialVault.Save(path, Fake());

        byte[] file = File.ReadAllBytes(path);
        file[0] ^= 0xFF;
        File.WriteAllBytes(path, file);

        Assert.Null(CredentialVault.Load(path));
    }

    [Fact]
    public void 版本号不认就当没有凭证()
    {
        string path = PathOf("d.secret");
        CredentialVault.Save(path, Fake());

        byte[] file = File.ReadAllBytes(path);
        BitConverter.GetBytes(99).CopyTo(file, 8);
        File.WriteAllBytes(path, file);

        Assert.Null(CredentialVault.Load(path));
    }

    [Fact]
    public void 文件不在就是null而不是抛异常()
    {
        Assert.Null(CredentialVault.Load(PathOf("根本没这个文件.secret")));
        Assert.False(CredentialVault.Exists(PathOf("根本没这个文件.secret")));
    }

    [Fact]
    public void 空凭据不许写进容器()
    {
        // 「空」从头到尾都不许写：cookie 空、stoken 空、uid 也空。
        // 2026-12-10 起「有 stoken + uid 但没 cookie_token」是可签到的合法形态，见下一条。
        Assert.Throws<ArgumentException>(() => CredentialVault.Save(PathOf("e.secret"), new MiyousheCredential()));
    }

    [Fact]
    public void 只有stoken加uid的凭据也能写进容器并且能签()
    {
        // 2026-12-10 真机实测：换 cookie_token 十条路全 -464，但扫码回包带 stoken + uid，
        // 拿它们拼 cookie 头可以直接签到。这条钉住「能签到 ≠ 必须有 cookie_token」。
        string path = PathOf("g.secret");
        var only = new MiyousheCredential
        {
            Stoken = "FAKE-STOKEN",
            Stuid = "100000001",
            At = DateTimeOffset.Now,
        };

        Assert.True(only.CanSign);
        Assert.False(only.HasCookie);

        CredentialVault.Save(path, only);

        MiyousheCredential? back = CredentialVault.Load(path);
        Assert.NotNull(back);
        Assert.Equal("FAKE-STOKEN", back!.Stoken);
        Assert.Equal("100000001", back.Stuid);
        Assert.Equal("", back.Cookie);
        Assert.True(back.CanSign);
    }

    [Fact]
    public void 删掉之后再读就是空()
    {
        string path = PathOf("f.secret");
        CredentialVault.Save(path, Fake());
        CredentialVault.Delete(path);

        Assert.Null(CredentialVault.Load(path));
    }
}

/// <summary>域名白名单：发出去之前必须先过这一关。</summary>
public sealed class MiyousheEndpointsTests
{
    [Theory]
    [InlineData("https://bbs-api.mihoyo.com/apihub/app/api/signIn")]
    [InlineData("https://bbs-api.miyoushe.com/apihub/app/api/signIn")]
    [InlineData("https://api-takumi.mihoyo.com/auth/api/getCookieAccountInfoBySToken")]
    [InlineData("https://passport-api.miyoushe.com/account/ma-cn-passport/app/createQRLogin")]
    public void 白名单里的地址放行(string url)
        => Assert.True(MiyousheEndpoints.IsAllowed(url));

    [Theory]
    [InlineData("https://bbs-api.mihoyo.com.evil.example/x")]
    [InlineData("https://example.com/")]
    [InlineData("http://bbs-api.mihoyo.com/x")]
    [InlineData("https://bbs-api.mihoyocom/x")]
    [InlineData("")]
    [InlineData(null)]
    public void 白名单外的地址拦下(string? url)
        => Assert.False(MiyousheEndpoints.IsAllowed(url));

    /// <summary>
    /// Core 侧是**迁移来源，只许删不许增**（架构红线）：实验 A 新增的
    /// <c>passport-api.mihoyo.com</c> 只加在插件侧那份白名单里，这里仍然是四个。
    /// 那条数字断言在插件测试工程里（<c>PassportExchangeTests</c>）。
    /// </summary>
    [Fact]
    public void 白名单只有四个域名()
        => Assert.Equal(4, MiyousheEndpoints.Allowed.Length);
}

/// <summary>脱敏：日志里不许出现凭证字段的真值。</summary>
public sealed class MiyousheRedactTests
{
    private const string CookieLine =
        "cookie_token_v2=v2_ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789; stoken=v2_SECRETSTOKEN; ltuid=123456789";

    [Fact]
    public void 凭证值被抹掉()
    {
        string masked = Redact.Line(CookieLine);

        Assert.DoesNotContain("v2_ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", masked);
        Assert.DoesNotContain("SECRETSTOKEN", masked);
        Assert.DoesNotContain("123456789", masked);
        Assert.Contains(Redact.Mask, masked);
    }

    [Fact]
    public void 抹掉之后不再被判为含凭证()
    {
        string masked = Redact.Line(CookieLine);
        Assert.False(Redact.ContainsSecret(masked));
    }

    [Fact]
    public void 原串会被判为含凭证()
        => Assert.True(Redact.ContainsSecret(CookieLine));

    [Fact]
    public void 能报出是哪几个字段漏了()
    {
        IReadOnlyList<string> fields = Redact.SecretFields(CookieLine);

        Assert.Contains("cookie_token_v2", fields);
        Assert.Contains("stoken", fields);
        Assert.Contains("ltuid", fields);
    }

    [Fact]
    public void 普通文字原样保留()
    {
        const string plain = "今天签到了 7 个版块，拿了 40 个米游币。";
        Assert.Equal(plain, Redact.Line(plain));
        Assert.False(Redact.ContainsSecret(plain));
    }

    [Fact]
    public void 有没有只报有无不报长度()
    {
        Assert.Equal("有", Redact.Presence("abc"));
        Assert.Equal("无", Redact.Presence(""));
        Assert.Equal("无", Redact.Presence(null));
    }

    // ===== URL 形态的凭证（2026-12-09 加）=====
    //
    // 换 cookie 的接口把 stoken/uid 放进了 query，于是「凭证」第一次以 URL 的形态
    // 出现在日志里。下面四条把这条通路钉死：整段 query 一律丢，不靠字段名逐个认识。

    private const string SwapUrl =
        "https://api-takumi.mihoyo.com/auth/api/getCookieAccountInfoBySToken?stoken=v2_URLSTOKEN&uid=100000001";

    [Fact]
    public void URL里的query整段丢掉()
    {
        string masked = Redact.Url(SwapUrl);

        Assert.DoesNotContain("URLSTOKEN", masked);
        Assert.DoesNotContain("100000001", masked);
        Assert.Contains("getCookieAccountInfoBySToken?", masked);
    }

    [Fact]
    public void URL抹过之后不再被判为含凭证()
    {
        Assert.False(Redact.ContainsSecret(Redact.Url(SwapUrl)));
    }

    [Fact]
    public void URL形态的uid也算凭证()
    {
        // 只有 uid、没有别的键：整串按 query 抹不掉（没有 ?），必须靠字段名认出来。
        Assert.True(Redact.ContainsSecret("uid=100000001"));
        Assert.True(Redact.ContainsSecret("?uid=100000001&mid=abc"));
    }

    [Fact]
    public void 没有query的地址只过字段抹除()
    {
        Assert.Equal(
            "https://bbs-api.mihoyo.com/post/wapi/getPostFull",
            Redact.Url("https://bbs-api.mihoyo.com/post/wapi/getPostFull"));
    }
}

/// <summary>
/// 「日志里不许出现任何凭证字段」这条要求的自动化断言。
///
/// <para>
/// <b>这是任务书第三部分第 4 条要求的落点。</b>做法不是「人工看一眼」：这里真的走一遍
/// 写日志的通路，把一条带着完整 cookie 头的记录写进临时文件，再把文件读回来逐字检查。
/// </para>
///
/// <para>
/// 这一组要改进程级环境变量（日志路径），所以用允许串行化的集合标记，
/// 免得和别的测试并行时互相踩。
/// </para>
/// </summary>
[Collection(MiyousheJournalCollection.Name)]
public sealed class MiyousheJournalTests : IDisposable
{
    private readonly string _dir;
    private readonly string? _original;

    public MiyousheJournalTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dragon-b1-log-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);

        _original = Environment.GetEnvironmentVariable(MiyousheJournal.PathVariable);
        Environment.SetEnvironmentVariable(MiyousheJournal.PathVariable, Path.Combine(_dir, "miyoushe.log"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(MiyousheJournal.PathVariable, _original);
        try
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void 写进去的凭证字段在文件里查不到()
    {
        const string detail =
            "签到失败 cookie_token_v2=v2_LEAKCANARY0001; stoken=v2_LEAKCANARY0002; ltuid=987654321";

        MiyousheJournal.Write("签到异常", detail);

        string whole = string.Join("\n", MiyousheJournal.ReadAll());

        Assert.NotEqual("", whole);
        Assert.DoesNotContain("LEAKCANARY0001", whole);
        Assert.DoesNotContain("LEAKCANARY0002", whole);
        Assert.DoesNotContain("987654321", whole);

        // 第二道闸：按字段名再扫一遍，命中即失败。
        //
        // 扫的是解析出来的字段值，不是原始行：JSON 会把 < 和 > 转成 \u003C / \u003E，
        // 拿原始行去比对会以为 <已隐藏> 还是个没抹干净的值。抹没抹干净要看解出来的文本。
        using var doc = System.Text.Json.JsonDocument.Parse(MiyousheJournal.ReadAll()[0]);
        Assert.False(Redact.ContainsSecret(doc.RootElement.GetProperty("detail").GetString()));
        Assert.False(Redact.ContainsSecret(doc.RootElement.GetProperty("what").GetString()));
    }

    [Fact]
    public void 每条记录都是合法的单行JSON()
    {
        MiyousheJournal.Write("签到完成", "7 个版块都签了。");

        IReadOnlyList<string> lines = MiyousheJournal.ReadAll();

        Assert.Single(lines);
        using var doc = System.Text.Json.JsonDocument.Parse(lines[0]);
        Assert.Equal("签到完成", doc.RootElement.GetProperty("what").GetString());
        Assert.Equal("7 个版块都签了。", doc.RootElement.GetProperty("detail").GetString());
    }

    /// <summary>
    /// 日志里「字段名 + 等号」这个形状全都不许出现。
    ///
    /// <para>
    /// <b>这条是 URL 形态凭证的总闸。</b>抹除时连等号一起吃掉了，所以判据可以简单到
    /// 「全库搜不到 <c>stoken=</c>」——不需要逐条正则去认值长什么样。键名表覆盖了
    /// 米游社现在用的全部凭证键，两侧都带 v2 别名；新加键名时两边一起加，别只改一边。
    /// </para>
    /// </summary>
    public static readonly string[] SecretEqualsKeys =
    {
        "stoken=", "stoken_v2=", "ltoken=", "ltoken_v2=",
        "cookie_token=", "cookie_token_v2=",
        "uid=", "stuid=", "ltuid=", "ltuid_v2=",
        "account_id=", "account_id_v2=",
        "mid=", "ltmid=", "ltmid_v2=", "account_mid_v2=",
        "login_ticket=", "ticket=", "ticket_v2=",
    };

    [Fact]
    public void 日志里不出现带等号的凭证键()
    {
        // 换 cookie 那条通路把凭证塞进了 URL，这是「凭证以 URL 形态出现」的入口。
        // 三种形状一次写全：query（? 开头、& 分隔）、请求头（; 分隔）、整串裸 query（无 ?）。
        const string detail =
            "换 cookie：GET https://api-takumi.mihoyo.com/auth/api/getCookieAccountInfoBySToken"
            + "?stoken=v2_LEAKURL0001&uid=100000002&mid=abcd1234"
            + " 头里带 stoken=v2_LEAKURL0001; mid=abcd1234; cookie_token=v2_LEAKURL0003; ticket=LEAKTICKET"
            + " 裸 query：stoken_v2=v2_LEAKURL0004&ltuid_v2=100000003&account_id=100000003"
            + "&login_ticket=LEAKLOGIN&stuid=100000003";

        MiyousheJournal.Write("换 cookie 失败", detail);

        string whole = string.Join("\n", MiyousheJournal.ReadAll());

        foreach (string key in SecretEqualsKeys)
        {
            Assert.DoesNotContain(key, whole);
        }

        Assert.DoesNotContain("LEAKURL0001", whole);
        Assert.DoesNotContain("LEAKURL0003", whole);
        Assert.DoesNotContain("LEAKURL0004", whole);
        Assert.DoesNotContain("100000002", whole);
        Assert.DoesNotContain("100000003", whole);
        Assert.DoesNotContain("abcd1234", whole);
        Assert.DoesNotContain("LEAKTICKET", whole);
        Assert.DoesNotContain("LEAKLOGIN", whole);

        // 第二道闸：解出来的正文再过一遍字段判定，防「键名没覆盖到」的漏网。
        using var doc = System.Text.Json.JsonDocument.Parse(MiyousheJournal.ReadAll()[0]);
        Assert.False(Redact.ContainsSecret(doc.RootElement.GetProperty("detail").GetString()));
    }

    [Fact]
    public void URL形态的凭证在整份日志里一处都不留()
    {
        // 模拟真机上会走到的两条记录：换 cookie 失败说明（带 URL）、续期失败说明（带 URL）。
        MiyousheJournal.Write(
            "扫码登录没换到 cookie",
            "stoken 换 cookie_token 没成。query stoken+uid→HTTP 200；"
            + "地址 https://api-takumi.mihoyo.com/auth/api/getCookieAccountInfoBySToken"
            + "?stoken=v2_LIVEURL0001&uid=100000004&mid=live1234");

        MiyousheJournal.Write(
            "续期失败",
            "GET https://api-takumi.mihoyo.com/auth/api/getCookieAccountInfoBySToken"
            + "?stoken=v2_LIVEURL0002&uid=100000005");

        string whole = string.Join("\n", MiyousheJournal.ReadAll());

        foreach (string key in SecretEqualsKeys)
        {
            Assert.DoesNotContain(key, whole);
        }

        Assert.DoesNotContain("LIVEURL0001", whole);
        Assert.DoesNotContain("LIVEURL0002", whole);
        Assert.DoesNotContain("100000004", whole);
        Assert.DoesNotContain("100000005", whole);
        Assert.DoesNotContain("live1234", whole);

        // 地址仍然要能看出来走的是哪个接口：路径必须留着。
        Assert.Contains("getCookieAccountInfoBySToken", whole);
    }

    [Fact]
    public void 中文不被转成转义码()
    {
        MiyousheJournal.Write("签到完成", "米游币 +40");

        string line = MiyousheJournal.ReadAll()[0];

        // 这份文件是给人看的：\u7b7e 这种写法等于没法看。
        Assert.Contains("签到完成", line);
        Assert.Contains("米游币", line);
    }
}
