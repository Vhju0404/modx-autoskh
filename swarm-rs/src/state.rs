use std::collections::HashMap;
use std::sync::Arc;
use std::time::{SystemTime, UNIX_EPOCH};
use crate::world::shared::MapGrid;

pub fn wall_now_ms() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_millis() as i64)
        .unwrap_or(0)
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ScreenPhase {
    Connecting,
    Handshake,
    LoggingIn,
    SyncingStatic,
    RegisterKyc,
    CreateChar,
    ChooseChar,
    InWorld,
}

#[derive(Clone, Debug)]
pub struct Waypoint {
    pub min_x: i16,
    pub min_y: i16,
    pub max_x: i16,
    pub max_y: i16,
    pub is_enter: bool,
    pub is_offline: bool,
    pub name: String,
}

#[allow(dead_code)]
#[derive(Clone, Debug)]
pub struct MobState {
    pub mob_id: u8,
    pub template_id: i16,
    pub hp: i64,
    pub max_hp: i64,
    pub x: i16,
    pub y: i16,
    pub x_first: i16,
    pub y_first: i16,
    pub status: i8,
    pub level_boss: i8,
    pub is_boss: bool,
    pub is_die: bool,
}

#[derive(Clone, Debug)]
pub struct NpcState {
    pub template_id: i8,
    pub status: i8,
    pub x: i16,
    pub y: i16,
}

#[derive(Clone, Debug)]
pub struct ItemMapState {
    pub item_map_id: i16,
    pub template_id: i16,
    pub x: i16,
    pub y: i16,
    pub player_id: i32,
}

#[allow(dead_code)]
#[derive(Clone, Debug)]
pub struct OtherCharState {
    pub char_id: i32,
    pub clan_id: i32,
    pub name: String,
    pub gender: i8,
    pub type_pk: i8,
    pub hp: i64,
    pub max_hp: i64,
    pub x: i16,
    pub y: i16,
    pub is_die: bool,
}

#[derive(Clone, Debug)]
pub struct ItemOption {
    pub id: i16,
    pub param: i32,
}

#[derive(Clone, Debug)]
pub struct ItemSlot {
    pub template_id: i16,
    pub quantity: i32,
    pub index_ui: i8,
    pub options: Vec<ItemOption>,
}

#[allow(dead_code)]
#[derive(Clone, Debug, Default)]
pub struct TaskState {
    pub task_id: i16,
    pub index: i8,
    pub name: String,
    pub detail: String,
    pub sub_names: Vec<String>,
    pub sub_npc_ids: Vec<i8>,
    pub sub_map_ids: Vec<i16>,
    pub sub_counts: Vec<i16>,
    pub count: i16,
}

impl TaskState {
    pub fn current_sub_name(&self) -> &str {
        if self.index >= 0 {
            self.sub_names.get(self.index as usize).map(|s| s.as_str()).unwrap_or("")
        } else {
            ""
        }
    }

    pub fn current_npc_id(&self) -> i8 {
        if self.index >= 0 {
            self.sub_npc_ids.get(self.index as usize).copied().unwrap_or(-1)
        } else {
            -1
        }
    }

    pub fn current_map_id(&self) -> i16 {
        if self.index >= 0 {
            self.sub_map_ids.get(self.index as usize).copied().unwrap_or(-1)
        } else {
            -1
        }
    }

    pub fn current_sub_count(&self) -> i16 {
        if self.index >= 0 {
            self.sub_counts.get(self.index as usize).copied().unwrap_or(-1)
        } else {
            -1
        }
    }
}

#[derive(Clone, Debug, Default)]
pub struct ZoneEntry {
    pub zone_id: i8,
    pub num_players: i8,
    pub max_players: i8,
}

#[allow(dead_code)]
#[derive(Clone, Debug)]
pub struct MenuState {
    pub npc_id: i16,
    pub chat: String,
    pub options: Vec<String>,
    pub is_magic_tree: bool,
    pub use_cmd22: bool,
}

#[derive(Clone, Debug)]
pub struct ClientInputState {
    pub title: String,
    pub fields: Vec<String>,
}

#[derive(Clone, Debug)]
pub struct CaptchaState {
    pub png_bytes: Vec<u8>,
    pub challenge: String,
}

#[derive(Clone, Debug)]
pub struct ShopItemEntry {
    pub tab: u8,
    pub template_id: i16,
    pub buy_coin: i32,
    pub buy_gold: i32,
    pub is_buy_spec: bool,
    pub icon_spec: i16,
    pub buy_spec: i32,
    pub options: Vec<ItemOption>,
}

#[derive(Clone, Debug, Default)]
pub struct MagicTreeState {
    pub level: i8,
    pub curr_peas: i16,
    pub max_peas: i16,
    pub x: i16,
    pub y: i16,
    pub present: bool,
}

/// Compact per-account runtime state (~15-35 KB live heap).
pub struct SessionState {
    pub phase: ScreenPhase,
    pub key_ready: bool,
    pub client_info_ok: bool,
    pub pending_data: bool,
    pub pending_map: bool,
    pub pending_skill: bool,
    pub pending_item: bool,
    pub client_ok_sent: bool,

    // Pending map packet waiting for map template (`cmd=-28 sub=10`)
    pub pending_map_info_raw: Option<Vec<u8>>,
    pub pending_map_id: u16,
    pub pending_tile_id: i8,
    pub pending_zone_id: i8,
    pub pending_map_name: String,

    // Character identity & stats
    pub char_id: i32,
    pub char_name: String,
    pub gender: i8,
    pub cdir: i8,
    pub cx: i16,
    pub cy: i16,
    pub cx_send: i16,
    pub cy_send: i16,
    pub is_die: bool,
    pub power: i64,
    pub potential: i64,
    pub hp: i64,
    pub hp_max: i64,
    pub mp: i64,
    pub mp_max: i64,
    pub hp_goc: i32,
    pub mp_goc: i32,
    pub dam_goc: i32,
    pub def_goc: i32,
    pub crit_goc: i8,
    pub exp_for_one_add: i16,
    pub xu: i64,
    pub luong: i32,
    pub luong_khoa: i32,
    pub clan_id: i32,
    pub clan_name: String,
    pub hp_potion: i32,
    pub stamina: i16,
    pub max_stamina: i16,

    // Equipment, bag, box, skills
    pub skill_ids: Vec<i16>,
    pub selected_skill_tpl: i16,
    pub skill_last_use_ms: HashMap<i16, i64>,
    pub body: Vec<Option<ItemSlot>>,
    pub bag: Vec<Option<ItemSlot>>,
    pub box_items: Vec<Option<ItemSlot>>,

    // Current map
    pub map_id: u16,
    pub tile_id: i8,
    pub zone_id: i8,
    pub map_name: String,
    pub map_entered_ms: i64,
    pub map_grid: Option<Arc<MapGrid>>,
    pub tile_types: Vec<i32>,
    pub waypoints: Vec<Waypoint>,
    pub mobs: Vec<MobState>,
    pub npcs: Vec<NpcState>,
    pub items: Vec<ItemMapState>,
    pub others: Vec<OtherCharState>,
    pub zones: Vec<ZoneEntry>,
    pub zones_updated_ms: i64,
    pub magic_tree: MagicTreeState,

    // Task & UI overlays
    pub task: TaskState,
    pub menu: Option<MenuState>,
    pub popup_text: Option<(i16, String)>,
    pub last_opened_npc_id: i16,
    pub shop_open: bool,
    pub shop_type: i8,
    pub shop_npc_id: i16,
    pub shop_items: Vec<ShopItemEntry>,
    pub item_times: HashMap<i16, i64>,
    pub is_new_member: bool,
    pub bag_part: i16,
    pub pending_sale_confirm: Option<(i8, i16)>,
    pub pending_drop_confirm: Option<(i8, i8, i8)>,
    pub client_input: Option<ClientInputState>,
    pub capsule_maps: Option<Vec<(String, String)>>,
    pub transport_pending: bool,
    pub transport_sent: bool,
    pub transport_ready_at_ms: i64,
    pub transport_expire_at_ms: i64,
    pub has_thu_hut: bool,
    pub captcha: Option<CaptchaState>,
    pub captcha_answered: bool,
    pub captcha_feedback_event: Option<i8>,
    pub choose_chars: Vec<(i32, String)>,
    pub clan_candidates: Vec<(i32, String, i32, i32)>,

    // Diagnostics / notices
    pub last_dialog: Option<String>,
    pub last_info: Option<String>,
    pub pending_dialog_queue: Vec<String>,
    pub pending_info_queue: Vec<String>,
    pub kyc_have_name: i8,
    pub is_loading_map: bool,
    pub total_hits: u64,
    pub mobs_killed: u64,
    pub pick_tx: u64,
    pub last_exp_ms: i64,
    pub last_power_seen: i64,
    pub last_attack_sent_ms: i64,
    pub last_attack_mob_ids: Vec<u8>,
    pub recent_attacked_mobs: HashMap<u8, i64>,
    pub respawned_mob_ids: Vec<u8>,
    pub last_hit_confirm_ms: i64,
    pub hit_confirm_count: u64,
    pub last_1hp_mob_id: Option<u8>,
    pub last_1hp_at_ms: i64,
    pub login_retry_after_ms: i64,
    pub reset_point_count: u32,
    pub recent_reset_point_count: u32,
    pub recent_reset_window_ms: i64,
    pub last_reset_point_ms: i64,
    pub can_auto_play: bool,
    pub type_pk: i8,
}

impl Default for SessionState {
    fn default() -> Self {
        Self {
            phase: ScreenPhase::Connecting,
            key_ready: false,
            client_info_ok: false,
            pending_data: false,
            pending_map: false,
            pending_skill: false,
            pending_item: false,
            client_ok_sent: false,
            pending_map_info_raw: None,
            pending_map_id: 0,
            pending_tile_id: 0,
            pending_zone_id: 0,
            pending_map_name: String::new(),
            char_id: 0,
            char_name: String::new(),
            gender: 0,
            cdir: 1,
            cx: 0,
            cy: 0,
            cx_send: 0,
            cy_send: 0,
            is_die: false,
            power: 0,
            potential: 0,
            hp: 0,
            hp_max: 0,
            mp: 0,
            mp_max: 0,
            hp_goc: 0,
            mp_goc: 0,
            dam_goc: 0,
            def_goc: 0,
            crit_goc: 0,
            exp_for_one_add: 100,
            xu: 0,
            luong: 0,
            luong_khoa: 0,
            clan_id: -1,
            clan_name: String::new(),
            hp_potion: 0,
            stamina: 0,
            max_stamina: 0,
            skill_ids: Vec::new(),
            selected_skill_tpl: -1,
            skill_last_use_ms: HashMap::new(),
            body: Vec::new(),
            bag: Vec::new(),
            box_items: Vec::new(),
            map_id: 0,
            tile_id: 0,
            zone_id: 0,
            map_name: String::new(),
            map_entered_ms: 0,
            map_grid: None,
            tile_types: Vec::new(),
            waypoints: Vec::new(),
            mobs: Vec::new(),
            npcs: Vec::new(),
            items: Vec::new(),
            others: Vec::new(),
            zones: Vec::new(),
            zones_updated_ms: 0,
            magic_tree: MagicTreeState::default(),
            task: TaskState::default(),
            menu: None,
            popup_text: None,
            last_opened_npc_id: -1,
            shop_open: false,
            shop_type: -1,
            shop_npc_id: -1,
            shop_items: Vec::new(),
            item_times: HashMap::new(),
            is_new_member: false,
            bag_part: -1,
            pending_sale_confirm: None,
            pending_drop_confirm: None,
            client_input: None,
            capsule_maps: None,
            transport_pending: false,
            transport_sent: false,
            transport_ready_at_ms: 0,
            transport_expire_at_ms: 0,
            has_thu_hut: false,
            captcha: None,
            captcha_answered: false,
            captcha_feedback_event: None,
            choose_chars: Vec::new(),
            clan_candidates: Vec::new(),
            last_dialog: None,
            last_info: None,
            pending_dialog_queue: Vec::new(),
            pending_info_queue: Vec::new(),
            kyc_have_name: 0,
            is_loading_map: false,
            total_hits: 0,
            mobs_killed: 0,
            pick_tx: 0,
            last_exp_ms: 0,
            last_power_seen: 0,
            last_attack_sent_ms: 0,
            last_attack_mob_ids: Vec::new(),
            recent_attacked_mobs: HashMap::new(),
            respawned_mob_ids: Vec::new(),
            last_hit_confirm_ms: 0,
            hit_confirm_count: 0,
            last_1hp_mob_id: None,
            last_1hp_at_ms: 0,
            login_retry_after_ms: 0,
            reset_point_count: 0,
            recent_reset_point_count: 0,
            recent_reset_window_ms: 0,
            last_reset_point_ms: 0,
            can_auto_play: false,
            type_pk: 0,
        }
    }
}

impl SessionState {
    pub fn in_world(&self) -> bool {
        self.phase == ScreenPhase::InWorld && !self.char_name.is_empty() && !self.is_loading_map
    }

    pub fn has_clan(&self) -> bool {
        self.clan_id > 0
    }

    pub fn is_training_map(&self) -> bool {
        matches!(self.map_id, 39 | 40 | 41)
    }

    pub fn hp_percent(&self) -> i32 {
        if self.hp_max <= 0 {
            100
        } else {
            ((self.hp.max(0) * 100) / self.hp_max) as i32
        }
    }

    pub fn mp_percent(&self) -> i32 {
        if self.mp_max <= 0 {
            100
        } else {
            ((self.mp.max(0) * 100) / self.mp_max) as i32
        }
    }

    pub fn stamina_percent(&self) -> i32 {
        if self.max_stamina <= 0 {
            100
        } else {
            (((self.stamina.max(0) as i32) * 100) / (self.max_stamina as i32)).clamp(0, 100)
        }
    }

    pub fn has_bean_in_bag(&self) -> bool {
        self.hp_potion > 0
    }

    /// Return the actual item template ID of the first usable Magic Bean (type 6) in bag.
    pub fn find_bean_template_id(&self, world: &crate::world::shared::SharedWorld) -> Option<i16> {
        self.bag
            .iter()
            .flatten()
            .find(|it| it.quantity > 0 && world.item_type(it.template_id) == 6)
            .map(|it| it.template_id)
    }

    pub fn free_bag_slots(&self) -> usize {
        self.bag.iter().filter(|s| s.is_none()).count()
    }

    pub fn count_other_players(&self) -> usize {
        self.others
            .iter()
            .filter(|c| c.char_id > 0 && c.char_id != self.char_id && !c.is_die)
            .count()
    }

    /// True if any other live player or another player's pet (`char_id != my_id && char_id != -my_id`) is in the zone.
    pub fn has_other_rival_unit(&self) -> bool {
        self.others.iter().any(|c| {
            !c.is_die
                && c.char_id != self.char_id
                && (self.char_id <= 0 || c.char_id != -self.char_id)
                && (c.char_id > 0
                    || c.name.starts_with('$')
                    || c.name.starts_with('#')
                    || c.char_id < -100)
        })
    }

    pub fn has_item_time(&self, icon_id: i16, now_ms: i64) -> bool {
        self.item_times.get(&icon_id).map(|&exp| exp > now_ms).unwrap_or(false)
    }

    pub fn is_in_private_map(&self) -> bool {
        matches!(self.map_id, 3 | 11 | 17) && self.waypoints.is_empty()
    }

    pub fn is_in_private_map_at(&self, now_ms: i64) -> bool {
        (matches!(self.map_id, 3 | 11 | 17)
            || self.has_item_time(crate::bot::filter::ICON_PRIVATE_TICKET, now_ms))
            && self.waypoints.is_empty()
    }

    pub fn close_shop(&mut self) {
        self.shop_open = false;
        self.shop_type = -1;
        self.shop_npc_id = -1;
        self.shop_items.clear();
        self.menu = None;
    }

    pub fn is_tdlt_active(&self, now_ms: i64) -> bool {
        self.can_auto_play || self.has_item_time(crate::bot::filter::ICON_TDLT, now_ms)
    }

    pub fn record_reset_point(&mut self, now_ms: i64) {
        self.reset_point_count = self.reset_point_count.saturating_add(1);
        if self.recent_reset_window_ms == 0 || now_ms - self.recent_reset_window_ms >= 15_000 {
            self.recent_reset_window_ms = now_ms;
            self.recent_reset_point_count = 1;
        } else {
            self.recent_reset_point_count = self.recent_reset_point_count.saturating_add(1);
        }
        self.last_reset_point_ms = now_ms;
    }

    /// Return bag slot index for Capsule Kỳ Bí (`194`) or Capsule Thường (`193`).
    pub fn find_capsule_bag_slot(&self) -> Option<i8> {
        for pref in [194i16, 193] {
            for (i, slot) in self.bag.iter().enumerate() {
                if let Some(it) = slot {
                    if it.template_id == pref && it.quantity > 0 {
                        return Some(if it.index_ui >= 0 { it.index_ui } else { i as i8 });
                    }
                }
            }
        }
        None
    }
}
