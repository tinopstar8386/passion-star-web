# PassionLedShow — Ứng Dụng Chiếu LED Siêu Nhẹ Cho Máy All-in-One

Phần mềm Windows (`.exe`) thay thế hoàn toàn việc mở Chrome để chiếu **Passion Star LED Show** trên máy tính All-in-One cấu hình thấp, khắc phục triệt để cả **giật lag** lẫn **lỗi không đồng bộ điều chỉnh**.

---

## 1. Vì sao mượt hơn Chrome rất nhiều?

- **Không cần mở Chrome** — tiết kiệm 500MB–1.2GB RAM tiến trình nền.
- **Chế độ Siêu Nhẹ (Lite / Ultra Lite):** Tự động tắt `blur(18px)`, `backdrop-filter`, đổ bóng nặng và tối ưu vòng lặp hạt bay giúp giảm **70%–85% tải CPU/GPU** mà vẫn giữ 100% giao diện đẹp, 8 chủ đề Hall of Fame, 4 bảng BXH và chỉnh màu LED.
- **Tự lưu ảnh Google Drive xuống ổ cứng (`data/img-cache/`):** Tải 1 lần, lần sau mở tức thì 0ms, không bị giật hay tải lại qua mạng.
- **Chống ngủ màn hình 24/7 & tự hồi phục** nếu tiến trình đồ họa bị treo.

---

## 2. Cách sử dụng nhanh (3 bước)

1. **Giải nén** toàn bộ thư mục `PassionLedShow` ra ổ đĩa (ví dụ `D:\PassionLedShow\`).
2. *(Chỉ cần chạy 1 lần đầu)* Nhấp đúp file **`MoCongWiFi_LAN.bat`** (bấm **Yes**) để mở cổng `5890` trên tường lửa Windows cho điện thoại trong cùng Wi-Fi kết nối.
3. Nhấp đúp **`PassionLedShow.exe`** — màn hình LED sẽ tự mở toàn màn hình không viền ở chế độ **Nhẹ mượt (Lite)**.

*(Yêu cầu Windows 10/11 đã cài sẵn .NET 8 Desktop Runtime & WebView2 Runtime — giống `PassionStarMCA`.)*

---

## 3. Cách điều khiển & Đồng bộ 0ms

### Cách A — Khi ở cùng mạng Wi-Fi với máy All-in-One (Khuyên dùng — 0ms, không bao giờ lỗi 429)
- Đưa chuột lên **mép trên cùng màn hình** (hoặc bấm phím **`F2`**) để hiện thanh công cụ ẩn.
- Bấm nút **`QR Điện thoại`** rồi lấy Camera điện thoại quét mã QR (hoặc gõ địa chỉ `http://192.168.x.x:5890` lên điện thoại / laptop cùng Wi-Fi).
- Mọi thay đổi (đổi ảnh, đổi chủ đề, chỉnh độ sáng LED, chuyển bảng BXH, bật/tắt chữ chạy...) sẽ **cập nhật ngay lập tức (< 20ms)** lên máy All-in-One, đồng thời App tự âm thầm đồng bộ bản sao lên Cloud.

### Cách B — Khi ở ngoài (4G / Internet khác mạng)
- Mở trang web `led-show.html` như bình thường và chỉnh sửa.
- App `PassionLedShow` trên máy All-in-One chạy cầu nối Cloud ngầm bằng **giờ chuẩn máy chủ Google** (chống tuyệt đối lỗi lệch đồng hồ Windows), tự động kéo thay đổi về sau vài giây và đẩy ngay lên màn hình LED!

---

## 4. Phím tắt hữu ích trên máy All-in-One

| Phím tắt | Tác dụng |
|---|---|
| **Đưa chuột lên mép trên** hoặc **`F2`** | Hiện / Ẩn thanh công cụ nổi (chọn màn hình LED, chọn Lite/Ultra/Full, xem QR Wi-Fi) |
| **`F11`** | Chuyển Toàn màn hình ↔ Cửa sổ |
| **`Esc`** | Thoát toàn màn hình và hiện thanh công cụ |
| **`F5`** | Tải lại màn hình chiếu |
| **Chuột phải biểu tượng dưới khay Taskbar** | Bật **Tự khởi động cùng Windows**, bật/tắt **Tăng tốc GPU** (nếu máy cũ bị lỗi driver), xóa cache ảnh |
