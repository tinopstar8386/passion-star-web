// =====================================================================
// PASSION STAR — KPI SHEET MANAGER WEB APP API (STANDALONE / HYBRID)
// File: scripts/KpiSheetAPI.gs
// Spreadsheet: KPI OF TEAM 2026 1.1 (1NCd7WbR982EDzdfJ7bDJzvxxeGDFffVUb9fKNPGeFBg)
// =====================================================================
// HƯỚNG DẪN DEPLOY (2 CÁCH):
// • Cách 1 (Khuyên dùng — Không đụng Code.gs cũ): Tạo 1 project Apps Script độc lập
//   tại https://script.google.com, dán toàn bộ file SyncDashboard.gs + file này,
//   rồi bấm Deploy -> New deployment -> Web app -> Execute as: Me -> Who has access: Anyone.
// • Cách 2 (Chung project với Code.gs): Nếu Code.gs đã có doGet/doPost, chỉ cần xóa
//   2 hàm doGet/doPost cuối file này và gọi handleKpiManagerRequest_(e) khi params.module === "kpi_manager".
// =====================================================================

const KPI_API_SPREADSHEET_ID = "1NCd7WbR982EDzdfJ7bDJzvxxeGDFffVUb9fKNPGeFBg";

function openKpiSpreadsheet_() {
  try {
    const active = SpreadsheetApp.getActiveSpreadsheet();
    if (active && active.getId() === KPI_API_SPREADSHEET_ID) return active;
  } catch (_) {}
  return SpreadsheetApp.openById(KPI_API_SPREADSHEET_ID);
}

function kpiJsonOut_(obj, callback) {
  const txt = JSON.stringify(obj);
  if (callback) {
    const safeCb = String(callback).replace(/[^a-zA-Z0-9_$.]/g, "");
    return ContentService.createTextOutput(safeCb + "(" + txt + ");")
      .setMimeType(ContentService.MimeType.JAVASCRIPT);
  }
  return ContentService.createTextOutput(txt)
    .setMimeType(ContentService.MimeType.JSON);
}

function doGet(e) {
  return handleKpiManagerRequest_(e, "GET");
}

function doPost(e) {
  return handleKpiManagerRequest_(e, "POST");
}

function handleKpiManagerRequest_(e, method) {
  const params = (e && e.parameter) ? e.parameter : {};
  let body = {};
  if (method === "POST" && e && e.postData && e.postData.contents) {
    try {
      body = JSON.parse(e.postData.contents);
    } catch (_) {
      body = {};
    }
  }
  const action = String(body.action || params.action || "overview").trim();
  const payload = body.payload || body || params;

  try {
    const ss = openKpiSpreadsheet_();
    let data = null;

    switch (action) {
      case "ping":
        data = {
          pong: true,
          spreadsheetId: ss.getId(),
          spreadsheetName: ss.getName(),
          serverTime: Utilities.formatDate(new Date(), "Asia/Ho_Chi_Minh", "dd/MM/yyyy HH:mm:ss")
        };
        break;

      case "overview":
        data = apiGetOverview_(ss, payload);
        break;

      case "renameTeam":
        data = apiRenameTeam_(ss, payload);
        break;

      case "saveTeamConfigs":
        data = apiSaveTeamConfigs_(ss, payload);
        break;

      case "syncSafe":
        data = apiSyncSafe_(ss, payload);
        break;

      case "syncFull":
        data = apiSyncFull_(ss, payload);
        break;

      case "syncColumnLOnly":
        data = apiSyncColumnLOnly_(ss);
        break;

      case "fixIdolDataName":
        data = apiFixIdolDataName_(ss, payload);
        break;

      case "upsertIdolData":
        data = apiUpsertIdolData_(ss, payload);
        break;

      case "switchMonth":
        data = apiSwitchMonth_(ss, payload);
        break;

      case "archiveMonth":
        data = apiArchiveMonth_(ss, payload);
        break;

      case "updateImportSources":
        data = apiUpdateImportSources_(ss, payload);
        break;

      default:
        return kpiJsonOut_({ ok: false, error: "Action không hợp lệ: " + action }, params.callback);
    }

    return kpiJsonOut_({ ok: true, action: action, data: data }, params.callback);
  } catch (err) {
    return kpiJsonOut_({
      ok: false,
      action: action,
      error: err && err.message ? err.message : String(err)
    }, params.callback);
  }
}

// =====================================================================
// CÁC ACTION ĐỌC & PHÂN TÍCH (OVERVIEW + AUDIT CỘT C->O + IDOL DATA)
// =====================================================================

function apiGetOverview_(ss, payload) {
  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  if (!dashSheet) throw new Error("Không tìm thấy sheet " + KPI_DASH_SHEET_NAME);

  const selectedMonth = String(dashSheet.getRange("B1").getValue() || "").trim() || "T12.2026";
  const requestedMonth = String(payload && payload.month ? payload.month : selectedMonth).trim();
  const parsedMonth = parseMonthYear(requestedMonth);
  const dataSheetName = "DATA " + parsedMonth.formatted;
  const dataSheet = ss.getSheetByName(dataSheetName);
  const prevMonthSheet = getPreviousMonthSheetName(ss, requestedMonth);
  const idolSheet = findIdolDataSheet_(ss);

  // 1. Liệt kê toàn bộ tab trong workbook
  const allSheets = ss.getSheets().map(function(s) {
    const n = s.getName();
    return {
      name: n,
      gid: s.getSheetId(),
      hidden: s.isSheetHidden(),
      type: /^DATA\s+/i.test(n) ? "DATA"
        : (/^(KPI_T|(JAN|FEB|MAR|APR|MAY|JUN|JUL|JULY|AUG|SEP|OCT|NOV|DEC)\.)/i.test(n) ? "ARCHIVE"
        : (n === KPI_DASH_SHEET_NAME ? "DASHBOARD"
        : (idolSheet && n === idolSheet.getName() ? "IDOL_DATA"
        : (n.indexOf("_KPI_") === 0 ? "CONFIG" : "OTHER"))))
    };
  });

  // 2. Tải cấu hình Slot + Quét động sheet DATA hiện tại
  const slots = loadTeamSlotsConfig(ss, dataSheet);
  const dynamicTeams = dataSheet ? scanAllTeamsDynamic(dataSheet, slots) : {};
  const savedMonthKpi = loadKpiConfigForMonth(ss, requestedMonth);

  const teamsSummary = slots.map(function(slot) {
    const dyn = dynamicTeams[slot.slotId] || null;
    const saved = findSavedKpiForSlot_(savedMonthKpi, slot);
    return {
      slotId: slot.slotId,
      displayOrder: slot.displayOrder,
      name: slot.name,
      detectedDataName: dyn ? dyn.detectedTeamName : "",
      nameMismatchWithData: Boolean(dyn && dyn.detectedTeamName && normTeamKey_(dyn.detectedTeamName) !== normTeamKey_(slot.name)),
      tier: slot.tier,
      dateCol: slot.dateCol,
      startCol: slot.startCol,
      hRow: slot.hRow,
      target: (saved && saved.target !== null) ? saved.target : slot.target,
      basic: (saved && saved.basic !== null) ? saved.basic : slot.basic,
      idolDataGroup: slot.idolDataGroup,
      aliases: slot.aliases || [],
      active: slot.active,
      usesImportRange: dyn ? dyn.usesImportRange : false,
      dataRangeStr: dyn ? dyn.rangeStr : slot.defRange,
      dataLabelRange: dyn ? dyn.labelRangeA1 : slot.defLabel,
      dataIdolCount: dyn ? dyn.idols.length : 0,
      dataIdols: dyn ? dyn.idols : []
    };
  });

  // 3. Đọc toàn bộ KPI_DASHBOARD (giá trị + công thức) để Audit từng cột C -> O
  const lastRow = Math.max(dashSheet.getLastRow(), 3);
  const headersRow2 = dashSheet.getRange(2, 3, 1, 13).getDisplayValues()[0];
  const gridVals = dashSheet.getRange(3, 3, Math.max(1, lastRow - 2), 13).getValues();
  const gridFormulas = dashSheet.getRange(3, 3, Math.max(1, lastRow - 2), 13).getFormulas();
  const helperVals = dashSheet.getRange("V4:Y9").getValues();
  const helperFormulas = dashSheet.getRange("V4:Y9").getFormulas();

  const dashboardRows = [];
  let currentTeam = "";
  let totalRowData = null;

  const colAudit = {
    I: { ok: 0, nonFormula: 0, error: 0, sampleFormula: "" },
    J: { ok: 0, nonFormula: 0, error: 0, sampleFormula: "" },
    K: { ok: 0, nonFormula: 0, error: 0, sampleFormula: "" },
    L: { ok: 0, nonFormula: 0, blank: 0, error: 0, sampleFormula: "" },
    M: { ok: 0, nonFormula: 0, error: 0 },
    N: { ok: 0, pass: 0, fail: 0 },
    O: { ok: 0, pass: 0, fail: 0 }
  };

  for (let i = 0; i < gridVals.length; i++) {
    const rNum = i + 3;
    const rowV = gridVals[i];
    const rowF = gridFormulas[i];
    const cVal = String(rowV[0] || "").trim();

    if (cVal.toUpperCase() === "TOTAL") {
      totalRowData = {
        row: rNum,
        teamTotal: Number(rowV[1]) || 0,
        teamKpiMc: Number(rowV[2]) || 0,
        teamTarget: Number(rowV[3]) || 0,
        teamBasic: Number(rowV[4]) || 0,
        prevCoins: Number(rowV[6]) || 0,
        curCoins: Number(rowV[7]) || 0,
        kpiDay10: Number(rowV[8]) || 0,
        kpiBonus: Number(rowV[9]) || 0
      };
      break;
    }

    if (cVal) currentTeam = cVal;
    const idolName = String(rowV[5] || "").trim(); // Cột H
    if (!idolName) continue;

    const fI = String(rowF[6] || "");
    const fJ = String(rowF[7] || "");
    const fK = String(rowF[8] || "");
    const fL = String(rowF[9] || "");
    const fM = String(rowF[10] || "");

    const checkCell = function(auditObj, val, formula, trackBlank) {
      const sVal = String(val === null || val === undefined ? "" : val);
      const isErr = /^#(REF|N\/A|NAME|VALUE|ERROR|DIV\/0)!?/i.test(sVal);
      if (isErr) {
        auditObj.error++;
      } else if (formula) {
        auditObj.ok++;
        if (!auditObj.sampleFormula) auditObj.sampleFormula = formula;
      } else if (trackBlank && sVal === "") {
        auditObj.blank++;
      } else {
        auditObj.nonFormula++;
      }
    };

    checkCell(colAudit.I, rowV[6], fI, false);
    checkCell(colAudit.J, rowV[7], fJ, false);
    checkCell(colAudit.K, rowV[8], fK, false);
    checkCell(colAudit.L, rowV[9], fL, true);
    checkCell(colAudit.M, rowV[10], fM, false);

    const nStr = String(rowV[11] || "").trim().toUpperCase();
    const oStr = String(rowV[12] || "").trim().toUpperCase();
    if (nStr === "PASS") colAudit.N.pass++;
    else if (nStr === "FAIL") colAudit.N.fail++;
    if (oStr === "PASS") colAudit.O.pass++;
    else if (oStr === "FAIL") colAudit.O.fail++;

    dashboardRows.push({
      row: rNum,
      team: currentTeam,
      idol: idolName,
      prevCoins: Number(rowV[6]) || 0,
      curCoins: Number(rowV[7]) || 0,
      kpiDay10: Number(rowV[8]) || 0,
      kpiBonus: rowV[9] === "" ? null : Number(rowV[9]),
      changePct: rowV[10] === "" ? null : Number(rowV[10]),
      day10Status: nStr,
      kpiStatus: oStr,
      formulas: { I: fI, J: fJ, K: fK, L: fL }
    });
  }

  // 4. Đọc toàn bộ dữ liệu sheet 'Idol Data' & đối chiếu lệch tên
  const idolDataAudit = auditIdolDataMatches_(ss);
  const idolDataRecords = apiReadIdolDataRecords_(idolSheet);

  // 5. Đọc bảng nguồn IMPORTRANGE K10:N18 trong sheet DATA hiện tại (nếu có)
  const importSources = [];
  if (dataSheet) {
    try {
      const srcVals = dataSheet.getRange("K10:N18").getValues();
      for (let r = 0; r < srcVals.length; r++) {
        const teamLabel = String(srcVals[r][0] || "").trim();
        const urlOrId = String(srcVals[r][1] || "").trim();
        const tabName = String(srcVals[r][2] || "").trim();
        const note = String(srcVals[r][3] || "").trim();
        if (teamLabel || urlOrId || tabName) {
          importSources.push({
            row: 10 + r,
            team: teamLabel,
            sourceUrl: urlOrId,
            tabName: tabName,
            note: note
          });
        }
      }
    } catch (_) {}
  }

  return {
    spreadsheetId: ss.getId(),
    spreadsheetName: ss.getName(),
    spreadsheetUrl: ss.getUrl(),
    selectedMonth: selectedMonth,
    prevMonthSheet: prevMonthSheet,
    dataSheetName: dataSheetName,
    dataSheetExists: Boolean(dataSheet),
    idolDataSheetName: idolSheet ? idolSheet.getName() : "Idol Data",
    allSheets: allSheets,
    headersRow2: headersRow2,
    teams: teamsSummary,
    helperTable: helperVals.map(function(row, idx) {
      return {
        row: 4 + idx,
        sheetName: row[0],
        rangeStr: row[1],
        totalRowIdx: row[2],
        kpiRowIdx: row[3],
        formulaY: helperFormulas[idx][3]
      };
    }),
    colAudit: colAudit,
    dashboardRows: dashboardRows,
    totalRow: totalRowData,
    idolDataAudit: idolDataAudit,
    idolDataRecords: idolDataRecords,
    importSources: importSources
  };
}

function apiReadIdolDataRecords_(idolSheet) {
  if (!idolSheet) return { coTroLy: [], luuLuong: [] };
  const lastR = Math.max(idolSheet.getLastRow(), 3);
  const vals = idolSheet.getRange(3, 1, lastR - 2, 11).getValues();
  const tz = "Asia/Ho_Chi_Minh";
  const coTroLy = [];
  const luuLuong = [];

  const fmtDate = function(v) {
    if (v instanceof Date && !isNaN(v.getTime())) {
      return Utilities.formatDate(v, tz, "yyyy-MM-dd");
    }
    return String(v || "").trim();
  };

  let lastGroupL = "";
  let lastGroupR = "";

  for (let i = 0; i < vals.length; i++) {
    const r = i + 3;
    const gL = String(vals[i][0] || "").trim();
    if (gL) lastGroupL = gL;
    const nameL = String(vals[i][1] || "").trim();
    if (nameL) {
      coTroLy.push({
        table: "CO_TRO_LY",
        row: r,
        group: gL || lastGroupL,
        name: nameL,
        startDate: fmtDate(vals[i][2]),
        months: Number(vals[i][3]) || 0,
        kpi: Number(vals[i][4]) || 0
      });
    }

    const gR = String(vals[i][6] || "").trim();
    if (gR) lastGroupR = gR;
    const nameR = String(vals[i][7] || "").trim();
    if (nameR) {
      luuLuong.push({
        table: "LUU_LUONG",
        row: r,
        group: gR || lastGroupR,
        name: nameR,
        startDate: fmtDate(vals[i][8]),
        months: Number(vals[i][9]) || 0,
        kpi: Number(vals[i][10]) || 0
      });
    }
  }
  return { coTroLy: coTroLy, luuLuong: luuLuong };
}

// =====================================================================
// CÁC ACTION GHI & ĐỒNG BỘ TỪ WEBAPP
// =====================================================================

function apiRenameTeam_(ss, payload) {
  const slotId = String(payload.slotId || "").trim();
  const newName = String(payload.newName || "").trim().toUpperCase();
  return renameTeamSlot_(ss, slotId, newName, {
    syncDashboard: payload.syncDashboard !== false,
    syncCurrentData: payload.syncCurrentData !== false,
    syncIdolData: Boolean(payload.syncIdolData),
    syncTargetDb: payload.syncTargetDb !== false,
    month: payload.month || ""
  });
}

function apiSaveTeamConfigs_(ss, payload) {
  const items = Array.isArray(payload.teams) ? payload.teams : [];
  const monthVal = String(payload.month || "").trim();
  if (!items.length) throw new Error("Danh sách cấu hình nhóm trống.");

  const cfgSheet = getOrCreateTeamConfigSheet_(ss);
  const existingSlots = loadTeamSlotsConfig(ss);
  const byId = {};
  existingSlots.forEach(function(s) { byId[s.slotId] = s; });

  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  const activeMonth = monthVal || (dashSheet ? String(dashSheet.getRange("B1").getValue() || "").trim() : "");

  items.forEach(function(item, idx) {
    const slot = byId[item.slotId];
    if (!slot) return;
    const newName = String(item.name || slot.name).trim().toUpperCase();
    const newOrder = Number(item.displayOrder) || (idx + 1);
    const newTarget = Number(item.target) || 0;
    const newBasic = Number(item.basic) || 0;
    const newIdolGroup = String(item.idolDataGroup || newName).trim().toUpperCase();
    const aliases = Array.isArray(item.aliases)
      ? item.aliases.map(function(a) { return String(a || "").trim().toUpperCase(); }).filter(Boolean)
      : slot.aliases;

    if (normTeamKey_(newName) !== normTeamKey_(slot.name)) {
      renameTeamSlot_(ss, slot.slotId, newName, {
        syncDashboard: true,
        syncCurrentData: payload.syncCurrentData !== false,
        syncIdolData: Boolean(payload.syncIdolData),
        syncTargetDb: true,
        month: activeMonth
      });
    }

    cfgSheet.getRange(slot.rowIndex, 3).setValue(newOrder);
    cfgSheet.getRange(slot.rowIndex, 8).setValue(newTarget);
    cfgSheet.getRange(slot.rowIndex, 9).setValue(newBasic);
    cfgSheet.getRange(slot.rowIndex, 10).setValue(newIdolGroup);
    cfgSheet.getRange(slot.rowIndex, 11).setValue(aliases.join(", "));
    cfgSheet.getRange(slot.rowIndex, 12).setValue(item.active === false ? "HIDDEN" : "ACTIVE");

    if (activeMonth) {
      saveTeamKpi(ss, activeMonth, newName, newTarget, newBasic, slot.slotId);
    }

    // Cập nhật ngay cột F & G trên KPI_DASHBOARD nếu trùng nhóm
    if (dashSheet && dashSheet.getLastRow() >= 3) {
      const colC = dashSheet.getRange(3, 3, dashSheet.getLastRow() - 2, 1).getValues();
      for (let r = 0; r < colC.length; r++) {
        if (normTeamKey_(colC[r][0]) === normTeamKey_(newName)) {
          dashSheet.getRange(r + 3, 6).setValue(newTarget);
          dashSheet.getRange(r + 3, 7).setValue(newBasic);
          break;
        }
      }
    }
  });

  if (payload.runFullSync) {
    dongBoDashboardChuanDep(true);
  }
  return { savedCount: items.length, month: activeMonth };
}

function apiSyncSafe_(ss, payload) {
  if (payload && payload.month) {
    const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
    if (dashSheet) dashSheet.getRange("B1").setValue(String(payload.month).trim());
  }
  dongBoTenNhomVaCotLAnToan();
  return { mode: "SAFE_KEEP_IJK", ok: true };
}

function apiSyncFull_(ss, payload) {
  if (payload && payload.month) {
    const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
    if (dashSheet) dashSheet.getRange("B1").setValue(String(payload.month).trim());
  }
  dongBoDashboardChuanDep(true);
  return { mode: "FULL_SYNC", ok: true };
}

function apiSyncColumnLOnly_(ss) {
  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  if (!dashSheet) throw new Error("Không tìm thấy " + KPI_DASH_SHEET_NAME);
  const idolSheet = findIdolDataSheet_(ss);
  const idolSheetName = idolSheet ? idolSheet.getName() : "Idol Data";
  const lastRow = dashSheet.getLastRow();
  let updated = 0;

  if (lastRow >= 3) {
    const colC = dashSheet.getRange(3, 3, lastRow - 2, 1).getValues();
    const colH = dashSheet.getRange(3, 8, lastRow - 2, 1).getValues();
    for (let i = 0; i < colH.length; i++) {
      if (String(colC[i][0] || "").trim().toUpperCase() === "TOTAL") break;
      const idol = String(colH[i][0] || "").trim();
      if (!idol) continue;
      const r = i + 3;
      dashSheet.getRange("L" + r)
        .setFormula(buildColumnLFormula_(r, idolSheetName))
        .setNumberFormat('_(* #,##0_);_(* (#,##0);_(* "-"??_);_(@_)');
      updated++;
    }
  }
  return { updatedRows: updated, idolSheetName: idolSheetName };
}

function apiFixIdolDataName_(ss, payload) {
  const idolSheet = findIdolDataSheet_(ss);
  if (!idolSheet) throw new Error("Không tìm thấy sheet Idol Data");
  const row = Number(payload.row);
  const table = String(payload.table || "CO_TRO_LY").toUpperCase();
  const newName = String(payload.newName || "").trim();
  if (!row || row < 3 || !newName) throw new Error("Thiếu dòng hoặc tên Idol mới.");

  const nameCol = (table === "LUU_LUONG") ? 8 : 2; // Cột H hoặc Cột B
  const oldName = String(idolSheet.getRange(row, nameCol).getValue() || "").trim();
  idolSheet.getRange(row, nameCol).setValue(newName);
  return { row: row, table: table, oldName: oldName, newName: newName };
}

function apiUpsertIdolData_(ss, payload) {
  const idolSheet = findIdolDataSheet_(ss);
  if (!idolSheet) throw new Error("Không tìm thấy sheet Idol Data");

  const table = String(payload.table || "CO_TRO_LY").toUpperCase();
  const group = String(payload.group || "").trim().toUpperCase();
  const name = String(payload.name || "").trim();
  const startDateStr = String(payload.startDate || "").trim(); // YYYY-MM-DD
  if (!group || !name || !startDateStr) throw new Error("Vui lòng nhập đầy đủ Nhóm, Tên Idol và Ngày bắt đầu.");

  const m = startDateStr.match(/^(\d{4})-(\d{2})-(\d{2})$/);
  if (!m) throw new Error("Định dạng ngày phải là YYYY-MM-DD.");
  const dtObj = new Date(parseInt(m[1], 10), parseInt(m[2], 10) - 1, parseInt(m[3], 10));

  const isRight = table === "LUU_LUONG";
  const groupCol = isRight ? 7 : 1; // G hoặc A
  const nameCol = isRight ? 8 : 2;  // H hoặc B
  const dateCol = isRight ? 9 : 3;  // I hoặc C
  const monCol = isRight ? 10 : 4;  // J hoặc D
  const kpiCol = isRight ? 11 : 5;  // K hoặc E

  const lastR = Math.max(idolSheet.getLastRow(), 3);
  const existingNames = idolSheet.getRange(3, nameCol, lastR - 2, 1).getValues();
  let targetRow = -1;

  // Tìm nếu Idol đã tồn tại thì cập nhật, ngược lại chèn vào dòng trống đầu tiên của bảng đó
  for (let i = 0; i < existingNames.length; i++) {
    const val = String(existingNames[i][0] || "").trim();
    if (val && val.toUpperCase() === name.toUpperCase()) {
      targetRow = i + 3;
      break;
    }
  }
  if (targetRow === -1) {
    // Tìm dòng cuối cùng có dữ liệu của bảng này rồi + 1
    let maxUsed = 2;
    for (let i = 0; i < existingNames.length; i++) {
      if (String(existingNames[i][0] || "").trim()) maxUsed = i + 3;
    }
    targetRow = maxUsed + 1;
  }

  idolSheet.getRange(targetRow, groupCol).setValue(group);
  idolSheet.getRange(targetRow, nameCol).setValue(name);
  idolSheet.getRange(targetRow, dateCol).setValue(dtObj).setNumberFormat("dd/MM/yyyy");

  const dColLtr = colToA1(dateCol);
  const mColLtr = colToA1(monCol);
  idolSheet.getRange(targetRow, monCol)
    .setFormula('=IF(TRIM(' + dColLtr + targetRow + ')="","", DATEDIF(' + dColLtr + targetRow + ',TODAY(),"M")+1)');

  if (isRight) {
    idolSheet.getRange(targetRow, kpiCol)
      .setFormula('=IF(TRIM(' + mColLtr + targetRow + ')="","",IF(' + mColLtr + targetRow + '>=3,500000,IF(' + mColLtr + targetRow + '<=2,300000,"")))')
      .setNumberFormat("#,##0");
  } else {
    idolSheet.getRange(targetRow, kpiCol)
      .setFormula('=IF(TRIM(' + mColLtr + targetRow + ')="","",IF(' + mColLtr + targetRow + '>12,1000000,IF(' + mColLtr + targetRow + '>=6,800000,IF(' + mColLtr + targetRow + '>=3,500000,IF(' + mColLtr + targetRow + '=2,300000,IF(' + mColLtr + targetRow + '<=1,200000,""))))))')
      .setNumberFormat("#,##0");
  }

  return { row: targetRow, table: table, group: group, name: name, startDate: startDateStr };
}

function apiSwitchMonth_(ss, payload) {
  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  if (!dashSheet) throw new Error("Không tìm thấy " + KPI_DASH_SHEET_NAME);

  const curMonth = String(dashSheet.getRange("B1").getValue() || "").trim();
  let targetMonth = String(payload.targetMonth || "").trim();
  if (!targetMonth) {
    targetMonth = getNextMonthInfo(curMonth).formatted;
  }
  if (/^\d{1,2}\.\d{4}$/.test(targetMonth)) targetMonth = "T" + targetMonth;

  saveAllCurrentDashboardKpi(ss, dashSheet, curMonth);
  let archivedName = "";
  if (payload.archiveOld !== false && normalizeMonthKey(curMonth) !== normalizeMonthKey(targetMonth)) {
    const arch = archiveDashboardSheet(ss, curMonth);
    archivedName = arch ? arch.getName() : "";
  }

  let dataName = "DATA " + parseMonthYear(targetMonth).formatted;
  if (payload.cloneData !== false && !ss.getSheetByName(dataName)) {
    const newData = cloneDataSheetForNewMonth(ss, curMonth, targetMonth);
    dataName = newData ? newData.getName() : dataName;
  }

  dashSheet.getRange("B1").setValue(targetMonth);
  dongBoDashboardChuanDep(true);

  return {
    previousMonth: curMonth,
    newMonth: targetMonth,
    archivedSheet: archivedName,
    dataSheet: dataName
  };
}

function apiArchiveMonth_(ss, payload) {
  const dashSheet = ss.getSheetByName(KPI_DASH_SHEET_NAME);
  if (!dashSheet) throw new Error("Không tìm thấy " + KPI_DASH_SHEET_NAME);
  const curMonth = String((payload && payload.month) || dashSheet.getRange("B1").getValue() || "").trim();
  saveAllCurrentDashboardKpi(ss, dashSheet, curMonth);
  const arch = archiveDashboardSheet(ss, curMonth);
  return { month: curMonth, archivedSheet: arch ? arch.getName() : "" };
}

function apiUpdateImportSources_(ss, payload) {
  const monthVal = String(payload.month || "").trim();
  const rows = Array.isArray(payload.sources) ? payload.sources : [];
  const dataSheetName = "DATA " + parseMonthYear(monthVal).formatted;
  const dataSheet = ss.getSheetByName(dataSheetName);
  if (!dataSheet) throw new Error("Không tìm thấy sheet " + dataSheetName);

  rows.forEach(function(item) {
    const r = Number(item.row);
    if (!r || r < 10 || r > 20) return;
    if (item.team !== undefined) dataSheet.getRange(r, 11).setValue(String(item.team).trim());
    if (item.sourceUrl !== undefined) dataSheet.getRange(r, 12).setValue(String(item.sourceUrl).trim());
    if (item.tabName !== undefined) dataSheet.getRange(r, 13).setValue(String(item.tabName).trim());
    if (item.note !== undefined) dataSheet.getRange(r, 14).setValue(String(item.note).trim());
  });
  return { dataSheetName: dataSheetName, updated: rows.length };
}
