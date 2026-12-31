//go:build windows && amd64

package main

import (
	"unsafe"

	win32 "github.com/deploymenttheory/go-bindings-win32/bindings/runtime/win32"
	"github.com/deploymenttheory/go-bindings-winrt/bindings/runtime/winrt"
)

// IActivationFactory: 00000035-0000-0000-C000-000000000046
// vtable slot 6 = ActivateInstance(IInspectable **instance)
//
// ★ 实测订正：ActivateInstance 只有 1 个参数（out instance），没有 className——
//   类名只出现在 DllGetActivationFactory(classID, &factory) 那一层。
//   上一版按 args[0]=className、args[1]=instance 建模，len(args)<2 恒成立，
//   早退返回 E_POINTER 且不打日志，表现为「ActivateInstance 进入 之后戛然而止」。
var iidIActivationFactory = win32.GUID{
	Data1: 0x00000035, Data2: 0x0000, Data3: 0x0000,
	Data4: [8]byte{0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46},
}

func newActivationFactory() (*winrt.Implementation, error) {
	return winrt.NewImplementation(
		classBackgroundTask,
		winrt.Interface{
			IID:     iidIActivationFactory,
			Methods: []winrt.Method{activateInstance},
		},
	)
}

// args[0] = IInspectable **instance（调用方持有新引用）
func activateInstance(args []uintptr) uintptr {
	govLog("IActivationFactory.ActivateInstance 进入 args=%v", args)
	if len(args) < 1 || args[0] == 0 {
		govLog("ActivateInstance: instance 出参指针为空 -> E_POINTER")
		return hr(ePointer)
	}
	out := (*uintptr)(unsafe.Pointer(args[0]))
	*out = 0

	task, err := newBackgroundTask()
	if err != nil {
		govLog("ActivateInstance newBackgroundTask 失败: %v", err)
		return hr(eFail)
	}
	*out = uintptr(task.Ptr())
	govLog("ActivateInstance 成功返回 IBackgroundTask ptr=0x%x", *out)
	return 0
}
