use std::collections::HashMap;

use anyhow::{Context, Result};
use serde::Deserialize;
use unicode_normalization::UnicodeNormalization;

#[allow(dead_code)]
#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Meta {
    pub dd_version: String,
    pub peakbuild_patch: String,
    pub synced_at: String,
    pub champions_count: usize,
    pub augments_count: usize,
    pub plans_count: usize,
}

#[allow(dead_code)]
#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct BuildTypeInfo {
    pub label_vi: String,
    pub color: String,
}

#[allow(dead_code)]
#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Champion {
    pub id: String,
    pub name_vi: String,
    pub title_vi: String,
    pub num_key: u32,
    pub tier: String,
    pub pick_rate: f64,
    pub roles: Vec<String>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum Rarity {
    Prismatic,
    Gold,
    Silver,
}

impl Rarity {
    pub fn label_vi(self) -> &'static str {
        match self {
            Rarity::Prismatic => "Kim Cương",
            Rarity::Gold => "Vàng",
            Rarity::Silver => "Bạc",
        }
    }
}

#[allow(dead_code)]
#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Augment {
    pub pb_id: u32,
    pub id: String,
    pub slug: String,
    pub name_vi: String,
    pub name_en: String,
    pub rarity: Rarity,
    pub tier: String,
    pub desc_vi: String,
    pub icon_url: String,
    pub in_kiwi: bool,
}

#[allow(dead_code)]
#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ItemInfo {
    pub name_vi: String,
    pub gold: u32,
}

/// Compact PeakBuild plan record matching `peakbuild-data.json`:
/// `(rank, tier, buildType, games, typical[K,D,A], peak[K,D,A], lifts, corePbIds, flexPbIds, itemIds, patchNum)`
pub type RawPlanTuple = (
    u32,
    String,
    String,
    u32,
    [u32; 3],
    [u32; 3],
    HashMap<String, i32>,
    Vec<u32>,
    Vec<u32>,
    Vec<String>,
    u8,
);

#[derive(Debug, Clone)]
pub struct Playbook {
    pub rank: u32,
    pub tier: String,
    pub build_type: String,
    pub games: u32,
    pub typical: [u32; 3],
    pub peak: [u32; 3],
    pub lifts: HashMap<String, i32>,
    pub core_pb_ids: Vec<u32>,
    pub flex_pb_ids: Vec<u32>,
    pub item_ids: Vec<String>,
    pub patch_num: u8,
    pub key: String,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
struct RawDataset {
    meta: Meta,
    build_types: HashMap<String, BuildTypeInfo>,
    champions: Vec<Champion>,
    augments: Vec<Augment>,
    items: HashMap<String, ItemInfo>,
    plans_by_champ: HashMap<String, Vec<RawPlanTuple>>,
}

pub struct PeakBuildIndex {
    pub meta: Meta,
    pub build_types: HashMap<String, BuildTypeInfo>,
    pub champions: Vec<Champion>,
    pub augments: Vec<Augment>,
    pub items: HashMap<String, ItemInfo>,
    pub plans_by_champ: HashMap<String, Vec<Playbook>>,
    pub champ_by_id: HashMap<String, usize>,
    pub champ_by_num: HashMap<u32, usize>,
    pub aug_by_pbid: HashMap<u32, usize>,
    pub norm_champ_names: Vec<(String, String)>,
    pub norm_aug_names: Vec<(String, String)>,
}

const EMBEDDED_PEAKBUILD_JSON: &str = include_str!("../../data/peakbuild-data.json");

pub fn load_embedded_dataset() -> Result<PeakBuildIndex> {
    let raw: RawDataset = serde_json::from_str(EMBEDDED_PEAKBUILD_JSON)
        .context("Failed to deserialize embedded peakbuild-data.json")?;

    let mut champ_by_id = HashMap::with_capacity(raw.champions.len());
    let mut champ_by_num = HashMap::with_capacity(raw.champions.len());
    let mut norm_champ_names = Vec::with_capacity(raw.champions.len());
    for (idx, champ) in raw.champions.iter().enumerate() {
        champ_by_id.insert(champ.id.clone(), idx);
        if champ.num_key > 0 {
            champ_by_num.insert(champ.num_key, idx);
        }
        norm_champ_names.push((normalize_text(&champ.name_vi), normalize_text(&champ.id)));
    }

    let mut aug_by_pbid = HashMap::with_capacity(raw.augments.len());
    let mut norm_aug_names = Vec::with_capacity(raw.augments.len());
    for (idx, aug) in raw.augments.iter().enumerate() {
        aug_by_pbid.insert(aug.pb_id, idx);
        norm_aug_names.push((normalize_text(&aug.name_vi), normalize_text(&aug.name_en)));
    }

    let mut plans_by_champ = HashMap::with_capacity(raw.plans_by_champ.len());
    for (champ_id, raw_list) in raw.plans_by_champ {
        let converted = raw_list
            .into_iter()
            .map(|tuple| {
                let (
                    rank,
                    tier,
                    build_type,
                    games,
                    typical,
                    peak,
                    lifts,
                    core_pb_ids,
                    flex_pb_ids,
                    item_ids,
                    patch_num,
                ) = tuple;
                let mut sorted_core = core_pb_ids.clone();
                sorted_core.sort_unstable();
                let core_str: Vec<String> = sorted_core.iter().map(|id| id.to_string()).collect();
                let key = format!("{patch_num}|{build_type}|{}", core_str.join(","));
                Playbook {
                    rank,
                    tier,
                    build_type,
                    games,
                    typical,
                    peak,
                    lifts,
                    core_pb_ids,
                    flex_pb_ids,
                    item_ids,
                    patch_num,
                    key,
                }
            })
            .collect();
        plans_by_champ.insert(champ_id, converted);
    }

    Ok(PeakBuildIndex {
        meta: raw.meta,
        build_types: raw.build_types,
        champions: raw.champions,
        augments: raw.augments,
        items: raw.items,
        plans_by_champ,
        champ_by_id,
        champ_by_num,
        aug_by_pbid,
        norm_champ_names,
        norm_aug_names,
    })
}

impl PeakBuildIndex {
    pub fn champion(&self, id: &str) -> Option<&Champion> {
        self.champ_by_id.get(id).map(|&idx| &self.champions[idx])
    }

    pub fn champion_by_num(&self, num_key: u32) -> Option<&Champion> {
        self.champ_by_num
            .get(&num_key)
            .map(|&idx| &self.champions[idx])
    }

    pub fn resolve_champion(&self, raw: &str) -> Option<&Champion> {
        let trimmed = raw.trim();
        if trimmed.is_empty() {
            return None;
        }
        if let Some(exact) = self.champion(trimmed) {
            return Some(exact);
        }
        let target = compact_norm(trimmed);
        for (idx, (n_vi, n_id)) in self.norm_champ_names.iter().enumerate() {
            if n_id.replace(' ', "") == target || n_vi.replace(' ', "") == target {
                return Some(&self.champions[idx]);
            }
        }
        None
    }

    pub fn augment(&self, pb_id: u32) -> Option<&Augment> {
        self.aug_by_pbid.get(&pb_id).map(|&idx| &self.augments[idx])
    }

    pub fn item_name<'a>(&'a self, item_id: &'a str) -> &'a str {
        self.items
            .get(item_id)
            .map(|info| info.name_vi.as_str())
            .unwrap_or(item_id)
    }

    pub fn build_type_label<'a>(&'a self, build_type: &'a str) -> &'a str {
        self.build_types
            .get(build_type)
            .map(|bt| bt.label_vi.as_str())
            .unwrap_or(build_type)
    }

    pub fn build_type_color_hex(&self, build_type: &str) -> &str {
        self.build_types
            .get(build_type)
            .map(|bt| bt.color.as_str())
            .unwrap_or("#38bdf8")
    }

    pub fn champ_plans(&self, champ_id: &str) -> &[Playbook] {
        self.plans_by_champ
            .get(champ_id)
            .map(Vec::as_slice)
            .unwrap_or(&[])
    }
}

pub fn tier_weight(tier: &str) -> f64 {
    match tier.trim() {
        "S+" => 28.0,
        "S" => 20.0,
        "A" => 12.0,
        "B" => 6.0,
        "C" => 2.0,
        _ => 0.0,
    }
}

pub fn normalize_text(input: &str) -> String {
    let mut out = String::with_capacity(input.len());
    let mut prev_space = true;

    for ch in input.nfd() {
        // Skip Unicode combining diacritical marks so Vietnamese folds cleanly.
        if ('\u{0300}'..='\u{036f}').contains(&ch) {
            continue;
        }
        let mapped = match ch {
            'đ' | 'Đ' => 'd',
            c if c.is_ascii_alphanumeric() => c.to_ascii_lowercase(),
            c if c.is_alphanumeric() => {
                // Fold non-ASCII base letters if already lowercaseable
                for lc in c.to_lowercase() {
                    if lc.is_ascii_alphanumeric() {
                        out.push(lc);
                    }
                }
                prev_space = false;
                continue;
            }
            _ => {
                if !prev_space {
                    out.push(' ');
                    prev_space = true;
                }
                continue;
            }
        };
        out.push(mapped);
        prev_space = false;
    }

    if out.ends_with(' ') {
        out.pop();
    }
    out
}

pub fn compact_norm(input: &str) -> String {
    normalize_text(input).replace(' ', "")
}
