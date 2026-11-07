namespace ClashUWP.Vpn
{
    /// <summary>
    /// 【归因判据】把 <see cref="ProcessLookupProbe"/> 那三步的读数折成一句结论。
    ///
    /// ★★ 单独成一份纯函数的理由，就是上一版犯过的那次错（原文见
    ///   <see cref="ProcessLookupProbe"/> 类注释 ②）：判读当时写在探针里、只看 <c>ok > 0</c>，
    ///   于是"只读到自己 + 取表被拒"被印成了"PROCESS-NAME/PROCESS-PATH 有戏"。
    ///   那条句子是会被人当结论读的（界面、logtail、Docs 都直接印它），
    ///   所以"什么读数算有戏、什么读数算死"必须能离线钉住 —— 而探针本体要扫真进程、
    ///   要 P/Invoke，夹具进不去。把判据搬到这里，夹具就能拿假读数断言真结论。
    ///
    /// 【三条判据，逐条为什么这么定】
    ///   1. <b>取表是第一道闸</b>：mihomo 拿到连接才能反查 pid，
    ///      <c>GetExtendedTcpTable/UdpTable</c> 被挡（实测前台那边 rc=5 ACCESS_DENIED）
    ///      ⇒ 后面就算能 OpenProcess 也没有 pid 可查，归因整体不成立。
    ///   2. <b>只有"别人"算数</b>：规则要匹配的是别的进程发起的连接，
    ///      读到自己那颗进程的路径证明不了任何事（本包那颗 exe 就在 WindowsApps 里，
    ///      <c>OpenProcess</c> 对自己必然成功）。
    ///   3. <b>AppContainer 单独说</b>：它是解释"为什么取不到"的原因，
    ///      不参与"能不能"的判定 —— 万一哪天宿主形态变了（非容器），
    ///      结论应当跟着读数走，而不是跟着"我们以为的笼子"走。
    /// </summary>
    internal static class ProcessLookupVerdict
    {
        /// <summary>探针三步的读数（纯数据，没有 Win32 句柄，所以能离线造）。</summary>
        internal readonly record struct Reading(
            bool IsAppContainer,
            bool TcpTableReadable,
            int ForeignPathOk,
            int SelfPathOk,
            int OpenProcessDenied,
            int VisibleForeignProcesses);

        /// <summary>
        /// 归因这一件事成不成立 —— <b>唯一</b>的判据口径：
        /// 取表给结果 <b>且</b> 至少读到过一个别的进程的可执行路径。
        /// </summary>
        internal static bool CanAttribute(in Reading r) =>
            r.TcpTableReadable && r.ForeignPathOk > 0;

        /// <summary>回一句给人和日志读的结论（不含读数本身，读数是前面三段印的）。</summary>
        internal static string Describe(in Reading r)
        {
            if (CanAttribute(r))
                return "⇒ 本进程能按连接归因到别的进程，PROCESS-NAME/PROCESS-PATH 有戏";

            string cause = r.IsAppContainer
                ? "本进程在 AppContainer 里"
                : "本进程不在容器里但调用仍没给结果";
            string which = !r.TcpTableReadable
                ? "取表这一步就被挡（拿不到 端口→pid）"
                : r.ForeignPathOk == 0
                    ? (r.SelfPathOk > 0
                        ? "只读到自己，别人一个都没成"
                        : "一个路径都没读到")
                    : "取表与其他路径读数不一致，按保守判不成立";
            return $"⇒ {cause}：{which} ⇒ 名单会" +
                   "存得下、注得进、但永远不命中，而且不报错（静默失败）";
        }
    }
}
