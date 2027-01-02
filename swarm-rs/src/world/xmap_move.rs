//! Bounded BFS movement helpers and 4-mode portal target computation shared by Xmap & combat.

use crate::proto::codec::Packet;
use crate::proto::tx;
use crate::state::SessionState;
use crate::world::pathfind;
use crate::world::shared::{compute_bounded_step_y, is_air_map, is_offline_map};

pub const AIR_GLIDE_GAP_MS: i64 = 165;

/// Anti-RESET_POINT bounded movement: tile-grid BFS + bounded hop (<= 96px, <= 48px after RESET_POINT).
pub fn teleport_to(
    st: &mut SessionState,
    dst_x: i16,
    dst_y: i16,
    snap_floor: bool,
    out: &mut Vec<Packet>,
) -> bool {
    let cap = if st.reset_point_count >= 2 { 48 } else { 96 };
    teleport_to_capped(st, dst_x, dst_y, snap_floor, cap, out)
}

pub fn teleport_to_capped(
    st: &mut SessionState,
    dst_x: i16,
    dst_y: i16,
    snap_floor: bool,
    max_hop_px: i16,
    out: &mut Vec<Packet>,
) -> bool {
    let upper = if is_offline_map(st.map_id) { 240 } else { 120 };
    let max_safe_hop: i16 = max_hop_px.clamp(24, upper);
    let max_w = st.map_grid.as_ref().map(|g| (g.pxw() - 2).max(20)).unwrap_or(2000);
    let max_h = st.map_grid.as_ref().map(|g| (g.pxh() - 2).max(20)).unwrap_or(1000);
    let tx = dst_x.clamp(2, max_w);
    let air = is_air_map(st.map_id);
    let ty = if snap_floor && !air {
        st.map_grid
            .as_ref()
            .map(|g| g.find_floor_y(&st.tile_types, tx, dst_y))
            .unwrap_or(dst_y)
            .clamp(2, max_h)
    } else {
        dst_y.clamp(2, max_h)
    };

    let dx = tx - st.cx;
    let dy = ty - st.cy;
    let adx = dx.abs();
    let ady = dy.abs();

    if st.cy > max_h || st.cx > max_w {
        let nx = if st.cx > max_w { (st.cx - max_safe_hop).max(2) } else { st.cx };
        let ny = if st.cy > max_h { (st.cy - max_safe_hop).max(2) } else { st.cy };
        st.cdir = if nx >= st.cx { 1 } else { -1 };
        let y_changed = ny != st.cy;
        st.cx = nx;
        st.cy = ny;
        st.cx_send = nx;
        st.cy_send = ny;
        out.push(tx::char_move(true, nx, if y_changed { Some(ny) } else { None }));
        return false;
    }

    if !air {
        if let Some(grid) = st.map_grid.as_ref() {
            if let Some((bfs_x, bfs_y, bfs_reached)) =
                pathfind::find_next_hop(grid, &st.tile_types, st.cx, st.cy, tx, ty, max_safe_hop)
            {
                if !bfs_reached {
                    let nx = bfs_x
                        .clamp(st.cx.saturating_sub(max_safe_hop), st.cx.saturating_add(max_safe_hop))
                        .clamp(2, max_w);
                    let ny = bfs_y
                        .clamp(st.cy.saturating_sub(max_safe_hop), st.cy.saturating_add(max_safe_hop))
                        .clamp(2, max_h);
                    if (nx - st.cx).abs() > 2 || (ny - st.cy).abs() > 2 {
                        st.cdir = if nx >= st.cx { 1 } else { -1 };
                        let y_changed = ny != st.cy;
                        st.cx = nx;
                        st.cy = ny;
                        st.cx_send = nx;
                        st.cy_send = ny;
                        let on_air = grid.tile_type_at_pixel(&st.tile_types, nx, ny) == 0;
                        out.push(tx::char_move(on_air, nx, if y_changed { Some(ny) } else { None }));
                        return false;
                    }
                }
            } else if adx > max_safe_hop || ady > max_safe_hop {
                let cur_surface_y = grid.find_floor_y(&st.tile_types, st.cx, 24);
                if cur_surface_y > 0 && st.cy > cur_surface_y {
                    let ny = (st.cy - max_safe_hop).max(cur_surface_y).clamp(2, max_h);
                    let y_changed = ny != st.cy;
                    st.cy = ny;
                    st.cx_send = st.cx;
                    st.cy_send = ny;
                    out.push(tx::char_move(true, st.cx, if y_changed { Some(ny) } else { None }));
                    return false;
                }
                let nx = (st.cx + dx.clamp(-max_safe_hop, max_safe_hop)).clamp(2, max_w);
                let raw_ny = (st.cy + dy.clamp(-max_safe_hop, max_safe_hop)).clamp(2, max_h);
                let mid_x = (st.cx + nx) / 2;
                let surface_y = grid
                    .find_floor_y(&st.tile_types, nx, 24)
                    .min(grid.find_floor_y(&st.tile_types, mid_x, 24));
                let ny = compute_bounded_step_y(st.cy, raw_ny, surface_y, max_safe_hop, false, air).clamp(2, max_h);
                st.cdir = if nx >= st.cx { 1 } else { -1 };
                let y_changed = ny != st.cy;
                st.cx = nx;
                st.cy = ny;
                st.cx_send = nx;
                st.cy_send = ny;
                let on_air = grid.tile_type_at_pixel(&st.tile_types, nx, ny) == 0;
                out.push(tx::char_move(on_air, nx, if y_changed { Some(ny) } else { None }));
                return false;
            }
        } else if adx > max_safe_hop || ady > max_safe_hop {
            let nx = (st.cx + dx.clamp(-max_safe_hop, max_safe_hop)).clamp(2, max_w);
            let ny = (st.cy + dy.clamp(-max_safe_hop, max_safe_hop)).clamp(2, max_h);
            st.cdir = if nx >= st.cx { 1 } else { -1 };
            let y_changed = ny != st.cy;
            st.cx = nx;
            st.cy = ny;
            st.cx_send = nx;
            st.cy_send = ny;
            out.push(tx::char_move(false, nx, if y_changed { Some(ny) } else { None }));
            return false;
        }
    } else if adx > max_safe_hop || ady > max_safe_hop {
        let nx = (st.cx + dx.clamp(-max_safe_hop, max_safe_hop)).clamp(2, max_w);
        let ny = (st.cy + dy.clamp(-max_safe_hop, max_safe_hop)).clamp(2, max_h);
        st.cdir = if nx >= st.cx { 1 } else { -1 };
        let y_changed = ny != st.cy;
        st.cx = nx;
        st.cy = ny;
        st.cx_send = nx;
        st.cy_send = ny;
        out.push(tx::char_move(true, nx, if y_changed { Some(ny) } else { None }));
        return false;
    }

    let nx = tx.clamp(st.cx.saturating_sub(max_safe_hop), st.cx.saturating_add(max_safe_hop)).clamp(2, max_w);
    let raw_ny = ty.clamp(st.cy.saturating_sub(max_safe_hop), st.cy.saturating_add(max_safe_hop)).clamp(2, max_h);
    let ny = if !air {
        st.map_grid
            .as_ref()
            .map(|g| crate::world::ground_guard::clamp_safe_move_y(g, &st.tile_types, st.map_id, st.cx, st.cy, nx, raw_ny))
            .unwrap_or(raw_ny)
            .clamp(2, max_h)
    } else {
        raw_ny
    };
    let arrived = nx == tx && (ny == ty || (ny - ty).abs() <= 24);
    st.cdir = if nx >= st.cx { 1 } else { -1 };
    st.cx = nx;
    st.cy = ny;
    st.cx_send = nx;
    st.cy_send = ny;

    let on_air = air
        || st
            .map_grid
            .as_ref()
            .map(|g| g.tile_type_at_pixel(&st.tile_types, nx, ny) == 0)
            .unwrap_or(false);
    out.push(tx::char_move(on_air, nx, Some(ny)));
    arrived
}

pub fn is_reset_point_settling(last_reset_point_ms: i64, now_ms: i64) -> bool {
    last_reset_point_ms > 0 && now_ms - last_reset_point_ms < 350
}

pub fn is_tdlt_blink_paused(st: &SessionState, now_ms: i64) -> bool {
    if st.last_reset_point_ms <= 0 || st.recent_reset_point_count < 2 {
        return false;
    }
    let window_ms = if st.recent_reset_point_count >= 6 { 45_000 } else { 8_000 };
    now_ms - st.last_reset_point_ms < window_ms
}

/// Direct 1-packet TĐLT blink with underground clamp; falls back to bounded hops if RESET_POINT burst happened.
pub fn instant_blink_to(
    st: &mut SessionState,
    dst_x: i16,
    dst_y: i16,
    snap_floor: bool,
    now_ms: i64,
    out: &mut Vec<Packet>,
) -> bool {
    if is_reset_point_settling(st.last_reset_point_ms, now_ms) {
        return false;
    }
    if is_tdlt_blink_paused(st, now_ms) {
        let cap = if snap_floor { 96 } else { 30 };
        return teleport_to_capped(st, dst_x, dst_y, snap_floor, cap, out);
    }
    let max_w = st.map_grid.as_ref().map(|g| (g.pxw() - 2).max(20)).unwrap_or(2000);
    let max_h = st.map_grid.as_ref().map(|g| (g.pxh() - 2).max(20)).unwrap_or(1000);
    let tx = dst_x.clamp(2, max_w);
    let air = is_air_map(st.map_id);
    let ty = if snap_floor && !air {
        st.map_grid
            .as_ref()
            .map(|g| g.find_floor_y(&st.tile_types, tx, dst_y))
            .unwrap_or(dst_y)
            .clamp(2, max_h)
    } else if !air {
        st.map_grid
            .as_ref()
            .map(|g| crate::world::ground_guard::clamp_safe_move_y(g, &st.tile_types, st.map_id, st.cx, st.cy, tx, dst_y))
            .unwrap_or(dst_y)
            .clamp(2, max_h)
    } else {
        dst_y.clamp(2, max_h)
    };
    if st.cx == tx && st.cy == ty && st.cx_send == tx && st.cy_send == ty {
        return true;
    }
    st.cdir = if tx >= st.cx { 1 } else { -1 };
    st.cx = tx;
    st.cy = ty;
    st.cx_send = tx;
    st.cy_send = ty;
    let on_air = air
        || (!snap_floor
            && st
                .map_grid
                .as_ref()
                .map(|g| g.tile_type_at_pixel(&st.tile_types, tx, ty) == 0)
                .unwrap_or(false));
    out.push(tx::char_move(on_air, tx, Some(ty)));
    true
}

pub fn step_tdlt_blink(
    st: &mut SessionState,
    last_move_ms: &mut i64,
    dst_x: i16,
    dst_y: i16,
    snap_floor: bool,
    now_ms: i64,
    out: &mut Vec<Packet>,
) -> bool {
    if is_reset_point_settling(st.last_reset_point_ms, now_ms) {
        return false;
    }
    if is_tdlt_blink_paused(st, now_ms) {
        return move_toward(st, dst_x, dst_y, if snap_floor { 96 } else { 30 }, true, now_ms, last_move_ms, out);
    }
    if *last_move_ms > 0 && now_ms - *last_move_ms < 90 {
        return false;
    }
    *last_move_ms = now_ms;
    instant_blink_to(st, dst_x, dst_y, snap_floor, now_ms, out)
}

/// Compatibility wrapper for combat/shop/store callers: enforces bounded safe hops + BFS + RESET_POINT settle.
pub fn move_toward(
    st: &mut SessionState,
    dst_x: i16,
    dst_y: i16,
    max_step: i16,
    exact: bool,
    now_ms: i64,
    last_move_ms: &mut i64,
    out: &mut Vec<Packet>,
) -> bool {
    move_toward_ex(st, dst_x, dst_y, max_step, 140, exact, now_ms, last_move_ms, out)
}

#[allow(clippy::too_many_arguments)]
pub fn move_toward_ex(
    st: &mut SessionState,
    dst_x: i16,
    dst_y: i16,
    max_step: i16,
    min_gap_base_ms: i64,
    exact: bool,
    now_ms: i64,
    last_move_ms: &mut i64,
    out: &mut Vec<Packet>,
) -> bool {
    let dist = (dst_x - st.cx).abs() + (dst_y - st.cy).abs();
    if dist <= if exact { 4 } else { 36 } {
        return true;
    }
    if st.last_reset_point_ms > 0 && now_ms - st.last_reset_point_ms < 350 {
        return false;
    }
    let air = is_air_map(st.map_id);
    let cur_on_air = !air
        && st
            .map_grid
            .as_ref()
            .map(|g| g.tile_type_at_pixel(&st.tile_types, st.cx, st.cy) == 0)
            .unwrap_or(false);
    let dst_floor_y = st
        .map_grid
        .as_ref()
        .map(|g| g.find_floor_y(&st.tile_types, dst_x, dst_y))
        .unwrap_or(dst_y);
    let climbing_air = !air && ((cur_on_air && dst_y <= st.cy) || (dst_y < st.cy - 18 && dst_y < dst_floor_y - 18));
    let min_gap = if climbing_air {
        AIR_GLIDE_GAP_MS.max(min_gap_base_ms)
    } else if st.reset_point_count >= 2 {
        210.max(min_gap_base_ms)
    } else {
        min_gap_base_ms.max(90)
    };
    if *last_move_ms > 0 && now_ms - *last_move_ms < min_gap {
        return false;
    }
    *last_move_ms = now_ms;
    let upper = if is_offline_map(st.map_id) { 240 } else { 96 };
    let base_cap = max_step.clamp(24, upper);
    let cap = if climbing_air {
        base_cap.min(30)
    } else if st.reset_point_count >= 2 {
        base_cap.min(48)
    } else {
        base_cap
    };
    let arrived = teleport_to_capped(st, dst_x, dst_y, false, cap, out);
    arrived || (!exact && (dst_x - st.cx).abs() + (dst_y - st.cy).abs() <= 36)
}

pub fn compute_portal_target(
    min_x: i16,
    min_y: i16,
    max_x: i16,
    max_y: i16,
    is_enter: bool,
    is_offline: bool,
    map_w: i16,
    floor_y: i16,
    probe_mode: u8,
) -> (i16, i16) {
    let mut safe_lo_x = if max_x >= 10 { min_x.max(10) } else { min_x };
    let mut safe_hi_x = if map_w > 20 && min_x <= map_w - 10 {
        max_x.min(map_w - 10)
    } else {
        max_x
    };
    if safe_lo_x > safe_hi_x {
        safe_lo_x = min_x;
        safe_hi_x = max_x;
    }

    let is_left_edge = !is_enter && max_x <= 60;
    let is_right_edge = !is_enter && map_w > 120 && min_x >= map_w - 60;
    let tx = if is_left_edge {
        match probe_mode {
            1 => max_x.clamp(safe_lo_x, safe_hi_x),
            2 => ((min_x + max_x) / 2).clamp(safe_lo_x, safe_hi_x),
            _ => (max_x - 4).clamp(safe_lo_x, safe_hi_x),
        }
    } else if is_right_edge {
        match probe_mode {
            1 => min_x.clamp(safe_lo_x, safe_hi_x),
            2 => ((min_x + max_x) / 2).clamp(safe_lo_x, safe_hi_x),
            3 => (max_x - 4).clamp(safe_lo_x, safe_hi_x),
            _ => (min_x + 4).clamp(safe_lo_x, safe_hi_x),
        }
    } else {
        ((min_x + max_x) / 2).clamp(safe_lo_x, safe_hi_x)
    };

    let floor_inside = !is_enter && floor_y >= min_y && floor_y <= max_y;
    let eff_max_y = if floor_inside { floor_y } else { max_y };
    let mid_y = (min_y + eff_max_y) / 2;
    let ty = match probe_mode {
        0 => {
            if is_enter || is_offline {
                if (floor_y - max_y).abs() <= 36 {
                    floor_y.clamp(min_y, max_y)
                } else {
                    max_y
                }
            } else if floor_inside {
                floor_y
            } else {
                mid_y
            }
        }
        1 => {
            if is_enter || is_offline || floor_inside {
                mid_y
            } else if eff_max_y > min_y + 24 {
                (eff_max_y - 12).clamp(min_y, eff_max_y)
            } else {
                (eff_max_y - 2).clamp(min_y, eff_max_y)
            }
        }
        2 => {
            if eff_max_y > min_y + 4 {
                (min_y + 2).clamp(min_y, eff_max_y)
            } else {
                max_y
            }
        }
        _ => if floor_inside { floor_y } else { max_y },
    };
    (tx, ty)
}

pub fn is_at_drop_threshold(cx: i16, cy: i16, tx: i16, ty: i16, map_h: i16, is_air: bool) -> bool {
    (is_air && map_h > 48 && cy >= map_h - 48 && (cx - tx).abs() <= 96) || (cx == tx && cy == ty)
}

pub fn is_inside_wp(cx: i16, cy: i16, wp: &crate::state::Waypoint, map_id: u16) -> bool {
    if (map_id == 47 || is_air_map(map_id)) && cy <= wp.min_y + wp.max_y && cx > wp.min_x && cx < wp.max_x {
        return true;
    }
    cx >= wp.min_x && cx <= wp.max_x && cy >= wp.min_y && cy <= wp.max_y
}
