using System;
using System.Collections.Generic;

using Windows.Foundation.Metadata;

namespace ClashUWP.Vpn
{
    /// <summary>
    /// 【共享层 · 平台能力闸】数据面那一族 <c>VpnChannel</c> 成员在<b>本台机器</b>上到底存不存在。
    ///
    /// ══ 为什么这一格不是洁癖 ══
    ///   我们的数据面<b>整条</b>建立在
    ///   <c>Get/Append/Flush{Send,Receive}PacketBuffer*</c> 六员之上（档 2 是产品默认形态，
    ///   主修的是 send 缓冲池 7188 那次 3.5 分钟整机黑洞）。而这一族的引入版本是
    ///   <c>10.0.20348</c> / <c>UniversalApiContract v12</c>，
    ///   <c>ClashUWP.csproj</c> 的 <c>TargetPlatformMinVersion</c> 却是
    ///   <c>10.0.17763.0</c> ⇒ 清单承诺能装的最低版本上，这六员<b>平台不保证存在</b>，
    ///   而我们以前一个都没查（Docs/76 §五 的那三行事实链）。
    ///   症状不会是"报错"，而是"隧道装上但没有包" —— 最难归因的那一类。
    ///
    /// ══ 形状是官方的，不是我们发明的 ══
    ///   官方 sample <c>.local/ref/sample_VpnPlugin.cs:2001</c> 的
    ///   <c>CheckAPIsExist(VpnChannel)</c> 逐个用
    ///   <c>ApiInformation.IsMethodPresent(type, member, parameterCount)</c> 挡的
    ///   <b>正是这同族</b>（外加 <c>ActivateForeground</c>），文件注释原文
    ///   <i>"If they don't exist, we cause the app to fail to connect."</i>，
    ///   调用点在 <c>:148</c>（<c>Connect</c> 开头）、失败即 <c>throw</c>。
    ///   ⇒ 本类沿用三件事：①按<b>成员</b>查而不是按<b>版本号</b>猜；②参数个数进表
    ///   （<c>IsMethodPresent</c> 那个重载要它）；③缺了就<b>不 Start</b>。
    ///   改了一件事：sample 直接抛裸异常，我们走仓里既有的官方失败出口
    ///   <see cref="ClashVpnPlugin"/> 的 <c>AbortOrThrow</c>（<c>TerminateConnection</c>
    ///   优先，重连场景按条文改用抛异常），并把结论写进滚动日志与快照。
    ///
    /// ══ 失败方向：只在"确定不存在"时拆连接 ══
    ///   <c>ApiInformation</c> 本身若抛异常，我们<b>得不到</b>"不存在"这个结论，
    ///   此时<b>fail-open</b>（照旧 Start）并把探针故障记成一整行 <c>Warn</c>。
    ///   理由是本仓那条反复成立的纪律：判据不可信时绝不动手（Docs/33 哨兵、Docs/45 读数中毒
    ///   两次都是拿"读不出"当"读出了坏值"，代价是整机级别）。
    ///   拿元数据查询失败去拆一条<b>本来能连通</b>的会话，方向反了。
    ///
    /// ══ 探针为什么做成委托 ══
    ///   <c>ApiInformation</c> 是 WinRT 静态类 ⇒ 离线夹具（<c>Tools/*Test</c> 那些
    ///   <c>net10.0</c> 控制台 + 编译桩）里没有它。把"问平台"留成一个可注入的缝，
    ///   本类的<b>判定与记账</b>（缺哪些、怎么出声、探针抛了怎么办、结果缓存）就全部可断言；
    ///   真实探针 <see cref="RealProbe"/> 只有一行，它自己不需要测试，
    ///   需要测试的是"拿到 false 之后我们做什么"。
    /// </summary>
    internal static class PlatformCapability
    {
        /// <summary>数据面那一族所属的 API contract 名（条文原文用这个名字）。</summary>
        internal const string ContractName = "Windows.Foundation.UniversalApiContract";

        /// <summary>
        /// 数据面那一族的引入版本：<b>v12</b>（= 10.0.20348）。
        /// ★ 只用于<b>记账</b>（判据行里 <c>contract12=</c> 那一格），
        ///   不作为拆连接的判据 —— 成员在不在由 <see cref="DataPlaneRequired"/> 逐个问。
        ///   留它是因为事后取证时"contract 没到"和"contract 到了但成员缺"是两种不同的机器。
        /// </summary>
        internal const int DataPlaneContractVersion = 12;

        /// <summary>被查询的类型。<c>IsMethodPresent</c> 要的是<b>投影类型全名</b>字符串。</summary>
        private const string VpnChannelTypeName = "Windows.Networking.Vpn.VpnChannel";

        /// <summary>
        /// 数据面<b>必需</b>成员表 —— 六员，缺一就不进 <c>Start</c>。
        ///
        /// ★ 这张表是"我们用了哪些数据面成员"的<b>唯一</b>定义处。
        ///   以前这个数字散在 Docs/76 §二 的一句散文和插件里 38 个调用点上（
        ///   <c>GetVpnSendPacketBuffer</c> 10 处、<c>FlushVpnSendPacketBuffers</c> 7 处……），
        ///   新增一族成员时"要不要进闸"这件事没有任何地方会提醒。
        ///   参数个数写进表是因为 <c>IsMethodPresent</c> 的重载就要它（同 sample），
        ///   也顺带钉住"我们调的是哪一个重载"：<c>Get*</c> 与 <c>Flush*</c> 是 0 参，
        ///   <c>Append*</c> 是 1 参（那个 buffer）。
        /// </summary>
        internal static readonly (string Type, string Member, uint Parameters)[] DataPlaneRequired =
        {
            (VpnChannelTypeName, "GetVpnSendPacketBuffer", 0u),
            (VpnChannelTypeName, "AppendVpnSendPacketBuffer", 1u),
            (VpnChannelTypeName, "FlushVpnSendPacketBuffers", 0u),
            (VpnChannelTypeName, "GetVpnReceivePacketBuffer", 0u),
            (VpnChannelTypeName, "AppendVpnReceivePacketBuffer", 1u),
            (VpnChannelTypeName, "FlushVpnReceivePacketBuffers", 0u),
        };

        /// <summary>
        /// <b>可选</b>能力：缺了不拆连接，只是对应那一格功能没有。
        ///
        /// <c>ActivateForeground</c> 官方 sample 也把它塞进 <c>CheckAPIsExist</c>，
        /// 但那是 sample 自己的形态（它拿前景激活做认证）；我们的取向是"绝不自动弹前台"
        /// （Docs/63/64 那条纪律），所以这一员是<b>按需</b>用、用之前查，
        /// 查不到就退到"不弹前台、只出声"，而不是拒绝连接。
        /// </summary>
        internal static readonly (string Type, string Member, uint Parameters) ActivateForegroundMember =
            (VpnChannelTypeName, "ActivateForeground", 2u);

        /// <summary>可注入的探针：<c>(类型全名, 成员名, 参数个数) → 存在与否</c>。</summary>
        internal delegate bool MemberProbe(string typeName, string member, uint parameterCount);

        /// <summary>
        /// 一次 Connect 的<b>完整判定结果</b>（不可变）。
        /// 之所以带 <see cref="ProbeFaulted"/>：调用方要能分辨"平台说了不在"与"我们没问到"。
        /// </summary>
        internal readonly struct CheckResult
        {
            internal CheckResult(bool dataPlanePresent, string missing, bool probeFaulted,
                                  bool contractV12, string probeError)
            {
                DataPlanePresent = dataPlanePresent;
                Missing = missing;
                ProbeFaulted = probeFaulted;
                ContractV12 = contractV12;
                ProbeError = probeError;
            }

            /// <summary>六员是否<b>全部</b>在场。探针故障时为 true（fail-open，见 <see cref="ProbeFaulted"/>）。</summary>
            internal bool DataPlanePresent { get; }

            /// <summary>缺席成员名，逗号连接；全在场时为空串。</summary>
            internal string Missing { get; }

            /// <summary>探针本身抛过 ⇒ 本结论<b>不可信</b>，调用方不得据此拆连接。</summary>
            internal bool ProbeFaulted { get; }

            /// <summary>contract v12 是否在场。纯记账，不参与拆连接判定。</summary>
            internal bool ContractV12 { get; }

            /// <summary>探针抛出的原话（类型名 + 消息）；没抛为空串。</summary>
            internal string ProbeError { get; }

            /// <summary>
            /// 判据行本体 —— 滚动日志与快照共用<b>这一个</b>字符串，
            /// 免得"日志说的"和"档案里存的"变成两份真值表（Docs/72 那条纪律）。
            /// </summary>
            internal string Describe()
            {
                string head = ProbeFaulted
                    ? $"dataplane=未问到（fail-open，照旧 Start） contract{DataPlaneContractVersion}={(ContractV12 ? 1 : 0)}"
                    : DataPlanePresent
                        ? $"dataplane=ok contract{DataPlaneContractVersion}={(ContractV12 ? 1 : 0)}"
                        : $"dataplane=缺成员→不 Start contract{DataPlaneContractVersion}={(ContractV12 ? 1 : 0)}";
                string tail = Missing.Length == 0 ? "" : $" 缺={Missing}";
                string err = ProbeError.Length == 0 ? "" : $" 探针异常={ProbeError}";
                return head + tail + err;
            }
        }

        /// <summary>
        /// 真实探针：直接转调 <see cref="ApiInformation"/>。
        /// ★ 本方法<b>不吞异常</b> —— 吞在这里就看不见"探针自己坏了"，
        ///   而"看不见"正是 Docs/76 §五 那条缺陷的形状（读不出与读不出是两回事）。
        ///   兜异常是 <see cref="Check"/> 的职责。
        /// </summary>
        internal static bool RealProbe(string typeName, string member, uint parameterCount) =>
            ApiInformation.IsMethodPresent(typeName, member, parameterCount);

        /// <summary>真实 contract 查询。<c>ApiInformation.IsApiContractPresent</c> 要 int。</summary>
        internal static bool RealContractProbe() =>
            ApiInformation.IsApiContractPresent(ContractName, DataPlaneContractVersion);

        /// <summary>
        /// 跑一遍 <see cref="DataPlaneRequired"/>，返回缺席清单与探针故障标记。
        /// 纯函数（判定只依赖注入的探针），所以夹具可以直接钉住矩阵。
        /// </summary>
        internal static CheckResult Check(MemberProbe probe, Func<bool> contractProbe)
        {
            var missing = new List<string>();
            // 探针抛了：记一次，<b>停止继续问</b>（继续问只会刷同一句异常），
            // 并把结论标成"未问到"而不是"不存在"。
            bool faulted = false;
            string probeError = "";
            try
            {
                foreach ((string type, string member, uint parameters) in DataPlaneRequired)
                    if (!probe(type, member, parameters))
                        missing.Add(member);
            }
            catch (Exception ex)
            {
                faulted = true;
                probeError = ex.GetType().Name + ": " + ex.Message;
                missing.Clear();
            }

            bool contract;
            try { contract = contractProbe(); }
            catch { contract = false; }   // contract 那一格只是记账，坏了不单独出声

            // fail-open：问到"全在"= true；没问到 = 也 true（但 ProbeFaulted 会带着走）。
            bool present = faulted || missing.Count == 0;
            return new CheckResult(present, string.Join(",", missing), faulted, contract, probeError);
        }

        /// <summary>
        /// 某个<b>可选</b>成员在不在。这里<b>必须</b>兜异常：调用方的语义是
        /// "有就用、没有就走另一条"，探针坏了不等于成员不在，但也不值得为一次能力查询
        /// 把整条连接拆掉 ⇒ 兜住后按"不在"处理，并让调用方自己决定要不要出声。
        /// </summary>
        internal static bool OptionalMemberPresent(MemberProbe probe,
                                                   (string Type, string Member, uint Parameters) member)
        {
            try { return probe(member.Type, member.Member, member.Parameters); }
            catch { return false; }
        }

        // ── 进程级缓存 ────────────────────────────────────────────────────
        // 元数据在一次进程生命周期里不会变 ⇒ 只问一次（官方 sample 的 ApisExist
        // 同样是实例级缓存，见 :148 那句"first connection attempt we assume they do not"）。
        // 判据行每次 Connect 照记，所以"缓存"不会让日志少一行。
        private static CheckResult? _cached;

        /// <summary>
        /// 产品入口：带缓存的一次 <see cref="Check"/>。
        /// 同时把结果存进 <see cref="Last"/>，让快照与状态读数拿得到同一份。
        /// </summary>
        internal static CheckResult CheckDataPlane()
        {
            if (_cached.HasValue)
                return _cached.Value;
            CheckResult r = Check(RealProbe, RealContractProbe);
            _cached = r;
            Last = r;
            return r;
        }

        /// <summary>最近一次检查结论；从未查过为 <c>null</c>（快照要印"未查"而不是空串）。</summary>
        internal static CheckResult? Last { get; private set; }

        /// <summary>
        /// 可选成员的产品侧查询（带 <see cref="RealProbe"/>）。
        /// 结果同样缓存：能力位在一次进程内是常量。
        /// </summary>
        private static readonly Dictionary<string, bool> _optionalCache = new();

        internal static bool ActivateForegroundAvailable
        {
            get
            {
                string key = ActivateForegroundMember.Member;
                if (_optionalCache.TryGetValue(key, out bool cached))
                    return cached;
                bool ok = OptionalMemberPresent(RealProbe, ActivateForegroundMember);
                _optionalCache[key] = ok;
                return ok;
            }
        }

        /// <summary>夹具用：清掉缓存，让"只问一次"这条也能被断言。</summary>
        internal static void ResetCacheForTests()
        {
            _cached = null;
            Last = null;
            _optionalCache.Clear();
        }
    }
}
