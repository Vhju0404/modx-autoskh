//! Shared pure combat helpers for Auto SKH (ported from Up Vàng + Auto Up Zin):
//! - AIMD `AutoPacer`-aware skill selector (`punch_only`, `melee_only`, `auto_all`/`all`, `slots`)
//! - 2-phase cluster mob selector preserving strict Lock-Until-Dead 1-HP invariant
//! - Multi-target `attack_mobs` (`max_fight`) + `skill_type==4` + `tpl 10/11`
//! - Flying mob alignment (`FLY_BESIDE_PX=20`, `FLY_MELEE_RANGE_Y=18`) + `AirHoverState` (`±4px/2.5s`)

use crate::bot::profile::FarmProfile;
use crate::bot::tuner::AutoPacer;
use crate::proto::codec::Packet;
use crate::proto::tx;
use crate::state::{MobState, SessionState};
use crate::world::shared::{SharedWorld, SkillMeta};

pub const PUNCH_PRIORITY: [i8; 3] = [0, 2, 4];
pub const MELEE_PRIORITY: [i8; 5] = [17, 0, 2, 4, 9];
pub const ALL_SKILL_PRIORITY: [i8; 8] = [17, 0, 2, 4, 1, 3, 5, 9];

pub const FLY_MELEE_RANGE_Y: i16 = 18;
pub const FLY_BESIDE_PX: i16 = 20;
pub const HOVER_KEEP_MS: i64 = 2_500;
pub const HOVER_KEEP_PX: i16 = 4;

pub fn is_safe_town_or_npc_map(map_id: u16) -> bool {
    matches!(map_id, 0 | 5 | 7 | 13 | 14 | 20 | 21..=26 | 42..=48 | 84)
}

pub fn is_support_skill(tpl_id: i8) -> bool {
    matches!(tpl_id, 6 | 7 | 8 | 12 | 13 | 14 | 19 | 21)
}

pub fn is_punch_skill(tpl_id: i8) -> bool {
    matches!(tpl_id, 0 | 2 | 4)
}

pub fn is_melee_skill(tpl_id: i8) -> bool {
    matches!(tpl_id, 0 | 2 | 4 | 17 | 9)
}

pub fn is_offensive_skill(sk: &SkillMeta) -> bool {
    (sk.skill_type == 1 || sk.skill_type == 4 || sk.template_id == 10 || sk.template_id == 11)
        && !is_support_skill(sk.template_id)
}

pub fn is_fly_mob(m: &MobState, world: &SharedWorld) -> bool {
    matches!(world.mob_type(m.template_id), 4 | 5)
}

pub fn is_mob_alive_for_combat(m: &MobState) -> bool {
    !m.is_die && m.hp > 0 && m.status != 0 && m.status != 1
}

/// Server-canonical mob anchor `(x_first, y_first)` matching `UpSmProCombatHelper.MobAnchor`.
pub fn mob_anchor(m: &MobState) -> (i16, i16) {
    (
        if m.x_first > 0 { m.x_first } else { m.x },
        if m.y_first > 0 { m.y_first } else { m.y },
    )
}

pub fn has_enough_mp(st: &SessionState, sk: &SkillMeta) -> bool {
    if sk.template_id == 10 || sk.template_id == 11 {
        return st.mp >= st.mp_max / 100;
    }
    let need_mp = match sk.mana_use_type {
        2 => 1,
        1 => (st.mp_max * sk.mana_use as i64) / 100,
        _ => sk.mana_use as i64,
    };
    st.mp >= need_mp
}

pub fn effective_skill_range(sk: Option<&SkillMeta>) -> (i16, i16) {
    match sk {
        Some(s) if is_melee_skill(s.template_id) || s.dx <= 64 => {
            let rx = if s.dx > 0 { (s.dx - 8).clamp(44, 54) } else { 48 };
            let ry = if s.dy > 0 { (s.dy - 14).clamp(36, 48) } else { 40 };
            (rx, ry)
        }
        Some(s) => {
            let rx = (s.dx - 14).clamp(64, 240);
            let ry = if s.dy > 0 { (s.dy - 12).clamp(42, 120) } else { 48 };
            (rx, ry)
        }
        None => (48, 40),
    }
}

pub fn compute_effective_vertical_range(base_range_y: i16, is_fly: bool) -> i16 {
    if is_fly { base_range_y.min(FLY_MELEE_RANGE_Y) } else { base_range_y }
}

pub fn compute_flying_stand_x(cur_x: i16, anchor_x: i16, map_width: i16, flip_side: bool) -> i16 {
    let max_w = if map_width > 48 { map_width - 24 } else { 2000 };
    let mut side: i16 = if cur_x > anchor_x { 1 } else { -1 };
    if flip_side {
        side = -side;
    }
    let mut cand = anchor_x.saturating_add(side * FLY_BESIDE_PX);
    if cand < 24 || cand > max_w {
        cand = anchor_x.saturating_sub(side * FLY_BESIDE_PX);
    }
    cand.clamp(24, max_w)
}

pub fn compute_combat_stand_y(target_y: i16, floor_y: i16, is_fly: bool) -> i16 {
    if is_fly {
        return target_y;
    }
    if floor_y > 0 && (floor_y - target_y).abs() <= 48 {
        floor_y
    } else {
        target_y
    }
}

pub fn compute_cluster_stand_x(primary: &MobState, mobs: &[&MobState], range_x: i16) -> i16 {
    let (px, py) = mob_anchor(primary);
    if mobs.len() <= 1 || range_x < 24 {
        return px;
    }
    let safe_range = (range_x - 8).max(16);
    let span = ((safe_range as i32) * 2).clamp(80, 280);
    let mut sum_x: i64 = px as i64;
    let mut count: i64 = 1;
    for m in mobs {
        if m.mob_id == primary.mob_id {
            continue;
        }
        let (mx, my) = mob_anchor(m);
        if ((mx - px).abs() as i32) <= span && (my - py).abs() <= 48 {
            sum_x += mx as i64;
            count += 1;
        }
    }
    let mut center = (sum_x / count) as i16;
    let diff = center - px;
    if diff.abs() > safe_range {
        center = px + diff.signum() * safe_range;
    }
    center
}

pub fn can_tdlt_stand_still_for_mob(
    tdlt_on: bool,
    tele_to_mob_tdlt: bool,
    mob_template_id: i16,
    is_fly: bool,
    same_mob_miss_count: u8,
    dx: i16,
    dy: i16,
    range_x: i16,
    range_y: i16,
) -> bool {
    if !tdlt_on || tele_to_mob_tdlt || mob_template_id == 0 || same_mob_miss_count >= 2 {
        return false;
    }
    if is_fly && (dx > range_x || dy > compute_effective_vertical_range(range_y, true)) {
        return false;
    }
    true
}

/// Anti-air-hover guard (`±4px / 2.5s`) preventing TeaMobi RESET_POINT drops while attacking flying mobs.
#[derive(Default)]
pub struct AirHoverState {
    last_x: i16,
    last_y: i16,
    last_move_ms: i64,
    nudge_dir: i16,
}

impl AirHoverState {
    pub fn reset(&mut self) {
        self.last_x = 0;
        self.last_y = 0;
        self.last_move_ms = 0;
        self.nudge_dir = 0;
    }

    pub fn tick_hover_keep(&mut self, st: &mut SessionState, airborne: bool, now_ms: i64, out: &mut Vec<Packet>) -> bool {
        if !airborne {
            self.last_move_ms = 0;
            return false;
        }
        if self.last_move_ms == 0 || st.cx != self.last_x || st.cy != self.last_y {
            self.last_x = st.cx;
            self.last_y = st.cy;
            self.last_move_ms = now_ms;
            return false;
        }
        if now_ms - self.last_move_ms < HOVER_KEEP_MS {
            return false;
        }
        self.nudge_dir = if self.nudge_dir >= 0 { -1 } else { 1 };
        let max_w = st.map_grid.as_ref().map(|g| (g.pxw() - 12).max(24)).unwrap_or(2000);
        let nx = (st.cx + self.nudge_dir * HOVER_KEEP_PX).clamp(12, max_w);
        st.cx = nx;
        st.cx_send = nx;
        self.last_x = nx;
        self.last_y = st.cy;
        self.last_move_ms = now_ms;
        out.push(tx::char_move(true, nx, Some(st.cy)));
        true
    }
}

pub fn is_skill_ready_with_pacer(
    st: &SessionState,
    sk: &SkillMeta,
    pace_mode: &str,
    pacer: &AutoPacer,
    now_ms: i64,
) -> bool {
    if !is_offensive_skill(sk) || !has_enough_mp(st, sk) {
        return false;
    }
    if sk.template_id == 9 && st.hp_percent() <= 35 {
        return false;
    }
    let Some(&last) = st.skill_last_use_ms.get(&(sk.template_id as i16)) else {
        return true;
    };
    let cd = pacer.compute_cooldown_ms(sk.template_id, sk.cooldown_ms, pace_mode);
    now_ms - last >= cd
}

/// Returns `(ready_skill, range_reference_skill)` using `AutoPacer` cooldowns and conservative 55% punch finish.
pub fn pick_attack_skill(
    st: &SessionState,
    prof: &FarmProfile,
    world: &SharedWorld,
    pacer: &AutoPacer,
    target: &MobState,
    now_ms: i64,
) -> (Option<SkillMeta>, Option<SkillMeta>) {
    if st.skill_ids.is_empty() {
        return (None, None);
    }
    let Ok(meta) = world.meta.read() else { return (None, None) };
    let learned: Vec<&SkillMeta> = st
        .skill_ids
        .iter()
        .filter_map(|sid| meta.skills.get(sid))
        .collect();
    if learned.is_empty() {
        return (None, None);
    }

    let mode = prof.attack_skill_mode.trim().to_ascii_lowercase();
    let pace = prof.attack_pace_mode.as_str();
    let mut range_ref: Option<SkillMeta> = None;
    let mut best_ready: Option<(i32, SkillMeta)> = None;
    let mut punch_ready: Option<SkillMeta> = None;

    let mut consider = |sk: &SkillMeta| -> bool {
        if !is_offensive_skill(sk) {
            return false;
        }
        if range_ref.is_none() {
            range_ref = Some(sk.clone());
        }
        if !is_skill_ready_with_pacer(st, sk, pace, pacer, now_ms) {
            return true;
        }
        if is_punch_skill(sk.template_id) && punch_ready.is_none() {
            punch_ready = Some(sk.clone());
        }
        let mut score = (sk.max_fight as i32) * 100 - sk.cooldown_ms / 50;
        if sk.skill_type == 4 {
            score += 250;
        }
        if is_punch_skill(sk.template_id) {
            score += 60;
        }
        if best_ready.as_ref().map(|(bs, _)| score > *bs).unwrap_or(true) {
            best_ready = Some((score, sk.clone()));
        }
        true
    };

    if mode == "slots" && !prof.attack_skill_slots.is_empty() {
        let mut found_slot_off = false;
        for &slot_1 in &prof.attack_skill_slots {
            if slot_1 >= 1 {
                if let Some(&sk) = learned.get((slot_1 - 1) as usize) {
                    if consider(sk) {
                        found_slot_off = true;
                    }
                }
            }
        }
        // Fallback to basic punch if selected slot(s) are empty, non-offensive, or unlearned (prevents combat freeze)
        if !found_slot_off {
            for &tpl in &PUNCH_PRIORITY {
                if let Some(&sk) = learned.iter().find(|s| s.template_id == tpl) {
                    consider(sk);
                }
            }
        }
    } else {
        let priority: &[i8] = match mode.as_str() {
            "melee_only" => &MELEE_PRIORITY,
            "auto_all" | "all" => &ALL_SKILL_PRIORITY,
            _ => &PUNCH_PRIORITY,
        };
        for &tpl in priority {
            if let Some(&sk) = learned.iter().find(|s| s.template_id == tpl) {
                consider(sk);
            }
        }
        if mode == "auto_all" || mode == "all" {
            for &sk in &learned {
                consider(sk);
            }
        }
    }

    // Conservative 55% punch finish on 1-HP or low-HP mobs in melee reach (never downgrades near full HP!)
    if let Some(p) = punch_ready {
        if target.template_id != 0 && st.dam_goc > 0 {
            let (prx, pry) = effective_skill_range(Some(&p));
            let pct = if p.damage >= 50 { p.damage as i64 } else { 100 };
            let punch_est = (((st.dam_goc as i64) * pct * 55) / 10_000).max(1);
            let (tx, ty) = mob_anchor(target);
            if (st.cx - tx).abs() <= prx
                && (st.cy - ty).abs() <= pry
                && (target.hp <= 1 || target.hp <= punch_est)
            {
                return (Some(p.clone()), Some(p));
            }
        }
    }

    if let Some((_, sk)) = best_ready {
        return (Some(sk.clone()), Some(sk));
    }
    if range_ref.is_none() {
        range_ref = learned.into_iter().find(|s| is_offensive_skill(s)).cloned();
    }
    (None, range_ref)
}

fn count_neighbors(center: &MobState, mobs: &[&MobState], rx: i16, ry: i16) -> i64 {
    let (cx, cy) = mob_anchor(center);
    mobs.iter()
        .filter(|o| {
            let (ox, oy) = mob_anchor(o);
            (ox - cx).abs() <= rx && (oy - cy).abs() <= ry
        })
        .count() as i64
}

/// Lock-Until-Dead + 2-phase cluster mob picker (never abandons a 1-HP locked mob!).
pub fn pick_best_mob<'a>(
    st: &SessionState,
    mobs: &[&'a MobState],
    locked_mob_id: Option<u8>,
    rx: i16,
    ry: i16,
    tdlt_instant_blink: bool,
) -> Option<&'a MobState> {
    if let Some(lock_id) = locked_mob_id {
        if let Some(&locked) = mobs.iter().find(|m| m.mob_id == lock_id) {
            return Some(locked);
        }
    }

    // Phase 1: in-range mobs (0 movement, cluster density + finish 1HP/injured mobs)
    let in_range = mobs
        .iter()
        .copied()
        .filter(|m| {
            let (mx, my) = mob_anchor(m);
            (st.cx - mx).abs() <= rx && (st.cy - my).abs() <= ry
        })
        .max_by_key(|m| {
            let (mx, my) = mob_anchor(m);
            let cluster = count_neighbors(m, mobs, rx, ry);
            let hp_bonus = if m.hp <= 1 {
                2000
            } else if m.max_hp > 0 && m.hp < m.max_hp {
                600
            } else {
                0
            };
            let dist = (st.cx - mx).abs() as i64 + (st.cy - my).abs() as i64;
            cluster * 500 + hp_bonus - dist
        });
    if in_range.is_some() {
        return in_range;
    }

    // Phase 2: Anti-KS v2.6.4 nearest live target (never skip a close live mob to chase a far cluster!)
    let has_rival = st.has_other_rival_unit();
    let has_close_alive = mobs.iter().any(|m| {
        let (mx, my) = mob_anchor(m);
        (st.cx - mx).abs() + (st.cy - my).abs() <= 220
    });
    let cluster_w: i64 = if !tdlt_instant_blink || has_rival {
        20
    } else if has_close_alive {
        60
    } else {
        140
    };
    mobs.iter().copied().max_by_key(|m| {
        let (mx, my) = mob_anchor(m);
        let dist = (st.cx - mx).abs() as i64 + (st.cy - my).abs() as i64;
        let cluster = count_neighbors(m, mobs, rx, ry);
        let hp_bonus = if m.hp <= 1 {
            1200
        } else if m.max_hp > 0 && m.hp < m.max_hp {
            350
        } else {
            0
        };
        cluster * cluster_w + hp_bonus - dist
    })
}

#[allow(clippy::too_many_arguments)]
pub fn fire_fast_attack(
    st: &mut SessionState,
    sk: Option<&SkillMeta>,
    primary: &MobState,
    valid_mobs: &[&MobState],
    tdlt_active: bool,
    tdlt_wide: bool,
    now_ms: i64,
    out_pkts: &mut Vec<Packet>,
) {
    st.cdir = if primary.x >= st.cx { 1 } else { -1 };
    if let Some(sk) = sk {
        let tpl = sk.template_id as i16;
        if st.selected_skill_tpl != tpl {
            st.selected_skill_tpl = tpl;
            out_pkts.push(tx::select_skill(tpl));
        }
        st.skill_last_use_ms.insert(tpl, now_ms);
        st.last_attack_sent_ms = now_ms;
        st.total_hits = st.total_hits.saturating_add(1);

        if sk.skill_type == 4 {
            st.last_attack_mob_ids.clear();
            out_pkts.push(tx::new_skill_not_focus(
                sk.template_id,
                st.cx,
                st.cy,
                st.cdir,
                primary.x,
                primary.y,
            ));
            return;
        }
        if sk.template_id == 10 || sk.template_id == 11 {
            st.last_attack_mob_ids.clear();
            out_pkts.push(tx::skill_not_focus(4));
            return;
        }

        // Luật 17: Không bật TĐLT chỉ gửi đúng 1 mục tiêu trong cmd 54 (chặn kick "Lỗi đa mục tiêu").
        let max_targets = if tdlt_active && sk.max_fight > 1 {
            sk.max_fight.clamp(1, 8) as usize
        } else {
            1
        };
        let (rx, ry) = effective_skill_range(Some(sk));
        let mut ids = Vec::with_capacity(max_targets);
        ids.push(primary.mob_id);
        if max_targets > 1 {
            for m in valid_mobs {
                if ids.len() >= max_targets {
                    break;
                }
                if m.mob_id == primary.mob_id {
                    continue;
                }
                let (mx, my) = mob_anchor(m);
                if !tdlt_wide && ((mx - st.cx).abs() > rx || (my - st.cy).abs() > ry) {
                    continue;
                }
                ids.push(m.mob_id);
            }
        }
        for &mid in &ids {
            st.recent_attacked_mobs.insert(mid, now_ms);
        }
        if st.recent_attacked_mobs.len() > 32 {
            st.recent_attacked_mobs.retain(|_, &mut t| now_ms - t <= 1_500);
        }
        st.last_attack_mob_ids = ids.clone();
        out_pkts.push(tx::attack_mobs(&ids, st.cdir));
        return;
    }

    st.last_attack_sent_ms = now_ms;
    st.recent_attacked_mobs.insert(primary.mob_id, now_ms);
    st.last_attack_mob_ids = vec![primary.mob_id];
    st.total_hits = st.total_hits.saturating_add(1);
    out_pkts.push(tx::attack_mob(primary.mob_id, st.cdir));
}
