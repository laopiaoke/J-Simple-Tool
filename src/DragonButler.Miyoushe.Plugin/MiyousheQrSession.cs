using System;
using System.Threading;
using System.Threading.Tasks;
using DragonButler.PluginContract;

namespace Miyoushe.Plugin;

/// <summary>
/// 一次扫码登录（契约里的 <see cref="LoginQrSession"/> 落地）。
///
/// <para>
/// <b>要票在构造函数里做，轮询在 <see cref="PollAsync"/> 里做。</b>这样调用方拿到的
/// 那一刻，码已经在屏幕上了；轮询只负责「问一次、立刻返回」，
/// 不阻塞等人扫。
/// </para>
///
/// <para>
/// <b>确认之后立刻换 cookie。</b>米游社回包里经常只有 stoken 没有 cookie_token，
/// 而签到要的是 cookie。这一步放在插件里做——它是协议的一部分，
/// 主程序不该知道「stoken 要先换一次」这件事。
/// </para>
/// </summary>
internal sealed class MiyousheQrSession : LoginQrSession
{
    private readonly QrWindowHost _host;
    private readonly IPluginHostServices? _services;
    private Protocol.MiyousheQr.Session? _session;
    private Protocol.MiyousheQr.ScannedCredential? _scanned;
    private string _fallbackNote = "";
    private bool _disposed;

    internal MiyousheQrSession(QrWindowHost host, IPluginHostServices? services)
    {
        _host = host;
        _services = services;

        // 要票是同步的（几十毫秒的网络往返），失败就把话说清楚、让宿主关窗。
        // 失败之后 PollAsync 一律返回 Failed，不会假装还在等。
        try
        {
            (Protocol.MiyousheQr.Session? session, string why) =
                Protocol.MiyousheQr.CreateAsync(CancellationToken.None).GetAwaiter().GetResult();

            if (session == null)
            {
                _host.SetStatus?.Invoke(why.Length > 0 ? why : "没能要到二维码。");
                return;
            }

            _session = session;

            bool[,]? matrix = Protocol.QrCode.Encode(session.Url);
            byte[] png = Protocol.QrPng.Render(matrix);
            if (png.Length == 0)
            {
                _host.SetStatus?.Invoke("二维码画不出来，换一次试试。");
                return;
            }

            _host.Show?.Invoke(new QrImage { Png = png, PixelSize = 320 });
            _host.SetStatus?.Invoke("用米游社 App 扫一下。");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // 网络层直接崩：这句要能让用户知道是「连不上」而不是「码过期了」。
            _host.SetStatus?.Invoke("连不上米游社：" + Protocol.Redact.Line(ex.Message));
        }
    }

    /// <inheritdoc />
    public override async Task<QrPollResult> PollAsync(CancellationToken ct)
    {
        if (_disposed)
            return new QrPollResult { State = QrLoginState.Canceled, Message = "已经放弃了这次扫码。" };

        if (_session == null)
            return new QrPollResult { State = QrLoginState.Failed, Message = "二维码没生成出来。" };

        if (_session.Expired)
            return new QrPollResult { State = QrLoginState.Expired, Message = "二维码过期了，重新点一次「扫码登录」。" };

        (Protocol.MiyousheQr.QrState state, Protocol.MiyousheQr.ScannedCredential? scanned, string reason) =
            await Protocol.MiyousheQr.PollAsync(_session, ct).ConfigureAwait(false);

        switch (state)
        {
            case Protocol.MiyousheQr.QrState.Created:
                return new QrPollResult { State = QrLoginState.Waiting, Message = "等手机扫。" };

            case Protocol.MiyousheQr.QrState.Scanned:
                _host.SetStatus?.Invoke("扫到了，在手机上点一下确认。");
                return new QrPollResult { State = QrLoginState.Scanned, Message = "扫到了，等手机上确认。" };

            case Protocol.MiyousheQr.QrState.Canceled:
                return new QrPollResult { State = QrLoginState.Canceled, Message = "手机上取消了。" };

            case Protocol.MiyousheQr.QrState.Expired:
                return new QrPollResult { State = QrLoginState.Expired, Message = "二维码过期了，重新点一次。" };

            case Protocol.MiyousheQr.QrState.Failed:
                return new QrPollResult { State = QrLoginState.Failed, Message = reason.Length > 0 ? reason : "这一轮出错了。" };

            case Protocol.MiyousheQr.QrState.Confirmed:
                _scanned = scanned;
                return await ConfirmedAsync(scanned, ct).ConfigureAwait(false);

            default:
                // Unknown：这轮什么都没问到，继续轮询就行，不打断用户。
                return new QrPollResult { State = QrLoginState.Waiting, Message = "" };
        }
    }

    /// <summary>确认之后：把回包里的东西变成一份能签到的凭证，交给主程序保管。</summary>
    private async Task<QrPollResult> ConfirmedAsync(
        Protocol.MiyousheQr.ScannedCredential? scanned, CancellationToken ct)
    {
        if (scanned == null)
            return new QrPollResult { State = QrLoginState.Failed, Message = "回包里没有凭证。" };

        // 回包只有 stoken 是常态，这时候必须换一次 cookie_token 才能签到。
        // 换不成要说清是「换不到」而不是「登录失败」——用户会去重新扫，白扫一次。
        if (scanned.Cookie.Length == 0)
        {
            if (scanned.Stoken.Length == 0)
            {
                return new QrPollResult
                {
                    State = QrLoginState.Failed,
                    Message = "登录成功了，但回包里既没有 cookie 也没有 stoken，签到用不了。"
                             + "这通常是米游社侧改了回包，需要更新插件。",
                };
            }

            _host.SetStatus?.Invoke("登录成功，正在换签到要用的凭证…");

            var credential = new Protocol.MiyousheCredential
            {
                Stoken = scanned.Stoken,
                Stuid = scanned.Stuid,
                Mid = scanned.Mid,
                Nickname = scanned.Nickname,
                DeviceId = scanned.DeviceId,
                At = DateTimeOffset.Now,
            };

            // 必须带上扫码那一次的 device_id：换一个服务端就把请求当成另一台设备（-464 / -3503）。
            //
            // 两条路，顺序写在 MiyousheTokenExchange 里：先 passport（一次），
            // 不行再走老路（版本阶梯）。实验 A 证明 passport 对死 stoken 会如实回 -100
            // ——那条信息比老路的 -464 有用得多，所以先问它。
            Protocol.MiyousheTokenExchange.Outcome exchange =
                await Protocol.MiyousheTokenExchange.AcquireAsync(
                    credential,
                    _session?.DeviceId,
                    Protocol.MiyoushePassportExchange.ExchangeAsync,
                    Protocol.MiyousheApi.RefreshCookieTokenAsync,
                    ct).ConfigureAwait(false);

            string fresh = exchange.Token;
            string why = exchange.Note;
            bool ok = exchange.Via != Protocol.MiyousheTokenExchange.Route.None;

            if (!ok || fresh.Length == 0)
            {
                // 换不到 cookie_token 不等于登录失败：手上已经有 stoken 与 uid，
                // 拿它们拼 cookie 头一样能试签到。之前这里直接判 Failed，用户白扫一次码；
                // 2026-12-10 实测十条换法全 -464 之后改成「存下来，直签试试」。
                if (scanned.Stoken.Length == 0 || scanned.Stuid.Length == 0)
                {
                    return new QrPollResult
                    {
                        State = QrLoginState.Failed,
                        Message = "扫码成了，但换签到凭证没成，回包里也没有 stoken，签到用不了："
                                  + (why.Length > 0 ? why : "米游社没给 cookie_token。"),
                    };
                }

                _host.SetStatus?.Invoke("签到凭证没换到，先存 stoken。");
                _fallbackNote = "换签到凭证没成（" + (why.Length > 0 ? why : "米游社没给 cookie_token。")
                                + "），凭证已存，签到时会用 stoken 直签。";
            }
            else
            {
                scanned = new Protocol.MiyousheQr.ScannedCredential
                {
                    Stoken = scanned.Stoken,
                    Stuid = scanned.Stuid,
                    Mid = scanned.Mid,
                    Nickname = scanned.Nickname,
                    Cookie = Protocol.MiyousheApi.ReplaceCookieToken("", fresh),
                    DeviceId = scanned.DeviceId,
                    Diagnostic = scanned.Diagnostic,
                };
            }
        }

        // 凭证交给主程序保管。插件这边只留一个刚用完的局部变量，方法一退就没了。
        CredentialHandle handle = await SaveAsync(scanned, ct).ConfigureAwait(false);

        _host.SetStatus?.Invoke(_fallbackNote.Length > 0 ? "登录好了，签到要用的凭证没换到。" : "登录好了。");
        _host.Close?.Invoke();

        return new QrPollResult
        {
            State = QrLoginState.Confirmed,
            Handle = handle,
            Message = _fallbackNote.Length > 0 ? _fallbackNote : "登录好了。",
        };
    }

    /// <summary>
    /// 把扫到的凭证交给主程序，换回一个句柄。
    ///
    /// <para>
    /// <b>这一步走的是「新建」而不是「写回」。</b>首次登录时主程序那边还没有任何句柄，
    /// 写回没有落点。交出去之后插件这边不再留任何一份——这是红线的实际含义，
    /// 不是「尽量别留」。
    /// </para>
    /// </summary>
    private async Task<CredentialHandle> SaveAsync(
        Protocol.MiyousheQr.ScannedCredential scanned, CancellationToken ct)
    {
        if (_services == null)
            return CredentialHandle.None;

        var envelope = new MiyousheCredentialEnvelope
        {
            Cookie = scanned.Cookie,
            Stoken = scanned.Stoken,
            Stuid = scanned.Stuid,
            Mid = scanned.Mid,
            Nickname = scanned.Nickname,
            DeviceId = scanned.DeviceId,
            SavedAt = DateTimeOffset.Now,
        };

        try
        {
            return await _services.CreateCredentialAsync(envelope, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("交出扫码结果没成：" + Protocol.Redact.Line(ex.Message));
            return CredentialHandle.None;
        }
    }

    /// <inheritdoc />
    public override int RemainingSeconds => _session?.RemainingSeconds ?? 0;

    /// <inheritdoc />
    public override void Dispose()
    {
        _disposed = true;
        _scanned = null;
    }
}
