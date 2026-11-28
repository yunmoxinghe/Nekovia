// 编译桩：只为让产品的 KernelConfig / AppSplit / DnsConfig / MihomoController /
// KernelView / SubscriptionView 在纯 net10.0 控制台下<b>编译得过</b>。
// ★ 测试从不调用任何 IO 路径（Transform 的 WriteEffectiveFile、Load/LoadAsync 的
//   存储调用），这些桩一律抛 NotSupportedException —— 一旦有测试真的走到 IO，
//   它会立刻炸出来，而不是悄悄读到假数据。
using System;
using System.Threading.Tasks;

namespace Windows.Storage
{
    public enum CreationCollisionOption { ReplaceExisting = 0, OpenExisting = 2 }

    public sealed class BasicProperties
    {
        public ulong Size => 0;
        // ★【1.0.156】ConfigNodeView 的缓存 key 要 config/selection 的 (mtime, size)：
        //   桩给一个恒定的 2000-01-01 之外的固定值没有意义，夹具从不真正调用 Stub 的
        //   StampAsync（见下），这里只要类型对得上、编译得过。
        public DateTimeOffset DateModified => new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }

    public sealed class StorageFile
    {
        public string Path => "";
        public Task<BasicProperties> GetBasicPropertiesAsync() =>
            Task.FromResult(new BasicProperties());
    }

    public sealed class StorageFolder
    {
        // ★【1.0.91】给 <c>LocalStatePaths.DefaultKernelConfigPath()</c> 用（它读 LocalFolder.Path 拼路径）。
        //   返回空串而不是抛：那条调用在产品的诊断里被 try/catch 包住且只做字符串拼接，
        //   夹具要的是"编译得过、判据不走 IO"，不是把它钉死。
        public string Path => "";
        public FakeOp<StorageFile> GetFileAsync(string name) => new();
        public FakeOp<StorageFile> CreateFileAsync(string name, CreationCollisionOption o) => new();
    }

    public sealed class ApplicationData
    {
        public static ApplicationData Current { get; } = new ApplicationData();
        public StorageFolder LocalFolder { get; } = new StorageFolder();
    }

    public static class FileIO
    {
        public static FakeOp<string> ReadTextAsync(StorageFile file) => new();
        public static FakeOp<string> WriteTextAsync(StorageFile file, string text) => new();
    }

    /// <summary>顶替 WinRT 的 <c>IAsyncOperation&lt;T&gt;</c>：只给 AsTask()，调了就抛。</summary>
    public sealed class FakeOp<T>
    {
        public Task<T> AsTask() =>
            Task.FromException<T>(new NotSupportedException("YamlShapeTest 编译桩：本测试不该走 IO"));
    }
}

namespace ClashUWP.Vpn
{
    // ★【1.0.133】记账式日志桩：本夹具要断言"缺键不出声、认不出才出声"（SettingsParse 与
    //   SubscriptionAutoPolicy.NormalizeHours 的出声边界），吞掉的桩等于把纪律写成不可测。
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
        internal static void Error(string channel, string message) => Lines.Add($"E {channel} {message}");
        internal static void Error(string channel, Exception ex) => Lines.Add($"E {channel} {ex.GetType().Name}");
        internal static string Diag() => "";
    }
}

namespace Windows.Foundation.Metadata
{
    /// <summary>
    /// ★【1.0.138】平台能力闸（<c>PlatformCapability</c>）要编译得过 —— 产品的真实探针就是这两行。
    /// 桩<b>恒 false</b>：夹具断言的是"拿到 false 之后我们做什么"（由注入的假探针驱动），
    /// 不是"这台机器上到底有没有那六员"。让桩回答 true 反而会把矩阵测成假的。
    /// </summary>
    public static class ApiInformation
    {
        public static bool IsMethodPresent(string typeName, string methodName, uint parameterCount) => false;
        public static bool IsApiContractPresent(string contractName, int majorVersion) => false;
    }
}

namespace ClashUWP.Backend
{
    internal static class LocalState
    {
        internal static Task<Windows.Storage.StorageFile?> TryGetFileAsync(string name) =>
            Task.FromResult<Windows.Storage.StorageFile?>(null);

        internal static Task<string> ReadTextAsync(Windows.Storage.StorageFile file) =>
            Task.FromException<string>(new NotSupportedException("YamlShapeTest 编译桩：本测试不该走 IO"));

        // ★【1.0.156】ConfigNodeView / SelectionStore 的缓存 key 要这个类型（产品那份在
        //   LocalState.cs，带 WinRT，link 不进来）。桩照样抛：夹具测的是 Parse 与缓存
        //   判据，不测真正的文件戳读取。
        internal static Task<(long Ticks, ulong Size)> StampAsync(Windows.Storage.StorageFile file) =>
            Task.FromException<(long, ulong)>(new NotSupportedException("YamlShapeTest 编译桩：本测试不该走 IO"));

        internal static Task<string> ReadIfExistsByPathAsync(string path) =>
            Task.FromResult("");
    }

    /// <summary>
    /// ★【1.0.141】<c>LocalSettings.cs</c> 引用了 <c>SubscriptionManager</c> 的三个键名常量
    /// （通知标题回填与自动更新档位）。产品那份带 WinRT（<c>VpnProfileSetup</c>），link 不进来，
    /// 所以夹具只镜像这三个<b>字符串常量</b>。这不是第二个真相源：
    /// 值必须与 <c>ClashUWP\Backend\SubscriptionManager.cs</c> 里的 <c>const</c> 逐字一致；
    /// 一旦那边改名，这里编译不出错但测试语义会漂 —— 所以那边注释也指回这里。
    /// </summary>
    internal static class SubscriptionManager
    {
        internal const string ActiveKey = "subActive";
        internal const string NameKey = "subName";
        internal const string AutoMinutesKey = "subAutoMinutes";
        internal const string LegacyAutoHoursKey = "subAutoHours";
    }
}
