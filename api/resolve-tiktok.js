/**
 * Vercel Serverless Function: Giải mã link rút gọn TikTok (vt.tiktok.com / vm.tiktok.com)
 * Theo dõi HTTP Location redirect trực tiếp (không cần TikWM / allorigins, không bị Cloudflare 403).
 */

const ALLOWED_HOST_SUFFIXES = [
  'tiktok.com',
  'tiktokv.com'
];

function isAllowedTikTokUrl(rawUrl) {
  try {
    const u = new URL(rawUrl);
    if (u.protocol !== 'http:' && u.protocol !== 'https:') return false;
    const host = u.hostname.toLowerCase();
    return ALLOWED_HOST_SUFFIXES.some(suffix => host === suffix || host.endsWith('.' + suffix));
  } catch (_) {
    return false;
  }
}

function extractTikTokMeta(finalUrl) {
  const cleanUrl = String(finalUrl || '').split('?')[0].split('#')[0];
  const handleMatch = cleanUrl.match(/tiktok\.com\/(@[A-Za-z0-9._]+)/i);
  const videoMatch = cleanUrl.match(/\/(?:video|photo|v)\/(\d{15,22})/i)
    || String(finalUrl || '').match(/(?:item_id|video_id|aweme_id)=(\d{15,22})/i);
  const isPhoto = /\/photo\//i.test(cleanUrl);
  const videoId = videoMatch ? videoMatch[1] : '';
  const handleStr = handleMatch ? handleMatch[1].toLowerCase() : '';
  let tsMs = null;
  if (videoId) {
    try {
      const sec = Number(BigInt(videoId) >> 32n);
      if (sec > 1420070400 && sec < 4102444800) tsMs = sec * 1000;
    } catch (_) {}
  }
  const canonical = (handleStr && videoId)
    ? `https://www.tiktok.com/${handleStr}/${isPhoto ? 'photo' : 'video'}/${videoId}`
    : cleanUrl;
  return { cleanUrl: canonical, handleStr, videoId, isPhoto, tsMs };
}

export default async function handler(req, res) {
  res.setHeader('Cache-Control', 'public, s-maxage=3600, stale-while-revalidate=86400');

  const rawUrl = String((req.query && req.query.url) || '').trim();
  if (!rawUrl || rawUrl.length > 1024 || !isAllowedTikTokUrl(rawUrl)) {
    return res.status(400).json({ ok: false, error: 'URL TikTok không hợp lệ' });
  }

  let currentUrl = rawUrl;
  const maxHops = 5;

  try {
    for (let hop = 0; hop < maxHops; hop++) {
      if (!isAllowedTikTokUrl(currentUrl)) break;
      const metaNow = extractTikTokMeta(currentUrl);
      if (metaNow.handleStr && metaNow.videoId) {
        return res.status(200).json({ ok: true, ...metaNow, hops: hop });
      }

      const controller = new AbortController();
      const timer = setTimeout(() => controller.abort(), 6500);
      let resp;
      try {
        resp = await fetch(currentUrl, {
          method: 'GET',
          redirect: 'manual',
          signal: controller.signal,
          headers: {
            'User-Agent': 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36',
            'Accept': 'text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8',
            'Accept-Language': 'vi-VN,vi;q=0.9,en;q=0.8'
          }
        });
      } finally {
        clearTimeout(timer);
      }

      const loc = resp.headers.get('location');
      if (loc && resp.status >= 300 && resp.status < 400) {
        currentUrl = new URL(loc, currentUrl).toString();
        continue;
      }

      // Một số trường hợp TikTok trả HTML chứa canonical link trong meta/link
      if (resp.ok) {
        const html = (await resp.text()).slice(0, 20000);
        const canonMatch = html.match(/https?:\/\/(?:www\.)?tiktok\.com\/@[A-Za-z0-9._]+\/(?:video|photo)\/\d{15,22}/i);
        if (canonMatch) {
          currentUrl = canonMatch[0];
        }
      }
      break;
    }

    const meta = extractTikTokMeta(currentUrl);
    return res.status(200).json({ ok: Boolean(meta.videoId || meta.handleStr), ...meta });
  } catch (err) {
    return res.status(200).json({ ok: false, error: err && err.name === 'AbortError' ? 'Timeout' : String(err?.message || 'Resolve failed') });
  }
}
