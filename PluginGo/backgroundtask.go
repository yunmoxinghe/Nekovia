//go:build windows && amd64

package main

import (
	"unsafe"

	win32 "github.com/deploymenttheory/go-bindings-win32/bindings/runtime/win32"
	"github.com/deploymenttheory/go-bindings-winrt/bindings/runtime/winrt"
	"github.com/deploymenttheory/go-bindings-winrt/bindings/winrt/applicationmodel/background"
	"github.com/deploymenttheory/go-bindings-winrt/bindings/winrt/networking/vpn"
)

// IBackgroundTask: 7d13d534-fd12-43ce-8c22-ea1ff13c06df
var iidIBackgroundTask = win32.GUID{
	Data1: 0x7d13d534, Data2: 0xfd12, Data3: 0x43ce,
	Data4: [8]byte{0x8c, 0x22, 0xea, 0x1f, 0xf1, 0x3c, 0x06, 0xdf},
}

// ProcessEventAsync 是异步调用，平台可能在 Run 返回后仍持有 plugin 的引用；
// PoC 阶段把 Go 实现对象钉在进程级列表里，避免任何过早释放。
var livePlugins []*winrt.Implementation

func newBackgroundTask() (*winrt.Implementation, error) {
	return winrt.NewImplementation(
		classBackgroundTask,
		winrt.Interface{
			IID:     iidIBackgroundTask,
			Methods: []winrt.Method{runBackgroundTask},
		},
	)
}

// args[0] = IBackgroundTaskInstance *
func runBackgroundTask(args []uintptr) uintptr {
	if len(args) < 1 || args[0] == 0 {
		return hr(ePointer)
	}
	instance := (*background.IBackgroundTaskInstance)(unsafe.Pointer(args[0]))
	details, err := instance.TriggerDetails()
	if err != nil {
		return hr(eFail)
	}
	defer details.Release()

	plugin, err := newVpnPlugin()
	if err != nil {
		return hr(eFail)
	}
	statics, err := vpn.VpnChannelStatics()
	if err != nil {
		plugin.Close()
		return hr(eFail)
	}
	defer statics.Release()

	if err := statics.ProcessEventAsync(plugin.Outer(), details); err != nil {
		plugin.Close()
		return hr(eFail)
	}
	livePlugins = append(livePlugins, plugin)
	return 0
}
