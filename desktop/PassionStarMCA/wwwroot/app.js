let state = null;
let overview = null;
let currentRoomId = 'room-1';
let catalog = [];
let ws = null;
let activeTab = 'overview';
let lastAlarmBeepAt = 0;

function playAlarmBeep() {
  try {
    const ctx = new (window.AudioContext || window.webkitAudioContext)();
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    osc.type = 'triangle';
    osc.frequency.setValueAtTime(880, ctx.currentTime);
    osc.frequency.setValueAtTime(660, ctx.currentTime + 0.14);
    gain.gain.setValueAtTime(0.18, ctx.currentTime);
    gain.gain.exponentialRampToValueAtTime(0.001, ctx.currentTime + 0.35);
    osc.connect(gain);
    gain.connect(ctx.destination);
    osc.start();
    osc.stop(ctx.currentTime + 0.36);
  } catch {}
}

function showToast(msg) {
  const el = document.getElementById('toast');
  el.textContent = msg;
  el.classList.add('show');
  clearTimeout(el._t);
  el._t = setTimeout(() => el.classList.remove('show'), 2200);
}

function fmtNum(n) {
  return Math.round(Number(n || 0)).toLocaleString('vi-VN');
}

function fmtTime(sec) {
  sec = Math.max(0, Math.floor(sec || 0));
  const m = String(Math.floor(sec / 60)).padStart(2, '0');
  const s = String(sec % 60).padStart(2, '0');
  return `${m}:${s}`;
}

function esc(s) {
  return String(s ?? '')
    .replace(/&/g, '&amp;').replace(/</g, '&lt;')
    .replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

function withRoom(url, roomId = currentRoomId) {
  if (!roomId) return url;
  const sep = url.includes('?') ? '&' : '?';
  return `${url}${sep}room=${encodeURIComponent(roomId)}`;
}

async function api(url, method = 'GET', body = null, roomId = currentRoomId) {
  const fullUrl = url.startsWith('/api/rooms') || url.includes('room=') ? url : withRoom(url, roomId);
  const opts = { method, headers: {} };
  if (body !== null) {
    opts.headers['Content-Type'] = 'application/json';
    opts.body = JSON.stringify(body);
  }
  const res = await fetch(fullUrl, opts);
  const ct = res.headers.get('content-type') || '';
  return ct.includes('application/json') ? res.json() : res.text();
}

function switchTab(tab) {
  activeTab = tab;
  document.querySelectorAll('.nav-tab').forEach(b => b.classList.toggle('active', b.dataset.tab === tab));
  document.querySelectorAll('.tab-panel').forEach(p => p.classList.toggle('active', p.id === `tab-${tab}`));
  if (tab === 'catalog') loadCatalog();
}

async function selectRoom(roomId, openTab = null) {
  currentRoomId = roomId;
  await fetch(`/api/rooms/${encodeURIComponent(roomId)}/activate`, { method: 'POST' });
  state = await api('/api/state', 'GET', null, roomId);
  await loadCatalog();
  if (openTab) switchTab(openTab);
  renderRoomSwitcher();
  renderAll();
}

function copyText(txt) {
  navigator.clipboard.writeText(txt).then(() => showToast('Đã copy link OBS Overlay!'));
}

function exportCsv() {
  window.location.href = withRoom('/api/export/csv');
  showToast(`Đang tải file CSV phòng ${currentRoomId}...`);
}

function exportAllRoomsCsv() {
  window.location.href = '/api/export/csv-all';
  showToast('Đang tải file CSV tổng hợp tất cả phòng...');
}

function roomCmd(payload, roomId = currentRoomId) {
  api('/api/room/command', 'POST', payload, roomId);
}

async function resetScope(scope) {
  const labels = {
    all: 'Reset TOÀN BỘ điểm các chế độ?',
    'pk-multi': 'Reset điểm BXH các Idol về 0?',
    'pk-battle': 'Reset điểm PK 2 phe về 0?',
    'sticker-dance': 'Xóa toàn bộ hàng chờ Nhảy Sticker?',
    arena: 'Reset điểm Lôi Đài về 0?'
  };
  if (!confirm(labels[scope] || 'Xác nhận reset?')) return;
  await api('/api/reset', 'POST', { scope });
  showToast('Đã reset thành công');
}

// ===== WebSocket Connection =====
function connectWs() {
  const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
  ws = new WebSocket(`${proto}//${location.host}/ws?room=all`);
  ws.onmessage = (e) => {
    try {
      const msg = JSON.parse(e.data);
      if (msg.type === 'overview') {
        overview = msg.data;
        if (overview.activeRoomId && overview.activeRoomId !== currentRoomId && !state) {
          currentRoomId = overview.activeRoomId;
        }
        renderRoomSwitcher();
        renderOverviewGrid();
      } else if (msg.type === 'state') {
        if (!msg.roomId || msg.roomId === currentRoomId) {
          state = msg.data;
          renderAll();
        }
      } else if (msg.type === 'gift') {
        const g = msg.data;
        if (msg.roomId === currentRoomId) {
          showToast(`🎁 [${msg.roomId}] ${g.nickname} tặng ${g.giftName} x${g.countDelta} (${fmtNum(g.totalDiamonds)} xu)`);
        }
      }
    } catch {}
  };
  ws.onclose = () => setTimeout(connectWs, 1500);
}

// ===== Multi-Room Master Overview =====
function renderRoomSwitcher() {
  const bar = document.getElementById('roomSwitcherBar');
  if (!bar || !overview) return;
  const rooms = overview.rooms || [];
  bar.innerHTML = rooms.map(r => {
    const dotCls = (r.healthStatus === 'warning' || r.healthStatus === 'reconnecting') ? 'warn' : (r.isConnected ? 'ok' : '');
    const activeCls = r.roomId === currentRoomId ? 'active' : '';
    const displayXu = Math.max(Number(r.actualRoomDiamonds || 0), Number(r.totalDiamondsCaptured || 0));
    return `<button class="room-pill ${activeCls}" onclick="selectRoom('${esc(r.roomId)}')">
      <span class="room-dot ${dotCls}"></span>
      <span>${esc(r.label)}</span>
      ${r.channel ? `<span style="color:#94a3b8;font-size:11px;">${esc(r.channel)}</span>` : ''}
      <span class="room-pill-xu" title="Tổng xu thực tế phòng (vừa bắt: ${fmtNum(r.totalDiamondsCaptured)} xu)">${fmtNum(displayXu)} xu</span>
    </button>`;
  }).join('') + `<button class="room-pill" onclick="addNewRoom()" style="border-style:dashed">+ Thêm phòng</button>`;
}

function renderOverviewGrid() {
  if (!overview) return;
  const sumEl = document.getElementById('masterSummaryLine');
  if (sumEl) {
    const grandActual = Math.max(Number(overview.grandActualRoomDiamonds || 0), Number(overview.grandTotalDiamonds || 0));
    sumEl.textContent = `${overview.connectedCount}/${overview.rooms.length} phòng đang LIVE • Tổng xu thực tế: ${fmtNum(grandActual)} xu • Vừa bắt: ${fmtNum(overview.grandTotalGifts)} quà (+${fmtNum(overview.grandTotalDiamonds)} xu)`;
  }

  const grid = document.getElementById('roomsGrid');
  if (!grid) return;

  // Preserve any channel inputs the user is currently typing in
  const focusedId = document.activeElement?.id || '';
  const draftInputs = {};
  grid.querySelectorAll('input[data-room-ch]').forEach(inp => {
    draftInputs[inp.dataset.roomCh] = inp.value;
  });

  grid.innerHTML = (overview.rooms || []).map(r => {
    const isWarn = r.healthStatus === 'warning' || r.healthStatus === 'reconnecting';
    const isLoginReq = r.healthStatus === 'login-required';
    const cardCls = isWarn ? 'warning' : (r.isConnected ? 'connected' : '');
    const dotCls = isWarn ? 'warn' : (r.isConnected ? 'ok' : '');
    const statusColor = isWarn ? '#f87171' : (isLoginReq ? '#fbbf24' : (r.isConnected ? '#34d399' : '#94a3b8'));
    const inpId = `ch-inp-${r.roomId}`;
    const chVal = (focusedId === inpId && draftInputs[r.roomId] !== undefined)
      ? draftInputs[r.roomId]
      : (draftInputs[r.roomId] && !r.channel ? draftInputs[r.roomId] : (r.channel || ''));

    return `<div class="room-card ${cardCls}" style="${isLoginReq ? 'border-color:rgba(245,158,11,0.65)' : ''}">
      <div class="room-card-top">
        <div class="row" style="gap:6px;">
          <span class="room-dot ${dotCls}" style="${isLoginReq ? 'background:#f59e0b' : ''}"></span>
          <strong style="font-size:15px;">${esc(r.label)}</strong>
          <button class="btn btn-sm" style="padding:2px 6px;font-size:11px;" onclick="renameRoom('${esc(r.roomId)}','${esc(r.label)}')" title="Đổi tên phòng">✎</button>
        </div>
        <span style="font-size:11.5px;color:${statusColor};font-weight:${isLoginReq ? '700' : '600'}">${esc(r.captureMode)}</span>
      </div>

      <div class="row">
        <input id="${inpId}" data-room-ch="${esc(r.roomId)}" class="input" style="flex:1" placeholder="Nhập @id_kenh hoặc link TikTok LIVE" value="${esc(chVal)}"
               onkeydown="if(event.key==='Enter') connectCardRoom('${esc(r.roomId)}')" />
        <button class="btn btn-primary btn-sm" onclick="connectCardRoom('${esc(r.roomId)}')">Mở LIVE</button>
      </div>

      <div class="room-card-stats">
        <div class="mini-stat"><div class="k">Mắt xem</div><div class="v">${fmtNum(r.viewerCount)}</div></div>
        <div class="mini-stat"><div class="k">Xu thực tế phòng</div><div class="v" style="color:#fbbf24">${fmtNum(Math.max(Number(r.actualRoomDiamonds || 0), Number(r.totalDiamondsCaptured || 0)))}</div></div>
        <div class="mini-stat"><div class="k">Vừa bắt (phiên)</div><div class="v" style="color:#38bdf8">${fmtNum(r.totalGiftsCaptured)} quà • +${fmtNum(r.totalDiamondsCaptured)}</div></div>
      </div>

      <div class="last-gift-box">
        ${r.lastGiftSummary ? '🎁 ' + esc(r.lastGiftSummary) : '<span style="color:#64748b">Chưa có quà nào trong phòng này</span>'}
      </div>

      <div class="row" style="justify-content:space-between;">
        <div class="row">
          <button class="btn btn-blue btn-sm" onclick="selectRoom('${esc(r.roomId)}','gifts')">📋 Bảng quà &amp; điểm</button>
          <button class="btn btn-sm" onclick="roomCmd({action:'show-live'},'${esc(r.roomId)}')">📺 Xem LIVE</button>
          <button class="btn ${isLoginReq ? 'btn-amber' : ''} btn-sm" onclick="roomCmd({action:'open-tiktok-login'},'${esc(r.roomId)}')" title="Đăng nhập nick TikTok riêng cho phòng này">🔐 Nick riêng</button>
        </div>
        <div class="row">
          ${r.proxyUrl ? `<span class="badge badge-http" title="${esc(r.proxyUrl)}">Proxy</span>` : ''}
          <button class="btn btn-sm" onclick="roomCmd({action:'toggle-ultralight'},'${esc(r.roomId)}')" title="Tạm ẩn/hiện video phòng này">${r.ultraLightMode ? '⏸ Ẩn video' : '🎬 Video'}</button>
          <button class="btn btn-sm" onclick="roomCmd({action:'reload'},'${esc(r.roomId)}')" title="Tải lại phòng">↻</button>
        </div>
      </div>
    </div>`;
  }).join('');

  if (focusedId) {
    const el = document.getElementById(focusedId);
    if (el) { el.focus(); el.setSelectionRange(el.value.length, el.value.length); }
  }
}

function connectCardRoom(roomId) {
  const inp = document.getElementById(`ch-inp-${roomId}`);
  const ch = (inp?.value || '').trim();
  if (!ch) return showToast('Vui lòng nhập @id_kenh trước!');
  roomCmd({ action: 'connect', channel: ch, showLive: false }, roomId);
  showToast(`Đang mở LIVE cho ${roomId}: ${ch}`);
}

function connectAllRoomsWithChannel() {
  if (!overview) return;
  let count = 0;
  for (const r of overview.rooms) {
    const inp = document.getElementById(`ch-inp-${r.roomId}`);
    const ch = (inp?.value || r.channel || '').trim();
    if (ch) {
      roomCmd({ action: 'connect', channel: ch, showLive: false }, r.roomId);
      count++;
    }
  }
  showToast(count > 0 ? `Đang mở đồng loạt ${count} phòng LIVE!` : 'Chưa có phòng nào nhập @id_kenh');
}

function setHideVideoAll(enabled) {
  roomCmd({ action: 'hide-video-all', enabled });
  showToast(enabled ? 'Đã tạm ẩn video cả 6 phòng để tiết kiệm CPU' : 'Đã bật lại video tất cả phòng');
}

async function addNewRoom() {
  const label = prompt('Tên phòng mới:', `Phòng ${(overview?.rooms?.length || 6) + 1}`);
  if (label === null) return;
  await fetch('/api/rooms', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ label })
  });
  showToast(`Đã thêm ${label}`);
}

async function renameRoom(roomId, oldLabel) {
  const label = prompt('Đổi tên phòng:', oldLabel);
  if (!label || label.trim() === oldLabel) return;
  await fetch(`/api/rooms/${encodeURIComponent(roomId)}/rename`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ label: label.trim() })
  });
}

async function loadCatalog() {
  catalog = await api('/api/catalog');
  renderSimGiftSelect();
  renderCatalog();
}

function renderAll() {
  if (!state) return;

  // Telemetry
  const r = state.room;
  document.getElementById('statMode').textContent = r.captureMode || 'Chưa kết nối';
  document.getElementById('pillConn').classList.toggle('live-ok', !!r.isConnected && r.healthStatus === 'healthy');
  document.getElementById('statViewers').textContent = `${fmtNum(r.viewerCount)} / ${fmtNum(r.wsFramesDecoded + r.httpFramesDecoded)}`;
  const actualXu = Math.max(Number(r.actualRoomDiamonds || 0), Number(r.totalDiamondsCaptured || 0));
  const actualEl = document.getElementById('statActualDiamonds');
  if (actualEl) actualEl.textContent = `${fmtNum(actualXu)} xu`;
  document.getElementById('statGifts').textContent = fmtNum(r.totalGiftsCaptured);
  document.getElementById('statDiamonds').textContent = `${fmtNum(r.totalGiftsCaptured)} quà / +${fmtNum(r.totalDiamondsCaptured)} xu`;
  const catEl = document.getElementById('statCatalog');
  if (catEl) catEl.textContent = fmtNum(state.catalogCount);

  // Health / Ultra-Light / Backup telemetry
  const healthEl = document.getElementById('statHealth');
  if (healthEl) {
    const hb = r.healthStatus === 'offline' ? 'Offline' : (r.healthStatus === 'login-required' ? 'Cần đăng nhập' : (r.lastPacketAt ? `${r.secondsSinceLastPacket}s` : '—'));
    const ul = r.ultraLightMode ? 'Tạm ẩn video' : 'Đang phát video';
    healthEl.textContent = `${hb} • ${ul}`;
    healthEl.style.color = (r.healthStatus === 'warning' || r.healthStatus === 'reconnecting')
      ? '#f87171'
      : (r.healthStatus === 'login-required' ? '#fbbf24' : (r.healthStatus === 'offline' || r.healthStatus === 'idle' ? '#94a3b8' : '#34d399'));
  }
  const bkEl = document.getElementById('statBackup');
  if (bkEl) {
    bkEl.textContent = r.backupConnected ? `● Đã kết nối (${fmtNum(r.backupEventsCaptured)})` : (r.backupStatus || 'Tắt');
    bkEl.style.color = r.backupConnected ? '#34d399' : '#94a3b8';
  }
  const bkBadge = document.getElementById('backupStatusBadge');
  if (bkBadge) bkBadge.textContent = r.backupStatus || 'Tắt';

  // Watchdog alarm banner + beep
  const alarmBanner = document.getElementById('alarmBanner');
  const alarmText = document.getElementById('alarmText');
  const isUnhealthy = r.healthStatus === 'warning' || r.healthStatus === 'reconnecting';
  if (alarmBanner) {
    alarmBanner.classList.toggle('show', isUnhealthy);
    if (isUnhealthy) {
      alarmText.textContent = r.healthStatus === 'reconnecting'
        ? `⚠ Mất tín hiệu phòng LIVE (${r.secondsSinceLastPacket}s) — Watchdog đang tự tải lại lần #${r.autoReconnectCount}...`
        : `⚠ CẢNH BÁO: Không nhận được gói tin từ TikTok LIVE trong ${r.secondsSinceLastPacket} giây!`;
      if (state.settings?.alarmSoundEnabled && Date.now() - lastAlarmBeepAt > 4500) {
        lastAlarmBeepAt = Date.now();
        playAlarmBeep();
      }
    }
  }

  if (state.catalogCount !== catalog.length) loadCatalog();

  // Overlay URLs (tagged with currentRoomId so all 6 rooms have independent OBS overlays)
  const base = r.serverBaseUrl || location.origin;
  const qRoom = `?room=${encodeURIComponent(currentRoomId)}`;
  document.getElementById('urlPkMulti').textContent = `${base}/overlay/pk-multi${qRoom}`;
  document.getElementById('urlPkBattle').textContent = `${base}/overlay/pk-battle${qRoom}`;
  document.getElementById('urlSticker').textContent = `${base}/overlay/sticker-dance${qRoom}`;
  document.getElementById('urlArena').textContent = `${base}/overlay/arena${qRoom}`;

  renderSimIdolSelect();
  renderGiftTable();
  renderTopFans();
  renderChats();
  renderIdols();
  renderPkBattle();
  renderStickers();
  renderArena();
  renderSettings();
}

function renderSimGiftSelect() {
  const sel = document.getElementById('simGift');
  if (!sel) return;
  const prev = sel.value;
  sel.innerHTML = catalog.slice(0, 80).map(g =>
    `<option value="${esc(g.name)}">${esc(g.name)} (${fmtNum(g.diamondCount)} xu)</option>`
  ).join('');
  if (prev) sel.value = prev;
}

function renderSimIdolSelect() {
  const sel = document.getElementById('simIdol');
  if (!sel || !state) return;
  const prev = sel.value;
  sel.innerHTML = `<option value="">Tự động theo luật gán</option>` +
    state.idols.map(i => `<option value="${esc(i.id)}">Gán thẳng: ${esc(i.name)}</option>`).join('');
  sel.value = prev;
}

async function sendSimGift() {
  const nickname = document.getElementById('simNick').value.trim() || 'Fan VIP';
  const giftName = document.getElementById('simGift').value || 'Rose';
  const count = Math.max(1, parseInt(document.getElementById('simCount').value, 10) || 1);
  const idolId = document.getElementById('simIdol').value || null;
  await api('/api/gifts/simulate', 'POST', { nickname, giftName, count, idolId });
}

async function quickSimBurst() {
  const names = ['Minh Anh', 'Tuấn Kiệt', 'Bảo Ngọc', 'Hoàng Nam', 'Khánh Linh'];
  const gifts = ['Rose', 'Finger Heart', 'Doughnut', 'Hand Hearts', 'Galaxy'];
  for (let i = 0; i < 5; i++) {
    const nick = names[Math.floor(Math.random() * names.length)];
    const gift = gifts[Math.floor(Math.random() * gifts.length)];
    const count = gift === 'Galaxy' ? 1 : (1 + Math.floor(Math.random() * 5));
    await api('/api/gifts/simulate', 'POST', { nickname: nick, giftName: gift, count });
  }
}

function renderGiftTable() {
  if (!state) return;
  const q = (document.getElementById('giftFilter')?.value || '').trim().toLowerCase();
  const tbody = document.getElementById('giftTableBody');
  const idols = state.idols || [];

  const filtered = (state.recentGifts || []).filter(g => {
    if (!q) return true;
    return (g.nickname || '').toLowerCase().includes(q) ||
           (g.giftName || '').toLowerCase().includes(q) ||
           (g.assignedIdolName || '').toLowerCase().includes(q);
  });

  if (filtered.length === 0) {
    tbody.innerHTML = `<tr><td colspan="8" style="text-align:center;color:var(--muted);padding:24px;">Chưa có quà nào. Nhập @id_kenh ở thanh trên để mở phòng LIVE hoặc bấm "Gửi quà test".</td></tr>`;
    return;
  }

  tbody.innerHTML = filtered.map(g => {
    const t = new Date(g.timestamp).toLocaleTimeString('vi-VN', { hour12: false });
    const badgeCls = g.source === 'ws-protobuf' ? 'badge-ws' : g.source === 'http-protobuf' ? 'badge-http' : g.source === 'dom' ? 'badge-dom' : g.source === 'backup-ws' ? 'badge-backup' : 'badge-sim';
    const badgeLbl = g.source === 'ws-protobuf' ? 'WS' : g.source === 'http-protobuf' ? 'HTTP' : g.source === 'dom' ? 'DOM' : g.source === 'backup-ws' ? 'BACKUP' : 'TEST';
    const iconHtml = g.giftIconUrl ? `<img class="gift-icon" src="${esc(g.giftIconUrl)}" />` : '';
    const idolOpts = `<option value="">-- Chưa gán --</option>` + idols.map(i =>
      `<option value="${esc(i.id)}" ${g.assignedIdolId === i.id ? 'selected' : ''}>${esc(i.name)}</option>`
    ).join('');

    return `<tr class="${g.isUndone ? 'undone' : ''}">
      <td class="num" style="color:var(--muted)">${t}</td>
      <td><span class="badge ${badgeCls}">${badgeLbl}</span></td>
      <td><strong>${esc(g.nickname)}</strong></td>
      <td><div class="gift-cell">${iconHtml}<span>${esc(g.giftName)}</span></div></td>
      <td class="num"><strong>x${g.countDelta}</strong></td>
      <td class="num" style="color:#fbbf24;font-weight:700">${fmtNum(g.totalDiamonds)}</td>
      <td>
        <select class="select" style="padding:3px 6px;font-size:12px;" ${g.isUndone ? 'disabled' : ''} onchange="reassignGift('${esc(g.id)}', this.value)">
          ${idolOpts}
        </select>
      </td>
      <td>
        ${g.isUndone ? '<span style="color:var(--muted);font-size:11px;">Đã hủy</span>' : `<button class="btn btn-danger btn-sm" onclick="undoGift('${esc(g.id)}')">Hoàn tác</button>`}
      </td>
    </tr>`;
  }).join('');
}

async function reassignGift(eventId, idolId) {
  if (!idolId) return;
  await api(`/api/gifts/${eventId}/reassign`, 'POST', { idolId });
  showToast('Đã chuyển chủ sở hữu quà & cập nhật điểm');
}

async function undoGift(eventId) {
  await api(`/api/gifts/${eventId}/undo`, 'POST');
  showToast('Đã hoàn tác điểm của món quà này');
}

function renderTopFans() {
  const el = document.getElementById('topFansList');
  const fans = state.topFans || [];
  if (fans.length === 0) {
    el.innerHTML = `<div style="color:var(--muted);font-size:12.5px;">Chưa có dữ liệu fan.</div>`;
    return;
  }
  el.innerHTML = fans.slice(0, 8).map((f, idx) => `
    <div style="display:flex;justify-content:space-between;align-items:center;padding:6px 9px;background:#0d1424;border-radius:7px;border:1px solid #1e293b;">
      <div><strong>#${idx + 1}</strong> ${esc(f.nickname)}</div>
      <div class="num" style="color:#fbbf24;font-weight:700">${fmtNum(f.totalDiamonds)} xu</div>
    </div>
  `).join('');
}

function renderChats() {
  const el = document.getElementById('chatFeed');
  const chats = state.recentChats || [];
  if (chats.length === 0) {
    el.innerHTML = `<div style="color:var(--muted);font-size:12.5px;">Chat sẽ hiện ở đây khi kết nối phòng TikTok LIVE.</div>`;
    return;
  }
  el.innerHTML = chats.map(c => `<div class="chat-line"><strong>${esc(c.nickname)}:</strong> ${esc(c.comment)}</div>`).join('');
}

// ===== TAB 2: PK MULTI-IDOL =====
function renderIdols() {
  const s = state.settings;
  const titleEl = document.getElementById('multiTitle');
  if (document.activeElement !== titleEl) titleEl.value = s.multiPkTitle || 'BXH IDOL LIVE';
  document.getElementById('lblMultiTimer').textContent = fmtTime(s.multiPkTimerSeconds);
  document.getElementById('btnMultiTimerToggle').textContent = s.multiPkTimerRunning ? '⏸ Tạm dừng' : '▶ Chạy giờ';

  const sorted = [...state.idols].sort((a, b) => b.score - a.score);
  const grid = document.getElementById('idolGrid');
  grid.innerHTML = sorted.map((idol, idx) => {
    const teamTag = idol.teamId === 'blue'
      ? `<span class="badge badge-http">Phe Xanh</span>`
      : `<span class="badge" style="background:rgba(244,63,94,0.2);color:#fb7185">Phe Đỏ</span>`;
    const giftTags = (idol.assignedGiftNames || []).map(g => `<span class="gift-tag">🎁 ${esc(g)}</span>`).join('') || `<span style="font-size:11px;color:var(--muted)">Chưa gán quà riêng</span>`;

    return `<div class="idol-card ${idol.isActiveCenter ? 'center-active' : ''}" style="border-left-color:${esc(idol.color)}">
      <div class="idol-top">
        <div>
          <span class="idol-rank">#${idx + 1}</span>
          <span class="idol-name">${esc(idol.name)}</span>
          ${teamTag}
        </div>
        <button class="btn btn-sm ${idol.isActiveCenter ? 'btn-amber' : ''}" onclick="setCenterIdol('${esc(idol.id)}')">
          ${idol.isActiveCenter ? '★ Đang đứng sàn' : 'Chọn đứng sàn'}
        </button>
      </div>
      <div class="row" style="justify-content:space-between;">
        <div class="idol-score num">${fmtNum(idol.score)} <span style="font-size:12px;color:var(--muted);font-weight:600">điểm</span></div>
        <div style="font-size:12px;color:var(--muted);text-align:right">
          <div class="num">${fmtNum(idol.totalDiamonds)} xu</div>
          <div class="num">${fmtNum(idol.giftCount)} quà</div>
        </div>
      </div>
      <div class="gift-tags">${giftTags}</div>
      <div class="row">
        <button class="btn btn-sm btn-green" onclick="adjIdol('${esc(idol.id)}', 10)">+10</button>
        <button class="btn btn-sm btn-green" onclick="adjIdol('${esc(idol.id)}', 100)">+100</button>
        <button class="btn btn-sm btn-danger" onclick="adjIdol('${esc(idol.id)}', -10)">-10</button>
        <button class="btn btn-sm" onclick="editIdolGifts('${esc(idol.id)}')">🎁 Sửa quà</button>
        <button class="btn btn-sm" onclick="toggleIdolTeam('${esc(idol.id)}')">Đổi phe</button>
        <button class="btn btn-sm btn-danger" onclick="deleteIdol('${esc(idol.id)}')">✕</button>
      </div>
    </div>`;
  }).join('');
}

async function addNewIdol() {
  const name = document.getElementById('newIdolName').value.trim();
  if (!name) return showToast('Vui lòng nhập tên Idol');
  const color = document.getElementById('newIdolColor').value;
  const teamId = document.getElementById('newIdolTeam').value;
  const giftsRaw = document.getElementById('newIdolGifts').value.trim();
  const assignedGiftNames = giftsRaw ? giftsRaw.split(',').map(s => s.trim()).filter(Boolean) : [];
  await api('/api/idols', 'POST', { name, color, teamId, assignedGiftNames });
  document.getElementById('newIdolName').value = '';
  document.getElementById('newIdolGifts').value = '';
  showToast(`Đã thêm Idol ${name}`);
}

async function setCenterIdol(id) { await api(`/api/idols/${id}/center`, 'POST'); }
async function adjIdol(id, delta) { await api(`/api/idols/${id}/adjust`, 'POST', { delta }); }

async function editIdolGifts(id) {
  const idol = state.idols.find(i => i.id === id);
  if (!idol) return;
  const val = prompt(`Nhập tên các quà đại diện cho ${idol.name} (cách nhau bằng dấu phẩy):`, (idol.assignedGiftNames || []).join(', '));
  if (val === null) return;
  idol.assignedGiftNames = val.split(',').map(s => s.trim()).filter(Boolean);
  await api('/api/idols', 'POST', idol);
  showToast('Đã cập nhật quà đại diện');
}

async function toggleIdolTeam(id) {
  const idol = state.idols.find(i => i.id === id);
  if (!idol) return;
  idol.teamId = idol.teamId === 'red' ? 'blue' : 'red';
  await api('/api/idols', 'POST', idol);
}

async function deleteIdol(id) {
  if (!confirm('Xóa Idol này khỏi danh sách?')) return;
  await api(`/api/idols/${id}`, 'DELETE');
}

async function setMultiTimer() {
  const mins = Math.max(1, parseInt(document.getElementById('multiTimerMin').value, 10) || 5);
  const s = { ...state.settings, multiPkTitle: document.getElementById('multiTitle').value.trim() || 'BXH IDOL LIVE', multiPkTimerSeconds: mins * 60, multiPkTimerRunning: false };
  await api('/api/settings', 'POST', s);
}

async function toggleMultiTimer() {
  const s = { ...state.settings, multiPkTitle: document.getElementById('multiTitle').value.trim() || 'BXH IDOL LIVE', multiPkTimerRunning: !state.settings.multiPkTimerRunning };
  await api('/api/settings', 'POST', s);
}

// ===== TAB 3: PK 2-TEAM BATTLE =====
function renderPkBattle() {
  const pk = state.pkBattle;
  const total = pk.redScore + pk.blueScore;
  const redPct = total > 0 ? Math.min(88, Math.max(12, (pk.redScore / total) * 100)) : 50;

  document.getElementById('pkRedLabel').textContent = `${pk.redName} (x${pk.multiplier})`;
  document.getElementById('pkRedLabel').style.color = pk.redColor;
  document.getElementById('pkBlueLabel').textContent = pk.blueName;
  document.getElementById('pkBlueLabel').style.color = pk.blueColor;
  document.getElementById('pkTimerDisplay').textContent = fmtTime(pk.timerSeconds);
  document.getElementById('btnPkTimerToggle').textContent = pk.timerRunning ? '⏸ Tạm dừng PK' : '▶ Bắt đầu PK';

  const barRed = document.getElementById('pkBarRed');
  const barBlue = document.getElementById('pkBarBlue');
  barRed.style.width = `${redPct}%`;
  barRed.style.background = pk.redColor;
  barRed.textContent = fmtNum(pk.redScore);
  barBlue.style.background = pk.blueColor;
  barBlue.textContent = fmtNum(pk.blueScore);

  const rn = document.getElementById('pkRedName');
  if (document.activeElement !== rn) rn.value = pk.redName;
  const bn = document.getElementById('pkBlueName');
  if (document.activeElement !== bn) bn.value = pk.blueName;
  const rt = document.getElementById('pkRoundTitle');
  if (document.activeElement !== rt) rt.value = pk.roundTitle;
}

async function setPkMult(m) { await api('/api/pk-battle', 'POST', { multiplier: m }); showToast(`Đã bật hệ số x${m}`); }
async function adjPk(side, delta) {
  await api('/api/pk-battle', 'POST', side === 'red' ? { redDelta: delta } : { blueDelta: delta });
}
async function savePkMeta() {
  await api('/api/pk-battle', 'POST', {
    roundTitle: document.getElementById('pkRoundTitle').value.trim(),
    redName: document.getElementById('pkRedName').value.trim(),
    blueName: document.getElementById('pkBlueName').value.trim(),
    redColor: document.getElementById('pkRedColor').value,
    blueColor: document.getElementById('pkBlueColor').value
  });
  showToast('Đã lưu cài đặt PK 2 phe');
}
async function setPkTimer() {
  const sec = Math.max(10, parseInt(document.getElementById('pkTimerInput').value, 10) || 300);
  await api('/api/pk-battle', 'POST', { timerSeconds: sec, timerRunning: false });
}
async function togglePkTimer() {
  await api('/api/pk-battle', 'POST', { timerRunning: !state.pkBattle.timerRunning });
}

// ===== TAB 4: STICKER DANCE =====
function renderStickers() {
  const qEl = document.getElementById('stickerQueueList');
  const queue = state.stickerQueue || [];
  if (queue.length === 0) {
    qEl.innerHTML = `<div style="color:var(--muted);padding:16px;text-align:center;">Hàng chờ đang trống. Quà khớp luật sẽ tự động xếp hàng tại đây.</div>`;
  } else {
    qEl.innerHTML = queue.map(q => `
      <div class="queue-item ${esc(q.status)}">
        <div>
          <div style="font-weight:700;font-size:14px;">${esc(q.icon)} ${esc(q.stickerLabel)} <span style="color:#fbbf24">x${q.count}</span></div>
          <div style="font-size:12px;color:var(--muted)">Fan: <strong>${esc(q.fanName)}</strong> • Quà: ${esc(q.giftName)} • Idol: ${esc(q.idolName)}</div>
        </div>
        <div class="row">
          ${q.status !== 'dancing' && q.status !== 'done' ? `<button class="btn btn-green btn-sm" onclick="stkAction('${esc(q.id)}','dancing')">▶ Đang nhảy</button>` : ''}
          ${q.status !== 'done' ? `<button class="btn btn-blue btn-sm" onclick="stkAction('${esc(q.id)}','done')">✓ Xong</button>` : ''}
          <button class="btn btn-sm" onclick="stkAction('${esc(q.id)}','top')">⬆</button>
          <button class="btn btn-danger btn-sm" onclick="stkAction('${esc(q.id)}','delete')">✕</button>
        </div>
      </div>
    `).join('');
  }

  const rEl = document.getElementById('stickerRulesList');
  rEl.innerHTML = (state.stickerRules || []).map(r => `
    <div class="queue-item">
      <div>
        <strong>${esc(r.icon)} ${esc(r.label)}</strong>
        <div style="font-size:12px;color:var(--muted)">
          ${r.giftName ? `Quà: <strong>${esc(r.giftName)}</strong>` : `Mốc tối thiểu: <strong>${fmtNum(r.minDiamonds)} xu</strong>`}
        </div>
      </div>
      <button class="btn btn-danger btn-sm" onclick="delStickerRule('${esc(r.id)}')">Xóa</button>
    </div>
  `).join('');
}

async function stkAction(id, action) { await api(`/api/stickers/queue/${id}/${action}`, 'POST'); }
async function addManualSticker() {
  const label = document.getElementById('manStkLabel').value.trim();
  if (!label) return;
  await api('/api/stickers/queue/manual', 'POST', {
    icon: document.getElementById('manStkIcon').value.trim() || '💃',
    label,
    fanName: document.getElementById('manStkFan').value.trim() || 'Operator',
    count: parseInt(document.getElementById('manStkCount').value, 10) || 1
  });
  document.getElementById('manStkLabel').value = '';
}
async function addStickerRule() {
  const label = document.getElementById('ruleLabel').value.trim();
  if (!label) return showToast('Nhập tên bài nhảy / sticker');
  await api('/api/stickers/rules', 'POST', {
    icon: document.getElementById('ruleIcon').value.trim() || '🎵',
    label,
    giftName: document.getElementById('ruleGiftName').value.trim(),
    minDiamonds: parseInt(document.getElementById('ruleMinDiam').value, 10) || 0
  });
  document.getElementById('ruleLabel').value = '';
  document.getElementById('ruleGiftName').value = '';
  showToast('Đã thêm luật Nhảy Sticker');
}
async function delStickerRule(id) { await api(`/api/stickers/rules/${id}`, 'DELETE'); }

// ===== TAB 5: ARENA (ĐẤU LÔI ĐÀI) =====
function renderArena() {
  const ar = state.arena;
  const idols = state.idols || [];
  const opts = idols.map(i => `<option value="${esc(i.id)}">${esc(i.name)}</option>`).join('');

  const defSel = document.getElementById('arenaDefenderSelect');
  const chSel = document.getElementById('arenaChallengerSelect');
  defSel.innerHTML = opts;
  chSel.innerHTML = opts;
  if (ar.defenderIdolId) defSel.value = ar.defenderIdolId;
  if (ar.challengerIdolId) chSel.value = ar.challengerIdolId;

  document.getElementById('arenaStreak').textContent = ar.defenderStreak;
  document.getElementById('arenaDefenderScore').textContent = fmtNum(ar.defenderScore);
  document.getElementById('arenaChallengerScore').textContent = fmtNum(ar.challengerScore);
  document.getElementById('arenaTimerDisplay').textContent = fmtTime(ar.timerSeconds);
  document.getElementById('btnArenaTimer').textContent = ar.timerRunning ? '⏸ Tạm dừng' : '▶ Chạy giờ';
  document.getElementById('chkAutoTakeover').checked = !!ar.autoTakeover;

  const banner = document.getElementById('arenaBanner');
  if (ar.lastEventBanner) {
    banner.style.display = 'block';
    banner.textContent = ar.lastEventBanner;
  } else {
    banner.style.display = 'none';
  }
}

async function saveArenaConfig() {
  await api('/api/arena', 'POST', {
    defenderIdolId: document.getElementById('arenaDefenderSelect').value,
    challengerIdolId: document.getElementById('arenaChallengerSelect').value,
    autoTakeover: document.getElementById('chkAutoTakeover').checked
  });
}
async function adjArena(side, delta) {
  await api('/api/arena', 'POST', side === 'defender' ? { defenderDelta: delta } : { challengerDelta: delta });
}
async function arenaAction(payload) { await api('/api/arena', 'POST', payload); }
async function toggleArenaTimer() {
  await api('/api/arena', 'POST', { timerRunning: !state.arena.timerRunning });
}

// ===== TAB 6: CATALOG & SETTINGS =====
function renderSettings() {
  const s = state.settings;
  const pts = document.getElementById('cfgPtsPerDiam');
  if (document.activeElement !== pts) pts.value = s.pointsPerDiamond;
  document.getElementById('cfgFallbackCenter').checked = !!s.fallbackToActiveCenterIdol;

  const ul = document.getElementById('cfgUltraLight');
  if (ul) ul.checked = !!s.ultraLightMode;
  const ar = document.getElementById('cfgAutoReconnect');
  if (ar) ar.checked = !!s.autoReconnectEnabled;
  const al = document.getElementById('cfgAlarmSound');
  if (al) al.checked = !!s.alarmSoundEnabled;
  const wd = document.getElementById('cfgWatchdogSec');
  if (wd && document.activeElement !== wd) wd.value = s.watchdogTimeoutSeconds || 60;
  const bu = document.getElementById('cfgBackupWsUrl');
  if (bu && document.activeElement !== bu) bu.value = s.backupWsUrl || 'ws://localhost:21213/';
  const ba = document.getElementById('cfgBackupAuto');
  if (ba) ba.checked = !!s.backupWsAutoConnect;
  const px = document.getElementById('cfgProxyUrl');
  if (px && document.activeElement !== px) px.value = s.proxyUrl || '';
}

async function saveSettings() {
  const ultraLightMode = document.getElementById('cfgUltraLight')?.checked ?? false;
  const s = {
    ...state.settings,
    pointsPerDiamond: parseFloat(document.getElementById('cfgPtsPerDiam').value) || 1,
    fallbackToActiveCenterIdol: document.getElementById('cfgFallbackCenter').checked,
    ultraLightMode,
    autoReconnectEnabled: document.getElementById('cfgAutoReconnect')?.checked ?? false,
    alarmSoundEnabled: document.getElementById('cfgAlarmSound')?.checked ?? true,
    watchdogTimeoutSeconds: Math.max(45, parseInt(document.getElementById('cfgWatchdogSec')?.value, 10) || 60),
    backupWsUrl: document.getElementById('cfgBackupWsUrl')?.value.trim() || 'ws://localhost:21213/',
    backupWsAutoConnect: document.getElementById('cfgBackupAuto')?.checked ?? false,
    proxyUrl: document.getElementById('cfgProxyUrl')?.value.trim() || ''
  };
  await api('/api/settings', 'POST', s);
  roomCmd({ action: 'set-ultralight', enabled: ultraLightMode });
  showToast('Đã lưu cài đặt hệ thống & chống treo');
}

async function saveProxyForRoom() {
  await saveSettings();
  roomCmd({ action: 'apply-proxy' });
  showToast('Đã áp dụng Proxy riêng cho phòng này — bấm Mở LIVE lại để chạy qua Proxy mới!');
}

async function connectBackupWs() {
  const url = document.getElementById('cfgBackupWsUrl')?.value.trim();
  if (!url) return showToast('Vui lòng nhập địa chỉ WebSocket (VD: ws://localhost:21213/)');
  await saveSettings();
  roomCmd({ action: 'backup-connect', url });
  showToast('Đang kết nối luồng dự phòng...');
}

function disconnectBackupWs() {
  roomCmd({ action: 'backup-disconnect' });
  showToast('Đã ngắt luồng dự phòng');
}

function renderCatalog() {
  const tbody = document.getElementById('catalogBody');
  if (!tbody) return;
  const q = (document.getElementById('catSearch')?.value || '').trim().toLowerCase();
  const idols = state?.idols || [];

  const list = catalog.filter(g => !q || g.name.toLowerCase().includes(q) || String(g.giftId).includes(q));
  tbody.innerHTML = list.slice(0, 150).map(g => {
    const icon = g.iconUrl ? `<img class="gift-icon" src="${esc(g.iconUrl)}" />` : '🎁';
    const opts = `<option value="">+ Gán cho Idol...</option>` + idols.map(i => `<option value="${esc(i.id)}">${esc(i.name)}</option>`).join('');
    return `<tr>
      <td><div class="gift-cell">${icon}<strong>${esc(g.name)}</strong></div></td>
      <td class="num" style="color:var(--muted)">${g.giftId}</td>
      <td class="num" style="color:#fbbf24;font-weight:700">${fmtNum(g.diamondCount)}</td>
      <td>
        <select class="select" style="padding:3px 6px;font-size:12px;" onchange="assignCatalogGiftToIdol(this, ${g.giftId}, '${esc(g.name)}')">
          ${opts}
        </select>
      </td>
    </tr>`;
  }).join('');
}

async function assignCatalogGiftToIdol(sel, giftId, giftName) {
  const idolId = sel.value;
  if (!idolId || !state) return;
  const idol = state.idols.find(i => i.id === idolId);
  if (!idol) return;
  if (!idol.assignedGiftIds.includes(giftId) && giftId > 0) idol.assignedGiftIds.push(giftId);
  if (!idol.assignedGiftNames.includes(giftName)) idol.assignedGiftNames.push(giftName);
  await api('/api/idols', 'POST', idol);
  sel.value = '';
  showToast(`Đã gán "${giftName}" cho ${idol.name}`);
}

// Boot
loadCatalog();
connectWs();
