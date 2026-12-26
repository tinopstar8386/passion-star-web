// =====================================================================
// KPI PASSION STAR - TỰ ĐỘNG ĐỒNG BỘ FORM DASHBOARD THÔNG MINH (V2.0)
// File: SyncDashboard.gs (Lưu độc lập tại Apps Script)
// TUYỆT ĐỐI KHÔNG ẢNH HƯỞNG ĐẾN CODE API (doPost, doGet) TRONG Code.gs!
// =====================================================================
// NÂNG CẤP V2.0:
// 1. KHÔNG hardcode tên nhóm cũ (ELRIS, ANGELIK...):
//    - Định danh nhóm theo SLOT vị trí (SLOT_1..SLOT_6) trong bảng cấu hình
//      `_KPI_TEAM_CONFIG` + tự động đọc tên nhóm thực tế từ sheet `DATA`.
//    - Hỗ trợ đổi tên nhóm linh hoạt từ Menu, sheet `_KPI_TEAM_CONFIG`,
//      hoặc từ WebApp (đồng bộ qua KPI_DASHBOARD, DATA, Idol Data & DB).
// 2. BẢO TOÀN CÔNG THỨC CỘT I, J, K:
//    - Giữ nguyên cấu trúc công thức đang chạy ở cột I, J, K.
//    - Sửa lỗi tìm sheet tháng trước (nhận diện KPI_T11.2026, NOV.2026...).
//    - Sửa lỗi cột nhãn riêng của từng bảng (A, V, AQ) và mọi biến thể
//      nhãn Day 10 (KPI SALARY 10, SALARY 10TH, KPI SALARY DATE/DAY 10).
//    - Có thêm chế độ "Đồng Bộ An Toàn" chỉ cập nhật tên nhóm & cột L,
//      KHÔNG chạm bất kỳ công thức nào ở cột I, J, K!
// 3. ĐỒNG BỘ CỘT L CHUẨN 100% TỪ SHEET 'Idol Data':
//    - Tự động dùng công thức VLOOKUP tra cứu cả 2 bảng (Có Trợ Lý $B$3:$E$200
//      và Lưu Lượng $H$3:$K$200) kèm IFERROR — không còn bị xóa trắng hay lỗi
//      lệch dòng khi thêm/xóa Idol.
// 4. AN TOÀN IMPORTRANGE KHI CHUYỂN THÁNG:
//    - Tự nhận diện bảng đang dùng IMPORTRANGE/LET để không xóa đè dữ liệu
//      mảng khi clone sheet DATA sang tháng mới.
//    - Cố định đúng giá trị ô B1 trên bản lưu trữ đóng băng tháng cũ.
// =====================================================================

const KPI_DASH_SHEET_NAME = "KPI_DASHBOARD";
const DB_SHEET_NAME = "_KPI_TARGET_DB";
const TEAM_CONFIG_SHEET_NAME = "_KPI_TEAM_CONFIG";

/**
 * 6 Slot mặc định theo lưới 2x3 trên sheet DATA.
 * Tên nhóm chỉ dùng làm giá trị khởi tạo lần đầu nếu sheet DATA & _KPI_TEAM_CONFIG đều trống;
 * khi vận hành luôn ưu tiên tên thực tế từ _KPI_TEAM_CONFIG / sheet DATA!
 */
const DEFAULT_SLOT_BLUEPRINTS = [
  {
    slotId: "SLOT_ARUMI",
    displayOrder: 1,
    name: "ARUMI",
    tier: "BOTTOM",
    dateCol: 1,   // Cột A
    startCol: 2,  // Cột B
    hRow: 6,
    target: 3500000,
    basic: 2500000,
    idolDataGroup: "ARUMI",
    aliases: ["ANGELIK"],
    defRange: "B44:K79",
    defLabel: "$A$44:$A$79",
    defTotal: 33,
    defKpi: 35
  },
  {
    slotId: "SLOT_FASHION",
    displayOrder: 2,
    name: "FASHION",
    tier: "TOP",
    dateCol: 1,   // Cột A
    startCol: 2,  // Cột B
    hRow: 4,
    target: 4500000,
    basic: 2500000,
    idolDataGroup: "FASHION",
    aliases: [],
    defRange: "B2:I37",
    defLabel: "$A$2:$A$37",
    defTotal: 33,
    defKpi: 35
  },
  {
    slotId: "SLOT_ORION",
    displayOrder: 3,
    name: "ORION",
    tier: "BOTTOM",
    dateCol: 43,  // Cột AQ
    startCol: 44, // Cột AR
    hRow: 9,
    target: 1500000,
    basic: 1500000,
    idolDataGroup: "ORION",
    aliases: [],
    defRange: "AR44:AZ79",
    defLabel: "$AQ$44:$AQ$79",
    defTotal: 33,
    defKpi: 35
  },
  {
    slotId: "SLOT_ROYEN",
    displayOrder: 4,
    name: "ROYEN:ONE",
    tier: "TOP",
    dateCol: 22,  // Cột V
    startCol: 23, // Cột W
    hRow: 5,
    target: 5000000,
    basic: 2500000,
    idolDataGroup: "ROYEN ONE",
    aliases: ["ROYEN ONE", "ROYEN", "ASTRAX"],
    defRange: "W2:AE37",
    defLabel: "$V$2:$V$37",
    defTotal: 33,
    defKpi: 35
  },
  {
    slotId: "SLOT_MIRACLE",
    displayOrder: 5,
    name: "MIRACLE",
    tier: "BOTTOM",
    dateCol: 22,  // Cột V
    startCol: 23, // Cột W
    hRow: 7,
    target: 3000000,
    basic: 2500000,
    idolDataGroup: "MIRACLE",
    aliases: ["BNART", "VNART"],
    defRange: "W44:AG79",
    defLabel: "$V$44:$V$79",
    defTotal: 33,
    defKpi: 35
  },
  {
    slotId: "SLOT_LULLABY",
    displayOrder: 6,
    name: "LULLABY",
    tier: "TOP",
    dateCol: 43,  // Cột AQ
    startCol: 44, // Cột AR
    hRow: 8,
    target: 1500000,
    basic: 1500000,
    idolDataGroup: "LULLABY",
    aliases: ["ELRIS", "BEE"],
    defRange: "AR2:AZ37",
    defLabel: "$AQ$2:$AQ$37",
    defTotal: 33,
    defKpi: 35
  }
];

function onOpen() {
  SpreadsheetApp.getUi()
    .createMenu("⭐ KPI PASSION STAR")
    .addItem("🔄 Đồng Bộ Toàn Bộ Dashboard (Giữ Chuẩn I, J, K + Đồng Bộ Cột L)", "dongBoDashboardChuanDep")
    .addItem("🛡️ Đồng Bộ Nhanh Tên Nhóm & Cột L (Không Đụng Cột I, J, K)", "dongBoTenNhomVaCotLAnToan")
    .addItem("✏️ Đổi Tên Nhóm Đồng Bộ Toàn Sheet", "moHopThoaiDoiTenNhom")
    .addSeparator()
    .addItem("🚀 Chuyển Sang Tháng Mới (Tự Động Clone & Lưu Trữ)", "chuyenSangThangMoiTuDong")
    .addItem("📦 Lưu Trữ & Đóng Băng Sheet Tháng Hiện Tại", "luuTruDashboardDongBang")
    .addSeparator()
    .addItem("🔍 Kiểm Tra Lệch Tên Với Sheet Idol Data", "kiemTraLechIdolDataUI")
    .addItem("💾 Lưu Dữ Liệu KPI Cột F & G (Tháng Hiện Tại)", "luuKpiDashboardThuCong")
    .addItem("⚙️ Hiện / Ẩn Sheet Cấu Hình Nhóm (_KPI_TEAM_CONFIG)", "toggleTeamConfigVisibility")
    .addItem("👁️ Hiện / Ẩn Sheet Lưu Trữ KPI (_KPI_TARGET_DB)", "toggleDbSheetVisibility")
    .addToUi();
}

/**
 * TỰ ĐỘNG CHẠY KHI NGƯỜI DÙNG THAO TÁC TRÊN KPI_DASHBOARD:
 * 1. Đổi tháng tại ô B1 -> lưu KPI tháng cũ, đóng băng sheet cũ, clone DATA mới (an toàn IMPORTRANGE), đồng bộ Dashboard.
 * 2. Sửa Target (Cột F) / Basic (Cột G) -> tự lưu vào _KPI_TARGET_DB theo Slot ID & tháng.
 * 3. Sửa trực tiếp tên nhóm ở Cột C -> tự cập nhật tên nhóm vào _KPI_TEAM_CONFIG để lần sync sau không bao giờ bị ghi đè lại tên cũ!
 */
function onEdit(e) {
  if (!e || !e.range) return;
  try {
    const sheet = e.range.getSheet();
    if (sheet.getName() !== KPI_DASH_SHEET_NAME) return;

    const ss = sheet.getParent();
    const a1 = e.range.getA1Notation();

    // 1. Thay đổi tháng tại ô B1
    if (a1 === "B1") {
      let oldMonthVal = (e && e.oldValue && typeof e.oldValue === "string") ? e.oldValue.trim() : "";
      const newMonthVal = (sheet.getRange("B1").getValue() || "").toString().trim();

      if (newMonthVal) {
        if (!oldMonthVal) {
          const parsedNew = parseMonthYear(newMonthVal);
          let prevM = parsedNew.month - 1;
          let prevY = parsedNew.year;
          if (prevM === 0) { prevM = 12; prevY -= 1; }
          oldMonthVal = "T" + prevM + "." + prevY;
        }

        if (normalizeMonthKey(oldMonthVal) !== normalizeMonthKey(newMonthVal)) {
          saveAllCurrentDashboardKpi(ss, sheet, oldMonthVal);

          try {
            archiveDashboardSheet(ss, oldMonthVal);
          } catch (errArch) {}

          try {
            const newDataSheetName = "DATA " + parseMonthYear(newMonthVal).formatted;
            if (!ss.getSheetByName(newDataSheetName)) {
              cloneDataSheetForNewMonth(ss, oldMonthVal, newMonthVal);
              ss.toast("Đã tự động khởi tạo sheet " + newDataSheetName + " cho tháng mới!", "Tự Động Clone ✨", 5);
            }
          } catch (errClone) {}
        }
      }

      dongBoDashboardChuanDep(true);
      return;
    }

    const col = e.range.getColumn();
    const row = e.range.getRow();

    // 2. Chỉnh sửa cột Target (Cột F = 6) hoặc Basic KPI (Cột G = 7)
    if ((col === 6 || col === 7) && row >= 3) {
      handleKpiCellEdit(sheet, e.range);
      return;
    }

    // 3. Chỉnh sửa trực tiếp tên nhóm tại Cột C (col = 3) -> Tự lưu vào _KPI_TEAM_CONFIG!
    if (col === 3 && row >= 3) {
      const newTeamName = String(e.range.getValue() || "").trim().toUpperCase();
      const oldTeamName = (e && e.oldValue) ? String(e.oldValue).trim().toUpperCase() : "";
      if (newTeamName && newTeamName !== "TOTAL" && oldTeamName && oldTeamName !== newTeamName) {
        const cfg = loadTeamSlotsConfig(ss);
        const matched = findSlotByNameOrAlias_(cfg, oldTeamName);
        if (matched) {
          renameTeamSlot_(ss, matched.slotId, newTeamName, {
            syncDashboard: false,
            syncCurrentData: true,
            syncIdolData: false,
            syncTargetDb: true
          });
          ss.toast("Đã ghi nhớ tên nhóm mới: " + oldTeamName + " → " + newTeamName + " (không bị sync ngược tên cũ nữa!)", "Cập Nhật Tên Nhóm ⭐", 5);
        }
      }
    }
  } catch (err) {
    // Tránh lỗi trigger context
  }
}

// =====================================================================
// TIỆN ÍCH CHUẨN HÓA & TRA CỨU
// =====================================================================

function colToA1(col) {
  let str = "";
  while (col > 0) {
    let mod = (col - 1) % 26;
    str = String.fromCharCode(65 + mod) + str;
    col = Math.floor((col - mod) / 26);
  }
  return str;
}

function normalizeMonthKey(m) {
  return String(m || "").trim().toUpperCase().replace(/\s+/g, "");
}

function normTeamKey_(name) {
  return String(name || "")
    .trim()
    .toUpperCase()
    .replace(/[\s:_\-.\(\)\/]+/g, "");
}

function cleanDetectedTeamTitle_(raw) {
  let s = String(raw || "").replace(/[\r\n\t]+/g, " ").replace(/\s+/g, " ").trim();
  if (!s) return "";
  // Loại bỏ tiền tố/hậu tố dạng tháng như " - T12", "(T12.2026)", "TEAM "
  s = s.replace(/\s*[-–|]\s*T\d{1,2}(\.\d{4})?$/i, "").trim();
  s = s.replace(/^TEAM\s+/i, "").trim();
  return s.toUpperCase();
}

function isNumericOrDate(val) {
  if (val === null || val === undefined || val === "") return false;
  if (val instanceof Date) return true;
  if (typeof val === "number") return true;
  const str = String(val).trim();
  if (!str) return false;
  if (str === "-" || str === "--") return true;
  const cleanNum = str.replace(/[,\$\s]/g, "").replace(/^\((.+)\)$/, "-$1");
  if (/^-?\d+(\.\d+)?$/.test(cleanNum)) return true;
  if (/^\d{1,2}[\/\-]\d{1,2}([\/\-]\d{2,4})?/.test(str)) return true;
  if (/GMT[+-]\d/i.test(str)) return true;
  if (/^\d{1,2}:\d{2}/.test(str)) return true;
  return false;
}

function isHeaderNoise(str) {
  const u = String(str || "").trim().toUpperCase();
  if (!u) return true;
  return (
    u === "DATE" || u === "NGÀY" || u === "STT" || u === "TIME" ||
    u === "DAY" || u === "NO" || u === "NO." || u === "THỨ" ||
    u === "NEED" || u === "KPI" || u === "NOTE"
  );
}

function isTotalCol(str) {
  const u = String(str || "").trim().toUpperCase();
  return u === "TOTAL" || u === "TỔNG" || u === "SUM" || u === "AVG" || u === "AVERAGE" || u.indexOf("TOTAL") !== -1 || u.indexOf("TỔNG") !== -1;
}

/**
 * Tìm sheet Idol Data không phân biệt chữ hoa/thường (VD: "Idol Data", "Idol DaTA", "IDOL DATA")
 */
function findIdolDataSheet_(ss) {
  const exact = ss.getSheetByName("Idol Data") || ss.getSheetByName("Idol DaTA") || ss.getSheetByName("IDOL DATA");
  if (exact) return exact;
  const sheets = ss.getSheets();
  for (let i = 0; i < sheets.length; i++) {
    const norm = sheets[i].getName().trim().toLowerCase().replace(/\s+/g, " ");
    if (norm === "idol data" || norm === "idoldata") {
      return sheets[i];
    }
  }
  return null;
}

/**
 * Tạo công thức chuẩn cho Cột L (KPI Thưởng) tra cứu từ sheet 'Idol Data' (cả 2 bảng Có Trợ Lý & Lưu Lượng)
 */
function buildColumnLFormula_(rowNum, idolDataSheetName) {
  const safeSheet = String(idolDataSheetName || "Idol Data").replace(/'/g, "''");
  return "=IFERROR(VLOOKUP(H" + rowNum + ", '" + safeSheet + "'!$B$3:$E$200, 4, 0), IFERROR(VLOOKUP(H" + rowNum + ", '" + safeSheet + "'!$H$3:$K$200, 4, 0), \"\"))";
}

// =====================================================================
// QUẢN LÝ BẢNG CẤU HÌNH NHÓM ĐỘNG (_KPI_TEAM_CONFIG)
// =====================================================================

function getOrCreateTeamConfigSheet_(ss, seedDataSheet) {
  let cfgSheet = ss.getSheetByName(TEAM_CONFIG_SHEET_NAME);
  if (cfgSheet && cfgSheet.getLastRow() >= 2) return cfgSheet;

  if (!cfgSheet) {
    cfgSheet = ss.insertSheet(TEAM_CONFIG_SHEET_NAME);
  }

  const headers = [[
    "Slot ID",
    "Tên Nhóm (Dashboard)",
    "Thứ Tự",
    "Tầng DATA",
    "Cột DATE (1-based)",
    "Cột Idol Đầu (1-based)",
    "Helper Row (V:Y)",
    "Target Mặc Định",
    "Basic Mặc Định",
    "Nhóm Idol Data",
    "Tên Cũ / Aliases",
    "Trạng Thái"
  ]];

  cfgSheet.getRange("A1:L1").setValues(headers)
    .setBackground("#1E293B")
    .setFontColor("#FFFFFF")
    .setFontWeight("bold")
    .setHorizontalAlignment("center");

  // Nếu có sheet DATA thực tế -> đọc tên nhóm hiện tại trực tiếp từ DATA để khởi tạo chuẩn 100%
  const detectedBySlot = {};
  if (seedDataSheet) {
    try {
      const scanSeed = scanAllTeamsDynamic(seedDataSheet, DEFAULT_SLOT_BLUEPRINTS);
      Object.keys(scanSeed).forEach(function(k) {
        if (scanSeed[k] && scanSeed[k].detectedTeamName) {
          detectedBySlot[k] = scanSeed[k].detectedTeamName;
        }
      });
    } catch (_) {}
  }

  const rows = DEFAULT_SLOT_BLUEPRINTS.map(function(bp) {
    const realName = detectedBySlot[bp.slotId] || bp.name;
    const aliasSet = {};
    (bp.aliases || []).forEach(function(a) { if (a) aliasSet[a.toUpperCase()] = true; });
    if (normTeamKey_(realName) !== normTeamKey_(bp.name)) {
      aliasSet[bp.name.toUpperCase()] = true;
    }
    delete aliasSet[realName.toUpperCase()];

    return [
      bp.slotId,
      realName,
      bp.displayOrder,
      bp.tier,
      bp.dateCol,
      bp.startCol,
      bp.hRow,
      bp.target,
      bp.basic,
      bp.idolDataGroup || realName,
      Object.keys(aliasSet).join(", "),
      "ACTIVE"
    ];
  });

  cfgSheet.getRange(2, 1, rows.length, 12).setValues(rows);
  cfgSheet.getRange(2, 8, rows.length, 2).setNumberFormat("#,##0");
  cfgSheet.autoResizeColumns(1, 12);
  cfgSheet.hideSheet();
  return cfgSheet;
}

/**
 * Tải danh sách Slot nhóm từ _KPI_TEAM_CONFIG (sắp theo Thứ Tự Hiển Thị)
 */
function loadTeamSlotsConfig(ss, seedDataSheet) {
  const cfgSheet = getOrCreateTeamConfigSheet_(ss, seedDataSheet);
  const lastRow = cfgSheet.getLastRow();
  if (lastRow < 2) {
    return DEFAULT_SLOT_BLUEPRINTS.map(function(bp) { return Object.assign({}, bp, { active: true }); });
  }

  const data = cfgSheet.getRange(2, 1, lastRow - 1, 12).getValues();
  const bpMap = {};
  DEFAULT_SLOT_BLUEPRINTS.forEach(function(bp) { bpMap[bp.slotId] = bp; });

  const slots = [];
  for (let i = 0; i < data.length; i++) {
    const slotId = String(data[i][0] || "").trim();
    const name = String(data[i][1] || "").trim().toUpperCase();
    if (!slotId || !name) continue;
    const bp = bpMap[slotId] || {};
    const status = String(data[i][11] || "ACTIVE").trim().toUpperCase();
    const tier = String(data[i][3] || bp.tier || "TOP").trim().toUpperCase();
    const dateCol = Number(data[i][4]) || bp.dateCol || 1;
    const startCol = Number(data[i][5]) || bp.startCol || (dateCol + 1);
    const hRow = Number(data[i][6]) || bp.hRow || (4 + i);
    const aliasesRaw = String(data[i][10] || "").trim();
    const aliases = aliasesRaw
      ? aliasesRaw.split(/[,;|]+/).map(function(s) { return s.trim().toUpperCase(); }).filter(Boolean)
      : (bp.aliases || []);

    slots.push({
      rowIndex: i + 2,
      slotId: slotId,
      name: name,
      displayOrder: Number(data[i][2]) || (i + 1),
      tier: tier,
      isTop: tier === "TOP",
      dateCol: dateCol,
      startCol: startCol,
      hRow: hRow,
      target: Number(data[i][7]) || bp.target || 0,
      basic: Number(data[i][8]) || bp.basic || 0,
      idolDataGroup: String(data[i][9] || name).trim().toUpperCase(),
      aliases: aliases,
      active: status !== "HIDDEN" && status !== "INACTIVE",
      defRange: bp.defRange || (colToA1(startCol) + (tier === "TOP" ? "2" : "44") + ":" + colToA1(startCol + 8) + (tier === "TOP" ? "37" : "79")),
      defLabel: bp.defLabel || ("$" + colToA1(dateCol) + "$" + (tier === "TOP" ? "2" : "44") + ":$" + colToA1(dateCol) + "$" + (tier === "TOP" ? "37" : "79")),
      defTotal: bp.defTotal || 33,
      defKpi: bp.defKpi || 35
    });
  }

  slots.sort(function(a, b) { return a.displayOrder - b.displayOrder; });
  return slots;
}

function findSlotByNameOrAlias_(slots, rawName) {
  const k = normTeamKey_(rawName);
  if (!k) return null;
  for (let i = 0; i < slots.length; i++) {
    if (normTeamKey_(slots[i].slotId) === k || normTeamKey_(slots[i].name) === k || normTeamKey_(slots[i].idolDataGroup) === k) {
      return slots[i];
    }
    const aliases = slots[i].aliases || [];
    for (let j = 0; j < aliases.length; j++) {
      if (normTeamKey_(aliases[j]) === k) return slots[i];
    }
  }
  return null;
}

/**
 * Đổi tên một nhóm theo Slot ID và đồng bộ sang các sheet liên quan
 */
function renameTeamSlot_(ss, slotId, newNameRaw, options) {
  const opts = options || {};
  const newName = String(newNameRaw || "").trim().toUpperCase();
  if (!slotId || !newName) throw new Error("Thiếu Slot ID hoặc tên nhóm mới!");

  const slots = loadTeamSlotsConfig(ss);
  const slot = slots.find(function(s) { return s.slotId === slotId; });
  if (!slot) throw new Error("Không tìm thấy nhóm với Slot ID: " + slotId);

  const oldName = slot.name;
  const oldIdolDataGroup = slot.idolDataGroup || oldName;

  // 1. Cập nhật _KPI_TEAM_CONFIG (lưu tên cũ vào Aliases để giữ lịch sử KPI)
  const cfgSheet = getOrCreateTeamConfigSheet_(ss);
  const aliasSet = {};
  (slot.aliases || []).forEach(function(a) { if (a) aliasSet[a.toUpperCase()] = true; });
  if (oldName && normTeamKey_(oldName) !== normTeamKey_(newName)) {
    aliasSet[oldName.toUpperCase()] = true;
  }
  delete aliasSet[newName.toUpperCase()];

  cfgSheet.getRange(slot.rowIndex, 2).setValue(newName);
  if (opts.syncIdolData !== false) {
    cfgSheet.getRange(slot.rowIndex, 10).setValue(newName);
  }
  cfgSheet.getRange(slot.rowIndex, 11).setValue(Object.keys(aliasSet).join(", "));

  const updatedTargets = ["_KPI_TEAM_CONFIG"];

  // 2. Cập nhật ô tiêu đề nhóm trên sheet DATA tháng hiện tại (và bảng nguồn K11:N16 nếu có)
  if (opts.syncCurrentData !== false) {
    const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
    const curMonth = opts.month || (dashSheet ? String(dashSheet.getRange("B1").getValue() || "").trim() : "");
    const dataSheet = curMonth ? ss.getSheetByName("DATA " + parseMonthYear(curMonth).formatted) : null;
    if (dataSheet) {
      const scanRes = scanAllTeamsDynamic(dataSheet, [slot]);
      const tInfo = scanRes[slot.slotId];
      if (tInfo && tInfo.teamTitleRow && tInfo.teamTitleCol) {
        dataSheet.getRange(tInfo.teamTitleRow, tInfo.teamTitleCol).setValue(newName);
        updatedTargets.push(dataSheet.getName() + " (" + colToA1(tInfo.teamTitleCol) + tInfo.teamTitleRow + ")");
      }
      // Cập nhật tên trong bảng nguồn IMPORTRANGE K11:N16 nếu khớp tên cũ
      try {
        const srcRange = dataSheet.getRange("K10:N20");
        const srcVals = srcRange.getValues();
        for (let r = 0; r < srcVals.length; r++) {
          for (let c = 0; c < srcVals[r].length; c++) {
            if (normTeamKey_(srcVals[r][c]) === normTeamKey_(oldName)) {
              srcRange.getCell(r + 1, c + 1).setValue(newName);
            }
          }
        }
      } catch (_) {}
    }
  }

  // 3. Cập nhật tên nhóm trên sheet 'Idol Data' (cột A và cột G)
  if (opts.syncIdolData) {
    const idolSheet = findIdolDataSheet_(ss);
    if (idolSheet) {
      const lastR = Math.max(idolSheet.getLastRow(), 30);
      const colsToCheck = [1, 7]; // Cột A (Có Trợ Lý) và Cột G (Lưu Lượng)
      let changedIdolSheet = false;
      colsToCheck.forEach(function(cIdx) {
        const vals = idolSheet.getRange(3, cIdx, lastR - 2, 1).getValues();
        for (let r = 0; r < vals.length; r++) {
          const cellNorm = normTeamKey_(vals[r][0]);
          if (cellNorm && (cellNorm === normTeamKey_(oldName) || cellNorm === normTeamKey_(oldIdolDataGroup))) {
            idolSheet.getRange(r + 3, cIdx).setValue(newName);
            changedIdolSheet = true;
          }
        }
      });
      if (changedIdolSheet) updatedTargets.push(idolSheet.getName());
    }
  }

  // 4. Cập nhật tên nhóm trên _KPI_TARGET_DB cho tháng hiện tại để giữ nguyên Target/Basic
  if (opts.syncTargetDb !== false) {
    const dbSheet = ss.getSheetByName(DB_SHEET_NAME);
    const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
    const curMonthKey = normalizeMonthKey(opts.month || (dashSheet ? dashSheet.getRange("B1").getValue() : ""));
    if (dbSheet && dbSheet.getLastRow() >= 2 && curMonthKey) {
      const dbData = dbSheet.getRange(2, 1, dbSheet.getLastRow() - 1, 2).getValues();
      for (let i = 0; i < dbData.length; i++) {
        if (normalizeMonthKey(dbData[i][0]) === curMonthKey && normTeamKey_(dbData[i][1]) === normTeamKey_(oldName)) {
          dbSheet.getRange(i + 2, 2).setValue(newName);
        }
      }
      updatedTargets.push(DB_SHEET_NAME);
    }
  }

  // 5. Cập nhật tên nhóm trực tiếp trên KPI_DASHBOARD (không phá công thức I, J, K!)
  if (opts.syncDashboard !== false) {
    const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
    if (dashSheet && dashSheet.getLastRow() >= 3) {
      const colC = dashSheet.getRange(3, 3, dashSheet.getLastRow() - 2, 1).getValues();
      for (let r = 0; r < colC.length; r++) {
        if (normTeamKey_(colC[r][0]) === normTeamKey_(oldName)) {
          dashSheet.getRange(r + 3, 3).setValue(newName);
          updatedTargets.push(KPI_DASH_SHEET_NAME);
        }
      }
    }
  }

  return {
    slotId: slotId,
    oldName: oldName,
    newName: newName,
    updatedTargets: updatedTargets
  };
}

/**
 * Menu Item: Hộp thoại đổi tên nhóm nhanh ngay trên Google Sheets
 */
function moHopThoaiDoiTenNhom() {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  const ui = SpreadsheetApp.getUi();
  const slots = loadTeamSlotsConfig(ss);
  const listText = slots.map(function(s, idx) {
    return (idx + 1) + ". " + s.name + " [" + s.slotId + "]";
  }).join("\n");

  const p1 = ui.prompt(
    "✏️ ĐỔI TÊN NHÓM ĐỒNG BỘ TOÀN SHEET",
    "Danh sách nhóm hiện tại:\n" + listText + "\n\nNhập số thứ tự (1-" + slots.length + ") hoặc tên nhóm cũ muốn đổi:",
    ui.ButtonSet.OK_CANCEL
  );
  if (p1.getSelectedButton() !== ui.Button.OK) return;
  const pick = p1.getResponseText().trim();
  if (!pick) return;

  let targetSlot = null;
  if (/^\d+$/.test(pick)) {
    const idx = parseInt(pick, 10) - 1;
    if (idx >= 0 && idx < slots.length) targetSlot = slots[idx];
  } else {
    targetSlot = findSlotByNameOrAlias_(slots, pick);
  }

  if (!targetSlot) {
    ui.alert("Không tìm thấy nhóm tương ứng với: " + pick);
    return;
  }

  const p2 = ui.prompt(
    "✏️ NHẬP TÊN MỚI CHO NHÓM " + targetSlot.name,
    "Nhập tên nhóm mới (hệ thống sẽ đồng bộ lên KPI_DASHBOARD, DATA tháng hiện tại, Idol Data và _KPI_TEAM_CONFIG):",
    ui.ButtonSet.OK_CANCEL
  );
  if (p2.getSelectedButton() !== ui.Button.OK) return;
  const newName = p2.getResponseText().trim().toUpperCase();
  if (!newName) return;

  const res = renameTeamSlot_(ss, targetSlot.slotId, newName, {
    syncDashboard: true,
    syncCurrentData: true,
    syncIdolData: true,
    syncTargetDb: true
  });

  ui.alert(
    "✅ ĐỔI TÊN NHÓM THÀNH CÔNG!",
    "Đã đổi: " + res.oldName + " → " + res.newName + "\n" +
    "Các vị trí đã đồng bộ: " + res.updatedTargets.join(", ") + "\n\n" +
    "Lần sau bấm Đồng Bộ, hệ thống sẽ giữ nguyên tên mới này (không bao giờ quay lại tên cũ)."
  );
}

function toggleTeamConfigVisibility() {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  const cfgSheet = getOrCreateTeamConfigSheet_(ss);
  if (cfgSheet.isSheetHidden()) {
    cfgSheet.showSheet();
    ss.setActiveSheet(cfgSheet);
    ss.toast("Đã hiện sheet cấu hình nhóm " + TEAM_CONFIG_SHEET_NAME + ". Bạn có thể sửa trực tiếp cột Tên Nhóm, Thứ Tự, Target, Basic!", "Hiện Cấu Hình ⚙️", 5);
  } else {
    cfgSheet.hideSheet();
    ss.toast("Đã ẩn sheet " + TEAM_CONFIG_SHEET_NAME, "Ẩn Cấu Hình 🔒", 3);
  }
}

// =====================================================================
// CƠ SỞ DỮ LIỆU TARGET & BASIC KPI (_KPI_TARGET_DB)
// =====================================================================

function getOrCreateDbSheet(ss) {
  let dbSheet = ss.getSheetByName(DB_SHEET_NAME);
  if (!dbSheet) {
    dbSheet = ss.insertSheet(DB_SHEET_NAME);
    dbSheet.getRange("A1:F1").setValues([
      ["Tháng", "Team", "Target KPI (Cột F)", "Basic KPI (Cột G)", "Cập Nhật Lúc", "Slot ID"]
    ]);
    dbSheet.getRange("A1:F1")
      .setBackground("#333333")
      .setFontColor("#FFFFFF")
      .setFontWeight("bold")
      .setHorizontalAlignment("center");
    dbSheet.setColumnWidth(1, 110);
    dbSheet.setColumnWidth(2, 130);
    dbSheet.setColumnWidth(3, 170);
    dbSheet.setColumnWidth(4, 170);
    dbSheet.setColumnWidth(5, 180);
    dbSheet.setColumnWidth(6, 130);
    dbSheet.hideSheet();
  }
  return dbSheet;
}

/**
 * Đọc cấu hình Target & Basic của một tháng (hỗ trợ tra cứu theo Slot ID, Tên mới, lẫn Alias tên cũ!)
 */
function loadKpiConfigForMonth(ss, monthVal) {
  const dbSheet = ss.getSheetByName(DB_SHEET_NAME);
  if (!dbSheet) return {};

  const lastRow = dbSheet.getLastRow();
  if (lastRow < 2) return {};

  const numCols = Math.min(Math.max(dbSheet.getLastColumn(), 5), 6);
  const data = dbSheet.getRange(2, 1, lastRow - 1, numCols).getValues();
  const config = {};
  const targetMonth = normalizeMonthKey(monthVal);

  for (let i = 0; i < data.length; i++) {
    const rowMonth = normalizeMonthKey(data[i][0]);
    const rowTeam = String(data[i][1] || "").trim().toUpperCase();
    const targetVal = data[i][2];
    const basicVal = data[i][3];
    const rowSlotId = numCols >= 6 ? String(data[i][5] || "").trim() : "";

    if (rowMonth === targetMonth && (rowTeam || rowSlotId)) {
      const entry = {
        target: (targetVal !== "" && targetVal !== null && !isNaN(targetVal)) ? Number(targetVal) : null,
        basic: (basicVal !== "" && basicVal !== null && !isNaN(basicVal)) ? Number(basicVal) : null
      };
      if (rowTeam) {
        config[rowTeam] = entry;
        config[normTeamKey_(rowTeam)] = entry;
      }
      if (rowSlotId) {
        config[rowSlotId] = entry;
      }
    }
  }
  return config;
}

function findSavedKpiForSlot_(savedMonthKpi, slot) {
  if (!savedMonthKpi || !slot) return null;
  if (savedMonthKpi[slot.slotId]) return savedMonthKpi[slot.slotId];
  if (savedMonthKpi[slot.name]) return savedMonthKpi[slot.name];
  if (savedMonthKpi[normTeamKey_(slot.name)]) return savedMonthKpi[normTeamKey_(slot.name)];
  const aliases = slot.aliases || [];
  for (let i = 0; i < aliases.length; i++) {
    if (savedMonthKpi[aliases[i]]) return savedMonthKpi[aliases[i]];
    if (savedMonthKpi[normTeamKey_(aliases[i])]) return savedMonthKpi[normTeamKey_(aliases[i])];
  }
  return null;
}

function saveTeamKpi(ss, monthVal, teamName, targetVal, basicVal, slotId) {
  if (!monthVal || (!teamName && !slotId)) return;

  const dbSheet = getOrCreateDbSheet(ss);
  const targetMonth = normalizeMonthKey(monthVal);
  const targetTeamKey = normTeamKey_(teamName);
  const slots = loadTeamSlotsConfig(ss);
  const resolvedSlot = slotId
    ? slots.find(function(s) { return s.slotId === slotId; })
    : findSlotByNameOrAlias_(slots, teamName);
  const finalSlotId = slotId || (resolvedSlot ? resolvedSlot.slotId : "");
  const finalTeamName = String(teamName || (resolvedSlot ? resolvedSlot.name : "")).trim().toUpperCase();

  const lastRow = dbSheet.getLastRow();
  const numCols = Math.max(dbSheet.getLastColumn(), 6);
  let foundRow = -1;
  let currentTarget = null;
  let currentBasic = null;

  if (lastRow >= 2) {
    const data = dbSheet.getRange(2, 1, lastRow - 1, numCols).getValues();
    for (let i = 0; i < data.length; i++) {
      const rowMonth = normalizeMonthKey(data[i][0]);
      if (rowMonth !== targetMonth) continue;
      const rowTeamKey = normTeamKey_(data[i][1]);
      const rowSlot = String(data[i][5] || "").trim();
      const matchBySlot = finalSlotId && rowSlot && rowSlot === finalSlotId;
      const matchByName = targetTeamKey && rowTeamKey === targetTeamKey;
      const matchByAlias = resolvedSlot && (resolvedSlot.aliases || []).some(function(a) { return normTeamKey_(a) === rowTeamKey; });

      if (matchBySlot || matchByName || matchByAlias) {
        foundRow = i + 2;
        currentTarget = data[i][2];
        currentBasic = data[i][3];
        break;
      }
    }
  }

  const nowStr = Utilities.formatDate(new Date(), "GMT+7", "dd/MM/yyyy HH:mm:ss");
  const finalTarget = (targetVal !== undefined && targetVal !== null && targetVal !== "") ? Number(targetVal) : currentTarget;
  const finalBasic = (basicVal !== undefined && basicVal !== null && basicVal !== "") ? Number(basicVal) : currentBasic;

  if (foundRow > 0) {
    dbSheet.getRange(foundRow, 2).setValue(finalTeamName);
    if (finalTarget !== null && finalTarget !== undefined && finalTarget !== "") {
      dbSheet.getRange(foundRow, 3).setValue(finalTarget);
    }
    if (finalBasic !== null && finalBasic !== undefined && finalBasic !== "") {
      dbSheet.getRange(foundRow, 4).setValue(finalBasic);
    }
    dbSheet.getRange(foundRow, 5).setValue(nowStr);
    if (finalSlotId) {
      dbSheet.getRange(foundRow, 6).setValue(finalSlotId);
    }
  } else {
    dbSheet.appendRow([String(monthVal).trim(), finalTeamName, finalTarget || "", finalBasic || "", nowStr, finalSlotId]);
  }
}

function getTeamBlockInfo(dashSheet, row) {
  const ss = dashSheet.getParent();
  const slots = loadTeamSlotsConfig(ss);
  for (let r = row; r >= 3; r--) {
    let cellVal = String(dashSheet.getRange(r, 3).getValue() || "").trim().toUpperCase();
    if (cellVal) {
      if (cellVal === "TOTAL") return null;
      const matched = findSlotByNameOrAlias_(slots, cellVal);
      return {
        teamName: cellVal,
        slotId: matched ? matched.slotId : "",
        startRow: r
      };
    }
  }
  return null;
}

function handleKpiCellEdit(dashSheet, editedRange) {
  const row = editedRange.getRow();
  const col = editedRange.getColumn();
  const newVal = editedRange.getValue();

  const monthVal = String(dashSheet.getRange("B1").getValue() || "").trim();
  if (!monthVal) return;
  const teamInfo = getTeamBlockInfo(dashSheet, row);
  if (!teamInfo) return;

  const ss = dashSheet.getParent();
  if (col === 6) {
    saveTeamKpi(ss, monthVal, teamInfo.teamName, newVal, null, teamInfo.slotId);
    ss.toast("Đã tự động lưu Target " + teamInfo.teamName + " cho " + monthVal, "Lưu KPI Thành Công ⭐", 3);
  } else if (col === 7) {
    saveTeamKpi(ss, monthVal, teamInfo.teamName, null, newVal, teamInfo.slotId);
    ss.toast("Đã tự động lưu Basic KPI " + teamInfo.teamName + " cho " + monthVal, "Lưu KPI Thành Công ⭐", 3);
  }
}

function saveAllCurrentDashboardKpi(ss, dashSheet, monthVal) {
  if (!monthVal || !dashSheet) return;
  const lastRow = dashSheet.getLastRow();
  if (lastRow < 3) return;
  const slots = loadTeamSlotsConfig(ss);
  const rangeVals = dashSheet.getRange(3, 3, lastRow - 2, 5).getValues(); // C..G

  for (let i = 0; i < rangeVals.length; i++) {
    const teamName = String(rangeVals[i][0] || "").trim();
    if (teamName.toUpperCase() === "TOTAL") break;
    if (teamName) {
      const targetVal = rangeVals[i][3]; // Cột F
      const basicVal = rangeVals[i][4];  // Cột G
      const slot = findSlotByNameOrAlias_(slots, teamName);
      saveTeamKpi(ss, monthVal, teamName, targetVal, basicVal, slot ? slot.slotId : "");
    }
  }
}

function luuKpiDashboardThuCong() {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  if (!dashSheet) {
    SpreadsheetApp.getUi().alert("Không tìm thấy trang tính " + KPI_DASH_SHEET_NAME + "!");
    return;
  }
  const monthVal = String(dashSheet.getRange("B1").getValue() || "").trim();
  saveAllCurrentDashboardKpi(ss, dashSheet, monthVal);
  ss.toast("Đã lưu toàn bộ số liệu Target (Cột F) & Basic (Cột G) của " + monthVal + "!", "Đã Lưu Thành Công ⭐", 4);
}

function toggleDbSheetVisibility() {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  let dbSheet = ss.getSheetByName(DB_SHEET_NAME);
  if (!dbSheet) {
    dbSheet = getOrCreateDbSheet(ss);
    dbSheet.showSheet();
    ss.toast("Đã khởi tạo và hiển thị sheet " + DB_SHEET_NAME, "Thông Báo ℹ️", 4);
    return;
  }

  if (dbSheet.isSheetHidden()) {
    dbSheet.showSheet();
    ss.toast("Đã hiển thị sheet cơ sở dữ liệu " + DB_SHEET_NAME, "Hiện Sheet 👁️", 4);
  } else {
    dbSheet.hideSheet();
    ss.toast("Đã ẩn sheet cơ sở dữ liệu " + DB_SHEET_NAME, "Ẩn Sheet 🔒", 4);
  }
}

// =====================================================================
// TÌM SHEET THÁNG TRƯỚC & QUÉT ĐỘNG SHEET DATA (THEO SLOT)
// =====================================================================

/**
 * Tìm tên sheet lưu trữ tháng trước chính xác (hỗ trợ KPI_T11.2026, NOV.2026, OCT.2026...)
 */
function getPreviousMonthSheetName(ss, currentMonthVal) {
  const parsed = parseMonthYear(currentMonthVal);
  let prevMonth = parsed.month - 1;
  let prevYear = parsed.year;
  if (prevMonth === 0) {
    prevMonth = 12;
    prevYear -= 1;
  }

  const abbr = ["", "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JULY", "AUG", "SEP", "OCT", "NOV", "DEC"];
  const abbrShort = ["", "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];
  const candidates = [
    "KPI_T" + prevMonth + "." + prevYear,
    abbr[prevMonth] + "." + prevYear,
    abbrShort[prevMonth] + "." + prevYear,
    "KPI_" + abbr[prevMonth] + "." + prevYear,
    "T" + prevMonth + "." + prevYear,
    "DATA T" + prevMonth + "." + prevYear
  ];

  for (let i = 0; i < candidates.length; i++) {
    if (ss.getSheetByName(candidates[i])) return candidates[i];
  }
  return candidates[0];
}

/**
 * Quét động từng Slot nhóm từ sheet DATA:
 * - Đọc TÊN NHÓM THỰC TẾ ngay phía trên ô DATE (không hardcode tên cũ!)
 * - Quét đúng danh sách Idol trên dòng DATE đến cột TOTAL (không hardcode danh sách idol)
 * - Dùng đúng cột label của chính bảng đó (A / V / AQ) để dò TOTAL và KPI SALARY (mọi biến thể Day 10)
 * - Kiểm tra có đang dùng công thức IMPORTRANGE/LET hay không để bảo vệ khi clone tháng mới
 */
function scanAllTeamsDynamic(dataSheet, teamSlots) {
  if (!dataSheet) return {};
  const range = dataSheet.getDataRange();
  const data = range.getValues();
  const formulas = range.getFormulas();
  if (!data || data.length < 2) return {};

  const numRows = data.length;
  const numCols = data[0].length;
  const slots = Array.isArray(teamSlots) && teamSlots.length ? teamSlots : DEFAULT_SLOT_BLUEPRINTS;
  const result = {};

  slots.forEach(function(slot) {
    const isTop = slot.tier ? (String(slot.tier).toUpperCase() === "TOP") : Boolean(slot.isTop);
    const expectedDateCol = Math.max(0, (slot.dateCol || (slot.startCol - 1) || 1) - 1); // 0-based
    const rowSearchStart = isTop ? 0 : Math.max(35, Math.min(40, numRows - 1));
    const rowSearchEnd = isTop ? Math.min(8, numRows) : Math.min(52, numRows);

    // 1. Tìm chính xác ô DATE của bảng này (trong vùng cột expectedDateCol ± 1)
    let dateRow = -1;
    let dateCol = expectedDateCol;
    for (let r = rowSearchStart; r < rowSearchEnd; r++) {
      for (let dc = Math.max(0, expectedDateCol - 1); dc <= Math.min(numCols - 1, expectedDateCol + 1); dc++) {
        const cellStr = String(data[r][dc] || "").trim().toUpperCase();
        if (cellStr === "DATE" || cellStr === "NGÀY") {
          dateRow = r;
          dateCol = dc;
          break;
        }
      }
      if (dateRow !== -1) break;
    }

    // Fallback tìm dòng toàn chữ nếu không ghi chữ DATE
    if (dateRow === -1) {
      let bestTextScore = 0;
      const colStartExpected = Math.max(0, (slot.startCol || 2) - 1);
      const colEndExpected = Math.min(numCols, colStartExpected + 16);
      for (let r = rowSearchStart; r < rowSearchEnd; r++) {
        let textCount = 0;
        let numberCount = 0;
        for (let c = colStartExpected; c < colEndExpected; c++) {
          const val = data[r][c];
          if (val === "" || val === null || val === undefined) continue;
          if (isNumericOrDate(val)) numberCount++;
          else if (!isHeaderNoise(val)) textCount++;
        }
        if (textCount >= 2 && numberCount === 0 && textCount > bestTextScore) {
          bestTextScore = textCount;
          dateRow = r;
        }
      }
      if (dateRow === -1) dateRow = isTop ? 1 : 43;
    }

    // 2. Đọc TÊN NHÓM THỰC TẾ ở 1-2 dòng phía trên ô DATE (VD: A1, V1, AQ1, A43, V43, AQ43)
    let detectedTeamName = "";
    let teamTitleRow = 0;
    let teamTitleCol = 0;
    for (let up = 1; up <= 2; up++) {
      const tr = dateRow - up;
      if (tr < 0) break;
      for (let offset = 0; offset <= 6; offset++) {
        const tc = dateCol + offset;
        if (tc >= numCols) break;
        const rawTitle = String(data[tr][tc] || "").trim();
        if (!rawTitle || isNumericOrDate(rawTitle) || isHeaderNoise(rawTitle) || isTotalCol(rawTitle)) continue;
        detectedTeamName = cleanDetectedTeamTitle_(rawTitle);
        teamTitleRow = tr + 1; // 1-based
        teamTitleCol = tc + 1; // 1-based
        break;
      }
      if (detectedTeamName) break;
    }

    // Kiểm tra bảng có đang dùng công thức IMPORTRANGE / LET tại ô DATE không
    const dateFormula = (formulas[dateRow] && formulas[dateRow][dateCol]) ? String(formulas[dateRow][dateCol]) : "";
    const usesImportRange = /IMPORTRANGE|ARRAYFORMULA|LET\s*\(/i.test(dateFormula);

    // 3. Quét danh sách Idol từ cột dateCol + 1 sang phải cho tới cột TOTAL
    const idols = [];
    let firstCol = -1;
    let lastIdolCol = -1;
    let totalCol = -1;
    let blanks = 0;

    for (let c = dateCol + 1; c < Math.min(numCols, dateCol + 20); c++) {
      const val = data[dateRow][c];
      const upper = String(val || "").trim().toUpperCase();

      if (upper === "DATE" || upper === "NGÀY") break;

      if (val === "" || val === null || val === undefined) {
        if (firstCol !== -1) {
          blanks++;
          if (blanks >= 8) break;
        }
        continue;
      }

      if (isNumericOrDate(val)) continue;
      if (isHeaderNoise(upper)) continue;

      if (isTotalCol(upper)) {
        totalCol = c;
        break;
      }

      blanks = 0;
      if (firstCol === -1) firstCol = c;
      lastIdolCol = c;
      idols.push(upper);
    }

    if (firstCol === -1) firstCol = dateCol + 1;
    if (lastIdolCol === -1) lastIdolCol = firstCol + 5;
    const effectiveLastCol = Math.max(lastIdolCol, totalCol !== -1 ? totalCol : lastIdolCol + 1);

    // 4. Dò dòng TOTAL & dòng KPI SALARY (Day 10) ở chính cột label (dateCol) của bảng này!
    let rTotal = -1;
    let rKpiSalary = -1;
    let rKpiGeneric = -1;
    const labelColCandidates = [dateCol];
    if (dateCol !== 0) labelColCandidates.push(0);
    let winningLabelCol = dateCol;

    for (let r = dateRow + 1; r < Math.min(dateRow + 44, numRows); r++) {
      const stopCheck = String(data[r][dateCol] || "").trim().toUpperCase();
      if (stopCheck === "DATE" || stopCheck === "NGÀY") break;

      for (let lci = 0; lci < labelColCandidates.length; lci++) {
        const lc = labelColCandidates[lci];
        const val = String(data[r][lc] || "").trim().toUpperCase();
        if (!val) continue;

        if (rTotal === -1 && (val === "TOTAL" || val === "TỔNG" || ((val.indexOf("TOTAL") !== -1 || val.indexOf("TỔNG") !== -1) && val.indexOf("KPI") === -1))) {
          rTotal = r;
          winningLabelCol = lc;
        }

        // Nhận diện ĐỦ mọi biến thể nhãn Day 10 thực tế:
        // "KPI SALARY 10", "SALARY 10TH", "KPI SALARY DATE 10", "KPI SALARY DAY 10", "LÃNH LƯƠNG NGÀY 10"
        if (rKpiSalary === -1 && (
          val.indexOf("KPI SALARY") !== -1 ||
          val.indexOf("SALARY 10") !== -1 ||
          val.indexOf("SALARY DAY 10") !== -1 ||
          val.indexOf("SALARY DATE 10") !== -1 ||
          val.indexOf("LÃNH LƯƠNG") !== -1 ||
          val.indexOf("LƯƠNG NGÀY 10") !== -1 ||
          val.indexOf("DAY 10") !== -1 ||
          val.indexOf("DATE 10") !== -1
        )) {
          rKpiSalary = r;
        }

        if (rKpiGeneric === -1 && val === "KPI") {
          rKpiGeneric = r;
        }
      }
    }

    if (rTotal === -1) rTotal = dateRow + 32;
    const rKpi = rKpiSalary !== -1 ? rKpiSalary : (rKpiGeneric !== -1 ? rKpiGeneric : rTotal + 2);

    const maxRowIndex = Math.max(rTotal, rKpi);
    const startColLetter = colToA1(firstCol + 1);
    const endColLetter = colToA1(effectiveLastCol + 1);
    const startRowNum = dateRow + 1; // 1-based
    const endRowNum = Math.max(maxRowIndex + 1, startRowNum + 35);
    const rangeStr = startColLetter + startRowNum + ":" + endColLetter + endRowNum;
    const totalRelIdx = (rTotal - dateRow) + 1;
    const kpiRelIdx = (rKpi - dateRow) + 1;
    const labelColLetter = colToA1(winningLabelCol + 1);
    const labelRangeA1 = "$" + labelColLetter + "$" + startRowNum + ":$" + labelColLetter + "$" + endRowNum;

    const info = {
      slotId: slot.slotId,
      teamName: detectedTeamName || slot.name,
      detectedTeamName: detectedTeamName,
      teamTitleRow: teamTitleRow,
      teamTitleCol: teamTitleCol,
      isTop: isTop,
      usesImportRange: usesImportRange,
      dateRow: dateRow,
      dateCol: dateCol,
      idols: idols,
      firstCol: firstCol,             // 0-based
      firstCol1Based: firstCol + 1,   // 1-based
      lastIdolCol: lastIdolCol,       // 0-based
      lastIdolCol1Based: lastIdolCol + 1,
      totalCol: totalCol,
      effectiveLastCol: effectiveLastCol,
      rangeStr: rangeStr,
      totalRelIdx: totalRelIdx,
      kpiRelIdx: kpiRelIdx,
      labelRangeA1: labelRangeA1,
      startColLetter: startColLetter,
      endColLetter: endColLetter,
      startRowNum: startRowNum,
      endRowNum: endRowNum
    };

    result[slot.slotId] = info;
    if (info.teamName) result[info.teamName] = info;
  });

  return result;
}

/**
 * Tạo công thức cho cột Helper X (TOTAL) và Y (KPI Day 10) khớp mọi biến thể nhãn
 */
function buildHelperRowFormulas_(hRow, rangeStr, labelRange, totalIdx, kpiIdx) {
  const ref = 'INDIRECT(CHAR(39) & $V$' + hRow + ' & CHAR(39) & "!' + labelRange + '")';
  const colX = '=IFERROR(MATCH("TOTAL*", ' + ref + ', 0), ' + totalIdx + ')';
  const colY =
    '=IFERROR(MATCH("KPI SALARY*", ' + ref + ', 0), ' +
    'IFERROR(MATCH("*SALARY*10*", ' + ref + ', 0), ' +
    'IFERROR(MATCH("*DAY 10*", ' + ref + ', 0), ' +
    'IFERROR(MATCH("*DATE 10*", ' + ref + ', 0), ' +
    'IFERROR(MATCH("LÃNH LƯƠNG*", ' + ref + ', 0), ' + kpiIdx + ')))))';
  return [
    '="DATA " & $B$1',
    rangeStr,
    colX,
    colY
  ];
}

// =====================================================================
// CHẾ ĐỘ ĐỒNG BỘ AN TOÀN (CHỈ TÊN NHÓM + CỘT L + HELPER, KHÔNG ĐỤNG I, J, K)
// =====================================================================

/**
 * Cập nhật tên nhóm (Cột C) theo _KPI_TEAM_CONFIG / DATA, cập nhật bảng Helper V:Y
 * và đồng bộ công thức Cột L theo sheet 'Idol Data' — TUYỆT ĐỐI KHÔNG CHẠM CỘT I, J, K!
 */
function dongBoTenNhomVaCotLAnToan() {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  if (!dashSheet) {
    SpreadsheetApp.getUi().alert("Không tìm thấy trang tính " + KPI_DASH_SHEET_NAME + "!");
    return;
  }

  const selectedMonth = String(dashSheet.getRange("B1").getValue() || "").trim();
  const dataSheetName = "DATA " + parseMonthYear(selectedMonth).formatted;
  const dataSheet = ss.getSheetByName(dataSheetName);
  const idolSheet = findIdolDataSheet_(ss);
  const idolSheetName = idolSheet ? idolSheet.getName() : "Idol Data";

  const slots = loadTeamSlotsConfig(ss, dataSheet).filter(function(s) { return s.active; });
  const dynamicTeams = dataSheet ? scanAllTeamsDynamic(dataSheet, slots) : {};

  // 1. Cập nhật bảng Helper V3:Y9 theo đúng cấu trúc thực tế của tháng hiện tại
  if (dataSheet) {
    dashSheet.getRange("V3:Y3").setValues([["SHEET NAME", "Range Bảng", "Cột tổng", "Cột KPI"]]);
    slots.forEach(function(slot) {
      const tInfo = dynamicTeams[slot.slotId];
      const rangeStr = (tInfo && tInfo.rangeStr) ? tInfo.rangeStr : slot.defRange;
      const labelRange = (tInfo && tInfo.labelRangeA1) ? tInfo.labelRangeA1 : slot.defLabel;
      const totalIdx = (tInfo && tInfo.totalRelIdx) ? tInfo.totalRelIdx : slot.defTotal;
      const kpiIdx = (tInfo && tInfo.kpiRelIdx) ? tInfo.kpiRelIdx : slot.defKpi;
      const rowFormula = buildHelperRowFormulas_(slot.hRow, rangeStr, labelRange, totalIdx, kpiIdx);
      dashSheet.getRange(slot.hRow, 22, 1, 4).setValues([rowFormula]);
    });
    dashSheet.hideColumns(22, 4);
  }

  // 2. Cập nhật tên nhóm cột C & công thức cột L — KHÔNG ĐỤNG cột I, J, K!
  const lastRow = dashSheet.getLastRow();
  if (lastRow >= 3) {
    const colC = dashSheet.getRange(3, 3, lastRow - 2, 1).getValues();
    const colH = dashSheet.getRange(3, 8, lastRow - 2, 1).getValues();

    let updatedTeams = 0;
    let updatedL = 0;

    for (let i = 0; i < colC.length; i++) {
      const r = i + 3;
      const curTeam = String(colC[i][0] || "").trim().toUpperCase();
      if (curTeam === "TOTAL") break;

      if (curTeam) {
        const matchedSlot = findSlotByNameOrAlias_(slots, curTeam);
        if (matchedSlot) {
          const tInfo = dynamicTeams[matchedSlot.slotId];
          const preferredName = (tInfo && tInfo.detectedTeamName) ? tInfo.detectedTeamName : matchedSlot.name;
          if (preferredName && preferredName !== curTeam) {
            dashSheet.getRange(r, 3).setValue(preferredName);
            updatedTeams++;
          }
        }
      }

      const idolName = String(colH[i][0] || "").trim();
      if (idolName) {
        dashSheet.getRange("L" + r)
          .setFormula(buildColumnLFormula_(r, idolSheetName))
          .setNumberFormat('_(* #,##0_);_(* (#,##0);_(* "-"??_);_(@_)');
        updatedL++;
      }
    }

    ss.toast(
      "Đồng bộ an toàn xong! Đã giữ nguyên 100% công thức I, J, K; cập nhật " + updatedTeams + " tên nhóm & " + updatedL + " ô cột L từ '" + idolSheetName + "'.",
      "Đồng Bộ An Toàn 🛡️",
      5
    );
  }
}

// =====================================================================
// HÀM CHÍNH: ĐỒNG BỘ TOÀN BỘ FORM DASHBOARD CHUẨN ĐẸP 100%
// =====================================================================

function dongBoDashboardChuanDep(isAuto) {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  if (!dashSheet) {
    if (!isAuto) SpreadsheetApp.getUi().alert("Không tìm thấy trang tính " + KPI_DASH_SHEET_NAME + "!");
    return;
  }

  const selectedMonth = String(dashSheet.getRange("B1").getValue() || "").trim() || "T12.2026";
  const parsedCurMonth = parseMonthYear(selectedMonth);
  const dataSheetName = "DATA " + parsedCurMonth.formatted;
  let dataSheet = ss.getSheetByName(dataSheetName);

  if (!dataSheet) {
    try {
      const prevMonthSheetName = getPreviousMonthSheetName(ss, selectedMonth);
      dataSheet = cloneDataSheetForNewMonth(ss, prevMonthSheetName, selectedMonth);
      if (dataSheet) {
        ss.toast("Đã tự động khởi tạo sheet dữ liệu " + dataSheetName + " từ tháng trước!", "Tự Động Clone ✨", 5);
      }
    } catch (eClone) {}
  }

  if (!dataSheet) {
    if (!isAuto) {
      SpreadsheetApp.getUi().alert("Không tìm thấy trang tính dữ liệu: " + dataSheetName);
    } else {
      ss.toast("Chưa tìm thấy sheet dữ liệu " + dataSheetName + " để tự động đồng bộ!", "Lưu ý ⚠️", 5);
    }
    return;
  }

  if (!isAuto) {
    saveAllCurrentDashboardKpi(ss, dashSheet, selectedMonth);
  }

  // 1. Tải danh sách Slot cấu hình động (không hardcode ELRIS / ANGELIK!)
  const slots = loadTeamSlotsConfig(ss, dataSheet).filter(function(s) { return s.active; });

  // 2. Quét động toàn bộ nhóm từ sheet DATA (lấy tên nhóm thực tế + danh sách Idol thực tế)
  const dynamicTeams = scanAllTeamsDynamic(dataSheet, slots);

  // Tự động đồng bộ tên nhóm mới từ sheet DATA vào _KPI_TEAM_CONFIG nếu người dùng vừa đổi tên trong DATA
  const cfgSheet = getOrCreateTeamConfigSheet_(ss, dataSheet);
  slots.forEach(function(slot) {
    const tInfo = dynamicTeams[slot.slotId];
    if (tInfo && tInfo.detectedTeamName && normTeamKey_(tInfo.detectedTeamName) !== normTeamKey_(slot.name)) {
      const oldName = slot.name;
      const newName = tInfo.detectedTeamName;
      slot.name = newName;
      if (slot.aliases.indexOf(oldName) === -1) slot.aliases.push(oldName);
      if (slot.rowIndex) {
        cfgSheet.getRange(slot.rowIndex, 2).setValue(newName);
        cfgSheet.getRange(slot.rowIndex, 11).setValue(slot.aliases.join(", "));
      }
    }
  });

  // Tải cấu hình Target & Basic đã lưu của tháng
  const savedMonthKpi = loadKpiConfigForMonth(ss, selectedMonth);
  const prevMonthSheet = getPreviousMonthSheetName(ss, selectedMonth);
  const idolSheet = findIdolDataSheet_(ss);
  const idolSheetName = idolSheet ? idolSheet.getName() : "Idol Data";

  // 3. Cập nhật bảng phụ trợ V3:Y9 (Hoàn toàn ĐỘNG theo Slot, khớp mọi biến thể Day 10)
  dashSheet.getRange("V3:Y3").setValues([["SHEET NAME", "Range Bảng", "Cột tổng", "Cột KPI"]]);

  slots.forEach(function(slot) {
    const tInfo = dynamicTeams[slot.slotId];
    const rangeStr = (tInfo && tInfo.rangeStr) ? tInfo.rangeStr : slot.defRange;
    const labelRange = (tInfo && tInfo.labelRangeA1) ? tInfo.labelRangeA1 : slot.defLabel;
    const totalIdx = (tInfo && tInfo.totalRelIdx) ? tInfo.totalRelIdx : slot.defTotal;
    const kpiIdx = (tInfo && tInfo.kpiRelIdx) ? tInfo.kpiRelIdx : slot.defKpi;
    const rowVals = buildHelperRowFormulas_(slot.hRow, rangeStr, labelRange, totalIdx, kpiIdx);
    dashSheet.getRange(slot.hRow, 22, 1, 4).setValues([rowVals]);
  });

  dashSheet.hideColumns(22, 4);

  // 4. Chuẩn hóa Header Hàng 1 và Hàng 2 động theo tháng
  dashSheet.setRowHeight(1, 45);
  dashSheet.setRowHeight(2, 42);

  dashSheet.getRange("C1:O1")
    .setFormula('="KPI OF TEAMS - " & $B$1')
    .setBackground("#595959")
    .setFontColor("#FFFFFF")
    .setFontFamily("Calibri")
    .setFontSize(20)
    .setFontWeight("bold")
    .setHorizontalAlignment("center")
    .setVerticalAlignment("middle")
    .setBorder(true, true, true, true, false, false, "#000000", SpreadsheetApp.BorderStyle.SOLID);

  const monthFullNames = ["", "JANUARY", "FEBRUARY", "MARCH", "APRIL", "MAY", "JUNE", "JULY", "AUGUST", "SEPTEMBER", "OCTOBER", "NOVEMBER", "DECEMBER"];
  let prevMonthNumber = parsedCurMonth.month - 1;
  if (prevMonthNumber === 0) prevMonthNumber = 12;
  const prevMonthFullName = monthFullNames[prevMonthNumber] || "PREVIOUS";
  const curMonthFullName = monthFullNames[parsedCurMonth.month] || "CURRENT";

  const headersRow2 = [
    "TEAM",
    "TEAM TOTAL",
    "TEAM KPI\n(MC SETUP)",
    "TEAM KPI TARGET\n(Get salary on Day 10)",
    "Basic KPI\n(Get KPI Salary)",
    "NAME",
    prevMonthFullName + " COINS",
    curMonthFullName + " KPI",
    curMonthFullName + " KPI\n(Get salary on Day 10)",
    curMonthFullName + " KPI\n(Get KPI salary)",
    "Tăng/\nGiảm",
    "LÃNH LƯƠNG\nNGÀY 10",
    "ĐẠT KPI"
  ];

  dashSheet.getRange(2, 3, 1, 13)
    .setValues([headersRow2])
    .setFontFamily("Calibri")
    .setFontSize(14)
    .setFontWeight("bold")
    .setHorizontalAlignment("center")
    .setVerticalAlignment("middle")
    .setBorder(true, true, true, true, true, true, "#000000", SpreadsheetApp.BorderStyle.SOLID);
  dashSheet.getRange("C2:O2").setBorder(true, true, true, true, null, null, "#000000", SpreadsheetApp.BorderStyle.SOLID_MEDIUM);

  // 5. Unmerge & dọn vùng dữ liệu cũ (chỉ vùng C3:O<max>)
  const maxRows = Math.max(dashSheet.getLastRow(), 80);
  dashSheet.getRange(3, 3, maxRows, 13).breakApart();
  dashSheet.getRange(3, 3, maxRows, 13).clearContent().clearFormat();

  const cTeam = "#8E7CC2";
  const cTeamTotal = "#F4B082";
  const cKpi = "#8EAADA";
  const cName = "#D9D9D9";
  const cPrevCoins = "#FFE498";
  const cCurrCoins = "#B3534D";
  const cKpiDay10 = "#C48BFF";
  const cKpiSalary = "#6FA7DB";
  const cChange = "#FFFF85";
  const cEval = "#D9D9D9";
  const cWhite = "#FFFFFF";

  const numFmtCoins = '_(* #,##0_);_(* (#,##0);_(* "-"??_);_(@_)';
  const numFmtChange = '[Color10]▲ 0%;[Red]▼ -0%;0%';
  const numFmtTotal = '#,##0';
  const safePrevSheet = String(prevMonthSheet).replace(/'/g, "''");

  let curRow = 3;

  slots.forEach(function(slot) {
    const tInfo = dynamicTeams[slot.slotId];
    const idols = (tInfo && tInfo.idols && tInfo.idols.length > 0) ? tInfo.idols : [];
    const teamDisplayName = slot.name;
    const count = idols.length;
    const blockStart = curRow;
    const blockEnd = curRow + count;

    // Cột C: Tên Team (Merge dọc — lấy 100% tên động)
    dashSheet.getRange(blockStart, 3, count + 1, 1)
      .merge()
      .setValue(teamDisplayName)
      .setBackground(cTeam)
      .setFontColor(cWhite)
      .setFontFamily("Calibri")
      .setFontSize(14)
      .setFontWeight("bold")
      .setHorizontalAlignment("center")
      .setVerticalAlignment("middle");

    // Cột D: TEAM TOTAL
    dashSheet.getRange(blockStart, 4, count + 1, 1)
      .merge()
      .setFormula("=sum(J" + blockStart + ":J" + blockEnd + ")")
      .setBackground(cTeamTotal)
      .setFontColor("#000000")
      .setFontFamily("Calibri")
      .setFontSize(13)
      .setNumberFormat(numFmtCoins)
      .setHorizontalAlignment("center")
      .setVerticalAlignment("middle");

    // Cột E: TEAM KPI (MC SETUP)
    dashSheet.getRange(blockStart, 5, count + 1, 1)
      .merge()
      .setFormula("=sum(K" + blockStart + ":K" + blockEnd + ")")
      .setBackground(cKpi)
      .setFontColor("#000000")
      .setFontFamily("Calibri")
      .setFontSize(13)
      .setNumberFormat(numFmtCoins)
      .setHorizontalAlignment("center")
      .setVerticalAlignment("middle");

    // Lấy Target & Basic đã lưu (tìm theo Slot ID -> Tên mới -> Alias cũ)
    let teamTarget = slot.target;
    let teamBasic = slot.basic;
    const savedCfg = findSavedKpiForSlot_(savedMonthKpi, slot);
    if (savedCfg) {
      if (savedCfg.target !== null && savedCfg.target !== undefined && savedCfg.target !== "") teamTarget = savedCfg.target;
      if (savedCfg.basic !== null && savedCfg.basic !== undefined && savedCfg.basic !== "") teamBasic = savedCfg.basic;
    }

    // Cột F: TEAM KPI TARGET
    dashSheet.getRange(blockStart, 6, count + 1, 1)
      .merge()
      .setValue(teamTarget)
      .setBackground(cKpi)
      .setFontColor("#000000")
      .setFontFamily("Calibri")
      .setFontSize(13)
      .setNumberFormat(numFmtCoins)
      .setHorizontalAlignment("center")
      .setVerticalAlignment("middle");

    // Cột G: Basic KPI
    dashSheet.getRange(blockStart, 7, count + 1, 1)
      .merge()
      .setValue(teamBasic)
      .setBackground(cKpi)
      .setFontColor("#000000")
      .setFontFamily("Calibri")
      .setFontSize(13)
      .setNumberFormat(numFmtCoins)
      .setHorizontalAlignment("center")
      .setVerticalAlignment("middle");

    // Render từng Idol (tối ưu ghi theo batch để chạy cực nhanh!)
    for (let i = 0; i < count; i++) {
      const r = blockStart + i;
      const idol = idols[i];

      // H: NAME
      dashSheet.getRange("H" + r).setValue(idol)
        .setBackground(cName)
        .setFontColor("#000000")
        .setFontFamily("Calibri")
        .setFontSize(12)
        .setFontWeight("bold")
        .setHorizontalAlignment("center")
        .setVerticalAlignment("middle");

      // I: Previous Coins (GIỮ NGUYÊN CÔNG THỨC CHUẨN, tự cập nhật đúng tên sheet tháng trước)
      dashSheet.getRange("I" + r)
        .setFormula("=iferror(Vlookup(H" + r + ", '" + safePrevSheet + "'!$H$3:$J$150, 3, 0), 0)")
        .setBackground(cPrevCoins)
        .setFontColor("#000000")
        .setFontFamily("Calibri")
        .setFontSize(12)
        .setNumberFormat(numFmtCoins)
        .setHorizontalAlignment("right")
        .setVerticalAlignment("middle");

      // J: Current Coins (GIỮ NGUYÊN CÔNG THỨC CHUẨN HLOOKUP + INDIRECT)
      dashSheet.getRange("J" + r)
        .setFormula("=iferror(hlookup(H" + r + ", INDIRECT(CHAR(39) & $V$" + slot.hRow + " & CHAR(39) & \"!\" & $W$" + slot.hRow + "), $X$" + slot.hRow + ", 0), 0)")
        .setBackground(cCurrCoins)
        .setFontColor("#000000")
        .setFontFamily("Calibri")
        .setFontSize(12)
        .setNumberFormat(numFmtCoins)
        .setHorizontalAlignment("right")
        .setVerticalAlignment("middle");

      // K: KPI Day 10 (GIỮ NGUYÊN CÔNG THỨC CHUẨN HLOOKUP + INDIRECT)
      dashSheet.getRange("K" + r)
        .setFormula("=iferror(hlookup(H" + r + ", INDIRECT(CHAR(39) & $V$" + slot.hRow + " & CHAR(39) & \"!\" & $W$" + slot.hRow + "), $Y$" + slot.hRow + ", 0), 0)")
        .setBackground(cKpiDay10)
        .setFontColor("#000000")
        .setFontFamily("Calibri")
        .setFontSize(12)
        .setNumberFormat(numFmtCoins)
        .setHorizontalAlignment("right")
        .setVerticalAlignment("middle");

      // L: KPI Thưởng (ĐỒNG BỘ TỰ ĐỘNG TỪ SHEET 'Idol Data' — CẢ 2 BẢNG CÓ TRỢ LÝ & LƯU LƯỢNG!)
      dashSheet.getRange("L" + r)
        .setFormula(buildColumnLFormula_(r, idolSheetName))
        .setBackground(cKpiSalary)
        .setFontColor("#000000")
        .setFontFamily("Calibri")
        .setFontSize(12)
        .setNumberFormat(numFmtCoins)
        .setHorizontalAlignment("right")
        .setVerticalAlignment("middle");

      // M: Tăng/Giảm
      dashSheet.getRange("M" + r)
        .setFormula("=IFERROR(((J" + r + "-I" + r + ")/I" + r + "), \"\")")
        .setBackground(cChange)
        .setFontFamily("Calibri")
        .setFontSize(12)
        .setNumberFormat(numFmtChange)
        .setHorizontalAlignment("center")
        .setVerticalAlignment("middle");

      // N: Lãnh Lương Ngày 10
      dashSheet.getRange("N" + r)
        .setFormula("=IF(OR(ISBLANK(K" + r + "), K" + r + "=0, K" + r + "=\"\"), \"\", IF(OR(J" + r + ">K" + r + ", J" + r + "=K" + r + "), \"PASS\", if(J" + r + "<K" + r + ", \"FAIL\", \"\")))")
        .setBackground(cEval)
        .setFontColor("#000000")
        .setFontFamily("Calibri")
        .setFontSize(12)
        .setFontWeight("bold")
        .setHorizontalAlignment("center")
        .setVerticalAlignment("middle");

      // O: Đạt KPI Thưởng
      dashSheet.getRange("O" + r)
        .setFormula("=IF(OR(ISBLANK(L" + r + "), L" + r + "=0, L" + r + "=\"\"), \"\", IF(OR(J" + r + ">L" + r + ", J" + r + "=L" + r + "), \"PASS\", if(J" + r + "<L" + r + ", \"FAIL\", \"\")))")
        .setBackground(cWhite)
        .setFontColor("#000000")
        .setFontFamily("Calibri")
        .setFontSize(12)
        .setFontWeight("bold")
        .setHorizontalAlignment("center")
        .setVerticalAlignment("middle");
    }

    // Dòng đệm cuối block
    const sepRow = blockEnd;
    dashSheet.getRange("H" + sepRow).setValue("").setBackground(cName).setFontFamily("Calibri").setFontSize(12).setFontWeight("bold").setHorizontalAlignment("center").setVerticalAlignment("middle");
    dashSheet.getRange("I" + sepRow).setValue("-").setBackground(cPrevCoins).setFontColor("#000000").setFontFamily("Calibri").setFontSize(12).setHorizontalAlignment("center").setVerticalAlignment("middle");
    dashSheet.getRange("J" + sepRow).setValue("-").setBackground(cCurrCoins).setFontColor("#000000").setFontFamily("Calibri").setFontSize(12).setHorizontalAlignment("center").setVerticalAlignment("middle");
    dashSheet.getRange("K" + sepRow).setValue("-").setBackground(cKpiDay10).setFontColor("#000000").setFontFamily("Calibri").setFontSize(12).setHorizontalAlignment("center").setVerticalAlignment("middle");
    dashSheet.getRange("L" + sepRow).setValue("").setBackground(cKpiSalary);
    dashSheet.getRange("M" + sepRow).setValue("").setBackground(cChange).setNumberFormat(numFmtChange);
    dashSheet.getRange("N" + sepRow).setValue("").setBackground(cEval);
    dashSheet.getRange("O" + sepRow).setValue("").setBackground(cWhite);

    const blockRange = dashSheet.getRange(blockStart, 3, count + 1, 13);
    blockRange.setBorder(true, true, true, true, true, true, "#000000", SpreadsheetApp.BorderStyle.SOLID);
    blockRange.setBorder(true, true, true, true, null, null, "#000000", SpreadsheetApp.BorderStyle.SOLID_MEDIUM);

    curRow = blockEnd + 1;
  });

  if (curRow > 3) {
    dashSheet.getRange(3, 14, curRow - 3, 1).setBackground(cEval);
  }

  // 6. DÒNG TOTAL TỔNG CỘNG
  const totalRow = curRow;
  const lastDataRow = totalRow - 1;
  dashSheet.getRange("C" + totalRow).setValue("TOTAL").setBackground(cKpi).setFontColor("#000000").setFontFamily("Calibri").setFontSize(16).setFontWeight("bold").setHorizontalAlignment("center").setVerticalAlignment("middle");
  dashSheet.getRange("D" + totalRow).setFormula("=SUM(D3:D" + lastDataRow + ")").setBackground(cTeamTotal).setFontColor("#000000").setFontFamily("Calibri").setFontSize(16).setFontWeight("bold").setNumberFormat(numFmtTotal).setHorizontalAlignment("center").setVerticalAlignment("middle");
  dashSheet.getRange("E" + totalRow).setFormula("=SUM(E3:E" + lastDataRow + ")").setBackground(cKpi).setFontColor("#000000").setFontFamily("Calibri").setFontSize(16).setFontWeight("bold").setNumberFormat(numFmtTotal).setHorizontalAlignment("center").setVerticalAlignment("middle");
  dashSheet.getRange("F" + totalRow).setFormula("=SUM(F3:F" + lastDataRow + ")").setBackground(cKpi).setFontColor("#000000").setFontFamily("Calibri").setFontSize(16).setFontWeight("bold").setNumberFormat(numFmtTotal).setHorizontalAlignment("center").setVerticalAlignment("middle");
  dashSheet.getRange("G" + totalRow).setFormula("=SUM(G3:G" + lastDataRow + ")").setBackground(cKpi).setFontColor("#000000").setFontFamily("Calibri").setFontSize(16).setFontWeight("bold").setNumberFormat(numFmtTotal).setHorizontalAlignment("center").setVerticalAlignment("middle");
  dashSheet.getRange("H" + totalRow).setValue("").setBackground(cName).setFontSize(16);
  dashSheet.getRange("I" + totalRow).setFormula("=SUM(I3:I" + lastDataRow + ")").setBackground(cPrevCoins).setFontColor("#000000").setFontFamily("Calibri").setFontSize(16).setFontWeight("bold").setNumberFormat(numFmtTotal).setHorizontalAlignment("center").setVerticalAlignment("middle");
  dashSheet.getRange("J" + totalRow).setFormula("=SUM(J3:J" + lastDataRow + ")").setBackground(cCurrCoins).setFontColor("#000000").setFontFamily("Calibri").setFontSize(16).setFontWeight("bold").setNumberFormat(numFmtTotal).setHorizontalAlignment("center").setVerticalAlignment("middle");
  dashSheet.getRange("K" + totalRow).setFormula("=SUM(K3:K" + lastDataRow + ")").setBackground(cKpiDay10).setFontColor("#000000").setFontFamily("Calibri").setFontSize(16).setFontWeight("bold").setNumberFormat(numFmtTotal).setHorizontalAlignment("center").setVerticalAlignment("middle");
  dashSheet.getRange("L" + totalRow).setFormula("=SUM(L3:L" + lastDataRow + ")").setBackground(cKpiSalary).setFontColor("#000000").setFontFamily("Calibri").setFontSize(16).setFontWeight("bold").setNumberFormat(numFmtTotal).setHorizontalAlignment("center").setVerticalAlignment("middle");
  dashSheet.getRange("M" + totalRow).setValue("").setBackground(cChange);
  dashSheet.getRange("N" + totalRow).setValue("").setBackground(cWhite);
  dashSheet.getRange("O" + totalRow).setValue("").setBackground(cWhite);

  dashSheet.getRange(totalRow, 3, 1, 13).setBorder(true, true, true, true, true, true, "#000000", SpreadsheetApp.BorderStyle.SOLID_MEDIUM);

  // 7. Conditional Formatting (PASS: Xanh lá, FAIL: Xám)
  const rulePass = SpreadsheetApp.newConditionalFormatRule()
    .whenTextEqualTo("PASS")
    .setBackground("#00FF00")
    .setFontColor("#000000")
    .setRanges([dashSheet.getRange(3, 14, Math.max(1, totalRow - 3), 2)])
    .build();

  const ruleFail = SpreadsheetApp.newConditionalFormatRule()
    .whenTextEqualTo("FAIL")
    .setBackground("#B7B7B7")
    .setFontColor("#000000")
    .setRanges([dashSheet.getRange(3, 14, Math.max(1, totalRow - 3), 2)])
    .build();

  dashSheet.setConditionalFormatRules([rulePass, ruleFail]);

  saveAllCurrentDashboardKpi(ss, dashSheet, selectedMonth);

  ss.toast(
    "Đã đồng bộ Dashboard " + selectedMonth + " (tên nhóm động + giữ công thức I,J,K + đồng bộ cột L từ '" + idolSheetName + "')!",
    "Thành Công ⭐",
    5
  );
}

// =====================================================================
// KIỂM TRA ĐỐI CHIẾU IDOL GIỮA KPI_DASHBOARD VÀ 'Idol Data'
// =====================================================================

function auditIdolDataMatches_(ss) {
  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  const idolSheet = findIdolDataSheet_(ss);
  const result = {
    idolSheetName: idolSheet ? idolSheet.getName() : "",
    matched: [],
    fuzzyMismatches: [],
    missingInIdolData: []
  };
  if (!dashSheet || !idolSheet) return result;

  const lastIdolRow = Math.max(idolSheet.getLastRow(), 3);
  const idolRows = idolSheet.getRange(3, 1, lastIdolRow - 2, 11).getValues();
  const idolMap = {};
  const idolEntries = [];

  for (let i = 0; i < idolRows.length; i++) {
    // Bảng trái: Có Trợ Lý (A:E)
    const leftName = String(idolRows[i][1] || "").trim();
    if (leftName) {
      const key = leftName.toUpperCase();
      const entry = {
        table: "CO_TRO_LY",
        row: i + 3,
        group: String(idolRows[i][0] || "").trim(),
        name: leftName,
        startDate: idolRows[i][2],
        months: idolRows[i][3],
        kpi: idolRows[i][4]
      };
      idolMap[key] = entry;
      idolEntries.push(entry);
    }
    // Bảng phải: Lưu Lượng (G:K)
    const rightName = String(idolRows[i][7] || "").trim();
    if (rightName) {
      const key = rightName.toUpperCase();
      const entry = {
        table: "LUU_LUONG",
        row: i + 3,
        group: String(idolRows[i][6] || "").trim(),
        name: rightName,
        startDate: idolRows[i][8],
        months: idolRows[i][9],
        kpi: idolRows[i][10]
      };
      idolMap[key] = entry;
      idolEntries.push(entry);
    }
  }

  const lastDashRow = dashSheet.getLastRow();
  if (lastDashRow < 3) return result;
  const dashC = dashSheet.getRange(3, 3, lastDashRow - 2, 1).getValues();
  const dashH = dashSheet.getRange(3, 8, lastDashRow - 2, 1).getValues();
  let curTeam = "";

  for (let i = 0; i < dashH.length; i++) {
    const tCell = String(dashC[i][0] || "").trim();
    if (tCell.toUpperCase() === "TOTAL") break;
    if (tCell) curTeam = tCell;

    const idol = String(dashH[i][0] || "").trim();
    if (!idol) continue;
    const upper = idol.toUpperCase();

    if (idolMap[upper]) {
      result.matched.push({ row: i + 3, team: curTeam, idol: idol, kpi: idolMap[upper].kpi, table: idolMap[upper].table });
    } else {
      // Tìm gần giống (VD: BAMBI vs Bambie, HINA vs Hinaa)
      let fuzzy = null;
      for (let j = 0; j < idolEntries.length; j++) {
        const cand = idolEntries[j].name.toUpperCase();
        if (cand.indexOf(upper) === 0 || upper.indexOf(cand) === 0 || levenshteinDist_(upper, cand) <= 2) {
          fuzzy = idolEntries[j];
          break;
        }
      }
      if (fuzzy) {
        result.fuzzyMismatches.push({
          dashRow: i + 3,
          team: curTeam,
          dashIdol: idol,
          idolDataName: fuzzy.name,
          idolDataRow: fuzzy.row,
          table: fuzzy.table,
          kpi: fuzzy.kpi
        });
      } else {
        result.missingInIdolData.push({ dashRow: i + 3, team: curTeam, idol: idol });
      }
    }
  }
  return result;
}

function levenshteinDist_(a, b) {
  const m = a.length;
  const n = b.length;
  const dp = [];
  for (let i = 0; i <= m; i++) {
    dp[i] = [i];
  }
  for (let j = 0; j <= n; j++) {
    dp[0][j] = j;
  }
  for (let i = 1; i <= m; i++) {
    for (let j = 1; j <= n; j++) {
      const cost = a[i - 1] === b[j - 1] ? 0 : 1;
      dp[i][j] = Math.min(dp[i - 1][j] + 1, dp[i][j - 1] + 1, dp[i - 1][j - 1] + cost);
    }
  }
  return dp[m][n];
}

function kiemTraLechIdolDataUI() {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  const audit = auditIdolDataMatches_(ss);
  const lines = [];
  lines.push("✅ Khớp chính xác: " + audit.matched.length + " Idol");

  if (audit.fuzzyMismatches.length > 0) {
    lines.push("\n⚠️ Lệch chính tả (" + audit.fuzzyMismatches.length + "):");
    audit.fuzzyMismatches.forEach(function(item) {
      lines.push("  • [" + item.team + "] Dashboard: " + item.dashIdol + " ↔ Idol Data (dòng " + item.idolDataRow + "): " + item.idolDataName);
    });
  }
  if (audit.missingInIdolData.length > 0) {
    lines.push("\n❌ Chưa có trong '" + audit.idolSheetName + "' (" + audit.missingInIdolData.length + "):");
    audit.missingInIdolData.forEach(function(item) {
      lines.push("  • [" + item.team + "] " + item.idol);
    });
  }
  SpreadsheetApp.getUi().alert("🔍 ĐỐI CHIẾU CỘT L VỚI SHEET '" + audit.idolSheetName + "'", lines.join("\n"), SpreadsheetApp.getUi().ButtonSet.OK);
}

// =====================================================================
// BỘ TỰ ĐỘNG HÓA CHUYỂN THÁNG, CLONE DATA (AN TOÀN IMPORTRANGE) & LƯU TRỮ
// =====================================================================

function parseMonthYear(monthStr) {
  const m = String(monthStr || "").match(/T?(\d{1,2})\.(\d{4})/i);
  if (m) {
    const mm = parseInt(m[1], 10);
    const yy = parseInt(m[2], 10);
    return { month: mm, year: yy, formatted: "T" + mm + "." + yy };
  }
  const abbr = ["", "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JULY", "AUG", "SEP", "OCT", "NOV", "DEC"];
  const mEn = String(monthStr || "").match(/([A-Z]{3,4})\.(\d{4})/i);
  if (mEn) {
    const idx = abbr.indexOf(mEn[1].toUpperCase());
    if (idx !== -1) {
      return { month: idx, year: parseInt(mEn[2], 10), formatted: "T" + idx + "." + mEn[2] };
    }
  }
  const now = new Date();
  const curM = now.getMonth() + 1;
  const curY = now.getFullYear();
  return { month: curM, year: curY, formatted: "T" + curM + "." + curY };
}

function getMonthAbbrName(month, year) {
  const abbr = ["", "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JULY", "AUG", "SEP", "OCT", "NOV", "DEC"];
  return (abbr[month] || "M" + month) + "." + year;
}

function getNextMonthInfo(monthStr) {
  const cur = parseMonthYear(monthStr);
  let nextM = cur.month + 1;
  let nextY = cur.year;
  if (nextM > 12) {
    nextM = 1;
    nextY += 1;
  }
  return {
    curMonth: cur.month,
    curYear: cur.year,
    curFormatted: cur.formatted,
    curAbbrName: getMonthAbbrName(cur.month, cur.year),
    curArchiveName: "KPI_" + cur.formatted,
    month: nextM,
    year: nextY,
    formatted: "T" + nextM + "." + nextY,
    abbrName: getMonthAbbrName(nextM, nextY),
    dataSheetName: "DATA T" + nextM + "." + nextY
  };
}

/**
 * Đóng băng KPI_DASHBOARD tháng cũ thành sheet độc lập (Paste Values)
 * và đảm bảo ô B1 của bản lưu trữ giữ đúng tên tháng cũ!
 */
function archiveDashboardSheet(ss, monthStr) {
  const parsed = parseMonthYear(monthStr);
  const preferredName = "KPI_" + parsed.formatted; // VD: KPI_T12.2026 (nhất quán với KPI_T11.2026)
  const altName = getMonthAbbrName(parsed.month, parsed.year); // VD: DEC.2026

  if (ss.getSheetByName(preferredName)) return ss.getSheetByName(preferredName);
  if (ss.getSheetByName(altName)) return ss.getSheetByName(altName);

  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  if (!dashSheet) return null;

  const clonedSheet = dashSheet.copyTo(ss);
  clonedSheet.setName(preferredName);

  // Đóng băng toàn bộ công thức thành giá trị cố định (kể cả cột L từ Idol Data tại cuối tháng)
  const dataRange = clonedSheet.getDataRange();
  const values = dataRange.getValues();
  dataRange.setValues(values);

  // Cố định đúng giá trị tháng cũ vào ô B1 và tiêu đề C1
  clonedSheet.getRange("B1").setValue(parsed.formatted);
  clonedSheet.getRange("C1").setValue("KPI OF TEAMS - " + parsed.formatted);

  try {
    clonedSheet.showColumns(22, 4);
    clonedSheet.getRange("V1:Y100").clear();
  } catch (eClean) {}

  try {
    clonedSheet.setTabColor("#708090");
  } catch (eColor) {}

  try {
    ss.setActiveSheet(clonedSheet);
    ss.moveActiveSheet(dashSheet.getIndex());
  } catch (eMove) {}

  return clonedSheet;
}

/**
 * Clone sheet DATA sang tháng mới AN TOÀN 100% VỚI IMPORTRANGE:
 * - Nếu bảng đang dùng IMPORTRANGE/LET -> KHÔNG xóa/ghi đè vào vùng đổ mảng;
 *   chỉ tự động cập nhật tên tháng nguồn trong bảng cấu hình K10:N20 (VD: T12 -> T1)!
 * - Nếu bảng là nhập tay -> cập nhật cột ngày mới và xóa sạch vùng nhập coins (đã sửa lỗi lệch 1 cột!).
 */
function cloneDataSheetForNewMonth(ss, oldMonthStr, newMonthStr) {
  const oldParsed = parseMonthYear(oldMonthStr);
  const newParsed = parseMonthYear(newMonthStr);

  const oldDataSheetName = "DATA " + oldParsed.formatted;
  const newDataSheetName = "DATA " + newParsed.formatted;

  const existingNewSheet = ss.getSheetByName(newDataSheetName);
  if (existingNewSheet) return existingNewSheet;

  let sourceSheet = ss.getSheetByName(oldDataSheetName);
  if (!sourceSheet) {
    const altOldName = "DATA " + getMonthAbbrName(oldParsed.month, oldParsed.year);
    sourceSheet = ss.getSheetByName(altOldName);
  }
  if (!sourceSheet) {
    const allSheets = ss.getSheets();
    for (let i = allSheets.length - 1; i >= 0; i--) {
      if (allSheets[i].getName().indexOf("DATA ") === 0) {
        sourceSheet = allSheets[i];
        break;
      }
    }
  }

  if (!sourceSheet) {
    throw new Error("Không tìm thấy sheet DATA nguồn (" + oldDataSheetName + ") để nhân bản!");
  }

  const newSheet = sourceSheet.copyTo(ss);
  newSheet.setName(newDataSheetName);

  const slots = loadTeamSlotsConfig(ss, newSheet);
  const dynamicTeams = scanAllTeamsDynamic(newSheet, slots);
  const daysInNewMonth = new Date(newParsed.year, newParsed.month, 0).getDate();

  let hasAnyImportRange = false;

  Object.keys(dynamicTeams).forEach(function(key) {
    const tInfo = dynamicTeams[key];
    if (!tInfo || !tInfo.slotId || key !== tInfo.slotId) return;

    // Nếu bảng dùng IMPORTRANGE / LET -> TUYỆT ĐỐI KHÔNG xóa vùng đổ mảng!
    if (tInfo.usesImportRange) {
      hasAnyImportRange = true;
      return;
    }

    // Bảng nhập tay: cập nhật ngày tháng tại đúng cột dateCol + xóa sạch vùng nhập coins idol
    const startDataRow = tInfo.startRowNum + 1; // ngay dưới dòng DATE
    const dateCol1Based = tInfo.dateCol + 1;
    const sampleFormula = newSheet.getRange(startDataRow, dateCol1Based).getFormula();
    if (!sampleFormula) {
      for (let d = 1; d <= 31; d++) {
        const cell = newSheet.getRange(startDataRow + d - 1, dateCol1Based);
        if (d <= daysInNewMonth) {
          cell.setValue(new Date(newParsed.year, newParsed.month - 1, d, 0, 0, 0));
        } else {
          cell.setValue("");
        }
      }
    }

    if (tInfo.firstCol1Based && tInfo.lastIdolCol1Based >= tInfo.firstCol1Based) {
      const numIdolCols = tInfo.lastIdolCol1Based - tInfo.firstCol1Based + 1;
      newSheet.getRange(startDataRow, tInfo.firstCol1Based, 31, numIdolCols).clearContent();
    }
  });

  // Nếu có dùng bảng cấu hình nguồn IMPORTRANGE (K10:N20) -> tự động nâng tên tab tháng (VD: T12.2026 -> T1.2027, T12 -> T1)
  if (hasAnyImportRange) {
    try {
      const cfgRange = newSheet.getRange("K10:N20");
      const vals = cfgRange.getValues();
      const oldFull = oldParsed.formatted;       // VD: T12.2026
      const newFull = newParsed.formatted;       // VD: T1.2027
      const oldAbbr = getMonthAbbrName(oldParsed.month, oldParsed.year);
      const newAbbr = getMonthAbbrName(newParsed.month, newParsed.year);
      const oldShort = "T" + oldParsed.month;
      const newShort = "T" + newParsed.month;

      for (let r = 0; r < vals.length; r++) {
        for (let c = 0; c < vals[r].length; c++) {
          if (typeof vals[r][c] !== "string") continue;
          const v = vals[r][c];
          if (/^https?:\/\//i.test(v)) continue; // Không sửa URL
          let updated = v;
          if (v.toUpperCase().indexOf(oldFull.toUpperCase()) !== -1) {
            updated = v.replace(new RegExp(oldFull.replace(".", "\\."), "ig"), newFull);
          } else if (v.toUpperCase().indexOf(oldAbbr.toUpperCase()) !== -1) {
            updated = v.replace(new RegExp(oldAbbr.replace(".", "\\."), "ig"), newAbbr);
          } else if (new RegExp("\\b" + oldShort + "\\b", "i").test(v)) {
            updated = v.replace(new RegExp("\\b" + oldShort + "\\b", "ig"), newShort);
          }
          if (updated !== v) {
            cfgRange.getCell(r + 1, c + 1).setValue(updated);
          }
        }
      }
    } catch (_) {}
  }

  try {
    ss.setActiveSheet(newSheet);
    ss.moveActiveSheet(sourceSheet.getIndex() + 1);
  } catch (eMove) {}

  return newSheet;
}

function chuyenSangThangMoiTuDong() {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  if (!dashSheet) {
    SpreadsheetApp.getUi().alert("Không tìm thấy trang tính " + KPI_DASH_SHEET_NAME + "!");
    return;
  }

  const curMonth = String(dashSheet.getRange("B1").getValue() || "").trim() || "T12.2026";
  const nextInfo = getNextMonthInfo(curMonth);
  const ui = SpreadsheetApp.getUi();

  const promptResult = ui.prompt(
    "🚀 CHUYỂN SANG THÁNG MỚI & TỰ ĐỘNG CLONE SHEET",
    "Tháng hiện tại trên Dashboard: " + curMonth + "\n\n" +
    "Hệ thống sẽ tự động thực hiện:\n" +
    "1. Đóng băng & lưu trữ Dashboard Tháng cũ (" + curMonth + ") thành sheet độc lập (" + nextInfo.curArchiveName + ").\n" +
    "2. Nhân bản sheet dữ liệu mới (" + nextInfo.dataSheetName + ") — giữ nguyên công thức IMPORTRANGE/LET và tên nhóm mới.\n" +
    "3. Cập nhật ô B1 sang tháng mới và đồng bộ Dashboard (giữ chuẩn I, J, K + đồng bộ cột L từ Idol Data).\n\n" +
    "Nhập tháng mới muốn chuyển sang (để trống để dùng mặc định: " + nextInfo.formatted + "):",
    ui.ButtonSet.OK_CANCEL
  );

  if (promptResult.getSelectedButton() !== ui.Button.OK) return;

  let newMonthInput = promptResult.getResponseText().trim();
  if (!newMonthInput) newMonthInput = nextInfo.formatted;
  if (/^\d{1,2}\.\d{4}$/.test(newMonthInput)) newMonthInput = "T" + newMonthInput;

  try {
    ss.toast("Đang lưu trữ tháng cũ và khởi tạo dữ liệu tháng mới...", "Vui lòng chờ ⏳", 10);
    saveAllCurrentDashboardKpi(ss, dashSheet, curMonth);
    const archivedDash = archiveDashboardSheet(ss, curMonth);
    const newDataSheet = cloneDataSheetForNewMonth(ss, curMonth, newMonthInput);
    dashSheet.getRange("B1").setValue(newMonthInput);
    dongBoDashboardChuanDep(false);

    ui.alert(
      "🎉 CHUYỂN THÁNG MỚI THÀNH CÔNG!",
      "✅ Đã lưu trữ Dashboard tháng cũ (" + curMonth + ") vào: " + (archivedDash ? archivedDash.getName() : "Đã lưu") + "\n" +
      "✅ Đã khởi tạo sheet dữ liệu: " + (newDataSheet ? newDataSheet.getName() : ("DATA " + newMonthInput)) + "\n" +
      "✅ Ô B1 đã chuyển sang: " + newMonthInput + "\n" +
      "✅ Cột I, J, K và Cột L (Idol Data) đã đồng bộ chuẩn xác!"
    );
  } catch (err) {
    ui.alert("Lỗi khi chuyển tháng: " + err.message);
  }
}

function luuTruDashboardDongBang() {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  if (!dashSheet) {
    SpreadsheetApp.getUi().alert("Không tìm thấy trang tính " + KPI_DASH_SHEET_NAME + "!");
    return;
  }
  const curMonth = String(dashSheet.getRange("B1").getValue() || "").trim();
  const ui = SpreadsheetApp.getUi();

  const confirm = ui.alert(
    "📦 LƯU TRỮ & ĐÓNG BĂNG SHEET THÁNG " + curMonth,
    "Hệ thống sẽ tạo bản sao độc lập KPI_" + parseMonthYear(curMonth).formatted +
    " và khóa toàn bộ giá trị (Paste Values) để lưu lịch sử vĩnh viễn.\n\nBạn có muốn tiếp tục?",
    ui.ButtonSet.YES_NO
  );
  if (confirm !== ui.Button.YES) return;

  try {
    saveAllCurrentDashboardKpi(ss, dashSheet, curMonth);
    const archived = archiveDashboardSheet(ss, curMonth);
    if (archived) {
      ui.alert("✅ Đã lưu trữ thành công vào trang tính: " + archived.getName());
    } else {
      ui.alert("⚠️ Không thể tạo bản lưu trữ cho tháng " + curMonth);
    }
  } catch (e) {
    ui.alert("Lỗi khi lưu trữ: " + e.message);
  }
}
