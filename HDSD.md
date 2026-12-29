# Hướng Dẫn Sử Dụng — MOD X Auto Up SKH v2.6.1 (Thuần Rust + Win Server 2012 R2)

1. Giải nén toàn bộ gói ZIP ra một thư mục riêng (ví dụ `C:\ModX_AutoSKH\`) — không chạy trực tiếp bên trong WinRAR.
2. Mở `ModX_HTeam_AutoSKH.exe` — bảng điều khiển QLTK tự mở tại `http://127.0.0.1:20269` (Socket nội bộ `127.0.0.1:20268`).
   - Hỗ trợ đầy đủ từ **Windows Server 2012 R2, Windows 7/8/10 đến Windows 11** (tích hợp sẵn Root CA Mozilla cho HTTPS Captcha/Telegram và tự tìm trình duyệt Chrome/Edge/Cốc Cốc/Brave/Firefox).
3. Thêm danh sách tài khoản, chọn Profile Farm (TDLT / Đánh thường / Up Đệ / Vé Map Riêng), dán Proxy (nếu dùng nhiều acc) và API Key Captcha (`antibug.online`) ở tab Cài Đặt.
4. Bấm **▶ Bật Auto Xoay Vòng** hoặc **▶ Chạy** rồi chọn:
   - **1. 👁 Chạy hiện tab (Rust 30 FPS):** Mở cửa sổ game thuần Rust Win32 DIB siêu nhẹ (0 .NET, 0 Unity) để theo dõi và cầm tay (`F2` ẩn/hiện HUD, `F3` tạm dừng/chơi tay, `F4` màn đen/Eco, `F5` bảng khu, `F6` cất rương, `F7` bán rác).
   - **2. 👻 Chạy ẩn tab (Rust IOCP):** Treo ngầm siêu nhẹ 0 cửa sổ (~1 MB/acc), tối ưu cày dàn 100–500 acc trên PC/VPS.
5. Khi đang treo ẩn tab, bấm biểu tượng 👁 ở bất kỳ dòng acc nào để tách mở cửa sổ thuần Rust cầm tay tức thời.

## Điểm Mới Nổi Bật v2.6.1
- Vá triệt để kẹt Map 25 / tàu vũ trụ / Xmap (`cmd=-82` địa hình, chờ tàu 0 ngọc `cmd=-105`, bay tắt Capsule `cmd=-91`, chống tụt đất `ground_guard`, tự reset Xmap 2 tầng mọi chuyến đi).
- Nâng cấp nhịp đánh AIMD `AutoPacer` (`40ms` ẩn / `25ms` hiện), đánh đa mục tiêu, blink TĐLT thẳng tới quái bay + giữ độ cao `AirHoverKeep`, chống bỏ sót quái 1 máu và nhặt đồ 2-tick SSOT.
- Vá mua bùa đúng gói `1h/8h/1m`, bán rác đúng NPC cửa hàng, sửa hiển thị quái/nhân vật và kích hoạt đóng băng quái (`freeze_mobs`).

## Khuyến Nghị Chia Dàn & Hỗ Trợ
- Nên chia **100–150 acc / 1 server** cân 3 hành tinh để tối ưu tài nguyên và hạn chế tranh bãi.
- Chưa biết mua Proxy hoặc cần hỗ trợ cài đặt: nhắn thẳng Zalo Admin **0961.916.167** (https://zalo.me/84961916167) · Web: https://antibug.online.
