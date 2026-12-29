//go:build windows

package launcher

import (
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"syscall"
	"time"
	"unsafe"
)

var (
	procMessageBoxW      = user32.NewProc("MessageBoxW")
	advapi32             = syscall.NewLazyDLL("advapi32.dll")
	procRegOpenKeyExW    = advapi32.NewProc("RegOpenKeyExW")
	procRegQueryValueExW = advapi32.NewProc("RegQueryValueExW")
	procRegCloseKey      = advapi32.NewProc("RegCloseKey")
)

const (
	mbOk             = 0x00000000
	mbIconError      = 0x00000010
	hkeyCurrentUser  = uintptr(0x80000001)
	hkeyLocalMachine = uintptr(0x80000002)
	keyRead          = 0x20019
)

// ShowErrorBox hiện hộp thoại lỗi Win32 để app -H=windowsgui không bao giờ thoát im lặng trên Win 2012 R2.
func ShowErrorBox(title, body string) {
	tPtr, err1 := syscall.UTF16PtrFromString(title)
	bPtr, err2 := syscall.UTF16PtrFromString(body)
	if err1 != nil || err2 != nil {
		return
	}
	_, _, _ = procMessageBoxW.Call(0, uintptr(unsafe.Pointer(bPtr)), uintptr(unsafe.Pointer(tPtr)), mbOk|mbIconError)
}

// WriteStartupError ghi chi tiết lỗi khởi động ra startup_error.log cạnh file exe.
func WriteStartupError(baseDir, msg string) {
	if strings.TrimSpace(baseDir) == "" {
		baseDir = "."
	}
	logPath := filepath.Join(baseDir, "startup_error.log")
	line := fmt.Sprintf("[%s] %s\r\n", time.Now().Format("2006-01-02 15:04:05"), msg)
	f, err := os.OpenFile(logPath, os.O_CREATE|os.O_WRONLY|os.O_APPEND, 0o600)
	if err != nil {
		return
	}
	defer f.Close()
	_, _ = f.WriteString(line)
}

func readRegistryDefaultString(root uintptr, subkey string) string {
	subPtr, err := syscall.UTF16PtrFromString(subkey)
	if err != nil {
		return ""
	}
	var hKey uintptr
	r, _, _ := procRegOpenKeyExW.Call(root, uintptr(unsafe.Pointer(subPtr)), 0, keyRead, uintptr(unsafe.Pointer(&hKey)))
	if r != 0 || hKey == 0 {
		return ""
	}
	defer procRegCloseKey.Call(hKey)

	var buf [512]uint16
	cb := uint32(len(buf) * 2)
	r2, _, _ := procRegQueryValueExW.Call(hKey, 0, 0, 0, uintptr(unsafe.Pointer(&buf[0])), uintptr(unsafe.Pointer(&cb)))
	if r2 != 0 || cb < 2 {
		return ""
	}
	raw := strings.TrimSpace(syscall.UTF16ToString(buf[:cb/2]))
	return strings.Trim(raw, `"`)
}

// FindBrowserFromRegistry tra Windows Registry App Paths (HKCU + HKLM) tìm đường dẫn trình duyệt hiện đại trên VPS.
func FindBrowserFromRegistry(exeName string) string {
	sub := `Software\Microsoft\Windows\CurrentVersion\App Paths\` + exeName
	for _, root := range []uintptr{hkeyCurrentUser, hkeyLocalMachine} {
		p := readRegistryDefaultString(root, sub)
		if p != "" {
			if st, err := os.Stat(p); err == nil && !st.IsDir() {
				return p
			}
		}
	}
	return ""
}
