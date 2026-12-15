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

const LOCAL_TASKS_KEY = 'tino_task_items_v1';
const LOCAL_CONFIG_KEY = 'tino_task_config_v1';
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

export const DEFAULT_SETTINGS = {
  staleWarnDays: 2,
  staleCritDays: 4,
  soundEnabled: true,
  browserNotify: false,
  telegramBotToken: '',
  telegramChatId: '',
  telegramAutoReminder: false,
  seeded: false
};

export function formatYmd(date = new Date()) {
  const y = date.getFullYear();
  const m = String(date.getMonth() + 1).padStart(2, '0');
  const d = String(date.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

export function addDaysYmd(days) {
  const d = new Date();
  d.setDate(d.getDate() + days);
  return formatYmd(d);
}

export function buildStarterTasks() {
  const now = Date.now();
  const dayMs = 86400000;
  return [
    {
      id: 'starter_1',
      title: 'Gửi xác nhận hóa đơn thiết kế bảng hiệu cho kế toán',
      space: 'company',
      projectId: 'c_internal',
      status: 'waiting',
      priority: 'high',
      duration: '5m',
      dueDate: formatYmd(),
      dueTime: '16:30',
      recurrence: 'none',
      person: 'Kế toán Lan',
      waitDirection: 'they_wait',
      notes: 'Kiểm tra lại số tiền trên file PDF trước khi gửi qua Zalo công ty.',
      subtasks: [
        { id: 'st_1', text: 'Mở file giấy đề nghị thanh toán', done: true },
        { id: 'st_2', text: 'Xác nhận STK nhận tiền và gửi lại chị Lan', done: false }
      ],
      tags: ['hóa đơn'],
      createdAt: now - 3 * dayMs,
      updatedAt: now - 3 * dayMs,
      lastTouchedAt: now - 3 * dayMs,
      completedAt: null,
      order: 0,
      activity: [
        { at: now - 3 * dayMs, text: 'Tạo việc mới' }
      ]
    },
    {
      id: 'starter_2',
      title: 'Chốt lịch chụp bộ ảnh Idol tuần tới với team Media',
      space: 'company',
      projectId: 'c_ops',
      status: 'todo',
      priority: 'high',
      duration: '15m',
      dueDate: formatYmd(),
      dueTime: '',
      recurrence: 'none',
      person: 'Media Huy',
      waitDirection: 'they_wait',
      notes: 'Cần xác nhận studio và giờ makeup để cập nhật lên Timeline.',
      subtasks: [],
      tags: ['media'],
      createdAt: now - 1 * dayMs,
      updatedAt: now - 1 * dayMs,
      lastTouchedAt: now - 1 * dayMs,
      completedAt: null,
      order: 1,
      activity: [{ at: now - 1 * dayMs, text: 'Tạo việc mới' }]
    },
    {
      id: 'starter_3',
      title: 'Thanh toán tiền điện nước và phí quản lý tháng này',
      space: 'personal',
      projectId: 'p_finance',
      status: 'todo',
      priority: 'medium',
      duration: '5m',
      dueDate: formatYmd(),
      dueTime: '19:00',
      recurrence: 'monthly',
      person: '',
      waitDirection: 'they_wait',
      notes: 'Thanh toán qua app MB Bank, lưu biên lai.',
      subtasks: [],
      tags: ['định kỳ'],
      createdAt: now - 2 * dayMs,
      updatedAt: now - 2 * dayMs,
      lastTouchedAt: now - 2 * dayMs,
      completedAt: null,
      order: 0,
      activity: [{ at: now - 2 * dayMs, text: 'Tạo việc mới' }]
    },
    {
      id: 'starter_4',
      title: 'Gọi hỏi nhà cung cấp tiến độ giao vật tư makeup',
      space: 'company',
      projectId: 'c_partner',
      status: 'waiting',
      priority: 'medium',
      duration: '5m',
      dueDate: addDaysYmd(1),
      dueTime: '',
      recurrence: 'none',
      person: 'NCC Mỹ Phẩm',
      waitDirection: 'i_wait',
      notes: 'Đã đặt cọc hôm thứ 3, cần lấy mã vận đơn.',
      subtasks: [],
      tags: ['đối tác'],
      createdAt: now - 5 * dayMs,
      updatedAt: now - 5 * dayMs,
      lastTouchedAt: now - 5 * dayMs,
      completedAt: null,
      order: 2,
      activity: [{ at: now - 5 * dayMs, text: 'Tạo việc mới' }]
    },
    {
      id: 'starter_5',
      title: 'Đặt lịch bảo dưỡng xe máy định kỳ',
      space: 'personal',
      projectId: 'p_daily',
      status: 'inbox',
      priority: 'low',
      duration: '5m',
      dueDate: '',
      dueTime: '',
      recurrence: 'none',
      person: '',
      waitDirection: 'they_wait',
      notes: 'Thay nhớt và kiểm tra thắng trước.',
      subtasks: [],
      tags: ['lặt vặt'],
      createdAt: now - 4 * dayMs,
      updatedAt: now - 4 * dayMs,
      lastTouchedAt: now - 4 * dayMs,
      completedAt: null,
      order: 0,
      activity: [{ at: now - 4 * dayMs, text: 'Tạo việc mới' }]
    },
    {
      id: 'starter_6',
      title: 'Rà soát báo cáo KPI live cuối ngày',
      space: 'company',
      projectId: 'c_ops',
      status: 'doing',
      priority: 'medium',
      duration: '30m',
      dueDate: formatYmd(),
      dueTime: '21:00',
      recurrence: 'weekdays',
      person: '',
      waitDirection: 'they_wait',
      notes: 'Kiểm tra các nhóm chưa đủ 30p live và ghi chú lại.',
      subtasks: [],
      tags: ['kpi'],
      createdAt: now - 6 * 3600000,
      updatedAt: now - 6 * 3600000,
      lastTouchedAt: now - 6 * 3600000,
      completedAt: null,
      order: 0,
      activity: [{ at: now - 6 * 3600000, text: 'Tạo việc mới' }]
    }
  ];
}

export class TaskCloudStore {
  constructor() {
    this.db = null;
    this.online = false;
    this.status = 'connecting'; // connecting | online | offline
    this.statusText = 'Đang kết nối Cloud...';
    this.unsubTasks = null;
    this.unsubConfig = null;
    this.listeners = {
      onTasks: null,
      onConfig: null,
      onStatus: null
    };
  }

  readLocalTasks() {
    try {
      const raw = localStorage.getItem(LOCAL_TASKS_KEY);
      if (!raw) return null;
      const parsed = JSON.parse(raw);
      return Array.isArray(parsed) ? parsed : null;
    } catch (_) {
      return null;
    }
  }

  writeLocalTasks(tasks) {
    try {
      localStorage.setItem(LOCAL_TASKS_KEY, JSON.stringify(tasks));
    } catch (_) {}
  }

  readLocalConfig() {
    try {
      const raw = localStorage.getItem(LOCAL_CONFIG_KEY);
      if (!raw) return null;
      return JSON.parse(raw);
    } catch (_) {
      return null;
    }
  }

  writeLocalConfig(cfg) {
    try {
      localStorage.setItem(LOCAL_CONFIG_KEY, JSON.stringify(cfg));
    } catch (_) {}
  }

  setStatus(status, text) {
    this.status = status;
    this.statusText = text;
    this.online = status === 'online';
    if (this.listeners.onStatus) {
      this.listeners.onStatus({ status, text });
    }
  }

  init({ onTasks, onConfig, onStatus }) {
    this.listeners = { onTasks, onConfig, onStatus };

    // 1. Hydrate immediately from local cache for 0ms startup
    const localCfg = this.readLocalConfig();
    const initialCfg = {
      projects: localCfg?.projects?.length ? localCfg.projects : DEFAULT_PROJECTS,
      settings: { ...DEFAULT_SETTINGS, ...(localCfg?.settings || {}) }
    };
    let localTasks = this.readLocalTasks();
    if (!localTasks) {
      localTasks = buildStarterTasks();
      this.writeLocalTasks(localTasks);
      this.writeLocalConfig({ ...initialCfg, settings: { ...initialCfg.settings, seeded: true } });
    }

    onConfig?.(initialCfg);
    onTasks?.(localTasks, { fromCache: true });

    // 2. Connect Cloud Firestore (persistent multi-tab IndexedDB cache)
    try {
      const app = initializeApp(FIREBASE_CONFIG, 'passionstar_tino_task_v1');
      try {
        this.db = initializeFirestore(app, {
          localCache: persistentLocalCache({ tabManager: persistentMultipleTabManager() })
        });
      } catch (_) {
        this.db = getFirestore(app);
      }

      this.setStatus('syncing', 'Đang đồng bộ Firestore...');

      let receivedTasksSnapshot = false;
      let receivedConfigSnapshot = false;

      const configRef = doc(this.db, CONFIG_COLLECTION, CONFIG_DOC_ID);
      this.unsubConfig = onSnapshot(
        configRef,
        (snap) => {
          receivedConfigSnapshot = true;
          if (snap.exists()) {
            const data = snap.data();
            const merged = {
              projects: Array.isArray(data.projects) && data.projects.length ? data.projects : DEFAULT_PROJECTS,
              settings: { ...DEFAULT_SETTINGS, ...(data.settings || {}) }
            };
            this.writeLocalConfig(merged);
            onConfig?.(merged);
          } else {
            // First cloud bootstrap: upload local config
            this.saveConfig({ ...initialCfg, settings: { ...initialCfg.settings, seeded: true } });
          }
          if (receivedTasksSnapshot) {
            this.setStatus('online', 'Đã đồng bộ Cloud');
          }
        },
        (err) => {
          console.warn('[TinoTask] Config sync fallback to local:', err?.code || err?.message);
          this.setStatus('offline', 'Lưu cục bộ (Offline)');
        }
      );

      const tasksCol = collection(this.db, TASKS_COLLECTION);
      this.unsubTasks = onSnapshot(
        tasksCol,
        (snap) => {
          const isFirst = !receivedTasksSnapshot;
          receivedTasksSnapshot = true;
          const items = [];
          snap.forEach((docSnap) => {
            items.push({ id: docSnap.id, ...docSnap.data() });
          });

          // If cloud is completely empty on first launch AND config not seeded yet, seed starter tasks
          const currentCfg = this.readLocalConfig();
          if (isFirst && items.length === 0 && !currentCfg?.settings?.cloudSeeded) {
            const seed = this.readLocalTasks() || buildStarterTasks();
            seed.forEach((t) => this.saveTask(t));
            this.saveConfig({
              projects: currentCfg?.projects || DEFAULT_PROJECTS,
              settings: { ...DEFAULT_SETTINGS, ...(currentCfg?.settings || {}), seeded: true, cloudSeeded: true }
            });
            this.setStatus('online', 'Đã đồng bộ Cloud');
            return;
          }

          this.writeLocalTasks(items);
          onTasks?.(items, { fromCache: snap.metadata?.fromCache });
          if (receivedConfigSnapshot || !snap.metadata?.fromCache) {
            this.setStatus('online', snap.metadata?.fromCache ? 'Cloud (Cache)' : 'Đã đồng bộ Cloud');
          }
        },
        (err) => {
          console.warn('[TinoTask] Tasks sync fallback to local:', err?.code || err?.message);
          this.setStatus('offline', 'Lưu cục bộ (Offline)');
        }
      );
    } catch (err) {
      console.warn('[TinoTask] Firebase init failed, using local mode:', err);
      this.setStatus('offline', 'Lưu cục bộ (Offline)');
    }
  }

  async saveTask(task) {
    const existing = this.readLocalTasks() || [];
    const idx = existing.findIndex((t) => t.id === task.id);
    if (idx >= 0) existing[idx] = task;
    else existing.unshift(task);
    this.writeLocalTasks(existing);

    if (!this.db) return;
    try {
      const ref = doc(this.db, TASKS_COLLECTION, task.id);
      await setDoc(ref, task, { merge: true });
    } catch (err) {
      console.warn('[TinoTask] saveTask cloud error:', err?.message);
      this.setStatus('offline', 'Lưu cục bộ (Chưa đẩy Cloud)');
    }
  }

  async deleteTask(taskId) {
    const existing = (this.readLocalTasks() || []).filter((t) => t.id !== taskId);
    this.writeLocalTasks(existing);

    if (!this.db) return;
    try {
      await deleteDoc(doc(this.db, TASKS_COLLECTION, taskId));
    } catch (err) {
      console.warn('[TinoTask] deleteTask cloud error:', err?.message);
    }
  }

  async saveConfig(config) {
    this.writeLocalConfig(config);
    if (!this.db) return;
    try {
      await setDoc(doc(this.db, CONFIG_COLLECTION, CONFIG_DOC_ID), config, { merge: true });
    } catch (err) {
      console.warn('[TinoTask] saveConfig cloud error:', err?.message);
    }
  }

  async replaceAll(tasks, config) {
    const prev = this.readLocalTasks() || [];
    const nextIds = new Set(tasks.map((t) => t.id));
    for (const old of prev) {
      if (!nextIds.has(old.id)) {
        await this.deleteTask(old.id);
      }
    }
    for (const t of tasks) {
      await this.saveTask(t);
    }
    if (config) {
      await this.saveConfig(config);
    }
  }
}
