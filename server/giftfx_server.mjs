// server/giftfx_server.mjs
// Lightweight local HTTP + SSE + Media server for GiftFX Overlay (OBS Browser Source / TikTok LIVE Studio Link)
// Zero external dependencies — runs on Node.js built-ins.

import http from 'http';
import fs from 'fs';
import path from 'path';
import os from 'os';
import crypto from 'crypto';
import { fileURLToPath } from 'url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const ROOT_DIR = path.resolve(__dirname, '..');
const PORT = Number(process.env.GIFTFX_PORT || process.env.PORT) || 3456;

const DATA_DIR = path.join(ROOT_DIR, 'data', 'giftfx');
const MEDIA_DIR = path.join(DATA_DIR, 'media');
const CONFIG_PATH = path.join(DATA_DIR, 'config.json');

fs.mkdirSync(MEDIA_DIR, { recursive: true });

const MIME_TYPES = {
    '.html': 'text/html; charset=UTF-8',
    '.css': 'text/css; charset=UTF-8',
    '.js': 'application/javascript; charset=UTF-8',
    '.mjs': 'application/javascript; charset=UTF-8',
    '.json': 'application/json; charset=UTF-8',
    '.png': 'image/png',
    '.jpg': 'image/jpeg',
    '.jpeg': 'image/jpeg',
    '.gif': 'image/gif',
    '.webp': 'image/webp',
    '.svg': 'image/svg+xml',
    '.ico': 'image/x-icon',
    '.mp4': 'video/mp4',
    '.webm': 'video/webm',
    '.mov': 'video/quicktime',
    '.mp3': 'audio/mpeg',
    '.wav': 'audio/wav',
    '.ogg': 'audio/ogg',
    '.m4a': 'audio/mp4',
    '.woff2': 'font/woff2'
};

const EXT_BY_MIME = {
    'video/mp4': '.mp4',
    'video/webm': '.webm',
    'video/quicktime': '.mov',
    'image/png': '.png',
    'image/jpeg': '.jpg',
    'image/gif': '.gif',
    'image/webp': '.webp',
    'image/svg+xml': '.svg',
    'audio/mpeg': '.mp3',
    'audio/mp3': '.mp3',
    'audio/wav': '.wav',
    'audio/x-wav': '.wav',
    'audio/ogg': '.ogg',
    'audio/mp4': '.m4a',
    'audio/webm': '.webm'
};

// Connected SSE clients
const overlayClients = new Map(); // id -> { res, info }
const controlClients = new Map(); // id -> { res }
let eventSeq = 0;
let overlayGuideOn = false;

function getLanIps() {
    const ips = [];
    const nets = os.networkInterfaces();
    for (const list of Object.values(nets)) {
        if (!list) continue;
        for (const net of list) {
            if (net.family === 'IPv4' && !net.internal) {
                ips.push(net.address);
            }
        }
    }
    return ips;
}

function sendJson(res, status, data) {
    const body = JSON.stringify(data);
    res.writeHead(status, {
        'Content-Type': 'application/json; charset=UTF-8',
        'Cache-Control': 'no-store',
        'Access-Control-Allow-Origin': '*',
        'Access-Control-Allow-Headers': 'Content-Type, X-Filename',
        'Access-Control-Allow-Methods': 'GET, POST, DELETE, OPTIONS'
    });
    res.end(body);
}

function sseWrite(res, eventName, payload) {
    try {
        res.write(`event: ${eventName}\ndata: ${JSON.stringify(payload)}\n\n`);
    } catch {
        // Ignore broken pipe; cleanup happens on close
    }
}

function getStatusSnapshot() {
    const overlays = [];
    for (const [id, c] of overlayClients.entries()) {
        overlays.push({ id, ...c.info });
    }
    return {
        ok: true,
        port: PORT,
        overlayCount: overlayClients.size,
        controlCount: controlClients.size,
        guideOn: overlayGuideOn,
        overlays,
        lanIps: getLanIps(),
        controlUrl: `http://localhost:${PORT}/GiftFX.html`,
        overlayUrl: `http://localhost:${PORT}/GiftFX.html?mode=overlay`
    };
}

function broadcastStatus() {
    const snap = getStatusSnapshot();
    for (const { res } of controlClients.values()) {
        sseWrite(res, 'status', snap);
    }
}

function broadcastToOverlays(eventName, payload) {
    let delivered = 0;
    for (const { res } of overlayClients.values()) {
        sseWrite(res, eventName, payload);
        delivered++;
    }
    return delivered;
}

function readJsonBody(req, maxBytes = 10 * 1024 * 1024) {
    return new Promise((resolve, reject) => {
        const chunks = [];
        let total = 0;
        req.on('data', chunk => {
            total += chunk.length;
            if (total > maxBytes) {
                reject(new Error('Payload quá lớn'));
                req.destroy();
                return;
            }
            chunks.push(chunk);
        });
        req.on('end', () => {
            try {
                const raw = Buffer.concat(chunks).toString('utf8');
                resolve(raw ? JSON.parse(raw) : {});
            } catch (e) {
                reject(new Error('JSON không hợp lệ'));
            }
        });
        req.on('error', reject);
    });
}

function serveFileWithRange(req, res, filePath, noCache = false) {
    fs.stat(filePath, (err, stats) => {
        if (err || !stats.isFile()) {
            res.writeHead(404, { 'Content-Type': 'text/plain; charset=UTF-8' });
            res.end('404 Not Found');
            return;
        }

        const ext = path.extname(filePath).toLowerCase();
        const contentType = MIME_TYPES[ext] || 'application/octet-stream';
        const total = stats.size;
        const baseHeaders = {
            'Content-Type': contentType,
            'Accept-Ranges': 'bytes',
            'Access-Control-Allow-Origin': '*',
            'Cache-Control': noCache ? 'no-cache, no-store, must-revalidate' : 'public, max-age=3600'
        };

        const range = req.headers.range;
        if (range) {
            const match = /^bytes=(\d*)-(\d*)$/.exec(range);
            if (!match) {
                res.writeHead(416, { 'Content-Range': `bytes */${total}` });
                res.end();
                return;
            }
            let start = match[1] ? parseInt(match[1], 10) : 0;
            let end = match[2] ? parseInt(match[2], 10) : total - 1;
            if (!match[1] && match[2]) {
                // suffix-byte-range-spec
                const suffix = parseInt(match[2], 10);
                start = Math.max(0, total - suffix);
                end = total - 1;
            }
            if (isNaN(start) || isNaN(end) || start > end || start >= total) {
                res.writeHead(416, { 'Content-Range': `bytes */${total}` });
                res.end();
                return;
            }
            end = Math.min(end, total - 1);
            const chunkSize = end - start + 1;
            res.writeHead(206, {
                ...baseHeaders,
                'Content-Range': `bytes ${start}-${end}/${total}`,
                'Content-Length': chunkSize
            });
            if (req.method === 'HEAD') {
                res.end();
                return;
            }
            fs.createReadStream(filePath, { start, end }).pipe(res);
            return;
        }

        res.writeHead(200, {
            ...baseHeaders,
            'Content-Length': total
        });
        if (req.method === 'HEAD') {
            res.end();
            return;
        }
        fs.createReadStream(filePath).pipe(res);
    });
}

function sanitizeExt(filename, contentType) {
    const cleanName = String(filename || '').replace(/[^\w.\-]/g, '');
    const fromName = path.extname(cleanName).toLowerCase();
    if (fromName && /^\.[a-z0-9]{1,8}$/.test(fromName)) return fromName;
    const baseMime = String(contentType || '').split(';')[0].trim().toLowerCase();
    return EXT_BY_MIME[baseMime] || '.bin';
}

// Heartbeat every 15s so OBS / TikTok LIVE Studio keep SSE connection alive
setInterval(() => {
    for (const { res } of overlayClients.values()) {
        try { res.write(': ping\n\n'); } catch {}
    }
    for (const { res } of controlClients.values()) {
        try { res.write(': ping\n\n'); } catch {}
    }
}, 15000).unref();

const server = http.createServer(async (req, res) => {
    const urlObj = new URL(req.url || '/', `http://${req.headers.host || 'localhost'}`);
    const pathname = urlObj.pathname;

    if (req.method === 'OPTIONS') {
        res.writeHead(204, {
            'Access-Control-Allow-Origin': '*',
            'Access-Control-Allow-Headers': 'Content-Type, X-Filename',
            'Access-Control-Allow-Methods': 'GET, POST, DELETE, OPTIONS'
        });
        res.end();
        return;
    }

    // 1. Health / Status
    if (pathname === '/api/giftfx/status' && req.method === 'GET') {
        sendJson(res, 200, getStatusSnapshot());
        return;
    }

    // 2. SSE Stream for Overlay & Control
    if (pathname === '/api/giftfx/events' && req.method === 'GET') {
        const role = urlObj.searchParams.get('role') === 'overlay' ? 'overlay' : 'control';
        const clientId = crypto.randomBytes(6).toString('hex');

        res.writeHead(200, {
            'Content-Type': 'text/event-stream; charset=UTF-8',
            'Cache-Control': 'no-cache, no-transform',
            'Connection': 'keep-alive',
            'X-Accel-Buffering': 'no',
            'Access-Control-Allow-Origin': '*'
        });
        res.write('retry: 1500\n\n');

        if (role === 'overlay') {
            const info = {
                width: Number(urlObj.searchParams.get('w')) || 0,
                height: Number(urlObj.searchParams.get('h')) || 0,
                label: (urlObj.searchParams.get('label') || '').slice(0, 60),
                ua: String(req.headers['user-agent'] || '').slice(0, 120),
                connectedAt: Date.now()
            };
            overlayClients.set(clientId, { res, info });
            sseWrite(res, 'hello', { id: clientId, guideOn: overlayGuideOn });
            broadcastStatus();
            console.log(`[GiftFX] + Overlay kết nối (${clientId}) ${info.width}x${info.height} | Tổng Overlay: ${overlayClients.size}`);
        } else {
            controlClients.set(clientId, { res });
            sseWrite(res, 'status', getStatusSnapshot());
        }

        req.on('close', () => {
            if (role === 'overlay') {
                overlayClients.delete(clientId);
                broadcastStatus();
                console.log(`[GiftFX] - Overlay ngắt kết nối (${clientId}) | Tổng Overlay: ${overlayClients.size}`);
            } else {
                controlClients.delete(clientId);
            }
        });
        return;
    }

    // 3. Overlay metadata update (e.g., after resize)
    if (pathname === '/api/giftfx/overlay-meta' && req.method === 'POST') {
        try {
            const body = await readJsonBody(req, 64 * 1024);
            const entry = overlayClients.get(body.id);
            if (entry) {
                if (typeof body.width === 'number') entry.info.width = Math.round(body.width);
                if (typeof body.height === 'number') entry.info.height = Math.round(body.height);
                broadcastStatus();
            }
            sendJson(res, 200, { ok: true });
        } catch (err) {
            sendJson(res, 400, { ok: false, error: err.message });
        }
        return;
    }

    // 4. Trigger overlay action (play, welcome, clear, test, guide)
    if (pathname === '/api/giftfx/trigger' && req.method === 'POST') {
        try {
            const body = await readJsonBody(req, 5 * 1024 * 1024);
            const payload = {
                ...body,
                seq: ++eventSeq,
                ts: Date.now()
            };

            if (body.type === 'guide') {
                overlayGuideOn = Boolean(body.on);
                const delivered = broadcastToOverlays('trigger', { ...payload, on: overlayGuideOn });
                broadcastStatus();
                sendJson(res, 200, { ok: true, delivered, guideOn: overlayGuideOn, seq: payload.seq });
                return;
            }

            const delivered = broadcastToOverlays('trigger', payload);
            sendJson(res, 200, { ok: true, delivered, seq: payload.seq });
        } catch (err) {
            sendJson(res, 400, { ok: false, error: err.message });
        }
        return;
    }

    // 5. Config load / save (shared across browsers & persisted to disk)
    if (pathname === '/api/giftfx/config' && req.method === 'GET') {
        try {
            if (fs.existsSync(CONFIG_PATH)) {
                const raw = fs.readFileSync(CONFIG_PATH, 'utf8');
                sendJson(res, 200, { ok: true, config: JSON.parse(raw) });
            } else {
                sendJson(res, 200, { ok: true, config: null });
            }
        } catch (err) {
            sendJson(res, 500, { ok: false, error: err.message });
        }
        return;
    }

    if (pathname === '/api/giftfx/config' && req.method === 'POST') {
        try {
            const body = await readJsonBody(req, 5 * 1024 * 1024);
            const tmpPath = CONFIG_PATH + '.tmp';
            fs.writeFileSync(tmpPath, JSON.stringify(body, null, 2), 'utf8');
            fs.renameSync(tmpPath, CONFIG_PATH);
            sendJson(res, 200, { ok: true });
        } catch (err) {
            sendJson(res, 400, { ok: false, error: err.message });
        }
        return;
    }

    // 6. Media upload (streams directly to disk — supports large MP4/WebM/GIF/MP3 up to 300MB)
    if (pathname === '/api/giftfx/upload' && req.method === 'POST') {
        const MAX_MEDIA = 300 * 1024 * 1024;
        const origName = decodeURIComponent(String(req.headers['x-filename'] || 'media'));
        const contentType = String(req.headers['content-type'] || 'application/octet-stream');
        const ext = sanitizeExt(origName, contentType);
        const fileId = `${Date.now()}-${crypto.randomBytes(5).toString('hex')}${ext}`;
        const destPath = path.join(MEDIA_DIR, fileId);

        let total = 0;
        let aborted = false;
        const out = fs.createWriteStream(destPath);

        req.on('data', chunk => {
            total += chunk.length;
            if (total > MAX_MEDIA && !aborted) {
                aborted = true;
                out.destroy();
                fs.unlink(destPath, () => {});
                sendJson(res, 413, { ok: false, error: 'File quá lớn (tối đa 300MB)' });
                req.destroy();
            }
        });

        req.pipe(out);

        out.on('finish', () => {
            if (aborted) return;
            sendJson(res, 200, {
                ok: true,
                url: `/api/giftfx/media/${fileId}`,
                filename: fileId,
                size: total,
                mime: contentType
            });
        });

        out.on('error', err => {
            if (aborted) return;
            aborted = true;
            fs.unlink(destPath, () => {});
            sendJson(res, 500, { ok: false, error: err.message });
        });
        return;
    }

    // 7. Serve uploaded media with Range support (essential for OBS/TTU video playback)
    if (pathname.startsWith('/api/giftfx/media/') && (req.method === 'GET' || req.method === 'HEAD')) {
        const filename = path.basename(pathname.slice('/api/giftfx/media/'.length));
        if (!filename || filename.includes('..')) {
            res.writeHead(400, { 'Content-Type': 'text/plain; charset=UTF-8' });
            res.end('Bad filename');
            return;
        }
        const mediaPath = path.join(MEDIA_DIR, filename);
        serveFileWithRange(req, res, mediaPath, false);
        return;
    }

    // 8. Static files from ROOT_DIR (defaults "/" to /GiftFX.html)
    let decodedPath = '/';
    try {
        decodedPath = decodeURIComponent(pathname);
    } catch {
        res.writeHead(400, { 'Content-Type': 'text/plain; charset=UTF-8' });
        res.end('400 Bad Request');
        return;
    }

    if (decodedPath === '/' || decodedPath === '\\') {
        decodedPath = '/GiftFX.html';
    }

    const relativePath = decodedPath.replace(/^[\/\\]+/, '');
    const filePath = path.resolve(ROOT_DIR, relativePath);
    if (filePath !== ROOT_DIR && !filePath.startsWith(ROOT_DIR + path.sep)) {
        res.writeHead(403, { 'Content-Type': 'text/plain; charset=UTF-8' });
        res.end('403 Forbidden');
        return;
    }

    const ext = path.extname(filePath).toLowerCase();
    serveFileWithRange(req, res, filePath, ext === '.html');
});

server.on('error', err => {
    if (err && err.code === 'EADDRINUSE') {
        console.log(`\n[GiftFX] Server đang chạy sẵn tại cổng ${PORT}!`);
        console.log(`  - Điều khiển : http://localhost:${PORT}/GiftFX.html`);
        console.log(`  - Overlay    : http://localhost:${PORT}/GiftFX.html?mode=overlay\n`);
        process.exit(0);
    }
    console.error('[GiftFX] Lỗi khởi động server:', err);
    process.exit(1);
});

server.listen(PORT, '0.0.0.0', () => {
    const lanIps = getLanIps();
    console.log('\n=====================================================================');
    console.log(`  GIFTFX LOCAL SERVER DA SAN SANG (PORT ${PORT})`);
    console.log('---------------------------------------------------------------------');
    console.log(`  Bang dieu khien (Chrome) : http://localhost:${PORT}/GiftFX.html`);
    console.log(`  Link Overlay (OBS / TTU) : http://localhost:${PORT}/GiftFX.html?mode=overlay`);
    if (lanIps.length) {
        console.log(`  Dieu khien qua LAN/DT    : http://${lanIps[0]}:${PORT}/GiftFX.html`);
    }
    console.log('---------------------------------------------------------------------');
    console.log('  Giu cua so nay mo trong luc livestream. Nhan Ctrl+C de tat.');
    console.log('=====================================================================\n');
});
