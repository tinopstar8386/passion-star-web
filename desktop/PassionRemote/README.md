# PassionRemote v2.2 — Điều khiển 1 Chiều, Pass Đặc Biệt, Cloud Tự Động & Giám sát

Gồm **2 file `.exe` độc lập (~271 KB mỗi file, không cần cài đặt, không cần Tailscale)** chạy trực tiếp trên Windows 10/11:

- 🟣 **[PassionRemote_Host.exe](../../PassionRemote_Host.exe)** — **Host Chủ** (giao diện **Tím Đen Pro**, font **Bahnschrift** mạnh mẽ, tự thu phóng mượt)
- 🟢 **[PassionRemote_Client.exe](../../PassionRemote_Client.exe)** — **Máy Kết Nối LAN / MC** (giao diện **Xanh Lá Nhẹ dịu mắt**, chỉ 1 chiều, có mã ẩn mở quyền Host)

---

## Điểm nổi bật bản v2.2

1. **Pass Đặc Biệt (Master Pass — Kết nối mọi máy không cần thu thập PIN)**:
   - Trên `PassionRemote_Host.exe`, bấm nút **`★ Nhập Pass Chủ`** (góc trên bên phải thanh Thiết bị) hoặc vào **Cài đặt → Pass Đặc Biệt** rồi nhập **`PS8386`**.
   - Từ lúc đó bạn bấm **Điều khiển 1 chạm / Xem màn hình / Chụp màn hình / Khóa máy / Tắt máy** tới **bất kỳ máy con nào** là vào thẳng ngay lập tức, **không cần xin PIN từng máy, không hiện hộp hỏi cho phép**.

2. **Thông báo tin nhắn gọn nhẹ (tự mờ sau ~2 giây)**:
   - Khung thông báo góc màn hình máy MC được thu gọn (`298 × 108px`), bỏ dòng địa chỉ IP thừa ở dưới.
   - Hiện gọn ~2,2 giây rồi **tự mờ dần biến mất** (nếu di chuột vào, bấm trả lời nhanh hoặc bấm **Ghim** thì sẽ tạm giữ lại).

3. **Giao diện thu phóng linh hoạt & 2 bảng màu phân biệt rõ ràng**:
   - **Host**: Tím đen mạnh mẽ + thanh chia `SplitContainer` kéo giãn tùy ý, co giãn mượt ở mọi kích thước màn hình & mọi mức DPI Windows (không mất chữ, không cắt nút).
   - **Client**: Xanh lá mint nhẹ nhàng, sạch sẽ, cho phép kéo đổi kích thước cửa sổ thoải mái.

4. **Kết nối Nhà ↔ Công ty tự động (Cloud Sync mã hóa AES-256) & Giám sát Refresh**:
   - Máy công ty ở chế độ chờ thông minh (không mở đường hầm liên tục).
   - Tab **Giám sát** cho phép bấm **Chụp tất cả (Refresh)** để lấy ảnh màn hình + tên cửa sổ đang mở của từng máy con.
   - Khi bấm **Điều khiển 1 chạm** từ nhà, Host tự đánh thức máy công ty mở đường hầm Cloudflare Edge VN và kết nối tự động.

5. **Mã ẩn mở khóa Host trên máy con (`PassionRemote_Client.exe`)**:
   - Nhấn **`Ctrl + Shift + Alt + A`** hoặc bấm **5 lần liên tiếp** vào dòng **`PassionRemote Client v2.2`** → nhập **`PS8386`** để mở tạm giao diện Host Chủ ngay trên máy LAN. Đóng cửa sổ tự khóa lại chế độ Client.
