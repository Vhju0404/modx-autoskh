//! Regression & DST tests for Auto SKH v2.7.0 Combat v2.6.4 + Luật 17 Non-TĐLT + MaintCountdown.

use crate::bot::combat_helper::pick_best_mob;
use crate::bot::fsm::{BotEvent, BotFsm};
use crate::bot::profile::FarmProfile;
use crate::state::{MobState, OtherCharState, SessionState};
use crate::world::graph::MapGraph;
use crate::world::shared::{SharedWorld, SkillMeta};

fn mk_mob(id: u8, x: i16, y: i16, hp: i64) -> MobState {
    MobState {
        mob_id: id,
        template_id: 1,
        hp,
        max_hp: 500,
        x,
        y,
        x_first: x,
        y_first: y,
        status: 5,
        level_boss: 0,
        is_boss: false,
        is_die: false,
    }
}

#[test]
fn anti_ks_prefers_close_live_mob_over_far_cluster_when_rival_or_non_tdlt() {
    let mut st = SessionState::default();
    st.char_id = 100;
    st.cx = 200;
    st.cy = 336;
    // Close solo mob at x=280 (dist=80) vs far 3-mob cluster at x=560 (dist=360)
    let mobs = vec![
        mk_mob(1, 280, 336, 500),
        mk_mob(2, 560, 336, 500),
        mk_mob(3, 570, 336, 500),
        mk_mob(4, 580, 336, 500),
    ];
    let refs: Vec<&MobState> = mobs.iter().collect();

    // Non-TĐLT (`tdlt_blink=false`): MUST pick close mob #1 (never walk 360px past close mob!)
    let pick_norm = pick_best_mob(&st, &refs, None, 48, 40, false).unwrap();
    assert_eq!(pick_norm.mob_id, 1);

    // TĐLT with rival present: MUST also pick close mob #1 (cluster_w=20)
    st.others.push(OtherCharState {
        char_id: 999,
        clan_id: -1,
        name: "rival".into(),
        gender: 0,
        type_pk: 0,
        hp: 1000,
        max_hp: 1000,
        x: 300,
        y: 336,
        is_die: false,
    });
    assert!(st.has_other_rival_unit());
    let pick_rival = pick_best_mob(&st, &refs, None, 48, 40, true).unwrap();
    assert_eq!(pick_rival.mob_id, 1);
}

#[test]
fn non_tdlt_separates_mid_combat_skill_switch_and_enforces_415ms_floor() {
    let mut prof = FarmProfile::default();
    prof.farm_mode = "sp_normal".into();
    prof.attack_skill_mode = "auto_all".into();
    prof.default_map_td = 1;
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    prof.auto_buy_tdlt = false;
    prof.auto_buy_goldbar = false;

    let mut fsm = BotFsm::new(prof);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    {
        let mut meta = world.meta.write().unwrap();
        meta.skills.insert(
            1,
            SkillMeta {
                skill_id: 1, template_id: 0, name: "Đấm".into(), skill_type: 1,
                mana_use_type: 0, mana_use: 0, cooldown_ms: 400, dx: 60, dy: 60, max_fight: 1, damage: 100,
            },
        );
        meta.skills.insert(
            2,
            SkillMeta {
                skill_id: 2, template_id: 1, name: "Kamejoko".into(), skill_type: 1,
                mana_use_type: 0, mana_use: 10, cooldown_ms: 600, dx: 200, dy: 80, max_fight: 2, damage: 200,
            },
        );
    }
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.map_id = 1;
    st.hp = 1000;
    st.hp_max = 1000;
    st.mp = 1000;
    st.mp_max = 1000;
    st.cx = 200;
    st.cy = 336;
    st.skill_ids = vec![1, 2];
    st.selected_skill_tpl = 0; // Already had Punch selected from prior attack
    fsm.last_attack_ms = 5_000;
    st.mobs = vec![mk_mob(1, 210, 336, 500)];

    // At T+300ms (< 415ms floor): MUST NOT switch skill & fire early in Non-TĐLT!
    let (p_early, _) = fsm.tick(&mut st, &graph, &world, 5_300);
    assert!(p_early.is_empty(), "non-TDLT switch must wait >= 415ms");

    // At T+420ms: MUST send ONLY select_skill(1), NOT cmd 54 in the same tick!
    let (p_sel, _) = fsm.tick(&mut st, &graph, &world, 5_420);
    assert!(p_sel.iter().any(|p| p.cmd == 34 && p.data == vec![0, 1]), "must send select_skill(1)");
    assert!(!p_sel.iter().any(|p| p.cmd == 54), "must NOT bundle cmd 54 on skill-switch tick");

    // At T+550ms (+130ms settle >= 120ms): fires cmd 54 with strictly 1 mobId!
    let (p_atk, _) = fsm.tick(&mut st, &graph, &world, 5_550);
    let atk = p_atk.iter().find(|p| p.cmd == 54).expect("must fire cmd 54 after settle");
    assert_eq!(atk.data.len(), 2, "non-TDLT must send strictly 1 mobId + dir");
}

#[test]
fn blacklist_3500ms_clears_immediately_on_respawn_and_zero_hit_breaker_fires_after_3_mobs() {
    let mut prof = FarmProfile::default();
    prof.farm_mode = "sp_normal".into();
    prof.default_map_td = 1;
    prof.auto_store_house = false;
    prof.auto_sell_trash = false;
    prof.auto_buy_tdlt = false;
    prof.auto_buy_goldbar = false;
    let mut fsm = BotFsm::new(prof);
    let world = SharedWorld::load(std::path::Path::new("nonexistent"));
    let graph = MapGraph::nro_default();
    let mut st = SessionState::default();
    st.map_id = 1;
    st.zone_id = 2;
    st.hp = 1000;
    st.hp_max = 1000;
    st.mp = 1000;
    st.mp_max = 1000;
    st.cx = 200;
    st.cy = 336;
    st.mobs = vec![mk_mob(1, 205, 336, 500), mk_mob(2, 210, 336, 500), mk_mob(3, 215, 336, 500)];

    // Mob 1 blacklisted via 3 misses -> cleared immediately when cmd=-13 pushes mob_id 1 into respawned_mob_ids!
    fsm.mob_blacklist.insert(1, 50_000);
    st.respawned_mob_ids.push(1);
    let _ = fsm.tick(&mut st, &graph, &world, 10_000);
    assert!(!fsm.mob_blacklist.contains_key(&1), "cmd=-13 respawn must clear blacklist at 0ms");

    // Simulate 3 consecutive 0-hit mobs -> circuit breaker MUST trigger 3.5s backoff + raise pacer floor!
    let floor_before = fsm.pacer.dynamic_floor_ms;
    for i in 0..3 {
        fsm.locked_mob_id = Some(i + 1);
        fsm.last_hit_mob_id = Some(i + 1);
        fsm.last_hit_mob_hp = 500;
        fsm.same_mob_miss_count = 3;
        let _ = fsm.tick(&mut st, &graph, &world, 20_000 + (i as i64) * 200);
    }
    assert!(fsm.combat_backoff_until_ms >= 23_900, "zero-hit breaker must arm 3.5s backoff");
    assert!(fsm.pacer.dynamic_floor_ms >= floor_before + 20, "zero-hit breaker must bump pacer floor");
}

#[test]
fn fsm_emits_maint_countdown_and_active_maintenance_events() {
    let mut prof = FarmProfile::default();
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

    st.pending_info_queue.push("Thông báo: Server sẽ bảo trì sau 10 phút nữa".into());
    let (_, evs1) = fsm.tick(&mut st, &graph, &world, 1_000);
    assert!(
        evs1.iter().any(|e| matches!(e, BotEvent::MaintCountdown(600, _))),
        "expected MaintCountdown(600), got {:?}",
        evs1
    );

    st.pending_dialog_queue.push("Server đang bảo trì, vui lòng quay lại sau".into());
    let (_, evs2) = fsm.tick(&mut st, &graph, &world, 2_000);
    assert!(
        evs2.iter().any(|e| matches!(e, BotEvent::ServerMaintenance(_))),
        "expected ServerMaintenance, got {:?}",
        evs2
    );
}
