using System;
using System.Globalization;

namespace ClashUWP.Vpn
{
    /// <summary>
    /// 【共享层 · 纯函数】<c>settings.txt</c> 里 <c>tunnelInterfaceId</c> 那一格的判据：
    /// 文本 → <c>VpnInterfaceId</c> 构造所需的 <b>8 字节</b>接口标识。
    ///
    /// 【这一格是什么】<c>VpnChannel.Start*</c> 的第三参 <c>VpnInterfaceId</c> 承载的是
    ///   <b>IPv6 地址的接口标识部分</b>（EUI-64 的后 64 位）。官方工厂的签名是
    ///   <c>VpnInterfaceId CreateVpnInterfaceId([In][Range(0, 8)] byte[] address)</c>
    ///   （本机 26100 元数据逐字，转储在 <c>.local/vpnapi/IVpnInterfaceIdFactory_26100.cs</c>）
    ///   ⇒ 平台允许 <b>0..8</b> 字节。本类只认<b>恰好 8</b>：EUI-64 尾段就是 8 字节，
    ///   短于它的输入平台怎么补、怎么解释官方<b>无明文</b>，收 4 字节只是把"地址对不上"
    ///   换成一个更安静的错。
    ///   传 <c>null</c> 是合规的老行为（Docs/09 §B4），这里只在用户显式给了值时才有活干。
    ///
    /// 【为什么单独成一份纯函数】与 <see cref="RouteInclusion"/> 同一条纪律：
    ///   "文本该不该接受"可以在离线夹具里钉死，而 <c>VpnInterfaceId</c> 本身是平台对象、
    ///   离线拿不到。这一格的错误方向是<b>静默</b>的（长度不对 ⇒ 平台拒绝 Start 或
    ///   接口标识与预期不符 ⇒ 取证时地址对不上），所以判据必须能单独跑。
    ///
    /// 【接受两种写法】
    ///   · <c>xxxx:xxxx:xxxx:xxxx</c> —— 4 组 16 位十六进制（与 IPv6 尾段的写法一致，推荐）
    ///   · 16 个十六进制字符（<c>xxxxxxxxxxxxxxxx</c>，不分大小写）
    ///   冒号只在<b>位置 4/9/14</b> 出现时才算分隔符；其它形状一律拒绝，不猜。
    /// </summary>
    internal static class InterfaceIdSpec
    {
        /// <summary>合法长度：EUI-64 的后 64 位。</summary>
        internal const int ByteCount = 8;

        /// <summary>
        /// 文本 → 8 字节。非法（空、长度不对、非十六进制、冒号位置不对）返回 false，
        /// 调用方据此回落 <c>null</c> 并<b>出声</b>（不在这里记日志：本类是纯函数）。
        /// </summary>
        internal static bool TryParse(string? text, out byte[] id)
        {
            id = Array.Empty<byte>();
            string t = (text ?? "").Trim();
            if (t.Length == 0)
                return false;

            // 先去掉 4 组写法里的冒号；位置不对就当场拒绝，别把 "1:2" 这类也当成合法。
            if (t.IndexOf(':') >= 0)
            {
                if (t.Length != 19 || t[4] != ':' || t[9] != ':' || t[14] != ':')
                    return false;
                t = t.Replace(":", "");
            }

            if (t.Length != ByteCount * 2)
                return false;

            var bytes = new byte[ByteCount];
            for (int i = 0; i < ByteCount; i++)
            {
                if (!byte.TryParse(t.AsSpan(i * 2, 2), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out bytes[i]))
                    return false;
            }

            id = bytes;
            return true;
        }

        /// <summary>回显用：<c>xxxx:xxxx:xxxx:xxxx</c>（判据行与日志共用，小写）。</summary>
        internal static string Format(byte[] id)
        {
            if (id is null || id.Length != ByteCount)
                return "(空)";
            var sb = new System.Text.StringBuilder(19);
            for (int i = 0; i < ByteCount; i++)
            {
                if (i > 0 && i % 2 == 0)
                    sb.Append(':');
                sb.Append(id[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }
}
