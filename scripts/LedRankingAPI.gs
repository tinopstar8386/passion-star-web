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

  // 3. Tự động lấy tháng hiện tại theo giờ Việt Nam
  const nowStr = Utilities.formatDate(new Date(), "Asia/Ho_Chi_Minh", "M.yyyy");
  const curCandidates = ["DATA T" + nowStr, "DATA " + nowStr];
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

function scanAllTablesFromSheet_(sheet) {
  const values = sheet.getDataRange().getValues();
  const numRows = values.length;
  if (numRows === 0) return { teams: [], idols: [] };
  const numCols = values[0].length;

  const teams = [];
  const idols = [];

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

      const teamName = detectTeamName_(values, r, c, numCols);
      const teamIdols = [];
      let emptyStreak = 0;
      let teamTotal = 0;
      let foundTotalCol = false;

      // Quét các cột Idol sang phải từ c + 1 cho tới cột TOTAL
      for (let cc = c + 1; cc < numCols; cc++) {
        const headerRaw = String(values[r][cc] || "").trim();
        const headerUpper = headerRaw.toUpperCase();

        if (headerUpper === "DATE") break;
        if (headerUpper === "TOTAL") {
          teamTotal = parseNumberCell_(values[totalRow][cc]);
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
        const kpiVal = (kpiRow !== -1) ? parseNumberCell_(values[kpiRow][cc]) : 0;
        const pct = kpiVal > 0 ? Math.round((totalVal / kpiVal) * 1000) / 10 : 0;

        const idolObj = {
          name: headerRaw,
          team: teamName,
          total: Math.round(totalVal),
          kpi: Math.round(kpiVal),
          percent: pct
        };

        teamIdols.push(idolObj);
        idols.push(idolObj);
      }

      if (!foundTotalCol) {
        teamTotal = teamIdols.reduce(function (sum, item) {
          return sum + item.total;
        }, 0);
      }

      if (teamIdols.length > 0) {
        teams.push({
          name: teamName,
          idolCount: teamIdols.length,
          total: Math.round(teamTotal),
          anchorRow: r + 1,
          anchorCol: c + 1
        });
      }
    }
  }

  // Sắp xếp toàn bộ Idol từ cao xuống thấp theo dòng TOTAL
  idols.sort(function (a, b) {
    if (b.total !== a.total) return b.total - a.total;
    return a.name.localeCompare(b.name);
  });

  for (let i = 0; i < idols.length; i++) {
    idols[i].rank = i + 1;
  }

  return { teams: teams, idols: idols };
}

function buildLedRankingResponse(params) {
  try {
    const ss = getTargetSpreadsheet_();
    const availableSheets = listDataSheets_(ss);
    const sheet = resolveDataSheet_(ss, params, availableSheets);
    if (!sheet) {
      return { status: "error", message: "Không tìm thấy sheet dữ liệu nào." };
    }

    const scanned = scanAllTablesFromSheet_(sheet);
    const ranking = scanned.idols;
    const top15 = ranking.slice(0, 15);
    const others = ranking.slice(15);

    return {
      status: "success",
      spreadsheetId: ss.getId(),
      spreadsheetName: ss.getName(),
      sheetName: sheet.getName(),
      availableSheets: availableSheets,
      updatedAt: Utilities.formatDate(new Date(), "Asia/Ho_Chi_Minh", "dd/MM/yyyy HH:mm:ss"),
      teamCount: scanned.teams.length,
      idolCount: ranking.length,
      teams: scanned.teams,
      top15: top15,
      others: others,
      ranking: ranking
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
  Logger.log("Sheet: " + res.sheetName + " | Số nhóm: " + res.teamCount + " | Tổng Idol: " + res.idolCount);
  Logger.log("Các nhóm tìm thấy: " + JSON.stringify(res.teams));
  Logger.log("Top 15: " + JSON.stringify(res.top15));
}
