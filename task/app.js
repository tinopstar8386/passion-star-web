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

  nav: 'next7', // myday | next7 | all | calendar | stale | quick5 | blocked | done | archived | space:personal | space:company | project:<id>
  view: 'next7', // next7 (Any.do 7-day columns) | list | kanban | calendar
  spaceFilter: 'all',
  onlyQuick: false,
  onlyHigh: false,
  searchQuery: '',

  // Next 7 Days board & Any.do state
  inlineAddDay: null, // YYYY-MM-DD when adding inline inside a day column
  mobDayIndex: 0, // 0..6 or 'all' on mobile Next 7 Days
  wallpaper: 'fuji', // fuji | aurora | pine | none

  // Any.do inline composer & collapsible section state
  anydoQuick: {
    space: 'company',
    when: 'today' // today | tomorrow | nodate
  },
  collapsedSections: new Set(['done_today']),

  calendarDate: new Date(new Date().getFullYear(), new Date().getMonth(), 1),
  selectedTaskId: null,
  inlineAddCol: null,
  dragTaskId: null,
  mobKanbanTab: 'pending',

  // Capture modal state (driven by Custom Selects & Custom DateTime Picker)
  captureForm: {
    projectId: '',
    status: 'pending',
    priority: 'medium',
    duration: '15m'
  },
  captureDates: {
    deadlineDate: '',
    deadlineTime: '',
    assignedAtDate: '',
    assignedAtTime: '',
    expectedResultDate: '',
    expectedResultTime: ''
  },

  // Custom Select Popover state
  csel: {
    open: false,
    anchorEl: null,
    onSelect: null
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
   Custom Select Dropdown Engine (Replaces 100% of Native <select> Menus)
   ========================================================================== */
const STATUS_OPTIONS = [
  { value: 'pending', label: 'Chưa hoàn thành', color: '#3b82f6' },
  { value: 'blocked', label: 'Đang kẹt ở bộ phận', color: '#f59e0b' },
  { value: 'done', label: 'Hoàn thành', color: '#4cc38a' }
];

const PRIORITY_OPTIONS = [
  { value: 'urgent', label: 'Khẩn cấp', color: '#e5484d' },
  { value: 'high', label: 'Cao', color: '#f59e0b' },
  { value: 'medium', label: 'Trung bình', color: '#3b82f6' },
  { value: 'low', label: 'Thấp', color: '#767680' }
];

const DURATION_OPTIONS = [
  { value: '5m', label: '≤ 5 phút (Dọn nhanh)', color: '#eab308' },
  { value: '15m', label: '15 phút', color: '#3b82f6' },
  { value: '30m', label: '30 phút', color: '#8b5cf6' },
  { value: '60m', label: '1 giờ+', color: '#767680' }
];

const RECURRENCE_OPTIONS = [
  { value: 'none', label: 'Không lặp' },
  { value: 'daily', label: 'Hằng ngày' },
  { value: 'weekdays', label: 'Ngày làm việc (T2–T6)' },
  { value: 'weekly', label: 'Hằng tuần' },
  { value: 'monthly', label: 'Hằng tháng' }
];

function getDepartmentOptions() {
  const set = new Set([...state.departments]);
  state.tasks.forEach((t) => {
    if (t.department) set.add(t.department);
    if (t.blockedDept) set.add(t.blockedDept);
  });
  return [...set].map((d) => ({ value: d, label: d, color: '#5e6ad2' }));
}

function getProjectOptions(space) {
  const list = state.projects.filter((p) => p.space === space);
  return [
    { value: '', label: 'Không phân danh mục', color: '#767680' },
    ...list.map((p) => ({ value: p.id, label: p.name, color: p.color }))
  ];
}

function setCustomSelectTrigger(el, options, currentVal, fallback = 'Chọn...') {
  if (!el) return;
  const valSpan = el.querySelector('.csel-val');
  if (!valSpan) return;
  const found = options.find((o) => o.value === currentVal);
  const label = found ? found.label : fallback;
  const dot = found?.color ? `<span class="csel-dot" style="background:${esc(found.color)}"></span>` : '';
  valSpan.innerHTML = `${dot}<span>${esc(label)}</span>`;
}

function openCustomSelect({ anchorEl, title = 'Chọn mục', options = [], value = '', onSelect }) {
  if (state.csel.anchorEl) state.csel.anchorEl.classList.remove('is-open');

  state.csel = { open: true, anchorEl, onSelect };
  if (anchorEl) anchorEl.classList.add('is-open');

  document.getElementById('csel-sheet-title').textContent = title;
  const listEl = document.getElementById('csel-options');
  listEl.innerHTML = options.map((opt, idx) => `
    <button type="button" class="csel-opt ${opt.value === value ? 'selected' : ''}" data-csel-idx="${idx}" role="option" aria-selected="${opt.value === value}">
      <span class="csel-opt-left">
        ${opt.color ? `<span class="csel-dot" style="background:${esc(opt.color)}"></span>` : ''}
        <span>${esc(opt.label)}</span>
      </span>
      <i data-lucide="check" class="csel-opt-check"></i>
    </button>
  `).join('');

  listEl.querySelectorAll('[data-csel-idx]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const chosen = options[Number(btn.dataset.cselIdx)];
      closeCustomSelect();
      if (chosen) onSelect?.(chosen.value, chosen);
    });
  });

  const pop = document.getElementById('csel-popover');
  const backdrop = document.getElementById('csel-backdrop');

  if (window.innerWidth > 768 && anchorEl) {
    const rect = anchorEl.getBoundingClientRect();
    const popW = Math.max(rect.width, 210);
    const estH = Math.min(290, options.length * 36 + 16);
    let left = rect.left;
    if (left + popW > window.innerWidth - 12) left = Math.max(12, window.innerWidth - popW - 12);
    let top = rect.bottom + 6;
    if (top + estH > window.innerHeight - 12) top = Math.max(12, rect.top - estH - 6);
    pop.style.width = `${popW}px`;
    pop.style.left = `${left}px`;
    pop.style.top = `${top}px`;
  } else {
    pop.style.width = '';
    pop.style.left = '';
    pop.style.top = '';
  }

  backdrop.classList.add('open');
  pop.classList.add('open');
  if (window.lucide) window.lucide.createIcons();
}

function closeCustomSelect() {
  state.csel.open = false;
  if (state.csel.anchorEl) {
    state.csel.anchorEl.classList.remove('is-open');
    state.csel.anchorEl = null;
  }
  document.getElementById('csel-backdrop').classList.remove('open');
  document.getElementById('csel-popover').classList.remove('open');
}

function bindCustomSelectEvents() {
  document.getElementById('csel-backdrop').addEventListener('click', closeCustomSelect);
  document.getElementById('csel-close').addEventListener('click', closeCustomSelect);
}

/* ==========================================================================
   Custom Date & Time Picker Engine (Zero Native Browser Date/Time Forms!)
   ========================================================================== */
function initDateTimePickerOptions() {
  // Hour & Minute now use Custom Select Popover (zero native <select>)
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

  // Sync custom hour/minute trigger labels
  const [hh, mm] = (selectedTime || '').split(':');
  document.getElementById('dtp-hour-val').textContent = hh || '--';
  document.getElementById('dtp-minute-val').textContent = mm || '--';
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

  // Position smartly inside desktop viewport using actual popover height
  if (window.innerWidth > 768 && anchorEl) {
    const rect = anchorEl.getBoundingClientRect();
    const popW = pop.offsetWidth || 320;
    const popH = Math.min(pop.scrollHeight || 520, window.innerHeight - 28);
    let left = rect.left;
    if (left + popW > window.innerWidth - 14) {
      left = Math.max(14, window.innerWidth - popW - 14);
    }
    let top = rect.bottom + 8;
    if (top + popH > window.innerHeight - 14) {
      top = Math.max(14, Math.min(rect.top - popH - 8, window.innerHeight - popH - 14));
      if (top < 14) top = Math.max(14, window.innerHeight - popH - 14);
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

  document.getElementById('dtp-hour-btn').addEventListener('click', (e) => {
    const [curH, curM] = (state.dtp.selectedTime || '').split(':');
    const hourOpts = Array.from({ length: 24 }, (_, i) => {
      const v = String(i).padStart(2, '0');
      return { value: v, label: `${v} giờ` };
    });
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Chọn giờ (24h)',
      options: hourOpts,
      value: curH || '',
      onSelect: (h) => {
        state.dtp.selectedTime = `${h}:${curM || '00'}`;
        if (!state.dtp.selectedDate) state.dtp.selectedDate = formatYmd();
        renderDtpCalendar();
      }
    });
  });

  document.getElementById('dtp-minute-btn').addEventListener('click', (e) => {
    const [curH, curM] = (state.dtp.selectedTime || '').split(':');
    const minOpts = Array.from({ length: 12 }, (_, i) => {
      const v = String(i * 5).padStart(2, '0');
      return { value: v, label: `${v} phút` };
    });
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Chọn phút',
      options: minOpts,
      value: curM || '',
      onSelect: (m) => {
        state.dtp.selectedTime = `${curH || formatHm().slice(0, 2)}:${m}`;
        if (!state.dtp.selectedDate) state.dtp.selectedDate = formatYmd();
        renderDtpCalendar();
      }
    });
  });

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
  if (state.nav === 'myday' || state.nav === 'today') {
    return nonArchived.filter((t) => {
      if (t.status === 'done') {
        return t.completedAt && formatYmd(new Date(t.completedAt)) === todayStr;
      }
      const diff = getDaysUntilDeadline(t.deadlineDate);
      return t.status === 'blocked' || t.myDayDate === todayStr || (diff !== null && diff <= 0);
    });
  }
  if (state.nav === 'next7' || state.nav === 'all' || state.nav === 'calendar') {
    // Include ALL non-archived open tasks (Personal & Company) + today's completed tasks
    return nonArchived.filter((t) => {
      if (t.status === 'done') {
        return t.completedAt && formatYmd(new Date(t.completedAt)) === todayStr;
      }
      return true;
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
  // Department options now served via Custom Select Popover (getDepartmentOptions)
}

function renderSidebar() {
  const nonArchived = getActiveTasks();
  const open = nonArchived.filter((t) => t.status !== 'done');
  const archived = state.tasks.filter((t) => t.archived);

  const todayStr = formatYmd();
  const mydayCount = open.filter((t) => {
    const diff = getDaysUntilDeadline(t.deadlineDate);
    return t.status === 'blocked' || t.myDayDate === todayStr || (diff !== null && diff <= 0);
  }).length;
  const next7Count = open.filter((t) => {
    const diff = getDaysUntilDeadline(t.deadlineDate);
    return t.myDayDate === todayStr || (diff !== null && diff <= 6);
  }).length;
  const allOpenCount = open.length;
  const staleCount = open.filter((t) => isStale(t)).length;
  const quick5Count = open.filter((t) => t.duration === '5m').length;
  const blockedCount = open.filter((t) => t.status === 'blocked' || (t.blockedDept && t.blockedDept.trim())).length;
  const doneCount = nonArchived.filter((t) => t.status === 'done').length;

  const setBadge = (id, val) => { const el = document.getElementById(id); if (el) el.textContent = val; };
  setBadge('badge-myday', mydayCount);
  setBadge('badge-next7', next7Count);
  setBadge('badge-all', allOpenCount);
  setBadge('badge-stale', staleCount);
  setBadge('badge-quick5', quick5Count);
  setBadge('badge-blocked', blockedCount);
  setBadge('badge-done', doneCount);
  setBadge('badge-archived', archived.length);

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

  let title = '7 ngày tới';
  let spaceMode = 'all';

  if (state.nav === 'myday' || state.nav === 'today') title = 'Hôm nay';
  else if (state.nav === 'next7') title = '7 ngày tới';
  else if (state.nav === 'all') title = 'Tất cả công việc';
  else if (state.nav === 'calendar') title = 'Lịch của tôi';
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
  const divEl = document.getElementById('pill-space-divider');
  const togEl = document.getElementById('pill-space-toggle');
  if (divEl) divEl.style.display = isSpaceLocked ? 'none' : '';
  if (togEl) togEl.style.display = isSpaceLocked ? 'none' : '';
  document.querySelectorAll('[data-space-filter]').forEach((btn) => {
    if (btn.classList.contains('pill-btn')) {
      btn.style.display = isSpaceLocked ? 'none' : 'inline-flex';
    }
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
      <div class="card-quick-bar">
        ${task.status !== 'blocked' ? `
          <button type="button" class="card-quick-btn warn" data-quick-status="blocked" data-qid="${esc(task.id)}">
            <i data-lucide="alert-triangle" style="width:12px;height:12px;"></i>Kẹt BP
          </button>
        ` : `
          <button type="button" class="card-quick-btn" data-quick-status="pending" data-qid="${esc(task.id)}">
            <i data-lucide="play" style="width:12px;height:12px;"></i>Gỡ kẹt
          </button>
        `}
        ${!isDone ? `
          <button type="button" class="card-quick-btn done" data-toggle-done="${esc(task.id)}">
            <i data-lucide="check" style="width:12px;height:12px;"></i>Xong
          </button>
        ` : `
          <button type="button" class="card-quick-btn" data-toggle-done="${esc(task.id)}">
            <i data-lucide="rotate-ccw" style="width:12px;height:12px;"></i>Mở lại
          </button>
        `}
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
        ${mode === 'anydo' && !isDone ? `
          <div class="stale-actions">
            <button type="button" class="anydo-pin-btn ${task.myDayDate === formatYmd() ? 'pinned' : ''}" data-toggle-myday="${esc(task.id)}" title="${task.myDayDate === formatYmd() ? 'Bỏ ghim khỏi Hôm nay' : 'Đưa vào việc Hôm nay'}">
              <i data-lucide="sun"></i><span>${task.myDayDate === formatYmd() ? 'Hôm nay' : '+ Hôm nay'}</span>
            </button>
            ${task.status !== 'blocked' ? `
              <button type="button" class="stale-act-btn" data-quick-status="blocked" data-qid="${esc(task.id)}">Kẹt BP</button>
            ` : `
              <button type="button" class="stale-act-btn primary" data-quick-status="pending" data-qid="${esc(task.id)}">Gỡ kẹt</button>
            `}
          </div>
        ` : ''}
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
        <div class="stat-card-top"><span class="stat-label-full">Trễ / Sắp tới Deadline</span><span class="stat-label-mob">Sắp hạn</span><i data-lucide="alarm-clock"></i></div>
        <div class="stat-card-num ${overdueCount > 0 ? 'danger' : (dueSoonCount > 0 ? 'warn' : 'positive')}">${overdueCount + dueSoonCount}</div>
        <div class="stat-card-sub">${overdueCount > 0 ? `${overdueCount} trễ hạn · ${dueSoonCount} sắp tới` : `${dueSoonCount} việc còn ≤ 2 ngày`}</div>
      </div>
      <div class="stat-card" data-jump-nav="blocked">
        <div class="stat-card-top"><span class="stat-label-full">Đang kẹt ở bộ phận</span><span class="stat-label-mob">Kẹt BP</span><i data-lucide="building-2"></i></div>
        <div class="stat-card-num ${blockedCount > 0 ? 'danger' : ''}">${blockedCount}</div>
        <div class="stat-card-sub">Theo dõi điểm nghẽn & KQ</div>
      </div>
      <div class="stat-card" data-jump-nav="stale">
        <div class="stat-card-top"><span class="stat-label-full">Bị bỏ quên (Radar)</span><span class="stat-label-mob">Bỏ quên</span><i data-lucide="radar"></i></div>
        <div class="stat-card-num ${open.filter(isStale).length > 0 ? 'warn' : ''}">${open.filter(isStale).length}</div>
        <div class="stat-card-sub">Yên ắng ≥ ${state.settings.staleWarnDays || 2} ngày</div>
      </div>
      <div class="stat-card" data-jump-nav="quick5">
        <div class="stat-card-top"><span class="stat-label-full">Việc nhỏ ≤ 5 phút</span><span class="stat-label-mob">Việc ≤ 5p</span><i data-lucide="zap"></i></div>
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
  const counts = {
    pending: tasks.filter((t) => t.status === 'pending').length,
    blocked: tasks.filter((t) => t.status === 'blocked').length,
    done: tasks.filter((t) => t.status === 'done').length
  };
  return `
    <div class="mob-kanban-tabs" role="tablist">
      <button type="button" class="mob-kanban-tab ${state.mobKanbanTab === 'pending' ? 'active' : ''}" data-mob-ktab="pending">
        <span class="status-dot pending"></span>Chưa xong (${counts.pending})
      </button>
      <button type="button" class="mob-kanban-tab ${state.mobKanbanTab === 'blocked' ? 'active' : ''}" data-mob-ktab="blocked">
        <span class="status-dot blocked"></span>Kẹt BP (${counts.blocked})
      </button>
      <button type="button" class="mob-kanban-tab ${state.mobKanbanTab === 'done' ? 'active' : ''}" data-mob-ktab="done">
        <span class="status-dot done"></span>Xong (${counts.done})
      </button>
    </div>
    <div class="kanban-board view-animate">
      ${STATUS_META.map((col) => {
        const colTasks = tasks.filter((t) => t.status === col.id);
        const isAdding = state.inlineAddCol === col.id;
        return `
          <section class="kanban-col ${state.mobKanbanTab === col.id ? 'mob-active-col' : ''}" data-col-status="${col.id}">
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

function renderAnyDoDashboard(tasks) {
  const todayStr = formatYmd();
  const tomorrowStr = addDaysYmd(1);
  const nowLabel = new Intl.DateTimeFormat('vi-VN', { weekday: 'long', day: '2-digit', month: 'long' }).format(new Date());

  const open = tasks.filter((t) => t.status !== 'done');
  const companyOpen = open.filter((t) => t.space === 'company').length;
  const personalOpen = open.filter((t) => t.space === 'personal').length;

  // Partition ALL active tasks into crystal-clear Any.do time-horizon buckets (0 tasks ever hidden!)
  const urgentOrBlocked = [];
  const todayList = [];
  const tomorrowList = [];
  const upcomingList = [];
  const noDateList = [];
  const doneTodayList = [];

  tasks.forEach((t) => {
    if (t.status === 'done') {
      doneTodayList.push(t);
      return;
    }
    const diff = getDaysUntilDeadline(t.deadlineDate);
    if (t.status === 'blocked' || (diff !== null && diff < 0)) {
      urgentOrBlocked.push(t);
    } else if (t.deadlineDate === todayStr || t.myDayDate === todayStr) {
      todayList.push(t);
    } else if (t.deadlineDate === tomorrowStr) {
      tomorrowList.push(t);
    } else if (diff !== null && diff > 1) {
      upcomingList.push(t);
    } else {
      noDateList.push(t);
    }
  });

  const sections = [
    {
      id: 'urgent_blocked',
      title: 'Quá hạn & Kẹt ở bộ phận',
      dot: 'var(--semantic-danger)',
      items: urgentOrBlocked,
      urgent: true,
      alwaysShow: false
    },
    {
      id: 'today',
      title: 'Hôm nay cần làm',
      dot: '#3b82f6',
      items: todayList,
      urgent: false,
      alwaysShow: true,
      emptyText: 'Chưa có việc nào được chốt cho hôm nay. Gõ ở thanh phía trên hoặc bấm "+ Hôm nay" ở các việc bên dưới.'
    },
    {
      id: 'tomorrow',
      title: 'Ngày mai',
      dot: '#6366f1',
      items: tomorrowList,
      urgent: false,
      alwaysShow: false
    },
    {
      id: 'upcoming',
      title: 'Sắp tới (Đang theo dõi)',
      dot: '#14b8a6',
      items: upcomingList,
      urgent: false,
      alwaysShow: false
    },
    {
      id: 'nodate',
      title: 'Chưa đặt hạn',
      dot: 'var(--text-muted)',
      items: noDateList,
      urgent: false,
      alwaysShow: false
    },
    {
      id: 'done_today',
      title: 'Đã hoàn thành hôm nay',
      dot: 'var(--semantic-positive)',
      items: doneTodayList,
      urgent: false,
      alwaysShow: false
    }
  ].filter((sec) => sec.alwaysShow || sec.items.length > 0);

  const hasFilter = state.spaceFilter !== 'all' || state.onlyQuick || state.onlyHigh || state.searchQuery.trim();
  const filterLabels = [];
  if (state.spaceFilter === 'personal') filterLabels.push('Chỉ Cá nhân');
  if (state.spaceFilter === 'company') filterLabels.push('Chỉ Công ty');
  if (state.onlyQuick) filterLabels.push('Việc ≤ 5p');
  if (state.onlyHigh) filterLabels.push('Ưu tiên cao');
  if (state.searchQuery.trim()) filterLabels.push(`Từ khóa "${state.searchQuery.trim()}"`);

  return `
    <div class="view-animate">
      <div class="anydo-header">
        <div>
          <div class="anydo-date-line">${esc(nowLabel)}</div>
          <div class="anydo-sub-line">
            Đang chạy <strong>${open.length}</strong> việc (${companyOpen} Công ty · ${personalOpen} Cá nhân) — hiển thị đầy đủ không ẩn bất kỳ việc nào
          </div>
        </div>
      </div>

      ${hasFilter ? `
        <div class="active-filter-banner">
          <span>Đang áp dụng bộ lọc: <strong>${esc(filterLabels.join(' · '))}</strong></span>
          <button type="button" class="stale-act-btn primary" id="btn-reset-all-filters">Hiện tất cả</button>
        </div>
      ` : ''}

      <form class="anydo-quick-add" id="anydo-quick-form">
        <div class="anydo-quick-row">
          <i data-lucide="plus" style="width:16px;height:16px;color:var(--text-muted);flex-shrink:0;"></i>
          <input type="text" id="anydo-quick-input" placeholder="Thêm nhanh việc mới... (VD: Đổi email phụ công ty)" autocomplete="off">
          <button type="submit" class="btn-primary" style="height:30px;padding:0 12px;font-size:12.5px;">Thêm</button>
        </div>
        <div class="anydo-quick-tools">
          <div class="anydo-quick-pills">
            <button type="button" class="anydo-mini-pill ${state.anydoQuick.space === 'company' ? 'active-company' : ''}" data-aq-space="company">
              <span class="space-dot company"></span>Công ty
            </button>
            <button type="button" class="anydo-mini-pill ${state.anydoQuick.space === 'personal' ? 'active-personal' : ''}" data-aq-space="personal">
              <span class="space-dot personal"></span>Cá nhân
            </button>
            <button type="button" class="anydo-mini-pill ${state.anydoQuick.when === 'today' ? 'active' : ''}" data-aq-when="today">Hôm nay</button>
            <button type="button" class="anydo-mini-pill ${state.anydoQuick.when === 'tomorrow' ? 'active' : ''}" data-aq-when="tomorrow">Ngày mai</button>
            <button type="button" class="anydo-mini-pill ${state.anydoQuick.when === 'nodate' ? 'active' : ''}" data-aq-when="nodate">Chưa đặt hạn</button>
          </div>
          <button type="button" class="anydo-mini-pill" id="btn-anydo-open-full">
            <i data-lucide="sliders-horizontal" style="width:12px;height:12px;"></i>Chi tiết (Deadline, BP...)
          </button>
        </div>
      </form>

      ${sections.map((sec) => {
        const isCollapsed = state.collapsedSections.has(sec.id);
        return `
          <section class="anydo-section ${sec.urgent ? 'is-urgent' : ''} ${isCollapsed ? 'collapsed' : ''}" data-sec-id="${sec.id}">
            <button type="button" class="anydo-section-head" data-toggle-sec="${sec.id}">
              <span class="anydo-section-left">
                <i data-lucide="chevron-down" class="anydo-chevron"></i>
                <span class="status-dot" style="background:${sec.dot}"></span>
                <span>${esc(sec.title)}</span>
              </span>
              <span class="page-count">${sec.items.length}</span>
            </button>
            <div class="anydo-section-body">
              ${sec.items.length === 0
                ? `<div class="anydo-section-empty"><span>${esc(sec.emptyText || '')}</span></div>`
                : sec.items.map((t) => renderTaskRow(t, { mode: sec.id === 'done_today' ? 'done' : 'anydo' })).join('')}
            </div>
          </section>
        `;
      }).join('')}
    </div>
  `;
}

/* ==========================================================================
   Any.do "Next 7 Days" Horizontal Day Columns Renderer
   ========================================================================== */
function getNext7DaysMeta() {
  const dowFull = ['Chủ Nhật', 'Thứ Hai', 'Thứ Ba', 'Thứ Tư', 'Thứ Năm', 'Thứ Sáu', 'Thứ Bảy'];
  const dowShort = ['CN', 'T2', 'T3', 'T4', 'T5', 'T6', 'T7'];
  const days = [];
  for (let i = 0; i < 7; i++) {
    const d = new Date();
    d.setDate(d.getDate() + i);
    const ymd = formatYmd(d);
    const dd = String(d.getDate()).padStart(2, '0');
    const mm = String(d.getMonth() + 1).padStart(2, '0');
    const dow = dowFull[d.getDay()];
    days.push({
      idx: i,
      ymd,
      primary: i === 0 ? 'Hôm nay' : (i === 1 ? 'Ngày mai' : dow),
      secondary: i <= 1 ? dow : `${dd}/${mm}`,
      shortDow: dowShort[d.getDay()],
      dom: d.getDate()
    });
  }
  return days;
}

function renderN7Card(task, idx = 0) {
  const isDone = task.status === 'done';
  const proj = state.projects.find((p) => p.id === task.projectId);
  const spaceLabel = proj ? proj.name : (task.space === 'personal' ? 'Cá nhân' : 'Công ty');
  const delay = Math.min(idx, 6) * 24;
  return `
    <article
      class="n7-card ${isDone ? 'is-done' : ''} ${state.selectedTaskId === task.id ? 'selected' : ''}"
      draggable="true"
      data-task-id="${esc(task.id)}"
      style="animation-delay:${delay}ms"
    >
      <button type="button" class="task-check ${isDone ? 'checked' : ''}" data-toggle-done="${esc(task.id)}" aria-label="Đánh dấu hoàn thành">
        <i data-lucide="check"></i>
      </button>
      <div class="n7-card-body">
        <div class="n7-card-title">${esc(task.title)}</div>
        <div class="n7-card-meta">
          <span class="n7-meta-item">
            <span class="space-dot ${task.space === 'personal' ? 'personal' : 'company'}" style="width:6px;height:6px;"></span>
            ${esc(spaceLabel)}
          </span>
          ${task.deadlineTime ? `<span class="n7-meta-item mono"><i data-lucide="bell"></i>${esc(task.deadlineTime)}</span>` : ''}
          ${task.recurrence && task.recurrence !== 'none' ? `<span class="n7-meta-item" title="${esc(RECURRENCE_LABELS[task.recurrence])}"><i data-lucide="repeat"></i></span>` : ''}
          ${task.status === 'blocked' ? `<span class="n7-meta-item danger"><i data-lucide="alert-triangle"></i>Kẹt: ${esc(task.blockedDept || task.department || 'BP')}</span>` : (task.department ? `<span class="n7-meta-item">${esc(task.department)}</span>` : '')}
          ${task.priority === 'urgent' || task.priority === 'high' ? `<span class="n7-priority-bar ${task.priority}" title="Ưu tiên ${esc(PRIORITY_LABELS[task.priority])}"></span>` : ''}
        </div>
      </div>
    </article>
  `;
}

function renderNext7Days(tasks) {
  const days = getNext7DaysMeta();
  const todayStr = days[0].ymd;
  const last7Str = days[6].ymd;

  const open = tasks.filter((t) => t.status !== 'done');
  const overdueTasks = open.filter((t) => t.deadlineDate && t.deadlineDate < todayStr);
  const beyondOrNoDate = open.filter((t) => {
    if (t.myDayDate === todayStr) return false;
    return !t.deadlineDate || t.deadlineDate > last7Str;
  });

  // Bucket tasks into each of the 7 days
  const bucketMap = new Map(days.map((d) => [d.ymd, []]));
  tasks.forEach((t) => {
    if (t.status === 'done') {
      if (t.completedAt && formatYmd(new Date(t.completedAt)) === todayStr) {
        bucketMap.get(todayStr).push(t);
      }
      return;
    }
    if (t.deadlineDate && bucketMap.has(t.deadlineDate)) {
      bucketMap.get(t.deadlineDate).push(t);
    } else if (t.myDayDate === todayStr) {
      bucketMap.get(todayStr).push(t);
    }
  });

  return `
    <div class="view-animate" style="display:flex;flex-direction:column;height:100%;min-height:0;">
      ${overdueTasks.length > 0 ? `
        <div class="n7-overdue-strip">
          <div style="display:flex;align-items:center;gap:8px;font-size:13px;">
            <span class="chip overdue mono"><i data-lucide="alert-circle"></i>Quá hạn: ${overdueTasks.length}</span>
            <span style="color:var(--text-secondary);">Có ${overdueTasks.length} công việc trễ deadline trước hôm nay</span>
          </div>
          <div style="display:flex;gap:6px;">
            <button type="button" class="btn-secondary" id="btn-n7-move-overdue" style="height:28px;font-size:12px;">Dời hết sang Hôm nay</button>
            <button type="button" class="btn-secondary" data-jump-nav="all" style="height:28px;font-size:12px;">Xem chi tiết</button>
          </div>
        </div>
      ` : ''}

      <!-- iPhone 1-Hand 7-Day Selector Bar -->
      <div class="n7-mob-daybar">
        ${days.map((d) => {
          const cnt = (bucketMap.get(d.ymd) || []).filter((x) => x.status !== 'done').length;
          const active = state.mobDayIndex === d.idx;
          return `
            <button type="button" class="n7-mob-day-pill ${active ? 'active' : ''}" data-n7-mob-day="${d.idx}">
              <span class="dow">${esc(d.shortDow)}</span>
              <span class="dom">${d.dom}</span>
              ${cnt > 0 ? `<span class="dot-ind"></span>` : `<span style="height:5px;"></span>`}
            </button>
          `;
        }).join('')}
        <button type="button" class="n7-mob-day-pill ${state.mobDayIndex === 'all' ? 'active' : ''}" data-n7-mob-day="all">
          <span class="dow">Xem</span>
          <span class="dom" style="font-size:12px;">7 ng</span>
          <span style="height:5px;"></span>
        </button>
      </div>

      <!-- 7 Horizontal Day Columns (Desktop) / Selected Day or All (iPhone) -->
      <div class="n7-board">
        ${days.map((d) => {
          const colTasks = bucketMap.get(d.ymd) || [];
          const openCnt = colTasks.filter((x) => x.status !== 'done').length;
          const isAdding = state.inlineAddDay === d.ymd;
          const mobVis = state.mobDayIndex === 'all' || state.mobDayIndex === d.idx;
          return `
            <section class="n7-col ${d.idx === 0 ? 'is-today' : ''} ${mobVis ? 'mob-day-visible' : ''}" data-n7-day="${d.ymd}">
              <div class="n7-col-head">
                <div class="n7-col-title-wrap">
                  <span class="n7-col-primary">${esc(d.primary)}</span>
                  <span class="n7-col-secondary">${esc(d.secondary)}</span>
                </div>
                ${openCnt > 0 ? `<span class="n7-col-count">${openCnt}</span>` : ''}
              </div>

              <div class="n7-cards">
                ${colTasks.map((t, i) => renderN7Card(t, i)).join('')}
              </div>

              ${isAdding ? `
                <form class="n7-inline-form" data-n7-add-form="${d.ymd}">
                  <input type="text" placeholder="Nhập việc cho ${esc(d.primary)}... (Enter)" autofocus required>
                  <div class="inline-add-actions">
                    <span style="font-size:11px;color:var(--text-muted);">${state.spaceFilter === 'personal' ? 'Cá nhân' : 'Công ty'}</span>
                    <div style="display:flex;gap:4px;">
                      <button type="button" class="btn-secondary" style="height:26px;padding:0 8px;font-size:12px;" data-n7-add-cancel>Hủy</button>
                      <button type="submit" class="btn-primary" style="height:26px;padding:0 10px;font-size:12px;">Thêm</button>
                    </div>
                  </div>
                </form>
              ` : `
                <button type="button" class="n7-add-btn" data-n7-add-open="${d.ymd}">
                  <i data-lucide="plus"></i><span>Thêm việc</span>
                </button>
              `}
            </section>
          `;
        }).join('')}
      </div>

      ${beyondOrNoDate.length > 0 ? `
        <button type="button" class="n7-footer-link" data-jump-nav="all">
          <i data-lucide="clipboard-list" style="width:14px;height:14px;"></i>
          <span>Còn <strong>${beyondOrNoDate.length}</strong> việc sau 7 ngày / chưa đặt hạn — Xem trong Tất cả công việc</span>
          <i data-lucide="arrow-right" style="width:13px;height:13px;"></i>
        </button>
      ` : ''}
    </div>
  `;
}

function renderListView(tasks) {
  if (state.nav === 'myday' || state.nav === 'today' || state.nav === 'all') return renderAnyDoDashboard(tasks);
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
  const useNext7 = state.view === 'next7' && !forceList;
  const useKanban = state.view === 'kanban' && !forceList;
  const useCalendar = (state.view === 'calendar' || state.nav === 'calendar') && state.nav !== 'archived';
  container.classList.toggle('kanban-mode', useKanban || useNext7);

  let html = '';
  if ((state.nav === 'myday' || state.nav === 'all') && !useCalendar && !useNext7) {
    html += renderTodaySummaryStrip();
  }

  if (useCalendar) {
    html += renderCalendarView(filtered);
  } else if (useNext7) {
    html += renderNext7Days(filtered);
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

  // Next 7 Days Mobile Day Switcher, Overdue Batch Move, Inline Day Add & Drag-to-Reschedule
  container.querySelectorAll('[data-n7-mob-day]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const val = btn.dataset.n7MobDay;
      state.mobDayIndex = val === 'all' ? 'all' : Number(val);
      renderAll();
    });
  });

  container.querySelector('#btn-n7-move-overdue')?.addEventListener('click', () => {
    const todayStr = formatYmd();
    const overdue = getActiveTasks().filter((t) => t.status !== 'done' && t.deadlineDate && t.deadlineDate < todayStr);
    overdue.forEach((t) => {
      updateTask(t.id, { deadlineDate: todayStr }, { logText: 'Dời việc quá hạn sang Hôm nay' });
    });
    showToast(`Đã dời ${overdue.length} việc quá hạn sang Hôm nay`);
  });

  container.querySelectorAll('[data-n7-add-open]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.inlineAddDay = btn.dataset.n7AddOpen;
      renderAll();
      setTimeout(() => container.querySelector('[data-n7-add-form] input')?.focus(), 20);
    });
  });

  container.querySelectorAll('[data-n7-add-cancel]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.inlineAddDay = null;
      renderAll();
    });
  });

  container.querySelectorAll('[data-n7-add-form]').forEach((form) => {
    form.addEventListener('submit', (e) => {
      e.preventDefault();
      const raw = form.querySelector('input').value.trim();
      if (!raw) return;
      const ymd = form.dataset.n7AddForm;
      const parsed = parseQuickInput(raw);
      createTask({
        title: parsed.title || raw,
        space: parsed.space || getDefaultSpaceForCurrentNav(),
        projectId: state.nav.startsWith('project:') ? state.nav.slice(8) : '',
        duration: parsed.duration || '15m',
        priority: parsed.priority || 'medium',
        deadlineDate: ymd
      });
      state.inlineAddDay = null;
      renderAll();
      showToast(`Đã thêm việc vào ngày ${formatDateTimeVi(ymd)}`);
    });
  });

  container.querySelectorAll('.n7-card').forEach((cardEl) => {
    cardEl.addEventListener('dragstart', (e) => {
      state.dragTaskId = cardEl.dataset.taskId;
      cardEl.classList.add('dragging');
      e.dataTransfer.effectAllowed = 'move';
      e.dataTransfer.setData('text/plain', cardEl.dataset.taskId);
    });
    cardEl.addEventListener('dragend', () => {
      cardEl.classList.remove('dragging');
      state.dragTaskId = null;
      container.querySelectorAll('.n7-col.drag-over').forEach((c) => c.classList.remove('drag-over'));
    });
  });

  container.querySelectorAll('.n7-col').forEach((colEl) => {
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
      const targetYmd = colEl.dataset.n7Day;
      if (!taskId || !targetYmd) return;
      const task = state.tasks.find((t) => t.id === taskId);
      if (!task || task.deadlineDate === targetYmd) return;
      updateTask(taskId, { deadlineDate: targetYmd, myDayDate: targetYmd === formatYmd() ? targetYmd : '' }, {
        logText: `Kéo thả đổi deadline sang ${formatDateTimeVi(targetYmd)}`
      });
      showToast(`Đã dời sang ${formatDateTimeVi(targetYmd)}`);
    });
  });

  // Any.do Dashboard interactions: collapse sections, inline quick-add, pin to Today, clear filters
  container.querySelectorAll('[data-toggle-sec]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const sid = btn.dataset.toggleSec;
      if (state.collapsedSections.has(sid)) state.collapsedSections.delete(sid);
      else state.collapsedSections.add(sid);
      const secEl = container.querySelector(`.anydo-section[data-sec-id="${sid}"]`);
      if (secEl) secEl.classList.toggle('collapsed', state.collapsedSections.has(sid));
    });
  });

  container.querySelectorAll('[data-aq-space]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.anydoQuick.space = btn.dataset.aqSpace;
      renderAll();
      document.getElementById('anydo-quick-input')?.focus();
    });
  });

  container.querySelectorAll('[data-aq-when]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.anydoQuick.when = btn.dataset.aqWhen;
      renderAll();
      document.getElementById('anydo-quick-input')?.focus();
    });
  });

  container.querySelector('#btn-anydo-open-full')?.addEventListener('click', () => {
    const typed = document.getElementById('anydo-quick-input')?.value.trim() || '';
    const dl = state.anydoQuick.when === 'today' ? formatYmd() : (state.anydoQuick.when === 'tomorrow' ? addDaysYmd(1) : '');
    openCaptureModal({ space: state.anydoQuick.space, deadlineDate: dl });
    if (typed) {
      document.getElementById('cap-title').value = typed;
    }
  });

  container.querySelector('#anydo-quick-form')?.addEventListener('submit', (e) => {
    e.preventDefault();
    const input = document.getElementById('anydo-quick-input');
    const raw = input?.value.trim();
    if (!raw) return;
    const parsed = parseQuickInput(raw);
    const dl = parsed.deadlineDate || (
      state.anydoQuick.when === 'today' ? formatYmd() : (state.anydoQuick.when === 'tomorrow' ? addDaysYmd(1) : '')
    );
    createTask({
      title: parsed.title || raw,
      space: parsed.space || state.anydoQuick.space,
      duration: parsed.duration || '15m',
      priority: parsed.priority || 'medium',
      deadlineDate: dl,
      myDayDate: state.anydoQuick.when === 'today' ? formatYmd() : ''
    });
    showToast('Đã thêm vào danh sách và đồng bộ Firebase');
  });

  container.querySelectorAll('[data-toggle-myday]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      const id = btn.dataset.toggleMyday;
      const t = state.tasks.find((x) => x.id === id);
      if (!t) return;
      const todayStr = formatYmd();
      const pinning = t.myDayDate !== todayStr;
      updateTask(id, { myDayDate: pinning ? todayStr : '' }, {
        logText: pinning ? 'Ghim lên việc Hôm nay' : 'Bỏ ghim khỏi Hôm nay'
      });
      showToast(pinning ? 'Đã đưa việc lên mục Hôm nay' : 'Đã bỏ ghim khỏi Hôm nay');
    });
  });

  container.querySelector('#btn-reset-all-filters')?.addEventListener('click', () => {
    state.spaceFilter = 'all';
    state.onlyQuick = false;
    state.onlyHigh = false;
    state.searchQuery = '';
    const si = document.getElementById('inline-search');
    if (si) si.value = '';
    renderAll();
  });

  container.querySelectorAll('[data-mob-ktab]').forEach((btn) => {
    btn.addEventListener('click', () => {
      state.mobKanbanTab = btn.dataset.mobKtab;
      renderAll();
    });
  });

  container.querySelectorAll('[data-quick-status]').forEach((btn) => {
    btn.addEventListener('click', (e) => {
      e.stopPropagation();
      const id = btn.dataset.qid;
      const st = btn.dataset.quickStatus;
      const t = state.tasks.find((x) => x.id === id);
      if (!t) return;
      const patch = { status: st, completedAt: null };
      if (st === 'blocked' && !t.blockedDept && t.department) patch.blockedDept = t.department;
      if (st === 'pending') patch.blockedDept = '';
      updateTask(id, patch, { logText: st === 'blocked' ? 'Chuyển nhanh sang Kẹt bộ phận' : 'Đã gỡ kẹt bộ phận' });
      showToast(st === 'blocked' ? 'Đã chuyển sang Kẹt bộ phận' : 'Đã gỡ kẹt bộ phận');
    });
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

  const projOpts = getProjectOptions(task.space);
  setCustomSelectTrigger(document.getElementById('d-project-trigger'), projOpts, task.projectId || '', 'Không phân danh mục');
  setCustomSelectTrigger(document.getElementById('d-status-trigger'), STATUS_OPTIONS, task.status || 'pending', 'Chưa hoàn thành');
  setCustomSelectTrigger(document.getElementById('d-priority-trigger'), PRIORITY_OPTIONS, task.priority || 'medium', 'Trung bình');
  setCustomSelectTrigger(document.getElementById('d-recurrence-trigger'), RECURRENCE_OPTIONS, task.recurrence || 'none', 'Không lặp');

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

  document.getElementById('d-project-trigger').addEventListener('click', (e) => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (!t) return;
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Chọn danh mục',
      options: getProjectOptions(t.space),
      value: t.projectId || '',
      onSelect: (val) => updateTask(t.id, { projectId: val })
    });
  });

  document.getElementById('d-status-trigger').addEventListener('click', (e) => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (!t) return;
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Trạng thái công việc',
      options: STATUS_OPTIONS,
      value: t.status || 'pending',
      onSelect: (st) => {
        if (st === 'done') {
          toggleTaskComplete(t.id);
        } else {
          const patch = { status: st, completedAt: null };
          if (st === 'blocked' && !t.blockedDept && t.department) patch.blockedDept = t.department;
          if (st === 'pending') patch.blockedDept = '';
          updateTask(t.id, patch, {
            logText: st === 'blocked' ? `Đánh dấu kẹt bộ phận ${patch.blockedDept || ''}` : 'Chuyển sang Chưa hoàn thành'
          });
        }
      }
    });
  });

  document.getElementById('d-priority-trigger').addEventListener('click', (e) => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (!t) return;
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Mức độ ưu tiên',
      options: PRIORITY_OPTIONS,
      value: t.priority || 'medium',
      onSelect: (val) => updateTask(t.id, { priority: val })
    });
  });

  document.getElementById('d-recurrence-trigger').addEventListener('click', (e) => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (!t) return;
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Lặp lại định kỳ',
      options: RECURRENCE_OPTIONS,
      value: t.recurrence || 'none',
      onSelect: (val) => updateTask(t.id, { recurrence: val })
    });
  });

  document.getElementById('d-dept-pick').addEventListener('click', (e) => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (!t) return;
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Giao tới bộ phận',
      options: getDepartmentOptions(),
      value: t.department || '',
      onSelect: (val) => updateTask(t.id, { department: val }, { logText: `Giao tới bộ phận ${val}` })
    });
  });

  document.getElementById('d-blocked-pick').addEventListener('click', (e) => {
    const t = state.tasks.find((x) => x.id === state.selectedTaskId);
    if (!t) return;
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Kẹt ở bộ phận nào',
      options: [{ value: '', label: 'Không bị kẹt', color: '#4cc38a' }, ...getDepartmentOptions()],
      value: t.blockedDept || '',
      onSelect: (val) => updateTask(
        t.id,
        { blockedDept: val, status: val ? 'blocked' : 'pending' },
        { logText: val ? `Kẹt ở bộ phận ${val}` : 'Đã gỡ kẹt bộ phận' }
      )
    });
  });

  document.querySelectorAll('#d-duration-seg .seg-mini-btn').forEach((btn) => {
    btn.addEventListener('click', () => {
      if (state.selectedTaskId) updateTask(state.selectedTaskId, { duration: btn.dataset.val });
    });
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
  const list = state.projects.filter((p) => p.space === space);
  let targetId = list[0]?.id || '';
  if (state.nav.startsWith('project:')) {
    const pid = state.nav.slice(8);
    if (list.some((p) => p.id === pid)) targetId = pid;
  }
  state.captureForm.projectId = targetId;
  setCustomSelectTrigger(
    document.getElementById('cap-project-trigger'),
    getProjectOptions(space),
    targetId,
    'Không phân danh mục'
  );
}

function syncCaptureCustomSelects() {
  const activeSpace = document.querySelector('#cap-space-seg .seg-mini-btn.active')?.dataset.val || 'company';
  setCustomSelectTrigger(document.getElementById('cap-project-trigger'), getProjectOptions(activeSpace), state.captureForm.projectId, 'Không phân danh mục');
  setCustomSelectTrigger(document.getElementById('cap-status-trigger'), STATUS_OPTIONS, state.captureForm.status, 'Chưa hoàn thành');
  setCustomSelectTrigger(document.getElementById('cap-priority-trigger'), PRIORITY_OPTIONS, state.captureForm.priority, 'Trung bình');
  setCustomSelectTrigger(document.getElementById('cap-duration-trigger'), DURATION_OPTIONS, state.captureForm.duration, '15 phút');

  // Sync quick chips visual active states
  document.querySelectorAll('[data-cap-quick]').forEach((btn) => {
    const q = btn.dataset.capQuick;
    const isActive =
      (q === 'today' && state.captureDates.deadlineDate === formatYmd()) ||
      (q === 'tomorrow' && state.captureDates.deadlineDate === addDaysYmd(1)) ||
      (q === '5m' && state.captureForm.duration === '5m') ||
      (q === 'blocked' && state.captureForm.status === 'blocked') ||
      (q === 'high' && state.captureForm.priority === 'high');
    btn.classList.toggle('active', isActive);
  });
}

function syncCaptureDateTriggers() {
  const cd = state.captureDates;
  updateTriggerButton(document.getElementById('cap-deadline-trigger'), cd.deadlineDate, cd.deadlineTime, 'Chọn ngày & giờ deadline...', { highlightDeadline: true });
  updateTriggerButton(document.getElementById('cap-assigned-at-trigger'), cd.assignedAtDate, cd.assignedAtTime, 'Chọn giờ giao task...');
  updateTriggerButton(document.getElementById('cap-expected-trigger'), cd.expectedResultDate, cd.expectedResultTime, 'Chọn dự kiến có kết quả...');
  syncCaptureCustomSelects();
}

function openCaptureModal(prefill = {}) {
  const modal = document.getElementById('capture-modal');
  const defaultSpace = prefill.space || getDefaultSpaceForCurrentNav();
  document.getElementById('cap-title').value = '';
  document.getElementById('cap-preview-pills').innerHTML = '';

  document.querySelectorAll('#cap-space-seg .seg-mini-btn').forEach((btn) => {
    btn.classList.toggle('active', btn.dataset.val === defaultSpace);
  });

  state.captureForm = {
    projectId: '',
    status: state.nav === 'blocked' ? 'blocked' : 'pending',
    priority: prefill.priority || 'medium',
    duration: state.nav === 'quick5' ? '5m' : (prefill.duration || '15m')
  };
  populateCaptureProjects(defaultSpace);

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

  // On iPhone start with details cleanly collapsed so keyboard never hides Save button
  const grid = document.getElementById('cap-details-grid');
  const moreIcon = document.getElementById('cap-more-icon');
  if (window.innerWidth <= 768) {
    grid.classList.add('mob-collapsed');
    if (moreIcon) moreIcon.style.transform = '';
  } else {
    grid.classList.remove('mob-collapsed');
  }

  modal.classList.add('open');
  setTimeout(() => document.getElementById('cap-title').focus(), 60);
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
  const statusVal = blockedDept && state.captureForm.status === 'pending'
    ? 'blocked'
    : state.captureForm.status;

  createTask({
    title: parsed.title || raw,
    space,
    projectId: state.captureForm.projectId,
    status: statusVal,
    isInbox: state.nav === 'inbox',
    duration: parsed.duration || state.captureForm.duration,
    priority: parsed.priority || state.captureForm.priority,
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

  // Mobile expand/collapse full detail fields
  document.getElementById('btn-cap-toggle-more').addEventListener('click', () => {
    const grid = document.getElementById('cap-details-grid');
    const collapsed = grid.classList.toggle('mob-collapsed');
    const icon = document.getElementById('cap-more-icon');
    if (icon) icon.style.transform = collapsed ? '' : 'rotate(180deg)';
  });

  // 1-Tap Quick Chips inside Capture Modal
  document.querySelectorAll('[data-cap-quick]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const q = btn.dataset.capQuick;
      if (q === 'today') {
        state.captureDates.deadlineDate = state.captureDates.deadlineDate === formatYmd() ? '' : formatYmd();
      } else if (q === 'tomorrow') {
        state.captureDates.deadlineDate = state.captureDates.deadlineDate === addDaysYmd(1) ? '' : addDaysYmd(1);
      } else if (q === '5m') {
        state.captureForm.duration = state.captureForm.duration === '5m' ? '15m' : '5m';
      } else if (q === 'blocked') {
        state.captureForm.status = state.captureForm.status === 'blocked' ? 'pending' : 'blocked';
      } else if (q === 'high') {
        state.captureForm.priority = state.captureForm.priority === 'high' ? 'medium' : 'high';
      }
      syncCaptureDateTriggers();
    });
  });

  document.querySelectorAll('#cap-space-seg .seg-mini-btn').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#cap-space-seg .seg-mini-btn').forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      populateCaptureProjects(btn.dataset.val);
    });
  });

  // Custom Select triggers inside Capture Modal
  document.getElementById('cap-project-trigger').addEventListener('click', (e) => {
    const activeSpace = document.querySelector('#cap-space-seg .seg-mini-btn.active')?.dataset.val || 'company';
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Chọn danh mục',
      options: getProjectOptions(activeSpace),
      value: state.captureForm.projectId,
      onSelect: (val) => { state.captureForm.projectId = val; syncCaptureCustomSelects(); }
    });
  });

  document.getElementById('cap-status-trigger').addEventListener('click', (e) => {
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Trạng thái công việc',
      options: STATUS_OPTIONS,
      value: state.captureForm.status,
      onSelect: (val) => { state.captureForm.status = val; syncCaptureCustomSelects(); }
    });
  });

  document.getElementById('cap-priority-trigger').addEventListener('click', (e) => {
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Mức độ ưu tiên',
      options: PRIORITY_OPTIONS,
      value: state.captureForm.priority,
      onSelect: (val) => { state.captureForm.priority = val; syncCaptureCustomSelects(); }
    });
  });

  document.getElementById('cap-duration-trigger').addEventListener('click', (e) => {
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Thời lượng ước tính',
      options: DURATION_OPTIONS,
      value: state.captureForm.duration,
      onSelect: (val) => { state.captureForm.duration = val; syncCaptureCustomSelects(); }
    });
  });

  document.getElementById('cap-dept-pick').addEventListener('click', (e) => {
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Giao tới bộ phận',
      options: getDepartmentOptions(),
      value: document.getElementById('cap-department').value.trim(),
      onSelect: (val) => { document.getElementById('cap-department').value = val; }
    });
  });

  document.getElementById('cap-blocked-pick').addEventListener('click', (e) => {
    openCustomSelect({
      anchorEl: e.currentTarget,
      title: 'Kẹt ở bộ phận nào',
      options: [{ value: '', label: 'Không bị kẹt', color: '#4cc38a' }, ...getDepartmentOptions()],
      value: document.getElementById('cap-blocked-dept').value.trim(),
      onSelect: (val) => {
        document.getElementById('cap-blocked-dept').value = val;
        if (val) {
          state.captureForm.status = 'blocked';
          syncCaptureCustomSelects();
        }
      }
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
      state.captureForm.duration = p.duration;
    }
    if (p.priority) {
      pills.push(`<span class="chip overdue">Ưu tiên: ${PRIORITY_LABELS[p.priority]}</span>`);
      state.captureForm.priority = p.priority;
    }
    if (p.deadlineDate) {
      pills.push(`<span class="chip today">Deadline: ${formatDateTimeVi(p.deadlineDate)}</span>`);
      state.captureDates.deadlineDate = p.deadlineDate;
    }
    if (p.space) {
      pills.push(`<span class="chip">${p.space === 'personal' ? 'Cá nhân' : 'Công ty'}</span>`);
      document.querySelectorAll('#cap-space-seg .seg-mini-btn').forEach((b) =>
        b.classList.toggle('active', b.dataset.val === p.space)
      );
      populateCaptureProjects(p.space);
    }
    syncCaptureDateTriggers();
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
function applyTheme(theme, { animateIcon = false } = {}) {
  document.documentElement.setAttribute('data-theme', theme);
  localStorage.setItem('tino_task_theme', theme);
  document.getElementById('meta-theme-color').setAttribute('content', theme === 'dark' ? '#141416' : '#fafafa');
  const iconName = theme === 'dark' ? 'sun' : 'moon';
  ['icon-theme', 'icon-theme-mob'].forEach((id) => {
    const el = document.getElementById(id);
    if (el) el.setAttribute('data-lucide', iconName);
  });
  if (window.lucide) window.lucide.createIcons();
  if (animateIcon) {
    ['btn-theme-toggle', 'btn-theme-toggle-mob'].forEach((id) => {
      const svg = document.querySelector(`#${id} svg`);
      if (svg) {
        svg.classList.remove('icon-theme-spin');
        void svg.offsetWidth;
        svg.classList.add('icon-theme-spin');
      }
    });
  }
}

function toggleTheme(evt = null) {
  const next = (document.documentElement.getAttribute('data-theme') || 'dark') === 'dark' ? 'light' : 'dark';
  const prefersReduced = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;

  // Radial View Transition radiating smoothly from the clicked toggle button!
  if (!prefersReduced && typeof document.startViewTransition === 'function') {
    const btn = evt?.currentTarget || document.getElementById('btn-theme-toggle');
    const rect = btn?.getBoundingClientRect();
    const x = rect ? rect.left + rect.width / 2 : window.innerWidth / 2;
    const y = rect ? rect.top + rect.height / 2 : 28;
    const endRadius = Math.hypot(Math.max(x, window.innerWidth - x), Math.max(y, window.innerHeight - y));

    const transition = document.startViewTransition(() => {
      applyTheme(next, { animateIcon: true });
    });

    transition.ready.then(() => {
      document.documentElement.animate(
        {
          clipPath: [
            `circle(0px at ${x}px ${y}px)`,
            `circle(${endRadius}px at ${x}px ${y}px)`
          ]
        },
        {
          duration: 460,
          easing: 'cubic-bezier(0.22, 1, 0.36, 1)',
          pseudoElement: '::view-transition-new(root)'
        }
      );
    }).catch(() => {});
    return;
  }

  // Smooth CSS fallback for browsers without View Transitions
  document.documentElement.classList.add('theme-smooth');
  applyTheme(next, { animateIcon: true });
  setTimeout(() => document.documentElement.classList.remove('theme-smooth'), 360);
}

const WALLPAPERS = [
  { id: 'fuji', label: 'Núi Phú Sĩ Hoàng Hôn' },
  { id: 'aurora', label: 'Đêm Bắc Cực' },
  { id: 'pine', label: 'Rừng Thông Tối' },
  { id: 'none', label: 'Tối giản (Không nền)' }
];

function applyWallpaper(id) {
  const valid = WALLPAPERS.some((w) => w.id === id) ? id : 'fuji';
  state.wallpaper = valid;
  localStorage.setItem('tino_task_wallpaper', valid);
  document.getElementById('main-area')?.setAttribute('data-wallpaper', valid);
}

function cycleWallpaper() {
  const idx = WALLPAPERS.findIndex((w) => w.id === state.wallpaper);
  const next = WALLPAPERS[(idx + 1) % WALLPAPERS.length];
  applyWallpaper(next.id);
  showToast(`Hình nền: ${next.label}`);
}

function switchNav(navId) {
  state.nav = navId;
  state.inlineAddCol = null;
  state.inlineAddDay = null;
  if (navId === 'next7') state.view = 'next7';
  else if (navId === 'calendar') state.view = 'calendar';
  else if (navId === 'myday' || navId === 'all') state.view = 'list';

  document.getElementById('sidebar').classList.remove('mobile-open');
  document.getElementById('sidebar-backdrop').classList.remove('open');
  renderAll();
  if (window.innerWidth <= 768) {
    window.scrollTo({ top: 0, behavior: 'instant' });
  }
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
  document.getElementById('btn-mob-search-toggle')?.addEventListener('click', () => {
    const tb = document.getElementById('toolbar');
    const open = tb.classList.toggle('mob-search-open');
    document.getElementById('btn-mob-search-toggle').classList.toggle('active', open);
    if (open) {
      setTimeout(() => document.getElementById('inline-search')?.focus(), 40);
    }
  });

  document.getElementById('btn-wallpaper-cycle')?.addEventListener('click', cycleWallpaper);
  document.getElementById('btn-theme-toggle').addEventListener('click', (e) => toggleTheme(e));
  document.getElementById('btn-theme-toggle-mob')?.addEventListener('click', (e) => toggleTheme(e));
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
      if (state.csel.open) { closeCustomSelect(); return; }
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
    } else if (e.key === '1') { state.view = 'next7'; renderAll(); }
    else if (e.key === '2') { state.view = 'list'; renderAll(); }
    else if (e.key === '3') { state.view = 'kanban'; renderAll(); }
    else if (e.key === '4') { state.view = 'calendar'; renderAll(); }
  });
}

/* ==========================================================================
   Bootstrap
   ========================================================================== */
function boot() {
  applyTheme(localStorage.getItem('tino_task_theme') || 'dark');
  applyWallpaper(localStorage.getItem('tino_task_wallpaper') || 'fuji');
  bindCustomSelectEvents();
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
