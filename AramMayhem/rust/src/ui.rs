use std::collections::HashSet;
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use egui::{
    Align, Color32, ColorImage, FontData, FontDefinitions, FontFamily, Frame, Layout, Margin,
    RichText, Rounding, ScrollArea, Stroke, Vec2, ViewportCommand,
};

use crate::data::{Augment, Champion, PeakBuildIndex, Rarity};
use crate::engine::{
    compute_matching_playbooks, compute_next_augment_recommendations, filter_champions,
    search_augments, EvaluatedPlaybook,
};
use crate::hotkey::{HotkeyEvent, HotkeyManager, HotkeyPreset};
use crate::icon_cache::IconCache;
use crate::lol_client::{export_item_set_to_lol_shop, LiveMatchState, LivePhase};

const BG_CANVAS: Color32 = Color32::from_rgb(11, 15, 23);
const BG_SIDEBAR: Color32 = Color32::from_rgb(8, 12, 19);
const BG_PANEL: Color32 = Color32::from_rgb(15, 23, 42);
const BG_CARD: Color32 = Color32::from_rgb(17, 24, 39);
const BG_CARD_ACTIVE: Color32 = Color32::from_rgb(15, 28, 46);
const ACCENT: Color32 = Color32::from_rgb(56, 189, 248);
const ACCENT_SOFT: Color32 = Color32::from_rgba_premultiplied(14, 52, 74, 210);
const TEXT_MUTED: Color32 = Color32::from_rgb(148, 163, 184);
const BORDER_SUBTLE: Color32 = Color32::from_rgb(35, 47, 68);
const EMERALD: Color32 = Color32::from_rgb(52, 211, 153);
const AMBER: Color32 = Color32::from_rgb(251, 191, 36);
const ROSE: Color32 = Color32::from_rgb(251, 113, 133);
const PRISMATIC: Color32 = Color32::from_rgb(192, 132, 252);

const STANDARD_BOOT_IDS: [&str; 6] = ["3006", "3020", "3047", "3111", "3158", "3009"];
const POPULAR_CHAMP_IDS: [&str; 8] = [
    "Jayce", "Kaisa", "Jinx", "Ezreal", "Smolder", "Mel", "Lux", "Sett",
];

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum ActiveTab {
    Workspace,
    TierList,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum TierSubTab {
    Champions,
    Augments,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum NarrowSection {
    All,
    Playbooks,
    NextAugments,
}

struct ToastMsg {
    text: String,
    is_error: bool,
    expires_at: Instant,
}

pub struct AramMayhemApp {
    index: Arc<PeakBuildIndex>,
    live_state: Arc<Mutex<LiveMatchState>>,
    icons: IconCache,
    hotkey: HotkeyManager,
    logo_tex: Option<egui::TextureHandle>,

    active_tab: ActiveTab,
    tier_sub_tab: TierSubTab,
    narrow_section: NarrowSection,
    always_on_top: bool,
    in_quick_overlay: bool,
    focus_aug_search_frames: u8,

    selected_champ_id: String,
    champ_query: String,
    champ_dropdown_open: bool,

    chosen_pb_ids: [Option<u32>; 4],
    active_target_slot: usize,
    aug_query: String,
    picker_rarity: Option<Rarity>,
    next_rarity: Option<Rarity>,
    build_type_filter: String,
    pinned_playbook_key: String,

    tier_search: String,
    tier_rank_filter: String,
    tier_rarity_filter: Option<Rarity>,

    last_auto_live_champ: String,
    last_imported_shop_key: String,
    toast: Option<ToastMsg>,
    capture_path: Option<std::path::PathBuf>,
    capture_requested: bool,
    initial_scroll_offset: Option<f32>,
    started_at: Instant,
}

impl AramMayhemApp {
    pub fn new(
        cc: &eframe::CreationContext<'_>,
        index: Arc<PeakBuildIndex>,
        live_state: Arc<Mutex<LiveMatchState>>,
    ) -> Self {
        install_vietnamese_fonts(&cc.egui_ctx);
        apply_hextech_theme(&cc.egui_ctx);

        let logo_tex = load_embedded_logo_texture(&cc.egui_ctx);
        let default_champ = if index.champion("Jayce").is_some() {
            "Jayce".to_string()
        } else {
            index
                .champions
                .first()
                .map(|c| c.id.clone())
                .unwrap_or_else(|| "Aatrox".to_string())
        };

        let capture_path = std::env::var_os("ARAM_MAYHEM_CAPTURE_PATH").map(std::path::PathBuf::from);
        let hotkey = HotkeyManager::spawn(cc.egui_ctx.clone());
        let mut app = Self {
            index,
            live_state,
            icons: IconCache::new(cc.egui_ctx.clone()),
            hotkey,
            logo_tex,
            active_tab: ActiveTab::Workspace,
            tier_sub_tab: TierSubTab::Champions,
            narrow_section: NarrowSection::All,
            always_on_top: false,
            in_quick_overlay: false,
            focus_aug_search_frames: 0,
            selected_champ_id: default_champ.clone(),
            champ_query: String::new(),
            champ_dropdown_open: false,
            chosen_pb_ids: [None, None, None, None],
            active_target_slot: 0,
            aug_query: String::new(),
            picker_rarity: None,
            next_rarity: None,
            build_type_filter: "all".to_string(),
            pinned_playbook_key: String::new(),
            tier_search: String::new(),
            tier_rank_filter: "all".to_string(),
            tier_rarity_filter: None,
            last_auto_live_champ: String::new(),
            last_imported_shop_key: String::new(),
            toast: None,
            capture_path: capture_path.clone(),
            capture_requested: false,
            initial_scroll_offset: None,
            started_at: Instant::now(),
        };

        if capture_path.is_some() {
            match std::env::var("ARAM_MAYHEM_CAPTURE_MODE").ok().as_deref() {
                Some("workspace_scrolled") => {
                    app.initial_scroll_offset = Some(460.0);
                }
                Some("workspace_locked") => {
                    let hits = search_augments(
                        &app.index,
                        "de quy vo han",
                        None,
                        Some(&default_champ),
                        &HashSet::new(),
                    );
                    if let Some(first) = hits.first() {
                        app.lock_augment(first.augment.pb_id);
                    }
                }
                Some("overlay_440") => {
                    let hits = search_augments(
                        &app.index,
                        "de quy vo han",
                        None,
                        Some(&default_champ),
                        &HashSet::new(),
                    );
                    if let Some(first) = hits.first() {
                        app.lock_augment(first.augment.pb_id);
                    }
                    app.in_quick_overlay = true;
                }
                Some("tier_champs") => {
                    app.active_tab = ActiveTab::TierList;
                    app.tier_sub_tab = TierSubTab::Champions;
                }
                Some("tier_augs") => {
                    app.active_tab = ActiveTab::TierList;
                    app.tier_sub_tab = TierSubTab::Augments;
                }
                _ => {}
            }
        }

        app
    }

    fn set_toast(&mut self, text: impl Into<String>, is_error: bool) {
        self.toast = Some(ToastMsg {
            text: text.into(),
            is_error,
            expires_at: Instant::now() + Duration::from_secs(3),
        });
    }

    fn next_open_slot(&self) -> usize {
        self.chosen_pb_ids
            .iter()
            .position(Option::is_none)
            .unwrap_or(3)
    }

    fn locked_pb_ids(&self) -> Vec<u32> {
        self.chosen_pb_ids.iter().flatten().copied().collect()
    }

    fn select_champion(&mut self, champ_id: &str) {
        if self.index.champion(champ_id).is_none() {
            return;
        }
        if self.selected_champ_id != champ_id {
            self.selected_champ_id = champ_id.to_string();
            self.chosen_pb_ids = [None, None, None, None];
            self.active_target_slot = 0;
            self.build_type_filter = "all".to_string();
            self.pinned_playbook_key.clear();
            self.aug_query.clear();
        }
        self.champ_dropdown_open = false;
        self.champ_query.clear();
    }

    fn lock_augment(&mut self, pb_id: u32) {
        if self.index.augment(pb_id).is_none() {
            return;
        }
        if let Some(existing_slot) = self.chosen_pb_ids.iter().position(|x| *x == Some(pb_id)) {
            self.active_target_slot = existing_slot;
            return;
        }
        let target = if self.chosen_pb_ids[self.active_target_slot].is_none() {
            self.active_target_slot
        } else {
            self.next_open_slot()
        };
        self.chosen_pb_ids[target] = Some(pb_id);
        self.active_target_slot = self.next_open_slot();
        self.pinned_playbook_key.clear();
        self.aug_query.clear();
    }

    fn clear_slot(&mut self, slot: usize) {
        if slot < 4 {
            self.chosen_pb_ids[slot] = None;
            self.active_target_slot = slot;
            self.pinned_playbook_key.clear();
        }
    }

    fn reset_match(&mut self) {
        self.chosen_pb_ids = [None, None, None, None];
        self.active_target_slot = 0;
        self.build_type_filter = "all".to_string();
        self.pinned_playbook_key.clear();
        self.picker_rarity = None;
        self.next_rarity = None;
        self.aug_query.clear();
        self.set_toast("Đã đặt lại bảng Lõi cho trận mới!", false);
    }

    fn sync_from_live_lol(&mut self, live: &LiveMatchState) {
        if !live.connected {
            if live.phase == LivePhase::Idle {
                self.last_auto_live_champ.clear();
            }
            return;
        }
        let resolved_id = live
            .champion_num_id
            .and_then(|num| self.index.champion_by_num(num))
            .or_else(|| {
                live.champ_raw_key
                    .as_deref()
                    .and_then(|raw| self.index.resolve_champion(raw))
            })
            .map(|c| c.id.clone());

        if let Some(cid) = resolved_id {
            if cid != self.last_auto_live_champ {
                self.last_auto_live_champ = cid.clone();
                if self.selected_champ_id != cid {
                    self.select_champion(&cid);
                }
            }
        }

        // Auto-sync the active PeakBuild item set once whenever champion or playbook changes while connected
        let locked = self.locked_pb_ids();
        let matched = compute_matching_playbooks(
            &self.index,
            &self.selected_champ_id,
            &locked,
            Some(&self.build_type_filter),
        );
        let active_key = matched
            .plans
            .iter()
            .find(|p| {
                !self.pinned_playbook_key.is_empty() && p.playbook.key == self.pinned_playbook_key
            })
            .or_else(|| matched.plans.first())
            .map(|p| format!("{}|{}", self.selected_champ_id, p.playbook.key));

        if let Some(key) = active_key {
            if key != self.last_imported_shop_key {
                self.export_active_playbook_to_shop(false);
            }
        }
    }

    fn export_active_playbook_to_shop(&mut self, notify_user: bool) {
        let Some(champ) = self.index.champion(&self.selected_champ_id) else {
            return;
        };
        let locked = self.locked_pb_ids();
        let matched = compute_matching_playbooks(
            &self.index,
            &self.selected_champ_id,
            &locked,
            Some(&self.build_type_filter),
        );
        let active_plan = matched
            .plans
            .iter()
            .find(|p| {
                !self.pinned_playbook_key.is_empty() && p.playbook.key == self.pinned_playbook_key
            })
            .or_else(|| matched.plans.first());

        let Some(ev) = active_plan else {
            if notify_user {
                self.set_toast("Chưa có giáo án PeakBuild để nạp vào Shop.", true);
            }
            return;
        };

        let bt_label = self.index.build_type_label(&ev.playbook.build_type);
        let title = format!("Aram Mayhem: {} ({bt_label})", champ.name_vi);
        let blocks = vec![
            (
                format!("Bộ Trang Bị Chuẩn ({bt_label} • 26.{})", ev.playbook.patch_num),
                ev.playbook.item_ids.clone(),
            ),
            (
                "Giày Phổ Biến ARAM".to_string(),
                STANDARD_BOOT_IDS.iter().map(|s| (*s).to_string()).collect(),
            ),
        ];

        let shop_key = format!("{}|{}", champ.id, ev.playbook.key);
        match export_item_set_to_lol_shop(&champ.id, &title, &blocks) {
            Ok(_) => {
                self.last_imported_shop_key = shop_key;
                if notify_user {
                    self.set_toast(
                        format!("Đã nạp đồ {} ({bt_label}) vào Shop LMHT!", champ.name_vi),
                        false,
                    );
                }
            }
            Err(err) => {
                if !notify_user {
                    self.last_imported_shop_key = shop_key;
                } else {
                    self.set_toast(format!("{err}"), true);
                }
            }
        }
    }

    fn toggle_always_on_top(&mut self, ctx: &egui::Context) {
        self.always_on_top = !self.always_on_top;
        let level = if self.always_on_top {
            egui::WindowLevel::AlwaysOnTop
        } else {
            egui::WindowLevel::Normal
        };
        ctx.send_viewport_cmd(ViewportCommand::WindowLevel(level));
    }

    fn draw_topbar(&mut self, ui: &mut egui::Ui, ctx: &egui::Context, live: &LiveMatchState) {
        let (dot_col, status_text, _) = live_status_badge(live);
        ui.vertical(|ui| {
            let row_w = ui.available_width();
            ui.allocate_ui_with_layout(
                Vec2::new(row_w, 24.0),
                Layout::right_to_left(Align::Center),
                |ui| {
                    let pin_label = if self.always_on_top { "Bỏ ghim" } else { "Ghim" };
                    let pin_btn = egui::Button::new(
                        RichText::new(pin_label)
                            .size(10.5)
                            .strong()
                            .color(if self.always_on_top { ACCENT } else { TEXT_MUTED }),
                    )
                    .fill(if self.always_on_top { ACCENT_SOFT } else { BG_CARD })
                    .stroke(Stroke::new(
                        1.0_f32,
                        if self.always_on_top { ACCENT } else { BORDER_SUBTLE },
                    ))
                    .rounding(Rounding::same(6.0));
                    if ui.add(pin_btn).clicked() {
                        self.toggle_always_on_top(ctx);
                    }
                    draw_colored_pill(ui, &status_text, dot_col);

                    ui.with_layout(Layout::left_to_right(Align::Center), |ui| {
                        if let Some(tex) = &self.logo_tex {
                            ui.image((tex.id(), Vec2::new(22.0, 22.0)));
                        }
                        ui.label(
                            RichText::new("ARAM")
                                .size(13.0)
                                .strong()
                                .color(Color32::WHITE),
                        );
                        ui.label(RichText::new("MAYHEM").size(13.0).strong().color(ACCENT));
                    });
                },
            );

            ui.add_space(6.0);
            ui.horizontal_wrapped(|ui| {
                for (tab, label) in [
                    (ActiveTab::Workspace, "Lối Đánh & Lõi"),
                    (ActiveTab::TierList, "Bảng Xếp Hạng"),
                ] {
                    if draw_filter_chip(ui, label, self.active_tab == tab) {
                        self.active_tab = tab;
                    }
                }
                let shop_btn = egui::Button::new(
                    RichText::new("Nạp Shop")
                        .size(10.5)
                        .strong()
                        .color(Color32::from_rgb(125, 211, 252)),
                )
                .fill(ACCENT_SOFT)
                .stroke(Stroke::new(1.0_f32, ACCENT))
                .rounding(Rounding::same(6.0));
                if ui.add(shop_btn).clicked() {
                    self.export_active_playbook_to_shop(true);
                }
                let reset_btn = egui::Button::new(
                    RichText::new("Trận mới")
                        .size(10.5)
                        .strong()
                        .color(Color32::from_rgb(203, 213, 225)),
                )
                .fill(BG_CARD)
                .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
                .rounding(Rounding::same(6.0));
                if ui.add(reset_btn).clicked() {
                    self.reset_match();
                }

                let active_hk = self.hotkey.active_preset();
                let hk_text = active_hk.map_or("Phím tắt: Lỗi", HotkeyPreset::label);
                let hk_chip = egui::Button::new(
                    RichText::new(hk_text)
                        .size(10.0)
                        .strong()
                        .color(ACCENT),
                )
                .fill(BG_CARD)
                .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
                .rounding(Rounding::same(6.0));
                if ui
                    .add(hk_chip)
                    .on_hover_text("Nhấn phím tắt này ngay trong game để bật/tắt bảng gợi ý nhanh (bấm để đổi phím)")
                    .clicked()
                {
                    let next = active_hk.unwrap_or(HotkeyPreset::AltSpace).next();
                    self.hotkey.set_preset(next);
                    self.set_toast(format!("Đã đổi phím bật nhanh sang {}", next.label()), false);
                }

                if self.in_quick_overlay {
                    let expand_btn = egui::Button::new(
                        RichText::new("Mở rộng")
                            .size(10.0)
                            .strong()
                            .color(Color32::from_rgb(203, 213, 225)),
                    )
                    .fill(BG_CARD)
                    .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
                    .rounding(Rounding::same(6.0));
                    if ui.add(expand_btn).clicked() {
                        self.in_quick_overlay = false;
                        self.hotkey.trigger_restore_normal(self.always_on_top);
                    }

                    let hide_btn = egui::Button::new(
                        RichText::new("Ẩn (Esc)")
                            .size(10.0)
                            .strong()
                            .color(AMBER),
                    )
                    .fill(Color32::from_rgba_premultiplied(50, 35, 10, 200))
                    .stroke(Stroke::new(1.0_f32, AMBER))
                    .rounding(Rounding::same(6.0));
                    if ui.add(hide_btn).clicked() {
                        self.in_quick_overlay = false;
                        self.hotkey.trigger_dismiss_overlay();
                    }
                }
            });
        });
    }

    fn draw_sidebar(&mut self, ui: &mut egui::Ui, ctx: &egui::Context, live: &LiveMatchState) {
        let min_content_h = ui.available_height();
        ScrollArea::vertical()
            .id_salt("sidebar_scroll")
            .auto_shrink([false, false])
            .show(ui, |ui| {
                let inner_w = (ui.available_width() - 4.0).max(160.0);
                ui.set_width(inner_w);
                ui.add_space(4.0);
                ui.horizontal(|ui| {
                    if let Some(tex) = &self.logo_tex {
                        ui.image((tex.id(), Vec2::new(34.0, 34.0)));
                    }
                    ui.vertical(|ui| {
                        ui.horizontal(|ui| {
                            ui.label(
                                RichText::new("ARAM")
                                    .size(15.0)
                                    .strong()
                                    .color(Color32::WHITE),
                            );
                            ui.label(RichText::new("MAYHEM").size(15.0).strong().color(ACCENT));
                        });
                        ui.label(
                            RichText::new(format!(
                                "PeakBuild {} • {}",
                                self.index.meta.peakbuild_patch, self.index.meta.dd_version
                            ))
                            .size(10.5)
                            .color(TEXT_MUTED),
                        );
                    });
                });

                ui.add_space(12.0);
                ui.separator();
                ui.add_space(8.0);

                for (tab, label) in [
                    (ActiveTab::Workspace, "Lối Đánh & Lõi"),
                    (ActiveTab::TierList, "Bảng Xếp Hạng"),
                ] {
                    let active = self.active_tab == tab;
                    let fill = if active { ACCENT_SOFT } else { Color32::TRANSPARENT };
                    let stroke = if active {
                        Stroke::new(1.0_f32, ACCENT)
                    } else {
                        Stroke::NONE
                    };
                    let text_col = if active {
                        Color32::from_rgb(125, 211, 252)
                    } else {
                        TEXT_MUTED
                    };
                    let btn =
                        egui::Button::new(RichText::new(label).size(13.0).strong().color(text_col))
                            .fill(fill)
                            .stroke(stroke)
                            .rounding(Rounding::same(8.0))
                            .min_size(Vec2::new(inner_w, 34.0));
                    if ui.add(btn).clicked() {
                        self.active_tab = tab;
                    }
                    ui.add_space(4.0);
                }

                ui.add_space(8.0);
                let pin_label = if self.always_on_top {
                    "Bỏ ghim nổi trên cùng"
                } else {
                    "Ghim nổi trên cùng"
                };
                let pin_btn = egui::Button::new(
                    RichText::new(pin_label)
                        .size(11.5)
                        .strong()
                        .color(if self.always_on_top { ACCENT } else { TEXT_MUTED }),
                )
                .fill(if self.always_on_top { ACCENT_SOFT } else { BG_CARD })
                .stroke(Stroke::new(
                    1.0_f32,
                    if self.always_on_top { ACCENT } else { BORDER_SUBTLE },
                ))
                .rounding(Rounding::same(8.0))
                .min_size(Vec2::new(inner_w, 30.0));
                if ui.add(pin_btn).clicked() {
                    self.toggle_always_on_top(ctx);
                }

                ui.add_space(8.0);
                let active_hk = self.hotkey.active_preset();
                Frame::none()
                    .fill(BG_CARD)
                    .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
                    .rounding(Rounding::same(10.0))
                    .inner_margin(Margin::same(9.0))
                    .show(ui, |ui| {
                        ui.set_width((inner_w - 18.0).max(120.0));
                        ui.horizontal(|ui| {
                            ui.label(
                                RichText::new("Phím bật trên game")
                                    .size(10.5)
                                    .strong()
                                    .color(TEXT_MUTED),
                            );
                        });
                        if let Some(p) = active_hk {
                            ui.label(
                                RichText::new(format!("Đang bật: {} • Esc để ẩn", p.label()))
                                    .size(10.5)
                                    .strong()
                                    .color(ACCENT),
                            );
                        } else {
                            ui.label(
                                RichText::new("Chưa gán được phím tắt")
                                    .size(10.0)
                                    .color(AMBER),
                            );
                        }
                        ui.add_space(4.0);
                        ui.horizontal_wrapped(|ui| {
                            for preset in HotkeyPreset::ALL {
                                if draw_filter_chip(ui, preset.label(), active_hk == Some(preset)) {
                                    self.hotkey.set_preset(preset);
                                    self.set_toast(
                                        format!("Đã gán phím bật nhanh: {}", preset.label()),
                                        false,
                                    );
                                }
                            }
                        });
                        ui.add_space(6.0);
                        let quick_btn = egui::Button::new(
                            RichText::new("Thu gọn trên game (440px)")
                                .size(11.0)
                                .strong()
                                .color(Color32::from_rgb(125, 211, 252)),
                        )
                        .fill(ACCENT_SOFT)
                        .stroke(Stroke::new(1.0_f32, ACCENT))
                        .rounding(Rounding::same(7.0))
                        .min_size(Vec2::new((inner_w - 18.0).max(120.0), 26.0));
                        if ui.add(quick_btn).clicked() {
                            self.in_quick_overlay = true;
                            self.focus_aug_search_frames = 3;
                            self.hotkey.trigger_open_overlay();
                        }
                    });

                let estimated_used = 365.0;
                let estimated_bottom = 152.0;
                let spacer = (min_content_h - estimated_used - estimated_bottom).max(12.0);
                ui.add_space(spacer);

                Frame::none()
                    .fill(BG_CARD)
                    .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
                    .rounding(Rounding::same(10.0))
                    .inner_margin(Margin::same(10.0))
                    .show(ui, |ui| {
                        ui.set_width((inner_w - 20.0).max(120.0));
                        let (dot_col, status_text, sub_text) = live_status_badge(live);
                        ui.horizontal(|ui| {
                            let (rect, _) =
                                ui.allocate_exact_size(Vec2::new(8.0, 8.0), egui::Sense::hover());
                            ui.painter().circle_filled(rect.center(), 4.0, dot_col);
                            ui.label(
                                RichText::new(status_text)
                                    .size(11.5)
                                    .strong()
                                    .color(dot_col),
                            );
                        });
                        ui.add(
                            egui::Label::new(
                                RichText::new(sub_text).size(10.0).color(TEXT_MUTED),
                            )
                            .wrap(),
                        );
                    });

                ui.add_space(8.0);
                let shop_btn = egui::Button::new(
                    RichText::new("Nạp đồ vào Shop LMHT")
                        .size(12.0)
                        .strong()
                        .color(Color32::from_rgb(125, 211, 252)),
                )
                .fill(ACCENT_SOFT)
                .stroke(Stroke::new(1.0_f32, ACCENT))
                .rounding(Rounding::same(8.0))
                .min_size(Vec2::new(inner_w, 34.0));
                if ui.add(shop_btn).clicked() {
                    self.export_active_playbook_to_shop(true);
                }

                ui.add_space(6.0);
                let reset_btn = egui::Button::new(
                    RichText::new("Trận mới (Xóa Lõi)")
                        .size(12.0)
                        .strong()
                        .color(Color32::from_rgb(203, 213, 225)),
                )
                .fill(BG_CARD)
                .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
                .rounding(Rounding::same(8.0))
                .min_size(Vec2::new(inner_w, 32.0));
                if ui.add(reset_btn).clicked() {
                    self.reset_match();
                }
            });
    }

    fn draw_workspace(&mut self, ui: &mut egui::Ui, live: &LiveMatchState) {
        let mut scroll = ScrollArea::vertical()
            .id_salt("workspace_main_scroll")
            .auto_shrink([false, false]);
        if let Some(off) = self.initial_scroll_offset.take() {
            scroll = scroll.vertical_scroll_offset(off);
        }
        scroll.show(ui, |ui| {
            let usable_w = (ui.available_width() - 12.0).max(320.0);
            if usable_w >= 860.0 {
                let gap = 12.0;
                let left_w = ((usable_w - gap) * 0.40).floor();
                let right_w = (usable_w - gap - left_w).max(320.0);
                ui.horizontal_top(|ui| {
                    ui.spacing_mut().item_spacing.x = gap;
                    ui.allocate_ui_with_layout(
                        Vec2::new(left_w, 0.0),
                        Layout::top_down(Align::Min),
                        |ui| {
                            ui.set_width(left_w);
                            ui.set_max_width(left_w);
                            self.draw_champion_panel(ui, live, left_w);
                        },
                    );
                    ui.allocate_ui_with_layout(
                        Vec2::new(right_w, 0.0),
                        Layout::top_down(Align::Min),
                        |ui| {
                            ui.set_width(right_w);
                            ui.set_max_width(right_w);
                            self.draw_augment_picker_panel(ui, right_w);
                        },
                    );
                });
            } else {
                ui.allocate_ui_with_layout(
                    Vec2::new(usable_w, 0.0),
                    Layout::top_down(Align::Min),
                    |ui| {
                        ui.set_width(usable_w);
                        ui.set_max_width(usable_w);
                        self.draw_champion_panel(ui, live, usable_w);
                    },
                );
                ui.add_space(10.0);
                ui.allocate_ui_with_layout(
                    Vec2::new(usable_w, 0.0),
                    Layout::top_down(Align::Min),
                    |ui| {
                        ui.set_width(usable_w);
                        ui.set_max_width(usable_w);
                        self.draw_augment_picker_panel(ui, usable_w);
                    },
                );
            }

            ui.add_space(12.0);

            if usable_w >= 900.0 {
                let gap = 12.0;
                let left_w = ((usable_w - gap) * 0.57).floor();
                let right_w = (usable_w - gap - left_w).max(340.0);
                ui.horizontal_top(|ui| {
                    ui.spacing_mut().item_spacing.x = gap;
                    ui.allocate_ui_with_layout(
                        Vec2::new(left_w, 0.0),
                        Layout::top_down(Align::Min),
                        |ui| {
                            ui.set_width(left_w);
                            ui.set_max_width(left_w);
                            self.draw_playbooks_panel(ui, live, left_w);
                        },
                    );
                    ui.allocate_ui_with_layout(
                        Vec2::new(right_w, 0.0),
                        Layout::top_down(Align::Min),
                        |ui| {
                            ui.set_width(right_w);
                            ui.set_max_width(right_w);
                            self.draw_next_augments_panel(ui, right_w);
                        },
                    );
                });
            } else {
                ui.horizontal_wrapped(|ui| {
                    for (sec, label) in [
                        (NarrowSection::All, "Hiển thị cả 2"),
                        (NarrowSection::Playbooks, "Lối Đánh"),
                        (NarrowSection::NextAugments, "Đề Xuất Lõi"),
                    ] {
                        if draw_filter_chip(ui, label, self.narrow_section == sec) {
                            self.narrow_section = sec;
                        }
                    }
                });
                ui.add_space(8.0);

                if matches!(
                    self.narrow_section,
                    NarrowSection::All | NarrowSection::Playbooks
                ) {
                    ui.allocate_ui_with_layout(
                        Vec2::new(usable_w, 0.0),
                        Layout::top_down(Align::Min),
                        |ui| {
                            ui.set_width(usable_w);
                            ui.set_max_width(usable_w);
                            self.draw_playbooks_panel(ui, live, usable_w);
                        },
                    );
                    ui.add_space(12.0);
                }

                if matches!(
                    self.narrow_section,
                    NarrowSection::All | NarrowSection::NextAugments
                ) {
                    ui.allocate_ui_with_layout(
                        Vec2::new(usable_w, 0.0),
                        Layout::top_down(Align::Min),
                        |ui| {
                            ui.set_width(usable_w);
                            ui.set_max_width(usable_w);
                            self.draw_next_augments_panel(ui, usable_w);
                        },
                    );
                }
            }

            ui.add_space(12.0);
        });
    }

    fn draw_champion_panel(&mut self, ui: &mut egui::Ui, live: &LiveMatchState, panel_w: f32) {
        let Some(champ) = self.index.champion(&self.selected_champ_id).cloned() else {
            return;
        };
        let plans_count = self.index.champ_plans(&champ.id).len();
        let inner_w = (panel_w - 28.0).max(200.0);

        Frame::none()
            .fill(BG_PANEL)
            .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
            .rounding(Rounding::same(12.0))
            .inner_margin(Margin::same(14.0))
            .show(ui, |ui| {
                ui.set_width(inner_w);
                ui.set_max_width(inner_w);

                if inner_w >= 380.0 {
                    ui.allocate_ui_with_layout(
                        Vec2::new(inner_w, 26.0),
                        Layout::right_to_left(Align::Center),
                        |ui| {
                            if !self.champ_query.is_empty() && ui.small_button("X").clicked() {
                                self.champ_query.clear();
                                self.champ_dropdown_open = false;
                            }
                            let search_w = (inner_w - 170.0).clamp(130.0, 220.0);
                            let resp = ui.add(
                                egui::TextEdit::singleline(&mut self.champ_query)
                                    .desired_width(search_w)
                                    .hint_text("Tìm tướng (Jayce, Kaisa, Vi...)"),
                            );
                            if resp.changed() || resp.gained_focus() {
                                self.champ_dropdown_open = true;
                            }
                            if resp.lost_focus() && ui.input(|i| i.key_pressed(egui::Key::Enter)) {
                                let hits = filter_champions(&self.index, &self.champ_query);
                                if let Some(first) = hits.first() {
                                    let cid = first.id.clone();
                                    self.select_champion(&cid);
                                }
                            }
                            ui.with_layout(Layout::left_to_right(Align::Center), |ui| {
                                ui.label(
                                    RichText::new("1. TƯỚNG CỦA BẠN")
                                        .size(12.0)
                                        .strong()
                                        .color(ACCENT),
                                );
                            });
                        },
                    );
                } else {
                    ui.label(
                        RichText::new("1. TƯỚNG CỦA BẠN")
                            .size(12.0)
                            .strong()
                            .color(ACCENT),
                    );
                    ui.add_space(4.0);
                    ui.horizontal(|ui| {
                        let search_w = (inner_w - 28.0).max(150.0);
                        let resp = ui.add(
                            egui::TextEdit::singleline(&mut self.champ_query)
                                .desired_width(search_w)
                                .hint_text("Tìm tướng (Jayce, Kaisa, Vi...)"),
                        );
                        if resp.changed() || resp.gained_focus() {
                            self.champ_dropdown_open = true;
                        }
                        if resp.lost_focus() && ui.input(|i| i.key_pressed(egui::Key::Enter)) {
                            let hits = filter_champions(&self.index, &self.champ_query);
                            if let Some(first) = hits.first() {
                                let cid = first.id.clone();
                                self.select_champion(&cid);
                            }
                        }
                        if !self.champ_query.is_empty() && ui.small_button("X").clicked() {
                            self.champ_query.clear();
                            self.champ_dropdown_open = false;
                        }
                    });
                }

                if self.champ_dropdown_open {
                    let matches: Vec<Champion> = filter_champions(&self.index, &self.champ_query)
                        .into_iter()
                        .take(8)
                        .cloned()
                        .collect();
                    if !matches.is_empty() {
                        let dd_w = (inner_w - 12.0).max(160.0);
                        Frame::none()
                            .fill(BG_CARD)
                            .stroke(Stroke::new(1.0_f32, ACCENT))
                            .rounding(Rounding::same(8.0))
                            .inner_margin(Margin::same(6.0))
                            .show(ui, |ui| {
                                ui.set_width(dd_w);
                                ui.set_max_width(dd_w);
                                ui.horizontal_wrapped(|ui| {
                                    for mc in &matches {
                                        let label = format!("{} [{}]", mc.name_vi, mc.tier);
                                        if ui
                                            .add(
                                                egui::Button::new(
                                                    RichText::new(label).size(11.0).strong(),
                                                )
                                                .fill(BG_PANEL)
                                                .rounding(Rounding::same(6.0)),
                                            )
                                            .clicked()
                                        {
                                            self.select_champion(&mc.id);
                                        }
                                    }
                                });
                                if ui.small_button("Đóng danh sách").clicked() {
                                    self.champ_dropdown_open = false;
                                }
                            });
                    }
                }

                ui.add_space(8.0);

                let card_w = (inner_w - 20.0).max(170.0);
                Frame::none()
                    .fill(BG_CARD)
                    .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
                    .rounding(Rounding::same(10.0))
                    .inner_margin(Margin::same(10.0))
                    .show(ui, |ui| {
                        ui.set_width(card_w);
                        ui.set_max_width(card_w);
                        let gap = 8.0;
                        let text_w = (card_w - 52.0 - gap).max(110.0);
                        ui.horizontal_top(|ui| {
                            ui.spacing_mut().item_spacing.x = gap;
                            let icon_url = format!(
                                "https://ddragon.leagueoflegends.com/cdn/{}/img/champion/{}.png",
                                self.index.meta.dd_version, champ.id
                            );
                            draw_icon_box(
                                ui,
                                &mut self.icons,
                                &format!("champ_{}", champ.id),
                                &icon_url,
                                None,
                                Vec2::splat(52.0),
                                &champ.name_vi,
                            );
                            ui.allocate_ui_with_layout(
                                Vec2::new(text_w, 0.0),
                                Layout::top_down(Align::Min),
                                |ui| {
                                    ui.set_width(text_w);
                                    ui.set_max_width(text_w);
                                    ui.horizontal_wrapped(|ui| {
                                        ui.label(
                                            RichText::new(&champ.name_vi)
                                                .size(16.0)
                                                .strong()
                                                .color(Color32::WHITE),
                                        );
                                        draw_tier_pill(ui, &champ.tier);
                                        if live.connected && live.phase == LivePhase::InGame {
                                            draw_colored_pill(
                                                ui,
                                                &format!(
                                                    "Lv{} • {}g",
                                                    live.level, live.current_gold as u32
                                                ),
                                                EMERALD,
                                            );
                                        }
                                    });
                                    ui.add(
                                        egui::Label::new(
                                            RichText::new(&champ.title_vi)
                                                .size(11.0)
                                                .color(TEXT_MUTED),
                                        )
                                        .wrap(),
                                    );
                                    ui.add(
                                        egui::Label::new(
                                            RichText::new(format!(
                                                "Tỉ lệ chọn: {:.1}% • {} giáo án PeakBuild",
                                                champ.pick_rate, plans_count
                                            ))
                                            .size(10.5)
                                            .color(TEXT_MUTED),
                                        )
                                        .wrap(),
                                    );
                                },
                            );
                        });
                    });

                ui.add_space(8.0);
                ui.horizontal_wrapped(|ui| {
                    for pid in POPULAR_CHAMP_IDS {
                        let Some(pc) = self.index.champion(pid) else {
                            continue;
                        };
                        let active = pc.id == champ.id;
                        let btn = egui::Button::new(
                            RichText::new(&pc.name_vi)
                                .size(10.5)
                                .strong()
                                .color(if active { ACCENT } else { TEXT_MUTED }),
                        )
                        .fill(if active { ACCENT_SOFT } else { BG_CARD })
                        .stroke(Stroke::new(
                            1.0_f32,
                            if active { ACCENT } else { BORDER_SUBTLE },
                        ))
                        .rounding(Rounding::same(6.0));
                        if ui.add(btn).clicked() {
                            self.select_champion(pid);
                        }
                    }
                });
            });
    }

    fn draw_augment_picker_panel(&mut self, ui: &mut egui::Ui, panel_w: f32) {
        let levels = [3, 7, 11, 15];
        let mut clicked_clear: Option<usize> = None;
        let mut clicked_target: Option<usize> = None;
        let mut clicked_lock: Option<u32> = None;
        let inner_w = (panel_w - 28.0).max(200.0);

        Frame::none()
            .fill(BG_PANEL)
            .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
            .rounding(Rounding::same(12.0))
            .inner_margin(Margin::same(14.0))
            .show(ui, |ui| {
                ui.set_width(inner_w);
                ui.set_max_width(inner_w);

                ui.horizontal_wrapped(|ui| {
                    ui.label(
                        RichText::new("2. CHỌN LÕI ĐÃ LẤY (LÕI 1 -> 4)")
                            .size(12.0)
                            .strong()
                            .color(PRISMATIC),
                    );
                    draw_colored_pill(
                        ui,
                        &format!("Đang chọn: Lõi {}", self.active_target_slot + 1),
                        ACCENT,
                    );
                });

                ui.add_space(8.0);

                let slot_cols: usize = if inner_w >= 540.0 { 4 } else { 2 };
                let slot_gap = 8.0;
                let slot_w =
                    ((inner_w - (slot_cols as f32 - 1.0) * slot_gap) / slot_cols as f32).floor();
                let indices = [0usize, 1, 2, 3];

                for row in indices.chunks(slot_cols) {
                    ui.horizontal_top(|ui| {
                        ui.spacing_mut().item_spacing.x = slot_gap;
                        for &idx in row {
                            ui.allocate_ui_with_layout(
                                Vec2::new(slot_w, 0.0),
                                Layout::top_down(Align::Min),
                                |ui| {
                                    ui.set_width(slot_w);
                                    ui.set_max_width(slot_w);
                                    let is_target = idx == self.active_target_slot;
                                    let maybe_aug = self.chosen_pb_ids[idx]
                                        .and_then(|id| self.index.augment(id));

                                    if let Some(aug) = maybe_aug {
                                        let rcol = rarity_color(aug.rarity);
                                        let slot_inner_w = (slot_w - 14.0).max(100.0);
                                        Frame::none()
                                            .fill(BG_CARD)
                                            .stroke(Stroke::new(
                                                if is_target { 1.6_f32 } else { 1.0_f32 },
                                                rcol,
                                            ))
                                            .rounding(Rounding::same(8.0))
                                            .inner_margin(Margin::same(7.0))
                                            .show(ui, |ui| {
                                                ui.set_width(slot_inner_w);
                                                ui.set_max_width(slot_inner_w);
                                                ui.allocate_ui_with_layout(
                                                    Vec2::new(slot_inner_w, 30.0),
                                                    Layout::right_to_left(Align::Center),
                                                    |ui| {
                                                        if ui
                                                            .add(
                                                                egui::Button::new(
                                                                    RichText::new("x")
                                                                        .size(11.0)
                                                                        .strong()
                                                                        .color(ROSE),
                                                                )
                                                                .frame(false),
                                                            )
                                                            .on_hover_text("Xóa lõi khỏi ô này")
                                                            .clicked()
                                                        {
                                                            clicked_clear = Some(idx);
                                                        }

                                                        ui.with_layout(
                                                            Layout::left_to_right(Align::Center),
                                                            |ui| {
                                                                draw_icon_box(
                                                                    ui,
                                                                    &mut self.icons,
                                                                    &format!("aug_{}", aug.pb_id),
                                                                    &aug.icon_url,
                                                                    None,
                                                                    Vec2::splat(24.0),
                                                                    &aug.name_vi,
                                                                );
                                                                ui.vertical(|ui| {
                                                                    if ui
                                                                        .add(
                                                                            egui::Label::new(
                                                                                RichText::new(
                                                                                    &aug.name_vi,
                                                                                )
                                                                                .size(10.5)
                                                                                .strong()
                                                                                .color(Color32::WHITE),
                                                                            )
                                                                            .truncate()
                                                                            .sense(egui::Sense::click()),
                                                                        )
                                                                        .on_hover_text(&aug.desc_vi)
                                                                        .clicked()
                                                                    {
                                                                        clicked_target = Some(idx);
                                                                    }
                                                                    ui.label(
                                                                        RichText::new(format!(
                                                                            "Lõi {} • {}",
                                                                            idx + 1,
                                                                            aug.rarity.label_vi()
                                                                        ))
                                                                        .size(9.5)
                                                                        .color(rcol),
                                                                    );
                                                                });
                                                            },
                                                        );
                                                    },
                                                );
                                            });
                                    } else {
                                        let stroke_col =
                                            if is_target { ACCENT } else { BORDER_SUBTLE };
                                        let btn = egui::Button::new(
                                            RichText::new(format!(
                                                "+ Lõi {} (Lv{})",
                                                idx + 1,
                                                levels[idx]
                                            ))
                                            .size(11.0)
                                            .strong()
                                            .color(if is_target { ACCENT } else { TEXT_MUTED }),
                                        )
                                        .fill(if is_target { ACCENT_SOFT } else { BG_CARD })
                                        .stroke(Stroke::new(1.0_f32, stroke_col))
                                        .rounding(Rounding::same(8.0))
                                        .min_size(Vec2::new(slot_w, 44.0));
                                        if ui.add(btn).clicked() {
                                            clicked_target = Some(idx);
                                        }
                                    }
                                },
                            );
                        }
                    });
                    ui.add_space(6.0);
                }

                ui.add_space(2.0);
                let picker_inner_w = (inner_w - 20.0).max(170.0);

                Frame::none()
                    .fill(BG_CANVAS)
                    .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
                    .rounding(Rounding::same(10.0))
                    .inner_margin(Margin::same(10.0))
                    .show(ui, |ui| {
                        ui.set_width(picker_inner_w);
                        ui.set_max_width(picker_inner_w);

                        let exclude: HashSet<u32> =
                            self.chosen_pb_ids.iter().flatten().copied().collect();
                        let matches: Vec<(Augment, f64)> = search_augments(
                            &self.index,
                            &self.aug_query,
                            self.picker_rarity,
                            Some(&self.selected_champ_id),
                            &exclude,
                        )
                        .into_iter()
                        .take(18)
                        .map(|h| (h.augment.clone(), h.champ_affinity))
                        .collect();

                        ui.horizontal_wrapped(|ui| {
                            let search_w = (picker_inner_w - 28.0).clamp(150.0, 240.0);
                            let hint = if self.in_quick_overlay {
                                "Gõ tên lõi + Enter (Esc để ẩn về game)"
                            } else {
                                "Gõ tên lõi (vd: de quy, ong kia) + Enter"
                            };
                            let search_resp = ui.add(
                                egui::TextEdit::singleline(&mut self.aug_query)
                                    .desired_width(search_w)
                                    .hint_text(hint),
                            );
                            if self.focus_aug_search_frames > 0 {
                                search_resp.request_focus();
                                self.focus_aug_search_frames -= 1;
                            }
                            if !self.aug_query.is_empty() && ui.small_button("X").clicked() {
                                self.aug_query.clear();
                                search_resp.request_focus();
                            }
                            if search_resp.lost_focus()
                                && ui.input(|i| i.key_pressed(egui::Key::Enter))
                            {
                                if let Some((first_aug, _)) = matches.first() {
                                    clicked_lock = Some(first_aug.pb_id);
                                }
                                search_resp.request_focus();
                            }

                            draw_rarity_filter_row(ui, &mut self.picker_rarity);
                        });

                        ui.add_space(6.0);
                        let q_scroll_w = (picker_inner_w - 10.0).max(160.0);
                        ScrollArea::vertical()
                            .id_salt("aug_quick_picker_grid")
                            .max_height(138.0)
                            .show(ui, |ui| {
                                if matches.is_empty() {
                                    ui.label(
                                        RichText::new("Không tìm thấy lõi phù hợp.")
                                            .size(11.0)
                                            .color(TEXT_MUTED),
                                    );
                                    return;
                                }
                                let q_cols =
                                    ((q_scroll_w / 185.0).floor() as usize).clamp(1, 3);
                                let q_gap = 6.0;
                                let q_card_w =
                                    ((q_scroll_w - (q_cols as f32 - 1.0) * q_gap) / q_cols as f32)
                                        .floor();

                                for row in matches.chunks(q_cols) {
                                    ui.horizontal_top(|ui| {
                                        ui.spacing_mut().item_spacing.x = q_gap;
                                        for (aug, aff) in row {
                                            ui.allocate_ui_with_layout(
                                                Vec2::new(q_card_w, 0.0),
                                                Layout::top_down(Align::Min),
                                                |ui| {
                                                    ui.set_width(q_card_w);
                                                    ui.set_max_width(q_card_w);
                                                    let rcol = rarity_color(aug.rarity);
                                                    let c_inner_w = (q_card_w - 12.0).max(90.0);
                                                    let text_w = (c_inner_w - 20.0 - 6.0).max(60.0);
                                                    let resp = Frame::none()
                                                        .fill(BG_CARD)
                                                        .stroke(Stroke::new(1.0_f32, rcol))
                                                        .rounding(Rounding::same(7.0))
                                                        .inner_margin(Margin::symmetric(6.0, 5.0))
                                                        .show(ui, |ui| {
                                                            ui.set_width(c_inner_w);
                                                            ui.set_max_width(c_inner_w);
                                                            ui.horizontal(|ui| {
                                                                ui.spacing_mut().item_spacing.x = 6.0;
                                                                draw_icon_box(
                                                                    ui,
                                                                    &mut self.icons,
                                                                    &format!("aug_{}", aug.pb_id),
                                                                    &aug.icon_url,
                                                                    None,
                                                                    Vec2::splat(20.0),
                                                                    &aug.name_vi,
                                                                );
                                                                ui.allocate_ui_with_layout(
                                                                    Vec2::new(text_w, 0.0),
                                                                    Layout::top_down(Align::Min),
                                                                    |ui| {
                                                                        ui.set_width(text_w);
                                                                        ui.set_max_width(text_w);
                                                                        ui.add(
                                                                            egui::Label::new(
                                                                                RichText::new(
                                                                                    &aug.name_vi,
                                                                                )
                                                                                .size(10.5)
                                                                                .strong()
                                                                                .color(Color32::WHITE),
                                                                            )
                                                                            .truncate(),
                                                                        );
                                                                        let sub = if *aff > 0.0 {
                                                                            format!(
                                                                                "{} • Hợp tướng",
                                                                                aug.tier
                                                                            )
                                                                        } else {
                                                                            format!(
                                                                                "{} • {}",
                                                                                aug.tier,
                                                                                aug.rarity.label_vi()
                                                                            )
                                                                        };
                                                                        ui.add(
                                                                            egui::Label::new(
                                                                                RichText::new(sub)
                                                                                    .size(9.0)
                                                                                    .color(
                                                                                        if *aff > 0.0 {
                                                                                            ACCENT
                                                                                        } else {
                                                                                            TEXT_MUTED
                                                                                        },
                                                                                    ),
                                                                            )
                                                                            .truncate(),
                                                                        );
                                                                    },
                                                                );
                                                            });
                                                        })
                                                        .response
                                                        .interact(egui::Sense::click())
                                                        .on_hover_text(&aug.desc_vi);
                                                    if resp.clicked() {
                                                        clicked_lock = Some(aug.pb_id);
                                                    }
                                                },
                                            );
                                        }
                                    });
                                    ui.add_space(4.0);
                                }
                            });
                    });
            });

        if let Some(slot) = clicked_clear {
            self.clear_slot(slot);
        }
        if let Some(slot) = clicked_target {
            self.active_target_slot = slot;
        }
        if let Some(pb_id) = clicked_lock {
            self.lock_augment(pb_id);
        }
    }

    fn draw_playbooks_panel(&mut self, ui: &mut egui::Ui, live: &LiveMatchState, panel_w: f32) {
        let locked = self.locked_pb_ids();
        let locked_set: HashSet<u32> = locked.iter().copied().collect();
        let purchased_set: HashSet<u32> = live.purchased_item_ids.iter().copied().collect();
        let champ_name = self
            .index
            .champion(&self.selected_champ_id)
            .map(|c| c.name_vi.clone())
            .unwrap_or_else(|| self.selected_champ_id.clone());

        let result = compute_matching_playbooks(
            &self.index,
            &self.selected_champ_id,
            &locked,
            Some(&self.build_type_filter),
        );

        let total_champ_plans: usize = result.build_type_counts.iter().map(|x| x.1).sum();
        let top_plans: Vec<EvaluatedPlaybook<'_>> = result.plans.into_iter().take(8).collect();
        let active_key = top_plans
            .iter()
            .find(|p| {
                !self.pinned_playbook_key.is_empty() && p.playbook.key == self.pinned_playbook_key
            })
            .or_else(|| top_plans.first())
            .map(|p| p.playbook.key.clone())
            .unwrap_or_default();

        let mut new_bt_filter: Option<String> = None;
        let mut new_pin_key: Option<String> = None;
        let mut lock_pb_id: Option<u32> = None;
        let inner_w = (panel_w - 28.0).max(200.0);
        let card_inner_w = (inner_w - 22.0).max(180.0);

        Frame::none()
            .fill(BG_PANEL)
            .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
            .rounding(Rounding::same(12.0))
            .inner_margin(Margin::same(14.0))
            .show(ui, |ui| {
                ui.set_width(inner_w);
                ui.set_max_width(inner_w);

                ui.horizontal_wrapped(|ui| {
                    ui.label(
                        RichText::new("LỐI ĐÁNH PEAKBUILD KHỚP VỚI LÕI CỦA BẠN")
                            .size(13.0)
                            .strong()
                            .color(Color32::WHITE),
                    );
                    let summary = if locked.is_empty() {
                        format!("Top {} giáo án mạnh nhất", top_plans.len())
                    } else if result.is_fallback {
                        format!("Off-Meta ({} gợi ý)", top_plans.len())
                    } else {
                        format!("Khớp {} giáo án", top_plans.len())
                    };
                    draw_colored_pill(ui, &summary, ACCENT);
                });

                ui.add_space(6.0);
                ui.horizontal_wrapped(|ui| {
                    let all_active = self.build_type_filter == "all";
                    if draw_filter_chip(ui, &format!("Tất cả ({total_champ_plans})"), all_active) {
                        new_bt_filter = Some("all".to_string());
                    }
                    for (bt, cnt) in &result.build_type_counts {
                        let label = format!("{} ({cnt})", self.index.build_type_label(bt));
                        let active = &self.build_type_filter == bt;
                        if draw_filter_chip(ui, &label, active) {
                            new_bt_filter = Some(bt.clone());
                        }
                    }
                });

                if result.is_fallback && result.has_locked_augments {
                    ui.add_space(6.0);
                    let banner_w = (inner_w - 16.0).max(160.0);
                    Frame::none()
                        .fill(Color32::from_rgba_premultiplied(50, 35, 10, 180))
                        .stroke(Stroke::new(1.0_f32, AMBER))
                        .rounding(Rounding::same(8.0))
                        .inner_margin(Margin::same(8.0))
                        .show(ui, |ui| {
                            ui.set_width(banner_w);
                            ui.set_max_width(banner_w);
                            ui.add(
                                egui::Label::new(
                                    RichText::new(format!(
                                        "Không có giáo án PeakBuild trùng trực tiếp với tổ hợp lõi đang giữ — hiển thị top giáo án mạnh nhất cho {champ_name}."
                                    ))
                                    .size(11.0)
                                    .color(Color32::from_rgb(253, 230, 138)),
                                )
                                .wrap(),
                            );
                        });
                }

                ui.add_space(8.0);

                for ev in &top_plans {
                    let pl = ev.playbook;
                    let is_active = pl.key == active_key;
                    let bt_label = self.index.build_type_label(&pl.build_type);
                    let bt_color = parse_hex_color(self.index.build_type_color_hex(&pl.build_type));

                    let card_resp = Frame::none()
                        .fill(if is_active { BG_CARD_ACTIVE } else { BG_CARD })
                        .stroke(Stroke::new(
                            if is_active { 1.6_f32 } else { 1.0_f32 },
                            if is_active { ACCENT } else { BORDER_SUBTLE },
                        ))
                        .rounding(Rounding::same(10.0))
                        .inner_margin(Margin::same(11.0))
                        .show(ui, |ui| {
                            ui.set_width(card_inner_w);
                            ui.set_max_width(card_inner_w);

                            ui.horizontal_wrapped(|ui| {
                                draw_tier_pill(ui, &pl.tier);
                                draw_colored_pill(ui, bt_label, bt_color);
                                draw_colored_pill(
                                    ui,
                                    &format!("26.{}", pl.patch_num),
                                    if pl.patch_num == 23 { ACCENT } else { TEXT_MUTED },
                                );
                                ui.label(
                                    RichText::new(format!("{} trận", pl.games))
                                        .size(10.5)
                                        .color(TEXT_MUTED),
                                );
                                if ev.total_matched > 0 {
                                    draw_colored_pill(
                                        ui,
                                        &format!(
                                            "Khớp {} Core • {} Flex",
                                            ev.core_matched.len(),
                                            ev.flex_matched.len()
                                        ),
                                        EMERALD,
                                    );
                                }
                                if is_active {
                                    draw_colored_pill(ui, "Đang nạp Shop", ACCENT);
                                }
                            });

                            ui.add_space(4.0);

                            ui.horizontal_wrapped(|ui| {
                                if let Some(&v) = pl.lifts.get("damage").filter(|&&v| v > 0) {
                                    draw_colored_pill(ui, &format!("+{v}% Sát thương"), ROSE);
                                }
                                if let Some(&v) = pl.lifts.get("tank").filter(|&&v| v > 0) {
                                    draw_colored_pill(ui, &format!("+{v}% Chống chịu"), ACCENT);
                                }
                                if let Some(&v) = pl.lifts.get("heal").filter(|&&v| v > 0) {
                                    draw_colored_pill(ui, &format!("+{v}% Hồi máu"), EMERALD);
                                }
                                if let Some(&v) = pl.lifts.get("cc").filter(|&&v| v > 0) {
                                    draw_colored_pill(ui, &format!("+{v}% Khống chế"), PRISMATIC);
                                }
                                ui.label(
                                    RichText::new(format!(
                                        "TB {}/{}/{} • Đỉnh {}/{}/{}",
                                        pl.typical[0],
                                        pl.typical[1],
                                        pl.typical[2],
                                        pl.peak[0],
                                        pl.peak[1],
                                        pl.peak[2]
                                    ))
                                    .size(10.5)
                                    .strong()
                                    .color(AMBER),
                                );
                            });

                            ui.add_space(6.0);
                            if !pl.core_pb_ids.is_empty() {
                                ui.horizontal_wrapped(|ui| {
                                    ui.label(
                                        RichText::new("Cốt lõi:").size(10.5).strong().color(TEXT_MUTED),
                                    );
                                    for &id in &pl.core_pb_ids {
                                        if let Some(aug) = self.index.augment(id) {
                                            if draw_playbook_aug_pill(
                                                ui,
                                                &mut self.icons,
                                                aug,
                                                locked_set.contains(&id),
                                            ) {
                                                lock_pb_id = Some(id);
                                            }
                                        }
                                    }
                                });
                            }
                            if !pl.flex_pb_ids.is_empty() {
                                ui.horizontal_wrapped(|ui| {
                                    ui.label(
                                        RichText::new("Bổ trợ:").size(10.5).strong().color(TEXT_MUTED),
                                    );
                                    for &id in &pl.flex_pb_ids {
                                        if let Some(aug) = self.index.augment(id) {
                                            if draw_playbook_aug_pill(
                                                ui,
                                                &mut self.icons,
                                                aug,
                                                locked_set.contains(&id),
                                            ) {
                                                lock_pb_id = Some(id);
                                            }
                                        }
                                    }
                                });
                            }

                            ui.add_space(6.0);
                            if !pl.item_ids.is_empty() {
                                let item_cols: usize = if card_inner_w >= 500.0 {
                                    6
                                } else if card_inner_w >= 270.0 {
                                    3
                                } else {
                                    2
                                };
                                let item_gap = 6.0;
                                let item_w = ((card_inner_w - (item_cols as f32 - 1.0) * item_gap)
                                    / item_cols as f32)
                                    .floor();
                                let items_slice: Vec<&String> = pl.item_ids.iter().take(6).collect();
                                for row in items_slice.chunks(item_cols) {
                                    ui.horizontal_top(|ui| {
                                        ui.spacing_mut().item_spacing.x = item_gap;
                                        for item_id in row {
                                            ui.allocate_ui_with_layout(
                                                Vec2::new(item_w, 0.0),
                                                Layout::top_down(Align::Min),
                                                |ui| {
                                                    ui.set_width(item_w);
                                                    ui.set_max_width(item_w);
                                                    let bought = item_id
                                                        .parse::<u32>()
                                                        .ok()
                                                        .is_some_and(|n| purchased_set.contains(&n));
                                                    let item_name = self.index.item_name(item_id);
                                                    let tooltip = self
                                                        .index
                                                        .items
                                                        .get(*item_id)
                                                        .filter(|info| info.gold > 0)
                                                        .map_or_else(
                                                            || item_name.to_string(),
                                                            |info| {
                                                                format!(
                                                                    "{} ({} vàng)",
                                                                    info.name_vi, info.gold
                                                                )
                                                            },
                                                        );
                                                    let tile_inner_w = (item_w - 8.0).max(46.0);
                                                    Frame::none()
                                                        .fill(if bought {
                                                            Color32::from_rgb(10, 42, 32)
                                                        } else {
                                                            BG_CANVAS
                                                        })
                                                        .stroke(Stroke::new(
                                                            1.0_f32,
                                                            if bought {
                                                                EMERALD
                                                            } else {
                                                                BORDER_SUBTLE
                                                            },
                                                        ))
                                                        .rounding(Rounding::same(7.0))
                                                        .inner_margin(Margin::same(4.0))
                                                        .show(ui, |ui| {
                                                            ui.set_width(tile_inner_w);
                                                            ui.set_max_width(tile_inner_w);
                                                            ui.vertical_centered(|ui| {
                                                                let primary = format!(
                                                                    "https://peakbuild.org/static/items/{item_id}.png"
                                                                );
                                                                let fallback = format!(
                                                                    "https://ddragon.leagueoflegends.com/cdn/{}/img/item/{item_id}.png",
                                                                    self.index.meta.dd_version
                                                                );
                                                                draw_icon_box(
                                                                    ui,
                                                                    &mut self.icons,
                                                                    &format!("item_{item_id}"),
                                                                    &primary,
                                                                    Some(&fallback),
                                                                    Vec2::splat(30.0),
                                                                    item_name,
                                                                );
                                                                ui.add(
                                                                    egui::Label::new(
                                                                        RichText::new(if bought {
                                                                            format!("Đã mua: {item_name}")
                                                                        } else {
                                                                            item_name.to_string()
                                                                        })
                                                                        .size(9.0)
                                                                        .color(if bought {
                                                                            EMERALD
                                                                        } else {
                                                                            Color32::from_rgb(
                                                                                203, 213, 225,
                                                                            )
                                                                        }),
                                                                    )
                                                                    .truncate(),
                                                                )
                                                                .on_hover_text(tooltip);
                                                            });
                                                        });
                                                },
                                            );
                                        }
                                    });
                                    ui.add_space(4.0);
                                }
                            }
                        })
                        .response
                        .interact(egui::Sense::click());

                    if card_resp.clicked() && lock_pb_id.is_none() {
                        new_pin_key = Some(pl.key.clone());
                    }
                    ui.add_space(8.0);
                }
            });

        if let Some(bt) = new_bt_filter {
            self.build_type_filter = bt;
        }
        if let Some(pk) = new_pin_key {
            self.pinned_playbook_key = if self.pinned_playbook_key == pk {
                String::new()
            } else {
                pk
            };
        }
        if let Some(pb_id) = lock_pb_id {
            self.lock_augment(pb_id);
        }
    }

    fn draw_next_augments_panel(&mut self, ui: &mut egui::Ui, panel_w: f32) {
        let locked = self.locked_pb_ids();
        let pinned_opt =
            (!self.pinned_playbook_key.is_empty()).then_some(self.pinned_playbook_key.as_str());
        let recs: Vec<(Augment, String, Vec<String>, bool)> = compute_next_augment_recommendations(
            &self.index,
            &self.selected_champ_id,
            &locked,
            pinned_opt,
            self.next_rarity,
        )
        .into_iter()
        .map(|r| (r.augment.clone(), r.reason_tag, r.unlocked_styles, r.is_core_combo))
        .collect();

        let mut click_lock: Option<u32> = None;
        let inner_w = (panel_w - 28.0).max(200.0);
        let card_inner_w = (inner_w - 18.0).max(180.0);

        Frame::none()
            .fill(BG_PANEL)
            .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
            .rounding(Rounding::same(12.0))
            .inner_margin(Margin::same(14.0))
            .show(ui, |ui| {
                ui.set_width(inner_w);
                ui.set_max_width(inner_w);

                ui.label(
                    RichText::new("ĐỀ XUẤT LÕI TIẾP THEO NÊN SĂN")
                        .size(13.0)
                        .strong()
                        .color(Color32::WHITE),
                );
                let sub = if locked.is_empty() {
                    "Top lõi mở đầu mạnh nhất PeakBuild".to_string()
                } else {
                    format!("Cộng hưởng cao nhất với {} lõi đang giữ", locked.len())
                };
                ui.add(egui::Label::new(RichText::new(sub).size(11.0).color(TEXT_MUTED)).wrap());

                ui.add_space(6.0);
                ui.horizontal_wrapped(|ui| {
                    draw_rarity_filter_row(ui, &mut self.next_rarity);
                });
                ui.add_space(8.0);

                let icon_sz = 36.0;
                let gap = 8.0;
                let text_w = (card_inner_w - icon_sz - gap).max(120.0);

                for (rank_i, (aug, reason, styles, is_core)) in recs.iter().enumerate() {
                    let rcol = rarity_color(aug.rarity);
                    Frame::none()
                        .fill(BG_CARD)
                        .stroke(Stroke::new(
                            1.0_f32,
                            if *is_core { ACCENT } else { BORDER_SUBTLE },
                        ))
                        .rounding(Rounding::same(10.0))
                        .inner_margin(Margin::same(9.0))
                        .show(ui, |ui| {
                            ui.set_width(card_inner_w);
                            ui.set_max_width(card_inner_w);
                            ui.horizontal_top(|ui| {
                                ui.spacing_mut().item_spacing.x = gap;
                                draw_icon_box(
                                    ui,
                                    &mut self.icons,
                                    &format!("aug_{}", aug.pb_id),
                                    &aug.icon_url,
                                    None,
                                    Vec2::splat(icon_sz),
                                    &aug.name_vi,
                                );
                                ui.allocate_ui_with_layout(
                                    Vec2::new(text_w, 0.0),
                                    Layout::top_down(Align::Min),
                                    |ui| {
                                        ui.set_width(text_w);
                                        ui.set_max_width(text_w);
                                        ui.allocate_ui_with_layout(
                                            Vec2::new(text_w, 22.0),
                                            Layout::right_to_left(Align::Center),
                                            |ui| {
                                                let btn = egui::Button::new(
                                                    RichText::new("+ Chọn")
                                                        .size(10.5)
                                                        .strong()
                                                        .color(Color32::from_rgb(125, 211, 252)),
                                                )
                                                .fill(ACCENT_SOFT)
                                                .stroke(Stroke::new(1.0_f32, ACCENT))
                                                .rounding(Rounding::same(6.0));
                                                if ui.add(btn).clicked() {
                                                    click_lock = Some(aug.pb_id);
                                                }
                                                ui.with_layout(
                                                    Layout::left_to_right(Align::Center),
                                                    |ui| {
                                                        ui.add(
                                                            egui::Label::new(
                                                                RichText::new(format!(
                                                                    "#{} {}",
                                                                    rank_i + 1,
                                                                    aug.name_vi
                                                                ))
                                                                .size(12.0)
                                                                .strong()
                                                                .color(Color32::WHITE),
                                                            )
                                                            .truncate(),
                                                        )
                                                        .on_hover_text(&aug.name_vi);
                                                    },
                                                );
                                            },
                                        );

                                        ui.horizontal_wrapped(|ui| {
                                            draw_colored_pill(ui, aug.rarity.label_vi(), rcol);
                                            draw_tier_pill(ui, &aug.tier);
                                            draw_colored_pill(ui, reason, ACCENT);
                                            for st in styles {
                                                draw_colored_pill(ui, st, TEXT_MUTED);
                                            }
                                        });

                                        if !aug.desc_vi.is_empty() {
                                            ui.add(
                                                egui::Label::new(
                                                    RichText::new(&aug.desc_vi)
                                                        .size(10.0)
                                                        .color(TEXT_MUTED),
                                                )
                                                .wrap(),
                                            );
                                        }
                                    },
                                );
                            });
                        });
                    ui.add_space(6.0);
                }
            });

        if let Some(pb_id) = click_lock {
            self.lock_augment(pb_id);
        }
    }

    fn draw_tier_list(&mut self, ui: &mut egui::Ui) {
        let panel_inner_w = (ui.available_width() - 28.0).max(200.0);
        Frame::none()
            .fill(BG_PANEL)
            .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
            .rounding(Rounding::same(12.0))
            .inner_margin(Margin::same(14.0))
            .show(ui, |ui| {
                ui.set_width(panel_inner_w);
                ui.set_max_width(panel_inner_w);
                ui.set_height(ui.available_height());

                ui.horizontal_wrapped(|ui| {
                    if draw_filter_chip(
                        ui,
                        &format!("Tướng ARAM ({})", self.index.champions.len()),
                        self.tier_sub_tab == TierSubTab::Champions,
                    ) {
                        self.tier_sub_tab = TierSubTab::Champions;
                    }
                    if draw_filter_chip(
                        ui,
                        &format!("Kho Lõi Nâng Cấp ({})", self.index.augments.len()),
                        self.tier_sub_tab == TierSubTab::Augments,
                    ) {
                        self.tier_sub_tab = TierSubTab::Augments;
                    }

                    ui.add(
                        egui::TextEdit::singleline(&mut self.tier_search)
                            .desired_width((panel_inner_w - 24.0).min(210.0))
                            .hint_text("Lọc theo tên..."),
                    );

                    for r in ["all", "S+", "S", "A", "B", "C", "D"] {
                        let lbl = if r == "all" { "Mọi Hạng" } else { r };
                        if draw_filter_chip(ui, lbl, self.tier_rank_filter == r) {
                            self.tier_rank_filter = r.to_string();
                        }
                    }

                    if self.tier_sub_tab == TierSubTab::Augments {
                        draw_rarity_filter_row(ui, &mut self.tier_rarity_filter);
                    }
                });

                ui.add_space(10.0);

                let q = crate::data::normalize_text(&self.tier_search);
                let mut select_champ: Option<String> = None;
                let mut select_aug: Option<u32> = None;
                let grid_w = (panel_inner_w - 12.0).max(190.0);
                let cols = ((grid_w / 275.0).floor() as usize).clamp(1, 4);
                let col_gap = 8.0;
                let cell_w = ((grid_w - (cols as f32 - 1.0) * col_gap) / cols as f32).floor();

                ScrollArea::vertical()
                    .id_salt("tier_list_scroll")
                    .auto_shrink([false, false])
                    .show(ui, |ui| {
                        if self.tier_sub_tab == TierSubTab::Champions {
                            let filtered: Vec<&Champion> = self
                                .index
                                .champions
                                .iter()
                                .enumerate()
                                .filter(|(idx, c)| {
                                    if self.tier_rank_filter != "all"
                                        && c.tier != self.tier_rank_filter
                                    {
                                        return false;
                                    }
                                    if !q.is_empty() {
                                        let (n_vi, n_id) = &self.index.norm_champ_names[*idx];
                                        if !n_vi.contains(&q) && !n_id.contains(&q) {
                                            return false;
                                        }
                                    }
                                    true
                                })
                                .map(|(_, c)| c)
                                .collect();

                            for row in filtered.chunks(cols) {
                                ui.horizontal_top(|ui| {
                                    ui.spacing_mut().item_spacing.x = col_gap;
                                    for c in row {
                                        ui.allocate_ui_with_layout(
                                            Vec2::new(cell_w, 0.0),
                                            Layout::top_down(Align::Min),
                                            |ui| {
                                                ui.set_width(cell_w);
                                                ui.set_max_width(cell_w);
                                                let card_inner = (cell_w - 16.0).max(120.0);
                                                let text_w = (card_inner - 38.0 - 8.0).max(75.0);
                                                let resp = Frame::none()
                                                    .fill(BG_CARD)
                                                    .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
                                                    .rounding(Rounding::same(10.0))
                                                    .inner_margin(Margin::same(8.0))
                                                    .show(ui, |ui| {
                                                        ui.set_width(card_inner);
                                                        ui.set_max_width(card_inner);
                                                        ui.horizontal(|ui| {
                                                            ui.spacing_mut().item_spacing.x = 8.0;
                                                            let url = format!(
                                                                "https://ddragon.leagueoflegends.com/cdn/{}/img/champion/{}.png",
                                                                self.index.meta.dd_version, c.id
                                                            );
                                                            draw_icon_box(
                                                                ui,
                                                                &mut self.icons,
                                                                &format!("champ_{}", c.id),
                                                                &url,
                                                                None,
                                                                Vec2::splat(38.0),
                                                                &c.name_vi,
                                                            );
                                                            ui.allocate_ui_with_layout(
                                                                Vec2::new(text_w, 0.0),
                                                                Layout::top_down(Align::Min),
                                                                |ui| {
                                                                    ui.set_width(text_w);
                                                                    ui.set_max_width(text_w);
                                                                    ui.allocate_ui_with_layout(
                                                                        Vec2::new(text_w, 20.0),
                                                                        Layout::right_to_left(Align::Center),
                                                                        |ui| {
                                                                            draw_tier_pill(ui, &c.tier);
                                                                            ui.with_layout(
                                                                                Layout::left_to_right(Align::Center),
                                                                                |ui| {
                                                                                    ui.add(
                                                                                        egui::Label::new(
                                                                                            RichText::new(&c.name_vi)
                                                                                                .size(12.0)
                                                                                                .strong()
                                                                                                .color(Color32::WHITE),
                                                                                        )
                                                                                        .truncate(),
                                                                                    );
                                                                                },
                                                                            );
                                                                        },
                                                                    );
                                                                    ui.add(
                                                                        egui::Label::new(
                                                                            RichText::new(format!(
                                                                                "Pick {:.1}% • {} giáo án",
                                                                                c.pick_rate,
                                                                                self.index.champ_plans(&c.id).len()
                                                                            ))
                                                                            .size(10.0)
                                                                            .color(TEXT_MUTED),
                                                                        )
                                                                        .truncate(),
                                                                    );
                                                                },
                                                            );
                                                        });
                                                    })
                                                    .response
                                                    .interact(egui::Sense::click());
                                                if resp.clicked() {
                                                    select_champ = Some(c.id.clone());
                                                }
                                            },
                                        );
                                    }
                                });
                                ui.add_space(6.0);
                            }
                        } else {
                            let filtered: Vec<&Augment> = self
                                .index
                                .augments
                                .iter()
                                .enumerate()
                                .filter(|(idx, a)| {
                                    if self.tier_rank_filter != "all"
                                        && a.tier != self.tier_rank_filter
                                    {
                                        return false;
                                    }
                                    if let Some(rf) = self.tier_rarity_filter {
                                        if a.rarity != rf {
                                            return false;
                                        }
                                    }
                                    if !q.is_empty() {
                                        let (n_vi, n_en) = &self.index.norm_aug_names[*idx];
                                        if !n_vi.contains(&q) && !n_en.contains(&q) {
                                            return false;
                                        }
                                    }
                                    true
                                })
                                .map(|(_, a)| a)
                                .collect();

                            for row in filtered.chunks(cols) {
                                ui.horizontal_top(|ui| {
                                    ui.spacing_mut().item_spacing.x = col_gap;
                                    for a in row {
                                        ui.allocate_ui_with_layout(
                                            Vec2::new(cell_w, 0.0),
                                            Layout::top_down(Align::Min),
                                            |ui| {
                                                ui.set_width(cell_w);
                                                ui.set_max_width(cell_w);
                                                let rcol = rarity_color(a.rarity);
                                                let card_inner = (cell_w - 16.0).max(120.0);
                                                let text_w = (card_inner - 32.0 - 8.0).max(75.0);
                                                Frame::none()
                                                    .fill(BG_CARD)
                                                    .stroke(Stroke::new(1.0_f32, rcol))
                                                    .rounding(Rounding::same(10.0))
                                                    .inner_margin(Margin::same(8.0))
                                                    .show(ui, |ui| {
                                                        ui.set_width(card_inner);
                                                        ui.set_max_width(card_inner);
                                                        ui.horizontal_top(|ui| {
                                                            ui.spacing_mut().item_spacing.x = 8.0;
                                                            draw_icon_box(
                                                                ui,
                                                                &mut self.icons,
                                                                &format!("aug_{}", a.pb_id),
                                                                &a.icon_url,
                                                                None,
                                                                Vec2::splat(32.0),
                                                                &a.name_vi,
                                                            );
                                                            ui.allocate_ui_with_layout(
                                                                Vec2::new(text_w, 0.0),
                                                                Layout::top_down(Align::Min),
                                                                |ui| {
                                                                    ui.set_width(text_w);
                                                                    ui.set_max_width(text_w);
                                                                    ui.allocate_ui_with_layout(
                                                                        Vec2::new(text_w, 20.0),
                                                                        Layout::right_to_left(Align::Center),
                                                                        |ui| {
                                                                            draw_tier_pill(ui, &a.tier);
                                                                            ui.with_layout(
                                                                                Layout::left_to_right(Align::Center),
                                                                                |ui| {
                                                                                    ui.add(
                                                                                        egui::Label::new(
                                                                                            RichText::new(&a.name_vi)
                                                                                                .size(11.5)
                                                                                                .strong()
                                                                                                .color(Color32::WHITE),
                                                                                        )
                                                                                        .truncate(),
                                                                                    )
                                                                                    .on_hover_text(&a.name_vi);
                                                                                },
                                                                            );
                                                                        },
                                                                    );
                                                                    ui.add(
                                                                        egui::Label::new(
                                                                            RichText::new(format!(
                                                                                "{} • {}",
                                                                                a.name_en,
                                                                                a.rarity.label_vi()
                                                                            ))
                                                                            .size(9.5)
                                                                            .color(rcol),
                                                                        )
                                                                        .truncate(),
                                                                    );
                                                                },
                                                            );
                                                        });
                                                        if !a.desc_vi.is_empty() {
                                                            ui.add_space(4.0);
                                                            ui.add(
                                                                egui::Label::new(
                                                                    RichText::new(&a.desc_vi)
                                                                        .size(10.0)
                                                                        .color(TEXT_MUTED),
                                                                )
                                                                .wrap(),
                                                            );
                                                        }
                                                        ui.add_space(4.0);
                                                        if ui
                                                            .add(
                                                                egui::Button::new(
                                                                    RichText::new(format!(
                                                                        "+ Chọn vào Lõi {}",
                                                                        self.active_target_slot + 1
                                                                    ))
                                                                    .size(10.5)
                                                                    .strong()
                                                                    .color(ACCENT),
                                                                )
                                                                .fill(ACCENT_SOFT)
                                                                .min_size(Vec2::new(card_inner, 24.0)),
                                                            )
                                                            .clicked()
                                                        {
                                                            select_aug = Some(a.pb_id);
                                                        }
                                                    });
                                            },
                                        );
                                    }
                                });
                                ui.add_space(6.0);
                            }
                        }
                    });

                if let Some(cid) = select_champ {
                    self.select_champion(&cid);
                    self.active_tab = ActiveTab::Workspace;
                }
                if let Some(aid) = select_aug {
                    self.lock_augment(aid);
                    self.active_tab = ActiveTab::Workspace;
                }
            });
    }
}

impl eframe::App for AramMayhemApp {
    fn update(&mut self, ctx: &egui::Context, _frame: &mut eframe::Frame) {
        self.icons.poll_uploads(ctx);

        while let Some(ev) = self.hotkey.poll_event() {
            match ev {
                HotkeyEvent::OverlayOpened => {
                    self.in_quick_overlay = true;
                    self.active_tab = ActiveTab::Workspace;
                    self.aug_query.clear();
                    self.focus_aug_search_frames = 3;
                }
                HotkeyEvent::OverlayDismissed => {
                    self.in_quick_overlay = false;
                }
            }
        }

        let live = self
            .live_state
            .lock()
            .map(|g| g.clone())
            .unwrap_or_default();
        self.sync_from_live_lol(&live);

        if self
            .toast
            .as_ref()
            .is_some_and(|t| Instant::now() >= t.expires_at)
        {
            self.toast = None;
        }

        let win_w = {
            let w = ctx.screen_rect().width();
            if w > 0.0 {
                w
            } else {
                1360.0
            }
        };

        if win_w >= 960.0 && self.in_quick_overlay {
            self.in_quick_overlay = false;
            self.hotkey.mark_normal_mode();
        }

        if ctx.input(|i| i.key_pressed(egui::Key::Escape)) {
            if self.champ_dropdown_open {
                self.champ_dropdown_open = false;
            } else if self.in_quick_overlay {
                self.in_quick_overlay = false;
                self.hotkey.trigger_dismiss_overlay();
            }
        }

        if win_w >= 960.0 {
            egui::SidePanel::left("aram_sidebar")
                .exact_width(208.0)
                .resizable(false)
                .frame(
                    Frame::none()
                        .fill(BG_SIDEBAR)
                        .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
                        .inner_margin(Margin::same(12.0)),
                )
                .show(ctx, |ui| self.draw_sidebar(ui, ctx, &live));
        } else {
            egui::TopBottomPanel::top("aram_topbar")
                .resizable(false)
                .frame(
                    Frame::none()
                        .fill(BG_SIDEBAR)
                        .stroke(Stroke::new(1.0_f32, BORDER_SUBTLE))
                        .inner_margin(Margin::symmetric(10.0, 8.0)),
                )
                .show(ctx, |ui| self.draw_topbar(ui, ctx, &live));
        }

        let panel_margin = if win_w < 640.0 { 10.0 } else { 14.0 };
        egui::CentralPanel::default()
            .frame(
                Frame::none()
                    .fill(BG_CANVAS)
                    .inner_margin(Margin::same(panel_margin)),
            )
            .show(ctx, |ui| match self.active_tab {
                ActiveTab::Workspace => self.draw_workspace(ui, &live),
                ActiveTab::TierList => self.draw_tier_list(ui),
            });

        if let Some(toast) = &self.toast {
            egui::Area::new(egui::Id::new("aram_toast"))
                .anchor(egui::Align2::RIGHT_BOTTOM, Vec2::new(-18.0, -18.0))
                .show(ctx, |ui| {
                    let (fill, stroke, text_col) = if toast.is_error {
                        (
                            Color32::from_rgb(69, 10, 10),
                            ROSE,
                            Color32::from_rgb(254, 202, 202),
                        )
                    } else {
                        (Color32::from_rgb(10, 42, 32), EMERALD, EMERALD)
                    };
                    Frame::none()
                        .fill(fill)
                        .stroke(Stroke::new(1.0_f32, stroke))
                        .rounding(Rounding::same(10.0))
                        .inner_margin(Margin::symmetric(14.0, 10.0))
                        .show(ui, |ui| {
                            ui.label(
                                RichText::new(&toast.text)
                                    .size(12.0)
                                    .strong()
                                    .color(text_col),
                            );
                        });
                });
        }

        if let Some(target_path) = self.capture_path.clone() {
            let screenshot = ctx.input(|i| {
                i.events.iter().find_map(|ev| match ev {
                    egui::Event::Screenshot { image, .. } => Some(Arc::clone(image)),
                    _ => None,
                })
            });
            if let Some(img) = screenshot {
                let _ = image::save_buffer(
                    target_path,
                    img.as_raw(),
                    img.width() as u32,
                    img.height() as u32,
                    image::ColorType::Rgba8,
                );
                self.capture_path = None;
                ctx.send_viewport_cmd(ViewportCommand::Close);
            } else if !self.capture_requested
                && self.started_at.elapsed() >= Duration::from_secs(3)
            {
                self.capture_requested = true;
                ctx.send_viewport_cmd(ViewportCommand::Screenshot);
            } else {
                ctx.request_repaint_after(Duration::from_millis(120));
            }
        }
    }
}

fn install_vietnamese_fonts(ctx: &egui::Context) {
    let mut fonts = FontDefinitions::default();
    let candidates = [
        "C:\\Windows\\Fonts\\segoeui.ttf",
        "C:\\Windows\\Fonts\\arial.ttf",
        "C:\\Windows\\Fonts\\tahoma.ttf",
    ];
    for path in candidates {
        if let Ok(bytes) = std::fs::read(path) {
            fonts
                .font_data
                .insert("vn_system".to_string(), FontData::from_owned(bytes));
            fonts
                .families
                .entry(FontFamily::Proportional)
                .or_default()
                .insert(0, "vn_system".to_string());
            fonts
                .families
                .entry(FontFamily::Monospace)
                .or_default()
                .insert(0, "vn_system".to_string());
            break;
        }
    }
    ctx.set_fonts(fonts);
}

fn apply_hextech_theme(ctx: &egui::Context) {
    let mut style = (*ctx.style()).clone();
    style.visuals.dark_mode = true;
    style.visuals.panel_fill = BG_CANVAS;
    style.visuals.window_fill = BG_PANEL;
    style.visuals.extreme_bg_color = BG_CANVAS;
    style.visuals.faint_bg_color = BG_CARD;
    style.visuals.widgets.noninteractive.bg_fill = BG_CARD;
    style.visuals.widgets.noninteractive.fg_stroke =
        Stroke::new(1.0_f32, Color32::from_rgb(241, 245, 249));
    style.visuals.widgets.inactive.bg_fill = BG_CARD;
    style.visuals.widgets.hovered.bg_fill = Color32::from_rgb(30, 41, 59);
    style.visuals.widgets.hovered.bg_stroke = Stroke::new(1.0_f32, ACCENT);
    style.visuals.selection.bg_fill = ACCENT_SOFT;
    style.visuals.selection.stroke = Stroke::new(1.0_f32, ACCENT);
    style.spacing.scroll = egui::style::ScrollStyle::thin();
    ctx.set_style(style);
}

fn load_embedded_logo_texture(ctx: &egui::Context) -> Option<egui::TextureHandle> {
    let bytes = include_bytes!("../../assets/icon-256.png");
    let img = image::load_from_memory(bytes).ok()?.to_rgba8();
    let size = [img.width() as usize, img.height() as usize];
    let color_img = ColorImage::from_rgba_unmultiplied(size, img.as_raw());
    Some(ctx.load_texture("aram_logo", color_img, egui::TextureOptions::LINEAR))
}

fn rarity_color(rarity: Rarity) -> Color32 {
    match rarity {
        Rarity::Prismatic => PRISMATIC,
        Rarity::Gold => AMBER,
        Rarity::Silver => TEXT_MUTED,
    }
}

fn tier_color(tier: &str) -> Color32 {
    match tier.trim() {
        "S+" => ROSE,
        "S" => AMBER,
        "A" => ACCENT,
        "B" => EMERALD,
        _ => TEXT_MUTED,
    }
}

fn parse_hex_color(hex: &str) -> Color32 {
    let clean = hex.trim().trim_start_matches('#');
    if clean.len() == 6 {
        if let (Ok(r), Ok(g), Ok(b)) = (
            u8::from_str_radix(&clean[0..2], 16),
            u8::from_str_radix(&clean[2..4], 16),
            u8::from_str_radix(&clean[4..6], 16),
        ) {
            return Color32::from_rgb(r, g, b);
        }
    }
    ACCENT
}

fn draw_tier_pill(ui: &mut egui::Ui, tier: &str) {
    let col = tier_color(tier);
    draw_colored_pill(ui, &format!("Hạng {tier}"), col);
}

fn draw_colored_pill(ui: &mut egui::Ui, text: &str, color: Color32) {
    let galley = ui.painter().layout_no_wrap(
        text.to_string(),
        egui::FontId::proportional(10.0),
        color,
    );
    let pad = Vec2::new(6.0, 2.5);
    let (rect, _) = ui.allocate_exact_size(galley.size() + pad * 2.0, egui::Sense::hover());
    let bg = Color32::from_rgba_premultiplied(color.r() / 5, color.g() / 5, color.b() / 5, 210);
    ui.painter()
        .rect(rect, Rounding::same(6.0), bg, Stroke::new(1.0_f32, color));
    ui.painter().galley(rect.min + pad, galley, color);
}

fn draw_filter_chip(ui: &mut egui::Ui, label: &str, active: bool) -> bool {
    let btn = egui::Button::new(
        RichText::new(label)
            .size(10.5)
            .strong()
            .color(if active { ACCENT } else { TEXT_MUTED }),
    )
    .fill(if active { ACCENT_SOFT } else { BG_CARD })
    .stroke(Stroke::new(
        1.0_f32,
        if active { ACCENT } else { BORDER_SUBTLE },
    ))
    .rounding(Rounding::same(6.0));
    ui.add(btn).clicked()
}

fn draw_rarity_filter_row(ui: &mut egui::Ui, current: &mut Option<Rarity>) {
    let opts = [
        (None, "Tất cả"),
        (Some(Rarity::Prismatic), "Kim Cương"),
        (Some(Rarity::Gold), "Vàng"),
        (Some(Rarity::Silver), "Bạc"),
    ];
    for (val, label) in opts {
        if draw_filter_chip(ui, label, *current == val) {
            *current = val;
        }
    }
}

fn live_status_badge(live: &LiveMatchState) -> (Color32, String, String) {
    match live.phase {
        LivePhase::Idle => (
            TEXT_MUTED,
            "Chờ LMHT...".to_string(),
            "Tự nhận Tướng khi vào Sảnh / Trận".to_string(),
        ),
        LivePhase::Lobby => (
            AMBER,
            "Đang Tìm Trận".to_string(),
            "Đã kết nối Riot Client (LCU)".to_string(),
        ),
        LivePhase::ChampSelect => (
            AMBER,
            "Sảnh Chọn Tướng".to_string(),
            format!("{} tướng dự bị", live.bench_champion_num_ids.len()),
        ),
        LivePhase::LoadingScreen => (
            ACCENT,
            "Đang Tải Trận".to_string(),
            format!("Nguồn: {}", live.source),
        ),
        LivePhase::InGame => {
            let mins = (live.game_time_secs as u64) / 60;
            let secs = (live.game_time_secs as u64) % 60;
            (
                EMERALD,
                format!("Trong Trận {mins:02}:{secs:02}"),
                format!(
                    "Cấp {} • {}g • {} món",
                    live.level,
                    live.current_gold as u32,
                    live.purchased_item_ids.len()
                ),
            )
        }
    }
}

fn draw_playbook_aug_pill(
    ui: &mut egui::Ui,
    icons: &mut IconCache,
    aug: &Augment,
    owned: bool,
) -> bool {
    let rcol = if owned { EMERALD } else { rarity_color(aug.rarity) };
    let text_col = if owned { EMERALD } else { Color32::WHITE };
    let label = if owned {
        format!("Đã giữ: {}", aug.name_vi)
    } else {
        format!("+ {}", aug.name_vi)
    };
    let galley = ui.painter().layout_no_wrap(
        label,
        egui::FontId::proportional(10.5),
        text_col,
    );
    let icon_sz = 16.0;
    let total_size = Vec2::new(
        6.0 + icon_sz + 5.0 + galley.size().x + 6.0,
        (galley.size().y + 6.0).max(22.0),
    );
    let (rect, resp) = ui.allocate_exact_size(total_size, egui::Sense::click());
    if ui.is_rect_visible(rect) {
        let base_fill = if owned {
            Color32::from_rgb(10, 42, 32)
        } else {
            BG_CANVAS
        };
        let fill = if resp.hovered() {
            Color32::from_rgb(30, 41, 59)
        } else {
            base_fill
        };
        ui.painter()
            .rect(rect, Rounding::same(6.0), fill, Stroke::new(1.0_f32, rcol));
        let icon_rect = egui::Rect::from_min_size(
            egui::pos2(rect.min.x + 5.0, rect.center().y - icon_sz * 0.5),
            Vec2::splat(icon_sz),
        );
        if let Some(tex_id) =
            icons.get_or_request(&format!("aug_{}", aug.pb_id), &aug.icon_url, None)
        {
            egui::Image::new((tex_id, Vec2::splat(icon_sz)))
                .rounding(Rounding::same(4.0))
                .paint_at(ui, icon_rect);
        } else {
            ui.painter()
                .rect_filled(icon_rect, Rounding::same(4.0), BG_CARD);
            let ch = aug.name_vi.chars().next().unwrap_or('A').to_string();
            ui.painter().text(
                icon_rect.center(),
                egui::Align2::CENTER_CENTER,
                ch,
                egui::FontId::proportional(9.0),
                TEXT_MUTED,
            );
        }
        let text_pos = egui::pos2(icon_rect.max.x + 5.0, rect.center().y - galley.size().y * 0.5);
        ui.painter().galley(text_pos, galley, text_col);
    }
    resp.on_hover_text(&aug.desc_vi).clicked()
}

fn draw_icon_box(
    ui: &mut egui::Ui,
    icons: &mut IconCache,
    key: &str,
    primary_url: &str,
    fallback_url: Option<&str>,
    size: Vec2,
    fallback_text: &str,
) {
    if let Some(tex_id) = icons.get_or_request(key, primary_url, fallback_url) {
        ui.add(egui::Image::new((tex_id, size)).rounding(Rounding::same(6.0)));
    } else {
        let (rect, _) = ui.allocate_exact_size(size, egui::Sense::hover());
        ui.painter()
            .rect_filled(rect, Rounding::same(6.0), BG_CARD);
        ui.painter()
            .rect_stroke(rect, Rounding::same(6.0), Stroke::new(1.0_f32, BORDER_SUBTLE));
        let letter = fallback_text.chars().next().unwrap_or('A').to_string();
        ui.painter().text(
            rect.center(),
            egui::Align2::CENTER_CENTER,
            letter,
            egui::FontId::proportional((size.y * 0.45).max(10.0)),
            TEXT_MUTED,
        );
    }
}
