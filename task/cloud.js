import { initializeApp } from 'https://www.gstatic.com/firebasejs/11.6.1/firebase-app.js';
import {
  initializeFirestore,
  getFirestore,
  persistentLocalCache,
  persistentMultipleTabManager,
  collection,
  doc,
  setDoc,
  deleteDoc,
  writeBatch,
  onSnapshot
} from 'https://www.gstatic.com/firebasejs/11.6.1/firebase-firestore.js';

const FIREBASE_CONFIG = {
  apiKey: 'AIzaSyAORs3ad5xDKZoGzqR_feTDamgL0gk3bPA',
  authDomain: 'passionstar-2014d.firebaseapp.com',
  projectId: 'passionstar-2014d',
  storageBucket: 'passionstar-2014d.firebasestorage.app',
  messagingSenderId: '1079694484883',
  appId: '1:1079694484883:web:b9384b178b9030a4fef466'
};

const TASKS_COLLECTION = 'tino_personal_tasks';
const CONFIG_COLLECTION = 'tino_personal_meta';
const CONFIG_DOC_ID = 'config';

export const DEFAULT_PROJECTS = [
  { id: 'p_daily', space: 'personal', name: 'Lặt vặt hằng ngày', color: '#14b8a6' },
  { id: 'p_finance', space: 'personal', name: 'Tài chính & Giấy tờ', color: '#10b981' },
  { id: 'p_life', space: 'personal', name: 'Sức khỏe & Gia đình', color: '#06b6d4' },
  { id: 'c_ops', space: 'company', name: 'Vận hành & Team', color: '#5e6ad2' },
  { id: 'c_partner', space: 'company', name: 'Khách hàng & Đối tác', color: '#3b82f6' },
  { id: 'c_internal', space: 'company', name: 'Việc nội bộ & Đề xuất', color: '#8b5cf6' }
];

export const DEFAULT_DEPARTMENTS = [
  'Media',
  'Kế toán',
  'HR / Admin',
  'Makeup',
  'MC / Idol',
  'Kỹ thuật / IT',
  'Đối tác / NCC',
  'Cá nhân'
];

export const DEFAULT_SETTINGS = {
  staleWarnDays: 2,
  staleCritDays: 4,
  soundEnabled: true,
  browserNotify: false,
  telegramBotToken: '',
  telegramChatId: '',
  telegramAutoReminder: false,
  cloudSeeded: false
};

export function formatYmd(date = new Date()) {
  const y = date.getFullYear();
  const m = String(date.getMonth() + 1).padStart(2, '0');
  const d = String(date.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

export function formatHm(date = new Date()) {
  const h = String(date.getHours()).padStart(2, '0');
  const m = String(date.getMinutes()).padStart(2, '0');
  return `${h}:${m}`;
}

export function addDaysYmd(days) {
  const d = new Date();
  d.setDate(d.getDate() + days);
  return formatYmd(d);
}

/**
 * Normalize legacy or partial task docs into the unified operational schema.
 */
export function normalizeTask(raw) {
  if (!raw || typeof raw !== 'object') return null;
  let status = raw.status || 'pending';
  let isInbox = Boolean(raw.isInbox);
  if (status === 'inbox') {
    status = 'pending';
    isInbox = true;
  } else if (status === 'todo' || status === 'doing') {
    status = 'pending';
  } else if (status === 'waiting') {
    status = 'blocked';
  }
  if (!['pending', 'blocked', 'done'].includes(status)) {
    status = 'pending';
  }

  const createdAt = Number(raw.createdAt) || Date.now();
  const createdDateObj = new Date(createdAt);

  return {
    id: String(raw.id || ''),
    title: String(raw.title || '').trim(),
    space: raw.space === 'personal' ? 'personal' : 'company',
    projectId: String(raw.projectId || ''),
    status, // pending (Chưa hoàn thành) | blocked (Kẹt ở bộ phận) | done (Hoàn thành)
    isInbox,
    priority: ['urgent', 'high', 'medium', 'low'].includes(raw.priority) ? raw.priority : 'medium',
    duration: ['5m', '15m', '30m', '60m'].includes(raw.duration) ? raw.duration : '15m',

    // Deadline (explicit deadline with countdown)
    deadlineDate: String(raw.deadlineDate || raw.dueDate || ''),
    deadlineTime: String(raw.deadlineTime || raw.dueTime || ''),
    myDayDate: String(raw.myDayDate || ''),

    // Operational delegation & bottleneck tracking
    assignedBy: String(raw.assignedBy || ''),
    assignedAtDate: String(raw.assignedAtDate || formatYmd(createdDateObj)),
    assignedAtTime: String(raw.assignedAtTime || formatHm(createdDateObj)),
    department: String(raw.department || ''),
    progressNote: String(raw.progressNote || ''),
    blockedDept: String(raw.blockedDept || (status === 'blocked' ? (raw.department || raw.person || '') : '')),
    expectedResultDate: String(raw.expectedResultDate || ''),
    expectedResultTime: String(raw.expectedResultTime || ''),

    recurrence: ['none', 'daily', 'weekdays', 'weekly', 'monthly'].includes(raw.recurrence) ? raw.recurrence : 'none',
    notes: String(raw.notes || ''),
    subtasks: Array.isArray(raw.subtasks) ? raw.subtasks : [],
    createdAt,
    updatedAt: Number(raw.updatedAt) || createdAt,
    lastTouchedAt: Number(raw.lastTouchedAt) || Number(raw.updatedAt) || createdAt,
    completedAt: raw.completedAt ? Number(raw.completedAt) : null,

    // Separate Archive state
    archived: Boolean(raw.archived),
    archivedAt: raw.archivedAt ? Number(raw.archivedAt) : null,

    activity: Array.isArray(raw.activity) ? raw.activity : []
  };
}

export function buildStarterTasks() {
  const now = Date.now();
  const dayMs = 86400000;
  return [
    normalizeTask({
      id: 'starter_1',
      title: 'Duyệt & thanh toán hóa đơn thi công bảng hiệu',
      space: 'company',
      projectId: 'c_internal',
      status: 'blocked',
      priority: 'high',
      duration: '5m',
      deadlineDate: addDaysYmd(1),
      deadlineTime: '17:00',
      assignedBy: 'Sếp',
      assignedAtDate: addDaysYmd(-3),
      assignedAtTime: '09:30',
      department: 'Kế toán',
      progressNote: 'Đã gửi file PDF giấy đề nghị thanh toán qua nhóm',
      blockedDept: 'Kế toán',
      expectedResultDate: formatYmd(),
      expectedResultTime: '16:30',
      notes: 'Kiểm tra lại số tài khoản nhận tiền trước khi kế toán giải ngân.',
      subtasks: [
        { id: 'st_1', text: 'Kiểm tra file hợp đồng & số tiền', done: true },
        { id: 'st_2', text: 'Nhận ủy nhiệm chi từ Kế toán', done: false }
      ],
      createdAt: now - 3 * dayMs,
      updatedAt: now - 3 * dayMs,
      lastTouchedAt: now - 3 * dayMs,
      activity: [{ at: now - 3 * dayMs, text: 'Giao việc tới bộ phận Kế toán' }]
    }),
    normalizeTask({
      id: 'starter_2',
      title: 'Chốt lịch chụp bộ ảnh Idol tuần tới',
      space: 'company',
      projectId: 'c_ops',
      status: 'pending',
      priority: 'high',
      duration: '15m',
      deadlineDate: formatYmd(),
      deadlineTime: '18:00',
      assignedBy: 'Anh Tino',
      assignedAtDate: addDaysYmd(-1),
      assignedAtTime: '14:15',
      department: 'Media',
      progressNote: 'Media đang kiểm tra lịch trống studio & giờ makeup',
      blockedDept: '',
      expectedResultDate: formatYmd(),
      expectedResultTime: '17:30',
      notes: 'Chốt xong thì cập nhật lên Timeline Makeup & Live.',
      createdAt: now - 1 * dayMs,
      updatedAt: now - 1 * dayMs,
      lastTouchedAt: now - 1 * dayMs,
      activity: [{ at: now - 1 * dayMs, text: 'Tạo việc và giao bộ phận Media' }]
    }),
    normalizeTask({
      id: 'starter_3',
      title: 'Thanh toán tiền điện nước và phí quản lý tháng này',
      space: 'personal',
      projectId: 'p_finance',
      status: 'pending',
      priority: 'medium',
      duration: '5m',
      deadlineDate: addDaysYmd(2),
      deadlineTime: '20:00',
      assignedBy: 'Tự giao',
      assignedAtDate: addDaysYmd(-2),
      assignedAtTime: '10:00',
      department: 'Cá nhân',
      progressNote: 'Chờ mở app MB Bank thanh toán',
      blockedDept: '',
      expectedResultDate: formatYmd(),
      expectedResultTime: '20:00',
      recurrence: 'monthly',
      notes: 'Lưu ảnh biên lai sau khi chuyển khoản.',
      createdAt: now - 2 * dayMs,
      updatedAt: now - 2 * dayMs,
      lastTouchedAt: now - 2 * dayMs,
      activity: [{ at: now - 2 * dayMs, text: 'Tạo việc định kỳ hằng tháng' }]
    }),
    normalizeTask({
      id: 'starter_4',
      title: 'Theo dõi đơn giao vật tư makeup bổ sung',
      space: 'company',
      projectId: 'c_partner',
      status: 'blocked',
      priority: 'medium',
      duration: '5m',
      deadlineDate: addDaysYmd(-1),
      deadlineTime: '15:00',
      assignedBy: 'Team Makeup',
      assignedAtDate: addDaysYmd(-5),
      assignedAtTime: '11:20',
      department: 'Đối tác / NCC',
      progressNote: 'Đã cọc 50%, đang đợi nhà cung cấp gửi mã vận đơn',
      blockedDept: 'Đối tác / NCC',
      expectedResultDate: addDaysYmd(1),
      expectedResultTime: '12:00',
      notes: 'Cần hàng về trước buổi live thứ 6.',
      createdAt: now - 5 * dayMs,
      updatedAt: now - 5 * dayMs,
      lastTouchedAt: now - 5 * dayMs,
      activity: [{ at: now - 5 * dayMs, text: 'Đặt hàng với Đối tác / NCC' }]
    }),
    normalizeTask({
      id: 'starter_5',
      title: 'Đặt lịch thay nhớt & bảo dưỡng xe máy',
      space: 'personal',
      projectId: 'p_daily',
      status: 'pending',
      isInbox: true,
      priority: 'low',
      duration: '5m',
      deadlineDate: addDaysYmd(4),
      deadlineTime: '',
      assignedBy: 'Tự giao',
      assignedAtDate: addDaysYmd(-4),
      assignedAtTime: '08:40',
      department: 'Cá nhân',
      progressNote: 'Chưa gọi đặt lịch tiệm',
      blockedDept: '',
      expectedResultDate: '',
      expectedResultTime: '',
      createdAt: now - 4 * dayMs,
      updatedAt: now - 4 * dayMs,
      lastTouchedAt: now - 4 * dayMs,
      activity: [{ at: now - 4 * dayMs, text: 'Ghi nhanh vào hộp thư nháp' }]
    })
  ];
}

export class TaskCloudStore {
  constructor() {
    this.db = null;
    this.online = false;
    this.status = 'syncing';
    this.statusText = 'Đang kết nối Firebase...';
    this.unsubTasks = null;
    this.unsubConfig = null;
    this.listeners = {
      onTasks: null,
      onConfig: null,
      onStatus: null
    };
  }

  setStatus(status, text) {
    this.status = status;
    this.statusText = text;
    this.online = status === 'online';
    this.listeners.onStatus?.({ status, text });
  }

  init({ onTasks, onConfig, onStatus }) {
    this.listeners = { onTasks, onConfig, onStatus };

    try {
      const app = initializeApp(FIREBASE_CONFIG, 'passionstar_tino_task_v2');
      try {
        this.db = initializeFirestore(app, {
          localCache: persistentLocalCache({ tabManager: persistentMultipleTabManager() })
        });
      } catch (_) {
        this.db = getFirestore(app);
      }

      this.setStatus('syncing', 'Đang đồng bộ Firebase...');

      let configLoaded = false;
      let tasksLoaded = false;
      let latestConfig = {
        projects: DEFAULT_PROJECTS,
        departments: DEFAULT_DEPARTMENTS,
        settings: { ...DEFAULT_SETTINGS }
      };

      const configRef = doc(this.db, CONFIG_COLLECTION, CONFIG_DOC_ID);
      this.unsubConfig = onSnapshot(
        configRef,
        (snap) => {
          configLoaded = true;
          if (snap.exists()) {
            const data = snap.data();
            latestConfig = {
              projects: Array.isArray(data.projects) && data.projects.length ? data.projects : DEFAULT_PROJECTS,
              departments: Array.isArray(data.departments) && data.departments.length ? data.departments : DEFAULT_DEPARTMENTS,
              settings: { ...DEFAULT_SETTINGS, ...(data.settings || {}) }
            };
            onConfig?.(latestConfig);
          } else {
            onConfig?.(latestConfig);
            this.saveConfig(latestConfig);
          }
          if (tasksLoaded) {
            this.setStatus('online', snap.metadata?.fromCache ? 'Firebase (Cache)' : 'Đã đồng bộ Firebase');
          }
        },
        (err) => {
          console.warn('[TinoTask] Firestore config error:', err?.code || err?.message);
          this.setStatus('offline', 'Lỗi kết nối Firebase');
        }
      );

      const tasksCol = collection(this.db, TASKS_COLLECTION);
      this.unsubTasks = onSnapshot(
        tasksCol,
        (snap) => {
          const isFirst = !tasksLoaded;
          tasksLoaded = true;

          const items = [];
          snap.forEach((docSnap) => {
            const norm = normalizeTask({ id: docSnap.id, ...docSnap.data() });
            if (norm) items.push(norm);
          });

          // Only seed sample tasks once if brand new and never seeded/cleared
          if (isFirst && items.length === 0 && !snap.metadata?.fromCache && !latestConfig.settings.cloudSeeded) {
            const starters = buildStarterTasks();
            starters.forEach((t) => this.saveTask(t));
            latestConfig = {
              ...latestConfig,
              settings: { ...latestConfig.settings, cloudSeeded: true }
            };
            this.saveConfig(latestConfig);
            return;
          }

          onTasks?.(items, { fromCache: snap.metadata?.fromCache });
          if (configLoaded || !snap.metadata?.fromCache) {
            this.setStatus('online', snap.metadata?.fromCache ? 'Firebase (Cache)' : 'Đã đồng bộ Firebase');
          }
        },
        (err) => {
          console.warn('[TinoTask] Firestore tasks error:', err?.code || err?.message);
          this.setStatus('offline', 'Lỗi kết nối Firebase');
        }
      );
    } catch (err) {
      console.error('[TinoTask] Firebase init failed:', err);
      this.setStatus('offline', 'Không thể khởi tạo Firebase');
    }
  }

  async saveTask(task) {
    if (!this.db || !task?.id) return;
    try {
      const ref = doc(this.db, TASKS_COLLECTION, task.id);
      await setDoc(ref, task, { merge: true });
    } catch (err) {
      console.error('[TinoTask] saveTask error:', err);
      this.setStatus('offline', 'Lỗi lưu Firebase');
    }
  }

  async deleteTask(taskId) {
    if (!this.db || !taskId) return;
    try {
      await deleteDoc(doc(this.db, TASKS_COLLECTION, taskId));
    } catch (err) {
      console.error('[TinoTask] deleteTask error:', err);
    }
  }

  async saveConfig(config) {
    if (!this.db) return;
    try {
      await setDoc(doc(this.db, CONFIG_COLLECTION, CONFIG_DOC_ID), config, { merge: true });
    } catch (err) {
      console.error('[TinoTask] saveConfig error:', err);
    }
  }

  async archiveMany(tasks) {
    if (!this.db || !tasks.length) return;
    const now = Date.now();
    const chunkSize = 400;
    for (let i = 0; i < tasks.length; i += chunkSize) {
      const batch = writeBatch(this.db);
      tasks.slice(i, i + chunkSize).forEach((t) => {
        const ref = doc(this.db, TASKS_COLLECTION, t.id);
        const activity = Array.isArray(t.activity) ? [...t.activity] : [];
        activity.unshift({ at: now, text: 'Chuyển vào Lưu trữ (Archived)' });
        batch.set(ref, { archived: true, archivedAt: now, updatedAt: now, activity: activity.slice(0, 25) }, { merge: true });
      });
      await batch.commit();
    }
  }

  async deleteManyPermanently(taskIds) {
    if (!this.db || !taskIds.length) return;
    const chunkSize = 400;
    for (let i = 0; i < taskIds.length; i += chunkSize) {
      const batch = writeBatch(this.db);
      taskIds.slice(i, i + chunkSize).forEach((id) => {
        batch.delete(doc(this.db, TASKS_COLLECTION, id));
      });
      await batch.commit();
    }
  }
}
