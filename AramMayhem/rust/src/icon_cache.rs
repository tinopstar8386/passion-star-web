use std::collections::{HashMap, HashSet};
use std::fs;
use std::path::{Path, PathBuf};
use std::sync::{mpsc, Arc, Mutex};
use std::thread;
use std::time::Duration;

use egui::{ColorImage, Context, TextureHandle, TextureOptions};

struct IconJob {
    key: String,
    primary_url: String,
    fallback_url: Option<String>,
}

struct DecodedIcon {
    key: String,
    image: ColorImage,
}

pub struct IconCache {
    textures: HashMap<String, TextureHandle>,
    requested: HashSet<String>,
    job_tx: mpsc::Sender<IconJob>,
    done_rx: mpsc::Receiver<DecodedIcon>,
}

impl IconCache {
    pub fn new(ctx: Context) -> Self {
        let cache_dir = resolve_disk_cache_dir();
        let _ = fs::create_dir_all(&cache_dir);

        let (job_tx, job_rx) = mpsc::channel::<IconJob>();
        let (done_tx, done_rx) = mpsc::channel::<DecodedIcon>();
        let shared_rx = Arc::new(Mutex::new(job_rx));

        for _ in 0..3 {
            let rx = Arc::clone(&shared_rx);
            let tx = done_tx.clone();
            let dir = cache_dir.clone();
            let worker_ctx = ctx.clone();

            thread::spawn(move || {
                let agent = build_https_agent();

                loop {
                    let job = {
                        let Ok(guard) = rx.lock() else {
                            break;
                        };
                        match guard.recv() {
                            Ok(j) => j,
                            Err(_) => break,
                        }
                    };

                    if let Some(color_img) = load_or_fetch_icon(&agent, &dir, &job) {
                        if tx
                            .send(DecodedIcon {
                                key: job.key,
                                image: color_img,
                            })
                            .is_err()
                        {
                            break;
                        }
                        worker_ctx.request_repaint();
                    }
                }
            });
        }

        Self {
            textures: HashMap::new(),
            requested: HashSet::new(),
            job_tx,
            done_rx,
        }
    }

    /// Uploads any background-decoded textures onto the GPU. Call once per frame.
    pub fn poll_uploads(&mut self, ctx: &Context) {
        while let Ok(decoded) = self.done_rx.try_recv() {
            let handle =
                ctx.load_texture(decoded.key.clone(), decoded.image, TextureOptions::LINEAR);
            self.textures.insert(decoded.key, handle);
        }
    }

    pub fn get_or_request(
        &mut self,
        key: &str,
        primary_url: &str,
        fallback_url: Option<&str>,
    ) -> Option<egui::TextureId> {
        if let Some(handle) = self.textures.get(key) {
            return Some(handle.id());
        }
        if self.requested.insert(key.to_string()) {
            let _ = self.job_tx.send(IconJob {
                key: key.to_string(),
                primary_url: primary_url.to_string(),
                fallback_url: fallback_url.map(str::to_string),
            });
        }
        None
    }
}

fn resolve_disk_cache_dir() -> PathBuf {
    if let Ok(local_app_data) = std::env::var("LOCALAPPDATA") {
        return PathBuf::from(local_app_data)
            .join("AramMayhem")
            .join("icon_cache");
    }
    std::env::temp_dir().join("aram_mayhem_icon_cache")
}

fn sanitize_filename(key: &str) -> String {
    key.chars()
        .map(|c| {
            if c.is_ascii_alphanumeric() || c == '_' || c == '-' {
                c
            } else {
                '_'
            }
        })
        .collect()
}

fn build_https_agent() -> ureq::Agent {
    let mut builder = ureq::AgentBuilder::new()
        .timeout_connect(Duration::from_secs(4))
        .timeout_read(Duration::from_secs(6));
    if let Ok(tls) = native_tls::TlsConnector::new() {
        builder = builder.tls_connector(Arc::new(tls));
    }
    builder.build()
}

fn fetch_bytes(agent: &ureq::Agent, url: &str) -> Option<Vec<u8>> {
    let resp = agent
        .get(url)
        .set(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36",
        )
        .call()
        .ok()?;
    if resp.status() != 200 {
        return None;
    }
    let mut bytes = Vec::with_capacity(8192);
    use std::io::Read;
    if resp.into_reader().take(2 * 1024 * 1024).read_to_end(&mut bytes).is_err() {
        return None;
    }
    if bytes.is_empty() {
        return None;
    }
    Some(bytes)
}

fn decode_color_image(bytes: &[u8]) -> Option<ColorImage> {
    let dyn_img = image::load_from_memory(bytes).ok()?;
    let rgba = dyn_img.to_rgba8();
    let size = [rgba.width() as usize, rgba.height() as usize];
    Some(ColorImage::from_rgba_unmultiplied(size, rgba.as_raw()))
}

fn load_or_fetch_icon(agent: &ureq::Agent, cache_dir: &Path, job: &IconJob) -> Option<ColorImage> {
    let cached_path = cache_dir.join(format!("{}.img", sanitize_filename(&job.key)));
    if let Ok(disk_bytes) = fs::read(&cached_path) {
        if let Some(img) = decode_color_image(&disk_bytes) {
            return Some(img);
        }
    }

    let fetched = fetch_bytes(agent, &job.primary_url)
        .or_else(|| job.fallback_url.as_deref().and_then(|u| fetch_bytes(agent, u)));

    if let Some(bytes) = fetched {
        if let Some(img) = decode_color_image(&bytes) {
            let _ = fs::write(&cached_path, &bytes);
            return Some(img);
        }
    }
    None
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn native_tls_initializes_cleanly() {
        assert!(native_tls::TlsConnector::new().is_ok());
    }

    #[test]
    fn sanitize_filename_replaces_unsafe_chars() {
        assert_eq!(sanitize_filename("champ/Jayce:1"), "champ_Jayce_1");
    }
}
