//! In-world MOD X Auto Up SKH HUD overlay painter, EcoRender visual sync, and safe popup helpers.

use std::cell::RefCell;

use cs_rt::{CsArr, CsObj, CsRef, CsStr, FromCsObj};
use nro_game::gen::{
    mResources, Char, ChatPopup, GameCanvas, GameScr, LoginScr, Menu, Mob, MsgDlg, Panel,
    ServerListScreen, Skill,
};
use nro_game::platform::{
    mFont, mGraphics, set_eco_mode, set_grid_map, GameConfig, GameViewport, SettingsStore,
};
use nro_swarm::bot::filter::{item_skh_set_name, item_stars, ICON_TDLT};
use nro_swarm::bot::fsm::BotFsm;
use nro_swarm::bot::profile::FarmProfile;
use nro_swarm::bot::shop::tdlt_minutes_in_bag;
use nro_swarm::proto::codec::Reader;
use nro_swarm::state::SessionState;

#[derive(Default, Clone)]
pub struct HudOverlayState {
    pub show: bool,
    pub line1: String,
    pub line2: String,
    pub line3: String,
    pub line4: String,
}

thread_local! {
    static HUD_OVERLAY: RefCell<HudOverlayState> = const { RefCell::new(HudOverlayState {
        show: true,
        line1: String::new(),
        line2: String::new(),
        line3: String::new(),
        line4: String::new(),
    }) };
}

pub fn reset_hud_overlay() {
    HUD_OVERLAY.with(|h| {
        let mut b = h.borrow_mut();
        b.show = true;
        b.line1.clear();
        b.line2.clear();
        b.line3.clear();
        b.line4.clear();
    });
}

pub fn set_hud_overlay(show: bool, line1: String, line2: String, line3: String, line4: String) {
    HUD_OVERLAY.with(|h| {
        let mut b = h.borrow_mut();
        b.show = show;
        if show {
            b.line1 = line1;
            b.line2 = line2;
            b.line3 = line3;
            b.line4 = line4;
        }
    });
}

pub fn format_short(n: i64) -> String {
    let abs = n.abs() as f64;
    let sign = if n < 0 { "-" } else { "" };
    if abs >= 1_000_000_000.0 {
        format!("{}{:.2}B", sign, abs / 1_000_000_000.0)
    } else if abs >= 1_000_000.0 {
        format!("{}{:.2}M", sign, abs / 1_000_000.0)
    } else if abs >= 1_000.0 {
        format!("{}{:.1}K", sign, abs / 1_000.0)
    } else {
        n.to_string()
    }
}

pub fn paint_skh_hud_overlay(g: CsRef<mGraphics>) {
    let p = GameCanvas::get_panel();
    if !p.is_null() && p.r().isShow.get() {
        return;
    }
    let p2 = GameCanvas::get_panel2();
    if !p2.is_null() && p2.r().isShow.get() {
        return;
    }
    HUD_OVERLAY.with(|h| {
        let b = h.borrow();
        if !b.show || b.line1.is_empty() {
            return;
        }
        if GameCanvas::get_open3Hour() {
            GameCanvas::set_open3Hour(false);
        }
        let lw = GameViewport::get_LogicalWidth();
        let right_margin = if lw >= 360 { 40i32 } else { 6i32 };
        let left_margin = if lw >= 420 { 164i32 } else if lw >= 360 { 154i32 } else { 4i32 };
        let avail_w = (lw - left_margin - right_margin).max(130);
        let box_w = avail_w.min(264);
        let box_x = (lw - right_margin - box_w).max(left_margin);
        let box_y = 2i32;
        let box_h = if b.line4.is_empty() { 38i32 } else { 49i32 };

        mGraphics::reset(&g);
        mGraphics::setColor(&g, 0x0B1120);
        mGraphics::fillRect(&g, box_x, box_y, box_w, box_h);
        mGraphics::setColor(&g, 0xF59E0B);
        mGraphics::drawRect(&g, box_x, box_y, box_w, box_h);

        mGraphics::setClip(&g, box_x + 3, box_y + 1, box_w - 6, box_h - 2);
        let f_yel = mFont::get_tahoma_7b_yellowSmall();
        let f_cyn = mFont::get_tahoma_7_blue1Small();
        let f_wht = mFont::get_tahoma_7_whiteSmall();
        let f_sub = mFont::get_tahoma_7_yellow();
        if !f_yel.is_null() {
            mFont::drawString(&f_yel, g.clone(), CsStr::from(b.line1.as_str()), box_x + 4, box_y + 3, 0);
        }
        if !f_cyn.is_null() && !b.line2.is_empty() {
            mFont::drawString(&f_cyn, g.clone(), CsStr::from(b.line2.as_str()), box_x + 4, box_y + 14, 0);
        }
        if !f_wht.is_null() && !b.line3.is_empty() {
            mFont::drawString(&f_wht, g.clone(), CsStr::from(b.line3.as_str()), box_x + 4, box_y + 25, 0);
        }
        if !f_sub.is_null() && !b.line4.is_empty() {
            mFont::drawString(&f_sub, g.clone(), CsStr::from(b.line4.as_str()), box_x + 4, box_y + 36, 0);
        }
        mGraphics::reset(&g);
    });
}

pub fn hide_zone_panel_now() {
    let p = GameCanvas::get_panel();
    if !p.is_null() && p.r().isShow.get() && p.r().r#type.get() == 3 {
        p.r().timeShow.set(0);
        Panel::hideNow(&p);
    }
}

pub fn dismiss_obstructing_popups(
    in_shop_or_nav: bool,
    fsm_state: &str,
    silent_zone_scan: bool,
    keep_zone_panel: bool,
) {
    let cur = GameCanvas::get_currentScreen();
    if cur.is_null() || !GameScr::is_instance(&cur) {
        return;
    }
    let srv_pop = ChatPopup::get_serverChatPopUp();
    if !srv_pop.is_null() {
        ChatPopup::perform(&srv_pop, 1001, CsObj::Null);
    }
    let ch_pop = Char::get_chatPopup();
    if !ch_pop.is_null() {
        ChatPopup::perform(&ch_pop, 1001, CsObj::Null);
    }
    let curr_pop = ChatPopup::get_currChatPopup();
    if !curr_pop.is_null() {
        ChatPopup::set_performDelay(0);
        ChatPopup::perform(&curr_pop, 8000, CsObj::Null);
    }
    let dlg = GameCanvas::get_currentDialog();
    if !dlg.is_null() && MsgDlg::is_instance(&dlg) && !MsgDlg::f(&dlg).isWait.get() {
        GameCanvas::endDlg();
    }
    if silent_zone_scan && !keep_zone_panel {
        hide_zone_panel_now();
    }
    // Chi dong panel bot mo (shop=1, khu=3, GD=13, capsule=14); cam dong hanh trang(0)/ruong(2) nguoi choi mo tay!
    if !in_shop_or_nav && matches!(fsm_state, "FARM" | "TRAVEL" | "ZONE") {
        let p = GameCanvas::get_panel();
        if !p.is_null() && p.r().isShow.get() {
            let ptype = p.r().r#type.get();
            if (ptype == 3 && !keep_zone_panel) || matches!(ptype, 1 | 13 | 14) {
                if ptype == 13 {
                    p.r().isAccept.set(true);
                }
                p.r().timeShow.set(0);
                Panel::hideNow(&p);
            }
        }
    }
}

fn focus_mob_by_id(me: &CsRef<Char>, mob_id: i32, face_mob: bool) {
    let vm = GameScr::get_vMob();
    if vm.is_null() {
        return;
    }
    let n = vm.r().size();
    for i in 0..n {
        let m = <CsRef<Mob> as FromCsObj>::from_obj(&vm.r().element_at(i));
        if !m.is_null() && m.r().mobId.get() == mob_id {
            if face_mob {
                me.r().cdir.set(if m.r().x.get() >= me.r().cx.get() { 1 } else { -1 });
            }
            me.r().mobFocus.set(m);
            break;
        }
    }
}

pub fn sync_game_visual_for_tx(cmd: i8, payload: &[u8], hide_attack_anim: bool) {
    if cmd == -7 {
        let mut rd = Reader::new(payload);
        if rd.read_u8().is_ok() {
            if let Ok(x) = rd.read_i16() {
                let me = Char::myCharz();
                if !me.is_null() {
                    let prev_x = me.r().cx.get();
                    let prev_y = me.r().cy.get();
                    let nx = x as i32;
                    let ny = rd.read_i16().map(|v| v as i32).unwrap_or(prev_y);
                    let dx = (nx - prev_x).abs();
                    let dy = (ny - prev_y).abs();
                    if nx != prev_x {
                        me.r().cdir.set(if nx > prev_x { 1 } else { -1 });
                    }
                    me.r().cx.set(nx);
                    me.r().cxSend.set(nx);
                    me.r().cy.set(ny);
                    me.r().cySend.set(ny);
                    me.r().cvx.set(0);
                    me.r().cvy.set(0);
                    me.r().currentMovePoint.set(CsRef::null());
                    if dy > 6 {
                        me.r().statusMe.set(3);
                    } else if dx > 4 {
                        me.r().statusMe.set(2);
                    } else {
                        me.r().statusMe.set(1);
                    }
                }
            }
        }
    } else if cmd == 34 && payload.len() >= 2 {
        let tpl_id = i16::from_be_bytes([payload[0], payload[1]]) as i32;
        let me = Char::myCharz();
        if !me.is_null() {
            let vs = me.r().vSkill.get();
            if !vs.is_null() {
                let n = vs.r().size();
                for i in 0..n {
                    let sk = <CsRef<Skill> as FromCsObj>::from_obj(&vs.r().element_at(i));
                    if !sk.is_null() {
                        let tpl = sk.r().template.get();
                        if !tpl.is_null() && (tpl.r().id.get() as i32) == tpl_id {
                            me.r().myskill.set(sk);
                            break;
                        }
                    }
                }
            }
        }
    } else if cmd == 54 {
        let me = Char::myCharz();
        if !me.is_null() {
            if let Some(&first_mob) = payload.first() {
                focus_mob_by_id(&me, first_mob as i32, true);
            }
            if payload.len() >= 2 {
                let cdir = payload[payload.len() - 1] as i8;
                if cdir == -1 || cdir == 1 {
                    me.r().cdir.set(cdir as i32);
                }
            }
            me.r().currentMovePoint.set(CsRef::null());
            if hide_attack_anim {
                me.r().skillPaint.set(CsRef::null());
                me.r().skillPaintRandomPaint.set(CsRef::null());
                me.r().statusMe.set(1);
            } else if me.r().statusMe.get() == 2 {
                me.r().statusMe.set(1);
            }
        }
    } else if matches!(cmd, -45 | -60) {
        let me = Char::myCharz();
        if !me.is_null() {
            me.r().currentMovePoint.set(CsRef::null());
            if hide_attack_anim {
                me.r().skillPaint.set(CsRef::null());
                me.r().skillPaintRandomPaint.set(CsRef::null());
                me.r().statusMe.set(1);
            } else if me.r().statusMe.get() == 2 {
                me.r().statusMe.set(1);
            }
        }
    } else if cmd == 32 || cmd == 38 || cmd == 22 {
        let menu = GameCanvas::get_menu();
        if !menu.is_null() && menu.r().showMenu.get() {
            Menu::doCloseMenu(&menu);
        }
    } else if cmd == -91 || cmd == 21 {
        let p = GameCanvas::get_panel();
        if !p.is_null() && p.r().isShow.get() && p.r().r#type.get() != 13 {
            p.r().timeShow.set(0);
            Panel::hideNow(&p);
        }
    }
}

pub fn apply_skh_visuals(
    prof: &FarmProfile,
    blackout: bool,
    grid_override: Option<bool>,
    no_attack_anim: bool,
) {
    let grid = grid_override.unwrap_or(!blackout);
    let low = grid || blackout;
    let show_mobs = !blackout && prof.show_mob_graphics;
    let show_chars = !blackout && prof.show_char_graphics;
    let show_fx = !grid && !blackout && !no_attack_anim;
    set_grid_map(grid && !blackout);
    Char::set_isPaintAura(!grid && !blackout);
    Char::set_isPaintAura2(!grid && !blackout);
    GameCanvas::set_lowGraphic(low);
    GameCanvas::set_open3Hour(false);
    // Signature: set_eco_mode(blackout, draw_mobs, draw_npcs, draw_others, draw_skills)
    set_eco_mode(blackout, show_mobs, !blackout, show_chars, show_fx);
}

/// Freeze alive mobs at server spawn anchor `(xFirst, yFirst)` when `prof.freeze_mobs` is enabled.
pub fn tick_freeze_mobs(enabled: bool, paused: bool) {
    if !enabled || paused {
        return;
    }
    let vm = GameScr::get_vMob();
    if vm.is_null() {
        return;
    }
    let n = vm.r().size();
    for i in 0..n {
        let m = <CsRef<Mob> as FromCsObj>::from_obj(&vm.r().element_at(i));
        if m.is_null() {
            continue;
        }
        let mr = m.r();
        if mr.isDie.get() || mr.status.get() == 0 || mr.status.get() == 1 {
            continue;
        }
        let xf = mr.xFirst.get();
        let yf = mr.yFirst.get();
        if xf > 0 && yf > 0 {
            mr.x.set(xf);
            mr.y.set(yf);
            mr.vy.set(0);
        }
    }
}

#[allow(clippy::too_many_arguments)]
pub fn render_skh_hud_snapshot(
    show_hud: bool,
    mask_credentials: bool,
    measured_fps: u32,
    paused: bool,
    fsm: &BotFsm,
    st: &SessionState,
    now_ms: i64,
) {
    if !show_hud || !st.in_world() {
        set_hud_overlay(false, String::new(), String::new(), String::new(), String::new());
        return;
    }
    let name = if mask_credentials { "***".to_string() } else { st.char_name.clone() };
    let mode_tag = if paused { " [TAY]" } else { "" };
    let l1 = format!("{} - M{} K{} - {}FPS{}", name, st.map_id, st.zone_id, measured_fps, mode_tag);

    let mut skh_cnt = 0usize;
    let mut star_cnt = 0usize;
    for slot in st.bag.iter().chain(st.box_items.iter()).flatten() {
        if item_skh_set_name(slot).is_some() {
            skh_cnt += 1;
        } else if item_stars(slot) >= fsm.profile.min_keep_stars.max(2) {
            star_cnt += 1;
        }
    }
    let bag_used = st.bag.iter().filter(|s| s.is_some()).count();
    let box_used = st.box_items.iter().filter(|s| s.is_some()).count();
    let l2 = format!(
        "SKH {} - Sao {} - T {}/{} R {}/{}",
        skh_cnt,
        star_cnt,
        bag_used,
        st.bag.len(),
        box_used,
        st.box_items.len()
    );
    let tdlt_tag = if st.has_item_time(ICON_TDLT, now_ms) {
        format!("TDLT {}p", tdlt_minutes_in_bag(st))
    } else {
        "THUONG".to_string()
    };
    let l3 = format!(
        "V {} - Ng {}+{} - {} - Dau {}",
        format_short(st.xu),
        st.luong,
        st.luong_khoa,
        tdlt_tag,
        st.hp_potion
    );
    let l4 = if paused {
        "Tam dung auto (bam F3 de chay lai)".to_string()
    } else {
        fsm.status_text.replace(['—', '·', '|', '→'], "-")
    };
    set_hud_overlay(true, l1, l2, l3, l4);
}

pub fn resolve_server_display_name(server_id: &str, explicit_name: &str, host: &str, port: u16) -> String {
    let trimmed = explicit_name.trim();
    if !trimmed.is_empty() {
        return trimmed.to_string();
    }
    if let Some(entry) = nro_state::ServerList::find_by_id(server_id) {
        return entry.name.to_string();
    }
    if let Some(entry) = nro_state::SERVERS
        .iter()
        .find(|s| s.host.eq_ignore_ascii_case(host) && s.port == port)
    {
        return entry.name.to_string();
    }
    if !server_id.trim().is_empty() {
        server_id.trim().to_string()
    } else {
        format!("{}:{}", host, port)
    }
}

pub fn sync_server_list_selection(target_name: &str, target_host: &str, target_port: u16) {
    let host = target_host.trim();
    if host.is_empty() || target_port == 0 {
        return;
    }
    let port_i32 = target_port as i32;
    GameConfig::set_ServerIp(CsStr::from(host));
    GameConfig::set_ServerPort(port_i32);

    let find_match = || -> Option<(i32, String)> {
        let names = ServerListScreen::get_nameServer();
        let addrs = ServerListScreen::get_address();
        let ports = ServerListScreen::get_port();
        if names.is_null() || addrs.is_null() || ports.is_null() {
            return None;
        }
        let n = names.len().min(addrs.len()).min(ports.len());
        for i in 0..n {
            if addrs.get(i).as_str().eq_ignore_ascii_case(host) && (ports.get(i) as i32) == port_i32 {
                return Some((i, names.get(i).as_str().to_string()));
            }
        }
        None
    };

    let (idx, display_name) = match find_match() {
        Some(hit) => hit,
        None => {
            let safe_name = target_name.replace([':', ','], " ").trim().to_string();
            let label = if safe_name.is_empty() { host.to_string() } else { safe_name };
            ServerListScreen::set_nameServer(CsArr::from_vec(vec![CsStr::from(label.as_str())]));
            ServerListScreen::set_address(CsArr::from_vec(vec![CsStr::from(host)]));
            ServerListScreen::set_port(CsArr::from_vec(vec![target_port as i16]));
            ServerListScreen::set_language(CsArr::from_vec(vec![0i8]));
            ServerListScreen::set_typeSv(CsArr::from_vec(vec![0i8]));
            ServerListScreen::set_isNew(CsArr::from_vec(vec![0i8]));
            ServerListScreen::set_hasConnected(CsArr::from_vec(vec![false, false]));
            (0i32, label)
        }
    };

    if ServerListScreen::get_ipSelect() != idx {
        ServerListScreen::set_ipSelect(idx);
        SettingsStore::SaveServerIndex(idx);
    }
    LoginScr::set_serverName(CsStr::from(display_name.as_str()));

    let ss = GameCanvas::get_serverScreen();
    if !ss.is_null() {
        let cmds = ServerListScreen::f(&ss).cmd.get();
        let btn_idx = 2 + ServerListScreen::f(&ss).nCmdPlay.get();
        if !cmds.is_null() && btn_idx >= 0 && btn_idx < cmds.len() {
            let cmd = cmds.get(btn_idx);
            if !cmd.is_null() {
                let prefix = mResources::get_server();
                let prefix_str = if prefix.is_null() || prefix.as_str().is_empty() {
                    "Máy chủ"
                } else {
                    prefix.as_str()
                };
                let want = format!("{}: {}", prefix_str, display_name);
                if cmd.r().caption.get().as_str() != want {
                    cmd.r().caption.set(CsStr::from(want.as_str()));
                }
            }
        }
    }
}
