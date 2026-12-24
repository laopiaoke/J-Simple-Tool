using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DragonButler.PluginContract;
using Miyoushe.Plugin.Protocol;

namespace Miyoushe.Plugin;

/// <summary>
/// 米游社插件（协议实现）。
///
/// <para>
/// <b>这个工程里的一切都不许回到主程序。</b>盐、UA、DS 签名、扫码要票、换 cookie_token、
/// 签到接口、设备指纹，全部住在 <c>Protocol/</c> 下面。主程序那边只留一张卡片和一句说明——
/// 米游社一改风控，换掉这个包就行，主程序一行不动。
/// </para>
///
/// <para>
/// <b>凭证不落盘。</b>这个类不存 cookie、不写设置、不开文件。每次要签都用主程序给的
/// <see cref="IPluginHostServices"/> 按句柄解出来，用完就随作用域丢掉。续期拿到的新
/// cookie 原样回写，插件这边不留第二份——留了就等于插件目录里有一份可离线使用的凭证。
/// </para>
/// </summary>
public sealed class MiyoushePlugin : IMiyoushePlugin, IHostBound
{
    /// <summary>插件身份。装两份的话主程序会按这个 Id 拒掉后一份。</summary>
    private static readonly Guid PluginId = Guid.Parse("6f1d5c9a-2b47-4e8a-9c31-8f0b1d6e5a70");

    private IPluginHostServices? _host;

    /// <inheritdoc />
    public Guid Id => PluginId;

    /// <inheritdoc />
    public string Name => "米游社";

    /// <inheritdoc />
    public string Version => PluginVersion;

    /// <summary>插件自己的版本号。改行为就加这个数，别动契约版本。</summary>
    internal const string PluginVersion = "0.1.2";

    /// <inheritdoc />
    public void Bind(IPluginHostServices host) => _host = host;

    /// <inheritdoc />
    public Task<PluginManifest> GetManifestAsync() => Task.FromResult(new PluginManifest
    {
        Name = Name,
        Version = Version,
        ContractVersion = ContractVersion.Current,
        EntryAssembly = "Miyoushe.Plugin.dll",
        EntryType = typeof(MiyoushePlugin).FullName!,
        Sha256 = "",
    });

    /// <inheritdoc />
    public async Task<AccountInfo> GetAccountInfoAsync(CredentialHandle handle, CancellationToken ct)
    {
        MiyousheCredential? cred = await LoadAsync(handle, ct).ConfigureAwait(false);
        if (cred == null || !cred.HasCookie)
            return new AccountInfo();

        // 昵称可能存在凭证里（上次登录时记下的），没有再问一次接口。
        // 查不到不影响任何事，所以失败就当没说，不抛。
        string nickname = cred.Nickname;
        if (nickname.Length == 0)
        {
            string? looked = await MiyousheApi.NicknameAsync(cred.CookieHeader(), ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(looked)) nickname = looked.Trim();
        }

        return new AccountInfo
        {
            Nickname = nickname,
            Uid = cred.Stuid,
            Level = 0,
        };
    }

    /// <inheritdoc />
    public LoginQrSession BeginQrLogin(QrWindowHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return new MiyousheQrSession(host, _host);
    }

    /// <inheritdoc />
    public async Task<CheckinResult> CheckinAsync(CredentialHandle handle, CancellationToken ct)
    {
        MiyousheCredential? cred = await LoadAsync(handle, ct).ConfigureAwait(false);
        if (cred == null || !cred.CanSign)
        {
            return new CheckinResult
            {
                Success = false,
                Details = new[] { "还没登录米游社。" },
            };
        }

        // 续期拿到的新 cookie 必须回写：不回写的话主程序手上那份会先过期，
        // 而插件这边按红线不留第二份，于是下次签到直接判「凭证失效」。
        SignOutcome outcome = await MiyousheSignService.RunAsync(
            cred,
            onSaved: fresh => SaveAsync(handle, fresh, ct),
            ct).ConfigureAwait(false);

        return new CheckinResult
        {
            Success = outcome.Ok,
            SignedSections = outcome.Ok ? 1 : 0,
            TotalSections = 1,
            Coins = outcome.Coin,
            Details = new[]
            {
                outcome.Message,
                outcome.Refreshed ? "顺手把凭证续了一次。" : "凭证没动。",
            },
        };
    }

    /// <inheritdoc />
    public async Task<RunReports> RunReportsAsync(CredentialHandle handle, CancellationToken ct)
    {
        CheckinResult today = await CheckinAsync(handle, ct).ConfigureAwait(false);
        return new RunReports
        {
            Today = today,
            Sections = new[] { Name + "：" + (today.Success ? "签上了" : "没签上") },
        };
    }

    /// <inheritdoc />
    public Task<PluginHealthStatus> GetHealthAsync()
    {
        // 自检不联网、不读凭证：健康的意思是「这个包自己没坏」，
        // 不是「米游社那边通不通」。后者一改风控就会红，红得没有信息量。
        bool bound = _host != null;
        return Task.FromResult(new PluginHealthStatus
        {
            Healthy = bound,
            Reason = bound ? "" : "宿主没有把凭证通道交过来，这个插件用不了。",
            Probes = new[]
            {
                "契约版本 " + ContractVersion.Current,
                bound ? "已拿到宿主凭证通道" : "没拿到宿主凭证通道",
                "白名单域名 " + MiyousheEndpoints.Allowed.Length + " 个",
            },
        });
    }

    /// <summary>
    /// 信封 → 明文凭证。**每个字段都要搬，尤其 <c>DeviceId</c>**。
    ///
    /// <para>
    /// 2026-12-10 真机实测踩过：这里漏掉 <c>DeviceId</c>，签到请求的
    /// <c>x-rpc-device_id</c> 就退化成按 cookie 算的固定串，和扫码那台设备对不上，
    /// 米游社回 <c>-502</c>（「Something went wrong」）——看着像服务端抽风，
    /// 其实是自己换了设备身份。抽成静态方法是为了让这条能被离线测试钉住。
    /// </para>
    /// </summary>
    public static MiyousheCredential FromEnvelope(MiyousheCredentialEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return new MiyousheCredential
        {
            Cookie = envelope.Cookie,
            Stoken = envelope.Stoken,
            Stuid = envelope.Stuid,
            Mid = envelope.Mid,
            Nickname = envelope.Nickname,
            DeviceId = envelope.DeviceId,
            At = envelope.SavedAt,
        };
    }

    /// <summary>把句柄换成一份明文凭证。没登录返回 null。</summary>
    private async Task<MiyousheCredential?> LoadAsync(CredentialHandle handle, CancellationToken ct)
    {
        if (_host == null || handle == CredentialHandle.None) return null;

        MiyousheCredentialEnvelope? envelope =
            await _host.OpenCredentialAsync(handle, ct).ConfigureAwait(false);

        return envelope == null ? null : FromEnvelope(envelope);
    }

    /// <summary>
    /// 回写刷新后的凭证。宿主没接住就算了——不回写只影响下次能不能续，不影响这次结果。
    ///
    /// <para>
    /// <b>必须原样带上 <c>DeviceId</c></b>：漏掉它等于在回写时抹掉那台设备身份，
    /// 下一次签到又会退回按 cookie 算的固定串（见 <see cref="FromEnvelope"/>）。
    /// </para>
    /// </summary>
    private async Task SaveAsync(CredentialHandle handle, MiyousheCredential cred, CancellationToken ct)
    {
        if (_host == null) return;

        try
        {
            await _host.SaveCredentialAsync(
                handle,
                new MiyousheCredentialEnvelope
                {
                    Cookie = cred.Cookie,
                    Stoken = cred.Stoken,
                    Stuid = cred.Stuid,
                    Mid = cred.Mid,
                    Nickname = cred.Nickname,
                    DeviceId = cred.DeviceId,
                    SavedAt = cred.At,
                },
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 回写失败不该让签到变成失败：签到已经成了，只是下次要重新扫一次码。
            System.Diagnostics.Debug.WriteLine("回写凭证没成：" + Redact.Line(ex.Message));
        }
    }
}
