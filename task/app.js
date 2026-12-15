import {
  TaskCloudStore,
  DEFAULT_PROJECTS,
  DEFAULT_SETTINGS,
  formatYmd,
  addDaysYmd
} from './cloud.js';

const STATUS_META = [
  { id: 'inbox', label: 'Hộp thư nháp' },
  { id: 'todo', label: 'Cần làm' },
  { id: 'doing', label: 'Đang làm' },
  { id: 'waiting', label: 'Đang chờ' },
  { id: 'done', label: 'Hoàn thành' }
];

const PRIORITY_LABELS = {
  urgent: 'Khẩn cấp',
  high: 'Cao',
  medium: 'Trung bình',
  low: 'Thấp'
};

const PRIORITY_RANK = { urgent: 0, high: 1, medium: 2, low: 3 };

const DURATION_LABELS = {
  '5m': '≤ 5p',
  '15m': '15p',
  '30m': '30p',
  '60m': '1h+'
};

const RECURRENCE_LABELS = {
  none: 'Không lặp',
  daily: 'Hằng ngày',
  weekdays: 'T2–T6',
  weekly: 'Hằng tuần',
  monthly: 'Hằng tháng'
};

/* ==========================================================================
   State
   ========================================================================== */
const store = new TaskCloudStore();

const state = {
  tasks: [],
  projects: [...DEFAULT_PROJECTS],
  settings: { ...DEFAULT_SETTINGS },

  nav: 'today', // today | inbox | stale | quick5 | waiting | done | space:personal | space:company | project:<id>
  view: 'kanban', // kanban | list | calendar
  spaceFilter: 'all', // all | personal | company
  onlyQuick: false,
  onlyHigh: false,
  searchQuery: '',
  waitingTab: 'they_wait', // they_wait | i_wait

  calendarDate: new Date(new Date().getFullYear(), new Date().getMonth(), 1),
  selectedTaskId: null,
  inlineAddCol: null,
  dragTaskId: null,

  // 5-Minute Sweep timer state
  sweepSeconds: 300,
  sweepRunning: false,
  sweepInterval: null,
  sweepDoneCount: 0,

  // Active Reminder state
  firedReminders: new Set(),
  activeReminderTaskId: null,

  // Project modal editing state
  projectModalSpace: 'personal',
  projectModalEditId: null,
  projectModalColor: '#14b8a6'
};

/* ==========================================================================
   Utilities & Sound Engine
   ========================================================================== */
function esc(str) {
  return String(str ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

function uid(prefix = 't') {
  return `${prefix}_${Date.now().toString(36)}_${Math.random().toString(36).slice(2, 7)}`;
}

function getStaleDays(task) {
  if (!task || task.status === 'done') return 0;
  const ref = Number(task.lastTouchedAt || task.updatedAt || task.createdAt || Date.now());
  return Math.max(0, Math.floor((Date.now() - ref) / 86400000));
}

function isStale(task) {
  return task.status !== 'done' && getStaleDays(task) >= (state.settings.staleWarnDays || 2);
}

function isOverdue(task) {
  if (!task.dueDate || task.status === 'done') return false;
  return task.dueDate < formatYmd();
}

function isToday(task) {
  if (!task.dueDate) return false;
  return task.dueDate === formatYmd();
}

function formatDueLabel(dueDate, dueTime) {
  if (!dueDate) return '';
  const today = formatYmd();
  const tomorrow = addDaysYmd(1);
  const yesterday = addDaysYmd(-1);
  let label = dueDate;
  if (dueDate === today) label = 'Hôm nay';
  else if (dueDate === tomorrow) label = 'Ngày mai';
  else if (dueDate === yesterday) label = 'Hôm qua';
  else {
    const [, m, d] = dueDate.split('-');
    label = `${d}/${m}`;
  }
  return dueTime ? `${label} · ${dueTime}` : label;
}

function formatTimeShort(ts) {
  if (!ts) return '';
  const d = new Date(ts);
  const dd = String(d.getDate()).padStart(2, '0');
  const mm = String(d.getMonth() + 1).padStart(2, '0');
  const hh = String(d.getHours()).padStart(2, '0');
  const mi = String(d.getMinutes()).padStart(2, '0');
  return `${dd}/${mm} ${hh}:${mi}`;
}

function nextRecurringDate(currentYmd, recurrence) {
  const base = currentYmd ? new Date(`${currentYmd}T09:00:00`) : new Date();
  if (recurrence === 'daily') {
    base.setDate(base.getDate() + 1);
  } else if (recurrence === 'weekdays') {
    do {
      base.setDate(base.getDate() + 1);
    } while (base.getDay() === 0 || base.getDay() === 6);
  } else if (recurrence === 'weekly') {
    base.setDate(base.getDate() + 7);
  } else if (recurrence === 'monthly') {
    base.setMonth(base.getMonth() + 1);
  }
  return formatYmd(base);
}

function playSound(type = 'check') {
  if (!state.settings.soundEnabled) return;
  try {
    const AudioCtx = window.AudioContext || window.webkitAudioContext;
    if (!AudioCtx) return;
    const ctx = new AudioCtx();
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    osc.connect(gain);
    gain.connect(ctx.destination);

    const now = ctx.currentTime;
    if (type === 'check') {
      osc.type = 'sine';
      osc.frequency.setValueAtTime(520, now);
      osc.frequency.exponentialRampToValueAtTime(840, now + 0.08);
      gain.gain.setValueAtTime(0.08, now);
      gain.gain.exponentialRampToValueAtTime(0.001, now + 0.14);
      osc.start(now);
      osc.stop(now + 0.15);
    } else if (type === 'reminder' || type === 'sweepDone') {
      osc.type = 'triangle';
      osc.frequency.setValueAtTime(660, now);
      osc.frequency.setValueAtTime(880, now + 0.12);
      gain.gain.setValueAtTime(0.09, now);
      gain.gain.exponentialRampToValueAtTime(0.001, now + 0.36);
      osc.start(now);
      osc.stop(now + 0.38);
    }
    setTimeout(() => ctx.close().catch(() => {}), 500);
  } catch (_) {}
}

function spawnSparks(anchorEl) {
  if (!anchorEl) return;
  const rect = anchorEl.getBoundingClientRect();
  const cx = rect.left + rect.width / 2;
  const cy = rect.top + rect.height / 2;
  const colors = ['#4cc38a', '#eab308', '#5e6ad2', '#14b8a6'];

  for (let i = 0; i < 8; i++) {
    const p = document.createElement('span');
    p.className = 'spark-particle';
    const angle = (Math.PI * 2 * i) / 8 + (Math.random() * 0.3);
    const dist = 16 + Math.random() * 18;
    p.style.left = `${cx}px`;
    p.style.top = `${cy}px`;
    p.style.background = colors[i % colors.length];
    p.style.setProperty('--dx', `${Math.cos(angle) * dist}px`);
    p.style.setProperty('--dy', `${Math.sin(angle) * dist}px`);
    document.body.appendChild(p);
    setTimeout(() => p.remove(), 550);
  }
}

function showToast(message, { undoFn = null, duration = 3400 } = {}) {
  const stack = document.getElementById('toast-stack');
  if (!stack) return;
  const el = document.createElement('div');
  el.className = 'toast';
  el.innerHTML = `<span>${esc(message)}</span>`;
  if (undoFn) {
    const btn = document.createElement('button');
    btn.className = 'toast-undo';
    btn.textContent = 'Hoàn tác';
    btn.addEventListener('click', () => {
      undoFn();
      el.remove();
    });
    el.appendChild(btn);
  }
  stack.appendChild(el);
  setTimeout(() => {
    el.style.opacity = '0';
    el.style.transform = 'translateY(6px)';
    el.style.transition = 'opacity 180ms, transform 180ms';
    setTimeout(() => el.remove(), 200);
  }, duration);
}

/* ==========================================================================
   Smart Vietnamese Quick-Capture Parser
   ========================================================================== */
function parseQuickInput(raw) {
  let text = String(raw || '').trim();
  const parsed = {
    title: text,
    duration: null,
    priority: null,
    dueDate: null,
    person: null,
    space: null
  };

  // Duration: #5p, 5p, 5 phút, 15p, 30p, 1h
  if (/(^|\s)#?5\s?(p|phút|phut|m)\b/i.test(text)) {
    parsed.duration = '5m';
    text = text.replace(/(^|\s)#?5\s?(p|phút|phut|m)\b/gi, ' ');
  } else if (/(^|\s)#?15\s?(p|phút|phut|m)\b/i.test(text)) {
    parsed.duration = '15m';
    text = text.replace(/(^|\s)#?15\s?(p|phút|phut|m)\b/gi, ' ');
  } else if (/(^|\s)#?30\s?(p|phút|phut|m)\b/i.test(text)) {
    parsed.duration = '30m';
    text = text.replace(/(^|\s)#?30\s?(p|phút|phut|m)\b/gi, ' ');
  } else if (/(^|\s)#?(1h|60p|1\s?giờ)\b/i.test(text)) {
    parsed.duration = '60m';
    text = text.replace(/(^|\s)#?(1h|60p|1\s?giờ)\b/gi, ' ');
  }

  // Priority: !gap / !khancap / !cao / !1
  if (/(^|\s)!(gấp|gap|khẩn|khan|1)\b/i.test(text)) {
    parsed.priority = 'urgent';
    text = text.replace(/(^|\s)!(gấp|gap|khẩn|khan|1)\b/gi, ' ');
  } else if (/(^|\s)!(cao|high|2)\b/i.test(text)) {
    parsed.priority = 'high';
    text = text.replace(/(^|\s)!(cao|high|2)\b/gi, ' ');
  }

  // Space shortcuts: #canhan / #congty
  if (/(^|\s)#(canhan|cánhân|cn)\b/i.test(text)) {
    parsed.space = 'personal';
    text = text.replace(/(^|\s)#(canhan|cánhân|cn)\b/gi, ' ');
  } else if (/(^|\s)#(congty|côngty|cty)\b/i.test(text)) {
    parsed.space = 'company';
    text = text.replace(/(^|\s)#(congty|côngty|cty)\b/gi, ' ');
  }

  // Date: hôm nay / homnay / ngày mai / ngaymai
  if (/(^|\s)(hôm nay|homnay|today)\b/i.test(text)) {
    parsed.dueDate = formatYmd();
    text = text.replace(/(^|\s)(hôm nay|homnay|today)\b/gi, ' ');
  } else if (/(^|\s)(ngày mai|ngaymai|mai|tomorrow)\b/i.test(text)) {
    parsed.dueDate = addDaysYmd(1);
    text = text.replace(/(^|\s)(ngày mai|ngaymai|mai|tomorrow)\b/gi, ' ');
  }

  // Person: @Name (supports Vietnamese letters + underscore for multi-word e.g. @Chị_Lan or @Hùng)
  // Keep readable name in the task title so sentences like "Gửi báo giá cho @Khách_Minh" stay natural!
  const personMatch = text.match(/@([\p{L}\p{N}_-]+)/u);
  if (personMatch) {
    parsed.person = personMatch[1].replace(/_/g, ' ');
    text = text.replace(personMatch[0], parsed.person);
  }

  parsed.title = text.replace(/\s+/g, ' ').trim();
  return parsed;
}

/* ==========================================================================
   Task Mutations
   ========================================================================== */
function createTask(payload) {
  const now = Date.now();
  const space = payload.space || getDefaultSpaceForCurrentNav();
  const defaultProj = state.projects.find((p) => p.space === space)?.id || '';
  const task = {
    id: uid('t'),
    title: String(payload.title || '').trim(),
    space,
    projectId: payload.projectId || defaultProj,
    status: payload.status || (state.nav === 'inbox' ? 'inbox' : 'todo'),
    priority: payload.priority || 'medium',
    duration: payload.duration || '15m',
    dueDate: payload.dueDate || '',
    dueTime: payload.dueTime || '',
    recurrence: payload.recurrence || 'none',
    person: String(payload.person || '').trim(),
    waitDirection: payload.waitDirection || 'they_wait',
    notes: String(payload.notes || ''),
    subtasks: Array.isArray(payload.subtasks) ? payload.subtasks : [],
    tags: Array.isArray(payload.tags) ? payload.tags : [],
    createdAt: now,
    updatedAt: now,
    lastTouchedAt: now,
    completedAt: null,
    order: 0,
    activity: [{ at: now, text: 'Tạo việc mới' }]
  };

  if (!task.title) return null;
  state.tasks = [task, ...state.tasks];
  store.saveTask(task);
  renderAll();
  return task;
}

function updateTask(id, patch, { logText = '', touch = true } = {}) {
  const idx = state.tasks.findIndex((t) => t.id === id);
  if (idx < 0) return null;
  const now = Date.now();
  const prev = state.tasks[idx];
  const activity = Array.isArray(prev.activity) ? [...prev.activity] : [];
  if (logText) {
    activity.unshift({ at: now, text: logText });
    if (activity.length > 25) activity.length = 25;
  }

  const next = {
    ...prev,
    ...patch,
    updatedAt: now,
    lastTouchedAt: touch ? now : (prev.lastTouchedAt || now),
    activity
  };

  state.tasks[idx] = next;
  store.saveTask(next);
  renderAll();
  if (state.selectedTaskId === id) {
    populateDrawer(next);
  }
  return next;
}

function toggleTaskComplete(id, anchorEl = null) {
  const task = state.tasks.find((t) => t.id === id);
  if (!task) return;
  const markingDone = task.status !== 'done';
  const prevSnapshot = { ...task };

  if (markingDone) {
    playSound('check');
    spawnSparks(anchorEl);
    updateTask(
      id,
      { status: 'done', completedAt: Date.now() },
      { logText: 'Đánh dấu hoàn thành' }
    );

    if (state.nav === 'quick5' && task.duration === '5m') {
      state.sweepDoneCount += 1;
    }

    // Handle recurring tasks automatically
    if (task.recurrence && task.recurrence !== 'none') {
      const nextDate = nextRecurringDate(task.dueDate || formatYmd(), task.recurrence);
      const nextTask = createTask({
        ...task,
        status: 'todo',
        dueDate: nextDate,
        subtasks: (task.subtasks || []).map((s) => ({ ...s, id: uid('st'), done: false })),
        completedAt: null
      });
      if (nextTask) {
        showToast(`Đã xong! Tự tạo lịch lặp tiếp theo (${formatDueLabel(nextDate, task.dueTime)})`);
      }
    } else {
      showToast(`Đã hoàn thành: ${task.title}`, {
        undoFn: () => {
          updateTask(id, { status: prevSnapshot.status, completedAt: null }, { logText: 'Khôi phục lại chưa xong' });
        }
      });
    }
  } else {
    updateTask(id, { status: 'todo', completedAt: null }, { logText: 'Mở lại công việc' });
    showToast('Đã mở lại công việc');
  }
}

function deleteTaskById(id) {
  const task = state.tasks.find((t) => t.id === id);
  if (!task) return;
  const backup = { ...task };
  state.tasks = state.tasks.filter((t) => t.id !== id);
  store.deleteTask(id);
  if (state.selectedTaskId === id) closeDrawer();
  renderAll();
  showToast(`Đã xóa: ${backup.title}`, {
    undoFn: () => {
      state.tasks = [backup, ...state.tasks];
      store.saveTask(backup);
      renderAll();
    }
  });
}

function getDefaultSpaceForCurrentNav() {
  if (state.nav === 'space:personal') return 'personal';
  if (state.nav === 'space:company') return 'company';
  if (state.nav.startsWith('project:')) {
    const pid = state.nav.slice(8);
    const p = state.projects.find((x) => x.id === pid);
    if (p) return p.space;
  }
  if (state.spaceFilter !== 'all') return state.spaceFilter;
  return 'company';
}

/* ==========================================================================
   Filtering & Sorting
   ========================================================================== */
function getBaseNavTasks() {
  const todayStr = formatYmd();
  const active = state.tasks.filter((t) => t.status !== 'done');

  if (state.nav === 'today') {
    return state.tasks.filter((t) => {
      if (t.status === 'done') {
        return t.completedAt && formatYmd(new Date(t.completedAt)) === todayStr;
      }
      return (t.dueDate && t.dueDate <= todayStr) || t.status === 'doing';
    });
  }
  if (state.nav === 'inbox') {
    return active.filter((t) => t.status === 'inbox');
  }
  if (state.nav === 'stale') {
    return active.filter((t) => isStale(t)).sort((a, b) => getStaleDays(b) - getStaleDays(a));
  }
  if (state.nav === 'quick5') {
    return active.filter((t) => t.duration === '5m');
  }
  if (state.nav === 'waiting') {
    return active.filter((t) => (t.person && t.person.trim()) || t.status === 'waiting');
  }
  if (state.nav === 'done') {
    return state.tasks
      .filter((t) => t.status === 'done')
      .sort((a, b) => (b.completedAt || b.updatedAt || 0) - (a.completedAt || a.updatedAt || 0));
  }
  if (state.nav === 'space:personal') {
    return state.tasks.filter((t) => t.space === 'personal');
  }
  if (state.nav === 'space:company') {
    return state.tasks.filter((t) => t.space === 'company');
  }
  if (state.nav.startsWith('project:')) {
    const pid = state.nav.slice(8);
    return state.tasks.filter((t) => t.projectId === pid);
  }
  return state.tasks;
}

function getFilteredTasks() {
  let list = getBaseNavTasks();

  const isSpaceNav = state.nav.startsWith('space:') || state.nav.startsWith('project:');
  if (!isSpaceNav && state.spaceFilter !== 'all') {
    list = list.filter((t) => t.space === state.spaceFilter);
  }
  if (state.onlyQuick) {
    list = list.filter((t) => t.duration === '5m');
  }
  if (state.onlyHigh) {
    list = list.filter((t) => t.priority === 'urgent' || t.priority === 'high');
  }
  if (state.searchQuery.trim()) {
    const q = state.searchQuery.trim().toLowerCase();
    list = list.filter((t) =>
      (t.title || '').toLowerCase().includes(q) ||
      (t.person || '').toLowerCase().includes(q) ||
      (t.notes || '').toLowerCase().includes(q)
    );
  }

  // Stable smart sort: overdue first, then priority, then stalest
  return [...list].sort((a, b) => {
    if (a.status === 'done' && b.status !== 'done') return 1;
    if (a.status !== 'done' && b.status === 'done') return -1;
    const ovA = isOverdue(a) ? 0 : 1;
    const ovB = isOverdue(b) ? 0 : 1;
    if (ovA !== ovB) return ovA - ovB;
    const prA = PRIORITY_RANK[a.priority] ?? 2;
    const prB = PRIORITY_RANK[b.priority] ?? 2;
    if (prA !== prB) return prA - prB;
    return (b.updatedAt || 0) - (a.updatedAt || 0);
  });
}

/* ==========================================================================
   Rendering: Sidebar & Topbar
   ========================================================================== */
function renderSidebar() {
  const active = state.tasks.filter((t) => t.status !== 'done');
  const todayStr = formatYmd();

  const todayCount = active.filter((t) => (t.dueDate && t.dueDate <= todayStr) || t.status === 'doing').length;
  const inboxCount = active.filter((t) => t.status === 'inbox').length;
  const staleCount = active.filter((t) => isStale(t)).length;
  const quick5Count = active.filter((t) => t.duration === '5m').length;
  const waitingCount = active.filter((t) => (t.person && t.person.trim()) || t.status === 'waiting').length;
  const doneCount = state.tasks.filter((t) => t.status === 'done').length;

  document.getElementById('badge-today').textContent = todayCount;
  document.getElementById('badge-inbox').textContent = inboxCount;
  document.getElementById('badge-stale').textContent = staleCount;
  document.getElementById('badge-quick5').textContent = quick5Count;
  document.getElementById('badge-waiting').textContent = waitingCount;
  document.getElementById('badge-done').textContent = doneCount;

  // Render Personal Menu
  const personalCount = active.filter((t) => t.space === 'personal').length;
  const pProjects = state.projects.filter((p) => p.space === 'personal');
  const pEl = document.getElementById('nav-personal-list');
  pEl.innerHTML = `
    <button class="nav-item ${state.nav === 'space:personal' ? 'active' : ''}" data-nav="space:personal">
      <span class="nav-left"><i data-lucide="user"></i><span class="nav-title">Tất cả Cá nhân</span></span>
      <span class="nav-badge">${personalCount}</span>
    </button>
    ${pProjects.map((p) => renderProjectNavItem(p, active)).join('')}
  `;

  // Render Company Menu
  const companyCount = active.filter((t) => t.space === 'company').length;
  const cProjects = state.projects.filter((p) => p.space === 'company');
  const cEl = document.getElementById('nav-company-list');
  cEl.innerHTML = `
    <button class="nav-item ${state.nav === 'space:company' ? 'active' : ''}" data-nav="space:company">
      <span class="nav-left"><i data-lucide="briefcase"></i><span class="nav-title">Tất cả Công ty</span></span>
      <span class="nav-badge">${companyCount}</span>
    </button>
    ${cProjects.map((p) => renderProjectNavItem(p, active)).join('')}
  `;

  // Sync active highlight on static radar & footer items
  document.querySelectorAll('[data-nav]').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.nav === state.nav);
  });
  document.querySelectorAll('[data-mob-nav]').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.mobNav === state.nav);
  });
}

function renderProjectNavItem(proj, activeTasks) {
  const count = activeTasks.filter((t) => t.projectId === proj.id).length;
  const isActive = state.nav === `project:${proj.id}`;
  return `
    <div class="nav-item ${isActive ? 'active' : ''}" data-nav="project:${esc(proj.id)}" role="button" tabindex="0">
      <span class="nav-left">
        <span class="nav-project-dot" style="background:${esc(proj.color)}"></span>
        <span class="nav-title">${esc(proj.name)}</span>
      </span>
      <span class="nav-badge hide-on-hover">${count}</span>
      <span class="nav-item-actions">
        <button type="button" class="mini-icon-btn" data-edit-project="${esc(proj.id)}" title="Đổi tên danh mục"><i data-lucide="pencil"></i></button>
        <button type="button" class="mini-icon-btn" data-del-project="${esc(proj.id)}" title="Xóa danh mục"><i data-lucide="trash-2"></i></button>
      </span>
    </div>
  `;
}

function renderTopbar(filtered) {
  const titleEl = document.getElementById('page-title');
  const chipEl = document.getElementById('page-space-chip');
  const countEl = document.getElementById('page-count');

  let title = 'Hôm nay';
  let spaceMode = 'all';

  if (state.nav === 'today') title = 'Hôm nay';
  else if (state.nav === 'inbox') title = 'Hộp thư nháp';
  else if (state.nav === 'stale') title = 'Radar việc bị bỏ quên';
  else if (state.nav === 'quick5') title = 'Dọn nhanh ≤ 5 phút';
  else if (state.nav === 'waiting') title = 'Ai đang chờ';
  else if (state.nav === 'done') title = 'Đã hoàn thành';
  else if (state.nav === 'space:personal') {
    title = 'Không gian Cá nhân';
    spaceMode = 'personal';
  } else if (state.nav === 'space:company') {
    title = 'Không gian Công ty';
    spaceMode = 'company';
  } else if (state.nav.startsWith('project:')) {
    const p = state.projects.find((x) => x.id === state.nav.slice(8));
    title = p ? p.name : 'Danh mục';
    spaceMode = p ? p.space : 'all';
  }

  document.documentElement.setAttribute('data-space', spaceMode);
  titleEl.textContent = title;
  countEl.textContent = filtered.length;

  if (spaceMode === 'personal' || spaceMode === 'company') {
    chipEl.style.display = 'inline-flex';
    chipEl.className = `space-chip ${spaceMode}`;
    chipEl.textContent = spaceMode === 'personal' ? 'Cá nhân' : 'Công ty';
  } else {
    chipEl.style.display = 'none';
  }

  // Toggle view switcher highlight
  document.querySelectorAll('.view-tab').forEach((tab) => {
    tab.classList.toggle('active', tab.dataset.view === state.view);
  });

  // Hide space filter pills when inside a specific space/project
  const isSpaceLocked = state.nav.startsWith('space:') || state.nav.startsWith('project:');
  document.querySelectorAll('[data-space-filter]').forEach((btn) => {
    btn.style.display = isSpaceLocked ? 'none' : 'inline-flex';
    btn.classList.toggle('active', btn.dataset.spaceFilter === state.spaceFilter);
  });

  document.getElementById('btn-filter-quick').classList.toggle('active', state.onlyQuick);
  document.getElementById('btn-filter-priority').classList.toggle('active', state.onlyHigh);
}

/* ==========================================================================
   Rendering: Task Chips & Cards & Rows
   ========================================================================== */
function renderMetaChips(task, { showSpace = true } = {}) {
  const chips = [];
  const staleDays = getStaleDays(task);

  if (showSpace) {
    const dotClass = task.space === 'personal' ? 'personal' : 'company';
    const proj = state.projects.find((p) => p.id === task.projectId);
    chips.push(
      `<span class="chip"><span class="space-dot ${dotClass}"></span>${esc(proj ? proj.name : (task.space === 'personal' ? 'Cá nhân' : 'Công ty'))}</span>`
    );
  }

  if (task.duration === '5m') {
    chips.push(`<span class="chip quick mono"><i data-lucide="zap"></i>≤ 5p</span>`);
  } else if (task.duration) {
    chips.push(`<span class="chip mono">${esc(DURATION_LABELS[task.duration] || task.duration)}</span>`);
  }

  if (task.dueDate) {
    const cls = isOverdue(task) ? 'overdue' : (isToday(task) ? 'today' : '');
    chips.push(`<span class="chip mono ${cls}"><i data-lucide="calendar"></i>${esc(formatDueLabel(task.dueDate, task.dueTime))}</span>`);
  }

  if (task.person && task.person.trim()) {
    const isThey = task.waitDirection !== 'i_wait';
    const pCls = isThey ? 'person-they' : 'person-me';
    const prefix = isThey ? 'Chờ mình:' : 'Đang chờ:';
    chips.push(`<span class="chip ${pCls}"><i data-lucide="user"></i>${prefix} ${esc(task.person)}</span>`);
  }

  if (task.recurrence && task.recurrence !== 'none') {
    chips.push(`<span class="chip"><i data-lucide="repeat"></i>${esc(RECURRENCE_LABELS[task.recurrence] || task.recurrence)}</span>`);
  }

  if (Array.isArray(task.subtasks) && task.subtasks.length > 0) {
    const doneSub = task.subtasks.filter((s) => s.done).length;
    chips.push(`<span class="chip mono"><i data-lucide="check-square"></i>${doneSub}/${task.subtasks.length}</span>`);
  }

  if (task.status !== 'done' && staleDays >= (state.settings.staleWarnDays || 2)) {
    const sCls = staleDays >= (state.settings.staleCritDays || 4) ? 'stale-crit' : 'stale-warn';
    chips.push(`<span class="chip mono ${sCls}"><i data-lucide="clock-alert"></i>${staleDays} ngày yên ắng</span>`);
  }

  return chips.join('');
}

function renderTaskCard(task, idx = 0) {
  const isDone = task.status === 'done';
  const isSelected = state.selectedTaskId === task.id;
  const delay = Math.min(idx, 7) * 28;
  return `
    <article
      class="task-card ${isDone ? 'is-done' : ''} ${isSelected ? 'selected' : ''}"
      draggable="true"
      data-task-id="${esc(task.id)}"
      style="animation-delay:${delay}ms"
    >
      <div class="task-card-top">
        <button type="button" class="task-check ${isDone ? 'checked' : ''}" data-toggle-done="${esc(task.id)}" aria-label="Đánh dấu hoàn thành">
          <i data-lucide="check"></i>
        </button>
        <div class="task-card-title">${esc(task.title)}</div>
        <span class="priority-dot ${esc(task.priority || 'medium')}" title="Ưu tiên: ${esc(PRIORITY_LABELS[task.priority] || 'Trung bình')}"></span>
      </div>
      <div class="task-card-meta">
        ${renderMetaChips(task, { showSpace: !state.nav.startsWith('project:') })}
      </div>
    </article>
  `;
}

function renderTaskRow(task, { showStaleActions = false, showWaitingActions = false } = {}) {
  const isDone = task.status === 'done';
  const isSelected = state.selectedTaskId === task.id;
  return `
    <div class="task-row ${isDone ? 'is-done' : ''} ${isSelected ? 'selected' : ''}" data-task-id="${esc(task.id)}">
      <div class="row-left">
        <button type="button" class="task-check ${isDone ? 'checked' : ''}" data-toggle-done="${esc(task.id)}" aria-label="Đánh dấu hoàn thành">
          <i data-lucide="check"></i>
        </button>
        <span class="priority-dot ${esc(task.priority || 'medium')}" title="Ưu tiên: ${esc(PRIORITY_LABELS[task.priority] || 'Trung bình')}"></span>
        <div class="row-title-wrap">
          <span class="row-title">${esc(task.title)}</span>
        </div>
      </div>
      <div class="row-right">
        ${renderMetaChips(task, { showSpace: !state.nav.startsWith('project:') })}
        ${showStaleActions ? `
          <div class="stale-actions">
            <button type="button" class="stale-act-btn primary" data-stale-today="${esc(task.id)}">Làm hôm nay</button>
            <button type="button" class="stale-act-btn" data-stale-snooze="${esc(task.id)}">Dời mai</button>
            <button type="button" class="stale-act-btn" data-stale-drop="${esc(task.id)}">Bỏ</button>
          </div>
        ` : ''}
        ${showWaitingActions ? `
          <div class="stale-actions">
            <button type="button" class="stale-act-btn primary" data-wait-touch="${esc(task.id)}">Đã cập nhật</button>
            <button type="button" class="stale-act-btn" data-wait-copy="${esc(task.id)}">Copy tin nhắc</button>
          </div>
        ` : ''}
      </div>
    </div>
  `;
}

/* ==========================================================================
   Rendering: Workspace Views (Today Strip, 5-Min Sweep, Waiting, Kanban, List, Calendar)
   ========================================================================== */
function renderTodaySummaryStrip() {
  const active = state.tasks.filter((t) => t.status !== 'done');
  const overdueCount = active.filter((t) => isOverdue(t)).length;
  const staleCount = active.filter((t) => isStale(t)).length;
  const quickCount = active.filter((t) => t.duration === '5m').length;
  const theyWaitCount = active.filter((t) => t.person && t.person.trim() && t.waitDirection !== 'i_wait').length;

  return `
    <div class="summary-strip">
      <div class="stat-card" data-jump-nav="today">
        <div class="stat-card-top"><span>Quá hạn cần xử lý</span><i data-lucide="alert-circle"></i></div>
        <div class="stat-card-num ${overdueCount > 0 ? 'danger' : 'positive'}">${overdueCount}</div>
        <div class="stat-card-sub">${overdueCount > 0 ? 'Ưu tiên dọn trước' : 'Không có việc trễ hạn'}</div>
      </div>
      <div class="stat-card" data-jump-nav="stale">
        <div class="stat-card-top"><span>Bị bỏ quên (Radar)</span><i data-lucide="radar"></i></div>
        <div class="stat-card-num ${staleCount > 0 ? 'warn' : ''}">${staleCount}</div>
        <div class="stat-card-sub">Nằm yên ≥ ${state.settings.staleWarnDays || 2} ngày</div>
      </div>
      <div class="stat-card" data-jump-nav="quick5">
        <div class="stat-card-top"><span>Việc nhỏ ≤ 5 phút</span><i data-lucide="zap"></i></div>
        <div class="stat-card-num ${quickCount > 0 ? 'quick' : ''}">${quickCount}</div>
        <div class="stat-card-sub">Gom dọn sạch một lượt</div>
      </div>
      <div class="stat-card" data-jump-nav="waiting">
        <div class="stat-card-top"><span>Người khác đang chờ</span><i data-lucide="users"></i></div>
        <div class="stat-card-num ${theyWaitCount > 0 ? 'danger' : ''}">${theyWaitCount}</div>
        <div class="stat-card-sub">Trả lời trước khi bị nhắc</div>
      </div>
    </div>
  `;
}

function renderSweepHero(quickTasks) {
  const mins = String(Math.floor(state.sweepSeconds / 60)).padStart(2, '0');
  const secs = String(state.sweepSeconds % 60).padStart(2, '0');
  const radius = 34;
  const circ = 2 * Math.PI * radius;
  const offset = circ * (1 - state.sweepSeconds / 300);

  return `
    <section class="sweep-hero">
      <div class="sweep-left">
        <div class="sweep-ring-wrap">
          <svg viewBox="0 0 78 78">
            <circle class="sweep-ring-bg" cx="39" cy="39" r="${radius}"></circle>
            <circle class="sweep-ring-progress" id="sweep-ring-circle" cx="39" cy="39" r="${radius}"
              stroke-dasharray="${circ.toFixed(1)}" stroke-dashoffset="${offset.toFixed(1)}"></circle>
          </svg>
          <div class="sweep-time-text" id="sweep-time-display">${mins}:${secs}</div>
        </div>
        <div class="sweep-info">
          <h2>Phiên dọn việc nhỏ 5 phút</h2>
          <p>Hiện còn <strong>${quickTasks.length}</strong> việc nhỏ làm trong vài phút. Bật đồng hồ và tích nhanh từng việc để giải phóng đầu óc ngay lập tức. Phiên này đã dọn: <strong class="mono">${state.sweepDoneCount}</strong> việc.</p>
        </div>
      </div>
      <div class="sweep-actions">
        <button class="btn-primary" id="btn-sweep-toggle">
          <i data-lucide="${state.sweepRunning ? 'pause' : 'play'}"></i>
          <span>${state.sweepRunning ? 'Tạm dừng' : 'Bắt đầu dọn 5p'}</span>
        </button>
        <button class="btn-secondary" id="btn-sweep-reset">
          <i data-lucide="rotate-ccw"></i>
          <span>Đặt lại</span>
        </button>
      </div>
    </section>
  `;
}

function renderStaleBanner(staleTasks) {
  return `
    <div class="radar-banner">
      <div class="radar-banner-text">
        <h3>Radar phát hiện ${staleTasks.length} việc đang bị bỏ quên</h3>
        <p>Mỗi việc nằm yên từ ${state.settings.staleWarnDays || 2} ngày trở lên sẽ tự đẩy lên đây. Chọn quyết định nhanh: làm hôm nay, dời sang mai, hoặc bỏ đi nếu không còn cần thiết.</p>
      </div>
      <button class="btn-secondary" id="btn-open-settings-inline">
        <i data-lucide="sliders-horizontal"></i>Chỉnh số ngày cảnh báo
      </button>
    </div>
  `;
}

function renderKanban(tasks) {
  const cols = state.nav === 'done'
    ? STATUS_META.filter((c) => c.id === 'done')
    : STATUS_META;

  return `
    <div class="kanban-board view-animate">
      ${cols.map((col) => {
        const colTasks = tasks.filter((t) => t.status === col.id);
        const isAdding = state.inlineAddCol === col.id;
        return `
          <section class="kanban-col" data-col-status="${col.id}">
            <div class="kanban-col-head">
              <div class="kanban-col-title">
                <span class="status-dot ${col.id}"></span>
                <span>${esc(col.label)}</span>
              </div>
              <span class="kanban-col-count">${colTasks.length}</span>
            </div>
            <div class="kanban-cards" data-drop-col="${col.id}">
              ${colTasks.map((t, i) => renderTaskCard(t, i)).join('')}
            </div>
            <div class="kanban-add-row">
              ${isAdding ? `
                <form class="inline-add-box" data-inline-form="${col.id}">
                  <input type="text" placeholder="Nhập việc... (VD: Gọi @Anh Minh 5p)" autofocus required>
                  <div class="inline-add-actions">
                    <span style="font-size:11px;color:var(--text-muted);">Enter để lưu</span>
                    <div style="display:flex;gap:4px;">
                      <button type="button" class="btn-secondary" style="height:26px;padding:0 8px;font-size:12px;" data-inline-cancel>Hủy</button>
                      <button type="submit" class="btn-primary" style="height:26px;padding:0 10px;font-size:12px;">Thêm</button>
                    </div>
                  </div>
                </form>
              ` : `
                <button type="button" class="kanban-add-btn" data-inline-open="${col.id}">
                  <i data-lucide="plus"></i><span>Thêm thẻ</span>
                </button>
              `}
            </div>
          </section>
        `;
      }).join('')}
    </div>
  `;
}

function renderWaitingView(tasks) {
  const theyWait = tasks.filter((t) => t.waitDirection !== 'i_wait');
  const iWait = tasks.filter((t) => t.waitDirection === 'i_wait');
  const activeList = state.waitingTab === 'they_wait' ? theyWait : iWait;

  // Group by person name
  const groups = new Map();
  activeList.forEach((t) => {
    const key = (t.person || '').trim() || 'Chưa gắn tên người';
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(t);
  });

  const groupHtml = groups.size === 0
    ? `
      <div class="empty-state">
        <div class="empty-icon"><i data-lucide="check-circle-2"></i></div>
        <h3>Không có việc tồn đọng ở mục này</h3>
        <p>${state.waitingTab === 'they_wait' ? 'Tuyệt vời, không ai đang phải chờ bạn phản hồi.' : 'Bạn không đang chờ phản hồi từ ai cả.'}</p>
      </div>
    `
    : [...groups.entries()].map(([person, items]) => `
      <section class="person-card">
        <div class="person-card-head">
          <div class="person-name-wrap">
            <div class="person-avatar">${esc(person.slice(0, 2).toUpperCase())}</div>
            <div>
              <div style="font-size:14px;font-weight:600;">${esc(person)}</div>
              <div style="font-size:12px;color:var(--text-muted);">${items.length} công việc đang theo dõi</div>
            </div>
          </div>
          <span class="chip ${state.waitingTab === 'they_wait' ? 'person-they' : 'person-me'}">
            ${state.waitingTab === 'they_wait' ? 'Họ đang chờ mình' : 'Mình đang chờ họ'}
          </span>
        </div>
        <div class="list-rows">
          ${items.map((t) => renderTaskRow(t, { showWaitingActions: true })).join('')}
        </div>
      </section>
    `).join('');

  return `
    <div class="view-animate">
      <div class="waiting-tabs">
        <button class="pill-btn ${state.waitingTab === 'they_wait' ? 'active' : ''}" data-waiting-tab="they_wait">
          Họ đang chờ mình (${theyWait.length})
        </button>
        <button class="pill-btn ${state.waitingTab === 'i_wait' ? 'active' : ''}" data-waiting-tab="i_wait">
          Mình đang chờ họ (${iWait.length})
        </button>
      </div>
      ${groupHtml}
    </div>
  `;
}

function renderListView(tasks) {
  if (tasks.length === 0) {
    return `
      <div class="empty-state view-animate">
        <div class="empty-icon"><i data-lucide="inbox"></i></div>
        <h3>Chưa có công việc nào ở đây</h3>
        <p>Bấm phím N hoặc nút "Ghi nhanh" để lưu ngay việc vừa nghĩ ra trong 2 giây.</p>
        <button class="btn-primary" id="btn-empty-add" style="margin-top:6px;">
          <i data-lucide="plus"></i>Ghi nhanh việc mới
        </button>
      </div>
    `;
  }

  // Dedicated streamlined list for Stale Radar & Quick 5
  if (state.nav === 'stale') {
    return `
      <div class="view-animate">
        ${renderStaleBanner(tasks)}
        <div class="list-rows">
          ${tasks.map((t) => renderTaskRow(t, { showStaleActions: true })).join('')}
        </div>
      </div>
    `;
  }

  if (state.nav === 'quick5') {
    return `
      <div class="view-animate">
        ${renderSweepHero(tasks)}
        <div class="list-rows">
          ${tasks.map((t) => renderTaskRow(t)).join('')}
        </div>
      </div>
    `;
  }

  if (state.nav === 'waiting') {
    return renderWaitingView(tasks);
  }

  // Group by status cleanly
  const groups = STATUS_META
    .map((s) => ({ ...s, items: tasks.filter((t) => t.status === s.id) }))
    .filter((g) => g.items.length > 0);

  return `
    <div class="view-animate">
      ${groups.map((g) => `
        <section class="list-group">
          <div class="list-group-head">
            <div class="list-group-title">
              <span class="status-dot ${g.id}"></span>
              <span>${esc(g.label)}</span>
              <span class="kanban-col-count">${g.items.length}</span>
            </div>
          </div>
          <div class="list-rows">
            ${g.items.map((t) => renderTaskRow(t)).join('')}
          </div>
        </section>
      `).join('')}
    </div>
  `;
}

function renderCalendarView(tasks) {
  const year = state.calendarDate.getFullYear();
  const month = state.calendarDate.getMonth();
  const monthLabel = new Intl.DateTimeFormat('vi-VN', { month: 'long', year: 'numeric' }).format(state.calendarDate);

  const firstDay = new Date(year, month, 1);
  // Monday = 0 ... Sunday = 6
  const startDow = (firstDay.getDay() + 6) % 7;
  const gridStart = new Date(year, month, 1 - startDow);
  const todayStr = formatYmd();

  const tasksByDate = new Map();
  tasks.forEach((t) => {
    if (!t.dueDate) return;
    if (!tasksByDate.has(t.dueDate)) tasksByDate.set(t.dueDate, []);
    tasksByDate.get(t.dueDate).push(t);
  });

  const cells = [];
  for (let i = 0; i < 42; i++) {
    const d = new Date(gridStart);
    d.setDate(gridStart.getDate() + i);
    const ymd = formatYmd(d);
    const inMonth = d.getMonth() === month;
    const dayTasks = tasksByDate.get(ymd) || [];
    cells.push(`
      <div class="cal-cell ${inMonth ? '' : 'other-month'}">
        <div class="cal-cell-head">
          <span class="cal-day-num ${ymd === todayStr ? 'is-today' : ''}">${d.getDate()}</span>
          <button type="button" class="cal-add-day" data-cal-add="${ymd}" title="Thêm việc ngày ${ymd}">
            <i data-lucide="plus" style="width:13px;height:13px;"></i>
          </button>
        </div>
        ${dayTasks.slice(0, 4).map((t) => `
          <div class="cal-task-chip ${t.space} ${t.status === 'done' ? 'done' : ''}" data-task-id="${esc(t.id)}" title="${esc(t.title)}">
            ${t.dueTime ? `<span class="mono" style="opacity:.7;margin-right:4px;">${esc(t.dueTime)}</span>` : ''}${esc(t.title)}
          </div>
        `).join('')}
        ${dayTasks.length > 4 ? `<div style="font-size:11px;color:var(--text-muted);padding-left:4px;">+${dayTasks.length - 4} việc khác</div>` : ''}
      </div>
    `);
  }

  return `
    <div class="calendar-wrap view-animate">
      <div class="calendar-header">
        <div class="calendar-month-title">${esc(monthLabel)}</div>
        <div style="display:flex;gap:6px;">
          <button class="btn-secondary" id="cal-prev"><i data-lucide="chevron-left"></i></button>
          <button class="btn-secondary" id="cal-today">Hôm nay</button>
          <button class="btn-secondary" id="cal-next"><i data-lucide="chevron-right"></i></button>
        </div>
      </div>
      <div class="calendar-grid">
        <div class="cal-dow">T2</div>
        <div class="cal-dow">T3</div>
        <div class="cal-dow">T4</div>
        <div class="cal-dow">T5</div>
        <div class="cal-dow">T6</div>
        <div class="cal-dow">T7</div>
        <div class="cal-dow">CN</div>
        ${cells.join('')}
      </div>
    </div>
  `;
}

function renderWorkspace(filtered) {
  const container = document.getElementById('workspace-content');
  const useKanban = state.view === 'kanban' && !['stale', 'quick5', 'waiting'].includes(state.nav);
  container.classList.toggle('kanban-mode', useKanban);

  let html = '';
  if (state.nav === 'today' && state.view !== 'calendar') {
    html += renderTodaySummaryStrip();
  }

  if (state.view === 'calendar') {
    html += renderCalendarView(filtered);
  } else if (useKanban) {
    html += renderKanban(filtered);
  } else {
    html += renderListView(filtered);
  }

  container.innerHTML = html;
  bindWorkspaceInteractions(container);
}

function renderAll() {
  const filtered = getFilteredTasks();
  renderSidebar();
  renderTopbar(filtered);
  renderWorkspace(filtered);
  if (window.lucide) {
    window.lucide.createIcons();
  }
}

/* ==========================================================================
   Workspace Interactions & Drag-and-Drop
   ========================================================================== */
function bindWorkspaceInteractions(container) {
  // Stat card jumps
  container.querySelectorAll('[data-jump-nav]').forEach((el) => {
    el.addEventListener('click', () => switchNav(el.dataset.jumpNav));
  });

  // Toggle task completion checkbox
  container.querySelectorAll('[data-toggle-done]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      toggleTaskComplete(btn.dataset.toggleDone, btn);
    });
  });

  // Open side peek drawer on card/row/calendar chip click
  container.querySelectorAll('[data-task-id]').forEach((el) => {
    el.addEventListener('click', (e) => {
      if (e.target.closest('button')) return;
      openDrawer(el.dataset.taskId);
    });

    // HTML5 Drag & Drop for Kanban cards
    if (el.classList.contains('task-card')) {
      el.addEventListener('dragstart', (e) => {
        state.dragTaskId = el.dataset.taskId;
        el.classList.add('dragging');
        e.dataTransfer.effectAllowed = 'move';
        e.dataTransfer.setData('text/plain', el.dataset.taskId);
      });
      el.addEventListener('dragend', () => {
        el.classList.remove('dragging');
        state.dragTaskId = null;
        container.querySelectorAll('.kanban-col.drag-over').forEach((c) => c.classList.remove('drag-over'));
      });
    }
  });

  // Kanban column drop targets
  container.querySelectorAll('.kanban-col').forEach((colEl) => {
    colEl.addEventListener('dragover', (e) => {
      e.preventDefault();
      e.dataTransfer.dropEffect = 'move';
      colEl.classList.add('drag-over');
    });
    colEl.addEventListener('dragleave', (e) => {
      if (!colEl.contains(e.relatedTarget)) {
        colEl.classList.remove('drag-over');
      }
    });
    colEl.addEventListener('drop', (e) => {
      e.preventDefault();
      colEl.classList.remove('drag-over');
      const taskId = state.dragTaskId || e.dataTransfer.getData('text/plain');
      const targetStatus = colEl.dataset.colStatus;
      if (!taskId || !targetStatus) return;
      const task = state.tasks.find((t) => t.id === taskId);
      if (!task || task.status === targetStatus) return;

      if (targetStatus === 'done') {
        toggleTaskComplete(taskId);
      } else {
        const label = STATUS_META.find((s) => s.id === targetStatus)?.label || targetStatus;
        updateTask(taskId, { status: targetStatus, completedAt: null }, { logText: `Chuyển sang ${label}` });
      }
    });
  });

  // Inline Kanban Add
  container.querySelectorAll('[data-inline-open]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.inlineAddCol = btn.dataset.inlineOpen;
      renderAll();
      setTimeout(() => {
        container.querySelector('[data-inline-form] input')?.focus();
      }, 20);
    });
  });

  container.querySelectorAll('[data-inline-cancel]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.inlineAddCol = null;
      renderAll();
    });
  });

  container.querySelectorAll('[data-inline-form]').forEach((form) => {
    form.addEventListener('submit', (e) => {
      e.preventDefault();
      const input = form.querySelector('input');
      const raw = input.value.trim();
      if (!raw) return;
      const parsed = parseQuickInput(raw);
      createTask({
        title: parsed.title || raw,
        status: form.dataset.inlineForm,
        space: parsed.space || getDefaultSpaceForCurrentNav(),
        projectId: state.nav.startsWith('project:') ? state.nav.slice(8) : '',
        duration: parsed.duration || '15m',
        priority: parsed.priority || 'medium',
        dueDate: parsed.dueDate || (state.nav === 'today' ? formatYmd() : ''),
        person: parsed.person || ''
      });
      state.inlineAddCol = null;
      renderAll();
      showToast('Đã thêm thẻ mới');
    });
  });

  // Stale Radar 1-click actions
  container.querySelectorAll('[data-stale-today]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      updateTask(
        btn.dataset.staleToday,
        { dueDate: formatYmd(), status: 'todo' },
        { logText: 'Đưa lên ưu tiên hôm nay từ Radar bỏ quên' }
      );
      showToast('Đã đưa việc lên danh sách Hôm nay');
    });
  });

  container.querySelectorAll('[data-stale-snooze]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      updateTask(
        btn.dataset.staleSnooze,
        { dueDate: addDaysYmd(1) },
        { logText: 'Dời hạn sang ngày mai' }
      );
      showToast('Đã dời sang ngày mai và đặt lại đồng hồ bỏ quên');
    });
  });

  container.querySelectorAll('[data-stale-drop]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      deleteTaskById(btn.dataset.staleDrop);
    });
  });

  // Waiting Tracker tabs & actions
  container.querySelectorAll('[data-waiting-tab]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.waitingTab = btn.dataset.waitingTab;
      renderAll();
    });
  });

  container.querySelectorAll('[data-wait-touch]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      updateTask(btn.dataset.waitTouch, {}, { logText: 'Đã rà soát / nhắn cập nhật hôm nay', touch: true });
      showToast('Đã ghi nhận cập nhật hôm nay');
    });
  });

  container.querySelectorAll('[data-wait-copy]').forEach((btn) => {
    btn.addEventListener('click', async (e) => {
      e.stopPropagation();
      const t = state.tasks.find((x) => x.id === btn.dataset.waitCopy);
      if (!t) return;
      const msg = t.waitDirection === 'i_wait'
        ? `Chào ${t.person || 'bạn'}, mình nhắn hỏi nhẹ tiến độ việc "${t.title}" nhé.`
        : `Chào ${t.person || 'bạn'}, mình đang xử lý việc "${t.title}", sẽ gửi lại bạn sớm nhé.`;
      try {
        await navigator.clipboard.writeText(msg);
        showToast('Đã copy mẫu tin nhắn vào bộ nhớ tạm');
      } catch (_) {
        showToast(msg);
      }
    });
  });

  // 5-Min Sweep Controls
  const sweepToggle = container.querySelector('#btn-sweep-toggle');
  if (sweepToggle) {
    sweepToggle.addEventListener('click', toggleSweepTimer);
  }
  const sweepReset = container.querySelector('#btn-sweep-reset');
  if (sweepReset) {
    sweepReset.addEventListener('click', resetSweepTimer);
  }

  // Empty state add button
  container.querySelector('#btn-empty-add')?.addEventListener('click', () => openCaptureModal());
  container.querySelector('#btn-open-settings-inline')?.addEventListener('click', openSettingsModal);

  // Calendar controls
  container.querySelector('#cal-prev')?.addEventListener('click', () => {
    state.calendarDate = new Date(state.calendarDate.getFullYear(), state.calendarDate.getMonth() - 1, 1);
    renderAll();
  });
  container.querySelector('#cal-next')?.addEventListener('click', () => {
    state.calendarDate = new Date(state.calendarDate.getFullYear(), state.calendarDate.getMonth() + 1, 1);
    renderAll();
  });
  container.querySelector('#cal-today')?.addEventListener('click', () => {
    state.calendarDate = new Date(new Date().getFullYear(), new Date().getMonth(), 1);
    renderAll();
  });
  container.querySelectorAll('[data-cal-add]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      openCaptureModal({ dueDate: btn.dataset.calAdd });
    });
  });
}

/* ==========================================================================
   5-Minute Sweep Timer Engine
   ========================================================================== */
function toggleSweepTimer() {
  if (state.sweepRunning) {
    clearInterval(state.sweepInterval);
    state.sweepInterval = null;
    state.sweepRunning = false;
    renderAll();
    return;
  }

  if (state.sweepSeconds <= 0) state.sweepSeconds = 300;
  state.sweepRunning = true;
  renderAll();

  state.sweepInterval = setInterval(() => {
    state.sweepSeconds -= 1;
    const display = document.getElementById('sweep-time-display');
    const circle = document.getElementById('sweep-ring-circle');
    if (display) {
      const m = String(Math.floor(state.sweepSeconds / 60)).padStart(2, '0');
      const s = String(state.sweepSeconds % 60).padStart(2, '0');
      display.textContent = `${m}:${s}`;
    }
    if (circle) {
      const circ = 2 * Math.PI * 34;
      circle.setAttribute('stroke-dashoffset', (circ * (1 - state.sweepSeconds / 300)).toFixed(1));
    }

    if (state.sweepSeconds <= 0) {
      clearInterval(state.sweepInterval);
      state.sweepInterval = null;
      state.sweepRunning = false;
      playSound('sweepDone');
      showToast(`Hết 5 phút! Bạn đã dọn gọn ${state.sweepDoneCount} việc nhỏ.`);
      renderAll();
    }
  }, 1000);
}

function resetSweepTimer() {
  clearInterval(state.sweepInterval);
  state.sweepInterval = null;
  state.sweepRunning = false;
  state.sweepSeconds = 300;
  state.sweepDoneCount = 0;
  renderAll();
}

/* ==========================================================================
   Side Peek Drawer (Notion-Style Detail Editor)
   ========================================================================== */
function openDrawer(taskId) {
  const task = state.tasks.find((t) => t.id === taskId);
  if (!task) return;
  state.selectedTaskId = taskId;
  populateDrawer(task);
  document.getElementById('drawer-backdrop').classList.add('open');
  document.getElementById('side-drawer').classList.add('open');
  renderAll();
}

function closeDrawer() {
  state.selectedTaskId = null;
  document.getElementById('drawer-backdrop').classList.remove('open');
  document.getElementById('side-drawer').classList.remove('open');
  renderAll();
}

function populateDrawer(task) {
  const titleInput = document.getElementById('d-title');
  titleInput.value = task.title || '';
  titleInput.style.height = 'auto';
  titleInput.style.height = `${Math.max(54, titleInput.scrollHeight)}px`;
  document.getElementById('drawer-complete-label').textContent =
    task.status === 'done' ? 'Mở lại việc' : 'Hoàn thành';

  // Space segmented toggle
  document.querySelectorAll('#d-space-seg .seg-mini-btn').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.val === task.space);
  });

  // Project dropdown filtered by task's space
  const projSelect = document.getElementById('d-project');
  const spaceProjs = state.projects.filter((p) => p.space === task.space);
  projSelect.innerHTML = `<option value="">Không phân danh mục</option>` +
    spaceProjs.map((p) => `<option value="${esc(p.id)}">${esc(p.name)}</option>`).join('');
  projSelect.value = task.projectId || '';

  document.getElementById('d-status').value = task.status || 'todo';
  document.getElementById('d-priority').value = task.priority || 'medium';
  document.querySelectorAll('#d-duration-seg .seg-mini-btn').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.val === (task.duration || '15m'));
  });
  document.getElementById('d-due-date').value = task.dueDate || '';
  document.getElementById('d-due-time').value = task.dueTime || '';
  document.getElementById('d-recurrence').value = task.recurrence || 'none';
  document.getElementById('d-person').value = task.person || '';
  document.getElementById('d-wait-dir').value = task.waitDirection || 'they_wait';
  document.getElementById('d-notes').value = task.notes || '';

  // Subtasks
  const subs = Array.isArray(task.subtasks) ? task.subtasks : [];
  const doneCount = subs.filter((s) => s.done).length;
  document.getElementById('d-subtask-progress').textContent = `${doneCount}/${subs.length}`;
  document.getElementById('d-subtask-bar').style.width = subs.length ? `${Math.round((doneCount / subs.length) * 100)}%` : '0%';
  const subList = document.getElementById('d-subtask-list');
  subList.innerHTML = subs.map((s) => `
    <div class="subtask-item ${s.done ? 'done' : ''}">
      <button type="button" class="task-check ${s.done ? 'checked' : ''}" data-sub-toggle="${esc(s.id)}">
        <i data-lucide="check"></i>
      </button>
      <span>${esc(s.text)}</span>
      <button type="button" class="mini-icon-btn" data-sub-del="${esc(s.id)}" title="Xóa bước nhỏ">
        <i data-lucide="x"></i>
      </button>
    </div>
  `).join('');

  subList.querySelectorAll('[data-sub-toggle]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const nextSubs = subs.map((s) => s.id === btn.dataset.subToggle ? { ...s, done: !s.done } : s);
      playSound('check');
      updateTask(task.id, { subtasks: nextSubs });
    });
  });

  subList.querySelectorAll('[data-sub-del]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const nextSubs = subs.filter((s) => s.id !== btn.dataset.subDel);
      updateTask(task.id, { subtasks: nextSubs });
    });
  });

  // Activity & Stale Meta
  const staleDays = getStaleDays(task);
  document.getElementById('d-stale-meta').textContent =
    task.status === 'done' ? 'Đã hoàn thành' : (staleDays === 0 ? 'Cập nhật hôm nay' : `Yên ắng ${staleDays} ngày`);
  document.getElementById('d-created-info').textContent = `Tạo lúc ${formatTimeShort(task.createdAt)}`;

  const logs = Array.isArray(task.activity) ? task.activity : [];
  document.getElementById('d-activity-log').innerHTML = logs.slice(0, 8).map((a) => `
    <div class="activity-item">
      <span>${esc(a.text)}</span>
      <span class="mono">${esc(formatTimeShort(a.at))}</span>
    </div>
  `).join('');

  if (window.lucide) window.lucide.createIcons();
}

function bindDrawerEvents() {
  document.getElementById('drawer-backdrop').addEventListener('click', closeDrawer);
  document.getElementById('drawer-btn-close').addEventListener('click', closeDrawer);

  document.getElementById('drawer-btn-complete').addEventListener('click', (e) => {
    if (state.selectedTaskId) toggleTaskComplete(state.selectedTaskId, e.currentTarget);
  });

  document.getElementById('drawer-btn-nudge').addEventListener('click', () => {
    if (!state.selectedTaskId) return;
    updateTask(state.selectedTaskId, {}, { logText: 'Đã rà soát & làm mới trạng thái', touch: true });
    showToast('Đã đặt lại đồng hồ bỏ quên cho công việc này');
  });

  document.getElementById('drawer-btn-duplicate').addEventListener('click', () => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (!t) return;
    const copy = createTask({ ...t, title: `${t.title} (bản sao)`, status: 'todo' });
    if (copy) {
      openDrawer(copy.id);
      showToast('Đã nhân bản công việc');
    }
  });

  document.getElementById('drawer-btn-delete').addEventListener('click', () => {
    if (state.selectedTaskId) deleteTaskById(state.selectedTaskId);
  });

  let titleTimer = null;
  document.getElementById('d-title').addEventListener('input', (e) => {
    e.target.style.height = 'auto';
    e.target.style.height = `${Math.max(54, e.target.scrollHeight)}px`;
    clearTimeout(titleTimer);
    const val = e.target.value;
    titleTimer = setTimeout(() => {
      if (state.selectedTaskId && val.trim()) {
        updateTask(state.selectedTaskId, { title: val.trim() });
      }
    }, 320);
  });

  let notesTimer = null;
  document.getElementById('d-notes').addEventListener('input', (e) => {
    clearTimeout(notesTimer);
    const val = e.target.value;
    notesTimer = setTimeout(() => {
      if (state.selectedTaskId) updateTask(state.selectedTaskId, { notes: val });
    }, 380);
  });

  document.querySelectorAll('#d-space-seg .seg-mini-btn').forEach((btn) => {
    btn.addEventListener('click', () => {
      if (!state.selectedTaskId) return;
      const newSpace = btn.dataset.val;
      const firstProj = state.projects.find((p) => p.space === newSpace)?.id || '';
      updateTask(state.selectedTaskId, { space: newSpace, projectId: firstProj }, {
        logText: `Chuyển sang không gian ${newSpace === 'personal' ? 'Cá nhân' : 'Công ty'}`
      });
    });
  });

  document.getElementById('d-project').addEventListener('change', (e) => {
    if (state.selectedTaskId) updateTask(state.selectedTaskId, { projectId: e.target.value });
  });

  document.getElementById('d-status').addEventListener('change', (e) => {
    if (!state.selectedTaskId) return;
    const st = e.target.value;
    if (st === 'done') toggleTaskComplete(state.selectedTaskId);
    else updateTask(state.selectedTaskId, { status: st, completedAt: null });
  });

  document.getElementById('d-priority').addEventListener('change', (e) => {
    if (state.selectedTaskId) updateTask(state.selectedTaskId, { priority: e.target.value });
  });

  document.querySelectorAll('#d-duration-seg .seg-mini-btn').forEach((btn) => {
    btn.addEventListener('click', () => {
      if (state.selectedTaskId) updateTask(state.selectedTaskId, { duration: btn.dataset.val });
    });
  });

  document.getElementById('d-due-date').addEventListener('change', (e) => {
    if (state.selectedTaskId) updateTask(state.selectedTaskId, { dueDate: e.target.value });
  });

  document.getElementById('d-due-time').addEventListener('change', (e) => {
    if (state.selectedTaskId) updateTask(state.selectedTaskId, { dueTime: e.target.value });
  });

  document.getElementById('d-recurrence').addEventListener('change', (e) => {
    if (state.selectedTaskId) updateTask(state.selectedTaskId, { recurrence: e.target.value });
  });

  let personTimer = null;
  document.getElementById('d-person').addEventListener('input', (e) => {
    clearTimeout(personTimer);
    const val = e.target.value;
    personTimer = setTimeout(() => {
      if (state.selectedTaskId) updateTask(state.selectedTaskId, { person: val.trim() });
    }, 300);
  });

  document.getElementById('d-wait-dir').addEventListener('change', (e) => {
    if (state.selectedTaskId) updateTask(state.selectedTaskId, { waitDirection: e.target.value });
  });

  document.getElementById('d-subtask-form').addEventListener('submit', (e) => {
    e.preventDefault();
    if (!state.selectedTaskId) return;
    const input = document.getElementById('d-subtask-input');
    const text = input.value.trim();
    if (!text) return;
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    const nextSubs = [...(t?.subtasks || []), { id: uid('st'), text, done: false }];
    input.value = '';
    updateTask(state.selectedTaskId, { subtasks: nextSubs });
  });
}

/* ==========================================================================
   Quick Capture Modal (2-Second Zero-Friction Capture)
   ========================================================================== */
function populateCaptureProjects(space) {
  const select = document.getElementById('cap-project');
  const list = state.projects.filter((p) => p.space === space);
  select.innerHTML = `<option value="">Chọn danh mục...</option>` +
    list.map((p) => `<option value="${esc(p.id)}">${esc(p.name)}</option>`).join('');
  if (state.nav.startsWith('project:')) {
    const pid = state.nav.slice(8);
    if (list.some((p) => p.id === pid)) select.value = pid;
  } else if (list[0]) {
    select.value = list[0].id;
  }
}

function openCaptureModal(prefill = {}) {
  const modal = document.getElementById('capture-modal');
  const defaultSpace = prefill.space || getDefaultSpaceForCurrentNav();
  document.getElementById('cap-title').value = '';
  document.getElementById('cap-preview-pills').innerHTML = '';

  document.querySelectorAll('#cap-space-seg .seg-mini-btn').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.val === defaultSpace);
  });
  populateCaptureProjects(defaultSpace);

  document.getElementById('cap-duration').value = state.nav === 'quick5' ? '5m' : (prefill.duration || '15m');
  document.getElementById('cap-priority').value = prefill.priority || 'medium';
  document.getElementById('cap-due-date').value = prefill.dueDate ?? (state.nav === 'today' ? formatYmd() : '');
  document.getElementById('cap-due-time').value = prefill.dueTime || '';
  document.getElementById('cap-person').value = prefill.person || '';
  document.getElementById('cap-wait-dir').value = prefill.waitDirection || 'they_wait';

  modal.classList.add('open');
  setTimeout(() => document.getElementById('cap-title').focus(), 25);
}

function closeCaptureModal() {
  document.getElementById('capture-modal').classList.remove('open');
}

function submitCapture(keepOpen = false) {
  const raw = document.getElementById('cap-title').value.trim();
  if (!raw) return;
  const parsed = parseQuickInput(raw);
  const activeSpaceBtn = document.querySelector('#cap-space-seg .seg-mini-btn.active');
  const space = parsed.space || activeSpaceBtn?.dataset.val || 'company';
  const person = parsed.person || document.getElementById('cap-person').value.trim();

  const status = state.nav === 'inbox'
    ? 'inbox'
    : (person && state.nav === 'waiting' ? 'waiting' : 'todo');

  createTask({
    title: parsed.title || raw,
    space,
    projectId: document.getElementById('cap-project').value,
    status,
    duration: parsed.duration || document.getElementById('cap-duration').value,
    priority: parsed.priority || document.getElementById('cap-priority').value,
    dueDate: parsed.dueDate || document.getElementById('cap-due-date').value,
    dueTime: document.getElementById('cap-due-time').value,
    person,
    waitDirection: document.getElementById('cap-wait-dir').value
  });

  showToast('Đã lưu việc mới');
  if (keepOpen) {
    document.getElementById('cap-title').value = '';
    document.getElementById('cap-preview-pills').innerHTML = '';
    document.getElementById('cap-title').focus();
  } else {
    closeCaptureModal();
  }
}

function bindCaptureEvents() {
  document.getElementById('btn-open-capture').addEventListener('click', () => openCaptureModal());
  document.getElementById('btn-topbar-add').addEventListener('click', () => openCaptureModal());
  document.getElementById('btn-mob-add').addEventListener('click', () => openCaptureModal());
  document.getElementById('cap-cancel').addEventListener('click', closeCaptureModal);
  document.getElementById('cap-save').addEventListener('click', () => submitCapture(false));

  document.getElementById('capture-modal').addEventListener('click', (e) => {
    if (e.target.id === 'capture-modal') closeCaptureModal();
  });

  document.querySelectorAll('#cap-space-seg .seg-mini-btn').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#cap-space-seg .seg-mini-btn').forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      populateCaptureProjects(btn.dataset.val);
    });
  });

  const capInput = document.getElementById('cap-title');
  capInput.addEventListener('input', () => {
    const p = parseQuickInput(capInput.value);
    const pills = [];
    if (p.duration) {
      pills.push(`<span class="chip quick">Thời lượng: ${DURATION_LABELS[p.duration]}</span>`);
      document.getElementById('cap-duration').value = p.duration;
    }
    if (p.priority) {
      pills.push(`<span class="chip overdue">Ưu tiên: ${PRIORITY_LABELS[p.priority]}</span>`);
      document.getElementById('cap-priority').value = p.priority;
    }
    if (p.dueDate) {
      pills.push(`<span class="chip today">Hạn: ${formatDueLabel(p.dueDate)}</span>`);
      document.getElementById('cap-due-date').value = p.dueDate;
    }
    if (p.person) {
      pills.push(`<span class="chip person-they">@${esc(p.person)}</span>`);
      document.getElementById('cap-person').value = p.person;
    }
    if (p.space) {
      pills.push(`<span class="chip">${p.space === 'personal' ? 'Cá nhân' : 'Công ty'}</span>`);
      document.querySelectorAll('#cap-space-seg .seg-mini-btn').forEach((b) =>
        b.classList.toggle('active', b.dataset.val === p.space)
      );
      populateCaptureProjects(p.space);
    }
    document.getElementById('cap-preview-pills').innerHTML = pills.join('');
  });

  capInput.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') {
      e.preventDefault();
      submitCapture(e.shiftKey);
    }
  });
}

/* ==========================================================================
   Command Palette (Ctrl+K)
   ========================================================================== */
function openCmdPalette() {
  const modal = document.getElementById('cmd-modal');
  const input = document.getElementById('cmd-input');
  input.value = '';
  modal.classList.add('open');
  renderCmdItems('');
  setTimeout(() => input.focus(), 20);
}

function closeCmdPalette() {
  document.getElementById('cmd-modal').classList.remove('open');
}

function renderCmdItems(query) {
  const q = query.trim().toLowerCase();
  const listEl = document.getElementById('cmd-list');
  const commands = [
    { icon: 'plus', label: 'Ghi nhanh công việc mới', meta: 'Phím N', run: () => { closeCmdPalette(); openCaptureModal(); } },
    { icon: 'radar', label: 'Mở Radar việc bị bỏ quên', meta: 'Chống quên', run: () => { closeCmdPalette(); switchNav('stale'); } },
    { icon: 'zap', label: 'Mở góc Dọn nhanh ≤ 5 phút', meta: 'Quick Wins', run: () => { closeCmdPalette(); switchNav('quick5'); } },
    { icon: 'users', label: 'Xem ai đang chờ mình', meta: 'Waiting', run: () => { closeCmdPalette(); switchNav('waiting'); } },
    { icon: 'user', label: 'Chuyển sang Không gian Cá nhân', meta: 'Menu 1', run: () => { closeCmdPalette(); switchNav('space:personal'); } },
    { icon: 'briefcase', label: 'Chuyển sang Không gian Công ty', meta: 'Menu 2', run: () => { closeCmdPalette(); switchNav('space:company'); } },
    { icon: 'send', label: 'Gửi bản tin nhắc việc qua Telegram', meta: 'Telegram', run: () => { closeCmdPalette(); sendTelegramDigest(); } },
    { icon: 'sun', label: 'Đổi giao diện Sáng / Tối', meta: 'Theme', run: () => { closeCmdPalette(); toggleTheme(); } }
  ];

  const matchingTasks = state.tasks
    .filter((t) => !q || t.title.toLowerCase().includes(q) || (t.person || '').toLowerCase().includes(q))
    .slice(0, 7)
    .map((t) => ({
      icon: t.status === 'done' ? 'check-circle-2' : 'circle',
      label: t.title,
      meta: t.space === 'personal' ? 'Cá nhân' : 'Công ty',
      run: () => { closeCmdPalette(); openDrawer(t.id); }
    }));

  const matchingCmds = commands.filter((c) => !q || c.label.toLowerCase().includes(q));
  const combined = [...matchingTasks, ...matchingCmds];

  listEl.innerHTML = combined.map((item, idx) => `
    <button type="button" class="cmd-item ${idx === 0 ? 'selected' : ''}" data-cmd-idx="${idx}">
      <span class="cmd-item-left">
        <i data-lucide="${item.icon}"></i>
        <span>${esc(item.label)}</span>
      </span>
      <span class="kbd">${esc(item.meta)}</span>
    </button>
  `).join('');

  listEl.querySelectorAll('[data-cmd-idx]').forEach((btn) => {
    btn.addEventListener('click', () => {
      combined[Number(btn.dataset.cmdIdx)]?.run();
    });
  });

  if (window.lucide) window.lucide.createIcons();
}

/* ==========================================================================
   Project CRUD Modal (Personal / Company Menus)
   ========================================================================== */
function openProjectModal(space, editProjId = null) {
  state.projectModalSpace = space;
  state.projectModalEditId = editProjId;
  const existing = editProjId ? state.projects.find((p) => p.id === editProjId) : null;
  state.projectModalColor = existing?.color || (space === 'personal' ? '#14b8a6' : '#5e6ad2');

  document.getElementById('proj-modal-title').textContent = existing
    ? 'Đổi tên danh mục'
    : `Thêm danh mục ${space === 'personal' ? 'Cá nhân' : 'Công ty'}`;
  document.getElementById('proj-name-input').value = existing?.name || '';

  document.querySelectorAll('#proj-color-picker [data-color]').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.color === state.projectModalColor);
  });

  document.getElementById('project-modal').classList.add('open');
  setTimeout(() => document.getElementById('proj-name-input').focus(), 20);
}

function saveProjectModal() {
  const name = document.getElementById('proj-name-input').value.trim();
  if (!name) return;

  if (state.projectModalEditId) {
    state.projects = state.projects.map((p) =>
      p.id === state.projectModalEditId ? { ...p, name, color: state.projectModalColor } : p
    );
  } else {
    const newProj = {
      id: uid(state.projectModalSpace === 'personal' ? 'p' : 'c'),
      space: state.projectModalSpace,
      name,
      color: state.projectModalColor
    };
    state.projects = [...state.projects, newProj];
    state.nav = `project:${newProj.id}`;
  }

  store.saveConfig({ projects: state.projects, settings: state.settings });
  document.getElementById('project-modal').classList.remove('open');
  renderAll();
  showToast('Đã lưu danh mục');
}

function deleteProject(projId) {
  const proj = state.projects.find((p) => p.id === projId);
  if (!proj) return;
  if (!confirm(`Xóa danh mục "${proj.name}"? Các công việc bên trong vẫn được giữ lại trong không gian ${proj.space === 'personal' ? 'Cá nhân' : 'Công ty'}.`)) {
    return;
  }
  state.projects = state.projects.filter((p) => p.id !== projId);
  if (state.nav === `project:${projId}`) {
    state.nav = `space:${proj.space}`;
  }
  store.saveConfig({ projects: state.projects, settings: state.settings });
  renderAll();
  showToast('Đã xóa danh mục');
}

/* ==========================================================================
   Settings, Reminders & Telegram Integration
   ========================================================================== */
function openSettingsModal() {
  document.getElementById('set-stale-warn').value = state.settings.staleWarnDays || 2;
  document.getElementById('set-stale-crit').value = state.settings.staleCritDays || 4;
  document.getElementById('set-sound').checked = state.settings.soundEnabled !== false;
  document.getElementById('set-tg-token').value = state.settings.telegramBotToken || '';
  document.getElementById('set-tg-chat').value = state.settings.telegramChatId || '';
  document.getElementById('set-tg-auto').checked = Boolean(state.settings.telegramAutoReminder);

  const permLabel = document.getElementById('notify-perm-label');
  if ('Notification' in window) {
    if (Notification.permission === 'granted') permLabel.textContent = 'Thông báo trình duyệt: Đã bật';
    else if (Notification.permission === 'denied') permLabel.textContent = 'Bị chặn trong cài đặt trình duyệt';
    else permLabel.textContent = 'Bật thông báo trình duyệt';
  } else {
    permLabel.textContent = 'Trình duyệt không hỗ trợ';
  }

  document.getElementById('settings-modal').classList.add('open');
}

function saveSettingsFromModal() {
  const warnDays = Math.max(1, Number(document.getElementById('set-stale-warn').value) || 2);
  const critDays = Math.max(warnDays + 1, Number(document.getElementById('set-stale-crit').value) || 4);

  state.settings = {
    ...state.settings,
    staleWarnDays: warnDays,
    staleCritDays: critDays,
    soundEnabled: document.getElementById('set-sound').checked,
    telegramBotToken: document.getElementById('set-tg-token').value.trim(),
    telegramChatId: document.getElementById('set-tg-chat').value.trim(),
    telegramAutoReminder: document.getElementById('set-tg-auto').checked
  };

  store.saveConfig({ projects: state.projects, settings: state.settings });
  document.getElementById('settings-modal').classList.remove('open');
  renderAll();
  showToast('Đã lưu cài đặt và đồng bộ Cloud');
}

async function callTelegramApi(text) {
  const botToken = (document.getElementById('set-tg-token')?.value || state.settings.telegramBotToken || '').trim();
  const chatId = (document.getElementById('set-tg-chat')?.value || state.settings.telegramChatId || '').trim();

  if (!botToken || !chatId) {
    showToast('Vui lòng nhập Bot Token và Chat ID trong mục Cài đặt trước.');
    openSettingsModal();
    return false;
  }

  try {
    const resp = await fetch('/api/telegram-notify', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ botToken, chatId, text })
    });
    const data = await resp.json().catch(() => ({}));
    if (!resp.ok || !data.ok) {
      throw new Error(data.error || 'Không thể gửi Telegram');
    }
    return true;
  } catch (err) {
    showToast(`Lỗi Telegram: ${err.message}`);
    return false;
  }
}

async function sendTelegramDigest() {
  const active = state.tasks.filter((t) => t.status !== 'done');
  const overdue = active.filter((t) => isOverdue(t));
  const stale = active.filter((t) => isStale(t));
  const theyWait = active.filter((t) => t.person && t.person.trim() && t.waitDirection !== 'i_wait');
  const today = active.filter((t) => isToday(t));
  const quick5 = active.filter((t) => t.duration === '5m');

  const lines = [
    `<b>Tino Task — Radar Chống Quên (${formatYmd()})</b>`,
    ''
  ];

  if (overdue.length) {
    lines.push(`<b>Quá hạn (${overdue.length}):</b>`);
    overdue.slice(0, 6).forEach((t) => lines.push(`• ${esc(t.title)} (${t.dueDate})`));
    lines.push('');
  }
  if (theyWait.length) {
    lines.push(`<b>Người khác đang chờ mình (${theyWait.length}):</b>`);
    theyWait.slice(0, 6).forEach((t) => lines.push(`• ${esc(t.person)}: ${esc(t.title)}`));
    lines.push('');
  }
  if (stale.length) {
    lines.push(`<b>Bị bỏ quên ≥ ${state.settings.staleWarnDays || 2} ngày (${stale.length}):</b>`);
    stale.slice(0, 6).forEach((t) => lines.push(`• [${getStaleDays(t)} ngày] ${esc(t.title)}`));
    lines.push('');
  }
  if (today.length) {
    lines.push(`<b>Việc hôm nay (${today.length}):</b>`);
    today.slice(0, 6).forEach((t) => lines.push(`• ${esc(t.title)}${t.dueTime ? ` (${t.dueTime})` : ''}`));
    lines.push('');
  }
  lines.push(`Việc nhỏ ≤ 5 phút còn: <b>${quick5.length}</b>`);

  const ok = await callTelegramApi(lines.join('\n'));
  if (ok) showToast('Đã gửi bản tin chống quên sang Telegram');
}

function checkDueReminders() {
  const now = new Date();
  const todayStr = formatYmd(now);
  const hh = String(now.getHours()).padStart(2, '0');
  const mi = String(now.getMinutes()).padStart(2, '0');
  const nowHm = `${hh}:${mi}`;

  for (const t of state.tasks) {
    if (t.status === 'done' || !t.dueDate || !t.dueTime) continue;
    if (t.dueDate !== todayStr) continue;
    const key = `${t.id}_${t.dueDate}_${t.dueTime}`;
    if (state.firedReminders.has(key)) continue;

    if (t.dueTime <= nowHm) {
      state.firedReminders.add(key);
      triggerReminderBanner(t);
      break;
    }
  }
}

function triggerReminderBanner(task) {
  state.activeReminderTaskId = task.id;
  playSound('reminder');

  document.getElementById('rem-title').textContent = task.title;
  document.getElementById('rem-meta').textContent =
    `${task.space === 'personal' ? 'Cá nhân' : 'Công ty'} · Hẹn lúc ${task.dueTime}${task.person ? ` · @${task.person}` : ''}`;
  document.getElementById('reminder-banner').classList.add('open');

  if ('Notification' in window && Notification.permission === 'granted') {
    try {
      new Notification(`Nhắc việc: ${task.title}`, {
        body: `${task.space === 'personal' ? 'Cá nhân' : 'Công ty'}${task.person ? ` • @${task.person}` : ''}`,
        icon: './icon/tino_task.svg'
      });
    } catch (_) {}
  }

  if (state.settings.telegramAutoReminder && state.settings.telegramBotToken && state.settings.telegramChatId) {
    callTelegramApi(`<b>Đến giờ nhắc việc (${task.dueTime}):</b>\n• ${esc(task.title)}`);
  }
}

function snoozeActiveReminder(minutes) {
  const id = state.activeReminderTaskId;
  document.getElementById('reminder-banner').classList.remove('open');
  state.activeReminderTaskId = null;
  if (!id) return;

  const next = new Date(Date.now() + minutes * 60000);
  const hh = String(next.getHours()).padStart(2, '0');
  const mi = String(next.getMinutes()).padStart(2, '0');
  updateTask(id, { dueDate: formatYmd(next), dueTime: `${hh}:${mi}` }, { logText: `Dời nhắc thêm ${minutes} phút` });
  showToast(`Sẽ nhắc lại lúc ${hh}:${mi}`);
}

/* ==========================================================================
   Theme, Navigation & Global Shortcuts
   ========================================================================== */
function applyTheme(theme) {
  document.documentElement.setAttribute('data-theme', theme);
  localStorage.setItem('tino_task_theme', theme);
  document.getElementById('meta-theme-color').setAttribute('content', theme === 'dark' ? '#141416' : '#fafafa');
  const icon = document.getElementById('icon-theme');
  if (icon) {
    icon.setAttribute('data-lucide', theme === 'dark' ? 'sun' : 'moon');
    if (window.lucide) window.lucide.createIcons();
  }
}

function toggleTheme() {
  const curr = document.documentElement.getAttribute('data-theme') || 'dark';
  applyTheme(curr === 'dark' ? 'light' : 'dark');
}

function switchNav(navId) {
  state.nav = navId;
  state.inlineAddCol = null;
  // Close mobile sidebar if open
  document.getElementById('sidebar').classList.remove('mobile-open');
  document.getElementById('sidebar-backdrop').classList.remove('open');
  renderAll();
}

function bindGlobalEvents() {
  // Delegated Sidebar Nav clicks
  document.getElementById('sidebar').addEventListener('click', (e) => {
    const editProjBtn = e.target.closest('[data-edit-project]');
    if (editProjBtn) {
      e.stopPropagation();
      const proj = state.projects.find((p) => p.id === editProjBtn.dataset.editProject);
      if (proj) openProjectModal(proj.space, proj.id);
      return;
    }
    const delProjBtn = e.target.closest('[data-del-project]');
    if (delProjBtn) {
      e.stopPropagation();
      deleteProject(delProjBtn.dataset.delProject);
      return;
    }
    const addProjBtn = e.target.closest('[data-add-project]');
    if (addProjBtn) {
      openProjectModal(addProjBtn.dataset.addProject);
      return;
    }
    const navBtn = e.target.closest('[data-nav]');
    if (navBtn) {
      switchNav(navBtn.dataset.nav);
    }
  });

  // Mobile sidebar & bottom nav
  const toggleMobileSidebar = (open) => {
    document.getElementById('sidebar').classList.toggle('mobile-open', open);
    document.getElementById('sidebar-backdrop').classList.toggle('open', open);
  };
  document.getElementById('btn-mobile-menu').addEventListener('click', () => toggleMobileSidebar(true));
  document.getElementById('btn-mob-menu-tab').addEventListener('click', () => toggleMobileSidebar(true));
  document.getElementById('sidebar-backdrop').addEventListener('click', () => toggleMobileSidebar(false));
  document.querySelectorAll('[data-mob-nav]').forEach((btn) => {
    btn.addEventListener('click', () => switchNav(btn.dataset.mobNav));
  });

  // Theme & Command Palette & Digest
  document.getElementById('btn-theme-toggle').addEventListener('click', toggleTheme);
  document.getElementById('btn-open-cmd').addEventListener('click', openCmdPalette);
  document.getElementById('btn-send-digest-top').addEventListener('click', sendTelegramDigest);

  // View Switcher
  document.querySelectorAll('.view-tab').forEach((tab) => {
    tab.addEventListener('click', () => {
      state.view = tab.dataset.view;
      renderAll();
    });
  });

  // Filter Pills & Inline Search
  document.querySelectorAll('[data-space-filter]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.spaceFilter = btn.dataset.spaceFilter;
      renderAll();
    });
  });
  document.getElementById('btn-filter-quick').addEventListener('click', () => {
    state.onlyQuick = !state.onlyQuick;
    renderAll();
  });
  document.getElementById('btn-filter-priority').addEventListener('click', () => {
    state.onlyHigh = !state.onlyHigh;
    renderAll();
  });
  document.getElementById('inline-search').addEventListener('input', (e) => {
    state.searchQuery = e.target.value;
    renderAll();
  });

  // Command Palette events
  document.getElementById('cmd-modal').addEventListener('click', (e) => {
    if (e.target.id === 'cmd-modal') closeCmdPalette();
  });
  document.getElementById('cmd-input').addEventListener('input', (e) => renderCmdItems(e.target.value));
  document.getElementById('cmd-input').addEventListener('keydown', (e) => {
    const items = [...document.querySelectorAll('#cmd-list .cmd-item')];
    if (!items.length) return;
    let idx = items.findIndex((el) => el.classList.contains('selected'));
    if (e.key === 'ArrowDown') {
      e.preventDefault();
      if (idx >= 0) items[idx].classList.remove('selected');
      idx = (idx + 1) % items.length;
      items[idx].classList.add('selected');
      items[idx].scrollIntoView({ block: 'nearest' });
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      if (idx >= 0) items[idx].classList.remove('selected');
      idx = (idx - 1 + items.length) % items.length;
      items[idx].classList.add('selected');
      items[idx].scrollIntoView({ block: 'nearest' });
    } else if (e.key === 'Enter') {
      e.preventDefault();
      (items[idx >= 0 ? idx : 0])?.click();
    }
  });

  // Project Modal events
  document.getElementById('project-modal').addEventListener('click', (e) => {
    if (e.target.id === 'project-modal') document.getElementById('project-modal').classList.remove('open');
  });
  document.getElementById('proj-cancel').addEventListener('click', () => {
    document.getElementById('project-modal').classList.remove('open');
  });
  document.getElementById('proj-save').addEventListener('click', saveProjectModal);
  document.getElementById('proj-name-input').addEventListener('keydown', (e) => {
    if (e.key === 'Enter') saveProjectModal();
  });
  document.querySelectorAll('#proj-color-picker [data-color]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.projectModalColor = btn.dataset.color;
      document.querySelectorAll('#proj-color-picker [data-color]').forEach((b) =>
        b.classList.toggle('active', b === btn)
      );
    });
  });

  // Settings Modal events
  document.getElementById('btn-open-settings').addEventListener('click', openSettingsModal);
  document.getElementById('settings-close').addEventListener('click', () => {
    document.getElementById('settings-modal').classList.remove('open');
  });
  document.getElementById('settings-modal').addEventListener('click', (e) => {
    if (e.target.id === 'settings-modal') document.getElementById('settings-modal').classList.remove('open');
  });
  document.getElementById('settings-save').addEventListener('click', saveSettingsFromModal);

  document.getElementById('btn-req-notify').addEventListener('click', async () => {
    if (!('Notification' in window)) return;
    const perm = await Notification.requestPermission();
    document.getElementById('notify-perm-label').textContent =
      perm === 'granted' ? 'Thông báo trình duyệt: Đã bật' : 'Chưa được cấp quyền';
    if (perm === 'granted') showToast('Đã bật thông báo nhắc việc trình duyệt');
  });

  document.getElementById('btn-tg-test').addEventListener('click', async () => {
    const ok = await callTelegramApi('<b>Tino Task</b> kết nối Telegram thành công. Hệ thống nhắc việc đã sẵn sàng.');
    if (ok) showToast('Kết nối Telegram thành công');
  });

  document.getElementById('btn-tg-digest').addEventListener('click', sendTelegramDigest);

  // Backup Export / Import JSON
  document.getElementById('btn-export-json').addEventListener('click', () => {
    const payload = {
      exportedAt: new Date().toISOString(),
      projects: state.projects,
      settings: { ...state.settings, telegramBotToken: '' },
      tasks: state.tasks
    };
    const blob = new Blob([JSON.stringify(payload, null, 2)], { type: 'application/json' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = `tino-task-backup-${formatYmd()}.json`;
    a.click();
    showToast('Đã xuất file sao lưu JSON');
  });

  document.getElementById('btn-import-json').addEventListener('click', () => {
    document.getElementById('import-json-input').click();
  });

  document.getElementById('import-json-input').addEventListener('change', async (e) => {
    const file = e.target.files?.[0];
    if (!file) return;
    try {
      const text = await file.text();
      const data = JSON.parse(text);
      if (!Array.isArray(data.tasks)) throw new Error('File không đúng định dạng Tino Task');
      state.tasks = data.tasks;
      if (Array.isArray(data.projects) && data.projects.length) state.projects = data.projects;
      await store.replaceAll(state.tasks, { projects: state.projects, settings: state.settings });
      renderAll();
      showToast(`Đã khôi phục ${data.tasks.length} công việc`);
    } catch (err) {
      showToast(`Không thể nhập file: ${err.message}`);
    }
    e.target.value = '';
  });

  // Active Reminder Banner actions
  document.getElementById('rem-close').addEventListener('click', () => {
    document.getElementById('reminder-banner').classList.remove('open');
  });
  document.getElementById('rem-done').addEventListener('click', () => {
    const id = state.activeReminderTaskId;
    document.getElementById('reminder-banner').classList.remove('open');
    state.activeReminderTaskId = null;
    if (id) toggleTaskComplete(id);
  });
  document.getElementById('rem-snooze-15').addEventListener('click', () => snoozeActiveReminder(15));
  document.getElementById('rem-snooze-60').addEventListener('click', () => snoozeActiveReminder(60));

  // Global Keyboard Shortcuts
  document.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      openCmdPalette();
      return;
    }

    if (e.key === 'Escape') {
      closeCaptureModal();
      closeCmdPalette();
      document.getElementById('settings-modal').classList.remove('open');
      document.getElementById('project-modal').classList.remove('open');
      if (state.selectedTaskId) closeDrawer();
      return;
    }

    const tag = (e.target?.tagName || '').toLowerCase();
    if (['input', 'textarea', 'select'].includes(tag) || e.target?.isContentEditable) return;

    if (e.key.toLowerCase() === 'n') {
      e.preventDefault();
      openCaptureModal();
    } else if (e.key === '1') {
      state.view = 'kanban';
      renderAll();
    } else if (e.key === '2') {
      state.view = 'list';
      renderAll();
    } else if (e.key === '3') {
      state.view = 'calendar';
      renderAll();
    }
  });
}

/* ==========================================================================
   Bootstrap
   ========================================================================== */
function boot() {
  const savedTheme = localStorage.getItem('tino_task_theme') || 'dark';
  applyTheme(savedTheme);

  bindGlobalEvents();
  bindCaptureEvents();
  bindDrawerEvents();

  store.init({
    onConfig: (cfg) => {
      if (cfg.projects?.length) state.projects = cfg.projects;
      if (cfg.settings) state.settings = { ...DEFAULT_SETTINGS, ...cfg.settings };
      renderAll();
    },
    onTasks: (tasks) => {
      state.tasks = tasks;
      renderAll();
      if (state.selectedTaskId) {
        const current = state.tasks.find((t) => t.id === state.selectedTaskId);
        if (current) populateDrawer(current);
      }
    },
    onStatus: ({ status, text }) => {
      const dot = document.getElementById('sync-dot');
      const txt = document.getElementById('sync-text');
      if (dot) dot.className = `sync-dot ${status}`;
      if (txt) txt.textContent = text;
    }
  });

  // Active Reminder polling every 30s
  setInterval(checkDueReminders, 30000);
  setTimeout(checkDueReminders, 4000);

  // Register PWA Service Worker
  if ('serviceWorker' in navigator && location.protocol.startsWith('http')) {
    navigator.serviceWorker.register('./sw.js').catch(() => {});
  }
}

boot();
