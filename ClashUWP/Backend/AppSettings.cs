using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using ClashUWP.Vpn;

namespace ClashUWP.Backend
{
    /// <summary>
    /// 【后端 · 前台侧设置读】把 <c>LocalState/settings.txt</c> 读到前台进程里来，
    /// 只给前台用得上的那几个开关。
    ///
    /// 【为什么不直接用组件里的 <see cref="LocalSettings"/>】那套是<b>插件</b>的口径：
    ///   <c>LocalSettings.Load()</c>（<c>Vpn\LocalSettings.cs</c>）为了在
    ///   WinRT 同步回调里能用，走的是「<c>AsTask().GetAwaiter().GetResult()</c>」的
    ///   <b>同步等异步</b>。它在 vpnClient 后台进程里没有别的选择，而前台有 ——
    ///   <c>Diagnostics.StartOnce()</c> 是在 <c>MainComponent.Render()</c> 的渲染线程上
    ///   点火的，在那里阻塞一次 WinRT 存储调用就是把渲染线程挂住。
    ///   ⇒ 前台只加这一份<b>全异步</b>读，绝不把插件那份搬过来。
    ///   ★【1.0.93 订正】以前这里写的代价是「同一个文件两个解析器」，靠布尔表
    ///     两边逐字照搬维系 —— 现在<b>解析只剩一份</b>（<see cref="SettingsParse"/>：
    ///     行格式 + 布尔/整数/字符串口径 + 回落规则），两边各自保留的只是
    ///     <b>读文件的 I/O 方式</b>（前台异步、插件同步）。分层口径见 Docs/48。
    ///
    /// 【为什么只放一个键】前台现在唯一必须问用户的决定是「第一次开应用要不要自动拨
    ///   探测 profile」（Docs/12 §5 第 1 项 G12）。以后 G8/G3 把 15 个把手做进界面时，
    ///   writer 和更多 reader 都收在这个类里，不再到处开新口子。
    /// </summary>
    internal static class AppSettings
    {
        // ════════════════════════════════════════════════════════════════════
        // ★【1.0.133 · 前台这四个键的契约】键名与缺省各只有一处定义，且缺省被用在
        //   <b>三个</b>地方：字段初值、LoadAsync 开头那份局部初值、以及"没有文件"时那次 Apply。
        //
        // 【为什么现在才收】1.0.132 那次是分叉被实测出来才动的（Docs/71）；这轮把同一条纪律
        //   铺到其余把手上。其中自动更新档位是真有一对读写两边各写一遍字面量
        //   （旧名 <c>subAutoHours</c>；★【1.0.156】改为 <c>subAutoMinutes</c>）：
        //   写侧用 <c>SubscriptionManager.AutoMinutesKey</c>，读侧以前直接写字面量 ——
        //   改常量的那一次，界面照样写、前台照样读不到，症状与 ipv6 那次同形。
        //   现在读侧引用同一个常量。
        //
        // 【为什么 autoProbe / panelMultiEntry 也起名】这两个目前只有一个读者（手改文件），
        //   但它们的<b>缺省</b>在本类里写了三遍（字段、局部、无文件分支）。默认值是三处抄一个数，
        //   键名是一处字面量 —— 前者会分叉，后者不会，所以真正要收的是默认值；
        //   键名顺手起名的代价接近零，而它让 Docs 可以引用得动（引用一个字面量没法引用）。
        // ════════════════════════════════════════════════════════════════════

        /// <summary><c>autoProbe</c> 的键名。</summary>
        internal const string AutoProbeKey = "autoProbe";
        /// <summary>启动探测的缺省：<b>关</b> —— 理由就是 <see cref="AutoProbe"/> 那整段注释。</summary>
        internal const bool DefaultAutoProbe = false;
        /// <summary><c>panelMultiEntry</c> 的键名。</summary>
        internal const string PanelMultiEntryKey = "panelMultiEntry";
        /// <summary>快速设置面板多条目的缺省：<b>关</b>（平台限制见 <see cref="PanelMultiEntry"/>）。</summary>
        internal const bool DefaultPanelMultiEntry = false;
        /// <summary>
        /// <c>subAutoMinutes</c> 的键名 —— ★【1.0.133】别名，不是第二份定义：
        /// 写侧（<c>SubscriptionManager</c> 界面那支）与读侧（本类）必须同名，
        /// 口径同 <see cref="Ipv6Key"/>。
        /// ★【1.0.156】档位单位从小时改成分钟（新增 15 分钟档）。旧键
        ///   <c>subAutoHours</c> 仍兼容读入，见 <see cref="LegacySubAutoHoursKey"/>。
        /// </summary>
        internal const string SubAutoMinutesKey = SubscriptionManager.AutoMinutesKey;
        /// <summary>★【1.0.156】旧键（小时）。只在读侧做兼容折算，不再写入。</summary>
        internal const string LegacySubAutoHoursKey = SubscriptionManager.LegacyAutoHoursKey;
        /// <summary>订阅自动更新的缺省：<b>关</b>，即 <see cref="SubscriptionAutoPolicy.Off"/>。</summary>
        internal const int DefaultSubAutoMinutes = SubscriptionAutoPolicy.Off;
        /// <summary>
        /// 前台侧这些读数的日志通道名（进滚动日志第二个字段，落到 <c>app.log</c>）。
        /// ★【1.0.133】一处定义，理由同插件侧 <see cref="LocalSettings.SettingsLogChannel"/>：
        ///   1.0.133 起 <see cref="SettingsParse"/> 的"认不出值就出声"要把通道名当实参传进去。
        /// </summary>
        internal const string FrontLogChannel = "appsettings";

        /// <summary>
        /// 启动探测的<b>授权门控</b>。<c>false</c> = 本次进程绝不建 profile、绝不连 VPN。
        ///
        /// ★ 默认 <b>false</b>，这一点是这次改动的全部目的：探测用的 profile 虽然只有
        ///   203.0.113.0/24 + 8.8.8.8/32 这种文档保留段的小路由、按实测不会断网，
        ///   但它仍然<b>真的建了一个 VPN 会话</b>。而本项目出过一次"拆不干净导致整机断网、
        ///   只能重置网络才恢复"的事故（Docs/08 与滚动日志 2026-10-16 00:21）——
        ///   凡是"不需要用户同意就会碰 VPN"的代码，都不该由装配顺序决定它跑不跑。
        ///   防事故优先于加功能。
        ///
        /// 【怎么打开】往 <c>%LOCALAPPDATA%\Packages\&lt;包名&gt;\LocalState\settings.txt</c>
        ///   里写一行 <c>autoProbe=1</c>（该文件本来就是 15 个实验把手的入口，
        ///   插件侧读不认识的键会直接忽略，所以加这一行不影响数据面）。
        ///   两个探测各自还有"闸门文件"（<c>selftest.txt</c> / <c>dataface-v4.txt</c>），
        ///   所以 <c>autoProbe=1</c> 最多也只是<b>再各跑一次</b>，不会每次启动都拨。
        ///
        /// 【不想动文件怎么办】<c>debug-cmd.txt</c> 里的 <c>probe</c> 命令是同一份代码的
        ///   显式入口 —— 门控关掉的是<b>自动</b>，不是<b>能</b>。
        /// </summary>
        internal static bool AutoProbe = DefaultAutoProbe;

        /// <summary>
        /// ★【1.0.115】快速设置面板是否列出<b>每条订阅</b>的独立条目。
        /// <c>false</c>（默认）= 面板里只出现一条 "ClashUWP"（基础 profile），
        /// 功能等于纯开关：点一下连当前生效订阅、再点断开。
        /// <c>true</c> = 每条订阅各占一行（旧行为），用户可以在面板里直接切订阅。
        ///
        /// 【为什么默认关】UWP VPN Plugin 平台限制：A 处于 Connected 时点 B，
        /// 平台<b>不会</b>把 Connect(B) 送进插件（Docs/43 官方 sample 同形状、
        /// Docs/57 §一 第三种形状"零插件活动"），UI 停在"验证你的登录信息"
        /// 且 Disconnect 按钮灰、无出口。用户必须先手动断开 A 再连 B。
        /// 开启前界面必须明确告知这条限制。
        ///
        /// 【怎么打开】<c>settings.txt</c> 里写 <c>panelMultiEntry=1</c>。
        /// </summary>
        internal static bool PanelMultiEntry = DefaultPanelMultiEntry;

        /// <summary>
        /// ★【1.0.119】订阅<b>定时自动更新</b>的间隔（<b>分钟</b>）。<c>0</c>（默认）= 关闭。
        /// ★【1.0.156】单位从小时改为分钟，新增 15 分钟档（<c>TimeTrigger</c> 的官方下限）。
        ///   落盘键是 <c>subAutoMinutes</c>；已装机文件里的旧键 <c>subAutoHours</c> 读入时
        ///   按小时折算（见 <see cref="SubscriptionAutoPolicy.ResolveStored"/>），旧值不会变档。
        ///
        /// 【为什么默认关】开着的后果不是"多下一次 HTTP"：它走的是
        ///   <c>FetchAsync(activate:true)</c> 那一整支 —— 写 <c>config.yaml</c>、
        ///   <b>热重载内核</b>、并<b>写系统 VPN profile</b>。后两样分别会换掉在跑的隧道、
        ///   和在会话期造出删不掉的僵尸条目（Docs/45 §七.3）。凡是有这种副作用的自动任务，
        ///   默认值必须是"什么都不做"，由用户当场勾选。
        ///
        /// 【怎么打开】界面上订阅页那一排按钮（写 <c>subAutoMinutes=360</c> 之类），
        ///   或直接往 <c>settings.txt</c> 写一行。认不出来的值一律当 0，
        ///   <b>不"就近取一档"</b>（判据见 <see cref="SubscriptionAutoPolicy.NormalizeMinutes"/>）。
        ///   执行环在 <see cref="SubscriptionAutoUpdater"/>，到点/退避的判据在
        ///   <see cref="SubscriptionAutoPolicy"/>（★ 1.0.122 起<b>没有</b>"会话中不动手"那条护栏，
        ///   连着 VPN 也照样更新；改掉的到底是什么由 1.0.123 的生效阶梯决定，见 Docs/64）。
        /// </summary>
        internal static int SubAutoMinutes = DefaultSubAutoMinutes;

        /// <summary>
        /// ★【1.0.126 · IPv6 界面出口】隧道对 IPv6 的处理档位（0/1/2，判据本体在
        ///   <see cref="ClashUWP.Vpn.LocalSettings.Ipv6"/>，那里写了三档各自的行为与代价）。
        ///
        /// 【为什么前台要再读一遍】这一档以前<b>只能手改 <c>settings.txt</c></b>，界面上
        ///   连"现在是哪一档"都画不出来。加了按钮就必须现读：按钮亮在错误的档位上
        ///   比不亮更糟（口径同 <see cref="SubAutoMinutes"/>）。
        /// 【为什么这不叫两套真值表】★【1.0.132 订正】原文那句"夹紧用的是<b>同一个</b>
        ///   <see cref="SettingsParse.Int"/> 调用（0..2）"是错的形状：调用同一个函数，
        ///   <b>回落值却是各写各的</b> —— 这里写死 <c>0</c>，插件侧传的是字段初值 <c>Ipv6</c>。
        ///   1.0.130 把默认档抬到 2 时只抬了插件侧那一处，于是 10-28 01:42 装机实物：
        ///   <c>settings.txt</c> 无 <c>ipv6</c> 键 ⇒ 隧道 <c>session … ipv6=2</c>、
        ///   前台 <c>appsettings … ipv6=0</c>、按钮亮在「0 不动」（Docs/71）。
        ///   ⇒ 现在两个读者都只经 <see cref="ClashUWP.Vpn.LocalSettings.ParseIpv6Arm"/>，
        ///     回落值与键名同样只有那一个定义处；"读出来是同一档"这才成立。
        ///   插件侧照常在自己每次 Connect 时 <c>Load()</c> 现读 —— 那份才是隧道真正用的读数；
        ///   前台这份决定界面画哪一枚亮，两边同函数 ⇒ 不可能分叉。
        ///   改档位走 <c>ProfileGate.SetIpv6ArmAsync</c>，它把两边一起改掉，
        ///   避免出现"按钮亮了、热重载仍按旧档改写内核配置"。
        /// </summary>
        internal static int Ipv6Arm = LocalSettings.Ipv6ArmDefault;

        /// <summary>读到的是默认值还是 settings.txt —— 进日志用，免得又出现"以为切了其实没切"。</summary>
        internal static string Source = LocalSettings.SourceDefault;

        /// <summary>
        /// 异步读一次 <c>settings.txt</c>，把值落到静态字段上并记一行日志。
        ///
        /// 读不到文件 / 解析失败<b>不是错误</b>：保持默认值（<see cref="AutoProbe"/>=false），
        /// 也就是"不自动拨"。这与插件侧 <c>LocalSettings.Load()</c> 的处理一致 ——
        /// 一个取证通道的缺失，绝不该变成一次意外的 VPN 连接。
        /// ★ 每次调用都从头算一遍，不残留上一次的值（同插件侧的理由）。
        ///
        /// ★★【1.0.119】整段判据<b>先在局部变量上算完，最后一次性落到静态字段</b>。
        ///   旧写法是"开头先把三个字段清成默认，await 完文件再逐个填"，
        ///   那时只有一个调用点所以看不出来；现在有三个
        ///   （<c>Diagnostics.MaybeRunProbesAsync</c>、<c>Diagnostics.ArmAutoUpdaterAsync</c>、
        ///   界面挂载时那一次），于是会出现：A 调用刚清完默认、正 await 文件，
        ///   B 调用（或界面）在这一瞬读到 <c>SubAutoMinutes=0</c> ——
        ///   按钮画成「关闭」而环按 6 小时跑，或反过来。这正是本项目反复治的
        ///   "界面与后台各认一个值"，只是这次是时序造的。
        /// </summary>
        internal static async Task LoadAsync()
        {
            bool autoProbe = DefaultAutoProbe;
            bool panelMultiEntry = DefaultPanelMultiEntry;
            int subAutoMinutes = DefaultSubAutoMinutes;
            int ipv6Arm = LocalSettings.Ipv6ArmDefault;
            string source = LocalSettings.SourceDefault;
            bool warnPanel = false;

            try
            {
                Windows.Storage.StorageFile? file =
                    await LocalState.TryGetFileAsync(SettingsParse.FileName);
                if (file == null)
                {
                    // 没文件是"全新装包后什么都没配"的正常状态，不打警告。
                    // ★【1.0.132】档位这一格不能填 0：0 是"已知会旁路隧道"的那一档，
                    //   而"什么都没配"按官方口径是没人表过态 = 取权威默认（Docs/71）。
                    // ★【1.0.133】其余三格也不再各写一遍字面量：局部初值、这一行、字段初值
                    //   引用的是同一批常量（"没文件"与"文件里没这个键"必须是同一个回落，
                    //   口径同插件侧 Load() 开头那次 ResetToDefaults）。
                    Apply(DefaultAutoProbe, DefaultPanelMultiEntry, DefaultSubAutoMinutes,
                        LocalSettings.Ipv6ArmDefault, LocalSettings.SourceDefault);
                    Log();
                    return;
                }

                string text = await LocalState.ReadTextAsync(file);
                // ★ 解析走共享层唯一实现（<see cref="SettingsParse"/>），本类不再有第二套真值表。
                Dictionary<string, string> map = SettingsParse.Parse(text);

                autoProbe = SettingsParse.Bool(map, AutoProbeKey, DefaultAutoProbe, FrontLogChannel);
                panelMultiEntry = SettingsParse.Bool(map, PanelMultiEntryKey, DefaultPanelMultiEntry, FrontLogChannel);
                // ★ 档位归一在 SubscriptionAutoPolicy 里（白名单外一律"关"），
                //   这里不写第二套：SettingsParse.Int 只管"是不是整数"，
                //   "6 小时还是 15 分钟"这种业务档位不是它的职责。
                //   ★【1.0.133】"关"那个数现在也有唯一名字：<see cref="DefaultSubAutoMinutes"/>。
                //   ★★【1.0.133.1 装机订正】这里原本<b>没传</b> <paramref name="warnChannel"/> ——
                //     21:42 那轮实物抓到的：`subAutoHours=abc` 回落成 0 却一行不出，
                //     同轮的 <c>autoProbe=maybe</c> 与 <c>ipv6=7</c> 各出一行。
                //   ★★【1.0.156】两个键并存时按<b>文件里的行号</b>定胜负（追加语义 = 后写胜出）：
                //     新键 <c>subAutoMinutes</c> 是 UI 的写入口；旧键 <c>subAutoHours</c> 只为
                //     兼容已装机文件与"手工追加一行关掉"的调试习惯。规则在本类之外，
                //     纯函数在 <see cref="SubscriptionAutoPolicy.ResolveStored"/>。
                subAutoMinutes = SubscriptionAutoPolicy.ResolveStored(
                    SettingsParse.LastLineOf(text, SubAutoMinutesKey),
                    SettingsParse.String(map, SubAutoMinutesKey, "", FrontLogChannel),
                    SettingsParse.LastLineOf(text, LegacySubAutoHoursKey),
                    SettingsParse.String(map, LegacySubAutoHoursKey, "", FrontLogChannel),
                    FrontLogChannel);
                // ★【1.0.126】界面出口一加就有第三个读者；★【1.0.132】三处回落收成一处：
                //   档位的键名、合法区间、缺省档、认不出时回落成哪一档全在
                //   <see cref="ClashUWP.Vpn.LocalSettings.ParseIpv6Arm"/> 里（对照官方的理由见那里）。
                ipv6Arm = LocalSettings.ParseIpv6Arm(map);
                source = SettingsParse.FileName;
                warnPanel = panelMultiEntry;
            }
            catch (Exception ex)
            {
                // ★ 只进滚动日志，不写 debug-out：这条路是启动装配，没有命令方在读结果。
                source = $"{LocalSettings.SourceDefault}（读取失败 {ex.GetType().Name}）";
                RollingLog.Error(FrontLogChannel, SettingsParse.FileName, ex);
            }

            Apply(autoProbe, panelMultiEntry, subAutoMinutes, ipv6Arm, source);

            // ★【1.0.115】开启多条目时留一条显式警告：平台限制不会因为我们开了开关就消失。
            //   ★ 这条不能进 Apply：Apply 也用于"失败路径回默认"，那时 panelMultiEntry 是 false，
            //   判据写了反而像在说"你开了"。
            if (warnPanel)
                RollingLog.Warn(FrontLogChannel,
                    "panelMultiEntry=1：订阅条目将出现在快速设置面板。" +
                    "受 UWP VPN Plugin 平台限制，A 连着时点 B 会卡在「验证你的登录信息」" +
                    "（请求不进插件，Docs/43+57），必须先手动断开 A 再连 B。");

            Log();
        }

        /// <summary>
        /// ★【1.0.126】IPv6 档位在这份文件里的键。与插件侧 <c>LocalSettings.Load()</c> 读的
        /// 名字必须<b>逐字相同</b> —— 改一边等于把另一边的把手删掉（写侧与读侧同名是这个把手的契约）。
        /// ★【1.0.132】这个"必须逐字相同"以前靠注释维系（注释不能编译，分叉不会报警），
        /// 现在键名只有 <see cref="LocalSettings.Ipv6Key"/> 一个定义处，这里是别名。
        /// </summary>
        internal const string Ipv6Key = LocalSettings.Ipv6Key;

        /// <summary>
        /// 界面传进来的档位归一：★【1.0.132】区间外一律当<b>权威默认档</b>，与读侧
        ///   <see cref="LocalSettings.ParseIpv6Arm"/> 同一个回落口径。
        /// 【为什么不再是 0】原文那句"区间外一律当 0（不动 v6）"和读侧并不是同一个纪律 ——
        ///   插件侧越界回落的是字段初值（1.0.130 起 = 2），前台越界回落 0；
        ///   而 0 现在是"已实测会旁路隧道"的那一档（Docs/70 §三），
        ///   把一个用不了的输入压成 0 等于压成已知泄漏档。
        /// 上下界与默认值都只在 <see cref="LocalSettings"/> 定义，这里不再持有第二份实参
        ///   （口径同 <see cref="SettingsParse"/> 存在的理由）。
        /// </summary>
        internal static int NormalizeIpv6Arm(int arm) =>
            arm >= LocalSettings.Ipv6ArmMin && arm <= LocalSettings.Ipv6ArmMax
                ? arm
                : LocalSettings.Ipv6ArmDefault;

        /// <summary>
        /// ★【1.0.126 · IPv6 界面出口】改档位的<b>唯一写入口</b>：落盘，并把<b>两份</b>现值一起改掉。
        ///
        /// 【为什么要改两份】隧道权威读数是插件侧那份（每次 <c>Connect</c> 重新 <c>Load()</c> 现读），
        ///   但<b>热重载</b>那一条路（<c>Backend\SubscriptionReload.cs:59-61</c>）是在前台进程里
        ///   直接读 <see cref="LocalSettings.Ipv6"/> 来决定往内核配置里写不写顶层 <c>ipv6</c>。
        ///   只改 <see cref="Ipv6Arm"/>（按钮那一份）会得到：用户点完按钮再点「重新加载配置」，
        ///   配置仍按旧档改写 —— 正是本项目反复治的"界面与后台各认一个档位"。
        /// 【为什么必须落盘】反过来只做内存赋值更糟：插件每次拨号都从文件重读，
        ///   于是"这一次生效、下一次回旧档"，而界面上的按钮一直亮着新档位。
        /// 【为什么当场改，不等下一次 <see cref="LoadAsync"/>】装配只跑一次，等它就等于本次进程不生效。
        /// 【生效边界 ★ 界面上必须明说】隧道的 v6 地址与 include 路由是 <c>Connect</c> 时一次性的
        ///   （<c>StartWithTrafficFilter</c>），常驻内核桥的 gvisor 栈地址族也是 <c>Start</c> 定死的
        ///   （1.0.70 · G7）⇒ <b>改档要断开再连</b>；热重载只换内核配置那一半。
        /// </summary>
        internal static async Task SetIpv6ArmAsync(int arm)
        {
            int normalized = NormalizeIpv6Arm(arm);
            try
            {
                // ★ 追加而不是重写整份文件：settings.txt 是 20 个把手共用的，重写必然冲掉别人的键。
                //   同键多行时<b>后一行胜出</b>（SettingsParse.Parse 的循环就是覆盖赋值），
                //   所以追加在语义上等价于更新（口径同 SubscriptionManager.AppendSettingAsync）。
                await LocalState.AppendTextAsync(SettingsParse.FileName, $"{Ipv6Key}={normalized}\n");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"写 settings.txt 失败: {ex.Message}", ex);
            }
            Ipv6Arm = normalized;
            LocalSettings.Ipv6 = normalized;
            RollingLog.Info(FrontLogChannel,
                $"ipv6 档位写入 settings.txt：{Ipv6Key}={normalized}（src={Source}）");
        }

        private static void Apply(bool probe, bool multiEntry, int minutes, int ipv6, string src)
        {
            AutoProbe = probe;
            PanelMultiEntry = multiEntry;
            SubAutoMinutes = minutes;
            Ipv6Arm = ipv6;
            Source = src;
        }

        private static void Log() => RollingLog.Info(FrontLogChannel,
            $"src={Source} autoProbe={(AutoProbe ? 1 : 0)} panelMultiEntry={(PanelMultiEntry ? 1 : 0)} " +
            $"subAutoMinutes={SubAutoMinutes} ipv6={Ipv6Arm}");
    }
}
