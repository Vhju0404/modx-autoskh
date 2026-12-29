//! In-game chat command parser & executor for Auto SKH `nro-client.exe`.
//! Intercepts `VK_RETURN` while `ChatTextField` is open so commands never leak to public map chat.

use cs_rt::CsStr;
use nro_game::gen::{ChatTextField, GameScr, InfoMe, TField};
use nro_game::platform::send_raw_packet;
use nro_swarm::proto::tx;

use crate::skh_bridge::SkhBridge;

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum InGameCommand {
    Zone(i8),
    GoMap(u16),
    StopGo,
    ForceStore,
    ForceSell,
    Coords,
    Help,
}

/// Pure parser for Auto SKH in-game chat commands:
/// `/k <khu>`, `k<khu>`, `/go <map>`, `xmap<map>`, `/stopgo`, `/store`, `/sell`, `/td`, `/help`.
pub fn parse_chat_command(raw: &str) -> Option<InGameCommand> {
    let trimmed = raw.trim();
    if trimmed.is_empty() {
        return None;
    }
    let low = trimmed.to_ascii_lowercase();
    match low.as_str() {
        "/help" => return Some(InGameCommand::Help),
        "/td" => return Some(InGameCommand::Coords),
        "/stopgo" | "/stop" => return Some(InGameCommand::StopGo),
        "/store" | "/cat" => return Some(InGameCommand::ForceStore),
        "/sell" | "/ban" => return Some(InGameCommand::ForceSell),
        _ => {}
    }
    if let Some(rest) = low.strip_prefix("/k").or_else(|| low.strip_prefix('k')) {
        let num_str = rest.trim();
        if !num_str.is_empty() && num_str.bytes().all(|b| b.is_ascii_digit()) {
            if let Ok(z) = num_str.parse::<i32>() {
                if (0..=127).contains(&z) {
                    return Some(InGameCommand::Zone(z as i8));
                }
            }
        }
    }
    if let Some(rest) = low.strip_prefix("/go").or_else(|| low.strip_prefix("xmap")) {
        let num_str = rest.trim();
        if !num_str.is_empty() && num_str.bytes().all(|b| b.is_ascii_digit()) {
            if let Ok(m) = num_str.parse::<u16>() {
                if m <= 250 {
                    return Some(InGameCommand::GoMap(m));
                }
            }
        }
    }
    None
}

fn push_game_notice(msg: &str) {
    let info1 = GameScr::get_info1();
    if !info1.is_null() {
        InfoMe::addInfo(&info1, CsStr::from(msg), 0);
    }
}

pub fn try_intercept_open_chat(bridge: &mut SkhBridge) -> bool {
    let ctf = ChatTextField::gI();
    if ctf.is_null() || !ctf.r().isShow.get() {
        return false;
    }
    let tf = ctf.r().tfChat.get();
    if tf.is_null() {
        return false;
    }
    let raw = TField::getText(&tf);
    let Some(cmd) = parse_chat_command(raw.as_str()) else {
        return false;
    };
    ChatTextField::close(&ctf);
    execute_command(bridge, cmd);
    true
}

fn execute_command(bridge: &mut SkhBridge, cmd: InGameCommand) {
    match cmd {
        InGameCommand::Zone(z) => {
            let pkt = tx::request_change_zone(z);
            send_raw_packet(true, pkt.cmd, pkt.data);
            push_game_notice(&format!("Đổi sang khu {}", z));
        }
        InGameCommand::GoMap(m) => {
            bridge.fsm.goto_map(m, bridge.st.map_id);
            push_game_notice(&format!("Xmap tới Map {}", m));
        }
        InGameCommand::StopGo => {
            bridge.fsm.cancel_nav();
            push_game_notice("Đã hủy Xmap");
        }
        InGameCommand::ForceStore => {
            bridge.fsm.trigger_force_store();
            push_game_notice("Đang về nhà cất đồ SKH/Sao");
        }
        InGameCommand::ForceSell => {
            bridge.fsm.trigger_force_sell();
            push_game_notice("Đang đi bán rác");
        }
        InGameCommand::Coords => {
            push_game_notice(&format!(
                "Map {} K{} ({}, {})",
                bridge.st.map_id, bridge.st.zone_id, bridge.st.cx, bridge.st.cy
            ));
        }
        InGameCommand::Help => {
            push_game_notice("Lệnh: /k5 /go1 /stopgo /store /sell /td | F2-F7");
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_all_skh_chat_commands() {
        assert_eq!(parse_chat_command("/k 5"), Some(InGameCommand::Zone(5)));
        assert_eq!(parse_chat_command("k12"), Some(InGameCommand::Zone(12)));
        assert_eq!(parse_chat_command("/go 1"), Some(InGameCommand::GoMap(1)));
        assert_eq!(parse_chat_command("xmap21"), Some(InGameCommand::GoMap(21)));
        assert_eq!(parse_chat_command("/stopgo"), Some(InGameCommand::StopGo));
        assert_eq!(parse_chat_command("/store"), Some(InGameCommand::ForceStore));
        assert_eq!(parse_chat_command("/sell"), Some(InGameCommand::ForceSell));
        assert_eq!(parse_chat_command("/td"), Some(InGameCommand::Coords));
        assert_eq!(parse_chat_command("/help"), Some(InGameCommand::Help));
        assert_eq!(parse_chat_command("ban vang k"), None);
    }
}
