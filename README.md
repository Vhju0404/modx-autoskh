# MOD X · H TEAM — Auto Up Set Kích Hoạt (SKH) v2.5.0

Công cụ quản lý đa tài khoản & tự động farm 14 bộ Set Kích Hoạt (SKH) + đồ Sao cho Ngọc Rồng Online, viết lại 100% Clean-Room trên kiến trúc lai **Go QLTK + Rust Tokio IOCP Multi-Session + .NET 10 Win32** (0 Unity, 0 thư viện bên thứ ba).

## Điểm Nổi Bật v2.5.0
- **Nhân Rust IOCP Multi-Session (`game\nro-swarm.exe`):** 1 tiến trình duy nhất gánh hàng trăm acc ẩn tab (~52 KB RAM/acc, 0 cửa sổ, 0% GPU).
- **Client `.NET 10` Win32 Sạch (`game\NroClient250.exe`):** Tự truyền cấu hình qua STDIN (`--stdin-launch`, 0 lộ mật khẩu dòng lệnh), chọn ngay **[1] 👁 Chạy hiện tab** hoặc **[2] 👻 Chạy ẩn tab** khi bấm Chạy / Bật Auto Xoay Vòng và chuyển đổi nóng 1-click.
- **Lọc Đủ 14 Bộ SKH & Đồ Sao 3 Lớp:** Bảo vệ tuyệt đối không bán nhầm đồ SKH (Option ID 127..135, 233, 237, 241, 245, 254), đồ >= N sao (Option 102/107), đồ có HSD hoặc ID >= 555.
- **Đầy Đủ 4 Chế Độ Farm:** TDLT chuẩn (`sp_tdlt`), Sư phụ đánh thường (`sp_normal`), Up Đệ bảo vệ (`up_pet`), Vé Map Riêng `[1825]` (`private_ticket`).
- **Tự Mua Tài Nguyên Có `GemGate`:** Tự học giá shop Santa / Bà Hạt Mít & loại ví (Ngọc Xanh / Hồng / Tổng), tự mua TDLT, Cỏ 4 lá `[1635]`, Vé riêng `[1825]`, đổi Thỏi vàng `[457]`, nhận Danh hiệu Tay nhanh hơn não `[1653→1673]` và Bùa Hạt Mít.
- **Tích Hợp Auto Captcha & Bảo Mật Cục Bộ:** Mã hóa mật khẩu AES-256-GCM cục bộ, hỗ trợ giải Captcha NRO qua `antibug.online`, kiểm tra Proxy HTTP/SOCKS5 sống/chết.

## Build Từ Mã Nguồn
```bat
build.bat
pack_release.bat
```

## Hỗ Trợ & Cộng Đồng
- Cổng tải chính thức: https://antibug.online
- Zalo Admin hỗ trợ cài đặt & Proxy: **0961.916.167** (https://zalo.me/84961916167)
- Nhóm Zalo báo rơi SKH: https://zalo.me/g/ihzv8dibfgdh1zb3z2mj
