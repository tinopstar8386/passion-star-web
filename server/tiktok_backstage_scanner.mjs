// tiktok_backstage_scanner.mjs
// Kết nối trình duyệt Edge/Chrome với profile đăng nhập riêng (lưu ngoài repo) để quét lịch sử Phiên LIVE
// từ https://live-backstage.tiktok.com/portal/anchor/detail?activeTab=videos&enter_from=anchor_list_page&username=<id>
// Lưu ý: Người dùng tự đăng nhập 1 lần trên cửa sổ trình duyệt thật; không bao giờ vượt CAPTCHA/xác minh.

import { spawn } from 'child_process';
import fs from 'fs';
import os from 'os';
import path from 'path';

const CDP_PORT = Number(process.env.BACKSTAGE_CDP_PORT) || 9388;
const PROFILE_DIR = path.join(
    process.env.LOCALAPPDATA || os.tmpdir(),
    'PassionStar',
    'TikTokBackstageProfile'
);

const BROWSER_CANDIDATES = [
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe'
];

let browserProc = null;
let browserIsHeadless = false;

export const scanProgress = {
    scanning: false,
    currentIndex: 0,
    total: 0,
    currentUsername: '',
    currentDisplayName: '',
    stage: 'idle', // idle | launching | scanning | needs_login | done | error
    message: '',
    startedAt: 0,
    updatedAt: 0
};

function setProgress(patch) {
    Object.assign(scanProgress, patch, { updatedAt: Date.now() });
}

export function findBrowserExecutable() {
    for (const p of BROWSER_CANDIDATES) {
        if (fs.existsSync(p)) return p;
    }
    return null;
}

export function buildBackstageUrl(username) {
    const clean = String(username || '').trim().replace(/^@+/, '');
    if (!clean) return 'https://live-backstage.tiktok.com/portal/anchor/list';
    return `https://live-backstage.tiktok.com/portal/anchor/detail?activeTab=videos&enter_from=anchor_list_page&username=${encodeURIComponent(clean)}`;
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function fetchCdpTargets() {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), 1800);
    try {
        const resp = await fetch(`http://127.0.0.1:${CDP_PORT}/json/list`, { signal: controller.signal });
        if (!resp.ok) return null;
        return await resp.json();
    } catch (_) {
        return null;
    } finally {
        clearTimeout(timer);
    }
}

async function closeExistingCdpBrowser() {
    const targets = await fetchCdpTargets();
    if (!targets || !Array.isArray(targets)) return;
    const page = targets.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
    if (page) {
        const tmp = new CdpClient(page.webSocketDebuggerUrl);
        try {
            await tmp.connect();
            await tmp.send('Browser.close').catch(() => {});
        } catch (_) {}
        finally { tmp.close(); }
    }
    try { browserProc?.kill(); } catch (_) {}
    browserProc = null;
    browserIsHeadless = false;
    // Đợi tiến trình nhả lock profile
    for (let i = 0; i < 15; i++) {
        await sleep(200);
        const check = await fetchCdpTargets();
        if (!check) break;
    }
}

async function ensureBrowserRunning(initialUrl = 'https://live-backstage.tiktok.com/', { headless = true } = {}) {
    let targets = await fetchCdpTargets();
    if (targets && Array.isArray(targets)) {
        const page = targets.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
        if (page) {
            // Nếu yêu cầu cửa sổ hiển thị (để đăng nhập) nhưng đang chạy headless -> đóng headless và mở cửa sổ thật
            if (!headless && browserIsHeadless) {
                await closeExistingCdpBrowser();
            } else {
                return { page, launchedHere: false };
            }
        }
    }

    const exe = findBrowserExecutable();
    if (!exe) {
        throw new Error('Không tìm thấy Microsoft Edge hoặc Google Chrome trên máy tính.');
    }

    fs.mkdirSync(PROFILE_DIR, { recursive: true });
    setProgress({
        stage: 'launching',
        message: headless
            ? 'Đang khởi chạy chế độ quét ngầm (ẩn hoàn toàn)...'
            : 'Đang mở cửa sổ đăng nhập TikTok Backstage...'
    });

    const args = [
        ...(headless ? ['--headless=new', '--disable-gpu'] : []),
        `--remote-debugging-port=${CDP_PORT}`,
        `--user-data-dir=${PROFILE_DIR}`,
        '--no-first-run',
        '--no-default-browser-check',
        '--window-size=1280,900',
        initialUrl
    ];

    browserProc = spawn(exe, args, { detached: true, stdio: 'ignore' });
    browserProc.unref();
    browserIsHeadless = Boolean(headless);

    for (let i = 0; i < 40; i++) {
        await sleep(300);
        targets = await fetchCdpTargets();
        if (targets && Array.isArray(targets)) {
            const page = targets.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
            if (page) return { page, launchedHere: true };
        }
    }
    throw new Error('Không thể kết nối tới trình duyệt Backstage (CDP timeout). Hãy thử đóng cửa sổ Backstage cũ rồi bấm lại.');
}

class CdpClient {
    constructor(wsUrl) {
        this.wsUrl = wsUrl;
        this.ws = null;
        this.seq = 1;
        this.pending = new Map();
    }

    async connect() {
        this.ws = new WebSocket(this.wsUrl);
        await new Promise((resolve, reject) => {
            const t = setTimeout(() => reject(new Error('WebSocket CDP timeout')), 8000);
            this.ws.onopen = () => { clearTimeout(t); resolve(); };
            this.ws.onerror = (err) => { clearTimeout(t); reject(new Error('Lỗi kết nối WebSocket CDP: ' + (err?.message || ''))); };
        });
        this.ws.onmessage = (ev) => {
            try {
                const msg = JSON.parse(ev.data);
                if (msg.id && this.pending.has(msg.id)) {
                    const { resolve, reject } = this.pending.get(msg.id);
                    this.pending.delete(msg.id);
                    if (msg.error) reject(new Error(msg.error.message || JSON.stringify(msg.error)));
                    else resolve(msg.result);
                }
            } catch (_) {}
        };
    }

    send(method, params = {}, timeoutMs = 15000) {
        return new Promise((resolve, reject) => {
            const id = this.seq++;
            const timer = setTimeout(() => {
                this.pending.delete(id);
                reject(new Error(`CDP timeout: ${method}`));
            }, timeoutMs);
            this.pending.set(id, {
                resolve: (val) => { clearTimeout(timer); resolve(val); },
                reject: (err) => { clearTimeout(timer); reject(err); }
            });
            this.ws.send(JSON.stringify({ id, method, params }));
        });
    }

    async evaluate(expression) {
        const res = await this.send('Runtime.evaluate', {
            expression,
            returnByValue: true,
            awaitPromise: true
        });
        if (res && res.exceptionDetails) {
            throw new Error(res.exceptionDetails.text || 'Lỗi thực thi JS trên trang Backstage');
        }
        return res?.result?.value;
    }

    close() {
        try { this.ws?.close(); } catch (_) {}
        this.pending.clear();
    }
}

// ==================== PARSER CHO DỮ LIỆU BACKSTAGE (DÙNG CHUNG CHO CDP & TEST) ====================

function pad2(n) { return String(n).padStart(2, '0'); }

export function parseDurationTextToSeconds(raw) {
    const s = String(raw || '').trim().toLowerCase();
    if (!s) return null;
    let total = 0;
    let matched = false;

    const hMatch = s.match(/(\d+)\s*(?:giờ|gio|hr|hrs|hour|hours|h|小时|時|时)/i);
    const mMatch = s.match(/(\d+)\s*(?:phút|phut|min|mins|minute|minutes|m|分钟|分)/i);
    const sMatch = s.match(/(\d+)\s*(?:giây|giay|sec|secs|second|seconds|s|秒)/i);

    if (hMatch) { total += Number(hMatch[1]) * 3600; matched = true; }
    if (mMatch) { total += Number(mMatch[1]) * 60; matched = true; }
    if (sMatch) { total += Number(sMatch[1]); matched = true; }

    if (matched) return total;

    // HH:MM:SS format
    const hms = s.match(/^(\d{1,2}):(\d{2}):(\d{2})$/);
    if (hms) {
        return Number(hms[1]) * 3600 + Number(hms[2]) * 60 + Number(hms[3]);
    }
    return null;
}

export function detectDateOrderFromSamples(rawStrings, pageHint = '') {
    let sawFirstOver12 = false;
    let sawSecondOver12 = false;
    const slashRe = /\b(\d{1,2})[\/\-](\d{1,2})[\/\-](\d{4})\b/g;

    for (const txt of rawStrings) {
        let m;
        while ((m = slashRe.exec(String(txt || ''))) !== null) {
            const a = Number(m[1]);
            const b = Number(m[2]);
            if (a > 12) sawFirstOver12 = true;
            if (b > 12) sawSecondOver12 = true;
        }
    }

    if (sawFirstOver12 && !sawSecondOver12) return 'DMY';
    if (sawSecondOver12 && !sawFirstOver12) return 'MDY';

    const hint = String(pageHint || '').toLowerCase();
    if (/phiên live|thời gian bắt đầu|thời lượng|phút|giây/.test(hint)) return 'DMY';
    if (/live streams|information summary|first live|latest live|creator details|en-us|\ben\b/.test(hint)) return 'MDY';
    return 'DMY';
}

export function parseBackstageDateTime(raw, dateOrder = 'DMY') {
    const str = String(raw || '').trim();
    if (!str) return null;

    let y, mo, d, h, mi, sec = 0;

    // Format 1: YYYY-MM-DD HH:MM(:SS) or YYYY/MM/DD HH:MM(:SS)
    let m = str.match(/(\d{4})[\/\-](\d{1,2})[\/\-](\d{1,2})[\sT]+(\d{1,2}):(\d{2})(?::(\d{2}))?(?:\s*(am|pm))?/i);
    if (m) {
        y = Number(m[1]); mo = Number(m[2]); d = Number(m[3]);
        h = Number(m[4]); mi = Number(m[5]); sec = Number(m[6] || 0);
        const ap = (m[7] || '').toLowerCase();
        if (ap === 'pm' && h >= 1 && h < 12) h += 12;
        else if (ap === 'am' && h === 12) h = 0;
    } else {
        // Format 2: DD/MM/YYYY HH:MM(:SS) or MM/DD/YYYY HH:MM(:SS)
        m = str.match(/(\d{1,2})[\/\-](\d{1,2})[\/\-](\d{4})[\s,]+(\d{1,2}):(\d{2})(?::(\d{2}))?(?:\s*(am|pm))?/i);
        if (!m) return null;
        const a = Number(m[1]);
        const b = Number(m[2]);
        y = Number(m[3]);
        if (a > 12) { d = a; mo = b; }
        else if (b > 12) { mo = a; d = b; }
        else if (dateOrder === 'MDY') { mo = a; d = b; }
        else { d = a; mo = b; }
        h = Number(m[4]); mi = Number(m[5]); sec = Number(m[6] || 0);
        const ap = (m[7] || '').toLowerCase();
        if (ap === 'pm' && h >= 1 && h < 12) h += 12;
        else if (ap === 'am' && h === 12) h = 0;
    }

    if (mo < 1 || mo > 12 || d < 1 || d > 31 || h < 0 || h > 23 || mi < 0 || mi > 59 || sec < 0 || sec > 59) {
        return null;
    }

    const ts = new Date(y, mo - 1, d, h, mi, sec).getTime();
    return {
        isoDate: `${y}-${pad2(mo)}-${pad2(d)}`,
        timeHM: `${pad2(h)}:${pad2(mi)}`,
        timeHMS: `${pad2(h)}:${pad2(mi)}:${pad2(sec)}`,
        ts,
        raw: str
    };
}

export function normalizeRawRowsToSessions(rawRows, pageHint = '', extraDateSamples = []) {
    const dtRe = /(?:\d{4}[\/\-]\d{1,2}[\/\-]\d{1,2}|\d{1,2}[\/\-]\d{1,2}[\/\-]\d{4})[\sT,]+\d{1,2}:\d{2}(?::\d{2})?(?:\s*(?:am|pm))?/gi;
    const allSamples = [...extraDateSamples];
    for (const row of rawRows) {
        if (Array.isArray(row.cells)) allSamples.push(...row.cells);
        if (row.text) allSamples.push(row.text);
    }
    const dateOrder = detectDateOrderFromSamples(allSamples, pageHint);

    const sessions = [];
    const seenKeys = new Set();

    for (const row of rawRows) {
        const joined = Array.isArray(row.cells) && row.cells.length > 0 ? row.cells.join('\t') : String(row.text || '');
        const matches = joined.match(dtRe);
        if (!matches || matches.length < 2) continue;

        const startDt = parseBackstageDateTime(matches[0], dateOrder);
        const endDt = parseBackstageDateTime(matches[1], dateOrder);
        if (!startDt || !endDt) continue;

        let durationText = '';
        let durationSec = null;
        if (Array.isArray(row.cells)) {
            for (const c of row.cells) {
                const sec = parseDurationTextToSeconds(c);
                if (sec !== null && !dtRe.test(c)) {
                    durationSec = sec;
                    durationText = String(c).trim();
                    break;
                }
            }
        }

        if (durationSec === null) {
            const diffSec = Math.round((endDt.ts - startDt.ts) / 1000);
            if (diffSec >= 0 && diffSec < 86400 * 2) {
                durationSec = diffSec;
            }
        }

        // Tính phút ưu tiên khớp với cột "Thời lượng LIVE" của TikTok Backstage (làm tròn xuống giây lẻ để không tính gian KPI),
        // nếu 0 phút mà >0 giây thì tối thiểu 1 phút.
        let minutes = 0;
        if (durationSec !== null && durationSec >= 0) {
            minutes = Math.floor(durationSec / 60);
            if (minutes === 0 && durationSec > 0) minutes = 1;
        } else {
            const [sh, sm] = startDt.timeHM.split(':').map(Number);
            const [eh, em] = endDt.timeHM.split(':').map(Number);
            let diff = (eh * 60 + em) - (sh * 60 + sm);
            if (diff < 0) diff += 1440;
            minutes = Math.max(0, diff);
        }

        const dedupKey = `${startDt.isoDate}|${startDt.timeHMS}|${endDt.timeHMS}`;
        if (seenKeys.has(dedupKey)) continue;
        seenKeys.add(dedupKey);

        sessions.push({
            date: startDt.isoDate,
            startTime: startDt.timeHM,
            endTime: endDt.timeHM,
            startRaw: startDt.raw,
            endRaw: endDt.raw,
            minutes,
            durationSec,
            durationText: durationText || `${minutes} phút`
        });
    }

    sessions.sort((a, b) => (b.date + b.startTime).localeCompare(a.date + a.startTime));
    return sessions;
}

// ==================== API FUNCTIONS ====================

export async function getBackstageStatus() {
    const browserExe = findBrowserExecutable();
    const targets = await fetchCdpTargets();
    let browserOpen = false;
    let currentUrl = '';

    if (targets && Array.isArray(targets)) {
        const page = targets.find((t) => t.type === 'page');
        if (page) {
            browserOpen = true;
            currentUrl = page.url || '';
        }
    }

    return {
        ok: true,
        bridge: 'passion-star-backstage-v1',
        browserFound: Boolean(browserExe),
        browserOpen,
        currentUrl,
        cdpPort: CDP_PORT,
        profileDir: PROFILE_DIR,
        progress: { ...scanProgress }
    };
}

export async function openBackstageLogin(username = '') {
    const targetUrl = buildBackstageUrl(username);
    const { page } = await ensureBrowserRunning(targetUrl, { headless: false });
    const client = new CdpClient(page.webSocketDebuggerUrl);
    try {
        await client.connect();
        await client.send('Page.enable');
        try {
            const win = await client.send('Browser.getWindowForTarget');
            if (win?.windowId) {
                await client.send('Browser.setWindowBounds', { windowId: win.windowId, bounds: { windowState: 'normal' } });
            }
        } catch (_) {}
        await client.send('Page.bringToFront').catch(() => {});
        const cur = await client.evaluate('location.href').catch(() => '');
        if (!cur || !cur.includes('live-backstage.tiktok.com')) {
            await client.send('Page.navigate', { url: targetUrl });
        }
        setProgress({ stage: 'idle', message: 'Đã mở cửa sổ TikTok LIVE Backstage' });
        return {
            ok: true,
            url: targetUrl,
            message: 'Đã mở cửa sổ TikTok LIVE Backstage. Đăng nhập xong bạn có thể đóng cửa sổ đó — các lần quét sau sẽ tự chạy ngầm ẩn hoàn toàn.'
        };
    } finally {
        client.close();
    }
}

const EXTRACT_PAGE_SCRIPT = `(() => {
    const href = location.href || '';
    const title = document.title || '';
    const bodyText = (document.body && document.body.innerText) ? document.body.innerText : '';
    const lowerText = bodyText.toLowerCase();

    // Phát hiện trang yêu cầu đăng nhập hoặc xác minh/CAPTCHA (CHỈ tính khi phần tử thực sự đang hiển thị)
    const isVisibleEl = (el) => {
        if (!el) return false;
        const st = window.getComputedStyle(el);
        if (!st || st.display === 'none' || st.visibility === 'hidden' || Number(st.opacity) < 0.1) return false;
        const r = el.getBoundingClientRect();
        return r.width > 120 && r.height > 120;
    };

    const isLoginUrl = /\\/login\\b|passport|accounts\\.tiktok|auth\\/login/i.test(href);
    const captchaCandidates = Array.from(document.querySelectorAll(
        '.secsdk-captcha-drag-wrapper, .captcha_verify_container, [class*="captcha-verify"], iframe[src*="captcha"], [role="dialog"][class*="captcha"]'
    ));
    const hasVisibleCaptcha = captchaCandidates.some(isVisibleEl);
    const hasPasswordInput = Array.from(document.querySelectorAll('input[type="password"]')).some(el => {
        const r = el.getBoundingClientRect();
        return r.width > 40 && r.height > 16;
    });
    const hasBackstageHeader = /phiên live|tóm tắt thông tin|buổi live mới nhất|live streams|live sessions|information summary|creator details|first live|latest live|直播场次/i.test(lowerText);
    const hasCaptcha = hasVisibleCaptcha && !hasBackstageHeader;
    const needsLogin = isLoginUrl || hasVisibleCaptcha || (hasPasswordInput && !hasBackstageHeader);

    // Kiểm tra xem tab "Phiên LIVE" / "LIVE streams" đã được chọn hay chưa
    let sessionsTabClicked = false;
    let hasSessionsTab = false;
    if (!needsLogin) {
        const tabEls = Array.from(document.querySelectorAll('[role="tab"], .arco-tabs-header-title, [class*="tab-item"], button, a, div'));
        for (const el of tabEls) {
            if (el.children && el.children.length > 2) continue;
            const txt = (el.innerText || '').trim();
            if (/^(Phiên LIVE|LIVE streams|LIVE sessions|直播场次)$/i.test(txt)) {
                hasSessionsTab = true;
                const cls = String(el.className || '') + ' ' + String(el.parentElement?.className || '');
                const isActive = el.getAttribute('aria-selected') === 'true' || /active|selected/i.test(cls);
                if (!isActive) {
                    el.click();
                    sessionsTabClicked = true;
                }
                break;
            }
        }
    }

    // Trích xuất dòng bảng Phiên LIVE
    const rawRows = [];
    const dtTestRe = /(?:\\d{4}[\\/\\-]\\d{1,2}[\\/\\-]\\d{1,2}|\\d{1,2}[\\/\\-]\\d{1,2}[\\/\\-]\\d{4})[\\sT,]+\\d{1,2}:\\d{2}/g;

    const trList = Array.from(document.querySelectorAll('table tbody tr, [role="row"]'));
    for (const tr of trList) {
        if (tr.closest('thead')) continue;
        const cells = Array.from(tr.querySelectorAll('td, [role="cell"]'))
            .map(td => (td.innerText || '').replace(/\\s+/g, ' ').trim())
            .filter(Boolean);
        const text = cells.length ? cells.join('\\t') : (tr.innerText || '').replace(/\\s+/g, ' ').trim();
        const matches = text.match(dtTestRe);
        if (matches && matches.length >= 2) {
            rawRows.push({ cells, text });
        }
    }

    // Fallback nếu Backstage render bằng div không dùng <tr>
    if (rawRows.length === 0 && !needsLogin) {
        const lines = bodyText.split(/\\r?\\n/).map(l => l.trim()).filter(Boolean);
        for (let i = 0; i < lines.length; i++) {
            const curMatches = lines[i].match(dtTestRe);
            if (curMatches && curMatches.length >= 2) {
                rawRows.push({ cells: [lines[i]], text: lines[i] });
            } else if (curMatches && curMatches.length === 1 && i + 1 < lines.length) {
                const nextMatches = lines[i + 1].match(dtTestRe);
                if (nextMatches && nextMatches.length === 1) {
                    const durLine = (i + 2 < lines.length) ? lines[i + 2] : '';
                    rawRows.push({
                        cells: [lines[i], lines[i + 1], durLine],
                        text: lines[i] + '\\t' + lines[i + 1] + (durLine ? '\\t' + durLine : '')
                    });
                    i++;
                }
            }
        }
    }

    // Kiểm tra trạng thái "Không có dữ liệu" / "No data"
    const hasEmptyState = /không có dữ liệu|chưa có phiên live|no data|no live sessions|暂无数据|empty/i.test(lowerText)
        && rawRows.length === 0
        && hasBackstageHeader;

    // Trích xuất "Buổi LIVE đầu tiên" và "Buổi LIVE mới nhất" để tham chiếu định dạng ngày
    const summaryDates = [];
    const allDtMatches = bodyText.match(dtTestRe) || [];
    for (let i = 0; i < Math.min(6, allDtMatches.length); i++) summaryDates.push(allDtMatches[i]);

    // Kiểm tra xem có nút sang trang tiếp theo không
    const nextBtn = document.querySelector(
        '.arco-pagination-item-next:not(.arco-pagination-item-disabled), ' +
        'li.ant-pagination-next:not(.ant-pagination-disabled) button, ' +
        'button[aria-label*="Next"]:not([disabled]), ' +
        'button[aria-label*="Tiếp"]:not([disabled])'
    );
    const hasNextPage = Boolean(nextBtn && !nextBtn.disabled && !nextBtn.classList.contains('arco-pagination-item-disabled'));

    return {
        href,
        title,
        lang: document.documentElement.lang || '',
        needsLogin,
        hasCaptcha,
        hasBackstageHeader,
        hasSessionsTab,
        sessionsTabClicked,
        hasEmptyState,
        hasNextPage,
        rawRows,
        summaryDates,
        snippet: bodyText.slice(0, 400)
    };
})()`;

const CLICK_NEXT_PAGE_SCRIPT = `(() => {
    const nextBtn = document.querySelector(
        '.arco-pagination-item-next:not(.arco-pagination-item-disabled), ' +
        'li.ant-pagination-next:not(.ant-pagination-disabled) button, ' +
        'button[aria-label*="Next"]:not([disabled]), ' +
        'button[aria-label*="Tiếp"]:not([disabled])'
    );
    if (!nextBtn || nextBtn.disabled) return false;
    nextBtn.click();
    return true;
})()`;

async function scanSingleAccountOnPage(client, username, targetMonthPrefix) {
    const url = buildBackstageUrl(username);
    await client.send('Page.navigate', { url });

    // Đợi DOM tải dữ liệu bảng Phiên LIVE (tối đa ~14 giây)
    let snap = null;
    for (let attempt = 0; attempt < 28; attempt++) {
        await sleep(500);
        try {
            snap = await client.evaluate(EXTRACT_PAGE_SCRIPT);
        } catch (_) {
            continue;
        }
        if (!snap) continue;
        if (snap.needsLogin) {
            await client.send('Page.bringToFront').catch(() => {});
            return {
                username,
                ok: false,
                needsLogin: true,
                hasCaptcha: Boolean(snap.hasCaptcha),
                error: snap.hasCaptcha
                    ? 'TikTok yêu cầu xác minh (CAPTCHA). Vui lòng hoàn tất trực tiếp trên cửa sổ Backstage rồi bấm Quét lại.'
                    : 'Chưa đăng nhập TikTok LIVE Backstage. Vui lòng đăng nhập trên cửa sổ Backstage vừa mở rồi bấm Quét lại.'
            };
        }
        if (snap.sessionsTabClicked) {
            await sleep(700);
            continue;
        }
        if (snap.hasBackstageHeader && (!snap.rawRows || snap.rawRows.length === 0) && attempt === 3) {
            // Cuộn nhẹ xuống khu vực bảng LIVE streams đề phòng Backstage lazy-load bảng
            await client.evaluate('window.scrollTo(0, 650)').catch(() => {});
        }
        if (snap.rawRows && snap.rawRows.length > 0) {
            // Chờ thêm 400ms để chắc chắn bảng đã render đủ các dòng
            await sleep(400);
            snap = await client.evaluate(EXTRACT_PAGE_SCRIPT).catch(() => snap);
            break;
        }
        if (snap.hasEmptyState && attempt >= 4) {
            break;
        }
    }

    if (!snap) {
        return { username, ok: false, error: 'Không đọc được nội dung trang Backstage (hết thời gian chờ).' };
    }

    const allRawRows = [...(snap.rawRows || [])];
    const pageHint = `${snap.lang} ${snap.snippet}`;
    const summaryDates = [...(snap.summaryDates || [])];
    let reachedEndOfHistory = !snap.hasNextPage;

    // Nếu đang quét 1 tháng cụ thể và vẫn còn trang sau + dòng cũ nhất vẫn nằm trong tháng mục tiêu (hoặc mới hơn), tự lật tối đa 3 trang
    const monthStartISO = targetMonthPrefix ? `${targetMonthPrefix}-01` : '';
    let pageNum = 1;
    while (monthStartISO && snap.hasNextPage && pageNum < 4) {
        const currentSessions = normalizeRawRowsToSessions(allRawRows, pageHint, summaryDates);
        const oldestDate = currentSessions.length ? currentSessions[currentSessions.length - 1].date : '';
        if (oldestDate && oldestDate < monthStartISO) {
            reachedEndOfHistory = true;
            break;
        }
        const clicked = await client.evaluate(CLICK_NEXT_PAGE_SCRIPT).catch(() => false);
        if (!clicked) {
            reachedEndOfHistory = true;
            break;
        }
        pageNum++;
        const prevFirst = snap.rawRows?.[0]?.text || '';
        let nextSnap = null;
        for (let w = 0; w < 14; w++) {
            await sleep(450);
            const cur = await client.evaluate(EXTRACT_PAGE_SCRIPT).catch(() => null);
            if (!cur) continue;
            const curFirst = cur.rawRows?.[0]?.text || '';
            if (curFirst && curFirst !== prevFirst) {
                nextSnap = cur;
                break;
            }
        }
        if (!nextSnap || !nextSnap.rawRows || nextSnap.rawRows.length === 0) {
            reachedEndOfHistory = true;
            break;
        }
        snap = nextSnap;
        allRawRows.push(...snap.rawRows);
        reachedEndOfHistory = !snap.hasNextPage;
    }

    const sessions = normalizeRawRowsToSessions(allRawRows, pageHint, summaryDates);
    const oldestSessionDate = sessions.length ? sessions[sessions.length - 1].date : null;

    return {
        username,
        ok: true,
        url,
        pagesScanned: pageNum,
        reachedEndOfHistory,
        oldestSessionDate,
        sessions
    };
}

export async function scanBackstageAccounts({ accounts = [], targetYear, targetMonth } = {}) {
    if (scanProgress.scanning) {
        throw new Error('Đang có một lượt quét Backstage chạy. Vui lòng đợi hoàn tất.');
    }

    const list = (Array.isArray(accounts) ? accounts : [])
        .map((a) => ({
            id: a.id || '',
            username: String(a.username || a.accountName || '').trim().replace(/^@+/, ''),
            displayName: a.displayName || a.username || a.accountName || ''
        }))
        .filter((a) => a.username);

    if (list.length === 0) {
        throw new Error('Không có tài khoản TikTok hợp lệ nào để quét.');
    }

    const targetMonthPrefix = (targetYear && targetMonth >= 1 && targetMonth <= 12)
        ? `${targetYear}-${pad2(targetMonth)}`
        : '';

    setProgress({
        scanning: true,
        currentIndex: 0,
        total: list.length,
        currentUsername: '',
        currentDisplayName: '',
        stage: 'launching',
        message: 'Đang kết nối trình duyệt TikTok Backstage...',
        startedAt: Date.now()
    });

    let client = null;
    let shouldCloseHeadlessOnExit = false;
    try {
        const firstUrl = buildBackstageUrl(list[0].username);
        const { page, launchedHere } = await ensureBrowserRunning(firstUrl, { headless: true });
        shouldCloseHeadlessOnExit = launchedHere && browserIsHeadless;
        client = new CdpClient(page.webSocketDebuggerUrl);
        await client.connect();
        await client.send('Page.enable');
        await client.send('Runtime.enable');

        // Nếu đang tận dụng cửa sổ Edge cũ còn mở, tự thu nhỏ xuống thanh tác vụ để không che màn hình làm việc
        if (!browserIsHeadless) {
            try {
                const win = await client.send('Browser.getWindowForTarget');
                if (win?.windowId) {
                    await client.send('Browser.setWindowBounds', { windowId: win.windowId, bounds: { windowState: 'minimized' } });
                }
            } catch (_) {}
        }

        const results = [];
        for (let i = 0; i < list.length; i++) {
            const item = list[i];
            setProgress({
                currentIndex: i + 1,
                currentUsername: item.username,
                currentDisplayName: item.displayName,
                stage: 'scanning',
                message: `Đang quét ngầm (${i + 1}/${list.length}): ${item.displayName} (@${item.username})...`
            });

            const res = await scanSingleAccountOnPage(client, item.username, targetMonthPrefix);
            results.push({ accountId: item.id, displayName: item.displayName, ...res });

            if (res.needsLogin) {
                // Nếu quét ngầm phát hiện hết phiên đăng nhập -> tự mở cửa sổ thật để người dùng đăng nhập lại
                if (browserIsHeadless) {
                    client.close();
                    client = null;
                    shouldCloseHeadlessOnExit = false;
                    await closeExistingCdpBrowser();
                    await openBackstageLogin(item.username).catch(() => {});
                }
                setProgress({
                    scanning: false,
                    stage: 'needs_login',
                    message: res.error
                });
                return {
                    ok: false,
                    needsLogin: true,
                    hasCaptcha: Boolean(res.hasCaptcha),
                    message: res.error,
                    results
                };
            }
        }

        setProgress({
            scanning: false,
            stage: 'done',
            message: `Đã quét ngầm xong ${results.length} tài khoản!`
        });

        return {
            ok: true,
            scannedAt: Date.now(),
            targetMonthPrefix,
            results
        };
    } catch (err) {
        setProgress({
            scanning: false,
            stage: 'error',
            message: err.message || 'Lỗi quét Backstage'
        });
        throw err;
    } finally {
        if (client) client.close();
        if (shouldCloseHeadlessOnExit) {
            await closeExistingCdpBrowser().catch(() => {});
        }
    }
}
