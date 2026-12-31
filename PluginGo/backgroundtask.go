//go:build windows && amd64

package main

import (
	"syscall"
	"unsafe"

	win32 "github.com/deploymenttheory/go-bindings-win32/bindings/runtime/win32"
	syswinrt "github.com/deploymenttheory/go-bindings-win32/bindings/win32/system/winrt"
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

	// ★ 绑定库 v0.6.1 的 IVpnChannelStatics.ProcessEventAsync 生成有误：漏了
	//   IAsyncAction** retval 出参。真实 ABI（对照生产 C# 投影 ProcessEventAsync(plugin, event)
	//   返回 IAsyncAction）：HRESULT(this, plugin, event, IAsyncAction** retval)。
	//   库生成的调用只传 3 参，平台把 action 写进不受控寄存器 → 实测挂死。
	//   这里手写正确 ABI；返回的 action 只 Release 我们拿到的这一份引用
	//   （平台内部自持生命周期，与 C# 侧 fire-and-forget 等价）。
	var action *syswinrt.IInspectable
	r1, _, _ := syscall.SyscallN(statics.LpVtbl[6],
		uintptr(unsafe.Pointer(statics)),
		uintptr(unsafe.Pointer(plugin.Outer())),
		uintptr(unsafe.Pointer(details)),
		uintptr(unsafe.Pointer(&action)))
	if int32(r1) < 0 {
		govLog("Run: ProcessEventAsync(手写 ABI) 失败 hr=0x%08x", uint32(r1))
		plugin.Close()
		return uintptr(uint32(r1))
	}
	govLog("Run: ProcessEventAsync 已提交（手写 ABI）action=0x%x", uintptr(unsafe.Pointer(action)))
	if action != nil {
		syscall.SyscallN(action.LpVtbl[2], uintptr(unsafe.Pointer(action))) // IUnknown::Release
	}
	govLog("Run: ProcessEventAsync 已提交（plugin 外层 ptr=0x%x），平台将异步调用 IVpnPlugIn", uintptr(unsafe.Pointer(plugin.Outer())))
	livePlugins = append(livePlugins, plugin)
	return 0
}
