use crate::bot::filter::{item_skh_set_name, item_stars, set_name_from_option_id};
use crate::bot::fsm::{BotEvent, BotFsm};
use crate::bot::profile::FarmProfile;
use crate::bot::shop::SkhShopManager;
use crate::state::{ItemMapState, ItemOption, ItemSlot, MenuState, MobState, NpcState, SessionState};
use crate::world::graph::MapGraph;
use crate::world::shared::{MobTemplateMeta, SharedWorld, SkillMeta};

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

#[test]
fn combat_never_abandons_1hp_mob_across_intermediate_ticks() {
    let mut prof = FarmProfile::default();
    prof.farm_mode = "sp_normal".into();
    prof.default_map_td = 1;
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    let mut fsm = BotFsm::new(prof);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.map_id = 1;
    st.hp = 1000;
    st.hp_max = 1000;
    st.mp = 1000;
    st.mp_max = 1000;
    st.cx = 200;
    st.cy = 200;
    st.skill_ids = vec![0];
    st.mobs = vec![
        MobState { mob_id: 1, template_id: 1, hp: 500, max_hp: 500, x: 205, y: 200, x_first: 205, y_first: 200, status: 5, level_boss: 0, is_boss: false, is_die: false },
        MobState { mob_id: 2, template_id: 1, hp: 500, max_hp: 500, x: 202, y: 200, x_first: 202, y_first: 200, status: 5, level_boss: 0, is_boss: false, is_die: false },
    ];
    let (p1, _) = fsm.tick(&mut st, &graph, &world, 1000);
    assert!(p1.iter().any(|p| p.cmd == 54));
    assert_eq!(fsm.locked_mob_id, Some(2));
    let _ = fsm.tick(&mut st, &graph, &world, 1033);
    assert_eq!(fsm.locked_mob_id, Some(2));
    st.mobs[1].hp = 1;
    st.mobs[0].x = 200;
    let (p3, _) = fsm.tick(&mut st, &graph, &world, 1400);
    assert_eq!(fsm.locked_mob_id, Some(2));
    assert!(p3.iter().any(|p| p.cmd == 54 && p.data.first() == Some(&2)));
}

#[test]
fn loot_pick_separates_move_and_pick_into_two_ticks() {
    let mut prof = FarmProfile::default();
    prof.farm_mode = "sp_normal".into();
    prof.default_map_td = 1;
    prof.pick_all = true;
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    let mut fsm = BotFsm::new(prof);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.map_id = 1;
    st.hp = 1000;
    st.hp_max = 1000;
    st.mp = 1000;
    st.mp_max = 1000;
    st.cx = 100;
    st.cy = 200;
    st.items = vec![ItemMapState { item_map_id: 77, template_id: 0, x: 220, y: 200, player_id: -1 }];

    let (p1, _) = fsm.tick(&mut st, &graph, &world, 1000);
    assert!(p1.iter().any(|p| p.cmd == -7));
    assert!(!p1.iter().any(|p| p.cmd == -20));

    let (p2, _) = fsm.tick(&mut st, &graph, &world, 1200);
    assert!(p2.iter().any(|p| p.cmd == -20));
}

#[test]
fn purple_grape_triggers_when_stamina_low() {
    let mut prof = FarmProfile::default();
    prof.auto_purple_grape = 20;
    prof.default_map_td = 1;
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    let mut fsm = BotFsm::new(prof);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.map_id = 1;
    st.hp = 1000;
    st.hp_max = 1000;
    st.mp = 1000;
    st.mp_max = 1000;
    st.stamina = 10;
    st.max_stamina = 100;
    st.bag = vec![Some(ItemSlot { template_id: 211, quantity: 5, index_ui: 0, options: vec![] })];

    let (p1, _) = fsm.tick(&mut st, &graph, &world, 1000);
    assert!(p1.iter().any(|p| p.cmd == -43));
}

#[test]
fn pick_attack_skill_maps_skill_id_to_template_id() {
    let mut prof = FarmProfile::default();
    prof.farm_mode = "sp_normal".into();
    prof.default_map_xd = 15;
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    let mut fsm = BotFsm::new(prof);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    world.meta.write().unwrap().skills.insert(
        28,
        SkillMeta {
            skill_id: 28,
            template_id: 4,
            name: "Đấm Galick".into(),
            skill_type: 1,
            mana_use_type: 0,
            mana_use: 5,
            cooldown_ms: 400,
            dx: 60,
            dy: 60,
            max_fight: 1,
            damage: 100,
        },
    );
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.gender = 2;
    st.map_id = 15;
    st.hp = 1000;
    st.hp_max = 1000;
    st.mp = 1000;
    st.mp_max = 1000;
    st.cx = 200;
    st.cy = 200;
    st.skill_ids = vec![28];
    st.mobs = vec![MobState {
        mob_id: 1,
        template_id: 1,
        hp: 500,
        max_hp: 500,
        x: 210,
        y: 200,
        x_first: 210,
        y_first: 200,
        status: 5,
        level_boss: 0,
        is_boss: false,
        is_die: false,
    }];
    let (pkts, _) = fsm.tick(&mut st, &graph, &world, 1000);
    let sel = pkts.iter().find(|p| p.cmd == 34).expect("select_skill packet");
    assert_eq!(sel.data, vec![0, 4]);
}

#[test]
fn tdlt_moves_to_flying_mob_and_recovers_after_whiff() {
    let mut prof = FarmProfile::default();
    prof.farm_mode = "sp_tdlt".into();
    prof.default_map_xd = 15;
    prof.tele_to_mob_tdlt = false;
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    let mut fsm = BotFsm::new(prof);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    world.meta.write().unwrap().mobs.insert(
        7,
        MobTemplateMeta { id: 7, mob_type: 4, name: "Phi long".into(), hp: 500 },
    );
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.gender = 2;
    st.map_id = 15;
    st.hp = 1000;
    st.hp_max = 1000;
    st.mp = 1000;
    st.mp_max = 1000;
    st.cx = 1100;
    st.cy = 264;
    st.can_auto_play = true;
    st.mobs = vec![MobState {
        mob_id: 1,
        template_id: 7,
        hp: 500,
        max_hp: 500,
        x: 400,
        y: 160,
        x_first: 400,
        y_first: 160,
        status: 5,
        level_boss: 0,
        is_boss: false,
        is_die: false,
    }];
    let (p_fly, _) = fsm.tick(&mut st, &graph, &world, 1000);
    assert!(p_fly.iter().any(|p| p.cmd == -7), "must move toward flying mob even with TDLT");
    assert!(!p_fly.iter().any(|p| p.cmd == 54));

    st.mobs[0].template_id = 1;
    st.mobs[0].y = 264;
    fsm.last_hit_mob_id = Some(1);
    fsm.last_hit_mob_hp = 500;
    fsm.same_mob_miss_count = 3;
    let (p_whiff, _) = fsm.tick(&mut st, &graph, &world, 1500);
    assert!(p_whiff.iter().any(|p| p.cmd == -7), "must move closer after 3 misses");
}

#[test]
fn exit_home_walks_to_village_portal_before_offline_change() {
    let mut prof = FarmProfile::default();
    prof.default_map_xd = 15;
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    let mut fsm = BotFsm::new(prof);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.gender = 2;
    st.map_id = 23;
    st.hp = 1000;
    st.hp_max = 1000;
    st.cx = 420;
    st.cy = 336;
    st.map_entered_ms = 100;
    st.waypoints = vec![crate::state::Waypoint {
        min_x: 560,
        min_y: 260,
        max_x: 640,
        max_y: 336,
        is_enter: false,
        is_offline: true,
        name: "Làng Kakarot".into(),
    }];
    let (p1, _) = fsm.tick(&mut st, &graph, &world, 2000);
    assert!(p1.iter().any(|p| p.cmd == -7), "must walk to home door first");
    assert!(st.cx > 420);
    st.cx = 600;
    st.cy = 336;
    let (p2, _) = fsm.tick(&mut st, &graph, &world, 3500);
    assert!(p2.iter().any(|p| p.cmd == -33), "must send get_map_offline inside door hitbox");
}

#[test]
fn loot_pick_blacklists_ghost_item_after_3_retries_and_resumes_combat() {
    let mut prof = FarmProfile::default();
    prof.farm_mode = "sp_normal".into();
    prof.default_map_xd = 15;
    prof.pick_all = true;
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    let mut fsm = BotFsm::new(prof);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.gender = 2;
    st.map_id = 15;
    st.hp = 1000;
    st.hp_max = 1000;
    st.mp = 1000;
    st.mp_max = 1000;
    st.cx = 300;
    st.cy = 312;
    // Ghost item that server never deletes on pick_item
    st.items = vec![ItemMapState { item_map_id: 99, template_id: 190, x: 300, y: 312, player_id: -1 }];
    st.mobs = vec![MobState {
        mob_id: 1,
        template_id: 1,
        hp: 200,
        max_hp: 200,
        x: 310,
        y: 312,
        x_first: 310,
        y_first: 312,
        status: 5,
        level_boss: 0,
        is_boss: false,
        is_die: false,
    }];

    // 3 pick attempts spaced >= 500ms apart
    for step in 0..3 {
        let (p, _) = fsm.tick(&mut st, &graph, &world, 1000 + step * 500);
        assert!(p.iter().any(|pkt| pkt.cmd == -20), "attempt {} should try pick", step + 1);
    }
    // 4th tick: ghost item must be blacklisted for 60s and bot immediately resumes attacking mob!
    let (p4, _) = fsm.tick(&mut st, &graph, &world, 3000);
    assert!(!p4.iter().any(|pkt| pkt.cmd == -20), "ghost item must be skipped");
    assert!(p4.iter().any(|pkt| pkt.cmd == 54), "bot must resume attacking mob");
}

#[test]
fn exp_ring_wraps_safely_past_128_hits() {
    let mut fsm = BotFsm::new(FarmProfile::default());
    for i in 0..300i64 {
        fsm.record_exp_hit(1_000 + i * 200);
    }
    assert!(fsm.exp_head < fsm.exp_ring.len());
    assert_eq!(fsm.hits_per_min(1_000 + 299 * 200), 128);
}

#[test]
fn transport_pending_pauses_xmap_and_sends_zero_spam_mid_flight() {
    let mut prof = FarmProfile::default();
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    prof.auto_buy_tdlt = false;
    prof.auto_buy_goldbar = false;
    let mut fsm = BotFsm::new(prof);
    fsm.override_map_id = Some(5);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.gender = 1;
    st.map_id = 25;
    st.hp = 1000;
    st.hp_max = 1000;
    st.transport_pending = true;
    st.transport_ready_at_ms = 20_000;
    st.transport_expire_at_ms = 35_000;

    let (p1, _) = fsm.tick(&mut st, &graph, &world, 5_000);
    assert!(p1.is_empty(), "must wait silently during free spaceship flight");
    assert_eq!(fsm.fsm_state, "TRAVEL");

    let (p2, _) = fsm.tick(&mut st, &graph, &world, 21_000);
    assert!(p2.iter().any(|p| p.cmd == -105), "fallback transport_now only after ready_at_ms");
}

#[test]
fn sell_trash_targets_shop_npc_uron_instead_of_spaceship() {
    let mut prof = FarmProfile::default();
    prof.auto_store_house = false;
    prof.auto_sell_trash = true;
    prof.auto_buy_tdlt = false;
    prof.auto_buy_goldbar = false;
    let mut fsm = BotFsm::new(prof);
    fsm.pending_force_sell = true;
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.gender = 1;
    st.map_id = 25;
    st.hp = 1000;
    st.hp_max = 1000;
    st.cx = 360;
    st.cy = 336;
    // Spaceship NPC 11 appears FIRST in st.npcs, Uron (16) appears second!
    st.npcs = vec![
        NpcState { template_id: 11, status: 1, x: 120, y: 336 },
        NpcState { template_id: 16, status: 1, x: 380, y: 336 },
    ];

    let (pkts, _) = fsm.tick(&mut st, &graph, &world, 2_000);
    let open = pkts.iter().find(|p| p.cmd == 33).expect("must open NPC menu");
    assert_eq!(open.data, vec![0, 16], "must open Uron (16), never Spaceship (11)");
}

#[test]
fn shop_charm_respects_selected_duration_and_bounded_approach() {
    let mut prof = FarmProfile::default();
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    prof.auto_buy_tdlt = false;
    prof.auto_buy_goldbar = false;
    prof.auto_buy_charm = true;
    prof.charm_duration = "8h".into();
    prof.charm_ids = vec![219];
    prof.min_gem_keep = 0;

    let mut fsm = BotFsm::new(prof);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.gender = 1;
    st.map_id = 43; // Vách núi Moori (42 + 1)
    st.hp = 1000;
    st.hp_max = 1000;
    st.luong = 50;
    st.cx = 100;
    st.cy = 336;
    st.npcs = vec![NpcState { template_id: 21, status: 1, x: 900, y: 336 }];

    // Without TĐLT, approaching NPC 800px away MUST use bounded hop <= 96px (zero >800px RESET_POINT jump)
    let (p_walk, _) = fsm.tick(&mut st, &graph, &world, 2_000);
    assert!(p_walk.iter().any(|p| p.cmd == -7));
    assert!((st.cx - 100).abs() <= 96, "must walk bounded, jumped to {}", st.cx);

    // At NPC with 1h/8h/1m menu open -> must choose index 1 ("Bùa 8 giờ")
    st.cx = 900;
    st.menu = Some(MenuState {
        npc_id: 21,
        chat: String::new(),
        options: vec!["Bùa 1 giờ".into(), "Bùa 8 giờ".into(), "Bùa 1 tháng".into()],
        is_magic_tree: false,
        use_cmd22: false,
    });
    let (p_menu, _) = fsm.tick(&mut st, &graph, &world, 3_500);
    let cm = p_menu.iter().find(|p| p.cmd == 32).expect("confirm_menu");
    assert_eq!(cm.data.last().copied(), Some(1), "must select 8h menu index 1");
}

#[test]
fn multi_target_attack_hits_multiple_mobs_when_max_fight_gt_1() {
    let mut prof = FarmProfile::default();
    prof.farm_mode = "sp_normal".into();
    prof.attack_skill_mode = "auto_all".into();
    prof.default_map_nm = 8;
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    prof.auto_buy_tdlt = false;
    prof.auto_buy_goldbar = false;
    let mut fsm = BotFsm::new(prof);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    world.meta.write().unwrap().skills.insert(
        40,
        SkillMeta {
            skill_id: 40,
            template_id: 17,
            name: "Liên hoàn".into(),
            skill_type: 1,
            mana_use_type: 0,
            mana_use: 10,
            cooldown_ms: 400,
            dx: 120,
            dy: 80,
            max_fight: 3,
            damage: 150,
        },
    );
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.gender = 1;
    st.map_id = 8;
    st.hp = 1000;
    st.hp_max = 1000;
    st.mp = 1000;
    st.mp_max = 1000;
    st.cx = 200;
    st.cy = 336;
    st.skill_ids = vec![40];
    st.mobs = vec![
        MobState { mob_id: 1, template_id: 1, hp: 500, max_hp: 500, x: 210, y: 336, x_first: 210, y_first: 336, status: 5, level_boss: 0, is_boss: false, is_die: false },
        MobState { mob_id: 2, template_id: 1, hp: 500, max_hp: 500, x: 240, y: 336, x_first: 240, y_first: 336, status: 5, level_boss: 0, is_boss: false, is_die: false },
        MobState { mob_id: 3, template_id: 1, hp: 500, max_hp: 500, x: 260, y: 336, x_first: 260, y_first: 336, status: 5, level_boss: 0, is_boss: false, is_die: false },
    ];

    let (pkts, _) = fsm.tick(&mut st, &graph, &world, 1_000);
    let atk = pkts.iter().find(|p| p.cmd == 54).expect("attack_mobs packet");
    // Data contains 3 mob_ids + 1 trailing cdir byte
    assert_eq!(atk.data.len(), 4, "must target 3 mobs + dir byte");
}
