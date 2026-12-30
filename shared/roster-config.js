/**
 * =============================================================================
 * PASSION STAR — NGUỒN DỮ LIỆU TRUNG TÂM DUY NHẤT CHO TEAM & IDOL (SSOT)
 * File: shared/roster-config.js
 * =============================================================================
 *
 * HƯỚNG DẪN CẬP NHẬT 1 CHỖ — ÁP DỤNG TOÀN BỘ HỆ THỐNG:
 *   • Cách 1 (Nhanh nhất — Không cần đụng code): Mở trang `roster-manager.html`,
 *     thêm/sửa/xóa/chuyển Team & Idol rồi bấm Lưu -> Đồng bộ Realtime qua Firebase
 *     (`system_config/idol_roster`) sang TẤT CẢ các trang ngay lập tức!
 *   • Cách 2 (Sửa trực tiếp trong code): Chỉ cần sửa mảng `MASTER_TEAMS` ngay
 *     bên dưới và tăng `CONFIG_UPDATED_AT` (hoặc xuất file từ `roster-manager.html`).
 *
 * Mọi trang web trong dự án đều dùng chung `window.PSRoster`:
 *   idol-coin.html, idol-coin-staff.html, idol-coin-view.html, timeline.html,
 *   off.html, off_pro.html, mcform.html, mcform_pro.html, mc-hub.html,
 *   tiktok-live-kpi.html, tiktok-live-report.html, idol_tracker.html,
 *   idol_tracker_new.html, 2fa.html, control.html, log.html, chamdiem.html,
 *   dashboard.html, roster-manager.html
 * =============================================================================
 */
(function (global) {
  "use strict";

  const MASTER_SCHEMA_VERSION = 2;
  const CONFIG_UPDATED_AT = Date.parse("2026-12-19T13:45:00+07:00");
  const STORAGE_KEY = "ps_master_roster_v2";
  const LEGACY_COIN_STORAGE_KEY = "ps_idol_coin_roster_v2";
  const FIREBASE_PROJECT_ID = "passionstar-2014d";

  const DEFAULT_COLOR_PALETTE = [
    "#db2777", "#7c3aed", "#ea580c", "#16a34a",
    "#ca8a04", "#0891b2", "#2563eb", "#dc2626",
    "#0d9488", "#9333ea", "#e11d48", "#4f46e5"
  ];

  const DEFAULT_GRADIENT_PALETTE = [
    "linear-gradient(135deg, #ec4899, #db2777)",
    "linear-gradient(135deg, #7c3aed, #6d28d9)",
    "linear-gradient(135deg, #f97316, #ea580c)",
    "linear-gradient(135deg, #10b981, #059669)",
    "linear-gradient(135deg, #f59e0b, #d97706)",
    "linear-gradient(135deg, #06b6d4, #0284c7)",
    "linear-gradient(135deg, #2563eb, #1d4ed8)",
    "linear-gradient(135deg, #f43f5e, #e11d48)"
  ];

  const DEFAULT_NON_LIVE_BADGES = {
    "GIMBAL": "linear-gradient(135deg, #3b82f6, #1d4ed8)",
    "GIMBAL/MEDIA": "linear-gradient(135deg, #0ea5e9, #0369a1)",
    "MEDIA": "linear-gradient(135deg, #2563eb, #1e40af)",
    "TEACHER": "linear-gradient(135deg, #6366f1, #4338ca)",
    "MANAGER": "linear-gradient(135deg, #f97316, #c2410c)",
    "ACCOUNTANT": "linear-gradient(135deg, #84cc16, #4d7c0f)",
    "OPERATION": "linear-gradient(135deg, #0ea5e9, #0369a1)",
    "MC": "linear-gradient(135deg, #a855f7, #7e22ce)",
    "VIP": "linear-gradient(135deg, #f59e0b, #ef4444)"
  };

  // ===========================================================================
  // DANH SÁCH TEAM & IDOL CHUẨN GỐC — CHỈ CẦN CẬP NHẬT DUY NHẤT TẠI ĐÂY
  // ===========================================================================
  const MASTER_TEAMS = [
    {
      id: "angelik",
      name: "Angelik",
      teacher: "KEN",
      isTraffic: false,
      color: "#db2777",
      gradient: "linear-gradient(135deg, #ec4899, #db2777)",
      icon: "fa-solid fa-gem",
      emoji: "✨",
      aliases: [],
      trackerCode: "ANGELIK88",
      tiktokHandle: "angelik_276",
      tiktokHandles: ["angelik_276"],
      timeline: { shift: "08:00", duration: 45, liveDelay: 5, room: "G" },
      kpiTarget: 3600000,
      kpiBasic: 2500000,
      members: ["Mew", "Chloe", "Sunny", "Dolia", "Sweetie", "Damie", "Jenny", "Tanny"],
      memberHandles: {
        CHLOE: "@chloe.cutene",
        SUNNY: "@sunny_peacefull",
        DOLIA: "@dolia1012",
        SWEETIE: "@ps_sweetie",
        JENNY: "@jenny_psbee8386"
      }
    },
    {
      id: "fashion",
      name: "Fashion",
      teacher: "U",
      isTraffic: false,
      color: "#7c3aed",
      gradient: "linear-gradient(135deg, #7c3aed, #5b21b6)",
      icon: "fa-solid fa-wand-magic-sparkles",
      emoji: "👑",
      aliases: [],
      trackerCode: "FASHION88",
      tiktokHandle: "novarch_here",
      tiktokHandles: ["novarch_here"],
      timeline: { shift: "08:40", duration: 40, liveDelay: 5, room: "G" },
      kpiTarget: 3700000,
      kpiBasic: 3000000,
      members: ["Naul", "Dylan", "Tboo", "Feng", "Ben", "TAT"],
      memberHandles: {
        NAUL: "@nnaul0000",
        DYLAN: "@_.dylanisme._",
        TBOO: "@tboohere_198",
        FENG: "@feng__22",
        TAT: "@ttotheatothet"
      }
    },
    {
      id: "royen_one",
      name: "Royen:One",
      teacher: "U",
      isTraffic: true,
      color: "#ea580c",
      gradient: "linear-gradient(135deg, #f97316, #ea580c)",
      icon: "fa-solid fa-crown",
      emoji: "💫",
      aliases: ["ROYEN", "ASTRAX"],
      trackerCode: "ROYEN88",
      tiktokHandle: "royen_one.official",
      tiktokHandles: ["royen_one.official", "royen.one_here"],
      timeline: { shift: "07:20", duration: 40, liveDelay: 5, room: "2" },
      kpiTarget: 4200000,
      kpiBasic: 2700000,
      members: ["Kai", "Cobra", "Drake", "Wren", "Maryz", "JiWyn"],
      memberHandles: {
        KAI: "@toilakaiday",
        COBRA: "@cobra.here1",
        DRAKE: "@drake_demonking",
        WREN: "@wrxnvibe",
        MARYZ: "@ps_maryz"
      }
    },
    {
      id: "miracle",
      name: "Miracle",
      teacher: "DINO",
      isTraffic: false,
      color: "#16a34a",
      gradient: "linear-gradient(135deg, #10b981, #059669)",
      icon: "fa-solid fa-star",
      emoji: "🌟",
      aliases: ["BNART", "VNART"],
      trackerCode: "MIRACLE88",
      tiktokHandle: "miraclelive_01",
      tiktokHandles: ["miraclelive_01", "bnart.foryou"],
      timeline: { shift: "08:40", duration: 40, liveDelay: 5, room: "G" },
      kpiTarget: 5400000,
      kpiBasic: 3500000,
      members: ["Bambi", "Carrot", "Koni", "Sofie", "Katty"],
      memberHandles: {
        CARROT: "@rabbitvibes_",
        KONI: "@koni_004",
        SOFIE: "@dairycow_311"
      }
    },
    {
      id: "lullaby",
      name: "Lullaby",
      teacher: "DINO",
      isTraffic: false,
      color: "#ca8a04",
      gradient: "linear-gradient(135deg, #f59e0b, #d97706)",
      icon: "fa-solid fa-music",
      emoji: "🎵",
      aliases: ["ELRIS", "BEE"],
      trackerCode: "LULLABY88",
      tiktokHandle: "pselris101",
      tiktokHandles: ["pselris101", "psbee.official"],
      timeline: { shift: "07:20", duration: 40, liveDelay: 5, room: "G" },
      kpiTarget: 2000000,
      kpiBasic: 1500000,
      members: ["Zumi", "Nini", "Chisty", "Nari", "Anna", "Kari"],
      memberHandles: {}
    },
    {
      id: "orion",
      name: "Orion",
      teacher: "KEN",
      isTraffic: true,
      color: "#0891b2",
      gradient: "linear-gradient(135deg, #06b6d4, #0284c7)",
      icon: "fa-solid fa-rocket",
      emoji: "🌌",
      aliases: [],
      trackerCode: "ORION88",
      tiktokHandle: "orion.here",
      tiktokHandles: ["orion.here"],
      timeline: { shift: "08:00", duration: 45, liveDelay: 5, room: "2" },
      kpiTarget: 1500000,
      kpiBasic: 1000000,
      members: ["Roy", "Willy", "Christ", "TarMix", "Felix", "Tarus"],
      memberHandles: {
        ROY: "@roy1m83",
        WILLY: "@willytop1congt",
        CHRIST: { handle: "@christ._life", subHandle: "@pstnnkij6i3" },
        TARMIX: "@tarmix201_"
      }
    }
  ];

  // ===========================================================================
  // TIỆN ÍCH CHUẨN HÓA & TRA CỨU
  // ===========================================================================
  function stripAccents(str) {
    return String(str || "")
      .normalize("NFD")
      .replace(/[\u0300-\u036f]/g, "")
      .replace(/đ/g, "d")
      .replace(/Đ/g, "D");
  }

  function normKey(str) {
    return stripAccents(String(str || ""))
      .trim()
      .toUpperCase()
      .replace(/[\s:_\-.\(\)\/]+/g, "");
  }

  function slugId(str) {
    const s = stripAccents(String(str || ""))
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, "_")
      .replace(/^_+|_+$/g, "");
    return s || ("team_" + Math.random().toString(36).slice(2, 7));
  }

  function cleanHandle(h) {
    return String(h || "").trim().replace(/^@+/, "").toLowerCase();
  }

  function formatHandleAt(h) {
    const c = cleanHandle(h);
    return c ? "@" + c : "";
  }

  function titleCaseFallback(str) {
    const s = String(str || "").trim();
    if (!s) return "";
    if (s !== s.toUpperCase()) return s;
    return s
      .split(/([\s:\-\/]+)/)
      .map(part => (/^[A-Z]+$/.test(part) ? part.charAt(0) + part.slice(1).toLowerCase() : part))
      .join("");
  }

  function extractShortTeamText(raw) {
    let s = String(raw || "")
      .replace(/[\r\n\t]+/g, " ")
      .replace(/\s*\/\s*/g, " / ")
      .replace(/\s+/g, " ")
      .trim();
    if (!s) return "";
    if (/^GROUP:/i.test(s)) s = s.slice(6).trim();
    if (/^TEAM\s+/i.test(s) && s.includes("-")) {
      s = s.split("-").slice(1).join("-").trim();
    } else if (s.includes(" - ") && !s.includes("/")) {
      s = s.split(" - ").pop().trim();
    } else if (/^TEAM\s+(?:THẦY\s+|CÔ\s+)?\S+\s+.+$/i.test(s)) {
      s = s.replace(/^TEAM\s+(?:THẦY\s+|CÔ\s+)?\S+\s+/i, "").trim();
    }
    return s;
  }

  function findMasterTemplate(raw) {
    if (!raw) return null;
    const rawId = String(raw.id || "").trim().toLowerCase();
    const rawNameKey = normKey(raw.name || raw.displayName || "");
    const rawAliases = (Array.isArray(raw.aliases) ? raw.aliases : []).map(normKey);

    for (const tpl of MASTER_TEAMS) {
      if (rawId && tpl.id === rawId) return tpl;
      const tplKeys = [normKey(tpl.id), normKey(tpl.name), ...(tpl.aliases || []).map(normKey)];
      if (rawNameKey && tplKeys.includes(rawNameKey)) return tpl;
      if (rawAliases.some(a => a && tplKeys.includes(a))) return tpl;
    }
    return null;
  }

  function normalizeGroup(raw, idx) {
    const tpl = findMasterTemplate(raw) || {};
    const displayName = String(
      raw.displayName ||
      (raw.name && raw.name !== String(raw.name).toUpperCase() ? raw.name : "") ||
      tpl.name ||
      titleCaseFallback(raw.name || raw.id || `Team ${idx + 1}`)
    ).trim();

    const upperName = String(raw.name || displayName || tpl.name || `TEAM_${idx + 1}`).trim().toUpperCase();
    const id = String(raw.id || tpl.id || slugId(upperName)).trim().toLowerCase();

    const aliasSet = new Set();
    const addAlias = (a) => {
      const clean = String(a || "").trim().toUpperCase();
      if (clean && normKey(clean) !== normKey(upperName)) aliasSet.add(clean);
    };
    if (Array.isArray(raw.aliases)) raw.aliases.forEach(addAlias);
    else if (Array.isArray(tpl.aliases)) tpl.aliases.forEach(addAlias);

    const color = String(raw.color || tpl.color || DEFAULT_COLOR_PALETTE[idx % DEFAULT_COLOR_PALETTE.length]).trim();
    const gradient = String(raw.gradient || tpl.gradient || DEFAULT_GRADIENT_PALETTE[idx % DEFAULT_GRADIENT_PALETTE.length]).trim();
    const icon = String(raw.icon || tpl.icon || "fa-solid fa-users").trim();
    const emoji = String(raw.emoji || tpl.emoji || "⭐").trim();
    const teacher = String(raw.teacher !== undefined ? raw.teacher : (tpl.teacher || "")).trim().toUpperCase();
    const isTraffic = Boolean(raw.isTraffic !== undefined ? raw.isTraffic : (tpl.isTraffic || false));

    const primaryHandle = cleanHandle(raw.tiktokHandle !== undefined ? raw.tiktokHandle : (tpl.tiktokHandle || ""));
    const psTiktokHandle = cleanHandle(raw.psTiktokHandle !== undefined ? raw.psTiktokHandle : (tpl.psTiktokHandle || ""));
    const handleSet = new Set();
    if (primaryHandle) handleSet.add(primaryHandle);
    const rawHandles = Array.isArray(raw.tiktokHandles) ? raw.tiktokHandles : (Array.isArray(tpl.tiktokHandles) ? tpl.tiktokHandles : []);
    rawHandles.forEach(h => {
      const ch = cleanHandle(h);
      if (ch) handleSet.add(ch);
    });

    const teamEffMode = ["all", "from_date", "from_month", "range"].includes(raw.effectiveMode) ? raw.effectiveMode : "all";
    const teamEffFrom = /^\d{4}-\d{2}-\d{2}$/.test(String(raw.effectiveFrom || "").trim()) ? String(raw.effectiveFrom).trim() : "";
    const teamEffTo = /^\d{4}-\d{2}-\d{2}$/.test(String(raw.effectiveTo || "").trim()) ? String(raw.effectiveTo).trim() : "";
    const nameHistory = Array.isArray(raw.nameHistory) ? raw.nameHistory.filter(x => x && typeof x === "object").slice(-20) : [];

    const trackerCode = String(
      raw.trackerCode !== undefined
        ? raw.trackerCode
        : (tpl.trackerCode || (normKey(upperName).replace(/[^A-Z0-9]/g, "") + "88"))
    ).trim().toUpperCase();

    const tlRaw = (raw.timeline && typeof raw.timeline === "object") ? raw.timeline : (tpl.timeline || {});
    const timeline = {
      shift: String(tlRaw.shift || "08:00").trim(),
      duration: Number(tlRaw.duration) || 40,
      liveDelay: Number(tlRaw.liveDelay) >= 0 ? Number(tlRaw.liveDelay) : 5,
      room: String(tlRaw.room || (isTraffic ? "2" : "G")).trim()
    };

    const tplMemberHandles = (tpl.memberHandles && typeof tpl.memberHandles === "object") ? tpl.memberHandles : {};
    const explicitMemberHandles = (raw.memberHandles && typeof raw.memberHandles === "object") ? raw.memberHandles : {};
    const rawMemberMeta = (raw.memberMeta && typeof raw.memberMeta === "object") ? raw.memberMeta : {};
    const hasExplicitMetaMap = Boolean(raw.memberMeta && typeof raw.memberMeta === "object");
    const rawDisplayMembers = Array.isArray(raw.displayMembers) ? raw.displayMembers : [];
    const rawMembers = Array.isArray(raw.members) ? raw.members : [];

    const seenMembers = new Set();
    const members = [];
    const displayMembers = [];
    const memberMeta = {};

    rawMembers.forEach((m, mi) => {
      const rawStr = typeof m === "object" && m !== null ? String(m.displayName || m.name || "") : String(m || "");
      const trimmed = rawStr.trim();
      if (!trimmed) return;
      const upper = trimmed.toUpperCase();
      const mk = normKey(upper);
      if (!mk || seenMembers.has(mk)) return;
      seenMembers.add(mk);

      const hasOwnMeta = Object.prototype.hasOwnProperty.call(rawMemberMeta, upper);
      const hasExplicitHandle = Object.prototype.hasOwnProperty.call(explicitMemberHandles, upper);

      const explicitDisp =
        (typeof m === "object" && m && m.displayName) ||
        (hasOwnMeta && rawMemberMeta[upper] && rawMemberMeta[upper].displayName) ||
        (rawDisplayMembers[mi] && normKey(rawDisplayMembers[mi]) === mk ? rawDisplayMembers[mi] : "") ||
        (trimmed !== upper ? trimmed : "") ||
        (tpl.members || []).find(tm => normKey(tm) === mk) ||
        titleCaseFallback(trimmed);

      // Quyền ưu tiên SSOT: memberMeta (dữ liệu từ Roster Manager / Cloud) > raw.memberHandles > object m > tpl.memberHandles (chỉ dùng khi khởi tạo mặc định chưa có memberMeta)
      let hEntry = null;
      if (hasOwnMeta) {
        hEntry = rawMemberMeta[upper];
      } else if (hasExplicitHandle) {
        hEntry = explicitMemberHandles[upper];
      } else if (typeof m === "object" && m && (m.handle || m.tiktokHandle || m.subHandle)) {
        hEntry = m;
      } else if (!hasExplicitMetaMap) {
        hEntry = tplMemberHandles[upper] || null;
      }

      let handle = "";
      let subHandle = "";
      let psHandle = "";
      let effMode = "all";
      let effFrom = "";
      let effTo = "";
      let history = [];
      if (typeof hEntry === "string") {
        handle = formatHandleAt(hEntry);
      } else if (hEntry && typeof hEntry === "object") {
        handle = formatHandleAt(hEntry.handle || hEntry.tiktokHandle || "");
        subHandle = formatHandleAt(hEntry.subHandle || "");
        psHandle = formatHandleAt(hEntry.psHandle || "");
        if (["all", "from_date", "from_month", "range"].includes(hEntry.effectiveMode)) effMode = hEntry.effectiveMode;
        if (/^\d{4}-\d{2}-\d{2}$/.test(String(hEntry.effectiveFrom || "").trim())) effFrom = String(hEntry.effectiveFrom).trim();
        if (/^\d{4}-\d{2}-\d{2}$/.test(String(hEntry.effectiveTo || "").trim())) effTo = String(hEntry.effectiveTo).trim();
        if (Array.isArray(hEntry.history)) history = hEntry.history.filter(x => x && typeof x === "object").slice(-20);
      }

      members.push(upper);
      displayMembers.push(String(explicitDisp).trim() || upper);
      memberMeta[upper] = {
        displayName: String(explicitDisp).trim() || upper,
        ...(handle ? { handle } : {}),
        ...(subHandle ? { subHandle } : {}),
        ...(psHandle ? { psHandle } : {}),
        ...(effMode !== "all" ? { effectiveMode: effMode } : {}),
        ...(effFrom ? { effectiveFrom: effFrom } : {}),
        ...(effTo ? { effectiveTo: effTo } : {}),
        ...(history.length ? { history } : {})
      };
    });

    return {
      id,
      name: upperName,
      displayName,
      aliases: Array.from(aliasSet),
      teacher,
      isTraffic,
      color,
      gradient,
      icon,
      emoji,
      trackerCode,
      tiktokHandle: primaryHandle,
      tiktokHandles: Array.from(handleSet),
      psTiktokHandle,
      ...(teamEffMode !== "all" ? { effectiveMode: teamEffMode } : {}),
      ...(teamEffFrom ? { effectiveFrom: teamEffFrom } : {}),
      ...(teamEffTo ? { effectiveTo: teamEffTo } : {}),
      ...(nameHistory.length ? { nameHistory } : {}),
      timeline,
      kpiTarget: Number(raw.kpiTarget || tpl.kpiTarget || 0),
      kpiBasic: Number(raw.kpiBasic || tpl.kpiBasic || 0),
      members,
      displayMembers,
      memberMeta
    };
  }

  function normalizeGroups(list) {
    if (!Array.isArray(list) || list.length === 0) {
      return MASTER_TEAMS.map((g, i) => normalizeGroup(g, i));
    }
    const seenIds = new Set();
    const out = [];
    list.forEach((item, idx) => {
      if (!item || typeof item !== "object") return;
      const g = normalizeGroup(item, idx);
      let gid = g.id;
      let suffix = 2;
      while (seenIds.has(gid)) {
        gid = `${g.id}_${suffix++}`;
      }
      g.id = gid;
      seenIds.add(gid);
      out.push(g);
    });
    return out.length ? out : MASTER_TEAMS.map((g, i) => normalizeGroup(g, i));
  }

  function deepClone(v) {
    return JSON.parse(JSON.stringify(v));
  }

  function getLocalTodayISO() {
    const d = new Date();
    const y = d.getFullYear();
    const m = String(d.getMonth() + 1).padStart(2, "0");
    const day = String(d.getDate()).padStart(2, "0");
    return `${y}-${m}-${day}`;
  }

  function normalizeDeletionEntry(raw, idx) {
    if (!raw || typeof raw !== "object") return null;
    const targetType = raw.targetType === "team" ? "team" : "idol";
    const scope = ["all", "pr", "ps"].includes(raw.scope) ? raw.scope : "all";
    const effectiveMode = ["all", "from_date", "from_month", "range"].includes(raw.effectiveMode) ? raw.effectiveMode : "from_date";
    const effectiveFrom = effectiveMode === "all"
      ? ""
      : (/^\d{4}-\d{2}-\d{2}$/.test(String(raw.effectiveFrom || "").trim()) ? String(raw.effectiveFrom).trim() : "");
    const effectiveTo = effectiveMode === "range"
      ? (/^\d{4}-\d{2}-\d{2}$/.test(String(raw.effectiveTo || "").trim()) ? String(raw.effectiveTo).trim() : effectiveFrom)
      : "";
    const groupId = String(raw.groupId || "").trim().toLowerCase();
    const groupName = String(raw.groupName || "").trim();
    const memberKey = targetType === "idol" ? String(raw.memberKey || raw.displayName || "").trim().toUpperCase() : "";
    const displayName = String(raw.displayName || memberKey || groupName || "").trim();
    if (!displayName && !groupId && !memberKey) return null;

    const id = String(raw.id || `del_${targetType}_${slugId(groupId || groupName)}_${slugId(memberKey || "team")}_${idx}`).trim();
    const prHandle = formatHandleAt(raw.prHandle || "");
    const psHandle = formatHandleAt(raw.psHandle || "");
    const subHandle = formatHandleAt(raw.subHandle || "");
    const reason = String(raw.reason || "").trim();
    const membersSnapshot = Array.isArray(raw.membersSnapshot) ? deepClone(raw.membersSnapshot) : [];
    const groupSnapshot = raw.groupSnapshot && typeof raw.groupSnapshot === "object" ? deepClone(raw.groupSnapshot) : null;
    const memberSnapshot = raw.memberSnapshot && typeof raw.memberSnapshot === "object" ? deepClone(raw.memberSnapshot) : null;

    return {
      id,
      targetType,
      scope,
      groupId,
      groupName,
      memberKey,
      displayName,
      ...(prHandle ? { prHandle } : {}),
      ...(psHandle ? { psHandle } : {}),
      ...(subHandle ? { subHandle } : {}),
      effectiveMode,
      ...(effectiveFrom ? { effectiveFrom } : {}),
      ...(effectiveTo ? { effectiveTo } : {}),
      ...(reason ? { reason } : {}),
      ...(membersSnapshot.length ? { membersSnapshot } : {}),
      ...(groupSnapshot ? { groupSnapshot } : {}),
      ...(memberSnapshot ? { memberSnapshot } : {}),
      createdAt: String(raw.createdAt || new Date().toISOString()),
      updatedAt: String(raw.updatedAt || raw.createdAt || new Date().toISOString())
    };
  }

  function normalizeDeletions(list) {
    if (!Array.isArray(list)) return [];
    const seen = new Set();
    const out = [];
    list.forEach((item, idx) => {
      const norm = normalizeDeletionEntry(item, idx);
      if (!norm || seen.has(norm.id)) return;
      seen.add(norm.id);
      out.push(norm);
    });
    return out;
  }

  function isDeletionEffectiveOnDate(del, dateIso) {
    if (!del || typeof del !== "object") return false;
    const d = /^\d{4}-\d{2}-\d{2}$/.test(String(dateIso || "").trim()) ? String(dateIso).trim() : getLocalTodayISO();
    const mode = del.effectiveMode || "all";
    if (mode === "all") return true;
    if (mode === "from_date" || mode === "from_month") {
      return Boolean(del.effectiveFrom && d >= del.effectiveFrom);
    }
    if (mode === "range") {
      if (!del.effectiveFrom) return false;
      const to = del.effectiveTo || del.effectiveFrom;
      return d >= del.effectiveFrom && d <= to;
    }
    return false;
  }

  function filterGroupsAtDate(rawGroups, deletions, dateIso) {
    const groups = deepClone(Array.isArray(rawGroups) ? rawGroups : []);
    const activeDels = (Array.isArray(deletions) ? deletions : []).filter(d => isDeletionEffectiveOnDate(d, dateIso));
    if (!activeDels.length) return groups;

    const removeGroupIds = new Set();
    const removeGroupNames = new Set();
    const stripTeamPrIds = new Set();
    const stripTeamPsIds = new Set();
    const idolDels = [];

    activeDels.forEach(del => {
      if (del.targetType === "team") {
        if (del.scope === "all") {
          if (del.groupId) removeGroupIds.add(del.groupId);
          if (del.groupName) removeGroupNames.add(normKey(del.groupName));
        } else if (del.scope === "pr") {
          if (del.groupId) stripTeamPrIds.add(del.groupId);
        } else if (del.scope === "ps") {
          if (del.groupId) stripTeamPsIds.add(del.groupId);
        }
      } else {
        idolDels.push(del);
      }
    });

    const filtered = [];
    groups.forEach(g => {
      if (removeGroupIds.has(g.id) || removeGroupNames.has(normKey(g.displayName || g.name))) {
        return;
      }
      if (stripTeamPrIds.has(g.id)) {
        g.tiktokHandle = "";
        g.tiktokHandles = [];
      }
      if (stripTeamPsIds.has(g.id)) {
        g.psTiktokHandle = "";
      }
      if (idolDels.length && Array.isArray(g.members)) {
        const nextMembers = [];
        const nextDisplay = [];
        const nextMeta = { ...(g.memberMeta || {}) };
        g.members.forEach((mUp, mi) => {
          const mk = normKey(mUp);
          const disp = (g.displayMembers && g.displayMembers[mi]) || mUp;
          const matching = idolDels.filter(d => {
            const sameMember = normKey(d.memberKey || d.displayName) === mk;
            if (!sameMember) return false;
            if (!d.groupId) return true;
            return d.groupId === g.id || normKey(d.groupName) === normKey(g.displayName || g.name);
          });
          if (matching.some(d => d.scope === "all")) {
            delete nextMeta[mUp];
            return;
          }
          if (matching.length && nextMeta[mUp]) {
            const copyMeta = { ...nextMeta[mUp] };
            if (matching.some(d => d.scope === "pr")) {
              delete copyMeta.handle;
              delete copyMeta.subHandle;
            }
            if (matching.some(d => d.scope === "ps")) {
              delete copyMeta.psHandle;
            }
            nextMeta[mUp] = copyMeta;
          }
          nextMembers.push(mUp);
          nextDisplay.push(disp);
        });
        g.members = nextMembers;
        g.displayMembers = nextDisplay;
        g.memberMeta = nextMeta;
      }
      filtered.push(g);
    });
    return filtered;
  }

  // ===========================================================================
  // RUNTIME STATE + CACHE LOCALSTORAGE
  // ===========================================================================
  let _state = {
    schemaVersion: MASTER_SCHEMA_VERSION,
    groups: normalizeGroups(MASTER_TEAMS),
    accountDeletions: [],
    updatedAt: CONFIG_UPDATED_AT,
    updatedBy: "config",
    source: "config"
  };

  function getActiveGroupsList() {
    if (!Array.isArray(_state.accountDeletions) || _state.accountDeletions.length === 0) {
      return _state.groups;
    }
    return filterGroupsAtDate(_state.groups, _state.accountDeletions, getLocalTodayISO());
  }

  const _listeners = new Set();
  const _boundDbs = new WeakSet();

  function loadInitialCache() {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      if (raw) {
        const parsed = JSON.parse(raw);
        if (
          parsed &&
          Number(parsed.schemaVersion || 0) >= MASTER_SCHEMA_VERSION &&
          Number(parsed.updatedAt || 0) >= CONFIG_UPDATED_AT &&
          Array.isArray(parsed.groups) &&
          parsed.groups.length > 0
        ) {
          _state = {
            schemaVersion: Number(parsed.schemaVersion) || MASTER_SCHEMA_VERSION,
            groups: normalizeGroups(parsed.groups),
            accountDeletions: normalizeDeletions(parsed.accountDeletions),
            updatedAt: Number(parsed.updatedAt) || CONFIG_UPDATED_AT,
            updatedBy: String(parsed.updatedBy || "cache"),
            source: "cache"
          };
          return;
        }
      }
    } catch (_) {}
    // Nếu chưa có cache mới hơn hoặc cache cũ hơn file code -> đồng bộ lại cache theo code mới nhất
    persistLocalCache(_state);
  }

  function persistLocalCache(st) {
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify({
        schemaVersion: st.schemaVersion || MASTER_SCHEMA_VERSION,
        groups: st.groups,
        accountDeletions: Array.isArray(st.accountDeletions) ? st.accountDeletions : [],
        updatedAt: st.updatedAt,
        updatedBy: st.updatedBy || ""
      }));
      // Đồng bộ luôn sang key cũ của idol-coin để không bao giờ hiện danh sách lỗi thời
      localStorage.setItem(LEGACY_COIN_STORAGE_KEY, JSON.stringify({
        schemaVersion: st.schemaVersion || MASTER_SCHEMA_VERSION,
        groups: filterGroupsAtDate(st.groups, st.accountDeletions, getLocalTodayISO()),
        updatedAt: st.updatedAt,
        updatedBy: st.updatedBy || ""
      }));
    } catch (_) {}
  }

  function notifyListeners(reason) {
    const snap = getState();
    _listeners.forEach(fn => {
      try { fn(snap, reason); } catch (err) { console.error("[PSRoster listener]", err); }
    });
  }

  loadInitialCache();

  if (typeof global.addEventListener === "function") {
    global.addEventListener("storage", function (e) {
      if (e.key !== STORAGE_KEY || !e.newValue) return;
      try {
        const parsed = JSON.parse(e.newValue);
        if (parsed && Array.isArray(parsed.groups) && parsed.groups.length > 0) {
          if (Number(parsed.updatedAt || 0) >= Number(_state.updatedAt || 0)) {
            _state = {
              schemaVersion: Number(parsed.schemaVersion) || MASTER_SCHEMA_VERSION,
              groups: normalizeGroups(parsed.groups),
              accountDeletions: normalizeDeletions(parsed.accountDeletions),
              updatedAt: Number(parsed.updatedAt) || Date.now(),
              updatedBy: String(parsed.updatedBy || "storage"),
              source: "storage"
            };
            notifyListeners("storage");
          }
        }
      } catch (_) {}
    });
  }

  // ===========================================================================
  // PUBLIC API — TRA CỨU & BIẾN ĐỔI DỮ LIỆU CHO TỪNG TRANG
  // ===========================================================================
  function getState() {
    return {
      schemaVersion: _state.schemaVersion,
      groups: deepClone(getActiveGroupsList()),
      rawGroups: deepClone(_state.groups),
      accountDeletions: deepClone(_state.accountDeletions || []),
      updatedAt: _state.updatedAt,
      updatedBy: _state.updatedBy,
      source: _state.source
    };
  }

  function getGroups() {
    return deepClone(getActiveGroupsList());
  }

  function getRawGroups() {
    return deepClone(_state.groups);
  }

  function getGroupsAtDate(dateIso) {
    return filterGroupsAtDate(_state.groups, _state.accountDeletions, dateIso);
  }

  function getAccountDeletions() {
    return deepClone(_state.accountDeletions || []);
  }

  function getGroupsRef() {
    return getActiveGroupsList();
  }

  function getDefaultGroups() {
    return normalizeGroups(MASTER_TEAMS);
  }

  function getPreferredOrderIds() {
    return getActiveGroupsList().map(g => g.id);
  }

  function resolveGroup(rawInput) {
    if (!rawInput) return null;
    if (typeof rawInput === "object" && rawInput.id) {
      const byId = _state.groups.find(g => g.id === rawInput.id);
      if (byId) return byId;
    }
    const rawStr = String(rawInput || "").trim();
    if (!rawStr) return null;

    // Thử khớp theo TikTok handle trước (nếu có @ hoặc dấu chấm)
    const handleCandidate = cleanHandle(rawStr);
    if (handleCandidate) {
      for (const g of _state.groups) {
        if (g.tiktokHandle === handleCandidate || (g.tiktokHandles || []).includes(handleCandidate)) {
          return g;
        }
      }
    }

    const candidates = [rawStr, extractShortTeamText(rawStr)].filter(Boolean);
    const candKeys = new Set(candidates.map(normKey).filter(Boolean));
    const candLowers = new Set(candidates.map(c => c.trim().toLowerCase()));

    // 1. Khớp chính xác id, name, displayName, aliases
    for (const g of _state.groups) {
      if (candLowers.has(g.id)) return g;
      const gKeys = [normKey(g.id), normKey(g.name), normKey(g.displayName), ...(g.aliases || []).map(normKey)];
      for (const ck of candKeys) {
        if (gKeys.includes(ck)) return g;
      }
    }

    // 2. Khớp chứa từ khóa (VD: "Royen:one (Astrax)", "✨ PR.ANGELIK ✨", "TEAM U ROYEN:ONE")
    for (const g of _state.groups) {
      const gKeys = [normKey(g.name), ...(g.aliases || []).map(normKey)].filter(k => k.length >= 3);
      for (const ck of candKeys) {
        for (const gk of gKeys) {
          if (ck.includes(gk)) return g;
        }
      }
    }
    return null;
  }

  function canonicalKey(rawInput) {
    const g = resolveGroup(rawInput);
    if (g) return g.name;
    const short = extractShortTeamText(rawInput).toUpperCase().replace(/\s+/g, " ").trim();
    return short;
  }

  function getDisplayName(rawInput) {
    const g = resolveGroup(rawInput);
    if (g) return g.displayName;
    return extractShortTeamText(rawInput) || String(rawInput || "").trim();
  }

  function getTeacher(rawInput) {
    const g = resolveGroup(rawInput);
    return g ? (g.teacher || "") : "";
  }

  function isTrafficGroup(rawInput) {
    const g = resolveGroup(rawInput);
    return Boolean(g && g.isTraffic);
  }

  function getTrafficGroups() {
    return getActiveGroupsList().filter(g => g.isTraffic).map(g => g.name);
  }

  function getKnownLiveSubs() {
    const set = new Set();
    _state.groups.forEach(g => {
      set.add(g.name);
      (g.aliases || []).forEach(a => set.add(a));
    });
    return Array.from(set);
  }

  function getDefaultBadges() {
    const map = { ...DEFAULT_NON_LIVE_BADGES };
    _state.groups.forEach(g => {
      map[g.name] = g.gradient;
      (g.aliases || []).forEach(a => {
        if (!map[a]) map[a] = g.gradient;
      });
    });
    return map;
  }

  function getDisplayNameMap() {
    const map = {};
    _state.groups.forEach(g => {
      if (g.psTiktokHandle) map[g.psTiktokHandle] = g.displayName;
      if (g.tiktokHandle) map[g.tiktokHandle] = g.displayName;
      (g.tiktokHandles || []).forEach(h => {
        if (h) map[h] = g.displayName;
      });
      if (g.memberMeta && typeof g.memberMeta === "object") {
        Object.entries(g.memberMeta).forEach(([mUp, meta]) => {
          const psH = cleanHandle(meta && meta.psHandle);
          if (psH) map[psH] = `${g.displayName} • ${(meta && meta.displayName) || mUp}`;
        });
      }
    });
    return map;
  }

  function getPsKpiAccountsMap() {
    const out = [];
    getActiveGroupsList().forEach(g => {
      if (g.psTiktokHandle) {
        out.push({
          type: "GROUP",
          groupId: g.id,
          groupName: g.displayName,
          accountName: g.psTiktokHandle,
          displayName: g.displayName,
          effectiveMode: g.effectiveMode || "all",
          effectiveFrom: g.effectiveFrom || "",
          effectiveTo: g.effectiveTo || ""
        });
      }
      g.members.forEach((mUp, mi) => {
        const meta = (g.memberMeta && g.memberMeta[mUp]) || {};
        const psH = cleanHandle(meta.psHandle || "");
        if (psH) {
          const disp = (g.displayMembers && g.displayMembers[mi]) || meta.displayName || mUp;
          out.push({
            type: "IDOL",
            groupId: g.id,
            groupName: g.displayName,
            member: mUp,
            accountName: psH,
            displayName: `${g.displayName} - ${disp}`,
            effectiveMode: meta.effectiveMode || "all",
            effectiveFrom: meta.effectiveFrom || "",
            effectiveTo: meta.effectiveTo || ""
          });
        }
      });
    });
    return out;
  }

  function getDefaultGroupCodes() {
    const map = {};
    _state.groups.forEach(g => {
      if (g.trackerCode) {
        map[g.displayName] = g.trackerCode;
      }
    });
    return map;
  }

  function getGroupVisualDefaults() {
    const map = {};
    _state.groups.forEach(g => {
      const teacherText = g.teacher
        ? (g.teacher === "U" ? "Team Cô U" : `Team Thầy ${titleCaseFallback(g.teacher)}`)
        : "Team Passion Star";
      const subtitle = g.isTraffic ? `${teacherText} • Nhóm Lưu Lượng` : teacherText;
      const entry = { name: g.displayName, subtitle, grad: g.gradient, color: g.color, teacher: g.teacher, isTraffic: g.isTraffic };
      map[g.name] = entry;
      (g.aliases || []).forEach(a => {
        if (!map[a]) map[a] = { ...entry };
      });
    });
    return map;
  }

  function getDailyTimelineTeams() {
    return getActiveGroupsList().map((g, idx) => ({
      name: g.displayName,
      shift: (g.timeline && g.timeline.shift) || "08:00",
      duration: (g.timeline && Number(g.timeline.duration)) || 40,
      liveDelay: (g.timeline && Number(g.timeline.liveDelay) >= 0) ? Number(g.timeline.liveDelay) : 5,
      room: (g.timeline && g.timeline.room) || (g.isTraffic ? "2" : (idx % 2 === 0 ? "G" : "2")),
      calcMode: "auto",
      isActiveOriginal: true,
      isTraffic: Boolean(g.isTraffic)
    }));
  }

  function getTrackerDefaults() {
    const GROUP_PRESETS = {};
    const RAW_GROUPS = [];
    const RAW_IDOLS = [];
    const DEFAULT_GROUP_CODES = {};

    getActiveGroupsList().forEach(g => {
      GROUP_PRESETS[g.displayName] = { icon: g.emoji || "⭐", color: g.color || "#6366f1" };
      DEFAULT_GROUP_CODES[g.displayName] = g.trackerCode || (normKey(g.name) + "88");

      const grpHandle = formatHandleAt(g.tiktokHandle || (g.tiktokHandles && g.tiktokHandles[0]) || g.id);

      RAW_GROUPS.push({
        id: "grp_" + g.id,
        idolName: "Kênh Nhóm",
        handle: grpHandle || ("@" + g.id),
        groupName: g.displayName
      });

      g.members.forEach((mUpper, mi) => {
        const meta = (g.memberMeta && g.memberMeta[mUpper]) || {};
        const disp = (g.displayMembers && g.displayMembers[mi]) || meta.displayName || titleCaseFallback(mUpper);
        const h = meta.handle || ("@" + slugId(disp));
        RAW_IDOLS.push({
          id: "idol_" + slugId(mUpper),
          idolName: disp,
          handle: h,
          ...(meta.subHandle ? { subHandle: meta.subHandle } : {}),
          groupName: g.displayName
        });
      });
    });

    const DEFAULT_ACCOUNTS = [
      ...RAW_GROUPS.map((g, i) => ({
        id: g.id, role: "GROUP", groupName: g.groupName, idolName: g.idolName,
        name: `${g.groupName} (Kênh Nhóm)`, handle: g.handle, subHandle: "",
        url: `https://www.tiktok.com/${g.handle}`, order: i + 1
      })),
      ...RAW_IDOLS.map((it, i) => ({
        id: it.id, role: "IDOL", groupName: it.groupName, idolName: it.idolName,
        name: `${it.groupName} - ${it.idolName}`, handle: it.handle, subHandle: it.subHandle || "",
        url: `https://www.tiktok.com/${it.handle}`, order: RAW_GROUPS.length + i + 1
      }))
    ];

    return { GROUP_PRESETS, RAW_GROUPS, RAW_IDOLS, DEFAULT_ACCOUNTS, DEFAULT_GROUP_CODES };
  }

  function hexToRgba(hex, alpha) {
    const h = String(hex || "").replace("#", "").trim();
    if (!/^[0-9a-fA-F]{6}$/.test(h)) return `rgba(99, 102, 241, ${alpha})`;
    const r = parseInt(h.slice(0, 2), 16);
    const g = parseInt(h.slice(2, 4), 16);
    const b = parseInt(h.slice(4, 6), 16);
    return `rgba(${r}, ${g}, ${b}, ${alpha})`;
  }

  function getTeamBadgeStyle(rawInput) {
    const g = resolveGroup(rawInput);
    if (!g) {
      return {
        matched: false,
        id: "",
        name: String(rawInput || "").trim().toUpperCase(),
        displayName: String(rawInput || "").trim(),
        color: "#64748b",
        gradient: "linear-gradient(135deg, #64748b, #475569)",
        icon: "fa-solid fa-users",
        emoji: "⭐",
        softBg: "rgba(100, 116, 139, 0.14)",
        softBorder: "rgba(100, 116, 139, 0.3)"
      };
    }
    return {
      matched: true,
      id: g.id,
      name: g.name,
      displayName: g.displayName,
      color: g.color,
      gradient: g.gradient,
      icon: g.icon || "fa-solid fa-users",
      emoji: g.emoji || "⭐",
      softBg: hexToRgba(g.color, 0.14),
      softBorder: hexToRgba(g.color, 0.34)
    };
  }

  function getFilterOptions() {
    return getActiveGroupsList().map(g => ({
      value: g.id,
      key: g.name,
      label: g.displayName,
      color: g.color,
      icon: g.icon,
      emoji: g.emoji,
      matchTerms: Array.from(new Set([
        g.id,
        g.name.toLowerCase(),
        g.displayName.toLowerCase(),
        ...(g.aliases || []).map(a => a.toLowerCase())
      ]))
    }));
  }

  function formatMemberName(groupOrNull, memberRaw) {
    const upper = String(memberRaw || "").trim().toUpperCase();
    if (!upper) return "";
    const g = groupOrNull ? resolveGroup(groupOrNull) : null;
    if (g && g.memberMeta && g.memberMeta[upper] && g.memberMeta[upper].displayName) {
      return g.memberMeta[upper].displayName;
    }
    for (const grp of _state.groups) {
      if (grp.memberMeta && grp.memberMeta[upper] && grp.memberMeta[upper].displayName) {
        return grp.memberMeta[upper].displayName;
      }
    }
    return titleCaseFallback(memberRaw);
  }

  function getAllMembersFlat() {
    const list = [];
    getActiveGroupsList().forEach(g => {
      g.members.forEach((mUpper, mi) => {
        const meta = (g.memberMeta && g.memberMeta[mUpper]) || {};
        list.push({
          name: mUpper,
          displayName: (g.displayMembers && g.displayMembers[mi]) || meta.displayName || titleCaseFallback(mUpper),
          groupId: g.id,
          groupName: g.name,
          groupDisplayName: g.displayName,
          teacher: g.teacher,
          color: g.color,
          gradient: g.gradient,
          handle: meta.handle || "",
          subHandle: meta.subHandle || ""
        });
      });
    });
    return list;
  }

  function findMember(memberName) {
    const mk = normKey(memberName);
    if (!mk) return null;
    for (const g of _state.groups) {
      const idx = g.members.findIndex(m => normKey(m) === mk);
      if (idx >= 0) {
        const upper = g.members[idx];
        const meta = (g.memberMeta && g.memberMeta[upper]) || {};
        return {
          group: g,
          member: upper,
          displayName: (g.displayMembers && g.displayMembers[idx]) || meta.displayName || formatMemberName(g, upper),
          handle: meta.handle || "",
          subHandle: meta.subHandle || "",
          psHandle: meta.psHandle || "",
          effectiveMode: meta.effectiveMode || "all",
          effectiveFrom: meta.effectiveFrom || "",
          effectiveTo: meta.effectiveTo || "",
          history: Array.isArray(meta.history) ? meta.history : []
        };
      }
    }
    return null;
  }

  function getTeamMatchRegexPattern() {
    const terms = getKnownLiveSubs()
      .map(s => s.replace(/[.*+?^${}()|[\]\\]/g, "\\$&"))
      .sort((a, b) => b.length - a.length);
    return terms.join("|");
  }

  // ===========================================================================
  // ĐỒNG BỘ FIREBASE REALTIME (system_config/idol_roster) & REST FALLBACK
  // ===========================================================================
  function applyCloudGroups(rawGroups, meta = {}) {
    if (!Array.isArray(rawGroups) || rawGroups.length === 0) return false;
    const cloudSchema = Number(meta.schemaVersion || 0);
    const cloudUpdatedAt = Number(meta.updatedAt || 0);
    const force = Boolean(meta.force);

    // Bảo vệ: Nếu bản trên Cloud thuộc schema cũ (< v2) hoặc cũ hơn bản code mới chỉnh -> không ghi đè bản code!
    if (!force && (cloudSchema < MASTER_SCHEMA_VERSION || cloudUpdatedAt < CONFIG_UPDATED_AT)) {
      return false;
    }
    if (!force && cloudUpdatedAt < Number(_state.updatedAt || 0)) {
      return false;
    }

    const normalized = normalizeGroups(rawGroups);
    const normalizedDeletions = meta.accountDeletions !== undefined
      ? normalizeDeletions(meta.accountDeletions)
      : (_state.accountDeletions || []);
    const prevSig = JSON.stringify({ groups: _state.groups, accountDeletions: _state.accountDeletions || [] });
    const nextSig = JSON.stringify({ groups: normalized, accountDeletions: normalizedDeletions });
    _state = {
      schemaVersion: Math.max(cloudSchema, MASTER_SCHEMA_VERSION),
      groups: normalized,
      accountDeletions: normalizedDeletions,
      updatedAt: cloudUpdatedAt || Date.now(),
      updatedBy: String(meta.updatedBy || "cloud"),
      source: String(meta.source || "cloud")
    };
    persistLocalCache(_state);
    if (prevSig !== nextSig || force) {
      notifyListeners(_state.source);
    }
    return true;
  }

  function buildFirestorePayload(groups, updatedBy = "web", opts = {}) {
    const normalized = normalizeGroups(groups);
    const deletions = opts && opts.accountDeletions !== undefined
      ? normalizeDeletions(opts.accountDeletions)
      : normalizeDeletions(_state.accountDeletions);
    const now = Date.now();
    return {
      schemaVersion: MASTER_SCHEMA_VERSION,
      groups: normalized,
      accountDeletions: deletions,
      updatedAt: now,
      updatedBy: String(updatedBy || "web"),
      lastUpdatedISO: new Date(now).toISOString()
    };
  }

  async function saveToFirestore(db, fs, groups, opts = {}) {
    if (!db || !fs || typeof fs.doc !== "function" || typeof fs.setDoc !== "function") {
      throw new Error("Thiếu kết nối Firestore SDK");
    }
    const payload = buildFirestorePayload(groups, opts.updatedBy || "roster_manager", opts);
    await fs.setDoc(fs.doc(db, "system_config", "idol_roster"), payload, { merge: false });
    applyCloudGroups(payload.groups, {
      schemaVersion: payload.schemaVersion,
      accountDeletions: payload.accountDeletions,
      updatedAt: payload.updatedAt,
      updatedBy: payload.updatedBy,
      source: "local_save",
      force: true
    });
    return payload;
  }

  function bindFirestore(db, fs, opts = {}) {
    if (!db || !fs || typeof fs.doc !== "function" || typeof fs.onSnapshot !== "function") {
      return function noop() {};
    }
    if (_boundDbs.has(db) && !opts.allowDuplicate) {
      return function noop() {};
    }
    _boundDbs.add(db);

    const ref = fs.doc(db, "system_config", "idol_roster");
    const unsub = fs.onSnapshot(
      ref,
      (snap) => {
        if (snap.exists()) {
          const data = snap.data() || {};
          const applied = applyCloudGroups(data.groups, {
            schemaVersion: data.schemaVersion,
            accountDeletions: Array.isArray(data.accountDeletions) ? data.accountDeletions : [],
            updatedAt: data.updatedAt,
            updatedBy: data.updatedBy,
            source: "firebase"
          });
          // Nếu Cloud đang giữ danh sách cũ hơn bản chuẩn mới trong code & trang cho phép tự nâng cấp
          if (!applied && opts.autoUpgradeStale && typeof fs.setDoc === "function") {
            const payload = buildFirestorePayload(_state.groups, opts.updatedBy || "auto_upgrade_v2", {
              accountDeletions: _state.accountDeletions
            });
            fs.setDoc(ref, payload).catch(err => console.warn("[PSRoster] Auto-upgrade error:", err));
          }
          if (typeof opts.onSync === "function") opts.onSync(getState(), { existed: true, applied });
        } else {
          if (opts.autoSeed && typeof fs.setDoc === "function") {
            const payload = buildFirestorePayload(_state.groups, opts.updatedBy || "auto_seed_v2", {
              accountDeletions: _state.accountDeletions
            });
            fs.setDoc(ref, payload).catch(err => console.warn("[PSRoster] Auto-seed error:", err));
          }
          if (typeof opts.onSync === "function") opts.onSync(getState(), { existed: false, applied: false });
        }
      },
      (err) => {
        console.warn("[PSRoster] onSnapshot error:", err);
        if (typeof opts.onError === "function") opts.onError(err);
      }
    );
    return unsub;
  }

  // Giải mã Firestore REST API value -> JS object thuần
  function decodeFsValue(val) {
    if (!val || typeof val !== "object") return null;
    if ("stringValue" in val) return val.stringValue;
    if ("booleanValue" in val) return Boolean(val.booleanValue);
    if ("integerValue" in val) return Number(val.integerValue);
    if ("doubleValue" in val) return Number(val.doubleValue);
    if ("nullValue" in val) return null;
    if ("arrayValue" in val) {
      const arr = val.arrayValue && Array.isArray(val.arrayValue.values) ? val.arrayValue.values : [];
      return arr.map(decodeFsValue);
    }
    if ("mapValue" in val) {
      const fields = (val.mapValue && val.mapValue.fields) || {};
      const obj = {};
      Object.keys(fields).forEach(k => { obj[k] = decodeFsValue(fields[k]); });
      return obj;
    }
    return null;
  }

  async function fetchCloudRoster() {
    if (typeof fetch !== "function") return getState();
    try {
      const url = `https://firestore.googleapis.com/v1/projects/${FIREBASE_PROJECT_ID}/databases/(default)/documents/system_config/idol_roster`;
      const res = await fetch(url, { cache: "no-store" });
      if (!res.ok) return getState();
      const docJson = await res.json();
      if (!docJson || !docJson.fields) return getState();
      const decoded = decodeFsValue({ mapValue: { fields: docJson.fields } });
      if (decoded && Array.isArray(decoded.groups)) {
        applyCloudGroups(decoded.groups, {
          schemaVersion: decoded.schemaVersion,
          accountDeletions: Array.isArray(decoded.accountDeletions) ? decoded.accountDeletions : [],
          updatedAt: decoded.updatedAt,
          updatedBy: decoded.updatedBy,
          source: "firebase_rest"
        });
      }
    } catch (err) {
      console.warn("[PSRoster] REST fetch fallback:", err && err.message ? err.message : err);
    }
    return getState();
  }

  function onChange(fn) {
    if (typeof fn !== "function") return function () {};
    _listeners.add(fn);
    return function unsubscribe() { _listeners.delete(fn); };
  }

  function generateMasterTeamsSnippet(groups) {
    const normalized = normalizeGroups(groups || _state.groups);
    const cleanArr = normalized.map(g => {
      const handles = {};
      Object.entries(g.memberMeta || {}).forEach(([k, v]) => {
        if (v && v.handle) {
          handles[k] = v.subHandle ? { handle: v.handle, subHandle: v.subHandle } : v.handle;
        }
      });
      return {
        id: g.id,
        name: g.displayName,
        teacher: g.teacher,
        isTraffic: g.isTraffic,
        color: g.color,
        gradient: g.gradient,
        icon: g.icon,
        emoji: g.emoji,
        aliases: g.aliases,
        trackerCode: g.trackerCode,
        tiktokHandle: g.tiktokHandle,
        tiktokHandles: g.tiktokHandles,
        timeline: g.timeline,
        kpiTarget: g.kpiTarget,
        kpiBasic: g.kpiBasic,
        members: g.displayMembers,
        memberHandles: handles
      };
    });
    return JSON.stringify(cleanArr, null, 2);
  }

  global.PSRoster = {
    MASTER_SCHEMA_VERSION,
    CONFIG_UPDATED_AT,
    FIREBASE_PROJECT_ID,
    DEFAULT_COLOR_PALETTE,
    DEFAULT_GRADIENT_PALETTE,
    DEFAULT_NON_LIVE_BADGES,
    MASTER_TEAMS: deepClone(MASTER_TEAMS),
    // Helpers
    stripAccents,
    normKey,
    slugId,
    cleanHandle,
    formatHandleAt,
    extractShortTeamText,
    normalizeGroup,
    normalizeGroups,
    normalizeDeletionEntry,
    normalizeDeletions,
    getLocalTodayISO,
    isDeletionEffectiveOnDate,
    filterGroupsAtDate,
    // State & Getters
    getState,
    getGroups,
    getRawGroups,
    getGroupsAtDate,
    getAccountDeletions,
    getGroupsRef,
    getDefaultGroups,
    getPreferredOrderIds,
    resolveGroup,
    canonicalKey,
    getDisplayName,
    getTeacher,
    isTrafficGroup,
    getTrafficGroups,
    getKnownLiveSubs,
    getDefaultBadges,
    getDisplayNameMap,
    getPsKpiAccountsMap,
    getDefaultGroupCodes,
    getGroupVisualDefaults,
    getDailyTimelineTeams,
    getTrackerDefaults,
    getTeamBadgeStyle,
    getFilterOptions,
    formatMemberName,
    getAllMembersFlat,
    findMember,
    getTeamMatchRegexPattern,
    // Sync
    applyCloudGroups,
    buildFirestorePayload,
    saveToFirestore,
    bindFirestore,
    fetchCloudRoster,
    onChange,
    generateMasterTeamsSnippet
  };
})(typeof window !== "undefined" ? window : globalThis);
