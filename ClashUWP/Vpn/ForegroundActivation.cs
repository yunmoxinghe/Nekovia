namespace ClashUWP.Vpn
{
    /// <summary>
    /// 【前台激活 · 名字与键的唯一来源】<c>VpnChannel.ActivateForeground</c> 这条<b>双向</b>回路
    /// 两端的字面量都在这里：插件侧调它、前台侧在 <c>App.HandleActivation</c> 里接它。
    ///
    /// 【★ 为什么第一参不是 URI】官方签名是
    ///   <c>ValueSet ActivateForeground(String packageRelativeAppId, ValueSet sharedContext)</c>
    ///   （26100/28000 元数据逐字：<c>.local/vpnapi/VpnChannel_26100.cs:152</c>），
    ///   第一参是清单里的<b>包内入口 Id</b>，官方样例调的也是 <c>"App"</c>
    ///   （<c>.local/ref/sample_VpnPlugin.cs:231</c>）。不是"传一个 URI 让前台去解析"。
    ///   ⇒ 本仓清单里带 UI 的入口就是 <c>&lt;Application Id="App"&gt;</c>（另一个是
    ///   <c>VpnHost</c>，无头，见 Docs/29）；这个常量必须与清单逐字相同，
    ///   离线夹具读清单钉住这一条（Tools/YamlShapeTest）。
    ///
    /// 【★ 为什么键名也要收在一处】<c>sharedContext</c> 由插件放进
    ///   <c>VpnForegroundActivatedEventArgs.SharedContext</c>，前台再靠
    ///   <c>ActivationOperation.Complete(ValueSet)</c> 把结果交回去（样例就是靠它取
    ///   Username/Password）。两端各写一份字面量，改名时必有一端静默读空，
    ///   所以插件侧的写与前台侧的读共用下面这几个常量。本仓不用它取凭据（无凭据模型）。
    /// </summary>
    internal static class ForegroundActivation
    {
        /// <summary>
        /// 清单里带 UI 的那个 <c>&lt;Application Id="App"&gt;</c> 的 Id。
        /// ★ 改这个值必须同时改 <c>ClashUWP\Package.appxmanifest</c>（夹具会红）。
        /// </summary>
        internal const string AppEntryId = "App";

        /// <summary>SharedContext 的键：谁发起的（恒 <c>vpn-plugin</c>）。</summary>
        internal const string ContextSource = "src";

        /// <summary>SharedContext 的键：失败落在哪一段（与 <c>LogSession</c> 的 stage 同口径）。</summary>
        internal const string ContextStage = "stage";

        /// <summary>SharedContext 的键：插件宿主进程 id（排查"叫起来的是哪个进程"）。</summary>
        internal const string ContextPid = "pid";

        /// <summary>SharedContext 的键：给人看的原因短名（不是长句，长句归日志）。</summary>
        internal const string ContextReason = "reason";

        /// <summary><see cref="ContextStage"/> 的取值：Start 成功之后、Connect 失败之前的那一段。</summary>
        internal const string StagePostStart = "post-start";

        /// <summary><see cref="ContextReason"/> 的取值：内核/隧道起不来，需要人点重试。</summary>
        internal const string ReasonConnectFailed = "connect-failed";

        /// <summary>前台回执的键：前台确认收到（有这一键就算回执成功，值只是版本串）。</summary>
        internal const string ReplyAck = "ack";

        /// <summary>前台回执的键：前台自己失败了（拉起 UI 抛异常）。</summary>
        internal const string ReplyError = "err";

        /// <summary>回执里 <see cref="ReplyAck"/> 的值。</summary>
        internal const string AckOk = "1";
    }
}
