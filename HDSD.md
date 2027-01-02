# Hướng Dẫn Sử Dụng — MOD X Auto Up SKH v2.7.1 (Native C# QLTK + Pure Rust Win2012R2+)

1. Giải nén toàn bộ gói ZIP ra một thư mục riêng (ví dụ `C:\ModX_AutoSKH\`) — không chạy trực tiếp bên trong WinRAR.
2. Mở **`ModX_HTeam_AutoSKH.exe`** — giao diện quản lý Native C# mở thẳng tức thì (0 trình duyệt, siêu nhẹ RAM), tương thích nguyên bản **Windows Server 2012 R2 → Windows 11**.
3. Thêm danh sách tài khoản (`Ctrl+1`), chọn Profile Farm (`TDLT` / `Đánh thường` / `Up Đệ` / `Vé Map Riêng` / `VPS 1-1`), dán Proxy ở tab **Kho Proxy (`Ctrl+4`)** và nhập API Key Captcha (`antibug.online`) + cấu hình **Bảo trì thông minh** ở tab **Cài đặt VPS (`Ctrl+5`)**.
4. Bấm **▶ Chạy Ẩn (Swarm)** hoặc **▶ Chạy Hiện** (hoặc chuột phải chọn chạy từng acc):
   - **Chạy Hiện (`game\nro-client.exe` Rust 30 FPS):** Mở cửa sổ game thuần Rust Win32 siêu nhẹ (`F2` ẩn/hiện HUD, `F3` tạm dừng/chơi tay, `F4` màn đen, `F5` bảng khu, `F6` cất rương, `F7` bán rác).
   - **Chạy Ẩn (`game\nro-swarm.exe` Rust IOCP):** Treo ngầm 0 cửa sổ (~1 MB/acc), tối ưu cày dàn 100–500 acc trên PC/VPS.
5. **Cập nhật phiên bản mới:** Bấm nút **⬆ Cập nhật** ở góc phải trên cùng QLTK (hoặc chạy trực tiếp `update.exe`). Công cụ tự tải bản mới nhất, thay sạch tệp chương trình và **giữ nguyên 100% thư mục `data/`** (tài khoản, profile, proxy, cài đặt).

## Điểm Mới Nổi Bật v2.7.1
- **Vá triệt để lỗi Super 1 / Super 2 & Circuit Breaker (đăng nhập rồi thoát luôn):** Cập nhật đúng cổng **Super 1 (`dragon11.teamobi.com:14446`)** & **Super 2 (`dragonsuper.teamobi.com:17001`)** kèm tự động sửa `data/servers.json` cũ khi khởi động; vá triệt để race mở tab Hiện/Ẩn và lọc BOM dòng đầu `SwarmDaemon` trên `.NET 4.x`.
- **Bảo trì thông minh đa server:** Tự bắt thông báo đếm ngược bảo trì, chủ động thoát sớm trước `N` phút theo từng server (không đụng acc ở server khác), hỗ trợ **"Đăng nhập khi bảo trì"** tự xếp hàng chờ, dò `-27` Fresh DNS mỗi 20 giây tự đăng nhập lại khi mở server và nút **`[▶ Vào lại ngay]`**.
- **Lõi đánh quái v2.6.4 + Fresh DNS (`1.1.1.1`/`8.8.8.8` UDP:53 + KeepAlive `15s/5s`):** `AutoPacer` FIFO 16 đòn sàn động `415–560ms`, chống KS bám quái sống gần nhất, gỡ né `0ms` khi quái hồi sinh (`cmd=-13`), cầu dao 3 quái `0` dame, và tách riêng luồng **Đánh Thường (Không TĐLT)** chống kick *"Lỗi đa mục tiêu"*.
- **Trình cập nhật `update.exe` thuần Rust Win32:** Hoạt động mượt từ Windows Server 2012 R2 đến Windows 11, bảo toàn tuyệt đối `data/`.

## Khuyến Nghị Chia Dàn & Hỗ Trợ
- Nên chia **100–150 acc / 1 server** cân 3 hành tinh để tối ưu tài nguyên và hạn chế tranh bãi.
- Cần hỗ trợ cài đặt hoặc mua Proxy: nhắn Zalo Admin **0961.916.167** (https://zalo.me/84961916167) · Cổng tải: https://antibug.online.
