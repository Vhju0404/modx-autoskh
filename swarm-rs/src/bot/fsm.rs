use std::collections::HashMap;
use std::sync::Arc;

use crate::bot::combat_helper::AirHoverState;
use crate::bot::filter::{BagAttemptCache, ICON_CLOVER, ICON_TDLT, ITEM_CLOVER};
use crate::bot::loot_pick::LootPickState;
use crate::bot::maint::parse_maintenance_remaining_secs;
use crate::bot::profile::FarmProfile;
use crate::bot::shop::{has_bag_item, tdlt_minutes_in_bag, use_bag_item_pkt, use_valid_tdlt_pkt, SkhShopManager};
use crate::bot::tuner::AutoPacer;
use crate::proto::codec::Packet;
use crate::proto::tx;
use crate::state::SessionState;
use crate::text::{classify_maintenance, fold_vi, MaintenanceKind};
use crate::world::graph::MapGraph;
use crate::world::shared::SharedWorld;
use crate::world::xmap::Navigator;

#[derive(Debug, Clone)]
pub enum BotEvent {
    Info(String),
    LowGem(String),
    BoxFull(String),
    TitleAcquired(String),
    MaintNotice(String),
    MaintCountdown(i32, String),
    ServerMaintenance(String),
    StuckRestart(String),
    RequestExit,
}

pub struct BotFsm {
    pub profile: FarmProfile,
    pub override_map_id: Option<u16>,
    pub override_zone_mode: String,
    pub override_zone_id: i8,
    pub coord_x: i16,
    pub coord_y: i16,
    pub paused: bool,
    pub fsm_state: String,
    pub status_text: String,
    pub target_mob_name: String,
    pub active_skill_name: String,
    pub shop: SkhShopManager,
    pub pacer: AutoPacer,
    pub loot: LootPickState,
    pub set_deadline_ms: i64,
    pub pending_force_store: bool,
    pub pending_force_sell: bool,
    pub pending_zone_switch: Option<i8>,

    pub(crate) nav: Navigator,
    pub(crate) bag_cache: BagAttemptCache,
    pub(crate) recent_zones: HashMap<i8, i64>,
    pub(crate) mob_blacklist: HashMap<u8, i64>,
    pub(crate) air_hover: AirHoverState,
    pub(crate) last_zone_seen: i8,
    pub(crate) last_underground_recover_ms: i64,
    pub(crate) empty_mob_since_ms: i64,
    pub(crate) empty_mob_resync_sent: bool,
    pub(crate) mob_approach_id: Option<u8>,
    pub(crate) mob_approach_since_ms: i64,
    pub(crate) exp_ring: [i64; 128],
    pub(crate) exp_head: usize,
    pub(crate) last_exp_ms: i64,
    pub(crate) last_power_seen: i64,
    pub(crate) dead_since_ms: i64,
    pub(crate) last_dead_req_ms: i64,
    pub(crate) last_bean_ms: i64,
    pub(crate) last_grape_ms: i64,
    pub(crate) last_clan_bean_ms: i64,
    pub(crate) last_tdlt_ms: i64,
    pub(crate) last_clover_ms: i64,
    pub(crate) last_up_pot_ms: i64,
    pub(crate) last_bag_op_ms: i64,
    pub(crate) last_drop_ms: i64,
    pub(crate) pet_wake_until_ms: i64,
    pub(crate) last_attack_ms: i64,
    pub(crate) last_combat_move_ms: i64,
    pub(crate) last_wiggle_ms: i64,
    pub(crate) wiggle_dir: i16,
    pub(crate) locked_mob_id: Option<u8>,
    pub(crate) last_hit_mob_id: Option<u8>,
    pub(crate) last_hit_mob_hp: i64,
    pub(crate) same_mob_miss_count: u8,
    pub(crate) consecutive_zero_hit_mobs: u8,
    pub(crate) combat_backoff_until_ms: i64,
    pub(crate) last_skill_switch_ms: i64,
    pub(crate) last_zone_req_ms: i64,
    pub(crate) last_zone_ask_ms: i64,
    pub(crate) last_ticket_ms: i64,
    pub(crate) home_entered_ms: i64,
    pub(crate) last_home_harvest_ms: i64,
    pub(crate) last_home_exit_ms: i64,
    pub(crate) store_start_ms: i64,
    pub(crate) store_cd_until: i64,
    pub(crate) sell_start_ms: i64,
    pub(crate) sell_cd_until: i64,
    pub(crate) is_store_mode: bool,
    pub(crate) is_sell_mode: bool,
    pub(crate) is_box_done_stop: bool,
    pub(crate) notified_box_full: bool,
    pub(crate) is_pet_protect: bool,
    pub(crate) waiting_zone_cb: bool,
    pub(crate) has_switched_no_exp: bool,
}

impl BotFsm {
    pub fn new(profile: FarmProfile) -> Self {
        Self {
            profile,
            override_map_id: None,
            override_zone_mode: "profile".into(),
            override_zone_id: 0,
            coord_x: 0,
            coord_y: 0,
            paused: false,
            fsm_state: "LOGIN".into(),
            status_text: "Đang khởi động...".into(),
            target_mob_name: String::new(),
            active_skill_name: String::new(),
            shop: SkhShopManager::default(),
            pacer: AutoPacer::default(),
            loot: LootPickState::default(),
            set_deadline_ms: 0,
            pending_force_store: false,
            pending_force_sell: false,
            pending_zone_switch: None,
            nav: Navigator::default(),
            bag_cache: BagAttemptCache::default(),
            recent_zones: HashMap::new(),
            mob_blacklist: HashMap::new(),
            air_hover: AirHoverState::default(),
            last_zone_seen: -1,
            last_underground_recover_ms: 0,
            empty_mob_since_ms: 0,
            empty_mob_resync_sent: false,
            mob_approach_id: None,
            mob_approach_since_ms: 0,
            exp_ring: [0; 128],
            exp_head: 0,
            last_exp_ms: 0,
            last_power_seen: 0,
            dead_since_ms: 0,
            last_dead_req_ms: 0,
            last_bean_ms: 0,
            last_grape_ms: 0,
            last_clan_bean_ms: 0,
            last_tdlt_ms: 0,
            last_clover_ms: 0,
            last_up_pot_ms: 0,
            last_bag_op_ms: 0,
            last_drop_ms: 0,
            pet_wake_until_ms: 0,
            last_attack_ms: 0,
            last_combat_move_ms: 0,
            last_wiggle_ms: 0,
            wiggle_dir: 1,
            locked_mob_id: None,
            last_hit_mob_id: None,
            last_hit_mob_hp: 0,
            same_mob_miss_count: 0,
            consecutive_zero_hit_mobs: 0,
            combat_backoff_until_ms: 0,
            last_skill_switch_ms: 0,
            last_zone_req_ms: 0,
            last_zone_ask_ms: 0,
            last_ticket_ms: 0,
            home_entered_ms: 0,
            last_home_harvest_ms: 0,
            last_home_exit_ms: 0,
            store_start_ms: 0,
            store_cd_until: 0,
            sell_start_ms: 0,
            sell_cd_until: 0,
            is_store_mode: false,
            is_sell_mode: false,
            is_box_done_stop: false,
            notified_box_full: false,
            is_pet_protect: false,
            waiting_zone_cb: false,
            has_switched_no_exp: false,
        }
    }

    pub fn set_state(&mut self, state: &str, text: &str) {
        self.fsm_state.clear();
        self.fsm_state.push_str(state);
        self.status_text.clear();
        self.status_text.push_str(text);
    }

    pub fn is_using_tdlt(&self, st: &SessionState, now_ms: i64) -> bool {
        self.profile.is_tdlt_mode() && st.has_item_time(ICON_TDLT, now_ms)
    }

    pub fn has_pending_silent_zone_scan(&self) -> bool {
        self.waiting_zone_cb
    }

    pub fn is_active_shop_or_nav(&self) -> bool {
        self.is_store_mode || self.is_sell_mode || !self.shop.active_kind.is_empty()
    }

    pub fn cancel_nav(&mut self) {
        self.nav.cancel();
    }

    pub fn goto_map(&mut self, dst: u16, cur: u16) {
        self.override_map_id = Some(dst);
        self.nav.goto(dst, cur);
    }

    pub fn trigger_force_store(&mut self) {
        self.pending_force_store = true;
    }

    pub fn trigger_force_sell(&mut self) {
        self.pending_force_sell = true;
    }

    pub fn on_reconnect(&mut self) {
        self.nav.cancel();
        self.shop.reset_transient();
        self.pacer.on_zone_change();
        self.loot.clear();
        self.air_hover.reset();
        self.mob_blacklist.clear();
        self.last_zone_seen = -1;
        self.empty_mob_since_ms = 0;
        self.empty_mob_resync_sent = false;
        self.is_store_mode = false;
        self.is_sell_mode = false;
        self.is_pet_protect = false;
        self.waiting_zone_cb = false;
        self.dead_since_ms = 0;
        self.locked_mob_id = None;
        self.last_hit_mob_id = None;
        self.last_hit_mob_hp = 0;
        self.same_mob_miss_count = 0;
        self.consecutive_zero_hit_mobs = 0;
        self.combat_backoff_until_ms = 0;
        self.last_skill_switch_ms = 0;
        self.mob_approach_id = None;
        self.mob_approach_since_ms = 0;
    }

    pub fn on_map_loaded(&mut self, map_id: u16, now_ms: i64) {
        self.nav.on_map_loaded(map_id, now_ms);
        self.pacer.on_zone_change();
        self.loot.clear();
        self.air_hover.reset();
        self.mob_blacklist.clear();
        self.empty_mob_since_ms = 0;
        self.empty_mob_resync_sent = false;
        self.waiting_zone_cb = false;
        self.has_switched_no_exp = false;
        self.recent_zones.clear();
        self.locked_mob_id = None;
        self.last_hit_mob_id = None;
        self.last_hit_mob_hp = 0;
        self.same_mob_miss_count = 0;
        self.consecutive_zero_hit_mobs = 0;
        self.combat_backoff_until_ms = 0;
        self.last_skill_switch_ms = 0;
        self.mob_approach_id = None;
        self.mob_approach_since_ms = 0;
        self.last_exp_ms = now_ms;
        self.home_entered_ms = if matches!(map_id, 21..=23) { now_ms } else { 0 };
    }

    #[allow(clippy::too_many_arguments)]
    pub(crate) fn drive_nav_to(
        &mut self,
        dst: u16,
        state_tag: &str,
        status_label: &str,
        st: &mut SessionState,
        graph: &MapGraph,
        world: &SharedWorld,
        now_ms: i64,
        pkts: &mut Vec<Packet>,
        evs: &mut Vec<BotEvent>,
    ) {
        self.nav.goto(dst, st.map_id);
        if let Some(msg) = crate::world::xmap_reset::try_soft_reset(&mut self.nav, st, now_ms, pkts) {
            evs.push(BotEvent::Info(msg));
        } else if crate::world::xmap_reset::should_hard_restart(&self.nav, st, now_ms) {
            evs.push(BotEvent::StuckRestart(format!(
                "Kẹt Xmap quá lâu tại M{} -> M{} -> mở lại phiên",
                st.map_id, dst
            )));
        } else {
            pkts.extend(self.nav.tick(st, graph, world, now_ms));
        }
        self.set_state(state_tag, status_label);
    }

    pub fn last_exp_sec(&self, now_ms: i64) -> i32 {
        if self.last_exp_ms <= 0 {
            -1
        } else {
            ((now_ms - self.last_exp_ms).max(0) / 1000) as i32
        }
    }

    pub fn hits_per_min(&self, now_ms: i64) -> i32 {
        let cutoff = now_ms - 60_000;
        self.exp_ring.iter().filter(|&&t| t >= cutoff && t > 0).count() as i32
    }

    pub fn tick(
        &mut self,
        st: &mut SessionState,
        graph: &MapGraph,
        world: &Arc<SharedWorld>,
        now_ms: i64,
    ) -> (Vec<Packet>, Vec<BotEvent>) {
        let mut pkts = Vec::new();
        let mut evs = Vec::new();

        // Drain server notices for maintenance, shop gem gate, bag/box full, title
        let notices: Vec<String> = st
            .pending_info_queue
            .drain(..)
            .chain(st.pending_dialog_queue.drain(..))
            .collect();
        for txt in notices {
            if let Some(rem_secs) = parse_maintenance_remaining_secs(&txt) {
                if rem_secs == 0 {
                    evs.push(BotEvent::ServerMaintenance(txt));
                    return (pkts, evs);
                }
                evs.push(BotEvent::MaintCountdown(rem_secs, txt.clone()));
            } else {
                match classify_maintenance(&txt) {
                    MaintenanceKind::Active | MaintenanceKind::Imminent => {
                        evs.push(BotEvent::ServerMaintenance(txt));
                        return (pkts, evs);
                    }
                    MaintenanceKind::AdvanceWarning => evs.push(BotEvent::MaintNotice(txt.clone())),
                    MaintenanceKind::None => {}
                }
            }
            if let Some(msg) = self.shop.on_server_text(&txt, st, &self.profile, now_ms) {
                evs.push(BotEvent::LowGem(msg));
            }
            let low = fold_vi(&txt);
            if low.contains("tiemnang") || low.contains("potential") || low.contains("gioihansucmanh") {
                self.record_exp_hit(now_ms);
            }
            if low.contains("1otrong") || low.contains("trangdaday") || low.contains("hanhtrangdaday") {
                if self.profile.auto_store_house && self.count_to_store(st, world) > 0 && !is_box_full(st) {
                    self.is_store_mode = true;
                } else if self.profile.auto_sell_trash && self.count_to_sell(st, world) > 0 {
                    self.is_sell_mode = true;
                }
            }
            if low.contains("khongtheban") {
                self.bag_cache.mark_last_sell_rejected();
            } else if low.contains("khongthevut") || low.contains("khongthebo") {
                self.bag_cache.mark_last_drop_rejected();
            } else if self.is_store_mode && (low.contains("ruongdaday") || low.contains("ruongdodaday") || low.contains("ruongkhongcon")) {
                self.handle_box_full(st, now_ms, &mut evs);
            } else if self.is_store_mode && low.contains("khongthecat") {
                self.bag_cache.mark_last_store_rejected();
            }
            if low.contains("kichhoat") {
                if let Some(dl) = parse_vn_deadline_ms(&txt) {
                    self.set_deadline_ms = dl;
                }
            }
            if self.profile.is_pet_mode() {
                if low.contains("saosuphukhongdanh") || low.contains("danhdi") {
                    self.pet_wake_until_ms = now_ms + 3_000;
                } else if (low.contains("suphu") || low.contains("detu"))
                    && (low.contains("doi") || low.contains("hetda") || low.contains("sapchet"))
                    && (self.last_bean_ms == 0 || now_ms - self.last_bean_ms >= 2500)
                {
                    if let Some(bean_tid) = st.find_bean_template_id(world) {
                        self.last_bean_ms = now_ms;
                        pkts.push(tx::use_item(0, 1, -1, bean_tid));
                    }
                }
            }
            if low.contains("danhhieudangduocsudung") || low.contains("sudungdanhhieu") || low.contains("nhandanhhieu") {
                self.shop.title_name = "Tay nhanh hơn não".into();
                self.shop.title_expiry_ms = crate::state::wall_now_ms() + 7 * 86_400_000;
                if self.shop.active_kind == "title" {
                    evs.push(BotEvent::TitleAcquired("Đã xác nhận danh hiệu Tay nhanh hơn não (+20% MM)".into()));
                    self.shop.reset_transient();
                }
            }
        }

        if self.paused {
            self.set_state("PAUSED", "Đã tạm dừng");
            return (pkts, evs);
        }

        // Detect zone change inside the same map -> reset per-zone pacer/loot/blacklist cleanly
        if st.zone_id != self.last_zone_seen {
            self.last_zone_seen = st.zone_id;
            self.pacer.on_zone_change();
            self.loot.clear();
            self.mob_blacklist.clear();
            self.air_hover.reset();
            self.locked_mob_id = None;
            self.same_mob_miss_count = 0;
            self.consecutive_zero_hit_mobs = 0;
            self.combat_backoff_until_ms = 0;
            self.empty_mob_since_ms = 0;
            self.empty_mob_resync_sent = false;
        }

        // P0: Free spaceship flight (`cmd=-105`): wait silently for auto-arrival; only fallback after ready_at_ms!
        if st.transport_pending {
            if now_ms >= st.transport_expire_at_ms {
                st.transport_pending = false;
                st.transport_sent = false;
            } else {
                if !st.transport_sent && now_ms >= st.transport_ready_at_ms {
                    st.transport_sent = true;
                    pkts.push(tx::transport_now());
                }
                self.set_state("TRAVEL", "Đang đi tàu vũ trụ...");
                return (pkts, evs);
            }
        }

        if st.power > self.last_power_seen {
            if self.last_power_seen > 0 {
                self.record_exp_hit(now_ms);
            }
            self.last_power_seen = st.power;
        }
        if st.last_hit_confirm_ms > self.last_exp_ms && st.last_hit_confirm_ms > 0 {
            self.record_exp_hit(st.last_hit_confirm_ms);
        }

        if self.pending_force_store {
            self.pending_force_store = false;
            self.is_store_mode = true;
            self.is_sell_mode = false;
            self.is_box_done_stop = false;
            self.store_cd_until = 0;
        }
        if self.pending_force_sell {
            self.pending_force_sell = false;
            self.is_sell_mode = true;
            self.sell_cd_until = 0;
        }

        if self.is_box_done_stop {
            if self.profile.on_box_full != "stop_at_home" || !is_box_full(st) {
                self.is_box_done_stop = false;
            } else {
                self.set_state("DONE", "Full rương — đứng chờ ở nhà");
                return (pkts, evs);
            }
        }

        // P1: Survival (dead / beans / purple grape / TDLT / clover / clan bean / up potential)
        self.tick_consumables(st, world, now_ms, &mut pkts);
        if st.is_die || st.hp <= 0 {
            if self.dead_since_ms == 0 {
                self.dead_since_ms = now_ms;
            } else if now_ms - self.dead_since_ms > 25_000 {
                evs.push(BotEvent::StuckRestart("Chết kẹt > 25s -> mở lại phiên".into()));
                return (pkts, evs);
            }
            self.set_state("DEAD", "Chết — đang về nhà");
            if self.last_dead_req_ms == 0 || now_ms - self.last_dead_req_ms >= 2000 {
                self.last_dead_req_ms = now_ms;
                pkts.push(tx::return_town_from_dead());
            }
            return (pkts, evs);
        }
        self.dead_since_ms = 0;

        // P1.5: Anti-underground recovery guard (climbs smoothly back onto solid floor before any move/combat)
        if let Some(msg) = crate::world::ground_guard::try_recover_underground(
            st,
            now_ms,
            &mut self.last_underground_recover_ms,
            &mut pkts,
        ) {
            self.set_state("TRAVEL", &msg);
            return (pkts, evs);
        }

        // P2: Drop unwanted non-SKH/non-star items (2-step -43) + Store SKH/Star at Home
        self.bag_cache.prune(&st.bag);
        if self.tick_drop_items(st, world, now_ms, &mut pkts) {
            return (pkts, evs);
        }
        let store_cnt = self.count_to_store(st, world);
        if self.profile.auto_store_house && now_ms >= self.store_cd_until && store_cnt > 0 {
            if !is_box_full(st) || self.profile.on_box_full != "keep_farming" {
                self.is_store_mode = true;
            } else if !self.notified_box_full {
                self.notified_box_full = true;
                let used = st.box_items.iter().filter(|s| s.is_some()).count();
                evs.push(BotEvent::Info(format!(
                    "Rương nhà đầy ({}/{}) — tiếp tục đánh",
                    used,
                    st.box_items.len()
                )));
            }
        }
        if self.is_store_mode {
            self.tick_store_home(st, graph, world, now_ms, &mut pkts, &mut evs);
            return (pkts, evs);
        }
        self.store_start_ms = 0;

        let home_map = (st.gender.clamp(0, 2) as u16) + 21;
        if st.map_id == home_map {
            self.tick_exit_home(st, graph, world, now_ms, &mut pkts);
            return (pkts, evs);
        }

        // P3: Sell trash at space station (24+gender)
        if self.profile.auto_sell_trash
            && now_ms >= self.sell_cd_until
            && st.free_bag_slots() <= 1
            && self.count_to_sell(st, world) > 0
        {
            self.is_sell_mode = true;
        }
        if self.is_sell_mode {
            self.tick_sell_trash(st, graph, world, now_ms, &mut pkts, &mut evs);
            return (pkts, evs);
        }
        self.sell_start_ms = 0;

        // P4: Auto buy trips (GoldBar / TDLT / LuckyGrass / PrivateTicket / Title / Charm)
        self.shop.evaluate_trigger(st, &self.profile, tdlt_minutes_in_bag(st), now_ms);
        let shop_step = self.shop.tick(st, &self.profile, &mut self.nav, graph, world, now_ms, &mut pkts);
        if self.shop.title_acquired_pending {
            self.shop.title_acquired_pending = false;
            evs.push(BotEvent::TitleAcquired("Đã kích hoạt danh hiệu Tay nhanh hơn não (+20% MM)".into()));
        }
        if let Some(st_txt) = shop_step {
            if crate::world::xmap_reset::should_hard_restart(&self.nav, st, now_ms) {
                evs.push(BotEvent::StuckRestart(format!(
                    "Kẹt Xmap chuyến mua ({}) tại M{} -> mở lại phiên",
                    st_txt, st.map_id
                )));
                return (pkts, evs);
            }
            self.set_state("BUFF", &st_txt);
            return (pkts, evs);
        }

        // P5: Private ticket [1825]
        if self.profile.is_private_ticket_mode() {
            if st.is_in_private_map_at(now_ms) {
                self.ensure_pet_protect(&mut pkts);
                self.tick_combat_and_pick(st, world, now_ms, "Farm SKH (Map riêng)", &mut pkts);
                self.check_no_exp(st, now_ms, false, &mut pkts, &mut evs);
                return (pkts, evs);
            }
            if st.is_new_member && has_bag_item(st, 1825) {
                self.nav.cancel();
                if self.last_ticket_ms == 0 || now_ms - self.last_ticket_ms >= 5000 {
                    self.last_ticket_ms = now_ms;
                    if let Some(p) = use_bag_item_pkt(st, 1825) {
                        pkts.push(p);
                    }
                }
                self.set_state("TRAVEL", "Dùng Vé riêng tư [1825]");
                return (pkts, evs);
            }
        }

        // P6: Travel to target farm map
        let dst = self
            .override_map_id
            .unwrap_or_else(|| self.profile.default_map_for_gender(st.gender));
        if st.map_id != dst {
            self.is_pet_protect = false;
            let lbl = format!("Xmap tới Map {}", dst);
            self.drive_nav_to(dst, "TRAVEL", &lbl, st, graph, world, now_ms, &mut pkts, &mut evs);
            return (pkts, evs);
        }

        self.ensure_pet_protect(&mut pkts);

        // P7: Zone selection
        if self.tick_zone(st, now_ms, &mut pkts) {
            return (pkts, evs);
        }

        // P8: Combat + Pick + NoExp 2-tier watchdog
        let note = if self.profile.is_tdlt_mode() && !st.has_item_time(ICON_TDLT, now_ms) {
            format!("Farm K{} (Đánh thường)", st.zone_id)
        } else {
            format!("Farm K{}", st.zone_id)
        };
        self.tick_combat_and_pick(st, world, now_ms, &note, &mut pkts);
        self.check_no_exp(st, now_ms, true, &mut pkts, &mut evs);
        (pkts, evs)
    }

    fn tick_consumables(&mut self, st: &SessionState, world: &SharedWorld, now_ms: i64, pkts: &mut Vec<Packet>) {
        if (self.last_bean_ms == 0 || now_ms - self.last_bean_ms >= 1500)
            && ((self.profile.auto_bean_hp > 0 && st.hp_percent() <= self.profile.auto_bean_hp)
                || (self.profile.auto_bean_mp > 0 && st.mp_percent() <= self.profile.auto_bean_mp))
        {
            if let Some(bean_tid) = st.find_bean_template_id(world) {
                self.last_bean_ms = now_ms;
                pkts.push(tx::use_item(0, 1, -1, bean_tid));
            }
        }
        if self.profile.auto_purple_grape > 0
            && st.max_stamina > 0
            && st.stamina_percent() <= self.profile.auto_purple_grape
            && (self.last_grape_ms == 0 || now_ms - self.last_grape_ms >= 2500)
        {
            for tid in [211i16, 212] {
                if let Some(p) = use_bag_item_pkt(st, tid) {
                    self.last_grape_ms = now_ms;
                    pkts.push(p);
                    break;
                }
            }
        }
        if self.profile.auto_ask_clan_bean
            && st.has_clan()
            && (self.last_clan_bean_ms == 0 || now_ms - self.last_clan_bean_ms >= 305_000)
        {
            self.last_clan_bean_ms = now_ms;
            pkts.push(tx::clan_message(1, None, -1));
        }
        if self.profile.is_tdlt_mode()
            && self.shop.active_kind != "tdlt"
            && !st.has_item_time(ICON_TDLT, now_ms)
            && (self.last_tdlt_ms == 0 || now_ms - self.last_tdlt_ms >= 4000)
        {
            if let Some(p) = use_valid_tdlt_pkt(st) {
                self.last_tdlt_ms = now_ms;
                pkts.push(p);
            }
        }
        if self.profile.auto_buy_lucky
            && self.shop.active_kind != "lucky"
            && !st.has_item_time(ICON_CLOVER, now_ms)
            && (self.last_clover_ms == 0 || now_ms - self.last_clover_ms >= 4000)
        {
            if let Some(p) = use_bag_item_pkt(st, ITEM_CLOVER) {
                self.last_clover_ms = now_ms;
                pkts.push(p);
            }
        }
        if self.profile.auto_up_potential && (self.last_up_pot_ms == 0 || now_ms - self.last_up_pot_ms >= 1200) {
            let hp_cost = 10i64 * (2 * (st.hp_goc as i64 + 1000) + 180) / 2;
            let mp_cost = 10i64 * (2 * (st.mp_goc as i64 + 1000) + 180) / 2;
            let sd_cost = 10i64 * (2 * (st.dam_goc as i64) + 9) / 2 * (st.exp_for_one_add.max(1) as i64);
            if self.profile.target_hp > 0 && st.hp_goc < self.profile.target_hp && st.potential >= hp_cost {
                self.last_up_pot_ms = now_ms;
                pkts.push(tx::up_potential(0, 10));
            } else if self.profile.target_ki > 0 && st.mp_goc < self.profile.target_ki && st.potential >= mp_cost {
                self.last_up_pot_ms = now_ms;
                pkts.push(tx::up_potential(1, 10));
            } else if self.profile.target_sd > 0 && st.dam_goc < self.profile.target_sd && st.potential >= sd_cost {
                self.last_up_pot_ms = now_ms;
                pkts.push(tx::up_potential(2, 10));
            }
        }
    }

    /// 2-step drop item protocol matching `Panel.cs:9420-9435` (`cmd=-43`), 100% SKH/Star protected.
    fn tick_drop_items(&mut self, st: &mut SessionState, world: &SharedWorld, now_ms: i64, pkts: &mut Vec<Packet>) -> bool {
        if let Some((act, where_loc, idx)) = st.pending_drop_confirm.take() {
            let confirm_type = if act != 0 { 2 } else { 3 };
            self.last_drop_ms = now_ms;
            pkts.push(tx::use_item(confirm_type, where_loc, idx, -1));
            return true;
        }
        if self.profile.drop_item_ids.is_empty() || self.is_store_mode || self.is_sell_mode || !self.shop.active_kind.is_empty() {
            return false;
        }
        if self.last_drop_ms > 0 && now_ms - self.last_drop_ms < 650 {
            return false;
        }
        for i in (0..st.bag.len()).rev() {
            if let Some(it) = st.bag[i].clone() {
                if self.bag_cache.should_drop(&it, i, world, &self.profile) {
                    self.last_drop_ms = now_ms;
                    self.bag_cache.record_drop(&it, i);
                    let idx = if it.index_ui >= 0 { it.index_ui } else { i as i8 };
                    pkts.push(tx::use_item(1, 1, idx, -1));
                    self.set_state("DROP", &format!("Vứt rác #{}", it.template_id));
                    return true;
                }
            }
        }
        false
    }

    pub(crate) fn record_exp_hit(&mut self, now_ms: i64) {
        if now_ms > self.last_exp_ms {
            self.last_exp_ms = now_ms;
        }
        // Deduplicate multiple ACK signals (power + mob HP + server ACK) belonging to the same single attack
        let prev_idx = (self.exp_head + self.exp_ring.len() - 1) % self.exp_ring.len();
        let prev_ts = self.exp_ring[prev_idx];
        if prev_ts > 0 && now_ms - prev_ts < 180 {
            return;
        }
        let idx = self.exp_head % self.exp_ring.len();
        self.exp_ring[idx] = now_ms;
        self.exp_head = (idx + 1) % self.exp_ring.len();
    }

    pub(crate) fn count_to_store(&self, st: &SessionState, world: &SharedWorld) -> usize {
        st.bag
            .iter()
            .enumerate()
            .filter(|(i, s)| s.as_ref().map(|it| self.bag_cache.should_store(it, *i, world, &self.profile)).unwrap_or(false))
            .count()
    }

    pub(crate) fn count_to_sell(&self, st: &SessionState, world: &SharedWorld) -> usize {
        st.bag
            .iter()
            .enumerate()
            .filter(|(i, s)| s.as_ref().map(|it| self.bag_cache.should_sell(it, *i, world, &self.profile)).unwrap_or(false))
            .count()
    }
}

pub(crate) fn is_box_full(st: &SessionState) -> bool {
    !st.box_items.is_empty() && st.box_items.iter().all(|s| s.is_some())
}

/// Parse Vietnam UTC+7 date `YYYY/MM/DD HH:MM:SS` inside server SKH notice into Unix Epoch ms.
pub(crate) fn parse_vn_deadline_ms(text: &str) -> Option<i64> {
    let bytes = text.as_bytes();
    if bytes.len() < 19 {
        return None;
    }
    for i in 0..=bytes.len() - 19 {
        if bytes[i + 4] == b'/' && bytes[i + 7] == b'/' && bytes[i + 10] == b' ' && bytes[i + 13] == b':' && bytes[i + 16] == b':' {
            let s = &text[i..i + 19];
            let y: i64 = s[0..4].parse().ok()?;
            let mo: i64 = s[5..7].parse().ok()?;
            let d: i64 = s[8..10].parse().ok()?;
            let h: i64 = s[11..13].parse().ok()?;
            let mi: i64 = s[14..16].parse().ok()?;
            let sec: i64 = s[17..19].parse().ok()?;
            if !(2020..=2100).contains(&y) || !(1..=12).contains(&mo) || !(1..=31).contains(&d) {
                continue;
            }
            // Howard Hinnant civil-from-days inverse (UTC), then subtract 7h for UTC+7 VN time
            let y_adj = if mo <= 2 { y - 1 } else { y };
            let era = y_adj.div_euclid(400);
            let yoe = y_adj - era * 400;
            let m_adj = if mo > 2 { mo - 3 } else { mo + 9 };
            let doy = (153 * m_adj + 2) / 5 + d - 1;
            let doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
            let days = era * 146_097 + doe - 719_468;
            let utc_sec = days * 86_400 + h * 3_600 + mi * 60 + sec - 7 * 3_600;
            return Some(utc_sec * 1000);
        }
    }
    None
}
