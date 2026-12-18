// ============================================================================
// PASSION STAR — CONTROL CENTER & ASSISTANT ACCESS SYSTEM (GAS BACKEND v2.0)
// Sheet Config ID: 1eFBrgyIj1xr1-3CKIcEExbnYbmtVWdwgqd24B-EDo1s
// ============================================================================

var BOT_TOKEN = "8929127135:AAFcDu0_tadv4AgM1jlpRoTWs5QwTgL2QkM".trim();
var ADMIN_CHAT_ID = "1040888060";
var SPREADSHEET_ID = "1eFBrgyIj1xr1-3CKIcEExbnYbmtVWdwgqd24B-EDo1s";
var ADMIN_PIN = "090894";
var OTP_TTL_MS = 60 * 60 * 1000; // 60 phút

// ============================================================================
// 1. ĐỌC DỮ LIỆU TỪ SHEET CONFIG
// ============================================================================
function getGroupsData() {
  var ss = SpreadsheetApp.openById(SPREADSHEET_ID);
  var sheet = ss.getSheetByName("Config");
  if (!sheet) return {};

  var data = sheet.getDataRange().getValues();
  var groups = {};

  for (var i = 1; i < data.length; i++) {
    var rawId = data[i][0] ? data[i][0].toString().trim() : "";
    if (!rawId) continue;

    var teamId = rawId.toUpperCase();
    var teamName = data[i][1] ? data[i][1].toString().trim() : rawId;
    var idolsRaw = data[i][2] ? data[i][2].toString().split(",") : [];
    var idols = idolsRaw
      .map(function (item) { return item.trim(); })
      .filter(function (item) { return item !== ""; });

    groups[teamId] = {
      id: teamId,
      name: teamName,
      idols: idols,
      link1: data[i][3] ? data[i][3].toString().trim() : "",
      link2: data[i][4] ? data[i][4].toString().trim() : ""
    };
  }
  return groups;
}

// ============================================================================
// 2. ĐIỀU HƯỚNG WEB (HỖ TRỢ MỞ TRỰC TIẾP GAS HOẶC PING API)
// ============================================================================
function doGet(e) {
  var params = (e && e.parameter) ? e.parameter : {};

  if (params.action === "getGroupsData") {
    return jsonResponse({ success: true, data: getGroupsData() });
  }

  var groupsData = getGroupsData();

  if (params.page === "log") {
    try {
      var logTpl = HtmlService.createTemplateFromFile("LogForm");
      logTpl.groupsData = JSON.stringify(groupsData);
      return logTpl.evaluate()
        .setTitle("Báo Cáo In/Out Trợ Lý")
        .setXFrameOptionsMode(HtmlService.XFrameOptionsMode.ALLOWALL);
    } catch (err) {
      return jsonResponse({ success: true, message: "Control Center GAS API v2.0 đang hoạt động." });
    }
  }

  if (params.group) {
    var gKey = params.group.toString().toUpperCase().trim();
    if (groupsData[gKey]) {
      try {
        var userTpl = HtmlService.createTemplateFromFile("User");
        userTpl.groupId = gKey;
        userTpl.groupName = groupsData[gKey].name;
        userTpl.idols = groupsData[gKey].idols;
        return userTpl.evaluate()
          .setTitle("Đăng Ký Quyền - " + userTpl.groupName)
          .setXFrameOptionsMode(HtmlService.XFrameOptionsMode.ALLOWALL);
      } catch (err2) {
        return jsonResponse({ success: true, group: groupsData[gKey] });
      }
    }
  }

  try {
    var adminTpl = HtmlService.createTemplateFromFile("Index");
    adminTpl.groupsData = JSON.stringify(groupsData);
    return adminTpl.evaluate()
      .setTitle("Trung Tâm Điều Khiển")
      .setXFrameOptionsMode(HtmlService.XFrameOptionsMode.ALLOWALL);
  } catch (err3) {
    return jsonResponse({ success: true, version: "2.0", groupsCount: Object.keys(groupsData).length });
  }
}

// ============================================================================
// 3. API TỔNG HỢP (TELEGRAM WEBHOOK + VERCEL WEB APP)
// ============================================================================
function doPost(e) {
  if (!e || !e.postData || !e.postData.contents) {
    return jsonResponse({ success: false, error: "Empty request body" });
  }

  var data;
  try {
    data = JSON.parse(e.postData.contents);
  } catch (err) {
    return jsonResponse({ success: false, error: "Invalid JSON payload" });
  }

  // --- A. XỬ LÝ CALLBACK TỪ TELEGRAM ---
  if (data.callback_query) {
    var cb = data.callback_query;
    var cbData = cb.data || "";
    if (cbData.indexOf("KICK_") === 0) {
      var parts = cbData.split("_");
      if (parts.length >= 3) {
        var groupId = parts[1];
        var emailToKick = parts.slice(2).join("_");
        var res = webRemoveEmail(groupId, emailToKick);
        var alertMsg = res.success ? "Đã thu hồi quyền: " + emailToKick : "Lỗi: " + res.message;
        try {
          callTelegramApi("answerCallbackQuery", {
            callback_query_id: cb.id,
            text: alertMsg,
            show_alert: true
          });
        } catch (tgErr) {}
      }
    }
    return ContentService.createTextOutput("OK");
  }

  // --- B. XỬ LÝ LỆNH TỪ FRONTEND WEB APP ---
  if (data.action) {
    try {
      var action = data.action;
      var args = Array.isArray(data.args) ? data.args : [];
      var result;

      switch (action) {
        case "getGroupsData":
          result = getGroupsData();
          break;
        case "verifyAdminPin":
          result = verifyAdminPin(args[0]);
          break;
        case "webGenerateCode":
          result = webGenerateCode(args[0], args[1]);
          break;
        case "invalidateOTP":
          result = invalidateOTP(args[0]);
          break;
        case "getActiveOtps":
          result = getActiveOtps();
          break;
        case "webGetLinks":
          result = webGetLinks(args[0]);
          break;
        case "webRemoveEmail":
          result = webRemoveEmail(args[0], args[1]);
          break;
        case "getAuditLogs":
          result = getAuditLogs(args[0]);
          break;
        case "getInOutLogs":
          result = getInOutLogs(args[0]);
          break;
        case "addTeam":
          result = addTeam(args[0], args[1], args[2], args[3]);
          break;
        case "updateTeam":
          result = updateTeam(args[0], args[1], args[2], args[3]);
          break;
        case "deleteTeam":
          result = deleteTeam(args[0]);
          break;
        case "addIdol":
          result = addIdol(args[0], args[1]);
          break;
        case "removeIdol":
          result = removeIdol(args[0], args[1]);
          break;
        case "webSubmitUserForm":
          result = webSubmitUserForm(args[0]);
          break;
        case "webSubmitLog":
          result = webSubmitLog(args[0]);
          break;
        case "grantSheetAccess":
          result = grantSheetAccess(args[0]);
          break;
        case "revokeSheetAccess":
          result = revokeSheetAccess(args[0]);
          break;
        case "syncConfigFromFirebase":
          result = syncConfigFromFirebase(args[0]);
          break;
        default:
          throw new Error("Không tìm thấy action: " + action);
      }

      return jsonResponse({ success: true, data: result });
    } catch (error) {
      return jsonResponse({ success: false, error: error.message || error.toString() });
    }
  }

  return ContentService.createTextOutput("OK");
}

function jsonResponse(obj) {
  return ContentService.createTextOutput(JSON.stringify(obj))
    .setMimeType(ContentService.MimeType.JSON);
}

// ============================================================================
// 4. XÁC THỰC & QUẢN LÝ MÃ OTP
// ============================================================================
function verifyAdminPin(pin) {
  return String(pin || "").trim() === ADMIN_PIN;
}

function webGenerateCode(groupId, customRegisterBaseUrl) {
  var gId = String(groupId || "").toUpperCase().trim();
  var groupsData = getGroupsData();
  var group = groupsData[gId];
  if (!group) {
    return { success: false, message: "Không tìm thấy Team: " + gId };
  }

  var safeGroupTag = group.name.toUpperCase().replace(/[^A-Z0-9]/g, "");
  var randomCode = Math.floor(100000 + Math.random() * 900000) + "_" + (safeGroupTag || gId);
  var expiresAt = new Date().getTime() + OTP_TTL_MS;

  var props = PropertiesService.getScriptProperties();
  props.setProperty("CODE_" + gId, randomCode);
  props.setProperty("EXPIRE_" + gId, String(expiresAt));

  var gasLink = ScriptApp.getService().getUrl() + "?group=" + encodeURIComponent(gId);
  var webLink = customRegisterBaseUrl
    ? customRegisterBaseUrl + (customRegisterBaseUrl.indexOf("?") > -1 ? "&" : "?") + "group=" + encodeURIComponent(gId)
    : gasLink;

  return {
    success: true,
    code: randomCode,
    link: webLink,
    gasLink: gasLink,
    expiresAt: expiresAt,
    teamName: group.name,
    message: "Đã cấp mã OTP mới"
  };
}

function invalidateOTP(groupId) {
  var gId = String(groupId || "").toUpperCase().trim();
  var props = PropertiesService.getScriptProperties();
  props.deleteProperty("CODE_" + gId);
  props.deleteProperty("EXPIRE_" + gId);
  return { success: true, message: "Đã thu hồi mã OTP của team " + gId };
}

function getActiveOtps() {
  var props = PropertiesService.getScriptProperties().getProperties();
  var now = new Date().getTime();
  var active = {};

  for (var key in props) {
    if (key.indexOf("CODE_") === 0) {
      var gId = key.substring(5);
      var exp = parseInt(props["EXPIRE_" + gId] || "0", 10);
      if (exp > now) {
        active[gId] = { code: props[key], expiresAt: exp };
      }
    }
  }
  return active;
}

function webGetLinks(groupId) {
  var gId = String(groupId || "").toUpperCase().trim();
  var groupsData = getGroupsData();
  var group = groupsData[gId];
  if (!group) {
    return { success: false, message: "Không tìm thấy Team." };
  }
  return {
    success: true,
    name: group.name,
    link1: group.link1,
    link2: group.link2
  };
}

// ============================================================================
// 5. THU HỒI QUYỀN TRUY CẬP BẢNG TÍNH
// ============================================================================
function webRemoveEmail(groupId, emailsText) {
  var gId = String(groupId || "").toUpperCase().trim();
  var group = getGroupsData()[gId];
  if (!group) {
    return { success: false, message: "Không tìm thấy Team: " + gId };
  }

  var emailsToRemove = String(emailsText || "")
    .split(/[,\n;\s]+/)
    .map(function (e) { return e.trim().toLowerCase(); })
    .filter(function (e) { return /^[a-z0-9._%+-]+@gmail\.com$/i.test(e); });

  // Loại bỏ trùng lặp
  var uniqueEmails = [];
  for (var u = 0; u < emailsToRemove.length; u++) {
    if (uniqueEmails.indexOf(emailsToRemove[u]) === -1) {
      uniqueEmails.push(emailsToRemove[u]);
    }
  }

  if (uniqueEmails.length === 0) {
    return { success: false, message: "Không tìm thấy địa chỉ Gmail hợp lệ." };
  }

  var sheetUrls = [];
  if (group.link1) sheetUrls.push(group.link1);
  if (group.link2) sheetUrls.push(group.link2);

  var processedFiles = 0;
  for (var i = 0; i < sheetUrls.length; i++) {
    var match = sheetUrls[i].match(/\/d\/([a-zA-Z0-9-_]+)/);
    if (match && match[1]) {
      try {
        var file = DriveApp.getFileById(match[1]);
        processedFiles++;
        for (var k = 0; k < uniqueEmails.length; k++) {
          try { file.removeViewer(uniqueEmails[k]); } catch (errV) {}
          try { file.removeEditor(uniqueEmails[k]); } catch (errE) {}
        }
      } catch (e) {}
    }
  }

  for (var m = 0; m < uniqueEmails.length; m++) {
    writeAuditLog("Admin", uniqueEmails[m], group.name, "-", "Thu hồi quyền trên " + processedFiles + " bảng");
  }

  return {
    success: true,
    count: uniqueEmails.length,
    files: processedFiles,
    message: "Đã quét " + processedFiles + " bảng và thu hồi quyền cho " + uniqueEmails.length + " email."
  };
}

// ============================================================================
// 6. QUẢN LÝ TEAM & IDOL TRÊN SHEET CONFIG
// ============================================================================
function addTeam(teamName, idolsString, customLink1, customLink2) {
  try {
    var cleanName = String(teamName || "").trim();
    if (!cleanName) return { success: false, message: "Tên Team không được để trống." };

    var ss = SpreadsheetApp.openById(SPREADSHEET_ID);
    var sheet = ss.getSheetByName("Config");

    var link1 = String(customLink1 || "").trim();
    var link2 = String(customLink2 || "").trim();

    if (!link1) {
      var newSheet1 = SpreadsheetApp.create("Bảng Làm Việc 1 - " + cleanName);
      newSheet1.setSharing(DriveApp.Access.ANYONE_WITH_LINK, DriveApp.Permission.VIEW);
      link1 = newSheet1.getUrl();
    }
    if (!link2) {
      var newSheet2 = SpreadsheetApp.create("Bảng Làm Việc 2 - " + cleanName);
      newSheet2.setSharing(DriveApp.Access.ANYONE_WITH_LINK, DriveApp.Permission.VIEW);
      link2 = newSheet2.getUrl();
    }

    var teamCode = cleanName
      .normalize("NFD")
      .replace(/[\u0300-\u036f]/g, "")
      .replace(/[^a-zA-Z0-9:]/g, "")
      .toUpperCase();

    var existing = getGroupsData();
    if (!teamCode || existing[teamCode]) {
      teamCode = (teamCode || "TEAM") + "_" + String(new Date().getTime()).slice(-4);
    }

    var cleanIdols = String(idolsString || "")
      .split(",")
      .map(function (s) { return s.trim().toUpperCase(); })
      .filter(function (s) { return s !== ""; })
      .join(", ");

    sheet.appendRow([teamCode, cleanName, cleanIdols, link1, link2]);
    return {
      success: true,
      teamId: teamCode,
      link1: link1,
      link2: link2,
      message: "Đã tạo Team " + cleanName + " thành công."
    };
  } catch (e) {
    return { success: false, message: e.message };
  }
}

function updateTeam(groupId, newTeamName, newLink1, newLink2) {
  try {
    var gId = String(groupId || "").toUpperCase().trim();
    var sheet = SpreadsheetApp.openById(SPREADSHEET_ID).getSheetByName("Config");
    var data = sheet.getDataRange().getValues();

    for (var i = 1; i < data.length; i++) {
      if (data[i][0] && data[i][0].toString().toUpperCase().trim() === gId) {
        if (newTeamName && String(newTeamName).trim()) {
          sheet.getRange(i + 1, 2).setValue(String(newTeamName).trim());
        }
        if (typeof newLink1 === "string") {
          sheet.getRange(i + 1, 4).setValue(newLink1.trim());
        }
        if (typeof newLink2 === "string") {
          sheet.getRange(i + 1, 5).setValue(newLink2.trim());
        }
        return { success: true, message: "Đã cập nhật thông tin Team " + (newTeamName || gId) };
      }
    }
    return { success: false, message: "Không tìm thấy Team: " + gId };
  } catch (e) {
    return { success: false, message: e.message };
  }
}

function deleteTeam(groupId) {
  try {
    var gId = String(groupId || "").toUpperCase().trim();
    var sheet = SpreadsheetApp.openById(SPREADSHEET_ID).getSheetByName("Config");
    var data = sheet.getDataRange().getValues();

    for (var i = 1; i < data.length; i++) {
      if (data[i][0] && data[i][0].toString().toUpperCase().trim() === gId) {
        sheet.deleteRow(i + 1);
        return { success: true, message: "Đã xoá Team " + gId + " khỏi danh sách." };
      }
    }
    return { success: false, message: "Không tìm thấy Team: " + gId };
  } catch (e) {
    return { success: false, message: e.message };
  }
}

function addIdol(groupId, newIdolName) {
  try {
    var gId = String(groupId || "").toUpperCase().trim();
    var cleanIdol = String(newIdolName || "").trim().toUpperCase();
    if (!cleanIdol) return { success: false, message: "Tên Idol không được để trống." };

    var sheet = SpreadsheetApp.openById(SPREADSHEET_ID).getSheetByName("Config");
    var data = sheet.getDataRange().getValues();

    for (var i = 1; i < data.length; i++) {
      if (data[i][0] && data[i][0].toString().toUpperCase().trim() === gId) {
        var currentList = data[i][2]
          ? data[i][2].toString().split(",").map(function (s) { return s.trim(); }).filter(function (s) { return s !== ""; })
          : [];

        var duplicated = currentList.some(function (item) {
          return item.toUpperCase() === cleanIdol;
        });
        if (duplicated) {
          return { success: false, message: "Idol " + cleanIdol + " đã có trong Team này." };
        }

        currentList.push(cleanIdol);
        sheet.getRange(i + 1, 3).setValue(currentList.join(", "));
        return { success: true, message: "Đã thêm Idol " + cleanIdol + " vào Team." };
      }
    }
    return { success: false, message: "Không tìm thấy Team." };
  } catch (e) {
    return { success: false, message: e.message };
  }
}

function removeIdol(groupId, idolNameToRemove) {
  try {
    var gId = String(groupId || "").toUpperCase().trim();
    var target = String(idolNameToRemove || "").trim().toUpperCase();
    var sheet = SpreadsheetApp.openById(SPREADSHEET_ID).getSheetByName("Config");
    var data = sheet.getDataRange().getValues();

    for (var i = 1; i < data.length; i++) {
      if (data[i][0] && data[i][0].toString().toUpperCase().trim() === gId) {
        var currentIdols = data[i][2] ? data[i][2].toString().split(",") : [];
        var updatedIdols = currentIdols
          .map(function (item) { return item.trim(); })
          .filter(function (item) { return item !== "" && item.toUpperCase() !== target; })
          .join(", ");
        sheet.getRange(i + 1, 3).setValue(updatedIdols);
        return { success: true, message: "Đã xoá Idol " + idolNameToRemove + " khỏi Team." };
      }
    }
    return { success: false, message: "Không tìm thấy Team." };
  } catch (e) {
    return { success: false, message: e.message };
  }
}

// ============================================================================
// 7. NHẬT KÝ CẤP QUYỀN & NHẬT KÝ IN/OUT
// ============================================================================
function getAuditLogs(limitCount) {
  var sheet = SpreadsheetApp.openById(SPREADSHEET_ID).getSheetByName("LogCapQuyen");
  if (!sheet) return [];
  var data = sheet.getDataRange().getValues();
  if (data.length <= 1) return [];

  var maxRows = parseInt(limitCount, 10) || 40;
  var logs = [];
  var startIdx = Math.max(1, data.length - maxRows);
  for (var i = data.length - 1; i >= startIdx; i--) {
    logs.push(data[i].map(function (cell) {
      if (cell instanceof Date) {
        return Utilities.formatDate(cell, "GMT+7", "dd/MM/yyyy HH:mm:ss");
      }
      return cell !== null && cell !== undefined ? String(cell) : "";
    }));
  }
  return logs;
}

function getInOutLogs(limitCount) {
  var sheet = SpreadsheetApp.openById(SPREADSHEET_ID).getSheetByName("Logs");
  if (!sheet) return [];
  var data = sheet.getDataRange().getValues();
  if (data.length <= 1) return [];

  var maxRows = parseInt(limitCount, 10) || 40;
  var logs = [];
  var startIdx = Math.max(1, data.length - maxRows);
  for (var i = data.length - 1; i >= startIdx; i--) {
    logs.push(data[i].map(function (cell) {
      if (cell instanceof Date) {
        return Utilities.formatDate(cell, "GMT+7", "dd/MM/yyyy HH:mm:ss");
      }
      return cell !== null && cell !== undefined ? String(cell) : "";
    }));
  }
  return logs;
}

function writeAuditLog(name, email, team, idol, action) {
  try {
    var ss = SpreadsheetApp.openById(SPREADSHEET_ID);
    var sheet = ss.getSheetByName("LogCapQuyen");
    if (!sheet) {
      sheet = ss.insertSheet("LogCapQuyen");
      sheet.appendRow(["Thời Gian", "Họ Tên", "Email", "Team", "Idol", "Trạng Thái"]);
      sheet.getRange("A1:F1").setFontWeight("bold").setBackground("#1e293b").setFontColor("white");
    }
    sheet.appendRow([
      Utilities.formatDate(new Date(), "GMT+7", "dd/MM/yyyy HH:mm:ss"),
      name,
      email,
      team,
      idol,
      action
    ]);
  } catch (e) {}
}

// ============================================================================
// 8. FORM ĐĂNG KÝ QUYỀN TRỢ LÝ & FORM BÁO CÁO IN/OUT
// ============================================================================
function webSubmitUserForm(formObject) {
  try {
    if (!formObject) return { success: false, message: "Thiếu dữ liệu đăng ký." };

    var groupsData = getGroupsData();
    var groupId = String(formObject.groupId || "").toUpperCase().trim();
    var name = String(formObject.name || "").trim();
    var email = String(formObject.email || "").trim().toLowerCase();
    var idol = String(formObject.idol || "").trim();
    var code = String(formObject.code || "").trim();

    var group = groupsData[groupId];
    if (!group) return { success: false, message: "Nhóm không tồn tại." };
    if (!name || !email || !idol || !code) {
      return { success: false, message: "Vui lòng điền đầy đủ thông tin bắt buộc." };
    }

    var props = PropertiesService.getScriptProperties();
    var savedCode = props.getProperty("CODE_" + groupId);
    var expireAt = parseInt(props.getProperty("EXPIRE_" + groupId) || "0", 10);

    if (!savedCode || code !== savedCode) {
      writeAuditLog(name, email, group.name, idol, "Nhập sai mã OTP");
      return { success: false, message: "Mã xác thực không chính xác hoặc đã được sử dụng." };
    }
    if (new Date().getTime() > expireAt) {
      writeAuditLog(name, email, group.name, idol, "Mã OTP đã hết hạn");
      return { success: false, message: "Mã xác thực đã quá hạn 60 phút. Vui lòng xin mã mới." };
    }

    // Tiêu thụ OTP ngay sau khi hợp lệ
    props.deleteProperty("CODE_" + groupId);
    props.deleteProperty("EXPIRE_" + groupId);

    var sheetUrls = [];
    if (group.link1) sheetUrls.push(group.link1);
    if (group.link2) sheetUrls.push(group.link2);

    var isUpdated = false;
    var sharedCount = 0;

    for (var j = 0; j < sheetUrls.length; j++) {
      var match = sheetUrls[j].match(/\/d\/([a-zA-Z0-9-_]+)/);
      if (match && match[1]) {
        try {
          DriveApp.getFileById(match[1]).addEditor(email);
          sharedCount++;

          var allSheets = SpreadsheetApp.openById(match[1]).getSheets();
          for (var s = 0; s < allSheets.length; s++) {
            if (allSheets[s].getName().trim().toLowerCase() === "danh_sach_truy_cap") {
              var dsSheet = allSheets[s];
              var dsData = dsSheet.getDataRange().getValues();
              for (var r = 1; r < dsData.length; r++) {
                var cellIdol = dsData[r][2] ? dsData[r][2].toString().trim().toLowerCase() : "";
                if (cellIdol === idol.toLowerCase()) {
                  dsSheet.getRange(r + 1, 1).setValue(email);
                  dsSheet.getRange(r + 1, 2).setValue(name);
                  isUpdated = true;
                  break;
                }
              }
            }
          }
        } catch (shareErr) {
          writeAuditLog(name, email, group.name, idol, "Google từ chối cấp quyền: " + shareErr.message);
        }
      }
    }

    if (isUpdated) {
      writeAuditLog(name, email, group.name, idol, "Cấp quyền và điền bảng thành công (" + sharedCount + " bảng)");
    } else {
      writeAuditLog(name, email, group.name, idol, "Đã cấp quyền (" + sharedCount + " bảng), chưa thấy vị trí Idol " + idol);
    }

    try {
      var inlineKeyboard = {
        inline_keyboard: [[{ text: "Thu hồi quyền nhanh", callback_data: "KICK_" + groupId + "_" + email }]]
      };
      callTelegramApi("sendMessage", {
        chat_id: ADMIN_CHAT_ID,
        text:
          "<b>[CẬP NHẬT] TRỢ LÝ MỚI ĐÃ ĐƯỢC CẤP QUYỀN</b>\n\n" +
          "<b>Team:</b> " + group.name + "\n" +
          "<b>Họ tên:</b> " + name + "\n" +
          "<b>Email:</b> <code>" + email + "</code>\n" +
          "<b>Idol phụ trách:</b> " + idol,
        parse_mode: "HTML",
        reply_markup: inlineKeyboard
      });
    } catch (telErr) {}

    return {
      success: true,
      message: "Đăng ký và cấp quyền thành công.",
      teamName: group.name,
      idol: idol,
      link1: group.link1,
      link2: group.link2
    };
  } catch (globalErr) {
    return { success: false, message: "Lỗi hệ thống: " + globalErr.message };
  }
}

function webSubmitLog(formObject) {
  try {
    var timestamp = Utilities.formatDate(new Date(), "GMT+7", "dd/MM/yyyy HH:mm:ss");
    var ss = SpreadsheetApp.openById(SPREADSHEET_ID);
    var sheet = ss.getSheetByName("Logs");
    if (!sheet) {
      sheet = ss.insertSheet("Logs");
      sheet.appendRow(["Thời Gian", "Trợ Lý", "Team", "Idol", "Hành Động"]);
      sheet.getRange("A1:E1").setFontWeight("bold").setBackground("#1e293b").setFontColor("white");
    }
    sheet.appendRow([timestamp, formObject.name, formObject.teamName, formObject.idol, formObject.action]);

    var isIn = String(formObject.action || "").indexOf("In") > -1;
    var statusTag = isIn ? "[IN - NHẬN ACC]" : "[OUT - TRẢ ACC]";
    try {
      callTelegramApi("sendMessage", {
        chat_id: ADMIN_CHAT_ID,
        text:
          "<b>BÁO CÁO IN/OUT TRỢ LÝ</b>\n\n" +
          "<b>Trợ lý:</b> " + formObject.name + "\n" +
          "<b>Team:</b> " + formObject.teamName + "\n" +
          "<b>Idol:</b> " + formObject.idol + "\n" +
          "<b>Trạng thái:</b> " + statusTag + " " + formObject.action + "\n" +
          "<b>Thời gian:</b> " + timestamp,
        parse_mode: "HTML"
      });
    } catch (tgErr) {}

    return { success: true, timestamp: timestamp, message: "Đã ghi nhận báo cáo." };
  } catch (e) {
    return { success: false, message: "Lỗi lưu dữ liệu: " + e.message };
  }
}

function callTelegramApi(method, payload) {
  return UrlFetchApp.fetch("https://api.telegram.org/bot" + BOT_TOKEN + "/" + method, {
    method: "post",
    contentType: "application/json",
    payload: JSON.stringify(payload),
    muteHttpExceptions: true
  });
}

// ============================================================================
// 9. CẦU NỐI FIREBASE HUB (NHẬN LINK BẢNG 1 & 2 TUỲ CHỈNH TỪ FIREBASE)
// ============================================================================
function grantSheetAccess(payload) {
  try {
    if (!payload) return { success: false, message: "Thiếu dữ liệu cấp quyền." };
    var groupId = String(payload.groupId || "").toUpperCase().trim();
    var teamName = String(payload.teamName || groupId).trim();
    var name = String(payload.name || "").trim();
    var email = String(payload.email || "").trim().toLowerCase();
    var idol = String(payload.idol || "").trim();
    var link1 = String(payload.link1 || "").trim();
    var link2 = String(payload.link2 || "").trim();

    if (!email || !/^[a-z0-9._%+-]+@gmail\.com$/i.test(email)) {
      return { success: false, message: "Địa chỉ Gmail không hợp lệ." };
    }

    var sheetUrls = [];
    if (link1) sheetUrls.push(link1);
    if (link2) sheetUrls.push(link2);

    var sharedCount = 0;
    var isUpdated = false;
    var errors = [];

    for (var j = 0; j < sheetUrls.length; j++) {
      var match = sheetUrls[j].match(/\/d\/([a-zA-Z0-9-_]+)/);
      if (match && match[1]) {
        try {
          DriveApp.getFileById(match[1]).addEditor(email);
          sharedCount++;

          var allSheets = SpreadsheetApp.openById(match[1]).getSheets();
          for (var s = 0; s < allSheets.length; s++) {
            if (allSheets[s].getName().trim().toLowerCase() === "danh_sach_truy_cap") {
              var dsSheet = allSheets[s];
              var dsData = dsSheet.getDataRange().getValues();
              for (var r = 1; r < dsData.length; r++) {
                var cellIdol = dsData[r][2] ? dsData[r][2].toString().trim().toLowerCase() : "";
                if (cellIdol === idol.toLowerCase()) {
                  dsSheet.getRange(r + 1, 1).setValue(email);
                  dsSheet.getRange(r + 1, 2).setValue(name);
                  isUpdated = true;
                  break;
                }
              }
            }
          }
        } catch (err) {
          errors.push(err.message);
        }
      }
    }

    var statusMsg = isUpdated
      ? "Cấp quyền và điền bảng thành công (" + sharedCount + " bảng)"
      : (sharedCount > 0
        ? "Đã cấp quyền (" + sharedCount + " bảng), chưa thấy vị trí Idol " + idol
        : "Không thể cấp quyền Google Drive: " + errors.join("; "));

    writeAuditLog(name, email, teamName, idol, statusMsg);

    if (sharedCount === 0 && sheetUrls.length > 0) {
      return { success: false, message: statusMsg };
    }

    try {
      var inlineKeyboard = {
        inline_keyboard: [[{ text: "Thu hồi quyền nhanh", callback_data: "KICK_" + groupId + "_" + email }]]
      };
      callTelegramApi("sendMessage", {
        chat_id: ADMIN_CHAT_ID,
        text:
          "<b>[CẬP NHẬT] TRỢ LÝ MỚI ĐÃ ĐƯỢC CẤP QUYỀN</b>\n\n" +
          "<b>Team:</b> " + teamName + "\n" +
          "<b>Họ tên:</b> " + name + "\n" +
          "<b>Email:</b> <code>" + email + "</code>\n" +
          "<b>Idol phụ trách:</b> " + idol,
        parse_mode: "HTML",
        reply_markup: inlineKeyboard
      });
    } catch (tgErr) {}

    return {
      success: true,
      sharedCount: sharedCount,
      isUpdated: isUpdated,
      statusMessage: statusMsg,
      link1: link1,
      link2: link2,
      message: "Cấp quyền thành công."
    };
  } catch (e) {
    return { success: false, message: "Lỗi hệ thống: " + e.message };
  }
}

function revokeSheetAccess(payload) {
  try {
    if (!payload) return { success: false, message: "Thiếu dữ liệu thu hồi." };
    var teamName = String(payload.teamName || payload.groupId || "").trim();
    var emailsText = String(payload.emailsText || "");
    var link1 = String(payload.link1 || "").trim();
    var link2 = String(payload.link2 || "").trim();

    var emailsToRemove = emailsText
      .split(/[,\n;\s]+/)
      .map(function (e) { return e.trim().toLowerCase(); })
      .filter(function (e) { return /^[a-z0-9._%+-]+@gmail\.com$/i.test(e); });

    var uniqueEmails = [];
    for (var u = 0; u < emailsToRemove.length; u++) {
      if (uniqueEmails.indexOf(emailsToRemove[u]) === -1) uniqueEmails.push(emailsToRemove[u]);
    }
    if (uniqueEmails.length === 0) {
      return { success: false, message: "Không có địa chỉ Gmail hợp lệ." };
    }

    var sheetUrls = [];
    if (link1) sheetUrls.push(link1);
    if (link2) sheetUrls.push(link2);

    var processedFiles = 0;
    for (var i = 0; i < sheetUrls.length; i++) {
      var match = sheetUrls[i].match(/\/d\/([a-zA-Z0-9-_]+)/);
      if (match && match[1]) {
        try {
          var file = DriveApp.getFileById(match[1]);
          processedFiles++;
          for (var k = 0; k < uniqueEmails.length; k++) {
            try { file.removeViewer(uniqueEmails[k]); } catch (e1) {}
            try { file.removeEditor(uniqueEmails[k]); } catch (e2) {}
          }
        } catch (e) {}
      }
    }

    for (var m = 0; m < uniqueEmails.length; m++) {
      writeAuditLog("Admin", uniqueEmails[m], teamName, "-", "Thu hồi quyền trên " + processedFiles + " bảng");
    }

    return {
      success: true,
      count: uniqueEmails.length,
      files: processedFiles,
      message: "Đã quét " + processedFiles + " bảng và thu hồi quyền cho " + uniqueEmails.length + " email."
    };
  } catch (e) {
    return { success: false, message: e.message };
  }
}

function syncConfigFromFirebase(groupsObj) {
  try {
    if (!groupsObj || typeof groupsObj !== "object") {
      return { success: false, message: "Dữ liệu nhóm không hợp lệ." };
    }
    var ss = SpreadsheetApp.openById(SPREADSHEET_ID);
    var sheet = ss.getSheetByName("Config");
    if (!sheet) {
      sheet = ss.insertSheet("Config");
    }

    var rows = [["Mã Team", "Tên Team", "Danh sách Idol", "Link bảng 1", "Link bảng 2"]];
    for (var key in groupsObj) {
      if (!groupsObj.hasOwnProperty(key)) continue;
      var g = groupsObj[key] || {};
      var idolsStr = Array.isArray(g.idols) ? g.idols.join(", ") : String(g.idols || "");
      rows.push([
        String(g.id || key).toUpperCase().trim(),
        String(g.name || key).trim(),
        idolsStr,
        String(g.link1 || "").trim(),
        String(g.link2 || "").trim()
      ]);
    }

    sheet.clearContents();
    sheet.getRange(1, 1, rows.length, 5).setValues(rows);
    sheet.getRange("A1:E1").setFontWeight("bold");

    return {
      success: true,
      count: rows.length - 1,
      message: "Đã đồng bộ " + (rows.length - 1) + " nhóm từ Firebase xuống Google Sheet Config."
    };
  } catch (e) {
    return { success: false, message: e.message };
  }
}
