//go:build windows && amd64

package main

// govpn 试验日志：直接追加写试验包自己的 LocalState（当前进程就在该包容器内，
// 全路径可写）。若本地写失败则回退到进程临时目录，绝不 panic —— 日志只是观察手段，
// 不能反过来弄死插件宿主。

import (
	"fmt"
	"os"
	"sync"
	"time"
)

// 试验包家族名固定，便于从宿主进程内直写 LocalState。
const govpnLogPath = `C:\Users\gold\AppData\Local\Packages\NekoviaGoWinrt.Experiment_j2tdv00xtnfcr\LocalState\govpn.log`

var (
	govLogMu   sync.Mutex
	govLogFile *os.File
	govLogPath string // 实际落盘路径（含回退）
)

func govLog(format string, args ...any) {
	govLogMu.Lock()
	defer govLogMu.Unlock()
	if govLogFile == nil {
		if f, err := os.OpenFile(govpnLogPath, os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644); err == nil {
			govLogFile = f
			govLogPath = govpnLogPath
		} else if f, err2 := os.CreateTemp("", "govpn-*.log"); err2 == nil {
			govLogFile = f
			govLogPath = f.Name()
		} else {
			return // 连临时目录都写不进：静默放弃，不影响插件功能
		}
	}
	fmt.Fprintf(govLogFile, "%s %s\n", time.Now().Format("2006-01-02 15:04:05.000"), fmt.Sprintf(format, args...))
}
