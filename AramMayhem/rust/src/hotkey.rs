use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};
use std::sync::{mpsc, Arc, Mutex};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum HotkeyPreset {
    AltSpace,
    AltX,
    F8,
}

impl HotkeyPreset {
    pub const ALL: [HotkeyPreset; 3] = [Self::AltSpace, Self::AltX, Self::F8];

    pub fn label(self) -> &'static str {
        match self {
            Self::AltSpace => "Alt+Space",
            Self::AltX => "Alt+X",
            Self::F8 => "F8",
        }
    }

    pub fn next(self) -> Self {
        match self {
            Self::AltSpace => Self::AltX,
            Self::AltX => Self::F8,
            Self::F8 => Self::AltSpace,
        }
    }

    pub fn modifiers_and_vk(self) -> (u32, u32) {
        const MOD_ALT: u32 = 0x0001;
        const MOD_NOREPEAT: u32 = 0x4000;
        const VK_SPACE: u32 = 0x20;
        const VK_X: u32 = 0x58;
        const VK_F8: u32 = 0x77;

        match self {
            Self::AltSpace => (MOD_ALT | MOD_NOREPEAT, VK_SPACE),
            Self::AltX => (MOD_ALT | MOD_NOREPEAT, VK_X),
            Self::F8 => (MOD_NOREPEAT, VK_F8),
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum HotkeyEvent {
    OverlayOpened,
    OverlayDismissed,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct WinRect {
    pub left: i32,
    pub top: i32,
    pub right: i32,
    pub bottom: i32,
}

pub fn compute_overlay_rect(work: WinRect) -> WinRect {
    let work_w = (work.right - work.left).max(400);
    let work_h = (work.bottom - work.top).max(520);
    let target_w = 440.min((work_w - 24).max(380));
    let target_h = 800.min((work_h - 32).max(520));
    let left = (work.right - target_w - 14).max(work.left + 8);
    let top = (work.top + (work_h - target_h) / 2).max(work.top + 8);
    WinRect {
        left,
        top,
        right: left + target_w,
        bottom: top + target_h,
    }
}

pub fn compute_centered_normal_rect(work: WinRect) -> WinRect {
    let work_w = (work.right - work.left).max(600);
    let work_h = (work.bottom - work.top).max(560);
    let w = 1360.min(work_w - 24);
    let h = 840.min(work_h - 24);
    let left = work.left + (work_w - w) / 2;
    let top = work.top + (work_h - h) / 2;
    WinRect {
        left,
        top,
        right: left + w,
        bottom: top + h,
    }
}

#[derive(Default)]
struct OverlayWindowState {
    in_overlay: bool,
    prev_hwnd: isize,
    saved_normal_rect: Option<WinRect>,
}

pub struct HotkeyManager {
    event_rx: mpsc::Receiver<HotkeyEvent>,
    desired_preset: Arc<Mutex<HotkeyPreset>>,
    active_preset: Arc<Mutex<Option<HotkeyPreset>>>,
    win_state: Arc<Mutex<OverlayWindowState>>,
    thread_id: Arc<AtomicU32>,
    running: Arc<AtomicBool>,
}

impl HotkeyManager {
    pub fn spawn(egui_ctx: egui::Context) -> Self {
        let (event_tx, event_rx) = mpsc::channel();
        let desired_preset = Arc::new(Mutex::new(HotkeyPreset::AltSpace));
        let active_preset = Arc::new(Mutex::new(None));
        let win_state = Arc::new(Mutex::new(OverlayWindowState::default()));
        let thread_id = Arc::new(AtomicU32::new(0));
        let running = Arc::new(AtomicBool::new(true));

        win_impl::spawn_hotkey_thread(
            egui_ctx,
            event_tx,
            Arc::clone(&desired_preset),
            Arc::clone(&active_preset),
            Arc::clone(&win_state),
            Arc::clone(&thread_id),
            Arc::clone(&running),
        );

        Self {
            event_rx,
            desired_preset,
            active_preset,
            win_state,
            thread_id,
            running,
        }
    }

    pub fn poll_event(&self) -> Option<HotkeyEvent> {
        self.event_rx.try_recv().ok()
    }

    pub fn active_preset(&self) -> Option<HotkeyPreset> {
        self.active_preset.lock().ok().and_then(|g| *g)
    }

    pub fn set_preset(&self, preset: HotkeyPreset) {
        if let Ok(mut guard) = self.desired_preset.lock() {
            *guard = preset;
        }
        win_impl::post_thread_cmd(&self.thread_id, win_impl::WM_REBIND_HOTKEY, 0);
    }

    pub fn trigger_open_overlay(&self) {
        win_impl::post_thread_cmd(&self.thread_id, win_impl::WM_OPEN_OVERLAY, 0);
    }

    pub fn trigger_dismiss_overlay(&self) {
        win_impl::post_thread_cmd(&self.thread_id, win_impl::WM_DISMISS_OVERLAY, 0);
    }

    pub fn trigger_restore_normal(&self, keep_topmost: bool) {
        win_impl::post_thread_cmd(
            &self.thread_id,
            win_impl::WM_RESTORE_NORMAL,
            usize::from(keep_topmost),
        );
    }

    pub fn mark_normal_mode(&self) {
        if let Ok(mut guard) = self.win_state.lock() {
            guard.in_overlay = false;
        }
    }
}

impl Drop for HotkeyManager {
    fn drop(&mut self) {
        self.running.store(false, Ordering::Release);
        win_impl::post_thread_cmd(&self.thread_id, win_impl::WM_QUIT, 0);
    }
}

#[cfg(windows)]
mod win_impl {
    use std::ffi::c_void;
    use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};
    use std::sync::{mpsc, Arc, Mutex};
    use std::thread;

    use super::{
        compute_centered_normal_rect, compute_overlay_rect, HotkeyEvent, HotkeyPreset,
        OverlayWindowState, WinRect,
    };

    const HOTKEY_ID: i32 = 1;
    const WM_HOTKEY: u32 = 0x0312;
    const WM_APP: u32 = 0x8000;
    pub const WM_QUIT: u32 = 0x0012;
    pub const WM_REBIND_HOTKEY: u32 = WM_APP + 1;
    pub const WM_OPEN_OVERLAY: u32 = WM_APP + 2;
    pub const WM_DISMISS_OVERLAY: u32 = WM_APP + 3;
    pub const WM_RESTORE_NORMAL: u32 = WM_APP + 4;

    const SPI_GETWORKAREA: u32 = 0x0030;
    const SW_RESTORE: i32 = 9;
    const SW_MINIMIZE: i32 = 6;
    const HWND_TOPMOST: isize = -1;
    const HWND_NOTOPMOST: isize = -2;
    const SWP_SHOWWINDOW: u32 = 0x0040;
    const PM_NOREMOVE: u32 = 0x0000;

    #[repr(C)]
    #[derive(Clone, Copy)]
    struct Rect {
        left: i32,
        top: i32,
        right: i32,
        bottom: i32,
    }

    #[repr(C)]
    #[derive(Clone, Copy)]
    struct Point {
        x: i32,
        y: i32,
    }

    #[repr(C)]
    struct Msg {
        hwnd: isize,
        message: u32,
        w_param: usize,
        l_param: isize,
        time: u32,
        pt: Point,
    }

    struct EnumSearch {
        pid: u32,
        found_hwnd: isize,
    }

    #[link(name = "user32")]
    extern "system" {
        fn RegisterHotKey(hwnd: isize, id: i32, fs_modifiers: u32, vk: u32) -> i32;
        fn UnregisterHotKey(hwnd: isize, id: i32) -> i32;
        fn GetMessageW(lp_msg: *mut Msg, hwnd: isize, min_filter: u32, max_filter: u32) -> i32;
        fn PeekMessageW(
            lp_msg: *mut Msg,
            hwnd: isize,
            min_filter: u32,
            max_filter: u32,
            remove_msg: u32,
        ) -> i32;
        fn PostThreadMessageW(id_thread: u32, msg: u32, w_param: usize, l_param: isize) -> i32;
        fn EnumWindows(
            lp_enum_func: unsafe extern "system" fn(isize, *mut c_void) -> i32,
            l_param: *mut c_void,
        ) -> i32;
        fn GetWindowThreadProcessId(hwnd: isize, lpdw_process_id: *mut u32) -> u32;
        fn GetWindowTextW(hwnd: isize, lp_string: *mut u16, max_count: i32) -> i32;
        fn GetForegroundWindow() -> isize;
        fn IsIconic(hwnd: isize) -> i32;
        fn ShowWindow(hwnd: isize, n_cmd_show: i32) -> i32;
        fn GetWindowRect(hwnd: isize, lp_rect: *mut Rect) -> i32;
        fn SetWindowPos(
            hwnd: isize,
            hwnd_insert_after: isize,
            x: i32,
            y: i32,
            cx: i32,
            cy: i32,
            u_flags: u32,
        ) -> i32;
        fn SetForegroundWindow(hwnd: isize) -> i32;
        fn BringWindowToTop(hwnd: isize) -> i32;
        fn AttachThreadInput(id_attach: u32, id_attach_to: u32, f_attach: i32) -> i32;
        fn SystemParametersInfoW(
            ui_action: u32,
            ui_param: u32,
            pv_param: *mut c_void,
            f_win_ini: u32,
        ) -> i32;
    }

    #[link(name = "kernel32")]
    extern "system" {
        fn GetCurrentThreadId() -> u32;
        fn GetCurrentProcessId() -> u32;
    }

    unsafe extern "system" fn enum_windows_cb(hwnd: isize, l_param: *mut c_void) -> i32 {
        let search = &mut *(l_param as *mut EnumSearch);
        let mut win_pid: u32 = 0;
        GetWindowThreadProcessId(hwnd, &mut win_pid);
        if win_pid != search.pid {
            return 1;
        }
        let mut buf = [0u16; 128];
        let len = GetWindowTextW(hwnd, buf.as_mut_ptr(), buf.len() as i32);
        if len > 0 {
            let title = String::from_utf16_lossy(&buf[..len as usize]);
            if title.contains("Aram Mayhem") {
                search.found_hwnd = hwnd;
                return 0;
            }
        }
        1
    }

    fn find_own_window() -> Option<isize> {
        let mut search = EnumSearch {
            pid: unsafe { GetCurrentProcessId() },
            found_hwnd: 0,
        };
        unsafe {
            EnumWindows(
                enum_windows_cb,
                (&mut search as *mut EnumSearch).cast::<c_void>(),
            );
        }
        (search.found_hwnd != 0).then_some(search.found_hwnd)
    }

    fn query_work_area() -> WinRect {
        let mut r = Rect {
            left: 0,
            top: 0,
            right: 1920,
            bottom: 1040,
        };
        unsafe {
            SystemParametersInfoW(
                SPI_GETWORKAREA,
                0,
                (&mut r as *mut Rect).cast::<c_void>(),
                0,
            );
        }
        WinRect {
            left: r.left,
            top: r.top,
            right: r.right,
            bottom: r.bottom,
        }
    }

    fn force_foreground(target_hwnd: isize) {
        if target_hwnd == 0 {
            return;
        }
        unsafe {
            let fg = GetForegroundWindow();
            let cur_tid = GetCurrentThreadId();
            let fg_tid = if fg != 0 {
                GetWindowThreadProcessId(fg, std::ptr::null_mut())
            } else {
                0
            };
            let attached = fg_tid != 0 && fg_tid != cur_tid && AttachThreadInput(cur_tid, fg_tid, 1) != 0;
            BringWindowToTop(target_hwnd);
            SetForegroundWindow(target_hwnd);
            if attached {
                AttachThreadInput(cur_tid, fg_tid, 0);
            }
        }
    }

    fn open_quick_overlay(win_state: &Arc<Mutex<OverlayWindowState>>, own_hwnd: isize) {
        let fg = unsafe { GetForegroundWindow() };
        if let Ok(mut guard) = win_state.lock() {
            if fg != 0 && fg != own_hwnd {
                guard.prev_hwnd = fg;
            }
            if !guard.in_overlay && unsafe { IsIconic(own_hwnd) } == 0 {
                let mut cur = Rect {
                    left: 0,
                    top: 0,
                    right: 0,
                    bottom: 0,
                };
                if unsafe { GetWindowRect(own_hwnd, &mut cur) } != 0
                    && (cur.right - cur.left) >= 600
                {
                    guard.saved_normal_rect = Some(WinRect {
                        left: cur.left,
                        top: cur.top,
                        right: cur.right,
                        bottom: cur.bottom,
                    });
                }
            }
            guard.in_overlay = true;
        }

        let target = compute_overlay_rect(query_work_area());
        unsafe {
            ShowWindow(own_hwnd, SW_RESTORE);
            SetWindowPos(
                own_hwnd,
                HWND_TOPMOST,
                target.left,
                target.top,
                target.right - target.left,
                target.bottom - target.top,
                SWP_SHOWWINDOW,
            );
        }
        force_foreground(own_hwnd);
    }

    fn dismiss_quick_overlay(win_state: &Arc<Mutex<OverlayWindowState>>, own_hwnd: isize) {
        let prev = if let Ok(mut guard) = win_state.lock() {
            guard.in_overlay = false;
            guard.prev_hwnd
        } else {
            0
        };

        unsafe {
            ShowWindow(own_hwnd, SW_MINIMIZE);
        }
        if prev != 0 && prev != own_hwnd {
            force_foreground(prev);
        }
    }

    fn restore_normal_desktop(
        win_state: &Arc<Mutex<OverlayWindowState>>,
        own_hwnd: isize,
        keep_topmost: bool,
    ) {
        let target = if let Ok(mut guard) = win_state.lock() {
            guard.in_overlay = false;
            guard
                .saved_normal_rect
                .unwrap_or_else(|| compute_centered_normal_rect(query_work_area()))
        } else {
            compute_centered_normal_rect(query_work_area())
        };

        let z_after = if keep_topmost {
            HWND_TOPMOST
        } else {
            HWND_NOTOPMOST
        };
        unsafe {
            ShowWindow(own_hwnd, SW_RESTORE);
            SetWindowPos(
                own_hwnd,
                z_after,
                target.left,
                target.top,
                target.right - target.left,
                target.bottom - target.top,
                SWP_SHOWWINDOW,
            );
        }
        force_foreground(own_hwnd);
    }

    fn register_with_fallback(desired: HotkeyPreset) -> Option<HotkeyPreset> {
        let mut order = Vec::with_capacity(HotkeyPreset::ALL.len());
        order.push(desired);
        for candidate in HotkeyPreset::ALL {
            if candidate != desired {
                order.push(candidate);
            }
        }
        for preset in order {
            let (mods, vk) = preset.modifiers_and_vk();
            if unsafe { RegisterHotKey(0, HOTKEY_ID, mods, vk) } != 0 {
                return Some(preset);
            }
        }
        None
    }

    pub fn post_thread_cmd(thread_id: &AtomicU32, msg: u32, w_param: usize) {
        let tid = thread_id.load(Ordering::Acquire);
        if tid != 0 {
            unsafe {
                PostThreadMessageW(tid, msg, w_param, 0);
            }
        }
    }

    pub fn spawn_hotkey_thread(
        egui_ctx: egui::Context,
        event_tx: mpsc::Sender<HotkeyEvent>,
        desired_preset: Arc<Mutex<HotkeyPreset>>,
        active_preset: Arc<Mutex<Option<HotkeyPreset>>>,
        win_state: Arc<Mutex<OverlayWindowState>>,
        thread_id: Arc<AtomicU32>,
        running: Arc<AtomicBool>,
    ) {
        thread::spawn(move || {
            let tid = unsafe { GetCurrentThreadId() };
            thread_id.store(tid, Ordering::Release);

            let mut msg = Msg {
                hwnd: 0,
                message: 0,
                w_param: 0,
                l_param: 0,
                time: 0,
                pt: Point { x: 0, y: 0 },
            };
            unsafe {
                PeekMessageW(&mut msg, 0, 0, 0, PM_NOREMOVE);
            }

            let initial = desired_preset
                .lock()
                .map(|g| *g)
                .unwrap_or(HotkeyPreset::AltSpace);
            let registered = register_with_fallback(initial);
            if let Ok(mut guard) = active_preset.lock() {
                *guard = registered;
            }
            egui_ctx.request_repaint();

            while running.load(Ordering::Acquire) {
                let status = unsafe { GetMessageW(&mut msg, 0, 0, 0) };
                if status <= 0 {
                    break;
                }
                match msg.message {
                    WM_HOTKEY => {
                        if let Some(own_hwnd) = find_own_window() {
                            let is_active_front = unsafe {
                                IsIconic(own_hwnd) == 0 && GetForegroundWindow() == own_hwnd
                            };
                            if is_active_front {
                                dismiss_quick_overlay(&win_state, own_hwnd);
                                let _ = event_tx.send(HotkeyEvent::OverlayDismissed);
                            } else {
                                open_quick_overlay(&win_state, own_hwnd);
                                let _ = event_tx.send(HotkeyEvent::OverlayOpened);
                            }
                            egui_ctx.request_repaint();
                        }
                    }
                    WM_REBIND_HOTKEY => {
                        unsafe {
                            UnregisterHotKey(0, HOTKEY_ID);
                        }
                        let wanted = desired_preset
                            .lock()
                            .map(|g| *g)
                            .unwrap_or(HotkeyPreset::AltSpace);
                        let (mods, vk) = wanted.modifiers_and_vk();
                        let bound = if unsafe { RegisterHotKey(0, HOTKEY_ID, mods, vk) } != 0 {
                            Some(wanted)
                        } else {
                            register_with_fallback(wanted)
                        };
                        if let Ok(mut guard) = active_preset.lock() {
                            *guard = bound;
                        }
                        egui_ctx.request_repaint();
                    }
                    WM_OPEN_OVERLAY => {
                        if let Some(own_hwnd) = find_own_window() {
                            open_quick_overlay(&win_state, own_hwnd);
                            let _ = event_tx.send(HotkeyEvent::OverlayOpened);
                            egui_ctx.request_repaint();
                        }
                    }
                    WM_DISMISS_OVERLAY => {
                        if let Some(own_hwnd) = find_own_window() {
                            dismiss_quick_overlay(&win_state, own_hwnd);
                            let _ = event_tx.send(HotkeyEvent::OverlayDismissed);
                            egui_ctx.request_repaint();
                        }
                    }
                    WM_RESTORE_NORMAL => {
                        if let Some(own_hwnd) = find_own_window() {
                            let keep_topmost = msg.w_param != 0;
                            restore_normal_desktop(&win_state, own_hwnd, keep_topmost);
                            let _ = event_tx.send(HotkeyEvent::OverlayDismissed);
                            egui_ctx.request_repaint();
                        }
                    }
                    _ => {}
                }
            }

            unsafe {
                UnregisterHotKey(0, HOTKEY_ID);
            }
        });
    }
}

#[cfg(not(windows))]
mod win_impl {
    use std::sync::atomic::{AtomicBool, AtomicU32};
    use std::sync::{mpsc, Arc, Mutex};

    use super::{HotkeyEvent, HotkeyPreset, OverlayWindowState};

    pub const WM_QUIT: u32 = 0x0012;
    pub const WM_REBIND_HOTKEY: u32 = 0x8001;
    pub const WM_OPEN_OVERLAY: u32 = 0x8002;
    pub const WM_DISMISS_OVERLAY: u32 = 0x8003;
    pub const WM_RESTORE_NORMAL: u32 = 0x8004;

    pub fn post_thread_cmd(_thread_id: &AtomicU32, _msg: u32, _w_param: usize) {}

    pub fn spawn_hotkey_thread(
        _egui_ctx: egui::Context,
        _event_tx: mpsc::Sender<HotkeyEvent>,
        _desired_preset: Arc<Mutex<HotkeyPreset>>,
        _active_preset: Arc<Mutex<Option<HotkeyPreset>>>,
        _win_state: Arc<Mutex<OverlayWindowState>>,
        _thread_id: Arc<AtomicU32>,
        _running: Arc<AtomicBool>,
    ) {
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn preset_modifiers_and_vk_match_win32_codes() {
        assert_eq!(
            HotkeyPreset::AltSpace.modifiers_and_vk(),
            (0x0001 | 0x4000, 0x20)
        );
        assert_eq!(
            HotkeyPreset::AltX.modifiers_and_vk(),
            (0x0001 | 0x4000, 0x58)
        );
        assert_eq!(HotkeyPreset::F8.modifiers_and_vk(), (0x4000, 0x77));
    }

    #[test]
    fn compute_overlay_rect_docks_cleanly_across_resolutions() {
        for work in [
            WinRect {
                left: 0,
                top: 0,
                right: 1920,
                bottom: 1040,
            },
            WinRect {
                left: 0,
                top: 0,
                right: 2560,
                bottom: 1400,
            },
            WinRect {
                left: 0,
                top: 0,
                right: 1280,
                bottom: 680,
            },
        ] {
            let r = compute_overlay_rect(work);
            assert!(r.left >= work.left + 8);
            assert!(r.right <= work.right);
            assert!(r.top >= work.top + 8);
            assert!(r.bottom <= work.bottom);
            assert_eq!(r.right - r.left, 440);
            assert!((r.bottom - r.top) >= 520);
            assert!((r.bottom - r.top) <= 800);
        }
    }
}
