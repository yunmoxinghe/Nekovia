namespace ClashUWP.Backend
{
    /// <summary>
    /// ★【1.0.157 · P1】切换第一相位的结果词表从 <c>VpnProfileSetup</c> 搬到这里，
    /// 单成一份 <b>WinRT-free</b> 文件：判据（下面那个 <see cref="SwitchReloadPolicy"/>）
    /// 要能被 <c>Tools/YamlShapeTest</c> 逐字 link 进来；而 <c>VpnProfileSetup</c> 本体带
    /// WinRT，link 不动（同一处置见 <c>SessionPresence.cs</c> / <c>SessionVocabulary.cs</c>）。
    /// 枚举成员语义与 1.0.109~1.0.114 的原文完全一致，未改一字。
    /// </summary>
    internal static partial class VpnProfileSetup
    {
        /// <summary>
        /// ★【1.0.109 · 用户指令「更换订阅遵循先断开、后修改、再重连」】切换第一相位的五种结果。
        /// 写成枚举而不是让调用方嗅探回话字符串：调用方要靠它决定"改完之后要不要重连"，
        /// 而嗅探文本正是 Docs/45 §八.5 那条"声称改了盘、只看自己写的日志行"的同族坑。
        /// </summary>
        internal enum SwitchSeat
        {
            /// 本来就没有活动会话 ⇒ 没有要重连的东西（「空壳不拨号」是已验收口径）。
            /// ★【1.0.110】这一档现在<b>只</b>在"清单里每条本包条目都读得出来、且都不是会话态"时给出；
            ///   读数坏掉的条目改由 <see cref="SwitchSeat.SessionStateUnknown"/> 如实回话。
            NoSession,
            /// 会话已经在这条目标订阅上 ⇒ 不拆，改完也不重拨。
            AlreadyTarget,
            /// 旧会话确认收干净 ⇒ 修改可以落，且改完<b>必须</b>重连（不能把用户留在断的上面）。
            TornDown,
            /// ★【1.0.110】台上<b>有没有会话这件事本身不可知</b>（有条目的 <c>ConnectionStatus</c> 读不出，
            ///   而网络栈那两条判据已被实测证明不足以断定"没会话"，见 <see cref="ProveNoLiveSessionAsync"/>
            ///   与 Docs/51 §七.4）。处置：<b>不重拨</b>，但修改照走 ——
            ///   它既不制造新会话，也不比 1.0.108 之前多写一笔。
            ///   ★【1.0.113 · Docs/58】到达这一档之前会先<b>逐条发断开并等读数恢复</b>；
            ///   任一条恢复就升格成 <see cref="TornDown"/>（改完重拨），只有全都不恢复才停在这里。
            ///   ★【1.0.114 · Docs/59】再往下还有一档：<b>整组删旧建新</b>；新清单复核后全干净 ⇒ 升格
            ///   <see cref="TornDown"/>，仍读不出才停在 <see cref="SessionStateUnknown"/>（回话带"删建已试过"）。
            SessionStateUnknown,
            /// 拆不干净 ⇒ 调用方必须停在「未修改」，一个字都不动。
            /// ★【1.0.114 · Docs/59】新增一种成因：删旧建新<b>之后</b>新条目显形成
            ///   <c>Connected</c>/<c>Connecting</c>（"会话其实活着"这件事被重建后的干净读数证实了）
            ///   ⇒ 这一刻绝不能进"后修改"，整段停在未修改。
            Refused,
        }
    }

    /// <summary>
    /// ★【1.0.157 · P1】②「后修改」段里，前台还要不要再当场做一次
    /// <c>PUT /configs?force=true</c> 热重载。
    ///
    /// 【判据】只有 <see cref="VpnProfileSetup.SwitchSeat.TornDown"/>（会重拨）不需要：
    ///   ③ 拨出去的那条 profile 自带 <c>subId</c>，插件在 <c>Connect</c> 里直接按新订阅做配置源，
    ///   配置变了它自己还会 PUT /configs（1.0.113 的订正，见
    ///   <c>SubscriptionManager.ActivateAsync</c> 那段 ★★ 注释）。此时前台再等一次
    ///   10s 超时的热重载，纯属白等：实测一次切换因此从约 11s 拖到 21.25s
    ///   （app.log 01:20:55.150 → 01:21:16.401，01:21:08.889 就是那次 10s 超时）。
    ///
    /// 【必须保留 reload 的几支】<c>Refused</c> 根本进不到修改段；
    ///   <c>AlreadyTarget</c> / <c>NoSession</c> / <c>SessionStateUnknown</c> 都<b>不重拨</b>，
    ///   那一刻"配置就位"全靠这次热重载 —— 删掉它会把"已切到新订阅"变成谎报。
    /// </summary>
    internal static class SwitchReloadPolicy
    {
        internal static bool NeedsForegroundReload(VpnProfileSetup.SwitchSeat seat) =>
            seat != VpnProfileSetup.SwitchSeat.TornDown;
    }
}
