use std::collections::{HashMap, HashSet};

use crate::data::{normalize_text, tier_weight, Augment, Champion, PeakBuildIndex, Playbook, Rarity};

#[derive(Debug, Clone)]
pub struct AugmentSearchHit<'a> {
    pub augment: &'a Augment,
    pub score: f64,
    pub champ_affinity: f64,
}

#[derive(Debug, Clone)]
pub struct EvaluatedPlaybook<'a> {
    pub playbook: &'a Playbook,
    pub core_matched: Vec<u32>,
    pub flex_matched: Vec<u32>,
    pub total_matched: usize,
    pub match_score: f64,
}

#[derive(Debug, Clone)]
pub struct MatchingPlaybooksResult<'a> {
    pub plans: Vec<EvaluatedPlaybook<'a>>,
    pub build_type_counts: Vec<(String, usize)>,
    pub is_fallback: bool,
    pub has_locked_augments: bool,
}

#[derive(Debug, Clone)]
pub struct NextAugmentRec<'a> {
    pub augment: &'a Augment,
    pub score: f64,
    pub reason_tag: String,
    pub unlocked_styles: Vec<String>,
    pub is_core_combo: bool,
}

pub fn filter_champions<'a>(index: &'a PeakBuildIndex, query: &str) -> Vec<&'a Champion> {
    let q = normalize_text(query);
    if q.is_empty() {
        return index.champions.iter().take(24).collect();
    }
    let compact_q = q.replace(' ', "");
    let mut scored: Vec<(i32, f64, &Champion)> = Vec::new();

    for (idx, champ) in index.champions.iter().enumerate() {
        let (n_vi, n_id) = &index.norm_champ_names[idx];
        let compact_vi = n_vi.replace(' ', "");
        let compact_id = n_id.replace(' ', "");
        let sc = if n_vi == &q || n_id == &q || compact_id == compact_q {
            100
        } else if n_vi.starts_with(&q) || n_id.starts_with(&q) {
            70
        } else if n_vi.contains(&q) || n_id.contains(&q) || compact_vi.contains(&compact_q) {
            40
        } else {
            0
        };
        if sc > 0 {
            scored.push((sc, tier_weight(&champ.tier), champ));
        }
    }

    scored.sort_by(|a, b| {
        b.0.cmp(&a.0)
            .then_with(|| b.1.partial_cmp(&a.1).unwrap_or(std::cmp::Ordering::Equal))
    });
    scored.into_iter().take(24).map(|x| x.2).collect()
}

pub fn search_augments<'a>(
    index: &'a PeakBuildIndex,
    query: &str,
    rarity_filter: Option<Rarity>,
    champ_id: Option<&str>,
    exclude_set: &HashSet<u32>,
) -> Vec<AugmentSearchHit<'a>> {
    let q = normalize_text(query);
    let tokens: Vec<&str> = if q.is_empty() {
        Vec::new()
    } else {
        q.split(' ').filter(|t| !t.is_empty()).collect()
    };

    let mut champ_aug_scores: HashMap<u32, f64> = HashMap::new();
    if let Some(cid) = champ_id {
        for pl in index.champ_plans(cid) {
            let tw = tier_weight(&pl.tier);
            let patch_bonus = if pl.patch_num == 23 { 8.0 } else { 0.0 };
            for &id in &pl.core_pb_ids {
                *champ_aug_scores.entry(id).or_default() += 40.0 + tw + patch_bonus;
            }
            for &id in &pl.flex_pb_ids {
                *champ_aug_scores.entry(id).or_default() += 18.0 + tw * 0.5;
            }
        }
    }

    let mut results = Vec::new();
    for (idx, aug) in index.augments.iter().enumerate() {
        if exclude_set.contains(&aug.pb_id) {
            continue;
        }
        if let Some(rf) = rarity_filter {
            if aug.rarity != rf {
                continue;
            }
        }

        let (norm_vi, norm_en) = &index.norm_aug_names[idx];
        let champ_affinity = champ_aug_scores.get(&aug.pb_id).copied().unwrap_or(0.0);

        if tokens.is_empty() {
            let sc = if champ_affinity > 0.0 {
                1000.0 + champ_affinity
            } else {
                0.0
            } + if aug.in_kiwi { 200.0 } else { 0.0 }
                + tier_weight(&aug.tier);
            results.push(AugmentSearchHit {
                augment: aug,
                score: sc,
                champ_affinity,
            });
            continue;
        }

        let combined = format!("{norm_vi} {norm_en}");
        let text_score = if norm_vi == &q || norm_en == &q {
            500.0
        } else if norm_vi.starts_with(&q) || norm_en.starts_with(&q) {
            350.0
        } else if combined.contains(&q) {
            250.0
        } else if tokens.iter().all(|tok| combined.contains(tok)) {
            150.0
        } else {
            0.0
        };

        if text_score > 0.0 {
            let sc = text_score
                + (champ_affinity * 0.25).min(80.0)
                + if aug.in_kiwi { 30.0 } else { 0.0 }
                + tier_weight(&aug.tier);
            results.push(AugmentSearchHit {
                augment: aug,
                score: sc,
                champ_affinity,
            });
        }
    }

    results.sort_by(|a, b| {
        b.score
            .partial_cmp(&a.score)
            .unwrap_or(std::cmp::Ordering::Equal)
            .then_with(|| a.augment.name_vi.cmp(&b.augment.name_vi))
    });
    results
}

pub fn compute_matching_playbooks<'a>(
    index: &'a PeakBuildIndex,
    champ_id: &str,
    locked_pb_ids: &[u32],
    build_type_filter: Option<&str>,
) -> MatchingPlaybooksResult<'a> {
    let all_plans = index.champ_plans(champ_id);
    let locked_set: HashSet<u32> = locked_pb_ids.iter().copied().filter(|&id| id > 0).collect();

    let mut evaluated: Vec<EvaluatedPlaybook<'a>> = Vec::with_capacity(all_plans.len());
    let mut bt_counts: HashMap<String, usize> = HashMap::new();

    for pl in all_plans {
        *bt_counts.entry(pl.build_type.clone()).or_default() += 1;

        let core_matched: Vec<u32> = pl
            .core_pb_ids
            .iter()
            .copied()
            .filter(|id| locked_set.contains(id))
            .collect();
        let flex_matched: Vec<u32> = pl
            .flex_pb_ids
            .iter()
            .copied()
            .filter(|id| locked_set.contains(id))
            .collect();
        let total_matched = core_matched.len() + flex_matched.len();

        let full_combo_completed =
            pl.core_pb_ids.len() >= 2 && core_matched.len() == pl.core_pb_ids.len();
        let patch_bonus = if pl.patch_num == 23 { 12.0 } else { 0.0 };
        let games_bonus = ((pl.games as f64) + 1.0).log10().mul_add(7.0, 0.0).min(20.0);

        let match_score = (core_matched.len() as f64) * 100.0
            + if full_combo_completed { 60.0 } else { 0.0 }
            + (flex_matched.len() as f64) * 45.0
            + tier_weight(&pl.tier)
            + patch_bonus
            + games_bonus;

        evaluated.push(EvaluatedPlaybook {
            playbook: pl,
            core_matched,
            flex_matched,
            total_matched,
            match_score,
        });
    }

    evaluated.sort_by(|a, b| {
        b.match_score
            .partial_cmp(&a.match_score)
            .unwrap_or(std::cmp::Ordering::Equal)
            .then_with(|| a.playbook.rank.cmp(&b.playbook.rank))
    });

    let mut build_type_counts: Vec<(String, usize)> = bt_counts.into_iter().collect();
    build_type_counts.sort_by(|a, b| b.1.cmp(&a.1).then_with(|| a.0.cmp(&b.0)));

    let filtered: Vec<EvaluatedPlaybook<'a>> = match build_type_filter {
        Some(bt) if bt != "all" => evaluated
            .into_iter()
            .filter(|ev| ev.playbook.build_type == bt)
            .collect(),
        _ => evaluated,
    };

    let has_locked_augments = !locked_set.is_empty();
    let mut is_fallback = false;
    let plans = if has_locked_augments {
        let direct: Vec<EvaluatedPlaybook<'a>> = filtered
            .iter()
            .filter(|ev| ev.total_matched > 0)
            .cloned()
            .collect();
        if direct.is_empty() {
            is_fallback = true;
            filtered
        } else {
            direct
        }
    } else {
        filtered
    };

    MatchingPlaybooksResult {
        plans,
        build_type_counts,
        is_fallback,
        has_locked_augments,
    }
}

pub fn compute_next_augment_recommendations<'a>(
    index: &'a PeakBuildIndex,
    champ_id: &str,
    locked_pb_ids: &[u32],
    pinned_key: Option<&str>,
    rarity_filter: Option<Rarity>,
) -> Vec<NextAugmentRec<'a>> {
    let locked_set: HashSet<u32> = locked_pb_ids.iter().copied().filter(|&id| id > 0).collect();
    let all_plans = index.champ_plans(champ_id);

    struct ScoredPlan<'a> {
        pl: &'a Playbook,
        hits: usize,
        is_pinned: bool,
        plan_weight: f64,
    }

    let source_plans: Vec<ScoredPlan<'a>> = all_plans
        .iter()
        .map(|pl| {
            let core_hits = pl
                .core_pb_ids
                .iter()
                .filter(|id| locked_set.contains(id))
                .count();
            let flex_hits = pl
                .flex_pb_ids
                .iter()
                .filter(|id| locked_set.contains(id))
                .count();
            let hits = core_hits + flex_hits;
            let is_pinned = pinned_key.is_some_and(|pk| !pk.is_empty() && pk == pl.key);
            let base_tier = tier_weight(&pl.tier) / 10.0;
            let patch_mult = if pl.patch_num == 23 { 1.25 } else { 1.0 };
            let games_bonus = ((pl.games as f64) + 1.0).log10().mul_add(0.4, 0.0).min(1.2);
            let plan_weight = (1.0
                + (core_hits as f64) * 3.0
                + (flex_hits as f64) * 1.5
                + if is_pinned { 2.5 } else { 0.0 })
                * patch_mult
                + base_tier * 0.25
                + games_bonus;

            ScoredPlan {
                pl,
                hits,
                is_pinned,
                plan_weight,
            }
        })
        .collect();

    let has_hits = !locked_set.is_empty() && source_plans.iter().any(|sp| sp.hits > 0);
    let relevant: Vec<&ScoredPlan<'a>> = if has_hits {
        source_plans
            .iter()
            .filter(|sp| sp.hits > 0 || sp.is_pinned)
            .collect()
    } else {
        source_plans.iter().collect()
    };

    struct CandidateAcc<'a> {
        aug: &'a Augment,
        score: f64,
        best_contrib: f64,
        reason_tag: String,
        unlocked_styles: Vec<String>,
        style_set: HashSet<String>,
        is_core_combo: bool,
    }

    let mut candidates: HashMap<u32, CandidateAcc<'a>> = HashMap::new();

    for sp in relevant {
        let bt_label = index.build_type_label(&sp.pl.build_type);
        let style_badge = format!("{bt_label} ({})", sp.pl.tier);

        let mut add_cand = |pb_id: u32, is_core: bool| {
            if locked_set.contains(&pb_id) {
                return;
            }
            let Some(aug) = index.augment(pb_id) else {
                return;
            };
            if let Some(rf) = rarity_filter {
                if aug.rarity != rf {
                    return;
                }
            }

            let (kind_weight, reason_tag) = if has_hits {
                if is_core {
                    (100.0, "Hoàn thiện Combo Cốt Lõi".to_string())
                } else {
                    (45.0, format!("Bổ trợ lối đánh {bt_label}"))
                }
            } else if is_core {
                (80.0, "Lõi Mở Đầu Mạnh Nhất".to_string())
            } else {
                (35.0, format!("Bổ trợ lối đánh {bt_label}"))
            };

            let contrib = kind_weight * sp.plan_weight + tier_weight(&aug.tier) * 1.5;
            let entry = candidates.entry(pb_id).or_insert_with(|| CandidateAcc {
                aug,
                score: 0.0,
                best_contrib: -1.0,
                reason_tag: reason_tag.clone(),
                unlocked_styles: Vec::new(),
                style_set: HashSet::new(),
                is_core_combo: false,
            });

            entry.score += contrib;
            if is_core {
                entry.is_core_combo = true;
            }
            if contrib > entry.best_contrib {
                entry.best_contrib = contrib;
                entry.reason_tag = reason_tag;
            }
            if entry.unlocked_styles.len() < 3 && entry.style_set.insert(style_badge.clone()) {
                entry.unlocked_styles.push(style_badge.clone());
            }
        };

        for &cid in &sp.pl.core_pb_ids {
            add_cand(cid, true);
        }
        for &fid in &sp.pl.flex_pb_ids {
            add_cand(fid, false);
        }
    }

    let mut recs: Vec<NextAugmentRec<'a>> = candidates
        .into_values()
        .map(|acc| NextAugmentRec {
            augment: acc.aug,
            score: acc.score,
            reason_tag: acc.reason_tag,
            unlocked_styles: acc.unlocked_styles,
            is_core_combo: acc.is_core_combo,
        })
        .collect();

    recs.sort_by(|a, b| {
        b.score
            .partial_cmp(&a.score)
            .unwrap_or(std::cmp::Ordering::Equal)
            .then_with(|| a.augment.name_vi.cmp(&b.augment.name_vi))
    });

    if recs.is_empty() {
        let fallback_hits = search_augments(index, "", rarity_filter, Some(champ_id), &locked_set);
        return fallback_hits
            .into_iter()
            .take(12)
            .map(|h| NextAugmentRec {
                augment: h.augment,
                score: h.score,
                reason_tag: "Meta Chung ARAM".to_string(),
                unlocked_styles: vec![format!("Hạng {}", h.augment.tier)],
                is_core_combo: false,
            })
            .collect();
    }

    recs.truncate(12);
    recs
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::data::load_embedded_dataset;

    #[test]
    fn dataset_integrity_and_zero_missing_ids() {
        let idx = load_embedded_dataset().expect("dataset must deserialize");
        assert_eq!(idx.champions.len(), 173);
        assert_eq!(idx.augments.len(), 440);
        assert!(idx.items.len() >= 400);
        assert!(idx.meta.plans_count >= 4200);

        for champ in &idx.champions {
            for pl in idx.champ_plans(&champ.id) {
                for &aid in pl.core_pb_ids.iter().chain(pl.flex_pb_ids.iter()) {
                    assert!(
                        idx.augment(aid).is_some(),
                        "missing augment pbId {aid} in {}",
                        champ.id
                    );
                }
            }
        }
    }

    #[test]
    fn normalize_vietnamese_diacritics() {
        assert_eq!(normalize_text("Đệ Quy Vô Hạn"), "de quy vo han");
        assert_eq!(normalize_text("ONG KÌA!!!"), "ong kia");
        assert_eq!(normalize_text("Kai'Sa"), "kai sa");
    }

    #[test]
    fn jayce_de_quy_vo_han_ranks_lethality_sp_and_recommends_3060() {
        let idx = load_embedded_dataset().expect("dataset");
        let matched = compute_matching_playbooks(&idx, "Jayce", &[1388], None);
        assert!(!matched.is_fallback);
        assert!(!matched.plans.is_empty());
        assert_eq!(matched.plans[0].playbook.build_type, "lethality");
        assert_eq!(matched.plans[0].playbook.tier, "S+");

        let next_all = compute_next_augment_recommendations(
            &idx,
            "Jayce",
            &[1388],
            Some(&matched.plans[0].playbook.key),
            None,
        );
        assert!(!next_all.is_empty());
        assert_eq!(next_all[0].augment.pb_id, 3060);
    }

    #[test]
    fn gold_rarity_filter_returns_only_gold_including_3060() {
        let idx = load_embedded_dataset().expect("dataset");
        let matched = compute_matching_playbooks(&idx, "Jayce", &[1388], None);
        let recs_gold = compute_next_augment_recommendations(
            &idx,
            "Jayce",
            &[1388],
            Some(&matched.plans[0].playbook.key),
            Some(Rarity::Gold),
        );
        assert!(!recs_gold.is_empty());
        assert!(recs_gold
            .iter()
            .all(|r| r.augment.rarity == Rarity::Gold));
        assert!(recs_gold.iter().any(|r| r.augment.pb_id == 3060));
    }

    #[test]
    fn accent_free_augment_search() {
        let idx = load_embedded_dataset().expect("dataset");
        let excluded = HashSet::new();
        let hits_ong = search_augments(&idx, "ong kia", None, None, &excluded);
        assert!(!hits_ong.is_empty());
        assert!(hits_ong[0].augment.name_vi.contains("ONG"));

        let hits_dq = search_augments(&idx, "de quy vo han", None, Some("Jayce"), &excluded);
        assert!(!hits_dq.is_empty());
        assert_eq!(hits_dq[0].augment.pb_id, 1388);
    }

    #[test]
    fn off_meta_augment_triggers_graceful_fallback() {
        let idx = load_embedded_dataset().expect("dataset");
        let mut jayce_aug_ids = HashSet::new();
        for pl in idx.champ_plans("Jayce") {
            for &id in pl.core_pb_ids.iter().chain(pl.flex_pb_ids.iter()) {
                jayce_aug_ids.insert(id);
            }
        }
        let off_meta = idx
            .augments
            .iter()
            .find(|a| !jayce_aug_ids.contains(&a.pb_id))
            .expect("should find an off-meta augment for Jayce");

        let res = compute_matching_playbooks(&idx, "Jayce", &[off_meta.pb_id], None);
        assert!(res.is_fallback);
        assert!(!res.plans.is_empty());

        let recs = compute_next_augment_recommendations(
            &idx,
            "Jayce",
            &[off_meta.pb_id],
            None,
            None,
        );
        assert!(!recs.is_empty());
    }
}
