// =====================================================================
// PASSION STAR - GOOGLE APPS SCRIPT WEB APP DỊCH VỤ 2FA & QUẢN LÝ TÀI KHOẢN
// File: scripts/2FA_Service.gs
// SPREADSHEET ID: 1YzG8IsQnJ8sKMovRxj2XmL3Xb7SU9SByjTHET6eYk1w
// =====================================================================
// HƯỚNG DẪN CẬP NHẬT TRÊN GOOGLE SHEETS:
// 1. Mở trang tính: https://docs.google.com/spreadsheets/d/1YzG8IsQnJ8sKMovRxj2XmL3Xb7SU9SByjTHET6eYk1w/edit
// 2. Vào Tiện ích mở rộng (Extensions) > Apps Script.
// 3. Dán toàn bộ nội dung file này vào file Code.gs (hoặc tạo file mới 2FA_Service.gs).
// 4. Nhấn nút "Triển khai" (Deploy) > "Quản lý bản triển khai" (Manage deployments).
// 5. Chọn icon Bút chì (Chỉnh sửa) > Phiên bản (Version) chọn "Phiên bản mới" (New version) > Nhấn "Triển khai" (Deploy).
// =====================================================================

const SPREADSHEET_ID = "1YzG8IsQnJ8sKMovRxj2XmL3Xb7SU9SByjTHET6eYk1w";
const VALID_AUTH_HASH = "11fbfb0a6a696da38da248f9568be2c32c43bd89812696fccc1d068ba41b8bf5";

function getMasterSpreadsheet() {
  try {
    return SpreadsheetApp.getActiveSpreadsheet() || SpreadsheetApp.openById(SPREADSHEET_ID);
  } catch (e) {
    return SpreadsheetApp.openById(SPREADSHEET_ID);
  }
}

/**
 * Xử lý yêu cầu HTTP POST (chính) từ Web App
 */
function doPost(e) {
  return handleAppScriptRequest(e);
}

/**
 * Xử lý yêu cầu HTTP GET (dự phòng JSONP cho Mobile)
 */
function doGet(e) {
  return handleAppScriptRequest(e);
}

function handleAppScriptRequest(e) {
  let action = "";
  let payload = {};
  let callback = "";

  try {
    if (e && e.parameter && e.parameter.callback) {
      callback = e.parameter.callback;
    }
    if (e && e.parameter && e.parameter.req) {
      const parsed = JSON.parse(decodeURIComponent(e.parameter.req));
      action = parsed.action;
      payload = parsed.payload || {};
    } else if (e && e.postData && e.postData.contents) {
      const parsed = JSON.parse(e.postData.contents);
      action = parsed.action;
      payload = parsed.payload || {};
    }

    // Xác thực bắt buộc bằng SHA-256 hash cho mọi tác vụ (chống truy cập trái phép)
    if (!payload || String(payload.pass || "").trim() !== VALID_AUTH_HASH) {
      throw new Error("AUTH_FAILED: Từ chối truy cập do sai mật mã xác thực.");
    }

    let resultData = null;

    switch (action) {
      case "getSheetData":
        resultData = getSheetData(payload.sheetName || "Passion Star");
        break;

      case "getConfigDevices":
        resultData = getConfigDevices();
        break;

      case "updateDeviceToMasterSheet":
        resultData = updateDeviceToMasterSheet(
          payload.targetEmail,
          payload.targetTiktok,
          payload.targetName,
          payload.newDeviceString,
          payload.sheetName
        );
        break;

      case "updateTiktokIdToMasterSheet":
        resultData = updateTiktokIdToMasterSheet(
          payload.targetEmail,
          payload.targetName,
          payload.newTiktokId,
          payload.sheetName
        );
        break;

      case "getEmailVerificationCode":
        resultData = getEmailVerificationCode(payload.targetEmail);
        break;

      case "checkEmailForwardStatus":
        resultData = checkEmailForwardStatus(payload.targetEmail);
        break;

      case "getLatestLoginDevice":
        resultData = getLatestLoginDevice(
          payload.targetEmail,
          payload.targetTiktok,
          payload.targetName,
          payload.maxAgeMinutes,
          payload.afterTimestamp,
          payload.excludeMsgIds
        );
        break;

      case "logDeviceAction":
        resultData = logDeviceAction(payload.account, payload.actionType, payload.device);
        break;

      case "saveColumnWidths":
        resultData = saveColumnWidths(payload.widths);
        break;

      case "getColumnWidths":
        resultData = getColumnWidths();
        break;

      default:
        resultData = getSheetData("Passion Star");
        break;
    }

    const responseObj = { status: "success", data: resultData };
    if (callback) {
      return ContentService.createTextOutput(callback + "(" + JSON.stringify(responseObj) + ");")
        .setMimeType(ContentService.MimeType.JAVASCRIPT);
    }
    return ContentService.createTextOutput(JSON.stringify(responseObj))
      .setMimeType(ContentService.MimeType.JSON);

  } catch (err) {
    const errObj = { status: "error", message: err.toString() };
    if (callback) {
      return ContentService.createTextOutput(callback + "(" + JSON.stringify(errObj) + ");")
        .setMimeType(ContentService.MimeType.JAVASCRIPT);
    }
    return ContentService.createTextOutput(JSON.stringify(errObj))
      .setMimeType(ContentService.MimeType.JSON);
  }
}

/**
 * =========================================================================
 * BỘ PHÂN TÍCH & TRÍCH XUẤT DỮ LIỆU ĐỘNG 6 VÙNG THEO QUY TẮC PHÂN CHIA CHUẨN
 * =========================================================================
 * 1. Idol team: Vùng A51:J93, Dòng 50 là tiêu đề cột. Tự động co giãn khi thêm/xóa dòng, kết thúc tại tiêu đề Velion.
 * 2. Velion: Vùng A96:J105, kết thúc tại tiêu đề Prime Radiant.
 * 3. Prime Radiant: Vùng A108:J120, kết thúc tại tiêu đề Passion Star.
 * 4. Passion Star: Vùng A123:J145, kết thúc tại ô "End Data".
 * 5. Acc Idol mới: Vùng M51:U69, kết thúc tại ô "Account on Agency" ở cột M.
 * 6. Acc Idol Retire: Vùng W3:AN106 gồm 2 cột song song (W:AE và AF:AN).
 */
function resolveTkhoanSectionBounds(values) {
  const numRows = values.length;
  let idolTeamHeaderRow = -1;     // Dòng header "TEAM | Email..." của Idol Team (~ row 50)
  let velionTitleRow = -1;        // Dòng tiêu đề "Velion Agency..." (~ row 94)
  let primeRadiantTitleRow = -1;  // Dòng tiêu đề "Prime Radiant Agency..." (~ row 106)
  let passionTitleRow = -1;       // Dòng tiêu đề "Passion Agency..." (~ row 121)
  let endDataRow = -1;            // Dòng kết thúc Passion Star "End Data" (~ row 146)
  let accMoiStartRow = -1;        // Dòng bắt đầu Acc Idol mới (~ row 51)
  let accMoiEndRow = -1;          // Dòng kết thúc Acc Idol mới "Account on Agency" (~ row 70)

  for (let i = 0; i < numRows; i++) {
    const colA = (values[i][0] || "").toString().trim();
    const colB = (values[i][1] || "").toString().trim();
    const colM = values[i].length > 12 ? (values[i][12] || "").toString().trim() : "";

    const aLower = colA.toLowerCase();
    const bLower = colB.toLowerCase();
    const mLower = colM.toLowerCase();

    // 1. Mốc Idol Team (tìm tiêu đề IDOL TEAM hoặc hàng header TEAM + Email)
    if (aLower.includes("idol team") || (colA === "TEAM" && bLower.includes("email") && idolTeamHeaderRow === -1)) {
      if (aLower.includes("idol team") && i + 1 < numRows && (values[i + 1][0] || "").toString().trim() === "TEAM") {
        idolTeamHeaderRow = i + 1;
      } else if (idolTeamHeaderRow === -1) {
        idolTeamHeaderRow = i;
      }
    }

    // 2. Mốc Velion (Dòng 94)
    if (aLower.includes("velion")) {
      velionTitleRow = i;
    }

    // 3. Mốc Prime Radiant (Dòng 106)
    if (aLower.includes("prime radiant")) {
      primeRadiantTitleRow = i;
    }

    // 4. Mốc Passion Star (Dòng 121)
    if (aLower.includes("passion agency") || (aLower.includes("passion") && !aLower.includes("idol") && !aLower.includes("prime") && passionTitleRow === -1 && i > 110)) {
      passionTitleRow = i;
    }

    // 5. Mốc End Data của Passion Star (Dòng 146)
    if (aLower.includes("end data") || aLower === "end" || (aLower.startsWith("end") && i > 130)) {
      endDataRow = i;
    }

    // 6. Mốc Acc Idol mới (Cột M — quét động mọi vị trí, không giới hạn cứng dòng 40-55)
    if (!mLower.includes("@")) {
      const colP = values[i].length > 15 ? (values[i][15] || "").toString().trim().toLowerCase() : "";
      const isAccMoiTitle = mLower.includes("tk idol waiting") || mLower.includes("acc idol mới") || mLower.includes("acc idol moi") || mLower === "idol mới" || mLower === "idol moi";
      const isAccMoiColHeader = (mLower === "email" || mLower.includes("email đăng nhập") || mLower === "outlook") &&
                                (accMoiStartRow !== -1 || colP.includes("idol") || colP.includes("user") || (i >= 35 && i <= 80));
      if (isAccMoiTitle || isAccMoiColHeader) {
        accMoiStartRow = i + 1;
      }
    }

    // 7. Mốc kết thúc Acc Idol mới (Cột M — chỉ tính sau mốc bắt đầu để không chặn nhầm)
    if (!mLower.includes("@") && (mLower.includes("account on") || mLower.includes("angecy") || mLower.includes("agency") || (mLower.includes("end data") && accMoiStartRow !== -1))) {
      if (accMoiEndRow === -1 && ((accMoiStartRow !== -1 && i > accMoiStartRow) || (accMoiStartRow === -1 && i >= 55))) {
        accMoiEndRow = i;
      }
    }
  }

  // Fallback an toàn nếu vị trí không tìm thấy do format thay đổi
  if (idolTeamHeaderRow === -1) idolTeamHeaderRow = 49; // Row 50
  if (velionTitleRow === -1) velionTitleRow = 93;        // Row 94
  if (primeRadiantTitleRow === -1) primeRadiantTitleRow = 105; // Row 106
  if (passionTitleRow === -1) passionTitleRow = 120;     // Row 121
  if (endDataRow === -1) endDataRow = Math.min(passionTitleRow + 26, numRows);

  const sectionMarkers = [velionTitleRow, primeRadiantTitleRow, passionTitleRow, endDataRow]
    .filter(idx => idx >= 0)
    .sort((a, b) => a - b);

  function getNextBoundary(afterIdx, fallbackEnd) {
    for (let k = 0; k < sectionMarkers.length; k++) {
      if (sectionMarkers[k] > afterIdx) return sectionMarkers[k];
    }
    return fallbackEnd;
  }

  let velionStart = velionTitleRow + 1;
  if (velionStart < numRows && (values[velionStart][0] || "").toString().trim().toUpperCase() === "TEAM") {
    velionStart++;
  }

  let primeStart = primeRadiantTitleRow + 1;
  if (primeStart < numRows && (values[primeStart][0] || "").toString().trim().toUpperCase() === "TEAM") {
    primeStart++;
  }

  let passionStart = passionTitleRow + 1;
  while (passionStart < numRows && (!(values[passionStart][1] || "").toString().trim() && !(values[passionStart][0] || "").toString().trim())) {
    passionStart++;
  }
  if (passionStart < numRows && (values[passionStart][0] || "").toString().trim().toUpperCase() === "TEAM") {
    passionStart++;
  }

  const idolStart = idolTeamHeaderRow + 1;
  const idolEnd = getNextBoundary(idolTeamHeaderRow, velionTitleRow);
  const velionEnd = getNextBoundary(velionTitleRow, primeRadiantTitleRow);
  const primeEnd = getNextBoundary(primeRadiantTitleRow, passionTitleRow);
  const passionEnd = getNextBoundary(passionTitleRow, endDataRow > passionStart ? endDataRow : Math.min(passionStart + 25, numRows));

  return {
    numRows,
    idolTeamHeaderRow,
    velionTitleRow,
    primeRadiantTitleRow,
    passionTitleRow,
    endDataRow,
    accMoiStartRow,
    accMoiEndRow,
    mainDataStart: Math.min(idolStart, velionStart, primeStart, passionStart),
    idolTeam: { start: idolStart, end: idolEnd },
    velion: { start: velionStart, end: velionEnd },
    primeRadiant: { start: primeStart, end: primeEnd },
    passionStar: { start: passionStart, end: passionEnd }
  };
}

function getSheetData(sheetName) {
  const ss = getMasterSpreadsheet();
  const sheet = ss.getSheetByName("Tkhoan");
  if (!sheet) throw new Error("Không tìm thấy trang tính 'Tkhoan' trong bảng tính.");

  const values = sheet.getDataRange().getValues();
  const bounds = resolveTkhoanSectionBounds(values);
  const {
    numRows,
    idolTeamHeaderRow,
    velionTitleRow,
    primeRadiantTitleRow,
    passionTitleRow,
    endDataRow,
    accMoiStartRow,
    accMoiEndRow
  } = bounds;

  // Chuẩn hóa tên tab truy vấn
  const tab = (sheetName || "Passion Star").toString().trim();
  const normTab = tab.toLowerCase();

  // =========================================================================
  // XỬ LÝ TRẢ VỀ THEO TỪNG TAB YÊU CẦU
  // =========================================================================

  // 1. IDOL TEAM (Vùng chính A51:J93, từ sau header đến trước Velion)
  if (normTab.includes("idol team") || normTab === "idol") {
    const list = [];
    let currentTeam = "";
    const startIdx = bounds.idolTeam.start;
    const endIdx = bounds.idolTeam.end;

    for (let i = startIdx; i < endIdx && i < numRows; i++) {
      const row = values[i];
      const teamCell = (row[0] || "").toString().trim();
      const email = (row[1] || "").toString().trim();
      const passEmail = (row[2] || "").toString().trim();
      const passTiktok = (row[3] || "").toString().trim();
      const tenIdol = (row[4] || "").toString().trim();
      const tiktokId = (row[5] || "").toString().trim();
      const thietBiIdol = (row[6] || "").toString().trim();
      const thietBiTroLi = (row[7] || "").toString().trim();
      const daiLi = (row[8] || "").toString().trim();
      const key2fa = (row[9] || "").toString().trim();

      // Cập nhật fill-down team khi ô team không rỗng
      if (teamCell && teamCell.toUpperCase() !== "TEAM") {
        currentTeam = teamCell;
      }

      // Bỏ qua dòng rỗng hoặc dòng header thừa
      if (!email && !tenIdol) continue;
      if (email.toLowerCase().includes("email") || tenIdol.toLowerCase().includes("tên idol")) continue;

      list.push({
        team: currentTeam || teamCell || "Idol Team",
        email: email,
        passEmail: passEmail,
        passTiktok: passTiktok,
        tenIdol: tenIdol,
        tiktokId: tiktokId,
        thietBiIdol: thietBiIdol,
        thietBiTroLi: thietBiTroLi,
        daiLi: daiLi || "Passion",
        key2fa: key2fa
      });
    }
    return list;
  }

  // 2. VELION / VELION TECHNOLOGIES (Vùng A96:J105, từ sau header đến trước Prime Radiant)
  if (normTab.includes("velion")) {
    const list = [];
    const startIdx = bounds.velion.start;
    const endIdx = bounds.velion.end;

    for (let i = startIdx; i < endIdx && i < numRows; i++) {
      const row = values[i];
      const teamCell = (row[0] || "").toString().trim();
      const email = (row[1] || "").toString().trim();
      const passEmail = (row[2] || "").toString().trim();
      const passTiktok = (row[3] || "").toString().trim();
      const tenIdol = (row[4] || "").toString().trim();
      const tiktokId = (row[5] || "").toString().trim();
      const thietBiIdol = (row[6] || "").toString().trim();
      const thietBiTroLi = (row[7] || "").toString().trim();
      const daiLi = (row[8] || "").toString().trim();
      const key2fa = (row[9] || "").toString().trim();

      if (!email && !tenIdol) continue;
      if (email.toLowerCase().includes("email") || teamCell.toUpperCase() === "TEAM") continue;

      list.push({
        team: teamCell || "Velion",
        email: email,
        passEmail: passEmail,
        passTiktok: passTiktok,
        tenIdol: tenIdol,
        tiktokId: tiktokId,
        thietBiIdol: thietBiIdol,
        thietBiTroLi: thietBiTroLi,
        daiLi: daiLi || "Velion",
        key2fa: key2fa
      });
    }
    return list;
  }

  // 3. PRIME RADIANT (Vùng A108:J120, từ sau header đến trước Passion Star)
  if (normTab.includes("prime radiant") || normTab.includes("radiant")) {
    const list = [];
    const startIdx = bounds.primeRadiant.start;
    const endIdx = bounds.primeRadiant.end;

    for (let i = startIdx; i < endIdx && i < numRows; i++) {
      const row = values[i];
      const teamCell = (row[0] || "").toString().trim();
      const email = (row[1] || "").toString().trim();
      const passEmail = (row[2] || "").toString().trim();
      const passTiktok = (row[3] || "").toString().trim();
      const tenIdol = (row[4] || "").toString().trim();
      const tiktokId = (row[5] || "").toString().trim();
      const thietBiIdol = (row[6] || "").toString().trim();
      const thietBiTroLi = (row[7] || "").toString().trim();
      const daiLi = (row[8] || "").toString().trim();
      const key2fa = (row[9] || "").toString().trim();

      if (!email && !tenIdol) continue;
      if (email.toLowerCase().includes("email") || teamCell.toUpperCase() === "TEAM") continue;

      list.push({
        team: teamCell || "Prime Radiant",
        email: email,
        passEmail: passEmail,
        passTiktok: passTiktok,
        tenIdol: tenIdol,
        tiktokId: tiktokId,
        thietBiIdol: thietBiIdol,
        thietBiTroLi: thietBiTroLi,
        daiLi: daiLi || "Prime Radiant",
        key2fa: key2fa
      });
    }
    return list;
  }

  // 4. PASSION STAR (Vùng A123:J145, kết thúc tại ô "End Data")
  if (normTab.includes("passion")) {
    const list = [];
    const startIdx = bounds.passionStar.start;
    const endIdx = bounds.passionStar.end;

    for (let i = startIdx; i < endIdx && i < numRows; i++) {
      const row = values[i];
      const teamCell = (row[0] || "").toString().trim();
      const email = (row[1] || "").toString().trim();
      const passEmail = (row[2] || "").toString().trim();
      const passTiktok = (row[3] || "").toString().trim();
      const tenIdol = (row[4] || "").toString().trim();
      const tiktokId = (row[5] || "").toString().trim();
      const thietBiIdol = (row[6] || "").toString().trim();
      const thietBiTroLi = (row[7] || "").toString().trim();
      const daiLi = (row[8] || "").toString().trim();
      const key2fa = (row[9] || "").toString().trim();

      if (teamCell.toLowerCase().includes("end data") || teamCell.toLowerCase() === "end") break;
      if (!email && !tenIdol) continue;
      if (email.toLowerCase().includes("email") || teamCell.toUpperCase() === "TEAM") continue;

      list.push({
        team: teamCell || "Passion Star",
        email: email,
        passEmail: passEmail,
        passTiktok: passTiktok,
        tenIdol: tenIdol,
        tiktokId: tiktokId,
        thietBiIdol: thietBiIdol,
        thietBiTroLi: thietBiTroLi,
        daiLi: daiLi || "Passion",
        key2fa: key2fa
      });
    }
    return list;
  }

  // 5. ACC IDOL MỚI (Hỗ trợ cả Sheet riêng nếu có + Vùng Cột M:U trên sheet Tkhoan)
  if (normTab.includes("acc idol mới") || normTab.includes("acc idol moi") || normTab.includes("mới") || normTab.includes("waiting")) {
    // 5a. Nếu người dùng có tạo thêm tab trang tính riêng tên "Acc Idol mới" / "Idol mới", ưu tiên đọc nếu có dữ liệu
    const dedicatedNames = ["Acc Idol mới", "Acc Idol Mới", "Idol mới", "TK Idol Waiting"];
    for (let sIdx = 0; sIdx < dedicatedNames.length; sIdx++) {
      const dedicatedSheet = ss.getSheetByName(dedicatedNames[sIdx]);
      if (dedicatedSheet) {
        const dVals = dedicatedSheet.getDataRange().getValues();
        const dList = [];
        for (let r = 0; r < dVals.length; r++) {
          const dRow = dVals[r];
          // Tự động nhận diện bảng bắt đầu từ cột A (có cột TEAM) hoặc không có cột TEAM
          const hasTeamCol = (dVals[0][0] || "").toString().trim().toUpperCase() === "TEAM";
          const off = hasTeamCol ? 1 : 0;
          const em = (dRow[off] || "").toString().trim();
          const pEm = (dRow[off + 1] || "").toString().trim();
          const pTt = (dRow[off + 2] || "").toString().trim();
          const idolName = (dRow[off + 3] || "").toString().trim();
          const ttId = (dRow[off + 4] || "").toString().trim();
          const tbIdol = (dRow[off + 5] || "").toString().trim();
          const tbTroLi = (dRow[off + 6] || "").toString().trim();
          const dLi = (dRow[off + 7] || "").toString().trim();
          const k2fa = (dRow[off + 8] || "").toString().trim();
          const emLow = em.toLowerCase();
          if (!em && !idolName) continue;
          if (!emLow.includes("@") && (emLow === "email" || emLow.includes("email đăng nhập") || emLow === "outlook" || idolName.toLowerCase() === "tên idol")) continue;
          dList.push({
            team: hasTeamCol ? ((dRow[0] || "").toString().trim() || "Acc Mới") : "Acc Mới",
            email: em,
            passEmail: pEm,
            passTiktok: pTt,
            tenIdol: idolName || "Blank",
            tiktokId: ttId,
            thietBiIdol: tbIdol,
            thietBiTroLi: tbTroLi,
            daiLi: dLi || "Passion",
            key2fa: k2fa
          });
        }
        if (dList.length > 0) return dList;
      }
    }

    // 5b. Đọc vùng Cột M:U trên sheet Tkhoan (FIX LỖI .includes("outlook") làm mất sạch tài khoản @outlook.com!)
    const list = [];
    const hasExplicitAnchor = accMoiStartRow !== -1;
    const startIdx = hasExplicitAnchor ? accMoiStartRow : 45;
    const endIdx = accMoiEndRow !== -1 ? accMoiEndRow : numRows;

    for (let i = startIdx; i < endIdx && i < numRows; i++) {
      const row = values[i];
      if (row.length < 13) continue;

      const email = (row[12] || "").toString().trim();      // Cột M
      const passEmail = (row[13] || "").toString().trim();  // Cột N
      const passTiktok = (row[14] || "").toString().trim(); // Cột O
      const tenIdol = (row[15] || "").toString().trim();    // Cột P
      const tiktokId = (row[16] || "").toString().trim();   // Cột Q
      const thietBiIdol = (row[17] || "").toString().trim();// Cột R
      const thietBiTroLi = (row[18] || "").toString().trim();// Cột S
      const daiLi = (row[19] || "").toString().trim();      // Cột T
      const key2fa = (row[20] || "").toString().trim();     // Cột U

      const emailLower = email.toLowerCase();
      const tenLower = tenIdol.toLowerCase();

      // Dừng lại nếu gặp mốc phân cách "Account on Agency" / "End Data" (không chứa @)
      if (!emailLower.includes("@") && (emailLower.includes("account on") || emailLower.includes("agency") || emailLower.includes("angecy") || emailLower.includes("end data"))) {
        break;
      }

      if (!email && !tenIdol && !tiktokId) continue;

      // Chỉ bỏ qua dòng tiêu đề cột ("Email", "Outlook", "TK Idol Waiting"...), TUYỆT ĐỐI KHÔNG bỏ qua email thật có đuôi @outlook.com!
      const isHeaderCell = !emailLower.includes("@") && (
        emailLower === "email" ||
        emailLower.includes("email đăng nhập") ||
        emailLower === "outlook" ||
        emailLower.includes("tk idol") ||
        emailLower.includes("acc idol") ||
        tenLower === "tên idol" ||
        tenLower === "usersname"
      );
      if (isHeaderCell) continue;

      // Nếu dùng vùng quét mở rộng không có tiêu đề rõ ràng, yêu cầu phải có @ trong email hoặc có pass/tiktokId/key2fa để tránh lấy nhầm ghi chú rác
      if (!hasExplicitAnchor && !emailLower.includes("@") && !passTiktok && !tiktokId && !key2fa) {
        continue;
      }

      list.push({
        team: "Acc Mới",
        email: email,
        passEmail: passEmail,
        passTiktok: passTiktok,
        tenIdol: tenIdol || "Blank",
        tiktokId: tiktokId,
        thietBiIdol: thietBiIdol,
        thietBiTroLi: thietBiTroLi,
        daiLi: daiLi || "Passion",
        key2fa: key2fa
      });
    }
    return list;
  }

  // 6. ACC IDOL RETIRE (Vùng W3:AN106, 2 cột song song W:AE và AF:AN)
  if (normTab.includes("retire")) {
    const list = [];
    const startIdx = 2; // Dòng 3 (index 2)
    const endIdx = Math.min(106, numRows); // Dòng 106 (index 105)

    for (let i = startIdx; i < endIdx; i++) {
      const row = values[i];

      // Bảng 1: Cột W đến AE (indices 22 đến 30)
      if (row.length > 22) {
        const email1 = (row[22] || "").toString().trim();
        const passEmail1 = (row[23] || "").toString().trim();
        const passTiktok1 = (row[24] || "").toString().trim();
        const tenIdol1 = (row[25] || "").toString().trim();
        const tiktokId1 = (row[26] || "").toString().trim();
        const thietBiIdol1 = (row[27] || "").toString().trim();
        const daiLi1 = (row[28] || "").toString().trim();
        const key2fa1 = row.length > 30 ? (row[30] || "").toString().trim() : "";

        if (email1 && email1.toLowerCase() !== "outlook" && !email1.toLowerCase().includes("end  data") && !email1.toLowerCase().includes("end data")) {
          list.push({
            team: "Retire",
            email: email1,
            passEmail: passEmail1,
            passTiktok: passTiktok1,
            tenIdol: tenIdol1,
            tiktokId: tiktokId1,
            thietBiIdol: thietBiIdol1,
            thietBiTroLi: "",
            daiLi: daiLi1,
            key2fa: key2fa1
          });
        }
      }

      // Bảng 2: Cột AF đến AN (indices 31 đến 39)
      if (row.length > 31) {
        const email2 = (row[31] || "").toString().trim();
        const passEmail2 = (row[32] || "").toString().trim();
        const passTiktok2 = (row[33] || "").toString().trim();
        const tenIdol2 = (row[34] || "").toString().trim();
        const tiktokId2 = (row[35] || "").toString().trim();
        const key2fa2 = row.length > 39 ? (row[39] || "").toString().trim() : "";

        if (email2 && email2.toLowerCase() !== "outlook" && !email2.toLowerCase().includes("end  data") && !email2.toLowerCase().includes("end data")) {
          list.push({
            team: "Retire",
            email: email2,
            passEmail: passEmail2,
            passTiktok: passTiktok2,
            tenIdol: tenIdol2,
            tiktokId: tiktokId2,
            thietBiIdol: "",
            thietBiTroLi: "",
            daiLi: "",
            key2fa: key2fa2
          });
        }
      }
    }
    return list;
  }

  // Mặc định trả về Passion Star
  return getSheetData("Passion Star");
}

/**
 * Cập nhật thiết bị đăng nhập trực tiếp vào trang tính Tkhoan
 */
function updateDeviceToMasterSheet(targetEmail, targetTiktok, targetName, newDeviceString, targetSheetName) {
  const lock = LockService.getScriptLock();
  const locked = lock.tryLock(10000);
  if (!locked) {
    throw new Error("Hệ thống đang bận lưu dữ liệu từ máy khác, vui lòng thử lại sau vài giây.");
  }
  try {
    return updateDeviceToMasterSheetInternal(targetEmail, targetTiktok, targetName, newDeviceString, targetSheetName);
  } finally {
    lock.releaseLock();
  }
}

function updateDeviceToMasterSheetInternal(targetEmail, targetTiktok, targetName, newDeviceString, targetSheetName) {
  const ss = getMasterSpreadsheet();
  const cleanEmail = (targetEmail || "").toString().trim().toLowerCase();
  const cleanTiktok = (targetTiktok || "").toString().trim().toLowerCase();
  const cleanName = (targetName || "").toString().trim().toLowerCase();
  const normSheet = (targetSheetName || "").toString().trim().toLowerCase();

  const isAccMoi = normSheet.includes("mới") || normSheet.includes("moi") || normSheet.includes("waiting");
  const isRetire = normSheet.includes("retire");
  const isIdolTeam = normSheet.includes("idol team") || normSheet === "idol";
  const isVelion = normSheet.includes("velion");
  const isPrimeRadiant = normSheet.includes("prime radiant") || normSheet.includes("radiant") || normSheet === "pr";
  const isPassionStar = !isIdolTeam && !isPrimeRadiant && (normSheet.includes("passion") || normSheet === "ps");

  function matchByMode(rowEmail, rowTiktok, rowName, mode) {
    if (mode === "email") return Boolean(cleanEmail && rowEmail === cleanEmail);
    if (mode === "tiktok") return Boolean(cleanTiktok && rowTiktok === cleanTiktok);
    if (mode === "name") return Boolean(cleanName && cleanName !== "blank" && rowName === cleanName && (rowEmail || rowTiktok));
    return false;
  }

  // Nếu đang ở Acc Idol mới và có sheet riêng tên "Acc Idol mới", kiểm tra cập nhật trên đó trước
  if (isAccMoi) {
    const dedicatedNames = ["Acc Idol mới", "Acc Idol Mới", "Idol mới", "TK Idol Waiting"];
    const modes = ["email", "tiktok", "name"];
    for (let sIdx = 0; sIdx < dedicatedNames.length; sIdx++) {
      const dSheet = ss.getSheetByName(dedicatedNames[sIdx]);
      if (!dSheet) continue;
      const dVals = dSheet.getDataRange().getValues();
      if (dVals.length === 0) continue;
      const hasTeamCol = (dVals[0][0] || "").toString().trim().toUpperCase() === "TEAM";
      const off = hasTeamCol ? 1 : 0;
      for (let m = 0; m < modes.length; m++) {
        for (let r = 0; r < dVals.length; r++) {
          const em = (dVals[r][off] || "").toString().trim().toLowerCase();
          const nm = (dVals[r][off + 3] || "").toString().trim().toLowerCase();
          const tt = (dVals[r][off + 4] || "").toString().trim().toLowerCase();
          if (matchByMode(em, tt, nm, modes[m])) {
            dSheet.getRange(r + 1, off + 6).setValue(newDeviceString);
            dSheet.getRange(r + 1, off + 7).setValue("");
            return { success: true, row: r + 1, section: "acc_moi_sheet" };
          }
        }
      }
    }
  }

  const sheet = ss.getSheetByName("Tkhoan");
  if (!sheet) throw new Error("Không tìm thấy trang tính Tkhoan");

  const values = sheet.getDataRange().getValues();
  const bounds = resolveTkhoanSectionBounds(values);

  function tryUpdateAccMoi(row, rowIdx, mode) {
    if (row.length <= 12) return null;
    const emailM = (row[12] || "").toString().trim().toLowerCase();
    const nameP = row.length > 15 ? (row[15] || "").toString().trim().toLowerCase() : "";
    const tiktokQ = row.length > 16 ? (row[16] || "").toString().trim().toLowerCase() : "";
    if (!emailM.includes("@") && (emailM === "email" || emailM.includes("email đăng nhập") || emailM === "outlook" || nameP === "tên idol" || nameP === "usersname")) {
      return null;
    }
    if (matchByMode(emailM, tiktokQ, nameP, mode)) {
      sheet.getRange(rowIdx + 1, 18).setValue(newDeviceString); // Cột R
      sheet.getRange(rowIdx + 1, 19).setValue("");              // Xóa Cột S (thietBiTroLi đã gộp)
      return { success: true, row: rowIdx + 1, section: "acc_moi" };
    }
    return null;
  }

  function tryUpdateMain(row, rowIdx, mode, sectionLabel) {
    const teamA = (row[0] || "").toString().trim().toLowerCase();
    const emailA = (row[1] || "").toString().trim().toLowerCase();
    const tiktokA = (row[5] || "").toString().trim().toLowerCase();
    const nameA = (row[4] || "").toString().trim().toLowerCase();
    if (teamA === "team" || emailA === "email đăng nhập" || emailA === "outlook" || teamA.includes("end data") || teamA === "end") {
      return null;
    }
    if (matchByMode(emailA, tiktokA, nameA, mode)) {
      sheet.getRange(rowIdx + 1, 7).setValue(newDeviceString); // Cột G
      sheet.getRange(rowIdx + 1, 8).setValue("");              // Xóa Cột H (thietBiTroLi đã gộp)
      return { success: true, row: rowIdx + 1, section: sectionLabel || "main" };
    }
    return null;
  }

  function tryUpdateRetire(row, rowIdx, mode) {
    if (row.length <= 22) return null;
    const emailW = (row[22] || "").toString().trim().toLowerCase();
    const nameZ = row.length > 25 ? (row[25] || "").toString().trim().toLowerCase() : "";
    const tiktokAA = row.length > 26 ? (row[26] || "").toString().trim().toLowerCase() : "";
    if (emailW !== "outlook" && !emailW.includes("end data") && !emailW.includes("end  data")) {
      if (matchByMode(emailW, tiktokAA, nameZ, mode)) {
        sheet.getRange(rowIdx + 1, 28).setValue(newDeviceString); // Cột AB
        return { success: true, row: rowIdx + 1, section: "retire" };
      }
    }
    // Kiểm tra xem tài khoản có nằm ở bảng phụ Retire (AF:AN) không để báo rõ thay vì báo không tìm thấy
    if (row.length > 31) {
      const emailAF = (row[31] || "").toString().trim().toLowerCase();
      const nameAI = row.length > 34 ? (row[34] || "").toString().trim().toLowerCase() : "";
      const tiktokAJ = row.length > 35 ? (row[35] || "").toString().trim().toLowerCase() : "";
      if (emailAF !== "outlook" && !emailAF.includes("end data") && !emailAF.includes("end  data") && matchByMode(emailAF, tiktokAJ, nameAI, mode)) {
        throw new Error("Tài khoản thuộc cột Retire phụ (AF:AN) không có cột thiết bị trên Google Sheet.");
      }
    }
    return null;
  }

  function searchMainRange(startIdx, endIdx, modes, sectionLabel) {
    const from = Math.max(0, startIdx);
    const to = Math.min(values.length, endIdx);
    for (let m = 0; m < modes.length; m++) {
      for (let i = from; i < to; i++) {
        const hit = tryUpdateMain(values[i], i, modes[m], sectionLabel);
        if (hit) return hit;
      }
    }
    return null;
  }

  const strictModes = ["email", "tiktok", "name"];

  // 1. Quét ĐÚNG phân vùng của tab đang mở trên 2fa.html
  if (isAccMoi) {
    const startIdx = bounds.accMoiStartRow !== -1 ? bounds.accMoiStartRow : 45;
    const endIdx = bounds.accMoiEndRow !== -1 ? bounds.accMoiEndRow : values.length;
    for (let m = 0; m < strictModes.length; m++) {
      for (let i = startIdx; i < endIdx && i < values.length; i++) {
        const hit = tryUpdateAccMoi(values[i], i, strictModes[m]);
        if (hit) return hit;
      }
    }
  } else if (isRetire) {
    const endIdx = Math.min(106, values.length);
    for (let m = 0; m < strictModes.length; m++) {
      for (let i = 2; i < endIdx; i++) {
        const hit = tryUpdateRetire(values[i], i, strictModes[m]);
        if (hit) return hit;
      }
    }
  } else if (isPrimeRadiant) {
    const hit = searchMainRange(bounds.primeRadiant.start, bounds.primeRadiant.end, strictModes, "prime_radiant");
    if (hit) return hit;
  } else if (isPassionStar) {
    const hit = searchMainRange(bounds.passionStar.start, bounds.passionStar.end, strictModes, "passion_star");
    if (hit) return hit;
  } else if (isVelion) {
    const hit = searchMainRange(bounds.velion.start, bounds.velion.end, strictModes, "velion");
    if (hit) return hit;
  } else if (isIdolTeam) {
    const hit = searchMainRange(bounds.idolTeam.start, bounds.idolTeam.end, strictModes, "idol_team");
    if (hit) return hit;
  }

  // 2. Fallback an toàn: nếu đã chỉ định rõ tab chính (PR/PS/Velion/Idol Team),
  // CHỈ cho phép fallback theo EMAIL chính xác tuyệt đối (KHÔNG bao giờ match theo tên Idol/TikTok sang tab khác!)
  if (isPrimeRadiant || isPassionStar || isVelion || isIdolTeam) {
    if (cleanEmail) {
      const emailFallback = searchMainRange(bounds.mainDataStart, values.length, ["email"], "main_email_fallback");
      if (emailFallback) return emailFallback;
    }
    throw new Error("Không tìm thấy tài khoản tương ứng trong tab " + targetSheetName + " trên Google Sheet.");
  }

  // 3. Fallback cho caller không truyền sheetName: ưu tiên khớp email trên toàn bảng trước rồi mới tới tiktok/name
  for (let m = 0; m < strictModes.length; m++) {
    for (let i = bounds.mainDataStart; i < values.length; i++) {
      const hitMain = tryUpdateMain(values[i], i, strictModes[m], "main");
      if (hitMain) return hitMain;
    }
    for (let i = 0; i < values.length; i++) {
      const hitMoi = tryUpdateAccMoi(values[i], i, strictModes[m]);
      if (hitMoi) return hitMoi;
      const hitRet = tryUpdateRetire(values[i], i, strictModes[m]);
      if (hitRet) return hitRet;
    }
  }

  throw new Error("Không tìm thấy tài khoản tương ứng để cập nhật thiết bị trên Google Sheet.");
}

/**
 * Lấy danh sách thiết bị mẫu từ sheet Config, kết hợp trích xuất tự động từ sheet Tkhoan và danh sách mặc định
 */
function getConfigDevices() {
  const ss = getMasterSpreadsheet();
  const devices = [];
  const seen = {};

  function pushDevice(val) {
    const clean = (val || "")
      .toString()
      .replace(/\[TẠM\]|\[TEMP\]|\(tạm\)/gi, "")
      .replace(/[\u200B-\u200F\u202A-\u202E\u2066-\u2069\uFEFF]/g, "")
      .replace(/\s+/g, " ")
      .trim();
    if (!clean || /^\d+$/.test(clean)) return;
    const key = clean.toLowerCase();
    if (!seen[key]) {
      seen[key] = true;
      devices.push(clean);
    }
  }

  // 1. Đọc từ sheet Config (nếu có)
  const configSheet = ss.getSheetByName("Config");
  if (configSheet) {
    const values = configSheet.getDataRange().getValues();
    for (let i = 0; i < values.length; i++) {
      pushDevice(values[i][0]);
    }
  }

  // 2. Trích xuất thiết bị thực tế đang dùng từ sheet Tkhoan (Cột G, H, R, AB)
  const tkhoanSheet = ss.getSheetByName("Tkhoan");
  if (tkhoanSheet) {
    const tValues = tkhoanSheet.getDataRange().getValues();
    const devCols = [6, 7, 17, 27];
    for (let i = 0; i < tValues.length; i++) {
      const row = tValues[i];
      for (let c = 0; c < devCols.length; c++) {
        const colIdx = devCols[c];
        if (row.length <= colIdx) continue;
        const cell = (row[colIdx] || "").toString().trim();
        if (!cell || cell.toLowerCase().includes("thiết bị")) continue;
        const parts = cell.split(",");
        for (let p = 0; p < parts.length; p++) {
          let item = parts[p].trim();
          if (!item) continue;
          item = item.replace(/\[TẠM\]|\[TEMP\]|\(tạm\)/gi, "").trim();
          if (item.indexOf(":") !== -1) {
            item = item.slice(item.indexOf(":") + 1).trim();
          } else if (item.indexOf("-") !== -1) {
            item = item.slice(item.indexOf("-") + 1).trim();
          }
          pushDevice(item);
        }
      }
    }
  }

  // 3. Danh sách thiết bị mẫu mặc định dự phòng
  const defaults = [
    "iPhone 17 Pro Max", "iPhone 17 Pro", "iPhone 16 Pro Max", "iPhone 16",
    "iPhone 15 Pro Max", "iPhone 15 Plus", "iPhone 15",
    "iPhone 14 Pro Max", "iPhone 14 Plus",
    "iPhone 13 Pro Max", "iPhone 13 Pro", "iPhone 13",
    "iPhone 12 Pro Max", "iPhone 12 Pro", "iPhone 12",
    "iPhone 11 Pro Max", "iPhone 11 Pro", "iPhone 11",
    "iPhone XS Max", "iPhone XS",
    "Galaxy S24 Ultra", "Galaxy S23 Ultra", "Galaxy S22 Ultra",
    "Samsung Galaxy Note 10+", "Samsung Galaxy A05s",
    "Xiaomi 11T", "Redmi Note 15 Pro 5G", "Redmi Note 14", "Redmi Note 11 Pro", "Redmi Note (Các dòng)",
    "Oppo Find X6 Pro", "Oppo A6 Pro", "Oppo CPH2219", "Vivo V2111", "Chrome", "PC / Máy tính MC", "MacBook"
  ];
  for (let d = 0; d < defaults.length; d++) {
    pushDevice(defaults[d]);
  }
  return devices;
}

/**
 * Quét Gmail tìm mã OTP xác thực email MỚI NHẤT trong vòng 15 phút được forward về tino.hohr@gmail.com
 * Triệt tiêu hoàn toàn việc lấy mã cũ quá 15 phút hoặc mã từ ngày hôm trước.
 */
function getEmailVerificationCode(targetEmail) {
  if (!targetEmail) return "";
  const clean = targetEmail.trim().toLowerCase();
  const username = clean.split('@')[0];

  const searchQueries = [
    '"' + clean + '"',
    clean,
    'to:' + clean,
    'from:' + clean,
    username.length >= 6 ? username : null
  ].filter(Boolean);

  const nowMs = Date.now();
  const FIFTEEN_MIN_MS = 15 * 60 * 1000;

  function extractOtpFromText(body, allowFourDigitFallback) {
    if (!body) return "";
    // 1. Ưu tiên mã 6 chữ số (loại trừ mã rác cố định 184973)
    const m6All = body.match(/\b\d{6}\b/g);
    if (m6All) {
      for (let k = 0; k < m6All.length; k++) {
        if (m6All[k] !== "184973") return m6All[k];
      }
    }
    // 2. Mã có tiền tố code / mã / verification / xác thực
    const mPrefix = body.match(/(?:mã|code|otp|verification|xác thực|confirmation)[\s\:\-]*([0-9]{4,8})/i);
    if (mPrefix && mPrefix[1] !== "184973") return mPrefix[1];

    // 3. Dự phòng mã 4 chữ số nhưng loại trừ năm (2020-2035)
    if (allowFourDigitFallback) {
      const m4All = body.match(/\b\d{4}\b/g);
      if (m4All) {
        for (let k = 0; k < m4All.length; k++) {
          const num = parseInt(m4All[k], 10);
          if (num < 2020 || num > 2035) return m4All[k];
        }
      }
    }
    return "";
  }

  let bestCode = "";
  let bestTimeMs = 0;
  let bestFallback4Code = "";
  let bestFallback4TimeMs = 0;

  for (let q of searchQueries) {
    try {
      const threads = GmailApp.search(q, 0, 5);
      for (let thread of threads) {
        const msgs = thread.getMessages();
        for (let j = msgs.length - 1; j >= 0; j--) {
          const msgDate = msgs[j].getDate();
          if (!msgDate) continue;
          const msgTimeMs = msgDate.getTime();
          const ageMs = nowMs - msgTimeMs;
          // Chỉ chấp nhận email trong đúng cửa sổ 15 phút gần nhất
          if (ageMs < -60000 || ageMs > FIFTEEN_MIN_MS) continue;

          const body = msgs[j].getPlainBody() + " " + msgs[j].getSubject();
          const strongCode = extractOtpFromText(body, false);
          if (strongCode) {
            if (msgTimeMs > bestTimeMs) {
              bestTimeMs = msgTimeMs;
              bestCode = strongCode;
            }
          } else {
            const code4 = extractOtpFromText(body, true);
            if (code4 && msgTimeMs > bestFallback4TimeMs) {
              bestFallback4TimeMs = msgTimeMs;
              bestFallback4Code = code4;
            }
          }
        }
      }
    } catch (e) {}
  }

  return bestCode || bestFallback4Code || "";
}

/**
 * Kiểm tra trạng thái kết nối Forward mail về tino.hohr@gmail.com
 * Nếu có bất kỳ email nào trong hòm thư liên quan đến địa chỉ này -> Xác nhận ĐÃ KẾT NỐI
 */
function checkEmailForwardStatus(targetEmail) {
  if (!targetEmail) return { hasMail: false, message: "Email trống" };
  const clean = targetEmail.trim().toLowerCase();
  const username = clean.split('@')[0];

  const searchQueries = [
    '"' + clean + '"',
    clean,
    'to:' + clean,
    'from:' + clean,
    username.length >= 6 ? username : null
  ].filter(Boolean);

  for (let q of searchQueries) {
    try {
      const threads = GmailApp.search(q, 0, 5);
      if (threads && threads.length > 0) {
        const msgs = threads[0].getMessages();
        const latestMsg = msgs[msgs.length - 1];
        const body = latestMsg.getPlainBody() + " " + latestMsg.getSubject();

        let foundCode = "";
        const m6All = body.match(/\b\d{6}\b/g);
        if (m6All) {
          for (let k = 0; k < m6All.length; k++) {
            if (m6All[k] !== "184973") { foundCode = m6All[k]; break; }
          }
        }
        const mPrefix = body.match(/(?:mã|code|otp|verification|xác thực|confirmation)[\s\:\-]*([0-9]{4,8})/i);
        const mGoogleForward = body.match(/confirmation code[\s\:\-]+([0-9]{8,10})/i);
        const m4 = body.match(/\b\d{4}\b/);

        if (foundCode) {
          // Đã chọn mã 6 chữ số hợp lệ
        } else if (mGoogleForward) foundCode = mGoogleForward[1];
        else if (mPrefix && mPrefix[1] !== "184973") foundCode = mPrefix[1];
        else if (m4) foundCode = m4[0];
        else foundCode = "Đã kết nối";

        return {
          hasMail: true,
          code: foundCode,
          subject: latestMsg.getSubject(),
          date: latestMsg.getDate() ? latestMsg.getDate().toISOString() : ""
        };
      }
    } catch (e) {}
  }

  return { hasMail: false, code: "", message: "Chưa tìm thấy mail" };
}

/**
 * Chuẩn hóa mã/tên thiết bị tách được từ email (iPhone16,2 -> iPhone 15 Pro Max, SM-S928B -> Galaxy S24 Ultra...)
 */
function normalizeDetectedDeviceName(raw) {
  let s = (raw || "").toString()
    .replace(/[\r\n\t]+/g, " ")
    .replace(/\s+/g, " ")
    .trim();
  if (!s) return "";

  // Cắt bỏ phần đuôi thừa kiểu "tại Ho Chi Minh", "at 15:30", "(iOS 18)", "If this wasn't you..." TRƯỚC khi bỏ ký tự đầu/cuối
  s = s.replace(/\s+(?:tại|vào lúc|lúc|ngày|ở|in|at|from|near|on\s+\d|if\s+this|if\s+you|nếu\s+không|nếu\s+đây|not\s+you|secure\s+your|change\s+your|manage\s+your|time\s*:|location\s*:|vị\s*trí\s*:|thời\s*gian\s*:)\b[\s\S]*$/i, "").trim();
  s = s.replace(/\s*\((?:iOS|Android|Windows|macOS|Mac OS X|Linux|Mobile|App|TikTok)[^)]*\)?\s*$/i, "").trim();
  s = s.replace(/^[\s:\-–—•·.,;()\[\]"'`]+|[\s:\-–—•·.,;()\[\]"'`]+$/g, "").trim();
  if (!s) return "";

  const appleMap = {
    "iphone19,2": "iPhone 18 Pro",
    "iphone19,3": "iPhone 18 Pro Max",
    "iphone19,4": "iPhone Duo",
    "iphone19,5": "iPhone 18",
    "iphone19,6": "iPhone 18 Pro",
    "iphone19,7": "iPhone 18 Pro Max",
    "iphone19,8": "iPhone 18",
    "iphone18,1": "iPhone 17 Pro",
    "iphone18,2": "iPhone 17 Pro Max",
    "iphone18,3": "iPhone 17",
    "iphone18,4": "iPhone Air",
    "iphone18,5": "iPhone 17e",
    "iphone17,1": "iPhone 16 Pro",
    "iphone17,2": "iPhone 16 Pro Max",
    "iphone17,3": "iPhone 16",
    "iphone17,4": "iPhone 16 Plus",
    "iphone17,5": "iPhone 16e",
    "iphone16,1": "iPhone 15 Pro",
    "iphone16,2": "iPhone 15 Pro Max",
    "iphone15,4": "iPhone 15",
    "iphone15,5": "iPhone 15 Plus",
    "iphone15,2": "iPhone 14 Pro",
    "iphone15,3": "iPhone 14 Pro Max",
    "iphone14,7": "iPhone 14",
    "iphone14,8": "iPhone 14 Plus",
    "iphone14,6": "iPhone SE (3rd gen)",
    "iphone14,2": "iPhone 13 Pro",
    "iphone14,3": "iPhone 13 Pro Max",
    "iphone14,5": "iPhone 13",
    "iphone14,4": "iPhone 13 mini",
    "iphone13,3": "iPhone 12 Pro",
    "iphone13,4": "iPhone 12 Pro Max",
    "iphone13,2": "iPhone 12",
    "iphone13,1": "iPhone 12 mini",
    "iphone12,8": "iPhone SE (2nd gen)",
    "iphone12,3": "iPhone 11 Pro",
    "iphone12,5": "iPhone 11 Pro Max",
    "iphone12,1": "iPhone 11",
    "iphone11,6": "iPhone XS Max",
    "iphone11,4": "iPhone XS Max",
    "iphone11,2": "iPhone XS",
    "iphone11,8": "iPhone XR",
    "iphone10,6": "iPhone X",
    "iphone10,3": "iPhone X",
    "ipad16,1": "iPad mini (A17 Pro)",
    "ipad16,2": "iPad mini (A17 Pro)",
    "ipad16,3": "iPad Pro 11\" (M4)",
    "ipad16,4": "iPad Pro 11\" (M4)",
    "ipad16,5": "iPad Pro 13\" (M4)",
    "ipad16,6": "iPad Pro 13\" (M4)",
    "ipad14,8": "iPad Air 11\" (M2)",
    "ipad14,9": "iPad Air 11\" (M2)",
    "ipad14,10": "iPad Air 13\" (M2)",
    "ipad14,11": "iPad Air 13\" (M2)",
    "ipad14,1": "iPad mini 6",
    "ipad14,2": "iPad mini 6",
    "ipad13,18": "iPad (10th gen)",
    "ipad13,19": "iPad (10th gen)"
  };

  function resolveAppleIdGas(fam, maj, min) {
    const key = String(fam || "").toLowerCase() + maj + "," + min;
    if (appleMap[key]) return appleMap[key];
    const majNum = Number(maj);
    if (String(fam || "").toLowerCase() === "iphone" && isFinite(majNum) && majNum >= 19) {
      return "iPhone " + (majNum - 1) + " (" + maj + "." + min + ")";
    }
    return fam + " (" + maj + "." + min + ")";
  }

  const appleMatch = s.match(/^(iPhone|iPad)\s*(\d{1,2})\s*,\s*(\d{1,2})$/i);
  if (appleMatch) return resolveAppleIdGas(appleMatch[1], appleMatch[2], appleMatch[3]);
  s = s.replace(/\b(iPhone|iPad)\s*(\d{1,2})\s*,\s*(\d{1,2})\b/gi, function (_, fam, maj, min) {
    return resolveAppleIdGas(fam, maj, min);
  });

  const compact = s.toLowerCase().replace(/\s+/g, "");
  if (appleMap[compact]) return appleMap[compact];

  // Mã model Samsung phổ biến
  if (/^sm-s938/i.test(s)) return "Galaxy S25 Ultra";
  if (/^sm-s928/i.test(s)) return "Galaxy S24 Ultra";
  if (/^sm-s918/i.test(s)) return "Galaxy S23 Ultra";
  if (/^sm-s908/i.test(s)) return "Galaxy S22 Ultra";
  if (/^sm-n975/i.test(s)) return "Samsung Galaxy Note 10+";
  if (/^sm-a057/i.test(s)) return "Samsung Galaxy A05s";
  if (/^cph2219$/i.test(s)) return "Oppo CPH2219";
  if (/^v2111$/i.test(s)) return "Vivo V2111";

  return s.length > 64 ? s.substring(0, 64).trim() : s;
}

/**
 * Tách thông tin thiết bị đăng nhập, vị trí, thời gian từ tiêu đề & nội dung email (TikTok / Google / Outlook / Apple)
 */
function extractLoginDeviceFromEmail(subject, plainBody) {
  const subj = (subject || "").toString();
  const body = (plainBody || "").toString().replace(/\r\n/g, "\n").replace(/\r/g, "\n");
  const combined = subj + "\n" + body;

  const isInvalidCandidate = function (cand) {
    if (!cand) return true;
    const low = cand.toLowerCase();
    if (cand.length < 2 || cand.length > 80) return true;
    if (/^(tiktok|google|microsoft|apple|email|mail|http|https|www\.|nếu|if|you|your|bạn|tài khoản|account|đăng nhập|login|sign in|xác nhận|verify|bảo mật|security|không phải|wasn't you|unknown|không xác định)$/i.test(low)) return true;
    if (/https?:\/\/|@/.test(cand)) return true;
    return false;
  };

  let rawDevice = "";

  // 1. Khớp theo dòng nhãn rõ ràng (Device type: ..., Thiết bị: ..., Device: ..., Máy: ...)
  const labelPatterns = [
    /(?:^|\n|\s)(?:device\s*type|loại\s*thiết\s*bị|tên\s*thiết\s*bị|device\s*name|thiết\s*bị|device|model|máy\s*đăng\s*nhập)\s*[:：\-]\s*([^\n•|;]{2,80})/i,
    /(?:đăng\s*nhập\s*mới\s*(?:trên|từ|bằng)|đã\s*đăng\s*nhập\s*(?:vào\s*tài\s*khoản\s*(?:của\s*bạn\s*)?)?(?:trên|từ|bằng)|new\s*login\s*(?:on|from|via)|logged\s*in\s*(?:to\s*your\s*account\s*)?(?:on|from|via)|signed\s*in\s*(?:on|from|via)|login\s*detected\s*(?:on|from))\s+(?:thiết\s*bị\s+|a\s+new\s+device\s*[:\-]?\s*)?((?:iPhone|iPad)\s*\d{1,2}\s*,\s*\d{1,2}|[^\n.,!?()]{2,65})/i
  ];

  for (let i = 0; i < labelPatterns.length; i++) {
    const m = combined.match(labelPatterns[i]);
    if (m && m[1]) {
      const cleaned = normalizeDetectedDeviceName(m[1]);
      if (!isInvalidCandidate(cleaned)) {
        rawDevice = m[1].trim();
        break;
      }
    }
  }

  // 2. Dự phòng: nhận diện trực tiếp tên dòng máy phổ biến trong email (iPhone, Samsung, Redmi, Oppo, Vivo, MacBook, Chrome...)
  if (!rawDevice) {
    const modelPatterns = [
      /\b(?:iPhone|iPad)\s*\d{1,2}\s*,\s*\d{1,2}\b/i,
      /\biPhone\s*(?:1[0-9]|2[0-9]|[6-9]|XS\s*Max|XS|XR|X|SE|Air|Duo)(?:\s*(?:Pro\s*Max|Pro|Plus|mini|Air|e))?\b/i,
      /\biPad(?:\s*(?:Pro|Air|mini)(?:\s*\d{1,2}(?:\.\d)?)?)?\b/i,
      /\b(?:Samsung\s+)?Galaxy\s+[A-Z][A-Za-z0-9]*(?:\s+(?:Ultra|Plus|Pro|FE|5G|4G|\+)){0,2}/i,
      /\bSM-[A-Z0-9]{4,8}\b/i,
      /\b(?:Redmi\s*Note|Redmi|Xiaomi|POCO|OPPO|Oppo|Vivo|Realme|OnePlus|Huawei|Google\s*Pixel|Pixel)\s+[A-Za-z0-9][A-Za-z0-9\s\+\-]{0,24}/i,
      /\b(?:CPH\d{4}|V\d{4}[A-Z]?)\b/i,
      /\bMacBook(?:\s*(?:Pro|Air))?\b/i,
      /\b(?:Chrome|Safari|Edge|Firefox)\s+on\s+(?:Windows|macOS|Mac|iOS|Android)\b/i,
      /\bWindows\s*(?:11|10|PC)\b/i
    ];
    for (let k = 0; k < modelPatterns.length; k++) {
      const m = combined.match(modelPatterns[k]);
      if (m && m[0]) {
        const cleaned = normalizeDetectedDeviceName(m[0]);
        if (!isInvalidCandidate(cleaned)) {
          rawDevice = m[0].trim();
          break;
        }
      }
    }
  }

  const device = normalizeDetectedDeviceName(rawDevice);

  // Tách vị trí (Location / Vị trí / Địa điểm) - dừng trước "Device type:" nếu viết trên cùng 1 dòng
  let location = "";
  const locMatch = body.match(/(?:^|\n|\s)(?:vị\s*trí|địa\s*điểm|location|where)\s*[:：\-]\s*([^\n]{2,80})/i);
  if (locMatch && locMatch[1]) {
    location = locMatch[1]
      .replace(/\s+(?:device\s*type|device|thiết\s*bị|loại\s*thiết\s*bị|time|thời\s*gian)\s*[:：][\s\S]*$/i, "")
      .trim()
      .replace(/\s+/g, " ");
  }

  // Tách thời gian hiển thị trong email - dừng trước "Location:" nếu viết trên cùng 1 dòng
  let timeText = "";
  const timeMatch = body.match(/(?:^|\n|\s)(?:thời\s*gian|lúc|time|when|date)\s*[:：\-]\s*([^\n]{2,80})/i);
  if (timeMatch && timeMatch[1]) {
    timeText = timeMatch[1]
      .replace(/\s+(?:location|vị\s*trí|địa\s*điểm|device\s*type|device|thiết\s*bị)\s*[:：][\s\S]*$/i, "")
      .trim()
      .replace(/\s+/g, " ");
  }

  // Tách @handle TikTok xuất hiện trong email (VD: "with your account @ps.lullaby") để xác minh đúng tài khoản
  let mentionedAccount = "";
  const accMatch = body.match(/(?:account|tài\s*khoản)\s+@([A-Za-z0-9._]{2,40})/i) || body.match(/(?:^|\s)@([A-Za-z0-9._]{2,40})\b/);
  if (accMatch && accMatch[1]) {
    mentionedAccount = accMatch[1].trim().toLowerCase();
  }

  // Tạo đoạn trích sạch để người dùng đối chiếu nhanh
  const cleanSnippet = body
    .replace(/https?:\/\/\S+/gi, "")
    .replace(/\s+/g, " ")
    .trim()
    .substring(0, 320);

  return {
    device: device,
    rawDevice: rawDevice,
    location: location,
    timeText: timeText,
    mentionedAccount: mentionedAccount,
    snippet: cleanSnippet
  };
}

/**
 * Kiểm tra chặt chẽ 1 tin nhắn Gmail cụ thể có THỰC SỰ thuộc về targetEmail / targetTiktok hay không
 * (Chống tuyệt đối lỗi Gmail gộp chung nhiều tài khoản cùng tiêu đề "Security alert: New login detected" vào 1 thread!)
 * Tối ưu tốc độ: ưu tiên kiểm tra body/header nhẹ trước, chỉ gọi getRawContent() khi các bước nhẹ đều không khớp.
 */
function doesMessageBelongToAccount(msg, cleanEmail, cleanTiktok, plainBody, mentionedAccount) {
  // Chặn tuyệt đối nếu nội dung email ghi rõ thuộc 1 tài khoản @khác hoàn toàn (VD: Fashion quét dính @ps.lullaby)
  if (cleanTiktok && mentionedAccount && mentionedAccount !== cleanTiktok) {
    return false;
  }

  const bodyLow = (plainBody || "").toLowerCase();

  // 1. Khớp nhanh theo @tiktokId trong nội dung (không tốn thêm RPC Gmail)
  if (
    cleanTiktok &&
    ((mentionedAccount && mentionedAccount === cleanTiktok) ||
      bodyLow.indexOf("@" + cleanTiktok) !== -1)
  ) {
    return true;
  }

  if (!cleanEmail) return false;

  // 2. Khớp nhanh theo email xuất hiện trực tiếp trong nội dung
  if (bodyLow.indexOf(cleanEmail) !== -1) return true;

  // 3. Khớp nhanh theo To / From / Cc
  const toStr = (msg.getTo() || "").toLowerCase();
  if (toStr.indexOf(cleanEmail) !== -1) return true;

  const fromStr = (msg.getFrom() || "").toLowerCase();
  if (fromStr.indexOf(cleanEmail) !== -1) return true;

  const ccStr = (msg.getCc() || "").toLowerCase();
  if (ccStr.indexOf(cleanEmail) !== -1) return true;

  // 4. Kiểm tra các header chuyển tiếp nhẹ bằng getHeader() trước khi dùng getRawContent()
  try {
    const fwdHeaders = [
      msg.getHeader("X-Forwarded-To"),
      msg.getHeader("Delivered-To"),
      msg.getHeader("X-Original-To"),
      msg.getHeader("Resent-From"),
      msg.getHeader("Return-Path")
    ];
    for (let h = 0; h < fwdHeaders.length; h++) {
      if (fwdHeaders[h] && fwdHeaders[h].toLowerCase().indexOf(cleanEmail) !== -1) {
        return true;
      }
    }
  } catch (e) {}

  // 5. Fallback cuối cùng: đọc 5000 ký tự đầu của raw header (chỉ chạy khi mọi bước nhẹ đều chưa khớp)
  try {
    const rawHead = (msg.getRawContent() || "").substring(0, 5000).toLowerCase();
    if (rawHead.indexOf(cleanEmail) !== -1) return true;
  } catch (e) {}

  return false;
}

/**
 * Quét hộp thư tino.hohr@gmail.com tìm email thông báo thiết bị vừa đăng nhập MỚI NHẤT trong vòng 15 phút
 * (Tối ưu tốc độ cao: dùng truy vấn gộp + lọc after:<epoch>, kiểm tra ngày trước khi đọc body/header, dừng sớm khi gặp mail cũ)
 */
function getLatestLoginDevice(targetEmail, targetTiktok, targetName, maxAgeMinutes, afterTimestamp, excludeMsgIds) {
  if (!targetEmail && !targetTiktok) {
    return { found: false, hasMail: false, message: "Thiếu Email và TikTok ID" };
  }
  const clean = (targetEmail || "").toString().trim().toLowerCase();
  const cleanTiktok = (targetTiktok || "").toString().trim().replace(/^@+/, "").toLowerCase();
  const maxAgeMin = Math.min(15, Math.max(1, Number(maxAgeMinutes) || 15));
  const maxAgeMs = maxAgeMin * 60 * 1000;
  const afterTs = Number(afterTimestamp) || 0;
  const excludeMap = {};
  if (Array.isArray(excludeMsgIds)) {
    for (let ei = 0; ei < excludeMsgIds.length; ei++) {
      const eid = String(excludeMsgIds[ei] || "").trim();
      if (eid) excludeMap[eid] = true;
    }
  }
  const nowMs = Date.now();
  const cutoffMs = nowMs - maxAgeMs;
  // Lùi thêm 5 phút ở mức Gmail search để tránh trễ index/forward, sau đó vẫn kiểm tra chặt <= maxAgeMs
  const searchAfterEpoch = Math.floor((cutoffMs - 5 * 60 * 1000) / 1000);

  const orTerms = [];
  if (clean) {
    orTerms.push('to:' + clean);
    orTerms.push('"' + clean + '"');
  }
  if (cleanTiktok && cleanTiktok.length >= 3) {
    orTerms.push('"@' + cleanTiktok + '"');
  }

  const loginKeywordRe = /đăng\s*nhập\s*mới|thiết\s*bị\s*mới|cảnh\s*báo\s*bảo\s*mật|vừa\s*đăng\s*nhập|new\s*login|new\s*device|logged\s*in|signed\s*in|security\s*alert|login\s*detected|device\s*type\s*:|device\s*:/i;

  let bestFreshLoginHit = null;
  let bestFreshAnyHit = null;
  let latestIgnoredUsed = null;
  const seenMsgIds = {};

  function scanFreshThreads(threads) {
    if (!threads || threads.length === 0) return;
    for (let ti = 0; ti < threads.length; ti++) {
      const thread = threads[ti];
      // Bỏ qua ngay toàn bộ thread nếu tin nhắn cuối cùng đã cũ hơn 15 phút (không tốn getMessages)
      try {
        const lastDate = thread.getLastMessageDate();
        if (lastDate && lastDate.getTime() < cutoffMs) {
          continue;
        }
      } catch (e) {}

      const msgs = thread.getMessages();
      // Duyệt từ tin mới nhất ngược về cũ nhất -> gặp tin cũ hơn 15 phút là break ngay!
      for (let mi = msgs.length - 1; mi >= 0; mi--) {
        const msg = msgs[mi];
        const msgDate = msg.getDate();
        const msgTs = msgDate ? msgDate.getTime() : 0;
        const ageMs = msgTs > 0 ? (nowMs - msgTs) : 999999999;

        // Tin nhắn trong thread xếp tăng dần theo thời gian -> cũ hơn 15 phút thì mọi tin trước đó cũng cũ hơn -> dừng ngay!
        if (ageMs > maxAgeMs) break;
        if (ageMs < -60000) continue;

        const mid = msg.getId();
        if (seenMsgIds[mid]) continue;
        seenMsgIds[mid] = true;

        // Nếu tin này nằm trong danh sách đã dùng thì bỏ qua luôn, không cần đọc plainBody/rawContent
        if (excludeMap[mid]) {
          if (!latestIgnoredUsed || msgTs > latestIgnoredUsed.ts) {
            latestIgnoredUsed = {
              msgId: mid,
              subject: msg.getSubject() || "",
              date: msgDate ? msgDate.toISOString() : "",
              ts: msgTs,
              mentionedAccount: ""
            };
          }
          continue;
        }

        // Nếu đã vượt xuống mốc cũ hơn hoặc bằng email đã nhập gần nhất -> không cần đọc tin cũ hơn nữa
        if (afterTs > 0 && msgTs <= afterTs) {
          if (!latestIgnoredUsed) {
            const subUsed = msg.getSubject() || "";
            const bodyUsed = msg.getPlainBody() || "";
            const parsedUsed = extractLoginDeviceFromEmail(subUsed, bodyUsed);
            if (doesMessageBelongToAccount(msg, clean, cleanTiktok, bodyUsed, parsedUsed.mentionedAccount)) {
              latestIgnoredUsed = {
                msgId: mid,
                subject: subUsed,
                date: msgDate ? msgDate.toISOString() : "",
                ts: msgTs,
                mentionedAccount: parsedUsed.mentionedAccount
              };
            }
          }
          break;
        }

        // Chỉ đọc subject & body cho các tin nhắn THỰC SỰ MỚI trong 15 phút
        const subject = msg.getSubject() || "";
        const plainBody = msg.getPlainBody() || "";
        const parsed = extractLoginDeviceFromEmail(subject, plainBody);

        // BẮT BUỘC xác minh từng tin nhắn bên trong thread thuộc ĐÚNG tài khoản này (tránh Gmail gộp thread!)
        if (!doesMessageBelongToAccount(msg, clean, cleanTiktok, plainBody, parsed.mentionedAccount)) {
          continue;
        }

        if (parsed.device) {
          const combined = subject + "\n" + plainBody;
          const isLoginMail = loginKeywordRe.test(combined);
          const record = {
            found: true,
            hasMail: true,
            msgId: mid,
            device: parsed.device,
            rawDevice: parsed.rawDevice,
            location: parsed.location,
            timeText: parsed.timeText,
            mentionedAccount: parsed.mentionedAccount,
            subject: subject,
            date: msgDate ? msgDate.toISOString() : "",
            ts: msgTs,
            snippet: parsed.snippet,
            isLoginMail: isLoginMail
          };

          if (isLoginMail && (!bestFreshLoginHit || msgTs > bestFreshLoginHit.ts)) {
            bestFreshLoginHit = record;
          }
          if (!bestFreshAnyHit || msgTs > bestFreshAnyHit.ts) {
            bestFreshAnyHit = record;
          }
        }
      }
    }
  }

  // Bước 1: 1 truy vấn Gmail gộp duy nhất có lọc after:<epoch> (cực nhanh, chỉ lấy tối đa 8 thread mới)
  if (orTerms.length > 0) {
    try {
      const fastQuery = 'after:' + searchAfterEpoch + ' (' + orTerms.join(' OR ') + ')';
      scanFreshThreads(GmailApp.search(fastQuery, 0, 8));
    } catch (e) {}
  }

  // Bước 2: Fallback siêu nhẹ nếu email forward mới tới vài giây chưa kịp index theo địa chỉ gốc
  if (!bestFreshLoginHit && !bestFreshAnyHit) {
    try {
      scanFreshThreads(GmailApp.search('after:' + searchAfterEpoch, 0, 8));
    } catch (e) {}
  }

  const chosen = bestFreshLoginHit || bestFreshAnyHit;
  if (chosen) {
    chosen.stale = false;
    chosen.alreadyUsed = false;
    return chosen;
  }

  if (latestIgnoredUsed) {
    return {
      found: false,
      stale: false,
      alreadyUsed: true,
      hasMail: true,
      msgId: latestIgnoredUsed.msgId,
      device: "",
      subject: latestIgnoredUsed.subject,
      date: latestIgnoredUsed.date,
      ts: latestIgnoredUsed.ts,
      mentionedAccount: latestIgnoredUsed.mentionedAccount,
      message: "Email đăng nhập gần nhất đã được thêm vào thiết bị rồi — chỉ quét email đăng nhập mới hơn."
    };
  }

  // Bước 3: Kiểm tra siêu nhẹ xem có email cũ hơn 15 phút không (chỉ lấy đúng 1 thread, không đọc rawContent)
  if (orTerms.length > 0) {
    try {
      const staleThreads = GmailApp.search('(' + orTerms.join(' OR ') + ')', 0, 1);
      if (staleThreads && staleThreads.length > 0) {
        const lastDate = staleThreads[0].getLastMessageDate();
        const lastTs = lastDate ? lastDate.getTime() : 0;
        if (lastTs > 0 && (nowMs - lastTs) > maxAgeMs) {
          const minsAgo = Math.max(16, Math.floor((nowMs - lastTs) / 60000));
          return {
            found: false,
            stale: true,
            alreadyUsed: false,
            hasMail: true,
            msgId: "",
            device: "",
            subject: staleThreads[0].getFirstMessageSubject() || "",
            date: lastDate.toISOString(),
            ts: lastTs,
            mentionedAccount: "",
            message: "Email đăng nhập gần nhất đã cũ (" + (minsAgo >= 60 ? Math.floor(minsAgo / 60) + " giờ" : minsAgo + " phút") + " trước) — chỉ lấy trong vòng 15 phút gần đây."
          };
        }
      }
    } catch (e) {}
  }

  return {
    found: false,
    stale: false,
    alreadyUsed: false,
    hasMail: false,
    device: "",
    message: "Chưa có email đăng nhập mới nào thuộc tài khoản này trong vòng 15 phút qua."
  };
}

/**
 * Ghi nhận lịch sử thao tác thiết bị
 */
function logDeviceAction(account, actionType, device) {
  const lock = LockService.getScriptLock();
  try {
    if (lock.tryLock(5000)) {
      const ss = getMasterSpreadsheet();
      let logSheet = ss.getSheetByName("Device_Logs");
      if (!logSheet) {
        logSheet = ss.insertSheet("Device_Logs");
        logSheet.appendRow(["Thời gian", "Tài khoản", "Hành động", "Thiết bị"]);
      }
      logSheet.appendRow([new Date(), account, actionType, device]);
    }
  } catch (e) {
  } finally {
    try { lock.releaseLock(); } catch (_) {}
  }
  return true;
}

function saveColumnWidths(widths) {
  try {
    PropertiesService.getScriptProperties().setProperty("2FA_COLUMN_WIDTHS", JSON.stringify(widths));
  } catch (e) {}
  return true;
}

function getColumnWidths() {
  try {
    const str = PropertiesService.getScriptProperties().getProperty("2FA_COLUMN_WIDTHS");
    return str ? JSON.parse(str) : null;
  } catch (e) {
    return null;
  }
}

/**
 * Cập nhật TikTok ID trực tiếp trên trang tính Tkhoan
 */
function updateTiktokIdToMasterSheet(targetEmail, targetName, newTiktokId, targetSheetName) {
  const lock = LockService.getScriptLock();
  if (!lock.tryLock(10000)) {
    throw new Error("Hệ thống đang bận lưu dữ liệu, vui lòng thử lại sau vài giây.");
  }
  try {
    const ss = getMasterSpreadsheet();
    const sheet = ss.getSheetByName("Tkhoan");
    if (!sheet) throw new Error("Không tìm thấy trang tính Tkhoan");

    const cleanEmail = (targetEmail || "").toString().trim().toLowerCase();
    const cleanName = (targetName || "").toString().trim().toLowerCase();
    const cleanTiktok = (newTiktokId || "").toString().trim().replace(/^@+/, "");
    const normSheet = (targetSheetName || "").toString().trim().toLowerCase();

    const values = sheet.getDataRange().getValues();
    const bounds = resolveTkhoanSectionBounds(values);

    const isAccMoi = normSheet.includes("mới") || normSheet.includes("moi") || normSheet.includes("waiting");
    const isRetire = normSheet.includes("retire");
    const isIdolTeam = normSheet.includes("idol team") || normSheet === "idol";
    const isVelion = normSheet.includes("velion");
    const isPrimeRadiant = normSheet.includes("prime radiant") || normSheet.includes("radiant");
    const isPassionStar = !isIdolTeam && !isPrimeRadiant && normSheet.includes("passion");

    function matchRow(em, nm) {
      if (cleanEmail && em === cleanEmail) return true;
      if (!cleanEmail && cleanName && nm === cleanName) return true;
      return false;
    }

    if (isAccMoi) {
      const startIdx = bounds.accMoiStartRow !== -1 ? bounds.accMoiStartRow : 45;
      const endIdx = bounds.accMoiEndRow !== -1 ? bounds.accMoiEndRow : values.length;
      for (let i = startIdx; i < endIdx && i < values.length; i++) {
        const em = (values[i][12] || "").toString().trim().toLowerCase();
        const nm = (values[i][15] || "").toString().trim().toLowerCase();
        if (matchRow(em, nm)) {
          sheet.getRange(i + 1, 17).setValue(cleanTiktok); // Cột Q
          return { success: true, row: i + 1, tiktokId: cleanTiktok };
        }
      }
    } else if (isRetire) {
      const endIdx = Math.min(106, values.length);
      for (let i = 2; i < endIdx; i++) {
        const row = values[i];
        if (row.length > 26 && matchRow((row[22] || "").toString().trim().toLowerCase(), (row[25] || "").toString().trim().toLowerCase())) {
          sheet.getRange(i + 1, 27).setValue(cleanTiktok); // Cột AA
          return { success: true, row: i + 1, tiktokId: cleanTiktok };
        }
        if (row.length > 35 && matchRow((row[31] || "").toString().trim().toLowerCase(), (row[34] || "").toString().trim().toLowerCase())) {
          sheet.getRange(i + 1, 36).setValue(cleanTiktok); // Cột AJ
          return { success: true, row: i + 1, tiktokId: cleanTiktok };
        }
      }
    } else {
      const range = isPrimeRadiant
        ? bounds.primeRadiant
        : isPassionStar
          ? bounds.passionStar
          : isVelion
            ? bounds.velion
            : isIdolTeam
              ? bounds.idolTeam
              : { start: bounds.mainDataStart, end: values.length };
      for (let i = Math.max(0, range.start); i < Math.min(values.length, range.end); i++) {
        const em = (values[i][1] || "").toString().trim().toLowerCase();
        const nm = (values[i][4] || "").toString().trim().toLowerCase();
        if (matchRow(em, nm)) {
          sheet.getRange(i + 1, 6).setValue(cleanTiktok); // Cột F
          return { success: true, row: i + 1, tiktokId: cleanTiktok };
        }
      }
    }

    throw new Error("Không tìm thấy tài khoản tương ứng để cập nhật TikTok ID.");
  } finally {
    lock.releaseLock();
  }
}

