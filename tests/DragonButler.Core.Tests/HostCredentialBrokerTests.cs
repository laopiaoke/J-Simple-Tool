using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DragonButler.Core.Miyoushe;
using DragonButler.Core.Plugins;
using DragonButler.PluginContract;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 主程序这一侧的凭证通道：插件要凭证时，这边给什么、给到什么程度。
///
/// <para>
/// <b>这一组是全库唯一能验「红线没破」的地方。</b>红线说不许插件持久化凭证、
/// 凭证只经句柄传递——但那是代码约定，没有运行时拦截。这里能验的是实际行为：
/// 句柄不等于明文、空 cookie 不会被写进去、写进去的能原样读回来。
/// </para>
/// </summary>
public sealed class HostCredentialBrokerTests : IDisposable
{
    private readonly string _dir;
    private readonly string _vaultPath;

    public HostCredentialBrokerTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "jst-broker-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dir);
        _vaultPath = Path.Combine(_dir, "miyoushe.secret");
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private HostCredentialBroker NewBroker() => new(_vaultPath);

    // ───────────────────── 句柄 ─────────────────────

    /// <summary>
    /// 同一个保险库路径必须拿到同一个句柄。插件可能把句柄记在内存里做比较，
    /// 每次启动都变的话，比较就永远不成立。
    /// </summary>
    [Fact]
    public void 同一个保险库路径给出同一个句柄()
    {
        CredentialHandle first = NewBroker().Handle;
        CredentialHandle second = NewBroker().Handle;

        Assert.Equal(first.Id, second.Id);
        Assert.NotEqual(Guid.Empty, first.Id);
    }

    /// <summary>换个路径就换句柄——跨机器的句柄本来就不该能用。</summary>
    [Fact]
    public void 换个保险库路径句柄就变()
    {
        CredentialHandle a = new HostCredentialBroker(Path.Combine(_dir, "a.secret")).Handle;
        CredentialHandle b = new HostCredentialBroker(Path.Combine(_dir, "b.secret")).Handle;

        Assert.NotEqual(a.Id, b.Id);
    }

    /// <summary>
    /// 句柄里不许出现任何凭证明文。这条看起来废话，但它守的正是红线：
    /// 有人「顺手」把 cookie 塞进 AccountLabel 做调试，这个断言会立刻红。
    /// </summary>
    [Fact]
    public void 句柄不携带任何凭证明文()
    {
        CredentialHandle handle = NewBroker().Handle;

        Assert.DoesNotContain("cookie", handle.AccountLabel, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", handle.AccountLabel, StringComparison.OrdinalIgnoreCase);
        Assert.True(handle.AccountLabel.Length < 20, "展示名不该是一条凭证的长度：" + handle.AccountLabel);
    }

    // ───────────────────── 读 ─────────────────────

    /// <summary>库里没东西时返回 null，不抛。「没登录」不是故障。</summary>
    [Fact]
    public async Task 没登录时读出来是null而不是抛()
    {
        HostCredentialBroker broker = NewBroker();

        MiyousheCredentialEnvelope? envelope =
            await broker.OpenCredentialAsync(broker.Handle, CancellationToken.None);

        Assert.Null(envelope);
    }

    /// <summary>句柄不对时返回 null。不按「谁传了什么句柄都给同一份」放行。</summary>
    [Fact]
    public async Task 句柄不认识时读出来是null()
    {
        HostCredentialBroker broker = NewBroker();
        await broker.CreateCredentialAsync(
            new MiyousheCredentialEnvelope { Cookie = "cookie_token=abc; ltuid=123" }, CancellationToken.None);

        MiyousheCredentialEnvelope? envelope = await broker.OpenCredentialAsync(
            new CredentialHandle { Id = Guid.NewGuid() }, CancellationToken.None);

        Assert.Null(envelope);
    }

    /// <summary>写进去的能原样读回来，一个字段不少。</summary>
    [Fact]
    public async Task 写进去的能原样读回来()
    {
        HostCredentialBroker broker = NewBroker();
        var original = new MiyousheCredentialEnvelope
        {
            Cookie = "cookie_token=CANARY01; ltuid=888888",
            Stoken = "STOKEN02",
            Stuid = "888888",
            Mid = "999999",
            Nickname = "测试昵称",
            SavedAt = new DateTimeOffset(2026, 12, 9, 21, 0, 0, TimeSpan.FromHours(8)),
        };

        CredentialHandle handle = await broker.CreateCredentialAsync(original, CancellationToken.None);
        MiyousheCredentialEnvelope? back = await broker.OpenCredentialAsync(handle, CancellationToken.None);

        Assert.NotNull(back);
        Assert.Equal(original.Cookie, back!.Cookie);
        Assert.Equal(original.Stoken, back.Stoken);
        Assert.Equal(original.Stuid, back.Stuid);
        Assert.Equal(original.Mid, back.Mid);
        Assert.Equal(original.Nickname, back.Nickname);
        Assert.Equal(original.SavedAt, back.SavedAt);
    }

    // ───────────────────── 写 ─────────────────────

    /// <summary>
    /// 空 cookie 不许覆盖已有凭证。插件在一次失败的续期之后可能回写一份空的，
    /// 那样的写会让用户「忽然掉线」，而真实原因只是这次网络不好。
    /// </summary>
    [Fact]
    public async Task 空cookie不覆盖已有凭证()
    {
        HostCredentialBroker broker = NewBroker();
        CredentialHandle handle = await broker.CreateCredentialAsync(
            new MiyousheCredentialEnvelope { Cookie = "cookie_token=KEEP; ltuid=1" }, CancellationToken.None);

        await broker.SaveCredentialAsync(
            handle, new MiyousheCredentialEnvelope { Cookie = "" }, CancellationToken.None);

        MiyousheCredentialEnvelope? back = await broker.OpenCredentialAsync(handle, CancellationToken.None);
        Assert.NotNull(back);
        Assert.Equal("cookie_token=KEEP; ltuid=1", back!.Cookie);
    }

    /// <summary>新建时给空 cookie 等于没登录：不写盘，句柄回 None。</summary>
    [Fact]
    public async Task 新建空cookie时句柄是None()
    {
        HostCredentialBroker broker = NewBroker();

        CredentialHandle handle = await broker.CreateCredentialAsync(
            new MiyousheCredentialEnvelope { Cookie = "  " }, CancellationToken.None);

        Assert.Equal(CredentialHandle.None, handle);
        Assert.False(File.Exists(_vaultPath), "空凭证不该在磁盘上留下文件。");
    }

    /// <summary>回写刷新后的 cookie：下一次读到的必须是新的那一份。</summary>
    [Fact]
    public async Task 回写之后读到的是新cookie()
    {
        HostCredentialBroker broker = NewBroker();
        CredentialHandle handle = await broker.CreateCredentialAsync(
            new MiyousheCredentialEnvelope { Cookie = "cookie_token=OLD; ltuid=1" }, CancellationToken.None);

        await broker.SaveCredentialAsync(
            handle,
            new MiyousheCredentialEnvelope { Cookie = "cookie_token=NEW; ltuid=1" },
            CancellationToken.None);

        MiyousheCredentialEnvelope? back = await broker.OpenCredentialAsync(handle, CancellationToken.None);
        Assert.Equal("cookie_token=NEW; ltuid=1", back!.Cookie);
    }

    /// <summary>
    /// 落到磁盘上的那份是加密的。<b>这条直接验收红线</b>：
    /// 明文的 cookie 值不许出现在保险库文件里。
    /// </summary>
    [Fact]
    public async Task 磁盘上看不到cookie明文()
    {
        HostCredentialBroker broker = NewBroker();
        await broker.CreateCredentialAsync(
            new MiyousheCredentialEnvelope { Cookie = "cookie_token=LEAKCANARY7777; ltuid=1" },
            CancellationToken.None);

        byte[] bytes = File.ReadAllBytes(_vaultPath);
        string asText = System.Text.Encoding.UTF8.GetString(bytes);

        Assert.DoesNotContain("LEAKCANARY7777", asText, StringComparison.Ordinal);
        Assert.DoesNotContain("cookie_token", asText, StringComparison.OrdinalIgnoreCase);
    }
}
