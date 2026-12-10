using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DragonButler.App.Theme;
using DragonButler.Core;
using DragonButler.Core.Miyoushe;

namespace DragonButler.App.Miyoushe;

/// <summary>
/// 米游社那一屏（v2 / B1）。
///
/// <para>
/// 里面只有一件事：<b>登录一次，然后每天签一次到</b>。看体力、看每日任务这些没有做——
/// 它们要的东西比签到多得多（每个游戏各一套接口），先把这条最短的路走通，
/// 比铺开一堆半成品更对得起「能用」这两个字。
/// </para>
///
/// <para>
/// <b>这一屏暂时住在主程序里</b>，接口层已经按「不依赖任何界面」写的（Core/Miyoushe 全是纯逻辑），
/// 等插件宿主落地后整块搬走即可。别在这里加只有主程序才有的依赖，那会让搬走变成重写。
/// </para>
///
/// <para>
/// <b>登录态只有两条路</b>：扫码（窗里那个按钮）与「已登录后再扫一次」。没有手填 cookie、
/// 没有从浏览器里捞——那两条路既不安全也不可靠，见 <see cref="MiyousheLoginWindow"/> 的说明。
/// </para>
/// </summary>
internal static class MiyoushePanel
{
    private static Brush Primary => ThemePalette.TextPrimary;
    private static Brush Secondary => ThemePalette.TextSecondary;
    private static Brush Dim => ThemePalette.TextDim;
    private static Brush Good => ThemePalette.Good;
    private static Brush Warn => ThemePalette.Warn;
    private static Brush Bad => ThemePalette.Bad;

    /// <summary>
    /// 造出整块。<paramref name="store"/> 是设置文件的出入口，
    /// 签完的结果写进 <see cref="MiyousheStatus"/>，凭证另走 <see cref="CredentialVault"/>。
    /// </summary>
    /// <param name="store">设置文件。</param>
    /// <param name="runner">
    /// 签到执行者。「现在签一次」走它的 <see cref="MiyousheRunner.SignNowAsync"/>，
    /// 而不是自己再发一遍请求——那样自动签到与手动签到会各有一份「正在跑」的闸，
    /// 两份结果互相覆盖，用户看到的是「明明签成功了，状态还写着上次失败」。
    /// </param>
    /// <param name="refresh">窗口关掉后由它自己失效，调用方不必管。</param>
    public static UIElement Build(ShellSettingsStore store, MiyousheRunner runner, out Action refresh)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(runner);

        // 凭证通道整屏共用一个实例：路径固定，每次 Load 都要读盘解 DPAPI，
        // 多建几个不会错但没必要。
        var vault = new FileCredentialStore();

        var host = new StackPanel();

        // ===== 标题与说明 =====
        host.Children.Add(new TextBlock
        {
            Text = "米游社签到",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = Primary,
            TextWrapping = TextWrapping.Wrap,
        });

        var intro = new TextBlock
        {
            Text = "用米游社 App 扫一次码，之后每天替你把这几个版块签一遍："
                 + "崩坏3、原神、崩坏2、未定事件簿、大别野、星穹铁道、绝区零。",
            FontSize = 12,
            LineHeight = 20,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Secondary,
        };
        AutomationProperties.SetAutomationId(intro, "Miyoushe_IntroText");
        host.Children.Add(intro);

        // ===== 当前登录状态 =====
        var accountBox = new Border
        {
            Margin = new Thickness(0, 14, 0, 0),
            Padding = new Thickness(14, 12, 14, 12),
            CornerRadius = new CornerRadius(8),
            Background = ThemePalette.AltCard,
            BorderBrush = ThemePalette.CardBorder,
            BorderThickness = new Thickness(1),
        };

        var accountStack = new StackPanel();

        var accountLine = new TextBlock
        {
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Primary,
            TextWrapping = TextWrapping.Wrap,
        };
        AutomationProperties.SetAutomationId(accountLine, "Miyoushe_AccountText");
        accountStack.Children.Add(accountLine);

        var accountHint = new TextBlock
        {
            FontSize = 11,
            LineHeight = 18,
            Margin = new Thickness(0, 5, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Dim,
        };
        AutomationProperties.SetAutomationId(accountHint, "Miyoushe_AccountHint");
        accountStack.Children.Add(accountHint);

        accountBox.Child = accountStack;
        host.Children.Add(accountBox);

        // ===== 按钮行 =====
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 12, 0, 0),
        };

        Button login = Small("Miyoushe_LoginButton", "扫码登录", "用米游社 App 扫一下，登录完这个窗口自动关。", true);
        row.Children.Add(login);

        Button sign = Small("Miyoushe_SignButton", "现在签一次", "马上签一遍，不用等到明天。", false);
        sign.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(sign);

        Button logout = Small("Miyoushe_LogoutButton", "退出登录", "把这份凭证从这台电脑上删掉。", false);
        logout.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(logout);

        host.Children.Add(row);

        // ===== 状态行：所有操作的结果都落在这 =====
        var state = new TextBlock
        {
            FontSize = 11.5,
            LineHeight = 19,
            Margin = new Thickness(0, 12, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Secondary,
        };
        AutomationProperties.SetAutomationId(state, "Miyoushe_StateText");
        host.Children.Add(state);

        // 「自动签到什么时候动」那一行。没有这一行的话，用户只能靠「明天来看看」验证。
        var nextLine = new TextBlock
        {
            FontSize = 11,
            LineHeight = 18,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Dim,
        };
        AutomationProperties.SetAutomationId(nextLine, "Miyoushe_NextLine");
        host.Children.Add(nextLine);

        // 「这一趟是谁在签」。装了插件就写插件名与版本，没装就写直连。
        // 不写这一行的话，「插件化」对用户就只是文档里的一句话。
        var sourceLine = new TextBlock
        {
            FontSize = 10.5,
            LineHeight = 17,
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Dim,
            Text = "签到由：" + runner.Source,
        };
        AutomationProperties.SetAutomationId(sourceLine, "Miyoushe_SourceLine");
        host.Children.Add(sourceLine);

        // ===== 限制说明：写清「什么情况下不会自动签」 =====
        host.Children.Add(new TextBlock
        {
            Text = "签到这件事只在管家开着的时候做。程序关了、电脑关了都不会跑，"
                 + "第二天打开也不会补签前一天的。",
            FontSize = 10.5,
            LineHeight = 17,
            Margin = new Thickness(0, 10, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Dim,
        });

        // ===== 刷新 =====
        // 「正在跑」的闸在执行者身上，不在这里：自动签到与手动签到共用一个，
        // 各存一份就会出现「自动正在跑、用户又点了一次」。
        void Repaint()
        {
            ShellSettings settings = store.Load();
            MiyousheStatus status = settings.Miyoushe;
            MiyousheCredential? cred = vault.Load();
            bool busy = runner.Busy;

            if (cred == null)
            {
                accountLine.Text = "还没登录。";
                accountLine.Foreground = Warn;
                accountHint.Text = "点「扫码登录」，手机扫一下就好。凭证只存在这台电脑上，加密的。";
                sign.IsEnabled = false;
                logout.IsEnabled = false;
                login.Content = "扫码登录";
                nextLine.Text = "";
            }
            else
            {
                string who = string.IsNullOrWhiteSpace(cred.Nickname)
                    ? (string.IsNullOrWhiteSpace(status.Nickname) ? "已登录" : status.Nickname)
                    : cred.Nickname;

                // 只有 stoken 没有 cookie_token 时，「到期会自动续」是假话：
                // 续期接口对这个号一律回 -464（2026-12-10 十条换法实测），
                // 直签又被 403 挡回。界面必须照实说，不然用户会以为它自己会好。
                accountLine.Text = who + (cred.HasCookie
                    ? (cred.CanRefresh ? "　（到期会自动续）" : "　（只能用到这次凭证过期）")
                    : "　（缺签到凭证）");
                accountLine.Foreground = Good;

                string last = status.DescribeLast();
                accountHint.Text = last.Length > 0
                    ? last
                    : "登录好了，还没签过。点「现在签一次」试试。";
                sign.IsEnabled = !busy;
                logout.IsEnabled = !busy;
                login.Content = "换一个账号";

                // 「它到底还会不会动」——只说「已登录」等于把这个问题留给用户猜。
                nextLine.Text = busy
                    ? "正在签…"
                    : MiyousheDaily.Describe(status, cred.CanSign, DateTimeOffset.Now);
            }

            // 执行者手上那句（比如「连不上」）比状态文件里的更新——状态文件是上一轮写的。
            string note = runner.LastNote.Length > 0 ? runner.LastNote : status.LastResult;
            state.Text = string.IsNullOrWhiteSpace(note) ? "" : Redact.Line(note);
            state.Foreground = status.LastOk ? Secondary : Warn;
        }

        // ===== 登录 =====
        //
        // 两条路，按下面跑的是谁来定，不由界面猜：
        //   · 装了插件 → 扫码协议在插件里（IQrLoginSource），主程序只画窗、只轮询；
        //   · 没装插件 → 主程序里那份迁移期的直连代码（MiyousheLoginWindow）。
        //
        // 用户看到的是同一个按钮、同一句话，因为「谁在签」已经是界面上的另一行
        // （Miyoushe_SourceLine）。把这件事藏起来才是错的。
        login.Click += (_, _) =>
        {
            var owner = Window.GetWindow(host);
            bool fromPlugin = runner.Backend is IQrLoginSource;

            if (fromPlugin)
            {
                AcceptPluginLogin(owner);
                return;
            }

            MiyousheLoginWindow.LoginResult result = MiyousheLoginWindow.Show(owner);

            if (result.Ok)
            {
                try
                {
                    vault.Save(result.Credential!);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                              or System.Security.Cryptography.CryptographicException)
                {
                    state.Text = "凭证没能存下来：" + Redact.Line(ex.Message) + "　再点一次扫码登录。";
                    state.Foreground = Bad;
                    return;
                }

                RecordLogin(result.Credential!.Nickname);
                state.Text = "登录好了。点「现在签一次」可以先跑一遍。";
                state.Foreground = Secondary;
            }
            else
            {
                RecordLoginProblem(result.Reason.Length > 0 ? result.Reason : "这次没登上。");
            }

            Repaint();
        };

        // 「登录好了」这件事两条路说法一样：开自动签到、记昵称、记时刻。
        // 抽出来是因为插件那条路上没有 MiyousheCredential 可传——凭证在插件
        // 交回句柄时就已经由主程序写进保险库了，这里只剩状态要记。
        void RecordLogin(string nickname)
        {
            ShellSettings settings = store.Load();
            MiyousheStatus status = settings.Miyoushe;
            status.Enabled = true;
            if (!string.IsNullOrWhiteSpace(nickname)) status.Nickname = nickname;
            status.LastResult = "登录好了。";
            status.LastOk = true;
            status.LastAt = DateTimeOffset.Now;
            store.Save(settings);
        }

        // 没登上也要落盘。这条以前是直接写 state.Text 然后 Repaint()——
        // Repaint 从 status.LastResult 重画，刚写的那句当场被空串盖掉，
        // 用户看到的是「点了按钮什么都没发生」。失败原因必须走同一份状态。
        void RecordLoginProblem(string message)
        {
            ShellSettings settings = store.Load();
            MiyousheStatus status = settings.Miyoushe;
            status.LastResult = message;
            status.LastOk = false;
            status.LastAt = DateTimeOffset.Now;
            store.Save(settings);
        }

        // 插件那条路：窗只负责画码与轮询，凭证由插件经 HostCredentialBroker
        // 写进同一个保险库（CreateCredentialAsync），所以这里不再存一次——
        // 存第二次会把刚写进去的那份用同一个值覆盖一遍，白读一次盘。
        void AcceptPluginLogin(Window? owner)
        {
            var qr = (IQrLoginSource)runner.Backend;
            PluginQrLoginWindow.PluginLoginResult result = PluginQrLoginWindow.Show(owner, qr);

            if (result.Handle == null)
            {
                RecordLoginProblem(result.Reason.Length > 0 ? result.Reason : "这次没登上。");
                Repaint();
                return;
            }

            // 昵称：插件那边问一次；问不到就用库里那份（扫码回包本身带昵称）。
            MiyousheCredential? saved = vault.Load();
            string nickname = saved?.Nickname ?? "";

            if (saved == null || !saved.CanSign)
            {
                RecordLoginProblem("登录窗口说成了，但保险库里没有凭证。再点一次扫码登录。");
                Repaint();
                return;
            }

            RecordLogin(nickname);
            Repaint();
        }

        // ===== 签到 =====
        sign.Click += async (_, _) =>
        {
            sign.IsEnabled = false;
            state.Text = "正在签…";
            state.Foreground = Secondary;

            SignOutcome? outcome = await runner.SignNowAsync().ConfigureAwait(true);

            // null = 正在签（自动那边已经在跑），或者网络层直接崩了。
            // 两种都不该把界面留在「正在签…」上，下面统一重画成执行者的说法。
            if (outcome != null)
            {
                state.Text = outcome.Message;
                // 「要重新登录」是警告色，一般失败也是警告色但说法不同——
                // 前者可以靠用户扫码解决，后者只能等。
                state.Foreground = outcome.Ok ? Secondary : Warn;
            }

            Repaint();
        };

        // ===== 退出登录 =====
        logout.Click += (_, _) =>
        {
            CredentialVault.Delete(vault.Path);

            ShellSettings settings = store.Load();
            settings.Miyoushe = new MiyousheStatus();
            store.Save(settings);

            MiyousheJournal.Write("退出登录", "凭证文件已删除。");

            state.Text = "已经退出。凭证从这台电脑上删掉了，想再用要重新扫一次。";
            state.Foreground = Secondary;
            Repaint();
        };

        Repaint();
        refresh = Repaint;
        return host;
    }

    private static Button Small(string automationId, string text, string tip, bool primary)
    {
        var button = new Button
        {
            Style = (Style)Application.Current.FindResource(primary ? "PanelPrimaryButton" : "PanelButton"),
            Content = text,
            Height = 30,
            Padding = new Thickness(14, 0, 14, 0),
            FontSize = 12,
            ToolTip = tip,
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = primary ? ThemePalette.Accent : ThemePalette.Inset,
            Foreground = primary ? ThemePalette.AccentText : ThemePalette.TextPrimary,
            BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, text);
        return button;
    }
}
