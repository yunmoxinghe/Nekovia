//go:build windows && amd64

package main

import (
	"syscall"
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
		details.Release()
		return hr(eFail)
	}
	govLog("Run: newVpnPlugin 完成 plugin 外层 ptr=0x%x", uintptr(unsafe.Pointer(plugin.Outer())))
	statics, err := vpn.VpnChannelStatics()
	if err != nil {
		govLog("Run: VpnChannelStatics 失败: %v", err)
		plugin.Close()
		details.Release()
		return hr(eFail)
	}
	govLog("Run: VpnChannelStatics 完成")

	// ★★ 关键架构事实（实机二分定位得出）：
	//   go-bindings-winrt 把【所有】Go vtable 回调序列化到单个 worker goroutine
	//   （inspectable.go: inspectableWorker，dispatchInspectable 只对 worker 自己
	//   锁定线程上的嵌套重入做 inline）。若在 Run 回调内同步调 ProcessEventAsync，
	//   该调用阻塞到平台"用完插件"为止，而平台处理连接时要从【自己的线程】回调
	//   IVpnPlugIn.Connect —— 回调被派发到 worker，worker 正被 Run 占着 ⇒ 死锁。
	//   实测表现：日志停在 "VpnChannelStatics 完成"，Connect 永不到来，
	//   ConnectProfileAsync 45s 不返回。
	//   ⇒ 修法：Run 立即返回（worker 释放），ProcessEventAsync 交给独立
	//     goroutine；后续 Connect/Encapsulate/Decapsulate 回调由空闲 worker 执行。
	//
	// ABI 订正（cswinrt 生成 Windows.winmd 投影证实）：slot 6 = void
	// ProcessEventAsync(this, plugin, event) —— 3 参、无返回值。上一版
	// 按第 4 参 retval 手写反而多余（x64 调用约定下多余寄存器实参无害）。
	livePlugins = append(livePlugins, plugin)
	govLog("Run: ProcessEventAsync 交给独立 goroutine（worker 立即释放），Run 返回")
	go func() {
		r1, _, _ := syscall.SyscallN(statics.LpVtbl[6],
			uintptr(unsafe.Pointer(statics)),
			uintptr(unsafe.Pointer(plugin.Outer())),
			uintptr(unsafe.Pointer(details)))
		govLog("Run: ProcessEventAsync(goroutine) 返回 hr=0x%08x", uint32(r1))
		// 这两个引用由 Run 取得、所有权移交本 goroutine，用完即放。
		details.Release()
		statics.Release()
		// plugin 保留在 livePlugins，进程生命周期内不释放（平台随时可能引用）。
	}()
	return 0
}
