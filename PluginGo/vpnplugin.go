//go:build windows && amd64

package main

import (
	"unsafe"

	win32 "github.com/deploymenttheory/go-bindings-win32/bindings/runtime/win32"
	"github.com/deploymenttheory/go-bindings-winrt/bindings/runtime/winrt"
	"github.com/deploymenttheory/go-bindings-winrt/bindings/winrt/networking/vpn"
)

// IVpnPlugIn: ceb78d07-d0a8-4703-a091-c8c2c0915bc4
// 方法按 vtable slot 6..10 排列，生成器未跳过任何 slot。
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
// PoC 阶段只打通激活与回调；拨号（StartWithTrafficFilter + CreateVpnInterfaceId）在 interfaceid.go 之后接入。
func vpnConnect(args []uintptr) uintptr {
	if len(args) < 1 || args[0] == 0 {
		return hr(ePointer)
	}
	return 0
}

// args[0] = IVpnChannel *
func vpnDisconnect(args []uintptr) uintptr {
	return 0
}

// args[0] = IVpnChannel *, args[1] = IVpnPacketBuffer **（可返回 null）
func vpnKeepAlive(args []uintptr) uintptr {
	if len(args) < 2 || args[1] == 0 {
		return hr(ePointer)
	}
	*(*uintptr)(unsafe.Pointer(args[1])) = 0
	return 0
}

// args[0] = channel, args[1] = packets(IVpnPacketBufferList *), args[2] = encapsulatedPackets(IVpnPacketBufferList *)
// 所有入参均为 borrowed，禁止 Release。
func vpnEncapsulate(args []uintptr) uintptr {
	if len(args) < 3 || args[1] == 0 || args[2] == 0 {
		return hr(ePointer)
	}
	packets := (*vpn.IVpnPacketBufferList)(unsafe.Pointer(args[1]))
	if _, err := packets.Size(); err != nil {
		return hr(eFail)
	}
	// PoC：仅验证能够进入 Go 回调并读取包列表长度；下一步把每个 IVpnPacketBuffer.Buffer()
	// 直喂 gvisor VirtualTun，回包写入 args[2]（IVpnPacketBufferList.Append）。
	return 0
}

// args[0] = channel, args[1] = encapBuffer, args[2] = decapsulatedPackets, args[3] = controlPacketsToSend
func vpnDecapsulate(args []uintptr) uintptr {
	if len(args) < 4 {
		return hr(ePointer)
	}
	return hr(eNotImpl)
}
