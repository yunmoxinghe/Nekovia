//go:build windows && amd64

package main

// gocom.go —— 手写的"原生直调"COM 集合对象（IVectorView`1<HostName> 与
// IVector`1<VpnRoute>）。
//
// ★ 为什么不用绑定库的 NewIVectorViewOfHostName / NewIVectorOfVpnRoute：
//   实机定位（2027-01-01 run）：库把所有 Go vtable 回调（包括集合对象的
//   GetAt/get_Size）序列化到单个 worker goroutine。Connect 回调占住 worker
//   阻塞在 StartWithTrafficFilter 里，平台在 Start 内部从【自己的线程】
//   枚举我们传进去的集合 → 回调派发到 worker → worker 被占 ⇒ 死锁
//   （与 ProcessEventAsync 那次同款，换了载体）。
//   ⇒ 这里的对象用 syscall.NewCallback 直接建 vtable，回调在调用线程
//     原地执行，完全不经过派发 worker。
//
// 槽位来源：Windows.winmd 元数据权威顺序（dnfile 实读，2026-12-31）：
//   IVectorView`1: GetAt(6) get_Size(7) IndexOf(8) GetMany(9)
//   IVector`1:     GetAt(6) get_Size(7) GetView(8) IndexOf(9) SetAt(10)
//                  InsertAt(11) RemoveAt(12) Append(13) RemoveAtEnd(14)
//                  Clear(15) GetMany(16) ReplaceAll(17)
//
// 生命周期：对象一旦创建永不释放（引用计数归零后仍保留内存）——平台在
// Start 期间可能持裸指针，PoC→可用阶段的进程生命周期内泄漏这些小对象
// 是安全的取舍；元素引用同样长期持有。

import (
	"sync/atomic"
	"syscall"
	"unsafe"

	win32 "github.com/deploymenttheory/go-bindings-win32/bindings/runtime/win32"
	vpn "github.com/deploymenttheory/go-bindings-winrt/bindings/winrt/networking/vpn"
)

const (
	hrOK        int32 = 0
	hrEPointer int32 = -0x7FFFBFFF // 0x80004003
	hrENotImpl int32 = -0x7FFFBFFF // 0x80004001
	hrEBounds int32 = -0x7FFFBFF5 // 0x8000000B
	hrENoIface int32 = -0x7FFFBFFE // 0x80004002
	hrEChanged int32 = -0x7FFFBFF4 // 0x8000000C E_CHANGED_STATE
)

var (
	iidIUnknown     = win32.GUID{Data1: 0x00000000, Data2: 0x0000, Data3: 0x0000, Data4: [8]byte{0xc0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46}}
	iidIInspectable = win32.GUID{Data1: 0xaf86e2e0, Data2: 0xb12d, Data3: 0x4c6f, Data4: [8]byte{0x9c, 0x72, 0x8e, 0x8b, 0xea, 0x7f, 0x0e, 0x70}}
)

// hresult：int32 HRESULT 的运行时位保持转换（常量直转会被编译器拒绝）。
func hresult(hr int32) uintptr { return uintptr(uint32(hr)) }

// addRefIUnknown：对元素（平台对象）调 IUnknown::AddRef（slot 1）。
func addRefIUnknown(obj uintptr) uint32 {
	if obj == 0 {
		return 0
	}
	vtbl := *(*[4]uintptr)(unsafe.Pointer(*(*uintptr)(unsafe.Pointer(obj))))
	r, _, _ := syscall.SyscallN(vtbl[1], obj)
	return uint32(r)
}

// ── goVectorView：实现 IVectorView`1<T>（10 槽 vtable）───────────────────

type goVectorView struct {
	vtbl  *[10]uintptr
	ref   int32
	iids  [4]win32.GUID // QI 接受的 IID：[0]=IUnknown [1]=IInspectable [2..3]=pinterface（零值跳过）
	items []uintptr
}

var goVectorViewVtbl = func() *[10]uintptr {
	var v [10]uintptr
	v[0] = syscall.NewCallback(gvQueryInterface)
	v[1] = syscall.NewCallback(gvAddRef)
	v[2] = syscall.NewCallback(gvRelease)
	v[3] = syscall.NewCallback(gvGetIids)
	v[4] = syscall.NewCallback(gvGetRuntimeClassName)
	v[5] = syscall.NewCallback(gvGetTrustLevel)
	v[6] = syscall.NewCallback(gvGetAt)
	v[7] = syscall.NewCallback(gvGetSize)
	v[8] = syscall.NewCallback(gvIndexOf)
	v[9] = syscall.NewCallback(gvGetMany)
	return &v
}()

func newGoVectorView(items []uintptr, iids [4]win32.GUID) *goVectorView {
	return &goVectorView{vtbl: goVectorViewVtbl, ref: 1, iids: iids, items: items}
}

func gvQueryInterface(self *goVectorView, iid *win32.GUID, out *uintptr) uintptr {
	if self == nil || iid == nil || out == nil {
		return hresult(hrEPointer)
	}
	*out = 0
	for _, g := range self.iids {
		if (g != win32.GUID{}) && g == *iid {
			*out = uintptr(unsafe.Pointer(self))
			atomic.AddInt32(&self.ref, 1)
			return hresult(hrOK)
		}
	}
	return hresult(hrENoIface)
}

func gvAddRef(self *goVectorView) uintptr {
	if self == nil {
		return 0
	}
	return uintptr(atomic.AddInt32(&self.ref, 1))
}

func gvRelease(self *goVectorView) uintptr {
	if self == nil {
		return 0
	}
	return uintptr(atomic.AddInt32(&self.ref, -1)) // 归零也不释放（见文件头生命周期说明）
}

func gvGetIids(self *goVectorView, pc *uint32, pids *uintptr) uintptr {
	if pc != nil {
		*pc = 0
	}
	if pids != nil {
		*pids = 0
	}
	return hresult(hrOK)
}

func gvGetRuntimeClassName(self *goVectorView, out *uintptr) uintptr {
	return createRuntimeClassHString("Windows.Foundation.Collections.IVectorView`1<Windows.Networking.HostName>", out)
}

func gvGetTrustLevel(self *goVectorView, out *int32) uintptr {
	if out != nil {
		*out = 0
	}
	return hresult(hrOK)
}

func gvGetAt(self *goVectorView, index uint32, out *uintptr) uintptr {
	if self == nil || out == nil {
		return hresult(hrEPointer)
	}
	if uint64(index) >= uint64(len(self.items)) {
		return hresult(hrEBounds)
	}
	*out = self.items[index]
	addRefIUnknown(self.items[index])
	return hresult(hrOK)
}

func gvGetSize(self *goVectorView, out *uint32) uintptr {
	if self == nil || out == nil {
		return hresult(hrEPointer)
	}
	*out = uint32(len(self.items))
	return hresult(hrOK)
}

func gvIndexOf(self *goVectorView, value uintptr, outIndex *uint32, found *byte) uintptr {
	if self == nil || outIndex == nil || found == nil {
		return hresult(hrEPointer)
	}
	for i, it := range self.items {
		if it == value {
			*outIndex = uint32(i)
			*found = 1
			return hresult(hrOK)
		}
	}
	*outIndex = 0
	*found = 0
	return hresult(hrOK)
}

func gvGetMany(self *goVectorView, start uint32, cap uint32, items *uintptr, fetched *uint32) uintptr {
	if self == nil || fetched == nil {
		return hresult(hrEPointer)
	}
	*fetched = 0
	if uint64(start) > uint64(len(self.items)) {
		return hresult(hrEBounds)
	}
	if items == nil || cap == 0 {
		return hresult(hrOK)
	}
	n := uint32(len(self.items)) - start
	if n > cap {
		n = cap
	}
	for i := uint32(0); i < n; i++ {
		p := self.items[start+i]
		*(*uintptr)(unsafe.Pointer(uintptr(unsafe.Pointer(items)) + uintptr(i)*unsafe.Sizeof(items))) = p
		addRefIUnknown(p)
	}
	*fetched = n
	return hresult(hrOK)
}

// ── goVector：实现 IVector`1<T>（18 槽 vtable）───────────────────────────

type goVector struct {
	vtbl  *[18]uintptr
	ref   int32
	iids  [4]win32.GUID
	items []uintptr
}

var goVectorVtbl = func() *[18]uintptr {
	var v [18]uintptr
	v[0] = syscall.NewCallback(gvecQueryInterface)
	v[1] = syscall.NewCallback(gvecAddRef)
	v[2] = syscall.NewCallback(gvecRelease)
	v[3] = syscall.NewCallback(gvecGetIids)
	v[4] = syscall.NewCallback(gvecGetRuntimeClassName)
	v[5] = syscall.NewCallback(gvecGetTrustLevel)
	v[6] = syscall.NewCallback(gvecGetAt)
	v[7] = syscall.NewCallback(gvecGetSize)
	v[8] = syscall.NewCallback(gvecGetView)
	v[9] = syscall.NewCallback(gvecIndexOf)
	v[10] = syscall.NewCallback(gvecSetAt)
	v[11] = syscall.NewCallback(gvecInsertAt)
	v[12] = syscall.NewCallback(gvecRemoveAt)
	v[13] = syscall.NewCallback(gvecAppend)
	v[14] = syscall.NewCallback(gvecRemoveAtEnd)
	v[15] = syscall.NewCallback(gvecClear)
	v[16] = syscall.NewCallback(gvecGetMany)
	v[17] = syscall.NewCallback(gvecReplaceAll)
	return &v
}()

func newGoVector(items []uintptr, iids [4]win32.GUID) *goVector {
	return &goVector{vtbl: goVectorVtbl, ref: 1, iids: iids, items: items}
}

func gvecQueryInterface(self *goVector, iid *win32.GUID, out *uintptr) uintptr {
	if self == nil || iid == nil || out == nil {
		return hresult(hrEPointer)
	}
	*out = 0
	for _, g := range self.iids {
		if (g != win32.GUID{}) && g == *iid {
			*out = uintptr(unsafe.Pointer(self))
			atomic.AddInt32(&self.ref, 1)
			return hresult(hrOK)
		}
	}
	return hresult(hrENoIface)
}

func gvecAddRef(self *goVector) uintptr {
	if self == nil {
		return 0
	}
	return uintptr(atomic.AddInt32(&self.ref, 1))
}

func gvecRelease(self *goVector) uintptr {
	if self == nil {
		return 0
	}
	return uintptr(atomic.AddInt32(&self.ref, -1))
}

func gvecGetIids(self *goVector, pc *uint32, pids *uintptr) uintptr {
	if pc != nil {
		*pc = 0
	}
	if pids != nil {
		*pids = 0
	}
	return hresult(hrOK)
}

func gvecGetRuntimeClassName(self *goVector, out *uintptr) uintptr {
	return createRuntimeClassHString("Windows.Foundation.Collections.IVector`1<Windows.Networking.Vpn.VpnRoute>", out)
}

// createRuntimeClassHString：IInspectable::GetRuntimeClassName 的出参是
// 调用方拥有的 HSTRING，用 combase.WindowsCreateString 建真串。
var (
	combaseDLL               = syscall.NewLazyDLL("combase.dll")
	procWindowsCreateString  = combaseDLL.NewProc("WindowsCreateString")
	procWindowsDeleteString  = combaseDLL.NewProc("WindowsDeleteString")
	runtimeClassNameUTF16, _ = syscall.UTF16PtrFromString("")
)

func createRuntimeClassHString(name string, out *uintptr) uintptr {
	if out == nil {
		return hresult(hrEPointer)
	}
	*out = 0
	utf16, err := syscall.UTF16PtrFromString(name)
	if err != nil {
		return hresult(hrENotImpl)
	}
	r1, _, _ := procWindowsCreateString.Call(
		uintptr(unsafe.Pointer(utf16)),
		uintptr(uint32(len(name))),
		uintptr(unsafe.Pointer(out)))
	if int32(r1) < 0 {
		*out = 0
		return r1
	}
	return hresult(hrOK)
}

func gvecGetTrustLevel(self *goVector, out *int32) uintptr {
	if out != nil {
		*out = 0
	}
	return hresult(hrOK)
}

func gvecGetAt(self *goVector, index uint32, out *uintptr) uintptr {
	if self == nil || out == nil {
		return hresult(hrEPointer)
	}
	if uint64(index) >= uint64(len(self.items)) {
		return hresult(hrEBounds)
	}
	*out = self.items[index]
	addRefIUnknown(self.items[index])
	return hresult(hrOK)
}

func gvecGetSize(self *goVector, out *uint32) uintptr {
	if self == nil || out == nil {
		return hresult(hrEPointer)
	}
	*out = uint32(len(self.items))
	return hresult(hrOK)
}

// gvecGetView 返回共享同一数据底层的 IVectorView`1<T> 对象。
func gvecGetView(self *goVector, out **goVectorView) uintptr {
	if self == nil || out == nil {
		return hresult(hrEPointer)
	}
	*out = newGoVectorView(self.items, self.iids)
	return hresult(hrOK)
}

func gvecIndexOf(self *goVector, value uintptr, outIndex *uint32, found *byte) uintptr {
	if self == nil || outIndex == nil || found == nil {
		return hresult(hrEPointer)
	}
	for i, it := range self.items {
		if it == value {
			*outIndex = uint32(i)
			*found = 1
			return hresult(hrOK)
		}
	}
	*outIndex = 0
	*found = 0
	return hresult(hrOK)
}

func gvecSetAt(self *goVector, index uint32, value uintptr) uintptr {
	return hresult(hrENotImpl) // 只读集合：Start 阶段平台只读
}

func gvecInsertAt(self *goVector, index uint32, value uintptr) uintptr {
	return hresult(hrENotImpl)
}

func gvecRemoveAt(self *goVector, index uint32) uintptr {
	return hresult(hrENotImpl)
}

func gvecAppend(self *goVector, value uintptr) uintptr {
	return hresult(hrENotImpl)
}

func gvecRemoveAtEnd(self *goVector) uintptr {
	return hresult(hrENotImpl)
}

func gvecClear(self *goVector) uintptr {
	return hresult(hrENotImpl)
}

func gvecGetMany(self *goVector, start uint32, cap uint32, items *uintptr, fetched *uint32) uintptr {
	if self == nil || fetched == nil {
		return hresult(hrEPointer)
	}
	*fetched = 0
	if uint64(start) > uint64(len(self.items)) {
		return hresult(hrEBounds)
	}
	if items == nil || cap == 0 {
		return hresult(hrOK)
	}
	n := uint32(len(self.items)) - start
	if n > cap {
		n = cap
	}
	for i := uint32(0); i < n; i++ {
		p := self.items[start+i]
		*(*uintptr)(unsafe.Pointer(uintptr(unsafe.Pointer(items)) + uintptr(i)*unsafe.Sizeof(items))) = p
		addRefIUnknown(p)
	}
	*fetched = n
	return hresult(hrOK)
}

func gvecReplaceAll(self *goVector, count uint32, items uintptr) uintptr {
	return hresult(hrENotImpl)
}

// ── 面向 connectCore 的便捷构造 ──────────────────────────────────────────

// newHostVectorView 构造传给 StartWithTrafficFilter 的 IVectorView`1<HostName>。
// items 是 *networking.IHostName（我们持有引用，直调集合不归还）。
func newHostVectorView(items []uintptr) *goVectorView {
	// QI 接受：IUnknown / IInspectable / IVectorView<HostName> / IIterable<HostName>
	iids := [4]win32.GUID{iidIUnknown, iidIInspectable, vpn.IID_IVectorViewOfHostName, vpn.IID_IIterableOfHostName}
	return newGoVectorView(items, iids)
}

// newRouteVector 构造传给 SetIpv4InclusionRoutes 的 IVector`1<VpnRoute>。
func newRouteVector(items []uintptr) *goVector {
	// QI 接受：IUnknown / IInspectable / IVector<VpnRoute> / IIterable<VpnRoute>
	iids := [4]win32.GUID{iidIUnknown, iidIInspectable, vpn.IID_IVectorOfVpnRoute, vpn.IID_IIterableOfVpnRoute}
	return newGoVector(items, iids)
}
