//! `ClientApp`: Hosts the 1-to-1 translated `nro_game::GameApp` (Full Pure Rust NRO v250 client)
//! + `SkhBridge` (SSOT `nro_swarm::bot::fsm::BotFsm` + Go QLTK Hub IPC)
//! + `Win32DibPresenter` (`StretchDIBits` co-dãn sạch ở mọi kích thước, Win Server 2012 R2 -> Win 11).

use std::cell::RefCell;
use std::fs;
use std::io::Read;
use std::path::PathBuf;
use std::rc::Rc;
use std::time::Instant;

use nro_engine::RmsStore;
use nro_game::{GameApp, LaunchOptions};
use nro_modkit::EcoMode;
use nro_render::Win32DibPresenter;
use nro_swarm::bot::profile::FarmProfile;
use nro_swarm::proxy::{random_session_id, ProxyConfig};
use nro_swarm::session_conn::ServerEndpoint;
use nro_swarm::world::shared::SharedWorld;
use serde_json::Value;

use crate::hud::{apply_skh_visuals, resolve_server_display_name, sync_server_list_selection};
use crate::skh_bridge::{format_proxy_spec, SkhBridge, SkhBridgeConfig};

pub const DEFAULT_WIDTH: i32 = 380;
pub const DEFAULT_HEIGHT: i32 = 240;

#[derive(Debug, Clone, Default)]
pub struct StdinLaunchPayload {
    pub account_id: String,
    pub username: String,
    pub password: String,
    pub server_id: String,
    pub server_name: String,
    pub host: String,
    pub port: u16,
    pub proxy: String,
    pub hub_port: u16,
    pub window_w: i32,
    pub window_h: i32,
    pub window_title: String,
    pub hidden: bool,
    pub privacy_mode: bool,
    pub eco_mode: String,
    pub override_map_id: Option<u16>,
    pub override_zone_mode: String,
    pub override_zone_id: i8,
    pub coord_x: i16,
    pub coord_y: i16,
    pub title_expiry_ms: i64,
    pub profile: FarmProfile,
}

impl StdinLaunchPayload {
    pub fn parse_json(raw: &str) -> Result<Self, String> {
        let clean = raw.trim().trim_start_matches('\u{feff}');
        if clean.is_empty() {
            return Ok(Self::default());
        }
        let v: Value = serde_json::from_str(clean).map_err(|e| e.to_string())?;
        let get_str = |keys: &[&str]| -> String {
            for k in keys {
                if let Some(s) = v.get(*k).and_then(|x| x.as_str()) {
                    return s.to_string();
                }
            }
            String::new()
        };
        let get_i64 = |keys: &[&str]| -> i64 {
            for k in keys {
                if let Some(n) = v.get(*k).and_then(|x| x.as_i64()) {
                    return n;
                }
            }
            0
        };
        let get_bool = |keys: &[&str]| -> bool {
            for k in keys {
                if let Some(b) = v.get(*k).and_then(|x| x.as_bool()) {
                    return b;
                }
            }
            false
        };
        let extra = v.get("extra").and_then(|x| x.as_object());
        let extra_str = |k: &str| -> String {
            extra
                .and_then(|m| m.get(k))
                .and_then(|x| x.as_str())
                .unwrap_or("")
                .to_string()
        };

        let mut profile = if let Some(pv) = v.get("profile") {
            serde_json::from_value::<FarmProfile>(pv.clone()).unwrap_or_default()
        } else {
            let pf_path = extra_str("profileFile");
            if !pf_path.is_empty() {
                fs::read_to_string(&pf_path)
                    .ok()
                    .and_then(|s| serde_json::from_str::<FarmProfile>(s.trim_start_matches('\u{feff}')).ok())
                    .unwrap_or_default()
            } else {
                FarmProfile::default()
            }
        };

        if let Some(fps) = v.get("fps").and_then(|x| x.as_i64()) {
            if fps >= 8 && fps <= 60 {
                profile.target_fps = fps as i32;
            }
        }
        if let Some(spd) = v.get("speed").and_then(|x| x.as_f64()) {
            if (1.0..=4.0).contains(&spd) {
                profile.game_speed = spd;
            }
        }

        let map_id_raw = extra_str("mapId").parse::<i32>().unwrap_or(-1);
        let override_map_id = if map_id_raw >= 0 { Some(map_id_raw as u16) } else { None };
        let override_zone_mode = extra_str("zoneMode");
        let override_zone_id = extra_str("zoneId").parse::<i32>().unwrap_or(0).clamp(-1, 127) as i8;
        let coord_x = extra_str("cx").parse::<i32>().unwrap_or(0).clamp(0, i16::MAX as i32) as i16;
        let coord_y = extra_str("cy").parse::<i32>().unwrap_or(0).clamp(0, i16::MAX as i32) as i16;
        let title_expiry_ms = extra_str("titleExpiry").parse::<i64>().unwrap_or(0);

        Ok(Self {
            account_id: get_str(&["account_id", "accountId"]),
            username: get_str(&["username"]),
            password: get_str(&["password"]),
            server_id: get_str(&["server_id", "serverId"]),
            server_name: get_str(&["server_name", "serverName"]),
            host: get_str(&["customHost", "host", "serverHost"]),
            port: get_i64(&["customPort", "port", "serverPort"]).clamp(0, 65535) as u16,
            proxy: get_str(&["proxy"]),
            hub_port: get_i64(&["ipcPort", "hub_port"]).clamp(0, 65535) as u16,
            window_w: get_i64(&["window_w", "windowW"]) as i32,
            window_h: get_i64(&["window_h", "windowH"]) as i32,
            window_title: get_str(&["windowTitle", "window_title", "title"]),
            hidden: get_bool(&["hidden"]),
            privacy_mode: get_bool(&["maskCred", "privacy_mode", "maskCreds"]),
            eco_mode: get_str(&["ecoMode", "eco_mode"]),
            override_map_id,
            override_zone_mode,
            override_zone_id,
            coord_x,
            coord_y,
            title_expiry_ms,
            profile,
        })
    }
}

#[derive(Debug, Clone)]
pub struct ClientCliOptions {
    pub launch: StdinLaunchPayload,
    pub assets_dir: Option<PathBuf>,
    pub width: i32,
    pub height: i32,
    pub zoom: i32,
    pub eco_mode: EcoMode,
    pub start_hidden: bool,
    pub selftest: bool,
    pub smoke_window_ms: Option<u64>,
}

impl ClientCliOptions {
    pub fn parse(args: &[String]) -> Self {
        let mut use_stdin = false;
        let mut assets_dir: Option<PathBuf> = None;
        let mut width = DEFAULT_WIDTH;
        let mut height = DEFAULT_HEIGHT;
        let mut has_cli_size = false;
        let mut zoom_override: Option<i32> = None;
        let mut eco_str = String::from("grid");
        let mut start_hidden = false;
        let mut selftest = false;
        let mut smoke_window_ms: Option<u64> = None;
        let mut cli_server = String::new();
        let mut cli_host = String::new();
        let mut cli_port: u16 = 0;
        let mut cli_hub_port: u16 = 0;
        let mut cli_title = String::new();

        let mut i = 1usize;
        while i < args.len() {
            let a = args[i].as_str();
            let next = |idx: &mut usize| -> Option<&str> {
                if *idx + 1 < args.len() {
                    *idx += 1;
                    Some(args[*idx].as_str())
                } else {
                    None
                }
            };
            match a {
                "--stdin-launch" => use_stdin = true,
                "--assets" => {
                    if let Some(v) = next(&mut i) {
                        if !v.trim().is_empty() { assets_dir = Some(PathBuf::from(v.trim())); }
                    }
                }
                "--size" => {
                    if let Some(v) = next(&mut i) {
                        if let Some((ws, hs)) = v.trim().split_once(|c| c == 'x' || c == 'X') {
                            if let (Ok(w), Ok(h)) = (ws.trim().parse::<i32>(), hs.trim().parse::<i32>()) {
                                width = w.clamp(160, 2560);
                                height = h.clamp(120, 1440);
                                has_cli_size = true;
                            }
                        }
                    }
                }
                "--width" => {
                    if let Some(v) = next(&mut i) {
                        width = v.trim().parse::<i32>().unwrap_or(DEFAULT_WIDTH).clamp(160, 2560);
                        has_cli_size = true;
                    }
                }
                "--height" => {
                    if let Some(v) = next(&mut i) {
                        height = v.trim().parse::<i32>().unwrap_or(DEFAULT_HEIGHT).clamp(120, 1440);
                        has_cli_size = true;
                    }
                }
                "--zoom" => {
                    if let Some(v) = next(&mut i) {
                        zoom_override = v.trim().parse::<i32>().ok().map(|z| z.clamp(1, 4));
                    }
                }
                "--eco" | "--eco-mode" => {
                    if let Some(v) = next(&mut i) { eco_str = v.trim().to_string(); }
                }
                "--server" => {
                    if let Some(v) = next(&mut i) { cli_server = v.trim().to_string(); }
                }
                "--host" => {
                    if let Some(v) = next(&mut i) { cli_host = v.trim().to_string(); }
                }
                "--port" => {
                    if let Some(v) = next(&mut i) { cli_port = v.trim().parse::<u16>().unwrap_or(0); }
                }
                "--hub-port" => {
                    if let Some(v) = next(&mut i) { cli_hub_port = v.trim().parse::<u16>().unwrap_or(0); }
                }
                "--title" => {
                    if let Some(v) = next(&mut i) { cli_title = v.to_string(); }
                }
                "--hidden" | "--start-hidden" => start_hidden = true,
                "--selftest" => selftest = true,
                "--smoke-window-ms" => {
                    if let Some(v) = next(&mut i) {
                        smoke_window_ms = Some(v.trim().parse::<u64>().unwrap_or(300).clamp(50, 10_000));
                    }
                }
                _ => {}
            }
            i += 1;
        }

        let mut launch = if use_stdin {
            let mut raw = String::new();
            let _ = std::io::stdin().read_to_string(&mut raw);
            match StdinLaunchPayload::parse_json(&raw) {
                Ok(p) => p,
                Err(err) => {
                    eprintln!("[nro-client] stdin-launch JSON parse error: {}", err);
                    StdinLaunchPayload::default()
                }
            }
        } else {
            StdinLaunchPayload::default()
        };

        if !has_cli_size && launch.window_w > 0 { width = launch.window_w.clamp(160, 2560); }
        if !has_cli_size && launch.window_h > 0 { height = launch.window_h.clamp(120, 1440); }
        if launch.hidden { start_hidden = true; }
        if launch.server_id.is_empty() && !cli_server.is_empty() { launch.server_id = cli_server; }
        if launch.host.is_empty() && !cli_host.is_empty() { launch.host = cli_host; }
        if launch.port == 0 && cli_port > 0 { launch.port = cli_port; }
        if launch.hub_port == 0 && cli_hub_port > 0 { launch.hub_port = cli_hub_port; }
        if launch.window_title.is_empty() && !cli_title.is_empty() { launch.window_title = cli_title; }
        if !launch.eco_mode.is_empty() {
            eco_str = launch.eco_mode.clone();
        } else if launch.profile.black_screen_vps {
            eco_str = "blackout".into();
        }
        let eco_norm = if eco_str.eq_ignore_ascii_case("maponly") { "grid" } else { eco_str.as_str() };
        let eco_mode = nro_modkit::EcoRender::parse(eco_norm, EcoMode::Grid);
        let zoom = zoom_override.unwrap_or_else(|| if width < 720 || height < 480 { 1 } else { 2 });

        Self { launch, assets_dir, width, height, zoom, eco_mode, start_hidden, selftest, smoke_window_ms }
    }
}

pub fn resolve_assets_dir(explicit: Option<&PathBuf>) -> Option<PathBuf> {
    if let Some(p) = explicit {
        if p.join("files").is_dir() { return Some(p.clone()); }
    }
    let mut candidates = vec![
        PathBuf::from("assets"),
        PathBuf::from("game/assets"),
        PathBuf::from("../assets"),
        PathBuf::from("../game/assets"),
    ];
    if let Ok(exe) = std::env::current_exe() {
        let mut cur = exe.parent();
        for _ in 0..4 {
            if let Some(dir) = cur {
                candidates.push(dir.join("assets"));
                candidates.push(dir.join("game").join("assets"));
                cur = dir.parent();
            } else { break; }
        }
    }
    candidates.into_iter().find(|c| c.join("files").is_dir())
}

pub fn compute_logical_frame_size(win_w: i32, win_h: i32, zoom: i32) -> (i32, i32) {
    let w = win_w.clamp(160, 2560);
    let h = win_h.clamp(120, 1440);
    if zoom >= 2 {
        let mut fw = w.clamp(720, 1024);
        let mut fh = h.clamp(480, 640);
        fw = (fw / zoom) * zoom;
        fh = (fh / zoom) * zoom;
        return (fw.max(640), fh.max(400));
    }
    let scale = (480.0 / (w as f64)).max(300.0 / (h as f64)).max(1.0);
    let fw = (((w as f64) * scale).round() as i32).clamp(480, 640);
    let fh = (((h as f64) * scale).round() as i32).clamp(300, 420);
    ((fw / 2) * 2, (fh / 2) * 2)
}

#[allow(dead_code)]
pub enum WindowCommand {
    Show,
    Hide,
    Resize(i32, i32),
    Quit,
}

pub struct ClientApp {
    pub game: GameApp,
    pub bridge: SkhBridge,
    pub presenter: Win32DibPresenter,
    pub window_title: String,
    pub start_hidden: bool,
    pub visible: bool,
    pub eco_mode: EcoMode,
    pub client_w: i32,
    pub client_h: i32,
    pub frame_tick: u64,
    pub speed_accum: f64,
    pub started_at: Instant,
    temp_rms_dir: PathBuf,
}

impl ClientApp {
    pub fn new(opts: &ClientCliOptions, connect_io: bool) -> Result<Self, String> {
        let assets_dir = resolve_assets_dir(opts.assets_dir.as_ref())
            .ok_or_else(|| "Không tìm thấy thư mục game\\assets\\files".to_string())?;
        let res_dir = assets_dir.join("files").join("res");

        let temp_rms_dir = std::env::temp_dir().join(format!("modx_skh_rms_{}", std::process::id()));
        let _ = fs::remove_dir_all(&temp_rms_dir);
        let _ = fs::create_dir_all(&temp_rms_dir);

        let base_proxy = if opts.launch.proxy.trim().is_empty()
            || opts.launch.proxy.trim().eq_ignore_ascii_case("home")
            || opts.launch.proxy.trim().eq_ignore_ascii_case("direct")
        {
            ProxyConfig::direct()
        } else {
            ProxyConfig::parse(&opts.launch.proxy)?
        };
        let active_proxy = if base_proxy.is_sticky_template() {
            base_proxy.with_session_id(&random_session_id())
        } else {
            base_proxy.clone()
        };
        let active_proxy_spec = format_proxy_spec(&active_proxy);

        let ep = if !opts.launch.host.is_empty() && opts.launch.port > 0 {
            ServerEndpoint {
                id: opts.launch.server_id.clone(),
                host: opts.launch.host.clone(),
                port: opts.launch.port,
            }
        } else if !opts.launch.server_id.is_empty() {
            ServerEndpoint::from_id(&opts.launch.server_id)
        } else {
            ServerEndpoint::from_id("sv1")
        };
        let lock_target_server = !opts.launch.server_id.is_empty()
            || !opts.launch.host.is_empty()
            || !opts.launch.username.is_empty();
        let target_server_name = resolve_server_display_name(
            &opts.launch.server_id,
            &opts.launch.server_name,
            &ep.host,
            ep.port,
        );

        let world = SharedWorld::load(&res_dir);
        let bridge_cfg = SkhBridgeConfig {
            account_id: opts.launch.account_id.clone(),
            username: opts.launch.username.clone(),
            password: opts.launch.password.clone(),
            target_server_name: target_server_name.clone(),
            target_host: ep.host.clone(),
            target_port: ep.port,
            lock_target_server,
            hub_port: opts.launch.hub_port,
            base_proxy,
            privacy_mode: opts.launch.privacy_mode,
            override_map_id: opts.launch.override_map_id,
            override_zone_mode: opts.launch.override_zone_mode.clone(),
            override_zone_id: opts.launch.override_zone_id,
            coord_x: opts.launch.coord_x,
            coord_y: opts.launch.coord_y,
            title_expiry_ms: opts.launch.title_expiry_ms,
            profile: opts.launch.profile.clone(),
        };
        let mut bridge = SkhBridge::new(world, bridge_cfg, connect_io);
        let start_blackout = opts.eco_mode == EcoMode::Blackout || opts.launch.profile.black_screen_vps;
        bridge.black_screen = start_blackout;
        bridge.grid_override = Some(matches!(opts.eco_mode, EcoMode::Grid | EcoMode::Lite));

        let managed = !opts.launch.account_id.is_empty() || !opts.launch.username.is_empty();
        let (frame_w, frame_h) = compute_logical_frame_size(opts.width, opts.height, opts.zoom);
        let launch_opts = LaunchOptions {
            assets_dir: assets_dir.clone(),
            rms_dir: Some(temp_rms_dir.clone()),
            width: frame_w,
            height: frame_h,
            zoom: opts.zoom,
            server_index: None,
            host_override: if !ep.host.is_empty() { Some(ep.host.clone()) } else { None },
            port_override: if ep.port > 0 { Some(ep.port as i32) } else { None },
            proxy: if !active_proxy_spec.is_empty() { Some(active_proxy_spec) } else { None },
            username: None,
            password: None,
            is_guest: false,
            managed_mode: managed,
            eco_mode: matches!(opts.eco_mode, EcoMode::Lite | EcoMode::Grid),
            blackout: start_blackout,
            mask_credentials: opts.launch.privacy_mode,
        };

        let game = GameApp::boot(launch_opts)?;
        cs_rt::io::set_data_asset_loader(|path| {
            cs_rt::gfx::get_asset_catalog().and_then(|cat| cat.load_data_bytes(path))
        });
        let mut rms_store = RmsStore::in_dir(&temp_rms_dir);
        if let Some(shared_rms) = assets_dir.parent().map(|p| p.join("rms_cache")) {
            if shared_rms.is_dir() {
                rms_store = rms_store.with_seed_dir(shared_rms);
            }
        }
        cs_rt::gfx::set_rms_store(Rc::new(RefCell::new(rms_store)));
        nro_game::platform::Rms::saveRMSString(
            nro_game::platform::Rms::get_RMS_ResVersion(),
            cs_rt::CsStr::from("1"),
        );
        nro_game::gen::ServerListScreen::set_loadScreen(true);
        if connect_io && !opts.launch.username.is_empty() {
            nro_game::platform::ModConfig::set_OverrideLoginTimer(true);
            nro_game::gen::ServerListScreen::set_isAutoConect(false);
            nro_game::gen::ServerListScreen::set_isAutoLogin(false);
        }
        if lock_target_server {
            sync_server_list_selection(&target_server_name, &ep.host, ep.port);
        }
        apply_skh_visuals(
            &opts.launch.profile,
            start_blackout,
            Some(matches!(opts.eco_mode, EcoMode::Grid | EcoMode::Lite)),
            opts.launch.profile.fast_attack_no_anim,
        );

        let presenter = Win32DibPresenter::new();
        let title = if opts.launch.window_title.trim().is_empty() {
            if opts.launch.username.is_empty() {
                "MOD X · Auto Up SKH (Win2012 Native)".to_string()
            } else {
                format!("MODX | {} | {}", opts.launch.username, target_server_name)
            }
        } else {
            opts.launch.window_title.clone()
        };

        Ok(Self {
            game,
            bridge,
            presenter,
            window_title: title,
            start_hidden: opts.start_hidden,
            visible: !opts.start_hidden,
            eco_mode: opts.eco_mode,
            client_w: opts.width,
            client_h: opts.height,
            frame_tick: 0,
            speed_accum: 0.0,
            started_at: Instant::now(),
            temp_rms_dir,
        })
    }

    pub fn target_tick_ms(&self) -> u64 {
        if self.visible && !self.bridge.black_screen {
            let fps = self.bridge.fsm.profile.target_fps.clamp(10, 60) as u64;
            (1000 / fps).clamp(16, 100)
        } else {
            50
        }
    }

    pub fn set_visible(&mut self, visible: bool) { self.visible = visible; }
    pub fn set_measured_fps(&mut self, fps: u32) { self.bridge.measured_fps = fps; }
    pub fn toggle_hud(&mut self) { self.bridge.show_hud = !self.bridge.show_hud; }
    pub fn toggle_pause(&mut self) { self.bridge.fsm.paused = !self.bridge.fsm.paused; }
    pub fn force_store(&mut self) { self.bridge.fsm.trigger_force_store(); }
    pub fn force_sell(&mut self) { self.bridge.fsm.trigger_force_sell(); }

    pub fn try_intercept_chat_return(&mut self) -> bool {
        crate::chat_cmd::try_intercept_open_chat(&mut self.bridge)
    }

    pub fn cycle_eco(&mut self) {
        self.eco_mode = match self.eco_mode {
            EcoMode::Grid | EcoMode::Lite => EcoMode::Blackout,
            EcoMode::Blackout => EcoMode::Full,
            EcoMode::Full => EcoMode::Grid,
        };
        let blackout = self.eco_mode == EcoMode::Blackout;
        let grid_override = Some(matches!(self.eco_mode, EcoMode::Grid | EcoMode::Lite));
        self.bridge.black_screen = blackout;
        self.bridge.grid_override = grid_override;
        apply_skh_visuals(&self.bridge.fsm.profile, blackout, grid_override, self.bridge.no_attack_anim);
    }

    pub fn map_client_to_frame(&self, raw_x: i32, raw_y: i32) -> (i32, i32) {
        let (fw, fh) = self.game.frame_size();
        if self.client_w > 0 && self.client_h > 0 && (self.client_w != fw || self.client_h != fh) {
            let fx = (raw_x * fw / self.client_w).clamp(0, (fw - 1).max(0));
            let fy = (raw_y * fh / self.client_h).clamp(0, (fh - 1).max(0));
            return (fx, fy);
        }
        (raw_x, raw_y)
    }

    pub fn set_client_size(&mut self, w: i32, h: i32) {
        if w > 0 && h > 0 {
            self.client_w = w;
            self.client_h = h;
        }
    }

    pub fn handle_pointer_pressed(&mut self, x: i32, y: i32) {
        let (fx, fy) = self.map_client_to_frame(x, y);
        self.game.pointer_pressed(fx, fy);
    }

    pub fn handle_pointer_released(&mut self, x: i32, y: i32) {
        let (fx, fy) = self.map_client_to_frame(x, y);
        self.game.pointer_released(fx, fy);
    }

    pub fn handle_pointer_moved(&mut self, x: i32, y: i32, dragging: bool) {
        let (fx, fy) = self.map_client_to_frame(x, y);
        self.game.pointer_moved(fx, fy);
        if dragging {
            self.game.pointer_dragged(fx, fy);
        }
    }

    pub fn open_zone_ui(&mut self) {
        if self.bridge.st.in_world() {
            self.bridge.notify_manual_zone_ui();
            let pkt = nro_swarm::proto::tx::open_ui_zone();
            nro_game::platform::send_raw_packet(true, pkt.cmd, pkt.data);
        }
    }

    pub fn handle_mouse_wheel(&mut self, delta: i32) { self.game.mouse_wheel(delta); }
    pub fn handle_key_down(&mut self, vk: u32, is_repeat: bool, shift: bool) {
        self.game.win32_key_down(vk, is_repeat, shift);
    }
    pub fn handle_key_up(&mut self, vk: u32) { self.game.win32_key_up(vk); }
    pub fn clear_held_keys(&mut self) { self.game.clear_held_keys(); }

    pub fn handle_char(&mut self, ch: char) {
        if ch.is_control() { return; }
        let mut buf = [0u8; 4];
        self.game.text_input(ch.encode_utf8(&mut buf));
    }

    pub fn step_logic(&mut self) -> Vec<WindowCommand> {
        self.frame_tick = self.frame_tick.wrapping_add(1);
        let spd = if self.bridge.st.in_world() && !self.bridge.fsm.paused {
            self.bridge.fsm.profile.game_speed.clamp(1.0, 3.0)
        } else {
            1.0
        };
        self.speed_accum += spd;
        let sub_ticks = (self.speed_accum.floor() as u32).clamp(1, 3);
        self.speed_accum = (self.speed_accum - sub_ticks as f64).clamp(0.0, 1.0);
        for _ in 0..sub_ticks {
            if !self.game.tick() {
                return vec![WindowCommand::Quit];
            }
        }
        if !nro_game::gen::ServerListScreen::get_loadScreen() {
            let cur = nro_game::gen::GameCanvas::get_currentScreen();
            if !cur.is_null() && nro_game::gen::ServerListScreen::is_instance(&cur) {
                nro_game::gen::ServerListScreen::set_loadScreen(true);
            }
        }
        let connected = nro_game::platform::Session_ME::get_connected();
        let mut cmds = Vec::new();
        let mut main_disc = false;
        let _ = cs_rt::cs_try_run(|| {
            let (c, d) = self.bridge.tick(connected);
            cmds = c;
            main_disc = d;
        });
        if main_disc {
            self.game.reset_auto_login_for_reconnect();
        }
        cmds
    }

    pub fn render_and_copy(&mut self) -> (f64, f64) {
        let t0 = Instant::now();
        self.game.render();
        let paint_ms = t0.elapsed().as_secs_f64() * 1000.0;
        let t1 = Instant::now();
        let pres = &mut self.presenter;
        self.game.with_frame_pixels(|pixels, w, h| {
            pres.copy_from_argb32(pixels, w, h);
        });
        let dib_ms = t1.elapsed().as_secs_f64() * 1000.0;
        (paint_ms, dib_ms)
    }

    pub fn step_and_render(&mut self) {
        let _ = self.step_logic();
        let _ = self.render_and_copy();
    }

    pub fn present_to_hwnd(&self, hwnd: isize) -> bool {
        self.presenter.present_hwnd(hwnd, self.client_w, self.client_h)
    }

    pub fn present_to_hdc(&self, hdc: isize, w: i32, h: i32) -> bool {
        self.presenter.present_hdc(hdc, w, h)
    }

    pub fn shutdown(&mut self) {
        self.bridge.shutdown();
        let _ = fs::remove_dir_all(&self.temp_rms_dir);
    }
}

pub fn run_selftest(opts: &ClientCliOptions) -> Result<String, String> {
    let mut app = ClientApp::new(opts, false)?;
    for _ in 0..8 {
        app.step_and_render();
    }
    let (w, h, non_zero) = app.game.with_frame_pixels(|pixels, w, h| {
        let nz = pixels.iter().any(|&p| (p & 0x00FF_FFFF) != 0);
        (w, h, nz)
    });
    let info_len = cs_rt::io::load_data_asset_bytes("/info").map(|b| b.len()).unwrap_or(0);
    app.shutdown();
    if info_len == 0 {
        return Err("missing /info asset in DATA_ASSET_LOADER".into());
    }
    if !non_zero {
        return Err("blank framebuffer during selftest".into());
    }
    Ok(format!(
        "NRO_CLIENT_SELFTEST: PASS size={}x{} zoom={} info={}B",
        w, h, opts.zoom, info_len
    ))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_auto_skh_go_stdin_launch_payload() {
        let raw = r#"{"accountId":"acc_1","username":"u1","password":"p1","customHost":"dragon7.teamobi.com","customPort":14445,"proxy":"","ipcPort":20268,"windowTitle":"MODX | u1 | Vũ trụ 7","hidden":false,"ecoMode":"full","speed":1.0,"fps":20,"maskCred":false,"extra":{"customIpc":"1","mapId":"1","zoneMode":"fixed","zoneId":"5","titleExpiry":"123456"}}"#;
        let parsed = StdinLaunchPayload::parse_json(raw).expect("must parse Go AutoSKH launch JSON");
        assert_eq!(parsed.account_id, "acc_1");
        assert_eq!(parsed.host, "dragon7.teamobi.com");
        assert_eq!(parsed.port, 14445);
        assert_eq!(parsed.hub_port, 20268);
        assert_eq!(parsed.override_map_id, Some(1));
        assert_eq!(parsed.override_zone_mode, "fixed");
        assert_eq!(parsed.override_zone_id, 5);
        assert_eq!(parsed.title_expiry_ms, 123456);
        assert_eq!(parsed.profile.target_fps, 20);
    }
}
