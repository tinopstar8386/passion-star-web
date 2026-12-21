// =====================================================================
// PASSION STAR - GOOGLE DRIVE LED BACKGROUND API (DỰ ÁN ĐỘC LẬP)
// Lưu ảnh nền GỐC 100% không nén lên Google Drive (không tốn dung lượng Firebase!)
// Cách cài (30 giây):
//   1. Vào https://script.google.com -> Dự án mới (New project)
//   2. Dán toàn bộ code này -> Lưu (Ctrl+S)
//   3. Triển khai (Deploy) -> Tùy chọn triển khai mới -> Ứng dụng web (Web app)
//      - Thực thi dưới dạng: Tôi (Me)
//      - Ai có quyền truy cập: Bất kỳ ai (Anyone)
//   4. Copy link .../exec dán vào mục "Kết nối thư mục Google Drive" trên trang LED!
// =====================================================================

const DRIVE_FOLDER_NAME = "PASSION_STAR_LED_BG";

function getOrCreateLedFolder_() {
  const folders = DriveApp.getFoldersByName(DRIVE_FOLDER_NAME);
  if (folders.hasNext()) return folders.next();
  return DriveApp.createFolder(DRIVE_FOLDER_NAME);
}

function makeDriveImageUrl_(fileId) {
  // Link CDN chính chủ của Google, tải nhanh, giữ độ nét gốc (lên tới 4K) và không bị lỗi 403/CORS
  return "https://lh3.googleusercontent.com/d/" + fileId + "=w3840";
}

function makeThumbUrl_(fileId) {
  return "https://lh3.googleusercontent.com/d/" + fileId + "=w400";
}

function listDriveImages_() {
  const folder = getOrCreateLedFolder_();
  const files = folder.getFiles();
  const items = [];
  while (files.hasNext()) {
    const f = files.next();
    const mime = f.getMimeType() || "";
    if (!mime.startsWith("image/")) continue;
    const id = f.getId();
    items.push({
      id: id,
      name: f.getName(),
      sizeKB: Math.round(f.getSize() / 1024),
      url: makeDriveImageUrl_(id),
      thumb: makeThumbUrl_(id),
      updatedAt: f.getLastUpdated().getTime()
    });
  }
  items.sort(function (a, b) { return b.updatedAt - a.updatedAt; });
  return {
    status: "success",
    folderName: folder.getName(),
    folderUrl: folder.getUrl(),
    images: items.slice(0, 40)
  };
}

function doGet(e) {
  const params = (e && e.parameter) ? e.parameter : {};
  let res;
  try {
    res = listDriveImages_();
  } catch (err) {
    res = { status: "error", message: err && err.message ? err.message : String(err) };
  }
  const json = JSON.stringify(res);
  if (params.callback) {
    const cb = String(params.callback).replace(/[^a-zA-Z0-9_$.]/g, "");
    return ContentService.createTextOutput(cb + "(" + json + ");").setMimeType(ContentService.MimeType.JAVASCRIPT);
  }
  return ContentService.createTextOutput(json).setMimeType(ContentService.MimeType.JSON);
}

function doPost(e) {
  try {
    const body = JSON.parse((e && e.postData && e.postData.contents) ? e.postData.contents : "{}");
    const action = body.action || "upload";

    if (action === "list") {
      return ContentService.createTextOutput(JSON.stringify(listDriveImages_())).setMimeType(ContentService.MimeType.JSON);
    }

    if (action === "delete" && body.fileId) {
      const f = DriveApp.getFileById(String(body.fileId));
      f.setTrashed(true);
      return ContentService.createTextOutput(JSON.stringify({ status: "success", deleted: body.fileId })).setMimeType(ContentService.MimeType.JSON);
    }

    if (action === "upload") {
      const base64Data = String(body.base64 || "");
      const mimeType = String(body.mimeType || "image/png");
      const fileName = String(body.fileName || ("LED_BG_" + Date.now() + ".png"));
      if (!base64Data) throw new Error("Thiếu dữ liệu ảnh");

      const pureB64 = base64Data.indexOf(",") !== -1 ? base64Data.split(",")[1] : base64Data;
      const bytes = Utilities.base64Decode(pureB64);
      const blob = Utilities.newBlob(bytes, mimeType, fileName);

      const folder = getOrCreateLedFolder_();
      const file = folder.createFile(blob);
      file.setSharing(DriveApp.Access.ANYONE_WITH_LINK, DriveApp.Permission.VIEW);

      const id = file.getId();
      return ContentService.createTextOutput(JSON.stringify({
        status: "success",
        id: id,
        name: file.getName(),
        sizeKB: Math.round(file.getSize() / 1024),
        url: makeDriveImageUrl_(id),
        thumb: makeThumbUrl_(id),
        folderUrl: folder.getUrl()
      })).setMimeType(ContentService.MimeType.JSON);
    }

    throw new Error("Action không hợp lệ");
  } catch (err) {
    return ContentService.createTextOutput(JSON.stringify({
      status: "error",
      message: err && err.message ? err.message : String(err)
    })).setMimeType(ContentService.MimeType.JSON);
  }
}
