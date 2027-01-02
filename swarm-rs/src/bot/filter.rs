use std::collections::{HashMap, HashSet};

use crate::bot::profile::FarmProfile;
use crate::state::ItemSlot;
use crate::world::shared::SharedWorld;

pub const ICON_TDLT: i16 = 4387;
pub const ICON_CLOVER: i16 = 13618;
pub const ICON_PRIVATE_TICKET: i16 = 13948;
pub const ITEM_CLOVER: i16 = 1635;
pub const ITEM_LOA_LVT: i16 = 1653;
pub const ITEM_TITLE_FAST_HAND: i16 = 1673;
pub const PART_TITLE_FAST_HAND: i16 = 254;

/// Exact 14 SKH set Option IDs from NRitem0.
pub fn set_name_from_option_id(opt_id: i16) -> Option<&'static str> {
    match opt_id {
        127 => Some("Thiên Xin Hăng"),
        128 => Some("Kirin"),
        129 => Some("Songoku"),
        130 => Some("Picolo"),
        131 => Some("Ốc Tiêu"),
        132 => Some("Pikkoro Daimao"),
        133 => Some("Kakarot"),
        134 => Some("Cadic"),
        135 => Some("Nappa"),
        233 => Some("Gohan"),
        237 => Some("Nail Chiến Binh Namếc"),
        241 => Some("Cadic M"),
        245 => Some("Thần Vũ Trụ Kaio"),
        254 => Some("Thần Hủy Diệt Champa"),
        _ => None,
    }
}

pub fn item_skh_set_name(it: &ItemSlot) -> Option<&'static str> {
    for opt in &it.options {
        if let Some(name) = set_name_from_option_id(opt.id) {
            return Some(name);
        }
    }
    None
}

pub fn item_stars(it: &ItemSlot) -> i32 {
    let mut best = 0;
    for opt in &it.options {
        if (opt.id == 107 || opt.id == 102) && opt.param > best {
            best = opt.param;
        }
    }
    best
}

pub fn has_expiry_or_unsellable(it: &ItemSlot) -> bool {
    it.options
        .iter()
        .any(|o| matches!(o.id, 93 | 63 | 252 | 64 | 30))
}

pub fn is_wanted_skh(it: &ItemSlot, prof: &FarmProfile) -> bool {
    let Some(set_name) = item_skh_set_name(it) else {
        return false;
    };
    if prof.keep_all_skh || prof.keep_skh_sets.is_empty() {
        return true;
    }
    prof.keep_skh_sets
        .iter()
        .any(|s| s.eq_ignore_ascii_case(set_name))
}

pub fn is_valuable_keep(it: &ItemSlot, item_type: i8, prof: &FarmProfile) -> bool {
    if !(0..=4).contains(&item_type) {
        return false;
    }
    if is_wanted_skh(it, prof) {
        return true;
    }
    prof.min_keep_stars > 0 && item_stars(it) >= prof.min_keep_stars
}

#[derive(Default)]
pub struct BagAttemptCache {
    sell_fails: HashMap<String, u8>,
    store_fails: HashMap<String, u8>,
    drop_fails: HashMap<String, u8>,
    last_sell_key: String,
    last_store_key: String,
    last_drop_key: String,
}

impl BagAttemptCache {
    pub fn key(it: &ItemSlot, idx: usize) -> String {
        let ui = if it.index_ui >= 0 { it.index_ui as usize } else { idx };
        format!("{}:{}:{}", it.template_id, ui, item_stars(it))
    }

    pub fn prune(&mut self, bag: &[Option<ItemSlot>]) {
        if self.sell_fails.is_empty() && self.store_fails.is_empty() && self.drop_fails.is_empty() {
            return;
        }
        let active: HashSet<String> = bag
            .iter()
            .enumerate()
            .filter_map(|(i, s)| s.as_ref().map(|it| Self::key(it, i)))
            .collect();
        self.sell_fails.retain(|k, _| active.contains(k));
        self.store_fails.retain(|k, _| active.contains(k));
        self.drop_fails.retain(|k, _| active.contains(k));
    }

    pub fn record_sell(&mut self, it: &ItemSlot, idx: usize) {
        let k = Self::key(it, idx);
        self.last_sell_key = k.clone();
        *self.sell_fails.entry(k).or_insert(0) = self.sell_fails.get(&self.last_sell_key).copied().unwrap_or(0).saturating_add(1);
    }

    pub fn mark_last_sell_rejected(&mut self) {
        if !self.last_sell_key.is_empty() {
            self.sell_fails.insert(self.last_sell_key.clone(), 99);
        }
    }

    pub fn record_store(&mut self, it: &ItemSlot, idx: usize) {
        let k = Self::key(it, idx);
        self.last_store_key = k.clone();
        *self.store_fails.entry(k).or_insert(0) = self.store_fails.get(&self.last_store_key).copied().unwrap_or(0).saturating_add(1);
    }

    pub fn mark_last_store_rejected(&mut self) {
        if !self.last_store_key.is_empty() {
            self.store_fails.insert(self.last_store_key.clone(), 99);
        }
    }

    pub fn record_drop(&mut self, it: &ItemSlot, idx: usize) {
        let k = Self::key(it, idx);
        self.last_drop_key = k.clone();
        *self.drop_fails.entry(k).or_insert(0) = self.drop_fails.get(&self.last_drop_key).copied().unwrap_or(0).saturating_add(1);
    }

    pub fn mark_last_drop_rejected(&mut self) {
        if !self.last_drop_key.is_empty() {
            self.drop_fails.insert(self.last_drop_key.clone(), 99);
        }
    }

    pub fn should_drop(&self, it: &ItemSlot, idx: usize, world: &SharedWorld, prof: &FarmProfile) -> bool {
        if prof.drop_item_ids.is_empty() || !prof.drop_item_ids.contains(&(it.template_id as i32)) {
            return false;
        }
        let tp = world.item_type(it.template_id);
        if tp == 99 || is_valuable_keep(it, tp, prof) {
            return false;
        }
        let k = Self::key(it, idx);
        self.drop_fails.get(&k).copied().unwrap_or(0) < 2
    }

    pub fn should_store(&self, it: &ItemSlot, idx: usize, world: &SharedWorld, prof: &FarmProfile) -> bool {
        let tp = world.item_type(it.template_id);
        if !is_valuable_keep(it, tp, prof) {
            return false;
        }
        let k = Self::key(it, idx);
        self.store_fails.get(&k).copied().unwrap_or(0) < 3
    }

    pub fn should_sell(&self, it: &ItemSlot, idx: usize, world: &SharedWorld, prof: &FarmProfile) -> bool {
        let tp = world.item_type(it.template_id);
        if tp == 99 {
            return false;
        }
        if is_valuable_keep(it, tp, prof) || self.should_store(it, idx, world, prof) {
            return false;
        }
        let k = Self::key(it, idx);
        if self.sell_fails.get(&k).copied().unwrap_or(0) >= 2 {
            return false;
        }
        if prof.sell_item_ids.contains(&(it.template_id as i32)) {
            return true;
        }
        if (0..=4).contains(&tp) {
            if it.template_id >= 555 || has_expiry_or_unsellable(it) {
                return false;
            }
            return true;
        }
        false
    }
}
