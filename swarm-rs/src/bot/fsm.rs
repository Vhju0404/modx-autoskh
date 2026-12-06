use std::collections::HashMap;
use std::sync::Arc;

use crate::bot::filter::{BagAttemptCache, ICON_CLOVER, ICON_TDLT, ITEM_CLOVER};
use crate::bot::profile::FarmProfile;
use crate::bot::shop::{has_bag_item, tdlt_minutes_in_bag, use_bag_item_pkt, SkhShopManager};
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
    MaintNotice(String),
    ServerMaintenance(String),
    StuckRestart(String),
    RequestExit,
}

pub struct BotFsm {
    pub profile: FarmProfile,
    pub override_map_id: Option<u16>,
    pub override_zone_mode: String,
    pub override_zone_id: i8,
    pub paused: bool,
    pub fsm_state: String,
    pub status_text: String,
    pub target_mob_name: String,
    pub active_skill_name: String,
    pub shop: SkhShopManager,
    pub pending_force_store: bool,
    pub pending_force_sell: bool,
    pub pending_zone_switch: Option<i8>,

    nav: Navigator,
    bag_cache: BagAttemptCache,
    recent_zones: HashMap<i8, i64>,
    exp_ring: [i64; 128],
    exp_head: usize,
    last_exp_ms: i64,
    last_power_seen: i64,
    dead_since_ms: i64,
    last_dead_req_ms: i64,
    last_bean_ms: i64,
    last_clan_bean_ms: i64,
    last_tdlt_ms: i64,
    last_clover_ms: i64,
    last_up_pot_ms: i64,
    last_bag_op_ms: i64,
    last_pick_ms: i64,
    last_attack_ms: i64,
    last_zone_req_ms: i64,
    last_zone_ask_ms: i64,
    last_ticket_ms: i64,
    home_entered_ms: i64,
    last_home_harvest_ms: i64,
    last_home_exit_ms: i64,
    store_start_ms: i64,
    store_cd_until: i64,
    sell_start_ms: i64,
    sell_cd_until: i64,
    is_store_mode: bool,
    is_sell_mode: bool,
    is_box_done_stop: bool,
    is_pet_protect: bool,
    waiting_zone_cb: bool,
    has_switched_no_exp: bool,
}

impl BotFsm {
    pub fn new(profile: FarmProfile) -> Self {
        Self {
            profile,
            override_map_id: None,
            override_zone_mode: "profile".into(),
            override_zone_id: 0,
            paused: false,
            fsm_state: "LOGIN".into(),
            status_text: "Đang khởi động...".into(),
            target_mob_name: String::new(),
            active_skill_name: String::new(),
            shop: SkhShopManager::default(),
            pending_force_store: false,
            pending_force_sell: false,
            pending_zone_switch: None,
            nav: Navigator::default(),
            bag_cache: BagAttemptCache::default(),
            recent_zones: HashMap::new(),
            exp_ring: [0; 128],
            exp_head: 0,
            last_exp_ms: 0,
            last_power_seen: 0,
            dead_since_ms: 0,
            last_dead_req_ms: 0,
            last_bean_ms: 0,
            last_clan_bean_ms: 0,
            last_tdlt_ms: 0,
            last_clover_ms: 0,
            last_up_pot_ms: 0,
            last_bag_op_ms: 0,
            last_pick_ms: 0,
            last_attack_ms: 0,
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

    pub fn on_reconnect(&mut self) {
        self.nav.cancel();
        self.shop.reset_transient();
        self.is_store_mode = false;
        self.is_sell_mode = false;
        self.is_pet_protect = false;
        self.waiting_zone_cb = false;
        self.dead_since_ms = 0;
    }

    pub fn on_map_loaded(&mut self, map_id: u16, now_ms: i64) {
        self.nav.on_map_loaded(map_id, now_ms);
        self.waiting_zone_cb = false;
        self.has_switched_no_exp = false;
        self.recent_zones.clear();
        self.last_exp_ms = now_ms;
        self.home_entered_ms = if matches!(map_id, 21..=23) { now_ms } else { 0 };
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

        // Drain server notices for maintenance, shop gem gate, bag/box full
        let notices: Vec<String> = st.pending_info_queue.drain(..).chain(st.pending_dialog_queue.drain(..)).collect();
        for txt in notices {
            match classify_maintenance(&txt) {
                MaintenanceKind::Active | MaintenanceKind::Imminent => {
                    evs.push(BotEvent::ServerMaintenance(txt));
                    return (pkts, evs);
                }
                MaintenanceKind::AdvanceWarning => evs.push(BotEvent::MaintNotice(txt.clone())),
                MaintenanceKind::None => {}
            }
            if let Some(msg) = self.shop.on_server_text(&txt, st, &self.profile, now_ms) {
                evs.push(BotEvent::LowGem(msg));
            }
            let low = fold_vi(&txt);
            if low.contains("khongtheban") {
                self.bag_cache.mark_last_sell_rejected();
            } else if self.is_store_mode && (low.contains("ruongdaday") || low.contains("ruongkhongcon")) {
                self.handle_box_full(st, now_ms, &mut evs);
            } else if self.is_store_mode && low.contains("khongthecat") {
                self.bag_cache.mark_last_store_rejected();
            }
        }

        if self.paused {
            self.set_state("PAUSED", "Đã tạm dừng");
            return (pkts, evs);
        }

        if st.power > self.last_power_seen {
            if self.last_power_seen > 0 {
                self.record_exp_hit(now_ms);
            }
            self.last_power_seen = st.power;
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

        // P1: Survival (dead / beans / TDLT / clover / clan bean / up potential)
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

        // P2: Store SKH/Star at Home
        self.bag_cache.prune(&st.bag);
        let store_cnt = self.count_to_store(st, world);
        if self.profile.auto_store_house && now_ms >= self.store_cd_until && store_cnt > 0 {
            if !is_box_full(st) || self.profile.on_box_full != "keep_farming" {
                self.is_store_mode = true;
            }
        }
        if self.is_store_mode {
            self.tick_store_home(st, graph, world, now_ms, &mut pkts, &mut evs);
            return (pkts, evs);
        }
        self.store_start_ms = 0;

        let home_map = (st.gender.clamp(0, 2) as u16) + 21;
        if st.map_id == home_map {
            self.tick_exit_home(st, now_ms, &mut pkts);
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
            self.tick_sell_trash(st, graph, world, now_ms, &mut pkts);
            return (pkts, evs);
        }
        self.sell_start_ms = 0;

        // P4: Auto buy trips (GoldBar / TDLT / LuckyGrass / PrivateTicket / Title / Charm)
        self.shop.evaluate_trigger(st, &self.profile, tdlt_minutes_in_bag(st), now_ms);
        if let Some(st_txt) = self.shop.tick(st, &self.profile, &mut self.nav, graph, world, now_ms, &mut pkts) {
            self.set_state("BUFF", &st_txt);
            return (pkts, evs);
        }

        // P5: Private ticket [1825]
        if self.profile.is_private_ticket_mode() {
            if st.is_in_private_map() {
                self.ensure_pet_protect(&mut pkts);
                self.tick_combat_and_pick(st, world, now_ms, "Farm SKH (Map riêng)", &mut pkts);
                self.check_no_exp(st, now_ms, false, &mut pkts, &mut evs);
                return (pkts, evs);
            }
            if st.is_new_member && has_bag_item(st, 1825) {
                self.nav.cancel();
                if now_ms - self.last_ticket_ms >= 5000 {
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
        let dst = self.override_map_id.unwrap_or_else(|| self.profile.default_map_for_gender(st.gender));
        if st.map_id != dst {
            self.is_pet_protect = false;
            self.nav.goto(dst, st.map_id);
            pkts.extend(self.nav.tick(st, graph, world, now_ms));
            self.set_state("TRAVEL", &format!("Xmap tới Map {}", dst));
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
        if now_ms - self.last_bean_ms >= 1500
            && ((self.profile.auto_bean_hp > 0 && st.hp_percent() <= self.profile.auto_bean_hp)
                || (self.profile.auto_bean_mp > 0 && st.mp_percent() <= self.profile.auto_bean_mp))
        {
            if let Some(bean_tid) = st.find_bean_template_id(world) {
                self.last_bean_ms = now_ms;
                pkts.push(tx::use_item(0, 1, -1, bean_tid));
            }
        }
        if self.profile.auto_ask_clan_bean && st.has_clan() && now_ms - self.last_clan_bean_ms >= 305_000 {
            self.last_clan_bean_ms = now_ms;
            pkts.push(tx::clan_message(1, None, -1));
        }
        if self.profile.is_tdlt_mode() && !st.has_item_time(ICON_TDLT, now_ms) && now_ms - self.last_tdlt_ms >= 4000 {
            for tid in [521i16, 1523, 1524] {
                if let Some(p) = use_bag_item_pkt(st, tid) {
                    self.last_tdlt_ms = now_ms;
                    pkts.push(p);
                    break;
                }
            }
        }
        if self.profile.auto_buy_lucky && !st.has_item_time(ICON_CLOVER, now_ms) && now_ms - self.last_clover_ms >= 4000 {
            if let Some(p) = use_bag_item_pkt(st, ITEM_CLOVER) {
                self.last_clover_ms = now_ms;
                pkts.push(p);
            }
        }
        if self.profile.auto_up_potential && now_ms - self.last_up_pot_ms >= 1200 {
            if self.profile.target_hp > 0 && st.hp_goc < self.profile.target_hp && st.potential >= 10_000 {
                self.last_up_pot_ms = now_ms;
                pkts.push(tx::up_potential(0, 10));
            } else if self.profile.target_ki > 0 && st.mp_goc < self.profile.target_ki && st.potential >= 10_000 {
                self.last_up_pot_ms = now_ms;
                pkts.push(tx::up_potential(1, 10));
            } else if self.profile.target_sd > 0 && st.dam_goc < self.profile.target_sd && st.potential >= 10_000 {
                self.last_up_pot_ms = now_ms;
                pkts.push(tx::up_potential(2, 10));
            }
        }
    }

    fn tick_store_home(
        &mut self,
        st: &mut SessionState,
        graph: &MapGraph,
        world: &SharedWorld,
        now_ms: i64,
        pkts: &mut Vec<Packet>,
        evs: &mut Vec<BotEvent>,
    ) {
        if self.store_start_ms == 0 {
            self.store_start_ms = now_ms;
        }
        if now_ms - self.store_start_ms > 45_000 {
            self.is_store_mode = false;
            self.store_cd_until = now_ms + 120_000;
            return;
        }
        let home = (st.gender.clamp(0, 2) as u16) + 21;
        if st.map_id != home {
            self.nav.goto(home, st.map_id);
            pkts.extend(self.nav.tick(st, graph, world, now_ms));
            self.set_state("STORE", "Về nhà cất đồ SKH/Sao");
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

    fn tick_exit_home(&mut self, st: &SessionState, now_ms: i64, pkts: &mut Vec<Packet>) {
        if self.home_entered_ms == 0 {
            self.home_entered_ms = now_ms;
        }
        self.set_state("TRAVEL", "Thu đậu & ra khỏi nhà");
        if st.free_bag_slots() > 0 && st.magic_tree.present && st.magic_tree.curr_peas > 0 && now_ms - self.last_home_harvest_ms >= 800 {
            self.last_home_harvest_ms = now_ms;
            pkts.push(tx::open_menu(4));
            pkts.push(tx::confirm_menu(4, 0));
            if now_ms - self.home_entered_ms < 1800 {
                return;
            }
        }
        if now_ms - self.last_home_exit_ms >= 700 {
            self.last_home_exit_ms = now_ms;
            pkts.push(tx::get_map_offline());
        }
    }

    fn tick_sell_trash(
        &mut self,
        st: &mut SessionState,
        graph: &MapGraph,
        world: &SharedWorld,
        now_ms: i64,
        pkts: &mut Vec<Packet>,
    ) {
        if self.sell_start_ms == 0 {
            self.sell_start_ms = now_ms;
        }
        if now_ms - self.sell_start_ms > 45_000 {
            self.is_sell_mode = false;
            self.sell_cd_until = now_ms + 120_000;
            return;
        }
        let sell_map = (st.gender.clamp(0, 2) as u16) + 24;
        if st.map_id != sell_map {
            self.nav.goto(sell_map, st.map_id);
            pkts.extend(self.nav.tick(st, graph, world, now_ms));
            self.set_state("SELL", &format!("Sang Map {} bán rác", sell_map));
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
                        pkts.push(tx::sale_item(1, 1, idx));
                        self.set_state("SELL", &format!("Bán rác #{}", it.template_id));
                        return;
                    }
                }
            }
            self.is_sell_mode = false;
            st.shop_open = false;
            self.set_state("TRAVEL", "Đã bán sạch rác");
            return;
        }
        if let Some(menu) = st.menu.take() {
            let idx = menu.options.iter().position(|o| fold_vi(o).contains("cuahang")).unwrap_or(0) as i8;
            pkts.push(tx::confirm_menu(menu.npc_id, idx));
            return;
        }
        if now_ms - self.last_bag_op_ms >= 1200 {
            self.last_bag_op_ms = now_ms;
            let npc_id = st.npcs.first().map(|n| n.template_id as i16).unwrap_or(16);
            pkts.push(tx::open_menu(npc_id));
        }
    }

    fn tick_zone(&mut self, st: &SessionState, now_ms: i64, pkts: &mut Vec<Packet>) -> bool {
        if self.waiting_zone_cb && st.zones_updated_ms >= self.last_zone_ask_ms && !st.zones.is_empty() {
            self.waiting_zone_cb = false;
            if let Some(best) = self.pick_best_empty_zone(st, now_ms) {
                self.last_zone_req_ms = now_ms;
                self.last_exp_ms = now_ms;
                pkts.push(tx::request_change_zone(best));
                self.set_state("ZONE", &format!("Đổi sang khu vắng K{}", best));
                return true;
            }
        }
        if let Some(req) = self.pending_zone_switch.take() {
            if req >= 0 && req != st.zone_id {
                self.last_zone_req_ms = now_ms;
                pkts.push(tx::request_change_zone(req));
                self.set_state("ZONE", &format!("Đổi sang K{}", req));
                return true;
            }
            self.ask_zone_list(st, now_ms, pkts, "Quét khu vắng...");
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
            if st.zone_id != fz && now_ms - st.map_entered_ms >= 8000 && now_ms - self.last_zone_req_ms >= 12_000 {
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
            && now_ms - self.last_zone_req_ms >= 12_000
        {
            self.ask_zone_list(st, now_ms, pkts, "Khu đông -> tìm khu vắng");
        }
        false
    }

    fn tick_combat_and_pick(&mut self, st: &mut SessionState, world: &SharedWorld, now_ms: i64, note: &str, pkts: &mut Vec<Packet>) {
        self.set_state("FARM", note);

        // 1. Pick drops (equipment 0..=4 or configured IDs)
        if now_ms - self.last_pick_ms >= 450 {
            if let Some(im) = st.items.iter().find(|im| {
                (im.player_id == -1 || im.player_id == st.char_id)
                    && (self.profile.pick_all
                        || (0..=4).contains(&world.item_type(im.template_id))
                        || self.profile.pick_item_ids.contains(&(im.template_id as i32)))
            }).cloned() {
                if (st.cx - im.x).abs() > 55 || (st.cy - im.y).abs() > 55 {
                    st.cx = im.x;
                    st.cy = im.y;
                    pkts.push(tx::char_move(false, im.x, Some(im.y)));
                }
                self.last_pick_ms = now_ms;
                pkts.push(tx::pick_item(im.item_map_id));
                return;
            }
        }

        // 2. Target nearest alive mob
        let Some(mob) = st
            .mobs
            .iter()
            .filter(|m| !m.is_die && m.hp > 0 && m.status != 0 && m.status != 1)
            .min_by_key(|m| (m.x - st.cx).abs() + (m.y - st.cy).abs())
            .cloned()
        else {
            return;
        };
        self.target_mob_name = format!("Mob#{}", mob.template_id);
        let tdlt_on = st.has_item_time(ICON_TDLT, now_ms);
        if (!tdlt_on || self.profile.tele_to_mob_tdlt) && ((st.cx - mob.x).abs() > 48 || (st.cy - mob.y).abs() > 48) {
            st.cx = mob.x;
            st.cy = mob.y;
            pkts.push(tx::char_move(false, mob.x, Some(mob.y)));
            return;
        }
        if now_ms - self.last_attack_ms >= 320 {
            self.last_attack_ms = now_ms;
            if let Some(&sk_tpl) = st.skill_ids.first() {
                if st.selected_skill_tpl != sk_tpl {
                    st.selected_skill_tpl = sk_tpl;
                    pkts.push(tx::select_skill(sk_tpl));
                }
                self.active_skill_name = format!("Skill#{}", sk_tpl);
            }
            let dir = if mob.x >= st.cx { 1 } else { -1 };
            st.total_hits = st.total_hits.saturating_add(1);
            pkts.push(tx::attack_mob(mob.mob_id, dir));
        }
    }

    fn check_no_exp(&mut self, st: &SessionState, now_ms: i64, allow_zone: bool, pkts: &mut Vec<Packet>, evs: &mut Vec<BotEvent>) {
        if self.last_exp_ms == 0 {
            self.last_exp_ms = now_ms;
        }
        let idle = (now_ms - self.last_exp_ms) / 1000;
        let sw = self.profile.no_exp_switch_sec as i64;
        if allow_zone && sw > 0 && !self.has_switched_no_exp && idle >= sw {
            self.has_switched_no_exp = true;
            self.ask_zone_list(st, now_ms, pkts, &format!("{}s không nhảy TN -> đổi khu", idle));
            return;
        }
        let rst = self.profile.no_exp_restart_sec.max(40) as i64;
        if idle >= rst {
            evs.push(BotEvent::StuckRestart(format!("{}s không nhảy TN -> mở lại phiên", idle)));
        }
    }

    fn handle_box_full(&mut self, st: &SessionState, now_ms: i64, evs: &mut Vec<BotEvent>) {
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

    fn ensure_pet_protect(&mut self, pkts: &mut Vec<Packet>) {
        if self.profile.is_pet_mode() && !self.is_pet_protect {
            self.is_pet_protect = true;
            pkts.push(tx::pet_status(1));
        }
    }

    fn ask_zone_list(&mut self, st: &SessionState, now_ms: i64, pkts: &mut Vec<Packet>, status: &str) {
        if now_ms - self.last_zone_ask_ms < 15_000 {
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

    fn record_exp_hit(&mut self, now_ms: i64) {
        self.last_exp_ms = now_ms;
        self.exp_ring[self.exp_head] = now_ms;
        self.exp_head = (self.exp_head + 1) % self.exp_ring.len();
    }

    fn count_to_store(&self, st: &SessionState, world: &SharedWorld) -> usize {
        st.bag.iter().enumerate().filter(|(i, s)| s.as_ref().map(|it| self.bag_cache.should_store(it, *i, world, &self.profile)).unwrap_or(false)).count()
    }

    fn count_to_sell(&self, st: &SessionState, world: &SharedWorld) -> usize {
        st.bag.iter().enumerate().filter(|(i, s)| s.as_ref().map(|it| self.bag_cache.should_sell(it, *i, world, &self.profile)).unwrap_or(false)).count()
    }
}

fn is_box_full(st: &SessionState) -> bool {
    !st.box_items.is_empty() && st.box_items.iter().all(|s| s.is_some())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::bot::filter::{item_skh_set_name, item_stars, set_name_from_option_id};
    use crate::state::{ItemOption, ItemSlot};

    #[test]
    fn skh_14_sets_and_star_filter_protect_valuable_items() {
        for id in [127, 128, 129, 130, 131, 132, 133, 134, 135, 233, 237, 241, 245, 254] {
            assert!(set_name_from_option_id(id).is_some(), "missing set id {}", id);
        }
        let skh = ItemSlot { template_id: 0, quantity: 1, index_ui: 0, options: vec![ItemOption { id: 129, param: 0 }] };
        let star3 = ItemSlot { template_id: 1, quantity: 1, index_ui: 1, options: vec![ItemOption { id: 107, param: 3 }] };
        assert_eq!(item_skh_set_name(&skh), Some("Songoku"));
        assert_eq!(item_stars(&star3), 3);

        let mut shop = SkhShopManager::default();
        assert!(!shop.can_afford("tdlt", 10, 5, 5, 5, 1000));
        assert!(shop.can_afford("tdlt", 10, 12, 5, 5, 2000));
        shop.lock_insufficient("ticket", 20, true, false, 10, 50, 5, 3000);
        assert!(!shop.can_afford("ticket", 20, 10, 50, 5, 4000));
        assert!(shop.can_afford("ticket", 20, 30, 50, 5, 5000));
    }

    #[test]
    fn fsm_dead_sends_return_town_and_stuck_restarts() {
        let mut fsm = BotFsm::new(FarmProfile::default());
        let world = SharedWorld::load(std::path::Path::new("nonexistent"));
        let graph = MapGraph::nro_default();
        let mut st = SessionState::default();
        st.is_die = true;
        st.hp = 0;

        let (pkts, evs) = fsm.tick(&mut st, &graph, &world, 1000);
        assert_eq!(pkts.len(), 1);
        assert_eq!(pkts[0].cmd, -15);
        assert!(evs.is_empty());

        let (_, evs2) = fsm.tick(&mut st, &graph, &world, 27_000);
        assert!(matches!(evs2.first(), Some(BotEvent::StuckRestart(_))));
    }
}
