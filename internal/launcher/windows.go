//go:build windows

package launcher

import (
	"bytes"
	"encoding/json"
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
	"syscall"
	"unsafe"

	"hteam/modx-autoskh/internal/model"
)

var (
	kernel32                  = syscall.NewLazyDLL("kernel32.dll")
	procCreateMutexW          = kernel32.NewProc("CreateMutexW")
	psapi                     = syscall.NewLazyDLL("psapi.dll")
	procGetProcessMemoryInfo  = psapi.NewProc("GetProcessMemoryInfo")
	procEmptyWorkingSet       = psapi.NewProc("EmptyWorkingSet")
	user32                    = syscall.NewLazyDLL("user32.dll")
	procEnumWindows           = user32.NewProc("EnumWindows")
	procGetWindowThreadProcID = user32.NewProc("GetWindowThreadProcessId")
	procIsWindowVisible       = user32.NewProc("IsWindowVisible")
	procGetWindowTextW        = user32.NewProc("GetWindowTextW")
	procGetClassNameW         = user32.NewProc("GetClassNameW")
	procSetWindowTextW        = user32.NewProc("SetWindowTextW")
	procMoveWindow            = user32.NewProc("MoveWindow")
	procGetWindowRect         = user32.NewProc("GetWindowRect")
	procSetForegroundWindow   = user32.NewProc("SetForegroundWindow")
	procShowWindow            = user32.NewProc("ShowWindow")
	procSystemParametersInfoW = user32.NewProc("SystemParametersInfoW")
	procIsHungAppWindow       = user32.NewProc("IsHungAppWindow")
	procPostMessageW          = user32.NewProc("PostMessageW")
	procDestroyIcon           = user32.NewProc("DestroyIcon")
)

const (
	swRestore               = 9
	spiGetWorkArea          = 0x0030
	wmClose                 = 0x0010
	processQueryLimitedInfo = 0x1000
	processQueryInformation = 0x0400
	processVMRead           = 0x0010
	processSetQuota         = 0x0100
	processTerminate        = 0x0001
	errorAlreadyExists      = 183
)

type rect struct {
	Left, Top, Right, Bottom int32
}

type processMemoryCounters struct {
	CB                         uint32
	PageFaultCount             uint32
	PeakWorkingSetSize         uintptr
	WorkingSetSize             uintptr
	QuotaPeakPagedPoolUsage    uintptr
	QuotaPagedPoolUsage        uintptr
	QuotaPeakNonPagedPoolUsage uintptr
	QuotaNonPagedPoolUsage     uintptr
	PagefileUsage              uintptr
	PeakPagefileUsage          uintptr
}

// LaunchSpec tham số đầy đủ để khởi chạy 1 tab game sạch.
type LaunchSpec struct {
	GameExePath  string
	RuntimeDir   string
	Account      model.Account
	Server       model.ServerConfig
	Profile      model.FarmProfile
	ProxyStr     string // "home" hoặc "host:port:user:pass"
	ProxyType    string // "http" | "socks5"
	SocketPort   int
	WindowWidth  int
	WindowHeight int
	Headless     bool
	PrivacyMode  bool
	DisplayAlias string
	TitlePrefix  string
}

// LaunchResult thông tin tiến trình vừa mở.
type LaunchResult struct {
	PID   int
	HWND  uintptr
	Title string
}

// AcquireSingleInstance giữ mutex đặt tên để tránh mở trùng 2 bản QLTK đụng cổng.
func AcquireSingleInstance(name string) (uintptr, bool) {
	p, err := syscall.UTF16PtrFromString(name)
	if err != nil {
		return 0, true
	}
	h, _, lastErr := procCreateMutexW.Call(0, 0, uintptr(unsafe.Pointer(p)))
	if h == 0 {
		return 0, true
	}
	if errno, ok := lastErr.(syscall.Errno); ok && errno == errorAlreadyExists {
		_ = syscall.CloseHandle(syscall.Handle(h))
		return 0, false
	}
	return h, true
}

// ReleaseSingleInstance giải phóng mutex khi thoát hoàn toàn.
func ReleaseSingleInstance(h uintptr) {
	if h != 0 {
		_ = syscall.CloseHandle(syscall.Handle(h))
	}
}

// OpenAppWindow mở giao diện QLTK dạng cửa sổ app gọn gàng (Edge/Chrome/Cốc Cốc/Brave --app, Firefox, hoặc fallback Win 2012 R2).
func OpenAppWindow(url string) {
	pf := os.Getenv("ProgramFiles")
	pf86 := os.Getenv("ProgramFiles(x86)")
	localApp := os.Getenv("LOCALAPPDATA")

	type browserCand struct {
		path    string
		appMode bool
	}
	candidates := []browserCand{
		{FindBrowserFromRegistry("msedge.exe"), true},
		{FindBrowserFromRegistry("chrome.exe"), true},
		{FindBrowserFromRegistry("browser.exe"), true},
		{FindBrowserFromRegistry("brave.exe"), true},
		{filepath.Join(pf86, "Microsoft", "Edge", "Application", "msedge.exe"), true},
		{filepath.Join(pf, "Microsoft", "Edge", "Application", "msedge.exe"), true},
		{filepath.Join(pf, "Google", "Chrome", "Application", "chrome.exe"), true},
		{filepath.Join(pf86, "Google", "Chrome", "Application", "chrome.exe"), true},
		{filepath.Join(localApp, "Google", "Chrome", "Application", "chrome.exe"), true},
		{filepath.Join(localApp, "CocCoc", "Browser", "Application", "browser.exe"), true},
		{filepath.Join(pf86, "CocCoc", "Browser", "Application", "browser.exe"), true},
		{filepath.Join(pf, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"), true},
		{filepath.Join(localApp, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"), true},
		{FindBrowserFromRegistry("firefox.exe"), false},
		{filepath.Join(pf, "Mozilla Firefox", "firefox.exe"), false},
		{filepath.Join(pf86, "Mozilla Firefox", "firefox.exe"), false},
	}
	seen := make(map[string]bool, len(candidates))
	for _, c := range candidates {
		exe := strings.TrimSpace(c.path)
		if exe == "" {
			continue
		}
		key := strings.ToLower(exe)
		if seen[key] {
			continue
		}
		seen[key] = true
		if st, err := os.Stat(exe); err == nil && !st.IsDir() {
			var cmd *exec.Cmd
			if c.appMode {
				cmd = exec.Command(exe,
					"--app="+url,
					"--window-size=1360,840",
					"--disable-extensions",
				)
			} else {
				cmd = exec.Command(exe, url)
			}
			if err := cmd.Start(); err == nil {
				go func() { _ = cmd.Wait() }()
				return
			}
		}
	}
	// Fallback cho VPS Win Server 2012 R2 không có Edge/Chrome/Firefox
	cmd := exec.Command("rundll32.exe", "url.dll,FileProtocolHandler", url)
	if err := cmd.Start(); err == nil {
		go func() { _ = cmd.Wait() }()
	}
}

// FormatProxyURI chuẩn hóa proxy từ QLTK sang URI chuẩn ModProxy / Rust Swarm.
func FormatProxyURI(raw, proxyType string) string {
	s := strings.TrimSpace(raw)
	if s == "" || strings.EqualFold(s, "home") || strings.EqualFold(s, "direct") {
		return ""
	}
	if strings.Contains(s, "://") {
		return s
	}
	scheme := strings.ToLower(strings.TrimSpace(proxyType))
	if scheme != "socks5" {
		scheme = "http"
	}
	parts := strings.Split(s, ":")
	if len(parts) == 2 {
		return fmt.Sprintf("%s://%s:%s", scheme, parts[0], parts[1])
	}
	if len(parts) >= 4 {
		pass := strings.Join(parts[3:], ":")
		return fmt.Sprintf("%s://%s:%s@%s:%s", scheme, parts[2], pass, parts[0], parts[1])
	}
	return s
}

// StartGame ghi profile JSON riêng của acc rồi mở game\nro-client.exe thuần Rust 30 FPS (--stdin-launch, 0 lộ pass CLI).
func StartGame(spec LaunchSpec) (LaunchResult, error) {
	exePath := spec.GameExePath
	if !filepath.IsAbs(exePath) {
		resolved := ""
		if wd, err := os.Getwd(); err == nil {
			cand := filepath.Join(wd, exePath)
			if _, err2 := os.Stat(cand); err2 == nil {
				resolved = cand
			}
		}
		if resolved == "" {
			if selfExe, err := os.Executable(); err == nil {
				cand := filepath.Join(filepath.Dir(selfExe), exePath)
				if _, err2 := os.Stat(cand); err2 == nil {
					resolved = cand
				}
			}
		}
		if resolved != "" {
			exePath = resolved
		} else if wd, err := os.Getwd(); err == nil {
			exePath = filepath.Join(wd, exePath)
		}
	}
	if _, err := os.Stat(exePath); err != nil {
		// Fallback an toàn về game\nro-client.exe nếu cấu hình cũ còn trỏ tới Dragonboy/NroClient250 đã bỏ
		fallback := ""
		if wd, wErr := os.Getwd(); wErr == nil {
			cand := filepath.Join(wd, "game", "nro-client.exe")
			if _, e2 := os.Stat(cand); e2 == nil {
				fallback = cand
			}
		}
		if fallback == "" {
			if selfExe, sErr := os.Executable(); sErr == nil {
				cand := filepath.Join(filepath.Dir(selfExe), "game", "nro-client.exe")
				if _, e2 := os.Stat(cand); e2 == nil {
					fallback = cand
				}
			}
		}
		if fallback != "" {
			exePath = fallback
		} else {
			return LaunchResult{}, fmt.Errorf("không tìm thấy file game: %s", exePath)
		}
	}

	profilePath := filepath.Join(spec.RuntimeDir, fmt.Sprintf("profile_%s.json", sanitizeFile(spec.Account.ID)))
	if b, err := json.Marshal(spec.Profile); err == nil {
		_ = os.WriteFile(profilePath, b, 0o600)
	}

	zoneMode := spec.Account.ZoneMode
	if zoneMode == "" || zoneMode == "profile" {
		zoneMode = spec.Profile.ZoneStrategy
	}
	zoneID := spec.Account.ZoneID
	if spec.Account.ZoneMode == "" || spec.Account.ZoneMode == "profile" {
		zoneID = spec.Profile.FixedZoneID
	}

	titleName := spec.Account.Username
	if spec.PrivacyMode {
		if strings.TrimSpace(spec.DisplayAlias) != "" {
			titleName = spec.DisplayAlias
		} else {
			titleName = "Acc ***"
		}
	}
	pfx := strings.TrimSpace(spec.TitlePrefix)
	if pfx == "" {
		pfx = "SKH"
	}
	title := fmt.Sprintf("%s | %s | %s", pfx, titleName, spec.Server.Name)

	ecoMode := "full"
	if spec.Headless || spec.Profile.BlackScreenVPS {
		ecoMode = "blackout"
	}
	fps := spec.Profile.TargetFPS
	if fps < 10 || fps > 60 {
		fps = 15
	}
	spd := spec.Profile.GameSpeed
	if spd < 1.0 || spd > 4.0 {
		spd = 1.0
	}

	payload, err := json.Marshal(map[string]interface{}{
		"accountId":   spec.Account.ID,
		"username":    spec.Account.Username,
		"password":    spec.Account.Password,
		"customHost":  spec.Server.Host,
		"customPort":  spec.Server.Port,
		"proxy":       FormatProxyURI(spec.ProxyStr, spec.ProxyType),
		"ipcPort":     spec.SocketPort,
		"windowTitle": title,
		"hidden":      spec.Headless,
		"ecoMode":     ecoMode,
		"speed":       spd,
		"fps":         fps,
		"maskCred":    spec.PrivacyMode,
		"autoRelog":   true,
		"extra": map[string]string{
			"customIpc":   "1",
			"profileFile": profilePath,
			"mapId":       strconv.Itoa(spec.Account.MapID),
			"zoneMode":    zoneMode,
			"zoneId":      strconv.Itoa(zoneID),
			"cx":          strconv.Itoa(spec.Account.CoordX),
			"cy":          strconv.Itoa(spec.Account.CoordY),
			"titleExpiry": strconv.FormatInt(spec.Account.TitleExpiryMs, 10),
		},
	})
	if err != nil {
		return LaunchResult{}, fmt.Errorf("lỗi đóng gói launch JSON: %w", err)
	}

	winW := spec.WindowWidth
	winH := spec.WindowHeight
	if winW < 240 {
		winW = 380
	}
	if winH < 160 {
		winH = 240
	}

	args := []string{
		"--stdin-launch",
		"--size", fmt.Sprintf("%dx%d", winW, winH),
	}
	if spec.Headless {
		args = append(args, "--hidden")
	}

	cmd := exec.Command(exePath, args...)
	cmd.Dir = filepath.Dir(exePath)
	cmd.Stdin = bytes.NewReader(append(payload, '\n'))
	if spec.Headless {
		cmd.SysProcAttr = &syscall.SysProcAttr{HideWindow: true}
	}
	if err := cmd.Start(); err != nil {
		return LaunchResult{}, fmt.Errorf("lỗi mở game: %w", err)
	}
	pid := cmd.Process.Pid
	go func() {
		_ = cmd.Wait()
	}()

	if spec.Headless {
		return LaunchResult{PID: pid, HWND: 0, Title: title}, nil
	}
	hwnd := FindMainWindowByPID(pid)
	if hwnd != 0 {
		SetWindowTitle(hwnd, title)
	}
	return LaunchResult{PID: pid, HWND: hwnd, Title: title}, nil
}

// IsProcessAlive kiểm tra PID còn đang sống hay đã thoát (tương thích Win 7 / Win 2012 R2 -> Win 11).
func IsProcessAlive(pid int) bool {
	if pid <= 0 {
		return false
	}
	h, err := syscall.OpenProcess(processQueryLimitedInfo, false, uint32(pid))
	if err != nil {
		return false
	}
	defer syscall.CloseHandle(h)
	var code uint32
	if err := syscall.GetExitCodeProcess(h, &code); err != nil {
		return false
	}
	return code == 259 // STILL_ACTIVE
}

// GetProcessMemoryMB đọc WorkingSet RAM thật (MB) của 1 tiến trình game qua psapi.dll (chuẩn Win 2012 R2+).
func GetProcessMemoryMB(pid int) int {
	if pid <= 0 {
		return 0
	}
	h, err := syscall.OpenProcess(processQueryInformation|processVMRead, false, uint32(pid))
	if err != nil {
		h, err = syscall.OpenProcess(processQueryLimitedInfo, false, uint32(pid))
		if err != nil {
			return 0
		}
	}
	defer syscall.CloseHandle(h)
	var pmc processMemoryCounters
	pmc.CB = uint32(unsafe.Sizeof(pmc))
	r, _, _ := procGetProcessMemoryInfo.Call(uintptr(h), uintptr(unsafe.Pointer(&pmc)), uintptr(pmc.CB))
	if r == 0 {
		return 0
	}
	return int(pmc.WorkingSetSize / (1024 * 1024))
}

// TrimProcessWorkingSet gọi EmptyWorkingSet (psapi.dll) thu gọn phần RAM rảnh của tab game.
func TrimProcessWorkingSet(pid int) {
	if pid <= 0 {
		return
	}
	h, err := syscall.OpenProcess(processQueryInformation|processSetQuota, false, uint32(pid))
	if err != nil {
		return
	}
	defer syscall.CloseHandle(h)
	_, _, _ = procEmptyWorkingSet.Call(uintptr(h))
}

// KillProcess diệt tiến trình game an toàn.
func KillProcess(pid int) error {
	if pid <= 0 {
		return nil
	}
	h, err := syscall.OpenProcess(processTerminate, false, uint32(pid))
	if err != nil {
		return nil
	}
	defer syscall.CloseHandle(h)
	return syscall.TerminateProcess(h, 1)
}

func sanitizeFile(s string) string {
	var b strings.Builder
	for _, r := range s {
		if (r >= 'a' && r <= 'z') || (r >= 'A' && r <= 'Z') || (r >= '0' && r <= '9') || r == '_' || r == '-' {
			b.WriteRune(r)
		} else {
			b.WriteByte('_')
		}
	}
	return b.String()
}
