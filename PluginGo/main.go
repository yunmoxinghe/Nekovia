//go:build windows && amd64

// PluginGo: Go 实现 UWP VPN 插件的激活入口 PoC（test/gowinrt 试验分支）。
//
// 清单侧把 windows.activatableClass.inProcessServer 的 Path 指向本 DLL，
// 平台 LoadLibrary 后取 DllGetActivationFactory(classID, &factory)：
//   - classID == NekoviaGoWinrt.Vpn.VpnBackgroundTask 时返回一个 Go 实现的
//     IActivationFactory，其 ActivateInstance 产出 Go 实现的 IBackgroundTask；
//   - IBackgroundTask.Run 调用 VpnChannel.ProcessEventAsync(IVpnPlugIn, triggerDetails)，
//     其中 IVpnPlugIn 也是 Go 实现；
//   - 数据面此后可直接在 Go 内读 IVpnPacketBuffer.Buffer()，不经过 C#/P/Invoke。
//
// 本分支刻意使用独立包身份（NekoviaGoWinrt.Experiment / CN=NekoviaGoWinrtTest），
// 与已装 8B8CC4F4.ClashUWP 家族和证书链完全隔离。
package main

/*
#include <stdint.h>
*/
import "C"

import (
	"unsafe"

	syswinrt "github.com/deploymenttheory/go-bindings-win32/bindings/win32/system/winrt"
	"github.com/deploymenttheory/go-bindings-winrt/bindings/runtime/winrt"
)

const (
	classBackgroundTask = "NekoviaGoWinrt.Vpn.VpnBackgroundTask"

	// HRESULT 以负补码常量书写：正十六进制（如 0x80040154）转 int32 会编译期溢出报错。
	ePointer     int32 = -0x7FFFBFFD // 0x80004003 E_POINTER
	eFail        int32 = -0x7FFFBFFB // 0x80004005 E_FAIL
	eClassNotReg int32 = -0x7FFBFEAC // 0x80040154 REGDB_E_CLASSNOTREG
)

// hr 把 int32 HRESULT 摆成 vtable 方法要返回的 uintptr（零扩展 32 位）。
func hr(c int32) uintptr { return uintptr(uint32(c)) }

//export DllGetActivationFactory
func DllGetActivationFactory(classID uintptr, factoryOut uintptr) int32 {
	govLog("DllGetActivationFactory 进入 classID=0x%x factoryOut=0x%x", classID, factoryOut)
	if factoryOut == 0 {
		return int32(ePointer)
	}
	out := (*uintptr)(unsafe.Pointer(factoryOut))
	*out = 0

	name := winrt.HStringToString(syswinrt.HSTRING(classID))
	govLog("DllGetActivationFactory classID=%q", name)
	if name != classBackgroundTask {
		govLog("DllGetActivationFactory 类名不匹配 -> REGDB_E_CLASSNOTREG")
		return int32(eClassNotReg)
	}
	factory, err := newActivationFactory()
	if err != nil {
		govLog("DllGetActivationFactory newActivationFactory 失败: %v", err)
		return int32(eFail)
	}
	// NewImplementation 初始引用计数为 1，直接交给平台（调用方）持有。
	*out = uintptr(factory.Ptr())
	govLog("DllGetActivationFactory 成功返回工厂 ptr=0x%x", *out)
	return 0
}

//export DllCanUnloadNow
func DllCanUnloadNow() int32 {
	// S_FALSE：VPN 插件 DLL 常驻宿主进程，不卸载。
	return 1
}

func main() {}
