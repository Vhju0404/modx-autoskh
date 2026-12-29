package main

import (
	"bytes"
	"embed"
	"encoding/json"
	"flag"
	"fmt"
	"io/fs"
	"log"
	"net"
	"net/http"
	"os"
	"os/signal"
	"path/filepath"
	"strings"
	"syscall"
	"time"

	"hteam/modx-autoskh/internal/launcher"
	"hteam/modx-autoskh/internal/store"
)

//go:embed all:frontend
var frontendAssets embed.FS

//go:embed build/windows/icon.ico
var appIconBytes []byte

func stripUTF8BOM(b []byte) []byte {
	return bytes.TrimPrefix(b, []byte{0xEF, 0xBB, 0xBF})
}

func readSavedUIPort(dataDir string) int {
	if b, err := os.ReadFile(filepath.Join(dataDir, "runtime", "ui_port.txt")); err == nil {
		var runtimePort int
		if _, err2 := fmt.Sscanf(strings.TrimSpace(string(stripUTF8BOM(b))), "%d", &runtimePort); err2 == nil && runtimePort >= 1024 && runtimePort <= 65535 {
			return runtimePort
		}
	}
	b, err := os.ReadFile(filepath.Join(dataDir, "settings.json"))
	if err != nil {
		return 20269
	}
	var partial struct {
		UIPort int `json:"ui_port"`
	}
	if err := json.Unmarshal(stripUTF8BOM(b), &partial); err == nil && partial.UIPort >= 1024 && partial.UIPort <= 65535 {
		return partial.UIPort
	}
	return 20269
}

func fatalStartup(baseDir string, noTray bool, msg string) {
	launcher.WriteStartupError(baseDir, msg)
	fmt.Fprintf(os.Stderr, "[AutoSKH] %s\n", msg)
	if !noTray {
		launcher.ShowErrorBox("MOD X · Auto SKH — Lỗi Khởi Động", msg+"\n\nXem chi tiết tại startup_error.log cạnh file exe.")
	}
	os.Exit(1)
}

func main() {
	dataDirFlag := flag.String("data-dir", "", "Thư mục lưu dữ liệu (mặc định: ./data cạnh file exe)")
	noBrowser := flag.Bool("no-browser", false, "Không tự mở trình duyệt Web QLTK")
	noTray := flag.Bool("no-tray", false, "Chạy chế độ dịch vụ không mở khay hệ thống (dùng cho test)")
	uiPortFlag := flag.Int("ui-port", 0, "Ghi đè cổng Web UI")
	socketPortFlag := flag.Int("socket-port", 0, "Ghi đè cổng Socket Hub")
	minimizedFlag := flag.Bool("minimized", false, "Khởi động ẩn xuống khay hệ thống")
	trayFlag := flag.Bool("tray", false, "Khởi động ẩn xuống khay hệ thống")
	flag.Parse()

	minimized := *minimizedFlag || *trayFlag
	baseDir := resolveBaseDir()
	dataDir := strings.TrimSpace(*dataDirFlag)
	if dataDir == "" {
		dataDir = filepath.Join(baseDir, "data")
	}

	preferredPort := readSavedUIPort(dataDir)
	if *uiPortFlag >= 1024 && *uiPortFlag <= 65535 {
		preferredPort = *uiPortFlag
	}

	// Single-Instance Mutex (bỏ qua khi chạy --no-tray test cô lập)
	if !*noTray {
		hMutex, acquired := launcher.AcquireSingleInstance("Local\\ModXHTeamAutoSKH_Instance")
		if !acquired {
			if !minimized && !*noBrowser {
				launcher.OpenAppWindow(fmt.Sprintf("http://127.0.0.1:%d", preferredPort))
			}
			return
		}
		defer launcher.ReleaseSingleInstance(hMutex)
	}

	app := NewApp()
	if err := app.startup(dataDir, *socketPortFlag); err != nil {
		fatalStartup(baseDir, *noTray, fmt.Sprintf("Không thể khởi tạo dữ liệu/Socket: %v", err))
	}

	iconPath := filepath.Join(app.store.RuntimeDir(), "app.ico")
	if len(appIconBytes) > 0 {
		_ = os.WriteFile(iconPath, appIconBytes, 0o600)
	}

	subFS, err := fs.Sub(frontendAssets, "frontend")
	if err != nil {
		app.shutdown()
		fatalStartup(baseDir, *noTray, fmt.Sprintf("Lỗi nạp tài nguyên giao diện: %v", err))
	}

	uiPort := app.store.GetSettings().UIPort
	if *uiPortFlag >= 1024 && *uiPortFlag <= 65535 {
		uiPort = *uiPortFlag
	}
	if uiPort < 1024 || uiPort > 65535 {
		uiPort = 20269
	}

	var ln net.Listener
	actualPort := uiPort
	for p := uiPort; p <= uiPort+20; p++ {
		l, lerr := net.Listen("tcp", fmt.Sprintf("127.0.0.1:%d", p))
		if lerr == nil {
			ln = l
			actualPort = p
			break
		}
	}
	if ln == nil {
		app.shutdown()
		fatalStartup(baseDir, *noTray, fmt.Sprintf("Không thể mở cổng Web UI quanh 127.0.0.1:%d (tất cả cổng bận)", uiPort))
	}
	app.SetActiveUIPort(actualPort)
	uiPortFile := filepath.Join(app.store.RuntimeDir(), "ui_port.txt")
	_ = os.WriteFile(uiPortFile, []byte(fmt.Sprintf("%d", actualPort)), 0o600)
	defer os.Remove(uiPortFile)
	uiURL := fmt.Sprintf("http://127.0.0.1:%d", actualPort)

	httpSrv := &http.Server{
		Handler:           app.HTTPHandler(subFS, appIconBytes),
		ReadHeaderTimeout: 10 * time.Second,
	}
	go func() {
		if err := httpSrv.Serve(ln); err != nil && err != http.ErrServerClosed {
			log.Printf("HTTP UI server dừng: %v", err)
		}
	}()

	sigCh := make(chan os.Signal, 1)
	signal.Notify(sigCh, os.Interrupt, syscall.SIGTERM)

	if *noTray {
		fmt.Printf("AUTOSKH_READY url=%s\n", uiURL)
		<-sigCh
		_ = httpSrv.Close()
		app.shutdown()
		return
	}

	go func() {
		<-sigCh
		launcher.RequestTrayQuit()
	}()

	if !minimized && !*noBrowser {
		go func() {
			time.Sleep(220 * time.Millisecond)
			launcher.OpenAppWindow(uiURL)
		}()
	}

	launcher.RunTrayLoop(launcher.TrayCallbacks{
		Tooltip:     store.TrayTooltipText(actualPort),
		OpenUILabel: store.TrayOpenLabel(),
		IconPath:    iconPath,
		OnOpenUI:    func() { launcher.OpenAppWindow(uiURL) },
		OnStopAll:   func() { app.StopAllTabs() },
		OnQuit: func() {
			_ = httpSrv.Close()
			app.shutdown()
		},
	})
}
