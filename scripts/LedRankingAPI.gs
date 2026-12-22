// =====================================================================
// PASSION STAR - LED TOP RANKING API (TỰ ĐỘNG QUÉT TẤT CẢ CÁC NHÓM)
// Dán vào Extensions -> Apps Script trong Google Sheet:
// ID: 1NCd7WbR982EDzdfJ7bDJzvxxeGDFffVUb9fKNPGeFBg
// Sau đó Deploy -> New deployment -> Web app -> Execute as: Me -> Who has access: Anyone
// =====================================================================

const LED_SPREADSHEET_ID = "1NCd7WbR982EDzdfJ7bDJzvxxeGDFffVUb9fKNPGeFBg";

function doGet(e) {
  const params = (e && e.parameter) ? e.parameter : {};
  const result = buildLedRankingResponse(params);
  const jsonText = JSON.stringify(result);

  // Hỗ trợ JSONP (?callback=...) để mở trực tiếp file HTML cục bộ hoặc trong Kommander Z1 không bị lỗi CORS
  if (params.callback) {
    const safeCb = String(params.callback).replace(/[^a-zA-Z0-9_$.]/g, "");
    return ContentService
      .createTextOutput(safeCb + "(" + jsonText + ");")
      .setMimeType(ContentService.MimeType.JAVASCRIPT);
  }

  return ContentService
    .createTextOutput(jsonText)
    .setMimeType(ContentService.MimeType.JSON);
}

function getTargetSpreadsheet_() {
  try {
    const active = SpreadsheetApp.getActiveSpreadsheet();
    if (active && active.getId() === LED_SPREADSHEET_ID) return active;
  } catch (_) {}
  return SpreadsheetApp.openById(LED_SPREADSHEET_ID);
}

function parseNumberCell_(val) {
  if (typeof val === "number") return isNaN(val) ? 0 : val;
  if (val === null || val === undefined) return 0;
  const cleaned = String(val).replace(/[^\d.-]/g, "");
  const num = parseFloat(cleaned);
  return isNaN(num) ? 0 : num;
}

function listDataSheets_(ss) {
  const sheets = ss.getSheets();
  const dataSheets = [];

  for (let i = 0; i < sheets.length; i++) {
    const name = sheets[i].getName().trim();
    const m = name.match(/^DATA\s*T?(\d{1,2})\.(\d{4})$/i);
    if (m) {
      const month = parseInt(m[1], 10);
      const year = parseInt(m[2], 10);
      dataSheets.push({
        name: sheets[i].getName(),
        month: month,
        year: year,
        sortKey: year * 100 + month,
        label: "Tháng " + month + "/" + year
      });
    }
  }

  dataSheets.sort(function (a, b) {
    return b.sortKey - a.sortKey;
  });
  return dataSheets;
}

function resolveDataSheet_(ss, params, availableSheets) {
  // 1. Ưu tiên tham số ?sheet=DATA T12.2026
  if (params && params.sheet) {
    const exact = ss.getSheetByName(String(params.sheet).trim());
    if (exact) return exact;
  }

  // 2. Tham số ?month=12.2026 hoặc ?month=T12.2026
  if (params && params.month) {
    const m = String(params.month).match(/T?(\d{1,2})[./-](\d{4})/);
    if (m) {
      const mm = parseInt(m[1], 10);
      const yyyy = parseInt(m[2], 10);
      const candidates = [
        "DATA T" + mm + "." + yyyy,
        "DATA T" + (mm < 10 ? "0" + mm : mm) + "." + yyyy,
        "DATA " + mm + "." + yyyy
      ];
      for (let i = 0; i < candidates.length; i++) {
        const s = ss.getSheetByName(candidates[i]);
        if (s) return s;
      }
    }
  }

  // 3. Tự động lấy tháng của NGÀY HÔM QUA theo giờ Việt Nam (tránh trống bảng vào ngày mùng 01 đầu tháng)
  const yesterdayDt = new Date(Date.now() - 24 * 60 * 60 * 1000);
  const yestMonthStr = Utilities.formatDate(yesterdayDt, "Asia/Ho_Chi_Minh", "M.yyyy");
  const nowStr = Utilities.formatDate(new Date(), "Asia/Ho_Chi_Minh", "M.yyyy");
  const curCandidates = [
    "DATA T" + yestMonthStr,
    "DATA " + yestMonthStr,
    "DATA T" + nowStr,
    "DATA " + nowStr
  ];
  for (let i = 0; i < curCandidates.length; i++) {
    const s = ss.getSheetByName(curCandidates[i]);
    if (s) return s;
  }

  // 4. Kiểm tra ô B1 của KPI_DASHBOARD
  const dash = ss.getSheetByName("KPI_DASHBOARD");
  if (dash) {
    const b1 = String(dash.getRange("B1").getDisplayValue() || "").trim();
    if (b1) {
      const fromDash = ss.getSheetByName("DATA " + b1) || ss.getSheetByName(b1);
      if (fromDash) return fromDash;
    }
  }

  // 5. Dự phòng: lấy sheet DATA tháng mới nhất
  if (availableSheets.length > 0) {
    return ss.getSheetByName(availableSheets[0].name);
  }

  return ss.getSheets()[0];
}

function detectTeamName_(values, dateRow, dateCol, maxCols) {
  // Tìm tên nhóm ở 1-3 dòng ngay phía trên ô DATE (từ cột dateCol sang phải tối đa 5 cột)
  for (let up = 1; up <= 3; up++) {
    const r = dateRow - up;
    if (r < 0) break;
    for (let offset = 0; offset <= 5; offset++) {
      const c = dateCol + offset;
      if (c >= maxCols) break;
      const raw = String(values[r][c] || "").trim();
      if (!raw) continue;
      const upper = raw.toUpperCase();
      if (
        upper === "DATE" ||
        upper === "TOTAL" ||
        upper === "KPI" ||
        upper === "NEED" ||
        /^\d+$/.test(upper)
      ) {
        continue;
      }
      return raw;
    }
  }
  return "NHÓM " + (dateRow + 1) + "_" + (dateCol + 1);
}

function parseSheetMonthYear_(sheetName) {
  const m = String(sheetName || "").trim().match(/^DATA\s*T?(\d{1,2})\.(\d{4})$/i);
  if (m) {
    return { month: parseInt(m[1], 10), year: parseInt(m[2], 10) };
  }
  const now = new Date();
  return {
    month: parseInt(Utilities.formatDate(now, "Asia/Ho_Chi_Minh", "M"), 10),
    year: parseInt(Utilities.formatDate(now, "Asia/Ho_Chi_Minh", "yyyy"), 10)
  };
}

function resolveTargetDate_(params) {
  const tz = "Asia/Ho_Chi_Minh";
  // Mặc định lấy NGÀY HÔM QUA (trừ 1 ngày theo giờ Việt Nam)
  const baseDate = new Date(Date.now() - 24 * 60 * 60 * 1000);
  let day = parseInt(Utilities.formatDate(baseDate, tz, "d"), 10);
  let month = parseInt(Utilities.formatDate(baseDate, tz, "M"), 10);
  let year = parseInt(Utilities.formatDate(baseDate, tz, "yyyy"), 10);

  if (params && params.date) {
    const raw = String(params.date).trim();
    let m = raw.match(/^(\d{4})[-/.](\d{1,2})[-/.](\d{1,2})$/);
    if (m) {
      year = parseInt(m[1], 10);
      month = parseInt(m[2], 10);
      day = parseInt(m[3], 10);
    } else {
      m = raw.match(/^(\d{1,2})[-/.](\d{1,2})(?:[-/.](\d{2,4}))?$/);
      if (m) {
        day = parseInt(m[1], 10);
        month = parseInt(m[2], 10);
        if (m[3]) {
          const yNum = parseInt(m[3], 10);
          year = yNum < 100 ? (2000 + yNum) : yNum;
        }
      }
    }
  } else if (params && params.day) {
    const dNum = parseInt(String(params.day).trim(), 10);
    if (dNum >= 1 && dNum <= 31) day = dNum;
  }

  const dd = (day < 10 ? "0" : "") + day;
  const mm = (month < 10 ? "0" : "") + month;
  return {
    day: day,
    month: month,
    year: year,
    dateStr: dd + "/" + mm + "/" + year,
    shortStr: dd + "/" + mm
  };
}

function extractCellDateParts_(rawVal, dispVal, sheetMonth, sheetYear) {
  const tz = "Asia/Ho_Chi_Minh";
  if (rawVal instanceof Date && !isNaN(rawVal.getTime())) {
    return {
      day: parseInt(Utilities.formatDate(rawVal, tz, "d"), 10),
      month: parseInt(Utilities.formatDate(rawVal, tz, "M"), 10),
      year: parseInt(Utilities.formatDate(rawVal, tz, "yyyy"), 10)
    };
  }
  if (typeof rawVal === "number" && rawVal >= 1 && rawVal <= 31 && Math.floor(rawVal) === rawVal) {
    return { day: rawVal, month: sheetMonth, year: sheetYear };
  }

  const str = String(dispVal || rawVal || "").trim();
  if (!str) return null;

  // YYYY-MM-DD hoặc YYYY/MM/DD
  let m = str.match(/^(\d{4})[-/.](\d{1,2})[-/.](\d{1,2})/);
  if (m) {
    return { year: parseInt(m[1], 10), month: parseInt(m[2], 10), day: parseInt(m[3], 10) };
  }

  // DD/MM/YYYY hoặc DD/MM (tự xử lý nếu sheet hiển thị MM/DD/YYYY)
  m = str.match(/^(\d{1,2})[-/.](\d{1,2})(?:[-/.](\d{2,4}))?/);
  if (m) {
    let a = parseInt(m[1], 10);
    let b = parseInt(m[2], 10);
    let y = m[3] ? parseInt(m[3], 10) : sheetYear;
    if (y < 100) y += 2000;
    // Nếu số đầu là tháng của sheet và số thứ hai khác tháng của sheet (kiểu Mỹ M/d/yyyy)
    if (sheetMonth && a === sheetMonth && b !== sheetMonth && b >= 1 && b <= 31 && a <= 12) {
      // Chỉ đảo nếu b > 12 (chắc chắn b là ngày)
      if (b > 12) return { day: b, month: a, year: y };
    }
    if (a > 12 && b <= 12) return { day: a, month: b, year: y };
    if (b > 12 && a <= 12) return { day: b, month: a, year: y };
    return { day: a, month: b, year: y };
  }

  // Số ngày thuần (ví dụ "22" hoặc "Ngày 22")
  m = str.match(/^(?:NG[ÀA]Y\s*)?(\d{1,2})$/i);
  if (m) {
    const dOnly = parseInt(m[1], 10);
    if (dOnly >= 1 && dOnly <= 31) {
      return { day: dOnly, month: sheetMonth, year: sheetYear };
    }
  }
  return null;
}

function findDateRowInTable_(values, displayValues, dateRow, dateCol, totalRow, targetDate, sheetMonth, sheetYear) {
  let exactRow = -1;
  let dayFallbackRow = -1;

  for (let rr = dateRow + 1; rr < totalRow; rr++) {
    let rawVal = values[rr][dateCol];
    let dispVal = displayValues[rr] ? displayValues[rr][dateCol] : "";
    if ((rawVal === "" || rawVal === null || rawVal === undefined) && !String(dispVal || "").trim() && dateCol !== 0) {
      rawVal = values[rr][0];
      dispVal = displayValues[rr] ? displayValues[rr][0] : "";
    }

    const parts = extractCellDateParts_(rawVal, dispVal, sheetMonth, sheetYear);
    if (!parts) continue;

    if (parts.day === targetDate.day && parts.month === targetDate.month && parts.year === targetDate.year) {
      exactRow = rr;
      break;
    }
    if (dayFallbackRow === -1 && parts.day === targetDate.day && (!parts.month || parts.month === sheetMonth)) {
      dayFallbackRow = rr;
    }
  }

  return exactRow !== -1 ? exactRow : dayFallbackRow;
}

function scanAllTablesFromSheet_(sheet, targetDate) {
  const dataRange = sheet.getDataRange();
  const values = dataRange.getValues();
  const displayValues = dataRange.getDisplayValues();
  const numRows = values.length;
  if (numRows === 0) return { teams: [], idols: [], dailyIdols: [], todayFoundTables: 0 };
  const numCols = values[0].length;
  const sheetMY = parseSheetMonthYear_(sheet.getName());

  const teams = [];
  const idols = [];
  const dailyIdols = [];
  let todayFoundTables = 0;

  for (let r = 0; r < numRows; r++) {
    for (let c = 0; c < numCols; c++) {
      const cell = String(values[r][c] || "").trim().toUpperCase();
      if (cell !== "DATE") continue;

      // Tìm dòng TOTAL của bảng này (quét xuống dưới, dừng nếu gặp bảng DATE khác)
      let totalRow = -1;
      let kpiRow = -1;
      for (let rr = r + 1; rr < Math.min(numRows, r + 45); rr++) {
        const label = String(values[rr][c] || "").trim().toUpperCase();
        if (label === "DATE") break;
        if (label === "TOTAL" && totalRow === -1) {
          totalRow = rr;
        } else if (label === "KPI" && kpiRow === -1 && totalRow !== -1) {
          kpiRow = rr;
          break;
        }
      }

      // Không có dòng TOTAL => không phải bảng KPI hợp lệ
      if (totalRow === -1) continue;

      // Tìm dòng ngày hôm qua trong bảng này
      const todayRow = targetDate
        ? findDateRowInTable_(values, displayValues, r, c, totalRow, targetDate, sheetMY.month, sheetMY.year)
        : -1;
      if (todayRow !== -1) todayFoundTables++;

      const teamName = detectTeamName_(values, r, c, numCols);
      const teamIdols = [];
      let emptyStreak = 0;
      let teamTotal = 0;
      let teamDailyTotal = 0;
      let foundTotalCol = false;

      // Quét các cột Idol sang phải từ c + 1 cho tới cột TOTAL
      for (let cc = c + 1; cc < numCols; cc++) {
        const headerRaw = String(values[r][cc] || "").trim();
        const headerUpper = headerRaw.toUpperCase();

        if (headerUpper === "DATE") break;
        if (headerUpper === "TOTAL") {
          teamTotal = parseNumberCell_(values[totalRow][cc]);
          if (todayRow !== -1) teamDailyTotal = parseNumberCell_(values[todayRow][cc]);
          foundTotalCol = true;
          break;
        }

        if (!headerRaw) {
          emptyStreak++;
          // Cho phép tối đa 4 cột đệm trống trước cột TOTAL
          if (emptyStreak >= 5) break;
          continue;
        }

        emptyStreak = 0;

        // Bỏ qua cột tiêu đề rác không phải tên Idol
        if (
          headerUpper === "STT" ||
          headerUpper === "NO" ||
          headerUpper === "KPI" ||
          headerUpper === "NEED" ||
          headerUpper === "NOTE"
        ) {
          continue;
        }

        const totalVal = parseNumberCell_(values[totalRow][cc]);
        const dailyVal = (todayRow !== -1) ? parseNumberCell_(values[todayRow][cc]) : 0;
        const kpiVal = (kpiRow !== -1) ? parseNumberCell_(values[kpiRow][cc]) : 0;
        const pct = kpiVal > 0 ? Math.round((totalVal / kpiVal) * 1000) / 10 : 0;

        const idolObj = {
          name: headerRaw,
          team: teamName,
          total: Math.round(totalVal),
          daily: Math.round(dailyVal),
          kpi: Math.round(kpiVal),
          percent: pct
        };

        const dailyObj = {
          name: headerRaw,
          team: teamName,
          total: Math.round(dailyVal),
          daily: Math.round(dailyVal),
          monthTotal: Math.round(totalVal),
          kpi: Math.round(kpiVal),
          percent: pct
        };

        teamIdols.push(idolObj);
        idols.push(idolObj);
        dailyIdols.push(dailyObj);
      }

      if (!foundTotalCol) {
        teamTotal = teamIdols.reduce(function (sum, item) {
          return sum + item.total;
        }, 0);
        teamDailyTotal = teamIdols.reduce(function (sum, item) {
          return sum + item.daily;
        }, 0);
      }

      if (teamIdols.length > 0) {
        teams.push({
          name: teamName,
          idolCount: teamIdols.length,
          total: Math.round(teamTotal),
          dailyTotal: Math.round(teamDailyTotal),
          todayRow: todayRow !== -1 ? (todayRow + 1) : -1,
          anchorRow: r + 1,
          anchorCol: c + 1
        });
      }
    }
  }

  // 1. Sắp xếp toàn bộ Idol từ cao xuống thấp theo dòng TOTAL (cả tháng)
  idols.sort(function (a, b) {
    if (b.total !== a.total) return b.total - a.total;
    return a.name.localeCompare(b.name);
  });
  for (let i = 0; i < idols.length; i++) {
    idols[i].rank = i + 1;
  }

  // 2. Sắp xếp toàn bộ Idol từ cao xuống thấp theo dòng NGÀY HÔM QUA
  dailyIdols.sort(function (a, b) {
    if (b.daily !== a.daily) return b.daily - a.daily;
    if (b.monthTotal !== a.monthTotal) return b.monthTotal - a.monthTotal;
    return a.name.localeCompare(b.name);
  });
  for (let j = 0; j < dailyIdols.length; j++) {
    dailyIdols[j].rank = j + 1;
  }

  return {
    teams: teams,
    idols: idols,
    dailyIdols: dailyIdols,
    todayFoundTables: todayFoundTables
  };
}

function buildLedRankingResponse(params) {
  try {
    const ss = getTargetSpreadsheet_();
    const availableSheets = listDataSheets_(ss);
    const sheet = resolveDataSheet_(ss, params, availableSheets);
    if (!sheet) {
      return { status: "error", message: "Không tìm thấy sheet dữ liệu nào." };
    }

    const targetDate = resolveTargetDate_(params);
    const scanned = scanAllTablesFromSheet_(sheet, targetDate);
    const ranking = scanned.idols;
    const top15 = ranking.slice(0, 15);
    const others = ranking.slice(15);

    const dailyRanking = scanned.dailyIdols;
    const dailyTop15 = dailyRanking.slice(0, 15);
    const dailyOthers = dailyRanking.slice(15);

    return {
      status: "success",
      spreadsheetId: ss.getId(),
      spreadsheetName: ss.getName(),
      sheetName: sheet.getName(),
      availableSheets: availableSheets,
      updatedAt: Utilities.formatDate(new Date(), "Asia/Ho_Chi_Minh", "dd/MM/yyyy HH:mm:ss"),
      todayDate: targetDate.dateStr,
      todayShort: targetDate.shortStr,
      todayFoundTables: scanned.todayFoundTables,
      teamCount: scanned.teams.length,
      idolCount: ranking.length,
      teams: scanned.teams,
      top15: top15,
      others: others,
      ranking: ranking,
      dailyTop15: dailyTop15,
      dailyOthers: dailyOthers,
      dailyRanking: dailyRanking
    };
  } catch (err) {
    return {
      status: "error",
      message: err && err.message ? err.message : String(err)
    };
  }
}

// Hàm chạy thử nhanh ngay trong trình soạn thảo Apps Script (Run -> testLedRanking)
function testLedRanking() {
  const res = buildLedRankingResponse({});
  Logger.log("Sheet: " + res.sheetName + " | Ngày hôm qua: " + res.todayDate + " (khớp " + res.todayFoundTables + "/" + res.teamCount + " bảng) | Tổng Idol: " + res.idolCount);
  Logger.log("Top 15 HÔM QUA: " + JSON.stringify(res.dailyTop15));
  Logger.log("Top 15 THÁNG: " + JSON.stringify(res.top15));
}
