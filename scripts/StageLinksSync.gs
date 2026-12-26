/**
 * PASSION STAR — APPS SCRIPT 3-TRONG-1 ĐỒNG BỘ TỨC THÌ LINK NHẠC & BACKGROUND
 * 1. doGet(e)          : Đọc trực tiếp Google Sheet KHÔNG CACHE (lấy cả URL thuần lẫn Hyperlink Ctrl+K)
 * 2. doPost(e)         : Ghi ngược Link Nhạc & Link Background từ Web vào đúng ô Google Sheet
 * 3. onSheetEditNotify : Trigger khi sửa bất kỳ ô nào trên Sheet -> báo tức thì sang Firebase (~1-2s)
 *                        để mc-music.html & host-background.html tự cập nhật không cần bấm Làm mới!
 *
 * HƯỚNG DẪN CÀI 1 LẦN TRÊN GOOGLE SHEET:
 *  - Bước 1: Mở Google Sheet Link Nhạc -> Tiện ích mở rộng -> Apps Script -> Dán toàn bộ mã này -> Lưu.
 *  - Bước 2: Triển khai -> Lần triển khai mới -> Ứng dụng web -> Quyền truy cập: "Bất kỳ ai" -> Copy URL /exec dán vào Web.
 *  - Bước 3: Chọn hàm "setupRealtimeTrigger" trên thanh công cụ -> bấm "Chạy" (cấp quyền 1 lần) để bật báo tức thì khi gõ!
 */

var FIREBASE_PROJECT_ID = "passionstar-2014d";

function extractFirstRichLink_(richVal) {
  if (!richVal) return "";
  try {
    var direct = richVal.getLinkUrl();
    if (direct) return String(direct).trim();
    var runs = richVal.getRuns() || [];
    for (var i = 0; i < runs.length; i++) {
      var u = runs[i].getLinkUrl();
      if (u) return String(u).trim();
    }
  } catch (_) {}
  return "";
}

function extractUrlFromText_(text) {
  var m = String(text || "").match(/https?:\/\/[^\s<>"']+/i);
  return m ? m[0].replace(/[),.;]+$/, "") : "";
}

function extractUrlFromFormula_(formula) {
  var m = String(formula || "").match(/HYPERLINK\s*\(\s*"([^"]+)"/i);
  return m ? m[1].trim() : "";
}

function doGet(e) {
  try {
    var p = (e && e.parameter) ? e.parameter : {};
    var sheetId = String(p.sheetId || "").trim();
    var gid = String(p.gid || "0").trim();
    var ss = sheetId ? SpreadsheetApp.openById(sheetId) : SpreadsheetApp.getActiveSpreadsheet();
    var sheet = ss.getSheets().filter(function(s) { return String(s.getSheetId()) === gid; })[0] || ss.getSheets()[0];

    var range = sheet.getDataRange();
    var values = range.getDisplayValues();
    var richVals = range.getRichTextValues();
    var formulas = range.getFormulas();
    var rows = [];

    for (var r = 0; r < values.length; r++) {
      var rowOut = [];
      for (var c = 0; c < values[r].length; c++) {
        var txt = String(values[r][c] || "").trim();
        var url = extractFirstRichLink_(richVals[r] && richVals[r][c])
          || extractUrlFromFormula_(formulas[r] && formulas[r][c])
          || extractUrlFromText_(txt);
        rowOut.push({ text: txt, url: url });
      }
      rows.push(rowOut);
    }

    return ContentService.createTextOutput(JSON.stringify({
      ok: true,
      sheetId: ss.getId(),
      gid: String(sheet.getSheetId()),
      fetchedAt: new Date().toISOString(),
      rows: rows
    })).setMimeType(ContentService.MimeType.JSON);
  } catch (err) {
    return ContentService.createTextOutput(JSON.stringify({ ok: false, error: String(err) }))
      .setMimeType(ContentService.MimeType.JSON);
  }
}

function doPost(e) {
  try {
    var payload = JSON.parse(e.postData.contents);
    var ss = SpreadsheetApp.openById(payload.sheetId);
    var gid = String(payload.gid || "0");
    var sheet = ss.getSheets().filter(function(s) { return String(s.getSheetId()) === gid; })[0] || ss.getSheets()[0];
    var data = sheet.getDataRange().getDisplayValues();

    function norm(s) { return String(s || "").trim().toUpperCase().replace(/[\s:_\-.\/]+/g, ""); }
    function matchField(label, field) {
      var s = String(label || "");
      return field === "music" ? (/NHẠC|NHAC/i.test(s) && !/BACKGROUND/i.test(s)) : /BACKGROUND/i.test(s);
    }

    var headerRow = -1;
    for (var r = 0; r < Math.min(data.length, 10); r++) {
      var c0 = String(data[r][0] || "").toUpperCase();
      if (c0.indexOf("NHÓM") >= 0 || c0.indexOf("NHOM") >= 0) { headerRow = r; break; }
    }
    if (headerRow < 0) headerRow = 2;

    var written = [];
    (payload.updates || []).forEach(function(u) {
      var field = u.field || "bg";
      var targetRow = -1, targetCol = -1;
      if (u.kind === "dt") {
        for (var r = headerRow + 1; r < Math.min(data.length, headerRow + 6); r++) {
          if (matchField(data[r][2], field)) { targetRow = r + 1; targetCol = 4; break; }
        }
      } else if (u.kind === "r1") {
        var inTeam = false;
        for (var r = headerRow + 1; r < data.length; r++) {
          var c0 = String(data[r][0] || "").trim();
          if (c0) inTeam = (norm(c0) === norm(u.teamName));
          if (inTeam && matchField(data[r][1], field)) { targetRow = r + 1; targetCol = 3; break; }
        }
      } else if (u.kind === "solo") {
        var soloCol = 6 + (Number(u.soloIdx) || 0);
        for (var c = 5; c < data[headerRow].length; c++) {
          if (u.roundLabel && norm(data[headerRow][c]) === norm(u.roundLabel)) { soloCol = c + 1; break; }
        }
        var inTeam = false, inMember = false;
        for (var r = headerRow + 1; r < data.length; r++) {
          var c0 = String(data[r][0] || "").trim();
          var c3 = String(data[r][3] || "").trim();
          if (c0) { inTeam = (norm(c0) === norm(u.teamName)); inMember = false; }
          if (inTeam && c3) inMember = (norm(c3) === norm(u.memberName));
          if (inTeam && inMember && matchField(data[r][4], field)) { targetRow = r + 1; targetCol = soloCol; break; }
        }
      }

      if (targetRow > 0 && targetCol > 0) {
        sheet.getRange(targetRow, targetCol).setValue(u.value || "");
        written.push({ key: u.key, field: field, row: targetRow, col: targetCol });
      }
    });

    return ContentService.createTextOutput(JSON.stringify({ ok: true, written: written }))
      .setMimeType(ContentService.MimeType.JSON);
  } catch (err) {
    return ContentService.createTextOutput(JSON.stringify({ ok: false, error: String(err) }))
      .setMimeType(ContentService.MimeType.JSON);
  }
}

function pingFirebaseSheetChanged_(sheetId, gid) {
  var sig = String(sheetId || "") + "__" + String(gid || "0");
  var url = "https://firestore.googleapis.com/v1/projects/" + FIREBASE_PROJECT_ID
    + "/databases/(default)/documents/system_config/guild_music_board"
    + "?updateMask.fieldPaths=sheetChangedAt&updateMask.fieldPaths=sheetChangedSig";

  var body = {
    fields: {
      sheetChangedAt: { integerValue: String(Date.now()) },
      sheetChangedSig: { stringValue: sig }
    }
  };

  UrlFetchApp.fetch(url, {
    method: "patch",
    contentType: "application/json",
    payload: JSON.stringify(body),
    muteHttpExceptions: true
  });
}

/**
 * Installable Trigger: Tự chạy mỗi khi có người chỉnh sửa ô trên Google Sheet
 * -> Chỉ tốn 1 Firestore Write, giúp mc-music.html & host-background.html tự cập nhật sau ~1-2s!
 */
function onSheetEditNotify(e) {
  try {
    var sheet = (e && e.range) ? e.range.getSheet() : SpreadsheetApp.getActiveSheet();
    var ss = sheet ? sheet.getParent() : SpreadsheetApp.getActiveSpreadsheet();
    if (!ss || !sheet) return;

    // Chống bắn trùng nhiều lần trong 1 giây khi dán hàng loạt
    var cache = CacheService.getScriptCache();
    var lockKey = "ps_ping_" + ss.getId() + "_" + sheet.getSheetId();
    if (cache.get(lockKey)) return;
    cache.put(lockKey, "1", 1);

    pingFirebaseSheetChanged_(ss.getId(), sheet.getSheetId());
  } catch (err) {
    Logger.log("onSheetEditNotify error: " + err);
  }
}

/**
 * Chạy hàm này ĐÚNG 1 LẦN trong Apps Script để tự động cài đặt Trigger "Khi chỉnh sửa"
 */
function setupRealtimeTrigger() {
  var ss = SpreadsheetApp.getActiveSpreadsheet();
  if (!ss) throw new Error("Hãy mở Apps Script từ trong file Google Sheet (Tiện ích mở rộng -> Apps Script).");
  var triggers = ScriptApp.getProjectTriggers();
  for (var i = 0; i < triggers.length; i++) {
    if (triggers[i].getHandlerFunction() === "onSheetEditNotify") {
      ScriptApp.deleteTrigger(triggers[i]);
    }
  }
  ScriptApp.newTrigger("onSheetEditNotify").forSpreadsheet(ss).onEdit().create();
  pingFirebaseSheetChanged_(ss.getId(), ss.getActiveSheet().getSheetId());
}
