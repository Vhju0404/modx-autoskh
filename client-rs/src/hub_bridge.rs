//! Pure-std background TCP NDJSON bridge connecting `nro-client.exe` to Auto SKH Go QLTK Hub
//! (`127.0.0.1:<hub_port>`), reusing 100% SSOT serializers from `nro_swarm::ipc`.

use std::io::{BufRead, BufReader, Write};
use std::net::TcpStream;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{mpsc, Arc};
use std::time::{Duration, Instant};

use nro_swarm::bot::fsm::BotFsm;
use nro_swarm::ipc::{
    build_captcha_json, build_event_json, build_hello_json, build_telemetry_json, ServerCmd,
};
use nro_swarm::state::SessionState;
use nro_swarm::world::shared::SharedWorld;

pub struct ClientHubBridge {
    account_id: String,
    username: String,
    out_tx: mpsc::SyncSender<String>,
    pub in_rx: mpsc::Receiver<ServerCmd>,
    stop_flag: Arc<AtomicBool>,
    cap_seq: u32,
}

impl ClientHubBridge {
    pub fn connect(port: u16, account_id: String, username: String) -> Self {
        let (out_tx, out_rx) = mpsc::sync_channel::<String>(128);
        let (in_tx, in_rx) = mpsc::sync_channel::<ServerCmd>(128);
        let stop_flag = Arc::new(AtomicBool::new(false));

        let acc = account_id.clone();
        let usr = username.clone();
        let stop_bg = Arc::clone(&stop_flag);

        let _ = std::thread::Builder::new()
            .name("skh-hub-ipc".into())
            .spawn(move || {
                hub_io_loop(port, acc, usr, out_rx, in_tx, stop_bg);
            });

        Self {
            account_id,
            username,
            out_tx,
            in_rx,
            stop_flag,
            cap_seq: 0,
        }
    }

    pub fn send_telemetry(
        &self,
        st: &SessionState,
        fsm: &BotFsm,
        world: &Arc<SharedWorld>,
        proxy_label: &str,
        now_ms: i64,
        black_screen: bool,
    ) {
        if let Some(line) = build_telemetry_json(
            &self.account_id,
            &self.username,
            st,
            fsm,
            world,
            proxy_label,
            now_ms,
            black_screen,
        ) {
            let _ = self.out_tx.try_send(line);
        }
    }

    pub fn send_event(&self, kind: &str, message: &str) {
        if let Some(line) = build_event_json(&self.account_id, &self.username, kind, message) {
            let _ = self.out_tx.try_send(line);
        }
    }

    pub fn send_captcha(&mut self, png_bytes: &[u8], hint: &str) -> String {
        self.cap_seq = self.cap_seq.wrapping_add(1);
        let req_id = format!("cap_cli_{}_{}", std::process::id(), self.cap_seq);
        if let Some(line) = build_captcha_json(
            &self.account_id,
            &self.username,
            &req_id,
            png_bytes,
            hint,
        ) {
            let _ = self.out_tx.try_send(line);
        }
        req_id
    }

    pub fn stop(&self) {
        self.stop_flag.store(true, Ordering::SeqCst);
    }
}

impl Drop for ClientHubBridge {
    fn drop(&mut self) {
        self.stop();
    }
}

fn hub_io_loop(
    port: u16,
    account_id: String,
    username: String,
    out_rx: mpsc::Receiver<String>,
    in_tx: mpsc::SyncSender<ServerCmd>,
    stop_flag: Arc<AtomicBool>,
) {
    let addr = format!("127.0.0.1:{}", port);
    while !stop_flag.load(Ordering::Relaxed) {
        let stream = match TcpStream::connect(&addr) {
            Ok(s) => s,
            Err(_) => {
                std::thread::sleep(Duration::from_millis(700));
                continue;
            }
        };
        let _ = stream.set_nodelay(true);
        let _ = stream.set_read_timeout(Some(Duration::from_millis(60)));
        let mut writer = match stream.try_clone() {
            Ok(w) => w,
            Err(_) => {
                std::thread::sleep(Duration::from_millis(500));
                continue;
            }
        };

        let hello = build_hello_json(&account_id, &username).unwrap_or_default();
        if writeln!(writer, "{}", hello).is_err() || writer.flush().is_err() {
            std::thread::sleep(Duration::from_millis(700));
            continue;
        }
        let hb = build_event_json(&account_id, &username, "login_heartbeat", "").unwrap_or_default();

        let mut reader = BufReader::with_capacity(8 * 1024, stream);
        let mut line = String::new();
        let mut last_tx = Instant::now();
        let mut disconnected = false;

        while !stop_flag.load(Ordering::Relaxed) {
            loop {
                match out_rx.try_recv() {
                    Ok(msg) => {
                        if writeln!(writer, "{}", msg).is_err() || writer.flush().is_err() {
                            disconnected = true;
                            break;
                        }
                        last_tx = Instant::now();
                    }
                    Err(mpsc::TryRecvError::Empty) => break,
                    Err(mpsc::TryRecvError::Disconnected) => return,
                }
            }
            if disconnected {
                break;
            }
            if last_tx.elapsed() >= Duration::from_secs(24) {
                if writeln!(writer, "{}", hb).is_err() || writer.flush().is_err() {
                    break;
                }
                last_tx = Instant::now();
            }

            match reader.read_line(&mut line) {
                Ok(0) => break,
                Ok(_) => {
                    let trimmed = line.trim();
                    if !trimmed.is_empty() {
                        if let Ok(cmd) = serde_json::from_str::<ServerCmd>(trimmed) {
                            let _ = in_tx.try_send(cmd);
                        }
                    }
                    line.clear();
                }
                Err(e)
                    if e.kind() == std::io::ErrorKind::WouldBlock
                        || e.kind() == std::io::ErrorKind::TimedOut =>
                {
                    continue;
                }
                Err(_) => break,
            }
        }

        // Flush pending outbound events briefly on graceful stop so QLTK never misses final box_full/fatal_error.
        if stop_flag.load(Ordering::Relaxed) && !disconnected {
            for _ in 0..32 {
                match out_rx.try_recv() {
                    Ok(msg) => {
                        if writeln!(writer, "{}", msg).is_err() {
                            break;
                        }
                    }
                    Err(_) => break,
                }
            }
            let _ = writer.flush();
            return;
        }

        if !stop_flag.load(Ordering::Relaxed) {
            std::thread::sleep(Duration::from_millis(700));
        }
    }
}
