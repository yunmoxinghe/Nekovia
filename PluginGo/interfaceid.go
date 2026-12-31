//go:build windows && amd64

package main

import (
	"fmt"
	"syscall"
	"unsafe"

	win32 "github.com/deploymenttheory/go-bindings-win32/bindings/runtime/win32"
	"github.com/deploymenttheory/go-bindings-winrt/bindings/runtime/winrt"
	"github.com/deploymenttheory/go-bindings-winrt/bindings/winrt/networking/vpn"
)

// IVpnInterfaceIdFactory: 9e2ddca2-1712-4ce4-b179-8c652c6d1000
// 生成器因 conformant array 跳过了 slot 6 CreateVpnInterfaceId，
// 这里按 WinRT ABI 直接调用：HRESULT CreateVpnInterfaceId(UINT32* addressInfo,
// UINT32 __addressInfoSize, IVpnInterfaceId **interfaceId)。
var iidIVpnInterfaceIdFactory = win32.GUID{
	Data1: 0x9e2ddca2, Data2: 0x1712, Data3: 0x4ce4,
	Data4: [8]byte{0xb1, 0x79, 0x8c, 0x65, 0x2c, 0x6d, 0x10, 0x00},
}

func createVpnInterfaceID(addressInfo []uint32) (*vpn.IVpnInterfaceId, error) {
	if len(addressInfo) == 0 {
		return nil, fmt.Errorf("govpn: empty VpnInterfaceId addressInfo")
	}
	// 先取默认激活工厂（IUnknown），再手工走 vtable slot 6。
	unknown, err := winrt.GetActivationFactory("Windows.Networking.Vpn.VpnInterfaceId", &iidIVpnInterfaceIdFactory)
	if err != nil {
		return nil, err
	}
	defer unknown.Release()

	// IUnknown 结构体首字段是 vtable 指针；解出后按数组指针索引 slot 6（factory 方法）。
	vtbl := *(**[8]uintptr)(unsafe.Pointer(unknown))
	var result uintptr
	hr, _, _ := syscall.SyscallN(
		vtbl[6],
		uintptr(unsafe.Pointer(unknown)),
		uintptr(unsafe.Pointer(&addressInfo[0])),
		uintptr(len(addressInfo)),
		uintptr(unsafe.Pointer(&result)),
	)
	if err := win32.ErrIfFailed(int32(hr)); err != nil {
		return nil, fmt.Errorf("govpn: CreateVpnInterfaceId: %w", err)
	}
	return (*vpn.IVpnInterfaceId)(unsafe.Pointer(result)), nil
}
