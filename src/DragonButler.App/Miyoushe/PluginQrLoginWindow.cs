using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DragonButler.App.Theme;
using DragonButler.PluginContract;

namespace DragonButler.App.Miyoushe;

/// <summary>
/// 插件侧的扫码登录窗（v2 / B1 任务 2）。
///
/// <para>
/// <b>和 <see cref="MiyousheLoginWindow"/> 的分工</b>：那个窗自己会要票、自己会轮询，
/// 因为它底下是主程序里的直连代码。这个窗什么协议都不懂——它只做三件事：
/// 把插件递过来的 PNG 画出来、按自己的节奏问插件「扫了没」、把结果交回去。
/// 协议全在插件里，主程序一行都不沾。
/// </para>
///
/// <para>
/// <b>码过期要自己重来</b>：插件说 <see cref="QrLoginState.Expired"/> 时，
/// 这个窗不关，直接对插件再要一张新的。用户看到的是「码换了一张」，
/// 而不是「过一次期就得再点一次按钮」。
/// </para>
///
/// <para>
/// <b>窗口必须自己抢到最前</b>：扫码是「用户拿手机对着屏幕」的动作，
/// 窗口被别的程序压住就等于没弹。<c>Topmost</c> 只保证层级，不保证拿到焦点，
/// 所以这里额外调一次 <c>SetForegroundWindow</c>。
/// </para>
/// </summary>
internal sealed class PluginQrLoginWindow : Window
{
    /// <summary>现在开着的那个窗。同一时刻只许有一个。</summary>
    private static PluginQrLoginWindow? _open;

    /// <summary>轮询间隔。跟直连那条路保持一致。</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly IQrLoginSource _backend;
    private readonly TextBlock _hint;
    private readonly TextBlock _countdown;
    private readonly Button _cancel;
    private readonly Image _qrImage;
    private readonly DispatcherTimer _timer;

    /// <summary>上一轮还没回来就不再发第二次。</summary>
    private bool _polling;

    /// <summary>已经收摊了。收摊之后不再轮询、不再改界面。</summary>
    private bool _closed;

    /// <summary>正在换一张新码。换码期间不轮询，免得拿旧会话的结果去判新会话。</summary>
    private bool _restarting;

    private LoginQrSession? _session;

    /// <summary>插件说「可以关窗了」。真正关要等这一轮轮询把结果交出来。</summary>
    private bool _closeRequested;

    /// <summary>插件递过码没有。要票失败时它一个字都不会画，这里据此判断开局就没成。</summary>
    private bool _shown;

    /// <summary>登录成功时插件交回来的句柄。</summary>
    private CredentialHandle? _handle;

    /// <summary>关窗的原因，一句话。成功时是空串。</summary>
    private string _reason = "";

    /// <summary>是不是过期换码换到用户放弃。</summary>
    private bool _timedOut;

    private PluginQrLoginWindow(Window? owner, IQrLoginSource backend)
    {
        _backend = backend;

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

        // 扫码要求窗口在最前面。owner 是不是 Topmost 不参与判断——
        // 这里要的是「一定能看见」，不是「跟 owner 一样」。
        Topmost = true;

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
            Text = "正在向米游社要二维码…",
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

        Loaded += (_, _) =>
        {
            BringToFront();
            Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>
    /// 弹出来，盯着，直到拿到句柄 / 用户取消 / 插件报错。
    ///
    /// <para>返回值恒不为 null：三种结局都带一句人话回去。</para>
    /// </summary>
    public static PluginLoginResult Show(Window? owner, IQrLoginSource backend)
    {
        if (_open is { IsLoaded: true } already)
        {
            already.BringToFront();
            return new PluginLoginResult(null, "登录窗口已经开着了，扫那一个就行。", false);
        }

        var window = new PluginQrLoginWindow(owner, backend);
        _open = window;
        try
        {
            window.ShowDialog();
        }
        finally
        {
            _open = null;
        }

        return new PluginLoginResult(window._handle, window._reason, window._timedOut);
    }

    /// <summary>
    /// 把窗口抢到最前。构造时窗口还没有句柄，所以只能在 <c>Loaded</c> 之后调；
    /// 已经开着的那个被再点一次时也走这里。
    /// </summary>
    private void BringToFront()
    {
        try
        {
            Activate();
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
        }
        catch (InvalidOperationException)
        {
            // 窗口还没建出句柄（极少见）。下一次 Activate 会补上，不当失败处理。
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>向插件要一张码。失败就停在这一句上，不假装还在等。</summary>
    private void Start()
    {
        _shown = false;
        _closeRequested = false;

        var host = new QrWindowHost
        {
            // 三个回调全要过一趟 Dispatcher：插件的 PollAsync 是 ConfigureAwait(false)，
            // 它在后台线程上 SetStatus，直接摸 _hint 会抛「调用线程无法访问此对象」。
            // 那个异常会从 TickAsync 的 catch 里冒出来，把好好的扫码流程判成失败。
            Show = image => OnUiThread(() => OnShow(image)),
            SetStatus = text => OnUiThread(() => OnSetStatus(text)),
            Close = () => OnUiThread(() => _closeRequested = true),
        };

        LoginQrSession? session;
        try
        {
            session = _backend.BeginQrLogin(host);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _reason = "要二维码的时候插件抛了：" + Core.Miyoushe.Redact.Line(ex.Message);
            _hint.Text = _reason;
            _hint.Foreground = ThemePalette.Warn;
            _cancel.Content = "关闭";
            return;
        }

        if (session == null)
        {
            _reason = "这条路不支持扫码登录。";
            _hint.Text = _reason;
            _hint.Foreground = ThemePalette.Warn;
            _cancel.Content = "关闭";
            return;
        }

        _session = session;

        // 插件要票失败时不抛，只是 SetStatus 一句原因、什么都不画。这个窗要是照常
        // 开始轮询，第一轮就会拿到「二维码没生成出来」，把真正的原因盖掉。
        // 所以：没递过码就停在这里，把那句原因留在屏幕上，让用户看得见。
        if (!_shown)
        {
            // 停表+放手：没有码就没有可等的对象。留着会话会让插件那边的票白挂着，
            // 留着表会让下一轮轮询用一句「二维码没生成出来」盖掉真正的原因。
            _timer.Stop();
            _session.Dispose();
            _session = null;

            _hint.Foreground = ThemePalette.Warn;
            _cancel.Content = "关闭";
            _reason = _hint.Text;
            return;
        }

        _timer.Start();
        Repaint();
    }

    /// <summary>把插件的回调搬回界面线程。已经在界面线程就直接跑，省一次排队。</summary>
    private void OnUiThread(Action action)
    {
        if (_closed) return;

        if (Dispatcher.CheckAccess())
        {
            action();
            return;
        }

        // 窗已经关了还往里排，Dispatcher 会抛出「已关闭」——那正是我们要静默掉的情况。
        try
        {
            Dispatcher.BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>插件把码递过来了。解 PNG 画上去，解不开就说清楚。</summary>
    private void OnShow(QrImage image)
    {
        if (_closed || image.Png.Length == 0) return;

        BitmapSource? bitmap = Decode(image.Png);
        if (bitmap == null)
        {
            _hint.Text = "二维码图画不出来，换一次试试。";
            _hint.Foreground = ThemePalette.Warn;
            return;
        }

        _qrImage.Source = bitmap;
        _shown = true;
        _hint.Text = "请用米游社 App 扫码登录，登录后本窗口自动关闭。";
        _hint.Foreground = ThemePalette.TextSecondary;
    }

    /// <summary>插件更新一行状态字。空串不动——那是「这一轮什么都没问到」。</summary>
    private void OnSetStatus(string text)
    {
        if (_closed || string.IsNullOrWhiteSpace(text)) return;
        _hint.Text = Core.Miyoushe.Redact.Line(text);
        _hint.Foreground = ThemePalette.TextSecondary;
    }

    /// <summary>PNG 字节 → 可直接绑到 <see cref="Image.Source"/> 的位图。</summary>
    private static BitmapSource? Decode(byte[] png)
    {
        try
        {
            using var stream = new MemoryStream(png, writable: false);
            BitmapDecoder decoder = BitmapDecoder.Create(
                stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return null;

            BitmapSource frame = decoder.Frames[0];
            frame.Freeze();
            return frame;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// 一次轮询。
    ///
    /// <para>
    /// 过期不关窗：换个会话接着等。这是这个窗和直连那个窗唯一的行为差别——
    /// 直连那边过期就收摊，用户得自己再点一次。
    /// </para>
    /// </summary>
    private async System.Threading.Tasks.Task TickAsync()
    {
        if (_closed || _polling || _restarting || _session == null) return;

        Repaint();

        // 先看本地倒计时：插件自己也会报过期，但界面上的秒数不能等它。
        if (_session.RemainingSeconds <= 0)
        {
            Restart();
            return;
        }

        _polling = true;
        try
        {
            QrPollResult result = await _session.PollAsync(System.Threading.CancellationToken.None)
                .ConfigureAwait(true);

            if (_closed) return;

            switch (result.State)
            {
                case QrLoginState.Waiting:
                    break;

                case QrLoginState.Scanned:
                    _hint.Text = result.Message.Length > 0 ? result.Message : "扫到了，在手机上点一下确认。";
                    _hint.Foreground = ThemePalette.Info;
                    break;

                case QrLoginState.Confirmed:
                    // 句柄是空 Guid 等于没交：插件那次 CreateCredentialAsync 没走通
                    // （宿主手没接上，或者保险库写不进去）。这时候说「登录好了」是假话。
                    _handle = result.Handle is { } h && h.Id != Guid.Empty ? h : null;
                    _reason = _handle == null
                        ? "扫码成了，但凭证没能存下来（插件没拿到宿主通道）。再点一次扫码登录。"
                        : "";
                    Finish();
                    break;

                case QrLoginState.Expired:
                    Restart();
                    break;

                case QrLoginState.Canceled:
                    _reason = result.Message.Length > 0 ? result.Message : "你在手机上取消了登录。";
                    Finish();
                    break;

                case QrLoginState.Failed:
                    _reason = result.Message.Length > 0 ? result.Message : "登录没成。";
                    Finish();
                    break;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // 轮询里漏出去的异常会打进消息泵，表现是「管家自己没了」。
            _reason = "等米游社回话的时候出错：" + Core.Miyoushe.Redact.Line(ex.Message);
            Finish();
        }
        finally
        {
            _polling = false;
        }

        // 插件在返回 Confirmed 之前会先调 Close；那一下只是「可以关了」的礼貌通知，
        // 真正关窗以这一轮的结果为准。这里兜住「只调了 Close 没给结果」的情况。
        if (_closeRequested && _handle != null) Finish();
    }

    /// <summary>
    /// 换一张新码：丢掉旧会话，重新向插件要一张。
    ///
    /// <para>
    /// 会话不 <c>Dispose</c> 会让插件那边的票一直挂着，所以换码前先放手。
    /// </para>
    ///
    /// <para>
    /// <b>换不到才算超时</b>：能换就一直换（用户在开会、在别处，回来照样能扫），
    /// 换不到（插件要票失败）就是这一轮真的结束了，标记 <see cref="_timedOut"/>
    /// 让调用方知道「可以再点一次」。区别在界面上：换码中不关窗，换不到才关。
    /// </para>
    /// </summary>
    private void Restart()
    {
        if (_closed) return;

        _restarting = true;
        bool expiredBefore = _session != null && _session.RemainingSeconds <= 0;
        try
        {
            _session?.Dispose();
            _session = null;

            _qrImage.Source = null;
            _countdown.Text = "";
            _hint.Text = "二维码过期了，正在换一张…";
            _hint.Foreground = ThemePalette.Warn;

            Start();

            // Start 没拿到会话 = 换码失败。这时候窗上写着原因，也标记成超时，
            // 让调用方给出的提示是「可重新发起」而不是「这次没登上」。
            if (_session == null && expiredBefore) _timedOut = true;
        }
        finally
        {
            _restarting = false;
        }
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

    /// <summary>收摊。只关窗，不在这里做持久化——凭证在插件交给主程序那一刻已经落库了。</summary>
    private void Finish()
    {
        if (_closed) return;
        _closed = true;
        _timer.Stop();
        _session?.Dispose();
        _session = null;
        Close();
    }

    /// <summary>窗口关掉之后调用方拿到的东西。</summary>
    internal sealed record PluginLoginResult(CredentialHandle? Handle, string Reason, bool TimedOut);
}
