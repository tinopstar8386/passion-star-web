# PassionRemote v2.1 — Điều khiển 1 Chiều, Cloud Tự Động & Giám sát Chụp Ảnh

Gồm **2 file `.exe` độc lập (~266 KB mỗi file, không cần cài đặt, không cần cài Tailscale)** chạy trực tiếp trên Windows 10/11:

- 🔵 **[PassionRemote_Host.exe](../../PassionRemote_Host.exe)** — Máy **Host Chủ** (dùng ở công ty lẫn ở nhà)
- 🟢 **[PassionRemote_Client.exe](../../PassionRemote_Client.exe)** — Máy **Client LAN / Công ty** (chỉ 1 chiều, có mã ẩn mở quyền Host)

---

## Điểm nổi bật bản v2.1

1. **Kết nối Nhà ↔ Công ty tự động 100% (Lựa chọn B — Cloud Sync mã hóa AES-256)**:
   - Không cần cài Tailscale, không cần mở port modem, không cần gửi link thủ công mỗi ngày.
   - Các máy chạy cùng **Mã nhóm Cloud** (mặc định `PASSIONSTAR-8386`, chỉnh được trong **Cài đặt**) sẽ tự động thấy nhau trên danh sách thiết bị dù bạn đang ở nhà hay dùng 4G.
   - Toàn bộ ảnh chụp màn hình, địa chỉ kết nối và lời nhắn gửi qua Cloud đều được **mã hóa đầu-cuối AES-256** bằng Mã nhóm Cloud của bạn.

2. **Chế độ Chờ Thông Minh — KHÔNG cần online stream hay mở đường hầm liên tục**:
   - Bình thường các máy công ty ở trạng thái nghỉ siêu nhẹ (không bật Cloudflare Tunnel, không tốn băng thông).
   - Chỉ khi bạn bấm **Điều khiển 1 chạm** hoặc **Xem màn hình** từ nhà → Host tự đánh thức máy công ty mở đường hầm Cloudflare Edge VN trong 5–10 giây rồi tự kết nối vào luôn. Sau khi ngắt kết nối 5 phút, máy công ty tự tắt đường hầm quay về chế độ nghỉ.

3. **Tab `Giám sát` (Monitor Wall) — Chụp ảnh màn hình khi bấm Refresh**:
   - Xem toàn bộ máy con theo dạng lưới thẻ (tên gợi nhớ, trạng thái `LAN` / `Internet`, tên cửa sổ đang mở như `Chrome / Zalo / CapCut`, thời gian chụp).
   - Bấm **`🔄 Chụp tất cả (Refresh All)`** hoặc **`🔄 Refresh`** trên từng máy → máy con chụp 1 ảnh duy nhất (~45 KB, mã hóa AES-256) gửi về Host mà **không cần mở kết nối Remote**.
   - Bấm vào bất kỳ ảnh nào để mở phóng to (**Lightbox**) kèm nút **Chụp lại** và **Kết nối điều khiển ngay**.

4. **Bảo vệ 1 chiều & Mã ẩn quản trị trên file Client**:
   - `PassionRemote_Host.exe` chặn điều khiển ngược từ máy con (chỉ nhận tin nhắn trả lời).
   - `PassionRemote_Client.exe` chỉ 1 chiều; khi bạn mượn máy LAN để chỉnh, nhấn **`Ctrl + Shift + Alt + A`** hoặc bấm **5 lần liên tiếp** vào dòng **`PassionRemote Client v2.1`** rồi nhập mã **`PS8386`** để mở tạm giao diện Host Chủ (đóng lại tự khóa về chế độ Client).

5. **Đổi tên gợi nhớ & Menu Thiết bị đầy đủ**:
   - Đổi tên gợi nhớ ngay trên máy con hoặc trên máy Host Chủ (gắn theo `MachineId`).
   - Menu **Thiết bị** đầy đủ: `Điều khiển 1 chạm`, `Xem màn hình (chỉ xem)`, `Chụp màn hình`, `Gửi tệp`, `Nhắn tin nhanh` (cả LAN lẫn Internet), `Thuộc tính`, `Khóa màn hình (Lock)`, `Nguồn (Restart / Shutdown / Log off)`, và khung kéo-thả gửi tệp trực tiếp.

## Tự biên dịch lại & kiểm thử tự động

```powershell
powershell -ExecutionPolicy Bypass -File "desktop\PassionRemote\build.ps1"
.\PassionRemote_Host.exe --self-test
.\PassionRemote_Client.exe --self-test
```
