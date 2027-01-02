# MOD X · H TEAM — Auto Up Set Kích Hoạt (SKH) v2.7.1 (Native C# QLTK + Pure Rust Win2012R2+)

Công cụ quản lý đa tài khoản & tự động farm 14 bộ Set Kích Hoạt (SKH) + đồ Sao cho Ngọc Rồng Online, xây dựng 100% Clean-Room trên kiến trúc **Native C# WinForms QLTK (~320 KB, 0 trình duyệt)** + **Rust 1.77.2 Tokio IOCP (`nro-swarm.exe`)** + **Client Thuần Rust 30 FPS (`nro-client.exe`)** + **Trình cập nhật tự động thuần Rust (`update.exe`)** — tương thích nguyên bản **Windows Server 2012 R2 → Windows 11**.

## Điểm Nổi Bật v2.7.1
- **Vá Triệt Để Lỗi Super 1 / Super 2 & Treo/Thoát Khi Mở Tab (Circuit Breaker 5 lần/10p):**
  - Sửa đúng địa chỉ máy chủ chính thức **Super 1 (`dragon11.teamobi.com:14446`)** & **Super 2 (`dragonsuper.teamobi.com:17001`)** và tự động vá `data/servers.json` cũ (`sv8/9/13/14/15/super1/2`) ngay khi mở QLTK mà giữ nguyên 100% tài khoản/proxy.
  - Khóa triệt để race điều kiện `DesiredRun`/`Launching` lúc mở tab Hiện & Ẩn (chấm dứt tình trạng vừa đăng nhập đã tự thoát -> Circuit Breaker), lọc UTF-8 BOM ở dòng đầu `SwarmDaemon` trên `.NET 4.x`, hiển thị rõ log lỗi daemon và chặn `HubBridge` cũ reconnect đè tab mới.
- **QLTK Native C# WinForms Siêu Nhẹ RAM (~334 KB, 0 WebView / 0 trình duyệt):** Khởi chạy tức thời, hỗ trợ phím tắt `Ctrl+1..6`, khay hệ thống (Tray), ẩn tên Livestream và giải mã 100% file `data/.vault.key` + `accounts.json` từ bản cũ không mất dữ liệu.
- **Bảo Trì Thông Minh Đa Server (Kiểu Mod PC / Up Zin):** Tự bắt đếm ngược bảo trì (`giờ/phút/giây`) từ thông báo server (lọc sạch chat người chơi & bảo trì ký gửi/nạp thẻ), chủ động thoát sớm trước `N` phút theo **từng máy chủ riêng biệt** (SV7 bảo trì không làm gián đoạn acc ở Super 3), nhớ chính xác danh sách acc đang chạy (cả chạy tay từng acc lẫn Auto Xoay Vòng), hỗ trợ **"Đăng nhập khi bảo trì"** tự xếp hàng chờ và tự dò gói `-27` Fresh DNS mỗi 20 giây để đăng nhập lại tự động ngay khi server mở (kèm nút `[▶ Vào lại ngay]`).
- **Lõi Đánh Quái Mới v2.6.4 + Fresh DNS (`1.1.1.1` / `8.8.8.8` UDP:53 + KeepAlive `15s/5s`):**
  - Tự giải quyết triệt để đổi IP máy chủ luân phiên (Super 3...) trên cả Direct, SOCKS5 (`ATYP=0x01` IPv4) và HTTP `CONNECT`.
  - `AutoPacer` hàng đợi FIFO 16 đòn sàn động `415–560ms` + nhớ tường 60 giây chống nuốt đòn trên proxy ping cao.
  - Chống KS v2.6.4 bám quái sống gần nhất, rút né tạm từ `10s → 3.5s` và gỡ né `0ms` ngay khi quái hồi sinh (`cmd=-13`), thêm cầu dao 3 quái `0` dame nghỉ `3.5s` + đổi khu.
  - Song hành **Đánh Thường (Không TĐLT)** mượt như Có TĐLT: khóa đúng 1 `mobId` trong `cmd 54` (triệt tiêu kick *"Lỗi đa mục tiêu"*), tách bước di chuyển (`96px/160ms`) và tách nhịp đổi chiêu (`>=415ms`) khỏi đòn đánh.
- **Tự Động Cập Nhật 1 Click (`update.exe` Thuần Rust Win32):** Kiểm tra bản mới từ `antibug.online` / GitHub Releases ngay trên thanh tiêu đề QLTK, tự thay toàn bộ EXE kể cả QLTK đang mở và **bảo toàn cứng 100% thư mục `data/`**.

## Build Từ Mã Nguồn
```bat
build.bat
pack_release.bat
```

## Hỗ Trợ & Cộng Đồng
- Cổng tải chính thức: https://antibug.online
- Zalo Admin hỗ trợ cài đặt & Proxy: **0961.916.167** (https://zalo.me/84961916167)
- Nhóm Zalo báo rơi SKH: https://zalo.me/g/ihzv8dibfgdh1zb3z2mj
