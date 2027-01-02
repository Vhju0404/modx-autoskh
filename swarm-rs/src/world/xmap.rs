use std::collections::HashMap;

use crate::proto::codec::Packet;
use crate::proto::tx;
use crate::state::SessionState;
use crate::text::fold_vi;
use crate::world::capsule::{CapsuleNav, CapsuleStep};
use crate::world::graph::{route_cost, EdgeKind, MapGraph, PortalSide, RouteEdge};
use crate::world::shared::{is_air_map, is_offline_map, SharedWorld};
pub use crate::world::xmap_move::{
    compute_portal_target, instant_blink_to, is_at_drop_threshold, is_inside_wp,
    is_reset_point_settling, is_tdlt_blink_paused, move_toward, move_toward_ex, step_tdlt_blink,
    teleport_to, teleport_to_capped,
};

const MISSING_NPC_FAST_FAIL_MS: i64 = 950;

/// Per-session navigation controller:
/// - Tile-grid BFS (`pathfind.rs`) + bounded hops (`<= 96px` ground, `<= 48px` near portal / after RESET_POINT)
/// - TĐLT single-hop fast nav (`nav_fast.rs`) with automatic fallback on RESET_POINT
/// - Progress-based stall detection + adaptive hard timeout (16..26s by map width — zero 6.5s false loops!)
/// - 4-mode portal probing + zone resync + 2-tier Xmap stuck reset (`xmap_reset.rs`)
#[derive(Default)]
pub struct Navigator {
    pub target_map: Option<u16>,
    pub route: Vec<RouteEdge>,
    pub step_idx: usize,
    pub step_started_ms: i64,
    pub last_move_ms: i64,
    pub last_change_req_ms: i64,
    pub last_npc_ms: i64,
    pub step_stalls: u8,
    pub replan_count: u8,
    pub portal_probe_mode: u8,
    pub zone_resync_count: u8,
    pub last_zone_resync_ms: i64,
    pub npc_menu_step: usize,
    pub menu_opened_ms: i64,
    pub rp_probed: bool,
    pub last_progress_ms: i64,
    pub last_progress_x: i16,
    pub last_progress_y: i16,
    pub drop_nudge_dir: i8,
    pub same_map_travel_id: Option<u16>,
    pub same_map_travel_since_ms: i64,
    pub was_cancelled: bool,
    pub last_active_tick_ms: i64,
    pub capsule: CapsuleNav,
    pub penalties: HashMap<(u16, u16), i64>,
    pub reset: crate::world::xmap_reset::XmapResetState,
}

impl Navigator {
    pub fn is_busy(&self) -> bool {
        self.target_map.is_some()
    }

    pub fn get_stuck_travel_sec(&self, cur_map: u16, now_ms: i64) -> i32 {
        if self.is_busy() && self.same_map_travel_id == Some(cur_map) && self.same_map_travel_since_ms > 0 {
            ((now_ms - self.same_map_travel_since_ms).max(0) / 1000) as i32
        } else {
            0
        }
    }

    pub fn current_step_to_map(&self) -> Option<u16> {
        self.route.get(self.step_idx).map(|e| e.to_map)
    }

    pub fn goto(&mut self, goal: u16, cur_map: u16) {
        if cur_map == goal {
            self.cancel();
            return;
        }
        // Preserve probe mode, replan counter, capsule wait and penalties while already targeting the same goal!
        if self.target_map == Some(goal) {
            return;
        }
        self.target_map = Some(goal);
        self.route.clear();
        self.step_idx = 0;
        self.step_started_ms = 0;
        self.step_stalls = 0;
        self.replan_count = 0;
        self.portal_probe_mode = 0;
        self.zone_resync_count = 0;
        self.npc_menu_step = 0;
        self.menu_opened_ms = 0;
        self.rp_probed = false;
        self.last_progress_ms = 0;
        self.last_change_req_ms = 0;
        self.drop_nudge_dir = 0;
        self.capsule.reset();
    }

    pub fn cancel(&mut self) {
        self.target_map = None;
        self.route.clear();
        self.step_idx = 0;
        self.step_started_ms = 0;
        self.step_stalls = 0;
        self.replan_count = 0;
        self.portal_probe_mode = 0;
        self.zone_resync_count = 0;
        self.npc_menu_step = 0;
        self.menu_opened_ms = 0;
        self.rp_probed = false;
        self.last_progress_ms = 0;
        self.drop_nudge_dir = 0;
        self.was_cancelled = true;
        self.capsule.reset();
    }

    pub fn on_map_loaded(&mut self, map_id: u16, now_ms: i64) {
        self.reset.on_map_loaded();
        self.last_change_req_ms = 0;
        self.step_stalls = 0;
        self.portal_probe_mode = 0;
        self.zone_resync_count = 0;
        self.npc_menu_step = 0;
        self.menu_opened_ms = 0;
        self.rp_probed = false;
        self.last_progress_ms = now_ms;
        self.drop_nudge_dir = 0;
        self.capsule.on_map_changed();
        self.same_map_travel_id = Some(map_id);
        self.same_map_travel_since_ms = if self.is_busy() { now_ms } else { 0 };
        if self.target_map == Some(map_id) {
            self.same_map_travel_since_ms = 0;
            self.cancel();
            return;
        }
        if let Some(edge) = self.route.get(self.step_idx) {
            if edge.to_map == map_id {
                self.step_idx += 1;
                self.step_started_ms = now_ms;
                return;
            }
        }
        self.route.clear();
        self.step_idx = 0;
        self.step_started_ms = now_ms;
    }

    pub fn penalize_current_edge(&mut self, cur_map: u16, now_ms: i64, dur_ms: i64) {
        if let Some(edge) = self.route.get(self.step_idx) {
            if edge.from_map == cur_map && edge.kind != EdgeKind::DropCoord {
                self.penalties.insert((edge.from_map, edge.to_map), now_ms + dur_ms);
            }
        }
        self.route.clear();
        self.step_idx = 0;
        self.step_started_ms = now_ms;
    }

    pub fn tick(
        &mut self,
        st: &mut SessionState,
        graph: &MapGraph,
        world: &SharedWorld,
        now_ms: i64,
    ) -> Vec<Packet> {
        let mut out = Vec::new();
        let goal = match self.target_map {
            Some(g) => g,
            None => return out,
        };
        if st.map_id == goal {
            self.same_map_travel_since_ms = 0;
            self.cancel();
            return out;
        }
        let stale_after_cancel =
            self.was_cancelled && self.last_active_tick_ms > 0 && now_ms - self.last_active_tick_ms >= 15_000;
        self.was_cancelled = false;
        self.last_active_tick_ms = now_ms;
        if self.same_map_travel_id != Some(st.map_id) || self.same_map_travel_since_ms == 0 || stale_after_cancel {
            self.same_map_travel_id = Some(st.map_id);
            self.same_map_travel_since_ms = now_ms;
        }
        if st.transport_pending {
            self.step_started_ms = now_ms;
            self.last_progress_ms = now_ms;
            return out;
        }
        if st.is_loading_map
            || st.is_die
            || now_ms - st.map_entered_ms < crate::world::nav_fast::map_load_settle_ms(st, now_ms)
        {
            return out;
        }
        if st.last_reset_point_ms > 0 && now_ms - st.last_reset_point_ms < 350 {
            return out;
        }

        let need_plan = self.route.is_empty()
            || self.step_idx >= self.route.len()
            || self.route[self.step_idx].from_map != st.map_id;
        if need_plan {
            if let Some(p) = graph.find_path_with_task(
                st.map_id,
                goal,
                st.gender,
                st.task.task_id,
                &self.penalties,
                now_ms,
            ) {
                self.route = p;
                self.step_idx = 0;
                self.step_started_ms = now_ms;
                self.step_stalls = 0;
                self.last_progress_ms = now_ms;
                self.last_progress_x = st.cx;
                self.last_progress_y = st.cy;
            } else {
                self.route.clear();
                self.step_idx = 0;
            }
        }

        // Capsule (`194/193`) shortcut before walking long/inter-planet routes
        let walk_remain = self.route.len().saturating_sub(self.step_idx);
        let walk_cost = if self.step_idx < self.route.len() {
            route_cost(&self.route[self.step_idx..])
        } else {
            0
        };
        let npc_menu_active = self.menu_opened_ms > 0 || st.menu.is_some();
        if self.capsule.is_waiting() || !npc_menu_active {
            match self.capsule.try_step(
                st,
                goal,
                walk_remain,
                walk_cost,
                graph,
                world,
                &self.penalties,
                now_ms,
                &mut out,
            ) {
                CapsuleStep::Waiting => return out,
                CapsuleStep::Jumped => {
                    self.last_change_req_ms = now_ms;
                    self.step_started_ms = now_ms;
                    self.last_progress_ms = now_ms;
                    return out;
                }
                CapsuleStep::None => {}
            }
        }

        if self.route.is_empty() || self.step_idx >= self.route.len() {
            self.cancel();
            return out;
        }

        let edge = match self.route.get(self.step_idx).cloned() {
            Some(e) => e,
            None => return out,
        };

        if self.last_progress_ms == 0 {
            self.last_progress_ms = now_ms;
            self.last_progress_x = st.cx;
            self.last_progress_y = st.cy;
        } else if (st.cx - self.last_progress_x).abs() + (st.cy - self.last_progress_y).abs() >= 24 {
            self.last_progress_x = st.cx;
            self.last_progress_y = st.cy;
            self.last_progress_ms = now_ms;
        }

        let sole_exit = edge.kind == EdgeKind::DropCoord || graph.outgoing_count(edge.from_map, st.gender) <= 1;

        if st.reset_point_count >= 10 && edge.kind == EdgeKind::Portal {
            st.reset_point_count = 0;
            self.rp_probed = false;
            self.portal_probe_mode = (self.portal_probe_mode + 1) % 4;
            if !sole_exit {
                self.penalties.insert((edge.from_map, edge.to_map), now_ms + 30_000);
                self.route.clear();
                self.step_idx = 0;
                self.replan_count = self.replan_count.saturating_add(1);
                if self.replan_count > 3 {
                    self.cancel();
                }
            }
            return out;
        }
        if st.reset_point_count >= 4 && edge.kind == EdgeKind::Portal && !self.rp_probed {
            self.rp_probed = true;
            self.portal_probe_mode = (self.portal_probe_mode + 1) % 4;
        }

        let map_w = st.map_grid.as_ref().map(|g| g.pxw() as i64).unwrap_or(1200);
        let hard_timeout_ms = ((map_w / 100) * 320 + 8_000).clamp(16_000, 26_000);
        let no_progress = self.last_progress_ms > 0 && now_ms - self.last_progress_ms >= 5_500;
        let hard_timeout = self.step_started_ms > 0 && now_ms - self.step_started_ms >= hard_timeout_ms;

        if no_progress || hard_timeout {
            self.step_stalls = self.step_stalls.saturating_add(1);
            self.step_started_ms = now_ms;
            self.last_progress_ms = now_ms;
            self.last_change_req_ms = 0;
            self.npc_menu_step = 0;
            self.menu_opened_ms = 0;

            if edge.kind == EdgeKind::DropCoord {
                self.drop_nudge_dir = if self.drop_nudge_dir >= 0 { -1 } else { 1 };
                let aim_x = if edge.target_x > 0 { edge.target_x } else { 100 };
                let map_h = st.map_grid.as_ref().map(|g| g.pxh()).unwrap_or(600);
                let nudge_x = if (st.cx - aim_x).abs() > 72 {
                    aim_x
                } else {
                    (aim_x + (self.drop_nudge_dir as i16) * 28).clamp(24, (map_w as i16 - 24).max(24))
                };
                let safe_y = (st.cy - 24).clamp(24, (map_h - 60).max(24));
                teleport_to_capped(st, nudge_x, safe_y, false, 64, &mut out);
                return out;
            }

            if self.step_stalls == 1 && edge.kind == EdgeKind::Portal {
                self.portal_probe_mode = (self.portal_probe_mode + 1) % 4;
                let away_x = if st.cx > 140 { st.cx - 84 } else { st.cx + 84 };
                teleport_to_capped(st, away_x, st.cy, true, 84, &mut out);
                return out;
            }
            if self.step_stalls >= 2 {
                self.portal_probe_mode = (self.portal_probe_mode + 1) % 4;
                if edge.kind == EdgeKind::Portal
                    && !is_offline_map(st.map_id)
                    && self.zone_resync_count < 1
                    && now_ms - self.last_zone_resync_ms >= 15_000
                {
                    self.last_zone_resync_ms = now_ms;
                    self.zone_resync_count += 1;
                    self.step_stalls = 0;
                    let alt = if st.zone_id == 0 { 1 } else { 0 };
                    out.push(tx::request_change_zone(alt));
                    return out;
                }
                if !sole_exit {
                    self.penalties.insert((edge.from_map, edge.to_map), now_ms + 30_000);
                    self.route.clear();
                    self.step_idx = 0;
                    self.replan_count = self.replan_count.saturating_add(1);
                    if self.replan_count > 3 {
                        self.cancel();
                    }
                } else {
                    self.step_stalls = 0;
                }
                return out;
            }
        }

        match edge.kind {
            EdgeKind::Portal => self.step_portal(st, &edge, world, now_ms, &mut out),
            EdgeKind::DropCoord => self.step_drop(st, &edge, now_ms, &mut out),
            EdgeKind::NpcMenu => self.step_npc(st, &edge, now_ms, &mut out),
        }
        out
    }

    fn step_portal(
        &mut self,
        st: &mut SessionState,
        edge: &RouteEdge,
        world: &SharedWorld,
        now_ms: i64,
        out: &mut Vec<Packet>,
    ) {
        let dst_name_fold = fold_vi(&world.map_name(edge.to_map));
        let map_w = st.map_grid.as_ref().map(|g| g.pxw()).unwrap_or(1200);

        let mut chosen = None;
        for wp in &st.waypoints {
            if !dst_name_fold.is_empty() && fold_vi(&wp.name).contains(&dst_name_fold) {
                chosen = Some(wp.clone());
                break;
            }
        }
        if chosen.is_none() {
            chosen = match edge.side {
                PortalSide::Left => st.waypoints.iter().min_by_key(|w| w.min_x).cloned(),
                PortalSide::Right => st.waypoints.iter().max_by_key(|w| w.max_x).cloned(),
                PortalSide::Center | PortalSide::Auto => {
                    st.waypoints.iter().find(|w| w.is_enter).or_else(|| st.waypoints.first()).cloned()
                }
            };
        }

        let Some(wp) = chosen else { return };
        let prelim_x = compute_portal_target(
            wp.min_x,
            wp.min_y,
            wp.max_x,
            wp.max_y,
            wp.is_enter,
            wp.is_offline,
            map_w,
            wp.max_y,
            self.portal_probe_mode,
        )
        .0;
        let floor_y = st
            .map_grid
            .as_ref()
            .map(|g| g.find_floor_y(&st.tile_types, prelim_x, wp.max_y))
            .unwrap_or(wp.max_y);
        let (tx, ty) = compute_portal_target(
            wp.min_x,
            wp.min_y,
            wp.max_x,
            wp.max_y,
            wp.is_enter,
            wp.is_offline,
            map_w,
            floor_y,
            self.portal_probe_mode,
        );

        if st.cy <= 24 && ty > 48 && !is_air_map(st.map_id) {
            if now_ms - self.last_move_ms >= 150 {
                self.last_move_ms = now_ms;
                let fy_here = st
                    .map_grid
                    .as_ref()
                    .map(|g| g.find_floor_y(&st.tile_types, st.cx, ty))
                    .unwrap_or(ty);
                teleport_to_capped(st, st.cx, fy_here, false, 96, out);
            }
            return;
        }

        if now_ms - self.last_change_req_ms < 1050 {
            return;
        }

        let inside_before = is_inside_wp(st.cx, st.cy, &wp, st.map_id);
        let aligned = inside_before
            && (self.portal_probe_mode == 0 || ((st.cx - tx).abs() <= 6 && (st.cy - ty).abs() <= 12));
        if !aligned {
            if now_ms - self.last_move_ms < 155 {
                return;
            }
            self.last_move_ms = now_ms;
            let near_portal = (st.cx - tx).abs() <= 140 && (st.cy - ty).abs() <= 140;
            let hop_cap = if st.reset_point_count >= 2 || near_portal { 48 } else { 96 };
            let moved_done = crate::world::nav_fast::fast_nav_move_to(st, tx, ty, false, hop_cap, now_ms, out);
            if !moved_done {
                return;
            }
        } else {
            let on_air = st
                .map_grid
                .as_ref()
                .map(|g| g.tile_type_at_pixel(&st.tile_types, st.cx, st.cy) == 0)
                .unwrap_or(false);
            out.push(tx::char_move(on_air, st.cx, Some(st.cy)));
            st.cx_send = st.cx;
            st.cy_send = st.cy;
        }

        if is_inside_wp(st.cx, st.cy, &wp, st.map_id) {
            self.last_change_req_ms = now_ms;
            let use_offline = wp.is_offline || is_offline_map(edge.to_map) || st.is_training_map();
            if use_offline {
                out.push(tx::get_map_offline());
            } else {
                out.push(tx::request_change_map());
            }
        }
    }

    fn step_drop(
        &mut self,
        st: &mut SessionState,
        edge: &RouteEdge,
        now_ms: i64,
        out: &mut Vec<Packet>,
    ) {
        if is_air_map(st.map_id) && st.type_pk != 0 && self.step_started_ms > 0 && now_ms - self.step_started_ms < 2200 {
            return;
        }
        if now_ms - self.last_change_req_ms < 950 {
            return;
        }
        let map_w = st.map_grid.as_ref().map(|g| g.pxw()).unwrap_or(600);
        let map_h = st.map_grid.as_ref().map(|g| g.pxh()).unwrap_or(600);
        let base_x = if edge.target_x > 0 { edge.target_x } else { map_w / 2 };
        let tx = (base_x + (self.drop_nudge_dir as i16) * 28).clamp(24, (map_w - 24).max(24));
        let ty = if is_air_map(st.map_id) && map_h > 48 {
            map_h - 24
        } else {
            edge.target_y.max(24)
        };

        let air = is_air_map(st.map_id);
        let at_drop = is_at_drop_threshold(st.cx, st.cy, tx, ty, map_h, air);
        if !at_drop {
            if now_ms - self.last_move_ms < 140 {
                return;
            }
            self.last_move_ms = now_ms;
            let drop_hop = if st.reset_point_count >= 3 {
                30
            } else if st.reset_point_count >= 1 {
                48
            } else {
                64
            };
            let step_y = if air && (st.cx - tx).abs() > 36 && st.cy < ty - 48 { st.cy } else { ty };
            let arrived = teleport_to_capped(st, tx, step_y, false, drop_hop, out);
            if !arrived && !is_at_drop_threshold(st.cx, st.cy, tx, ty, map_h, air) {
                return;
            }
        } else {
            out.push(tx::char_move(true, st.cx, Some(st.cy)));
            st.cx_send = st.cx;
            st.cy_send = st.cy;
        }

        if is_at_drop_threshold(st.cx, st.cy, tx, ty, map_h, air) {
            self.last_change_req_ms = now_ms;
            let anchor_y = (st.cy + 1).min((map_h - 1).max(24));
            if anchor_y != st.cy {
                out.push(tx::char_move(true, st.cx, Some(anchor_y)));
                out.push(tx::char_move(true, st.cx, Some(st.cy)));
            }
            out.push(tx::request_change_map());
        }
    }

    fn step_npc(
        &mut self,
        st: &mut SessionState,
        edge: &RouteEdge,
        now_ms: i64,
        out: &mut Vec<Packet>,
    ) {
        if let Some(menu) = st.menu.clone() {
            if now_ms - self.last_npc_ms < 260 {
                return;
            }
            self.last_npc_ms = now_ms;
            let mut pick: Option<i8> = None;
            for hint in edge.menu_hints {
                if let Some((idx, _)) = menu.options.iter().enumerate().find(|(_, opt)| fold_vi(opt).contains(hint)) {
                    pick = Some(idx as i8);
                    break;
                }
            }
            if pick.is_none() && menu.options.len() == 1 && fold_vi(&menu.options[0]) == "ok" {
                pick = Some(0);
            }
            if pick.is_none() {
                let fb = edge.fallback_for_step(self.npc_menu_step);
                if fb >= 0 && (fb as usize) < menu.options.len() {
                    pick = Some(fb);
                }
            }
            if let Some(sel) = pick {
                st.menu = None;
                self.npc_menu_step = self.npc_menu_step.saturating_add(1);
                self.menu_opened_ms = now_ms;
                out.push(if menu.use_cmd22 {
                    tx::menu(menu.npc_id as i8, sel, 0)
                } else {
                    tx::confirm_menu(menu.npc_id, sel)
                });
            } else {
                st.menu = None;
                self.menu_opened_ms = 0;
                self.npc_menu_step = 0;
            }
            return;
        }

        if self.menu_opened_ms > 0 && now_ms - self.menu_opened_ms >= 1600 {
            self.menu_opened_ms = 0;
            self.npc_menu_step = 0;
        }

        if let Some(npc) = st.npcs.iter().find(|n| n.template_id as i16 == edge.npc_id).cloned() {
            if (st.cx - npc.x).abs() > 60 || (st.cy - npc.y).abs() > 60 {
                if now_ms - self.last_move_ms >= 125 {
                    self.last_move_ms = now_ms;
                    let hop = if st.reset_point_count >= 2 { 48 } else { 96 };
                    crate::world::nav_fast::fast_nav_move_to(st, npc.x, npc.y, true, hop, now_ms, out);
                }
                return;
            }
            if self.menu_opened_ms == 0 && now_ms - self.last_npc_ms >= 650 {
                self.last_npc_ms = now_ms;
                self.menu_opened_ms = now_ms;
                self.npc_menu_step = 0;
                st.last_opened_npc_id = edge.npc_id;
                out.push(tx::open_menu(edge.npc_id));
            }
        } else if self.menu_opened_ms == 0 && now_ms - st.map_entered_ms >= MISSING_NPC_FAST_FAIL_MS {
            self.penalties.insert((edge.from_map, edge.to_map), now_ms + 45_000);
            self.route.clear();
            self.step_idx = 0;
            self.step_stalls = 0;
            self.replan_count = self.replan_count.saturating_add(1);
            if self.replan_count > 4 {
                self.cancel();
            }
        }
    }
}
