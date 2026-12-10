using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using DragonButler.Core;
using DragonButler.Core.Miyoushe;

namespace DragonButler.App.Miyoushe;

/// <summary>
/// 「每天自己签一次」的执行者（v2 / B1）。
///
/// <para>
/// <b>它存在的理由</b>：米游社那一屏上写着「之后每天替你把这几个版块签一遍」。
/// 如果只有那颗「现在签一次」的按钮，那句话就是假的——用户第二天打开电脑，
/// 什么都发生不了。所以这里有一个每分钟睁一次眼的定时器，由
/// <see cref="MiyousheDaily.ShouldSign"/> 决定要不要真的发请求。
/// </para>
///
/// <para>
/// <b>为什么用 <see cref="DispatcherTimer"/></b>：和 <c>ScheduleRunner</c> 同一个理由——
/// 签完要改界面上的状态行，那件事得在界面线程上做。网络请求本身在
/// <see cref="MiyousheSignService.RunAsync"/> 里 await 出去，不占界面线程。
/// </para>
///
/// <para>
/// <b>一天只签一次，失败也算签过</b>（<see cref="MiyousheStatus.LastAt"/> 照样写）。
/// 失败就重试会变成对着米游社刷接口，那是风控的入口。第二天照常签。
/// 想立刻再来一次的人手上有「现在签一次」那颗按钮——那是他自己点的，不算刷。
/// </para>
///
/// <para>
/// <b>手动与自动共用一个对象</b>：两条路都能发请求，闸只有一个（<see cref="_busy"/>）。
/// 各建一个对象就会出现「自动签到正在跑、用户又点了一次」，两份结果互相覆盖。
/// </para>
/// </summary>
internal sealed class MiyousheRunner : IDisposable
{
    private readonly ShellSettingsStore _store;
    private readonly ICredentialStore _vault;
    private readonly IMiyousheBackend _backend;
    private readonly DispatcherTimer _timer;
    private bool _busy;

    public MiyousheRunner(ShellSettingsStore store)
        : this(store, new FileCredentialStore(), new DirectMiyousheBackend())
    {
    }

    /// <summary>
    /// <paramref name="backend"/> 决定「签一次」到底由谁去做：装了插件就是插件，
    /// 没装就是迁移期的直连代码。<b>换实现不用动这个类</b>——那是架构红线的要求。
    /// </summary>
    public MiyousheRunner(ShellSettingsStore store, ICredentialStore vault, IMiyousheBackend backend)
    {
        _store = store;
        _vault = vault;
        _backend = backend;

        // 一分钟一眼。米游社的签到没有「必须几点」这回事，晚一分钟无所谓，
        // 而更密的轮询除了多烧 CPU 没有任何好处。
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMinutes(1),
        };
        _timer.Tick += (_, _) => Pulse();
    }

    /// <summary>界面要重画时喊一声。</summary>
    public event Action? Changed;

    /// <summary>最近一次结果，一句话。没跑过是空串。</summary>
    public string LastNote { get; private set; } = "";

    /// <summary>现在是不是正在签。界面据此禁用按钮。</summary>
    public bool Busy => _busy;

    /// <summary>这一趟是谁在签。界面照实显示，不替用户猜。</summary>
    public string Source => _backend.Source;

    /// <summary>
    /// 底下的实现。界面用它判断「扫码这条路能不能走插件」——
    /// 能走就走插件，不能走就用主程序里那个直连的登录窗。
    /// </summary>
    public IMiyousheBackend Backend => _backend;

    /// <summary>转起来。第一次睁眼时就会补签——用户装好、登录完不用等到第二天。</summary>
    public void Start()
    {
        if (!_timer.IsEnabled) _timer.Start();
        Pulse();
    }

    public void Dispose() => _timer.Stop();

    /// <summary>
    /// 睁眼一次：该签就签，不该签就什么都不做。
    ///
    /// <para>做成 <c>internal</c> 是为了让探针能直接戳一次，不必等一分钟。</para>
    /// </summary>
    internal async void Pulse()
    {
        if (_busy) return;

        ShellSettings settings;
        MiyousheCredential? cred;
        try
        {
            settings = _store.Load();
            cred = _vault.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or System.Security.Cryptography.CryptographicException)
        {
            // 盘读不动、或者 DPAPI 解不开：先不签，下一分钟再看一次。
            // 这里接住 CryptographicException 是必须的——`async void` 里漏出去的异常
            // 会直接打在界面的消息泵上，表现为「管家自己没了」。
            return;
        }

        if (!MiyousheDaily.ShouldSign(settings.Miyoushe, cred is { CanSign: true }, DateTimeOffset.Now))
            return;

        await SignOnceAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// 用户点「现在签一次」。不看 <see cref="MiyousheDaily.ShouldSign"/>：
    /// 他已经点了，那就是他要的。正在签的时候再点无效，返回 null。
    /// </summary>
    public async Task<SignOutcome?> SignNowAsync()
    {
        if (_busy) return null;
        return await SignOnceAsync().ConfigureAwait(true);
    }

    private async Task<SignOutcome?> SignOnceAsync()
    {
        _busy = true;
        Changed?.Invoke();

        try
        {
            SignOutcome outcome = await _backend
                .SignInAsync(CancellationToken.None)
                .ConfigureAwait(true);

            ShellSettings fresh = _store.Load();
            fresh.Miyoushe.Record(outcome);
            if (outcome.NeedLogin) fresh.Miyoushe.Enabled = false;
            _store.Save(fresh);

            // 日志与界面上都只说结果，不碰凭证。这句话已经过一遍脱敏。
            MiyousheJournal.Write(outcome.Ok ? "签到完成" : "签到没成", outcome.Message);
            LastNote = outcome.Message;
            return outcome;
        }
        catch (OperationCanceledException)
        {
            LastNote = "等米游社回话超时了。过一会儿再试。";
            Record(LastNote);
            MiyousheJournal.Write("签到异常", LastNote);
            return null;
        }
        catch (Exception ex)
        {
            // 这里不筛异常类型：`async void` 里漏出去的异常会打在界面的消息泵上，
            // 表现是「管家自己没了」。签到失败最坏是这一天没签上，不值得把窗口带走。
            //
            // 连不上也算「今天试过了」，把时刻写下去，否则下一分钟就会再发一次——
            // 断网一晚上等于对着米游社连发一千次请求，那是风控的入口。
            LastNote = "签到没成：" + Redact.Line(ex.Message);
            Record(LastNote);
            MiyousheJournal.Write("签到异常", LastNote);
            return null;
        }
        finally
        {
            _busy = false;
            Changed?.Invoke();
        }
    }

    /// <summary>把一次「没拿到结果」的失败也记进状态，时刻照样写。</summary>
    private void Record(string message)
    {
        try
        {
            ShellSettings fresh = _store.Load();
            fresh.Miyoushe.Record(new SignOutcome
            {
                Ok = false,
                Message = message,
                At = DateTimeOffset.Now,
            });
            _store.Save(fresh);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 状态文件写不进去不影响结论：这一次确实试过了，界面上有 LastNote 那句话。
        }
    }
}
