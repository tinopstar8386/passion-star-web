/**
 * Vercel Serverless Function: Lấy ảnh Avatar TikTok (1080x1080) từ @ID, link profile hoặc link rút gọn vt.tiktok.com
 * Trả trực tiếp ảnh (img=1, mặc định) hoặc JSON (?mode=json) với CORS + Cache 1 giờ, không bị hết hạn chữ ký CDN TikTok.
 */

const UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36';

function extractUsernameFromText(raw) {
  const s = String(raw || '').trim();
  if (!s) return '';
  // Dạng URL https://www.tiktok.com/@username/...
  const urlMatch = s.match(/tiktok\.com\/@([A-Za-z0-9._-]+)/i);
  if (urlMatch) return urlMatch[1].replace(/\/+$/, '');
  // Dạng @username hoặc username thuần
  if (!/^https?:\/\//i.test(s)) {
    const clean = s.replace(/^@+/, '').split(/[\s/?#]/)[0];
    if (/^[A-Za-z0-9._-]{2,40}$/.test(clean)) return clean;
  }
  return '';
}

async function resolveShortTikTokUrl(rawUrl) {
  let current = rawUrl;
  for (let hop = 0; hop < 4; hop++) {
    const found = extractUsernameFromText(current);
    if (found) return found;
    const controller = new AbortController();
    const t = setTimeout(() => controller.abort(), 5000);
    try {
      const resp = await fetch(current, {
        method: 'GET',
        redirect: 'manual',
        signal: controller.signal,
        headers: { 'User-Agent': UA }
      });
      const loc = resp.headers.get('location');
      if (loc && resp.status >= 300 && resp.status < 400) {
        current = new URL(loc, current).toString();
        continue;
      }
      if (resp.ok) {
        const html = (await resp.text()).slice(0, 24000);
        const m = html.match(/tiktok\.com\/@([A-Za-z0-9._-]+)/i);
        if (m) return m[1];
      }
      break;
    } catch (_) {
      break;
    } finally {
      clearTimeout(t);
    }
  }
  return extractUsernameFromText(current);
}

async function fetchWithTimeout(url, opts, timeoutMs) {
  const controller = new AbortController();
  const t = setTimeout(() => controller.abort(), timeoutMs);
  try {
    return await fetch(url, { ...opts, signal: controller.signal });
  } finally {
    clearTimeout(t);
  }
}

export default async function handler(req, res) {
  res.setHeader('Access-Control-Allow-Origin', '*');
  res.setHeader('Access-Control-Allow-Methods', 'GET, OPTIONS');
  if (req.method === 'OPTIONS') return res.status(204).end();

  const rawInput = String((req.query && (req.query.u || req.query.url || req.query.id)) || '').trim();
  const mode = String((req.query && req.query.mode) || 'img').toLowerCase();

  if (!rawInput || rawInput.length > 512) {
    return res.status(400).json({ ok: false, error: 'Thiếu ID hoặc link TikTok' });
  }

  let username = extractUsernameFromText(rawInput);
  if (!username && /^https?:\/\/(?:vt|vm|www|m)\.tiktok\.com\//i.test(rawInput)) {
    username = await resolveShortTikTokUrl(rawInput);
  }

  if (!username) {
    return res.status(400).json({ ok: false, error: 'Không nhận diện được ID TikTok' });
  }

  let avatarUrl = '';

  // Nguồn 1: unavatar.io (ổn định, trả ảnh 1080x1080 trực tiếp)
  try {
    const r = await fetchWithTimeout(
      `https://unavatar.io/tiktok/${encodeURIComponent(username)}?json`,
      { headers: { 'User-Agent': UA } },
      7000
    );
    if (r.ok) {
      const data = await r.json();
      if (data && data.url && /^https?:\/\//i.test(data.url) && !/fallback/i.test(data.url)) {
        avatarUrl = data.url;
      }
    }
  } catch (_) {}

  // Nguồn 2 (Dự phòng): quét HTML profile TikTok lấy avatarLarger / avatarMedium
  if (!avatarUrl) {
    try {
      const r2 = await fetchWithTimeout(
        `https://www.tiktok.com/@${encodeURIComponent(username)}`,
        { headers: { 'User-Agent': UA, 'Accept-Language': 'vi-VN,vi;q=0.9,en;q=0.8' } },
        7000
      );
      if (r2.ok) {
        const html = await r2.text();
        const m = html.match(/"avatarLarger"\s*:\s*"([^"]+)"/) || html.match(/"avatarMedium"\s*:\s*"([^"]+)"/);
        if (m && m[1]) avatarUrl = m[1].replace(/\\u002F/g, '/');
      }
    } catch (_) {}
  }

  if (!avatarUrl) {
    res.setHeader('Cache-Control', 'public, s-maxage=300');
    return res.status(404).json({ ok: false, username, error: 'Không tìm thấy avatar TikTok' });
  }

  if (mode === 'json') {
    res.setHeader('Cache-Control', 'public, s-maxage=3600, stale-while-revalidate=86400');
    return res.status(200).json({ ok: true, username, avatarUrl });
  }

  // Proxy binary ảnh trực tiếp để không bị chặn referrer/CORS trên mọi trình duyệt & Kommander Z1
  try {
    const imgResp = await fetchWithTimeout(avatarUrl, { headers: { 'User-Agent': UA } }, 8000);
    if (!imgResp.ok) {
      return res.redirect(302, avatarUrl);
    }
    const contentType = imgResp.headers.get('content-type') || 'image/jpeg';
    const buf = Buffer.from(await imgResp.arrayBuffer());
    res.setHeader('Content-Type', contentType);
    res.setHeader('Cache-Control', 'public, s-maxage=3600, stale-while-revalidate=86400');
    return res.status(200).send(buf);
  } catch (_) {
    return res.redirect(302, avatarUrl);
  }
}
