// Vercel Serverless API: Proxy ghi ngược Link Background lên Google Sheet qua Google Apps Script Web App
// Endpoint: POST /api/sheet-write

module.exports = async function handler(req, res) {
  res.setHeader("Access-Control-Allow-Origin", "*");
  res.setHeader("Access-Control-Allow-Methods", "POST, OPTIONS");
  res.setHeader("Access-Control-Allow-Headers", "Content-Type");
  res.setHeader("Cache-Control", "no-store, max-age=0");

  if (req.method === "OPTIONS") return res.status(200).end();
  if (req.method !== "POST") {
    return res.status(405).json({ ok: false, error: "Chỉ hỗ trợ phương thức POST." });
  }

  try {
    const body = typeof req.body === "string" ? JSON.parse(req.body) : (req.body || {});
    const webhookUrl = String(body.webhookUrl || "").trim();
    if (!webhookUrl || !/^https:\/\/script\.google\.com\/macros\/s\/[^/]+\/exec/i.test(webhookUrl)) {
      return res.status(400).json({
        ok: false,
        error: "URL Google Apps Script Web App không hợp lệ (phải có dạng https://script.google.com/macros/s/.../exec)."
      });
    }

    const forwardPayload = {
      sheetId: String(body.sheetId || "").trim(),
      gid: String(body.gid || "0").trim(),
      updates: Array.isArray(body.updates) ? body.updates : []
    };

    if (!forwardPayload.sheetId || forwardPayload.updates.length === 0) {
      return res.status(400).json({ ok: false, error: "Thiếu sheetId hoặc danh sách ô cần cập nhật." });
    }

    const upstream = await fetch(webhookUrl, {
      method: "POST",
      redirect: "follow",
      headers: { "Content-Type": "text/plain;charset=utf-8" },
      body: JSON.stringify(forwardPayload)
    });

    const rawText = await upstream.text();
    let parsed = null;
    try {
      parsed = JSON.parse(rawText);
    } catch (_) {
      return res.status(502).json({
        ok: false,
        error: "Apps Script trả về dữ liệu không phải JSON. Hãy kiểm tra quyền triển khai Apps Script là 'Bất kỳ ai (Anyone)'!",
        detail: rawText.slice(0, 260)
      });
    }

    if (!parsed || parsed.ok === false) {
      return res.status(400).json({
        ok: false,
        error: (parsed && parsed.error) || "Apps Script báo lỗi khi ghi Google Sheet.",
        detail: parsed
      });
    }

    return res.status(200).json({ ok: true, result: parsed });
  } catch (err) {
    return res.status(500).json({
      ok: false,
      error: err && err.message ? err.message : "Lỗi máy chủ khi đồng bộ lên Google Sheet."
    });
  }
};
