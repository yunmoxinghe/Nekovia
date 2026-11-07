#nullable enable
using System.Collections.Generic;

namespace ClashUWP.Backend;

/// <summary>
/// ★【1.0.140 · Docs/82 §三.2】一条 profile 读数在"有没有会话"这个问题上的最小输入。
///
/// 【为什么单独成一份纯函数文件】"有没有会话"这件事原本散在 <c>VpnProfileSetup</c> 的六处循环里，
/// 每处自己写一遍"跳过哪几条、什么算会话、读不出算什么" —— 1.0.140 查出其中五处把
/// <b>探测条目按名字排除</b>，于是"探测自己拨起来的会话"对全部判据隐形，写入闸在这种时刻照判干净
/// （= 官方背书的那条僵尸条目诞生条件）。同一个词表写六遍就是这类分歧的产地。
/// 【为什么 WinRT-free】本包所有离线夹具（<c>Tools\YamlShapeTest</c> 等）只 link 纯文本进、
/// 纯数据出的那份实现；判据要能钉死，就必须能脱离 WinRT 编译。
/// </summary>
internal readonly struct ProfileReading
{
    internal ProfileReading(string name, string status, bool isOurs)
    {
        Name = name ?? "";
        Status = status ?? "";
        IsOurs = isOurs;
    }

    /// <summary>条目名（<c>VpnPlugInProfile.ProfileName</c> 的读数）。</summary>
    internal string Name { get; }

    /// <summary>已经降级过的状态字符串 —— 读属性抛异常时由调用方传 <see cref="SessionVocabulary.Unreadable"/>。</summary>
    internal string Status { get; }

    /// <summary>这条是不是本包的（<c>IsOurs</c> 的判据带 WinRT，留在那边算）。</summary>
    internal bool IsOurs { get; }
}

/// <summary>
/// ★【1.0.140 · Docs/82 §三.2】"什么算会话、什么算读不出、哪条名字不许参与判定"的<b>唯一</b>词表。
///
/// 【本批改了什么】旧写法在会话判定里跳过 <c>ClashUWP-Probe</c> / <c>ClashUWP-Dataface</c>
/// （原意是"探测条目不是用户条目，别把它的名字算进归属/显示"），结果连"它此刻是不是那条活会话"
/// 一起跳掉了。官方建模是<b>至多一条活动会话</b>（UwpVpnPluginSample L80），而探测条目是
/// <b>真的会拨号</b>的（<c>StartupProbes</c> Add 完就 ConnectProfileAsync）⇒ 探测在飞的那几十秒里，
/// 全局写入闸看不见会话。这里把两件事拆开：<b>归属/显示</b>仍然可以按名字排除（那是另一处逻辑），
/// <b>会话判定</b>一律看全 —— 探测条目也不例外。
/// 【"读不出"为什么不直接当拒绝】Docs/82 §三.2 的代价说明：<c>0x80070006</c> 坏掉的条目在真机上是
/// 长期存在的（跨进程、跨删建不自愈），若"读不出"整轮拒绝写入，本机这一条会把此后所有对账永久锁死
/// （<c>VpnProfileSetup</c> 原注释里那条担心是真的）。所以这里回的是<b>三态</b>：
/// <see cref="Live"/> 非空 ⇒ 拒绝；<see cref="Unreadable"/> 非空 ⇒ 允许写<b>别的</b>条目，
/// 但判据句必须如实带上"这几条看不见"，且调用方<b>不许</b>把这些条目自己当写入对象。
/// 口径同 1.0.113 的 <c>SessionPresence.Unreadable</c> 与 Docs/55 §八"不许用肯定句式冒充"。
/// </summary>
internal static class SessionVocabulary
{
    /// <summary>读属性抛异常时的降级读数。<b>不是</b>会话态，但也不是"没连着"的证据。</summary>
    internal const string Unreadable = "状态读不出";

    /// <summary>探测条目之一（<c>ProbeConnectAsync</c> 用）。</summary>
    internal const string ProbeName = "ClashUWP-Probe";

    /// <summary>探测条目之二（启动面 <c>StartupProbes</c> 用）。</summary>
    internal const string DatafaceName = "ClashUWP-Dataface";

    /// <summary>是不是探测条目的名字。<b>只</b>用于"归属/显示"这一维，不参与会话判定。</summary>
    internal static bool IsProbeName(string? name) =>
        name == ProbeName || name == DatafaceName;

    /// <summary>会话态词表：只有平台明写的这两个算"此刻有会话"。官方 sample 那把尺子。</summary>
    internal static bool IsActive(string status) =>
        status is "Connected" or "Connecting";

    /// <summary>
    /// 扫一遍读数，回三态。<paramref name="readings"/> 应当是<b>全清单</b>里本包的那些条目，
    /// 调用方<b>不许</b>在传进来之前按名字过滤掉探测条目（那正是本批要消灭的分歧）。
    /// 空表 = "清单里没有本包条目" ⇒ 三态里的"干净"那一档（与旧写法各处的初值一致）。
    /// </summary>
    internal static SessionScan Scan(IEnumerable<ProfileReading> readings)
    {
        var live = new List<string>();
        var unreadable = new List<string>();
        foreach (ProfileReading r in readings)
        {
            if (!r.IsOurs) continue;
            // ★ 显示形状与 1.0.139 及以前的两处判据句<b>逐字相同</b>（<c>[名字] 状态=X</c>）：
            //   <c>profile-recreate</c> / <c>profile-sub</c> / <c>sub-apply</c> 那些行有 Docs 里的
            //   历史实物与 <c>Contains</c> 读者，判据换来源不许顺手改措辞。
            if (IsActive(r.Status)) live.Add($"[{r.Name}] 状态={r.Status}");
            else if (r.Status == Unreadable) unreadable.Add(r.Name);
        }
        return new SessionScan(live, unreadable);
    }
}

/// <summary>
/// 【1.0.140】<see cref="SessionVocabulary.Scan"/> 的结果：谁在台上、谁读不出。
/// </summary>
internal readonly struct SessionScan
{
    internal SessionScan(IReadOnlyList<string> live, IReadOnlyList<string> unreadable)
    {
        Live = live;
        UnreadableNames = unreadable;
    }

    /// <summary>清单里确实有会话的条目，形状 <c>[名字] 状态=X</c>（与旧判据句逐字同形）。非空 ⇒ 一律不许写存储。</summary>
    internal IReadOnlyList<string> Live { get; }

    /// <summary>读数坏掉的条目名。非空 ⇒ <b>不</b>整轮拒绝，但判据句不许冒充"确认无会话"。</summary>
    internal IReadOnlyList<string> UnreadableNames { get; }

    internal bool HasLiveSession => Live.Count > 0;

    // ★【1.0.140】这里原本还有一个 <c>IsUnreadableNamed(name)</c>。删掉不记债：
    //   "读不出的那条自己不许当写入对象"这件事，产品里早就由**逐条**那一层守着了 ——
    //   <c>EnsureSubscriptionProfileResultAsync</c> / 基础条目 Update 用的都是
    //   <c>StatusOf(existing) != "Disconnected"</c> 就跳过，"状态读不出"天然被挡；
    //   删除侧另有 <c>GracefulTeardown.EnsureTornDownAsync</c>（明写"状态读不出 ⇒ 不能按'没连着'放行"）。
    //   再开一个入口就是第三份判据，而本文件存在的理由恰恰是"只留一份"。

    /// <summary>
    /// 判据句。★ <paramref name="routeNote"/> 是"默认路由归属"那一维的原文（带 WinRT，由调用方算）。
    /// 三种形状：<b>有会话</b> ⇒ 直接点名；<b>无会话但有坏读数</b> ⇒ 明写"看不见这几条"；
    /// <b>干净</b> ⇒ 保持既有措辞不变（`profile-*` 那些行有 <c>Contains</c> 读者，别改基句）。
    /// 【为什么处处抠措辞】Docs/51/52/55/57 里贴的是<b>旧版原话</b>，那几句话同时是
    ///   人读的证据、也是 <c>profile-recreate</c>/<c>profile-sub</c> 那些行的组成部分；
    ///   判据来源换成一份可以，措辞换掉就把历史证据和现读日志对不上了。
    /// </summary>
    internal string Proof(string routeNote)
    {
        if (HasLiveSession)
            return "本包 " + string.Join("、", Live);

        string tail = routeNote.Length > 0 ? "，" + routeNote : "";
        if (UnreadableNames.Count > 0)
            return $"清单内无 Connected/Connecting，但 [{string.Join("、", UnreadableNames)}] 状态读不出" +
                   "（★ 这几条的会话看不见，本句不是" + "\u201c确认无会话\u201d" + "）" + tail;
        return "清单内无 Connected/Connecting" + tail;
    }
}
