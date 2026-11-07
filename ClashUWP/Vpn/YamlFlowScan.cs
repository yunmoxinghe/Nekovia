using System;
using System.Collections.Generic;

namespace ClashUWP.Vpn
{
    /// <summary>
    /// ★【1.0.134 · 扫描器单一来源】YAML <b>流式（flow style）</b>与小节语法的底层扫描。
    ///
    /// 【为什么要有这个文件】同一个"引号与嵌套括号感知"的扫描，此前在这份代码里写了两遍：
    ///   · <c>KernelConfig</c> 的行内改写器（<c>dns: {…}</c> / <c>tun: {…}</c>）；
    ///   · <c>ConfigNodeView</c> 的行内解析（<c>FlowSplit</c> / <c>SplitKeyValue</c> /
    ///     <c>IndexCommentOutside</c>，1.0.118 起内核不可达时代理页的那条回路径）。
    ///   两份各写各的 ⇒ 改一份、忘另一份，而"忘了"的样子是<b>界面读到的值与内核拿到的值不同</b>
    ///   —— 这正是 1.0.132/1.0.133 那条纪律的同一个缺陷族（判定规则不止一处）。
    ///   现在状态机只有 <see cref="Walk"/> 一份，四个查询都只是三行包装。
    ///
    /// 【两条一起定死的语义】写第二遍的人最容易踩的就是这两格：
    ///   ① <b><c>#</c> 只有在前面是空白时才是注释</b>（YAML 规则）。
    ///      <c>port: 80 # x</c> 的 <c>#</c> 是注释；<c>dns:#x</c> 里的 <c>#</c> 是值的一部分。
    ///      所以 <see cref="IndexCommentOutside"/> 从<b>下标 1</b> 起找且要求左边是空格/Tab。
    ///      判错的代价不对称：把值当注释 ⇒ 少读内容（无害）；把注释当值 ⇒ 在
    ///      <c>KernelConfig</c> 那一侧会把"键行带注释的块写法"误判成行内写法、整块不改
    ///      （1.0.134 之前正是那条静默分支）。
    ///   ② <b>双引号里的 <c>\"</c> 不是引号结束</b>（YAML 的双引号转义）；
    ///      单引号内不认反斜杠，<c>''</c> 才是一个引号字符。
    ///      <c>ConfigNodeView</c> 旧那份没做转义，节点名里带 <c>\"</c> 时引号状态会错位；
    ///      收进来后一并跟着这份走 —— 这是本次统一<b>唯一</b>的行为变化，方向是修。
    ///
    /// 【只放扫描，不放判定】"这一段是不是合法键值对""值为空是不是块父键"那种语义判断
    ///   留在调用方 —— 两边的容错程度本来就不同：<c>ConfigNodeView</c> 读界面，容错
    ///   （读不出就跳过，代价是"界面少一行"）；<c>KernelConfig</c> 写内核要吃的文件，
    ///   判不准就不动（代价是"内核起不来但隧道照装"，见 run 25）。
    /// </summary>
    internal static class YamlFlowScan
    {
        /// <summary><see cref="Walk"/> 的结果：在哪命中、以及扫到末尾时剩下的状态。</summary>
        private readonly struct WalkResult
        {
            internal readonly int Stop;           // -1 = 走完没命中
            internal readonly int EndDepth;       // 扫完时的嵌套深度（起点记 0）
            internal readonly bool EndInQuote;    // 引号没在本段闭合
            internal readonly bool Unbalanced;    // 括号在本层之外闭合（深度 0 处出现 ] 或 }）

            internal WalkResult(int stop, int endDepth, bool endInQuote, bool unbalanced)
            {
                Stop = stop;
                EndDepth = endDepth;
                EndInQuote = endInQuote;
                Unbalanced = unbalanced;
            }
        }

        /// <summary>
        /// 唯一的状态机：对 <c>[begin, end)</c> 内每个<b>引号外</b>的字符回调
        /// <c>(字符, 下标, 该字符之前的嵌套深度)</c>；回调返回 true 就停在那里。
        /// 引号（含两种转义写法）与 <c>{}</c> / <c>[]</c> 的配对只在这里维护一遍。
        /// </summary>
        private static WalkResult Walk(string s, int begin, int end, Func<char, int, int, bool> visit)
        {
            if (end > s.Length)
                end = s.Length;
            int depth = 0;
            int quote = 0;          // 0 无 / '\'' / '"'
            for (int i = begin; i < end; i++)
            {
                char c = s[i];
                if (quote != 0)
                {
                    if (c == '\\' && quote == '"')
                    {
                        i++;            // 双引号里的转义：下一个字符不参与配对
                        continue;
                    }
                    if (c == '\'' && quote == '\'')
                    {
                        // 单引号里 '' 是一个引号字符（YAML 的写法），不是"关闭再打开"。
                        if (i + 1 < end && s[i + 1] == '\'')
                            i++;
                        else
                            quote = 0;
                        continue;
                    }
                    if (c == quote)
                        quote = 0;
                    continue;
                }
                if (c == '\'' || c == '"')
                {
                    quote = c;
                    continue;
                }
                if (c == '{' || c == '[')
                {
                    depth++;
                    continue;
                }
                if (c == '}' || c == ']')
                {
                    if (depth == 0)
                        return new WalkResult(-1, depth, false, true);
                    if (visit(c, i, depth))
                        return new WalkResult(i, depth, false, false);
                    depth--;
                    continue;
                }
                if (visit(c, i, depth))
                    return new WalkResult(i, depth, false, false);
            }
            return new WalkResult(-1, depth, quote != 0, false);
        }

        /// <summary>
        /// 把 <c>[begin, end)</c> 区间按<b>顶层逗号</b>切段，返回每段的 <c>[start, stop)</c>
        /// （原串里的绝对下标，未 Trim —— 写侧要改原文就得拿绝对下标，读侧自己 Trim）。
        /// 顶层 = 引号外且 <c>{}</c> / <c>[]</c> 深度 0。空段（尾随逗号）照实返回，由调用方决定跳过。
        /// ★ 切段<b>永远尽力给</b>，是否"本段扫不进"由 <paramref name="malformed"/> 说话：
        ///   写侧（<c>KernelConfig</c>）据此整行不动，读侧（<c>ConfigNodeView</c>）据此
        ///   顶多少读一行 —— 同一次连接里两种容错程度是刻意的，别再各自实现扫描。
        /// </summary>
        internal static List<(int Start, int Stop)> FlowRanges(string s, int begin, int end,
                                                                out bool malformed)
        {
            var ranges = new List<(int, int)>();
            int start = begin;
            WalkResult r = Walk(s, begin, end, (c, i, depth) =>
            {
                if (c == ',' && depth == 0)
                {
                    ranges.Add((start, i));
                    start = i + 1;
                }
                return false;
            });
            int stop = end > s.Length ? s.Length : end;
            ranges.Add((start, stop));
            malformed = r.EndInQuote || r.Unbalanced || r.EndDepth != 0;
            return ranges;
        }

        /// <summary>
        /// <c>[begin, end)</c> 里第一个<b>顶层冒号</b>（引号外、深度 0）；没有返回 -1。
        /// ★ 只回答"冒号在哪"，不回答"这是不是键值对" —— 后者还要求"冒号后有空白"，
        ///   那是写侧的判据（<c>{enable:true}</c> 在流式里是<b>一个标量</b>），留在调用方。
        /// </summary>
        internal static int IndexTopLevelColon(string s, int begin, int end) =>
            Walk(s, begin, end, (c, i, depth) => c == ':' && depth == 0).Stop;

        /// <summary>
        /// 找<b>引号外、括号外、且左边是空白</b>的 <c>#</c>（行内尾注）；没有返回 -1。
        /// 从下标 1 起判：<c>#</c> 在串首不是注释语境（见类头 ①）。
        /// ★ 括号在本地层之外闭合时按"没有注释"处理：那是畸形行，读侧宁可多带一段原文。
        /// </summary>
        internal static int IndexCommentOutside(string s)
        {
            WalkResult r = Walk(s, 1, s.Length,
                                (c, i, depth) => c == '#' && depth == 0 &&
                                                 (s[i - 1] == ' ' || s[i - 1] == '\t'));
            return r.Unbalanced ? -1 : r.Stop;
        }

        /// <summary>
        /// 从 <paramref name="from"/>（指向 <c>{</c>）起找与它配对的 <c>}</c>：深度回到 1 时遇到
        /// 的那个 <c>}</c>。返回码：<c>&gt;=0</c> 找到；<c>-1</c> 本段没有（跨行流式写法）；
        /// <c>-2</c> 括号不配对（深度提前回到 0 或在 0 上闭合）；<c>-3</c> 引号没在本行闭合。
        /// 写侧四种都要出声，理由不同 ⇒ 用户在快照里能知道是哪一种。
        /// </summary>
        internal static int IndexMatchingBrace(string s, int from)
        {
            WalkResult r = Walk(s, from, s.Length, (c, i, depth) => depth == 1 && c == '}');
            if (r.Stop >= 0)
                return r.Stop;
            if (r.Unbalanced || r.EndDepth == 0)
                return -2;
            return r.EndInQuote ? -3 : -1;
        }

        /// <summary>
        /// 去成对的外层引号（单双都行）；内部引号原样保留，不猜转义。
        /// ★ 读侧才用它（写侧不需要 —— 写出来的值由调用方决定形态）。
        /// </summary>
        internal static string Unquote(string s)
        {
            if (s.Length >= 2 &&
                ((s[0] == '"' && s[^1] == '"') || (s[0] == '\'' && s[^1] == '\'')))
                return s.Substring(1, s.Length - 2);
            return s;
        }
    }
}
