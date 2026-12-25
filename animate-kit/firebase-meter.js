/**
 * Passion Star — Real-Time Firestore Quota Meter (Spark Free Plan / Zero Billing Required)
 * Tự động đếm chính xác lượt Read / Write / Delete trực tiếp từ luồng mạng Firestore
 * (WebChannel Listen/Write & REST API), đồng bộ tức thì qua BroadcastChannel (<10ms)
 * và cộng dồn nguyên tử (atomic increment) lên hub_telemetry/daily_ops_{YYYY-MM-DD}.
 */
(function () {
    'use strict';
    if (window.__PS_FIREBASE_METER_ACTIVE__) return;
    window.__PS_FIREBASE_METER_ACTIVE__ = true;

    const PROJECT_ID = 'passionstar-2014d';
    const COMMIT_URL = `https://firestore.googleapis.com/v1/projects/${PROJECT_ID}/databases/(default)/documents:commit`;
    const PENDING_STORAGE_KEY = 'ps_fb_meter_pending_v1';
    const LOCAL_SNAPSHOT_KEY = 'ps_fb_meter_today_v1';
    const CHANNEL_NAME = 'ps_firebase_live_meter_v1';
    const DOC_CHANGE_REGEX = /"documentChange"\s*:\s*\{\s*"document"\s*:\s*\{\s*"name"\s*:\s*"([^"]+)"/g;
    const CARRY_LEN = 512;

    const origFetch = window.fetch ? window.fetch.bind(window) : null;
    if (!origFetch) return;

    function detectModuleId() {
        const p = String(window.location.pathname || '').toLowerCase();
        if (p.includes('tonkhomakeup')) return 'tonkhomakeup';
        if (p.includes('tonmakeup')) return 'tonmakeup';
        if (p.includes('idol_tracker')) return 'idol_tracker';
        if (p.includes('idol-coin')) return 'idol_coin';
        if (p.includes('mcform')) return 'mcform';
        if (p.includes('off')) return 'off';
        if (p.includes('timeline')) return 'timeline';
        if (p.includes('task_media')) return 'task_media';
        if (p.includes('2fa')) return 'twofa';
        if (p.includes('/money')) return 'money';
        return 'hub';
    }

    const CURRENT_MOD = detectModuleId();

    function getPacificDayKey(now = new Date()) {
        try {
            const fmt = new Intl.DateTimeFormat('en-US', {
                timeZone: 'America/Los_Angeles',
                year: 'numeric',
                month: '2-digit',
                day: '2-digit'
            });
            const parts = Object.fromEntries(fmt.formatToParts(now).map(x => [x.type, x.value]));
            return `${parts.year}-${parts.month}-${parts.day}`;
        } catch (_) {
            // Fallback UTC-8
            const pt = new Date(now.getTime() - 8 * 3600000);
            return pt.toISOString().slice(0, 10);
        }
    }

    let bc = null;
    try {
        if (typeof BroadcastChannel !== 'undefined') {
            bc = new BroadcastChannel(CHANNEL_NAME);
        }
    } catch (_) {}

    function loadPending() {
        const dayKey = getPacificDayKey();
        try {
            const raw = JSON.parse(localStorage.getItem(PENDING_STORAGE_KEY) || 'null');
            if (raw && raw.dayKey === dayKey) {
                return {
                    dayKey,
                    reads: Number(raw.reads) || 0,
                    writes: Number(raw.writes) || 0,
                    deletes: Number(raw.deletes) || 0,
                    byMod: (raw.byMod && typeof raw.byMod === 'object') ? raw.byMod : {}
                };
            }
        } catch (_) {}
        return { dayKey, reads: 0, writes: 0, deletes: 0, byMod: {} };
    }

    function savePending(p) {
        try { localStorage.setItem(PENDING_STORAGE_KEY, JSON.stringify(p)); } catch (_) {}
    }

    function bumpLocalTodayPreview(r, w, d, mod) {
        const dayKey = getPacificDayKey();
        try {
            let snap = JSON.parse(localStorage.getItem(LOCAL_SNAPSHOT_KEY) || 'null');
            if (!snap || snap.dayKey !== dayKey) {
                snap = { dayKey, localReads: 0, localWrites: 0, localDeletes: 0 };
            }
            snap.localReads = (Number(snap.localReads) || 0) + r;
            snap.localWrites = (Number(snap.localWrites) || 0) + w;
            snap.localDeletes = (Number(snap.localDeletes) || 0) + d;
            snap.updatedAt = Date.now();
            localStorage.setItem(LOCAL_SNAPSHOT_KEY, JSON.stringify(snap));
        } catch (_) {}

        const evtPayload = { type: 'ops_delta', dayKey, reads: r, writes: w, deletes: d, mod, ts: Date.now() };
        if (bc) {
            try { bc.postMessage(evtPayload); } catch (_) {}
        }
        try {
            window.dispatchEvent(new CustomEvent('ps-firebase-ops', { detail: evtPayload }));
        } catch (_) {}
    }

    let flushTimer = null;
    let isFlushing = false;
    let quotaCooldownUntil = 0;

    function recordOps(reads = 0, writes = 0, deletes = 0, autoFlush = true) {
        const r = Math.max(0, Math.round(Number(reads) || 0));
        const w = Math.max(0, Math.round(Number(writes) || 0));
        const d = Math.max(0, Math.round(Number(deletes) || 0));
        if (r === 0 && w === 0 && d === 0) return;

        const p = loadPending();
        p.reads += r;
        p.writes += w;
        p.deletes += d;
        if (!p.byMod[CURRENT_MOD]) p.byMod[CURRENT_MOD] = { r: 0, w: 0, d: 0 };
        p.byMod[CURRENT_MOD].r += r;
        p.byMod[CURRENT_MOD].w += w;
        p.byMod[CURRENT_MOD].d += d;
        savePending(p);

        bumpLocalTodayPreview(r, w, d, CURRENT_MOD);
        if (autoFlush) scheduleFlush();
    }

    function scheduleFlush() {
        if (flushTimer || Date.now() < quotaCooldownUntil) return;
        // Gom 5 phút/lần để chính bộ đếm KHÔNG đốt thêm lượt WRITE Firestore!
        flushTimer = setTimeout(() => {
            flushTimer = null;
            const p = loadPending();
            if ((p.reads + p.writes * 5 + p.deletes * 5) >= 15) {
                flushPendingOps(false);
            }
        }, 300000);
    }

    async function flushPendingOps(useKeepalive = false) {
        if (isFlushing || Date.now() < quotaCooldownUntil) return;
        const p = loadPending();
        if (p.reads <= 0 && p.writes <= 0 && p.deletes <= 0) return;

        isFlushing = true;
        // Clear pending immediately to prevent duplicate flushes; restore on network failure
        savePending({ dayKey: p.dayKey, reads: 0, writes: 0, deletes: 0, byMod: {} });

        // Cộng luôn 1 lượt Write của chính lệnh đồng bộ này để tổng Write chuẩn 100%
        const totalWritesWithSelf = p.writes + 1;
        const docPath = `projects/${PROJECT_ID}/databases/(default)/documents/hub_telemetry/daily_ops_${p.dayKey}`;

        const transforms = [];
        if (p.reads > 0) transforms.push({ fieldPath: 'reads', increment: { integerValue: String(p.reads) } });
        transforms.push({ fieldPath: 'writes', increment: { integerValue: String(totalWritesWithSelf) } });
        if (p.deletes > 0) transforms.push({ fieldPath: 'deletes', increment: { integerValue: String(p.deletes) } });

        for (const [modKey, counts] of Object.entries(p.byMod || {})) {
            const safeMod = String(modKey).replace(/[^a-z0-9_]/gi, '_');
            if (counts.r > 0) transforms.push({ fieldPath: `mod_${safeMod}_r`, increment: { integerValue: String(counts.r) } });
            if (counts.w > 0) transforms.push({ fieldPath: `mod_${safeMod}_w`, increment: { integerValue: String(counts.w) } });
            if (counts.d > 0) transforms.push({ fieldPath: `mod_${safeMod}_d`, increment: { integerValue: String(counts.d) } });
        }
        transforms.push({ fieldPath: 'updatedAt', setToServerValue: 'REQUEST_TIME' });

        bumpLocalTodayPreview(0, 1, 0, 'meter_sync');

        try {
            const resp = await origFetch(COMMIT_URL, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({
                    writes: [{ transform: { document: docPath, fieldTransforms: transforms } }]
                }),
                keepalive: Boolean(useKeepalive)
            });
            if (resp.status === 429) {
                quotaCooldownUntil = Date.now() + 600000; // Nghỉ 10 phút nếu Firestore đang hết hạn mức 429
                throw new Error('HTTP 429');
            }
            if (!resp.ok) throw new Error(`HTTP ${resp.status}`);
            if (bc) {
                try { bc.postMessage({ type: 'ops_flushed', dayKey: p.dayKey, ts: Date.now() }); } catch (_) {}
            }
        } catch (_) {
            // Khôi phục lại bộ đếm nếu mất mạng
            const cur = loadPending();
            if (cur.dayKey === p.dayKey) {
                cur.reads += p.reads;
                cur.writes += p.writes;
                cur.deletes += p.deletes;
                for (const [mk, cv] of Object.entries(p.byMod || {})) {
                    if (!cur.byMod[mk]) cur.byMod[mk] = { r: 0, w: 0, d: 0 };
                    cur.byMod[mk].r += cv.r;
                    cur.byMod[mk].w += cv.w;
                    cur.byMod[mk].d += cv.d;
                }
                savePending(cur);
            }
        } finally {
            isFlushing = false;
        }
    }

    // --- PARSERS CHO WEBCHANNEL & REST ---
    function inspectWriteChannelBody(rawText) {
        if (!rawText) return;
        try {
            const params = new URLSearchParams(rawText);
            let wCount = 0;
            let dCount = 0;
            for (const [k, v] of params.entries()) {
                if (!k.endsWith('___data__') || !v) continue;
                try {
                    const parsed = JSON.parse(v);
                    const writes = Array.isArray(parsed.writes) ? parsed.writes : [];
                    for (const item of writes) {
                        if (!item || typeof item !== 'object') continue;
                        const docName = String(item.update?.name || item.delete || item.transform?.document || '');
                        if (docName.includes('/hub_telemetry/daily_ops_')) continue;
                        if (item.delete) dCount += 1;
                        else if (item.update || item.transform) wCount += 1;
                    }
                } catch (_) {}
            }
            if (wCount > 0 || dCount > 0) recordOps(0, wCount, dCount);
        } catch (_) {}
    }

    function countDocChangesInText(text, onlyBeforeIndex) {
        DOC_CHANGE_REGEX.lastIndex = 0;
        let count = 0;
        let lastMatchedEnd = 0;
        let m;
        while ((m = DOC_CHANGE_REGEX.exec(text)) !== null) {
            if (onlyBeforeIndex !== null && m.index > onlyBeforeIndex) break;
            const docName = m[1] || '';
            if (docName && !docName.includes('/hub_telemetry/daily_ops_')) {
                count += 1;
            }
            lastMatchedEnd = m.index + m[0].length;
        }
        return { count, lastMatchedEnd };
    }

    function monitorListenStream(clonedResponse) {
        try {
            const reader = clonedResponse.body && clonedResponse.body.getReader ? clonedResponse.body.getReader() : null;
            if (!reader) return;
            const decoder = new TextDecoder();
            let carry = '';
            (async () => {
                while (true) {
                    const { done, value } = await reader.read();
                    if (done) {
                        if (carry) {
                            const finalRes = countDocChangesInText(carry, null);
                            if (finalRes.count > 0) recordOps(finalRes.count, 0, 0);
                        }
                        break;
                    }
                    const chunkStr = decoder.decode(value, { stream: true });
                    const combined = carry + chunkStr;
                    const safeStartLimit = combined.length - CARRY_LEN;
                    if (safeStartLimit <= 0) {
                        carry = combined;
                        continue;
                    }
                    const res = countDocChangesInText(combined, safeStartLimit);
                    if (res.count > 0) recordOps(res.count, 0, 0);
                    const sliceFrom = Math.max(res.lastMatchedEnd, combined.length - CARRY_LEN);
                    carry = combined.slice(sliceFrom);
                }
            })().catch(() => {});
        } catch (_) {}
    }

    async function extractRequestText(input, init) {
        try {
            const b = init && init.body;
            if (typeof b === 'string') return b;
            if (b instanceof URLSearchParams) return b.toString();
            if (b instanceof Uint8Array || b instanceof ArrayBuffer) return new TextDecoder().decode(b);
            if (typeof Request !== 'undefined' && input instanceof Request) {
                return await input.clone().text();
            }
        } catch (_) {}
        return '';
    }

    // --- INTERCEPT WINDOW.FETCH ---
    window.fetch = async function (...args) {
        const input = args[0];
        const init = args[1];
        const url = String((input && input.url) || input || '');

        if (!url.includes('firestore.googleapis.com') || !url.includes(PROJECT_ID)) {
            return origFetch(...args);
        }

        // Bỏ qua lệnh commit nội bộ của chính bộ đếm (đã tự cộng 1 write)
        if (url.includes('/hub_telemetry/daily_ops_')) {
            const method = String((init && init.method) || (input && input.method) || 'GET').toUpperCase();
            const resp = await origFetch(...args);
            if (method === 'GET' && resp.ok) recordOps(1, 0, 0, false);
            return resp;
        }

        // 1. Firestore SDK WebChannel Write
        if (url.includes('/google.firestore.v1.Firestore/Write/channel')) {
            extractRequestText(input, init).then(inspectWriteChannelBody).catch(() => {});
            return origFetch(...args);
        }

        // 2. Firestore SDK WebChannel Listen (getDoc, getDocs, onSnapshot)
        if (url.includes('/google.firestore.v1.Firestore/Listen/channel')) {
            const resp = await origFetch(...args);
            try { monitorListenStream(resp.clone()); } catch (_) {}
            return resp;
        }

        // 3. Direct Firestore REST v1 (/documents...)
        if (url.includes('/databases/(default)/documents')) {
            const method = String((init && init.method) || (input && input.method) || 'GET').toUpperCase();
            const resp = await origFetch(...args);
            try {
                if (url.includes(':runAggregationQuery')) {
                    resp.clone().json().then(j => {
                        const c = Number(j?.[0]?.result?.aggregateFields?.total?.integerValue ?? j?.[0]?.result?.aggregateFields?.c?.integerValue ?? 0);
                        recordOps(Math.max(1, Math.ceil(c / 1000)), 0, 0);
                    }).catch(() => {});
                } else if (method === 'GET' && resp.ok) {
                    resp.clone().json().then(j => {
                        if (Array.isArray(j?.documents)) recordOps(Math.max(1, j.documents.length), 0, 0);
                        else if (j?.name) recordOps(1, 0, 0);
                    }).catch(() => {});
                } else if (method === 'PATCH' || method === 'POST') {
                    if (resp.ok && !url.endsWith(':commit')) recordOps(0, 1, 0);
                } else if (method === 'DELETE' && resp.ok) {
                    recordOps(0, 0, 1);
                }
            } catch (_) {}
            return resp;
        }

        return origFetch(...args);
    };

    // Chỉ đẩy phần còn đọng khi đóng trang thật (tránh bắn WRITE mỗi lần chuyển tab!)
    function flushOnExitIfSignificant() {
        if (Date.now() < quotaCooldownUntil) return;
        const p = loadPending();
        if (p.writes >= 3 || p.deletes >= 2 || p.reads >= 25) flushPendingOps(true);
    }
    window.addEventListener('pagehide', flushOnExitIfSignificant);

    // Expose API cho trang Hub điều khiển trực tiếp
    window.PSFirebaseMeter = {
        getPacificDayKey,
        recordOps,
        flushNow: () => flushPendingOps(false),
        getPending: loadPending,
        CHANNEL_NAME
    };
})();
