using System;

namespace ClashUWP.Backend
{
    /// <summary>
    /// ★【1.0.119 · 订阅定时自动更新】"这一次到底该不该去拉订阅"的判据 —— 纯函数。
    ///
    /// 【为什么默认必须是「关」】这一条动的是<b>生效配置</b>：拉下来走的是
    ///   <c>FetchAsync(activate:true)</c>，它会写 <c>config.yaml</c> 并热重载内核。
    ///   改的是用户正在用的那份出口配置，所以默认关闭、开启后仍要过下面几道判据。
    ///
    /// ★★【1.0.122 · 口径换了：连着 VPN 也照样更新，对齐 Clash Verge】
    ///   原先这里有一条「会话进行中一律 Skip」，Docs/62 §八 那条装机判据从未跑过
    ///   （要隧道），而这条口径本身也站不住脚：现读 clash-verge-rev 的实现，
    ///   自动更新与手动更新是<b>同一个函数</b> ——
    ///     · <c>src-tauri/src/core/timer.rs</c> 的 <c>async_task(uid)</c> 到点只调
    ///       <c>feat::update_profile(uid, None, false)</c>；
    ///     · <c>src-tauri/src/feat/profile.rs:203</c> 的 <c>update_profile</c> 判据只有四条：
    ///       是远程订阅、有 URL、<c>option.allow_auto_update</c>、到点（间隔由 timer 的
    ///       DelayQueue 管）—— <b>整段没有任何"内核/隧道在不在跑"的判断</b>；
    ///     · 更新完如果是当前那份（<c>is_current</c>），就走
    ///       <c>CoreManager::global().update_config_with_force(…)</c>（<c>:219</c>），
    ///       即 <c>PUT /configs?force=true</c> <b>原地热重载</b>，不重启内核、不断流；
    ///       自动触发时如果这次刷新被判 Skipped/Busy，它只记一行
    ///       「本次配置刷新已跳过」（<c>:224-226</c>），<b>不算失败</b>。
    ///   我们这一侧的形状本来就等价：拉取走 <c>FetchAsync(activate:true)</c>
    ///   = 写正文 + <c>ReloadActiveConfigAsync()</c>（内核不在跑就只保证文件就位、下次连接生效，
    ///   见该方法 <c>:516</c> 那支），写系统 VPN profile 那一步照旧过 1.0.101 的全局写入闸
    ///   （Docs/52：会话挂着就跳过并记欠账，断开后由边沿对账补）。
    ///   ⇒ 所以"动手会把用户的连接当场换掉"这个前提不成立：真正会换掉隧道的是
    ///     <b>切到另一份订阅</b>（Docs/55 那条三段式），那一条由 <c>switchInProgress</c>
    ///     和 <c>ActivateAsync</c> 自己的三段式管着，不在本判据里；本判据管的是
    ///     <b>同一份订阅的正文更新</b>，它与手动点「更新当前订阅」完全同路。
    ///   ★ 留着的判据（缺一个就变成无声骚扰或凭空造行为）：档位=关 → Skip、
    ///     没有生效订阅 → Skip、切订阅进行中 → Skip（两条流程叠在一起写 config.yaml 就是交叉写）、
    ///     读不到上次拉取时间 → Skip 不猜、没到点/退避中 → Skip。
    ///     每个 Skip 都带人话理由进日志与界面那行小字，不许静默。
    ///
    /// 【为什么间隔是"档位"而不是自由数字】界面是一排按钮，写进
    ///   <c>settings.txt</c> 的必须是白名单里的那个值；认不出来的一律当「关」
    ///   （默认必须是"什么都不改"那一档，绝不能是"最激进"那一档，见 <see cref="NormalizeHours"/>）。
    ///
    /// 【失败退避为什么必须有】订阅 URL 会过期、机场会挂。没有退避时，
    ///   一个 6 小时档的自动任务在机场 403 之后会变成<b>每 5 分钟一次的稳定骚扰</b>，
    ///   而用户完全看不出它在敲。所以连续失败按档加宽，成功一次立刻清零。
    /// </summary>
    internal static class SubscriptionAutoPolicy
    {
        /// <summary>
        /// ★【1.0.133】"关闭"这个档位的<b>唯一数值定义</b>。以前它是散着的 <c>0</c>：
        /// 白名单数组的第一格、<see cref="NormalizeHours"/> 的两处 return、<see cref="Label"/>
        /// 的判据、<c>AppSettings.SubAutoHours</c> 的字段初值与无文件回落各写一遍。
        /// 这正是 1.0.132 在 <c>ipv6</c> 上刚治过的那一类（Docs/71）—— 默认值写在调用点上，
        /// 改一处不会让另一处报警。
        /// ★【1.0.156】单位改为<b>分钟</b>（白名单加了 15 分钟档）；<c>0</c> 仍然是关闭，
        ///   所以这条"唯一数值定义"没动。
        /// </summary>
        internal const int Off = 0;

        /// <summary>
        /// 可选间隔（分钟）。<see cref="Off"/> = 关闭，永远排第一。
        /// ★【1.0.156】新加 15 分钟档：<c>TimeTrigger</c> 的官方下限正好是 15 分钟，
        ///   所以这一档必须精确落在 15，不能被任何 <c>max(15, …)</c>/取整改掉。
        /// </summary>
        internal static readonly int[] IntervalMinutes = { Off, 15, 6 * 60, 12 * 60, 24 * 60, 72 * 60 };

        /// <summary>
        /// ★【1.0.156】<b>旧键</b> <c>subAutoHours</c> 的白名单（小时）。只为兼容读入已装机的
        ///   <c>settings.txt</c>：旧值读出来必须还是同一个档位，不许变成 15 分钟或别的档。
        ///   新写入一律用 <c>subAutoMinutes</c>，这个数组不再参与新值校验。
        /// </summary>
        internal static readonly int[] LegacyIntervalHours = { Off, 6, 12, 24, 72 };

        /// <summary>检查节拍：判据每这么久问一次"到点了吗"（真正动手仍由到点决定）。</summary>
        internal static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(5);

        /// <summary>
        /// 连续失败后的退避基数与上限（分钟）。
        /// ★【1.0.156】基数取 <c>min(360, 档位间隔)</c>：6/12/24/72 小时档算出来仍是 360 分钟
        ///   （与旧行为逐字相同），15 分钟档则是 15→30→60… 而不是"一次失败就退到 6 小时后"。
        /// </summary>
        internal static readonly int FailBackoffBaseMinutes = 6 * 60;
        internal static readonly int FailBackoffMaxMinutes = 48 * 60;

        /// <summary>
        /// 把<b>旧键</b> <c>subAutoHours</c> 的任意字符串归一成白名单里的小时数；认不出来 = <see cref="Off"/>（关）。
        /// ★【1.0.133】<c>warnChannel</c> 非空时，"写了但被改掉"记一行 —— 出声边界同
        ///   <see cref="ClashUWP.Vpn.SettingsParse"/>：缺键/空值静默取默认，认不出才出声。
        /// ★【1.0.156】只用于兼容读入旧值；新写入走 <see cref="NormalizeMinutes"/>。
        /// </summary>
        internal static int NormalizeHours(string? raw, string? warnChannel)
        {
            // ★【1.0.133】出声边界与 SettingsParse 同一条纪律：空/缺键 = 没人表过态，静默取"关"；
            //   写了但认不出或不在档位上 = 用户的那一次输入被我们改掉 ⇒ 记一行（Docs/72 §二.4）。
            bool written = !string.IsNullOrWhiteSpace(raw);
            if (!int.TryParse((raw ?? "").Trim(), out int h))
            {
                if (warnChannel != null && written)
                    ClashUWP.Vpn.RollingLog.Warn(warnChannel, $"subAutoHours 不是整数，回落「关」：「{raw}」");
                return Off;
            }
            foreach (int v in LegacyIntervalHours)
                if (v == h) return h;
            // 越界/不在档位上（比如手滑写了 1 或 1000）→ 关。
            // ★ 不"就近取一档"：用户写下一个没打算要的数，最坏结果是不跑，
            //   而不是被自动任务替他选了 6 小时。
            if (warnChannel != null && written)
                ClashUWP.Vpn.RollingLog.Warn(warnChannel,
                    $"subAutoHours 不在白名单（{string.Join("/", LegacyIntervalHours)}）上，回落「关」：「{raw}」");
            return Off;
        }

        /// <summary>
        /// ★【1.0.156】新键 <c>subAutoMinutes</c> 的归一：白名单见 <see cref="IntervalMinutes"/>。
        /// 回落口径与 <see cref="NormalizeHours"/> 逐条相同（认不出一律「关」并出声，不就近取档）。
        /// </summary>
        internal static int NormalizeMinutes(string? raw, string? warnChannel)
        {
            bool written = !string.IsNullOrWhiteSpace(raw);
            if (!int.TryParse((raw ?? "").Trim(), out int m))
            {
                if (warnChannel != null && written)
                    ClashUWP.Vpn.RollingLog.Warn(warnChannel, $"subAutoMinutes 不是整数，回落「关」：「{raw}」");
                return Off;
            }
            foreach (int v in IntervalMinutes)
                if (v == m) return m;
            if (warnChannel != null && written)
                ClashUWP.Vpn.RollingLog.Warn(warnChannel,
                    $"subAutoMinutes 不在白名单（{string.Join("/", IntervalMinutes)}）上，回落「关」：「{raw}」");
            return Off;
        }

        /// <summary>旧键值（小时）折算成分钟：<c>6</c> → 360。认不出的旧值仍按「关」。</summary>
        internal static int LegacyHoursToMinutes(string? raw, string? warnChannel) =>
            NormalizeHours(raw, warnChannel) * 60;

        /// <summary>
        /// ★【1.0.156】"文件里两个键该听谁的"—— 按<b>最后写入</b>判定（<c>settings.txt</c> 是追加语义）。
        ///
        /// 规则与依据：
        ///   · 只有新键       → 用新键（分钟）。
        ///   · 只有旧键       → 折算旧键（已装机的 <c>subAutoHours=6</c> 读出来还是 6 小时）。
        ///   · 两个都有       → <b>行号大者胜</b>。
        /// 【为什么不是"新键永远优先"】这个文件是本项目手工调试的入口，
        ///   文档里仍写着"追加一行 <c>subAutoHours=0</c> 关掉自动更新"。若新键永远优先，
        ///   那一行会<i>静默失效</i> —— 正是本仓最反对的形状。按行号判，手工追加仍然有效。
        /// </summary>
        internal static int ResolveStored(int minutesLine, string? minutesRaw,
                                          int hoursLine, string? hoursRaw,
                                          string? warnChannel)
        {
            if (minutesLine > 0 && (hoursLine == 0 || minutesLine > hoursLine))
                return NormalizeMinutes(minutesRaw, warnChannel);
            if (hoursLine > 0)
            {
                int minutes = LegacyHoursToMinutes(hoursRaw, warnChannel);
                if (warnChannel != null)
                    ClashUWP.Vpn.RollingLog.Info(warnChannel,
                        $"旧键折算：subAutoHours={hoursRaw} → subAutoMinutes={minutes}" +
                        "（之后以 subAutoMinutes 为准；要手工改档位请写这个键）");
                return minutes;
            }
            // 两个键都没有：没人表过态 = 关（静默，同 SettingsParse 的出声边界）。
            return Off;
        }

        /// <summary>界面上档位按钮的短标签（<c>15m</c> / <c>6h</c>）；关闭另写。</summary>
        internal static string ShortLabel(int minutes) =>
            minutes == Off ? "关闭" : minutes < 60 ? $"{minutes}m" : $"{minutes / 60}h";

        internal static string Label(int minutes) =>
            minutes == Off ? "关闭"
            : minutes < 60 ? $"每 {minutes} 分钟"
            : $"每 {minutes / 60} 小时";

        /// <summary>
        /// 下一次到点的时间（含失败退避）。★ 前置条件是 <see cref="IsOn"/> 为真 ——
        ///   关闭档没有"下一次"，那种形状由 <see cref="NextDueAt"/> 表达。
        ///   <c>failStreak</c> 把下次推后 <c>min(base, 档位)×2^(n-1)</c>，48 小时封顶。
        ///   ★【1.0.156】<c>base = min(360, intervalMinutes)</c>：小时档仍从 360 起（旧行为不变），
        ///     15 分钟档从 15 起。
        /// </summary>
        internal static DateTime DueAt(DateTime fetchedAt, int intervalMinutes, int failStreak)
        {
            DateTime due = fetchedAt.AddMinutes(intervalMinutes);
            if (failStreak <= 0) return due;
            long shift = Math.Min(FailBackoffBaseMinutes, Math.Max(intervalMinutes, 1));
            for (int i = 1; i < failStreak && shift < FailBackoffMaxMinutes; i++) shift *= 2;
            if (shift > FailBackoffMaxMinutes) shift = FailBackoffMaxMinutes;
            return due.AddMinutes(shift);
        }

        /// <summary>同 <see cref="DueAt"/>，但把"关闭 = 永不到点"画成 null —— 界面那行小字要的就是这个形状。</summary>
        internal static DateTime? NextDueAt(DateTime fetchedAt, int intervalMinutes, int failStreak) =>
            IsOn(intervalMinutes) ? DueAt(fetchedAt, intervalMinutes, failStreak) : (DateTime?)null;

        internal static bool IsOn(int intervalMinutes) => intervalMinutes > Off;

        /// <summary>一次判据的结论：<see cref="Run"/> 带理由，<see cref="Skip"/> 带原因。</summary>
        internal readonly record struct Decision(bool ShouldRun, string Why)
        {
            internal static Decision Skip(string why) => new(false, why);
        }

        /// <summary>
        /// 该不该在这一拍动手。
        ///
        /// 【参数口径】<c>hasActiveSubscription</c> 为假 = 根本没有生效订阅（没拉过），
        /// 这时"自动更新"没有对象，必须 Skip —— 让它去拉"最近一份"是凭空造行为。
        /// ★ <c>failStreak</c> <b>必须</b>参与到点计算：夹具第一轮就是在这里抓到
        ///   "到点判据只看 fetchedAt+interval"，于是退避只写在界面上、
        ///   动手的那一支照旧每 5 分钟敲一次已经 403 的 URL。
        /// ★★【1.0.122】形参里<b>删掉了</b> <c>sessionActive</c>：连着 VPN 也照样更新，
        ///   与 Verge 同口径（理由与代码证据见类注释那一整段）。判据只剩"对象在不在、
        ///   有没有另一支正在写 config.yaml、到没到点"这三件事。
        /// </summary>
        internal static Decision Decide(int intervalMinutes, DateTime now,
                                        DateTime? fetchedAt,
                                        bool switchInProgress, bool hasActiveSubscription,
                                        int failStreak = 0)
        {
            if (!IsOn(intervalMinutes))
                return Decision.Skip("自动更新=关闭");
            if (!hasActiveSubscription)
                return Decision.Skip("没有生效订阅，自动更新没有对象");
            if (switchInProgress)
                return Decision.Skip("切订阅正在进行中");
            if (fetchedAt == null)
                return Decision.Skip("读不到上次拉取时间（订阅文件不在？），不猜");

            // 到这里档位必为"开"（第一行已拦），所以到点时间不需要再判一次形状。
            DateTime due = DueAt(fetchedAt.Value, intervalMinutes, failStreak);
            if (now < due)
                return Decision.Skip(failStreak > 0
                    ? $"退避中，下次 {due:MM-dd HH:mm}（已连续失败 {failStreak} 次）"
                    : $"还没到点（下次 {due:MM-dd HH:mm}）");
            return new Decision(true,
                $"已过 {Label(intervalMinutes)} 的间隔（上次 {fetchedAt.Value:MM-dd HH:mm}）");
        }

        /// <summary>
        /// 把"关闭/没到点/退避中/已动手"这几种状态画成一行小字。
        /// ★ <c>nextDue</c> 为 null 时必须写「关闭」，不许写空白 ——
        ///   空白会被读成"坏了"，而这正是本项目反复治的那类无声失效。
        /// </summary>
        internal static string StatusLine(int intervalMinutes, DateTime? nextDue, int failStreak)
        {
            if (!IsOn(intervalMinutes)) return "自动更新 关闭";
            string s = $"自动更新 {Label(intervalMinutes)}　下次 " +
                       (nextDue == null ? "—" : $"{nextDue.Value:MM-dd HH:mm}");
            return failStreak > 0 ? $"{s}（连续失败 {failStreak} 次，已退避）" : s;
        }
    }
}
