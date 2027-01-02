//! Clean SSOT bridge connecting `nro_game::GameApp` (real 1-to-1 TeaMobi v250 Pure Rust client)
//! directly to `nro_swarm::bot::fsm::BotFsm` (Auto SKH engine) + `ClientHubBridge`.

use std::cell::RefCell;
use std::collections::VecDeque;
use std::sync::Arc;
use std::time::{Duration, Instant};

use nro_game::gen::{Char, GameScr, LoginScr};
use nro_game::platform::{
    send_raw_packet, set_disconnect_tap, set_global_proxy, set_hud_painter, set_mask_credentials,
    set_packet_tap, set_service_tx_filter, Session_ME, Session_ME2,
};
use nro_swarm::bot::fsm::{BotEvent, BotFsm};
use nro_swarm::bot::profile::FarmProfile;
use nro_swarm::ipc::ServerCmd;
use nro_swarm::proto::codec::Packet;
use nro_swarm::proto::{rx, tx};
use nro_swarm::proxy::{random_session_id, ProxyConfig, ProxyKind};
use nro_swarm::session_conn::apply_server_cmd_sync;
use nro_swarm::state::{ScreenPhase, SessionState};
use nro_swarm::world::graph::MapGraph;
use nro_swarm::world::shared::SharedWorld;

use crate::app::WindowCommand;
use crate::hub_bridge::ClientHubBridge;
use crate::hud::{
    apply_skh_visuals, dismiss_obstructing_popups, hide_zone_panel_now, paint_skh_hud_overlay,
    render_skh_hud_snapshot, reset_hud_overlay, sync_game_visual_for_tx, tick_freeze_mobs,
};

thread_local! {
    static RX_TAP_QUEUE: RefCell<VecDeque<(bool, i8, Vec<u8>)>> = const { RefCell::new(VecDeque::new()) };
    static DISCONNECT_TAP_QUEUE: RefCell<VecDeque<bool>> = const { RefCell::new(VecDeque::new()) };
    static BOT_OWNS_PHYSICS: RefCell<bool> = const { RefCell::new(false) };
}

const MAX_TAP_QUEUE: usize = 2048;

#[derive(Clone, Debug)]
pub struct SkhBridgeConfig {
    pub account_id: String,
    pub username: String,
    pub password: String,
    pub target_server_name: String,
    pub target_host: String,
    pub target_port: u16,
    pub lock_target_server: bool,
    pub hub_port: u16,
    pub base_proxy: ProxyConfig,
    pub privacy_mode: bool,
    pub override_map_id: Option<u16>,
    pub override_zone_mode: String,
    pub override_zone_id: i8,
    pub coord_x: i16,
    pub coord_y: i16,
    pub title_expiry_ms: i64,
    pub profile: FarmProfile,
}

pub fn format_proxy_spec(p: &ProxyConfig) -> String {
    match p.kind {
        ProxyKind::Direct => String::new(),
        ProxyKind::Http => {
            if !p.username.is_empty() {
                format!("http://{}:{}@{}:{}", p.username, p.password, p.host, p.port)
            } else {
                format!("http://{}:{}", p.host, p.port)
            }
        }
        ProxyKind::Socks5 => {
            if !p.username.is_empty() {
                format!("socks5://{}:{}@{}:{}", p.username, p.password, p.host, p.port)
            } else {
                format!("socks5://{}:{}", p.host, p.port)
            }
        }
    }
}

pub struct SkhBridge {
    pub cfg: SkhBridgeConfig,
    pub world: Arc<SharedWorld>,
    pub graph: Arc<MapGraph>,
    pub st: SessionState,
    pub fsm: BotFsm,
    pub hub: Option<ClientHubBridge>,
    pub show_hud: bool,
    pub mask_credentials: bool,
    pub black_screen: bool,
    pub no_attack_anim: bool,
    pub measured_fps: u32,
    pub quit_requested: bool,
    pub grid_override: Option<bool>,
    pub active_proxy_label: String,
    connect_io: bool,

    started_at: Instant,
    last_bot_tick_at: Instant,
    last_tele_at: Instant,
    last_login_hb_at: Instant,
    last_map_id: u16,
    last_zones_updated_ms: i64,

    login_sent: bool,
    login_sent_at: Option<Instant>,
    handshake_ready_at: Option<Instant>,
    next_connect_at: Option<Instant>,
    proxy_fail_streak: u32,
    kyc_sent_at: Option<Instant>,
    create_sent_at: Option<Instant>,
    create_attempts: u32,
    choose_sent: bool,
    manual_zone_ui_until: Option<Instant>,
    captcha_forwarded: bool,
    pending_captcha_chars: VecDeque<char>,
    last_captcha_char_at: Instant,
}

impl SkhBridge {
    pub fn new(world: Arc<SharedWorld>, cfg: SkhBridgeConfig, connect_ipc: bool) -> Self {
        let mut fsm = BotFsm::new(cfg.profile.clone());
        fsm.override_map_id = cfg.override_map_id;
        fsm.override_zone_mode = if cfg.override_zone_mode.is_empty() {
            "profile".into()
        } else {
            cfg.override_zone_mode.clone()
        };
        fsm.override_zone_id = cfg.override_zone_id;
        fsm.coord_x = cfg.coord_x;
        fsm.coord_y = cfg.coord_y;
        if cfg.title_expiry_ms > 0 {
            fsm.shop.title_expiry_ms = cfg.title_expiry_ms;
        }

        let hub = if connect_ipc && cfg.hub_port > 0 && !cfg.account_id.is_empty() {
            Some(ClientHubBridge::connect(
                cfg.hub_port,
                cfg.account_id.clone(),
                cfg.username.clone(),
            ))
        } else {
            None
        };

        RX_TAP_QUEUE.with(|q| q.borrow_mut().clear());
        DISCONNECT_TAP_QUEUE.with(|q| q.borrow_mut().clear());
        reset_hud_overlay();

        set_packet_tap(Some(Box::new(|is_main, cmd, data| {
            RX_TAP_QUEUE.with(|q| {
                let mut dq = q.borrow_mut();
                if dq.len() >= MAX_TAP_QUEUE {
                    dq.pop_front();
                }
                dq.push_back((is_main, cmd, data.to_vec()));
            });
        })));

        set_disconnect_tap(Some(Box::new(|is_main| {
            DISCONNECT_TAP_QUEUE.with(|q| {
                let mut dq = q.borrow_mut();
                if dq.len() >= 32 {
                    dq.pop_front();
                }
                dq.push_back(is_main);
            });
        })));

        set_hud_painter(Some(Box::new(paint_skh_hud_overlay)));
        BOT_OWNS_PHYSICS.with(|f| *f.borrow_mut() = false);
        set_service_tx_filter(Some(Box::new(|cmd| {
            if cmd == 126 {
                return false;
            }
            if matches!(cmd, -7 | -45 | -23 | -33 | 54 | -60) && BOT_OWNS_PHYSICS.with(|f| *f.borrow()) {
                return false;
            }
            true
        })));

        let mask_credentials = cfg.privacy_mode;
        let no_attack_anim = cfg.profile.fast_attack_no_anim;
        let active_proxy_label = cfg.base_proxy.masked_label();
        Self {
            cfg,
            world,
            graph: Arc::new(MapGraph::nro_default()),
            st: SessionState::default(),
            fsm,
            hub,
            show_hud: true,
            mask_credentials,
            black_screen: false,
            no_attack_anim,
            measured_fps: 20,
            quit_requested: false,
            grid_override: None,
            active_proxy_label,
            connect_io: connect_ipc,
            started_at: Instant::now(),
            last_bot_tick_at: Instant::now(),
            last_tele_at: Instant::now(),
            last_login_hb_at: Instant::now() - Duration::from_secs(15),
            last_map_id: u16::MAX,
            last_zones_updated_ms: 0,
            login_sent: false,
            login_sent_at: None,
            handshake_ready_at: None,
            next_connect_at: None,
            proxy_fail_streak: 0,
            kyc_sent_at: None,
            create_sent_at: None,
            create_attempts: 0,
            choose_sent: false,
            manual_zone_ui_until: None,
            captcha_forwarded: false,
            pending_captcha_chars: VecDeque::new(),
            last_captcha_char_at: Instant::now(),
        }
    }

    pub fn notify_manual_zone_ui(&mut self) {
        if self.st.in_world() {
            self.manual_zone_ui_until = Some(Instant::now() + Duration::from_secs(10));
        }
    }

    pub fn is_manual_zone_ui_active(&self) -> bool {
        self.manual_zone_ui_until.map(|t| Instant::now() < t).unwrap_or(false)
    }

    pub fn now_ms(&self) -> i64 {
        self.started_at.elapsed().as_millis() as i64
    }

    fn reset_session_state(&mut self) {
        self.st = SessionState::default();
        self.fsm.on_reconnect();
        LoginScr::set_timeLogin(0);
        self.last_map_id = u16::MAX;
        self.last_zones_updated_ms = 0;
        self.login_sent = false;
        self.login_sent_at = None;
        self.handshake_ready_at = None;
        self.kyc_sent_at = None;
        self.create_sent_at = None;
        self.choose_sent = false;
        self.captcha_forwarded = false;
        self.pending_captcha_chars.clear();
    }

    fn close_main_session(&mut self) {
        Session_ME::close(&Session_ME::gI());
        Session_ME2::close(&Session_ME2::gI());
        self.reset_session_state();
    }

    /// Exponential backoff `1.5s -> 3s -> 6s -> 10s` + SSOT `strip_sticky_city_filter` from rotation #3.
    fn rotate_sticky_proxy(&mut self) -> Duration {
        self.proxy_fail_streak = self.proxy_fail_streak.saturating_add(1);
        if self.cfg.base_proxy.is_sticky_template() {
            let rotated = self.cfg.base_proxy.with_session_id(&random_session_id());
            let chosen = if self.proxy_fail_streak >= 3 {
                rotated.strip_sticky_city_filter().unwrap_or(rotated)
            } else {
                rotated
            };
            self.active_proxy_label = chosen.masked_label();
            let spec = format_proxy_spec(&chosen);
            if !spec.is_empty() {
                set_global_proxy(&spec);
            }
        }
        match self.proxy_fail_streak {
            1 => Duration::from_millis(1500),
            2 => Duration::from_millis(3000),
            3 => Duration::from_millis(6000),
            _ => Duration::from_millis(10_000),
        }
    }

    pub fn tick(&mut self, connected: bool) -> (Vec<WindowCommand>, bool) {
        let now_ms = self.now_ms();
        let mut main_disconnected = false;
        let mut win_cmds = Vec::new();

        // 1. Drain tapped RX packets -> update SessionState mirror 1-to-1
        let mut drained = 0usize;
        while drained < 256 {
            let Some((_is_main, cmd, data)) = RX_TAP_QUEUE.with(|q| q.borrow_mut().pop_front()) else {
                break;
            };
            drained += 1;
            let pkt = Packet { cmd, data };
            let _ = rx::handle_packet(&pkt, &mut self.st, &self.world, now_ms);
        }

        // 2. Drain disconnects
        while let Some(is_main) = DISCONNECT_TAP_QUEUE.with(|q| q.borrow_mut().pop_front()) {
            if is_main {
                main_disconnected = true;
                let wait = self.rotate_sticky_proxy();
                self.next_connect_at = Some(Instant::now() + wait);
                let dlgs = std::mem::take(&mut self.st.pending_dialog_queue);
                let infos = std::mem::take(&mut self.st.pending_info_queue);
                self.reset_session_state();
                self.st.pending_dialog_queue = dlgs;
                self.st.pending_info_queue = infos;
            }
        }

        // 3. Drain Hub IPC commands (SSOT apply_server_cmd_sync + visual toggles)
        let incoming: Vec<ServerCmd> = if let Some(ref hub) = self.hub {
            let mut v = Vec::new();
            while let Ok(cmd) = hub.in_rx.try_recv() {
                v.push(cmd);
            }
            v
        } else {
            Vec::new()
        };
        for cmd in incoming {
            match cmd.cmd.as_str() {
                "toggle_black_screen" => {
                    self.black_screen = !self.black_screen;
                    apply_skh_visuals(&self.fsm.profile, self.black_screen, self.grid_override, self.no_attack_anim);
                }
                "toggle_mob_graphics" => {
                    self.fsm.profile.show_mob_graphics = !self.fsm.profile.show_mob_graphics;
                    apply_skh_visuals(&self.fsm.profile, self.black_screen, self.grid_override, self.no_attack_anim);
                }
                "toggle_char_graphics" => {
                    self.fsm.profile.show_char_graphics = !self.fsm.profile.show_char_graphics;
                    apply_skh_visuals(&self.fsm.profile, self.black_screen, self.grid_override, self.no_attack_anim);
                }
                "toggle_fast_attack" => {
                    self.fsm.profile.fast_attack_no_anim = !self.fsm.profile.fast_attack_no_anim;
                    self.no_attack_anim = self.fsm.profile.fast_attack_no_anim || self.fsm.is_using_tdlt(&self.st, now_ms);
                    apply_skh_visuals(&self.fsm.profile, self.black_screen, self.grid_override, self.no_attack_anim);
                }
                "toggle_horizontal_inventory" => {
                    self.fsm.profile.horizontal_inventory = !self.fsm.profile.horizontal_inventory;
                }
                "set_privacy" => {
                    if let Some(on) = cmd.data.get("enabled").and_then(|v| v.as_bool()) {
                        self.mask_credentials = on;
                        set_mask_credentials(on);
                    }
                }
                "trim_memory" => {}
                other => {
                    let is_prof = other == "profile_update";
                    let prev_black = self.fsm.profile.black_screen_vps;
                    let (should_exit, cap_chars) = apply_server_cmd_sync(cmd, &mut self.fsm, &mut self.st);
                    if should_exit {
                        self.quit_requested = true;
                    }
                    if !cap_chars.is_empty() {
                        self.pending_captcha_chars.extend(cap_chars);
                    }
                    if is_prof {
                        if self.fsm.profile.black_screen_vps != prev_black {
                            self.black_screen = self.fsm.profile.black_screen_vps;
                        }
                        self.no_attack_anim = self.fsm.profile.fast_attack_no_anim || self.fsm.is_using_tdlt(&self.st, now_ms);
                        apply_skh_visuals(&self.fsm.profile, self.black_screen, self.grid_override, self.no_attack_anim);
                    }
                }
            }
        }

        // Send queued AI captcha characters smoothly (150ms pacing, non-blocking)
        if !self.pending_captcha_chars.is_empty()
            && self.last_captcha_char_at.elapsed() >= Duration::from_millis(150)
        {
            if let Some(ch) = self.pending_captcha_chars.pop_front() {
                let pkt = tx::mob_captcha_char(ch);
                send_raw_packet(true, pkt.cmd, pkt.data);
                self.last_captcha_char_at = Instant::now();
            }
        }

        // 4. Pre-world vs InWorld
        if self.st.phase != ScreenPhase::InWorld {
            BOT_OWNS_PHYSICS.with(|f| *f.borrow_mut() = false);
            self.drive_preworld(connected);
            if self.last_login_hb_at.elapsed() >= Duration::from_secs(10) {
                self.last_login_hb_at = Instant::now();
                if let Some(ref hub) = self.hub {
                    hub.send_event("login_heartbeat", &self.fsm.status_text);
                }
            }
        } else {
            self.proxy_fail_streak = 0;
            GameScr::set_isAutoPlay(false);

            let me = Char::myCharz();
            if !me.is_null() && self.fsm.profile.char_speed > 0 {
                let spd = self.fsm.profile.char_speed.clamp(4, 15);
                if me.r().cspeed.get() != spd {
                    me.r().cspeed.set(spd);
                }
            }

            if self.st.in_world() && self.st.map_id != self.last_map_id {
                self.last_map_id = self.st.map_id;
                self.fsm.on_map_loaded(self.st.map_id, now_ms);
            }

            if self.st.zones_updated_ms != self.last_zones_updated_ms {
                self.last_zones_updated_ms = self.st.zones_updated_ms;
                if self.fsm.has_pending_silent_zone_scan() && !self.is_manual_zone_ui_active() {
                    hide_zone_panel_now();
                }
            }

            // Captcha auto-forward + feedback loop (`captcha_result: ok | wrong`)
            if let Some(ev_sub) = self.st.captcha_feedback_event.take() {
                if self.st.captcha_answered {
                    self.st.captcha_answered = false;
                    if let Some(ref hub) = self.hub {
                        hub.send_event("captcha_result", if ev_sub == 2 { "ok" } else { "wrong" });
                    }
                }
            }
            if let Some(cap) = self.st.captcha.as_ref() {
                if !self.captcha_forwarded {
                    self.captcha_forwarded = true;
                    if let Some(ref mut hub) = self.hub {
                        hub.send_captcha(&cap.png_bytes, &cap.challenge);
                    }
                }
            } else {
                self.captcha_forwarded = false;
            }

            let manual_now = self.fsm.paused;
            BOT_OWNS_PHYSICS.with(|f| *f.borrow_mut() = !manual_now && !self.st.transport_pending);
            if !manual_now && !self.st.transport_pending && !me.is_null() {
                me.r().currentMovePoint.set(cs_rt::CsRef::null());
                if (me.r().cx.get() - self.st.cx as i32).abs() > 2
                    || (me.r().cy.get() - self.st.cy as i32).abs() > 2
                {
                    me.r().cx.set(self.st.cx as i32);
                    me.r().cy.set(self.st.cy as i32);
                    me.r().cxSend.set(self.st.cx as i32);
                    me.r().cySend.set(self.st.cy as i32);
                    me.r().cvx.set(0);
                    me.r().cvy.set(0);
                }
            } else if manual_now && !me.is_null() {
                self.st.cx = me.r().cx.get().clamp(i16::MIN as i32, i16::MAX as i32) as i16;
                self.st.cy = me.r().cy.get().clamp(i16::MIN as i32, i16::MAX as i32) as i16;
                self.st.cx_send = self.st.cx;
                self.st.cy_send = self.st.cy;
            }

            if !manual_now {
                let _ = cs_rt::cs_try_run(|| {
                    tick_freeze_mobs(self.fsm.profile.freeze_mobs, manual_now);
                });
            }

            let want_no_anim = self.fsm.profile.fast_attack_no_anim || self.fsm.is_using_tdlt(&self.st, now_ms);
            if want_no_anim != self.no_attack_anim {
                self.no_attack_anim = want_no_anim;
                apply_skh_visuals(&self.fsm.profile, self.black_screen, self.grid_override, self.no_attack_anim);
            }

            if !manual_now {
                let _ = cs_rt::cs_try_run(|| {
                    dismiss_obstructing_popups(
                        self.fsm.is_active_shop_or_nav(),
                        &self.fsm.fsm_state,
                        self.fsm.has_pending_silent_zone_scan(),
                        self.is_manual_zone_ui_active(),
                    );
                });
            }

            if self.last_bot_tick_at.elapsed() >= Duration::from_millis(25) {
                self.last_bot_tick_at = Instant::now();
                let (pkts, evs) = self.fsm.tick(&mut self.st, &self.graph, &self.world, now_ms);
                for p in pkts {
                    let _ = cs_rt::cs_try_run(|| {
                        sync_game_visual_for_tx(p.cmd, &p.data, self.no_attack_anim);
                    });
                    send_raw_packet(true, p.cmd, p.data);
                }
                for ev in evs {
                    match ev {
                        BotEvent::Info(m) => {
                            if let Some(ref h) = self.hub { h.send_event("info", &m); }
                        }
                        BotEvent::LowGem(m) => {
                            if let Some(ref h) = self.hub { h.send_event("low_gem", &m); }
                        }
                        BotEvent::BoxFull(m) => {
                            if let Some(ref h) = self.hub {
                                h.send_telemetry(&self.st, &self.fsm, &self.world, &self.active_proxy_label, now_ms, self.black_screen);
                                h.send_event("box_full", &m);
                            }
                        }
                        BotEvent::TitleAcquired(m) => {
                            if let Some(ref h) = self.hub { h.send_event("title_acquired", &m); }
                        }
                        BotEvent::MaintNotice(m) => {
                            if let Some(ref h) = self.hub { h.send_event("maint_notice", &m); }
                        }
                        BotEvent::MaintCountdown(rem_secs, m) => {
                            if let Some(ref h) = self.hub {
                                h.send_event("maint_countdown", &format!("{}|{}", rem_secs, m));
                            }
                        }
                        BotEvent::ServerMaintenance(m) => {
                            if let Some(ref h) = self.hub { h.send_event("server_maintenance", &m); }
                            self.quit_requested = true;
                        }
                        BotEvent::StuckRestart(m) => {
                            if let Some(ref h) = self.hub { h.send_event("stuck", &m); }
                            let wait = self.rotate_sticky_proxy();
                            self.next_connect_at = Some(Instant::now() + wait);
                            self.close_main_session();
                            main_disconnected = true;
                        }
                        BotEvent::RequestExit => {
                            if let Some(ref h) = self.hub {
                                h.send_telemetry(&self.st, &self.fsm, &self.world, &self.active_proxy_label, now_ms, self.black_screen);
                            }
                            self.quit_requested = true;
                        }
                    }
                }
            }
        }

        if self.last_tele_at.elapsed() >= Duration::from_millis(1000) {
            self.last_tele_at = Instant::now();
            if let Some(ref hub) = self.hub {
                hub.send_telemetry(
                    &self.st,
                    &self.fsm,
                    &self.world,
                    &self.active_proxy_label,
                    now_ms,
                    self.black_screen,
                );
            }
        }

        render_skh_hud_snapshot(
            self.show_hud,
            self.mask_credentials,
            self.measured_fps,
            self.fsm.paused,
            &self.fsm,
            &self.st,
            now_ms,
        );

        if self.quit_requested {
            win_cmds.push(WindowCommand::Quit);
        }
        (win_cmds, main_disconnected)
    }

    pub fn shutdown(&mut self) {
        if let Some(ref h) = self.hub {
            h.stop();
        }
        set_packet_tap(None);
        set_disconnect_tap(None);
        set_hud_painter(None);
        set_service_tx_filter(None);
        set_mask_credentials(false);
        reset_hud_overlay();
    }
}

#[path = "preworld.rs"]
mod preworld;
