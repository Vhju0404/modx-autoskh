use serde::{Deserialize, Deserializer};

fn de_null_vec<'de, D, T>(d: D) -> Result<Vec<T>, D::Error>
where
    D: Deserializer<'de>,
    T: Deserialize<'de>,
{
    Ok(Option::<Vec<T>>::deserialize(d)?.unwrap_or_default())
}

fn default_pace_mode() -> String {
    "auto".to_string()
}

/// Exact 1:1 mirror of Go `auto-skh/internal/model/types.go` `FarmProfile`.
#[allow(dead_code)]
#[derive(Clone, Debug, Deserialize)]
#[serde(default)]
pub struct FarmProfile {
    pub id: String,
    pub name: String,
    pub farm_mode: String, // "sp_tdlt" | "sp_normal" | "up_pet" | "private_ticket"
    pub default_map_td: i32,
    pub default_map_nm: i32,
    pub default_map_xd: i32,
    pub zone_strategy: String, // "empty" | "fixed"
    pub fixed_zone_id: i32,
    pub max_players_zone: i32,
    pub no_exp_switch_sec: i32,
    pub no_exp_restart_sec: i32,

    pub auto_buy_tdlt: bool,
    pub tdlt_item_id: i32,
    pub tdlt_min_minutes: i32,
    pub auto_buy_lucky: bool,
    pub lucky_grass_qty: i32,
    pub auto_buy_ticket: bool,
    pub auto_buy_goldbar: bool,
    pub auto_get_title: bool,
    pub pet_wiggle: bool,
    pub min_gem_keep: i32,
    pub auto_buy_charm: bool,
    pub charm_duration: String,
    #[serde(default, deserialize_with = "de_null_vec")]
    pub charm_ids: Vec<i32>,
    pub auto_bean_hp: i32,
    pub auto_bean_mp: i32,
    pub auto_purple_grape: i32,
    pub auto_ask_clan_bean: bool,
    pub auto_up_potential: bool,
    pub target_hp: i32,
    pub target_ki: i32,
    pub target_sd: i32,

    pub keep_all_skh: bool,
    #[serde(default, deserialize_with = "de_null_vec")]
    pub keep_skh_sets: Vec<String>,
    pub min_keep_stars: i32,
    pub auto_store_house: bool,
    pub on_box_full: String,
    pub auto_sell_trash: bool,
    pub pick_all: bool,
    #[serde(default, deserialize_with = "de_null_vec")]
    pub pick_item_ids: Vec<i32>,
    #[serde(default, deserialize_with = "de_null_vec")]
    pub sell_item_ids: Vec<i32>,
    #[serde(default, deserialize_with = "de_null_vec")]
    pub drop_item_ids: Vec<i32>,

    pub game_speed: f64,
    pub char_speed: i32,
    pub target_fps: i32,
    pub black_screen_vps: bool,
    pub show_mob_graphics: bool,
    pub show_char_graphics: bool,
    pub fast_attack_no_anim: bool,
    #[serde(default)]
    pub horizontal_inventory: bool,
    #[serde(default = "default_pace_mode")]
    pub attack_pace_mode: String, // "auto" (AIMD AutoPacer) | "turbo" | "safe_pc"
    pub attack_skill_mode: String,
    #[serde(default, deserialize_with = "de_null_vec")]
    pub attack_skill_slots: Vec<i32>,
    pub tele_to_mob_tdlt: bool,
    pub freeze_mobs: bool,
    pub headless_mode: bool,
    pub preferred_gender: i8,
    pub char_name_prefix: String,
}

impl Default for FarmProfile {
    fn default() -> Self {
        Self {
            id: "default".into(),
            name: "Mặc định".into(),
            farm_mode: "sp_tdlt".into(),
            default_map_td: 1,
            default_map_nm: 8,
            default_map_xd: 15,
            zone_strategy: "empty".into(),
            fixed_zone_id: 0,
            max_players_zone: 3,
            no_exp_switch_sec: 35,
            no_exp_restart_sec: 95,
            auto_buy_tdlt: true,
            tdlt_item_id: 521,
            tdlt_min_minutes: 20,
            auto_buy_lucky: false,
            lucky_grass_qty: 1,
            auto_buy_ticket: false,
            auto_buy_goldbar: true,
            auto_get_title: false,
            pet_wiggle: false,
            min_gem_keep: 5,
            auto_buy_charm: false,
            charm_duration: "1h".into(),
            charm_ids: Vec::new(),
            auto_bean_hp: 25,
            auto_bean_mp: 20,
            auto_purple_grape: 10,
            auto_ask_clan_bean: true,
            auto_up_potential: false,
            target_hp: 0,
            target_ki: 0,
            target_sd: 0,
            keep_all_skh: true,
            keep_skh_sets: Vec::new(),
            min_keep_stars: 3,
            auto_store_house: true,
            on_box_full: "keep_farming".into(),
            auto_sell_trash: true,
            pick_all: false,
            pick_item_ids: vec![77, 861],
            sell_item_ids: Vec::new(),
            drop_item_ids: Vec::new(),
            game_speed: 1.0,
            char_speed: 6,
            target_fps: 20,
            black_screen_vps: false,
            show_mob_graphics: true,
            show_char_graphics: true,
            fast_attack_no_anim: true,
            horizontal_inventory: false,
            attack_pace_mode: default_pace_mode(),
            attack_skill_mode: "punch_only".into(),
            attack_skill_slots: vec![1],
            tele_to_mob_tdlt: false,
            freeze_mobs: true,
            headless_mode: false,
            preferred_gender: -1,
            char_name_prefix: "skh".into(),
        }
    }
}

impl FarmProfile {
    pub fn is_tdlt_mode(&self) -> bool {
        self.farm_mode == "sp_tdlt" || self.farm_mode == "private_ticket"
    }
    pub fn is_pet_mode(&self) -> bool {
        self.farm_mode == "up_pet"
    }
    pub fn is_private_ticket_mode(&self) -> bool {
        self.farm_mode == "private_ticket"
    }
    pub fn default_map_for_gender(&self, gender: i8) -> u16 {
        match gender {
            1 => self.default_map_nm.max(0) as u16,
            2 => self.default_map_xd.max(0) as u16,
            _ => self.default_map_td.max(0) as u16,
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_go_json_with_null_slices_and_visual_fields() {
        let raw = r#"{"id":"p1","farm_mode":"sp_normal","charm_ids":null,"keep_skh_sets":null,"pick_item_ids":null,"sell_item_ids":null,"drop_item_ids":null,"attack_skill_slots":null,"target_fps":25,"char_speed":8,"black_screen_vps":true,"show_mob_graphics":false}"#;
        let p: FarmProfile = serde_json::from_str(raw).expect("must parse Go null slices");
        assert_eq!(p.target_fps, 25);
        assert_eq!(p.char_speed, 8);
        assert!(p.black_screen_vps);
        assert!(!p.show_mob_graphics);
        assert!(p.charm_ids.is_empty());
        assert!(p.pick_item_ids.is_empty());
    }
}
