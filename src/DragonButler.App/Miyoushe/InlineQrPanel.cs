using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DragonButler.App.Theme;
using DragonButler.Core.Miyoushe;
using DragonButler.PluginContract;

namespace DragonButler.App.Miyoushe;

/// <summary>
/// 米游社页内嵌扫码面板（2026-12-24 用户拍板取消模态扫码弹窗）。
/// 在页面内出二维码、状态与倒计时，不抢焦点、不锁死主窗；切去别的导航页也不打断轮询。
/// 状态机沿用原插件扫码窗：过期自动换码、Confirmed 空句柄防假成功、异常兜底不炸消息泵。
/// </summary>
internal sealed class InlineQrPanel : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    internal readonly Border Root;
    private readonly Image _qrImage;
    private readonly TextBlock _hint;
    private readonly TextBlock _countdown;
    private readonly Button _cancelBtn;
    private readonly Button _closeBtn;

    private readonly IQrLoginSource _source;
    private readonly Action<bool, string> _onFinished;
    private readonly DispatcherTimer _timer;

    private LoginQrSession? _session;
    private bool _closed;
    private bool _polling;
    private bool _restarting;
    private bool _shown;
    private bool _closeRequested;

    public InlineQrPanel(IQrLoginSource source, Action<bool, string> onFinished)
    {
        _source = source;
        _onFinished = onFinished;
        _timer = new DispatcherTimer { Interval = PollInterval };

        Root = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = ThemePalette.Inset,
            BorderBrush = ThemePalette.Accent,
            BorderThickness = new Thickness(1.5),
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(0, 0, 0, 12),
            Visibility = Visibility.Collapsed,
        };

        var outer = new StackPanel();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(UiKit.Text("扫码登录米游社（无需离开本页）", 14, ThemePalette.TextPrimary, bold: true));

        _closeBtn = UiKit.Button("Miyoushe_InlineQrClose", "×", false, 28);
        _closeBtn.Width = 32;
        _closeBtn.Padding = new Thickness(0);
        Grid.SetColumn(_closeBtn, 1);
        head.Children.Add(_closeBtn);
        outer.Children.Add(head);

        var body = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var qrFrame = new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 16, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _qrImage = new Image
        {
            Width = 180,
            Height = 180,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true,
        };
        UiKit.SetId(_qrImage, "Miyoushe_QrImage", "米游社登录二维码");
        qrFrame.Child = _qrImage;
        body.Children.Add(qrFrame);

        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _hint = UiKit.Text("正在向米游社要二维码…", 13, ThemePalette.TextSecondary);
        UiKit.SetId(_hint, "Miyoushe_LoginHint");
        side.Children.Add(_hint);

        _countdown = UiKit.Text("", 12, ThemePalette.TextDim);
        _countdown.Margin = new Thickness(0, 8, 0, 0);
        UiKit.SetId(_countdown, "Miyoushe_LoginCountdown");
        side.Children.Add(_countdown);

        _cancelBtn = UiKit.Button("Miyoushe_LoginCancel", "取消扫码", primary: false, height: 34);
        _cancelBtn.HorizontalAlignment = HorizontalAlignment.Left;
        _cancelBtn.MinWidth = 108;
        _cancelBtn.Margin = new Thickness(0, 14, 0, 0);
        side.Children.Add(_cancelBtn);

        var tip = UiKit.Text("可以切到别的页改设置，扫码不受影响。", 11.5, ThemePalette.TextDim);
        tip.Margin = new Thickness(0, 10, 0, 0);
        side.Children.Add(tip);

        Grid.SetColumn(side, 1);
        body.Children.Add(side);
        outer.Children.Add(body);
        Root.Child = outer;

        _timer.Tick += async (_, _) => await TickAsync().ConfigureAwait(true);
        _cancelBtn.Click += (_, _) =>
        {
            if (!_shown) Hide(); else CancelByUser();
        };
        _closeBtn.Click += (_, _) => CancelByUser();
    }

    public void Start()
    {
        StopSession();
        _closed = false;
        _closeRequested = false;
        _shown = false;
        Root.Visibility = Visibility.Visible;
        _qrImage.Source = null;
        _hint.Text = "正在向米游社要二维码…";
        _hint.Foreground = ThemePalette.TextSecondary;
        _countdown.Text = "";

        var host = new QrWindowHost
        {
            Show = img => OnUi(() => OnShow(img)),
            SetStatus = text => OnUi(() =>
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    _hint.Text = Core.Miyoushe.Redact.Line(text);
                    _hint.Foreground = ThemePalette.TextSecondary;
                }
            }),
            Close = () => OnUi(() => _closeRequested = true),
        };

        try
        {
            _session = _source.BeginQrLogin(host);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Finish(false, "要二维码的时候出错：" + Core.Miyoushe.Redact.Line(ex.Message));
            return;
        }

        if (_session == null || !_shown)
        {
            string why = _hint.Text.Length > 0 && _hint.Text != "正在向米游社要二维码…" ? _hint.Text : "这条路现在拿不到二维码。";
            Finish(false, why);
            return;
        }

        _timer.Start();
        RepaintCountdown();
    }

    public void Hide() => Finish(false, "");

    public void Dispose()
    {
        _closed = true;
        StopSession();
    }

    private void CancelByUser() => Finish(false, "你取消了这次扫码。");

    private void Finish(bool ok, string reason)
    {
        _timer.Stop();
        StopSession();
        Root.Visibility = Visibility.Collapsed;
        if (!string.IsNullOrEmpty(reason) || ok) _onFinished(ok, reason);
    }

    private void StopSession()
    {
        _timer.Stop();
        try { _session?.Dispose(); } catch { }
        _session = null;
    }

    private void OnShow(QrImage image)
    {
        if (_closed || image.Png.Length == 0) return;
        BitmapSource? bmp = Decode(image.Png);
        if (bmp == null)
        {
            _hint.Text = "二维码图画不出来，点「取消」后再试一次。";
            _hint.Foreground = ThemePalette.Warn;
            return;
        }
        _qrImage.Source = bmp;
        _shown = true;
        _hint.Text = "请用米游社 App 扫码，并在手机上确认登录。";
        _hint.Foreground = ThemePalette.TextSecondary;
    }

    private async Task TickAsync()
    {
        if (_closed || _polling || _restarting || _session == null) return;
        RepaintCountdown();

        if (_session.RemainingSeconds <= 0) { Restart(); return; }

        _polling = true;
        try
        {
            QrPollResult result = await _session.PollAsync(CancellationToken.None).ConfigureAwait(true);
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
                    if (result.Handle is { } h && h.Id != Guid.Empty)
                        Finish(true, "登录好了。");
                    else
                        Finish(false, "扫码成了，但凭证没能存下来，再扫一次试试。");
                    return;
                case QrLoginState.Expired:
                    Restart();
                    return;
                case QrLoginState.Canceled:
                    Finish(false, result.Message.Length > 0 ? result.Message : "你在手机上取消了登录。");
                    return;
                case QrLoginState.Failed:
                    Finish(false, result.Message.Length > 0 ? result.Message : "登录没成。");
                    return;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Finish(false, "等米游社回话时出错：" + Core.Miyoushe.Redact.Line(ex.Message));
            return;
        }
        finally { _polling = false; }

        if (_closeRequested) Finish(false, "");
    }

    private void Restart()
    {
        if (_closed || _session == null) return;
        _restarting = true;
        try
        {
            StopSession();
            _shown = false;
            _closeRequested = false;
            var host = new QrWindowHost
            {
                Show = img => OnUi(() => OnShow(img)),
                SetStatus = text => OnUi(() => { if (!string.IsNullOrWhiteSpace(text)) _hint.Text = Core.Miyoushe.Redact.Line(text); }),
                Close = () => OnUi(() => _closeRequested = true),
            };
            _session = _source.BeginQrLogin(host);
            if (_session != null && _shown) RepaintCountdown();
            else Finish(false, "二维码过期了，点「扫码登录」换一张。");
        }
        finally { _restarting = false; }
    }

    private void RepaintCountdown()
    {
        if (_session == null) return;
        int sec = Math.Max(0, _session.RemainingSeconds);
        _countdown.Text = $"二维码还有 {sec / 60}:{sec % 60:D2} 有效";
    }

    private void OnUi(Action action)
    {
        if (_closed) return;
        if (Root.Dispatcher.CheckAccess()) { if (!_closed) action(); return; }
        try { Root.Dispatcher.BeginInvoke(new Action(() => { if (!_closed) action(); })); } catch (InvalidOperationException) { }
    }

    private static BitmapSource? Decode(byte[] png)
    {
        try
        {
            using var ms = new MemoryStream(png, false);
            BitmapDecoder dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapSource frame = dec.Frames[0];
            frame.Freeze();
            return frame;
        }
        catch (Exception) { return null; }
    }
}
