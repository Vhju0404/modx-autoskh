# MOD X · H TEAM — Auto Up Set Kích Hoạt (SKH) v2.6.1 (Pure Rust + Win 2012 R2)

Công cụ quản lý đa tài khoản & tự động farm 14 bộ Set Kích Hoạt (SKH) + đồ Sao cho Ngọc Rồng Online, xây dựng 100% Clean-Room trên kiến trúc **Go 1.20.14 QLTK + Rust 1.77.2 Tokio IOCP (`nro-swarm.exe`) + Client Thuần Rust 30 FPS (`nro-client.exe`)** — 0 Unity, 0 `.NET`, tương thích nguyên bản **Windows Server 2012 R2 → Windows 11**.

## Điểm Nổi Bật v2.6.1
- **Hết Triệt Để Kẹt Map 25 / Tàu Vũ Trụ / Xmap:** Vá giải mã gói địa hình `cmd=-82` bị cụt đuôi trên cụm SV thật, tích hợp chờ tàu vũ trụ 0 ngọc (`cmd=-105`), bay tắt Capsule (`cmd=-91`), lớp chống tụt lòng đất (`ground_guard`) và cơ chế tự reset Xmap 2 tầng phủ đủ mọi chuyến đi (Farm · Cất rương · Bán rác · Mua đồ).
- **Nhịp Đánh AIMD `AutoPacer` + Quái Bay & Cụm Quái Chuẩn:** Hạ chu kỳ tick (`40ms` ẩn / `25ms` hiện), tự siết nhịp theo phản hồi server thật (`-9/-12/45/-3`), giữ chặt mục tiêu chống sót quái 1 máu, đánh đa mục tiêu (`max_fight`), blink TĐLT thẳng tới quái bay + giữ độ cao `AirHoverKeep` (`±4px/2.5s`) và blacklist nhanh sau 3 phát hụt.
- **Nhặt Đồ 2-Tick SSOT + Vá Shop Bùa / Bán Rác / Đồ Họa Client:** Tách bước di chuyển và nhặt (`<= 36px`, chỉ hút xa khi có Bùa Thu Hút), tôn trọng `drop_item_ids`, mua bùa đúng gói `1h/8h/1m`, tiếp cận Santa/BHM theo bước an toàn chống `RESET_POINT`, bán rác chọn đúng NPC cửa hàng (`16/7/8/9`), vá đảo tham số hiển thị quái/nhân vật (`set_eco_mode`) và đóng băng quái (`freeze_mobs`).
- **Client Thuần Rust 30 FPS (`game\nro-client.exe`) & Ẩn Tab IOCP (`game\nro-swarm.exe`):** Thuần Win32 GDI DIB + `msvcrt.dll` (`Sub <= 6.1`, 0 `.NET` / 0 Unity), phím tắt `F2..F7` & lệnh chat `/k`, `/go`, `/store`, `/sell`, `/td`; chạy ẩn chỉ ~1 MB RAM/acc (0% GPU).
- **Lọc Đủ 14 Bộ SKH & Đồ Sao 3 Lớp:** Bảo vệ tuyệt đối không bán nhầm đồ SKH (Option ID 127..135, 233, 237, 241, 245, 254), đồ >= N sao (Option 102/107), đồ có HSD hoặc ID >= 555.

## Build Từ Mã Nguồn
```bat
build.bat
pack_release.bat
```

## Hỗ Trợ & Cộng Đồng
- Cổng tải chính thức: https://antibug.online
- Zalo Admin hỗ trợ cài đặt & Proxy: **0961.916.167** (https://zalo.me/84961916167)
- Nhóm Zalo báo rơi SKH: https://zalo.me/g/ihzv8dibfgdh1zb3z2mj
