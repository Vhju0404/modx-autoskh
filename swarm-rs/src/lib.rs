//! `nro_swarm`: SSOT Auto Up Set Kích Hoạt (SKH) protocol, world/XMap, BotFsm, Shop & IPC library
//! shared 1-to-1 between headless daemon `nro-swarm.exe` and interactive 30 FPS `nro-client.exe`.

pub mod accounts;
pub mod bot;
pub mod daemon;
pub mod fresh_dns;
pub mod ipc;
pub mod proto;
pub mod proxy;
pub mod session;
pub mod session_conn;
pub mod state;
pub mod text;
pub mod world;
