use std::collections::HashSet;
use std::fs;
use std::path::{Path, PathBuf};
use std::sync::{Arc, Mutex};
use std::thread;
use std::time::{Duration, SystemTime};

use anyhow::{Context, Result};
use base64::engine::general_purpose::STANDARD as BASE64;
use base64::Engine;
use serde::Serialize;
use serde_json::Value;

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum LivePhase {
    Idle,
    Lobby,
    ChampSelect,
    LoadingScreen,
    InGame,
}

#[derive(Debug, Clone, PartialEq)]
pub struct LiveMatchState {
    pub phase: LivePhase,
    pub connected: bool,
    pub source: String,
    pub champ_raw_key: Option<String>,
    pub champion_num_id: Option<u32>,
    pub bench_champion_num_ids: Vec<u32>,
    pub level: u32,
    pub current_gold: f64,
    pub game_time_secs: f64,
    pub purchased_item_ids: Vec<u32>,
}

impl Default for LiveMatchState {
    fn default() -> Self {
        Self {
            phase: LivePhase::Idle,
            connected: false,
            source: String::new(),
            champ_raw_key: None,
            champion_num_id: None,
            bench_champion_num_ids: Vec::new(),
            level: 1,
            current_gold: 0.0,
            game_time_secs: 0.0,
            purchased_item_ids: Vec::new(),
        }
    }
}

#[derive(Debug, Serialize)]
struct ItemEntryDoc<'a> {
    id: &'a str,
    count: u32,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct ItemBlockDoc<'a> {
    rec_math: bool,
    min_summoner_level: i32,
    max_summoner_level: i32,
    show_if_summoner_spell: &'a str,
    hide_if_summoner_spell: &'a str,
    #[serde(rename = "type")]
    block_type: &'a str,
    items: Vec<ItemEntryDoc<'a>>,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct ItemSetDoc<'a> {
    title: &'a str,
    champion_key: &'a str,
    map: &'a str,
    mode: &'a str,
    #[serde(rename = "type")]
    doc_type: &'a str,
    priority: bool,
    sortrank: u64,
    blocks: Vec<ItemBlockDoc<'a>>,
}

pub fn discover_league_config_dirs() -> Vec<PathBuf> {
    let drives = ["C:", "D:", "E:", "F:", "G:"];
    let sub_paths = [
        "Riot Games\\League of Legends\\Config",
        "Games\\Riot Games\\League of Legends\\Config",
    ];
    let mut seen = HashSet::new();
    let mut dirs = Vec::new();

    for d in drives {
        for sp in sub_paths {
            let p = PathBuf::from(format!("{d}\\{sp}"));
            if (p.join("PersistedSettings.json").exists() || p.join("game.cfg").exists())
                && seen.insert(p.clone())
            {
                dirs.push(p);
            }
        }
    }
    dirs
}

fn discover_league_roots() -> Vec<PathBuf> {
    let mut roots = Vec::new();
    let mut seen = HashSet::new();

    for cfg_dir in discover_league_config_dirs() {
        if let Some(parent) = cfg_dir.parent() {
            let pb = parent.to_path_buf();
            if seen.insert(pb.clone()) {
                roots.push(pb);
            }
        }
    }

    // Also include League installs that haven't generated Config yet if lockfile exists
    for d in ["C:", "D:", "E:", "F:", "G:"] {
        for sub in ["Riot Games\\League of Legends", "Games\\Riot Games\\League of Legends"] {
            let pb = PathBuf::from(format!("{d}\\{sub}"));
            if pb.exists() && seen.insert(pb.clone()) {
                roots.push(pb);
            }
        }
    }
    roots
}

pub fn write_item_set_to_dir(
    config_dir: &Path,
    champ_key: &str,
    title: &str,
    blocks: &[(String, Vec<String>)],
) -> Result<PathBuf> {
    let rec_dir = config_dir.join("Global").join("Recommended");
    fs::create_dir_all(&rec_dir).with_context(|| {
        format!(
            "Không thể tạo thư mục Recommended: {}",
            rec_dir.display()
        )
    })?;

    let mut out_blocks = Vec::new();
    for (block_name, ids) in blocks {
        let items: Vec<ItemEntryDoc<'_>> = ids
            .iter()
            .map(|s| s.trim())
            .filter(|s| !s.is_empty() && s.bytes().all(|b| b.is_ascii_digit()))
            .map(|id| ItemEntryDoc { id, count: 1 })
            .collect();
        if !items.is_empty() {
            out_blocks.push(ItemBlockDoc {
                rec_math: false,
                min_summoner_level: -1,
                max_summoner_level: -1,
                show_if_summoner_spell: "",
                hide_if_summoner_spell: "",
                block_type: block_name,
                items,
            });
        }
    }

    let doc = ItemSetDoc {
        title,
        champion_key: champ_key,
        map: "any",
        mode: "any",
        doc_type: "custom",
        priority: true,
        sortrank: 1_000_000_001,
        blocks: out_blocks,
    };

    let out_path = rec_dir.join("!!!aram-mayhem.json");
    let json_text = serde_json::to_string_pretty(&doc)?;
    fs::write(&out_path, json_text)
        .with_context(|| format!("Không thể ghi file trang bị {}", out_path.display()))?;
    Ok(out_path)
}

pub fn export_item_set_to_lol_shop(
    champ_key: &str,
    title: &str,
    blocks: &[(String, Vec<String>)],
) -> Result<PathBuf> {
    let cfg_dirs = discover_league_config_dirs();
    let target_cfg = cfg_dirs
        .first()
        .context("Không tìm thấy thư mục Config của Liên Minh Huyền Thoại trên ổ C:..G:")?;
    write_item_set_to_dir(target_cfg, champ_key, title, blocks)
}

pub fn parse_r3dlog_local_champion(content: &str) -> Option<String> {
    if content.contains("GAMESTATE_ENDGAME") || content.contains("GAMESTATE_EXIT") {
        return None;
    }
    for line in content.lines() {
        if !line.contains("CONNECTION READY") || !line.contains("**LOCAL**") {
            continue;
        }
        if let Some(pos) = line.find("Champion(") {
            let after = &line[pos + "Champion(".len()..];
            if let Some(end) = after.find(')') {
                let key = after[..end].trim();
                if !key.is_empty() {
                    return Some(key.to_string());
                }
            }
        }
    }
    None
}

fn build_insecure_local_agent() -> Result<ureq::Agent> {
    let tls = native_tls::TlsConnector::builder()
        .danger_accept_invalid_certs(true)
        .danger_accept_invalid_hostnames(true)
        .build()
        .context("Failed to initialize local TLS connector")?;
    Ok(ureq::AgentBuilder::new()
        .tls_connector(Arc::new(tls))
        .timeout_connect(Duration::from_millis(550))
        .timeout_read(Duration::from_millis(900))
        .build())
}

fn poll_live_client_2999(agent: &ureq::Agent) -> Option<LiveMatchState> {
    let resp = agent
        .get("https://127.0.0.1:2999/liveclientdata/allgamedata")
        .call()
        .ok()?;
    let val: Value = serde_json::from_reader(resp.into_reader()).ok()?;

    let game_time = val
        .pointer("/gameData/gameTime")
        .and_then(|v| v.as_f64())
        .unwrap_or(0.0);

    let active = val.get("activePlayer")?;
    let level = active.get("level").and_then(|v| v.as_u64()).unwrap_or(1) as u32;
    let current_gold = active
        .get("currentGold")
        .and_then(|v| v.as_f64())
        .unwrap_or(0.0);
    let active_sum = active
        .get("summonerName")
        .and_then(|v| v.as_str())
        .unwrap_or("");
    let active_riot = active.get("riotId").and_then(|v| v.as_str()).unwrap_or("");

    let mut champ_raw_key = None;
    let mut purchased_item_ids = Vec::new();

    if let Some(players) = val.get("allPlayers").and_then(|v| v.as_array()) {
        for p in players {
            let p_sum = p.get("summonerName").and_then(|v| v.as_str()).unwrap_or("");
            let p_riot = p.get("riotId").and_then(|v| v.as_str()).unwrap_or("");
            let matches_me = (!active_sum.is_empty() && p_sum == active_sum)
                || (!active_riot.is_empty() && p_riot == active_riot);
            if matches_me || players.len() == 1 {
                let raw_name = p
                    .get("rawChampionName")
                    .and_then(|v| v.as_str())
                    .unwrap_or("");
                let stripped = raw_name.strip_prefix("game_character_displayname_").unwrap_or("");
                let fallback_name = p.get("championName").and_then(|v| v.as_str()).unwrap_or("");
                if !stripped.is_empty() {
                    champ_raw_key = Some(stripped.to_string());
                } else if !fallback_name.is_empty() {
                    champ_raw_key = Some(fallback_name.to_string());
                }

                if let Some(items) = p.get("items").and_then(|v| v.as_array()) {
                    for it in items {
                        if let Some(id) = it.get("itemID").and_then(|v| v.as_u64()) {
                            if id > 0 {
                                purchased_item_ids.push(id as u32);
                            }
                        }
                    }
                }
                break;
            }
        }
    }

    Some(LiveMatchState {
        phase: LivePhase::InGame,
        connected: true,
        source: "live-client-2999".to_string(),
        champ_raw_key,
        champion_num_id: None,
        bench_champion_num_ids: Vec::new(),
        level,
        current_gold,
        game_time_secs: game_time,
        purchased_item_ids,
    })
}

fn poll_lcu_lockfile(agent: &ureq::Agent, roots: &[PathBuf]) -> Option<LiveMatchState> {
    for root in roots {
        let lock_path = root.join("lockfile");
        let Ok(raw) = fs::read_to_string(&lock_path) else {
            continue;
        };
        let parts: Vec<&str> = raw.trim().split(':').collect();
        if parts.len() < 4 {
            continue;
        }
        let port = parts[2].trim();
        let password = parts[3].trim();
        let proto = parts
            .get(4)
            .map(|s| s.trim())
            .filter(|s| !s.is_empty())
            .unwrap_or("https");
        let base_uri = format!("{proto}://127.0.0.1:{port}");
        let auth = format!("Basic {}", BASE64.encode(format!("riot:{password}")));

        let Ok(phase_resp) = agent
            .get(&format!("{base_uri}/lol-gameflow/v1/gameflow-phase"))
            .set("Authorization", &auth)
            .call()
        else {
            continue;
        };
        let Ok(phase_str) = serde_json::from_reader::<_, String>(phase_resp.into_reader()) else {
            continue;
        };

        if phase_str == "ChampSelect" {
            let Ok(cs_resp) = agent
                .get(&format!("{base_uri}/lol-champ-select/v1/session"))
                .set("Authorization", &auth)
                .call()
            else {
                return Some(LiveMatchState {
                    phase: LivePhase::ChampSelect,
                    connected: true,
                    source: "lcu-lockfile".to_string(),
                    ..LiveMatchState::default()
                });
            };
            let Ok(cs) = serde_json::from_reader::<_, Value>(cs_resp.into_reader()) else {
                continue;
            };
            let local_cell = cs
                .get("localPlayerCellId")
                .and_then(|v| v.as_i64())
                .unwrap_or(-1);
            let mut chosen_num_id = None;
            if let Some(team) = cs.get("myTeam").and_then(|v| v.as_array()) {
                for tm in team {
                    let cell = tm.get("cellId").and_then(|v| v.as_i64()).unwrap_or(-99);
                    if cell == local_cell {
                        let cid = tm.get("championId").and_then(|v| v.as_u64()).unwrap_or(0);
                        let intent = tm
                            .get("championPickIntent")
                            .and_then(|v| v.as_u64())
                            .unwrap_or(0);
                        let effective = if cid > 0 { cid } else { intent };
                        if effective > 0 {
                            chosen_num_id = Some(effective as u32);
                        }
                        break;
                    }
                }
            }

            let mut bench = Vec::new();
            if let Some(arr) = cs.get("benchChampions").and_then(|v| v.as_array()) {
                for item in arr {
                    let id = item
                        .get("championId")
                        .and_then(|v| v.as_u64())
                        .or_else(|| item.as_u64())
                        .unwrap_or(0);
                    if id > 0 {
                        bench.push(id as u32);
                    }
                }
            }

            return Some(LiveMatchState {
                phase: LivePhase::ChampSelect,
                connected: true,
                source: "lcu-lockfile".to_string(),
                champ_raw_key: None,
                champion_num_id: chosen_num_id,
                bench_champion_num_ids: bench,
                level: 3,
                current_gold: 1400.0,
                game_time_secs: 0.0,
                purchased_item_ids: Vec::new(),
            });
        } else if !phase_str.is_empty() && phase_str != "None" {
            return Some(LiveMatchState {
                phase: LivePhase::Lobby,
                connected: false,
                source: format!("lcu:{phase_str}"),
                ..LiveMatchState::default()
            });
        }
    }
    None
}

fn poll_latest_r3dlog(roots: &[PathBuf]) -> Option<LiveMatchState> {
    let mut newest: Option<(SystemTime, PathBuf)> = None;
    let now = SystemTime::now();
    let max_age = Duration::from_secs(45 * 60);

    for root in roots {
        let logs_dir = root.join("Logs").join("GameLogs");
        let Ok(subs) = fs::read_dir(&logs_dir) else {
            continue;
        };
        for sub in subs.flatten() {
            let sub_path = sub.path();
            if !sub_path.is_dir() {
                continue;
            }
            let Ok(files) = fs::read_dir(&sub_path) else {
                continue;
            };
            for file in files.flatten() {
                let p = file.path();
                if !p
                    .file_name()
                    .and_then(|n| n.to_str())
                    .is_some_and(|n| n.ends_with("_r3dlog.txt"))
                {
                    continue;
                }
                if let Ok(meta) = file.metadata() {
                    if let Ok(mtime) = meta.modified() {
                        if now.duration_since(mtime).unwrap_or(max_age) <= max_age
                            && newest.as_ref().is_none_or(|(best_t, _)| mtime > *best_t)
                        {
                            newest = Some((mtime, p));
                        }
                    }
                }
            }
        }
    }

    let (_, log_path) = newest?;
    let content = fs::read_to_string(log_path).ok()?;
    let local_key = parse_r3dlog_local_champion(&content)?;
    Some(LiveMatchState {
        phase: LivePhase::LoadingScreen,
        connected: true,
        source: "r3dlog".to_string(),
        champ_raw_key: Some(local_key),
        champion_num_id: None,
        bench_champion_num_ids: Vec::new(),
        level: 3,
        current_gold: 1400.0,
        game_time_secs: 0.0,
        purchased_item_ids: Vec::new(),
    })
}

pub fn spawn_live_watcher(state_handle: Arc<Mutex<LiveMatchState>>, ctx: egui::Context) {
    thread::spawn(move || {
        let Ok(agent) = build_insecure_local_agent() else {
            return;
        };
        let mut tick: u64 = 0;
        let mut cached_roots = discover_league_roots();

        loop {
            if tick.is_multiple_of(15) {
                cached_roots = discover_league_roots();
            }
            tick = tick.wrapping_add(1);

            let next_state = poll_live_client_2999(&agent)
                .or_else(|| poll_lcu_lockfile(&agent, &cached_roots))
                .or_else(|| poll_latest_r3dlog(&cached_roots))
                .unwrap_or_default();

            let changed = {
                if let Ok(mut guard) = state_handle.lock() {
                    if *guard != next_state {
                        *guard = next_state;
                        true
                    } else {
                        false
                    }
                } else {
                    false
                }
            };

            if changed {
                ctx.request_repaint();
            }

            thread::sleep(Duration::from_secs(2));
        }
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn write_item_set_to_dir_creates_valid_json() {
        let base = std::env::temp_dir().join(format!(
            "aram_mayhem_test_itemset_{}",
            std::process::id()
        ));
        let _ = fs::remove_dir_all(&base);
        let blocks = vec![(
            "Bộ Trang Bị Chuẩn".to_string(),
            vec!["126697".to_string(), "6694".to_string(), "invalid".to_string()],
        )];

        let out = write_item_set_to_dir(&base, "Jayce", "Aram Mayhem: Jayce", &blocks)
            .expect("must write item set");
        assert!(out.exists());
        assert_eq!(
            out.file_name().and_then(|n| n.to_str()),
            Some("!!!aram-mayhem.json")
        );

        let raw = fs::read_to_string(&out).expect("read back json");
        let parsed: Value = serde_json::from_str(&raw).expect("valid json");
        assert_eq!(parsed["championKey"], "Jayce");
        assert_eq!(parsed["blocks"][0]["items"].as_array().map(|v| v.len()), Some(2));

        let _ = fs::remove_dir_all(&base);
    }

    #[test]
    fn parse_r3dlog_extracts_local_champ_and_skips_finished_games() {
        let active_log = "\
0001.10| OKAY| ROST| CONNECTION READY | TeamOrder 0) 'Ally#VN2' - Champion(Ashe)
0001.12| OKAY| ROST| CONNECTION READY | TeamOrder 1) 'Player#VN' **LOCAL** - Champion(Jayce)
0001.15| OKAY| ROST| CONNECTION READY | TeamChaos 0) 'Enemy#VN' - Champion(Lux)
";
        assert_eq!(
            parse_r3dlog_local_champion(active_log).as_deref(),
            Some("Jayce")
        );

        let finished_log = format!("{active_log}\n0910.00| OKAY| GAMESTATE_ENDGAME");
        assert_eq!(parse_r3dlog_local_champion(&finished_log), None);
    }
}
