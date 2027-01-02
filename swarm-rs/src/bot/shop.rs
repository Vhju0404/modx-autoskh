use std::collections::HashMap;

use crate::bot::filter::{ICON_CLOVER, ICON_TDLT, ITEM_CLOVER, ITEM_LOA_LVT, ITEM_TITLE_FAST_HAND};
use crate::bot::profile::FarmProfile;
use crate::proto::codec::Packet;
use crate::proto::tx;
use crate::state::{SessionState, ShopItemEntry};
use crate::text::fold_vi;
use crate::world::graph::MapGraph;
use crate::world::shared::SharedWorld;
use crate::world::xmap::Navigator;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum WalletMode {
    Total,
    GreenOnly,
    PinkOnly,
}

#[derive(Clone, Debug)]
struct GemLock {
    need_raw: i32,
    #[allow(dead_code)]
    price: i32,
    mode: WalletMode,
    until_ms: i64,
}

pub struct SkhShopManager {
    pub active_kind: String,
    pub pending_client_input: Option<String>,
    pub charm_verified_until_ms: i64,
    pub title_expiry_ms: i64,
    pub title_name: String,
    pub title_acquired_pending: bool,

    kind_prices: HashMap<String, i32>,
    kind_wallets: HashMap<String, WalletMode>,
    gem_locks: HashMap<String, GemLock>,
    cooldown_until: HashMap<String, i64>,
    trip_start_ms: i64,
    npc_arrived_ms: i64,
    shop_wait_since_ms: i64,
    last_move_ms: i64,
    last_click_ms: i64,
    last_menu_ms: i64,
    buy_clicks: u32,
    wallet_before: i32,
    gold_before: i64,
    last_price: i32,
    title_phase: u8,
    title_need_loa: i32,
    title_loa_seq: i32,
    last_loa_ms: i64,
}

impl Default for SkhShopManager {
    fn default() -> Self {
        Self {
            active_kind: String::new(),
            pending_client_input: None,
            charm_verified_until_ms: 0,
            title_expiry_ms: 0,
            title_name: String::new(),
            title_acquired_pending: false,
            kind_prices: HashMap::new(),
            kind_wallets: HashMap::new(),
            gem_locks: HashMap::new(),
            cooldown_until: HashMap::new(),
            trip_start_ms: 0,
            npc_arrived_ms: 0,
            shop_wait_since_ms: 0,
            last_move_ms: 0,
            last_click_ms: 0,
            last_menu_ms: 0,
            buy_clicks: 0,
            wallet_before: -1,
            gold_before: -1,
            last_price: 1,
            title_phase: 0,
            title_need_loa: 10,
            title_loa_seq: 1,
            last_loa_ms: 0,
        }
    }
}

impl SkhShopManager {
    pub fn reset_transient(&mut self) {
        self.active_kind.clear();
        self.trip_start_ms = 0;
        self.npc_arrived_ms = 0;
        self.shop_wait_since_ms = 0;
        self.buy_clicks = 0;
        self.wallet_before = -1;
        self.gold_before = -1;
        self.pending_client_input = None;
        self.title_phase = 0;
    }

    pub fn title_is_active(&self) -> bool {
        self.title_expiry_ms > crate::state::wall_now_ms()
    }

    pub fn clear_gem_locks(&mut self) {
        self.gem_locks.clear();
    }

    pub fn is_on_cd(&self, kind: &str, now_ms: i64) -> bool {
        self.cooldown_until.get(kind).map(|&u| now_ms < u).unwrap_or(false)
    }

    pub fn raw_wallet(mode: WalletMode, green: i32, pink: i32) -> i32 {
        match mode {
            WalletMode::GreenOnly => green.max(0),
            WalletMode::PinkOnly => pink.max(0),
            WalletMode::Total => green.max(0) + pink.max(0),
        }
    }

    pub fn can_afford(&mut self, kind: &str, fallback: i32, green: i32, pink: i32, min_keep: i32, now_ms: i64) -> bool {
        let need = self.kind_prices.get(kind).copied().filter(|&p| p > 0).unwrap_or(fallback).max(1);
        let keep = min_keep.max(0);
        if let Some(lk) = self.gem_locks.get(kind).cloned() {
            if now_ms < lk.until_ms {
                let w = Self::raw_wallet(lk.mode, green, pink);
                if w < lk.need_raw {
                    return false;
                }
            }
            self.gem_locks.remove(kind);
        }
        let mode = self.kind_wallets.get(kind).copied().unwrap_or(WalletMode::Total);
        let raw = Self::raw_wallet(mode, green, pink);
        if (raw - keep) < need {
            self.lock_insufficient(kind, need, false, false, green, pink, keep, now_ms);
            return false;
        }
        true
    }

    pub fn lock_insufficient(
        &mut self,
        kind: &str,
        price: i32,
        green_only: bool,
        pink_only: bool,
        green: i32,
        pink: i32,
        min_keep: i32,
        now_ms: i64,
    ) {
        if kind.is_empty() {
            return;
        }
        if price > 0 {
            self.kind_prices.insert(kind.to_string(), price);
        }
        if green_only {
            self.kind_wallets.insert(kind.to_string(), WalletMode::GreenOnly);
        } else if pink_only {
            self.kind_wallets.insert(kind.to_string(), WalletMode::PinkOnly);
        }
        let mode = self.kind_wallets.get(kind).copied().unwrap_or(WalletMode::Total);
        let raw = Self::raw_wallet(mode, green, pink);
        let need_raw = (raw + 1).max(price.max(1) + min_keep.max(0));
        self.gem_locks.insert(
            kind.to_string(),
            GemLock { need_raw, price, mode, until_ms: now_ms + 1_800_000 },
        );
    }

    pub fn on_server_text(&mut self, text: &str, st: &SessionState, prof: &FarmProfile, now_ms: i64) -> Option<String> {
        if self.active_kind.is_empty() {
            return None;
        }
        let low = fold_vi(text);
        let kind = self.active_kind.clone();
        if kind == "goldbar" && (low.contains("khongduvang") || low.contains("thieuvang")) {
            self.abort(&kind, now_ms, 300_000);
            return Some("Thiếu vàng đổi Thỏi -> về bãi".into());
        }
        if low.contains("1otrong") || low.contains("hanhtrangdaday") || low.contains("trangdaday") {
            self.abort(&kind, now_ms, 120_000);
            return Some("Đầy túi -> hủy chuyến mua".into());
        }
        if low.contains("khongdungoc") || low.contains("thieungoc") || low.contains("khongduhongngoc") {
            let pink = low.contains("hongngoc") || low.contains("ruby");
            let keep = prof.min_gem_keep.max(0);
            let green = low.contains("ngocxanh")
                || (!pink && (st.luong + st.luong_khoa - keep) >= self.last_price && (st.luong - keep) < self.last_price);
            self.lock_insufficient(&kind, self.last_price, green, pink, st.luong, st.luong_khoa, keep, now_ms);
            self.abort(&kind, now_ms, 60_000);
            return Some(format!("Thiếu ngọc mua {} -> khóa GemGate & về bãi đánh thường", kind));
        }
        None
    }

    pub fn evaluate_trigger(&mut self, st: &SessionState, prof: &FarmProfile, tdlt_min: i32, now_ms: i64) {
        if !self.active_kind.is_empty() {
            return;
        }
        if prof.auto_buy_goldbar
            && !self.is_on_cd("goldbar", now_ms)
            && st.xu >= 1_500_000_000
            && (st.free_bag_slots() >= 1 || has_bag_item(st, 457))
        {
            self.begin("goldbar", now_ms);
            return;
        }
        if prof.is_private_ticket_mode()
            && prof.auto_buy_ticket
            && st.is_new_member
            && !st.is_in_private_map_at(now_ms)
            && !has_bag_item(st, 1825)
            && !self.is_on_cd("ticket", now_ms)
        {
            let fb = self.kind_prices.get("ticket").copied().unwrap_or(15);
            if self.can_afford("ticket", fb, st.luong, st.luong_khoa, prof.min_gem_keep, now_ms) {
                self.begin("ticket", now_ms);
                return;
            }
        }
        if prof.is_tdlt_mode()
            && prof.auto_buy_tdlt
            && !st.has_item_time(ICON_TDLT, now_ms)
            && tdlt_min <= 0
            && !self.is_on_cd("tdlt", now_ms)
        {
            let fb = match prof.tdlt_item_id {
                521 => 1,
                1523 => 9,
                _ => 22,
            };
            if self.can_afford("tdlt", fb, st.luong, st.luong_khoa, prof.min_gem_keep, now_ms) {
                self.begin("tdlt", now_ms);
                return;
            }
        }
        if prof.auto_buy_lucky
            && !st.has_item_time(ICON_CLOVER, now_ms)
            && count_bag_item(st, ITEM_CLOVER) <= 0
            && !self.is_on_cd("lucky", now_ms)
            && self.can_afford("lucky", 10, st.luong, st.luong_khoa, prof.min_gem_keep, now_ms)
        {
            self.begin("lucky", now_ms);
            return;
        }
        if prof.auto_get_title
            && !self.title_is_active()
            && st.bag_part != 254
            && !self.is_on_cd("title", now_ms)
        {
            if has_bag_item(st, ITEM_TITLE_FAST_HAND)
                || self.can_afford("title", 2, st.luong, st.luong_khoa, prof.min_gem_keep, now_ms)
            {
                self.begin("title", now_ms);
                return;
            }
        }
        if prof.auto_buy_charm
            && !prof.charm_ids.is_empty()
            && now_ms >= self.charm_verified_until_ms
            && !self.is_on_cd("charm", now_ms)
        {
            let fb = match prof.charm_duration.as_str() {
                "1m" => 20,
                "8h" => 8,
                _ => 2,
            };
            if self.can_afford("charm", fb, st.luong, st.luong_khoa, prof.min_gem_keep, now_ms) {
                self.begin("charm", now_ms);
            }
        }
    }

    pub fn tick(
        &mut self,
        st: &mut SessionState,
        prof: &FarmProfile,
        nav: &mut Navigator,
        graph: &MapGraph,
        world: &SharedWorld,
        now_ms: i64,
        pkts: &mut Vec<Packet>,
    ) -> Option<String> {
        if self.active_kind.is_empty() {
            return None;
        }
        let kind = self.active_kind.clone();
        // If we already own title item [1673] in bag, activate it immediately without visiting Santa!
        if kind == "title" && has_bag_item(st, ITEM_TITLE_FAST_HAND) {
            if let Some(p) = use_bag_item_pkt(st, ITEM_TITLE_FAST_HAND) {
                pkts.push(p);
            }
            self.title_name = "Tay nhanh hơn não".into();
            self.title_expiry_ms = crate::state::wall_now_ms() + 7 * 86_400_000;
            self.title_acquired_pending = true;
            st.close_shop();
            self.abort("title", now_ms, 1_800_000);
            return Some("Kích hoạt danh hiệu Tay nhanh hơn não (+20% MM)".into());
        }
        let max_trip = if kind == "title" { 150_000 } else { 95_000 };
        if now_ms - self.trip_start_ms > max_trip {
            st.close_shop();
            self.abort(&kind, now_ms, if kind == "title" { 600_000 } else { 60_000 });
            return None;
        }
        if st.is_in_private_map_at(now_ms) {
            if now_ms - self.last_click_ms >= 3000 {
                self.last_click_ms = now_ms;
                if let Some(p) = use_bag_item_pkt(st, 1825) {
                    pkts.push(p);
                }
            }
            return Some("Rời map riêng đi mua đồ".into());
        }

        // Handle pending ClientInput (quantity or Loa chat)
        if let Some(ci) = st.client_input.take() {
            let reply = self.pending_client_input.take().unwrap_or_else(|| "1".into());
            let mut vals = vec![reply.as_str()];
            while vals.len() < ci.fields.len() {
                vals.push("1");
            }
            pkts.push(tx::send_client_input(&vals));
            return Some(format!("Điền ô nhập liệu ({})", kind));
        }

        let (target_map, npc_id, menu_hints): (u16, i16, &[&str]) = if kind == "charm" {
            let hints: &[&str] = match prof.charm_duration.as_str() {
                "1m" => &["1thang", "cuahang"],
                "8h" => &["8gio", "cuahang"],
                _ => &["1gio", "cuahang"],
            };
            ((st.gender.clamp(0, 2) as u16) + 42, 21, hints)
        } else if kind == "title" && self.title_phase != 1 {
            (5, 39, &["danhhieu"])
        } else {
            (5, 39, &["cuahang", "shop"])
        };

        if kind == "title" && self.title_phase == 2 {
            let rem = count_bag_item(st, ITEM_LOA_LVT);
            if rem <= 0 {
                self.title_phase = 3;
                st.close_shop();
                self.shop_wait_since_ms = 0;
                return Some("Xong Loa -> mua danh hiệu".into());
            }
            if now_ms - self.last_loa_ms >= 1700 {
                self.last_loa_ms = now_ms;
                self.pending_client_input = Some(format!("hihi{}", self.title_loa_seq));
                self.title_loa_seq += 1;
                if let Some(p) = use_bag_item_pkt(st, ITEM_LOA_LVT) {
                    pkts.push(p);
                }
            }
            return Some(format!("Dùng Loa LVT (còn {})", rem));
        }

        if st.map_id != target_map {
            nav.goto(target_map, st.map_id);
            if crate::world::xmap_reset::try_soft_reset(nav, st, now_ms, pkts).is_none() {
                pkts.extend(nav.tick(st, graph, world, now_ms));
            }
            return Some(format!("Xmap tới Map {} ({})", target_map, kind));
        }
        if self.npc_arrived_ms == 0 {
            self.npc_arrived_ms = now_ms;
            // Clear any stale shop payload left over from an earlier NPC/trip before opening this NPC
            if st.shop_open && st.shop_npc_id != npc_id {
                st.close_shop();
            }
        }
        let max_at_npc = if kind == "title" { 110_000 } else { 25_000 };
        if now_ms - self.npc_arrived_ms > max_at_npc {
            st.close_shop();
            self.abort(&kind, now_ms, 90_000);
            return None;
        }
        if let Some(npc) = st.npcs.iter().find(|n| n.template_id as i16 == npc_id).cloned() {
            if (st.cx - npc.x).abs() > 48 || (st.cy - npc.y).abs() > 60 {
                if now_ms - self.last_move_ms >= 130 {
                    self.last_move_ms = now_ms;
                    let hop = if st.reset_point_count >= 2 { 48 } else { 96 };
                    crate::world::nav_fast::fast_nav_move_to(st, npc.x, npc.y, true, hop, now_ms, pkts);
                }
                return Some(format!("Tới NPC {} ({})", npc_id, kind));
            }
        }

        // Reject stale shop from a different NPC
        if st.shop_open && st.shop_npc_id != -1 && st.shop_npc_id != npc_id {
            st.close_shop();
        }
        if st.shop_open && !st.shop_items.is_empty() {
            self.learn_from_open_shop(&kind, st, prof);
            // Sync Bùa Thu Hút (`219`) active status whenever Bà Hạt Mít shop is open
            if kind == "charm" {
                if let Some(thu_hut) = st.shop_items.iter().find(|s| s.template_id == 219) {
                    st.has_thu_hut = thu_hut
                        .options
                        .iter()
                        .any(|o| matches!(o.id, 63 | 64 | 65 | 93 | 252) && o.param > 0);
                }
            }
            let prev_phase = self.title_phase;
            let buy_item = self.pick_shop_item(&kind, st, prof, now_ms);
            if self.title_phase != prev_phase {
                st.close_shop();
                self.shop_wait_since_ms = 0;
            }
            match buy_item {
                ShopDecision::Done => {
                    st.close_shop();
                    self.abort(&kind, now_ms, 60_000);
                    return None;
                }
                ShopDecision::Buy { template_id, buy_type, price } => {
                    self.shop_wait_since_ms = 0;
                    if kind != "goldbar"
                        && !self.can_afford(&kind, price.max(1), st.luong, st.luong_khoa, prof.min_gem_keep, now_ms)
                    {
                        st.close_shop();
                        self.abort(&kind, now_ms, 60_000);
                        return None;
                    }
                    if self.check_stuck(&kind, price.max(1), st, prof, now_ms) {
                        st.close_shop();
                        return None;
                    }
                    if now_ms - self.last_click_ms >= 1200 {
                        self.last_click_ms = now_ms;
                        self.record_click(&kind, price.max(1), st);
                        self.pending_client_input = Some("1".into());
                        pkts.push(tx::buy_item(buy_type, template_id, 0));
                    }
                    return Some(format!("Mua {} [{}]", kind, template_id));
                }
                ShopDecision::CloseAndReopen => {
                    st.close_shop();
                    self.shop_wait_since_ms = 0;
                    return Some(format!("Đổi tab shop ({})", kind));
                }
                ShopDecision::Wait => {
                    if self.shop_wait_since_ms == 0 {
                        self.shop_wait_since_ms = now_ms;
                    } else if now_ms - self.shop_wait_since_ms > 12_000 {
                        st.close_shop();
                        self.abort(&kind, now_ms, 120_000);
                        return None;
                    }
                    return Some(format!("Đang kiểm tra shop ({})", kind));
                }
            }
        }

        if let Some(menu) = st.menu.take() {
            let mut pick: Option<usize> = None;
            for hint in menu_hints {
                if let Some(pos) = menu.options.iter().position(|o| fold_vi(o).contains(hint)) {
                    pick = Some(pos);
                    break;
                }
            }
            let idx = pick.unwrap_or(0) as i8;
            self.last_menu_ms = now_ms;
            pkts.push(tx::confirm_menu(menu.npc_id, idx));
            return Some(format!("Chọn menu NPC {}", npc_id));
        }

        if now_ms - self.last_menu_ms >= 1300 {
            self.last_menu_ms = now_ms;
            st.last_opened_npc_id = npc_id;
            pkts.push(tx::open_menu(npc_id));
        }
        Some(format!("Mở NPC {} ({})", npc_id, kind))
    }

    fn learn_from_open_shop(&mut self, kind: &str, st: &SessionState, prof: &FarmProfile) {
        let target_tid: Option<i16> = match kind {
            "tdlt" => Some(prof.tdlt_item_id as i16),
            "lucky" => Some(ITEM_CLOVER),
            "ticket" => Some(1825),
            "title" if self.title_phase == 1 => Some(ITEM_LOA_LVT),
            "title" => Some(ITEM_TITLE_FAST_HAND),
            _ => None,
        };
        if let Some(tid) = target_tid {
            if let Some(it) = st.shop_items.iter().find(|s| s.template_id == tid) {
                let p = item_gem_cost(it);
                if p > 0 {
                    self.kind_prices.insert(kind.to_string(), p);
                }
                if it.is_buy_spec && matches!(it.icon_spec, 861 | 7743 | 4028) {
                    self.kind_wallets.insert(kind.to_string(), WalletMode::PinkOnly);
                }
            }
        }
    }

    fn pick_shop_item(&mut self, kind: &str, st: &SessionState, prof: &FarmProfile, now_ms: i64) -> ShopDecision {
        match kind {
            "goldbar" => {
                if st.xu < 500_000_000 {
                    return ShopDecision::Done;
                }
                find_shop_buy(&st.shop_items, 457, 0)
            }
            "tdlt" => {
                if tdlt_minutes_in_bag(st) >= prof.tdlt_min_minutes.max(1) {
                    return ShopDecision::Done;
                }
                find_shop_buy(&st.shop_items, prof.tdlt_item_id as i16, 1)
            }
            "lucky" => {
                let eff = count_bag_item(st, ITEM_CLOVER) + if st.has_item_time(ICON_CLOVER, now_ms) { 1 } else { 0 };
                if eff >= prof.lucky_grass_qty.max(1) {
                    return ShopDecision::Done;
                }
                find_shop_buy(&st.shop_items, ITEM_CLOVER, 1)
            }
            "ticket" => {
                if has_bag_item(st, 1825) {
                    return ShopDecision::Done;
                }
                match find_shop_buy(&st.shop_items, 1825, 1) {
                    ShopDecision::Wait => find_shop_buy(&st.shop_items, 1823, 1),
                    other => other,
                }
            }
            "charm" => {
                // Guard: must actually be looking at Bà Hạt Mít charm shop before marking verified!
                let is_charm_shop = st
                    .shop_items
                    .iter()
                    .any(|s| matches!(s.template_id, 213..=219 | 671 | 672));
                if !is_charm_shop {
                    return ShopDecision::CloseAndReopen;
                }
                for &cid in &prof.charm_ids {
                    if let Some(it) = st.shop_items.iter().find(|s| s.template_id == cid as i16) {
                        let active = it.options.iter().any(|o| matches!(o.id, 63 | 64 | 65 | 93 | 252) && o.param > 0);
                        if !active {
                            let price = item_gem_cost(it);
                            let act = if it.is_buy_spec { 3 } else { 1 };
                            return ShopDecision::Buy { template_id: it.template_id, buy_type: act, price };
                        }
                    }
                }
                self.charm_verified_until_ms = now_ms + 3_600_000;
                ShopDecision::Done
            }
            "title" => {
                if self.title_phase == 1 {
                    if count_bag_item(st, ITEM_LOA_LVT) >= self.title_need_loa {
                        self.title_phase = 2;
                        return ShopDecision::CloseAndReopen;
                    }
                    return find_shop_buy(&st.shop_items, ITEM_LOA_LVT, 1);
                }
                if let Some(it) = st.shop_items.iter().find(|s| s.template_id == ITEM_TITLE_FAST_HAND) {
                    if self.title_phase == 0 {
                        let pct = it.options.iter().find(|o| o.id == 220).map(|o| o.param).unwrap_or(0);
                        if it.tab >= 1 || pct >= 100 {
                            self.title_phase = 3;
                        } else {
                            self.title_need_loa = (10 - pct / 10).max(1);
                            self.title_phase = if count_bag_item(st, ITEM_LOA_LVT) >= self.title_need_loa { 2 } else { 1 };
                            return ShopDecision::CloseAndReopen;
                        }
                    }
                    let act = if it.is_buy_spec && it.buy_spec > 0 { 3 } else { 1 };
                    return ShopDecision::Buy { template_id: ITEM_TITLE_FAST_HAND, buy_type: act, price: item_gem_cost(it).max(2) };
                }
                ShopDecision::Wait
            }
            _ => ShopDecision::Done,
        }
    }

    fn begin(&mut self, kind: &str, now_ms: i64) {
        self.active_kind = kind.to_string();
        self.trip_start_ms = now_ms;
        self.npc_arrived_ms = 0;
        self.shop_wait_since_ms = 0;
        self.buy_clicks = 0;
        self.wallet_before = -1;
        self.gold_before = -1;
        self.title_phase = 0;
    }

    pub fn abort(&mut self, kind: &str, now_ms: i64, cd_ms: i64) {
        if !kind.is_empty() {
            self.cooldown_until.insert(kind.to_string(), now_ms + cd_ms);
        }
        self.active_kind.clear();
        self.trip_start_ms = 0;
        self.npc_arrived_ms = 0;
        self.shop_wait_since_ms = 0;
        self.buy_clicks = 0;
        self.pending_client_input = None;
    }

    fn record_click(&mut self, kind: &str, price: i32, st: &SessionState) {
        if kind == "goldbar" {
            if self.buy_clicks == 0 || (self.gold_before > 0 && st.xu < self.gold_before) {
                self.gold_before = st.xu;
                self.buy_clicks = 1;
            } else {
                self.buy_clicks += 1;
            }
        } else {
            let tot = st.luong + st.luong_khoa;
            if self.buy_clicks == 0 || (self.wallet_before >= 0 && tot < self.wallet_before) {
                self.wallet_before = tot;
                self.buy_clicks = 1;
            } else {
                self.buy_clicks += 1;
            }
        }
        self.last_price = price.max(1);
    }

    fn check_stuck(&mut self, kind: &str, price: i32, st: &SessionState, prof: &FarmProfile, now_ms: i64) -> bool {
        if self.buy_clicks < 3 {
            return false;
        }
        if kind == "goldbar" {
            if self.gold_before > 0 && st.xu < self.gold_before {
                self.buy_clicks = 0;
                self.gold_before = st.xu;
                return false;
            }
            self.abort("goldbar", now_ms, 300_000);
            return true;
        }
        let tot = st.luong + st.luong_khoa;
        if self.wallet_before >= 0 && tot < self.wallet_before {
            self.buy_clicks = 0;
            self.wallet_before = tot;
            return false;
        }
        let keep = prof.min_gem_keep.max(0);
        let green_sus = (st.luong + st.luong_khoa - keep) >= price && (st.luong - keep) < price;
        self.lock_insufficient(kind, price, green_sus, false, st.luong, st.luong_khoa, keep, now_ms);
        self.abort(kind, now_ms, 120_000);
        true
    }
}

enum ShopDecision {
    Done,
    Wait,
    CloseAndReopen,
    Buy { template_id: i16, buy_type: i8, price: i32 },
}

fn item_gem_cost(it: &ShopItemEntry) -> i32 {
    if it.is_buy_spec && it.buy_spec > 0 {
        it.buy_spec
    } else if it.buy_gold > 0 {
        it.buy_gold
    } else {
        0
    }
}

fn find_shop_buy(items: &[ShopItemEntry], tid: i16, default_act: i8) -> ShopDecision {
    if let Some(it) = items.iter().find(|s| s.template_id == tid) {
        let act = if it.is_buy_spec && it.buy_spec > 0 {
            3
        } else if it.buy_gold <= 0 && it.buy_coin > 0 {
            0
        } else {
            default_act
        };
        ShopDecision::Buy { template_id: tid, buy_type: act, price: item_gem_cost(it) }
    } else {
        ShopDecision::Wait
    }
}

pub fn has_bag_item(st: &SessionState, tid: i16) -> bool {
    st.bag.iter().flatten().any(|it| it.template_id == tid)
}

pub fn count_bag_item(st: &SessionState, tid: i16) -> i32 {
    st.bag.iter().flatten().filter(|it| it.template_id == tid).map(|it| it.quantity.max(1)).sum()
}

pub fn tdlt_item_minutes(it: &crate::state::ItemSlot) -> i32 {
    if !matches!(it.template_id, 521 | 1523 | 1524) {
        return 0;
    }
    if let Some(opt) = it.options.iter().find(|o| o.id == 1 && o.param > 0) {
        return opt.param;
    }
    it.options.iter().find(|o| o.param > 0).map(|o| o.param).unwrap_or(0)
}

pub fn tdlt_minutes_in_bag(st: &SessionState) -> i32 {
    st.bag.iter().flatten().map(tdlt_item_minutes).sum()
}

pub fn use_valid_tdlt_pkt(st: &SessionState) -> Option<Packet> {
    for (i, slot) in st.bag.iter().enumerate() {
        if let Some(it) = slot {
            if tdlt_item_minutes(it) > 0 {
                let idx = if it.index_ui >= 0 { it.index_ui } else { i as i8 };
                return Some(tx::use_item(0, 1, idx, -1));
            }
        }
    }
    None
}

pub fn use_bag_item_pkt(st: &SessionState, tid: i16) -> Option<Packet> {
    for (i, slot) in st.bag.iter().enumerate() {
        if let Some(it) = slot {
            if it.template_id == tid {
                let idx = if it.index_ui >= 0 { it.index_ui } else { i as i8 };
                return Some(tx::use_item(0, 1, idx, -1));
            }
        }
    }
    None
}
