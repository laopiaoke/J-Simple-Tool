using System;
using System.Threading;
using System.Threading.Tasks;
using Miyoushe.Plugin.Protocol;
using Xunit;

namespace DragonButler.Miyoushe.Plugin.Tests;

/// <summary>
/// 换票顺序与失败措辞。全部用替身，不联网——这条链路的形状（先谁后谁、
/// 都在哪停、失败时那句话里有什么）才是要钉住的东西。
/// </summary>
public sealed class TokenExchangeTests
{
    private static MiyousheCredential Cred(string stoken = "v2_dead_stoken", string mid = "1234567")
        => new() { Stoken = stoken, Mid = mid, Stuid = "987654", DeviceId = "device-from-scan" };

    private static Func<string, string, string, CancellationToken, Task<(int, int, string, string)>>
        PassportFails(int retcode = -100, string message = "登录状态失效，请重新登录")
        => (_, _, _, _) => Task.FromResult((200, retcode, message, ""));

    private static Func<string, string, string, CancellationToken, Task<(int, int, string, string)>>
        PassportGives(string token)
        => (_, _, _, _) => Task.FromResult((200, 0, "", token));

    private static Func<MiyousheCredential, CancellationToken, string?, Task<(bool, string, string)>>
        LegacyFails(string why = "版本号 2.90.1～2.117.0 挨个试过，都没换成 cookie_token")
        => (_, _, _) => Task.FromResult((false, "", why));

    private static Func<MiyousheCredential, CancellationToken, string?, Task<(bool, string, string)>>
        LegacyGives(string token)
        => (_, _, _) => Task.FromResult((true, token, ""));

    [Fact]
    public async Task passport_成了就用它_不再碰老路()
    {
        bool legacyTouched = false;

        MiyousheTokenExchange.Outcome outcome = await MiyousheTokenExchange.AcquireAsync(
            Cred(),
            "device-from-scan",
            PassportGives("passport_token"),
            (_, _, _) =>
            {
                legacyTouched = true;
                return Task.FromResult((true, "legacy_token", ""));
            },
            CancellationToken.None);

        Assert.Equal("passport_token", outcome.Token);
        Assert.Equal(MiyousheTokenExchange.Route.Passport, outcome.Via);
        Assert.False(legacyTouched);
    }

    [Fact]
    public async Task passport_失败才走老路()
    {
        MiyousheTokenExchange.Outcome outcome = await MiyousheTokenExchange.AcquireAsync(
            Cred(), "d", PassportFails(), LegacyGives("legacy_token"), CancellationToken.None);

        Assert.Equal("legacy_token", outcome.Token);
        Assert.Equal(MiyousheTokenExchange.Route.Legacy, outcome.Via);
    }

    [Fact]
    public async Task 两条都失败_两条的原因都在话里()
    {
        MiyousheTokenExchange.Outcome outcome = await MiyousheTokenExchange.AcquireAsync(
            Cred(), "d", PassportFails(-100), LegacyFails("老路也红"), CancellationToken.None);

        Assert.Equal("", outcome.Token);
        Assert.Equal(MiyousheTokenExchange.Route.None, outcome.Via);
        Assert.Contains("passport", outcome.Note);
        Assert.Contains("-100", outcome.Note);
        Assert.Contains("老路也红", outcome.Note);
    }

    [Fact]
    public async Task 没有stoken就直接说清楚_两路都不打()
    {
        bool touched = false;

        MiyousheTokenExchange.Outcome outcome = await MiyousheTokenExchange.AcquireAsync(
            Cred(stoken: ""),
            "d",
            (_, _, _, _) => { touched = true; return Task.FromResult((200, 0, "", "x")); },
            (_, _, _) => { touched = true; return Task.FromResult((true, "x", "")); },
            CancellationToken.None);

        Assert.Equal(MiyousheTokenExchange.Route.None, outcome.Via);
        Assert.Contains("没有 stoken", outcome.Note);
        Assert.False(touched);
    }

    [Fact]
    public async Task passport_抛异常不炸_退回老路()
    {
        MiyousheTokenExchange.Outcome outcome = await MiyousheTokenExchange.AcquireAsync(
            Cred(),
            "d",
            (_, _, _, _) => throw new HttpRequestException("连不上"),
            LegacyGives("legacy_token"),
            CancellationToken.None);

        Assert.Equal("legacy_token", outcome.Token);
        Assert.Equal(MiyousheTokenExchange.Route.Legacy, outcome.Via);
    }

    [Fact]
    public async Task 两条都抛异常_只返回一句人话不抛()
    {
        MiyousheTokenExchange.Outcome outcome = await MiyousheTokenExchange.AcquireAsync(
            Cred(),
            "d",
            (_, _, _, _) => throw new HttpRequestException("passport 连不上"),
            (_, _, _) => throw new HttpRequestException("老路也连不上"),
            CancellationToken.None);

        Assert.Equal(MiyousheTokenExchange.Route.None, outcome.Via);
        Assert.Contains("passport 连不上", outcome.Note);
        Assert.Contains("老路也连不上", outcome.Note);
    }

    [Fact]
    public async Task 取消要原样抛出去_不能当成换票失败吞掉()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            MiyousheTokenExchange.AcquireAsync(
                Cred(),
                "d",
                (_, _, _, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult((200, 0, "", ""));
                },
                LegacyGives("x"),
                cts.Token));
    }

    [Fact]
    public async Task 扫码那一次的device_id要传下去()
    {
        string seen = "";

        await MiyousheTokenExchange.AcquireAsync(
            Cred(),
            "device-from-scan",
            (_, _, device, _) =>
            {
                seen = device;
                return Task.FromResult((200, 0, "", "t"));
            },
            LegacyGives("x"),
            CancellationToken.None);

        Assert.Equal("device-from-scan", seen);
    }

    [Fact]
    public async Task 没传device_id就用凭证里记的那个()
    {
        string seen = "";

        await MiyousheTokenExchange.AcquireAsync(
            Cred(),
            deviceId: null,
            (_, _, device, _) =>
            {
                seen = device;
                return Task.FromResult((200, 0, "", "t"));
            },
            LegacyGives("x"),
            CancellationToken.None);

        Assert.Equal("device-from-scan", seen);
    }
}
