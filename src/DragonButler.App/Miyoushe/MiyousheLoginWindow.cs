using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DragonButler.App.Theme;
using DragonButler.Core.Miyoushe;

namespace DragonButler.App.Miyoushe;

/// <summary>
/// 扫码登录窗（v2 / B1）。
///
/// <para>
/// <b>这是唯一允许的登录路径。</b>不做浏览器抓取、不做手填 cookie——那两条路要么要用户
/// 去开一个浏览器对着开发者工具抄字符串，要么要把用户导去一个我们控制不了的地方。
/// 扫码是米游社自己给的路，用户手机上点两下就完事。
/// </para>
///
/// <para>
/// <b>为什么二维码要画在窗口里而不是打到控制台</b>：对着终端扫要么扫不到（终端字符宽高比
/// 不对，二维码会被拉扁），要么得让用户一直盯着黑框。这里是 WPF 的 <see cref="Image"/>，
/// 像素一比一，手机一扫就中。
/// </para>
///
/// <para>
/// <b>窗口自己不做任何持久化</b>：拿到凭据就交给调用方存，因为存哪儿是
/// <see cref="ICredentialStore"/> 的事。这里只负责「把二维码摆出来、盯着它、超时就收摊」。
/// </para>
/// </summary>
internal sealed class MiyousheLoginWindow : Window
{
    /// <summary>现在开着的那个登录窗。同一时刻只能有一个，见 <see cref="Show"/>。</summary>
    private static MiyousheLoginWindow? _open;

    /// <summary>轮询间隔。2 秒足够灵敏，又不至于把米游社问烦了。</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly TextBlock _hint;
    private readonly TextBlock _countdown;
    private readonly Button _cancel;
    private readonly Image _qrImage;
    private readonly DispatcherTimer _timer;

    /// <summary>一次轮询还没回来就不再发第二次。慢网络下这条比什么都重要。</summary>
    private bool _polling;

    /// <summary>已经收摊了。收摊之后不再轮询、不再改界面。</summary>
    private bool _closed;

    private MiyousheQr.Session? _session;

    /// <summary>扫码结果。窗关掉之后由调用方读。</summary>
    private MiyousheCredential? _credential;

    /// <summary>关窗的原因，一句话。成功时是空串。</summary>
    private string _reason = "";

    /// <summary>是不是超时关的。调用方据此决定要不要提示「可重新发起」。</summary>
    private bool _timedOut;

    private MiyousheLoginWindow(Window? owner)
    {
        Title = "登录米游社";
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.Height;
        Width = 380;
        WindowStartupLocation = owner != null
            ? WindowStartupLocation.CenterOwner
            : WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = owner?.Topmost ?? false;

        var face = new Border
        {
            Background = ThemePalette.Inset,
            BorderBrush = ThemePalette.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(20, 18, 20, 16),
        };

        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = "登录米游社",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemePalette.TextPrimary,
        });

        // 二维码画布。给固定大小，别让图片撑开窗口——二维码边长由模块数决定，
        // 不同链接长度出来的尺寸不一样，撑开窗口会让每次登录窗都不一样大。
        _qrImage = new Image
        {
            Width = 208,
            Height = 208,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 0),
            SnapsToDevicePixels = true,
        };
        AutomationProperties.SetAutomationId(_qrImage, "Miyoushe_QrImage");
        AutomationProperties.SetName(_qrImage, "米游社登录二维码");
        stack.Children.Add(_qrImage);

        _hint = new TextBlock
        {
            Text = "请用米游社 App 扫码登录，登录后本窗口自动关闭。",
            FontSize = 12,
            LineHeight = 20,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 14, 0, 0),
            Foreground = ThemePalette.TextSecondary,
        };
        AutomationProperties.SetAutomationId(_hint, "Miyoushe_LoginHint");
        stack.Children.Add(_hint);

        _countdown = new TextBlock
        {
            Text = "",
            FontSize = 11,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = ThemePalette.TextDim,
        };
        AutomationProperties.SetAutomationId(_countdown, "Miyoushe_LoginCountdown");
        stack.Children.Add(_countdown);

        _cancel = new Button
        {
            Content = "取消",
            Height = 30,
            MinWidth = 88,
            Padding = new Thickness(14, 0, 14, 0),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 0),
            Style = (Style)System.Windows.Application.Current.FindResource("PanelButton"),
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = ThemePalette.Inset,
            Foreground = ThemePalette.TextPrimary,
            BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetAutomationId(_cancel, "Miyoushe_LoginCancel");
        AutomationProperties.SetName(_cancel, "取消");
        _cancel.Click += (_, _) =>
        {
            _reason = "你点了取消，这次没登录。";
            Finish();
        };
        stack.Children.Add(_cancel);

        face.Child = stack;
        Content = face;

        _timer = new DispatcherTimer { Interval = PollInterval };
        _timer.Tick += async (_, _) => await TickAsync().ConfigureAwait(true);

        // 先把「正在要二维码」写出来：网络慢的时候这几秒是空窗，不写点什么
        // 用户会以为卡死了。
        _hint.Text = "正在向米游社要二维码…";
        Loaded += async (_, _) => await StartAsync().ConfigureAwait(true);
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>
    /// 弹出来，盯着，直到拿到凭据 / 超时 / 用户取消。
    ///
    /// <para>
    /// 返回值恒不为 null——三种结局都带一句人话回去，调用方不用再补文案。
    /// </para>
    ///
    /// <para>
    /// <b>同一时刻只许有一个。</b><see cref="Window.ShowDialog"/> 会开一个嵌套消息循环，
    /// 也就是「窗口还开着，主界面照样能点」。不拦这一下的话，连点四下登录就叠出四个
    /// 模态窗、四个二维码、四路轮询，日志里会同时出现「超时」和「没拿到 cookie」——
    /// 那不是登录坏了，是四个窗口各说各的。第二下开始只把已有的那个提到前面。
    /// </para>
    /// </summary>
    public static LoginResult Show(Window? owner)
    {
        if (_open is { IsLoaded: true } already)
        {
            already.Activate();
            return new LoginResult(null, "登录窗口已经开着了，扫那一个就行。", false);
        }

        var window = new MiyousheLoginWindow(owner);
        _open = window;
        try
        {
            window.ShowDialog();
        }
        finally
        {
            _open = null;
        }
        return new LoginResult(window._credential, window._reason, window._timedOut);
    }

    /// <summary>要二维码，拿到就画出来并开始轮询。</summary>
    private async Task StartAsync()
    {
        MiyousheJournal.Write("发起扫码登录", "窗口已打开，等用户用手机扫码。");

        var (session, reason) = await MiyousheQr.CreateAsync(CancellationToken.None).ConfigureAwait(true);

        if (_closed) return;

        if (session == null)
        {
            _session = null;
            _hint.Text = reason.Length > 0 ? reason : "米游社没给二维码，过一会儿再试。";
            _hint.Foreground = ThemePalette.Warn;
            _cancel.Content = "关闭";
            MiyousheJournal.Write("扫码登录没能开始", reason);
            return;
        }

        _session = session;
        _qrImage.Source = QrBitmap.Render(session.Url, scale: 6);

        _hint.Text = "请用米游社 App 扫码登录，登录后本窗口自动关闭。";
        _hint.Foreground = ThemePalette.TextSecondary;

        Repaint();
        _timer.Start();
    }

    /// <summary>一次轮询。所有异常都在 Core 里被折成状态，这里只管按状态说话。</summary>
    private async Task TickAsync()
    {
        if (_closed || _polling || _session == null) return;

        // 倒计时先刷：轮询本身可能慢，但秒数得一直在走。
        Repaint();

        if (_session.Expired)
        {
            _timedOut = true;
            _reason = "登录超时，可重新发起。";
            MiyousheJournal.Write("扫码登录超时", "二维码到期，窗口自动关闭。");
            Finish();
            return;
        }

        _polling = true;
        try
        {
            var (state, credential, why) = await MiyousheQr
                .PollAsync(_session, CancellationToken.None)
                .ConfigureAwait(true);

            if (_closed) return;

            switch (state)
            {
                case MiyousheQr.QrState.Created:
                    break;

                case MiyousheQr.QrState.Scanned:
                    _hint.Text = "扫到了，在手机上点一下确认。";
                    _hint.Foreground = ThemePalette.Info;
                    break;

                case MiyousheQr.QrState.Confirmed:
                    Accept(credential, why);
                    break;

                case MiyousheQr.QrState.Expired:
                    _timedOut = true;
                    _reason = "登录超时，可重新发起。";
                    MiyousheJournal.Write("扫码登录超时", "米游社回报二维码已过期。");
                    Finish();
                    break;

                case MiyousheQr.QrState.Canceled:
                    _reason = "你在手机上取消了登录。";
                    MiyousheJournal.Write("扫码登录被取消", "用户在手机上点了取消。");
                    Finish();
                    break;

                case MiyousheQr.QrState.Failed:
                    _reason = why.Length > 0 ? why : "登录没成。";
                    MiyousheJournal.Write("扫码登录失败", _reason);
                    Finish();
                    break;

                default:
                    // Unknown：网络抖了一下，下一次再来。写在界面上，别装作没事。
                    if (why.Length > 0)
                    {
                        _hint.Text = why;
                        _hint.Foreground = ThemePalette.Warn;
                    }
                    break;
            }
        }
        finally
        {
            _polling = false;
        }
    }

    /// <summary>拿到凭据。存的事交给调用方，这里只收摊。</summary>
    private void Accept(MiyousheQr.ScannedCredential? scanned, string why)
    {
        if (scanned == null)
        {
            _reason = why.Length > 0 ? why : "扫上了，但没拿到能用的凭证。";
            MiyousheJournal.Write("扫码登录没拿到凭证", _reason);
            Finish();
            return;
        }

        if (scanned.Cookie.Length == 0)
        {
            // 只有 stoken 没有 cookie_token：签到这一步一定过不去，
            // 与其存下来让用户点「签到」再失败一次，不如当场说清楚。
            _reason = "扫上了，但米游社没给 cookie（只有续期凭证）。重新扫一次试试。";
            MiyousheJournal.Write("扫码登录没拿到 cookie", scanned.Diagnostic);
            Finish();
            return;
        }

        _credential = new MiyousheCredential
        {
            Cookie = scanned.Cookie,
            Stoken = scanned.Stoken,
            Stuid = scanned.Stuid,
            Mid = scanned.Mid,
            Nickname = scanned.Nickname,
            At = DateTimeOffset.Now,
        };

        _reason = "";
        // 只记「什么时候成功的」，不记任何凭证内容。
        MiyousheJournal.Write(
            "扫码登录成功",
            $"账号：{(scanned.Nickname.Length > 0 ? scanned.Nickname : "（名字没拿到）")}"
            + $"；续期凭证：{Redact.Presence(scanned.Stoken)}");
        Finish();
    }

    /// <summary>刷倒计时那一行。</summary>
    private void Repaint()
    {
        if (_session == null)
        {
            _countdown.Text = "";
            return;
        }

        int left = _session.RemainingSeconds;
        _countdown.Text = $"二维码还有 {left / 60}:{left % 60:00} 有效";
        _countdown.Foreground = left <= 30 ? ThemePalette.Warn : ThemePalette.TextDim;
    }

    /// <summary>收摊。只关窗，别在这里做持久化。</summary>
    private void Finish()
    {
        if (_closed) return;
        _closed = true;
        _timer.Stop();
        Close();
    }

    /// <summary>窗口关掉之后调用方拿到的东西。</summary>
    internal sealed record LoginResult(MiyousheCredential? Credential, string Reason, bool TimedOut)
    {
        /// <summary>登上了没有。</summary>
        public bool Ok => Credential != null;
    }
}
