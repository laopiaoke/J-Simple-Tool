using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DragonButler.Core.Miyoushe;
using Xunit;

namespace DragonButler.Core.Tests;

// 米游社测试的第二份。原来两个类跟 MiyousheTests.cs 挤在一个文件里，
// 那份到 33.9 KB 超过仓库 20 KB 闸门，按「状态与签到流程」这一层切出来。
// 日志集合的定义留在 MiyousheTests.cs（它属于那一组），这里只用 [Collection] 引用。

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
