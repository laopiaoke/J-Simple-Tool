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
        Assert.Throws<ArgumentException>(() => CredentialVault.Save(PathOf("e.secret"), Fake("")));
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

/// <summary>日志测试要串行（会改进程级环境变量）。</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MiyousheJournalCollection
{
    public const string Name = "miyoushe-journal";
}

/// <summary>状态对象：进 shell.json 的那一份，绝不能带凭证。</summary>
public sealed class MiyousheStatusTests
{
    [Fact]
    public void 没签过的时候描述是空串()
        => Assert.Equal("", new MiyousheStatus().DescribeLast());

    [Fact]
    public void 签过之后描述里带时间与结果()
    {
        var status = new MiyousheStatus();
        status.Record(new SignOutcome
        {
            Ok = true,
            Message = "7 个版块都签了。",
            At = DateTimeOffset.Now,
            Nickname = "旅行者",
        });

        string text = status.DescribeLast();

        Assert.Contains("上次：", text);
        Assert.Contains("7 个版块都签了。", text);
        Assert.True(status.HasRun);
        Assert.True(status.LastOk);
        Assert.Equal("旅行者", status.Nickname);
    }

    [Fact]
    public void 结果里混进凭证也会被抹掉()
    {
        var status = new MiyousheStatus();
        status.Record(new SignOutcome
        {
            Ok = false,
            Message = "服务端回了 cookie_token_v2=v2_STATUSLEAK; ltuid=555",
            At = DateTimeOffset.Now,
        });

        Assert.DoesNotContain("STATUSLEAK", status.LastResult);
        Assert.DoesNotContain("555", status.LastResult);
    }

    [Fact]
    public void 默认是关着的()
    {
        // 联网动作不该出厂就替用户打开。
        Assert.False(new MiyousheStatus().Enabled);
    }
}

/// <summary>
/// 签到流程：没登录就停、别发请求；凭证类失败要能和别的失败分开。
/// </summary>
public sealed class MiyousheSignServiceTests
{
    /// <summary>记账用的假通道：不落盘，只数被调了几次。</summary>
    private sealed class CountingStore : ICredentialStore
    {
        private readonly MiyousheCredential? _credential;

        public CountingStore(MiyousheCredential? credential) => _credential = credential;

        public int Loads { get; private set; }

        public int Saves { get; private set; }

        public MiyousheCredential? Load()
        {
            Loads++;
            return _credential;
        }

        public void Save(MiyousheCredential credential) => Saves++;
    }

    [Fact]
    public async Task 没有凭证就直接说没登录不发请求()
    {
        var store = new CountingStore(null);

        SignOutcome outcome = await MiyousheSignService.RunAsync(store, null, CancellationToken.None);

        Assert.False(outcome.Ok);
        Assert.True(outcome.NeedLogin);
        Assert.Equal(1, store.Loads);
        Assert.Equal(0, store.Saves);
        Assert.Contains("登录", outcome.Message);
    }

    [Fact]
    public async Task 凭证里没有cookie也算没登录()
    {
        var store = new CountingStore(new MiyousheCredential { Stoken = "FAKE-STOKEN" });

        SignOutcome outcome = await MiyousheSignService.RunAsync(store, null, CancellationToken.None);

        Assert.True(outcome.NeedLogin);
        Assert.Equal(0, store.Saves);
    }

    [Theory]
    [InlineData("登录态过期了，重新扫一次码。", true)]
    [InlineData("401：凭证不被认。", true)]
    [InlineData("米游社觉得这台设备有点可疑（-3503）", false)]
    [InlineData("已经签过了。", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void 只有凭证类失败才要求重新登录(string? message, bool expected)
        => Assert.Equal(expected, MiyousheSignService.IsCredentialProblem(message));
}

/// <summary>扫码会话的倒计时与过期判定。</summary>
public sealed class MiyousheQrSessionTests
{
    [Fact]
    public void 刚建出来的会话剩余时间是有效时长减余量()
    {
        var session = new MiyousheQr.Session { CreatedAt = DateTimeOffset.Now };

        Assert.InRange(session.RemainingSeconds,
            MiyousheQr.LifetimeSeconds - MiyousheQr.SafetyMarginSeconds - 2,
            MiyousheQr.LifetimeSeconds - MiyousheQr.SafetyMarginSeconds);
        Assert.False(session.Expired);
    }

    [Fact]
    public void 过期之后剩余是0不是负数()
    {
        var session = new MiyousheQr.Session
        {
            CreatedAt = DateTimeOffset.Now.AddSeconds(-(MiyousheQr.LifetimeSeconds + 30)),
        };

        Assert.Equal(0, session.RemainingSeconds);
        Assert.True(session.Expired);
    }

    [Fact]
    public void appid必须是App端那个()
    {
        // 换成论坛的 bll8iq97uem 会回 -3005，看不出哪里错了。
        Assert.Equal("ddxf5qt290cg", MiyousheQr.AppId);
    }

    [Fact]
    public void 回包里没有tokens键时诊断说没有而不是说空()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"status":"Confirmed","user_info":{"nickname":"甲","uid":"100000001"}}
            """);

        var cred = MiyousheQr.ParseConfirmed(doc.RootElement, out _);

        Assert.NotNull(cred);
        Assert.Contains("没有 tokens", cred!.Diagnostic);
        Assert.DoesNotContain("（一个都没有）", cred.Diagnostic);
    }

    [Fact]
    public void tokens是空数组与没有这个键要分得开()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""{"tokens":[]}""");

        var cred = MiyousheQr.ParseConfirmed(doc.RootElement, out _);

        Assert.Contains("tokens 有 0 项", cred!.Diagnostic);
    }

    [Fact]
    public void 回包里只有stoken时诊断说清楚了有什么没什么()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"tokens":[{"name":"stoken","token":"FAKE-STOKEN-VALUE"}],
             "user_info":{"nickname":"甲","uid":"100000001"}}
            """);

        var cred = MiyousheQr.ParseConfirmed(doc.RootElement, out _);

        Assert.NotNull(cred);
        Assert.Equal("FAKE-STOKEN-VALUE", cred!.Stoken);
        Assert.Equal("100000001", cred.Stuid);
        Assert.Equal("", cred.Cookie);
        Assert.Contains("stoken", cred.Diagnostic);
        Assert.Contains("cookie_token 无", cred.Diagnostic);
    }

    [Fact]
    public void 现行回包用token_type报类型而不是name()
    {
        // 2026-12-09 真机实测：tokens 项里只有 token_type 和 token 两个键，没有 name。
        // 按 name 读会得到空名字，于是 stoken 认不出来、整趟登录白扫（B1 真跑验证当场栽在这）。
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"status":"Confirmed",
             "tokens":[{"token_type":1,"token":"TYPE-ST-AAA"},
                       {"token_type":4,"token":"TYPE-CT-BBB"}],
             "user_info":{"nickname":"甲","uid":"100000001","mid":"MID-X"}}
            """);

        var cred = MiyousheQr.ParseConfirmed(doc.RootElement, out _);

        Assert.NotNull(cred);
        Assert.Equal("TYPE-ST-AAA", cred!.Stoken);
        Assert.Contains("cookie_token=TYPE-CT-BBB", cred.Cookie);
        Assert.Equal("100000001", cred.Stuid);
        Assert.Equal("MID-X", cred.Mid);
    }

    [Theory]
    [InlineData(1, "stoken")]
    [InlineData(2, "ltoken")]
    [InlineData(4, "cookie_token")]
    [InlineData(7, "token_type=7")]
    public void token_type的数字翻译成字段名且认不出时原样带出(int type, string expect)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(
            "{\"t\":" + type.ToString() + "}");

        Assert.Equal(expect, MiyousheQr.TokenTypeName(doc.RootElement.GetProperty("t")));
    }

    [Fact]
    public void 认不出的token_type不许当成stoken()
    {
        // 认错字段比认不出来更糟：会拿 ltoken 去换 cookie_token，回 -3503，看着像风控。
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"tokens":[{"token_type":9,"token":"MYSTERY-TOKEN"}],
             "user_info":{"nickname":"甲","uid":"100000001"}}
            """);

        var cred = MiyousheQr.ParseConfirmed(doc.RootElement, out _);

        Assert.Equal("", cred!.Stoken);
        Assert.Contains("token_type=9", cred.Diagnostic);
    }

    [Fact]
    public void 换cookie时先走query那套()
    {
        // 2026-12-09 真机扫码实测：只塞 Cookie 头的三套全被拒——两套回 -464
        // （服务端「压根没看到 stoken」），一套回 -100。所以 query 形状必须排第一。
        var cred = new MiyousheQr.ScannedCredential { Stoken = "ST-1", Stuid = "UID-1", Mid = "MID-1" };

        var candidates = MiyousheQr.SwapCandidates(cred).ToList();

        Assert.Equal("query stoken+uid", candidates[0].Name);
        Assert.Equal("stoken=ST-1&uid=UID-1", candidates[0].Query);
        Assert.Equal("stoken=ST-1; mid=MID-1", candidates[0].Cookie);
        Assert.Equal(5, candidates.Count);
        // 前两套走 query，后三套退回 Cookie 头当对照
        Assert.Equal(2, candidates.Count(c => c.Query.Length > 0));
        // 每一套都得有 stoken，否则等于拿空串去撞接口
        Assert.All(candidates, c => Assert.True(
            c.Query.Contains("stoken=ST-1") || c.Cookie.Contains("stoken=ST-1")));
    }

    [Fact]
    public void 换cookie的裸键那套排在query后面当对照()
    {
        var cred = new MiyousheQr.ScannedCredential { Stoken = "ST-1", Stuid = "UID-1", Mid = "MID-1" };

        var candidates = MiyousheQr.SwapCandidates(cred).ToList();

        Assert.Equal("裸键 stoken+mid+stuid", candidates[2].Name);
        Assert.Equal("stoken=ST-1; mid=MID-1; stuid=UID-1", candidates[2].Cookie);
        Assert.Equal("", candidates[2].Query);
    }

    [Fact]
    public void 换cookie的第二轮改用网页身份()
    {
        // 2026-12-09：App 身份五套拼法清一色回 -464，对照 AUTO-MAS 后确认它自称的是网页
        // （client_type=5、miHoYoBBS UA、带 Origin/Referer、不带 DS）。第六套起换身份，
        // 键形状沿用参考实现真跑通过的那一个，别把五种形状再重放一遍。
        var cred = new MiyousheQr.ScannedCredential { Stoken = "ST-1", Stuid = "UID-1", Mid = "MID-1" };

        var plan = MiyousheQr.SwapPlan(cred).ToList();

        Assert.Equal(6, plan.Count);
        // 前五套仍是 App 身份，一套不改——日志靠「同一形状两种身份结果不同」定位层次
        Assert.All(plan.Take(5), p => Assert.False(p.Web));
        Assert.Equal("query stoken+uid", plan[0].Name);

        var web = plan[5];
        Assert.True(web.Web);
        Assert.Equal("网页身份 裸键 stoken+mid+stuid", web.Name);
        Assert.Equal("stoken=ST-1; mid=MID-1; stuid=UID-1", web.Cookie);
        Assert.Equal("", web.Query);
    }

    [Fact]
    public void 换cookie的请求头必须带裸mid和stuid()
    {
        // 只给 ltmid_v2 / ltuid 这类 v2 别名，接口回 -100「登录状态失效」，
        // 看着像 token 过期，其实是不认这台设备。参考实现发的是 stoken + mid + stuid。
        var cred = new MiyousheQr.ScannedCredential
        {
            Stoken = "ST-1",
            Stuid = "UID-1",
            Mid = "MID-1",
        };

        string cookie = MiyousheQr.SwapCookie(cred);

        Assert.Contains("stoken=ST-1", cookie);
        Assert.Contains("; mid=MID-1", cookie);
        Assert.Contains("; stuid=UID-1", cookie);
        // 别名不能删：签到接口吃的是它们
        Assert.Contains("ltmid_v2=MID-1", cookie);
        Assert.Contains("account_id_v2=UID-1", cookie);
    }

    [Fact]
    public void 没有mid时不拼mid键()
    {
        var cred = new MiyousheQr.ScannedCredential { Stoken = "ST-2", Stuid = "UID-2" };

        string cookie = MiyousheQr.SwapCookie(cred);

        Assert.DoesNotContain("mid=", cookie);
        Assert.Contains("stuid=UID-2", cookie);
    }

    [Fact]
    public void 扫码回包里的need_realperson被读出来()
    {
        // -464 的原文是「或前往 user.mihoyo.com 完成操作」，说的就是这面旗。
        // 读不出来，用户就只能对着「重扫一次」反复试。
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"status":"Confirmed","need_realperson":true,
             "tokens":[{"token_type":1,"token":"ST-REAL"}],
             "user_info":{"nickname":"乙","uid":"100000009","mid":"MID-REAL"}}
            """);

        var cred = MiyousheQr.ParseConfirmed(doc.RootElement, "DEV-1", out _);

        Assert.True(cred!.NeedRealPerson);
        Assert.Equal("DEV-1", cred.DeviceId);
        Assert.Contains("need_realperson", cred.Diagnostic);
    }

    [Fact]
    public void 没这面旗时不误报要实名()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"status":"Confirmed","tokens":[{"token_type":1,"token":"ST-OK"}],
             "user_info":{"uid":"100000010","mid":"MID-OK"}}
            """);

        var cred = MiyousheQr.ParseConfirmed(doc.RootElement, out _);

        Assert.False(cred!.NeedRealPerson);
        Assert.DoesNotContain("need_realperson", cred.Diagnostic);
    }

    [Fact]
    public void 换cookie失败时464要说清是身份或实名而不是过期()
    {
        // -464 混在「重扫一次」里报，等于把「号要补手续」说成「token 过期」——
        // 用户会一直重扫，永远扫不好。
        var cred = new MiyousheQr.ScannedCredential { Stoken = "ST-1", Stuid = "UID-1", NeedRealPerson = true };

        string real = MiyousheQr.SwapFailure("query stoken+uid", -464, "请使用最新版本产品", cred);
        Assert.Contains("-464", real);
        Assert.Contains("实名", real);

        var plain = new MiyousheQr.ScannedCredential { Stoken = "ST-1", Stuid = "UID-1" };
        string other = MiyousheQr.SwapFailure("query stoken+uid", -464, "请使用最新版本产品", plain);
        Assert.Contains("客户端身份", other);
        Assert.DoesNotContain("实名", other);
    }

    [Fact]
    public void 诊断里一个凭证字符都不许出现()
    {
        // 这段 JSON 的每个 token 值都是独一无二的串，跑完在诊断里搜一遍，一个都不许有。
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"tokens":[{"name":"cookie_token","token":"CT-UNIQUE-AAA"},
                       {"name":"stoken_v2","token":"ST-UNIQUE-BBB"},
                       {"name":"ltoken","token":"LT-UNIQUE-CCC"}],
             "user_info":{"nickname":"甲","uid":"UID-UNIQUE-DDD","mid":"MID-UNIQUE-EEE"}}
            """);

        var cred = MiyousheQr.ParseConfirmed(doc.RootElement, out _);

        Assert.NotNull(cred);
        foreach (string secret in new[] { "CT-UNIQUE-AAA", "ST-UNIQUE-BBB", "LT-UNIQUE-CCC",
                                          "UID-UNIQUE-DDD", "MID-UNIQUE-EEE" })
        {
            Assert.DoesNotContain(secret, cred!.Diagnostic);
            Assert.DoesNotContain(secret, cred.ToString());
        }
        Assert.False(Redact.ContainsSecret(cred!.Diagnostic));
    }

    [Theory]
    [InlineData("v2_STOKEN", "100000001", "", "ltmid")]      // v2_ 缺 ltmid：立刻停，别去触网
    [InlineData("v2_STOKEN", "100000001", "MID-1", "")]      // 齐了：放行
    [InlineData("v2_STOKEN", "", "MID-1", "没有 uid")]       // uid 缺了同样换不了
    [InlineData("plain_token", "", "MID-1", "没有 uid")]     // 老式 stoken 也要 uid
    [InlineData("", "100000001", "MID-1", "没有 stoken")]
    public void 换不了cookie_token的情况立刻说停(string stoken, string stuid, string mid, string expect)
    {
        // 返回非空 = 调用方不许发请求。这条断言的价值就在于「不许触网」是纯函数判的。
        var cred = new MiyousheQr.ScannedCredential { Stoken = stoken, Stuid = stuid, Mid = mid };

        string blocker = MiyousheQr.SwapBlocker(cred);

        if (expect.Length == 0) Assert.Equal("", blocker);
        else Assert.Contains(expect, blocker);
    }

    [Fact]
    public void 老式stoken不要求ltmid()
    {
        // v1 时期的 stoken 没有 ltmid 这回事，硬要求它会把自己的老用户挡在门外。
        var cred = new MiyousheQr.ScannedCredential
        {
            Stoken = "plain_token",
            Stuid = "100000001",
            Mid = "",
        };

        Assert.Equal("", MiyousheQr.SwapBlocker(cred));
    }

    [Fact]
    public void 凭证齐了就该放行去换()
    {
        var cred = new MiyousheQr.ScannedCredential
        {
            Stoken = "v2_STOKEN",
            Stuid = "100000001",
            Mid = "MID-1",
        };

        Assert.Equal("", MiyousheQr.SwapBlocker(cred));
    }
}

/// <summary>Cookie 头怎么拼、对象怎么说话（不许吐真值）。</summary>
public sealed class MiyousheCredentialTests
{
    private static MiyousheCredential Full() => new()
    {
        Cookie = "cookie_token=FAKE-COOKIE",
        Stoken = "FAKE-STOKEN",
        Stuid = "100000001",
        Mid = "FAKE-MID",
    };

    [Fact]
    public void 头里带上cookie与账号标识()
    {
        string header = Full().CookieHeader();

        Assert.Contains("cookie_token=FAKE-COOKIE", header);
        Assert.Contains("ltuid=100000001", header);
        Assert.Contains("account_id_v2=100000001", header);
        Assert.Contains("ltmid=FAKE-MID", header);
        Assert.Contains("stoken=FAKE-STOKEN", header);
    }

    [Fact]
    public void 缺哪样就不拼哪样()
    {
        var only = new MiyousheCredential { Cookie = "cookie_token=FAKE-COOKIE" };
        string header = only.CookieHeader();

        Assert.Equal("cookie_token=FAKE-COOKIE", header);
        Assert.False(only.CanRefresh);
    }

    [Fact]
    public void 打印出来不吐真值()
    {
        string text = Full().ToString();

        Assert.DoesNotContain("FAKE-COOKIE", text);
        Assert.DoesNotContain("FAKE-STOKEN", text);
        Assert.DoesNotContain("100000001", text);
    }
}
