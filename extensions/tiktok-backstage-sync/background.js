// background.js - Manifest V3 Service Worker quét trực tiếp TikTok LIVE Backstage bằng phiên đăng nhập sẵn trên trình duyệt

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const pad2 = (n) => String(n).padStart(2, '0');

function buildBackstageUrl(username) {
  const clean = String(username || '').trim().replace(/^@+/, '');
  if (!clean) return 'https://live-backstage.tiktok.com/portal/anchor/list';
  return `https://live-backstage.tiktok.com/portal/anchor/detail?activeTab=videos&enter_from=anchor_list_page&username=${encodeURIComponent(clean)}`;
}

// ==================== PARSER CHUNG ====================

function parseDurationTextToSeconds(raw) {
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

  const hms = s.match(/^(\d{1,2}):(\d{2}):(\d{2})$/);
  if (hms) return Number(hms[1]) * 3600 + Number(hms[2]) * 60 + Number(hms[3]);
  return null;
}

function detectDateOrderFromSamples(rawStrings, pageHint = '') {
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

function parseBackstageDateTime(raw, dateOrder = 'DMY') {
  const str = String(raw || '').trim();
  if (!str) return null;

  let y, mo, d, h, mi, sec = 0;

  let m = str.match(/(\d{4})[\/\-](\d{1,2})[\/\-](\d{1,2})[\sT]+(\d{1,2}):(\d{2})(?::(\d{2}))?(?:\s*(am|pm))?/i);
  if (m) {
    y = Number(m[1]); mo = Number(m[2]); d = Number(m[3]);
    h = Number(m[4]); mi = Number(m[5]); sec = Number(m[6] || 0);
    const ap = (m[7] || '').toLowerCase();
    if (ap === 'pm' && h >= 1 && h < 12) h += 12;
    else if (ap === 'am' && h === 12) h = 0;
  } else {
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

function normalizeRawRowsToSessions(rawRows, pageHint = '', extraDateSamples = []) {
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
      if (diffSec >= 0 && diffSec < 86400 * 2) durationSec = diffSec;
    }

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

// ==================== HÀM CHẠY TRONG TAB TIKTOK BACKSTAGE ====================

function extractBackstagePageDom() {
  const href = location.href || '';
  const bodyText = (document.body && document.body.innerText) ? document.body.innerText : '';
  const lowerText = bodyText.toLowerCase();

  const isVisibleEl = (el) => {
    if (!el) return false;
    const st = window.getComputedStyle(el);
    if (!st || st.display === 'none' || st.visibility === 'hidden' || Number(st.opacity) < 0.1) return false;
    const r = el.getBoundingClientRect();
    return r.width > 120 && r.height > 120;
  };

  const isLoginUrl = /\/login\b|passport|accounts\.tiktok|auth\/login/i.test(href);
  const captchaCandidates = Array.from(document.querySelectorAll(
    '.secsdk-captcha-drag-wrapper, .captcha_verify_container, [class*="captcha-verify"], iframe[src*="captcha"], [role="dialog"][class*="captcha"]'
  ));
  const hasVisibleCaptcha = captchaCandidates.some(isVisibleEl);
  const hasPasswordInput = Array.from(document.querySelectorAll('input[type="password"]')).some((el) => {
    const r = el.getBoundingClientRect();
    return r.width > 40 && r.height > 16;
  });
  const hasBackstageHeader = /phiên live|tóm tắt thông tin|buổi live mới nhất|live streams|live sessions|information summary|creator details|first live|latest live|直播场次/i.test(lowerText);
  const hasCaptcha = hasVisibleCaptcha && !hasBackstageHeader;
  const needsLogin = isLoginUrl || hasVisibleCaptcha || (hasPasswordInput && !hasBackstageHeader);

  let sessionsTabClicked = false;
  if (!needsLogin) {
    const tabEls = Array.from(document.querySelectorAll('[role="tab"], .arco-tabs-header-title, [class*="tab-item"], button, a, div'));
    for (const el of tabEls) {
      if (el.children && el.children.length > 2) continue;
      const txt = (el.innerText || '').trim();
      if (/^(Phiên LIVE|LIVE streams|LIVE sessions|直播场次)$/i.test(txt)) {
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

  const rawRows = [];
  const dtTestRe = /(?:\d{4}[\/\-]\d{1,2}[\/\-]\d{1,2}|\d{1,2}[\/\-]\d{1,2}[\/\-]\d{4})[\sT,]+\d{1,2}:\d{2}/g;

  const trList = Array.from(document.querySelectorAll('table tbody tr, [role="row"]'));
  for (const tr of trList) {
    if (tr.closest('thead')) continue;
    const cells = Array.from(tr.querySelectorAll('td, [role="cell"]'))
      .map((td) => (td.innerText || '').replace(/\s+/g, ' ').trim())
      .filter(Boolean);
    const text = cells.length ? cells.join('\t') : (tr.innerText || '').replace(/\s+/g, ' ').trim();
    const matches = text.match(dtTestRe);
    if (matches && matches.length >= 2) {
      rawRows.push({ cells, text });
    }
  }

  if (rawRows.length === 0 && !needsLogin) {
    const lines = bodyText.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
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
            text: lines[i] + '\t' + lines[i + 1] + (durLine ? '\t' + durLine : '')
          });
          i++;
        }
      }
    }
  }

  const hasEmptyState = /không có dữ liệu|chưa có phiên live|no data|no live sessions|no live streams|暂无数据|empty/i.test(lowerText)
    && rawRows.length === 0
    && hasBackstageHeader;

  const summaryDates = [];
  const allDtMatches = bodyText.match(dtTestRe) || [];
  for (let i = 0; i < Math.min(6, allDtMatches.length); i++) summaryDates.push(allDtMatches[i]);

  const nextBtn = document.querySelector(
    '.arco-pagination-item-next:not(.arco-pagination-item-disabled), ' +
    'li.ant-pagination-next:not(.ant-pagination-disabled) button, ' +
    'button[aria-label*="Next"]:not([disabled]), ' +
    'button[aria-label*="Tiếp"]:not([disabled])'
  );
  const hasNextPage = Boolean(nextBtn && !nextBtn.disabled && !nextBtn.classList.contains('arco-pagination-item-disabled'));

  return {
    href,
    lang: document.documentElement.lang || '',
    needsLogin,
    hasCaptcha,
    hasBackstageHeader,
    sessionsTabClicked,
    hasEmptyState,
    hasNextPage,
    rawRows,
    summaryDates,
    snippet: bodyText.slice(0, 400)
  };
}

function scrollToBackstageTable() {
  window.scrollTo(0, 650);
}

function clickBackstageNextPage() {
  const nextBtn = document.querySelector(
    '.arco-pagination-item-next:not(.arco-pagination-item-disabled), ' +
    'li.ant-pagination-next:not(.ant-pagination-disabled) button, ' +
    'button[aria-label*="Next"]:not([disabled]), ' +
    'button[aria-label*="Tiếp"]:not([disabled])'
  );
  if (!nextBtn || nextBtn.disabled) return false;
  nextBtn.click();
  return true;
}

// ==================== ĐIỀU PHỐI TAB QUÉT ====================

async function waitForTabReady(tabId, timeoutMs = 12000) {
  const start = Date.now();
  while (Date.now() - start < timeoutMs) {
    try {
      const tab = await chrome.tabs.get(tabId);
      if (tab && tab.status === 'complete') return tab;
    } catch (_) {
      throw new Error('Tab quét Backstage đã bị đóng.');
    }
    await sleep(300);
  }
  return await chrome.tabs.get(tabId);
}

async function execInTab(tabId, func) {
  const res = await chrome.scripting.executeScript({ target: { tabId }, func });
  return res && res[0] ? res[0].result : null;
}

async function scanOneAccountInTab(tabId, username, targetMonthPrefix, skipNavigate = false) {
  const url = buildBackstageUrl(username);
  if (!skipNavigate) {
    await chrome.tabs.update(tabId, { url });
  }
  await waitForTabReady(tabId, 12000).catch(() => {});

  let snap = null;
  for (let attempt = 0; attempt < 26; attempt++) {
    await sleep(500);
    // Kiểm tra xem tab có bị chuyển hướng sang trang đăng nhập ngoài domain live-backstage không
    let tabInfo;
    try {
      tabInfo = await chrome.tabs.get(tabId);
    } catch (_) {
      return { username, ok: false, error: 'Tab quét đã bị đóng giữa chừng.' };
    }
    if (tabInfo?.url && !tabInfo.url.startsWith('https://live-backstage.tiktok.com')) {
      await chrome.tabs.update(tabId, { active: true }).catch(() => {});
      return {
        username,
        ok: false,
        needsLogin: true,
        hasCaptcha: false,
        error: 'Chưa đăng nhập TikTok LIVE Backstage. Vui lòng đăng nhập trên tab Backstage vừa mở rồi bấm Quét lại.'
      };
    }

    try {
      snap = await execInTab(tabId, extractBackstagePageDom);
    } catch (_) {
      continue;
    }
    if (!snap) continue;

    if (snap.needsLogin) {
      await chrome.tabs.update(tabId, { active: true }).catch(() => {});
      return {
        username,
        ok: false,
        needsLogin: true,
        hasCaptcha: Boolean(snap.hasCaptcha),
        error: snap.hasCaptcha
          ? 'TikTok yêu cầu xác minh (CAPTCHA). Vui lòng hoàn tất trực tiếp trên tab Backstage vừa mở rồi bấm Quét lại.'
          : 'Chưa đăng nhập TikTok LIVE Backstage. Vui lòng đăng nhập trên tab Backstage vừa mở rồi bấm Quét lại.'
      };
    }
    if (snap.sessionsTabClicked) {
      await sleep(700);
      continue;
    }
    if (snap.hasBackstageHeader && (!snap.rawRows || snap.rawRows.length === 0) && attempt === 3) {
      await execInTab(tabId, scrollToBackstageTable).catch(() => {});
    }
    if (snap.rawRows && snap.rawRows.length > 0) {
      await sleep(400);
      snap = await execInTab(tabId, extractBackstagePageDom).catch(() => snap);
      break;
    }
    if (snap.hasEmptyState && attempt >= 4) {
      break;
    }
  }

  if (!snap) {
    return { username, ok: false, error: 'Không đọc được dữ liệu từ trang Backstage (hết thời gian chờ).' };
  }

  const allRawRows = [...(snap.rawRows || [])];
  const pageHint = `${snap.lang} ${snap.snippet}`;
  const summaryDates = [...(snap.summaryDates || [])];
  let reachedEndOfHistory = !snap.hasNextPage;

  const monthStartISO = targetMonthPrefix ? `${targetMonthPrefix}-01` : '';
  let pageNum = 1;
  while (monthStartISO && snap.hasNextPage && pageNum < 4) {
    const curSessions = normalizeRawRowsToSessions(allRawRows, pageHint, summaryDates);
    const oldestDate = curSessions.length ? curSessions[curSessions.length - 1].date : '';
    if (oldestDate && oldestDate < monthStartISO) {
      reachedEndOfHistory = true;
      break;
    }
    const clicked = await execInTab(tabId, clickBackstageNextPage).catch(() => false);
    if (!clicked) {
      reachedEndOfHistory = true;
      break;
    }
    pageNum++;
    const prevFirst = snap.rawRows?.[0]?.text || '';
    let nextSnap = null;
    for (let w = 0; w < 14; w++) {
      await sleep(450);
      const cur = await execInTab(tabId, extractBackstagePageDom).catch(() => null);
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

// ==================== LISTENERS ====================

chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  if (!msg) return;
  if (msg.type === 'OPEN_LOGIN') {
    const url = buildBackstageUrl(msg.username || '');
    chrome.tabs.create({ url, active: true })
      .then(() => sendResponse({
        ok: true,
        url,
        message: 'Đã mở tab TikTok LIVE Backstage. Nếu chưa đăng nhập, hãy đăng nhập rồi quay lại bấm Quét.'
      }))
      .catch((err) => sendResponse({ ok: false, message: err?.message || 'Không mở được tab Backstage' }));
    return true;
  }
});

let isScanning = false;

chrome.runtime.onConnect.addListener((port) => {
  if (port.name !== 'ps-backstage-scan') return;

  port.onMessage.addListener(async (msg) => {
    if (!msg || msg.type !== 'START_SCAN') return;

    const safePost = (payload) => {
      try { port.postMessage(payload); } catch (_) {}
    };

    if (isScanning) {
      safePost({ type: 'SCAN_ERROR', message: 'Đang có một lượt quét Backstage chạy. Vui lòng đợi hoàn tất.' });
      return;
    }

    const list = (Array.isArray(msg.accounts) ? msg.accounts : [])
      .map((a) => ({
        id: a.id || '',
        username: String(a.username || a.accountName || '').trim().replace(/^@+/, ''),
        displayName: a.displayName || a.username || a.accountName || ''
      }))
      .filter((a) => a.username);

    if (list.length === 0) {
      safePost({ type: 'SCAN_ERROR', message: 'Không có tài khoản TikTok hợp lệ nào để quét.' });
      return;
    }

    const targetMonthPrefix = (msg.targetYear && msg.targetMonth >= 1 && msg.targetMonth <= 12)
      ? `${msg.targetYear}-${pad2(msg.targetMonth)}`
      : '';

    isScanning = true;
    let helperTabId = null;
    let helperWindowId = null;
    let keepTabOpenForLogin = false;

    try {
      // Mở 1 cửa sổ popup ở trạng thái thu nhỏ (minimized) để hoàn toàn không cướp tiêu điểm hay làm rối thanh tab đang làm việc
      try {
        const helperWin = await chrome.windows.create({
          url: buildBackstageUrl(list[0].username),
          type: 'popup',
          state: 'minimized'
        });
        helperWindowId = helperWin.id;
        helperTabId = helperWin.tabs && helperWin.tabs[0] ? helperWin.tabs[0].id : null;
      } catch (_) {
        const windowId = port.sender?.tab?.windowId;
        const createOpts = { url: buildBackstageUrl(list[0].username), active: false };
        if (windowId !== undefined) createOpts.windowId = windowId;
        const helperTab = await chrome.tabs.create(createOpts);
        helperTabId = helperTab.id;
      }

      if (!helperTabId) throw new Error('Không khởi tạo được tab quét ngầm.');

      const results = [];
      for (let i = 0; i < list.length; i++) {
        const item = list[i];
        safePost({
          type: 'SCAN_PROGRESS',
          progress: {
            scanning: true,
            currentIndex: i + 1,
            total: list.length,
            currentUsername: item.username,
            currentDisplayName: item.displayName,
            message: `Đang quét ngầm (${i + 1}/${list.length}): ${item.displayName} (@${item.username})...`
          }
        });

        const res = await scanOneAccountInTab(helperTabId, item.username, targetMonthPrefix, i === 0);
        results.push({ accountId: item.id, displayName: item.displayName, ...res });

        if (res.needsLogin) {
          keepTabOpenForLogin = true;
          if (helperWindowId) {
            await chrome.windows.update(helperWindowId, { state: 'normal', focused: true }).catch(() => {});
          }
          safePost({
            type: 'SCAN_RESULT',
            data: {
              ok: false,
              needsLogin: true,
              hasCaptcha: Boolean(res.hasCaptcha),
              message: res.error,
              results
            }
          });
          return;
        }
      }

      safePost({
        type: 'SCAN_RESULT',
        data: {
          ok: true,
          scannedAt: Date.now(),
          targetMonthPrefix,
          results
        }
      });
    } catch (err) {
      safePost({ type: 'SCAN_ERROR', message: err?.message || 'Lỗi quét Backstage' });
    } finally {
      isScanning = false;
      if (!keepTabOpenForLogin) {
        if (helperWindowId) {
          chrome.windows.remove(helperWindowId).catch(() => {});
        } else if (helperTabId) {
          chrome.tabs.remove(helperTabId).catch(() => {});
        }
      }
    }
  });
});
