// 编译桩：只为让 DnsConfig.Load / LocalSettings.Load 通过编译。
// 测试从不调用这两个方法，所以桩本身不做任何 IO。
// ★【1.0.133】测试会直接调 LocalSettings.ResetToDefaults() 与 SettingsParse 的三个取值函数 ——
//   它们都不碰存储；只有日志桩改成了记账（见文件末）。
using System;
using System.Threading.Tasks;

namespace Windows.Storage
{
    public sealed class StorageFile { }

    public sealed class StorageFolder
    {
        public FakeAsyncOperation<StorageFile> GetFileAsync(string name) => new();
    }

    public sealed class ApplicationData
    {
        public static ApplicationData Current { get; } = new ApplicationData();
        public StorageFolder LocalFolder { get; } = new StorageFolder();
    }

    public static class FileIO
    {
        public static FakeAsyncOperation<string> ReadTextAsync(StorageFile file) => new();
    }

    public sealed class FakeAsyncOperation<T>
    {
        public Task<T> AsTask() =>
            Task.FromException<T>(new NotSupportedException("DnsConfigTest stub"));
    }
}

namespace ClashUWP.Vpn
{
    // LocalSettings / SettingsParse 的日志调用。
    // ★【1.0.133】从"吞掉"改成"记账"：本批要把「缺键不出声、认不出才出声」这条纪律
    //   写成断言，而吞掉的桩会让它变成不可测（口径同"手喂输入的夹具看不见断在喂串之前"
    //   那条教训 —— 看不见不等于成立）。仍然不做任何 IO。
    internal static class RollingLog
    {
        /// <summary>本进程记下的日志行，格式 <c>级别 通道 消息</c>；测试自己 Clear。</summary>
        internal static readonly System.Collections.Generic.List<string> Lines = new();

        internal static void Clear() => Lines.Clear();

        /// <summary>通道为 <paramref name="channel"/> 且包含 <paramref name="needle"/> 的行数。</summary>
        internal static int Count(string channel, string needle)
        {
            int n = 0;
            foreach (string line in Lines)
                if (line.Contains(" " + channel + " ") && line.Contains(needle)) n++;
            return n;
        }

        internal static void Info(string channel, string message) => Lines.Add($"I {channel} {message}");
        internal static void Warn(string channel, string message) => Lines.Add($"W {channel} {message}");
        internal static string Diag() => "";
    }
}
