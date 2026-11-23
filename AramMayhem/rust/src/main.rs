#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod data;
mod engine;
mod hotkey;
mod icon_cache;
mod lol_client;
mod ui;

use std::sync::{Arc, Mutex};

use anyhow::{Context, Result};
use eframe::egui::{IconData, Vec2, ViewportBuilder};

fn load_app_icon() -> Option<Arc<IconData>> {
    let bytes = include_bytes!("../../assets/icon-256.png");
    let img = image::load_from_memory(bytes).ok()?.to_rgba8();
    let (width, height) = img.dimensions();
    Some(Arc::new(IconData {
        rgba: img.into_raw(),
        width,
        height,
    }))
}

fn parse_initial_window_size() -> Vec2 {
    if let Ok(raw) = std::env::var("ARAM_MAYHEM_WINDOW_SIZE") {
        let mut parts = raw.split(['x', 'X']);
        if let (Some(ws), Some(hs)) = (parts.next(), parts.next()) {
            if let (Ok(w), Ok(h)) = (ws.trim().parse::<f32>(), hs.trim().parse::<f32>()) {
                return Vec2::new(w.clamp(380.0, 2560.0), h.clamp(520.0, 1600.0));
            }
        }
    }
    Vec2::new(1360.0, 840.0)
}

fn main() -> Result<()> {
    let index = Arc::new(data::load_embedded_dataset()?);
    let live_state = Arc::new(Mutex::new(lol_client::LiveMatchState::default()));

    let mut viewport = ViewportBuilder::default()
        .with_title("Aram Mayhem — PeakBuild Advisor")
        .with_inner_size(parse_initial_window_size())
        .with_min_inner_size(Vec2::new(380.0, 520.0));

    if let Some(icon) = load_app_icon() {
        viewport = viewport.with_icon(icon);
    }

    let options = eframe::NativeOptions {
        viewport,
        ..Default::default()
    };

    eframe::run_native(
        "Aram Mayhem",
        options,
        Box::new(move |cc| {
            lol_client::spawn_live_watcher(Arc::clone(&live_state), cc.egui_ctx.clone());
            Ok(Box::new(ui::AramMayhemApp::new(cc, index, live_state)))
        }),
    )
    .map_err(|err| anyhow::anyhow!("Failed to start eframe window: {err}"))
    .context("Aram Mayhem UI terminated unexpectedly")
}
