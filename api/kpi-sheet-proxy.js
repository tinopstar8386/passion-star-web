// Vercel Serverless API: Proxy kết nối WebApp kpi-sheet-manager.html <-> Google Apps Script KpiSheetAPI.gs
// Endpoint: GET/POST /api/kpi-sheet-proxy

module.exports = async function handler(req, res) {
  res.setHeader("Access-Control-Allow-Origin", "*");
  res.setHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
  res.setHeader("Access-Control-Allow-Headers", "Content-Type");
  res.setHeader("Cache-Control", "no-store, max-age=0");

  if (req.method === "OPTIONS") return res.status(200).end();

  try {
    let scriptUrl = "";
    let action = "overview";
    let payload = {};

    if (req.method === "GET") {
      scriptUrl = String(req.query.scriptUrl || "").trim();
      action = String(req.query.action || "overview").trim();
      if (req.query.month) payload.month = String(req.query.month).trim();
    } else if (req.method === "POST") {
      const body = typeof req.body === "string" ? JSON.parse(req.body) : (req.body || {});
      scriptUrl = String(body.scriptUrl || "").trim();
      action = String(body.action || "overview").trim();
      payload = body.payload || {};
    } else {
      return res.status(405).json({ ok: false, error: "Chỉ hỗ trợ GET và POST." });
    }

    if (!scriptUrl || !/^https:\/\/script\.google\.com\/macros\/s\/[^/]+\/exec/i.test(scriptUrl)) {
      return res.status(400).json({
        ok: false,
        error: "URL Apps Script Web App không hợp lệ (cần có dạng https://script.google.com/macros/s/.../exec)."
      });
    }

    let upstream;
    if (req.method === "GET") {
      const u = new URL(scriptUrl);
      u.searchParams.set("action", action);
      if (payload.month) u.searchParams.set("month", payload.month);
      upstream = await fetch(u.toString(), { method: "GET", redirect: "follow" });
    } else {
      upstream = await fetch(scriptUrl, {
        method: "POST",
        redirect: "follow",
        headers: { "Content-Type": "text/plain;charset=utf-8" },
        body: JSON.stringify({ action, payload })
      });
    }

    const rawText = await upstream.text();
    let parsed = null;
    try {
      parsed = JSON.parse(rawText);
    } catch (_) {
      return res.status(502).json({
        ok: false,
        error: "Apps Script trả về nội dung không phải JSON. Kiểm tra lại quyền triển khai Web App là 'Anyone (Bất kỳ ai)'.",
        preview: rawText.slice(0, 260)
      });
    }

    if (!parsed || parsed.ok === false) {
      return res.status(400).json({
        ok: false,
        error: (parsed && parsed.error) || "Apps Script trả về lỗi.",
        detail: parsed
      });
    }

    return res.status(200).json(parsed);
  } catch (err) {
    return res.status(500).json({
      ok: false,
      error: err && err.message ? err.message : "Lỗi máy chủ khi kết nối Google Apps Script."
    });
  }
};
