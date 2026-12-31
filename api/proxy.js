import crypto from 'node:crypto';

const TARGET_GAS_URL =
    process.env.PASSION_2FA_GAS_URL ||
    'https://script.google.com/macros/s/AKfycbyTs0IMHFSOi9NH-UPPCq85oieHpM7w_dKE1WdJxj01vDB4ycdwPvo9udh8Df-Ashg_Fg/exec';

// Mật mã xác thực lưu phía server (ưu tiên biến môi trường Vercel PASSION_2FA_AUTH_HASH)
const SERVER_AUTH_HASH = (
    process.env.PASSION_2FA_AUTH_HASH ||
    '11fbfb0a6a696da38da248f9568be2c32c43bd89812696fccc1d068ba41b8bf5'
)
    .trim()
    .toLowerCase();

const TOKEN_SECRET =
    process.env.PASSION_2FA_TOKEN_SECRET ||
    crypto.createHash('sha256').update(`passion-vault-v2:${SERVER_AUTH_HASH}`).digest('hex');

// Khóa mã hóa AES-256-GCM cho bộ nhớ đệm (chỉ cấp cho client sau khi xác thực thành công)
const VAULT_CACHE_KEY_B64 = crypto
    .createHmac('sha256', TOKEN_SECRET)
    .update('passion-vault-encrypted-cache-v1')
    .digest('base64');

const TOKEN_TTL_MS = 30 * 60 * 1000; // Phiên làm việc 30 phút (tự gia hạn khi thao tác)
const RATE_WINDOW_MS = 15 * 60 * 1000;
const MAX_FAILED_ATTEMPTS = 5;

const ALL_VAULT_SHEETS = [
    'Passion Star',
    'Prime Radiant',
    'Idol Team',
    'Acc Idol mới',
    'Velion',
    'Acc Idol Retire'
];

// Bộ nhớ rate-limit & danh sách token thu hồi trong phạm vi instance
const failedAttemptsStore = new Map();
const revokedTokenIds = new Map();

function setSecurityHeaders(res) {
    res.setHeader('Cache-Control', 'no-store, no-cache, must-revalidate, private');
    res.setHeader('Pragma', 'no-cache');
    res.setHeader('X-Content-Type-Options', 'nosniff');
    res.setHeader('X-Frame-Options', 'DENY');
    res.setHeader('Referrer-Policy', 'no-referrer');
}

function sha256Hex(value) {
    return crypto.createHash('sha256').update(String(value)).digest('hex');
}

function timingSafeHexEqual(a, b) {
    const strA = String(a || '').trim().toLowerCase();
    const strB = String(b || '').trim().toLowerCase();
    if (!strA || !strB || strA.length !== strB.length) return false;
    try {
        return crypto.timingSafeEqual(Buffer.from(strA, 'utf8'), Buffer.from(strB, 'utf8'));
    } catch (_) {
        return false;
    }
}

function getClientKey(req) {
    const fwd = req.headers && (req.headers['x-forwarded-for'] || req.headers['x-real-ip']);
    const ip = Array.isArray(fwd)
        ? fwd[0]
        : String(fwd || (req.socket && req.socket.remoteAddress) || 'unknown')
              .split(',')[0]
              .trim();
    const clientTag = String((req.headers && req.headers['x-vault-client']) || '').slice(0, 48);
    return `${ip}|${clientTag}`;
}

function pruneRevokedTokens(now) {
    if (revokedTokenIds.size < 200) return;
    for (const [jti, exp] of revokedTokenIds.entries()) {
        if (exp <= now) revokedTokenIds.delete(jti);
    }
}

function checkRateLimit(clientKey, now = Date.now()) {
    const entry = failedAttemptsStore.get(clientKey);
    if (!entry) return { blocked: false, remainingAttempts: MAX_FAILED_ATTEMPTS };

    if (entry.lockUntil && entry.lockUntil > now) {
        return {
            blocked: true,
            retryAfterSec: Math.max(1, Math.ceil((entry.lockUntil - now) / 1000)),
            remainingAttempts: 0
        };
    }

    if (now - entry.windowStart > RATE_WINDOW_MS) {
        failedAttemptsStore.delete(clientKey);
        return { blocked: false, remainingAttempts: MAX_FAILED_ATTEMPTS };
    }

    return {
        blocked: false,
        remainingAttempts: Math.max(0, MAX_FAILED_ATTEMPTS - entry.count)
    };
}

function recordFailedAttempt(clientKey, now = Date.now()) {
    let entry = failedAttemptsStore.get(clientKey);
    if (!entry || now - entry.windowStart > RATE_WINDOW_MS) {
        entry = { count: 0, lockCount: 0, windowStart: now, lockUntil: 0 };
    }
    entry.count += 1;

    let retryAfterSec = 0;
    if (entry.count >= MAX_FAILED_ATTEMPTS) {
        entry.lockCount += 1;
        // Khóa lũy tiến: 30s -> 120s -> 300s
        const lockDurations = [30, 120, 300];
        retryAfterSec = lockDurations[Math.min(entry.lockCount - 1, lockDurations.length - 1)];
        entry.lockUntil = now + retryAfterSec * 1000;
        entry.count = 0;
    }

    failedAttemptsStore.set(clientKey, entry);
    return {
        locked: retryAfterSec > 0,
        retryAfterSec,
        remainingAttempts: retryAfterSec > 0 ? 0 : Math.max(0, MAX_FAILED_ATTEMPTS - entry.count)
    };
}

function clearFailedAttempts(clientKey) {
    failedAttemptsStore.delete(clientKey);
}

function signVaultToken(ttlMs = TOKEN_TTL_MS) {
    const now = Date.now();
    const payload = {
        v: 2,
        iat: now,
        exp: now + ttlMs,
        jti: crypto.randomBytes(12).toString('hex')
    };
    const encodedPayload = Buffer.from(JSON.stringify(payload), 'utf8').toString('base64url');
    const signature = crypto
        .createHmac('sha256', TOKEN_SECRET)
        .update(encodedPayload)
        .digest('base64url');
    return {
        token: `${encodedPayload}.${signature}`,
        expiresAt: payload.exp,
        ttlMs,
        jti: payload.jti
    };
}

function verifyVaultToken(token) {
    if (!token || typeof token !== 'string') {
        return { valid: false, reason: 'TOKEN_MISSING' };
    }
    const parts = token.trim().split('.');
    if (parts.length !== 2) {
        return { valid: false, reason: 'TOKEN_MALFORMED' };
    }
    const [encodedPayload, receivedSig] = parts;
    const expectedSig = crypto
        .createHmac('sha256', TOKEN_SECRET)
        .update(encodedPayload)
        .digest('base64url');

    if (!timingSafeHexEqual(receivedSig, expectedSig)) {
        return { valid: false, reason: 'TOKEN_INVALID_SIGNATURE' };
    }

    try {
        const parsed = JSON.parse(Buffer.from(encodedPayload, 'base64url').toString('utf8'));
        const now = Date.now();
        if (!parsed || parsed.v !== 2 || typeof parsed.exp !== 'number') {
            return { valid: false, reason: 'TOKEN_INVALID_PAYLOAD' };
        }
        if (parsed.exp <= now) {
            return { valid: false, reason: 'TOKEN_EXPIRED' };
        }
        if (parsed.jti && revokedTokenIds.has(parsed.jti)) {
            return { valid: false, reason: 'TOKEN_REVOKED' };
        }
        return { valid: true, payload: parsed };
    } catch (_) {
        return { valid: false, reason: 'TOKEN_PARSE_ERROR' };
    }
}

function extractBearerToken(req, parsedBody) {
    const authHeader = (req.headers && (req.headers.authorization || req.headers.Authorization)) || '';
    if (typeof authHeader === 'string' && authHeader.toLowerCase().startsWith('bearer ')) {
        return authHeader.slice(7).trim();
    }
    if (parsedBody && typeof parsedBody.vaultToken === 'string' && parsedBody.vaultToken.trim()) {
        return parsedBody.vaultToken.trim();
    }
    return '';
}

async function fetchWithTimeout(url, options = {}, timeoutMs = 18000) {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeoutMs);
    try {
        return await fetch(url, { ...options, signal: controller.signal });
    } finally {
        clearTimeout(timer);
    }
}

function parseGasResponse(text) {
    try {
        const parsed = JSON.parse(text);
        if (parsed && typeof parsed === 'object' && (parsed.status === 'success' || parsed.status === 'error')) {
            return parsed;
        }
        return {
            status: 'error',
            proxyNetworkError: true,
            message: 'Google Apps Script trả về định dạng không hợp lệ (không xác nhận xử lý).'
        };
    } catch (_) {}
    return {
        status: 'error',
        proxyNetworkError: true,
        message: 'Lỗi từ Google: ' + String(text || '').replace(/<[^>]+>/g, ' ').trim().substring(0, 120)
    };
}

async function callGas(action, payload) {
    const requestBody = JSON.stringify({ action, payload });
    const encodedReq = encodeURIComponent(requestBody);

    // Luôn ưu tiên GET ?req=...&_t=... vì doGet của GAS Web App xử lý đầy đủ toàn bộ action (doPost trên bản live có thể là webhook trả {"ok":true})
    if (encodedReq.length <= 7500) {
        try {
            const cacheBuster = `${Date.now()}_${Math.random().toString(36).slice(2, 7)}`;
            const getResp = await fetchWithTimeout(
                `${TARGET_GAS_URL}?req=${encodedReq}&_t=${cacheBuster}`,
                { method: 'GET', redirect: 'follow', cache: 'no-store' },
                18000
            );
            const getData = parseGasResponse(await getResp.text());
            if (getData && !getData.proxyNetworkError && (getData.status === 'success' || getData.status === 'error')) {
                return getData;
            }
        } catch (err) {
            if (err && err.name === 'AbortError') {
                throw err;
            }
        }
    }

    const postResp = await fetchWithTimeout(
        TARGET_GAS_URL,
        {
            method: 'POST',
            body: requestBody,
            headers: { 'Content-Type': 'text/plain;charset=utf-8' },
            redirect: 'follow'
        },
        18000
    );
    return parseGasResponse(await postResp.text());
}

const APPLE_MODEL_MAP = {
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

function resolveAppleHardwareIdServer(family, major, minor) {
    const famLow = String(family || '').toLowerCase();
    const key = `${famLow}${major},${minor}`;
    if (APPLE_MODEL_MAP[key]) return APPLE_MODEL_MAP[key];
    const majNum = Number(major);
    if (famLow === 'iphone' && Number.isFinite(majNum) && majNum >= 19) {
        return `iPhone ${majNum - 1} (${major}.${minor})`;
    }
    const famProper = famLow === 'ipad' ? 'iPad' : famLow === 'iphone' ? 'iPhone' : family;
    return `${famProper} (${major}.${minor})`;
}

function normalizeLoginDeviceName(raw) {
    let s = String(raw || '')
        .replace(/[\r\n\t]+/g, ' ')
        .replace(/\s+/g, ' ')
        .trim();
    if (!s) return '';
    s = s.replace(/\s+(?:tại|vào lúc|lúc|ngày|ở|in|at|from|near|on\s+\d|if\s+this|if\s+you|nếu\s+không|nếu\s+đây|not\s+you|secure\s+your|change\s+your|manage\s+your|time\s*:|location\s*:|vị\s*trí\s*:|thời\s*gian\s*:)\b[\s\S]*$/i, '').trim();
    s = s.replace(/\s*\((?:iOS|Android|Windows|macOS|Mac OS X|Linux|Mobile|App|TikTok)[^)]*\)?\s*$/i, '').trim();
    s = s.replace(/^[\s:\-–—•·.,;()\[\]"'`]+|[\s:\-–—•·.,;()\[\]"'`]+$/g, '').trim();
    if (!s) return '';

    const appleMatch = s.match(/^(iPhone|iPad)\s*(\d{1,2})\s*,\s*(\d{1,2})$/i);
    if (appleMatch) return resolveAppleHardwareIdServer(appleMatch[1], appleMatch[2], appleMatch[3]);
    s = s.replace(/\b(iPhone|iPad)\s*(\d{1,2})\s*,\s*(\d{1,2})\b/gi, (_, fam, maj, min) =>
        resolveAppleHardwareIdServer(fam, maj, min)
    );

    const compact = s.toLowerCase().replace(/\s+/g, '');
    if (APPLE_MODEL_MAP[compact]) return APPLE_MODEL_MAP[compact];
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

function extractLoginDeviceFromText(subject, body = '') {
    const combined = `${String(subject || '')}\n${String(body || '')}`;
    const isInvalid = (cand) => {
        if (!cand || cand.length < 2 || cand.length > 80) return true;
        if (/https?:\/\/|@/.test(cand)) return true;
        return /^(tiktok|google|microsoft|apple|email|mail|unknown|không xác định|đăng nhập|login|sign in|tài khoản|account)$/i.test(
            cand.toLowerCase()
        );
    };

    const patterns = [
        /(?:^|\n|\s)(?:device\s*type|loại\s*thiết\s*bị|tên\s*thiết\s*bị|device\s*name|thiết\s*bị|device|model)\s*[:：\-]\s*([^\n•|;]{2,80})/i,
        /(?:đăng\s*nhập\s*mới\s*(?:trên|từ|bằng)|đã\s*đăng\s*nhập\s*(?:trên|từ|bằng)|new\s*login\s*(?:on|from|via)|logged\s*in\s*(?:on|from|via)|signed\s*in\s*(?:on|from|via))\s+(?:thiết\s*bị\s+)?((?:iPhone|iPad)\s*\d{1,2}\s*,\s*\d{1,2}|[^\n.,!?()]{2,65})/i,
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

    for (const re of patterns) {
        const m = combined.match(re);
        if (m) {
            const raw = (m[1] || m[0] || '').trim();
            const norm = normalizeLoginDeviceName(raw);
            if (!isInvalid(norm)) return { device: norm, rawDevice: raw };
        }
    }
    return { device: '', rawDevice: '' };
}

function parseIncomingBody(req) {
    let raw = req.body;
    if (typeof raw === 'object' && raw !== null) {
        return raw;
    }
    if (typeof raw !== 'string' || !raw.trim()) {
        return {};
    }
    try {
        let parsed = JSON.parse(raw);
        if (typeof parsed === 'string') {
            parsed = JSON.parse(parsed);
        }
        return parsed && typeof parsed === 'object' ? parsed : {};
    } catch (_) {
        return {};
    }
}

export default async function handler(req, res) {
    setSecurityHeaders(res);

    if (req.method === 'OPTIONS') {
        res.setHeader('Allow', 'POST, OPTIONS');
        return res.status(204).end();
    }

    try {
        const parsedBody = parseIncomingBody(req);
        const action = String(parsedBody.action || '').trim();
        const payload = parsedBody.payload && typeof parsedBody.payload === 'object' ? { ...parsedBody.payload } : {};
        const clientKey = getClientKey(req);

        // =========================================================================
        // 1. GIAO THỨC XÁC THỰC BẢO MẬT MỚI CHO 2FA PRO (SERVER-SIDE AUTH + HMAC)
        // =========================================================================
        if (action === 'vaultHealth') {
            return res.status(200).json({
                status: 'success',
                data: {
                    mode: 'server-proxy-v2',
                    rateLimitWindowSec: Math.floor(RATE_WINDOW_MS / 1000),
                    maxAttempts: MAX_FAILED_ATTEMPTS,
                    serverTime: Date.now()
                }
            });
        }

        if (action === 'vaultAuth') {
            const rl = checkRateLimit(clientKey);
            if (rl.blocked) {
                return res.status(429).json({
                    status: 'error',
                    code: 'RATE_LIMITED',
                    retryAfterSec: rl.retryAfterSec,
                    remainingAttempts: 0,
                    message: `Quá nhiều lần nhập sai. Vui lòng thử lại sau ${rl.retryAfterSec} giây.`
                });
            }

            const rawPasscode = typeof payload.passcode === 'string' ? payload.passcode.trim() : '';
            const submittedHash =
                typeof payload.hash === 'string' && /^[a-f0-9]{64}$/i.test(payload.hash.trim())
                    ? payload.hash.trim().toLowerCase()
                    : rawPasscode
                      ? sha256Hex(rawPasscode)
                      : '';

            if (!submittedHash || !timingSafeHexEqual(submittedHash, SERVER_AUTH_HASH)) {
                const failInfo = recordFailedAttempt(clientKey);
                return res.status(failInfo.locked ? 429 : 401).json({
                    status: 'error',
                    code: failInfo.locked ? 'RATE_LIMITED' : 'AUTH_FAILED',
                    retryAfterSec: failInfo.retryAfterSec,
                    remainingAttempts: failInfo.remainingAttempts,
                    message: failInfo.locked
                        ? `Nhập sai quá ${MAX_FAILED_ATTEMPTS} lần. Đã tạm khóa ${failInfo.retryAfterSec} giây.`
                        : `Mật mã không chính xác (còn ${failInfo.remainingAttempts} lần thử).`
                });
            }

            clearFailedAttempts(clientKey);
            const issued = signVaultToken(TOKEN_TTL_MS);
            return res.status(200).json({
                status: 'success',
                data: {
                    token: issued.token,
                    expiresAt: issued.expiresAt,
                    ttlMs: issued.ttlMs,
                    cacheKey: VAULT_CACHE_KEY_B64,
                    serverTime: Date.now()
                }
            });
        }

        if (action === 'vaultRevoke') {
            const token = extractBearerToken(req, parsedBody);
            const verified = verifyVaultToken(token);
            if (verified.valid && verified.payload && verified.payload.jti) {
                pruneRevokedTokens(Date.now());
                revokedTokenIds.set(verified.payload.jti, verified.payload.exp);
            }
            return res.status(200).json({ status: 'success', data: { revoked: true } });
        }

        if (action === 'vaultRefresh') {
            const token = extractBearerToken(req, parsedBody);
            const verified = verifyVaultToken(token);
            if (!verified.valid) {
                return res.status(401).json({
                    status: 'error',
                    code: verified.reason,
                    message: 'Phiên xác thực đã hết hạn hoặc không hợp lệ.'
                });
            }
            const issued = signVaultToken(TOKEN_TTL_MS);
            return res.status(200).json({
                status: 'success',
                data: {
                    token: issued.token,
                    expiresAt: issued.expiresAt,
                    ttlMs: issued.ttlMs,
                    cacheKey: VAULT_CACHE_KEY_B64
                }
            });
        }

        // Cấp khóa tin cậy cho thiết bị (dùng cho Face ID WebAuthn hoặc mở khóa 1 chạm trên máy cá nhân)
        if (action === 'vaultIssueDeviceKey') {
            const token = extractBearerToken(req, parsedBody);
            const verified = verifyVaultToken(token);
            if (!verified.valid) {
                return res.status(401).json({
                    status: 'error',
                    code: verified.reason,
                    message: 'Cần đăng nhập hợp lệ trước khi kích hoạt thiết bị tin cậy.'
                });
            }
            const mode = payload.mode === 'passkey' ? 'passkey' : 'stealth';
            const credentialId = String(payload.credentialId || '').trim().slice(0, 256);
            const now = Date.now();
            const ttlMs = 30 * 24 * 60 * 60 * 1000; // 30 ngày
            const devPayload = {
                v: 'dev1',
                mode,
                cid: credentialId,
                iat: now,
                exp: now + ttlMs,
                jti: crypto.randomBytes(12).toString('hex')
            };
            const encoded = Buffer.from(JSON.stringify(devPayload), 'utf8').toString('base64url');
            const sig = crypto.createHmac('sha256', TOKEN_SECRET).update(`dev:${encoded}`).digest('base64url');
            return res.status(200).json({
                status: 'success',
                data: {
                    deviceKey: `${encoded}.${sig}`,
                    expiresAt: devPayload.exp,
                    mode
                }
            });
        }

        // Mở khóa nhanh bằng DeviceKey đã ký HMAC (từ Face ID trên iPhone hoặc phím 1 chạm trên máy đã tin cậy)
        if (action === 'vaultDeviceUnlock') {
            const rl = checkRateLimit(clientKey);
            if (rl.blocked) {
                return res.status(429).json({
                    status: 'error',
                    code: 'RATE_LIMITED',
                    retryAfterSec: rl.retryAfterSec,
                    message: `Vui lòng thử lại sau ${rl.retryAfterSec} giây.`
                });
            }

            const rawKey = String(payload.deviceKey || '').trim();
            const expectedCid = String(payload.credentialId || '').trim().slice(0, 256);
            const parts = rawKey.split('.');
            if (parts.length !== 2) {
                recordFailedAttempt(clientKey);
                return res.status(401).json({ status: 'error', code: 'DEVICE_KEY_INVALID', message: 'Khóa thiết bị không hợp lệ.' });
            }
            const [encoded, receivedSig] = parts;
            const expectedSig = crypto.createHmac('sha256', TOKEN_SECRET).update(`dev:${encoded}`).digest('base64url');
            if (!timingSafeHexEqual(receivedSig, expectedSig)) {
                recordFailedAttempt(clientKey);
                return res.status(401).json({ status: 'error', code: 'DEVICE_KEY_INVALID', message: 'Khóa thiết bị không hợp lệ.' });
            }

            try {
                const parsedDev = JSON.parse(Buffer.from(encoded, 'base64url').toString('utf8'));
                if (!parsedDev || parsedDev.v !== 'dev1' || typeof parsedDev.exp !== 'number' || parsedDev.exp <= Date.now()) {
                    return res.status(401).json({
                        status: 'error',
                        code: 'DEVICE_KEY_EXPIRED',
                        message: 'Thiết bị tin cậy đã hết hạn (30 ngày). Vui lòng đăng nhập lại bằng mật mã.'
                    });
                }
                if (parsedDev.cid && parsedDev.cid !== expectedCid) {
                    recordFailedAttempt(clientKey);
                    return res.status(401).json({ status: 'error', code: 'DEVICE_MISMATCH', message: 'Xác thực thiết bị không khớp.' });
                }
            } catch (_) {
                return res.status(401).json({ status: 'error', code: 'DEVICE_KEY_INVALID', message: 'Khóa thiết bị lỗi định dạng.' });
            }

            clearFailedAttempts(clientKey);
            const issued = signVaultToken(TOKEN_TTL_MS);
            return res.status(200).json({
                status: 'success',
                data: {
                    token: issued.token,
                    expiresAt: issued.expiresAt,
                    ttlMs: issued.ttlMs,
                    cacheKey: VAULT_CACHE_KEY_B64,
                    serverTime: Date.now()
                }
            });
        }

        // Kiểm tra xem request có dùng Bearer Token (2fa-pro.html) hay legacy payload.pass (2fa.html)
        const bearerToken = extractBearerToken(req, parsedBody);
        const isVaultV2Request = Boolean(bearerToken) || action === 'vaultBootstrap';

        if (isVaultV2Request) {
            const verified = verifyVaultToken(bearerToken);
            if (!verified.valid) {
                return res.status(401).json({
                    status: 'error',
                    code: verified.reason,
                    message: 'AUTH_FAILED: Phiên bảo mật đã hết hạn hoặc bị khóa. Vui lòng đăng nhập lại.'
                });
            }

            // Nạp song song nhiều sheet trong 1 lần gọi (phục vụ tìm kiếm xuyên suốt cả 6 bảng)
            if (action === 'vaultBootstrap') {
                const requestedSheets =
                    Array.isArray(payload.sheets) && payload.sheets.length > 0
                        ? payload.sheets.filter((s) => ALL_VAULT_SHEETS.includes(s))
                        : ALL_VAULT_SHEETS;
                const includeDevices = payload.includeDevices !== false;

                const sheetPromises = requestedSheets.map(async (sheetName) => {
                    try {
                        const resp = await callGas('getSheetData', {
                            sheetName,
                            pass: SERVER_AUTH_HASH
                        });
                        if (resp && resp.status === 'success' && Array.isArray(resp.data)) {
                            return { sheetName, ok: true, items: resp.data };
                        }
                        return {
                            sheetName,
                            ok: false,
                            items: [],
                            error: (resp && resp.message) || 'Không thể tải bảng'
                        };
                    } catch (err) {
                        return {
                            sheetName,
                            ok: false,
                            items: [],
                            error: (err && err.message) || 'Lỗi kết nối bảng'
                        };
                    }
                });

                const devicesPromise = includeDevices
                    ? callGas('getConfigDevices', { pass: SERVER_AUTH_HASH })
                          .then((r) => (r && r.status === 'success' && Array.isArray(r.data) ? r.data : []))
                          .catch(() => [])
                    : Promise.resolve(null);

                const [sheetResults, devices] = await Promise.all([Promise.all(sheetPromises), devicesPromise]);
                const sheetsMap = {};
                const errors = {};
                for (const sr of sheetResults) {
                    sheetsMap[sr.sheetName] = sr.items;
                    if (!sr.ok) errors[sr.sheetName] = sr.error;
                }

                // Tự động gia hạn token nếu còn dưới 10 phút
                let refreshedToken = null;
                if (verified.payload.exp - Date.now() < 10 * 60 * 1000) {
                    refreshedToken = signVaultToken(TOKEN_TTL_MS);
                }

                return res.status(200).json({
                    status: 'success',
                    data: {
                        sheets: sheetsMap,
                        errors,
                        devices,
                        fetchedAt: Date.now(),
                        refreshedToken
                    }
                });
            }

            // Lấy mã OTP Email MỚI NHẤT nghiêm ngặt trong vòng 15 phút (triệt tiêu mã cũ)
            if (action === 'getFreshEmailOtp') {
                const targetEmail = String(payload.targetEmail || '').trim();
                if (!targetEmail) {
                    return res.status(400).json({ status: 'error', message: 'Thiếu địa chỉ Email cần lấy mã.' });
                }
                const maxAgeMinutes = Math.min(15, Math.max(1, Number(payload.maxAgeMinutes) || 15));
                const maxAgeMs = maxAgeMinutes * 60 * 1000;
                const afterTimestamp = Number(payload.afterTimestamp) || 0;
                const excludeCodes = new Set(
                    (Array.isArray(payload.excludeCodes) ? payload.excludeCodes : []).map((c) => String(c || '').trim())
                );

                const [statusRes, verifyRes] = await Promise.all([
                    callGas('checkEmailForwardStatus', { targetEmail, pass: SERVER_AUTH_HASH }).catch(() => null),
                    callGas('getEmailVerificationCode', { targetEmail, pass: SERVER_AUTH_HASH }).catch(() => null)
                ]);

                if (statusRes && statusRes.proxyNetworkError && verifyRes && verifyRes.proxyNetworkError) {
                    return res.status(502).json(statusRes);
                }

                const statusData = statusRes && statusRes.status === 'success' ? statusRes.data : null;
                const verifyCode =
                    verifyRes && verifyRes.status === 'success' && typeof verifyRes.data === 'string'
                        ? verifyRes.data.trim()
                        : '';

                if (!statusData || statusData.hasMail === false) {
                    return res.status(200).json({
                        status: 'success',
                        data: {
                            code: '',
                            fresh: false,
                            stale: false,
                            hasMail: false,
                            serverTime: Date.now(),
                            message: 'Chưa tìm thấy email nào được chuyển tiếp cho tài khoản này.'
                        }
                    });
                }

                const latestDate = statusData.date || '';
                const latestTs = latestDate ? Date.parse(latestDate) : NaN;
                const nowMs = Date.now();
                const ageMs = Number.isFinite(latestTs) ? Math.max(0, nowMs - latestTs) : Infinity;
                const ageSec = Number.isFinite(ageMs) ? Math.floor(ageMs / 1000) : null;
                const ageMin = Number.isFinite(ageMs) ? Math.floor(ageMs / 60000) : null;

                // Chặn tuyệt đối mọi email cũ hơn 15 phút (hoặc không xác minh được thời gian)
                if (!Number.isFinite(latestTs) || ageMs > maxAgeMs) {
                    return res.status(200).json({
                        status: 'success',
                        data: {
                            code: '',
                            fresh: false,
                            stale: true,
                            hasMail: true,
                            latestDate,
                            latestTs: Number.isFinite(latestTs) ? latestTs : 0,
                            ageSec,
                            ageMin,
                            serverTime: nowMs,
                            message:
                                ageMin !== null
                                    ? `Email gần nhất đã cũ (${ageMin >= 60 ? Math.floor(ageMin / 60) + ' giờ' : ageMin + ' phút'} trước) — đã bỏ qua mã cũ.`
                                    : 'Không xác minh được thời gian email mới nhất — đã bỏ qua.'
                        }
                    });
                }

                // Nếu người dùng yêu cầu chờ email mới hơn mốc đã lấy trước đó
                if (afterTimestamp > 0 && latestTs <= afterTimestamp) {
                    return res.status(200).json({
                        status: 'success',
                        data: {
                            code: '',
                            fresh: false,
                            stale: true,
                            waitingForNewer: true,
                            hasMail: true,
                            latestDate,
                            latestTs,
                            ageSec,
                            ageMin,
                            serverTime: nowMs,
                            message: 'Chưa có email mới hơn lần lấy trước — đang tiếp tục chờ...'
                        }
                    });
                }

                const rawStatusCode = String(statusData.code || '').trim();
                const isValidOtpCode = (c) => {
                    if (!c || c === '184973') return false;
                    if (!/^\d{4,8}$/.test(c)) return false;
                    if (c.length === 4) {
                        const n = parseInt(c, 10);
                        if (n >= 2020 && n <= 2035) return false;
                    }
                    return true;
                };

                // Ưu tiên mã 6 số trực tiếp từ email mới nhất (latestMsg), sau đó mới tới verifyCode
                let chosenCode = '';
                if (/^\d{6}$/.test(rawStatusCode) && rawStatusCode !== '184973') {
                    chosenCode = rawStatusCode;
                } else if (isValidOtpCode(verifyCode)) {
                    chosenCode = verifyCode;
                } else if (isValidOtpCode(rawStatusCode)) {
                    chosenCode = rawStatusCode;
                }

                if (!chosenCode || excludeCodes.has(chosenCode)) {
                    return res.status(200).json({
                        status: 'success',
                        data: {
                            code: '',
                            fresh: false,
                            stale: true,
                            waitingForNewer: excludeCodes.has(chosenCode),
                            hasMail: true,
                            latestDate,
                            latestTs,
                            ageSec,
                            ageMin,
                            serverTime: nowMs,
                            message: excludeCodes.has(chosenCode)
                                ? 'Email mới nhất vẫn là mã cũ vừa lấy — đang chờ mã mới...'
                                : 'Email mới nhất trong 15 phút qua không chứa mã OTP hợp lệ.'
                        }
                    });
                }

                return res.status(200).json({
                    status: 'success',
                    data: {
                        code: chosenCode,
                        fresh: true,
                        stale: false,
                        hasMail: true,
                        latestDate,
                        latestTs,
                        ageSec,
                        ageMin,
                        subject: statusData.subject || '',
                        serverTime: nowMs
                    }
                });
            }

            // Lấy thông tin thiết bị vừa đăng nhập MỚI NHẤT trong vòng 15 phút từ Email chuyển tiếp về tino.hohr@gmail.com
            if (action === 'getLatestLoginDevice') {
                const targetEmail = String(payload.targetEmail || '').trim();
                const targetTiktok = String(payload.targetTiktok || '').trim().replace(/^@+/, '');
                const targetName = String(payload.targetName || '').trim();
                const maxAgeMinutes = Math.min(15, Math.max(1, Number(payload.maxAgeMinutes) || 15));
                const maxAgeMs = maxAgeMinutes * 60 * 1000;
                const afterTimestamp = Number(payload.afterTimestamp) || 0;
                const excludeMsgIds = Array.isArray(payload.excludeMsgIds)
                    ? payload.excludeMsgIds.map((x) => String(x || '').trim()).filter(Boolean)
                    : [];
                const excludeMsgSet = new Set(excludeMsgIds);

                if (!targetEmail && !targetTiktok) {
                    return res.status(400).json({ status: 'error', message: 'Thiếu địa chỉ Email cần kiểm tra thiết bị đăng nhập.' });
                }

                const gasRes = await callGas('getLatestLoginDevice', {
                    targetEmail,
                    targetTiktok,
                    targetName,
                    maxAgeMinutes,
                    afterTimestamp,
                    excludeMsgIds,
                    pass: SERVER_AUTH_HASH
                });

                if (gasRes && gasRes.proxyNetworkError) {
                    return res.status(502).json(gasRes);
                }

                const nowMs = Date.now();
                const rawData = gasRes && gasRes.status === 'success' ? gasRes.data : null;

                // Nếu GAS chưa triển khai bản mới có case getLatestLoginDevice -> rơi vào default trả về Array (getSheetData)
                if (!rawData || Array.isArray(rawData) || typeof rawData !== 'object') {
                    const fallbackStatus = await callGas('checkEmailForwardStatus', {
                        targetEmail,
                        pass: SERVER_AUTH_HASH
                    }).catch(() => null);
                    const stData = fallbackStatus && fallbackStatus.status === 'success' ? fallbackStatus.data : null;
                    const subj = (stData && stData.subject) || '';
                    const latestDate = (stData && stData.date) || '';
                    const latestTs = latestDate ? Date.parse(latestDate) : NaN;
                    const ageMs = Number.isFinite(latestTs) ? Math.max(0, nowMs - latestTs) : Infinity;
                    const ageSec = Number.isFinite(ageMs) ? Math.floor(ageMs / 1000) : null;
                    const isStale = !Number.isFinite(latestTs) || ageMs > maxAgeMs;
                    const extracted = isStale ? { device: '', rawDevice: '' } : extractLoginDeviceFromText(subj, '');

                    return res.status(200).json({
                        status: 'success',
                        data: {
                            found: Boolean(extracted.device),
                            stale: isStale,
                            alreadyUsed: false,
                            hasMail: Boolean(stData && stData.hasMail),
                            device: extracted.device,
                            rawDevice: extracted.rawDevice,
                            location: '',
                            timeText: '',
                            subject: subj,
                            date: latestDate,
                            latestTs: Number.isFinite(latestTs) ? latestTs : 0,
                            ageSec,
                            snippet: '',
                            needsGasDeploy: !extracted.device && !isStale,
                            serverTime: nowMs,
                            message: isStale
                                ? 'Chưa có email đăng nhập nào mới trong vòng 15 phút qua.'
                                : extracted.device
                                  ? 'Đã tách tên thiết bị từ tiêu đề email mới nhất.'
                                  : 'Google Apps Script chưa cập nhật hàm đọc nội dung email (2FA_Service.gs). Hãy triển khai phiên bản mới trên Apps Script hoặc dán nhanh nội dung email bên dưới.'
                        }
                    });
                }

                const latestDate = String(rawData.date || '');
                const latestTs = latestDate ? Date.parse(latestDate) : Number(rawData.ts) || NaN;
                const ageMs = Number.isFinite(latestTs) ? Math.max(0, nowMs - latestTs) : Infinity;
                const ageSec = Number.isFinite(ageMs) ? Math.floor(ageMs / 1000) : null;
                const ageMin = Number.isFinite(ageMs) ? Math.floor(ageMs / 60000) : null;
                const msgId = String(rawData.msgId || '').trim();

                // Chặn tuyệt đối mọi email đăng nhập đã nhập trước đó (trùng msgId hoặc <= afterTimestamp)
                const alreadyUsed = Boolean(
                    rawData.alreadyUsed ||
                        (msgId && excludeMsgSet.has(msgId)) ||
                        (afterTimestamp > 0 && Number.isFinite(latestTs) && latestTs <= afterTimestamp)
                );
                if (alreadyUsed) {
                    return res.status(200).json({
                        status: 'success',
                        data: {
                            found: false,
                            stale: false,
                            alreadyUsed: true,
                            hasMail: Boolean(rawData.hasMail),
                            msgId,
                            device: '',
                            rawDevice: '',
                            location: String(rawData.location || ''),
                            timeText: String(rawData.timeText || ''),
                            mentionedAccount: String(rawData.mentionedAccount || ''),
                            subject: String(rawData.subject || ''),
                            date: latestDate,
                            latestTs: Number.isFinite(latestTs) ? latestTs : 0,
                            ageSec,
                            snippet: '',
                            serverTime: nowMs,
                            message: 'Email đăng nhập gần nhất đã được thêm vào thiết bị rồi — chỉ quét email đăng nhập mới hơn.'
                        }
                    });
                }

                // Chặn tuyệt đối mọi email đăng nhập cũ hơn 15 phút
                const isStale = Boolean(rawData.stale) || (rawData.hasMail && (!Number.isFinite(latestTs) || ageMs > maxAgeMs));
                if (isStale) {
                    return res.status(200).json({
                        status: 'success',
                        data: {
                            found: false,
                            stale: true,
                            alreadyUsed: false,
                            hasMail: Boolean(rawData.hasMail),
                            msgId,
                            device: '',
                            rawDevice: '',
                            location: String(rawData.location || ''),
                            timeText: String(rawData.timeText || ''),
                            mentionedAccount: String(rawData.mentionedAccount || ''),
                            subject: String(rawData.subject || ''),
                            date: latestDate,
                            latestTs: Number.isFinite(latestTs) ? latestTs : 0,
                            ageSec,
                            snippet: '',
                            serverTime: nowMs,
                            message:
                                ageMin !== null
                                    ? `Email đăng nhập gần nhất đã cũ (${ageMin >= 60 ? Math.floor(ageMin / 60) + ' giờ' : ageMin + ' phút'} trước) — chỉ lấy trong vòng 15 phút gần đây.`
                                    : 'Chưa có email đăng nhập nào mới trong vòng 15 phút qua.'
                        }
                    });
                }

                const normDev =
                    normalizeLoginDeviceName(rawData.device || rawData.rawDevice || '') ||
                    extractLoginDeviceFromText(rawData.subject || '', rawData.snippet || '').device;

                return res.status(200).json({
                    status: 'success',
                    data: {
                        found: Boolean(normDev),
                        stale: false,
                        alreadyUsed: false,
                        hasMail: Boolean(rawData.hasMail),
                        msgId,
                        device: normDev,
                        rawDevice: String(rawData.rawDevice || normDev || ''),
                        location: String(rawData.location || ''),
                        timeText: String(rawData.timeText || ''),
                        mentionedAccount: String(rawData.mentionedAccount || ''),
                        subject: String(rawData.subject || ''),
                        date: latestDate,
                        latestTs: Number.isFinite(latestTs) ? latestTs : 0,
                        ageSec,
                        snippet: String(rawData.snippet || ''),
                        isLoginMail: Boolean(rawData.isLoginMail),
                        needsGasDeploy: false,
                        serverTime: nowMs,
                        message: String(
                            rawData.message ||
                                (normDev
                                    ? 'Đã tách thông tin thiết bị đăng nhập mới nhất trong 15 phút qua.'
                                    : 'Chưa có email đăng nhập mới nào trong vòng 15 phút qua.')
                        )
                    }
                });
            }

            // Chuyển tiếp action tiêu chuẩn tới GAS với SERVER_AUTH_HASH gắn phía server
            payload.pass = SERVER_AUTH_HASH;
            const gasData = await callGas(action, payload);
            if (gasData && gasData.proxyNetworkError) {
                return res.status(502).json(gasData);
            }
            if (
                (action === 'updateDeviceToMasterSheet' || action === 'updateTiktokIdToMasterSheet') &&
                gasData &&
                gasData.status === 'success' &&
                (!gasData.data || gasData.data.success !== true)
            ) {
                return res.status(502).json({
                    status: 'error',
                    message: 'Google Sheet chưa xác nhận đã ghi dữ liệu. Vui lòng thử lại.'
                });
            }
            return res.status(200).json(gasData);
        }

        // =========================================================================
        // 2. TƯƠNG THÍCH NGƯỢC 100% CHO 2FA.HTML CŨ (LEGACY REQUESTS)
        // =========================================================================
        const gasData = await callGas(action, payload);
        if (gasData && gasData.proxyNetworkError) {
            return res.status(502).json(gasData);
        }
        return res.status(200).json(gasData);
    } catch (error) {
        const msg =
            error && error.name === 'AbortError'
                ? 'Hết thời gian kết nối tới Google Apps Script (timeout)'
                : (error && error.message) || 'Lỗi proxy không xác định';
        return res.status(502).json({ status: 'error', proxyNetworkError: true, message: msg });
    }
}
