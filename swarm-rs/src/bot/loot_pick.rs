//! Unified SSOT 2-tick loot pickup state machine for Auto SKH (ported from Auto Up Zin).
//! - Close range `<= 36px` horizontal + landed vertical (`compute_loot_pick_y` never snaps elevated drops > 18px)
//! - Remote pickup ONLY when `st.has_thu_hut` (Bùa Thu Hút) is genuinely active
//! - Strict 2-tick separation: Tick N approaches (`Moved`), settle `100/220ms`, Tick N+1 picks (`Picked` + hold)
//! - Pet loot (`-st.char_id`) accepted; `-2` rejected; `drop_item_ids` excluded; escalating blacklist `30s -> 120s -> 600s`

use std::collections::HashMap;

use crate::bot::profile::FarmProfile;
use crate::proto::codec::Packet;
use crate::proto::tx;
use crate::state::{ItemMapState, SessionState};
use crate::world::shared::SharedWorld;
use crate::world::xmap::{instant_blink_to, is_tdlt_blink_paused, move_toward};

pub const CLOSE_PICK_DX: i16 = 36;
pub const CLOSE_PICK_DY: i16 = 20;
pub const CLOSE_PICK_RAW_DY: i16 = 28;
pub const COMBAT_LOOT_MAX_DIST: i32 = 700;
pub const POST_MOVE_SETTLE_MS: i64 = 100;
pub const POST_BLINK_SETTLE_MS: i64 = 220;
pub const POST_PICK_HOLD_MS: i64 = 450;
pub const MAX_LOOT_KEY_ENTRIES: usize = 128;

pub type LootKey = (i16, i16, i16, i16);

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum LootStepResult {
    Idle,
    Moved,
    WaitingToPick,
    Picked,
    Holding,
}

impl LootStepResult {
    pub fn is_busy(self) -> bool {
        !matches!(self, LootStepResult::Idle)
    }
}

pub fn make_loot_key(it: &ItemMapState) -> LootKey {
    (it.item_map_id, it.template_id, it.x, it.y)
}

pub fn compute_loot_pick_y(item_y: i16, floor_y: i16) -> (i16, bool) {
    if floor_y > 0 && (floor_y - item_y).abs() <= 18 {
        (floor_y, true)
    } else {
        (item_y, false)
    }
}

pub fn is_in_close_pick_range(cx: i16, cy: i16, item_x: i16, item_y: i16, pick_y: i16) -> bool {
    (cx - item_x).abs() <= CLOSE_PICK_DX
        && (cy - pick_y).abs() <= CLOSE_PICK_DY
        && (cy - item_y).abs() <= CLOSE_PICK_RAW_DY
}

pub fn is_gold_template(tid: i32, item_type: i8) -> bool {
    item_type == 9 || matches!(tid, 76 | 188 | 189 | 190)
}

pub fn is_currency_loot(tid: i32, item_type: i8) -> bool {
    is_gold_template(tid, item_type) || matches!(item_type, 10 | 34) || matches!(tid, 77 | 861)
}

pub fn is_loot_owner_accessible_for_item(
    item_player_id: i32,
    my_char_id: i32,
    seen_duration_ms: i64,
    tid: i32,
    item_type: i8,
) -> bool {
    if item_player_id == -2 {
        return false;
    }
    if item_player_id == -1
        || item_player_id == 0
        || item_player_id == my_char_id
        || item_player_id == -my_char_id
    {
        return true;
    }
    is_gold_template(tid, item_type) && seen_duration_ms >= 45_000
}

pub fn classify_skh_loot_priority(
    bag_full: bool,
    prof: &FarmProfile,
    tid: i32,
    item_type: i8,
    item_player_id: i32,
) -> u8 {
    if item_type == 22 || item_player_id == -2 {
        return 0;
    }
    let is_currency = is_currency_loot(tid, item_type);
    if bag_full && !is_currency {
        return 0;
    }
    let is_gear = (0..=4).contains(&item_type);
    let is_gem = matches!(item_type, 10 | 34) || matches!(tid, 77 | 861);
    let is_gold_bar = tid == 457;
    if !is_gear && !is_gem && !is_gold_bar && prof.drop_item_ids.contains(&tid) {
        return 0;
    }
    if is_gear || is_gem || is_gold_bar {
        return 3;
    }
    if prof.pick_item_ids.contains(&tid) {
        return 2;
    }
    if prof.pick_all {
        return if is_gold_template(tid, item_type) { 2 } else { 1 };
    }
    0
}

#[derive(Default)]
pub struct LootPickState {
    pub skip_until: HashMap<LootKey, i64>,
    pub fail_cycles: HashMap<LootKey, u8>,
    pub first_seen_ms: HashMap<LootKey, i64>,
    pub last_try_ms: HashMap<LootKey, i64>,
    pub try_count: HashMap<LootKey, u8>,
    pub pending_key: Option<LootKey>,
    pub pending_hold_until_ms: i64,
    pub last_approach_ms: i64,
    pub last_approach_long_blink: bool,
    pub last_pick_ms: i64,
    pub last_move_ms: i64,
}

impl LootPickState {
    pub fn clear(&mut self) {
        self.skip_until.clear();
        self.fail_cycles.clear();
        self.first_seen_ms.clear();
        self.last_try_ms.clear();
        self.try_count.clear();
        self.pending_key = None;
        self.pending_hold_until_ms = 0;
        self.last_approach_ms = 0;
        self.last_approach_long_blink = false;
    }

    pub fn is_skipped(&self, key: &LootKey, now_ms: i64) -> bool {
        self.skip_until.get(key).copied().unwrap_or(0) > now_ms
    }

    fn trim_bounds(&mut self) {
        if self.skip_until.len() > MAX_LOOT_KEY_ENTRIES {
            self.skip_until.clear();
            self.fail_cycles.clear();
        }
        if self.first_seen_ms.len() > MAX_LOOT_KEY_ENTRIES {
            self.first_seen_ms.clear();
        }
        if self.last_try_ms.len() > MAX_LOOT_KEY_ENTRIES {
            self.last_try_ms.clear();
        }
        if self.try_count.len() > MAX_LOOT_KEY_ENTRIES {
            self.try_count.clear();
        }
    }

    fn check_active_hold(&mut self, st: &SessionState, now_ms: i64) -> bool {
        let Some(pk) = self.pending_key else {
            return false;
        };
        let still_present = st.items.iter().any(|it| make_loot_key(it) == pk);
        if !still_present || now_ms >= self.pending_hold_until_ms {
            self.pending_key = None;
            self.pending_hold_until_ms = 0;
            return false;
        }
        true
    }

    #[allow(clippy::too_many_arguments)]
    pub fn step_pick_item(
        &mut self,
        st: &mut SessionState,
        item: &ItemMapState,
        now_ms: i64,
        allow_tdlt_blink: bool,
        has_thu_hut: bool,
        hop_px: i16,
        pick_gap_ms: i64,
        hold_ms: i64,
        max_tries: u8,
        blacklist_ms: i64,
        out: &mut Vec<Packet>,
    ) -> LootStepResult {
        self.trim_bounds();
        let key = make_loot_key(item);
        if self.check_active_hold(st, now_ms) {
            return LootStepResult::Holding;
        }

        let floor_y = st
            .map_grid
            .as_ref()
            .map(|g| g.find_floor_y(&st.tile_types, item.x, item.y))
            .unwrap_or(item.y);
        let (pick_y, snap) = compute_loot_pick_y(item.y, floor_y);
        let in_close = is_in_close_pick_range(st.cx, st.cy, item.x, item.y, pick_y);

        // Tick N: Approach ONLY — NEVER emit pick_item in the same tick as char_move!
        if !in_close && !has_thu_hut {
            let move_dist = (st.cx - item.x).abs() + (st.cy - pick_y).abs();
            let can_blink = allow_tdlt_blink && !is_tdlt_blink_paused(st, now_ms);
            if can_blink {
                if instant_blink_to(st, item.x, pick_y, snap, now_ms, out) {
                    self.last_approach_ms = now_ms;
                    self.last_approach_long_blink = move_dist > 120;
                }
            } else {
                let _ = move_toward(st, item.x, pick_y, hop_px, true, now_ms, &mut self.last_move_ms, out);
                self.last_approach_ms = now_ms;
                self.last_approach_long_blink = false;
            }
            return LootStepResult::Moved;
        }

        let settle_ms = if self.last_approach_long_blink {
            POST_BLINK_SETTLE_MS
        } else {
            POST_MOVE_SETTLE_MS
        };
        let rp_settling = st.last_reset_point_ms > 0 && now_ms - st.last_reset_point_ms < 400;
        if !has_thu_hut && (rp_settling || (self.last_approach_ms > 0 && now_ms - self.last_approach_ms < settle_ms)) {
            return LootStepResult::WaitingToPick;
        }

        if self.last_pick_ms > 0 && now_ms - self.last_pick_ms < pick_gap_ms {
            return LootStepResult::Holding;
        }

        // Tick N+1: Send pick_item ONLY and hold briefly until cmd=-20 confirms.
        self.last_pick_ms = now_ms;
        self.last_try_ms.insert(key, now_ms);
        let next_tries = self.try_count.get(&key).copied().unwrap_or(0).saturating_add(1);
        if next_tries >= max_tries {
            let strike = self.fail_cycles.get(&key).copied().unwrap_or(0).saturating_add(1);
            self.fail_cycles.insert(key, strike);
            let esc_ms = match strike {
                1 => blacklist_ms.max(30_000),
                2 => blacklist_ms.max(120_000),
                _ => 600_000,
            };
            self.skip_until.insert(key, now_ms + esc_ms);
            self.try_count.insert(key, 0);
        } else {
            self.try_count.insert(key, next_tries);
        }
        self.pending_key = Some(key);
        self.pending_hold_until_ms = now_ms + hold_ms;
        st.pick_tx = st.pick_tx.saturating_add(1);
        out.push(tx::pick_item(item.item_map_id));
        LootStepResult::Picked
    }

    #[allow(clippy::too_many_arguments)]
    pub fn tick_combat_loot(
        &mut self,
        st: &mut SessionState,
        prof: &FarmProfile,
        world: &SharedWorld,
        now_ms: i64,
        tdlt_active: bool,
        has_thu_hut: bool,
        has_mob_near: bool,
        out: &mut Vec<Packet>,
    ) -> LootStepResult {
        self.trim_bounds();
        if self.check_active_hold(st, now_ms) {
            return LootStepResult::Holding;
        }

        let bag_full = !st.bag.is_empty() && st.free_bag_slots() == 0;
        let mut best: Option<(u8, u8, i32, ItemMapState)> = None;
        for it in &st.items {
            let key = make_loot_key(it);
            if self.is_skipped(&key, now_ms) {
                continue;
            }
            if let Some(&last_try) = self.last_try_ms.get(&key) {
                if now_ms - last_try < 480 {
                    continue;
                }
            }
            let first_seen = *self.first_seen_ms.entry(key).or_insert(now_ms);
            let is_mine = it.player_id == st.char_id
                || it.player_id == -st.char_id
                || it.player_id == -1
                || it.player_id == 0;
            if !is_mine && has_mob_near {
                continue;
            }
            let item_tp = world.item_type(it.template_id);
            if !is_loot_owner_accessible_for_item(
                it.player_id,
                st.char_id,
                now_ms - first_seen,
                it.template_id as i32,
                item_tp,
            ) {
                continue;
            }
            let prio = classify_skh_loot_priority(bag_full, prof, it.template_id as i32, item_tp, it.player_id);
            if prio == 0 {
                continue;
            }
            let dist = (st.cx - it.x).abs() as i32 + (st.cy - it.y).abs() as i32;
            let max_dist = if tdlt_active || has_thu_hut || !has_mob_near {
                10_000
            } else if prio >= 2 {
                COMBAT_LOOT_MAX_DIST
            } else {
                260
            };
            if dist > max_dist {
                continue;
            }
            let own_rank = if is_mine { 1 } else { 0 };
            let better = best
                .as_ref()
                .map(|(bp, bo, bd, _)| {
                    prio > *bp || (prio == *bp && (own_rank > *bo || (own_rank == *bo && dist < *bd)))
                })
                .unwrap_or(true);
            if better {
                best = Some((prio, own_rank, dist, it.clone()));
            }
        }
        let Some((_, best_own, _, chosen)) = best else {
            return LootStepResult::Idle;
        };
        let best_mine = best_own == 1;
        self.step_pick_item(
            st,
            &chosen,
            now_ms,
            tdlt_active,
            has_thu_hut,
            96,
            260,
            POST_PICK_HOLD_MS,
            if best_mine { 3 } else { 1 },
            if best_mine { 30_000 } else { 600_000 },
            out,
        )
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn loot_pick_respects_drop_list_and_pet_owner() {
        let mut prof = FarmProfile::default();
        prof.pick_all = true;
        prof.drop_item_ids = vec![19, 20, 224];
        assert_eq!(classify_skh_loot_priority(false, &prof, 19, 12, -1), 0);
        assert_eq!(classify_skh_loot_priority(false, &prof, 77, 10, -1), 3);
        assert_eq!(classify_skh_loot_priority(false, &prof, 1, 0, -1), 3);
        assert!(is_loot_owner_accessible_for_item(-55, 55, 0, 1, 0));
        assert!(!is_loot_owner_accessible_for_item(-2, 55, 99_999, 190, 9));
    }

    #[test]
    fn post_blink_settle_prevents_doomed_pick_before_reset_point() {
        let mut lp = LootPickState::default();
        let mut st = SessionState::default();
        st.cx = 200;
        st.cy = 360;
        st.char_id = 10;
        let item = ItemMapState { item_map_id: 7, template_id: 190, player_id: 10, x: 800, y: 360 };
        st.items.push(item.clone());
        let mut out = Vec::new();
        assert_eq!(
            lp.step_pick_item(&mut st, &item, 1_000, true, false, 96, 260, 450, 3, 30_000, &mut out),
            LootStepResult::Moved
        );
        out.clear();
        assert_eq!(
            lp.step_pick_item(&mut st, &item, 1_150, true, false, 96, 260, 450, 3, 30_000, &mut out),
            LootStepResult::WaitingToPick
        );
        assert!(out.is_empty());
        assert_eq!(st.pick_tx, 0);
    }
}
