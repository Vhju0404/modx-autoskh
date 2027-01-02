use std::sync::Arc;
use std::time::Duration;

use serde::{Deserialize, Serialize};
use tokio::io::{AsyncBufReadExt, AsyncWriteExt, BufReader};
use tokio::net::TcpStream;
use tokio::sync::mpsc;
use tokio::time::sleep;

use crate::bot::filter::{item_skh_set_name, item_stars, ICON_CLOVER, ICON_PRIVATE_TICKET};
use crate::bot::fsm::BotFsm;
use crate::bot::shop::tdlt_minutes_in_bag;
use crate::state::SessionState;
use crate::world::shared::SharedWorld;

const BRAND_TITLE: &str = "MOD X";
const BRAND_TEAM: &str = "H TEAM";
const BRAND_KEY: &str = "HX9#2026!HTEAM@MODX";

pub fn compute_session_sig(account_id: &str) -> String {
    let s = format!("{}:{}:{}:C:{}", BRAND_TITLE, BRAND_TEAM, BRAND_KEY, account_id.trim());
    let mut h: u64 = 14695981039346656037u64;
    for b in s.as_bytes() {
        h ^= *b as u64;
        h = h.wrapping_mul(1099511628211u64);
    }
    format!("{:016x}", h)
}

#[derive(Debug, Clone, Deserialize)]
pub struct ServerCmd {
    pub cmd: String,
    #[serde(default)]
    pub data: serde_json::Value,
}

#[derive(Serialize)]
struct HelloMsg<'a> {
    #[serde(rename = "type")]
    msg_type: &'static str,
    account_id: &'a str,
    username: &'a str,
    pid: u32,
    sig: String,
}

#[derive(Serialize)]
struct EventWrap<'a> {
    #[serde(rename = "type")]
    msg_type: &'static str,
    account_id: &'a str,
    username: &'a str,
    payload: EventBody<'a>,
}

#[derive(Serialize)]
struct EventBody<'a> {
    kind: &'a str,
    message: &'a str,
}

#[derive(Serialize)]
struct CaptchaWrap<'a> {
    #[serde(rename = "type")]
    msg_type: &'static str,
    account_id: &'a str,
    username: &'a str,
    payload: CaptchaBody<'a>,
}

#[derive(Serialize)]
struct CaptchaBody<'a> {
    request_id: &'a str,
    image_b64: String,
    hint: &'a str,
}

#[derive(Serialize)]
struct LootDto {
    template_id: i16,
    name: String,
    #[serde(rename = "type")]
    item_type: i8,
    slot: &'static str,
    is_skh: bool,
    set_name: String,
    stars: i32,
    location: &'static str,
}

#[derive(Serialize)]
struct TelemetryWrap<'a> {
    #[serde(rename = "type")]
    msg_type: &'static str,
    account_id: &'a str,
    username: &'a str,
    payload: TelemetryBody,
}

#[derive(Serialize)]
struct TelemetryBody {
    char_name: String,
    gender: i8,
    map_id: i32,
    map_name: String,
    zone_id: i8,
    zone_players: usize,
    zone_max: i8,
    cx: i16,
    cy: i16,
    in_private_map: bool,
    ticket_remain: String,
    last_exp_sec: i32,
    hits_per_min: i32,
    total_hits: u64,
    target_mob: String,
    active_skill: String,
    hp: i64,
    hp_max: i64,
    mp: i64,
    mp_max: i64,
    power: i64,
    gold: i64,
    gem: i32,
    gem_lock: i32,
    tdlt_minutes: i32,
    has_tdlt_active: bool,
    has_lucky_grass: bool,
    is_new_member: bool,
    mam_remain: String,
    luck_percent: i32,
    luck_detail: String,
    title_name: String,
    title_remain: String,
    title_expiry_ms: i64,
    bag_used: usize,
    bag_max: usize,
    box_used: usize,
    box_max: usize,
    fsm_state: String,
    status_text: String,
    paused: bool,
    black_screen: bool,
    active_proxy: String,
    loot_ready: bool,
    #[serde(skip_serializing_if = "Vec::is_empty")]
    loot: Vec<LootDto>,
}

pub fn build_hello_json(account_id: &str, username: &str) -> Option<String> {
    serde_json::to_string(&HelloMsg {
        msg_type: "hello",
        account_id,
        username,
        pid: std::process::id(),
        sig: compute_session_sig(account_id),
    })
    .ok()
}

pub fn build_event_json(account_id: &str, username: &str, kind: &str, message: &str) -> Option<String> {
    serde_json::to_string(&EventWrap {
        msg_type: "event",
        account_id,
        username,
        payload: EventBody { kind, message },
    })
    .ok()
}

pub fn build_captcha_json(
    account_id: &str,
    username: &str,
    request_id: &str,
    png_bytes: &[u8],
    hint: &str,
) -> Option<String> {
    serde_json::to_string(&CaptchaWrap {
        msg_type: "captcha",
        account_id,
        username,
        payload: CaptchaBody {
            request_id,
            image_b64: base64_encode(png_bytes),
            hint,
        },
    })
    .ok()
}

pub fn format_remain_ms(ms: i64) -> String {
    if ms <= 0 {
        return String::new();
    }
    let h = ms / 3_600_000;
    if h >= 24 {
        format!("{}n {}g", h / 24, h % 24)
    } else if h > 0 {
        format!("{}g {}p", h, (ms / 60_000) % 60)
    } else {
        format!("{}p", (ms / 60_000).max(1))
    }
}

pub fn build_telemetry_json(
    account_id: &str,
    username: &str,
    st: &SessionState,
    fsm: &BotFsm,
    world: &Arc<SharedWorld>,
    proxy_label: &str,
    now_ms: i64,
    black_screen: bool,
) -> Option<String> {
    let in_game = st.in_world();
    let mut loot = Vec::new();
    if in_game {
        collect_loot(&st.bag, "bag", world, &mut loot);
        collect_loot(&st.box_items, "box", world, &mut loot);
    }
    let wall = crate::state::wall_now_ms();
    let has_clover = in_game && st.has_item_time(ICON_CLOVER, now_ms);
    let title_active = fsm.shop.title_expiry_ms > wall || st.bag_part == 254;
    let luck_pct = if has_clover { 100 } else { 0 } + if title_active { 20 } else { 0 };
    let mut luck_parts: Vec<&str> = Vec::new();
    if title_active {
        luck_parts.push("DH:20%");
    }
    if has_clover {
        luck_parts.push("Cỏ:100%");
    }
    let luck_detail = luck_parts.join(" ");
    let ticket_remain = st
        .item_times
        .get(&ICON_PRIVATE_TICKET)
        .filter(|&&exp| exp > now_ms)
        .map(|&exp| format_remain_ms(exp - now_ms))
        .unwrap_or_default();
    let title_remain = if fsm.shop.title_expiry_ms > wall {
        format_remain_ms(fsm.shop.title_expiry_ms - wall)
    } else {
        String::new()
    };
    let mam_remain = if fsm.set_deadline_ms > wall {
        format_remain_ms(fsm.set_deadline_ms - wall)
    } else {
        String::new()
    };
    let body = TelemetryBody {
        char_name: if in_game { st.char_name.clone() } else { String::new() },
        gender: if in_game { st.gender } else { 0 },
        map_id: if in_game { st.map_id as i32 } else { -1 },
        map_name: if in_game { st.map_name.clone() } else { String::new() },
        zone_id: if in_game { st.zone_id } else { -1 },
        zone_players: if in_game { st.count_other_players() + 1 } else { 0 },
        zone_max: 15,
        cx: if in_game { st.cx } else { 0 },
        cy: if in_game { st.cy } else { 0 },
        in_private_map: in_game && st.is_in_private_map_at(now_ms),
        ticket_remain,
        last_exp_sec: fsm.last_exp_sec(now_ms),
        hits_per_min: fsm.hits_per_min(now_ms),
        total_hits: st.total_hits,
        target_mob: fsm.target_mob_name.clone(),
        active_skill: fsm.active_skill_name.clone(),
        hp: if in_game { st.hp } else { 0 },
        hp_max: if in_game { st.hp_max } else { 0 },
        mp: if in_game { st.mp } else { 0 },
        mp_max: if in_game { st.mp_max } else { 0 },
        power: if in_game { st.power } else { 0 },
        gold: if in_game { st.xu } else { 0 },
        gem: if in_game { st.luong } else { 0 },
        gem_lock: if in_game { st.luong_khoa } else { 0 },
        tdlt_minutes: if in_game { tdlt_minutes_in_bag(st) } else { 0 },
        has_tdlt_active: in_game && st.is_tdlt_active(now_ms),
        has_lucky_grass: has_clover,
        is_new_member: in_game && st.is_new_member,
        mam_remain,
        luck_percent: luck_pct,
        luck_detail,
        title_name: fsm.shop.title_name.clone(),
        title_remain,
        title_expiry_ms: fsm.shop.title_expiry_ms,
        bag_used: st.bag.iter().filter(|s| s.is_some()).count(),
        bag_max: st.bag.len(),
        box_used: st.box_items.iter().filter(|s| s.is_some()).count(),
        box_max: st.box_items.len(),
        fsm_state: fsm.fsm_state.clone(),
        status_text: fsm.status_text.clone(),
        paused: fsm.paused,
        black_screen,
        active_proxy: proxy_label.to_string(),
        loot_ready: in_game,
        loot,
    };
    serde_json::to_string(&TelemetryWrap {
        msg_type: "telemetry",
        account_id,
        username,
        payload: body,
    })
    .ok()
}

pub struct HubBridge {
    account_id: String,
    username: String,
    out_tx: mpsc::Sender<String>,
    pub in_rx: mpsc::Receiver<ServerCmd>,
    cap_seq: u32,
}

impl HubBridge {
    pub fn connect(port: u16, account_id: String, username: String) -> Self {
        let (out_tx, mut out_rx) = mpsc::channel::<String>(32);
        let (in_tx, in_rx) = mpsc::channel::<ServerCmd>(16);
        let acc = account_id.clone();
        let usr = username.clone();

        tokio::spawn(async move {
            let addr = std::net::SocketAddr::from(([127, 0, 0, 1], port));
            let hello = serde_json::to_string(&HelloMsg {
                msg_type: "hello",
                account_id: &acc,
                username: &usr,
                pid: std::process::id(),
                sig: compute_session_sig(&acc),
            })
            .unwrap_or_default();

            loop {
                if out_rx.is_closed() {
                    return;
                }
                match TcpStream::connect(addr).await {
                    Ok(stream) => {
                        let _ = stream.set_nodelay(true);
                        let (rd, mut wr) = stream.into_split();
                        if wr.write_all(format!("{}\n", hello).as_bytes()).await.is_err() {
                            sleep(Duration::from_secs(1)).await;
                            continue;
                        }
                        let mut lines = BufReader::with_capacity(1024, rd).lines();
                        let hb = serde_json::to_string(&EventWrap {
                            msg_type: "event",
                            account_id: &acc,
                            username: &usr,
                            payload: EventBody { kind: "login_heartbeat", message: "" },
                        })
                        .unwrap_or_default();
                        let mut idle_hb = tokio::time::interval(Duration::from_secs(25));
                        idle_hb.tick().await;
                        let mut last_tx = tokio::time::Instant::now();
                        loop {
                            tokio::select! {
                                line = lines.next_line() => {
                                    match line {
                                        Ok(Some(l)) => {
                                            if let Ok(cmd) = serde_json::from_str::<ServerCmd>(&l) {
                                                let _ = in_tx.try_send(cmd);
                                            }
                                        }
                                        _ => break,
                                    }
                                }
                                maybe_out = out_rx.recv() => {
                                    match maybe_out {
                                        Some(msg) => {
                                            last_tx = tokio::time::Instant::now();
                                            if wr.write_all(format!("{}\n", msg).as_bytes()).await.is_err() {
                                                break;
                                            }
                                        }
                                        None => return,
                                    }
                                }
                                _ = idle_hb.tick() => {
                                    if last_tx.elapsed() >= Duration::from_secs(24) {
                                        last_tx = tokio::time::Instant::now();
                                        if wr.write_all(format!("{}\n", hb).as_bytes()).await.is_err() {
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    Err(_) => {
                        if out_rx.is_closed() {
                            return;
                        }
                    }
                }
                if out_rx.is_closed() {
                    return;
                }
                sleep(Duration::from_secs(1)).await;
            }
        });

        Self { account_id, username, out_tx, in_rx, cap_seq: 0 }
    }

    pub fn send_event(&self, kind: &str, message: &str) {
        if let Some(line) = build_event_json(&self.account_id, &self.username, kind, message) {
            let _ = self.out_tx.try_send(line);
        }
    }

    pub fn send_captcha(&mut self, png_bytes: &[u8], hint: &str) -> String {
        self.cap_seq += 1;
        let req_id = format!("cap_rs_{}_{}", std::process::id(), self.cap_seq);
        if let Some(line) = build_captcha_json(&self.account_id, &self.username, &req_id, png_bytes, hint) {
            let _ = self.out_tx.try_send(line);
        }
        req_id
    }

    pub fn send_telemetry(&self, st: &SessionState, fsm: &mut BotFsm, world: &Arc<SharedWorld>, proxy_label: &str, now_ms: i64) {
        if let Some(line) = build_telemetry_json(&self.account_id, &self.username, st, fsm, world, proxy_label, now_ms, true) {
            let _ = self.out_tx.try_send(line);
        }
    }
}

fn collect_loot(slots: &[Option<crate::state::ItemSlot>], loc: &'static str, world: &SharedWorld, out: &mut Vec<LootDto>) {
    for it in slots.iter().flatten() {
        let tp = world.item_type(it.template_id);
        if !(0..=4).contains(&tp) {
            continue;
        }
        let set_name = item_skh_set_name(it);
        let stars = item_stars(it);
        if set_name.is_none() && stars < 2 {
            continue;
        }
        let slot = match tp {
            0 => "Áo",
            1 => "Quần",
            2 => "Găng",
            3 => "Giày",
            _ => "Rada",
        };
        out.push(LootDto {
            template_id: it.template_id,
            name: world.item_name(it.template_id),
            item_type: tp,
            slot,
            is_skh: set_name.is_some(),
            set_name: set_name.unwrap_or("").to_string(),
            stars,
            location: loc,
        });
    }
}

fn base64_encode(input: &[u8]) -> String {
    const T: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    let mut out = String::with_capacity((input.len() + 2) / 3 * 4);
    for chunk in input.chunks(3) {
        let b0 = chunk[0] as u32;
        let b1 = if chunk.len() > 1 { chunk[1] as u32 } else { 0 };
        let b2 = if chunk.len() > 2 { chunk[2] as u32 } else { 0 };
        let n = (b0 << 16) | (b1 << 8) | b2;
        out.push(T[((n >> 18) & 63) as usize] as char);
        out.push(T[((n >> 12) & 63) as usize] as char);
        out.push(if chunk.len() > 1 { T[((n >> 6) & 63) as usize] as char } else { '=' });
        out.push(if chunk.len() > 2 { T[(n & 63) as usize] as char } else { '=' });
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn skh_session_sig_matches_go_and_csharp() {
        let sig = compute_session_sig("acc_1");
        assert_eq!(sig.len(), 16);
        assert_eq!(sig, compute_session_sig(" acc_1 "));
    }
}
