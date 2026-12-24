using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DragonButler.App.Theme;
using DragonButler.Core;
using DragonButler.Core.Miyoushe;

namespace DragonButler.App.Miyoushe;

/// <summary>
/// 米游社页（2026-12-24 扁平重做）：
/// - 顶部直接给「每天自动签到」真开关（绑定 settings.Miyoushe.Enabled）；
/// - 扫码改为页面内嵌二维码（InlineQrPanel），不再 ShowDialog 模态锁死；
/// - 状态色语义修正（缺凭证用橙字不用绿）；按钮 Content 与 UIA Name 同步；退出登录二次确认。
/// </summary>
internal static class MiyoushePanel
{
    public static UIElement Build(
        ShellSettingsStore store,
        MiyousheRunner runner,
        out Action refresh,
        Action<Action>? registerInlineCancel = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(runner);

        var vault = new FileCredentialStore();
        var root = new StackPanel();

        // 先声明所有回调委托占位（避免局部函数闭包捕获的 definite-assignment 限制）
        Action repaint = () => { };
        Action<bool> applyAuto = _ => { };
        Action<bool, string> finishLogin = (_, _) => { };
        InlineQrPanel? inlineQr = null;

        // ── 卡 1：每天自动签到开关 ──
        var autoCard = UiKit.Card(out StackPanel autoBody, null);
        var autoRow = UiKit.ToggleRow("Miyoushe_AutoSignToggle", "每天自动签到",
            "当天还没签会自动补上，签过就不重复", false, out CheckBox autoToggle);
        autoBody.Children.Add(autoRow);

        var nextLine = UiKit.Text("", 12, ThemePalette.TextSecondary);
        nextLine.Margin = new Thickness(0, 2, 0, 0);
        UiKit.SetId(nextLine, "Miyoushe_NextLine");
        autoBody.Children.Add(nextLine);
        root.Children.Add(autoCard);

        // ── 卡 2：账号与签到状态 ──
        var accountCard = UiKit.Card(out StackPanel accountBody, "账号与签到状态");
        var accountLine = UiKit.Text("还没登录", 15, ThemePalette.TextPrimary, bold: true);
        UiKit.SetId(accountLine, "Miyoushe_AccountText");
        accountBody.Children.Add(accountLine);

        var accountHint = UiKit.Text("", 12.5, ThemePalette.TextSecondary);
        accountHint.Margin = new Thickness(0, 6, 0, 0);
        UiKit.SetId(accountHint, "Miyoushe_AccountHint");
        accountBody.Children.Add(accountHint);

        var intro = UiKit.Text("用米游社 App 扫码登录；关掉管家不会补签昨天没跑的天数。", 12, ThemePalette.TextSecondary);
        intro.Margin = new Thickness(0, 8, 0, 0);
        intro.ToolTip = "具体签哪些版块由当前签到通道（插件或直连）处理；只有管家开着、电脑不睡眠时才会自动执行。";
        UiKit.SetId(intro, "Miyoushe_IntroText");
        accountBody.Children.Add(intro);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        var sign = UiKit.Button("Miyoushe_SignButton", "现在签一次", primary: true, height: 38);
        sign.MinWidth = 128;
        sign.ToolTip = "马上手动签一遍";
        sign.Margin = new Thickness(0, 0, 10, 0);
        btnRow.Children.Add(sign);

        var login = UiKit.Button("Miyoushe_LoginButton", "扫码登录", primary: false, height: 38);
        login.MinWidth = 128;
        btnRow.Children.Add(login);

        var logout = UiKit.Button("Miyoushe_LogoutButton", "退出登录", primary: false, height: 38);
        logout.MinWidth = 112;
        logout.Margin = new Thickness(10, 0, 0, 0);
        btnRow.Children.Add(logout);
        accountBody.Children.Add(btnRow);

        var state = UiKit.Text("", 12.5, ThemePalette.TextSecondary);
        state.Margin = new Thickness(0, 12, 0, 0);
        UiKit.SetId(state, "Miyoushe_StateText");
        accountBody.Children.Add(state);

        var sourceLine = UiKit.Text("签到由：" + runner.Source, 11.5, ThemePalette.TextDim);
        sourceLine.Margin = new Thickness(0, 8, 0, 0);
        UiKit.SetId(sourceLine, "Miyoushe_SourceLine");
        accountBody.Children.Add(sourceLine);
        root.Children.Add(accountCard);

        // ── 委托实现体 ──
        Action<string> recordLogin = nickname =>
        {
            ShellSettings settings = store.Load();
            settings.Miyoushe.Enabled = true;
            if (!string.IsNullOrWhiteSpace(nickname)) settings.Miyoushe.Nickname = nickname;
            settings.Miyoushe.LastResult = "登录好了。";
            settings.Miyoushe.LastOk = true;
            settings.Miyoushe.LastAt = DateTimeOffset.Now;
            store.Save(settings);
        };

        Action<string> recordProblem = message =>
        {
            ShellSettings settings = store.Load();
            settings.Miyoushe.LastResult = message;
            settings.Miyoushe.LastOk = false;
            settings.Miyoushe.LastAt = DateTimeOffset.Now;
            store.Save(settings);
        };

        finishLogin = (ok, reason) =>
        {
            if (!ok)
            {
                if (!string.IsNullOrWhiteSpace(reason)) recordProblem(reason);
                repaint();
                return;
            }
            MiyousheCredential? saved = vault.Load();
            if (saved == null || !saved.CanSign)
            {
                recordProblem("登录成功但保险库里没有签到凭证，请再试一次。");
            }
            else
            {
                recordLogin(saved.Nickname ?? "");
            }
            repaint();
        };

        bool paintingAuto = false;
        applyAuto = enabled =>
        {
            if (paintingAuto) return;
            ShellSettings s = store.Load();
            s.Miyoushe.Enabled = enabled;
            store.Save(s);
            repaint();
        };

        repaint = () =>
        {
            ShellSettings settings = store.Load();
            MiyousheStatus status = settings.Miyoushe;
            MiyousheCredential? cred = vault.Load();
            bool busy = runner.Busy;

            paintingAuto = true;
            try { autoToggle.IsChecked = status.Enabled; } finally { paintingAuto = false; }

            if (cred == null)
            {
                accountLine.Text = "还没登录";
                accountLine.Foreground = ThemePalette.Warn;
                accountHint.Text = "点「扫码登录」用手机扫一下。凭证加密保存在这台电脑上。";
                sign.IsEnabled = false;
                logout.IsEnabled = false;
                SetBtnText(login, "扫码登录");
                nextLine.Text = "";
                autoToggle.IsEnabled = false;
            }
            else
            {
                string who = !string.IsNullOrWhiteSpace(cred.Nickname)
                    ? cred.Nickname
                    : (!string.IsNullOrWhiteSpace(status.Nickname) ? status.Nickname : "米游社账号");
                bool canSign = cred.CanSign;

                accountLine.Text = canSign ? who + "（已登录）" : who + "（登录信息不完整，需重新扫码）";
                accountLine.Foreground = canSign ? ThemePalette.Good : ThemePalette.Warn;

                string last = status.DescribeLast();
                accountHint.Text = string.IsNullOrWhiteSpace(last) ? "登录好了，还没签过。点「现在签一次」试试。" : CleanOutcome(last);
                accountHint.ToolTip = Redact.Line(last);

                sign.IsEnabled = !busy && canSign;
                logout.IsEnabled = !busy;
                SetBtnText(login, "重新扫码");
                autoToggle.IsEnabled = true;
                nextLine.Text = busy
                    ? "正在签…"
                    : (status.Enabled
                        ? MiyousheDaily.Describe(status, cred.CanSign, DateTimeOffset.Now)
                        : "自动签到当前关着（打开上面的开关即可开启）");
            }

            string note = runner.LastNote.Length > 0 ? runner.LastNote : status.LastResult;
            state.Text = note.Length == 0 ? "还没执行过签到。" : CleanOutcome(note);
            state.ToolTip = note.Length > 0 ? Redact.Line(note) : null;
            state.Foreground = note.Length == 0 ? ThemePalette.TextDim : (status.LastOk ? ThemePalette.TextSecondary : ThemePalette.Warn);
            sourceLine.Text = "签到由：" + runner.Source;
        };

        // ── 事件挂接（在实现体赋值之后） ──
        autoToggle.Checked += (_, _) => applyAuto(true);
        autoToggle.Unchecked += (_, _) => applyAuto(false);

        if (runner.Backend is IQrLoginSource qrSource)
        {
            inlineQr = new InlineQrPanel(qrSource, (ok, reason) => finishLogin(ok, reason));
            root.Children.Insert(0, inlineQr.Root);
            registerInlineCancel?.Invoke(() => inlineQr.Dispose());
        }

        login.Click += (_, _) =>
        {
            if (runner.Backend is IQrLoginSource && inlineQr != null)
            {
                inlineQr.Start();
                return;
            }
            // 无插件直连兜底（测试不扫码不会走到）
            MiyousheLoginWindow.LoginResult r = MiyousheLoginWindow.Show(Window.GetWindow(root));
            if (r.Ok && r.Credential != null)
            {
                try { vault.Save(r.Credential); recordLogin(r.Credential.Nickname); }
                catch (Exception ex) { recordProblem("凭证没存下来：" + Redact.Line(ex.Message)); }
            }
            else recordProblem(string.IsNullOrWhiteSpace(r.Reason) ? "这次没登上。" : r.Reason);
            repaint();
        };

        sign.Click += async (_, _) =>
        {
            sign.IsEnabled = false;
            state.Text = "正在签…";
            state.Foreground = ThemePalette.TextSecondary;
            SignOutcome? outcome = await runner.SignNowAsync().ConfigureAwait(true);
            if (outcome != null)
            {
                state.Text = CleanOutcome(outcome.Message);
                state.Foreground = outcome.Ok ? ThemePalette.Good : ThemePalette.Warn;
            }
            repaint();
        };

        bool logoutArmed = false;
        var resetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        resetTimer.Tick += (_, _) =>
        {
            logoutArmed = false;
            SetBtnText(logout, "退出登录");
            logout.Foreground = ThemePalette.TextPrimary;
            resetTimer.Stop();
        };
        logout.Click += (_, _) =>
        {
            if (!logoutArmed)
            {
                logoutArmed = true;
                SetBtnText(logout, "确认删除凭证？");
                logout.Foreground = ThemePalette.Bad;
                resetTimer.Start();
                return;
            }
            resetTimer.Stop();
            logoutArmed = false;
            SetBtnText(logout, "退出登录");
            logout.Foreground = ThemePalette.TextPrimary;

            inlineQr?.Hide();
            CredentialVault.Delete(vault.Path);
            ShellSettings settings = store.Load();
            settings.Miyoushe = new MiyousheStatus();
            store.Save(settings);
            MiyousheJournal.Write("退出登录", "凭证文件已删除。");
            repaint();
        };

        refresh = repaint;
        repaint();
        return root;
    }

    private static string CleanOutcome(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "";
        string s = Redact.Line(message);
        if (s.Contains("Something went wrong", StringComparison.Ordinal))
            return "上次签到没成功：服务端暂时不给结果（-502），不是账号坏了，过一阵再试。";
        return s;
    }

    private static void SetBtnText(Button b, string text)
    {
        b.Content = text;
        System.Windows.Automation.AutomationProperties.SetName(b, text);
    }
}
