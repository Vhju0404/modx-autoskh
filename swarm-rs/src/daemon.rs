use std::collections::HashMap;
use std::io::Write;
use std::sync::{Arc, Mutex as StdMutex};

use serde::{Deserialize, Serialize};
use tokio::io::{self, AsyncBufReadExt, BufReader};
use tokio::sync::{oneshot, Mutex};

use crate::accounts::AccountCred;
use crate::bot::profile::FarmProfile;
use crate::proxy::ProxyConfig;
use crate::session::{run_farm_session, ServerEndpoint, SessionConfig};
use crate::world::graph::MapGraph;
use crate::world::shared::SharedWorld;

#[derive(Deserialize)]
#[serde(tag = "op")]
enum DaemonOp {
    #[serde(rename = "start")]
    Start {
        account_id: String,
        username: String,
        password: String,
        host: String,
        port: u16,
        #[serde(default)]
        proxy: String,
        #[serde(default)]
        hub_port: u16,
        #[serde(default = "neg_one")]
        map_id: i32,
        #[serde(default)]
        zone_mode: String,
        #[serde(default)]
        zone_id: i32,
        #[serde(default)]
        coord_x: i16,
        #[serde(default)]
        coord_y: i16,
        #[serde(default)]
        title_expiry_ms: i64,
        #[serde(default = "neg_one_i8")]
        preferred_gender: i8,
        #[serde(default)]
        profile: FarmProfile,
    },
    #[serde(rename = "stop")]
    Stop { account_id: String },
    #[serde(rename = "shutdown")]
    Shutdown,
}

fn neg_one() -> i32 { -1 }
fn neg_one_i8() -> i8 { -1 }

#[derive(Serialize)]
struct DaemonEvent<'a> {
    ev: &'a str,
    #[serde(skip_serializing_if = "Option::is_none")]
    pid: Option<u32>,
    #[serde(skip_serializing_if = "Option::is_none")]
    account_id: Option<&'a str>,
    #[serde(skip_serializing_if = "Option::is_none")]
    reason: Option<&'a str>,
}

fn emit_stdout(out_mu: &Arc<StdMutex<std::io::Stdout>>, ev: &DaemonEvent<'_>) {
    if let Ok(line) = serde_json::to_string(ev) {
        if let Ok(mut w) = out_mu.lock() {
            if w.write_all(format!("{}\n", line).as_bytes()).is_ok() {
                let _ = w.flush();
            }
        }
    }
}

/// Long-lived Win32 IOCP daemon controlled by QLTK via STDIN/STDOUT NDJSON.
/// Automatically stops every active session when STDIN hits EOF (QLTK exits).
pub async fn run_daemon(world: Arc<SharedWorld>, graph: Arc<MapGraph>) {
    let stdout = Arc::new(StdMutex::new(std::io::stdout()));
    let active: Arc<Mutex<HashMap<String, oneshot::Sender<()>>>> = Arc::new(Mutex::new(HashMap::new()));

    emit_stdout(
        &stdout,
        &DaemonEvent {
            ev: "ready",
            pid: Some(std::process::id()),
            account_id: None,
            reason: None,
        },
    );

    let mut lines = BufReader::new(io::stdin()).lines();
    while let Ok(Some(line)) = lines.next_line().await {
        let trimmed = strip_line_bom(&line);
        if trimmed.is_empty() {
            continue;
        }
        let op = match serde_json::from_str::<DaemonOp>(trimmed) {
            Ok(v) => v,
            Err(e) => {
                let msg = format!("bad daemon json: {}", e);
                eprintln!("[daemon] {}", msg);
                emit_stdout(
                    &stdout,
                    &DaemonEvent {
                        ev: "error",
                        pid: None,
                        account_id: None,
                        reason: Some(&msg),
                    },
                );
                continue;
            }
        };
        match op {
            DaemonOp::Start {
                account_id,
                username,
                password,
                host,
                port,
                proxy,
                hub_port,
                map_id,
                zone_mode,
                zone_id,
                coord_x,
                coord_y,
                title_expiry_ms,
                preferred_gender,
                profile,
            } => {
                // Cancel any prior task for the same account_id
                if let Some(prev) = active.lock().await.remove(&account_id) {
                    let _ = prev.send(());
                }
                let base_proxy = ProxyConfig::parse(&proxy).unwrap_or_else(|_| ProxyConfig::direct());
                let cfg = SessionConfig {
                    account_id: account_id.clone(),
                    cred: AccountCred { username, password },
                    server: ServerEndpoint { id: host.clone(), host, port },
                    base_proxy,
                    preferred_gender: if preferred_gender >= 0 { preferred_gender } else { profile.preferred_gender },
                    char_name_prefix: profile.char_name_prefix.clone(),
                    skip_if_exists: false,
                    hold_in_world_secs: 0,
                    hub_port,
                    override_map_id: if map_id >= 0 { Some(map_id as u16) } else { None },
                    override_zone_mode: if zone_mode.is_empty() { profile.zone_strategy.clone() } else { zone_mode },
                    override_zone_id: zone_id as i8,
                    coord_x,
                    coord_y,
                    title_expiry_ms,
                    farm_max_secs: 0, // run 24/7 until milestone or stop
                };
                let (stop_tx, stop_rx) = oneshot::channel();
                active.lock().await.insert(account_id.clone(), stop_tx);
                emit_stdout(
                    &stdout,
                    &DaemonEvent {
                        ev: "started",
                        pid: None,
                        account_id: Some(&account_id),
                        reason: None,
                    },
                );

                let w = world.clone();
                let g = graph.clone();
                let out_ref = stdout.clone();
                let act_ref = active.clone();
                let aid = account_id.clone();
                tokio::spawn(async move {
                    let verbose = std::env::var("NRO_SWARM_VERBOSE").ok().as_deref() == Some("1");
                    let outcome = run_farm_session(&cfg, w, g, profile, Some(stop_rx), verbose).await;
                    act_ref.lock().await.remove(&aid);
                    let reason = format!("{:?}", outcome);
                    emit_stdout(
                        &out_ref,
                        &DaemonEvent {
                            ev: "stopped",
                            pid: None,
                            account_id: Some(&aid),
                            reason: Some(&reason),
                        },
                    );
                });
            }
            DaemonOp::Stop { account_id } => {
                if let Some(tx) = active.lock().await.remove(&account_id) {
                    let _ = tx.send(());
                }
            }
            DaemonOp::Shutdown => break,
        }
    }

    // Cancel all active sessions cleanly before exit
    let mut map = active.lock().await;
    for (_, tx) in map.drain() {
        let _ = tx.send(());
    }
}

/// Strip leading/trailing whitespace and UTF-8 BOM (`\u{feff}`) emitted by .NET Framework 4.x
/// `Process.StandardInput` on UTF-8 codepages before deserializing NDJSON daemon commands.
fn strip_line_bom(raw: &str) -> &str {
    raw.trim_matches(|c: char| c.is_whitespace() || c == '\u{feff}')
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_daemon_start_with_leading_utf8_bom() {
        let with_bom = "\u{feff}{\"op\":\"start\",\"account_id\":\"acc_1\",\"username\":\"u1\",\"password\":\"p1\",\"host\":\"dragon11.teamobi.com\",\"port\":14446}\r\n";
        let clean = strip_line_bom(with_bom);
        match serde_json::from_str::<DaemonOp>(clean) {
            Ok(DaemonOp::Start { account_id, host, port, .. }) => {
                assert_eq!(account_id, "acc_1");
                assert_eq!(host, "dragon11.teamobi.com");
                assert_eq!(port, 14446);
            }
            _ => panic!("expected DaemonOp::Start after stripping UTF-8 BOM"),
        }
    }
}
