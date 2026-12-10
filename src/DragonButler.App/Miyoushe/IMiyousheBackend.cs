using System;
using System.Threading;
using System.Threading.Tasks;
using DragonButler.Core.Miyoushe;

namespace DragonButler.App.Miyoushe;

/// <summary>
/// 「签一次」这件事的抽象。<b>主程序只认这个接口，不认协议。</b>
///
/// <para>
/// 存在的理由写在 AGENTS.md 的架构红线里：米游社一改风控，换插件就行，主程序一行不动。
/// 这个接口就是「一行不动」的落点——卡片、状态行、定时器全都对着它说话，
/// 谁在下面实现（插件 / 迁移期的直连代码）对上面不可见。
/// </para>
///
/// <para>
/// <b>方法只收状态、不发凭证明文</b>：凭证在实现里面自己取（插件走句柄，直连走保险库）。
/// 把凭证传进来会让这个接口变成「谁拿到它谁就能读凭证」，那正好是要避免的。
/// </para>
/// </summary>
internal interface IMiyousheBackend
{
    /// <summary>
    /// 这个实现是从哪来的。写在界面上——「你在用插件」和「你在用还没拆完的直连代码」
    /// 是两件不同的事，用户有权知道。
    /// </summary>
    string Source { get; }

    /// <summary>签一次。凭证问题（没登录、过期）通过 <see cref="SignOutcome.NeedLogin"/> 表达，不抛。</summary>
    Task<SignOutcome> SignInAsync(CancellationToken ct);
}

/// <summary>
/// 「扫码这件事交给它」的接口。<b>只有插件实现</b>。
///
/// <para>
/// 为什么不并进 <see cref="IMiyousheBackend"/>：直连那条路的扫码是窗口自己干的
/// （窗里直接调 Core 的 <c>MiyousheQr</c>），没有一个「后台」可言。并进主接口就得
/// 让直连实现一个只会抛 <c>NotSupportedException</c> 的方法——那等于用接口形状
/// 撒谎。分开之后，能不能扫码是一眼可见的 <c>is</c> 判断。
/// </para>
/// </summary>
internal interface IQrLoginSource
{
    /// <summary>向插件要一张码。同步返回，调用方拿着会话自己轮询。</summary>
    DragonButler.PluginContract.LoginQrSession BeginQrLogin(
        DragonButler.PluginContract.QrWindowHost host);
}
