/* ============================================================================
   PASSION STAR — 2FA VAULT PRO v2 ENGINE
   Kiến trúc Zero-Trust Client:
   - Không chứa mật mã cứng hay hash ở frontend
   - Phiên HMAC Token giữ hoàn toàn trong RAM (closure)
   - Tìm kiếm tức thì xuyên suốt 6 bảng Google Sheet
   - Live TOTP thuần JS + Polling OTP Email + Quản lý Thiết bị [TẠM]
   - 100% Custom Dropdown Popover / Bottom Sheet (0 thẻ <select>)
   ============================================================================ */

(function () {
    'use strict';

    // =========================================================================
    // 1. HẰNG SỐ & CẤU HÌNH HỆ THỐNG
    // =========================================================================
    const API_ENDPOINT = '/api/proxy';

    const VAULT_SHEETS = [
        { id: 'ALL', label: 'Tất cả 6 bảng', short: 'Tất cả', icon: 'fa-layer-group', active: true },
        { id: 'Passion Star', label: 'Passion Star', short: 'Passion Star', icon: 'fa-star', active: true },
        { id: 'Prime Radiant', label: 'Prime Radiant', short: 'Prime Radiant', icon: 'fa-gem', active: true },
        { id: 'Idol Team', label: 'Idol Team', short: 'Idol Team', icon: 'fa-users', active: true },
        { id: 'Acc Idol mới', label: 'Acc Idol mới', short: 'Acc mới', icon: 'fa-user-plus', active: true },
        { id: 'Velion', label: 'Velion', short: 'Velion', icon: 'fa-microchip', active: true },
        { id: 'Acc Idol Retire', label: 'Acc Idol Retire', short: 'Retire', icon: 'fa-box-archive', active: false }
    ];

    const SHEET_NAMES_ONLY = VAULT_SHEETS.filter((s) => s.id !== 'ALL').map((s) => s.id);
    const ACTIVE_SHEET_NAMES = VAULT_SHEETS.filter((s) => s.id !== 'ALL' && s.active).map((s) => s.id);

    const DEFAULT_DEVICES = [
        'iPhone 18 Pro Max', 'iPhone 18 Pro', 'iPhone 18', 'iPhone Duo',
        'iPhone 17 Pro Max', 'iPhone 17 Pro', 'iPhone 17', 'iPhone Air', 'iPhone 17e',
        'iPhone 16 Pro Max', 'iPhone 16 Pro', 'iPhone 16 Plus', 'iPhone 16', 'iPhone 16e',
        'iPhone 15 Pro Max', 'iPhone 15 Pro', 'iPhone 15 Plus', 'iPhone 15',
        'iPhone 14 Pro Max', 'iPhone 14 Pro', 'iPhone 14 Plus', 'iPhone 14',
        'iPhone 13 Pro Max', 'iPhone 13 Pro', 'iPhone 13',
        'iPhone 12 Pro Max', 'iPhone 12 Pro', 'iPhone 12',
        'iPhone 11 Pro Max', 'iPhone 11 Pro', 'iPhone 11',
        'iPhone XS Max', 'iPhone XS',
        'iPad mini (A17 Pro)', 'iPad Pro 11" (M4)', 'iPad Pro 13" (M4)',
        'Galaxy S25 Ultra', 'Galaxy S24 Ultra', 'Galaxy S23 Ultra', 'Galaxy S22 Ultra',
        'Samsung Galaxy Note 10+', 'Samsung Galaxy A05s',
        'Xiaomi 11T', 'Redmi Note 15 Pro 5G', 'Redmi Note 14', 'Redmi Note 11 Pro',
        'Oppo Find X6 Pro', 'Oppo A6 Pro', 'Vivo V2111',
        'Chrome', 'PC / Máy tính MC', 'MacBook'
    ];

    const HOLDER_OPTIONS = [
        { value: 'all', label: 'Tất cả người giữ máy', dot: '#64748b' },
        { value: '__temp__', label: 'Có thiết bị [TẠM]', dot: '#f59e0b' },
        { value: 'gavin', label: 'Gavin', dot: '#10b981' },
        { value: 'tino', label: 'Tino', dot: '#0ea5e9' },
        { value: 'minter', label: 'Minter', dot: '#14b8a6' },
        { value: 'yumi', label: 'Yumi', dot: '#ec4899' },
        { value: 'mandy', label: 'Mandy', dot: '#f97316' },
        { value: 'súp', label: 'Súp', dot: '#06b6d4' },
        { value: 'randy', label: 'Randy', dot: '#3b82f6' },
        { value: 'toby', label: 'Toby', dot: '#84cc16' },
        { value: 'kun', label: 'Kun', dot: '#eab308' },
        { value: 'ken', label: 'Ken', dot: '#f43f5e' },
        { value: 'idol', label: 'Idol giữ trực tiếp', dot: '#22c55e' },
        { value: 'trly', label: 'Trợ lí giữ máy', dot: '#38bdf8' }
    ];

    const STAFF_ROLE_SUGGESTIONS = [
        'Idol', 'Trly', 'Gavin', 'Tino', 'Minter', 'Yumi', 'Mandy', 'Súp',
        'Randy', 'Toby', 'Kun', 'Ken', 'MC', 'Máy tính MC', 'Trly Vận Hành'
    ];

    const DEFAULT_STAFF_DEVICE_MAP = {
        'Gavin': ['iPhone 17 Pro', 'iPhone XS'],
        'Tino': ['iPhone 12 Pro Max', 'iPhone XS'],
        'Minter': ['iPhone XS', 'iPad mini (A17 Pro)'],
        'Yumi': ['iPhone 15 Plus'],
        'Mandy': ['iPhone 16 Pro Max'],
        'Súp': ['iPhone 16'],
        'Randy': ['iPhone 14 Pro Max'],
        'MC Randy': ['iPhone 14 Pro Max'],
        'Toby': ['Xiaomi 11T'],
        'MC Toby': ['Xiaomi 11T'],
        'Kun': ['Galaxy S22 Ultra'],
        'Tyson': ['iPhone 15 Pro Max'],
        'Naul': ['iPhone 15 Pro Max'],
        'Diva': ['iPhone 15 Pro Max'],
        'Công Minh': ['iPhone 15 Pro Max'],
        'Chubi': ['iPhone 15 Pro Max'],
        'Trly Vận Hành': ['iPhone 15 Pro Max'],
        'Máy tính MC': ['Chrome'],
        'MC': ['iPhone 15 Pro Max', 'iPhone 14 Pro Max', 'Xiaomi 11T', 'Chrome'],
        'Idol': ['iPhone 16 Pro Max', 'iPhone 15 Pro Max', 'iPhone 14 Pro Max', 'iPhone 13 Pro Max'],
        'Trly': ['iPhone 15 Pro Max', 'iPhone 14 Pro Max', 'iPhone 13 Pro Max']
    };

    const PRE_VERIFIED_FORWARD_EMAILS = {
        'pstp0004@gmail.com': { hasMail: true, code: 'Đã kết nối' },
        'pstn0035@gmail.com': { hasMail: true, code: 'Đã kết nối' },
        'pstn0032@gmail.com': { hasMail: true, code: 'Đã kết nối' },
        'pstn0037@gmail.com': { hasMail: true, code: 'Đã kết nối' },
        'pstn0030@gmail.com': { hasMail: true, code: 'Đã kết nối' },
        'pstn0059@gmail.com': { hasMail: true, code: 'Đã kết nối' },
        'pstnn0034@outlook.com': { hasMail: true, code: 'Đã kết nối' },
        'pstn0036@gmail.com': { hasMail: true, code: 'Đã kết nối' },
        'pstn0064@outlook.com': { hasMail: true, code: 'Đã kết nối' },
        'stou38089@outlook.com': { hasMail: true, code: 'Đã kết nối' },
        'pstn0073@gmail.com': { hasMail: true, code: 'Đã kết nối' },
        'pstn0083@outlook.com': { hasMail: true, code: 'Đã kết nối' },
        'pstn0067@gmail.com': { hasMail: true, code: 'Đã kết nối' },
        'stou38091@outlook.com': { hasMail: true, code: 'Đã kết nối' },
        'stou38085@outlook.com': { hasMail: true, code: 'Đã kết nối' }
    };

    const STORAGE_KEYS = {
        FORWARD_CACHE: 'forward_mail_status_cache',
        TEMP_ALARMS: 'passion_temp_device_alarms',
        TEMP_ALARMS_DELETED: 'passion_temp_device_alarms_deleted',
        OTP_HISTORY: 'passion_mail_otp_history_v2',
        LOGIN_DEVICE_HISTORY: 'passion_login_device_mail_history_v1',
        DEVICE_LOGS: 'device_audit_logs_local',
        SETTINGS: 'passion_2fa_pro_settings_v2',
        CLIENT_ID: 'passion_vault_client_id',
        PASSKEY_DEVICE: 'passion_2fa_pro_passkey_v1',
        STEALTH_DEVICE: 'passion_2fa_pro_stealth_v1',
        TIKTOK_OVERRIDES: 'passion_2fa_pro_tiktok_overrides_v1',
        ENCRYPTED_CACHE: 'passion_2fa_pro_enc_cache_v1'
    };

    const ONE_DAY_MS = 24 * 60 * 60 * 1000;
    const CLIPBOARD_CLEAR_SEC = 30;
    const SECRET_AUTO_HIDE_MS = 15000;

    // =========================================================================
    // 2. TRẠNG THÁI BẢO MẬT TRONG RAM (KHÔNG LỘ RA WINDOW)
    // =========================================================================
    let vaultSessionToken = '';
    let vaultTokenExpiresAt = 0;
    let vaultCacheKeyB64 = '';
    let vaultCryptoKey = null;
    let lastAppliedSnapshotHash = '';
    let lastFirestoreSavedHash = '';
    let lastLocalSnapshotUpdatedAt = 0;
    let tempAlarmsCloudSynced = false;
    let tempAlarmsUnsub = null;
    let devicePatchesUnsub = null;
    let latestDevicePatches = {}; // patchKey -> { sheet, email, tenIdol, devices, deviceString, updatedAt, clientId }
    let hasFreshSheetSync = false;
    let lastResumeSyncAt = 0;
    let pendingInspectorDiscardUntil = 0;
    let quickHandlingAlarmId = '';
    let lastActivityAt = Date.now();
    let lockoutUntilMs = 0;
    let lockoutTimerId = null;

    let clipboardCountdownSec = 0;
    let clipboardTimerId = null;
    let lastCopiedSensitiveText = '';

    let totpTickId = null;
    let sessionTickId = null;
    let activeMailPolls = new Map(); // email -> { timerId, cancelled, startedAt }
    let revealTimers = new Map();

    // Cài đặt cá nhân hóa (không chứa thông tin nhạy cảm)
    function loadSettings() {
        const defaults = {
            autoLockMin: 5,
            autoClearClipboard: true,
            viewMode: window.innerWidth <= 767 ? 'cards' : 'table'
        };
        try {
            const parsed = JSON.parse(localStorage.getItem(STORAGE_KEYS.SETTINGS) || '{}');
            return { ...defaults, ...(parsed && typeof parsed === 'object' ? parsed : {}) };
        } catch (_) {
            return defaults;
        }
    }

    function saveSettings() {
        try {
            localStorage.setItem(STORAGE_KEYS.SETTINGS, JSON.stringify(state.settings));
        } catch (_) {}
    }

    function getOrCreateClientId() {
        try {
            let cid = localStorage.getItem(STORAGE_KEYS.CLIENT_ID);
            if (!cid) {
                cid = 'vc_' + Math.random().toString(36).slice(2, 12) + Date.now().toString(36);
                localStorage.setItem(STORAGE_KEYS.CLIENT_ID, cid);
            }
            return cid;
        } catch (_) {
            return 'vc_ephemeral';
        }
    }

    const CLIENT_ID = getOrCreateClientId();

    // =========================================================================
    // 3. TRẠNG THÁI ỨNG DỤNG TRUNG TÂM
    // =========================================================================
    const state = {
        settings: loadSettings(),
        accounts: [], // Toàn bộ tài khoản từ 6 bảng
        sheetCounts: {},
        configDevices: [...DEFAULT_DEVICES],
        lastSyncedAt: 0,
        loadedFromCache: false,
        isBackgroundSyncing: false,
        isLoading: false,
        syncErrors: {},

        activeSheet: 'ALL',
        searchQuery: '',
        filters: {
            team: 'all',
            twofa: 'all',
            forward: 'all',
            holder: 'all',
            sort: 'default'
        },

        selectedIds: new Set(),
        revealedMap: new Map(), // `${accountId}:${field}` -> true
        editingTiktokId: null,
        inspectedId: null,
        inspectedDraftDevices: [],
        inspectedOriginalDevicesStr: '',
        inspectedDraftTiktokId: '',
        inspectedOriginalTiktokId: '',
        isSavingDevices: false,

        emailOtpState: {}, // email -> { loading, code, updatedAt, message }
        forwardCache: {},
        forwardScan: {
            scope: 'active',
            filterTab: 'nomail',
            search: '',
            running: false,
            stopFlag: false,
            total: 0,
            completed: 0,
            results: []
        },

        tempAlarms: [],
        auditLogs: [],
        cmdPaletteOpen: false,
        cmdActiveIndex: 0,
        activeDrawer: null, // 'inspector' | 'forward' | 'utility'
        utilityMode: 'security' // 'security' | 'duplicates' | 'alarms'
    };

    // =========================================================================
    // 4. HÀM TIỆN ÍCH CHUẨN HÓA & AN TOÀN XSS
    // =========================================================================
    function escapeHtml(str) {
        if (str === null || str === undefined) return '';
        return String(str)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#039;');
    }

    function removeVietnameseTones(str) {
        return String(str || '')
            .normalize('NFD')
            .replace(/[\u0300-\u036f]/g, '')
            .replace(/đ/g, 'd')
            .replace(/Đ/g, 'D')
            .toLowerCase()
            .trim();
    }

    const VN_TZ_OFFSET_MS = 7 * 60 * 60 * 1000;

    function getTodayVN(nowMs = Date.now()) {
        // Tính trực tiếp theo UTC+7 (Việt Nam không có giờ mùa hè DST) — nhất quán 100% giữa iPhone Safari và PC
        const ts = typeof nowMs === 'number' && Number.isFinite(nowMs) ? nowMs : Date.now();
        return new Date(ts + VN_TZ_OFFSET_MS).toISOString().slice(0, 10);
    }

    function formatDateTimeVN(ts) {
        if (typeof ts !== 'number' || !Number.isFinite(ts) || ts <= 0) return '';
        const d = new Date(ts + VN_TZ_OFFSET_MS);
        const hh = String(d.getUTCHours()).padStart(2, '0');
        const mm = String(d.getUTCMinutes()).padStart(2, '0');
        const dd = String(d.getUTCDate()).padStart(2, '0');
        const mo = String(d.getUTCMonth() + 1).padStart(2, '0');
        return `${hh}:${mm} • ${dd}/${mo}`;
    }

    function formatClockTime(ts) {
        const d = new Date(ts);
        return d.toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
    }

    function formatDurationMMSS(ms) {
        const totalSec = Math.max(0, Math.ceil(ms / 1000));
        const m = Math.floor(totalSec / 60);
        const s = totalSec % 60;
        return `${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
    }

    const TEMP_TAG_REGEX = /\[(?:TẠM|TAM|TEMP)\]|\((?:tạm|tam|temp)\)/i;
    const TEMP_TAG_GLOBAL_REGEX = /\[(?:TẠM|TAM|TEMP)\]|\((?:tạm|tam|temp)\)/gi;

    function normalizeDeviceText(raw) {
        return String(raw || '')
            .replace(/[\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF]/g, '')
            .replace(/\s+/g, ' ')
            .trim();
    }

    function isTempDeviceText(text) {
        return TEMP_TAG_REGEX.test(String(text || ''));
    }

    function stripTempPrefix(text) {
        return normalizeDeviceText(String(text || '').replace(TEMP_TAG_GLOBAL_REGEX, ''));
    }

    const CLIENT_APPLE_MODEL_MAP = {
        // iPhone 18 lineup (2026 — Apple identifier iPhone19,x)
        'iphone19,2': 'iPhone 18 Pro',
        'iphone19,3': 'iPhone 18 Pro Max',
        'iphone19,4': 'iPhone Duo',
        'iphone19,5': 'iPhone 18',
        'iphone19,6': 'iPhone 18 Pro',
        'iphone19,7': 'iPhone 18 Pro Max',
        'iphone19,8': 'iPhone 18',
        // iPhone 17 lineup (2025 — Apple identifier iPhone18,x)
        'iphone18,1': 'iPhone 17 Pro',
        'iphone18,2': 'iPhone 17 Pro Max',
        'iphone18,3': 'iPhone 17',
        'iphone18,4': 'iPhone Air',
        'iphone18,5': 'iPhone 17e',
        // iPhone 16 lineup
        'iphone17,1': 'iPhone 16 Pro',
        'iphone17,2': 'iPhone 16 Pro Max',
        'iphone17,3': 'iPhone 16',
        'iphone17,4': 'iPhone 16 Plus',
        'iphone17,5': 'iPhone 16e',
        // iPhone 15 -> iPhone X
        'iphone16,1': 'iPhone 15 Pro',
        'iphone16,2': 'iPhone 15 Pro Max',
        'iphone15,4': 'iPhone 15',
        'iphone15,5': 'iPhone 15 Plus',
        'iphone15,2': 'iPhone 14 Pro',
        'iphone15,3': 'iPhone 14 Pro Max',
        'iphone14,7': 'iPhone 14',
        'iphone14,8': 'iPhone 14 Plus',
        'iphone14,6': 'iPhone SE (3rd gen)',
        'iphone14,2': 'iPhone 13 Pro',
        'iphone14,3': 'iPhone 13 Pro Max',
        'iphone14,5': 'iPhone 13',
        'iphone14,4': 'iPhone 13 mini',
        'iphone13,3': 'iPhone 12 Pro',
        'iphone13,4': 'iPhone 12 Pro Max',
        'iphone13,2': 'iPhone 12',
        'iphone13,1': 'iPhone 12 mini',
        'iphone12,8': 'iPhone SE (2nd gen)',
        'iphone12,3': 'iPhone 11 Pro',
        'iphone12,5': 'iPhone 11 Pro Max',
        'iphone12,1': 'iPhone 11',
        'iphone11,6': 'iPhone XS Max',
        'iphone11,4': 'iPhone XS Max',
        'iphone11,2': 'iPhone XS',
        'iphone11,8': 'iPhone XR',
        'iphone10,6': 'iPhone X',
        'iphone10,3': 'iPhone X',
        // iPad phổ biến
        'ipad16,1': 'iPad mini (A17 Pro)',
        'ipad16,2': 'iPad mini (A17 Pro)',
        'ipad16,3': 'iPad Pro 11" (M4)',
        'ipad16,4': 'iPad Pro 11" (M4)',
        'ipad16,5': 'iPad Pro 13" (M4)',
        'ipad16,6': 'iPad Pro 13" (M4)',
        'ipad14,8': 'iPad Air 11" (M2)',
        'ipad14,9': 'iPad Air 11" (M2)',
        'ipad14,10': 'iPad Air 13" (M2)',
        'ipad14,11': 'iPad Air 13" (M2)',
        'ipad14,1': 'iPad mini 6',
        'ipad14,2': 'iPad mini 6',
        'ipad13,18': 'iPad (10th gen)',
        'ipad13,19': 'iPad (10th gen)'
    };

    function resolveAppleHardwareId(family, major, minor) {
        const famLow = String(family || '').toLowerCase();
        const key = `${famLow}${major},${minor}`;
        if (CLIENT_APPLE_MODEL_MAP[key]) return CLIENT_APPLE_MODEL_MAP[key];
        const majNum = Number(major);
        if (famLow === 'iphone' && Number.isFinite(majNum) && majNum >= 19) {
            return `iPhone ${majNum - 1} (${major}.${minor})`;
        }
        const famProper = famLow === 'ipad' ? 'iPad' : famLow === 'iphone' ? 'iPhone' : family;
        return `${famProper} (${major}.${minor})`;
    }

    function replaceAppleHardwareIdsInText(text) {
        return String(text || '').replace(/\b(iPhone|iPad)\s*(\d{1,2})\s*,\s*(\d{1,2})\b/gi, (_, fam, maj, min) =>
            resolveAppleHardwareId(fam, maj, min)
        );
    }

    function parseDevicesList(thietBiIdol, thietBiTroLi) {
        const combined = [thietBiIdol, thietBiTroLi].filter(Boolean).join(', ');
        if (!combined.trim()) return [];
        // Bảo vệ & tự động quy đổi mã phần cứng Apple (VD: "iPhone19,7" hoặc đã lỡ lưu thành "iPhone19, 7") TRƯỚC khi tách dấu phẩy!
        const safeCombined = replaceAppleHardwareIdsInText(combined).replace(
            /\b(iPod|Watch|Mac|MacBook)\s*(\d{1,2})\s*,\s*(\d{1,2})\b/gi,
            '$1$2.$3'
        );
        const parts = safeCombined
            .split(/[,;\n]+/)
            .map((p) => normalizeDeviceText(p))
            .filter(Boolean);
        const seen = new Set();
        const out = [];
        for (const p of parts) {
            const k = p.toLowerCase();
            if (!seen.has(k)) {
                seen.add(k);
                out.push(p);
            }
        }
        return out;
    }

    function deduplicateFormattedDevices(list) {
        const out = [];
        const indexByKey = new Map();
        (Array.isArray(list) ? list : []).forEach((raw) => {
            const clean = normalizeDeviceText(raw);
            if (!clean) return;
            const parsed = splitDeviceRoleAndName(clean);
            const key = `${removeVietnameseTones(parsed.role)}::${removeVietnameseTones(parsed.device)}`;
            if (!key || key === '::') return;
            if (indexByKey.has(key)) {
                // Giữ bản mới nhất người dùng vừa chọn (vd vừa bật/tắt [TẠM])
                out[indexByKey.get(key)] = clean;
            } else {
                indexByKey.set(key, out.length);
                out.push(clean);
            }
        });
        return out;
    }

    function splitDeviceRoleAndName(rawDevice) {
        const isTemp = isTempDeviceText(rawDevice);
        const clean = stripTempPrefix(rawDevice);
        let role = '';
        let device = clean;
        const colonIdx = clean.indexOf(':');
        if (colonIdx > 0 && colonIdx <= 20) {
            role = clean.slice(0, colonIdx).trim();
            device = clean.slice(colonIdx + 1).trim();
        } else {
            const dashIdx = clean.indexOf(' - ');
            if (dashIdx > 0 && dashIdx <= 20) {
                role = clean.slice(0, dashIdx).trim();
                device = clean.slice(dashIdx + 3).trim();
            }
        }
        return { role, device, isTemp };
    }

    function formatDeviceEntry(entry) {
        const role = normalizeDeviceText(String(entry.role || '').replace(/[,;\n]+/g, ' '));
        const device = normalizeDeviceText(replaceAppleHardwareIdsInText(entry.device || '').replace(/[,;\n]+/g, ' '));
        if (!role && !device) return '';
        const core = role && device ? `${role}: ${device}` : role || device;
        return entry.isTemp ? `[TẠM] ${core}` : core;
    }

    // =========================================================================
    // 5. BỘ SINH MÃ TOTP THUẦN JS (RFC 6238 — KHÔNG PHỤ THUỘC CDN)
    // =========================================================================
    const TotpEngine = (function () {
        const BASE32_ALPHABET = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';

        function extractSecret(raw) {
            let s = String(raw || '').trim();
            if (!s) return '';
            if (s.toLowerCase().startsWith('otpauth://')) {
                try {
                    const u = new URL(s);
                    s = u.searchParams.get('secret') || '';
                } catch (_) {
                    const m = s.match(/secret=([A-Za-z2-7=]+)/i);
                    s = m ? m[1] : '';
                }
            }
            return s.replace(/[\s\-=]+/g, '').toUpperCase();
        }

        function base32ToBytes(secret) {
            const cleaned = extractSecret(secret);
            if (!cleaned) return null;
            let bits = '';
            for (let i = 0; i < cleaned.length; i++) {
                const val = BASE32_ALPHABET.indexOf(cleaned.charAt(i));
                if (val === -1) return null;
                bits += val.toString(2).padStart(5, '0');
            }
            const bytes = new Uint8Array(Math.floor(bits.length / 8));
            for (let i = 0; i < bytes.length; i++) {
                bytes[i] = parseInt(bits.slice(i * 8, i * 8 + 8), 2);
            }
            return bytes.length ? bytes : null;
        }

        function rotl32(n, s) {
            return ((n << s) | (n >>> (32 - s))) >>> 0;
        }

        function sha1Bytes(messageBytes) {
            const ml = messageBytes.length;
            const bitLenHi = Math.floor((ml * 8) / 0x100000000);
            const bitLenLo = (ml * 8) >>> 0;
            const paddedLen = Math.ceil((ml + 9) / 64) * 64;
            const padded = new Uint8Array(paddedLen);
            padded.set(messageBytes);
            padded[ml] = 0x80;
            const view = new DataView(padded.buffer);
            view.setUint32(paddedLen - 8, bitLenHi, false);
            view.setUint32(paddedLen - 4, bitLenLo, false);

            let h0 = 0x67452301;
            let h1 = 0xefcdab89;
            let h2 = 0x98badcfe;
            let h3 = 0x10325476;
            let h4 = 0xc3d2e1f0;
            const w = new Uint32Array(80);

            for (let offset = 0; offset < paddedLen; offset += 64) {
                for (let i = 0; i < 16; i++) {
                    w[i] = view.getUint32(offset + i * 4, false);
                }
                for (let i = 16; i < 80; i++) {
                    w[i] = rotl32(w[i - 3] ^ w[i - 8] ^ w[i - 14] ^ w[i - 16], 1);
                }
                let a = h0;
                let b = h1;
                let c = h2;
                let d = h3;
                let e = h4;

                for (let i = 0; i < 80; i++) {
                    let f, k;
                    if (i < 20) {
                        f = (b & c) | (~b & d);
                        k = 0x5a827999;
                    } else if (i < 40) {
                        f = b ^ c ^ d;
                        k = 0x6ed9eba1;
                    } else if (i < 60) {
                        f = (b & c) | (b & d) | (c & d);
                        k = 0x8f1bbcdc;
                    } else {
                        f = b ^ c ^ d;
                        k = 0xca62c1d6;
                    }
                    const temp = (rotl32(a, 5) + f + e + k + w[i]) >>> 0;
                    e = d;
                    d = c;
                    c = rotl32(b, 30);
                    b = a;
                    a = temp;
                }
                h0 = (h0 + a) >>> 0;
                h1 = (h1 + b) >>> 0;
                h2 = (h2 + c) >>> 0;
                h3 = (h3 + d) >>> 0;
                h4 = (h4 + e) >>> 0;
            }

            const out = new Uint8Array(20);
            const outView = new DataView(out.buffer);
            outView.setUint32(0, h0, false);
            outView.setUint32(4, h1, false);
            outView.setUint32(8, h2, false);
            outView.setUint32(12, h3, false);
            outView.setUint32(16, h4, false);
            return out;
        }

        function hmacSha1(keyBytes, msgBytes) {
            const blockSize = 64;
            let key = keyBytes.length > blockSize ? sha1Bytes(keyBytes) : keyBytes;
            const iPad = new Uint8Array(blockSize + msgBytes.length);
            const oPad = new Uint8Array(blockSize + 20);
            for (let i = 0; i < blockSize; i++) {
                const kb = i < key.length ? key[i] : 0;
                iPad[i] = kb ^ 0x36;
                oPad[i] = kb ^ 0x5c;
            }
            iPad.set(msgBytes, blockSize);
            oPad.set(sha1Bytes(iPad), blockSize);
            return sha1Bytes(oPad);
        }

        function generate(secret, stepOffset = 0) {
            const keyBytes = base32ToBytes(secret);
            if (!keyBytes) return null;
            const counter = Math.floor(Date.now() / 1000 / 30) + stepOffset;
            const counterBytes = new Uint8Array(8);
            const hi = Math.floor(counter / 0x100000000);
            const lo = counter >>> 0;
            const view = new DataView(counterBytes.buffer);
            view.setUint32(0, hi, false);
            view.setUint32(4, lo, false);

            const digest = hmacSha1(keyBytes, counterBytes);
            const offset = digest[19] & 0x0f;
            const binary =
                ((digest[offset] & 0x7f) << 24) |
                ((digest[offset + 1] & 0xff) << 16) |
                ((digest[offset + 2] & 0xff) << 8) |
                (digest[offset + 3] & 0xff);
            return String(binary % 1000000).padStart(6, '0');
        }

        function formatDigits(code) {
            if (!code || code.length !== 6) return '------';
            return `${code.slice(0, 3)} ${code.slice(3)}`;
        }

        function getRemainingSeconds() {
            const sec = Math.floor(Date.now() / 1000) % 30;
            return 30 - sec;
        }

        return { generate, formatDigits, getRemainingSeconds, extractSecret };
    })();

    // =========================================================================
    // 6. THÔNG BÁO TOAST & NHẬT KÝ BẢO MẬT
    // =========================================================================
    function showToast(message, type = 'success', durationMs = 2000) {
        const stack = document.getElementById('toastStack');
        if (!stack) return;
        const ms = Math.max(1200, Math.min(2600, Number(durationMs) || 2000));
        const iconMap = {
            success: 'fa-circle-check',
            error: 'fa-circle-exclamation',
            warning: 'fa-triangle-exclamation',
            info: 'fa-circle-info'
        };
        const colorMap = {
            success: 'var(--accent)',
            error: 'var(--danger)',
            warning: 'var(--warning)',
            info: 'var(--info)'
        };
        const toast = document.createElement('div');
        toast.className = `vault-toast ${type}`;
        toast.innerHTML = `
            <i class="fa-solid ${iconMap[type] || iconMap.info}" style="color:${colorMap[type] || colorMap.info};font-size:15px;flex-shrink:0;"></i>
            <span style="flex:1;line-height:1.4;">${escapeHtml(message)}</span>
            <div class="vault-toast-bar" style="animation-duration:${ms}ms;"></div>
        `;
        stack.appendChild(toast);
        requestAnimationFrame(() => toast.classList.add('show'));
        setTimeout(() => {
            toast.classList.remove('show');
            setTimeout(() => toast.remove(), 260);
        }, ms);
    }

    function addAuditLog(type, title, detail = '') {
        const entry = {
            id: Date.now() + '_' + Math.random().toString(36).slice(2, 6),
            time: Date.now(),
            type,
            title,
            detail
        };
        state.auditLogs.unshift(entry);
        if (state.auditLogs.length > 120) state.auditLogs.length = 120;
        const badge = document.getElementById('navAuditCount');
        if (badge) badge.textContent = String(state.auditLogs.length);
        if (state.activeDrawer === 'utility' && state.utilityMode === 'security') {
            renderUtilityDrawer();
        }
    }

    // =========================================================================
    // 7. CLIPBOARD BẢO MẬT (TỰ ĐỘNG XÓA SAU 30 GIÂY)
    // =========================================================================
    async function writeClipboardText(text) {
        if (navigator.clipboard && window.isSecureContext) {
            try {
                await navigator.clipboard.writeText(text);
                return true;
            } catch (_) {}
        }
        try {
            const ta = document.createElement('textarea');
            ta.value = text;
            ta.style.position = 'fixed';
            ta.style.opacity = '0';
            ta.style.pointerEvents = 'none';
            document.body.appendChild(ta);
            ta.select();
            const ok = document.execCommand('copy');
            ta.remove();
            return ok;
        } catch (_) {
            return false;
        }
    }

    function stopClipboardCountdown() {
        if (clipboardTimerId) {
            clearInterval(clipboardTimerId);
            clipboardTimerId = null;
        }
        clipboardCountdownSec = 0;
        lastCopiedSensitiveText = '';
        const pill = document.getElementById('clipboardPill');
        if (pill) pill.classList.add('hidden');
    }

    async function clearClipboardNow(silent = false) {
        const hadSensitive = Boolean(lastCopiedSensitiveText);
        stopClipboardCountdown();
        try {
            if (navigator.clipboard && window.isSecureContext) {
                await navigator.clipboard.writeText('');
            }
        } catch (_) {}
        if (!silent && hadSensitive) {
            showToast('Đã xóa dữ liệu nhạy cảm khỏi bộ nhớ tạm (Clipboard).', 'info', 2200);
            addAuditLog('CLIPBOARD_CLEAR', 'Đã xóa Clipboard tự động', 'Bảo vệ dữ liệu sao chép');
        }
    }

    async function copySensitive(text, label, isSensitive = true) {
        if (!text) {
            showToast(`Không có dữ liệu ${label} để sao chép.`, 'warning');
            return false;
        }
        touchActivity();
        const ok = await writeClipboardText(String(text));
        if (!ok) {
            showToast('Trình duyệt không cho phép sao chép tự động.', 'error');
            return false;
        }

        if (isSensitive && state.settings.autoClearClipboard) {
            lastCopiedSensitiveText = String(text);
            clipboardCountdownSec = CLIPBOARD_CLEAR_SEC;
            const pill = document.getElementById('clipboardPill');
            const secEl = document.getElementById('clipboardSec');
            if (pill) pill.classList.remove('hidden');
            if (secEl) secEl.textContent = `${clipboardCountdownSec}s`;

            if (clipboardTimerId) clearInterval(clipboardTimerId);
            clipboardTimerId = setInterval(() => {
                clipboardCountdownSec -= 1;
                const el = document.getElementById('clipboardSec');
                if (el) el.textContent = `${Math.max(0, clipboardCountdownSec)}s`;
                if (clipboardCountdownSec <= 0) {
                    clearClipboardNow(false);
                }
            }, 1000);

            showToast(`Đã sao chép ${label} (tự xóa sau ${CLIPBOARD_CLEAR_SEC}s)`, 'success', 2400);
        } else {
            showToast(`Đã sao chép ${label}`, 'success', 2000);
        }
        addAuditLog(isSensitive ? 'COPY_SECRET' : 'COPY_INFO', `Sao chép ${label}`, '');
        return true;
    }

    // =========================================================================
    // 8. GIAO TIẾP API SERVER-SIDE (/api/proxy VỚI BEARER TOKEN)
    // =========================================================================
    async function callProxy(action, payload = {}, options = {}) {
        const headers = {
            'Content-Type': 'application/json',
            'X-Vault-Client': CLIENT_ID
        };
        if (vaultSessionToken && !options.noAuth) {
            headers['Authorization'] = `Bearer ${vaultSessionToken}`;
        }

        const controller = typeof AbortController !== 'undefined' ? new AbortController() : null;
        const timeoutMs = options.timeoutMs || 25000;
        const timer = controller ? setTimeout(() => controller.abort(), timeoutMs) : null;

        try {
            const resp = await fetch(API_ENDPOINT, {
                method: 'POST',
                headers,
                body: JSON.stringify({ action, payload }),
                signal: controller ? controller.signal : undefined
            });
            if (timer) clearTimeout(timer);

            const rawText = await resp.text();
            let data = null;
            try {
                data = JSON.parse(rawText);
            } catch (_) {
                const err = new Error('Máy chủ proxy không khả dụng ở môi trường hiện tại.');
                err.code = 'PROXY_UNAVAILABLE';
                throw err;
            }

            if (resp.status === 401 && !options.noAuth) {
                lockVault('Phiên bảo mật đã hết hạn, vui lòng đăng nhập lại.', true);
                const err = new Error(data.message || 'Phiên đã hết hạn');
                err.code = data.code || 'TOKEN_EXPIRED';
                throw err;
            }

            if (!resp.ok || !data || data.status !== 'success') {
                const err = new Error((data && data.message) || 'Lỗi xử lý từ máy chủ.');
                err.code = (data && data.code) || 'SERVER_ERROR';
                err.retryAfterSec = (data && data.retryAfterSec) || 0;
                err.remainingAttempts = data && data.remainingAttempts;
                throw err;
            }

            return data.data;
        } catch (err) {
            if (timer) clearTimeout(timer);
            if (err && err.name === 'AbortError') {
                throw new Error('Quá thời gian chờ máy chủ. Vui lòng thử lại.');
            }
            throw err;
        }
    }

    // =========================================================================
    // 9. XÁC THỰC & QUẢN LÝ PHIÊN BẢO MẬT
    // =========================================================================
    function showAuthError(message) {
        const box = document.getElementById('authErrorBox');
        const txt = document.getElementById('authErrorText');
        const input = document.getElementById('authPassInput');
        if (txt) txt.textContent = message;
        if (box) box.classList.remove('hidden');
        if (input) {
            input.classList.add('is-error');
            const card = document.getElementById('authCard');
            if (card) {
                card.classList.remove('shake-anim');
                void card.offsetWidth;
                card.classList.add('shake-anim');
            }
        }
    }

    function hideAuthError() {
        document.getElementById('authErrorBox')?.classList.add('hidden');
        document.getElementById('authPassInput')?.classList.remove('is-error');
    }

    function startLockoutCountdown(seconds) {
        lockoutUntilMs = Date.now() + Math.max(1, seconds) * 1000;
        const submitBtn = document.getElementById('authSubmitBtn');
        const input = document.getElementById('authPassInput');
        if (lockoutTimerId) clearInterval(lockoutTimerId);

        const update = () => {
            const left = Math.ceil((lockoutUntilMs - Date.now()) / 1000);
            if (left <= 0) {
                clearInterval(lockoutTimerId);
                lockoutTimerId = null;
                lockoutUntilMs = 0;
                if (submitBtn) {
                    submitBtn.disabled = false;
                    submitBtn.innerHTML = '<i class="fa-solid fa-unlock-keyhole"></i><span>Xác thực &amp; Mở khóa</span>';
                }
                if (input) {
                    input.disabled = false;
                    input.focus();
                }
                hideAuthError();
                return;
            }
            if (submitBtn) {
                submitBtn.disabled = true;
                submitBtn.innerHTML = `<i class="fa-solid fa-hourglass-half"></i><span>Đang tạm khóa (${left}s)</span>`;
            }
            if (input) input.disabled = true;
            showAuthError(`Quá nhiều lần nhập sai. Vui lòng chờ ${left} giây trước khi thử lại.`);
        };

        update();
        lockoutTimerId = setInterval(update, 1000);
    }

    async function sha256HexClient(message) {
        const str = String(message || '');
        if (window.crypto && window.crypto.subtle) {
            try {
                const buf = new TextEncoder().encode(str);
                const digest = await window.crypto.subtle.digest('SHA-256', buf);
                return Array.from(new Uint8Array(digest))
                    .map((b) => b.toString(16).padStart(2, '0'))
                    .join('');
            } catch (_) {}
        }
        // Pure-JS SHA-256 fallback cho HTTP local / trình duyệt không có crypto.subtle
        const bytes = new TextEncoder().encode(str);
        const K = [
            0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
            0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
            0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
            0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
            0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
            0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
            0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
            0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
        ];
        const H = [0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19];
        const l = bytes.length;
        const paddedLen = Math.ceil((l + 9) / 64) * 64;
        const padded = new Uint8Array(paddedLen);
        padded.set(bytes);
        padded[l] = 0x80;
        const view = new DataView(padded.buffer);
        view.setUint32(paddedLen - 8, Math.floor((l * 8) / 0x100000000), false);
        view.setUint32(paddedLen - 4, (l * 8) >>> 0, false);
        const w = new Uint32Array(64);
        const rotr = (n, x) => (x >>> n) | (x << (32 - n));
        for (let off = 0; off < paddedLen; off += 64) {
            for (let i = 0; i < 16; i++) w[i] = view.getUint32(off + i * 4, false);
            for (let i = 16; i < 64; i++) {
                const s0 = rotr(7, w[i - 15]) ^ rotr(18, w[i - 15]) ^ (w[i - 15] >>> 3);
                const s1 = rotr(17, w[i - 2]) ^ rotr(19, w[i - 2]) ^ (w[i - 2] >>> 10);
                w[i] = (w[i - 16] + s0 + w[i - 7] + s1) >>> 0;
            }
            let [a, b, c, d, e, f, g, h] = H;
            for (let i = 0; i < 64; i++) {
                const S1 = rotr(6, e) ^ rotr(11, e) ^ rotr(25, e);
                const ch = (e & f) ^ (~e & g);
                const t1 = (h + S1 + ch + K[i] + w[i]) >>> 0;
                const S0 = rotr(2, a) ^ rotr(13, a) ^ rotr(22, a);
                const maj = (a & b) ^ (a & c) ^ (b & c);
                const t2 = (S0 + maj) >>> 0;
                h = g; g = f; f = e; e = (d + t1) >>> 0;
                d = c; c = b; b = a; a = (t1 + t2) >>> 0;
            }
            H[0] = (H[0] + a) >>> 0; H[1] = (H[1] + b) >>> 0; H[2] = (H[2] + c) >>> 0; H[3] = (H[3] + d) >>> 0;
            H[4] = (H[4] + e) >>> 0; H[5] = (H[5] + f) >>> 0; H[6] = (H[6] + g) >>> 0; H[7] = (H[7] + h) >>> 0;
        }
        return H.map((x) => x.toString(16).padStart(8, '0')).join('');
    }

    async function handleAuthSubmit(evt) {
        evt.preventDefault();
        if (lockoutUntilMs > Date.now()) return;

        const input = document.getElementById('authPassInput');
        const btn = document.getElementById('authSubmitBtn');
        const passcode = input ? input.value.trim() : '';
        if (!passcode) {
            showAuthError('Vui lòng nhập mật mã quản trị viên.');
            input?.focus();
            return;
        }

        hideAuthError();
        if (btn) {
            btn.disabled = true;
            btn.innerHTML = '<i class="fa-solid fa-spinner fa-spin"></i><span>Đang xác thực trên máy chủ...</span>';
        }
        if (input) input.disabled = true;

        try {
            const hash = await sha256HexClient(passcode);
            const authRes = await callProxy('vaultAuth', { hash }, { noAuth: true, timeoutMs: 15000 });
            vaultSessionToken = authRes.token;
            vaultTokenExpiresAt = authRes.expiresAt || Date.now() + 30 * 60 * 1000;
            vaultCacheKeyB64 = authRes.cacheKey || '';
            vaultCryptoKey = null;
            lastActivityAt = Date.now();

            if (input) {
                input.value = '';
                input.disabled = false;
            }
            if (btn) {
                btn.disabled = false;
                btn.innerHTML = '<i class="fa-solid fa-unlock-keyhole"></i><span>Xác thực &amp; Mở khóa</span>';
            }

            addAuditLog('LOGIN_OK', 'Mở khóa kho xác thực thành công', 'Phiên HMAC-SHA256 đã khởi tạo');
            openAuthenticatedWorkspace();
        } catch (err) {
            if (input) {
                input.disabled = false;
                input.select();
            }
            if (btn) {
                btn.disabled = false;
                btn.innerHTML = '<i class="fa-solid fa-unlock-keyhole"></i><span>Xác thực &amp; Mở khóa</span>';
            }
            addAuditLog('LOGIN_FAIL', 'Xác thực thất bại', err.message || '');
            if (err && err.code === 'RATE_LIMITED' && err.retryAfterSec > 0) {
                startLockoutCountdown(err.retryAfterSec);
            } else {
                showAuthError(err.message || 'Từ chối truy cập: Mật mã không đúng.');
            }
        }
    }

    // =========================================================================
    // 9B. MỞ KHÓA NHANH THIẾT BỊ TIN CẬY: FACE ID (WEBAUTHN) & 1 CHẠM BÍ MẬT PC
    // =========================================================================
    const STEALTH_POOL = '23456789ABCDEFGHJKLMNPQRSTUVWXYZ';
    const STEALTH_CORNERS = [
        { top: 'max(14px, env(safe-area-inset-top, 14px))', left: '16px', right: 'auto', bottom: 'auto' },
        { top: 'max(14px, env(safe-area-inset-top, 14px))', right: '16px', left: 'auto', bottom: 'auto' },
        { bottom: 'max(14px, env(safe-area-inset-bottom, 14px))', left: '16px', right: 'auto', top: 'auto' },
        { bottom: 'max(14px, env(safe-area-inset-bottom, 14px))', right: '16px', left: 'auto', top: 'auto' }
    ];
    let currentStealthChar = '';
    let stealthUnlocking = false;
    let stealthRapidCount = 0;
    let stealthLastKeyAt = 0;
    let stealthCooldownUntil = 0;

    function extractStealthKeyChar(e) {
        if (!e) return '';
        if (e.key && e.key.length === 1 && /^[a-zA-Z0-9]$/.test(e.key)) {
            return e.key.toUpperCase();
        }
        // Fallback theo phím vật lý e.code khi người dùng đang bật bộ gõ tiếng Việt (UniKey / EVKey)
        const code = String(e.code || '');
        if (/^Key[A-Z]$/.test(code)) return code.slice(3);
        if (/^Digit[0-9]$/.test(code)) return code.slice(5);
        if (/^Numpad[0-9]$/.test(code)) return code.slice(6);
        return '';
    }

    function base64UrlEncode(buf) {
        const bytes = new Uint8Array(buf);
        let bin = '';
        for (let i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
        return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
    }

    function base64UrlDecode(str) {
        const pad = '='.repeat((4 - (str.length % 4)) % 4);
        const b64 = (str + pad).replace(/-/g, '+').replace(/_/g, '/');
        const bin = atob(b64);
        const bytes = new Uint8Array(bin.length);
        for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
        return bytes;
    }

    function loadStoredPasskeyDevice() {
        try {
            const d = JSON.parse(localStorage.getItem(STORAGE_KEYS.PASSKEY_DEVICE) || 'null');
            if (d && d.deviceKey && d.credentialId && (!d.expiresAt || d.expiresAt > Date.now())) return d;
        } catch (_) {}
        return null;
    }

    function loadStoredStealthDevice() {
        try {
            const d = JSON.parse(localStorage.getItem(STORAGE_KEYS.STEALTH_DEVICE) || 'null');
            if (d && d.deviceKey && (!d.expiresAt || d.expiresAt > Date.now())) return d;
        } catch (_) {}
        return null;
    }

    function isBiometricSupported() {
        return Boolean(window.PublicKeyCredential && navigator.credentials && window.isSecureContext);
    }

    function randomizeStealthCorner() {
        const el = document.getElementById('stealthCornerKey');
        const stored = loadStoredStealthDevice();
        if (!el || !stored || vaultSessionToken) {
            if (el) el.classList.add('hidden');
            currentStealthChar = '';
            return;
        }
        let next = currentStealthChar;
        while (!next || next === currentStealthChar) {
            next = STEALTH_POOL[Math.floor(Math.random() * STEALTH_POOL.length)];
        }
        currentStealthChar = next.toUpperCase();
        const corner = STEALTH_CORNERS[Math.floor(Math.random() * STEALTH_CORNERS.length)];
        el.textContent = currentStealthChar;
        el.style.top = corner.top;
        el.style.bottom = corner.bottom;
        el.style.left = corner.left;
        el.style.right = corner.right;
        el.classList.remove('hidden');
    }

    let forceShowPasswordFallback = false;

    function refreshTrustedUnlockControls() {
        const bioBtn = document.getElementById('faceIdUnlockBtn');
        const passSection = document.getElementById('authPasswordSection');
        const heading = document.getElementById('authHeading');
        const fallbackBtn = document.getElementById('authFallbackPassBtn');
        const passkey = loadStoredPasskeyDevice();
        const hasFaceId = Boolean(passkey && isBiometricSupported() && !vaultSessionToken);
        const faceIdOnlyMode = hasFaceId && !forceShowPasswordFallback;

        if (passSection) {
            passSection.classList.toggle('hidden', faceIdOnlyMode);
        }
        if (heading) {
            heading.textContent = faceIdOnlyMode ? 'Mở khóa bằng Face ID' : 'Nhập mật khẩu để vào trang';
        }
        if (bioBtn) {
            bioBtn.classList.toggle('hidden', !hasFaceId);
            bioBtn.classList.toggle('is-primary', faceIdOnlyMode);
            const labelEl = document.getElementById('faceIdUnlockLabel');
            if (labelEl) {
                labelEl.textContent = faceIdOnlyMode ? 'Mở khóa bằng Face ID' : 'Mở khóa bằng Face ID / Sinh trắc học';
            }
        }
        if (fallbackBtn && (!hasFaceId || forceShowPasswordFallback)) {
            fallbackBtn.classList.add('hidden');
        }
        randomizeStealthCorner();
    }

    async function enrollPasskeyBiometric() {
        if (!vaultSessionToken) return;
        if (!isBiometricSupported()) {
            showToast('Thiết bị/trình duyệt này không hỗ trợ Face ID / WebAuthn.', 'warning', 2400);
            return;
        }
        try {
            const challenge = new Uint8Array(32);
            window.crypto.getRandomValues(challenge);
            const userId = new Uint8Array(16);
            window.crypto.getRandomValues(userId);

            const cred = await navigator.credentials.create({
                publicKey: {
                    challenge,
                    rp: { name: 'Passion 2FA Vault', id: window.location.hostname },
                    user: {
                        id: userId,
                        name: 'admin@passion-star',
                        displayName: 'Quản trị viên 2FA Vault'
                    },
                    pubKeyCredParams: [
                        { type: 'public-key', alg: -7 },
                        { type: 'public-key', alg: -257 }
                    ],
                    authenticatorSelection: {
                        authenticatorAttachment: 'platform',
                        userVerification: 'required',
                        residentKey: 'preferred'
                    },
                    timeout: 60000
                }
            });

            if (!cred || !cred.rawId) throw new Error('Không tạo được khóa sinh trắc học.');
            const credentialId = base64UrlEncode(cred.rawId);
            const issued = await callProxy('vaultIssueDeviceKey', { mode: 'passkey', credentialId });
            localStorage.setItem(
                STORAGE_KEYS.PASSKEY_DEVICE,
                JSON.stringify({
                    credentialId,
                    deviceKey: issued.deviceKey,
                    expiresAt: issued.expiresAt,
                    createdAt: Date.now()
                })
            );
            addAuditLog('ENROLL_PASSKEY', 'Đã bật mở khóa Face ID / Sinh trắc học', 'Hiệu lực 30 ngày trên thiết bị này');
            showToast('Đã bật mở khóa Face ID / Touch ID cho thiết bị này!', 'success', 2200);
            renderUtilityDrawer();
        } catch (err) {
            if (err && err.name === 'NotAllowedError') {
                showToast('Bạn đã hủy xác thực Face ID / sinh trắc học.', 'info', 2000);
            } else {
                showToast(err.message || 'Không thể kích hoạt Face ID trên thiết bị này.', 'error', 2400);
            }
        }
    }

    function disablePasskeyBiometric() {
        try {
            localStorage.removeItem(STORAGE_KEYS.PASSKEY_DEVICE);
        } catch (_) {}
        addAuditLog('DISABLE_PASSKEY', 'Đã tắt mở khóa Face ID', '');
        showToast('Đã tắt mở khóa Face ID trên thiết bị này.', 'info', 2000);
        renderUtilityDrawer();
    }

    async function unlockWithPasskeyBiometric() {
        const stored = loadStoredPasskeyDevice();
        if (!stored || !isBiometricSupported()) return;
        const bioBtn = document.getElementById('faceIdUnlockBtn');
        hideAuthError();
        if (bioBtn) {
            bioBtn.disabled = true;
            bioBtn.innerHTML = '<i class="fa-solid fa-spinner fa-spin"></i><span id="faceIdUnlockLabel">Đang xác thực Face ID...</span>';
            hydrateSvgIcons(bioBtn);
        }
        try {
            const challenge = new Uint8Array(32);
            window.crypto.getRandomValues(challenge);
            const assertion = await navigator.credentials.get({
                publicKey: {
                    challenge,
                    rpId: window.location.hostname,
                    allowCredentials: [
                        {
                            type: 'public-key',
                            id: base64UrlDecode(stored.credentialId),
                            transports: ['internal']
                        }
                    ],
                    userVerification: 'required',
                    timeout: 60000
                }
            });
            if (!assertion) throw new Error('Xác thực Face ID thất bại.');

            const authRes = await callProxy(
                'vaultDeviceUnlock',
                { deviceKey: stored.deviceKey, credentialId: stored.credentialId },
                { noAuth: true, timeoutMs: 15000 }
            );
            vaultSessionToken = authRes.token;
            vaultTokenExpiresAt = authRes.expiresAt || Date.now() + 30 * 60 * 1000;
            vaultCacheKeyB64 = authRes.cacheKey || '';
            vaultCryptoKey = null;
            lastActivityAt = Date.now();
            addAuditLog('LOGIN_OK', 'Mở khóa bằng Face ID thành công', 'Thiết bị tin cậy');
            openAuthenticatedWorkspace();
        } catch (err) {
            if (err && (err.code === 'DEVICE_KEY_EXPIRED' || err.code === 'DEVICE_KEY_INVALID')) {
                try { localStorage.removeItem(STORAGE_KEYS.PASSKEY_DEVICE); } catch (_) {}
                refreshTrustedUnlockControls();
            } else if (!forceShowPasswordFallback) {
                document.getElementById('authFallbackPassBtn')?.classList.remove('hidden');
            }
            if (!err || err.name !== 'NotAllowedError') {
                showAuthError(err?.message || 'Không thể mở khóa bằng Face ID.');
            }
        } finally {
            if (bioBtn) {
                bioBtn.disabled = false;
                const labelText = !forceShowPasswordFallback ? 'Mở khóa bằng Face ID' : 'Mở khóa bằng Face ID / Sinh trắc học';
                bioBtn.innerHTML = `<i class="fa-solid fa-fingerprint"></i><span id="faceIdUnlockLabel">${labelText}</span>`;
                hydrateSvgIcons(bioBtn);
            }
        }
    }

    async function enableStealthOneTapDevice() {
        if (!vaultSessionToken) return;
        try {
            const cid = `stealth_${CLIENT_ID}`;
            const issued = await callProxy('vaultIssueDeviceKey', { mode: 'stealth', credentialId: cid });
            localStorage.setItem(
                STORAGE_KEYS.STEALTH_DEVICE,
                JSON.stringify({
                    credentialId: cid,
                    deviceKey: issued.deviceKey,
                    expiresAt: issued.expiresAt,
                    createdAt: Date.now()
                })
            );
            addAuditLog('ENROLL_STEALTH', 'Đã bật mở nhanh 1 chạm góc màn hình', 'Chỉ áp dụng riêng trên máy này (30 ngày)');
            showToast('Đã bật mở khóa 1 chạm bí mật riêng cho máy này!', 'success', 2200);
            renderUtilityDrawer();
        } catch (err) {
            showToast(err.message || 'Không thể kích hoạt mở nhanh 1 chạm.', 'error', 2200);
        }
    }

    function disableStealthOneTapDevice() {
        try {
            localStorage.removeItem(STORAGE_KEYS.STEALTH_DEVICE);
        } catch (_) {}
        addAuditLog('DISABLE_STEALTH', 'Đã tắt mở nhanh 1 chạm góc màn hình', '');
        showToast('Đã tắt mở khóa 1 chạm trên máy này.', 'info', 2000);
        renderUtilityDrawer();
    }

    async function unlockWithStealthOneTap() {
        if (stealthUnlocking || vaultSessionToken || Date.now() < stealthCooldownUntil || lockoutUntilMs > Date.now()) return;
        const stored = loadStoredStealthDevice();
        if (!stored) return;

        stealthUnlocking = true;
        hideAuthError();
        const submitBtn = document.getElementById('authSubmitBtn');
        if (submitBtn) {
            submitBtn.disabled = true;
            submitBtn.innerHTML = '<i class="fa-solid fa-spinner fa-spin"></i><span>Đang xác thực...</span>';
            hydrateSvgIcons(submitBtn);
        }

        try {
            const authRes = await callProxy(
                'vaultDeviceUnlock',
                { deviceKey: stored.deviceKey, credentialId: stored.credentialId || '' },
                { noAuth: true, timeoutMs: 15000 }
            );
            vaultSessionToken = authRes.token;
            vaultTokenExpiresAt = authRes.expiresAt || Date.now() + 30 * 60 * 1000;
            vaultCacheKeyB64 = authRes.cacheKey || '';
            vaultCryptoKey = null;
            lastActivityAt = Date.now();
            addAuditLog('LOGIN_OK', 'Mở khóa nhanh 1 chạm thành công', 'Máy tính tin cậy');
            openAuthenticatedWorkspace();
        } catch (err) {
            if (err && (err.code === 'DEVICE_KEY_EXPIRED' || err.code === 'DEVICE_KEY_INVALID')) {
                try { localStorage.removeItem(STORAGE_KEYS.STEALTH_DEVICE); } catch (_) {}
                refreshTrustedUnlockControls();
            }
            showAuthError(err?.message || 'Khóa mở nhanh đã hết hạn, vui lòng nhập mật mã.');
        } finally {
            stealthUnlocking = false;
            if (submitBtn) {
                submitBtn.disabled = false;
                submitBtn.innerHTML = '<span>Mở Kho Xác Thực</span><i class="fa-solid fa-arrow-right"></i>';
                hydrateSvgIcons(submitBtn);
            }
        }
    }

    function handleStealthKeyMismatch() {
        if (stealthUnlocking) return;
        randomizeStealthCorner();
        const now = Date.now();
        if (now - stealthLastKeyAt < 500) stealthRapidCount += 1;
        else stealthRapidCount = 1;
        stealthLastKeyAt = now;
        if (stealthRapidCount >= 3) {
            stealthCooldownUntil = now + 5000;
            stealthRapidCount = 0;
            showToast('Phát hiện bấm liên tiếp sai — đã đổi phím bí mật và tạm khóa 5s.', 'warning', 2000);
        }
    }

    function openAuthenticatedWorkspace() {
        forceShowPasswordFallback = false;
        document.getElementById('authFallbackPassBtn')?.classList.add('hidden');
        const overlay = document.getElementById('authOverlay');
        if (overlay) {
            overlay.classList.add('closing');
            setTimeout(() => {
                overlay.classList.add('hidden');
                overlay.classList.remove('closing');
            }, 240);
        }
        document.getElementById('stealthCornerKey')?.classList.add('hidden');

        startBackgroundTimers();
        loadForwardCacheFromStorage();
        loadTempAlarmsFromStorage();

        // Mở tức thì (< 0.2s) từ bộ nhớ đệm mã hóa AES-GCM (localStorage -> dự phòng Firestore), đồng thời đồng bộ ngầm Google Sheets & Realtime Firestore
        tempAlarmsCloudSynced = false;
        hasFreshSheetSync = false;
        latestDevicePatches = {};
        lastLocalSnapshotUpdatedAt = 0;
        lastResumeSyncAt = Date.now();
        (async () => {
            const cacheLoaded = await hydrateVaultFromEncryptedCache();
            if (!vaultSessionToken) return;

            const auxSync = Promise.all([
                checkNewerFirestoreSnapshot(),
                syncDevicePatchesFromFirestore(),
                syncTempAlarmsFromFirestore(true),
                syncTiktokOverridesFromFirestore(),
                syncLoginDeviceHistoryFromFirestore()
            ]).then(() => {
                if (!vaultSessionToken) return;
                tempAlarmsCloudSynced = true;
                subscribeTempAlarmsRealtime();
                subscribeDevicePatchesRealtime();
                if (state.accounts.length > 0) {
                    applyTiktokOverridesToLoadedAccounts();
                    applyDevicePatchesToStateAccounts(latestDevicePatches, {
                        onlyNewerThan: hasFreshSheetSync
                            ? Number(state.lastSyncedAt) || 0
                            : Math.max(0, (Number(state.lastSyncedAt) || 0) - 5000),
                        silent: true
                    });
                    // Chỉ tạo mới & đẩy alarm lên Firestore khi đã có dữ liệu tươi từ Google Sheets (KHÔNG đẩy từ cache cũ!)
                    reconcileTempAlarmsWithAccounts({ allowCreateAndSync: hasFreshSheetSync });
                    renderSidebarNav();
                    renderUrgentBanner();
                    renderMetrics();
                    renderDataRegion();
                    if (state.activeDrawer === 'utility' && state.utilityMode === 'alarms') {
                        renderUtilityDrawer();
                    }
                }
            });

            if (cacheLoaded) {
                // Đã có dữ liệu tức thì trên màn hình -> đồng bộ ngầm Google Sheets không chặn thao tác
                bootstrapVaultData(false, { silent: true });
            } else {
                // Chưa có cache (máy mới lần đầu mở) -> hiện skeleton và tải đầy đủ rồi lưu cache
                auxSync.finally(() => {
                    if (vaultSessionToken) bootstrapVaultData(true, { silent: false });
                });
            }
        })();
    }

    function lockVault(reason = 'Đã khóa kho xác thực.', showWarning = false) {
        const oldToken = vaultSessionToken;
        vaultSessionToken = '';
        vaultTokenExpiresAt = 0;
        vaultCacheKeyB64 = '';
        vaultCryptoKey = null;
        lastAppliedSnapshotHash = '';
        lastLocalSnapshotUpdatedAt = 0;
        tempAlarmsCloudSynced = false;
        hasFreshSheetSync = false;
        latestDevicePatches = {};
        pendingInspectorDiscardUntil = 0;
        stopTempAlarmsRealtime();
        stopDevicePatchesRealtime();
        state.loadedFromCache = false;
        state.isBackgroundSyncing = false;
        forceShowPasswordFallback = false;
        document.getElementById('authFallbackPassBtn')?.classList.add('hidden');

        if (oldToken) {
            // Thu hồi token phía server (fire & forget)
            fetch(API_ENDPOINT, {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'Authorization': `Bearer ${oldToken}`,
                    'X-Vault-Client': CLIENT_ID
                },
                body: JSON.stringify({ action: 'vaultRevoke', payload: {} })
            }).catch(() => {});
        }

        // Hủy mọi polling, dọn dữ liệu nhạy cảm khỏi RAM & DOM
        cancelAllMailPolls();
        state.forwardScan.stopFlag = true;
        state.forwardScan.running = false;
        stopClipboardCountdown();
        revealTimers.forEach((t) => clearTimeout(t));
        revealTimers.clear();

        if (totpTickId) clearInterval(totpTickId);
        if (sessionTickId) clearInterval(sessionTickId);
        totpTickId = null;
        sessionTickId = null;

        state.accounts = [];
        state.selectedIds.clear();
        state.revealedMap.clear();
        state.inspectedId = null;
        state.emailOtpState = {};

        closeIphoneInstallModal();
        closeLoginDeviceModal();
        closeAllDrawers();
        closeCommandPalette();
        closeDropdown();
        closeMobileSidebar();

        const dataRegion = document.getElementById('vaultDataRegion');
        if (dataRegion) dataRegion.innerHTML = '';

        const overlay = document.getElementById('authOverlay');
        if (overlay) {
            overlay.classList.remove('hidden', 'closing');
        }
        refreshTrustedUnlockControls();

        const passInput = document.getElementById('authPassInput');
        const passSectionHidden = document.getElementById('authPasswordSection')?.classList.contains('hidden');
        if (passInput) {
            passInput.value = '';
            if (!passSectionHidden && window.innerWidth > 767) setTimeout(() => passInput.focus(), 100);
        }

        addAuditLog('LOCK', 'Đã khóa phiên làm việc', reason);
        showToast(reason, showWarning ? 'warning' : 'info', 2000);
    }

    function touchActivity() {
        if (!vaultSessionToken) return;
        lastActivityAt = Date.now();
    }

    function startBackgroundTimers() {
        if (totpTickId) clearInterval(totpTickId);
        if (sessionTickId) clearInterval(sessionTickId);

        totpTickId = setInterval(() => {
            if (!vaultSessionToken) return;
            updateLiveTotpElements();
        }, 1000);

        sessionTickId = setInterval(() => {
            if (!vaultSessionToken) return;
            const lockLimitMs = (state.settings.autoLockMin || 5) * 60 * 1000;
            const elapsed = Date.now() - lastActivityAt;
            const left = lockLimitMs - elapsed;
            const txt = document.getElementById('sessionCountdownText');
            if (txt) txt.textContent = formatDurationMMSS(left);

            if (left <= 0) {
                lockVault(`Tự động khóa sau ${state.settings.autoLockMin} phút không thao tác.`, true);
                return;
            }

            // Gia hạn HMAC Token tự động nếu người dùng đang hoạt động và token còn dưới 8 phút
            if (vaultTokenExpiresAt && vaultTokenExpiresAt - Date.now() < 8 * 60 * 1000 && elapsed < 60000) {
                callProxy('vaultRefresh', {})
                    .then((res) => {
                        if (res && res.token) {
                            vaultSessionToken = res.token;
                            vaultTokenExpiresAt = res.expiresAt;
                        }
                    })
                    .catch(() => {});
            }
        }, 1000);
    }

    // =========================================================================
    // 10. ĐỒNG BỘ DỮ LIỆU 6 BẢNG TỪ GOOGLE SHEET QUA /api/proxy
    // =========================================================================
    function sanitizeRawAccount(item, sheetName, idx) {
        if (!item) return null;
        const email = String(item.email || '').trim();
        const team = String(item.team || '').trim();
        const tenIdol = String(item.tenIdol || '').trim();
        const emLow = email.toLowerCase();
        const tmUp = team.toUpperCase();
        const idUp = tenIdol.toUpperCase();

        if (emLow === 'email đăng nhập' || emLow === 'outlook' || emLow.includes('end  data') || emLow === 'end data') {
            return null;
        }
        if (tmUp === 'TEAM' && (emLow.includes('email') || emLow.includes('outlook') || !email)) return null;
        if (idUp === 'TÊN IDOL' || idUp === 'USERSNAME') return null;
        if (!email && !tenIdol) return null;

        const devices = parseDevicesList(item.thietBiIdol, item.thietBiTroLi);
        const key2fa = String(item.key2fa || '').trim();
        const has2fa = Boolean(TotpEngine.extractSecret(key2fa));
        const hasTempDevice = devices.some((d) => isTempDeviceText(d));

        const id = `${sheetName}::${idx}::${emLow || removeVietnameseTones(tenIdol)}`;
        const searchBlob = removeVietnameseTones(
            [sheetName, team, tenIdol, item.tiktokId, email, item.daiLi, devices.join(' ')].join(' ')
        );

        return {
            _id: id,
            _sheet: sheetName,
            _order: idx,
            _search: searchBlob,
            _devices: devices,
            _has2fa: has2fa,
            _hasTemp: hasTempDevice,
            team: team || sheetName,
            email,
            passEmail: String(item.passEmail || '').trim(),
            passTiktok: String(item.passTiktok || '').trim(),
            tenIdol: tenIdol || 'Chưa đặt tên',
            tiktokId: String(item.tiktokId || '').trim(),
            thietBiIdol: String(item.thietBiIdol || '').trim(),
            thietBiTroLi: String(item.thietBiTroLi || '').trim(),
            daiLi: String(item.daiLi || '').trim() || 'Passion',
            key2fa
        };
    }

    // =========================================================================
    // 10A. BỘ NHỚ ĐỆM MÃ HÓA AES-GCM (LOCALSTORAGE + FIRESTORE) — MỞ TỨC THÌ
    // =========================================================================
    function bytesToBase64Chunked(bytes) {
        let bin = '';
        const chunkSize = 0x8000;
        for (let i = 0; i < bytes.length; i += chunkSize) {
            bin += String.fromCharCode.apply(null, bytes.subarray(i, i + chunkSize));
        }
        return btoa(bin);
    }

    function base64ToBytes(b64) {
        const bin = atob(String(b64 || ''));
        const bytes = new Uint8Array(bin.length);
        for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
        return bytes;
    }

    function computeFastHash(str) {
        const s = String(str || '');
        let h1 = 0x811c9dc5;
        let h2 = 0x01000193;
        for (let i = 0; i < s.length; i++) {
            const c = s.charCodeAt(i);
            h1 ^= c;
            h1 = Math.imul(h1, 0x01000193) >>> 0;
            h2 ^= c + i;
            h2 = Math.imul(h2, 0x85ebca6b) >>> 0;
        }
        return `${h1.toString(16).padStart(8, '0')}${h2.toString(16).padStart(8, '0')}_${s.length}`;
    }

    async function getVaultCacheCryptoKey() {
        if (vaultCryptoKey) return vaultCryptoKey;
        if (!vaultCacheKeyB64 || !window.crypto || !window.crypto.subtle) return null;
        try {
            const rawBytes = base64ToBytes(vaultCacheKeyB64);
            if (rawBytes.length !== 32) return null;
            vaultCryptoKey = await window.crypto.subtle.importKey(
                'raw',
                rawBytes,
                { name: 'AES-GCM' },
                false,
                ['encrypt', 'decrypt']
            );
            return vaultCryptoKey;
        } catch (_) {
            return null;
        }
    }

    function computeAccountsFingerprint(accountsList, devicesList) {
        return computeFastHash(
            JSON.stringify({
                accounts: (accountsList || []).map((a) => [
                    a._sheet,
                    a.team,
                    a.email,
                    a.passEmail,
                    a.passTiktok,
                    a.tenIdol,
                    a.tiktokId,
                    a.thietBiIdol,
                    a.thietBiTroLi,
                    a.daiLi,
                    a.key2fa
                ]),
                devices: devicesList || []
            })
        );
    }

    async function encryptVaultSnapshot(snapshotObj, contentHash = '') {
        const key = await getVaultCacheCryptoKey();
        if (!key) return null;
        try {
            const jsonStr = JSON.stringify(snapshotObj);
            const iv = window.crypto.getRandomValues(new Uint8Array(12));
            const plainBytes = new TextEncoder().encode(jsonStr);
            const cipherBuf = await window.crypto.subtle.encrypt({ name: 'AES-GCM', iv }, key, plainBytes);
            return {
                v: 1,
                iv: bytesToBase64Chunked(iv),
                ct: bytesToBase64Chunked(new Uint8Array(cipherBuf)),
                hash: contentHash || computeFastHash(JSON.stringify({ sheets: snapshotObj.sheets, devices: snapshotObj.devices })),
                updatedAt: snapshotObj.updatedAt || Date.now()
            };
        } catch (_) {
            return null;
        }
    }

    async function decryptVaultSnapshot(envelope) {
        if (!envelope || envelope.v !== 1 || !envelope.iv || !envelope.ct) return null;
        const key = await getVaultCacheCryptoKey();
        if (!key) return null;
        try {
            const iv = base64ToBytes(envelope.iv);
            const ct = base64ToBytes(envelope.ct);
            const plainBuf = await window.crypto.subtle.decrypt({ name: 'AES-GCM', iv }, key, ct);
            const jsonStr = new TextDecoder().decode(plainBuf);
            const parsed = JSON.parse(jsonStr);
            if (!parsed || typeof parsed !== 'object' || !parsed.sheets) return null;
            return {
                ...parsed,
                hash: envelope.hash || computeFastHash(jsonStr),
                updatedAt: envelope.updatedAt || parsed.updatedAt || 0
            };
        } catch (_) {
            return null;
        }
    }

    function buildSheetsMapFromCurrentState() {
        const sheetsMap = {};
        SHEET_NAMES_ONLY.forEach((s) => {
            sheetsMap[s] = [];
        });
        state.accounts.forEach((acc) => {
            if (!sheetsMap[acc._sheet]) sheetsMap[acc._sheet] = [];
            sheetsMap[acc._sheet].push({
                team: acc.team,
                email: acc.email,
                passEmail: acc.passEmail,
                passTiktok: acc.passTiktok,
                tenIdol: acc.tenIdol,
                tiktokId: acc.tiktokId,
                thietBiIdol: acc.thietBiIdol,
                thietBiTroLi: acc.thietBiTroLi,
                daiLi: acc.daiLi,
                key2fa: acc.key2fa
            });
        });
        return sheetsMap;
    }

    async function writeEncryptedVaultCache(sheetsMap, devices, { syncFirestore = true } = {}) {
        if (!vaultSessionToken || !sheetsMap) return;
        const totalItems = SHEET_NAMES_ONLY.reduce(
            (sum, s) => sum + (Array.isArray(sheetsMap[s]) ? sheetsMap[s].length : 0),
            0
        );
        if (totalItems === 0) return;

        const nowTs = Date.now();
        const snapshotObj = {
            sheets: sheetsMap,
            devices: Array.isArray(devices) ? devices : state.configDevices,
            updatedAt: nowTs
        };
        const contentHash = lastAppliedSnapshotHash || computeFastHash(JSON.stringify({ sheets: snapshotObj.sheets, devices: snapshotObj.devices }));
        const envelope = await encryptVaultSnapshot(snapshotObj, contentHash);
        if (!envelope) return;

        lastLocalSnapshotUpdatedAt = Math.max(lastLocalSnapshotUpdatedAt, nowTs);
        try {
            localStorage.setItem(STORAGE_KEYS.ENCRYPTED_CACHE, JSON.stringify(envelope));
        } catch (_) {}

        // Chỉ đẩy snapshot tổng lên Firestore khi phiên này đã có dữ liệu tươi từ Google Sheets (tránh máy cache cũ ghi đè máy mới)
        if (syncFirestore && hasFreshSheetSync && window.db && window.fs && envelope.hash !== lastFirestoreSavedHash) {
            lastFirestoreSavedHash = envelope.hash;
            window.fs
                .setDoc(window.fs.doc(window.db, '2fa_cache', 'vault_encrypted_snapshot'), envelope)
                .catch(() => {});
        }
    }

    function persistCurrentStateToEncryptedCache({ syncFirestore = true } = {}) {
        if (!vaultSessionToken || !state.accounts.length) return;
        const sheetsMap = buildSheetsMapFromCurrentState();
        lastAppliedSnapshotHash = computeAccountsFingerprint(state.accounts, state.configDevices);
        writeEncryptedVaultCache(sheetsMap, state.configDevices, { syncFirestore }).catch(() => {});
    }

    async function hydrateVaultFromEncryptedCache() {
        if (!vaultSessionToken) return false;
        // 1. Tầng nhanh nhất (~10ms): đọc bản mã hóa AES-GCM từ localStorage
        try {
            const rawLocal = localStorage.getItem(STORAGE_KEYS.ENCRYPTED_CACHE);
            if (rawLocal) {
                const env = JSON.parse(rawLocal);
                const snap = await decryptVaultSnapshot(env);
                if (snap && snap.sheets && vaultSessionToken) {
                    if (env.hash) lastFirestoreSavedHash = env.hash;
                    lastLocalSnapshotUpdatedAt = Number(snap.updatedAt || env.updatedAt) || 0;
                    const count = applyVaultDataPayload(snap.sheets, snap.devices, {
                        syncedAt: lastLocalSnapshotUpdatedAt || Date.now(),
                        fromCache: true,
                        silent: true
                    });
                    if (count > 0) return true;
                }
            }
        } catch (_) {}

        // 2. Tầng dự phòng đa thiết bị (~200ms): máy mới chưa có localStorage -> nạp bản mã hóa từ Firestore
        const ready = await waitForFirebaseReady(3000);
        if (ready && window.db && window.fs) {
            try {
                const docSnap = await window.fs.getDoc(
                    window.fs.doc(window.db, '2fa_cache', 'vault_encrypted_snapshot')
                );
                if (docSnap.exists() && vaultSessionToken) {
                    const env = docSnap.data();
                    const snap = await decryptVaultSnapshot(env);
                    if (snap && snap.sheets && vaultSessionToken) {
                        lastFirestoreSavedHash = env.hash || snap.hash || '';
                        lastLocalSnapshotUpdatedAt = Number(snap.updatedAt || env.updatedAt) || Date.now();
                        try {
                            localStorage.setItem(STORAGE_KEYS.ENCRYPTED_CACHE, JSON.stringify(env));
                        } catch (_) {}
                        const count = applyVaultDataPayload(snap.sheets, snap.devices, {
                            syncedAt: lastLocalSnapshotUpdatedAt,
                            fromCache: true,
                            silent: true
                        });
                        if (count > 0) return true;
                    }
                }
            } catch (_) {}
        }

        return false;
    }

    // Nếu localStorage có bản cũ nhưng Firestore có snapshot mới hơn từ máy khác (PC <-> Điện thoại), nâng cấp ngay!
    async function checkNewerFirestoreSnapshot() {
        if (!vaultSessionToken || hasFreshSheetSync) return false;
        const ready = await waitForFirebaseReady(3500);
        if (!ready || !window.db || !window.fs || !vaultSessionToken || hasFreshSheetSync) return false;
        try {
            const docSnap = await window.fs.getDoc(
                window.fs.doc(window.db, '2fa_cache', 'vault_encrypted_snapshot')
            );
            if (!docSnap.exists() || !vaultSessionToken || hasFreshSheetSync) return false;
            const env = docSnap.data();
            const remoteUpdatedAt = Number(env && env.updatedAt) || 0;
            if (remoteUpdatedAt <= lastLocalSnapshotUpdatedAt && state.accounts.length > 0) return false;

            const snap = await decryptVaultSnapshot(env);
            if (!snap || !snap.sheets || !vaultSessionToken || hasFreshSheetSync) return false;
            lastFirestoreSavedHash = env.hash || snap.hash || '';
            lastLocalSnapshotUpdatedAt = Math.max(lastLocalSnapshotUpdatedAt, remoteUpdatedAt);
            try {
                localStorage.setItem(STORAGE_KEYS.ENCRYPTED_CACHE, JSON.stringify(env));
            } catch (_) {}
            const count = applyVaultDataPayload(snap.sheets, snap.devices, {
                syncedAt: remoteUpdatedAt || Date.now(),
                fromCache: true,
                silent: true
            });
            return count > 0;
        } catch (_) {
            return false;
        }
    }

    // =========================================================================
    // 10B. ĐỒNG BỘ THIẾT BỊ REALTIME THEO TỪNG TÀI KHOẢN (AES-GCM, ATOMIC MERGE)
    // =========================================================================
    // Chỉ giữ patch ngắn hạn (2 phút) cho đồng bộ tức thì giữa máy đang mở; Google Sheet luôn là nguồn sự thật gốc!
    const DEVICE_PATCH_TTL_MS = 2 * 60 * 1000;

    function buildAccountPatchKey(sheetName, email, tenIdol) {
        const s = normalizeAlarmSheetName(sheetName).toLowerCase();
        const e = String(email || '').trim().toLowerCase();
        const a = removeVietnameseTones(tenIdol || '');
        return 'p_' + computeFastHash(`${s}::${e || a}`);
    }

    async function encryptDevicePatch(patchObj) {
        const key = await getVaultCacheCryptoKey();
        if (!key) return null;
        try {
            const iv = window.crypto.getRandomValues(new Uint8Array(12));
            const plainBytes = new TextEncoder().encode(JSON.stringify(patchObj));
            const cipherBuf = await window.crypto.subtle.encrypt({ name: 'AES-GCM', iv }, key, plainBytes);
            return {
                v: 1,
                iv: bytesToBase64Chunked(iv),
                ct: bytesToBase64Chunked(new Uint8Array(cipherBuf)),
                updatedAt: patchObj.updatedAt || Date.now(),
                clientId: patchObj.clientId || CLIENT_ID
            };
        } catch (_) {
            return null;
        }
    }

    async function decryptDevicePatch(envelope) {
        if (!envelope || envelope.v !== 1 || !envelope.iv || !envelope.ct) return null;
        const key = await getVaultCacheCryptoKey();
        if (!key) return null;
        try {
            const iv = base64ToBytes(envelope.iv);
            const ct = base64ToBytes(envelope.ct);
            const plainBuf = await window.crypto.subtle.decrypt({ name: 'AES-GCM', iv }, key, ct);
            const parsed = JSON.parse(new TextDecoder().decode(plainBuf));
            if (!parsed || typeof parsed !== 'object') return null;
            return {
                ...parsed,
                updatedAt: Number(envelope.updatedAt || parsed.updatedAt) || 0,
                clientId: envelope.clientId || parsed.clientId || ''
            };
        } catch (_) {
            return null;
        }
    }

    async function pushAccountDevicePatchToFirestore(acc, devicesList, updatedAt = Date.now()) {
        if (!vaultSessionToken || !acc) return;
        const cleanDevices = deduplicateFormattedDevices(devicesList);
        const deviceString = cleanDevices.join(', ');
        const patchKey = buildAccountPatchKey(acc._sheet, acc.email, acc.tenIdol);
        const patchObj = {
            sheet: acc._sheet,
            email: acc.email || '',
            tenIdol: acc.tenIdol || '',
            devices: cleanDevices,
            deviceString,
            updatedAt,
            clientId: CLIENT_ID
        };
        latestDevicePatches[patchKey] = patchObj;

        const ready = await waitForFirebaseReady(3000);
        if (!ready || !window.db || !window.fs) return;
        const encrypted = await encryptDevicePatch(patchObj);
        if (!encrypted) return;
        try {
            await window.fs.setDoc(
                window.fs.doc(window.db, '2fa_cache', 'vault_device_patches'),
                {
                    patches: { [patchKey]: encrypted },
                    updatedAt
                },
                { merge: true }
            );
        } catch (_) {}
    }

    function findAccountMatchingPatch(patch) {
        if (!patch || !Array.isArray(state.accounts) || !state.accounts.length) return null;
        const normSheet = normalizeAlarmSheetName(patch.sheet).toLowerCase();
        const normEmail = String(patch.email || '').trim().toLowerCase();
        const normName = removeVietnameseTones(patch.tenIdol || '');
        if (normEmail) {
            const byEmail = state.accounts.find(
                (a) =>
                    normalizeAlarmSheetName(a._sheet).toLowerCase() === normSheet &&
                    String(a.email || '').trim().toLowerCase() === normEmail
            );
            if (byEmail) return byEmail;
        }
        if (normName) {
            return (
                state.accounts.find(
                    (a) =>
                        normalizeAlarmSheetName(a._sheet).toLowerCase() === normSheet &&
                        removeVietnameseTones(a.tenIdol || '') === normName
                ) || null
            );
        }
        return null;
    }

    function applyDevicePatchesToStateAccounts(patchesMap, { onlyNewerThan = 0, silent = false } = {}) {
        if (!patchesMap || typeof patchesMap !== 'object' || !state.accounts.length) return false;
        const now = Date.now();
        let changedCount = 0;
        let touchedInspectedAcc = null;
        let inspectedConflict = false;

        Object.values(patchesMap).forEach((patch) => {
            if (!patch || !Array.isArray(patch.devices)) return;
            const patchTs = Number(patch.updatedAt) || 0;
            if (!patchTs || now - patchTs > DEVICE_PATCH_TTL_MS) return;
            if (onlyNewerThan > 0 && patchTs <= onlyNewerThan) return;

            const acc = findAccountMatchingPatch(patch);
            if (!acc) return;
            if (acc._deviceUpdatedAt && acc._deviceUpdatedAt >= patchTs) return;

            const nextDevices = deduplicateFormattedDevices(patch.devices);
            const nextStr = nextDevices.join(', ');
            const curStr = (acc._devices || []).join(', ');
            acc._deviceUpdatedAt = patchTs;
            if (nextStr === curStr) return;

            acc.thietBiIdol = nextStr;
            acc.thietBiTroLi = '';
            acc._devices = nextDevices;
            acc._hasTemp = nextDevices.some((d) => isTempDeviceText(d));
            acc._search = removeVietnameseTones(
                [acc._sheet, acc.team, acc.tenIdol, acc.tiktokId, acc.email, acc.daiLi, nextDevices.join(' ')].join(' ')
            );
            changedCount += 1;

            if (state.activeDrawer === 'inspector' && state.inspectedId === acc._id) {
                touchedInspectedAcc = acc;
                if (!isInspectorDirty()) {
                    state.inspectedDraftDevices = nextDevices.map((d) => splitDeviceRoleAndName(d));
                    state.inspectedOriginalDevicesStr = nextStr;
                } else {
                    inspectedConflict = true;
                }
            }
        });

        if (changedCount > 0) {
            rebuildLearnedStaffDeviceMap();
            reconcileTempAlarmsWithAccounts({ allowCreateAndSync: false });
            persistCurrentStateToEncryptedCache({ syncFirestore: false });
            renderSidebarNav();
            renderUrgentBanner();
            renderMetrics();
            renderDataRegion();
            if (touchedInspectedAcc && !inspectedConflict) {
                renderInspectorContent({ preserveScroll: true });
            } else if (inspectedConflict && !silent) {
                showToast(
                    `Thiết bị của ${touchedInspectedAcc.tenIdol} vừa được cập nhật từ máy khác. Hãy lưu hoặc đóng mở lại để xem bản mới nhất.`,
                    'warning',
                    3600
                );
            }
            if (state.activeDrawer === 'utility' && (state.utilityMode === 'alarms' || state.utilityMode === 'duplicates')) {
                renderUtilityDrawer();
            }
            if (!silent && !inspectedConflict) {
                showToast(`Đã đồng bộ thiết bị mới nhất từ máy khác (${changedCount} tài khoản).`, 'info', 2000);
            }
        }
        return changedCount > 0;
    }

    async function ingestRawDevicePatchesDoc(docData, { fromRealtime = false } = {}) {
        if (!docData || !docData.patches || typeof docData.patches !== 'object' || !vaultSessionToken) return false;
        const now = Date.now();
        const entries = Object.entries(docData.patches);
        const freshPatches = {};

        await Promise.all(
            entries.map(async ([k, env]) => {
                if (!env || typeof env !== 'object') return;
                const ts = Number(env.updatedAt) || 0;
                if (!ts || now - ts > DEVICE_PATCH_TTL_MS) return;
                const existing = latestDevicePatches[k];
                if (existing && existing.updatedAt >= ts) {
                    freshPatches[k] = existing;
                    return;
                }
                const dec = await decryptDevicePatch(env);
                if (dec) {
                    latestDevicePatches[k] = dec;
                    freshPatches[k] = dec;
                }
            })
        );

        if (!vaultSessionToken || !state.accounts.length) return false;
        const hasRemoteFromOtherClient = Object.values(freshPatches).some((p) => p && p.clientId !== CLIENT_ID);
        // TUYỆT ĐỐI không dùng onlyNewerThan = 0! Mọi patch cũ hơn lần đồng bộ Google Sheet gần nhất đều bị bỏ qua.
        const minAllowedTs = hasFreshSheetSync
            ? Math.max(0, Number(state.lastSyncedAt) || 0)
            : Math.max(0, (Number(state.lastSyncedAt) || 0) - 5000);
        return applyDevicePatchesToStateAccounts(freshPatches, {
            onlyNewerThan: minAllowedTs,
            silent: !fromRealtime || !hasRemoteFromOtherClient
        });
    }

    async function syncDevicePatchesFromFirestore() {
        const ready = await waitForFirebaseReady(3500);
        if (!ready || !window.db || !window.fs || !vaultSessionToken) return;
        try {
            const snap = await window.fs.getDoc(window.fs.doc(window.db, '2fa_cache', 'vault_device_patches'));
            if (!snap.exists()) return;
            await ingestRawDevicePatchesDoc(snap.data() || {}, { fromRealtime: false });
        } catch (_) {}
    }

    function stopDevicePatchesRealtime() {
        if (typeof devicePatchesUnsub === 'function') {
            try {
                devicePatchesUnsub();
            } catch (_) {}
        }
        devicePatchesUnsub = null;
    }

    function subscribeDevicePatchesRealtime() {
        if (devicePatchesUnsub || !window.db || !window.fs || typeof window.fs.onSnapshot !== 'function') return;
        let isInitialSnapshot = true;
        try {
            devicePatchesUnsub = window.fs.onSnapshot(
                window.fs.doc(window.db, '2fa_cache', 'vault_device_patches'),
                (snap) => {
                    const first = isInitialSnapshot;
                    isInitialSnapshot = false;
                    if (!vaultSessionToken || !snap.exists()) return;
                    // Lần bắn đầu tiên của onSnapshot không phải sự kiện realtime mới -> không hiện toast & chỉ nhận patch mới hơn lastSyncedAt
                    ingestRawDevicePatchesDoc(snap.data() || {}, { fromRealtime: !first }).catch(() => {});
                },
                () => {}
            );
        } catch (_) {}
    }

    function applyTiktokOverridesToLoadedAccounts() {
        const tiktokOverrides = loadTiktokOverrides();
        let changed = false;
        state.accounts.forEach((acc) => {
            const ovKey = getTiktokOverrideKey(acc._sheet, acc.email, acc.tenIdol);
            if (tiktokOverrides[ovKey] !== undefined) {
                const nextTt = String(tiktokOverrides[ovKey] || '').trim();
                if (nextTt !== acc.tiktokId) {
                    acc.tiktokId = nextTt;
                    acc._search = removeVietnameseTones(
                        [acc._sheet, acc.team, acc.tenIdol, acc.tiktokId, acc.email, acc.daiLi, acc._devices.join(' ')].join(' ')
                    );
                    changed = true;
                }
            }
        });
        if (changed) renderDataRegion();
    }

    function applyVaultDataPayload(
        sheetsMap,
        devices,
        { errors = {}, syncedAt = Date.now(), fetchStartedAt = 0, fromCache = false, silent = false } = {}
    ) {
        const prevInspectedAcc = state.inspectedId
            ? state.accounts.find((a) => a._id === state.inspectedId) || null
            : null;
        const inspectorWasOpen = state.activeDrawer === 'inspector' && Boolean(prevInspectedAcc);
        const inspectorWasDirty = inspectorWasOpen && isInspectorDirty();

        const prevBySheet = {};
        state.accounts.forEach((a) => {
            if (!prevBySheet[a._sheet]) prevBySheet[a._sheet] = [];
            prevBySheet[a._sheet].push(a);
        });

        const merged = [];
        const counts = { ALL: 0 };
        const tiktokOverrides = loadTiktokOverrides();
        // Khi tải dữ liệu tươi từ Google Sheet, CHỈ bảo toàn patch nào phát sinh SAU lúc bắt đầu tải Sheet (đang gửi song song)
        const patchCutoffTs = !fromCache && fetchStartedAt > 0 ? fetchStartedAt : syncedAt;

        SHEET_NAMES_ONLY.forEach((sheetName) => {
            const rawList = Array.isArray(sheetsMap[sheetName]) ? sheetsMap[sheetName] : [];
            const sheetHadError = Boolean(errors && errors[sheetName]);

            // Nếu bảng này bị lỗi mạng/timeout khi sync và đã có dữ liệu cũ -> GIỮ NGUYÊN bản cũ, KHÔNG xóa trắng!
            if (!fromCache && sheetHadError && rawList.length === 0 && prevBySheet[sheetName] && prevBySheet[sheetName].length > 0) {
                prevBySheet[sheetName].forEach((prevAcc) => {
                    merged.push(prevAcc);
                });
                counts[sheetName] = prevBySheet[sheetName].length;
                counts.ALL += prevBySheet[sheetName].length;
                return;
            }

            let sheetValid = 0;
            rawList.forEach((raw, idx) => {
                const clean = sanitizeRawAccount(raw, sheetName, idx);
                if (clean) {
                    const ovKey = getTiktokOverrideKey(clean._sheet, clean.email, clean.tenIdol);
                    if (tiktokOverrides[ovKey] !== undefined) {
                        clean.tiktokId = String(tiktokOverrides[ovKey] || '').trim();
                    }
                    // Gán mốc thời gian dữ liệu tươi từ Google Sheet để chặn mọi patch Firestore cũ hơn đè ngược lại!
                    if (!fromCache) {
                        clean._deviceUpdatedAt = fetchStartedAt || syncedAt;
                    }
                    // Chỉ giữ patch nếu nó thực sự được tạo SAU mốc fetchStartedAt (trong lúc request tải Sheet đang đi trên mạng)
                    const pKey = buildAccountPatchKey(clean._sheet, clean.email, clean.tenIdol);
                    const patch = latestDevicePatches[pKey];
                    if (patch && Array.isArray(patch.devices) && Number(patch.updatedAt) > patchCutoffTs) {
                        const patchedDevs = deduplicateFormattedDevices(patch.devices);
                        const patchedStr = patchedDevs.join(', ');
                        clean.thietBiIdol = patchedStr;
                        clean.thietBiTroLi = '';
                        clean._devices = patchedDevs;
                        clean._hasTemp = patchedDevs.some((d) => isTempDeviceText(d));
                        clean._deviceUpdatedAt = Number(patch.updatedAt);
                    }
                    clean._search = removeVietnameseTones(
                        [clean._sheet, clean.team, clean.tenIdol, clean.tiktokId, clean.email, clean.daiLi, clean._devices.join(' ')].join(' ')
                    );
                    merged.push(clean);
                    sheetValid += 1;
                }
            });
            counts[sheetName] = sheetValid;
            counts.ALL += sheetValid;
        });

        if (merged.length === 0 && state.accounts.length > 0 && fromCache) {
            return 0;
        }

        const nextDevices =
            Array.isArray(devices) && devices.length > 0
                ? Array.from(new Set([...devices, ...DEFAULT_DEVICES]))
                : state.configDevices;

        const nextHash = computeAccountsFingerprint(merged, nextDevices);

        const unchanged = !fromCache && Boolean(lastAppliedSnapshotHash) && nextHash === lastAppliedSnapshotHash;

        state.syncErrors = errors || {};
        state.lastSyncedAt = syncedAt;
        state.loadedFromCache = Boolean(fromCache);
        if (!fromCache) {
            hasFreshSheetSync = true;
        }

        if (unchanged) {
            // Dữ liệu mới từ Google Sheets khớp 100% với bản cache đang hiển thị -> chỉ cập nhật trạng thái đồng bộ & reconcile an toàn
            reconcileTempAlarmsWithAccounts({ allowCreateAndSync: !fromCache && tempAlarmsCloudSynced });
            renderSidebarNav();
            renderUrgentBanner();
            renderMetrics();
            return merged.length;
        }

        lastAppliedSnapshotHash = nextHash;
        state.accounts = merged;
        state.sheetCounts = counts;
        state.configDevices = nextDevices;

        // Áp quyền tối cao từ Roster Manager (system_config/idol_roster) cho Team & TikTok ID của các Idol hoạt động
        applyRosterAuthorityToAccounts();

        // Học thiết bị thực tế theo tên nhân sự từ toàn bộ 6 bảng
        rebuildLearnedStaffDeviceMap();

        // Khớp cảnh báo thiết bị [TẠM]: CHỈ cho phép tạo mới & ghi Firestore khi dữ liệu tươi từ Google Sheets đã về
        reconcileTempAlarmsWithAccounts({ allowCreateAndSync: !fromCache && tempAlarmsCloudSynced });

        // Khôi phục lại ID đang xem trong Inspector nếu thứ tự dòng thay đổi, giữ nguyên draft nếu người dùng đang gõ dở
        if (inspectorWasOpen && prevInspectedAcc) {
            const matched = merged.find(
                (a) =>
                    a._sheet === prevInspectedAcc._sheet &&
                    ((prevInspectedAcc.email && a.email.toLowerCase() === prevInspectedAcc.email.toLowerCase()) ||
                        a.tenIdol.toLowerCase() === prevInspectedAcc.tenIdol.toLowerCase())
            );
            if (matched) {
                state.inspectedId = matched._id;
                if (!inspectorWasDirty) {
                    state.inspectedDraftDevices = matched._devices.map((d) => splitDeviceRoleAndName(d));
                    state.inspectedOriginalDevicesStr = state.inspectedDraftDevices
                        .map(formatDeviceEntry)
                        .filter(Boolean)
                        .join(', ');
                    state.inspectedDraftTiktokId = String(matched.tiktokId || '').trim().replace(/^@+/, '');
                    state.inspectedOriginalTiktokId = state.inspectedDraftTiktokId;
                }
            }
        }

        if (inspectorWasDirty) {
            // Không vẽ đè lại Inspector để tránh mất nội dung đang nhập dở
            renderSidebarNav();
            renderMobileSheetStrip();
            renderUrgentBanner();
            renderMetrics();
            renderFilterButtons();
            renderDataRegion();
            updateBatchBar();
        } else {
            renderAll();
        }

        return merged.length;
    }

    async function bootstrapVaultData(showLoadingSkeleton = true, { silent = false } = {}) {
        if (!vaultSessionToken) return;
        const hasVisibleData = state.accounts.length > 0;
        state.isLoading = !hasVisibleData;
        state.isBackgroundSyncing = hasVisibleData;
        const refreshIcon = document.getElementById('refreshAllIcon');
        if (refreshIcon) refreshIcon.classList.add('ico-spin');
        if (showLoadingSkeleton && !hasVisibleData) {
            renderSkeletonView();
        } else if (hasVisibleData) {
            renderMetrics();
        }

        try {
            const fetchStartedAt = Date.now();
            const res = await callProxy(
                'vaultBootstrap',
                { sheets: SHEET_NAMES_ONLY, includeDevices: true },
                { timeoutMs: 32000 }
            );
            if (!vaultSessionToken) return;

            if (res && res.refreshedToken && res.refreshedToken.token) {
                vaultSessionToken = res.refreshedToken.token;
                vaultTokenExpiresAt = res.refreshedToken.expiresAt;
            }

            const sheetsMap = (res && res.sheets) || {};
            const syncErrors = (res && res.errors) || {};
            const prevHashBeforeSync = lastAppliedSnapshotHash;

            state.isBackgroundSyncing = false;
            const totalLoaded = applyVaultDataPayload(sheetsMap, res && res.devices, {
                errors: syncErrors,
                syncedAt: Date.now(),
                fetchStartedAt,
                fromCache: false,
                silent
            });

            // Lưu lại bản cache mã hóa AES-GCM từ state đã hợp nhất (bảo toàn sheet lỗi & patch realtime)
            if (totalLoaded > 0) {
                const mergedSheetsMap = buildSheetsMapFromCurrentState();
                writeEncryptedVaultCache(mergedSheetsMap, state.configDevices, { syncFirestore: true }).catch(() => {});
            }

            const overdueList = getOverdueAlarms();
            const errCount = Object.keys(syncErrors).length;
            const dataChanged = Boolean(prevHashBeforeSync && prevHashBeforeSync !== lastAppliedSnapshotHash);

            if (!silent) {
                if (errCount > 0) {
                    showToast(`Đã tải ${totalLoaded} tài khoản (${errCount} bảng gặp lỗi kết nối).`, 'warning', 2000);
                } else {
                    showToast(`Đồng bộ thành công ${totalLoaded} tài khoản trên 6 bảng.`, 'success', 2000);
                }
            } else if (dataChanged) {
                showToast(`Đã cập nhật dữ liệu mới nhất (${totalLoaded} tài khoản).`, 'info', 1800);
            }

            if (overdueList.length > 0 && (!silent || !hasVisibleData)) {
                setTimeout(() => {
                    showToast(`Cảnh báo: ${overdueList.length} thiết bị [TẠM] quá hạn cần đăng xuất!`, 'error', 2000);
                }, 450);
            }
        } catch (err) {
            state.isLoading = false;
            state.isBackgroundSyncing = false;
            if (state.accounts.length > 0) {
                // Giữ nguyên dữ liệu cache đang xem, không xóa màn hình khi mất mạng
                renderMetrics();
                if (!silent) {
                    showToast(err.message || 'Lỗi đồng bộ — đang giữ bản lưu gần nhất.', 'warning', 2200);
                }
            } else {
                renderErrorState(err.message || 'Không thể đồng bộ dữ liệu từ máy chủ.');
                showToast(err.message || 'Lỗi đồng bộ dữ liệu.', 'error', 2000);
            }
        } finally {
            state.isLoading = false;
            state.isBackgroundSyncing = false;
            if (refreshIcon) refreshIcon.classList.remove('ico-spin');
            if (state.accounts.length > 0) renderMetrics();
        }
    }

    // =========================================================================
    // 10B. GỢI Ý THIẾT BỊ THÔNG MINH THEO NHÂN SỰ & ĐỒNG BỘ TIKTOK ID OVERRIDES
    // =========================================================================
    let learnedStaffDeviceMap = {};

    function rebuildLearnedStaffDeviceMap() {
        const map = {};
        const addPair = (role, dev) => {
            const r = normalizeDeviceText(role);
            const d = normalizeDeviceText(dev);
            if (!r || !d) return;
            const k = removeVietnameseTones(r);
            if (!map[k]) map[k] = { displayName: r, devices: [] };
            if (!map[k].devices.some((x) => x.toLowerCase() === d.toLowerCase())) {
                map[k].devices.push(d);
            }
        };

        Object.entries(DEFAULT_STAFF_DEVICE_MAP).forEach(([role, devs]) => {
            devs.forEach((d) => addPair(role, d));
        });

        state.accounts.forEach((acc) => {
            acc._devices.forEach((raw) => {
                const parsed = splitDeviceRoleAndName(raw);
                if (parsed.role && parsed.device) addPair(parsed.role, parsed.device);
            });
        });

        learnedStaffDeviceMap = map;
    }

    function getSuggestedDevicesForRole(roleName) {
        const norm = removeVietnameseTones(roleName);
        if (!norm) return [];
        if (learnedStaffDeviceMap[norm]) return learnedStaffDeviceMap[norm].devices;
        // Khớp gần đúng nếu người dùng mới gõ 1 phần tên
        const partial = Object.entries(learnedStaffDeviceMap).find(([k]) => k.startsWith(norm) || norm.startsWith(k));
        return partial ? partial[1].devices : [];
    }

    function getAllStaffRoleSuggestions() {
        const seen = new Set();
        const out = [];
        const push = (r) => {
            const clean = normalizeDeviceText(r);
            if (!clean) return;
            const k = removeVietnameseTones(clean);
            if (!seen.has(k)) {
                seen.add(k);
                out.push(clean);
            }
        };
        STAFF_ROLE_SUGGESTIONS.forEach(push);
        Object.values(learnedStaffDeviceMap).forEach((v) => push(v.displayName));
        return out;
    }

    function getTiktokOverrideKey(sheetName, email, tenIdol) {
        const e = String(email || '').trim().toLowerCase();
        const n = removeVietnameseTones(tenIdol || '');
        return `${normalizeAlarmSheetName(sheetName).toLowerCase()}::${e || n}`;
    }

    function loadTiktokOverrides() {
        try {
            const raw = JSON.parse(localStorage.getItem(STORAGE_KEYS.TIKTOK_OVERRIDES) || '{}');
            return raw && typeof raw === 'object' ? raw : {};
        } catch (_) {
            return {};
        }
    }

    function waitForFirebaseReady(timeoutMs = 4500) {
        if (window.db && window.fs) return Promise.resolve(true);
        return new Promise((resolve) => {
            let done = false;
            const finish = () => {
                if (done) return;
                done = true;
                window.removeEventListener('ps-firebase-ready', onReady);
                clearTimeout(timer);
                resolve(Boolean(window.db && window.fs));
            };
            const onReady = () => finish();
            window.addEventListener('ps-firebase-ready', onReady, { once: true });
            const timer = setTimeout(finish, timeoutMs);
            // Dự phòng trường hợp module vừa hoàn tất ngay trước lúc đăng ký listener
            if (window.db && window.fs) finish();
        });
    }

    async function syncTiktokOverridesFromFirestore() {
        const ready = await waitForFirebaseReady(3500);
        if (!ready || !window.db || !window.fs) return;
        try {
            const snap = await window.fs.getDoc(window.fs.doc(window.db, '2fa_cache', 'tiktok_id_overrides'));
            if (!snap.exists()) return;
            const remote = snap.data()?.overrides;
            if (remote && typeof remote === 'object') {
                const merged = { ...loadTiktokOverrides(), ...remote };
                localStorage.setItem(STORAGE_KEYS.TIKTOK_OVERRIDES, JSON.stringify(merged));
            }
        } catch (_) {}
    }

    function saveTiktokOverride(acc, newTiktokId) {
        const key = getTiktokOverrideKey(acc._sheet, acc.email, acc.tenIdol);
        const all = loadTiktokOverrides();
        all[key] = newTiktokId;
        try {
            localStorage.setItem(STORAGE_KEYS.TIKTOK_OVERRIDES, JSON.stringify(all));
        } catch (_) {}
        if (window.db && window.fs) {
            window.fs
                .setDoc(window.fs.doc(window.db, '2fa_cache', 'tiktok_id_overrides'), {
                    overrides: all,
                    updatedAt: Date.now()
                })
                .catch(() => {});
        }
    }

    async function saveAccountTiktokId(acc, rawNewId) {
        if (!acc) return false;
        const cleanId = String(rawNewId || '').trim().replace(/^@+/, '');
        if (cleanId === String(acc.tiktokId || '').trim().replace(/^@+/, '')) return true;

        touchActivity();
        acc.tiktokId = cleanId;
        acc._search = removeVietnameseTones(
            [acc._sheet, acc.team, acc.tenIdol, acc.tiktokId, acc.email, acc.daiLi, acc._devices.join(' ')].join(' ')
        );
        saveTiktokOverride(acc, cleanId);

        let sheetSynced = false;
        try {
            const res = await callProxy('updateTiktokIdToMasterSheet', {
                targetEmail: acc.email,
                targetName: acc.tenIdol,
                newTiktokId: cleanId,
                sheetName: acc._sheet
            });
            sheetSynced = Boolean(res && res.success);
        } catch (_) {
            sheetSynced = false;
        }

        addAuditLog('UPDATE_TIKTOK_ID', `Cập nhật TikTok ID (${acc.tenIdol})`, cleanId ? `@${cleanId}` : '(Xóa ID)');
        showToast(
            sheetSynced ? `Đã lưu TikTok ID @${cleanId} lên Google Sheet!` : `Đã cập nhật @${cleanId} (đồng bộ cloud).`,
            'success',
            2000
        );
        persistCurrentStateToEncryptedCache();
        renderAll();
        return true;
    }

    // =========================================================================
    // 11. FORWARD MAIL CACHE & QUÉT HÀNG LOẠT
    // =========================================================================
    function loadForwardCacheFromStorage() {
        let saved = {};
        try {
            saved = JSON.parse(localStorage.getItem(STORAGE_KEYS.FORWARD_CACHE) || '{}') || {};
        } catch (_) {}
        state.forwardCache = { ...PRE_VERIFIED_FORWARD_EMAILS, ...saved };
    }

    function persistForwardCache() {
        try {
            localStorage.setItem(STORAGE_KEYS.FORWARD_CACHE, JSON.stringify(state.forwardCache));
        } catch (_) {}
    }

    function getForwardStatus(email) {
        const key = String(email || '').trim().toLowerCase();
        if (!key) return null;
        return state.forwardCache[key] || null;
    }

    // =========================================================================
    // 12. CẢNH BÁO THIẾT BỊ [TẠM] QUÁ HẠN (KHỚP 100% SCHEMA 2FA.HTML & FIRESTORE)
    // =========================================================================
    function normalizeAlarmSheetName(sheetName) {
        const lower = String(sheetName || '').trim().toLowerCase();
        if (lower === 'velion technologies' || lower === 'velion') return 'Velion';
        if (lower.includes('prime radiant') || lower.includes('radiant')) return 'Prime Radiant';
        if (lower.includes('idol team')) return 'Idol Team';
        if (lower.includes('mới') || lower.includes('moi') || lower.includes('waiting')) return 'Acc Idol mới';
        if (lower.includes('retire')) return 'Acc Idol Retire';
        return 'Passion Star';
    }

    const DELETED_ALARM_TTL_MS = 14 * ONE_DAY_MS;

    function buildTempAlarmId(sheetName, account, device, email = '') {
        const s = normalizeAlarmSheetName(sheetName).toLowerCase();
        const e = String(email || '').trim().toLowerCase();
        const a = String(account || '').trim().toLowerCase();
        const d = normalizeDeviceText(device).toLowerCase();
        const identity = e ? `${e}|${a}` : a;
        return `${s}::${identity}::${d}`;
    }

    function buildLegacyTempAlarmId(sheetName, account, device) {
        const s = normalizeAlarmSheetName(sheetName).toLowerCase();
        const a = String(account || '').trim().toLowerCase();
        const d = normalizeDeviceText(device).toLowerCase();
        return `${s}::${a}::${d}`;
    }

    function buildTempAlarmDeviceKey(sheetName, account, device, email = '') {
        const s = normalizeAlarmSheetName(sheetName).toLowerCase();
        const e = String(email || '').trim().toLowerCase();
        const a = removeVietnameseTones(account || '');
        const d = removeVietnameseTones(stripTempPrefix(device));
        return `${s}::${e || a}::${d}`;
    }

    function getTempAlarmDeletionTs(deletedMap, item) {
        if (!deletedMap || !item) return 0;
        const ids = [
            item.id,
            buildTempAlarmId(item.sheetName, item.account, item.device, item.email),
            buildLegacyTempAlarmId(item.sheetName, item.account, item.device),
            buildTempAlarmDeviceKey(item.sheetName, item.account, item.device, item.email)
        ].filter(Boolean);
        let maxTs = 0;
        ids.forEach((k) => {
            const ts = Number(deletedMap[k]) || 0;
            if (ts > maxTs) maxTs = ts;
        });
        return maxTs;
    }

    function mergeDeletedTempAlarmMaps(mapA, mapB) {
        const cutoff = Date.now() - DELETED_ALARM_TTL_MS;
        const out = {};
        const ingest = (m) => {
            if (!m || typeof m !== 'object') return;
            Object.entries(m).forEach(([k, v]) => {
                const ts = Number(v) || 0;
                if (k && ts >= cutoff && (!out[k] || ts > out[k])) {
                    out[k] = ts;
                }
            });
        };
        ingest(mapA);
        ingest(mapB);
        return out;
    }

    function findMatchingTempAlarm(alarms, sheetName, account, device, email = '') {
        if (!Array.isArray(alarms) || !alarms.length) return null;
        const normSheet = normalizeAlarmSheetName(sheetName).toLowerCase();
        const normEmail = String(email || '').trim().toLowerCase();
        const normAcc = removeVietnameseTones(account || '');
        const normDevFull = removeVietnameseTones(normalizeDeviceText(device));
        const normDevClean = removeVietnameseTones(stripTempPrefix(device));
        const targetId = buildTempAlarmId(sheetName, account, device, email);
        const legacyId = buildLegacyTempAlarmId(sheetName, account, device);

        const candidates = alarms.filter((a) => {
            if (!a) return false;
            if (a.id === targetId || a.id === legacyId) return true;
            if (normalizeAlarmSheetName(a.sheetName).toLowerCase() !== normSheet) return false;
            const aDevFull = removeVietnameseTones(normalizeDeviceText(a.device));
            const aDevClean = removeVietnameseTones(stripTempPrefix(a.device));
            const devMatched = aDevFull === normDevFull || (normDevClean && aDevClean === normDevClean);
            if (!devMatched) return false;

            const aEmail = String(a.email || '').trim().toLowerCase();
            if (normEmail && aEmail) return aEmail === normEmail;
            return removeVietnameseTones(a.account || '') === normAcc;
        });

        if (!candidates.length) return null;
        if (candidates.length === 1) return candidates[0];

        // Luôn ưu tiên bản ghi có mốc thời gian thật (!preExisting), sau đó mới tới bản mới nhất (addedAt lớn nhất)
        candidates.sort((x, y) => {
            const xPre = x.preExisting === true ? 1 : 0;
            const yPre = y.preExisting === true ? 1 : 0;
            if (xPre !== yPre) return xPre - yPre;
            return (Number(y.addedAt) || 0) - (Number(x.addedAt) || 0);
        });
        return candidates[0];
    }

    function loadTempAlarmsFromStorage() {
        try {
            const raw = JSON.parse(localStorage.getItem(STORAGE_KEYS.TEMP_ALARMS) || '[]');
            // Tự dọn bản ghi giả preExisting:true (không có dateAdded) do bản cũ tạo nhầm trước khi đồng bộ Firestore
            state.tempAlarms = Array.isArray(raw)
                ? raw.filter((a) => a && !(a.preExisting === true && !a.dateAdded))
                : [];
        } catch (_) {
            state.tempAlarms = [];
        }
    }

    function loadDeletedTempAlarmIds() {
        try {
            const raw = JSON.parse(localStorage.getItem(STORAGE_KEYS.TEMP_ALARMS_DELETED) || '{}');
            return mergeDeletedTempAlarmMaps(raw, null);
        } catch (_) {
            return {};
        }
    }

    function mergeTempAlarmLists(localList, remoteList, mergedDeleted) {
        const merged = [];
        const upsert = (item) => {
            if (!item || !item.id) return;
            const delAt = getTempAlarmDeletionTs(mergedDeleted, item);
            if (delAt > 0 && delAt >= (Number(item.addedAt) || 0)) return;

            const existing = findMatchingTempAlarm(
                merged,
                item.sheetName,
                item.account,
                item.device,
                item.email
            );
            if (!existing) {
                merged.push(item);
                return;
            }
            const idx = merged.indexOf(existing);
            const exPre = existing.preExisting === true;
            const itPre = item.preExisting === true;
            if (exPre && !itPre) {
                // Bản ghi thật luôn thay thế bản ghi preExisting (tồn đọng)
                merged[idx] = item;
            } else if (!exPre && itPre) {
                // Giữ bản ghi thật
            } else if ((Number(item.addedAt) || 0) > (Number(existing.addedAt) || 0)) {
                merged[idx] = item;
            }
        };

        (Array.isArray(localList) ? localList : []).forEach(upsert);
        (Array.isArray(remoteList) ? remoteList : []).forEach(upsert);
        return merged;
    }

    async function saveTempAlarms(
        alarms,
        { syncFirestore = false, deletedIds = null, mergeRemoteBeforeWrite = false, touchedAccountFilter = null } = {}
    ) {
        state.tempAlarms = Array.isArray(alarms) ? alarms : [];
        let mergedDeleted = mergeDeletedTempAlarmMaps(deletedIds ? deletedIds : loadDeletedTempAlarmIds(), null);
        try {
            localStorage.setItem(STORAGE_KEYS.TEMP_ALARMS, JSON.stringify(state.tempAlarms));
            localStorage.setItem(STORAGE_KEYS.TEMP_ALARMS_DELETED, JSON.stringify(mergedDeleted));
        } catch (_) {}

        if (!syncFirestore) return;
        const ready = await waitForFirebaseReady(3000);
        if (!ready || !window.db || !window.fs) return;

        try {
            let finalAlarms = state.tempAlarms;
            if (mergeRemoteBeforeWrite) {
                try {
                    const snap = await window.fs.getDoc(window.fs.doc(window.db, '2fa_cache', 'temp_device_alarms'));
                    if (snap.exists()) {
                        const docData = snap.data() || {};
                        const combinedDeleted = mergeDeletedTempAlarmMaps(docData.deletedIds || {}, mergedDeleted);
                        // Không hồi sinh deletedIds cũ nếu alarm mới thêm có addedAt mới hơn
                        state.tempAlarms.forEach((localEntry) => {
                            if (!localEntry || !localEntry.id) return;
                            const addedAt = Number(localEntry.addedAt) || 0;
                            const keys = [
                                localEntry.id,
                                buildTempAlarmId(localEntry.sheetName, localEntry.account, localEntry.device, localEntry.email),
                                buildLegacyTempAlarmId(localEntry.sheetName, localEntry.account, localEntry.device),
                                buildTempAlarmDeviceKey(localEntry.sheetName, localEntry.account, localEntry.device, localEntry.email)
                            ];
                            keys.forEach((k) => {
                                if (k && (Number(combinedDeleted[k]) || 0) < addedAt) {
                                    delete combinedDeleted[k];
                                }
                            });
                        });
                        mergedDeleted = combinedDeleted;

                        const remoteOthers = Array.isArray(docData.alarms)
                            ? docData.alarms.filter((ra) => !(touchedAccountFilter && touchedAccountFilter(ra)))
                            : [];
                        finalAlarms = mergeTempAlarmLists(state.tempAlarms, remoteOthers, mergedDeleted);
                        state.tempAlarms = finalAlarms;
                        try {
                            localStorage.setItem(STORAGE_KEYS.TEMP_ALARMS, JSON.stringify(state.tempAlarms));
                            localStorage.setItem(STORAGE_KEYS.TEMP_ALARMS_DELETED, JSON.stringify(mergedDeleted));
                        } catch (_) {}
                    }
                } catch (_) {}
            }

            await window.fs.setDoc(window.fs.doc(window.db, '2fa_cache', 'temp_device_alarms'), {
                alarms: finalAlarms,
                deletedIds: mergedDeleted,
                updatedAt: Date.now(),
                updatedBy: CLIENT_ID
            });
        } catch (_) {}
    }

    function applyRemoteTempAlarmsDoc(docData) {
        if (!docData || !Array.isArray(docData.alarms)) return false;
        const cleanRemoteAlarms = docData.alarms.filter((a) => a && !(a.preExisting === true && !a.dateAdded));
        const mergedDeleted = mergeDeletedTempAlarmMaps(loadDeletedTempAlarmIds(), docData.deletedIds || {});
        // Nếu phía remote có bản ghi alarm mới hơn mốc xóa cũ ở local -> gỡ mốc xóa đó
        cleanRemoteAlarms.forEach((remote) => {
            if (!remote || !remote.id) return;
            const addedAt = Number(remote.addedAt) || 0;
            [
                remote.id,
                buildTempAlarmId(remote.sheetName, remote.account, remote.device, remote.email),
                buildLegacyTempAlarmId(remote.sheetName, remote.account, remote.device),
                buildTempAlarmDeviceKey(remote.sheetName, remote.account, remote.device, remote.email)
            ].forEach((k) => {
                if (k && addedAt > (Number(mergedDeleted[k]) || 0)) {
                    delete mergedDeleted[k];
                }
            });
        });
        const merged = mergeTempAlarmLists(state.tempAlarms, cleanRemoteAlarms, mergedDeleted);
        saveTempAlarms(merged, { syncFirestore: false, deletedIds: mergedDeleted });
        return true;
    }

    async function syncTempAlarmsFromFirestore(force = false) {
        const ready = await waitForFirebaseReady(4500);
        if (!ready || !window.db || !window.fs) return;
        try {
            const snap = await window.fs.getDoc(window.fs.doc(window.db, '2fa_cache', 'temp_device_alarms'));
            if (!snap.exists()) return;
            applyRemoteTempAlarmsDoc(snap.data() || {});
        } catch (_) {}
    }

    function stopTempAlarmsRealtime() {
        if (typeof tempAlarmsUnsub === 'function') {
            try {
                tempAlarmsUnsub();
            } catch (_) {}
        }
        tempAlarmsUnsub = null;
    }

    function subscribeTempAlarmsRealtime() {
        if (tempAlarmsUnsub || !window.db || !window.fs || typeof window.fs.onSnapshot !== 'function') return;
        try {
            tempAlarmsUnsub = window.fs.onSnapshot(
                window.fs.doc(window.db, '2fa_cache', 'temp_device_alarms'),
                (snap) => {
                    if (!vaultSessionToken || !snap.exists()) return;
                    const changed = applyRemoteTempAlarmsDoc(snap.data() || {});
                    if (changed && state.accounts.length > 0) {
                        tempAlarmsCloudSynced = true;
                        // TUYỆT ĐỐI không đẩy ngược từ onSnapshot lên Firestore để triệt tiêu vòng lặp hồi sinh giữa Điện thoại <-> PC
                        reconcileTempAlarmsWithAccounts({ allowCreateAndSync: false });
                        renderSidebarNav();
                        renderUrgentBanner();
                        renderMetrics();
                        renderDataRegion();
                        if (state.activeDrawer === 'utility' && state.utilityMode === 'alarms') {
                            renderUtilityDrawer();
                        }
                    }
                },
                () => {}
            );
        } catch (_) {}
    }

    function normalizeAlarmDateAdded(alarm) {
        if (!alarm) return '';
        if (typeof alarm.dateAdded === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(alarm.dateAdded.trim())) {
            return alarm.dateAdded.trim();
        }
        if (typeof alarm.addedAt === 'number' && Number.isFinite(alarm.addedAt) && alarm.addedAt > 0) {
            return getTodayVN(alarm.addedAt);
        }
        return '';
    }

    function isAlarmOverdue(alarm, nowMs = Date.now(), todayVN = getTodayVN(nowMs)) {
        if (!alarm) return false;
        if (alarm.preExisting === true) return true;
        const dateAdded = normalizeAlarmDateAdded(alarm);
        if (dateAdded && dateAdded !== todayVN) return true;
        if (typeof alarm.addedAt === 'number' && Number.isFinite(alarm.addedAt) && nowMs - alarm.addedAt >= ONE_DAY_MS) {
            return true;
        }
        return false;
    }

    function reconcileTempAlarmsWithAccounts({ allowCreateAndSync = false } = {}) {
        if (!state.accounts.length) return;
        const knownAlarms = [...state.tempAlarms];
        const deletedIds = loadDeletedTempAlarmIds();
        const activeAlarms = [];
        const seenKeys = new Set();
        const nowMs = Date.now();
        const todayVN = getTodayVN(nowMs);
        let addedFreshTracking = false;
        let removedStaleFromSheet = false;

        state.accounts.forEach((acc) => {
            const sheetErrored = Boolean(state.syncErrors && state.syncErrors[acc._sheet]);
            acc._devices.forEach((dev) => {
                if (!isTempDeviceText(dev)) return;
                const canonicalId = buildTempAlarmId(acc._sheet, acc.tenIdol, dev, acc.email);
                const dedupKey = buildTempAlarmDeviceKey(acc._sheet, acc.tenIdol, dev, acc.email);
                if (seenKeys.has(dedupKey)) return;
                seenKeys.add(dedupKey);

                const existing = findMatchingTempAlarm(knownAlarms, acc._sheet, acc.tenIdol, dev, acc.email);
                if (existing) {
                    activeAlarms.push({
                        ...existing,
                        id: existing.id || canonicalId,
                        account: acc.tenIdol,
                        email: acc.email,
                        tiktokId: acc.tiktokId,
                        sheetName: acc._sheet,
                        device: dev,
                        dateAdded: normalizeAlarmDateAdded(existing) || todayVN
                    });
                } else if (allowCreateAndSync && tempAlarmsCloudSynced && hasFreshSheetSync && !sheetErrored) {
                    // Nếu thiết bị này vừa bị máy khác đánh dấu xóa trong 2 phút gần nhất -> KHÔNG hồi sinh!
                    const recentDelTs = getTempAlarmDeletionTs(deletedIds, {
                        id: canonicalId,
                        sheetName: acc._sheet,
                        account: acc.tenIdol,
                        email: acc.email,
                        device: dev
                    });
                    if (recentDelTs > 0 && nowMs - recentDelTs < 120000) {
                        return;
                    }
                    // Thiết bị [TẠM] có thật trên Google Sheet nhưng chưa có mốc theo dõi trên Firestore -> bắt đầu theo dõi từ hôm nay
                    activeAlarms.push({
                        id: canonicalId,
                        sheetName: acc._sheet,
                        account: acc.tenIdol,
                        email: acc.email,
                        tiktokId: acc.tiktokId,
                        device: dev,
                        addedAt: nowMs,
                        dateAdded: todayVN,
                        preExisting: false
                    });
                    addedFreshTracking = true;
                }
            });
        });

        // Khi đã có dữ liệu tươi từ Google Sheet (và không lỗi), dọn sạch các alarm mồ côi trên Firestore nếu thiết bị đó đã bị gỡ trên Sheet
        if (allowCreateAndSync && tempAlarmsCloudSynced && hasFreshSheetSync) {
            knownAlarms.forEach((oldAlarm) => {
                if (!oldAlarm || !oldAlarm.id) return;
                const oldSheetNorm = normalizeAlarmSheetName(oldAlarm.sheetName);
                const sheetErrored = Boolean(state.syncErrors && state.syncErrors[oldSheetNorm]);
                if (sheetErrored) return;
                const oldKey = buildTempAlarmDeviceKey(oldAlarm.sheetName, oldAlarm.account, oldAlarm.device, oldAlarm.email);
                if (!seenKeys.has(oldKey)) {
                    [
                        oldAlarm.id,
                        buildTempAlarmId(oldAlarm.sheetName, oldAlarm.account, oldAlarm.device, oldAlarm.email),
                        buildLegacyTempAlarmId(oldAlarm.sheetName, oldAlarm.account, oldAlarm.device),
                        oldKey
                    ].forEach((k) => {
                        if (k) deletedIds[k] = nowMs;
                    });
                    removedStaleFromSheet = true;
                }
            });
        }

        const shouldPushCloud = allowCreateAndSync && (addedFreshTracking || removedStaleFromSheet);
        saveTempAlarms(activeAlarms, {
            syncFirestore: shouldPushCloud,
            mergeRemoteBeforeWrite: shouldPushCloud,
            deletedIds
        });
    }

    function getOverdueAlarms(sheetScope = 'ALL') {
        const nowMs = Date.now();
        const todayVN = getTodayVN(nowMs);
        const normScope = sheetScope && sheetScope !== 'ALL' ? normalizeAlarmSheetName(sheetScope).toLowerCase() : '';
        return state.tempAlarms.filter((a) => {
            if (!isAlarmOverdue(a, nowMs, todayVN)) return false;
            if (normScope && normalizeAlarmSheetName(a.sheetName).toLowerCase() !== normScope) return false;
            return true;
        });
    }

    function isAccountDeviceOverdue(acc, devText) {
        if (!isTempDeviceText(devText)) return false;
        const found = findMatchingTempAlarm(state.tempAlarms, acc._sheet, acc.tenIdol, devText, acc.email);
        return found ? isAlarmOverdue(found) : false;
    }

    // =========================================================================
    // 13. LỌC & SẮP XẾP DỮ LIỆU XUYÊN SUỐT 6 BẢNG
    // =========================================================================
    function getFilteredAccounts() {
        const q = removeVietnameseTones(state.searchQuery);
        const f = state.filters;

        const list = state.accounts.filter((acc) => {
            if (state.activeSheet !== 'ALL' && acc._sheet !== state.activeSheet) return false;

            if (q && !acc._search.includes(q)) return false;

            if (f.team !== 'all') {
                const normTeam = removeVietnameseTones(acc.team);
                const rosterOpt = window.PSRoster
                    ? window.PSRoster.getFilterOptions().find((o) => o.value === f.team)
                    : null;
                if (rosterOpt && Array.isArray(rosterOpt.matchTerms)) {
                    const matched = rosterOpt.matchTerms.some((term) => normTeam.includes(removeVietnameseTones(term)));
                    if (!matched) return false;
                } else if (!normTeam.includes(removeVietnameseTones(f.team))) {
                    return false;
                }
            }

            if (f.twofa === 'has_2fa' && !acc._has2fa) return false;
            if (f.twofa === 'no_2fa' && acc._has2fa) return false;

            if (f.forward !== 'all') {
                const fwd = getForwardStatus(acc.email);
                const isFwd = Boolean(fwd && fwd.hasMail);
                if (f.forward === 'forwarded' && !isFwd) return false;
                if (f.forward === 'unforwarded' && isFwd) return false;
            }

            if (f.holder !== 'all') {
                if (f.holder === '__temp__') {
                    if (!acc._hasTemp) return false;
                } else {
                    const devBlob = removeVietnameseTones(acc._devices.join(' '));
                    if (!devBlob.includes(removeVietnameseTones(f.holder))) return false;
                }
            }

            return true;
        });

        if (f.sort === 'idol_asc') {
            list.sort((a, b) => a.tenIdol.localeCompare(b.tenIdol, 'vi'));
        } else if (f.sort === 'team_asc') {
            list.sort((a, b) => a.team.localeCompare(b.team, 'vi'));
        } else if (f.sort === 'twofa_first') {
            list.sort((a, b) => Number(b._has2fa) - Number(a._has2fa));
        } else if (f.sort === 'missing_twofa') {
            list.sort((a, b) => Number(a._has2fa) - Number(b._has2fa));
        } else if (f.sort === 'temp_first') {
            list.sort((a, b) => Number(b._hasTemp) - Number(a._hasTemp));
        }

        return list;
    }

    function hasActiveFilters() {
        return (
            state.filters.team !== 'all' ||
            state.filters.twofa !== 'all' ||
            state.filters.forward !== 'all' ||
            state.filters.holder !== 'all' ||
            state.filters.sort !== 'default' ||
            Boolean(state.searchQuery.trim())
        );
    }

    // =========================================================================
    // 14. CUSTOM DROPDOWN POPOVER & MOBILE BOTTOM SHEET (0 THẺ <SELECT>)
    // =========================================================================
    let activeDropdownCleanup = null;

    function closeDropdown() {
        const backdrop = document.getElementById('cdBackdrop');
        const menu = document.getElementById('cdMenu');
        if (backdrop) backdrop.classList.add('hidden');
        if (menu) {
            menu.classList.remove('open');
            setTimeout(() => {
                if (!menu.classList.contains('open')) menu.classList.add('hidden');
            }, 150);
        }
        document.querySelectorAll('.cd-trigger.open').forEach((el) => el.classList.remove('open'));
        if (activeDropdownCleanup) {
            activeDropdownCleanup();
            activeDropdownCleanup = null;
        }
        syncBodyScrollLock();
    }

    function openCustomDropdown({ triggerEl, title, options, selectedValue, searchable = false, onSelect }) {
        closeDropdown();
        const backdrop = document.getElementById('cdBackdrop');
        const menu = document.getElementById('cdMenu');
        if (!backdrop || !menu) return;

        if (triggerEl) triggerEl.classList.add('open');

        let searchTerm = '';

        const renderOptions = () => {
            const norm = removeVietnameseTones(searchTerm);
            const filtered = norm
                ? options.filter((o) => removeVietnameseTones(o.label + ' ' + (o.meta || '')).includes(norm))
                : options;

            const listEl = menu.querySelector('.cd-list');
            if (!listEl) return;
            if (filtered.length === 0) {
                listEl.innerHTML = `<div style="padding:14px;text-align:center;font-size:12px;color:var(--text-muted);">Không tìm thấy lựa chọn phù hợp</div>`;
                return;
            }
            listEl.innerHTML = filtered
                .map((opt) => {
                    const isSel = String(opt.value) === String(selectedValue);
                    const dotHtml = opt.dot
                        ? `<span class="cd-dot" style="background:${escapeHtml(opt.dot)};"></span>`
                        : opt.icon
                          ? `<i class="fa-solid ${escapeHtml(opt.icon)}" style="width:14px;text-align:center;font-size:11.5px;opacity:0.8;"></i>`
                          : '';
                    const metaHtml = opt.meta ? `<span class="cd-option-meta">${escapeHtml(opt.meta)}</span>` : '';
                    const checkHtml = isSel ? `<i class="fa-solid fa-check cd-check"></i>` : '';
                    return `
                        <button type="button" class="cd-option ${isSel ? 'selected' : ''}" data-val="${escapeHtml(opt.value)}" role="option" aria-selected="${isSel}">
                            <span class="cd-option-left">${dotHtml}<span>${escapeHtml(opt.label)}</span></span>
                            <span style="display:flex;align-items:center;gap:8px;">${metaHtml}${checkHtml}</span>
                        </button>
                    `;
                })
                .join('');

            listEl.querySelectorAll('.cd-option').forEach((btn) => {
                btn.addEventListener('click', () => {
                    const val = btn.getAttribute('data-val');
                    closeDropdown();
                    if (typeof onSelect === 'function') onSelect(val);
                });
            });
        };

        menu.innerHTML = `
            <div class="cd-sheet-header">
                <div class="cd-sheet-handle"></div>
                <div class="cd-sheet-title">${escapeHtml(title || 'Chọn tùy chọn')}</div>
            </div>
            ${
                searchable
                    ? `<div class="cd-search-wrap"><input type="text" class="cd-search-input" placeholder="Tìm nhanh..." autocomplete="off"></div>`
                    : ''
            }
            <div class="cd-list"></div>
        `;

        renderOptions();

        if (searchable) {
            const sInput = menu.querySelector('.cd-search-input');
            sInput?.addEventListener('input', (e) => {
                searchTerm = e.target.value;
                renderOptions();
            });
            if (window.innerWidth > 767) {
                setTimeout(() => sInput?.focus(), 40);
            }
        }

        backdrop.classList.remove('hidden');
        menu.classList.remove('hidden');

        // Định vị popover trên desktop (mobile dùng CSS Bottom Sheet)
        if (window.innerWidth > 767 && triggerEl) {
            const rect = triggerEl.getBoundingClientRect();
            const menuW = Math.max(230, rect.width);
            const left = Math.min(rect.left, window.innerWidth - menuW - 14);
            const spaceBelow = window.innerHeight - rect.bottom;
            const top = spaceBelow > 240 ? rect.bottom + 6 : Math.max(14, rect.top - 320);
            menu.style.left = `${Math.max(12, left)}px`;
            menu.style.top = `${top}px`;
            menu.style.width = `${menuW}px`;
        } else {
            menu.style.left = '';
            menu.style.top = '';
            menu.style.width = '';
        }

        requestAnimationFrame(() => {
            menu.classList.add('open');
            syncBodyScrollLock();
        });

        const onResize = () => closeDropdown();
        window.addEventListener('resize', onResize, { once: true });
        activeDropdownCleanup = () => window.removeEventListener('resize', onResize);
    }

    function getTeamDropdownOptions() {
        const opts = [{ value: 'all', label: 'Tất cả Team', dot: '#64748b' }];
        if (window.PSRoster && typeof window.PSRoster.getFilterOptions === 'function') {
            window.PSRoster.getFilterOptions().forEach((o) => {
                opts.push({ value: o.value, label: o.label, dot: '#10b981' });
            });
            return opts;
        }
        const teams = new Map();
        state.accounts.forEach((a) => {
            if (a.team) teams.set(a.team, (teams.get(a.team) || 0) + 1);
        });
        Array.from(teams.entries())
            .sort((a, b) => a[0].localeCompare(b[0], 'vi'))
            .forEach(([team, count]) => {
                opts.push({ value: team, label: team, meta: String(count), dot: '#10b981' });
            });
        return opts;
    }

    function openFilterDropdown(kind, triggerEl) {
        if (kind === 'team') {
            const opts = getTeamDropdownOptions();
            openCustomDropdown({
                triggerEl,
                title: 'Lọc theo Team',
                options: opts,
                selectedValue: state.filters.team,
                searchable: true,
                onSelect: (val) => {
                    state.filters.team = val;
                    renderFilterButtons();
                    renderDataRegion();
                }
            });
        } else if (kind === 'twofa') {
            openCustomDropdown({
                triggerEl,
                title: 'Trạng thái Key 2FA',
                options: [
                    { value: 'all', label: 'Tất cả 2FA', dot: '#64748b' },
                    { value: 'has_2fa', label: 'Đã có Key 2FA', dot: '#10b981' },
                    { value: 'no_2fa', label: 'Thiếu Key 2FA', dot: '#f43f5e' }
                ],
                selectedValue: state.filters.twofa,
                onSelect: (val) => {
                    state.filters.twofa = val;
                    renderFilterButtons();
                    renderDataRegion();
                }
            });
        } else if (kind === 'forward') {
            openCustomDropdown({
                triggerEl,
                title: 'Trạng thái Forward Mail',
                options: [
                    { value: 'all', label: 'Tất cả Forward', dot: '#64748b' },
                    { value: 'forwarded', label: 'Đã xác nhận Forward', dot: '#10b981' },
                    { value: 'unforwarded', label: 'Chưa có / Chưa kiểm tra', dot: '#f43f5e' }
                ],
                selectedValue: state.filters.forward,
                onSelect: (val) => {
                    state.filters.forward = val;
                    renderFilterButtons();
                    renderDataRegion();
                }
            });
        } else if (kind === 'holder') {
            openCustomDropdown({
                triggerEl,
                title: 'Lọc theo người giữ máy',
                options: HOLDER_OPTIONS,
                selectedValue: state.filters.holder,
                searchable: true,
                onSelect: (val) => {
                    state.filters.holder = val;
                    renderFilterButtons();
                    renderDataRegion();
                }
            });
        } else if (kind === 'sort') {
            openCustomDropdown({
                triggerEl,
                title: 'Sắp xếp danh sách',
                options: [
                    { value: 'default', label: 'Mặc định theo bảng', icon: 'fa-bars' },
                    { value: 'idol_asc', label: 'Tên Idol (A → Z)', icon: 'fa-arrow-down-a-z' },
                    { value: 'team_asc', label: 'Theo Team (A → Z)', icon: 'fa-users' },
                    { value: 'twofa_first', label: 'Ưu tiên có Live 2FA', icon: 'fa-shield-halved' },
                    { value: 'missing_twofa', label: 'Ưu tiên thiếu 2FA', icon: 'fa-triangle-exclamation' },
                    { value: 'temp_first', label: 'Ưu tiên thiết bị [TẠM]', icon: 'fa-clock' }
                ],
                selectedValue: state.filters.sort,
                onSelect: (val) => {
                    state.filters.sort = val;
                    renderFilterButtons();
                    renderDataRegion();
                }
            });
        }
    }

    function renderFilterButtons() {
        const setBtn = (id, label, isActive) => {
            const el = document.getElementById(id);
            if (!el) return;
            const span = el.querySelector('.cd-trigger-label');
            if (span) span.textContent = label;
            el.classList.toggle('has-value', Boolean(isActive));
        };

        const teamOpts = getTeamDropdownOptions();
        const teamFound = teamOpts.find((o) => o.value === state.filters.team);
        setBtn('filterTeamBtn', teamFound ? teamFound.label : 'Tất cả Team', state.filters.team !== 'all');

        const twofaLabels = { all: 'Tất cả 2FA', has_2fa: 'Có Key 2FA', no_2fa: 'Thiếu 2FA' };
        setBtn('filter2FABtn', twofaLabels[state.filters.twofa] || 'Tất cả 2FA', state.filters.twofa !== 'all');

        const fwdLabels = { all: 'Tất cả Forward', forwarded: 'Đã Forward', unforwarded: 'Chưa Forward' };
        setBtn('filterForwardBtn', fwdLabels[state.filters.forward] || 'Tất cả Forward', state.filters.forward !== 'all');

        const holderFound = HOLDER_OPTIONS.find((o) => o.value === state.filters.holder);
        setBtn('filterHolderBtn', holderFound && state.filters.holder !== 'all' ? holderFound.label : 'Người giữ máy', state.filters.holder !== 'all');

        const sortLabels = {
            default: 'Sắp xếp: Mặc định',
            idol_asc: 'Sắp xếp: Tên A→Z',
            team_asc: 'Sắp xếp: Team A→Z',
            twofa_first: 'Sắp xếp: Có 2FA',
            missing_twofa: 'Sắp xếp: Thiếu 2FA',
            temp_first: 'Sắp xếp: Có [TẠM]'
        };
        setBtn('filterSortBtn', sortLabels[state.filters.sort] || 'Sắp xếp', state.filters.sort !== 'default');

        const resetBtn = document.getElementById('resetFiltersBtn');
        if (resetBtn) resetBtn.classList.toggle('hidden', !hasActiveFilters());
    }

    // =========================================================================
    // 15. RENDER SIDEBAR, METRICS, TABLE VIEW & CARD VIEW
    // =========================================================================
    function renderAll() {
        renderSidebarNav();
        renderMobileSheetStrip();
        renderUrgentBanner();
        renderMetrics();
        renderFilterButtons();
        renderDataRegion();
        updateBatchBar();
        if (state.activeDrawer === 'inspector' && state.inspectedId) {
            renderInspectorContent({ preserveScroll: true });
        } else if (state.activeDrawer === 'utility' && (state.utilityMode === 'alarms' || state.utilityMode === 'duplicates')) {
            renderUtilityDrawer();
        }
    }

    function renderSidebarNav() {
        const nav = document.getElementById('sheetNavList');
        if (!nav) return;
        nav.innerHTML = VAULT_SHEETS.map((s) => {
            const count = state.sheetCounts[s.id] ?? 0;
            const activeCls = state.activeSheet === s.id ? 'active' : '';
            return `
                <button type="button" class="nav-item ${activeCls}" data-sheet="${escapeHtml(s.id)}" title="${escapeHtml(s.label)} (${count})">
                    <span class="nav-item-left">
                        <i class="fa-solid ${s.icon}"></i>
                        <span class="nav-item-label">${escapeHtml(s.label)}</span>
                    </span>
                    <span class="nav-count">${count}</span>
                </button>
            `;
        }).join('');

        nav.querySelectorAll('.nav-item').forEach((btn) => {
            btn.addEventListener('click', () => {
                state.activeSheet = btn.getAttribute('data-sheet') || 'ALL';
                closeMobileSidebar();
                renderAll();
            });
        });

        // Cập nhật badge & tooltip công cụ (hiển thị đẹp cả khi thu gọn Mini Rail)
        const overdueCount = getOverdueAlarms().length;
        const tempBtn = document.getElementById('navTempAlarmsBtn');
        const tempBadge = document.getElementById('navTempAlarmBadge');
        if (tempBtn) {
            tempBtn.classList.toggle('has-alert-dot', overdueCount > 0);
            tempBtn.title = overdueCount > 0 ? `Thiết bị [TẠM] (${overdueCount} quá hạn)` : 'Thiết bị [TẠM]';
        }
        if (tempBadge) {
            tempBadge.textContent = String(overdueCount);
            tempBadge.classList.toggle('is-alert', overdueCount > 0);
        }

        const fwdConfirmed = state.accounts.filter((a) => getForwardStatus(a.email)?.hasMail).length;
        const fwdBtn = document.getElementById('navForwardAuditBtn');
        const fwdBadge = document.getElementById('navForwardBadge');
        if (fwdBtn) {
            fwdBtn.title = `Quét Forward Mail (${fwdConfirmed}/${state.accounts.length})`;
        }
        if (fwdBadge) {
            fwdBadge.textContent = state.accounts.length ? `${fwdConfirmed}/${state.accounts.length}` : '—';
        }

        const dupBtn = document.getElementById('navDuplicateScanBtn');
        if (dupBtn) dupBtn.title = 'Quét trùng lặp Email / TikTok ID';
        const secBtn = document.getElementById('navSecurityAuditBtn');
        if (secBtn) secBtn.title = 'Cài đặt bảo mật, Face ID & Nhật ký';
    }

    function renderMobileSheetStrip() {
        const strip = document.getElementById('mobileSheetStrip');
        if (!strip) return;
        strip.innerHTML = VAULT_SHEETS.map((s) => {
            const count = state.sheetCounts[s.id] ?? 0;
            const activeCls = state.activeSheet === s.id ? 'active' : '';
            return `
                <button type="button" class="sheet-chip ${activeCls}" data-sheet="${escapeHtml(s.id)}">
                    <span>${escapeHtml(s.short)}</span>
                    <span class="mono" style="opacity:0.85;">${count}</span>
                </button>
            `;
        }).join('');

        strip.querySelectorAll('.sheet-chip').forEach((btn) => {
            btn.addEventListener('click', () => {
                state.activeSheet = btn.getAttribute('data-sheet') || 'ALL';
                renderAll();
            });
        });
    }

    function renderUrgentBanner() {
        const banner = document.getElementById('urgentBanner');
        if (!banner) return;
        const overdue = getOverdueAlarms();
        if (overdue.length === 0) {
            banner.classList.add('hidden');
            return;
        }
        banner.classList.remove('hidden');
        const titleEl = document.getElementById('urgentBannerTitle');
        const subEl = document.getElementById('urgentBannerSub');
        if (titleEl) titleEl.textContent = `Cảnh báo: ${overdue.length} thiết bị [TẠM] đã quá hạn 24 giờ`;
        if (subEl) {
            const names = overdue
                .slice(0, 3)
                .map((a) => `${a.account || a.email} (${stripTempPrefix(a.device)})`)
                .join(' • ');
            subEl.textContent = names + (overdue.length > 3 ? ` và ${overdue.length - 3} thiết bị khác` : '');
        }
    }

    function renderMetrics() {
        const scoped = state.activeSheet === 'ALL' ? state.accounts : state.accounts.filter((a) => a._sheet === state.activeSheet);
        const total = scoped.length;
        const with2fa = scoped.filter((a) => a._has2fa).length;
        const missing2fa = total - with2fa;
        const withFwd = scoped.filter((a) => getForwardStatus(a.email)?.hasMail).length;
        const missingFwd = total - withFwd;
        const withTempDevices = scoped.reduce((sum, a) => sum + (a._devices || []).filter(isTempDeviceText).length, 0);
        const overdueScoped = getOverdueAlarms(state.activeSheet).length;
        const overdueAll = getOverdueAlarms('ALL').length;

        const sheetMeta = VAULT_SHEETS.find((s) => s.id === state.activeSheet);

        const setTxt = (id, text) => {
            const el = document.getElementById(id);
            if (el) el.textContent = text;
        };

        setTxt('metricTotal', String(total));
        setTxt('metricScopeLabel', sheetMeta ? sheetMeta.short : state.activeSheet);
        const syncSubText = state.isBackgroundSyncing
            ? 'Đang đồng bộ ngầm...'
            : state.lastSyncedAt
              ? state.loadedFromCache
                  ? `Bản lưu lúc ${formatClockTime(state.lastSyncedAt)}`
                  : `Đồng bộ lúc ${formatClockTime(state.lastSyncedAt)}`
              : 'Đang đồng bộ...';
        setTxt('metricSyncSub', syncSubText);

        setTxt('metric2FACount', String(with2fa));
        const m2Miss = document.getElementById('metric2FAMissing');
        if (m2Miss) {
            m2Miss.textContent = missing2fa > 0 ? `${missing2fa} thiếu` : 'Đầy đủ';
            m2Miss.className = `pill-tag ${missing2fa > 0 ? 'fwd-missing' : 'fwd-ok'}`;
        }

        setTxt('metricFwdCount', String(withFwd));
        const mFwdMiss = document.getElementById('metricFwdMissing');
        if (mFwdMiss) {
            mFwdMiss.textContent = missingFwd > 0 ? `${missingFwd} chưa rõ` : 'Đầy đủ';
            mFwdMiss.className = `pill-tag ${missingFwd > 0 ? 'temp-tag' : 'fwd-ok'}`;
        }

        setTxt('metricTempCount', String(withTempDevices));
        const mTempOv = document.getElementById('metricTempOverdue');
        if (mTempOv) {
            if (overdueScoped > 0) {
                mTempOv.textContent = `${overdueScoped} quá hạn`;
                mTempOv.className = 'pill-tag overdue-tag';
            } else if (overdueAll > 0 && state.activeSheet !== 'ALL') {
                mTempOv.textContent = `${overdueAll} ở bảng khác`;
                mTempOv.className = 'pill-tag temp-tag';
            } else {
                mTempOv.textContent = 'Ổn định';
                mTempOv.className = 'pill-tag fwd-ok';
            }
        }
    }

    function renderSkeletonView() {
        const region = document.getElementById('vaultDataRegion');
        if (!region) return;
        const rows = Array.from({ length: 7 })
            .map(
                () => `
            <div style="display:grid;grid-template-columns:2fr 2fr 1.6fr 1.6fr 1.2fr;gap:14px;padding:15px 16px;border-bottom:1px solid var(--border-subtle);align-items:center;">
                <div><div class="skeleton-line" style="width:72%;margin-bottom:7px;"></div><div class="skeleton-line" style="width:45%;height:10px;"></div></div>
                <div><div class="skeleton-line" style="width:86%;margin-bottom:7px;"></div><div class="skeleton-line" style="width:42%;height:10px;"></div></div>
                <div><div class="skeleton-line" style="width:80%;height:26px;"></div></div>
                <div><div class="skeleton-line" style="width:70%;height:24px;"></div></div>
                <div><div class="skeleton-line" style="width:85%;height:30px;"></div></div>
            </div>`
            )
            .join('');

        region.innerHTML = `<div class="vault-table-wrap">${rows}</div>`;
    }

    function renderErrorState(message) {
        const region = document.getElementById('vaultDataRegion');
        if (!region) return;
        region.innerHTML = `
            <div class="empty-state">
                <div class="empty-state-icon" style="color:var(--danger);border-color:var(--danger-border);background:var(--danger-soft);">
                    <i class="fa-solid fa-cloud-exclamation"></i>
                </div>
                <div style="font-size:15px;font-weight:800;margin-bottom:6px;">Không thể tải dữ liệu kho xác thực</div>
                <div style="font-size:13px;color:var(--text-secondary);max-width:420px;margin:0 auto 16px;">${escapeHtml(message)}</div>
                <button type="button" id="retryLoadBtn" class="btn btn-primary">
                    <i class="fa-solid fa-rotate"></i><span>Thử đồng bộ lại</span>
                </button>
            </div>
        `;
        document.getElementById('retryLoadBtn')?.addEventListener('click', () => bootstrapVaultData(true));
    }

    function buildPeekSurfaceHtml(val, isInspector = false) {
        const str = String(val || '');
        const mask = '•'.repeat(Math.min(28, Math.max(8, str.length)));
        return `
            <span class="peek-surface ${isInspector ? 'insp-peek' : ''}" data-peek-surface title="Di chuột hoặc lướt ngón tay để soi từng ký tự">
                <span class="peek-mask">${mask}</span>
                <span class="peek-clear">${escapeHtml(str)}</span>
            </span>
        `;
    }

    function bindPeekSurfaces(root) {
        if (!root) return;
        root.querySelectorAll('[data-peek-surface]').forEach((el) => {
            if (el.dataset.peekBound === '1') return;
            el.dataset.peekBound = '1';

            const updatePos = (clientX, clientY) => {
                const rect = el.getBoundingClientRect();
                const x = Math.max(0, Math.min(rect.width, clientX - rect.left));
                const y = Math.max(0, Math.min(rect.height, clientY - rect.top));
                el.style.setProperty('--px', `${x}px`);
                el.style.setProperty('--py', `${y}px`);
                el.classList.add('is-active');
            };

            const hideSpotlight = () => {
                el.classList.remove('is-active');
                el.style.setProperty('--px', '-999px');
                el.style.setProperty('--py', '-999px');
            };

            el.addEventListener('pointerenter', (e) => updatePos(e.clientX, e.clientY));
            el.addEventListener('pointermove', (e) => updatePos(e.clientX, e.clientY));
            el.addEventListener('pointerdown', (e) => {
                e.stopPropagation();
                updatePos(e.clientX, e.clientY);
            });
            el.addEventListener('pointerup', hideSpotlight);
            el.addEventListener('pointerleave', hideSpotlight);
            el.addEventListener('pointercancel', hideSpotlight);
        });
    }

    function buildTotpWidgetHtml(acc) {
        if (!acc._has2fa) {
            return `<span class="no-totp-badge"><i class="fa-solid fa-minus"></i>Chưa có 2FA</span>`;
        }
        const isVisible = Boolean(state.revealedMap.get(`${acc._id}:totp`));
        const rem = TotpEngine.getRemainingSeconds();
        const code = isVisible ? TotpEngine.generate(acc.key2fa, 0) : null;
        const urgency = isVisible ? (rem <= 4 ? 'urgent' : rem <= 8 ? 'warn' : '') : 'is-masked';
        const circ = 62.83; // 2 * PI * 10
        const offset = circ * (1 - rem / 30);

        return `
            <div class="totp-group">
                <div class="totp-widget ${urgency}" data-action="copy-totp" data-id="${escapeHtml(acc._id)}" data-totp-key="${escapeHtml(acc.key2fa)}" data-totp-visible="${isVisible ? '1' : '0'}" title="Bấm để sao chép mã 2FA (không cần hiện ra màn hình)">
                    <span class="totp-code" data-totp-digits>${isVisible ? TotpEngine.formatDigits(code) : '••• •••'}</span>
                    <span class="totp-ring">
                        <svg viewBox="0 0 24 24">
                            <circle class="totp-ring-bg" cx="12" cy="12" r="10"></circle>
                            <circle class="totp-ring-fg" data-totp-circle cx="12" cy="12" r="10" stroke-dasharray="${circ}" stroke-dashoffset="${offset.toFixed(2)}"></circle>
                        </svg>
                        <span class="totp-ring-sec" data-totp-sec>${rem}</span>
                    </span>
                </div>
                <button type="button" class="totp-eye-btn ${isVisible ? 'is-visible' : ''}" data-action="toggle-totp" data-id="${escapeHtml(acc._id)}" title="${isVisible ? 'Ẩn mã 2FA' : 'Hiện mã 2FA (tự ẩn sau 15s)'}" aria-label="${isVisible ? 'Ẩn mã 2FA' : 'Hiện mã 2FA'}">
                    <i class="fa-regular ${isVisible ? 'fa-eye-slash' : 'fa-eye'}"></i>
                </button>
            </div>
        `;
    }

    function buildMailOtpButtonHtml(acc) {
        const key = acc.email.toLowerCase();
        const st = state.emailOtpState[key];
        if (!acc.email) return '';
        if (st && st.loading) {
            return `<button type="button" class="mail-otp-btn" data-action="fetch-mail-otp" data-id="${escapeHtml(acc._id)}"><i class="fa-solid fa-spinner fa-spin"></i><span>Đang đợi mã...</span></button>`;
        }
        if (st && st.code) {
            return `<button type="button" class="mail-otp-btn has-code" data-action="copy-mail-otp" data-id="${escapeHtml(acc._id)}" title="Bấm để sao chép mã Email OTP">${escapeHtml(st.code)} <i class="fa-regular fa-copy"></i></button>`;
        }
        return `<button type="button" class="mail-otp-btn" data-action="fetch-mail-otp" data-id="${escapeHtml(acc._id)}"><i class="fa-solid fa-envelope-open-text"></i><span>Lấy mã Email</span></button>`;
    }

    function buildDeviceChipsHtml(acc, maxShow = 3) {
        if (!acc._devices.length) {
            return `<span style="font-size:11.5px;color:var(--text-muted);">Chưa gắn thiết bị</span>`;
        }
        const shown = acc._devices.slice(0, maxShow);
        const extra = acc._devices.length - shown.length;
        const chips = shown
            .map((dev) => {
                const overdue = isAccountDeviceOverdue(acc, dev);
                const temp = isTempDeviceText(dev);
                const cls = overdue ? 'is-overdue' : temp ? 'is-temp' : '';
                const icon = overdue ? 'fa-bell' : temp ? 'fa-clock' : 'fa-mobile-screen';
                return `<span class="device-pill ${cls}" title="${escapeHtml(dev)}"><i class="fa-solid ${icon}" style="font-size:10px;"></i><span style="overflow:hidden;text-overflow:ellipsis;white-space:nowrap;">${escapeHtml(dev)}</span></span>`;
            })
            .join('');
        const more = extra > 0 ? `<span class="device-pill">+${extra} máy</span>` : '';
        return `<div class="device-list-inline">${chips}${more}</div>`;
    }

    function renderDataRegion() {
        const region = document.getElementById('vaultDataRegion');
        if (!region) return;

        const filtered = getFilteredAccounts();
        const countEl = document.getElementById('filteredCountText');
        if (countEl) countEl.textContent = String(filtered.length);

        if (filtered.length === 0) {
            region.innerHTML = `
                <div class="empty-state">
                    <div class="empty-state-icon"><i class="fa-solid fa-magnifying-glass"></i></div>
                    <div style="font-size:15px;font-weight:800;margin-bottom:5px;">Không tìm thấy tài khoản phù hợp</div>
                    <div style="font-size:13px;color:var(--text-secondary);margin-bottom:14px;">Thử đổi từ khóa tìm kiếm hoặc chọn phạm vi "Tất cả 6 bảng".</div>
                    ${
                        hasActiveFilters() || state.activeSheet !== 'ALL'
                            ? `<button type="button" id="emptyResetBtn" class="btn btn-sm btn-primary"><i class="fa-solid fa-rotate-left"></i><span>Hiển thị tất cả tài khoản</span></button>`
                            : ''
                    }
                </div>
            `;
            document.getElementById('emptyResetBtn')?.addEventListener('click', () => {
                state.activeSheet = 'ALL';
                resetAllFilters();
            });
            return;
        }

        if (state.settings.viewMode === 'cards') {
            renderCardsView(region, filtered);
        } else {
            renderTableView(region, filtered);
        }
    }

    function buildIdolTeamBadgeHtml(acc) {
        if (!acc) return '';
        // Riêng các mục Acc Idol (Acc Idol mới, Acc Idol Retire) không hiển thị thẻ nhóm
        const sheetNorm = removeVietnameseTones(acc._sheet || '');
        if (sheetNorm.includes('acc idol')) return '';

        const rawTeam = String(acc.team || '').trim();
        const teamNorm = removeVietnameseTones(rawTeam);
        if (!rawTeam || teamNorm === 'acc moi' || teamNorm === 'retire' || teamNorm === 'idol team') {
            return '';
        }

        const style =
            window.PSRoster && typeof window.PSRoster.getTeamBadgeStyle === 'function'
                ? window.PSRoster.getTeamBadgeStyle(rawTeam)
                : null;
        const label = style && style.matched ? style.displayName : rawTeam;
        if (removeVietnameseTones(label) === removeVietnameseTones(acc.tenIdol || '')) return '';

        const colorStyle = style && style.matched && style.color ? `--team-c:${style.color};` : '';
        return `<span class="idol-team-badge ${style && style.matched ? 'has-brand' : ''}" style="${colorStyle}" title="Nhóm ${escapeHtml(label)}">${escapeHtml(label)}</span>`;
    }

    function buildTiktokHandleHtml(acc) {
        const cleanId = String(acc.tiktokId || '').trim().replace(/^@+/, '');
        if (state.editingTiktokId === acc._id) {
            return `
                <div class="tiktok-handle-row" data-stop-row>
                    <input type="text" class="tiktok-inline-input" data-tiktok-inline-input data-id="${escapeHtml(acc._id)}" value="${escapeHtml(cleanId)}" placeholder="Nhập TikTok ID..." autocomplete="off">
                    <button type="button" class="tiktok-edit-btn" style="color:var(--accent);opacity:1;" data-action="save-tiktok-inline" data-id="${escapeHtml(acc._id)}" title="Lưu TikTok ID (Enter)">
                        <i class="fa-solid fa-check" style="font-size:11px;"></i>
                    </button>
                    <button type="button" class="tiktok-edit-btn" style="opacity:0.9;" data-action="cancel-tiktok-inline" data-id="${escapeHtml(acc._id)}" title="Hủy (Esc)">
                        <i class="fa-solid fa-xmark" style="font-size:11px;"></i>
                    </button>
                </div>
            `;
        }
        if (cleanId) {
            const url = `https://www.tiktok.com/@${encodeURIComponent(cleanId)}`;
            return `
                <div class="tiktok-handle-row" data-stop-row>
                    <a class="tiktok-link" href="${url}" target="_blank" rel="noopener noreferrer" title="Mở trang TikTok @${escapeHtml(cleanId)}">
                        <span>@${escapeHtml(cleanId)}</span>
                        <i class="fa-solid fa-arrow-up-right-from-square" style="font-size:9.5px;opacity:0.75;"></i>
                    </a>
                    <button type="button" class="tiktok-edit-btn" data-action="edit-tiktok" data-id="${escapeHtml(acc._id)}" title="Chỉnh sửa TikTok ID trực tiếp">
                        <i class="fa-solid fa-pen" style="font-size:9.5px;"></i>
                    </button>
                </div>
            `;
        }
        return `
            <div class="tiktok-handle-row" data-stop-row>
                <button type="button" class="tiktok-edit-btn" style="width:auto;padding:0 5px;gap:4px;font-size:11px;" data-action="edit-tiktok" data-id="${escapeHtml(acc._id)}" title="Thêm TikTok ID">
                    <i class="fa-solid fa-pen" style="font-size:9.5px;"></i>
                    <span>Thêm @TikTok</span>
                </button>
            </div>
        `;
    }

    function renderTableView(region, items) {
        const allSelected = items.length > 0 && items.every((a) => state.selectedIds.has(a._id));

        const rowsHtml = items
            .map((acc) => {
                const isSelected = state.selectedIds.has(acc._id) || state.inspectedId === acc._id;
                const isChecked = state.selectedIds.has(acc._id);
                const fwd = getForwardStatus(acc.email);
                const fwdPill =
                    fwd && fwd.hasMail
                        ? `<span class="pill-tag fwd-ok" title="Email đã xác nhận chuyển tiếp về tino.hohr@gmail.com"><i class="fa-solid fa-check"></i>Fwd</span>`
                        : `<span class="pill-tag" title="Chưa xác nhận Forward Mail">Chưa Fwd</span>`;

                const revEmail = state.revealedMap.get(`${acc._id}:passEmail`);
                const revTt = state.revealedMap.get(`${acc._id}:passTiktok`);

                return `
                    <tr class="${isSelected ? 'is-selected' : ''}" data-row-id="${escapeHtml(acc._id)}">
                        <td style="width:42px;text-align:center;" data-stop-row>
                            <input type="checkbox" class="vault-check" data-action="toggle-select" data-id="${escapeHtml(acc._id)}" ${isChecked ? 'checked' : ''} aria-label="Chọn ${escapeHtml(acc.tenIdol)}">
                        </td>
                        <td style="width:21%;">
                            <div class="idol-primary">
                                <span class="idol-name-text" title="${escapeHtml(acc.tenIdol)}">${escapeHtml(acc.tenIdol)}</span>
                                ${buildIdolTeamBadgeHtml(acc)}
                            </div>
                            ${buildTiktokHandleHtml(acc)}
                        </td>
                        <td style="width:23%;" data-stop-row>
                            <div class="email-cell-wrap">
                                ${
                                    acc.email
                                        ? `<button type="button" class="copy-chip" data-action="copy-field" data-field="email" data-id="${escapeHtml(acc._id)}" title="Bấm để sao chép Email">
                                                <span class="copy-chip-text mono">${escapeHtml(acc.email)}</span>
                                                <i class="fa-regular fa-copy copy-chip-icon"></i>
                                           </button>`
                                        : `<span style="font-size:12px;color:var(--text-muted);">—</span>`
                                }
                                <div class="email-actions-row">
                                    ${buildMailOtpButtonHtml(acc)}
                                    ${fwdPill}
                                </div>
                            </div>
                        </td>
                        <td style="width:21%;" data-stop-row>
                            <div class="secret-inline-group">
                                ${buildMiniSecretRow(acc, 'passTiktok', 'TikTok', revTt)}
                                ${buildMiniSecretRow(acc, 'passEmail', 'Email', revEmail)}
                            </div>
                        </td>
                        <td style="width:16%;">
                            ${buildDeviceChipsHtml(acc, 2)}
                        </td>
                        <td style="width:19%;" data-stop-row>
                            ${buildTotpWidgetHtml(acc)}
                        </td>
                    </tr>
                `;
            })
            .join('');

        region.innerHTML = `
            <div class="vault-table-wrap">
                <table class="vault-table">
                    <thead>
                        <tr>
                            <th style="width:42px;text-align:center;">
                                <input type="checkbox" id="tableSelectAll" class="vault-check" ${allSelected ? 'checked' : ''} aria-label="Chọn tất cả dòng đang hiển thị">
                            </th>
                            <th style="width:21%;">Idol / TikTok</th>
                            <th style="width:23%;">Email &amp; OTP Mail</th>
                            <th style="width:21%;">Mật khẩu (Soi/Copy)</th>
                            <th style="width:16%;">Thiết bị đăng nhập</th>
                            <th style="width:19%;">Live 2FA OTP</th>
                        </tr>
                    </thead>
                    <tbody>${rowsHtml}</tbody>
                </table>
            </div>
        `;

        document.getElementById('tableSelectAll')?.addEventListener('change', (e) => {
            if (e.target.checked) {
                items.forEach((a) => state.selectedIds.add(a._id));
            } else {
                items.forEach((a) => state.selectedIds.delete(a._id));
            }
            renderDataRegion();
            updateBatchBar();
        });

        bindDataRegionEvents(region);
    }

    function buildMiniSecretRow(acc, field, label, isRevealed) {
        const val = acc[field];
        if (!val) {
            return `
                <div class="secret-mini-row" style="opacity:0.55;">
                    <span class="secret-mini-tag">${label}</span>
                    <span class="secret-mini-val">—</span>
                </div>
            `;
        }
        return `
            <div class="secret-mini-row ${isRevealed ? 'is-peeking' : ''}">
                <span class="secret-mini-tag">${label}</span>
                ${
                    isRevealed
                        ? buildPeekSurfaceHtml(val, false)
                        : `<span class="secret-mini-val masked">••••••••</span>`
                }
                <button type="button" class="mini-icon-btn" data-action="toggle-reveal" data-field="${field}" data-id="${escapeHtml(acc._id)}" title="${isRevealed ? 'Tắt kính lúp soi mật khẩu' : 'Bật kính lúp soi chống nhìn trộm (di chuột để xem từng ký tự)'}">
                    <i class="fa-regular ${isRevealed ? 'fa-eye-slash' : 'fa-eye'}"></i>
                </button>
                <button type="button" class="mini-icon-btn" data-action="copy-field" data-field="${field}" data-id="${escapeHtml(acc._id)}" title="Sao chép ${label} (không lộ lên màn hình)">
                    <i class="fa-regular fa-copy"></i>
                </button>
            </div>
        `;
    }

    function renderCardsView(region, items) {
        const cardsHtml = items
            .map((acc) => {
                const isSelected = state.selectedIds.has(acc._id) || state.inspectedId === acc._id;
                const isChecked = state.selectedIds.has(acc._id);
                const revTt = state.revealedMap.get(`${acc._id}:passTiktok`);

                return `
                    <article class="vault-card ${isSelected ? 'is-selected' : ''}" data-row-id="${escapeHtml(acc._id)}">
                        <div class="vault-card-head">
                            <div style="min-width:0;flex:1;">
                                <div class="idol-primary">
                                    <span class="idol-name-text">${escapeHtml(acc.tenIdol)}</span>
                                    ${buildIdolTeamBadgeHtml(acc)}
                                </div>
                                ${buildTiktokHandleHtml(acc)}
                            </div>
                            <div data-stop-row>
                                <input type="checkbox" class="vault-check" data-action="toggle-select" data-id="${escapeHtml(acc._id)}" ${isChecked ? 'checked' : ''} aria-label="Chọn ${escapeHtml(acc.tenIdol)}">
                            </div>
                        </div>

                        <div class="vault-card-otp-box" data-stop-row>
                            <div>
                                <div style="font-size:10.5px;font-weight:700;text-transform:uppercase;letter-spacing:0.06em;color:var(--text-muted);margin-bottom:5px;">Mã Live 2FA</div>
                                ${buildTotpWidgetHtml(acc)}
                            </div>
                            <div style="display:flex;flex-direction:column;align-items:flex-end;gap:6px;">
                                ${buildMailOtpButtonHtml(acc)}
                            </div>
                        </div>

                        <div style="display:flex;flex-direction:column;gap:6px;" data-stop-row>
                            ${
                                acc.email
                                    ? `<button type="button" class="copy-chip" style="width:100%;" data-action="copy-field" data-field="email" data-id="${escapeHtml(acc._id)}">
                                            <span class="copy-chip-text mono">${escapeHtml(acc.email)}</span>
                                            <i class="fa-regular fa-copy copy-chip-icon"></i>
                                       </button>`
                                    : ''
                            }
                            ${buildMiniSecretRow(acc, 'passTiktok', 'TikTok', revTt)}
                        </div>

                        <div class="vault-card-footer">
                            <div style="flex:1;min-width:0;">${buildDeviceChipsHtml(acc, 2)}</div>
                            <button type="button" class="btn btn-sm" data-action="open-inspector" data-id="${escapeHtml(acc._id)}" data-stop-row>
                                <span>Chi tiết</span>
                                <i class="fa-solid fa-chevron-right" style="font-size:10px;"></i>
                            </button>
                        </div>
                    </article>
                `;
            })
            .join('');

        region.innerHTML = `<div class="vault-cards-grid">${cardsHtml}</div>`;
        bindDataRegionEvents(region);
    }

    function bindDataRegionEvents(region) {
        bindPeekSurfaces(region);

        // Nếu đang chỉnh sửa TikTok ID inline -> tự động focus và bôi đen
        const inlineTtInput = region.querySelector('[data-tiktok-inline-input]');
        if (inlineTtInput) {
            setTimeout(() => {
                inlineTtInput.focus();
                inlineTtInput.select();
            }, 20);
            inlineTtInput.addEventListener('click', (e) => e.stopPropagation());
            inlineTtInput.addEventListener('keydown', async (e) => {
                e.stopPropagation();
                const accId = inlineTtInput.getAttribute('data-id');
                const acc = state.accounts.find((a) => a._id === accId);
                if (e.key === 'Enter') {
                    e.preventDefault();
                    state.editingTiktokId = null;
                    if (acc) await saveAccountTiktokId(acc, inlineTtInput.value);
                    else renderDataRegion();
                } else if (e.key === 'Escape') {
                    e.preventDefault();
                    state.editingTiktokId = null;
                    renderDataRegion();
                }
            });
        }

        region.querySelectorAll('[data-row-id]').forEach((row) => {
            row.addEventListener('click', (e) => {
                if (e.target.closest('[data-stop-row]')) return;
                const id = row.getAttribute('data-row-id');
                if (id) openInspector(id);
            });
        });

        region.querySelectorAll('[data-action]').forEach((el) => {
            el.addEventListener('click', async (e) => {
                e.stopPropagation();
                const action = el.getAttribute('data-action');
                const id = el.getAttribute('data-id');
                const acc = state.accounts.find((a) => a._id === id);
                if (!acc) return;

                if (action === 'toggle-select') {
                    if (state.selectedIds.has(id)) state.selectedIds.delete(id);
                    else state.selectedIds.add(id);
                    updateBatchBar();
                    el.closest('[data-row-id]')?.classList.toggle('is-selected', state.selectedIds.has(id));
                } else if (action === 'open-inspector') {
                    openInspector(id);
                } else if (action === 'edit-tiktok') {
                    state.editingTiktokId = id;
                    renderDataRegion();
                } else if (action === 'cancel-tiktok-inline') {
                    state.editingTiktokId = null;
                    renderDataRegion();
                } else if (action === 'save-tiktok-inline') {
                    const inp = region.querySelector(`[data-tiktok-inline-input][data-id="${CSS.escape(id)}"]`);
                    const nextVal = inp ? inp.value : acc.tiktokId;
                    state.editingTiktokId = null;
                    await saveAccountTiktokId(acc, nextVal);
                } else if (action === 'copy-field') {
                    const field = el.getAttribute('data-field');
                    const labelMap = {
                        email: `Email (${acc.tenIdol})`,
                        passEmail: `Mật khẩu Email (${acc.tenIdol})`,
                        passTiktok: `Mật khẩu TikTok (${acc.tenIdol})`,
                        tiktokId: `TikTok ID (${acc.tenIdol})`
                    };
                    copySensitive(acc[field], labelMap[field] || field, field !== 'email' && field !== 'tiktokId');
                } else if (action === 'toggle-reveal') {
                    const field = el.getAttribute('data-field');
                    toggleSecretReveal(id, field);
                } else if (action === 'toggle-totp') {
                    toggleSecretReveal(id, 'totp');
                } else if (action === 'copy-totp') {
                    const code = TotpEngine.generate(acc.key2fa, 0);
                    if (code) copySensitive(code, `Mã 2FA (${acc.tenIdol})`, true);
                } else if (action === 'fetch-mail-otp') {
                    fetchEmailOtpForAccount(acc);
                } else if (action === 'copy-mail-otp') {
                    const st = state.emailOtpState[acc.email.toLowerCase()];
                    if (st && st.code) copySensitive(st.code, `Mã OTP Email (${acc.tenIdol})`, true);
                } else if (action === 'detect-login-device') {
                    fetchLatestLoginDeviceForAccount(acc);
                }
            });
        });
    }

    function toggleSecretReveal(accountId, field) {
        touchActivity();
        const key = `${accountId}:${field}`;
        if (state.revealedMap.get(key)) {
            state.revealedMap.delete(key);
            if (revealTimers.has(key)) {
                clearTimeout(revealTimers.get(key));
                revealTimers.delete(key);
            }
        } else {
            state.revealedMap.set(key, true);
            const acc = state.accounts.find((a) => a._id === accountId);
            const isOtp = field === 'totp';
            addAuditLog(
                'REVEAL_SECRET',
                isOtp ? 'Hiện mã Live 2FA OTP' : `Bật kính lúp soi ${field}`,
                acc ? `${acc.tenIdol} (${acc.email})` : ''
            );
            if (!isOtp) {
                showToast('Di chuột hoặc lướt ngón tay lên ô mật khẩu để soi từng ký tự.', 'info', 2200);
            }
            if (revealTimers.has(key)) clearTimeout(revealTimers.get(key));
            revealTimers.set(
                key,
                setTimeout(() => {
                    state.revealedMap.delete(key);
                    revealTimers.delete(key);
                    renderDataRegion();
                    if (state.activeDrawer === 'inspector' && state.inspectedId === accountId) {
                        renderInspectorContent();
                    }
                }, SECRET_AUTO_HIDE_MS)
            );
        }
        renderDataRegion();
        if (state.activeDrawer === 'inspector' && state.inspectedId === accountId) {
            renderInspectorContent();
        }
    }

    function updateLiveTotpElements() {
        const rem = TotpEngine.getRemainingSeconds();
        const urgency = rem <= 4 ? 'urgent' : rem <= 8 ? 'warn' : '';
        const circ = 62.83;
        const offset = (circ * (1 - rem / 30)).toFixed(2);

        document.querySelectorAll('[data-totp-key]').forEach((widget) => {
            const isVisible = widget.getAttribute('data-totp-visible') === '1';
            const digitsEl = widget.querySelector('[data-totp-digits]');
            const secEl = widget.querySelector('[data-totp-sec]');
            const circleEl = widget.querySelector('[data-totp-circle]');
            if (secEl) secEl.textContent = String(rem);
            if (circleEl) circleEl.setAttribute('stroke-dashoffset', offset);

            widget.classList.remove('warn', 'urgent', 'is-masked');
            if (isVisible) {
                const key = widget.getAttribute('data-totp-key');
                const code = TotpEngine.generate(key, 0);
                if (digitsEl) digitsEl.textContent = TotpEngine.formatDigits(code);
                if (urgency) widget.classList.add(urgency);
            } else {
                if (digitsEl) digitsEl.textContent = '••• •••';
                widget.classList.add('is-masked');
            }
        });

        const nextEl = document.getElementById('inspNextTotpDigits');
        if (nextEl && state.inspectedId) {
            const isInspOtpVisible = Boolean(state.revealedMap.get(`${state.inspectedId}:totp`));
            const acc = state.accounts.find((a) => a._id === state.inspectedId);
            if (acc && acc._has2fa) {
                nextEl.textContent = isInspOtpVisible ? TotpEngine.formatDigits(TotpEngine.generate(acc.key2fa, 1)) : '••• •••';
            }
        }
    }

    // =========================================================================
    // 16. LẤY MÃ OTP EMAIL MỚI NHẤT TRONG VÒNG 15 PHÚT (TRIỆT TIÊU MÃ CŨ)
    // =========================================================================
    const EMAIL_OTP_MAX_AGE_MS = 15 * 60 * 1000;

    function formatRelativeAge(ageSec) {
        if (typeof ageSec !== 'number' || !Number.isFinite(ageSec) || ageSec < 0) return 'vừa nhận';
        if (ageSec < 60) return `${ageSec} giây trước`;
        const mins = Math.floor(ageSec / 60);
        if (mins < 60) return `${mins} phút trước`;
        const hrs = Math.floor(mins / 60);
        return `${hrs} giờ trước`;
    }

    function loadOtpHistory() {
        try {
            const raw = JSON.parse(localStorage.getItem(STORAGE_KEYS.OTP_HISTORY) || '{}') || {};
            const now = Date.now();
            const cleaned = {};
            Object.entries(raw).forEach(([k, arr]) => {
                if (!Array.isArray(arr)) return;
                // Chỉ giữ lại các mã lịch sử còn nằm trong cửa sổ 15 phút
                const freshArr = arr.filter((item) => item && item.code && typeof item.time === 'number' && now - item.time <= EMAIL_OTP_MAX_AGE_MS);
                if (freshArr.length) cleaned[k] = freshArr;
            });
            return cleaned;
        } catch (_) {
            return {};
        }
    }

    function saveOtpHistoryEntry(email, code, mailTimestampMs = Date.now()) {
        const key = String(email || '').trim().toLowerCase();
        if (!key || !code) return;
        const hist = loadOtpHistory();
        const arr = Array.isArray(hist[key]) ? hist[key] : [];
        const ts = typeof mailTimestampMs === 'number' && mailTimestampMs > 0 ? mailTimestampMs : Date.now();
        if (arr[0] && arr[0].code === code) {
            arr[0].time = ts;
        } else {
            arr.unshift({ code, time: ts });
        }
        hist[key] = arr.slice(0, 6);
        try {
            localStorage.setItem(STORAGE_KEYS.OTP_HISTORY, JSON.stringify(hist));
        } catch (_) {}
    }

    function cancelMailPollForEmail(email) {
        const key = String(email || '').trim().toLowerCase();
        const prevPoll = activeMailPolls.get(key);
        if (prevPoll) {
            prevPoll.cancelled = true;
            if (prevPoll.timerId) clearTimeout(prevPoll.timerId);
            activeMailPolls.delete(key);
        }
        if (state.emailOtpState[key] && state.emailOtpState[key].loading) {
            state.emailOtpState[key] = {
                ...state.emailOtpState[key],
                loading: false,
                message: 'Đã dừng chờ mã Email mới.'
            };
            renderDataRegion();
            if (state.activeDrawer === 'inspector') renderInspectorContent();
        }
    }

    function cancelAllMailPolls() {
        activeMailPolls.forEach((poll) => {
            poll.cancelled = true;
            if (poll.timerId) clearTimeout(poll.timerId);
        });
        activeMailPolls.clear();
    }

    async function fetchEmailOtpForAccount(acc, { pollForNew = true, waitForNewer = false } = {}) {
        if (!acc || !acc.email) {
            showToast('Tài khoản này chưa có địa chỉ Email.', 'warning');
            return;
        }
        touchActivity();
        const key = acc.email.toLowerCase();

        // Hủy poll cũ của email này nếu đang chạy
        const prevPoll = activeMailPolls.get(key);
        if (prevPoll) {
            prevPoll.cancelled = true;
            if (prevPoll.timerId) clearTimeout(prevPoll.timerId);
            activeMailPolls.delete(key);
        }

        const prevState = state.emailOtpState[key] || {};
        // Tự động loại trừ tất cả mã & mốc email đã lấy trong vòng 15 phút qua -> KHÔNG bao giờ quét lại mail cũ đã lấy!
        const recentOtpEntries = loadOtpHistory()[key] || [];
        const latestHistTs = recentOtpEntries.reduce((maxT, item) => Math.max(maxT, Number(item && item.time) || 0), 0);
        const afterTimestamp = Math.max(
            prevState.latestTs ? Number(prevState.latestTs) || 0 : 0,
            latestHistTs
        );
        const excludeSet = new Set();
        recentOtpEntries.forEach((item) => {
            if (item && item.code) excludeSet.add(String(item.code).trim());
        });
        if (prevState.code) excludeSet.add(String(prevState.code).trim());
        const excludeCodes = Array.from(excludeSet);

        state.emailOtpState[key] = {
            loading: true,
            code: '', // Xóa mã hiển thị cũ để tuyệt đối không lấy nhầm mã cũ
            latestTs: afterTimestamp,
            message: afterTimestamp > 0 || waitForNewer
                ? 'Đang chờ email OTP mới hơn (bỏ qua mã đã lấy trong 15 phút qua)...'
                : 'Đang kiểm tra email mới nhất trong 15 phút gần đây...'
        };
        renderDataRegion();
        if (state.activeDrawer === 'inspector' && state.inspectedId === acc._id) {
            renderInspectorContent();
        }

        const maxAttempts = 14; // ~45 giây chờ tự động
        const pollState = { cancelled: false, timerId: null, attempts: 0 };
        activeMailPolls.set(key, pollState);
        addAuditLog(
            'FETCH_MAIL_OTP',
            waitForNewer ? 'Chờ mã Email mới hơn' : 'Lấy mã Email mới nhất (≤15p)',
            `${acc.tenIdol} (${acc.email})`
        );

        const runAttempt = async () => {
            if (pollState.cancelled || !vaultSessionToken) return;
            pollState.attempts += 1;

            try {
                const res = await callProxy('getFreshEmailOtp', {
                    targetEmail: acc.email,
                    maxAgeMinutes: 15,
                    afterTimestamp,
                    excludeCodes
                });
                if (pollState.cancelled) return;

                if (res && res.fresh && res.code) {
                    const cleanCode = String(res.code).trim();
                    const ageLabel = formatRelativeAge(res.ageSec);
                    state.emailOtpState[key] = {
                        loading: false,
                        code: cleanCode,
                        latestTs: res.latestTs || Date.now(),
                        ageSec: res.ageSec,
                        updatedAt: Date.now(),
                        message: `Mã mới nhất • nhận ${ageLabel} (chỉ lấy trong 15 phút)`
                    };
                    state.forwardCache[key] = { hasMail: true, code: cleanCode, checkedAt: Date.now() };
                    persistForwardCache();
                    saveOtpHistoryEntry(acc.email, cleanCode, res.latestTs || Date.now());
                    activeMailPolls.delete(key);

                    copySensitive(cleanCode, `Mã OTP Email mới (${acc.tenIdol})`, true);
                    renderAll();
                    return;
                }

                // Chưa có email mới trong vòng 15 phút (hoặc email gần nhất quá cũ) -> tiếp tục polling
                if (pollForNew && pollState.attempts < maxAttempts) {
                    const reason =
                        (res && res.message) ||
                        'Chưa thấy email mới trong vòng 15 phút qua.';
                    state.emailOtpState[key] = {
                        loading: true,
                        code: '',
                        latestTs: (res && res.latestTs) || prevState.latestTs || 0,
                        message: `${reason} Đang chờ mã mới (${pollState.attempts}/${maxAttempts})...`
                    };
                    if (state.activeDrawer === 'inspector' && state.inspectedId === acc._id) {
                        renderInspectorContent();
                    }
                    pollState.timerId = setTimeout(runAttempt, 3200);
                } else {
                    const finalMsg =
                        (res && res.message) ||
                        'Không có mã OTP mới nào trong vòng 15 phút qua.';
                    state.emailOtpState[key] = {
                        loading: false,
                        code: '',
                        latestTs: (res && res.latestTs) || 0,
                        message: finalMsg
                    };
                    activeMailPolls.delete(key);
                    showToast(finalMsg, 'warning', 3400);
                    renderDataRegion();
                    if (state.activeDrawer === 'inspector' && state.inspectedId === acc._id) {
                        renderInspectorContent();
                    }
                }
            } catch (err) {
                state.emailOtpState[key] = {
                    loading: false,
                    code: '',
                    latestTs: prevState.latestTs || 0,
                    message: err.message || 'Lỗi khi đọc hộp thư.'
                };
                activeMailPolls.delete(key);
                showToast(err.message || 'Không thể lấy mã Email.', 'error');
                renderDataRegion();
                if (state.activeDrawer === 'inspector' && state.inspectedId === acc._id) {
                    renderInspectorContent();
                }
            }
        };

        runAttempt();
    }

    // =========================================================================
    // 17. INSPECTOR DRAWER (CHI TIẾT TÀI KHOẢN & QUẢN LÝ THIẾT BỊ INLINE)
    // =========================================================================
    let isBodyScrollLocked = false;
    let lockedScrollY = 0;

    function isIphoneInstallModalOpen() {
        return Boolean(document.getElementById('iphoneInstallBackdrop')?.classList.contains('open'));
    }

    function hasAnyBlockingOverlayOpen() {
        const isMobile = window.innerWidth <= 767;
        const drawerOpen = Boolean(state.activeDrawer);
        const loginDevOpen = Boolean(loginDeviceModalState.open);
        const iphoneModalOpen = isIphoneInstallModalOpen();
        const cmdOpen = Boolean(state.cmdPaletteOpen);
        const sidebarOpen = Boolean(document.getElementById('vaultSidebar')?.classList.contains('mobile-open'));
        const mobileDropdownOpen = Boolean(isMobile && document.getElementById('cdMenu')?.classList.contains('open'));
        return drawerOpen || loginDevOpen || iphoneModalOpen || cmdOpen || sidebarOpen || mobileDropdownOpen;
    }

    function syncBodyScrollLock() {
        const shouldLock = hasAnyBlockingOverlayOpen();
        if (shouldLock && !isBodyScrollLocked) {
            lockedScrollY = window.scrollY || window.pageYOffset || document.documentElement.scrollTop || 0;
            isBodyScrollLocked = true;
            document.documentElement.classList.add('sheet-scroll-lock');
            document.body.style.top = `-${lockedScrollY}px`;
            document.body.classList.add('drawer-open-lock');
        } else if (!shouldLock && isBodyScrollLocked) {
            isBodyScrollLocked = false;
            document.documentElement.classList.remove('sheet-scroll-lock');
            document.body.classList.remove('drawer-open-lock');
            document.body.style.top = '';
            window.scrollTo(0, lockedScrollY);
        }
    }

    function openIphoneInstallModal() {
        const backdrop = document.getElementById('iphoneInstallBackdrop');
        if (!backdrop) return;
        closeMobileSidebar();
        backdrop.classList.remove('hidden');
        const body = backdrop.querySelector('.ld-body');
        if (body) body.scrollTop = 0;
        requestAnimationFrame(() => {
            backdrop.classList.add('open');
            syncBodyScrollLock();
        });
    }

    function closeIphoneInstallModal() {
        const backdrop = document.getElementById('iphoneInstallBackdrop');
        if (!backdrop) return;
        backdrop.classList.remove('open');
        syncBodyScrollLock();
        setTimeout(() => {
            if (!backdrop.classList.contains('open')) backdrop.classList.add('hidden');
        }, 190);
    }

    function openDrawer(kind) {
        closeAllDrawers(true);
        state.activeDrawer = kind;
        syncBodyScrollLock();
        document.getElementById('drawerBackdrop')?.classList.add('open');
        const map = {
            inspector: 'inspectorDrawer',
            forward: 'forwardDrawer',
            utility: 'utilityDrawer'
        };
        const panel = document.getElementById(map[kind]);
        if (panel) {
            const body = panel.querySelector('.drawer-body');
            if (body) body.scrollTop = 0;
            panel.classList.add('open');
        }
    }

    function closeAllDrawers(silent = false, { force = false } = {}) {
        // Bảo vệ chống vô tình vuốt đóng / bấm nhầm làm mất thay đổi thiết bị chưa lưu trong Inspector
        if (!silent && !force && state.activeDrawer === 'inspector' && state.inspectedId && !state.isSavingDevices && isInspectorDirty()) {
            const now = Date.now();
            if (now > pendingInspectorDiscardUntil) {
                pendingInspectorDiscardUntil = now + 4000;
                const saveBtn = document.getElementById('inspCloseFooterBtn');
                if (saveBtn) {
                    saveBtn.classList.remove('is-attention');
                    void saveBtn.offsetWidth;
                    saveBtn.classList.add('is-attention');
                    setTimeout(() => saveBtn.classList.remove('is-attention'), 900);
                }
                showToast('Bạn có thay đổi thiết bị chưa lưu — bấm "Lưu & Xong" để lưu, hoặc đóng lần nữa để bỏ.', 'warning', 3200);
                return false;
            }
        }
        pendingInspectorDiscardUntil = 0;

        state.activeDrawer = null;
        if (!silent) {
            state.inspectedId = null;
        }
        document.getElementById('drawerBackdrop')?.classList.remove('open');
        ['inspectorDrawer', 'forwardDrawer', 'utilityDrawer'].forEach((id) => {
            document.getElementById(id)?.classList.remove('open');
        });
        if (!silent) {
            renderDataRegion();
            syncBodyScrollLock();
        }
        return true;
    }

    function addDraftDeviceInInspector() {
        if (!state.inspectedId) return;
        touchActivity();
        state.inspectedDraftDevices.push({ role: '', device: '', isTemp: false });
        renderInspectorContent({ preserveScroll: true });
        const body = document.getElementById('inspectorBody');
        const lastIdx = state.inspectedDraftDevices.length - 1;
        if (body) {
            body.scrollTo({ top: body.scrollHeight, behavior: 'smooth' });
            const roleInp = body.querySelector(`[data-dev-role-input="${lastIdx}"]`);
            setTimeout(() => roleInp?.focus(), 60);
        }
    }

    function openInspector(accountId) {
        const acc = state.accounts.find((a) => a._id === accountId);
        if (!acc) return;
        touchActivity();
        pendingInspectorDiscardUntil = 0;
        state.inspectedId = accountId;
        state.inspectedDraftDevices = acc._devices.map((d) => splitDeviceRoleAndName(d));
        state.inspectedOriginalDevicesStr = state.inspectedDraftDevices.map(formatDeviceEntry).filter(Boolean).join(', ');
        state.inspectedDraftTiktokId = String(acc.tiktokId || '').trim().replace(/^@+/, '');
        state.inspectedOriginalTiktokId = state.inspectedDraftTiktokId;
        openDrawer('inspector');
        renderInspectorContent();
        renderDataRegion();
    }

    function isInspectorDirty() {
        const currentDevicesStr = state.inspectedDraftDevices.map(formatDeviceEntry).filter(Boolean).join(', ');
        const currentTiktok = String(state.inspectedDraftTiktokId || '').trim().replace(/^@+/, '');
        return currentDevicesStr !== state.inspectedOriginalDevicesStr || currentTiktok !== state.inspectedOriginalTiktokId;
    }

    function updateInspectorFooterButton() {
        const btn = document.getElementById('inspCloseFooterBtn');
        if (!btn) return;
        if (state.isSavingDevices) {
            btn.disabled = true;
            btn.className = 'btn btn-primary';
            btn.innerHTML = '<i class="fa-solid fa-spinner fa-spin"></i><span>Đang lưu...</span>';
            hydrateSvgIcons(btn);
            return;
        }
        btn.disabled = false;
        if (isInspectorDirty()) {
            btn.className = 'btn btn-primary';
            btn.innerHTML = '<i class="fa-solid fa-floppy-disk"></i><span>Lưu &amp; Xong</span>';
        } else {
            btn.className = 'btn';
            btn.innerHTML = '<span>Xong</span>';
        }
        hydrateSvgIcons(btn);
    }

    function buildDevSuggestChipsHtml(idx, role, currentDevice) {
        // Nếu đã xác định được thiết bị thì bỏ dòng gợi ý bên dưới để khung gọn gàng
        if (String(currentDevice || '').trim()) return '';
        const suggestions = getSuggestedDevicesForRole(role);
        if (!suggestions.length) return '';
        const chips = suggestions
            .map(
                (dev) =>
                    `<button type="button" class="dev-suggest-chip" data-apply-suggest="${idx}" data-suggest-dev="${escapeHtml(dev)}" title="Chọn nhanh ${escapeHtml(dev)}">${escapeHtml(dev)}</button>`
            )
            .join('');
        return `<span class="dev-suggest-label">Gợi ý:</span>${chips}`;
    }

    function getAllKnownDeviceModels(roleName) {
        const roleDevs = getSuggestedDevicesForRole(roleName);
        const seen = new Set();
        const list = [];
        const push = (dev, isRoleMatch) => {
            const clean = normalizeDeviceText(dev);
            if (!clean) return;
            const k = clean.toLowerCase();
            if (seen.has(k)) return;
            seen.add(k);
            list.push({ value: clean, isRoleMatch: Boolean(isRoleMatch) });
        };
        roleDevs.forEach((d) => push(d, true));
        (state.configDevices || []).forEach((d) => push(d, false));
        Object.values(learnedStaffDeviceMap || {}).forEach((entry) => {
            (entry.devices || []).forEach((d) => push(d, false));
        });
        return list;
    }

    function renderInspectorContent({ preserveScroll = false } = {}) {
        const acc = state.accounts.find((a) => a._id === state.inspectedId);
        if (!acc) return;

        const titleEl = document.getElementById('inspTitle');
        const subEl = document.getElementById('inspSubtitle');
        const body = document.getElementById('inspectorBody');
        if (titleEl) titleEl.textContent = acc.tenIdol;
        if (subEl) subEl.textContent = `${acc._sheet}${acc.tiktokId ? ' • @' + acc.tiktokId.replace(/^@/, '') : ''}`;
        if (!body) return;
        const savedScrollTop = preserveScroll ? body.scrollTop : 0;

        const isInspOtpVisible = Boolean(state.revealedMap.get(`${acc._id}:totp`));
        const rem = TotpEngine.getRemainingSeconds();
        const codeNow = acc._has2fa && isInspOtpVisible ? TotpEngine.generate(acc.key2fa, 0) : null;
        const codeNext = acc._has2fa && isInspOtpVisible ? TotpEngine.generate(acc.key2fa, 1) : null;
        const urgency = isInspOtpVisible ? (rem <= 4 ? 'urgent' : rem <= 8 ? 'warn' : '') : 'is-masked';
        const circ = 62.83;
        const offset = (circ * (1 - rem / 30)).toFixed(2);

        const revKey = state.revealedMap.get(`${acc._id}:key2fa`);
        const revEmailPass = state.revealedMap.get(`${acc._id}:passEmail`);
        const revTtPass = state.revealedMap.get(`${acc._id}:passTiktok`);

        const emailKey = acc.email.toLowerCase();
        const mailSt = state.emailOtpState[emailKey];
        const fwdSt = getForwardStatus(acc.email);
        const otpHist = (loadOtpHistory()[emailKey] || []).slice(0, 4);
        const cleanDraftTt = String(state.inspectedDraftTiktokId || '').trim().replace(/^@+/, '');

        const draftRowsHtml = state.inspectedDraftDevices.length
            ? state.inspectedDraftDevices
                  .map((entry, idx) => {
                      const suggestHtml = buildDevSuggestChipsHtml(idx, entry.role, entry.device);
                      return `
                <div class="dev-edit-row ${entry.isTemp ? 'is-temp-row' : ''}" data-dev-idx="${idx}">
                    <div class="dev-edit-top">
                        <div class="dev-role-input-wrap">
                            <input type="text" class="dev-role-input" data-dev-role-input="${idx}" value="${escapeHtml(entry.role)}" placeholder="Nhân sự" autocomplete="off">
                            <button type="button" class="dev-role-pick-btn" data-dev-pick-role="${idx}" title="Chọn người giữ máy" aria-label="Chọn người giữ máy">
                                <i class="fa-solid fa-chevron-down" style="font-size:9.5px;"></i>
                            </button>
                        </div>
                        <div class="dev-name-input-wrap">
                            <input type="text" class="dev-text-input" data-dev-name-input="${idx}" value="${escapeHtml(entry.device)}" placeholder="Tên thiết bị..." autocomplete="off">
                            <button type="button" class="dev-name-pick-btn" data-dev-pick-name="${idx}" title="Chọn nhanh tên thiết bị" aria-label="Chọn nhanh tên thiết bị">
                                <i class="fa-solid fa-chevron-down" style="font-size:9.5px;"></i>
                            </button>
                            <div class="dev-inline-ac hidden" data-dev-ac="${idx}" role="listbox"></div>
                        </div>
                        <button type="button" class="dev-temp-btn ${entry.isTemp ? 'active' : ''}" data-dev-toggle-temp="${idx}" aria-pressed="${entry.isTemp ? 'true' : 'false'}" title="${entry.isTemp ? 'Thiết bị tạm (nhắc sau 24h) — Bấm để bỏ đánh dấu' : 'Đánh dấu tạm (nhắc gỡ sau 24h)'}">
                            <i class="fa-solid fa-clock"></i>
                            <span>Tạm</span>
                        </button>
                        <button type="button" class="dev-remove-btn" data-dev-remove="${idx}" title="Xóa thiết bị này" aria-label="Xóa thiết bị">
                            <i class="fa-solid fa-trash-can"></i>
                        </button>
                    </div>
                    <div class="dev-suggest-strip" data-dev-suggest-strip="${idx}" style="${suggestHtml ? '' : 'display:none;'}">${suggestHtml}</div>
                </div>
            `;
                  })
                  .join('')
            : `<div class="dev-empty-state">Chưa ghi nhận thiết bị đăng nhập.</div>`;

        body.innerHTML = `
            <!-- 1. LIVE 2FA AUTHENTICATOR (CHE MẶC ĐỊNH — BẤM MẮT ĐỂ HIỆN HOẶC BẤM COPY NGAY) -->
            <div class="insp-section">
                <div class="insp-section-head">
                    <span class="insp-section-title"><i class="fa-solid fa-shield-halved" style="color:var(--accent);"></i>Mã xác thực 2FA (TOTP)</span>
                    ${
                        acc._has2fa
                            ? `<button type="button" class="btn btn-sm ${isInspOtpVisible ? 'btn-primary' : ''}" id="inspToggleTotpBtn">
                                   <i class="fa-regular ${isInspOtpVisible ? 'fa-eye-slash' : 'fa-eye'}"></i>
                                   <span>${isInspOtpVisible ? 'Ẩn mã' : 'Hiện mã'}</span>
                               </button>`
                            : `<span class="pill-tag fwd-missing">Thiếu Key 2FA</span>`
                    }
                </div>
                ${
                    acc._has2fa
                        ? `
                    <div class="insp-totp-hero ${urgency}" data-totp-key="${escapeHtml(acc.key2fa)}" data-totp-visible="${isInspOtpVisible ? '1' : '0'}" id="inspTotpCopyBox" title="Bấm để sao chép mã 2FA (không cần hiện ra màn hình)">
                        <div>
                            <div class="insp-totp-digits" data-totp-digits style="${isInspOtpVisible ? '' : 'color:var(--text-muted);letter-spacing:0.16em;'}">${isInspOtpVisible ? TotpEngine.formatDigits(codeNow) : '••• •••'}</div>
                            <div class="insp-totp-next">${isInspOtpVisible ? `Kế tiếp: <strong id="inspNextTotpDigits" class="mono">${TotpEngine.formatDigits(codeNext)}</strong>` : 'Bấm ô này để copy ngay không cần hiện số'}</div>
                        </div>
                        <div style="display:flex;align-items:center;gap:12px;">
                            <span class="totp-ring" style="width:36px;height:36px;">
                                <svg viewBox="0 0 24 24" style="width:36px;height:36px;">
                                    <circle class="totp-ring-bg" cx="12" cy="12" r="10"></circle>
                                    <circle class="totp-ring-fg" data-totp-circle cx="12" cy="12" r="10" stroke-dasharray="${circ}" stroke-dashoffset="${offset}"></circle>
                                </svg>
                                <span class="totp-ring-sec" data-totp-sec style="font-size:10.5px;">${rem}</span>
                            </span>
                        </div>
                    </div>
                    <div class="insp-field">
                        <div class="insp-field-label">
                            <span>Secret Key 2FA</span>
                            ${revKey ? `<span class="peek-hint-pill">Di chuột / lướt để soi</span>` : `<span style="font-size:10.5px;">Chống nhìn trộm</span>`}
                        </div>
                        <div class="insp-field-box ${revKey ? 'is-peeking' : ''}">
                            ${
                                revKey
                                    ? buildPeekSurfaceHtml(acc.key2fa, true)
                                    : `<span class="insp-field-val is-masked">••••••••••••••••••••</span>`
                            }
                            <button type="button" class="mini-icon-btn" id="inspRevealKeyBtn" title="${revKey ? 'Tắt kính lúp soi' : 'Bật kính lúp soi Secret Key'}"><i class="fa-regular ${revKey ? 'fa-eye-slash' : 'fa-eye'}"></i></button>
                            <button type="button" class="mini-icon-btn" id="inspCopyKeyBtn" title="Copy Secret Key"><i class="fa-regular fa-copy"></i></button>
                        </div>
                    </div>
                `
                        : `<div style="font-size:12.5px;color:var(--text-secondary);">Tài khoản này chưa được cập nhật mã khóa 2FA trên Google Sheet <strong>Tkhoan</strong>.</div>`
                }
            </div>

            <!-- 2. HỘP NHẬN OTP EMAIL (CHỈ LẤY MÃ MỚI NHẤT TRONG 15 PHÚT) -->
            <div class="insp-section">
                <div class="insp-section-head">
                    <span class="insp-section-title"><i class="fa-solid fa-envelope-open-text" style="color:var(--info);"></i>OTP Email (≤ 15 phút)</span>
                    ${
                        fwdSt && fwdSt.hasMail
                            ? `<span class="pill-tag fwd-ok"><i class="fa-solid fa-check"></i>Đã Forward</span>`
                            : `<span class="pill-tag">Chưa xác nhận</span>`
                    }
                </div>
                <div style="display:flex;align-items:center;gap:8px;flex-wrap:wrap;">
                    <button type="button" class="btn btn-sm btn-primary" id="inspFetchMailBtn" ${!acc.email ? 'disabled' : ''}>
                        <i class="fa-solid ${mailSt && mailSt.loading ? 'fa-spinner fa-spin' : 'fa-bolt'}"></i>
                        <span>${mailSt && mailSt.loading ? 'Đang chờ mã mới...' : 'Lấy mã mới nhất'}</span>
                    </button>
                    ${
                        mailSt && mailSt.loading
                            ? `<button type="button" class="btn btn-sm btn-danger-soft" id="inspCancelMailBtn">
                                   <i class="fa-solid fa-stop"></i>
                                   <span>Hủy chờ</span>
                               </button>`
                            : mailSt && mailSt.code
                              ? `<button type="button" class="btn btn-sm" id="inspWaitNewerMailBtn" title="Bỏ qua mã vừa lấy và chờ email mới hơn gửi về">
                                     <i class="fa-solid fa-rotate"></i>
                                     <span>Đợi mã mới hơn</span>
                                 </button>`
                              : `<button type="button" class="btn btn-sm" id="inspCheckFwdBtn" ${!acc.email ? 'disabled' : ''}>
                                     <i class="fa-solid fa-envelope-circle-check"></i>
                                     <span>Kiểm tra Forward</span>
                                 </button>`
                    }
                </div>
                ${
                    mailSt && (mailSt.code || mailSt.message)
                        ? `
                    <div class="insp-field-box" style="border-color:${mailSt.code ? 'var(--accent-border)' : 'var(--border-subtle)'};">
                        <div style="min-width:0;flex:1;">
                            ${mailSt.code ? `<div class="mono" style="font-size:18px;font-weight:800;color:var(--accent);letter-spacing:0.1em;">${escapeHtml(mailSt.code)}</div>` : ''}
                            <div style="font-size:11.5px;color:var(--text-secondary);margin-top:2px;">${escapeHtml(mailSt.message || '')}</div>
                        </div>
                        ${mailSt.code ? `<button type="button" class="btn btn-sm" id="inspCopyMailCodeBtn"><i class="fa-regular fa-copy"></i><span>Copy</span></button>` : ''}
                    </div>
                `
                        : ''
                }
                ${
                    otpHist.length
                        ? `<div style="display:flex;align-items:center;gap:6px;flex-wrap:wrap;font-size:11px;color:var(--text-muted);">
                                <span>Trong 15p qua:</span>
                                ${otpHist.map((h) => `<button type="button" class="quick-pair-chip mono" data-copy-hist="${escapeHtml(h.code)}">${escapeHtml(h.code)}</button>`).join('')}
                           </div>`
                        : ''
                }
            </div>

            <!-- 3. THÔNG TIN ĐĂNG NHẬP -->
            <div class="insp-section">
                <div class="insp-section-head">
                    <span class="insp-section-title"><i class="fa-solid fa-id-card" style="color:var(--text-secondary);"></i>Thông tin đăng nhập</span>
                    <span class="pill-tag">${escapeHtml(acc.daiLi)}</span>
                </div>

                ${buildInspCredentialField('Email đăng nhập', acc.email, 'email', true)}
                ${buildInspCredentialField('Mật khẩu TikTok', acc.passTiktok, 'passTiktok', revTtPass, true)}
                ${buildInspCredentialField('Mật khẩu Email', acc.passEmail, 'passEmail', revEmailPass, true)}

                <div class="insp-field">
                    <div class="insp-field-label">
                        <span>TikTok ID (Chỉnh sửa trực tiếp)</span>
                        ${
                            cleanDraftTt
                                ? `<a class="tiktok-link" href="https://www.tiktok.com/@${encodeURIComponent(cleanDraftTt)}" target="_blank" rel="noopener noreferrer" style="font-size:11px;"><span>Mở kênh</span><i class="fa-solid fa-arrow-up-right-from-square" style="font-size:9px;"></i></a>`
                                : ''
                        }
                    </div>
                    <div class="insp-field-box" style="padding:4px 8px;">
                        <span class="mono" style="color:var(--text-muted);font-size:12.5px;">@</span>
                        <input type="text" id="inspTiktokInput" class="dev-text-input mono" style="border:none;background:transparent;padding:0;height:28px;" value="${escapeHtml(cleanDraftTt)}" placeholder="Nhập TikTok ID..." autocomplete="off">
                        ${
                            cleanDraftTt
                                ? `<button type="button" class="mini-icon-btn" data-insp-copy="tiktokId" title="Sao chép TikTok ID"><i class="fa-regular fa-copy"></i></button>`
                                : ''
                        }
                    </div>
                </div>
            </div>

            <!-- 4. QUẢN LÝ THIẾT BỊ ĐĂNG NHẬP (NÚT THÊM MÁY & LƯU NẰM GỌN Ở FOOTER) -->
            <div class="insp-section insp-devices-section">
                <div class="insp-section-head">
                    <span class="insp-section-title"><i class="fa-solid fa-mobile-screen-button" style="color:var(--warning);"></i>Thiết bị đăng nhập (${state.inspectedDraftDevices.length})</span>
                    <button type="button" class="insp-detect-dev-btn" id="inspDetectLoginDeviceBtn" ${!acc.email ? 'disabled' : ''} title="Đọc email cảnh báo đăng nhập mới nhất để tách tên thiết bị và thêm vào tài khoản này">
                        <i class="fa-solid fa-envelope-open-text" style="font-size:11px;"></i>
                        <span>Lấy máy vừa đăng nhập</span>
                    </button>
                </div>

                <div class="dev-edit-list">
                    ${draftRowsHtml}
                </div>
            </div>
        `;

        bindPeekSurfaces(body);
        updateInspectorFooterButton();

        // Bind Inspector events
        document.getElementById('inspToggleTotpBtn')?.addEventListener('click', () => toggleSecretReveal(acc._id, 'totp'));
        document.getElementById('inspTotpCopyBox')?.addEventListener('click', () => {
            const c = TotpEngine.generate(acc.key2fa, 0);
            if (c) copySensitive(c, `Mã 2FA (${acc.tenIdol})`, true);
        });
        document.getElementById('inspRevealKeyBtn')?.addEventListener('click', () => toggleSecretReveal(acc._id, 'key2fa'));
        document.getElementById('inspCopyKeyBtn')?.addEventListener('click', () => copySensitive(acc.key2fa, `Secret Key 2FA (${acc.tenIdol})`, true));

        document.getElementById('inspFetchMailBtn')?.addEventListener('click', () => fetchEmailOtpForAccount(acc));
        document.getElementById('inspCancelMailBtn')?.addEventListener('click', () => cancelMailPollForEmail(acc.email));
        document.getElementById('inspWaitNewerMailBtn')?.addEventListener('click', () =>
            fetchEmailOtpForAccount(acc, { pollForNew: true, waitForNewer: true })
        );
        document.getElementById('inspCopyMailCodeBtn')?.addEventListener('click', () => {
            if (mailSt && mailSt.code) copySensitive(mailSt.code, `Mã OTP Email (${acc.tenIdol})`, true);
        });
        document.getElementById('inspCheckFwdBtn')?.addEventListener('click', () => checkSingleAccountForward(acc));
        document.getElementById('inspDetectLoginDeviceBtn')?.addEventListener('click', () => fetchLatestLoginDeviceForAccount(acc));

        body.querySelectorAll('[data-copy-hist]').forEach((b) => {
            b.addEventListener('click', () => copySensitive(b.getAttribute('data-copy-hist'), 'Mã OTP lịch sử', true));
        });

        body.querySelectorAll('[data-insp-reveal]').forEach((b) => {
            b.addEventListener('click', () => toggleSecretReveal(acc._id, b.getAttribute('data-insp-reveal')));
        });
        body.querySelectorAll('[data-insp-copy]').forEach((b) => {
            b.addEventListener('click', () => {
                const field = b.getAttribute('data-insp-copy');
                const val = field === 'tiktokId' ? state.inspectedDraftTiktokId : acc[field];
                copySensitive(val, `${field} (${acc.tenIdol})`, field !== 'email' && field !== 'tiktokId');
            });
        });

        document.getElementById('inspTiktokInput')?.addEventListener('input', (e) => {
            state.inspectedDraftTiktokId = e.target.value.replace(/^@+/, '');
            updateInspectorFooterButton();
        });

        // Helper cập nhật & gắn sự kiện dòng chip gợi ý thiết bị (chỉ hiện khi chưa xác định thiết bị)
        const bindSuggestChipsForRow = (idx) => {
            const strip = body.querySelector(`[data-dev-suggest-strip="${idx}"]`);
            if (!strip) return;
            strip.querySelectorAll('[data-apply-suggest]').forEach((chip) => {
                chip.addEventListener('click', () => {
                    const devName = chip.getAttribute('data-suggest-dev') || '';
                    if (!state.inspectedDraftDevices[idx]) return;
                    state.inspectedDraftDevices[idx].device = devName;
                    const devInput = body.querySelector(`[data-dev-name-input="${idx}"]`);
                    if (devInput) devInput.value = devName;
                    refreshSuggestStripForRow(idx);
                    updateInspectorFooterButton();
                });
            });
        };

        const refreshSuggestStripForRow = (idx) => {
            const strip = body.querySelector(`[data-dev-suggest-strip="${idx}"]`);
            const entry = state.inspectedDraftDevices[idx];
            if (!strip || !entry) return;
            const html = buildDevSuggestChipsHtml(idx, entry.role, entry.device);
            strip.innerHTML = html;
            strip.style.display = html ? '' : 'none';
            if (html) bindSuggestChipsForRow(idx);
        };

        state.inspectedDraftDevices.forEach((_, idx) => bindSuggestChipsForRow(idx));

        // Gợi ý trực tiếp tại trường nhập thiết bị (Custom Inline Autocomplete Popover)
        let activeAcHighlightIdx = -1;

        const closeInlineDevAc = (idx) => {
            const ac = body.querySelector(`[data-dev-ac="${idx}"]`);
            if (ac) {
                ac.classList.add('hidden');
                ac.classList.remove('open-up');
                ac.innerHTML = '';
            }
            const row = body.querySelector(`[data-dev-idx="${idx}"]`);
            row?.classList.remove('ac-open');
            activeAcHighlightIdx = -1;
        };

        const closeAllInlineDevAc = (exceptIdx = -1) => {
            body.querySelectorAll('[data-dev-ac]').forEach((ac) => {
                const i = Number(ac.getAttribute('data-dev-ac'));
                if (i !== exceptIdx) closeInlineDevAc(i);
            });
        };

        const openOrUpdateInlineDevAc = (idx, mode = 'typing') => {
            const entry = state.inspectedDraftDevices[idx];
            const inp = body.querySelector(`[data-dev-name-input="${idx}"]`);
            const ac = body.querySelector(`[data-dev-ac="${idx}"]`);
            if (!entry || !inp || !ac) return;

            closeAllInlineDevAc(idx);

            const allModels = getAllKnownDeviceModels(entry.role);
            const curRaw = String(inp.value || '').trim();
            const q = mode === 'focus' ? '' : removeVietnameseTones(curRaw);

            let items;
            if (!q) {
                items = allModels.slice(0, 14);
            } else {
                const starts = [];
                const contains = [];
                allModels.forEach((m) => {
                    const normM = removeVietnameseTones(m.value);
                    if (normM.startsWith(q)) starts.push(m);
                    else if (normM.includes(q)) contains.push(m);
                });
                items = [...starts, ...contains].slice(0, 12);
                // Nếu chỉ khớp đúng 1 thiết bị y hệt nội dung đã gõ và không còn gợi ý khác thì đóng gọn
                if (items.length === 1 && removeVietnameseTones(items[0].value) === q) {
                    closeInlineDevAc(idx);
                    return;
                }
            }

            if (!items.length) {
                closeInlineDevAc(idx);
                return;
            }

            activeAcHighlightIdx = -1;
            const curLower = curRaw.toLowerCase();

            ac.innerHTML = items
                .map((item, itemIdx) => {
                    const isSelected = curLower && item.value.toLowerCase() === curLower;
                    return `
                        <button type="button" class="dev-ac-item ${isSelected ? 'selected' : ''}" data-ac-idx="${itemIdx}" data-ac-val="${escapeHtml(item.value)}" role="option" aria-selected="${isSelected}">
                            <span class="dev-ac-name">${escapeHtml(item.value)}</span>
                            <span class="dev-ac-right">
                                ${item.isRoleMatch ? '<span class="dev-ac-badge">Gợi ý</span>' : ''}
                                ${isSelected ? '<i class="fa-solid fa-check dev-ac-check"></i>' : ''}
                            </span>
                        </button>
                    `;
                })
                .join('');

            hydrateSvgIcons(ac);

            ac.querySelectorAll('.dev-ac-item').forEach((itemBtn) => {
                const applyPicked = (ev) => {
                    ev.preventDefault();
                    ev.stopPropagation();
                    const picked = itemBtn.getAttribute('data-ac-val') || '';
                    entry.device = picked;
                    inp.value = picked;
                    closeInlineDevAc(idx);
                    refreshSuggestStripForRow(idx);
                    updateInspectorFooterButton();
                };
                itemBtn.addEventListener('pointerdown', applyPicked);
                itemBtn.addEventListener('click', (ev) => {
                    ev.preventDefault();
                    ev.stopPropagation();
                });
            });

            ac.classList.remove('hidden');
            const row = body.querySelector(`[data-dev-idx="${idx}"]`);
            row?.classList.add('ac-open');

            // Tự động mở ngược lên trên nếu dòng ở gần đáy vùng cuộn (hoặc trên mobile gần bàn phím ảo)
            const bodyRect = body.getBoundingClientRect();
            const inpRect = inp.getBoundingClientRect();
            const spaceBelow = bodyRect.bottom - inpRect.bottom;
            const spaceAbove = inpRect.top - bodyRect.top;
            ac.classList.toggle('open-up', spaceBelow < 185 && spaceAbove > 140);
        };

            if (!body._devAcOutsideBound) {
                body._devAcOutsideBound = true;
                const drawerEl = document.getElementById('inspectorDrawer') || body;
                const dismissOutsideAc = (ev) => {
                    if (!ev.target.closest?.('.dev-name-input-wrap') && !ev.target.closest?.('.dev-inline-ac')) {
                        body.querySelectorAll('[data-dev-ac]').forEach((acEl) => {
                            acEl.classList.add('hidden');
                            acEl.classList.remove('open-up');
                            acEl.innerHTML = '';
                        });
                        body.querySelectorAll('.dev-edit-row.ac-open').forEach((r) => r.classList.remove('ac-open'));
                    }
                };
                drawerEl.addEventListener('pointerdown', dismissOutsideAc);
                drawerEl.addEventListener('focusin', dismissOutsideAc);
            }

        // Device Editor events
        body.querySelectorAll('[data-dev-role-input]').forEach((inp) => {
            inp.addEventListener('input', (e) => {
                const idx = Number(inp.getAttribute('data-dev-role-input'));
                const entry = state.inspectedDraftDevices[idx];
                if (!entry) return;
                entry.role = e.target.value;

                // Tự điền ngay nếu nhân sự khớp chính xác 1 thiết bị duy nhất và ô máy đang trống
                const normRole = removeVietnameseTones(entry.role);
                const exactHit = normRole ? learnedStaffDeviceMap[normRole] : null;
                if (exactHit && exactHit.devices.length === 1 && !String(entry.device || '').trim()) {
                    entry.device = exactHit.devices[0];
                    const devInput = body.querySelector(`[data-dev-name-input="${idx}"]`);
                    if (devInput) devInput.value = entry.device;
                }

                refreshSuggestStripForRow(idx);
                updateInspectorFooterButton();
            });
        });

        body.querySelectorAll('[data-dev-name-input]').forEach((inp) => {
            const idx = Number(inp.getAttribute('data-dev-name-input'));

            inp.addEventListener('focus', () => {
                openOrUpdateInlineDevAc(idx, 'focus');
            });

            inp.addEventListener('input', (e) => {
                const entry = state.inspectedDraftDevices[idx];
                if (!entry) return;
                entry.device = e.target.value;
                refreshSuggestStripForRow(idx);
                openOrUpdateInlineDevAc(idx, 'typing');
                updateInspectorFooterButton();
            });

            inp.addEventListener('keydown', (e) => {
                const ac = body.querySelector(`[data-dev-ac="${idx}"]`);
                if (!ac || ac.classList.contains('hidden')) {
                    if (e.key === 'ArrowDown') {
                        e.preventDefault();
                        openOrUpdateInlineDevAc(idx, 'focus');
                    }
                    return;
                }
                const opts = Array.from(ac.querySelectorAll('.dev-ac-item'));
                if (!opts.length) return;

                if (e.key === 'ArrowDown') {
                    e.preventDefault();
                    activeAcHighlightIdx = (activeAcHighlightIdx + 1) % opts.length;
                    opts.forEach((el, i) => el.classList.toggle('is-highlighted', i === activeAcHighlightIdx));
                    opts[activeAcHighlightIdx]?.scrollIntoView({ block: 'nearest' });
                } else if (e.key === 'ArrowUp') {
                    e.preventDefault();
                    activeAcHighlightIdx = (activeAcHighlightIdx - 1 + opts.length) % opts.length;
                    opts.forEach((el, i) => el.classList.toggle('is-highlighted', i === activeAcHighlightIdx));
                    opts[activeAcHighlightIdx]?.scrollIntoView({ block: 'nearest' });
                } else if (e.key === 'Enter' && activeAcHighlightIdx >= 0 && opts[activeAcHighlightIdx]) {
                    e.preventDefault();
                    opts[activeAcHighlightIdx].click();
                } else if (e.key === 'Escape') {
                    e.preventDefault();
                    e.stopPropagation();
                    closeInlineDevAc(idx);
                }
            });
        });

        body.querySelectorAll('[data-dev-pick-role]').forEach((btn) => {
            btn.addEventListener('click', () => {
                closeAllInlineDevAc();
                const idx = Number(btn.getAttribute('data-dev-pick-role'));
                const roleList = getAllStaffRoleSuggestions();
                const opts = [
                    { value: '', label: 'Không ghi tên người giữ' },
                    ...roleList.map((r) => {
                        const devs = getSuggestedDevicesForRole(r);
                        return { value: r, label: r, meta: devs[0] || '', dot: '#0ea5e9' };
                    })
                ];
                openCustomDropdown({
                    triggerEl: btn,
                    title: 'Chọn người giữ máy',
                    options: opts,
                    selectedValue: state.inspectedDraftDevices[idx]?.role || '',
                    searchable: true,
                    onSelect: (val) => {
                        const entry = state.inspectedDraftDevices[idx];
                        if (!entry) return;
                        entry.role = val;
                        const suggestions = getSuggestedDevicesForRole(val);
                        const wasEmpty = !String(entry.device || '').trim();
                        if (suggestions.length === 1 && wasEmpty) {
                            entry.device = suggestions[0];
                        }
                        renderInspectorContent({ preserveScroll: true });
                        if (suggestions.length > 1 && wasEmpty && window.innerWidth > 767) {
                            setTimeout(() => {
                                body.querySelector(`[data-dev-name-input="${idx}"]`)?.focus();
                            }, 40);
                        }
                    }
                });
            });
        });

        body.querySelectorAll('[data-dev-pick-name]').forEach((btn) => {
            btn.addEventListener('click', () => {
                closeAllInlineDevAc();
                const idx = Number(btn.getAttribute('data-dev-pick-name'));
                const entry = state.inspectedDraftDevices[idx];
                if (!entry) return;
                const models = getAllKnownDeviceModels(entry.role);
                const opts = models.map((m) => ({
                    value: m.value,
                    label: m.value,
                    meta: m.isRoleMatch ? 'Gợi ý' : '',
                    dot: m.isRoleMatch ? '#10b981' : '#64748b'
                }));
                openCustomDropdown({
                    triggerEl: btn,
                    title: 'Chọn tên thiết bị',
                    options: opts,
                    selectedValue: entry.device || '',
                    searchable: true,
                    onSelect: (val) => {
                        if (!state.inspectedDraftDevices[idx]) return;
                        state.inspectedDraftDevices[idx].device = val;
                        renderInspectorContent({ preserveScroll: true });
                    }
                });
            });
        });

        body.querySelectorAll('[data-dev-toggle-temp]').forEach((btn) => {
            btn.addEventListener('click', () => {
                const idx = Number(btn.getAttribute('data-dev-toggle-temp'));
                const entry = state.inspectedDraftDevices[idx];
                if (!entry) return;
                entry.isTemp = !entry.isTemp;
                btn.classList.toggle('active', entry.isTemp);
                btn.setAttribute('aria-pressed', entry.isTemp ? 'true' : 'false');
                btn.setAttribute(
                    'title',
                    entry.isTemp
                        ? 'Thiết bị tạm (nhắc sau 24h) — Bấm để bỏ đánh dấu'
                        : 'Đánh dấu tạm (nhắc gỡ sau 24h)'
                );
                const row = body.querySelector(`[data-dev-idx="${idx}"]`);
                row?.classList.toggle('is-temp-row', entry.isTemp);
                updateInspectorFooterButton();
            });
        });

        body.querySelectorAll('[data-dev-remove]').forEach((btn) => {
            btn.addEventListener('click', () => {
                const idx = Number(btn.getAttribute('data-dev-remove'));
                state.inspectedDraftDevices.splice(idx, 1);
                renderInspectorContent({ preserveScroll: true });
            });
        });

        if (preserveScroll && savedScrollTop > 0) {
            body.scrollTop = savedScrollTop;
        }
    }

    async function handleInspectorFooterDone() {
        const acc = state.accounts.find((a) => a._id === state.inspectedId);
        if (!acc || !isInspectorDirty()) {
            closeAllDrawers(false, { force: true });
            return;
        }
        if (state.isSavingDevices) return;

        const currentDevicesStr = state.inspectedDraftDevices.map(formatDeviceEntry).filter(Boolean).join(', ');
        const devicesChanged = currentDevicesStr !== state.inspectedOriginalDevicesStr;
        const cleanTiktok = String(state.inspectedDraftTiktokId || '').trim().replace(/^@+/, '');
        const tiktokChanged = cleanTiktok !== state.inspectedOriginalTiktokId;

        let ok = true;
        if (tiktokChanged) {
            await saveAccountTiktokId(acc, cleanTiktok);
            state.inspectedOriginalTiktokId = cleanTiktok;
        }
        if (devicesChanged) {
            ok = await saveInspectedDevices(acc);
        }
        if (ok) {
            closeAllDrawers(false, { force: true });
        }
    }

    function buildInspCredentialField(label, value, field, isVisible, isSecret = false) {
        const isPeeking = Boolean(isSecret && isVisible && value);
        const valueHtml = !value
            ? `<span class="insp-field-val">—</span>`
            : isPeeking
              ? buildPeekSurfaceHtml(value, true)
              : isSecret
                ? `<span class="insp-field-val is-masked">••••••••••••</span>`
                : `<span class="insp-field-val">${escapeHtml(value)}</span>`;
        return `
            <div class="insp-field">
                <div class="insp-field-label">
                    <span>${escapeHtml(label)}</span>
                    ${isPeeking ? `<span class="peek-hint-pill">Di chuột / lướt để soi</span>` : ''}
                </div>
                <div class="insp-field-box ${isPeeking ? 'is-peeking' : ''}">
                    ${valueHtml}
                    ${
                        isSecret && value
                            ? `<button type="button" class="mini-icon-btn" data-insp-reveal="${field}" title="${isVisible ? 'Tắt kính lúp soi' : 'Bật kính lúp soi chống nhìn trộm'}"><i class="fa-regular ${isVisible ? 'fa-eye-slash' : 'fa-eye'}"></i></button>`
                            : ''
                    }
                    ${
                        value
                            ? `<button type="button" class="mini-icon-btn" data-insp-copy="${field}" title="Sao chép (không lộ lên màn hình)"><i class="fa-regular fa-copy"></i></button>`
                            : ''
                    }
                </div>
            </div>
        `;
    }

    async function saveInspectedDevices(acc) {
        if (state.isSavingDevices) return false;
        touchActivity();
        const formattedList = deduplicateFormattedDevices(state.inspectedDraftDevices.map(formatDeviceEntry).filter(Boolean));
        const newDeviceString = formattedList.join(', ');
        const oldDevices = [...acc._devices];

        state.isSavingDevices = true;
        updateInspectorFooterButton();

        try {
            const saveRes = await callProxy('updateDeviceToMasterSheet', {
                targetEmail: acc.email,
                targetTiktok: acc.tiktokId,
                targetName: acc.tenIdol,
                newDeviceString,
                sheetName: acc._sheet
            });
            if (!saveRes || saveRes.success !== true) {
                throw new Error('Google Sheet chưa xác nhận đã lưu thiết bị. Vui lòng thử lại.');
            }

            const savedAt = Date.now();
            // Cập nhật dữ liệu cục bộ ngay lập tức
            acc.thietBiIdol = newDeviceString;
            acc.thietBiTroLi = '';
            acc._devices = formattedList;
            acc._hasTemp = formattedList.some((d) => isTempDeviceText(d));
            acc._deviceUpdatedAt = savedAt;
            acc._search = removeVietnameseTones(
                [acc._sheet, acc.team, acc.tenIdol, acc.tiktokId, acc.email, acc.daiLi, formattedList.join(' ')].join(' ')
            );
            state.inspectedDraftDevices = formattedList.map((d) => splitDeviceRoleAndName(d));
            state.inspectedOriginalDevicesStr = newDeviceString;
            rebuildLearnedStaffDeviceMap();

            // Ghi log lên Google Sheet + đẩy realtime patch thiết bị & cảnh báo [TẠM] lên Firestore
            callProxy('logDeviceAction', {
                account: `${acc.tenIdol} (${acc.email || acc.tiktokId})`,
                actionType: 'Cập nhật thiết bị (2FA Pro)',
                device: newDeviceString || '(Đã xóa hết thiết bị)'
            }).catch(() => {});

            await Promise.race([
                Promise.all([
                    pushAccountDevicePatchToFirestore(acc, formattedList, savedAt),
                    updateTempAlarmsAfterDeviceChange(acc, oldDevices, formattedList)
                ]),
                new Promise((r) => setTimeout(r, 2500))
            ]);
            persistCurrentStateToEncryptedCache();

            addAuditLog('UPDATE_DEVICE', `Cập nhật thiết bị cho ${acc.tenIdol}`, newDeviceString || 'Không có thiết bị');
            showToast('Đã lưu thiết bị & đồng bộ sang các máy khác!', 'success', 2000);
            renderAll();
            return true;
        } catch (err) {
            showToast(err.message || 'Không thể lưu thiết bị lên Google Sheet.', 'error', 2600);
            return false;
        } finally {
            state.isSavingDevices = false;
            updateInspectorFooterButton();
        }
    }

    // =========================================================================
    // 17B. LẤY & TÁCH THIẾT BỊ VỪA ĐĂNG NHẬP TỪ EMAIL + HỎI TẠM / KHÔNG TẠM
    // =========================================================================
    function normalizeClientLoginDevice(raw) {
        let s = String(raw || '')
            .replace(/[\r\n\t]+/g, ' ')
            .replace(/\s+/g, ' ')
            .trim();
        if (!s) return '';
        s = s.replace(/\s+(?:tại|vào lúc|lúc|ngày|ở|in|at|from|near|on\s+\d|if\s+this|if\s+you|nếu\s+không|nếu\s+đây|not\s+you|secure\s+your|change\s+your|manage\s+your|time\s*:|location\s*:|vị\s*trí\s*:|thời\s*gian\s*:)\b[\s\S]*$/i, '').trim();
        s = s.replace(/\s*\((?:iOS|Android|Windows|macOS|Mac OS X|Linux|Mobile|App|TikTok)[^)]*\)?\s*$/i, '').trim();
        s = s.replace(/^[\s:\-–—•·.,;()\[\]"'`]+|[\s:\-–—•·.,;()\[\]"'`]+$/g, '').trim();
        if (!s) return '';
        const appleIdMatch = s.match(/^(iPhone|iPad)\s*(\d{1,2})\s*,\s*(\d{1,2})$/i);
        if (appleIdMatch) {
            return resolveAppleHardwareId(appleIdMatch[1], appleIdMatch[2], appleIdMatch[3]);
        }
        s = replaceAppleHardwareIdsInText(s);
        const compact = s.toLowerCase().replace(/\s+/g, '');
        if (CLIENT_APPLE_MODEL_MAP[compact]) return CLIENT_APPLE_MODEL_MAP[compact];
        if (/^sm-s938/i.test(s)) return 'Galaxy S25 Ultra';
        if (/^sm-s928/i.test(s)) return 'Galaxy S24 Ultra';
        if (/^sm-s918/i.test(s)) return 'Galaxy S23 Ultra';
        if (/^sm-s908/i.test(s)) return 'Galaxy S22 Ultra';
        if (/^sm-n975/i.test(s)) return 'Samsung Galaxy Note 10+';
        if (/^sm-a057/i.test(s)) return 'Samsung Galaxy A05s';
        if (/^cph2219$/i.test(s)) return 'Oppo CPH2219';
        if (/^v2111$/i.test(s)) return 'Vivo V2111';
        return s.length > 64 ? s.slice(0, 64).trim() : s;
    }

    function extractLoginDeviceFromEmailText(rawText) {
        const text = String(rawText || '').replace(/\r\n/g, '\n').replace(/\r/g, '\n');
        const isInvalid = (cand) => {
            if (!cand || cand.length < 2 || cand.length > 80) return true;
            if (/https?:\/\/|@/.test(cand)) return true;
            return /^(tiktok|google|microsoft|apple|email|mail|unknown|không xác định|đăng nhập|login|sign in|tài khoản|account)$/i.test(
                cand.toLowerCase()
            );
        };

        const patterns = [
            /(?:^|\n|\s)(?:device\s*type|loại\s*thiết\s*bị|tên\s*thiết\s*bị|device\s*name|thiết\s*bị|device|model|máy\s*đăng\s*nhập)\s*[:：\-]\s*([^\n•|;]{2,80})/i,
            /(?:đăng\s*nhập\s*mới\s*(?:trên|từ|bằng)|đã\s*đăng\s*nhập\s*(?:vào\s*tài\s*khoản\s*(?:của\s*bạn\s*)?)?(?:trên|từ|bằng)|new\s*login\s*(?:on|from|via)|logged\s*in\s*(?:to\s*your\s*account\s*)?(?:on|from|via)|signed\s*in\s*(?:on|from|via))\s+(?:thiết\s*bị\s+|a\s+new\s+device\s*[:\-]?\s*)?((?:iPhone|iPad)\s*\d{1,2}\s*,\s*\d{1,2}|[^\n.,!?()]{2,65})/i,
            /\b(?:iPhone|iPad)\s*\d{1,2}\s*,\s*\d{1,2}\b/i,
            /\biPhone\s*(?:1[0-9]|2[0-9]|[6-9]|XS\s*Max|XS|XR|X|SE|Air|Duo)(?:\s*(?:Pro\s*Max|Pro|Plus|mini|Air|e))?\b/i,
            /\biPad(?:\s*(?:Pro|Air|mini)(?:\s*\d{1,2}(?:\.\d)?)?)?\b/i,
            /\b(?:Samsung\s+)?Galaxy\s+[A-Z][A-Za-z0-9]*(?:\s+(?:Ultra|Plus|Pro|FE|5G|4G|\+)){0,2}/i,
            /\bSM-[A-Z0-9]{4,8}\b/i,
            /\b(?:Redmi\s*Note|Redmi|Xiaomi|POCO|OPPO|Oppo|Vivo|Realme|OnePlus|Huawei|Google\s*Pixel|Pixel)\s+[A-Za-z0-9][A-Za-z0-9\s\+\-]{0,24}/i,
            /\b(?:CPH\d{4}|V\d{4}[A-Z]?)\b/i,
            /\bMacBook(?:\s*(?:Pro|Air))?\b/i,
            /\b(?:Chrome|Safari|Edge|Firefox)\s+on\s+(?:Windows|macOS|Mac|iOS|Android)\b/i,
            /\bWindows\s*(?:11|10|PC)\b/i
        ];

        let device = '';
        for (const re of patterns) {
            const m = text.match(re);
            if (m) {
                const norm = normalizeClientLoginDevice(m[1] || m[0] || '');
                if (!isInvalid(norm)) {
                    device = norm;
                    break;
                }
            }
        }

        const locMatch = text.match(/(?:^|\n)\s*(?:vị\s*trí|địa\s*điểm|location|where)\s*[:：\-]\s*([^\n]{2,80})/i);
        const timeMatch = text.match(/(?:^|\n)\s*(?:thời\s*gian|lúc|time|when|date)\s*[:：\-]\s*([^\n]{2,80})/i);
        return {
            device,
            location: locMatch && locMatch[1] ? locMatch[1].trim() : '',
            timeText: timeMatch && timeMatch[1] ? timeMatch[1].trim() : ''
        };
    }

    function findStaffSuggestionsByDevice(deviceName) {
        const cleanDev = removeVietnameseTones(deviceName || '');
        if (!cleanDev || cleanDev.length < 3) return [];
        const matched = [];
        const seen = new Set();
        Object.values(learnedStaffDeviceMap || {}).forEach((entry) => {
            if (!entry || !entry.displayName) return;
            const hit = (entry.devices || []).some((d) => {
                const nd = removeVietnameseTones(d);
                return nd && (nd === cleanDev || nd.includes(cleanDev) || cleanDev.includes(nd));
            });
            if (hit) {
                const k = removeVietnameseTones(entry.displayName);
                if (!seen.has(k)) {
                    seen.add(k);
                    matched.push(entry.displayName);
                }
            }
        });
        return matched.slice(0, 4);
    }

    function loadLoginDeviceHistory() {
        try {
            const raw = JSON.parse(localStorage.getItem(STORAGE_KEYS.LOGIN_DEVICE_HISTORY) || '{}') || {};
            const now = Date.now();
            const cleaned = {};
            Object.entries(raw).forEach(([k, arr]) => {
                if (!Array.isArray(arr)) return;
                // Chỉ giữ lịch sử email thiết bị đã thêm trong cửa sổ 15 phút
                const fresh = arr.filter(
                    (item) => item && typeof item.recordedAt === 'number' && now - item.recordedAt <= EMAIL_OTP_MAX_AGE_MS
                );
                if (fresh.length) cleaned[k] = fresh;
            });
            return cleaned;
        } catch (_) {
            return {};
        }
    }

    function saveLoginDeviceHistoryEntry(email, { msgId = '', mailTs = 0, device = '' } = {}) {
        const key = String(email || '').trim().toLowerCase();
        if (!key) return;
        const hist = loadLoginDeviceHistory();
        const arr = Array.isArray(hist[key]) ? hist[key] : [];
        const entry = {
            msgId: String(msgId || '').trim(),
            mailTs: Number(mailTs) || 0,
            device: String(device || '').trim(),
            recordedAt: Date.now()
        };
        const exists = arr.some(
            (x) =>
                (entry.msgId && x.msgId === entry.msgId) ||
                (entry.mailTs > 0 && x.mailTs === entry.mailTs && x.device.toLowerCase() === entry.device.toLowerCase())
        );
        if (!exists) {
            arr.unshift(entry);
            hist[key] = arr.slice(0, 10);
            try {
                localStorage.setItem(STORAGE_KEYS.LOGIN_DEVICE_HISTORY, JSON.stringify(hist));
            } catch (_) {}
            // Đồng bộ lịch sử 15p sang Firestore để điện thoại & PC không quét trùng cùng 1 email
            if (window.db && window.fs) {
                const safeKey = 'h_' + computeFastHash(key);
                window.fs
                    .setDoc(
                        window.fs.doc(window.db, '2fa_cache', 'login_device_history'),
                        {
                            entries: { [safeKey]: { email: key, items: hist[key] } },
                            updatedAt: Date.now()
                        },
                        { merge: true }
                    )
                    .catch(() => {});
            }
        }
    }

    async function syncLoginDeviceHistoryFromFirestore() {
        const ready = await waitForFirebaseReady(3000);
        if (!ready || !window.db || !window.fs || !vaultSessionToken) return;
        try {
            const snap = await window.fs.getDoc(window.fs.doc(window.db, '2fa_cache', 'login_device_history'));
            if (!snap.exists()) return;
            const entries = snap.data()?.entries;
            if (!entries || typeof entries !== 'object') return;
            const now = Date.now();
            const merged = loadLoginDeviceHistory();
            Object.values(entries).forEach((bucket) => {
                if (!bucket || !bucket.email || !Array.isArray(bucket.items)) return;
                const emailKey = String(bucket.email).trim().toLowerCase();
                const fresh = bucket.items.filter(
                    (item) => item && typeof item.recordedAt === 'number' && now - item.recordedAt <= EMAIL_OTP_MAX_AGE_MS
                );
                if (!fresh.length) return;
                const cur = Array.isArray(merged[emailKey]) ? merged[emailKey] : [];
                fresh.forEach((item) => {
                    const dup = cur.some(
                        (x) =>
                            (item.msgId && x.msgId === item.msgId) ||
                            (item.mailTs > 0 && x.mailTs === item.mailTs && String(x.device || '').toLowerCase() === String(item.device || '').toLowerCase())
                    );
                    if (!dup) cur.push(item);
                });
                cur.sort((a, b) => (Number(b.recordedAt) || 0) - (Number(a.recordedAt) || 0));
                merged[emailKey] = cur.slice(0, 10);
            });
            try {
                localStorage.setItem(STORAGE_KEYS.LOGIN_DEVICE_HISTORY, JSON.stringify(merged));
            } catch (_) {}
        } catch (_) {}
    }

    let loginDeviceModalState = {
        open: false,
        accId: null,
        loading: false,
        saving: false,
        result: null,
        draftDevice: '',
        draftRole: '',
        showPasteBox: false,
        pasteText: ''
    };

    function closeLoginDeviceModal() {
        const backdrop = document.getElementById('loginDeviceBackdrop');
        loginDeviceModalState.open = false;
        loginDeviceModalState.loading = false;
        loginDeviceModalState.saving = false;
        if (backdrop) {
            backdrop.classList.remove('open');
            setTimeout(() => {
                if (!loginDeviceModalState.open) backdrop.classList.add('hidden');
            }, 190);
        }
        syncBodyScrollLock();
    }

    function openLoginDeviceModalShell(acc) {
        const backdrop = document.getElementById('loginDeviceBackdrop');
        const titleEl = document.getElementById('ldModalTitle');
        const subEl = document.getElementById('ldModalSubtitle');
        if (!backdrop) return;
        if (titleEl) titleEl.textContent = `Thiết bị vừa đăng nhập • ${acc.tenIdol}`;
        if (subEl) subEl.textContent = `${acc.email || acc.tiktokId || ''} (${acc._sheet})`;
        backdrop.classList.remove('hidden');
        const body = document.getElementById('loginDeviceBody');
        if (body) body.scrollTop = 0;
        syncBodyScrollLock();
        requestAnimationFrame(() => backdrop.classList.add('open'));
    }

    function findExistingDeviceIndex(acc, role, deviceName) {
        const normDev = removeVietnameseTones(deviceName || '');
        const normRole = removeVietnameseTones(role || '');
        if (!normDev) return -1;
        return (acc._devices || []).findIndex((raw) => {
            const p = splitDeviceRoleAndName(raw);
            const pDev = removeVietnameseTones(p.device || '');
            const pRole = removeVietnameseTones(p.role || '');
            if (!pDev || pDev !== normDev) return false;
            // Nếu cả hai cùng có người giữ -> chỉ khớp khi trùng người giữ
            if (normRole && pRole) return pRole === normRole;
            // Nếu cả hai đều không ghi người giữ -> khớp
            if (!normRole && !pRole) return true;
            // Nếu máy cũ chưa ghi người giữ và lần này bổ sung người giữ -> cập nhật nâng cấp
            if (!pRole && normRole) return true;
            // Nếu máy cũ ĐÃ có người giữ (VD: "Idol: iPhone 15") mà lần này không ghi tên -> KHÔNG ghi đè nhầm!
            return false;
        });
    }

    function renderLoginDeviceModalBody() {
        const body = document.getElementById('loginDeviceBody');
        const acc = state.accounts.find((a) => a._id === loginDeviceModalState.accId);
        if (!body || !acc) return;

        if (loginDeviceModalState.loading) {
            body.innerHTML = `
                <div class="ld-loading-box">
                    <i class="fa-solid fa-spinner fa-spin" style="font-size:24px;color:var(--info);"></i>
                    <div style="font-weight:700;color:var(--text-primary);">Đang đọc email đăng nhập mới nhất...</div>
                    <div style="font-size:12px;color:var(--text-muted);">Quét hộp thư chuyển tiếp cho <span class="mono">${escapeHtml(acc.email)}</span></div>
                </div>
            `;
            hydrateSvgIcons(body);
            return;
        }

        const res = loginDeviceModalState.result || {};
        const draftDev = loginDeviceModalState.draftDevice || '';
        const draftRole = loginDeviceModalState.draftRole || '';
        const staffHints = findStaffSuggestionsByDevice(draftDev);
        const dupIdx = findExistingDeviceIndex(acc, draftRole, draftDev);
        const existingRaw = dupIdx >= 0 ? acc._devices[dupIdx] : '';
        const ageText = res.ageSec !== null && res.ageSec !== undefined ? formatRelativeAge(res.ageSec) : '';
        const emailMetaBits = [];
        if (ageText) emailMetaBits.push(`<span><i class="fa-solid fa-clock" style="font-size:10px;margin-right:3px;"></i>${escapeHtml(ageText)}</span>`);
        if (res.mentionedAccount) emailMetaBits.push(`<span class="mono" style="color:var(--accent);font-weight:700;">@${escapeHtml(res.mentionedAccount)}</span>`);
        if (res.timeText) emailMetaBits.push(`<span>${escapeHtml(res.timeText)}</span>`);
        if (res.location) emailMetaBits.push(`<span>${escapeHtml(res.location)}</span>`);

        const emailCardHtml = res.hasMail
            ? `
                <div class="ld-email-card ${res.found ? '' : 'is-warn'}">
                    <div style="display:flex;align-items:flex-start;justify-content:space-between;gap:8px;">
                        <div class="ld-email-subject">${escapeHtml(res.subject || 'Email gần nhất trong hộp thư')}</div>
                        <button type="button" class="btn btn-sm" id="ldRescanBtn" style="height:26px;padding:0 8px;font-size:11px;flex-shrink:0;" title="Quét lại email mới nhất">
                            <i class="fa-solid fa-rotate" style="font-size:10px;"></i>
                            <span>Quét lại</span>
                        </button>
                    </div>
                    ${emailMetaBits.length ? `<div class="ld-email-meta">${emailMetaBits.join('<span>•</span>')}</div>` : ''}
                    ${res.snippet ? `<div class="ld-email-snippet">${escapeHtml(res.snippet)}</div>` : ''}
                    ${!res.found && res.message ? `<div style="font-size:11.5px;color:var(--warning);font-weight:700;margin-top:2px;">${escapeHtml(res.message)}</div>` : ''}
                </div>
            `
            : `
                <div class="ld-email-card is-warn">
                    <div style="display:flex;align-items:center;justify-content:space-between;gap:8px;">
                        <div style="font-size:12px;font-weight:700;color:var(--warning);">
                            <i class="fa-solid fa-triangle-exclamation" style="margin-right:5px;"></i>
                            ${escapeHtml(res.message || 'Chưa tìm thấy email đăng nhập nào cho tài khoản này.')}
                        </div>
                        <button type="button" class="btn btn-sm" id="ldRescanBtn" style="height:26px;padding:0 8px;font-size:11px;flex-shrink:0;">
                            <i class="fa-solid fa-rotate" style="font-size:10px;"></i>
                            <span>Thử lại</span>
                        </button>
                    </div>
                </div>
            `;

        const staffHintHtml = staffHints.length
            ? `<div style="display:flex;align-items:center;gap:6px;flex-wrap:wrap;margin-top:2px;">
                   <span style="font-size:11px;color:var(--text-muted);font-weight:600;">Gợi ý nhân sự:</span>
                   ${staffHints
                       .map(
                           (s) =>
                               `<button type="button" class="dev-suggest-chip" data-ld-pick-staff="${escapeHtml(s)}">${escapeHtml(s)}</button>`
                       )
                       .join('')}
               </div>`
            : '';

        const dupNoticeHtml =
            dupIdx >= 0
                ? `<div class="ld-dup-notice">
                       <i class="fa-solid fa-circle-info"></i>
                       <span>Đã có sẵn "${escapeHtml(existingRaw)}" trong tài khoản — chọn bên dưới để cập nhật trạng thái.</span>
                   </div>`
                : '';

        const disabledCommit = loginDeviceModalState.saving || !draftDev.trim();

        body.innerHTML = `
            ${emailCardHtml}

            <div class="ld-field-group">
                <div class="ld-field-label">
                    <span>Thiết bị đăng nhập tách được</span>
                    ${res.rawDevice && res.rawDevice !== draftDev ? `<span class="mono" style="font-size:10.5px;color:var(--text-muted);">Gốc: ${escapeHtml(res.rawDevice)}</span>` : ''}
                </div>
                <input type="text" id="ldDeviceInput" class="ld-input" value="${escapeHtml(draftDev)}" placeholder="VD: iPhone 15 Pro Max, Galaxy S24 Ultra..." autocomplete="off">
            </div>

            <div class="ld-field-group">
                <div class="ld-field-label">
                    <span>Người giữ máy (tùy chọn)</span>
                </div>
                <div class="ld-input-row">
                    <input type="text" id="ldRoleInput" class="ld-input" value="${escapeHtml(draftRole)}" placeholder="Bỏ trống hoặc nhập / chọn nhân sự..." autocomplete="off">
                    <button type="button" class="btn btn-icon" id="ldPickRoleBtn" style="height:38px;width:38px;flex-shrink:0;" title="Chọn nhân sự giữ máy">
                        <i class="fa-solid fa-chevron-down" style="font-size:11px;"></i>
                    </button>
                </div>
                ${staffHintHtml}
            </div>

            ${dupNoticeHtml}

            <div class="ld-question-box">
                <div class="ld-question-title">Thiết bị này là đăng nhập TẠM hay KHÔNG TẠM?</div>
                <div class="ld-choice-grid">
                    <button type="button" class="ld-choice-btn is-permanent" id="ldConfirmPermanentBtn" ${disabledCommit ? 'disabled' : ''}>
                        <span class="ld-choice-head">
                            <i class="fa-solid ${loginDeviceModalState.saving ? 'fa-spinner fa-spin' : 'fa-circle-check'}"></i>
                            <span>Không tạm (Cố định)</span>
                        </span>
                        <span class="ld-choice-desc">Thêm vào thiết bị chính thức của tài khoản</span>
                    </button>
                    <button type="button" class="ld-choice-btn is-temp" id="ldConfirmTempBtn" ${disabledCommit ? 'disabled' : ''}>
                        <span class="ld-choice-head">
                            <i class="fa-solid ${loginDeviceModalState.saving ? 'fa-spinner fa-spin' : 'fa-clock'}"></i>
                            <span>Thiết bị [TẠM]</span>
                        </span>
                        <span class="ld-choice-desc">Gắn cờ [TẠM] &amp; tự nhắc gỡ sau 24 giờ</span>
                    </button>
                </div>
            </div>

            <button type="button" class="ld-paste-toggle" id="ldTogglePasteBtn">
                <i class="fa-solid fa-clipboard-check" style="font-size:11px;"></i>
                <span>${loginDeviceModalState.showPasteBox ? 'Ẩn ô dán nội dung email' : 'Dán nội dung email thủ công để tự tách thiết bị'}</span>
            </button>
            ${
                loginDeviceModalState.showPasteBox
                    ? `
                <div class="ld-paste-box">
                    <textarea id="ldPasteTextarea" class="ld-textarea" placeholder="Dán toàn bộ nội dung email cảnh báo đăng nhập TikTok / Google / Outlook vào đây, hệ thống sẽ tự tách tên thiết bị...">${escapeHtml(loginDeviceModalState.pasteText)}</textarea>
                </div>
            `
                    : ''
            }
        `;

        hydrateSvgIcons(body);

        const devInp = document.getElementById('ldDeviceInput');
        const roleInp = document.getElementById('ldRoleInput');
        const btnPerm = document.getElementById('ldConfirmPermanentBtn');
        const btnTemp = document.getElementById('ldConfirmTempBtn');

        const syncChoiceDisabled = () => {
            const dis = loginDeviceModalState.saving || !String(loginDeviceModalState.draftDevice || '').trim();
            if (btnPerm) btnPerm.disabled = dis;
            if (btnTemp) btnTemp.disabled = dis;
        };

        devInp?.addEventListener('input', (e) => {
            loginDeviceModalState.draftDevice = e.target.value;
            syncChoiceDisabled();
        });

        roleInp?.addEventListener('input', (e) => {
            loginDeviceModalState.draftRole = e.target.value;
        });

        document.getElementById('ldPickRoleBtn')?.addEventListener('click', (e) => {
            const roleList = getAllStaffRoleSuggestions();
            const opts = [
                { value: '', label: 'Không ghi tên người giữ' },
                ...roleList.map((r) => {
                    const devs = getSuggestedDevicesForRole(r);
                    return { value: r, label: r, meta: devs[0] || '', dot: '#0ea5e9' };
                })
            ];
            openCustomDropdown({
                triggerEl: e.currentTarget,
                title: 'Chọn người giữ máy',
                options: opts,
                selectedValue: loginDeviceModalState.draftRole || '',
                searchable: true,
                onSelect: (val) => {
                    loginDeviceModalState.draftRole = val;
                    if (roleInp) roleInp.value = val;
                }
            });
        });

        body.querySelectorAll('[data-ld-pick-staff]').forEach((chip) => {
            chip.addEventListener('click', () => {
                const staffName = chip.getAttribute('data-ld-pick-staff') || '';
                loginDeviceModalState.draftRole = staffName;
                if (roleInp) roleInp.value = staffName;
            });
        });

        document.getElementById('ldRescanBtn')?.addEventListener('click', () => {
            fetchLatestLoginDeviceForAccount(acc);
        });

        document.getElementById('ldConfirmPermanentBtn')?.addEventListener('click', () => {
            commitDetectedLoginDevice(false);
        });

        document.getElementById('ldConfirmTempBtn')?.addEventListener('click', () => {
            commitDetectedLoginDevice(true);
        });

        document.getElementById('ldTogglePasteBtn')?.addEventListener('click', () => {
            loginDeviceModalState.showPasteBox = !loginDeviceModalState.showPasteBox;
            renderLoginDeviceModalBody();
            if (loginDeviceModalState.showPasteBox) {
                setTimeout(() => document.getElementById('ldPasteTextarea')?.focus(), 40);
            }
        });

        document.getElementById('ldPasteTextarea')?.addEventListener('input', (e) => {
            const txt = e.target.value || '';
            loginDeviceModalState.pasteText = txt;
            const parsed = extractLoginDeviceFromEmailText(txt);
            if (parsed.device) {
                loginDeviceModalState.draftDevice = parsed.device;
                if (devInp) devInp.value = parsed.device;
                const hints = findStaffSuggestionsByDevice(parsed.device);
                if (hints.length === 1 && !String(loginDeviceModalState.draftRole || '').trim()) {
                    loginDeviceModalState.draftRole = hints[0];
                    if (roleInp) roleInp.value = hints[0];
                }
                syncChoiceDisabled();
                showToast(`Đã tách được thiết bị: ${parsed.device}`, 'success', 1800);
            }
        });
    }

    async function fetchLatestLoginDeviceForAccount(acc) {
        if (!acc || !acc.email) {
            showToast('Tài khoản này chưa có địa chỉ Email để đọc thiết bị đăng nhập.', 'warning');
            return;
        }
        touchActivity();

        loginDeviceModalState = {
            open: true,
            accId: acc._id,
            loading: true,
            saving: false,
            result: null,
            draftDevice: '',
            draftRole: '',
            showPasteBox: false,
            pasteText: ''
        };
        openLoginDeviceModalShell(acc);
        renderLoginDeviceModalBody();

        try {
            const emailKey = acc.email.toLowerCase();
            const usedEntries = loadLoginDeviceHistory()[emailKey] || [];
            const afterTimestamp = usedEntries.reduce((maxT, item) => Math.max(maxT, Number(item && item.mailTs) || 0), 0);
            const excludeMsgIds = usedEntries.map((item) => item && item.msgId).filter(Boolean);

            const res = await callProxy('getLatestLoginDevice', {
                targetEmail: acc.email,
                targetTiktok: acc.tiktokId || '',
                targetName: acc.tenIdol || '',
                maxAgeMinutes: 15,
                afterTimestamp,
                excludeMsgIds
            });
            if (!loginDeviceModalState.open || loginDeviceModalState.accId !== acc._id) return;

            const isUsable = Boolean(res && res.found && !res.stale && !res.alreadyUsed && res.device);
            const detectedDev = isUsable ? String(res.device).trim() : '';
            const staffHints = findStaffSuggestionsByDevice(detectedDev);
            const autoRole = staffHints.length === 1 ? staffHints[0] : '';

            loginDeviceModalState.loading = false;
            loginDeviceModalState.result = res || { found: false, hasMail: false };
            loginDeviceModalState.draftDevice = detectedDev;
            loginDeviceModalState.draftRole = autoRole;
            loginDeviceModalState.showPasteBox = Boolean(!detectedDev && res && res.needsGasDeploy);
            renderLoginDeviceModalBody();

            if (!detectedDev) {
                setTimeout(() => document.getElementById('ldDeviceInput')?.focus(), 60);
            }
        } catch (err) {
            if (!loginDeviceModalState.open || loginDeviceModalState.accId !== acc._id) return;
            loginDeviceModalState.loading = false;
            loginDeviceModalState.result = {
                found: false,
                hasMail: false,
                message: err.message || 'Không thể kết nối hộp thư để đọc thiết bị vừa đăng nhập.'
            };
            loginDeviceModalState.showPasteBox = true;
            renderLoginDeviceModalBody();
        }
    }

    async function commitDetectedLoginDevice(isTemp) {
        const acc = state.accounts.find((a) => a._id === loginDeviceModalState.accId);
        const deviceName = normalizeDeviceText(loginDeviceModalState.draftDevice);
        const roleName = normalizeDeviceText(loginDeviceModalState.draftRole);
        if (!acc || !deviceName || loginDeviceModalState.saving) return;

        touchActivity();
        loginDeviceModalState.saving = true;
        renderLoginDeviceModalBody();

        const newEntryFormatted = formatDeviceEntry({
            role: roleName,
            device: deviceName,
            isTemp: Boolean(isTemp)
        });

        const oldDevices = [...(acc._devices || [])];
        const rawNextDevices = [...oldDevices];
        const existingIdx = findExistingDeviceIndex(acc, roleName, deviceName);
        if (existingIdx >= 0) {
            rawNextDevices[existingIdx] = newEntryFormatted;
        } else {
            rawNextDevices.push(newEntryFormatted);
        }
        const nextDevices = deduplicateFormattedDevices(rawNextDevices);
        const newDeviceString = nextDevices.join(', ');

        try {
            const saveRes = await callProxy('updateDeviceToMasterSheet', {
                targetEmail: acc.email,
                targetTiktok: acc.tiktokId,
                targetName: acc.tenIdol,
                newDeviceString,
                sheetName: acc._sheet
            });
            if (!saveRes || saveRes.success !== true) {
                throw new Error('Google Sheet chưa xác nhận đã lưu thiết bị. Vui lòng thử lại.');
            }

            const savedAt = Date.now();
            acc.thietBiIdol = newDeviceString;
            acc.thietBiTroLi = '';
            acc._devices = nextDevices;
            acc._hasTemp = nextDevices.some((d) => isTempDeviceText(d));
            acc._deviceUpdatedAt = savedAt;
            acc._search = removeVietnameseTones(
                [acc._sheet, acc.team, acc.tenIdol, acc.tiktokId, acc.email, acc.daiLi, nextDevices.join(' ')].join(' ')
            );

            // Đồng bộ luôn draft trong Inspector Drawer nếu đang mở đúng tài khoản này
            if (state.inspectedId === acc._id) {
                state.inspectedDraftDevices = nextDevices.map((d) => splitDeviceRoleAndName(d));
                state.inspectedOriginalDevicesStr = newDeviceString;
            }

            rebuildLearnedStaffDeviceMap();

            callProxy('logDeviceAction', {
                account: `${acc.tenIdol} (${acc.email || acc.tiktokId})`,
                actionType: isTemp ? 'Thêm thiết bị [TẠM] từ Email' : 'Thêm thiết bị cố định từ Email',
                device: newEntryFormatted
            }).catch(() => {});

            await Promise.race([
                Promise.all([
                    pushAccountDevicePatchToFirestore(acc, nextDevices, savedAt),
                    updateTempAlarmsAfterDeviceChange(acc, oldDevices, nextDevices)
                ]),
                new Promise((r) => setTimeout(r, 2500))
            ]);
            persistCurrentStateToEncryptedCache();

            // Đánh dấu email vừa tách thiết bị này đã được nhập -> 15 phút tới không quét lại email này nữa!
            const srcRes = loginDeviceModalState.result || {};
            if (acc.email && (srcRes.msgId || srcRes.latestTs)) {
                saveLoginDeviceHistoryEntry(acc.email, {
                    msgId: srcRes.msgId || '',
                    mailTs: srcRes.latestTs || Date.now(),
                    device: deviceName
                });
            }

            addAuditLog(
                'ADD_DEVICE_FROM_EMAIL',
                `Thêm thiết bị ${isTemp ? '[TẠM]' : 'cố định'} từ Email cho ${acc.tenIdol}`,
                newEntryFormatted
            );

            closeLoginDeviceModal();
            renderAll();
            if (state.activeDrawer === 'inspector' && state.inspectedId === acc._id) {
                renderInspectorContent();
            }
            showToast(
                isTemp
                    ? `Đã thêm "${newEntryFormatted}" và bật nhắc gỡ sau 24h!`
                    : `Đã thêm thiết bị cố định "${newEntryFormatted}" vào ${acc.tenIdol}!`,
                'success',
                2600
            );
        } catch (err) {
            loginDeviceModalState.saving = false;
            renderLoginDeviceModalBody();
            showToast(err.message || 'Không thể lưu thiết bị lên Google Sheet.', 'error', 2800);
        }
    }

    async function updateTempAlarmsAfterDeviceChange(acc, oldDevices, newDevices) {
        const deletedIds = loadDeletedTempAlarmIds();
        const now = Date.now();
        const todayVN = getTodayVN(now);
        const normSheet = normalizeAlarmSheetName(acc._sheet).toLowerCase();
        const normEmail = String(acc.email || '').trim().toLowerCase();
        const normAcc = removeVietnameseTones(acc.tenIdol || '');

        const isSameAccountAlarm = (a) => {
            if (!a) return false;
            const sameSheet = normalizeAlarmSheetName(a.sheetName).toLowerCase() === normSheet;
            if (!sameSheet) return false;
            const aEmail = String(a.email || '').trim().toLowerCase();
            return normEmail && aEmail
                ? aEmail === normEmail
                : removeVietnameseTones(a.account || '') === normAcc;
        };

        const markDeletedVariants = (sheetName, account, device, email, explicitId = '') => {
            [
                explicitId,
                buildTempAlarmId(sheetName, account, device, email),
                buildLegacyTempAlarmId(sheetName, account, device),
                buildTempAlarmDeviceKey(sheetName, account, device, email)
            ].forEach((k) => {
                if (k) deletedIds[k] = now;
            });
        };

        const clearDeletedVariants = (sheetName, account, device, email, explicitId = '') => {
            [
                explicitId,
                buildTempAlarmId(sheetName, account, device, email),
                buildLegacyTempAlarmId(sheetName, account, device),
                buildTempAlarmDeviceKey(sheetName, account, device, email)
            ].forEach((k) => {
                if (k) delete deletedIds[k];
            });
        };

        const oldTempDevices = (Array.isArray(oldDevices) ? oldDevices : []).filter(isTempDeviceText);
        const newTempDevices = (Array.isArray(newDevices) ? newDevices : []).filter(isTempDeviceText);

        // Đánh dấu xóa cho mọi thiết bị [TẠM] trước đó bị gỡ bỏ hoặc chuyển thành cố định (kể cả khi máy này chưa kịp có trong state.tempAlarms)
        oldTempDevices.forEach((oldDev) => {
            const oldClean = removeVietnameseTones(stripTempPrefix(oldDev));
            const stillKept = newTempDevices.some((nd) => removeVietnameseTones(stripTempPrefix(nd)) === oldClean);
            if (!stillKept) {
                markDeletedVariants(acc._sheet, acc.tenIdol, oldDev, acc.email);
            }
        });

        // Xóa alarm cũ của tài khoản này nếu thiết bị [TẠM] đó đã bị gỡ bỏ hoặc bỏ dấu [TẠM]
        const nextAlarms = state.tempAlarms.filter((a) => {
            if (!a || !a.id) return false;
            if (isSameAccountAlarm(a)) {
                const aClean = removeVietnameseTones(stripTempPrefix(a.device));
                const stillKept = newTempDevices.some((dev) => {
                    const id = buildTempAlarmId(acc._sheet, acc.tenIdol, dev, acc.email);
                    return a.id === id || (aClean && aClean === removeVietnameseTones(stripTempPrefix(dev)));
                });
                if (!stillKept) {
                    markDeletedVariants(a.sheetName || acc._sheet, a.account || acc.tenIdol, a.device, a.email || acc.email, a.id);
                    return false;
                }
            }
            return true;
        });

        // Thêm alarm cho thiết bị [TẠM] mới đánh dấu (hoặc làm mới nếu vừa chuyển từ cố định sang [TẠM] / trước đó bị đánh dấu preExisting sai)
        newTempDevices.forEach((dev) => {
            const id = buildTempAlarmId(acc._sheet, acc.tenIdol, dev, acc.email);
            const devCleanLow = removeVietnameseTones(stripTempPrefix(dev));
            clearDeletedVariants(acc._sheet, acc.tenIdol, dev, acc.email, id);
            const wasTempBefore = oldTempDevices.some((od) => removeVietnameseTones(stripTempPrefix(od)) === devCleanLow);
            const existed = findMatchingTempAlarm(nextAlarms, acc._sheet, acc.tenIdol, dev, acc.email);
            if (!existed) {
                nextAlarms.push({
                    id,
                    sheetName: acc._sheet,
                    account: acc.tenIdol,
                    email: acc.email,
                    tiktokId: acc.tiktokId,
                    device: dev,
                    addedAt: now,
                    dateAdded: todayVN,
                    preExisting: false
                });
            } else if (!wasTempBefore || existed.preExisting === true) {
                const idx = nextAlarms.indexOf(existed);
                if (idx >= 0) {
                    nextAlarms[idx] = {
                        ...existed,
                        id,
                        sheetName: acc._sheet,
                        account: acc.tenIdol,
                        email: acc.email,
                        tiktokId: acc.tiktokId,
                        device: dev,
                        addedAt: now,
                        dateAdded: todayVN,
                        preExisting: false
                    };
                }
            }
        });

        await saveTempAlarms(nextAlarms, {
            syncFirestore: true,
            deletedIds,
            mergeRemoteBeforeWrite: true,
            touchedAccountFilter: isSameAccountAlarm
        });
    }

    async function checkSingleAccountForward(acc) {
        if (!acc || !acc.email) return;
        touchActivity();
        showToast(`Đang kiểm tra Forward cho ${acc.email}...`, 'info', 1800);
        try {
            const res = await callProxy('checkEmailForwardStatus', { targetEmail: acc.email });
            const key = acc.email.toLowerCase();
            state.forwardCache[key] = {
                hasMail: Boolean(res && res.hasMail),
                code: (res && res.code) || '',
                subject: (res && res.subject) || '',
                checkedAt: Date.now()
            };
            persistForwardCache();
            if (res && res.hasMail) {
                showToast(`${acc.email}: ĐÃ kết nối Forward (${res.code || 'OK'})`, 'success');
            } else {
                showToast(`${acc.email}: Chưa thấy mail chuyển tiếp về tino.hohr@gmail.com`, 'warning', 3200);
            }
            renderAll();
        } catch (err) {
            showToast(err.message || 'Lỗi kiểm tra Forward Mail.', 'error');
        }
    }

    // =========================================================================
    // 18. FORWARD MAIL AUDIT DRAWER (QUÉT HÀNG LOẠT)
    // =========================================================================
    function openForwardDrawer() {
        touchActivity();
        openDrawer('forward');
        prepareForwardListFromScope();
        renderForwardDrawer();
    }

    function getForwardScopeAccounts() {
        const sc = state.forwardScan.scope;
        let list = [];
        if (sc === 'current') {
            list = state.activeSheet === 'ALL' ? state.accounts : state.accounts.filter((a) => a._sheet === state.activeSheet);
        } else if (sc === 'active') {
            list = state.accounts.filter((a) => ACTIVE_SHEET_NAMES.includes(a._sheet));
        } else {
            list = state.accounts;
        }
        return list.filter((a) => a.email && a.email.includes('@'));
    }

    function prepareForwardListFromScope() {
        const list = getForwardScopeAccounts();
        state.forwardScan.results = list.map((acc) => {
            const cached = getForwardStatus(acc.email);
            return {
                id: acc._id,
                email: acc.email,
                tenIdol: acc.tenIdol,
                team: acc.team,
                sheet: acc._sheet,
                checked: Boolean(cached),
                hasMail: Boolean(cached && cached.hasMail),
                code: (cached && cached.code) || ''
            };
        });
        state.forwardScan.total = state.forwardScan.results.length;
        state.forwardScan.completed = state.forwardScan.results.filter((r) => r.checked).length;
    }

    async function startForwardBatchScan() {
        if (state.forwardScan.running) return;
        touchActivity();
        prepareForwardListFromScope();
        const items = state.forwardScan.results;
        if (!items.length) {
            showToast('Không có tài khoản email nào trong phạm vi đã chọn.', 'warning');
            return;
        }

        state.forwardScan.running = true;
        state.forwardScan.stopFlag = false;
        state.forwardScan.completed = 0;
        addAuditLog('FORWARD_SCAN', `Quét Forward Mail (${items.length} email)`, `Phạm vi: ${state.forwardScan.scope}`);
        renderForwardDrawer();

        const queue = [...items];
        const concurrency = 4;

        async function worker() {
            while (queue.length > 0 && !state.forwardScan.stopFlag && vaultSessionToken) {
                const item = queue.shift();
                if (!item) break;
                try {
                    const res = await callProxy('checkEmailForwardStatus', { targetEmail: item.email });
                    item.checked = true;
                    item.hasMail = Boolean(res && res.hasMail);
                    item.code = (res && res.code) || '';
                    state.forwardCache[item.email.toLowerCase()] = {
                        hasMail: item.hasMail,
                        code: item.code,
                        checkedAt: Date.now()
                    };
                } catch (_) {
                    item.checked = true;
                    item.hasMail = false;
                }
                state.forwardScan.completed += 1;
                renderForwardDrawer();
            }
        }

        await Promise.all(Array.from({ length: Math.min(concurrency, items.length) }, worker));
        persistForwardCache();
        state.forwardScan.running = false;
        renderAll();
        renderForwardDrawer();
        showToast(
            state.forwardScan.stopFlag ? 'Đã dừng quét Forward Mail.' : `Hoàn tất kiểm tra ${state.forwardScan.completed} email.`,
            state.forwardScan.stopFlag ? 'warning' : 'success'
        );
    }

    function renderForwardDrawer() {
        const body = document.getElementById('forwardBody');
        if (!body) return;

        const fs = state.forwardScan;
        const total = fs.results.length;
        const hasMailCount = fs.results.filter((r) => r.hasMail).length;
        const noMailCount = total - hasMailCount;
        const pct = total > 0 ? Math.round((fs.completed / total) * 100) : 0;

        const q = removeVietnameseTones(fs.search);
        const visible = fs.results.filter((r) => {
            if (fs.filterTab === 'nomail' && r.hasMail) return false;
            if (fs.filterTab === 'hasmail' && !r.hasMail) return false;
            if (q && !removeVietnameseTones(`${r.tenIdol} ${r.email} ${r.team} ${r.sheet}`).includes(q)) return false;
            return true;
        });

        body.innerHTML = `
            <div class="insp-section">
                <div style="display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;">
                    <div class="segmented">
                        <button type="button" class="segmented-btn ${fs.scope === 'current' ? 'active' : ''}" data-fwd-scope="current">Bảng này</button>
                        <button type="button" class="segmented-btn ${fs.scope === 'active' ? 'active' : ''}" data-fwd-scope="active">5 bảng hoạt động</button>
                        <button type="button" class="segmented-btn ${fs.scope === 'all' ? 'active' : ''}" data-fwd-scope="all">Tất cả (gồm Retire)</button>
                    </div>
                    <div style="display:flex;gap:8px;">
                        ${
                            fs.running
                                ? `<button type="button" class="btn btn-sm btn-danger-soft" id="fwdStopBtn"><i class="fa-solid fa-stop"></i><span>Dừng quét</span></button>`
                                : `<button type="button" class="btn btn-sm btn-primary" id="fwdStartBtn"><i class="fa-solid fa-play"></i><span>Bắt đầu quét (${total})</span></button>`
                        }
                    </div>
                </div>
                ${
                    fs.running || fs.completed > 0
                        ? `
                    <div>
                        <div style="display:flex;justify-content:space-between;font-size:11.5px;margin-bottom:6px;color:var(--text-secondary);">
                            <span>${fs.running ? 'Đang kiểm tra hộp thư...' : 'Tiến độ kiểm tra'} (${fs.completed}/${total})</span>
                            <strong class="mono" style="color:var(--accent);">${pct}%</strong>
                        </div>
                        <div class="progress-track"><div class="progress-fill" style="width:${pct}%;"></div></div>
                    </div>
                `
                        : ''
                }
            </div>

            <div style="display:grid;grid-template-columns:repeat(3,1fr);gap:10px;">
                <div class="metric-tile" style="padding:11px 12px;">
                    <div><div class="metric-label">Tổng</div><div class="metric-value" style="font-size:18px;">${total}</div></div>
                </div>
                <div class="metric-tile" style="padding:11px 12px;">
                    <div><div class="metric-label" style="color:var(--accent);">Đã Forward</div><div class="metric-value" style="font-size:18px;color:var(--accent);">${hasMailCount}</div></div>
                </div>
                <div class="metric-tile" style="padding:11px 12px;">
                    <div><div class="metric-label" style="color:var(--danger);">Chưa có</div><div class="metric-value" style="font-size:18px;color:var(--danger);">${noMailCount}</div></div>
                </div>
            </div>

            <div style="display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;">
                <div class="segmented">
                    <button type="button" class="segmented-btn ${fs.filterTab === 'nomail' ? 'active' : ''}" data-fwd-tab="nomail">Chưa có (${noMailCount})</button>
                    <button type="button" class="segmented-btn ${fs.filterTab === 'hasmail' ? 'active' : ''}" data-fwd-tab="hasmail">Đã có (${hasMailCount})</button>
                    <button type="button" class="segmented-btn ${fs.filterTab === 'all' ? 'active' : ''}" data-fwd-tab="all">Tất cả (${total})</button>
                </div>
                <input type="text" id="fwdSearchInput" class="dev-text-input" style="max-width:210px;" value="${escapeHtml(fs.search)}" placeholder="Lọc Idol / Email...">
            </div>

            <div style="display:flex;flex-direction:column;gap:8px;">
                ${
                    visible.length
                        ? visible
                              .map(
                                  (r) => `
                        <div class="audit-item">
                            <div style="min-width:0;flex:1;">
                                <div style="display:flex;align-items:center;gap:6px;flex-wrap:wrap;">
                                    <strong>${escapeHtml(r.tenIdol)}</strong>
                                    <span class="pill-tag sheet-pill">${escapeHtml(r.sheet)}</span>
                                    <span class="pill-tag ${r.hasMail ? 'fwd-ok' : 'fwd-missing'}">${r.hasMail ? 'Đã Forward' : 'Chưa có mail'}</span>
                                </div>
                                <div class="mono" style="font-size:12px;color:var(--text-secondary);margin-top:4px;word-break:break-all;">${escapeHtml(r.email)}</div>
                            </div>
                            <button type="button" class="btn btn-icon btn-sm" data-fwd-recheck="${escapeHtml(r.email)}" title="Kiểm tra lại email này">
                                <i class="fa-solid fa-rotate"></i>
                            </button>
                        </div>
                    `
                              )
                              .join('')
                        : `<div style="text-align:center;padding:28px 12px;color:var(--text-muted);font-size:13px;">Không có mục nào trong danh sách lọc.</div>`
                }
            </div>
        `;

        body.querySelectorAll('[data-fwd-scope]').forEach((b) => {
            b.addEventListener('click', () => {
                if (state.forwardScan.running) return;
                state.forwardScan.scope = b.getAttribute('data-fwd-scope');
                prepareForwardListFromScope();
                renderForwardDrawer();
            });
        });
        body.querySelectorAll('[data-fwd-tab]').forEach((b) => {
            b.addEventListener('click', () => {
                state.forwardScan.filterTab = b.getAttribute('data-fwd-tab');
                renderForwardDrawer();
            });
        });
        document.getElementById('fwdStartBtn')?.addEventListener('click', startForwardBatchScan);
        document.getElementById('fwdStopBtn')?.addEventListener('click', () => {
            state.forwardScan.stopFlag = true;
        });
        const sInp = document.getElementById('fwdSearchInput');
        sInp?.addEventListener('input', (e) => {
            state.forwardScan.search = e.target.value;
            renderForwardDrawer();
            const again = document.getElementById('fwdSearchInput');
            if (again) {
                again.focus();
                again.setSelectionRange(again.value.length, again.value.length);
            }
        });
        body.querySelectorAll('[data-fwd-recheck]').forEach((btn) => {
            btn.addEventListener('click', async () => {
                const email = btn.getAttribute('data-fwd-recheck');
                const acc = state.accounts.find((a) => a.email.toLowerCase() === email.toLowerCase());
                if (acc) {
                    await checkSingleAccountForward(acc);
                    prepareForwardListFromScope();
                    renderForwardDrawer();
                }
            });
        });
    }

    // =========================================================================
    // 19. UTILITY DRAWER: QUÉT TRÙNG LẶP / THIẾT BỊ [TẠM] / NHẬT KÝ BẢO MẬT
    // =========================================================================
    function findAccountForTempAlarm(alarm) {
        if (!alarm || !state.accounts.length) return null;
        const alarmSheetNorm = normalizeAlarmSheetName(alarm.sheetName).toLowerCase();
        const alarmEmailLow = String(alarm.email || '').trim().toLowerCase();
        const alarmTiktokLow = String(alarm.tiktokId || '').trim().replace(/^@+/, '').toLowerCase();
        const alarmAccNorm = removeVietnameseTones(alarm.account || '');
        const alarmDevClean = removeVietnameseTones(stripTempPrefix(alarm.device));

        const inSheet = state.accounts.filter(
            (a) => normalizeAlarmSheetName(a._sheet).toLowerCase() === alarmSheetNorm
        );

        if (alarmEmailLow) {
            const hit = inSheet.find((a) => String(a.email || '').trim().toLowerCase() === alarmEmailLow);
            if (hit) return hit;
        }
        if (alarmTiktokLow) {
            const hit = inSheet.find(
                (a) => String(a.tiktokId || '').trim().replace(/^@+/, '').toLowerCase() === alarmTiktokLow
            );
            if (hit) return hit;
        }
        if (alarmAccNorm) {
            const hitExact = inSheet.find((a) => removeVietnameseTones(a.tenIdol || '') === alarmAccNorm);
            if (hitExact) return hitExact;
        }
        if (alarmDevClean) {
            const hitByDev = inSheet.find((a) =>
                (a._devices || []).some(
                    (d) => isTempDeviceText(d) && removeVietnameseTones(stripTempPrefix(d)) === alarmDevClean
                )
            );
            if (hitByDev) return hitByDev;
        }
        return null;
    }

    async function quickHandleTempAlarm(alarm, mode) {
        if (!alarm || quickHandlingAlarmId || state.isSavingDevices) return;
        const acc = findAccountForTempAlarm(alarm);
        if (!acc) {
            showToast('Không tìm thấy tài khoản tương ứng để cập nhật.', 'warning');
            return;
        }
        touchActivity();
        quickHandlingAlarmId = alarm.id;
        renderUtilityDrawer();

        const targetNormClean = removeVietnameseTones(stripTempPrefix(replaceAppleHardwareIdsInText(alarm.device)));
        const targetRawClean = removeVietnameseTones(stripTempPrefix(alarm.device));
        const targetParsed = splitDeviceRoleAndName(replaceAppleHardwareIdsInText(alarm.device));
        const targetRoleNorm = removeVietnameseTones(targetParsed.role);

        const oldDevices = [...(acc._devices || [])];
        const tempDevicesInAcc = oldDevices.filter(isTempDeviceText);
        const nextDevicesRaw = [];
        let matched = false;

        oldDevices.forEach((raw) => {
            if (!isTempDeviceText(raw)) {
                nextDevicesRaw.push(raw);
                return;
            }
            const rawNormClean = removeVietnameseTones(stripTempPrefix(replaceAppleHardwareIdsInText(raw)));
            const rawParsed = splitDeviceRoleAndName(replaceAppleHardwareIdsInText(raw));
            const rawRoleNorm = removeVietnameseTones(rawParsed.role);
            const isTarget =
                rawNormClean === targetNormClean ||
                rawNormClean === targetRawClean ||
                normalizeDeviceText(raw).toLowerCase() === normalizeDeviceText(alarm.device).toLowerCase() ||
                (targetRoleNorm && rawRoleNorm === targetRoleNorm && tempDevicesInAcc.length === 1) ||
                (!matched && tempDevicesInAcc.length === 1 && (rawNormClean.includes(targetRawClean) || targetNormClean.includes(rawNormClean)));
            if (!isTarget) {
                nextDevicesRaw.push(raw);
                return;
            }
            matched = true;
            if (mode === 'permanent') {
                const permStr = formatDeviceEntry({ role: rawParsed.role, device: rawParsed.device, isTemp: false });
                if (permStr) nextDevicesRaw.push(permStr);
            }
            // mode === 'remove' -> loại bỏ khỏi danh sách
        });

        if (!matched && tempDevicesInAcc.length > 0) {
            quickHandlingAlarmId = '';
            renderUtilityDrawer();
            showToast('Không khớp chính xác tên thiết bị [TẠM] trên dòng này — hãy bấm "Xử lý" để gỡ trực tiếp.', 'warning', 3200);
            return;
        }

        const nextDevices = deduplicateFormattedDevices(nextDevicesRaw);
        const newDeviceString = nextDevices.join(', ');

        try {
            if (matched) {
                const saveRes = await callProxy('updateDeviceToMasterSheet', {
                    targetEmail: acc.email,
                    targetTiktok: acc.tiktokId,
                    targetName: acc.tenIdol,
                    newDeviceString,
                    sheetName: acc._sheet
                });
                if (!saveRes || saveRes.success !== true) {
                    throw new Error('Google Sheet chưa xác nhận đã cập nhật thiết bị. Vui lòng thử lại.');
                }
            }

            const savedAt = Date.now();
            acc.thietBiIdol = newDeviceString;
            acc.thietBiTroLi = '';
            acc._devices = nextDevices;
            acc._hasTemp = nextDevices.some((d) => isTempDeviceText(d));
            acc._deviceUpdatedAt = savedAt;
            acc._search = removeVietnameseTones(
                [acc._sheet, acc.team, acc.tenIdol, acc.tiktokId, acc.email, acc.daiLi, nextDevices.join(' ')].join(' ')
            );

            if (state.inspectedId === acc._id) {
                state.inspectedDraftDevices = nextDevices.map((d) => splitDeviceRoleAndName(d));
                state.inspectedOriginalDevicesStr = newDeviceString;
            }

            rebuildLearnedStaffDeviceMap();

            callProxy('logDeviceAction', {
                account: `${acc.tenIdol} (${acc.email || acc.tiktokId})`,
                actionType: mode === 'permanent' ? 'Chuyển thiết bị [TẠM] thành cố định' : 'Gỡ thiết bị [TẠM] quá hạn',
                device: stripTempPrefix(alarm.device)
            }).catch(() => {});

            await Promise.race([
                Promise.all([
                    pushAccountDevicePatchToFirestore(acc, nextDevices, savedAt),
                    updateTempAlarmsAfterDeviceChange(acc, oldDevices, nextDevices)
                ]),
                new Promise((r) => setTimeout(r, 2500))
            ]);
            persistCurrentStateToEncryptedCache();

            addAuditLog(
                'UPDATE_DEVICE',
                mode === 'permanent'
                    ? `Chuyển cố định cho ${acc.tenIdol}`
                    : `Gỡ thiết bị [TẠM] cho ${acc.tenIdol}`,
                stripTempPrefix(alarm.device)
            );
            showToast(
                mode === 'permanent'
                    ? `Đã chuyển "${stripTempPrefix(alarm.device)}" thành cố định & đồng bộ!`
                    : `Đã gỡ "${stripTempPrefix(alarm.device)}" khỏi ${acc.tenIdol} & đồng bộ!`,
                'success',
                2200
            );
        } catch (err) {
            showToast(err.message || 'Không thể cập nhật thiết bị lên Google Sheet.', 'error', 2800);
        } finally {
            quickHandlingAlarmId = '';
            renderAll();
        }
    }

    function openUtilityDrawer(mode) {
        touchActivity();
        state.utilityMode = mode;
        openDrawer('utility');
        renderUtilityDrawer();
    }

    function renderUtilityDrawer() {
        const titleEl = document.getElementById('utilityTitle');
        const subEl = document.getElementById('utilitySubtitle');
        const body = document.getElementById('utilityBody');
        const footerLeft = document.getElementById('utilityFooterLeft');
        if (!body) return;
        if (footerLeft) footerLeft.innerHTML = '';

        if (state.utilityMode === 'duplicates') {
            if (titleEl) titleEl.textContent = 'Quét Trùng Lặp Dữ Liệu';
            if (subEl) subEl.textContent = 'Kiểm tra trùng Email & TikTok ID xuyên suốt 6 bảng';

            const emailMap = new Map();
            const tiktokMap = new Map();
            state.accounts.forEach((acc) => {
                if (acc.email) {
                    const k = acc.email.toLowerCase();
                    if (!emailMap.has(k)) emailMap.set(k, []);
                    emailMap.get(k).push(acc);
                }
                if (acc.tiktokId) {
                    const k = acc.tiktokId.replace(/^@/, '').toLowerCase();
                    if (k) {
                        if (!tiktokMap.has(k)) tiktokMap.set(k, []);
                        tiktokMap.get(k).push(acc);
                    }
                }
            });

            const dupEmails = Array.from(emailMap.entries()).filter(([, arr]) => arr.length > 1);
            const dupTiktoks = Array.from(tiktokMap.entries()).filter(([, arr]) => arr.length > 1);

            if (!dupEmails.length && !dupTiktoks.length) {
                body.innerHTML = `
                    <div class="empty-state">
                        <div class="empty-state-icon" style="color:var(--accent);background:var(--accent-soft);border-color:var(--accent-border);">
                            <i class="fa-solid fa-circle-check"></i>
                        </div>
                        <div style="font-size:15px;font-weight:800;margin-bottom:5px;">Dữ liệu sạch 100%</div>
                        <div style="font-size:13px;color:var(--text-secondary);">Không phát hiện Email hoặc TikTok ID nào bị trùng lặp trên toàn bộ ${state.accounts.length} tài khoản.</div>
                    </div>
                `;
                return;
            }

            const renderDupGroup = (label, groups) =>
                groups
                    .map(
                        ([key, arr]) => `
                <div class="insp-section" style="gap:8px;">
                    <div style="display:flex;align-items:center;justify-content:space-between;">
                        <strong class="mono" style="font-size:13px;color:var(--warning);">${escapeHtml(key)}</strong>
                        <span class="pill-tag temp-tag">${label} • ${arr.length} lần</span>
                    </div>
                    ${arr
                        .map(
                            (a) => `
                        <div class="audit-item" style="cursor:pointer;" data-open-acc="${escapeHtml(a._id)}">
                            <div>
                                <strong>${escapeHtml(a.tenIdol)}</strong>
                                <span class="pill-tag sheet-pill" style="margin-left:6px;">${escapeHtml(a._sheet)}</span>
                                <div style="font-size:11.5px;color:var(--text-muted);margin-top:2px;">Team: ${escapeHtml(a.team)}</div>
                            </div>
                            <span style="font-size:11.5px;color:var(--accent);font-weight:700;">Mở →</span>
                        </div>
                    `
                        )
                        .join('')}
                </div>
            `
                    )
                    .join('');

            body.innerHTML = renderDupGroup('Trùng Email', dupEmails) + renderDupGroup('Trùng TikTok ID', dupTiktoks);
            body.querySelectorAll('[data-open-acc]').forEach((el) => {
                el.addEventListener('click', () => openInspector(el.getAttribute('data-open-acc')));
            });
            return;
        }

        if (state.utilityMode === 'alarms') {
            if (titleEl) titleEl.textContent = 'Thiết Bị [TẠM] Đang Theo Dõi';
            if (subEl) subEl.textContent = 'Cảnh báo khi thiết bị mượn tạm qua ngày mới (giờ VN) hoặc quá 24 giờ — đồng bộ realtime PC ↔ Điện thoại';

            const alarms = [...state.tempAlarms].sort((a, b) => {
                const ovDiff = Number(isAlarmOverdue(b)) - Number(isAlarmOverdue(a));
                if (ovDiff !== 0) return ovDiff;
                return (Number(a.addedAt) || 0) - (Number(b.addedAt) || 0);
            });
            if (!alarms.length) {
                body.innerHTML = `
                    <div class="empty-state">
                        <div class="empty-state-icon" style="color:var(--accent);background:var(--accent-soft);border-color:var(--accent-border);">
                            <i class="fa-solid fa-shield-check"></i>
                        </div>
                        <div style="font-size:15px;font-weight:800;margin-bottom:5px;">Không có thiết bị [TẠM] nào</div>
                        <div style="font-size:13px;color:var(--text-secondary);">Mọi tài khoản hiện đều đăng nhập trên thiết bị cố định.</div>
                    </div>
                `;
                return;
            }

            const nowMs = Date.now();
            const todayVN = getTodayVN(nowMs);
            body.innerHTML = alarms
                .map((alarm) => {
                    const overdue = isAlarmOverdue(alarm, nowMs, todayVN);
                    const acc = findAccountForTempAlarm(alarm);
                    const isBusy = quickHandlingAlarmId === alarm.id;

                    let statusText = '';
                    if (alarm.preExisting === true) {
                        statusText = 'Quá hạn (Tồn đọng)';
                    } else if (typeof alarm.addedAt === 'number' && Number.isFinite(alarm.addedAt)) {
                        const hours = Math.max(0, Math.floor((nowMs - alarm.addedAt) / 3600000));
                        if (overdue) {
                            statusText = hours >= 24 ? `Quá hạn (${hours}h)` : 'Quá hạn (Qua ngày)';
                        } else {
                            statusText = hours < 1 ? 'Mới gắn (<1h)' : `Đang theo dõi (${hours}h)`;
                        }
                    } else {
                        statusText = overdue ? 'Quá hạn' : 'Đang theo dõi';
                    }

                    const addedTimeStr =
                        typeof alarm.addedAt === 'number' && alarm.addedAt > 0
                            ? `Gắn ${formatDateTimeVN(alarm.addedAt)}`
                            : alarm.dateAdded
                              ? `Ngày ${alarm.dateAdded}`
                              : '';

                    return `
                        <div class="audit-item alarm-card-item" style="border-color:${overdue ? 'var(--danger-border)' : 'var(--warning-border)'};">
                            <div style="min-width:0;flex:1;">
                                <div style="display:flex;align-items:center;gap:6px;flex-wrap:wrap;">
                                    <strong>${escapeHtml(alarm.account || alarm.email)}</strong>
                                    <span class="pill-tag sheet-pill">${escapeHtml(alarm.sheetName)}</span>
                                    <span class="pill-tag ${overdue ? 'overdue-tag' : 'temp-tag'}">${escapeHtml(statusText)}</span>
                                </div>
                                <div class="mono" style="font-size:12px;color:var(--text-secondary);margin-top:4px;word-break:break-word;">${escapeHtml(alarm.device)}</div>
                                ${addedTimeStr ? `<div style="font-size:11px;color:var(--text-muted);margin-top:3px;">${escapeHtml(addedTimeStr)}</div>` : ''}
                            </div>
                            ${
                                acc
                                    ? `<div class="alarm-card-actions">
                                           <button type="button" class="btn btn-sm" data-alarm-quick="permanent" data-alarm-id="${escapeHtml(alarm.id)}" ${isBusy ? 'disabled' : ''} title="Bỏ cờ [TẠM] và giữ làm thiết bị cố định">
                                               <i class="fa-solid ${isBusy ? 'fa-spinner fa-spin' : 'fa-check'}" style="font-size:10px;"></i>
                                               <span>Cố định</span>
                                           </button>
                                           <button type="button" class="btn btn-sm btn-danger-soft" data-alarm-quick="remove" data-alarm-id="${escapeHtml(alarm.id)}" ${isBusy ? 'disabled' : ''} title="Gỡ thiết bị [TẠM] này khỏi tài khoản & Google Sheet">
                                               <i class="fa-solid ${isBusy ? 'fa-spinner fa-spin' : 'fa-trash-can'}" style="font-size:10px;"></i>
                                               <span>Gỡ máy</span>
                                           </button>
                                           <button type="button" class="btn btn-sm" data-open-acc="${escapeHtml(acc._id)}" ${isBusy ? 'disabled' : ''} title="Mở chi tiết tài khoản">
                                               <span>Xử lý</span>
                                           </button>
                                       </div>`
                                    : ''
                            }
                        </div>
                    `;
                })
                .join('');

            body.querySelectorAll('[data-open-acc]').forEach((b) => {
                b.addEventListener('click', () => openInspector(b.getAttribute('data-open-acc')));
            });
            body.querySelectorAll('[data-alarm-quick]').forEach((b) => {
                b.addEventListener('click', () => {
                    const mode = b.getAttribute('data-alarm-quick');
                    const alarmId = b.getAttribute('data-alarm-id');
                    const alarm = state.tempAlarms.find((a) => a && a.id === alarmId);
                    if (alarm) quickHandleTempAlarm(alarm, mode);
                });
            });
            return;
        }

        // Security & Audit Log Mode
        if (titleEl) titleEl.textContent = 'Cài Đặt Bảo Mật & Nhật Ký';
        if (subEl) subEl.textContent = 'Kiểm soát mở khóa nhanh 1 chạm, phiên làm việc và lịch sử thao tác';

        const passkeyStored = loadStoredPasskeyDevice();
        const stealthStored = loadStoredStealthDevice();
        const bioSupported = isBiometricSupported();

        body.innerHTML = `
            <div class="insp-section">
                <div class="insp-section-title"><i class="fa-solid fa-fingerprint" style="color:var(--accent);"></i>Mở khóa nhanh 1 chạm (Riêng thiết bị này)</div>

                <div style="display:flex;align-items:center;justify-content:space-between;gap:12px;">
                    <div>
                        <div style="font-size:13px;font-weight:700;">Face ID / Touch ID (iPhone &amp; Mac)</div>
                        <div style="font-size:11.5px;color:var(--text-muted);">${
                            bioSupported
                                ? passkeyStored
                                    ? 'Đã kích hoạt trên thiết bị này (khóa ký bởi server, hiệu lực 30 ngày)'
                                    : 'Mở kho trực tiếp bằng Face ID không cần gõ mật mã'
                                : 'Trình duyệt/kết nối hiện tại không hỗ trợ WebAuthn sinh trắc học'
                        }</div>
                    </div>
                    <button type="button" class="btn btn-sm ${passkeyStored ? 'btn-danger-soft' : 'btn-primary'}" id="secTogglePasskeyBtn" ${!bioSupported && !passkeyStored ? 'disabled' : ''}>
                        ${passkeyStored ? 'Tắt Face ID' : 'Bật Face ID'}
                    </button>
                </div>

                <div style="display:flex;align-items:center;justify-content:space-between;gap:12px;padding-top:10px;border-top:1px solid var(--border-subtle);">
                    <div>
                        <div style="font-size:13px;font-weight:700;">Mở nhanh 1 chạm bí mật (Góc màn hình PC)</div>
                        <div style="font-size:11.5px;color:var(--text-muted);">${
                            stealthStored
                                ? 'Đang bật — gõ ký tự mờ ngẫu nhiên ở 1 trong 4 góc màn hình khóa để vào ngay'
                                : 'Hiện 1 ký tự mờ ngẫu nhiên ở 4 góc (chỉ hoạt động trên đúng máy này, máy lạ không thấy)'
                        }</div>
                    </div>
                    <button type="button" class="btn btn-sm ${stealthStored ? 'btn-danger-soft' : 'btn-primary'}" id="secToggleStealthBtn">
                        ${stealthStored ? 'Tắt 1 chạm' : 'Bật 1 chạm'}
                    </button>
                </div>
            </div>

            <div class="insp-section">
                <div class="insp-section-title"><i class="fa-solid fa-sliders" style="color:var(--accent);"></i>Chính sách bảo mật phiên</div>

                <div style="display:flex;align-items:center;justify-content:space-between;gap:12px;">
                    <div>
                        <div style="font-size:13px;font-weight:700;">Tự động khóa khi không thao tác</div>
                        <div style="font-size:11.5px;color:var(--text-muted);">Mặc định 5 phút — tự khóa kể cả khi chuyển app/tab quá hạn</div>
                    </div>
                    <button type="button" class="cd-trigger" id="secAutoLockBtn">
                        <span class="cd-trigger-label">${state.settings.autoLockMin} phút</span>
                        <i class="fa-solid fa-chevron-down cd-trigger-chevron"></i>
                    </button>
                </div>

                <div style="display:flex;align-items:center;justify-content:space-between;gap:12px;padding-top:10px;border-top:1px solid var(--border-subtle);">
                    <div>
                        <div style="font-size:13px;font-weight:700;">Tự động xóa Clipboard sau 30 giây</div>
                        <div style="font-size:11.5px;color:var(--text-muted);">Áp dụng khi sao chép mật khẩu, Key 2FA và mã OTP</div>
                    </div>
                    <button type="button" class="btn btn-sm ${state.settings.autoClearClipboard ? 'btn-primary' : ''}" id="secToggleClipBtn">
                        ${state.settings.autoClearClipboard ? 'Đang bật' : 'Đang tắt'}
                    </button>
                </div>
            </div>

            <div class="insp-section">
                <div class="insp-section-head">
                    <span class="insp-section-title"><i class="fa-solid fa-clock-rotate-left" style="color:var(--info);"></i>Nhật ký truy cập phiên này (${state.auditLogs.length})</span>
                </div>
                <div style="display:flex;flex-direction:column;gap:7px;">
                    ${
                        state.auditLogs.length
                            ? state.auditLogs
                                  .slice(0, 40)
                                  .map(
                                      (l) => `
                            <div class="audit-item">
                                <div style="min-width:0;flex:1;">
                                    <div style="font-weight:700;">${escapeHtml(l.title)}</div>
                                    ${l.detail ? `<div style="font-size:11.5px;color:var(--text-muted);margin-top:2px;">${escapeHtml(l.detail)}</div>` : ''}
                                </div>
                                <span class="mono" style="font-size:11px;color:var(--text-muted);flex-shrink:0;">${formatClockTime(l.time)}</span>
                            </div>
                        `
                                  )
                                  .join('')
                            : `<div style="font-size:12.5px;color:var(--text-muted);text-align:center;padding:14px;">Chưa có thao tác nào được ghi nhận.</div>`
                    }
                </div>
            </div>
        `;

        document.getElementById('secTogglePasskeyBtn')?.addEventListener('click', () => {
            if (loadStoredPasskeyDevice()) disablePasskeyBiometric();
            else enrollPasskeyBiometric();
        });

        document.getElementById('secToggleStealthBtn')?.addEventListener('click', () => {
            if (loadStoredStealthDevice()) disableStealthOneTapDevice();
            else enableStealthOneTapDevice();
        });

        document.getElementById('secAutoLockBtn')?.addEventListener('click', (e) => {
            openCustomDropdown({
                triggerEl: e.currentTarget,
                title: 'Thời gian tự khóa phiên',
                options: [
                    { value: '3', label: '3 phút (Bảo mật cao)', dot: '#10b981' },
                    { value: '5', label: '5 phút (Khuyến nghị)', dot: '#0ea5e9' },
                    { value: '10', label: '10 phút', dot: '#f59e0b' },
                    { value: '15', label: '15 phút', dot: '#64748b' }
                ],
                selectedValue: String(state.settings.autoLockMin),
                onSelect: (val) => {
                    state.settings.autoLockMin = Number(val) || 5;
                    saveSettings();
                    touchActivity();
                    renderUtilityDrawer();
                    showToast(`Đã đặt tự khóa sau ${state.settings.autoLockMin} phút.`, 'success', 2000);
                }
            });
        });

        document.getElementById('secToggleClipBtn')?.addEventListener('click', () => {
            state.settings.autoClearClipboard = !state.settings.autoClearClipboard;
            saveSettings();
            renderUtilityDrawer();
        });
    }

    // =========================================================================
    // 20. COMMAND PALETTE (CTRL/CMD + K) — TÌM NHANH XUYÊN 6 BẢNG & COPY OTP
    // =========================================================================
    function openCommandPalette() {
        if (!vaultSessionToken) return;
        touchActivity();
        state.cmdPaletteOpen = true;
        state.cmdActiveIndex = 0;
        const backdrop = document.getElementById('cmdBackdrop');
        const input = document.getElementById('cmdInput');
        if (backdrop) backdrop.classList.remove('hidden');
        syncBodyScrollLock();
        if (input) {
            input.value = state.searchQuery || '';
            setTimeout(() => {
                input.focus();
                input.select();
            }, 30);
        }
        renderCommandResults();
    }

    function closeCommandPalette() {
        state.cmdPaletteOpen = false;
        document.getElementById('cmdBackdrop')?.classList.add('hidden');
        syncBodyScrollLock();
    }

    function getCommandMatches() {
        const input = document.getElementById('cmdInput');
        const q = removeVietnameseTones(input ? input.value : '');
        const list = q ? state.accounts.filter((a) => a._search.includes(q)) : state.accounts;
        return list.slice(0, 18);
    }

    function renderCommandResults() {
        const container = document.getElementById('cmdResults');
        const stats = document.getElementById('cmdStats');
        if (!container) return;

        const matches = getCommandMatches();
        if (stats) stats.textContent = `${matches.length} kết quả`;
        if (state.cmdActiveIndex >= matches.length) state.cmdActiveIndex = 0;

        if (!matches.length) {
            container.innerHTML = `<div style="padding:26px;text-align:center;color:var(--text-muted);font-size:13px;">Không tìm thấy tài khoản nào trên cả 6 bảng.</div>`;
            return;
        }

        container.innerHTML = matches
            .map((acc, idx) => {
                const code = acc._has2fa ? TotpEngine.generate(acc.key2fa, 0) : null;
                return `
                    <div class="cmd-item ${idx === state.cmdActiveIndex ? 'active' : ''}" data-cmd-id="${escapeHtml(acc._id)}">
                        <div style="min-width:0;flex:1;">
                            <div style="display:flex;align-items:center;gap:7px;">
                                <strong style="font-size:13.5px;">${escapeHtml(acc.tenIdol)}</strong>
                                <span class="pill-tag sheet-pill">${escapeHtml(acc._sheet)}</span>
                                <span class="pill-tag">${escapeHtml(acc.team)}</span>
                            </div>
                            <div class="mono" style="font-size:11.5px;color:var(--text-muted);margin-top:3px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;">
                                ${escapeHtml(acc.email || acc.tiktokId || '—')}
                            </div>
                        </div>
                        <div style="display:flex;align-items:center;gap:6px;flex-shrink:0;">
                            ${
                                code
                                    ? `<button type="button" class="btn btn-sm" data-cmd-copy-otp="${escapeHtml(acc._id)}" title="Copy ngay mã 2FA (không hiện số ra màn hình)">
                                            <i class="fa-solid fa-shield-halved" style="color:var(--accent);font-size:12px;"></i>
                                            <span style="font-weight:700;">Copy 2FA</span>
                                            <i class="fa-regular fa-copy" style="font-size:11px;"></i>
                                       </button>`
                                    : ''
                            }
                        </div>
                    </div>
                `;
            })
            .join('');

        container.querySelectorAll('.cmd-item').forEach((item) => {
            item.addEventListener('click', (e) => {
                const otpBtn = e.target.closest('[data-cmd-copy-otp]');
                if (otpBtn) {
                    e.stopPropagation();
                    const acc = state.accounts.find((a) => a._id === otpBtn.getAttribute('data-cmd-copy-otp'));
                    if (acc && acc._has2fa) {
                        const c = TotpEngine.generate(acc.key2fa, 0);
                        if (c) copySensitive(c, `Mã 2FA (${acc.tenIdol})`, true);
                    }
                    return;
                }
                const id = item.getAttribute('data-cmd-id');
                closeCommandPalette();
                if (id) openInspector(id);
            });
        });
    }

    // =========================================================================
    // 21. BATCH BAR, THEME & SIDEBAR (DESKTOP COLLAPSE / MOBILE DRAWER)
    // =========================================================================
    function updateBatchBar() {
        const bar = document.getElementById('batchBar');
        const countEl = document.getElementById('batchCountText');
        const count = state.selectedIds.size;
        if (countEl) countEl.textContent = String(count);
        if (bar) bar.classList.toggle('visible', count > 0);
    }

    function applyTheme(theme) {
        const isDark = theme !== 'light';
        document.documentElement.classList.toggle('dark', isDark);
        document.querySelector('meta[name="theme-color"]')?.setAttribute('content', isDark ? '#090d12' : '#f3f5f8');
        try {
            localStorage.setItem('ps_theme', isDark ? 'dark' : 'light');
            localStorage.setItem('theme', isDark ? 'dark' : 'light');
        } catch (_) {}

        const faName = isDark ? 'fa-sun' : 'fa-moon';
        updateSvgIconById('themeToggleIcon', faName);
        const authThemeBtn = document.getElementById('authThemeBtn');
        if (authThemeBtn) {
            authThemeBtn.innerHTML = `<i class="fa-solid ${faName}"></i>`;
            hydrateSvgIcons(authThemeBtn);
        }
    }

    function toggleTheme() {
        const isDark = document.documentElement.classList.contains('dark');
        applyTheme(isDark ? 'light' : 'dark');
    }

    function toggleSidebar() {
        if (window.innerWidth > 1120) {
            // Trên Desktop: thu gọn / mở rộng Sidebar trái mượt mà, không hiện lớp phủ mờ
            closeMobileSidebar();
            document.body.classList.toggle('sidebar-collapsed');
            return;
        }
        // Trên Mobile / Tablet: mở hoặc đóng ngăn Sidebar trượt
        const sb = document.getElementById('vaultSidebar');
        if (sb && sb.classList.contains('mobile-open')) {
            closeMobileSidebar();
        } else {
            openMobileSidebar();
        }
    }

    function openMobileSidebar() {
        if (window.innerWidth > 1120) return;
        document.getElementById('vaultSidebar')?.classList.add('mobile-open');
        document.getElementById('sidebarBackdrop')?.classList.add('open');
        syncBodyScrollLock();
    }

    function closeMobileSidebar() {
        document.getElementById('vaultSidebar')?.classList.remove('mobile-open');
        document.getElementById('sidebarBackdrop')?.classList.remove('open');
        syncBodyScrollLock();
    }

    function resetAllFilters() {
        state.searchQuery = '';
        state.filters = { team: 'all', twofa: 'all', forward: 'all', holder: 'all', sort: 'default' };
        const sInp = document.getElementById('globalSearchInput');
        if (sInp) sInp.value = '';
        document.getElementById('clearGlobalSearchBtn')?.classList.add('hidden');
        renderAll();
    }

    function setViewMode(mode) {
        state.settings.viewMode = mode === 'cards' ? 'cards' : 'table';
        saveSettings();
        document.getElementById('viewTableBtn')?.classList.toggle('active', state.settings.viewMode === 'table');
        document.getElementById('viewCardsBtn')?.classList.toggle('active', state.settings.viewMode === 'cards');
        renderDataRegion();
    }

    // =========================================================================
    // 22. KHỞI TẠO SỰ KIỆN & PHÍM TẮT TOÀN CỤC
    // =========================================================================
    function bindGlobalEvents() {
        // Auth form & Trusted 1-Tap Unlock
        document.getElementById('authForm')?.addEventListener('submit', handleAuthSubmit);
        document.getElementById('authThemeBtn')?.addEventListener('click', toggleTheme);
        document.getElementById('faceIdUnlockBtn')?.addEventListener('click', unlockWithPasskeyBiometric);
        document.getElementById('authFallbackPassBtn')?.addEventListener('click', () => {
            forceShowPasswordFallback = true;
            hideAuthError();
            refreshTrustedUnlockControls();
            document.getElementById('authPassInput')?.focus();
        });
        document.getElementById('authEyeBtn')?.addEventListener('click', () => {
            const inp = document.getElementById('authPassInput');
            const eyeBtn = document.getElementById('authEyeBtn');
            if (!inp) return;
            const show = inp.type === 'password';
            inp.type = show ? 'text' : 'password';
            if (eyeBtn) {
                eyeBtn.innerHTML = `<i class="fa-regular ${show ? 'fa-eye-slash' : 'fa-eye'}"></i>`;
                hydrateSvgIcons(eyeBtn);
            }
        });

        // Đưa ra Màn hình chính iPhone (.mobileconfig)
        const isStandalonePwa =
            window.navigator.standalone === true ||
            Boolean(window.matchMedia && window.matchMedia('(display-mode: standalone)').matches);
        const mobileInstallBtn = document.getElementById('mobileIphoneInstallBtn');
        if (mobileInstallBtn && isStandalonePwa) {
            mobileInstallBtn.classList.add('is-standalone');
        }
        document.getElementById('navIphoneInstallBtn')?.addEventListener('click', openIphoneInstallModal);
        mobileInstallBtn?.addEventListener('click', openIphoneInstallModal);
        document.getElementById('closeIphoneInstallModalBtn')?.addEventListener('click', closeIphoneInstallModal);
        document.getElementById('iphoneInstallDoneBtn')?.addEventListener('click', closeIphoneInstallModal);
        document.getElementById('iphoneInstallBackdrop')?.addEventListener('click', (e) => {
            if (e.target === e.currentTarget) closeIphoneInstallModal();
        });

        // Topbar & Sidebar
        document.getElementById('toggleSidebarBtn')?.addEventListener('click', toggleSidebar);
        document.getElementById('closeSidebarMobileBtn')?.addEventListener('click', closeMobileSidebar);
        document.getElementById('sidebarBackdrop')?.addEventListener('click', closeMobileSidebar);
        window.addEventListener('resize', () => {
            if (window.innerWidth > 1120) closeMobileSidebar();
            syncBodyScrollLock();
        });

        const globalSearch = document.getElementById('globalSearchInput');
        const clearSearchBtn = document.getElementById('clearGlobalSearchBtn');
        globalSearch?.addEventListener('input', (e) => {
            touchActivity();
            state.searchQuery = e.target.value;
            clearSearchBtn?.classList.toggle('hidden', !state.searchQuery);
            renderFilterButtons();
            renderDataRegion();
        });
        clearSearchBtn?.addEventListener('click', () => {
            state.searchQuery = '';
            if (globalSearch) globalSearch.value = '';
            clearSearchBtn.classList.add('hidden');
            renderFilterButtons();
            renderDataRegion();
        });

        document.getElementById('openCmdPaletteBtn')?.addEventListener('click', openCommandPalette);
        document.getElementById('viewTableBtn')?.addEventListener('click', () => setViewMode('table'));
        document.getElementById('viewCardsBtn')?.addEventListener('click', () => setViewMode('cards'));
        document.getElementById('refreshAllBtn')?.addEventListener('click', () => {
            Promise.all([
                syncDevicePatchesFromFirestore(),
                syncTempAlarmsFromFirestore(true),
                syncTiktokOverridesFromFirestore(),
                syncLoginDeviceHistoryFromFirestore()
            ])
                .catch(() => {})
                .finally(() => {
                    if (vaultSessionToken) bootstrapVaultData(false);
                });
        });
        document.getElementById('themeToggleBtn')?.addEventListener('click', toggleTheme);
        document.getElementById('lockNowBtn')?.addEventListener('click', () => lockVault('Đã khóa thủ công.'));
        document.getElementById('clearClipboardNowBtn')?.addEventListener('click', () => clearClipboardNow(false));

        // Sidebar tools & Metric tiles
        document.getElementById('navForwardAuditBtn')?.addEventListener('click', () => {
            closeMobileSidebar();
            openForwardDrawer();
        });
        document.getElementById('metricForwardTile')?.addEventListener('click', openForwardDrawer);

        document.getElementById('navDuplicateScanBtn')?.addEventListener('click', () => {
            closeMobileSidebar();
            openUtilityDrawer('duplicates');
        });
        document.getElementById('navTempAlarmsBtn')?.addEventListener('click', () => {
            closeMobileSidebar();
            openUtilityDrawer('alarms');
        });
        document.getElementById('metricTempTile')?.addEventListener('click', () => openUtilityDrawer('alarms'));
        document.getElementById('urgentBannerActionBtn')?.addEventListener('click', () => openUtilityDrawer('alarms'));
        document.getElementById('navSecurityAuditBtn')?.addEventListener('click', () => {
            closeMobileSidebar();
            openUtilityDrawer('security');
        });

        document.getElementById('metric2FATile')?.addEventListener('click', () => {
            state.filters.twofa = state.filters.twofa === 'no_2fa' ? 'all' : 'no_2fa';
            renderFilterButtons();
            renderDataRegion();
        });

        // Filter Custom Dropdown Triggers
        document.querySelectorAll('[data-dropdown]').forEach((btn) => {
            btn.addEventListener('click', () => openFilterDropdown(btn.getAttribute('data-dropdown'), btn));
        });
        document.getElementById('resetFiltersBtn')?.addEventListener('click', resetAllFilters);
        document.getElementById('cdBackdrop')?.addEventListener('click', closeDropdown);

        // Drawers Close / Save & Done
        document.getElementById('drawerBackdrop')?.addEventListener('click', () => closeAllDrawers());
        document.getElementById('closeInspectorBtn')?.addEventListener('click', () => closeAllDrawers());
        document.getElementById('inspCloseFooterBtn')?.addEventListener('click', handleInspectorFooterDone);
        document.getElementById('closeForwardBtn')?.addEventListener('click', () => closeAllDrawers());
        document.getElementById('fwdCloseFooterBtn')?.addEventListener('click', () => closeAllDrawers());
        document.getElementById('closeUtilityBtn')?.addEventListener('click', () => closeAllDrawers());
        document.getElementById('utilityCloseFooterBtn')?.addEventListener('click', () => closeAllDrawers());

        // Inspector Footer: Thêm máy & Copy gói đăng nhập
        document.getElementById('inspAddDeviceFooterBtn')?.addEventListener('click', addDraftDeviceInInspector);
        document.getElementById('inspCopyBundleBtn')?.addEventListener('click', () => {
            const acc = state.accounts.find((a) => a._id === state.inspectedId);
            if (!acc) return;
            const code = acc._has2fa ? TotpEngine.generate(acc.key2fa, 0) : '';
            const lines = [
                `Idol: ${acc.tenIdol} (${acc.team} - ${acc._sheet})`,
                acc.email ? `Email: ${acc.email}` : '',
                acc.passEmail ? `Pass Email: ${acc.passEmail}` : '',
                acc.passTiktok ? `Pass TikTok: ${acc.passTiktok}` : '',
                acc.tiktokId ? `TikTok ID: ${acc.tiktokId}` : '',
                code ? `2FA OTP: ${code}` : ''
            ].filter(Boolean);
            copySensitive(lines.join('\n'), `Gói đăng nhập (${acc.tenIdol})`, true);
        });

        // Forward Export & Copy Missing
        document.getElementById('fwdCopyMissingBtn')?.addEventListener('click', () => {
            const missing = state.forwardScan.results.filter((r) => !r.hasMail).map((r) => r.email);
            if (!missing.length) {
                showToast('Tất cả email trong phạm vi đều đã có Forward!', 'success');
                return;
            }
            copySensitive(missing.join('\n'), `${missing.length} email chưa Forward`, false);
        });
        document.getElementById('fwdExportTxtBtn')?.addEventListener('click', () => {
            const rows = state.forwardScan.results.map(
                (r) => `[${r.hasMail ? 'DA_FWD' : 'CHUA_FWD'}] ${r.sheet} | ${r.tenIdol} | ${r.email}`
            );
            const blob = new Blob([rows.join('\n')], { type: 'text/plain;charset=utf-8' });
            const url = URL.createObjectURL(blob);
            const a = document.createElement('a');
            a.href = url;
            a.download = `forward-mail-report-${getTodayVN()}.txt`;
            a.click();
            URL.revokeObjectURL(url);
            showToast('Đã xuất file báo cáo Forward Mail.', 'success');
        });

        // Batch Actions
        document.getElementById('batchCopyFullBtn')?.addEventListener('click', () => {
            const selected = state.accounts.filter((a) => state.selectedIds.has(a._id));
            const text = selected
                .map((a) => `${a.tenIdol} | ${a.email} | PassTT: ${a.passTiktok} | PassMail: ${a.passEmail}`)
                .join('\n');
            copySensitive(text, `${selected.length} tài khoản đã chọn`, true);
        });
        document.getElementById('batchCopyEmailsBtn')?.addEventListener('click', () => {
            const emails = state.accounts
                .filter((a) => state.selectedIds.has(a._id) && a.email)
                .map((a) => a.email);
            copySensitive(emails.join('\n'), `${emails.length} địa chỉ Email`, false);
        });
        document.getElementById('batchClearBtn')?.addEventListener('click', () => {
            state.selectedIds.clear();
            renderDataRegion();
            updateBatchBar();
        });

        // Command Palette
        document.getElementById('cmdBackdrop')?.addEventListener('click', (e) => {
            if (e.target.id === 'cmdBackdrop') closeCommandPalette();
        });
        document.getElementById('cmdInput')?.addEventListener('input', () => {
            state.cmdActiveIndex = 0;
            renderCommandResults();
        });

        // Không che màn hình khi chuyển tab; kiểm tra tự khóa & tự đồng bộ thiết bị realtime nếu kết nối WebSocket trên iOS/tab nền bị ngủ
        function refreshRealtimeDeviceSyncOnResume() {
            if (!vaultSessionToken || state.isBackgroundSyncing) return;
            const now = Date.now();
            if (now - lastResumeSyncAt < 8000) return;
            lastResumeSyncAt = now;

            Promise.all([
                syncDevicePatchesFromFirestore(),
                syncTempAlarmsFromFirestore(true),
                syncLoginDeviceHistoryFromFirestore()
            ]).then(() => {
                if (!vaultSessionToken || !state.accounts.length) return;
                reconcileTempAlarmsWithAccounts({ allowCreateAndSync: false });
                renderSidebarNav();
                renderUrgentBanner();
                renderMetrics();
                renderDataRegion();
                if (state.activeDrawer === 'utility' && state.utilityMode === 'alarms') {
                    renderUtilityDrawer();
                }
            }).catch(() => {});

            // Nếu đã quá 3 phút kể từ lần sync Google Sheet cuối -> đồng bộ ngầm lại cho chắc chắn
            if (state.lastSyncedAt && now - state.lastSyncedAt >= 3 * 60 * 1000) {
                bootstrapVaultData(false, { silent: true });
            }
        }

        function checkInactivityLockNow() {
            if (!vaultSessionToken) return;
            const lockLimitMs = (state.settings.autoLockMin || 5) * 60 * 1000;
            if (Date.now() - lastActivityAt >= lockLimitMs) {
                lockVault(`Tự động khóa sau ${state.settings.autoLockMin || 5} phút không sử dụng.`, true);
                return;
            }
            refreshRealtimeDeviceSyncOnResume();
        }

        document.addEventListener('visibilitychange', () => {
            if (!document.hidden) {
                checkInactivityLockNow();
            }
        });
        window.addEventListener('focus', checkInactivityLockNow);

        // Chặn tuyệt đối thao tác vuốt trên lớp nền mờ (scrim) làm trôi trang phía sau trên iPhone
        ['drawerBackdrop', 'cdBackdrop', 'loginDeviceBackdrop', 'iphoneInstallBackdrop', 'sidebarBackdrop'].forEach((id) => {
            const el = document.getElementById(id);
            if (!el) return;
            el.addEventListener(
                'touchmove',
                (e) => {
                    if (e.target === el && e.cancelable) {
                        e.preventDefault();
                    }
                },
                { passive: false }
            );
        });

        // Thao tác vuốt xuống để đóng Bottom Sheet chuẩn iOS mượt 60-120fps trên iPhone (GPU translate3d + rAF)
        function attachBottomSheetSwipe(panelEl, scrollSelector, backdropEl, onDismiss) {
            if (!panelEl) return;
            let startY = 0;
            let startX = 0;
            let lastY = 0;
            let lastTime = 0;
            let instantVelocity = 0;
            let currentY = 0;
            let pendingY = 0;
            let rafId = 0;
            let tracking = false;
            let dragging = false;
            let cachedScrollEl = null;
            let startedOnHandle = false;

            const isSheetOpen = () =>
                panelEl.classList.contains('open') || Boolean(backdropEl && backdropEl.classList.contains('open'));

            const flushFrame = () => {
                rafId = 0;
                if (!dragging) return;
                panelEl.style.transform = `translate3d(0, ${pendingY}px, 0)`;
                if (backdropEl) {
                    const fade = Math.max(0.18, 1 - pendingY / 420);
                    backdropEl.style.opacity = fade.toFixed(3);
                }
            };

            const cancelPendingFrame = () => {
                if (rafId) {
                    cancelAnimationFrame(rafId);
                    rafId = 0;
                }
            };

            const resetInlineStyles = () => {
                cancelPendingFrame();
                panelEl.classList.remove('is-dragging');
                if (backdropEl) backdropEl.classList.remove('is-dragging');
                panelEl.style.transform = '';
                if (backdropEl) backdropEl.style.opacity = '';
            };

            panelEl.addEventListener(
                'touchstart',
                (e) => {
                    if (window.innerWidth > 767 || !isSheetOpen()) return;
                    if (!e.touches || e.touches.length !== 1) return;
                    const touch = e.touches[0];
                    const target = e.target;

                    // Không cướp thao tác khi đang gõ input/textarea hoặc bấm nút trong header/footer
                    if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA')) return;
                    if (
                        target &&
                        target.closest('button, a') &&
                        target.closest('.drawer-header, .drawer-footer, .ld-header, .cd-sheet-header')
                    ) {
                        return;
                    }

                    startedOnHandle = Boolean(
                        target &&
                            target.closest(
                                '.drawer-handle, .drawer-header, .drawer-footer, .cd-sheet-header, .ld-sheet-handle, .ld-header'
                            )
                    );
                    cachedScrollEl = scrollSelector ? panelEl.querySelector(scrollSelector) : null;
                    const atScrollTop = !cachedScrollEl || cachedScrollEl.scrollTop <= 1;

                    if (!startedOnHandle && !atScrollTop) return;

                    startY = touch.clientY;
                    startX = touch.clientX;
                    lastY = touch.clientY;
                    lastTime = performance.now();
                    instantVelocity = 0;
                    currentY = 0;
                    pendingY = 0;
                    tracking = true;
                    dragging = false;
                },
                { passive: true }
            );

            panelEl.addEventListener(
                'touchmove',
                (e) => {
                    if (!tracking || !e.touches || e.touches.length !== 1) return;
                    const touch = e.touches[0];
                    const dy = touch.clientY - startY;
                    const dx = Math.abs(touch.clientX - startX);

                    if (!dragging) {
                        const isScrollable = Boolean(
                            cachedScrollEl && cachedScrollEl.scrollHeight > cachedScrollEl.clientHeight + 1
                        );

                        // Vuốt lên để cuộn xuống xem nội dung bên trong hộp chi tiết: nhả ngay cho native scroll iOS
                        if (dy < -3) {
                            if (startedOnHandle || !isScrollable) {
                                if (e.cancelable) e.preventDefault();
                                return;
                            }
                            tracking = false;
                            return;
                        }

                        // Vuốt ngang: bỏ theo dõi kéo đóng
                        if (dx > 12 && dx > Math.abs(dy)) {
                            tracking = false;
                            return;
                        }

                        // Vuốt xuống từ thanh kéo/header hoặc khi nội dung đang ở đỉnh (scrollTop <= 1)
                        if (dy > 4 && dy >= dx) {
                            if (!startedOnHandle && cachedScrollEl && cachedScrollEl.scrollTop > 1) {
                                tracking = false;
                                return;
                            }
                            dragging = true;
                            panelEl.classList.add('is-dragging');
                            if (backdropEl) backdropEl.classList.add('is-dragging');
                        } else {
                            return;
                        }
                    }

                    if (dragging) {
                        const now = performance.now();
                        const dt = now - lastTime;
                        if (dt > 0) {
                            instantVelocity = (touch.clientY - lastY) / dt; // px/ms
                        }
                        lastY = touch.clientY;
                        lastTime = now;

                        currentY = Math.max(0, dy);
                        pendingY = currentY;
                        if (!rafId) {
                            rafId = requestAnimationFrame(flushFrame);
                        }
                        if (e.cancelable) e.preventDefault();
                    }
                },
                { passive: false }
            );

            const finishGesture = () => {
                if (!tracking) return;
                tracking = false;
                if (!dragging) return;
                dragging = false;
                cancelPendingFrame();

                const shouldClose = currentY > 95 || (instantVelocity > 0.35 && currentY > 28);

                panelEl.classList.remove('is-dragging');
                if (backdropEl) backdropEl.classList.remove('is-dragging');

                // Nếu đang sửa dở trong Inspector Drawer và chưa xác nhận bỏ -> bật ngược mượt về chỗ cũ thay vì đóng mất
                if (
                    shouldClose &&
                    panelEl.id === 'inspectorDrawer' &&
                    state.activeDrawer === 'inspector' &&
                    state.inspectedId &&
                    !state.isSavingDevices &&
                    isInspectorDirty() &&
                    Date.now() > pendingInspectorDiscardUntil
                ) {
                    panelEl.style.transform = 'translate3d(0, 0, 0)';
                    if (backdropEl) backdropEl.style.opacity = '';
                    setTimeout(() => {
                        if (!dragging) panelEl.style.transform = '';
                    }, 240);
                    if (typeof onDismiss === 'function') onDismiss();
                    return;
                }

                if (shouldClose) {
                    panelEl.style.transform = 'translate3d(0, 105%, 0)';
                    if (backdropEl) backdropEl.style.opacity = '0';
                    setTimeout(() => {
                        resetInlineStyles();
                        if (typeof onDismiss === 'function') onDismiss();
                    }, 220);
                } else {
                    panelEl.style.transform = 'translate3d(0, 0, 0)';
                    if (backdropEl) backdropEl.style.opacity = '';
                    setTimeout(() => {
                        if (!dragging) panelEl.style.transform = '';
                    }, 240);
                }
            };

            panelEl.addEventListener('touchend', finishGesture, { passive: true });
            panelEl.addEventListener('touchcancel', finishGesture, { passive: true });
        }

        const drawerBackdrop = document.getElementById('drawerBackdrop');
        attachBottomSheetSwipe(document.getElementById('inspectorDrawer'), '.drawer-body', drawerBackdrop, () => closeAllDrawers());
        attachBottomSheetSwipe(document.getElementById('forwardDrawer'), '.drawer-body', drawerBackdrop, () => closeAllDrawers());
        attachBottomSheetSwipe(document.getElementById('utilityDrawer'), '.drawer-body', drawerBackdrop, () => closeAllDrawers());
        attachBottomSheetSwipe(document.getElementById('cdMenu'), '.cd-list', document.getElementById('cdBackdrop'), () => closeDropdown());
        attachBottomSheetSwipe(
            document.getElementById('loginDeviceModal'),
            '.ld-body',
            document.getElementById('loginDeviceBackdrop'),
            () => closeLoginDeviceModal()
        );
        attachBottomSheetSwipe(
            document.getElementById('iphoneInstallModal'),
            '.ld-body',
            document.getElementById('iphoneInstallBackdrop'),
            () => closeIphoneInstallModal()
        );

        document.getElementById('closeLoginDeviceModalBtn')?.addEventListener('click', closeLoginDeviceModal);
        document.getElementById('loginDeviceBackdrop')?.addEventListener('click', (e) => {
            if (e.target === e.currentTarget) closeLoginDeviceModal();
        });

        // Theo dõi tương tác để reset đồng hồ tự khóa
        ['pointerdown', 'keydown', 'scroll'].forEach((ev) => {
            window.addEventListener(ev, touchActivity, { passive: true });
        });

        // Phím tắt chuyên nghiệp & Mở nhanh 1 phím bí mật trên máy tin cậy (ăn ngay phím đầu tiên, không phân biệt hoa/thường & UniKey)
        document.addEventListener('keydown', (e) => {
            if (!vaultSessionToken) {
                if (stealthUnlocking) return;
                const storedStealth = loadStoredStealthDevice();
                if (storedStealth && currentStealthChar && !e.ctrlKey && !e.metaKey && !e.altKey) {
                    const pressedChar = extractStealthKeyChar(e);
                    if (!pressedChar) return;
                    const authInput = document.getElementById('authPassInput');
                    const isTypingPass = document.activeElement === authInput && authInput.value.length > 0;
                    if (!isTypingPass) {
                        if (pressedChar === currentStealthChar.toUpperCase()) {
                            e.preventDefault();
                            unlockWithStealthOneTap();
                            return;
                        }
                        if (document.activeElement !== authInput) {
                            handleStealthKeyMismatch();
                        }
                    }
                }
                return;
            }

            // Khóa nhanh: Alt + L
            if (e.altKey && e.key.toLowerCase() === 'l') {
                e.preventDefault();
                lockVault('Đã khóa nhanh bằng phím tắt Alt + L.');
                return;
            }

            // Command Palette: Ctrl/Cmd + K
            if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
                e.preventDefault();
                if (state.cmdPaletteOpen) closeCommandPalette();
                else openCommandPalette();
                return;
            }

            // Phím / để nhảy vào thanh tìm kiếm
            if (e.key === '/' && !e.ctrlKey && !e.metaKey && !e.altKey) {
                const tag = document.activeElement?.tagName;
                if (tag !== 'INPUT' && tag !== 'TEXTAREA') {
                    e.preventDefault();
                    globalSearch?.focus();
                }
                return;
            }

            // Điều hướng trong Command Palette
            if (state.cmdPaletteOpen) {
                const matches = getCommandMatches();
                if (e.key === 'Escape') {
                    e.preventDefault();
                    closeCommandPalette();
                } else if (e.key === 'ArrowDown' && matches.length) {
                    e.preventDefault();
                    state.cmdActiveIndex = (state.cmdActiveIndex + 1) % matches.length;
                    renderCommandResults();
                } else if (e.key === 'ArrowUp' && matches.length) {
                    e.preventDefault();
                    state.cmdActiveIndex = (state.cmdActiveIndex - 1 + matches.length) % matches.length;
                    renderCommandResults();
                } else if (e.key === 'Enter' && matches[state.cmdActiveIndex]) {
                    e.preventDefault();
                    const picked = matches[state.cmdActiveIndex];
                    closeCommandPalette();
                    openInspector(picked._id);
                }
                return;
            }

            if (e.key === 'Escape') {
                if (isIphoneInstallModalOpen()) {
                    closeIphoneInstallModal();
                    return;
                }
                if (loginDeviceModalState.open) {
                    closeLoginDeviceModal();
                    return;
                }
                closeDropdown();
                closeAllDrawers();
                closeMobileSidebar();
            }
        });
    }

    // Kiểm tra kết nối proxy ngay khi tải trang đăng nhập
    async function checkProxyHealth() {
        const badge = document.getElementById('authProxyBadge');
        if (!badge) return;
        try {
            const res = await callProxy('vaultHealth', {}, { noAuth: true, timeoutMs: 6000 });
            if (res && res.mode) {
                badge.textContent = 'Server Auth Sẵn Sàng';
                badge.style.color = 'var(--accent)';
            }
        } catch (_) {
            badge.textContent = 'Chưa thấy /api/proxy';
            badge.style.color = 'var(--warning)';
        }
    }

    // Bộ Inline SVG Icons sắc nét chuẩn Lucide (không phụ thuộc CDN bên ngoài)
    const SVG_ICON_PATHS = {
        'fa-shield-halved': '<path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/><path d="M12 2v20"/>',
        'fa-shield-check': '<path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/><path d="m9 12 2 2 4-4"/>',
        'fa-shield-virus': '<path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/><circle cx="12" cy="11" r="2.5"/>',
        'fa-fingerprint': '<path d="M12 10a2 2 0 0 0-2 2c0 1.02-.1 2.51-.26 4"/><path d="M14 13.12c0 2.38 0 6.38-1 8.88"/><path d="M17.29 21.02c.12-.6.43-2.3.5-3.02"/><path d="M2 12a10 10 0 0 1 18-6"/><path d="M2 16h.01"/><path d="M21.8 16c.2-2 .131-5.354 0-6"/><path d="M5 19.5C5.5 18 6 15 6 12a6 6 0 0 1 .34-2"/><path d="M8.65 22c.21-.66.45-1.32.57-2"/><path d="M9 6.8a6 6 0 0 1 9 5.2v2"/>',
        'fa-pen': '<path d="M17 3a2.85 2.83 0 1 1 4 4L7.5 20.5 2 22l1.5-5.5Z"/>',
        'fa-key': '<circle cx="7.5" cy="15.5" r="4.5"/><path d="m21 2-9.6 9.6"/><path d="m15.5 7.5 3 3L22 7l-3-3"/>',
        'fa-lock': '<rect width="18" height="11" x="3" y="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>',
        'fa-unlock-keyhole': '<circle cx="12" cy="16" r="1"/><rect width="18" height="12" x="3" y="10" rx="2"/><path d="M7 10V7a5 5 0 0 1 9.33-2.5"/>',
        'fa-eye': '<path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7-10-7-10-7Z"/><circle cx="12" cy="12" r="3"/>',
        'fa-eye-slash': '<path d="M9.88 9.88a3 3 0 1 0 4.24 4.24"/><path d="M10.73 5.08A10.43 10.43 0 0 1 12 5c6.5 0 10 7 10 7a13.16 13.16 0 0 1-1.67 2.68"/><path d="M6.61 6.61A13.52 13.52 0 0 0 2 12s3.5 7 10 7a9.74 9.74 0 0 0 5.39-1.61"/><line x1="2" x2="22" y1="2" y2="22"/>',
        'fa-copy': '<rect width="14" height="14" x="8" y="8" rx="2" ry="2"/><path d="M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2"/>',
        'fa-check': '<path d="M20 6 9 17l-5-5"/>',
        'fa-circle-check': '<circle cx="12" cy="12" r="10"/><path d="m9 12 2 2 4-4"/>',
        'fa-circle-exclamation': '<circle cx="12" cy="12" r="10"/><line x1="12" x2="12" y1="8" y2="12"/><line x1="12" x2="12.01" y1="16" y2="16"/>',
        'fa-circle-info': '<circle cx="12" cy="12" r="10"/><path d="M12 16v-4"/><path d="M12 8h.01"/>',
        'fa-triangle-exclamation': '<path d="m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3Z"/><path d="M12 9v4"/><path d="M12 17h.01"/>',
        'fa-magnifying-glass': '<circle cx="11" cy="11" r="8"/><path d="m21 21-4.3-4.3"/>',
        'fa-rotate': '<path d="M21 12a9 9 0 1 1-9-9c2.52 0 4.93 1 6.74 2.74L21 8"/><path d="M21 3v5h-5"/>',
        'fa-rotate-left': '<path d="M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8"/><path d="M3 3v5h5"/>',
        'fa-spinner': '<path d="M21 12a9 9 0 1 1-6.219-8.56"/>',
        'fa-sun': '<circle cx="12" cy="12" r="4"/><path d="M12 2v2"/><path d="M12 20v2"/><path d="m4.93 4.93 1.41 1.41"/><path d="m17.66 17.66 1.41 1.41"/><path d="M2 12h2"/><path d="M20 12h2"/><path d="m6.34 17.66-1.41 1.41"/><path d="m19.07 4.93-1.41 1.41"/>',
        'fa-moon': '<path d="M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z"/>',
        'fa-table-list': '<rect width="18" height="18" x="3" y="3" rx="2"/><path d="M3 9h18"/><path d="M3 15h18"/><path d="M9 3v18"/>',
        'fa-table': '<rect width="18" height="18" x="3" y="3" rx="2"/><path d="M3 9h18"/><path d="M9 3v18"/>',
        'fa-grip': '<rect width="7" height="7" x="3" y="3" rx="1.5"/><rect width="7" height="7" x="14" y="3" rx="1.5"/><rect width="7" height="7" x="14" y="14" rx="1.5"/><rect width="7" height="7" x="3" y="14" rx="1.5"/>',
        'fa-envelope': '<rect width="20" height="16" x="2" y="4" rx="2"/><path d="m22 7-8.97 5.7a1.94 1.94 0 0 1-2.06 0L2 7"/>',
        'fa-envelope-open-text': '<path d="M21.2 8.4c.5.38.8.97.8 1.6v10a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V10a2 2 0 0 1 .8-1.6l8-6a2 2 0 0 1 2.4 0l8 6Z"/><path d="m22 10-8.97 5.7a1.94 1.94 0 0 1-2.06 0L2 10"/>',
        'fa-envelope-circle-check': '<path d="M22 10.5V6a2 2 0 0 0-2-2H4a2 2 0 0 0-2 2v12c0 1.1.9 2 2 2h10"/><path d="m22 7-8.97 5.7a1.94 1.94 0 0 1-2.06 0L2 7"/><path d="m16 19 2 2 4-4"/>',
        'fa-clock': '<circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/>',
        'fa-clock-rotate-left': '<path d="M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8"/><path d="M3 3v5h5"/><path d="M12 7v5l4 2"/>',
        'fa-hourglass-half': '<path d="M5 22h14"/><path d="M5 2h14"/><path d="M17 22v-4.172a2 2 0 0 0-.586-1.414L12 12l-4.414 4.414A2 2 0 0 0 7 17.828V22"/><path d="M7 2v4.172a2 2 0 0 0 .586 1.414L12 12l4.414-4.414A2 2 0 0 0 17 6.172V2"/>',
        'fa-bell': '<path d="M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9"/><path d="M10.3 21a1.94 1.94 0 0 0 3.4 0"/>',
        'fa-clone': '<rect width="14" height="14" x="8" y="8" rx="2"/><path d="M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2"/>',
        'fa-list-check': '<path d="m3 17 2 2 4-4"/><path d="m3 7 2 2 4-4"/><path d="M13 6h8"/><path d="M13 12h8"/><path d="M13 18h8"/>',
        'fa-list': '<line x1="8" x2="21" y1="6" y2="6"/><line x1="8" x2="21" y1="12" y2="12"/><line x1="8" x2="21" y1="18" y2="18"/><line x1="3" x2="3.01" y1="6" y2="6"/><line x1="3" x2="3.01" y1="12" y2="12"/><line x1="3" x2="3.01" y1="18" y2="18"/>',
        'fa-users': '<path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M22 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>',
        'fa-user-plus': '<path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><line x1="19" x2="19" y1="8" y2="14"/><line x1="22" x2="16" y1="11" y2="11"/>',
        'fa-star': '<polygon points="12 2 15.09 8.26 22 9.27 17 14.14 18.18 21.02 12 17.77 5.82 21.02 7 14.14 2 9.27 8.91 8.26 12 2"/>',
        'fa-gem': '<path d="M6 3h12l4 6-10 13L2 9Z"/><path d="M11 3 8 9l4 13 4-13-3-6"/><path d="M2 9h20"/>',
        'fa-layer-group': '<polygon points="12 2 2 7 12 12 22 7 12 2"/><polyline points="2 17 12 22 22 17"/><polyline points="2 12 12 17 22 12"/>',
        'fa-microchip': '<rect width="14" height="14" x="5" y="5" rx="2"/><path d="M9 1v4"/><path d="M15 1v4"/><path d="M9 19v4"/><path d="M15 19v4"/><path d="M1 9h4"/><path d="M1 15h4"/><path d="M19 9h4"/><path d="M19 15h4"/>',
        'fa-box-archive': '<rect width="20" height="5" x="2" y="3" rx="1"/><path d="M4 8v11a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8"/><path d="M10 12h4"/>',
        'fa-mobile-screen-button': '<rect width="14" height="20" x="5" y="2" rx="2" ry="2"/><path d="M12 18h.01"/>',
        'fa-mobile-screen': '<rect width="14" height="20" x="5" y="2" rx="2" ry="2"/><path d="M12 18h.01"/>',
        'fa-server': '<rect width="20" height="8" x="2" y="2" rx="2" ry="2"/><rect width="20" height="8" x="2" y="14" rx="2" ry="2"/><line x1="6" x2="6.01" y1="6" y2="6"/><line x1="6" x2="6.01" y1="18" y2="18"/>',
        'fa-clipboard-check': '<rect width="8" height="4" x="8" y="2" rx="1" ry="1"/><path d="M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2"/><path d="m9 14 2 2 4-4"/>',
        'fa-broom': '<path d="m19 5-7 7"/><path d="m11 11-7.5 7.5a2.12 2.12 0 0 0 3 3L14 14"/>',
        'fa-bars': '<line x1="4" x2="20" y1="6" y2="6"/><line x1="4" x2="20" y1="12" y2="12"/><line x1="4" x2="20" y1="18" y2="18"/>',
        'fa-xmark': '<path d="M18 6 6 18"/><path d="m6 6 12 12"/>',
        'fa-plus': '<path d="M5 12h14"/><path d="M12 5v14"/>',
        'fa-minus': '<path d="M5 12h14"/>',
        'fa-chevron-down': '<path d="m6 9 6 6 6-6"/>',
        'fa-chevron-right': '<path d="m9 18 6-6-6-6"/>',
        'fa-arrow-right': '<path d="M5 12h14"/><path d="m12 5 7 7-7 7"/>',
        'fa-arrow-up-right-from-square': '<path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6"/><polyline points="15 3 21 3 21 9"/><line x1="10" x2="21" y1="14" y2="3"/>',
        'fa-arrow-down-wide-short': '<path d="m3 16 4 4 4-4"/><path d="M7 20V4"/><path d="M11 4h10"/><path d="M11 8h7"/><path d="M11 12h4"/>',
        'fa-arrow-down-a-z': '<path d="m3 16 4 4 4-4"/><path d="M7 20V4"/><path d="M15 4h5l-5 6h5"/>',
        'fa-user-secret': '<path d="M2 12h20"/><path d="M6 12V7a6 6 0 0 1 12 0v5"/><circle cx="9" cy="17" r="2"/><circle cx="15" cy="17" r="2"/>',
        'fa-sliders': '<line x1="4" x2="20" y1="21" y2="21"/><line x1="4" x2="20" y1="12" y2="12"/><line x1="4" x2="20" y1="3" y2="3"/><circle cx="14" cy="12" r="2"/><circle cx="8" cy="21" r="2"/><circle cx="10" cy="3" r="2"/>',
        'fa-floppy-disk': '<path d="M19 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11l5 5v11a2 2 0 0 1-2 2z"/><polyline points="17 21 17 13 7 13 7 21"/><polyline points="7 3 7 8 15 8"/>',
        'fa-trash-can': '<path d="M3 6h18"/><path d="M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6"/><path d="M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2"/>',
        'fa-play': '<polygon points="6 3 20 12 6 21 6 3"/>',
        'fa-stop': '<rect width="14" height="14" x="5" y="5" rx="2"/>',
        'fa-download': '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" x2="12" y1="15" y2="3"/>',
        'fa-bolt': '<polygon points="13 2 3 14 12 14 11 22 21 10 12 10 13 2"/>',
        'fa-id-card': '<rect width="20" height="14" x="2" y="5" rx="2"/><circle cx="8" cy="12" r="2"/><path d="M14 10h4"/><path d="M14 14h4"/>',
        'fa-thumbtack': '<path d="m12 17 5 5"/><path d="M9 10.76a2 2 0 0 1-1.11 1.79l-1.78.9A2 2 0 0 0 5 15.24V16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1v-.76a2 2 0 0 0-1.11-1.79l-1.78-.9A2 2 0 0 1 15 10.76V7a1 1 0 0 1 1-1 2 2 0 0 0 0-4H8a2 2 0 0 0 0 4 1 1 0 0 1 1 1z"/>',
        'fa-window-minimize': '<line x1="5" x2="19" y1="18" y2="18"/>',
        'fa-cloud-exclamation': '<path d="M17.5 19H9a7 7 0 1 1 6.71-9h1.79a4.5 4.5 0 1 1 0 9Z"/><path d="M12 12v3"/><path d="M12 17h.01"/>'
    };

    function convertIconElementToSvg(el) {
        if (!el || el.tagName !== 'I') return;
        const classes = Array.from(el.classList || []);
        const nameClass = classes.find((c) => SVG_ICON_PATHS[c]);
        if (!nameClass) return;

        const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        svg.setAttribute('viewBox', '0 0 24 24');
        svg.setAttribute('aria-hidden', 'true');
        const extraClasses = classes.filter((c) => !c.startsWith('fa-'));
        const isSpin = classes.includes('fa-spin');
        svg.setAttribute('class', ['ico', isSpin ? 'ico-spin' : '', ...extraClasses].filter(Boolean).join(' '));
        if (el.id) svg.id = el.id;
        if (el.getAttribute('style')) svg.setAttribute('style', el.getAttribute('style'));
        svg.setAttribute('data-fa-icon', nameClass);
        svg.innerHTML = SVG_ICON_PATHS[nameClass];
        el.replaceWith(svg);
    }

    function hydrateSvgIcons(root = document.body) {
        if (!root || !root.querySelectorAll) return;
        root.querySelectorAll('i[class*="fa-"]').forEach(convertIconElementToSvg);
    }

    function updateSvgIconById(id, faName, spinning = false) {
        const el = document.getElementById(id);
        if (!el) return;
        if (el.tagName.toLowerCase() === 'svg' && SVG_ICON_PATHS[faName]) {
            el.innerHTML = SVG_ICON_PATHS[faName];
            el.classList.toggle('ico-spin', spinning);
        } else {
            el.className = `fa-solid ${faName}${spinning ? ' fa-spin' : ''}`;
            convertIconElementToSvg(el);
        }
    }

    function initIconObserver() {
        hydrateSvgIcons(document.body);
        const obs = new MutationObserver((mutations) => {
            for (const m of mutations) {
                for (const node of m.addedNodes) {
                    if (node.nodeType === 1) {
                        if (node.tagName === 'I') convertIconElementToSvg(node);
                        else hydrateSvgIcons(node);
                    }
                }
            }
        });
        obs.observe(document.body, { childList: true, subtree: true });
    }

    function applyRosterAuthorityToAccounts() {
        if (!window.PSRoster || !Array.isArray(state.accounts) || !state.accounts.length) return;
        state.accounts.forEach((acc) => {
            const sheetNorm = removeVietnameseTones(acc._sheet || '');
            // Riêng Acc Idol mới & Acc Idol Retire giữ nguyên theo bảng gốc
            if (sheetNorm.includes('acc idol')) return;

            const found = typeof window.PSRoster.findMember === 'function' ? window.PSRoster.findMember(acc.tenIdol) : null;
            if (found && found.group) {
                acc.team = found.group.displayName || found.group.name || acc.team;
                const rosterHandle = String(found.handle || '').trim().replace(/^@+/, '');
                if (rosterHandle) {
                    acc.tiktokId = rosterHandle;
                }
            } else if (typeof window.PSRoster.resolveGroup === 'function') {
                const grp = window.PSRoster.resolveGroup(acc.team);
                if (grp && grp.displayName) {
                    acc.team = grp.displayName;
                }
            }

            acc._search = removeVietnameseTones(
                [acc._sheet, acc.team, acc.tenIdol, acc.tiktokId, acc.email, acc.daiLi, (acc._devices || []).join(' ')].join(' ')
            );
        });
    }

    // API công khai tối giản (chỉ callback đồng bộ roster, không lộ token hay dữ liệu nhạy cảm)
    window.VaultApp = {
        onRosterSynced() {
            if (vaultSessionToken) {
                applyRosterAuthorityToAccounts();
                renderFilterButtons();
                renderDataRegion();
                if (state.inspectedId) {
                    const acc = state.accounts.find((a) => a._id === state.inspectedId);
                    if (acc && !isInspectorDirty()) {
                        state.inspectedDraftTiktokId = String(acc.tiktokId || '').trim().replace(/^@+/, '');
                        state.inspectedOriginalTiktokId = state.inspectedDraftTiktokId;
                        renderInspectorContent();
                    }
                }
            }
        }
    };

    document.addEventListener('DOMContentLoaded', () => {
        initIconObserver();
        const savedTheme = localStorage.getItem('ps_theme') || localStorage.getItem('theme') || 'dark';
        applyTheme(savedTheme);
        setViewMode(state.settings.viewMode);
        bindGlobalEvents();
        refreshTrustedUnlockControls();
        const passSectionHidden = document.getElementById('authPasswordSection')?.classList.contains('hidden');
        if (!passSectionHidden && window.innerWidth > 767) {
            document.getElementById('authPassInput')?.focus();
        }
    });
})();
