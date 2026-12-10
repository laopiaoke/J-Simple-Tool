using System;
using System.Threading;
using System.Threading.Tasks;
using DragonButler.Core.Miyoushe;
using DragonButler.PluginContract;

namespace DragonButler.Core.Plugins;

/// <summary>
/// 主程序这一侧的凭证通道：把 <see cref="CredentialVault"/> 包成插件能问的那只接口。
///
/// <para>
/// <b>这是红线的落点。</b>插件拿到的只有 <see cref="MiyousheCredentialEnvelope"/>——
/// 一份本次调用用的明文，方法返回就作废。保险库本体、路径、DPAPI 全部留在这边，
/// 插件包被拿走、被拆开，里面也没有可离线使用的 cookie。
/// </para>
///
/// <para>
/// <b>句柄与文件的映射是「一个文件一个句柄」。</b>当前只支持一个米游社账号，
/// 所以句柄的 Guid 由保险库路径稳定推出来：同一个账号在任何时候拿到的句柄都一样，
/// 换台机器路径变了句柄也就变了——这正好，跨机器的句柄本来就不该能用。
/// </para>
/// </summary>
public sealed class HostCredentialBroker : IPluginHostServices
{
    private readonly string _vaultPath;

    /// <summary>用默认保险库路径。</summary>
    public HostCredentialBroker() : this(CredentialVault.ResolvePath())
    {
    }

    /// <summary>指定保险库路径（测试用临时目录）。</summary>
    public HostCredentialBroker(string vaultPath)
    {
        _vaultPath = vaultPath;
        Handle = HandleFor(vaultPath);
    }

    /// <summary>
    /// 这个账号的句柄。<b>由保险库路径稳定推出来</b>，不是随机数：
    /// 同一个账号每次启动拿到的句柄都一样，插件可以把它记在自己的内存里做比较；
    /// 而换一台机器路径就变了、句柄跟着变，跨机器的句柄自然失效。
    /// </summary>
    public CredentialHandle Handle { get; }

    /// <summary>造一个句柄：路径的 SHA-256 前 16 字节当 Guid。</summary>
    private static CredentialHandle HandleFor(string vaultPath)
    {
        byte[] hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(vaultPath.ToLowerInvariant()));
        return new CredentialHandle { Id = new Guid(hash.AsSpan(0, 16)), AccountLabel = "米游社" };
    }

    /// <summary>
    /// 按句柄解出明文。<see cref="CredentialHandle.None"/> 或库里没东西都返回 <c>null</c>，
    /// <b>不抛</b>——「没登录」是正常状态。
    /// </summary>
    public Task<MiyousheCredentialEnvelope?> OpenCredentialAsync(CredentialHandle handle, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // 句柄不对就当没登录。不按句柄查表是有意的：当前只有一个账号，
        // 而「谁传了什么句柄都返回同一份凭证」会让句柄变成一个纯装饰。
        if (handle != CredentialHandle.None && handle.Id != Handle.Id)
            return Task.FromResult<MiyousheCredentialEnvelope?>(null);

        MiyousheCredential? credential = CredentialVault.Load(_vaultPath);
        if (credential == null || !credential.CanSign)
            return Task.FromResult<MiyousheCredentialEnvelope?>(null);

        return Task.FromResult<MiyousheCredentialEnvelope?>(new MiyousheCredentialEnvelope
        {
            Cookie = credential.Cookie,
            Stoken = credential.Stoken,
            Stuid = credential.Stuid,
            Mid = credential.Mid,
            Nickname = credential.Nickname,
            DeviceId = credential.DeviceId,
            SavedAt = credential.At,
        });
    }

    /// <summary>
    /// 首次登录：把插件扫到的明文写进保险库，交回一个句柄。
    ///
    /// <para>
    /// <b>句柄不带任何凭证明文</b>，只是这条路稳定的那个 Id（见 <see cref="Handle"/>）。
    /// 目前只支持一个账号，所以「新建」与「覆盖」是同一个动作——
    /// 这比假装支持多账号更诚实：多账号要动保险库的存储格式，那是另一轮的事。
    /// </para>
    /// </summary>
    public Task<CredentialHandle> CreateCredentialAsync(MiyousheCredentialEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ct.ThrowIfCancellationRequested();

        // 只有 cookie 的、或者只有 stoken + uid 的都收：后者是 2026-12-10 起的直签形态。
        if (string.IsNullOrWhiteSpace(envelope.Cookie)
            && (string.IsNullOrWhiteSpace(envelope.Stoken) || string.IsNullOrWhiteSpace(envelope.Stuid)))
            return Task.FromResult(CredentialHandle.None);

        CredentialVault.Save(_vaultPath, new MiyousheCredential
        {
            Cookie = envelope.Cookie,
            Stoken = envelope.Stoken,
            Stuid = envelope.Stuid,
            Mid = envelope.Mid,
            Nickname = envelope.Nickname,
            DeviceId = envelope.DeviceId,
            At = envelope.SavedAt == default ? DateTimeOffset.Now : envelope.SavedAt,
        });

        return Task.FromResult(Handle);
    }

    /// <summary>
    /// 回写刷新后的凭证。
    ///
    /// <para>
    /// <b>空 cookie 不写。</b>插件在一次失败的续期之后可能把 cookie 清空了再回写，
    /// 那样的写会让用户「忽然掉线」，而实际原因只是这一次网络不好。
    /// 空的写一律忽略，库里那份旧的原样留着。
    /// </para>
    /// </summary>
    public Task SaveCredentialAsync(
        CredentialHandle handle, MiyousheCredentialEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ct.ThrowIfCancellationRequested();

        // 判据与 CreateCredentialAsync 一致：空 cookie 但 stoken + uid 齐全的也要收，
        // 否则「只有 stoken」这条路的回写会被整份丢掉（device_id 也就永远补不上）。
        if (string.IsNullOrWhiteSpace(envelope.Cookie)
            && (string.IsNullOrWhiteSpace(envelope.Stoken) || string.IsNullOrWhiteSpace(envelope.Stuid)))
            return Task.CompletedTask;

        CredentialVault.Save(_vaultPath, new MiyousheCredential
        {
            Cookie = envelope.Cookie,
            Stoken = envelope.Stoken,
            Stuid = envelope.Stuid,
            Mid = envelope.Mid,
            Nickname = envelope.Nickname,
            DeviceId = envelope.DeviceId,
            At = envelope.SavedAt == default ? DateTimeOffset.Now : envelope.SavedAt,
        });

        return Task.CompletedTask;
    }
}
