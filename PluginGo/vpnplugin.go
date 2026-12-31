//go:build windows && amd64

package main

// vpnplugin.go —— IVpnPlugIn 的 Go 实现（真实数据面版）。
//
// vtable slot 6..10：Connect / Disconnect / GetKeepAlivePayload /
// Encapsulate / Decapsulate。所有平台同步回调绝不 panic、绝不漏异常：
// 失败只记日志，返回 S_OK 让平台走自己的清理路径。

import (
	"unsafe"

	"nekovia/mihomo-bridge/bridge"

	win32 "github.com/deploymenttheory/go-bindings-win32/bindings/runtime/win32"
	"github.com/deploymenttheory/go-bindings-winrt/bindings/runtime/winrt"
	vpn "github.com/deploymenttheory/go-bindings-winrt/bindings/winrt/networking/vpn"
)

// IVpnPlugIn: ceb78d07-d0a8-4703-a091-c8c2c0915bc4
var iidIVpnPlugIn = win32.GUID{
	Data1: 0xceb78d07, Data2: 0xd0a8, Data3: 0x4703,
	Data4: [8]byte{0xa0, 0x91, 0xc8, 0xc2, 0xc0, 0x91, 0x5b, 0xc4},
}

const (
	eNotImpl = -0x7FFFBFFF // 0x80004001 E_NOTIMPL
)

func newVpnPlugin() (*winrt.Implementation, error) {
	return winrt.NewImplementation(
		"NekoviaGoWinrt.Vpn.VpnPlugIn",
		winrt.Interface{
			IID: iidIVpnPlugIn,
			Methods: []winrt.Method{
				vpnConnect,      // slot 6
				vpnDisconnect,   // slot 7
				vpnKeepAlive,    // slot 8
				vpnEncapsulate,  // slot 9
				vpnDecapsulate,  // slot 10
			},
		},
	)
}

// args[0] = IVpnChannel *
func vpnConnect(args []uintptr) uintptr {
	govLog("IVpnPlugIn.Connect 进入 channel=0x%x", args[0])
	if len(args) < 1 || args[0] == 0 {
		return hr(ePointer)
	}
	// 旧会话残留先收（平台不保证先 Disconnect）。
	sess.mu.Lock()
	oldPump := sess.stopPump
	sess.started = false
	sess.ch2 = nil
	sess.ch5 = nil
	sess.stopPump = nil
	sess.mu.Unlock()
	if oldPump != nil {
		close(oldPump)
		_ = bridge.Default.Stop()
	}

	err := connectCore(unsafe.Pointer(args[0]))
	if err != nil {
		govLog("IVpnPlugIn.Connect 失败: %v", err)
		// 返回 S_OK：连接尝试失败由平台经 TerminateConnection/超时呈现；
		// 从同步回调漏非零 hr 的行为不可控。
		return 0
	}
	return 0
}

// args[0] = IVpnChannel *
func vpnDisconnect(args []uintptr) uintptr {
	govLog("IVpnPlugIn.Disconnect 进入 channel=0x%x", args[0])
	sess.mu.Lock()
	stop := sess.stopPump
	sess.started = false
	sess.ch2 = nil
	sess.ch5 = nil
	sess.stopPump = nil
	sess.mu.Unlock()
	if stop != nil {
		close(stop)
	}
	if err := bridge.Default.Stop(); err != nil {
		govLog("Disconnect: bridge.Stop: %v", err)
	} else {
		govLog("Disconnect: mihomo 数据面已停")
	}
	return 0
}

// args[0] = IVpnChannel *, args[1] = IVpnPacketBuffer **（可返回 null）
func vpnKeepAlive(args []uintptr) uintptr {
	// 每次交 null：平台按"本轮没有 keep-alive"处理（生产 C# 失败路径同形态）。
	if len(args) >= 2 && args[1] != 0 {
		*(*uintptr)(unsafe.Pointer(args[1])) = 0
	}
	return 0
}

// args[0] = channel, args[1] = packets(IVpnPacketBufferList *), args[2] = encapsulatedPackets
// 平台交来的原始 IP 包 → RemoveAtBegin 摘出（所有权转移给我们）→ 读字节 → mihomo → Release。
func vpnEncapsulate(args []uintptr) uintptr {
	defer func() {
		if r := recover(); r != nil {
			govLog("Encapsulate panic 兜住: %v", r)
		}
	}()
	if len(args) < 3 || args[1] == 0 {
		return hr(ePointer)
	}
	sess.mu.Lock()
	started := sess.started
	sess.mu.Unlock()
	if !started {
		return 0 // Start 之前平台不该回调；兜住不注入
	}
	list := (*vpn.IVpnPacketBufferList)(unsafe.Pointer(args[1]))
	size, err := list.Size()
	if err != nil {
		govLog("Encapsulate: Size() 失败: %v", err)
		return 0
	}
	var total int
	for i := uint32(0); i < size; i++ {
		buf, err := list.RemoveAtBegin()
		if err != nil || buf == nil {
			break
		}
		data, err := packetBufferBytes(buf)
		buf.Release() // RemoveAtBegin 所有权在我们，读完即还
		if err != nil {
			govLog("Encapsulate: 读 buffer 失败: %v", err)
			continue
		}
		if len(data) == 0 {
			continue
		}
		if rc := bridge.Default.PutPacket(data); rc != 0 {
			govLog("Encapsulate: put_packet rc=%d len=%d", rc, len(data))
		}
		total += len(data)
	}
	return 0
}

// args[0] = channel, args[1] = encapBuffer, args[2] = decapsulatedPackets, args[3] = controlPacketsToSend
// 有意留空（与生产 C# 一致）：数据面不经过外层 transport，回程走泵线程注入。
func vpnDecapsulate(args []uintptr) uintptr {
	return 0
}
