//go:build windows && amd64

package main

// tunnel.go —— Go VPN 插件的会话建立（IVpnPlugIn.Connect 的真实实现）。
//
// 流程对照生产 C# ClashVpnPlugin.Connect：
//  1. NewDatagramSocket + ConnectAsync("127.0.0.1","9") —— 平台契约要求 Start 前
//     transport 已连接（UDP connect 只设默认远端，不发包）；3s 上限，超时继续。
//  2. AssociateTransport(socket, null) —— 官方要求第一个 VPN API 调用。
//  3. 建 VpnRouteAssignment：include 0.0.0.0/0（wide，默认路由进隧道），
//     ExcludeLocalSubnets=true 让平台豁免本地链路网段。
//  4. StartWithTrafficFilter(ipv4=[clientIp], nil, nil, routes, 空domainAssignment,
//     mtu, maxFrame, false, socket, nil, trafficFilter=null)。
//     trafficFilter=null 是生产实测的唯一正确形态（空对象=默认 deny）。
//  5. bridge.Start(config, mtu, mmdbDir) —— mihomo 进程内数据面。
//  6. 起回程泵 goroutine：get_packet → 注入 channel。
//
// 关键架构事实（实机验证过）：绑定库把 Go 回调派发到单个 worker；
// Connect 里做同步 mihomo 启动与生产 C# 相同（平台在等 Connect 返回，
// StartWithTrafficFilter 之后才会有 Encapsulate 回调），无死锁面。

import (
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"sync"
	"syscall"
	"time"
	"unsafe"

	"nekovia/mihomo-bridge/bridge"

	win32 "github.com/deploymenttheory/go-bindings-win32/bindings/runtime/win32"
	"github.com/deploymenttheory/go-bindings-winrt/bindings/runtime/winrt"
	networking "github.com/deploymenttheory/go-bindings-winrt/bindings/winrt/networking"
	sockets "github.com/deploymenttheory/go-bindings-winrt/bindings/winrt/networking/sockets"
	vpn "github.com/deploymenttheory/go-bindings-winrt/bindings/winrt/networking/vpn"
	syswinrt "github.com/deploymenttheory/go-bindings-win32/bindings/win32/system/winrt"
)

// ── 会话状态（一次一条连接，进程内单例）───────────────────────────────────

type vpnSession struct {
	mu       sync.Mutex
	ch2      *vpn.IVpnChannel2 // GetVpnReceivePacketBuffer / StartWithTrafficFilter / TerminateConnection
	ch5      *vpn.IVpnChannel5 // AppendVpnReceivePacketBuffer / FlushVpnReceivePacketBuffers
	started  bool
	stopPump chan struct{}
	// mihomo 配置快照（诊断用）
	configPath string
}

var sess = &vpnSession{}

const (
	defaultClientIPv4 = "10.7.0.2"
	defaultMtu        = uint32(1400)
	defaultMaxFrame   = uint32(1500)
)

// ── ConnectCore：Connect 回调的完整实现 ──────────────────────────────────

// connectConfig 从 profile 的 CustomField XML 抽最小必要字段。
var (
	reClientIPv4 = regexp.MustCompile(`<clientIpV4>([^<]+)</clientIpV4>`)
	reMtu        = regexp.MustCompile(`<mtu>(\d+)</mtu>`)
	reMaxFrame   = regexp.MustCompile(`<maxFrame>(\d+)</maxFrame>`)
)

func connectCore(chRaw unsafe.Pointer) error {
	step("QI 三接口")
	// 步 1 · QI 出 IVpnChannel2 / IVpnChannel5（生产 Start/inject 全在这两个接口上）。
	ch2, err := winrt.QueryInterface[vpn.IVpnChannel2](chRaw, &vpn.IID_IVpnChannel2)
	if err != nil {
		return fmt.Errorf("QI IVpnChannel2: %w", err)
	}
	ch5, err := winrt.QueryInterface[vpn.IVpnChannel5](chRaw, &vpn.IID_IVpnChannel5)
	if err != nil {
		ch2.Release()
		return fmt.Errorf("QI IVpnChannel5: %w", err)
	}

	step("读 profile 配置")
	// 步 2 · profile 配置（CustomField XML；读不到就用生产默认值）。
	clientIPv4, mtu, maxFrame := defaultClientIPv4, defaultMtu, defaultMaxFrame
	if ch1, errQ := winrt.QueryInterface[vpn.IVpnChannel](chRaw, &vpn.IID_IVpnChannel); errQ == nil {
		if cfg, errC := ch1.Configuration(); errC == nil {
			if field, errF := cfg.CustomField(); errF == nil {
				if m := reClientIPv4.FindStringSubmatch(field); m != nil {
					clientIPv4 = m[1]
				}
				if m := reMtu.FindStringSubmatch(field); m != nil {
					fmt.Sscanf(m[1], "%d", &mtu)
				}
				if m := reMaxFrame.FindStringSubmatch(field); m != nil {
					fmt.Sscanf(m[1], "%d", &maxFrame)
				}
			} else {
				govLog("Connect: 读 CustomField 失败（用默认）: %v", errF)
			}
			cfg.Release()
		} else {
			govLog("Connect: 取 Configuration 失败（用默认）: %v", errQ)
		}
		ch1.Release()
	}
	if mtu < 1280 {
		mtu = 1280
	}
	if maxFrame <= mtu {
		maxFrame = mtu + 100
	}

	step("NewDatagramSocket")
	// 步 3 · transport：DatagramSocket + UDP ConnectAsync（形式占位，不发包）。
	sock, err := sockets.NewDatagramSocket()
	if err != nil {
		ch2.Release()
		ch5.Release()
		return fmt.Errorf("NewDatagramSocket: %w", err)
	}
	defer sock.IDatagramSocket.Release()
	step("CreateHostName(127.0.0.1)")
	loopHost, err := networking.CreateHostName("127.0.0.1")
	if err != nil {
		ch2.Release()
		ch5.Release()
		return fmt.Errorf("CreateHostName(127.0.0.1): %w", err)
	}
	defer loopHost.Release()
	step("ConnectAsync")
	action, err := sock.IDatagramSocket.ConnectAsync(&loopHost.IHostName, "9")
	if err != nil {
		govLog("Connect: ConnectAsync 失败（继续）: %v", err)
	} else {
		if waitErr := awaitAsyncAction(unsafe.Pointer(action), 3 * time.Second); waitErr != nil {
			govLog("Connect: ConnectAsync %v（继续，Start 才是契约点）", waitErr)
		}
		action.Release()
	}

	step("QI IVpnChannel")
	// 步 4 · AssociateTransport —— 官方要求排在其他 VPN API 之前。
	ch1, err := winrt.QueryInterface[vpn.IVpnChannel](chRaw, &vpn.IID_IVpnChannel)
	if err != nil {
		ch2.Release()
		ch5.Release()
		return fmt.Errorf("QI IVpnChannel: %w", err)
	}
	defer ch1.Release()
	step("AssociateTransport")
	sockIns := &sock.IDatagramSocket.IInspectable
	if err := ch1.AssociateTransport(sockIns, nil); err != nil {
		return fmt.Errorf("AssociateTransport: %w", err)
	}
	govLog("Connect: AssociateTransport 完成 sock=0x%x", uintptr(unsafe.Pointer(sockIns)))

	// 步 5 · 路由：include 0.0.0.0/0 + 平台豁免本地链路网段。
	step("NewVpnRouteAssignment")
	routes, err := vpn.NewVpnRouteAssignment()
	if err != nil {
		return fmt.Errorf("NewVpnRouteAssignment: %w", err)
	}
	defer routes.IVpnRouteAssignment.Release()
	step("CreateVpnRoute(0.0.0.0/0)")
	defaultHost, err := networking.CreateHostName("0.0.0.0")
	if err != nil {
		return fmt.Errorf("CreateHostName(0.0.0.0): %w", err)
	}
	defer defaultHost.Release()
	defaultRoute, err := vpn.CreateVpnRoute(&defaultHost.IHostName, 0)
	if err != nil {
		return fmt.Errorf("CreateVpnRoute(0.0.0.0/0): %w", err)
	}
	defer defaultRoute.IVpnRoute.Release()
	include := newRouteVector([]uintptr{uintptr(unsafe.Pointer(&defaultRoute.IVpnRoute))})
	step("SetIpv4InclusionRoutes")
	if err := routes.SetIpv4InclusionRoutes((*vpn.IVectorOfVpnRoute)(unsafe.Pointer(include))); err != nil {
		return fmt.Errorf("SetIpv4InclusionRoutes: %w", err)
	}
	if err := routes.SetExcludeLocalSubnets(true); err != nil {
		govLog("Connect: SetExcludeLocalSubnets 失败（继续）: %v", err)
	}

	step("NewVpnDomainNameAssignment")
	// 步 6 · namespaceScope：空 assignment 对象（生产同形态，不是 null）。
	domains, err := vpn.NewVpnDomainNameAssignment()
	if err != nil {
		return fmt.Errorf("NewVpnDomainNameAssignment: %w", err)
	}
	defer domains.IVpnDomainNameAssignment.Release()

	step("读 mihomo 配置")
	// 步 7 · mihomo 配置。
	cfgBytes, cfgPath, cfgErr := loadMihomoConfig()
	sess.mu.Lock()
	sess.configPath = cfgPath
	sess.mu.Unlock()
	if cfgErr != nil {
		msg := fmt.Sprintf("NekoviaGo: mihomo 配置不可用: %v", cfgErr)
		govLog("Connect: %s", msg)
		_ = ch2.TerminateConnection(msg)
		return cfgErr
	}
	govLog("Connect: mihomo 配置 %s（%d B）", cfgPath, len(cfgBytes))

	// 步 8 · StartWithTrafficFilter —— 建 L3 接口。trafficFilter 必须是 null
	// （生产实测：空对象=默认 deny，null=全部进隧道）。
	step("CreateHostName(" + clientIPv4 + ")")
	clientHost, err := networking.CreateHostName(clientIPv4)
	if err != nil {
		return fmt.Errorf("CreateHostName(%s): %w", clientIPv4, err)
	}
	defer clientHost.Release()
	ipv4List := newHostVectorView([]uintptr{uintptr(unsafe.Pointer(&clientHost.IHostName))})

	step("StartWithTrafficFilter")
	if err := ch2.StartWithTrafficFilter((*vpn.IVectorViewOfHostName)(unsafe.Pointer(ipv4List)), nil, nil,
		&routes.IVpnRouteAssignment, &domains.IVpnDomainNameAssignment,
		mtu, maxFrame, false, sockIns, nil, nil); err != nil {
		return fmt.Errorf("StartWithTrafficFilter: %w", err)
	}
	govLog("Connect: StartWithTrafficFilter 完成 ip=%s mtu=%d maxFrame=%d L3 接口已建立", clientIPv4, mtu, maxFrame)

	step("bridgeStart")
	// 步 9 · 启动 mihomo 进程内数据面（同步；Encapsulate 在其返回后才会来）。
	mmdbDir := govpnLocalStateDir()
	if err := bridgeStart(cfgBytes, mtu, mmdbDir); err != nil {
		msg := fmt.Sprintf("NekoviaGo: mihomo 启动失败: %v", err)
		govLog("Connect: %s", msg)
		_ = ch2.TerminateConnection(msg)
		return err
	}

	// 步 10 · 起回程泵。
	stop := make(chan struct{})
	sess.mu.Lock()
	sess.ch2 = ch2
	sess.ch5 = ch5
	sess.started = true
	sess.stopPump = stop
	sess.mu.Unlock()
	go pumpLoop(ch5, stop)
	govLog("Connect: 会话就绪（隧道 + mihomo + 回程泵）")
	return nil
}

// step：connectCore 的步进日志（成功路径也落盘，卡死二分用）。
func step(name string) {
	govLog("Connect: >>> %s", name)
}

// ── mihomo 配置与桥 ──────────────────────────────────────────────────────

// loadMihomoConfig 读 LocalState 下的内核配置。优先 config.kernel.yaml
// （生产 C# 管线转换过的形态：tun off + fake-ip + dns-hijack，bridge.Start 直接可吃），
// 回退 config.yaml 原文。
func loadMihomoConfig() ([]byte, string, error) {
	dir := govpnLocalStateDir()
	for _, name := range []string{"config.kernel.yaml", "config.yaml"} {
		p := filepath.Join(dir, name)
		if b, err := os.ReadFile(p); err == nil && len(b) > 0 {
			return b, p, nil
		}
	}
	return nil, "", fmt.Errorf("LocalState 下无 config.kernel.yaml / config.yaml（%s）", dir)
}

func govpnLocalStateDir() string {
	// 与 log.go 的 govpnLogPath 同源：试验包 LocalState 目录。
	if govLogPath != "" {
		return filepath.Dir(govLogPath)
	}
	return filepath.Dir(govpnLogPath)
}

// bridgeStart 包一层日志（bridge.Default.Start 失败时 mihomo 的错误在 last_error 里）。
func bridgeStart(cfg []byte, mtu uint32, mmdbDir string) error {
	t0 := time.Now()
	err := bridge.Default.Start(cfg, mtu, mmdbDir)
	if err != nil {
		govLog("bridge.Start 失败: %v", err)
		return err
	}
	govLog("bridge.Start 成功 bound=%q 耗时=%dms", bridge.Default.BoundInterface(), time.Since(t0).Milliseconds())
	return nil
}

// ── 回程泵：get_packet → 注入 channel ────────────────────────────────────

func pumpLoop(ch5 *vpn.IVpnChannel5, stop chan struct{}) {
	buf := make([]byte, 4096)
	var injected, idleCycles uint64
	for {
		select {
		case <-stop:
			govLog("pump: 退出（injected=%d idle=%d）", injected, idleCycles)
			return
		default:
		}
		n, ok := bridge.Default.GetPacket(buf)
		if !ok {
			idleCycles++
			time.Sleep(5 * time.Millisecond)
			continue
		}
		if err := injectReceive(ch5, buf[:n]); err != nil {
			govLog("pump: 注入失败 len=%d: %v", n, err)
			time.Sleep(50 * time.Millisecond)
			continue
		}
		injected++
	}
}

// injectReceive：借 receive 池 buffer → 写入 → Append → Flush。
// 借出的 buffer 唯一合法出口是 Append（平台接管）；写失败则 Release 还池。
func injectReceive(ch5 *vpn.IVpnChannel5, data []byte) error {
	ch2 := sess.ch2
	if ch2 == nil {
		return fmt.Errorf("会话未建立")
	}
	rb, err := ch2.GetVpnReceivePacketBuffer()
	if err != nil {
		return fmt.Errorf("GetVpnReceivePacketBuffer: %w", err)
	}
	if err := writePacketBuffer(rb, data); err != nil {
		rb.Release()
		return err
	}
	if err := ch5.AppendVpnReceivePacketBuffer(rb); err != nil {
		rb.Release()
		return fmt.Errorf("AppendVpnReceivePacketBuffer: %w", err)
	}
	if err := ch5.FlushVpnReceivePacketBuffers(); err != nil {
		return fmt.Errorf("FlushVpnReceivePacketBuffers: %w", err)
	}
	return nil
}

// ── buffer 字节访问（IBufferByteAccess 手写 QI）──────────────────────────

// IBufferByteAccess {905A0FEF-BC53-11DF-8C49-001E4FC686DA}：IUnknown 派生，
// vtable slot 3 = Buffer(byte**)。
var iidIBufferByteAccess = win32.GUID{
	Data1: 0x905a0fef, Data2: 0xbc53, Data3: 0x11df,
	Data4: [8]byte{0x8c, 0x49, 0x00, 0x1e, 0x4f, 0xc6, 0x86, 0xda},
}

type bufferByteAccess struct {
	syswinrt.IInspectable // 仅借用 LpVtbl 布局；slot 0-2 为 IUnknown 三件套
}

// packetBufferBytes 读 IVpnPacketBuffer 里的原始 IP 包（Encapsulate 侧）。
func packetBufferBytes(pb *vpn.IVpnPacketBuffer) ([]byte, error) {
	ibuf, err := pb.Buffer()
	if err != nil {
		return nil, fmt.Errorf("Buffer(): %w", err)
	}
	defer ibuf.Release()
	ba, err := winrt.QueryInterface[bufferByteAccess](unsafe.Pointer(ibuf), &iidIBufferByteAccess)
	if err != nil {
		return nil, fmt.Errorf("QI IBufferByteAccess: %w", err)
	}
	defer ba.Release()
	var ptr uintptr
	r1, _, _ := syscall.SyscallN(ba.LpVtbl[3], uintptr(unsafe.Pointer(ba)), uintptr(unsafe.Pointer(&ptr)))
	if int32(r1) < 0 {
		return nil, fmt.Errorf("IBufferByteAccess.Buffer hr=0x%08x", uint32(r1))
	}
	length, err := ibuf.Length()
	if err != nil {
		return nil, err
	}
	if length == 0 || ptr == 0 {
		return nil, nil
	}
	out := make([]byte, length)
	copy(out, unsafe.Slice((*byte)(unsafe.Pointer(ptr)), int(length)))
	return out, nil
}

// writePacketBuffer 把回程 IP 包写进借来的 receive buffer（注入侧）。
func writePacketBuffer(pb *vpn.IVpnPacketBuffer, data []byte) error {
	ibuf, err := pb.Buffer()
	if err != nil {
		return fmt.Errorf("Buffer(): %w", err)
	}
	defer ibuf.Release()
	cap, err := ibuf.Capacity()
	if err != nil {
		return err
	}
	if uint32(len(data)) > cap {
		return fmt.Errorf("包 %d B 超过池容量 %d B", len(data), cap)
	}
	if err := ibuf.SetLength(uint32(len(data))); err != nil {
		return fmt.Errorf("SetLength: %w", err)
	}
	ba, err := winrt.QueryInterface[bufferByteAccess](unsafe.Pointer(ibuf), &iidIBufferByteAccess)
	if err != nil {
		return fmt.Errorf("QI IBufferByteAccess: %w", err)
	}
	defer ba.Release()
	var ptr uintptr
	r1, _, _ := syscall.SyscallN(ba.LpVtbl[3], uintptr(unsafe.Pointer(ba)), uintptr(unsafe.Pointer(&ptr)))
	if int32(r1) < 0 {
		return fmt.Errorf("IBufferByteAccess.Buffer hr=0x%08x", uint32(r1))
	}
	if ptr == 0 {
		return fmt.Errorf("IBufferByteAccess.Buffer 返回空指针")
	}
	copy(unsafe.Slice((*byte)(unsafe.Pointer(ptr)), len(data)), data)
	return nil
}

// ── IAsyncAction 等待（轮询 IAsyncInfo.get_Status）───────────────────────

// IAsyncInfo {00000036-0000-0000-C000-000000000046}，slot 6 get_Id / 7 get_Status / 8 get_ErrorCode。
var iidIAsyncInfo = win32.GUID{
	Data1: 0x00000036, Data2: 0x0000, Data3: 0x0000,
	Data4: [8]byte{0xc0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46},
}

// AsyncStatus: 0 Canceled / 1 Completed / 2 Error / 3 Started
func awaitAsyncAction(obj unsafe.Pointer, timeout time.Duration) error {
	info, err := winrt.QueryInterface[syswinrtIAsyncInfo](obj, &iidIAsyncInfo)
	if err != nil {
		return fmt.Errorf("QI IAsyncInfo: %w", err)
	}
	defer info.Release()
	deadline := time.Now().Add(timeout)
	for {
		var st uint32
		r1, _, _ := syscall.SyscallN(info.LpVtbl[7], uintptr(unsafe.Pointer(info)), uintptr(unsafe.Pointer(&st)))
		if int32(r1) < 0 {
			return fmt.Errorf("get_Status hr=0x%08x", uint32(r1))
		}
		switch st {
		case 1: // Completed
			return nil
		case 0, 2: // Canceled / Error
			var hrCode int32
			syscall.SyscallN(info.LpVtbl[8], uintptr(unsafe.Pointer(info)), uintptr(unsafe.Pointer(&hrCode)))
			return fmt.Errorf("async status=%d hr=0x%08x", st, uint32(hrCode))
		}
		if time.Now().After(deadline) {
			syscall.SyscallN(info.LpVtbl[9], uintptr(unsafe.Pointer(info))) // Cancel
			return fmt.Errorf("超时 %v（已 Cancel）", timeout)
		}
		time.Sleep(20 * time.Millisecond)
	}
}

// 最小 vtable 包装：仅借用 IInspectable 布局做 QI 结果载体。
type syswinrtIAsyncInfo struct {
	syswinrt.IInspectable
}
