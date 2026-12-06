# Spec: MOD X — Auto Up Set Kích Hoạt (SKH) v2.5.0 Clean-Room Hybrid

- **Trạng thái:** `da-hoi-tu`
- **Dự án đích:** `auto-skh` (Repo công khai: `Vhju0404/modx-autoskh`)
- **Nền tảng Clean-Room:** Go QLTK (`ModX_HTeam_AutoSKH.exe`) + Rust Tokio IOCP Multi-Session (`game\nro-swarm.exe`, ~52 KB/acc) + `.NET 10` Win32 (`game\NroClient250.exe`, 100% clean-room, 0 khung xương bên thứ ba).

## 1. Tài Nguyên, Cổng & Hợp Đồng 3 Tầng (UI ↔ Go QLTK ↔ Client/Swarm)
| Tài nguyên | Giá trị chốt | Ghi chú |
|---|---|---|
| HTTP Web UI | `127.0.0.1:20269` | Localhost + CSRF guard |
| TCP NDJSON Hub | `127.0.0.1:20268` | Buffer riêng 1MB/tab, FNV-1a 64-bit `sig` |
| Named Mutex | `Global\MODX_HTEAM_AUTOSKH_SINGLE_INSTANCE` | Riêng biệt với 11 tool còn lại |
| Visible Launch | `game\NroClient250.exe --stdin-launch` | JSON qua STDIN (`extra.customIpc=1`), 0 mật khẩu CLI |
| Headless Swarm | `game\nro-swarm.exe --daemon --assets game\assets\files\res` | 1 tiến trình Rust IOCP gánh toàn dàn ẩn tab |
| Run Mode Picker | `visible` (`.NET 10`) · `headless` (Rust IOCP) | Hộp chọn 2 chế độ trên Bật Xoay Vòng & Chạy + 1-click đổi nóng |

### Hợp đồng IPC (`protocol.Hub` ↔ `SkhBridge` / `swarm-rs/ipc.rs`)
- **Client → Hub:** `hello{account_id,username,pid,sig}`, `telemetry{char_name,gender,map_id,map_name,zone_id,zone_players,zone_max,cx,cy,in_private_map,ticket_remain,last_exp_sec,hits_per_min,total_hits,target_mob,active_skill,hp,hp_max,mp,mp_max,power,gold,gem,gem_lock,tdlt_minutes,has_tdlt_active,has_lucky_grass,is_new_member,mam_remain,luck_percent,luck_detail,title_name,title_remain,title_expiry_ms,bag_used,bag_max,box_used,box_max,fsm_state,status_text,paused,black_screen,active_proxy,loot_ready,loot[]}`, `event{kind,message,item}`, `captcha{request_id,image_b64,hint}`.
- **Hub → Client:** `session_sync`, `profile_update`, `account_update`, `set_privacy`, `pause`, `resume`, `switch_zone`, `force_store`, `force_sell`, `toggle_black_screen`, `toggle_mob_graphics`, `toggle_char_graphics`, `toggle_fast_attack`, `trim_memory`, `captcha_answer`, `exit`.

## 2. Đối Chiếu Ground-Truth Protocol & Dữ Liệu Game
- **14 Bộ SKH (Option ID chuẩn `NRitem0`):** `127` Thiên Xin Hăng, `128` Kirin, `129` Songoku, `130` Picolo, `131` Ốc Tiêu, `132` Pikkoro Daimao, `133` Kakarot, `134` Cadic, `135` Nappa, `233` Gohan, `237` Nail Chiến Binh Namếc, `241` Cadic M, `245` Thần Vũ Trụ Kaio, `254` Thần Hủy Diệt Champa (+ `activeCard != 0` / fallback text).
- **Đồ Sao:** max(`option 102`, `option 107`) >= `MinKeepStars`. Chặn bán tuyệt đối nếu SKH/Sao, `id >= 555`, hoặc option `93/63/252/64/30`.
- **Vật phẩm & Icon thật:** TDLT `521/1523/1524` (icon `4387`), Cỏ 4 lá `1635` (icon `13618`), Vé riêng tư `1825`/`1823` (icon `13948`), Thỏi vàng `457`, Nho tím `211/212`, Loa LVT `1653`, Danh hiệu Tay nhanh hơn não `1673` (part/eff `254`), Bùa Hạt Mít `213..219, 671, 672` (Map `42+gender`, NPC `21`), Shop Santa Map `5` NPC `39`, Trạm tàu bán rác Map `24+gender` NPC `16/Bunma/Dende/Appule`, Nhà `21+gender` Cây đậu NPC `4`.
- **Gói tin xác minh từ `Controller.cs`/`Controller2.cs`/`Service.cs`:**
  - `cmd -44` (Shop open, parse `buyCoin`, `buyGold`, `isBuySpec/buySpec`, `itemOption`)
  - `cmd -106` (ItemTime iconId + seconds: `4387` TDLT, `13618` Cỏ 4 lá, `13948` Vé riêng tư)
  - `cmd 6` (`buyItem(act, templateId, 0)`), `cmd 7` (`saleItem(0/1, 1, bagIdx)`), `cmd -40` (`getItem(1, bagIdx)`), `cmd -43` (`useItem`), `cmd -108` (`petStatus(1)`), `cmd -103` (`getFlag(1, 0/8)`), `cmd -85` (Captcha PNG).

## 3. State Machine, ControlLease & Lối Thoát Lỗi
- **Thứ tự `ControlLease`:** `Critical(0)` (Captcha/Disconnect) > `Survival(20)` (Chết `-15`, Hết đậu thu cây đậu, Ăn đậu/Nho tím) > `Navigation(50)` (`MapRouter` / `Xmap` + đổi khu) > `Task(80)` (Cất rương → Ra khỏi nhà → Bán rác duyệt ngược → Mua hàng có `GemGate` → Vé riêng `[1825]` → Farm quái & Nhặt đồ).
- **Lối thoát lỗi:**
  - Chết kẹt > 25s → `stuck` + relog/restart.
  - Rương đầy → theo `OnBoxFull` (`keep_farming` cooldown 5p / `mark_done_rotate` / `stop_at_home`).
  - Thiếu ngọc / 3 click không giảm ngọc → khóa `GemGate` theo loại ví (Xanh/Hồng/Tổng), về bãi đánh thường không spam Santa.
  - Kẹt XMap > 60s → tính lại đường (phạt cạnh 30s); quá 2 lần → thoát mở lại.
  - Watchdog 2 tầng không nhảy TN (`NoExpSwitchSec` → đổi khu vắng tránh khu cũ 90s; `NoExpRestartSec` → restart phiên).
  - Quản lý `SwarmDaemon`: dừng 1 acc gọi `swarm.StopAccount(id)`, **tuyệt đối không** `KillProcess(swarmPID)`.

## 4. Tiêu Chí Hội Tụ 3 Tầng
- **T1 (Pure / DST):** `cargo test` (SKH filter 14 set + stars + GemGate + FSM + shop codec) + `go test -count=1 ./...` (manager + swarm + autorun mode + loot + hub + proxy) + `NroClient250.exe --selftest` (ModKit + Core + SkhSelfTest).
- **T2 (Contract / Callee / Binary):** `go build -trimpath`, `cargo build --release` (`--remap-path-prefix`), `dotnet publish`, `node --check`, quét 6 cổng sạch `0` hit (nguồn + ASCII/UTF-16LE trên 3 `.exe`), ZIP công khai `sensitive=0`.
- **T3 (Live Target):** Đăng nhập thật máy chủ Teamobi qua Proxy bằng cả `nro-swarm.exe` lẫn `NroClient250.exe`, xác nhận nhận `hello` + `telemetry` thật về QLTK Go (Map/Khu/HP/MP/SM/Loot).
