using System;
using System.Threading;
using System.Threading.Tasks;
using DragonButler.Core.Miyoushe;

namespace DragonButler.App.Miyoushe;

/// <summary>
/// 迁移期的直连实现：搬的还是仓库里那套协议代码，只是摆到 <see cref="IMiyousheBackend"/> 后面。
///
/// <para>
/// <b>它不是插件，也不假装是。</b>存在的理由只有一个：插件还没跑通（发布私钥没有、
/// 包没发），而卡片上那句话不能落空。等插件能装上、能签到，这个类连同它底下的
/// <c>DragonButler.Core.Miyoushe</c> 一起删掉。已记进 B1 报告的「删净」清单。
/// </para>
///
/// <para>
/// <see cref="Source"/> 说的是真话——界面上会照它显示，用户能看到自己现在跑的是哪条路。
/// </para>
/// </summary>
internal sealed class DirectMiyousheBackend : IMiyousheBackend
{
    private readonly ICredentialStore _vault;

    public DirectMiyousheBackend() : this(new FileCredentialStore())
    {
    }

    public DirectMiyousheBackend(ICredentialStore vault) => _vault = vault;

    /// <inheritdoc />
    public string Source => "主程序里的直连代码（插件还没接上）";

    /// <inheritdoc />
    public Task<SignOutcome> SignInAsync(CancellationToken ct)
        => MiyousheSignService.RunAsync(_vault, null, ct);
}
