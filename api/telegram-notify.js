export default async function handler(req, res) {
  res.setHeader('Access-Control-Allow-Origin', '*');
  res.setHeader('Access-Control-Allow-Methods', 'POST, OPTIONS');
  res.setHeader('Access-Control-Allow-Headers', 'Content-Type');

  if (req.method === 'OPTIONS') {
    return res.status(200).end();
  }

  if (req.method !== 'POST') {
    return res.status(405).json({ ok: false, error: 'Method not allowed' });
  }

  try {
    let body = req.body;
    if (typeof body === 'string') {
      try {
        body = JSON.parse(body);
      } catch (_) {
        return res.status(400).json({ ok: false, error: 'Invalid JSON payload' });
      }
    }

    const botToken = String(body?.botToken || '').trim();
    const chatId = String(body?.chatId || '').trim();
    const text = String(body?.text || '').trim();

    if (!botToken || !chatId || !text) {
      return res.status(400).json({ ok: false, error: 'Thiếu botToken, chatId hoặc nội dung tin nhắn.' });
    }

    if (!/^\d+:[A-Za-z0-9_-]{20,}$/.test(botToken)) {
      return res.status(400).json({ ok: false, error: 'Định dạng Bot Token không hợp lệ.' });
    }

    if (!/^-?\d+$/.test(chatId) && !/^@[A-Za-z0-9_]{5,}$/.test(chatId)) {
      return res.status(400).json({ ok: false, error: 'Định dạng Chat ID không hợp lệ.' });
    }

    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 12000);

    try {
      const tgResp = await fetch(`https://api.telegram.org/bot${botToken}/sendMessage`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          chat_id: chatId,
          text: text.slice(0, 4000),
          parse_mode: 'HTML',
          disable_web_page_preview: true
        }),
        signal: controller.signal
      });

      const data = await tgResp.json().catch(() => ({}));
      if (!tgResp.ok || !data.ok) {
        return res.status(502).json({
          ok: false,
          error: data.description || `Telegram trả về mã lỗi ${tgResp.status}`
        });
      }

      return res.status(200).json({ ok: true, messageId: data.result?.message_id || null });
    } finally {
      clearTimeout(timeout);
    }
  } catch (err) {
    return res.status(500).json({
      ok: false,
      error: err?.name === 'AbortError' ? 'Hết thời gian kết nối Telegram.' : (err?.message || 'Lỗi gửi Telegram')
    });
  }
}
