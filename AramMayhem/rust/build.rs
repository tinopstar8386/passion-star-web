use std::env;
use std::fs;
use std::path::PathBuf;

fn find_tool_in_rustup(name: &str) -> Option<PathBuf> {
    let mut candidates = Vec::new();

    if let Some(userprofile) = env::var_os("USERPROFILE").map(PathBuf::from) {
        candidates.push(userprofile.join(".rustup").join("w64devkit").join("bin").join(name));
    }

    if let Some(rustc) = env::var_os("RUSTC").map(PathBuf::from) {
        if let Some(toolchain_dir) = rustc.parent().and_then(|p| p.parent()) {
            let target = env::var("TARGET").unwrap_or_else(|_| "x86_64-pc-windows-gnu".to_string());
            let bin_root = toolchain_dir.join("lib").join("rustlib").join(&target).join("bin");
            candidates.push(bin_root.join(name));
            candidates.push(bin_root.join("self-contained").join(name));
            candidates.push(bin_root.join("gcc-ld").join(name));
        }
    }

    if let Some(path_env) = env::var_os("PATH") {
        for dir in env::split_paths(&path_env) {
            candidates.push(dir.join(name));
        }
    }

    candidates.into_iter().find(|p| p.exists())
}

fn main() {
    if env::var("CARGO_CFG_TARGET_OS").as_deref() != Ok("windows") {
        return;
    }

    let manifest_dir = PathBuf::from(env::var("CARGO_MANIFEST_DIR").unwrap_or_else(|_| ".".into()));
    let icon_src = manifest_dir.join("..").join("assets").join("icon.ico");
    println!("cargo:rerun-if-changed={}", icon_src.display());

    // GNU windres splits `-I` include paths on spaces (e.g. "Passion Star Code").
    // Stage the .ico and build artifacts in a space-free temp directory before calling winresource.
    let stage_dir = env::temp_dir().join("aram_mayhem_res");
    let _ = fs::create_dir_all(&stage_dir);
    println!(
        "cargo:rerun-if-changed={}",
        stage_dir.join("main_res.o").display()
    );
    let icon_stage = stage_dir.join("icon.ico");

    let mut res = winresource::WindowsResource::new();
    if icon_src.exists() && fs::copy(&icon_src, &icon_stage).is_ok() {
        res.set_icon(&icon_stage.to_string_lossy());
    }
    res.set_output_directory(&stage_dir.to_string_lossy());
    res.set("ProductName", "Aram Mayhem");
    res.set("FileDescription", "Aram Mayhem");
    res.set("CompanyName", "Passion Star");
    res.set("InternalName", "AramMayhem");
    res.set("OriginalFilename", "AramMayhem.exe");

    for name in ["windres.exe", "x86_64-w64-mingw32-windres.exe", "llvm-windres.exe"] {
        if let Some(p) = find_tool_in_rustup(name) {
            if let Some(dir) = p.parent() {
                res.set_toolkit_path(&dir.to_string_lossy());
            }
            res.set_windres_path(&p.to_string_lossy());
            break;
        }
    }

    for name in ["ar.exe", "x86_64-w64-mingw32-ar.exe", "llvm-ar.exe"] {
        if let Some(p) = find_tool_in_rustup(name) {
            res.set_ar_path(&p.to_string_lossy());
            break;
        }
    }

    env::set_var("CARGO_MANIFEST_DIR", &stage_dir);
    if let Err(err) = res.compile() {
        panic!("Failed to embed Windows PE icon/version resources: {err}");
    }
}
