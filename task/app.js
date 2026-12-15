import {
  TaskCloudStore,
  DEFAULT_PROJECTS,
  DEFAULT_DEPARTMENTS,
  DEFAULT_SETTINGS,
  formatYmd,
  formatHm,
  addDaysYmd,
  normalizeTask
} from './cloud.js';

const STATUS_META = [
  { id: 'pending', label: 'Chưa hoàn thành' },
  { id: 'blocked', label: 'Kẹt ở bộ phận' },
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
  departments: [...DEFAULT_DEPARTMENTS],
  settings: { ...DEFAULT_SETTINGS },

  nav: 'today', // today | inbox | stale | quick5 | blocked | done | archived | space:personal | space:company | project:<id>
  view: 'kanban', // kanban | list | calendar
  spaceFilter: 'all',
  onlyQuick: false,
  onlyHigh: false,
  searchQuery: '',

  calendarDate: new Date(new Date().getFullYear(), new Date().getMonth(), 1),
  selectedTaskId: null,
  inlineAddCol: null,
  dragTaskId: null,

  // Capture modal date/time values (driven by Custom DateTime Picker)
  captureDates: {
    deadlineDate: '',
    deadlineTime: '',
    assignedAtDate: '',
    assignedAtTime: '',
    expectedResultDate: '',
    expectedResultTime: ''
  },

  // Custom DateTime Picker state
  dtp: {
    open: false,
    title: 'Chọn ngày & giờ',
    viewMonth: new Date(new Date().getFullYear(), new Date().getMonth(), 1),
    selectedDate: '',
    selectedTime: '',
    onApply: null
  },

  // Clear-all confirm modal mode ('active' | 'archived')
  clearModalMode: 'active',

  // 5-Minute Sweep timer
  sweepSeconds: 300,
  sweepRunning: false,
  sweepInterval: null,
  sweepDoneCount: 0,

  // Reminder engine
  firedReminders: new Set(),
  activeReminderTaskId: null,

  // Project modal
  projectModalSpace: 'personal',
  projectModalEditId: null,
  projectModalColor: '#14b8a6'
};

/* ==========================================================================
   Utilities, Deadline Countdown & Sound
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

function getDaysUntilDeadline(ymd) {
  if (!ymd || !/^\d{4}-\d{2}-\d{2}$/.test(ymd)) return null;
  const today = formatYmd();
  const a = Date.UTC(Number(today.slice(0, 4)), Number(today.slice(5, 7)) - 1, Number(today.slice(8, 10)));
  const b = Date.UTC(Number(ymd.slice(0, 4)), Number(ymd.slice(5, 7)) - 1, Number(ymd.slice(8, 10)));
  return Math.round((b - a) / 86400000);
}

function formatDeadlineCountdown(ymd, time = '', isDone = false) {
  if (!ymd) return null;
  const diff = getDaysUntilDeadline(ymd);
  const [, m, d] = ymd.split('-');
  const datePart = `${d}/${m}${time ? ` ${time}` : ''}`;

  if (isDone) {
    return { text: `Hạn ${datePart}`, cls: '', daysLeft: diff };
  }
  if (diff < 0) {
    return { text: `Trễ ${Math.abs(diff)} ngày (${datePart})`, cls: 'overdue', daysLeft: diff };
  }
  if (diff === 0) {
    return { text: `Hạn hôm nay${time ? ` · ${time}` : ''}`, cls: 'stale-warn', daysLeft: 0 };
  }
  if (diff === 1) {
    return { text: `Còn 1 ngày (${datePart})`, cls: 'stale-warn', daysLeft: 1 };
  }
  if (diff <= 3) {
    return { text: `Còn ${diff} ngày (${datePart})`, cls: 'today', daysLeft: diff };
  }
  return { text: `Còn ${diff} ngày (${datePart})`, cls: '', daysLeft: diff };
}

function formatDateTimeVi(ymd, hm = '') {
  if (!ymd) return '';
  const today = formatYmd();
  const tomorrow = addDaysYmd(1);
  const yesterday = addDaysYmd(-1);
  let label = ymd;
  if (ymd === today) label = 'Hôm nay';
  else if (ymd === tomorrow) label = 'Ngày mai';
  else if (ymd === yesterday) label = 'Hôm qua';
  else if (/^\d{4}-\d{2}-\d{2}$/.test(ymd)) {
    const [y, m, d] = ymd.split('-');
    label = `${d}/${m}/${y}`;
  }
  return hm ? `${label} · ${hm}` : label;
}

function formatTimestampFull(ts) {
  if (!ts) return 'Chưa rõ';
  const d = new Date(ts);
  const dd = String(d.getDate()).padStart(2, '0');
  const mm = String(d.getMonth() + 1).padStart(2, '0');
  const yy = d.getFullYear();
  const hh = String(d.getHours()).padStart(2, '0');
  const mi = String(d.getMinutes()).padStart(2, '0');
  return `${hh}:${mi} · ${dd}/${mm}/${yy}`;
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

function getStaleDays(task) {
  if (!task || task.status === 'done' || task.archived) return 0;
  const ref = Number(task.lastTouchedAt || task.updatedAt || task.createdAt || Date.now());
  return Math.max(0, Math.floor((Date.now() - ref) / 86400000));
}

function isStale(task) {
  return !task.archived && task.status !== 'done' && getStaleDays(task) >= (state.settings.staleWarnDays || 2);
}

function isOverdue(task) {
  if (!task.deadlineDate || task.status === 'done' || task.archived) return false;
  const diff = getDaysUntilDeadline(task.deadlineDate);
  return diff !== null && diff < 0;
}

function nextRecurringDate(currentYmd, recurrence) {
  const base = currentYmd ? new Date(`${currentYmd}T09:00:00`) : new Date();
  if (recurrence === 'daily') base.setDate(base.getDate() + 1);
  else if (recurrence === 'weekdays') {
    do { base.setDate(base.getDate() + 1); } while (base.getDay() === 0 || base.getDay() === 6);
  } else if (recurrence === 'weekly') base.setDate(base.getDate() + 7);
  else if (recurrence === 'monthly') base.setMonth(base.getMonth() + 1);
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
    } else {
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
    const angle = (Math.PI * 2 * i) / 8 + Math.random() * 0.3;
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
   Custom Date & Time Picker Engine (Zero Native Browser Date/Time Forms!)
   ========================================================================== */
function initDateTimePickerOptions() {
  const hourSel = document.getElementById('dtp-hour');
  const minSel = document.getElementById('dtp-minute');
  hourSel.innerHTML = `<option value="">--</option>` +
    Array.from({ length: 24 }, (_, i) => {
      const v = String(i).padStart(2, '0');
      return `<option value="${v}">${v}</option>`;
    }).join('');
  minSel.innerHTML = `<option value="">--</option>` +
    Array.from({ length: 12 }, (_, i) => {
      const v = String(i * 5).padStart(2, '0');
      return `<option value="${v}">${v}</option>`;
    }).join('');
}

function updateTriggerButton(el, dateVal, timeVal, placeholder, { highlightDeadline = false } = {}) {
  if (!el) return;
  const valSpan = el.querySelector('.dt-val');
  el.classList.remove('has-value', 'is-overdue');

  if (!dateVal) {
    valSpan.innerHTML = `<span class="dt-placeholder">${esc(placeholder)}</span>`;
    return;
  }

  el.classList.add('has-value');
  if (highlightDeadline) {
    const cd = formatDeadlineCountdown(dateVal, timeVal);
    if (cd?.cls === 'overdue') el.classList.add('is-overdue');
    valSpan.textContent = cd ? cd.text : formatDateTimeVi(dateVal, timeVal);
  } else {
    valSpan.textContent = formatDateTimeVi(dateVal, timeVal);
  }
}

function renderDtpCalendar() {
  const { viewMonth, selectedDate, selectedTime } = state.dtp;
  const year = viewMonth.getFullYear();
  const month = viewMonth.getMonth();
  const label = new Intl.DateTimeFormat('vi-VN', { month: 'long', year: 'numeric' }).format(viewMonth);
  document.getElementById('dtp-month-label').textContent = label;

  const first = new Date(year, month, 1);
  const startDow = (first.getDay() + 6) % 7;
  const start = new Date(year, month, 1 - startDow);
  const todayStr = formatYmd();

  const cells = [];
  for (let i = 0; i < 42; i++) {
    const d = new Date(start);
    d.setDate(start.getDate() + i);
    const ymd = formatYmd(d);
    const cls = [
      'dtp-day',
      d.getMonth() !== month ? 'other' : '',
      ymd === todayStr ? 'today' : '',
      ymd === selectedDate ? 'selected' : ''
    ].filter(Boolean).join(' ');
    cells.push(`<button type="button" class="${cls}" data-dtp-day="${ymd}">${d.getDate()}</button>`);
  }

  const grid = document.getElementById('dtp-days-grid');
  grid.innerHTML = cells.join('');
  grid.querySelectorAll('[data-dtp-day]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.dtp.selectedDate = btn.dataset.dtpDay;
      const dObj = new Date(`${btn.dataset.dtpDay}T09:00:00`);
      state.dtp.viewMonth = new Date(dObj.getFullYear(), dObj.getMonth(), 1);
      renderDtpCalendar();
    });
  });

  // Sync hour/minute selects
  const [hh, mm] = (selectedTime || '').split(':');
  const hSel = document.getElementById('dtp-hour');
  const mSel = document.getElementById('dtp-minute');
  hSel.value = hh || '';
  if (mm && !Array.from(mSel.options).some((o) => o.value === mm)) {
    const opt = document.createElement('option');
    opt.value = mm;
    opt.textContent = mm;
    mSel.appendChild(opt);
  }
  mSel.value = mm || '';
}

function openDateTimePicker({ anchorEl, title = 'Chọn ngày & giờ', date = '', time = '', onApply }) {
  const baseDate = date && /^\d{4}-\d{2}-\d{2}$/.test(date) ? new Date(`${date}T09:00:00`) : new Date();
  state.dtp = {
    open: true,
    title,
    viewMonth: new Date(baseDate.getFullYear(), baseDate.getMonth(), 1),
    selectedDate: date || '',
    selectedTime: time || '',
    onApply
  };

  document.getElementById('dtp-title').textContent = title;
  renderDtpCalendar();

  const pop = document.getElementById('dtp-popover');
  const backdrop = document.getElementById('dtp-backdrop');

  // Position smartly inside desktop viewport
  if (window.innerWidth > 768 && anchorEl) {
    const rect = anchorEl.getBoundingClientRect();
    const popW = 320;
    const popH = 440;
    let left = rect.left;
    if (left + popW > window.innerWidth - 14) {
      left = Math.max(14, window.innerWidth - popW - 14);
    }
    let top = rect.bottom + 8;
    if (top + popH > window.innerHeight - 14) {
      top = Math.max(14, rect.top - popH - 8);
    }
    pop.style.left = `${left}px`;
    pop.style.top = `${top}px`;
  } else {
    pop.style.left = '';
    pop.style.top = '';
  }

  backdrop.classList.add('open');
  pop.classList.add('open');
  if (window.lucide) window.lucide.createIcons();
}

function closeDateTimePicker() {
  state.dtp.open = false;
  document.getElementById('dtp-backdrop').classList.remove('open');
  document.getElementById('dtp-popover').classList.remove('open');
}

function bindDateTimePickerEvents() {
  initDateTimePickerOptions();
  document.getElementById('dtp-backdrop').addEventListener('click', closeDateTimePicker);
  document.getElementById('dtp-close').addEventListener('click', closeDateTimePicker);

  document.getElementById('dtp-prev-month').addEventListener('click', () => {
    const m = state.dtp.viewMonth;
    state.dtp.viewMonth = new Date(m.getFullYear(), m.getMonth() - 1, 1);
    renderDtpCalendar();
  });

  document.getElementById('dtp-next-month').addEventListener('click', () => {
    const m = state.dtp.viewMonth;
    state.dtp.viewMonth = new Date(m.getFullYear(), m.getMonth() + 1, 1);
    renderDtpCalendar();
  });

  document.querySelectorAll('[data-dtp-preset]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const p = btn.dataset.dtpPreset;
      let target = formatYmd();
      if (p === 'tomorrow') target = addDaysYmd(1);
      else if (p === 'plus3') target = addDaysYmd(3);
      else if (p === 'nextweek') target = addDaysYmd(7);
      else if (p === 'weekend') {
        const now = new Date();
        const daysToSat = (6 - now.getDay() + 7) % 7 || 7;
        target = addDaysYmd(daysToSat);
      }
      state.dtp.selectedDate = target;
      const d = new Date(`${target}T09:00:00`);
      state.dtp.viewMonth = new Date(d.getFullYear(), d.getMonth(), 1);
      renderDtpCalendar();
    });
  });

  const syncTimeFromSelects = () => {
    const h = document.getElementById('dtp-hour').value;
    const m = document.getElementById('dtp-minute').value;
    if (h) {
      const mm = m || '00';
      document.getElementById('dtp-minute').value = mm;
      state.dtp.selectedTime = `${h}:${mm}`;
      if (!state.dtp.selectedDate) state.dtp.selectedDate = formatYmd();
    } else {
      state.dtp.selectedTime = '';
    }
    renderDtpCalendar();
  };

  document.getElementById('dtp-hour').addEventListener('change', syncTimeFromSelects);
  document.getElementById('dtp-minute').addEventListener('change', syncTimeFromSelects);

  document.getElementById('dtp-clear-time').addEventListener('click', () => {
    state.dtp.selectedTime = '';
    renderDtpCalendar();
  });

  document.querySelectorAll('[data-dtp-time]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const val = btn.dataset.dtpTime === 'now' ? formatHm() : btn.dataset.dtpTime;
      state.dtp.selectedTime = val;
      if (!state.dtp.selectedDate) state.dtp.selectedDate = formatYmd();
      renderDtpCalendar();
    });
  });

  document.getElementById('dtp-clear-all').addEventListener('click', () => {
    state.dtp.onApply?.('', '');
    closeDateTimePicker();
  });

  document.getElementById('dtp-apply').addEventListener('click', () => {
    const finalDate = state.dtp.selectedDate || (state.dtp.selectedTime ? formatYmd() : '');
    state.dtp.onApply?.(finalDate, finalDate ? state.dtp.selectedTime : '');
    closeDateTimePicker();
  });
}

/* ==========================================================================
   Smart Quick-Capture Parser
   ========================================================================== */
function parseQuickInput(raw) {
  let text = String(raw || '').trim();
  const parsed = { title: text, duration: null, priority: null, deadlineDate: null, space: null };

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

  if (/(^|\s)!(gấp|gap|khẩn|khan|1)\b/i.test(text)) {
    parsed.priority = 'urgent';
    text = text.replace(/(^|\s)!(gấp|gap|khẩn|khan|1)\b/gi, ' ');
  } else if (/(^|\s)!(cao|high|2)\b/i.test(text)) {
    parsed.priority = 'high';
    text = text.replace(/(^|\s)!(cao|high|2)\b/gi, ' ');
  }

  if (/(^|\s)#(canhan|cánhân|cn)\b/i.test(text)) {
    parsed.space = 'personal';
    text = text.replace(/(^|\s)#(canhan|cánhân|cn)\b/gi, ' ');
  } else if (/(^|\s)#(congty|côngty|cty)\b/i.test(text)) {
    parsed.space = 'company';
    text = text.replace(/(^|\s)#(congty|côngty|cty)\b/gi, ' ');
  }

  if (/(^|\s)(hôm nay|homnay|today)\b/i.test(text)) {
    parsed.deadlineDate = formatYmd();
    text = text.replace(/(^|\s)(hôm nay|homnay|today)\b/gi, ' ');
  } else if (/(^|\s)(ngày mai|ngaymai|mai|tomorrow)\b/i.test(text)) {
    parsed.deadlineDate = addDaysYmd(1);
    text = text.replace(/(^|\s)(ngày mai|ngaymai|mai|tomorrow)\b/gi, ' ');
  }

  parsed.title = text.replace(/\s+/g, ' ').trim();
  return parsed;
}

/* ==========================================================================
   Task Mutations (Firebase First)
   ========================================================================== */
function getDefaultSpaceForCurrentNav() {
  if (state.nav === 'space:personal') return 'personal';
  if (state.nav === 'space:company') return 'company';
  if (state.nav.startsWith('project:')) {
    const p = state.projects.find((x) => x.id === state.nav.slice(8));
    if (p) return p.space;
  }
  if (state.spaceFilter !== 'all') return state.spaceFilter;
  return 'company';
}

function createTask(payload) {
  const now = Date.now();
  const space = payload.space || getDefaultSpaceForCurrentNav();
  const defaultProj = state.projects.find((p) => p.space === space)?.id || '';
  const status = payload.blockedDept && (!payload.status || payload.status === 'pending')
    ? 'blocked'
    : (payload.status || 'pending');

  const task = normalizeTask({
    id: uid('t'),
    title: String(payload.title || '').trim(),
    space,
    projectId: payload.projectId || defaultProj,
    status,
    isInbox: Boolean(payload.isInbox ?? (state.nav === 'inbox')),
    priority: payload.priority || 'medium',
    duration: payload.duration || '15m',
    deadlineDate: payload.deadlineDate || '',
    deadlineTime: payload.deadlineTime || '',
    assignedBy: String(payload.assignedBy || '').trim(),
    assignedAtDate: payload.assignedAtDate || formatYmd(),
    assignedAtTime: payload.assignedAtTime || formatHm(),
    department: String(payload.department || '').trim(),
    progressNote: String(payload.progressNote || '').trim(),
    blockedDept: String(payload.blockedDept || '').trim(),
    expectedResultDate: payload.expectedResultDate || '',
    expectedResultTime: payload.expectedResultTime || '',
    recurrence: payload.recurrence || 'none',
    notes: String(payload.notes || ''),
    subtasks: Array.isArray(payload.subtasks) ? payload.subtasks : [],
    createdAt: now,
    updatedAt: now,
    lastTouchedAt: now,
    completedAt: status === 'done' ? now : null,
    archived: false,
    archivedAt: null,
    activity: [{
      at: now,
      text: payload.department
        ? `Tạo việc & giao tới bộ phận ${payload.department}`
        : 'Tạo công việc mới'
    }]
  });

  if (!task || !task.title) return null;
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

  const next = normalizeTask({
    ...prev,
    ...patch,
    updatedAt: now,
    lastTouchedAt: touch ? now : (prev.lastTouchedAt || now),
    activity
  });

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
    const completedAt = Date.now();
    playSound('check');
    spawnSparks(anchorEl);
    updateTask(
      id,
      { status: 'done', completedAt, isInbox: false },
      { logText: `Hoàn thành lúc ${formatTimestampFull(completedAt)}` }
    );

    if (state.nav === 'quick5' && task.duration === '5m') {
      state.sweepDoneCount += 1;
    }

    if (task.recurrence && task.recurrence !== 'none') {
      const nextDate = nextRecurringDate(task.deadlineDate || formatYmd(), task.recurrence);
      createTask({
        ...task,
        status: 'pending',
        isInbox: false,
        deadlineDate: nextDate,
        assignedAtDate: formatYmd(),
        assignedAtTime: formatHm(),
        subtasks: (task.subtasks || []).map((s) => ({ ...s, id: uid('st'), done: false })),
        completedAt: null
      });
      showToast(`Đã xong (${formatHm(new Date(completedAt))})! Đã tự tạo lịch lặp mới (${formatDateTimeVi(nextDate)})`);
    } else {
      showToast(`Đã hoàn thành lúc ${formatHm(new Date(completedAt))}: ${task.title}`, {
        undoFn: () => {
          updateTask(id, { status: prevSnapshot.status, completedAt: null }, { logText: 'Mở lại công việc' });
        }
      });
    }
  } else {
    updateTask(id, { status: 'pending', completedAt: null }, { logText: 'Mở lại sang Chưa hoàn thành' });
    showToast('Đã mở lại công việc');
  }
}

function archiveTaskById(id) {
  const task = state.tasks.find((t) => t.id === id);
  if (!task) return;
  const now = Date.now();
  updateTask(id, { archived: true, archivedAt: now }, { logText: 'Chuyển vào Lưu trữ (Archived)' });
  if (state.selectedTaskId === id) closeDrawer();
  showToast(`Đã chuyển vào Lưu trữ: ${task.title}`, {
    undoFn: () => {
      updateTask(id, { archived: false, archivedAt: null }, { logText: 'Khôi phục từ Lưu trữ' });
    }
  });
}

function restoreTaskById(id) {
  const task = state.tasks.find((t) => t.id === id);
  if (!task) return;
  updateTask(id, { archived: false, archivedAt: null }, { logText: 'Khôi phục từ Lưu trữ (Archived)' });
  showToast(`Đã khôi phục: ${task.title}`);
}

function deleteTaskPermanently(id) {
  const task = state.tasks.find((t) => t.id === id);
  if (!task) return;
  const backup = { ...task };
  state.tasks = state.tasks.filter((t) => t.id !== id);
  store.deleteTask(id);
  if (state.selectedTaskId === id) closeDrawer();
  renderAll();
  showToast(`Đã xóa vĩnh viễn: ${backup.title}`, {
    undoFn: () => {
      state.tasks = [backup, ...state.tasks];
      store.saveTask(backup);
      renderAll();
    }
  });
}

/* ==========================================================================
   Filtering & Sorting
   ========================================================================== */
function getActiveTasks() {
  return state.tasks.filter((t) => !t.archived);
}

function getBaseNavTasks() {
  const nonArchived = getActiveTasks();
  const openTasks = nonArchived.filter((t) => t.status !== 'done');
  const todayStr = formatYmd();

  if (state.nav === 'archived') {
    return state.tasks
      .filter((t) => t.archived)
      .sort((a, b) => (b.archivedAt || b.updatedAt || 0) - (a.archivedAt || a.updatedAt || 0));
  }
  if (state.nav === 'done') {
    return nonArchived
      .filter((t) => t.status === 'done')
      .sort((a, b) => (b.completedAt || b.updatedAt || 0) - (a.completedAt || a.updatedAt || 0));
  }
  if (state.nav === 'today') {
    return nonArchived.filter((t) => {
      if (t.status === 'done') {
        return t.completedAt && formatYmd(new Date(t.completedAt)) === todayStr;
      }
      const diff = getDaysUntilDeadline(t.deadlineDate);
      return t.status === 'blocked' || (diff !== null && diff <= 2) || !t.deadlineDate;
    });
  }
  if (state.nav === 'inbox') {
    return openTasks.filter((t) => t.isInbox);
  }
  if (state.nav === 'stale') {
    return openTasks.filter((t) => isStale(t)).sort((a, b) => getStaleDays(b) - getStaleDays(a));
  }
  if (state.nav === 'quick5') {
    return openTasks.filter((t) => t.duration === '5m');
  }
  if (state.nav === 'blocked') {
    return openTasks.filter((t) => t.status === 'blocked' || (t.blockedDept && t.blockedDept.trim()));
  }
  if (state.nav === 'space:personal') {
    return nonArchived.filter((t) => t.space === 'personal');
  }
  if (state.nav === 'space:company') {
    return nonArchived.filter((t) => t.space === 'company');
  }
  if (state.nav.startsWith('project:')) {
    return nonArchived.filter((t) => t.projectId === state.nav.slice(8));
  }
  return nonArchived;
}

function getFilteredTasks() {
  let list = getBaseNavTasks();
  const isSpaceLocked = state.nav.startsWith('space:') || state.nav.startsWith('project:');
  if (!isSpaceLocked && state.spaceFilter !== 'all') {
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
      (t.department || '').toLowerCase().includes(q) ||
      (t.blockedDept || '').toLowerCase().includes(q) ||
      (t.assignedBy || '').toLowerCase().includes(q) ||
      (t.progressNote || '').toLowerCase().includes(q) ||
      (t.notes || '').toLowerCase().includes(q)
    );
  }

  if (state.nav === 'done' || state.nav === 'archived') {
    return list;
  }

  return [...list].sort((a, b) => {
    if (a.status === 'done' && b.status !== 'done') return 1;
    if (a.status !== 'done' && b.status === 'done') return -1;
    const da = getDaysUntilDeadline(a.deadlineDate);
    const db = getDaysUntilDeadline(b.deadlineDate);
    const va = da === null ? 999 : da;
    const vb = db === null ? 999 : db;
    if (va !== vb) return va - vb;
    const prA = PRIORITY_RANK[a.priority] ?? 2;
    const prB = PRIORITY_RANK[b.priority] ?? 2;
    if (prA !== prB) return prA - prB;
    return (b.updatedAt || 0) - (a.updatedAt || 0);
  });
}

/* ==========================================================================
   Rendering: Sidebar, Topbar & Datalist
   ========================================================================== */
function syncDepartmentDatalist() {
  const dl = document.getElementById('dept-datalist');
  if (!dl) return;
  const set = new Set([...state.departments]);
  state.tasks.forEach((t) => {
    if (t.department) set.add(t.department);
    if (t.blockedDept) set.add(t.blockedDept);
  });
  dl.innerHTML = [...set].map((d) => `<option value="${esc(d)}"></option>`).join('');
}

function renderSidebar() {
  const nonArchived = getActiveTasks();
  const open = nonArchived.filter((t) => t.status !== 'done');
  const archived = state.tasks.filter((t) => t.archived);

  const todayCount = open.filter((t) => {
    const diff = getDaysUntilDeadline(t.deadlineDate);
    return t.status === 'blocked' || (diff !== null && diff <= 2) || !t.deadlineDate;
  }).length;
  const inboxCount = open.filter((t) => t.isInbox).length;
  const staleCount = open.filter((t) => isStale(t)).length;
  const quick5Count = open.filter((t) => t.duration === '5m').length;
  const blockedCount = open.filter((t) => t.status === 'blocked' || (t.blockedDept && t.blockedDept.trim())).length;
  const doneCount = nonArchived.filter((t) => t.status === 'done').length;

  document.getElementById('badge-today').textContent = todayCount;
  document.getElementById('badge-inbox').textContent = inboxCount;
  document.getElementById('badge-stale').textContent = staleCount;
  document.getElementById('badge-quick5').textContent = quick5Count;
  document.getElementById('badge-blocked').textContent = blockedCount;
  document.getElementById('badge-done').textContent = doneCount;
  document.getElementById('badge-archived').textContent = archived.length;

  // Menu 1: Cá nhân
  const personalCount = open.filter((t) => t.space === 'personal').length;
  const pProjects = state.projects.filter((p) => p.space === 'personal');
  document.getElementById('nav-personal-list').innerHTML = `
    <button class="nav-item ${state.nav === 'space:personal' ? 'active' : ''}" data-nav="space:personal">
      <span class="nav-left"><i data-lucide="user"></i><span class="nav-title">Tất cả Cá nhân</span></span>
      <span class="nav-badge">${personalCount}</span>
    </button>
    ${pProjects.map((p) => renderProjectNavItem(p, open)).join('')}
  `;

  // Menu 2: Công ty
  const companyCount = open.filter((t) => t.space === 'company').length;
  const cProjects = state.projects.filter((p) => p.space === 'company');
  document.getElementById('nav-company-list').innerHTML = `
    <button class="nav-item ${state.nav === 'space:company' ? 'active' : ''}" data-nav="space:company">
      <span class="nav-left"><i data-lucide="briefcase"></i><span class="nav-title">Tất cả Công ty</span></span>
      <span class="nav-badge">${companyCount}</span>
    </button>
    ${cProjects.map((p) => renderProjectNavItem(p, open)).join('')}
  `;

  document.querySelectorAll('[data-nav]').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.nav === state.nav);
  });
  document.querySelectorAll('[data-mob-nav]').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.mobNav === state.nav);
  });
}

function renderProjectNavItem(proj, openTasks) {
  const count = openTasks.filter((t) => t.projectId === proj.id).length;
  const isActive = state.nav === `project:${proj.id}`;
  return `
    <div class="nav-item ${isActive ? 'active' : ''}" data-nav="project:${esc(proj.id)}" role="button" tabindex="0">
      <span class="nav-left">
        <span class="nav-project-dot" style="background:${esc(proj.color)}"></span>
        <span class="nav-title">${esc(proj.name)}</span>
      </span>
      <span class="nav-badge hide-on-hover">${count}</span>
      <span class="nav-item-actions">
        <button type="button" class="mini-icon-btn" data-edit-project="${esc(proj.id)}" title="Đổi tên"><i data-lucide="pencil"></i></button>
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
  else if (state.nav === 'blocked') title = 'Đang kẹt ở bộ phận';
  else if (state.nav === 'done') title = 'Đã hoàn thành';
  else if (state.nav === 'archived') title = 'Lưu trữ (Archived)';
  else if (state.nav === 'space:personal') { title = 'Không gian Cá nhân'; spaceMode = 'personal'; }
  else if (state.nav === 'space:company') { title = 'Không gian Công ty'; spaceMode = 'company'; }
  else if (state.nav.startsWith('project:')) {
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

  document.querySelectorAll('.view-tab').forEach((tab) => {
    tab.classList.toggle('active', tab.dataset.view === state.view);
  });

  const isSpaceLocked = state.nav.startsWith('space:') || state.nav.startsWith('project:');
  document.querySelectorAll('[data-space-filter]').forEach((btn) => {
    btn.style.display = isSpaceLocked ? 'none' : 'inline-flex';
    btn.classList.toggle('active', btn.dataset.spaceFilter === state.spaceFilter);
  });

  document.getElementById('btn-filter-quick').classList.toggle('active', state.onlyQuick);
  document.getElementById('btn-filter-priority').classList.toggle('active', state.onlyHigh);
}

/* ==========================================================================
   Rendering: Task Chips, Cards & Rows (Operational Delegation & Deadline)
   ========================================================================== */
function renderMetaChips(task, { showSpace = true } = {}) {
  const chips = [];
  const isDone = task.status === 'done';

  if (showSpace) {
    const dotClass = task.space === 'personal' ? 'personal' : 'company';
    const proj = state.projects.find((p) => p.id === task.projectId);
    chips.push(
      `<span class="chip"><span class="space-dot ${dotClass}"></span>${esc(proj ? proj.name : (task.space === 'personal' ? 'Cá nhân' : 'Công ty'))}</span>`
    );
  }

  // Deadline countdown chip
  if (task.deadlineDate) {
    const cd = formatDeadlineCountdown(task.deadlineDate, task.deadlineTime, isDone);
    if (cd) {
      chips.push(`<span class="chip mono ${cd.cls}"><i data-lucide="alarm-clock"></i>${esc(cd.text)}</span>`);
    }
  }

  // Blocked department chip (high visibility!)
  if (task.status === 'blocked' || (task.blockedDept && task.blockedDept.trim() && !isDone)) {
    const bName = task.blockedDept || task.department || 'Chưa rõ bộ phận';
    chips.push(`<span class="chip stale-crit"><i data-lucide="alert-triangle"></i>Kẹt: ${esc(bName)}</span>`);
  } else if (task.department) {
    chips.push(`<span class="chip person-me"><i data-lucide="building-2"></i>BP: ${esc(task.department)}</span>`);
  }

  if (task.assignedBy) {
    chips.push(`<span class="chip"><i data-lucide="user-plus"></i>Giao: ${esc(task.assignedBy)}${task.assignedAtTime ? ` (${esc(task.assignedAtTime)})` : ''}</span>`);
  }

  if (task.expectedResultDate && !isDone) {
    chips.push(`<span class="chip mono"><i data-lucide="calendar-check"></i>KQ: ${esc(formatDateTimeVi(task.expectedResultDate, task.expectedResultTime))}</span>`);
  }

  if (task.duration === '5m' && !isDone) {
    chips.push(`<span class="chip quick mono"><i data-lucide="zap"></i>≤ 5p</span>`);
  }

  if (Array.isArray(task.subtasks) && task.subtasks.length > 0) {
    const doneSub = task.subtasks.filter((s) => s.done).length;
    chips.push(`<span class="chip mono"><i data-lucide="check-square"></i>${doneSub}/${task.subtasks.length}</span>`);
  }

  // Completion timestamp when done
  if (isDone && task.completedAt) {
    chips.push(`<span class="chip mono" style="color:var(--semantic-positive);border-color:rgba(76,195,138,0.28);background:var(--semantic-positive-soft);"><i data-lucide="check-circle-2"></i>Xong lúc ${esc(formatTimestampFull(task.completedAt))}</span>`);
  }

  // Archived timestamp
  if (task.archived && task.archivedAt) {
    chips.push(`<span class="chip mono"><i data-lucide="archive"></i>Lưu trữ ${esc(formatTimestampFull(task.archivedAt))}</span>`);
  }

  const staleDays = getStaleDays(task);
  if (!isDone && !task.archived && staleDays >= (state.settings.staleWarnDays || 2)) {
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
      ${task.progressNote ? `<div class="card-progress-note">Tiến độ: ${esc(task.progressNote)}</div>` : ''}
      <div class="task-card-meta">
        ${renderMetaChips(task, { showSpace: !state.nav.startsWith('project:') })}
      </div>
    </article>
  `;
}

function renderTaskRow(task, { mode = 'default' } = {}) {
  const isDone = task.status === 'done';
  const isSelected = state.selectedTaskId === task.id;
  return `
    <div class="task-row ${isDone ? 'is-done' : ''} ${isSelected ? 'selected' : ''}" data-task-id="${esc(task.id)}">
      <div class="row-left">
        ${mode !== 'archived' ? `
          <button type="button" class="task-check ${isDone ? 'checked' : ''}" data-toggle-done="${esc(task.id)}" aria-label="Đánh dấu hoàn thành">
            <i data-lucide="check"></i>
          </button>
        ` : `<i data-lucide="archive" style="width:16px;height:16px;color:var(--text-muted);margin-top:2px;flex-shrink:0;"></i>`}
        <span class="priority-dot ${esc(task.priority || 'medium')}" title="Ưu tiên: ${esc(PRIORITY_LABELS[task.priority] || 'Trung bình')}"></span>
        <div style="min-width:0;flex:1;">
          <div class="row-title">${esc(task.title)}</div>
          ${(task.progressNote || task.assignedBy || task.completedAt) ? `
            <div class="meta-detail-line">
              ${task.progressNote ? `<span>Tiến độ: <strong>${esc(task.progressNote)}</strong></span>` : ''}
              ${task.assignedBy ? `<span>Giao bởi: ${esc(task.assignedBy)} (${esc(formatDateTimeVi(task.assignedAtDate, task.assignedAtTime))})</span>` : ''}
              ${mode === 'done' && task.completedAt ? `<span style="color:var(--semantic-positive);">Hoàn thành lúc: <strong>${esc(formatTimestampFull(task.completedAt))}</strong></span>` : ''}
            </div>
          ` : ''}
        </div>
      </div>

      <div class="row-right">
        ${renderMetaChips(task, { showSpace: !state.nav.startsWith('project:') })}
        ${mode === 'stale' ? `
          <div class="stale-actions">
            <button type="button" class="stale-act-btn primary" data-stale-today="${esc(task.id)}">Làm hôm nay</button>
            <button type="button" class="stale-act-btn" data-stale-snooze="${esc(task.id)}">Dời mai</button>
            <button type="button" class="stale-act-btn" data-row-archive="${esc(task.id)}">Lưu trữ</button>
          </div>
        ` : ''}
        ${mode === 'blocked' ? `
          <div class="stale-actions">
            <button type="button" class="stale-act-btn primary" data-unblock-task="${esc(task.id)}">Đã gỡ kẹt</button>
            <button type="button" class="stale-act-btn" data-copy-dept-msg="${esc(task.id)}">Copy tin nhắc</button>
          </div>
        ` : ''}
        ${mode === 'done' ? `
          <div class="stale-actions">
            <button type="button" class="stale-act-btn" data-toggle-done="${esc(task.id)}">Mở lại</button>
            <button type="button" class="stale-act-btn" data-row-archive="${esc(task.id)}">Lưu trữ</button>
          </div>
        ` : ''}
        ${mode === 'archived' ? `
          <div class="stale-actions">
            <button type="button" class="stale-act-btn primary" data-row-restore="${esc(task.id)}">Khôi phục</button>
            <button type="button" class="stale-act-btn" data-row-perm-delete="${esc(task.id)}">Xóa hẳn</button>
          </div>
        ` : ''}
      </div>
    </div>
  `;
}

/* ==========================================================================
   Rendering: Workspace Views
   ========================================================================== */
function renderTodaySummaryStrip() {
  const open = getActiveTasks().filter((t) => t.status !== 'done');
  const overdueCount = open.filter((t) => isOverdue(t)).length;
  const dueSoonCount = open.filter((t) => {
    const d = getDaysUntilDeadline(t.deadlineDate);
    return d !== null && d >= 0 && d <= 2;
  }).length;
  const blockedCount = open.filter((t) => t.status === 'blocked').length;
  const quickCount = open.filter((t) => t.duration === '5m').length;

  return `
    <div class="summary-strip">
      <div class="stat-card" data-jump-nav="today">
        <div class="stat-card-top"><span>Trễ / Sắp tới Deadline</span><i data-lucide="alarm-clock"></i></div>
        <div class="stat-card-num ${overdueCount > 0 ? 'danger' : (dueSoonCount > 0 ? 'warn' : 'positive')}">${overdueCount + dueSoonCount}</div>
        <div class="stat-card-sub">${overdueCount > 0 ? `${overdueCount} trễ hạn · ${dueSoonCount} sắp tới` : `${dueSoonCount} việc còn ≤ 2 ngày`}</div>
      </div>
      <div class="stat-card" data-jump-nav="blocked">
        <div class="stat-card-top"><span>Đang kẹt ở bộ phận</span><i data-lucide="building-2"></i></div>
        <div class="stat-card-num ${blockedCount > 0 ? 'danger' : ''}">${blockedCount}</div>
        <div class="stat-card-sub">Theo dõi điểm nghẽn & KQ</div>
      </div>
      <div class="stat-card" data-jump-nav="stale">
        <div class="stat-card-top"><span>Bị bỏ quên (Radar)</span><i data-lucide="radar"></i></div>
        <div class="stat-card-num ${open.filter(isStale).length > 0 ? 'warn' : ''}">${open.filter(isStale).length}</div>
        <div class="stat-card-sub">Yên ắng ≥ ${state.settings.staleWarnDays || 2} ngày</div>
      </div>
      <div class="stat-card" data-jump-nav="quick5">
        <div class="stat-card-top"><span>Việc nhỏ ≤ 5 phút</span><i data-lucide="zap"></i></div>
        <div class="stat-card-num ${quickCount > 0 ? 'quick' : ''}">${quickCount}</div>
        <div class="stat-card-sub">Gom dọn sạch một lượt</div>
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
          <p>Hiện còn <strong>${quickTasks.length}</strong> việc nhỏ làm trong vài phút. Bật đồng hồ và tích nhanh từng việc để giải phóng đầu óc. Phiên này đã dọn: <strong class="mono">${state.sweepDoneCount}</strong> việc.</p>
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

function renderBlockedView(tasks) {
  if (tasks.length === 0) {
    return `
      <div class="empty-state view-animate">
        <div class="empty-icon"><i data-lucide="check-circle-2"></i></div>
        <h3>Không có công việc nào đang bị kẹt</h3>
        <p>Tất cả bộ phận đều đang trôi chảy. Nếu có việc bị tắc ở bộ phận nào, hãy chuyển trạng thái sang "Kẹt ở bộ phận".</p>
      </div>
    `;
  }

  const groups = new Map();
  tasks.forEach((t) => {
    const dept = (t.blockedDept || t.department || '').trim() || 'Chưa ghi tên bộ phận';
    if (!groups.has(dept)) groups.set(dept, []);
    groups.get(dept).push(t);
  });

  return `
    <div class="view-animate">
      ${[...groups.entries()].map(([dept, items]) => `
        <section class="person-card">
          <div class="person-card-head">
            <div class="person-name-wrap">
              <div class="person-avatar">${esc(dept.slice(0, 2).toUpperCase())}</div>
              <div>
                <div style="font-size:14px;font-weight:600;">Bộ phận: ${esc(dept)}</div>
                <div style="font-size:12px;color:var(--text-muted);">${items.length} công việc đang vướng tại đây</div>
              </div>
            </div>
            <span class="chip stale-crit"><i data-lucide="alert-triangle"></i>Đang kẹt</span>
          </div>
          <div class="list-rows">
            ${items.map((t) => renderTaskRow(t, { mode: 'blocked' })).join('')}
          </div>
        </section>
      `).join('')}
    </div>
  `;
}

function renderKanban(tasks) {
  return `
    <div class="kanban-board view-animate">
      ${STATUS_META.map((col) => {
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
                  <input type="text" placeholder="Nhập nhanh tên việc..." autofocus required>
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

function renderListView(tasks) {
  if (state.nav === 'blocked') return renderBlockedView(tasks);

  if (tasks.length === 0) {
    const emptyTitle = state.nav === 'archived'
      ? 'Mục Lưu trữ (Archived) đang trống'
      : (state.nav === 'done' ? 'Chưa có công việc nào hoàn thành' : 'Chưa có công việc nào ở đây');
    const emptyDesc = state.nav === 'archived'
      ? 'Khi bạn lưu trữ từng việc hoặc chọn Xóa hết dữ liệu kèm Lưu trữ, toàn bộ lịch sử sẽ nằm tại đây.'
      : 'Bấm phím N hoặc nút "Thêm việc" để ghi nhanh công việc mới kèm deadline và bộ phận phụ trách.';
    return `
      <div class="empty-state view-animate">
        <div class="empty-icon"><i data-lucide="${state.nav === 'archived' ? 'archive' : 'inbox'}"></i></div>
        <h3>${emptyTitle}</h3>
        <p>${emptyDesc}</p>
        ${state.nav !== 'archived' && state.nav !== 'done' ? `
          <button class="btn-primary" id="btn-empty-add" style="margin-top:6px;">
            <i data-lucide="plus"></i>Thêm công việc mới
          </button>
        ` : ''}
      </div>
    `;
  }

  if (state.nav === 'stale') {
    return `
      <div class="view-animate">
        <div class="radar-banner">
          <div class="radar-banner-text">
            <h3>Radar phát hiện ${tasks.length} việc đang bị bỏ quên</h3>
            <p>Các việc nằm yên từ ${state.settings.staleWarnDays || 2} ngày trở lên. Chọn quyết định nhanh: làm hôm nay, dời mai hoặc chuyển sang Lưu trữ.</p>
          </div>
          <button class="btn-secondary" id="btn-open-settings-inline"><i data-lucide="sliders-horizontal"></i>Chỉnh số ngày</button>
        </div>
        <div class="list-rows">
          ${tasks.map((t) => renderTaskRow(t, { mode: 'stale' })).join('')}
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

  if (state.nav === 'done') {
    return `
      <div class="view-animate">
        <div class="radar-banner" style="border-left-color:var(--semantic-positive);">
          <div class="radar-banner-text">
            <h3>Nhật ký ${tasks.length} công việc đã hoàn thành</h3>
            <p>Hiển thị chính xác thời điểm hoàn thành từng việc, người giao và bộ phận xử lý để bạn kiểm tra đối chiếu bất cứ lúc nào.</p>
          </div>
        </div>
        <div class="list-rows">
          ${tasks.map((t) => renderTaskRow(t, { mode: 'done' })).join('')}
        </div>
      </div>
    `;
  }

  if (state.nav === 'archived') {
    return `
      <div class="view-animate">
        <div class="radar-banner" style="border-left-color:var(--text-muted);">
          <div class="radar-banner-text">
            <h3>Kho Lưu trữ (Archived) — ${tasks.length} mục</h3>
            <p>Các công việc đã dọn dẹp hoặc lưu trữ riêng được giữ nguyên trên Firebase. Bạn có thể xem chi tiết, khôi phục về danh sách chính hoặc xóa hẳn.</p>
          </div>
          <button class="btn-danger" id="btn-archived-purge-inline"><i data-lucide="archive-x"></i>Dọn sạch Archived</button>
        </div>
        <div class="list-rows">
          ${tasks.map((t) => renderTaskRow(t, { mode: 'archived' })).join('')}
        </div>
      </div>
    `;
  }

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
  const startDow = (firstDay.getDay() + 6) % 7;
  const gridStart = new Date(year, month, 1 - startDow);
  const todayStr = formatYmd();

  const tasksByDate = new Map();
  tasks.forEach((t) => {
    if (!t.deadlineDate) return;
    if (!tasksByDate.has(t.deadlineDate)) tasksByDate.set(t.deadlineDate, []);
    tasksByDate.get(t.deadlineDate).push(t);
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
          <button type="button" class="cal-add-day" data-cal-add="${ymd}" title="Thêm việc deadline ${ymd}">
            <i data-lucide="plus" style="width:13px;height:13px;"></i>
          </button>
        </div>
        ${dayTasks.slice(0, 4).map((t) => `
          <div class="cal-task-chip ${t.space} ${t.status === 'done' ? 'done' : ''}" data-task-id="${esc(t.id)}" title="${esc(t.title)}">
            ${t.deadlineTime ? `<span class="mono" style="opacity:.7;margin-right:4px;">${esc(t.deadlineTime)}</span>` : ''}${esc(t.title)}
          </div>
        `).join('')}
        ${dayTasks.length > 4 ? `<div style="font-size:11px;color:var(--text-muted);padding-left:4px;">+${dayTasks.length - 4} việc khác</div>` : ''}
      </div>
    `);
  }

  return `
    <div class="calendar-wrap view-animate">
      <div class="calendar-header">
        <div class="calendar-month-title">Lịch Deadline — ${esc(monthLabel)}</div>
        <div style="display:flex;gap:6px;">
          <button class="btn-secondary" id="cal-prev"><i data-lucide="chevron-left"></i></button>
          <button class="btn-secondary" id="cal-today">Hôm nay</button>
          <button class="btn-secondary" id="cal-next"><i data-lucide="chevron-right"></i></button>
        </div>
      </div>
      <div class="calendar-grid">
        <div class="cal-dow">T2</div><div class="cal-dow">T3</div><div class="cal-dow">T4</div>
        <div class="cal-dow">T5</div><div class="cal-dow">T6</div><div class="cal-dow">T7</div><div class="cal-dow">CN</div>
        ${cells.join('')}
      </div>
    </div>
  `;
}

function renderWorkspace(filtered) {
  const container = document.getElementById('workspace-content');
  const forceList = ['stale', 'quick5', 'blocked', 'done', 'archived'].includes(state.nav);
  const useKanban = state.view === 'kanban' && !forceList;
  container.classList.toggle('kanban-mode', useKanban);

  let html = '';
  if (state.nav === 'today' && state.view !== 'calendar') {
    html += renderTodaySummaryStrip();
  }

  if (state.view === 'calendar' && state.nav !== 'archived') {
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
  syncDepartmentDatalist();
  const filtered = getFilteredTasks();
  renderSidebar();
  renderTopbar(filtered);
  renderWorkspace(filtered);
  if (window.lucide) window.lucide.createIcons();
}

/* ==========================================================================
   Workspace Interactions & Drag-and-Drop
   ========================================================================== */
function bindWorkspaceInteractions(container) {
  container.querySelectorAll('[data-jump-nav]').forEach((el) => {
    el.addEventListener('click', () => switchNav(el.dataset.jumpNav));
  });

  container.querySelectorAll('[data-toggle-done]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      toggleTaskComplete(btn.dataset.toggleDone, btn);
    });
  });

  container.querySelectorAll('[data-task-id]').forEach((el) => {
    el.addEventListener('click', (e) => {
      if (e.target.closest('button')) return;
      openDrawer(el.dataset.taskId);
    });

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

  container.querySelectorAll('.kanban-col').forEach((colEl) => {
    colEl.addEventListener('dragover', (e) => {
      e.preventDefault();
      colEl.classList.add('drag-over');
    });
    colEl.addEventListener('dragleave', (e) => {
      if (!colEl.contains(e.relatedTarget)) colEl.classList.remove('drag-over');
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
        const extra = targetStatus === 'blocked' && !task.blockedDept && task.department
          ? { blockedDept: task.department }
          : {};
        updateTask(taskId, { status: targetStatus, completedAt: null, ...extra }, { logText: `Chuyển sang ${label}` });
      }
    });
  });

  // Inline Kanban Add
  container.querySelectorAll('[data-inline-open]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.inlineAddCol = btn.dataset.inlineOpen;
      renderAll();
      setTimeout(() => container.querySelector('[data-inline-form] input')?.focus(), 20);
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
      const raw = form.querySelector('input').value.trim();
      if (!raw) return;
      const parsed = parseQuickInput(raw);
      createTask({
        title: parsed.title || raw,
        status: form.dataset.inlineForm,
        space: parsed.space || getDefaultSpaceForCurrentNav(),
        projectId: state.nav.startsWith('project:') ? state.nav.slice(8) : '',
        duration: parsed.duration || '15m',
        priority: parsed.priority || 'medium',
        deadlineDate: parsed.deadlineDate || (state.nav === 'today' ? formatYmd() : '')
      });
      state.inlineAddCol = null;
      renderAll();
      showToast('Đã thêm thẻ mới');
    });
  });

  // Stale, Blocked, Archive row actions
  container.querySelectorAll('[data-stale-today]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      updateTask(btn.dataset.staleToday, { deadlineDate: formatYmd(), status: 'pending' }, { logText: 'Đưa lên ưu tiên hôm nay' });
      showToast('Đã đặt hạn Hôm nay');
    });
  });

  container.querySelectorAll('[data-stale-snooze]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      updateTask(btn.dataset.staleSnooze, { deadlineDate: addDaysYmd(1) }, { logText: 'Dời hạn sang ngày mai' });
      showToast('Đã dời hạn sang ngày mai');
    });
  });

  container.querySelectorAll('[data-unblock-task]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      updateTask(btn.dataset.unblockTask, { status: 'pending', blockedDept: '' }, { logText: 'Đã gỡ kẹt bộ phận' });
      showToast('Đã gỡ trạng thái kẹt bộ phận');
    });
  });

  container.querySelectorAll('[data-copy-dept-msg]').forEach((btn) => {
    btn.addEventListener('click', async (e) => {
      e.stopPropagation();
      const t = state.tasks.find((x) => x.id === btn.dataset.copyDeptMsg);
      if (!t) return;
      const cd = formatDeadlineCountdown(t.deadlineDate, t.deadlineTime);
      const dept = t.blockedDept || t.department || 'bộ phận';
      const msg = `Chào bộ phận ${dept}, nhắc giúp mình tiến độ việc "${t.title}"${t.progressNote ? ` (hiện tại: ${t.progressNote})` : ''}${cd ? ` — ${cd.text}` : ''}. Khi nào có kết quả báo lại mình nhé!`;
      try {
        await navigator.clipboard.writeText(msg);
        showToast('Đã copy tin nhắn nhắc bộ phận');
      } catch (_) {
        showToast(msg);
      }
    });
  });

  container.querySelectorAll('[data-row-archive]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      archiveTaskById(btn.dataset.rowArchive);
    });
  });

  container.querySelectorAll('[data-row-restore]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      restoreTaskById(btn.dataset.rowRestore);
    });
  });

  container.querySelectorAll('[data-row-perm-delete]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      deleteTaskPermanently(btn.dataset.rowPermDelete);
    });
  });

  container.querySelector('#btn-sweep-toggle')?.addEventListener('click', toggleSweepTimer);
  container.querySelector('#btn-sweep-reset')?.addEventListener('click', resetSweepTimer);
  container.querySelector('#btn-empty-add')?.addEventListener('click', () => openCaptureModal());
  container.querySelector('#btn-open-settings-inline')?.addEventListener('click', openSettingsModal);
  container.querySelector('#btn-archived-purge-inline')?.addEventListener('click', () => openClearConfirmModal('archived'));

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
      openCaptureModal({ deadlineDate: btn.dataset.calAdd });
    });
  });
}

/* ==========================================================================
   5-Minute Sweep Timer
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
      display.textContent = `${String(Math.floor(state.sweepSeconds / 60)).padStart(2, '0')}:${String(state.sweepSeconds % 60).padStart(2, '0')}`;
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
   Side Peek Drawer (Smooth Animated Open & Close + ICS Export)
   ========================================================================== */
function openDrawer(taskId) {
  const task = state.tasks.find((t) => t.id === taskId);
  if (!task) return;
  state.selectedTaskId = taskId;
  populateDrawer(task);

  document.querySelectorAll('.task-card.selected, .task-row.selected').forEach((el) => el.classList.remove('selected'));
  document.querySelectorAll(`[data-task-id="${CSS.escape(taskId)}"]`).forEach((el) => el.classList.add('selected'));

  requestAnimationFrame(() => {
    document.getElementById('drawer-backdrop').classList.add('open');
    document.getElementById('side-drawer').classList.add('open');
  });
}

function closeDrawer() {
  state.selectedTaskId = null;
  document.getElementById('drawer-backdrop').classList.remove('open');
  document.getElementById('side-drawer').classList.remove('open');
  document.querySelectorAll('.task-card.selected, .task-row.selected').forEach((el) => el.classList.remove('selected'));
}

function populateDrawer(task) {
  const titleInput = document.getElementById('d-title');
  titleInput.value = task.title || '';
  titleInput.style.height = 'auto';
  titleInput.style.height = `${Math.max(54, titleInput.scrollHeight)}px`;

  document.getElementById('drawer-complete-label').textContent =
    task.status === 'done' ? 'Mở lại việc' : 'Hoàn thành';

  document.querySelectorAll('#d-space-seg .seg-mini-btn').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.val === task.space);
  });

  const projSelect = document.getElementById('d-project');
  const spaceProjs = state.projects.filter((p) => p.space === task.space);
  projSelect.innerHTML = `<option value="">Không phân danh mục</option>` +
    spaceProjs.map((p) => `<option value="${esc(p.id)}">${esc(p.name)}</option>`).join('');
  projSelect.value = task.projectId || '';

  document.getElementById('d-status').value = task.status || 'pending';
  document.getElementById('d-priority').value = task.priority || 'medium';
  document.querySelectorAll('#d-duration-seg .seg-mini-btn').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.val === (task.duration || '15m'));
  });

  // Update 3 custom Date/Time Trigger buttons (zero native inputs!)
  updateTriggerButton(
    document.getElementById('d-deadline-trigger'),
    task.deadlineDate,
    task.deadlineTime,
    'Chọn ngày & giờ deadline...',
    { highlightDeadline: task.status !== 'done' }
  );
  updateTriggerButton(
    document.getElementById('d-assigned-at-trigger'),
    task.assignedAtDate,
    task.assignedAtTime,
    'Chọn ngày & giờ giao...'
  );
  updateTriggerButton(
    document.getElementById('d-expected-trigger'),
    task.expectedResultDate,
    task.expectedResultTime,
    'Chọn dự kiến có kết quả...'
  );

  document.getElementById('d-assigned-by').value = task.assignedBy || '';
  document.getElementById('d-department').value = task.department || '';
  document.getElementById('d-progress-note').value = task.progressNote || '';
  document.getElementById('d-blocked-dept').value = task.blockedDept || '';
  document.getElementById('d-recurrence').value = task.recurrence || 'none';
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
      updateTask(task.id, { subtasks: subs.filter((s) => s.id !== btn.dataset.subDel) });
    });
  });

  const staleDays = getStaleDays(task);
  document.getElementById('d-stale-meta').textContent =
    task.status === 'done'
      ? `Hoàn thành lúc ${formatTimestampFull(task.completedAt)}`
      : (staleDays === 0 ? 'Cập nhật hôm nay' : `Yên ắng ${staleDays} ngày`);

  document.getElementById('d-created-info').textContent =
    task.archived
      ? `Đã lưu trữ lúc ${formatTimestampFull(task.archivedAt)}`
      : `Tạo lúc ${formatTimestampFull(task.createdAt)}`;

  const logs = Array.isArray(task.activity) ? task.activity : [];
  document.getElementById('d-activity-log').innerHTML = logs.slice(0, 10).map((a) => `
    <div class="activity-item">
      <span>${esc(a.text)}</span>
      <span class="mono">${esc(formatTimeShort(a.at))}</span>
    </div>
  `).join('');

  if (window.lucide) window.lucide.createIcons();
}

function downloadTaskIcs(task) {
  if (!task?.deadlineDate) {
    showToast('Vui lòng chọn ngày Deadline trước khi thêm vào Lịch iPhone.');
    return;
  }
  const ymd = task.deadlineDate.replace(/-/g, '');
  const hm = (task.deadlineTime || '09:00').replace(':', '');
  const dtStart = `${ymd}T${hm}00`;
  const endHour = String(Math.min(23, Number(hm.slice(0, 2)) + 1)).padStart(2, '0');
  const dtEnd = `${ymd}T${endHour}${hm.slice(2, 4)}00`;

  const desc = [
    task.department ? `Bộ phận: ${task.department}` : '',
    task.assignedBy ? `Người giao: ${task.assignedBy}` : '',
    task.blockedDept ? `Đang kẹt: ${task.blockedDept}` : '',
    task.progressNote ? `Tiến độ: ${task.progressNote}` : ''
  ].filter(Boolean).join('\\n');

  const ics = [
    'BEGIN:VCALENDAR',
    'VERSION:2.0',
    'PRODID:-//Passion Star//Tino Task//VI',
    'BEGIN:VEVENT',
    `UID:${task.id}@tinotask.passionstar`,
    `DTSTART;TZID=Asia/Ho_Chi_Minh:${dtStart}`,
    `DTEND;TZID=Asia/Ho_Chi_Minh:${dtEnd}`,
    `SUMMARY:[Deadline] ${task.title}`,
    `DESCRIPTION:${desc}`,
    'BEGIN:VALARM',
    'TRIGGER:-PT30M',
    'ACTION:DISPLAY',
    `DESCRIPTION:Sắp tới deadline: ${task.title}`,
    'END:VALARM',
    'END:VEVENT',
    'END:VCALENDAR'
  ].join('\r\n');

  const blob = new Blob([ics], { type: 'text/calendar;charset=utf-8' });
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob);
  a.download = `deadline-${task.id}.ics`;
  a.click();
  showToast('Đã tạo nhắc lịch iPhone (.ics) — mở file để thêm vào Apple Calendar');
}

function bindDrawerEvents() {
  document.getElementById('drawer-backdrop').addEventListener('click', closeDrawer);
  document.getElementById('drawer-btn-close').addEventListener('click', closeDrawer);

  document.getElementById('drawer-btn-complete').addEventListener('click', (e) => {
    if (state.selectedTaskId) toggleTaskComplete(state.selectedTaskId, e.currentTarget);
  });

  document.getElementById('drawer-btn-nudge').addEventListener('click', () => {
    if (!state.selectedTaskId) return;
    updateTask(state.selectedTaskId, {}, { logText: 'Đã rà soát & cập nhật trạng thái', touch: true });
    showToast('Đã đặt lại đồng hồ bỏ quên');
  });

  document.getElementById('drawer-btn-ics').addEventListener('click', () => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (t) downloadTaskIcs(t);
  });

  document.getElementById('drawer-btn-archive').addEventListener('click', () => {
    if (!state.selectedTaskId) return;
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (t?.archived) restoreTaskById(t.id);
    else archiveTaskById(state.selectedTaskId);
  });

  document.getElementById('drawer-btn-duplicate').addEventListener('click', () => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (!t) return;
    const copy = createTask({ ...t, title: `${t.title} (bản sao)`, status: 'pending', completedAt: null });
    if (copy) {
      openDrawer(copy.id);
      showToast('Đã nhân bản công việc');
    }
  });

  document.getElementById('drawer-btn-delete').addEventListener('click', () => {
    if (state.selectedTaskId) deleteTaskPermanently(state.selectedTaskId);
  });

  // Custom Date/Time Picker triggers inside Drawer
  document.getElementById('d-deadline-trigger').addEventListener('click', (e) => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (!t) return;
    openDateTimePicker({
      anchorEl: e.currentTarget,
      title: 'Chọn Deadline công việc',
      date: t.deadlineDate,
      time: t.deadlineTime,
      onApply: (d, hm) => updateTask(t.id, { deadlineDate: d, deadlineTime: hm }, { logText: d ? `Cập nhật deadline: ${formatDateTimeVi(d, hm)}` : 'Xóa deadline' })
    });
  });

  document.getElementById('d-assigned-at-trigger').addEventListener('click', (e) => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (!t) return;
    openDateTimePicker({
      anchorEl: e.currentTarget,
      title: 'Thời điểm giao task',
      date: t.assignedAtDate,
      time: t.assignedAtTime,
      onApply: (d, hm) => updateTask(t.id, { assignedAtDate: d, assignedAtTime: hm })
    });
  });

  document.getElementById('d-expected-trigger').addEventListener('click', (e) => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (!t) return;
    openDateTimePicker({
      anchorEl: e.currentTarget,
      title: 'Dự kiến khi nào có kết quả',
      date: t.expectedResultDate,
      time: t.expectedResultTime,
      onApply: (d, hm) => updateTask(t.id, { expectedResultDate: d, expectedResultTime: hm }, { logText: d ? `Dự kiến có KQ: ${formatDateTimeVi(d, hm)}` : '' })
    });
  });

  // Text inputs with debounce
  const bindDebounced = (id, field, { autoResize = false, autoBlock = false } = {}) => {
    let timer = null;
    document.getElementById(id).addEventListener('input', (e) => {
      if (autoResize) {
        e.target.style.height = 'auto';
        e.target.style.height = `${Math.max(54, e.target.scrollHeight)}px`;
      }
      clearTimeout(timer);
      const val = e.target.value;
      timer = setTimeout(() => {
        if (!state.selectedTaskId) return;
        if (field === 'title' && !val.trim()) return;
        const patch = { [field]: field === 'notes' ? val : val.trim() };
        if (autoBlock && val.trim()) {
          patch.status = 'blocked';
        }
        updateTask(state.selectedTaskId, patch);
      }, 340);
    });
  };

  bindDebounced('d-title', 'title', { autoResize: true });
  bindDebounced('d-notes', 'notes');
  bindDebounced('d-assigned-by', 'assignedBy');
  bindDebounced('d-department', 'department');
  bindDebounced('d-progress-note', 'progressNote');
  bindDebounced('d-blocked-dept', 'blockedDept', { autoBlock: true });

  document.querySelectorAll('#d-space-seg .seg-mini-btn').forEach((btn) => {
    btn.addEventListener('click', () => {
      if (!state.selectedTaskId) return;
      const newSpace = btn.dataset.val;
      const firstProj = state.projects.find((p) => p.space === newSpace)?.id || '';
      updateTask(state.selectedTaskId, { space: newSpace, projectId: firstProj });
    });
  });

  document.getElementById('d-project').addEventListener('change', (e) => {
    if (state.selectedTaskId) updateTask(state.selectedTaskId, { projectId: e.target.value });
  });

  document.getElementById('d-status').addEventListener('change', (e) => {
    if (!state.selectedTaskId) return;
    const st = e.target.value;
    if (st === 'done') {
      toggleTaskComplete(state.selectedTaskId);
    } else {
      const t = state.tasks.find((x) => x.id === state.selectedTaskId);
      const patch = { status: st, completedAt: null };
      if (st === 'blocked' && !t?.blockedDept && t?.department) patch.blockedDept = t.department;
      if (st === 'pending') patch.blockedDept = '';
      updateTask(state.selectedTaskId, patch, {
        logText: st === 'blocked' ? `Đánh dấu kẹt bộ phận ${patch.blockedDept || ''}` : 'Chuyển sang Chưa hoàn thành'
      });
    }
  });

  document.getElementById('d-priority').addEventListener('change', (e) => {
    if (state.selectedTaskId) updateTask(state.selectedTaskId, { priority: e.target.value });
  });

  document.querySelectorAll('#d-duration-seg .seg-mini-btn').forEach((btn) => {
    btn.addEventListener('click', () => {
      if (state.selectedTaskId) updateTask(state.selectedTaskId, { duration: btn.dataset.val });
    });
  });

  document.getElementById('d-recurrence').addEventListener('change', (e) => {
    if (state.selectedTaskId) updateTask(state.selectedTaskId, { recurrence: e.target.value });
  });

  document.getElementById('d-subtask-form').addEventListener('submit', (e) => {
    e.preventDefault();
    if (!state.selectedTaskId) return;
    const input = document.getElementById('d-subtask-input');
    const text = input.value.trim();
    if (!text) return;
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    input.value = '';
    updateTask(state.selectedTaskId, { subtasks: [...(t?.subtasks || []), { id: uid('st'), text, done: false }] });
  });
}

/* ==========================================================================
   Structured Capture / Add Task Modal (Zero Native Date/Time Inputs)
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

function syncCaptureDateTriggers() {
  const cd = state.captureDates;
  updateTriggerButton(document.getElementById('cap-deadline-trigger'), cd.deadlineDate, cd.deadlineTime, 'Chọn ngày & giờ deadline...', { highlightDeadline: true });
  updateTriggerButton(document.getElementById('cap-assigned-at-trigger'), cd.assignedAtDate, cd.assignedAtTime, 'Chọn giờ giao task...');
  updateTriggerButton(document.getElementById('cap-expected-trigger'), cd.expectedResultDate, cd.expectedResultTime, 'Chọn dự kiến có kết quả...');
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

  document.getElementById('cap-status').value = state.nav === 'blocked' ? 'blocked' : 'pending';
  document.getElementById('cap-duration').value = state.nav === 'quick5' ? '5m' : (prefill.duration || '15m');
  document.getElementById('cap-priority').value = prefill.priority || 'medium';
  document.getElementById('cap-assigned-by').value = prefill.assignedBy || '';
  document.getElementById('cap-department').value = prefill.department || '';
  document.getElementById('cap-blocked-dept').value = prefill.blockedDept || '';
  document.getElementById('cap-progress-note').value = prefill.progressNote || '';

  state.captureDates = {
    deadlineDate: prefill.deadlineDate ?? (state.nav === 'today' ? formatYmd() : ''),
    deadlineTime: prefill.deadlineTime || '',
    assignedAtDate: formatYmd(),
    assignedAtTime: formatHm(),
    expectedResultDate: '',
    expectedResultTime: ''
  };
  syncCaptureDateTriggers();

  modal.classList.add('open');
  setTimeout(() => document.getElementById('cap-title').focus(), 40);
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
  const blockedDept = document.getElementById('cap-blocked-dept').value.trim();
  const statusVal = blockedDept && document.getElementById('cap-status').value === 'pending'
    ? 'blocked'
    : document.getElementById('cap-status').value;

  createTask({
    title: parsed.title || raw,
    space,
    projectId: document.getElementById('cap-project').value,
    status: statusVal,
    isInbox: state.nav === 'inbox',
    duration: parsed.duration || document.getElementById('cap-duration').value,
    priority: parsed.priority || document.getElementById('cap-priority').value,
    deadlineDate: parsed.deadlineDate || state.captureDates.deadlineDate,
    deadlineTime: state.captureDates.deadlineTime,
    assignedBy: document.getElementById('cap-assigned-by').value.trim(),
    assignedAtDate: state.captureDates.assignedAtDate || formatYmd(),
    assignedAtTime: state.captureDates.assignedAtTime || formatHm(),
    department: document.getElementById('cap-department').value.trim(),
    blockedDept,
    progressNote: document.getElementById('cap-progress-note').value.trim(),
    expectedResultDate: state.captureDates.expectedResultDate,
    expectedResultTime: state.captureDates.expectedResultTime
  });

  showToast('Đã lưu công việc lên Firebase');
  if (keepOpen) {
    document.getElementById('cap-title').value = '';
    document.getElementById('cap-preview-pills').innerHTML = '';
    document.getElementById('cap-progress-note').value = '';
    document.getElementById('cap-blocked-dept').value = '';
    state.captureDates.assignedAtDate = formatYmd();
    state.captureDates.assignedAtTime = formatHm();
    syncCaptureDateTriggers();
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

  // Custom Date/Time Picker triggers inside Capture Modal
  document.getElementById('cap-deadline-trigger').addEventListener('click', (e) => {
    openDateTimePicker({
      anchorEl: e.currentTarget,
      title: 'Chọn Deadline công việc',
      date: state.captureDates.deadlineDate,
      time: state.captureDates.deadlineTime,
      onApply: (d, hm) => {
        state.captureDates.deadlineDate = d;
        state.captureDates.deadlineTime = hm;
        syncCaptureDateTriggers();
      }
    });
  });

  document.getElementById('cap-assigned-at-trigger').addEventListener('click', (e) => {
    openDateTimePicker({
      anchorEl: e.currentTarget,
      title: 'Task giao lúc mấy giờ',
      date: state.captureDates.assignedAtDate,
      time: state.captureDates.assignedAtTime,
      onApply: (d, hm) => {
        state.captureDates.assignedAtDate = d;
        state.captureDates.assignedAtTime = hm;
        syncCaptureDateTriggers();
      }
    });
  });

  document.getElementById('cap-expected-trigger').addEventListener('click', (e) => {
    openDateTimePicker({
      anchorEl: e.currentTarget,
      title: 'Dự kiến khi nào có kết quả',
      date: state.captureDates.expectedResultDate,
      time: state.captureDates.expectedResultTime,
      onApply: (d, hm) => {
        state.captureDates.expectedResultDate = d;
        state.captureDates.expectedResultTime = hm;
        syncCaptureDateTriggers();
      }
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
    if (p.deadlineDate) {
      pills.push(`<span class="chip today">Deadline: ${formatDateTimeVi(p.deadlineDate)}</span>`);
      state.captureDates.deadlineDate = p.deadlineDate;
      syncCaptureDateTriggers();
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
   Command Palette, Project Modal, Settings, iPhone Widget & Clear All Confirm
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
    { icon: 'plus', label: 'Thêm công việc mới', meta: 'Phím N', run: () => { closeCmdPalette(); openCaptureModal(); } },
    { icon: 'building-2', label: 'Xem danh sách Kẹt ở bộ phận', meta: 'Bottleneck', run: () => { closeCmdPalette(); switchNav('blocked'); } },
    { icon: 'radar', label: 'Mở Radar việc bị bỏ quên', meta: 'Chống quên', run: () => { closeCmdPalette(); switchNav('stale'); } },
    { icon: 'zap', label: 'Mở góc Dọn nhanh ≤ 5 phút', meta: 'Quick Wins', run: () => { closeCmdPalette(); switchNav('quick5'); } },
    { icon: 'check-circle-2', label: 'Kiểm tra danh sách Đã hoàn thành', meta: 'Lịch sử', run: () => { closeCmdPalette(); switchNav('done'); } },
    { icon: 'archive', label: 'Mở kho Lưu trữ (Archived)', meta: 'Archived', run: () => { closeCmdPalette(); switchNav('archived'); } },
    { icon: 'smartphone', label: 'Cài lên iPhone & Widget nhắc nhở', meta: 'iOS', run: () => { closeCmdPalette(); openSettingsModal(); } },
    { icon: 'send', label: 'Gửi báo cáo deadline qua Telegram', meta: 'Telegram', run: () => { closeCmdPalette(); sendTelegramDigest(); } },
    { icon: 'sun', label: 'Đổi giao diện Sáng / Tối', meta: 'Theme', run: () => { closeCmdPalette(); toggleTheme(); } }
  ];

  const matchingTasks = state.tasks
    .filter((t) => !q || t.title.toLowerCase().includes(q) || (t.department || '').toLowerCase().includes(q) || (t.blockedDept || '').toLowerCase().includes(q))
    .slice(0, 7)
    .map((t) => ({
      icon: t.archived ? 'archive' : (t.status === 'done' ? 'check-circle-2' : (t.status === 'blocked' ? 'alert-triangle' : 'circle')),
      label: t.title,
      meta: t.archived ? 'Archived' : (t.blockedDept ? `Kẹt: ${t.blockedDept}` : (t.space === 'personal' ? 'Cá nhân' : 'Công ty')),
      run: () => { closeCmdPalette(); openDrawer(t.id); }
    }));

  const combined = [...matchingTasks, ...commands.filter((c) => !q || c.label.toLowerCase().includes(q))];
  listEl.innerHTML = combined.map((item, idx) => `
    <button type="button" class="cmd-item ${idx === 0 ? 'selected' : ''}" data-cmd-idx="${idx}">
      <span class="cmd-item-left"><i data-lucide="${item.icon}"></i><span>${esc(item.label)}</span></span>
      <span class="kbd">${esc(item.meta)}</span>
    </button>
  `).join('');

  listEl.querySelectorAll('[data-cmd-idx]').forEach((btn) => {
    btn.addEventListener('click', () => combined[Number(btn.dataset.cmdIdx)]?.run());
  });
  if (window.lucide) window.lucide.createIcons();
}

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
    const newProj = { id: uid(state.projectModalSpace === 'personal' ? 'p' : 'c'), space: state.projectModalSpace, name, color: state.projectModalColor };
    state.projects = [...state.projects, newProj];
    state.nav = `project:${newProj.id}`;
  }
  store.saveConfig({ projects: state.projects, departments: state.departments, settings: state.settings });
  document.getElementById('project-modal').classList.remove('open');
  renderAll();
  showToast('Đã lưu danh mục lên Firebase');
}

function deleteProject(projId) {
  const proj = state.projects.find((p) => p.id === projId);
  if (!proj || !confirm(`Xóa danh mục "${proj.name}"? Các công việc bên trong vẫn được giữ nguyên.`)) return;
  state.projects = state.projects.filter((p) => p.id !== projId);
  if (state.nav === `project:${projId}`) state.nav = `space:${proj.space}`;
  store.saveConfig({ projects: state.projects, departments: state.departments, settings: state.settings });
  renderAll();
  showToast('Đã xóa danh mục');
}

function renderIosWidgetPreview() {
  const wrap = document.getElementById('ios-widget-preview');
  if (!wrap) return;
  const open = getActiveTasks().filter((t) => t.status !== 'done');
  const overdue = open.filter(isOverdue).length;
  const blocked = open.filter((t) => t.status === 'blocked').length;
  const top = [...open]
    .sort((a, b) => (getDaysUntilDeadline(a.deadlineDate) ?? 999) - (getDaysUntilDeadline(b.deadlineDate) ?? 999))
    .slice(0, 3);

  wrap.innerHTML = `
    <div class="ios-widget-head">
      <div style="display:flex;align-items:center;gap:7px;">
        <img src="./icon/tino_task.svg" alt="" style="width:18px;height:18px;border-radius:4px;">
        <span style="font-size:12.5px;font-weight:600;">Tino Task Widget</span>
      </div>
      <span class="mono" style="font-size:11px;color:#a1a1aa;">${overdue} trễ · ${blocked} kẹt BP</span>
    </div>
    <div class="ios-widget-list">
      ${top.length === 0 ? `<div class="ios-widget-item" style="color:#4cc38a;">Tất cả công việc đã gọn gàng!</div>` : top.map((t) => {
        const cd = formatDeadlineCountdown(t.deadlineDate, t.deadlineTime);
        return `
          <div class="ios-widget-item">
            <span style="overflow:hidden;text-overflow:ellipsis;white-space:nowrap;flex:1;">${esc(t.title)}</span>
            <span class="mono" style="font-size:10.5px;color:${cd?.cls === 'overdue' ? '#e5484d' : '#f59e0b'};flex-shrink:0;">
              ${t.blockedDept ? `Kẹt: ${esc(t.blockedDept)}` : esc(cd ? cd.text.split(' (')[0] : 'Đang mở')}
            </span>
          </div>
        `;
      }).join('')}
    </div>
  `;
}

function buildScriptableIosWidgetCode() {
  const origin = location.origin.startsWith('http') && !location.hostname.includes('localhost')
    ? location.origin
    : 'https://passion-star-webapp.vercel.app';
  return `// Tino Task — iPhone Home Screen & Lock Screen Reminder Widget (Scriptable)
const API_URL = "${origin}/api/task-widget";
const APP_URL = "${origin}/task/";

async function run() {
  const w = new ListWidget();
  w.url = APP_URL;
  w.setPadding(14, 16, 14, 16);
  const bg = new LinearGradient();
  bg.locations = [0, 1];
  bg.colors = [new Color("#1a1a1f"), new Color("#111114")];
  w.backgroundGradient = bg;

  let data;
  try {
    const req = new Request(API_URL);
    req.timeoutInterval = 12;
    data = await req.loadJSON();
  } catch (e) {
    const err = w.addText("Tino Task — Không có mạng");
    err.textColor = new Color("#e5484d");
    err.font = Font.mediumSystemFont(13);
    return w;
  }

  const head = w.addStack();
  head.centerAlignContent();
  const title = head.addText("Tino Task");
  title.textColor = new Color("#ededef");
  title.font = Font.boldSystemFont(14);
  head.addSpacer();

  const sum = data.summary || {};
  const badge = head.addText((sum.overdue || 0) + " trễ · " + (sum.blocked || 0) + " kẹt BP");
  badge.textColor = (sum.overdue || 0) > 0 ? new Color("#e5484d") : new Color("#f59e0b");
  badge.font = Font.semiboldMonospacedSystemFont(11);

  w.addSpacer(8);
  const items = (data.topTasks || []).slice(0, config.widgetFamily === "large" ? 6 : 3);
  if (!items.length) {
    const ok = w.addText("Tuyệt vời! Không có việc tồn đọng.");
    ok.textColor = new Color("#4cc38a");
    ok.font = Font.mediumSystemFont(13);
    return w;
  }

  for (const t of items) {
    const row = w.addStack();
    row.centerAlignContent();
    row.setPadding(5, 8, 5, 8);
    row.backgroundColor = new Color("#ffffff", 0.06);
    row.cornerRadius = 8;

    const dot = row.addText("● ");
    dot.textColor = t.status === "blocked" ? new Color("#e5484d") : (t.space === "personal" ? new Color("#14b8a6") : new Color("#5e6ad2"));
    dot.font = Font.systemFont(10);

    const name = row.addText(t.title || "");
    name.textColor = new Color("#ededef");
    name.font = Font.mediumSystemFont(12);
    name.lineLimit = 1;

    row.addSpacer(6);
    let tag = "";
    if (t.daysLeft !== null && t.daysLeft < 0) tag = "Trễ " + Math.abs(t.daysLeft) + "ng";
    else if (t.daysLeft === 0) tag = "Hôm nay";
    else if (t.daysLeft !== null) tag = "Còn " + t.daysLeft + "ng";
    if (t.blockedDept) tag = "Kẹt: " + t.blockedDept;

    const meta = row.addText(tag);
    meta.textColor = (t.daysLeft !== null && t.daysLeft <= 0) || t.blockedDept ? new Color("#f59e0b") : new Color("#a1a1aa");
    meta.font = Font.semiboldMonospacedSystemFont(10);
    meta.lineLimit = 1;

    w.addSpacer(5);
  }
  return w;
}

const widget = await run();
if (config.runsInWidget) Script.setWidget(widget);
else await widget.presentMedium();
Script.complete();`;
}

function openSettingsModal() {
  document.getElementById('set-stale-warn').value = state.settings.staleWarnDays || 2;
  document.getElementById('set-stale-crit').value = state.settings.staleCritDays || 4;
  document.getElementById('set-sound').checked = state.settings.soundEnabled !== false;
  document.getElementById('set-tg-token').value = state.settings.telegramBotToken || '';
  document.getElementById('set-tg-chat').value = state.settings.telegramChatId || '';
  document.getElementById('set-tg-auto').checked = Boolean(state.settings.telegramAutoReminder);
  renderIosWidgetPreview();

  const permLabel = document.getElementById('notify-perm-label');
  if ('Notification' in window) {
    if (Notification.permission === 'granted') permLabel.textContent = 'Thông báo trình duyệt: Đã bật';
    else if (Notification.permission === 'denied') permLabel.textContent = 'Bị chặn trong trình duyệt';
    else permLabel.textContent = 'Bật thông báo trình duyệt';
  }
  document.getElementById('settings-modal').classList.add('open');
  if (window.lucide) window.lucide.createIcons();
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

  store.saveConfig({ projects: state.projects, departments: state.departments, settings: state.settings });
  document.getElementById('settings-modal').classList.remove('open');
  renderAll();
  showToast('Đã lưu cài đặt lên Firebase');
}

function openClearConfirmModal(mode = 'active') {
  state.clearModalMode = mode;
  const activeCount = getActiveTasks().length;
  const archivedCount = state.tasks.filter((t) => t.archived).length;
  const titleEl = document.getElementById('clear-modal-title');
  const descEl = document.getElementById('clear-modal-desc');
  const optWrap = document.getElementById('clear-archive-opt-wrap');
  const input = document.getElementById('clear-confirm-text');
  const submitBtn = document.getElementById('clear-confirm-submit');

  input.value = '';
  submitBtn.disabled = true;
  submitBtn.style.opacity = '0.5';

  if (mode === 'active') {
    titleEl.textContent = `Xóa hết ${activeCount} công việc đang chạy?`;
    descEl.textContent = 'Thao tác này sẽ làm trống bảng công việc hiện tại trên Firebase. Mặc định toàn bộ dữ liệu sẽ được cất vào mục Lưu trữ (Archived) để bạn mở xem lại bất cứ lúc nào.';
    optWrap.style.display = 'flex';
    document.getElementById('clear-keep-archived').checked = true;
  } else {
    titleEl.textContent = `Xóa vĩnh viễn ${archivedCount} mục trong Lưu trữ (Archived)?`;
    descEl.textContent = 'Cảnh báo: Thao tác này xóa vĩnh viễn toàn bộ các mục trong kho Lưu trữ trên Firebase và không thể hoàn tác.';
    optWrap.style.display = 'none';
  }

  document.getElementById('settings-modal').classList.remove('open');
  document.getElementById('clear-confirm-modal').classList.add('open');
  setTimeout(() => input.focus(), 30);
}

async function executeClearConfirmed() {
  const mode = state.clearModalMode;
  document.getElementById('clear-confirm-modal').classList.remove('open');

  if (mode === 'active') {
    const keepArchived = document.getElementById('clear-keep-archived').checked;
    const targets = getActiveTasks();
    if (!targets.length) {
      showToast('Không có công việc nào để xóa');
      return;
    }
    if (keepArchived) {
      const now = Date.now();
      state.tasks = state.tasks.map((t) =>
        t.archived ? t : { ...t, archived: true, archivedAt: now, updatedAt: now }
      );
      renderAll();
      await store.archiveMany(targets);
      showToast(`Đã chuyển ${targets.length} việc vào mục Lưu trữ (Archived)`);
    } else {
      const ids = targets.map((t) => t.id);
      const idSet = new Set(ids);
      state.tasks = state.tasks.filter((t) => !idSet.has(t.id));
      renderAll();
      await store.deleteManyPermanently(ids);
      showToast(`Đã xóa vĩnh viễn ${ids.length} công việc trên Firebase`);
    }
  } else {
    const archived = state.tasks.filter((t) => t.archived);
    if (!archived.length) {
      showToast('Kho Lưu trữ đang trống');
      return;
    }
    const ids = archived.map((t) => t.id);
    const idSet = new Set(ids);
    state.tasks = state.tasks.filter((t) => !idSet.has(t.id));
    renderAll();
    await store.deleteManyPermanently(ids);
    showToast(`Đã dọn sạch ${ids.length} mục trong Lưu trữ`);
  }
}

/* ==========================================================================
   Telegram Report Digest (With Deadline Remaining Days & Blocked Dept!)
   ========================================================================== */
async function callTelegramApi(text) {
  const botToken = (document.getElementById('set-tg-token')?.value || state.settings.telegramBotToken || '').trim();
  const chatId = (document.getElementById('set-tg-chat')?.value || state.settings.telegramChatId || '').trim();
  if (!botToken || !chatId) {
    showToast('Vui lòng nhập Bot Token và Chat ID trong Cài đặt trước.');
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
    if (!resp.ok || !data.ok) throw new Error(data.error || 'Không thể gửi Telegram');
    return true;
  } catch (err) {
    showToast(`Lỗi Telegram: ${err.message}`);
    return false;
  }
}

async function sendTelegramDigest() {
  const open = getActiveTasks().filter((t) => t.status !== 'done');
  const overdue = open.filter(isOverdue);
  const upcoming = open
    .filter((t) => {
      const d = getDaysUntilDeadline(t.deadlineDate);
      return d !== null && d >= 0 && d <= 5;
    })
    .sort((a, b) => getDaysUntilDeadline(a.deadlineDate) - getDaysUntilDeadline(b.deadlineDate));
  const blocked = open.filter((t) => t.status === 'blocked');
  const stale = open.filter(isStale);

  const lines = [`<b>Tino Task — Báo Cáo Deadline & Tiến Độ (${formatYmd()})</b>`, ''];

  if (overdue.length) {
    lines.push(`<b>QUÁ HẠN DEADLINE (${overdue.length}):</b>`);
    overdue.slice(0, 8).forEach((t) => {
      const days = Math.abs(getDaysUntilDeadline(t.deadlineDate));
      lines.push(`• [Trễ ${days} ngày] ${esc(t.title)}${t.department ? ` — BP: ${esc(t.department)}` : ''}`);
    });
    lines.push('');
  }

  if (upcoming.length) {
    lines.push(`<b>CẢNH BÁO NGÀY CÒN LẠI ĐẾN DEADLINE (${upcoming.length}):</b>`);
    upcoming.slice(0, 8).forEach((t) => {
      const d = getDaysUntilDeadline(t.deadlineDate);
      const badge = d === 0 ? 'Hôm nay' : `Còn ${d} ngày`;
      lines.push(`• [${badge}] ${esc(t.title)}${t.department ? ` (BP: ${esc(t.department)})` : ''}`);
    });
    lines.push('');
  }

  if (blocked.length) {
    lines.push(`<b>ĐANG KẸT Ở BỘ PHẬN (${blocked.length}):</b>`);
    blocked.slice(0, 8).forEach((t) => {
      const dept = t.blockedDept || t.department || 'Chưa rõ';
      lines.push(`• Kẹt ${esc(dept)}: ${esc(t.title)}${t.expectedResultDate ? ` (KQ: ${formatDateTimeVi(t.expectedResultDate, t.expectedResultTime)})` : ''}`);
    });
    lines.push('');
  }

  if (stale.length) {
    lines.push(`<b>Bị bỏ quên ≥ ${state.settings.staleWarnDays || 2} ngày (${stale.length}):</b>`);
    stale.slice(0, 5).forEach((t) => lines.push(`• [${getStaleDays(t)} ngày yên ắng] ${esc(t.title)}`));
  }

  const ok = await callTelegramApi(lines.join('\n'));
  if (ok) showToast('Đã gửi báo cáo deadline & bộ phận sang Telegram');
}

/* ==========================================================================
   Active Deadline Reminder Engine
   ========================================================================== */
function checkDueReminders() {
  const now = new Date();
  const todayStr = formatYmd(now);
  const nowHm = formatHm(now);

  for (const t of getActiveTasks()) {
    if (t.status === 'done' || !t.deadlineDate || !t.deadlineTime) continue;
    if (t.deadlineDate !== todayStr) continue;
    const key = `${t.id}_${t.deadlineDate}_${t.deadlineTime}`;
    if (state.firedReminders.has(key)) continue;

    if (t.deadlineTime <= nowHm) {
      state.firedReminders.add(key);
      state.activeReminderTaskId = t.id;
      playSound('reminder');

      document.getElementById('rem-title').textContent = t.title;
      document.getElementById('rem-meta').textContent =
        `${t.space === 'personal' ? 'Cá nhân' : 'Công ty'} · Deadline ${t.deadlineTime}${t.department ? ` · BP: ${t.department}` : ''}`;
      document.getElementById('reminder-banner').classList.add('open');

      if ('Notification' in window && Notification.permission === 'granted') {
        try {
          new Notification(`Deadline: ${t.title}`, {
            body: `${t.department ? `Bộ phận: ${t.department} · ` : ''}Đến giờ ${t.deadlineTime}`,
            icon: './icon/tino_task.png'
          });
        } catch (_) {}
      }

      if (state.settings.telegramAutoReminder && state.settings.telegramBotToken && state.settings.telegramChatId) {
        callTelegramApi(`<b>Đến giờ Deadline (${t.deadlineTime}):</b>\n• ${esc(t.title)}${t.department ? `\nBộ phận: ${esc(t.department)}` : ''}`);
      }
      break;
    }
  }
}

function snoozeActiveReminder(minutes) {
  const id = state.activeReminderTaskId;
  document.getElementById('reminder-banner').classList.remove('open');
  state.activeReminderTaskId = null;
  if (!id) return;
  const next = new Date(Date.now() + minutes * 60000);
  updateTask(id, { deadlineDate: formatYmd(next), deadlineTime: formatHm(next) }, { logText: `Dời nhắc thêm ${minutes} phút` });
  showToast(`Sẽ nhắc lại lúc ${formatHm(next)}`);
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
  applyTheme((document.documentElement.getAttribute('data-theme') || 'dark') === 'dark' ? 'light' : 'dark');
}

function switchNav(navId) {
  state.nav = navId;
  state.inlineAddCol = null;
  document.getElementById('sidebar').classList.remove('mobile-open');
  document.getElementById('sidebar-backdrop').classList.remove('open');
  renderAll();
}

function bindGlobalEvents() {
  document.getElementById('sidebar').addEventListener('click', (e) => {
    const editBtn = e.target.closest('[data-edit-project]');
    if (editBtn) {
      e.stopPropagation();
      const proj = state.projects.find((p) => p.id === editBtn.dataset.editProject);
      if (proj) openProjectModal(proj.space, proj.id);
      return;
    }
    const delBtn = e.target.closest('[data-del-project]');
    if (delBtn) {
      e.stopPropagation();
      deleteProject(delBtn.dataset.delProject);
      return;
    }
    const addBtn = e.target.closest('[data-add-project]');
    if (addBtn) {
      openProjectModal(addBtn.dataset.addProject);
      return;
    }
    const navBtn = e.target.closest('[data-nav]');
    if (navBtn) switchNav(navBtn.dataset.nav);
  });

  const toggleMob = (open) => {
    document.getElementById('sidebar').classList.toggle('mobile-open', open);
    document.getElementById('sidebar-backdrop').classList.toggle('open', open);
  };
  document.getElementById('btn-mobile-menu').addEventListener('click', () => toggleMob(true));
  document.getElementById('btn-mob-menu-tab').addEventListener('click', () => toggleMob(true));
  document.getElementById('sidebar-backdrop').addEventListener('click', () => toggleMob(false));
  document.querySelectorAll('[data-mob-nav]').forEach((b) => b.addEventListener('click', () => switchNav(b.dataset.mobNav)));

  document.getElementById('btn-theme-toggle').addEventListener('click', toggleTheme);
  document.getElementById('btn-open-cmd').addEventListener('click', openCmdPalette);
  document.getElementById('btn-send-digest-top').addEventListener('click', sendTelegramDigest);

  document.querySelectorAll('.view-tab').forEach((tab) => {
    tab.addEventListener('click', () => {
      state.view = tab.dataset.view;
      renderAll();
    });
  });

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

  // Command Palette
  document.getElementById('cmd-modal').addEventListener('click', (e) => { if (e.target.id === 'cmd-modal') closeCmdPalette(); });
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

  // Project Modal
  document.getElementById('project-modal').addEventListener('click', (e) => { if (e.target.id === 'project-modal') e.currentTarget.classList.remove('open'); });
  document.getElementById('proj-cancel').addEventListener('click', () => document.getElementById('project-modal').classList.remove('open'));
  document.getElementById('proj-save').addEventListener('click', saveProjectModal);
  document.getElementById('proj-name-input').addEventListener('keydown', (e) => { if (e.key === 'Enter') saveProjectModal(); });
  document.querySelectorAll('#proj-color-picker [data-color]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.projectModalColor = btn.dataset.color;
      document.querySelectorAll('#proj-color-picker [data-color]').forEach((b) => b.classList.toggle('active', b === btn));
    });
  });

  // Settings & iPhone Widget
  document.getElementById('btn-open-settings').addEventListener('click', openSettingsModal);
  document.getElementById('settings-close').addEventListener('click', () => document.getElementById('settings-modal').classList.remove('open'));
  document.getElementById('settings-modal').addEventListener('click', (e) => { if (e.target.id === 'settings-modal') e.currentTarget.classList.remove('open'); });
  document.getElementById('settings-save').addEventListener('click', saveSettingsFromModal);

  document.getElementById('btn-copy-ios-widget').addEventListener('click', async () => {
    const code = buildScriptableIosWidgetCode();
    try {
      await navigator.clipboard.writeText(code);
      showToast('Đã copy Script Widget iPhone (dán vào app Scriptable trên iOS)');
    } catch (_) {
      showToast('Không thể tự copy — hãy cấp quyền Clipboard');
    }
  });

  document.getElementById('btn-req-notify').addEventListener('click', async () => {
    if (!('Notification' in window)) return;
    const perm = await Notification.requestPermission();
    document.getElementById('notify-perm-label').textContent = perm === 'granted' ? 'Thông báo trình duyệt: Đã bật' : 'Chưa được cấp quyền';
    if (perm === 'granted') showToast('Đã bật thông báo trình duyệt');
  });

  document.getElementById('btn-tg-test').addEventListener('click', async () => {
    const ok = await callTelegramApi('<b>Tino Task</b> kết nối Telegram thành công.');
    if (ok) showToast('Kết nối Telegram thành công');
  });
  document.getElementById('btn-tg-digest').addEventListener('click', sendTelegramDigest);

  // Clear All & Purge Archived with Confirm
  document.getElementById('btn-open-clear-all').addEventListener('click', () => openClearConfirmModal('active'));
  document.getElementById('btn-open-purge-archived').addEventListener('click', () => openClearConfirmModal('archived'));
  document.getElementById('clear-cancel').addEventListener('click', () => document.getElementById('clear-confirm-modal').classList.remove('open'));
  document.getElementById('clear-confirm-modal').addEventListener('click', (e) => { if (e.target.id === 'clear-confirm-modal') e.currentTarget.classList.remove('open'); });
  document.getElementById('clear-confirm-text').addEventListener('input', (e) => {
    const ok = e.target.value.trim().toUpperCase() === 'XOA';
    const btn = document.getElementById('clear-confirm-submit');
    btn.disabled = !ok;
    btn.style.opacity = ok ? '1' : '0.5';
  });
  document.getElementById('clear-confirm-submit').addEventListener('click', executeClearConfirmed);

  // Reminder Banner
  document.getElementById('rem-close').addEventListener('click', () => document.getElementById('reminder-banner').classList.remove('open'));
  document.getElementById('rem-done').addEventListener('click', () => {
    const id = state.activeReminderTaskId;
    document.getElementById('reminder-banner').classList.remove('open');
    state.activeReminderTaskId = null;
    if (id) toggleTaskComplete(id);
  });
  document.getElementById('rem-snooze-15').addEventListener('click', () => snoozeActiveReminder(15));
  document.getElementById('rem-snooze-60').addEventListener('click', () => snoozeActiveReminder(60));

  // Global Shortcuts
  document.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      openCmdPalette();
      return;
    }
    if (e.key === 'Escape') {
      if (state.dtp.open) { closeDateTimePicker(); return; }
      closeCaptureModal();
      closeCmdPalette();
      document.getElementById('settings-modal').classList.remove('open');
      document.getElementById('project-modal').classList.remove('open');
      document.getElementById('clear-confirm-modal').classList.remove('open');
      if (state.selectedTaskId) closeDrawer();
      return;
    }

    const tag = (e.target?.tagName || '').toLowerCase();
    if (['input', 'textarea', 'select'].includes(tag) || e.target?.isContentEditable) return;

    if (e.key.toLowerCase() === 'n') {
      e.preventDefault();
      openCaptureModal();
    } else if (e.key === '1') { state.view = 'kanban'; renderAll(); }
    else if (e.key === '2') { state.view = 'list'; renderAll(); }
    else if (e.key === '3') { state.view = 'calendar'; renderAll(); }
  });
}

/* ==========================================================================
   Bootstrap
   ========================================================================== */
function boot() {
  applyTheme(localStorage.getItem('tino_task_theme') || 'dark');
  bindDateTimePickerEvents();
  bindGlobalEvents();
  bindCaptureEvents();
  bindDrawerEvents();

  store.init({
    onConfig: (cfg) => {
      if (cfg.projects?.length) state.projects = cfg.projects;
      if (cfg.departments?.length) state.departments = cfg.departments;
      if (cfg.settings) state.settings = { ...DEFAULT_SETTINGS, ...cfg.settings };
      renderAll();
    },
    onTasks: (tasks) => {
      state.tasks = tasks;
      renderAll();
      if (state.selectedTaskId) {
        const cur = state.tasks.find((t) => t.id === state.selectedTaskId);
        if (cur) populateDrawer(cur);
      }
    },
    onStatus: ({ status, text }) => {
      const dot = document.getElementById('sync-dot');
      const txt = document.getElementById('sync-text');
      if (dot) dot.className = `sync-dot ${status}`;
      if (txt) txt.textContent = text;
    }
  });

  setInterval(checkDueReminders, 30000);
  setTimeout(checkDueReminders, 4000);

  if ('serviceWorker' in navigator && location.protocol.startsWith('http')) {
    navigator.serviceWorker.register('./sw.js').catch(() => {});
  }
}

boot();
