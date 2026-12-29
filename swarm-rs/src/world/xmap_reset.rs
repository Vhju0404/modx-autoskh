//! 2-tier automatic Xmap stuck reset for Auto SKH.
//! Tier 1 (28s stuck): clears stale route/penalties + resyncs zone or nudges mid-map.
//! Tier 2 (65s stuck after >= 2 soft resets): triggers clean session reconnect.

use crate::proto::codec::Packet;
use crate::proto::tx;
use crate::state::SessionState;
use crate::world::shared::is_offline_map;
use crate::world::xmap::{teleport_to_capped, Navigator};

pub const SOFT_RESET_STUCK_SEC: i32 = 28;
pub const SOFT_RESET_COOLDOWN_MS: i64 = 22_000;
pub const HARD_RESTART_STUCK_SEC: i32 = 65;

#[derive(Default, Debug, Clone)]
pub struct XmapResetState {
    pub reset_count: u8,
    pub last_reset_ms: i64,
}

impl XmapResetState {
    pub fn on_map_loaded(&mut self) {
        self.reset_count = 0;
        self.last_reset_ms = 0;
    }
}

pub fn try_soft_reset(
    nav: &mut Navigator,
    st: &mut SessionState,
    now_ms: i64,
    out: &mut Vec<Packet>,
) -> Option<String> {
    if !nav.is_busy() || st.is_loading_map || st.is_die || st.captcha.is_some() || st.transport_pending {
        return None;
    }
    if nav.reset.last_reset_ms > 0 && now_ms - nav.reset.last_reset_ms < SOFT_RESET_COOLDOWN_MS {
        return None;
    }
    let stuck_sec = nav.get_stuck_travel_sec(st.map_id, now_ms);
    let stalled = stuck_sec >= SOFT_RESET_STUCK_SEC || nav.replan_count >= 3 || nav.step_stalls >= 3;
    if !stalled {
        return None;
    }
    let dst = nav.target_map.unwrap_or(st.map_id);
    nav.route.clear();
    nav.penalties.clear();
    nav.step_idx = 0;
    nav.step_stalls = 0;
    nav.replan_count = 0;
    nav.rp_probed = false;
    nav.npc_menu_step = 0;
    nav.menu_opened_ms = 0;
    nav.capsule.reset();
    nav.last_change_req_ms = 0;
    nav.last_progress_ms = now_ms;
    nav.step_started_ms = now_ms;
    nav.portal_probe_mode = (nav.portal_probe_mode + 1) % 4;
    st.menu = None;
    st.reset_point_count = 0;

    nav.reset.reset_count = nav.reset.reset_count.saturating_add(1);
    nav.reset.last_reset_ms = now_ms;

    if nav.reset.reset_count == 1 && !is_offline_map(st.map_id) {
        let alt = if st.zone_id == 0 { 1 } else { 0 };
        out.push(tx::request_change_zone(alt));
        return Some(format!(
            "Reset Xmap tự động (cấp 1) tại M{} -> M{}: đổi sang K{}",
            st.map_id, dst, alt
        ));
    }

    let map_w = st.map_grid.as_ref().map(|g| g.pxw()).unwrap_or(1200);
    let mid_x = (map_w / 2).clamp(120, (map_w - 120).max(120));
    let safe_y = st
        .map_grid
        .as_ref()
        .map(|g| g.find_floor_y(&st.tile_types, mid_x, st.cy))
        .unwrap_or(st.cy);
    teleport_to_capped(st, mid_x, safe_y, true, 96, out);
    Some(format!(
        "Reset Xmap tự động (cấp {}) tại M{} -> M{}: xóa phạt + nhích gỡ kẹt",
        nav.reset.reset_count, st.map_id, dst
    ))
}

pub fn should_hard_restart(nav: &Navigator, st: &SessionState, now_ms: i64) -> bool {
    nav.is_busy()
        && !st.is_training_map()
        && !st.transport_pending
        && st.captcha.is_none()
        && nav.reset.reset_count >= 2
        && nav.get_stuck_travel_sec(st.map_id, now_ms) >= HARD_RESTART_STUCK_SEC
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn two_tier_soft_reset_then_hard_restart() {
        let mut nav = Navigator::default();
        let mut st = SessionState::default();
        st.map_id = 20;
        st.zone_id = 0;
        st.cx = 205;
        st.cy = 299;
        nav.goto(15, 20);
        nav.same_map_travel_id = Some(20);
        nav.same_map_travel_since_ms = 1_000;
        nav.penalties.insert((20, 18), 99_000);

        let mut out = Vec::new();
        assert!(try_soft_reset(&mut nav, &mut st, 20_000, &mut out).is_none());
        let m1 = try_soft_reset(&mut nav, &mut st, 31_000, &mut out).expect("tier 1");
        assert!(m1.contains("cấp 1"));
        assert!(nav.penalties.is_empty());
        assert_eq!(nav.reset.reset_count, 1);

        out.clear();
        let m2 = try_soft_reset(&mut nav, &mut st, 55_000, &mut out).expect("tier 2");
        assert!(m2.contains("cấp 2"));
        assert!(should_hard_restart(&nav, &st, 68_000));

        nav.on_map_loaded(18, 69_000);
        assert_eq!(nav.reset.reset_count, 0);
    }
}
