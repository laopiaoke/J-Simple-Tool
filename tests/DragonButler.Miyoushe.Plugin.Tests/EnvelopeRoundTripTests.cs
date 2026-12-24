using DragonButler.PluginContract;
using Miyoushe.Plugin;
using Miyoushe.Plugin.Protocol;
using Xunit;

namespace DragonButler.Miyoushe.Plugin.Tests;

/// <summary>
/// 信封 → 明文凭證的搬运。
/// <para>
/// 这组测试的由来是一次真机失败：<c>MiyoushePlugin.LoadAsync</c> 从信封还原时漏了
/// <c>DeviceId</c>，签到请求的 <c>x-rpc-device_id</c> 退化成按 cookie 算的固定串，
/// 与扫码那台设备对不上，米游社回 <c>-502</c>。界面写「已登录（缺签到凭证）」，
/// 日志写「没见过的错误码」，两个都不指向真因。
/// </para>
/// <para>
/// 断言方式是逐字段比对而不是只比 DeviceId：以后信封多一个字段，漏搬的话这里先红，
/// 不必等到真机再撞一次。
/// </para>
/// </summary>
public class EnvelopeRoundTripTests
{
    private static MiyousheCredentialEnvelope Sample() => new()
    {
        Cookie = "cookie_token=CT; ltuid=12345",
        Stoken = "v2_STOKEN_VALUE",
        Stuid = "12345",
        Mid = "67890",
        Nickname = "旅行者",
        DeviceId = "6d0f0b4e-1111-4c2a-9b3e-0123456789ab",
        SavedAt = new DateTimeOffset(2026, 12, 10, 17, 10, 34, TimeSpan.FromHours(8)),
    };

    [Fact]
    public void 信封里的每一个字段都要搬到凭证上()
    {
        MiyousheCredentialEnvelope envelope = Sample();

        MiyousheCredential cred = MiyoushePlugin.FromEnvelope(envelope);

        Assert.Equal(envelope.Cookie, cred.Cookie);
        Assert.Equal(envelope.Stoken, cred.Stoken);
        Assert.Equal(envelope.Stuid, cred.Stuid);
        Assert.Equal(envelope.Mid, cred.Mid);
        Assert.Equal(envelope.Nickname, cred.Nickname);
        Assert.Equal(envelope.DeviceId, cred.DeviceId);
        Assert.Equal(envelope.SavedAt, cred.At);
    }

    [Fact]
    public void 设备身份不能丢了丢了签到会被当成另一台机器()
    {
        MiyousheCredentialEnvelope envelope = Sample();

        MiyousheCredential cred = MiyoushePlugin.FromEnvelope(envelope);

        Assert.False(string.IsNullOrWhiteSpace(cred.DeviceId));
        // 反向钉住：退回按 cookie 算出来的那个值必须长得不一样，
        // 否则「丢了也没差别」会让这条断言失去意义。
        Assert.NotEqual(MiyousheApi.DeviceIdOf(cred.Cookie), cred.DeviceId);
    }

    [Fact]
    public void 信封传null要直接报错而不是给一份空凭证()
    {
        Assert.Throws<ArgumentNullException>(() => MiyoushePlugin.FromEnvelope(null!));
    }
}
