using System;
using System.Collections.Generic;

namespace ClashUWP.Vpn
{
    /// <summary>
    /// 【共享层 · 无状态纯函数】<c>settings.txt</c> 的<b>唯一一份</b>解析与取值口径。
    ///
    /// ══ 为什么这个类存在 ══
    ///   同一个 <c>LocalState\settings.txt</c> 有<b>两个读者</b>：
    ///     · 插件侧 <see cref="LocalSettings"/>（20 个数据面把手）；
    ///     · 前台侧 <c>Backend\AppSettings</c>（<c>autoProbe</c>、<c>panelMultiEntry</c>、
    ///       <c>subAutoHours</c>、<c>ipv6</c> 四个 —— ★【1.0.133】订正：原文写"只有 autoProbe
    ///       一个"早就过期了，1.0.115/1.0.119/1.0.126 各加过一个）。
    ///   在 1.0.93 之前，这两处<b>各存了一份逐字相同的实现</b>：行切分循环两边各写一遍，
    ///   布尔真值表两边各写一遍，靠 <c>AppSettings.ParseBool</c> 的注释
    ///   「逐字照搬插件侧 <c>LocalSettings.ReadBool</c>」维系口径。
    ///   ⇒ 那是注释在当契约，不是代码在当契约：谁改了一边、另一边的注释不会跟着报警，
    ///     分叉的形态正是本类注释里那句「前台以为开了、插件以为关了」。
    ///
    /// ══ 统一的是哪一层，<b>不</b>统一哪一层 ══
    ///   ★ 统一：<b>文本 → 值</b>（行格式、布尔/整数字符串表、缺键与越界回落规则）。
    ///   ★ 不统一：<b>怎么把文本读出来</b> —— 两边各自的 I/O 方式必须保留：
    ///     · 插件在 <c>Connect</c> 这个<b>同步</b> WinRT 回调里取值，没有别的选择，
    ///       所以走 <c>GetAwaiter().GetResult()</c> 的同步等异步；
    ///     · 前台的读取在 <c>MainComponent.Render()</c> 的渲染线程上点火，
    ///       在那里阻塞一次 WinRT 存储调用就是把渲染线程挂住，所以必须全异步。
    ///     （推导与出处见 <c>Backend\AppSettings.cs</c> 类注释。）
    ///   ⇒ 本类只收 <see cref="string"/>，不碰 <c>StorageFile</c>，因此两边都能用、
    ///     且它<b>没有</b>任何可变状态 —— 两个进程各自持有什么是各自的缓存，
    ///     跨进程只靠这个文件传递（分层口径见 Docs/48）。
    ///
    /// 【回落纪律】缺键、空串、非数字、越界一律回落调用方给的 fallback ——
    ///   取证通道的缺失绝不该变成一次意外的 VPN 连接或一个静默换掉的实验臂。
    ///   整数区间<b>由调用方给</b>：这条是 Docs/09 C5 那个真缺陷换来的
    ///   （老实现硬编码 0..2，把 <c>encapReturn=3</c> 静默回落成 2，实验臂看着切了其实没切）。
    ///   ★【1.0.133】"由调用方给"现在由<b>签名</b>保证：那个缺省 <c>0..2</c> 的重载删了。
    ///     留着它，就等于把"三档把手"的区间当成全局默认塞进共享层 —— 而 0..2 只是
    ///     <c>selfSplitTunnel</c>/<c>sessionReset</c>/<c>netFollow</c> 这三条的语义，
    ///     对 <c>encapReturn</c>(0..5)、<c>receiveBatch</c>(0..64) 是<b>错的</b>区间，
    ///     它们只是恰好没走那条重载。隐式的默认值是最难查的第二份真值表。
    ///
    /// ══ 【1.0.133 · 出声的边界】══
    ///   缺键 = <b>没人表过态</b> ⇒ 取默认，<b>不出声</b>（全新装包什么都没配是正常状态，
    ///     每次连接为十几个键各记一行就是噪音，会淹掉真正要看的判据行）。
    ///   有键但值认不出 / 非整数 / 越界 = <b>用户写了、被我们无声改掉</b> ⇒ 回落 + <c>Warn</c>。
    ///   这条区分不是风格：Docs/09 C5 与 Docs/71 那两次"以为切了其实没切"，缺的都是后半句
    ///   —— 1.0.132 之前只有 <c>ipv6</c> 一条有 <see cref="LocalSettings.ParseIpv6Arm"/> 的
    ///   <c>Warn</c>，其余 19 个把手认不出值时依然静默换臂。现在 <c>warnChannel</c> 一传就有，
    ///   不传（如界面侧只想拿值）保持旧行为。
    /// </summary>
    internal static class SettingsParse
    {
        /// <summary>
        /// ★【1.0.133.2】这份把手文件的<b>唯一文件名定义</b>。以前 <c>"settings.txt"</c> 这个字面量
        /// 散在三个读者 + 两个写者手里（<c>LocalSettings.Load</c>、<c>AppSettings.LoadAsync</c>、
        /// <c>SubscriptionManager.ReadSettingsAsync</c>、<c>AppSettings.SetIpv6ArmAsync</c>、
        /// <c>SubscriptionManager.AppendSettingAsync</c>）—— 改一处就得到"写进 A 文件、读自 B 文件"。
        /// 口径同本批对默认值与区间做的事：<b>名字只许有一个定义处</b>。
        /// </summary>
        internal const string FileName = "settings.txt";

        /// <summary>
        /// ★【1.0.133.2】空键表的<b>唯一构造处</b>。"文件不存在 / 读失败"这条路要返回一份
        /// 什么都不含的键表，以前三个读者各写一遍 <c>new Dictionary&lt;...&gt;(comparer)</c> ——
        /// comparer 就是这里那份口径的第二份真值表：写漏一次大小写不敏感，
        /// 同一个缺键在两个读者手里会有两种"认不认得出"的表现。
        /// </summary>
        internal static Dictionary<string, string> Empty() => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 行格式：<c>key=value</c>，按 <c>\n</c> 切；每行先 <c>Trim()</c>；
        /// 空行与 <c>#</c> 开头的行跳过；没有 <c>=</c> 或 <c>=</c> 在首位的行跳过；
        /// 键与值各 <c>Trim()</c> 一次。<b>键大小写不敏感</b>（<c>OrdinalIgnoreCase</c>）。
        /// 与 1.0.93 之前两边那两份实现的差别：零 —— 这里是原样搬过来收成一份。
        /// </summary>
        internal static Dictionary<string, string> Parse(string text)
        {
            var map = Empty();
            foreach (var e in Entries(text))
                map[e.Key] = e.Value;
            return map;
        }

        /// <summary>
        /// ★【1.0.156】同一个键在一个文件里可能出现多次（<c>settings.txt</c> 是<b>追加</b>语义），
        ///   <see cref="Parse"/> 只保留最后一次的值。<see cref="LastLineOf"/> 要的是"哪一行"，
        ///   用来比较<b>两个不同键</b>谁写在后面（<c>subAutoMinutes</c> 与旧键 <c>subAutoHours</c>）。
        ///   两件事共用同一个行切分/跳过规则，所以收在 <see cref="Entries"/> 一处 ——
        ///   写两遍循环就又是"注释当契约"（正是本类存在的理由）。
        /// </summary>
        private static IEnumerable<(int Line, string Key, string Value)> Entries(string text)
        {
            int n = 0;
            foreach (string raw in text.Split('\n'))
            {
                n++;
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                    continue;
                int idx = line.IndexOf('=');
                if (idx <= 0)
                    continue;
                yield return (n, line.Substring(0, idx).Trim(), line.Substring(idx + 1).Trim());
            }
        }

        /// <summary>
        /// 键在文件里<b>最后一次</b>出现的行号（1 基）；没有该键 = 0。
        /// 键大小写口径同 <see cref="Parse"/>（<c>OrdinalIgnoreCase</c>）。
        /// ★ 只用于"两个键谁后写"的判定；取值的最后一份仍由 <see cref="Parse"/> 的键表给出。
        /// </summary>
        internal static int LastLineOf(string text, string key)
        {
            int last = 0;
            foreach (var e in Entries(text))
                if (e.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) last = e.Line;
            return last;
        }

        /// <summary>
        /// 布尔口径：<c>1/true/on/yes</c> 为真，<c>0/false/off/no</c> 为假，
        /// 其余（含缺键）回落 <paramref name="fallback"/>。
        /// ★ 值应当已经过 <see cref="Parse"/> 的 <c>Trim()</c>；这里按原文比较，不自己再清洗。
        /// ★【1.0.133】<paramref name="warnChannel"/> 非空时，"有键但认不出"这一格进滚动日志；
        ///   缺键不记（理由见类注释「出声的边界」）。
        /// </summary>
        internal static bool Bool(Dictionary<string, string> map, string key, bool fallback,
                                  string? warnChannel)
        {
            if (!map.TryGetValue(key, out string? v))
                return fallback;
            if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                v.Equals("on", StringComparison.OrdinalIgnoreCase) ||
                v.Equals("yes", StringComparison.OrdinalIgnoreCase))
                return true;
            if (v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase) ||
                v.Equals("off", StringComparison.OrdinalIgnoreCase) ||
                v.Equals("no", StringComparison.OrdinalIgnoreCase))
                return false;
            if (warnChannel != null)
                RollingLog.Warn(warnChannel,
                    $"{key} 不是布尔口径（1/0/true/false/on/off/yes/no），回落 {fallback}：「{v}」");
            return fallback;
        }

        /// <summary>
        /// 整数口径，<b>合法区间由调用方给</b>（理由见类注释里 Docs/09 C5 那条，
        /// ★【1.0.133】以及那条里"重载已删"的订正）。
        /// ★【1.0.133】<paramref name="warnChannel"/> 非空时，非整数与越界<b>分别</b>记一行
        ///   （分开是因为处置不同：非整数多半是手打错了，越界是键的语义和区间定义对不上，
        ///   后者还可能是有人只改了一边的区间）。
        /// </summary>
        internal static int Int(Dictionary<string, string> map, string key, int fallback,
                                int minInclusive, int maxInclusive, string? warnChannel)
        {
            if (!map.TryGetValue(key, out string? v))
                return fallback;
            if (!int.TryParse(v, out int parsed))
            {
                if (warnChannel != null)
                    RollingLog.Warn(warnChannel, $"{key} 不是整数，回落 {fallback}：「{v}」");
                return fallback;
            }
            if (parsed < minInclusive || parsed > maxInclusive)
            {
                if (warnChannel != null)
                    RollingLog.Warn(warnChannel,
                        $"{key} 不在 {minInclusive}..{maxInclusive}，回落 {fallback}：「{v}」");
                return fallback;
            }
            return parsed;
        }

        /// <summary>
        /// 字符串口径：<b>空串也回落</b> fallback（空 <c>HostName</c> 会让 <c>ConnectAsync</c> 抛）。
        /// ★【1.0.133】<paramref name="warnChannel"/> 非空时，"有键但值是空串"记一行 ——
        ///   这一格最容易是手滑（写了 <c>outerTarget=</c> 忘了填值），而它的后果是整条实验臂换掉。
        /// </summary>
        internal static string String(Dictionary<string, string> map, string key, string fallback,
                                      string? warnChannel)
        {
            if (!map.TryGetValue(key, out string? v))
                return fallback;
            if (v.Length == 0)
            {
                if (warnChannel != null)
                    RollingLog.Warn(warnChannel, $"{key} 是空串，回落「{fallback}」");
                return fallback;
            }
            return v;
        }

        /// <summary>
        /// 字符串口径的<b>另一种</b>语义：空串是<b>合法值</b>，直接交出去，不出声。
        ///
        /// ══ 为什么要第二个函数，而不是让调用方传 <c>fallback=""</c> ══
        ///   <see cref="String"/> 那条"空串也回落"的纪律是为 <c>outerTarget</c>/<c>outerPort</c>
        ///   立的：那里空串会让 <c>ConnectAsync</c> 抛，所以"写了键却留空"必须是<b>事故</b>。
        ///   如果新那批清单型把手也复用它，两种完全不同的意思会被混成一行日志：
        ///     · <c>filterApps=</c>（<b>表过态</b>："这一轮我不要额外应用"）——合法，与缺键同义；
        ///     · <c>outerTarget=</c>（手滑）——事故，必须出声。
        ///   传 <c>fallback="</c>"" 并不能修掉这一点：回落值恰好等于原值时<b>行为</b>对了，
        ///   但那一行 <c>Warn</c> 照样每轮都记，于是"每轮都有一行 Warn"变成噪音，
        ///   而噪音会淹掉真正的"你写的被我们改了"（本类开头「出声的边界」那段讲的正是这件事）。
        ///   ⇒ 语义不同的判据就该是不同签名，别靠实参取值去折叠它。
        ///
        /// 【谁该用哪个】有<b>非空约束</b>的（地址、端口）用 <see cref="String"/>；
        ///   <b>清单</b>（可以为零项）用本方法。空串之外的形状判据在各自的领域类里
        ///   （<see cref="VpnFilterSpec"/> / <see cref="RouteInclusion"/>），不在这里。
        /// </summary>
        internal static string StringAllowEmpty(Dictionary<string, string> map, string key, string fallback)
        {
            if (!map.TryGetValue(key, out string? v))
                return fallback;
            return v;
        }
    }
}
