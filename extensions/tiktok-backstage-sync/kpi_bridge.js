// kpi_bridge.js - Cầu nối giữa trang tiktok-live-kpi.html và Extension Background Service Worker
(() => {
  const EXT_VERSION = '1.0.0';

  // Đánh dấu trên DOM để trang KPI nhận diện ngay cả khi tải xong trước/sau
  try {
    document.documentElement.setAttribute('data-ps-bs-ext', EXT_VERSION);
  } catch (_) {}

  function postToPage(payload) {
    window.postMessage({ source: 'ps-backstage-ext', version: EXT_VERSION, ...payload }, '*');
  }

  // Thông báo sẵn sàng
  postToPage({ type: 'EXT_READY' });

  let activeScanPort = null;

  window.addEventListener('message', (event) => {
    if (event.source !== window) return;
    const msg = event.data;
    if (!msg || msg.source !== 'ps-kpi-page') return;

    if (msg.type === 'PING') {
      postToPage({ type: 'PONG', requestId: msg.requestId, ok: true, mode: 'extension' });
      return;
    }

    if (msg.type === 'OPEN_LOGIN') {
      chrome.runtime.sendMessage(
        { type: 'OPEN_LOGIN', username: msg.username || '' },
        (resp) => {
          if (chrome.runtime.lastError) {
            postToPage({
              type: 'OPEN_LOGIN_RESULT',
              requestId: msg.requestId,
              ok: false,
              message: chrome.runtime.lastError.message
            });
            return;
          }
          postToPage({
            type: 'OPEN_LOGIN_RESULT',
            requestId: msg.requestId,
            ...(resp || { ok: true })
          });
        }
      );
      return;
    }

    if (msg.type === 'SCAN_ACCOUNTS') {
      if (activeScanPort) {
        try { activeScanPort.disconnect(); } catch (_) {}
        activeScanPort = null;
      }

      try {
        const port = chrome.runtime.connect({ name: 'ps-backstage-scan' });
        activeScanPort = port;
        let finished = false;

        port.onMessage.addListener((bgMsg) => {
          if (!bgMsg) return;
          if (bgMsg.type === 'SCAN_PROGRESS') {
            postToPage({ type: 'SCAN_PROGRESS', requestId: msg.requestId, progress: bgMsg.progress });
          } else if (bgMsg.type === 'SCAN_RESULT') {
            finished = true;
            postToPage({ type: 'SCAN_RESULT', requestId: msg.requestId, data: bgMsg.data });
            try { port.disconnect(); } catch (_) {}
            if (activeScanPort === port) activeScanPort = null;
          } else if (bgMsg.type === 'SCAN_ERROR') {
            finished = true;
            postToPage({ type: 'SCAN_ERROR', requestId: msg.requestId, message: bgMsg.message || 'Lỗi quét Backstage' });
            try { port.disconnect(); } catch (_) {}
            if (activeScanPort === port) activeScanPort = null;
          }
        });

        port.onDisconnect.addListener(() => {
          if (activeScanPort === port) activeScanPort = null;
          if (!finished) {
            const errMsg = chrome.runtime.lastError?.message || 'Kết nối với Extension bị ngắt giữa chừng.';
            postToPage({ type: 'SCAN_ERROR', requestId: msg.requestId, message: errMsg });
          }
        });

        port.postMessage({
          type: 'START_SCAN',
          accounts: msg.accounts || [],
          targetYear: msg.targetYear,
          targetMonth: msg.targetMonth
        });
      } catch (err) {
        postToPage({
          type: 'SCAN_ERROR',
          requestId: msg.requestId,
          message: err?.message || 'Không kết nối được với Extension'
        });
      }
    }
  });
})();
