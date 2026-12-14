/**
 * Passion Star — Off / MCForm / Timeline Cloud Engine v2
 * Kiến trúc tối ưu hóa 99% Reads & 90% Writes/Deletes trên Cloud Firestore:
 *  1. IndexedDB Persistent Multi-Tab Cache (0 Read khi F5 dữ liệu không đổi, chia sẻ kết nối giữa các tab).
 *  2. Gom lịch nghỉ theo từng tháng: off_month_leaves/{YYYY-MM} (cửa sổ trượt 3 tháng liền kề + hôm nay/ngày mai).
 *  3. Gom nhân sự gốc & cấu hình nhóm: off_meta/roster_and_groups (1 doc duy nhất thay vì ~70 docs lẻ).
 *  4. Ghi/xóa nguyên tử cấp độ từng ô bằng FieldPath + updateDoc + deleteField (chọn 30 ngày lưu 1 lần = 1 Write, 0 Delete, không bao giờ ghi đè đơn của nhau).
 *  5. Tự động di trú (Auto-Migration) không mất dữ liệu từ off_leaves / off_employees / off_groups (giữ nguyên bảng cũ làm backup an toàn).
 *  6. Khóa bảo vệ phiên bản Schema (minClientSchemaVersion) & giới hạn độ dài auditLogs / rejectedArchive.
 */
(function () {
  "use strict";

  const SCHEMA_VERSION = 2;
  const MAX_AUDIT_LOGS = 150;
  const MAX_REJECTED_ARCHIVE = 120;
  const MAX_ACTIVE_MONTH_LISTENERS = 9;

  let _migrationPromise = null;

  function safeID(str) {
    return String(str || "")
      .trim()
      .replace(/[\\/\s#?\[\]\*]+/g, "_")
      .substring(0, 80);
  }

  function normName(str) {
    return String(str || "")
      .replace(/[\r\n\t]+/g, " ")
      .trim()
      .replace(/\s+/g, " ")
      .toUpperCase();
  }

  function pad2(n) {
    return String(n).padStart(2, "0");
  }

  function formatYmdLocal(d) {
    return `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())}`;
  }

  function shiftYm(ym, deltaMonths) {
    if (!/^\d{4}-\d{2}$/.test(String(ym || ""))) return "";
    const [y0, m0] = ym.split("-").map(Number);
    let total = y0 * 12 + (m0 - 1) + Number(deltaMonths || 0);
    const y = Math.floor(total / 12);
    const m = (total % 12) + 1;
    return `${y}-${pad2(m)}`;
  }

  function computeWindowMonths(curYear, curMonth, extraDatesOrYms = []) {
    const centerYm = `${curYear}-${pad2(curMonth)}`;
    const set = new Set([
      shiftYm(centerYm, -1),
      centerYm,
      shiftYm(centerYm, 1)
    ]);

    const now = new Date();
    const tom = new Date(now.getTime());
    tom.setDate(tom.getDate() + 1);
    set.add(formatYmdLocal(now).slice(0, 7));
    set.add(formatYmdLocal(tom).slice(0, 7));

    if (Array.isArray(extraDatesOrYms)) {
      for (const item of extraDatesOrYms) {
        const s = String(item || "").trim();
        if (/^\d{4}-\d{2}/.test(s)) set.add(s.slice(0, 7));
      }
    }

    set.delete("");
    return Array.from(set).sort();
  }

  function monthsBetweenDates(startYmd, endYmd) {
    const a = String(startYmd || "").slice(0, 7);
    const b = String(endYmd || "").slice(0, 7);
    if (!/^\d{4}-\d{2}$/.test(a) || !/^\d{4}-\d{2}$/.test(b)) return [];
    const start = a <= b ? a : b;
    const end = a <= b ? b : a;
    const out = [start];
    let cur = start;
    let guard = 0;
    while (cur < end && guard < 24) {
      cur = shiftYm(cur, 1);
      if (!cur) break;
      out.push(cur);
      guard++;
    }
    return out;
  }

  function initFirestoreDb(app, sdk) {
    if (
      sdk &&
      typeof sdk.initializeFirestore === "function" &&
      typeof sdk.persistentLocalCache === "function"
    ) {
      try {
        const cacheCfg =
          typeof sdk.persistentMultipleTabManager === "function"
            ? sdk.persistentLocalCache({ tabManager: sdk.persistentMultipleTabManager() })
            : sdk.persistentLocalCache();
        return sdk.initializeFirestore(app, { localCache: cacheCfg });
      } catch (err) {
        console.warn("[PSOffCloudV2] Persistent cache fallback to default Firestore:", err?.message || err);
      }
    }
    return sdk.getFirestore(app);
  }

  function checkSchemaReloadGuard(cfgData) {
    if (!cfgData || typeof cfgData !== "object") return false;
    const minVer = Number(cfgData.minClientSchemaVersion || 0);
    if (minVer > SCHEMA_VERSION) {
      const guardKey = `ps_off_schema_reload_v${minVer}`;
      try {
        if (!sessionStorage.getItem(guardKey)) {
          sessionStorage.setItem(guardKey, "1");
          window.location.reload();
          return true;
        }
      } catch (_) {}
    }
    return false;
  }

  function trimSysConfigArrays(cfgPatch) {
    if (!cfgPatch || typeof cfgPatch !== "object") return cfgPatch;
    const out = { ...cfgPatch };
    if (Array.isArray(out.auditLogs) && out.auditLogs.length > MAX_AUDIT_LOGS) {
      out.auditLogs = out.auditLogs.slice(0, MAX_AUDIT_LOGS);
    }
    if (Array.isArray(out.rejectedArchive) && out.rejectedArchive.length > MAX_REJECTED_ARCHIVE) {
      out.rejectedArchive = out.rejectedArchive.slice(0, MAX_REJECTED_ARCHIVE);
    }
    return out;
  }

  function sanitizeLeavePayload(raw) {
    const clean = { ...(raw || {}) };
    delete clean.docId;
    delete clean.docIds;
    return clean;
  }

  async function ensureV2Migration(db, fs) {
    if (_migrationPromise) return _migrationPromise;

    _migrationPromise = (async () => {
      const cfgRef = fs.doc(db, "system_config", "general");
      const cfgSnap = await fs.getDoc(cfgRef);
      const cfgData = cfgSnap.exists() ? (cfgSnap.data() || {}) : {};

      checkSchemaReloadGuard(cfgData);

      if (Number(cfgData.offSchemaVersion || 0) >= SCHEMA_VERSION) {
        return { cfgData, migrated: false };
      }

      console.info("[PSOffCloudV2] Bắt đầu gom dữ liệu một lần sang cấu trúc tối ưu v2...");
      const nowIso = new Date().toISOString();

      const [legacyLeavesSnap, legacyEmpsSnap, legacyGroupsSnap, existingMetaSnap] = await Promise.all([
        fs.getDocs(fs.collection(db, "off_leaves")),
        fs.getDocs(fs.collection(db, "off_employees")),
        fs.getDocs(fs.collection(db, "off_groups")),
        fs.getDoc(fs.doc(db, "off_meta", "roster_and_groups"))
      ]);

      // 1. Gom toàn bộ off_leaves theo tháng YYYY-MM (khử trùng lặp chính xác theo canonicalId & ưu tiên Approved)
      const byYmCellMap = new Map(); // ym -> Map(normCellKey -> { canonicalId, record })
      legacyLeavesSnap.forEach(d => {
        const raw = d.data();
        if (!raw || !raw.name || !raw.date) return;
        const dateStr = String(raw.date).trim();
        if (!/^\d{4}-\d{2}-\d{2}$/.test(dateStr)) return;
        const ym = dateStr.slice(0, 7);
        const nameClean = String(raw.name).trim();
        if (!nameClean) return;

        const canonicalId = `${safeID(nameClean)}_${dateStr}`;
        const cellKey = `${normName(nameClean)}__${dateStr}`;
        if (!byYmCellMap.has(ym)) byYmCellMap.set(ym, new Map());
        const ymMap = byYmCellMap.get(ym);
        const prev = ymMap.get(cellKey);

        const rawAdmNote = String(raw.adminNote || "").trim();
        const normalized = {
          name: nameClean,
          role: String(raw.role || "LIVESTEAM"),
          group: String(raw.group || ""),
          date: dateStr,
          status: raw.status === "Pending" ? "Pending" : "Approved",
          offType: ["FULL", "HALF", "SPECIAL", "ANNUAL"].includes(raw.offType) ? raw.offType : "FULL",
          swapFrom: String(raw.swapFrom || "").trim(),
          understaffedAlert: Boolean(raw.understaffedAlert),
          adminNote: rawAdmNote,
          exportNote: typeof raw.exportNote === "boolean" ? raw.exportNote : Boolean(rawAdmNote || raw.understaffedAlert),
          reason: String(raw.reason || raw.note || "").trim(),
          note: String(raw.note || raw.reason || "").trim(),
          ...(raw.requestedAt ? { requestedAt: String(raw.requestedAt) } : {}),
          ...(raw.swapRequestedAt ? { swapRequestedAt: String(raw.swapRequestedAt) } : {}),
          updatedAt: String(raw.updatedAt || nowIso)
        };

        if (
          !prev ||
          d.id === canonicalId ||
          (prev.record.status === "Pending" && normalized.status === "Approved")
        ) {
          ymMap.set(cellKey, { canonicalId, record: normalized });
        }
      });

      const monthWrites = [];
      for (const [ym, ymMap] of byYmCellMap.entries()) {
        const entriesObj = {};
        for (const { canonicalId, record } of ymMap.values()) {
          entriesObj[canonicalId] = record;
        }
        monthWrites.push(
          fs.setDoc(
            fs.doc(db, "off_month_leaves", ym),
            {
              ym,
              schemaVersion: SCHEMA_VERSION,
              entries: entriesObj,
              updatedAt: nowIso
            },
            { merge: true }
          )
        );
      }

      // 2. Gom off_employees + off_groups vào 1 document duy nhất off_meta/roster_and_groups
      const existingMeta = existingMetaSnap.exists() ? (existingMetaSnap.data() || {}) : {};
      const seenEmp = new Set();
      const mergedEmployees = [];
      const pushEmpList = arr => {
        for (const item of (arr || [])) {
          const nm = String(item?.name || "").trim();
          if (!nm) continue;
          const k = normName(nm);
          if (seenEmp.has(k)) continue;
          seenEmp.add(k);
          mergedEmployees.push({
            name: nm,
            group: String(item.group || "").replace(/\s+/g, " ").trim(),
            role: String(item.role || "LIVESTEAM").trim(),
            customBadge: String(item.customBadge || "").trim()
          });
        }
      };
      const legacyEmps = [];
      legacyEmpsSnap.forEach(d => {
        if (d.data()?.name) legacyEmps.push(d.data());
      });
      pushEmpList(legacyEmps);
      if (Array.isArray(existingMeta.employees)) pushEmpList(existingMeta.employees);

      const mergedGroups = {
        ...(existingMeta.groups && typeof existingMeta.groups === "object" ? existingMeta.groups : {})
      };
      legacyGroupsSnap.forEach(d => {
        if (d.data()) mergedGroups[d.id] = d.data();
      });

      await Promise.all([
        ...monthWrites,
        fs.setDoc(
          fs.doc(db, "off_meta", "roster_and_groups"),
          {
            schemaVersion: SCHEMA_VERSION,
            employees: mergedEmployees,
            groups: mergedGroups,
            updatedAt: nowIso
          },
          { merge: true }
        )
      ]);

      // 3. Đánh dấu hoàn tất nâng cấp v2 & cắt gọn log nếu quá dài
      const cfgUpgradePatch = trimSysConfigArrays({
        offSchemaVersion: SCHEMA_VERSION,
        minClientSchemaVersion: SCHEMA_VERSION,
        offMigratedAt: nowIso,
        ...(Array.isArray(cfgData.auditLogs) ? { auditLogs: cfgData.auditLogs } : {}),
        ...(Array.isArray(cfgData.rejectedArchive) ? { rejectedArchive: cfgData.rejectedArchive } : {})
      });
      await fs.setDoc(cfgRef, cfgUpgradePatch, { merge: true });

      const mergedCfg = { ...cfgData, ...cfgUpgradePatch };
      console.info(`[PSOffCloudV2] Đã hoàn tất nâng cấp sang v2 (${byYmCellMap.size} tháng lịch nghỉ, ${mergedEmployees.length} nhân sự)!`);
      return { cfgData: mergedCfg, migrated: true };
    })().catch(err => {
      _migrationPromise = null;
      throw err;
    });

    return _migrationPromise;
  }

  function createMonthLeavesWindow(db, fs, onMapUpdated, onError) {
    const entriesByYm = new Map(); // ym -> plain object { docId: leaveObj }
    const unsubByYm = new Map();   // ym -> unsubscribe fn
    const resolvedYms = new Set(); // ym -> has received >= 1 snapshot
    const pendingResolvers = new Map(); // ym -> Array<fn>

    function buildCombinedMap() {
      const combined = new Map();
      for (const [, entriesObj] of entriesByYm.entries()) {
        if (!entriesObj || typeof entriesObj !== "object") continue;
        for (const [k, val] of Object.entries(entriesObj)) {
          if (val && typeof val === "object" && val.name && val.date) {
            combined.set(k, val);
          }
        }
      }
      return combined;
    }

    function markYmResolved(ym) {
      resolvedYms.add(ym);
      const waiters = pendingResolvers.get(ym);
      if (waiters && waiters.length > 0) {
        pendingResolvers.delete(ym);
        for (const fn of waiters) {
          try { fn(); } catch (_) {}
        }
      }
    }

    function waitForYmFirstSnap(ym) {
      if (resolvedYms.has(ym)) return Promise.resolve();
      return new Promise(resolve => {
        if (!pendingResolvers.has(ym)) pendingResolvers.set(ym, []);
        pendingResolvers.get(ym).push(resolve);
      });
    }

    function subscribeSingleMonth(ym) {
      if (!/^\d{4}-\d{2}$/.test(ym) || unsubByYm.has(ym)) return;
      const docRef = fs.doc(db, "off_month_leaves", ym);
      const unsub = fs.onSnapshot(
        docRef,
        snap => {
          const rawEntries =
            snap.exists() && snap.data()?.entries && typeof snap.data().entries === "object"
              ? { ...snap.data().entries }
              : {};
          entriesByYm.set(ym, rawEntries);
          markYmResolved(ym);
          if (typeof onMapUpdated === "function") {
            onMapUpdated(buildCombinedMap(), { ym, fromSnapshot: true });
          }
        },
        err => {
          markYmResolved(ym);
          if (typeof onError === "function") onError(err, ym);
          else console.warn(`[PSOffCloudV2] onSnapshot off_month_leaves/${ym}:`, err);
        }
      );
      unsubByYm.set(ym, unsub);
    }

    function syncWindow(ymList) {
      const cleanYms = (ymList || []).filter(x => /^\d{4}-\d{2}$/.test(x));
      const keepSet = new Set(cleanYms);

      for (const ym of cleanYms) {
        subscribeSingleMonth(ym);
      }

      // Gỡ listener các tháng quá xa nếu vượt ngưỡng cho phép, nhưng giữ lại dữ liệu trong RAM
      if (unsubByYm.size > MAX_ACTIVE_MONTH_LISTENERS) {
        for (const [ym, unsub] of unsubByYm.entries()) {
          if (unsubByYm.size <= MAX_ACTIVE_MONTH_LISTENERS) break;
          if (!keepSet.has(ym)) {
            try { unsub(); } catch (_) {}
            unsubByYm.delete(ym);
            resolvedYms.delete(ym);
          }
        }
      }

      return Promise.all(cleanYms.map(ym => waitForYmFirstSnap(ym)));
    }

    async function ensureMonthsLoaded(ymList) {
      const missing = (ymList || []).filter(ym => /^\d{4}-\d{2}$/.test(ym) && !entriesByYm.has(ym));
      if (missing.length === 0) return buildCombinedMap();

      await Promise.all(
        missing.map(async ym => {
          const snap = await fs.getDoc(fs.doc(db, "off_month_leaves", ym));
          const rawEntries =
            snap.exists() && snap.data()?.entries && typeof snap.data().entries === "object"
              ? { ...snap.data().entries }
              : {};
          entriesByYm.set(ym, rawEntries);
          markYmResolved(ym);
        })
      );

      const combined = buildCombinedMap();
      if (typeof onMapUpdated === "function") {
        onMapUpdated(combined, { fromEnsure: true });
      }
      return combined;
    }

    async function loadAllMonthsOnce() {
      const snap = await fs.getDocs(fs.collection(db, "off_month_leaves"));
      snap.forEach(d => {
        if (/^\d{4}-\d{2}$/.test(d.id)) {
          const rawEntries =
            d.data()?.entries && typeof d.data().entries === "object"
              ? { ...d.data().entries }
              : {};
          entriesByYm.set(d.id, rawEntries);
          markYmResolved(d.id);
        }
      });
      const combined = buildCombinedMap();
      if (typeof onMapUpdated === "function") {
        onMapUpdated(combined, { fromLoadAll: true });
      }
      return combined;
    }

    async function refreshSubscribedMonths() {
      const activeYms = Array.from(unsubByYm.keys());
      await Promise.all(
        activeYms.map(async ym => {
          const snap = await fs.getDoc(fs.doc(db, "off_month_leaves", ym));
          const rawEntries =
            snap.exists() && snap.data()?.entries && typeof snap.data().entries === "object"
              ? { ...snap.data().entries }
              : {};
          entriesByYm.set(ym, rawEntries);
        })
      );
      return buildCombinedMap();
    }

    function applyLocalMutations(mutations) {
      if (!Array.isArray(mutations)) return buildCombinedMap();
      for (const m of mutations) {
        const ym = String(m?.date || "").slice(0, 7);
        if (!/^\d{4}-\d{2}$/.test(ym)) continue;
        const curObj = { ...(entriesByYm.get(ym) || {}) };
        if (m.action === "DELETE") {
          const ids = Array.isArray(m.deleteIds) && m.deleteIds.length > 0 ? m.deleteIds : [m.canonicalId];
          for (const id of ids) {
            if (id) delete curObj[id];
          }
        } else if (m.action === "SET" && m.canonicalId && m.payload) {
          if (Array.isArray(m.extraDeleteIds)) {
            for (const extraId of m.extraDeleteIds) {
              if (extraId && extraId !== m.canonicalId) delete curObj[extraId];
            }
          }
          curObj[m.canonicalId] = sanitizeLeavePayload(m.payload);
        }
        entriesByYm.set(ym, curObj);
      }
      return buildCombinedMap();
    }

    function destroy() {
      for (const [, unsub] of unsubByYm.entries()) {
        try { unsub(); } catch (_) {}
      }
      unsubByYm.clear();
    }

    return {
      syncWindow,
      ensureMonthsLoaded,
      loadAllMonthsOnce,
      refreshSubscribedMonths,
      applyLocalMutations,
      getCombinedMap: buildCombinedMap,
      destroy
    };
  }

  /**
   * Ghi/xóa nguyên tử nhiều ô nghỉ trong cùng 1 lần gọi:
   * - Cùng 1 tháng -> gộp thành ĐÚNG 1 LƯỢT WRITE duy nhất (0 Delete).
   * - Dùng FieldPath("entries", key) để an toàn tuyệt đối với dấu chấm, ngoặc, dấu hai chấm, tiếng Việt.
   * - Tự động khởi tạo document tháng nếu sang tháng mới chưa tồn tại document.
   */
  async function commitLeaveMutations(db, fs, mutations) {
    if (!Array.isArray(mutations) || mutations.length === 0) return;

    const byYm = new Map(); // ym -> Map(fieldKey -> { mode: 'SET'|'DELETE', payload? })
    for (const m of mutations) {
      const ym = String(m?.date || "").slice(0, 7);
      if (!/^\d{4}-\d{2}$/.test(ym)) continue;
      if (!byYm.has(ym)) byYm.set(ym, new Map());
      const opsMap = byYm.get(ym);

      if (m.action === "DELETE") {
        const ids = Array.isArray(m.deleteIds) && m.deleteIds.length > 0 ? m.deleteIds : [m.canonicalId];
        for (const id of ids) {
          if (id && !id.includes("/")) {
            opsMap.set(id, { mode: "DELETE" });
          }
        }
      } else if (m.action === "SET" && m.canonicalId && m.payload) {
        if (Array.isArray(m.extraDeleteIds)) {
          for (const extraId of m.extraDeleteIds) {
            if (extraId && extraId !== m.canonicalId && !extraId.includes("/")) {
              opsMap.set(extraId, { mode: "DELETE" });
            }
          }
        }
        opsMap.set(m.canonicalId, {
          mode: "SET",
          payload: sanitizeLeavePayload(m.payload)
        });
      }
    }

    const nowIso = new Date().toISOString();

    await Promise.all(
      Array.from(byYm.entries()).map(async ([ym, opsMap]) => {
        if (opsMap.size === 0) return;
        const monthRef = fs.doc(db, "off_month_leaves", ym);

        const updateArgs = [
          "ym", ym,
          "schemaVersion", SCHEMA_VERSION,
          "updatedAt", nowIso
        ];
        for (const [fieldKey, op] of opsMap.entries()) {
          updateArgs.push(
            new fs.FieldPath("entries", fieldKey),
            op.mode === "DELETE" ? fs.deleteField() : op.payload
          );
        }

        try {
          await fs.updateDoc(monthRef, ...updateArgs);
        } catch (err) {
          const msg = String(err?.message || "");
          const isNotFound =
            err?.code === "not-found" ||
            msg.includes("No document to update") ||
            msg.includes("NOT_FOUND");
          if (!isNotFound) throw err;

          const initEntries = {};
          for (const [fieldKey, op] of opsMap.entries()) {
            if (op.mode === "SET" && op.payload) {
              initEntries[fieldKey] = op.payload;
            }
          }
          await fs.setDoc(
            monthRef,
            {
              ym,
              schemaVersion: SCHEMA_VERSION,
              updatedAt: nowIso,
              entries: initEntries
            },
            { merge: true }
          );
        }
      })
    );
  }

  function subscribeRosterAndGroups(db, fs, onData, onError) {
    const metaRef = fs.doc(db, "off_meta", "roster_and_groups");
    return fs.onSnapshot(
      metaRef,
      snap => {
        const d = snap.exists() ? (snap.data() || {}) : {};
        const employees = Array.isArray(d.employees)
          ? d.employees.filter(e => e && String(e.name || "").trim())
          : [];
        const groups = d.groups && typeof d.groups === "object" ? { ...d.groups } : {};
        if (typeof onData === "function") onData({ employees, groups });
      },
      err => {
        if (typeof onError === "function") onError(err);
        else console.warn("[PSOffCloudV2] onSnapshot off_meta/roster_and_groups:", err);
      }
    );
  }

  async function saveRosterAndGroups(db, fs, patch) {
    const payload = {
      schemaVersion: SCHEMA_VERSION,
      updatedAt: new Date().toISOString()
    };
    if (Array.isArray(patch?.employees)) payload.employees = patch.employees;
    if (patch?.groups && typeof patch.groups === "object") payload.groups = patch.groups;
    await fs.setDoc(fs.doc(db, "off_meta", "roster_and_groups"), payload, { merge: true });
  }

  function mergeAuditLogEntries(newEntries, existingLogs = []) {
    const list = Array.isArray(newEntries) ? newEntries : (newEntries ? [newEntries] : []);
    const merged = [];
    const seenIds = new Set();

    const pushNormalized = raw => {
      if (!raw || typeof raw !== "object") return;
      const id = String(raw.id || `${Date.now()}_${Math.random().toString(36).slice(2, 7)}`);
      if (seenIds.has(id)) return;
      seenIds.add(id);
      merged.push({
        id,
        ts: String(raw.ts || new Date().toISOString()),
        type: String(raw.type || "SAVE"),
        summary: String(raw.summary || ""),
        actor: String(raw.actor || "Hệ thống"),
        meta: (raw.meta && typeof raw.meta === "object") ? raw.meta : {}
      });
    };

    for (const item of list) pushNormalized(item);
    for (const item of (Array.isArray(existingLogs) ? existingLogs : [])) pushNormalized(item);

    merged.sort((a, b) => String(b.ts || "").localeCompare(String(a.ts || "")));
    return merged.slice(0, MAX_AUDIT_LOGS);
  }

  async function appendOffAuditLogs(db, fs, newEntries, fallbackCurrentLogs = []) {
    const list = Array.isArray(newEntries) ? newEntries.filter(Boolean) : (newEntries ? [newEntries] : []);
    if (list.length === 0) return Array.isArray(fallbackCurrentLogs) ? fallbackCurrentLogs : [];
    if (!db || !fs) return mergeAuditLogEntries(list, fallbackCurrentLogs);

    const cfgRef = fs.doc(db, "system_config", "general");
    if (typeof fs.runTransaction === "function") {
      try {
        return await fs.runTransaction(db, async tx => {
          const snap = await tx.get(cfgRef);
          const currentLogs = snap.exists() && Array.isArray(snap.data()?.auditLogs)
            ? snap.data().auditLogs
            : (Array.isArray(fallbackCurrentLogs) ? fallbackCurrentLogs : []);
          const next = mergeAuditLogEntries(list, currentLogs);
          tx.set(cfgRef, { auditLogs: next }, { merge: true });
          return next;
        });
      } catch (err) {
        console.warn("[PSOffCloudV2.appendOffAuditLogs] Transaction fallback:", err?.message || err);
      }
    }

    const next = mergeAuditLogEntries(list, fallbackCurrentLogs);
    await fs.setDoc(cfgRef, { auditLogs: next }, { merge: true });
    return next;
  }

  window.PSOffCloudV2 = {
    SCHEMA_VERSION,
    MAX_AUDIT_LOGS,
    MAX_REJECTED_ARCHIVE,
    initFirestoreDb,
    checkSchemaReloadGuard,
    trimSysConfigArrays,
    shiftYm,
    computeWindowMonths,
    monthsBetweenDates,
    ensureV2Migration,
    createMonthLeavesWindow,
    commitLeaveMutations,
    subscribeRosterAndGroups,
    saveRosterAndGroups,
    mergeAuditLogEntries,
    appendOffAuditLogs
  };
})();
