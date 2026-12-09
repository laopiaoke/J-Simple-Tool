using System;
using System.Threading;
using System.Threading.Tasks;
using DragonButler.PluginContract;

namespace DragonButler.Core.Tests;

// 插件测试的三个替身。原来挤在 PluginGateTests.cs 里，那份到 26.6 KB 超过仓库 20 KB 闸门，
// 按「被测对象 / 测试替身」切开。放 here 而不是新建命名空间：它们只在测试里用。
/// <summary>
/// 测试用插件。它<strong>不是</strong>米游社插件——只是最小可装载的实现，
/// 用来证明「闸门放行之后 ALC 里真的能建出实例」。
/// </summary>
public sealed class FakePlugin : IPluginBase
{
    public Guid Id { get; } = Guid.Parse("11111111-2222-3333-4444-555555555555");

    public string Name => "测试插件";

    public string Version => "1.0.0";
}

/// <summary>
/// 要凭证的测试插件：证明「装载时把宿主那只手交过去」这条路真的通了。
///
/// <para>
/// <b>为什么单独一个类而不是让 <see cref="FakePlugin"/> 实现 <see cref="IHostBound"/></b>：
/// 两条路都要有覆盖——不实现 <see cref="IHostBound"/> 的插件必须照常装得上，
/// 否则「我没要凭证」会变成一种装不上的理由。
/// </para>
/// </summary>
public sealed class HostBoundFakePlugin : IPluginBase, IHostBound
{
    public Guid Id { get; } = Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa");

    public string Name => "要凭证的测试插件";

    public string Version => "1.0.0";

    /// <summary>装载时拿到的宿主。没交过来的话这里是 null。</summary>
    public IPluginHostServices? Host { get; private set; }

    /// <summary>被绑定过几次。绑两次说明加载器重复调了。</summary>
    public int BindCount { get; private set; }

    public void Bind(IPluginHostServices host)
    {
        Host = host;
        BindCount++;
    }
}

/// <summary>
/// 什么都不做的宿主。只为证明「宿主真的被交过去了」——
/// 它要能凭据就露馅了：装载测试不该碰真保险库。
/// </summary>
public sealed class NoopHost : IPluginHostServices
{
    public static readonly NoopHost Instance = new();

    public Task<MiyousheCredentialEnvelope?> OpenCredentialAsync(CredentialHandle handle, CancellationToken ct)
        => Task.FromResult<MiyousheCredentialEnvelope?>(null);

    public Task<CredentialHandle> CreateCredentialAsync(MiyousheCredentialEnvelope envelope, CancellationToken ct)
        => Task.FromResult(CredentialHandle.None);

    public Task SaveCredentialAsync(
        CredentialHandle handle, MiyousheCredentialEnvelope envelope, CancellationToken ct) => Task.CompletedTask;
}
