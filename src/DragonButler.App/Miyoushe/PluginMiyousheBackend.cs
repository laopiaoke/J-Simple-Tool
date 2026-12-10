using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DragonButler.Core.Miyoushe;
using DragonButler.Core.Plugins;
using DragonButler.PluginContract;

namespace DragonButler.App.Miyoushe;

/// <summary>
/// 插件实现：真协议在插件包里，这边只负责「找到插件、把句柄递过去、把结果翻译成界面认的形状」。
///
/// <para>
/// <b>这里一行协议都没有</b>——没有 URL、没有盐、没有签名函数。加上一行就是架构违规。
/// 想验证这一点，看这个文件用什么：只有 <see cref="IMiyoushePlugin"/> 和界面用的
/// <see cref="SignOutcome"/>。
/// </para>
/// </summary>
internal sealed class PluginMiyousheBackend : IMiyousheBackend, IQrLoginSource
{
    private readonly PluginInstaller _installer;
    private readonly HostCredentialBroker _broker;
    private readonly IMiyoushePlugin _plugin;

    private PluginMiyousheBackend(PluginInstaller installer, HostCredentialBroker broker, IMiyoushePlugin plugin)
    {
        _installer = installer;
        _broker = broker;
        _plugin = plugin;
    }

    /// <inheritdoc />
    public string Source => "插件 " + _plugin.Name + " " + _plugin.Version;

    /// <summary>
    /// 找装好的米游社插件。找不到返回 null + 一句为什么——调用方据此决定是退回直连、
    /// 还是在界面上直说「还没装插件」。
    /// <b>不静默退回</b>：用户点了「签到」，结果被别的东西签了，那是最难查的一类问题。
    /// </summary>
    public static PluginMiyousheBackend? TryCreate(
        PluginInstaller installer, HostCredentialBroker broker, out string why)
    {
        why = "";

        var candidates = installer.ListInstalled()
            .Where(p => p.Usable && p.Plugin is IMiyoushePlugin)
            .Select(p => (IMiyoushePlugin)p.Plugin!)
            .ToList();

        if (candidates.Count == 0)
        {
            why = "还没装米游社插件。";
            return null;
        }

        if (candidates.Count > 1)
        {
            // 装了两份不猜哪份算数：两份都发请求等于一天签两次，其中一份还可能是坏的。
            why = $"装了 {candidates.Count} 个米游社插件，不知道听谁的。先删掉多余的。";
            return null;
        }

        return new PluginMiyousheBackend(installer, broker, candidates[0]);
    }

    /// <inheritdoc />
    public async Task<SignOutcome> SignInAsync(CancellationToken ct)
    {
        CheckinResult result = await _plugin.CheckinAsync(_broker.Handle, ct).ConfigureAwait(false);

        // 插件说「没成」时，把它的细节合成一句人话。界面只认 Message，
        // 而插件给的 Details 是逐条分的——合成放在这里，插件不用猜界面的形状。
        string message = result.Details.Count > 0
            ? string.Join("；", result.Details.Where(d => !string.IsNullOrWhiteSpace(d)))
            : (result.Success ? "签好了。" : "没签上。");

        return new SignOutcome
        {
            Ok = result.Success,
            NeedLogin = !result.Success && MiyousheSignService.IsCredentialProblem(message),
            Message = message,
            Coin = result.Coins,
            At = DateTimeOffset.Now,
        };
    }

    /// <summary>
    /// 扫码登录。<b>协议在插件里</b>，这里只是把宿主那只手递过去。
    ///
    /// <para>
    /// 要票发生在插件构造函数里（几秒钟的网络往返），所以这个方法可能阻塞几秒。
    /// 调用方是界面的按钮点击，阻塞会冻住界面——<see cref="PluginQrLoginWindow"/>
    /// 因此只在窗口 <c>Loaded</c> 之后才调，那时窗口已经画出来了，
    /// 用户看到的是「正在向米游社要二维码…」而不是一个没反应的程序。
    /// </para>
    /// </summary>
    public LoginQrSession BeginQrLogin(QrWindowHost host) => _plugin.BeginQrLogin(host);
}
