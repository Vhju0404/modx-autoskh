use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::Arc;
use std::time::{Duration, Instant};

use rand::Rng;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::TcpStream;
use tokio::sync::oneshot;
use tokio::time::{sleep, timeout};

use crate::accounts::AccountCred;
use crate::bot::fsm::BotFsm;
use crate::bot::profile::FarmProfile;
use crate::fresh_dns::invalidate_dns_cache;
use crate::ipc::ServerCmd;
use crate::proto::codec::{parse_key_exchange, write_frame, FrameDecoder, NroCipher, Packet};
use crate::proto::tx;
use crate::proxy::{connect_tcp, ProxyConfig};
use crate::world::shared::SharedWorld;

static ACTIVE_SESSIONS: AtomicUsize = AtomicUsize::new(0);

pub struct ActiveSessionGuard;
impl ActiveSessionGuard {
    pub fn acquire() -> (Self, usize) {
        let n = ACTIVE_SESSIONS.fetch_add(1, Ordering::Relaxed) + 1;
        (Self, n)
    }
}
impl Drop for ActiveSessionGuard {
    fn drop(&mut self) {
        ACTIVE_SESSIONS.fetch_sub(1, Ordering::Relaxed);
    }
}

pub fn adaptive_telemetry_interval() -> Duration {
    let n = ACTIVE_SESSIONS.load(Ordering::Relaxed);
    if n > 350 {
        Duration::from_millis(4000)
    } else if n > 100 {
        Duration::from_millis(2500)
    } else {
        Duration::from_millis(1500)
    }
}

pub fn connect_backoff_duration(streak: u32) -> Duration {
    const BASE_SECS: [u64; 5] = [2, 4, 8, 14, 22];
    let base = BASE_SECS[(streak as usize).min(BASE_SECS.len() - 1)];
    let jitter_ms = rand::thread_rng().gen_range(0..2200u64);
    Duration::from_secs(base) + Duration::from_millis(jitter_ms)
}

/// Wait briefly for session #1 to populate `SharedWorld` static tables so 1K sessions don't re-download 1GB.
pub async fn wait_world_warmup(world: &Arc<SharedWorld>, stop_rx: &mut Option<oneshot::Receiver<()>>) -> bool {
    let warm_until = Instant::now() + Duration::from_secs(5);
    while Instant::now() < warm_until {
        let warm = world
            .meta
            .read()
            .map(|m| m.has_data && m.has_map && m.has_skill && m.has_item)
            .unwrap_or(false);
        if warm {
            return true;
        }
        if let Some(rx_s) = stop_rx.as_mut() {
            if rx_s.try_recv().is_ok() {
                return false;
            }
        }
        sleep(Duration::from_millis(150)).await;
    }
    true
}

#[allow(dead_code)]
#[derive(Clone, Debug)]
pub struct ServerEndpoint {
    pub id: String,
    pub host: String,
    pub port: u16,
}

impl ServerEndpoint {
    pub fn from_id(id: &str) -> Self {
        let lower = id.trim().to_ascii_lowercase();
        let (host, port) = match lower.as_str() {
            "sv1" => ("dragon1.teamobi.com", 14445),
            "sv2" => ("dragon2.teamobi.com", 14445),
            "sv3" => ("dragon3.teamobi.com", 14445),
            "sv4" => ("dragon4.teamobi.com", 14445),
            "sv5" => ("dragon5.teamobi.com", 14445),
            "sv6" => ("dragon6.teamobi.com", 14445),
            "sv7" => ("dragon7.teamobi.com", 14445),
            "sv8" => ("dragon10.teamobi.com", 14446),
            "sv9" => ("dragon10.teamobi.com", 14447),
            "sv10" => ("dragon10.teamobi.com", 14445),
            "sv11" => ("dragon11.teamobi.com", 14445),
            "sv12" => ("dragon12.teamobi.com", 14445),
            "sv13" => ("dragon13.teamobi.com", 14446),
            "sv14" => ("dragon14.teamobi.com", 18001),
            "sv15" => ("dragon15.teamobi.com", 14445),
            "super1" => ("dragon11.teamobi.com", 14446),
            "super2" => ("dragonsuper.teamobi.com", 17001),
            "super3" => ("dragonsuper3.teamobi.com", 17001),
            _ => ("dragon6.teamobi.com", 14445),
        };
        Self { id: lower, host: host.to_string(), port }
    }
}

#[derive(Clone, Debug)]
pub struct SessionConfig {
    pub account_id: String,
    pub cred: AccountCred,
    pub server: ServerEndpoint,
    pub base_proxy: ProxyConfig,
    pub preferred_gender: i8,
    pub char_name_prefix: String,
    pub skip_if_exists: bool,
    pub hold_in_world_secs: u64,
    pub hub_port: u16,
    pub override_map_id: Option<u16>,
    pub override_zone_mode: String,
    pub override_zone_id: i8,
    pub coord_x: i16,
    pub coord_y: i16,
    pub title_expiry_ms: i64,
    pub farm_max_secs: u64,
}

#[allow(dead_code)]
#[derive(Debug, Clone)]
pub enum SessionOutcome {
    InWorld {
        char_name: String,
        gender: i8,
        map_id: u16,
        zone_id: i8,
        power: i64,
        task_id: i16,
        task_index: i8,
        created_new: bool,
        kyc_filled: bool,
    },
    AlreadyHasChar { char_name: String, map_id: u16 },
    MilestoneReached { char_name: String, power: i64, task_id: i16 },
    StoppedByControl,
    FatalAuth(String),
    Maintenance(String),
    Error(String),
}

pub struct LiveConn {
    stream: TcpStream,
    cipher: NroCipher,
    decoder: FrameDecoder,
    read_tmp: [u8; 2048],
}

impl LiveConn {
    pub async fn connect_and_handshake(
        proxy: &ProxyConfig,
        server: &ServerEndpoint,
        info_blob: &[u8],
    ) -> std::io::Result<Self> {
        let mut stream = match connect_tcp(proxy, &server.host, server.port, Duration::from_secs(14)).await {
            Ok(s) => s,
            Err(e) => {
                invalidate_dns_cache(&server.host);
                return Err(e);
            }
        };
        let mut cipher = NroCipher::default();
        let mut decoder = FrameDecoder::new();
        let mut read_tmp = [0u8; 2048];

        let key_req = tx::get_session_key();
        if let Err(e) = write_frame(&mut stream, &mut cipher, key_req.cmd, &key_req.data).await {
            invalidate_dns_cache(&server.host);
            return Err(e);
        }

        let deadline = Instant::now() + Duration::from_secs(12);
        let key_pkt = loop {
            if let Some(p) = decoder.next_packet(&mut cipher)? {
                break p;
            }
            let rem = deadline.saturating_duration_since(Instant::now());
            if rem.is_zero() {
                invalidate_dns_cache(&server.host);
                return Err(std::io::Error::new(std::io::ErrorKind::TimedOut, "key exchange timeout"));
            }
            let n = match timeout(rem, stream.read(&mut read_tmp)).await {
                Ok(Ok(n)) => n,
                Ok(Err(e)) => {
                    invalidate_dns_cache(&server.host);
                    return Err(e);
                }
                Err(_) => {
                    invalidate_dns_cache(&server.host);
                    return Err(std::io::Error::new(std::io::ErrorKind::TimedOut, "key exchange timeout"));
                }
            };
            if n == 0 {
                invalidate_dns_cache(&server.host);
                return Err(std::io::Error::new(std::io::ErrorKind::UnexpectedEof, "eof before key"));
            }
            decoder.push(&read_tmp[..n]);
        };
        if key_pkt.cmd != -27 {
            invalidate_dns_cache(&server.host);
            return Err(std::io::Error::new(std::io::ErrorKind::InvalidData, format!("expected -27, got {}", key_pkt.cmd)));
        }
        let _ = parse_key_exchange(&key_pkt.data, &mut cipher)?;

        let ct = tx::set_client_type(info_blob);
        write_frame(&mut stream, &mut cipher, ct.cmd, &ct.data).await?;
        Ok(Self { stream, cipher, decoder, read_tmp })
    }

    pub async fn send(&mut self, pkt: &Packet) -> std::io::Result<()> {
        write_frame(&mut self.stream, &mut self.cipher, pkt.cmd, &pkt.data).await
    }

    pub async fn send_all(&mut self, pkts: &[Packet]) -> std::io::Result<()> {
        for p in pkts {
            self.send(p).await?;
        }
        Ok(())
    }

    pub async fn recv_timeout(&mut self, dur: Duration) -> std::io::Result<Option<Packet>> {
        if let Some(p) = self.decoder.next_packet(&mut self.cipher)? {
            return Ok(Some(p));
        }
        let deadline = Instant::now() + dur;
        loop {
            let rem = deadline.saturating_duration_since(Instant::now());
            if rem.is_zero() {
                return Ok(None);
            }
            match timeout(rem, self.stream.read(&mut self.read_tmp)).await {
                Ok(Ok(0)) => return Err(std::io::Error::new(std::io::ErrorKind::UnexpectedEof, "server closed")),
                Ok(Ok(n)) => {
                    self.decoder.push(&self.read_tmp[..n]);
                    if let Some(p) = self.decoder.next_packet(&mut self.cipher)? {
                        return Ok(Some(p));
                    }
                }
                Ok(Err(e)) => return Err(e),
                Err(_) => return Ok(None),
            }
        }
    }

    pub async fn shutdown(mut self) {
        let _ = self.stream.shutdown().await;
    }
}

/// Sync SSOT command handler shared between `nro-swarm.exe` and `nro-client.exe`.
/// Returns `(should_exit, captcha_chars_to_send)`.
pub fn apply_server_cmd_sync(
    cmd: ServerCmd,
    fsm: &mut BotFsm,
    st: &mut crate::state::SessionState,
) -> (bool, Vec<char>) {
    match cmd.cmd.as_str() {
        "pause" => fsm.paused = true,
        "resume" => fsm.paused = false,
        "profile_update" => {
            if let Ok(p) = serde_json::from_value::<FarmProfile>(cmd.data) {
                fsm.profile = p;
                fsm.shop.clear_gem_locks();
            }
        }
        "account_update" => {
            if let Some(m) = cmd.data.get("map_id").and_then(|v| v.as_i64()) {
                let next = if m >= 0 { Some(m as u16) } else { None };
                if next != fsm.override_map_id {
                    fsm.override_map_id = next;
                    fsm.cancel_nav();
                }
            }
            if let Some(zm) = cmd.data.get("zone_mode").and_then(|v| v.as_str()) {
                fsm.override_zone_mode = zm.to_string();
            }
            if let Some(zi) = cmd.data.get("zone_id").and_then(|v| v.as_i64()) {
                fsm.override_zone_id = zi as i8;
            }
            if let Some(cx) = cmd.data.get("coord_x").and_then(|v| v.as_i64()) {
                fsm.coord_x = cx.clamp(0, i16::MAX as i64) as i16;
            }
            if let Some(cy) = cmd.data.get("coord_y").and_then(|v| v.as_i64()) {
                fsm.coord_y = cy.clamp(0, i16::MAX as i64) as i16;
            }
        }
        "session_sync" => {
            if let Some(exp) = cmd.data.get("title_expiry_ms").and_then(|v| v.as_i64()) {
                if exp > fsm.shop.title_expiry_ms {
                    fsm.shop.title_expiry_ms = exp;
                }
            }
        }
        "switch_zone" => {
            let z = cmd.data.get("zone_id").and_then(|v| v.as_i64()).unwrap_or(-1) as i8;
            fsm.pending_zone_switch = Some(z);
        }
        "force_store" => fsm.pending_force_store = true,
        "force_sell" => fsm.pending_force_sell = true,
        "captcha_answer" => {
            if let Some(ans) = cmd.data.get("answer").and_then(|v| v.as_str()) {
                let trimmed = ans.trim();
                if !trimmed.is_empty() {
                    st.captcha_answered = true;
                    return (false, trimmed.chars().collect());
                }
            }
        }
        "exit" => return (true, Vec::new()),
        _ => {}
    }
    (false, Vec::new())
}

pub async fn apply_server_cmd(cmd: ServerCmd, fsm: &mut BotFsm, st: &mut crate::state::SessionState, conn: &mut LiveConn, _now_ms: i64) -> bool {
    let (should_exit, cap_chars) = apply_server_cmd_sync(cmd, fsm, st);
    for ch in cap_chars {
        let _ = conn.send(&tx::mob_captcha_char(ch)).await;
        sleep(Duration::from_millis(150)).await;
    }
    should_exit
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn official_super_and_merged_server_endpoints_match_teamobi_v250() {
        let s1 = ServerEndpoint::from_id("super1");
        assert_eq!((s1.host.as_str(), s1.port), ("dragon11.teamobi.com", 14446));
        let s2 = ServerEndpoint::from_id("super2");
        assert_eq!((s2.host.as_str(), s2.port), ("dragonsuper.teamobi.com", 17001));
        let s3 = ServerEndpoint::from_id("super3");
        assert_eq!((s3.host.as_str(), s3.port), ("dragonsuper3.teamobi.com", 17001));
        let sv8 = ServerEndpoint::from_id("sv8");
        assert_eq!((sv8.host.as_str(), sv8.port), ("dragon10.teamobi.com", 14446));
        let sv14 = ServerEndpoint::from_id("sv14");
        assert_eq!((sv14.host.as_str(), sv14.port), ("dragon14.teamobi.com", 18001));
    }
}
