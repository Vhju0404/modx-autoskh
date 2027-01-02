//! Store/Sell trips, Zone selection, AIMD AutoPacer Combat, Cluster Positioning,
//! AirHoverKeep, 3-Miss Blacklist, Unified 2-Tick LootPick, Pet Wiggle & Watchdog for `BotFsm`.

use std::sync::Arc;

use crate::bot::combat_helper::{
    can_tdlt_stand_still_for_mob, compute_cluster_stand_x, compute_combat_stand_y,
    compute_effective_vertical_range, compute_flying_stand_x, effective_skill_range,
    fire_fast_attack, is_fly_mob, is_mob_alive_for_combat, is_safe_town_or_npc_map, mob_anchor,
    pick_attack_skill, pick_best_mob,
};
use crate::bot::fsm::{is_box_full, BotEvent, BotFsm};
use crate::bot::shop::use_bag_item_pkt;
use crate::bot::tuner::ShotOutcome;
use crate::proto::codec::Packet;
use crate::proto::tx;
use crate::state::{MobState, SessionState};
use crate::text::fold_vi;
use crate::world::graph::MapGraph;
use crate::world::shared::SharedWorld;
use crate::world::xmap::{move_toward, move_toward_ex, step_tdlt_blink};

const SHOP_SELL_NPC_IDS: [i8; 4] = [16, 7, 8, 9]; // Uron, Bunma, Dende, Appule (never Spaceship 10/11/12!)
const MOB_BLACKLIST_MS: i64 = 3_500;

impl BotFsm {
    pub(crate) fn tick_store_home(
        &mut self,
        st: &mut SessionState,
        graph: &MapGraph,
        world: &Arc<SharedWorld>,
        now_ms: i64,
        pkts: &mut Vec<Packet>,
        evs: &mut Vec<BotEvent>,
    ) {
        if self.store_start_ms == 0 {
            self.store_start_ms = now_ms;
        }
        if now_ms - self.store_start_ms > 75_000 {
            self.is_store_mode = false;
            self.store_cd_until = now_ms + 120_000;
            return;
        }
        if st.is_in_private_map_at(now_ms) {
            if self.last_ticket_ms == 0 || now_ms - self.last_ticket_ms >= 3000 {
                self.last_ticket_ms = now_ms;
                if let Some(p) = use_bag_item_pkt(st, 1825) {
                    pkts.push(p);
                }
            }
            self.set_state("STORE", "Rời map riêng về nhà cất đồ");
            return;
        }
        let home = (st.gender.clamp(0, 2) as u16) + 21;
        if st.map_id != home {
            self.drive_nav_to(home, "STORE", "Về nhà cất đồ SKH/Sao", st, graph, world, now_ms, pkts, evs);
            return;
        }
        if is_box_full(st) {
            self.handle_box_full(st, now_ms, evs);
            return;
        }
        if now_ms - self.last_bag_op_ms < 650 {
            return;
        }
        for i in (0..st.bag.len()).rev() {
            if let Some(it) = st.bag[i].clone() {
                if self.bag_cache.should_store(&it, i, world, &self.profile) {
                    self.last_bag_op_ms = now_ms;
                    self.bag_cache.record_store(&it, i);
                    let idx = if it.index_ui >= 0 { it.index_ui } else { i as i8 };
                    pkts.push(tx::get_item(1, idx));
                    self.set_state("STORE", &format!("Cất rương #{}", it.template_id));
                    return;
                }
            }
        }
        self.is_store_mode = false;
        self.set_state("TRAVEL", "Cất rương xong");
    }

    pub(crate) fn tick_exit_home(
        &mut self,
        st: &mut SessionState,
        graph: &MapGraph,
        world: &SharedWorld,
        now_ms: i64,
        pkts: &mut Vec<Packet>,
    ) {
        if self.home_entered_ms == 0 {
            self.home_entered_ms = now_ms;
        }
        self.set_state("TRAVEL", "Thu đậu & ra khỏi nhà");
        if st.free_bag_slots() > 0
            && st.magic_tree.present
            && st.magic_tree.curr_peas > 0
            && (self.last_home_harvest_ms == 0 || now_ms - self.last_home_harvest_ms >= 800)
        {
            self.last_home_harvest_ms = now_ms;
            pkts.push(tx::open_menu(4));
            pkts.push(tx::confirm_menu(4, 0));
            if now_ms - self.home_entered_ms < 1800 {
                return;
            }
        }
        let village = match st.gender {
            0 => 0u16,
            1 => 7u16,
            _ => 14u16,
        };
        self.nav.goto(village, st.map_id);
        let nav_pkts = self.nav.tick(st, graph, world, now_ms);
        if !nav_pkts.is_empty() {
            pkts.extend(nav_pkts);
            return;
        }
        if let Some(wp) = st.waypoints.first().cloned() {
            let tx = (wp.min_x + wp.max_x) / 2;
            let ty = wp.max_y;
            if (st.cx - tx).abs() > 16 || (st.cy - ty).abs() > 24 {
                move_toward(st, tx, ty, 240, true, now_ms, &mut self.last_combat_move_ms, pkts);
                return;
            }
        }
        if self.last_home_exit_ms == 0 || now_ms - self.last_home_exit_ms >= 700 {
            self.last_home_exit_ms = now_ms;
            pkts.push(tx::get_map_offline());
        }
    }

    pub(crate) fn tick_sell_trash(
        &mut self,
        st: &mut SessionState,
        graph: &MapGraph,
        world: &Arc<SharedWorld>,
        now_ms: i64,
        pkts: &mut Vec<Packet>,
        evs: &mut Vec<BotEvent>,
    ) {
        if self.sell_start_ms == 0 {
            self.sell_start_ms = now_ms;
        }
        if now_ms - self.sell_start_ms > 75_000 {
            self.is_sell_mode = false;
            st.close_shop();
            self.sell_cd_until = now_ms + 120_000;
            return;
        }
        if st.is_in_private_map_at(now_ms) {
            if self.last_ticket_ms == 0 || now_ms - self.last_ticket_ms >= 3000 {
                self.last_ticket_ms = now_ms;
                if let Some(p) = use_bag_item_pkt(st, 1825) {
                    pkts.push(p);
                }
            }
            self.set_state("SELL", "Rời map riêng bán rác");
            return;
        }
        let sell_map = (st.gender.clamp(0, 2) as u16) + 24;
        if st.map_id != sell_map {
            let lbl = format!("Sang Map {} bán rác", sell_map);
            self.drive_nav_to(sell_map, "SELL", &lbl, st, graph, world, now_ms, pkts, evs);
            return;
        }
        if let Some((stype, sid)) = st.pending_sale_confirm.take() {
            self.last_bag_op_ms = now_ms;
            pkts.push(tx::sale_item(1, stype, sid));
            self.set_state("SELL", &format!("Xác nhận bán #{}", sid));
            return;
        }
        if st.shop_open {
            if now_ms - self.last_bag_op_ms < 650 {
                return;
            }
            for i in (0..st.bag.len()).rev() {
                if let Some(it) = st.bag[i].clone() {
                    if self.bag_cache.should_sell(&it, i, world, &self.profile) {
                        self.last_bag_op_ms = now_ms;
                        self.bag_cache.record_sell(&it, i);
                        let idx = if it.index_ui >= 0 { it.index_ui as i16 } else { i as i16 };
                        pkts.push(tx::sale_item(0, 1, idx));
                        self.set_state("SELL", &format!("Bán rác #{}", it.template_id));
                        return;
                    }
                }
            }
            self.is_sell_mode = false;
            st.close_shop();
            self.set_state("TRAVEL", "Đã bán sạch rác");
            return;
        }
        if let Some(menu) = st.menu.take() {
            let idx = menu
                .options
                .iter()
                .position(|o| fold_vi(o).contains("cuahang"))
                .unwrap_or(0) as i8;
            pkts.push(tx::confirm_menu(menu.npc_id, idx));
            return;
        }
        // Always pick a real shop NPC (Uron=16, Bunma=7, Dende=8, Appule=9) — NEVER Spaceship 10/11/12!
        if let Some(npc) = st
            .npcs
            .iter()
            .find(|n| SHOP_SELL_NPC_IDS.contains(&n.template_id))
            .cloned()
        {
            if (st.cx - npc.x).abs() > 60 || (st.cy - npc.y).abs() > 60 {
                if now_ms - self.last_combat_move_ms >= 130 {
                    self.last_combat_move_ms = now_ms;
                    let hop = if st.reset_point_count >= 2 { 48 } else { 96 };
                    crate::world::nav_fast::fast_nav_move_to(st, npc.x, npc.y, true, hop, now_ms, pkts);
                }
                self.set_state("SELL", &format!("Đi tới NPC bán đồ #{}", npc.template_id));
                return;
            }
            if self.last_bag_op_ms == 0 || now_ms - self.last_bag_op_ms >= 1200 {
                self.last_bag_op_ms = now_ms;
                st.last_opened_npc_id = npc.template_id as i16;
                pkts.push(tx::open_menu(npc.template_id as i16));
            }
        } else if self.last_bag_op_ms == 0 || now_ms - self.last_bag_op_ms >= 1200 {
            self.last_bag_op_ms = now_ms;
            st.last_opened_npc_id = 16;
            pkts.push(tx::open_menu(16));
        }
    }

    pub(crate) fn tick_zone(&mut self, st: &SessionState, now_ms: i64, pkts: &mut Vec<Packet>) -> bool {
        if is_safe_town_or_npc_map(st.map_id) {
            return false;
        }
        if self.waiting_zone_cb {
            if st.zones_updated_ms >= self.last_zone_ask_ms && !st.zones.is_empty() {
                self.waiting_zone_cb = false;
                if let Some(best) = self.pick_best_empty_zone(st, now_ms) {
                    self.last_zone_req_ms = now_ms;
                    self.last_exp_ms = now_ms;
                    pkts.push(tx::request_change_zone(best));
                    self.set_state("ZONE", &format!("Đổi sang khu vắng K{}", best));
                    return true;
                }
                self.has_switched_no_exp = false;
            } else if now_ms - self.last_zone_ask_ms >= 8_000 {
                self.waiting_zone_cb = false;
            }
        }
        if let Some(req) = self.pending_zone_switch.take() {
            if req >= 0 && req != st.zone_id {
                self.last_zone_req_ms = now_ms;
                pkts.push(tx::request_change_zone(req));
                self.set_state("ZONE", &format!("Đổi sang K{}", req));
                return true;
            }
            self.ask_zone_list_inner(st, now_ms, pkts, "Quét khu vắng...", true);
            return true;
        }
        let is_fixed = self.override_zone_mode == "fixed"
            || (self.override_zone_mode == "profile" && self.profile.zone_strategy == "fixed");
        if is_fixed {
            let fz = if self.override_zone_mode == "fixed" {
                self.override_zone_id
            } else {
                self.profile.fixed_zone_id as i8
            };
            if st.zone_id != fz
                && now_ms - st.map_entered_ms >= 8000
                && (self.last_zone_req_ms == 0 || now_ms - self.last_zone_req_ms >= 12_000)
            {
                self.last_zone_req_ms = now_ms;
                pkts.push(tx::request_change_zone(fz));
                self.set_state("ZONE", &format!("Vào K{}", fz));
                return true;
            }
            return false;
        }
        let others = st.count_other_players() as i32;
        if self.profile.max_players_zone > 0
            && others >= self.profile.max_players_zone
            && now_ms - st.map_entered_ms >= 8000
            && (self.last_zone_req_ms == 0 || now_ms - self.last_zone_req_ms >= 12_000)
        {
            self.ask_zone_list(st, now_ms, pkts, "Khu đông -> tìm khu vắng");
        }
        false
    }

    pub(crate) fn tick_combat_and_pick(
        &mut self,
        st: &mut SessionState,
        world: &SharedWorld,
        now_ms: i64,
        note: &str,
        pkts: &mut Vec<Packet>,
    ) {
        self.set_state("FARM", note);

        // Reconcile 16-slot FIFO AutoPacer against server-authoritative `hit_confirm_count`
        let auto_mode = self.profile.attack_pace_mode.eq_ignore_ascii_case("auto");
        let in_warmup = st.map_entered_ms > 0 && now_ms - st.map_entered_ms < 2_500;
        let recent_rp = st.last_reset_point_ms > 0 && now_ms - st.last_reset_point_ms < 1_500;
        let synced = self.pacer.sync_confirmations(
            now_ms,
            st.hit_confirm_count,
            st.last_hit_confirm_ms,
            &st.mobs,
            auto_mode,
            in_warmup || recent_rp,
        );
        for oc in synced {
            match oc {
                ShotOutcome::Confirmed => {
                    self.same_mob_miss_count = 0;
                    self.consecutive_zero_hit_mobs = 0;
                    self.record_exp_hit(now_ms);
                }
                ShotOutcome::Corpse => {
                    self.same_mob_miss_count = 0;
                }
                ShotOutcome::Unack => {
                    if self.last_hit_mob_id.is_some() {
                        self.same_mob_miss_count = self.same_mob_miss_count.saturating_add(1);
                    }
                }
            }
        }

        // Zero-hit circuit breaker: pause 3.5s after 3 consecutive 0-hit mobs (prevents bay-không-đánh lockouts)
        if self.combat_backoff_until_ms > 0 && now_ms < self.combat_backoff_until_ms {
            self.set_state("FARM", "Tạm nghỉ 3.5s (chống kẹt 0 dame)");
            return;
        }

        // Clear mob blacklist immediately (`0ms`) when server respawns a mob (`cmd=-13`)
        for mid in st.respawned_mob_ids.drain(..) {
            self.mob_blacklist.remove(&mid);
        }
        if !self.mob_blacklist.is_empty() {
            self.mob_blacklist.retain(|_, &mut until| until > now_ms);
        }

        let tdlt_on = st.is_tdlt_active(now_ms);
        let has_mob_near = st
            .mobs
            .iter()
            .any(|m| is_mob_alive_for_combat(m) && (st.cx - m.x).abs() <= 160 && (st.cy - m.y).abs() <= 80);

        // 1. Unified 2-tick SSOT LootPick (close <= 36px, remote ONLY with Bùa Thu Hút, 100/220ms settle)
        let loot_res = self.loot.tick_combat_loot(
            st,
            &self.profile,
            world,
            now_ms,
            tdlt_on,
            st.has_thu_hut,
            has_mob_near,
            pkts,
        );
        if loot_res.is_busy() {
            self.pacer.clear_pending_preserve_confirmed(st.last_hit_confirm_ms);
            return;
        }

        // Pet mode: move to fixed (coord_x, coord_y) if set; wake lazy pet on complaint; otherwise wiggle
        if self.profile.is_pet_mode() {
            if self.coord_x > 0 && self.coord_y > 0 && ((st.cx - self.coord_x).abs() > 28 || (st.cy - self.coord_y).abs() > 36) {
                move_toward(st, self.coord_x, self.coord_y, 96, true, now_ms, &mut self.last_combat_move_ms, pkts);
                return;
            }
            if now_ms >= self.pet_wake_until_ms {
                if self.profile.pet_wiggle && (self.last_wiggle_ms == 0 || now_ms - self.last_wiggle_ms >= 2800) {
                    self.last_wiggle_ms = now_ms;
                    self.wiggle_dir = -self.wiggle_dir;
                    let nx = (st.cx + self.wiggle_dir * 18).max(24);
                    st.cx = nx;
                    st.cx_send = nx;
                    pkts.push(tx::char_move(false, nx, Some(st.cy)));
                }
                return;
            }
        }

        // Count 1-shot kill on previously attacked mob so hits_per_min & NoExp stay exact
        if let Some(prev_id) = self.last_hit_mob_id {
            if st.mobs.iter().any(|m| m.mob_id == prev_id && !is_mob_alive_for_combat(m)) {
                self.record_exp_hit(now_ms);
                self.last_hit_mob_id = None;
                self.same_mob_miss_count = 0;
            }
        }

        // Build owned alive candidate pool (typically 3-10 mobs) so `st` is free for mutable ops below
        let all_alive: Vec<MobState> = st.mobs.iter().filter(|m| is_mob_alive_for_combat(m)).cloned().collect();
        if all_alive.is_empty() {
            self.pacer.clear_pending_preserve_confirmed(st.last_hit_confirm_ms);
            self.locked_mob_id = None;
            self.last_hit_mob_id = None;
            self.same_mob_miss_count = 0;
            self.handle_empty_mobs_watchdog(st, now_ms, pkts);
            return;
        }
        self.empty_mob_since_ms = 0;
        self.empty_mob_resync_sent = false;

        let filtered_alive: Vec<&MobState> = all_alive
            .iter()
            .filter(|m| !self.mob_blacklist.contains_key(&m.mob_id))
            .collect();
        let all_refs: Vec<&MobState> = all_alive.iter().collect();
        let pool: &[&MobState] = if filtered_alive.is_empty() { &all_refs } else { &filtered_alive };

        // Pick skill range first using AutoPacer + Lock-Until-Dead + 2-phase cluster mob selection
        let probe_mob = pool[0];
        let (probe_ready, probe_ref) = pick_attack_skill(st, &self.profile, world, &self.pacer, probe_mob, now_ms);
        let (pick_rx, pick_ry) = effective_skill_range(probe_ready.as_ref().or(probe_ref.as_ref()));
        let tdlt_blink = tdlt_on && self.profile.tele_to_mob_tdlt;

        let mob = match pick_best_mob(st, pool, self.locked_mob_id, pick_rx, pick_ry, tdlt_blink) {
            Some(m) => m.clone(),
            None => return,
        };

        if self.last_hit_mob_id == Some(mob.mob_id) {
            if mob.hp < self.last_hit_mob_hp {
                self.last_hit_mob_hp = mob.hp;
                self.same_mob_miss_count = 0;
                self.record_exp_hit(now_ms);
            }
        } else {
            self.last_hit_mob_id = Some(mob.mob_id);
            self.last_hit_mob_hp = mob.hp;
            self.same_mob_miss_count = 0;
        }
        self.locked_mob_id = Some(mob.mob_id);

        let mname = world.mob_name(mob.template_id);
        self.target_mob_name = if mname.is_empty() { format!("Mob#{}", mob.template_id) } else { mname };

        let (ready_sk, range_sk) = pick_attack_skill(st, &self.profile, world, &self.pacer, &mob, now_ms);
        let active_ref = ready_sk.as_ref().or(range_sk.as_ref());
        let (rx, ry_base) = effective_skill_range(active_ref);
        let is_fly = is_fly_mob(&mob, world);
        let ry = compute_effective_vertical_range(ry_base, is_fly);
        let (ax, ay) = mob_anchor(&mob);
        let dx = (st.cx - ax).abs();
        let dy = (st.cy - ay).abs();

        // 3-miss recovery: shortlist mob 3.5s (0ms clear on -13 respawn) + 3-mob zero-hit circuit breaker
        if self.same_mob_miss_count >= 3 && (dx <= rx && dy <= ry) {
            self.mob_blacklist.insert(mob.mob_id, now_ms + MOB_BLACKLIST_MS);
            self.consecutive_zero_hit_mobs = self.consecutive_zero_hit_mobs.saturating_add(1);
            self.locked_mob_id = None;
            self.last_hit_mob_id = None;
            self.same_mob_miss_count = 0;
            self.pacer.reset_miss_streak();
            if self.consecutive_zero_hit_mobs >= 3 {
                self.combat_backoff_until_ms = now_ms + 3_500;
                self.consecutive_zero_hit_mobs = 0;
                self.mob_blacklist.clear();
                self.pacer.on_zero_hit_breaker(now_ms);
                let is_fixed = self.override_zone_mode == "fixed"
                    || (self.override_zone_mode == "profile" && self.profile.zone_strategy == "fixed");
                if !is_fixed && !is_safe_town_or_npc_map(st.map_id) {
                    self.ask_zone_list(st, now_ms, pkts, "0 dame 3 quái liên tiếp -> đổi khu");
                }
                self.set_state("FARM", "Tạm nghỉ 3.5s (0 dame 3 quái liên tiếp)");
                return;
            }
            let map_w = st.map_grid.as_ref().map(|g| g.pxw()).unwrap_or(1200);
            let resync_x = if is_fly { compute_flying_stand_x(st.cx, mob.x, map_w, true) } else { mob.x };
            let floor_y = st.map_grid.as_ref().map(|g| g.find_floor_y(&st.tile_types, resync_x, mob.y)).unwrap_or(mob.y);
            let resync_y = compute_combat_stand_y(mob.y, floor_y, is_fly);
            move_toward_ex(st, resync_x, resync_y, 64, 160, true, now_ms, &mut self.last_combat_move_ms, pkts);
            return;
        }

        let can_stand_still = can_tdlt_stand_still_for_mob(
            tdlt_on,
            self.profile.tele_to_mob_tdlt,
            mob.template_id,
            is_fly,
            self.same_mob_miss_count,
            dx,
            dy,
            rx,
            ry,
        );

        // Approach target (stand directly on ax when rival present; bounded 96px/160ms steps when !tdlt_on)
        if !can_stand_still && (dx > rx || dy > ry) {
            self.pacer.clear_pending_preserve_confirmed(st.last_hit_confirm_ms);
            if self.mob_approach_id != Some(mob.mob_id) {
                self.mob_approach_id = Some(mob.mob_id);
                self.mob_approach_since_ms = now_ms;
            } else if now_ms - self.mob_approach_since_ms >= 4_500 {
                self.mob_blacklist.insert(mob.mob_id, now_ms + MOB_BLACKLIST_MS);
                self.locked_mob_id = None;
                self.mob_approach_id = None;
                self.mob_approach_since_ms = 0;
                return;
            }
            let map_w = st.map_grid.as_ref().map(|g| g.pxw()).unwrap_or(1200);
            let stand_x = if is_fly {
                compute_flying_stand_x(st.cx, ax, map_w, self.same_mob_miss_count >= 2)
            } else if tdlt_blink || st.has_other_rival_unit() {
                ax
            } else {
                compute_cluster_stand_x(&mob, pool, rx)
            };
            let floor_y = st
                .map_grid
                .as_ref()
                .map(|g| g.find_floor_y(&st.tile_types, stand_x, ay))
                .unwrap_or(ay);
            let stand_y = compute_combat_stand_y(ay, floor_y, is_fly);
            if tdlt_on {
                step_tdlt_blink(st, &mut self.last_combat_move_ms, stand_x, stand_y, !is_fly, now_ms, pkts);
            } else {
                move_toward_ex(st, stand_x, stand_y, 96, 160, true, now_ms, &mut self.last_combat_move_ms, pkts);
            }
            return;
        }
        self.mob_approach_id = None;
        self.mob_approach_since_ms = 0;

        // AirHoverKeep (±4px / 2.5s) while airborne fighting flying mobs
        let airborne = is_fly
            && st
                .map_grid
                .as_ref()
                .map(|g| g.tile_type_at_pixel(&st.tile_types, st.cx, st.cy) == 0)
                .unwrap_or(true);
        if self.air_hover.tick_hover_keep(st, airborne, now_ms, pkts) {
            return;
        }

        // Attack cadence strictly governed by AIMD AutoPacer + Luật 17 Non-TĐLT skill-switch separation
        let has_known_skills = range_sk.is_some();
        let fallback_cd = self
            .pacer
            .compute_cooldown_ms(0, 320, &self.profile.attack_pace_mode);
        let can_fire = if has_known_skills {
            ready_sk.is_some()
        } else {
            self.last_attack_ms == 0 || now_ms - self.last_attack_ms >= fallback_cd
        };
        if !can_fire {
            return;
        }

        if let Some(sk) = ready_sk.as_ref() {
            let switching_mid_combat = st.selected_skill_tpl >= 0 && st.selected_skill_tpl != sk.template_id as i16;
            if !tdlt_on && self.last_skill_switch_ms > 0 && now_ms - self.last_skill_switch_ms < 120 {
                return;
            }
            let min_gap = if !tdlt_on {
                if switching_mid_combat {
                    self.pacer.dynamic_floor_ms.max(415)
                } else {
                    220
                }
            } else if auto_mode || self.profile.attack_pace_mode.eq_ignore_ascii_case("turbo") {
                180
            } else {
                240
            };
            if self.last_attack_ms > 0 && now_ms - self.last_attack_ms < min_gap {
                return;
            }
            if !tdlt_on && switching_mid_combat {
                st.selected_skill_tpl = sk.template_id as i16;
                self.last_skill_switch_ms = now_ms;
                pkts.push(tx::select_skill(sk.template_id as i16));
                return;
            }
        }

        let base_cd = ready_sk.as_ref().map(|s| s.cooldown_ms).unwrap_or(320);
        let eff_cd = ready_sk
            .as_ref()
            .map(|s| self.pacer.compute_cooldown_ms(s.template_id, s.cooldown_ms, &self.profile.attack_pace_mode))
            .unwrap_or(fallback_cd);

        self.last_attack_ms = now_ms;
        if let Some(sk) = ready_sk.as_ref() {
            self.active_skill_name = if sk.name.is_empty() {
                format!("Skill#{}", sk.template_id)
            } else {
                sk.name.clone()
            };
        }
        fire_fast_attack(st, ready_sk.as_ref(), &mob, pool, tdlt_on, can_stand_still, now_ms, pkts);
        let stuck_same = self.same_mob_miss_count >= 2;
        if let Some(ShotOutcome::Unack) = self.pacer.record_attack_queued(
            now_ms,
            base_cd,
            eff_cd,
            st.last_attack_mob_ids.clone(),
            &st.mobs,
            auto_mode,
            in_warmup || recent_rp || stuck_same,
        ) {
            self.same_mob_miss_count = self.same_mob_miss_count.saturating_add(1);
        }
    }

    fn handle_empty_mobs_watchdog(&mut self, st: &SessionState, now_ms: i64, pkts: &mut Vec<Packet>) {
        if self.empty_mob_since_ms == 0 {
            self.empty_mob_since_ms = now_ms;
            self.empty_mob_resync_sent = false;
            return;
        }
        let elapsed = now_ms - self.empty_mob_since_ms;
        if elapsed >= 22_000 && !self.empty_mob_resync_sent {
            self.empty_mob_resync_sent = true;
            pkts.push(tx::finish_load_map());
        } else if elapsed >= 38_000 && !is_safe_town_or_npc_map(st.map_id) {
            self.empty_mob_since_ms = now_ms;
            self.empty_mob_resync_sent = false;
            self.ask_zone_list(st, now_ms, pkts, "Trống quái 38s -> đổi khu");
        }
    }

    pub(crate) fn check_no_exp(
        &mut self,
        st: &SessionState,
        now_ms: i64,
        allow_zone: bool,
        pkts: &mut Vec<Packet>,
        evs: &mut Vec<BotEvent>,
    ) {
        if is_safe_town_or_npc_map(st.map_id) {
            return;
        }
        if self.last_exp_ms == 0 {
            self.last_exp_ms = now_ms;
        }
        let idle = (now_ms - self.last_exp_ms) / 1000;
        // Safe floor >= 12s prevents instant zone-hop spam if profile accidentally sets no_exp_switch_sec=1
        let sw = if self.profile.no_exp_switch_sec > 0 {
            self.profile.no_exp_switch_sec.max(12) as i64
        } else {
            0
        };
        if allow_zone
            && sw > 0
            && !self.has_switched_no_exp
            && now_ms - st.map_entered_ms >= 12_000
            && idle >= sw
        {
            self.has_switched_no_exp = true;
            self.ask_zone_list(st, now_ms, pkts, &format!("{}s không nhảy TN -> đổi khu", idle));
            return;
        }
        let rst = self.profile.no_exp_restart_sec.max(40) as i64;
        if idle >= rst {
            evs.push(BotEvent::StuckRestart(format!("{}s không nhảy TN -> mở lại phiên", idle)));
        }
    }

    pub(crate) fn handle_box_full(&mut self, st: &SessionState, now_ms: i64, evs: &mut Vec<BotEvent>) {
        self.is_store_mode = false;
        let used = st.box_items.iter().filter(|s| s.is_some()).count();
        let max = st.box_items.len();
        if self.profile.on_box_full == "stop_at_home" {
            self.is_box_done_stop = true;
            evs.push(BotEvent::BoxFull(format!("Rương nhà đầy ({}/{})", used, max)));
        } else if self.profile.on_box_full == "mark_done_rotate" {
            evs.push(BotEvent::BoxFull(format!("Rương nhà đầy ({}/{})", used, max)));
            evs.push(BotEvent::RequestExit);
        } else {
            self.store_cd_until = now_ms + 300_000;
            evs.push(BotEvent::Info(format!("Rương đầy ({}/{}) — đánh tiếp", used, max)));
        }
    }

    pub(crate) fn ensure_pet_protect(&mut self, pkts: &mut Vec<Packet>) {
        if self.profile.is_pet_mode() && !self.is_pet_protect {
            self.is_pet_protect = true;
            pkts.push(tx::pet_status(1));
        }
    }

    pub(crate) fn ask_zone_list(&mut self, st: &SessionState, now_ms: i64, pkts: &mut Vec<Packet>, status: &str) {
        self.ask_zone_list_inner(st, now_ms, pkts, status, false);
    }

    fn ask_zone_list_inner(&mut self, st: &SessionState, now_ms: i64, pkts: &mut Vec<Packet>, status: &str, force: bool) {
        let min_cd = if force { 2_000 } else { 15_000 };
        if self.last_zone_ask_ms > 0 && now_ms - self.last_zone_ask_ms < min_cd {
            return;
        }
        if st.zone_id >= 0 {
            self.recent_zones.insert(st.zone_id, now_ms);
        }
        self.last_zone_ask_ms = now_ms;
        self.waiting_zone_cb = true;
        self.set_state("ZONE", status);
        pkts.push(tx::open_ui_zone());
    }

    fn pick_best_empty_zone(&self, st: &SessionState, now_ms: i64) -> Option<i8> {
        let mut best_fresh: Option<(i8, i8)> = None;
        let mut best_any: Option<(i8, i8)> = None;
        for z in &st.zones {
            if z.zone_id == st.zone_id || (z.max_players > 0 && z.num_players >= z.max_players) {
                continue;
            }
            if best_any.map(|(_, np)| z.num_players < np).unwrap_or(true) {
                best_any = Some((z.zone_id, z.num_players));
            }
            let recent = self.recent_zones.get(&z.zone_id).map(|&t| now_ms - t < 90_000).unwrap_or(false);
            if !recent {
                if z.num_players == 0 {
                    return Some(z.zone_id);
                }
                if best_fresh.map(|(_, np)| z.num_players < np).unwrap_or(true) {
                    best_fresh = Some((z.zone_id, z.num_players));
                }
            }
        }
        best_fresh.or(best_any).map(|(zid, _)| zid)
    }
}
