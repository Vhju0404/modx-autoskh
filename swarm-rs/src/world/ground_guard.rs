//! Anti-underground floor physics & recovery guard (ported 1-to-1 from Auto Up Zin).
//! Prevents clipping under `T_TOP` floor crusts on sloped/cliff/station maps and climbs cleanly back up.

use crate::proto::codec::Packet;
use crate::proto::tx;
use crate::state::SessionState;
use crate::world::pathfind::{T_BOTTOM, T_DIE, T_SOLIDGROUND};
use crate::world::shared::{is_air_map, MapGrid, TILE_SIZE, T_TOP};

const BURIED_SOLID_MASK: i32 = T_SOLIDGROUND | T_BOTTOM | T_DIE;
const RECOVER_CLIMB_STEP_PX: i16 = 48;

fn tile_at_grid(grid: &MapGrid, types: &[i32], gx: i32, gy: i32) -> i32 {
    if gx < 0 || gy < 0 || gx >= grid.tmw as i32 || gy >= grid.tmh as i32 {
        return 0;
    }
    types.get((gy as usize) * (grid.tmw as usize) + (gx as usize)).copied().unwrap_or(0)
}

fn is_walkable_top_cell(grid: &MapGrid, types: &[i32], gx: i32, gy: i32) -> bool {
    // Exclude bottom rim (`gy >= tmh - 1`) because TeaMobi cliff maps (M19/M20) carry underground
    // T_TOP bit on bottom border cells (`0x200e`/`0xe`).
    if gy <= 0 || gy >= grid.tmh as i32 - 1 {
        return false;
    }
    let here = tile_at_grid(grid, types, gx, gy);
    if (here & T_TOP) == 0 {
        return false;
    }
    let above = tile_at_grid(grid, types, gx, gy - 1);
    (above & BURIED_SOLID_MASK) == 0
}

pub fn highest_surface_y(grid: &MapGrid, types: &[i32], x: i16) -> Option<i16> {
    if grid.tmw == 0 || grid.tmh < 2 || types.len() < (grid.tmw as usize) * (grid.tmh as usize) {
        return None;
    }
    let gx = ((x as i32) / (TILE_SIZE as i32)).clamp(0, grid.tmw as i32 - 1);
    for gy in 1..(grid.tmh as i32) {
        if is_walkable_top_cell(grid, types, gx, gy) {
            return Some((gy as i16) * TILE_SIZE);
        }
    }
    None
}

pub fn lowest_walkable_floor_y(grid: &MapGrid, types: &[i32], x: i16) -> Option<i16> {
    if grid.tmw == 0 || grid.tmh < 2 || types.len() < (grid.tmw as usize) * (grid.tmh as usize) {
        return None;
    }
    let gx = ((x as i32) / (TILE_SIZE as i32)).clamp(0, grid.tmw as i32 - 1);
    for gy in (1..(grid.tmh as i32)).rev() {
        if is_walkable_top_cell(grid, types, gx, gy) {
            return Some((gy as i16) * TILE_SIZE);
        }
    }
    None
}

pub fn find_walkable_floor_y(grid: &MapGrid, types: &[i32], x: i16, ref_y: i16) -> Option<i16> {
    if grid.tmw == 0 || grid.tmh < 2 || types.len() < (grid.tmw as usize) * (grid.tmh as usize) {
        return None;
    }
    let gx = ((x as i32) / (TILE_SIZE as i32)).clamp(0, grid.tmw as i32 - 1);
    let mut best_below: Option<i16> = None;
    let mut best_above: Option<i16> = None;
    for gy in 1..(grid.tmh as i32) {
        if !is_walkable_top_cell(grid, types, gx, gy) {
            continue;
        }
        let fy = (gy as i16) * TILE_SIZE;
        if fy >= ref_y - 4 {
            if best_below.is_none() {
                best_below = Some(fy);
            }
        } else {
            best_above = Some(fy);
        }
    }
    best_below.or(best_above)
}

pub fn find_nearest_safe_surface(grid: &MapGrid, types: &[i32], x: i16, ref_y: i16) -> Option<(i16, i16)> {
    let max_w = (grid.pxw() - TILE_SIZE).max(TILE_SIZE);
    let cx = x.clamp(TILE_SIZE, max_w);
    if let Some(fy) = find_walkable_floor_y(grid, types, cx, ref_y) {
        return Some((cx, fy));
    }
    let gx = ((cx as i32) / (TILE_SIZE as i32)).clamp(0, (grid.tmw as i32 - 1).max(0));
    for dx in 1i32..=8 {
        for nx_g in [gx - dx, gx + dx] {
            if nx_g < 0 || nx_g >= grid.tmw as i32 {
                continue;
            }
            let nx = ((nx_g as i16) * TILE_SIZE + 12).clamp(TILE_SIZE, max_w);
            if let Some(fy) = find_walkable_floor_y(grid, types, nx, ref_y) {
                return Some((nx, fy));
            }
        }
    }
    None
}

pub fn is_buried_underground(grid: &MapGrid, types: &[i32], map_id: u16, x: i16, y: i16) -> bool {
    if is_air_map(map_id) || grid.tmw == 0 || grid.tmh < 2 {
        return false;
    }
    if types.len() < (grid.tmw as usize) * (grid.tmh as usize) {
        return false;
    }
    let pxh = grid.pxh();
    if y >= pxh - 8 {
        return true;
    }
    let gx = ((x as i32) / (TILE_SIZE as i32)).clamp(0, grid.tmw as i32 - 1);
    let gy_body = (((y as i32) - 1).max(0) / (TILE_SIZE as i32)).clamp(0, grid.tmh as i32 - 1);
    if (tile_at_grid(grid, types, gx, gy_body) & BURIED_SOLID_MASK) != 0 {
        return true;
    }
    if let Some(lowest_floor) = lowest_walkable_floor_y(grid, types, x) {
        if y > lowest_floor + 18 {
            return true;
        }
    }
    false
}

pub fn clamp_safe_move_y(
    grid: &MapGrid,
    types: &[i32],
    map_id: u16,
    cur_x: i16,
    cur_y: i16,
    next_x: i16,
    raw_y: i16,
) -> i16 {
    let max_h = (grid.pxh() - 2).max(TILE_SIZE);
    let mut y = raw_y.clamp(2, max_h);
    if is_air_map(map_id) || grid.tmw == 0 || grid.tmh < 2 {
        return y;
    }
    if types.len() < (grid.tmw as usize) * (grid.tmh as usize) {
        return y;
    }
    if is_buried_underground(grid, types, map_id, next_x, y) {
        if let Some(fy) = find_walkable_floor_y(grid, types, next_x, cur_y.min(y))
            .or_else(|| highest_surface_y(grid, types, next_x))
        {
            y = fy.clamp(2, max_h);
        }
    }
    if (next_x - cur_x).abs() >= 16 {
        let mid_x = ((cur_x as i32 + next_x as i32) / 2) as i16;
        if is_buried_underground(grid, types, map_id, mid_x, y) {
            if let Some(mid_fy) = highest_surface_y(grid, types, mid_x) {
                if mid_fy < y {
                    y = mid_fy.clamp(2, max_h);
                }
            }
        }
    }
    y
}

pub fn try_recover_underground(
    st: &mut SessionState,
    now_ms: i64,
    last_recover_ms: &mut i64,
    out: &mut Vec<Packet>,
) -> Option<String> {
    if st.is_loading_map || st.hp <= 0 || is_air_map(st.map_id) {
        return None;
    }
    let grid = st.map_grid.as_ref()?;
    if !is_buried_underground(grid, &st.tile_types, st.map_id, st.cx, st.cy) {
        return None;
    }
    if st.last_reset_point_ms > 0 && now_ms - st.last_reset_point_ms < 2_500 {
        return None;
    }
    if now_ms - *last_recover_ms < 200 {
        return Some("Đang kéo nhân vật lên mặt đất...".into());
    }
    *last_recover_ms = now_ms;

    let max_w = (grid.pxw() - 2).max(TILE_SIZE);
    let max_h = (grid.pxh() - 2).max(TILE_SIZE);
    let (target_x, target_y) = find_nearest_safe_surface(grid, &st.tile_types, st.cx, st.cy)
        .unwrap_or((st.cx.clamp(2, max_w), (st.cy - RECOVER_CLIMB_STEP_PX).max(TILE_SIZE)));

    let (nx, ny) = if st.cy > target_y {
        let step_y = (st.cy - RECOVER_CLIMB_STEP_PX).max(target_y).clamp(2, max_h);
        (st.cx.clamp(2, max_w), step_y)
    } else {
        let step_x = target_x.clamp(st.cx.saturating_sub(48), st.cx.saturating_add(48)).clamp(2, max_w);
        (step_x, target_y.clamp(2, max_h))
    };

    st.cdir = if nx >= st.cx { 1 } else { -1 };
    st.cx = nx;
    st.cy = ny;
    st.cx_send = nx;
    st.cy_send = ny;
    out.push(tx::char_move(true, nx, Some(ny)));
    Some(format!("Thoát kẹt lòng đất -> ({},{})", nx, ny))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn make_cliff_map() -> (MapGrid, Vec<i32>) {
        let (tmw, tmh) = (20u16, 16u16);
        let mut types = vec![0i32; (tmw as usize) * (tmh as usize)];
        for gx in 0..tmw as usize {
            let floor_gy = if gx < 10 { 12 } else { 9 };
            types[floor_gy * (tmw as usize) + gx] = T_TOP;
            for gy in (floor_gy + 1)..(tmh as usize) {
                types[gy * (tmw as usize) + gx] = T_SOLIDGROUND;
            }
        }
        (MapGrid { tmw, tmh, maps: vec![0; (tmw as usize) * (tmh as usize)] }, types)
    }

    #[test]
    fn valley_to_cliff_and_underground_recovery_work_cleanly() {
        let (grid, types) = make_cliff_map();
        assert_eq!(clamp_safe_move_y(&grid, &types, 19, 220, 288, 260, 288), 216);

        let mut st = SessionState::default();
        st.map_id = 19;
        st.hp = 1000;
        st.cx = 260;
        st.cy = 360;
        st.map_grid = Some(std::sync::Arc::new(grid.clone()));
        st.tile_types = types.clone();
        assert!(is_buried_underground(&grid, &types, 19, st.cx, st.cy));

        let mut out = Vec::new();
        let mut last_ms = 0i64;
        for step in 0..3 {
            assert!(try_recover_underground(&mut st, 1000 + step * 250, &mut last_ms, &mut out).is_some());
        }
        assert_eq!(st.cy, 216);
        assert!(!is_buried_underground(&grid, &types, 19, st.cx, st.cy));
    }
}
