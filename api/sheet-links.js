// Vercel Serverless API: Đọc dữ liệu Google Sheets
// - Ưu tiên đọc trực tiếp qua Google Apps Script Web App (?scriptUrl=...) để KHÔNG BỊ CACHE (tức thì 1-2s)
// - Tự động fallback về gviz/tq + htmlview nếu chưa gắn Apps Script hoặc gặp lỗi
// Endpoint: /api/sheet-links?sheetId=...&gid=...&scriptUrl=...

function parseSheetUrlParams(rawUrl, qSheetId, qGid) {
  let sheetId = (qSheetId || "").trim();
  let gid = (qGid || "").trim();
  if (rawUrl) {
    const idM = String(rawUrl).match(/\/spreadsheets\/d\/([a-zA-Z0-9-_]+)/);
    if (idM) sheetId = idM[1];
    const gidM = String(rawUrl).match(/[?&#]gid=(\d+)/);
    if (gidM) gid = gidM[1];
  }
  return { sheetId, gid: gid || "0" };
}

function decodeHtmlEntities(str) {
  return String(str || "")
    .replace(/&#x([0-9a-f]+);/gi, (_, hex) => {
      try { return String.fromCodePoint(parseInt(hex, 16)); } catch (_) { return _; }
    })
    .replace(/&#(\d+);/g, (_, dec) => {
      try { return String.fromCodePoint(parseInt(dec, 10)); } catch (_) { return _; }
    })
    .replace(/&amp;/g, "&")
    .replace(/&lt;/g, "<")
    .replace(/&gt;/g, ">")
    .replace(/&quot;/g, '"')
    .replace(/&apos;|&#39;/g, "'")
    .replace(/&nbsp;/g, " ");
}

function normLabelKey(str) {
  return String(str || "").replace(/\s+/g, " ").trim();
}

async function fetchHtmlViewLinkMap(sheetId, gid) {
  const linkByText = new Map();
  const linkByNorm = new Map();
  try {
    const htmlUrl = `https://docs.google.com/spreadsheets/d/${sheetId}/htmlview/sheet?headers=false&gid=${encodeURIComponent(gid)}&_ts=${Date.now()}`;
    const hRes = await fetch(htmlUrl, { headers: { "User-Agent": "Mozilla/5.0" } });
    if (!hRes.ok) return { linkByText, linkByNorm };
    const html = await hRes.text();
    const trMatches = html.match(/<tr[^>]*>[\s\S]*?<\/tr>/gi) || [];
    const anchorRegex = /<a\s+[^>]*href="([^"]+)"[^>]*>([\s\S]*?)<\/a>/gi;
    for (const tr of trMatches) {
      let m;
      while ((m = anchorRegex.exec(tr)) !== null) {
        const href = unwrapGoogleRedirect(decodeHtmlEntities(m[1]));
        const label = decodeHtmlEntities(m[2].replace(/<[^>]+>/g, "")).trim();
        if (href && label) {
          if (!linkByText.has(label)) linkByText.set(label, href);
          const nk = normLabelKey(label);
          if (nk && !linkByNorm.has(nk)) linkByNorm.set(nk, href);
        }
      }
    }
  } catch (_) {}
  return { linkByText, linkByNorm };
}

function enrichGridWithHtmlLinks(grid, linkMaps) {
  if (!linkMaps || (!linkMaps.linkByText.size && !linkMaps.linkByNorm.size)) return grid;
  grid.forEach(row => {
    row.forEach(cell => {
      if (!cell.url && cell.text) {
        const exact = linkMaps.linkByText.get(cell.text);
        if (exact) {
          cell.url = exact;
        } else {
          const nk = normLabelKey(cell.text);
          if (nk && linkMaps.linkByNorm.has(nk)) {
            cell.url = linkMaps.linkByNorm.get(nk);
          }
        }
      }
    });
  });
  return grid;
}

function unwrapGoogleRedirect(href) {
  if (!href) return "";
  try {
    const u = new URL(href);
    if ((u.hostname === "www.google.com" || u.hostname === "google.com") && u.pathname === "/url") {
      const target = u.searchParams.get("q") || u.searchParams.get("url");
      if (target) return target;
    }
  } catch (_) {}
  return href;
}

function extractUrlFromText(text) {
  const m = String(text || "").match(/https?:\/\/[^\s<>"']+/i);
  return m ? m[0].replace(/[),.;]+$/, "") : "";
}

async function fetchViaAppsScript(scriptUrl, sheetId, gid) {
  const cleanUrl = String(scriptUrl || "").trim();
  if (!/^https:\/\/script\.google\.com\/macros\/s\/[^/]+\/exec/i.test(cleanUrl)) {
    return null;
  }
  try {
    const sep = cleanUrl.includes("?") ? "&" : "?";
    const target = `${cleanUrl}${sep}sheetId=${encodeURIComponent(sheetId)}&gid=${encodeURIComponent(gid)}&_ts=${Date.now()}`;
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), 9000);
    const r = await fetch(target, {
      method: "GET",
      redirect: "follow",
      headers: { "User-Agent": "Mozilla/5.0" },
      signal: controller.signal
    });
    clearTimeout(timer);
    if (!r.ok) return null;
    const text = await r.text();
    const data = JSON.parse(text);
    if (data && data.ok && Array.isArray(data.rows)) {
      return data.rows.map(row =>
        (Array.isArray(row) ? row : []).map(cell => {
          const txt = String(cell?.text ?? "").trim();
          const url = String(cell?.url ?? "").trim() || extractUrlFromText(txt);
          return { text: txt, url };
        })
      );
    }
  } catch (_) {}
  return null;
}

module.exports = async function handler(req, res) {
  res.setHeader("Access-Control-Allow-Origin", "*");
  res.setHeader("Access-Control-Allow-Methods", "GET, OPTIONS");
  res.setHeader("Cache-Control", "no-store, max-age=0");
  if (req.method === "OPTIONS") return res.status(200).end();

  const { sheetId, gid } = parseSheetUrlParams(req.query.url, req.query.sheetId, req.query.gid);
  const scriptUrl = String(req.query.scriptUrl || "").trim();

  if (!sheetId || !/^[a-zA-Z0-9-_]+$/.test(sheetId)) {
    return res.status(400).json({ ok: false, error: "Link hoặc Sheet ID không hợp lệ." });
  }

  try {
    // 0. Ưu tiên đọc trực tiếp qua Apps Script Web App (Zero-Cache, tức thì 1-2s)
    //    chạy song song với htmlview để bổ sung đầy đủ URL ẩn của YouTube Smart Chip & =HYPERLINK()
    if (scriptUrl) {
      const [liveRows, linkMaps] = await Promise.all([
        fetchViaAppsScript(scriptUrl, sheetId, gid),
        fetchHtmlViewLinkMap(sheetId, gid)
      ]);
      if (liveRows) {
        enrichGridWithHtmlLinks(liveRows, linkMaps);
        return res.status(200).json({
          ok: true,
          source: "apps-script",
          sheetId,
          gid,
          fetchedAt: new Date().toISOString(),
          rows: liveRows
        });
      }
    }

    // 1. Fallback: Lấy dữ liệu bảng chuẩn qua gviz/tq song song với htmlview
    const gvizUrl = `https://docs.google.com/spreadsheets/d/${sheetId}/gviz/tq?tqx=out:json&gid=${encodeURIComponent(gid)}&_ts=${Date.now()}`;
    const [gvizRes, linkMaps] = await Promise.all([
      fetch(gvizUrl, { headers: { "User-Agent": "Mozilla/5.0" } }),
      fetchHtmlViewLinkMap(sheetId, gid)
    ]);
    if (!gvizRes.ok) {
      return res.status(gvizRes.status).json({
        ok: false,
        error: "Không đọc được Google Sheet. Hãy đảm bảo Sheet đang bật quyền 'Bất kỳ ai có đường liên kết đều có thể xem'."
      });
    }
    const rawText = await gvizRes.text();
    const startIdx = rawText.indexOf("{");
    const endIdx = rawText.lastIndexOf("}");
    if (startIdx < 0 || endIdx < 0) {
      return res.status(502).json({ ok: false, error: "Google Sheet không trả về dữ liệu công khai. Vui lòng kiểm tra quyền chia sẻ." });
    }
    const gvizJson = JSON.parse(rawText.slice(startIdx, endIdx + 1));
    const table = gvizJson.table || { cols: [], rows: [] };

    const grid = (table.rows || []).map(row => {
      const cells = row.c || [];
      return cells.map(c => {
        const val = c && c.v !== null && c.v !== undefined ? String(c.v) : "";
        const fmt = c && c.f !== null && c.f !== undefined ? String(c.f) : "";
        const text = (val || fmt).trim();
        return { text, url: extractUrlFromText(text) };
      });
    });

    // 2. Bổ sung hyperlink ẩn (YouTube Smart Chip, Ctrl+K, =HYPERLINK) bằng htmlview
    enrichGridWithHtmlLinks(grid, linkMaps);

    return res.status(200).json({
      ok: true,
      source: "gviz",
      sheetId,
      gid,
      fetchedAt: new Date().toISOString(),
      rows: grid
    });
  } catch (err) {
    return res.status(500).json({ ok: false, error: err && err.message ? err.message : "Lỗi máy chủ khi tải Google Sheet." });
  }
};
