//! Balanced AIMD Auto-Tuner nhịp đánh sát trần theo server ACK thật (-9 mob HP / -12 mob die / 45 miss / -3 AoE EXP).
//! Ported 1-to-1 from Up Vàng (`swarm-rs/src/bot/tuner.rs`).

use crate::state::MobState;

pub const INITIAL_EXTRA_MARGIN_MS: i64 = 28;
pub const MIN_EXTRA_MARGIN_MS: i64 = 6;
pub const MAX_EXTRA_MARGIN_MS: i64 = 140;
pub const HARD_MIN_AUTO_CD_MS: i64 = 304;
pub const SLOW_EXTRA_CD_IDS: &[i8] = &[7, 18, 20, 22, 23];
const MISS_WINDOW_MASK: u16 = 0x03FF; // 10-shot rolling window
const MISS_WINDOW_LEN: u8 = 10;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ShotOutcome {
    Confirmed,
    Corpse,
    Unack,
}

/// Returns `true` when every mob targeted by the previous attack packet is already dead (`is_die || hp <= 0 || status == 0`).
/// Separates corpse/overkill shots (where server sends no reply) from genuine cooldown-swallow misses.
pub fn are_all_targets_dead(mobs: &[MobState], last_attack_mob_ids: &[u8]) -> bool {
    !last_attack_mob_ids.is_empty()
        && last_attack_mob_ids.iter().all(|&mid| {
            mobs.iter()
                .find(|m| m.mob_id == mid)
                .map(|m| m.is_die || m.hp <= 0 || m.status == 0)
                .unwrap_or(true)
        })
}

#[derive(Clone, Debug)]
pub struct AutoPacer {
    pub extra_margin_ms: i64,
    pending_sent_ms: Option<i64>,
    pub confirmed_hits: u64,
    pub missed_hits: u64,
    pub corpse_shots: u64,
    clean_streak: u32,
    miss_streak: u32,
    recent_miss_mask: u16,
    recent_samples: u8,
    acc_ring: u64,
    acc_ring_len: u8,
    backoff_events: u32,
    pub last_effective_cd_ms: i64,
}

impl Default for AutoPacer {
    fn default() -> Self {
        Self {
            extra_margin_ms: INITIAL_EXTRA_MARGIN_MS,
            pending_sent_ms: None,
            confirmed_hits: 0,
            missed_hits: 0,
            corpse_shots: 0,
            clean_streak: 0,
            miss_streak: 0,
            recent_miss_mask: 0,
            recent_samples: 0,
            acc_ring: 0,
            acc_ring_len: 0,
            backoff_events: 0,
            last_effective_cd_ms: 0,
        }
    }
}

impl AutoPacer {
    pub fn reset_stats(&mut self) {
        self.pending_sent_ms = None;
        self.confirmed_hits = 0;
        self.missed_hits = 0;
        self.corpse_shots = 0;
        self.clean_streak = 0;
        self.miss_streak = 0;
        self.recent_miss_mask = 0;
        self.recent_samples = 0;
        self.acc_ring = 0;
        self.acc_ring_len = 0;
    }

    pub fn clear_pending_preserve_confirmed(&mut self, last_confirm_ms: i64) -> Option<ShotOutcome> {
        if let Some(prev_sent) = self.pending_sent_ms.take() {
            if last_confirm_ms >= prev_sent {
                self.confirmed_hits += 1;
                self.clean_streak += 1;
                self.miss_streak = 0;
                self.recent_miss_mask = (self.recent_miss_mask << 1) & MISS_WINDOW_MASK;
                self.recent_samples = self.recent_samples.saturating_add(1).min(MISS_WINDOW_LEN);
                self.acc_ring = (self.acc_ring << 1) | 1;
                self.acc_ring_len = self.acc_ring_len.saturating_add(1).min(64);
                return Some(ShotOutcome::Confirmed);
            }
        }
        None
    }

    pub fn reset_miss_streak(&mut self) {
        self.miss_streak = 0;
    }

    pub fn on_zone_change(&mut self) {
        self.pending_sent_ms = None;
        self.clean_streak = 0;
        self.miss_streak = 0;
        self.recent_miss_mask = 0;
        self.recent_samples = 0;
        self.backoff_events = 0;
        if self.extra_margin_ms > 72 {
            self.extra_margin_ms = 56;
        }
    }

    pub fn compute_cooldown_ms(&self, tpl_id: i8, base_cd_ms: i32, pace_mode: &str) -> i64 {
        let cd = base_cd_ms.max(0) as i64;
        if SLOW_EXTRA_CD_IDS.contains(&tpl_id) {
            return cd + 500;
        }
        if pace_mode.eq_ignore_ascii_case("turbo") {
            (cd * 11 / 10).max(390)
        } else if pace_mode.eq_ignore_ascii_case("safe_pc") {
            (cd * 6 / 5).max(415)
        } else {
            (cd + self.extra_margin_ms).max(HARD_MIN_AUTO_CD_MS)
        }
    }

    #[allow(clippy::too_many_arguments)]
    pub fn on_attack_sent(
        &mut self,
        now_ms: i64,
        last_confirm_ms: i64,
        effective_cd_ms: i64,
        auto_mode: bool,
        _solo_zone: bool,
        in_warmup: bool,
        prev_targets_dead: bool,
    ) -> Option<ShotOutcome> {
        self.last_effective_cd_ms = effective_cd_ms;
        let mut outcome = None;
        if let Some(prev_sent) = self.pending_sent_ms {
            if now_ms - prev_sent >= 180 {
                if last_confirm_ms >= prev_sent {
                    self.confirmed_hits += 1;
                    self.clean_streak += 1;
                    self.miss_streak = 0;
                    self.recent_miss_mask = (self.recent_miss_mask << 1) & MISS_WINDOW_MASK;
                    self.recent_samples = self.recent_samples.saturating_add(1).min(MISS_WINDOW_LEN);
                    self.acc_ring = (self.acc_ring << 1) | 1;
                    self.acc_ring_len = self.acc_ring_len.saturating_add(1).min(64);
                    outcome = Some(ShotOutcome::Confirmed);
                    if auto_mode {
                        let (needed, step) = if self.extra_margin_ms > 44 {
                            (10, 4)
                        } else if self.extra_margin_ms <= 18 {
                            (16, 2)
                        } else {
                            match self.backoff_events {
                                0 => (8, 4),
                                1 => (12, 3),
                                _ => (16, 2),
                            }
                        };
                        if self.clean_streak >= needed {
                            self.clean_streak = 0;
                            self.extra_margin_ms = (self.extra_margin_ms - step).max(MIN_EXTRA_MARGIN_MS);
                            if self.backoff_events > 0 {
                                self.backoff_events -= 1;
                            }
                        }
                    }
                } else if prev_targets_dead {
                    self.corpse_shots += 1;
                    self.miss_streak = 0;
                    outcome = Some(ShotOutcome::Corpse);
                } else {
                    self.missed_hits += 1;
                    self.clean_streak = 0;
                    self.miss_streak = self.miss_streak.saturating_add(1);
                    self.recent_miss_mask = ((self.recent_miss_mask << 1) | 1) & MISS_WINDOW_MASK;
                    self.recent_samples = self.recent_samples.saturating_add(1).min(MISS_WINDOW_LEN);
                    self.acc_ring <<= 1;
                    self.acc_ring_len = self.acc_ring_len.saturating_add(1).min(64);
                    outcome = Some(ShotOutcome::Unack);
                    let window_misses = (self.recent_miss_mask & MISS_WINDOW_MASK).count_ones();
                    let should_backoff = !in_warmup
                        && (self.miss_streak >= 2
                            || (self.recent_samples >= 5 && window_misses >= 3));
                    if auto_mode && should_backoff {
                        let step = if self.extra_margin_ms > 44 { 4 } else { 8 };
                        self.backoff_events = self.backoff_events.saturating_add(1).min(3);
                        self.extra_margin_ms = (self.extra_margin_ms + step).min(MAX_EXTRA_MARGIN_MS);
                    }
                }
            }
        }
        self.pending_sent_ms = Some(now_ms);
        outcome
    }

    pub fn accuracy_pct(&self) -> f64 {
        if self.acc_ring_len == 0 {
            100.0
        } else {
            let mask = if self.acc_ring_len >= 64 {
                u64::MAX
            } else {
                (1u64 << self.acc_ring_len) - 1
            };
            let ok = (self.acc_ring & mask).count_ones() as f64;
            ((ok * 100.0 / self.acc_ring_len as f64) * 10.0).round() / 10.0
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn auto_pacer_converges_and_ignores_corpse_shots() {
        let mut p = AutoPacer::default();
        let mut now = 5_000i64;
        for i in 1..=120u32 {
            let eff = p.compute_cooldown_ms(0, 600, "auto");
            let is_corpse = i % 14 == 0;
            let is_blip = !is_corpse && i % 35 == 0;
            let confirm = if is_corpse || is_blip { 0 } else { now - 15 };
            p.on_attack_sent(now, confirm, eff, true, true, false, is_corpse);
            now += eff;
        }
        assert!(p.extra_margin_ms <= 16, "got {}ms", p.extra_margin_ms);
        assert!(p.accuracy_pct() >= 95.0);
    }

    #[test]
    fn auto_pacer_backs_off_on_consecutive_swallows() {
        let mut p = AutoPacer::default();
        let start = p.extra_margin_ms;
        p.on_attack_sent(1_000, 0, 350, true, true, false, false);
        p.on_attack_sent(1_360, 0, 350, true, true, false, false);
        assert_eq!(p.extra_margin_ms, start);
        p.on_attack_sent(1_720, 0, 350, true, true, false, false);
        assert_eq!(p.extra_margin_ms, start + 8);
    }
}
