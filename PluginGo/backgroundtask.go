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
	govLog("IBackgroundTask.Run 进入 args=%v", args)
	if len(args) < 1 || args[0] == 0 {
		govLog("Run: instance 指针为空 -> E_POINTER")
		return hr(ePointer)
	}
	instance := (*background.IBackgroundTaskInstance)(unsafe.Pointer(args[0]))
	details, err := instance.TriggerDetails()
	if err != nil {
		govLog("Run: TriggerDetails 失败: %v", err)
		return hr(eFail)
	}
	defer details.Release()
	govLog("Run: TriggerDetails 已取 ptr=0x%x", uintptr(unsafe.Pointer(details)))

	plugin, err := newVpnPlugin()
	if err != nil {
		govLog("Run: newVpnPlugin 失败: %v", err)
		return hr(eFail)
	}
	govLog("Run: newVpnPlugin 完成 plugin 外层 ptr=0x%x", uintptr(unsafe.Pointer(plugin.Outer())))
	statics, err := vpn.VpnChannelStatics()
	if err != nil {
		govLog("Run: VpnChannelStatics 失败: %v", err)
		plugin.Close()
		return hr(eFail)
	}
	defer statics.Release()
	govLog("Run: VpnChannelStatics 完成")

	if err := statics.ProcessEventAsync(plugin.Outer(), details); err != nil {
		govLog("Run: ProcessEventAsync 失败: %v", err)
		plugin.Close()
		return hr(eFail)
	}
	govLog("Run: ProcessEventAsync 已提交（plugin 外层 ptr=0x%x），平台将异步调用 IVpnPlugIn", uintptr(unsafe.Pointer(plugin.Outer())))
	livePlugins = append(livePlugins, plugin)
	return 0
}
