# Đặc tả kỹ thuật — `off.html`, `mcform.html`, `off_pro.html` & `mcform_pro.html` (Hệ thống Quản Lý Lịch Nghỉ OFF & Cổng Đăng Ký Nhân Sự)

- **File nguồn:**
  - `off.html` (~10,557 dòng, Trang Quản Trị Lịch Nghỉ / Phép bản hiện hành — bảo toàn nguyên trạng)
  - `mcform.html` (~2,286 dòng, Cổng Đăng Ký Lịch OFF bản hiện hành — bảo toàn nguyên trạng)
  - `off_pro.html` (Carbon Edition — Trang Quản Trị Lịch Nghỉ thế hệ mới + Timeline Radar thời gian thực + Pure Canvas 2D 3x Retina Exporter)
  - `mcform_pro.html` (Pro Edition — Cổng Đăng Ký Lịch Nghỉ, Đổi Ca & Xuất Phiếu Lịch Cá Nhân kết nối trực tiếp với `off_pro.html`)
- **Công nghệ:** Vanilla HTML/CSS/JS + Firebase 10.8.1 Firestore (`passionstar-2014d`) + Pure HTML5 Canvas 2D High-DPI (`off_pro.html`, `mcform_pro.html`) + Flatpickr/`html2canvas`/GAS (`off.html`, `mcform.html`).

---

## 1. Kiến trúc dữ liệu chung (Firebase Firestore & GAS Backend)

- **Firebase Project:** `passionstar-2014d`
- **Các Collections & Documents trong Firestore:**
  - `off_employees`: Hồ sơ nhân sự gốc (`name`, `group`, `role`, `customBadge`). Document ID dùng `safeID(empName)`.
  - `off_month_employees/{YYYY-MM}`: Danh sách nhân sự áp dụng riêng cho từng tháng (hỗ trợ sao chép/chốt danh sách tháng mới).
  - `off_leaves/{safeName}_{YYYY-MM-DD}`: Từng ngày nghỉ (`name`, `role`, `date`, `status`: `"Approved" | "Pending"`, `offType`: `'FULL' | 'HALF' | 'SPECIAL'`, `swapFrom`, `reason`). Hỗ trợ kiểm tra cả `safeRef` và `rawRef`.
  - `off_groups`: Danh sách & thuộc tính nhóm.
  - `system_config/general`: Cấu hình chung gồm `quotas` (`{ "YYYY-MM": number }`), `badges` (tên & màu huy hiệu), `trafficGroups` (danh sách nhóm lưu lượng), `customGroups`.
- **Google Apps Script API Fallback (`API_URL`):**
  - `https://script.google.com/macros/s/AKfycbxXGOJkbgCgmBl1QxQ4qbJVIIp1fz_yJglRPLLNiG3DLdZJjJCs0Bpmpwn4LfEz7AR5/exec` — dùng bởi `callAPI(action, payload)` bên cạnh thao tác trực tiếp Firestore.

---

## 2. Đặc tả chi tiết `off.html` (Trang Quản Trị)

### 2.1. Xác thực PIN Admin & Realtime Thông báo
- **Xác thực PIN 4 số (`ADMIN_PIN_CODE = "0908"`):**
  - Kiểm tra qua `isAdminAuthorized()` & `checkAdminAuthOnLoad()` đọc `sessionStorage['ps_admin_auth'] === "true"`.
  - Chủ động xóa `localStorage.removeItem("ps_admin_auth")` để phiên không dính vĩnh viễn qua nhiều lần đóng trình duyệt.
  - Mở overlay `#adminPinLockOverlay` (keypad `#pindot-0..3`, `enterPinDigit`, `deletePinDigit`, `clearAllPin`). Cho phép gán callback `pendingAdminAction` (ví dụ `saveBulkChanges()`) để thực thi ngay sau khi nhập đúng PIN (`grantAdminAuth()`).
- **Thông báo Realtime (`initRealtimeLeaveNotifications()`):**
  - Gắn `fs.onSnapshot(fs.collection(db, "off_leaves"))`, bỏ qua snapshot khởi tạo đầu tiên (`isInitialSnapshotSkipped`), bỏ qua khi `isSyncing === true`.
  - Chỉ bật Toast + âm thanh (`playNotificationSound()`) trên PC (`!isMobileView()`), phân loại thông báo: xin nghỉ mới, yêu cầu đổi lịch (`swapFrom -> date`), đăng ký nhiều ngày, hoặc hủy đơn `Pending`.

### 2.2. Quản lý Nhóm Lưu Lượng (Traffic Groups) & Nhóm Hiển thị
- Mặc định `trafficGroupsData = ["ORION", "ROYEN:ONE"]`, lưu trong `system_config/general`.
- `isTrafficGroup(groupNameOrKey)` kiểm tra so khớp chuẩn hóa chuỗi in hoa; `toggleGroupTraffic(groupKey)` trong `#trafficManagerModal` chuyển đổi qua lại giữa Nhóm Lưu Lượng ("Không off trên Timeline") và Nhóm Thường, gọi `callAPI('saveTrafficGroups', ...)`.
- `getGroupDisplayInfo(grpKey)` ánh xạ tên nhóm sang Team phụ trách:
  - `ORION`, `ANGELIK` -> Team Thầy Ken
  - `ROYEN:ONE`, `FASHION` -> Team Cô U
  - `MIRACLE`, `BEE` (tự nhận diện `ELRIS` nếu có nhân sự tên/nhóm Elris), `BNART`/`VNART` -> Team Thầy Dino
  - `MEDIA` / `GIMBAL` -> Bộ Phận Media.

### 2.3. Chỉnh sửa hàng loạt, Đổi lịch & Duyệt đơn
- **Hàng đợi nháp (`draftQueue`) & `saveBulkChanges()`:**
  - Thao tác thêm/xóa ngày nghỉ (`FULL` / `HALF` / `SPECIAL`) hoặc gán badge (`type === 'BADGE'`) tích lũy vào `draftQueue`, hiển thị preview trực tiếp trước khi Admin bấm Lưu (`saveBulkChanges`).
  - `saveBulkChanges()` kiểm tra PIN Admin -> gọi `callAPI('processBatchChanges', { payloadStr, monthStr, currentListSnapshot })` -> batch write lên `off_employees`, `off_leaves`, `off_month_employees`.
- **Chế độ chọn nhanh (`ps_quick_leave_mode` trong `localStorage`):** mặc định `'FULL'`.
- **Kéo-thả đổi ngày (`drag`, `allowDrop`, `dragLeave`, `drop`):** Gọi `executeConfirmedMove(dragName, oldDate, newDate)` để dời ngày nghỉ cùng một nhân sự sang ngày mới.
- **Duyệt / Từ chối đơn (`requestAction`, `approveAll`):**
  - Mở `#customModal` duyệt hoặc từ chối từng đơn `Pending` / từ chối yêu cầu đổi ngày `swapFrom`.
  - `approveAll()` duyệt toàn bộ đơn `Pending` và tự động xóa ngày nghỉ cũ (`l.swapFrom`) khỏi danh sách khi đơn đổi lịch được chấp nhận.
- **Ghi chú lý do & Nhập liệu Custom:**
  - `#leaveNoteModal`: Ghi chú lý do nghỉ (đặc biệt T7/CN) với 5 preset nhanh ("Gia đình", "Đám cưới", "Ốm đau", "Sếp duyệt", "Việc riêng").
  - `#customInputModal`: Modal nhập liệu thay thế 100% `window.prompt()`.

### 2.4. Quản lý Nhân sự, Quota, Huy hiệu & Mobile Smart View
- Đầy đủ modal quản trị: `#groupManagerModal`, `#addEmployeeModal`, `#editEmployeeModal`, `#deleteEmployeeModal`, `#copyMonthModal`, `#badgeLibraryModal`, `#allPersonLinksModal` (tổng hợp link cá nhân `?group=PERSON:<Tên>` gửi MC).
- `saveQuota()`: Lưu định mức ngày nghỉ tháng (`currentMonthQuota`) qua `callAPI('updateQuota', { monthStr, quota })` -> `system_config/general.quotas`.
- **Giao diện Mobile:** `renderMobileSmartView()` hiển thị dạng thẻ chip theo ngày (`off`, `half-day`, `special`, `pend`, `swap`, `draft-del`) cùng `#mobileEmpCalendarModal` & bottom sheet `#mobileAdminSheet`.

### 2.5. Xuất ảnh lịch nghỉ chất lượng cao (`executeCustomExport`)
- Dùng `#exportModal` kết hợp **Flatpickr** chọn khoảng ngày (`mode: "range"`, locale `"vn"`).
- Chế độ xuất theo Nhóm (`ALL`, `ROLE:*`, `GROUP:*`) dùng `buildTableExportHTML`, hoặc xuất dạng lịch vuông 1 người (`CUSTOM` đúng 1 tên) dùng `buildCalendarExportHTML`.
- Render off-screen qua `html2canvas` (scale `2x` trên mobile, `3x` hoặc `devicePixelRatio * 2` trên PC). Trên iOS/Mobile mở `#iosImagePreviewModal` để người dùng nhấn giữ lưu ảnh; trên PC tự động tải file `LichNghi_<Group>_<start>_den_<end>.png`.

---

## 3. Đặc tả chi tiết `mcform.html` (Cổng Đăng Ký MC / Nhân Sự)

1. **Điều hướng theo URL Parameter (`TARGET_GROUP`):**
   - Link mẫu: `?group=GROUP:<TênNhóm>` hoặc `?group=PERSON:<TênNhânSự>`.
   - Nếu thiếu `?group=`, `renderTable()` hiển thị màn hình khóa hướng dẫn liên hệ Admin lấy link nhóm.
   - Tự động chuyển sang giao diện lịch cá nhân hình vuông nguyên tháng (`renderInteractiveCalendar`) nếu `TARGET_GROUP` bắt đầu bằng `PERSON:`, hoặc nếu nhóm chỉ có đúng `1` nhân sự khớp.
2. **Tiêu đề nhóm động:** Chuẩn hóa hiển thị (VD: `ORION` -> `"Team Thầy Ken - Nhóm Orion (Lưu lượng)"`, `ROYEN` -> `"Team Cô U - Nhóm Royen:One (Lưu lượng)"`).
3. **Chọn nhiều ngày & Gửi / Hủy đơn hàng loạt:**
   - Hỗ trợ chọn nhiều ô ngày chưa nghỉ vào `selectedCells` -> `#customModal` (`showConfirmModal`) -> `executeMultipleLeaves()` gọi `callAPI('registerMultipleMCLeaves', { leaveRequests })`, tạo đơn trạng thái `Pending` trên `off_leaves`.
   - Hỗ trợ chọn nhiều đơn đang `Pending` vào `selectedCancelCells` -> `showConfirmCancelModal()` -> `executeMultipleCancels()` gọi tuần tự `callAPI('cancelPendingMC', { name, dateStr })` để rút đơn.
   - Dùng blocker toàn màn hình `toggleBlocker()` và toast `showToast(..., isBoom)` (thay hoàn toàn native popup).

---

## 4. Checklist chống bỏ sót khi sửa/viết lại code

- [ ] Giữ khóa PIN Admin `'0908'` trong `off.html`, lưu `sessionStorage['ps_admin_auth']` và xóa khỏi `localStorage`.
- [ ] Giữ listener realtime `off_leaves` trên desktop (không bắn toast liên tục trên mobile) và bỏ qua khi `isSyncing`.
- [ ] Bảo toàn phân loại Nhóm Lưu Lượng (`ORION`, `ROYEN:ONE`, cấu hình động qua `system_config/general.trafficGroups`) và `safeID(name) + '_' + date` khi đọc/ghi `off_leaves`.
- [ ] Trong `mcform.html`, bảo toàn chế độ auto-calendar cho `PERSON:` hoặc nhóm 1 người, và xác nhận multi-select đăng ký/hủy đơn `Pending` qua `#customModal`.
- [ ] Không dùng `alert`/`confirm`/`prompt` native.


---

## 5. Đặc tả chi tiết bộ nâng cấp độc lập `off_pro.html` (Off Schedule) & `mcform_pro.html` (MCForm Pro)

### 5.1. Nguyên tắc cách ly & tương thích 100% với `timeline.html` & `off.html`
- Hai file mới `off_pro.html` và `mcform_pro.html` hoạt động hoàn toàn độc lập, không chạm hay ảnh hưởng đến `off.html`, `mcform.html` và `timeline.html` đang vận hành.
- Dùng chung 100% schema Firestore `passionstar-2014d` (`off_employees`, `off_month_employees/{YYYY-MM}`, `off_leaves/{safeID(name)}_{YYYY-MM-DD}`, `off_groups`, `system_config/general`), kèm cơ chế kế thừa danh sách tháng liền trước (`getActiveMonthEmployees` / `getMonthEmployees`) giống `off.html`.
- **Đồng bộ động 100% nhân sự `TEACHER DANCE` (`getActiveTeacherRegistry`, `formatTeacherTeamLabel`):** Mọi giáo viên thuộc `TEACHER DANCE` (Team Cô U, Team Thầy Ken, Team Thầy Dino hoặc giáo viên mới/đổi tên/nghỉ việc) tự động đồng bộ xuyên suốt trên Menu trái (`#sbLivestreamTeamsDynamic`), Form Thêm/Sửa Nhân Sự (`#empFormTeacher`, kèm cascade cập nhật `TEAM <OLD>` -> `TEAM <NEW>` khi đổi tên giáo viên), Quản lý Nhóm (`#gmAddDeptSelect`), Breadcrumb, Tiêu đề bảng và Ảnh lịch xuất PNG.

### 5.2. Đặc tả chi tiết `off_pro.html` (`Off Schedule`)
- **Nhận diện & Thanh Menu Trái thu gọn mượt (`#appSidebar`):**
  - Đổi thương hiệu sang **`Off Schedule`** (loại bỏ nhãn `CARBON` cũ).
  - Chế độ thu gọn (`68px`) có hiệu ứng mờ dần / trượt nhãn mượt mà (`sb-fading` / `sb-revealing` + xoay icon `#sbCollapseIcon`), xếp dọc logo & nút đóng/mở không chồng lấp, hiển thị ô ký hiệu monogram (`.sb-icon-tile`) cho từng Team kèm tooltip nổi `[data-tip]`.
  - **Thống kê `👋 Đã Nghỉ Qua Tháng` (`#resignedStaffModal`, `computeResignedForPair`):** Tự động đối soát chênh lệch danh sách `off_month_employees/{YYYY-MM}` giữa các tháng liền kề để phát hiện nhân sự bị xóa/nghỉ việc khi sang tháng kế tiếp, hỗ trợ khôi phục 1-chạm có bảo vệ PIN.
- **Loại phép mới `🌿 Phép Năm` (`offType: "ANNUAL"` — Màu Xanh Lá):**
  - Hỗ trợ chấm nhanh trên thanh công cụ (`#brushSegmented`), lịch cá nhân (`#personalCalModal`), modal hỏi kiểu nghỉ (`#leaveTypeModal`), menu chuột phải (`#quickPopover`) và thống kê nghỉ theo ngày (`#dailyOffModal`), hiển thị huy hiệu **`PN`** màu xanh lá (`#10b981`) trên trang chủ và không tính lẹm vào định mức Quota OFF tháng thường.
  - **Quy tắc xuất ảnh sống còn (`getExportCellLeave`):** Cả 2 loại phép **`ANNUAL` (Phép Năm)** và **`SPECIAL` (OFF Đặc Biệt)** **tuyệt đối không xuất hiện khi xuất hình PNG** (tự động ẩn trên cả Lịch vuông cá nhân PNG, Bảng nhóm PNG và thanh chú thích cuối ảnh).
- **Lịch xổ chọn ngày hiện đại (`#offDatePopover`, `openOffDatePicker`):**
  - Loại bỏ hoàn toàn `<input type="date">` mặc định của trình duyệt; thay bằng Popover lịch xổ Tiếng Việt hiện đại (`T2..CN`, tô dải ngày `Từ ngày → Đến ngày`, nút `📍 Hôm nay`) trong `#exportModal` và `#dailyOffModal`.
- **Dashboard `🏖️ Hôm Nay Ai Nghỉ` & Tra cứu theo ngày (`#dailyOffModal`, `openDailyOffModal`):**
  - Hiển thị trực tiếp số lượng & tên nhân sự nghỉ hôm nay trên thẻ KPI Dashboard; bấm vào thẻ hoặc tiêu đề cột ngày để mở modal danh sách chi tiết kèm lịch xổ chọn ngày bất kỳ và lý do nghỉ (tự ngắt dòng chống tràn chữ dài).
- **Thanh `📺 Timeline` & Quy ước màu nghiêm ngặt (`renderTimelineRadar`):**
  - Chỉ hiển thị `Hôm nay` & `Ngày mai` (loại bỏ chữ `Radar` và trạng thái ngày lẻ `19/11` khi bấm tiêu đề cột).
  - **Màu Xanh Lá (`on-air`) = ON (đi làm)** — áp dụng cho cả Nhóm Lưu Lượng (`Orion ON ⚡`, `Royen:One ON ⚡ (xoay ca)`).
  - **Màu Đỏ (`off-air`) = OFF (nghỉ cả nhóm)**.
  - **Màu Tím (`spec-air`) = Chỉ dành riêng cho OFF Đặc Biệt (`OFF ĐB`)**.
- **Nút bật/tắt Lưu Lượng chuẩn xác (`quickToggleGroupTraffic`, `isTrafficGroupKey`):**
  - Lấy `system_config/general.trafficGroups` làm nguồn chuẩn duy nhất (chấp nhận mảng rỗng `[]`) và cập nhật đồng loạt mọi document trùng khóa trong `off_groups` (kể cả bản ghi legacy `TEAM_U_ROYEN_ONE`), chuyển đổi tức thời nhãn nút giữa **`⚡ Đang Lưu Lượng`** (khi bật) và **`⚡ Lưu Lượng`** (khi tắt).
- **Sticky Header nền đặc 100%, Hiển thị Đổi Ngày 2 chiều & Xuất ảnh Pure Canvas 2D 3x Retina:**
  - `thead th` dùng biến màu đặc `--bg-th-solid` / `--bg-th-today` (`z-index: 60`) không lộ icon `[OFF]` khi cuộn; hiển thị rõ cả ngày gốc đang chờ đổi (`→DD/MM`) lẫn ngày đích (`←DD/MM`).
  - Ảnh lịch xuất PNG **ẩn hoàn toàn cột/hộp Quota**, **ẩn `Phép Năm` (`ANNUAL`)**, tự động cắt chữ chuẩn pixel (`fitOffCanvasText`) và kết xuất bảng tổng hợp **`📌 THÔNG TIN LÝ DO NGHỈ THỨ 7 / CHỦ NHẬT`** ở cuối ảnh.

### 5.3. Đặc tả chi tiết `mcform_pro.html` (Cổng Đăng Ký Lịch Nghỉ Nhân Sự / Nhóm)
- **Quy tắc sống còn — Không cuộn ngang, Không phình cột & Hiệu ứng đóng/mở mượt:**
  - Khung rộng linh hoạt (`max-width: min(1760px, 99vw)`), `overflow-x: hidden !important`, `table-layout: fixed !important`; độ rộng cột giữ nguyên tuyệt đối `0px` chênh lệch trước và sau khi chọn.
  - Khung **Hướng dẫn & Quy định cho MC (`#mcGuideCard`)** đóng/mở mượt bằng `grid-template-rows` spring transition; tích hợp lịch xổ chọn tháng (`#portalMonthPopover`) & lịch xổ chọn khoảng ngày xuất ảnh (`#psDatePopover`) không dùng popup ngày mặc định của trình duyệt.
- **Kiểm soát chặt Định mức Quota tháng (`getPortalMonthQuota`, `calcEmpMonthSummary`):**
  - Dù ẩn hiển thị con số Quota trên giao diện và ảnh xuất, hệ thống **bắt buộc chặn đăng ký vượt quá định mức phép tháng** (mặc định `4` ngày): nhân sự đã đủ `4` ngày sẽ bị chặn ngay khi bấm chọn thêm ngày mới (chỉ cho phép bấm vào ô `OFF` đã duyệt để xin Đổi Ngày); nếu chỉ còn `0.5` ngày phép khả dụng sẽ tự động khóa sang `Nghỉ Nửa Ngày (1/2)`.
- **Chọn đa thành viên, Gộp 1 lý do duy nhất khi Nghỉ Liên Tiếp trong T7/CN & Quy tắc Đổi Ngày:**
  - Chế độ **Bảng Chung Cả Nhóm (`matrix`)** cho phép chọn nhiều thành viên cùng lúc; chế độ **Lịch Cá Nhân (`personal`)** cô lập riêng từng người.
  - Tự động khoanh viền cam các chuỗi nghỉ `>= 2` ngày liền nhau (`computeEmployeeConsecutiveInfo`). **Khi chuỗi nghỉ liên tiếp rơi vào Thứ 7 / Chủ Nhật, hệ thống tự gộp chỉ yêu cầu nhập 1 lý do chung duy nhất** (không tách lặp 2–3 ô lý do); chỉ những ngày T7/CN đứng lẻ mới hiện ô lý do T7/CN riêng.
  - **Quy tắc thoát Đổi Ngày (`closePortalModal`, `Escape`, bấm sang người khác):** Nếu đang trong quá trình xin đổi ngày mà người dùng bấm `Quay lại`, `✕`, bấm ra ngoài hoặc nhấn `Esc` để thoát khung xác nhận, hệ thống **hủy luôn chế độ đang đổi ngày** (`swapOriginInfo = null`), buộc phải bấm chọn lại từ đầu trên ô `OFF` đã duyệt.
  - **Hiển thị rõ Đổi Từ Ngày Nào Qua Ngày Nào (`getEmployeeOutgoingSwaps`):** Ô ngày mới hiển thị `⇄ĐỔI / ←DD/MM`, ô ngày gốc hiển thị `OFF / →DD/MM`, kèm thẻ tổng hợp `Đổi ngày: Từ DD/MM ➔ Qua DD/MM` ở bảng thông tin bên dưới.
- **Chống tràn chữ Lý do dài & Ẩn `Phép Năm` khi xuất ảnh:**
  - Mọi thẻ lý do (`.wrb-chip`, `.wrb-reason-txt`) áp dụng `overflow-wrap: anywhere`, `word-break: break-word` và giới hạn 2 dòng (`-webkit-line-clamp: 2`) kèm tooltip đầy đủ; **tất cả ảnh PNG xuất ra (`off_pro.html` & `mcform_pro.html`) đều KHÔNG hiển thị Quota, KHÔNG hiển thị `Phép Năm` (`ANNUAL`) và KHÔNG hiển thị Lý do nghỉ (lý do nghỉ chỉ xuất hiện trên giao diện Web)**, đồng thời tiêu đề & chú thích bỏ hoàn toàn cụm từ `3x Retina`.
  - **Hợp nhất `TEACHER` / `TEACHER DANCE` & Chuyển Team Giáo Viên Đảm Nhiệm Nhóm (`off_pro.html` & `mcform_pro.html`):** Mọi nhân sự giáo viên dù mang `group: "TEACHER"` hay `"TEACHER DANCE"` đều tự động gom vào duy nhất 1 khối `Teacher Dance` (không bao giờ tách đôi bảng); hộp thoại `🏷️ Quản Lý, Đổi Tên & Chuyển Team Nhóm` (`#gmNewTeacherSelect`) cho phép đổi Giáo Viên phụ trách của bất kỳ nhóm Livestream nào và tự động đồng bộ tức thì qua Menu trái, Bảng lịch, `mcform_pro.html`, Timeline và Ảnh PNG xuất ra.
  - **Phân tầng Stacking Context & Độ tương phản Hover (`off_pro.html` & `mcform_pro.html`):** `.carbon-topbar` / `.portal-header` giữ `z-index: 420`, `.matrix-scroll-box` / `.group-matrix-card` cô lập `isolation: isolate; z-index: 10;` để menu xổ `🛠️ Quản Trị` (`#adminDropdownMenu`) và `#monthPopover` luôn nổi sạch sẽ phía trên sticky `thead th` mà không bao giờ bị cắt ngang; menu chuột phải `#quickPopover` đo kích thước thực tế (`offsetWidth` / `offsetHeight`) để tự lật ngược lên trên khi sát mép dưới màn hình; kho `🎨 Thư Viện Huy Hiệu VIP` hỗ trợ thêm, sửa đổi tên và xóa bất kỳ huy hiệu nào (`deleteBadgeFromLib` + `deletedBadges`); các biến thể nút màu (`.p-btn.p-btn-primary`, `.c-btn.c-btn-primary`, `.c-btn.c-btn-amber` `📥 Duyệt`, `.c-btn.c-btn-emerald` `📸 Xuất Ảnh`, `.c-btn.c-btn-rose`) giữ nền đậm & chữ `#ffffff` rõ nét ở cả chế độ Sáng lẫn Tối.
  - **Tối ưu hiển thị Mobile View trên iPhone / iOS Safari (`off_pro.html` & `mcform_pro.html`):** Chuẩn hóa viewport safe-area (`viewport-fit=cover`, `100dvh`, `env(safe-area-inset-bottom)`), khóa `font-size: 16px` cho mọi ô nhập liệu trên `< 768px` để chống iOS Safari tự zoom, chuyển toàn bộ Modal & Popover sang dạng **iOS Bottom-Sheet** bo góc trên mượt mà, thu gọn 4 thẻ KPI thành lưới `2×2` và thẻ thành viên mở Lịch Tháng Mini thu gọn (`.mgc-mini-cal`) cho phép chạm chọn ngày nhanh bằng ngón cái trên iPhone.
  - **Bảo mật Khóa Link Theo Nhóm / Cá Nhân & Chữ ký chống sửa URL (`buildMCFormProUrl` + `computePortalLinkSig` + `verifyPortalLinkAuthorization`):** Loại bỏ hoàn toàn chế độ truy cập tự do tất cả các nhóm trên `mcform_pro.html`; truy cập trực tiếp `mcform_pro.html` (xóa đuôi link) lập tức hiện màn hình khóa `🔒 Vui lòng truy cập qua link của nhóm được chỉ định`. Mỗi link tạo từ `off_pro.html` đều đính kèm mã chữ ký 12 ký tự `sig` tính từ khóa bí mật `portalLinkSalt` trên Firebase (`system_config/general`), chặn đứng cả hành vi tự ý đổi tên nhóm trên thanh địa chỉ URL (`?target=GROUP:...`) và cho phép Quản trị viên bấm **`🔑 Đổi Khóa Bảo Mật (Thu hồi link cũ)`** bất cứ lúc nào.
  - **Chuẩn xuất ảnh PNG `PEND` + Chú thích có hình Badge màu song ngữ Việt–Trung (`drawOffExportLegendBar` & `drawPortalExportLegendBar`):** Mọi đơn chờ duyệt khi xuất ảnh PNG đều hiển thị nhãn **`PEND`** (nền vàng cam `#f59e0b`); chân ảnh xuất vẽ trực tiếp thanh chú thích có hình viên badge màu thực tế (**`OFF`** đỏ `#e11d48`, **`1/2`** cam `#ea580c`, **`ĐB`** tím `#7c3aed`/`#8b5cf6`, **`PEND`** vàng cam `#f59e0b`) kèm giải thích song ngữ Tiếng Việt & Tiếng Trung (`Chú thích / 图例`, `Nghỉ cả ngày (全休)`, `Nửa ngày (半休)`, `Đặc biệt (特休)`, `Đơn chờ duyệt (待审批)`).
  - **Quy tắc Lý do nghỉ tinh gọn (`isReasonApplicableOffPro` & `shouldShowReasonPortal`):** Những ngày trong tuần đơn lẻ (`Thứ 2 → Thứ 6`, không đổi ngày, không nghỉ liên tiếp) **không cần điền lý do** khi đăng ký và **không hiện icon/dòng lý do** trên cả `off_pro.html` lẫn `mcform_pro.html`; chỉ bắt buộc ghi và hiển thị lý do khi **Đổi ngày (`swapFrom`)**, **nghỉ Thứ 7 / Chủ Nhật**, hoặc **nghỉ những ngày liên tiếp (`≥ 2 ngày`)**.
  - **Nhãn `DUYỆT` trực quan & Thanh Timeline nhanh theo số người nghỉ (`off_pro.html`):** Khi Quản trị viên bấm vào ô đang chờ (`CHỜ`) trên `off_pro.html`, huy hiệu góc ô chuyển ngay sang nhãn xanh lá **`DUYỆT`** (kèm nút `✅ Duyệt & Lưu Lên Cloud`, tự động dọn sạch ngày gốc `swapFrom` khi lưu đơn đổi ngày); thanh Timeline các nhóm nhanh dưới Dashboard hiển thị rõ **`(X người nghỉ)`** thay vì `(X xoay ca)`.
  - **Menu Thu Gọn Thẳng Hàng Tuyệt Đối, Xem Trước Màu Badge Trực Tiếp, Đổi Khóa Riêng Từng Nhóm / Full 6 Nhóm & Custom Dropdown Hiện Đại (`off_pro.html` & `mcform_pro.html`):**
    - `.carbon-sidebar.collapsed` căn tâm trục dọc tuyệt đối mọi nút (kể cả các khối động `#sbLivestreamTeamsDynamic` và `#sbDynamicDepts`).
    - `#badgeLibraryModal` tích hợp ô xem trước trực tiếp `#badgeLivePreviewPill` cập nhật màu ngay tức thì khi bấm `🎲 Ngẫu nhiên màu`, chọn bảng màu mẫu hoặc nhập mã CSS.
    - `#personLinksModal` hỗ trợ **Đổi Khóa Riêng Từng Nhóm (`portalGroupSalts["GRP:<CANON>"]`)** khi vận hành cũ nghỉ việc (chỉ thu hồi link cũ của đúng nhóm đó, các nhóm khác vẫn giữ nguyên link cũ hoạt động bình thường) hoặc **Đổi Full 6+ Nhóm Livestream** / **Toàn Hệ Thống**.
    - Toàn bộ `<select class="c-select">` và `<select class="p-select">` được nâng cấp sang Popover Dropdown tùy biến hiện đại (`.ps-csel-trigger` + `.ps-csel-popover` tích hợp thanh tìm nhanh & tách pill nhóm/chức danh).
    - Trên `mcform.html` (`mcform_pro.html`): lược bỏ hoàn toàn tùy chọn và chú thích `1/2 ngày`, `OFF Đặc biệt`, `Phép năm` (chỉ giữ 4 trạng thái cốt lõi: `Đã duyệt ngày OFF`, `Chờ duyệt / Đổi ngày`, `Đang chọn`, `Nghỉ liên tiếp`), đồng thời tái thiết kế nhãn `OFF` / `CHỜ` sang dạng viên thuốc Capsule phát sáng tinh tế thay cho khối chữ nhật thô.
  - **Đồng bộ tên Team chỉ giữ Tên Giáo Viên (`Team Ken`, `Team U`, `Team Dino`, `Team <Tên>`) & Áp dụng chính thức Bản Pro thay thế `off.html` + `mcform.html`:** Bỏ toàn bộ tiền tố `Thầy` / `Cô` để mọi giáo viên cũ và mới đều hiển thị đồng nhất `Team <Tên>`; cố định bố cục 1 hàng ngang chuẩn chỉnh (`.plink-row` CSS Grid) cho danh sách đổi khóa/chép link trong `#personLinksModal`; chính thức áp dụng kiến trúc Pro thay thế trực tiếp lên `off.html` và `mcform.html` (mọi link tạo từ `off.html` trỏ thẳng về `mcform.html` kèm chữ ký `sig`, đồng thời giữ `off_pro.html` & `mcform_pro.html` đồng bộ tương thích).
  - **Tự động kế thừa lý do chuỗi nghỉ liên tiếp, Ẩn `OFF Đặc Biệt` khi xuất ảnh & Tham chiếu Lịch Nhóm riêng cho `Teacher Dance` (`off.html` & `mcform.html`):**
    - Khi nhân sự/nhóm đã đăng ký chuỗi nghỉ liên tiếp (kèm lý do) và commit lên Cloud, nếu sau đó chọn thêm ngày kế tiếp nối dài chuỗi nghỉ liên tiếp đó thì `mcform.html` (`inspectStreakRunInheritance`) **tự động lấy luôn lý do trước đó** mà không bắt nhập lại (kể cả khi ngày nối thêm rơi vào Thứ 7/CN).
    - `getExportCellLeave` & `drawOffExportLegendBar` trên `off.html` (cùng bộ xuất ảnh `mcform.html`) **ẩn hoàn toàn cả `OFF Đặc Biệt` (`SPECIAL`) lẫn `Phép Năm` (`ANNUAL`)** khi xuất hình ảnh PNG.
    - Bổ sung khu vực **Tham Chiếu Lịch OFF Các Nhóm Đang Đảm Nhiệm (`#teacherManagedRefSection` + pill tham chiếu trực tiếp trong ô lịch vuông)** **chỉ hiển thị riêng cho link của `Teacher Dance`** (`isTeacherDanceEmp` — ẩn 100% với mọi bộ phận/nhóm khác), kèm gợi ý chọn nhanh ngày nhóm nghỉ và cảnh báo nếu ngày giáo viên chọn nghỉ rơi vào ngày toàn bộ nhóm đảm nhiệm đều đi làm; đối với các nhóm lưu lượng đông nhân sự (`Orion`, `Royen:One`), Teacher Dance **chỉ tham chiếu và đếm Idol** (bỏ qua hoàn toàn `MC` và `Operation`).
  - **Miễn bắt buộc lý do T7/CN cho `Yi Lê` / `Bunie` / `Trúc`, Thêm Badge + Xếp thứ tự `MC` ➔ `Operation` ➔ `Idol` & Báo Động Đỏ Chặn Dưới 5 Idol Đi Làm (`off.html` & `mcform.html`):**
    - Ba nhân sự đặc biệt **`Yi Lê`**, **`Bunie`**, **`Trúc`** được miễn bắt buộc ghi lý do khi nghỉ Thứ 7 / Chủ Nhật (điền hoặc để trống đều được chấp nhận, không báo thiếu note trên trang chủ).
    - Trong các Nhóm Lưu Lượng (`Orion`, `Royen:One`), nhân sự **MC** và **Operation** luôn được gắn thêm huy hiệu riêng **`[MC]`** / **`[OPERATION]`** kế bên huy hiệu nhóm (`flex-shrink: 0`, nút thao tác nhanh nổi tuyệt đối khi hover để không bao giờ cắt chữ huy hiệu) và luôn được **xếp lên trên cùng** theo đúng thứ tự: **`MC` cao nhất ➔ `Operation` ➔ `Idol` (A–Z)**.
    - Trên `mcform.html`, đối với Nhóm Lưu Lượng (chỉ đếm **Idol**, không tính `MC` & `Operation`), mỗi ngày bắt buộc giữ **tối thiểu `5` Idol đi làm** (ví dụ nhóm `6` Idol chỉ được nghỉ tối đa `1` Idol/ngày): nếu nhân sự chấm nghỉ vào ngày làm số Idol đi làm tụt xuống `< 5`, hệ thống hiển thị thanh lưu ý tinh tế với hiệu ứng trượt mở/thu gọn mượt mà (`.smooth-banner-shell` CSS Grid `0fr -> 1fr` spring transition, không giật khung, không tự cuộn nhảy trang, Toast đặt ở góc trên phải không đè thanh Action Dock), tạm dừng chọn thêm ngày khác để ưu tiên thương lượng đổi ngày, nhưng **vẫn cung cấp nút `📝 Vẫn đăng ký (Ghi lý do)`** cho trường hợp đặc biệt (bắt buộc nhập lý do gắn cờ `understaffedAlert: true`); các đơn chờ duyệt dưới 5 Idol này sẽ tự động **tô đỏ nổi bật (`is-pending-understaffed` / `CHỜ<5`)** trên `off.html` để Quản trị viên dễ dàng kiểm tra và báo cáo cấp trên.
  - **Cố Định Tuyệt Đối Chiều Cao Ô Lịch (`0px` Đùn Hàng Dưới), Bố Cục 3 Tầng Nổi Bật Chữ `OFF`, Trượt Mượt Khung Cảnh Báo `< 5 Idol` & Huy Hiệu Xuất Ảnh PNG Gọn Đẹp Giống Bảng Lịch (`off.html` & `mcform.html`):**
    - Trên `mcform.html`, khóa cứng chiều cao từng ô `.cal-day` (`98px` thường / `108px` khi có tham chiếu nhóm của `Teacher Dance` trên PC; `68px` / `80px` trên iPhone) theo bố cục 3 tầng chuẩn Studio: số ngày ở góc trên, huy hiệu `OFF` đỏ ruby chữ trắng đậm nổi bật ở chính giữa ô (`.cd-main-slot`), và nhãn nhóm tham chiếu của `Teacher Dance` thu gọn thành chip chấm tròn 1 dòng ở chân ô (`.cd-foot-slot` — bỏ icon `💃` và chữ `: OFF` thừa, không bị rối mắt), đảm bảo các hàng dưới đứng yên tuyệt đối `0.00px` khi bấm chọn/bỏ chọn ngày OFF.
    - Trên `off.html`, khi Quản trị viên duyệt đơn `CHỜ<5` (hoặc bấm `📝 Duyệt + Note` / menu chuột phải `📌 Ghi chú duyệt`), hệ thống mở hộp thoại ghi chú duyệt (`adminNote` + `exportNote`) để gắn ghim `📌` theo dõi ngay trên bảng lịch (`is-approved-understaffed`, nhãn `<5`, bảo toàn `understaffedAlert`). Khi **Xuất Ảnh PNG** (`renderTableCanvas2D` & `renderPersonalCalendarCanvas2D`), hệ thống vẽ trực tiếp nền hồng nhạt + khung viền hồng, huy hiệu góc dưới **`<5`** và ghim góc trên **`📌`** (kèm chú thích song ngữ ở cuối ảnh) giống hệt giao diện bảng lịch Web, **không in khung chữ lý do dài dòng**.
  - **Thêm Nhanh Idol Tại Tiêu Đề Nhóm, Cây Chọn Xuất Ảnh Theo Bộ Phận & Nhóm + Hệ Thống Phím Tắt Toàn Trang (`off.html` & `mcform.html`):**
    - Trên `off.html`, cụm nút thao tác phải của mỗi dòng tiêu đề nhóm (`.gh-right` trên PC, thẻ nhóm Mobile và thanh Breadcrumb) tích hợp đồng đều nút **`➕ Thêm NS`** kế bên **`🔗 Link Nhóm`** (`openQuickAddMemberForGroup` tự động điền sẵn Bộ phận, Team Giáo Viên, Tên nhóm, Huy hiệu VIP, chọn nhanh `💃 Idol nhóm` / `🎙️ MC` / `⚙️ Operation` và nhấn `Enter` để lưu ngay), đồng thời thu gọn công tắc Lưu lượng thành duy nhất nút icon **`⚡`** (`.is-traffic-icon`, sáng màu khi Mở / mờ khi Tắt, bấm vào hiện Toast thông báo Bật/Tắt tức thì, bỏ toàn bộ chữ dài dòng).
    - Trong hộp thoại **`📸 Xuất Ảnh Lịch Nghỉ` (`#exportModal`)**, chế độ **Chọn từng người** (`renderExportPeopleGroupedTree`) phân tầng rõ ràng theo **Bộ phận ➔ Team & Nhóm** (thứ tự chuẩn `MC ➔ Operation ➔ Idol`), tích hợp ô tìm kiếm tức thời, checkbox chọn cả nhóm (indeterminate) và nút **`Chỉ nhóm này`** 1-chạm thay cho danh sách bảng chữ cái lộn xộn cũ.
    - Trang bị hệ thống **Phím Tắt Bàn Phím Toàn Diện** chuẩn ứng dụng: phím **`Esc` đóng đa tầng** (ưu tiên đóng menu/lịch xổ -> đóng modal có `z-index` cao nhất đang mở kèm giải phóng focus -> hủy dời lịch/bỏ lọc, kèm huy hiệu `Esc ✕` trên mọi modal), phím tắt ngữ cảnh trong từng modal (`←`/`→`/`T`/`M` trong `#dailyOffModal`, `←`/`→`/`1`–`4` trong `#personalCalModal`, `Ctrl+Enter` lưu nhanh, `Ctrl+C`/`Enter` trong xem trước ảnh) và phím tắt điều hướng toàn cục (`/`, `Ctrl+K`, `[`/`]`, `H`, `B`, `D`, `I`, `N`, `E`, `L`, `1`–`5`, `?`/`F1` mở `#shortcutsHelpModal`).
    - **Tùy Chọn Xuất Ảnh PNG Tô Đỏ T7/CN & Đính Kèm Lý Do Nghỉ Liên Tiếp / T7–CN Song Ngữ Việt – Trung + Độ Phân Giải Ultra-HD Pixel Tối Đa (`#chkExportAttachReasons`, `createUltraHdExportCanvas`, `computeMaxUltraHdCanvasDpr`, `measureOffExportBilingualReasonsBox`):**
      - Nâng cấp toàn bộ hệ thống vẽ ảnh PNG (`off.html`, `off_pro.html`, `mcform.html`, `mcform_pro.html`) lên mức **Ultra-HD `5x` Super-Sampled** (tối đa `16,000px` cạnh dài / `144 Megapixels` trên PC với ngữ cảnh RGB đặc `{ alpha: false }` khử nhòe subpixel, tự co giãn an toàn `4096px` / `16.5 MP` trên iOS Safari), mở rộng kích thước ô/chữ đậm rõ nét, **tự động lặp lại thêm 1 dòng Tiêu Đề Ngày (`NHÂN SỰ / 姓名 | 01..31`) từ Bộ phận Media & Kỹ thuật đi xuống** khi xuất bảng nhiều bộ phận (`drawTableDateHeaderRow`), chia lưới **2 cột thông minh** cho bảng lý do ở các bảng rộng 31 ngày, xuất trực tiếp qua `Blob` không nén kèm trình xem **Bàn Tay Nắm Kéo 2 Chiều (`cursor: grab` / `grabbing`, `➕`/`➖`, `Ctrl+Wheel`, nhấp đúp)** trong `#exportPreviewModal`.
      - Trong `#exportModal`, cung cấp tùy chọn checkbox (mặc định tắt để giữ bản xuất gọn gàng); khi người dùng tick chọn: **(1)** Tự động **khoanh vùng bằng 1 khung bo góc liền mạch duy nhất** cho toàn bộ chuỗi nghỉ liên tiếp (`≥ 2 ngày` — nếu chuỗi liên tiếp bọc qua cả Thứ 7 / Chủ Nhật thì chỉ vẽ 1 khung liên tiếp chung, tuyệt đối không vẽ đè khung T7/CN chồng bên trong) và chỉ tô đỏ khung riêng cho các ngày nghỉ Thứ 7 / Chủ Nhật đứng lẻ (quy tắc miễn trừ `Bunie`, `Trúc`, `Yi Lê` chạy ngầm 100%, không hiển thị tên miễn trừ trên giao diện hay trên ảnh xuất), **(2)** Đính kèm bảng chi tiết lý do song ngữ Tiếng Việt & Tiếng Trung ở cuối ảnh (chỉ hiện nhãn `Chờ duyệt` khi đơn chưa duyệt, **bỏ nhãn `Đã duyệt` màu xanh** và **loại bỏ hoàn toàn tùy chọn/chú thích cái ghim `📌`** trên cả Web lẫn Ảnh Xuất PNG, đồng thời tối ưu bố cục đáp ứng mượt mà trên màn hình Điện thoại).
    - **Tinh Gọn Timeline Radar & Bỏ Qua Kiểm Soát Quy Định (`renderTimelineRadar`, `ignoreEmpCompliance`, `restoreEmpCompliance`, `sysConfig.complianceIgnored`):**
      - Trên thanh Timeline nhanh, các nhóm đơn (không phải Lưu lượng) chỉ ghi **`<Nhóm> OFF`** / **`<Nhóm> OFF ĐB`** (không ghi `(X người nghỉ)`), còn các room Lưu lượng giữ nguyên **`ON ⚡ (X người nghỉ)`**.
      - Trong **Kiểm Soát Quy Định** (`SPECIAL:ALERTS`, `#kpiAlertCount`, `#sbCount-ALERTS`), Quản trị viên có nút **`🙈`** trên từng nhân sự đang cảnh báo để bỏ qua theo tháng (`#ignoreComplianceModal` kèm lý do đặc biệt), lưu đồng bộ vào `system_config/general.complianceIgnored[YYYY-MM]` và quản lý khôi phục qua `#complianceIgnoredModal` (`🙈 Đã bỏ qua (N)`).
    - **9 Tính Năng Quản Trị & Trải Nghiệm Nâng Cao (`off.html`, `off_pro.html`, `mcform.html`, `mcform_pro.html`):**
      1. **Gợi ý xoay ca / người thay thế tự động (`getTrafficRotationSuggestions`, `renderTrafficRotationHintHtml`):** Hiển thị ngay trong `#dailyOffModal`, `#leaveNoteModal` và `#pendingInboxModal` danh sách Idol cùng nhóm còn dư Quota và Idol khác nhóm cùng Team Giáo Viên đang đi làm khi nhóm Lưu lượng `< 5` Idol.
      2. **Xuất nhanh Tuần này (`THIS_WEEK` trong `setExportPresetRange`):** Thêm nút `📅 Tuần này (T2–CN)` tự chọn Thứ 2 đến Chủ Nhật hiện tại trong `#exportModal`.
      3. **Trực quan Mobile (`ensureExportPreviewGrabHandBound`, `initMobileModalSwipeDownToClose`):** Hỗ trợ pinch-to-zoom 2 ngón + kéo 1 ngón trong `#exportPreviewViewport`, cùng thao tác vuốt xuống (`> 90px`) để đóng các modal bottom-sheet trên màn hình nhỏ (`<= 920px`).
      4. **Crosshair Hover (`.is-hover-row`, `.is-hover-col`):** Rê chuột vào ô ngày nào trên `#scheduleMatrix` tự động làm nổi bật đồng thời cả hàng nhân sự lẫn cột ngày đó.
      5. **Cloud Multi-step Undo / Redo (`cloudUndoStack`, `cloudRedoStack`, `undoCloudHistory`, `redoCloudHistory`):** Hỗ trợ `Ctrl+Z` / `Ctrl+Y` (và nút `#btnCloudUndo` / `#btnCloudRedo` trên Topbar) hoàn tác/làm lại nhiều bước ngay cả các thay đổi đã commit lên Cloud (`saveBulkChanges`, `decideSinglePending`, `approveAllPendingFlow`).
      6. **Tùy chỉnh kích thước dòng (`setMatrixDensity`, `applyMatrixDensityUI`):** Bộ chuyển 3 mức **Gọn / Chuẩn / Rộng** (`.density-compact` / `.density-wide`) lưu vào `localStorage`.
      7. **Nhật ký Lịch sử thay đổi — Audit Log (`recordOffAuditLog`, `#auditLogModal`):** Lưu 150 thao tác gần nhất (Lưu Cloud, Duyệt, Từ chối, Hoàn tác Cloud, Bỏ qua quy định) vào `system_config/general.auditLogs` + `localStorage` kèm tìm kiếm và lọc loại.
      8. **Kho lưu trữ đơn Từ chối / Hủy bỏ (`openRejectReasonModal`, `confirmRejectReasonModal`, `#rejectedArchiveModal`, `restoreRejectedEntry`):** Lưu đơn bị từ chối kèm lý do vào `system_config/general.rejectedArchive`, cho phép khôi phục về `Pending`, đồng thời hiển thị banner thông báo có thể ẩn (`#portalRejectedBanner`) trên `mcform.html` / `mcform_pro.html`.
      9. **Desktop Notification (`toggleDesktopNotifications`, `notifyDesktopNewPendings`, `#btnDesktopNotifToggle`):** Bật/tắt thông báo đẩy trình duyệt khi `onSnapshot(off_leaves)` phát hiện đơn `Pending` mới phát sinh.
